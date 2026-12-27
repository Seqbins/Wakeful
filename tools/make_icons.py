#!/usr/bin/env python3
"""Generates Wakeful's icons (src/Wakeful/Assets/*.ico) and the README's logos and a preview PNG.

Original artwork drawn from simple shapes: a cup that is full (with steam) when Wakeful is
active and empty when it is inactive. Each state comes in two variants:

  *-dark.ico   light strokes, for a dark taskbar
  *-light.ico  dark strokes, for a light taskbar

Usage:  python3 tools/make_icons.py      (needs Pillow: pip install pillow)
"""
import math
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "src" / "Wakeful" / "Assets"
DOCS = ROOT / "docs" / "images"

ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
SUPERSAMPLE = 8

PALETTES = {
    # taskbar theme -> stroke color, coffee color, steam color
    "dark": ((245, 245, 245, 255), (214, 150, 86, 255), (245, 245, 245, 230)),
    "light": ((32, 32, 32, 255), (140, 86, 40, 255), (32, 32, 32, 220)),
}


def draw_cup(size, stroke, coffee, steam, full, cup_body=None):
    """Draws the cup on a 256-unit grid, rendered at size * SUPERSAMPLE and scaled down."""
    big = size * SUPERSAMPLE
    s = big / 256.0
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    # Keep strokes at least ~1.6 px wide in the final image so 16 px icons stay legible.
    w = max(1.6 * 256 / size, 20) * s

    def box(x0, y0, x1, y1):
        return [x0 * s, y0 * s, x1 * s, y1 * s]

    cup = box(36, 100, 188, 222)          # cup body
    handle = box(160, 120, 236, 192)      # handle ring, partly hidden by the body

    # Handle first, so the body covers its inner half.
    d.ellipse(handle, outline=stroke, width=round(w))

    if cup_body is not None:
        d.rounded_rectangle(cup, radius=34 * s, fill=cup_body)
    else:
        # Clear the area under the body so the handle does not show through an empty cup.
        d.rounded_rectangle(cup, radius=34 * s, fill=(0, 0, 0, 0))

    if full:
        inset = w * 0.95
        coffee_box = [cup[0] + inset, cup[1] + inset + 6 * s, cup[2] - inset, cup[3] - inset]
        d.rounded_rectangle(coffee_box, radius=26 * s, fill=coffee)

    d.rounded_rectangle(cup, radius=34 * s, outline=stroke, width=round(w))

    # Saucer
    d.rounded_rectangle(box(14, 230, 222, 230 + 22), radius=11 * s, fill=stroke)

    if full:
        # Two wavy wisps of steam.
        for x0 in (82, 140):
            pts = []
            for i in range(41):
                t = i / 40
                y = 84 - t * 76
                x = x0 + math.sin(t * math.pi * 2) * 12
                pts.append((x * s, y * s))
            d.line(pts, fill=steam, width=round(w * 0.9), joint="curve")
            r = w * 0.45
            for px, py in (pts[0], pts[-1]):
                d.ellipse([px - r, py - r, px + r, py + r], fill=steam)

    return img.resize((size, size), Image.LANCZOS)


def save_ico(path, frames):
    frames = sorted(frames, key=lambda im: im.width, reverse=True)
    frames[0].save(path, format="ICO", sizes=[(f.width, f.height) for f in frames],
                   append_images=frames[1:])


def main():
    ASSETS.mkdir(parents=True, exist_ok=True)
    DOCS.mkdir(parents=True, exist_ok=True)
    previews = []

    for theme, (stroke, coffee, steam) in PALETTES.items():
        for state, full in (("active", True), ("inactive", False)):
            frames = [draw_cup(n, stroke, coffee, steam, full) for n in ICO_SIZES]
            save_ico(ASSETS / f"cup-{state}-{theme}.ico", frames)
            previews.append((theme, frames))

    # Application icon: full cup with a white body, readable on any background.
    stroke, coffee, steam = PALETTES["light"]
    app_frames = [draw_cup(n, stroke, coffee, steam, True, cup_body=(255, 255, 255, 255)) for n in ICO_SIZES]
    save_ico(ASSETS / "wakeful.ico", app_frames)

    # Preview: each variant at 16, 24, 32 and 64 px on its taskbar color.
    shown = [16, 24, 32, 64]
    cell = 80
    sheet = Image.new("RGBA", (cell * len(shown) * 2, cell * 2), (0, 0, 0, 0))
    bg = {"dark": (32, 32, 32, 255), "light": (243, 243, 243, 255)}
    for idx, (theme, frames) in enumerate(previews):
        row, col_group = idx % 2, idx // 2
        by_size = {f.width: f for f in frames}
        for j, n in enumerate(shown):
            x = (col_group * len(shown) + j) * cell
            y = row * cell
            tile = Image.new("RGBA", (cell, cell), bg[theme])
            tile.alpha_composite(by_size[n], ((cell - n) // 2, (cell - n) // 2))
            sheet.paste(tile, (x, y))
    sheet.save(DOCS / "icons-preview.png")

    # README logos: the application icon, and the light-stroked cup for GitHub's dark mode.
    app_frames[-1].resize((128, 128), Image.LANCZOS).save(DOCS / "wakeful-logo.png")
    dark_logo = draw_cup(ICO_SIZES[-1], *PALETTES["dark"], full=True)
    dark_logo.resize((128, 128), Image.LANCZOS).save(DOCS / "wakeful-logo-dark.png")
    print("Icons written to", ASSETS)


if __name__ == "__main__":
    main()
