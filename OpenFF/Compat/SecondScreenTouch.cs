// Taps on the Android second screen's battle menus, done the way a controller would: the window works out which row was tapped and
// asks for it here (Aim); the game thread then "presses" up or down on the keyboard the game already listens to (the same injected keys a
// scripted drive uses), watching where the game's own cursor is (Seen, from BattleFeed) until it is on the row, and presses confirm.
// The game still runs its real menu, so what a tap does is always what the pad would do. Nothing here touches the window.
using System;
using Microsoft.Xna.Framework.Input;

namespace OpenFF.Client
{
	internal static class SecondScreenTouch
	{
		private const int KindAll = -2;   // the goal is the All button: aim at everyone, or back at one

		private static volatile int _goalKind = -1, _goalTarget = -1, _tries;
		private static volatile bool _goalConfirm, _wantAllSet, _wantAll, _allEnemies;
		private static long _until;
		private static volatile string _once;

		private static volatile int _kind = -1, _cur = -1, _serial;
		private static volatile bool _all;

		private static Keys _held = Keys.None;
		private static int _heldFrames, _settle, _pair, _prevCur = int.MinValue;
		private static bool _flip;

		/// <summary>From the window: go to this row of the menu now open (kind 0 the command list, 5 the targets), and confirm it when asked.</summary>
		public static void Aim(int kind, int target, bool confirm)
		{
			_goalKind = -1;
			_goalTarget = target; _goalConfirm = confirm; _tries = 0; _pair = 0; _flip = false; _prevCur = int.MinValue;
			_until = Environment.TickCount64 + 2500;
			_goalKind = kind;
		}

		/// <summary>From the window: the All button of the target screen (everyone, or back to one).</summary>
		public static void ToggleAll(bool enemies)
		{
			_goalKind = -1;
			_allEnemies = enemies;
			_tries = 0; _wantAllSet = false;
			_until = Environment.TickCount64 + 1500;
			_goalKind = KindAll;
		}

		/// <summary>From the window: one press of a pad button by its id in KeyBindings ("a" confirm, "b" back, "up", "down", "left", "right").</summary>
		public static void Press(string id) { _once = id; }

		/// <summary>From BattleFeed (the game thread): the menu open now (its kind, -1 none), the row the game's cursor is on (-1 unknown), and whether all are aimed at.</summary>
		public static void Seen(int kind, int cursor, bool all)
		{
			_kind = kind; _cur = cursor; _all = all;
			_serial++;
		}

		private static void Hold(string id)
		{
			Keys[] keys = KeyBindings.For(id);
			if (keys.Length == 0) { Log.Write(LogChannel.Input, "touch: no key for " + id); return; }
			Log.Write(LogChannel.Input, "touch: press " + id + " (" + keys[0] + "), menu " + _kind + ", cursor " + _cur);
			_held = keys[0];
			_heldFrames = 2;
			DesktopInput.Injected.Add(_held);
		}

		private static void Clear() { _goalKind = -1; }

		/// <summary>Once a frame, on the game thread (PartyFeed).</summary>
		public static void Tick()
		{
			if (_held != Keys.None)
			{
				if (--_heldFrames <= 0) { DesktopInput.Injected.Remove(_held); _held = Keys.None; _settle = _serial + 2; }   // the cursor is read again after it has had time to move
				return;
			}
			string once = _once;
			if (once != null) { _once = null; Hold(once); return; }
			int kind = _goalKind;
			if (kind == -1) return;
			if (Environment.TickCount64 > _until) { Clear(); return; }
			if (_serial < _settle) return;
			if (kind == KindAll)
			{
				if (_kind != 5) { Clear(); return; }
				if (!_wantAllSet) { _wantAll = !_all; _wantAllSet = true; }
				if (_all == _wantAll || _tries >= 3) { Clear(); return; }
				_tries++;
				// On the D-pad: for enemies left aims at all of them and right goes back to one; for allies right is all and left is one.
				Hold(_wantAll == _allEnemies ? "left" : "right");
				return;
			}
			if (_kind != kind) { Clear(); return; }
			int cur = _cur, target = _goalTarget;
			if (cur == target)
			{
				bool confirm = _goalConfirm;
				Clear();
				if (confirm) Hold("a");
				return;
			}
			if (_tries >= 14) { Clear(); return; }
			if (_tries > 0 && _prevCur != int.MinValue)
			{
				if (cur == _prevCur) _pair = 1 - _pair;                                   // nothing moved: the other pair of directions
				else if (Math.Abs(cur - target) > Math.Abs(_prevCur - target)) _flip = !_flip;   // it went the wrong way
			}
			_prevCur = cur;
			_tries++;
			bool forward = (target > cur) != _flip;
			Hold(_pair == 0 ? (forward ? "down" : "up") : (forward ? "right" : "left"));
		}
	}
}
