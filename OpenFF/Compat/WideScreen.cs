using System;
using Microsoft.Xna.Framework.Graphics;

namespace OpenFF.Client
{
	/// <summary>
	/// OpenFF: windows wider than 16:9 (a 21:9 or 32:9 monitor). The game's picture is 480 x 320 units drawn across the whole
	/// window, so on a wide window everything was stretched sideways. Now the 3D world is widened instead (more of it shows at
	/// the sides, nothing stretched) and the game's own menus and text stay in a centred 16:9 frame at the size they have on a
	/// 16:9 window. 16:9 and narrower windows are untouched.
	///
	/// How: GlobalScope.LCD_WIDTH is the width of the screen in the 480-unit space (the engine already centres its 2D on it,
	/// see NNS_G2dResetMatrix). It was always 480; here it grows with the window (480 at 16:9, 644 at 21:9, 960 at 32:9).
	/// The 3D projection is narrowed by 480 / LCD_WIDTH horizontally (NNS_G3dGlbPerspective, NNS_G3dGlbFrustum), and the
	/// text pass is laid in the centred frame (Graphics.DrawStringStart). --stretch brings the old picture back.
	/// </summary>
	internal static class WideScreen
	{
		/// <summary>The shape the 480-unit picture has always been drawn at: the centred frame.</summary>
		public const float FrameAspect = 16f / 9f;

		/// <summary>--stretch: the old picture, stretched across any window.</summary>
		public static bool Off => Options.Get("stretch") != null;

		/// <summary>Sets GlobalScope.LCD_WIDTH from the window's shape; called every frame (a resize shows at once).</summary>
		public static void Update(GraphicsDevice device)
		{
			int lcd = 480;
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
				}
			}
			catch (Exception) { lcd = 480; }
			if (GlobalScope.LCD_WIDTH != lcd)
			{
				Log.First(LogChannel.General, "widescreen", 4, () => "widescreen: the screen is " + lcd + " units wide (480 = the centred frame)");
				GlobalScope.LCD_WIDTH = lcd;
			}
		}

		/// <summary>Whether the window is wider than the frame now.</summary>
		public static bool Wide => GlobalScope.LCD_WIDTH > 480;

		/// <summary>The centred 16:9 frame of a w x h window: where it starts and how wide it is. The whole width when the window is not wide.</summary>
		public static (int X, int Width) Frame(int w, int h)
		{
			if (!Wide || w <= 0 || h <= 0) return (0, w);
			int uw = Math.Min(w, (int)Math.Round(h * FrameAspect));
			return ((w - uw) / 2, uw);
		}

		/// <summary>
		/// Begins drawing a screen of the client's own (a menu, the turn order bar...) in the centred frame: the device's viewport
		/// becomes the frame, so everything laid out against the viewport's size lands where it does on a 16:9 window. Returns the
		/// viewport to put back (Leave). Nothing changes on a window that is not wider than the frame.
		/// </summary>
		public static Viewport EnterFrame(GraphicsDevice device)
		{
			Viewport saved = device.Viewport;
			if (!Wide) return saved;
			(int x, int width) = Frame(saved.Width, saved.Height);
			if (width > 0 && width != saved.Width)
			{
				device.Viewport = new Viewport(saved.X + x, saved.Y, width, saved.Height) { MinDepth = saved.MinDepth, MaxDepth = saved.MaxDepth };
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
				if (!Wide) return;
				(int x, int width) = Frame(saved.Width, saved.Height);
				if (x <= 0) return;
				if (_bars == null) _bars = new SpriteBatch(device);
				if (_pixel == null)
				{
					_pixel = new Texture2D(device, 1, 1);
					_pixel.SetData(new[] { Microsoft.Xna.Framework.Color.White });
				}
				_bars.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied);
				Microsoft.Xna.Framework.Color dim = new Microsoft.Xna.Framework.Color(0, 0, 0, alpha);
				_bars.Draw(_pixel, new Microsoft.Xna.Framework.Rectangle(0, 0, x, saved.Height), dim);
				_bars.Draw(_pixel, new Microsoft.Xna.Framework.Rectangle(x + width, 0, saved.Width - x - width, saved.Height), dim);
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
	}
}
