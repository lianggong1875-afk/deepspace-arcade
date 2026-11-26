# -*- coding: utf-8 -*-
"""惊恐态补一滴像素冷汗（模型把汗滴画在了眼/嘴贴回框之外，被掩膜裁掉了）。

在脸颊纯皮肤区用确定性像素绘制，保证清晰可读、不破坏原噪点。
"""
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "sw_diff_afraid.png")

DROP = [
    ".....oo.....",
    "....obbo....",
    "....obbo....",
    "...obbbbo...",
    "...obbbbo...",
    "..obbbbbbo..",
    "..obbbbbbo..",
    ".obbbhbbbbo.",
    ".obbbhbbbbo.",
    ".obbbhhbbbo.",
    ".obbbbbbbso.",
    ".obbbbbbsso.",
    "..obbbbsso..",
    "..obbbssso..",
    "...obbsso...",
    "....oooo....",
]
PAL = {
    "o": (52, 66, 92),        # 深蓝灰描边
    "b": (214, 234, 250),     # 冰蓝白本体
    "h": (255, 255, 255),     # 高光
    "s": (150, 190, 224),     # 蓝阴影
}
SW, SH = len(DROP[0]), len(DROP)


def is_skin(px):
    r, g, b = int(px[0]), int(px[1]), int(px[2])
    return r > 225 and g > 195 and b > 185 and 6 <= r - b <= 48


def find_spot(a):
    """在脸颊找一块完整落在皮肤上的位置，取最接近理想位（颊侧、眼睛稍下方）的一处。"""
    TARGET = (836, 410)
    best = None
    need = sum(r.count("o") + r.count("b") + r.count("h") + r.count("s") for r in DROP)
    for y in range(392, 452):
        for x in range(796, 880):
            ok = 0
            for j in range(SH):
                for i in range(SW):
                    if DROP[j][i] != "." and is_skin(a[y + j, x + i]):
                        ok += 1
            if ok != need:
                continue
            d = (x - TARGET[0]) ** 2 + (y - TARGET[1]) ** 2
            if best is None or d < best[2]:
                best = (x, y, d)
    return best


def main():
    im = Image.open(SRC).convert("RGB")
    a = np.asarray(im)
    spot = find_spot(a)
    if spot is None:
        raise SystemExit("未找到合适的皮肤放置点")
    x0, y0, _ = spot
    print("汗滴放置点:", (x0, y0), "尺寸", (SW, SH))
    px = im.load()
    for j, row in enumerate(DROP):
        for i, ch in enumerate(row):
            if ch == ".":
                continue
            px[x0 + i, y0 + j] = PAL[ch]
    im.save(SRC)
    print("已写入", SRC)


if __name__ == "__main__":
    main()
