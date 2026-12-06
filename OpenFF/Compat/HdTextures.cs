// The HD textures, offered on the first start: when no mod in the mods folder carries them, the client asks (TexturesScreen)
// whether to download them, then downloads the pack, checks it, unpacks it into mods\FF3 HD Textures and starts itself again
// (a mod's files are taken in once, as the client starts - Restart).
//
// The pack is described by one small file, pack.json, a release asset (Tools/make-texture-pack.py makes it with the zips):
//   { "version": "1.0", "folder": "FF3 HD Textures", "size": <bytes to download>, "installedSize": <bytes on disk>,
//     "parts": [ { "name": "hd-textures-1.zip", "size": ..., "sha256": "..." } ],     // each under GitHub's 2 GiB a file
//     "duplicates": { "d06_02.d06_all_01": "d06_01.d06_all_01", ... } }
// A part's "url" may be given; without one it is beside pack.json. The "duplicates" are textures that are the very same picture
// as another's: the zips hold each picture once, and after unpacking a copy is made under every other name (so about half of
// what is installed is not downloaded). Every part is checked against its SHA-256 before anything is unpacked.
//
// Updates: once the pack is installed, a small second file, pack-update.json (same release; Tools/make-texture-update.py makes it),
// says which revision of the pack is current and holds one zip of the files that changed since 1.0 (each under the mod's folder, e.g.
// textures/n541-mouth-6.png). At the start the game compares its revision (pack-installed.json in the mod's folder, 1 when the file has none)
// with that one; if it is behind, it downloads the zip (a few KB to a few MB), checks it, copies the files over the installed ones and
// writes the new revision - silently, in the background; a failure is only logged and tried again next start. A pack installed fresh
// gets the same update the next time the game starts.
//
// Only before a game, only for FF3, never under a drive or a trace, never once the player said "Don't ask again" (settings.json
// "hdTextures": "no"), and silently nothing when the pack cannot be reached (offline, or no release yet).
//   --get-textures      offer it even if declined or already there
//   --no-textures-prompt never offer it this run
//   --textures-url=<url|file>  read the pack's pack.json from here (a test's; the parts may be files beside it)

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenFF.Content;

namespace OpenFF.Client
{
	internal static class HdTextures
	{
		/// <summary>Where pack.json is: the fork's release tagged "hd-textures". The fork: ausnick2001/OpenFF3-Enhanced.</summary>
#if ANDROID
		// Android's own pack: the same textures with the largest ones (2048 and up) halved (Tools/make-android-textures.py), release tag "hd-textures-android".
		public const string PackUrl = "https://github.com/ausnick2001/OpenFF3-Enhanced/releases/download/hd-textures-android/pack.json";
#else
		public const string PackUrl = "https://github.com/ausnick2001/OpenFF3-Enhanced/releases/download/hd-textures/pack.json";
#endif

		public const string DefaultFolder = "FF3 HD Textures";

		public enum Stage { Idle, Checking, Offer, Confirm, Downloading, Verifying, Unpacking, Done, Failed }

		public sealed class Part { public string Name, Url, Sha256; public long Size; }

		public sealed class Pack
		{
			public string Version = "", Folder = DefaultFolder;
			public int Revision = 1;
			public long Size, InstalledSize;
			public List<Part> Parts = new List<Part>();
			public Dictionary<string, string> Duplicates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		}

		public static Stage Now { get; private set; } = Stage.Idle;
		public static Pack Found { get; private set; }
		public static string Error { get; private set; }
		/// <summary>The download's bytes so far and in all (every part), and its rate in bytes a second; while unpacking, the files so far and in all.</summary>
		public static long Got, Total;
		public static double Rate;
		/// <summary>The part being downloaded (from 1) and how many there are.</summary>
		public static int PartNow, PartCount;

		private static CancellationTokenSource _cancel;
		private static bool _replace;
		/// <summary>Asked for from Settings (not the start's offer): the panel comes up over whatever is on, the game held still under it.</summary>
		public static bool Manual { get; private set; }
		private static readonly object _sync = new object();

		private static string Source => Options.Get("textures-url") ?? PackUrl;

		/// <summary>The textures are in the mods folder already: a mod there with a textures folder of hundreds of PNGs (whatever its name).</summary>
		public static bool Installed
		{
			get
			{
				try
				{
					string mods = ModsFolder.Beside(AppContext.BaseDirectory);
					if (!Directory.Exists(mods)) return false;
					foreach (string dir in Directory.EnumerateDirectories(mods))
					{
						string textures = Path.Combine(dir, "textures");
						if (Directory.Exists(textures) && Directory.EnumerateFiles(textures, "*.png").Take(300).Count() >= 300) return true;
					}
				}
				catch (Exception) { }
				return false;
			}
		}

		/// <summary>Whether this run may offer the pack at all (the start's conditions; the pack itself still has to be reachable).</summary>
		private static bool Wanted()
		{
			if (Options.Get("no-textures-prompt") != null) return false;
			if (!string.IsNullOrEmpty(Options.Get("drive")) || !string.IsNullOrEmpty(Options.Get("trace"))) return false;
			if (string.Equals(Options.Get("game"), "ff4", StringComparison.OrdinalIgnoreCase)) return false;
			if (Options.Get("textures-url") == null && PackUrl.Contains("/OWNER/")) return false;    // not set up yet
			bool forced = Options.Get("get-textures") != null;
			if (forced) return true;
			return !string.Equals(DisplaySettings.Current.HdTextures, "no", StringComparison.OrdinalIgnoreCase) && !Installed;
		}

		/// <summary>As the client starts: pack.json fetched in the background; the offer comes up on the title once it is in.</summary>
		public static void CheckAtStart()
		{
			if (!Wanted()) return;
			Fetch(false);
		}

		/// <summary>Where pack-update.json is: beside pack.json (a test's --textures-url carries it along).</summary>
		private static string UpdateSource => Options.Get("textures-update-url") ?? Beside(Source, "pack-update.json");

		private static bool _updating;

		/// <summary>As the client starts: if the installed pack is behind the current revision, its newer files are fetched and put in over it (see the top).</summary>
		public static void UpdateAtStart()
		{
			if (Options.Get("no-textures-prompt") != null) return;
			if (!string.IsNullOrEmpty(Options.Get("drive")) || !string.IsNullOrEmpty(Options.Get("trace"))) return;
			if (string.Equals(Options.Get("game"), "ff4", StringComparison.OrdinalIgnoreCase)) return;
			if (Options.Get("textures-url") == null && PackUrl.Contains("/OWNER/")) return;
			if (!Directory.Exists(Path.Combine(ModsFolder.Beside(AppContext.BaseDirectory), DefaultFolder, "textures"))) return;
			lock (_sync)
			{
				if (_updating || Now == Stage.Downloading || Now == Stage.Verifying || Now == Stage.Unpacking) return;
				_updating = true;
			}
			Task.Run(async () =>
			{
				try { await ApplyUpdate(); }
				catch (Exception ex) { Log.Write(LogChannel.General, "textures: update not applied - " + ex.Message); }
				finally { _updating = false; }
			});
		}

		/// <summary>The revision the installed pack is at: what pack-installed.json says; 1 when the file has none, 0 when there is no file (a pack put there by hand).</summary>
		private static int InstalledRevision(string folder)
		{
			try
			{
				string file = Path.Combine(folder, "pack-installed.json");
				if (!File.Exists(file)) return 0;
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
				long n = Num(doc.RootElement, "revision");
				return n > 0 ? (int)n : 1;
			}
			catch (Exception) { return 0; }
		}

		private static void WriteRevision(string folder, int revision)
		{
			string file = Path.Combine(folder, "pack-installed.json");
			System.Text.Json.Nodes.JsonObject o = null;
			try { if (File.Exists(file)) o = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file)) as System.Text.Json.Nodes.JsonObject; } catch (Exception) { }
			o ??= new System.Text.Json.Nodes.JsonObject();
			o["revision"] = revision;
			o["updated"] = DateTime.UtcNow.ToString("o");
			File.WriteAllText(file, o.ToJsonString());
		}

		private static async Task ApplyUpdate()
		{
			string json = await ReadText(UpdateSource, CancellationToken.None);
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			int revision = (int)Num(root, "revision");
			string folderName = Str(root, "folder") ?? DefaultFolder;
			if (folderName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || folderName.StartsWith(".")) folderName = DefaultFolder;
			string target = Path.Combine(ModsFolder.Beside(AppContext.BaseDirectory), folderName);
			if (!Directory.Exists(Path.Combine(target, "textures"))) return;
			int have = InstalledRevision(target);
			if (revision <= have) return;

			List<Part> parts = new List<Part>();
			if (root.TryGetProperty("parts", out JsonElement list))
			{
				foreach (JsonElement e in list.EnumerateArray())
				{
					Part part = new Part { Name = Str(e, "name") ?? "", Url = Str(e, "url"), Sha256 = Str(e, "sha256") ?? "", Size = Num(e, "size") };
					if (part.Name.Length == 0 || part.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
					part.Url ??= Beside(UpdateSource, part.Name);
					parts.Add(part);
				}
			}
			if (parts.Count == 0) return;
			Log.Write(LogChannel.General, "textures: updating the HD pack from revision " + have + " to " + revision);

			string work = Path.Combine(Path.GetTempPath(), "OpenFF-textures-update");
			try
			{
				if (Directory.Exists(work)) Directory.Delete(work, true);
				Directory.CreateDirectory(work);
				string unpacked = Path.Combine(work, "files");
				Directory.CreateDirectory(unpacked);
				string unpackedFull = Path.GetFullPath(unpacked) + Path.DirectorySeparatorChar;
				foreach (Part part in parts)
				{
					if (part.Sha256.Length == 0) throw new InvalidDataException("pack-update.json has no checksum for " + part.Name);
					string zip = Path.Combine(work, part.Name);
					long keep = Got;
					await Download(part.Url, zip, CancellationToken.None);
					Got = keep;   // the download counter belongs to the pack's own progress bar
					string have256;
					using (FileStream f = File.OpenRead(zip)) have256 = Convert.ToHexString(await SHA256.HashDataAsync(f));
					if (!string.Equals(have256, part.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(part.Name + " does not match its checksum - nothing was changed");
					using (ZipArchive za = ZipFile.OpenRead(zip))
					{
						foreach (ZipArchiveEntry entry in za.Entries)
						{
							if (entry.FullName.EndsWith("/")) continue;
							string dest = Path.GetFullPath(Path.Combine(unpacked, entry.FullName));
							if (!dest.StartsWith(unpackedFull, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("an entry of the update points outside its folder: " + entry.FullName);
							Directory.CreateDirectory(Path.GetDirectoryName(dest));
							entry.ExtractToFile(dest, overwrite: true);
						}
					}
				}
				// All of it is here and checked: now over the installed files.
				int copied = 0;
				foreach (string file in Directory.EnumerateFiles(unpacked, "*", SearchOption.AllDirectories).ToList())
				{
					string dest = Path.Combine(target, Path.GetRelativePath(unpacked, file));
					Directory.CreateDirectory(Path.GetDirectoryName(dest));
					File.Copy(file, dest, overwrite: true);
					copied++;
				}
				WriteRevision(target, revision);
				Log.Write(LogChannel.General, "textures: HD pack updated to revision " + revision + " (" + copied + " file(s))");
			}
			finally
			{
				try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch (Exception) { }
			}
		}

		/// <summary>Settings > HD textures: pack.json fetched again whatever was answered before. With the mod's folder there already the panel asks
		/// first (Stage.Confirm: the folder is deleted before the new pack goes in); without it, the usual offer. A failure is said (Stage.Failed).</summary>
		public static void Reinstall() => Fetch(true);

		private static void Fetch(bool manual)
		{
			lock (_sync)
			{
				if (Now == Stage.Checking || Now == Stage.Downloading || Now == Stage.Verifying || Now == Stage.Unpacking) return;
				Now = Stage.Checking; Error = null; _replace = false; Manual = manual;
			}
			Task.Run(async () =>
			{
				try
				{
					string json = await ReadText(Source, CancellationToken.None);
					Pack pack = Parse(json, Source);
					if (pack.Parts.Count == 0) throw new InvalidDataException("pack.json lists no parts");
					Found = pack;
					bool there = manual && Directory.Exists(Path.Combine(ModsFolder.Beside(AppContext.BaseDirectory), pack.Folder));
					Now = there ? Stage.Confirm : Stage.Offer;
					Log.Write(LogChannel.General, "textures: HD pack " + pack.Version + (there ? " found, asking before it replaces the installed one (" : " offered (") + (pack.Size / 1048576) + " MB to download)");
				}
				catch (Exception ex)
				{
					// At the start (offline, or no release yet): said nowhere. Asked for from Settings: said.
					if (manual) { Error = Plain(ex); Now = Stage.Failed; }
					else Now = Stage.Idle;
					Log.Write(LogChannel.General, "textures: pack not offered - " + Chain(ex));
				}
			});
		}

		private static Pack Parse(string json, string source)
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			Pack pack = new Pack { Version = Str(root, "version") ?? "", Folder = Str(root, "folder") ?? DefaultFolder };
			if (pack.Folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || pack.Folder.StartsWith(".")) pack.Folder = DefaultFolder;
			pack.Revision = Math.Max(1, (int)Num(root, "revision"));
			pack.Size = Num(root, "size");
			pack.InstalledSize = Num(root, "installedSize");
			if (root.TryGetProperty("parts", out JsonElement parts))
			{
				foreach (JsonElement e in parts.EnumerateArray())
				{
					Part part = new Part { Name = Str(e, "name") ?? "", Url = Str(e, "url"), Sha256 = Str(e, "sha256") ?? "", Size = Num(e, "size") };
					if (part.Name.Length == 0 || part.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
					part.Url ??= Beside(source, part.Name);
					pack.Parts.Add(part);
				}
			}
			if (pack.Size <= 0) pack.Size = pack.Parts.Sum(p => p.Size);
			if (root.TryGetProperty("duplicates", out JsonElement dups) && dups.ValueKind == JsonValueKind.Object)
			{
				foreach (JsonProperty d in dups.EnumerateObject())
				{
					string to = d.Value.GetString();
					// Names only: nothing with a path in it is ever written outside the textures folder.
					if (!string.IsNullOrEmpty(to) && SafeName(d.Name) && SafeName(to)) pack.Duplicates[d.Name] = to;
				}
			}
			return pack;
		}

		private static bool SafeName(string name) => name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains("..");

		private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
		private static long Num(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : 0;

		/// <summary>A file beside pack.json, in the same form (a URL, or a path).</summary>
		private static string Beside(string source, string name)
		{
			if (IsLocal(source)) return Path.Combine(Path.GetDirectoryName(LocalPath(source)) ?? ".", name);
			return source.Substring(0, source.LastIndexOf('/') + 1) + name;
		}

		private static bool IsLocal(string where) => where != null && (where.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || (!where.StartsWith("http:", StringComparison.OrdinalIgnoreCase) && !where.StartsWith("https:", StringComparison.OrdinalIgnoreCase)));
		private static string LocalPath(string where) => where.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? new Uri(where).LocalPath : where;

		/// <summary>
		/// The HTTP client. On Android the default is the platform's own stack (AndroidMessageHandler); "managed" asks for .NET's
		/// own instead, the second try when the first could not connect (some devices' networks only let one of them through).
		/// </summary>
		private static HttpClient Client(bool managed = false)
		{
			HttpClient http = managed ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true, ConnectTimeout = TimeSpan.FromSeconds(20) }) : new HttpClient();
			http.DefaultRequestHeaders.UserAgent.ParseAdd("OpenFF3-Enhanced/" + Updates.Current.ToString(3));
			return http;
		}

		private static async Task<string> ReadText(string url, CancellationToken token)
		{
			if (IsLocal(url)) return await File.ReadAllTextAsync(LocalPath(url), token);
			try
			{
				using HttpClient http = Client();
				http.Timeout = TimeSpan.FromSeconds(15);
				return await http.GetStringAsync(url, token);
			}
			catch (Exception ex) when (CanRetry(ex, token))
			{
				Log.Write(LogChannel.General, "textures: " + url + " - " + Chain(ex) + "; trying again with .NET's own network stack");
				using HttpClient again = Client(true);
				again.Timeout = TimeSpan.FromSeconds(30);
				return await again.GetStringAsync(url, token);
			}
		}

		/// <summary>Android only: a connection that failed is tried once more with the other network stack.</summary>
		private static bool CanRetry(Exception ex, CancellationToken token)
		{
#if ANDROID
			return !token.IsCancellationRequested && (ex is HttpRequestException || ex is System.Net.WebException || ex is IOException);
#else
			return false;
#endif
		}

		/// <summary>An exception and what it came from, each as type and message ("HttpRequestException: Connection failure <- UnknownHostException: ...").</summary>
		private static string Chain(Exception ex)
		{
			System.Text.StringBuilder text = new System.Text.StringBuilder();
			for (int depth = 0; ex != null && depth < 6; depth++, ex = ex.InnerException)
			{
				if (depth > 0) text.Append(" <- ");
				text.Append(ex.GetType().Name).Append(": ").Append(ex.Message);
			}
			return text.ToString();
		}

		/// <summary>The mods folder's name for the pack's mod, as said in the panel that asks before replacing it.</summary>
		public static string FolderName => Found?.Folder ?? DefaultFolder;

		/// <summary>"Not now": no offer until the next start.</summary>
		public static void Later() { Now = Stage.Idle; Manual = false; Log.Write(LogChannel.General, "textures: not now"); }

		/// <summary>"Don't ask again": remembered in settings.json.</summary>
		public static void Decline()
		{
			DisplaySettings.Current.HdTextures = "no";
			try { DisplaySettings.Current.Save(); } catch (Exception) { }
			Now = Stage.Idle; Manual = false;
			Log.Write(LogChannel.General, "textures: declined for good");
		}

		/// <summary>Said back from a failure: the offer again (or nothing, without the pack).</summary>
		public static void Dismiss() { Now = Stage.Idle; Manual = false; }

		public static void Cancel() => _cancel?.Cancel();

		/// <summary>Downloads, checks and unpacks the pack in the background. Done when the mod is in place; the screen then restarts the client.</summary>
		public static void Install(bool replace = false)
		{
			Pack pack = Found;
			if (pack == null) return;
			lock (_sync)
			{
				if (Now == Stage.Downloading || Now == Stage.Verifying || Now == Stage.Unpacking) return;
				Now = Stage.Downloading;
				Error = null;
				_replace = replace;
				Got = 0; Total = pack.Size; Rate = 0; PartNow = 0; PartCount = pack.Parts.Count;
				_cancel = new CancellationTokenSource();
			}
			CancellationToken token = _cancel.Token;
			Task.Run(async () =>
			{
				string work = Path.Combine(Path.GetTempPath(), "OpenFF-textures");
				string mods = ModsFolder.Beside(AppContext.BaseDirectory);
				// A folder beginning with a dot is not a mod (ModsFolder.Load passes it over): the pack is unpacked there and moved in whole.
				string staging = Path.Combine(mods, ".hd-textures-staging");
				try
				{
					Directory.CreateDirectory(mods);
					EnoughRoom(work, pack.Size, mods, pack.InstalledSize);
					if (Directory.Exists(work)) Directory.Delete(work, true);
					Directory.CreateDirectory(work);
					if (Directory.Exists(staging)) Directory.Delete(staging, true);

					List<string> zips = new List<string>();
					for (int i = 0; i < pack.Parts.Count; i++)
					{
						PartNow = i + 1;
						string zip = Path.Combine(work, pack.Parts[i].Name);
						await Download(pack.Parts[i].Url, zip, token);
						zips.Add(zip);
					}

					Now = Stage.Verifying;
					for (int i = 0; i < pack.Parts.Count; i++)
					{
						string wanted = pack.Parts[i].Sha256 ?? "";
						if (wanted.Length == 0) throw new InvalidDataException("pack.json has no checksum for " + pack.Parts[i].Name);
						string have;
						using (FileStream f = File.OpenRead(zips[i])) have = Convert.ToHexString(await SHA256.HashDataAsync(f, token));
						if (!string.Equals(have, wanted, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(pack.Parts[i].Name + " does not match its checksum - nothing was installed");
					}
					Log.Write(LogChannel.General, "textures: " + pack.Parts.Count + " part(s) checked");

					Now = Stage.Unpacking;
					Directory.CreateDirectory(staging);
					string stagingFull = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
					Got = 0; Total = 0;
					foreach (string zip in zips) using (ZipArchive za = ZipFile.OpenRead(zip)) Total += za.Entries.Count;
					Total += pack.Duplicates.Count;
					foreach (string zip in zips)
					{
						using (ZipArchive za = ZipFile.OpenRead(zip))
						{
							foreach (ZipArchiveEntry entry in za.Entries)
							{
								token.ThrowIfCancellationRequested();
								string dest = Path.GetFullPath(Path.Combine(staging, entry.FullName));
								if (!dest.StartsWith(stagingFull, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("an entry of the pack points outside its folder: " + entry.FullName);
								if (entry.FullName.EndsWith("/")) { Directory.CreateDirectory(dest); }
								else
								{
									Directory.CreateDirectory(Path.GetDirectoryName(dest));
									entry.ExtractToFile(dest, overwrite: true);
								}
								Got++;
							}
						}
						File.Delete(zip);
					}
					// The pictures stored once, copied under their other names.
					string textures = Path.Combine(staging, "textures");
					Directory.CreateDirectory(textures);
					foreach (KeyValuePair<string, string> d in pack.Duplicates)
					{
						token.ThrowIfCancellationRequested();
						string from = Path.Combine(textures, d.Value + ".png"), to = Path.Combine(textures, d.Key + ".png");
						if (File.Exists(from) && !File.Exists(to)) File.Copy(from, to);
						Got++;
					}
					File.WriteAllText(Path.Combine(staging, "pack-installed.json"), JsonSerializer.Serialize(new { version = pack.Version, revision = pack.Revision, installed = DateTime.UtcNow.ToString("o") }));

					string target = Path.Combine(mods, pack.Folder);
					if (Directory.Exists(target))
					{
						// A reinstall (asked first): the old files go only now, the new ones are all here and checked.
						if (_replace) { Directory.Delete(target, true); Directory.Move(staging, target); }
						else MoveInto(staging, target);
					}
					else Directory.Move(staging, target);
					try { Directory.Delete(work, true); } catch (Exception) { }
					Log.Write(LogChannel.General, "textures: HD pack " + pack.Version + " installed in " + target);
					Now = Stage.Done;
				}
				catch (OperationCanceledException)
				{
					Cleanup(work, staging);
					Now = Stage.Offer;
					Log.Write(LogChannel.General, "textures: cancelled");
				}
				catch (Exception ex)
				{
					Cleanup(work, staging);
					Error = Plain(ex);
					Now = Stage.Failed;
					Log.Write(LogChannel.General, "textures: install failed - " + Error);
				}
			});
		}

		private static void Cleanup(string work, string staging)
		{
			try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch (Exception) { }
			try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch (Exception) { }
		}

		private static void MoveInto(string from, string to)
		{
			foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).ToList())
			{
				string dest = Path.Combine(to, Path.GetRelativePath(from, file));
				Directory.CreateDirectory(Path.GetDirectoryName(dest));
				File.Move(file, dest, overwrite: true);
			}
			Directory.Delete(from, true);
		}

		/// <summary>The download's room in the temp folder and the unpacked pack's in the mods folder - said before anything is fetched.</summary>
		private static void EnoughRoom(string work, long download, string mods, long installed)
		{
			try
			{
				// OpenFF: the folders themselves, not Path.GetPathRoot: on Linux every path's root is "/", so the room was measured on the
				// system partition (a few GB on a Steam Deck) instead of the disk the game and the pack really live on.
				string a = Existing(work), b = Existing(mods);
				DriveInfo da = new DriveInfo(a), db = new DriveInfo(b);
				long need = installed + 200L * 1048576;
				long tempNeed = download + 100L * 1048576;
				bool same = OperatingSystem.IsWindows()
					? string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase)
					: da.TotalSize == db.TotalSize && string.Equals(da.DriveFormat, db.DriveFormat, StringComparison.Ordinal);
				if (same) { need += download; tempNeed = 0; }
				Log.First(LogChannel.General, "hdtextures-room", 4, () => "hd textures: room " + Gb(db.AvailableFreeSpace) + " GB free in " + b + ", needs " + Gb(need) + " GB; temp " + Gb(da.AvailableFreeSpace) + " GB free in " + a + (same ? " (same disk)" : ", needs " + Gb(tempNeed) + " GB"));
				if (db.AvailableFreeSpace < need) throw new IOException("not enough room in " + b + " - it needs about " + Gb(need) + " GB free");
				if (!same && da.AvailableFreeSpace < tempNeed) throw new IOException("not enough room in " + a + " (the temp folder) - it needs about " + Gb(tempNeed) + " GB free");
			}
			catch (IOException) { throw; }
			catch (Exception) { /* a drive that will not say: carry on */ }
		}

		/// <summary>The nearest folder that exists at or above path (a folder not made yet has no disk to ask).</summary>
		private static string Existing(string path)
		{
			string p = Path.GetFullPath(path);
			while (!string.IsNullOrEmpty(p) && !Directory.Exists(p)) p = Path.GetDirectoryName(p);
			return string.IsNullOrEmpty(p) ? Path.GetPathRoot(Path.GetFullPath(path)) : p;
		}

		private static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

		private static async Task Download(string url, string to, CancellationToken token)
		{
			System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
			long lastBytes = Got;
			double lastTime = 0;
			Stream source;
			HttpClient http = null;
			HttpResponseMessage response = null;
			if (IsLocal(url)) source = File.OpenRead(LocalPath(url));
			else
			{
				try
				{
					http = Client();
					http.Timeout = Timeout.InfiniteTimeSpan;
					response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
				}
				catch (Exception ex) when (CanRetry(ex, token))
				{
					Log.Write(LogChannel.General, "textures: " + url + " - " + Chain(ex) + "; trying again with .NET's own network stack");
					http?.Dispose();
					http = Client(true);
					http.Timeout = Timeout.InfiniteTimeSpan;
					response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
				}
				response.EnsureSuccessStatusCode();
				source = await response.Content.ReadAsStreamAsync(token);
			}
			try
			{
				using FileStream file = File.Create(to);
				byte[] buffer = new byte[1 << 17];
				int throttle = Options.GetInt("update-throttle", 0);
				while (true)
				{
					int read = await source.ReadAsync(buffer, 0, buffer.Length, token);
					if (read == 0) break;
					await file.WriteAsync(buffer, 0, read, token);
					Got += read;
					if (throttle > 0) await Task.Delay((int)(read * 1000L / (throttle * 1024L)), token);
					double now = clock.Elapsed.TotalSeconds;
					if (now - lastTime >= 0.5)
					{
						double rate = (Got - lastBytes) / (now - lastTime);
						Rate = Rate <= 0 ? rate : Rate * 0.6 + rate * 0.4;
						lastBytes = Got; lastTime = now;
					}
				}
			}
			finally
			{
				source.Dispose();
				response?.Dispose();
				http?.Dispose();
			}
		}

		private static string Plain(Exception ex)
		{
			// The innermost message is the real cause ("Unable to resolve host ..."); the outer one is only "Connection failure".
			Exception root = ex;
			while (root.InnerException != null) root = root.InnerException;
			string why = root != ex && !string.IsNullOrEmpty(root.Message) ? ex.Message + ": " + root.Message : ex.Message;
			return ex is HttpRequestException || ex is TaskCanceledException || ex is System.Net.WebException ? "could not reach GitHub (" + why + ")" : ex.Message;
		}
	}
}
