# -*- coding: utf-8 -*-
"""阶段三：抠图 + 统一画布 + 两张验收图（2x2 总览 / 2x2 面部特写）。

抠图（详见 sw_cut.py）：
  * 四边 flood-fill 清纯白背景；
  * 发丝 / 护目镜 / 手臂 / 内搭围住的闭合纯白孔洞单独分组，面积达标整块打穿；
  * 3 轮边缘抗锯齿灰白脱边净化（亮且低彩度 -> alpha=0 硬边）+ 残留浅灰边缘暗化。

统一画布：
  四张成品共用「母版算出的同一份 alpha 蒙版 + 同一个裁剪框」，高度落在 1000~1050px
  （与 freya_portrait.png 1001px 同体系），水平对称留白、顶部留白 5px 不裁切。
  全程 0 重采样 —— 像素方格保持原始大小，不引入插值模糊。
"""
import os
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
import sys
sys.path.insert(0, HERE)
import sw_cut  # noqa: E402

WORK = os.path.join(HERE, "_work")
MODS = os.path.dirname(os.path.dirname(HERE))
OUT_DIR = os.path.join(MODS, "arcade", "Textures", "silverwolf")
SHOTS = r"D:\0TavernWeave\probably-stolen\shots"
SHEET = os.path.join(SHOTS, "sw_pixel_portraits_sheet.png")
FACE_SHEET = os.path.join(SHOTS, "sw_pixel_portraits_faces.png")

PAD_X = 16
PAD_TOP = 5
CANVAS_H_MIN = 1000
CANVAS_H_MAX = 1050

FACE_CROP_RAW = (585, 265, 985, 565)   # 面部特写裁剪框（raw_base 绝对坐标）
FACE_ZOOM = 2

SRC = [("sw_portrait", "raw_base.png"),
       ("sw_happy", "exp_happy.png"),
       ("sw_sad", "exp_sad.png"),
       ("sw_afraid", "exp_afraid.png")]

DARK = (35, 40, 46)      # #23282E


def geometry(alpha, w, h):
    l, t, r, b = sw_cut.alpha_bbox(alpha, w, h)
    cl = max(0, l - PAD_X)
    cr = min(w, r + PAD_X)
    top = max(0, t - PAD_TOP)
    content_h = b - top
    if content_h < CANVAS_H_MIN:
        top = max(0, t - (CANVAS_H_MIN - (b - t)))   # 尽量多留顶部空白，底部补齐
        content_h = b - top
        canvas_h = CANVAS_H_MIN
    elif content_h > CANVAS_H_MAX:
        top = t
        content_h = b - top
        canvas_h = min(content_h, CANVAS_H_MAX)
    else:
        canvas_h = content_h
    return cl, cr, top, b, content_h, canvas_h


def font(size):
    try:
        return ImageFont.truetype("C:/Windows/Fonts/consola.ttf", size)
    except Exception:
        return ImageFont.load_default()


def make_sheet(items, canvas_size, out_path):
    """2x2 网格，深空当铺柜台暗色 #23282E 衬底，用于检查透明边缘与白边残留。"""
    cw, ch = canvas_size
    gap, margin, label_h = 28, 28, 46
    W = margin * 2 + cw * 2 + gap
    H = margin * 2 + (ch + label_h) * 2 + gap
    sheet = Image.new("RGB", (W, H), DARK)
    d = ImageDraw.Draw(sheet)
    f = font(30)
    for idx, (title, path) in enumerate(items):
        col, row = idx % 2, idx // 2
        x = margin + col * (cw + gap)
        y = margin + row * (ch + label_h + gap) + label_h
        cell = Image.open(path).convert("RGBA")
        bg = Image.new("RGBA", (cw, ch), DARK + (255,))
        bg.alpha_composite(cell)
        sheet.paste(bg.convert("RGB"), (x, y))
        d.text((x + 2, y - label_h + 6), title, fill=(150, 205, 220), font=f)
        d.rectangle([x - 1, y - 1, x + cw, y + ch], outline=(58, 66, 76))
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    sheet.save(out_path)
    return sheet.size


def make_face_sheet(items, crop_box, zoom, out_path):
    """2x2 面部近邻放大特写：检查神态、像素质感、表情差分接缝。"""
    cw = (crop_box[2] - crop_box[0]) * zoom
    ch = (crop_box[3] - crop_box[1]) * zoom
    gap, margin, label_h = 24, 24, 44
    W = margin * 2 + cw * 2 + gap
    H = margin * 2 + (ch + label_h) * 2 + gap
    sheet = Image.new("RGB", (W, H), DARK)
    d = ImageDraw.Draw(sheet)
    f = font(28)
    for idx, (title, path) in enumerate(items):
        col, row = idx % 2, idx // 2
        x = margin + col * (cw + gap)
        y = margin + row * (ch + label_h + gap) + label_h
        cell = Image.open(path).convert("RGBA").crop(crop_box)
        cell = cell.resize((cw, ch), Image.Resampling.NEAREST)
        bg = Image.new("RGBA", (cw, ch), DARK + (255,))
        bg.alpha_composite(cell)
        sheet.paste(bg.convert("RGB"), (x, y))
        d.text((x + 2, y - label_h + 6), title, fill=(150, 205, 220), font=f)
        d.rectangle([x - 1, y - 1, x + cw, y + ch], outline=(58, 66, 76))
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    sheet.save(out_path)
    return sheet.size


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(SHOTS, exist_ok=True)

    master = Image.open(os.path.join(WORK, SRC[0][1]))
    W, H = master.size
    alpha, diag = sw_cut.build_alpha_mask(master)
    print("母版 %dx%d" % (W, H))
    print("  四边 flood-fill 完成；闭合孔洞 %d 块（打穿 %d px）"
          % (len(diag["holes"]), diag["hole_px"]))
    for area, x0, y0, x1, y1 in diag["holes"][:8]:
        print("    孔洞 area=%d bbox=(%d,%d,%d,%d)" % (area, x0, y0, x1, y1))
    print("  边缘脱边净化 %d px，逐轮=%s" % (diag["ring_px"], diag["ring_per_round"]))

    gray = sw_cut.edge_gray_mask(alpha, W, H)
    cl, cr, top, b, content_h, canvas_h = geometry(alpha, W, H)
    cw = cr - cl
    print("  alpha bbox=%s -> 统一裁剪框 x[%d,%d) y[%d,%d) 画布 %dx%d（内容高 %d）"
          % (sw_cut.alpha_bbox(alpha, W, H), cl, cr, top, b, cw, canvas_h, content_h))

    for name, fn in SRC:
        src = Image.open(os.path.join(WORK, fn))
        cut = sw_cut.apply_alpha(src, alpha, gray)
        canvas = Image.new("RGBA", (cw, canvas_h), (0, 0, 0, 0))
        canvas.paste(cut.crop((cl, top, cr, b)), (0, 0))
        dst = os.path.join(OUT_DIR, name + ".png")
        canvas.save(dst)
        print("  写出 %-32s %dx%d" % (os.path.basename(dst), canvas.size[0], canvas.size[1]))

    items = [("NORMAL  sw_portrait", os.path.join(OUT_DIR, "sw_portrait.png")),
             ("HAPPY   sw_happy", os.path.join(OUT_DIR, "sw_happy.png")),
             ("SAD     sw_sad", os.path.join(OUT_DIR, "sw_sad.png")),
             ("AFRAID  sw_afraid", os.path.join(OUT_DIR, "sw_afraid.png"))]
    size = make_sheet(items, (cw, canvas_h), SHEET)
    print("\n总览图 %s  %dx%d" % (SHEET, size[0], size[1]))

    face_box = (FACE_CROP_RAW[0] - cl, FACE_CROP_RAW[1] - top,
                FACE_CROP_RAW[2] - cl, FACE_CROP_RAW[3] - top)
    fsize = make_face_sheet(items, face_box, FACE_ZOOM, FACE_SHEET)
    print("面部特写图 %s  %dx%d  (canvas 内裁剪框 %s)"
          % (FACE_SHEET, fsize[0], fsize[1], face_box))

    ref = r"D:\0TavernWeave\probably-stolen\mods\freya\Textures\freya_portrait.png"
    im = Image.open(ref)
    print("参考 freya_portrait.png %dx%d" % (im.size[0], im.size[1]))


if __name__ == "__main__":
    main()
