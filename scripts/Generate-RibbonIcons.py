#!/usr/bin/env python3
"""Generate original SmoothRoute ribbon artwork. Developer-only: Pillow==11.3.0.

Run from any directory; --check verifies committed PNG pixels without writing files.
The Revit installer needs neither Python nor Pillow: the PNGs are embedded in the DLL.
"""
from __future__ import annotations

import argparse
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
DESTINATION = ROOT / "revit/SmoothRoute.Addin/Resources/Ribbon"
SCALE = 8
INK = "#203347"
TEAL = "#33D6BA"
BLUE = "#68B8FF"
GOLD = "#FFCD66"
PALE = "#E8F4FF"
GRAY = "#8AA2B8"
RED = "#FF7B82"

ART = {
    "create-route": ("CREATE\nROUTE", "Draw a new pipe, duct or conduit"),
    "extend-pipe": ("EXTEND\nPIPE", "Connect at an open pipe end"),
    "routing-3d": ("3D\nROUTING", "New run, open end or mid-run branch"),
    "labels": ("3D\nLABELS", "Add or remove element length labels"),
    "labels-on": ("LABELS\nON", "Click to hide live and saved labels"),
    "labels-off": ("LABELS\nOFF", "Click to show enabled 3D labels"),
    "system-families": ("FAMILY\nFILTER", "Family + System Type + Size"),
    "bom-trim": ("SPLIT WITH\nGAP", "Finite line; visible straights; 1 mm gap"),
    "table": ("TABLE", "Editable cells; drag columns; use in 3D, 2D or sheets"),
    "auto-dimension": ("AUTO\nDIMENSION", "Dimension MEP centerlines to grids"),
}


def artwork(key: str, size: int, *, supersample: int = SCALE) -> Image.Image:
    image = Image.new("RGBA", (size * supersample, size * supersample))
    draw = ImageDraw.Draw(image)
    factor = size * supersample / 32

    def points(values):
        return [(round(x * factor), round(y * factor)) for x, y in values]

    def line(vertices, color, width=3, border=True):
        xy = points(vertices)
        if border:
            draw.line(xy, fill=INK, width=round((width + 1.4) * factor), joint="curve")
        draw.line(xy, fill=color, width=max(1, round(width * factor)), joint="curve")
        radius = width * factor / 2
        for x, y in [xy[0], xy[-1]]:
            draw.ellipse((x - radius, y - radius, x + radius, y + radius), fill=color)

    def circle(x, y, radius, fill, outline=INK, width=1):
        draw.ellipse(((x-radius)*factor, (y-radius)*factor, (x+radius)*factor, (y+radius)*factor),
                     fill=fill, outline=outline, width=max(1, round(width*factor)))

    def polygon(vertices, fill):
        xy = points(vertices)
        draw.polygon(xy, fill=fill)
        draw.line(xy + [xy[0]], fill=INK, width=max(1, round(1.3*factor)), joint="curve")

    if key == "create-route":
        line([(5, 26), (5, 14), (17, 14), (17, 6), (27, 6)], TEAL, 4)
        for x, y in [(5, 26), (17, 14), (27, 6)]:
            circle(x, y, 2.4, PALE)
        circle(25, 25, 6, "#208B72")
        line([(22, 25), (28, 25)], PALE, 1.8, False)
        line([(25, 22), (25, 28)], PALE, 1.8, False)
    elif key == "extend-pipe":
        line([(3, 24), (14, 24)], GRAY, 6)
        line([(14, 24), (25, 24), (25, 7)], BLUE, 4)
        line([(20, 11), (25, 5), (30, 11)], TEAL, 3)
        line([(13, 20), (13, 28)], PALE, 2)
    elif key == "routing-3d":
        for edge in [[(16, 2), (29, 9), (29, 23), (16, 30), (3, 23), (3, 9), (16, 2)],
                     [(3, 9), (16, 16), (29, 9)], [(16, 16), (16, 30)]]:
            line(edge, GRAY, 1.4)
        line([(7, 21), (16, 26), (25, 21), (25, 11)], TEAL, 3.5)
        for x, y in [(7, 21), (16, 26), (25, 11)]:
            circle(x, y, 2, GOLD)
    elif key == "labels":
        line([(4, 26), (28, 26)], BLUE, 4)
        line([(4, 7), (28, 7)], GOLD, 1.6)
        line([(4, 4), (4, 10)], GOLD, 1.6)
        line([(28, 4), (28, 10)], GOLD, 1.6)
        # Compact, original continuous strokes for '123'.
        for glyph in [[(6, 14), (8, 12), (8, 21)], [(12, 12), (17, 12), (17, 16), (12, 21), (17, 21)],
                      [(21, 12), (26, 12), (26, 21), (21, 21)], [(22, 16.5), (26, 16.5)]]:
            line(glyph, PALE, 1.5)
    elif key in ("labels-on", "labels-off"):
        color = TEAL if key == "labels-on" else GRAY
        line([(2, 16), (6, 10), (12, 7), (20, 7), (26, 10), (30, 16),
              (26, 22), (20, 25), (12, 25), (6, 22), (2, 16)], color, 2.6)
        circle(16, 16, 6, PALE)
        circle(16, 16, 3, color)
        if key == "labels-off":
            line([(5, 28), (27, 4)], RED, 3.2)
        else:
            circle(26, 26, 5.2, "#208B72")
            line([(23.5, 26), (25.3, 28), (29, 23.5)], PALE, 1.5, False)
    elif key == "bom-trim":
        line([(9, 3), (9, 13)], BLUE, 5)
        line([(9, 19), (9, 29)], BLUE, 5)
        line([(23, 3), (23, 14)], GRAY, 4)
        for y in (8, 24):
            line([(3, y), (29, y)], PALE, 1.5)
        line([(2, 16), (30, 16)], RED, 2.2)
        line([(22, 29), (22, 23), (29, 23)], GRAY, 3)
        line([(6, 21), (9, 24), (14, 19)], TEAL, 2.0)
    elif key == "table":
        # A small editable grid with a draggable middle column boundary.
        for x in (4, 16, 28):
            line([(x, 4), (x, 28)], GRAY, 1.8)
        for y in (4, 16, 28):
            line([(4, y), (28, y)], GRAY, 1.8)
        line([(7, 9), (13, 9)], PALE, 1.5)
        line([(19, 9), (25, 9)], TEAL, 1.5)
        line([(7, 22), (13, 22)], GOLD, 1.5)
        line([(19, 22), (25, 22)], PALE, 1.5)
        line([(16, 2), (16, 30)], BLUE, 2.4)
    elif key == "system-families":
        polygon([(3, 4), (29, 4), (20, 15), (20, 25), (12, 29), (12, 15)], BLUE)
        line([(7, 8), (25, 8)], PALE, 1.4, False)
        polygon([(21, 19), (31, 19), (31, 31), (21, 31)], INK)
        for y in (22, 25, 28):
            line([(23, y), (29, y)], GOLD, 1.4, False)
    elif key == "auto-dimension":
        # Two grids, a pipe centerline, and an X dimension between the grids.
        for x in (7, 25):
            line([(x, 4), (x, 28)], GOLD, 1.5)
            circle(x, 4, 1.5, PALE)
        line([(3, 22), (29, 22)], GRAY, 4)
        for x in (5, 11, 17, 23):
            line([(x, 22), (min(x + 2.5, 29), 22)], PALE, 1.0, False)
        line([(7, 12), (25, 12)], BLUE, 2.0)
        polygon([(7, 12), (10, 9), (10, 15)], BLUE)
        polygon([(25, 12), (22, 9), (22, 15)], BLUE)
        line([(12, 12), (20, 12)], PALE, 3.0, False)
    else:
        raise ValueError(key)
    return image.resize((size, size), Image.Resampling.LANCZOS)


def tooltip(key: str) -> Image.Image:
    image = Image.new("RGBA", (256*SCALE, 144*SCALE), "#152637")
    icon = artwork(key, 88*SCALE, supersample=1)
    image.alpha_composite(icon, (12*SCALE, 12*SCALE))
    draw = ImageDraw.Draw(image)
    title, caption = ART[key]
    title_font = ImageFont.load_default(size=20*SCALE)
    caption_font = ImageFont.load_default(size=13*SCALE)
    draw.multiline_text((116*SCALE, 20*SCALE), title, font=title_font, fill=PALE, spacing=4*SCALE)
    # Word-wrap captions deterministically using Pillow's bundled font, not a local font path.
    rows, row = [], ""
    for word in caption.split():
        trial = (row + " " + word).strip()
        if draw.textlength(trial, font=caption_font) > 232*SCALE and row:
            rows.append(row)
            row = word
        else:
            row = trial
    rows.append(row)
    draw.multiline_text((12*SCALE, 105*SCALE), "\n".join(rows), font=caption_font, fill="#B9CEE1", spacing=3*SCALE)
    return image.resize((256, 144), Image.Resampling.LANCZOS)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    expected = {}
    for key in ART:
        for size in (16, 32):
            expected[f"{key}-{size}.png"] = artwork(key, size)
        expected[f"{key}-tooltip.png"] = tooltip(key)
    if args.check:
        actual = {p.name for p in DESTINATION.glob("*.png")}
        assert actual == set(expected), f"Missing/unexpected assets: {actual ^ set(expected)}"
        for name, image in expected.items():
            with Image.open(DESTINATION / name) as stored:
                assert stored.mode == "RGBA" and stored.size == image.size, name
                assert stored.tobytes() == image.tobytes(), f"Stale artwork: {name}"
                if "tooltip" not in name:
                    assert stored.getpixel((0, 0))[3] == 0, f"Icon lost transparency: {name}"
        assert expected["labels-on-32.png"].tobytes() != expected["labels-off-32.png"].tobytes()
        print(f"PASS: {len(expected)} ribbon assets, dimensions, RGBA pixels, deterministic source and distinct toggle states")
    else:
        DESTINATION.mkdir(parents=True, exist_ok=True)
        for name, image in expected.items():
            image.save(DESTINATION / name, optimize=True)
        print(f"Generated {len(expected)} assets in {DESTINATION.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
