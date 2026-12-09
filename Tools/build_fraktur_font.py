#!/usr/bin/env python3
"""
Vectorize Books/morse-notepad/src/font_atlas_fraktur.png into a crisp TrueType font
(KriegsmarineFraktur1939.ttf) for both headless Chromium (@font-face) and Pillow.

Features:
- Exact vector outlines traced from the 2000x1500 Fraktur RGBA atlas (4x supersampled).
- True proportional uppercase (Latin, Cyrillic + Yo, German umlauts) and authentic
  Small Caps for lowercase so mixed-case book prose stays legible and uniform.
- Uniform tabular-width digits (0-9) so dense 61-row Sonne tables align perfectly.
- Synthesized matching-style Fraktur punctuation/diacritics (;, en/em-dash, minus,
  E-acute, German ss-ligature, underscore, degree, quotes, asterisk, percent, guillemets).
"""
from pathlib import Path
import math
import cv2
import numpy as np
from PIL import Image
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen

REPO_ROOT = Path(__file__).resolve().parent.parent
SRC_ATLAS = REPO_ROOT / "Books" / "morse-notepad" / "src" / "font_atlas_fraktur.png"
OUT_TTF = REPO_ROOT / "Books" / "elektra-sonne" / "assets" / "KriegsmarineFraktur1939.ttf"

ATLAS_COLS = 16
ATLAS_ROWS = 8
ATLAS_CHARSET = (
    " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
    "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ"
    "ÄÖÜ:.-/()+=,·!?"
)

# Font coordinate metrics (measured from 2000x1500 atlas: cap top=44, baseline=138 -> 94px)
UPM = 1000
CAP_HEIGHT_PX = 94.0
BASELINE_PX = 138.0
CAP_HEIGHT_FU = 720.0
SCALE = CAP_HEIGHT_FU / CAP_HEIGHT_PX  # ~7.6596 font units per atlas pixel
ASCENDER = 940
DESCENDER = -220
LSB = 48
RSB = 48
SMALL_CAP_SX = 0.80
SMALL_CAP_SY = 0.76
DIGIT_ADVANCE = 568  # Uniform tabular figure width


def signed_area(pts):
    """Shoelace signed area in Y-up font coordinates (>0 CCW, <0 CW)."""
    n = len(pts)
    if n < 3:
        return 0.0
    s = 0.0
    for i in range(n):
        x0, y0 = pts[i]
        x1, y1 = pts[(i + 1) % n]
        s += x0 * y1 - x1 * y0
    return 0.5 * s


def extract_contours_from_alpha(cell_alpha: np.ndarray, scale_up: int = 4, eps: float = 1.05):
    """
    Extract TrueType-oriented polygons (Y-up, pixel origin at top-left before transform)
    as list of contours where outer contours are CW and holes are CCW in Y-up font coords.
    Returns (contours_in_font_units, min_x_fu, max_x_fu).
    """
    h, w = cell_alpha.shape
    up = cv2.resize(cell_alpha, (w * scale_up, h * scale_up), interpolation=cv2.INTER_CUBIC)
    # Pad so contours touching cell edge still close cleanly
    pad = 16
    up_pad = cv2.copyMakeBorder(up, pad, pad, pad, pad, cv2.BORDER_CONSTANT, value=0)
    _, mask = cv2.threshold(up_pad, 124, 255, cv2.THRESH_BINARY)

    contours, hierarchy = cv2.findContours(mask, cv2.RETR_TREE, cv2.CHAIN_APPROX_NONE)
    if not contours or hierarchy is None:
        return [], 0, 0

    hier = hierarchy[0]
    raw_polys = []

    for i, cnt in enumerate(contours):
        if cv2.contourArea(cnt) < 12.0:
            continue
        # Compute nesting depth: even = solid outer (CW in Y-up), odd = hole (CCW in Y-up)
        depth = 0
        parent = hier[i][3]
        while parent != -1:
            depth += 1
            parent = hier[parent][3]

        approx = cv2.approxPolyDP(cnt, epsilon=eps, closed=True)
        if len(approx) < 3:
            continue

        pts = []
        for p in approx:
            px = (float(p[0][0]) - pad) / scale_up
            py = (float(p[0][1]) - pad) / scale_up
            fx = px * SCALE
            fy = (BASELINE_PX - py) * SCALE
            pts.append((fx, fy))

        area = signed_area(pts)
        want_cw = (depth % 2 == 0)
        if want_cw and area > 0:
            pts.reverse()
        elif (not want_cw) and area < 0:
            pts.reverse()

        raw_polys.append(pts)

    if not raw_polys:
        return [], 0, 0

    min_x = min(x for poly in raw_polys for x, _ in poly)
    max_x = max(x for poly in raw_polys for x, _ in poly)
    # Normalize left edge to x = 0 so callers control LSB/advance cleanly
    shifted = [[(x - min_x, y) for x, y in poly] for poly in raw_polys]
    return shifted, 0.0, max_x - min_x


def transform_polys(polys, sx=1.0, sy=1.0, dx=0.0, dy=0.0, shear_x=0.0):
    out = []
    for poly in polys:
        t = [(x * sx + y * shear_x + dx, y * sy + dy) for x, y in poly]
        # Ensure orientation preserved if negative scale ever used
        if sx * sy < 0:
            t.reverse()
        out.append(t)
    return out


def polys_bbox(polys):
    if not polys:
        return (0.0, 0.0, 0.0, 0.0)
    xs = [x for poly in polys for x, _ in poly]
    ys = [y for poly in polys for _, y in poly]
    return (min(xs), min(ys), max(xs), max(ys))


def rect_cw(x0, y0, x1, y1):
    """Clockwise rectangle in Y-up coordinates (solid)."""
    return [(x0, y0), (x0, y1), (x1, y1), (x1, y0)]


def diamond_cw(cx, cy, rx, ry):
    """Gothic diamond stroke cap/dot (CW in Y-up)."""
    return [(cx, cy + ry), (cx + rx, cy), (cx, cy - ry), (cx - rx, cy)]


def ring_polys(cx, cy, r_out, r_in, segs=20):
    """Solid circular ring (outer CW, inner CCW)."""
    outer = []
    inner = []
    for i in range(segs):
        a = -2.0 * math.pi * i / segs  # CW
        outer.append((cx + r_out * math.cos(a), cy + r_out * math.sin(a)))
    for i in range(segs):
        a = 2.0 * math.pi * i / segs  # CCW
        inner.append((cx + r_in * math.cos(a), cy + r_in * math.sin(a)))
    return [outer, inner]


def build_tt_glyph(polys):
    pen = TTGlyphPen(None)
    for poly in polys:
        rounded = [(int(round(x)), int(round(y))) for x, y in poly]
        # Deduplicate consecutive identical vertices
        clean = []
        for pt in rounded:
            if not clean or pt != clean[-1]:
                clean.append(pt)
        if len(clean) >= 2 and clean[0] == clean[-1]:
            clean.pop()
        if len(clean) < 3:
            continue
        pen.moveTo(clean[0])
        for pt in clean[1:]:
            pen.lineTo(pt)
        pen.closePath()
    return pen.glyph()


def build_font():
    img = Image.open(SRC_ATLAS).convert("RGBA")
    alpha = np.array(img)[:, :, 3]
    ah, aw = alpha.shape
    cw = aw / float(ATLAS_COLS)
    ch = ah / float(ATLAS_ROWS)

    # Extract base glyphs from atlas
    base_glyphs = {}  # char -> (polys_at_x0, width_fu)
    for idx, ch_sym in enumerate(ATLAS_CHARSET):
        if ch_sym == " ":
            continue
        col = idx % ATLAS_COLS
        row = idx // ATLAS_COLS
        x0 = int(round(col * cw))
        y0 = int(round(row * ch))
        x1 = int(round((col + 1) * cw))
        y1 = int(round((row + 1) * ch))
        cell = alpha[y0:y1, x0:x1]
        polys, _, gw = extract_contours_from_alpha(cell)
        if polys:
            base_glyphs[ch_sym] = (polys, gw)

    glyph_polys = {}  # glyph_name -> (polys, advance_width)
    cmap = {}

    def register(codepoint: int, name: str, polys, advance: int):
        glyph_polys[name] = (polys, int(round(advance)))
        cmap[codepoint] = name

    # .notdef (empty box)
    notdef_p = [
        rect_cw(60, 0, 440, 680),
        list(reversed(rect_cw(110, 50, 390, 630))),
    ]
    glyph_polys[".notdef"] = (notdef_p, 500)

    # Space & NBSP
    register(0x0020, "space", [], 295)
    register(0x00A0, "nbspace", [], 295)

    # 1. Atlas glyphs (uppercase, digits, punctuation)
    for ch_sym, (polys, gw) in base_glyphs.items():
        cp = ord(ch_sym)
        gname = f"u{cp:04X}"
        if ch_sym.isdigit():
            # Tabular uniform advance width, centered horizontally
            dx = (DIGIT_ADVANCE - gw) * 0.5
            register(cp, gname, transform_polys(polys, dx=dx), DIGIT_ADVANCE)
        elif ch_sym in ".,:·":
            pad_lr = 55
            register(cp, gname, transform_polys(polys, dx=pad_lr), gw + 2 * pad_lr)
        elif ch_sym in "()":
            pad_lr = 34
            register(cp, gname, transform_polys(polys, dx=pad_lr), gw + 2 * pad_lr)
        else:
            register(cp, gname, transform_polys(polys, dx=LSB), gw + LSB + RSB)

    # 2. Lowercase -> authentic Small Caps (preserving visual hierarchy in book prose)
    for ch_sym, (polys, gw) in base_glyphs.items():
        low = ch_sym.lower()
        if low != ch_sym and len(low) == 1 and ord(low) not in cmap:
            sc_lsb = LSB * 0.92
            sc_polys = transform_polys(polys, sx=SMALL_CAP_SX, sy=SMALL_CAP_SY, dx=sc_lsb)
            sc_w = gw * SMALL_CAP_SX
            sc_adv = sc_w + sc_lsb * 2.0
            register(ord(low), f"u{ord(low):04X}", sc_polys, sc_adv)

    # 3. Synthesized Fraktur typography glyphs (matching stroke weight & style)
    dash_p, dash_w = base_glyphs["-"]
    dot_p, dot_w = base_glyphs["."]
    comma_p, comma_w = base_glyphs[","]
    colon_p, colon_w = base_glyphs[":"]
    slash_p, slash_w = base_glyphs["/"]
    e_p, e_w = base_glyphs["E"]
    s_p, s_w = base_glyphs["S"]

    # Semicolon ';' -> upper dot of ':' + ','
    _, _, _, dot_y1 = polys_bbox(dot_p)
    upper_dot = transform_polys(dot_p, dx=55, dy=375)
    low_comma = transform_polys(comma_p, dx=55)
    register(0x003B, "semicolon", upper_dot + low_comma, max(dot_w, comma_w) + 110)

    # En-dash '–', Em-dash '—', Minus '−'
    for cp, name, sx in [(0x2013, "endash", 1.35), (0x2014, "emdash", 1.90), (0x2212, "minus", 1.15)]:
        dp = transform_polys(dash_p, sx=sx, dx=44)
        register(cp, name, dp, dash_w * sx + 88)

    # Underscore '_' (used in Post_Erde, Door_Tubes, Cap_Battery, Cover_Top_Antenna)
    _, dy0, _, dy1 = polys_bbox(dash_p)
    bar_h = max(48.0, (dy1 - dy0) * 0.68)
    u_w = 340.0
    register(0x005F, "underscore", [rect_cw(24, -82, 24 + u_w, -82 + bar_h)], u_w + 48)

    # Acute accent + E-acute 'É' / 'é' (Plonéis)
    acute_p = transform_polys(slash_p, sx=0.36, sy=0.22, dx=0, dy=0)
    ax0, ay0, ax1, ay1 = polys_bbox(acute_p)
    acute_norm = transform_polys(acute_p, dx=-ax0, dy=-ay0)
    acute_w = ax1 - ax0
    e_acute = transform_polys(e_p, dx=LSB) + transform_polys(
        acute_norm, dx=LSB + (e_w - acute_w) * 0.55, dy=765
    )
    register(0x00C9, "Eacute", e_acute, e_w + LSB + RSB)
    e_sc = transform_polys(e_p, sx=SMALL_CAP_SX, sy=SMALL_CAP_SY, dx=LSB * 0.85)
    e_sc_w = e_w * SMALL_CAP_SX
    e_sc_acute = e_sc + transform_polys(
        acute_norm, sx=0.85, sy=0.85, dx=LSB * 0.85 + (e_sc_w - acute_w * 0.85) * 0.55, dy=605
    )
    register(0x00E9, "eacute", e_sc_acute, e_sc_w + LSB * 1.7)

    # German 'ß' -> Small-Caps 'SS' ligature (historically authentic in German caps/small-caps Fraktur)
    s_sc_w = s_w * SMALL_CAP_SX
    s1 = transform_polys(s_p, sx=SMALL_CAP_SX, sy=SMALL_CAP_SY, dx=LSB * 0.85)
    s2 = transform_polys(s_p, sx=SMALL_CAP_SX, sy=SMALL_CAP_SY, dx=LSB * 0.85 + s_sc_w + 32)
    register(0x00DF, "germandbls", s1 + s2, s_sc_w * 2 + 32 + LSB * 1.7)

    # Degree '°' (crisp open ring at cap top, legible even at 13-14px table sizes)
    deg_p = ring_polys(155, 608, 118, 62, segs=22)
    register(0x00B0, "degree", deg_p, 310)

    # Percent '%' (Fraktur slash + two small Gothic rings)
    pct_slash = transform_polys(slash_p, sx=1.0, sy=0.95, dx=145, dy=10)
    pct_top = ring_polys(138, 560, 88, 40, segs=18)
    pct_bot = ring_polys(462, 145, 88, 40, segs=18)
    register(0x0025, "percent", pct_slash + pct_top + pct_bot, 600)

    # Prime '′', Double-prime '″', Apostrophe ''', Straight quote '"'
    tick = [(40, 520), (88, 725), (144, 725), (84, 520)]  # CW slanted tick
    register(0x2032, "minute", [tick], 185)
    register(0x0027, "quotesingle", [tick], 185)
    tick2 = transform_polys([tick], dx=115)
    register(0x2033, "second", [tick] + tick2, 300)
    register(0x0022, "quotedbl", [tick] + tick2, 300)

    # Guillemets '«' and '»'
    def chev_left(ox):
        return [
            (ox + 150, 485), (ox + 188, 448), (ox + 72, 330),
            (ox + 188, 212), (ox + 150, 175), (ox, 330)
        ]

    def chev_right(ox):
        return [
            (ox, 448), (ox + 38, 485), (ox + 188, 330),
            (ox + 38, 175), (ox, 212), (ox + 116, 330)
        ]

    register(0x00AB, "guillemotleft", [chev_left(44), chev_left(174)], 415)
    register(0x00BB, "guillemotright", [chev_right(44), chev_right(174)], 415)

    # Less-than '<', Greater-than '>', Greater-or-equal '≥'
    lt_poly = [
        (370, 565), (410, 515), (138, 345),
        (410, 175), (370, 125), (52, 345)
    ]
    gt_poly = [
        (52, 515), (92, 565), (410, 345),
        (92, 125), (52, 175), (324, 345)
    ]
    register(0x003C, "less", [lt_poly], 460)
    register(0x003E, "greater", [gt_poly], 460)
    ge_gt = transform_polys([gt_poly], dy=60)
    ge_bar = [rect_cw(56, 48, 404, 118)]
    register(0x2265, "greaterequal", ge_gt + ge_bar, 460)

    # Tilde '~' and Approximately equal '≈'
    def wave_poly(cy, amp=46.0, thick=38.0, x0=44.0, x1=436.0, steps=20):
        top_pts = []
        bot_pts = []
        for i in range(steps + 1):
            t = i / float(steps)
            x = x0 + (x1 - x0) * t
            y = cy + amp * math.sin(t * 2.0 * math.pi)
            top_pts.append((x, y + thick))
            bot_pts.append((x, y - thick))
        return top_pts + list(reversed(bot_pts))  # CW in Y-up

    register(0x007E, "asciitilde", [wave_poly(350)], 480)
    register(0x2248, "approxequal", [wave_poly(455, amp=36, thick=32), wave_poly(245, amp=36, thick=32)], 480)

    # Vulgar fraction '½' built from atlas '1', '/', '2'
    one_p, _ = base_glyphs["1"]
    two_p, _ = base_glyphs["2"]
    h1 = transform_polys(one_p, sx=0.52, sy=0.52, dx=44, dy=345)
    hslash = transform_polys(slash_p, sx=0.78, sy=0.88, dx=205, dy=15)
    h2 = transform_polys(two_p, sx=0.52, sy=0.52, dx=390, dy=0)
    register(0x00BD, "onehalf", h1 + hslash + h2, 690)

    # Greek Δ, λ, φ (for convergency formula c = ½ · Δλ · sin(φm))
    delta_out = [(280, 720), (510, 0), (50, 0)]  # CW
    delta_in = [(280, 520), (165, 86), (395, 86)]  # CCW hole
    register(0x0394, "Delta", [delta_out, delta_in], 560)

    lam_main = [(120, 720), (210, 720), (470, 0), (370, 0)]  # CW
    lam_leg = [(265, 385), (315, 305), (145, 0), (55, 0)]  # CW
    register(0x03BB, "lambda", [lam_main, lam_leg], 520)

    phi_ring = ring_polys(275, 300, 215, 130, segs=24)
    phi_stem = [rect_cw(232, -135, 318, 695)]
    register(0x03C6, "phi", phi_ring + phi_stem, 550)

    # Ampersand '&' (clean Gothic-weight ampersand: upper & lower loops + diagonal tail)
    amp_top = ring_polys(255, 550, 150, 72, segs=20)
    amp_bot = ring_polys(240, 215, 195, 112, segs=22)
    amp_diag = [(135, 495), (215, 535), (525, 0), (435, 0)]  # CW
    amp_cross = [(340, 385), (425, 385), (535, 295), (485, 235), (340, 325)]  # CW
    register(0x0026, "ampersand", amp_top + amp_bot + [amp_diag, amp_cross], 570)

    # Asterisk '*' (bold 6-pointed Gothic star near cap top)
    star_polys = []
    scx, scy = 185, 580
    for deg in (0, 60, 120):
        rad = math.radians(deg)
        c, s = math.cos(rad), math.sin(rad)
        hw, hh = 26, 125
        pts = [(-hw, -hh), (-hw, hh), (hw, hh), (hw, -hh)]
        star_polys.append([(scx + x * c - y * s, scy + x * s + y * c) for x, y in pts])
    register(0x002A, "asterisk", star_polys, 370)

    # Plus-minus '±'
    plus_p, plus_w = base_glyphs["+"]
    pm_plus = transform_polys(plus_p, sy=0.85, dx=44, dy=115)
    pm_bar = transform_polys(dash_p, sx=1.15, dx=44, dy=-260)
    register(0x00B1, "plusminus", pm_plus + pm_bar, max(plus_w, dash_w * 1.15) + 88)

    # Right/Left/Up/Down arrows '→', '←', '↑', '↓'
    arr_r = [
        (44, 385), (390, 385), (320, 465), (370, 505),
        (510, 345), (370, 185), (320, 225), (390, 305), (44, 305)
    ]
    register(0x2192, "arrowright", [arr_r], 555)
    # Left arrow (mirror X around 277 -> reverse to keep CW)
    arr_l = list(reversed([(554 - x, y) for x, y in arr_r]))
    register(0x2190, "arrowleft", [arr_l], 555)
    # Up arrow (rotate +90 deg CCW around (277,345): (x',y') = (cx - (y-cy), cy + (x-cx)))
    arr_u = [(220 - (y - 345), 345 + (x - 277)) for x, y in arr_r]
    register(0x2191, "arrowup", [arr_u], 440)
    # Down arrow (rotate -90 deg around (277,345): (x',y') = (cx + (y-cy), cy - (x-cx)))
    arr_d = [(220 + (y - 345), 345 - (x - 277)) for x, y in arr_r]
    register(0x2193, "arrowdown", [arr_d], 440)

    # Right single quotation mark '’' (e.g. Al Na’ir)
    register(0x2019, "quoteright", [tick], 185)

    # Multiplication sign '×'
    mul_polys = []
    for deg in (45, -45):
        rad = math.radians(deg)
        c, s = math.cos(rad), math.sin(rad)
        hw, hh = 34, 175
        pts = [(-hw, -hh), (-hw, hh), (hw, hh), (hw, -hh)]
        mul_polys.append([(230 + x * c - y * s, 340 + x * s + y * c) for x, y in pts])
    register(0x00D7, "multiply", mul_polys, 460)

    # Horizontal ellipsis '…' (three Fraktur dots)
    ell = (
        transform_polys(dot_p, dx=44)
        + transform_polys(dot_p, dx=44 + dot_w + 55)
        + transform_polys(dot_p, dx=44 + 2 * (dot_w + 55))
    )
    register(0x2026, "ellipsis", ell, 88 + 3 * dot_w + 110)

    # Subscripts '₀' and '₁'
    zero_p, zero_w = base_glyphs["0"]
    sub0 = transform_polys(zero_p, sx=0.55, sy=0.55, dx=28, dy=-85)
    sub1 = transform_polys(one_p, sx=0.55, sy=0.55, dx=28, dy=-85)
    register(0x2080, "zeroinferior", sub0, zero_w * 0.55 + 56)
    register(0x2081, "oneinferior", sub1, zero_w * 0.55 + 56)

    # Numero sign '№' (atlas 'N' + raised ring + baseline underline)
    n_p, n_w = base_glyphs["N"]
    num_ring = ring_polys(LSB + n_w + 135, 535, 105, 54, segs=18)
    num_bar = [rect_cw(LSB + n_w + 36, 290, LSB + n_w + 234, 354)]
    register(0x2116, "afii61352", transform_polys(n_p, dx=LSB) + num_ring + num_bar, LSB + n_w + 275)

    # Square root '√'
    sqrt_poly = [
        (36, 305), (124, 340), (222, 128), (370, 715), (470, 715),
        (470, 650), (412, 650), (242, 0), (186, 0), (92, 275), (36, 255)
    ]
    register(0x221A, "radical", [sqrt_poly], 490)

    # Greek lowercase γ (GHA Aries), δ (declination), θ (crossing angle), τ (time increment)
    # Plus uppercase aliases so CSS text-transform: uppercase never triggers font fallback
    gam_l = [(44, 520), (132, 520), (262, 110), (204, 110)]  # CW
    gam_r = [(356, 520), (442, 520), (245, -140), (165, -140)]  # CW
    register(0x03B3, "gamma", [gam_l, gam_r], 485)
    register(0x0393, "Gamma", [gam_l, gam_r], 485)

    del_ring = ring_polys(245, 225, 198, 116, segs=22)
    del_neck = [
        (165, 385), (108, 495), (118, 635), (255, 725), (410, 685),
        (385, 610), (260, 645), (192, 595), (190, 505), (245, 410)
    ]  # CW
    register(0x03B4, "delta", del_ring + [del_neck], 490)

    th_ring = ring_polys(260, 355, 220, 132, segs=24)
    th_bar = [rect_cw(110, 315, 410, 395)]
    register(0x03B8, "theta", th_ring + th_bar, 520)
    register(0x0398, "Theta", th_ring + th_bar, 520)

    tau_top = [rect_cw(44, 445, 446, 525)]
    tau_stem = [(202, 465), (288, 465), (288, 95), (355, 52), (332, -8), (218, 12), (202, 95)]  # CW
    register(0x03C4, "tau", tau_top + [tau_stem], 490)
    register(0x03A4, "Tau", tau_top + [tau_stem], 490)
    register(0x039B, "Lambda", [lam_main, lam_leg], 520)
    register(0x03A6, "Phi", phi_ring + phi_stem, 550)

    # Build TTF via fontTools
    glyph_order = [".notdef"] + [name for name in glyph_polys if name != ".notdef"]
    fb = FontBuilder(UPM, isTTF=True)
    fb.setupGlyphOrder(glyph_order)
    fb.setupCharacterMap(cmap)

    glyf_table = {}
    metrics = {}
    for gname in glyph_order:
        polys, adv = glyph_polys[gname]
        g = build_tt_glyph(polys)
        glyf_table[gname] = g
        if polys:
            min_x = int(round(min(x for p in polys for x, _ in p)))
        else:
            min_x = 0
        metrics[gname] = (int(adv), min_x)

    fb.setupGlyf(glyf_table)
    fb.setupHorizontalMetrics(metrics)
    fb.setupHorizontalHeader(ascent=ASCENDER, descent=DESCENDER)
    fb.setupNameTable({
        "familyName": "KriegsmarineFraktur1939",
        "styleName": "Regular",
        "uniqueFontIdentifier": "RadioNavigation-KriegsmarineFraktur1939-Regular",
        "fullName": "KriegsmarineFraktur1939 Regular",
        "version": "Version 1.0",
        "psName": "KriegsmarineFraktur1939-Regular",
    })
    fb.setupOS2(
        sTypoAscender=ASCENDER,
        sTypoDescender=DESCENDER,
        usWinAscent=ASCENDER,
        usWinDescent=abs(DESCENDER),
        sxHeight=int(CAP_HEIGHT_FU * SMALL_CAP_SY),
        sCapHeight=int(CAP_HEIGHT_FU),
    )
    fb.setupPost()

    OUT_TTF.parent.mkdir(parents=True, exist_ok=True)
    fb.font.save(str(OUT_TTF))
    print(f"[build-fraktur-font] Saved {OUT_TTF} ({OUT_TTF.stat().st_size // 1024} KB, {len(glyph_order)} glyphs, {len(cmap)} codepoints)")


if __name__ == "__main__":
    build_font()
