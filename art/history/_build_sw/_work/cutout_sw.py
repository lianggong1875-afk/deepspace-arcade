# -*- coding: utf-8 -*-
"""银狼四态立绘：彻底镂空抠图 + 3 轮抗锯齿剥离 + 交付图与自检。

规则：
  · 外部背景：从画布四边 flood-fill 掉近纯白（min channel >= 250）
  · 封闭空洞：近纯白连通域里，被「深色外描边」包围的（2px 环内存在 L<=20 的暗像素，
    且暗像素占环 >= 25%）判定为背景空洞一并镂空 —— 这能精确区分
    白背心 / 白袖套 / 白毛领 / 白皮带（它们周围是 150~246 的浅灰阴影，没有深描边）
  · defringe：3 层由内向外推送内部颜色做 matte 提取，边缘 color 换成内部色 + 覆盖率 alpha
  · 灰度白剥离：覆盖率 < 62% 且本色偏白的边缘像素直接镂空（深灰底零白边的关键）
  · 清悬浮尘点：面积很小、互相独立的灰白连通域一并清掉
"""
import os
from collections import deque

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = r"D:\0TavernWeave\probably-stolen\mods"
TEX = os.path.join(DEV, "arcade", "Textures")
SHOTS = os.path.join(r"D:\0TavernWeave\probably-stolen", "shots")
os.makedirs(TEX, exist_ok=True)
os.makedirs(SHOTS, exist_ok=True)

PAD = 8                     # 左右上留白（下缘保持裁断贴边，与 orlando 构图一致）
NEAR_WHITE = 250            # 近纯白阈值
HOLE_MIN_DARK = 20          # 空洞判据：2px 环内最暗像素亮度上限
HOLE_MIN_DARK_FRAC = 0.25   # 且暗像素至少占 2px 环 25%
DEFRINGE_ROUNDS = 3

STATES = [
    ("sw_portrait", "sw_base_raw.png"),
    ("sw_happy", "sw_diff_happy.png"),
    ("sw_sad", "sw_diff_sad.png"),
    ("sw_afraid", "sw_diff_afraid.png"),
]

# 白色衣物完整性保护框（避开已确认的背景空洞）
PROTECT = {
    "white_tank": (644, 476, 774, 656),
    "white_sleeve": (984, 756, 1044, 886),
    "fur_trim": (880, 446, 1034, 526),
    "white_belt": (600, 860, 860, 995),
}

# 眼白保护框：惊恐态睁大后的眼白是纯白且被睫毛深描边包围，形态上与背景空洞无法区分，
# 必须按固定几何排除，否则暗底上眼白会被抠成黑洞。
EYE_PROTECT = (650, 306, 930, 412)


def flood_from_border(mask):
    H, W = mask.shape
    out = np.zeros((H, W), bool)
    dq = deque()
    for x in range(W):
        for y in (0, H - 1):
            if mask[y, x] and not out[y, x]:
                out[y, x] = True
                dq.append((x, y))
    for y in range(H):
        for x in (0, W - 1):
            if mask[y, x] and not out[y, x]:
                out[y, x] = True
                dq.append((x, y))
    while dq:
        x, y = dq.popleft()
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            nx, ny = x + dx, y + dy
            if 0 <= nx < W and 0 <= ny < H and mask[ny, nx] and not out[ny, nx]:
                out[ny, nx] = True
                dq.append((nx, ny))
    return out


def components(mask):
    H, W = mask.shape
    lab = np.zeros((H, W), np.int32)
    cur = 0
    comps = []
    ys, xs = np.nonzero(mask)
    for i in range(len(ys)):
        y0, x0 = int(ys[i]), int(xs[i])
        if lab[y0, x0]:
            continue
        cur += 1
        lab[y0, x0] = cur
        q = deque([(x0, y0)])
        pix = []
        while q:
            x, y = q.popleft()
            pix.append((x, y))
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                nx, ny = x + dx, y + dy
                if 0 <= nx < W and 0 <= ny < H and mask[ny, nx] and not lab[ny, nx]:
                    lab[ny, nx] = cur
                    q.append((nx, ny))
        comps.append(pix)
    return comps


def dilate(mask, rounds=1):
    m = mask.copy()
    for _ in range(rounds):
        n = m.copy()
        n[1:, :] |= m[:-1, :]
        n[:-1, :] |= m[1:, :]
        n[:, 1:] |= m[:, :-1]
        n[:, :-1] |= m[:, 1:]
        m = n
    return m


def classify_holes(rgb, near_white, outer, min_size=4):
    """返回 (要镂空的空洞掩膜, 镂空列表, 保留的白色连通域列表)"""
    lum = rgb.mean(axis=2)
    H, W = near_white.shape
    holes_mask = near_white & ~outer
    remove = np.zeros((H, W), bool)
    removed, kept = [], []
    ex0, ey0, ex1, ey1 = EYE_PROTECT
    for pix in components(holes_mask):
        if len(pix) < min_size:
            continue
        xsc = [p[0] for p in pix]
        ysc = [p[1] for p in pix]
        bb = (min(xsc), min(ysc), max(xsc), max(ysc))
        if bb[0] >= ex0 and bb[1] >= ey0 and bb[2] <= ex1 and bb[3] <= ey1:
            kept.append((len(pix), bb, -1.0, -1.0))   # 眼白保护
            continue
        ps = set(pix)
        ring = set()
        for (x, y) in pix:
            for dy in (-2, -1, 0, 1, 2):
                for dx in (-2, -1, 0, 1, 2):
                    nx, ny = x + dx, y + dy
                    if (dx or dy) and 0 <= nx < W and 0 <= ny < H and (nx, ny) not in ps:
                        ring.add((nx, ny))
        if not ring:
            continue
        L = np.array([lum[y, x] for (x, y) in ring])
        min_dark = float(L.min())
        dark_frac = float((L < 150).mean())
        info = (len(pix), bb, round(min_dark, 1), round(dark_frac, 3))
        if min_dark <= HOLE_MIN_DARK and dark_frac >= HOLE_MIN_DARK_FRAC:
            removed.append(info)
            for (x, y) in pix:
                remove[y, x] = True
        else:
            kept.append(info)
    return remove, removed, kept


def defringe(rgb, alpha, bg_mask, rounds=DEFRINGE_ROUNDS):
    """由内向外逐层：alpha=覆盖率，颜色换成内部颜色。返回 (rgb, alpha, 各轮像素数)"""
    H, W = alpha.shape
    lum = rgb.mean(axis=2)
    col = rgb.astype(np.float64).copy()
    layer = np.zeros((H, W), np.int32)
    prev = bg_mask.copy()
    for k in range(1, rounds + 1):
        cur = dilate(bg_mask, k)
        layer[cur & ~prev] = k
        prev = cur
    per_round = {}
    for k in range(rounds, 0, -1):
        band = (layer == k) & (alpha > 0)
        if not band.any():
            per_round[k] = 0
            continue
        acc = np.zeros_like(col)
        wsum = np.zeros((H, W))
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            shifted_layer = np.full((H, W), 99, np.int32)
            shifted_col = np.zeros_like(col)
            shifted_alpha = np.zeros((H, W))
            ys_from = slice(max(0, dy), H + min(0, dy))
            ys_to = slice(max(0, -dy), H + min(0, -dy))
            xs_from = slice(max(0, dx), W + min(0, dx))
            xs_to = slice(max(0, -dx), W + min(0, -dx))
            shifted_layer[ys_to, xs_to] = layer[ys_from, xs_from]
            shifted_col[ys_to, xs_to] = col[ys_from, xs_from]
            shifted_alpha[ys_to, xs_to] = alpha[ys_from, xs_from]
            valid = band & (shifted_alpha > 0) & ((shifted_layer > k) | (shifted_layer == 0))
            acc[valid] += shifted_col[valid]
            wsum[valid] += 1
        ok = band & (wsum > 0)
        per_round[k] = int(ok.sum())
        if not ok.any():
            continue
        F = acc[ok] / wsum[ok][:, None]
        Lp = lum[ok]
        Lf = F.mean(axis=1)
        cov = np.where(Lp > Lf + 4, (255.0 - Lp) / np.maximum(255.0 - Lf, 1.0), 1.0)
        cov = np.clip(cov, 0.0, 1.0)
        col[ok] = F
        alpha[ok] = np.round(cov * 255).astype(np.uint8)
    return np.clip(col, 0, 255).astype(np.uint8), alpha, [per_round[k] for k in range(1, rounds + 1)]


def strip_grey_white(src_mn, alpha, rounds=2, cov_cut=158, bright=220):
    """覆盖率二值剥离：覆盖率不足 62% 且本色偏白灰的边缘像素直接镂空。

    银灰发丝 / 白毛领 与纯白背景之间的过渡灰白像素覆盖度其实很低，
    保留下来在暗底上就是一层白尘；彩色边缘（覆盖率高）不会被动到。
    """
    total = []
    for _ in range(rounds):
        edge = (alpha > 0) & dilate(alpha == 0, 1)
        bad = edge & (alpha < cov_cut) & (src_mn >= bright)
        total.append(int(bad.sum()))
        if bad.any():
            alpha[bad] = 0
    return total


def drop_float_dust(rgb, alpha, max_area=30, min_mn=190):
    """清掉悬浮在透明区里的灰白尘点（面积小、与主体不连通、本色偏白）。"""
    op = alpha > 0
    comps = components(op)
    if not comps:
        return 0
    main = max(len(c) for c in comps)
    mn = rgb.min(axis=2)
    dropped = 0
    for pix in comps:
        if len(pix) >= main or len(pix) > max_area:
            continue
        vals = np.array([mn[y, x] for (x, y) in pix])
        if vals.mean() >= min_mn:
            for (x, y) in pix:
                alpha[y, x] = 0
            dropped += 1
    return dropped


def peel_thin_bright_fringe(rgb, alpha, rounds=3, reach=3, mn_floor=214, sat_max=26):
    """剥离夹在缝隙里的「细亮中性」灰白残留（1~2px 宽的银色发丝/缝隙抗锯齿）。

    判据：不透明 + 本色亮且中性（min>=214 且 max-min<=26）+ 同一轴上两侧 reach px 内
    都碰到透明区（被挤在窄缝里）。深色描边、蓝色发束、皮肤（偏暖，饱和度更高）不会被剥掉。
    """
    mn = rgb.min(axis=2)
    mx = rgb.max(axis=2)
    neutral_bright = (mn >= mn_floor) & ((mx - mn) <= sat_max)
    total = []
    for _ in range(rounds):
        T = alpha == 0
        # 各方向 k px 外的透明区
        def shift(m, dy, dx, fill=False):
            out = np.full_like(m, fill)
            ys_from = slice(max(0, dy), m.shape[0] + min(0, dy))
            ys_to = slice(max(0, -dy), m.shape[0] + min(0, -dy))
            xs_from = slice(max(0, dx), m.shape[1] + min(0, dx))
            xs_to = slice(max(0, -dx), m.shape[1] + min(0, -dx))
            out[ys_to, xs_to] = m[ys_from, xs_from]
            return out

        up = np.zeros_like(T)
        down = np.zeros_like(T)
        left = np.zeros_like(T)
        right = np.zeros_like(T)
        for k in range(1, reach + 1):
            up |= shift(T, k, 0)
            down |= shift(T, -k, 0)
            left |= shift(T, 0, k)
            right |= shift(T, 0, -k)
        squeezed_h = up & down
        squeezed_v = left & right
        cand = (alpha > 0) & neutral_bright & (squeezed_h | squeezed_v)
        total.append(int(cand.sum()))
        if not cand.any():
            continue
        alpha[cand] = 0
    return total


def box_density(mask, k=5):
    """k x k 窗口内 mask 为真的比例（积分图，O(1) 每像素）。"""
    m = mask.astype(np.float64)
    r = k // 2
    p = np.pad(m, ((r, r), (r, r)), mode="constant")
    ii = p.cumsum(0).cumsum(1)
    ii = np.pad(ii, ((1, 0), (1, 0)), mode="constant")
    H, W = mask.shape
    tot = (ii[k:k + H, k:k + W] - ii[0:H, k:k + W]
           - ii[k:k + H, 0:W] + ii[0:H, 0:W])
    return tot / float(k * k)


def fill_gap_membrane(rgb, alpha, iters=8, mn_floor=206, sat_max=28, thin_ratio=0.36):
    """把发丝缝隙里 1~3px 宽的灰白薄膜也吃掉。

    只看「亮且中性」的像素，并且要求它周围 5x5 窗口里至少 36% 已经是透明——
    这样它只会沿着窄缝向内走，不会成片吞掉白毛领/白袖套/白背心的厚实区域。
    """
    mn = rgb.min(axis=2)
    mx = rgb.max(axis=2)
    cand0 = (mn >= mn_floor) & ((mx - mn) <= sat_max)
    grown = []
    for _ in range(iters):
        bg = alpha == 0
        dens = box_density(bg, 5)
        grow = (alpha > 0) & cand0 & dilate(bg, 1) & (dens >= thin_ratio)
        grown.append(int(grow.sum()))
        if not grow.any():
            break
        alpha[grow] = 0
    return grown


def cutout(path):
    rgb = np.asarray(Image.open(path).convert("RGB")).astype(np.int16)
    mn = rgb.min(axis=2)
    near_white = mn >= NEAR_WHITE
    outer = flood_from_border(near_white)
    remove, removed, kept = classify_holes(rgb, near_white, outer)
    bg = outer | remove
    alpha = np.where(bg, 0, 255).astype(np.uint8)
    rgb2, alpha2, per_round = defringe(rgb, alpha, bg)
    strip = strip_grey_white(mn, alpha2)
    mem = fill_gap_membrane(rgb2, alpha2)
    fringe = peel_thin_bright_fringe(rgb2, alpha2)
    dust = drop_float_dust(rgb2, alpha2)
    # 白色衣物完整性：框内封闭透明区 / 框内残留的不透明近白像素
    enclosed = (alpha2 == 0) & ~flood_from_border(alpha2 == 0)
    protect_report = {}
    for name, (x0, y0, x1, y1) in PROTECT.items():
        reg = (slice(y0, y1), slice(x0, x1))
        protect_report[name] = (
            int(enclosed[reg].sum()),
            int(((alpha2[reg] == 255) & (mn[reg] >= 245)).sum()),
        )
    stats = dict(
        outer=int(outer.sum()), holes=removed, kept=kept,
        removed_px=int(remove.sum()), defringe=per_round, strip=strip, dust=dust, fringe=fringe,
        membrane=mem,
        eye_transparent=int((alpha2[EYE_PROTECT[1]:EYE_PROTECT[3],
                                    EYE_PROTECT[0]:EYE_PROTECT[2]] == 0).sum()),
        protect=protect_report,
        alpha_full=int((alpha2 == 255).sum()),
        alpha_partial=int(((alpha2 > 0) & (alpha2 < 255)).sum()),
        alpha_empty=int((alpha2 == 0).sum()),
        halo=int(((alpha2 > 0) & (mn >= 240) & dilate(alpha2 == 0, 1)).sum()),
        enclosed=int(enclosed.sum()),
    )
    return Image.fromarray(np.dstack([rgb2, alpha2]), "RGBA"), stats


def main():
    outs, all_stats, boxes = [], {}, []
    for name, src in STATES:
        img, st = cutout(os.path.join(HERE, src))
        outs.append((name, img))
        all_stats[name] = st
        boxes.append(img.getbbox())
    x0 = min(b[0] for b in boxes)
    y0 = min(b[1] for b in boxes)
    x1 = max(b[2] for b in boxes)
    y1 = max(b[3] for b in boxes)
    cw = (x1 - x0) + PAD * 2
    ch = (y1 - y0) + PAD
    print("统一画布 %dx%d（内容 bbox=%s，pad 左右%d/上%d/下0）" % (cw, ch, (x0, y0, x1, y1), PAD, PAD))

    final = []
    for name, img in outs:
        canvas = Image.new("RGBA", (cw, ch), (0, 0, 0, 0))
        canvas.paste(img.crop((x0, y0, x1, y1)), (PAD, PAD))
        dst = os.path.join(TEX, name + ".png")
        canvas.save(dst)
        print("  -> %-58s %dx%d bbox=%s" % (dst, cw, ch, canvas.getbbox()))
        final.append((name, canvas))

    # ---- 验收预览 ----
    dark = (35, 40, 46)   # #23282E
    gap = 10
    tile_w, tile_h = cw, ch
    sheet = Image.new("RGB", (tile_w * 2 + gap * 3, tile_h * 2 + gap * 3), dark)
    for i, (name, img) in enumerate(final):
        x = gap + (i % 2) * (tile_w + gap)
        y = gap + (i // 2) * (tile_h + gap)
        sheet.paste(img, (x, y), img)
    sheet.save(os.path.join(SHOTS, "sw_pixel_portraits_sheet.png"))
    print("  -> sheet", sheet.size)

    fb = (226, 204, 586, 524)   # 统一画布坐标下的脸部框（含护目镜与发饰下缘）
    fx0, fy0, fx1, fy1 = fb
    fw, fh = (fx1 - fx0) * 2, (fy1 - fy0) * 2
    faces = Image.new("RGB", (fw * 2 + gap * 3, fh * 2 + gap * 3), dark)
    for i, (name, img) in enumerate(final):
        c = img.crop((fx0, fy0, fx1, fy1)).resize((fw, fh), Image.NEAREST)
        faces.paste(c, (gap + (i % 2) * (fw + gap), gap + (i // 2) * (fh + gap)), c)
    faces.save(os.path.join(SHOTS, "sw_pixel_portraits_faces.png"))
    print("  -> faces", faces.size)

    mag = Image.new("RGB", final[0][1].size, (180, 40, 140))   # #B4288C
    mag.paste(final[0][1], (0, 0), final[0][1])
    mag.save(os.path.join(SHOTS, "sw_cutout_magenta_check.png"))
    print("  -> magenta", mag.size)

    print("\n=== 自检 ===")
    for name, st in all_stats.items():
        print("[%s]" % name)
        print("   外部背景 px=%d  镂空封闭空洞 %d 个 / %d px  保留白色连通域 %d 个"
              % (st["outer"], len(st["holes"]), st["removed_px"], len(st["kept"])))
        print("   defringe 各轮 px=%s  灰度白剥离 px=%s  缝隙薄膜清除 px=%s  细亮缝隙剥离 px=%s  清悬浮尘点=%d 个  残留贴边高亮=%d"
              % (st["defringe"], st["strip"], st["membrane"], st["fringe"], st["dust"], st["halo"]))
        print("   alpha: 不透明=%d 半透明=%d 全透明=%d  封闭透明(镂空)=%d"
              % (st["alpha_full"], st["alpha_partial"], st["alpha_empty"], st["enclosed"]))
        print("   白色衣物框内 封闭透明px / 不透明近白px = %s" % st["protect"])
        print("   眼白保护框内透明 px = %d" % st["eye_transparent"])
    print("\n镂空的最大 8 个封闭空洞（size, bbox, 环内最暗L, 暗像素占比）:")
    for info in sorted(all_stats["sw_portrait"]["holes"], key=lambda r: -r[0])[:8]:
        print("   ", info)


if __name__ == "__main__":
    main()
