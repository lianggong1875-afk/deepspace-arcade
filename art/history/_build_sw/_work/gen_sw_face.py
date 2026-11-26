# -*- coding: utf-8 -*-
"""银狼三表情差分：只重绘「眼(含眉)」「嘴」两块，零位移贴回母版。

产量：
  _raw/sw_face_<expr>.png   —— 模型原始脸部重绘（1536x1024，3:2）
  sw_diff_<expr>.png        —— 已贴回的完整立绘（白底，未抠图）
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFilter, ImageChops

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, r"D:\0TavernWeave\probably-stolen\mods\freya\_debug_archive")
from gen_art_ref import edit_with_refs  # noqa: E402

RAW = os.path.join(HERE, "_raw")
os.makedirs(RAW, exist_ok=True)

BASE = os.path.join(HERE, "sw_base_raw.png")
FACE_BOX = (527, 200, 1052, 550)      # 525x350, exactly 3:2
EYE_RECT = (652, 316, 928, 408)       # 眉 + 双眼
MOUTH_RECT = (742, 404, 836, 452)     # 鼻下 + 嘴 + 下巴弧顶
FEATHER = 7

IDENT = (
    "This is a close-up of the face of a pixel-art half-body portrait of Silver Wolf "
    "(Honkai: Star Rail). Only retouch the facial expression. "
    "STRICT: keep the exact same head position, same framing, same face shape and jaw line, "
    "same pale skin tone, same COLD SILVER-GREY eye colour (never red, never green, never pink, never purple), "
    "same silver-grey hair with icy-blue tips, same diagonal bangs and side locks, "
    "same forehead holographic goggles (cyan dotted left half / neon purple right half), "
    "same fluffy pale fur collar and blue lapel below the chin, "
    "and the same flat pure white background. Do not move, resize, rotate or re-crop anything. "
    "Rendering must stay crisp chunky PIXEL ART with a dark outline, hard pixel stair-steps, no blur, no airbrush. "
    "No text, no watermark, no extra props, no added objects. "
    "EXPRESSION: "
)

PROMPTS = {
    "happy": (
        "a confident, smug, genuinely pleased look — eyes lifted and brightened with a warm smile, "
        "slight upward curve of the lower eyelids, eyebrows relaxed and a touch raised, "
        "mouth curved into a natural self-assured smirk, corners clearly turned up. "
        "Charming and clean, not exaggerated, not distorted, teeth mostly hidden."
    ),
    "sad": (
        "a bored, let-down, resigned look — eyelids drooping and half lowered over the eyes, "
        "inner eyebrows slightly raised and pinched, gaze falling downcast, "
        "mouth slack with the corners pulled down in a small sighing frown. "
        "Muted and deflated, still elegant, no tears."
    ),
    "afraid": (
        "a startled, shocked, panicked look — the cold silver-grey eyes snapped wide open with "
        "shrunken pupils, eyebrows shot up high, mouth slightly open in a small gasp, "
        "and one single small pixel-art sweat drop on the side of her cheek. "
        "Still the same character, no crying, no screaming, no extra objects."
    ),
}


def mask_rect(size, feather):
    w, h = size
    m = Image.new("L", (w, h), 0)
    d = ImageDraw.Draw(m)
    d.rectangle([feather, feather, w - 1 - feather, h - 1 - feather], fill=255)
    return m.filter(ImageFilter.GaussianBlur(feather * 0.55))


def best_offset(gen, base_face, rng=16, step=2, samp=4):
    """求 gen 内容相对母版脸框的平移量 (sx, sy)，使 gen(x+sx) ≈ base(x)。

    只在细节丰富的区域（非纯白、非纯肤色）上取样，避免大片平坦背景主导。
    """
    g = gen.convert("L")
    b = base_face.convert("L")
    gw, gh = g.size
    gp, bp = g.load(), b.load()
    # 取样点：母版上灰度方差较大的位置（描边/头发/护目镜），避免平坦区域
    pts = []
    for y in range(6, gh - 6, samp):
        for x in range(6, gw - 6, samp):
            v = bp[x, y]
            if abs(bp[x + 1, y] - v) > 12 or abs(bp[x, y + 1] - v) > 12:
                pts.append((x, y))
    if len(pts) > 20000:
        pts = pts[:: len(pts) // 20000 + 1]
    best = (0, 0, 1e18)
    for sy in range(-rng, rng + 1, step):
        for sx in range(-rng, rng + 1, step):
            tot = 0
            n = 0
            gx = gp
            for (x, y) in pts:
                xx, yy = x + sx, y + sy
                if 0 <= xx < gw and 0 <= yy < gh:
                    tot += abs(gx[xx, yy] - bp[x, y])
                    n += 1
            if n > len(pts) * 0.9:
                score = tot / float(n)
                if score < best[2]:
                    best = (sx, sy, score)
    return best


def main(only=None):
    base = Image.open(BASE).convert("RGBA")
    W, H = base.size
    l, t, r, b = FACE_BOX
    fw, fh = r - l, b - t
    face_ref = os.path.join(RAW, "face_ref_base.png")
    base.crop(FACE_BOX).convert("RGB").save(face_ref)
    base_face = Image.open(face_ref).convert("RGB")

    report = {}
    for name, expr in PROMPTS.items():
        if only and name != only:
            continue
        out_raw = os.path.join(RAW, "sw_face_%s.png" % name)
        if not (os.path.exists(out_raw) and os.path.getsize(out_raw) > 10000):
            print("[%s] 生成中…" % name, flush=True)
            edit_with_refs(IDENT + expr, [face_ref], out_raw, size="1536x1024")
        else:
            print("[%s] 复用 %s" % (name, os.path.basename(out_raw)), flush=True)

        gen = Image.open(out_raw).convert("RGB")
        if gen.size != (fw, fh):
            gen = gen.resize((fw, fh), Image.LANCZOS)
        ox, oy, score = best_offset(gen, base_face)
        print("    对齐偏移 dx=%d dy=%d (mae=%.2f)" % (ox, oy, score), flush=True)

        gen_full = Image.new("RGB", (W, H), (255, 255, 255))
        gen_full.paste(gen, (l - ox, t - oy))

        canvas = base.copy()
        for rect in (EYE_RECT, MOUTH_RECT):
            rw, rh = rect[2] - rect[0], rect[3] - rect[1]
            patch = gen_full.crop(rect)
            canvas.paste(patch, (rect[0], rect[1]), mask_rect((rw, rh), FEATHER))

        dst = os.path.join(HERE, "sw_diff_%s.png" % name)
        canvas.save(dst)

        # 自检：贴回框以外必须 0 差异
        diff = ImageChops.difference(canvas.convert("RGB"), base.convert("RGB")).convert("L")
        mask = Image.new("L", (W, H), 255)
        dm = ImageDraw.Draw(mask)
        for rect in (EYE_RECT, MOUTH_RECT):
            dm.rectangle([rect[0] - 2, rect[1] - 2, rect[2] + 1, rect[3] + 1], fill=0)
        d2 = Image.composite(diff, Image.new("L", (W, H), 0), mask)
        outside = d2.getbbox()
        changed = sum(1 for v in d2.getdata() if v)
        report[name] = (dst, outside, changed)
        print("    -> %s  框外差异像素=%d  bbox=%s" % (os.path.basename(dst), changed, outside), flush=True)

    return report


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else None)
