# -*- coding: utf-8 -*-
"""测量 raw_base.png 的五官坐标：铺带刻度的网格，供人工精确定位 ZONE / 五官带。"""
import os
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
WORK = os.path.join(HERE, "_work")


def grid_crop(box, scale, out, step=20, major=100):
    im = Image.open(os.path.join(WORK, "raw_base.png")).convert("RGB").crop(box)
    z = im.resize((im.size[0] * scale, im.size[1] * scale), Image.Resampling.NEAREST)
    d = ImageDraw.Draw(z)
    try:
        font = ImageFont.truetype("C:/Windows/Fonts/consola.ttf", 16)
    except Exception:
        font = ImageFont.load_default()
    x0, y0 = box[0], box[1]
    for ax in range(x0 - x0 % step, box[2] + 1, step):
        px = (ax - x0) * scale
        col = (255, 60, 60) if ax % major == 0 else (0, 190, 255)
        d.line([(px, 0), (px, z.size[1])], fill=col, width=1)
        if ax % major == 0:
            d.text((px + 2, 2), str(ax), fill=(255, 60, 60), font=font)
    for ay in range(y0 - y0 % step, box[3] + 1, step):
        py = (ay - y0) * scale
        col = (255, 60, 60) if ay % major == 0 else (0, 190, 255)
        d.line([(0, py), (z.size[0], py)], fill=col, width=1)
        if ay % major == 0:
            d.text((2, py + 1), str(ay), fill=(255, 60, 60), font=font)
    z.save(os.path.join(WORK, out))
    print(out, z.size, "box", box, "scale", scale)


def main():
    grid_crop((520, 200, 1000, 560), 3, "grid_face_3x.png", step=10, major=50)
    grid_crop((300, 0, 1300, 1024), 1, "grid_overview.png", step=50, major=100)


if __name__ == "__main__":
    main()
