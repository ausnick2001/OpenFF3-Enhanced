using System;
using Microsoft.Xna.Framework.Graphics;

namespace OpenFF.Client
{
	/// <summary>
	/// OpenFF: windows that are not 16:9. The game's picture is 480 x 320 units drawn across the whole window, so on any other
	/// shape everything was stretched. Now the 3D world grows instead (a wider window shows more of it at the sides, a narrower
	/// one - a 4:3 handheld screen, say - more above and below; nothing is stretched) and the game's own menus and text stay in
	/// a centred 16:9 frame at the size they have on a 16:9 window. 16:9 windows are untouched.
	///
	/// How: GlobalScope.LCD_WIDTH is the width of the screen in the 480-unit space (the engine already centres its 2D on it,
	/// see NNS_G2dResetMatrix). It was always 480; here it grows with the window (480 at 16:9, 644 at 21:9, 960 at 32:9).
	/// The 3D projection is narrowed by 480 / LCD_WIDTH horizontally (NNS_G3dGlbPerspective, NNS_G3dGlbFrustum), and the
	/// text pass is laid in the centred frame (Graphics.DrawStringStart). A narrower window does the same the other way: it
	/// grows GlobalScope.LCD_HEIGHT (320 at 16:9, 426 at 4:3) and the projection is narrowed by 320 / LCD_HEIGHT vertically.
	/// --stretch brings the old picture back.
	/// </summary>
	internal static class WideScreen
	{
		/// <summary>The shape the 480-unit picture has always been drawn at: the centred frame.</summary>
		public const float FrameAspect = 16f / 9f;

		/// <summary>--stretch: the old picture, stretched across any window.</summary>
		public static bool Off => Options.Get("stretch") != null;

		/// <summary>Sets GlobalScope.LCD_WIDTH and LCD_HEIGHT from the window's shape; called every frame (a resize shows at once).</summary>
		public static void Update(GraphicsDevice device)
		{
			int lcd = 480, lcdHeight = 320;
			try
			{
				PresentationParameters pp = device.PresentationParameters;
				if (!Off && pp.BackBufferWidth > 0 && pp.BackBufferHeight > 0)
				{
					float aspect = pp.BackBufferWidth / (float)pp.BackBufferHeight;
					if (aspect > FrameAspect + 0.01f)
					{
						// Even, so the engine's (480 - LCD_WIDTH) / 2 is exact.
						lcd = (int)Math.Round(480f * aspect / FrameAspect / 2f) * 2;
						lcd = Math.Max(480, Math.Min(lcd, 1920));
					}
					else if (aspect < FrameAspect - 0.01f)
					{
						// Narrower than 16:9 (4:3, a square screen): more of the world above and below. Even, like the width.
						lcdHeight = (int)Math.Round(320f * FrameAspect / aspect / 2f) * 2;
						lcdHeight = Math.Max(320, Math.Min(lcdHeight, 800));
					}
				}
			}
			catch (Exception) { lcd = 480; lcdHeight = 320; }
			if (GlobalScope.LCD_WIDTH != lcd || GlobalScope.LCD_HEIGHT != lcdHeight)
			{
				int shownW = lcd, shownH = lcdHeight;
				Log.First(LogChannel.General, "widescreen", 4, () => "widescreen: the screen is " + shownW + " x " + shownH + " units (480 x 320 = the centred frame)");
				GlobalScope.LCD_WIDTH = lcd;
				GlobalScope.LCD_HEIGHT = lcdHeight;
			}
		}

		/// <summary>Whether the window is wider than the frame now.</summary>
		public static bool Wide => GlobalScope.LCD_WIDTH > 480;

		/// <summary>Whether the window is taller than the frame now (narrower than 16:9).</summary>
		public static bool Tall => GlobalScope.LCD_HEIGHT > 320;

		/// <summary>Whether the window is any other shape than the frame.</summary>
		public static bool Framed => Wide || Tall;

		/// <summary>The centred 16:9 frame of a w x h window: where it starts and how wide it is. The whole width when the window is not wide.</summary>
		public static (int X, int Width) Frame(int w, int h)
		{
			if (!Wide || w <= 0 || h <= 0) return (0, w);
			int uw = Math.Min(w, (int)Math.Round(h * FrameAspect));
			return ((w - uw) / 2, uw);
		}

		/// <summary>The centred 16:9 frame's top and height in a w x h window. The whole height when the window is not taller than the frame.</summary>
		public static (int Y, int Height) FrameY(int w, int h)
		{
			if (!Tall || w <= 0 || h <= 0) return (0, h);
			// From the width, like Frame: a viewport that is already the frame (a client screen's, or the text pass inside it) comes out as itself.
			int uh = Math.Min(h, (int)Math.Round(w / FrameAspect));
			return ((h - uh) / 2, uh);
		}

		/// <summary>
		/// Begins drawing a screen of the client's own (a menu, the turn order bar...) in the centred frame: the device's viewport
		/// becomes the frame, so everything laid out against the viewport's size lands where it does on a 16:9 window. Returns the
		/// viewport to put back (Leave). Nothing changes on a window that is not wider than the frame.
		/// </summary>
		public static Viewport EnterFrame(GraphicsDevice device)
		{
			Viewport saved = device.Viewport;
			if (!Framed) return saved;
			(int x, int width) = Frame(saved.Width, saved.Height);
			(int y, int height) = FrameY(saved.Width, saved.Height);
			if (width > 0 && height > 0 && (width != saved.Width || height != saved.Height))
			{
				device.Viewport = new Viewport(saved.X + x, saved.Y + y, width, height) { MinDepth = saved.MinDepth, MaxDepth = saved.MaxDepth };
			}
			return saved;
		}

		/// <summary>Set by a panel that dimmed the game behind it (its black's alpha): Leave dims the window's sides to match.</summary>
		public static int DimAlpha;

		private static SpriteBatch _bars;
		private static Texture2D _pixel;

		/// <summary>Puts back the viewport EnterFrame returned, and dims the bars either side of the frame if the screen dimmed the game.</summary>
		public static void Leave(GraphicsDevice device, Viewport saved)
		{
			Viewport now = device.Viewport;
			if (now.X != saved.X || now.Y != saved.Y || now.Width != saved.Width || now.Height != saved.Height) device.Viewport = saved;
			int alpha = DimAlpha;
			if (alpha <= 0) return;
			DimAlpha = 0;
			try
			{
				if (!Framed) return;
				(int x, int width) = Frame(saved.Width, saved.Height);
				(int y, int height) = FrameY(saved.Width, saved.Height);
				if (x <= 0 && y <= 0) return;
				if (_bars == null) _bars = new SpriteBatch(device);
				if (_pixel == null)
				{
					_pixel = new Texture2D(device, 1, 1);
					_pixel.SetData(new[] { Microsoft.Xna.Framework.Color.White });
				}
				_bars.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied);
				Microsoft.Xna.Framework.Color dim = new Microsoft.Xna.Framework.Color(0, 0, 0, alpha);
				if (x > 0)
				{
					_bars.Draw(_pixel, new Microsoft.Xna.Framework.Rectangle(0, 0, x, saved.Height), dim);
					_bars.Draw(_pixel, new Microsoft.Xna.Framework.Rectangle(x + width, 0, saved.Width - x - width, saved.Height), dim);
				}
				if (y > 0)
				{
					_bars.Draw(_pixel, new Microsoft.Xna.Framework.Rectangle(0, 0, saved.Width, y), dim);
					_bars.Draw(_pixel, new Microsoft.Xna.Framework.Rectangle(0, y + height, saved.Width, saved.Height - y - height), dim);
				}
				_bars.End();
			}
			catch (Exception) { }
		}

		/// <summary>A pointer's x in client pixels, to a space that spans the frame (the 800 units the mods draw in, say).</summary>
		public static float PointerX(float x, int clientWidth, int clientHeight, float space)
		{
			if (clientWidth <= 0) return x;
			(int x0, int width) = Frame(clientWidth, clientHeight);
			return (x - x0) * space / Math.Max(1, width);
		}

		/// <summary>A pointer's y in client pixels, to a space that spans the frame (the 480 units the mods draw in, say).</summary>
		public static float PointerY(float y, int clientWidth, int clientHeight, float space)
		{
			if (clientHeight <= 0) return y;
			(int y0, int height) = FrameY(clientWidth, clientHeight);
			return (y - y0) * space / Math.Max(1, height);
		}
	}
}
