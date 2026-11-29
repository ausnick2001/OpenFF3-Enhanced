#!/usr/bin/env python3
"""Builds an update for the installed HD textures: one small zip of the files that changed, and pack-update.json
(read by HdTextures.UpdateAtStart in OpenFF/Compat/HdTextures.cs).

The zip's entries are paths under the mod's folder, e.g. textures/n541-mouth-6.png. The game copies them over the installed
files when its installed revision (pack-installed.json; 1 when it has none) is lower than --revision.

Usage
  python Tools/make-texture-update.py --revision 2 --out dist/texture-update --base "mods/FF3 HD Textures" textures/n541-mouth-6.png textures/n541-mouth-7.png ...
Upload both outputs, hd-textures-update-<revision>.zip and pack-update.json, as assets of the GitHub release tagged "hd-textures"
(replace an old pack-update.json). Each later update must hold ALL the files changed since revision 1 (a player on revision 1 skips
straight to the newest), so re-run with the full list of changed files and the next revision number.
"""
import argparse, hashlib, json, os, sys, zipfile

ap = argparse.ArgumentParser()
ap.add_argument('--revision', type=int, required=True)
ap.add_argument('--out', required=True)
ap.add_argument('--base', required=True, help="the installed mod's folder the entries are relative to")
ap.add_argument('--folder', default='FF3 HD Textures')
ap.add_argument('files', nargs='+', help='paths relative to --base')
a = ap.parse_args()
os.makedirs(a.out, exist_ok=True)
name = 'hd-textures-update-%d.zip' % a.revision
zpath = os.path.join(a.out, name)
with zipfile.ZipFile(zpath, 'w', zipfile.ZIP_STORED) as z:
    for rel in a.files:
        rel = rel.replace('\\', '/')
        src = os.path.join(a.base, rel)
        if not os.path.isfile(src):
            sys.exit('missing: ' + src)
        z.write(src, rel)
h = hashlib.sha256(open(zpath, 'rb').read()).hexdigest()
manifest = {'revision': a.revision, 'folder': a.folder, 'parts': [{'name': name, 'size': os.path.getsize(zpath), 'sha256': h}]}
with open(os.path.join(a.out, 'pack-update.json'), 'w') as f:
    json.dump(manifest, f, indent=2)
print('wrote', zpath, os.path.getsize(zpath), 'bytes;', len(a.files), 'files; sha256', h)
