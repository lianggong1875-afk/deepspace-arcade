from pathlib import Path
import hashlib
import shutil
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[4]
TEXTURES = ROOT / 'mods/arcade/Textures'
WORK = Path(__file__).parent / 'v3_stage'
SHOTS = ROOT / 'shots'
GAME = Path(r'D:\steam\steamapps\common\Probably Stolen\Mods\DeepSpaceArcade\Textures')
STATES = ('portrait', 'happy', 'sad', 'afraid')
SIZE = (199, 272)
FULL = (796, 1088)
N = Image.NEAREST
PINS = ('0e7a3ae486af16050237778bf5836facf2c2df9c7c058af5bc8b82e0f18a666c',
        '692a55e8af01988c613abb10a44c3f2acb491c838edbc27b4b47e69a7c3488c4',
        'cc9a02b0a84ba1f5e955056044a79e32c2ee2e4ea667d4dd23d3706dffa5bf2a',
        'd53f435f45cc921d65170bfadcfcd311a78e4bddad7490ce059754056c3d7582')
# Face-only apertures: avoid the oblique fringe, outer hair, ear and silhouette.
EYES = {
    91: ((87, 91), (116, 122)),
    92: ((88, 93), (114, 122), (126, 129)),
    93: ((79, 93), (94, 95), (112, 128)),
    94: ((78, 95), (112, 130)),
    95: ((79, 96), (111, 130)),
    96: ((80, 96), (111, 130)),
    97: ((80, 97), (110, 130)),
    98: ((80, 97), (111, 129)),
    99: ((80, 96), (111, 129)),
    100: ((81, 95), (112, 128)),
    101: ((82, 95), (112, 128)),
    102: ((83, 94), (113, 127)),
    103: ((84, 93), (115, 125)),
}

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def open_rgba(path):
    with Image.open(path) as img:
        return img.convert('RGBA')

def changes(out, base):
    return (np.asarray(out) != np.asarray(base)).any(2)

def clean_mouth(im, b):
    for x, y in [(x,117) for x in range(100,105)] + [(x,118) for x in (99,105,106)]:
        im.putpixel((x,y), b.getpixel((x,119)))

def points(draw, coords, color):
    draw.point(coords, fill=color)

def happy(b):
    im = b.copy()
    d = ImageDraw.Draw(im)
    # Lift the inner arc by a cell and bring a little silvery light under the lash.
    points(d, [(88,92),(89,92),(90,92),(117,92),(118,92),(119,92)], '#64566c')
    points(d, [(89,93),(90,93),(118,93),(119,93)], '#241c36')
    points(d, [(88,94),(89,94),(90,94),(118,94),(119,94)], '#453e5e')
    points(d, [(86,96),(117,96)], '#ffffff')
    points(d, [(86,97),(117,97)], '#f9f8ff')
    points(d, [(87,97),(118,97)], '#cacfe9')
    points(d, [(91,100),(122,100)], '#bfc3dc')
    # The upward return of the lower eyelid: one cell, no squeezed-shut line.
    for y, xs in ((103, (86,87,88,89,90,118,119,120,121)),):
        for x in xs:
            im.putpixel((x,y), b.getpixel((x,104)))
    points(d, [(86,102),(92,102),(116,102),(122,102)], '#aaa0b5')
    # Move only the exposed portion of the screen-right brow, leaving its hair-side anchor.
    for x in range(117,123):
        im.putpixel((x,84), b.getpixel((x,86)))
    points(d, [(117,84),(118,83)], '#70627b')
    points(d, [(119,83),(120,82),(121,82)], '#655870')
    points(d, [(122,82)], '#99869a')
    clean_mouth(im,b)
    # Closed, asymmetric flick: y=118 at the low point, y=115 at the lifted corner.
    points(d, [(98,117),(99,118),(108,116),(110,115)], '#b6878d')
    points(d, [(100,118),(101,118),(102,118),(103,118),(104,117),(105,117),(106,117),(107,116),(109,115)], '#775163')
    points(d, [(104,118),(105,118),(106,118),(107,117)], '#d6a7a5')
    points(d, [(108,115)], '#b6878d')
    points(d, [(108,116)], '#825a6b')
    return im

def borrow_eyes(im, former):
    # Reuse prior eye shading only within the exposed apertures, not prior brows/mouth/cheeks.
    for y, spans in EYES.items():
        for start, end in spans:
            for x in range(start, end+1):
                im.putpixel((x,y), former.getpixel((x,y)))

def sad(b, former):
    im = b.copy()
    borrow_eyes(im, former)
    d = ImageDraw.Draw(im)
    # Lowered broad lids stay; give the short brow shadows a flat inward press.
    points(d, [(88,89),(89,89),(90,90),(91,90),(92,90),(117,90),(118,90),(119,89),(120,89),(121,89)], '#a27c86')
    clean_mouth(im,b)
    points(d, [(99,117),(100,117),(108,118),(109,119)], '#aa7a82')
    points(d, [(101,117),(102,117),(103,117),(104,117),(105,117),(106,118),(107,118),(108,119)], '#815567')
    points(d, [(104,118),(105,118)], '#d2a4a5')
    return im

def afraid(b, former):
    im = b.copy()
    borrow_eyes(im, former)
    d = ImageDraw.Draw(im)
    # Small silver rings, not tiny black panic dots in empty white eyes.
    for x in (88,117):
        pts = [(x-2,97),(x-2,98),(x+2,97),(x+2,98),(x,96),(x+1,96)]
        points(d, pts, '#a0a1b6')
        points(d, [(x-1,98),(x,99),(x+1,99),(x+1,98)], '#85869e')
        points(d, [(x,97),(x,98)], '#484258')
        points(d, [(x-1,97)], '#fcfdff')
    clean_mouth(im,b)
    d.polygon([(101,116),(104,115),(107,116),(108,118),(107,119),(103,119),(101,118)], fill='#805363')
    points(d, [(103,116),(104,116),(105,116),(106,117)], '#ad7e86')
    points(d, [(103,117),(104,117),(105,117),(103,118),(104,118),(105,118),(106,118)], '#5d4053')
    # Cool glint and narrow taper, with a single tiny highlight.
    points(d, [(122,105)], '#9eb9d0')
    points(d, [(122,106),(121,107),(123,107),(121,108),(124,108),(122,109),(123,109)], '#8295b3')
    points(d, [(122,107),(123,108)], '#b4d4e8')
    points(d, [(122,108)], '#eef6fa')
    return im

def allowed():
    mask = Image.new('1', SIZE)
    d = ImageDraw.Draw(mask)
    for y, spans in EYES.items():
        for start,end in spans:
            d.line((start,y,end,y), fill=1)
    for box in [(117,82,122,84),(88,89,92,90),(117,89,121,90),
                (97,114,110,120),(121,105,124,109)]:
        d.rectangle(box, fill=1)
    return np.asarray(mask)

def sheet(arts, path):
    h, w = 340, 249
    pad, step = 22, 260
    c = Image.new('RGBA', (pad*2+step*3+w, 689), '#26232b')
    d = ImageDraw.Draw(c)
    def font(size, bold=False):
        return ImageFont.truetype('C:/Windows/Fonts/' + ('segoeuib.ttf' if bold else 'segoeui.ttf'), size)
    def text(x,y,t,size,color,bold=False):
        d.text((x,y),t,font=font(size,bold),fill=color)
    text(pad,15,'SILVER WOLF  /  COUNTER EXPRESSIONS',23,'#f1ecf8',True)
    text(pad,48,'340 px counter simulation  •  point sampling',14,'#b5acc2')
    d.line((pad,74,c.width-pad,74),fill='#51485c')
    text(pad,479,'FACE DETAIL  /  2× COUNTER SCALE',14,'#c8bdd4',True)
    specs = [('01  NEUTRAL','Idle','#c7c7de'),('02  PLEASED','Deal made','#98e2e7'),
             ('03  UNIMPRESSED','No sale','#d3bef3'),('04  STARTLED','Caught off guard','#e5bfcb')]
    for i,(im,(label,sub,col)) in enumerate(zip(arts,specs)):
        x = pad+i*step
        tiny = im.resize((w,h), N)
        c.alpha_composite(tiny, (x,84))
        d.line((x,431,x+w,431),fill=col if i==1 else '#51485c')
        text(x,438,label,15,col,True)
        text(x,457,sub,13,'#b5acc2')
        # Exactly twice the displayed face size; magnify the same sampled pixels.
        detail = tiny.crop((84,84,175,171)).resize((182,174), N)
        c.alpha_composite(detail, (x+(w-detail.width)//2,501))
    c.convert('RGB').save(path,optimize=True)

def check(get_art):
    raw = [get_art(s) for s in STATES]
    base = raw[0]
    for state, im in zip(STATES,raw):
        assert im.size == FULL
        low = im.resize(SIZE,N)
        assert not changes(im, low.resize(FULL,N)).any(), (state,'4x')
        alpha = im.getchannel('A')
        assert set(alpha.tobytes()) == {0,255} and alpha.tobytes() == base.getchannel('A').tobytes()
        diff = changes(low, base.resize(SIZE,N))
        assert not (diff & ~allowed()).any(), (state, np.where(diff & ~allowed()))
        assert bool(diff.any()) == (state != 'portrait')
        print(f'{state}: {int(diff.sum())} native / {int(diff.sum())*16} full-size changed pixels; alpha and non-face RGBA exact')
    return raw

def item(root, state):
    return root / f'sw_{state}.png'

def stage():
    assert all(digest(item(TEXTURES,s)) == h for s,h in zip(STATES,PINS))
    WORK.mkdir(exist_ok=True)
    b = open_rgba(item(TEXTURES,'portrait')).resize(SIZE,N)
    shutil.copyfile(item(TEXTURES,'portrait'),item(WORK,'portrait'))
    for state, art in [('happy',happy(b)),('sad',sad(b,open_rgba(item(TEXTURES,'sad')).resize(SIZE,N))),
                       ('afraid',afraid(b,open_rgba(item(TEXTURES,'afraid')).resize(SIZE,N)))]:
        art.resize(FULL,N).save(item(WORK,state),optimize=True)
    sheet(check(lambda s:open_rgba(item(WORK,s))), WORK/'sw_v3_in_character_sheet.png')

def install():
    assert all(digest(item(TEXTURES,s)) == h for s,h in zip(STATES,PINS))
    assert all(digest(item(GAME,s)) == h for s,h in zip(STATES,PINS))
    assert digest(item(WORK,'portrait')) == PINS[0]
    check(lambda s:open_rgba(item(WORK,s)))
    backup = WORK/'v2_backup'
    backup.mkdir(exist_ok=True)
    for s in STATES[1:]:
        shutil.copyfile(item(TEXTURES,s),item(backup,s))
        for root in (TEXTURES,GAME):
            shutil.copyfile(item(WORK,s),item(root,s))
    shutil.copyfile(WORK/'sw_v3_in_character_sheet.png',SHOTS/'sw_v3_in_character_sheet.png')
    check(lambda s:open_rgba(item(TEXTURES,s)))
    for s in STATES:
        sha = digest(item(WORK,s))
        assert sha == digest(item(TEXTURES,s)) == digest(item(GAME,s))
        print(f'{s}: SHA256 {sha}, identical source and installed file')

if __name__ == '__main__':
    {'stage':stage,'install':install}[sys.argv[1]]()
