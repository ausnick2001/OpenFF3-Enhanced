// "Game files not found" helper: the player picks the Final Fantasy III folder with Android's own folder picker and
// it is copied into /sdcard/OpenFF3/FF3 (which survives reinstalls). Walks the picked tree through the document provider,
// so it works for any folder the picker can open (Download, an SD card, a USB stick).
using System;
using System.Collections.Generic;
using System.IO;
using Android.Content;
using Android.Database;
using Android.Provider;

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

		/// <summary>The folder (its document id) that holds both "files" and "sound": the picked one, or one inside it (two levels down at most). Null when none.</summary>
		public static string FindRoot(ContentResolver cr, Android.Net.Uri tree, string docId, int depth = 2)
		{
			List<Entry> entries = List(cr, tree, docId);
			bool files = entries.Exists(e => e.Dir && e.Name.Equals("files", StringComparison.OrdinalIgnoreCase));
			bool sound = entries.Exists(e => e.Dir && e.Name.Equals("sound", StringComparison.OrdinalIgnoreCase));
			if (files && sound) return docId;
			if (depth > 0)
				foreach (Entry e in entries)
					if (e.Dir) { string r = FindRoot(cr, tree, e.Id, depth - 1); if (r != null) return r; }
			return null;
		}

		private static void Walk(ContentResolver cr, Android.Net.Uri tree, string docId, string rel, List<FileItem> into)
		{
			foreach (Entry e in List(cr, tree, docId))
			{
				string path = rel.Length == 0 ? e.Name : rel + "/" + e.Name;
				if (e.Dir) Walk(cr, tree, e.Id, path, into);
				else into.Add(new FileItem { Id = e.Id, Rel = path, Size = e.Size });
			}
		}

		/// <summary>Copies everything under the document into the folder; progress gets a line of text now and then. A file already there with the same size is kept (a copy that was stopped goes on).</summary>
		public static void Copy(ContentResolver cr, Android.Net.Uri tree, string docId, string to, Action<string> progress)
		{
			progress("Looking at the files...");
			List<FileItem> items = new List<FileItem>();
			Walk(cr, tree, docId, "", items);
			long total = 0; foreach (FileItem i in items) total += i.Size;
			long done = 0; int n = 0;
			DateTime last = DateTime.MinValue;
			foreach (FileItem item in items)
			{
				string dest = Path.Combine(to, item.Rel.Replace('/', Path.DirectorySeparatorChar));
				Directory.CreateDirectory(Path.GetDirectoryName(dest));
				n++;
				if (!(File.Exists(dest) && item.Size > 0 && new FileInfo(dest).Length == item.Size))
				{
					string part = dest + ".part";
					Android.Net.Uri doc = DocumentsContract.BuildDocumentUriUsingTree(tree, item.Id);
					using (Stream input = cr.OpenInputStream(doc))
					using (FileStream output = File.Create(part))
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
					File.Move(part, dest, true);
				}
				else done += item.Size;
			}
			progress("Done.");
		}

		private static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.0");
	}
}
