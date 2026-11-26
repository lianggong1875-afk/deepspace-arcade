# -*- coding: utf-8 -*-
"""阶段二：基于常态立绘的面部区域生成 3 张纯像素表情差分，diff mask 贴回母版。

设计要点（与芙蕾雅/char_portrait 管线一致）：
  1. 参考块是 3:2 真实内容裁切（与网关返回 1536x1024 同比例），模型无需重新构图，
     缩回原尺寸后像素级对齐。
  2. 贴回只发生在「五官带」（双眼 / 嘴下巴 / 左右太阳穴）之内，且只采用与母版差异超阈值的像素
     （差异掩膜 + 膨胀，再夹回带内）。
     => 头发、护目镜、颈环、夹克、肩线像素 100% 与母版逐字节相同，游戏内切表情不闪不跳。
  3. --reuse：复用已生成的 _work/raw_face_*.png，只重跑合成（不重复计费）。
"""
import os
import sys
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
MODS = os.path.dirname(os.path.dirname(HERE))                    # .../probably-stolen/mods
sys.path.insert(0, os.path.join(MODS, "freya", "_debug_archive"))
from gen_art_ref import edit_with_refs  # noqa: E402

WORK = os.path.join(HERE, "_work")
BASE = os.path.join(WORK, "raw_base.png")


def gen_edit(prompt, refs, out, size='1536x1024', tries=4):
    """网关偶发 502，就地重试（不重复扣费：只有成功才落盘）。"""
    import time
    last = None
    for i in range(tries):
        try:
            return edit_with_refs(prompt, refs, out, size=size)
        except Exception as e:                      # noqa: BLE001
            last = e
            wait = 8 * (i + 1)
            print("    第 %d 次失败: %s —— %ds 后重试" % (i + 1, str(e)[:120], wait), flush=True)
            time.sleep(wait)
    raise RuntimeError("生成失败: %s" % last)

# 3:2 面部区域（raw_base 绝对坐标），600x350 -> 用 600x400 保证 3:2
ZONE = (470, 200, 1070, 600)

# 五官带：只有这些矩形内的像素允许被表情重绘替换（膨胀后也会再夹回带内）
BANDS = [
    (620, 325, 745, 400),   # 观众左眼（常态半垂眼）
    (795, 320, 915, 395),   # 观众右眼
    (720, 435, 885, 500),   # 嘴（含棒棒糖）+ 下巴
    (615, 330, 675, 470),   # 左太阳穴（冷汗）
    (890, 320, 960, 470),   # 右太阳穴（冷汗）
]
FEATURES = (615, 320, 960, 500)   # 上面五条带的包围盒 = 贴回范围

DIFF_LO = 14        # 差异阈值：低于此值视为「没变」，保留母版像素
DILATE = 3          # 掩膜膨胀，吃掉旧五官描边残留

COMMON = """This is a crop taken from a high-detail pixel-art anime portrait of a cool cyber-gamer girl. Redraw ONLY her facial expression; everything else must stay pixel-identical.

ABSOLUTE FRAMING RULES (most important):
- Return the SAME crop at the SAME scale and SAME position. Do not zoom in, do not zoom out, do not re-frame, do not crop tighter, do not add extra margins, do not add a border, do not shift the face.
- Her pale silver-lavender hair, the choppy bangs and the long side locks must enter and leave the frame at exactly the same places as in the input.

RENDERING RULES:
- Keep the identical pixel-art rendering: crisp stair-stepped pixel edges, hard dark pixel outlines, flat cel shading, limited muted palette. NO anti-aliasing, NO blur, NO smooth airbrushed painting, NO 3D render.
- Keep the face shape, jaw, chin, small nose dot, skin tone, the purple-magenta streak in the bangs and ALL hair pixels unchanged.

FACE RULES:
- Eye color must stay bright gray-violet / blue-violet. Do not change it to red, gold, green or plain blue.
- Keep a thin lollipop stick with its small round pink candy resting at the corner of her mouth (do not delete it).
"""

PROMPTS = {
    "happy": COMMON + """
NEW EXPRESSION = rare, cocky delight (she is genuinely amused and proud of herself):
- both eyes brighten and widen slightly, lit up with lively crisp white catchlights, the lazy half-lidded look lifted into an eager confident look;
- the smirk opens into a triumphant upward grin, corners pulled up, a tiny hint of a white canine tooth;
- keep one eyeliner flick sharp and cool.
""",
    "sad": COMMON + """
NEW EXPRESSION = unimpressed, annoyed, deflated ("what a waste of my time"):
- eyelids drooping heavily, half-closed flat bored eyes looking slightly away, irises dimmed a little but still clearly gray-violet;
- mouth corners pulled down into a flat disappointed pout around the lollipop stick;
- tiny flat exhalation ticks near the mouth; absolutely no blush, no tears.
""",
    "afraid": COMMON + """
NEW EXPRESSION = sudden shock and fear:
- both eyes snapped wide open, enlarged with the pupils shrunk into small tight dots, bright white sclera showing all around the gray-violet irises;
- mouth dropped slightly open in a silent gasp, the lollipop stick slipping a little;
- two tiny single-pixel-art cold sweat drops on the temples, one on each side.
""",
}


def in_bands(x, y):
    for b in BANDS:
        if b[0] <= x < b[2] and b[1] <= y < b[3]:
            return True
    return False


def dilate(mask, times, w, h):
    cur = mask
    for _ in range(times):
        nxt = bytearray(w * h)
        for y in range(h):
            row = y * w
            for x in range(w):
                if cur[row + x]:
                    nxt[row + x] = 1
                elif ((x and cur[row + x - 1]) or (x + 1 < w and cur[row + x + 1])
                      or (y and cur[row - w + x]) or (y + 1 < h and cur[row + w + x])):
                    nxt[row + x] = 1
        cur = nxt
    return cur


def dmax(a, b):
    return max(abs(a[0] - b[0]), abs(a[1] - b[1]), abs(a[2] - b[2]))


def build(name, base_rgba, zone_ref_path, out_path, reuse=False):
    zl, zt, zr, zb = ZONE
    zw, zh = zr - zl, zb - zt
    raw = os.path.join(WORK, "raw_face_%s.png" % name)
    if not (reuse and os.path.exists(raw)):
        print("[%s] 生成表情面部块…" % name, flush=True)
        n = gen_edit(PROMPTS[name], [zone_ref_path], raw, size='1536x1024')
        print("    %d bytes -> %s" % (n, raw), flush=True)
    else:
        print("[%s] 复用 %s" % (name, raw), flush=True)

    gen = Image.open(raw).convert("RGB")
    gw, gh = gen.size
    ratio = zw / float(zh)
    if abs(gw / float(gh) - ratio) > 0.01:
        if gw / float(gh) > ratio:
            nw = int(round(gh * ratio))
            x0 = (gw - nw) // 2
            gen = gen.crop((x0, 0, x0 + nw, gh))
        else:
            nh = int(round(gw / ratio))
            y0 = (gh - nh) // 2
            gen = gen.crop((0, y0, gw, y0 + nh))
        print("    !! 返回比例 %sx%s，中心裁到 3:2" % (gw, gh), flush=True)
    gen = gen.resize((zw, zh), Image.Resampling.LANCZOS)

    base_zone = base_rgba.crop(ZONE).convert("RGB")
    bp, gp = base_zone.load(), gen.load()

    # 对齐健康度：只在「五官带之外」统计
    s = n_out = big = 0
    for y in range(zh):
        ay = y + zt
        for x in range(zw):
            if in_bands(x + zl, ay):
                continue
            d = dmax(bp[x, y], gp[x, y])
            s += d
            n_out += 1
            if d > DIFF_LO:
                big += 1
    avg = s / float(n_out)
    print("    带外平均差 %.2f/255，带外超阈值 %.1f%%" % (avg, 100.0 * big / n_out), flush=True)

    # 差异掩膜：仅五官带内
    fx0, fy0, fx1, fy1 = FEATURES
    fw, fh = fx1 - fx0, fy1 - fy0
    mask = bytearray(fw * fh)
    for y in range(fy0, fy1):
        for x in range(fx0, fx1):
            if in_bands(x, y) and dmax(bp[x - zl, y - zt], gp[x - zl, y - zt]) > DIFF_LO:
                mask[(y - fy0) * fw + (x - fx0)] = 1
    changed = sum(mask)
    mask = dilate(mask, DILATE, fw, fh)
    # 膨胀后再夹回五官带内：保证带外像素逐字节不动
    for y in range(fy0, fy1):
        for x in range(fx0, fx1):
            i = (y - fy0) * fw + (x - fx0)
            if mask[i] and not in_bands(x, y):
                mask[i] = 0
    final = sum(mask)
    print("    五官改变 %d px (%.1f%%) -> 膨胀后 %.1f%%"
          % (changed, 100.0 * changed / (fw * fh), 100.0 * final / (fw * fh)), flush=True)

    patch = base_rgba.crop(FEATURES).convert("RGBA")
    pp = patch.load()
    for y in range(fh):
        row = y * fw
        for x in range(fw):
            if mask[row + x]:
                src = gp[x + fx0 - zl, y + fy0 - zt]
                pp[x, y] = (src[0], src[1], src[2], 255)
    canvas = base_rgba.copy()
    canvas.paste(patch, (fx0, fy0))
    canvas.save(out_path)
    print("    -> %s" % out_path, flush=True)


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    reuse = "--reuse" in sys.argv
    only = args[0] if args else None
    base_rgba = Image.open(BASE).convert("RGBA")
    zone_ref = os.path.join(WORK, "zone_ref.png")
    base_rgba.crop(ZONE).convert("RGB").save(zone_ref)
    print("面部区域块 %dx%d (3:2) -> %s"
          % (ZONE[2] - ZONE[0], ZONE[3] - ZONE[1], zone_ref), flush=True)
    for name in ("happy", "sad", "afraid"):
        if only and name != only:
            continue
        build(name, base_rgba, zone_ref, os.path.join(WORK, "exp_%s.png" % name), reuse)


if __name__ == "__main__":
    main()
