"""Rebuilds Models/walzenkasten-labels.png using Tools/KriegsmarineFraktur1939.ttf.

Four columns by three rows (1280x312 RGBA, 320x104 tiles), top-left first,
in NavalRotorType then NavalReflectorType order (matches EnigmaDeskMarkings.LabelWheelBox).

    python Tools/build_walzenkasten_labels.py
"""
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
FONT_PATH = HERE / "KriegsmarineFraktur1939.ttf"
OUT_PATH = HERE.parent / "Models" / "walzenkasten-labels.png"

LABELS = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "BETA", "GAMMA", "UKW B", "UKW C"]
TILE_W, TILE_H = 320, 104
SS = 4  # 4x supersampling for crisp Fraktur strokes


def vertical_gradient(w: int, h: int, top_rgb, bot_rgb, grain: float = 0.0, seed: int = 0) -> np.ndarray:
    t = np.linspace(0.0, 1.0, h, dtype=np.float32)[:, None, None]
    top = np.array(top_rgb, dtype=np.float32)[None, None, :]
    bot = np.array(bot_rgb, dtype=np.float32)[None, None, :]
    arr = np.broadcast_to(top * (1.0 - t) + bot * t, (h, w, 3)).copy()
    if grain > 0.0:
        rng = np.random.default_rng(seed)
        row_noise = rng.normal(0.0, grain, (h, 1, 1)).astype(np.float32)
        fine_noise = rng.normal(0.0, grain * 0.35, (h, w, 1)).astype(np.float32)
        arr += row_noise + fine_noise
    return np.clip(arr, 0, 255).astype(np.uint8)


def render_word_mask(text: str, font: ImageFont.FreeTypeFont, track_frac: float, space_frac: float) -> Image.Image:
    """Render text glyph-by-glyph using tight visible contours (ignoring side bearings)."""
    glyphs = []
    # Reference cap height from 'I' / 'B' so all characters keep uniform baseline.
    ref_bb = font.getbbox("B", anchor="ls")
    ref_top = ref_bb[1]
    ref_bot = ref_bb[3]
    ref_h = max(1, ref_bot - ref_top)
    track = ref_h * track_frac
    space_w = ref_h * space_frac

    total_w = 0.0
    for idx, ch in enumerate(text):
        if ch == " ":
            glyphs.append(None)
            total_w += space_w
            continue
        bb = font.getbbox(ch, anchor="ls")
        cw = bb[2] - bb[0]
        ch_img = Image.new("L", (cw + 8, ref_h + 40), 0)
        d = ImageDraw.Draw(ch_img)
        baseline_y = 20 - ref_top
        d.text((4 - bb[0], baseline_y), ch, font=font, fill=255, anchor="ls")
        tbb = ch_img.getbbox()
        cropped = ch_img.crop((tbb[0], 0, tbb[2], ch_img.height))
        glyphs.append((cropped, tbb[1], tbb[3]))
        total_w += cropped.width
        if idx < len(text) - 1 and text[idx + 1] != " ":
            total_w += track

    w = max(1, int(round(total_w)) + 4)
    h = ref_h + 40
    canvas = Image.new("L", (w, h), 0)
    x = 2.0
    for idx, item in enumerate(glyphs):
        if item is None:
            x += space_w
            continue
        g_img, _, _ = item
        canvas.paste(g_img, (int(round(x)), 0), g_img)
        x += g_img.width
        if idx < len(text) - 1 and text[idx + 1] != " ":
            x += track
    bb = canvas.getbbox()
    return canvas.crop(bb) if bb else canvas


def build_tile(label: str, idx: int) -> Image.Image:
    W, H = TILE_W * SS, TILE_H * SS
    arr = np.full((H, W, 3), (74, 49, 23), dtype=np.uint8)  # outer dark brass bezel (#4a3117)

    # Brushed-brass rim (inset 2 px -> 4 px thick)
    rim = vertical_gradient(W - 4 * SS, H - 4 * SS, (242, 210, 148), (143, 94, 42), grain=4.0, seed=100 + idx)
    arr[2 * SS : H - 2 * SS, 2 * SS : W - 2 * SS] = rim

    # Warm cream/ivory enamel interior (inset 6 px)
    enamel = vertical_gradient(W - 12 * SS, H - 12 * SS, (251, 240, 212), (233, 211, 166), grain=1.2, seed=200 + idx)
    arr[6 * SS : H - 6 * SS, 6 * SS : W - 6 * SS] = enamel

    tile = Image.fromarray(arr, mode="RGB").convert("RGBA")
    draw = ImageDraw.Draw(tile)
    # Crisp inset bronze hairline frame (#5c4123, 2 px)
    draw.rectangle([6 * SS, 6 * SS, W - 6 * SS - 1, H - 6 * SS - 1], outline=(92, 65, 35, 255), width=2 * SS)
    # Subtle outer bevel highlight on top/left rim
    draw.line([2 * SS, 2 * SS, W - 3 * SS, 2 * SS], fill=(255, 232, 182, 140), width=SS)

    is_roman = idx < 8
    font = ImageFont.truetype(str(FONT_PATH), 180 if is_roman else 160)
    mask = render_word_mask(label, font, track_frac=0.12 if is_roman else 0.08, space_frac=0.34)

    target_h = (66 if is_roman else 62) * SS
    max_w = (274 if is_roman else 282) * SS
    scale = min(target_h / mask.height, max_w / mask.width)
    nw = max(1, int(round(mask.width * scale)))
    nh = max(1, int(round(mask.height * scale)))
    mask_resized = mask.resize((nw, nh), Image.LANCZOS)

    # Optically center inside enamel interior (6..314, 6..98)
    ox = (W - nw) // 2
    oy = (H - nh) // 2 + (1 * SS)
    ink_layer = Image.new("RGBA", (nw, nh), (29, 22, 15, 255))  # #1d160f
    tile.paste(ink_layer, (ox, oy), mask_resized)

    return tile.resize((TILE_W, TILE_H), Image.LANCZOS)


def main() -> None:
    if not FONT_PATH.exists():
        raise SystemExit(f"Font not found: {FONT_PATH}")
    sheet = Image.new("RGBA", (TILE_W * 4, TILE_H * 3), (74, 49, 23, 255))
    for i, label in enumerate(LABELS):
        col, row = i % 4, i // 4
        tile = build_tile(label, i)
        sheet.paste(tile, (col * TILE_W, row * TILE_H))
    sheet.save(OUT_PATH, format="PNG")
    print(f"Saved {OUT_PATH} ({sheet.size[0]}x{sheet.size[1]} {sheet.mode})")


if __name__ == "__main__":
    main()
