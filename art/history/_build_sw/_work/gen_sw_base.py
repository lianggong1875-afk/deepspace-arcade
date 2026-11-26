# -*- coding: utf-8 -*-
"""银狼（Silver Wolf / 崩坏：星穹铁道）深空当铺像素半身立绘 —— 母版生成。

严格以三张真实参考图驱动：
  Image 1  ref_sw_front_crop.png  官方正面游戏模型上半身（造型/服装结构/配饰的权威）
  Image 2  ref_sw_splash_white.png 官方立绘白底（脑后巨大灰蓝螺旋钻头卷高马尾 + 配色细节权威）
  Image 3  ref_style_orlando_white.png 深空当铺高密度像素风格板（只借风格，禁止抄脸/发型/服装）
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, r"D:\0TavernWeave\probably-stolen\mods\freya\_debug_archive")
from gen_art_ref import edit_with_refs  # noqa: E402

W = HERE
REF1 = os.path.join(W, "ref_sw_front_crop.png")
REF2 = os.path.join(W, "ref_sw_splash_white.png")
REF3 = os.path.join(W, "ref_style_orlando_white.png")

PROMPT = """You are given three reference images. Read their roles exactly:

· Image 1 = OFFICIAL front-view in-game 3D model of Silver Wolf from Honkai: Star Rail, cropped from the top of her hair ornament down to her shorts' gamepad belt. It is the ABSOLUTE AUTHORITY for her costume construction, silhouette, proportions and every accessory. Copy it faithfully. IGNORE its dark starry night background completely.
· Image 2 = OFFICIAL splash illustration of the same character on white. It is the authority for the huge silver-grey-with-icy-blue DRILL-CURL high ponytail behind her head and for the blue/purple colour details. Her giant spiral drill-curl ponytail is partly hidden behind her head in Image 1, so use Image 2 to render it correctly, hanging down behind her right shoulder toward the LEFT side of the picture.
· Image 3 = STYLE REFERENCE ONLY. Borrow nothing but the pixel-art rendering: high pixel density, confident single-pass dark outline around the whole silhouette, chunky solid pixel clusters, hard-edged shading with a small limited palette, tiny bright specular dots, crisp readable eyes. NEVER copy Image 3's face shape, hair, hair ornaments, sailor uniform, ribbon, colour scheme or pose. The character must be 100% Silver Wolf, not the girl in Image 3.

TASK
Redraw the character of Image 1 as a PIXEL-ART half-body (waist-up) character portrait in the rendering style of Image 3, for a deep-space pawnshop counter display.
· Front view, symmetrical, facing the viewer, looking straight into the camera.
· Centre her horizontally; her whole hair ornament must be inside the canvas with clear empty margin above it (never touching the top edge).
· The bottom edge cuts off naturally at her hip / waist belt, exactly like the half-body cropping of Image 3, so the shorts are barely visible.
· Both upper arms and both forearms are fully visible inside the frame at her sides.
· Background: FLAT PURE WHITE #FFFFFF everywhere, nothing else — no stars, no nebula, no gradient, no floor, no shadow, no frame, no text, no watermark.

CHARACTER BIBLE — every item below must be drawn exactly as described, no free improvisation, no substitutions:
1) HAIR ORNAMENT: standing upright on top of her head, a large polka-dot BOW shaped like a pair of rabbit ears — two tall pointed ribbon loops, black base with a gradient of electric blue round polka dots, with small silver-white geometric hair clasps at its base. This bow is her most iconic silhouette element; make it tall, crisp and unmistakable.
2) HAIR: silver-grey hair shading into icy blue at the tips. Diagonal parted jagged bangs across the forehead, a few loose strands. Two slim silver-white barrette pins clip the side lock on the RIGHT side of the picture (her left temple). Behind her head the hair is gathered into ONE thick, fluffy, oversized silver-grey/icy-blue SPIRAL DRILL-CURL high ponytail (a big corkscrew of stacked tapering curls), hanging down behind her right shoulder toward the LEFT edge of the picture, visible behind her head and shoulder.
3) GOGGLES: futuristic holographic visor pushed up onto her forehead ABOVE the bangs, never covering her eyes. Black frame, and the lens is a gradient split — cyan/teal dotted lattice on the left half, neon purple-pink on the right half — with a bright tech glare highlight.
4) FACE: young woman, cool pale skin. Eyes are COLD SILVER-GREY irises (definitely NOT red, NOT green, NOT hot pink, NOT purple). Half-lidded, slightly bored, lazy, cool three-quarter-eye gaze. Small mouth, lightly closed and slightly pressed — calm deadpan expression. Keep the mouth area clean: no lollipop, no bubble gum, no cigarette, no mask, no shadows over it.
5) NECK: a black metal choker collar decorated with small blue-violet dots / studs.
6) JACKET: cropped deep-black cropped utility jacket with large ELECTRIC ROYAL-BLUE lapels (big pointed blue collar flaps spreading over the chest), exposing her midriff (bare slim waist and visible navel). The top edge of the collar is trimmed with a fluffy pale silver-white FUR trim. Sleeves are black, puffy at the upper arm, ending above the elbow. A thin pale-violet zipper pull ribbon hangs down from the centre of the jacket hem.
7) LAPEL BADGES: on the blue lapel on the RIGHT side of the picture, two round enamel pin badges — one pale pink-white, one blue-green with a star.
8) INNER TOP: an asymmetric cropped white tank top, cropped above the navel, with ONE black shoulder strap visible on the LEFT side of the picture, and a pale blue-violet geometric pixel-letter emblem printed across the chest in the middle.
9) ARMS / HANDS: on the RIGHT side of the picture her forearm wears an asymmetric WHITE arm-warmer / gauntlet sleeve; the other forearm is bare with a black wrist band. Both hands wear black fingerless tactical half-gloves.
10) WAIST: a white belt with a chunky cross-shaped D-pad GAMEPAD buckle (a colourful game-controller d-pad ornament, with a small violet gem), cut by the bottom crop edge.

RENDERING RULES
· True pixel art: hard pixel stair-steps, no blur, no gradients except deliberate dithered pixel transitions, no soft airbrush. A clean dark outline around the whole figure.
· Limited palette: black / deep navy, electric royal blue, violet, silver-grey, icy blue, pale skin, white.
· Character height fills about 88% of the canvas; nothing clipped at top or sides.
· Absolutely no extra characters, no props, no weapons, no UI, no signature, no text of any kind."""


def main():
    out = os.path.join(W, "sw_base_raw.png")
    if os.path.exists(out) and os.path.getsize(out) > 10000 and "--force" not in sys.argv:
        print("复用已有", out, os.path.getsize(out), "bytes")
        return
    n = edit_with_refs(PROMPT, [REF1, REF2, REF3], out, size="1536x1024")
    print("OK", n, "bytes ->", out)


if __name__ == "__main__":
    main()
