#!/usr/bin/env python3
"""
Universal declarative Book Compiler for RadioNavigation 3D books.
Reads Books/<id>/book.json + locales/<lang>.json + Source/Data/*.json,
renders high-res aged-paper pages via headless Edge (Chromium) + Pillow,
exports exact Unity-UV TOC hit-rects to compiled/<lang>/meta.json, and
generates 3D hardcover textures (cover_<lang>.png, cover_back.png, page_edge.png) and, via
build_cover_pbr.py, their normal + metallic/smoothness maps.
"""
import argparse
import base64
import concurrent.futures
import html
import json
import math
import os
import random
import re
import subprocess
import time
import sys
import tempfile
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont

from astro_epoch import precess, yearly_change

REPO_ROOT = Path(__file__).resolve().parent.parent
FRAKTUR_TTF_PATH = REPO_ROOT / "Books" / "elektra-sonne" / "assets" / "KriegsmarineFraktur1939.ttf"
_FRAKTUR_FONT_FACE_CACHE = None


def get_fraktur_font_face_css() -> str:
    global _FRAKTUR_FONT_FACE_CACHE
    if _FRAKTUR_FONT_FACE_CACHE is not None:
        return _FRAKTUR_FONT_FACE_CACHE
    if not FRAKTUR_TTF_PATH.exists():
        from build_fraktur_font import build_font
        build_font()
    if FRAKTUR_TTF_PATH.exists():
        b64 = base64.b64encode(FRAKTUR_TTF_PATH.read_bytes()).decode("ascii")
        _FRAKTUR_FONT_FACE_CACHE = (
            '@font-face { font-family: "KriegsmarineFraktur1939"; '
            f'src: url("data:font/ttf;base64,{b64}") format("truetype"); '
            'font-weight: 400; font-style: normal; }'
        )
    else:
        _FRAKTUR_FONT_FACE_CACHE = ""
    return _FRAKTUR_FONT_FACE_CACHE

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
TOC_BOTTOM_LIMIT_PX = 136  # keeps rows above the hint line (bottom: 86px) and page number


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


def parse_fviii_table():
    """Parse exact 54x15 F VIII lower-limb correction table and 12 monthly adjustments from SolarHeightReduction.cs."""
    cs_path = REPO_ROOT / "Source" / "Logic" / "SolarHeightReduction.cs"
    src = cs_path.read_text(encoding="utf-8")

    # Altitudes array (54 values, including '3 + 1.0/3')
    m_alt = re.search(r"altitudes\s*=\s*\{([^}]+)\}", src)
    alt_vals = []
    for tok in m_alt.group(1).split(","):
        tok = tok.strip()
        if not tok:
            continue
        alt_vals.append(float(eval(tok, {"__builtins__": {}})))

    m_mon = re.search(r"monthly\s*=\s*\{([^}]+)\}", src)
    mon_vals = [int(x.strip()) for x in m_mon.group(1).split(",") if x.strip()]

    m_ten = re.search(r"tenths\s*=\s*\{(.*?)\n\s*\};", src, re.S)
    rows = []
    for rm in re.finditer(r"\{([-\d,\s]+)\}", m_ten.group(1)):
        vals = [int(x.strip()) for x in rm.group(1).split(",") if x.strip()]
        if len(vals) == 15:
            rows.append(vals)

    return alt_vals, mon_vals, rows


def parse_nav_stars():
    """Parse the 57 navigational stars from StarCatalog.cs + NavStarNames.cs.

    The catalog is baked at 1926.0 (ADR-021); positions are precessed to the printed epoch
    J1942.0 exactly as the game sky does, so SHA/Dec agree with what the sextant sees.
    """
    names_src = (REPO_ROOT / "Source" / "Data" / "NavStarNames.cs").read_text(encoding="utf-8")
    nav_names = {}
    for m in re.finditer(r'\{\s*(\d+)\s*,\s*"([^"]+)"\s*\}', names_src):
        nav_names[int(m.group(1))] = m.group(2)

    cat_src = (REPO_ROOT / "Source" / "Data" / "StarCatalog.cs").read_text(encoding="utf-8")
    pat = re.compile(
        r"Hip\s*=\s*(\d+)\s*,\s*RaDeg\s*=\s*([-\d.]+)f\s*,\s*DecDeg\s*=\s*([-\d.]+)f\s*,\s*Vmag\s*=\s*([-\d.]+)f.*?IsNav\s*=\s*(true|false)"
    )
    by_hip = {}
    for m in pat.finditer(cat_src):
        if m.group(5) != "true":
            continue
        hip = int(m.group(1))
        ra, dec = precess(float(m.group(2)), float(m.group(3)))
        d_sha, d_dec = yearly_change(float(m.group(2)), float(m.group(3)))
        vmag = float(m.group(4))
        sha = (360.0 - ra) % 360.0
        # Deduplicate binary components sharing the same HIP (keep brightest)
        if hip in by_hip and by_hip[hip]["vmag"] <= vmag:
            continue
        by_hip[hip] = {
            "hip": hip,
            "name": nav_names.get(hip, f"HIP {hip}"),
            "sha": sha,
            "dec": dec,
            "d_sha": d_sha,
            "d_dec": d_dec if dec >= 0 else -d_dec,  # of the printed amount, N or S
            "vmag": vmag,
        }
    stars = sorted(by_hip.values(), key=lambda s: -s["sha"])
    return stars


def fmt_dm(deg: float, signed: bool = False) -> str:
    sign = ""
    if signed:
        sign = "N " if deg >= 0 else "S "
        deg = abs(deg)
    d = int(deg)
    m = (deg - d) * 60.0
    if m >= 59.95:
        d += 1
        m = 0.0
    return f"{sign}{d:02d}°{m:04.1f}′" if signed else f"{d:03d}°{m:04.1f}′"


def fmt_change(deg_per_year: float) -> str:
    return f"{deg_per_year * 60.0:+.2f}′".replace("-", "−")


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
    font_face = get_fraktur_font_face_css()
    return f"""
    {font_face}
    * {{ box-sizing: border-box; margin: 0; padding: 0; }}
    html, body {{
      width: {w}px; height: {h}px; overflow: hidden;
      background: #efe6d0;
      color: #1c1813;
      font-family: "KriegsmarineFraktur1939", "Georgia", "Times New Roman", serif;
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
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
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
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
      font-size: 12.6px;
      line-height: 1.08;
      border-top: 2px solid #1c1813;
      border-bottom: 2px solid #1c1813;
    }}
    table.sonne th {{
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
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
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
      font-size: 14px;
      margin-top: 8px;
      border-top: 2px solid #1c1813;
      border-bottom: 2px solid #1c1813;
    }}
    table.conv th {{
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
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
    if page.get("emblem") == "sextant":
        emblem = """
    <svg viewBox="0 0 180 180" width="154" height="154" style="margin: 22px auto 20px auto; display:block;">
      <circle cx="90" cy="90" r="78" fill="none" stroke="#1c1813" stroke-width="2.2"/>
      <circle cx="90" cy="90" r="70" fill="none" stroke="#1c1813" stroke-width="1.0" stroke-dasharray="3,4"/>
      <!-- Engraved C. Plath Marine Sextant 60-deg A-frame & graduated limb -->
      <path d="M 90,34 L 44,126 A 102,102 0 0 0 136,126 Z" fill="none" stroke="#1c1813" stroke-width="2.6" stroke-linejoin="round"/>
      <path d="M 41,132 A 108,108 0 0 0 139,132" fill="none" stroke="#1c1813" stroke-width="4.2"/>
      <line x1="90" y1="34" x2="108" y2="137" stroke="#6e1c14" stroke-width="2.6"/>
      <circle cx="90" cy="34" r="6" fill="#efe6d0" stroke="#1c1813" stroke-width="2.4"/>
      <!-- Cross strut & telescope tube -->
      <line x1="59" y1="96" x2="121" y2="96" stroke="#1c1813" stroke-width="2.0"/>
      <line x1="46" y1="74" x2="112" y2="86" stroke="#1c1813" stroke-width="3.2"/>
      <!-- North Star above pivot -->
      <polygon points="90,10 93,20 103,23 93,26 90,36 87,26 77,23 87,20" fill="#6e1c14"/>
    </svg>"""
    elif page.get("emblem") == "mhr1":
        emblem = """
    <svg viewBox="0 0 180 180" width="154" height="154" style="margin: 22px auto 20px auto; display:block;">
      <circle cx="90" cy="90" r="82" fill="none" stroke="#1c1813" stroke-width="2.2"/>
      <circle cx="90" cy="90" r="74" fill="none" stroke="#1c1813" stroke-width="1.0" stroke-dasharray="3,4"/>
      <!-- Zig-zag of the calculation scheme behind the extended slide rule -->
      <path d="M 30,58 L 150,76 L 30,104 L 150,122" fill="none" stroke="#6e1c14" stroke-width="2.0"/>
      <g fill="#efe6d0" stroke="#1c1813" stroke-width="2.4">
        <rect x="76" y="20" width="28" height="10"/><rect x="70" y="32" width="40" height="6"/>
        <rect x="75" y="38" width="30" height="46"/><rect x="71" y="84" width="38" height="52"/>
        <rect x="69" y="138" width="42" height="20"/>
      </g>
      <path d="M 76,50 l 28,-3 M 76,58 l 28,-3 M 76,66 l 28,-3 M 76,74 l 28,-3 M 76,82 l 28,-3
               M 77,139 v 18 M 84,139 v 18 M 90,139 v 18 M 96,139 v 18 M 103,139 v 18" stroke="#1c1813" stroke-width="1.2"/>
      <rect x="78" y="92" width="24" height="20" fill="none" stroke="#1c1813" stroke-width="1.6"/>
      <polygon points="90,97 96,108 84,108" fill="#6e1c14"/>
    </svg>"""
    else:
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
    # Long tables of contents compress the row pitch so every row (and its hit rect) stays on the page.
    avail = h - TOC_BOTTOM_LIMIT_PX - TOC_TOP_PX
    row_step = min(TOC_ROW_STEP_PX, avail // max(1, len(chapters)))
    row_h = min(TOC_ROW_HEIGHT_PX, row_step - 4)
    hit_rects = []
    for idx, ch in enumerate(chapters):
        top_px = TOC_TOP_PX + idx * row_step
        label = loc[ch["titleKey"]]
        pg_label = ch["printedPage"]
        rows_html.append(
            f'<div class="toc-row" style="top:{top_px}px;left:{TOC_LEFT_PX}px;'
            f'width:{TOC_RIGHT_PX - TOC_LEFT_PX}px;height:{row_h}px;">'
            f'<span class="t-lbl">{html.escape(label)}</span>'
            f'<span class="t-dots"></span>'
            f'<span class="t-pg">{html.escape(pg_label)}</span></div>'
        )
        # Unity UV: u in [0..1] left->right, v in [0..1] bottom->top
        u_min = round(TOC_LEFT_PX / w, 4)
        u_max = round(TOC_RIGHT_PX / w, 4)
        v_max = round(1.0 - (top_px / h), 4)
        v_min = round(1.0 - ((top_px + row_h) / h), 4)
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
    .toc-row .t-pg {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-weight: bold; font-size: 19px; color: #5c1f16; }}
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
    # Optional larger type for pages with little text; header, folio and figures keep their size
    scale = page.get("textScale")
    scale_css = (f'.page > :not(.running-header):not(.running-footer):not(.figure-wrap) {{ zoom: {scale}; }}'
                 ' .figure-wrap { margin-bottom: 16px; }'
                 if scale else "")
    return f'<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page["side"])}{scale_css}</style></head><body><div class="page">{"".join(parts)}</div></body></html>'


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


AB_TABLE_MINUTES = (0, 10, 20, 30, 40, 50)


def ab_table_values(deg: int, minute: int):
    """Ageton functions, 1931 short method: A = 10^5·log cosec x, B = 10^5·log sec x.

    Returns integer table units, or None where the function is infinite (A at 0°, B at 90°).
    The same values back the worked example on the manual-reduction page.
    """
    x = math.radians(deg + minute / 60.0)
    a = None if deg == 0 and minute == 0 else round(-100000.0 * math.log10(math.sin(x)))
    b = None if deg >= 90 else round(-100000.0 * math.log10(math.cos(x)))
    return a, b


def render_ab_table_page(page, loc, w, h) -> str:
    d0, d1 = int(page["degStart"]), int(page["degEnd"])
    th_min = "".join(f'<th colspan="2" class="grp">{m:02d}′</th>' for m in AB_TABLE_MINUTES)
    th_ab = "".join(f'<th>A</th><th class="grp">B</th>' for _ in AB_TABLE_MINUTES)
    trs = []
    for deg in range(d0, d1 + 1):
        minutes = AB_TABLE_MINUTES if deg < 90 else (0,)
        tds = []
        for m in minutes:
            a, b = ab_table_values(deg, m)
            tds.append(f'<td>{"—" if a is None else a}</td><td class="grp">{"—" if b is None else b}</td>')
        cls = ' class="grp-end"' if deg % 5 == 4 else ""
        trs.append(f'<tr{cls}><td class="cnt">{deg}°</td>{"".join(tds)}</tr>')
    note = (f'<div class="callout" style="margin-top:14px;font-size:14.5px;">{md_inline(loc[page["noteKey"]])}</div>'
            if page.get("noteKey") else "")
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    table.ab {{
      width: 100%; border-collapse: collapse; font-variant-numeric: tabular-nums;
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
      font-size: 13.4px; line-height: 1.12;
      border-top: 2px solid #1c1813; border-bottom: 2px solid #1c1813; margin-top: 4px;
    }}
    table.ab th {{
      font-size: 13px; padding: 3px 2px; text-align: center;
      border-bottom: 1.4px solid #1c1813; background: rgba(110,92,62,0.11);
    }}
    table.ab td {{ padding: 2.2px 2px; text-align: right; }}
    table.ab .grp {{ border-right: 1px solid rgba(40,32,24,0.42); }}
    table.ab td.cnt {{
      font-weight: bold; text-align: center; width: 46px;
      border-right: 1.6px solid #1c1813; background: rgba(110,92,62,0.08);
    }}
    table.ab tr.grp-end td {{ border-bottom: 1px solid rgba(40,32,24,0.44); }}
    </style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <div class="sonne-head">
        <div class="sonne-title">{html.escape(loc[page['titleKey']])}</div>
        <div class="sonne-sub">{html.escape(loc[page['subKey']])}</div>
      </div>
      <table class="ab">
        <thead>
          <tr><th rowspan="2" class="cnt">x</th>{th_min}</tr>
          <tr>{th_ab}</tr>
        </thead>
        <tbody>{''.join(trs)}</tbody>
      </table>
      {note}
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_fviii_table_page(page, loc, w, h) -> str:
    alt_vals, mon_vals, grid = parse_fviii_table()
    r0, r1 = int(page["rowStart"]), int(page["rowEnd"])
    e0, e1 = int(page["eyeStart"]), int(page["eyeEnd"])
    eye_cols = list(range(e0, e1))

    th_eyes = "".join(f"<th>{e} m</th>" for e in eye_cols)
    trs = []
    for idx in range(r0, min(r1, len(alt_vals))):
        deg = alt_vals[idx]
        d = int(deg)
        m = int(round((deg - d) * 60.0))
        h_lbl = f"{d}°{m:02d}′" if m > 0 else f"{d}°00′"
        cls = ' class="grp-end"' if ((idx - r0 + 1) % 3 == 0) else ""
        cells = [f'<td class="cnt">{h_lbl}</td>']
        for e in eye_cols:
            v = grid[idx][e]
            # Preserve exact printed '-0.0' at 3d40/4m
            if idx == 2 and e == 4 and v == 0:
                val_str = "−0.0"
            elif v < 0:
                val_str = f"−{abs(v) / 10.0:.1f}"
            else:
                val_str = f"+{v / 10.0:.1f}"
            cells.append(f"<td>{val_str}</td>")
        trs.append(f"<tr{cls}>{''.join(cells)}</tr>")

    extra_html = ""
    if page.get("showMonthly"):
        months = loc["fviii.months"]
        m_th = "".join(f"<th>{html.escape(mn)}</th>" for mn in months)
        m_td = "".join(
            f"<td>{'+' if mv > 0 else ('−' if mv < 0 else '')}{abs(mv) / 10.0:.1f}′</td>"
            for mv in mon_vals
        )
        extra_html = (
            f'<h2 style="margin-top:24px;font-size:16.5px;">{html.escape(loc["fviii.month_title"])}</h2>'
            f'<table class="conv" style="font-size:13.5px;"><thead><tr>{m_th}</tr></thead>'
            f'<tbody><tr>{m_td}</tr></tbody></table>'
        )
    if page.get("noteKey"):
        extra_html += f'<div class="callout" style="margin-top:26px;font-size:16px;">{md_inline(loc[page["noteKey"]])}</div>'

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    table.fviii {{
      width: 100%; border-collapse: collapse;
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
      font-size: 14.2px; line-height: 1.24;
      border-top: 2px solid #1c1813; border-bottom: 2px solid #1c1813;
      margin-top: 6px;
    }}
    table.fviii th {{
      font-size: 13.5px; padding: 5px 3px;
      border-bottom: 1.6px solid #1c1813; border-right: 1px solid rgba(40,32,24,0.42);
      background: rgba(110,92,62,0.11); text-align: center;
    }}
    table.fviii td {{
      padding: 4.0px 3px; text-align: center;
      border-right: 1px solid rgba(40,32,24,0.28);
    }}
    table.fviii td.cnt {{
      font-weight: bold; border-right: 1.6px solid #1c1813;
      background: rgba(110,92,62,0.08); width: 78px;
    }}
    table.fviii tr.grp-end td {{ border-bottom: 1px solid rgba(40,32,24,0.44); }}
    table.fviii th:last-child, table.fviii td:last-child {{ border-right: none; }}
    </style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <div class="sonne-head">
        <div class="sonne-title">{html.escape(loc[page['titleKey']])}</div>
        <div class="sonne-sub">{html.escape(loc[page['subKey']])}</div>
      </div>
      <table class="fviii">
        <thead>
          <tr><th rowspan="2">{html.escape(loc['fviii.col_h'])}</th><th colspan="{len(eye_cols)}">{html.escape(loc['fviii.col_eye'])}</th></tr>
          <tr>{th_eyes}</tr>
        </thead>
        <tbody>{''.join(trs)}</tbody>
      </table>
      {extra_html}
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_dip_refraction_page(page, loc, w, h) -> str:
    # 1. Dip of horizon table (eye 2..14 m)
    dip_eyes = [2, 4, 5, 6, 8, 10, 12, 14]
    posts = loc["dip.posts"]
    dip_trs = []
    for e in dip_eyes:
        dip = 1.76 * math.sqrt(e)
        dist = 2.08 * math.sqrt(e)
        dip_trs.append(
            f"<tr><td class='dlon'>{e} m</td><td>−{dip:.1f}′</td><td>{dist:.1f} NM</td>"
            f"<td style='text-align:left;padding-left:10px;'>{html.escape(posts[str(e)])}</td></tr>"
        )
    dip_th = "".join(f"<th>{html.escape(x)}</th>" for x in loc["dip.hdr"])

    # 2. Bennett refraction table (two side-by-side columns: 3..18 deg & 20..90 deg)
    left_alts = [3, 4, 5, 6, 7, 8, 10, 12, 15, 18]
    right_alts = [20, 25, 30, 35, 40, 45, 55, 65, 75, 90]

    def bennett_r(h_deg: float) -> float:
        if h_deg >= 89.9:
            return 0.0
        arg = math.radians(h_deg + 7.31 / (h_deg + 4.4))
        return 1.0 / math.tan(arg)

    ref_trs = []
    for la, ra in zip(left_alts, right_alts):
        ref_trs.append(
            f"<tr><td class='dlon'>{la}°</td><td>−{bennett_r(la):.2f}′</td>"
            f"<td class='dlon'>{ra}°</td><td>−{bennett_r(ra):.2f}′</td></tr>"
        )
    ref_th = "".join(f"<th>{html.escape(x)}</th>" for x in loc["dip.rhdr"])

    # 3. Extra SD / Parallax / IE table
    ex_th = "".join(f"<th>{html.escape(x)}</th>" for x in loc["dip.extra_hdr"])
    ex_trs = "".join(
        "<tr>" + "".join(f"<td>{html.escape(str(c))}</td>" for c in row) + "</tr>"
        for row in loc["dip.extra_rows"]
    )

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}</style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <h1>{html.escape(loc[page['titleKey']])}</h1>
      <h2 style="margin-top:6px;">{html.escape(loc['dip.s1'])}</h2>
      <table class="conv" style="margin-top:4px;"><thead><tr>{dip_th}</tr></thead><tbody>{''.join(dip_trs)}</tbody></table>
      <h2 style="margin-top:18px;">{html.escape(loc['dip.s2'])}</h2>
      <table class="conv" style="margin-top:4px;"><thead><tr>{ref_th}</tr></thead><tbody>{''.join(ref_trs)}</tbody></table>
      <h2 style="margin-top:18px;">{html.escape(loc['dip.s3'])}</h2>
      <table class="kv" style="margin-top:4px;font-size:15px;"><thead><tr>{ex_th}</tr></thead><tbody>{ex_trs}</tbody></table>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_star_catalog_page(page, loc, w, h) -> str:
    stars = parse_nav_stars()
    s0, s1 = int(page["startIndex"]), int(page["endIndex"])
    hdr = "".join(f"<th>{html.escape(x)}</th>" for x in loc["cat.hdr"])
    trs = []
    for i in range(s0, min(s1, len(stars))):
        st = stars[i]
        cls = ' class="grp-end"' if ((i - s0 + 1) % 5 == 0) else ""
        trs.append(
            f"<tr{cls}><td class='cnt'>{i + 1:02d}</td>"
            f"<td style='text-align:left;padding-left:10px;font-weight:bold;'>{html.escape(st['name'])}</td>"
            f"<td>{fmt_dm(st['sha'], False)}</td><td>{fmt_change(st['d_sha'])}</td>"
            f"<td>{fmt_dm(st['dec'], True)}</td><td>{fmt_change(st['d_dec'])}</td>"
            f"<td>{st['vmag']:+.2f}</td>"
            f"<td>{st['hip']}</td></tr>"
        )
    below = ""
    if "noteKey" in page:
        below = f'<div class="callout" style="margin-top:20px;">{md_inline(loc[page["noteKey"]])}</div>'
    if "exampleRowsKey" in page:
        rows = "".join(
            f'<div class="example-row"><span class="k">{html.escape(k)}</span>'
            f'<span class="dots"></span><span class="v">{html.escape(v)}</span></div>'
            for k, v in loc[page["exampleRowsKey"]]
        )
        below += (f'<div class="example-box" style="margin-top:20px;"><div class="example-title">'
                  f'{html.escape(loc[page["exampleTitleKey"]])}</div>{rows}</div>')
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    table.starcat {{
      width: 100%; border-collapse: collapse;
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
      font-size: 14.8px; line-height: 1.32;
      border-top: 2px solid #1c1813; border-bottom: 2px solid #1c1813;
      margin-top: 8px;
    }}
    table.starcat th {{
      font-size: 14px; padding: 6px 5px;
      border-bottom: 1.6px solid #1c1813; border-right: 1px solid rgba(40,32,24,0.40);
      background: rgba(110,92,62,0.11); text-align: center;
    }}
    table.starcat td {{
      padding: 5.5px 6px; text-align: center;
      border-right: 1px solid rgba(40,32,24,0.28);
    }}
    table.starcat td.cnt {{
      font-weight: bold; border-right: 1.6px solid #1c1813;
      background: rgba(110,92,62,0.08); width: 46px;
    }}
    table.starcat tr.grp-end td {{ border-bottom: 1px solid rgba(40,32,24,0.45); }}
    table.starcat th:last-child, table.starcat td:last-child {{ border-right: none; }}
    </style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <div class="sonne-head">
        <div class="sonne-title">{html.escape(loc[page['titleKey']])}</div>
        <div class="sonne-sub">{html.escape(loc[page['subKey']])}</div>
      </div>
      <table class="starcat"><thead><tr>{hdr}</tr></thead><tbody>{''.join(trs)}</tbody></table>
      {below}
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


PARCHMENT_SRC = REPO_ROOT / "Books" / "morse-notepad" / "src" / "Sol.png"
# Region of Sol.png inside its printed rules (y=72/1148) and away from its edge vignette,
# centred on the eagle watermark (x=440) and cut to the 1024x1448 page aspect.
PARCHMENT_CROP = (66, 80, 815, 1140)
_parchment_cache = {}


def parchment_modulation(w: int, h: int):
    """Per-pixel paper modulation taken from Sol.png, normalised to mean 1 per channel.

    Multiplying a rendered page by it keeps the page's own paper colour and ink but gives the
    plain background Sol.png's mottling and its eagle/Kriegsmarine watermark.
    """
    key = (w, h)
    if key not in _parchment_cache:
        import numpy as np
        sol = Image.open(PARCHMENT_SRC).convert("RGB").crop(PARCHMENT_CROP)
        arr = np.asarray(sol.resize((w, h), Image.LANCZOS), dtype=np.float32)
        _parchment_cache[key] = arr / arr.reshape(-1, 3).mean(axis=0)
    return _parchment_cache[key]


def apply_parchment(rgb: Image.Image) -> Image.Image:
    import numpy as np
    page = np.asarray(rgb, dtype=np.float32)
    out = np.clip(page * parchment_modulation(rgb.width, rgb.height), 0, 255)
    return Image.fromarray(out.astype(np.uint8), "RGB")


def apply_paper_aging(img: Image.Image, side: str, seed: int) -> Image.Image:
    """Add the Sol.png parchment, subtle paper grain, edge warmth, and spine gutter shadow."""
    w, h = img.size
    rgb = apply_parchment(img.convert("RGB"))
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
    # Headless Edge occasionally exits 0 without writing the PNG when several instances
    # start at once (observed with Edge 158); a short retry recovers it.
    res = None
    for attempt in range(4):
        res = subprocess.run(cmd, capture_output=True, text=True, timeout=60)
        if res.returncode == 0 and png_path.exists():
            return
        time.sleep(0.5 + attempt)
    raise RuntimeError(f"Edge screenshot failed for {html_path.name} ({res.returncode}): {res.stderr}")


def load_font(size: int, bold: bool = False):
    if FRAKTUR_TTF_PATH.exists():
        return ImageFont.truetype(str(FRAKTUR_TTF_PATH), size)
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


def fit_cover_font(draw: ImageDraw.ImageDraw, text: str, max_size: int, max_width: int):
    size = max_size
    while size > 18:
        f = load_font(size, bold=True)
        bbox = draw.textbbox((0, 0), text, font=f)
        if (bbox[2] - bbox[0]) <= max_width:
            return f
        size -= 2
    return load_font(18, bold=True)


def generate_pbr_textures(out_dir: Path, locales_map: dict, cover_theme: str = "sonne"):
    """Generate authentic 1942 Kriegsmarine hardcover PBR textures (albedo, normal, paper edge)."""
    rng = random.Random({"astronav": 19420655, "jahrbuch": 19391945, "logbook": 19420301, "mhr1": 19420111}.get(cover_theme, 19420906))
    # Distinct Kriegsmarine cloth bindings: slate-navy for M.Dv. 906, deep oxblood-burgundy for M.Dv. 655
    if cover_theme == "astronav":
        base_rgb = (56, 24, 26)
        back_rgb = (50, 21, 23)
    elif cover_theme == "jahrbuch":
        # Moss-green Seewarte cloth for the Nautisches Jahrbuch
        base_rgb = (34, 44, 30)
        back_rgb = (30, 39, 27)
    elif cover_theme == "logbook":
        # Black-brown oilcloth of a working observation book
        base_rgb = (30, 26, 22)
        back_rgb = (27, 23, 20)
    elif cover_theme == "mhr1":
        # Tobacco-brown cloth for the slide rule manual, close to its wooden case
        base_rgb = (62, 42, 24)
        back_rgb = (55, 37, 21)
    else:
        base_rgb = (28, 36, 44)
        back_rgb = (26, 33, 40)

    # 1. Normal and metallic/smoothness maps are derived from the finished albedo by
    #    Tools/build_cover_pbr.py (called from compile_book), so foil and relief line up exactly.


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

    # 3. Localized front hardcover albedo (1024x1024) — dark Kriegsmarine linen with gold/cream print
    cw, ch = 1024, 1024
    br, bg, bb = base_rgb
    for lang, loc in locales_map.items():
        cov = Image.new("RGB", (cw, ch), (br, bg, bb))
        cdraw = ImageDraw.Draw(cov)
        # Subtle cloth variation + worn spine/edges
        for y in range(0, ch, 4):
            v = rng.randint(-4, 4)
            cdraw.line([(0, y), (cw, y)], fill=(max(0, br + v), max(0, bg + v), max(0, bb + v)), width=4)
        # Worn edge highlights
        for i in range(28):
            t = (1.0 - i / 28.0) ** 2
            lift = int(24 * t)
            col = (min(255, br + lift), min(255, bg + lift), min(255, bb + lift))
            cdraw.rectangle([i, i, cw - 1 - i, ch - 1 - i], outline=col)
        # Spine hinge crease on left
        for x in range(44, 62):
            dark = int(14 * math.sin((x - 44) / 18.0 * math.pi))
            cdraw.line([(x, 0), (x, ch)], fill=(max(6, br - 4 - dark), max(6, bg - 4 - dark), max(6, bb - 4 - dark)))

        # Embossed gold-cream double frame
        gold = (212, 188, 128)
        gold_dim = (158, 138, 92)
        cdraw.rectangle([76, 56, cw - 56, ch - 56], outline=gold, width=4)
        cdraw.rectangle([88, 68, cw - 68, ch - 68], outline=gold_dim, width=2)

        max_cover_w = (cw - 68) - 88 - 56  # Inside inner gold border with padding
        f_top = fit_cover_font(cdraw, loc["cover.top"], 38, max_cover_w)
        cx = (76 + cw - 56) // 2

        cdraw.text((cx, 126), loc["cover.top"], fill=gold, font=f_top, anchor="mm")

        ey = 305
        if cover_theme in ("astronav", "logbook"):
            # Stylized C. Plath Marine Sextant + Celestial North Star emblem
            cdraw.ellipse([cx - 88, ey - 88, cx + 88, ey + 88], outline=gold, width=3)
            cdraw.ellipse([cx - 76, ey - 76, cx + 76, ey + 76], outline=gold_dim, width=1)
            # Sextant A-frame + graduated limb arc
            pivot = (cx, ey - 52)
            left_foot = (cx - 52, ey + 46)
            right_foot = (cx + 52, ey + 46)
            cdraw.line([pivot, left_foot], fill=gold, width=4)
            cdraw.line([pivot, right_foot], fill=gold, width=4)
            cdraw.line([(cx - 32, ey + 10), (cx + 32, ey + 10)], fill=gold_dim, width=3)
            cdraw.arc([cx - 98, ey - 106, cx + 98, ey + 64], start=56, end=124, fill=gold, width=6)
            # Index arm
            cdraw.line([pivot, (cx + 22, ey + 60)], fill=(236, 214, 152), width=4)
            # Telescope bar
            cdraw.line([(cx - 46, ey - 8), (cx + 24, ey + 4)], fill=gold, width=5)
            # Pivot cap & North Star
            cdraw.ellipse([cx - 8, ey - 60, cx + 8, ey - 44], fill=(br, bg, bb), outline=gold, width=3)
            cdraw.polygon([(cx, ey - 84), (cx + 5, ey - 72), (cx + 16, ey - 68), (cx + 5, ey - 64),
                           (cx, ey - 54), (cx - 5, ey - 64), (cx - 16, ey - 68), (cx - 5, ey - 72)], fill=gold)
        elif cover_theme == "jahrbuch":
            # Sun disc with 16 rays over the vernal-equinox sign: the two almanac arguments (Sun, Aries)
            cdraw.ellipse([cx - 88, ey - 88, cx + 88, ey + 88], outline=gold, width=3)
            for k in range(16):
                a = k * math.pi / 8.0
                r_in, r_out = 40, (78 if k % 2 == 0 else 64)
                cdraw.line([(cx + r_in * math.cos(a), ey + r_in * math.sin(a)),
                            (cx + r_out * math.cos(a), ey + r_out * math.sin(a))], fill=gold, width=4)
            cdraw.ellipse([cx - 32, ey - 32, cx + 32, ey + 32], fill=gold)
            cdraw.ellipse([cx - 22, ey - 22, cx + 22, ey + 22], fill=(br, bg, bb), outline=gold, width=2)
            cdraw.arc([cx - 13, ey - 12, cx + 1, ey + 4], start=180, end=360, fill=gold, width=3)
            cdraw.arc([cx - 1, ey - 12, cx + 13, ey + 4], start=180, end=360, fill=gold, width=3)
            cdraw.line([(cx, ey - 4), (cx, ey + 14)], fill=gold, width=3)
        elif cover_theme == "mhr1":
            # The slide rule with its inner cylinder drawn out, over the zig-zag of the scheme
            cdraw.ellipse([cx - 88, ey - 88, cx + 88, ey + 88], outline=gold, width=3)
            cdraw.ellipse([cx - 78, ey - 78, cx + 78, ey + 78], outline=gold_dim, width=1)
            zig = [(cx - 60, ey - 32), (cx + 60, ey - 14), (cx - 60, ey + 14), (cx + 60, ey + 32)]
            cdraw.line(zig, fill=gold_dim, width=3)
            for x0, y0, x1, y1 in ((-14, -70, 14, -60), (-20, -58, 20, -52), (-15, -52, 15, -6),
                                   (-19, -6, 19, 46), (-21, 48, 21, 68)):
                cdraw.rectangle([cx + x0, ey + y0, cx + x1, ey + y1], fill=(br, bg, bb), outline=gold, width=3)
            for k in range(5):
                cdraw.line([(cx - 11, ey - 42 + k * 8), (cx + 11, ey - 44 + k * 8)], fill=gold, width=2)
            cdraw.rectangle([cx - 11, ey + 2, cx + 11, ey + 22], outline=gold_dim, width=2)
            cdraw.polygon([(cx, ey + 9), (cx + 6, ey + 19), (cx - 6, ey + 19)], fill=gold)
        else:
            # Stylized Kriegsmarine RDF compass rose emblem
            cdraw.ellipse([cx - 86, ey - 86, cx + 86, ey + 86], outline=gold, width=3)
            cdraw.ellipse([cx - 72, ey - 72, cx + 72, ey + 72], outline=gold_dim, width=2)
            cdraw.polygon([(cx, ey - 76), (cx + 14, ey - 10), (cx, ey), (cx - 14, ey - 10)], fill=gold)
            cdraw.polygon([(cx, ey + 76), (cx + 14, ey + 10), (cx, ey), (cx - 14, ey + 10)], outline=gold)
            cdraw.polygon([(cx + 76, ey), (cx + 10, ey - 14), (cx, ey), (cx + 10, ey + 14)], fill=gold)
            cdraw.polygon([(cx - 76, ey), (cx - 10, ey - 14), (cx, ey), (cx - 10, ey + 14)], outline=gold)
            cdraw.ellipse([cx - 10, ey - 10, cx + 10, ey + 10], fill=(br, bg, bb), outline=gold, width=3)

        # Title lines
        lines = loc["cover.main"].split("\n")
        f_main = load_font(68, bold=True)
        for line in lines:
            cand = fit_cover_font(cdraw, line, 68, max_cover_w)
            if cand.size < f_main.size:
                f_main = cand
        ty = 485
        for line in lines:
            cdraw.text((cx, ty), line, fill=gold, font=f_main, anchor="mm")
            ty += 80

        f_sub = fit_cover_font(cdraw, loc["cover.sub"], 34, max_cover_w)
        f_bot = fit_cover_font(cdraw, loc["cover.bottom"], 30, max_cover_w)
        cdraw.line([(cx - 210, ty + 18), (cx + 210, ty + 18)], fill=gold_dim, width=3)
        cdraw.text((cx, ty + 64), loc["cover.sub"], fill=(218, 204, 162), font=f_sub, anchor="mm")
        cdraw.text((cx, ch - 122), loc["cover.bottom"], fill=gold_dim, font=f_bot, anchor="mm")

        cov.save(out_dir / f"cover_{lang}.png")

    # 4. Back/spine plain cloth texture (512x512)
    bkr, bkg, bkb = back_rgb
    back = Image.new("RGB", (512, 512), (bkr, bkg, bkb))
    bdraw = ImageDraw.Draw(back)
    for y in range(0, 512, 4):
        v = rng.randint(-4, 4)
        bdraw.line([(0, y), (512, y)], fill=(max(0, bkr + v), max(0, bkg + v), max(0, bkb + v)), width=4)
    bdraw.rectangle([28, 28, 484, 484], outline=(112, 96, 66), width=2)
    back.save(out_dir / "cover_back.png")


# Observation logbook form geometry. Must match SightLogbookPainter (Source/UI) which writes the
# live sextant values in graphite at ValueX / FirstRowTopY + row * RowStepY on these pages.
SIGHT_FORM_VALUE_X = 470
SIGHT_FORM_FIRST_ROW_TOP = 300
SIGHT_FORM_ROW_STEP = 72
SIGHT_FORM_RIGHT_X = 930


def render_sight_form_page(page, loc, w, h) -> str:
    """Blank Rechenformular page: printed labels with ruled answer lines, values filled in-game."""
    labels = loc[page["rowsKey"]]
    rows = []
    for i, label in enumerate(labels):
        top = SIGHT_FORM_FIRST_ROW_TOP + i * SIGHT_FORM_ROW_STEP
        rows.append(
            f'<div class="sf-num" style="top:{top}px;">{i + 1:02d}</div>'
            f'<div class="sf-label" style="top:{top}px;">{html.escape(label)}</div>'
            f'<div class="sf-line" style="top:{top + 42}px;left:{SIGHT_FORM_VALUE_X - 8}px;'
            f'width:{SIGHT_FORM_RIGHT_X - SIGHT_FORM_VALUE_X + 8}px;"></div>'
        )
    note_top = SIGHT_FORM_FIRST_ROW_TOP + len(labels) * SIGHT_FORM_ROW_STEP + 30
    note = loc.get(page.get("noteKey", ""), "")
    note_html = (f'<div class="callout" style="position:absolute;left:96px;right:84px;top:{note_top}px;">'
                 f'{md_inline(note)}</div>') if note else ""
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    .sf-num, .sf-label {{ position: absolute; height: 48px; line-height: 48px; }}
    .sf-num {{ left: 96px; width: 40px; font-size: 15px; color: #6c5d4a; }}
    .sf-label {{ left: 140px; width: {SIGHT_FORM_VALUE_X - 160}px; font-size: 19px; color: #2a241d;
                 white-space: nowrap; overflow: hidden; }}
    .sf-line {{ position: absolute; height: 0; border-bottom: 1.4px dotted #6c5d4a; }}
    .sf-head {{ position: absolute; left: 96px; right: 84px; top: 200px; font-size: 15px; color: #3a3024;
                border-top: 1.5px solid #3a3126; border-bottom: 1px solid rgba(58,49,38,0.45);
                padding: 6px 0; letter-spacing: 1.2px; }}
    </style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <h1>{html.escape(loc[page['titleKey']])}</h1>
      <div class="sf-head">{html.escape(loc[page['subKey']])}</div>
      {"".join(rows)}
      {note_html}
    </div></body></html>"""


ALMANAC_PAGE_RENDERERS = (
    "almanac_increments", "almanac_tafel_f0", "almanac_polaris_main", "almanac_polaris_interp", "almanac_stars58",
    "almanac_aries", "almanac_sun", "almanac_moon", "almanac_planet", "almanac_twilight", "almanac_divider",
)


def render_almanac_page(kind, page, loc, w, h) -> str:
    """Render a printed almanac table with the page-specific layout."""
    import almanac_book_pages  # lazy: needs pypdf only when a book actually uses these pages
    fn = getattr(almanac_book_pages, "render_" + kind + "_page")
    if kind in ("almanac_polaris_interp", "almanac_divider"):
        return fn(page, loc, w, h, common_css, md_inline)
    return fn(page, loc, w, h, common_css)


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
    generate_pbr_textures(compiled_root, locales_map, book_cfg.get("coverTheme", "sonne"))
    import build_cover_pbr  # lazy: numpy is only needed for the cover surface maps
    build_cover_pbr.build_book(book_id)

    # Pages marked "shared": true are language-neutral (numeric almanac tables). They are rendered
    # once into compiled/common/ and DeskBookRig falls back to that folder, so a 100+ page table
    # volume is not tripled across ru/de/en.
    common_out = compiled_root / "common"
    has_shared = any(p.get("shared") for p in book_cfg["pages"])
    if has_shared:
        common_out.mkdir(parents=True, exist_ok=True)

    with tempfile.TemporaryDirectory(prefix="rn_book_") as tmp:
        tmp_dir = Path(tmp)
        for lang_no, lang in enumerate(langs):
            loc = locales_map[lang]
            lang_out = compiled_root / lang
            lang_out.mkdir(parents=True, exist_ok=True)
            tasks = []
            toc_entries = []
            toc_page_index = -1

            for idx, page in enumerate(book_cfg["pages"]):
                kind = page["kind"]
                shared = bool(page.get("shared"))
                if shared:
                    stale = lang_out / f"p{idx:02d}.jpg"
                    if stale.exists():
                        stale.unlink()
                    if lang_no > 0:
                        continue
                elif has_shared:
                    # A page that became language-specific must not linger in common/.
                    stale = common_out / f"p{idx:02d}.jpg"
                    if stale.exists():
                        stale.unlink()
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
                elif kind == "fviii_table":
                    doc = render_fviii_table_page(page, loc, w, h)
                elif kind == "ab_table":
                    doc = render_ab_table_page(page, loc, w, h)
                elif kind == "dip_refraction_page":
                    doc = render_dip_refraction_page(page, loc, w, h)
                elif kind == "star_catalog_page":
                    doc = render_star_catalog_page(page, loc, w, h)
                elif kind == "sight_form":
                    doc = render_sight_form_page(page, loc, w, h)
                elif kind.startswith("ftafel_"):
                    import ftafel_pages
                    doc = ftafel_pages.render(page, w, h, common_css)
                elif kind in ALMANAC_PAGE_RENDERERS:
                    doc = render_almanac_page(kind, page, loc, w, h)
                else:
                    raise ValueError(f"Unknown page kind: {kind}")

                html_file = tmp_dir / f"{lang}_p{idx:02d}.html"
                png_file = tmp_dir / f"{lang}_p{idx:02d}.png"
                jpg_file = (common_out if shared else lang_out) / f"p{idx:02d}.jpg"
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
                tmp_jpg = tmp_dir / f"{lang}_p{idx:02d}.out.jpg"
                aged.save(tmp_jpg, format="JPEG", quality=88, optimize=True)
                os.replace(tmp_jpg, jpg_file)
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
        if has_shared:
            common_kb = sum(p.stat().st_size for p in common_out.glob("*.jpg")) / 1024.0
            print(f"[build-books]   common: {common_kb:.0f} KB")

    print(f"[build-books] Done: {compiled_root}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--book", default="elektra-sonne")
    ap.add_argument("--lang", nargs="*", default=None)
    args = ap.parse_args()
    compile_book(args.book, args.lang)


if __name__ == "__main__":
    main()
