# -*- coding: utf-8 -*-
"""银狼立绘抠图核心：纯白底 -> 透明底。

三层处理，全部以「母版 raw_base.png」为唯一依据，四张成品共用同一份 alpha 蒙版，
保证表情切换时轮廓逐像素一致（不闪不跳）：

  1. 四边 flood-fill：只从画布四边外围吃掉纯白背景，角色内部被深色包围的浅色细节不会被误抠。
  2. 闭合孔洞清除：发丝 / 护目镜 / 手臂 / 内搭围住、与外界不连通的「纯白背景孔洞」单独分组，
     面积 >= HOLE_MIN_AREA 的整块打穿。
  3. 3 轮边缘抗锯齿灰白脱边净化：紧贴透明区的「亮且低彩度」像素逐轮裁成透明（硬边），
     最后对仍残留的浅灰边缘像素做一次暗化，避免在 #23282E 深底上出现白毛刺 / 灰光晕。
"""
from collections import deque

# ---- 背景判定（宽松：吃掉干净白底）----
BG_TOL = 246          # 三通道都 >= 此值
BG_SAT = 8            # 且彩度 max-min <= 此值

# ---- 闭合孔洞判定（严格：只认几乎纯净的白，避免误伤浅灰内搭 / 眼白 / 高光）----
HOLE_TOL = 249
HOLE_SAT = 5
HOLE_MIN_AREA = 300   # 小于此面积的闭合白区视为角色内部高光，保留

# ---- 边缘脱边净化 ----
EDGE_ROUNDS = 3
EDGE_FLOOR = 232      # 与透明区相邻、最暗通道 >= 此值
EDGE_SAT = 12         # 且彩度 <= 此值 -> 判为死白抗锯齿像素，挖掉
GRAY_FLOOR = 196      # 3 轮后残留的浅灰边缘：暗化消除灰光晕
GRAY_FACTOR = 0.80

_N4 = ((1, 0), (-1, 0), (0, 1), (0, -1))
_N8 = ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1))


def _read_rgb(img):
    im = img.convert("RGB")
    w, h = im.size
    return im, w, h, im.load()


def _white_mask(px, w, h, tol, sat):
    m = bytearray(w * h)
    for y in range(h):
        row = y * w
        for x in range(w):
            r, g, b = px[x, y]
            if r >= tol and g >= tol and b >= tol and max(r, g, b) - min(r, g, b) <= sat:
                m[row + x] = 1
    return m


def _flood_border(mask, w, h):
    """从画布四边出发，在 mask==1 的区域里做 4 连通 flood-fill。"""
    seen = bytearray(w * h)
    q = deque()
    for x in range(w):
        for y in (0, h - 1):
            i = y * w + x
            if mask[i] and not seen[i]:
                seen[i] = 1
                q.append((x, y))
    for y in range(h):
        for x in (0, w - 1):
            i = y * w + x
            if mask[i] and not seen[i]:
                seen[i] = 1
                q.append((x, y))
    while q:
        x, y = q.popleft()
        for dx, dy in _N4:
            nx, ny = x + dx, y + dy
            if 0 <= nx < w and 0 <= ny < h:
                j = ny * w + nx
                if mask[j] and not seen[j]:
                    seen[j] = 1
                    q.append((nx, ny))
    return seen


def clear_closed_holes(px, w, h):
    """返回 (holes_removed_mask, 统计列表)。只打穿面积达标的闭合纯白区。"""
    hw = _white_mask(px, w, h, HOLE_TOL, HOLE_SAT)
    outside = _flood_border(hw, w, h)
    kill = bytearray(w * h)
    visited = bytearray(w * h)
    stats = []
    for y in range(h):
        for x in range(w):
            i = y * w + x
            if not hw[i] or outside[i] or visited[i]:
                continue
            # 一个闭合纯白连通块
            visited[i] = 1
            q = deque([(x, y)])
            cells = []
            while q:
                cx, cy = q.popleft()
                cells.append((cx, cy))
                for dx, dy in _N4:
                    nx, ny = cx + dx, cy + dy
                    if 0 <= nx < w and 0 <= ny < h:
                        j = ny * w + nx
                        if hw[j] and not outside[j] and not visited[j]:
                            visited[j] = 1
                            q.append((nx, ny))
            if len(cells) >= HOLE_MIN_AREA:
                for cx, cy in cells:
                    kill[cy * w + cx] = 1
                xs = [c[0] for c in cells]
                ys = [c[1] for c in cells]
                stats.append((len(cells), min(xs), min(ys), max(xs) + 1, max(ys) + 1))
    stats.sort(reverse=True)
    return kill, stats


def build_alpha_mask(img):
    """母版 -> (alpha bytearray 0/255, 诊断 dict)。"""
    _, w, h, px = _read_rgb(img)
    bg = _white_mask(px, w, h, BG_TOL, BG_SAT)
    outside = _flood_border(bg, w, h)

    alpha = bytearray(w * h)
    for i in range(w * h):
        alpha[i] = 0 if outside[i] else 255

    hole_kill, holes = clear_closed_holes(px, w, h)
    n_hole = 0
    for i in range(w * h):
        if hole_kill[i] and alpha[i]:
            alpha[i] = 0
            n_hole += 1

    # 3 轮边缘抗锯齿灰白脱边净化（硬边）
    ring_total = 0
    per_round = []
    for _ in range(EDGE_ROUNDS):
        kill = []
        for y in range(h):
            row = y * w
            for x in range(w):
                i = row + x
                if alpha[i] == 0:
                    continue
                adj = False
                for dx, dy in _N8:
                    nx, ny = x + dx, y + dy
                    if 0 <= nx < w and 0 <= ny < h and alpha[ny * w + nx] == 0:
                        adj = True
                        break
                if not adj:
                    continue
                r, g, b = px[x, y]
                if min(r, g, b) >= EDGE_FLOOR and max(r, g, b) - min(r, g, b) <= EDGE_SAT:
                    kill.append(i)
        for i in kill:
            alpha[i] = 0
        ring_total += len(kill)
        per_round.append(len(kill))
        if not kill:
            break

    diag = {"holes": holes, "hole_px": n_hole, "ring_px": ring_total, "ring_per_round": per_round}
    return alpha, diag


def edge_gray_mask(alpha, w, h):
    """3 轮后仍然紧贴透明区的浅灰像素（用于暗化脱灰边）。"""
    m = bytearray(w * h)
    for y in range(h):
        row = y * w
        for x in range(w):
            i = row + x
            if alpha[i] == 0:
                continue
            for dx, dy in _N4:
                nx, ny = x + dx, y + dy
                if 0 <= nx < w and 0 <= ny < h and alpha[ny * w + nx] == 0:
                    m[i] = 1
                    break
    return m


def apply_alpha(img, alpha, gray_mask, gray_rgb_judge=True):
    """把统一 alpha 蒙版套到某一张同尺寸图上；顺带做灰边暗化（位置由母版蒙版决定，四张一致）。"""
    _, w, h, px = _read_rgb(img)
    out = bytearray(w * h * 4)
    for y in range(h):
        row = y * w
        for x in range(w):
            i = row + x
            o = i * 4
            r, g, b = px[x, y]
            a = alpha[i]
            if a:
                if gray_mask[i] and gray_rgb_judge:
                    if min(r, g, b) >= GRAY_FLOOR and max(r, g, b) - min(r, g, b) <= EDGE_SAT:
                        r = int(r * GRAY_FACTOR)
                        g = int(g * GRAY_FACTOR)
                        b = int(b * GRAY_FACTOR)
                out[o] = r
                out[o + 1] = g
                out[o + 2] = b
                out[o + 3] = 255
    from PIL import Image
    return Image.frombytes("RGBA", (w, h), bytes(out))


def alpha_bbox(alpha, w, h):
    l, t, r, b = w, h, -1, -1
    for y in range(h):
        row = y * w
        for x in range(w):
            if alpha[row + x]:
                if x < l:
                    l = x
                if x > r:
                    r = x
                if y < t:
                    t = y
                if y > b:
                    b = y
    if r < 0:
        return (0, 0, w, h)
    return (l, t, r + 1, b + 1)
