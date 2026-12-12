// What the second screen's battle layout needs from the game while a hero chooses a command: which menu is open, who is choosing,
// the command list (its rows, the one the cursor is on, which are greyed) and the party. Read on the game thread a few times a second;
// a menu this layout does not draw yet sends nothing, and the window shows the picture of the game's own menu instead.
using System;
using System.Collections.Generic;
using System.Text;

namespace OpenFF.Client
{
	using Game = Microsoft.Xna.Framework.Game;
	using GameTime = Microsoft.Xna.Framework.GameTime;

	internal sealed class BattleFeed : Microsoft.Xna.Framework.GameComponent
	{
		private int _tick;
		private bool _wasBattle;
		private long _battleSince;
		private GlobalScope.btl.BattleSetupPlayer _stale;   // the last battle's, which Current keeps showing until the next battle makes its own
		private static long _encounterAt;

		/// <summary>An encounter has begun (the game says so as the party is stopped): the second screen goes black until the battle's own menus are there.</summary>
		public static void EncounterStarted() { _encounterAt = Environment.TickCount64; }
		private string _last = "";

		private BattleFeed(Game game) : base(game) { }

		public static void Attach(Game game) => game.Components.Add(new BattleFeed(game));

		public override void Update(GameTime gameTime)
		{
			if (!DualScreenSpike.Active || ++_tick % 2 != 0) return;
			try
			{
				if ((GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getCurrentPart() != GlobalScope.GAMEPART.GAMEPART_BATTLE)
				{
					if (_wasBattle) { _wasBattle = false; _stale = GlobalScope.btl.BattleSetupPlayer.Current; }
					_last = "";
					SecondScreenTouch.Seen(-1, -1, false);
					bool toBattle = false;
					try { toBattle = (GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getNextPart() == GlobalScope.GAMEPART.GAMEPART_BATTLE; } catch (Exception) { }
					DualScreenSpike.ShowBlackout(toBattle || (_encounterAt > 0 && Environment.TickCount64 - _encounterAt < 9000));
					return;
				}
				if (!_wasBattle) _battleSince = Environment.TickCount64;
				_wasBattle = true;
				_encounterAt = 0;
				GlobalScope.btl.BattleSetupPlayer setup = GlobalScope.btl.BattleSetupPlayer.Current;
				if (setup == _stale) setup = null;
				if (setup == null) { DualScreenSpike.ShowBlackout(true); return; }   // the battle is still being set up
				DualScreenSpike.BattleScreen screen = null;
				if (setup != null && setup.SecondScreenState == GlobalScope.btl.BattleSetupPlayer.PLAYER_STATE.SELECT_COMMANDS
					&& setup.SecondScreenCommandState == GlobalScope.btl.BattleSetupPlayer.COMMAND_STATE.SELECT_COMMAND)
				{
					GlobalScope.btl.BattleCommandWindow win = setup.SecondScreenCommandWindow;
					GlobalScope.menu.CommandWindow list = win?.commandWindow();
					if (win != null && win.isCreated() && list != null && list.isShowCommand()) screen = Commands(setup, list);
					else screen = Pending(setup, 0);   // the list is on its way: the layout is there already, its buttons empty
				}
				if (screen == null && setup != null && setup.SecondScreenState == GlobalScope.btl.BattleSetupPlayer.PLAYER_STATE.SELECT_COMMANDS
					&& setup.SecondScreenCommandState == GlobalScope.btl.BattleSetupPlayer.COMMAND_STATE.SELECT_MAGIC
					&& setup.SecondScreenWindowState == GlobalScope.btl.BattleSetupPlayer.WINDOW_STATE.WINDOW_CREATE) screen = Magic(setup);
				else if (screen == null && setup != null && setup.SecondScreenState == GlobalScope.btl.BattleSetupPlayer.PLAYER_STATE.SELECT_COMMANDS
					&& setup.SecondScreenCommandState == GlobalScope.btl.BattleSetupPlayer.COMMAND_STATE.SELECT_MAGIC) screen = Pending(setup, 1);
				else if (screen == null && setup != null && setup.SecondScreenState == GlobalScope.btl.BattleSetupPlayer.PLAYER_STATE.SELECT_COMMANDS
					&& setup.SecondScreenCommandState == GlobalScope.btl.BattleSetupPlayer.COMMAND_STATE.SELECT_ITEM)
				{
					// The Item, Throw and Equipment commands: their lists and hands.
					int cmd = CommandId(setup);
					if (setup.SecondScreenWindowState == GlobalScope.btl.BattleSetupPlayer.WINDOW_STATE.WINDOW_CREATE)
					{
						try { screen = ItemFamily(setup, cmd); } catch (Exception) { screen = null; }
					}
					if (screen == null) screen = Pending(setup, cmd == 47 ? 3 : 2);
				}
				if (screen == null)
				{
					GlobalScope.btl.BattleSetupPlayer.PLAYER_STATE st = setup.SecondScreenState;
					if (st == GlobalScope.btl.BattleSetupPlayer.PLAYER_STATE.MOVE_FRONT || st == GlobalScope.btl.BattleSetupPlayer.PLAYER_STATE.CREATE_COMMANDS
						|| st == GlobalScope.btl.BattleSetupPlayer.PLAYER_STATE.IS_OPENED_COMMANDS)
					{
						// A hero has stepped forward and the command window is being made: the boxes appear, empty.
						screen = Pending(setup, 0);
					}
					else if (st == GlobalScope.btl.BattleSetupPlayer.PLAYER_STATE.SELECT_COMMANDS)
					{
						// Choosing a target: enemies or allies. (A song's target, if any, stays the game's own picture.)
						if (setup.SecondScreenCommandState == GlobalScope.btl.BattleSetupPlayer.COMMAND_STATE.SELECT_ENEMY || setup.SecondScreenCommandState == GlobalScope.btl.BattleSetupPlayer.COMMAND_STATE.SELECT_PLAYER)
						{
							try { screen = Target(setup); } catch (Exception) { screen = null; }
						}
					}
					else
					{
						// Between turns: the party alone, unless the game is saying something (what was won, and so on), which is shown as the game draws it.
						string said = null;
						try { said = GlobalScope.btl.Battle2DManager.instance().helpWindow().currentText(); } catch (Exception) { }
						screen = Pending(setup, 0, true);
						if (!string.IsNullOrEmpty(said) && !AutoBattle.Ending)   // the spoils are on the top screen's help bar (BattleMirror.InPanels)
						{
							// The game is saying something (the spoils, "Can't escape!"): its words in the help box at the top, as in any other menu, with the party below.
							screen.Help = said;
							screen.Key += "|" + said;
						}
					}
				}
				if (screen == null && Environment.TickCount64 - _battleSince < 2500) { DualScreenSpike.ShowBlackout(true); return; }   // the battle's opening: never the game's own picture
				if (!DualScreenSpike.HasIconSheet)
				{
					byte[] sheet = GameArchive.Read("icon_8dot.NCGR") ?? GameArchive.Read("files/icon_8dot.NCGR");
					if (sheet != null && sheet.Length > 8 && sheet[1] == (byte)'P' && sheet[2] == (byte)'N' && sheet[3] == (byte)'G') DualScreenSpike.SetIconSheet(sheet);
				}
				DualScreenSpike.ShowBlackout(false);
				OpenFF.Client.BattleMirror.ListTop = screen != null && screen.Kind == 3 ? 0.30f : screen != null && screen.Kind == 4 ? 0.40f : 0.62f;
				OpenFF.Client.BattleMirror.ListOpen = screen != null && screen.Kind >= 1 && screen.Kind != 5;   // the target screen has no list over the field: the heroes' hands stand there
				{
					// For the taps on the second screen: the menu open and where the game's cursor is in it.
					int cur = -1; bool allNow = false;
					if (screen != null && screen.Kind == 0) cur = screen.Selected;
					else if (screen != null && screen.Kind == 5 && screen.TargetPicked != null)
					{
						allNow = screen.TargetAll;
						int picked = -1, count = 0;
						for (int i = 0; i < screen.TargetPicked.Length; i++) if (screen.TargetPicked[i]) { picked = i; count++; }
						cur = !allNow && count == 1 ? picked : -1;
					}
					SecondScreenTouch.Seen(screen == null ? -1 : screen.Kind, cur, allNow);
				}
				string key = screen == null ? "" : screen.Key;
				DualScreenSpike.ShowBattleScreen(screen, key != _last);
				_last = key;
			}
			catch (Exception) { }   // the second screen's trouble is never the game's
		}

		private static int CommandId(GlobalScope.btl.BattleSetupPlayer setup)
		{
			try
			{
				GlobalScope.pl.Command c = GlobalScope.pl.PlayerParty.instance().player((byte)setup.SecondScreenPlayer).jobManager().command();
				return c.commandId(c.nowCommand());
			}
			catch (Exception) { return -1; }
		}

		private const int ItemRows = 14;    // the item and throw lists: two to a row, seven rows
		private const int EquipRows = 8;    // the equipment list: two to a row, four rows

		private static DualScreenSpike.BattleScreen ItemFamily(GlobalScope.btl.BattleSetupPlayer setup, int cmd)
		{
			GlobalScope.menu.MenuBattleItem mi = GlobalScope.menu.MenuBattleItem.getSingleton();
			if (cmd == 47) return Equip(setup, mi);
			if (cmd == 40) return Items(setup, 5);
			if (mi.usingItemType() == GlobalScope.menu.MenuBattleItem.USING_ITEM_TYPE.U_LOCAL_WEAPON) return Hands(setup, mi);
			return Items(setup, 11);
		}

		private static string ItemName(int id)
		{
			GlobalScope.itm.ItemBaseParameter p = GlobalScope.itm.ItemManager.instance().itemParameter((short)id);
			return p == null ? "" : (GlobalScope.dgs.msg.CMessageSys.getInstance().Main().getMessage((uint)p.nameId()) ?? "");
		}

		private static void Seal(DualScreenSpike.BattleScreen s, string tag)
		{
			try { s.Help = GlobalScope.btl.Battle2DManager.instance().helpWindow().currentText(); } catch (Exception) { }
			StringBuilder key = new StringBuilder(tag).Append('|');
			key.Append(s.Help).Append('|').Append(s.ItemSel).Append('|').Append(s.ItemFirst).Append('|').Append(s.ItemTotal).Append('|').Append(s.Acting).Append('|');
			key.Append(s.HandSel).Append(s.HandChosen).Append(s.Atk).Append(s.Def).Append(s.NextAtk).Append(s.NextDef).Append(s.AtkArrow).Append(s.DefArrow).Append('|');
			for (int i = 0; i < s.ItemNames.Length; i++) key.Append(s.ItemNames[i]).Append(s.ItemCounts[i]).Append(i < s.ItemDim.Length && s.ItemDim[i] ? "d" : "").Append(',');
			for (int i = 0; i < 2; i++) key.Append(s.Hands[i]).Append(s.HandCounts[i]).Append(s.HandDim[i] ? "d" : "").Append(',');
			foreach (DualScreenSpike.PartyCard c in s.Party) key.Append(c.Name).Append(c.Hp).Append('/').Append(c.MaxHp).Append(c.BarColor).Append(';');
			s.Key = key.ToString();
		}

		/// <summary>The list of the Item command (pattern 11) or the Throw command (5): as the game lists them, in its order, the page the hand is on, what can't be used greyed.</summary>
		private static DualScreenSpike.BattleScreen Items(GlobalScope.btl.BattleSetupPlayer setup, int pattern)
		{
			if (GlobalScope.menu.MenuManager.getSingleton().GetItemListPatern() != pattern) return null;
			if (!GlobalScope.menu.MBItemWindow.SecondScreenItems(pattern, out int[] ids, out int[] counts)) return null;
			DualScreenSpike.BattleScreen s = Pending(setup, 2);
			bool throwing = pattern == 5;
			int hand = -1;
			try
			{
				GlobalScope.menu.Medget focus = GlobalScope.menu.MenuManager.getSingleton().getFocuseMedget();
				if (focus != null) hand = (int)focus.work();
			}
			catch (Exception) { }
			if (hand < 0 || hand >= 384) hand = -1;
			int first = hand >= 0 ? hand / ItemRows * ItemRows : 0;
			s.Noun = throwing ? "weapons" : "items";
			s.ItemTotal = ids.Length; s.ItemFirst = first; s.ItemSel = hand >= 0 ? hand - first : -1;
			s.ItemNames = new string[ItemRows]; s.ItemCounts = new int[ItemRows]; s.ItemDim = new bool[ItemRows]; s.ItemIcons = new int[ItemRows];
			for (int i = 0; i < ItemRows; i++)
			{
				s.ItemIcons[i] = -1;
				s.ItemNames[i] = "";
				int n = first + i;
				if (n >= ids.Length) continue;
				s.ItemNames[i] = ItemName(ids[n]);
				s.ItemIcons[i] = GlobalScope.menu.MBItemWindow.SecondScreenIcon(ids[n]);
				s.ItemCounts[i] = counts[n];
				s.ItemDim[i] = !setup.SecondScreenUsable(ids[n], throwing);
			}
			Seal(s, "I" + pattern);
			return s;
		}

		private static void FillHands(DualScreenSpike.BattleScreen s, GlobalScope.pl.Player p, Func<int, bool> dimmed)
		{
			GlobalScope.pl.HAND_TYPE[] hs = { GlobalScope.pl.HAND_TYPE.RIGHT_HAND, GlobalScope.pl.HAND_TYPE.LEFT_HAND };
			for (int i = 0; i < 2; i++)
			{
				var e = p.equipParameter().equipHand(hs[i]);
				int id = e.itemId();
				if (id > 0)
				{
					s.Hands[i] = ItemName(id);
					s.HandIcons[i] = GlobalScope.menu.MBItemWindow.SecondScreenIcon(id);
					s.HandCounts[i] = id == 1000 ? 0 : e.equipNumber().get();
					s.HandDim[i] = dimmed != null && dimmed(id);
				}
				else { s.Hands[i] = "Empty"; s.HandCounts[i] = 0; s.HandDim[i] = true; s.HandIcons[i] = -1; }
			}
		}

		/// <summary>The weapons in the hands, reached from the item list (to use their own effect).</summary>
		private static DualScreenSpike.BattleScreen Hands(GlobalScope.btl.BattleSetupPlayer setup, GlobalScope.menu.MenuBattleItem mi)
		{
			DualScreenSpike.BattleScreen s = Pending(setup, 4);
			FillHands(s, GlobalScope.pl.PlayerParty.instance().player((byte)setup.SecondScreenPlayer), id => !setup.SecondScreenUsable(id, false));
			s.HandSel = mi.SecondScreenHand();
			Seal(s, "H");
			return s;
		}

		private static void Stats(GlobalScope.pl.Player p, out int atk, out int def)
		{
			atk = p.handAttack(GlobalScope.pl.HAND_TYPE.RIGHT_HAND).aggressivity().get() + p.handAttack(GlobalScope.pl.HAND_TYPE.LEFT_HAND).aggressivity().get();
			def = p.physicsDefense().phylacticPower().get();
			if (p.condition().isFrog() || p.condition().isLilliput())
			{
				if (atk > 0) atk = 1;
				if (def > 0) def = 1;
			}
		}

		/// <summary>The Equipment command: the two hands, what the hero hits and guards with, and (once a hand is chosen) the weapons and armour that can take its place.</summary>
		private static DualScreenSpike.BattleScreen Equip(GlobalScope.btl.BattleSetupPlayer setup, GlobalScope.menu.MenuBattleItem mi)
		{
			DualScreenSpike.BattleScreen s = Pending(setup, 3);
			GlobalScope.pl.Player p = GlobalScope.pl.PlayerParty.instance().player((byte)GlobalScope.menu.MenuManager.getSingleton().GetTargetCharNo());
			bool choosing = mi.localType() == GlobalScope.menu.MenuBattleItem.ITEM_SELECT_STATE.W_LOCAL_DECIDE;
			int chosen = mi.SecondScreenChosenHand() != 0 ? 1 : 0;
			FillHands(s, p, null);
			for (int i = 0; i < 2; i++) s.HandDim[i] = false;
			Stats(p, out int atk, out int def);
			s.Atk = atk.ToString(); s.Def = def.ToString();
			if (choosing)
			{
				s.HandSel = mi.SecondScreenChosenHand();
				s.HandChosen = 1;
				s.NextAtk = GlobalScope.menu.MBBattleEquip.SecondNextAttack ?? s.Atk;
				s.NextDef = GlobalScope.menu.MBBattleEquip.SecondNextDefense ?? s.Def;
				s.AtkArrow = GlobalScope.menu.MBBattleEquip.SecondAttackArrow;
				s.DefArrow = GlobalScope.menu.MBBattleEquip.SecondDefenseArrow;
			}
			else
			{
				s.HandSel = mi.SecondScreenHand();
				s.NextAtk = s.Atk; s.NextDef = s.Def;
			}
			if (GlobalScope.menu.MBItemWindow.SecondScreenItems(3, out int[] ids, out int[] counts))
			{
				int hand = -1;
				if (choosing)
				{
					try { GlobalScope.menu.Medget focus = GlobalScope.menu.MenuManager.getSingleton().getFocuseMedget(); if (focus != null) hand = (int)focus.work(); } catch (Exception) { }
					if (hand < 0 || hand >= 384) hand = -1;
				}
				int first = hand >= 0 ? hand / EquipRows * EquipRows : 0;
				s.Noun = "items";
				s.ItemTotal = ids.Length; s.ItemFirst = first; s.ItemSel = hand >= 0 ? hand - first : -1;
				s.ItemNames = new string[EquipRows]; s.ItemCounts = new int[EquipRows]; s.ItemDim = new bool[EquipRows]; s.ItemIcons = new int[EquipRows];
				for (int i = 0; i < EquipRows; i++)
				{
					s.ItemIcons[i] = -1;
					s.ItemNames[i] = "";
					int n = first + i;
					if (n >= ids.Length) continue;
					s.ItemNames[i] = ItemName(ids[n]);
					s.ItemIcons[i] = GlobalScope.menu.MBItemWindow.SecondScreenIcon(ids[n]);
					s.ItemCounts[i] = counts[n];
					s.ItemDim[i] = !choosing || !p.SecondScreenCanEquip(chosen, (short)ids[n]);
				}
			}
			s.Choosing = choosing;
			Seal(s, "E" + (choosing ? "c" : "h"));
			return s;
		}

		/// <summary>Choosing a target: who can be picked and who is picked now, the party below, the Back / All / Switch side buttons.</summary>
		private static DualScreenSpike.BattleScreen Target(GlobalScope.btl.BattleSetupPlayer setup)
		{
			if (!setup.SecondScreenTargets(out bool enemies, out string[] names, out bool[] picked, out bool[] dim, out int[] slots, out int mode, out bool canAll, out bool canSwitch)) return null;
			int now = setup.SecondScreenPlayer;
			DualScreenSpike.BattleScreen s = new DualScreenSpike.BattleScreen { Kind = 5, Selected = -1, GridSel = -1 };
			s.TargetEnemies = enemies; s.TargetNames = names; s.TargetPicked = picked; s.TargetDim = dim; s.TargetAll = mode == 4; s.CanAll = canAll; s.CanSwitch = canSwitch;
			s.TargetHp = new string[names.Length];
			s.TargetCards = new DualScreenSpike.PartyCard[names.Length];
			if (enemies)
			{
				for (int i = 0; i < names.Length; i++) s.TargetHp[i] = setup.SecondScreenEnemyHp(slots[i]);   // a foe read with Libra shows its HP
			}
			if (!enemies)
			{
				for (int i = 0; i < names.Length; i++)
				{
					GlobalScope.pl.Player p = GlobalScope.pl.PlayerParty.instance().player((byte)slots[i]);
					if (p != null) { DualScreenSpike.PartyCard c = PartyFeed.Describe(p); s.TargetHp[i] = c.Hp + " / " + c.MaxHp; s.TargetCards[i] = c; }
				}
			}
			List<DualScreenSpike.PartyCard> cards = new List<DualScreenSpike.PartyCard>();
			for (byte i = 0; i < 4; i++)
			{
				GlobalScope.pl.Player p = GlobalScope.pl.PlayerParty.instance().player(i);
				if (p == null || !p.isEnable()) continue;
				if (i == now) s.Acting = cards.Count;
				cards.Add(PartyFeed.Describe(p));
			}
			s.Party = cards.ToArray();
			try { s.Help = GlobalScope.btl.Battle2DManager.instance().helpWindow().currentText(); } catch (Exception) { }
			StringBuilder key = new StringBuilder("T").Append(enemies ? "e" : "a").Append(s.TargetAll ? "A" : "").Append(canAll ? "a" : "").Append(canSwitch ? "s" : "").Append('|').Append(s.Help).Append('|').Append(s.Acting).Append('|');
			for (int i = 0; i < names.Length; i++) key.Append(names[i]).Append(picked[i] ? "*" : "").Append(dim[i] ? "d" : "").Append(s.TargetHp[i]).Append(',');
			foreach (DualScreenSpike.PartyCard c in s.Party) key.Append(c.Name).Append(c.Hp).Append('/').Append(c.MaxHp).Append(';');
			s.Key = key.ToString();
			return s;
		}

		/// <summary>The layout of a menu that is opening, before its words are there: empty buttons or cells, the party, no help yet (so the picture of the game's own menu is never shown in between).</summary>
		private static DualScreenSpike.BattleScreen Pending(GlobalScope.btl.BattleSetupPlayer setup, int kind, bool bare = false)
		{
			int now = setup.SecondScreenPlayer;
			int rows = GlobalScope.pl.BATTLE_COMMAND_MAX;
			DualScreenSpike.BattleScreen s = new DualScreenSpike.BattleScreen { Kind = kind, Selected = -1, GridSel = -1 };
			if (kind == 0 && bare) { s.Rows = Array.Empty<string>(); s.Dim = Array.Empty<bool>(); s.NoBoxes = true; }
			else if (kind == 0) { s.Rows = new string[rows]; for (int i = 0; i < rows; i++) s.Rows[i] = ""; s.Dim = new bool[rows]; }
			else if (kind == 1) { s.Grid = new string[24]; for (int i = 0; i < 24; i++) s.Grid[i] = ""; s.GridDim = new bool[24]; }
			else { int n = kind == 3 ? EquipRows : kind == 4 ? 0 : ItemRows; s.ItemNames = new string[n]; s.ItemCounts = new int[n]; s.ItemDim = new bool[n]; s.ItemIcons = new int[n]; for (int i = 0; i < n; i++) { s.ItemNames[i] = ""; s.ItemIcons[i] = -1; } }
			List<DualScreenSpike.PartyCard> cards = new List<DualScreenSpike.PartyCard>();
			for (byte i = 0; i < 4; i++)
			{
				GlobalScope.pl.Player p = GlobalScope.pl.PlayerParty.instance().player(i);
				if (p == null || !p.isEnable()) continue;
				if (i == now) s.Acting = cards.Count;
				cards.Add(PartyFeed.Describe(p));
			}
			s.Party = cards.ToArray();
			try { if (kind == 0 && (bare || AutoBattle.HintShown)) s.AutoKey = AutoBattleHint.TextLabel(); } catch (Exception) { }
			StringBuilder key = new StringBuilder("P").Append(kind).Append(bare ? "b" : "").Append('|').Append(s.Acting).Append('|').Append(s.AutoKey).Append('|');
			foreach (DualScreenSpike.PartyCard c in s.Party) key.Append(c.Name).Append(c.Hp).Append('/').Append(c.MaxHp).Append(';');
			s.Key = key.ToString();
			return s;
		}

		/// <summary>The hero's spell book: three slots for each of the eight levels, the cursor's spell, the ones that cannot be cast now greyed.</summary>
		private static DualScreenSpike.BattleScreen Magic(GlobalScope.btl.BattleSetupPlayer setup)
		{
			int now = setup.SecondScreenPlayer;
			GlobalScope.pl.Player hero = GlobalScope.pl.PlayerParty.instance().player((byte)now);
			if (hero == null) return null;
			DualScreenSpike.BattleScreen s = new DualScreenSpike.BattleScreen { Kind = 1, Grid = new string[24], GridDim = new bool[24], GridIcons = new int[24], GridSel = -1 };
			int cursor = GlobalScope.menu.MenuManager.getSingleton().GetTargetItemNo();
			GlobalScope.ys.Condition k = hero.condition();
			bool cannot = k.isSilence() || k.isDeath() || k.isStone();
			for (int level = 0; level < 8; level++)
			{
				for (int slot = 0; slot < 3; slot++)
				{
					int id = hero.equipParameter().equipMagic((GlobalScope.pl.MAGIC_LEVEL)level).magicId((sbyte)slot);
					GlobalScope.itm.ItemBaseParameter item = GlobalScope.itm.ItemManager.instance().itemParameter((short)id);
					int at = level * 3 + slot;
					s.GridIcons[at] = -1;
					if (item == null) { s.Grid[at] = ""; continue; }
					s.GridIcons[at] = GlobalScope.menu.MBItemWindow.SecondScreenIcon(id);
					s.Grid[at] = GlobalScope.dgs.msg.CMessageSys.getInstance().Main().getMessage((uint)item.nameId()) ?? "";
					s.GridDim[at] = cannot || !hero.isUseMagic(id, 1);
					if (id == cursor) s.GridSel = at;
				}
			}
			// The cell the hand is on, even when it holds no spell (then the game's cursor id is -1).
			try
			{
				GlobalScope.menu.Medget focus = GlobalScope.menu.MenuManager.getSingleton().getFocuseMedget();
				if (focus != null)
				{
					int lv = (int)focus.work(), sl = focus.work1<sbyte>();
					if (lv >= 0 && lv < 8 && sl >= 0 && sl < 3) s.GridSel = lv * 3 + sl;
				}
			}
			catch (Exception) { }
			List<DualScreenSpike.PartyCard> cards = new List<DualScreenSpike.PartyCard>();
			for (byte i = 0; i < 4; i++)
			{
				GlobalScope.pl.Player p = GlobalScope.pl.PlayerParty.instance().player(i);
				if (p == null || !p.isEnable()) continue;
				if (i == now) s.Acting = cards.Count;
				cards.Add(PartyFeed.Describe(p));
			}
			s.Party = cards.ToArray();
			try { s.Help = GlobalScope.btl.Battle2DManager.instance().helpWindow().currentText(); } catch (Exception) { }
			StringBuilder key = new StringBuilder("M|");
			key.Append(s.Help).Append('|').Append(s.GridSel).Append('|').Append(s.Acting).Append('|');
			for (int i = 0; i < 24; i++) key.Append(s.Grid[i]).Append(s.GridDim[i] ? '-' : '+').Append(',');
			foreach (DualScreenSpike.PartyCard c in s.Party)
			{
				key.Append(c.Name).Append(c.Hp).Append('/').Append(c.MaxHp).Append(c.BarColor);
				for (int m = 0; m < 8; m++) key.Append(c.Mp[m]).Append('.').Append(c.MaxMp[m]).Append(';');
			}
			s.Key = key.ToString();
			return s;
		}

		private static DualScreenSpike.BattleScreen Commands(GlobalScope.btl.BattleSetupPlayer setup, GlobalScope.menu.CommandWindow list)
		{
			int now = setup.SecondScreenPlayer;
			GlobalScope.pl.Player hero = GlobalScope.pl.PlayerParty.instance().player((byte)now);
			if (hero == null) return null;
			GlobalScope.pl.Command command = hero.jobManager().command();
			int rows = GlobalScope.pl.BATTLE_COMMAND_MAX;
			int start = GlobalScope.pl.PlayerParty.instance().saveStartCommand(now);
			DualScreenSpike.BattleScreen s = new DualScreenSpike.BattleScreen { Rows = new string[rows], Dim = new bool[rows], Selected = -1 };
			for (int i = 0; i < rows; i++)
			{
				s.Rows[i] = list.commandText(i) ?? "";
				s.Dim[i] = list.commandDimmed(i);
				int index = (i == rows - 1 && !SteamLayout.Active) ? 6 : i + start;
				if (index == command.nowCommand()) s.Selected = i;
			}
			s.MoreAbove = start > 0;
			s.MoreBelow = start < GlobalScope.pl.COMMAND_MAX - rows;   // the game's own rule for its down arrow (it scrolls more than one step)
			List<DualScreenSpike.PartyCard> cards = new List<DualScreenSpike.PartyCard>();
			for (byte i = 0; i < 4; i++)
			{
				GlobalScope.pl.Player p = GlobalScope.pl.PlayerParty.instance().player(i);
				if (p == null || !p.isEnable()) continue;
				if (i == now) s.Acting = cards.Count;
				cards.Add(PartyFeed.Describe(p));
			}
			s.Party = cards.ToArray();
			try { s.Help = GlobalScope.btl.Battle2DManager.instance().helpWindow().currentText(); } catch (Exception) { }
			try { if (AutoBattle.HintShown) s.AutoKey = AutoBattleHint.TextLabel(); } catch (Exception) { }
			StringBuilder key = new StringBuilder();
			key.Append(s.Help).Append('|').Append(s.MoreAbove).Append(s.MoreBelow).Append('|').Append(s.Selected).Append('|').Append(s.Acting).Append('|').Append(s.AutoKey).Append('|');
			for (int i = 0; i < rows; i++) key.Append(s.Rows[i]).Append(s.Dim[i] ? '-' : '+').Append(',');
			foreach (DualScreenSpike.PartyCard c in s.Party)
			{
				key.Append(c.Name).Append(c.Hp).Append('/').Append(c.MaxHp).Append(c.BarColor).Append(c.NumberColor).Append(string.Join(",", c.Status)).Append(c.Level).Append(c.Job).Append(c.JobLevel);
				for (int m = 0; m < 8; m++) key.Append(c.Mp[m]).Append('.').Append(c.MaxMp[m]).Append(';');
			}
			s.Key = key.ToString();
			return s;
		}
	}
}
