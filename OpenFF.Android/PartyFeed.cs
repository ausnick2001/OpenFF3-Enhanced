// What the second screen shows when no dungeon map is up: the party's status. The game thread reads the party a few times a
// second (name, job, levels, HP, spell charges, ailments) and hands a small snapshot to the window, which draws it.
using System;
using System.Collections.Generic;
using System.Text;

namespace OpenFF.Client
{
	using Game = Microsoft.Xna.Framework.Game;
	using GameTime = Microsoft.Xna.Framework.GameTime;

	internal sealed class PartyFeed : Microsoft.Xna.Framework.GameComponent
	{
		private int _tick;
		private string _last = "";

		private PartyFeed(Game game) : base(game) { }

		public static void Attach(Game game) => game.Components.Add(new PartyFeed(game));

		public override void Update(GameTime gameTime)
		{
			if (!DualScreenSpike.Active) return;
			try { SecondScreenTouch.Tick(); } catch (Exception) { }   // the battle menus' taps, as pad presses
			try { SecondScreenButtons.Tick(); } catch (Exception) { }   // the second screen's buttons: taps taken on the game thread
			try { WorldMapFeed.Tick(); } catch (Exception) { }   // the overworld map for the bottom screen, when the Map button asked for it
			if (++_tick % 10 != 0) return;
			try
			{
				if ((GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getCurrentPart() != GlobalScope.GAMEPART.GAMEPART_WORLD) return;
				GlobalScope.wld.CBaseSystem sys = GlobalScope.wld.CBaseSystem.Current;
				if (sys == null || sys.IsTitle() || sys.IsBattle()) return;
				List<DualScreenSpike.PartyCard> cards = new List<DualScreenSpike.PartyCard>();
				StringBuilder key = new StringBuilder();
				for (byte i = 0; i < 4; i++)
				{
					GlobalScope.pl.Player p = GlobalScope.pl.PlayerParty.instance().player(i);
					if (p == null || !p.isEnable()) continue;
					DualScreenSpike.PartyCard card = Describe(p);
					cards.Add(card);
					key.Append(card.Name).Append('|').Append(card.Job).Append('|').Append(card.Level).Append('|').Append(card.JobLevel).Append('|').Append(card.Hp).Append('/').Append(card.MaxHp).Append(card.BarColor).Append(card.NumberColor).Append('|');
					for (int m = 0; m < 8; m++) key.Append(card.Mp[m]).Append(',').Append(card.MaxMp[m]).Append(';');
					key.Append(string.Join(",", card.Status)).Append('#');
				}
				string now = key.ToString();
				DualScreenSpike.ShowParty(cards.ToArray(), now != _last);
				_last = now;
			}
			catch (Exception) { }   // the second screen's trouble is never the game's
		}

		/// <summary>The game's 5-bit colour value as 8 bits.</summary>
		private static int Eight(int five) => (five * 255 + 15) / 31;

		internal static DualScreenSpike.PartyCard Describe(GlobalScope.pl.Player p)
		{
			DualScreenSpike.PartyCard c = new DualScreenSpike.PartyCard { Name = p.name() ?? "" };
			try { c.Level = p.level().get(); } catch (Exception) { }
			try { c.Hp = p.hp().getNow(); c.MaxHp = p.hp().getLimit(); } catch (Exception) { }
			// The colours of the battle party panel's health bars (Battle menus > Health bars > Colour scheme): the scheme's deep green at full health, its lighter green while well, amber at half or less, red at a quarter or less.
			try
			{
				float f = c.MaxHp > 0 ? c.Hp / (float)c.MaxHp : 0f;
				int[] five = f <= HealthBars.RedAt ? new[] { 29, 9, 7 } : f <= HealthBars.AmberAt ? new[] { 30, 25, 8 } : (c.Hp >= c.MaxHp ? HealthBars.FullColour : HealthBars.WellColour);
				c.BarColor = unchecked((int)0xFF000000) | (Eight(five[0]) << 16) | (Eight(five[1]) << 8) | Eight(five[2]);
				// The numbers: white while well, yellow at half or less, red at a quarter or less - when the party panel's bars are on, as the panel's are.
				c.NumberColor = HealthBars.Mode == HealthBars.Off || f > HealthBars.AmberAt ? unchecked((int)0xFFFFFFFF) : f > HealthBars.RedAt ? unchecked((int)0xFFFFE05A) : unchecked((int)0xFFFF5A50);
			}
			catch (Exception) { c.BarColor = unchecked((int)0xFF5AD26E); c.NumberColor = unchecked((int)0xFFFFFFFF); }
			try
			{
				for (int level = 0; level < 8; level++) { c.Mp[level] = p.mp(level).getNow(); c.MaxMp[level] = p.mp(level).getLimit(); }
			}
			catch (Exception) { }
			try
			{
				int held = ProgressionLayer.HeldJob(p);
				c.Job = ProgressionLayer.JobName(held);
				c.JobLevel = ProgressionLayer.IsMastery(p.playerId()) ? ProgressionLayer.JobLevel(p.playerId(), held) : p.jobManager().nowJobParameter().skill().skillLevel().get();
			}
			catch (Exception) { }
			List<string> status = new List<string>();
			try
			{
				GlobalScope.ys.Condition k = p.condition();
				if (k.isDeath()) { status.Add("KO"); c.Dead = true; }
				if (k.isStone()) status.Add("Petrify");
				if (k.isParalysis()) status.Add("Paralyze");
				if (k.isSleep()) status.Add("Sleep");
				if (k.isConfusion()) status.Add("Confuse");
				if (k.isSilence()) status.Add("Silence");
				if (k.isDarkness()) status.Add("Blind");
				if (k.isPoison()) status.Add("Poison");
				if (k.isFrog()) status.Add("Toad");
				if (k.isLilliput()) status.Add("Mini");
			}
			catch (Exception) { }
			c.Status = status.ToArray();
			return c;
		}
	}
}
