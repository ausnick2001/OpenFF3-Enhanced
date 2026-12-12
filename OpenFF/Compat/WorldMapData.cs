// What the overworld map needs from the game, for the two places that draw it: the Android bottom screen (WorldMapFeed, DualScreenSpike)
// and the minimap's corner box on the top screen (Minimap, on PC and on a single-screen Android). The picture is the game's own
// (the HD pack's when it is installed); the spot on it is the same sum the game does for its map screen
// (wld.transCoordWorldToAreaFx32), from the same area file.
using System;
using System.Collections.Generic;

namespace OpenFF.Client
{
	internal static class WorldMapData
	{
		/// <summary>The area the map shows: its file, the picture's name, and the area's origin and range in world units.</summary>
		internal sealed class Area
		{
			public string File = "", Picture = "";
			public int OrgX, OrgZ, RangeX, RangeZ;
			public int[] Markers = new int[0];   // the places on the map, five ints each: id, type, x, z, release flag
		}

		private static string _file = "";
		private static Area _area;
		private static readonly List<(int Type, float X, float Z, bool Shown)> _accepters = new List<(int Type, float X, float Z, bool Shown)>();

		/// <summary>Whether the game is in its world part with a live system (no title, no battle), and whether the party is on the overworld (its stage is a field: f..). A battle or a title is "not known": nothing is said about the overworld then.</summary>
		public static bool Known(out GlobalScope.wld.CBaseSystem sys, out bool overworld)
		{
			sys = null; overworld = false;
			try
			{
				if (GameProfile.IsFf4 || (GlobalScope.GAMEPART)GlobalScope.sys.FF3PartSys.getCurrentPart() != GlobalScope.GAMEPART.GAMEPART_WORLD) return false;
				sys = GlobalScope.wld.CBaseSystem.Current;
				if (sys == null || sys.IsTitle() || sys.IsBattle()) return false;
				string stage = GlobalScope.sceneMng.getStage();
				overworld = !string.IsNullOrEmpty(stage) && stage[0] == 'f';
				return true;
			}
			catch (Exception) { sys = null; overworld = false; return false; }
		}

		/// <summary>The area the world map would show now (read once per area file, through the content chain so the HD pack and mods win), or null.</summary>
		public static Area AreaNow(GlobalScope.wld.CBaseSystem sys)
		{
			string file = sys.World2DMng().refWorldMap().AreaFileNow();
			if (file != _file)
			{
				_file = file; _area = null;
				try
				{
					if (GlobalScope.wld.WorldMap.ReadAreaHeader(file, out string picture, out int orgX, out int orgZ, out int rangeX, out int rangeZ, out int[] markers))
						_area = new Area { File = file, Picture = picture, OrgX = orgX, OrgZ = orgZ, RangeX = rangeX, RangeZ = rangeZ, Markers = markers };
				}
				catch (Exception ex) { Log.Write(LogChannel.General, "world map: " + file + ": " + ex.Message); }
				Log.Write(LogChannel.General, "world map: " + file + " -> " + (_area != null ? _area.Picture : "(no picture)"));
			}
			return _area;
		}

		/// <summary>The sheet of a place's picture by the marker type the area file gives (the game's own table in WorldMap.initializeWMap: town 2 -> map_marker_03, dungeon 3 -> 02, field 5 -> 10, doga 6 -> 04, town 7 -> 05, shrine 8 -> 06, town 9 -> 07, castle 10 -> 08, tower 11 -> 09), or null for a type the game draws nothing for.</summary>
		public static string PlaceSheet(int type)
		{
			switch (type)
			{
				case 2: return "map_marker_03";
				case 3: return "map_marker_02";
				case 5: return "map_marker_10";
				case 6: return "map_marker_04";
				case 7: return "map_marker_05";
				case 8: return "map_marker_06";
				case 9: return "map_marker_07";
				case 10: return "map_marker_08";
				case 11: return "map_marker_09";
				default: return null;
			}
		}

		/// <summary>Whether the party is in a dungeon (a floor with the dungeon minimap).</summary>
		public static bool InDungeon()
		{
			try { return GlobalScope.stageMng != null && GlobalScope.stageMng.getStageType() == GlobalScope.stg.STAGE_TYPE.STAGE_TYPE_DUNGEON; }
			catch (Exception) { return false; }
		}

		/// <summary>The marks on the picture as triples: kind (0 the party, 1 to 3 a vehicle as the game's three ship sheets, 20 + a place's marker type for a place), then across and down the area, 0 to 1. First the places the party has visited (the game's own release flags: what its map screen shows), then the vehicles that are shown, and the party's pin last (on top) unless its own marker is hidden (riding).</summary>
		public static float[] Marks(GlobalScope.wld.CBaseSystem sys, Area area)
		{
			_accepters.Clear();
			GlobalScope.MapMarkerUpdater.getSingleton().CopyAccepters(_accepters);
			List<float> marks = new List<float>();
			int[] places = area.Markers;
			for (int i = 0; i + 4 < places.Length; i += 5)
			{
				if (PlaceSheet(places[i + 1]) == null) continue;
				if (GlobalScope.FlagManager.singleton().get(1u, (uint)places[i + 4]) == 0) continue;   // not visited yet: the game's map does not show it either
				Add(marks, area, 20 + places[i + 1], places[i + 2], places[i + 3]);
			}
			bool partyShown = true;
			foreach (var a in _accepters)
			{
				if (a.Type == 0) { partyShown = a.Shown; continue; }
				if (a.Type < 12 || a.Type > 14 || !a.Shown) continue;
				Add(marks, area, a.Type - 11, a.X, a.Z);
			}
			if (partyShown)
			{
				GlobalScope.VecFx32 at = sys.PlayerMng().PlayerHuman(0).getPosition();
				Add(marks, area, 0, at.x / 4096f, at.z / 4096f);
			}
			return marks.ToArray();
		}

		private static void Add(List<float> marks, Area area, int kind, float x, float z)
		{
			marks.Add(kind);
			marks.Add((x - area.OrgX) / area.RangeX);
			marks.Add((z - area.OrgZ) / area.RangeZ);
		}

		/// <summary>One of the game's sheets by its name, a picture in a PNG (the shipped game's own or the HD pack's), or null.</summary>
		public static byte[] Read(string name)
		{
			try { return GameArchive.Read("files/" + name + ".NCGR") ?? GameArchive.Read(name + ".NCGR"); }
			catch (Exception) { return null; }
		}
	}
}
