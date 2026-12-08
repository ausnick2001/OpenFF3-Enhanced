// Save-game storage.
//
// The phone build wrote through Android's per-app private storage, which the shim
// mapped onto IsolatedStorage. On Windows the natural home is the user's roaming
// application data, where saves survive reinstalls and are easy to find and back up.

using System;
using System.IO;

namespace OpenFF.Client
{
	internal static class SaveFiles
	{
		private static string _directory;

		/// <summary>--save-dir, when a run keeps its saves apart (a test on a throwaway folder); null for the player's own.</summary>
		public static string Override => string.IsNullOrWhiteSpace(Options.Get("save-dir")) ? null : Options.Get("save-dir");

		/// <summary>The saves folder of the data folder beside the game (--save-dir for one run's own), created on first use.</summary>
		public static string Directory_
		{
			get
			{
				if (_directory == null)
				{
					_directory = Override ?? DataFolder.Saves;
					System.IO.Directory.CreateDirectory(_directory);
					Log.Write(LogChannel.File, "save directory: " + _directory + (Override != null ? " (--save-dir)" : ""));
					// A folder of the run's own has no older saves to bring over.
					if (Override == null) Recover();
					// PORT: a Steam game's own SAVE.BIN dropped in as save.bin is converted to ours (the original kept beside it).
					SteamSaveImport.ConvertIfSteam(Path.Combine(_directory, "save.bin"));
				}
				return _directory;
			}
		}

		/// <summary>
		/// A save profile keeps a game's saves apart from the game's own: "fellowship" writes fellowship-save.bin,
		/// fellowship-save.progression.json and its own mod chunks (Game.Title.NewGame / Continue set it), so a game
		/// played together never touches a game played alone. Null is the game's own.
		/// </summary>
		public static string Profile
		{
			get => _profile;
			set
			{
				string p = string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();
				if (p == _profile) return;
				_profile = p;
				Log.Write(LogChannel.General, "save profile: " + (_profile ?? "the game's own"));
				EngineHost.SaveProfileChanged();
			}
		}
		private static string _profile;

		/// <summary>How many save files there are: file 1 is the game's own save.bin, files 2 to 5 sit beside it (file2-save.bin ...), each with the game's three slots and its own autosave.</summary>
		public const int FileCount = 5;

		/// <summary>The save file in use (1 to 5). It is taken from the settings when the title starts and kept until the next time, so changing the setting never moves a game that is being played.</summary>
		public static int ActiveFile
		{
			get { if (_file == 0) LatchFile(); return _file; }
		}
		private static int _file;

		/// <summary>Takes the chosen save file from the settings (the title calls this as it starts). The mods' save chunks follow it.</summary>
		public static bool LatchFile()
		{
			int wanted = GameProfile.IsFf4 ? 1 : Math.Clamp(DisplaySettings.Current.SaveFile, 1, FileCount);
			if (wanted == _file) return false;
			_file = wanted;
			Log.Write(LogChannel.General, "save file: " + _file + " of " + FileCount + (_file == 1 ? " (save.bin)" : " (" + FilePrefix(_file) + "save.bin)"));
			EngineHost.SaveProfileChanged();
			return true;
		}

		/// <summary>Whether a mod's save profile is in use (its own files; the save file list stays out of its way).</summary>
		public static bool ProfileActive => _profile != null;

		/// <summary>Makes a save file the current one (picked in the save file list) and remembers it in settings.json. True when it changed.</summary>
		public static bool Select(int file)
		{
			DisplaySettings.Current.SaveFile = Math.Clamp(file, 1, FileCount);
			try { DisplaySettings.Current.Save(); } catch (Exception) { }
			return LatchFile();
		}

		private static string FilePrefix(int file) => file > 1 ? "file" + file + "-" : "";

		/// <summary>What goes in front of every save file's name: a save profile's own name when a mod set one, otherwise the chosen save file's (nothing for file 1, so its files are the ones that always were).</summary>
		public static string Prefix => _profile != null ? _profile + "-" : FilePrefix(ActiveFile);

		/// <summary>How many of a save file's three slots hold a save (0 when the file is not there yet).</summary>
		public static int SlotsUsed(int file)
		{
			try
			{
				string path = Path.Combine(Directory_, FilePrefix(file) + "save.bin");
				if (!File.Exists(path)) return 0;
				byte[] data = File.ReadAllBytes(path);
				int used = 0;
				for (int slot = 0; slot < 3; slot++)
				{
					int at = slot * 13856 + 32;
					if (data.Length >= at + 4 && BitConverter.ToUInt32(data, at) is 13842u or 13846u) used++;
				}
				return used;
			}
			catch (Exception) { return 0; }
		}

		/// <summary>The file's path; FF4's card data is kept apart from FF3's (ff4-save.bin), so one game's saves never show as the other's; a save profile or the chosen save file puts its own name in front.</summary>
		public static string PathFor(string name) => Path.Combine(Directory_, (GameProfile.IsFf4 ? "ff4-" : "") + Prefix + name);

		/// <summary>Whether a save file exists under a profile (null for the game's own).</summary>
		public static bool HasSave(string profile)
		{
			string p = string.IsNullOrWhiteSpace(profile) ? null : profile.Trim().ToLowerInvariant();
			string path = Path.Combine(Directory_, (GameProfile.IsFf4 ? "ff4-" : "") + (p != null ? p + "-" : FilePrefix(ActiveFile)) + "save.bin");
			try { return File.Exists(path) && new FileInfo(path).Length > 0; } catch (Exception) { return false; }
		}

		/// <summary>
		/// Builds before 0.1.1 read the save through IsolatedStorage - a store keyed by the
		/// executable's path - while creating it here, so a save made from one folder was invisible
		/// to a build in another and the file here stayed blank. Once, when the file here is missing
		/// or all zeros, the newest save.bin with anything in it under %LocalAppData%\IsolatedStorage
		/// is brought over, so those saves are not lost.
		/// </summary>
		private static void Recover()
		{
			try
			{
				if (GameProfile.IsFf4) return;   // FF4 kept its data on the unified layer; nothing of its own to bring over
				string mine = Path.Combine(_directory, "save.bin");
				if (File.Exists(mine))
				{
					byte[] have = File.ReadAllBytes(mine);
					if (Array.Exists(have, b => b != 0)) return;
				}
				string isolated = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IsolatedStorage");
				if (!System.IO.Directory.Exists(isolated)) return;
				FileInfo best = null;
				foreach (string file in System.IO.Directory.EnumerateFiles(isolated, "save.bin", SearchOption.AllDirectories))
				{
					FileInfo info = new FileInfo(file);
					if (info.Length != 65536) continue;
					if (!Array.Exists(File.ReadAllBytes(file), b => b != 0)) continue;
					if (best == null || info.LastWriteTimeUtc > best.LastWriteTimeUtc) best = info;
				}
				if (best == null) return;
				File.Copy(best.FullName, mine, overwrite: true);
				Log.Write(LogChannel.General, "save: recovered save.bin from " + best.FullName + " (" + best.LastWriteTime + ")");
			}
			catch (Exception ex)
			{
				Log.Write(LogChannel.File, "save: could not look for an older save: " + ex.Message);
			}
		}

		/// <summary>Creates a zero-filled save file of the given size, replacing any existing one.</summary>
		public static void Create(string name, int size)
		{
			try
			{
				File.WriteAllBytes(PathFor(name), new byte[size]);
				Log.Write(LogChannel.File, "created save file " + name + " (" + size + " bytes)");
			}
			catch (Exception ex)
			{
				Log.Write(LogChannel.File, "could not create save file " + name + ": " + ex.Message);
			}
		}
	}
}
