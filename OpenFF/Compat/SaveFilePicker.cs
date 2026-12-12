// The save file picker: before the game's own three-slot Save or Load screen, a list of the five save files (file 1 is the game's own
// save.bin; files 2 to 5 are file2-save.bin ... file5-save.bin) with how many saves each holds, like choosing a memory card slot. On Load a
// file with no saves is greyed out and cannot be picked. The file picked stays the current one (it is kept in settings.json as saveFile),
// so Continue and the autosave follow it; the game's own screen then lists that file's three slots as it always has.
//
// How it is asked: the title's Load and the in-game Save call Open and wait (the game's own screen is started once the answer is Chosen,
// or dropped when it is Cancelled). Nothing else is read while it is open (EngineInput stands down). Drawn like the quest log.

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace OpenFF.Client
{
	using Color = Microsoft.Xna.Framework.Color;
	using Game = Microsoft.Xna.Framework.Game;
	using GameTime = Microsoft.Xna.Framework.GameTime;

	internal sealed class SaveFilePicker : DrawableGameComponent
	{
		public static SaveFilePicker Instance { get; private set; }
		public static bool IsOpen => Instance != null && Instance._open;

		private enum Answer { None, Chosen, Cancelled }
		private static Answer _answer = Answer.None;

		private bool _open, _load;
		private int _selected;
		private readonly int[] _used = new int[SaveFiles.FileCount];
		private KeyboardState _previousKeys;
		private int _previousPad;
		private long _openedAt;
		private MouseState _previousMouse;
		private SpriteBatch _batch;
		private readonly HashSet<Keys> _injectedBefore = new HashSet<Keys>();

		private SaveFilePicker(Game game) : base(game)
		{
			DrawOrder = int.MaxValue - 4;
			UpdateOrder = int.MaxValue - 4;
		}

		public static void Attach(Game game)
		{
			Instance = new SaveFilePicker(game);
			game.Components.Add(Instance);
		}

		/// <summary>Whether to ask at all: not in FF4 or under a drive; a Load with only one file holding saves has nothing to choose, a Save always asks (that is how a new file is begun).</summary>
		public static bool Wants(bool load)
		{
			if (Instance == null || GameProfile.IsFf4 || Drive.Active || SaveFiles.ProfileActive) return false;
			if (!load) return true;
			int with = 0;
			for (int f = 1; f <= SaveFiles.FileCount; f++) if (SaveFiles.SlotsUsed(f) > 0) with++;
			return with > 1;
		}

		/// <summary>Opens the picker; the caller waits until IsOpen is false, then asks TakeChosen / TakeCancelled.</summary>
		public static void Open(bool load)
		{
			if (Instance == null || Instance._open) return;
			_answer = Answer.None;
			Instance._load = load;
			for (int f = 1; f <= SaveFiles.FileCount; f++) Instance._used[f - 1] = SaveFiles.SlotsUsed(f);
			int current = SaveFiles.ActiveFile - 1;
			Instance._selected = !load || Instance._used[current] > 0 ? current : Math.Max(0, Array.FindIndex(Instance._used, u => u > 0));
			Instance._open = true;
			Instance._previousKeys = Keyboard.GetState();
			Instance._previousMouse = Pointer.GetState();
			Instance._previousPad = DesktopInput.RawPadBits();
			Instance._injectedBefore.Clear();
			foreach (Keys k in DesktopInput.Injected) Instance._injectedBefore.Add(k);
			Instance._openedAt = Environment.TickCount64;
			Log.Write(LogChannel.General, "save files: picker opened for " + (load ? "load" : "save"));
		}

		/// <summary>True once, after a file was picked.</summary>
		public static bool TakeChosen() { if (_answer != Answer.Chosen) return false; _answer = Answer.None; return true; }

		/// <summary>True once, after the picker was backed out of.</summary>
		public static bool TakeCancelled() { if (_answer != Answer.Cancelled) return false; _answer = Answer.None; return true; }

		private bool Enabled(int index) => !_load || _used[index] > 0;

		private void Pick(int index)
		{
			if (!Enabled(index)) return;
			bool changed = SaveFiles.Select(index + 1);
			if (changed)
			{
				// The card side reads the files again so the slot list and (on the title) Continue show this file's saves.
				try
				{
					GlobalScope.card.Manager.GetInstance().SetDataNum(3, 1);
					if (_load && GlobalScope.sys.FF3PartSys != null && (GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getCurrentPart() == GlobalScope.GAMEPART.GAMEPART_TITLE)
						GlobalScope.SuspendSaveDataGlobal.getSingleton().setup();
				}
				catch (Exception ex) { Log.Write(LogChannel.General, "save files: refresh: " + ex.Message); }
			}
			_answer = Answer.Chosen;
			_open = false;
		}

		private void Cancel()
		{
			_answer = Answer.Cancelled;
			_open = false;
			Log.Write(LogChannel.General, "save files: picker backed out of");
		}

		private bool Pressed(KeyboardState now, Keys key) => (now.IsKeyDown(key) || DesktopInput.Injected.Contains(key)) && !(_previousKeys.IsKeyDown(key) || _injectedBefore.Contains(key));

		private void Step(int by)
		{
			for (int i = 0; i < SaveFiles.FileCount; i++)
			{
				_selected = (_selected + by + SaveFiles.FileCount) % SaveFiles.FileCount;
				if (Enabled(_selected)) return;
			}
		}

		public override void Update(GameTime gameTime)
		{
			if (!_open || !Game.IsActive) return;
			KeyboardState keys = Keyboard.GetState();
			MouseState mouse = Pointer.GetState();
			int pad = DesktopInput.RawPadBits(), padEdge = pad & ~_previousPad;
			_previousPad = pad;
			if (Environment.TickCount64 - _openedAt < 250) { Remember(keys, mouse); return; }
			bool padUp = (padEdge & 64) != 0, padDown = (padEdge & 128) != 0, padA = (padEdge & 1) != 0, padB = (padEdge & 2) != 0;
			if (Pressed(keys, Keys.Escape) || Pressed(keys, Keys.Back) || Pressed(keys, Keys.X) || padB) Cancel();
			else if (Pressed(keys, Keys.Up) || Pressed(keys, Keys.W) || padUp) Step(-1);
			else if (Pressed(keys, Keys.Down) || Pressed(keys, Keys.S) || padDown) Step(1);
			else if (Pressed(keys, Keys.Enter) || Pressed(keys, Keys.Space) || Pressed(keys, Keys.Z) || padA) Pick(_selected);
			if (_open && mouse.LeftButton == ButtonState.Pressed && _previousMouse.LeftButton == ButtonState.Released) Click(mouse.X, mouse.Y);
			Remember(keys, mouse);
		}

		private void Remember(KeyboardState keys, MouseState mouse)
		{
			_previousKeys = keys;
			_previousMouse = mouse;
			_injectedBefore.Clear();
			foreach (Keys k in DesktopInput.Injected) _injectedBefore.Add(k);
		}

		// ---- the look (800x480 text space) ----

		private static readonly Rectangle PanelRect = new Rectangle(150, 50, 500, 380);

		/// <summary>The boxed Back button in the footer's left corner, set each draw on a touch screen (empty otherwise).</summary>
		private Rectangle _backBox;
		private static Rectangle RowRect(int row) => new Rectangle(PanelRect.X + 24, 134 + row * 40, PanelRect.Width - 48, 34);

		private void Click(int px, int py)
		{
			Viewport view = GraphicsDevice.Viewport;
			(int frameX, int frameWidth) = WideScreen.Frame(view.Width, view.Height);
			int tx = (int)((px - frameX) / (float)frameWidth * Ui.W);
			int ty = (int)(py / (float)view.Height * Ui.H);
			if (_backBox.Contains(tx, ty)) { Cancel(); return; }
			for (int row = 0; row < SaveFiles.FileCount; row++)
				if (RowRect(row).Contains(tx, ty)) { if (Enabled(row)) { _selected = row; Pick(row); } return; }
		}

		public override void Draw(GameTime gameTime)
		{
			if (!_open) return;
			var framed = WideScreen.EnterFrame(GraphicsDevice);
			try { DrawInFrame(); }
			finally { WideScreen.Leave(GraphicsDevice, framed); }
		}

		private string Words(int index) => _used[index] == 0 ? "empty" : _used[index] == 1 ? "1 save" : _used[index] + " saves";

		private void DrawInFrame()
		{
			if (RenderTest.Active) return;
			GlobalScope.Graphics graphics = GlobalScope.m_Graphics;
			if (graphics == null) return;
			if (_batch == null) _batch = new SpriteBatch(GraphicsDevice);
			UiTheme.Ensure(GraphicsDevice);
			Viewport view = GraphicsDevice.Viewport;
			Rectangle panel = PanelRect;
			bool pad = Ui.PadConnected;
			Rectangle foot = new Rectangle(panel.X + 20, panel.Bottom - 36, panel.Width - 40, 18);
			(Ui.PadButton, string)[] padHints = { (QuestLogScreen.Shown(Ui.PadButton.A), "Select"), (QuestLogScreen.Shown(Ui.PadButton.B), "Back") };
			float[] padX = new float[padHints.Length];
			bool touchScreen = Pointer.SingleScreen != null && Pointer.SingleScreen();
			_backBox = touchScreen ? new Rectangle(foot.X - 10, foot.Y - 3, 84, 24) : Rectangle.Empty;

			_batch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, SamplerState.LinearWrap);
			UiTheme.Panel(_batch, panel, view);
			UiTheme.Divider(_batch, panel.Center.X, 112, panel.Width - 60, view);
			for (int row = 0; row < SaveFiles.FileCount; row++)
			{
				Rectangle r = RowRect(row);
				bool lit = row == _selected && Enabled(row);
				UiTheme.Row(_batch, r, lit, view);
				if (lit) UiTheme.Hand(_batch, r, r.X + 36, view);
			}
			if (pad)
			{
				float total = 0;
				TrueTypeText.TitleFace = false;
				foreach ((Ui.PadButton b, string w) in padHints) total += Ui.HintWidth(graphics, w, 9, 16, b) + 18;
				float x = foot.Center.X - (total - 18) / 2;
				for (int i = 0; i < padHints.Length; i++) { padX[i] = x; x += Ui.HintWidth(graphics, padHints[i].Item2, 9, 16, padHints[i].Item1) + 18; }
				for (int i = 0; i < padHints.Length; i++) Ui.HintShape(_batch, padHints[i].Item1, padX[i], foot.Y + 9, 16, view);
			}
			if (touchScreen) UiTheme.Box(_batch, _backBox, UiTheme.GoldBright, new Color(14, 30, 78, 245), view);
			_batch.End();

			graphics.SetImageOrigin(0f, 0f);
			graphics.SetImageRotation(0f);
			graphics.SetImageScale(1f, 1f);
			graphics.DrawStringStart();
			TrueTypeText.TitleFace = false;
			try
			{
				UiTheme.Left(graphics, "Save file", panel.X + 30, panel.Y + 8, 30, 16, UiTheme.Ink);
				UiTheme.Left(graphics, _load ? "Choose the file to load from" : "Choose the file to save to", panel.X + 32, panel.Y + 44, 20, 9, UiTheme.Sub);
				for (int row = 0; row < SaveFiles.FileCount; row++)
				{
					Rectangle r = RowRect(row);
					bool on = Enabled(row), lit = row == _selected && on;
					string name = "File " + (row + 1) + (row + 1 == SaveFiles.ActiveFile ? "   (current)" : "");
					UiTheme.Left(graphics, name, r.X + 60, r.Y, r.Height, 11, !on ? UiTheme.Hint : lit ? Color.White : UiTheme.Ink);
					string words = Words(row);
					UiTheme.Left(graphics, words, r.Right - 20 - Ui.Width(graphics, words, 10), r.Y, r.Height, 10, !on ? UiTheme.Hint : UiTheme.Sub);
				}
				if (touchScreen) UiTheme.Centred(graphics, "Back", _backBox, 10, UiTheme.GoldBright);
				if (pad)
				{
					for (int i = 0; i < padHints.Length; i++) Ui.HintText(graphics, padHints[i].Item1, padHints[i].Item2, padX[i], foot.Y + 9, 16, 9);
				}
				else
				{
					(string Key, string What)[] keys = { ("Up/Down", "select"), ("Enter", "select file"), ("Esc", "back") };
					float total = 0;
					foreach ((string k, string w) in keys) total += Ui.Width(graphics, k, 9) + 6 + Ui.Width(graphics, w, 9) + 18;
					float x = foot.Center.X - (total - 18) / 2;
					foreach ((string k, string w) in keys)
					{
						UiTheme.Left(graphics, k, x, foot.Y, 18, 9, UiTheme.Sub);
						x += Ui.Width(graphics, k, 9) + 6;
						UiTheme.Left(graphics, w, x, foot.Y, 18, 9, UiTheme.Ink);
						x += Ui.Width(graphics, w, 9) + 18;
					}
				}
			}
			finally { TrueTypeText.TitleFace = false; }
			graphics.DrawStringEnd();
		}
	}
}
