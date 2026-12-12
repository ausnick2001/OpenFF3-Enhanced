// "Move game data" (Android, the OpenFF3 menu's row): copies the app folder (HD textures, mods, settings, saves, logs) and the
// game files to a new place - an SD card, say -, checks that every file arrived with the same size, and only then does the caller
// point the game at the new place and remove the old copies. Nothing is deleted until the whole copy has been checked.
using System;
using System.Collections.Generic;
using System.IO;
using AndroidLog = Android.Util.Log;

namespace OpenFF.Client
{
	internal static class DataMove
	{
		internal sealed class Result { public bool Ok; public string Message = ""; }

		private sealed class Item { public string From, To; public long Size; }

		/// <summary>Copies each (source, destination) pair of folders. A source that is null or missing is skipped. progress gets a line of text now and then.</summary>
		public static Result Run((string Source, string Dest)[] pairs, Action<string> progress)
		{
			Result result = new Result();
			try
			{
				progress("Looking at the files...");
				List<Item> items = new List<Item>();
				long total = 0, needed = 0;
				foreach ((string src, string dst) in pairs)
				{
					if (src == null || !Directory.Exists(src)) continue;
					foreach (string file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
					{
						if (Path.GetFileName(file).StartsWith(".trashed-", StringComparison.Ordinal)) continue;
						long size = new FileInfo(file).Length;
						string dest = Path.Combine(dst, Path.GetRelativePath(src, file));
						items.Add(new Item { From = file, To = dest, Size = size });
						total += size;
						if (!SameSize(dest, size)) needed += size;
					}
				}

				// Room first: nothing is started on a card that cannot hold it.
				foreach ((string src, string dst) in pairs) { if (src != null && Directory.Exists(src)) Directory.CreateDirectory(dst); }
				long free = FreeBytes(pairs[0].Dest);
				if (free >= 0 && free < needed + 64L * 1024 * 1024)
				{
					result.Message = "There is not enough room there: " + Gb(needed) + " GB are needed and " + Gb(free) + " GB are free. Nothing was changed.";
					return result;
				}

				List<string> failed = new List<string>();
				long done = 0;
				int n = 0;
				DateTime last = DateTime.MinValue;
				foreach (Item item in items)
				{
					n++;
					try
					{
						Directory.CreateDirectory(Path.GetDirectoryName(item.To));
						if (SameSize(item.To, item.Size)) { done += item.Size; continue; }
						// Written straight into place, as the game-file copier does (an overwrite-move leaves ".trashed-" files on some phones).
						using (FileStream input = new FileStream(item.From, FileMode.Open, FileAccess.Read))
						using (FileStream output = new FileStream(item.To, FileMode.Create, FileAccess.Write))
						{
							byte[] buffer = new byte[1 << 20];
							int got;
							while ((got = input.Read(buffer, 0, buffer.Length)) > 0)
							{
								output.Write(buffer, 0, got);
								done += got;
								if ((DateTime.UtcNow - last).TotalMilliseconds > 700)
								{
									last = DateTime.UtcNow;
									progress("Copying " + n + " of " + items.Count + "\n" + Gb(done) + " of " + Gb(total) + " GB");
								}
							}
						}
					}
					catch (Exception e)
					{
						failed.Add(item.From + ": " + e.Message);
						AndroidLog.Error("OpenFF3", "moving " + item.From + ": " + e);
					}
				}

				// Checked before anything is removed: every file is there at its size.
				progress("Checking the copy...");
				foreach (Item item in items)
					if (!SameSize(item.To, item.Size)) failed.Add(item.To + ": missing or the wrong size");
				if (failed.Count > 0)
				{
					string first = "";
					for (int i = 0; i < failed.Count && i < 3; i++) first += "\n" + failed[i];
					result.Message = failed.Count + " file(s) could not be copied. Nothing was removed from the old place." + first;
					return result;
				}
				result.Ok = true;
				result.Message = items.Count + " files, " + Gb(total) + " GB";
				return result;
			}
			catch (Exception e)
			{
				AndroidLog.Error("OpenFF3", "moving the game data: " + e);
				result.Ok = false;
				result.Message = "The move stopped: " + e.Message;
				return result;
			}
		}

		/// <summary>Removes the old copies once the new place is in use. A folder that will not go is left (and logged).</summary>
		public static void RemoveOld(params string[] folders)
		{
			foreach (string folder in folders)
			{
				try { if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true); }
				catch (Exception e) { AndroidLog.Error("OpenFF3", "removing " + folder + ": " + e); }
			}
		}

		private static bool SameSize(string path, long size)
		{
			try { return File.Exists(path) && new FileInfo(path).Length == size; }
			catch (Exception) { return false; }
		}

		/// <summary>Free bytes where the folder is; -1 when it cannot be read (the copy then goes ahead and fails on its own if the card fills).</summary>
		private static long FreeBytes(string folder)
		{
			try { return new Android.OS.StatFs(folder).AvailableBytes; }
			catch (Exception e) { AndroidLog.Error("OpenFF3", "free space of " + folder + ": " + e); return -1; }
		}

		private static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.0");
	}
}
