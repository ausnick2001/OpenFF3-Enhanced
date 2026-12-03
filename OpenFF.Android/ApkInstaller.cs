// Installs a downloaded update: the .apk goes to Android's package installer in a session; the system then asks the
// player to confirm (and, the first time, to allow installs from this app), replaces the app and closes it.
using System;
using System.IO;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidLog = Android.Util.Log;

namespace OpenFF.Client
{
	internal static class ApkInstaller
	{
		public static void Install(Activity activity, string apk)
		{
			PackageManager pm = activity.PackageManager;
			if (Build.VERSION.SdkInt >= BuildVersionCodes.O && !pm.CanRequestPackageInstalls())
			{
				// Not allowed yet: open the screen that allows it; the update is offered again next start (or Check now).
				try { activity.StartActivity(new Intent(Android.Provider.Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse("package:" + activity.PackageName))); }
				catch (Exception e) { AndroidLog.Error("OpenFF3", "install permission: " + e); }
				throw new InvalidOperationException("Allow installs from OpenFF3 on the screen that opened, then update again");
			}
			PackageInstaller installer = pm.PackageInstaller;
			PackageInstaller.SessionParams prm = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
			int id = installer.CreateSession(prm);
			using (PackageInstaller.Session session = installer.OpenSession(id))
			{
				long length = new FileInfo(apk).Length;
				using (Stream to = session.OpenWrite("openff3", 0, length))
				using (FileStream from = File.OpenRead(apk))
				{
					from.CopyTo(to);
					to.Flush();
					session.Fsync(to);
				}
				Intent result = new Intent(activity, typeof(InstallReceiver));
				PendingIntentFlags flags = PendingIntentFlags.UpdateCurrent | (Build.VERSION.SdkInt >= BuildVersionCodes.S ? PendingIntentFlags.Mutable : 0);
				PendingIntent pending = PendingIntent.GetBroadcast(activity, id, result, flags);
				session.Commit(pending.IntentSender);
			}
			Log.Write(LogChannel.General, "updates: " + Path.GetFileName(apk) + " handed to the installer");
		}
	}

	/// <summary>The installer's answer: asks the player to confirm when it needs to, and logs the rest.</summary>
	[BroadcastReceiver(Exported = false)]
	public class InstallReceiver : BroadcastReceiver
	{
		public override void OnReceive(Context context, Intent intent)
		{
			int status = intent.GetIntExtra(PackageInstaller.ExtraStatus, -999);
			string message = intent.GetStringExtra(PackageInstaller.ExtraStatusMessage);
			AndroidLog.Info("OpenFF3", "install status " + status + ": " + message);
			if (status == (int)PackageInstallStatus.PendingUserAction)
			{
#pragma warning disable CA1422
				Intent confirm = intent.GetParcelableExtra(Intent.ExtraIntent) as Intent;
#pragma warning restore CA1422
				if (confirm != null)
				{
					confirm.AddFlags(ActivityFlags.NewTask);
					context.StartActivity(confirm);
				}
			}
			else
			{
				try { Log.Write(LogChannel.General, "updates: installer said " + status + " " + message); } catch (Exception) { }
			}
		}
	}
}
