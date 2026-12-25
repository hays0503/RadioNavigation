#!/usr/bin/env python3
"""
Star-catalog epoch helpers for the book generators.

Source/Data/StarCatalog.cs is baked at epoch 1926.0 (ADR-021, JD 2424516.5), not at the
intended J1942.0; the game sky precesses it to the observation date
(CelestialSkyMath.CatalogEpochJd + AstroMath.Precess). The printed books therefore
precess the same way to the printed epoch J1942.0, so the tables agree with the
rendered sky to within the 1939-1945 spread (about +/-3' in SHA); the yearly change
printed beside the 57 stars takes that spread out.
"""

import math

CATALOG_EPOCH_JD = 2424516.5  # 1926.0 - CelestialSkyMath.CatalogEpochJd
PRINT_EPOCH_JD = 2430360.5    # 1942-01-01 0h = J1942.0 as printed in the books

_R = math.pi / 180.0


def precess(ra_deg: float, dec_deg: float, jd_from: float = CATALOG_EPOCH_JD,
            jd_to: float = PRINT_EPOCH_JD):
    """Port of AstroMath.Precess (IAU 1976, Meeus 21.2-21.4). Returns (ra_deg, dec_deg)."""
    t0 = (jd_from - 2451545.0) / 36525.0
    t = (jd_to - jd_from) / 36525.0
    zeta = ((2306.2181 + 1.39656 * t0 - 0.000139 * t0 * t0) * t
            + (0.30188 - 0.000344 * t0) * t * t + 0.017998 * t ** 3) / 3600.0
    z = ((2306.2181 + 1.39656 * t0 - 0.000139 * t0 * t0) * t
         + (1.09468 + 0.000066 * t0) * t * t + 0.018203 * t ** 3) / 3600.0
    theta = ((2004.3109 - 0.85330 * t0 - 0.000217 * t0 * t0) * t
             - (0.42665 + 0.000217 * t0) * t * t - 0.041833 * t ** 3) / 3600.0
    ra = ra_deg * _R
    dec = dec_deg * _R
    a = math.cos(dec) * math.sin(ra + zeta * _R)
    b = (math.cos(theta * _R) * math.cos(dec) * math.cos(ra + zeta * _R)
         - math.sin(theta * _R) * math.sin(dec))
    c = (math.sin(theta * _R) * math.cos(dec) * math.cos(ra + zeta * _R)
         + math.cos(theta * _R) * math.sin(dec))
    ra_out = (math.atan2(a, b) + z * _R) % (2.0 * math.pi)
    dec_out = math.asin(max(-1.0, min(1.0, c)))
    return ra_out / _R, dec_out / _R


def yearly_change(ra_deg: float, dec_deg: float):
    """(SHA, Dec) change per year in degrees around J1942.0: the mean of 1939.0-1945.0."""
    ra0, dec0 = precess(ra_deg, dec_deg, jd_to=PRINT_EPOCH_JD - 3 * 365.25)
    ra1, dec1 = precess(ra_deg, dec_deg, jd_to=PRINT_EPOCH_JD + 3 * 365.25)
    return ((ra0 - ra1 + 180.0) % 360.0 - 180.0) / 6.0, (dec1 - dec0) / 6.0


_REPO_ROOT = __import__("pathlib").Path(__file__).resolve().parent.parent
_CATALOG_CACHE = None

# SH5 List 1/2 stars that Source/Data/NavStarNames.cs does not name (HIP from StarCatalog.cs).
_EXTRA_NAMED_HIP = {"Zubenelgenubi": 72622, "Al Na'ir": 109268}


def _load_catalog():
    global _CATALOG_CACHE
    if _CATALOG_CACHE is None:
        import re
        src = (_REPO_ROOT / "Source" / "Data" / "StarCatalog.cs").read_text(encoding="utf-8")
        by_hip = {}
        for m in re.finditer(r"Hip\s*=\s*(\d+)\s*,\s*RaDeg\s*=\s*([-\d.]+)f\s*,\s*DecDeg\s*=\s*([-\d.]+)f", src):
            by_hip[int(m.group(1))] = (float(m.group(2)), float(m.group(3)))
        names = (_REPO_ROOT / "Source" / "Data" / "NavStarNames.cs").read_text(encoding="utf-8")
        by_name = {n.lower(): int(h) for h, n in re.findall(r'\{\s*(\d+)\s*,\s*"([^"]+)"\s*\}', names)}
        for n, h in _EXTRA_NAMED_HIP.items():
            by_name.setdefault(n.lower(), h)
        _CATALOG_CACHE = (by_hip, by_name)
    return _CATALOG_CACHE


def star_sha_dec(name: str, jd_to: float = PRINT_EPOCH_JD):
    """(SHA deg, Dec deg) of a named star exactly as the game sky places it at jd_to, or None."""
    by_hip, by_name = _load_catalog()
    hip = by_name.get(name.lower())
    if hip is None or hip not in by_hip:
        return None
    ra, dec = precess(by_hip[hip][0], by_hip[hip][1], CATALOG_EPOCH_JD, jd_to)
    return (360.0 - ra) % 360.0, dec


def polaris_distance_arcmin(jd_to: float = PRINT_EPOCH_JD) -> float:
    """Polar distance p = 90 deg - Dec of Polaris in arc minutes, on the game sky."""
    return (90.0 - star_sha_dec("Polaris", jd_to)[1]) * 60.0


def jd_of_year(year: float) -> float:
    return 2415020.3135 + (year - 1900.0) * 365.242198781
