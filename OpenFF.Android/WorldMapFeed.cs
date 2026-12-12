// The overworld map for the Android bottom screen. The Map / Party button (SecondScreenButtons, the slot that said Reset)
// switches the bottom window between the party and the world map; this runs once a frame on the game thread, works out
// whether the party is on the overworld, and while the map is asked for hands the window the map's picture and where
// the party and the ships are on it (WorldMapData). The window draws the picture itself (DualScreenSpike.DrawWorld), as it does the
// dungeon minimap.
using System;

namespace OpenFF.Client
{
	internal static class WorldMapFeed
	{
		private static string _artFor = "";
		private static float[] _lastMarks = Array.Empty<float>();
		private static bool _lastDungeonParty;

		public static void Tick()
		{
			if (!DualScreenSpike.Active) { SecondScreenButtons.CanWorldMap = false; return; }
			bool known = WorldMapData.Known(out GlobalScope.wld.CBaseSystem sys, out bool overworld);
			// In a dungeon with the minimap on the same button swaps the dungeon map and the party.
			bool dungeon = known && !overworld && Qol.Minimap && DualScreenSpike.TakesMinimap && WorldMapData.InDungeon();
			SecondScreenButtons.InDungeon = dungeon;
			if (known && !dungeon) SecondScreenButtons.DungeonParty = false;
			if (SecondScreenButtons.DungeonParty != _lastDungeonParty) { _lastDungeonParty = SecondScreenButtons.DungeonParty; DualScreenSpike.Redraw(); }
			// A battle or a title is not the overworld's leaving: the map comes back after a battle. A town is: the party view returns.
			if (known) { SecondScreenButtons.CanWorldMap = overworld || dungeon; if (!overworld) SecondScreenButtons.WorldMapShown = false; }
			else SecondScreenButtons.CanWorldMap = false;
			if (!known || !overworld || !SecondScreenButtons.WorldMapShown) { DualScreenSpike.HideWorld(); return; }
			WorldMapData.Area area = WorldMapData.AreaNow(sys);
			if (area == null) { DualScreenSpike.HideWorld(); return; }
			if (_artFor != area.Picture)
			{
				_artFor = area.Picture;
				byte[][] places = new byte[12][];
				for (int i = 0; i < places.Length; i++) { string sheet = WorldMapData.PlaceSheet(i); places[i] = sheet == null ? null : WorldMapData.Read(sheet); }
				DualScreenSpike.SetWorldArt(area.Picture, WorldMapData.Read(area.Picture), WorldMapData.Read("w_map_mark"), WorldMapData.Read("w_map_ship01"), WorldMapData.Read("w_map_ship02"), WorldMapData.Read("w_map_ship03"), places);
			}
			float[] now = WorldMapData.Marks(sys, area);
			bool changed = now.Length != _lastMarks.Length;
			for (int i = 0; !changed && i < now.Length; i++) changed = now[i] != _lastMarks[i];
			_lastMarks = now;
			DualScreenSpike.ShowWorld(new DualScreenSpike.WorldFrame { Picture = area.Picture, Marks = now }, changed);
		}
	}
}
