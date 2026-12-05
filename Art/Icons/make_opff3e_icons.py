"""The game's icon with "OpFF3:E" on it, in Ferrum (the names font): Windows .ico and .bmp, the Android launcher icons, the 512 px picture.
Run from this folder: python make_opff3e_icons.py   (the plain Luneth icons are kept in ./original)."""
import os, shutil, struct, io
from PIL import Image, ImageDraw, ImageFont, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, '..', '..')
FONT = os.path.join(SRC, 'fonts', 'names', 'Ferrum.otf')
TEXT = 'OpFF3:E'
BLUE = (41, 51, 82, 255)

def lettered(base, left=True, width=0.586, margin=0.051, centre_y=0.883, stroke=0.0098, centre_x=None):
    """base: a square RGBA picture; the text as a share of its side."""
    side = base.width
    im = base.copy()
    d = ImageDraw.Draw(im)
    for s in range(side, 8, -1):
        f = ImageFont.truetype(FONT, s)
        b = d.textbbox((0, 0), TEXT, font=f)
        if b[2] - b[0] <= side * width: break
    st = max(1, round(side * stroke))
    x = (side * margin if left else (side - (b[2] - b[0])) / 2) - b[0]
    if centre_x is not None: x = side * centre_x - (b[2] - b[0]) / 2 - b[0]
    y = side * centre_y - (b[3] - b[1]) / 2 - b[1]
    g = Image.new('RGBA', im.size, (0, 0, 0, 0))
    ImageDraw.Draw(g).text((x, y), TEXT, font=f, fill=(0, 0, 0, 255), stroke_width=st * 2)
    g = g.filter(ImageFilter.GaussianBlur(st * 0.8))
    im = Image.alpha_composite(im, g)
    d = ImageDraw.Draw(im)
    d.text((x, y), TEXT, font=f, fill=(0, 0, 0, 255), stroke_width=st)
    d.text((x, y), TEXT, font=f, fill=(255, 255, 255, 255))
    return im

def ico_bytes(pngs):
    """An .ico of PNG pictures (size -> RGBA image)."""
    sizes = sorted(pngs)
    data = []
    for s in sizes:
        b = io.BytesIO(); pngs[s].save(b, 'PNG'); data.append(b.getvalue())
    out = struct.pack('<HHH', 0, 1, len(sizes))
    off = 6 + 16 * len(sizes)
    for s, p in zip(sizes, data):
        out += struct.pack('<BBBBHHII', 0 if s >= 256 else s, 0 if s >= 256 else s, 0, 0, 1, 32, len(p), off)
        off += len(p)
    return out + b''.join(data)

def bmp_with_alpha(img, path, size=256):
    im = img.resize((size, size), Image.LANCZOS)
    w, h = im.size
    px = im.tobytes('raw', 'BGRA', 0, -1)
    header = struct.pack('<IiiHHIIiiII', 108, w, h, 1, 32, 3, len(px), 2835, 2835, 0, 0)
    masks = struct.pack('<IIII', 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000) + b'BGRs' + b'\0' * 36 + b'\0' * 12
    info = header + masks
    off = 14 + len(info)
    open(path, 'wb').write(b'BM' + struct.pack('<IHHI', off + len(px), 0, 0, off) + info + px)

plain = Image.open(os.path.join(HERE, 'luneth.png')).convert('RGBA')
plain = plain.crop(plain.getbbox())
full = lettered(plain)                       # 840 px, the picture
full.save(os.path.join(HERE, 'luneth-opff3e.png'))
big = full.resize((512, 512), Image.LANCZOS); big.save(os.path.join(HERE, 'icon-opff3e-512.png'))

# Windows: the letters from 48 px up; the smaller sizes are the plain portrait (the letters would be a smudge).
orig = os.path.join(HERE, 'original'); os.makedirs(orig, exist_ok=True)
for n in ('Icon.ico', 'Icon.bmp'):
    keep = os.path.join(orig, n)
    if not os.path.exists(keep): shutil.copy(os.path.join(SRC, 'OpenFF', n), keep)
def sq(img, margin=0.02):
    side = int(max(img.size) * (1 + 2 * margin)); o = Image.new('RGBA', (side, side), (0, 0, 0, 0)); o.paste(img, ((side - img.width) // 2, (side - img.height) // 2), img); return o
w_full, w_plain = sq(full), sq(plain)
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
open(os.path.join(SRC, 'OpenFF', 'Icon.ico'), 'wb').write(ico_bytes({s: (w_full if s >= 48 else w_plain).resize((s, s), Image.LANCZOS) for s in sizes}))
bmp_with_alpha(w_full, os.path.join(SRC, 'OpenFF', 'Icon.bmp'))

# Android: the launcher icon of each density (48 dp), and the adaptive icon (108 dp: the picture and the letters kept in the middle circle).
res = os.path.join(SRC, 'OpenFF.Android', 'Resources')
for folder, px in (('mdpi', 48), ('hdpi', 72), ('xhdpi', 96), ('xxhdpi', 144), ('xxxhdpi', 192)):
    d = os.path.join(res, 'mipmap-' + folder); os.makedirs(d, exist_ok=True)
    big.resize((px, px), Image.LANCZOS).save(os.path.join(d, 'ic_launcher.png'))
    big.resize((px, px), Image.LANCZOS).save(os.path.join(d, 'ic_launcher_round.png'))
    fp = round(px * 108 / 48)
    layer = Image.new('RGBA', (fp, fp), (0, 0, 0, 0))
    art = plain.resize((round(fp * 80 / 108),) * 2, Image.LANCZOS)          # the portrait, 80 dp of the 108
    art = lettered(art, left=False, width=0.56, centre_y=0.80, stroke=0.012)  # the letters centred low, inside the circle
    layer.paste(art, ((fp - art.width) // 2, (fp - art.height) // 2), art)
    layer.save(os.path.join(d, 'ic_launcher_foreground.png'))
os.makedirs(os.path.join(res, 'mipmap-anydpi-v26'), exist_ok=True)
open(os.path.join(res, 'mipmap-anydpi-v26', 'ic_launcher.xml'), 'w', newline='\n').write('<?xml version="1.0" encoding="utf-8"?>\n<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">\n  <background android:drawable="@color/ic_launcher_background" />\n  <foreground android:drawable="@mipmap/ic_launcher_foreground" />\n</adaptive-icon>\n')
shutil.copy(os.path.join(res, 'mipmap-anydpi-v26', 'ic_launcher.xml'), os.path.join(res, 'mipmap-anydpi-v26', 'ic_launcher_round.xml'))
os.makedirs(os.path.join(res, 'values'), exist_ok=True)
open(os.path.join(res, 'values', 'ic_launcher_background.xml'), 'w', newline='\n').write('<?xml version="1.0" encoding="utf-8"?>\n<resources>\n  <color name="ic_launcher_background">#293352</color>\n</resources>\n')
print('ok')
