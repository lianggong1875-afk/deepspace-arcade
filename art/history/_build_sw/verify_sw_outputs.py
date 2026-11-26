# -*- coding: utf-8 -*-
"""成品自检：画布一致性、五官带外 0 差异、内部是否有误抠孔洞、边缘白/灰边残留。"""
import os
import sys
from collections import deque
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import sw_cut  # noqa: E402
from finalize_sw_portraits import geometry, WORK, OUT_DIR  # noqa: E402
from make_sw_face_diff import BANDS  # noqa: E402

NAMES = ["sw_portrait", "sw_happy", "sw_sad", "sw_afraid"]


def alpha_stats(im):
    w, h = im.size
    a = im.getchannel("A").load()
    solid = semi = 0
    for y in range(h):
        for x in range(w):
            v = a[x, y]
            if v == 255:
                solid += 1
            elif v:
                semi += 1
    return solid, semi


def holes(im):
    """内部透明连通块（不接触画布边缘）数量与总面积。"""
    w, h = im.size
    a = im.getchannel("A").load()
    seen = bytearray(w * h)
    q = deque()
    for x in range(w):
        for y in (0, h - 1):
            if not seen[y * w + x] and a[x, y] == 0:
                seen[y * w + x] = 1
                q.append((x, y))
    for y in range(h):
        for x in (0, w - 1):
            if not seen[y * w + x] and a[x, y] == 0:
                seen[y * w + x] = 1
                q.append((x, y))
    while q:
        x, y = q.popleft()
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            nx, ny = x + dx, y + dy
            if 0 <= nx < w and 0 <= ny < h and not seen[ny * w + nx] and a[nx, ny] == 0:
                seen[ny * w + nx] = 1
                q.append((nx, ny))
    cnt = area = 0
    biggest = 0
    for y in range(h):
        for x in range(w):
            if not seen[y * w + x] and a[x, y] == 0:
                cnt += 1
                seen[y * w + x] = 1
                q2 = deque([(x, y)])
                n = 0
                while q2:
                    cx, cy = q2.popleft()
                    n += 1
                    for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                        nx, ny = cx + dx, cy + dy
                        if 0 <= nx < w and 0 <= ny < h and not seen[ny * w + nx] and a[nx, ny] == 0:
                            seen[ny * w + nx] = 1
                            q2.append((nx, ny))
                area += n
                biggest = max(biggest, n)
    return cnt, area, biggest


def fringe(im, thresh=235):
    """沿透明区边缘统计「亮且低彩度」的残留白边像素。"""
    w, h = im.size
    px = im.load()
    a = im.getchannel("A").load()
    n = 0
    worst = 0
    for y in range(h):
        for x in range(w):
            if a[x, y] == 0:
                continue
            adj = False
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                nx, ny = x + dx, y + dy
                if not (0 <= nx < w and 0 <= ny < h) or a[nx, ny] == 0:
                    adj = True
                    break
            if not adj:
                continue
            r, g, b = px[x, y][:3]
            if min(r, g, b) >= thresh and max(r, g, b) - min(r, g, b) <= 14:
                n += 1
                worst = max(worst, min(r, g, b))
    return n, worst


def identity(offsets):
    """4 张成品除五官带外必须逐像素完全相同 —— 游戏内切换表情不闪不跳。"""
    cl, top = offsets
    base = Image.open(os.path.join(OUT_DIR, "sw_portrait.png")).convert("RGBA")
    bp = base.load()
    W, H = base.size

    def in_bands(x, y):
        ax, ay = x + cl, y + top
        for b in BANDS:
            if b[0] <= ax < b[2] and b[1] <= ay < b[3]:
                return True
        return False

    total_out = 0
    for name in NAMES[1:]:
        other = Image.open(os.path.join(OUT_DIR, name + ".png")).convert("RGBA")
        if other.size != base.size:
            print("  !! %s 画布 %s != %s" % (name, other.size, base.size))
            continue
        op = other.load()
        din = dout = 0
        detail = []
        for y in range(H):
            for x in range(W):
                if bp[x, y] != op[x, y]:
                    if in_bands(x, y):
                        din += 1
                    else:
                        dout += 1
                        if len(detail) < 5:
                            detail.append((x, y, bp[x, y], op[x, y]))
        total_out += dout
        print("  sw_portrait vs %-11s 五官带内差异=%d  带外差异=%d %s"
              % (name, din, dout, detail if detail else ""))
    return total_out


def main():
    master = Image.open(os.path.join(WORK, "raw_base.png"))
    W, H = master.size
    alpha, _ = sw_cut.build_alpha_mask(master)
    cl, cr, top, b, content_h, canvas_h = geometry(alpha, W, H)
    print("== 银狼立绘成品自检 ==")
    print("裁剪原点 (%d,%d) 画布 %dx%d" % (cl, top, cr - cl, canvas_h))
    print()

    sizes = set()
    for n in NAMES:
        p = os.path.join(OUT_DIR, n + ".png")
        im = Image.open(p).convert("RGBA")
        sizes.add(im.size)
        solid, semi = alpha_stats(im)
        hc, ha, hb = holes(im)
        fr, wr = fringe(im)
        print("%-13s %dx%d bbox=%-24s 实心=%d 半透明=%d 内部透明块=%d(共%dpx,最大%d) 边缘亮白残留=%d(maxmin=%s)"
              % (n, im.size[0], im.size[1], str(im.getbbox()), solid, semi, hc, ha, hb, fr, wr))

    print("\n画布尺寸一致: %s  %s" % ("PASS" if len(sizes) == 1 else "FAIL", sizes))
    hh = list(sizes)[0][1]
    print("高度在 1000~1050 区间: %s (%d)" % ("PASS" if 1000 <= hh <= 1050 else "FAIL", hh))

    print("\n== 零位移一致性（五官带外必须 0 差异）==")
    out = identity((cl, top))
    print("结论: %s" % ("PASS — 五官带之外 4 张完全一致" if out == 0
                        else "FAIL — 带外存在 %d 个差异像素" % out))


if __name__ == "__main__":
    main()
