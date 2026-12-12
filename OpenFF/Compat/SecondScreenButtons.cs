// The button row along the bottom of the Android second screen (party and minimap views): Menu, Save, Map / Party, Speed, Encounters
// and the OpenFF3 menu. The window (DualScreenSpike, UI thread) draws the row and calls Press when one is tapped; the game thread
// takes the presses once a frame (Tick, from PartyFeed) and does what a key would. Nothing here touches the window, so the
// desktop build compiles it too (and never sets anything).
using System;
using System.Collections.Concurrent;
using Microsoft.Xna.Framework;

namespace OpenFF.Client
{
	internal static class SecondScreenButtons
	{
		/// <summary>The buttons, left to right.</summary>
		public static readonly string[] Ids = { "menu", "save", "load", "speed", "encounters", "openff3" };

		/// <summary>The encounter rates a tap on Encounters goes through (the settings menu's: none, half, normal, double, four times).</summary>
		public static readonly double[] Rates = { 0, 0.5, 1, 2, 4 };

		private static readonly ConcurrentQueue<string> _presses = new ConcurrentQueue<string>();
		private static volatile bool _canMenu, _canSave;

		/// <summary>The bottom screen shows the overworld map and not the party (the Map / Party button; WorldMapFeed clears it when the party leaves the overworld).</summary>
		internal static volatile bool WorldMapShown;

		/// <summary>The party is on the overworld, or in a dungeon with the minimap on, so the Map / Party button works (set each frame by WorldMapFeed).</summary>
		internal static volatile bool CanWorldMap;

		/// <summary>The party is in a dungeon: the button swaps the dungeon map and the party; and the party is what the bottom screen shows (the dungeon map when not).</summary>
		internal static volatile bool InDungeon, DungeonParty;
		private static int _request;           // 0 none, 1 open the menu, 2 open it on Save
		private static long _requestAt;
		private static int _tick;

		/// <summary>From the window: a button was tapped.</summary>
		public static void Press(string id) { if (id != null) _presses.Enqueue(id); }

		public static bool Enabled(string id)
		{
			switch (id)
			{
				case "menu": return _canMenu;
				case "save": return _canSave;
				case "load": return CanWorldMap;   // the slot that said Reset: Reset is a row of the OpenFF3 menu
				default: return true;
			}
		}

		/// <summary>What a button says now: the speed and the encounter rate as they are.</summary>
		public static string Label(string id)
		{
			switch (id)
			{
				case "menu": return "Menu";
				case "save": return "Save";
				case "load": return InDungeon ? (DungeonParty ? "Map" : "Party") : WorldMapShown ? "Party" : "Map";
				case "speed": return "Speed " + Qol.Speed + "×";
				case "encounters": return Qol.EncounterRate > 0 ? "Encounters " + Qol.EncounterRate.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "×" : "Encounters off";
				case "openff3": return "OpenFF3 Menu";
				default: return id;
			}
		}

		/// <summary>The world's move state asks each frame (with the pad's menu button) whether a button wants the menu open: true once per request, the menus told to start on Save when it was Save's.</summary>
		public static bool TakeMenuRequest()
		{
			int request = _request;
			if (request == 0) return false;
			_request = 0;
			if (request == 2)
			{
				try { GlobalScope.wmenu.CWMenuManager.Instance().SetStartupKind(GlobalScope.wmenu.CWMenuMemberBase.WMENU_KIND.WMENU_KIND_SAVE); }
				catch (Exception ex) { Log.Write(LogChannel.General, "buttons: " + ex.Message); }
			}
			return true;
		}

		/// <summary>Once a frame, on the game thread: what can be done now, and the presses taken since the last frame.</summary>
		public static void Tick()
		{
			if (_request != 0 && Environment.TickCount64 - _requestAt > 1000) _request = 0;   // the move state did not take it (a cutscene began): it must not open the menu later
			if (_tick++ % 6 == 0) Refresh();
			while (_presses.TryDequeue(out string id))
			{
				try { Do(id); }
				catch (Exception ex) { Log.Write(LogChannel.General, "buttons: " + id + ": " + ex.Message); }
			}
		}

		private static void Refresh()
		{
			bool menu = false, save = false;
			try
			{
				if (!GameProfile.IsFf4 && (GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getCurrentPart() == GlobalScope.GAMEPART.GAMEPART_WORLD)
				{
					GlobalScope.wld.CBaseSystem sys = GlobalScope.wld.CBaseSystem.Current;
					if (sys != null && !sys.IsTitle() && !sys.IsBattle())
					{
						menu = !PauseMenu.IsOpen && !sys.IsShop() && !sys.IsTalk() && !sys.IsMapJump() && !sys.IsSave() && !sys.IsSpecial() && !sys.IsMenu() && !sys.IsAreaMap() && !sys.IsInn() && !sys.IsMogNet()
							&& !GlobalScope.evt.CEventManager.getInstance().isEvent()
							&& !sys.World2DMng().ItemUseMenuManager().isItemMenu();
						if (menu)
						{
							int index = GlobalScope.wld.CWorldOutSideData.getInstance().PlayerData().getPlayCharacterIndex();
							var p = sys.PlayerMng().Player(index);
							menu = p != null && !p.isAutoPilot() && p.canOpenMenu();
						}
						// As the main menu's own Save row: on the world map, or anywhere when the player chose that.
						save = menu && (sys.Mode() == GlobalScope.wld.CBaseSystem.WORLD_MODE.WORLD_MODE_FIELD || Qol.SaveAnywhere);
					}
				}
			}
			catch (Exception) { menu = save = false; }
			_canMenu = menu; _canSave = save;
		}

		private static void Do(string id)
		{
			switch (id)
			{
				case "speed": Qol.CycleSpeed(); break;
				case "encounters": Qol.CycleEncounters(); break;
				case "openff3": PauseMenu.Open(); break;
				case "menu": if (_canMenu) { _request = 1; _requestAt = Environment.TickCount64; } break;
				case "save": if (_canSave) { _request = 2; _requestAt = Environment.TickCount64; } break;
				case "load": if (CanWorldMap) { if (InDungeon) DungeonParty = !DungeonParty; else WorldMapShown = !WorldMapShown; } break;   // the bottom screen: the party or the overworld map (Reset is in the OpenFF3 menu)
			}
		}
	}
}
