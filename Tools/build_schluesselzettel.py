"""Rebuilds printed labels on Models/Schluesselzettel.png (1536x2176 RGB) in Fraktur.

Preserves exact image dimensions, aged paper texture, borders, rules, and table grid so
CipherSheet3D.cs graphite coordinates stay aligned. Leaves Models/Schluesselzettel-Graphite.png
(handwritten pencil) completely untouched.

    python Tools/build_schluesselzettel.py
"""
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
FONT_PATH = HERE / "KriegsmarineFraktur1939.ttf"
IMG_PATH = HERE.parent / "Models" / "Schluesselzettel.png"

W, H = 1536, 2176
SS = 2


def fill_with_patch(arr: np.ndarray, x0: int, y0: int, x1: int, y1: int, sample: np.ndarray, seed: int = 0) -> None:
    """Tile a mirrored clean background sample into arr[y0:y1, x0:x1] with slight random offset."""
    sh, sw, _ = sample.shape
    tw, th = x1 - x0, y1 - y0
    rng = np.random.default_rng(seed)
    ox = int(rng.integers(0, max(1, sw)))
    oy = int(rng.integers(0, max(1, sh)))
    mir_x = np.concatenate([sample, sample[:, ::-1]], axis=1)
    mir = np.concatenate([mir_x, mir_x[::-1, :]], axis=0)
    mh, mw, _ = mir.shape
    rolled = np.roll(np.roll(mir, -oy, axis=0), -ox, axis=1)
    rx = (tw + mw - 1) // mw
    ry = (th + mh - 1) // mh
    tiled = np.tile(rolled, (ry, rx, 1))[:th, :tw]
    arr[y0:y1, x0:x1] = tiled


def draw_text(img: Image.Image, text: str, x: int, y: int, size: int, color, align: str = "la", max_w: int = 0) -> None:
    """Draw Fraktur text at (x, y) using tight supersampled mask for crisp rendering.

    align:
      'la' - left, top
      'ra' - right, top
      'ma' - center X, top
      'mm' - center X, center Y
    """
    font = ImageFont.truetype(str(FONT_PATH), size * SS)
    tmp = Image.new("L", (max(2000, size * SS * max(1, len(text)) + 100), size * SS * 3), 0)
    ImageDraw.Draw(tmp).text((40, size * SS * 2), text, font=font, fill=255, anchor="ls")
    bb = tmp.getbbox()
    if not bb:
        return
    mask = tmp.crop(bb)
    nw = max(1, mask.width // SS)
    nh = max(1, mask.height // SS)
    if max_w > 0 and nw > max_w:
        scale = max_w / nw
        nw = max(1, int(round(nw * scale)))
        nh = max(1, int(round(nh * scale)))
    mask_r = mask.resize((nw, nh), Image.LANCZOS)

    if align == "la":
        ox, oy = x, y
    elif align == "ra":
        ox, oy = x - nw, y
    elif align == "ma":
        ox, oy = x - nw // 2, y
    elif align == "mm":
        ox, oy = x - nw // 2, y - nh // 2
    else:
        raise ValueError(f"Unknown align: {align}")

    ink = Image.new("RGB", (nw, nh), color)
    img.paste(ink, (ox, oy), mask_r)


def detect_row_lines(gray: np.ndarray) -> list:
    """Return list of (line_start, line_end) for the 41 horizontal table lines."""
    ys = [y for y in range(178, 2070) if gray[y, 440:1475].mean() < 155]
    groups = []
    for y in ys:
        if not groups or y > groups[-1][-1] + 2:
            groups.append([y])
        else:
            groups[-1].append(y)
    return [(g[0], g[-1]) for g in groups]


def main() -> None:
    if not FONT_PATH.exists():
        raise SystemExit(f"Font not found: {FONT_PATH}")
    arr = np.array(Image.open(IMG_PATH).convert("RGB"))
    if arr.shape[1] != W or arr.shape[0] != H:
        raise SystemExit(f"Unexpected Schluesselzettel size {arr.shape[1]}x{arr.shape[0]}")

    gray = arr.mean(axis=2)
    row_lines = detect_row_lines(gray)
    if len(row_lines) != 41:
        raise SystemExit(f"Expected 41 horizontal table lines, found {len(row_lines)}")

    # Clean aged-paper sample (spotless region below left footer) and clean terracotta header patch.
    paper_sample = arr[1600:2000, 85:375].copy()
    terracotta_sample = arr[126:176, 496:520].copy()

    # Erase only printed text interiors, preserving all border/grid/rule pixels.
    fill_with_patch(arr, 72, 48, 395, 162, paper_sample, seed=1)       # Title + subtitle
    fill_with_patch(arr, 1365, 72, 1475, 108, paper_sample, seed=2)    # UBOAT top right
    fill_with_patch(arr, 88, 209, 374, 245, paper_sample, seed=3)      # Uhrzeitgruppe
    fill_with_patch(arr, 88, 305, 374, 342, paper_sample, seed=4)      # Gruppenzahl
    fill_with_patch(arr, 88, 402, 374, 438, paper_sample, seed=5)      # Datum
    fill_with_patch(arr, 80, 545, 374, 595, paper_sample, seed=6)      # Spruchschlüssel
    fill_with_patch(arr, 80, 695, 374, 742, paper_sample, seed=7)      # Bemerkungen
    fill_with_patch(arr, 78, 1312, 374, 1392, paper_sample, seed=8)    # Left footer
    fill_with_patch(arr, 496, 126, 735, 177, terracotta_sample, seed=9)# Funkgruppen
    fill_with_patch(arr, 745, 126, 971, 177, paper_sample, seed=10)    # Buchgruppen
    fill_with_patch(arr, 982, 126, 1474, 177, paper_sample, seed=11)   # Bedeutung

    # Erase row numbers 1..40 inside col 0 (x=437..486, between horizontal lines).
    for r in range(40):
        ry0 = row_lines[r][1] + 2
        ry1 = row_lines[r + 1][0] - 1
        fill_with_patch(arr, 437, ry0, 486, ry1, paper_sample, seed=100 + r)

    img = Image.fromarray(arr, mode="RGB")

    ink_dark = (38, 30, 20)     # #261e14
    ink_sub = (58, 47, 33)      # #3a2f21
    ink_mark = (79, 65, 48)     # #4f4130
    ink_foot = (88, 73, 55)     # #584937
    ink_hdr = (31, 23, 16)      # #1f1710
    ink_num = (51, 41, 30)      # #33291e

    # Top-left title & subtitle
    draw_text(img, "Schl\u00fcsselzettel", 80, 58, 46, ink_dark, align="la", max_w=308)
    draw_text(img, "Verfahren M Allgemein", 80, 118, 24, ink_sub, align="la", max_w=308)
    # Top-right mark
    draw_text(img, "UBOAT", 1456, 82, 18, ink_mark, align="ra", max_w=96)

    # Left metadata boxes (top 34 px of each box, leaving room for handwritten pencil entries below)
    draw_text(img, "Uhrzeitgruppe", 231, 214, 25, ink_dark, align="ma", max_w=265)
    draw_text(img, "Gruppenzahl", 231, 311, 25, ink_dark, align="ma", max_w=265)
    draw_text(img, "Datum", 231, 408, 25, ink_dark, align="ma", max_w=265)

    # Left section headings
    draw_text(img, "Spruchschl\u00fcssel", 82, 554, 30, ink_dark, align="la", max_w=285)
    draw_text(img, "Bemerkungen", 82, 702, 27, ink_dark, align="la", max_w=285)

    # Left footer
    draw_text(img, "Nach Funkaufnahme", 83, 1322, 21, ink_foot, align="la", max_w=280)
    draw_text(img, "M. Dv. 32/1 \u00b7 1940", 83, 1354, 21, ink_foot, align="la", max_w=280)

    # Table headers
    draw_text(img, "Funkgruppen", 615, 151, 31, ink_hdr, align="mm", max_w=220)
    draw_text(img, "Buchgruppen", 858, 151, 31, (36, 28, 19), align="mm", max_w=212)
    draw_text(img, "Bedeutung", 1228, 151, 31, (36, 28, 19), align="mm", max_w=460)

    # Row numbers 1..40
    for r in range(40):
        ry0 = row_lines[r][1] + 2
        ry1 = row_lines[r + 1][0] - 1
        cy = (ry0 + ry1) // 2
        draw_text(img, str(r + 1), 461, cy, 25, ink_num, align="mm", max_w=42)

    img.save(IMG_PATH, format="PNG")
    print(f"Saved {IMG_PATH} ({img.size[0]}x{img.size[1]} {img.mode})")


if __name__ == "__main__":
    main()
