// The side quest log: the Esc menu's "Quest log" row (only while a game is loaded). The game's six letter-writers (Topapa, Takka,
// Sara, Cid, the Four Old Men, Alus - the PC version's replacement for Mognet mail) start the optional quests; this screen reads
// what the game already keeps (the letters' state, the story flags, the Bestiary, the kill and treasure counts) and shows which
// quests have started, what is done and what is left. Nothing is changed by it.
//
// Spoilers: a quest whose letters have not all been read is shown as "????" with only its NEXT required step (and, for letters,
// what the next letter needs). Once its letters are read the quest is named; the story and the full step list are shown only
// when "details" is on (Enter cycles off / steps / full; saved in settings.json as questDetails, off by default). "Steps" adds the
// ticked step list; "full" also tells the story and how to finish the quest.
//
//   Side quests tab   the list on the left (started quests; Tab / Y adds the unstarted ones), the lit quest on the right.
//   Optional bosses   the optional bosses and chests, ticked when beaten (Left / Right, or L / R on a pad, switch tab).
//
// A letter's bracket counts the letters read; once what the next one needs is met it says to talk to Mog (with the right party leader).
// Where each flag and letter condition comes from: the project's side-quest notes (the engine's own checks in MNEvent.cs).
// Drawn like the mod list: the game's own font and a SpriteBatch panel in the 800x480 text space (centred 16:9 frame on a wide window).

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace OpenFF.Client
{
	// Inside namespace OpenFF these names mean OpenFF's own types; the aliases (declared here, so they win) keep the XNA ones.
	using Color = Microsoft.Xna.Framework.Color;
	using Game = Microsoft.Xna.Framework.Game;
	using GameTime = Microsoft.Xna.Framework.GameTime;

	internal sealed class QuestLogScreen : DrawableGameComponent
	{
		public static QuestLogScreen Instance { get; private set; }
		public static bool IsOpen => Instance != null && Instance._open;

		private enum Status { Locked, Started, Done }

		private sealed class Step
		{
			public string Text;
			public Func<bool> Done;
			/// <summary>Said in brackets after the text ("3/4, next letter unlocks at 25% Bestiary").</summary>
			public Func<string> Info;

			public string Line() { string info = Info?.Invoke(); return string.IsNullOrEmpty(info) ? Text : Text + " (" + info + ")"; }
		}

		/// <summary>What a letter needs: shown until Met (when known) is true; then the step says to talk to Mog.</summary>
		private sealed class Need
		{
			public string Text;
			public Func<bool> Met;
		}

		private static Need N(string text, Func<bool> met = null) => new Need { Text = text, Met = met };

		private sealed class Quest
		{
			/// <summary>How many leading steps are letter chains (all shown, if not done, while the quest is still hidden).</summary>
			public int LetterSteps = 1;
			public IEnumerable<Step> Hidden => Steps.Take(LetterSteps).Where(s => !StepDone(s));
			/// <summary>A step is done when its own test says so or the whole quest is (a finished quest has done every step, whatever its flags now say).</summary>
			public bool StepDone(Step step) => Finished() || step.Done();
			public string Name, Hint, Story;
			public Func<bool> Started, Finished, Revealed;
			public List<Step> Steps = new List<Step>();
			public Status State => Finished() ? Status.Done : Started() ? Status.Started : Status.Locked;
			/// <summary>The quest is named (and its story may be shown): its letters are read, or it is done.</summary>
			public bool Known => Finished() || Revealed();
			public Step Next => Steps.FirstOrDefault(s => !StepDone(s));
		}

		private sealed class Boss
		{
			public string Name, Where;
			public Func<bool> Done;
			public Func<string> Count;
		}

		private bool _open, _bossTab;
		private int _selected;
		private KeyboardState _previousKeys;
		private int _previousPad;
		private long _openedAt;
		private MouseState _previousMouse;
		private SpriteBatch _batch;
		/// <summary>The footer's tappable boxes in the 800x480 text space, set each draw: 0 details, 1 list unstarted, 2 previous tab, 3 next tab, 4 back prompt, 5 the Back button in the footer's corner on a touch screen (empty when not shown).</summary>
		private readonly Rectangle[] _footBoxes = new Rectangle[6];
		private readonly HashSet<Keys> _injectedBefore = new HashSet<Keys>();
		private List<Quest> _quests;
		private List<Boss> _bosses;

		private static bool ShowAll { get => DisplaySettings.Current.QuestShowAll; set => DisplaySettings.Current.QuestShowAll = value; }
		private static int Details { get => DisplaySettings.Current.QuestDetails; set => DisplaySettings.Current.QuestDetails = value; }

		private QuestLogScreen(Game game) : base(game)
		{
			DrawOrder = int.MaxValue - 5;
			UpdateOrder = int.MaxValue - 5;
		}

		public static void Attach(Game game)
		{
			Instance = new QuestLogScreen(game);
			game.Components.Add(Instance);
		}

		public static void Open()
		{
			if (Instance == null || Instance._open) return;
			Instance.Build();
			Instance._selected = 0;
			Instance._open = true;
			Instance._previousKeys = Keyboard.GetState();
			Instance._previousMouse = Pointer.GetState();
			Instance._previousPad = DesktopInput.RawPadBits();
			Instance._injectedBefore.Clear();
			foreach (Keys k in DesktopInput.Injected) Instance._injectedBefore.Add(k);
			Instance._openedAt = Environment.TickCount64;
			Log.Write(LogChannel.General, "quest log: opened");
		}

		private void Close()
		{
			_open = false;
			try { DisplaySettings.Current.Save(); } catch (Exception) { }
			Log.Write(LogChannel.General, "quest log: closed");
		}

		// ---- what the game keeps ----

		private static bool Flag(uint bank, uint index)
		{
			try { return GlobalScope.FlagManager.singleton().get(bank, index) != 0; } catch (Exception) { return false; }
		}

		private static GlobalScope.mognet.NPCMailState Mail(int letter)
		{
			try { return GlobalScope.mognet.MNNPCMailData.getSingleton().getNPCMailState(letter); } catch (Exception) { return GlobalScope.mognet.NPCMailState.NPC_MAIL_ERR; }
		}

		private static bool Arrived(int letter)
		{
			var s = Mail(letter);
			return s == GlobalScope.mognet.NPCMailState.NPC_MAIL_NOT_READ || s == GlobalScope.mognet.NPCMailState.NPC_MAIL_YET_READ;
		}

		private static int Gil()
		{
			try { return (int)GlobalScope.pl.PlayerParty.instance().gold().get(); } catch (Exception) { return 0; }
		}

		private static bool Read(int letter) => Mail(letter) == GlobalScope.mognet.NPCMailState.NPC_MAIL_YET_READ;

		private static bool HasImportantItem(short id)
		{
			try
			{
				for (int i = 0; i < 64; i++)
				{
					var item = GlobalScope.pl.PlayerParty.instance().item().importantItem(i);
					if (item.itemId() == id && item.itemNumber() > 0) return true;
				}
			}
			catch (Exception) { }
			return false;
		}

		private static int BestiaryPercent()
		{
			try { return GlobalScope.spl.MonsterBook.getMonsterRate(); } catch (Exception) { return 0; }
		}

		private static int Kills()
		{
			try { return GlobalScope.pl.PlayerParty.instance().mania().enemyBreakNumber().get(); } catch (Exception) { return 0; }
		}

		private static int TreasurePercent()
		{
			try { return GlobalScope.pl.PlayerParty.instance().mania().treasureHuntRate().get(); } catch (Exception) { return 0; }
		}

		/// <summary>A job at level 99 shows as one of the important items 5218-5240 (the engine's own test for the Old Men's last letter).</summary>
		private static bool HasJobMaster()
		{
			for (short id = 5218; id <= 5240; id++) if (HasImportantItem(id)) return true;
			return false;
		}

		private static string Of(params bool[] each) => each.Count(b => b) + " of " + each.Length;

		/// <summary>A step for a writer's chain of letters (first..last): read when the last is read; its bracket says how many are read
		/// and, when the next letter has not come, what it needs (needs[k] is what letter first+k needs; the party leader is named when
		/// the writer only writes to one).</summary>
		private static Step LetterStep(string text, int first, int last, Need[] needs, string leader)
		{
			return new Step
			{
				Text = text,
				Done = () => Read(last),
				Info = () =>
				{
					int read = 0;
					for (int i = first; i <= last; i++) if (Read(i)) read++;
					string count = read + "/" + (last - first + 1);
					if (read == last - first + 1) return count;
					int next = first + read;
					if (Arrived(next)) return count + ", a new letter is waiting to be read";
					Need need = needs[Math.Min(read, needs.Length - 1)];
					if (need.Met != null && need.Met())
						return count + ", talk to Mog" + (leader != null ? " with " + leader + " as the party leader" : "");
					return count + ", next letter unlocks at " + need.Text;
				},
			};
		}

		// ---- the quests and the bosses ----

		private void Build()
		{
			Need Story = N("a story point");
			_quests = new List<Quest>
			{
				new Quest
				{
					Name = "Save the children",
					Started = () => Arrived(0),
					Revealed = () => Read(3),
					Finished = () => Flag(0, 744),
					Story = "A letter from Elder Topapa says the children are in trouble. Go back to Ur and speak with him, then head for the Altar Cave. Go down one set of stairs and find the hole that leads to the lowest level.",
					Steps =
					{
						LetterStep("Receive and read Topapa's letters", 0, 3, new[] { Story, Story, Story, N("25% Bestiary", () => BestiaryPercent() >= 25) }, "Luneth"),
						new Step { Text = "Speak with Topapa in Ur", Done = () => Flag(0, 742) },
						new Step { Text = "Find the children in the Altar Cave", Done = () => Flag(0, 744) },
					},
				},
				new Quest
				{
					Name = "Fix Sara's pendant",
					Started = () => Arrived(9),
					Revealed = () => Read(12),
					Finished = () => Flag(0, 764),
					Story = "When Princess Sara's letter titled \"Help!\" arrives, visit her at Castle Sasune. She gives you a pendant: take it to Takka in Kazus, then look for the wandering smith in Saronia. Once it is mended, return it to Sara.",
					Steps =
					{
						LetterStep("Receive and read Sara's letters", 9, 12, new[] { Story, Story, Story, N("50,000 gil", () => Gil() >= 50000) }, "Ingus"),
						new Step { Text = "Take the pendant from Sara", Done = () => Flag(0, 762) },
						new Step { Text = "Have the pendant mended", Done = () => HasImportantItem(5215) || Flag(0, 764) },
						new Step { Text = "Return it to Sara", Done = () => Flag(0, 764) },
					},
				},
				new Quest
				{
					Name = "Find Orichalcum",
					Started = () => Arrived(13),
					Revealed = () => Read(16),
					Finished = () => Flag(0, 776) || Flag(0, 754),
					Story = "After letters with both Takka and Cid, Cid writes \"Something in the Basement\". Return to Canaan and speak with him, then go down into his basement and prepare for a battle. Speak with Cid again on the way out for a hint about the metal that is left behind.",
					Steps =
					{
						LetterStep("Receive and read Cid's letters", 13, 16, new[] { Story, Story, Story, N("Takka's last letter read", () => Read(8)) }, null),
						new Step { Text = "Speak with Cid in Canaan", Done = () => Flag(0, 772) },
						new Step { Text = "Win the battle in his basement", Done = () => Flag(0, 774) },
						new Step { Text = "Speak with Cid on the way out", Done = () => Flag(0, 776) },
					},
				},
				new Quest
				{
					Name = "Get the Ultima Weapon",
					Started = () => Arrived(4),
					Revealed = () => Read(8),
					Finished = () => Flag(0, 754),
					Story = "Finish \"Fix Sara's pendant\" and \"Find Orichalcum\", then find the smith when she is in Falgabard and hand over the Orichalcum. She makes it into the Ultima Weapon.",
					Steps =
					{
						LetterStep("Receive and read Takka's letters", 4, 8, new[] { Story, Story, Story, Story, N("650 enemies beaten", () => Kills() >= 650) }, "Refia"),
						new Step { Text = "Finish Fix Sara's pendant", Done = () => Flag(0, 764) },
						new Step { Text = "Finish Find Orichalcum", Done = () => Flag(0, 776) || Flag(0, 754) },
						new Step { Text = "Take the Orichalcum to the smith in Falgabard", Done = () => Flag(0, 754) },
					},
				},
				new Quest
				{
					Name = "Find the secret dungeon",
					LetterSteps = 2,
					Started = () => Arrived(17) || Arrived(21),
					Revealed = () => Read(20) && Read(24),
					Finished = () => Flag(0, 783),
					Story = "Once every letter has come, take the Nautilus to the southern tip of the Dalg continent, dive and head west, about half way to the floating continent. A shadow shows on the surface; under the water look for a patch of multi-coloured seaweed. Save before you go in.",
					Steps =
					{
						LetterStep("Receive and read the Four Old Men's letters", 17, 20, new[] { N("all four guarded Sunken Cave chests opened", () => Flag(1, 398) && Flag(1, 399) && Flag(1, 400) && Flag(1, 401)), N("Odin beaten", () => Flag(1, 421)), N("Leviathan beaten", () => Flag(1, 470)), N("Bahamut beaten and a hero with a job at level 99", () => Flag(1, 489) && HasJobMaster()) }, null),
						LetterStep("Receive and read Prince Alus's letters", 21, 24, new[] { Story, Story, Story, N("the five Eureka guardians beaten, 80% of the treasure chests and the Old Men's last letter read", () => Flag(0, 365) && Flag(0, 366) && Flag(0, 367) && Flag(0, 368) && Flag(0, 369) && TreasurePercent() >= 80 && Read(20) && Read(23)) }, "Arc"),
						new Step { Text = "Find the dungeon under the sea", Done = () => Flag(0, 781) },
						new Step { Text = "Win the fight at its end", Done = () => Flag(0, 783) },
					},
				},
			};

			_bosses = new List<Boss>
			{
				new Boss { Name = "Sunken Cave chests", Where = "Four guarded chests", Done = () => Flag(1, 398) && Flag(1, 399) && Flag(1, 400) && Flag(1, 401), Count = () => Of(Flag(1, 398), Flag(1, 399), Flag(1, 400), Flag(1, 401)) },
				new Boss { Name = "Odin", Where = "In the catacombs", Done = () => Flag(1, 421) },
				new Boss { Name = "Leviathan", Where = "By the lake", Done = () => Flag(1, 470) },
				new Boss { Name = "Bahamut", Where = "In his lair", Done = () => Flag(1, 489) },
				new Boss { Name = "Shinobi", Where = "Behind the waterfall in Falgabard", Done = () => Flag(0, 336) },
				new Boss { Name = "Aeon", Where = "Under Cid's house", Done = () => Flag(0, 774) || Flag(0, 776) || Flag(0, 754) },
				new Boss { Name = "Eureka's guardians", Where = "Five of them", Done = () => Flag(0, 365) && Flag(0, 366) && Flag(0, 367) && Flag(0, 368) && Flag(0, 369), Count = () => Of(Flag(0, 365), Flag(0, 366), Flag(0, 367), Flag(0, 368), Flag(0, 369)) },
				new Boss { Name = "The secret dungeon", Where = "Under the sea", Done = () => Flag(0, 783) },
			};
		}

		private List<Quest> VisibleQuests() => _quests.Where(q => ShowAll || q.State != Status.Locked).ToList();

		private int ListLength => _bossTab ? _bosses.Count : Math.Max(1, VisibleQuests().Count);

		// ---- input ----

		private bool Pressed(KeyboardState now, Keys key) => (now.IsKeyDown(key) || DesktopInput.Injected.Contains(key)) && !(_previousKeys.IsKeyDown(key) || _injectedBefore.Contains(key));

		/// <summary>The button to draw for a game button (A, B, X, Y, L, R as the game names them): with a pad in use, the physical button the player's pad map
		/// puts that game button on (X is the triangle by default); with the keyboard, the game button itself (its key).</summary>
		internal static Ui.PadButton Shown(Ui.PadButton game)
		{
			if (!Ui.PadConnected) return game;
			DisplaySettings.PadMap map = DisplaySettings.Current.Pad ?? new DisplaySettings.PadMap();
			switch (game)
			{
				case Ui.PadButton.A: return Physical(map.A, Ui.PadButton.A);
				case Ui.PadButton.B: return Physical(map.B, Ui.PadButton.B);
				case Ui.PadButton.X: return Physical(map.X, Ui.PadButton.Y);
				case Ui.PadButton.Y: return Physical(map.Y, Ui.PadButton.X);
				case Ui.PadButton.L: return Physical(map.L, Ui.PadButton.L);
				case Ui.PadButton.R: return Physical(map.R, Ui.PadButton.R);
				default: return game;
			}
		}

		/// <summary>The drawable button for a pad map entry ("triangle", "l1"...); the fallback for one with no picture (l2, r3, none).</summary>
		private static Ui.PadButton Physical(string name, Ui.PadButton fallback)
		{
			switch ((name ?? "").Trim().ToLowerInvariant())
			{
				case "cross": return Ui.PadButton.A;
				case "circle": return Ui.PadButton.B;
				case "square": return Ui.PadButton.X;
				case "triangle": return Ui.PadButton.Y;
				case "l1": return Ui.PadButton.L;
				case "r1": return Ui.PadButton.R;
				case "options": case "start": return Ui.PadButton.Start;
				default: return fallback;
			}
		}

		/// <summary>A key of the pad button (as the player has bound it in Keyboard configuration) went down this frame.</summary>
		private bool PressedButton(KeyboardState now, string id)
		{
			foreach (Keys key in KeyBindings.For(id)) if (Pressed(now, key)) return true;
			return false;
		}

		public override void Update(GameTime gameTime)
		{
			if (!_open || !Game.IsActive) return;
			KeyboardState keys = Keyboard.GetState();
			MouseState mouse = Pointer.GetState();
			int pad = DesktopInput.RawPadBits(), padEdge = pad & ~_previousPad;
			_previousPad = pad;
			if (Environment.TickCount64 - _openedAt < 250)
			{
				Remember(keys, mouse);
				return;
			}
			bool padUp = (padEdge & 64) != 0, padDown = (padEdge & 128) != 0, padA = (padEdge & 1) != 0, padB = (padEdge & 2) != 0, padL = (padEdge & 512) != 0, padR = (padEdge & 256) != 0, padX = (padEdge & 1024) != 0;
			if (Pressed(keys, Keys.Escape) || Pressed(keys, Keys.Back) || Pressed(keys, Keys.X) || padB) Close();
			else if (Pressed(keys, Keys.Up) || Pressed(keys, Keys.W) || padUp) _selected = (_selected + ListLength - 1) % ListLength;
			else if (Pressed(keys, Keys.Down) || Pressed(keys, Keys.S) || padDown) _selected = (_selected + 1) % ListLength;
			else if (Pressed(keys, Keys.Left) || Pressed(keys, Keys.Right) || Pressed(keys, Keys.A) || Pressed(keys, Keys.D) || padL || padR) { _bossTab = !_bossTab; _selected = 0; }
			else if (Pressed(keys, Keys.Tab) || PressedButton(keys, "x") || padX) { ShowAll = !ShowAll; _selected = 0; }
			else if (Pressed(keys, Keys.Enter) || Pressed(keys, Keys.Space) || Pressed(keys, Keys.Z) || padA) Details = (Details + 1) % 3;
			if (mouse.LeftButton == ButtonState.Pressed && _previousMouse.LeftButton == ButtonState.Released) Click(mouse.X, mouse.Y);
			if (_selected >= ListLength) _selected = 0;
			Remember(keys, mouse);
		}

		private void Remember(KeyboardState keys, MouseState mouse)
		{
			_previousKeys = keys;
			_previousMouse = mouse;
			_injectedBefore.Clear();
			foreach (Keys k in DesktopInput.Injected) _injectedBefore.Add(k);
		}

		// ---- the look (800x480 text space) ----

		private static readonly Rectangle PanelRect = new Rectangle(30, 26, 740, 428);
		private const float ListTop = 146f, RowStep = 30f, RowH = 26f;
		private static Rectangle RowRect(int row) => new Rectangle(PanelRect.X + 20, (int)(ListTop + row * RowStep), 290, (int)RowH);
		private static Rectangle DetailRect => new Rectangle(PanelRect.X + 330, 146, PanelRect.Width - 356, 236);
		private static Rectangle QuestsTab => new Rectangle(PanelRect.X + 20, PanelRect.Y + 64, 120, 26);
		private static Rectangle BossesTab => new Rectangle(PanelRect.X + 146, PanelRect.Y + 64, 124, 26);
		private const float DividerY = 134f;

		private void Click(int px, int py)
		{
			Viewport view = GraphicsDevice.Viewport;
			(int frameX, int frameWidth) = WideScreen.Frame(view.Width, view.Height);
			int tx = (int)((px - frameX) / (float)frameWidth * Ui.W);
			int ty = (int)(py / (float)view.Height * Ui.H);
			for (int i = 0; i < _footBoxes.Length; i++)
				if (_footBoxes[i].Contains(tx, ty)) { FootAction(i); return; }
			if (QuestsTab.Contains(tx, ty)) { if (_bossTab) { _bossTab = false; _selected = 0; } return; }
			if (BossesTab.Contains(tx, ty)) { if (!_bossTab) { _bossTab = true; _selected = 0; } return; }
			for (int row = 0; row < ListLength && row < 8; row++)
				if (RowRect(row).Contains(tx, ty)) { _selected = row; return; }
		}

		/// <summary>A tap on one of the footer's prompts does what its button does.</summary>
		private void FootAction(int i)
		{
			switch (i)
			{
				case 0: Details = (Details + 1) % 3; break;
				case 1: ShowAll = !ShowAll; _selected = 0; break;
				case 2: case 3: _bossTab = !_bossTab; _selected = 0; break;
				case 4: case 5: Close(); break;
			}
		}

		public override void Draw(GameTime gameTime)
		{
			if (!_open) return;
			var framed = WideScreen.EnterFrame(GraphicsDevice);
			try { DrawInFrame(); }
			finally { WideScreen.Leave(GraphicsDevice, framed); }
		}

		private static List<string> Wrap(GlobalScope.Graphics graphics, string text, int size, float room)
		{
			List<string> lines = new List<string>();
			string line = "";
			foreach (string word in text.Split(' '))
			{
				string next = line.Length == 0 ? word : line + " " + word;
				if (line.Length > 0 && Ui.Width(graphics, next, size) > room) { lines.Add(line); line = word; }
				else line = next;
			}
			if (line.Length > 0) lines.Add(line);
			return lines;
		}

		private void DrawInFrame()
		{
			if (RenderTest.Active) return;
			GlobalScope.Graphics graphics = GlobalScope.m_Graphics;
			if (graphics == null) return;
			if (_batch == null) _batch = new SpriteBatch(GraphicsDevice);
			UiTheme.Ensure(GraphicsDevice);
			Viewport view = GraphicsDevice.Viewport;
			Rectangle panel = PanelRect;
			List<Quest> shown = VisibleQuests();
			int rows = _bossTab ? _bosses.Count : shown.Count;
			if (_selected >= Math.Max(1, rows)) _selected = 0;
			const int titleSize = 16, subSize = 9, rowSize = 11, textSize = 10, footSize = 9;
			Color blue = new Color(120, 180, 255, 255);

			_batch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, SamplerState.LinearWrap);
			UiTheme.Panel(_batch, panel, view);
			UiTheme.Divider(_batch, panel.Center.X, DividerY, panel.Width - 60, view);
			foreach ((Rectangle tab, bool on) in new[] { (QuestsTab, !_bossTab), (BossesTab, _bossTab) })
				UiTheme.Box(_batch, tab, on ? UiTheme.GoldBright : new Color(110, 118, 140, 255), on ? new Color(14, 30, 78, 245) : new Color(6, 14, 36, 240), view);
			for (int row = 0; row < rows && row < 8; row++)
			{
				Rectangle r = RowRect(row);
				bool lit = row == _selected;
				UiTheme.Row(_batch, r, lit, view);
				if (lit) UiTheme.Hand(_batch, r, r.X + 36, view);
				bool done = _bossTab ? _bosses[row].Done() : shown[row].State == Status.Done;
				Rectangle box = new Rectangle(r.Right - 30, r.Y + 4, (int)RowH - 8, (int)RowH - 8);
				UiTheme.Box(_batch, box, lit ? UiTheme.GoldBright : done ? new Color(110, 160, 240, 255) : new Color(110, 118, 140, 255), new Color(6, 14, 36, 240), view);
				if (done) Ui.IconAt(_batch, Ui.Icon.Check, box.Center.X, box.Center.Y, box.Height * 1.05f, lit ? UiTheme.GoldBright : blue, view);
			}
			// The footer's hints follow the Button icons setting: the pad's buttons when a pad is in use, otherwise the keyboard's keys.
			bool pad = Ui.PadConnected;
			string detailWord = "Details: " + (Details == 0 ? "off" : Details == 1 ? "steps" : "full");
			string listWord = ShowAll ? "Started only" : "List unstarted";
			(Ui.PadButton, string)[] padHints = { (Shown(Ui.PadButton.A), detailWord), (Shown(Ui.PadButton.X), listWord), (Shown(Ui.PadButton.L), "Prev tab"), (Shown(Ui.PadButton.R), "Next tab"), (Shown(Ui.PadButton.B), "Back") };
			float[] padX = new float[padHints.Length];
			Rectangle foot = new Rectangle(panel.X + 20, panel.Bottom - 36, panel.Width - 40, 18);
			// A finger and no pad: the prompts are drawn as boxed buttons (the keyboard's key names mean nothing there). The boxes sit on the footer's own line.
			bool touchScreen = Pointer.SingleScreen != null && Pointer.SingleScreen();
			bool touch = !pad && touchScreen;
			string[] footWords = { detailWord, listWord, "Prev tab", "Next tab", "Back" };
			Array.Clear(_footBoxes, 0, _footBoxes.Length);
			// On a touch screen Back is its own boxed button in the footer's left corner (with or without a pad); the other prompts share the rest of the line.
			int hintCount = padHints.Length;   // the pad row keeps its own Back prompt too
			float hintCentre = touchScreen ? foot.X + 90 + (foot.Width - 90) / 2f : foot.Center.X;
			if (touchScreen)
			{
				_footBoxes[5] = new Rectangle(foot.X - 10, foot.Y - 3, 84, 24);
				UiTheme.Box(_batch, _footBoxes[5], UiTheme.GoldBright, new Color(14, 30, 78, 245), view);
			}
			if (touch)
			{
				const int boxW = 118, boxH = 24, boxGap = 12;
				int boxX = (int)(hintCentre - (4 * boxW + 3 * boxGap) / 2f);
				for (int i = 0; i < 4; i++)
				{
					_footBoxes[i] = new Rectangle(boxX + i * (boxW + boxGap), foot.Y - 3, boxW, boxH);
					UiTheme.Box(_batch, _footBoxes[i], new Color(110, 118, 140, 255), new Color(14, 30, 78, 245), view);
				}
			}
			if (pad)
			{
				float total = 0;
				TrueTypeText.TitleFace = false;
				for (int i = 0; i < hintCount; i++) total += Ui.HintWidth(GlobalScope.m_Graphics, padHints[i].Item2, 9, 16, padHints[i].Item1) + 18;
				float x = hintCentre - (total - 18) / 2;
				for (int i = 0; i < hintCount; i++) { padX[i] = x; x += Ui.HintWidth(GlobalScope.m_Graphics, padHints[i].Item2, 9, 16, padHints[i].Item1) + 18; }
				for (int i = 0; i < hintCount; i++) Ui.HintShape(_batch, padHints[i].Item1, padX[i], foot.Y + 9, 16, view);
				// Each prompt can be tapped or clicked: a box a little larger than the icon and words.
				for (int i = 0; i < hintCount; i++)
					_footBoxes[i] = new Rectangle((int)padX[i] - 8, foot.Y - 3, (int)Math.Ceiling(Ui.HintWidth(GlobalScope.m_Graphics, padHints[i].Item2, 9, 16, padHints[i].Item1)) + 16, 24);
			}
			float emptyHintY = 0f;
			if (rows == 0 && !_bossTab)
			{
				TrueTypeText.TitleFace = false;
				emptyHintY = DetailRect.Y + Wrap(graphics, "No side quests have started yet. They begin with letters from six writers.", textSize, DetailRect.Width).Count * 19 + 12;
				Ui.HintShape(_batch, Shown(Ui.PadButton.X), DetailRect.X, emptyHintY, 16, view);
			}
			_batch.End();

			graphics.SetImageOrigin(0f, 0f);
			graphics.SetImageRotation(0f);
			graphics.SetImageScale(1f, 1f);
			graphics.DrawStringStart();
			TrueTypeText.TitleFace = false;
			try
			{
				UiTheme.Left(graphics, "Quest log", panel.X + 30, panel.Y + 8, 30, titleSize, UiTheme.Ink);
				int chests = TreasurePercent() * GlobalScope.ys.TREASURE_BOX_MAX / 100;
				string head = "Bestiary " + BestiaryPercent() + "%     Enemies beaten " + Kills() + "     Treasure chests " + TreasurePercent() + "% (" + chests + " of " + GlobalScope.ys.TREASURE_BOX_MAX + ")";
				UiTheme.Left(graphics, head, panel.X + 32, panel.Y + 38, 20, subSize, UiTheme.Sub);
				UiTheme.Centred(graphics, "Side quests", QuestsTab, 10, !_bossTab ? UiTheme.GoldBright : UiTheme.Hint);
				UiTheme.Centred(graphics, "Optional bosses", BossesTab, 9, _bossTab ? UiTheme.GoldBright : UiTheme.Hint);
				for (int row = 0; row < rows && row < 8; row++)
				{
					Rectangle r = RowRect(row);
					bool lit = row == _selected;
					string name = _bossTab ? (_bosses[row].Done() || ShowAll ? _bosses[row].Name : "????") : shown[row].Known ? shown[row].Name : "????";
					// The name keeps clear of the tick box: a long one steps down a size until it fits.
					int nameSize = rowSize;
					while (nameSize > 7 && Ui.Width(graphics, name, nameSize) > r.Width - 52 - 38) nameSize--;
					UiTheme.Left(graphics, name, r.X + 52, r.Y, r.Height, nameSize, lit ? Color.White : UiTheme.Ink);
				}
				Rectangle d = DetailRect;
				float y = d.Y;
				if (rows == 0)
				{
					foreach (string line in Wrap(graphics, "No side quests have started yet. They begin with letters from six writers.", textSize, d.Width))
					{
						UiTheme.Left(graphics, line, d.X, y, 18, textSize, UiTheme.Sub);
						y += 19;
					}
					// The button that lists the unstarted quests, drawn as the player's own (pad style or key).
					Ui.HintText(graphics, Shown(Ui.PadButton.X), "List the quests that have not started", d.X, emptyHintY, 16, textSize);
				}
				else if (_bossTab)
				{
					Boss b = _bosses[_selected];
					bool known = b.Done() || ShowAll;
					UiTheme.Left(graphics, known ? b.Name : "????", d.X, y, 24, 13, UiTheme.GoldBright);
					string state = b.Done() ? "Done" : "Not yet";
					if (b.Count != null && known) state += "     " + b.Count();
					UiTheme.Left(graphics, state, d.X, y + 30, 18, textSize, b.Done() ? blue : UiTheme.Sub);
					if (known) UiTheme.Left(graphics, b.Where, d.X, y + 56, 18, textSize, UiTheme.Ink);
				}
				else
				{
					Quest q = shown[_selected];
					bool known = q.Known, steps = known && Details >= 1, story = known && Details >= 2;
					UiTheme.Left(graphics, known ? q.Name : "????", d.X, y, 24, 13, UiTheme.GoldBright);
					UiTheme.Left(graphics, q.State == Status.Done ? "Done" : q.State == Status.Started ? "In progress" : "Not started", d.X, y + 28, 18, textSize, q.State == Status.Done ? blue : UiTheme.Sub);
					y += 56;
					if (steps)
					{
						// The full text must stay above the footer: step the letters (and the line spacing) down until it fits.
						int dSize = textSize, dStep = 18;
						float limit = foot.Y - 6;
						while (dSize > 7)
						{
							float h = y;
							if (story) h += Wrap(graphics, q.Story, dSize, d.Width).Count * dStep + 6;
							foreach (Step st in q.Steps) h += Wrap(graphics, st.Line(), dSize, d.Width - 30).Count * dStep + 3;
							if (h <= limit) break;
							dSize--;
							dStep = Math.Max(14, dStep - 1);
						}
						if (story)
						{
							foreach (string line in Wrap(graphics, q.Story, dSize, d.Width)) { UiTheme.Left(graphics, line, d.X, y, 18, dSize, UiTheme.Ink); y += dStep; }
							y += 6;
						}
						foreach (Step s in q.Steps)
						{
							bool done = q.StepDone(s);
							List<string> lines = Wrap(graphics, s.Line(), dSize, d.Width - 30);
							UiTheme.Left(graphics, done ? "[x]" : "[ ]", d.X, y, 18, dSize, done ? blue : UiTheme.Hint);
							foreach (string line in lines) { UiTheme.Left(graphics, line, d.X + 30, y, 18, dSize, done ? blue : UiTheme.Hint); y += dStep; }
							y += 3;
						}
					}
					else if (q.State != Status.Done)
					{
						// Only what is needed next.
						// Only what is needed next (while hidden: every letter chain still to read).
						IEnumerable<Step> pending = known ? new[] { q.Next } : q.Hidden;
						foreach (Step next in pending)
						{
							if (next == null) continue;
							foreach (string line in Wrap(graphics, next.Line(), textSize, d.Width)) { UiTheme.Left(graphics, line, d.X, y, 18, textSize, UiTheme.Ink); y += 19; }
							y += 3;
						}
					}
				}
				if (touchScreen) UiTheme.Centred(graphics, footWords[4], _footBoxes[5], 10, UiTheme.GoldBright);
				if (pad)
				{
					for (int i = 0; i < hintCount; i++) Ui.HintText(graphics, padHints[i].Item1, padHints[i].Item2, padX[i], foot.Y + 9, 16, 9);
				}
				else if (touch)
				{
					for (int i = 0; i < 4; i++) UiTheme.Centred(graphics, footWords[i], _footBoxes[i], 10, UiTheme.Ink);
				}
				else
				{
					(string Key, string What)[] keys = { ("Up/Down", "select"), ("Left/Right", "tab"), (Ui.KeyName(Ui.PadButton.X), listWord.ToLowerInvariant()), ("Enter", detailWord.ToLowerInvariant()), ("Esc", "back") };
					float total = 0;
					foreach ((string k, string w) in keys) total += Ui.Width(graphics, k, footSize) + 6 + Ui.Width(graphics, w, footSize) + 18;
					float x = foot.Center.X - (total - 18) / 2;
					int keyAt = 0;
					foreach ((string k, string w) in keys)
					{
						// The tab, list, details and back hints can be clicked (0 details, 1 list, 2 tab, 4 back).
						int action = keyAt == 1 ? 2 : keyAt == 2 ? 1 : keyAt == 3 ? 0 : keyAt == 4 ? 4 : -1;
						if (action >= 0) _footBoxes[action] = new Rectangle((int)x - 6, foot.Y - 3, (int)Math.Ceiling(Ui.Width(graphics, k, footSize) + 6 + Ui.Width(graphics, w, footSize)) + 12, 24);
						keyAt++;
						UiTheme.Left(graphics, k, x, foot.Y, 18, footSize, UiTheme.Sub);
						x += Ui.Width(graphics, k, footSize) + 6;
						UiTheme.Left(graphics, w, x, foot.Y, 18, footSize, UiTheme.Ink);
						x += Ui.Width(graphics, w, footSize) + 18;
					}
				}
			}
			finally { TrueTypeText.TitleFace = false; }
			graphics.DrawStringEnd();
		}
	}
}
