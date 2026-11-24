"""Generates the application icon (AppIcon.ico) and a PNG preview.

Run: python3 tools/make_icon.py
The design is drawn at high resolution and downsampled for each icon size.
"""
import sys
from PIL import Image, ImageDraw

ACCENT = (46, 107, 122, 255)      # petrol
BAR = (246, 241, 233, 255)        # warm off-white
BAR_DIM = (246, 241, 233, 150)
MILESTONE = (224, 162, 58, 255)   # amber


def draw(size: int) -> Image.Image:
    s = 1024
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    pad = 40
    d.rounded_rectangle([pad, pad, s - pad, s - pad], radius=210, fill=ACCENT)
    h = 118
    r = h // 2
    # three staggered bars (a tiny Gantt chart)
    d.rounded_rectangle([200, 260, 600, 260 + h], radius=r, fill=BAR)
    d.rounded_rectangle([360, 453, 800, 453 + h], radius=r, fill=BAR_DIM)
    d.rounded_rectangle([360, 453, 610, 453 + h], radius=r, fill=BAR)
    d.rounded_rectangle([520, 646, 720, 646 + h], radius=r, fill=BAR)
    # milestone diamond
    cx, cy, m = 820, 646 + h // 2, 86
    d.polygon([(cx, cy - m), (cx + m, cy), (cx, cy + m), (cx - m, cy)], fill=MILESTONE)
    return img.resize((size, size), Image.LANCZOS)


def main(out_dir: str) -> None:
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    images = [draw(sz) for sz in sizes]
    images[-1].save(f"{out_dir}/AppIcon.ico", sizes=[(sz, sz) for sz in sizes], append_images=images[:-1])
    draw(256).save(f"{out_dir}/AppIcon.png")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "src/GanttStudio.App/Assets")
