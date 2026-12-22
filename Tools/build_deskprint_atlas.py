"""Rebuilds the typewriter atlas embedded in Source/Funkraum/DeskPrint.cs.

Typeface: CMU Typewriter Text (cmuntt.otf, Computer Modern Unicode, SIL Open Font License 1.1),
https://ctan.org/pkg/cm-unicode - a typewriter face with German and Cyrillic letters.

    python Tools/build_deskprint_atlas.py --font path/to/cmuntt.otf
"""
import argparse
import base64
import gzip
import re
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

# Same cell and glyph order as DeskPrint.GlyphIndex.
CELL_W, CELL_H, SIZE, BASELINE = 25, 48, 44, 36
CHARS = [chr(c) for c in range(32, 256)] + [chr(c) for c in range(0x400, 0x460)] + list("—–←→")

parser = argparse.ArgumentParser()
parser.add_argument("--font", type=Path, required=True)
parser.add_argument("--source", type=Path,
                    default=Path(__file__).resolve().parent.parent / "Source" / "Funkraum" / "DeskPrint.cs")
args = parser.parse_args()

font = ImageFont.truetype(str(args.font), SIZE)
missing = bytes(font.getmask("\uffff"))
atlas = bytearray()
for ch in CHARS:
    cell = Image.new("L", (CELL_W, CELL_H), 0)
    if ch.isprintable():
        if bytes(font.getmask(ch)) == missing:
            raise SystemExit(f"{args.font.name} has no glyph for {ch!r}")
        ImageDraw.Draw(cell).text(((CELL_W - font.getlength(ch)) / 2, BASELINE), ch, font=font, fill=255, anchor="ls")
    atlas += cell.tobytes()

data = base64.b64encode(gzip.compress(bytes(atlas), 9, mtime=0)).decode("ascii")
text = args.source.read_bytes().decode("utf-8")
text, count = re.subn(r'(AtlasData=")[^"]*(")', lambda m: m.group(1) + data + m.group(2), text)
if count != 1:
    raise SystemExit("AtlasData not found")
args.source.write_bytes(text.encode("utf-8"))
print(f"Wrote {len(CHARS)} glyphs, {len(data)} characters")
