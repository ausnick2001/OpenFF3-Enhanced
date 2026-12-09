// The pointer: the mouse, and on Android a finger on the screen as the mouse's left button held at that place.
//
// The game's own menus take touch through DesktopInput, which turns the mouse into the touch callbacks the original phone
// version used; the client's own screens (the pause menu, the quest log, the save file list, the mod list) read the mouse
// too. MonoGame on Android gives a finger through TouchPanel only, so everything that read Mouse.GetState() reads this
// instead: the same state, with a finger standing in for the mouse on a touch screen.
//
// Also: whether the field's on-screen Map and Menu buttons show. They are hidden on a PC (no touch screen: --show-field-buttons
// brings them back); on Android they show on a single-screen device while the Touch buttons setting is on (a device with a
// second screen has its own button row there, and the top screen takes no touch).

using System;
using Microsoft.Xna.Framework.Input;
#if ANDROID
using Microsoft.Xna.Framework.Input.Touch;
#endif

namespace OpenFF.Client
{
	internal static class Pointer
	{
		/// <summary>Set by the Android head project: true while the device runs with a single screen.</summary>
		public static Func<bool> SingleScreen;

		/// <summary>The mouse's state; on Android a finger on the screen shows as the left button held at its place (and as released, at its place, the frame it lifts).</summary>
		public static MouseState GetState()
		{
			MouseState mouse = Mouse.GetState();
#if ANDROID
			try
			{
				bool lifted = false;
				int liftedX = 0, liftedY = 0;
				foreach (TouchLocation touch in TouchPanel.GetState())
				{
					if (touch.State == TouchLocationState.Pressed || touch.State == TouchLocationState.Moved)
						return new MouseState((int)touch.Position.X, (int)touch.Position.Y, mouse.ScrollWheelValue, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
					if (touch.State == TouchLocationState.Released) { lifted = true; liftedX = (int)touch.Position.X; liftedY = (int)touch.Position.Y; }
				}
				if (lifted) return new MouseState(liftedX, liftedY, mouse.ScrollWheelValue, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
			}
			catch (Exception) { }
#endif
			return mouse;
		}

		/// <summary>Whether the field's Map and Menu buttons show: --show-field-buttons, or Android on a single screen with the Touch buttons setting on.</summary>
		public static bool FieldButtons
		{
			get
			{
				if (Options.Get("show-field-buttons") != null) return true;
				try { return SingleScreen != null && SingleScreen() && Qol.TouchButtons; } catch (Exception) { return false; }
			}
		}
	}
}
