# -*- coding: utf-8 -*-
"""阶段一：生成「银狼」常态像素半身立绘母版（纯白底 #FFFFFF，1536x1024）。

Image 1 = freya_portrait.png（白底）—— 只提供像素质感 / 像素密度 / 构图规格。
角色形象完全由下面的文字描述驱动（银狼：淡灰紫长马尾 + 黑色护目镜 + 机能夹克）。
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
MODS = os.path.dirname(os.path.dirname(HERE))                    # .../probably-stolen/mods
sys.path.insert(0, os.path.join(MODS, "freya", "_debug_archive"))
from gen_art_ref import edit_with_refs  # noqa: E402

WORK = os.path.join(HERE, "_work")
REF_STYLE = os.path.join(WORK, "ref_style_white.png")

PROMPT = """Draw a single girl as a high-detail pixel-art half-body (bust) portrait that matches the pixel density, rendering style and framing of Image 1 exactly.

=== WHAT IMAGE 1 IS (read carefully) ===
Image 1 is ONLY a STYLE BOARD: it defines the pixel-art rendering, pixel density, shading technique, outline weight, framing and how the character fills the canvas. DO NOT copy her: not her silver-white hair, not her white lab coat, not her face, not her flower hairpin, not her pose. The girl you must draw is a completely different character with a different hairstyle, outfit and palette, described below.

=== CHARACTER: a cool, lazy, cyber-hacker gaming girl ("Silver Wolf") ===
1. HAIR: long light silver-lavender / pale ash-violet hair (definitely NOT white, NOT silver-white, NOT pink, NOT gold, NOT blonde). Slightly tousled and layered: a choppy messy cyberpunk fringe of uneven spiky bangs across the forehead, plus a few long loose strands framing both cheeks. On HER LEFT SIDE (the VIEWER'S RIGHT side of the image) the hair is gathered into ONE low side ponytail falling down past her shoulder. A subtle magenta-violet streak highlight is dyed into the fringe. Hair is shaded with 3-4 discrete lavender-gray pixel steps, never pure flat.
2. HEAD GEAR - SIGNATURE ITEM, MUST BE CLEARLY VISIBLE: a chunky BLACK cyber visor / holographic goggle unit clipped onto the TOP-LEFT of her head (viewer's left), sitting above the bangs on the crown. It has a thick black frame with a bright CYAN-BLUE / VIOLET-BLUE glowing lens panel showing a small holographic reflection, and a thin bright accent stripe on the rim. It is worn up on the head, not over her eyes.
3. SMALL HAIR CLIP: one small pale off-white / light-gray clip pinned on the viewer's right side of her bangs.
4. FACE: bright gray-violet / blue-violet eyes, cool lazy half-lidded confident gaze with a hint of a smirk, crisp narrow pixel-anime eyes with white catchlights. A thin lollipop stick with a small round candy rests at the corner of her mouth. Small nose dot, small cool closed smirk mouth.
5. OUTFIT: a high-collar cropped BLACK / dark charcoal-violet futuristic techwear jacket worn open at the shoulders with cut-out shoulder details, a cyberpunk zipper line and thin NEON VIOLET-BLUE trim strips on the collar, sleeves and hem. Under it, a light warm-GRAY cropped inner top (light gray, NOT pure white) showing a sliver of midriff. A black choker / neck ring around her throat. A tech wrist-guard and fingerless glove on the visible hand; one hand casually tucked into her jacket pocket. A tiny neon-cyan glowing accent (a small screen or cable) on the jacket.
6. EXPRESSION: relaxed, slightly lazy, self-confident - the cool "whatever" look, small smirk at one corner of the mouth.

=== FRAMING (must match Image 1) ===
A clean bust / half-body shot, from the very top of her head (the black goggles on her crown are the highest point) down to her waist. Her head and the goggles MUST be fully inside the frame with visible empty space above them - nothing cropped, nothing touching the top edge. The bottom edge of the image cuts at her waist. Single character, centered horizontally, facing the viewer straight on, shoulders square to the camera. Leave clear empty white space at the left and right of her shoulders.

=== ART STYLE (follow Image 1) ===
Authentic hand-crafted PIXEL ART at 16-bit / 32-bit commercial illustration quality: crisp stair-stepped pixel edges, clean chunky pixel clusters, a hard dark near-black pixel outline around the whole silhouette and around every hair lock, flat cel shading made of only 3-5 discrete color steps per material, absolutely NO anti-aliasing, NO soft gradients, NO smooth airbrushed anime painting, NO 3D render, NO photorealism. Muted low-saturation retro-futuristic sci-fi palette with cold dim ambient light and a very faint pale-cyan rim light on a few hair edges. The neon violet-blue accents are the only saturated colors. It must NOT look like a coarse low-res mosaic and NOT like regular smooth digital anime art - it must look like the refined pixel art of Image 1.

=== BACKGROUND ===
Absolutely pure flat solid white #FFFFFF, completely empty: no gradient, no grey, no shadow, no ground, no vignette, no frame, no drop shadow under the character, no text, no watermark, no border. Only the character on white.
"""


def main():
    out = os.path.join(WORK, "raw_base.png")
    print("生成银狼常态立绘…", flush=True)
    n = edit_with_refs(PROMPT, [REF_STYLE], out, size='1536x1024')
    from PIL import Image
    print("OK %d bytes -> %s  %s" % (n, out, Image.open(out).size))


if __name__ == "__main__":
    main()
