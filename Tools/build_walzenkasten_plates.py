"""Rebuilds BOTH M3 and M4 Walzenkasten brass nameplates in Tools/KriegsmarineFraktur1939.ttf.

Output (326x140 RGBA PNGs matching FunkraumControls.PlateWidth/PlateHeight):
  Models/walzenkasten-m3-plate.png  -> "WALZENKASTEN  M3" / "I–VIII · M 18311"
  Models/walzenkasten-m4-plate.png  -> "WALZENKASTEN  M4" / "I–VIII · BETA/GAMMA · UKW"

Idempotent: extracts clean horizontal brushed-brass rows from outside the engraved
vertical bands (top 0..26, bottom 112..139) of the existing plate image.

    python Tools/build_walzenkasten_plates.py
"""
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
FONT_PATH = HERE / "KriegsmarineFraktur1939.ttf"
M3_PATH = HERE.parent / "Models" / "walzenkasten-m3-plate.png"
M4_PATH = HERE.parent / "Models" / "walzenkasten-m4-plate.png"

W, H = 326, 140
SS = 4


def make_clean_brass(src_path: Path) -> Image.Image:
    src = np.array(Image.open(src_path).convert("RGBA"))
    if src.shape[1] != W or src.shape[0] != H:
        raise SystemExit(f"Unexpected plate size {src.shape[1]}x{src.shape[0]} in {src_path}")
    # Pure unengraved brushed-brass rows (outside y=30..108).
    clean_rows = np.concatenate([src[0:26], src[112:140]], axis=0)  # 54 clean rows
    out = np.empty((H, W, 4), dtype=np.uint8)
    for y in range(H):
        if y < 26 or y >= 112:
            out[y] = src[y]
        else:
            out[y] = clean_rows[(y - 26) % len(clean_rows)]
    return Image.fromarray(out, mode="RGBA")


def render_line_mask(text: str, font: ImageFont.FreeTypeFont, track_frac: float = 0.055, space_frac: float = 0.30) -> Image.Image:
    ref_bb = font.getbbox("W", anchor="ls")
    ref_top, ref_bot = ref_bb[1], ref_bb[3]
    ref_h = max(1, ref_bot - ref_top)
    track = ref_h * track_frac
    space_w = ref_h * space_frac

    glyphs = []
    total_w = 0.0
    for idx, ch in enumerate(text):
        if ch == " ":
            glyphs.append(None)
            total_w += space_w
            continue
        bb = font.getbbox(ch, anchor="ls")
        cw = max(1, bb[2] - bb[0])
        ch_img = Image.new("L", (cw + 8, ref_h + 48), 0)
        baseline_y = 24 - ref_top
        ImageDraw.Draw(ch_img).text((4 - bb[0], baseline_y), ch, font=font, fill=255, anchor="ls")
        tbb = ch_img.getbbox()
        if not tbb:
            glyphs.append(None)
            total_w += space_w
            continue
        cropped = ch_img.crop((tbb[0], 0, tbb[2], ch_img.height))
        glyphs.append(cropped)
        total_w += cropped.width
        if idx < len(text) - 1 and text[idx + 1] != " ":
            total_w += track

    canvas = Image.new("L", (max(1, int(round(total_w)) + 4), ref_h + 48), 0)
    x = 2.0
    for idx, g_img in enumerate(glyphs):
        if g_img is None:
            x += space_w
            continue
        canvas.paste(g_img, (int(round(x)), 0), g_img)
        x += g_img.width
        if idx < len(text) - 1 and text[idx + 1] != " ":
            x += track
    bb = canvas.getbbox()
    return canvas.crop(bb) if bb else canvas


def stamp_engraving(base: Image.Image, text: str, cap_top: int, cap_h: int, max_w: int, track_frac: float, space_frac: float) -> Image.Image:
    work = base.resize((W * SS, H * SS), Image.LANCZOS)
    font = ImageFont.truetype(str(FONT_PATH), 140)
    mask = render_line_mask(text, font, track_frac=track_frac, space_frac=space_frac)
    scale = min((cap_h * SS) / mask.height, (max_w * SS) / mask.width)
    nw = max(1, int(round(mask.width * scale)))
    nh = max(1, int(round(mask.height * scale)))
    mask_r = mask.resize((nw, nh), Image.LANCZOS)

    ox = (W * SS - nw) // 2
    oy = cap_top * SS + (cap_h * SS - nh) // 2

    # Subtle engraved bottom-right brass highlight (#c8a566 @ ~28% alpha)
    hi_alpha = mask_r.point(lambda a: int(a * 0.28))
    hi = Image.new("RGBA", (nw, nh), (200, 165, 102, 255))
    work.paste(hi, (ox + SS, oy + SS), hi_alpha)

    # Deep engraved ink (#161009)
    ink = Image.new("RGBA", (nw, nh), (22, 16, 9, 255))
    work.paste(ink, (ox, oy), mask_r)
    return work.resize((W, H), Image.LANCZOS)


def build_plate(clean_brass: Image.Image, line1: str, line2: str, line2_h: int, out_path: Path) -> None:
    plate = stamp_engraving(clean_brass, line1, cap_top=36, cap_h=22, max_w=286, track_frac=0.06, space_frac=0.34)
    plate = stamp_engraving(plate, line2, cap_top=85, cap_h=line2_h, max_w=292, track_frac=0.045, space_frac=0.28)
    plate.save(out_path, format="PNG")
    print(f"Saved {out_path} ({plate.size[0]}x{plate.size[1]} {plate.mode})")


def main() -> None:
    if not FONT_PATH.exists():
        raise SystemExit(f"Font not found: {FONT_PATH}")
    clean = make_clean_brass(M3_PATH)
    build_plate(clean, "WALZENKASTEN  M3", "I\u2013VIII \u00b7 M 18311", 13, M3_PATH)
    build_plate(clean, "WALZENKASTEN  M4", "I\u2013VIII \u00b7 BETA/GAMMA \u00b7 UKW", 12, M4_PATH)


if __name__ == "__main__":
    main()
