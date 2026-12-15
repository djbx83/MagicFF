"""Draws the MagicFF icon: a blue rounded square, a white play sign and a small sparkle.

Writes src/MagicFF.App/Assets/magicff.ico (16-256 px) and magicff-256.png.
Run from the repository root:  python tools/make_icon.py   (needs Pillow)
"""

import math
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw

SUPER = 1024  # drawn large, then scaled down: smooth edges at every size
TOP_LEFT = (76, 194, 255)  # #4CC2FF, as the sidebar mark
BOTTOM_RIGHT = (47, 111, 235)  # #2F6FEB
ASSETS = Path(__file__).resolve().parent.parent / "src" / "MagicFF.App" / "Assets"


def diagonal_gradient(size):
    """Top-left colour to bottom-right colour."""
    ramp = Image.linear_gradient("L").resize((size, size))  # black at the top, white at the bottom
    mask = ImageChops.add(ramp, ramp.rotate(90), scale=2)  # mean of the vertical and horizontal ramps
    return Image.composite(Image.new("RGB", (size, size), BOTTOM_RIGHT), Image.new("RGB", (size, size), TOP_LEFT), mask)


def sparkle(cx, cy, outer, inner):
    """A four-pointed star."""
    points = []
    for i in range(8):
        r = outer if i % 2 == 0 else inner
        a = math.pi / 2 * (i / 2) - math.pi / 2
        points.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return points


def draw(with_sparkle):
    s = SUPER
    margin = s * 0.04
    shape = Image.new("L", (s, s), 0)
    ImageDraw.Draw(shape).rounded_rectangle([margin, margin, s - margin, s - margin], radius=s * 0.22, fill=255)

    icon = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    icon.paste(diagonal_gradient(s), (0, 0), shape)

    marks = ImageDraw.Draw(icon)
    # Play sign, nudged right so it looks centred; round corners from a thick outline drawn with round joins.
    left, right, top, bottom = s * 0.36, s * 0.70, s * 0.30, s * 0.70
    triangle = [(left, top), (right, (top + bottom) / 2), (left, bottom)]
    marks.polygon(triangle, fill="white")
    marks.line(triangle + [triangle[0]], fill="white", width=int(s * 0.06), joint="curve")
    for x, y in triangle:  # round the three tips
        r = s * 0.03
        marks.ellipse([x - r, y - r, x + r, y + r], fill="white")

    if with_sparkle:
        marks.polygon(sparkle(s * 0.75, s * 0.27, s * 0.11, s * 0.028), fill="white")
        marks.polygon(sparkle(s * 0.83, s * 0.43, s * 0.05, s * 0.013), fill=(255, 255, 255, 220))
    return icon


def main():
    detailed = draw(with_sparkle=True)
    simple = draw(with_sparkle=False)  # at 16-24 px the sparkle is only noise
    sizes = [16, 24, 32, 48, 64, 128, 256]
    frames = [(simple if n <= 24 else detailed).resize((n, n), Image.LANCZOS) for n in sizes]

    ASSETS.mkdir(parents=True, exist_ok=True)
    frames[-1].save(ASSETS / "magicff.ico", format="ICO", sizes=[(n, n) for n in sizes], append_images=frames[:-1])
    frames[-1].save(ASSETS / "magicff-256.png")
    print("written:", ASSETS / "magicff.ico", ASSETS / "magicff-256.png")


if __name__ == "__main__":
    main()
