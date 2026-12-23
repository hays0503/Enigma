"""Rebuilds the Fraktur print atlas embedded in Source/Funkraum/DeskPrint.cs.

Typeface: KriegsmarineFraktur1939.ttf (Tools/KriegsmarineFraktur1939.ttf).
Falls back to Georgia only for unused Latin-1 / Cyrillic-extension slots absent
from KriegsmarineFraktur1939.ttf so the 324-glyph index table in DeskPrint.GlyphIndex
stays unchanged.

    python Tools/build_deskprint_atlas.py
"""
import argparse
import base64
import gzip
import re
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

# Same cell and glyph order as DeskPrint.GlyphIndex.
CELL_W, CELL_H, SIZE, BASELINE = 25, 48, 34, 35
CHARS = [chr(c) for c in range(32, 256)] + [chr(c) for c in range(0x400, 0x460)] + list("—–←→")

CORE_REQUIRED = (
    [chr(c) for c in range(ord("A"), ord("Z") + 1)]
    + [chr(c) for c in range(ord("a"), ord("z") + 1)]
    + [chr(c) for c in range(ord("0"), ord("9") + 1)]
    + [chr(c) for c in range(0x410, 0x450)]
    + list("ЁёÄÖÜäöüßÉé—–←→·.,:;!?/()+-=<>'\"«»°")
)

HERE = Path(__file__).resolve().parent
parser = argparse.ArgumentParser()
parser.add_argument("--font", type=Path, default=HERE / "KriegsmarineFraktur1939.ttf")
parser.add_argument("--fallback", type=Path, default=Path("C:/Windows/Fonts/georgia.ttf"))
parser.add_argument("--source", type=Path, default=HERE.parent / "Source" / "Funkraum" / "DeskPrint.cs")
args = parser.parse_args()

font = ImageFont.truetype(str(args.font), SIZE)
fallback_font = ImageFont.truetype(str(args.fallback), SIZE - 2)
missing_main = bytes(font.getmask("\uffff"))
missing_fb = bytes(fallback_font.getmask("\uffff"))

# Never allow silent fallback for any core German / Russian / punctuation glyph.
missing_core = [ch for ch in CORE_REQUIRED if bytes(font.getmask(ch)) == missing_main]
if missing_core:
    raise SystemExit(f"{args.font.name} is missing required core glyphs: {''.join(missing_core)}")

atlas = bytearray()
used_fallback = []
compressed_glyphs = []
max_w = CELL_W - 2  # 23 px: keep 1 px side breathing room inside 25 px cell

for ch in CHARS:
    cell = Image.new("L", (CELL_W, CELL_H), 0)
    if ch.isprintable() and ch != " ":
        active_font = font
        if bytes(font.getmask(ch)) == missing_main:
            if bytes(fallback_font.getmask(ch)) == missing_fb:
                atlas += cell.tobytes()
                continue
            active_font = fallback_font
            used_fallback.append(ch)
        tmp = Image.new("L", (64, CELL_H), 0)
        ImageDraw.Draw(tmp).text((16, BASELINE), ch, font=active_font, fill=255, anchor="ls")
        bb = tmp.getbbox()
        if bb:
            x0, _, x1, _ = bb
            gw = x1 - x0
            if gw <= max_w:
                cropped = tmp.crop((x0, 0, x1, CELL_H))
                cell.paste(cropped, ((CELL_W - gw) // 2, 0))
            else:
                # Compress horizontally only so vertical baseline alignment stays exact.
                cropped = tmp.crop((x0, 0, x1, CELL_H)).resize((max_w, CELL_H), Image.LANCZOS)
                cell.paste(cropped, (1, 0))
                compressed_glyphs.append((ch, gw))
    atlas += cell.tobytes()

data = base64.b64encode(gzip.compress(bytes(atlas), 9, mtime=0)).decode("ascii")
text = args.source.read_bytes().decode("utf-8")
text, count = re.subn(r'(AtlasData=")[^"]*(")', lambda m: m.group(1) + data + m.group(2), text)
if count != 1:
    raise SystemExit("AtlasData not found")
args.source.write_bytes(text.encode("utf-8"))
print(f"Wrote {len(CHARS)} glyphs, {len(data)} chars; compressed={len(compressed_glyphs)} {compressed_glyphs[:12]}")
print(f"Fallback ({len(used_fallback)} non-core slots): {''.join(used_fallback)}")
