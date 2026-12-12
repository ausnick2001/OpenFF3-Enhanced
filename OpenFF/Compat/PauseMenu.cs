// The client's own menu over the game: Esc on the keyboard or Start (Options) on a pad opens
// it anywhere - the title, the field, a battle - with Resume, Settings and Exit game. It is
// not one of the game's menus (those are the phone's layouts and pictures); it is drawn the
// way the mod list and the text entry are, with the game's font over a panel, and it edits
// what %LocalAppData%\OpenFF\settings.json holds: the window and its size, anti-aliasing,
// vsync, how the stick runs, and which pad button is which DS button (press one to bind); and
// the quality-of-life options (Qol): the game's speed, random encounters, EXP and job EXP,
// saving anywhere, the job change's adjustment period, the corner's indicator.
// Display changes apply as they are made; the file is written on the way out.

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace OpenFF.Client
{
	// MonoGame's types by name: the engine's OpenFF.Game, GameTime, Color and vectors sit a namespace up.
	using Game = Microsoft.Xna.Framework.Game;
	using GameTime = Microsoft.Xna.Framework.GameTime;
	using Color = Microsoft.Xna.Framework.Color;

	internal sealed class PauseMenu : DrawableGameComponent
	{
		private const float W = 800f, H = 480f;
		private const int TitleSize = 14, RowSize = 10;
		// A page's geometry in the 800x480 text space: its panel, and its rows - the first's top, the step from one to the next, each's height.
		private readonly struct Layout
		{
			public readonly Rectangle Panel;
			public readonly float Top, Step, Height;
			public readonly bool Note;
			public Layout(Rectangle panel, float top, float step, float height, bool note) { Panel = panel; Top = top; Step = step; Height = height; Note = note; }
			public Rectangle RowAt(int row) => new Rectangle(Panel.X + 26, (int)Math.Round(Top + row * Step), Panel.Width - 52, (int)Math.Round(Height));
		}

		private Layout LayoutFor(Page page)
		{
			switch (page)
			{
				case Page.Main:
				{
					// Seven rows at the full step; with more (Report, Abilities, Skip scene) they close up to stay above the hints.
					int rows = MainRows().Length;
					float step = rows <= 7 ? 41 : (float)Math.Floor(287f / rows);
					return new Layout(new Rectangle(152, 44, 496, 392), 110, step, step - 7, false);
				}
				case Page.Map: return new Layout(new Rectangle(142, 40, 516, 430), 102, 29, 25, true);
				case Page.Quit: return new Layout(new Rectangle(190, 146, 420, 200), 222, 41, 34, false);
				// Ten rows now (Touch buttons joined): the panel grows up and down, so the note under the rows (36 high) clears the hints (centred 22 above the panel's foot).
				case Page.Text: return new Layout(new Rectangle(142, 36, 516, 434), 100, 28, 25, true);
				// Nine rows (Health bars and their colour scheme joined): the panel grows up and down as the Text page does, so the note under the rows clears the hints.
				case Page.BattleMenus: return new Layout(new Rectangle(142, 36, 516, 434), 100, 28, 25, true);
				case Page.Popups: return new Layout(new Rectangle(142, 50, 516, 390), 114, 38, 33, true);
				case Page.Buttons: return new Layout(new Rectangle(142, 24, 516, 440), 92, 22, 19.5f, true);
				// Nineteen rows (seventeen keys, Reset, Back): a tight step, the panel taller, so the rows and the note under them clear the hints.
				case Page.Keymap: return new Layout(new Rectangle(142, 4, 516, 474), 70, 19, 17f, true);
				// Fourteen rows (Keyboard configuration joined): a step of 24, so the note under them clears the hints.
#if ANDROID
				case Page.Settings: return new Layout(new Rectangle(142, 8, 516, 470), 72, 23f, 22f, true);   // fifteen rows: Second screen joined
#else
				case Page.Settings: return new Layout(new Rectangle(142, 8, 516, 470), 74, 24, 23f, true);
#endif
				case Page.Qol: return new Layout(new Rectangle(142, 12, 516, 466), 74, 26, 24f, true);   // twelve rows: the pitch drawn in a little so the note under them still clears the hints
				default: return new Layout(new Rectangle(142, 50, 516, 414), 122, 31, 27, true);
			}
		}

		public static PauseMenu Instance { get; private set; }
		public static bool IsOpen => Instance != null && Instance._page != Page.Closed;
		/// <summary>The game stands still while the menu is open: its last frame stays under the menu.</summary>
		public static bool HoldsGame => IsOpen;

		private enum Page { Closed, Main, Settings, Buttons, Keymap, Qol, Map, Text, Popups, BattleMenus, Quit }
		private Page _page = Page.Closed;
		private int _selected;
		private string _binding;            // the DS button being rebound, while a press is awaited
		private string _keyBinding;         // the button whose keyboard key is being chosen, while a key is awaited (the Keyboard configuration page)
		private int _keySlot;               // which of a button's three keys the Keyboard configuration page edits: 0 the first, 1 the second, 2 the third
		private bool _deleteWas;            // Delete was down at the last look (it clears the chosen key once per press)
		private HashSet<Keys> _keysHeld = new HashSet<Keys>();   // the keys down at the last look: only a key that goes down after is the choice
		private int _previousPad, _previousPadRaw;
		private KeyboardState _previousKeys;
		private bool _mouseWasDown;
		private bool _openEdge;             // Esc/Start held since the open, so the press that opened does not also close
		private SpriteBatch _batch;
		private Texture2D _pixel;
		private string _note = "";

		private static readonly (int W, int H)[] Sizes = { (800, 480), (1200, 720), (1600, 960), (1920, 1080), (2000, 1200), (2400, 1440), (2560, 1080), (2560, 1440), (3200, 1920), (3440, 1440), (3840, 2160) };
		private static readonly string[] Modes = { "windowed", "borderless", "fullscreen" };

		/// <summary>
		/// The window sizes this screen can take: in a window, the presets that fit the desktop; in full screen (a display
		/// mode switch), only the sizes the display itself lists; none below 720p in either. The presets when the display cannot be asked.
		/// </summary>
		private const int MinHeight = 720;   // nothing below 720p is offered

		private static (int W, int H)[] AvailableSizes(string mode)
		{
			try
			{
				DisplayMode desktop = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
				List<(int W, int H)> found = new List<(int W, int H)>();
				if (mode == "fullscreen")
				{
					foreach (DisplayMode m in GraphicsAdapter.DefaultAdapter.SupportedDisplayModes)
						if (m.Height >= MinHeight && !found.Contains((m.Width, m.Height))) found.Add((m.Width, m.Height));
				}
				else
				{
					foreach ((int W, int H) size in Sizes)
						if (size.H >= MinHeight && size.W <= desktop.Width && size.H <= desktop.Height) found.Add(size);
				}
				if (found.Count == 0) return Sizes;
				found.Sort((a, b) => a.W != b.W ? a.W.CompareTo(b.W) : a.H.CompareTo(b.H));
				return found.ToArray();
			}
			catch (Exception) { return Sizes; }
		}
		private static readonly int[] Msaas = { 0, 2, 4, 8 };
		private static readonly (string Key, string Label)[] DsButtons =
		{
			("a", "A  (confirm)"), ("b", "B  (cancel, run)"), ("x", "X  (menu)"), ("y", "Y  (overworld map)"), ("l", "L"), ("r", "R"),
			("start", "Start  (OpenFF3 Enhanced menu)"), ("select", "Select  (change party leader)"), ("run", "Run (held)"), ("fast", "Fast-forward (held)"),
			("auto", "Auto battle on / off (F)"), ("speed", "Speed up (F8)"), ("encounters", "Encounters on / off (F11)")
		};

		/// <summary>The Keyboard configuration page's rows: the button (KeyBindings' id) and its name.</summary>
		private static readonly (string Key, string Label)[] KeyRows =
		{
			("up", "Up"), ("down", "Down"), ("left", "Left"), ("right", "Right"),
			("a", "A  (confirm)"), ("b", "B  (cancel)"), ("x", "X  (menu)"), ("y", "Y  (overworld map)"), ("l", "L"), ("r", "R"),
			("start", "Start"), ("select", "Select  (change party leader)"), ("run", "Run (held)"), ("fast", "Fast-forward (held)"),
			("auto", "Auto battle on / off"), ("speed", "Speed up"), ("encounters", "Encounters on / off")
		};

		/// <summary>Android's "Move game data" row: set by the head project (MainActivity) to ask where to move the data to.</summary>
		internal static Action MoveGameData;

		// The main page's rows: Abilities only with a mastery hero in the party.
		private string[] MainRows()
		{
			List<string> rows = new List<string> { "resume" };
			if (SceneSkip.Skippable) rows.Add("skip");   // an FF4 scene that may be skipped: Steam's click, here
			if (AbilitiesRow) rows.Add("abilities");
			rows.Add("settings"); rows.Add("qol"); rows.Add("map"); if (!GameProfile.IsFf4) rows.Add("text"); if (!GameProfile.IsFf4 && QuestLogScreen.Instance != null && CanLeaveToTitle) rows.Add("quests"); rows.Add("report");
#if ANDROID
			if (MoveGameData != null) rows.Add("movedata");
#endif
			if (CanLeaveToTitle) rows.Add("reset");
			rows.Add("exit");
			return rows.ToArray();
		}

		/// <summary>The fork's new-issue page, where GitHub offers the bug report and feature request forms (.github/ISSUE_TEMPLATE).</summary>
		private const string IssuesUrl = "https://github.com/ausnick2001/OpenFF3-Enhanced/issues/new/choose";

		/// <summary>Opens the issue chooser in the browser; the menu stays open (the game is held behind it).</summary>
		private static void OpenIssues()
		{
			try
			{
#if ANDROID
				// No shell to start a process: ask Android to show the page in the browser.
				Android.Content.Intent view = new Android.Content.Intent(Android.Content.Intent.ActionView, Android.Net.Uri.Parse(IssuesUrl));
				view.AddFlags(Android.Content.ActivityFlags.NewTask);
				Android.App.Application.Context.StartActivity(view);
#else
				System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(IssuesUrl) { UseShellExecute = true });
#endif
				Log.Write(LogChannel.General, "menu: opened " + IssuesUrl);
			}
			catch (Exception ex)
			{
				Log.Write(LogChannel.General, "menu: could not open " + IssuesUrl + " - " + ex.Message);
#if ANDROID
				// No browser on this device: show the address instead.
				try { Notices.Post("Report a bug or request a feature at github.com/ausnick2001/OpenFF3-Enhanced/issues"); } catch (Exception) { }
#endif
			}
		}

		private string _leave = "exit";   // what the confirmation page is for: exit | reset

		/// <summary>Reset only where the game can go back to the title: out in the world (the game's own way), or in a battle (the client starts again on the title), not on the title itself.</summary>
#if ANDROID
		private static bool CanLeaveToTitle => Restart.Possible && EngineApi.InWorld && !TitleEntries.Showing;   // from a battle it takes a restart, which Android cannot do
#else
		private static bool CanLeaveToTitle => Restart.Possible && ((EngineApi.InWorld && !TitleEntries.Showing) || InBattleNow);
#endif

		private static bool InBattleNow
		{
			get
			{
				try { return !GameProfile.IsFf4 && (GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getCurrentPart() == GlobalScope.GAMEPART.GAMEPART_BATTLE; }
				catch (Exception) { return false; }
			}
		}

		private void LeaveToTitle()
		{
			Close();
			DisplaySettings.Current.Save();
			Log.Write(LogChannel.General, "menu: reset, to the title");
			if (InBattleNow)
			{
				// A fight cannot be left from the inside (the world's way to the title is for the field); the client starts again on the title instead.
				if (Restart.ToTitle("reset in a battle")) Game.Exit();
				return;
			}
			try
			{
				GlobalScope.wld.CBaseSystem.setTitle(b: true);
				GlobalScope.wld.MapSound.stopBGM(15);
				ModMenus.LeaveMenus();
			}
			catch (Exception ex) { Log.Write(LogChannel.General, "menu: to the title: " + ex.Message); }
		}

		private int MainRow(string id) => Math.Max(0, Array.IndexOf(MainRows(), id));

		private PauseMenu(Game game) : base(game)
		{
			DrawOrder = int.MaxValue - 3;
			UpdateOrder = int.MaxValue - 3;
		}

		public static void Attach(Game game)
		{
			Instance = new PauseMenu(game);
			game.Components.Add(Instance);
		}

		/// <summary>Whether Esc or a pad's Start is down: what opens the menu, read each frame while it is closed. In one of the
		/// game's menus Esc is their Back (DesktopInput) - and a press begun there is not this menu's, even after that menu closed on it.
		/// With hold (the menu closed), the pad's Start counts only once held StartHold: a tap is the game's own Start, which
		/// skips its waits; Esc opens at once. Open, a tap of Start closes the menu.</summary>
		private static bool OpenKeyDown(bool hold)
		{
			KeyboardState keys = Keyboard.GetState();
			bool esc = Down(keys, Keys.Escape);
			if (!esc) _escForGameMenu = false;
			else if ((ModMenus.GameMenuUp || Environment.TickCount64 - Ff4Menu.OpenSeen < 100 || MoviePlayer.Current != null || SceneSkip.PromptOpen) && !IsOpen) _escForGameMenu = true;   // a movie's, or the skip question's, Esc is theirs
			if (esc && !_escForGameMenu) return true;
			// The pad's own Start, as the defaults have it: a rebinding is for the game, not for this menu.
			bool start = (DesktopInput.PadOnlyBits(defaultPad: true) & 8) != 0;   // Start (8): held, it opens the menu (Select, Share, is the map's)
			long now = Environment.TickCount64;
			if (!start) { _startSince = -1; return false; }
			if (_startSince < 0) _startSince = now;
			return !hold || now - _startSince >= StartHold;
		}

		private static bool _escForGameMenu;

		/// <summary>How long the pad's Start is held to open the menu, in milliseconds.</summary>
		private const long StartHold = 0;
		private static long _startSince = -1;

		public static void Open()
		{
			if (Instance == null || IsOpen) return;
			Instance._page = Page.Main;
			Instance._selected = 0;
			Instance._note = "";
			Instance._openEdge = true;
			Instance._previousKeys = Keyboard.GetState();
			Instance._previousPad = DesktopInput.RawPadBits(defaultPad: true);
			Instance._wasDown.Clear();
			foreach (Keys k in new[] { Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.W, Keys.A, Keys.S, Keys.D, Keys.Enter, Keys.Space, Keys.Z, Keys.X, Keys.Back, Keys.Escape }) if (Down(Instance._previousKeys, k)) Instance._wasDown.Add(k);
			Log.Write(LogChannel.General, "menu: opened (Esc / Start held)");
		}

		/// <summary>Open on the "Reset?" question (the second screen's Load button): Yes goes back to the title, where Continue and Load are; the hand starts on No.</summary>
		public static void OpenReset()
		{
			if (Instance == null || IsOpen || !CanLeaveToTitle) return;
			Open();
			if (!IsOpen) return;
			Instance._leave = "reset";
			Instance._page = Page.Quit;
			Instance._selected = 1;
		}

		private void Close()
		{
			if (_page == Page.Closed) return;
			_page = Page.Closed;
			_binding = null;
			_keyBinding = null;
			DisplaySettings.Current.Save();
			Log.Write(LogChannel.General, "menu: closed; settings.json written");
		}

		// A drive's injected keys count as held, so the menu can be tried unattended.
		private static bool Down(KeyboardState keys, Keys key) => keys.IsKeyDown(key) || DesktopInput.Injected.Contains(key);
		private bool Pressed(KeyboardState keys, Keys key) => Down(keys, key) && !_wasDown.Contains(key);
		private readonly HashSet<Keys> _wasDown = new HashSet<Keys>();

		public override void Update(GameTime gameTime)
		{
			if (!Game.IsActive && !Drive.Active) return;   // a drive's keys come whether the window has focus or not
			// Nothing else may own the keyboard: the text entry, the mod list, a mod's capture.
			bool othersOwn = (TextEntry.Instance != null && TextEntry.Instance.IsActive) || ModListScreen.IsOpen || AbilitiesMenu.IsOpen || QuestLogScreen.IsOpen || SaveFilePicker.IsOpen || UpdateScreen.IsOpen || GameFilesScreen.IsOpen || TexturesScreen.IsOpen || EngineInput.Captured;
			if (_page == Page.Closed)
			{
				if (othersOwn || RenderTest.Active) { _openEdge = OpenKeyDown(hold: true); return; }
				bool down = OpenKeyDown(hold: true);
				if (down && !_openEdge) Open();
				_openEdge = down;
				return;
			}

			KeyboardState keys = Keyboard.GetState();
			// The pad as the defaults have it (Cross confirms, Circle goes back), whatever it is bound to for the game:
			// otherwise a button bound wrongly here could take away the very buttons that put it right.
			int pad = DesktopInput.RawPadBits(defaultPad: true), edge = pad & ~_previousPad;
			_previousPad = pad;
			bool openDown = OpenKeyDown(hold: false);
			bool up = Pressed(keys, Keys.Up) || Pressed(keys, Keys.W) || (edge & 64) != 0;
			bool downKey = Pressed(keys, Keys.Down) || Pressed(keys, Keys.S) || (edge & 128) != 0;
			bool left = Pressed(keys, Keys.Left) || Pressed(keys, Keys.A) || (edge & 32) != 0;
			bool right = Pressed(keys, Keys.Right) || Pressed(keys, Keys.D) || (edge & 16) != 0;
			bool confirm = Pressed(keys, Keys.Enter) || Pressed(keys, Keys.Space) || Pressed(keys, Keys.Z) || (edge & 1) != 0;
			bool cancel = Pressed(keys, Keys.X) || Pressed(keys, Keys.Back) || (edge & 2) != 0 || (openDown && !_openEdge);
			_openEdge = openDown;
			_previousKeys = keys;
			_wasDown.Clear();
			foreach (Keys k in new[] { Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.W, Keys.A, Keys.S, Keys.D, Keys.Enter, Keys.Space, Keys.Z, Keys.X, Keys.Back, Keys.Escape }) if (Down(keys, k)) _wasDown.Add(k);

			if (_keyBinding != null)
			{
				// Awaiting a key for a button: the first key that goes down is it (every key is open to it, X and Z too); Esc, or the pad's B, gives up.
				Keys[] downNow = keys.GetPressedKeys();
				foreach (Keys k in downNow)
				{
					if (_keysHeld.Contains(k)) continue;
					if (k == Keys.Escape) { _keyBinding = null; _note = ""; break; }
					if (KeyBindings.Reserved(k)) { _note = KeyBindings.Name(k) + " is kept for the game: pick another key"; continue; }
					string mine = KeyLabel(_keyBinding);
					KeyBindings.Bind(_keyBinding, k, _keySlot, out string other);
					_note = KeyBindings.Name(k) + " is now key " + (_keySlot + 1) + " of " + mine + (other != null ? "  (" + KeyLabel(other) + " has " + KeyBindings.Describe(other) + " now)" : "");
					_keyBinding = null;
					break;
				}
				if (_keyBinding != null && (edge & 2) != 0) { _keyBinding = null; _note = ""; }
				_keysHeld = new HashSet<Keys>(downNow);
				return;
			}

			if (_binding != null)
			{
				// Awaiting a pad button for a DS button: the first one pressed is it; B on the keyboard or Esc gives up.
				string pressed = NewlyPressedPadButton();
				if (pressed != null) { Bind(_binding, pressed); _binding = null; _note = "bound"; }
				else if (Pressed(keys, Keys.Escape) || Pressed(keys, Keys.X)) { _binding = null; _note = ""; }
				return;
			}

			int count = Rows();
			if (up) { do _selected = (_selected + count - 1) % count; while (RowDisabled(_selected)); }
			if (downKey) { do _selected = (_selected + 1) % count; while (RowDisabled(_selected)); }

			// The mouse: a row under the pointer is selected; a click on it confirms.
			bool mouseDown = DesktopInput.MouseInView(out int mx, out int my);
			if (mouseDown && !_mouseWasDown)
			{
				// OpenFF: the button prompts at the foot are tappable: the A one confirms the highlighted row, the B one goes back.
				bool onHint = false;
				if (_hintBoxes != null && _hintButtons != null)
					for (int i = 0; i < _hintBoxes.Length && !onHint; i++)
						if (_hintBoxes[i].Contains(mx, my)) { onHint = true; if (_hintButtons[i] == Ui.PadButton.B) cancel = true; else confirm = true; }
				Layout layout = LayoutFor(_page);
				int row = (int)Math.Floor((my - layout.Top) / layout.Step);
				Rectangle hit = row >= 0 && row < count ? layout.RowAt(row) : Rectangle.Empty;
				if (!onHint && hit.Contains(mx, my) && !RowDisabled(row))
				{
					_selected = row; confirm = true;
					// OpenFF: a click on a stepper's left or right arrow steps that way (a click used to step up whichever arrow it was on).
					if (_stepBoxes != null && row < _stepBoxes.Length && _stepBoxes[row].Width > 0 && _stepBoxes[row].Contains(mx, my))
					{
						Rectangle box = _stepBoxes[row];
						int cell = (int)Math.Round(box.Height * 1.25f);
						if (mx < box.X + cell) { left = true; confirm = false; }
						else if (mx >= box.Right - cell) { right = true; confirm = false; }
					}
				}
			}
			_mouseWasDown = mouseDown;

			switch (_page)
			{
				case Page.Main:
					if (cancel) { Close(); return; }
					if (confirm)
					{
						// Resume, [Abilities,] Settings, Quality of Life, Exit game.
						string[] rows = MainRows();
						string id = rows[Math.Clamp(_selected, 0, rows.Length - 1)];
						if (id == "abilities") { Close(); AbilitiesMenu.Open(); return; }
						if (id == "skip") { Close(); SceneSkip.SkipNow(); return; }
						if (id == "quests") { Close(); QuestLogScreen.Open(); return; }
						if (id == "resume") Close();
						else if (id == "settings") { _page = Page.Settings; _selected = 0; _note = ""; }
						else if (id == "qol") { _page = Page.Qol; _selected = 0; _note = QolNote(0); }
						else if (id == "map") { _page = Page.Map; _selected = 0; _note = MapNote(0); }
						else if (id == "text") { _page = Page.Text; _selected = 0; _note = TextNote(0); }
						else if (id == "report") OpenIssues();
						else if (id == "movedata") { Close(); MoveGameData?.Invoke(); }
						else { _leave = id; _page = Page.Quit; _selected = 1; }
					}
					break;
				case Page.Qol:
					if (cancel) { _page = Page.Main; _selected = MainRow("qol"); DisplaySettings.Current.Save(); return; }
					if (up || downKey) _note = QolNote(_selected);
					if (left || right || confirm) ChangeQol(_selected, left ? -1 : 1, confirm);
					break;
				case Page.Text:
					if (cancel) { _page = Page.Main; _selected = MainRow("text"); DisplaySettings.Current.Save(); return; }
					if (up || downKey) _note = TextNote(_selected);
					if (left || right || confirm) ChangeText(_selected, left ? -1 : 1, confirm);
					break;
				case Page.Popups:
					if (cancel) { _page = Page.Text; _selected = 6; _note = ""; DisplaySettings.Current.Save(); return; }
					if (up || downKey) _note = PopupNote(_selected);
					if (left || right || confirm) ChangePopups(_selected, left ? -1 : 1, confirm);
					break;
				case Page.BattleMenus:
					if (cancel) { _page = Page.Text; _selected = 7; _note = ""; DisplaySettings.Current.Save(); return; }
					if (up || downKey) _note = BattleNote(_selected);
					if (left || right || confirm) ChangeBattle(_selected, left ? -1 : 1, confirm);
					break;
				case Page.Map:
					if (cancel) { _page = Page.Main; _selected = MainRow("map"); DisplaySettings.Current.Save(); return; }
					if (up || downKey) _note = MapNote(_selected);
					if (left || right || confirm) ChangeMap(_selected, left ? -1 : 1, confirm);
					break;
				case Page.Settings:
					if (cancel) { _page = Page.Main; _selected = MainRow("settings"); DisplaySettings.Current.Save(); return; }
					if ((up || downKey) && !_checking) _note = _selected == 9 ? "Requires restart. Save first!" : "";
#if ANDROID
					if ((up || downKey) && !_checking && _selected == 13) _note = "Auto uses a second screen if there is one. Dual also takes a TV";
#endif
					if (left || right || confirm) ChangeSetting(_selected, left ? -1 : 1, confirm);
					CheckNote();
					break;
				case Page.Buttons:
					if (cancel) { _page = Page.Settings; _selected = 11; return; }
					if (confirm)
					{
						if (_selected < DsButtons.Length) { SnapshotPadButtons(); _binding = DsButtons[_selected].Key; _note = "press the pad button for " + DsButtons[_selected].Label + "  (Esc gives up)"; }
						else if (_selected == DsButtons.Length) { DisplaySettings.Current.Pad = new DisplaySettings.PadMap(); _note = "the defaults are back"; }
						else { _page = Page.Settings; _selected = 11; }
					}
					break;
				case Page.Keymap:
					if (cancel) { _page = Page.Settings; _selected = 12; _note = ""; return; }
					if (left || right) { _keySlot = (_keySlot + (right ? 1 : KeyBindings.MaxKeys - 1)) % KeyBindings.MaxKeys; _note = "key " + (_keySlot + 1) + " of " + KeyBindings.MaxKeys + " selected: press Enter on one to set it"; }
					bool delete = keys.IsKeyDown(Keys.Delete) && !_deleteWas;
					_deleteWas = keys.IsKeyDown(Keys.Delete);
					if (delete && _selected < KeyRows.Length) _note = KeyBindings.Clear(KeyRows[_selected].Key, _keySlot) ? "key " + (_keySlot + 1) + " cleared" : "a button keeps at least one key";
					if (confirm)
					{
						if (_selected < KeyRows.Length) { _keysHeld = new HashSet<Keys>(keys.GetPressedKeys()); _keyBinding = KeyRows[_selected].Key; _note = "press key " + (_keySlot + 1) + " for " + KeyRows[_selected].Label + "  (Esc gives up)"; }
						else if (_selected == KeyRows.Length) { KeyBindings.Reset(); _note = "the defaults are back"; }
						else { _page = Page.Settings; _selected = 12; _note = ""; }
					}
					break;
				case Page.Quit:
					if (_leave == "forget")
					{
						if (cancel || (confirm && _selected != 0)) { _page = Page.Map; _selected = 7; _note = MapNote(7); return; }
						if (confirm) { Minimap.Forget(); _page = Page.Map; _selected = 7; _note = "every explored floor is forgotten"; }
						return;
					}
					if (cancel) { _page = Page.Main; _selected = MainRow(_leave); return; }
					if (confirm)
					{
						if (_selected == 0 && _leave != "exit") LeaveToTitle();
						else if (_selected == 0) { DisplaySettings.Current.Save(); Log.Write(LogChannel.General, "menu: exit game"); Game.Exit();
#if ANDROID
							// MonoGame's Exit only sends the app to the background here: end the process so the next start is a fresh one.
							Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
#endif
						}
						else { _page = Page.Main; _selected = MainRow(_leave); }
					}
					break;
			}
		}

		/// <summary>Whether the main page has the Abilities row: a hero on the mastery progression (FF5's way) in the party.</summary>
		private static bool AbilitiesRow
		{
			// Gone when a mod brings an Abilities screen of its own into the game's menu (Samples/Mastery does).
			get { try { return ProgressionLayer.AnyMastery && !ModMenus.HasScreen("abilities"); } catch (Exception) { return false; } }
		}

		/// <summary>A row shown greyed and passed over: the window size while the window is borderless (it draws at the desktop's size).</summary>
		private bool RowDisabled(int row) => (_page == Page.Settings && row == 1 && DisplaySettings.Current.Mode == "borderless") || (_page == Page.Popups && row >= 1 && row <= 4 && !Qol.S.BouncyDamagePopups) || (_page == Page.BattleMenus && row == 7 && HealthBars.Mode == HealthBars.Off);

		private int Rows()
		{
			switch (_page)
			{
				case Page.Main: return MainRows().Length;
#if ANDROID
				case Page.Settings: return 15;
#else
				case Page.Settings: return 14;
#endif
				case Page.Qol: return QolRows;
				case Page.Map: return MapRows;
				case Page.Text: return TextRows;
				case Page.Popups: return PopupRows;
				case Page.BattleMenus: return 10;
				case Page.Buttons: return DsButtons.Length + 2;
				case Page.Keymap: return KeyRows.Length + 2;
				case Page.Quit: return 2;
				default: return 1;
			}
		}

		/// <summary>One settings row turned: left/right cycle, confirm goes forward (or opens the buttons page / goes back).</summary>
		private void ChangeSetting(int row, int by, bool confirm)
		{
			DisplaySettings s = DisplaySettings.Current;
			GraphicsDeviceManager gdm = GlobalScope.m_Graphics?.GetGraphicsDeviceManager();
#if ANDROID
			if (row == 13)
			{
				string[] screens = { "auto", "single", "dual" };
				int at = Array.IndexOf(screens, s.DualScreen); if (at < 0) at = 0;
				s.DualScreen = screens[(at + by + screens.Length) % screens.Length];
				s.Save();
				DualScreenSpike.Apply();
				_note = "";
				return;
			}
			if (row == 14) row = 13;   // Back
			if (row == 0 || row == 1) { _note = "Android always fills the whole screen"; return; }
#endif
			switch (row)
			{
				case 0:
				{
					int i = Array.IndexOf(Modes, s.Mode); if (i < 0) i = 0;
					s.Mode = Modes[(i + by + Modes.Length) % Modes.Length];
					ApplyDisplay(gdm);
					_note = s.Mode == "borderless" ? "borderless full screen draws at your desktop's resolution" : "";
					break;
				}
				case 1:
				{
					if (s.Mode == "borderless") break;   // greyed out: borderless draws at the desktop's size, so the window size has no say
					(int W, int H)[] sizes = AvailableSizes(s.Mode);
					int i = -1;
					for (int k = 0; k < sizes.Length; k++) if (sizes[k].W == s.Width && sizes[k].H == s.Height) i = k;
					i = i < 0 ? (by > 0 ? 0 : sizes.Length - 1) : (i + by + sizes.Length) % sizes.Length;
					s.Width = sizes[i].W; s.Height = sizes[i].H;
					if (s.Mode == "windowed") ApplyDisplay(gdm);
					else _note = "";
					break;
				}
				case 2:
				{
					int i = Array.IndexOf(Msaas, s.Msaa); if (i < 0) i = 0;
					s.Msaa = Msaas[(i + by + Msaas.Length) % Msaas.Length];
					_note = "";
					break;
				}
				case 3:
					s.VSync = !s.VSync;
					if (gdm != null) { gdm.SynchronizeWithVerticalRetrace = s.VSync; try { gdm.ApplyChanges(); } catch (Exception) { } }
					_note = "";
					break;
				case 4:
				{
					string[] rates = { "30", "60", "max" };
					int i = Array.IndexOf(rates, s.Fps); if (i < 0) i = 1;
					s.Fps = rates[(i + by + rates.Length) % rates.Length];
					_note = "";
					break;
				}
				case 5:
					s.Run = s.Run == "stick" ? "hold" : "stick";
					break;
				case 6:
				{
					string[] modes = { "ask", "auto", "off" };
					int i = Array.IndexOf(modes, Updates.Mode); if (i < 0) i = 0;
					s.Updates = modes[(i + by + modes.Length) % modes.Length];
					_note = "";
					break;
				}
				case 7:
					if (confirm) { Updates.Check(asked: true); _checking = true; }
					break;
				case 8:
					// The game's files against the release's: the check's panel comes up over the game with its progress and answer.
					if (confirm) { s.Save(); Close(); GameFileCheck.Start(asked: true); }
					break;
				case 9:
					// The textures' pack again (an interrupted or declined download): a panel over the title asks before it replaces what is there.
					if (confirm) { s.Save(); Close(); HdTextures.Reinstall(); }
					break;
				case 10:
				{
					int i = Array.IndexOf(Ui.PadStyles, Ui.NormalisePadStyle(s.PadStyle));
					s.PadStyle = Ui.PadStyles[(i + by + Ui.PadStyles.Length) % Ui.PadStyles.Length];
					_note = "";
					break;
				}
				case 11:
					if (confirm) { _page = Page.Buttons; _selected = 0; _note = ""; }
					break;
				case 12:
					if (confirm) { _page = Page.Keymap; _selected = 0; _keySlot = 0; _note = "up to 3 keys for each function: Left/Right selects, Delete clears"; }
					break;
				case 13:
					if (confirm) { _page = Page.Main; _selected = MainRow("settings"); s.Save(); }
					break;
			}
		}

		// Settings' Check now asked: its answer in the note as it comes.
		private bool _checking;

		private void CheckNote()
		{
			if (!_checking) return;
			switch (Updates.Now)
			{
				case Updates.Stage.Checking: _note = "checking for updates..."; break;
				case Updates.Stage.UpToDate: _note = "you have the newest - OpenFF3 Enhanced " + Updates.Current.ToString(3); _checking = false; break;
				case Updates.Stage.Available: _note = "OpenFF3 Enhanced " + Updates.Found.Version.ToString(3) + " is out - it is offered at the next start"; _checking = false; break;
				case Updates.Stage.Failed: _note = Updates.Error ?? "the check did not go through"; _checking = false; break;
			}
		}

		private void ApplyDisplay(GraphicsDeviceManager gdm)
		{
			if (gdm == null) return;
			DisplaySettings s = DisplaySettings.Current;
			DisplayMode desktop = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
			try
			{
				gdm.IsFullScreen = s.Mode != "windowed";
				gdm.HardwareModeSwitch = s.Mode == "fullscreen";
				gdm.PreferredBackBufferWidth = s.Mode == "borderless" ? desktop.Width : s.Width;
				gdm.PreferredBackBufferHeight = s.Mode == "borderless" ? desktop.Height : s.Height;
				gdm.ApplyChanges();
				_note = "";
			}
			catch (Exception ex) { _note = "the display did not switch: " + ex.Message; }
		}

		private static void Bind(string dsButton, string padButton)
		{
			DisplaySettings.PadMap m = DisplaySettings.Current.Pad ??= new DisplaySettings.PadMap();
			switch (dsButton)
			{
				case "a": m.A = padButton; break;
				case "b": m.B = padButton; break;
				case "x": m.X = padButton; break;
				case "y": m.Y = padButton; break;
				case "l": m.L = padButton; break;
				case "r": m.R = padButton; break;
				case "start": m.Start = padButton; break;
				case "select": m.Select = padButton; break;
				case "run": m.RunButton = padButton; break;
				case "fast": m.Fast = padButton; break;
				case "auto": m.Auto = padButton; break;
				case "speed": m.SpeedUp = padButton; break;
				case "encounters": m.Encounters = padButton; break;
			}
		}

		// ---- font / dialogue ----

		// Dialogue box size, Dialogue text size, Speaker name size, Dialogue shadow, Menu text shadow, Battle descriptions, Damage popups (a page), Battle menus (a page), Back.
		private const int TextRows = 10;

		private static string Percent(float v) => Math.Round(v * 100) + "%";

		/// <summary>Whether a stepper row has a further value to the left and to the right; the rows that go round (most do) always have.</summary>
		private void StepEnds(int row, out bool canLeft, out bool canRight)
		{
			canLeft = canRight = true;
			DisplaySettings.QolSettings q = Qol.S;
			if (_page == Page.Text)
			{
				switch (row)
				{
					case 0: canLeft = DialogueSizing.Box > DialogueSizing.BoxMin + 0.001; canRight = DialogueSizing.Box < DialogueSizing.BoxMax - 0.001; break;
					case 1: canLeft = DialogueSizing.Text > DialogueSizing.TextMin + 0.001; canRight = DialogueSizing.Text < DialogueSizing.TextMax - 0.001; break;
					case 2: canLeft = DialogueSizing.Name > DialogueSizing.TextMin + 0.001; canRight = DialogueSizing.Name < DialogueSizing.TextMax - 0.001; break;
					case 3: ShadowEnds(q.DialogueShadow, q.DialogueShadowStrength, out canLeft, out canRight); break;
					case 4: ShadowEnds(q.MenuShadow, q.MenuShadowStrength, out canLeft, out canRight); break;
					case 5: canLeft = q.BattleDescriptions > 0; canRight = q.BattleDescriptions < 2; break;
				}
			}
			else if (_page == Page.BattleMenus && row == 0) { canLeft = BattleSizing.Box > BattleSizing.BoxMin + 0.001; canRight = BattleSizing.Box < BattleSizing.BoxMax - 0.001; }
			else if (_page == Page.BattleMenus && row == 1) { canLeft = BattleSizing.PartyBox > BattleSizing.BoxMin + 0.001; canRight = BattleSizing.PartyBox < BattleSizing.BoxMax - 0.001; }
			else if (_page == Page.BattleMenus && row == 2) { canLeft = BattleSizing.Text > BattleSizing.TextMin + 0.001; canRight = BattleSizing.Text < BattleSizing.TextMax - 0.001; }
			else if (_page == Page.BattleMenus && row == 8) { canLeft = Qol.S.BattleCameraBehind; canRight = !Qol.S.BattleCameraBehind; }
			else if (_page == Page.BattleMenus && row == 6) { canLeft = HealthBars.Mode > HealthBars.Off; canRight = HealthBars.Mode < HealthBars.Long; }
			else if (_page == Page.BattleMenus && row == 7) { canLeft = HealthBars.Mode != HealthBars.Off && HealthBars.Scheme > 0; canRight = HealthBars.Mode != HealthBars.Off && HealthBars.Scheme < HealthBars.SchemeNames.Length - 1; }
			else if (_page == Page.Popups && row == 3) ShadowEnds(q.DamagePopupShadow > 0, q.DamagePopupShadow, out canLeft, out canRight);
			else if (_page == Page.Map && row == 3) { canLeft = q.MinimapZoom > 0; canRight = q.MinimapZoom < MapZooms.Length - 1; }
			else if (_page == Page.Map && row == 4) { canLeft = q.MinimapSee > 0; canRight = q.MinimapSee < MapAreas.Length - 1; }
		}

		private static void ShadowEnds(bool on, int strength, out bool canLeft, out bool canRight)
		{
			int now = !on ? 0 : Math.Clamp(strength, 1, 3);
			canLeft = now > 0; canRight = now < 3;
		}

		private void ChangeText(int row, int by, bool confirm)
		{
			DisplaySettings.QolSettings q = Qol.S;
			switch (row)
			{
				case 0: q.DialogueSize = Math.Round(Math.Clamp(DialogueSizing.Box + 0.05 * by, DialogueSizing.BoxMin, DialogueSizing.BoxMax), 2); Qol.Changed("dialogue box size " + Percent(DialogueSizing.Box)); GlobalScope.wld.CMessageWindow.RefreshDefaultPosition(); break;
				case 1: q.DialogueTextSize = Math.Round(Math.Clamp(DialogueSizing.Text + 0.05 * by, DialogueSizing.TextMin, DialogueSizing.TextMax), 2); Qol.Changed("dialogue text size " + Percent(DialogueSizing.Text)); GlobalScope.wld.CMessageWindow.RefreshDefaultPosition(); break;
				case 2: q.NameSize = Math.Round(Math.Clamp(DialogueSizing.Name + 0.05 * by, DialogueSizing.TextMin, DialogueSizing.TextMax), 2); Qol.Changed("speaker name size " + Percent(DialogueSizing.Name)); GlobalScope.wld.CMessageWindow.RefreshDefaultPosition(); break;
				case 3: { int s = ShadowStep(q.DialogueShadow, q.DialogueShadowStrength, by, confirm); q.DialogueShadow = s > 0; if (s > 0) q.DialogueShadowStrength = s; Qol.Changed("dialogue shadow " + ShadowName(q.DialogueShadow, q.DialogueShadowStrength)); break; }
				case 4: { int s = ShadowStep(q.MenuShadow, q.MenuShadowStrength, by, confirm); q.MenuShadow = s > 0; if (s > 0) q.MenuShadowStrength = s; Qol.Changed("menu text shadow " + ShadowName(q.MenuShadow, q.MenuShadowStrength)); break; }
				case 5: { int m = q.BattleDescriptions + by; if (m > 2) m = confirm ? 0 : 2; q.BattleDescriptions = Math.Clamp(m, 0, 2); Qol.Changed("battle descriptions " + DescriptionNames[q.BattleDescriptions].ToLowerInvariant()); break; }
				case 6:
					if (confirm) { _page = Page.Popups; _selected = 0; _note = PopupNote(0); }
					return;
				case 7:
					if (confirm) { _page = Page.BattleMenus; _selected = 0; _note = BattleNote(0); }
					return;
				case 8: q.TouchButtons = !q.TouchButtons; Qol.Changed("touch buttons " + (q.TouchButtons ? "on" : "off")); break;
				case 9:
					if (confirm) { _page = Page.Main; _selected = MainRow("text"); DisplaySettings.Current.Save(); }
					return;
			}
			_note = TextNote(row);
		}

		// ---- battle menus ----

		// Menu size, Party menu size, Text size, Back. The note under them is always the one warning: the windows are made as a battle begins.
		private static string BattleNote(int row) => row == 8 ? "Classic: the overhead view throughout. Behind (Vanilla): behind the party, as in the original game" : row == 7 ? "Colour scheme for health bars" : row == 6 ? "A bar for each hero's health on the party panel" : row == 5 ? "Shows who acts next down the right side of the battle screen" : row == 4 ? "No name lists when choosing a target: the hand points at them instead" : row == 3 ? "Condenses battle menus by reducing empty space" : "Changing size mid-battle will lead to visual glitches until the next battle";

		private void ChangeBattle(int row, int by, bool confirm)
		{
			DisplaySettings.QolSettings q = Qol.S;
			switch (row)
			{
				case 0: q.BattleBoxSize = Math.Round(Math.Clamp(BattleSizing.Box + 0.05 * by, BattleSizing.BoxMin, BattleSizing.BoxMax), 2); Qol.Changed("battle menu size " + Percent(BattleSizing.Box)); break;
				case 1: q.BattlePartySize = Math.Round(Math.Clamp(BattleSizing.PartyBox + 0.05 * by, BattleSizing.BoxMin, BattleSizing.BoxMax), 2); Qol.Changed("battle party size " + Percent(BattleSizing.PartyBox)); break;
				case 2: q.BattleTextSize = Math.Round(Math.Clamp(BattleSizing.Text + 0.05 * by, BattleSizing.TextMin, BattleSizing.TextMax), 2); Qol.Changed("battle text size " + Percent(BattleSizing.Text)); break;
				case 3: q.BattleCompact = !q.BattleCompact; Qol.Changed("battle compact mode " + (q.BattleCompact ? "on" : "off")); break;
				case 4: q.BattleDeclutter = !q.BattleDeclutter; Qol.Changed("reduce clutter in battle " + (q.BattleDeclutter ? "on" : "off")); break;
				case 5: q.TurnOrderBar = !q.TurnOrderBar; Qol.Changed("turn order bar " + (q.TurnOrderBar ? "on" : "off")); break;
				case 6: { int m = HealthBars.Mode + by; if (m > HealthBars.Long) m = confirm ? HealthBars.Off : HealthBars.Long; q.HealthBars = Math.Clamp(m, HealthBars.Off, HealthBars.Long); Qol.Changed("health bars " + HealthBars.Names[q.HealthBars].ToLowerInvariant()); break; }
				case 7:
				{
					if (HealthBars.Mode == HealthBars.Off) break;   // greyed out while the bars are off
					int m = HealthBars.Scheme + by; int last = HealthBars.SchemeNames.Length - 1;
					if (m > last) m = confirm ? 0 : last;
					q.HealthBarColours = Math.Clamp(m, 0, last); Qol.Changed("health bar colour scheme " + HealthBars.SchemeNames[q.HealthBarColours].ToLowerInvariant()); break;
				}
				case 8: q.BattleCameraBehind = confirm ? !q.BattleCameraBehind : by > 0; Qol.Changed("battle camera " + (q.BattleCameraBehind ? "behind (vanilla)" : "classic")); break;
				case 9:
					if (confirm) { _page = Page.Text; _selected = 7; _note = ""; DisplaySettings.Current.Save(); }
					return;
			}
			_note = BattleNote(row);
		}

		/// <summary>A shadow setting as one of Off, Light, Medium, Heavy.</summary>
		private static string ShadowName(bool on, int strength) => !on ? "Off" : strength >= 3 ? "Heavy" : strength == 2 ? "Medium" : "Light";

		/// <summary>The next shadow setting (0 off, 1 light, 2 medium, 3 heavy) a step to the left or right; confirm goes round from heavy to off.</summary>
		private static int ShadowStep(bool on, int strength, int by, bool confirm)
		{
			int now = !on ? 0 : Math.Clamp(strength, 1, 3);
			int next = now + by;
			if (next > 3) next = confirm ? 0 : 3;
			return Math.Max(next, 0);
		}

		// ---- damage popups ----

		// Style, Colour, Size, Shadow, Weakness, Back.
		private const int PopupRows = 6;
		private static readonly string[] PopupColours = { "Red", "White", "Gold" };
		private static readonly string[] DescriptionNames = { "Off", "Minimal", "On" };
		private static readonly string[] PopupStyleNames = { "Original (upscaled)", "Bouncy", "Original" };

		/// <summary>The style row as an index into PopupStyleNames: 0 our font still, 1 our font bouncing, 2 the game's own sprites.</summary>
		private static int PopupStyle(DisplaySettings.QolSettings q) => !q.BouncyDamagePopups ? 2 : q.DamagePopupAnimated ? 1 : 0;

		/// <summary>The page's note for a row: what Colour and Size change, else what Bouncy is, or that the game's own sprites cannot be changed.</summary>
		private static string PopupNote(int row) => row == 1 ? "Changes the colour of the damage numbers" : row == 2 ? "Changes the size of the damage numbers" : row == 4 ? WeaknessNote(Qol.S.WeaknessMode) : !Qol.S.BouncyDamagePopups ? "Uses the game's native textures, cannot be customised" : Qol.S.DamagePopupAnimated ? "FF3 NES / FF6-style staggered bouncy damage, hit, critical and miss popups" : "";
		private static readonly string[] PopupSizes = { "Small", "Medium", "Large" };
		private static readonly string[] WeaknessNames = { "Off", "On", "Numbers only", "Bounce only" };

		private static string WeaknessNote(int mode) => mode == 1 ? "Orange + higher bounce = enemy weakness. Blue + lower bounce = resisted"
			: mode == 2 ? "Orange = enemy weakness, blue = resisted"
			: mode == 3 ? "High bounce = enemy weakness, low bounce = resisted"
			: "Damage colour and/or bounce shows if an enemy is weak to or resists a hit";

		private void ChangePopups(int row, int by, bool confirm)
		{
			DisplaySettings.QolSettings q = Qol.S;
			switch (row)
			{
				case 0:
				{
					int next = ((PopupStyle(q) + by) % 3 + 3) % 3;
					q.BouncyDamagePopups = next != 2;
					q.DamagePopupAnimated = next == 1;
					Qol.Changed("damage popups " + PopupStyleNames[next].ToLowerInvariant());
					break;
				}
				case 1:
					q.DamagePopupColour = ((Math.Clamp(q.DamagePopupColour, 0, 2) + by) % 3 + 3) % 3;
					Qol.Changed("damage popup colour " + PopupColours[q.DamagePopupColour].ToLowerInvariant());
					break;
				case 2:
					q.DamagePopupSize = ((Math.Clamp(q.DamagePopupSize, 0, 2) + by) % 3 + 3) % 3;
					Qol.Changed("damage popup size " + PopupSizes[q.DamagePopupSize].ToLowerInvariant());
					break;
				case 3:
					q.DamagePopupShadow = ShadowStep(q.DamagePopupShadow > 0, q.DamagePopupShadow, by, confirm);
					Qol.Changed("damage popup shadow " + ShadowName(q.DamagePopupShadow > 0, q.DamagePopupShadow).ToLowerInvariant());
					break;
				case 4:
					q.WeaknessMode = ((Math.Clamp(q.WeaknessMode, 0, 3) + by) % 4 + 4) % 4;
					Qol.Changed("weakness " + WeaknessNames[q.WeaknessMode].ToLowerInvariant());
					break;
				case 5:
					if (confirm) { _page = Page.Text; _selected = 6; _note = ""; DisplaySettings.Current.Save(); }
					return;
			}
			_note = PopupNote(row);
		}

		// Only the battle descriptions row has a note; the others explain themselves.
		private static string TextNote(int row) => row == 5 ? "Minimal skips the obvious commands, like Attack and Guard" : row == 8 ? "Off: hides the on-screen touch buttons; the pad and keys still work" : "";

		/// <summary>The main page's row: what is changed, in a few words.</summary>
		private static string TextSummary()
		{
			return DialogueSizing.Box < 0.999f || Math.Abs(DialogueSizing.Text - 1) > 0.001f || Math.Abs(DialogueSizing.Name - 1) > 0.001f ? "box " + Percent(DialogueSizing.Box) : !Qol.S.DialogueShadow || !Qol.S.MenuShadow ? "shadows changed" : "as the game";
		}

		// ---- minimap ----

		// Minimap, Type, Size, Zoom, Area uncovered, Style, Chests, Forget explored maps, Back.
		private const int MapRows = 9;

		private static readonly string[] MapSizes = { "Small", "Medium", "Large" };
		private static readonly string[] MapZooms = { "50%", "75%", "100%", "150%", "200%" };
		private static readonly string[] MapAreas = { "50%", "75%", "100%", "125%", "150%" };

		private void ChangeMap(int row, int by, bool confirm)
		{
			DisplaySettings.QolSettings q = Qol.S;
			switch (row)
			{
				case 0: q.Minimap = !q.Minimap; Qol.Changed("minimap " + (q.Minimap ? "on" : "off")); break;
				case 1: q.MinimapFog = !q.MinimapFog; Qol.Changed("minimap " + (q.MinimapFog ? "fog of war" : "complete")); break;
				case 2: q.MinimapSize = ((q.MinimapSize + by) % 3 + 3) % 3; Qol.Changed("minimap size " + MapSizes[q.MinimapSize]); break;
				case 3: q.MinimapZoom = Math.Clamp(q.MinimapZoom + by, 0, MapZooms.Length - 1); Qol.Changed("minimap zoom " + MapZooms[q.MinimapZoom]); break;
				case 4: q.MinimapSee = Math.Clamp(q.MinimapSee + by, 0, MapAreas.Length - 1); Qol.Changed("minimap area uncovered " + MapAreas[q.MinimapSee]); break;
				case 5: q.MinimapOpaque = !q.MinimapOpaque; Qol.Changed("minimap " + (q.MinimapOpaque ? "opaque" : "transparent")); break;
				case 6: q.MinimapChests = !q.MinimapChests; Qol.Changed("minimap chests " + (q.MinimapChests ? "on" : "off")); break;
				case 7:
					if (confirm) { _leave = "forget"; _page = Page.Quit; _selected = 1; }   // asks first: the maps cannot be got back
					return;
				case 8:
					if (confirm) { _page = Page.Main; _selected = MainRow("map"); DisplaySettings.Current.Save(); }
					return;
			}
			_note = MapNote(row);
		}

		private static string MapNote(int row)
		{
			switch (row)
			{
				case 0: return "Minimap off or on. May spoil hidden passages and chests";
				case 1: return "Complete: the whole floor is shown from the start, even behind walls";
				case 2: return "how big the map is in its corner";
				case 3: return "How zoomed the map is. Lower % = more of the map visible";
				case 4: return "Fog of war: amount of map uncovered. Higher % may spoil secrets";
				case 5: return "Transparent - game partially visible behind minimap";
				case 6: return "Shows unopened chests on minimap";
				case 7: return "Fog of war only: deletes all map progress made";
				default: return "";
			}
		}

		/// <summary>The main page's row: the map's state in a few words.</summary>
		private static string MapSummary()
		{
			DisplaySettings.QolSettings q = Qol.S;
			return q.Minimap ? (q.MinimapFog ? "fog of war" : "complete") : "off";
		}

		// ---- quality of life ----

		// Speed, Encounter rate, Battle EXP, Job EXP, Save anywhere, Job change adjustment, Turn-based battles, Critical hit flash, Indicator, Transition sounds, Performance overlay, Back.
		private const int QolRows = 12;

		/// <summary>One quality-of-life row turned: left/right go through its values, confirm forward (or back, on Back).</summary>
		private void ChangeQol(int row, int by, bool confirm)
		{
			DisplaySettings.QolSettings q = Qol.S;
			switch (row)
			{
				case 0:
					q.Speed = (int)Qol.Next(Array.ConvertAll(Qol.Speeds, x => (double)x), Qol.Speed, by);
					Qol.Changed("speed x" + q.Speed);
					break;
				case 1:
					q.EncounterRate = Qol.Next(Qol.Rates, Qol.EncounterRate, by);
					q.Encounters = true;
					Qol.Changed("encounter rate " + Qol.Times(q.EncounterRate));
					break;
				case 2:
					q.Exp = Qol.Next(Qol.Multipliers, q.Exp, by);
					Qol.Changed("EXP " + Qol.Times(q.Exp));
					break;
				case 3:
					q.JobExp = Qol.Next(Qol.Multipliers, q.JobExp, by);
					Qol.Changed("job EXP " + Qol.Times(q.JobExp));
					break;
				case 4:
					q.SaveAnywhere = !q.SaveAnywhere;
					Qol.Changed("save anywhere " + (q.SaveAnywhere ? "on" : "off"));
					break;
				case 5:
					q.JobAdjustment = !q.JobAdjustment;
					Qol.Changed("job change adjustment " + (q.JobAdjustment ? "on" : "off"));
					break;
				case 6:
					q.TurnBased = !q.TurnBased;
					Qol.Changed("turn-based battles " + (q.TurnBased ? "on" : "off"));
					break;
				case 7:
					q.CriticalFlash = !q.CriticalFlash;
					Qol.Changed("critical hit flash " + (q.CriticalFlash ? "on" : "off"));
					break;
				case 8:
					// Off, then speed and encounters only, then everything that is changed.
					int level = !q.Indicator ? 0 : q.IndicatorSimple ? 1 : 2;
					level = ((level + by) % 3 + 3) % 3;
					q.Indicator = level != 0; q.IndicatorSimple = level == 1;
					Qol.Changed("indicator " + (level == 0 ? "off" : level == 1 ? "speed and encounters" : "all"));
					break;
				case 9:
					q.TransitionSounds = !q.TransitionSounds;
					Qol.Changed("transition sounds " + (q.TransitionSounds ? "on" : "off"));
					break;
				case 10:
					q.PerfDisplay = ((q.PerfDisplay + by) % 3 + 3) % 3;   // off, basic, full
					Qol.Changed("performance overlay " + (q.PerfDisplay == 0 ? "off" : q.PerfDisplay == 1 ? "basic" : "full"));
					break;
				case 11:
					if (confirm) { _page = Page.Main; _selected = MainRow("qol"); DisplaySettings.Current.Save(); }
					return;
			}
			_note = QolNote(row);
		}

		/// <summary>What a quality-of-life row does, under the list.</summary>
		private static string QolNote(int row)
		{
			switch (row)
			{
				case 0: return "The whole game runs faster. F8 while playing, Shift+F8 back";
				case 1: return "How often random battles come, x1 is the game's own. x0: none, story fights still happen; F11 switches";
				case 2: return "EXP from each battle, multiplied";
				case 3: return "job EXP from each action in battle, multiplied";
				case 4: return "";
				case 5: return "Off: no lowered stats after a job change. On: the game's default";
				case 6: return "on: similar to FFX - heroes act as soon as a command is input";
				case 7: return "Off: no white screen flash when a hit is critical";
				case 8: return "Text overlay in top-left corner indicating what features are on";
				case 9: return "Off: silences the swoosh as an area loads and as the menu opens and closes";
				case 10: return "";
				default: return "";
			}
		}

		/// <summary>The main page's row: what is on, or that nothing is.</summary>
		private static string QolSummary()
		{
			DisplaySettings.QolSettings q = Qol.S;
			List<string> on = new List<string>();
			if (Qol.Speed != 1) on.Add("speed " + Qol.Times(Qol.Speed));
			if (Math.Abs(Qol.EncounterRate - 1) > 1e-9) on.Add(Qol.EncounterRate <= 0 ? "no encounters" : "encounter rate " + Qol.Times(Qol.EncounterRate));
			if (Math.Abs(q.Exp - 1) > 1e-9) on.Add("EXP " + Qol.Times(q.Exp));
			if (Math.Abs(q.JobExp - 1) > 1e-9) on.Add("job EXP " + Qol.Times(q.JobExp));
			if (q.SaveAnywhere) on.Add("save anywhere");
			if (!q.JobAdjustment) on.Add("no adjustment");
			if (!q.TurnBased) on.Add("classic battles");
			if (!q.CriticalFlash) on.Add("no critical flash");
			if (!q.TransitionSounds) on.Add("no transition sounds");
			if (q.BattleDescriptions == 0) on.Add("no battle descriptions"); else if (q.BattleDescriptions == 1) on.Add("minimal battle descriptions");
			if (on.Count == 0) return "as the game plays";
			string all = string.Join(", ", on);
			return all.Length > 40 ? on.Count + " on" : all;
		}

		/// <summary>A button's keys on the Keyboard configuration page: the chosen row shows all three slots with the one being edited in brackets.</summary>
		private string KeyValue(string id, bool chosen)
		{
			if (!chosen) return KeyBindings.Describe(id);
			Keys[] keys = KeyBindings.For(id);
			string[] shown = new string[KeyBindings.MaxKeys];
			for (int i = 0; i < shown.Length; i++)
			{
				string name = i < keys.Length ? KeyBindings.Name(keys[i]) : "-";
				shown[i] = i == _keySlot ? "[" + name + "]" : name;
			}
			return string.Join("  /  ", shown) + (keys.Length > shown.Length ? "  /  ..." : "");
		}

		/// <summary>A button's name on the Keyboard configuration page.</summary>
		private static string KeyLabel(string id)
		{
			foreach ((string Key, string Label) row in KeyRows) if (row.Key == id) return row.Label;
			return id;
		}

		private static string Bound(string dsButton)
		{
			DisplaySettings.PadMap m = DisplaySettings.Current.Pad ?? new DisplaySettings.PadMap();
			switch (dsButton)
			{
				case "a": return m.A; case "b": return m.B; case "x": return m.X; case "y": return m.Y;
				case "l": return m.L; case "r": return m.R; case "start": return m.Start; case "select": return m.Select;
				case "run": return m.RunButton; case "fast": return m.Fast; case "auto": return m.Auto;
				case "speed": return m.SpeedUp; case "encounters": return m.Encounters;
				default: return "";
			}
		}

		private static readonly string[] PadButtonNames = { "cross", "circle", "square", "triangle", "l1", "r1", "l2", "r2", "l3", "r3", "options", "share", "touchpad" };

		/// <summary>The pad buttons held now count as already down: the press that starts a rebinding (Cross on the row) must not be taken as the new button too.</summary>
		private void SnapshotPadButtons()
		{
			for (int i = 0; i < 4; i++)
			{
				GamePadState pad;
				try { pad = GamePad.GetState((PlayerIndex)i); } catch (Exception) { continue; }
				if (!pad.IsConnected) continue;
				int now = 0;
				for (int b = 0; b < PadButtonNames.Length; b++) if (DisplaySettings.Held(pad, PadButtonNames[b])) now |= 1 << b;
				_previousPadRaw = now;
				return;
			}
		}

		/// <summary>The pad button that went down since the last look, by its name; null for none.</summary>
		private string NewlyPressedPadButton()
		{
			for (int i = 0; i < 4; i++)
			{
				GamePadState pad;
				try { pad = GamePad.GetState((PlayerIndex)i); } catch (Exception) { continue; }
				if (!pad.IsConnected) continue;
				int now = 0;
				for (int b = 0; b < PadButtonNames.Length; b++) if (DisplaySettings.Held(pad, PadButtonNames[b])) now |= 1 << b;
				int fresh = now & ~_previousPadRaw;
				_previousPadRaw = now;
				for (int b = 0; b < PadButtonNames.Length; b++) if ((fresh & (1 << b)) != 0) return PadButtonNames[b];
				return null;
			}
			return null;
		}

		// What a row shows on its right: nothing, a stepper (left / right go through values), a switch, a text, or a chevron (a page).
		private enum Kind { None, Stepper, Switch, Text, Page }

		/// <summary>The steppers' boxes as the page was last drawn, in the menu's 800 x 480 units (empty for a row that is not one).</summary>
		private static Rectangle[] _stepBoxes;
		private static Rectangle[] _hintBoxes;          // where the foot's button prompts are, for a tap on one (touch)
		private static Ui.PadButton[] _hintButtons;

		/// <summary>A row's icon, what it shows on its right, whether a switch is on, and a muted word beside it ("as the game plays").</summary>
		private Kind RowKind(int row, out UiTheme.Icon? icon, out bool on, out string hint)
		{
			DisplaySettings s = DisplaySettings.Current;
			icon = null; on = false; hint = null;
			switch (_page)
			{
				case Page.Main:
				{
					string[] rows = MainRows();
					string id = rows[Math.Clamp(row, 0, rows.Length - 1)];
					icon = id == "resume" || id == "skip" ? UiTheme.Icon.Resume : id == "abilities" || id == "quests" ? UiTheme.Icon.Abilities : id == "settings" ? UiTheme.Icon.Settings : id == "qol" ? UiTheme.Icon.Quality : id == "map" ? UiTheme.Icon.Window : id == "text" ? UiTheme.Icon.Adjustment : id == "report" ? UiTheme.Icon.Indicator : id == "movedata" ? UiTheme.Icon.Save : id == "reset" ? UiTheme.Icon.Settings : UiTheme.Icon.Exit;
					return Kind.None;
				}
				case Page.Qol:
				{
					DisplaySettings.QolSettings q = Qol.S;
					switch (row)
					{
						case 0: icon = UiTheme.Icon.Speed; return Kind.Stepper;
						case 1: icon = UiTheme.Icon.Encounters; return Kind.Stepper;
						case 2: icon = UiTheme.Icon.Exp; return Kind.Stepper;
						case 3: icon = UiTheme.Icon.JobExp; return Kind.Stepper;
						case 4: icon = UiTheme.Icon.Save; on = q.SaveAnywhere; return Kind.Switch;
						case 5: icon = UiTheme.Icon.Adjustment; on = q.JobAdjustment; return Kind.Switch;
						case 6: icon = UiTheme.Icon.Encounters; on = q.TurnBased; return Kind.Switch;
						case 7: icon = UiTheme.Icon.Quality; on = q.CriticalFlash; return Kind.Switch;
						case 8: icon = UiTheme.Icon.Indicator; return Kind.Stepper;
						case 9: icon = UiTheme.Icon.Quality; on = q.TransitionSounds; return Kind.Switch;
						case 10: icon = UiTheme.Icon.Indicator; return Kind.Stepper;
						default: icon = UiTheme.Icon.Back; return Kind.None;
					}
				}
				case Page.Text:
					switch (row)
					{
						case 0: icon = UiTheme.Icon.WindowSize; return Kind.Stepper;
						case 1: icon = UiTheme.Icon.Adjustment; return Kind.Stepper;
						case 2: icon = UiTheme.Icon.Adjustment; return Kind.Stepper;
						case 3: icon = UiTheme.Icon.Window; return Kind.Stepper;
						case 4: icon = UiTheme.Icon.Window; return Kind.Stepper;
						case 5: icon = UiTheme.Icon.Window; return Kind.Stepper;
						case 6: icon = UiTheme.Icon.Quality; return Kind.Page;
						case 7: icon = UiTheme.Icon.WindowSize; return Kind.Page;
						case 8: icon = UiTheme.Icon.Window; on = Qol.S.TouchButtons; return Kind.Switch;
						default: icon = UiTheme.Icon.Back; return Kind.None;
					}
				case Page.BattleMenus:
					switch (row)
					{
						case 0: icon = UiTheme.Icon.WindowSize; return Kind.Stepper;
						case 1: icon = UiTheme.Icon.WindowSize; return Kind.Stepper;
						case 2: icon = UiTheme.Icon.Adjustment; return Kind.Stepper;
						case 3: icon = UiTheme.Icon.WindowSize; on = Qol.S.BattleCompact; return Kind.Switch;
						case 4: icon = UiTheme.Icon.Indicator; on = Qol.S.BattleDeclutter; return Kind.Switch;
						case 5: icon = UiTheme.Icon.Indicator; on = Qol.S.TurnOrderBar; return Kind.Switch;
						case 6: icon = UiTheme.Icon.Indicator; return Kind.Stepper;
						case 7: icon = UiTheme.Icon.Indicator; return Kind.Stepper;
						case 8: icon = UiTheme.Icon.Window; return Kind.Stepper;
						default: icon = UiTheme.Icon.Back; return Kind.None;
					}
				case Page.Popups:
					switch (row)
					{
						case 0: icon = UiTheme.Icon.Quality; return Kind.Stepper;
						case 1: icon = UiTheme.Icon.Adjustment; return Kind.Stepper;
						case 2: icon = UiTheme.Icon.WindowSize; return Kind.Stepper;
						case 3: icon = UiTheme.Icon.Window; return Kind.Stepper;
						case 4: icon = UiTheme.Icon.Quality; return Kind.Stepper;
						default: icon = UiTheme.Icon.Back; return Kind.None;
					}
				case Page.Map:
				{
					DisplaySettings.QolSettings q = Qol.S;
					switch (row)
					{
						case 0: icon = UiTheme.Icon.Window; on = q.Minimap; return Kind.Switch;
						case 1: icon = UiTheme.Icon.Quality; return Kind.Stepper;
						case 2: icon = UiTheme.Icon.WindowSize; return Kind.Stepper;
						case 3: icon = UiTheme.Icon.WindowSize; return Kind.Stepper;
						case 4: icon = UiTheme.Icon.Adjustment; return Kind.Stepper;
						case 5: icon = UiTheme.Icon.Window; return Kind.Stepper;
						case 6: icon = UiTheme.Icon.Quality; on = q.MinimapChests; return Kind.Switch;
						case 7: icon = UiTheme.Icon.Exit; return Kind.None;
						default: icon = UiTheme.Icon.Back; return Kind.None;
					}
				}
				case Page.Settings:
#if ANDROID
					if (row == 13) { icon = UiTheme.Icon.Window; return Kind.Stepper; }
					if (row == 14) row = 13;   // Back
					if (row == 0 || row == 1) { icon = row == 0 ? UiTheme.Icon.Window : UiTheme.Icon.WindowSize; return Kind.Text; }   // nothing to change on Android: the value is only shown
#endif
					switch (row)
					{
						case 0: icon = UiTheme.Icon.Window; return Kind.Stepper;
						case 1: icon = UiTheme.Icon.WindowSize; return Kind.Stepper;
						case 2: icon = UiTheme.Icon.AntiAliasing; return Kind.Stepper;
						case 3: icon = UiTheme.Icon.VSync; on = s.VSync; return Kind.Switch;
						case 4: icon = UiTheme.Icon.FrameRate; return Kind.Stepper;
						case 5: icon = UiTheme.Icon.Run; return Kind.Stepper;
						case 6: icon = UiTheme.Icon.Indicator; return Kind.Stepper;
						case 7: icon = UiTheme.Icon.Resume; return Kind.Page;
						case 8: icon = UiTheme.Icon.Save; return Kind.Page;
						case 9: icon = UiTheme.Icon.Quality; return Kind.Page;
						case 10: icon = UiTheme.Icon.Pad; return Kind.Stepper;
						case 11: icon = UiTheme.Icon.Pad; return Kind.Page;
						case 12: icon = UiTheme.Icon.Pad; return Kind.Page;
						default: icon = UiTheme.Icon.Back; return Kind.None;
					}
				case Page.Buttons:
					return row < DsButtons.Length ? Kind.Text : Kind.None;
				case Page.Keymap:
					return row < KeyRows.Length ? Kind.Text : Kind.None;
				default:
					icon = row == 0 ? UiTheme.Icon.Exit : UiTheme.Icon.Resume;
					return Kind.None;
			}
		}

		private UiTheme.Icon? TitleIcon() => _page == Page.Settings || _page == Page.Qol || _page == Page.Map || _page == Page.Text || _page == Page.Popups || _page == Page.BattleMenus ? UiTheme.Icon.Settings : _page == Page.Buttons || _page == Page.Keymap ? UiTheme.Icon.Pad : _page == Page.Quit ? UiTheme.Icon.Exit : (UiTheme.Icon?)null;

		// OpenFF: on a window wider than 16:9 this screen is drawn in the centred 16:9 frame (WideScreen), as it always was on 16:9.
		public override void Draw(GameTime gameTime)
		{
			var framed = WideScreen.EnterFrame(GraphicsDevice);
			try { DrawInFrame(gameTime); }
			finally { WideScreen.Leave(GraphicsDevice, framed); }
		}

		private void DrawInFrame(GameTime gameTime)
		{
			if (_page == Page.Closed || RenderTest.Active) return;
			DrawMenu();
		}

		// Text with a soft black shadow, as the party menu's has.
		private static void L(GlobalScope.Graphics g, string text, float x, float top, float h, int size, Color c)
		{
			Ui.Left(g, text, x + 1, top + 1, h, size, new Color(0, 0, 0, 210));
			Ui.Left(g, text, x, top, h, size, c);
		}

		private static void C(GlobalScope.Graphics g, string text, Rectangle r, int size, Color c)
		{
			Ui.Centred(g, text, new Rectangle(r.X + 1, r.Y + 1, r.Width, r.Height), size, new Color(0, 0, 0, 210));
			Ui.Centred(g, text, r, size, c);
		}

		/// <summary>The size of a pad button's icon on a row of the Controller configuration page.</summary>
		private static float BoundDisc(Rectangle row) => Math.Min(18f, row.Height - 2f);

		private void DrawMenu()
		{
			GlobalScope.Graphics graphics = GlobalScope.m_Graphics;
			if (graphics == null) return;
			EnsureResources();
			UiTheme.Ensure(GraphicsDevice);
			Viewport view = GraphicsDevice.Viewport;
			int count = Rows();
			Layout layout = LayoutFor(_page);
			Rectangle panel = layout.Panel;
			bool compact = _page == Page.Buttons || _page == Page.Keymap;
			int rowSize = compact ? 9 : _page == Page.Main || _page == Page.Quit ? 12 : 11, titleSize = _page == Page.Main ? 19 : 16, subSize = 9, hintSize = 9, noteSize = 9;
			float titleY = panel.Y + 16, dividerY = panel.Y + 62, hintY = panel.Bottom - 22;
			UiTheme.Icon? titleIcon = TitleIcon();
			float titleX = panel.X + 30;
			Rectangle note = new Rectangle(panel.X + 20, (int)(layout.Top + count * layout.Step + 4), panel.Width - 40, compact ? 22 : 36);

			// The values' places: a stepper's box and a switch, sized to what they show.
			Rectangle[] valueBox = new Rectangle[count];
			float[] boundWidth = new float[count];   // a pad button shown as its icon (the Controller configuration page): the icon's width
			TrueTypeText.TitleFace = false;   // the menu uses the same face as the rest of the game
			try
			{
				for (int row = 0; row < count; row++)
				{
					Rectangle r = layout.RowAt(row);
					Kind kind = RowKind(row, out _, out _, out _);
					RowText(row, out _, out string value);
					if (kind == Kind.Text && _page == Page.Buttons && row < DsButtons.Length && _binding != DsButtons[row].Key) boundWidth[row] = Ui.BoundWidth(graphics, value, BoundDisc(r), rowSize);
					int h = (int)Math.Round(r.Height - 3f);   // nearly the row's whole height, so the lettering sits inside it
					int top = r.Y + (r.Height - h) / 2 + Nudge(row, layout);
					if (kind == Kind.Stepper)
					{
						int w = Math.Max(150, (int)Math.Ceiling(Ui.Width(graphics, value ?? "", rowSize)) + (int)(h * 2.5f) + 36);
						w = Math.Min(w, r.Width - 190);
						valueBox[row] = new Rectangle(r.Right - 8 - w, top, w, h);
					}
					else if (kind == Kind.Switch) valueBox[row] = new Rectangle(r.Right - 8 - 80, top, 80, h);
				}
			}
			finally { TrueTypeText.TitleFace = false; }

			// The hints, right-aligned at the foot (at the left on the short pages), measured in the menu's face.
			(Ui.PadButton, string)[] hints = Hints();
			float[] hintX = new float[hints.Length];
			TrueTypeText.TitleFace = false;   // the menu uses the same face as the rest of the game
			try
			{
				float hx = panel.Right - 30;
				for (int i = hints.Length - 1; i >= 0; i--) { hx -= Ui.HintWidth(graphics, hints[i].Item2, hintSize, 22, hints[i].Item1); hintX[i] = hx; hx -= 30; }
				if (_page == Page.Main || _page == Page.Quit) { float shift = hintX[0] - (panel.X + 30); for (int i = 0; i < hintX.Length; i++) hintX[i] -= shift; }
				if ((_page == Page.Settings || _page == Page.Buttons || _page == Page.Keymap) && layout.Note && !string.IsNullOrEmpty(_note) && hints.Length > 0)
				{
					// The description's box ends with its words (and short of the button hints, which sit under the page's right half).
					string said = char.ToUpperInvariant(_note[0]) + _note.Substring(1);
					int noteFit = noteSize;
					float most = Math.Min(note.Width, hintX[0] - 16 - note.X);
					while (noteFit > 6 && Ui.Width(graphics, said, noteFit) > most - 28) noteFit--;
					note.Width = (int)Math.Ceiling(Math.Min(most, Ui.Width(graphics, said, noteFit) + 28));
				}
			}
			finally { TrueTypeText.TitleFace = false; }

			// The prompts' places, a generous box round each, for a tap (Update reads these next frame).
			_hintBoxes = new Rectangle[hints.Length];
			_hintButtons = new Ui.PadButton[hints.Length];
			for (int i = 0; i < hints.Length; i++)
			{
				_hintButtons[i] = hints[i].Item1;
				_hintBoxes[i] = new Rectangle((int)hintX[i] - 14, (int)hintY - 10, (int)Math.Ceiling(Ui.HintWidth(graphics, hints[i].Item2, hintSize, 22, hints[i].Item1)) + 28, 22 + 20);
			}

			_batch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, SamplerState.LinearWrap);
			UiTheme.Panel(_batch, panel, view);
			UiTheme.Divider(_batch, panel.Center.X, dividerY, panel.Width - 60, view);
			_stepBoxes = new Rectangle[count];   // where this page's steppers are, for a click on an arrow
			for (int row = 0; row < count; row++)
			{
				Rectangle r = layout.RowAt(row);
				bool off = RowDisabled(row); bool lit = row == _selected && !off;
				UiTheme.Row(_batch, r, lit, view, diamonds: lit && (_page == Page.Main || _page == Page.Quit));
				Kind kind = RowKind(row, out UiTheme.Icon? icon, out bool on, out _);
				if (lit) UiTheme.Hand(_batch, r, r.X + 40, view);
				if (kind == Kind.Stepper) { if (!off) { _stepBoxes[row] = valueBox[row]; StepEnds(row, out bool canLeft, out bool canRight); UiTheme.Stepper(_batch, valueBox[row], lit, view, canLeft, canRight); } }
				else if (kind == Kind.Switch) UiTheme.Switch(_batch, valueBox[row], on, lit, view);
				else if (kind == Kind.Page) Ui.IconAt(_batch, Ui.Icon.Right, r.Right - 20, r.Y + r.Height / 2f, r.Height * 0.5f, lit ? UiTheme.LitInk : UiTheme.Ink, view);
				else if (kind == Kind.Text && boundWidth[row] > 0)
				{
					RowText(row, out _, out string bound);
					Ui.BoundShape(_batch, bound, r.Right - 14 - boundWidth[row], r.Y + r.Height / 2f, BoundDisc(r), boundWidth[row], view);
				}
			}
			if (layout.Note && !string.IsNullOrEmpty(_note)) UiTheme.NoteBox(_batch, note, view);
			for (int i = 0; i < hints.Length; i++) Ui.HintShape(_batch, hints[i].Item1, hintX[i], hintY, 22, view);
			_batch.End();

			graphics.SetImageOrigin(0f, 0f);
			graphics.SetImageRotation(0f);
			graphics.SetImageScale(1f, 1f);
			graphics.DrawStringStart();
			TrueTypeText.TitleFace = false;   // the menu uses the same face as the rest of the game
			try
			{
				string title = _page == Page.Main ? "OpenFF3 Enhanced" : _page == Page.Settings ? "Settings" : _page == Page.Buttons ? "Controller configuration" : _page == Page.Keymap ? "Keyboard configuration" : _page == Page.Qol ? "Quality of Life" : _page == Page.Map ? "Minimap" : _page == Page.Text ? "Text and Menus" : _page == Page.Popups ? "Damage popups" : _page == Page.BattleMenus ? "Battle menus" : _leave == "forget" ? "Are you sure?" : _leave == "reset" ? "Reset?" : "Exit game?";
				// The main page's title is in the names font (fonts\names), when there is one; it is smaller by its scale, so drawn a size up.
					OpenFF.Content.MenuText nameStyle = _page == Page.Main ? NameFace.Style : null;
					int shownTitleSize = nameStyle != null ? titleSize + 4 : titleSize;
					TrueTypeText.Style = nameStyle;
					try { L(graphics, title, titleX, titleY + (nameStyle != null ? 9 : 0), 30, shownTitleSize, UiTheme.Ink); }   // the names font sits high in its line: a little lower
					finally { TrueTypeText.Style = null; }
				string sub = _page == Page.Main ? ""
					: _page == Page.Settings ? "Kept in settings.json."
					: _page == Page.Buttons ? "Pick one, then press its pad button."
					: _page == Page.Keymap ? "Up to three keys each: Left / Right picks, Delete clears."
					: _page == Page.Qol ? "Boosters, like the Pixel Remaster's."
					: _page == Page.Map ? "A corner map for dungeons."
					: _page == Page.Text ? ""
					: _page == Page.Popups || _page == Page.BattleMenus ? ""
					: _leave == "forget" ? "Deletes all map data on this save. This cannot be reversed."
					: "Anything not saved is lost.";
				// Beside the title when it fits there (smaller if it must), else under it.
				float titleWidth;
					TrueTypeText.Style = nameStyle;
					try { titleWidth = Ui.Width(graphics, title, shownTitleSize); }
					finally { TrueTypeText.Style = null; }
					float subX = titleX + titleWidth + 18, room = panel.Right - 30 - subX;
				int fit = subSize;
				while (fit > 7 && Ui.Width(graphics, sub, fit) > room) fit--;
				if (sub.Length == 0) { }
				else if (Ui.Width(graphics, sub, fit) <= room) L(graphics, sub, subX, titleY + 3, 30, fit, UiTheme.Sub);
				else L(graphics, sub, titleX, titleY + 26, 16, 7, UiTheme.Sub);
				// The version, top right of the main page.
				if (_page == Page.Main)
				{
					string version = "v" + Updates.Current.ToString(3);
					L(graphics, version, panel.Right - 30 - Ui.Width(graphics, version, subSize + 1), titleY + 13, 30, subSize + 1, UiTheme.Sub);
				}
				for (int row = 0; row < count; row++)
				{
					Rectangle r = layout.RowAt(row);
					bool off = RowDisabled(row); bool lit = row == _selected && !off;
					Kind kind = RowKind(row, out UiTheme.Icon? icon, out bool on, out string hint);
					RowText(row, out string label, out string value);
					float labelX = r.X + 46;
					L(graphics, label, labelX, r.Y + 2f, r.Height, rowSize, off ? UiTheme.Hint : lit ? Color.White : UiTheme.Ink);
					switch (kind)
					{
						case Kind.Stepper:
							C(graphics, value ?? "", Lower(UiTheme.StepperValue(valueBox[row]), Nudge(row, layout)), FitSize(graphics, value ?? "", UiTheme.StepperValue(valueBox[row]).Width - 10, rowSize), off ? UiTheme.Hint : lit ? UiTheme.LitInk : UiTheme.Ink);
							break;
						case Kind.Switch:
							C(graphics, on ? "On" : "Off", UiTheme.SwitchWord(valueBox[row]), rowSize - 1, on ? UiTheme.Ink : UiTheme.Hint);
							break;
						case Kind.Text:
							if (boundWidth[row] > 0) Ui.BoundText(graphics, value, r.Right - 14 - boundWidth[row], r.Y + r.Height / 2f, BoundDisc(r), boundWidth[row], rowSize);
							else if (value != null) { float w = Ui.Width(graphics, value, rowSize); L(graphics, value, r.Right - 14 - w, r.Y + 2f, r.Height, rowSize, lit ? UiTheme.LitInk : UiTheme.Hint); }
							break;
					}
					if (hint != null && valueBox[row].Width > 0)
					{
						float w = Ui.Width(graphics, hint, rowSize - 1);
						L(graphics, hint, valueBox[row].X - 12 - w, r.Y + 2f, r.Height, rowSize - 1, UiTheme.Hint);
					}
				}
				if (layout.Note && !string.IsNullOrEmpty(_note))
				{
					// The description: its first letter capital, on one line, the size shrunk until it fits the box.
					string text = char.ToUpperInvariant(_note[0]) + _note.Substring(1);
					int size = noteSize;
					float noteRoom = note.Width - 28;
					while (size > 6 && Ui.Width(graphics, text, size) > noteRoom) size--;
					L(graphics, text, note.X + 14, note.Y, note.Height, size, UiTheme.Ink);
				}
				for (int i = 0; i < hints.Length; i++) Ui.HintText(graphics, hints[i].Item1, hints[i].Item2, hintX[i], hintY, 22, hintSize);
			}
			finally { TrueTypeText.TitleFace = false; }
			graphics.DrawStringEnd();
		}

		private static Rectangle Lower(Rectangle r, int nudge) { r.Y += nudge > 0 ? 1 : 0; return r; }   // the value's lettering a pixel under the box's middle

		/// <summary>How far a row's value box sits below the bare middle of the row: each row's section runs from the line above it to its own line, which
		/// is the row's top, so the box goes a little lower - except a first row set well under the title's divider, whose section is taller and is centred already.</summary>
		private static int Nudge(int row, Layout layout) => row == 0 && layout.Top - (layout.Panel.Y + 62) >= 3 ? 0 : 2;

		/// <summary>The words broken into lines no wider than a room, at a size.</summary>
		private static List<string> WrapNote(GlobalScope.Graphics graphics, string text, float room, int size)
		{
			List<string> lines = new List<string>();
			string line = "";
			foreach (string word in text.Split(' '))
			{
				string tryLine = line.Length == 0 ? word : line + " " + word;
				if (line.Length > 0 && Ui.Width(graphics, tryLine, size) > room) { lines.Add(line); line = word; }
				else line = tryLine;
			}
			if (line.Length > 0) lines.Add(line);
			return lines;
		}

		/// <summary>The largest size (down to a floor) at which the text is no wider than the room: a face wider than the one the menu was laid out for must not run out of its box.</summary>
		private static int FitSize(GlobalScope.Graphics graphics, string text, float room, int size)
		{
			int fit = size;
			while (fit > 7 && Ui.Width(graphics, text, fit) > room) fit--;
			return fit;
		}

		private (Ui.PadButton, string)[] Hints()
		{
			if (_page == Page.Settings || _page == Page.Qol || _page == Page.Map || _page == Page.Text || _page == Page.Popups || _page == Page.BattleMenus) return new[] { (Ui.PadButton.A, "Confirm"), (Ui.PadButton.B, "Back") };
			if (_page == Page.Buttons) return new[] { (Ui.PadButton.A, _binding == null ? "Bind" : "Press a button"), (Ui.PadButton.B, "Back") };
			if (_page == Page.Keymap) return new[] { (Ui.PadButton.A, _keyBinding == null ? "Bind" : "Press a key"), (Ui.PadButton.B, "Back") };
			return new[] { (Ui.PadButton.A, "Select"), (Ui.PadButton.B, "Back") };
		}

		/// <summary>The Frame rate row's value: what the setting does on this display (FramePacer's plan for it).</summary>
		private static string FpsValue(string fps)
		{
			PresentPlan p = FramePacer.PlanFor(fps);
			string hz = p.RefreshHz > 0 ? Math.Round(p.RefreshHz).ToString("0") + " Hz" : null;
			if (fps == "30") return "30 - as the game draws";
			if (fps == "60")
			{
				// Any rate but sixty said so: the nearest even rate above it on a display sixty does not
				// divide or a swap interval cannot hold, the clock's even rate when VSync gave way.
				if (hz != null && Math.Abs(p.Rate - 60) > 60 * PresentPlan.Tolerance) return "60 - smoothed, " + p.Rate.ToString("0.#") + " at " + hz;
				return "60 - smoothed";
			}
			// VSync off, "max" is the clock's rate, not the display's.
			if (p.Swap == 0) return "Display's rate - " + p.Rate.ToString("0") + " a second";
			return hz == null ? "Display's rate - smoothed" : "Display's rate - " + hz;
		}

		/// <summary>The note under the settings when the Frame rate or VSync changes: what the plan does, and why when it is not what the setting asks.</summary>
		private static string FpsNote(string fps)
		{
			PresentPlan p = FramePacer.PlanFor(fps);
			string hz = p.RefreshHz > 0 ? Math.Round(p.RefreshHz).ToString("0") + " Hz" : null;
			string rate = p.Rate.ToString("0.#");
			const string Runs = "; game logic unchanged";
			if (fps == "30")
			{
				if (p.Swap == 0) return "the game's frames as they are, thirty a second by the clock (VSync off)";
				if (p.Held || hz == null) return "the game's frames as they are, thirty a second";
				// Paced by the clock on a known refresh: one slower than thirty, one thirty does not divide,
				// or a whole multiple no swap interval here holds.
				double per = p.RefreshHz / 30;
				if (per < 1 - PresentPlan.Tolerance) return "the game's frames as they are - " + hz + " is slower than thirty, so some are never shown";
				int wants = PresentPlan.RefreshesFor(p.RefreshHz, 30);
				if (Math.Abs(per / wants - 1) > PresentPlan.Tolerance)
					return "the game's frames as they are - " + hz + " is no multiple of thirty, so each is held " + Math.Floor(per).ToString("0") + " or " + Math.Ceiling(per).ToString("0") + " refreshes";
				return "the game's frames, thirty a second by the clock - " + NotHeld(wants, "thirty");
			}
			if (fps == "60")
			{
				if (p.Swap == 0) return "sixty a second by the clock (VSync off), a frame drawn between each two of the game's - motion smoothed";
				if (hz == null || Math.Abs(p.Rate - 60) <= 60 * PresentPlan.Tolerance && p.Held) return "a frame drawn between each two of the game's - motion and the camera smoothed" + Runs;
				if (!p.Held) return "VSync is not holding the loop: " + rate + " a second by the clock, each drawn between two of the game's";
				int wants = PresentPlan.RefreshesFor(p.RefreshHz, 60);
				string every = p.Swap == 1 ? "every refresh" : p.Swap == 2 ? "every second refresh" : p.Swap == 3 ? "every third refresh" : "every " + p.Swap + "th refresh";
				string why = p.Swap < wants ? " - " + NotHeld(wants, "sixty") : ", so each is held evenly";
				if (Math.Abs(p.RefreshHz / wants - 60) > 60 * PresentPlan.Tolerance) return hz + " is no multiple of sixty: a frame " + every + ", " + rate + " a second" + why;
				return "at " + hz + " a frame " + every + ", " + rate + " a second" + why;
			}
			if (p.Swap == 0) return "a frame drawn " + p.Rate.ToString("0") + " times a second by the clock (VSync off), smoothed" + Runs;
			if (hz == null) return "a frame drawn at the display's rate, " + rate + " a second at most, smoothed" + Runs;
			if (!p.Held) return "VSync is not holding the loop: " + rate + " a second by the clock, smoothed" + Runs;
			return "a frame drawn every refresh at " + hz + ", smoothed" + Runs;
		}

		// Why a frame is held fewer refreshes than its rate wants (wants): no swap interval that long can
		// be set here, or the one set did not hold, and the plan gave way.
		private static string NotHeld(int wants, string rate)
		{
			int most = FramePacer.MostSwap;
			if (wants <= 1) return "VSync is not holding the loop";
			if (most <= 1) return "a swap interval cannot be set here";
			if (wants > most) return "a swap interval holds " + most + " refreshes at most, and " + rate + " wants " + wants;
			return "a swap interval of " + wants + " is not holding";
		}

		private void RowText(int row, out string label, out string value)
		{
			DisplaySettings s = DisplaySettings.Current;
			value = null;
			switch (_page)
			{
				case Page.Main:
				{
					string[] rows = MainRows();
					string id = rows[Math.Clamp(row, 0, rows.Length - 1)];
					if (id == "abilities") { label = "Abilities"; value = "job ladders, free slots"; return; }
					if (id == "quests") { label = "Quest log"; value = "side quests, optional bosses"; return; }
					if (id == "skip") { label = "Skip scene"; value = "runs through to its end"; return; }
					if (id == "movedata") { label = "Move game data"; value = "to an SD card"; return; }
					label = id == "resume" ? "Resume" : id == "settings" ? "Settings" : id == "qol" ? "Quality of Life" : id == "map" ? "Minimap" : id == "text" ? "Text and Menus" : id == "report" ? "Report a Bug / Request a Feature" : id == "reset" ? "Reset" : "Exit game";
					if (id == "qol") value = QolSummary();
					else if (id == "map") value = MapSummary();
					else if (id == "text") value = TextSummary();
					else if (id == "reset") value = "back to the title";
					else if (id == "report") value = "opens GitHub";
					return;
				}
				case Page.Qol:
				{
					DisplaySettings.QolSettings q = Qol.S;
					switch (row)
					{
						case 0: label = "Speed"; value = Qol.Times(Qol.Speed); return;
						case 1: label = "Encounter rate"; value = Qol.Times(Qol.EncounterRate); return;
						case 2: label = "Battle EXP"; value = Qol.Times(q.Exp); return;
						case 3: label = "Job EXP"; value = Qol.Times(q.JobExp); return;
						case 4: label = "Save anywhere"; value = q.SaveAnywhere ? "On" : "Off"; return;
						case 5: label = "Job change adjustment"; value = q.JobAdjustment ? "On" : "Off"; return;
						case 6: label = "Turn-based battles"; value = q.TurnBased ? "On" : "Off"; return;
						case 7: label = "Critical hit flash"; value = q.CriticalFlash ? "On" : "Off"; return;
						case 8: label = "Indicator"; value = !q.Indicator ? "Off" : q.IndicatorSimple ? "Speed and encounters" : "All"; return;
						case 9: label = "Transition sounds"; value = q.TransitionSounds ? "On" : "Off"; return;
						case 10: label = "Performance overlay"; value = q.PerfDisplay == 0 ? "Off" : q.PerfDisplay == 1 ? "Basic" : "Full"; return;
						default: label = "Back"; return;
					}
				}
				case Page.Popups:
				{
					DisplaySettings.QolSettings q = Qol.S;
					switch (row)
					{
						case 0: label = "Style"; value = PopupStyleNames[PopupStyle(q)]; return;
						case 1: label = "Colour"; value = PopupColours[Math.Clamp(q.DamagePopupColour, 0, 2)]; return;
						case 2: label = "Size"; value = PopupSizes[Math.Clamp(q.DamagePopupSize, 0, 2)]; return;
						case 3: label = "Shadow"; value = ShadowName(q.DamagePopupShadow > 0, q.DamagePopupShadow); return;
						case 4: label = "Weakness"; value = WeaknessNames[Math.Clamp(q.WeaknessMode, 0, 3)]; return;
						default: label = "Back"; return;
					}
				}
				case Page.Text:
				{
					switch (row)
					{
						case 0: label = "Dialogue box size"; value = Percent(DialogueSizing.Box); return;
						case 1: label = "Dialogue text size"; value = Percent(DialogueSizing.Text); return;
						case 2: label = "Speaker name size"; value = Percent(DialogueSizing.Name); return;
						case 3: label = "Dialogue shadow"; value = ShadowName(Qol.S.DialogueShadow, Qol.S.DialogueShadowStrength); return;
						case 4: label = "Menu text shadow"; value = ShadowName(Qol.S.MenuShadow, Qol.S.MenuShadowStrength); return;
						case 5: label = "Battle descriptions"; value = DescriptionNames[Math.Clamp(Qol.S.BattleDescriptions, 0, 2)]; return;
						case 6: label = "Damage popups"; value = PopupStyleNames[PopupStyle(Qol.S)]; return;
						case 7: label = "Battle menus"; value = Percent(BattleSizing.Box); return;
						case 8: label = "Touch buttons"; value = Qol.S.TouchButtons ? "On" : "Off"; return;
						default: label = "Back"; return;
					}
				}
				case Page.BattleMenus:
				{
					switch (row)
					{
						case 0: label = "Menu size"; value = Percent(BattleSizing.Box); return;
						case 1: label = "Party menu size"; value = Percent(BattleSizing.PartyBox); return;
						case 2: label = "Text size"; value = Percent(BattleSizing.Text); return;
						case 3: label = "Compact mode"; value = Qol.S.BattleCompact ? "On" : "Off"; return;
						case 4: label = "Reduce clutter in battle"; value = Qol.S.BattleDeclutter ? "On" : "Off"; return;
						case 5: label = "Turn order bar"; value = Qol.S.TurnOrderBar ? "On" : "Off"; return;
						case 6: label = "Health bars"; value = HealthBars.Names[HealthBars.Mode]; return;
						case 7: label = "Colour scheme"; value = HealthBars.SchemeNames[HealthBars.Scheme]; return;
						case 8: label = "Camera"; value = Qol.S.BattleCameraBehind ? "Behind (Vanilla)" : "Classic"; return;
						default: label = "Back"; return;
					}
				}
				case Page.Map:
				{
					DisplaySettings.QolSettings q = Qol.S;
					switch (row)
					{
						case 0: label = "Minimap"; value = q.Minimap ? "On" : "Off"; return;
						case 1: label = "Type"; value = q.MinimapFog ? "Fog of war" : "Complete"; return;
						case 2: label = "Size"; value = MapSizes[Math.Clamp(q.MinimapSize, 0, 2)]; return;
						case 3: label = "Zoom"; value = MapZooms[Math.Clamp(q.MinimapZoom, 0, MapZooms.Length - 1)]; return;
						case 4: label = "Area uncovered"; value = MapAreas[Math.Clamp(q.MinimapSee, 0, MapAreas.Length - 1)]; return;
						case 5: label = "Style"; value = q.MinimapOpaque ? "Opaque" : "Transparent"; return;
						case 6: label = "Chests"; value = q.MinimapChests ? "On" : "Off"; return;
						case 7: label = "Forget explored maps"; return;
						default: label = "Back"; return;
					}
				}
				case Page.Settings:
#if ANDROID
					if (row == 13) { label = "Second screen"; value = s.DualScreen == "single" ? "Single screen" : s.DualScreen == "dual" ? "Dual screen" : "Auto"; return; }
					if (row == 14) row = 13;   // Back
					// Android has no windows: the picture always fills the screen, whatever its shape (WideScreen).
					if (row == 0) { label = "Window"; value = "Whole screen"; return; }
					if (row == 1)
					{
						label = "Window size";
						try { DisplayMode own = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode; value = Math.Max(own.Width, own.Height) + " x " + Math.Min(own.Width, own.Height); } catch (Exception) { value = "Screen size"; }
						return;
					}
#endif
					switch (row)
					{
						case 0: label = "Window"; value = s.Mode == "windowed" ? "Windowed" : s.Mode == "borderless" ? "Borderless full screen" : "Full screen"; return;
						case 1:
							label = "Window size";
							// Borderless draws at the desktop's size (ApplyDisplay), so that is what the greyed-out row shows, not the saved window size.
							if (s.Mode == "borderless") { try { DisplayMode desk = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode; value = desk.Width + " x " + desk.Height; return; } catch (Exception) { } }
							value = s.Width + " x " + s.Height; return;
						case 2: label = "Anti-aliasing"; value = s.Msaa == 0 ? "Off" : s.Msaa + "x"; return;
						case 3: label = "VSync"; value = s.VSync ? "On" : "Off"; return;
						case 4: label = "Frame rate"; value = FpsValue(s.Fps); return;
						case 5: label = "Run"; value = s.Run == "stick" ? "By the stick's push" : "Hold the run button"; return;
						case 6: label = "Updates"; value = Updates.Mode == "auto" ? "Automatic" : Updates.Mode == "off" ? "Off" : "Ask"; return;
						case 7: label = "Check for updates"; return;
						case 8: label = "Check game files"; return;
						case 9: label = HdTextures.Installed ? "Reinstall HD textures" : "Download HD textures"; return;
						case 10: label = "Button icons"; value = Ui.PadStyleName(s.PadStyle); return;
						case 11: label = "Controller configuration..."; return;
						case 12: label = "Keyboard configuration..."; return;
						default: label = "Back"; return;
					}
				case Page.Keymap:
					if (row < KeyRows.Length) { label = KeyRows[row].Label; value = _keyBinding == KeyRows[row].Key ? "press a key..." : KeyValue(KeyRows[row].Key, row == _selected); return; }
					label = row == KeyRows.Length ? "Reset to the defaults" : "Back";
					return;
				case Page.Buttons:
					if (row < DsButtons.Length) { label = DsButtons[row].Label; value = _binding == DsButtons[row].Key ? "press a button..." : Bound(DsButtons[row].Key); return; }
					label = row == DsButtons.Length ? "Reset to the defaults" : "Back";
					return;
				default:
					label = row == 0 ? (_leave == "forget" ? "Yes, delete the maps" : _leave == "exit" ? "Yes, exit" : "Yes, to the title") : (_leave == "forget" ? "No, keep them" : "No, keep playing");
					return;
			}
		}

		private void Outline(Rectangle r, Color colour, int thickness)
		{
			_batch.Draw(_pixel, new Rectangle(r.X, r.Y, r.Width, thickness), colour);
			_batch.Draw(_pixel, new Rectangle(r.X, r.Bottom - thickness, r.Width, thickness), colour);
			_batch.Draw(_pixel, new Rectangle(r.X, r.Y, thickness, r.Height), colour);
			_batch.Draw(_pixel, new Rectangle(r.Right - thickness, r.Y, thickness, r.Height), colour);
		}

		private void EnsureResources()
		{
			if (_batch == null) _batch = new SpriteBatch(GraphicsDevice);
			if (_pixel == null || _pixel.IsDisposed)
			{
				_pixel = new Texture2D(GraphicsDevice, 1, 1);
				_pixel.SetData(new[] { Color.White });
			}
		}
	}
}
