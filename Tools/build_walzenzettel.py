"""Rebuilds Models/Walzenzettel.png (512x256 RGBA) with Tools/KriegsmarineFraktur1939.ttf.

Preserves the exact aged paper stock, double outer frame, and horizontal divider lines.
Idempotent: restores the three label zones from untouched paper bands on the right side.

    python Tools/build_walzenzettel.py
"""
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
FONT_PATH = HERE / "KriegsmarineFraktur1939.ttf"
IMG_PATH = HERE.parent / "Models" / "Walzenzettel.png"

W, H = 512, 256
SS = 4


def patch_from_right(arr: np.ndarray, x0: int, x1: int, y0: int, y1: int, src_x0: int, src_x1: int) -> None:
    """Fill arr[y0:y1, x0:x1] by tiling/mirroring clean paper texture from arr[y0:y1, src_x0:src_x1]."""
    sample = arr[y0:y1, src_x0:src_x1]
    mirrored = np.concatenate([sample, sample[:, ::-1]], axis=1)
    sw = mirrored.shape[1]
    tw = x1 - x0
    reps = (tw + sw - 1) // sw
    tiled = np.tile(mirrored, (1, reps, 1))[:, :tw]
    arr[y0:y1, x0:x1] = tiled


def draw_left_label(img: Image.Image, text: str, left_x: int, center_y: int, target_h: int, max_w: int) -> Image.Image:
    work = img.resize((W * SS, H * SS), Image.LANCZOS)
    font = ImageFont.truetype(str(FONT_PATH), 140)
    tmp = Image.new("L", (2400, 260), 0)
    ImageDraw.Draw(tmp).text((20, 180), text, font=font, fill=255, anchor="ls")
    bb = tmp.getbbox()
    mask = tmp.crop(bb)
    scale = min((target_h * SS) / mask.height, (max_w * SS) / mask.width)
    nw = max(1, int(round(mask.width * scale)))
    nh = max(1, int(round(mask.height * scale)))
    mask_r = mask.resize((nw, nh), Image.LANCZOS)
    oy = center_y * SS - nh // 2
    ink = Image.new("RGBA", (nw, nh), (39, 31, 20, 255))  # #271f14
    work.paste(ink, (left_x * SS, oy), mask_r)
    return work.resize((W, H), Image.LANCZOS)


def main() -> None:
    if not FONT_PATH.exists():
        raise SystemExit(f"Font not found: {FONT_PATH}")
    arr = np.array(Image.open(IMG_PATH).convert("RGBA"))
    if arr.shape[1] != W or arr.shape[0] != H:
        raise SystemExit(f"Unexpected Walzenzettel size {arr.shape[1]}x{arr.shape[0]}")

    # Erase previous text zones using untouched paper from the same horizontal bands.
    patch_from_right(arr, 22, 336, 22, 75, 345, 488)   # WALZENLAGE band
    patch_from_right(arr, 22, 118, 86, 146, 132, 488)  # SOLL band
    patch_from_right(arr, 22, 118, 156, 232, 132, 488) # IST band

    img = Image.fromarray(arr, mode="RGBA")
    img = draw_left_label(img, "WALZENLAGE", left_x=28, center_y=49, target_h=30, max_w=310)
    # Match EnigmaDeskMarkings.StepStamp middle Y coordinates: 111 (SOLL) and 187 (IST), left of x=122.
    img = draw_left_label(img, "SOLL", left_x=28, center_y=111, target_h=20, max_w=82)
    img = draw_left_label(img, "IST", left_x=28, center_y=187, target_h=20, max_w=78)

    img.save(IMG_PATH, format="PNG")
    print(f"Saved {IMG_PATH} ({img.size[0]}x{img.size[1]} {img.mode})")


if __name__ == "__main__":
    main()
