#!/usr/bin/env python3
"""
Generate a high-resolution, 1:1 conformal Mercator Kriegsmarine chart
(Books/elektra-sonne/assets/fig2_pairs.svg) from Natural Earth 1:10m land polygons,
faithful to C.A.P. 59 Appendix VI ("best pairs of Elektra-Sonne stations").
"""
import json
import math
from pathlib import Path
from shapely.geometry import box, shape
from shapely.ops import unary_union

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_SVG = REPO_ROOT / "Books" / "elektra-sonne" / "assets" / "fig2_pairs.svg"
NE_GEOJSON_CANDIDATES = [
    Path(r"C:\Users\Sergey Pimenov\.t3\userdata\providers\antigravity\ac0a3dfd6dddb20962cecff6ee5fe65e19d3923be20e52c5ab52ff877f7e4c32\antigravity-acp\brain\409018bd-c04b-4753-bbfd-facb915a8a41\scratch\ne_10m_land.geojson"),
    REPO_ROOT / "Books" / "elektra-sonne" / "assets" / "ne_10m_land.geojson",
]

# True conformal Mercator bounds matching C.A.P. 59 Appendix VI
LON_MIN = -31.5  # 31.5 deg W (includes Azores & SW Iceland)
LON_MAX = 15.4   # 15.4 deg E (includes Stavanger, Denmark, North Sea, Alps)
LAT_MIN = 34.8   # 34.8 deg N (includes Gibraltar & NW Morocco)
LAT_MAX = 63.8   # 63.8 deg N (includes S Iceland, Faroes, Bergen/Trondheim)

# Full-width SVG canvas matching page content width (844 px) on p19.jpg
SVG_W = 844
SVG_H = 804

# Map interior frame (1:1 conformal Mercator aspect ratio filling full page width)
def merc_y(lat_deg: float) -> float:
    rad = math.radians(lat_deg)
    return math.log(math.tan(math.pi / 4.0 + rad / 2.0))


MERC_Y_MIN = merc_y(LAT_MIN)
MERC_Y_MAX = merc_y(LAT_MAX)
LON_SPAN_RAD = math.radians(LON_MAX - LON_MIN)
MERC_SPAN = MERC_Y_MAX - MERC_Y_MIN

# Full-width frame (740 px wide -> exact 1:1 conformal height ~731 px)
FRAME_W = 740.0
FRAME_H = FRAME_W * (MERC_SPAN / LON_SPAN_RAD)
FRAME_X = (SVG_W - FRAME_W) * 0.5
FRAME_Y = 46.0


def project(lon: float, lat: float):
    u = (lon - LON_MIN) / (LON_MAX - LON_MIN)
    v = (MERC_Y_MAX - merc_y(lat)) / MERC_SPAN
    return (FRAME_X + u * FRAME_W, FRAME_Y + v * FRAME_H)


def geom_to_svg_paths(geom, simplify_deg=0.035):
    """Convert clipped Shapely Polygon/MultiPolygon into compact high-detail SVG path 'd' strings."""
    paths = []

    def emit_poly(poly):
        simp = poly.simplify(simplify_deg, preserve_topology=True)
        if simp.is_empty:
            return
        geoms = [simp] if simp.geom_type == "Polygon" else list(simp.geoms)
        for p in geoms:
            if p.area < 0.008:  # Drop sub-pixel specks, keep Azores/Faroes/Shetland/Orkney/Hebrides
                continue
            parts = []
            for ring in [p.exterior] + list(p.interiors):
                coords = list(ring.coords)
                if len(coords) < 4:
                    continue
                pts = [project(lon, lat) for lon, lat in coords[:-1]]
                seg = [f"M{pts[0][0]:.1f},{pts[0][1]:.1f}"]
                for x, y in pts[1:]:
                    seg.append(f"L{x:.1f},{y:.1f}")
                seg.append("Z")
                parts.append("".join(seg))
            if parts:
                paths.append(" ".join(parts))

    if geom.geom_type == "Polygon":
        emit_poly(geom)
    elif geom.geom_type in ("MultiPolygon", "GeometryCollection"):
        for g in geom.geoms:
            if g.geom_type == "Polygon":
                emit_poly(g)
            elif g.geom_type == "MultiPolygon":
                for sub in g.geoms:
                    emit_poly(sub)
    return paths


def ray_hit_border(p0, p1, x0, y0, x1, y1):
    """Extend ray p0 -> p1 until it intersects chart border rectangle [x0..x1, y0..y1]."""
    dx = p1[0] - p0[0]
    dy = p1[1] - p0[1]
    t_best = float("inf")
    if abs(dx) > 1e-9:
        for xb in (x0, x1):
            t = (xb - p0[0]) / dx
            if t > 0:
                y = p0[1] + t * dy
                if y0 - 1e-3 <= y <= y1 + 1e-3:
                    t_best = min(t_best, t)
    if abs(dy) > 1e-9:
        for yb in (y0, y1):
            t = (yb - p0[1]) / dy
            if t > 0:
                x = p0[0] + t * dx
                if x0 - 1e-3 <= x <= x1 + 1e-3:
                    t_best = min(t_best, t)
    return (p0[0] + t_best * dx, p0[1] + t_best * dy)


def fmt_pts(pts):
    return " ".join(f"{x:.1f},{y:.1f}" for x, y in pts)


def main():
    ne_path = next((p for p in NE_GEOJSON_CANDIDATES if p.exists()), None)
    if ne_path is None:
        raise FileNotFoundError("ne_10m_land.geojson not found")

    raw = json.loads(ne_path.read_text(encoding="utf-8"))
    clip_box = box(LON_MIN - 0.5, LAT_MIN - 0.5, LON_MAX + 0.5, LAT_MAX + 0.5)

    land_geoms = []
    for feat in raw["features"]:
        g = shape(feat["geometry"])
        if not g.intersects(clip_box):
            continue
        clipped = g.intersection(clip_box)
        if not clipped.is_empty:
            land_geoms.append(clipped)

    merged_land = unary_union(land_geoms)
    land_paths = geom_to_svg_paths(merged_land, simplify_deg=0.022)
    print(f"[build-fig2] Extracted {len(land_paths)} high-res land polygons (frame {FRAME_W:.1f}x{FRAME_H:.1f})")

    # Exact Sonne station coordinates (matching book.json 1:1)
    stations = [
        ("STAVANGER (LEC · 319)", 5.6303, 58.6253, -10, 16, "end"),
        ("BUSHMILLS (MWN · 266)", -6.4672, 55.2056, 11, -9, "start"),
        ("PLONÉIS (FRQ · 257)", -4.2150, 48.0183, 11, 17, "start"),
        ("LUGO (LG · 285)", -7.4822, 43.2481, 11, 16, "start"),
        ("SEVILLE (SL · 315)*", -6.0300, 37.5217, 11, -10, "start"),
    ]
    st_px = {name.split()[0]: project(lon, lat) for name, lon, lat, *_ in stations}
    p_bush = st_px["BUSHMILLS"]
    p_plon = st_px["PLONÉIS"]
    p_lugo = st_px["LUGO"]
    p_sev = st_px["SEVILLE"]

    x0, y0 = FRAME_X, FRAME_Y
    x1, y1 = FRAME_X + FRAME_W, FRAME_Y + FRAME_H

    # C.A.P. 59 Appendix VI exact geometric zone boundary lines:
    # Line 1: NW Atlantic through Bushmills (55.21N, 6.47W) -> SE to Ploneis (48.02N, 4.22W)
    p_nw_top = project(-29.0, 62.9)
    l1_start = ray_hit_border(p_bush, p_nw_top, x0, y0, x1, y1)
    # Line 2: W Atlantic (~45.4N) -> Ploneis -> ENE through Northern France/Low Countries
    l2_west = project(LON_MIN, 45.2)
    l2_east = ray_hit_border(l2_west, p_plon, x0, y0, x1, y1)
    # Extend Line 2 steeper ENE east of Ploneis (matching C.A.P. 59 slope across Channel/Belgium)
    l2_east_ref = project(LON_MAX, 55.6)
    l2_east = ray_hit_border(p_plon, l2_east_ref, x0, y0, x1, y1)
    # Line 3: W Atlantic (~37.2N) -> Lugo -> ENE across Biscay/France
    l3_west = project(LON_MIN, 37.2)
    l3_east_ref = project(LON_MAX, 50.8)
    l3_east = ray_hit_border(p_lugo, l3_east_ref, x0, y0, x1, y1)
    # Line 4: Seville SSW cutoff & Seville ESE baseline cutoff (per C.A.P. 59)
    l4_ssw_ref = project(-11.2, 31.0)
    l4_ssw = ray_hit_border(p_sev, l4_ssw_ref, x0, y0, x1, y1)
    l4_ese_ref = project(LON_MAX, 35.8)
    l4_ese = ray_hit_border(p_sev, l4_ese_ref, x0, y0, x1, y1)

    # Four non-overlapping zone polygons clipped to [x0..x1, y0..y1]
    z1_poly = [l1_start, (x1, y0), l2_east, p_plon, p_bush]
    if l1_start[1] > y0 + 0.5:
        z1_poly = [l1_start, (x0, y0), (x1, y0), l2_east, p_plon, p_bush]

    z2_poly = [l1_start, p_bush, p_plon, l2_west]
    if l1_start[0] > x0 + 0.5:
        z2_poly = [(x0, y0), l1_start, p_bush, p_plon, l2_west]

    z3_poly = [l2_west, p_plon, l2_east, l3_east, p_lugo, l3_west]
    if l2_east[1] < y0 + 0.5:
        z3_poly = [l2_west, p_plon, l2_east, (x1, y0), l3_east, p_lugo, l3_west]

    z4_poly = [l3_west, p_lugo, l3_east, l4_ese, p_sev, l4_ssw, (x0, y1)]

    # Build graticule lines & Admiralty alternating border ticks
    grat_lines = []
    grat_labels = []
    border_ticks = []

    lat_ticks = [35, 40, 45, 50, 55, 60]
    lon_ticks = [-30, -25, -20, -15, -10, -5, 0, 5, 10]

    for lat in lat_ticks:
        _, py = project(LON_MIN, lat)
        if y0 < py < y1:
            grat_lines.append(f'  <line class="grid" x1="{x0:.1f}" y1="{py:.1f}" x2="{x1:.1f}" y2="{py:.1f}"/>')
            grat_labels.append(f'  <text class="coord" x="{x0 - 11:.1f}" y="{py + 4:.1f}" text-anchor="end">{lat}°N</text>')
            grat_labels.append(f'  <text class="coord" x="{x1 + 11:.1f}" y="{py + 4:.1f}" text-anchor="start">{lat}°N</text>')

    for lon in lon_ticks:
        px, _ = project(lon, LAT_MIN)
        if x0 < px < x1:
            grat_lines.append(f'  <line class="grid" x1="{px:.1f}" y1="{y0:.1f}" x2="{px:.1f}" y2="{y1:.1f}"/>')
            if lon < 0:
                lbl = f"{abs(lon)}°W"
            elif lon > 0:
                lbl = f"{lon}°E"
            else:
                lbl = "0°"
            if lon % 10 == 0 or lon in (-20, -10, 0, 10):
                grat_labels.append(f'  <text class="coord" x="{px:.1f}" y="{y1 + 21:.1f}" text-anchor="middle">{lbl}</text>')

    # Alternating Admiralty degree bars along outer 5px frame rim
    rim = 5.0
    lat_stops = [LAT_MIN] + [l for l in range(35, 65, 5) if LAT_MIN < l < LAT_MAX] + [LAT_MAX]
    for i in range(len(lat_stops) - 1):
        _, ya = project(LON_MIN, lat_stops[i + 1])
        _, yb = project(LON_MIN, lat_stops[i])
        fill = "#241d15" if i % 2 == 0 else "#efe6d0"
        border_ticks.append(f'  <rect x="{x0 - rim:.1f}" y="{ya:.1f}" width="{rim:.1f}" height="{yb - ya:.1f}" fill="{fill}" stroke="#241d15" stroke-width="0.8"/>')
        border_ticks.append(f'  <rect x="{x1:.1f}" y="{ya:.1f}" width="{rim:.1f}" height="{yb - ya:.1f}" fill="{fill}" stroke="#241d15" stroke-width="0.8"/>')

    lon_stops = [LON_MIN] + [l for l in range(-30, 16, 5) if LON_MIN < l < LON_MAX] + [LON_MAX]
    for i in range(len(lon_stops) - 1):
        xa, _ = project(lon_stops[i], LAT_MIN)
        xb, _ = project(lon_stops[i + 1], LAT_MIN)
        fill = "#241d15" if i % 2 == 0 else "#efe6d0"
        border_ticks.append(f'  <rect x="{xa:.1f}" y="{y0 - rim:.1f}" width="{xb - xa:.1f}" height="{rim:.1f}" fill="{fill}" stroke="#241d15" stroke-width="0.8"/>')
        border_ticks.append(f'  <rect x="{xa:.1f}" y="{y1:.1f}" width="{xb - xa:.1f}" height="{rim:.1f}" fill="{fill}" stroke="#241d15" stroke-width="0.8"/>')

    # Nautical mile scale bar at 50 deg N above top chart border (true Mercator scale at 50N)
    # 1 deg lon at 50N = 60 * cos(50 deg) = 38.567 nm -> 100 nm = 2.5929 deg lon
    px_per_deg_lon = FRAME_W / (LON_MAX - LON_MIN)
    px_100nm = (100.0 / (60.0 * math.cos(math.radians(50.0)))) * px_per_deg_lon
    sb_w = px_100nm * 5.0  # -100..0..400 nm (500 nm total, matching C.A.P. 59)
    sb_x0 = (x0 + x1 - sb_w) * 0.5 - 12.0
    sb_y = 22.0
    sb_svg = [
        f'  <g class="scale-bar">',
        f'    <rect x="{sb_x0:.1f}" y="{sb_y:.1f}" width="{sb_w:.1f}" height="6" fill="#efe6d0" stroke="#241d15" stroke-width="1"/>',
    ]
    for i in range(5):
        sx = sb_x0 + i * px_100nm
        if i == 0:
            # Fine 25 nm subdivisions for the left 100 nm block
            for j in range(4):
                sub_x = sx + j * (px_100nm * 0.25)
                if j % 2 == 0:
                    sb_svg.append(f'    <rect x="{sub_x:.1f}" y="{sb_y:.1f}" width="{px_100nm * 0.25:.1f}" height="6" fill="#241d15"/>')
        elif i % 2 == 1:
            sb_svg.append(f'    <rect x="{sx:.1f}" y="{sb_y:.1f}" width="{px_100nm:.1f}" height="6" fill="#241d15"/>')
        sb_svg.append(f'    <line x1="{sx:.1f}" y1="{sb_y - 3:.1f}" x2="{sx:.1f}" y2="{sb_y + 6:.1f}" stroke="#241d15" stroke-width="1"/>')
    sb_svg.append(f'    <line x1="{sb_x0 + sb_w:.1f}" y1="{sb_y - 3:.1f}" x2="{sb_x0 + sb_w:.1f}" y2="{sb_y + 6:.1f}" stroke="#241d15" stroke-width="1"/>')
    for idx, lbl in enumerate(["100", "0", "100", "200", "300", "400"]):
        lx = sb_x0 + idx * px_100nm
        sb_svg.append(f'    <text class="scale-lbl" x="{lx:.1f}" y="{sb_y - 6:.1f}" text-anchor="middle">{lbl}</text>')
    sb_svg.append(f'    <text class="scale-lbl" x="{sb_x0 + sb_w + 8:.1f}" y="{sb_y + 5:.1f}" text-anchor="start">NM (50°N)</text>')
    sb_svg.append("  </g>")

    # Zone label coordinates (projected from clean open sea/region points, zero overlap)
    zl1 = project(-7.8, 60.8)
    zl2 = project(-20.2, 51.8)
    zl3 = project(-17.8, 43.8)
    zl4 = project(-18.2, 37.7)

    # Build land path elements (soft water-line coastal halo + vintage land tint + crisp dark engraved coastline)
    coast_halos = [f'    <path class="coast-halo" d="{d}"/>' for d in land_paths]
    land_fills = [f'    <path class="land-fill" d="{d}"/>' for d in land_paths]
    coast_strokes = [f'    <path class="coast-ink" d="{d}"/>' for d in land_paths]

    station_svg = []
    for label, lon, lat, dx, dy, anchor in stations:
        sx, sy = project(lon, lat)
        station_svg.append(
            f'  <circle cx="{sx:.1f}" cy="{sy:.1f}" r="5.2" fill="#7d1f16" stroke="#1c1813" stroke-width="1.4"/>\n'
            f'  <text class="st-name" x="{sx + dx:.1f}" y="{sy + dy:.1f}" text-anchor="{anchor}">{label}</text>'
        )

    svg = f"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {SVG_W} {SVG_H}" width="{SVG_W}" height="{SVG_H}">
  <style>
    .frame-out {{ stroke: #1f1b16; stroke-width: 1.9; fill: none; }}
    .frame-in {{ stroke: #1f1b16; stroke-width: 1.0; fill: none; }}
    .sea-bg {{ fill: #f1e9d4; }}
    .grid {{ stroke: #7d7260; stroke-width: 0.75; stroke-dasharray: 3,4; fill: none; opacity: 0.65; }}
    .coast-halo {{ fill: none; stroke: #8f826a; stroke-width: 2.8; stroke-linejoin: round; opacity: 0.30; }}
    .land-fill {{ fill: #d8ccb3; stroke: none; }}
    .coast-ink {{ fill: none; stroke: #241d15; stroke-width: 1.15; stroke-linejoin: round; stroke-linecap: round; }}
    .zone-border {{ stroke: #1d1812; stroke-width: 1.9; fill: none; stroke-linecap: round; }}
    .zone-title {{
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
      font-size: 17px; font-weight: bold; fill: #17130e; letter-spacing: 0.7px;
      paint-order: stroke; stroke: #efe6d0; stroke-width: 5px; stroke-linejoin: round;
    }}
    .st-name {{
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
      font-size: 13.5px; font-weight: bold; fill: #731c14;
      paint-order: stroke; stroke: #efe6d0; stroke-width: 4px; stroke-linejoin: round;
    }}
    .coord {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 12.5px; fill: #2f271e; }}
    .scale-lbl {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 12px; fill: #241d15; }}
  </style>
  <defs>
    <clipPath id="chart-clip">
      <rect x="{x0:.1f}" y="{y0:.1f}" width="{FRAME_W:.1f}" height="{FRAME_H:.1f}"/>
    </clipPath>
    <!-- C.A.P. 59 Appendix VI authentic hatch patterns -->
    <pattern id="h1" width="15" height="15" patternUnits="userSpaceOnUse" patternTransform="rotate(42)">
      <line x1="0" y1="0" x2="0" y2="15" stroke="#4a4033" stroke-width="0.95" opacity="0.48"/>
    </pattern>
    <pattern id="h2" width="20" height="13" patternUnits="userSpaceOnUse">
      <line x1="0" y1="6.5" x2="12" y2="6.5" stroke="#4a4033" stroke-width="0.95" opacity="0.48"/>
    </pattern>
    <pattern id="h3" width="15" height="15" patternUnits="userSpaceOnUse" patternTransform="rotate(-42)">
      <line x1="0" y1="0" x2="0" y2="15" stroke="#4a4033" stroke-width="0.95" opacity="0.48"/>
    </pattern>
    <pattern id="h4" width="13" height="20" patternUnits="userSpaceOnUse">
      <line x1="6.5" y1="0" x2="6.5" y2="12" stroke="#4a4033" stroke-width="0.95" opacity="0.48"/>
    </pattern>
  </defs>

  <!-- Nautical mile scale bar (50 deg N) -->
{chr(10).join(sb_svg)}

  <!-- Map interior (clipped strictly to Mercator neatline) -->
  <g clip-path="url(#chart-clip)">
    <rect class="sea-bg" x="{x0:.1f}" y="{y0:.1f}" width="{FRAME_W:.1f}" height="{FRAME_H:.1f}"/>

    <!-- Soft coastal water-line halo + antique parchment land fills -->
{chr(10).join(coast_halos)}
{chr(10).join(land_fills)}

    <!-- C.A.P. 59 pair zones hatching -->
    <polygon points="{fmt_pts(z1_poly)}" fill="url(#h1)"/>
    <polygon points="{fmt_pts(z2_poly)}" fill="url(#h2)"/>
    <polygon points="{fmt_pts(z3_poly)}" fill="url(#h3)"/>
    <polygon points="{fmt_pts(z4_poly)}" fill="url(#h4)"/>

    <!-- Lat / Lon graticule -->
{chr(10).join(grat_lines)}

    <!-- Crisp engraved Natural Earth 1:10m coastlines on top -->
{chr(10).join(coast_strokes)}

    <!-- Zone boundary lines -->
    <line class="zone-border" x1="{l1_start[0]:.1f}" y1="{l1_start[1]:.1f}" x2="{p_plon[0]:.1f}" y2="{p_plon[1]:.1f}"/>
    <line class="zone-border" x1="{l2_west[0]:.1f}" y1="{l2_west[1]:.1f}" x2="{p_plon[0]:.1f}" y2="{p_plon[1]:.1f}"/>
    <line class="zone-border" x1="{p_plon[0]:.1f}" y1="{p_plon[1]:.1f}" x2="{l2_east[0]:.1f}" y2="{l2_east[1]:.1f}"/>
    <line class="zone-border" x1="{l3_west[0]:.1f}" y1="{l3_west[1]:.1f}" x2="{p_lugo[0]:.1f}" y2="{p_lugo[1]:.1f}"/>
    <line class="zone-border" x1="{p_lugo[0]:.1f}" y1="{p_lugo[1]:.1f}" x2="{l3_east[0]:.1f}" y2="{l3_east[1]:.1f}"/>
    <line class="zone-border" x1="{p_sev[0]:.1f}" y1="{p_sev[1]:.1f}" x2="{l4_ssw[0]:.1f}" y2="{l4_ssw[1]:.1f}"/>
    <line class="zone-border" x1="{p_sev[0]:.1f}" y1="{p_sev[1]:.1f}" x2="{l4_ese[0]:.1f}" y2="{l4_ese[1]:.1f}"/>

    <!-- Sonne station markers & labels -->
{chr(10).join(station_svg)}

    <!-- Zone pair titles -->
    <text class="zone-title" x="{zl1[0]:.1f}" y="{zl1[1]:.1f}" text-anchor="middle">{{{{fig2.pair1}}}}</text>
    <text class="zone-title" x="{zl2[0]:.1f}" y="{zl2[1]:.1f}" text-anchor="middle">{{{{fig2.pair2}}}}</text>
    <text class="zone-title" x="{zl3[0]:.1f}" y="{zl3[1]:.1f}" text-anchor="middle">{{{{fig2.pair3}}}}</text>
    <text class="zone-title" x="{zl4[0]:.1f}" y="{zl4[1]:.1f}" text-anchor="middle">{{{{fig2.pair4}}}}</text>
  </g>

  <!-- Admiralty double border with 5-degree alternating scale bars -->
{chr(10).join(border_ticks)}
  <rect class="frame-in" x="{x0:.1f}" y="{y0:.1f}" width="{FRAME_W:.1f}" height="{FRAME_H:.1f}"/>
  <rect class="frame-out" x="{x0 - rim:.1f}" y="{y0 - rim:.1f}" width="{FRAME_W + 2 * rim:.1f}" height="{FRAME_H + 2 * rim:.1f}"/>

  <!-- Graticule margin labels -->
{chr(10).join(grat_labels)}
</svg>
"""
    OUT_SVG.write_text(svg, encoding="utf-8")
    print(f"[build-fig2] Wrote {OUT_SVG} ({OUT_SVG.stat().st_size // 1024} KB)")


if __name__ == "__main__":
    main()
