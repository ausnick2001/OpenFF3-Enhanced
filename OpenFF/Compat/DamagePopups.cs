// FF3-NES / FF6-style staggered bouncy damage, heal, hit, critical, and miss popups.
// Replaces the flat DS sprite cells in GlobalScope.u2d.PopUpDamageNumber and PopUpHitNumber
// with crisp, outlined TrueType characters and distinct per-type animations.

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace OpenFF.Client
{
	internal sealed class DamagePopups : DrawableGameComponent
	{
		public enum AnimStyle
		{
			DamageBounce,
			HealFloat,
			CriticalScaleBounce,
			MissDodge,
			HitsSlideIn,
			OriginalPop
		}

		private const float TextSpaceWidth = 800f;
		private const float TextSpaceHeight = 480f;
		private const int DamageTextSize = 14;

		/// <summary>The damage number's size by the Size setting: small, medium (14), large.</summary>
		/// <summary>The game's own popups' lift (480x320 units, up is negative) at these times (seconds after they appear), measured frame by frame from the game's own damage numbers and hit counts at 30 fps: a short rest, a jump up all at once, a hover, then back down to rest.</summary>
		private static readonly float[] PopTimes = { 0f, 0.04f, 0.067f, 0.1f, 0.133f, 0.167f, 0.2f, 0.233f, 0.267f, 0.3f, 0.333f, 0.367f, 0.4f };
		private static readonly float[] PopLift = { 0f, 0f, -5.8f, -22.9f, -22.9f, -23.8f, -26f, -26f, -25.1f, -23.1f, -23.1f, -17.1f, 0f };
		/// <summary>How long the game's own popups last.</summary>
		private const float OriginalPopLife = 0.70f;

		private static float OriginalPopOffset(float t)
		{
			for (int k = 1; k < PopTimes.Length; k++)
			{
				if (t < PopTimes[k])
				{
					float u = (t - PopTimes[k - 1]) / (PopTimes[k] - PopTimes[k - 1]);
					return PopLift[k - 1] + (PopLift[k] - PopLift[k - 1]) * u;
				}
			}
			return 0f;
		}

		private static int DamageSize() => Qol.S.DamagePopupSize <= 0 ? 11 : Qol.S.DamagePopupSize == 1 ? DamageTextSize : 18;

		// Timing (seconds) tuned for snappy FF3-NES / FF6 feel (no drift on disappear).
		private const float Stagger = 0.045f;
		private const float Hop1Duration = 0.26f;
		private const float Hop1Height = 28f;
		private const float Hop2Duration = 0.13f;
		private const float Hop2Height = 7f;
		private const float DamageHoldEnd = 0.78f;
		private const float HitTextHoldEnd = 0.56f;

		/// <summary>How long the game's own "N HITS" label stays (measured from its video at 15 fps: 9 frames), appearing at once and not moving.</summary>
		private const float OriginalHitsLife = 0.60f;

		/// <summary>How far below the target's damage number the "N HITS" label sits, in 480x320 units (the game's own: about 40 under the number at rest, as measured from its video).</summary>
		public const float HitsBelow = 16f;

		private sealed class Popup
		{
			public int Id;
			public string Text;
			public float[] Offsets480;
			public float X480;
			public float Y320;
			public byte R, G, B;
			public int TextSize;
			public AnimStyle Style;
			public float StaggerSec;
			public float Elapsed;
			public float TotalDuration;
			/// <summary>1 a weak point was hit (bounces higher), -1 the foe resisted (bounces low), 0 neither.</summary>
			public int Affinity;
		}

		// ---- weak points and resistances ----
		// The formulas note what each hit's element did to its target (NoteAffinity); the popup the hit makes takes it (ConsumeAffinity).
		private static readonly Dictionary<int, (int Value, long At)> _noted = new Dictionary<int, (int, long)>();
		private static int _pending;

		/// <summary>What the element of a hit did to the target: each factor is the game's own (2 weak, 1 normal, 0 resisted - half damage); a weapon's two factors multiply.</summary>
		public static void NoteAffinity(GlobalScope.btl.BaseBattleCharacter target, int a, int b = 1)
		{
			if (target == null || !Qol.S.WeaknessColours) return;
			float m = (a == 0 ? 0.5f : a) * (b == 0 ? 0.5f : b);
			_noted[target.battleCharacterId()] = (m > 1.01f ? 1 : m < 0.99f ? -1 : 0, Environment.TickCount64);
			Log.Write(LogChannel.General, "popups: element hit on " + target.battleCharacterId() + ": " + (m > 1.01f ? "weak" : m < 0.99f ? "resisted" : "normal"));
		}

		/// <summary>The popup about to be made for this target takes what was noted for it (a foe's only; a note older than twenty seconds is stale).</summary>
		public static void ConsumeAffinity(int targetId)
		{
			_pending = 0;
			if (!_noted.TryGetValue(targetId, out (int Value, long At) n)) { if (Qol.S.WeaknessColours) Log.Write(LogChannel.General, "popups: a number for " + targetId + " with no note"); return; }
			_noted.Remove(targetId);
			Log.Write(LogChannel.General, "popups: a number for " + targetId + " takes a note " + (Environment.TickCount64 - n.At) + " ms old");
			if (Environment.TickCount64 - n.At < 20000) _pending = n.Value;   // a spell calculates its damage when cast, the popup comes with its effect: seconds later
		}

		/// <summary>An action is over: any note left (a miss, a reflected spell, a number never made) is dropped, so it cannot colour the next one's.</summary>
		public static void ClearNotes() { _noted.Clear(); _pending = 0; }

		/// <summary>The party's own: whatever was noted for them is dropped (weak points are shown on foes).</summary>
		public static void DropAffinity(int targetId) { _noted.Remove(targetId); _pending = 0; }

		private static readonly List<Popup> Active = new List<Popup>();
		private static int _nextId = 1;

		private DamagePopups(Microsoft.Xna.Framework.Game game) : base(game)
		{
			DrawOrder = int.MaxValue - 5;
		}

		public static void Attach(Microsoft.Xna.Framework.Game game) => game.Components.Add(new DamagePopups(game));

		/// <summary>Spawns a damage (red-pink double-bounce) or heal (green staggered float) popup at 480x320 virtual coordinates.</summary>
		public static int Spawn(int value, float x480, float y320, bool isHeal)
		{
			int clamped = Math.Clamp(Math.Abs(value), 0, 9999);
			string text = clamped.ToString();
			bool still = !Qol.S.DamagePopupAnimated;   // "Original (upscaled)": all the digits together, as the game's own number moves
			int colour = Math.Clamp(Qol.S.DamagePopupColour, 0, 2);
			int mode = Qol.S.WeaknessMode;
			int found = isHeal || mode == 0 ? 0 : _pending;
			_pending = 0;
			int affinity = mode == 1 || mode == 2 ? found : 0;   // the colour (modes 1 and 2)
			int bounce = mode == 1 || mode == 3 ? found : 0;     // the bounce (modes 1 and 3)
			byte ng = colour == 0 ? (byte)112 : colour == 1 ? (byte)255 : (byte)214;
			byte nb = colour == 0 ? (byte)122 : colour == 1 ? (byte)255 : (byte)92;
			return SpawnText(
				text,
				x480,
				y320,
				isHeal ? (byte)96 : affinity > 0 ? (byte)255 : affinity < 0 ? (byte)125 : (byte)255,
				isHeal ? (byte)255 : affinity > 0 ? (byte)150 : affinity < 0 ? (byte)165 : ng,
				isHeal ? (byte)132 : affinity > 0 ? (byte)30 : affinity < 0 ? (byte)230 : nb,
				isHeal ? AnimStyle.HealFloat : AnimStyle.DamageBounce,
				DamageSize(),
				still ? 0f : Stagger,
				still ? 0.74f : DamageHoldEnd,
				extraTracking480: 1.2f,
				centerX: true,
				affinity: bounce);
		}

		/// <summary>Spawns a styled text popup (MISS, CRITICAL!, N HITS) at 480x320 virtual coordinates.</summary>
		public static int SpawnText(
			string text,
			float x480,
			float y320,
			byte r,
			byte g,
			byte b,
			AnimStyle style,
			int textSize = 16,
			float staggerSec = 0.025f,
			float holdEnd = HitTextHoldEnd,
			float extraTracking480 = 1.0f,
			bool centerX = false,
			int affinity = 0)
		{
			if (string.IsNullOrEmpty(text)) return 0;
			if (!Qol.S.DamagePopupAnimated)
			{
				// "Original (upscaled)": all the characters together, for as long as the game's own popups last.
				staggerSec = 0f;
				holdEnd = style == AnimStyle.HitsSlideIn ? OriginalHitsLife : OriginalPopLife;
			}

			// Measure each glyph proportionally so wide letters (M, W, H) never overlap narrow ones (I, 1).
			float[] offsets = new float[text.Length];
			float cursor = 0f;
			for (int i = 0; i < text.Length; i++)
			{
				offsets[i] = cursor;
				string ch = text.Substring(i, 1);
				float w800 = ch == " " ? textSize * 0.45f : TrueTypeText.Width(ch, textSize);
				if (w800 <= 0f) w800 = textSize * 0.6f;
				cursor += (w800 / TextSpaceWidth * 480f) + extraTracking480;
			}
			float totalWidth480 = MathF.Max(0f, cursor - extraTracking480);

			int id = _nextId++;
			Active.Add(new Popup
			{
				Id = id,
				Text = text,
				Offsets480 = offsets,
				X480 = centerX ? x480 - totalWidth480 * 0.5f : x480,
				Y320 = y320,
				R = r,
				G = g,
				B = b,
				TextSize = textSize,
				Style = style,
				StaggerSec = staggerSec,
				Elapsed = 0f,
				TotalDuration = holdEnd + (text.Length - 1) * staggerSec,
				Affinity = affinity
			});
			return id;
		}

		public static bool IsAlive(int id)
		{
			if (id <= 0) return false;
			for (int i = 0; i < Active.Count; i++)
			{
				if (Active[i].Id == id) return true;
			}
			return false;
		}

		public static void Cancel(int id)
		{
			if (id <= 0) return;
			for (int i = Active.Count - 1; i >= 0; i--)
			{
				if (Active[i].Id == id) Active.RemoveAt(i);
			}
		}

		private static bool InBattle()
		{
			try { return (GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getCurrentPart() == GlobalScope.GAMEPART.GAMEPART_BATTLE; }
			catch (Exception) { return false; }
		}

		public override void Update(Microsoft.Xna.Framework.GameTime gameTime)
		{
			if (Active.Count == 0) return;
			if (!Qol.BouncyDamagePopups || GameProfile.IsFf4 || !InBattle())
			{
				Active.Clear();
				return;
			}
			if (PauseMenu.HoldsGame) return;

			float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
			if (dt <= 0f || dt > 0.1f) dt = 1f / 60f;
			for (int i = Active.Count - 1; i >= 0; i--)
			{
				Active[i].Elapsed += dt;
				if (Active[i].Elapsed >= Active[i].TotalDuration)
				{
					Active.RemoveAt(i);
				}
			}
		}

		public override void Draw(Microsoft.Xna.Framework.GameTime gameTime)
		{
			if (Active.Count == 0 || RenderTest.Active || GameProfile.IsFf4 || !TrueTypeText.Enabled) return;
			if (!(GlobalScope.m_Graphics is GlobalScope.Graphics graphics)) return;

			graphics.SetImageOrigin(0f, 0f);
			graphics.SetImageRotation(0f);
			graphics.SetImageScale(1f, 1f);
			graphics.DrawStringStart();
			int shadow = Math.Clamp(Qol.S.DamagePopupShadow, 0, 3);
			bool animated = Qol.S.DamagePopupAnimated;

			for (int p = 0; p < Active.Count; p++)
			{
				Popup pop = Active[p];

				for (int i = 0; i < pop.Text.Length; i++)
				{
					char c = pop.Text[i];
					if (c == ' ') continue;

					float t = pop.Style == AnimStyle.HitsSlideIn || !animated
						? pop.Elapsed
						: pop.Elapsed - i * pop.StaggerSec;
					if (t < 0f) continue;

					float dx = 0f;
					float dy = 0f;
					int drawSize = pop.TextSize;
					// A weak point bounces higher and snappier, a resisted hit low; the number's size stays.
					float hopMul = pop.Affinity > 0 ? 1.6f : pop.Affinity < 0 ? 0.45f : 1f;
					float hop1Duration = pop.Affinity > 0 ? Hop1Duration * 0.85f : Hop1Duration;

					// Still popups ("Original (upscaled)") all move as the game's own do.
					// The hit count just appears, where the game's own does: it never lifts, whatever the style.
					switch (pop.Style == AnimStyle.HitsSlideIn ? AnimStyle.HitsSlideIn : animated ? pop.Style : AnimStyle.OriginalPop)
					{
						case AnimStyle.DamageBounce:
							if (t < hop1Duration)
							{
								float u = t / hop1Duration;
								dy = -Hop1Height * hopMul * MathF.Sin(MathF.PI * u);
							}
							else if (t < hop1Duration + Hop2Duration)
							{
								float u = (t - hop1Duration) / Hop2Duration;
								dy = -Hop2Height * hopMul * MathF.Sin(MathF.PI * u);
							}
							break;

						case AnimStyle.HealFloat:
						{
							float u = Math.Clamp(t / 0.45f, 0f, 1f);
							float ease = 1f - MathF.Pow(1f - u, 3f);
							dy = -16f * ease;
							break;
						}

						case AnimStyle.CriticalScaleBounce:
							if (t < 0.11f)
							{
								float u = t / 0.11f;
								float wave = MathF.Sin(MathF.PI * u);
								drawSize = (int)MathF.Round(pop.TextSize * (1f + 0.95f * wave));
							}
							break;

						case AnimStyle.MissDodge:
						{
							float u = Math.Clamp(t / 0.20f, 0f, 1f);
							float ease = 1f - MathF.Pow(1f - u, 3f);
							dx = -14f * (1f - ease);
							break;
						}

						case AnimStyle.OriginalPop:
							dy = OriginalPopOffset(t) * hopMul;
							break;

						case AnimStyle.HitsSlideIn:
							break;
					}

					float sizeDeltaY = (drawSize - pop.TextSize) * 0.35f;
					float tx = (pop.X480 + pop.Offsets480[i] + dx) / 480f * TextSpaceWidth;
					float ty = (pop.Y320 + dy - 12f) / 320f * TextSpaceHeight - sizeDeltaY;
					string ch = c.ToString();

					// Dark outline and drop shadow by the Shadow setting (Heavy is the retro look; Off draws none).
					if (shadow > 0)
					{
						float o = shadow >= 3 ? 1.5f : shadow == 2 ? 0.8f : 0f;
						float sx = shadow >= 3 ? 2f : shadow == 2 ? 1.2f : 1f;
						float sy = shadow >= 3 ? 2.5f : shadow == 2 ? 1.5f : 1.2f;
						byte a = (byte)(shadow >= 3 ? 235 : shadow == 2 ? 210 : 170);
						graphics.SetColor(10, 12, 22, a);
						graphics.DrawString(ch, tx + sx, ty + sy, drawSize);
						if (o > 0f)
						{
							graphics.DrawString(ch, tx - o, ty, drawSize);
							graphics.DrawString(ch, tx + o, ty, drawSize);
							graphics.DrawString(ch, tx, ty - o, drawSize);
							graphics.DrawString(ch, tx, ty + o, drawSize);
						}
					}

					// Main character fill.
					graphics.SetColor(pop.R, pop.G, pop.B, 255);
					graphics.DrawString(ch, tx, ty, drawSize);
				}
			}

			graphics.DrawStringEnd();
		}
	}
}
