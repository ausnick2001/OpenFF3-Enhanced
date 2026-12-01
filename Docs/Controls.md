# Controls

Keyboard and game pad are fed into the game's own DS-style pad, so they work in every menu and
on the field. Mods read both through `Game.Input`.

The keys in the table are the defaults. On FF3 they can be changed in the client's menu (Esc > Settings >
Keyboard configuration): pick a button, then press the key you want for it. Each button takes up to three keys:
Left / Right on that page chooses which of the three, Delete clears one, and *Reset to the defaults* puts them all back.
A key another button had goes to this one (that button keeps its other key, or takes the one you replaced), so no key
does two jobs and no button is left without one. The choices are kept in `settings.json` under `keys` (key names as MonoGame writes
them: `Z`, `Space`, `LeftShift`...). Esc (the client's menu, and Back in the game's menus), Alt+Enter, F9 and F12
stay fixed, and so do the keys the client's own menus steer with (arrows, WASD, Enter, Space, Z, X, Backspace),
so a bad choice can never lock you out. M still opens the overworld map unless you give M to a button.

|Input|Action|
|-|-|
|Arrow keys / WASD|D-pad|
|Z / Space / Enter|A (confirm). On FF4 only Enter, as on Steam|
|X / Backspace|B (cancel). On FF4 only Backspace, as on Steam|
|C / V|X / Y (on FF3 Y is the overworld map). On FF4, C is auto battle and Z switches a target to all, as on Steam|
|Q / E|L / R|
|Right Ctrl / Right Shift|Start / Select (on FF3 the field's Select changes the party's leader)|
|Left Shift (held)|Run|
|Mouse|Touch (click, drag)|
|Tab|FF4's menu on the field; held, it fast-forwards fights and scenes|
|M|The overworld map. On FF3 it opens the world map screen (the on-screen Map button's job); on FF4 it is FF4's field map|
|Esc|The client's menu: resume, settings, exit. Works anywhere, the title included|
|Alt+Enter|Switch between windowed and full screen|
|F1|Debug overlay (F2 menu frames, F3 ids, F4 sprites, F5 world text, F6 stats)|
|F12|Screenshot|

## Game pads

XInput, DualShock, DualSense, Switch Pro and others work, plugged in at any time.

* The d-pad or left stick moves. The stick's push sets the pace: a walk part way, a run all
the way (`"run": "stick"` in `settings.json`; `"hold"` makes a button the run instead).
* By default Cross/Circle/Triangle/Square are the DS's A/B/X/Y, L1/R1 are L/R, Options is
Start, Share is Select, R2 runs and L2 when held is fast-forwards. L3 cycles the game's speed (F8's), R3 toggles auto-battle on and off; both are on the Controller configuration page and can be rebound. Rebind them in the client's menu
(Settings > Controller configuration) or in `settings.json` under `pad`.
* Start (Options) opens the client's menu; a tap of Select no longer does.
* **Map** (FF3): Y (the square on a PlayStation pad's default layout) or M opens the overworld map while you stand on the world map or ride a vehicle on it, as the on-screen Map button does (hidden by default; `--show-field-buttons`). A town or dungeon has no map to open.
* **Change party leader** (FF3): Select (Share) swaps who leads the party on the field, as on the DS.
* A pad SDL does not know can be described in a `gamecontrollerdb.txt` beside the executable.
* **Name entry:** type, or with a pad: Up/Down between the name and OK, A opens the on-screen
keys (d-pad picks, A types, B deletes, Start is Done).
* **Menu tabs:** X / Y (C / V) turn a menu's tabs, such as Items / Key Items or Config 1 / 2.
L / R do too where they are not the character switch.

The on-screen button prompts follow the device you used last: with a controller plugged in they show its buttons until you press a key, then the keyboard's keys, and the controller's again as soon as you press one of its buttons. This is Settings > Button icons on Auto; PlayStation, Xbox and Switch always show their own buttons, and Keyboard always shows keys.
