// The OpenFF3 menu's button for a touch screen: a gear, in the top left corner, drawn over the game in the style of the field's Map and
// Menu buttons (Data/ui/gear-button.png: the same blue box, 408 x 232). A tap on it opens the OpenFF3 menu (PauseMenu), which on a pad is
// Start and on a keyboard Esc. It shows on an Android single screen while the Touch buttons setting is on - the title and the field, not
// a battle (its Back button sits in that corner) nor a message, shop, menu or save screen of the game's own, nor a screen of the client's.
// A press that starts on it is not passed to the game (DesktopInput.UpdateMouse asks Hit), so it cannot also tap whatever is under it.
using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace OpenFF.Client
{
	using Game = Microsoft.Xna.Framework.Game;
	using GameTime = Microsoft.Xna.Framework.GameTime;
	using Color = Microsoft.Xna.Framework.Color;

	internal sealed class TouchGear : DrawableGameComponent
	{
		private static TouchGear _instance;
		private SpriteBatch _batch;
		private Texture2D _tex;
		private bool _loaded, _failed;
		private Rectangle _hit;                 // where it was drawn last frame, in the back buffer's pixels
		private bool _shown, _wasDown, _armed;

		private TouchGear(Game game) : base(game) { DrawOrder = int.MaxValue - 8; }   // over the game, under the minimap, the overlays and the OpenFF3 menu

		public static void Attach(Game game)
		{
			_instance = new TouchGear(game);
			game.Components.Add(_instance);
		}

		/// <summary>Whether a point (window pixels) is on the gear as it is drawn now.</summary>
		public static bool Hit(int x, int y) => _instance != null && _instance._shown && _instance._hit.Contains(x, y);

		public override void Update(GameTime gameTime)
		{
			if (!_shown) { _armed = false; _wasDown = false; return; }
			MouseState pointer = Pointer.GetState();
			bool down = pointer.LeftButton == ButtonState.Pressed;
			// A finger's lift place is told only to the first to ask in a frame (the game's own input asks too), so it is not trusted:
			// the press must start on the gear and the finger stay on it while it is down; lifting then is the tap.
			if (down)
			{
				bool inside = _hit.Contains(pointer.X, pointer.Y);
				if (!_wasDown) { _armed = inside; if (inside) Log.Write(LogChannel.Input, "touch gear: pressed at " + pointer.X + "," + pointer.Y); }
				else if (!inside) _armed = false;
			}
			else if (_wasDown && _armed)
			{
				_armed = false;
				Log.Write(LogChannel.Input, "touch gear: the OpenFF3 menu");
				PauseMenu.Open();
			}
			if (!down) _armed = false;
			_wasDown = down;
		}

		public override void Draw(GameTime gameTime)
		{
			_shown = false;
			if (_failed) return;
			try
			{
				if (!Wanted()) return;
				if (!_loaded) Load();
				if (_tex == null) return;
				if (_batch == null) _batch = new SpriteBatch(GraphicsDevice);
				var framed = WideScreen.EnterFrame(GraphicsDevice);
				try
				{
					Viewport view = GraphicsDevice.Viewport;
					// The same size as the field's Menu button (480 x 320 units: 40 high, 4 in from the corner).
					int h = (int)Math.Round(view.Height * 40f / 320f);
					int w = (int)Math.Round(h * (float)_tex.Width / _tex.Height);
					int margin = (int)Math.Round(view.Height * 4f / 320f);
					Rectangle r = new Rectangle(margin, margin, w, h);
					_batch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, SamplerState.LinearClamp, null, null);
					_batch.Draw(_tex, r, Color.White);
					_batch.End();
					_hit = new Rectangle(view.X + r.X, view.Y + r.Y, r.Width, r.Height);
					_shown = true;
				}
				finally { WideScreen.Leave(GraphicsDevice, framed); }
			}
			catch (Exception ex)
			{
				_failed = true;   // one failure and it is off for the session
				Log.Write(LogChannel.General, "touch gear: off - " + ex.GetType().Name + ": " + ex.Message);
			}
		}

		private void Load()
		{
			_loaded = true;
			string path = Path.Combine(AppContext.BaseDirectory, "Data", "ui", "gear-button.png");
			try
			{
				if (!File.Exists(path)) { Log.Write(LogChannel.General, "touch gear: " + path + " is missing"); return; }
				using (FileStream stream = File.OpenRead(path)) _tex = Texture2D.FromStream(GraphicsDevice, stream);
			}
			catch (Exception ex) { Log.Write(LogChannel.General, "touch gear: " + ex.Message); }
		}

		/// <summary>Whether the gear shows now: a single screen with touch buttons, the title or a free field, no screen of the client's over it.</summary>
		private static bool Wanted()
		{
			if (GameProfile.IsFf4 || RenderTest.Active) return false;
			try { if (Pointer.SingleScreen == null || !Pointer.SingleScreen() || !Qol.TouchButtons) return false; } catch (Exception) { return false; }
			if ((TextEntry.Instance != null && TextEntry.Instance.IsActive) || ModListScreen.IsOpen || PauseMenu.IsOpen || AbilitiesMenu.IsOpen || QuestLogScreen.IsOpen
				|| SaveFilePicker.IsOpen || UpdateScreen.IsOpen || GameFilesScreen.IsOpen || TexturesScreen.IsOpen || EngineInput.Captured || FreeCamera.Active
				|| SceneSkip.PromptOpen || OpeningMovie.Hiding) return false;
			try
			{
				if ((GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getCurrentPart() != GlobalScope.GAMEPART.GAMEPART_WORLD) return false;
				GlobalScope.wld.CBaseSystem sys = GlobalScope.wld.CBaseSystem.Current;
				if (sys == null || sys.IsBattle()) return false;
				if (sys.IsTitle()) return true;
				return !sys.IsShop() && !sys.IsTalk() && !sys.IsMapJump() && !sys.IsSave() && !sys.IsSpecial() && !sys.IsMenu() && !sys.IsAreaMap() && !sys.IsInn() && !sys.IsMogNet()
					&& !sys.World2DMng().ItemUseMenuManager().isItemMenu();
			}
			catch (Exception) { return false; }
		}
	}
}
