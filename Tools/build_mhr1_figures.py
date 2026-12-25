#!/usr/bin/env python3
"""
Generate the SVG figures of Books/mhr1-rechenschieber (MHR1 altitude slide rule manual).

Scale extracts are drawn from the rule's own geometry: lower scale 10 * log cos on the middle
cylinder (D 58 mm), upper scale 10 * log cot on the inner cylinder (D 54 mm), one turn per 1/10
of a decade. Every setting therefore looks exactly as it does under the pointers of the 3D model.
Text uses {{key}} placeholders; {{dec}} is the decimal mark of the language.
"""
import base64
import math
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = REPO_ROOT / "Books" / "mhr1-rechenschieber" / "assets"

INK, SOFT, RED = "#1c1813", "#3a3126", "#7d1f16"
STYLE = f"""<style>
    .m-l {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 18px; fill: {INK}; }}
    .m-b {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 18px; font-weight: bold; fill: {INK}; }}
    .m-s {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 15px; fill: {SOFT}; }}
    .m-r {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 18px; font-weight: bold; fill: {RED}; }}
  </style>"""
ARROW = (f'<defs><marker id="m-arr" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="7" markerHeight="7" '
         f'orient="auto-start-reverse"><path d="M0 1L10 5L0 9z" fill="{INK}"/></marker></defs>')


def dm(deg):
    tenths = round(deg * 600)
    return f"{tenths // 600}°{tenths % 600 // 10:02d}{{{{dec}}}}{tenths % 10}′"


def line(x0, y0, x1, y1, width=1.2, color=INK, extra=""):
    return f'<line x1="{x0:.2f}" y1="{y0:.2f}" x2="{x1:.2f}" y2="{y1:.2f}" stroke="{color}" stroke-width="{width}" {extra}/>'


def text(x, y, s, cls="m-l", anchor="middle", extra=""):
    return f'<text class="{cls}" x="{x:.1f}" y="{y:.1f}" text-anchor="{anchor}" {extra}>{s}</text>'


def svg(name, w, h, parts):
    body = "\n  ".join(parts)
    (OUT_DIR / name).write_text(
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}">\n'
        f'  {STYLE}{ARROW}\n  {body}\n</svg>\n', encoding="utf-8", newline="\n")
    print(f"[mhr1-figures] {name}")


def pos_mm(scale, deg):
    """Distance along the unrolled scale in mm."""
    rad = math.radians(deg)
    if scale == "cos":
        return -10 * math.log10(math.cos(rad)) * math.pi * 58
    return 10 * math.log10(math.tan(rad)) * math.pi * 54


def cos_step(minute):
    """Smallest division of the lower scale, in arcminutes, at the given place."""
    d = minute / 60
    return 60 if d < 3 else 30 if d < 10 else 10 if d < 20 else 5 if d < 45 else 2 if d < 60 else 1


def is_labelled(scale, minute):
    whole = minute % 60 == 0
    if scale == "cos":
        d = minute / 60
        return (whole and (d in (0, 5, 10, 15) or 20 <= d < 75) or 75 <= d < 84 and minute % 30 == 0
                or 84 <= d < 88 and minute % 10 == 0 or d >= 88 and minute % 5 == 0)
    d = minute / 60
    return (d <= 2 and minute % 5 == 0 or 2 < d <= 6 and minute % 10 == 0 or 6 < d <= 10 and minute % 30 == 0
            or 10 < d < 80 and whole or 80 <= d < 84 and minute % 30 == 0
            or 84 <= d < 88 and minute % 10 == 0 or d >= 88 and minute % 5 == 0)


def deg_label(minute):
    return f"{minute // 60}°" + (f"{minute % 60}′" if minute % 60 else "")


def strip(scale, value, cx, y, width, k):
    """Scale extract with the pointer on `value`; y is the baseline, k is px per mm."""
    folded = 180 - value if value > 90 else value
    centre = pos_mm(scale, folded) if folded else 0.0
    half = width / 2
    out = [f'<rect x="{cx - half}" y="{y - 5.0 * k:.1f}" width="{width}" height="{7.0 * k:.1f}" '
           f'fill="#f4ecd6" stroke="{SOFT}" stroke-width="1.2"/>']
    start = 0 if scale == "cos" else 20
    x_of = lambda mm: cx + (mm - centre) * k
    last_label_end = -1e9
    left_end = max(cx - half, x_of(pos_mm(scale, start / 60)))
    right_end = min(cx + half, x_of(pos_mm(scale, 89 + 40 / 60)))
    out.append(line(left_end, y, right_end, y, 2.4))
    out.append(line(left_end, y - 1.18 * k, right_end, y - 1.18 * k, 0.9))
    for m in range(start, 89 * 60 + 41):
        if scale == "cos" and m % cos_step(m):
            continue
        x = x_of(pos_mm(scale, m / 60))
        if not cx - half + 2 <= x <= cx + half - 2:
            continue
        labelled = is_labelled(scale, m)
        if labelled or m % 60 == 0:
            tall = 2.42
        else:
            tall = 1.88 if m % 30 == 0 else 1.48 if m % 10 == 0 else 1.18 if m % 5 == 0 else 0.68
        out.append(line(x, y, x, y - tall * k, 1.8 if labelled else 1.0))
        if not labelled:
            if m % 30 == 0 and (2100 if scale == "cos" else 600) < m < (4500 if scale == "cos" else 4800):
                out.append(f'<circle cx="{x:.1f}" cy="{y - 2.85 * k:.1f}" r="{0.17 * k:.1f}" fill="{INK}"/>')
            continue
        size = 1.45 * k
        right = deg_label(m)
        left = deg_label(10800 - m) if scale == "cot" or m >= 35 * 60 else ""
        span = 0.62 * size * max(len(right), len(left))
        if x - span < cx - half:  # cut by the frame: keep the right-hand number only
            left = ""
        if x - (span if left else 0) < last_label_end or x + span > cx + half:
            continue
        last_label_end = x + span + 2
        out.append(line(x, y - 2.42 * k, x, y - 3.9 * k, 1.2))
        style = f'style="font-family:KriegsmarineFraktur1939,Georgia,serif;font-size:{size:.1f}px;fill:{INK}"'
        out.append(f'<text x="{x + 0.25 * k:.1f}" y="{y - 2.72 * k:.1f}" {style}>{right}</text>')
        if left:
            out.append(f'<text x="{x - 0.25 * k:.1f}" y="{y - 2.72 * k:.1f}" text-anchor="end" {style}>{left}</text>')
    # Pointer: hairline above, apex of the red triangle on the baseline
    out.append(line(cx, y - 4.6 * k, cx, y, 1.3, "#b5301f"))
    out.append(f'<path d="M{cx} {y:.1f}l{0.95 * k:.1f} {1.6 * k:.1f}h{-1.9 * k:.1f}z" fill="#b5301f"/>')
    return out


def fig1_parts():
    photo = OUT_DIR / "mhr1_extended.png"
    b64 = base64.b64encode(photo.read_bytes()).decode("ascii")
    x0, w, h = 326, 192, 1130
    parts = [f'<image x="{x0}" y="0" width="{w}" height="{h}" href="data:image/png;base64,{b64}"/>']
    s = h / 1744  # render pixels (crop origin 172,56) to figure units
    at = lambda px, py: (x0 + (px - 172) * s, (py - 56) * s)
    # number, side, target on the 640x1860 render
    for n, side, px, py in (
            (1, "R", 405, 85), (2, "L", 190, 145), (3, "R", 420, 430), (4, "L", 312, 737), (5, "R", 440, 960),
            (6, "L", 250, 1060), (7, "R", 328, 1248), (8, "L", 235, 1440), (9, "R", 345, 1584), (10, "L", 200, 1715)):
        tx, ty = at(px, py)
        ty = max(ty, 21)
        cx = 780 if side == "R" else 64
        inner = cx - 20 if side == "R" else cx + 20
        parts.append(line(inner, ty, tx, ty, 1.3, RED))
        parts.append(f'<circle cx="{tx:.1f}" cy="{ty:.1f}" r="3.4" fill="{RED}"/>')
        parts.append(f'<circle cx="{cx}" cy="{ty:.1f}" r="19" fill="#efe6d0" stroke="{INK}" stroke-width="1.8"/>')
        parts.append(text(cx, ty + 7, n, "m-b"))
        # the name stands on the leader, between the number and the instrument
        parts.append(text(inner + (-6 if side == "R" else 6), ty - 8, f"{{{{fig1.p{n}}}}}", "m-s",
                          "end" if side == "R" else "start"))
    svg("fig1_parts.svg", 844, h, parts)


def fig2_reading():
    parts = []
    for i, (scale, value) in enumerate((("cos", 53 + 15.3 / 60), ("cot", 17 + 8.0 / 60))):
        y = 34 + i * 198
        parts.append(text(422, y - 8, f"{{{{fig2.t{i + 1}}}}}", "m-b"))
        parts += strip(scale, value, 422, y + 98, 800, 19)
        parts.append(text(800, y + 158, "{{fig2.right}} " + dm(value), "m-r", "end"))
        parts.append(text(44, y + 158, "{{fig2.left}} " + dm(180 - value), "m-l", "start"))
    svg("fig2_reading.svg", 844, 396, parts)


def fig3_zigzag():
    parts = [text(330, 26, "{{fig3.i}}", "m-b"), text(560, 26, "{{fig3.ii}}", "m-b")]
    rows = (("0", "δ", "t", "x"), ("x", "t", "y", "Az"), ("Az", "y", "0", "h"))
    for i, (a, b, c, d) in enumerate(rows):
        y = 44 + i * 186
        parts.append(f'<rect x="160" y="{y}" width="600" height="178" fill="rgba(120,98,64,0.07)" stroke="{INK}" stroke-width="1.6"/>')
        ys = [y + 30, y + 70, y + 112, y + 152]
        parts.append(text(110, y + 98, ("I", "II", "III")[i], "m-b", extra='style="font-size:34px"'))
        for (x, yy, s, note, red) in ((330, ys[0], a, "set", 0), (560, ys[1], b, "lock", 0),
                                      (330, ys[2], c, "turn", 0), (560, ys[3], d, "read", 1)):
            parts.append(text(x, yy + 9, s, "m-r" if red else "m-b", extra='style="font-size:27px"'))
            parts.append(text(x - 34 if x == 330 else x + 34, yy + 6, f"{{{{fig3.{note}}}}}", "m-s",
                              "end" if x == 330 else "start"))
        for p, q in ((0, 1), (1, 2), (2, 3)):
            xa, xb = (356, 532) if p != 1 else (532, 356)
            parts.append(line(xa, ys[p] + 4, xb, ys[q] - 4, 1.7, INK, 'marker-end="url(#m-arr)"'))
    svg("fig3_zigzag.svg", 844, 606, parts)


def fig4_azimuth():
    cx, cy, r = 422, 200, 150
    parts = [f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="none" stroke="{INK}" stroke-width="2"/>']
    for a in range(0, 360, 10):
        s, c = math.sin(math.radians(a)), math.cos(math.radians(a))
        n = 14 if a % 30 == 0 else 8
        parts.append(line(cx + r * s, cy - r * c, cx + (r - n) * s, cy - (r - n) * c, 1.3))
    for s, dx, dy in (("N", 0, -r - 10), ("S", 0, r + 24), ("{{fig4.e}}", r + 20, 6), ("W", -r - 20, 6)):
        parts.append(text(cx + dx, cy + dy, s, "m-b"))
    parts.append(line(cx, cy - r, cx, cy + r, 1.1, SOFT, 'stroke-dasharray="5,5"'))
    az = 180 - (57 + 42.4 / 60)
    at = lambda deg, rad: (cx + rad * math.sin(math.radians(deg)), cy - rad * math.cos(math.radians(deg)))
    x, y = at(az, r + 34)
    parts.append(line(cx, cy, x, y, 2.4, RED, ""))
    parts.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="7" fill="{RED}"/>')
    (x0, y0), (x1, y1) = at(180, 74), at(az, 74)
    parts.append(f'<path d="M{x0:.1f} {y0:.1f}A74 74 0 0 0 {x1:.1f} {y1:.1f}" fill="none" stroke="{RED}" stroke-width="2"/>')
    (x0, y0), (x1, y1) = at(0, 50), at(az, 50)
    parts.append(f'<path d="M{x0:.1f} {y0:.1f}A50 50 0 0 1 {x1:.1f} {y1:.1f}" fill="none" stroke="{INK}" stroke-width="1.7" marker-end="url(#m-arr)"/>')
    parts.append(text(836, 330, "{{fig4.az}} " + dm(57 + 42.4 / 60), "m-r", "end"))
    parts.append(line(700, 310, cx + 42, cy + 66, 1, RED))
    parts.append(text(640, 100, "{{fig4.true}} " + dm(122 + 17.6 / 60), "m-b", "start"))
    parts.append(line(634, 94, cx + 47, cy - 24, 1, INK))
    parts.append(text(228, 40, "{{fig4.upper}}", "m-s", "end"))
    parts.append(line(234, 35, cx - 14, cy - r - 15, 1, SOFT))
    parts.append(text(228, 372, "{{fig4.lower}}", "m-s", "end"))
    parts.append(line(234, 367, cx - 14, cy + r + 18, 1, SOFT))
    svg("fig4_azimuth.svg", 844, 390, parts)


def fig5_example():
    delta, t, b = 8 + 11.1 / 60, 22 + 59.6 / 60, 35.0
    rad, deg = math.radians, math.degrees
    x = deg(math.atan(math.tan(rad(delta)) / math.cos(rad(t))))
    y = b + x
    az = deg(math.atan(math.tan(rad(t)) * math.cos(rad(x)) / math.cos(rad(y))))
    h = deg(math.atan(math.tan(rad(y)) * math.cos(rad(az))))
    steps = ((("0", 0.0), ("δ", delta), ("t", t), ("x", x)),
             (("x", x), ("t", t), ("y", y), ("Az", az)),
             (("Az", az), ("y", y), ("0", 0.0), ("h", h)))
    parts = [text(216, 20, "{{fig5.i}}", "m-b"), text(628, 20, "{{fig5.ii}}", "m-b")]
    top = 34
    for i, step in enumerate(steps):
        parts.append(text(422, top + 18, f"{{{{fig5.g{i + 1}}}}}", "m-b"))
        for row in (0, 1):
            y0 = top + 50 + row * 152
            for col in (0, 1):
                name, value = step[row * 2 + col]
                cx = 216 if col == 0 else 628
                read = row == 1 and col == 1
                parts.append(text(cx, y0, f"{name} = {dm(value)}" if value else "0°", "m-r" if read else "m-l"))
                parts += strip("cos" if col == 0 else "cot", value, cx, y0 + 80, 396, 11)
            parts.append(line(415, y0 + 66, 429, y0 + 66, 1.6, INK, 'marker-end="url(#m-arr)"'))
        top += 352
    svg("fig5_example.svg", 844, top - 8, parts)


def fig6_clamp():
    p = [f'<rect x="250" y="30" width="230" height="58" rx="6" fill="none" stroke="{INK}" stroke-width="2.4"/>']
    p += [line(x, 30, x, 88, 1.2) for x in (290, 330, 400, 440)]
    p.append(f'<rect x="322" y="88" width="86" height="26" fill="none" stroke="{INK}" stroke-width="2.2"/>')
    p.append(f'<rect x="222" y="114" width="286" height="32" fill="none" stroke="{INK}" stroke-width="2.4"/>')
    p += [line(248, 146, 248, 226, 2.2), line(482, 146, 482, 226, 2.2)]
    p.append(f'<circle cx="462" cy="59" r="9" fill="{INK}"/><circle cx="420" cy="101" r="6" fill="none" stroke="{INK}" stroke-width="2.2"/>')
    p += [line(472, 59, 586, 59, 1.3, RED), line(427, 101, 586, 101, 1.3, RED)]
    p += [text(594, 65, "{{fig6.a}}", "m-l", "start"), text(594, 107, "{{fig6.b}}", "m-l", "start")]
    svg("fig6_clamp.svg", 844, 232, p)


if __name__ == "__main__":
    fig1_parts()
    fig2_reading()
    fig3_zigzag()
    fig4_azimuth()
    fig5_example()
    fig6_clamp()
