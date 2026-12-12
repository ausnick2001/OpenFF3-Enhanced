// Android, two screens: the battle's menus on the second screen. Each frame of a battle the recorded 2D drawing (the windows, their
// text, the hand) is drawn once more into a picture of its own, before the real frame (FrameCapture.MirrorPass), and the lower part of
// it - where the command list and the party sit - goes to the second screen's window a few times a second.
#if ANDROID
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace OpenFF.Client
{
	internal static class BattleMirror
	{
		/// <summary>The picture's width; its height keeps the screen's shape, so everything lands where it does on the screen.</summary>
		private const int Width = 1280;
		/// <summary>The command list's panel: the left part of the frame, from this share of its height down. The party's: the right part, lower.</summary>
		private const float CmdRight = 0.72f, CmdTop = 0.60f, PartyLeft = 0.50f, PartyTop = 0.74f, HelpBottom = 0.115f, HelpRight = 1.0f;
		private const float CapLeft = 0.965f, CapBottom = 0.08f;
		/// <summary>A list (the spell book) is open and drawn by the second screen itself: its whole window on the top screen is hidden, not just the corners the mirror shows.</summary>
		public static volatile float ListTop = 0.62f;
		public static volatile bool ListOpen;
		/// <summary>The band sent for the lists and the party: the whole lower part of the frame, a little in from each side.</summary>
		private const float BandLeft = 0.06f, BandRight = 0.96f, BandTop = 0.60f;
		/// <summary>The same dark blue the window clears to.</summary>
		public static readonly Microsoft.Xna.Framework.Color Back = new Microsoft.Xna.Framework.Color(0, 0, 0, 255);
		/// <summary>Frames sent a second, at most.</summary>
		private const int SendEveryMs = 66;

		private static RenderTarget2D _rt;
		private static byte[][] _band = new byte[2][], _help = new byte[2][];
		private static int _flip;
		private static long _sentAt;

		/// <summary>Whether a point of the frame (0 to 1 across, 0 to 1 down) is in the command list's panel or the party's. The help bar at the top is the second screen's too, except when the battle is ending: the spoils (and the defeat) are read on the top screen, where the player is looking by then.</summary>
		public static bool InPanels(float u, float v) => (u < CmdRight && v >= CmdTop) || (u >= PartyLeft && v >= PartyTop) || (u < HelpRight && v < HelpBottom && !AutoBattle.Ending) || (u >= CapLeft && v < CapBottom && !AutoBattle.Ending) || (ListOpen && u < 0.92f && v >= ListTop);   // the help bar's right end sits beside the first portrait

		/// <summary>Whether this frame is a battle's with the second screen up and the menus on it.</summary>
		public static bool Wanted()
		{
			try
			{
				if (!DualScreenSpike.Active || !DualScreenSpike.BattleMenu) return false;
				return (GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getCurrentPart() == GlobalScope.GAMEPART.GAMEPART_BATTLE;   // the fight itself is a part of its own
			}
			catch (Exception) { return false; }
		}

		public static RenderTarget2D Target(GraphicsDevice device)
		{
			PresentationParameters pp = device.PresentationParameters;
			int h = Math.Max(1, (int)Math.Round(Width * (double)pp.BackBufferHeight / Math.Max(1, pp.BackBufferWidth)));
			if (_rt == null || _rt.IsDisposed || _rt.Height != h)
			{
				_rt?.Dispose();
				_rt = new RenderTarget2D(device, Width, h, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
			}
			return _rt;
		}

		private static byte[] Crop(RenderTarget2D rt, Rectangle r, ref byte[] keep)
		{
			int n = r.Width * r.Height * 4;
			if (keep == null || keep.Length != n) keep = new byte[n];
			rt.GetData(0, r, keep, 0, n);
			return keep;
		}

		/// <summary>After the picture is drawn and the real target is back: the two panels go to the window, a few times a second.</summary>
		public static void Publish()
		{
			long now = System.Diagnostics.Stopwatch.GetTimestamp();
			if (System.Diagnostics.Stopwatch.GetElapsedTime(_sentAt, now).TotalMilliseconds < SendEveryMs) return;
			_sentAt = now;
			RenderTarget2D rt = _rt;
			if (rt == null) return;
			_flip ^= 1;
			Rectangle hr = new Rectangle(0, 0, (int)(rt.Width * HelpRight), (int)(rt.Height * HelpBottom));
			Rectangle br = new Rectangle((int)(rt.Width * BandLeft), (int)(rt.Height * BandTop), (int)(rt.Width * (BandRight - BandLeft)), rt.Height - (int)(rt.Height * BandTop));
			byte[] hb = Crop(rt, hr, ref _help[_flip]);
			byte[] bb = Crop(rt, br, ref _band[_flip]);
			DualScreenSpike.ShowBattle(bb, br.Width, br.Height, hb, hr.Width, hr.Height);
		}
	}
}
#endif
