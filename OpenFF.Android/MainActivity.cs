// The Android entry (steps 2-4 of claude/android-port-plan.md): finds the game's files, points the program's
// "beside the exe" folder at a writable one, starts the game the way Program.Main does on the desktop, and shows
// the error on screen if it cannot. A first attempt: expect crashes to read from `adb logcat -s OpenFF3 AndroidRuntime`
// and from logs\ff3.log in the app folder (/sdcard/OpenFF3/app/logs).
using System;
using System.IO;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.GamerServices;
using AndroidLog = Android.Util.Log;

namespace OpenFF.Client
{
	[Activity(Label = "OpenFF3 Enhanced", MainLauncher = true, Exported = true,
		ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard | ConfigChanges.ScreenLayout | ConfigChanges.UiMode,
		ScreenOrientation = ScreenOrientation.SensorLandscape,
		LaunchMode = LaunchMode.SingleTask,
		Theme = "@android:style/Theme.Material.NoActionBar.Fullscreen")]
	public class MainActivity : AndroidGameActivity
	{
		private const string Tag = "OpenFF3";

		protected override void OnCreate(Bundle savedInstanceState)
		{
			base.OnCreate(savedInstanceState);
			AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
			{
				AndroidLog.Error(Tag, "unhandled: " + e.ExceptionObject);
				try { Log.Write(LogChannel.General, "unhandled: " + e.ExceptionObject); } catch (Exception) { }
			};
			try
			{
				Start();
			}
			catch (Exception e)
			{
				AndroidLog.Error(Tag, "start failed: " + e);
				try { Log.Write(LogChannel.General, "start failed: " + e); } catch (Exception) { }
				Say("OpenFF3 Enhanced\n\nIt did not start:\n\n" + e.GetType().Name + ": " + e.Message + "\n\n" + FirstLines(e.StackTrace, 8));
			}
		}

		private void Start()
		{
			// Where the game's files are, in this order: the app's media folder (Android/media/<id>/FF3: no permission
			// needed, and adb and a PC over USB may write there), then the app's files folder (Android/data/<id>/files/FF3).
			string media = null;
			try { Java.IO.File[] dirs = GetExternalMediaDirs(); if (dirs != null && dirs.Length > 0 && dirs[0] != null) media = dirs[0].AbsolutePath; }
			catch (Exception e) { AndroidLog.Error(Tag, "media folder: " + e); }
			string files = GetExternalFilesDir(null)?.AbsolutePath ?? FilesDir.AbsolutePath;
			// Last, a copy that survives an uninstall: /sdcard/OpenFF3/FF3 (read in place, so "All files access" is needed, asked for below).
			string kept = Path.Combine(Android.OS.Environment.ExternalStorageDirectory.AbsolutePath, "OpenFF3", "FF3");
			string[] candidates = media != null ? new[] { Path.Combine(media, "FF3"), Path.Combine(files, "FF3"), kept } : new[] { Path.Combine(files, "FF3"), kept };
			// The program keeps its logs, settings, saves, mods and Data beside the exe: here that is a folder it can write
			// (and a PC can reach over USB). Set before anything asks AppContext.BaseDirectory.
			// It lives in /sdcard/OpenFF3/app so a reinstall does not wipe the mods (the HD pack), logs and settings.
			string app = Path.Combine(Android.OS.Environment.ExternalStorageDirectory.AbsolutePath, "OpenFF3", "app");
			_userData = Path.Combine(app, "userdata");

			// Saves and settings are copied to /sdcard/OpenFF3-backup when the game is left and copied back when they are gone
			// (a reinstall that uninstalls first empties the media folder). Needs "All files access", asked for here.
			if (!HaveAllFiles)
			{
				try { StartActivity(new Intent(Android.Provider.Settings.ActionManageAppAllFilesAccessPermission, Android.Net.Uri.Parse("package:" + PackageName))); }
				catch (Exception e) { AndroidLog.Error(Tag, "all files access: " + e); }
				Say("OpenFF3 Enhanced\n\nTo keep your saves safe across reinstalls, allow \"All files access\" for this app on the screen that just opened, then open the game again.");
				return;
			}
			// "Move game data": where the data lives is read first (a move chosen in the OpenFF3 menu runs now, before anything is opened).
			_root = ControlFolder;
			string moved = MovedRoot(out bool cardMissing, out string movedPath);
			if (cardMissing) { ShowCardMissing(movedPath); return; }
			if (moved != null)
			{
				_root = moved;
				app = Path.Combine(moved, "app");
				kept = Path.Combine(moved, "FF3");
				string[] widened = new string[candidates.Length + 1];
				widened[0] = kept;
				Array.Copy(candidates, 0, widened, 1, candidates.Length);
				candidates = widened;
				_userData = Path.Combine(app, "userdata");
			}
			_app = app;
			if (File.Exists(PendingFile) && RunPendingMove(app, candidates)) return;
			Directory.CreateDirectory(app);
			AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", app + Path.DirectorySeparatorChar);
			try { RestoreUserData(); } catch (Exception e) { AndroidLog.Error(Tag, "restoring saves: " + e); }

			string gameFolder = null;
			foreach (string c in candidates)
			{
				try { if (Directory.Exists(c) && OpenFF.Content.ContentChain.Looks(c)) { gameFolder = c; break; } }
				catch (Exception e) { AndroidLog.Error(Tag, "looking in " + c + ": " + e); }
			}
			if (gameFolder == null)
			{
				_kept = kept; _alt = candidates[0];
				AskForGameFiles(null);
				return;
			}

			ExtractAssets(app);
			FixAppFiles(app);
			FixPackTextures(app);

			// A copy that lacks files the release has crashes at the first scene that needs one (a missing dialogue file, say): say so now.
			string[] gone = MissingFiles(gameFolder, app);
			if (gone != null && gone.Length > 0 && !IncompleteAccepted(app, gone))
			{
				_kept = gameFolder; _alt = candidates[0];
				ShowIncomplete(app, gone);
				return;
			}

			Options.Parse(new[] { "--content=" + gameFolder });
			Log.Initialise();
			Log.Write(LogChannel.General, "android: game files " + gameFolder + ", app folder " + app + ", " + Build.Manufacturer + " " + Build.Model + " (Android " + Build.VERSION.Release + ")");

			string contentRoot = ContentLocator.FindContentRoot();
			if (contentRoot == null) throw new InvalidOperationException("the game files in " + gameFolder + " were not accepted");
			GameFiles.BaseDirectory = Directory.GetParent(contentRoot).FullName;
			Directory.SetCurrentDirectory(GameFiles.BaseDirectory);

			Game1 game = new Game1();
			game.Content.RootDirectory = contentRoot;
			GraphicsDeviceManager gdm = GlobalScope.m_Graphics.GetGraphicsDeviceManager();
			gdm.GraphicsProfile = GraphicsProfile.HiDef;
			gdm.IsFullScreen = true;
			gdm.SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
			DisplayMode screen = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
			gdm.PreferredBackBufferWidth = Math.Max(screen.Width, screen.Height);
			gdm.PreferredBackBufferHeight = Math.Min(screen.Width, screen.Height);
			DisplaySettings.Load();
			DisplaySettings.Current.Mode = "borderless";   // no windows here: the picture fills the screen (a windowed size from an earlier build is dropped)
			gdm.DeviceCreated += delegate
			{
				PresentationParameters pp = gdm.GraphicsDevice.PresentationParameters;
				Log.Write(LogChannel.General, string.Format("device: {0}x{1} colour={2} depth={3} msaa={4}", pp.BackBufferWidth, pp.BackBufferHeight, pp.BackBufferFormat, pp.DepthStencilFormat, pp.MultiSampleCount));
			};
			game.Window.Title = GameProfile.Title;
			game.InactiveSleepTime = TimeSpan.Zero;

			// The desktop's components that make sense here; the updater, the texture offers, the mod list, the pause
			// menu, the screenshot grabber and the debug overlay wait for later steps.
			PauseMenu.MoveGameData = AskMoveGameData;   // the OpenFF3 menu's "Move game data" row
			Pointer.SingleScreen = () => !DualScreenSpike.Active;   // the field's Map and Menu buttons show on a single screen
			DesktopInput.Attach(game);
			TextEntry.Attach(game);
			ModListScreen.Attach(game);   // the title's entries (Play opening FMV, Mods)
			PauseMenu.Attach(game);       // the client's menu: Esc, or the pad's Start held
			QolIndicator.Attach(game);
			PerfOverlay.Attach(game);
			TouchGear.Attach(game);   // the gear that opens the OpenFF3 menu on a touch screen
			PartyFeed.Attach(game);   // the party for the second screen
			BattleFeed.Attach(game);   // the battle's command menu for the second screen
			Notices.Attach(game);
			AbilitiesMenu.Attach(game);
			SaveFilePicker.Attach(game);   // the save file list in front of Save and Load
			QuestLogScreen.Attach(game);   // the side quest log (the OpenFF3 Menu's Quest log row)
			AutoBattleHint.Attach(game);
			DamagePopups.Attach(game);
			TurnOrderBar.Attach(game);
			ListLines.Attach(game);
			ModDraw.Attach(game);
			EngineInput.Attach(game);
			Minimap.Attach(game);
			// Updates: a newer release's .apk on GitHub is offered on the title and handed to Android's installer.
			try { string vn = PackageManager.GetPackageInfo(PackageName, 0).VersionName; if (Version.TryParse(vn, out Version av)) Updates.AndroidVersion = av; }
			catch (Exception e) { AndroidLog.Error(Tag, "version: " + e); }
			Updates.InstallPackage = apk => ApkInstaller.Install(this, apk);
			UpdateScreen.Attach(game);
			Updates.CheckAtStart();
			// The HD textures, offered on the title when no mod carries them, and the pack's updates (the download is the same as the desktop's).
			TexturesScreen.Attach(game);
			HdTextures.CheckAtStart();
			HdTextures.UpdateAtStart();
			// Tried 2026-12-04 and taken out: DisplayTiming.AndroidRefresh = () => WindowManager.DefaultDisplay.RefreshRate; held the frames to the screen's refresh, but the late frames stayed and it felt off.
			HitchLog.Extra = () => "; screen " + WindowManager.DefaultDisplay.RefreshRate.ToString("0.#") + " Hz; second screen " + (DualScreenSpike.Active ? "on" : "off");
			HitchLog.Attach(game);   // frame times in the log: any frame over 40 ms, and a summary every 10 s
			Gamer.SignalLocalSignIn();
			Log.Write(LogChannel.General, "content root: " + contentRoot);

			SetContentView((View)game.Services.GetService(typeof(View)));
			DualScreenSpike.AttachEnd(game, app);
			DualScreenSpike.Schedule(this, app);   // only when /sdcard/OpenFF3/app/dualscreen-spike exists
			game.Run();
		}

		private string _userData;

		// ---- Move game data: the app folder and the game files to another place (an SD card) ------------------------------
		// /sdcard/OpenFF3 keeps two small control files whatever happens: data-location.txt (the new place, when there is one)
		// and move-pending.txt (a move waiting for the next start). The data itself is in <root>/app and <root>/FF3.
		private string _root, _app;
		private const int MoveRequest = 4712;

		private static string ControlFolder { get { return Path.Combine(Android.OS.Environment.ExternalStorageDirectory.AbsolutePath, "OpenFF3"); } }
		private static string LocationFile { get { return Path.Combine(ControlFolder, "data-location.txt"); } }
		private static string PendingFile { get { return Path.Combine(ControlFolder, "move-pending.txt"); } }

		/// <summary>The folder the game data was moved to, or null for the usual place. missing is true when it was moved but that folder cannot be found now (the card is out).</summary>
		private static string MovedRoot(out bool missing, out string path)
		{
			missing = false; path = null;
			try
			{
				if (!File.Exists(LocationFile)) return null;
				path = File.ReadAllText(LocationFile).Trim();
				if (path.Length == 0) return null;
				if (!Directory.Exists(path)) { missing = true; return null; }
				return path;
			}
			catch (Exception e) { AndroidLog.Error(Tag, "reading the data location: " + e); return null; }
		}

		private static bool SamePlace(string a, string b)
		{
			return string.Equals(Path.GetFullPath(a).TrimEnd('/'), Path.GetFullPath(b).TrimEnd('/'), StringComparison.Ordinal);
		}

		private static bool IsInside(string child, string parent)
		{
			return Path.GetFullPath(child).StartsWith(Path.GetFullPath(parent).TrimEnd('/') + "/", StringComparison.Ordinal);
		}

		/// <summary>The path of a folder the picker returned ("primary:Folder" is the phone's storage, "1A2B-3C4D:Folder" an SD card); null when it cannot be reached as a path.</summary>
		private static string FolderOf(Android.Net.Uri tree)
		{
			try
			{
				string id = Android.Provider.DocumentsContract.GetTreeDocumentId(tree);
				int colon = id.IndexOf(':');
				if (colon <= 0) return null;
				string volume = id.Substring(0, colon), rel = id.Substring(colon + 1);
				string path;
				if (volume == "raw") path = rel;
				else
				{
					string baseDir = volume == "primary" ? Android.OS.Environment.ExternalStorageDirectory.AbsolutePath : "/storage/" + volume;
					path = rel.Length == 0 ? baseDir : Path.Combine(baseDir, rel);
				}
				return Directory.Exists(path) ? path : null;
			}
			catch (Exception e) { AndroidLog.Error(Tag, "folder path: " + e); return null; }
		}

		/// <summary>The OpenFF3 menu's row: asks Android's folder picker where to move the game data to.</summary>
		private void AskMoveGameData()
		{
			RunOnUiThread(() =>
			{
				// Already moved: the way back to the usual place is offered first (the folder picker cannot choose the top of the phone's storage).
				if (_root != null && !SamePlace(_root, ControlFolder))
				{
					Android.App.AlertDialog.Builder ask = new Android.App.AlertDialog.Builder(this);
					ask.SetTitle("Move game data");
					ask.SetMessage("The game data is now in:\n\n" + _root + "\n\nMove it back to the phone's own storage (the original place), or to another folder?");
					ask.SetPositiveButton("Move back", (sender, args) => ConfirmMove(ControlFolder));
					ask.SetNeutralButton("Another folder", (sender, args) => StartMovePicker());
					ask.SetNegativeButton("Cancel", (sender, args) => { });
					ask.Show();
					return;
				}
				StartMovePicker();
			});
		}

		private void StartMovePicker()
		{
			try { StartActivityForResult(new Intent(Intent.ActionOpenDocumentTree), MoveRequest); }
			catch (Exception e) { AndroidLog.Error(Tag, "folder picker (move): " + e); Notices.Post("This device has no folder picker."); }
		}

		/// <summary>A folder was picked for the move: checked, then confirmed; on yes the move is written down and the game closes (the move itself runs at the next start, when nothing is open).</summary>
		private void HandleMovePick(Android.Net.Uri tree)
		{
			string folder = FolderOf(tree);
			if (folder == null) { Notices.Post("That folder cannot be used. Pick one on the phone or on the SD card."); return; }
			string target = Path.Combine(folder, "OpenFF3");
			string here = _root ?? ControlFolder;
			if (SamePlace(target, here)) { Notices.Post("The game data is already in that folder."); return; }
			if (IsInside(target, here) || IsInside(here, target)) { Notices.Post("Pick a folder that is not inside the game data folder."); return; }
			try
			{
				Directory.CreateDirectory(target);
				string probe = Path.Combine(target, ".write-test");
				File.WriteAllText(probe, "x");
				File.Delete(probe);
			}
			catch (Exception e) { AndroidLog.Error(Tag, "move target not writable: " + e); Notices.Post("The game cannot write to that folder."); return; }
			ConfirmMove(target);
		}

		/// <summary>Asks the player to confirm a move to target; on yes the move is written down, a message says the game is closing, and it closes (the move runs at the next start).</summary>
		private void ConfirmMove(string target)
		{
			string here = _root ?? ControlFolder;
			Android.App.AlertDialog.Builder box = new Android.App.AlertDialog.Builder(this);
			box.SetTitle("Move game data");
			box.SetMessage("The game files, HD textures, mods, settings and saves will be moved to:\n\n" + target
				+ "\n\nThe game closes now and the move runs when you open it again. It can take several minutes: keep the phone charged and the game open until it says it is done. A backup of your saves stays on the phone's own storage.");
			box.SetPositiveButton("Move", (sender, args) =>
			{
				try
				{
					File.WriteAllText(PendingFile, target);
					AndroidLog.Info(Tag, "move game data: " + here + " -> " + target + " at the next start");
				}
				catch (Exception e) { AndroidLog.Error(Tag, "writing the move request: " + e); Notices.Post("The move could not be started."); return; }
				Say("OpenFF3 Enhanced\n\nThe game is closing now.\n\nOpen it again to start the move.");
				new Handler(Looper.MainLooper).PostDelayed(() => Restart.CloseApp("moving the game data"), 2500);
			});
			box.SetNegativeButton("Cancel", (sender, args) => { });
			box.Show();
		}

		/// <summary>Runs the move written down by the menu. Returns true when it showed a screen of its own (the game must not start); false when there was nothing to do.</summary>
		private bool RunPendingMove(string app, string[] candidates)
		{
			string target = "";
			try { target = File.ReadAllText(PendingFile).Trim(); } catch (Exception e) { AndroidLog.Error(Tag, "reading the move request: " + e); }
			if (target.Length == 0 || SamePlace(target, _root))
			{
				try { File.Delete(PendingFile); } catch (Exception) { }
				return false;
			}
			string gameSource = null;
			foreach (string c in candidates)
			{
				try { if (Directory.Exists(c) && OpenFF.Content.ContentChain.Looks(c)) { gameSource = c; break; } }
				catch (Exception e) { AndroidLog.Error(Tag, "looking in " + c + ": " + e); }
			}
			TextView progress = new TextView(this) { Text = "Moving the game data...", TextSize = 18, Gravity = GravityFlags.Center, KeepScreenOn = true };
			progress.SetTextColor(Android.Graphics.Color.White);
			progress.SetBackgroundColor(Android.Graphics.Color.Rgb(20, 28, 60));
			progress.SetPadding(48, 48, 48, 48);
			SetContentView(progress);
			string newApp = Path.Combine(target, "app"), newGame = Path.Combine(target, "FF3");
			System.Threading.Tasks.Task.Run(() =>
			{
				DataMove.Result result = DataMove.Run(new[] { (app, newApp), (gameSource, newGame) },
					line => RunOnUiThread(() => progress.Text = "Moving the game data to\n" + target + "\n\n" + line + "\n\nPlease keep this screen open."));
				if (!result.Ok)
				{
					AndroidLog.Error(Tag, "move failed: " + result.Message);
					RunOnUiThread(() => Screen("OpenFF3 Enhanced\n\nThe game data could not be moved.\n\n" + result.Message,
						MakeButton("Try again", delegate { RunPendingMove(app, candidates); }),
						MakeButton("Cancel the move", delegate
						{
							try { File.Delete(PendingFile); } catch (Exception e) { AndroidLog.Error(Tag, "cancelling the move: " + e); }
							Restart.CloseApp("move cancelled");
						}),
						MakeButton("Close", delegate { Restart.CloseApp("move failed"); })));
					return;
				}
				// The new copy is complete: use it from now on, then take the old one away.
				try
				{
					if (SamePlace(target, ControlFolder)) { if (File.Exists(LocationFile)) File.Delete(LocationFile); }
					else File.WriteAllText(LocationFile, target);
					File.Delete(PendingFile);
				}
				catch (Exception e)
				{
					AndroidLog.Error(Tag, "writing the new data location: " + e);
					RunOnUiThread(() => Screen("OpenFF3 Enhanced\n\nThe game data was copied but the new place could not be remembered:\n\n" + e.Message + "\n\nNothing was removed from the old place.",
						MakeButton("Close", delegate { Restart.CloseApp("move: location not saved"); })));
					return;
				}
				RunOnUiThread(() => progress.Text = "Removing the old copy...");
				DataMove.RemoveOld(app, gameSource);
				AndroidLog.Info(Tag, "game data moved to " + target + " (" + result.Message + ")");
				RunOnUiThread(() => Screen("OpenFF3 Enhanced\n\nThe game data is now in:\n" + target + "\n\nThe game needs to close now. Open it again to play.",
					MakeButton("OK", delegate { Restart.CloseApp("game data moved"); })));
			});
			return true;
		}

		/// <summary>The data was moved to a place that is not there now (the SD card is out): nothing is created in its stead.</summary>
		private void ShowCardMissing(string path)
		{
			Screen("OpenFF3 Enhanced\n\nYour game data was moved to:\n" + path + "\n\nbut that folder cannot be found now. If it is on an SD card, put the card back and open the game again."
				+ "\n\nOr use the phone's own storage again: the game will then ask for the game files and the HD textures once more (the saves are kept in a backup on the phone).",
				MakeButton("Close", delegate { Restart.CloseApp("data location missing"); }),
				MakeButton("Use the phone's storage", delegate
				{
					try { File.Delete(LocationFile); } catch (Exception e) { AndroidLog.Error(Tag, "forgetting the data location: " + e); }
					Restart.CloseApp("data location forgotten");
				}));
		}

		private static bool HaveAllFiles { get { return Build.VERSION.SdkInt < BuildVersionCodes.R || Android.OS.Environment.IsExternalStorageManager; } }

		private static string BackupFolder { get { return Path.Combine(Android.OS.Environment.ExternalStorageDirectory.AbsolutePath, "OpenFF3-backup", "userdata"); } }

		private static bool HasFiles(string dir) { return Directory.Exists(dir) && Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length > 0; }

		private static void CopyFolder(string from, string to)
		{
			foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
			{
				string target = Path.Combine(to, Path.GetRelativePath(from, file));
				Directory.CreateDirectory(Path.GetDirectoryName(target));
				File.Copy(file, target, true);
			}
		}

		private void RestoreUserData()
		{
			if (!HasFiles(_userData) && HasFiles(BackupFolder)) { CopyFolder(BackupFolder, _userData); AndroidLog.Info(Tag, "saves restored from " + BackupFolder); }
		}

		private void BackUpUserData()
		{
			try { if (_userData != null && HaveAllFiles && HasFiles(_userData)) CopyFolder(_userData, BackupFolder); }
			catch (Exception e) { AndroidLog.Error(Tag, "backing up saves: " + e); }
		}

		protected override void OnPause() { BackUpUserData(); base.OnPause(); }

		/// <summary>Copies the program's own Data (menus, hud, ui, the Steam cell geometry...), the fonts and the pad pictures out of the APK into the app folder, once per install.</summary>
		private void ExtractAssets(string app)
		{
			string marker = Path.Combine(app, ".assets-installed");
			string stamp = PackageManager.GetPackageInfo(PackageName, 0).LastUpdateTime.ToString();
			try { if (File.Exists(marker) && File.ReadAllText(marker) == stamp && Directory.Exists(Path.Combine(app, "Data")) && Directory.Exists(Path.Combine(app, "fonts"))) { Log.Write(LogChannel.General, "android: Data already copied for this install (" + stamp + ")"); return; } } catch (Exception) { }
			Log.Write(LogChannel.General, "android: copying Data, fonts and pad-icons out of the APK (" + stamp + ")");
			foreach (string folder in new[] { "Data", "fonts", "pad-icons" })
			{
				try { CopyAsset(folder, Path.Combine(app, folder)); }
				catch (Exception e) { Log.Write(LogChannel.General, "android: copying " + folder + ": " + e.Message); }
			}
			File.WriteAllText(marker, stamp);
		}

		/// <summary>
		/// The HD pack's own copy of a texture that is wrong (PackFixes in the APK, one PNG per sheet) replaced with the right one, at every start:
		/// only in a mod folder that already has a textures folder, and only where the file differs in size (so it is cheap once done).
		/// </summary>
		private void FixPackTextures(string app)
		{
			try
			{
				string[] names = Assets.List("PackFixes");
				string mods = Path.Combine(app, "mods");
				if (names == null || names.Length == 0 || !Directory.Exists(mods)) return;
				foreach (string mod in Directory.GetDirectories(mods))
				{
					string textures = Path.Combine(mod, "textures");
					if (!Directory.Exists(textures)) continue;
					foreach (string name in names)
					{
						string target = Path.Combine(textures, name);
						byte[] fixedCopy;
						using (Stream input = Assets.Open("PackFixes/" + name))
						using (MemoryStream held = new MemoryStream()) { input.CopyTo(held); fixedCopy = held.ToArray(); }
						if (File.Exists(target) && new FileInfo(target).Length == fixedCopy.Length) continue;
						string temp = target + ".tmp";
						File.WriteAllBytes(temp, fixedCopy);
						File.Delete(target);
						File.Move(temp, target);
						Log.Write(LogChannel.General, "android: the HD pack's " + name + " replaced with the fixed copy");
					}
				}
			}
			catch (Exception e) { Log.Write(LogChannel.General, "android: fixing the pack's textures: " + e.Message); }
		}

		/// <summary>
		/// Files of the program's own that must be on the phone as the APK has them, put there at every start (not only at the first start after an
		/// install: that copy is skipped when its marker matches): the shipped pictures in Data/BuiltInFiles and the touch gear's picture. A file is
		/// written only where it is missing or a different size.
		/// </summary>
		private void FixAppFiles(string app)
		{
			foreach (string asset in new[] { "Data/BuiltInFiles", "Data/ui/gear-button.png" })
			{
				try { CopyIfDifferent(asset, Path.Combine(app, asset.Replace('/', Path.DirectorySeparatorChar))); }
				catch (Exception e) { Log.Write(LogChannel.General, "android: fixing " + asset + ": " + e.Message); }
			}
		}

		private void CopyIfDifferent(string assetPath, string target)
		{
			string[] children = Assets.List(assetPath);
			if (children != null && children.Length > 0)
			{
				Directory.CreateDirectory(target);
				foreach (string child in children) CopyIfDifferent(assetPath + "/" + child, Path.Combine(target, child));
				return;
			}
			byte[] bytes;
			using (Stream input = Assets.Open(assetPath))
			using (MemoryStream held = new MemoryStream()) { input.CopyTo(held); bytes = held.ToArray(); }
			if (File.Exists(target) && new FileInfo(target).Length == bytes.Length) return;
			Directory.CreateDirectory(Path.GetDirectoryName(target));
			string temp = target + ".tmp";
			File.WriteAllBytes(temp, bytes);
			if (File.Exists(target)) File.Delete(target);
			File.Move(temp, target);
			Log.Write(LogChannel.General, "android: " + assetPath + " put in place (" + bytes.Length + " bytes)");
		}

		private void CopyAsset(string assetPath, string target)
		{
			string[] children = Assets.List(assetPath);
			if (children != null && children.Length > 0)
			{
				Directory.CreateDirectory(target);
				foreach (string child in children) CopyAsset(assetPath + "/" + child, Path.Combine(target, child));
				return;
			}
			using (Stream input = Assets.Open(assetPath))
			using (FileStream output = File.Create(target)) input.CopyTo(output);
		}

		// ---- An incomplete copy of the game: found before the game starts -----------------------------------------------
		/// <summary>The files of the release's list (files/ and sound/) that the folder lacks; null when there is no list or it cannot be read. Only looks that each file is there (no hashing: a second or two).</summary>
		private static string[] MissingFiles(string gameFolder, string app)
		{
			try
			{
				string list = Path.Combine(app, "Data", "game-files", "ff3-steam.json.gz");
				if (!File.Exists(list)) return null;
				OpenFF.Content.GameFiles.Manifest m = OpenFF.Content.GameFiles.Read(list);
				System.Collections.Generic.List<string> gone = new System.Collections.Generic.List<string>();
				foreach (string rel in m.Files.Keys)
				{
					if (!rel.StartsWith("files/", StringComparison.OrdinalIgnoreCase) && !rel.StartsWith("sound/", StringComparison.OrdinalIgnoreCase)) continue;
					if (!File.Exists(Path.Combine(gameFolder, rel))) gone.Add(rel);
				}
				gone.Sort(StringComparer.Ordinal);
				AndroidLog.Info(Tag, "game files: " + gone.Count + " of the release's files are missing from " + gameFolder);
				return gone.ToArray();
			}
			catch (Exception e) { AndroidLog.Error(Tag, "checking the game files: " + e); return null; }
		}

		private static string Signature(string[] gone)
		{
			System.Text.StringBuilder s = new System.Text.StringBuilder().Append(gone.Length);
			for (int i = 0; i < gone.Length && i < 20; i++) s.Append('|').Append(gone[i]);
			return s.ToString();
		}

		/// <summary>The player chose "Play anyway" for exactly this set of missing files (a different set asks again).</summary>
		private static bool IncompleteAccepted(string app, string[] gone)
		{
			try { string f = Path.Combine(app, "game-files-accepted.txt"); return File.Exists(f) && File.ReadAllText(f) == Signature(gone); }
			catch (Exception) { return false; }
		}

		private void ShowIncomplete(string app, string[] gone)
		{
			string sample = "";
			for (int i = 0; i < gone.Length && i < 3; i++) sample += "\n" + gone[i];
			string text = "OpenFF3 Enhanced\n\nYour copy of Final Fantasy III is incomplete.\n\n" + gone.Length + " files the game needs are missing from:\n" + _kept
				+ "\n\nfor example:" + sample + "\n\nThe game would crash when it reaches them (often at the very start). Copy the whole \"Final Fantasy III\" folder again, the one that holds \"files\" and \"sound\".";
			Screen(text,
				MakeButton("Find the folder and copy it again", delegate
				{
					try { StartActivityForResult(new Intent(Intent.ActionOpenDocumentTree), PickRequest); }
					catch (Exception e) { AndroidLog.Error(Tag, "folder picker: " + e); ShowIncomplete(app, gone); }
				}),
				MakeButton("Play anyway", delegate
				{
					try { File.WriteAllText(Path.Combine(app, "game-files-accepted.txt"), Signature(gone)); } catch (Exception e) { AndroidLog.Error(Tag, "remembering the choice: " + e); }
					Restart.CloseApp("incomplete game files accepted");
				}),
				MakeButton("Close", delegate { Restart.CloseApp("incomplete game files"); }));
		}

		private void Say(string text)
		{
			TextView view = new TextView(this);
			view.Text = text;
			view.TextSize = 16;
			view.Gravity = GravityFlags.Center;
			view.SetTextColor(Android.Graphics.Color.White);
			view.SetBackgroundColor(Android.Graphics.Color.Rgb(20, 28, 60));
			view.SetPadding(48, 48, 48, 48);
			SetContentView(view);
		}

		// ---- "Game files not found": offer to find them on the device and copy them -------------------------------------
		private const int PickRequest = 4711;
		private string _kept, _alt;

		private Button MakeButton(string label, Action act)
		{
			Button b = new Button(this) { Text = label };
			b.Click += delegate { act(); };
			return b;
		}

		private void Screen(string text, params Button[] buttons)
		{
			LinearLayout box = new LinearLayout(this) { Orientation = Orientation.Vertical };
			box.SetBackgroundColor(Android.Graphics.Color.Rgb(20, 28, 60));
			box.SetPadding(48, 48, 48, 48);
			box.SetGravity(GravityFlags.Center);
			TextView view = new TextView(this) { Text = text, TextSize = 16, Gravity = GravityFlags.Center };
			view.SetTextColor(Android.Graphics.Color.White);
			box.AddView(view);
			foreach (Button b in buttons) { b.Focusable = true; box.AddView(b); }
			SetContentView(box);
			if (buttons.Length > 0) buttons[0].RequestFocus();
		}

		private void AskForGameFiles(string problem, bool cancelled = false)
		{
			string text = "OpenFF3 Enhanced\n\n" + (cancelled ? "No folder was picked." : "Game files not found.") + "\n\n" + (problem != null ? problem + "\n\n" : "")
				+ "Please place your \"Final Fantasy III\" folder (the one that holds \"files\" and \"sound\") into:\n" + _kept
				+ "\n\nIf the files are already on this device, would you like to find them and copy them now?";
			Screen(text,
				MakeButton("Yes, find them", delegate
				{
					try
					{
						Intent pick = new Intent(Intent.ActionOpenDocumentTree);
						StartActivityForResult(pick, PickRequest);
					}
					catch (Exception e) { AndroidLog.Error(Tag, "folder picker: " + e); AskForGameFiles("This device has no folder picker."); }
				}),
				MakeButton("No", delegate
				{
					Say("OpenFF3 Enhanced\n\nGame files not found.\n\nCopy the Final Fantasy III (Steam) game folder, the one that holds the \"files\" and \"sound\" folders, into:\n" + _kept + "\n\n(that folder survives a reinstall; " + _alt + " is also looked in)\n\nThen open the game again.");
				}));
		}

		protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
		{
			base.OnActivityResult(requestCode, resultCode, data);
			if (requestCode == MoveRequest)
			{
				if (resultCode == Result.Ok && data?.Data != null) HandleMovePick(data.Data);
				return;
			}
			if (requestCode != PickRequest) return;
			if (resultCode != Result.Ok || data?.Data == null) { AskForGameFiles(null, true); return; }
			Android.Net.Uri tree = data.Data;
			TextView progress = new TextView(this) { Text = "Looking in that folder...", TextSize = 18, Gravity = GravityFlags.Center, KeepScreenOn = true };
			progress.SetTextColor(Android.Graphics.Color.White);
			progress.SetBackgroundColor(Android.Graphics.Color.Rgb(20, 28, 60));
			progress.SetPadding(48, 48, 48, 48);
			SetContentView(progress);
			System.Threading.Tasks.Task.Run(() =>
			{
				try
				{
					string rootId = GameFilesCopy.FindRoot(ContentResolver, tree, Android.Provider.DocumentsContract.GetTreeDocumentId(tree));
					if (rootId == null) { RunOnUiThread(() => AskForGameFiles("That folder has no \"files\" and \"sound\" folders in it. Pick the Final Fantasy III folder itself.")); return; }
					Directory.CreateDirectory(_kept);
					GameFilesCopy.CopyResult result = GameFilesCopy.Copy(ContentResolver, tree, rootId, _kept, line => RunOnUiThread(() => progress.Text = "Copying the game files\n\n" + line + "\n\nPlease keep this screen open."));
					// Checked straight away: a copy that says "done" must not be followed by an "incomplete" screen with no explanation.
					string app = _app ?? Path.Combine(Android.OS.Environment.ExternalStorageDirectory.AbsolutePath, "OpenFF3", "app");
					string[] still = MissingFiles(_kept, app);
					WriteCopyReport(app, result, still);
					if (result.Failed.Count > 0 || (still != null && still.Length > 0))
					{
						string more = "";
						if (still != null) for (int i = 0; i < still.Length && i < 3; i++) more += "\n" + still[i];
						for (int i = 0; i < result.Failed.Count && i < 3; i++) more += "\nfailed: " + result.Failed[i];
						int nMissing = still == null ? 0 : still.Length;
						string said = "OpenFF3 Enhanced\n\nThe folder chosen did not contain the missing " + (nMissing == 1 ? "file" : "files") + ". The folder may not have copied to your device correctly.\n\nCheck that the whole Final Fantasy III folder was copied from your PC, then pick it again."
							+ "\n\n" + nMissing + " missing, " + result.Failed.Count + " could not be copied (" + result.Listed + " files were found in the folder you picked)." + more
							+ "\n\nA report is in " + Path.Combine(app, "logs", "copy-report.txt");
						RunOnUiThread(() => Screen(said,
							MakeButton("Pick the folder again", delegate
							{
								try { StartActivityForResult(new Intent(Intent.ActionOpenDocumentTree), PickRequest); }
								catch (Exception e) { AndroidLog.Error(Tag, "folder picker: " + e); }
							}),
							MakeButton("Close", delegate { Restart.CloseApp("game files still incomplete after the copy"); })));
						return;
					}
					// Starting the game a second time in this session leaves a blank screen: the app closes and is opened again.
					RunOnUiThread(() => Screen("OpenFF3 Enhanced\n\nThe game files are copied.\n\nThe game needs to close now. Open it again to play.",
						MakeButton("OK", delegate { Restart.CloseApp("game files copied"); })));
				}
				catch (Exception e)
				{
					AndroidLog.Error(Tag, "copying game files: " + e);
					RunOnUiThread(() => AskForGameFiles("The copy stopped: " + e.Message));
				}
			});
		}

		/// <summary>A note of what the last copy did (where it copied from, how many files, what failed, what is still missing), for a bug report.</summary>
		private static void WriteCopyReport(string app, GameFilesCopy.CopyResult r, string[] still)
		{
			try
			{
				string dir = Path.Combine(app, "logs");
				Directory.CreateDirectory(dir);
				System.Text.StringBuilder sb = new System.Text.StringBuilder();
				sb.AppendLine(DateTime.Now.ToString("s") + " copy report");
				sb.AppendLine("picked folder (document id): " + r.Root);
				sb.AppendLine("found " + r.Listed + ", copied " + r.Copied + ", already there " + r.Skipped + ", failed " + r.Failed.Count);
				for (int i = 0; i < r.Failed.Count && i < 50; i++) sb.AppendLine("  failed: " + r.Failed[i]);
				sb.AppendLine("still missing after the copy: " + (still == null ? "not checked" : still.Length.ToString()));
				if (still != null) for (int i = 0; i < still.Length && i < 50; i++) sb.AppendLine("  missing: " + still[i]);
				File.AppendAllText(Path.Combine(dir, "copy-report.txt"), sb.ToString() + "\n");
			}
			catch (Exception e) { AndroidLog.Error(Tag, "copy report: " + e); }
		}

		private static string FirstLines(string text, int count)
		{
			if (string.IsNullOrEmpty(text)) return "";
			string[] lines = text.Split('\n');
			return string.Join("\n", lines, 0, Math.Min(count, lines.Length));
		}
	}
}
