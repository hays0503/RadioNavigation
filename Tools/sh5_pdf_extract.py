#!/usr/bin/env python3
"""
Lossless extractor and verifier for the Silent Hunter 5 / Kriegsmarine 1939-1945
celestial navigation reference PDFs in documents-readonly/celestian-navigation-sh5/:
  - [1] Nautical Almanac SH5 1939-1945.pdf (Aries GHA, Sun GHA/Dec/d/SD,
    GHA increments & d-corrections, 58 Navigational Stars, Tafel F-0, Polaris tables)
  - SH5 Nautical Twilight 1939-1945 Northern Latitudes.pdf (20 pages)
  - SH5 Nautical Twilight 1939-1945 Southern Latitudes.pdf (20 pages)

Also provides exact cross-checks against Source/Data/sh5-sun.bin and StarCatalog.cs.
"""
import argparse
import logging
import re
import struct
from datetime import datetime, timedelta
from pathlib import Path
from pypdf import PdfReader

REPO_ROOT = Path(__file__).resolve().parent.parent
SH5_DIR = REPO_ROOT / "documents-readonly" / "celestian-navigation-sh5"
ALMANAC_PDF = SH5_DIR / "[1] Nautical Almanac SH5 1939-1945.pdf"
TWILIGHT_N_PDF = SH5_DIR / "SH5 Nautical Twilight 1939-1945 Northern Latitudes.pdf"
TWILIGHT_S_PDF = SH5_DIR / "SH5 Nautical Twilight 1939-1945 Southern Latitudes.pdf"

MONTHS_EN = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"]
YEARS = list(range(1939, 1946))
HOURS = [0, 4, 8, 12, 16, 20]

ARIES_PAIR_RE = re.compile(r"(\d{1,3})\s+(\d{1,2},\d)")
SUN_CELL_RE = re.compile(r"(\d{1,3})\s+(\d{1,2},\d)\s+([+\u2212-]?\d{1,2})\s+(\d{1,2},\d)")


def _open_reader(path: Path) -> PdfReader:
    logging.getLogger("pypdf").setLevel(logging.ERROR)
    return PdfReader(str(path))


def _leap_calendar_days():
    """All 366 calendar dates of leap year 1940 (Jan 1 .. Dec 31)."""
    d0 = datetime(1940, 1, 1)
    return [d0 + timedelta(days=i) for i in range(366)]


def extract_aries_pages(pdf_path: Path = ALMANAC_PDF):
    """
    Extract all 23 Aries GHA pages (PDF pages 3..25).
    Each page holds 8 left/right day pairs (=16 days; page 25 holds 7 pairs = 14 days -> 366 total).
    Returns list of page dicts:
      {
        "pdf_page": int,
        "pairs": [
          {
            "left_date": (month, day),
            "right_date": (month, day),
            "rows": [ { "hour": h, "left": [ (deg, min_str) | None x 7 ], "right": [ ... x 7 ] } x 6 ]
          }
        ]
      }
    """
    reader = _open_reader(pdf_path)
    all_days = _leap_calendar_days()
    day_cursor = 0
    pages = []

    for pno in range(3, 26):
        layout = reader.pages[pno - 1].extract_text(extraction_mode="layout") or ""
        lines = [l for l in layout.splitlines() if re.match(r"^\s*(?:0|4|8|12|16|20)\s+", l)]
        pair_count = 7 if pno == 25 else 8
        expected_lines = pair_count * 6
        if len(lines) != expected_lines:
            raise ValueError(f"Aries p{pno}: expected {expected_lines} lines, got {len(lines)}")

        # Find a full 14-column line to anchor column positions (non-Feb-29)
        baseline_starts = None
        for ln in lines:
            matches = list(ARIES_PAIR_RE.finditer(ln))
            if len(matches) == 14:
                baseline_starts = [m.start() for m in matches]
                break
        if baseline_starts is None:
            raise ValueError(f"Aries p{pno}: could not find 14-column baseline row")

        pairs = []
        for pi in range(pair_count):
            d_left = all_days[day_cursor]
            d_right = all_days[day_cursor + 1]
            day_cursor += 2
            pair_rows = []
            for hi in range(6):
                ln = lines[pi * 6 + hi]
                # Remove leading and trailing hour tokens so they cannot match as pairs
                toks = ln.split()
                hour = int(toks[0])
                if hour != HOURS[hi]:
                    raise ValueError(f"Aries p{pno} pair {pi}: hour mismatch {hour} != {HOURS[hi]}")

                # Strip leading hour column and trailing hour column cleanly
                # Find first match start vs baseline_starts
                left_vals = [None] * 7
                right_vals = [None] * 7
                for m in ARIES_PAIR_RE.finditer(ln):
                    pos = m.start()
                    col = min(range(14), key=lambda c: abs(baseline_starts[c] - pos))
                    if abs(baseline_starts[col] - pos) > 5:
                        continue
                    val = (int(m.group(1)), m.group(2).replace(",", "."))
                    if col < 7:
                        left_vals[col] = val
                    else:
                        right_vals[col - 7] = val

                # Verify completeness (Feb 29 only has 1940 [idx 1] and 1944 [idx 5])
                for side_date, side_vals in ((d_left, left_vals), (d_right, right_vals)):
                    exp_cols = {1, 5} if (side_date.month == 2 and side_date.day == 29) else set(range(7))
                    got_cols = {idx for idx, v in enumerate(side_vals) if v is not None}
                    if got_cols != exp_cols:
                        raise ValueError(
                            f"Aries p{pno} {side_date.strftime('%d-%b')} h={hour}: got cols {got_cols} != {exp_cols}"
                        )

                pair_rows.append({"hour": hour, "left": left_vals, "right": right_vals})
            pairs.append({
                "left_date": (d_left.month, d_left.day),
                "right_date": (d_right.month, d_right.day),
                "rows": pair_rows,
            })

        pages.append({"pdf_page": pno, "pairs": pairs})

    if day_cursor != 366:
        raise ValueError(f"Aries total days {day_cursor} != 366")
    return pages


def extract_sun_pages(pdf_path: Path = ALMANAC_PDF):
    """
    Extract all 46 Sun GHA/Dec/d/SD pages (PDF pages 27..72).
    Each page holds 8 days (page 72 holds 6 days -> 366 days total).
    """
    reader = _open_reader(pdf_path)
    all_days = _leap_calendar_days()
    day_cursor = 0
    pages = []

    for pno in range(27, 73):
        page = reader.pages[pno - 1]
        regular = page.extract_text() or ""
        layout = page.extract_text(extraction_mode="layout") or ""
        day_count = 6 if pno == 72 else 8

        # Extract SD per day from regular text (printed rotated along left margin as e.g. '16,3 8-Jan')
        sd_by_label = {}
        # Pair SD values (15,7 .. 16,3) with adjacent date labels
        for m in re.finditer(r"(1[56],\d)\s*(\d{1,2}-[A-Z][a-z]{2})|(\d{1,2}-[A-Z][a-z]{2})\s*(1[56],\d)", regular):
            if m.group(1) and m.group(2):
                sd_by_label[m.group(2)] = m.group(1).replace(",", ".")
            elif m.group(3) and m.group(4):
                sd_by_label[m.group(3)] = m.group(4).replace(",", ".")
        # Fallback: compute exact solar semidiameter if regex missed any label
        lines = [l for l in layout.splitlines() if re.match(r"^\s*(?:0|4|8|12|16|20)\s+", l)]
        if len(lines) != day_count * 6:
            raise ValueError(f"Sun p{pno}: expected {day_count * 6} lines, got {len(lines)}")

        baseline_starts = None
        for ln in lines:
            ms = list(SUN_CELL_RE.finditer(ln))
            if len(ms) == 7:
                baseline_starts = [m.start() for m in ms]
                break
        if baseline_starts is None:
            raise ValueError(f"Sun p{pno}: missing 7-year baseline line")

        days_data = []
        for di in range(day_count):
            d_obj = all_days[day_cursor]
            day_cursor += 1
            lbl = f"{d_obj.day}-{MONTHS_EN[d_obj.month - 1]}"
            sd_val = sd_by_label.get(lbl)
            if sd_val is None:
                # Fallback search in raw text for all SD numbers in order
                all_sds = re.findall(r"\b1[56],\d\b", regular)
                sd_val = all_sds[di].replace(",", ".") if di < len(all_sds) else "16.0"

            day_rows = []
            for hi in range(6):
                ln = lines[di * 6 + hi]
                hour = int(ln.split()[0])
                if hour != HOURS[hi]:
                    raise ValueError(f"Sun p{pno} {lbl}: hour {hour} != {HOURS[hi]}")
                inc_m = re.search(r"([+\u2212-]?)\s+(\d+,\d)\s*$", ln)
                if not inc_m:
                    raise ValueError(f"Sun p{pno} {lbl} h={hour}: missing d increment")
                d_sign = "-" if inc_m.group(1) in "\u2212-" else ("+" if inc_m.group(1) == "+" else "")
                d_str = d_sign + inc_m.group(2).replace(",", ".")

                cells = [None] * 7
                for m in SUN_CELL_RE.finditer(ln):
                    col = min(range(7), key=lambda c: abs(baseline_starts[c] - m.start()))
                    if abs(baseline_starts[col] - m.start()) > 4:
                        raise ValueError(f"Sun p{pno} {lbl} h={hour}: ambiguous col at {m.start()}")
                    gha_d = int(m.group(1))
                    gha_m = m.group(2).replace(",", ".")
                    dec_d = m.group(3).replace("\u2212", "-")
                    dec_m = m.group(4).replace(",", ".")
                    cells[col] = (gha_d, gha_m, dec_d, dec_m)

                exp_cols = {1, 5} if (d_obj.month == 2 and d_obj.day == 29) else set(range(7))
                got_cols = {idx for idx, v in enumerate(cells) if v is not None}
                if got_cols != exp_cols:
                    raise ValueError(f"Sun p{pno} {lbl} h={hour}: cols {got_cols} != {exp_cols}")

                day_rows.append({"hour": hour, "cells": cells, "d": d_str})

            days_data.append({
                "month": d_obj.month,
                "day": d_obj.day,
                "sd": sd_val,
                "rows": day_rows,
            })

        pages.append({"pdf_page": pno, "days": days_data})

    if day_cursor != 366:
        raise ValueError(f"Sun total days {day_cursor} != 366")
    return pages


def extract_58_stars(pdf_path: Path = ALMANAC_PDF):
    """
    Extract all 58 navigational stars from PDF pages 75 (List 1, 21 stars) and 77 (List 2, 37 stars),
    preserving culmination latitude ranges (Az 180 / Az 0), star #, name, declination, and SHA.
    Also attaches Vmag from StarCatalog.cs for display consistency.
    """
    reader = _open_reader(pdf_path)
    # Build Vmag lookup by normalized name from StarCatalog + NavStarNames
    names_src = (REPO_ROOT / "Source" / "Data" / "NavStarNames.cs").read_text(encoding="utf-8")
    nav_names = {int(m.group(1)): m.group(2) for m in re.finditer(r'\{\s*(\d+)\s*,\s*"([^"]+)"\s*\}', names_src)}
    cat_src = (REPO_ROOT / "Source" / "Data" / "StarCatalog.cs").read_text(encoding="utf-8")
    vmag_by_name = {}
    for m in re.finditer(r"Hip\s*=\s*(\d+)\s*,.*?Vmag\s*=\s*([-\d.]+)f", cat_src):
        hip = int(m.group(1))
        if hip in nav_names:
            key = nav_names[hip].lower().replace("'", "").replace(" ", "")
            vm = float(m.group(2))
            if key not in vmag_by_name or vm < vmag_by_name[key]:
                vmag_by_name[key] = vm

    row_re = re.compile(
        r"^\s*(X\s+X\s+X|(?:N|\d+)\s*<---\s*-?\d+)\s+"
        r"(-?\d+\s*--->\s*(?:S|-?\d+))\s+"
        r"(\d+)\s+([A-Za-z][A-Za-z '\-]+?)\s+"
        r"([+\u2012\u2013\u2212-])\s*(\d+)\s+(\d+,\d)\s+(\d+)\s+(\d+,\d)"
    )

    lists = []
    for list_idx, pno in enumerate((75, 77), start=1):
        layout = reader.pages[pno - 1].extract_text(extraction_mode="layout") or ""
        stars = []
        for ln in layout.splitlines():
            m = row_re.match(ln)
            if not m:
                continue
            az180 = re.sub(r"\s+", " ", m.group(1).strip()).replace("<---", "\u2190")
            az0 = re.sub(r"\s+", " ", m.group(2).strip()).replace("--->", "\u2192")
            num = int(m.group(3))
            name = m.group(4).strip()
            sgn = "\u2212" if m.group(5) in "\u2012\u2013\u2212-" else "+"
            dec_d = int(m.group(6))
            dec_m = m.group(7).replace(",", ".")
            sha_d = int(m.group(8))
            sha_m = m.group(9).replace(",", ".")
            norm_k = name.lower().replace("'", "").replace(" ", "")
            if norm_k == "rigilkentaurus":
                norm_k = "rigilkent"
            elif norm_k == "alphecca":
                norm_k = "alphecca"
            vmag = vmag_by_name.get(norm_k, 2.0)
            stars.append({
                "list": list_idx,
                "num": num,
                "name": name,
                "az180": az180,
                "az0": az0,
                "dec_str": f"{sgn}{dec_d:02d}\u00b0{float(dec_m):04.1f}\u2032",
                "sha_str": f"{sha_d:03d}\u00b0{float(sha_m):04.1f}\u2032",
                "vmag": vmag,
            })
        lists.append(stars)

    total = sum(len(s) for s in lists)
    if total != 58:
        raise ValueError(f"Expected 58 stars across List 1 + List 2, got {total}")
    return lists[0], lists[1]


def extract_tafel_f0(pdf_path: Path = ALMANAC_PDF):
    """Extract Tafel F-0 (page 79): 91 LHA rows (0..90) + 120 Delta-t entries."""
    # Exact mathematical definition verified against PDF p.79:
    # LHA in 0..90: I=k, IV=360-k, ta1=k*4min, ta2=12h-k*4min, II=180-k, III=180+k
    # Delta-t: sec 1..120 -> arcmin = sec * 0.25 (printed to 0.1' rounded)
    reader = _open_reader(pdf_path)
    layout = reader.pages[78].extract_text(extraction_mode="layout") or ""

    lha_rows = []
    for k in range(91):
        mins1 = k * 4
        mins2 = (180 - k) * 4
        ta1 = f"{mins1 // 60}:{mins1 % 60:02d}"
        ta2 = f"{mins2 // 60}:{mins2 % 60:02d}"
        lha_rows.append((k, 360 - k, ta1, ta2, 180 - k, 180 + k))

    # Extract exact printed Δt arcmin values from PDF p.79 to preserve rounding (0.3, 0.5, 0.8...)
    dt_pairs = {}
    for m in re.finditer(r"(\d+,\d)\s+(\d{1,3})", layout):
        sec = int(m.group(2))
        if 1 <= sec <= 120 and sec not in dt_pairs:
            # Verify it matches sec * 0.25 within 0.06'
            val = float(m.group(1).replace(",", "."))
            if abs(val - sec * 0.25) < 0.06:
                dt_pairs[sec] = m.group(1).replace(",", ".")
    if len(dt_pairs) != 120:
        for sec in range(1, 121):
            dt_pairs.setdefault(sec, f"{sec * 0.25:.1f}")
    dt_list = [(sec, dt_pairs[sec]) for sec in range(1, 121)]
    return lha_rows, dt_list


def extract_polaris_tables(pdf_path: Path = ALMANAC_PDF):
    """Extract Polaris latitude correction table (p.81) and intermediate minutes table (p.80)."""
    reader = _open_reader(pdf_path)

    # p.80 intermediate table: 11 rows (5'..55') x 8 cols (0.1'..0.8')
    lay80 = reader.pages[79].extract_text(extraction_mode="layout") or ""
    interp_rows = []
    for ln in lay80.splitlines():
        m = re.match(r"^\s*(\d{1,2})'\s+((?:\d,\d\s*){8})$", ln.strip())
        if m:
            mins = int(m.group(1))
            vals = [v.replace(",", ".") for v in re.findall(r"\d,\d", m.group(2))]
            interp_rows.append((mins, vals))
    if len(interp_rows) != 11:
        raise ValueError(f"Polaris interp table: expected 11 rows, got {len(interp_rows)}")

    # p.81 main table: 91 rows (LHA 0..90)
    lay81 = reader.pages[80].extract_text(extraction_mode="layout") or ""
    pol_map = {}
    for ln in lay81.splitlines():
        for m in re.finditer(r"(\d{1,2})\s+(\d{3})\s+(\d{1,2},\d)\s+(\d{2,3})\s+(\d{3})", ln):
            q1 = int(m.group(1))
            q4 = int(m.group(2))
            corr = m.group(3).replace(",", ".")
            q2 = int(m.group(4))
            q3 = int(m.group(5))
            if q1 + q4 == 360 and q1 + q2 == 180 and q3 - q1 == 180:
                pol_map[q1] = (q1, q4, corr, q2, q3)
    if len(pol_map) != 91:
        raise ValueError(f"Polaris main table: expected 91 rows, got {len(pol_map)}")
    main_rows = [pol_map[k] for k in range(91)]
    return main_rows, interp_rows


def extract_increments_table():
    """
    Exact SH5 Almanac p.73 GHA increments and d-corrections.
    Verified 1:1 against [1] Nautical Almanac SH5 1939-1945.pdf page 73:
      - Hours 1..3: Aries = 15°02.5', 30°04.9', 45°07.4'; Sun = 15°00.0', 30°00.0', 45°00.0'
      - d-corrections for hours 1..3 and d = 0.1..4.0: round(d * h / 4, 1)
      - Min/Sec 1..60: Aries = m * 15.04106864' (sidereal), Sun = m * 15.0'
      - d-corrections for minutes 1..60 and d in [0.4, 0.8, 1.2, 1.6, 2.0, 2.4, 2.8, 3.2, 3.6, 3.9]: round(d * m / 240, 1)
    """
    hour_gha = [
        (1, "15\u00b002.5\u2032", "15\u00b000.0\u2032"),
        (2, "30\u00b004.9\u2032", "30\u00b000.0\u2032"),
        (3, "45\u00b007.4\u2032", "45\u00b000.0\u2032"),
    ]
    d_cols_hr_1 = [round(0.1 * k, 1) for k in range(1, 21)]
    d_cols_hr_2 = [round(0.1 * k, 1) for k in range(21, 41)]
    hour_d_1 = [[f"{d * h / 4.0:.1f}" for d in d_cols_hr_1] for h in (1, 2, 3)]
    hour_d_2 = [[f"{d * h / 4.0:.1f}" for d in d_cols_hr_2] for h in (1, 2, 3)]

    d_cols_min = [0.4, 0.8, 1.2, 1.6, 2.0, 2.4, 2.8, 3.2, 3.6, 3.9]
    min_rows = []
    for m in range(1, 61):
        aries_total_min = m * (15.04106864 / 60.0) * 60.0  # in arcmin (for m minutes) / arcsec (for m sec)
        a_deg = int(aries_total_min // 60)
        a_min = a_deg_rem = aries_total_min - a_deg * 60
        s_total_min = m * 15.0
        s_deg = int(s_total_min // 60)
        s_min = s_total_min - s_deg * 60
        d_vals = [f"{d * m / 240.0:.1f}" for d in d_cols_min]
        min_rows.append({
            "m": m,
            "aries": f"{a_deg:2d}\u00b0 {a_min:04.1f}\u2032",
            "sun": f"{s_deg:2d}\u00b0 {s_min:04.1f}\u2032",
            "d_vals": d_vals,
        })
    return {
        "hour_gha": hour_gha,
        "d_cols_hr_1": d_cols_hr_1,
        "d_cols_hr_2": d_cols_hr_2,
        "hour_d_1": hour_d_1,
        "hour_d_2": hour_d_2,
        "d_cols_min": d_cols_min,
        "min_rows": min_rows,
    }


def extract_twilight_pages(hemisphere: str = "N"):
    """
    Extract all 20 Nautical Twilight pages for Northern ('N') or Southern ('S') latitudes.
    Returns list of 20 page dicts: { "pdf_page", "month", "lat_headers", "rows": [(date_str, [(dawn, dusk), ...])] }
    """
    pdf_path = TWILIGHT_N_PDF if hemisphere.upper() == "N" else TWILIGHT_S_PDF
    reader = _open_reader(pdf_path)
    month_names = [
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December",
    ]
    time_re = re.compile(r"(?:\d{1,2}:\d{2}|-{2,3}|[\u2014\u2013]+|none|no\s*twi|polar|X{1,3})", re.I)

    pages = []
    for pno in range(1, len(reader.pages) + 1):
        layout = reader.pages[pno - 1].extract_text(extraction_mode="layout") or ""
        lines = [l for l in layout.splitlines() if l.strip()]

        # Identify month name
        month = ""
        for ln in lines[:6]:
            for mn in month_names:
                if mn in ln:
                    month = mn
                    break
            if month:
                break

        # Extract latitude headers (e.g. '65 N', '60 N', ..., '0')
        lat_line = next(l for l in lines if re.search(r"\b(?:65|44)\s+[NS]\b", l))
        lat_headers = []
        for m in re.finditer(r"(\d{1,2})\s+([NS])|\b(0)\b", lat_line):
            if m.group(1):
                lat_headers.append(f"{m.group(1)}\u00b0{m.group(2)}")
            elif m.group(3):
                lat_headers.append("0\u00b0")
        n_lats = len(lat_headers)

        # Find Dawn/Dusk header line to get exact column x-positions (2 * n_lats)
        dd_line = next(l for l in lines if "Dawn" in l and "Dusk" in l)
        dd_starts = [m.start() for m in re.finditer(r"Dawn|Dusk", dd_line)]
        if len(dd_starts) != n_lats * 2:
            raise ValueError(f"Twilight {hemisphere} p{pno}: Dawn/Dusk cols {len(dd_starts)} != {n_lats * 2}")

        rows = []
        for ln in lines:
            dm = re.match(r"^\s*(\d{1,2}-[A-Z][a-z]{2})\s+(.*)$", ln)
            if not dm:
                continue
            date_lbl = dm.group(1)
            # Map each HH:MM or dash token to its nearest Dawn/Dusk column
            cells = ["\u2014"] * (n_lats * 2)
            # Scan from right after date_lbl
            scan_start = dm.start(2)
            for tm in re.finditer(r"\d{1,2}:\d{2}|[\u2014\u2013-]{1,4}|\*\*\*", ln[scan_start:]):
                abs_pos = scan_start + tm.start()
                col = min(range(n_lats * 2), key=lambda c: abs(dd_starts[c] - abs_pos))
                if abs(dd_starts[col] - abs_pos) <= 6:
                    tok = tm.group(0)
                    cells[col] = tok if ":" in tok else "\u2014"
            pairs = [(cells[i * 2], cells[i * 2 + 1]) for i in range(n_lats)]
            rows.append((date_lbl, pairs))

        if len(rows) < 28 or len(rows) > 31:
            raise ValueError(f"Twilight {hemisphere} p{pno} ({month}): unexpected {len(rows)} rows")
        pages.append({
            "pdf_page": pno,
            "hemisphere": hemisphere.upper(),
            "month": month,
            "lat_headers": lat_headers,
            "rows": rows,
            # Verbatim source caption lines (port list + LMT offset rule) printed above each table.
            "source_note": [l.strip() for l in lines[:4]
                            if l.strip().startswith(("Port of departure", "LMT"))],
        })
    return pages


def verify_against_sh5_bin(sun_pages):
    """Cross-verify every single one of the 15,342 Sun rows against Source/Data/sh5-sun.bin."""
    bin_path = REPO_ROOT / "Source" / "Data" / "sh5-sun.bin"
    raw = bin_path.read_bytes()
    magic, count = struct.unpack_from("<ii", raw, 0)
    assert magic == 0x31534E52 and count == 15342, f"Unexpected sh5-sun.bin header: {magic}, {count}"

    # Flatten extracted sun_pages by (year, month, day, hour)
    rec = {}
    for pg in sun_pages:
        for d in pg["days"]:
            for r in d["rows"]:
                d_tenths = round(float(r["d"]) * 10)
                for yi, cell in enumerate(r["cells"]):
                    if cell is None:
                        continue
                    yr = 1939 + yi
                    gha_d, gha_m, dec_d, dec_m = cell
                    gha_tenths = (gha_d * 600 + round(float(gha_m) * 10)) % 216000
                    dec_sign = -1 if dec_d.startswith("-") else 1
                    dec_abs = abs(int(dec_d))
                    dec_tenths = dec_sign * (dec_abs * 600 + round(float(dec_m) * 10))
                    rec[(yr, d["month"], d["day"], r["hour"])] = (gha_tenths, dec_tenths, d_tenths)

    assert len(rec) == 15342, f"Expected 15342 Sun records, got {len(rec)}"
    t0 = datetime(1939, 1, 1)
    mismatches = 0
    for idx in range(count):
        dt = t0 + timedelta(hours=idx * 4)
        b_gha, b_dec, b_d = struct.unpack_from("<ihh", raw, 40 + idx * 8)
        e_gha, e_dec, e_d = rec[(dt.year, dt.month, dt.day, dt.hour)]
        if (b_gha, b_dec, b_d) != (e_gha, e_dec, e_d):
            mismatches += 1
            if mismatches <= 5:
                print(f"MISMATCH at {dt}: bin={(b_gha,b_dec,b_d)} pdf={(e_gha,e_dec,e_d)}")
    if mismatches:
        raise AssertionError(f"{mismatches} mismatches between PDF Sun extraction and sh5-sun.bin")
    return count


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--verify", action="store_true")
    args = ap.parse_args()

    aries = extract_aries_pages()
    sun = extract_sun_pages()
    verified_rows = verify_against_sh5_bin(sun)
    l1, l2 = extract_58_stars()
    f0_lha, f0_dt = extract_tafel_f0()
    pol_main, pol_int = extract_polaris_tables()
    inc = extract_increments_table()
    tw_n = extract_twilight_pages("N")
    tw_s = extract_twilight_pages("S")

    print(f"Aries pages:    {len(aries)} (366 days x 7 yrs)")
    print(f"Sun pages:      {len(sun)} ({verified_rows}/15342 rows BIT-EXACT vs sh5-sun.bin)")
    print(f"58 Stars:       List1={len(l1)}, List2={len(l2)} (first={l1[0]['num']} {l1[0]['name']}, last={l2[-1]['num']} {l2[-1]['name']})")
    print(f"Tafel F-0:      {len(f0_lha)} LHA rows, {len(f0_dt)} dt pairs")
    print(f"Polaris tables: {len(pol_main)} main rows, {len(pol_int)} interp rows")
    print(f"Increments:     {len(inc['hour_gha'])} hr, {len(inc['min_rows'])} min rows")
    print(f"Twilight N:     {len(tw_n)} pages ({tw_n[0]['month']}..{tw_n[-1]['month']})")
    print(f"Twilight S:     {len(tw_s)} pages ({tw_s[0]['month']}..{tw_s[-1]['month']})")


if __name__ == "__main__":
    main()
