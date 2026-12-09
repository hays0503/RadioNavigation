"""Derive PBR maps for 3D book covers from their albedo textures.

For every ``cover_<lang>.png`` / ``cover_back.png`` in a book's ``compiled`` folder this writes

* ``<name>_normal.png`` - tangent-space normal map, plain RGB (x, y, z) with alpha = 1. Unity's PC
  decoder ``UnpackNormalmapRGorAG`` computes x = R * A, so this layout decodes correctly both there
  and in a plain-RGB decoder, while a DXT5nm swizzle (R=1, A=x) breaks in the latter (it tilts every
  normal 45 degrees: the cover renders dark).
* ``<name>_metgloss.png`` - Unity Standard ``_MetallicGlossMap``: R = metallic, A = smoothness.

The maps are derived from the albedo instead of being drawn alongside it, so foil lettering, frames
and ornaments line up pixel-exactly with whatever the cover generator printed.

Physical model (hot-foil blocking on book cloth):
* The blocking die presses the foil into the cloth: the print sits in a shallow debossed impression
  with soft walls, and the press flattens the cloth grain inside it.
* Book cloth is a dielectric with a fine plain weave: metallic 0, smoothness ~0.25-0.30
  (roughness ~0.7-0.75, the usual fabric range). The logbook's oilcloth is coated: smoothness ~0.5.
* Foil is a conductor: metallic 1. Its albedo acts as the specular F0 colour; gold F0 is about
  sRGB (255, 219, 152) (Adobe Substance metal reference). The printed foil colour (~196, 174, 120) is
  slightly darker, which reads as aged imitation gold. Foil smoothness ~0.65-0.7: glossy but
  following the pressed cloth texture.

Usage:  python Tools/build_cover_pbr.py            (all books)
        python Tools/build_cover_pbr.py --book sight-logbook
"""

import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image

REPO_ROOT = Path(__file__).resolve().parent.parent

# Smoothness of the bare cover material per cover theme (Standard shader, 1 - roughness).
CLOTH_SMOOTHNESS = {"logbook": 0.50}
DEFAULT_CLOTH_SMOOTHNESS = 0.27
FOIL_SMOOTHNESS = 0.68
FOIL_METALLIC = 1.0

WEAVE_PERIOD_PX_AT_1024 = 4.0   # coarse buckram look; real linen (~25 threads/cm) would alias
WEAVE_HEIGHT = 0.55
DEBOSS_DEPTH = 2.4
DEBOSS_WALL_SIGMA_PX_AT_1024 = 1.1
NORMAL_STRENGTH = 0.38


def _srgb01(img: Image.Image) -> np.ndarray:
    return np.asarray(img.convert("RGB"), dtype=np.float32) / 255.0


def _smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _gaussian_blur(a: np.ndarray, sigma: float) -> np.ndarray:
    if sigma <= 0.0:
        return a
    r = max(1, int(np.ceil(sigma * 3.0)))
    k = np.exp(-0.5 * (np.arange(-r, r + 1) / sigma) ** 2)
    k /= k.sum()
    pad = np.pad(a, r, mode="edge")
    tmp = np.apply_along_axis(lambda v: np.convolve(v, k, mode="valid"), 1, pad)
    return np.apply_along_axis(lambda v: np.convolve(v, k, mode="valid"), 0, tmp)


def foil_mask(rgb: np.ndarray) -> np.ndarray:
    """Soft 0..1 coverage of the warm metallic print over the dark cloth (keeps antialiased edges)."""
    lum = rgb @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
    cloth = float(np.median(lum))
    bright = _smoothstep(cloth + 0.07, cloth + 0.30, lum)
    warm = _smoothstep(0.04, 0.14, rgb[..., 0] - rgb[..., 2])
    return bright * warm


def weave_height(h: int, w: int, rng: np.random.Generator) -> np.ndarray:
    """Plain-weave cloth relief: warp and weft threads alternately over/under, with slub variation."""
    period = WEAVE_PERIOD_PX_AT_1024 * w / 1024.0
    y, x = np.mgrid[0:h, 0:w].astype(np.float32)
    cx = np.floor(x / period).astype(np.int64)
    cy = np.floor(y / period).astype(np.int64)
    over = ((cx + cy) & 1).astype(np.float32)               # 1 where the warp lies on top
    fx = (x / period) % 1.0
    fy = (y / period) % 1.0
    warp = np.sin(np.pi * fx)                               # round thread cross-sections
    weft = np.sin(np.pi * fy)
    # Threads rise towards the middle of each float and dip where they pass under.
    warp *= 0.55 + 0.45 * np.sin(np.pi * fy) * (2.0 * over - 1.0)
    weft *= 0.55 + 0.45 * np.sin(np.pi * fx) * (1.0 - 2.0 * over)
    slub_x = rng.uniform(0.75, 1.25, size=cx.max() + 2)[cx]   # uneven yarn thickness per thread
    slub_y = rng.uniform(0.75, 1.25, size=cy.max() + 2)[cy]
    cloth = np.maximum(warp * slub_x, weft * slub_y)
    # Kept strictly periodic along each axis (no free noise): PNG then stores the map in a fraction of
    # the size, and the weave stays crisp under mipmapping.
    return (cloth - 0.5) * WEAVE_HEIGHT


def height_to_normal(height: np.ndarray) -> Image.Image:
    """Height (row 0 = image top) -> RGB normal + opaque alpha, OpenGL/Unity convention (+Y = up the image)."""
    dh_dx = np.zeros_like(height)
    dh_dy = np.zeros_like(height)
    dh_dx[:, 1:-1] = (height[:, 2:] - height[:, :-2]) * 0.5
    dh_dy[1:-1, :] = (height[:-2, :] - height[2:, :]) * 0.5   # row index grows downward
    nx = -dh_dx * NORMAL_STRENGTH
    ny = -dh_dy * NORMAL_STRENGTH
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + 1.0)
    nx *= inv
    ny *= inv
    to8 = lambda v: np.clip(np.round((v * 0.5 + 0.5) * 255.0), 0, 255).astype(np.uint8)
    full = np.full(height.shape, 255, dtype=np.uint8)
    return Image.fromarray(np.dstack([to8(nx), to8(ny), to8(inv), full]), "RGBA")


def build_maps(albedo: Image.Image, cloth_smoothness: float, seed: int):
    rgb = _srgb01(albedo)
    h, w = rgb.shape[:2]
    rng = np.random.default_rng(seed)
    foil = foil_mask(rgb)

    weave = weave_height(h, w, rng)
    impression = _gaussian_blur(foil, DEBOSS_WALL_SIGMA_PX_AT_1024 * w / 1024.0)
    impression = np.clip(impression * 1.6, 0.0, 1.0)
    # The die flattens the grain inside the impression; foil keeps a faint trace of it.
    height = weave * (1.0 - 0.7 * impression) - DEBOSS_DEPTH * impression
    normal = height_to_normal(height)

    grain = np.clip(weave / WEAVE_HEIGHT, -1.0, 1.0)
    # Uneven foil transfer: coarse blotches (rubbed / thinner foil) only where foil exists.
    wear = np.clip(_gaussian_blur(rng.standard_normal((h, w)).astype(np.float32), 5.0 * w / 1024.0) * 6.0, -1.0, 1.0)
    wear = np.round(wear * 4.0) / 4.0 * (foil > 0.01)
    cloth_s = cloth_smoothness + 0.04 * np.round(grain * 2.0) / 2.0   # thread crowns catch a little sheen
    foil_s = FOIL_SMOOTHNESS + 0.06 * wear
    smooth = np.clip(cloth_s * (1.0 - foil) + foil_s * foil, 0.0, 1.0)
    metal = np.clip(FOIL_METALLIC * foil * (0.94 + 0.06 * wear), 0.0, 1.0)
    to8 = lambda v: np.round(v * 255.0).astype(np.uint8)
    # G/B are unused by Unity Standard; they are kept at 1 so a packed-mask reading (G = occlusion)
    # cannot black out the ambient term.
    full = np.full((h, w), 255, dtype=np.uint8)
    metgloss = Image.fromarray(np.dstack([to8(metal), full, full, to8(smooth)]), "RGBA")
    return normal, metgloss


def build_book(book_id: str) -> None:
    book_dir = REPO_ROOT / "Books" / book_id
    cfg = json.loads((book_dir / "book.json").read_text(encoding="utf-8"))
    theme = cfg.get("coverTheme", "sonne")
    cloth_s = CLOTH_SMOOTHNESS.get(theme, DEFAULT_CLOTH_SMOOTHNESS)
    compiled = book_dir / "compiled"
    names = ["cover_back"] + ["cover_" + lang for lang in cfg["languages"]]
    for i, name in enumerate(names):
        src = compiled / (name + ".png")
        if not src.exists():
            continue
        normal, metgloss = build_maps(Image.open(src), cloth_s, seed=1942 + 97 * i + len(book_id))
        normal.save(compiled / (name + "_normal.png"), optimize=True)
        metgloss.save(compiled / (name + "_metgloss.png"), optimize=True)
        print(f"[cover-pbr] {book_id}/{name}: normal + metgloss ({normal.size[0]}px)")
    legacy = compiled / "cover_normal.png"  # old RGB normal map nothing could bind; superseded
    if legacy.exists():
        legacy.unlink()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--book", nargs="*", default=None)
    args = ap.parse_args()
    books = args.book or sorted(p.parent.parent.name for p in (REPO_ROOT / "Books").glob("*/compiled/cover_back.png"))
    for book in books:
        build_book(book)

if __name__ == "__main__":
    main()
