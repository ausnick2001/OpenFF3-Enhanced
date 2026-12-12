// A spike for dual screen (claude/android-dual-screen-research.md): lists the displays Android reports, and puts a test
// window on the second one that counts frames and touches. It runs only when the file /sdcard/OpenFF3/app/dualscreen-spike
// exists, so normal players never see it. Everything goes to the log (lines starting "dual:").
using System;
using System.Collections.Generic;
using System.IO;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Hardware.Display;
using Android.OS;
using Android.Util;
using Android.Views;
using AndroidLog = Android.Util.Log;
using Microsoft.Xna.Framework.Graphics;
using Stopwatch = System.Diagnostics.Stopwatch;
using AColor = Android.Graphics.Color;
using IOPath = System.IO.Path;

namespace OpenFF.Client
{
	internal static class DualScreenSpike
	{
		private static Presentation _shown;
		private static Activity _activity;

		// ---- what the game tells the second window: where the party is on the map. The window draws the map itself. ----
		public static volatile bool Active;
		private static readonly object _lock = new object();
		private static SpikeView _view;
		private static long _lastPublish = -100000;

		/// <summary>The second screen is up, so the minimap is drawn there and not on the top screen.</summary>
		public static bool TakesMinimap => Active && Mode != 1;

		/// <summary>1 = no map on the second screen (a test switch: the number in the dualscreen-spike file); anything else = the map is there.</summary>
		public static int Mode = 6;
		private static void ReadMode(string appFolder)
		{
			try { int.TryParse(File.ReadAllText(IOPath.Combine(appFolder, "dualscreen-spike")).Trim(), out Mode); if (Mode < 1 || Mode > 7) Mode = 6; } catch (Exception) { Mode = 6; }
			Say("test mode " + Mode);
		}

		/// <summary>Called when the second screen's map failed: it stops, and says why once.</summary>
		public static void Failed(Exception e) { Active = false; Say("the bottom map stopped: " + e); }

		/// <summary>The floor of the map as the game keeps it (one pixel row after another, RGBA), and which stage it is for.</summary>
		internal sealed class FloorRef
		{
			public Microsoft.Xna.Framework.Color[] Pix;
			public int W, H, Ox, Oz, Version, StageId;
		}

		/// <summary>What changes every frame: the party's place (in cells) and the ways things point.</summary>
		internal sealed class MapFrame
		{
			public float PartyX, PartyZ, Fx, Fz, FaceX, FaceZ, Zoom;
			public bool Solid;
			public float[] Exits, Chests;   // x, z pairs in cells
			public int StageId, TexPerCell;
		}

		/// <summary>One party member as the status screen shows them.</summary>
		internal sealed class PartyCard
		{
			public string Name = "", Job = "";
			public int Level, JobLevel, Hp, MaxHp;
			public int[] Mp = new int[8], MaxMp = new int[8];
			public string[] Status = Array.Empty<string>();
			public bool Dead;
			public int BarColor, NumberColor;   // ARGB: the battle party panel's health bar scheme
		}

		private static volatile PartyCard[] _party;
		private static long _partyAt = -100000;

		/// <summary>The party, a few times a second while no map is up. changed: something on a card is different, so the window draws again.</summary>
		public static void ShowParty(PartyCard[] cards, bool changed)
		{
			_party = cards;
			_partyAt = SystemClock.ElapsedRealtime();
			if (changed) _view?.PostInvalidateOnAnimation();
		}

		// ---- the overworld map (WorldMapFeed): the game's picture of the world, with the party and the ships on it ----
		/// <summary>The picture's name, and the marks on it as triples: kind (0 the party, 1 to 3 a vehicle), then across and down the area, 0 to 1.</summary>
		internal sealed class WorldFrame
		{
			public string Picture = "";
			public float[] Marks = Array.Empty<float>();
		}

		// The game's map screen draws its picture across the whole 480-wide screen and puts the area's 0..1 on the middle 384 of it (wld.WorldMap: 6 / 5 of the 320 high screen about the centre), top to bottom.
		private const float WorldMapLeft = 0.1f, WorldMapSpan = 0.8f;

		private static volatile WorldFrame _worldFrame;
		private static long _worldAt = -100000;
		private static Bitmap _worldPic, _pinBmp;
		private static readonly Bitmap[] _shipBmp = new Bitmap[3];
		private static readonly Bitmap[] _placeBmp = new Bitmap[12];   // by the marker type: towns, caves, castles ...
		private static string _worldPicName = "";

		/// <summary>The map's pictures (PNGs as the game keeps them): the world picture, the party's pin sheet, the three vehicle sheets. Decoded off the game thread, once per picture.</summary>
		public static void SetWorldArt(string name, byte[] picture, byte[] mark, byte[] ship1, byte[] ship2, byte[] ship3, byte[][] places)
		{
			System.Threading.ThreadPool.QueueUserWorkItem(_ =>
			{
				try
				{
					Bitmap pic = DecodePng(picture);
					Bitmap pin = FirstCell(DecodePng(mark), 2);
					Bitmap[] ships = { FirstCell(DecodePng(ship1), 4), FirstCell(DecodePng(ship2), 4), FirstCell(DecodePng(ship3), 4) };
					Bitmap[] spots = new Bitmap[_placeBmp.Length];
					for (int i = 0; i < spots.Length && places != null && i < places.Length; i++) spots[i] = DecodePng(places[i]);
					lock (_lock)
					{
						for (int i = 0; i < spots.Length; i++) _placeBmp[i] = spots[i];
						_worldPic = pic; _worldPicName = pic != null ? name : "";
						_pinBmp = pin;
						for (int i = 0; i < 3; i++) _shipBmp[i] = ships[i];
					}
					_view?.PostInvalidateOnAnimation();
				}
				catch (Exception e) { Say("the world map's pictures: " + e.Message); }
			});
		}

		private static Bitmap DecodePng(byte[] bytes) => bytes == null || bytes.Length < 16 ? null : BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);

		/// <summary>The top-left cell of a sheet cut into parts across (the party's pin, a vehicle seen from the side).</summary>
		private static Bitmap FirstCell(Bitmap sheet, int parts)
		{
			if (sheet == null) return null;
			int cell = Math.Max(1, sheet.Width / parts);
			return Bitmap.CreateBitmap(sheet, 0, 0, cell, Math.Min(cell, sheet.Height));
		}

		/// <summary>Every frame the map is asked for: where the party and the ships are.</summary>
		public static void ShowWorld(WorldFrame frame, bool changed)
		{
			_worldFrame = frame;
			_worldAt = SystemClock.ElapsedRealtime();
			if (changed) _view?.PostInvalidateOnAnimation();
		}

		/// <summary>Redraw the window now (the game thread changed what it shows without a new frame).</summary>
		public static void Redraw() => _view?.PostInvalidateOnAnimation();

		/// <summary>The map is not asked for (or not possible): back to the party, redrawn at once when it was up.</summary>
		public static void HideWorld()
		{
			if (_worldFrame == null) return;
			_worldFrame = null;
			_view?.PostInvalidateOnAnimation();
		}

		/// <summary>The battle's menus on the second screen (test switch, on for now).</summary>
		public static bool BattleMenu = true;

		/// <summary>Taps on the battle menus (SecondScreenTouch: they become pad presses). Off: the battle screens only show, and the pad runs them; the button row outside battle always takes taps.</summary>
		public static bool BattleTouch = false;
		private static volatile byte[] _battle, _battleHelp;
		private static int _battleW, _battleH, _helpW, _helpH;
		private static long _battleAt = -100000;

		/// <summary>The battle's menus as RGBA bytes (BattleMirror): the lower band (the command list or a spell list, the party) and the help bar, a few times a second while a battle is up.</summary>
		public static void ShowBattle(byte[] band, int bw, int bh, byte[] help, int hw, int hh)
		{
			_battleW = bw; _battleH = bh; _helpW = hw; _helpH = hh;
			_battleHelp = help;
			_battle = band;
			_battleAt = SystemClock.ElapsedRealtime();
			_view?.PostInvalidateOnAnimation();
		}

		/// <summary>The battle's command menu as the second screen draws it itself (BattleFeed).</summary>
		internal sealed class BattleScreen
		{
			public string[] Rows = Array.Empty<string>();
			public bool[] Dim = Array.Empty<bool>();
			public int Selected = -1, Acting = -1;
			public PartyCard[] TargetCards;   // Kind 5, allies: each row's hero, for the health bar
			public string[] TargetNames, TargetHp;   // Kind 5: who can be picked (HP text for allies)
			public bool[] TargetPicked, TargetDim;
			public bool TargetEnemies, TargetAll, CanAll, CanSwitch;
			public PartyCard[] Party = Array.Empty<PartyCard>();
			public string AutoKey, Help;
			public int Kind;   // 0 the command list, 1 the spell book
			public string[] Grid = Array.Empty<string>();   // the spell book: level 1's three slots, then level 2's...
			public bool[] GridDim = Array.Empty<bool>();
			public int GridSel = -1;
			public string[] ItemNames = Array.Empty<string>();   // the items: one page, row by row (two to a row); a name of "" is an empty cell
			public int[] ItemCounts = Array.Empty<int>();
			public int ItemSel = -1, ItemFirst, ItemTotal;   // the cell with the hand on this page, the first item's number, how many items there are
			public int[] ItemIcons = Array.Empty<int>();   // the small-icon sheet's cell beside each item (-1: none)
			public int[] HandIcons = { -1, -1 };
			public string Noun = "items";   // what the list holds, for its note
			public bool[] ItemDim = Array.Empty<bool>();
			public string[] Hands = { "", "" };   // the equipment and hands screens: what is in the right hand and the left
			public int[] HandCounts = new int[2];
			public bool[] HandDim = new bool[2];
			public int HandSel = -1, HandChosen, AtkArrow, DefArrow;
			public string Atk = "", Def = "", NextAtk = "", NextDef = "";
			public bool NoBoxes;   // the party alone: no command boxes, no help box (before a hero has stepped forward)
			public int[] GridIcons = Array.Empty<int>();   // the spell book: the orb (white, black, both) beside each spell
			public bool MoreAbove, MoreBelow;   // the command list: more commands above or below the rows shown (the arrows)
			public bool Choosing;   // the equipment screen: a hand is chosen and the list is the one in use
			public string Key = "";
		}

		private static volatile byte[] _iconSheet;
		private static long _blackAt = -100000, _liveAt = -100000;

		/// <summary>The window black while a battle starts (the game's own transition is not drawn here); off again once its menus are there.</summary>
		public static void ShowBlackout(bool on)
		{
			if (on)
			{
				bool was = SystemClock.ElapsedRealtime() - _blackAt < 1200;
				_blackAt = SystemClock.ElapsedRealtime();
				if (!was) _view?.PostInvalidateOnAnimation();
			}
			else _blackAt = -100000;
		}

		/// <summary>The game's small-icon picture (the sheet of 8 by 6 cells the item lists take their icons from).</summary>
		public static void SetIconSheet(byte[] png) { _iconSheet = png; }
		public static bool HasIconSheet => _iconSheet != null;

		private static volatile BattleScreen _screen;
		private static long _screenAt = -100000;

		/// <summary>The command menu now (null: no menu this layout draws, the window shows the picture of the game's own).</summary>
		private static volatile PartyCard[] _lastParty;   // the party as the last menu showed it, for the moments between menus
		public static void ShowBattleScreen(BattleScreen screen, bool changed)
		{
			_screen = screen;
			if (screen != null && screen.Party != null && screen.Party.Length > 0) _lastParty = screen.Party;
			if (screen != null) _screenAt = SystemClock.ElapsedRealtime();
			if (changed) _view?.PostInvalidateOnAnimation();
		}

		private static volatile MapFrame _mapFrame;
		private static volatile FloorRef _floorWanted;
		private static Bitmap _floor, _arrowBmp, _doorBmp, _chestBmp;
		private static int _floorOx, _floorOz, _floorStage = -1;
		private static System.Threading.AutoResetEvent _work;
		private static Java.Nio.ByteBuffer _direct;
		private static IntPtr _directAddress;
		private static int _directLength;

		private static Bitmap FromRgba(byte[] bytes, int w, int h)
		{
			Bitmap bitmap = Bitmap.CreateBitmap(w, h, Bitmap.Config.Argb8888);
			Java.Nio.ByteBuffer buffer = Java.Nio.ByteBuffer.AllocateDirect(bytes.Length);
			System.Runtime.InteropServices.Marshal.Copy(bytes, 0, Android.Runtime.JNIEnv.GetDirectBufferAddress(buffer.Handle), bytes.Length);
			buffer.Rewind();
			bitmap.CopyPixelsFromBuffer(buffer);
			return bitmap;
		}

		/// <summary>The three small pictures on the map (once): the party's arrow, the way out, a chest.</summary>
		public static void SetIcons(byte[] arrow, int aw, int ah, byte[] door, int dw, int dh, byte[] chest, int cw, int ch)
		{
			try { _arrowBmp = FromRgba(arrow, aw, ah); _doorBmp = FromRgba(door, dw, dh); _chestBmp = FromRgba(chest, cw, ch); }
			catch (Exception e) { Failed(e); }
		}

		/// <summary>Every frame the map is up: where the party is. The floor picture goes on to a second thread when it is a new one.</summary>
		public static void ShowMap(MapFrame frame, FloorRef floor, bool changed)
		{
			_mapFrame = frame;
			if (floor != null && floor != _floorWanted)
			{
				_floorWanted = floor;
				if (_work == null)
				{
					_work = new System.Threading.AutoResetEvent(false);
					new System.Threading.Thread(FloorLoop) { IsBackground = true, Name = "second screen" }.Start();
				}
				_work.Set();
			}
			_lastPublish = SystemClock.ElapsedRealtime();
			if (changed) _view?.PostInvalidateOnAnimation();
		}

		// The floor is a picture of up to a few million pixels: turning it into the window's is not the game thread's work.
		private static void FloorLoop()
		{
			FloorRef done = null;
			byte[] temp = null;
			while (true)
			{
				_work.WaitOne();
				try
				{
					FloorRef r = _floorWanted;
					if (r == null || r == done || r.Pix == null || r.W < 1 || r.H < 1 || r.Pix.Length < r.W * r.H) continue;
					int count = r.W * r.H, length = count * 4;
					if (temp == null || temp.Length != length) temp = new byte[length];
					System.Runtime.InteropServices.MemoryMarshal.AsBytes(r.Pix.AsSpan(0, count)).CopyTo(temp);
					if (_direct == null || _directLength != length)
					{
						_direct = Java.Nio.ByteBuffer.AllocateDirect(length);
						_directAddress = Android.Runtime.JNIEnv.GetDirectBufferAddress(_direct.Handle);
						_directLength = length;
					}
					System.Runtime.InteropServices.Marshal.Copy(temp, 0, _directAddress, length);
					_direct.Rewind();
					Bitmap bitmap = _floor != null && _floor.Width == r.W && _floor.Height == r.H ? _floor : Bitmap.CreateBitmap(r.W, r.H, Bitmap.Config.Argb8888);
					bitmap.CopyPixelsFromBuffer(_direct);
					lock (_lock) { _floor = bitmap; _floorOx = r.Ox; _floorOz = r.Oz; _floorStage = r.StageId; }
					done = r;
					_view?.PostInvalidateOnAnimation();
				}
				catch (Exception e) { Say("the map's floor: " + e.Message); }
			}
		}

		public static void AttachEnd(Microsoft.Xna.Framework.Game game, string appFolder)
		{
			try
			{
				if (File.Exists(IOPath.Combine(appFolder, "dualscreen-off"))) return;   // a stop switch until the Auto / Single / Dual setting is in
				if (File.Exists(IOPath.Combine(appFolder, "dualscreen-spike"))) ReadMode(appFolder);
			}
			catch (Exception e) { AndroidLog.Error("OpenFF3", "dual spike: " + e); }
		}

		public static void Schedule(Activity activity, string appFolder)
		{
			try
			{
				if (File.Exists(IOPath.Combine(appFolder, "dualscreen-off"))) return;
				_activity = activity;
				// Opened soon after the start, behind the logos: the window's first showing stops the game for several seconds.
				new Handler(Looper.MainLooper).PostDelayed(() => Apply(), 1500);
			}
			catch (Exception e) { AndroidLog.Error("OpenFF3", "dual spike: " + e); }
		}

		private static void Say(string text)
		{
			AndroidLog.Info("OpenFF3", "dual: " + text);
			try { Log.Write(LogChannel.General, "dual: " + text); } catch (Exception) { }
		}

		private static string Describe(Display d)
		{
			DisplayMetrics m = new DisplayMetrics();
			d.GetRealMetrics(m);
			return "id " + d.DisplayId + " \"" + d.Name + "\" " + m.WidthPixels + "x" + m.HeightPixels + " dpi " + m.DensityDpi + " " + d.RefreshRate.ToString("0") + " Hz flags " + d.Flags + " state " + d.State;
		}

		/// <summary>Settings > Second screen: opens the second window, or closes it, to match.</summary>
		public static void Apply()
		{
			Activity activity = _activity;
			if (activity == null) return;
			new Handler(Looper.MainLooper).Post(() =>
			{
				try
				{
					string setting = DisplaySettings.Current.DualScreen ?? "auto";
					if (setting == "single")
					{
						if (_shown != null) { _shown.Dismiss(); _shown = null; _view = null; Active = false; Say("second screen off"); }
						// Single screen: the game still takes the whole screen. This is only done below with a second window made, so with none
						// the navigation bar stayed and the game was drawn above it (1920x1025 on the Thor).
						View single = activity.Window.DecorView;
						Action full = () =>
						{
							try { single.SystemUiVisibility = (StatusBarVisibility)(SystemUiFlags.LayoutStable | SystemUiFlags.LayoutHideNavigation | SystemUiFlags.LayoutFullscreen | SystemUiFlags.HideNavigation | SystemUiFlags.Fullscreen | SystemUiFlags.ImmersiveSticky); }
							catch (Exception e) { Say("full screen: " + e.Message); }
						};
						full();
						single.PostDelayed(() => { full(); Say("single screen, top window: " + single.Width + "x" + single.Height); }, 1000);
						return;
					}
					if (_shown == null)
					{
						View decor = activity.Window.DecorView;
						Say("top window before: " + decor.Width + "x" + decor.Height);
						Run(activity, setting == "dual");
						// Showing another window can bring the top screen's navigation bar back: the game's full screen is put again, and its size said.
						decor.PostDelayed(() =>
						{
							try
							{
								decor.SystemUiVisibility = (StatusBarVisibility)(SystemUiFlags.LayoutStable | SystemUiFlags.LayoutHideNavigation | SystemUiFlags.LayoutFullscreen | SystemUiFlags.HideNavigation | SystemUiFlags.Fullscreen | SystemUiFlags.ImmersiveSticky);
								Say("top window after: " + decor.Width + "x" + decor.Height);
							}
							catch (Exception e) { Say("full screen again: " + e.Message); }
						}, 1000);
					}
				}
				catch (Exception e) { Say("failed: " + e); }
			});
		}

		/// <summary>Auto leaves out the displays that are plainly a TV or a cast (by name); the setting Dual takes them too.</summary>
		private static bool LooksBuiltIn(Display d)
		{
			string name = (d.Name ?? "").ToLowerInvariant();
			foreach (string word in new[] { "hdmi", "overlay", "virtual", "cast", "wfd", "wifi", "miracast", "usb", "displayport", "external" })
				if (name.Contains(word)) return false;
			return true;
		}

		private static void Run(Activity activity, bool anyDisplay)
		{
			DisplayManager dm = (DisplayManager)activity.GetSystemService(Context.DisplayService);
			int mine = activity.WindowManager.DefaultDisplay.DisplayId;
			Say("this activity is on display " + mine);
			foreach (Display d in dm.GetDisplays()) Say("display: " + Describe(d) + (d.DisplayId == mine ? " (this one)" : ""));
			Display[] pres = dm.GetDisplays(DisplayManager.DisplayCategoryPresentation);
			Say(pres.Length + " presentation display(s)");
			Display second = null;
			foreach (Display d in pres) if (d.DisplayId != mine && (anyDisplay || LooksBuiltIn(d))) { second = d; break; }
			if (second == null && anyDisplay) foreach (Display d in dm.GetDisplays()) if (d.DisplayId != mine) { second = d; break; }
			if (second == null) { Say("no second display"); return; }
			DisplayMetrics sm = new DisplayMetrics();
			second.GetRealMetrics(sm);
			Say("showing the test window on " + Describe(second));
			_shown = new SpikePresentation(activity, second);
			_shown.Show();
		}

		private sealed class SpikePresentation : Presentation
		{
			private readonly string _info;
			public SpikePresentation(Context context, Display display) : base(context, display) { _info = Describe(display); }
			protected override void OnCreate(Bundle savedInstanceState)
			{
				base.OnCreate(savedInstanceState);
				// Drawn by the graphics chip (a screen-sized picture drawn by the processor 30 times a second made the Thor's fan spin up), and never the window the keys and the system bars answer to: the game's own keeps that.
				Window.SetFlags(WindowManagerFlags.HardwareAccelerated | WindowManagerFlags.NotFocusable, WindowManagerFlags.HardwareAccelerated | WindowManagerFlags.NotFocusable);
				_view = new SpikeView(Context, _info);
				SetContentView(_view);
				Active = true;
				Say("the test window is up");
			}
		}

		private sealed class SpikeView : View
		{
			private readonly string _info;
			private readonly Paint _paint = new Paint { AntiAlias = true };
			private int _frames, _fps, _touches;
			private long _second = SystemClock.ElapsedRealtime();
			private string _last = "none yet";

			private Bitmap _title;

			public SpikeView(Context context, string info) : base(context)
			{
				_info = info; Focusable = true;
				try
				{
					string path = IOPath.Combine(AppContext.BaseDirectory, "Data", "ui", "bottom-title.png");
					if (File.Exists(path)) _title = BitmapFactory.DecodeFile(path);
				}
				catch (Exception e) { Say("title picture: " + e.Message); }
			}

			private Bitmap _bandBmp, _helpBmp;
			private Java.Nio.ByteBuffer _bandBuf, _helpBuf;

			private void Panel(Canvas canvas, byte[] pixels, int w, int h, ref Bitmap bmp, ref Java.Nio.ByteBuffer buf, RectF into)
			{
				if (pixels == null || w <= 0 || h <= 0) return;
				if (bmp == null || bmp.Width != w || bmp.Height != h)
				{
					bmp = Bitmap.CreateBitmap(w, h, Bitmap.Config.Argb8888);
					bmp.HasAlpha = false;
					buf = Java.Nio.ByteBuffer.AllocateDirect(w * h * 4);
				}
				System.Runtime.InteropServices.Marshal.Copy(pixels, 0, Android.Runtime.JNIEnv.GetDirectBufferAddress(buf.Handle), Math.Min(pixels.Length, w * h * 4));
				buf.Rewind();
				bmp.CopyPixelsFromBuffer(buf);
				canvas.DrawBitmap(bmp, new Rect(0, 0, w, h), into, _bitmapPaint);
			}

			/// <summary>The battle's help bar across the top of the window, and the lower band (the lists, the party) across the bottom, each the window's width.</summary>
			/// <summary>A battle with no menu of ours to show (running away, the turns playing out): black and the party alone. The game's own lower menu is never drawn here.</summary>
			private void DrawBattleIdle(Canvas canvas)
			{
				BattleScreen idle = new BattleScreen { Kind = 0, NoBoxes = true, Party = _lastParty ?? Array.Empty<PartyCard>() };
				try { idle.AutoKey = AutoBattleHint.TextLabel(); } catch (Exception) { }   // the same layout as between turns, so nothing resizes
				DrawCommands(canvas, idle, null, 0, 0);
			}

			private void DrawBattle(Canvas canvas, byte[] band, int bw, int bh, byte[] help, int hw, int hh)
			{
				canvas.DrawColor(new AColor(0, 0, 0));
				float margin = Width * 0.01f;
				float hs = (Width - margin * 2f) / Math.Max(1, hw), bs = (Width - margin * 2f) / Math.Max(1, bw);
				Panel(canvas, help, hw, hh, ref _helpBmp, ref _helpBuf, new RectF(margin, margin, margin + hw * hs, margin + hh * hs));
				Panel(canvas, band, bw, bh, ref _bandBmp, ref _bandBuf, new RectF(margin, Height - margin - bh * bs, margin + bw * bs, Height - margin));
			}

			private readonly Paint _fill = new Paint();
			private readonly Paint _bitmapPaint = new Paint { FilterBitmap = true };

			private void DrawIcon(Canvas canvas, Bitmap icon, float x, float y, float scale, float degrees)
			{
				canvas.Save();
				canvas.Translate(x, y);
				if (degrees != 0f) canvas.Rotate(degrees);
				canvas.Scale(scale, scale);
				canvas.DrawBitmap(icon, -icon.Width / 2f, -icon.Height / 2f, _bitmapPaint);
				canvas.Restore();
			}

			// The overworld map: the game's own picture fitted above the button row, with the party's pin and the vehicles where the game's map screen puts them.
			private void DrawWorld(Canvas canvas, WorldFrame f)
			{
				int w = Width, h = Height - (int)ButtonReserve();
				canvas.DrawColor(new AColor(8, 12, 24));
				Bitmap pic = _worldPicName == f.Picture ? _worldPic : null;
				if (pic == null)
				{
					Write(canvas, "Loading the map...", w / 2f, h / 2f, 40 * (Height / 1080f), new AColor(170, 182, 216), false, Paint.Align.Center);
					return;
				}
				float k = Math.Min(w / (float)pic.Width, h / (float)pic.Height);
				float pw = pic.Width * k, ph = pic.Height * k, left = (w - pw) / 2f, top = (h - ph) / 2f;
				canvas.DrawBitmap(pic, (Rect)null, new RectF(left, top, left + pw, top + ph), _bitmapPaint);
				float icon = ph * 0.095f;
				_fill.SetStyle(Paint.Style.Fill);
				float[] m = f.Marks;
				for (int i = 0; m != null && i + 2 < m.Length; i += 3)
				{
					int kind = (int)m[i];
					float u = m[i + 1], v = m[i + 2];
					if (u < 0f || u > 1f || v < 0f || v > 1f) continue;
					float x = left + pw * (WorldMapLeft + WorldMapSpan * u), y = top + ph * v;
					if (kind >= 20)
					{
						Bitmap spot = kind - 20 < _placeBmp.Length ? _placeBmp[kind - 20] : null;
						if (spot != null)
						{
							float s = icon * 0.62f, k2 = s / Math.Max(spot.Width, spot.Height), sw = spot.Width * k2, sh = spot.Height * k2;
							canvas.DrawBitmap(spot, (Rect)null, new RectF(x - sw / 2f, y - sh / 2f, x + sw / 2f, y + sh / 2f), _bitmapPaint);
						}
					}
					else if (kind == 0)
					{
						if (_pinBmp != null) canvas.DrawBitmap(_pinBmp, (Rect)null, new RectF(x - icon / 2f, y - icon * 0.95f, x + icon / 2f, y + icon * 0.05f), _bitmapPaint);
						else
						{
							_fill.Color = AColor.White; canvas.DrawCircle(x, y, icon * 0.32f, _fill);
							_fill.Color = new AColor(232, 190, 60); canvas.DrawCircle(x, y, icon * 0.24f, _fill);
						}
					}
					else
					{
						Bitmap ship = kind >= 1 && kind <= 3 ? _shipBmp[kind - 1] : null;
						float s = icon * 1.3f;
						if (ship != null) canvas.DrawBitmap(ship, (Rect)null, new RectF(x - s / 2f, y - s / 2f, x + s / 2f, y + s / 2f), _bitmapPaint);
						else
						{
							_fill.Color = AColor.White; canvas.DrawCircle(x, y, icon * 0.32f, _fill);
							_fill.Color = new AColor(70, 130, 220); canvas.DrawCircle(x, y, icon * 0.24f, _fill);
						}
					}
				}
			}

			// The map, drawn as the game's own was: the floor turned about the party, the ways out, the chests, the arrow, the border.
			private void DrawMap(Canvas canvas, MapFrame f)
			{
				int w = Width, h = Height - (int)ButtonReserve(), size = Math.Min(w, h);   // the map above the button row
				float cx = w / 2f, cy = h / 2f;
				canvas.DrawColor(new AColor(8, 12, 24));
				canvas.Save();
				canvas.ClipRect(0, 0, w, h);
				if (!f.Solid) { _fill.Color = AColor.Argb(80, 0, 0, 0); canvas.DrawRect(0, 0, w, h, _fill); }
				float scale = Height * 0.00315f * f.Zoom;   // pixels a cell (the window's height, not the map's, so the zoom stays as it was)
				float fx = f.Fx, fz = f.Fz;
				if (_floor != null && _floorStage == f.StageId)
				{
					canvas.Save();
					canvas.Translate(cx, cy);
					canvas.Rotate((float)(Math.Atan2(-fx, -fz) * 180.0 / Math.PI));
					float k = scale / f.TexPerCell;
					canvas.Scale(k, k);
					canvas.Translate(-(f.PartyX - _floorOx) * f.TexPerCell, -(f.PartyZ - _floorOz) * f.TexPerCell);
					_bitmapPaint.Alpha = f.Solid ? 255 : 217;
					canvas.DrawBitmap(_floor, 0, 0, _bitmapPaint);
					_bitmapPaint.Alpha = 255;
					canvas.Restore();
				}
				if (_doorBmp != null && f.Exits != null)
				{
					float across = Math.Clamp(size * 0.09f, 18f, 56f), half = across / 2f;
					for (int i = 0; i + 1 < f.Exits.Length; i += 2)
					{
						float ox = f.Exits[i] - f.PartyX, oz = f.Exits[i + 1] - f.PartyZ;
						float x = cx + (ox * (-fz) + oz * fx) * scale, y = cy - (ox * fx + oz * fz) * scale;
						if (x < half || x > w - half || y < half || y > h - half) continue;
						DrawIcon(canvas, _doorBmp, x, y, across / _doorBmp.Width, 0f);
					}
				}
				if (_chestBmp != null && f.Chests != null)
				{
					float shrink = Math.Max(14f, size * 0.075f) / _chestBmp.Width;
					for (int i = 0; i + 1 < f.Chests.Length; i += 2)
					{
						float ox = f.Chests[i] - f.PartyX, oz = f.Chests[i + 1] - f.PartyZ;
						float x = cx + (ox * (-fz) + oz * fx) * scale, y = cy - (ox * fx + oz * fz) * scale;
						if (x < 3 || x > w - 3 || y < 3 || y > h - 3) continue;
						DrawIcon(canvas, _chestBmp, (float)Math.Round(x), (float)Math.Round(y), shrink, 0f);
					}
				}
				if (_arrowBmp != null)
				{
					float hu = f.FaceX * (-fz) + f.FaceZ * fx, hv = f.FaceX * fx + f.FaceZ * fz;
					float turn = hu * hu + hv * hv < 1e-8f ? 0f : (float)(Math.Atan2(hu, hv) * 180.0 / Math.PI);
					DrawIcon(canvas, _arrowBmp, cx, cy, Math.Clamp(size * 0.1f, 14f, 40f) / _arrowBmp.Width, turn);
				}
				_fill.Color = AColor.Argb(220, 235, 235, 245);
				int line = Math.Max(6, (int)Math.Round(size * 0.012f));
				canvas.DrawRect(0, 0, w, line, _fill);
				canvas.DrawRect(0, h - line, w, h, _fill);
				canvas.DrawRect(0, 0, line, h, _fill);
				canvas.DrawRect(w - line, 0, w, h, _fill);
				canvas.Restore();
			}

			// ---- the button row along the bottom (party and minimap views): Menu, Save, Load, Speed, Encounters, OpenFF3 Menu ----
			// What a tap can reach on the battle screens: rectangles noted as they are drawn.
			private sealed class Hit { public RectF R; public string Act; public int I; }
			private readonly List<Hit> _hits = new List<Hit>();
			private Hit _hitDown;
			private void AddHit(float x0, float y0, float x1, float y1, string act, int i) { _hits.Add(new Hit { R = new RectF(x0, y0, x1, y1), Act = act, I = i }); }

			private readonly RectF[] _buttons = { new RectF(), new RectF(), new RectF(), new RectF(), new RectF(), new RectF() };
			private volatile bool _buttonsOn;
			private int _pressed = -1;

			/// <summary>The height the row takes from the bottom of the window: its buttons, the gap above them and the one below.</summary>
			private float ButtonReserve() => (112f + 24f + 12f) * (Height / 1080f);

			private void LayoutButtons()
			{
				float s = Height / 1080f, gap = 24 * s, between = 12 * s, bh = 124 * s;   // as tall as the row's room: the same gap above as between the cards
				float bw = (Width - gap * 2 - between * 5) / 6f, y1 = Height - gap, y0 = y1 - bh;
				for (int i = 0; i < _buttons.Length; i++) { float x0 = gap + i * (bw + between); _buttons[i].Set(x0, y0, x0 + bw, y1); }
			}

			private void DrawButtons(Canvas canvas)
			{
				LayoutButtons();
				float s = Height / 1080f;
				for (int i = 0; i < _buttons.Length; i++)
				{
					string id = SecondScreenButtons.Ids[i];
					bool on = SecondScreenButtons.Enabled(id), down = _pressed == i && on;
					RectF r = _buttons[i];
					DrawWindow(canvas, r.Left, r.Top, r.Right, r.Bottom, s, down);
					if (!on) { _fill.Color = AColor.Argb(140, 8, 12, 24); canvas.DrawRoundRect(r.Left, r.Top, r.Right, r.Bottom, 14 * s, 14 * s, _fill); }   // greyed out: it cannot be done here
					AColor colour = !on ? new AColor(120, 128, 160) : AColor.White;
					string label = SecondScreenButtons.Label(id);
					float size = 36 * s, room = r.Width() - 20 * s, cy = (r.Top + r.Bottom) / 2f, cx = (r.Left + r.Right) / 2f;
					_text.TextSize = size; _text.SetTypeface(Typeface.DefaultBold);
					int split = label.LastIndexOf(' ');
					if (_text.MeasureText(label) <= room || split < 0)
					{
						while (size > 20 * s && _text.MeasureText(label) > room) { size -= s; _text.TextSize = size; }
						Write(canvas, label, cx, cy + size * 0.36f, size, colour, true, Paint.Align.Center);
					}
					else
					{
						// Too long for one line: the last word below the rest ("Encounters" over "1×", "OpenFF3" over "Menu").
						string a = label.Substring(0, split), b = label.Substring(split + 1);
						size = 32 * s; _text.TextSize = size;
						while (size > 18 * s && Math.Max(_text.MeasureText(a), _text.MeasureText(b)) > room) { size -= s; _text.TextSize = size; }
						Write(canvas, a, cx, cy - size * 0.19f, size, colour, true, Paint.Align.Center);
						Write(canvas, b, cx, cy + size * 0.9f, size, colour, true, Paint.Align.Center);
					}
				}
			}

			private readonly Paint _text = new Paint { AntiAlias = true };
			private Shader _grain;

			// The party menu's grain, made as the desktop's is (the same seed and smoothing), tiled at twice its size.
			private Shader Grain()
			{
				if (_grain != null) return _grain;
				const int n = 128;
				Random rng = new Random(33);
				float[] g = new float[n * n];
				for (int i = 0; i < g.Length; i++) g[i] = (float)(rng.NextDouble() * 2 - 1);
				int[] px = new int[n * n];
				for (int y = 0; y < n; y++)
					for (int x = 0; x < n; x++)
					{
						float v = g[y * n + x] * 0.5f + (g[y * n + (x + 1) % n] + g[y * n + (x + n - 1) % n] + g[((y + 1) % n) * n + x] + g[((y + n - 1) % n) * n + x]) * 0.125f;
						int c = (int)Math.Clamp(128 + v * 70f, 0, 255);
						px[y * n + x] = unchecked((int)0xFF000000) | (c << 16) | (c << 8) | c;
					}
				BitmapShader shader = new BitmapShader(Bitmap.CreateBitmap(px, n, n, Bitmap.Config.Argb8888), Shader.TileMode.Repeat, Shader.TileMode.Repeat);
				Matrix matrix = new Matrix();
				matrix.SetScale(2f, 2f);
				shader.SetLocalMatrix(matrix);
				return _grain = shader;
			}

			private static Typeface _nameFace;
			private static bool _nameLooked;

			/// <summary>The face in fonts\names (the first font there), the one the heroes' names are drawn in on the single screen; null when there is none.</summary>
			private static Typeface NameFace()
			{
				if (_nameLooked) return _nameFace;
				_nameLooked = true;
				try
				{
					string file = null;
					foreach (string f in OpenFF.Client.FontFolders.Faces(OpenFF.Client.FontFolders.Names)) { file = f; break; }
					if (file != null) _nameFace = Typeface.CreateFromFile(file);
					Say("names font: " + (file ?? "none (the default face)"));
				}
				catch (Exception e) { Say("names font: " + e.Message); }
				return _nameFace;
			}

			/// <summary>A hero's name, in the names font when there is one.</summary>
			private float WriteName(Canvas canvas, string text, float x, float y, float size, AColor colour, Paint.Align align)
			{
				Typeface face = NameFace();
				_text.TextSize = size; _text.Color = colour; _text.TextAlign = align;
				_text.SetTypeface(face ?? Typeface.DefaultBold);
				_text.SetShadowLayer(1f, Math.Max(1.5f, size * 0.04f), Math.Max(1.5f, size * 0.04f), AColor.Argb(210, 0, 0, 0));
				canvas.DrawText(text, x, y, _text);
				return _text.MeasureText(text);
			}

			private float Write(Canvas canvas, string text, float x, float y, float size, AColor colour, bool bold, Paint.Align align)
			{
				_text.TextSize = size; _text.Color = colour; _text.TextAlign = align;
				_text.SetTypeface(bold ? Typeface.DefaultBold : Typeface.Default);
				_text.SetShadowLayer(1f, Math.Max(1.5f, size * 0.04f), Math.Max(1.5f, size * 0.04f), AColor.Argb(210, 0, 0, 0));   // the game's text has a dark edge
				canvas.DrawText(text, x, y, _text);
				return _text.MeasureText(text);
			}

			// The party in the pause menu's blue and white: a card for each, name, job and levels, the HP bar, the spell charges, the ailments.
			private void DrawParty(Canvas canvas, PartyCard[] cards)
			{
				int w = Width, h = Height;
				float s = h / 1080f;
				canvas.DrawColor(new AColor(8, 12, 24));
				float gap = 24 * s, rowH = (h - gap * 5 - ButtonReserve()) / 4f;   // the cards a little shorter, the button row under them
				for (int i = 0; i < cards.Length && i < 4; i++)
				{
					float y0 = gap + i * (rowH + gap);
					DrawCard(canvas, cards[i], gap, y0, w - gap, y0 + rowH, rowH / 240f, false);
				}
			}

			/// <summary>One hero's card in the party menu's blue and white, in the rectangle given; active: a gold edge (the hero choosing).</summary>
			/// <summary>A broad gold frame and halo behind the hero whose turn it is, so it can't be missed. Drawn before the card itself.</summary>
			private void DrawTurnFrame(Canvas canvas, float x0, float y0, float x1, float y1, float s)
			{
				float cr = 12 * s;
				float[] grow = { 20 * s, 15 * s };
				int[] alpha = { 55, 110 };
				for (int k = 0; k < grow.Length; k++)
				{
					_fill.Color = AColor.Argb(alpha[k], 255, 214, 90);
					canvas.DrawRoundRect(x0 - grow[k], y0 - grow[k], x1 + grow[k], y1 + grow[k], cr + grow[k], cr + grow[k], _fill);
				}
				_fill.Color = new AColor(255, 214, 80);
				float g = 11 * s;
				canvas.DrawRoundRect(x0 - g, y0 - g, x1 + g, y1 + g, cr + g, cr + g, _fill);
			}

			private void DrawCard(Canvas canvas, PartyCard c, float x0, float y0, float x1, float y1, float s, bool active)
			{
				if (active) DrawTurnFrame(canvas, x0, y0, x1, y1, s);
					// The party menu's window as the game draws it: silver, a darker line inside it, the blue with its fine grain.
					float e = Math.Max(3f, 3f * s), line = Math.Max(1f, e / 3f), cr = 12 * s;
					_fill.Color = active ? new AColor(240, 194, 75) : new AColor(204, 206, 214);
					canvas.DrawRoundRect(x0 - e, y0 - e, x1 + e, y1 + e, cr + e, cr + e, _fill);
					_fill.Color = new AColor(90, 96, 122);
					canvas.DrawRoundRect(x0 - line, y0 - line, x1 + line, y1 + line, cr + line, cr + line, _fill);
					_fill.Color = new AColor(17, 29, 66);
					canvas.DrawRoundRect(x0, y0, x1, y1, cr, cr, _fill);
					_fill.SetShader(Grain()); _fill.Alpha = 46;
					canvas.DrawRoundRect(x0, y0, x1, y1, cr, cr, _fill);
					_fill.SetShader(null); _fill.Alpha = 255;
					float pad = 28 * s, left = x0 + pad, right = x1 - pad;
					AColor white = c.Dead ? new AColor(190, 120, 120) : AColor.White;
					WriteName(canvas, c.Name, left, y0 + 52 * s, 46 * s, white, Paint.Align.Left);
					float lv = Write(canvas, "Lv " + c.Level, right, y0 + 52 * s, 40 * s, white, true, Paint.Align.Right);
					Write(canvas, c.Job + "   Job Lv " + c.JobLevel, left, y0 + 94 * s, 32 * s, new AColor(200, 212, 255), false, Paint.Align.Left);
					// The ailments, right-aligned on the job's line.
					float chipRight = right;
					for (int k = c.Status.Length - 1; k >= 0; k--)
					{
						string name = c.Status[k];
						_text.TextSize = 26 * s; _text.SetTypeface(Typeface.DefaultBold);
						float tw = _text.MeasureText(name), cw = tw + 22 * s;
						_fill.Color = name == "KO" ? new AColor(150, 40, 40) : name == "Poison" ? new AColor(110, 60, 150) : new AColor(150, 110, 30);
						canvas.DrawRoundRect(chipRight - cw, y0 + 66 * s, chipRight, y0 + 100 * s, 8 * s, 8 * s, _fill);
						Write(canvas, name, chipRight - cw / 2f, y0 + 92 * s, 26 * s, AColor.White, true, Paint.Align.Center);
						chipRight -= cw + 8 * s;
					}
					// HP: a bar, and the numbers.
					float barL = left + 70 * s, barR = right - 230 * s, barT = y0 + 120 * s, barB = barT + 24 * s;
					Write(canvas, "HP", left, barB + 2 * s, 32 * s, new AColor(255, 220, 120), true, Paint.Align.Left);
					_fill.Color = AColor.Argb(160, 0, 0, 20);
					canvas.DrawRoundRect(barL, barT, barR, barB, 12 * s, 12 * s, _fill);
					float frac = c.MaxHp > 0 ? Math.Clamp(c.Hp / (float)c.MaxHp, 0f, 1f) : 0f;
					_fill.Color = c.Dead || c.Hp <= 0 ? new AColor(120, 120, 130) : new AColor(c.BarColor);
					if (frac > 0) canvas.DrawRoundRect(barL, barT, barL + (barR - barL) * frac, barB, 12 * s, 12 * s, _fill);
					Write(canvas, c.Hp + " / " + c.MaxHp, right, barB + 4 * s, 38 * s, c.Dead ? white : new AColor(c.NumberColor), true, Paint.Align.Right);
					// Spell charges: a cell for each of the eight levels, the count under its level.
					float cell = (right - left) / 8f;
					for (int m = 0; m < 8; m++)
					{
						bool has = c.MaxMp[m] > 0;
						float cx = left + cell * (m + 0.5f);
						Write(canvas, "L" + (m + 1), cx, y0 + 186 * s, 22 * s, new AColor(160, 175, 225), false, Paint.Align.Center);
						Write(canvas, has ? c.Mp[m] + "/" + c.MaxMp[m] : "-", cx, y0 + 216 * s, 28 * s, has ? (c.Mp[m] == 0 ? new AColor(170, 170, 190) : AColor.White) : new AColor(110, 120, 160), has, Paint.Align.Center);
					}
			}

			/// <summary>A window of the party menu's look (silver edge, a darker line inside, the blue with its grain), as a button; selected: gold edge and a lighter blue.</summary>
			private void DrawWindow(Canvas canvas, float x0, float y0, float x1, float y1, float s, bool selected)
			{
				float e = Math.Max(3f, 3f * s), line = Math.Max(1f, e / 3f), cr = 14 * s;
				_fill.Color = selected ? new AColor(240, 194, 75) : new AColor(204, 206, 214);
				canvas.DrawRoundRect(x0 - e, y0 - e, x1 + e, y1 + e, cr + e, cr + e, _fill);
				_fill.Color = new AColor(90, 96, 122);
				canvas.DrawRoundRect(x0 - line, y0 - line, x1 + line, y1 + line, cr + line, cr + line, _fill);
				_fill.Color = selected ? new AColor(34, 52, 112) : new AColor(17, 29, 66);
				canvas.DrawRoundRect(x0, y0, x1, y1, cr, cr, _fill);
				_fill.SetShader(Grain()); _fill.Alpha = 46;
				canvas.DrawRoundRect(x0, y0, x1, y1, cr, cr, _fill);
				_fill.SetShader(null); _fill.Alpha = 255;
			}

			/// <summary>The hero's command menu: the help bar across the top, big buttons on the left, the party on the right.</summary>
			private void DrawCommands(Canvas canvas, BattleScreen b, byte[] help, int hw, int hh)
			{
				int w = Width, h = Height;
				float s = h / 1080f, margin = 24 * s;
				canvas.DrawColor(AColor.Black);
				float top = margin;
				{
					// The help box is always there (empty until its words come), so nothing moves when they do.
					float hH = 120 * s;
					bool says = b.NoBoxes && !string.IsNullOrEmpty(b.Help);   // the party alone, while the game is saying something
					if (!b.NoBoxes || says) DrawWindow(canvas, margin, margin, w - margin, margin + hH, s, false);
					if ((!b.NoBoxes || says) && !string.IsNullOrEmpty(b.Help))
					{
						float size = 48 * s;
						_text.TextSize = size; _text.SetTypeface(Typeface.Default);
						float avail = w - margin * 2f - 60 * s, tw = _text.MeasureText(b.Help);
						if (tw > avail) size *= avail / tw;
						Write(canvas, b.Help, w / 2f, margin + hH / 2f + size * 0.35f, size, AColor.White, false, Paint.Align.Center);
					}
					top = margin + hH + 22 * s;
				}
				if (false && help != null && hw > 0 && hh > 0)
				{
					float hs = (w - margin * 2f) / hw;
					Panel(canvas, help, hw, hh, ref _helpBmp, ref _helpBuf, new RectF(margin, margin, margin + hw * hs, margin + hh * hs));
					top = margin + hh * hs + 16 * s;
				}
				float bottom = h - margin, gap = 16 * s, colW = 500 * s;
				int n = Math.Max(1, b.Rows.Length);
				float rowH = (bottom - top - gap * (n - 1)) / n;
				for (int i = 0; i < b.Rows.Length; i++)
				{
					float y0 = top + i * (rowH + gap), y1 = y0 + rowH;
					bool on = i == b.Selected;
					DrawWindow(canvas, margin, y0, margin + colW, y1, s, on);
					if (!b.NoBoxes && !string.IsNullOrEmpty(b.Rows[i])) AddHit(margin, y0, margin + colW, y1, "row", i);
					AColor ink = b.Dim[i] ? new AColor(150, 150, 170) : AColor.White;
					Write(canvas, b.Rows[i], margin + 96 * s, y0 + rowH / 2f + 18 * s, 52 * s, ink, true, Paint.Align.Left);
					if (on)
					{
						_fill.Color = new AColor(240, 194, 75);
						float hx = margin + 28 * s, hy = y0 + rowH / 2f;
						Android.Graphics.Path arrow = new Android.Graphics.Path();
						arrow.MoveTo(hx, hy - 20 * s); arrow.LineTo(hx + 40 * s, hy); arrow.LineTo(hx, hy + 20 * s); arrow.Close();
						canvas.DrawPath(arrow, _fill);
					}
				}
				// Scroll triangles: up in the first row's top right corner when there are commands above, down in the last row's bottom right when there are more below.
				if (b.Rows.Length > 1)
				{
					_fill.Color = new AColor(235, 240, 255);
					float tx = margin + colW - 44 * s, tw2 = 20 * s, th = 24 * s;
					if (b.MoreAbove)
					{
						float ty = top + 18 * s;
						Android.Graphics.Path up = new Android.Graphics.Path();
						up.MoveTo(tx, ty); up.LineTo(tx + tw2, ty + th); up.LineTo(tx - tw2, ty + th); up.Close();
						canvas.DrawPath(up, _fill);
					}
					if (b.MoreBelow)
					{
						float ty = top + b.Rows.Length * rowH + (b.Rows.Length - 1) * gap - 18 * s;
						Android.Graphics.Path down = new Android.Graphics.Path();
						down.MoveTo(tx, ty); down.LineTo(tx + tw2, ty - th); down.LineTo(tx - tw2, ty - th); down.Close();
						canvas.DrawPath(down, _fill);
					}
				}
				// The party, the hero choosing outlined in gold; the auto battle button under it.
				float px0 = margin + colW + 24 * s, px1 = w - margin;
				float hintH = b.AutoKey != null ? 76 * s : 0f;
				int count = Math.Max(1, Math.Min(4, b.Party.Length));
				float cardGap = 12 * s, cardH = Math.Min((bottom - top - hintH - cardGap * (count - 1)) / count, (bottom - top - hintH - cardGap * 3) / 4f);   // a card is never taller than one of four: a party of one or two keeps normal cards (stretched, their text and bars overlap)
				for (int i = 0; i < b.Party.Length && i < 4; i++)
				{
					float y0 = top + i * (cardH + cardGap);
					DrawCard(canvas, b.Party[i], px0, y0, px1, y0 + cardH, cardH / 240f, i == b.Acting);
				}
				if (b.AutoKey != null)
				{
					float cy = bottom - 14 * s;
					float aw = Write(canvas, "Auto battle", px1, cy, 40 * s, AColor.White, true, Paint.Align.Right);
					_text.TextSize = 36 * s; _text.SetTypeface(Typeface.DefaultBold);
					float kw = _text.MeasureText(b.AutoKey) + 30 * s, kx1 = px1 - aw - 22 * s;
					_fill.Color = new AColor(204, 206, 214);
					canvas.DrawRoundRect(kx1 - kw, cy - 44 * s, kx1, cy + 12 * s, 12 * s, 12 * s, _fill);
					_fill.Color = new AColor(17, 29, 66);
					canvas.DrawRoundRect(kx1 - kw + 3 * s, cy - 41 * s, kx1 - 3 * s, cy + 9 * s, 10 * s, 10 * s, _fill);
					Write(canvas, b.AutoKey, kx1 - kw / 2f, cy - 4 * s, 36 * s, AColor.White, true, Paint.Align.Center);
				}
			}

			/// <summary>The spell book: the help bar, a row for each level (its charges, then three slots), the party's names and HP under it.</summary>
			private void DrawMagic(Canvas canvas, BattleScreen b)
			{
				int w = Width, h = Height;
				float s = h / 1080f, margin = 24 * s, gap = 10 * s;
				canvas.DrawColor(AColor.Black);
				float top = margin;
				{
					// The help box stays even on an empty cell (then it has no words).
					float hH = 110 * s;
					DrawWindow(canvas, margin, margin, w - margin, margin + hH, s, false);
					if (!string.IsNullOrEmpty(b.Help))
					{
						float size = 44 * s;
						_text.TextSize = size; _text.SetTypeface(Typeface.Default);
						float avail = w - margin * 2f - 60 * s, tw = _text.MeasureText(b.Help);
						if (tw > avail) size *= avail / tw;
						Write(canvas, b.Help, w / 2f, margin + hH / 2f + size * 0.35f, size, AColor.White, false, Paint.Align.Center);
					}
					top = margin + hH + 18 * s;
				}
				float stripH = 130 * s, bottom = h - margin - stripH - 18 * s;
				float rowH = (bottom - top - gap * 7) / 8f, levelW = 250 * s;
				PartyCard acting = b.Acting >= 0 && b.Acting < b.Party.Length ? b.Party[b.Acting] : null;
				float slotW = (w - margin * 2f - levelW - gap * 3) / 3f;
				for (int level = 0; level < 8; level++)
				{
					float y0 = top + level * (rowH + gap), y1 = y0 + rowH;
					bool any = false;
					for (int k = 0; k < 3; k++) any |= !string.IsNullOrEmpty(b.Grid[level * 3 + k]);
					int now = acting != null ? acting.Mp[level] : 0, max = acting != null ? acting.MaxMp[level] : 0;
					DrawWindow(canvas, margin, y0, margin + levelW, y1, s, false);
					AColor lvInk = max > 0 || any ? AColor.White : new AColor(111, 123, 163);
					Write(canvas, "LV. " + (level + 1), margin + 22 * s, y0 + rowH / 2f + 12 * s, 34 * s, lvInk, false, Paint.Align.Left);
					Write(canvas, max > 0 ? now + "/" + max : "-", margin + levelW - 22 * s, y0 + rowH / 2f + 14 * s, 38 * s, now > 0 ? AColor.White : new AColor(150, 150, 170), true, Paint.Align.Right);
					for (int k = 0; k < 3; k++)
					{
						int at = level * 3 + k;
						float x0 = margin + levelW + gap + k * (slotW + gap), x1 = x0 + slotW;
						string name = b.Grid[at];
						bool has = !string.IsNullOrEmpty(name), on = at == b.GridSel;
						DrawWindow(canvas, x0, y0, x1, y1, s, on);
						if (!has) continue;
						float off = 0;
						if (at < b.GridIcons.Length) off = DrawIconAt(canvas, b.GridIcons[at], x0 + 14 * s, y0 + rowH / 2f, Math.Min(rowH - 12 * s, 48 * s), b.GridDim[at]);
						if (off == 0)
						{
							_fill.Color = on ? new AColor(240, 194, 75) : (b.GridDim[at] ? new AColor(110, 118, 150) : new AColor(170, 182, 216));
							canvas.DrawCircle(x0 + 28 * s, y0 + rowH / 2f, 9 * s, _fill);
							off = 38 * s;
						}
						float size = 40 * s;
						_text.TextSize = size; _text.SetTypeface(Typeface.DefaultBold);
						float avail = slotW - 32 * s - off, tw = _text.MeasureText(name);
						if (tw > avail) size *= avail / tw;
						Write(canvas, name, x0 + 14 * s + off, y0 + rowH / 2f + size * 0.35f, size, b.GridDim[at] ? new AColor(150, 150, 170) : AColor.White, true, Paint.Align.Left);
					}
				}
				DrawStrip(canvas, b, w, h, s, margin, gap, stripH);
			}

			/// <summary>The party along the bottom: name, HP bar and HP, the hero choosing outlined in gold.</summary>
			private void DrawStrip(Canvas canvas, BattleScreen b, int w, int h, float s, float margin, float gap, float stripH, float top = -1f)
			{
				float sy0 = top >= 0f ? top : h - margin - stripH, cw = (w - margin * 2f - gap * 3) / 4f;
				for (int i = 0; i < b.Party.Length && i < 4; i++)
				{
					PartyCard c = b.Party[i];
					float x0 = margin + i * (cw + gap);
					if (i == b.Acting) DrawTurnFrame(canvas, x0, sy0, x0 + cw, sy0 + stripH, s);
					DrawWindow(canvas, x0, sy0, x0 + cw, sy0 + stripH, s, i == b.Acting);
					WriteName(canvas, c.Name, x0 + 20 * s, sy0 + 46 * s, 36 * s, c.Dead ? new AColor(190, 120, 120) : AColor.White, Paint.Align.Left);
					float bl = x0 + 20 * s, br = x0 + cw - 20 * s, bt = sy0 + 62 * s;
					_fill.Color = AColor.Argb(160, 0, 0, 20);
					canvas.DrawRoundRect(bl, bt, br, bt + 14 * s, 7 * s, 7 * s, _fill);
					float frac = c.MaxHp > 0 ? Math.Clamp(c.Hp / (float)c.MaxHp, 0f, 1f) : 0f;
					_fill.Color = c.Dead || c.Hp <= 0 ? new AColor(120, 120, 130) : new AColor(c.BarColor);
					if (frac > 0) canvas.DrawRoundRect(bl, bt, bl + (br - bl) * frac, bt + 14 * s, 7 * s, 7 * s, _fill);
					Write(canvas, c.Hp + " / " + c.MaxHp, x0 + cw - 20 * s, sy0 + 112 * s, 32 * s, AColor.White, true, Paint.Align.Right);
				}
			}

			/// <summary>The item list: the help box, a page of two-column rows with the counts, the party along the bottom.</summary>
			/// <summary>Choosing a target: the help line, the list of enemies (or allies), the party, and a hint for the all-targets press.</summary>
			private void DrawTarget(Canvas canvas, BattleScreen b)
			{
				int w = Width, h = Height;
				float s = h / 1080f, margin = 24 * s, gap = 14 * s;
				canvas.DrawColor(AColor.Black);
				DrawHelpBox(canvas, b, w, s, margin, 110 * s);
				float stripH = 130 * s;
				float stripTop = h - margin - stripH;
				float top = margin + 110 * s + 18 * s + 40 * s, bottom = stripTop - 18 * s - 40 * s;
				Write(canvas, b.TargetEnemies ? "Enemies" : "Allies", margin + 8 * s, top - 10 * s, 28 * s, new AColor(170, 182, 216), false, Paint.Align.Left);
				if (b.CanAll) Write(canvas, b.TargetEnemies ? "\u25C0  all enemies" : "all allies  \u25B6", w - margin - 8 * s, top - 10 * s, 28 * s, new AColor(170, 182, 216), false, Paint.Align.Right);   // a hint for the pad: left aims at all enemies, right at all allies
				int n = b.TargetNames == null ? 0 : b.TargetNames.Length;
				float rowH = n == 0 ? 0 : Math.Min(130 * s, (bottom - top - gap * (n - 1)) / n);
				for (int i = 0; i < n; i++)
				{
					float y0 = top + i * (rowH + gap), x0 = margin, x1 = w - margin;
					bool on = b.TargetPicked[i], grey = b.TargetDim[i];
					DrawWindow(canvas, x0, y0, x1, y0 + rowH, s, on);
					if (!grey) AddHit(x0, y0, x1, y0 + rowH, "trow", i);
					AColor ink = grey ? new AColor(118, 126, 150) : on ? new AColor(255, 233, 168) : AColor.White;
					float right = x1 - 32 * s;
					PartyCard card = b.TargetCards != null && i < b.TargetCards.Length ? b.TargetCards[i] : null;
					float mid = card != null ? y0 + rowH * 0.40f : y0 + rowH / 2f;   // an ally's row has its health bar under the name
					float hpW = 0;
					if (b.TargetHp != null && !string.IsNullOrEmpty(b.TargetHp[i])) hpW = Write(canvas, b.TargetHp[i], right, mid + 14 * s, 40 * s, ink, true, Paint.Align.Right) + 24 * s;
					float size = Math.Min(52 * s, rowH * 0.5f);
					_text.TextSize = size; _text.SetTypeface(!b.TargetEnemies && NameFace() != null ? NameFace() : Typeface.DefaultBold);   // the heroes' names in the names font, the enemies' in the plain face
					float avail = right - hpW - (x0 + 32 * s), tw = _text.MeasureText(b.TargetNames[i]);
					if (tw > avail) size *= avail / tw;
					if (b.TargetEnemies) Write(canvas, b.TargetNames[i], x0 + 32 * s, mid + size * 0.35f, size, ink, true, Paint.Align.Left);
					else WriteName(canvas, b.TargetNames[i], x0 + 32 * s, mid + size * 0.35f, size, ink, Paint.Align.Left);
					if (card != null)
					{
						float bl = x0 + 32 * s, br = x1 - 32 * s, bt = y0 + rowH * 0.70f - 7 * s;
						_fill.Color = AColor.Argb(160, 0, 0, 20);
						canvas.DrawRoundRect(bl, bt, br, bt + 14 * s, 7 * s, 7 * s, _fill);
						float frac = card.MaxHp > 0 ? Math.Clamp(card.Hp / (float)card.MaxHp, 0f, 1f) : 0f;
						_fill.Color = card.Dead || card.Hp <= 0 ? new AColor(120, 120, 130) : new AColor(card.BarColor);
						if (frac > 0) canvas.DrawRoundRect(bl, bt, bl + (br - bl) * frac, bt + 14 * s, 7 * s, 7 * s, _fill);
					}
				}
				DrawStrip(canvas, b, w, h, s, margin, 10 * s, stripH, stripTop);
			}

			private void DrawItems(Canvas canvas, BattleScreen b)
			{
				int w = Width, h = Height;
				float s = h / 1080f, margin = 24 * s, gap = 10 * s;
				canvas.DrawColor(AColor.Black);
				float hH = 110 * s;
				DrawWindow(canvas, margin, margin, w - margin, margin + hH, s, false);
				if (!string.IsNullOrEmpty(b.Help))
				{
					float size = 44 * s;
					_text.TextSize = size; _text.SetTypeface(Typeface.Default);
					float availH = w - margin * 2f - 60 * s, tw = _text.MeasureText(b.Help);
					if (tw > availH) size *= availH / tw;
					Write(canvas, b.Help, w / 2f, margin + hH / 2f + size * 0.35f, size, AColor.White, false, Paint.Align.Center);
				}
				float top = margin + hH + 18 * s, stripH = 130 * s, noteH = 46 * s;
				float bottom = h - margin - stripH - 18 * s - noteH;
				const int rows = 7;
				float rowH = (bottom - top - gap * (rows - 1)) / rows, colW = (w - margin * 2f - gap) / 2f;
				for (int i = 0; i < rows * 2; i++)
				{
					int r = i / 2, c = i % 2;
					float x0 = margin + c * (colW + gap), y0 = top + r * (rowH + gap);
					bool on = i == b.ItemSel;
					string name = i < b.ItemNames.Length ? b.ItemNames[i] : "";
					DrawWindow(canvas, x0, y0, x0 + colW, y0 + rowH, s, on);
					if (string.IsNullOrEmpty(name)) continue;
					bool grey = i < b.ItemDim.Length && b.ItemDim[i];
					string count = "x" + b.ItemCounts[i];
					float cw = Write(canvas, count, x0 + colW - 24 * s, y0 + rowH / 2f + 13 * s, 36 * s, grey ? new AColor(118, 126, 150) : new AColor(201, 209, 230), true, Paint.Align.Right);
					float off = i < b.ItemIcons.Length ? DrawIconAt(canvas, b.ItemIcons[i], x0 + 18 * s, y0 + rowH / 2f, Math.Min(rowH - 10 * s, 56 * s), grey) : 0;
					float size = 38 * s;
					_text.TextSize = size; _text.SetTypeface(Typeface.DefaultBold);
					float avail = colW - 48 * s - cw - 16 * s - off, tw2 = _text.MeasureText(name);
					if (tw2 > avail) size *= avail / tw2;
					Write(canvas, name, x0 + 24 * s + off, y0 + rowH / 2f + size * 0.35f, size, grey ? new AColor(118, 126, 150) : on ? new AColor(255, 233, 168) : AColor.White, true, Paint.Align.Left);
				}
				string note = b.ItemTotal > 0 ? "Page " + (b.ItemFirst / (rows * 2) + 1) + " of " + ((b.ItemTotal + rows * 2 - 1) / (rows * 2)) : "";
				Write(canvas, note, w / 2f, bottom + noteH - 12 * s, 28 * s, new AColor(170, 182, 216), false, Paint.Align.Center);
				DrawStrip(canvas, b, w, h, s, margin, gap, stripH);
			}

			private Bitmap _icons;
			private readonly Paint _iconPaint = new Paint { FilterBitmap = true, AntiAlias = true };

			/// <summary>One of the game's small icons, its cell of the sheet, drawn size wide at x with its middle at yMid; the room it took (0 when there is none).</summary>
			private float DrawIconAt(Canvas canvas, int cell, float x, float yMid, float size, bool grey)
			{
				if (cell < 0) return 0;
				if (_icons == null)
				{
					byte[] png = _iconSheet;
					if (png == null) return 0;
					try { _icons = BitmapFactory.DecodeByteArray(png, 0, png.Length); } catch (Exception) { }
					if (_icons == null) return 0;
				}
				int cw = _icons.Width / 8, ch = _icons.Height / 6;
				int cx = cell % 8, cy = cell / 8;
				if (cy >= 6) return 0;
				_iconPaint.Alpha = grey ? 90 : 255;
				canvas.DrawBitmap(_icons, new Rect(cx * cw, cy * ch, (cx + 1) * cw, (cy + 1) * ch), new RectF(x, yMid - size / 2f, x + size, yMid + size / 2f), _iconPaint);
				return size + 14f * size / 56f;
			}

			/// <summary>The help box every list screen has at its top.</summary>
			private void DrawHelpBox(Canvas canvas, BattleScreen b, int w, float s, float margin, float hH)
			{
				DrawWindow(canvas, margin, margin, w - margin, margin + hH, s, false);
				if (string.IsNullOrEmpty(b.Help)) return;
				float size = 44 * s;
				_text.TextSize = size; _text.SetTypeface(Typeface.Default);
				float availH = w - margin * 2f - 60 * s, tw = _text.MeasureText(b.Help);
				if (tw > availH) size *= availH / tw;
				Write(canvas, b.Help, w / 2f, margin + hH / 2f + size * 0.35f, size, AColor.White, false, Paint.Align.Center);
			}

			/// <summary>One hand: its label, what it holds, how many.</summary>
			private void DrawHand(Canvas canvas, BattleScreen b, int i, float x0, float y0, float x1, float y1, float s, bool on)
			{
				DrawWindow(canvas, x0, y0, x1, y1, s, on);
				bool grey = b.HandDim[i];
				Write(canvas, i == 0 ? "Right hand" : "Left hand", x0 + 24 * s, y0 + 40 * s, 28 * s, new AColor(170, 182, 216), false, Paint.Align.Left);
				string name = b.Hands[i] ?? "";
				if (name.Length == 0) return;
				float cw = 0;
				if (b.HandCounts[i] > 0) cw = Write(canvas, "x" + b.HandCounts[i], x1 - 24 * s, y1 - 24 * s, 36 * s, grey ? new AColor(118, 126, 150) : new AColor(201, 209, 230), true, Paint.Align.Right);
				float off = DrawIconAt(canvas, b.HandIcons[i], x0 + 18 * s, y1 - 44 * s, 60 * s, grey);
				float size = 40 * s;
				_text.TextSize = size; _text.SetTypeface(Typeface.DefaultBold);
				float avail = x1 - x0 - 48 * s - cw - 16 * s - off, tw = _text.MeasureText(name);
				if (tw > avail) size *= avail / tw;
				Write(canvas, name, x0 + 24 * s + off, y1 - 24 * s, size, grey ? new AColor(118, 126, 150) : on ? new AColor(255, 233, 168) : AColor.White, true, Paint.Align.Left);
			}

			/// <summary>The weapons in the hands (reached from the item list): two big cells.</summary>
			private void DrawHands(Canvas canvas, BattleScreen b)
			{
				int w = Width, h = Height;
				float s = h / 1080f, margin = 24 * s, gap = 10 * s;
				canvas.DrawColor(AColor.Black);
				float hH = 110 * s;
				DrawHelpBox(canvas, b, w, s, margin, hH);
				float top = margin + hH + 18 * s, stripH = 130 * s;
				float bottom = h - margin - stripH - 18 * s - 46 * s;
				float colW = (w - margin * 2f - gap) / 2f;
				float hh = Math.Min(bottom - top, 330 * s);
				for (int i = 0; i < 2; i++) DrawHand(canvas, b, i, margin + i * (colW + gap), top, margin + i * (colW + gap) + colW, top + hh, s, i == b.HandSel);
				Write(canvas, "Weapons in your hands", w / 2f, bottom + 46 * s - 12 * s, 28 * s, new AColor(170, 182, 216), false, Paint.Align.Center);
				DrawStrip(canvas, b, w, h, s, margin, gap, stripH);
			}

			/// <summary>One line of the stats box: the number now, and what the choice would make it.</summary>
			private void DrawStat(Canvas canvas, string label, string cur, string next, int arrow, bool choosing, float x0, float x1, float y, float s)
			{
				Write(canvas, label, x0 + 24 * s, y, 34 * s, new AColor(201, 209, 230), true, Paint.Align.Left);
				bool changed = choosing && next != null && next != cur;
				float right = x1 - 24 * s;
				if (arrow != 0)
				{
					float aw = Write(canvas, arrow > 0 ? "\u25B2" : "\u25BC", right, y, 30 * s, arrow > 0 ? new AColor(120, 220, 140) : new AColor(240, 110, 110), false, Paint.Align.Right);
					right -= aw + 10 * s;
				}
				Write(canvas, changed ? cur + "  \u2192  " + next : cur, right, y, 40 * s, changed ? new AColor(255, 233, 168) : AColor.White, true, Paint.Align.Right);
			}

			/// <summary>The Equipment screen as the game lays it out: attack and defence on top, the two hands, the weapons and armour that can take a hand's place below, two to a row.</summary>
			private void DrawEquip(Canvas canvas, BattleScreen b)
			{
				int w = Width, h = Height;
				float s = h / 1080f, margin = 24 * s, gap = 10 * s;
				canvas.DrawColor(AColor.Black);
				float hH = 110 * s;
				DrawHelpBox(canvas, b, w, s, margin, hH);
				float top = margin + hH + 18 * s, stripH = 130 * s, noteH = 46 * s;
				float bottom = h - margin - stripH - 18 * s - noteH;
				float colW = (w - margin * 2f - gap) / 2f, sh = 96 * s, hh = 170 * s;
				for (int i = 0; i < 2; i++)
				{
					float x0 = margin + i * (colW + gap), x1 = x0 + colW;
					DrawWindow(canvas, x0, top, x1, top + sh, s, false);
					if (i == 0) DrawStat(canvas, "Attack", b.Atk, b.NextAtk, b.AtkArrow, b.Choosing, x0, x1, top + sh / 2f + 14 * s, s);
					else DrawStat(canvas, "Defense", b.Def, b.NextDef, b.DefArrow, b.Choosing, x0, x1, top + sh / 2f + 14 * s, s);
					DrawHand(canvas, b, i, x0, top + sh + gap, x1, top + sh + gap + hh, s, i == b.HandSel);
				}
				float ly = top + sh + gap + hh + gap;
				const int rows = 4;
				float rowH = (bottom - ly - gap * (rows - 1)) / rows;
				for (int i = 0; i < rows * 2; i++)
				{
					int r = i / 2, c = i % 2;
					float x0 = margin + c * (colW + gap), y0 = ly + r * (rowH + gap);
					bool on = b.Choosing && i == b.ItemSel;
					string name = i < b.ItemNames.Length ? b.ItemNames[i] : "";
					DrawWindow(canvas, x0, y0, x0 + colW, y0 + rowH, s, on);
					if (string.IsNullOrEmpty(name)) continue;
					bool grey = !b.Choosing || (i < b.ItemDim.Length && b.ItemDim[i]);
					AColor tone = grey ? new AColor(118, 126, 150) : AColor.White;
					float cw = Write(canvas, "x" + b.ItemCounts[i], x0 + colW - 24 * s, y0 + rowH / 2f + 12 * s, 38 * s, grey ? new AColor(118, 126, 150) : new AColor(201, 209, 230), true, Paint.Align.Right);
					float off = i < b.ItemIcons.Length ? DrawIconAt(canvas, b.ItemIcons[i], x0 + 16 * s, y0 + rowH / 2f, Math.Min(rowH - 14 * s, 68 * s), grey) : 0;
					float size = 42 * s;
					_text.TextSize = size; _text.SetTypeface(Typeface.DefaultBold);
					float avail = colW - 40 * s - cw - 16 * s - off, tw = _text.MeasureText(name);
					if (tw > avail) size *= avail / tw;
					Write(canvas, name, x0 + 22 * s + off, y0 + rowH / 2f + size * 0.35f, size, grey ? tone : on ? new AColor(255, 233, 168) : tone, true, Paint.Align.Left);
				}
				string note = !b.Choosing ? "Choose a hand to change" : b.ItemTotal == 0 ? "Nothing to equip" : "Page " + (b.ItemFirst / (rows * 2) + 1) + " of " + ((b.ItemTotal + rows * 2 - 1) / (rows * 2));
				Write(canvas, note, w / 2f, bottom + noteH - 12 * s, 28 * s, new AColor(170, 182, 216), false, Paint.Align.Center);
				DrawStrip(canvas, b, w, h, s, margin, gap, stripH);
			}

			protected override void OnDraw(Canvas canvas)
			{
				// The map while the game keeps sending where the party is; otherwise the title picture, cut at the sides to fit.
				MapFrame frame = _mapFrame;
				PartyCard[] party = _party;
				long nowMs = SystemClock.ElapsedRealtime();
				byte[] battle = _battle;
				BattleScreen screen = _screen;
				bool battleLive = battle != null && nowMs - _battleAt < 500;
				bool screenLive = battleLive && screen != null && nowMs - _screenAt < 500;
				bool live = !battleLive && frame != null && nowMs - _lastPublish < 600 && !SecondScreenButtons.DungeonParty;   // in a dungeon the button can ask for the party instead
				WorldFrame world = _worldFrame;
				bool worldLive = !battleLive && !live && world != null && nowMs - _worldAt < 600;
				bool partyLive = !battleLive && !live && !worldLive && party != null && party.Length > 0 && nowMs - _partyAt < 1500;
				bool blackout = nowMs - _blackAt < 1200;
				_buttonsOn = false;
				_hits.Clear();
				if (screenLive || battleLive || live || worldLive || partyLive || blackout) _liveAt = nowMs;
				lock (_lock)
				{
					if (blackout) canvas.DrawColor(AColor.Black);
					else if (screenLive)
					{
						try { if (screen.Kind == 1) DrawMagic(canvas, screen); else if (screen.Kind == 2) DrawItems(canvas, screen); else if (screen.Kind == 3) DrawEquip(canvas, screen); else if (screen.Kind == 4) DrawHands(canvas, screen); else if (screen.Kind == 5) DrawTarget(canvas, screen); else DrawCommands(canvas, screen, _battleHelp, _helpW, _helpH); }
						catch (Exception e) { Say("drawing the battle commands: " + e.Message); }
					}
					else if (battleLive)
					{
						try { DrawBattleIdle(canvas); }
						catch (Exception e) { Say("drawing the battle: " + e.Message); }
					}
					else if (live)
					{
						try { DrawMap(canvas, frame); DrawButtons(canvas); _buttonsOn = true; }
						catch (Exception e) { Say("drawing the map: " + e.Message); }
					}
					else if (worldLive)
					{
						try { DrawWorld(canvas, world); DrawButtons(canvas); _buttonsOn = true; }
						catch (Exception e) { Say("drawing the world map: " + e.Message); }
					}
					else if (partyLive)
					{
						try { DrawParty(canvas, party); DrawButtons(canvas); _buttonsOn = true; }
						catch (Exception e) { Say("drawing the party: " + e.Message); }
					}
					else if (nowMs - _liveAt < 4000)
					{
						canvas.DrawColor(AColor.Black);   // a battle or the map just ended: not the title picture's white flash
					}
					else
					{
						canvas.DrawColor(AColor.White);
						if (_title != null)
						{
							float scale = Math.Max(Width / (float)_title.Width, Height / (float)_title.Height);
							int sw = (int)Math.Round(Width / scale), sh = (int)Math.Round(Height / scale);
							int sx = (_title.Width - sw) / 2, sy = (_title.Height - sh) / 2;
							canvas.DrawBitmap(_title, new Rect(sx, sy, sx + sw, sy + sh), new Rect(0, 0, Width, Height), null);
						}
					}
				}
				if (blackout) PostInvalidateDelayed(600);
				else if (battleLive) PostInvalidateDelayed(550);
				else if (live || partyLive) PostInvalidateDelayed(700);
				else if (nowMs - _liveAt < 4000) PostInvalidateDelayed(4100 - (int)(nowMs - _liveAt));   // look again once the frames stop coming
			}

			private void Tap(Hit hit)
			{
				Say("tap " + hit.Act + " " + hit.I);
				switch (hit.Act)
				{
					case "row": SecondScreenTouch.Aim(0, hit.I, true); break;      // a command: the hand goes to it and it is chosen
					case "trow": SecondScreenTouch.Aim(5, hit.I, true); break;     // a target: the same
					case "tback": SecondScreenTouch.Press("b"); break;
					case "tall": SecondScreenTouch.ToggleAll(hit.I == 1); break;
				}
			}

			public override bool OnTouchEvent(MotionEvent e)
			{
				_touches++;
				_last = e.Action + " at " + (int)e.GetX() + "," + (int)e.GetY();
				if (e.Action == MotionEventActions.Down || e.Action == MotionEventActions.Up) Say("touch " + _last);
				if (_buttonsOn)
				{
					// A tap on a button of the row: pressed while the finger is down, done when it lifts on the same button.
					float x = e.GetX(), y = e.GetY(), slop = 6 * (Height / 1080f);
					int hit = -1;
					for (int i = 0; i < _buttons.Length; i++)
						if (x >= _buttons[i].Left - slop && x <= _buttons[i].Right + slop && y >= _buttons[i].Top - slop && y <= _buttons[i].Bottom + slop) hit = i;
					if (e.Action == MotionEventActions.Down) { _pressed = hit; Invalidate(); }
					else if (e.Action == MotionEventActions.Move) { if (hit != _pressed && _pressed != -1) { _pressed = -1; Invalidate(); } }
					else if (e.Action == MotionEventActions.Up)
					{
						if (hit >= 0 && hit == _pressed && SecondScreenButtons.Enabled(SecondScreenButtons.Ids[hit]))
						{
							Say("button " + SecondScreenButtons.Ids[hit]);
							SecondScreenButtons.Press(SecondScreenButtons.Ids[hit]);
							PostInvalidateDelayed(150); PostInvalidateDelayed(600);   // the label changes once the game has taken the press
						}
						_pressed = -1; Invalidate();
					}
					else if (e.Action == MotionEventActions.Cancel) { _pressed = -1; Invalidate(); }
				}
				else if (BattleTouch && _hits.Count > 0)
				{
					// A tap on a row or button of a battle menu: done when the finger lifts on what it came down on.
					float x = e.GetX(), y = e.GetY();
					Hit hit = null;
					foreach (Hit h in _hits) if (x >= h.R.Left && x <= h.R.Right && y >= h.R.Top && y <= h.R.Bottom) { hit = h; break; }
					if (e.Action == MotionEventActions.Down) _hitDown = hit;
					else if (e.Action == MotionEventActions.Up)
					{
						if (hit != null && _hitDown != null && hit.Act == _hitDown.Act && hit.I == _hitDown.I) Tap(hit);   // the same row or button (the screen redraws all the time, so the rectangles themselves are new ones)
						_hitDown = null;
					}
					else if (e.Action == MotionEventActions.Cancel) _hitDown = null;
				}
				return true;
			}
		}
	}
}
