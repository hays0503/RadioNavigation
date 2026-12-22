"""Navigational planets (Source/Data/planets-1939-1945.bin + book page data) from JPL DE421.

Venus, Mars, Jupiter, Saturn: apparent geocentric place of date (Skyfield,
light time, aberration, deflection, nutation), GHA = GAST - RA, rows every
12 h of UT from 1939-01-01 00h to 1946-01-01 00h inclusive (the extra row
closes the last interval). GHA and dec are rounded to 0.1', exactly as the
book prints them. The navigator and the mod both use the printed rule

    GHA(t) = GHA0 + f * (GHA1 - GHA0 [+ 360 deg]),  dec(t) = dec0 + f * (dec1 - dec0),
    f = tau [h] / 12

Horizontal parallax HP (Venus, Mars) is stored per row in 0.01' for the
ship's topocentric reduction; the book prints it on a parallax page for the
1st and 16th of every month in 0.1' (hand correction P = HP * cos Ho).

Pack (RNP1): "RNP1", int32 rows per planet, int32 planet count, 32-byte
DE421 sha256, then per planet per row int32 gha (0.1'), int16 dec (0.1'),
int16 hp (0.01'). The kernel is never downloaded here: pass an existing
local de421.bsp whose sha256 equals DE421_HASH.
"""

import argparse
import hashlib
import json
import struct
from datetime import date, timedelta
from pathlib import Path

import numpy as np
from skyfield.api import load

REPO = Path(__file__).resolve().parents[2]
DE421_HASH = "a20a7139da04cbc462454634918e9a9ca69127044e2cc9d4f9c16e238d2deedc"
YEARS = list(range(1939, 1946))
DAYS = sum(366 if y % 4 == 0 else 365 for y in YEARS)
ROWS = DAYS * 2 + 1
EARTH_RADIUS_KM = 6378.14
PLANETS = [("venus", "venus"), ("mars", "mars"),
           ("jupiter", "jupiter barycenter"), ("saturn", "saturn barycenter")]


def tenths(x):
    return np.round(np.asarray(x) * 600.0).astype(np.int64)


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def place(eph, ts, target, hours):
    t = ts.ut1(1939, 1, 1, np.asarray(hours, dtype=float))
    ra, dec, dist = eph["earth"].at(t).observe(eph[target]).apparent().radec(epoch="date")
    gha = (t.gast - ra.hours) * 15.0 % 360.0
    hp = np.degrees(np.arcsin(EARTH_RADIUS_KM / dist.km)) * 60.0
    return gha, dec.degrees, hp


def interpolate(gha_t, dec_t, hours):
    """The printed rule applied to the rounded rows, at hours after 1939-01-01 00h."""
    i = np.minimum((hours // 12).astype(np.int64), ROWS - 2)
    f = (hours - i * 12.0) / 12.0
    step = (gha_t[i + 1] - gha_t[i]) % 216000
    gha = (gha_t[i] + f * step) / 600.0 % 360.0
    dec = (dec_t[i] + f * (dec_t[i + 1] - dec_t[i])) / 600.0
    return gha, dec


def build(kernel):
    if sha256(kernel) != DE421_HASH:
        raise SystemExit(f"{kernel}: not the expected DE421 kernel")
    ts = load.timescale()
    eph = load(str(kernel))
    hours = np.arange(ROWS) * 12.0
    probe = np.arange(0.0, (ROWS - 1) * 12.0, 1.0) + 0.5
    cal = [date(1939, 1, 1) + timedelta(days=k) for k in range(DAYS)]
    packs, book, stats = [], [], {}
    hp_table = {}
    for name, target in PLANETS:
        gha, dec, hp = place(eph, ts, target, hours)
        gha_t, dec_t = tenths(gha) % 216000, tenths(dec)
        hp_c = np.round(hp * 100.0).astype(np.int64)
        packs.append((gha_t, dec_t, hp_c))

        g_true, d_true, hp_true = place(eph, ts, target, probe)
        g_rule, d_rule = interpolate(gha_t, dec_t, probe)
        dg = ((g_rule - g_true + 180.0) % 360.0 - 180.0) * 60.0 * np.cos(np.radians(d_true))
        dd = (d_rule - d_true) * 60.0
        stats[name] = {"ruleMaxArcMin": round(float(np.hypot(dg, dd).max()), 3)}

        months = []
        for m in range(1, 13):
            days = []
            for dd_ in range(1, 32):
                try:
                    date(1940, m, dd_)
                except ValueError:
                    continue
                rows = []
                for h in (0, 12):
                    cells = []
                    for y in YEARS:
                        try:
                            k = (date(y, m, dd_) - date(1939, 1, 1)).days * 2 + h // 12
                        except ValueError:
                            cells.append(None)
                            continue
                        cells.append([int(gha_t[k]), int(dec_t[k])])
                    rows.append({"hour": h, "cells": cells})
                days.append({"day": dd_, "rows": rows})
            months.append({"month": m, "days": days})
        book.append({"id": name, "months": months})

        if name in ("venus", "mars"):
            table, worst = [], 0.0
            for y in YEARS:
                row = []
                for m in range(1, 13):
                    for d0 in (1, 16):
                        k = (date(y, m, d0) - date(1939, 1, 1)).days * 2 + 1  # 12h
                        row.append(int(round(hp[k] * 10.0)))
                table.append(row)
            # Printed half-month HP against the true parallax of every probe hour.
            for p, x in zip(probe, hp_true):
                day = cal[min(int(p // 24), DAYS - 1)]
                printed = table[day.year - 1939][(day.month - 1) * 2 + (0 if day.day < 16 else 1)] / 10.0
                worst = max(worst, abs(printed - x))
            hp_table[name] = table
            stats[name]["printedHpMaxArcMin"] = round(worst, 3)
    return packs, book, hp_table, stats


def pack(packs):
    out = bytearray(b"RNP1" + struct.pack("<ii", ROWS, len(packs)) + bytes.fromhex(DE421_HASH))
    for gha_t, dec_t, hp_c in packs:
        for i in range(ROWS):
            out += struct.pack("<ihh", int(gha_t[i]), int(dec_t[i]), int(hp_c[i]))
    return bytes(out)


def main():
    p = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    p.add_argument("--kernel", type=Path, default=REPO / "artifacts/ephemeris/de421.bsp")
    p.add_argument("--pack", type=Path, default=REPO / "Source/Data/planets-1939-1945.bin")
    p.add_argument("--json", type=Path, default=REPO / "Books/nautisches-jahrbuch/data/planets-1939-1945.json")
    a = p.parse_args()
    packs, book, hp_table, stats = build(a.kernel)
    payload = pack(packs)
    a.pack.write_bytes(payload)
    doc = {"source": "JPL DE421 (Skyfield), apparent geocentric place of date, GHA = GAST - RA, UT",
           "kernelSha256": DE421_HASH, "years": YEARS, "rowHours": 12,
           "units": "cells [gha, dec] in tenths of arcminute; hp in tenths of arcminute (1st and 16th, 12h UT)",
           "rule": "GHA = GHA0 + f*(GHA1-GHA0); dec = dec0 + f*(dec1-dec0); f = tau/12",
           "planets": book, "hp": hp_table}
    a.json.write_text(json.dumps(doc, separators=(",", ":")) + "\n", encoding="utf-8")
    print({"rows": ROWS, "bytes": len(payload), "packSha256": hashlib.sha256(payload).hexdigest(), **stats})


if __name__ == "__main__":
    main()
