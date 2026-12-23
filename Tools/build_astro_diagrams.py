#!/usr/bin/env python3
"""
Generate 4 museum-grade 1942 Kriegsmarine engraved SVG diagrams for Books/astronav-ftafel:
  1. fig1_sextant_ocular.svg  — Split-field C. Plath ocular (sea horizon + Sun lower limb contact + Sternspreizglas inset)
  2. fig2_intercept_fix.svg   — Marcq St. Hilaire Intercept, Running Fix advection & 3-LOP Cocked Hat
  3. fig3_sky_north.svg       — Northern Circumpolar Navigational Star Chart (J1942.0, real StarCatalog + ConstellationLines)
  4. fig4_sky_equatorial.svg  — North Atlantic Navigational Sky Chart (J1942.0, real StarCatalog + ConstellationLines)
All text uses KriegsmarineFraktur1939 with localized {{key}} placeholders.
"""
import math
import re
from pathlib import Path

from astro_epoch import precess

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = REPO_ROOT / "Books" / "astronav-ftafel" / "assets"
STAR_CAT_CS = REPO_ROOT / "Source" / "Data" / "StarCatalog.cs"
NAV_NAMES_CS = REPO_ROOT / "Source" / "Data" / "NavStarNames.cs"
CONST_LINES_CS = REPO_ROOT / "Source" / "Data" / "ConstellationLines.cs"


def parse_star_catalog():
    """Parse stars (catalog 1926.0 precessed to J1942.0), 57 nav names and 219 constellation polylines."""
    nav_names = {}
    for m in re.finditer(r'\{\s*(\d+)\s*,\s*"([^"]+)"\s*\}', NAV_NAMES_CS.read_text(encoding="utf-8")):
        nav_names[int(m.group(1))] = m.group(2)

    stars = []
    pat = re.compile(
        r"Hip\s*=\s*(\d+)\s*,\s*RaDeg\s*=\s*([-\d.]+)f\s*,\s*DecDeg\s*=\s*([-\d.]+)f\s*,\s*Vmag\s*=\s*([-\d.]+)f.*?IsNav\s*=\s*(true|false)"
    )
    for m in pat.finditer(STAR_CAT_CS.read_text(encoding="utf-8")):
        hip = int(m.group(1))
        ra, dec = precess(float(m.group(2)), float(m.group(3)))
        stars.append({
            "hip": hip,
            "ra": ra,
            "dec": dec,
            "vmag": float(m.group(4)),
            "is_nav": m.group(5) == "true",
            "name": nav_names.get(hip, ""),
        })

    polylines = []
    for m in re.finditer(r"new int\[\]\s*\{\s*([^}]+)\}", CONST_LINES_CS.read_text(encoding="utf-8")):
        idxs = [int(x.strip()) for x in m.group(1).split(",") if x.strip()]
        if len(idxs) >= 2:
            polylines.append(idxs)

    return stars, polylines


def build_fig1_sextant_ocular():
    """Split-field C. Plath sextant ocular + lower limb tangent + Sternspreizglas inset."""
    svg = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 860 540" width="860" height="540">
  <style>
    .ink { stroke: #1c1813; fill: none; }
    .ink-thin { stroke: #3a3126; stroke-width: 1.1; fill: none; }
    .ink-med { stroke: #1c1813; stroke-width: 1.8; fill: none; }
    .ink-bold { stroke: #1c1813; stroke-width: 2.8; fill: none; }
    .red-line { stroke: #7d1f16; stroke-width: 1.8; fill: none; }
    .lbl { font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 14px; font-weight: bold; fill: #1c1813; }
    .lbl-sm { font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 12.5px; fill: #2f271e; }
    .lbl-red { font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 13.5px; font-weight: bold; fill: #7d1f16; }
  </style>
  <defs>
    <clipPath id="oc-left"><path d="M 95,260 A 180,180 0 0,1 275,80 L 275,440 A 180,180 0 0,1 95,260 Z"/></clipPath>
    <clipPath id="oc-right"><path d="M 275,80 A 180,180 0 0,1 275,440 Z"/></clipPath>
    <clipPath id="inset-clip"><circle cx="675" cy="390" r="96"/></clipPath>
    <pattern id="sea-hatch" width="14" height="7" patternUnits="userSpaceOnUse">
      <line x1="0" y1="3.5" x2="10" y2="3.5" stroke="#5a5042" stroke-width="0.9" opacity="0.55"/>
    </pattern>
    <marker id="arr" viewBox="0 0 10 10" refX="7" refY="5" markerWidth="6.5" markerHeight="6.5" orient="auto-start-reverse">
      <path d="M 0 1 L 10 5 L 0 9 z" fill="#7d1f16"/>
    </marker>
    <marker id="arr-k" viewBox="0 0 10 10" refX="7" refY="5" markerWidth="6.5" markerHeight="6.5" orient="auto-start-reverse">
      <path d="M 0 1 L 10 5 L 0 9 z" fill="#1c1813"/>
    </marker>
  </defs>

  <!-- Main C. Plath Split-Field Ocular (centered at 270,260 r=185) -->
  <!-- Left Half: Direct Horizon View -->
  <g clip-path="url(#oc-left)">
    <rect x="85" y="75" width="185" height="190" fill="#efe6d0"/>
    <rect x="85" y="265" width="185" height="180" fill="#d4c7ad"/>
    <rect x="85" y="265" width="185" height="180" fill="url(#sea-hatch)"/>
    <!-- Sea Horizon Line -->
    <line x1="85" y1="265" x2="270" y2="265" stroke="#1c1813" stroke-width="2.2"/>
    <!-- Subtle wave ripples -->
    <path d="M 105,288 Q 130,283 155,288 T 205,288 T 255,288" class="ink-thin" opacity="0.5"/>
    <path d="M 118,318 Q 148,313 178,318 T 238,318" class="ink-thin" opacity="0.45"/>
    <path d="M 135,355 Q 170,349 205,355 T 260,355" class="ink-thin" opacity="0.4"/>
  </g>

  <!-- Right Half: Index Mirror View (Shade Filter 1-3 tinted + Sun Lower Limb) -->
  <g clip-path="url(#oc-right)">
    <rect x="270" y="75" width="185" height="370" fill="#ddd2ba"/>
    <!-- Dashed horizon extension reference -->
    <line x1="270" y1="265" x2="455" y2="265" stroke="#7d1f16" stroke-width="1.4" stroke-dasharray="6,4"/>
    <!-- Sun Disc brought down so LOWER LIMB kisses y=265 -->
    <circle cx="348" cy="215" r="50" fill="#e8c878" stroke="#7d1f16" stroke-width="2.4"/>
    <circle cx="348" cy="215" r="44" fill="none" stroke="#9e5a24" stroke-width="0.9" stroke-dasharray="3,3"/>
    <!-- Sun centre crosshair & SD arrow -->
    <line x1="340" y1="215" x2="356" y2="215" class="red-line"/>
    <line x1="348" y1="207" x2="348" y2="223" class="red-line"/>
    <!-- Vertical arrow showing Semi-Diameter SD (~16') -->
    <line x1="408" y1="215" x2="408" y2="263" class="red-line" marker-start="url(#arr)" marker-end="url(#arr)"/>
    <text class="lbl-red" x="415" y="244" text-anchor="start">SD</text>
    <!-- Lower limb tangent contact highlight dot -->
    <circle cx="348" cy="265" r="3.6" fill="#7d1f16"/>
  </g>

  <!-- Split mirror seam & brass eyecup bezel -->
  <line x1="275" y1="80" x2="275" y2="440" stroke="#1c1813" stroke-width="2.4"/>
  <circle cx="275" cy="260" r="180" stroke="#1c1813" stroke-width="5" fill="none"/>
  <circle cx="275" cy="260" r="191" stroke="#2f271e" stroke-width="1.6" fill="none"/>
  <circle cx="275" cy="260" r="187" stroke="#5a5042" stroke-width="0.8" stroke-dasharray="4,4" fill="none"/>

  <!-- Left/Right field headers (cleanly separated) -->
  <text class="lbl" style="font-size:12.5px;" x="150" y="34" text-anchor="middle">{{fig1.left_half}}</text>
  <line x1="168" y1="42" x2="195" y2="96" class="ink-thin" marker-end="url(#arr-k)"/>
  <text class="lbl" style="font-size:12.5px;" x="405" y="34" text-anchor="middle">{{fig1.right_half}}</text>
  <line x1="390" y1="42" x2="362" y2="96" class="ink-thin" marker-end="url(#arr-k)"/>

  <!-- Lower-limb contact callout (routed cleanly into open middle-right lane above inset) -->
  <line x1="354" y1="265" x2="504" y2="255" class="red-line" marker-start="url(#arr)"/>
  <text class="lbl-red" x="514" y="251" text-anchor="start">{{fig1.tangent}}</text>
  <text class="lbl-sm" x="514" y="270" text-anchor="start">{{fig1.tangent_sub}}</text>

  <!-- Horizon label on left (clear of outer bezel) -->
  <line x1="94" y1="265" x2="24" y2="265" class="ink-med" marker-start="url(#arr-k)"/>
  <text class="lbl" style="font-size:12.5px;" x="8" y="252" text-anchor="start">{{fig1.horizon}}</text>

  <!-- Swing/rock arc hint below ocular -->
  <path d="M 195,476 Q 275,504 355,476" class="ink-med" stroke-dasharray="5,4" marker-start="url(#arr-k)" marker-end="url(#arr-k)"/>
  <text class="lbl-sm" x="275" y="518" text-anchor="middle">{{fig1.arc_hint}}</text>

  <!-- Top-Right Optical Reduction Box -->
  <rect x="510" y="56" width="324" height="156" fill="rgba(120,98,64,0.08)" stroke="#3a3126" stroke-width="1.5"/>
  <text class="lbl" x="672" y="82" text-anchor="middle">{{fig1.box_title}}</text>
  <line x1="530" y1="92" x2="814" y2="92" class="ink-thin"/>
  <text class="lbl-sm" x="526" y="116">{{fig1.box_l1}}</text>
  <text class="lbl-sm" x="526" y="142">{{fig1.box_l2}}</text>
  <text class="lbl-sm" x="526" y="168">{{fig1.box_l3}}</text>
  <text class="lbl-red" x="526" y="196">{{fig1.box_l4}}</text>

  <!-- Bottom-Right Inset: Sternspreizglas Streak Lens (Key 4) -->
  <g clip-path="url(#inset-clip)">
    <rect x="578" y="292" width="194" height="100" fill="#2a2d34"/>
    <rect x="578" y="392" width="194" height="96" fill="#181b21"/>
    <!-- Night twilight horizon -->
    <line x1="578" y1="392" x2="772" y2="392" stroke="#c8bc9e" stroke-width="1.8"/>
    <!-- Mirror seam -->
    <line x1="675" y1="292" x2="675" y2="488" stroke="#7a7262" stroke-width="1.2"/>
    <!-- Stretched horizontal star streak kissing horizon on right half -->
    <line x1="684" y1="390" x2="758" y2="390" stroke="#f6e6b4" stroke-width="4.2" stroke-linecap="round"/>
    <line x1="696" y1="390" x2="746" y2="390" stroke="#ffffff" stroke-width="1.8" stroke-linecap="round"/>
    <!-- Faint unstretched background stars on left -->
    <circle cx="618" cy="340" r="2.0" fill="#e8dcc0"/>
    <circle cx="648" cy="324" r="1.5" fill="#d4c7a8"/>
    <circle cx="634" cy="366" r="1.4" fill="#d4c7a8"/>
  </g>
  <circle cx="675" cy="390" r="96" stroke="#1c1813" stroke-width="3.2" fill="none"/>
  <circle cx="675" cy="390" r="102" stroke="#3a3126" stroke-width="1.1" fill="none"/>
  <text class="lbl" x="675" y="510" text-anchor="middle">{{fig1.streak_title}}</text>
  <text class="lbl-sm" x="675" y="530" text-anchor="middle">{{fig1.streak_sub}}</text>
</svg>
"""
    (OUT_DIR / "fig1_sextant_ocular.svg").write_text(svg, encoding="utf-8")


def build_fig2_intercept_fix():
    """Engraved Marcq St. Hilaire Intercept + Running Fix Advection + 3-LOP Cocked Hat."""
    svg = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 860 520" width="860" height="520">
  <style>
    .frame { stroke: #1c1813; stroke-width: 1.8; fill: #f1e9d4; }
    .grid { stroke: #8a7f6d; stroke-width: 0.8; stroke-dasharray: 4,4; fill: none; opacity: 0.65; }
    .az-line { stroke: #3a3126; stroke-width: 1.7; fill: none; stroke-dasharray: 7,4; }
    .lop { stroke: #1c1813; stroke-width: 2.3; fill: none; }
    .lop-adv { stroke: #7d1f16; stroke-width: 2.4; fill: none; }
    .lop-old { stroke: #7d1f16; stroke-width: 1.5; stroke-dasharray: 6,5; fill: none; opacity: 0.72; }
    .course { stroke: #22445c; stroke-width: 2.2; fill: none; }
    .lbl { font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 14px; font-weight: bold; fill: #1c1813; }
    .lbl-sm { font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 12.5px; fill: #2f271e; }
    .lbl-red { font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 13.5px; font-weight: bold; fill: #7d1f16; }
    .lbl-blue { font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 13px; font-weight: bold; fill: #22445c; }
  </style>
  <defs>
    <marker id="arr-k" viewBox="0 0 10 10" refX="7" refY="5" markerWidth="6.5" markerHeight="6.5" orient="auto-start-reverse">
      <path d="M 0 1 L 10 5 L 0 9 z" fill="#1c1813"/>
    </marker>
    <marker id="arr-r" viewBox="0 0 10 10" refX="7" refY="5" markerWidth="6.5" markerHeight="6.5" orient="auto-start-reverse">
      <path d="M 0 1 L 10 5 L 0 9 z" fill="#7d1f16"/>
    </marker>
    <marker id="arr-b" viewBox="0 0 10 10" refX="7" refY="5" markerWidth="6.5" markerHeight="6.5" orient="auto-start-reverse">
      <path d="M 0 1 L 10 5 L 0 9 z" fill="#22445c"/>
    </marker>
  </defs>

  <!-- Left Panel: Marcq St. Hilaire Intercept (x=18..418) -->
  <rect class="frame" x="18" y="34" width="400" height="456"/>
  <text class="lbl" x="218" y="22" text-anchor="middle">{{fig2.left_title}}</text>
  <!-- Grid -->
  <line class="grid" x1="18" y1="148" x2="418" y2="148"/>
  <line class="grid" x1="18" y1="262" x2="418" y2="262"/>
  <line class="grid" x1="18" y1="376" x2="418" y2="376"/>
  <line class="grid" x1="118" y1="34" x2="118" y2="490"/>
  <line class="grid" x1="218" y1="34" x2="218" y2="490"/>
  <line class="grid" x1="318" y1="34" x2="318" y2="490"/>

  <!-- North arrow -->
  <line x1="56" y1="126" x2="56" y2="56" stroke="#1c1813" stroke-width="2" marker-end="url(#arr-k)"/>
  <text class="lbl" x="56" y="49" text-anchor="middle">N</text>

  <!-- Assumed Position AP (190, 265) -->
  <line x1="190" y1="265" x2="190" y2="160" stroke="#3a3126" stroke-width="1.2" stroke-dasharray="3,3"/>
  <!-- Azimuth angle arc (Az = 135 deg SE) -->
  <path d="M 190,218 A 47,47 0 0,1 223,298" fill="none" stroke="#7d1f16" stroke-width="1.6"/>
  <text class="lbl-red" x="234" y="242">Az</text>

  <!-- Azimuth line passing through AP (190,265) towards SE (angle +45 deg from +X) -->
  <line class="az-line" x1="88" y1="163" x2="352" y2="427" marker-end="url(#arr-k)"/>
  <text class="lbl-sm" x="406" y="458" text-anchor="end">{{fig2.to_body}}</text>

  <!-- Positive intercept (+a Toward): foot at (262, 337) -->
  <line x1="190" y1="265" x2="262" y2="337" stroke="#7d1f16" stroke-width="3.2" marker-end="url(#arr-r)"/>
  <text class="lbl-red" x="242" y="294" text-anchor="start">+a (Ho &gt; Hc)</text>
  <!-- LOP perpendicular to Az at (262, 337) -->
  <line class="lop-adv" x1="158" y1="441" x2="366" y2="233"/>
  <!-- Right angle mark at (262, 337) -->
  <path d="M 252,327 L 262,317 L 272,327" fill="none" stroke="#7d1f16" stroke-width="1.4"/>
  <text class="lbl-red" style="font-size:12.5px;" x="408" y="220" text-anchor="end">{{fig2.lop_toward}}</text>

  <!-- Negative intercept (-a Away): foot at (128, 203) -->
  <line class="lop" x1="56" y1="275" x2="200" y2="131" stroke-dasharray="5,4" opacity="0.68"/>
  <text class="lbl-sm" x="112" y="138" text-anchor="middle">-a (Ho &lt; Hc)</text>

  <!-- AP Dot -->
  <circle cx="190" cy="265" r="5.5" fill="#1c1813" stroke="#f1e9d4" stroke-width="1.8"/>
  <text class="lbl" x="168" y="286" text-anchor="end">AP (φg, λg)</text>

  <!-- Right Panel: Running Fix + 3-LOP Cocked Hat (x=442..842) -->
  <rect class="frame" x="442" y="34" width="400" height="456"/>
  <text class="lbl" x="642" y="22" text-anchor="middle">{{fig2.right_title}}</text>
  <line class="grid" x1="442" y1="148" x2="842" y2="148"/>
  <line class="grid" x1="442" y1="262" x2="842" y2="262"/>
  <line class="grid" x1="442" y1="376" x2="842" y2="376"/>
  <line class="grid" x1="542" y1="34" x2="542" y2="490"/>
  <line class="grid" x1="642" y1="34" x2="642" y2="490"/>
  <line class="grid" x1="742" y1="34" x2="742" y2="490"/>

  <!-- Original LOP 1 at t1 (dashed red) -->
  <line class="lop-old" x1="478" y1="358" x2="636" y2="116"/>
  <text class="lbl-red" x="518" y="168" opacity="0.82">LOP 1 (t1)</text>

  <!-- Ship Course & Run Advection Arrow (t1 -> t3) -->
  <line class="course" x1="556" y1="238" x2="674" y2="206" marker-end="url(#arr-b)"/>
  <text class="lbl-blue" x="606" y="198" text-anchor="middle">{{fig2.advect}}</text>

  <!-- Advanced LOP 1' at t3 -->
  <line class="lop-adv" x1="596" y1="326" x2="754" y2="84"/>
  <text class="lbl-red" x="760" y="96" text-anchor="start">LOP 1'</text>

  <!-- LOP 2 at t2/t3 -->
  <line class="lop" x1="474" y1="224" x2="814" y2="316"/>
  <text class="lbl" x="792" y="336" text-anchor="middle">LOP 2</text>

  <!-- LOP 3 at t3 -->
  <line class="lop" x1="566" y1="386" x2="748" y2="178"/>
  <text class="lbl" x="572" y="368" text-anchor="end">LOP 3</text>

  <!-- Shaded Cocked Hat Triangle -->
  <polygon points="635,267 668,276 654,238" fill="rgba(125,31,22,0.22)" stroke="#7d1f16" stroke-width="1.8"/>
  <!-- FIX Centroid -->
  <circle cx="652" cy="260" r="5.5" fill="#7d1f16" stroke="#f1e9d4" stroke-width="1.6"/>
  <circle cx="652" cy="260" r="11" fill="none" stroke="#7d1f16" stroke-width="1.3"/>
  <line x1="664" y1="256" x2="736" y2="218" class="red-line" marker-start="url(#arr-r)"/>
  <text class="lbl-red" x="832" y="210" text-anchor="end">FIX</text>
  <text class="lbl-sm" style="font-size:11.5px;" x="832" y="228" text-anchor="end">{{fig2.cocked_hat}}</text>

  <!-- Geometry quality legend inside bottom of right frame -->
  <rect x="462" y="394" width="360" height="80" fill="rgba(241,233,212,0.92)" stroke="#3a3126" stroke-width="1.2"/>
  <text class="lbl" x="642" y="416" text-anchor="middle">{{fig2.geom_title}}</text>
  <text class="lbl-sm" x="478" y="439">{{fig2.geom_good}}</text>
  <text class="lbl-sm" x="478" y="462">{{fig2.geom_weak}}</text>
</svg>
"""
    (OUT_DIR / "fig2_intercept_fix.svg").write_text(svg, encoding="utf-8")


def build_fig3_sky_north(stars, polylines):
    """Engraved 1942 Northern Circumpolar Star Chart (Dec >= +18 deg, Stereographic Polar Projection)."""
    w, h = 840, 840
    cx, cy = 420.0, 420.0
    outer_r = 356.0
    dec_min = 18.0

    def proj(ra_deg, dec_deg):
        # Stereographic polar projection: Polaris at center, RA=0 at top, RA increases counter-clockwise (looking up at sky!)
        colat = math.radians(90.0 - dec_deg)
        max_colat = math.radians(90.0 - dec_min)
        r = outer_r * math.tan(colat * 0.5) / math.tan(max_colat * 0.5)
        ang = math.radians(ra_deg) - math.pi * 0.5
        # Looking UP at sky: RA increases counter-clockwise
        x = cx - r * math.cos(ang)
        y = cy + r * math.sin(ang)
        return x, y, r

    # Graticule: Dec rings + RA/SHA hour spokes
    grat = []
    for dec in (20, 30, 45, 60, 75):
        _, _, rr = proj(0, dec)
        grat.append(f'    <circle class="grid" cx="{cx:.1f}" cy="{cy:.1f}" r="{rr:.1f}"/>')
        # +45 and +75 stand left of the spoke: on its right a star of Andromeda and the tip of Cepheus cover them
        dx, anch = (-4, "end") if dec in (45, 75) else (4, "start")
        grat.append(f'    <text class="dec-lbl" x="{cx + dx:.1f}" y="{cy - rr + 13:.1f}" text-anchor="{anch}">+{dec}°</text>')

    spokes = []
    for hr in range(0, 24, 2):
        ra = hr * 15.0
        sha = (360 - int(ra)) % 360
        x1, y1, _ = proj(ra, dec_min)
        x0, y0, _ = proj(ra, 80.0)
        spokes.append(f'    <line class="grid" x1="{x0:.1f}" y1="{y0:.1f}" x2="{x1:.1f}" y2="{y1:.1f}"/>')
        # Outer SHA/RA degree label
        colat_lbl = outer_r + 18.0  # middle of the 36 px ring
        ang = math.radians(ra) - math.pi * 0.5
        lx = cx - colat_lbl * math.cos(ang)
        ly = cy + colat_lbl * math.sin(ang) + 4.5
        spokes.append(f'    <text class="rim-lbl" x="{lx:.1f}" y="{ly:.1f}" text-anchor="middle">{sha}°</text>')

    # Constellation stick lines
    clines = []
    for poly in polylines:
        for i in range(len(poly) - 1):
            a, b = poly[i], poly[i + 1]
            if a >= len(stars) or b >= len(stars):
                continue
            sa, sb = stars[a], stars[b]
            if sa["dec"] < dec_min - 2 or sb["dec"] < dec_min - 2:
                continue
            x1, y1, r1 = proj(sa["ra"], sa["dec"])
            x2, y2, r2 = proj(sb["ra"], sb["dec"])
            if r1 <= outer_r + 12 and r2 <= outer_r + 12:
                clines.append(f'    <line class="const-line" x1="{x1:.1f}" y1="{y1:.1f}" x2="{x2:.1f}" y2="{y2:.1f}"/>')

    # Stars (vmag <= 4.3 inside circle)
    star_elems = []
    label_elems = []
    # Hand-tuned label offsets for crowding-free clarity on Northern nav stars: names stay off the stars of the figures
    label_offsets = {
        "Polaris": (9, -8, "start"),
        "Kochab": (-9, 5, "end"),
        "Dubhe": (8, 0, "start"),
        "Alioth": (8, -8, "start"),
        "Alkaid": (9, 5, "start"),
        "Schedar": (9, 4, "start"),
        "Mirfak": (5, 17, "start"),
        "Capella": (9, 5, "start"),
        "Vega": (-9, -6, "end"),
        "Deneb": (-9, 13, "end"),
        "Eltanin": (-9, -6, "end"),
        "Alphecca": (9, 4, "start"),
        "Arcturus": (-9, -6, "end"),
        "Pollux": (-9, 4, "end"),
        "Elnath": (9, -5, "start"),
        "Alpheratz": (8, -5, "start"),
        "Hamal": (9, 4, "start"),
    }

    for st in stars:
        if st["dec"] < dec_min:
            continue
        if st["vmag"] > 4.2 and not st["is_nav"]:
            continue
        x, y, r = proj(st["ra"], st["dec"])
        if r > outer_r - 2:
            continue
        if st["is_nav"]:
            rad = max(3.0, min(6.2, 5.2 - st["vmag"] * 0.85))
            star_elems.append(f'    <circle cx="{x:.1f}" cy="{y:.1f}" r="{rad + 2.4:.1f}" fill="none" stroke="#7d1f16" stroke-width="1.0" opacity="0.75"/>')
            star_elems.append(f'    <circle cx="{x:.1f}" cy="{y:.1f}" r="{rad:.1f}" fill="#1c1813"/>')
            nm = st["name"]
            if nm:
                dx, dy, anch = label_offsets.get(nm, (8, -6, "start"))
                label_elems.append(
                    f'    <text class="star-lbl" x="{x + dx:.1f}" y="{y + dy:.1f}" text-anchor="{anch}">{nm}</text>'
                )
        else:
            rad = max(1.1, min(3.2, 3.2 - st["vmag"] * 0.48))
            star_elems.append(f'    <circle cx="{x:.1f}" cy="{y:.1f}" r="{rad:.1f}" fill="#3a3126" opacity="0.82"/>')

    svg = f"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}">
  <style>
    .bg-disc {{ fill: #f1e9d4; stroke: #1c1813; stroke-width: 2.4; }}
    .rim-out {{ fill: none; stroke: #1c1813; stroke-width: 1.5; }}
    .grid {{ fill: none; stroke: #8a7f6d; stroke-width: 0.75; stroke-dasharray: 3,4; opacity: 0.72; }}
    .const-line {{ fill: none; stroke: #4b5d6c; stroke-width: 1.15; opacity: 0.72; }}
    .star-lbl {{
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
      font-size: 13.5px; font-weight: bold; fill: #731c14;
      paint-order: stroke; stroke: #f1e9d4; stroke-width: 4px; stroke-linejoin: round;
    }}
    .rim-lbl {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 12.5px; fill: #2a2219; }}
    .dec-lbl {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 11px; fill: #5e5343; }}
    .sub-lbl {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 12.5px; fill: #2f271e; }}
  </style>
  <defs>
    <clipPath id="sky-north-clip"><circle cx="{cx:.1f}" cy="{cy:.1f}" r="{outer_r:.1f}"/></clipPath>
  </defs>

  <!-- Engraved double celestial compass rim -->
  <circle class="rim-out" cx="{cx:.1f}" cy="{cy:.1f}" r="{outer_r + 36:.1f}"/>
  <circle class="bg-disc" cx="{cx:.1f}" cy="{cy:.1f}" r="{outer_r:.1f}"/>

  <g clip-path="url(#sky-north-clip)">
{chr(10).join(grat)}
{chr(10).join(spokes)}
{chr(10).join(clines)}
{chr(10).join(star_elems)}
{chr(10).join(label_elems)}
  </g>
  <!-- Rim SHA labels outside clip -->
  <g>
{chr(10).join(s for s in spokes if 'rim-lbl' in s)}
  </g>
  <text class="sub-lbl" x="{cx:.1f}" y="{h - 10}" text-anchor="middle">{{{{fig3.rim_note}}}}</text>
</svg>
"""
    (OUT_DIR / "fig3_sky_north.svg").write_text(svg, encoding="utf-8")


def build_fig4_sky_equatorial(stars, polylines):
    """Engraved 1942 Equatorial & Mid-Latitude Navigational Star Chart (Dec -38..+54 deg, SHA 360..0 deg)."""
    w, h = 860, 560
    x0, y0 = 56.0, 36.0
    fw, fh = 768.0, 476.0
    dec_min, dec_max = -38.0, 54.0

    def proj(ra_deg, dec_deg):
        # Looking South: SHA runs left-to-right 360->0 (i.e. RA 0->360 left-to-right: Wait, looking South, East=left (higher RA), West=right (lower RA)!)
        # Authentic sky chart looking South: SHA increases left-to-right (0..360), i.e., RA decreases left-to-right (360..0)!
        sha = (360.0 - ra_deg) % 360.0
        u = sha / 360.0
        v = (dec_max - dec_deg) / (dec_max - dec_min)
        return x0 + u * fw, y0 + v * fh

    grat = []
    for dec in (-30, -15, 0, 15, 30, 45):
        _, py = proj(0, dec)
        cls = "eq-line" if dec == 0 else "grid"
        grat.append(f'    <line class="{cls}" x1="{x0:.1f}" y1="{py:.1f}" x2="{x0 + fw:.1f}" y2="{py:.1f}"/>')
        sign = "+" if dec > 0 else ""
        grat.append(f'  <text class="coord" x="{x0 - 8:.1f}" y="{py + 4:.1f}" text-anchor="end">{sign}{dec}°</text>')

    for sha in range(0, 361, 30):
        u = sha / 360.0
        px = x0 + u * fw
        grat.append(f'    <line class="grid" x1="{px:.1f}" y1="{y0:.1f}" x2="{px:.1f}" y2="{y0 + fh:.1f}"/>')
        grat.append(f'  <text class="coord" x="{px:.1f}" y="{y0 + fh + 20:.1f}" text-anchor="middle">{sha}°</text>')

    # Ecliptic sine curve (obliquity 23.45 deg)
    ecl_pts = []
    for sha in range(0, 361, 4):
        ra = 360.0 - sha
        dec = math.degrees(math.atan(math.tan(math.radians(23.445)) * math.sin(math.radians(ra))))
        _, py = proj(ra, dec)
        # x from the SHA itself: proj() folds SHA 360 back to the left edge
        ecl_pts.append(f"{x0 + sha / 360.0 * fw:.1f},{py:.1f}")
    ecl_svg = f'    <polyline class="ecliptic" points="{" ".join(ecl_pts)}"/>'

    # Constellation lines
    clines = []
    for poly in polylines:
        for i in range(len(poly) - 1):
            a, b = poly[i], poly[i + 1]
            if a >= len(stars) or b >= len(stars):
                continue
            sa, sb = stars[a], stars[b]
            if not (dec_min - 5 <= sa["dec"] <= dec_max + 5 and dec_min - 5 <= sb["dec"] <= dec_max + 5):
                continue
            x1, y1 = proj(sa["ra"], sa["dec"])
            x2, y2 = proj(sb["ra"], sb["dec"])
            shifts = [(0.0, 0.0)]
            if abs(x2 - x1) > fw * 0.45:
                # Crosses SHA 0/360 (e.g. the Square of Pegasus): drawn at both edges, the frame clips each copy
                shifts = [(fw, 0.0), (0.0, -fw)] if x1 < x2 else [(0.0, fw), (-fw, 0.0)]
            for s1, s2 in shifts:
                clines.append(f'    <line class="const-line" x1="{x1 + s1:.1f}" y1="{y1:.1f}" x2="{x2 + s2:.1f}" y2="{y2:.1f}"/>')

    # Stars
    star_elems = []
    label_elems = []
    # Hand-tuned label offsets: names stay off the stars of the figures
    offsets = {
        "Sirius": (-10, 10, "end"),
        "Rigel": (9, 6, "start"),
        "Betelgeuse": (-10, -9, "end"),
        "Bellatrix": (8, -6, "start"),
        "Alnilam": (10, 5, "start"),
        "Aldebaran": (-8, -6, "end"),
        "Capella": (8, 4, "start"),
        "Elnath": (8, -4, "start"),
        "Procyon": (-8, 17, "middle"),
        "Pollux": (-5, -8, "end"),
        "Regulus": (8, -5, "start"),
        "Denebola": (-8, 5, "end"),
        "Spica": (8, 5, "start"),
        "Arcturus": (8, -4, "start"),
        "Antares": (-9, 5, "end"),
        "Vega": (8, -4, "start"),
        "Altair": (8, -4, "start"),
        "Deneb": (-9, 3, "end"),
        "Fomalhaut": (8, 5, "start"),
        "Markab": (-8, -5, "end"),
        "Enif": (8, 5, "start"),
        "Alpheratz": (-8, 13, "end"),
        "Hamal": (-8, -5, "end"),
        "Diphda": (8, 5, "start"),
        "Menkar": (-8, 5, "end"),
        "Alphard": (8, 5, "start"),
        "Gienah": (0, -10, "end"),
        "Alphecca": (8, -5, "start"),
        "Rasalhague": (8, -5, "start"),
        "Sabik": (8, 12, "start"),
        "Nunki": (-8, 5, "end"),
        "Shaula": (8, 0, "start"),
        "Adhara": (8, -4, "start"),
        "Kaus Australis": (-8, 9, "end"),
        "Menkent": (-8, -3, "end"),
        "Alkaid": (8, 4, "start"),
        "Mirfak": (8, 4, "start"),
        "Eltanin": (8, 10, "start"),
    }

    for st in stars:
        if not (dec_min <= st["dec"] <= dec_max):
            continue
        if st["vmag"] > 4.0 and not st["is_nav"]:
            continue
        x, y = proj(st["ra"], st["dec"])
        if st["is_nav"]:
            rad = max(2.8, min(5.8, 4.8 - st["vmag"] * 0.8))
            star_elems.append(f'    <circle cx="{x:.1f}" cy="{y:.1f}" r="{rad + 2.2:.1f}" fill="none" stroke="#7d1f16" stroke-width="0.95" opacity="0.72"/>')
            star_elems.append(f'    <circle cx="{x:.1f}" cy="{y:.1f}" r="{rad:.1f}" fill="#1c1813"/>')
            nm = st["name"]
            if nm:
                dx, dy, anch = offsets.get(nm, (8, 5, "start"))
                # Keep inside right/left edges
                if x + dx > x0 + fw - 45 and anch == "start":
                    dx, anch = -8, "end"
                elif x + dx < x0 + 45 and anch == "end":
                    dx, anch = 8, "start"
                label_elems.append(
                    f'    <text class="star-lbl" x="{x + dx:.1f}" y="{y + dy:.1f}" text-anchor="{anch}">{nm}</text>'
                )
        else:
            rad = max(1.0, min(2.8, 2.8 - st["vmag"] * 0.45))
            star_elems.append(f'    <circle cx="{x:.1f}" cy="{y:.1f}" r="{rad:.1f}" fill="#3a3126" opacity="0.76"/>')

    svg = f"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}">
  <style>
    .bg {{ fill: #f1e9d4; stroke: #1c1813; stroke-width: 2.0; }}
    .grid {{ fill: none; stroke: #8a7f6d; stroke-width: 0.75; stroke-dasharray: 3,4; opacity: 0.68; }}
    .eq-line {{ fill: none; stroke: #3a3126; stroke-width: 1.3; opacity: 0.85; }}
    .ecliptic {{ fill: none; stroke: #8f3b26; stroke-width: 1.25; stroke-dasharray: 6,4; opacity: 0.72; }}
    .const-line {{ fill: none; stroke: #4b5d6c; stroke-width: 1.05; opacity: 0.68; }}
    .star-lbl {{
      font-family: "KriegsmarineFraktur1939", "Georgia", serif;
      font-size: 11.5px; font-weight: bold; fill: #731c14;
      paint-order: stroke; stroke: #f1e9d4; stroke-width: 3.4px; stroke-linejoin: round;
    }}
    .coord {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 11.5px; fill: #2f271e; }}
    .hdr-lbl {{ font-family: "KriegsmarineFraktur1939", "Georgia", serif; font-size: 12.5px; fill: #2a2219; }}
  </style>
  <defs>
    <clipPath id="eq-clip"><rect x="{x0:.1f}" y="{y0:.1f}" width="{fw:.1f}" height="{fh:.1f}"/></clipPath>
  </defs>
  <text class="hdr-lbl" x="{x0 + fw * 0.5:.1f}" y="22" text-anchor="middle">{{{{fig4.axis_top}}}}</text>
  <rect class="bg" x="{x0:.1f}" y="{y0:.1f}" width="{fw:.1f}" height="{fh:.1f}"/>
  <g clip-path="url(#eq-clip)">
{chr(10).join(g for g in grat if '<line' in g)}
{ecl_svg}
{chr(10).join(clines)}
{chr(10).join(star_elems)}
{chr(10).join(label_elems)}
  </g>
  <rect fill="none" stroke="#1c1813" stroke-width="2.0" x="{x0:.1f}" y="{y0:.1f}" width="{fw:.1f}" height="{fh:.1f}"/>
{chr(10).join(g for g in grat if '<text' in g)}
  <text class="hdr-lbl" x="{x0 + fw * 0.5:.1f}" y="{h - 6}" text-anchor="middle">{{{{fig4.axis_bot}}}}</text>
</svg>
"""
    (OUT_DIR / "fig4_sky_equatorial.svg").write_text(svg, encoding="utf-8")


def main():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    stars, polylines = parse_star_catalog()
    build_fig1_sextant_ocular()
    build_fig2_intercept_fix()
    build_fig3_sky_north(stars, polylines)
    build_fig4_sky_equatorial(stars, polylines)
    print(f"[build-astro-diagrams] Generated 4 SVGs from {len(stars)} stars & {len(polylines)} polylines -> {OUT_DIR}")


if __name__ == "__main__":
    main()
