// The inn's "Rest here?" box and its Gil box. Steam's WorldDefine holds them at the phone's size: a 224 x 152 panel with
// 40-unit Yes / No rows and a lot of empty space around three short lines, and a 112-unit Gil box round a number a fifth
// of that wide. This makes the question's panel fit what is in it (the free inn's "fb_question" too) and the Gil box fit
// its number, and the question's letters a little smaller. Same bottom edge as before, still in the middle of the screen,
// the Gil box still in the corner. A layout of a mod's own replaces this one afterwards, as it replaces any of the game's.

using System;
using System.Linq;
using System.Xml.Linq;

namespace OpenFF.Client
{
	internal static class InnPrompt
	{
		/// <summary>The question's, Yes's and No's letters against the game's size.</summary>
		public const float K = 0.85f;

		private const int Wide = 144, High = 92, Bottom = 304, ScreenWide = 480;
		private const int ButtonWide = 100, ButtonHigh = 24, ButtonGap = 2;
		private const int MoneyRight = 472, MoneyWide = 64;

		/// <summary>The inn's question and Gil box in the document made smaller. True when the document was changed.</summary>
		public static bool Apply(string file, XDocument doc)
		{
			if (!string.Equals(file, "WorldDefine.xbn", StringComparison.OrdinalIgnoreCase) || doc?.Root == null) return false;
			bool changed = Question(doc, "inn_question", "inn_question_window", "inn_confirm");
			changed |= Question(doc, "fb_question", "fb_question_window", "fb_confirm");
			changed |= Money(doc);
			return changed;
		}

		/// <summary>The letters of the question's texts (its line, Yes, No) at <see cref="K"/>; any other text is left alone.</summary>
		public static void Letter(GlobalScope.menu.Medget owner, GlobalScope.dgs.DGSMessage message)
		{
			if (owner == null || message == null) return;
			string id = owner.parentNode()?._id();
			if (id == "inn_confirm" || id == "fb_confirm") message.Lettering = BattleSizing.Scaled(K);
		}

		private static bool Question(XDocument doc, string screen, string windowId, string confirmId)
		{
			XElement menu = doc.Root.Elements("menu").FirstOrDefault(m => (string)m.Element("name") == screen);
			if (menu == null) return false;
			XElement window = menu.Descendants("frame").FirstOrDefault(f => (string)f.Element("id") == windowId);
			XElement confirm = menu.Descendants("frame").FirstOrDefault(f => (string)f.Element("id") == confirmId);
			if (window == null || confirm == null) return false;
			// Only the game's own size (224 x 152): a copy already changed, or a layout of someone's, stays as it is.
			if (Int(window, "width") != 224 || Int(window, "height") != 152) return false;
			XElement yes = confirm.Elements("frame").FirstOrDefault(f => (string)f.Element("id") == "yes");
			XElement no = confirm.Elements("frame").FirstOrDefault(f => (string)f.Element("id") == "no");
			XElement line = confirm.Elements("frame").FirstOrDefault(f => f.Element("id") == null && f.Element("focus") == null);
			if (yes == null || no == null || line == null) return false;
			int x = (ScreenWide - Wide) / 2, y = Bottom - High;
			foreach (XElement f in new[] { window, confirm })
			{
				Set(f, "x", x); Set(f, "y", y); Set(f, "width", Wide); Set(f, "height", High);
			}
			Set(line, "x", Wide / 2); Set(line, "y", 12);
			int left = (Wide - ButtonWide) / 2, top = 34;
			Set(yes, "x", left); Set(yes, "y", top); Set(yes, "width", ButtonWide); Set(yes, "height", ButtonHigh);
			Set(no, "x", left); Set(no, "y", top + ButtonHigh + ButtonGap); Set(no, "width", ButtonWide); Set(no, "height", ButtonHigh);
			return true;
		}

		/// <summary>The Gil box narrowed to its number, its right edge where it was (the number and "Gil" are right-aligned to it).</summary>
		private static bool Money(XDocument doc)
		{
			XElement menu = doc.Root.Elements("menu").FirstOrDefault(m => (string)m.Element("name") == "inn_question");
			XElement window = menu?.Descendants("frame").FirstOrDefault(f => (string)f.Element("id") == "inn_money_window");
			if (window == null || Int(window, "width") != 112) return false;
			Set(window, "x", MoneyRight - MoneyWide);
			Set(window, "width", MoneyWide);
			return true;
		}

		private static int Int(XElement frame, string name) => int.TryParse((string)frame.Element(name), out int v) ? v : -1;

		private static void Set(XElement frame, string name, int value) => frame.SetElementValue(name, value.ToString());
	}
}
