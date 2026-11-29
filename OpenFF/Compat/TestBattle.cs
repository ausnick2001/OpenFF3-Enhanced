// --test-battle (FF3): once the world is up, four Freelancers and a boss fight started straight away - for trying a battle
// (the Djinn's: weak to ice, two turns) without playing to it. --spell=<name|id>[,...] teaches every hero those spells first.
// A test's switches: run them with --save-dir on a throwaway folder.

using System;
using System.Collections.Generic;

namespace OpenFF.Client
{
	internal static class TestBattle
	{
		private const int DjinnParty = 4;      // the Djinn's: event_monster_party_table.bbd party 4 (d03_03: setBattleType(2), bootEventBattle(4, 9))
		private const int DjinnMap = 9;
		private const int PhoenixDown = 5010;   // item_parameter.pak: 5001 Potion ... 5010 Phoenix Down

		private static bool _prepared;
		private static bool _started;
		private static int _wait;
		private static int _hold;     // frames the boss type is held after the start: the world's own encounter code sets the normal one back

		private static readonly Dictionary<string, int> SpellNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
		{
			{ "fire", 4101 }, { "blizzard", 4102 }, { "sleep", 4103 }
		};

		public static void Update()
		{
			if (GameProfile.IsFf4) return;
			if (_hold > 0)
			{
				_hold--;
				try { GlobalScope.btl.OutsideToBattle.getInstance().setBattleType(GlobalScope.btl.BATTLE_TYPE.BOSS_BATTLE); } catch (Exception) { }
				return;
			}
			if (_started) return;
			string battle = Options.Get("test-battle");
			string spells = Options.Get("spell");
			if (battle == null && spells == null) return;
			try
			{
				if (!EngineApi.InWorld) return;
				GlobalScope.pl.PlayerParty party = GlobalScope.pl.PlayerParty.instance();
				if (party.player(0) == null || !party.player(0).isEnable()) return;

				// The new game is still settling when the world first comes up and sets its heroes up again after: so the
				// heroes' job and spells are put right every few frames until the fight starts, and once more at the start.
				if (!_prepared)
				{
					_prepared = true;
					_wait = 150;   // five seconds of the world being up
					if (battle == null && spells == null) _started = true;
				}
				if (_wait % 10 == 0 || _wait <= 0) Prepare(party, battle != null, spells);
				if (battle == null) { if (_wait-- <= 0) _started = true; return; }
				if (_wait-- > 0) return;
				_started = true;
				_hold = 240;

				int partyId = DjinnParty, map = DjinnMap;
				// A bare --test-battle reads as "1" (a switch with no value): the default fight, not party 1.
				string[] bits = (battle == "1" || battle.Equals("true", StringComparison.OrdinalIgnoreCase)) ? new string[0] : battle.Split(':');
				if (bits.Length > 0 && int.TryParse(bits[0], out int p)) partyId = p;
				if (bits.Length > 1 && int.TryParse(bits[1], out int m)) map = m;
				party.addItem(PhoenixDown, 10);   // ten, to try revives
				Log.Write(LogChannel.General, "test: --test-battle: ten Phoenix Downs in the bag");
				GlobalScope.btl.OutsideToBattle.getInstance().initializeMonster().setMonsterPartyId((short)partyId);
				GlobalScope.btl.OutsideToBattle.getInstance().setBattleType(GlobalScope.btl.BATTLE_TYPE.BOSS_BATTLE);
				GlobalScope.btl.OutsideToBattle.getInstance().initializeBattleMap().setBattleMapId((byte)Math.Max(1, Math.Min(43, map)));
				GlobalScope.wld.CBaseSystem.setBattle(b: true);
				Log.Write(LogChannel.General, "test: --test-battle: boss battle, monster party " + partyId + " on battle map " + map);
			}
			catch (Exception ex)
			{
				_started = true;
				Log.Write(LogChannel.General, "test: --test-battle: " + ex.Message);
			}
		}

		private static void Prepare(GlobalScope.pl.PlayerParty party, bool fight, string spells)
		{
			if (fight)
			{
				for (byte id = 0; id < 4; id++)
				{
					if (party.player(id) == null || !party.player(id).isEnable()) party.addPlayer(id);
					GlobalScope.pl.Player hero = party.player(id);
					if (hero == null || !hero.isEnable()) continue;
					if (hero.jobManager().nowJob() != (int)GlobalScope.pl.JOB_TYPE.SUPPINN) hero.changeJob(GlobalScope.pl.JOB_TYPE.SUPPINN);   // the Freelancer
				}
			}
			foreach (string word in (spells ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
			{
				string w = word.Trim();
				if (!SpellNames.TryGetValue(w, out int spell) && !int.TryParse(w, out spell)) { if (_warned.Add(w)) Log.Write(LogChannel.General, "test: --spell " + w + ": no such spell (fire, blizzard, sleep, or an id)"); continue; }
				GlobalScope.itm.MagicParameter mp = GlobalScope.itm.ItemManager.instance().magicParameter((short)spell);
				for (int hero = 0; hero < 4; hero++)
				{
					GlobalScope.pl.Player player = party.player((byte)hero);
					if (player == null || !player.isEnable() || mp == null) continue;
					if (!Knows(player, spell))
					{
						bool ok = OpenFF.Game.Party != null && OpenFF.Game.Party.LearnSpell(hero, spell);
						Log.Write(LogChannel.General, "test: --spell " + spell + ": hero " + hero + (ok ? " learns it" : " refused (no slot, or no such spell)"));
					}
					// A hero with no MP in the spell's class cannot cast it: filled to nine.
					GlobalScope.ys.MPoint<int> points = player.mp(mp.magicClass());
					if (points.getLimit() < 9) { points.setLimit(9); points.maxNow(); Log.Write(LogChannel.General, "test: --spell: hero " + hero + " given MP " + points.getLimit() + " in class " + mp.magicClass()); }
				}
			}
		}

		private static readonly HashSet<string> _warned = new HashSet<string>();

		private static bool Knows(GlobalScope.pl.Player player, int spell)
		{
			for (int level = 0; level < 8; level++)
			{
				GlobalScope.pl.EquipmentMagic slots = player.equipParameter().equipMagic((GlobalScope.pl.MAGIC_LEVEL)level);
				for (int i = 0; i < GlobalScope.pl.MAGIC_ONCE_LEVEL_EQUIP_MAX; i++) if (slots.magicId(i) == spell) return true;
			}
			return false;
		}
	}
}
