#!/usr/bin/env python3
"""
High-precision HTML page renderers for SH5 / Kriegsmarine 1939-1945 astronomical tables:
  - GHA increments & d-corrections (Almanac p.73)
  - Tafel F-0 LHA <-> t_a, Delta-t (Almanac p.79)
  - Polaris altitude correction for latitude & intermediate minutes (Almanac p.80-81)
  - 58 Navigational Stars List 1 + List 2 with upper-culmination latitude zones (Almanac p.75, 77)
  - Nautisches Jahrbuch 1939-1945: Aries GHA (23 pp), Sun GHA/Dec/d/SD (46 pp),
    Nautical Twilight Northern (20 pp) & Southern (20 pp) Latitudes,
    Moon GHA/Dec every 6 h and daily HP (exported from AstroMath by Dev/MoonAlmanacExport)
"""
import html
import json
import math
from datetime import date, timedelta
from pathlib import Path

from astro_epoch import polaris_distance_arcmin, star_sha_dec
from sh5_pdf_extract import (
    MONTHS_EN,
    YEARS,
    extract_58_stars,
    extract_aries_pages,
    extract_increments_table,
    extract_tafel_f0,
    extract_twilight_pages,
)

_CACHE = {}

# Per-degree table differences offered by the Polaris interpolation table (0.1'..1.1').
# With p = 60.7' the largest one-degree step of p*cos(LHA) is p*pi/180 = 1.06'.
POLARIS_INTERP_STEPS = [k / 10.0 for k in range(1, 12)]


SUN_DATA = Path(__file__).resolve().parent.parent / "Books" / "nautisches-jahrbuch" / "data" / "sun-1939-1945.json"


def load_sun_pages():
    """46 Sun pages generated from JPL DE421 by Tools/solar-sight/build_sun_ephemeris.py."""
    return json.loads(SUN_DATA.read_text(encoding="utf-8"))["pages"]


def _step(tenths: int) -> str:
    """Signed four-hour step in arcminutes with a typographic minus."""
    return ("−" if tenths < 0 else "+") + f"{abs(tenths) / 10:.1f}"


def _mm(minutes: str) -> str:
    """Almanac minutes as printed: always two integer digits ('0.8' -> '00.8')."""
    return f"{float(minutes):04.1f}"


def _fmt_dm(deg: float, signed: bool) -> str:
    sign = ("+" if deg >= 0 else "−") if signed else ""
    a = abs(deg)
    d = int(a)
    m = round((a - d) * 60.0, 1)
    if m >= 60.0:
        d, m = d + 1, 0.0
    return f"{sign}{d}°{m:04.1f}′"


def polaris_tables():
    """
    Polaris altitude-correction tables for the GAME sky (catalog 1926.0 precessed to J1942.0).

    The SH5 almanac (p.80-81) prints the same layout but was computed for p = 44'
    (a modern Polaris); with the mod's 1942 sky that would bias latitude by up to 17'.
    The layout (LHA quadrants, sign rule, interpolation by minutes of LHA) is kept 1:1.
    Returns (p_arcmin, main_rows[(I, IV, corr, II, III)], interp_rows[(minutes, [values])]).
    """
    p_arc = polaris_distance_arcmin()
    main_rows = []
    for q1 in range(0, 91):
        corr = p_arc * math.cos(math.radians(q1))
        main_rows.append((q1, 360 - q1, f"{corr:.1f}", 180 - q1, 180 + q1))
    interp_rows = []
    for mins in range(5, 60, 5):
        interp_rows.append((mins, [f"{d * mins / 60.0:.1f}" for d in POLARIS_INTERP_STEPS]))
    return p_arc, main_rows, interp_rows


def _get(key, fn):
    if key not in _CACHE:
        _CACHE[key] = fn()
    return _CACHE[key]


def _fmt_date_short(month: int, day: int) -> str:
    return f"{day:02d}.{month:02d}"


def render_almanac_increments_page(page, loc, w, h, common_css) -> str:
    inc = _get("increments", extract_increments_table)

    # Top-left: 1..3h GHA increments
    hr_rows = "".join(
        f"<tr><td class='cnt'>{hr} h</td><td>{a}</td><td>{s}</td></tr>"
        for hr, a, s in inc["hour_gha"]
    )

    # Top-right: hourly d-corrections (0.1..2.0 and 2.1..4.0)
    d1_th = "".join(f"<th>{d:.1f}</th>" for d in inc["d_cols_hr_1"])
    d2_th = "".join(f"<th>{d:.1f}</th>" for d in inc["d_cols_hr_2"])
    d1_tr = "".join(
        f"<tr><td class='cnt'>{i + 1}h</td>" + "".join(f"<td>{v}</td>" for v in row) + "</tr>"
        for i, row in enumerate(inc["hour_d_1"])
    )
    d2_tr = "".join(
        f"<tr><td class='cnt'>{i + 1}h</td>" + "".join(f"<td>{v}</td>" for v in row) + "</tr>"
        for i, row in enumerate(inc["hour_d_2"])
    )

    # Bottom two side-by-side 30-row tables (1..30 and 31..60 min/sec)
    dm_th = "".join(f"<th>{d:.1f}</th>" for d in inc["d_cols_min"])

    def build_half(start_i, end_i):
        out = []
        for idx in range(start_i, end_i):
            r = inc["min_rows"][idx]
            cls = ' class="grp-end"' if (r["m"] % 5 == 0) else ""
            d_tds = "".join(f"<td>{v}</td>" for v in r["d_vals"])
            out.append(
                f"<tr{cls}><td class='cnt'>{r['m']:02d}</td>"
                f"<td class='ang'>{r['aries']}</td><td class='ang'>{r['sun']}</td>{d_tds}</tr>"
            )
        return "".join(out)

    left_body = build_half(0, 30)
    right_body = build_half(30, 60)

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    .top-grid {{ display: flex; gap: 12px; align-items: stretch; margin-top: 4px; }}
    .top-left {{ flex: 0 0 218px; }}
    .top-right {{ flex: 1; }}
    table.inc {{
      width: 100%; border-collapse: collapse;
      font-family: "KriegsmarineFraktur1939", serif;
      border-top: 1.8px solid #1c1813; border-bottom: 1.8px solid #1c1813;
    }}
    table.inc th {{
      background: rgba(110,92,62,0.12);
      border-bottom: 1.3px solid #1c1813;
      border-right: 1px solid rgba(40,32,24,0.35);
      text-align: center; font-weight: bold;
    }}
    table.inc td {{
      text-align: center;
      border-right: 1px solid rgba(40,32,24,0.24);
    }}
    table.inc td.cnt {{
      font-weight: bold; background: rgba(110,92,62,0.09);
      border-right: 1.3px solid #1c1813;
    }}
    table.inc th:last-child, table.inc td:last-child {{ border-right: none; }}
    table.inc-hr {{ font-size: 11.5px; line-height: 1.25; }}
    table.inc-hr th {{ padding: 3px 2px; font-size: 11px; }}
    table.inc-hr td {{ padding: 3.5px 2px; }}
    table.inc-dhr {{ font-size: 9.4px; line-height: 1.15; }}
    table.inc-dhr th {{ padding: 2px 1px; font-size: 9.0px; }}
    table.inc-dhr td {{ padding: 2.2px 1px; }}
    .mid-grid {{ display: flex; gap: 10px; margin-top: 10px; }}
    .mid-col {{ flex: 1; }}
    table.inc-min {{ font-size: 9.6px; line-height: 1.16; }}
    table.inc-min th {{ padding: 2.5px 1px; font-size: 8.8px; }}
    table.inc-min td {{ padding: 2.5px 1px; }}
    table.inc-min td.cnt {{ width: 22px; }}
    table.inc-min td.ang {{ width: 52px; font-weight: bold; }}
    table.inc-min tr.grp-end td {{ border-bottom: 1px solid rgba(40,32,24,0.48); }}
    .inc-note {{ margin-top: 8px; font-size: 12.2px; color: #3a3024; text-align: center; }}
    </style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <div class="sonne-head" style="margin-bottom:6px;padding-bottom:6px;">
        <div class="sonne-title" style="font-size:21px;">{html.escape(loc[page['titleKey']])}</div>
        <div class="sonne-sub" style="font-size:13px;">{html.escape(loc[page['subKey']])}</div>
      </div>
      <div class="top-grid">
        <div class="top-left">
          <table class="inc inc-hr">
            <thead>
              <tr><th rowspan="2">{html.escape(loc['inc.hr'])}</th><th colspan="2">{html.escape(loc['inc.gha'])}</th></tr>
              <tr><th>γ (Aries)</th><th>{html.escape(loc['inc.sun'])}</th></tr>
            </thead>
            <tbody>{hr_rows}</tbody>
          </table>
        </div>
        <div class="top-right">
          <table class="inc inc-dhr">
            <thead>
              <tr><th>h</th><th colspan="20">{html.escape(loc['inc.d_hr'])} (0.1′–2.0′)</th></tr>
              <tr><th>d</th>{d1_th}</tr>
            </thead>
            <tbody>{d1_tr}</tbody>
            <thead>
              <tr><th>d</th>{d2_th}</tr>
            </thead>
            <tbody>{d2_tr}</tbody>
          </table>
        </div>
      </div>
      <div class="mid-grid">
        <div class="mid-col">
          <table class="inc inc-min">
            <thead>
              <tr><th rowspan="2">{html.escape(loc['inc.ms'])}</th><th>γ</th><th>{html.escape(loc['inc.sun'])}</th><th colspan="10">{html.escape(loc['inc.d_min'])}</th></tr>
              <tr><th>° ′ / ′ ″</th><th>° ′ / ′ ″</th>{dm_th}</tr>
            </thead>
            <tbody>{left_body}</tbody>
          </table>
        </div>
        <div class="mid-col">
          <table class="inc inc-min">
            <thead>
              <tr><th rowspan="2">{html.escape(loc['inc.ms'])}</th><th>γ</th><th>{html.escape(loc['inc.sun'])}</th><th colspan="10">{html.escape(loc['inc.d_min'])}</th></tr>
              <tr><th>° ′ / ′ ″</th><th>° ′ / ′ ″</th>{dm_th}</tr>
            </thead>
            <tbody>{right_body}</tbody>
          </table>
        </div>
      </div>
      <div class="inc-note">{html.escape(loc['inc.note'])}</div>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_almanac_tafel_f0_page(page, loc, w, h, common_css) -> str:
    lha_rows, dt_list = _get("tafel_f0", extract_tafel_f0)

    def build_lha(start_i, end_i):
        trs = []
        for idx in range(start_i, end_i):
            q1, q4, ta1, ta2, q2, q3 = lha_rows[idx]
            cls = ' class="grp-end"' if (q1 % 5 == 0) else ""
            trs.append(
                f"<tr{cls}><td>{q1}</td><td>{q4}</td>"
                f"<td class='ta'>{ta1}</td><td class='ta'>{ta2}</td>"
                f"<td>{q2}</td><td>{q3}</td></tr>"
            )
        return "".join(trs)

    left_lha = build_lha(0, 46)
    right_lha = build_lha(46, 91)

    # Delta-t: 120 entries in 3 columns x 40 rows
    dt_trs = []
    for r in range(40):
        cls = ' class="grp-end"' if ((r + 1) % 5 == 0) else ""
        s1, a1 = dt_list[r]
        s2, a2 = dt_list[r + 40]
        s3, a3 = dt_list[r + 80]
        dt_trs.append(
            f"<tr{cls}><td>{a1}</td><td class='sec'>{s1}</td>"
            f"<td>{a2}</td><td class='sec'>{s2}</td>"
            f"<td>{a3}</td><td class='sec'>{s3}</td></tr>"
        )

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    .f0-grid {{ display: flex; gap: 10px; margin-top: 6px; align-items: flex-start; }}
    .f0-lha {{ flex: 1.05; }}
    .f0-dt {{ flex: 0.90; }}
    table.f0 {{
      width: 100%; border-collapse: collapse;
      font-family: "KriegsmarineFraktur1939", serif;
      font-size: 11.2px; line-height: 1.18;
      border-top: 1.8px solid #1c1813; border-bottom: 1.8px solid #1c1813;
    }}
    table.f0 th {{
      background: rgba(110,92,62,0.12);
      border-bottom: 1.4px solid #1c1813;
      border-right: 1px solid rgba(40,32,24,0.36);
      padding: 3.5px 2px; font-size: 10.6px; text-align: center;
    }}
    table.f0 td {{
      padding: 2.35px 2px; text-align: center;
      border-right: 1px solid rgba(40,32,24,0.24);
    }}
    table.f0 td.ta, table.f0 td.sec {{
      font-weight: bold; background: rgba(110,92,62,0.08);
    }}
    table.f0 tr.grp-end td {{ border-bottom: 1px solid rgba(40,32,24,0.46); }}
    table.f0 th:last-child, table.f0 td:last-child {{ border-right: none; }}
    .f0-box {{
      margin-top: 10px; padding: 8px 12px;
      border: 1.2px solid rgba(40,32,24,0.5);
      background: rgba(110,92,62,0.07);
      font-size: 12.6px; line-height: 1.38;
    }}
    </style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <div class="sonne-head" style="margin-bottom:6px;padding-bottom:6px;">
        <div class="sonne-title" style="font-size:21px;">{html.escape(loc[page['titleKey']])}</div>
        <div class="sonne-sub" style="font-size:13px;">{html.escape(loc[page['subKey']])}</div>
      </div>
      <div class="f0-grid">
        <div class="f0-lha">
          <table class="f0">
            <thead>
              <tr><th>I</th><th>IV</th><th colspan="2">t<sub>a</sub> (h:m)</th><th>II</th><th>III</th></tr>
              <tr><th colspan="2">LHA (0–45°)</th><th>I/IV</th><th>II/III</th><th colspan="2">LHA (135–225°)</th></tr>
            </thead>
            <tbody>{left_lha}</tbody>
          </table>
        </div>
        <div class="f0-lha">
          <table class="f0">
            <thead>
              <tr><th>I</th><th>IV</th><th colspan="2">t<sub>a</sub> (h:m)</th><th>II</th><th>III</th></tr>
              <tr><th colspan="2">LHA (46–90°)</th><th>I/IV</th><th>II/III</th><th colspan="2">LHA (90–270°)</th></tr>
            </thead>
            <tbody>{right_lha}</tbody>
          </table>
        </div>
        <div class="f0-dt">
          <table class="f0">
            <thead>
              <tr><th colspan="6">Δt (′ ↔ s)</th></tr>
              <tr><th>′</th><th>s</th><th>′</th><th>s</th><th>′</th><th>s</th></tr>
            </thead>
            <tbody>{''.join(dt_trs)}</tbody>
          </table>
          <div class="f0-box">{html.escape(loc['f0.rule'])}</div>
        </div>
      </div>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_almanac_polaris_main_page(page, loc, w, h, common_css) -> str:
    _, main_rows, _ = _get("polaris", polaris_tables)

    def build_half(start_i, end_i):
        trs = []
        for idx in range(start_i, end_i):
            q1, q4, corr, q2, q3 = main_rows[idx]
            cls = ' class="grp-end"' if (q1 % 5 == 0) else ""
            trs.append(
                f"<tr{cls}><td>{q1}°</td><td>{q4}°</td>"
                f"<td class='corr'>{corr}′</td>"
                f"<td>{q2}°</td><td>{q3}°</td></tr>"
            )
        return "".join(trs)

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    .pol-grid {{ display: flex; gap: 16px; margin-top: 8px; }}
    .pol-col {{ flex: 1; }}
    table.pol {{
      width: 100%; border-collapse: collapse;
      font-family: "KriegsmarineFraktur1939", serif;
      font-size: 12.6px; line-height: 1.18;
      border-top: 1.8px solid #1c1813; border-bottom: 1.8px solid #1c1813;
    }}
    table.pol th {{
      background: rgba(110,92,62,0.12);
      border-bottom: 1.4px solid #1c1813;
      border-right: 1px solid rgba(40,32,24,0.36);
      padding: 4px 3px; font-size: 11.8px; text-align: center;
    }}
    table.pol td {{
      padding: 2.35px 3px; text-align: center;
      border-right: 1px solid rgba(40,32,24,0.24);
    }}
    table.pol td.corr {{
      font-weight: bold; background: rgba(110,92,62,0.10);
      border-left: 1.4px solid #1c1813; border-right: 1.4px solid #1c1813;
      width: 78px;
    }}
    table.pol tr.grp-end td {{ border-bottom: 1px solid rgba(40,32,24,0.45); }}
    table.pol th:last-child, table.pol td:last-child {{ border-right: none; }}
    .pol-sign {{ font-size: 11px; color: #7a1c14; }}
    </style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <div class="sonne-head" style="margin-bottom:6px;padding-bottom:6px;">
        <div class="sonne-title" style="font-size:21px;">{html.escape(loc[page['titleKey']])}</div>
        <div class="sonne-sub" style="font-size:13.2px;">{html.escape(loc[page['subKey']])}</div>
      </div>
      <div class="pol-grid">
        <div class="pol-col">
          <table class="pol">
            <thead>
              <tr><th colspan="2">LHA I / IV <span class="pol-sign">(−)</span></th><th rowspan="2">Δh (′)</th><th colspan="2">LHA II / III <span class="pol-sign">(+)</span></th></tr>
              <tr><th>I (0–45)</th><th>IV (360–315)</th><th>II (180–135)</th><th>III (180–225)</th></tr>
            </thead>
            <tbody>{build_half(0, 46)}</tbody>
          </table>
        </div>
        <div class="pol-col">
          <table class="pol">
            <thead>
              <tr><th colspan="2">LHA I / IV <span class="pol-sign">(−)</span></th><th rowspan="2">Δh (′)</th><th colspan="2">LHA II / III <span class="pol-sign">(+)</span></th></tr>
              <tr><th>I (46–90)</th><th>IV (314–270)</th><th>II (134–90)</th><th>III (226–270)</th></tr>
            </thead>
            <tbody>{build_half(46, 91)}</tbody>
          </table>
        </div>
      </div>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_almanac_polaris_interp_page(page, loc, w, h, common_css, md_inline) -> str:
    _, _, interp_rows = _get("polaris", polaris_tables)
    cols = [f"{d:.1f}′" for d in POLARIS_INTERP_STEPS]
    th_cols = "".join(f"<th>{c}</th>" for c in cols)
    trs = []
    for mins, vals in interp_rows:
        tds = "".join(f"<td>{v}′</td>" for v in vals)
        trs.append(f"<tr><td class='dlon'>{mins}′</td>{tds}</tr>")

    ex_rows = "".join(
        f'<div class="example-row"><span class="k">{html.escape(r[0])}</span>'
        f'<span class="dots"></span><span class="v">{html.escape(r[1])}</span></div>'
        for r in loc["pol.ex_rows"]
    )
    culm_rows = "".join(
        f"<tr><td style='font-weight:bold;'>{html.escape(r[0])}</td><td>{html.escape(r[1])}</td><td>{html.escape(r[2])}</td></tr>"
        for r in loc["pol.culm_rows"]
    )
    culm_th = "".join(f"<th>{html.escape(x)}</th>" for x in loc["pol.culm_hdr"])

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}</style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <h1>{html.escape(loc[page['titleKey']])}</h1>
      <div class="num-item"><span class="num">1.</span>{md_inline(loc['pol.n1'])}</div>
      <table class="conv" style="margin-top:8px;">
        <thead>
          <tr><th rowspan="2">{html.escape(loc['pol.col_m'])}</th><th colspan="{len(cols)}">{html.escape(loc['pol.col_inc'])}</th></tr>
          <tr>{th_cols}</tr>
        </thead>
        <tbody>{''.join(trs)}</tbody>
      </table>
      <div class="example-box" style="margin-top:16px;">
        <div class="example-title">{html.escape(loc['pol.ex_title'])}</div>
        {ex_rows}
      </div>
      <h2 style="margin-top:18px;">{html.escape(loc['pol.culm_title'])}</h2>
      <div class="num-item"><span class="num">2.</span>{md_inline(loc['pol.n2'])}</div>
      <table class="kv" style="margin-top:6px;font-size:15px;">
        <thead><tr>{culm_th}</tr></thead>
        <tbody>{culm_rows}</tbody>
      </table>
      <div class="callout" style="margin-top:14px;">{md_inline(loc['pol.callout'])}</div>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_almanac_stars58_page(page, loc, w, h, common_css) -> str:
    l1, l2 = _get("stars58", extract_58_stars)
    stars = l1 if int(page.get("listIndex", 1)) == 1 else l2
    hdr = "".join(f"<th>{html.escape(x)}</th>" for x in loc["cat58.hdr"])
    compact = len(stars) > 26
    font_sz = "12.4px" if compact else "14.6px"
    pad_y = "3.4px" if compact else "7.2px"

    trs = []
    for i, st in enumerate(stars):
        cls = ' class="grp-end"' if ((i + 1) % 5 == 0) else ""
        # SHA/Dec come from the mod's own sky (J1942.0) so they match what the sextant sees;
        # the SH5 list supplies order, numbering, magnitude and culmination zones.
        pos = star_sha_dec(st["name"])
        if pos is None:
            raise ValueError(f"SH5 star '{st['name']}' not found in StarCatalog.cs")
        sha_str = _fmt_dm(pos[0], False)
        dec_str = _fmt_dm(pos[1], True)
        trs.append(
            f"<tr{cls}><td class='cnt'>{st['num']:02d}</td>"
            f"<td style='text-align:left;padding-left:8px;font-weight:bold;'>{html.escape(st['name'])}</td>"
            f"<td>{html.escape(dec_str)}</td>"
            f"<td>{html.escape(sha_str)}</td>"
            f"<td>{st['vmag']:+.1f}</td>"
            f"<td class='zone'>{html.escape(st['az180'])}</td>"
            f"<td class='zone'>{html.escape(st['az0'])}</td></tr>"
        )

    extra = ""
    if not compact:
        extra = f'<div class="callout" style="margin-top:18px;font-size:15.5px;">{html.escape(loc["cat58.note"])}</div>'

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    table.star58 {{
      width: 100%; border-collapse: collapse;
      font-family: "KriegsmarineFraktur1939", serif;
      font-size: {font_sz}; line-height: 1.24;
      border-top: 2px solid #1c1813; border-bottom: 2px solid #1c1813;
      margin-top: 6px;
    }}
    table.star58 th {{
      font-size: 12.2px; padding: 5px 3px;
      border-bottom: 1.6px solid #1c1813; border-right: 1px solid rgba(40,32,24,0.40);
      background: rgba(110,92,62,0.12); text-align: center;
    }}
    table.star58 td {{
      padding: {pad_y} 4px; text-align: center;
      border-right: 1px solid rgba(40,32,24,0.28);
    }}
    table.star58 td.cnt {{
      font-weight: bold; border-right: 1.5px solid #1c1813;
      background: rgba(110,92,62,0.08); width: 38px;
    }}
    table.star58 td.zone {{ font-size: 11.4px; color: #3a3024; }}
    table.star58 tr.grp-end td {{ border-bottom: 1px solid rgba(40,32,24,0.45); }}
    table.star58 th:last-child, table.star58 td:last-child {{ border-right: none; }}
    </style></head><body><div class="page">
      <div class="running-header">{html.escape(loc[page['headerKey']])}</div>
      <div class="sonne-head" style="margin-bottom:6px;padding-bottom:6px;">
        <div class="sonne-title" style="font-size:20px;">{html.escape(loc[page['titleKey']])}</div>
        <div class="sonne-sub" style="font-size:13px;">{html.escape(loc[page['subKey']])}</div>
      </div>
      <table class="star58"><thead><tr>{hdr}</tr></thead><tbody>{''.join(trs)}</tbody></table>
      {extra}
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_almanac_aries_page(page, loc, w, h, common_css) -> str:
    """Render one page of GHA Aries (1939-1945) — 8 day pairs (16 days) per page."""
    aries_pages = _get("aries", extract_aries_pages)
    data = aries_pages[int(page["ariesPageIndex"])]
    yr_th = "".join(f"<th>{y}</th>" for y in YEARS)

    first_d = data["pairs"][0]["left_date"]
    last_d = data["pairs"][-1]["right_date"]
    date_span = f"{_fmt_date_short(*first_d)} — {_fmt_date_short(*last_d)}"

    trs = []
    for pi, pair in enumerate(data["pairs"]):
        dl = _fmt_date_short(*pair["left_date"])
        dr = _fmt_date_short(*pair["right_date"])
        for hi, row in enumerate(pair["rows"]):
            cls_parts = []
            if hi == 5:
                cls_parts.append("day-end")
            elif hi % 2 == 1:
                cls_parts.append("alt")
            cls = f' class="{" ".join(cls_parts)}"' if cls_parts else ""

            def fmt_cell(val):
                if val is None:
                    return "<td class='empty'>—</td>"
                return f"<td><b>{val[0]:03d}°</b>{_mm(val[1])}</td>"

            l_tds = "".join(fmt_cell(v) for v in row["left"])
            r_tds = "".join(fmt_cell(v) for v in row["right"])
            day_l = f"<td rowspan='6' class='dlbl'>{dl}</td>" if hi == 0 else ""
            day_r = f"<td rowspan='6' class='dlbl'>{dr}</td>" if hi == 0 else ""
            trs.append(
                f"<tr{cls}>{day_l}<td class='hr'>{row['hour']:02d}</td>"
                f"{l_tds}<td class='sep'></td>{r_tds}"
                f"<td class='hr'>{row['hour']:02d}</td>{day_r}</tr>"
            )

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    .page {{ padding: 48px 34px 50px 34px !important; }}
    .alm-head {{ text-align: center; border-bottom: 1.8px solid #1c1813; padding-bottom: 4px; margin-bottom: 6px; }}
    .alm-title {{ font-size: 18px; font-weight: bold; letter-spacing: 1px; }}
    .alm-sub {{ font-size: 11.5px; color: #3a3024; margin-top: 2px; }}
    table.alm {{
      width: 100%; border-collapse: collapse;
      font-family: "KriegsmarineFraktur1939", serif;
      font-size: 9.2px; line-height: 1.12;
      border-top: 1.8px solid #1c1813; border-bottom: 1.8px solid #1c1813;
    }}
    table.alm th {{
      background: rgba(110,92,62,0.14);
      border-bottom: 1.4px solid #1c1813;
      border-right: 1px solid rgba(40,32,24,0.34);
      padding: 3px 1px; font-size: 9.2px; text-align: center;
    }}
    table.alm td {{
      padding: 3.2px 1.2px; text-align: center;
      border-right: 1px solid rgba(40,32,24,0.22);
      white-space: nowrap;
    }}
    table.alm tr.alt td {{ background: rgba(110,92,62,0.055); }}
    table.alm tr.day-end td {{ border-bottom: 1.3px solid #1c1813; }}
    table.alm td.dlbl {{
      font-weight: bold; font-size: 9.5px; width: 34px;
      background: rgba(110,92,62,0.11);
      border-right: 1.3px solid #1c1813; border-bottom: 1.3px solid #1c1813;
      writing-mode: vertical-rl; transform: rotate(180deg);
    }}
    table.alm td.hr {{
      font-weight: bold; width: 18px;
      background: rgba(110,92,62,0.08);
      border-right: 1.2px solid #1c1813;
    }}
    table.alm td.sep {{
      width: 4px; padding: 0; background: #1c1813; border: none;
    }}
    table.alm td.empty {{ color: #8c7b66; }}
    table.alm th:last-child, table.alm td:last-child {{ border-right: none; }}
    </style></head><body><div class="page">
      <div class="running-header" style="left:34px;right:34px;top:20px;">NAUTISCHES JAHRBUCH 1939–1945 · GHA γ · GMT / UTC</div>
      <div class="alm-head">
        <div class="alm-title">GHA γ · {date_span}</div>
        <div class="alm-sub">UTC (GMT) · 00 / 04 / 08 / 12 / 16 / 20 h · Δγ = +15°02.5′/h · +0.2507°/min</div>
      </div>
      <table class="alm">
        <thead>
          <tr><th>DD.MM</th><th>h</th>{yr_th}<th style="width:4px;background:#1c1813;"></th>{yr_th}<th>h</th><th>DD.MM</th></tr>
        </thead>
        <tbody>{''.join(trs)}</tbody>
      </table>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_almanac_sun_page(page, loc, w, h, common_css) -> str:
    """Render one page of Sun GHA/Dec/d/SD (1939-1945) — 8 days per page (1:1 sh5-sun.bin)."""
    sun_pages = _get("sun", load_sun_pages)
    data = sun_pages[int(page["sunPageIndex"])]
    yr_th = "".join(f"<th colspan='2'>{y}</th>" for y in YEARS)
    sub_th = "".join("<th>GHA</th><th>δ</th>" for _ in YEARS)

    first_d = data["days"][0]
    last_d = data["days"][-1]
    date_span = f"{_fmt_date_short(first_d['month'], first_d['day'])} — {_fmt_date_short(last_d['month'], last_d['day'])}"

    trs = []
    for day in data["days"]:
        dl = _fmt_date_short(day["month"], day["day"])
        sd = day["sd"]
        for hi, row in enumerate(day["rows"]):
            cls_parts = []
            if hi == 5:
                cls_parts.append("day-end")
            elif hi % 2 == 1:
                cls_parts.append("alt")
            cls = f' class="{" ".join(cls_parts)}"' if cls_parts else ""

            tds = []
            for cell in row["cells"]:
                if cell is None:
                    tds.append("<td class='empty'>—</td><td class='empty'>—</td>")
                else:
                    gha_t, dec_t = cell
                    sign = "\u2212" if dec_t < 0 else ""
                    tds.append(
                        f"<td class='gha'><b>{gha_t // 600:03d}°</b>{gha_t % 600 / 10:04.1f}</td>"
                        f"<td class='dec'><b>{sign}{abs(dec_t) // 600:02d}°</b>{abs(dec_t) % 600 / 10:04.1f}</td>")
            day_td = (
                f"<td rowspan='6' class='dlbl'>{dl}<br><span class='sd'>SD {sd:.1f}′</span></td>"
                if hi == 0 else ""
            )
            trs.append(
                f"<tr{cls}>{day_td}<td class='hr'>{row['hour']:02d}</td>"
                f"{''.join(tds)}<td class='dcol'>{_step(row['d'])}</td><td class='dcol'>{_step(row['g'])}</td></tr>"
            )

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
{_DAY_TABLE_CSS}
    </style></head><body><div class="page">
      <div class="running-header" style="left:28px;right:28px;top:20px;">NAUTISCHES JAHRBUCH 1939–1945 · GHA ☉ · GMT / UTC</div>
      <div class="alm-head">
        <div class="alm-title">☉ · GHA &amp; δ · {date_span}</div>
        <div class="alm-sub">UTC (GMT) · GHA(τ) = GHA₀ + 15° × τ + g × τ / 4 · δ(τ) = δ₀ + d × τ / 4 · τ [h], d, g ['] · DE421</div>
      </div>
      <table class="sun">
        <thead>
          <tr><th rowspan="2">DD.MM</th><th rowspan="2">h</th>{yr_th}<th rowspan="2">d (4h)</th><th rowspan="2">g (4h)</th></tr>
          <tr>{sub_th}</tr>
        </thead>
        <tbody>{''.join(trs)}</tbody>
      </table>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


# Shared look of the day-by-day GHA tables (Sun and Moon pages).
_DAY_TABLE_CSS = """    .page { padding: 48px 28px 50px 28px !important; }
    .alm-head { text-align: center; border-bottom: 1.8px solid #1c1813; padding-bottom: 4px; margin-bottom: 6px; }
    .alm-title { font-size: 18px; font-weight: bold; letter-spacing: 1px; }
    .alm-sub { font-size: 11.2px; color: #3a3024; margin-top: 2px; }
    table.sun {
      width: 100%; border-collapse: collapse;
      font-family: "KriegsmarineFraktur1939", serif;
      font-size: 8.8px; line-height: 1.12;
      border-top: 1.8px solid #1c1813; border-bottom: 1.8px solid #1c1813;
    }
    table.sun th {
      background: rgba(110,92,62,0.14);
      border-bottom: 1.3px solid #1c1813;
      border-right: 1px solid rgba(40,32,24,0.34);
      padding: 2.5px 1px; font-size: 8.9px; text-align: center;
    }
    table.sun td {
      padding: 3.1px 1px; text-align: center;
      border-right: 1px solid rgba(40,32,24,0.20);
      white-space: nowrap;
    }
    table.sun td.dec { border-right: 1.1px solid rgba(40,32,24,0.48); }
    table.sun tr.alt td { background: rgba(110,92,62,0.055); }
    table.sun tr.day-end td { border-bottom: 1.3px solid #1c1813; }
    table.sun td.dlbl {
      font-weight: bold; font-size: 9.0px; width: 42px;
      background: rgba(110,92,62,0.11);
      border-right: 1.3px solid #1c1813; border-bottom: 1.3px solid #1c1813;
      writing-mode: vertical-rl; transform: rotate(180deg);
    }
    table.sun span.sd { font-size: 7.8px; font-weight: normal; color: #5a2218; }
    table.sun td.hr {
      font-weight: bold; width: 17px;
      background: rgba(110,92,62,0.08);
      border-right: 1.2px solid #1c1813;
    }
    table.sun td.dcol {
      font-weight: bold; width: 28px;
      background: rgba(110,92,62,0.08);
      border-left: 1.2px solid #1c1813; border-right: none;
    }
    table.sun td.empty { color: #8c7b66; }
    table.sun th:last-child { border-right: none; }
"""

MOON_DATA = Path(__file__).resolve().parent.parent / "Books" / "nautisches-jahrbuch" / "data" / "moon-1939-1945.json"
MOON_DAYS_PER_PAGE = 10


def moon_calendar():
    """(month, day) of a leap year: every calendar date the year columns can hold."""
    days, d = [], date(1940, 1, 1)
    while d.year == 1940:
        days.append((d.month, d.day))
        d += timedelta(days=1)
    return days


def moon_page_count() -> int:
    return -(-len(moon_calendar()) // MOON_DAYS_PER_PAGE)


def _moon_rows():
    data = json.loads(MOON_DATA.read_text(encoding="utf-8"))
    return {d["date"]: d for d in data["days"]}, int(data["rowHours"])


def _tenths_dm(tenths: int, signed: bool, width: int) -> str:
    sign = ("+" if tenths >= 0 else "\u2212") if signed else ""
    a = abs(tenths)
    deg, rem = divmod(a, 600)
    return f"<b>{sign}{deg:0{width}d}°</b>{rem / 10.0:04.1f}"


def render_almanac_moon_page(page, loc, w, h, common_css) -> str:
    """One page of Moon GHA/Dec every 6 h and daily HP (1939-1945), from the mod's own ephemeris."""
    by_date, row_hours = _get("moon", _moon_rows)
    cal = moon_calendar()
    k = int(page["moonPageIndex"])
    days = cal[k * MOON_DAYS_PER_PAGE:(k + 1) * MOON_DAYS_PER_PAGE]
    yr_th = "".join(f"<th colspan='2'>{y}</th>" for y in YEARS)
    sub_th = "".join("<th>GHA</th><th>δ</th>" for _ in YEARS)
    hours = list(range(0, 24, row_hours))
    trs = []
    for month, day in days:
        recs = [by_date.get(f"{y}-{month:02d}-{day:02d}") for y in YEARS]
        span = len(hours) + 1
        for hi, hour in enumerate(hours):
            cls = ' class="alt"' if hi % 2 == 1 else ""
            tds = []
            for rec in recs:
                if rec is None:
                    tds.append("<td class='empty'>—</td><td class='empty'>—</td>")
                else:
                    gha, dec = rec["rows"][hi]
                    tds.append(f"<td class='gha'>{_tenths_dm(gha, False, 3)}</td>"
                               f"<td class='dec'>{_tenths_dm(dec, True, 2)}</td>")
            day_td = f"<td rowspan='{span}' class='dlbl'>{_fmt_date_short(month, day)}</td>" if hi == 0 else ""
            trs.append(f"<tr{cls}>{day_td}<td class='hr'>{hour:02d}</td>{''.join(tds)}</tr>")
        hp = "".join(
            "<td colspan='2' class='empty'>—</td>" if rec is None
            else f"<td colspan='2' class='hp'>HP {rec['hp'] / 10.0:.1f}′</td>"
            for rec in recs)
        trs.append(f"<tr class='day-end'><td class='hr'>HP</td>{hp}</tr>")
    first, last = days[0], days[-1]
    date_span = f"{_fmt_date_short(*first)} — {_fmt_date_short(*last)}"
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
{_DAY_TABLE_CSS}
    table.sun td {{ padding: 3.4px 1px; }}
    table.sun td.hp {{ color: #5a2218; font-size: 8.4px; border-right: 1.1px solid rgba(40,32,24,0.48); }}
    </style></head><body><div class="page">
      <div class="running-header" style="left:28px;right:28px;top:20px;">NAUTISCHES JAHRBUCH 1939–1945 · GHA ☾ · GMT / UTC</div>
      <div class="alm-head">
        <div class="alm-title">☾ · GHA &amp; δ · HP · {date_span}</div>
        <div class="alm-sub">UTC (GMT) · GHA, δ: 00 / 06 / 12 / 18 h · HP: 12 h · GHA(t) = GHA₀ + f × (GHA₁ − GHA₀) · f = τ [h] / 6</div>
      </div>
      <table class="sun">
        <thead>
          <tr><th rowspan="2">DD.MM</th><th rowspan="2">h</th>{yr_th}</tr>
          <tr>{sub_th}</tr>
        </thead>
        <tbody>{''.join(trs)}</tbody>
      </table>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


PLANET_DATA = Path(__file__).resolve().parent.parent / "Books" / "nautisches-jahrbuch" / "data" / "planets-1939-1945.json"
PLANET_IDS = ("venus", "mars", "jupiter", "saturn")
PLANET_SYMBOLS = {"venus": "♀", "mars": "♂", "jupiter": "♃", "saturn": "♄"}
PLANET_NAMES_DE = {"venus": "Venus", "mars": "Mars", "jupiter": "Jupiter", "saturn": "Saturn"}
MONTHS_DE = ("Januar", "Februar", "März", "April", "Mai", "Juni", "Juli",
             "August", "September", "Oktober", "November", "Dezember")


def _planet_data():
    return json.loads(PLANET_DATA.read_text(encoding="utf-8"))


def _planet_cell(cell) -> str:
    if cell is None:
        return "<td class='empty'>—</td><td class='empty'>—</td>"
    gha, dec = cell
    return f"<td class='gha'>{_tenths_dm(gha, False, 3)}</td><td class='dec'>{_tenths_dm(dec, True, 2)}</td>"


def render_almanac_planet_page(page, loc, w, h, common_css) -> str:
    """One planet, one month: GHA/δ at 00 and 12 GMT for 1939-1945 (DE421), HP for Venus/Mars.

    The bottom row repeats 00 h of the next month's 1st so the last 12 h
    interval interpolates on the same page."""
    data = _get("planets", _planet_data)
    pid = page["planet"]
    month = int(page["month"])
    planet = next(x for x in data["planets"] if x["id"] == pid)
    days = planet["months"][month - 1]["days"]
    yr_th = "".join(f"<th colspan='2'>{y}</th>" for y in YEARS)
    sub_th = "".join("<th>GHA</th><th>δ</th>" for _ in YEARS)
    trs = []
    for di, day in enumerate(days):
        for hi, row in enumerate(day["rows"]):
            cls = ["alt"] if hi == 1 else []
            if hi == 1 and di % 5 == 4:
                cls.append("day-end")
            c = f' class="{" ".join(cls)}"' if cls else ""
            day_td = f"<td rowspan='2' class='dlbl'>{day['day']:02d}.{month:02d}</td>" if hi == 0 else ""
            trs.append(f"<tr{c}>{day_td}<td class='hr'>{row['hour']:02d}</td>"
                       f"{''.join(_planet_cell(x) for x in row['cells'])}</tr>")
    nxt_month = month % 12 + 1
    nxt = next(x for x in data["planets"] if x["id"] == pid)["months"][nxt_month - 1]["days"][0]["rows"][0]["cells"]
    if month == 12:
        # 1 January of the following year sits one column to the right.
        nxt = nxt[1:] + [None]
    trs.append(f"<tr class='next'><td class='dlbl'>01.{nxt_month:02d}</td><td class='hr'>00</td>"
               f"{''.join(_planet_cell(x) for x in nxt)}</tr>")
    hp_rows = ""
    if pid in data.get("hp", {}):
        hp = data["hp"][pid]
        for half, label in ((0, "01."), (1, "16.")):
            cells = "".join(f"<td colspan='2' class='hp'>HP {hp[yi][(month - 1) * 2 + half] / 10.0:.1f}′</td>"
                            for yi in range(len(YEARS)))
            hp_rows += f"<tr class='hprow'><td class='dlbl'>{label}{month:02d}</td><td class='hr'>HP</td>{cells}</tr>"
    else:
        hp_rows = (f"<tr class='hprow'><td colspan='2' class='hr'>HP</td>"
                   f"<td colspan='{2 * len(YEARS)}' class='hp'>HP &lt; 0.1′ · P = 0</td></tr>")
    name = PLANET_NAMES_DE[pid]
    sym = PLANET_SYMBOLS[pid]
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
{_DAY_TABLE_CSS}
    table.sun td {{ padding: 2.55px 1px; }}
    table.sun td.dlbl {{ writing-mode: horizontal-tb; transform: none; width: 34px; font-size: 8.4px; }}
    table.sun tr.next td {{ border-top: 1.3px solid #1c1813; color: #5a2218; }}
    table.sun tr.hprow td {{ border-top: 1.3px solid #1c1813; }}
    table.sun td.hp {{ color: #5a2218; font-size: 8.4px; border-right: 1.1px solid rgba(40,32,24,0.48); }}
    </style></head><body><div class="page">
      <div class="running-header" style="left:28px;right:28px;top:20px;">NAUTISCHES JAHRBUCH 1939–1945 · {sym} {name.upper()} · GMT / UTC</div>
      <div class="alm-head">
        <div class="alm-title">{sym} · {name} · GHA &amp; δ · {MONTHS_DE[month - 1]}</div>
        <div class="alm-sub">UTC (GMT) · 00 / 12 h · GHA(τ) = GHA₀ + f × (GHA₁ − GHA₀ [+360°]) · δ(τ) = δ₀ + f × (δ₁ − δ₀) · f = τ [h] / 12 · P = HP × cos Ho · DE421</div>
      </div>
      <table class="sun">
        <thead>
          <tr><th rowspan="2">DD.MM</th><th rowspan="2">h</th>{yr_th}</tr>
          <tr>{sub_th}</tr>
        </thead>
        <tbody>{''.join(trs)}{hp_rows}</tbody>
      </table>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_almanac_twilight_page(page, loc, w, h, common_css) -> str:
    """Render one Nautical Twilight page (Northern or Southern latitudes) cleanly in portrait."""
    hemi = page["hemisphere"].upper()
    tw_pages = _get(f"twilight_{hemi}", lambda: extract_twilight_pages(hemi))
    data = tw_pages[int(page["twilightPageIndex"])]
    lats = data["lat_headers"]

    lat_th = "".join(f"<th colspan='2'>{html.escape(l)}</th>" for l in lats)
    dd_th = "".join("<th>AM</th><th>PM</th>" for _ in lats)

    trs = []
    for ri, (date_lbl, pairs) in enumerate(data["rows"]):
        day, month = date_lbl.split("-")
        date_lbl = _fmt_date_short(MONTHS_EN.index(month) + 1, int(day))
        cls = ' class="grp-end"' if ((ri + 1) % 5 == 0) else ""
        tds = []
        for dawn, dusk in pairs:
            tds.append(f"<td class='am'>{html.escape(dawn)}</td><td class='pm'>{html.escape(dusk)}</td>")
        trs.append(f"<tr{cls}><td class='dlbl'>{html.escape(date_lbl)}</td>{''.join(tds)}</tr>")

    month_number = MONTHS_EN.index(data["month"][:3]) + 1
    lat_span = f"{lats[0]} — {lats[-1]}"

    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}
    .page {{ padding: 48px 26px 50px 26px !important; }}
    .alm-head {{ text-align: center; border-bottom: 1.8px solid #1c1813; padding-bottom: 5px; margin-bottom: 8px; }}
    .alm-title {{ font-size: 19px; font-weight: bold; letter-spacing: 1px; }}
    .alm-sub {{ font-size: 11.8px; color: #3a3024; margin-top: 2px; }}
    table.twi {{
      width: 100%; border-collapse: collapse;
      font-family: "KriegsmarineFraktur1939", serif;
      font-size: 8.5px; line-height: 1.15;
      border-top: 1.8px solid #1c1813; border-bottom: 1.8px solid #1c1813;
    }}
    table.twi th {{
      background: rgba(110,92,62,0.14);
      border-bottom: 1.3px solid #1c1813;
      border-right: 1px solid rgba(40,32,24,0.34);
      padding: 4px 1px; font-size: 8.6px; text-align: center;
    }}
    table.twi td {{
      padding: 6.2px 0.8px; text-align: center;
      border-right: 1px solid rgba(40,32,24,0.18);
      white-space: nowrap;
    }}
    table.twi td.pm {{
      background: rgba(60,48,34,0.10);
      border-right: 1.1px solid rgba(40,32,24,0.46);
    }}
    table.twi td.dlbl {{
      font-weight: bold; font-size: 9.0px; width: 42px;
      background: rgba(110,92,62,0.11);
      border-right: 1.4px solid #1c1813;
    }}
    table.twi tr.grp-end td {{ border-bottom: 1.1px solid rgba(40,32,24,0.52); }}
    table.twi th:last-child, table.twi td:last-child {{ border-right: none; }}
    .twi-foot {{
      margin-top: 12px; padding: 8px 12px;
      border: 1.2px solid rgba(40,32,24,0.48);
      background: rgba(110,92,62,0.07);
      font-size: 12.2px; line-height: 1.4; text-align: center;
    }}
    </style></head><body><div class="page">
      <div class="running-header" style="left:26px;right:26px;top:20px;">NAUTISCHES JAHRBUCH 1939–1945 · AM / PM · φ {hemi}</div>
      <div class="alm-head">
        <div class="alm-title">AM / PM · {month_number:02d} · {lat_span}</div>
        <div class="alm-sub">AM ↑ · PM ↓</div>
      </div>
      <table class="twi">
        <thead>
          <tr><th rowspan="2">DD.MM</th>{lat_th}</tr>
          <tr>{dd_th}</tr>
        </thead>
        <tbody>{''.join(trs)}</tbody>
      </table>
      <div class="twi-foot">
        <b>→ 4 · LMT → GMT</b> · 30° W → +2 h · 30° E → −2 h
      </div>
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""


def render_almanac_divider_page(page, loc, w, h, common_css, md_inline) -> str:
    """Clean Kriegsmarine section divider page inside Nautisches Jahrbuch."""
    title = html.escape(page.get("titleText", ""))
    sub = html.escape(page.get("subText", ""))
    body = md_inline(page.get("bodyText", ""))
    rows = page.get("rows", [])
    trs = "".join(
        "<tr>" + "".join(f"<td>{html.escape(str(c))}</td>" for c in r) + "</tr>"
        for r in rows
    )
    tbl_html = f'<table class="kv" style="margin-top:26px;"><tbody>{trs}</tbody></table>' if rows else ""
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{common_css(w, h, page['side'])}</style></head><body><div class="page">
      <div class="running-header">NAUTISCHES JAHRBUCH 1939–1945</div>
      <div class="title-wrap" style="margin-top:80px;">
        <div class="title-edition">KRIEGSMARINE · DEUTSCHE SEEWARTE · 1939–1945</div>
        <div class="title-rule"></div>
        <div class="title-main" style="font-size:38px;">{title}</div>
        <div class="title-sub" style="margin-top:14px;">{sub}</div>
        <div class="title-rule"></div>
      </div>
      <div class="callout" style="margin-top:28px;font-size:17px;line-height:1.5;">{body}</div>
      {tbl_html}
      <div class="running-footer">{html.escape(page['printedPage'])}</div>
    </div></body></html>"""
