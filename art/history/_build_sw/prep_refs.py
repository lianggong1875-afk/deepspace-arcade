# -*- coding: utf-8 -*-
"""准备像素风格参考板的纯白底版本（模型对透明底不友好：透明像素会被当成黑色）。

输入： mods/freya/Textures/freya_portrait.png   （游戏内既有像素立绘，只提供像素质感/构图规格）
输出： _work/ref_style_white.png                 （临时文件，最终会删除）
"""
import os
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
WORK = os.path.join(HERE, "_work")
SRC_STYLE = r"D:\0TavernWeave\probably-stolen\mods\freya\Textures\freya_portrait.png"


def flatten_white(path, out, pad=24):
    im = Image.open(path).convert("RGBA")
    print("源 %-22s %dx%d  mode=%s  alpha bbox=%s  角点=%s"
          % (os.path.basename(path), im.size[0], im.size[1], im.mode,
             im.split()[-1].getbbox(), im.getpixel((0, 0))))
    bbox = im.getbbox()
    if bbox:
        im = im.crop(bbox)
    canvas = Image.new("RGB", (im.size[0] + pad * 2, im.size[1] + pad * 2), (255, 255, 255))
    canvas.paste(im, (pad, pad), im)
    canvas.save(out)
    print("%-22s -> %dx%d  %s" % (os.path.basename(out), canvas.size[0], canvas.size[1], out))


def main():
    os.makedirs(WORK, exist_ok=True)
    flatten_white(SRC_STYLE, os.path.join(WORK, "ref_style_white.png"))


if __name__ == "__main__":
    main()
