from pathlib import Path
import argparse
import os
from PIL import Image, ImageDraw, ImageFont

# Expanded graphite handwriting atlas (16 cols x 12 rows, 64x64 cells = 1024x768).
# Slots 0..94:   ASCII 0x20..0x7E
# Slots 95..101: German umlauts & eszett (ÄÖÜäöüß)
# Slots 102..167: Cyrillic (А..Я, а..я, Ё, ё)
# Slots 168..171: Punctuation (№, —, –, ·)
# Slots 172..191: the other signs of the game's English, German and Russian text
CHARS = (
    "".join(chr(i) for i in range(32, 127))
    + "ÄÖÜäöüß"
    + "".join(chr(c) for c in range(0x0410, 0x0450))
    + "Ёё"
    + "№—–·"
    + "°…«»„“”‚‘’•éíçðâØ³ėń"
)

parser = argparse.ArgumentParser()
parser.add_argument(
    "--font",
    type=Path,
    default=Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts" / "segoepr.ttf",
)
parser.add_argument("--output", required=True, type=Path)
args = parser.parse_args()

font = ImageFont.truetype(str(args.font), 34)
cell, cols, rows = 64, 16, 12
atlas = Image.new("RGBA", (cols * cell, rows * cell), (0, 0, 0, 0))

for idx, ch in enumerate(CHARS):
    cx = (idx % cols) * cell
    cy = (idx // cols) * cell
    # Render each glyph onto an isolated cell image so wide strokes (like Q/R) NEVER bleed into neighbors.
    tile = Image.new("RGBA", (cell, cell), (0, 0, 0, 0))
    draw = ImageDraw.Draw(tile)
    draw.text((8, 44), ch, font=font, anchor="ls", fill=(255, 255, 255, 255), stroke_width=1)
    atlas.paste(tile, (cx, cy))

atlas.save(args.output, optimize=True)
print(f"Wrote {args.output} ({atlas.width}x{atlas.height}, {len(CHARS)} glyphs)")
