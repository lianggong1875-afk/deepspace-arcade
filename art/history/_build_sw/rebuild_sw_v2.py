"""Rebuild the Silver Wolf sprite set from the original 761 x 1028 PNGs.

Run from any directory: python rebuild_sw_v2.py SOURCE_DIR STAGING_DIR
Writes staged sprites and a comparison sheet; never overwrites source art.
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

STATES = ('portrait', 'happy', 'sad', 'afraid')
SIZE = (199, 272)
SOURCE_BOX = (8, 8, 753, 1028)
SCALE = 4
N = Image.Resampling.NEAREST
BG = '#26232b'
INK = '#41293c'
INK_SIDE = '#684052'
SKIN = '#ffede4'
DEEP = '#583244'

# Low-grid coordinates. These apertures intentionally stop at the visible hair locks.
EYES = (
    [(75, 93), (78, 92), (81, 91), (84, 92), (86, 92), (88, 91), (91, 91), (94, 92), (97, 95), (99, 96), (97, 99), (95, 101), (94, 103), (82, 103), (79, 101), (78, 98), (77, 95)],
    [(108, 98), (110, 95), (112, 93), (115, 92), (119, 91), (122, 92), (125, 91), (127, 91), (130, 92), (132, 93), (131, 96), (129, 100), (126, 103), (112, 103), (110, 102)],
)
BROWS = (
    [(88, 82), (90, 82), (92, 83), (93, 86), (95, 89), (92, 90), (90, 89), (88, 89)],
    [(116, 82), (122, 81), (122, 87), (123, 90), (115, 90), (114, 89)],
)
FEATURES = EYES + BROWS + (
    [(81, 104), (94, 103), (94, 110), (86, 112), (84, 110)],
    [(111, 104), (125, 103), (126, 106), (123, 112), (111, 111)],
    [(95, 112), (114, 111), (115, 119), (109, 122), (98, 122), (95, 119)],
)


def stencil(polys):
    mask = Image.new('1', SIZE)
    d = ImageDraw.Draw(mask)
    for p in polys:
        d.polygon(p, fill=1)
    return np.asarray(mask)


def neighbors(a, fill=False):
    p = np.pad(a, 1, constant_values=fill)
    h,w = a.shape
    return np.stack([p[1+dy:1+dy+h, 1+dx:1+dx+w]
                     for dy in (-1,0,1) for dx in (-1,0,1) if dx or dy])


def sample(im):
    # Align cell centres to the common alpha-box in both directions. A small
    # centre-weighted kernel rejects colours across the alpha or colour boundary.
    src = np.asarray(im.crop(SOURCE_BOX))
    h, w = src.shape[:2]
    x = (np.arange(SIZE[0])+.5)*w/SIZE[0]-.5
    y = (np.arange(SIZE[1])+.5)*h/SIZE[1]-.5
    ix, iy = np.rint(x).astype(int), np.rint(y).astype(int)
    mid = src[iy[:,None], ix]
    acc = np.zeros_like(mid[:,:,:3], dtype=float)
    total = np.zeros(mid.shape[:2], dtype=float)
    occupancy = total.copy()
    area = total.copy()
    for j in range(-1,2):
        for i in range(-1,2):
            s = src[np.clip(iy+j,0,h-1)[:,None], np.clip(ix+i,0,w-1)]
            geom = np.exp(-((iy[:,None]+j-y[:,None])**2+(ix+i-x)**2)/1.7)
            alpha = s[:,:,3] > 127
            area += geom
            occupancy += geom * alpha
            contrast = (s[:,:,:3].astype(float) - mid[:,:,:3])**2
            similarity = np.exp(-contrast.sum(2)/(2*29**2))
            weight = geom * np.where(mid[:,:,3]>127, similarity, 1.) * alpha
            total += weight
            acc += weight[:,:,None] * s[:,:,:3]
    alpha = occupancy >= area*.51
    rgb = np.round(acc/np.maximum(total[:,:,None],1e-9)).astype('uint8')
    blurred = np.asarray(Image.fromarray(rgb).filter(ImageFilter.GaussianBlur(.7))).astype(float)
    interior = neighbors(alpha).all(0)
    clean = np.clip(np.rint(rgb + (rgb-blurred)*.22*interior[:,:,None]),0,255).astype('uint8')
    # Pale achromatic crumbs at a transparent hair edge are matte, not strands.
    # Do not apply this to the intentional white fur and garment highlights.
    near_clear = ~neighbors(alpha).all(0)
    y_grid = np.arange(SIZE[1])[:,None]
    matte = alpha & near_clear & (y_grid < 122) & (clean.min(2)>=220) & (np.ptp(clean,axis=2)<=11)
    alpha &= ~matte
    # An isolated one-cell fragment is dropped; do not erode thin hair bridges.
    alpha &= neighbors(alpha).any(0)
    return np.dstack((np.where(alpha[:,:,None], clean, 0), alpha.astype('uint8')*255))


def reduce_palette(a):
    img = Image.fromarray(a)
    rgb = img.convert('RGB').quantize(colors=192, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE).convert('RGB')
    rgb.putalpha(img.getchannel('A'))
    q=np.array(rgb)
    q[q[:,:,3]==0] = 0
    return Image.fromarray(q)


def fill_features(img, polys, color=SKIN):
    dst=ImageDraw.Draw(img)
    for p in polys:
        dst.polygon(p, fill=color)


def face(base, variants, state):
    if state == 'portrait':
        img=base.copy()
        # A small closed, almost flat mouth rather than an expressive frown.
        d=ImageDraw.Draw(img)
        d.polygon([(98,116),(105,116),(108,118),(100,119),(98,118)],fill=SKIN)
        d.line([(99,118),(101,117),(104,117),(106,118)],fill='#a07278')
        d.line([(102,117),(104,117)],fill='#75495b')
        return img
    img = base.copy()
    d = ImageDraw.Draw(img)
    if state in ('sad', 'afraid'):
        ref = variants[state]
        original=np.asarray(base)
        # Borrow only the irises, whites and lids. The existing wide eye /
        # half-lidded silhouettes retain their clean interface with the bangs.
        m = stencil(EYES)
        dst = np.where(m[:,:,None], ref, original)
        img = Image.fromarray(dst)
        d = ImageDraw.Draw(img)
    else:
        fill_features(img,EYES)
        # Lavender-brown shadow beneath the outer lash tips, in blocks.
        d.polygon([(76,93),(79,93),(80,96),(81,99),(79,98),(78,96)], fill='#d69b9f')
        d.polygon([(127,94),(131,93),(130,96),(128,99),(127,98)], fill='#d69b9f')
        # Closed crescents: tapered outer lashes, strong arch and short inner tips.
        d.polygon([(77,94),(80,96),(82,94),(85,92),(89,92),(92,93),(95,95),(97,98),(94,97),(91,95),(88,94),(85,95),(82,97),(80,99),(79,97)], fill=INK)
        d.line([(83,96),(86,94),(89,94),(92,95),(94,97)], fill=INK_SIDE)
        d.point([(80,100),(82,99)], fill='#a56879')
        d.polygon([(109,99),(111,96),(114,93),(117,92),(120,92),(123,93),(126,96),(129,94),(128,97),(127,99),(125,97),(122,95),(120,94),(117,94),(114,96),(111,98)], fill=INK)
        d.line([(112,97),(115,95),(118,94),(121,94),(124,96)], fill=INK_SIDE)
        d.point([(127,100),(125,99)], fill='#a56879')

    # Lip region, shared across states; redraw mouth from a clean skin patch.
    d.polygon([(98,115),(108,114),(111,117),(109,120),(99,120),(97,118)],fill=SKIN)
    if state == 'happy':
        d.line([(89,89),(91,87),(93,87)], fill='#a26b7c')
        d.line([(115,88),(118,86),(121,86)], fill='#a26b7c')
        for x,y in [(83,104),(116,104)]:
            d.polygon([(x,y+1),(x+2,y),(x+6,y),(x+8,y+2),(x+8,y+4),(x+5,y+6),(x+2,y+5),(x,y+4)],fill='#facdca')
            d.polygon([(x+1,y+2),(x+3,y+1),(x+6,y+1),(x+7,y+3),(x+5,y+5),(x+2,y+4)],fill='#f4b8ba')
            for i in (2,4,6):
                d.line([(x+i,y+2),(x+i-1,y+4)], fill='#e99aa6')
        # Asymmetric, toothy grin. One small fang breaks the top tooth line.
        d.polygon([(96,113),(99,114),(105,114),(110,113),(113,111),(112,115),(110,118),(107,120),(103,120),(100,118),(98,116)],fill=DEEP)
        d.polygon([(99,114),(105,114),(110,113),(111,112),(110,115),(108,116),(107,115),(102,116),(100,115)],fill='#fff6ec')
        d.polygon([(103,118),(106,117),(109,117),(107,119),(105,119)],fill='#cf7d8b')
        d.point([(95,113),(113,110)],fill='#aa6b7d')
    elif state == 'sad':
        # Raised inner ends slope down toward the temples.
        fill_features(img, BROWS)
        d.line([(88,87),(90,87),(92,86),(93,85)],fill='#725364',width=1)
        d.line([(115,86),(117,87),(120,88),(122,88)],fill='#725364',width=1)
        d.line([(89,88),(91,88),(93,87)],fill='#d4a2a3')
        d.line([(116,88),(119,89),(122,89)],fill='#d4a2a3')
        d.polygon([(98,118),(101,115),(105,115),(107,116),(110,118),(106,117),(102,117),(100,119)],fill='#754554')
        d.line([(102,118),(105,118),(107,119)],fill='#d8a0a3')
        d.point((98,120), fill='#bc8791')
    else:
        d.polygon([(99,115),(101,113),(105,113),(107,114),(109,116),(110,119),(108,121),(104,122),(101,121),(99,119)],fill=DEEP)
        d.polygon([(101,115),(103,114),(106,114),(107,115),(106,116),(102,116)],fill='#fff3e6')
        d.polygon([(102,120),(103,118),(106,118),(108,120),(106,121),(104,121)],fill='#c97889')
        # Cool, highlight-bearing sweat bead on right temple/upper cheek.
        d.polygon([(121,103),(123,105),(124,108),(123,111),(120,111),(119,109),(119,107)],fill='#64789e')
        d.polygon([(121,105),(122,106),(123,108),(122,110),(120,109),(120,107)],fill='#a8d4ef')
        d.line([(121,107),(121,108)],fill='#f4fbff')
    # Final intersection with the small feature aperture is mandatory, even
    # for hand-drawn marks. Zero differences elsewhere are checked below.
    allow=stencil(FEATURES)
    pixels=np.asarray(img)
    return Image.fromarray(np.where(allow[:,:,None],pixels,np.asarray(base)))


def compare_sheet(sprites, out):
    sample_h = 340
    sample_w = round(sprites[0].width*sample_h/sprites[0].height)
    pad, gap = 26, 13
    step = sample_w + gap
    sheet=Image.new('RGBA',(pad*2+step*4-gap, 687),BG)
    d=ImageDraw.Draw(sheet)
    def font(size): return ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf',size)
    d.text((pad,19),'SILVER WOLF   /   COUNTER EXPRESSIONS',font=font(26),fill='#f0edf8')
    d.text((pad,54),'340 px in-game scale  •  bilinear preview',font=font(15),fill='#a4b3ca')
    d.line((pad,78,sheet.width-pad,78),fill='#514759')
    d.text((pad,465),'FACE DETAIL   /   2× COUNTER SCALE',font=font(15),fill='#a4b3ca')
    heads = [('01   NEUTRAL','Idle'), ('02   HAPPY','Deal accepted'), ('03   SAD','No purchase'), ('04   AFRAID','Startled')]
    codes = ('#b0bcd5','#8fe7ea','#c5b6f4','#ffc0d3')
    for i,(img,(label, sub)) in enumerate(zip(sprites,heads)):
        x=pad+i*step
        # Affine bilinear samples a 2x2 texel neighborhood, like an unmipped
        # game sprite; resize() instead widens its kernel on downscaling.
        tiny=img.transform((sample_w,sample_h),Image.Transform.AFFINE,
                           (img.width/sample_w,0,0,0,img.height/sample_h,0),
                           Image.Resampling.BILINEAR)
        sheet.alpha_composite(tiny,(x,90))
        d.line((x,435,x+sample_w,435),fill='#514759')
        d.text((x,439),label,font=font(15),fill=codes[i])
        d.text((x+124,442),sub,font=font(12),fill='#bfb3c8')
        detail=tiny.crop((83,89,175,166)).resize((184,154),N)
        xx=x+(sample_w-detail.width)//2
        d.rounded_rectangle((x,491,x+sample_w,666),radius=7,fill='#302b36',outline='#514759')
        sheet.alpha_composite(detail,(xx,502))
    sheet.convert('RGB').save(out,optimize=True)


def exact_rate(a):
    h=(a[:,:-1]==a[:,1:]).all(2); v=(a[:-1]==a[1:]).all(2)
    av=a[:,:,3]==255
    hm=av[:,:-1]&av[:,1:]; vm=av[:-1]&av[1:]
    return (h.sum()+v.sum())/(h.size+v.size), (h[hm].sum()+v[vm].sum())/(hm.sum()+vm.sum())


def main(src, out):
    out.mkdir(parents=True,exist_ok=True)
    for state in STATES:
        assert (src/f'sw_{state}.png').resolve().parent != out.resolve(), 'Use a separate staging folder.'
    raw = {state: Image.open(src/f'sw_{state}.png').convert('RGBA') for state in STATES}
    assert all(im.size==(761,1028) for im in raw.values()), 'Expected original pre-v2 files.'
    sampled={state:sample(im) for state,im in raw.items()}
    base=reduce_palette(sampled['portrait'])
    box=base.getbbox()
    mask=Image.fromarray(stencil(FEATURES)).crop(box).resize(((box[2]-box[0])*SCALE,(box[3]-box[1])*SCALE),N)
    mask=np.asarray(mask).astype(bool)
    outputs=[]
    for state in STATES:
        small=face(base,sampled,state).crop(box)
        img=small.resize((small.width*SCALE,small.height*SCALE),N)
        arr=np.asarray(img)
        if outputs:
            ref=np.asarray(outputs[0]); diff=(arr!=ref).any(2)
            assert not (diff & ~mask).any(), state
            assert np.array_equal(arr[:,:,3],ref[:,:,3]), state
            assert diff.any(), state
        else:
            diff=np.zeros(arr.shape[:2],dtype=bool)
        rate, opaque=exact_rate(arr)
        assert rate >= .62 and opaque >= .62
        assert set(np.unique(arr[:,:,3]))=={0,255}
        assert img.getbbox()==(0,0,img.width,img.height)
        assert np.array_equal(arr,np.repeat(np.repeat(np.asarray(small),SCALE,axis=0),SCALE,axis=1))
        img.save(out/f'sw_{state}.png',optimize=True)
        outputs.append(img)
        print(f'{state:<8} {img.size} exact={rate:.4f} opaque={opaque:.4f} face changes={diff.sum()}')
    compare_sheet(outputs,out/'sw_v2_crisp_sheet.png')


if __name__=='__main__':
    main(*map(Path,sys.argv[1:]))
