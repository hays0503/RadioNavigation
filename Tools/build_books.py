#!/usr/bin/env python3
"""
Universal declarative Book Compiler for RadioNavigation 3D books.
Reads Books/<id>/book.json + locales/<lang>.json + Source/Data/*.json,
renders high-res aged-paper pages via headless Edge (Chromium) + Pillow,
exports exact Unity-UV TOC hit-rects to compiled/<lang>/meta.json, and
generates 3D hardcover PBR textures (cover_<lang>.png, cover_normal.png,
page_edge.png).
"""
import argparse
import concurrent.futures
import html
import json
import math
import os
import random
import re
import subprocess
import sys
import tempfile
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont

REPO_ROOT = Path(__file__).resolve().parent.parent

STATION_SUMMARY = [
    ("Bushmills**", "55°12′N 06°28′W", "MWN", "266", "40 s", "24 h", "130.2° / 310.2°"),
    ("Quimper/Plonéis***", "48°01′N 04°13′W", "FRQ", "257", "40 s", "24 h", "106.2° / 286.2°"),
    ("Stavanger", "58°38′N 05°38′E", "LEC", "319", "60 s", "24 h", "067° / 247°"),
    ("Lugo", "43°15′N 07°29′W", "LG", "285", "60 s", "24 h", "090° / 270°"),
    ("Seville*", "37°31′N 06°02′W", "SL", "315", "60 s", "06–20", "081° / 261°"),
]

# Fixed TOC geometry in 1024x1448 px so UV rects match pixels 1:1
TOC_LEFT_PX = 84
TOC_RIGHT_PX = 940
TOC_TOP_PX = 250
TOC_ROW_STEP_PX = 82
TOC_ROW_HEIGHT_PX = 64


def find_browser() -> str:
    candidates = [
        r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    ]
    for c in candidates:
        if os.path.exists(c):
            return c
    raise FileNotFoundError("Headless Chromium/Edge not found.")


def md_inline(text: str) -> str:
    esc = html.escape(text)
    esc = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", esc)
    esc = re.sub(r"\*(.+?)\*", r"<em>\1</em>", esc)
    return esc.replace("\n", "<br>")


def build_sonne_columns(json_path: Path, sector_key: str):
    """Group bearing->count dictionary into monotonic C.A.P. 59 sector columns."""
    raw = json.loads(json_path.read_text(encoding="utf-8"))
    entries = sorted((float(k), int(v)) for k, v in raw[sector_key].items())
    if not entries:
        return [], 0, 60

    segments = []
    cur = [entries[0]]
    cur_dir = 0
    for b, c in entries[1:]:
        pb, pc = cur[-1]
        dc = c - pc
        db = b - pb
        step_dir = 1 if dc > 0 else (-1 if dc < 0 else cur_dir)
        split = (
            abs(dc) > 2
            or db > 14.0
            or (cur_dir != 0 and step_dir != 0 and step_dir != cur_dir)
        )
        if split:
            segments.append(cur)
            cur = [(b, c)]
            cur_dir = 0
        else:
            cur.append((b, c))
            if step_dir != 0:
                cur_dir = step_dir
    segments.append(cur)

    # Merge wrap-around segment across 360 -> 0 if continuous
    if len(segments) >= 2:
        last_b, last_c = segments[-1][-1]
        first_b, first_c = segments[0][0]
        if (360.0 - last_b) + first_b < 14.0 and abs(first_c - last_c) <= 2:
            segments[0] = segments[-1] + segments[0]
            segments.pop()

    cols = []
    min_c = 60
    max_c = 0
    for seg in segments:
        col_map = {}
        for b, c in seg:
            col_map[c] = b
            min_c = min(min_c, c)
            max_c = max(max_c, c)
        # Sort columns by representative bearing at count 30 (or median)
        rep = col_map.get(30, seg[len(seg) // 2][0])
        cols.append((rep, col_map))

    cols.sort(key=lambda item: item[0])
    return [m for _, m in cols], min_c, max_c


def common_css(w: int, h: int, side: str) -> str:
    pad_l = 84 if side == "left" else 96
    pad_r = 96 if side == "left" else 84
    return f"""
    * {{ box-sizing: border-box; margin: 0; padding: 0; }}
    html, body {{
      width: {w}px; height: {h}px; overflow: hidden;
      background: #efe6d0;
      color: #1c1813;
      font-family: "Georgia", "Times New Roman", serif;
      -webkit-font-smoothing: antialiased;
    }}
    .page {{
      position: relative;
      width: {w}px; height: {h}px;
      padding: 58px {pad_r}px 68px {pad_l}px;
      display: flex; flex-direction: column;
    }}
    .running-header {{
      text-align: center;
      font-size: 15px;
      letter-spacing: 2.2px;
      color: #3a3126;
      border-bottom: 1.5px solid #3a3126;
      padding-bottom: 8px;
      margin-bottom: 18px;
      text-transform: uppercase;
    }}
    .running-footer {{
      position: absolute;
      left: {pad_l}px; right: {pad_r}px; bottom: 26px;
      text-align: center;
      font-size: 16px;
      color: #3a3126;
      border-top: 1px solid rgba(58,49,38,0.45);
      padding-top: 6px;
    }}
    h1 {{
      font-size: 31px;
      text-align: center;
      margin: 4px 0 18px 0;
      letter-spacing: 1px;
      color: #16120d;
    }}
    h2 {{
      font-size: 20px;
      margin: 18px 0 8px 0;
      color: #1b1610;
      border-bottom: 1px solid rgba(28,24,19,0.28);
      padding-bottom: 3px;
    }}
    .num-item {{
      font-size: 19px;
      line-height: 1.44;
      margin-bottom: 12px;
      text-align: justify;
    }}
    .num-item .num {{
      font-weight: bold;
      margin-right: 8px;
    }}
    .callout {{
      margin-top: 14px;
      padding: 12px 16px;
      border: 1.5px solid #4d3f2f;
      background: rgba(140, 114, 72, 0.11);
      font-size: 17.5px;
      line-height: 1.4;
      font-style: italic;
    }}
    .footnote {{
      margin-top: auto;
      padding-top: 10px;
      border-top: 1px solid rgba(40,32,24,0.35);
      font-size: 14.5px;
      line-height: 1.38;
      color: #342b20;
    }}
    table.kv {{
      width: 100%;
      border-collapse: collapse;
      margin: 10px 0 12px 0;
      font-size: 16.5px;
    }}
    table.kv th, table.kv td {{
      border-top: 1px solid #3a3126;
      border-bottom: 1px solid #3a3126;
      padding: 6px 8px;
      text-align: left;
    }}
    table.kv th {{
      border-top: 2px solid #1c1813;
      border-bottom: 1.8px solid #1c1813;
      font-weight: bold;
      background: rgba(110,92,62,0.10);
    }}
    table.stations {{
      width: 100%;
      border-collapse: collapse;
      margin: 10px 0 8px 0;
      font-size: 14.2px;
    }}
    table.stations th, table.stations td {{
      border-bottom: 1px solid rgba(45,36,26,0.45);
      padding: 6px 5px;
      text-align: left;
    }}
    table.stations th {{
      border-top: 2px solid #1c1813;
      border-bottom: 1.8px solid #1c1813;
      font-style: italic;
      background: rgba(110,92,62,0.09);
    }}
    .example-box {{
      margin: 8px 0 12px 18px;
      padding: 8px 14px;
      border-left: 3px solid #5c4b36;
      background: rgba(120,98,64,0.07);
    }}
    .example-title {{
      font-weight: bold;
      font-style: italic;
      font-size: 17px;
      margin-bottom: 4px;
    }}
    .example-row {{
      display: flex;
      justify-content: space-between;
      font-size: 16.5px;
      line-height: 1.38;
    }}
    .example-row .k {{
      color: #2d251b;
    }}
    .example-row .dots {{
      flex: 1;
      border-bottom: 1.5px dotted #6c5d4a;
      margin: 0 8px 5px 8px;
    }}
    .example-row .v {{
      font-family: "Consolas", "Courier New", monospace;
      font-weight: bold;
      font-size: 15.5px;
    }}
    .figure-wrap {{
      margin-top: 8px;
      text-align: center;
    }}
    .figure-wrap svg {{
      max-width: 100%;
      height: auto;
      display: block;
      margin: 0 auto;
    }}
    .figure-caption {{
      margin-top: 8px;
      font-size: 15.5px;
      font-style: italic;
      color: #30271d;
    }}
    /* Sonne Appendix II dense numeric tables */
    .sonne-head {{
      text-align: center;
      margin-bottom: 6px;
    }}
    .sonne-title {{
      font-size: 22px;
      font-weight: bold;
      letter-spacing: 0.8px;
    }}
    .sonne-sub {{
      font-size: 14px;
      color: #3b3126;
      margin-top: 2px;
    }}
    table.sonne {{
      width: 100%;
      border-collapse: collapse;
      font-family: "Consolas", "Courier New", monospace;
      font-size: 13.2px;
      line-height: 1.08;
      border-top: 2px solid #1c1813;
      border-bottom: 2px solid #1c1813;
    }}
    table.sonne th {{
      font-family: "Georgia", serif;
      font-size: 13px;
      padding: 4px 2px;
      border-bottom: 1.6px solid #1c1813;
      border-right: 1px solid rgba(40,32,24,0.45);
      background: rgba(110,92,62,0.10);
      text-align: center;
    }}
    table.sonne td {{
      padding: 1.8px 2px;
      text-align: center;
      border-right: 1px solid rgba(40,32,24,0.32);
      font-variant-numeric: tabular-nums;
    }}
    table.sonne td.cnt {{
      font-weight: bold;
      border-right: 1.6px solid #1c1813;
      background: rgba(110,92,62,0.07);
      width: 44px;
    }}
    table.sonne tr.grp-end td {{
      border-bottom: 1px solid rgba(40,32,24,0.42);
    }}
    table.sonne th:last-child, table.sonne td:last-child {{
      border-right: none;
    }}
    /* Convergency tables */
    table.conv {{
      width: 100%;
      border-collapse: collapse;
      font-family: "Consolas", "Courier New", monospace;
      font-size: 14px;
      margin-top: 8px;
      border-top: 2px solid #1c1813;
      border-bottom: 2px solid #1c1813;
    }}
    table.conv th {{
      font-family: "Georgia", serif;
      font-size: 14px;
      padding: 5px 4px;
      border-bottom: 1.5px solid #1c1813;
      border-right: 1px solid rgba(40,32,24,0.35);
      background: rgba(110,92,62,0.10);
    }}
    table.conv td {{
      padding: 4px 4px;
      text-align: center;
      border-right: 1px solid rgba(40,32,24,0.28);
      border-bottom: 1px solid rgba(40,32,24,0.20);
    }}
    table.conv td.dlon {{
      font-weight: bold;
      border-right: 1.5px solid #1c1813;
      background: rgba(110,92,62,0.07);
    }}
    """


def render_inside_cover(page, loc, w, h) -> str:
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, 'left')}
    .inside-wrap {{
      flex: 1; display: flex; flex-direction: column;
      justify-content: center; align-items: center; text-align: center;
      padding: 40px 30px;
    }}
    .stamp {{
      border: 3.5px double #7c1f18;
      color: #7c1f18;
      padding: 12px 26px;
      font-size: 20px;
      font-weight: bold;
      letter-spacing: 2.5px;
      transform: rotate(-4deg);
      margin-bottom: 70px;
    }}
    .notice-box {{
      border: 1.5px solid #3a3126;
      padding: 28px 32px;
      max-width: 720px;
      background: rgba(120,98,64,0.06);
    }}
    .notice-title {{
      font-size: 22px; font-weight: bold; margin-bottom: 14px; letter-spacing: 0.8px;
    }}
    .notice-body {{
      font-size: 18px; line-height: 1.55;
    }}
    .copy-note {{
      margin-top: 120px; font-size: 16px; letter-spacing: 1.4px; color: #473c2e;
      text-transform: uppercase;
    }}
    </style></head><body><div class="page">
      <div class="inside-wrap">
        <div class="stamp">{html.escape(loc[page['stampKey']])}</div>
        <div class="notice-box">
          <div class="notice-title">{html.escape(loc[page['noticeTitleKey']])}</div>
          <div class="notice-body">{md_inline(loc[page['noticeBodyKey']])}</div>
        </div>
        <div class="copy-note">{html.escape(loc[page['copyNoteKey']])}</div>
      </div>
    </div></body></html>"""


def render_title_page(page, loc, w, h) -> str:
    emblem = """
    <svg viewBox="0 0 180 180" width="150" height="150" style="margin: 26px auto 24px auto; display:block;">
      <circle cx="90" cy="90" r="78" fill="none" stroke="#1c1813" stroke-width="2.5"/>
      <circle cx="90" cy="90" r="68" fill="none" stroke="#1c1813" stroke-width="1.2" stroke-dasharray="4,4"/>
      <polygon points="90,18 102,82 90,90 78,82" fill="#1c1813"/>
      <polygon points="90,162 102,98 90,90 78,98" fill="none" stroke="#1c1813" stroke-width="2"/>
      <polygon points="18,90 82,78 90,90 82,102" fill="none" stroke="#1c1813" stroke-width="2"/>
      <polygon points="162,90 98,78 90,90 98,102" fill="#1c1813"/>
      <circle cx="90" cy="90" r="10" fill="#efe6d0" stroke="#1c1813" stroke-width="2.5"/>
      <path d="M 38,54 A 62,62 0 0 1 142,54" fill="none" stroke="#6e1c14" stroke-width="1.8" stroke-dasharray="6,4"/>
      <path d="M 38,126 A 62,62 0 0 0 142,126" fill="none" stroke="#6e1c14" stroke-width="1.8" stroke-dasharray="6,4"/>
    </svg>"""
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, 'right')}
    .title-wrap {{
      flex: 1; display: flex; flex-direction: column; align-items: center; text-align: center;
      border: 2.5px double #2a2219; padding: 48px 54px;
    }}
    .top-code {{ font-size: 20px; letter-spacing: 3px; font-weight: bold; }}
    .edition {{ font-size: 16px; font-style: italic; margin-top: 6px; color: #3c3226; }}
    .auth {{ font-size: 19px; letter-spacing: 2.6px; margin-top: 34px; font-weight: bold; }}
    .main-title {{ font-size: 56px; letter-spacing: 5px; font-weight: bold; margin-top: 26px; color: #120f0b; }}
    .sub-title {{ font-size: 21px; letter-spacing: 2px; margin-top: 14px; font-weight: bold; color: #2b2319; }}
    .rule {{ width: 320px; border-top: 2px solid #1c1813; margin: 28px auto; }}
    .desc {{ font-size: 19px; font-style: italic; line-height: 1.55; max-width: 680px; color: #261f17; }}
    .pub-footer {{ margin-top: auto; font-size: 18px; letter-spacing: 2.6px; font-weight: bold; }}
    </style></head><body><div class="page">
      <div class="title-wrap">
        <div class="top-code">{html.escape(loc[page['topDocKey']])}</div>
        <div class="edition">{html.escape(loc[page['editionKey']])}</div>
        <div class="auth">{html.escape(loc[page['authorityKey']])}</div>
        {emblem}
        <div class="main-title">{html.escape(loc[page['titleKey']])}</div>
        <div class="sub-title">{html.escape(loc[page['subtitleKey']])}</div>
        <div class="rule"></div>
        <div class="desc">{html.escape(loc[page['descKey']])}</div>
        <div class="pub-footer">{html.escape(loc[page['footerKey']])}</div>
      </div>
    </div></body></html>"""


def render_toc_page(page, chapters, loc, w, h):
    rows_html = []
    hit_rects = []
    for idx, ch in enumerate(chapters):
        top_px = TOC_TOP_PX + idx * TOC_ROW_STEP_PX
        label = loc[ch["titleKey"]]
        pg_label = ch["printedPage"]
        rows_html.append(
            f'<div class="toc-row" style="top:{top_px}px;left:{TOC_LEFT_PX}px;'
            f'width:{TOC_RIGHT_PX - TOC_LEFT_PX}px;height:{TOC_ROW_HEIGHT_PX}px;">'
            f'<span class="t-lbl">{html.escape(label)}</span>'
            f'<span class="t-dots"></span>'
            f'<span class="t-pg">{html.escape(pg_label)}</span></div>'
        )
        # Unity UV: u in [0..1] left->right, v in [0..1] bottom->top
        u_min = round(TOC_LEFT_PX / w, 4)
        u_max = round(TOC_RIGHT_PX / w, 4)
        v_max = round(1.0 - (top_px / h), 4)
        v_min = round(1.0 - ((top_px + TOC_ROW_HEIGHT_PX) / h), 4)
        hit_rects.append({
            "chapterId": ch["id"],
            "label": label,
            "targetSpread": int(ch["targetSpread"]),
            "uMin": u_min,
            "vMin": v_min,
            "uMax": u_max,
            "vMax": v_max,
        })

    html_doc = f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, 'left')}
    .toc-title {{
      text-align: center; font-size: 32px; letter-spacing: 3px;
      margin: 20px 0 8px 0; font-weight: bold;
    }}
    .toc-sub-rule {{
      width: 260px; margin: 0 auto 24px auto; border-top: 2px solid #2b2319;
    }}
    .toc-row {{
      position: absolute;
      display: flex; align-items: center;
      padding: 0 12px;
      font-size: 20px;
      border-bottom: 1px solid rgba(58,49,38,0.16);
    }}
    .toc-row .t-lbl {{ font-weight: bold; color: #191510; }}
    .toc-row .t-dots {{ flex: 1; border-bottom: 2px dotted #6c5d4a; margin: 0 12px 4px 12px; }}
    .toc-row .t-pg {{ font-family: "Consolas", monospace; font-weight: bold; font-size: 19px; color: #5c1f16; }}
    .toc-hint {{
      position: absolute; left: {TOC_LEFT_PX}px; right: {w - TOC_RIGHT_PX}px; bottom: 86px;
      text-align: center; font-size: 15.5px; font-style: italic; color: #4a3f30;
      padding: 10px 14px; border: 1px dashed rgba(58,49,38,0.45);
      background: rgba(120,98,64,0.08);
    }}
    </style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <div class="toc-title">{html.escape(loc[page['titleKey']])}</div>
      <div class="toc-sub-rule"></div>
      {''.join(rows_html)}
      <div class="toc-hint">{html.escape(loc[page['hintKey']])}</div>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""
    return html_doc, hit_rects


def render_article_page(page, book_dir: Path, loc, w, h) -> str:
    parts = [f'<div class="running-header">{html.escape(loc[page["headerKey"]])}</div>']
    parts.append(f'<h1>{html.escape(loc[page["titleKey"]])}</h1>')
    for blk in page["blocks"]:
        t = blk["type"]
        if t == "subhead":
            parts.append(f'<h2>{html.escape(loc[blk["key"]])}</h2>')
        elif t == "numbered":
            parts.append(
                f'<div class="num-item"><span class="num">{html.escape(blk["num"])}.</span>'
                f'{md_inline(loc[blk["key"]])}</div>'
            )
        elif t == "callout":
            parts.append(f'<div class="callout">{md_inline(loc[blk["key"]])}</div>')
        elif t == "footnote":
            parts.append(f'<div class="footnote">{md_inline(loc[blk["key"]])}</div>')
        elif t == "kv_table":
            hdrs = loc[blk["headersKey"]]
            rows = loc[blk["rowsKey"]]
            th = "".join(f"<th>{html.escape(str(x))}</th>" for x in hdrs)
            trs = []
            for r in rows:
                tds = "".join(f"<td>{html.escape(str(x))}</td>" for x in r)
                trs.append(f"<tr>{tds}</tr>")
            parts.append(f'<table class="kv"><thead><tr>{th}</tr></thead><tbody>{"".join(trs)}</tbody></table>')
        elif t == "station_summary_table":
            hdrs = loc["p7.tbl_hdr"]
            th = "".join(f"<th>{html.escape(str(x))}</th>" for x in hdrs)
            trs = []
            for row in STATION_SUMMARY:
                tds = "".join(f"<td>{html.escape(str(x))}</td>" for x in row)
                trs.append(f"<tr>{tds}</tr>")
            parts.append(f'<table class="stations"><thead><tr>{th}</tr></thead><tbody>{"".join(trs)}</tbody></table>')
        elif t == "example":
            rows = loc[blk["rowsKey"]]
            r_html = "".join(
                f'<div class="example-row"><span class="k">{html.escape(r[0])}</span>'
                f'<span class="dots"></span><span class="v">{html.escape(r[1])}</span></div>'
                for r in rows
            )
            parts.append(
                f'<div class="example-box"><div class="example-title">{html.escape(loc[blk["titleKey"]])}</div>'
                f'{r_html}</div>'
            )
        elif t == "figure":
            svg_raw = (book_dir / "assets" / blk["asset"]).read_text(encoding="utf-8")
            for k, v in loc.items():
                if isinstance(v, str):
                    svg_raw = svg_raw.replace("{{" + k + "}}", html.escape(v))
            cap = html.escape(loc[blk["captionKey"]])
            parts.append(f'<div class="figure-wrap">{svg_raw}<div class="figure-caption">{cap}</div></div>')

    parts.append(f'<div class="running-footer">{html.escape(page["printedPage"])}</div>')
    return f'<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page["side"])}</style></head><body><div class="page">{"".join(parts)}</div></body></html>'


def render_sonne_table_page(page, loc, w, h) -> str:
    data_path = REPO_ROOT / "Source" / "Data" / page["stationFile"]
    sector = page["sector"]
    cols, min_c, max_c = build_sonne_columns(data_path, sector)
    st_name = loc[page["stationKey"]]
    sec_title = loc["tbl.dots_title"] if sector == "dots" else loc["tbl.dashes_title"]
    cnt_hdr = loc["tbl.count_dots"] if sector == "dots" else loc["tbl.count_dashes"]
    bearings_hdr = loc["tbl.true_bearings"]

    rows_html = []
    for c in range(min_c, max_c + 1):
        cls = ' class="grp-end"' if (c == 0 or c % 3 == 0) else ""
        cells = [f'<td class="cnt">{c}</td>']
        for col_map in cols:
            if c in col_map:
                cells.append(f"<td>{col_map[c]:05.1f}</td>")
            else:
                cells.append("<td></td>")
        rows_html.append(f"<tr{cls}>{''.join(cells)}</tr>")

    ncols = max(1, len(cols))
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}</style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <div class="sonne-head">
        <div class="sonne-title">{html.escape(st_name)} — {html.escape(sec_title)}</div>
        <div class="sonne-sub">{html.escape(page['metaLine'])}</div>
      </div>
      <table class="sonne">
        <thead>
          <tr><th>{html.escape(cnt_hdr)}</th><th colspan="{ncols}">{html.escape(bearings_hdr)}</th></tr>
        </thead>
        <tbody>{''.join(rows_html)}</tbody>
      </table>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_convergency_page(page, loc, w, h) -> str:
    lats = [35, 40, 45, 50, 55, 60, 65, 70]
    dlons = [5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60]
    th_lats = "".join(f"<th>{lat}°N</th>" for lat in lats)
    trs = []
    for dl in dlons:
        tds = [f'<td class="dlon">{dl}°</td>']
        for lat in lats:
            c = 0.5 * dl * math.sin(math.radians(lat))
            tds.append(f"<td>{c:.1f}°</td>")
        trs.append(f"<tr>{''.join(tds)}</tr>")

    # Station coordinates reminder for quick delta-lambda lookup
    st_rows = "".join(
        f"<tr><td><strong>{html.escape(r[0])}</strong></td><td>{html.escape(r[1])}</td><td>{html.escape(r[2])}</td><td>{html.escape(r[3])} kHz</td></tr>"
        for r in STATION_SUMMARY
    )
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}</style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <h1>{html.escape(loc[page['titleKey']])}</h1>
      <div class="callout" style="margin-top:0;margin-bottom:14px;">{md_inline(loc[page['ruleKey']])}</div>
      <table class="conv">
        <thead>
          <tr><th rowspan="2">{html.escape(loc['p18.dlon'])}</th><th colspan="{len(lats)}">{html.escape(loc['p18.lat_hdr'])}</th></tr>
          <tr>{th_lats}</tr>
        </thead>
        <tbody>{''.join(trs)}</tbody>
      </table>
      <h2 style="margin-top:26px;">{html.escape(loc['hdr.app1'])}</h2>
      <table class="stations"><tbody>{st_rows}</tbody></table>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def apply_paper_aging(img: Image.Image, side: str, seed: int) -> Image.Image:
    """Add authentic subtle paper grain, edge warmth, and spine gutter shadow."""
    w, h = img.size
    rgb = img.convert("RGB")
    rng = random.Random(seed)
    # Build coarse grain texture (1/4 res) and upscale for soft organic paper fiber
    gw, gh = w // 4, h // 4
    grain = Image.new("L", (gw, gh))
    gpx = [128 + rng.randint(-11, 11) for _ in range(gw * gh)]
    grain.putdata(gpx)
    grain = grain.resize((w, h), Image.BILINEAR)

    # Apply subtle grain + edge & spine shading via pixel overlay
    overlay = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    draw = ImageDraw.Draw(overlay)
    # Gutter shadow near the spine (right edge of left page, left edge of right page)
    gutter_w = 72
    for i in range(gutter_w):
        t = 1.0 - (i / float(gutter_w))
        alpha = int(62 * (t ** 2.1))
        x = (w - 1 - i) if side == "left" else i
        draw.line([(x, 0), (x, h)], fill=(42, 31, 18, alpha))

    # Subtle outer page-edge vignette
    edge_w = 34
    for i in range(edge_w):
        t = 1.0 - (i / float(edge_w))
        alpha = int(28 * (t ** 2.0))
        x = i if side == "left" else (w - 1 - i)
        draw.line([(x, 0), (x, h)], fill=(78, 58, 32, alpha))
        draw.line([(0, i), (w, i)], fill=(78, 58, 32, alpha // 2))
        draw.line([(0, h - 1 - i), (w, h - 1 - i)], fill=(78, 58, 32, alpha // 2))

    # Blend subtle fiber noise
    base = rgb.convert("RGBA")
    # Modulate RGB slightly by grain
    r, g, b, a = base.split()
    from PIL import ImageChops
    # Soft multiply-like grain tint
    tint = grain.point(lambda p: max(230, min(255, int(244 + (p - 128) * 0.75))))
    r = ImageChops.multiply(r, tint)
    g = ImageChops.multiply(g, tint)
    b = ImageChops.multiply(b, tint)
    aged = Image.merge("RGBA", (r, g, b, a))
    aged = Image.alpha_composite(aged, overlay)
    return aged.convert("RGB")


def screenshot_html(browser: str, html_path: Path, png_path: Path, w: int, h: int, user_data_dir: Path):
    cmd = [
        browser,
        "--headless=new",
        "--disable-gpu",
        "--hide-scrollbars",
        "--force-device-scale-factor=1",
        f"--user-data-dir={user_data_dir}",
        f"--window-size={w},{h}",
        f"--screenshot={png_path}",
        html_path.resolve().as_uri(),
    ]
    res = subprocess.run(cmd, capture_output=True, text=True, timeout=30)
    if res.returncode != 0 or not png_path.exists():
        raise RuntimeError(f"Edge screenshot failed ({res.returncode}): {res.stderr}")


def load_font(size: int, bold: bool = False):
    win_fonts = Path(r"C:\Windows\Fonts")
    candidates = (
        ["georgiab.ttf", "timesbd.ttf", "arialbd.ttf"]
        if bold
        else ["georgia.ttf", "times.ttf", "arial.ttf"]
    )
    for name in candidates:
        p = win_fonts / name
        if p.exists():
            return ImageFont.truetype(str(p), size)
    return ImageFont.load_default()


def generate_pbr_textures(out_dir: Path, locales_map: dict):
    """Generate authentic 1942 Kriegsmarine hardcover PBR textures (albedo, normal, paper edge)."""
    rng = random.Random(19420906)

    # 1. Cover normal map (512x512 linen cloth weave + debossed border frame)
    nw, nh = 512, 512
    hmap = [[128 for _ in range(nw)] for _ in range(nh)]
    for y in range(nh):
        for x in range(nw):
            weave = (math.sin(x * 1.15) * 0.5 + math.cos(y * 1.15) * 0.5) * 6.0
            n = rng.uniform(-3.0, 3.0)
            # Debossed double frame around cover
            margin = min(x, y, nw - 1 - x, nh - 1 - y)
            groove = -18.0 if (26 <= margin <= 31 or 37 <= margin <= 40) else 0.0
            hmap[y][x] = max(0, min(255, int(128 + weave + n + groove)))

    normal_img = Image.new("RGB", (nw, nh))
    npx = []
    for y in range(nh):
        ym = max(0, y - 1)
        yp = min(nh - 1, y + 1)
        for x in range(nw):
            xm = max(0, x - 1)
            xp = min(nw - 1, x + 1)
            dx = (hmap[y][xp] - hmap[y][xm]) * 0.06
            dy = (hmap[yp][x] - hmap[ym][x]) * 0.06
            dz = 1.0
            inv = 1.0 / math.sqrt(dx * dx + dy * dy + dz * dz)
            npx.append((
                int((-dx * inv * 0.5 + 0.5) * 255),
                int((-dy * inv * 0.5 + 0.5) * 255),
                int((dz * inv * 0.5 + 0.5) * 255),
            ))
    normal_img.putdata(npx)
    normal_img.save(out_dir / "cover_normal.png")

    # 2. Layered paper edge texture (512x256)
    ew, eh = 512, 256
    edge = Image.new("RGB", (ew, eh), (222, 209, 178))
    edraw = ImageDraw.Draw(edge)
    for y in range(0, eh, 2):
        shade = rng.randint(-18, 12)
        c = (max(0, min(255, 220 + shade)), max(0, min(255, 206 + shade)), max(0, min(255, 174 + shade)))
        edraw.line([(0, y), (ew, y)], fill=c, width=1)
        edraw.line([(0, y + 1), (ew, y + 1)], fill=(c[0] - 12, c[1] - 12, c[2] - 10), width=1)
    edge = edge.filter(ImageFilter.GaussianBlur(radius=0.4))
    edge.save(out_dir / "page_edge.png")

    # 3. Localized front hardcover albedo (1024x1024) — dark Kriegsmarine navy-charcoal linen with gold/cream print
    cw, ch = 1024, 1024
    for lang, loc in locales_map.items():
        cov = Image.new("RGB", (cw, ch), (28, 36, 44))
        cdraw = ImageDraw.Draw(cov)
        # Subtle cloth variation + worn spine/edges
        for y in range(0, ch, 4):
            v = rng.randint(-4, 4)
            cdraw.line([(0, y), (cw, y)], fill=(28 + v, 36 + v, 44 + v), width=4)
        # Worn edge highlights
        for i in range(28):
            t = (1.0 - i / 28.0) ** 2
            lift = int(24 * t)
            col = (28 + lift, 36 + lift, 42 + lift)
            cdraw.rectangle([i, i, cw - 1 - i, ch - 1 - i], outline=col)
        # Spine hinge crease on left
        for x in range(44, 62):
            dark = int(14 * math.sin((x - 44) / 18.0 * math.pi))
            cdraw.line([(x, 0), (x, ch)], fill=(max(8, 24 - dark), max(12, 30 - dark), max(16, 38 - dark)))

        # Embossed gold-cream double frame
        gold = (206, 184, 126)
        gold_dim = (154, 136, 94)
        cdraw.rectangle([76, 56, cw - 56, ch - 56], outline=gold, width=4)
        cdraw.rectangle([88, 68, cw - 68, ch - 68], outline=gold_dim, width=2)

        f_top = load_font(34, bold=True)
        f_main = load_font(62, bold=True)
        f_sub = load_font(30, bold=True)
        f_bot = load_font(26, bold=True)
        cx = (76 + cw - 56) // 2

        cdraw.text((cx, 126), loc["cover.top"], fill=gold, font=f_top, anchor="mm")

        # Stylized Kriegsmarine RDF compass rose emblem
        ey = 305
        cdraw.ellipse([cx - 86, ey - 86, cx + 86, ey + 86], outline=gold, width=3)
        cdraw.ellipse([cx - 72, ey - 72, cx + 72, ey + 72], outline=gold_dim, width=2)
        cdraw.polygon([(cx, ey - 76), (cx + 14, ey - 10), (cx, ey), (cx - 14, ey - 10)], fill=gold)
        cdraw.polygon([(cx, ey + 76), (cx + 14, ey + 10), (cx, ey), (cx - 14, ey + 10)], outline=gold)
        cdraw.polygon([(cx + 76, ey), (cx + 10, ey - 14), (cx, ey), (cx + 10, ey + 14)], fill=gold)
        cdraw.polygon([(cx - 76, ey), (cx - 10, ey - 14), (cx, ey), (cx - 10, ey + 14)], outline=gold)
        cdraw.ellipse([cx - 10, ey - 10, cx + 10, ey + 10], fill=(28, 36, 44), outline=gold, width=3)

        # Title lines
        lines = loc["cover.main"].split("\n")
        ty = 485
        for line in lines:
            cdraw.text((cx, ty), line, fill=gold, font=f_main, anchor="mm")
            ty += 78

        cdraw.line([(cx - 210, ty + 18), (cx + 210, ty + 18)], fill=gold_dim, width=3)
        cdraw.text((cx, ty + 62), loc["cover.sub"], fill=(218, 204, 162), font=f_sub, anchor="mm")
        cdraw.text((cx, ch - 122), loc["cover.bottom"], fill=gold_dim, font=f_bot, anchor="mm")

        cov.save(out_dir / f"cover_{lang}.png")

    # 4. Back/spine plain dark navy cloth texture (512x512)
    back = Image.new("RGB", (512, 512), (26, 33, 40))
    bdraw = ImageDraw.Draw(back)
    for y in range(0, 512, 4):
        v = rng.randint(-4, 4)
        bdraw.line([(0, y), (512, y)], fill=(26 + v, 33 + v, 40 + v), width=4)
    bdraw.rectangle([28, 28, 484, 484], outline=(92, 82, 58), width=2)
    back.save(out_dir / "cover_back.png")


def compile_book(book_id: str, languages=None):
    book_dir = REPO_ROOT / "Books" / book_id
    book_cfg = json.loads((book_dir / "book.json").read_text(encoding="utf-8"))
    w = int(book_cfg["pageWidth"])
    h = int(book_cfg["pageHeight"])
    langs = languages or book_cfg["languages"]
    compiled_root = book_dir / "compiled"
    compiled_root.mkdir(parents=True, exist_ok=True)
    browser = find_browser()

    locales_map = {}
    for lang in langs:
        loc_path = book_dir / "locales" / f"{lang}.json"
        locales_map[lang] = json.loads(loc_path.read_text(encoding="utf-8"))

    print(f"[build-books] Generating 3D PBR cover & edge textures for '{book_id}'...")
    generate_pbr_textures(compiled_root, locales_map)

    with tempfile.TemporaryDirectory(prefix="rn_book_") as tmp:
        tmp_dir = Path(tmp)
        for lang in langs:
            loc = locales_map[lang]
            lang_out = compiled_root / lang
            lang_out.mkdir(parents=True, exist_ok=True)
            tasks = []
            toc_entries = []
            toc_page_index = -1

            for idx, page in enumerate(book_cfg["pages"]):
                kind = page["kind"]
                if kind == "inside_cover":
                    doc = render_inside_cover(page, loc, w, h)
                elif kind == "title_page":
                    doc = render_title_page(page, loc, w, h)
                elif kind == "toc_page":
                    doc, toc_entries = render_toc_page(page, book_cfg["chapters"], loc, w, h)
                    toc_page_index = idx
                elif kind == "article":
                    doc = render_article_page(page, book_dir, loc, w, h)
                elif kind == "sonne_table":
                    doc = render_sonne_table_page(page, loc, w, h)
                elif kind == "convergency_page":
                    doc = render_convergency_page(page, loc, w, h)
                else:
                    raise ValueError(f"Unknown page kind: {kind}")

                html_file = tmp_dir / f"{lang}_p{idx:02d}.html"
                png_file = tmp_dir / f"{lang}_p{idx:02d}.png"
                jpg_file = lang_out / f"p{idx:02d}.jpg"
                profile_dir = tmp_dir / f"prof_{lang}_{idx:02d}"
                html_file.write_text(doc, encoding="utf-8")
                tasks.append((idx, page["side"], html_file, png_file, jpg_file, profile_dir))

            print(f"[build-books] Rendering {len(tasks)} pages ({lang}) via headless Edge...")

            def _run(item):
                idx, side, html_file, png_file, jpg_file, profile_dir = item
                screenshot_html(browser, html_file, png_file, w, h, profile_dir)
                im = Image.open(png_file)
                if im.size != (w, h):
                    im = im.crop((0, 0, min(w, im.width), min(h, im.height)))
                aged = apply_paper_aging(im, side, seed=1000 + idx * 31)
                aged.save(jpg_file, format="JPEG", quality=88, optimize=True)
                return idx

            with concurrent.futures.ThreadPoolExecutor(max_workers=4) as ex:
                list(ex.map(_run, tasks))

            meta = {
                "bookId": book_id,
                "language": lang,
                "title": loc["bookTitle"],
                "pageWidth": w,
                "pageHeight": h,
                "pageCount": len(book_cfg["pages"]),
                "spreadCount": (len(book_cfg["pages"]) + 1) // 2,
                "tocPageIndex": toc_page_index,
                "tocEntries": toc_entries,
            }
            (lang_out / "meta.json").write_text(
                json.dumps(meta, ensure_ascii=False, indent=2), encoding="utf-8"
            )
            total_kb = sum(p.stat().st_size for p in lang_out.glob("*.jpg")) / 1024.0
            print(f"[build-books]   {lang}: {len(tasks)} pages -> {total_kb:.0f} KB")

    print(f"[build-books] Done: {compiled_root}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--book", default="elektra-sonne")
    ap.add_argument("--lang", nargs="*", default=None)
    args = ap.parse_args()
    compile_book(args.book, args.lang)


if __name__ == "__main__":
    main()
