# -*- coding: utf-8 -*-
"""交付产物级核验（第二版：坐标统一到画布系）。

raw(1536x1024) -> 画布(761x1028):  canvas_x = raw_x - 394,  canvas_y = raw_y + 4
"""
import os
from collections import deque

import numpy as np
from PIL import Image

TEX = r"D:\0TavernWeave\probably-stolen\mods\arcade\Textures"
SHOTS = r"D:\0TavernWeave\probably-stolen\shots"
NAMES = ["sw_portrait", "sw_happy", "sw_sad", "sw_afraid"]
OX, OY = 394, -4          # raw -> canvas


def to_canvas(bb):
    return (bb[0] - OX, bb[1] - OY, bb[2] - OX, bb[3] - OY)


def dilate(mask):
    n = mask.copy()
    n[1:, :] |= mask[:-1, :]
    n[:-1, :] |= mask[1:, :]
    n[:, 1:] |= mask[:, :-1]
    n[:, :-1] |= mask[:, 1:]
    return n


def comps(mask):
    H, W = mask.shape
    lab = np.zeros((H, W), np.int32)
    out = []
    ys, xs = np.nonzero(mask)
    for i in range(len(ys)):
        y0, x0 = int(ys[i]), int(xs[i])
        if lab[y0, x0]:
            continue
        q = deque([(x0, y0)])
        lab[y0, x0] = 1
        pix = []
        while q:
            x, y = q.popleft()
            pix.append((x, y))
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                nx, ny = x + dx, y + dy
                if 0 <= nx < W and 0 <= ny < H and mask[ny, nx] and not lab[ny, nx]:
                    lab[ny, nx] = 1
                    q.append((nx, ny))
        out.append(pix)
    return out


def main():
    base = np.asarray(Image.open(os.path.join(TEX, "sw_portrait.png")).convert("RGBA")).astype(np.int16)
    alpha = base[:, :, 3]
    mn = base[:, :, :3].min(axis=2)

    # 1) 差分零位移
    face_union = np.zeros(alpha.shape, bool)
    for bb in [(652, 316, 928, 408), (742, 404, 836, 452), (830, 400, 880, 436)]:
        x0, y0, x1, y1 = to_canvas(bb)
        face_union[y0:y1, x0:x1] = True
    print("=== 1. 差分零位移（画布坐标系）===")
    for n in NAMES[1:]:
        cur = np.asarray(Image.open(os.path.join(TEX, n + ".png")).convert("RGBA")).astype(np.int16)
        d = np.abs(cur - base).max(axis=2)
        print("  %-11s 五官/汗滴区外差异=%d  区内差异=%d  画布一致=%s"
              % (n, int(((d > 0) & ~face_union).sum()), int(((d > 0) & face_union).sum()),
                 cur.shape == base.shape))

    # 2) 洋红泄漏定性
    mag = np.asarray(Image.open(os.path.join(SHOTS, "sw_cutout_magenta_check.png")).convert("RGB")).astype(np.int16)
    m = (np.abs(mag[:, :, 0] - 180) < 6) & (np.abs(mag[:, :, 1] - 40) < 6) & (np.abs(mag[:, :, 2] - 140) < 6)
    leak = m & (alpha > 0)
    print("\n=== 2. 洋红底：镂空穿透 ===")
    print("  洋红像素=%d  落在 alpha=0 上=%d (%.3f%%)  落在不透明上=%d"
          % (int(m.sum()), int((m & (alpha == 0)).sum()), 100 * (m & (alpha == 0)).sum() / m.sum(), int(leak.sum())))
    for pix in comps(leak):
        xs = [p[0] for p in pix]
        ys = [p[1] for p in pix]
        print("   不透明区里的近似洋红色块: size=%d bbox=%s（应为角色自身紫/品红色素）"
              % (len(pix), (min(xs), min(ys), max(xs), max(ys))))

    # 3) 封闭空洞抽样（画布系）
    print("\n=== 3. 图内封闭背景空洞洋红穿透抽样 ===")
    for bb in [(604, 424, 673, 474), (546, 169, 578, 187), (605, 128, 622, 136)]:
        x0, y0, x1, y1 = to_canvas(bb)
        sub = m[y0:y1, x0:x1]
        print("  raw_bbox=%s -> 画布%s 洋红穿透率=%.1f%%" % (bb, (x0, y0, x1, y1), 100 * sub.mean()))

    # 4) 眼白 / 白色衣物
    ex0, ey0, ex1, ey1 = to_canvas((650, 306, 930, 412))
    print("\n=== 4. 眼白保护框内 alpha=0 像素 = %d ===" % int((alpha[ey0:ey1, ex0:ex1] == 0).sum()))

    # 5) 轮廓白边定性：把边界近白像素的分布打出来
    edge = (alpha > 0) & dilate(alpha == 0)
    bright_edge = edge & (mn >= 245)
    print("\n=== 5. 轮廓边界近白(>=245)像素 %d / 边界总数 %d ===" % (int(bright_edge.sum()), int(edge.sum())))
    for pix in sorted(comps(bright_edge), key=len, reverse=True)[:8]:
        xs = [p[0] for p in pix]
        ys = [p[1] for p in pix]
        print("   size=%3d bbox=%s" % (len(pix), (min(xs), min(ys), max(xs), max(ys))))


if __name__ == "__main__":
    main()
