# The HD textures download

On the first start, if no mod in `mods` carries the HD textures, the game offers to download them (the panel is `OpenFF/Compat/TexturesScreen.cs`, the work is `HdTextures.cs`). It answers to the keyboard, the mouse and the pad. "Not now" asks again next start, "Don't ask again" is kept in `userdata\settings.json` (`"hdTextures": "no"`), and `--get-textures` offers it again whatever was said.

## Making the pack

The pack is ONE mod, "FF3 HD Textures", with the portraits folded in. `Tools/make-texture-pack.py` builds it from the two mod folders:

```
python Tools/make-texture-pack.py --mod "mods/FF3 HD Textures" --portraits "mods/Retextured Portraits" --out dist/textures
```

- Textures that are the very same picture under different names are stored once (about half of them), and `pack.json` lists the other names; the game copies them back out when it unpacks. So the download is about 1.6 GB for 3.1 GB installed.
- Parts are kept under 1.9 GB each (GitHub's limit is 2 GiB a file); today it is one part, `hd-textures-1.zip`.
- Stray files (`BACKUP`, `ANNOTATED`, `Copy of`, `PUT-PNGS-HERE.txt`) are left out.
- It can be stopped and run again (`--budget <seconds>`); the hashes are cached in `_hashes.json` and finished parts are kept. Run it again whenever a texture changes.

## Publishing it

1. On the fork, make a release with the tag `hd-textures` (a pre-release, so it is never the "latest" the update check reads).
2. Attach `pack.json` and every `hd-textures-N.zip` from the output folder.
3. `HdTextures.PackUrl` already points at the fork (ausnick2001/OpenFF3-Enhanced), so the game reads `https://github.com/<owner>/OpenFF3-Enhanced/releases/download/hd-textures/pack.json`.

Every part is checked against the SHA-256 in `pack.json` before anything is unpacked. The pack is unpacked in `mods\.hd-textures-staging` (a dot folder is not a mod) and moved to `mods\FF3 HD Textures` whole, so a failed or cancelled download leaves nothing half-installed.

## Updating an installed pack (without re-uploading it)

A small fix to a few pack files does not need the 1.6 GB zip again. `Tools/make-texture-update.py` writes `hd-textures-update-<revision>.zip` (the changed files, as paths under the mod's folder, e.g. `textures/n541-mouth-6.png`) and `pack-update.json` (revision, size, SHA-256). Attach both to the same `hd-textures` release (replace the old `pack-update.json`).

```
python Tools/make-texture-update.py --revision 2 --out C:\FF3\texture-update --base "<mods>\FF3 HD Textures" textures/n541-mouth-6.png textures/n541-mouth-7.png ...
```

At every start (`HdTextures.UpdateAtStart`) the game reads `pack-update.json` beside `pack.json`. If the installed pack's revision (`pack-installed.json` in the mod's folder; 1 when it has none, so every pack from before updates counts as revision 1) is lower, it downloads the zip in the background, checks the SHA-256, copies the files over the installed ones and writes the new revision. Nothing is shown; a failure is only logged and tried again next start. A later update must list ALL the files changed since revision 1 and take the next number, because a player on revision 1 goes straight to the newest. Nothing happens when the pack is not installed, with `--no-textures-prompt`, or for FF4. Revision 2 = the Princess Sara (n541) mouth pictures. If the full pack is ever rebuilt, put the changed files in it and give `pack.json` `"revision": N` so a fresh install is not updated again.

Test: `--textures-url=C:\FF3\texture-update\pack.json` reads `pack-update.json` from the same folder (a `pack.json` there is only needed for the full download; the update alone uses `--textures-update-url=<path or URL>`).

## Testing it without GitHub

Point the game at the output folder: `"OpenFF3 Enhanced.exe" --get-textures --textures-url=C:\path\to\textures\pack.json`. The parts are read from beside `pack.json`. To see a real first install, rename your `mods` folder out of the way first, and put it back afterwards (delete the new `mods\FF3 HD Textures` first). `--update-throttle=<KB/s>` slows the download to see the progress bar.

## Battle effect pictures

The effects' own pictures (the particles and models of `e###.efp`) are PNGs in `textures/` like the rest, but named by what the picture is, since a package name cannot say which effect a picture belongs to:

- particle pictures: `fx.<name>_<W>x<H>.png` (`fx.chinmoku_64x16.png` is the silence bubble), or `fx.<name>_<W>x<H>.<crc>.png` where the game has two different pictures with one name and size (CRC32 of its texel bytes, then its palette bytes, 8 hex digits);
- model pictures: `fxm.<name>_<W>x<H>.png`.

`Tools/make-effect-textures.py` writes these names from a folder of upscales named `<name>_<W>x<H>.png` (`_v1`/`_v2` for same-name variants, `__model` for a model picture whose name a particle picture also has); it reads the game's `.efp` packs for the variants' CRCs. The log says "textures: fx.<name>... drawn from ..." for each picture used and "effect picture fx.<name>... is the game's own" once for one without a PNG. Not named yet: the two model variants each of `ice_64x64` and `rock_64x64`.

## The Android pack

Android gets its own, smaller pack: the same textures with the biggest ones (the 2048 and 3072 map and tile sheets) halved, so they decode about four times faster and take a quarter of the memory. About 0.8 GB to download, 1.4 GB installed.

1. `python Tools/make-android-textures.py --mod "mods/FF3 HD Textures" --out "dist/android-pack/FF3 HD Textures"` (resumable; `--budget <seconds>` stops politely, run it again to go on).
2. `python Tools/make-texture-pack.py --mod "dist/android-pack/FF3 HD Textures" --out dist/textures-android` (no `--portraits`: the copy already holds them).
3. Make a **pre-release** with the tag `hd-textures-android` (never the "latest"), attach `pack.json` and `hd-textures-1.zip` from `dist/textures-android`.

The Android build reads `.../releases/download/hd-textures-android/pack.json` (`HdTextures.PackUrl`, under `#if ANDROID`). There is no Android `pack-update.json` yet: a fix to the desktop pack's files has to be made to the Android copy too (halve them, then `make-texture-update.py`).
