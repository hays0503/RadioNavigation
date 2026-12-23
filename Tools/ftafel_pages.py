"""F-Tafel (M.Dv. Nr. 655, III. Ausgabe 1941) table pages, computed from the printed formulas.

Every cell is recomputed from the formula on page V of the original; spot cells were checked
against the facsimiles (F I p. 7, F II p. 51, F III p. 59, F IV p. 64, F XI p. 76, p. 88).
Headings stay in the original German like the facsimile, so the pages are language-neutral
("shared": true); the localized explanation lives on the article pages of the book.

  F I   tg U = cos t·cotg φ;  V = log cos B, sin B = sin t·cos φ;  tg Gr.δ = tg φ·cos t;
        cos P = sin t·cos δ.  The P column doubles as azimuth table: sin Az = cos P·sec h.
  F II  log sin (+10).
  F III Verb. f. t = sin Az·cos φ·Δt (Δt in seconds of time × 15″).
  F IV  Verb. f. φ = Δφ·cos Az.
  F V   time ↔ arc.
  F VI/VII/IX/X  total corrections (refraction after Bennett, dip 1.76′·√e, Moon SD 0.2725·HP).
  F XI  P to 1′ with change per 1′ of δ or h: dP/dδ = sin t·sin δ / sin P;  Schaltwerte.
"""
import html
import math

T_STEP_MIN = 4  # F I and F XI columns: t every 4 minutes of time (= 1°)
F1_COLS = 3     # t columns per F I page (rows 0..70), as in the original
F1_HIGH_COLS = 6  # t columns per block on the 70..90 pages (two blocks per page)
F11_COLS = 10   # t columns per F XI page


def _r(x):
    return math.radians(x)


def _d(x):
    return math.degrees(x)


def t_label(i):
    """Column heading for t = i·4 min: '1h 12m' with the complementary hour angle '(10 48)'."""
    m = i * T_STEP_MIN
    c = 12 * 60 - m
    return f"{m // 60}<sup>h</sup> {m % 60:02d}<sup>m</sup>", f"({c // 60} {c % 60:02d})"


def fmt_deg_min(x, decimals=1):
    d = int(x)
    m = (x - d) * 60.0
    if round(m, decimals) >= 60.0:
        d, m = d + 1, 0.0
    return f"{d}°{m:0{3 + decimals}.{decimals}f}′"


def f1_cells(t_deg, row):
    """U, V, Gr.δ and P for hour angle t (deg, <= 90) and latitude/declination/altitude `row`."""
    t, x = _r(t_deg), _r(row)
    u = 90.0 if row == 0 else _d(math.atan(math.cos(t) / math.tan(x))) if row < 90 else 0.0
    cos_b = math.sqrt(max(0.0, 1.0 - (math.sin(t) * math.cos(x)) ** 2))
    v = None if cos_b < 1e-9 else 10.0 + math.log10(cos_b)
    gr = 90.0 if row >= 90 else _d(math.atan(math.tan(x) * math.cos(t)))
    p = _d(math.acos(max(-1.0, min(1.0, math.sin(t) * math.cos(x)))))
    return u, v, gr, p


def f11_cell(t_deg, row):
    """P (deg) and its change per 1′ of δ (or h) for F XI."""
    t, x = _r(t_deg), _r(row)
    cp = math.sin(t) * math.cos(x)
    p = math.acos(max(-1.0, min(1.0, cp)))
    sp = math.sin(p)
    k = 0.0 if sp < 1e-9 else math.sin(t) * math.sin(x) / sp
    return _d(p), k


def log_sin(deg):
    return 10.0 + math.log10(math.sin(_r(deg)))


def bennett(h):
    """Mean refraction in arc minutes (Bennett)."""
    return 1.0 / math.tan(_r(h + 7.31 / (h + 4.4)))


def dip(eye_m):
    return 1.76 * math.sqrt(eye_m)


# ---------------------------------------------------------------- page shell

def _css(common_css, w, h, side, font_px=12.0, line=1.06):
    return common_css(w, h, side) + f"""
    .ft-head {{ text-align:center; margin: 0 0 6px 0; }}
    .ft-title {{ font-family:"KriegsmarineFraktur1939","Georgia",serif; font-size:30px; font-weight:bold; letter-spacing:0.04em; }}
    .ft-sub {{ font-size:17px; font-weight:bold; margin-top:2px; }}
    table.ft {{ width:100%; border-collapse:collapse; font-variant-numeric:tabular-nums;
      font-family:"Georgia",serif; font-size:{font_px}px; line-height:{line};
      border:2.2px solid #1c1813; }}
    table.ft th {{ font-size:{font_px}px; padding:2px 1px; text-align:center; font-weight:bold;
      border:1px solid rgba(40,32,24,0.55); background:rgba(110,92,62,0.10); }}
    table.ft td {{ padding:0.6px 3px; text-align:right; white-space:nowrap; }}
    table.ft td.c {{ text-align:center; }}
    table.ft td.rl {{ font-weight:bold; text-align:center; border-right:1.6px solid #1c1813;
      border-left:1.6px solid #1c1813; background:rgba(110,92,62,0.07); }}
    table.ft .gl {{ border-left:1.6px solid #1c1813; }}
    table.ft .sl {{ border-left:1px solid rgba(40,32,24,0.35); }}
    table.ft tr.ge td {{ border-bottom:1px solid rgba(40,32,24,0.55); }}
    table.ft tfoot td {{ border-top:2px solid #1c1813; font-weight:bold; text-align:center; padding:3px 1px; }}
    table.ft td.dot {{ border-top:1.3px dotted #1c1813; }}
    table.ft sup {{ font-size:0.72em; }}
    .ft-note {{ font-size:14px; margin-top:8px; line-height:1.3; text-align:center; }}
    .ft-note b {{ font-family:"Georgia",serif; }}
    .ft-tiny {{ font-size:0.8em; color:#3a2f22; }}
    """


def _page(common_css, w, h, page, body, title, sub, **css_kw):
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{_css(common_css, w, h, page['side'], **css_kw)}</style></head>
<body><div class="page">
  <div class="running-header">M.Dv. Nr. 655 · F-Tafel</div>
  <div class="ft-head"><div class="ft-title">{title}</div><div class="ft-sub">{sub}</div></div>
  {body}
  <div class="running-footer">{html.escape(page['printedPage'])}</div>
</div></body></html>"""


F1_RULES = ("U gleichnamig mit φ, wenn t &lt; 6<sup>h</sup>; ungleichnamig, wenn t &gt; 6<sup>h</sup>. "
            "log sin h = V + log sin (δ + U). — Az vom oberen Pol: t &gt; 6<sup>h</sup>, oder t &lt; 6<sup>h</sup> "
            "und δ, φ gleichnamig und δ &gt; Gr. δ; sonst vom unteren Pol. Az östlich, wenn t östlich. "
            "Unterhalb der punktierten Linie P aus F XI entnehmen.")


def _p_dotted(t_deg, row):
    """Dotted rule in F I where P of neighbouring t columns differ by less than 0.3°."""
    if t_deg + 1 > 90:
        return False
    return abs(f1_cells(t_deg, row)[3] - f1_cells(t_deg + 1, row)[3]) < 0.3


def render_f1(page, w, h, common_css):
    i0 = int(page["col"])
    cols = [i for i in range(i0, i0 + F1_COLS) if i * T_STEP_MIN <= 360]
    head1 = "".join(f'<th colspan="4" class="gl">{t_label(i)[0]} <span class="ft-tiny">{t_label(i)[1]}</span></th>'
                    for i in cols)
    head2 = "".join('<th class="gl">U</th><th>V</th><th>Gr. δ</th><th>P</th>' for _ in cols)
    trs = []
    for row in range(0, 71):
        tds = [f'<td class="rl">{row}</td>']
        for i in cols:
            t = i * T_STEP_MIN / 4.0
            u, v, gr, p = f1_cells(t, row)
            dot = ' dot' if (row > 0 and _p_dotted(t, row) and not _p_dotted(t, row - 1)) else ''
            vs = "—" if v is None else f"{v:.5f}"
            tds.append(f'<td class="gl">{fmt_deg_min(u)}</td><td>{vs}</td><td>{gr:.1f}</td>'
                       f'<td class="{dot.strip()}">{p:.1f}</td>')
        tds.append(f'<td class="rl">{row}</td>')
        cls = ' class="ge"' if row % 10 == 9 or row == 0 else ''
        trs.append(f'<tr{cls}>{"".join(tds)}</tr>')
    az = "".join(f'<td colspan="4" class="gl">{i * T_STEP_MIN // 4}°</td>' for i in cols)
    body = f"""<table class="ft"><thead>
      <tr><th rowspan="2">φ<br>δ<br>h</th>{head1}<th rowspan="2">φ<br>δ<br>h</th></tr><tr>{head2}</tr></thead>
      <tbody>{''.join(trs)}</tbody>
      <tfoot><tr><td>Azimut:</td>{az}<td></td></tr></tfoot></table>
      <div class="ft-note">{F1_RULES}</div>"""
    return _page(common_css, w, h, page, body, "Tafel F I",
                 "U, V, Gr. δ und P · Breite, Abweichung oder Höhe 0° bis 70°", font_px=12.6, line=1.04)


def render_f1_high(page, w, h, common_css):
    i0 = int(page["col"])
    blocks = []
    for b in range(2):
        cols = [i for i in range(i0 + b * F1_HIGH_COLS, i0 + (b + 1) * F1_HIGH_COLS) if i * T_STEP_MIN <= 360]
        if not cols:
            continue
        head1 = "".join(f'<th colspan="4" class="gl">{t_label(i)[0]}<br><span class="ft-tiny">{t_label(i)[1]}</span></th>'
                        for i in cols)
        head2 = "".join('<th class="gl">U</th><th>V</th><th>Gr.δ</th><th>P</th>' for _ in cols)
        trs = []
        for row in range(70, 91):
            tds = [f'<td class="rl">{row}</td>']
            for i in cols:
                t = i * T_STEP_MIN / 4.0
                u, v, gr, p = f1_cells(t, row)
                vs = "—" if v is None else f"{v:.4f}"
                tds.append(f'<td class="gl">{u:.1f}</td><td>{vs}</td><td>{gr:.1f}</td><td>{p:.1f}</td>')
            cls = ' class="ge"' if row % 5 == 4 else ''
            trs.append(f'<tr{cls}>{"".join(tds)}</tr>')
        az = "".join(f'<td colspan="4" class="gl">{i * T_STEP_MIN // 4}°</td>' for i in cols)
        blocks.append(f"""<table class="ft" style="margin-bottom:14px;"><thead>
          <tr><th rowspan="2">φ δ h</th>{head1}</tr><tr>{head2}</tr></thead>
          <tbody>{''.join(trs)}</tbody><tfoot><tr><td>Az:</td>{az}</tr></tfoot></table>""")
    note = ("Für Breite, Abweichung oder Höhe über 70° (U und P auf 0,1°, V vierstellig). "
            "P stets aus F XI verbessern, wenn h &gt; 70°.")
    body = "".join(blocks) + f'<div class="ft-note">{note}</div>'
    return _page(common_css, w, h, page, body, "Tafel F I",
                 "U, V, Gr. δ und P · Breite, Abweichung oder Höhe 70° bis 90°", font_px=11.6, line=1.1)


def render_f2(page, w, h, common_css):
    d0 = int(page["deg"])
    degs = [d for d in range(d0, d0 + 9) if d < 90]
    head = "".join(f'<th class="gl">{d}°</th>' for d in degs)
    trs = []
    for m in range(0, 61):
        tds = [f'<td class="rl">{m}</td>']
        for d in degs:
            x = d + m / 60.0
            if x <= 0:
                tds.append('<td class="gl c">— ∞</td>')
                continue
            v = log_sin(x)
            s = f"{v:.5f}"
            if m not in (0, 10, 20, 30, 40, 50, 60):
                s = s[2:]  # the original prints only the mantissa between the full rows
            tds.append(f'<td class="gl">{s}</td>')
        tds.append(f'<td class="rl">{60 - m}</td>')
        cls = ' class="ge"' if m % 10 == 9 or m == 0 else ''
        trs.append(f'<tr{cls}>{"".join(tds)}</tr>')
    foot = "".join(f'<td class="gl">{179 - d}°</td>' for d in degs)
    body = f"""<table class="ft"><thead><tr><th>(δ+U)<br>oder h</th>{head}<th>′</th></tr></thead>
      <tbody>{''.join(trs)}</tbody><tfoot><tr><td>′</td>{foot}<td>(δ+U)</td></tr></tfoot></table>
      <div class="ft-note">Für (δ+U) über 90° mit dem unten stehenden Winkel eingehen (log sin (180° − x)).
      Zwischenwerte linear einschalten.</div>"""
    return _page(common_css, w, h, page, body, "Tafel F II", "Log sin", font_px=12.6, line=1.07)


F3_LAT_SETS = (
    (0, 8, 12, 16, 18, 20, 22, 24, 26, 28, 30),
    (32, 34, 36, 38, 40, 42, 44, 46, 48, 50),
    (52, 54, 56, 58, 60, 62, 64, 66, 68, 70),
)
F3_SECONDS = tuple(range(0, 121, 10))


def f3_az(row, lat):
    """Azimuth that gives the same correction at latitude `lat` as azimuth `row` at the equator."""
    s = math.sin(_r(row)) / math.cos(_r(lat))
    return None if s > 1.0 + 1e-12 else _d(math.asin(min(1.0, s)))


def render_f3(page, w, h, common_css):
    lats = F3_LAT_SETS[int(page["set"])]
    rows = list(range(1, 61)) + list(range(62, 91, 2))
    lh = "".join(f'<th class="sl">{la}°</th>' for la in lats)
    sh = "".join(f'<th class="{"gl" if s == 0 else "sl"}">{s}<sup>s</sup></th>' for s in F3_SECONDS)
    trs = []
    for row in rows:
        tds = []
        for la in lats:
            az = f3_az(row, la)
            prev = f3_az(row - (1 if row <= 60 else 2), la)
            if az is None:
                cell = "90" if prev is not None else ""
            else:
                cell = str(int(round(az)))
            tds.append(f'<td class="sl c">{cell}</td>')
        for s in F3_SECONDS:
            corr = math.sin(_r(row)) * s * 15.0 / 60.0
            tds.append(f'<td class="{"gl" if s == 0 else "sl"}">{corr:.1f}</td>')
        cls = ' class="ge"' if row % 5 == 0 else ''
        trs.append(f'<tr{cls}>{"".join(tds)}</tr>')
    body = f"""<table class="ft"><thead>
      <tr><th colspan="{len(lats)}">Breite</th><th colspan="{len(F3_SECONDS)}" class="gl">Höhenverbesserung für Δt</th></tr>
      <tr>{lh}{sh}</tr><tr><th colspan="{len(lats)}">Azimut</th><th colspan="{len(F3_SECONDS)}" class="gl">′</th></tr></thead>
      <tbody>{''.join(trs)}</tbody></table>
      <div class="ft-note"><b>h ± Zeithöhenverbesserung = h<sub>r</sub></b><br>
      +, wenn mit zu <b>groß</b> angenommenem t gerechnet ist; −, wenn mit zu <b>klein</b> angenommenem t.<br>
      In der Spalte der Breite das Azimut suchen, in derselben Zeile unter Δt die Verbesserung ablesen.</div>"""
    return _page(common_css, w, h, page, body, "Tafel F III",
                 f"Zeithöhen-Verbesserung (Verb. f. t) · Breite {lats[0]}° bis {lats[-1]}°", font_px=11.4, line=1.04)


def render_f4(page, w, h, common_css):
    dphis = (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 20, 30)
    azs = (0, 5, 10, 15, 20) + tuple(range(22, 91, 2))
    head = "".join(f'<th class="{"gl" if d == 10 else "sl"}">{d}′</th>' for d in dphis)
    trs = []
    for a in azs:
        tds = [f'<td class="rl">{a}°</td>']
        for d in dphis:
            tds.append(f'<td class="{"gl" if d == 10 else "sl"}">{d * math.cos(_r(a)):.1f}</td>')
        cls = ' class="ge"' if a in (20, 30, 40, 50, 60, 70, 80) else ''
        trs.append(f'<tr{cls}>{"".join(tds)}</tr>')
    body = f"""<table class="ft"><thead><tr><th>Az \\ Δφ</th>{head}</tr></thead>
      <tbody>{''.join(trs)}</tbody></table>
      <table class="ft" style="width:62%;margin:16px auto 0 auto;font-size:14px;">
       <thead><tr><th colspan="3">Vorzeichenregel für Verb. f. φ</th></tr></thead>
       <tbody><tr><td class="c">Δφ = φ<sub>a</sub> − φ<sub>g</sub>:</td><td class="c gl">+</td><td class="c gl">−</td></tr>
       <tr><td class="c">Azimut vom oberen Pol:</td><td class="c gl">−</td><td class="c gl">+</td></tr>
       <tr><td class="c">Azimut vom unteren Pol:</td><td class="c gl">+</td><td class="c gl">−</td></tr></tbody></table>"""
    return _page(common_css, w, h, page, body, "Tafel F IV",
                 "Breitenhöhenverbesserung (Verb. f. φ)", font_px=13.6, line=1.22)


def render_f5(page, w, h, common_css):
    trs = []
    for r in range(1, 31):
        hrs = f'<td class="rl">{r}</td><td>{r * 15}°</td>' if r <= 24 else '<td class="rl"></td><td></td>'
        mins = (f'<td class="gl c">{r}</td><td>{r // 4}° {r % 4 * 15:02d}′</td>'
                f'<td class="sl c">{r + 30}</td><td>{(r + 30) // 4}° {(r + 30) % 4 * 15:02d}′</td>')
        secs = (f'<td class="gl c">{r}</td><td>{r // 4}′ {r % 4 * 15:02d}″</td>'
                f'<td class="sl c">{r + 30}</td><td>{(r + 30) // 4}′ {(r + 30) % 4 * 15:02d}″</td>')
        cls = ' class="ge"' if r % 5 == 0 else ''
        trs.append(f'<tr{cls}>{hrs}{mins}{secs}</tr>')
    t1 = f"""<table class="ft"><thead><tr><th colspan="2">Stunden</th><th colspan="4" class="gl">Minuten</th>
      <th colspan="4" class="gl">Sekunden</th></tr>
      <tr><th>h</th><th>°</th><th class="gl">m</th><th>° ′</th><th class="sl">m</th><th>° ′</th>
      <th class="gl">s</th><th>′ ″</th><th class="sl">s</th><th>′ ″</th></tr></thead><tbody>{''.join(trs)}</tbody></table>"""
    trs2 = []
    for r in range(1, 31):
        tds = []
        for base in (0, 30, 60, 90, 120, 150):
            v = base + r
            tm = v * 4
            tds.append(f'<td class="{"gl" if base else "rl"} c">{v}</td><td>{tm // 60} {tm % 60:02d}</td>')
        cls = ' class="ge"' if r % 5 == 0 else ''
        trs2.append(f'<tr{cls}>{"".join(tds)}</tr>')
    hd = "".join(f'<th class="{"gl" if k else ""}">° (′)</th><th>h m (m s)</th>' for k in range(6))
    t2 = f"""<div class="ft-sub" style="text-align:center;margin:12px 0 4px;">Verwandlung von Gradmaß in Zeitmaß</div>
      <table class="ft"><thead><tr>{hd}</tr></thead><tbody>{''.join(trs2)}</tbody></table>
      <div class="ft-note">0,1<sup>s</sup> = 1,5″ · 0,1′ = 0,4<sup>s</sup> · Für Bogenminuten die Spalte (′) → (m s) benutzen.</div>"""
    return _page(common_css, w, h, page, t1 + t2, "Tafel F V",
                 "Verwandlung von Zeitmaß in Gradmaß", font_px=12.4, line=1.08)


CORR_ALTS = tuple(range(3, 20)) + tuple(range(20, 91, 2))
MOON_HP = (54, 55, 56, 57, 58, 59, 60, 61)
STAR_EYES = (0, 2, 4, 5, 6, 8, 10, 12, 14)


def _corr_table(head_label, cols, fn, fmt_col):
    head = "".join(f'<th class="sl">{fmt_col(c)}</th>' for c in cols)
    trs = []
    for a in CORR_ALTS:
        tds = [f'<td class="rl">{a}°</td>']
        for c in cols:
            v = fn(a, c)
            sign = "+" if v >= 0 else "−"
            tds.append(f'<td class="sl">{sign}{abs(v):.1f}</td>')
        cls = ' class="ge"' if a in (9, 19, 30, 50, 70) else ''
        trs.append(f'<tr{cls}>{"".join(tds)}</tr>')
    return f"""<table class="ft"><thead><tr><th>{head_label}</th>{head}</tr></thead>
      <tbody>{''.join(trs)}</tbody></table>"""


def moon_lower(a, hp):
    return -bennett(a) + hp * math.cos(_r(a)) + 0.2725 * hp


def render_f6(page, w, h, common_css):
    t = _corr_table("h \\ HP", MOON_HP, moon_lower, lambda c: f"{c}′")
    note = ("Gesamtbeschickung für den <b>Unterrand</b> des Mondes bei Augeshöhe 0 m: "
            "Strahlenbrechung, Höhenparallaxe (HP·cos h) und Halbmesser (0,2725·HP). "
            "Kimmtiefe (Seite 12) besonders abziehen. Oberrand: zusätzlich −2 × Halbmesser.")
    return _page(common_css, w, h, page, t + f'<div class="ft-note">{note}</div>', "Tafel F VI",
                 "Gesamtbeschickung für Mondhöhen (Kimmabstand)", font_px=13.2, line=1.14)


def render_f7(page, w, h, common_css):
    t = _corr_table("h \\ Augeshöhe", STAR_EYES, lambda a, e: -bennett(a) - dip(e), lambda c: f"{c} m")
    note = ("Gesamtbeschickung für Sterne und Planeten = − Kimmtiefe − Strahlenbrechung. "
            "Venus und Mars bei Tage: Parallaxe vernachlässigt.")
    return _page(common_css, w, h, page, t + f'<div class="ft-note">{note}</div>', "Tafel F VII",
                 "Gesamtbeschickung für Stern- und Planetenhöhen (Kimmabstand)", font_px=13.2, line=1.14)


def render_f9(page, w, h, common_css):
    t = _corr_table("h \\ HP", MOON_HP, lambda a, hp: -bennett(a) + hp * math.cos(_r(a)), lambda c: f"{c}′")
    note = ("Libellenquadrant: es wird die <b>Mitte</b> des Mondes gemessen, keine Kimmtiefe, kein Halbmesser. "
            "Beschickung = − Strahlenbrechung + HP·cos h.")
    return _page(common_css, w, h, page, t + f'<div class="ft-note">{note}</div>', "Tafel F IX",
                 "Gesamtbeschickung für Mondhöhen (Libellenquadrant)", font_px=13.2, line=1.14)


def render_f10(page, w, h, common_css):
    cols = ("Sonne", "Sterne/Planeten")
    fn = (lambda a, c: -bennett(a) + 0.15 * math.cos(_r(a)) if c == "Sonne" else -bennett(a))
    t = _corr_table("h", cols, fn, lambda c: c)
    note = ("Libellenquadrant: Mitte des Gestirns, keine Kimmtiefe, kein Halbmesser. "
            "Sonne: − Strahlenbrechung + Parallaxe 0,15′·cos h.")
    return _page(common_css, w, h, page, t + f'<div class="ft-note">{note}</div>', "Tafel F X",
                 "Gesamtbeschickung für Sonne, Sterne und Planeten (Libellenquadrant)", font_px=13.2, line=1.14)


def render_f11(page, w, h, common_css):
    i0 = int(page["col"])
    cols = [i for i in range(i0, i0 + F11_COLS) if i * T_STEP_MIN <= 360]
    head = "".join(f'<th class="gl">{t_label(i)[0]}<br><span class="ft-tiny">{t_label(i)[1]}</span></th>' for i in cols)
    trs = []
    for row in range(0, 71):
        tds = [f'<td class="rl">{row}</td>']
        for i in cols:
            p, k = f11_cell(i * T_STEP_MIN / 4.0, row)
            pm = int(round(p * 60.0))
            tds.append(f'<td class="gl">{pm // 60}° {pm % 60:2d}′ <span class="ft-tiny">.{int(round(k * 100)):02d}</span></td>'
                       if k < 0.995 else f'<td class="gl">{pm // 60}° {pm % 60:2d}′ <span class="ft-tiny">{k:.2f}</span></td>')
        cls = ' class="ge"' if row % 10 == 9 or row == 0 else ''
        trs.append(f'<tr{cls}>{"".join(tds)}</tr>')
    az = "".join(f'<td class="gl">{i * T_STEP_MIN // 4}°</td>' for i in cols)
    body = f"""<table class="ft"><thead><tr><th>δ oder h \\ t</th>{head}</tr></thead>
      <tbody>{''.join(trs)}</tbody><tfoot><tr><td>Azimut:</td>{az}</tr></tfoot></table>
      <div class="ft-note">Kleine Zahl: Änderung von P für 1′ in δ oder h (Schaltwerte Seite 99).
      Azimutregel: 1) t &gt; 6<sup>h</sup>: vom oberen Pol; 2) t &lt; 6<sup>h</sup>: δ, φ gleichnamig und δ &gt; Gr. δ
      vom oberen, δ &lt; Gr. δ vom unteren Pol; δ, φ ungleichnamig vom unteren Pol.</div>"""
    return _page(common_css, w, h, page, body, "Tafel F XI",
                 "Zusammenstellung der P-Werte und Änderungen für 1′ in δ oder h", font_px=12.2, line=1.06)


def render_f11_interp(page, w, h, common_css):
    coefs = (10, 20, 30, 40, 50, 60, 70, 80, 90, 1, 2, 3, 4, 5, 6, 7, 8, 9)
    head = "".join(f'<th class="{"gl" if c == 1 else "sl"}">.{c:02d}</th>' for c in coefs)
    trs = []
    for m in range(1, 61):
        tds = [f'<td class="rl">{m}</td>']
        for c in coefs:
            tds.append(f'<td class="{"gl" if c == 1 else "sl"}">{m * c / 100.0 + 1e-9:.1f}</td>')
        cls = ' class="ge"' if m % 10 == 0 else ''
        trs.append(f'<tr{cls}>{"".join(tds)}</tr>')
    body = f"""<table class="ft"><thead><tr><th>′</th>{head}</tr></thead><tbody>{''.join(trs)}</tbody></table>
      <div class="ft-note">Eingang: Unterschied in δ oder h (′) links, Änderung für 1′ oben;
      Zehntel- und Hundertstelspalte addieren.</div>"""
    return _page(common_css, w, h, page, body, "Tafel F XI", "Schaltwerte für P", font_px=13.4, line=1.13)


RENDERERS = {
    "ftafel_f1": render_f1, "ftafel_f1_high": render_f1_high, "ftafel_f2": render_f2,
    "ftafel_f3": render_f3, "ftafel_f4": render_f4, "ftafel_f5": render_f5,
    "ftafel_f6": render_f6, "ftafel_f7": render_f7, "ftafel_f9": render_f9,
    "ftafel_f10": render_f10, "ftafel_f11": render_f11, "ftafel_f11_interp": render_f11_interp,
}


def render(page, w, h, common_css):
    return RENDERERS[page["kind"]](page, w, h, common_css)


def page_specs():
    """Ordered F-Tafel page list (kind + parameters), F VIII excluded (already in the book)."""
    spec = [{"kind": "ftafel_f1", "col": c} for c in range(0, 91, F1_COLS)]
    spec += [{"kind": "ftafel_f1_high", "col": c} for c in range(0, 91, 2 * F1_HIGH_COLS)]
    spec += [{"kind": "ftafel_f2", "deg": d} for d in range(0, 90, 9)]
    spec += [{"kind": "ftafel_f3", "set": s} for s in range(len(F3_LAT_SETS))]
    spec += [{"kind": k} for k in ("ftafel_f4", "ftafel_f5", "ftafel_f6", "ftafel_f7", "ftafel_f9", "ftafel_f10")]
    spec += [{"kind": "ftafel_f11", "col": c} for c in range(0, 91, F11_COLS)]
    spec += [{"kind": "ftafel_f11_interp"}]
    return spec
