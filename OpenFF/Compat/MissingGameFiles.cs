// Files the game asked for and this install does not have (not MissingFiles, which only logs each name). The chain
// (ContentChain) tells this of every read that found nothing; a name counts only when the release's own list (the same list
// Settings > Check game files uses) has it under files/ or sound/ - the game also probes for names that no install holds - and
// fonts never count. Once five different listed files have been asked for in vain, the game files panel says so over the title,
// once. Nothing is compared against the whole install, so a file the game never reads (an unused font, a language that is not
// played) cannot start a warning.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenFF.Client
{
	internal static class MissingGameFiles
	{
		private const int Needed = 5;
		private static readonly object _lock = new object();
		private static readonly HashSet<string> _asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private static OpenFF.Content.GameFiles.Manifest _list;
		private static bool _tried, _raised;

		/// <summary>Start watching the chain's failed reads (the content is open).</summary>
		public static void Attach() { OpenFF.Content.ContentChain.OnMissing = Noted; }

		private static void Noted(string name)
		{
			if (_raised || string.IsNullOrEmpty(name)) return;
			lock (_lock)
			{
				if (_raised) return;
				string n = name.Replace('\\', '/').TrimStart('/');
				string ext = Path.GetExtension(n).ToLowerInvariant();
				if (ext == ".ttf" || ext == ".ttc" || ext == ".otf") return;
				if (!_tried)
				{
					_tried = true;
					try { if (File.Exists(GameFileCheck.ListPath)) _list = OpenFF.Content.GameFiles.Read(GameFileCheck.ListPath); }
					catch (Exception ex) { Log.Write(LogChannel.General, "game files: the list could not be read: " + ex.Message); }
				}
				if (_list == null || _list.Files == null) return;
				string hit = Find(n);
				if (hit == null || !_asked.Add(hit)) return;
				Log.Write(LogChannel.General, "game files: the game asked for " + hit + ", which this copy of the game does not have (" + _asked.Count + ")");
				if (_asked.Count < Needed) return;
				_raised = true;
				OpenFF.Content.GameFiles.Result result = new OpenFF.Content.GameFiles.Result { Game = _list.Game, Source = _list.Source, Listed = _list.Files.Count };
				result.Missing.AddRange(_asked.OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
				Log.Write(LogChannel.General, "game files: " + _asked.Count + " files the release has were asked for and are not here; the warning is raised");
				GameFileCheck.Raise(result);
			}
		}

		/// <summary>The list's own name for a file asked for by this name (the game says "icon_8dot.NCGR" or "files/icon_8dot.NCGR"), only for the folders OpenFF reads; null when the list has none.</summary>
		private static string Find(string name)
		{
			bool inFolder = name.StartsWith("files/", StringComparison.OrdinalIgnoreCase) || name.StartsWith("sound/", StringComparison.OrdinalIgnoreCase);
			foreach (string candidate in inFolder ? new[] { name } : new[] { "files/" + name, "sound/" + name })
				if (_list.Files.ContainsKey(candidate)) return candidate;
			return null;
		}
	}
}
