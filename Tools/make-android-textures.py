#!/usr/bin/env python3
"""Makes the Android copy of the HD textures mod: the same mod folder with every texture whose longer side is 2048 or more
halved (exactly, so tile sheets keep their grid), and everything else copied as it is. The game draws a mod's PNG at any size,
so nothing else has to change. Build the download from the copy with make-texture-pack.py as usual.

  python Tools/make-android-textures.py --mod "mods/FF3 HD Textures" --out "dist/android-pack/FF3 HD Textures"

Resumable: a file already made (newer than its source) is skipped; --budget <seconds> ends a run politely, run it again to go on.
"""
import argparse, os, shutil, sys, time
from PIL import Image

LIMIT = 2048      # a texture whose longer side is at least this is halved


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--mod', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--budget', type=float, default=0)
    a = ap.parse_args()
    start = time.time()
    done = skipped = halved = 0
    for root, dirs, files in os.walk(a.mod):
        rel = os.path.relpath(root, a.mod)
        os.makedirs(os.path.join(a.out, rel), exist_ok=True)
        for name in files:
            if name.lower() == 'pack-installed.json':
                continue
            src = os.path.join(root, name)
            dst = os.path.join(a.out, rel, name)
            if os.path.exists(dst) and os.path.getmtime(dst) >= os.path.getmtime(src):
                skipped += 1
                continue
            if a.budget and time.time() - start > a.budget:
                print('out of time: %d made, %d halved, %d already there' % (done, halved, skipped)); return 2
            tmp = dst + '.tmp'
            if rel == 'textures' and name.lower().endswith('.png'):
                with Image.open(src) as im:
                    w, h = im.size
                    if max(w, h) >= LIMIT:
                        im = im.convert('RGBA').resize((max(1, w // 2), max(1, h // 2)), Image.LANCZOS)   # RGBA is resampled premultiplied: no dark fringes
                        im.save(tmp, 'PNG', optimize=False, compress_level=6)
                        halved += 1
                    else:
                        shutil.copyfile(src, tmp)
            else:
                shutil.copyfile(src, tmp)
            os.replace(tmp, dst)
            os.utime(dst, (os.path.getmtime(src), os.path.getmtime(src)))
            done += 1
    print('finished: %d made, %d halved, %d already there' % (done, halved, skipped))
    return 0


if __name__ == '__main__':
    sys.exit(main())
