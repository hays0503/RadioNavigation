"""Sun almanac (Source/Data/sh5-sun.bin + book page data) from JPL DE421.

Apparent geocentric place of date, GHA = GAST - RA, rows every 4 h of UT
1939-01-01..1945-12-31 (the game clock is UT). GHA and dec are rounded to
0.1'. Each printed row also carries two signed four-hour steps, shared by
the seven year columns of a calendar row (exactly as the book prints them):

  d = dec(row + 4 h) - dec(row)            [0.1']
  g = GHA(row + 4 h) - GHA(row) - 60 deg   [0.1']  (equation-of-time drift)

Navigator rule, used verbatim by the mod (Sh5SunAlmanac.TryPlace):
  GHA(tau) = GHA0 + 15 deg * tau + g' * tau / 4,   dec(tau) = dec0 + d' * tau / 4

Pack v2 (RNS2): "RNS2", int32 count, 32-byte DE421 sha256, then per row
int32 gha, int16 dec, int16 d, int16 g (all 0.1'). Book data:
Books/nautisches-jahrbuch/data/sun-1939-1945.json (46 pages x 8 calendar days,
Feb 29 empty in non-leap years, SD at 12h UT averaged over the years).

The kernel is never downloaded here: pass an existing local de421.bsp whose
sha256 equals DE421_HASH. The script prints the worst error of the printed
rule against DE421 at every whole hour and at 20-minute steps.
"""

import argparse
import hashlib
import json
import struct
from datetime import date, datetime, timedelta, timezone
from pathlib import Path

import numpy as np

REPO = Path(__file__).resolve().parents[2]
DE421_HASH = "a20a7139da04cbc462454634918e9a9ca69127044e2cc9d4f9c16e238d2deedc"
YEARS = list(range(1939, 1946))
START = datetime(1939, 1, 1, tzinfo=timezone.utc)
COUNT = sum(366 if y % 4 == 0 else 365 for y in YEARS) * 6
SUN_RADIUS_KM = 695700.0
DAYS_PER_PAGE = 8


def sha256(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


class Ephemeris:
    def __init__(self, kernel):
        from skyfield.api import load, load_file

        if sha256(kernel) != DE421_HASH:
            raise SystemExit("Kernel is not the checked DE421 (sha256 mismatch)")
        self.ts = load.timescale(builtin=True)
        self.eph = load_file(str(kernel))

    def close(self):
        self.eph.close()

    def sun(self, hours_from_start):
        """Apparent GHA/dec (deg) and semidiameter (') at START + hours (UT1)."""
        t = self.ts.ut1(1939, 1, 1, np.asarray(hours_from_start, dtype=float))
        ra, dec, dist = self.eph["earth"].at(t).observe(self.eph["sun"]).apparent().radec(epoch="date")
        gha = (t.gast - ra.hours) * 15.0 % 360.0
        return gha, dec.degrees, np.degrees(np.arcsin(SUN_RADIUS_KM / dist.km)) * 60.0


def tenths(x):
    return np.round(np.asarray(x) * 600.0).astype(np.int64)


def calendar_rows():
    """(month, day) of the 366 printed calendar rows and the pack index per year (or None)."""
    cal = [(d.month, d.day) for d in (date(1940, 1, 1) + timedelta(days=i) for i in range(366))]
    index = {}
    for y in YEARS:
        for (m, dd) in cal:
            if m == 2 and dd == 29 and y % 4:
                continue
            index[(y, m, dd)] = (date(y, m, dd) - date(1939, 1, 1)).days * 6
    return cal, index


def build(kernel):
    eph = Ephemeris(kernel)
    try:
        hours = np.arange(COUNT + 1) * 4.0  # +1 row: step of the last printed row
        gha_deg, dec_deg, sd = eph.sun(hours)
        gha_t = tenths(gha_deg) % 216000
        dec_t = tenths(dec_deg)
        d_exact = (dec_deg[1:] - dec_deg[:-1]) * 600.0
        g_exact = (((gha_deg[1:] - gha_deg[:-1]) - 60.0 + 180.0) % 360.0 - 180.0) * 600.0

        cal, index = calendar_rows()
        d_t = np.zeros(COUNT, dtype=np.int64)
        g_t = np.zeros(COUNT, dtype=np.int64)
        pages, days = [], []
        for (m, dd) in cal:
            members = [index[(y, m, dd)] for y in YEARS if (y, m, dd) in index]
            rows = []
            for h in range(6):
                ids = [i + h for i in members]
                d_shared = int(np.round(np.mean(d_exact[ids])))
                g_shared = int(np.round(np.mean(g_exact[ids])))
                d_t[ids] = d_shared
                g_t[ids] = g_shared
                cells = []
                for y in YEARS:
                    if (y, m, dd) not in index:
                        cells.append(None)
                        continue
                    i = index[(y, m, dd)] + h
                    cells.append([int(gha_t[i]), int(dec_t[i])])
                rows.append({"hour": 4 * h, "cells": cells, "d": d_shared, "g": g_shared})
            sd_day = round(float(np.mean([sd[i + 3] for i in members])), 1)
            days.append({"month": m, "day": dd, "sd": sd_day, "rows": rows})
        for p in range(0, len(days), DAYS_PER_PAGE):
            pages.append({"days": days[p:p + DAYS_PER_PAGE]})

        # Printed rule vs DE421 at 20-minute steps inside every block.
        err_g, err_d = [], []
        for k in range(1, 12):
            tau = k / 3.0
            g, dcl, _ = eph.sun(hours[:-1] + tau)
            pg = (gha_t[:COUNT] / 600.0 + 15.0 * tau + g_t * tau / 4.0 / 600.0) % 360.0
            pd = (dec_t[:COUNT] + d_t * tau / 4.0) / 600.0
            err_g.append(((pg - g + 180.0) % 360.0 - 180.0) * 60.0)
            err_d.append((pd - dcl) * 60.0)
        err_g.append(((gha_t[:COUNT] / 600.0 - gha_deg[:COUNT] + 180) % 360 - 180) * 60.0)
        err_d.append((dec_t[:COUNT] / 600.0 - dec_deg[:COUNT]) * 60.0)
        eg, ed = np.abs(np.concatenate(err_g)), np.abs(np.concatenate(err_d))
        stats = {"rule_gha_max_arcmin": round(float(eg.max()), 3), "rule_gha_rms_arcmin": round(float(np.sqrt((eg ** 2).mean())), 3),
                 "rule_dec_max_arcmin": round(float(ed.max()), 3), "rule_dec_rms_arcmin": round(float(np.sqrt((ed ** 2).mean())), 3)}
    finally:
        eph.close()
    rows = [(int(gha_t[i]), int(dec_t[i]), int(d_t[i]), int(g_t[i])) for i in range(COUNT)]
    return rows, pages, stats


def pack(rows):
    out = bytearray(b"RNS2" + struct.pack("<i", len(rows)) + bytes.fromhex(DE421_HASH))
    for r in rows:
        out.extend(struct.pack("<ihhh", *r))
    return bytes(out)


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--kernel", type=Path, default=REPO / "artifacts/ephemeris/de421.bsp")
    p.add_argument("--pack", type=Path, default=REPO / "Source/Data/sh5-sun.bin")
    p.add_argument("--json", type=Path, default=REPO / "Books/nautisches-jahrbuch/data/sun-1939-1945.json")
    a = p.parse_args()
    rows, pages, stats = build(a.kernel)
    payload = pack(rows)
    a.pack.write_bytes(payload)
    doc = {"source": "JPL DE421 (Skyfield), apparent geocentric place of date, GHA = GAST - RA, UT",
           "kernelSha256": DE421_HASH, "years": YEARS,
           "units": "cells [gha, dec] in tenths of arcminute; d, g in tenths of arcminute per 4 h; sd in arcminutes",
           "rule": "GHA = GHA0 + 15deg*tau + g*tau/4; dec = dec0 + d*tau/4 (tau in hours after the row)",
           "pages": pages}
    a.json.write_text(json.dumps(doc, separators=(",", ":")) + "\n", encoding="utf-8")
    print({"rows": len(rows), "bytes": len(payload), "packSha256": hashlib.sha256(payload).hexdigest(),
           "pages": len(pages), **stats})


if __name__ == "__main__":
    main()
