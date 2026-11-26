# -*- coding: utf-8 -*-
"""
深空电玩 · 两枚整备耗材像素图标生成器（纯代码，无外部素材）。

规格（对照同目录既有图标实测值）：
  · 画布 32x32 —— 与 arc_manual.png / hw_console.png / gd_blank.png 一致，
    按 UISettings.gridSize=16 折算正好是 2x2 格。
  · 硬边像素：只做整像素填色，不缩放、不做抗锯齿、不用渐变色。
  · 色板：直接沿用游戏本体与既有 mod 图标里出现的那一family
        轮廓 (41,34,52) / 暗部 (32,28,44) / 中调 (51,56,68)(58,64,78)
        亮部 (110,118,140) / 高光 (163,170,180) / 青蓝指示灯 (46,140,151)+(111,227,225)
  · 描边：所有不透明像素的外缘统一补 1px 轮廓色，和原版道具图标一个观感。

输出：
  Textures/Items/arc_refurb_kit.png   电子整备套件
  Textures/Items/arc_disc_polish.png  光盘修复膏
"""

from PIL import Image
import os

W = H = 32

# ---------------------------------------------------------------- 色板
OUTLINE = (41, 34, 52, 255)      # 外描边
SHADOW = (32, 28, 44, 255)       # 暗部 / 内阴影 / 接缝
DARK = (51, 56, 68, 255)         # 金属中调
MID = (58, 64, 78, 255)          # 金属中亮
GREY = (70, 72, 77, 255)         # 次级金属
LIGHT = (110, 118, 140, 255)     # 亮部
HI = (163, 170, 180, 255)        # 高光
TEAL = (46, 140, 151, 255)       # 指示灯 / 青蓝
TEAL_HI = (111, 227, 225, 255)   # 指示灯高光
BLUE = (52, 74, 116, 255)        # 修复膏管身深蓝
BLUE_LT = (86, 116, 164, 255)    # 修复膏管身亮蓝
WHITE = (200, 214, 226, 255)     # 标签纸 / 盘面反光
PAPER = (239, 229, 196, 255)     # 与 arc_manual 同款米色（只用于极小标签）
GREEN = (111, 176, 111, 255)     # 整备完成指示（极少用）
RED = (192, 74, 74, 255)         # 警示点（极少用）


def new_canvas():
    return Image.new("RGBA", (W, H), (0, 0, 0, 0))


def rect(img, x0, y0, x1, y1, color):
    """闭区间整像素矩形填充。"""
    px = img.load()
    for y in range(y0, y1 + 1):
        for x in range(x0, x1 + 1):
            if 0 <= x < W and 0 <= y < H:
                px[x, y] = color


def dot(img, x, y, color):
    px = img.load()
    if 0 <= x < W and 0 <= y < H:
        px[x, y] = color


def hline(img, x0, x1, y, color):
    rect(img, x0, y, x1, y, color)


def vline(img, x, y0, y1, color):
    rect(img, x, y0, x, y1, color)


def outline(img):
    """
    给所有不透明像素的外缘补 1px 轮廓。
    只向*透明*方向长边，所以不会把内部细节糊掉。
    """
    src = img.load()
    solid = [[src[x, y][3] > 0 for x in range(W)] for y in range(H)]
    for y in range(H):
        for x in range(W):
            if solid[y][x]:
                continue
            near = False
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                nx, ny = x + dx, y + dy
                if 0 <= nx < W and 0 <= ny < H and solid[ny][nx]:
                    near = True
                    break
            if near:
                src[x, y] = OUTLINE


# ================================================================ 电子整备套件
def refurb_kit():
    """
    打开的紧凑型防静电工具盒：后侧盒盖立起（带蓝青指示灯），
    盒内露出微型硅脂管、清洁刷与一把精密螺丝批。
    """
    img = new_canvas()

    # ---- 立起的盒盖（后侧）----
    rect(img, 4, 6, 27, 11, MID)
    hline(img, 4, 27, 6, LIGHT)          # 盖沿高光
    hline(img, 4, 27, 11, SHADOW)        # 盖子与盒体的转折
    # 盖面细纹
    for x in range(6, 20, 4):
        vline(img, x, 8, 10, GREY)
    # 指示灯：两颗青蓝 LED + 一颗待机暗灯
    dot(img, 22, 8, TEAL)
    dot(img, 23, 8, TEAL_HI)
    dot(img, 24, 8, TEAL)
    dot(img, 26, 8, SHADOW)
    # 盖面右下的小散热孔
    for x in range(22, 26):
        dot(img, x, 10, SHADOW)

    # ---- 盒体 ----
    rect(img, 4, 12, 27, 27, DARK)
    hline(img, 4, 27, 12, GREY)          # 盒口内沿
    hline(img, 4, 27, 27, SHADOW)        # 底边暗部
    vline(img, 4, 13, 26, GREY)          # 左侧受光
    vline(img, 27, 13, 26, SHADOW)       # 右侧背光

    # ---- 盒内衬（深色防静电海绵）----
    rect(img, 6, 14, 25, 22, SHADOW)
    hline(img, 6, 25, 22, (60, 54, 74, 255))     # 海绵前沿一道浅转折
    # 分格凹槽
    vline(img, 13, 14, 21, (60, 54, 74, 255))
    vline(img, 19, 14, 21, (60, 54, 74, 255))

    # ---- 格一：微型硅脂管（竖放，亮管身 + 深色盖 + 青蓝标签）----
    rect(img, 8, 14, 11, 15, GREY)       # 管盖
    hline(img, 8, 11, 14, LIGHT)
    rect(img, 8, 16, 11, 21, LIGHT)      # 管身
    hline(img, 8, 11, 16, HI)            # 管肩反光
    dot(img, 8, 17, WHITE)               # 侧面高光
    hline(img, 9, 10, 19, TEAL)          # 标签色带
    dot(img, 10, 19, TEAL_HI)

    # ---- 格二：清洁刷（竖放，深色柄 + 浅色刷毛）----
    rect(img, 15, 14, 17, 18, GREY)      # 刷柄
    vline(img, 15, 14, 18, LIGHT)        # 柄侧高光
    rect(img, 14, 19, 18, 21, HI)        # 刷毛
    hline(img, 14, 18, 21, LIGHT)        # 刷毛尖
    dot(img, 16, 20, WHITE)

    # ---- 格三：精密螺丝批（金属尖端 + 深色手柄）----
    rect(img, 21, 14, 22, 17, LIGHT)     # 批杆
    vline(img, 21, 14, 17, HI)           # 批杆高光
    dot(img, 21, 18, HI)                 # 批头
    rect(img, 20, 19, 23, 21, (28, 26, 38, 255))   # 手柄
    hline(img, 20, 23, 19, GREY)

    # ---- 盒体前脸：卡扣 + 防静电指示 ----
    rect(img, 14, 23, 17, 25, MID)
    hline(img, 14, 17, 23, LIGHT)
    dot(img, 15, 24, TEAL_HI)            # 卡扣 LED（整备待机）
    dot(img, 16, 24, TEAL)
    dot(img, 6, 26, GREEN)               # 防静电接地指示
    dot(img, 7, 26, SHADOW)
    dot(img, 24, 26, GREY)               # 铰链一侧
    dot(img, 25, 26, SHADOW)

    outline(img)
    return img


# ================================================================ 光盘修复膏
def disc_polish():
    """
    深蓝白配色的科幻软管抛光膏：管盖在上、管身在下方，
    标签上印着一枚光盘反光的简写图标。
    管身做得够宽，让 32x32 画布按 16px 网格取出实心 2x2 占格。
    """
    img = new_canvas()

    # ---- 管盖（带防滑竖纹）----
    rect(img, 6, 3, 25, 7, GREY)
    hline(img, 6, 25, 3, LIGHT)
    hline(img, 6, 25, 7, SHADOW)
    for x in range(8, 25, 3):
        vline(img, x, 4, 6, SHADOW)

    # ---- 管身 ----
    rect(img, 7, 8, 24, 26, BLUE)
    vline(img, 7, 8, 25, BLUE_LT)        # 左侧受光
    vline(img, 24, 8, 25, SHADOW)        # 右侧背光
    hline(img, 7, 24, 8, BLUE_LT)        # 管肩
    dot(img, 8, 8, WHITE)

    # ---- 标签纸 ----
    rect(img, 9, 11, 22, 21, WHITE)
    vline(img, 9, 11, 21, HI)
    hline(img, 9, 22, 11, HI)
    hline(img, 9, 22, 21, GREY)
    vline(img, 22, 11, 21, GREY)

    # ---- 标签上的光盘反光图标 ----
    # 盘心（2x2）+ 盘面一圈（1px 环）+ 右下角一道反光
    rect(img, 15, 15, 16, 16, BLUE_LT)   # 盘心孔
    for (x, y) in ((14, 14), (17, 14), (14, 17), (17, 17),
                   (15, 13), (16, 13), (15, 18), (16, 18),
                   (13, 15), (13, 16), (18, 15), (18, 16)):
        dot(img, x, y, BLUE)
    dot(img, 18, 13, TEAL_HI)            # 反光高光
    dot(img, 13, 18, TEAL)

    # 标签下方的两行小字（用灰点表示，避免出现无法辨认的糊字）
    for x in range(11, 21, 2):
        dot(img, x, 19, GREY)
    hline(img, 11, 20, 20, GREY)

    # ---- 管尾封口 ----
    rect(img, 7, 25, 24, 26, (36, 48, 78, 255))
    hline(img, 7, 24, 26, SHADOW)
    vline(img, 8, 25, 26, BLUE_LT)

    # ---- 管身侧面的微米微粒示意（三点）----
    dot(img, 9, 23, WHITE)
    dot(img, 13, 24, WHITE)
    dot(img, 21, 23, TEAL_HI)

    outline(img)
    return img


def save(img, name):
    here = os.path.dirname(os.path.abspath(__file__))
    out_dir = os.path.join(here, "..", "Textures", "Items")
    out_dir = os.path.normpath(out_dir)
    path = os.path.join(out_dir, name)
    img.save(path, "PNG", optimize=True)
    print("wrote", path)
    return path


if __name__ == "__main__":
    save(refurb_kit(), "arc_refurb_kit.png")
    save(disc_polish(), "arc_disc_polish.png")
