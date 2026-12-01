// FF3's keyboard keys: which key is which button. The defaults are the keys the game has always had here
// (arrows and WASD, Z / Space / Enter, X / Backspace, C, V, Q, E, Right Ctrl, Right Shift, Left Shift to run,
// Tab to fast-forward, F, F8, F11); the player changes them on the pause menu's Keyboard configuration page
// (Settings > Keyboard configuration...) or in settings.json under "keys", the way the pad's buttons are
// (settings.json's "pad"). Each button holds one to three keys (A has three by default).
//
// What stays fixed: Esc (the client's own menu, and Back in the game's menus), Alt+Enter, F9 and F12 (the screenshots),
// the client's own screens' keys (the pause menu and the mod list steer with arrows, WASD, Enter, Space, Z, X and Backspace
// whatever is set here, so a bad choice can never lock anyone out), and M, which opens the overworld map as well as the Y
// button's key unless the player gave M to a button of their own.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework.Input;

namespace OpenFF.Client
{
	internal static class KeyBindings
	{
		// The game's NDS-style pad register: the bit each pad button has (DesktopInput reads the pad through these).
		private const int PadA = 1, PadB = 2, PadSelect = 4, PadStart = 8, PadRight = 16, PadLeft = 32, PadUp = 64, PadDown = 128, PadR = 256, PadL = 512, PadX = 1024, PadY = 2048;

		/// <summary>The buttons that have keys, in the order the page lists them.</summary>
		public static readonly string[] Ids = { "up", "down", "left", "right", "a", "b", "x", "y", "l", "r", "start", "select", "run", "fast", "auto", "speed", "encounters" };

		private static readonly Dictionary<string, Keys[]> Defaults = new Dictionary<string, Keys[]>
		{
			["up"] = new[] { Keys.Up, Keys.W },
			["down"] = new[] { Keys.Down, Keys.S },
			["left"] = new[] { Keys.Left, Keys.A },
			["right"] = new[] { Keys.Right, Keys.D },
			["a"] = new[] { Keys.Z, Keys.Space, Keys.Enter },
			["b"] = new[] { Keys.X, Keys.Back },
			["x"] = new[] { Keys.C },
			["y"] = new[] { Keys.V },
			["l"] = new[] { Keys.Q },
			["r"] = new[] { Keys.E },
			["start"] = new[] { Keys.RightControl },
			["select"] = new[] { Keys.RightShift },
			["run"] = new[] { Keys.LeftShift },
			["fast"] = new[] { Keys.Tab },
			["auto"] = new[] { Keys.F },
			["speed"] = new[] { Keys.F8 },
			["encounters"] = new[] { Keys.F11 },
		};

		/// <summary>The pad bit each button that is one has.</summary>
		private static readonly Dictionary<string, int> Bits = new Dictionary<string, int>
		{
			["up"] = PadUp, ["down"] = PadDown, ["left"] = PadLeft, ["right"] = PadRight,
			["a"] = PadA, ["b"] = PadB, ["x"] = PadX, ["y"] = PadY, ["l"] = PadL, ["r"] = PadR, ["start"] = PadStart, ["select"] = PadSelect,
		};

		/// <summary>The keys the game keeps for itself: Esc, Alt (Alt+Enter), the Windows keys and the screenshots' F9 and F12.</summary>
		public static bool Reserved(Keys key) =>
			key == Keys.None || key == Keys.Escape || key == Keys.LeftAlt || key == Keys.RightAlt || key == Keys.LeftWindows || key == Keys.RightWindows
			|| key == Keys.Apps || key == Keys.F9 || key == Keys.F12 || key == Keys.PrintScreen;

		// The table as read from settings.json; read again when the settings' dictionary is another one or after a change here.
		private static Dictionary<string, Keys[]> _table;
		private static Dictionary<string, string[]> _source;
		private static (Keys Key, int Bit)[] _pad;

		private static void Invalidate() => _table = null;

		private static Dictionary<string, Keys[]> Table
		{
			get
			{
				Dictionary<string, string[]> source = DisplaySettings.Current?.KeyBinds;
				if (_table == null || !ReferenceEquals(source, _source)) Rebuild(source);
				return _table;
			}
		}

		private static void Rebuild(Dictionary<string, string[]> source)
		{
			_source = source;
			Dictionary<string, Keys[]> table = new Dictionary<string, Keys[]>();
			foreach (string id in Ids)
			{
				Keys[] keys = null;
				if (source != null && source.TryGetValue(id, out string[] names) && names != null)
				{
					List<Keys> list = new List<Keys>();
					foreach (string name in names)
					{
						if (name != null && Enum.TryParse(name.Trim(), true, out Keys key) && Enum.IsDefined(typeof(Keys), key) && !Reserved(key) && !list.Contains(key)) list.Add(key);
					}
					if (list.Count > 0) keys = list.ToArray();
				}
				table[id] = keys ?? Defaults[id];
			}
			List<(Keys Key, int Bit)> pad = new List<(Keys Key, int Bit)>();
			foreach (KeyValuePair<string, int> bit in Bits)
				foreach (Keys key in table[bit.Key]) pad.Add((key, bit.Value));
			_table = table;
			_pad = pad.ToArray();
		}

		/// <summary>The keys a button has.</summary>
		public static Keys[] For(string id) => Table.TryGetValue(id, out Keys[] keys) ? keys : Array.Empty<Keys>();

		/// <summary>Every key that is a pad button (the directions, A, B, X, Y, L, R, Start, Select) and the bit it raises.</summary>
		public static (Keys Key, int Bit)[] PadTable
		{
			get { _ = Table; return _pad; }
		}

		/// <summary>Whether a key of the button is down, in the keyboard's own state.</summary>
		public static bool Down(string id, KeyboardState keys)
		{
			foreach (Keys key in For(id)) if (keys.IsKeyDown(key)) return true;
			return false;
		}

		/// <summary>Whether a key of the button is held by a scripted drive (--drive).</summary>
		public static bool Injected(string id)
		{
			foreach (Keys key in For(id)) if (DesktopInput.Injected.Contains(key)) return true;
			return false;
		}

		/// <summary>Whether a key of the button is down, in the keyboard's state or a drive's.</summary>
		public static bool DownOrInjected(string id, KeyboardState keys) => Down(id, keys) || Injected(id);

		/// <summary>Whether the player has given the key to any button.</summary>
		public static bool IsBound(Keys key)
		{
			foreach (string id in Ids) if (Array.IndexOf(For(id), key) >= 0) return true;
			return false;
		}

		/// <summary>The keys a settings.json's "keys" holds, with every button present: the names it had that are keys the game can use, else the defaults.</summary>
		public static Dictionary<string, string[]> Normalise(Dictionary<string, string[]> source)
		{
			Rebuild(source);   // reads it as it would be used
			Dictionary<string, string[]> result = new Dictionary<string, string[]>();
			foreach (string id in Ids) result[id] = _table[id].Select(k => k.ToString()).ToArray();
			_source = null;     // the caller's dictionary is the new one: read again from it
			_table = null;
			return result;
		}

		/// <summary>Every button back on its default keys.</summary>
		public static void Reset()
		{
			DisplaySettings.Current.KeyBinds = Normalise(null);
			Invalidate();
		}

		/// <summary>How many keys a button holds on the Keyboard configuration page.</summary>
		public const int MaxKeys = 3;

		/// <summary>
		/// Gives a button a key in one of its slots (0 to MaxKeys - 1): the key that was there is replaced and the button's other
		/// keys stay. A key the button already has in another slot swaps places with it. A key another button has is taken from it;
		/// that button keeps its other keys, or with none takes the key this slot had (or, with none to spare, its own default), so
		/// no button is left with nothing; otherId says which button lost the key, null for none.
		/// </summary>
		public static void Bind(string id, Keys key, int slot, out string otherId)
		{
			otherId = null;
			DisplaySettings settings = DisplaySettings.Current;
			settings.KeyBinds ??= Normalise(null);
			List<Keys> list = For(id).Take(MaxKeys).ToList();
			Keys replaced = slot < list.Count ? list[slot] : Keys.None;
			int at = list.IndexOf(key);
			if (at >= 0 && at != slot)
			{
				if (slot < list.Count) { list[at] = list[slot]; list[slot] = key; }
				else { list.RemoveAt(at); list.Add(key); }
			}
			else if (at < 0)
			{
				if (slot < list.Count) list[slot] = key; else list.Add(key);
			}
			Dictionary<string, Keys[]> next = new Dictionary<string, Keys[]>();
			foreach (string other in Ids) next[other] = For(other);
			foreach (string other in Ids)
			{
				if (other == id || Array.IndexOf(next[other], key) < 0) continue;
				Keys[] left = next[other].Where(k => k != key).ToArray();
				if (left.Length == 0)
				{
					Keys spare = replaced != Keys.None && replaced != key ? replaced : list.FirstOrDefault(k => k != key);
					if (spare == Keys.None) spare = Defaults[other].FirstOrDefault(k => k != key);
					left = spare == Keys.None ? Defaults[other] : new[] { spare };
				}
				next[other] = left;
				otherId ??= other;
			}
			next[id] = list.ToArray();
			Store(settings, next);
		}

		/// <summary>Takes one key (a slot) from a button that has at least two; false when it has only one (a button always keeps a key).</summary>
		public static bool Clear(string id, int slot)
		{
			Keys[] mine = For(id);
			if (mine.Length < 2 || slot >= mine.Length) return false;
			Dictionary<string, Keys[]> next = new Dictionary<string, Keys[]>();
			foreach (string other in Ids) next[other] = For(other);
			next[id] = mine.Where((k, i) => i != slot).Take(MaxKeys).ToArray();
			Store(DisplaySettings.Current, next);
			return true;
		}

		private static void Store(DisplaySettings settings, Dictionary<string, Keys[]> next)
		{
			Dictionary<string, string[]> saved = new Dictionary<string, string[]>();
			foreach (string each in Ids) saved[each] = next[each].Select(k => k.ToString()).ToArray();
			settings.KeyBinds = saved;
			Invalidate();
		}

		/// <summary>A button's keys as the page shows them: "Z / Space / Enter".</summary>
		public static string Describe(string id) => string.Join(" / ", For(id).Select(Name));

		/// <summary>The key the hints name for a button on the keyboard (Ui.KeyName): the game's usual words while the button has its default keys (Enter, Esc...), else its first key.</summary>
		public static string HintName(Ui.PadButton button)
		{
			string id;
			string usual;
			switch (button)
			{
				case Ui.PadButton.A: id = "a"; usual = "Enter"; break;
				case Ui.PadButton.B: id = "b"; usual = "Esc"; break;
				case Ui.PadButton.X: id = "x"; usual = "C"; break;
				case Ui.PadButton.Y: id = "y"; usual = "V"; break;
				case Ui.PadButton.Start: return "Esc";   // Esc opens the client's menu whatever Start's own key is
				case Ui.PadButton.L: id = "l"; usual = "Q"; break;
				default: id = "r"; usual = "E"; break;
			}
			Keys[] keys = For(id);
			if (keys.SequenceEqual(Defaults[id]) || keys.Length == 0) return usual;
			return Name(keys[0]);
		}

		/// <summary>The key auto battle is on, as its hint names it: the first of its keys (F by default).</summary>
		public static string AutoName()
		{
			Keys[] keys = For("auto");
			return keys.Length == 0 ? "F" : Name(keys[0]);
		}

		/// <summary>A key's name for a person: "Right Ctrl", "Backspace", "Page Up", "Num 5".</summary>
		public static string Name(Keys key)
		{
			if (key >= Keys.D0 && key <= Keys.D9) return ((int)key - (int)Keys.D0).ToString();
			if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return "Num " + ((int)key - (int)Keys.NumPad0);
			switch (key)
			{
				case Keys.Back: return "Backspace";
				case Keys.Escape: return "Esc";
				case Keys.Up: return "Up arrow";
				case Keys.Down: return "Down arrow";
				case Keys.Left: return "Left arrow";
				case Keys.Right: return "Right arrow";
				case Keys.LeftControl: return "Left Ctrl";
				case Keys.RightControl: return "Right Ctrl";
				case Keys.LeftShift: return "Left Shift";
				case Keys.RightShift: return "Right Shift";
				case Keys.OemComma: return ",";
				case Keys.OemPeriod: return ".";
				case Keys.OemQuestion: return "/";
				case Keys.OemSemicolon: return ";";
				case Keys.OemQuotes: return "'";
				case Keys.OemOpenBrackets: return "[";
				case Keys.OemCloseBrackets: return "]";
				case Keys.OemPipe: return "\\";
				case Keys.OemMinus: return "-";
				case Keys.OemPlus: return "=";
				case Keys.OemTilde: return "`";
				case Keys.Add: return "Num +";
				case Keys.Subtract: return "Num -";
				case Keys.Multiply: return "Num *";
				case Keys.Divide: return "Num /";
				case Keys.Decimal: return "Num .";
				default: return Regex.Replace(key.ToString(), "(?<=[a-z0-9])(?=[A-Z])", " ");
			}
		}
	}
}
