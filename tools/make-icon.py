#!/usr/bin/env python3
"""Draws Paddock's icon and writes assets/paddock.ico (and a PNG preview).

The icon is a fence — three posts and two rails — on a rounded blue tile,
the same glyph the tray icon has always had. Every size is drawn on its own
(not scaled down from the largest), with heavier strokes at small sizes so
16x16 in the tray still reads as a fence.

    python3 tools/make-icon.py            # needs Pillow

Re-run after changing the design, and commit the result.
"""
from pathlib import Path

from PIL import Image, ImageDraw

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
TOP = (52, 160, 255)      # lighter accent
BOTTOM = (10, 108, 224)   # deeper accent
SS = 8                    # supersampling factor


def draw(size: int) -> Image.Image:
    s = size * SS
    u = s / 32.0  # the design is laid out on a 32-unit grid

    # Rounded tile with a soft top-to-bottom gradient.
    gradient = Image.new("RGBA", (s, s))
    px = gradient.load()
    for y in range(s):
        t = y / (s - 1)
        colour = tuple(round(TOP[i] + (BOTTOM[i] - TOP[i]) * t) for i in range(3)) + (255,)
        for x in range(s):
            px[x, y] = colour

    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, s - 1, s - 1), radius=round(7.2 * u), fill=255)
    tile = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    tile.paste(gradient, (0, 0), mask)

    # Small sizes get proportionally heavier strokes.
    small = size <= 24
    post = (3.3 if small else 2.7) * u
    rail = (2.3 if small else 1.9) * u

    fence = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(fence)

    def bar(x0, y0, x1, y1, alpha):
        r = min(x1 - x0, y1 - y0) / 2
        d.rounded_rectangle((x0, y0, x1, y1), radius=r, fill=(255, 255, 255, alpha))

    # Rails first, slightly see-through, so the posts sit in front of them.
    for y in (13.0, 19.6):
        bar(5.6 * u, y * u - rail / 2, 26.4 * u, y * u + rail / 2, 205)

    for x in (9.0, 16.0, 23.0):
        bar(x * u - post / 2, 7.4 * u, x * u + post / 2, 24.6 * u, 255)

    tile.alpha_composite(fence)
    return tile.resize((size, size), Image.LANCZOS)


def main() -> None:
    assets = Path(__file__).resolve().parent.parent / "assets"
    assets.mkdir(exist_ok=True)

    images = {size: draw(size) for size in SIZES}
    largest = images[256]
    largest.save(
        assets / "paddock.ico",
        format="ICO",
        sizes=[(size, size) for size in SIZES],
        append_images=[images[size] for size in SIZES if size != 256],
    )
    largest.save(assets / "paddock.png")
    print(f"Wrote {assets / 'paddock.ico'} ({', '.join(str(s) for s in SIZES)} px) and paddock.png")


if __name__ == "__main__":
    main()
