# -*- coding: utf-8 -*-
"""
《深空电玩》银狼立绘口型 + 眨眼补丁生成器（确定性、4x4 逻辑像素严格对齐）。

设计原则：
  1. 绝不修改原始 4 张立绘（sw_portrait / sw_happy / sw_sad / sw_afraid），
     确保深空电玩 tests/texts 中的 SHA-256 黄金锁 100% 稳定。
  2. 原图 796x1088 为 199x272 逻辑像素精确 4x4 放大；本脚本所有像素均在
     199x272 逻辑网格上逐格绘制后再 4x4 放大，像素颗粒度与调色板 100% 同源。
  3. 仅输出单张紧凑图集 Textures/anim_sw.png + 自动同步坐标表 src/ArcPortraitAnimAtlas.cs，
     完全零文件权限（ModLoader 自动载入 mod.Textures["anim_sw"]）。
"""
import os
import argparse
import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
TEX_DIR = os.path.join(ROOT, "Textures")
OUT_ATLAS = os.path.join(TEX_DIR, "anim_sw.png")
OUT_CS = os.path.join(ROOT, "src", "ArcPortraitAnimAtlas.cs")

CELL = 4  # 银狼原画严格 4x4 逻辑像素

# 精确取自原画 sw_portrait / sw_sad / sw_afraid 的真实调色板
C_SKIN       = (254, 240, 234)
C_SKIN_WARM  = (255, 242, 234)
C_SKIN_SHADE = (242, 214, 210)
C_BLUSH_LID  = (224, 182, 182)
C_CREASE     = (186, 138, 138)
C_LASH_DARK  = (46, 30, 42)
C_LASH_MID   = (58, 38, 54)
C_LASH_SOFT  = (104, 86, 102)

C_LIP_DARK   = (117, 73, 91)    # sw_portrait / sw_afraid 原嘴线
C_LIP_SOFT   = (168, 120, 128)  # 唇角柔边
C_CAVITY     = (154, 94, 110)   # sw_afraid 上腔暗红
C_TONGUE     = (224, 148, 158)  # sw_afraid 粉红舌色
C_LIP_HI     = (248, 224, 222)  # 下唇微影

# 补丁逻辑矩形（199x272 坐标系，乘以 4 即原图像素）
# 眼部：gx=78..131 (w=54 -> 216px), gy=92..103 (h=12 -> 48px)
EYE_GRECT   = (78, 92, 54, 12)
# 嘴部：gx=99..110 (w=12 -> 48px), gy=115..121 (h=7 -> 28px)
MOUTH_GRECT = (99, 115, 12, 7)


def load_grid(fname):
    arr = np.array(Image.open(os.path.join(TEX_DIR, fname)).convert("RGBA"))
    # 取每个 4x4 块中心（验证 100% 纯块）
    return arr[2::CELL, 2::CELL, :].copy(), arr


def expand_patch(g_sub):
    """逻辑网格子块 (gh, gw, 4) -> 4x4 放大原图块 (gh*4, gw*4, 4)。"""
    return np.repeat(np.repeat(g_sub, CELL, axis=0), CELL, axis=1)


def is_hair_pixel(rgb):
    """识别压在眼睛上方的银狼灰紫刘海像素（保护刘海不被眼睑抹掉）。"""
    r, g, b = int(rgb[0]), int(rgb[1]), int(rgb[2])
    lum = (r + g + b) / 3.0
    # 灰紫/银灰发丝：B 显著大于 R，且亮度在 75..220 之间
    if b >= r + 10 and 70 <= lum <= 222:
        return True
    # 中间垂发深紫描边（非眼眶中心）
    return False


def build_sw_blink(g_expr, g_sad, expr_name):
    """
    以原画师 sw_sad 半闭眼为基准构造自然闭眼：
      - 严格保护压在眼前的两缕刘海（左眼 gx=85..86、右眼 gx=123..124 附近）
      - 上眼皮自然延展原画师 sw_sad 的肤色与双眼皮折痕
      - 闭合睫毛落在 gy=99..100（happy 微微上弯成笑眼弧，neutral/sad 利落酷感平弧）
    """
    gx0, gy0, gw, gh = EYE_GRECT
    out = g_expr[gy0:gy0 + gh, gx0:gx0 + gw].copy()

    # 两只眼的精确眼眶范围（逻辑坐标，对应 sw_sad vs sw_portrait 原画 diff）
    eye_spans = [
        # (x_start, x_end_inclusive, hair_cols)
        (80, 96, {85, 86}),     # 左眼（含压眼细发丝）
        (113, 129, {123, 124}), # 右眼（含压眼细发丝）
    ]

    for (ex0, ex1, hair_xs) in eye_spans:
        is_left = (ex0 < 100)
        for gx in range(ex0, ex1 + 1):
            lx = gx - gx0
            # 1) 把眼眶内部 gy=93..103 清理成柔和眼皮皮肤（保留压眼发丝！）
            for gy in range(93, 104):
                ly = gy - gy0
                orig = g_expr[gy, gx, :3]
                sad_px = g_sad[gy, gx, :3]

                # 外眼角极边保护（防止擦到鬓角头发）
                if (is_left and gx == ex0 and gy >= 98) or ((not is_left) and gx == ex1 and gy >= 98):
                    continue
                # 最内眼角下方保护（防止擦到鼻梁刘海尖）
                if (is_left and gx >= ex1 - 1 and gy >= 100) or ((not is_left) and gx <= ex0 + 1 and gy >= 100):
                    continue

                # gy=103 只清最内圈下眼眶残留的暗灰/眼影杂点，不碰正常皮肤
                if gy == 103:
                    if ex0 + 2 <= gx <= ex1 - 2 and int(orig[0]) < 240:
                        out[ly, lx, :3] = C_SKIN
                    continue

                # 若原本在 gy=93..96 是刘海灰紫发丝（不含纯黑眼线），完整保留！
                if gx in hair_xs and gy <= 96 and is_hair_pixel(sad_px):
                    out[ly, lx, :3] = sad_px
                    continue
                if gy <= 94 and is_hair_pixel(orig) and not (ex0 + 2 <= gx <= ex1 - 2):
                    continue

                # 上半区 gy=93..95：优先采用原画师 sw_sad 的真实上眼皮皮肤，剔除任何残留暗黑眼线点
                if gy <= 95:
                    sad_lum = (int(sad_px[0]) + int(sad_px[1]) + int(sad_px[2])) // 3
                    orig_lum = (int(orig[0]) + int(orig[1]) + int(orig[2])) // 3
                    if is_hair_pixel(sad_px) and gx in hair_xs:
                        out[ly, lx, :3] = sad_px
                    elif int(sad_px[0]) >= 215 and int(sad_px[0]) >= int(sad_px[2]):
                        out[ly, lx, :3] = sad_px
                    elif sad_lum < 150 or orig_lum < 210 or int(orig[2]) > int(orig[0]) + 6:
                        out[ly, lx, :3] = C_SKIN_WARM
                else:
                    # 下半区 gy=96..102：统一干净恢复肤色（消除全部眼球/虹膜/眼白/下眼影杂点）
                    if gx in hair_xs and gy == 96 and is_hair_pixel(sad_px):
                        out[ly, lx, :3] = sad_px
                    else:
                        out[ly, lx, :3] = C_SKIN

            # 2) 画精致的闭合睫毛弧线（2 格厚主睫毛 + 1 格柔影）
            span_w = float(ex1 - ex0)
            for gx in range(ex0, ex1 + 1):
                lx = gx - gx0
                # 归一化位置 t: 0=外眼角, 1=内眼角
                t = (gx - ex0) / span_w if is_left else (ex1 - gx) / span_w

                if expr_name == "happy":
                    # 轻松微扬笑眼弧：中间微拱向上 (gy=98..99)，两端略落 (gy=99..100)
                    cy = 99.3 - 1.15 * np.sin(np.pi * t)
                elif expr_name == "sad":
                    # 低垂略平闭眼：中段落在 gy=100，外眼角微垂
                    cy = 99.6 + 0.45 * (1.0 - t)
                else:
                    # neutral：银狼招牌酷感利落平微弧，中段略向下弯 (gy=99..100)
                    cy = 99.0 + 0.75 * np.sin(np.pi * t)

                yi = int(round(cy))
                ly = yi - gy0

                # 压眼发丝处睫毛轻微透暗融合，保持发丝层次
                if gx in hair_xs and is_hair_pixel(g_sad[96, gx, :3]):
                    out[ly, lx, :3] = C_LASH_MID
                    continue

                # 睫毛两端（t<0.08 或 t>0.92）收细为 1 格深线 + 柔角
                if t < 0.08:
                    out[ly, lx, :3] = C_LASH_DARK
                    if ly - 1 >= 0:
                        out[ly - 1, lx, :3] = C_LASH_SOFT
                elif t > 0.92:
                    out[ly, lx, :3] = C_LASH_SOFT
                else:
                    out[ly, lx, :3] = C_LASH_DARK
                    if ly - 1 >= 0 and (0.14 <= t <= 0.86):
                        out[ly - 1, lx, :3] = C_LASH_MID
                    if ly + 1 < gh and (0.20 <= t <= 0.80):
                        out[ly + 1, lx, :3] = C_SKIN_SHADE

            # 3) 双眼皮淡折痕（在睫毛上方 3 格，沿眼睑走势，避开刘海发丝）
            for gx in range(ex0 + 3, ex1 - 2):
                if gx in hair_xs:
                    continue
                lx = gx - gx0
                t = (gx - ex0) / span_w if is_left else (ex1 - gx) / span_w
                crease_y = 96 if expr_name == "happy" else 97
                ly = crease_y - gy0
                if 0 <= ly < gh and int(out[ly, lx, 0]) > 230:
                    out[ly, lx, :3] = C_BLUSH_LID if (t < 0.25 or t > 0.75) else C_CREASE

    return expand_patch(out)


def render_mouth_pattern(g_expr, pattern):
    """
    把 7x12 的精确像素图案写入嘴部逻辑矩形 (gx=99..110, gy=115..121)。
    '.' 使用该图嘴周真实肤色（无缝融合，零色差）。
    """
    gx0, gy0, gw, gh = MOUTH_GRECT
    out = g_expr[gy0:gy0 + gh, gx0:gx0 + gw].copy()
    # 从嘴部矩形最顶行采样该图真实局部肤色
    local_skin = tuple(int(v) for v in np.median(out[0, :, :3], axis=0))
    cmap = {
        '.': local_skin,
        '#': C_LIP_DARK,
        's': C_LIP_SOFT,
        'd': C_CAVITY,
        'o': C_TONGUE,
        '_': C_LIP_HI,
    }
    assert len(pattern) == gh, f"expected {gh} rows, got {len(pattern)}"
    for ly, row in enumerate(pattern):
        assert len(row) == gw, f"row {ly} expected {gw} cols, got {len(row)}"
        for lx, ch in enumerate(row):
            if ch == ' ':
                continue
            out[ly, lx, :3] = cmap[ch]
    return expand_patch(out)


# =========================================================================
# 银狼 4 种表情的逐格精绘口型表（12 列 x 7 行，对应 gx=99..110, gy=115..121）
# 原画参考：
#   neutral 闭口在 gy=117 (row 2), cols 2..7 (s####s)
#   happy   微笑在 gy=116..118 (rows 1..3), cols 1..8
#   sad     倒弧在 gy=117..119 (rows 2..4), cols 1..8
#   afraid  张口在 gy=116..119 (rows 1..4), cols 2..7
# =========================================================================
MOUTH_PATTERNS = {
    "sw_portrait": {
        # 原图即 m0 (闭口一字)，以下为 m1 / m2 / m3
        "m1": [
            "............",
            "............",
            "...s####s...",
            "...#dddd#...",
            "....s##s....",
            "............",
            "............",
        ],
        "m2": [
            "............",
            "....####....",
            "..s#dddd#s..",
            "...#oooo#...",
            "....####....",
            ".....__.....",
            "............",
        ],
        "m3": [
            "............",
            "...s####s...",
            "..#dddddd#..",
            "..#doooqd#..".replace("q", "o"),
            "...#oooo#...",
            "....s##s....",
            ".....__.....",
        ],
    },
    "sw_happy": {
        # 原图即 m0 (甜酷微笑)，以下为 m1 / m2 / m3（嘴角微扬的开心说话！）
        "m1": [
            "............",
            "..s......s..",
            "...######...",
            "...sdddds...",
            "....s##s....",
            "............",
            "............",
        ],
        "m2": [
            "............",
            "..s######s..",
            "..#dddddd#..",
            "...#oooo#...",
            "....s##s....",
            ".....__.....",
            "............",
        ],
        "m3": [
            "............",
            ".s########s.",
            "..#dddddd#..",
            "..#doooqd#..".replace("q", "o"),
            "...#oooo#...",
            "....s##s....",
            ".....__.....",
        ],
    },
    "sw_sad": {
        # 原图即 m0 (倒弧不爽/无奈)，以下为 m1 / m2 / m3（嘴角略垂）
        "m1": [
            "............",
            "............",
            "....####....",
            "...#dddd#...",
            "...s####s...",
            "............",
            "............",
        ],
        "m2": [
            "............",
            "....####....",
            "...#dddd#...",
            "..#doooqd#..".replace("q", "o"),
            "..s.####.s..",
            "............",
            "............",
        ],
        "m3": [
            "............",
            "...s####s...",
            "..#dddddd#..",
            "..#doooqd#..".replace("q", "o"),
            "..s#oooo#s..",
            "....s##s....",
            "............",
        ],
    },
    "sw_afraid": {
        # 原图本身已是张嘴（约等于 m2），生成 m0(抿嘴) / m1(小张) / m3(大张惊呼)
        "m0": [
            "............",
            "............",
            "....s##s....",
            "...s####s...",
            "............",
            "............",
            "............",
        ],
        "m1": [
            "............",
            "............",
            "....####....",
            "...#dddd#...",
            "....s##s....",
            "............",
            "............",
        ],
        "m3": [
            "............",
            "...s####s...",
            "..#dddddd#..",
            "..#doooqd#..".replace("q", "o"),
            "..#doooqd#..".replace("q", "o"),
            "...s####s...",
            ".....__.....",
        ],
    },
}


def pack_atlas(patches):
    """
    把补丁按行紧密装箱成单张 RGBA 图集（pad=2px 防任何边界渗色）。
    返回 (atlas_rgba, placements_dict[name -> (sx, sy_top, w, h)])。
    """
    pad = 2
    max_w = 512
    x, y, row_h = pad, pad, 0
    placements = {}
    items = sorted(patches.items(), key=lambda kv: (-kv[1].shape[0], -kv[1].shape[1], kv[0]))
    for name, arr in items:
        h, w = arr.shape[:2]
        if x + w + pad > max_w and x > pad:
            x = pad
            y += row_h + pad
            row_h = 0
        placements[name] = (x, y, w, h)
        x += w + pad
        if h > row_h:
            row_h = h
    atlas_w = max(px + pw + pad for px, py, pw, ph in placements.values())
    atlas_h = y + row_h + pad
    atlas = np.zeros((atlas_h, atlas_w, 4), dtype=np.uint8)
    for name, arr in patches.items():
        px, py, pw, ph = placements[name]
        atlas[py:py + ph, px:px + pw] = arr
    return atlas, placements


def render_preview(preview_dir):
    os.makedirs(preview_dir, exist_ok=True)
    try:
        font = ImageFont.truetype("C:/Windows/Fonts/consola.ttf", 14)
    except Exception:
        font = ImageFont.load_default()

    g_sad, _ = load_grid("sw_sad.png")
    eye_px = tuple(v * CELL for v in EYE_GRECT)
    mouth_px = tuple(v * CELL for v in MOUTH_GRECT)

    # 脸部近景裁剪框 (272..552, 336..504) -> 280x168，2x 显示
    fx0, fy0, fx1, fy1 = 272, 336, 552, 504
    scale = 2
    cw, ch = (fx1 - fx0) * scale, (fy1 - fy0) * scale

    rows_imgs = []
    patches = {}

    exprs = [
        ("sw_portrait", "neutral", True,  ["m1", "m2", "m3"]),
        ("sw_happy",    "happy",   True,  ["m1", "m2", "m3"]),
        ("sw_sad",      "sad",     True,  ["m1", "m2", "m3"]),
        ("sw_afraid",   "afraid",  False, ["m0", "m1", "m3"]),
    ]

    for sprite_key, expr_name, has_blink, mkeys in exprs:
        g_cur, full = load_grid(sprite_key + ".png")
        cells = [("base", full.copy())]

        if has_blink:
            blk = build_sw_blink(g_cur, g_sad, expr_name)
            patches[f"{sprite_key}_blink"] = blk
            comp = full.copy()
            ex, ey, ew, eh = eye_px
            comp[ey:ey + eh, ex:ex + ew] = blk
            cells.append(("blink", comp))
        else:
            cells.append(("(no blink)", full.copy()))

        for mk in mkeys:
            mp = render_mouth_pattern(g_cur, MOUTH_PATTERNS[sprite_key][mk])
            patches[f"{sprite_key}_{mk}"] = mp
            comp = full.copy()
            mx, my, mw, mh = mouth_px
            comp[my:my + mh, mx:mx + mw] = mp
            cells.append((mk, comp))

        row = Image.new("RGB", (len(cells) * (cw + 6) + 6, ch + 26), (18, 18, 24))
        d = ImageDraw.Draw(row)
        for idx, (lbl, comp) in enumerate(cells):
            crop = Image.fromarray(comp[fy0:fy1, fx0:fx1], "RGBA").convert("RGB")
            crop = crop.resize((cw, ch), Image.NEAREST)
            ox = 6 + idx * (cw + 6)
            row.paste(crop, (ox, 22))
            d.text((ox + 4, 3), f"{sprite_key} : {lbl}", fill=(255, 228, 130), font=font)
        rows_imgs.append(row)

    total_h = sum(r.height for r in rows_imgs) + 8
    sheet = Image.new("RGB", (rows_imgs[0].width, total_h), (12, 12, 16))
    yy = 4
    for r in rows_imgs:
        sheet.paste(r, (0, yy))
        yy += r.height
    prev_path = os.path.join(preview_dir, "preview_sw.png")
    sheet.save(prev_path, "PNG")

    atlas, placements = pack_atlas(patches)
    return atlas, placements, prev_path


def write_cs_atlas(atlas_h, placements):
    """生成 ArcPortraitAnimAtlas.cs（Unity 左下角原点坐标，零手抄误差）。"""
    img_h = 1088
    eye_x, eye_top, eye_w, eye_h = (v * CELL for v in EYE_GRECT)
    eye_unity_y = img_h - eye_top - eye_h
    m_x, m_top, m_w, m_h = (v * CELL for v in MOUTH_GRECT)
    m_unity_y = img_h - m_top - m_h

    def rect_expr(key):
        if key not in placements:
            return "default(PatchRect)"
        sx, sy_top, w, h = placements[key]
        sy_unity = atlas_h - sy_top - h
        return f"new PatchRect({sx}, {sy_unity}, {w}, {h})"

    lines = [
        "// <auto-generated> 由 art/gen_portrait_anim.py 自动生成，请勿手改坐标。",
        "namespace DeepSpaceArcade",
        "{",
        "    internal readonly struct PatchRect",
        "    {",
        "        internal readonly int X, Y, W, H;",
        "        internal bool Valid { get { return W > 0 && H > 0; } }",
        "        internal PatchRect(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }",
        "    }",
        "",
        "    internal sealed class PortraitAnimSpec",
        "    {",
        "        internal readonly string SpriteKey;",
        "        internal readonly string AtlasKey;",
        "        internal readonly int BaseW, BaseH;",
        "        internal readonly int EyeDstX, EyeDstY;",
        "        internal readonly PatchRect Blink;",
        "        internal readonly int MouthDstX, MouthDstY;",
        "        internal readonly bool BaseMouthOpen;",
        "        internal readonly PatchRect M0, M1, M2, M3;",
        "",
        "        internal PortraitAnimSpec(",
        "            string spriteKey, string atlasKey, int baseW, int baseH,",
        "            int eyeDstX, int eyeDstY, PatchRect blink,",
        "            int mouthDstX, int mouthDstY, bool baseMouthOpen,",
        "            PatchRect m0, PatchRect m1, PatchRect m2, PatchRect m3)",
        "        {",
        "            SpriteKey = spriteKey; AtlasKey = atlasKey; BaseW = baseW; BaseH = baseH;",
        "            EyeDstX = eyeDstX; EyeDstY = eyeDstY; Blink = blink;",
        "            MouthDstX = mouthDstX; MouthDstY = mouthDstY; BaseMouthOpen = baseMouthOpen;",
        "            M0 = m0; M1 = m1; M2 = m2; M3 = m3;",
        "        }",
        "    }",
        "",
        "    internal static class ArcPortraitAnimAtlas",
        "    {",
        "        internal static readonly PortraitAnimSpec[] Specs =",
        "        {",
    ]
    defs = [
        ("sw_portrait", False, "sw_portrait_blink", None, "sw_portrait_m1", "sw_portrait_m2", "sw_portrait_m3"),
        ("sw_happy",    False, "sw_happy_blink",    None, "sw_happy_m1",    "sw_happy_m2",    "sw_happy_m3"),
        ("sw_sad",      False, "sw_sad_blink",      None, "sw_sad_m1",      "sw_sad_m2",      "sw_sad_m3"),
        ("sw_afraid",   True,  None, "sw_afraid_m0", "sw_afraid_m1", None, "sw_afraid_m3"),
    ]
    for sp, open_base, blk, m0, m1, m2, m3 in defs:
        lines.append(
            f'            new PortraitAnimSpec("{sp}", "anim_sw", 796, 1088, '
            f'{eye_x}, {eye_unity_y}, {rect_expr(blk) if blk else "default(PatchRect)"}, '
            f'{m_x}, {m_unity_y}, {"true" if open_base else "false"}, '
            f'{rect_expr(m0) if m0 else "default(PatchRect)"}, '
            f'{rect_expr(m1) if m1 else "default(PatchRect)"}, '
            f'{rect_expr(m2) if m2 else "default(PatchRect)"}, '
            f'{rect_expr(m3) if m3 else "default(PatchRect)"}),'
        )
    lines += [
        "        };",
        "    }",
        "}",
        "",
    ]
    with open(OUT_CS, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--preview", default=r"D:\0深空当铺模组开发\缓存文件夹\face-inspect\prev_v2")
    ap.add_argument("--write", action="store_true", help="写出 Textures/anim_sw.png 与 src/ArcPortraitAnimAtlas.cs")
    args = ap.parse_args()

    atlas, placements, prev_path = render_preview(args.preview)
    print(f"Silver Wolf preview: {prev_path}")
    print(f"Atlas size: {atlas.shape[1]}x{atlas.shape[0]}, patches={len(placements)}")
    if args.write:
        Image.fromarray(atlas, "RGBA").save(OUT_ATLAS, "PNG", optimize=True)
        write_cs_atlas(atlas.shape[0], placements)
        sz = os.path.getsize(OUT_ATLAS)
        print(f"Wrote {OUT_ATLAS} ({sz/1024:.1f} KB) and {OUT_CS}")


if __name__ == "__main__":
    main()
