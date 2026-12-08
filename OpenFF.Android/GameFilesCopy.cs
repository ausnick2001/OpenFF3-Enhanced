// "Game files not found" helper: the player picks the Final Fantasy III folder with Android's own folder picker and
// it is copied into /sdcard/OpenFF3/FF3 (which survives reinstalls). Walks the picked tree through the document provider,
// so it works for any folder the picker can open (Download, an SD card, a USB stick).
using System;
using System.Collections.Generic;
using System.IO;
using Android.Content;
using Android.Database;
using Android.Provider;
using AndroidLog = Android.Util.Log;

namespace OpenFF.Client
{
	internal static class GameFilesCopy
	{
		private sealed class Entry { public string Id, Name; public bool Dir; public long Size; }
		private sealed class FileItem { public string Id, Rel; public long Size; }

		private static List<Entry> List(ContentResolver cr, Android.Net.Uri tree, string docId)
		{
			List<Entry> list = new List<Entry>();
			Android.Net.Uri children = DocumentsContract.BuildChildDocumentsUriUsingTree(tree, docId);
			string[] cols = { DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName, DocumentsContract.Document.ColumnMimeType, DocumentsContract.Document.ColumnSize };
			using (ICursor c = cr.Query(children, cols, null, null, null))
			{
				if (c == null) return list;
				while (c.MoveToNext())
					list.Add(new Entry { Id = c.GetString(0), Name = c.GetString(1) ?? "", Dir = c.GetString(2) == DocumentsContract.Document.MimeTypeDir, Size = c.IsNull(3) ? 0 : c.GetLong(3) });
			}
			return list;
		}

		/// <summary>The folder (its document id) that holds both "files" and "sound": the picked one, or one inside it (two levels down at most).
		/// When several qualify (a Download folder with an older copy and a newer one), the one with the most files wins. Null when none.</summary>
		public static string FindRoot(ContentResolver cr, Android.Net.Uri tree, string docId, int depth = 2)
		{
			List<string> found = new List<string>();
			FindRoots(cr, tree, docId, depth, found);
			if (found.Count == 0) return null;
			string best = found[0]; int bestCount = -1;
			foreach (string id in found)
			{
				List<FileItem> items = new List<FileItem>();
				Walk(cr, tree, id, "", items);
				AndroidLog.Info("OpenFF3", "game files: candidate folder " + id + " holds " + items.Count + " files");
				if (items.Count > bestCount) { bestCount = items.Count; best = id; }
			}
			AndroidLog.Info("OpenFF3", "game files: copying from " + best);
			return best;
		}

		private static void FindRoots(ContentResolver cr, Android.Net.Uri tree, string docId, int depth, List<string> found)
		{
			List<Entry> entries = List(cr, tree, docId);
			bool files = entries.Exists(e => e.Dir && e.Name.Equals("files", StringComparison.OrdinalIgnoreCase));
			bool sound = entries.Exists(e => e.Dir && e.Name.Equals("sound", StringComparison.OrdinalIgnoreCase));
			if (files && sound) { found.Add(docId); return; }
			if (depth > 0)
				foreach (Entry e in entries)
					if (e.Dir) FindRoots(cr, tree, e.Id, depth - 1, found);
		}

		private static void Walk(ContentResolver cr, Android.Net.Uri tree, string docId, string rel, List<FileItem> into)
		{
			foreach (Entry e in List(cr, tree, docId))
			{
				if (e.Name.StartsWith(".trashed-", StringComparison.Ordinal) || e.Name.EndsWith(".part", StringComparison.Ordinal)) continue;
				string path = rel.Length == 0 ? e.Name : rel + "/" + e.Name;
				if (e.Dir) Walk(cr, tree, e.Id, path, into);
				else into.Add(new FileItem { Id = e.Id, Rel = path, Size = e.Size });
			}
		}

		/// <summary>What a copy did: how many files the picked folder holds, how many were written, how many were already there, and the ones that failed (name and reason).</summary>
		internal sealed class CopyResult { public int Listed, Copied, Skipped; public List<string> Failed = new List<string>(); public string Root; }

		/// <summary>Copies everything under the document into the folder; progress gets a line of text now and then. A file already there with the same size is kept (a copy that was stopped goes on). A file that cannot be copied is noted and the rest carry on.</summary>
		public static CopyResult Copy(ContentResolver cr, Android.Net.Uri tree, string docId, string to, Action<string> progress)
		{
			CopyResult result = new CopyResult { Root = docId };
			progress("Looking at the files...");
			List<FileItem> items = new List<FileItem>();
			Walk(cr, tree, docId, "", items);
			result.Listed = items.Count;
			long total = 0; foreach (FileItem i in items) total += i.Size;
			long done = 0; int n = 0;
			DateTime last = DateTime.MinValue;
			foreach (FileItem item in items)
			{
				n++;
				try
				{
					string dest = Path.Combine(to, item.Rel.Replace('/', Path.DirectorySeparatorChar));
					Directory.CreateDirectory(Path.GetDirectoryName(dest));
					if (File.Exists(dest) && item.Size > 0 && new FileInfo(dest).Length == item.Size) { done += item.Size; result.Skipped++; continue; }
					Android.Net.Uri doc = DocumentsContract.BuildDocumentUriUsingTree(tree, item.Id);
					// Written straight into place. (Writing a ".part" and moving it over an older file made Android keep the old file as
					// ".trashed-..." and, for some files, lose the new one: seen on an RG 406V.) A file stopped half way has the wrong size, so the next copy does it again.
					using (Stream input = cr.OpenInputStream(doc))
					{
						if (input == null) throw new IOException("the folder's provider would not open it");
						using (FileStream output = new FileStream(dest, FileMode.Create, FileAccess.Write))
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
					result.Copied++;
				}
				catch (Exception e)
				{
					result.Failed.Add(item.Rel + ": " + e.Message);
					AndroidLog.Error("OpenFF3", "copying " + item.Rel + ": " + e);
				}
			}
			progress("Done.");
			return result;
		}

		private static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.0");
	}
}
