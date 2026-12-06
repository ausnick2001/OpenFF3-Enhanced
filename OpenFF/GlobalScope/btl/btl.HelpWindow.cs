using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.IsolatedStorage;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.GamerServices;
using Microsoft.Xna.Framework.Graphics;
using OpenFF.Platform;
using OpenFF.Resources;

internal static partial class GlobalScope
{
	public static partial class btl
	{
		public class HelpWindow
		{
			public const int ERR_MESSAGE_ID = -1;

			private menu.BasicWindow helpWindow_ = new menu.BasicWindow();

			private int messageManagerId_;

			private int messageId_;

			private int frameCounter_;

			private bool isCreate_;

			private int msdHandle_;

			private string message_;

			private sys2d.Sprite3d pageIcon_ = new sys2d.Sprite3d();

			public void setup()
			{
				helpWindow_.Initialize();
				messageId_ = 0;
				messageManagerId_ = -1;
				frameCounter_ = 0;
				isCreate_ = false;
				message_ = "";
				changeCompanyDirectory();
				pageIcon_.Load2(sys2d.DS2D_OBJ_PLANE.DS2D_OBJ_PLANE_MAIN3D, "icon_16dot");
				pageIcon_.SetCell(24);
				pageIcon_.SetShow(show: false);
				pageIcon_.SetPositionI(448, 4);
				pageIcon_.SetAnimation(anm: true);
				sys2d.DS2DManager.d2dGetInstance().d2dAddSprite(pageIcon_);
			}

			public void cleanup()
			{
				releaseHelpWindow();
				sys2d.DS2DManager.d2dGetInstance().d2dDeleteSprite(pageIcon_);
				pageIcon_.Release();
			}

			public void execute()
			{
				if (!isCreate_ && sys2d.Window.WINDOW_STATE.wsOPENED == helpWindow_.GetState())
				{
					createHelpMessage(msdHandle());
					isCreate_ = true;
				}
			}

			/// <summary>PORT: a short bar in the middle of the screen (its width in screen units, before the menu size) in place of the full one; used for the window made next.</summary>
			private int nameWidth_;

			public void createNameWindow(int _id, int width)
			{
				nameWidth_ = width;
				createHelpWindow(_id, 0, 0);
				nameWidth_ = 0;
			}

			public void createNameWindow(string text, int width)
			{
				nameWidth_ = width;
				createHelpWindow(text, 0, 0);
				nameWidth_ = 0;
			}

			public void createHelpWindow(int _id, int page, int small)
			{
				// PORT: the lists' descriptions (the small bar) can be switched off; the battle's announcements (the other bar) stay.
				if (small != 0 && OpenFF.Client.Qol.BattleDescriptions == 0) return;
				if (!isCreate_ && helpWindow_.GetState() == sys2d.Window.WINDOW_STATE.wsCLOSED)
				{
					messageId_ = _id;
					{ (int hcx, int hcy, int hw, int hh) = OpenFF.Client.BattleHud.Help(small != 0, nameWidth_); helpWindow_.bwCreateCC(sys2d.DS2D_OBJ_PLANE.DS2D_OBJ_PLANE_MAIN3D, new ds.Vector2<short>((short)hcx, (short)hcy), new ds.Vector2<short>((short)hw, (short)hh), 3); }   // PORT: from the battle_hud layout
					if (page != 0)
					{
						pageIcon_.SetShow(show: true);
					}
					else
					{
						pageIcon_.SetShow(show: false);
					}
				}
			}

			public void createHelpWindow(string str, int page, int small)
			{
				if (!isCreate_ && helpWindow_.GetState() == sys2d.Window.WINDOW_STATE.wsCLOSED)
				{
					strcpy(out message_, str);
					{ (int hcx, int hcy, int hw, int hh) = OpenFF.Client.BattleHud.Help(small != 0, nameWidth_); helpWindow_.bwCreateCC(sys2d.DS2D_OBJ_PLANE.DS2D_OBJ_PLANE_MAIN3D, new ds.Vector2<short>((short)hcx, (short)hcy), new ds.Vector2<short>((short)hw, (short)hh), 3); }   // PORT: from the battle_hud layout
					if (page != 0)
					{
						pageIcon_.SetShow(show: true);
					}
					else
					{
						pageIcon_.SetShow(show: false);
					}
				}
			}

			public void releaseHelpWindow()
			{
				helpWindow_.Release();
				releaseHelpMessage();
				isCreate_ = false;
				messageId_ = 0;
				message_ = "";
				messageManagerId_ = -1;
				pageIcon_.SetShow(show: false);
			}

			/// <summary>PORT: how far up (in the 480 x 320 text space) the help text sits from the bar's centre, so a font that rides low in its line still sits inside the bar.</summary>
			private const int HelpLift = 2;

			public void createHelpMessage(int msdHandle)
			{
				ds.Vector2<short> positionCC = helpWindow_.GetPositionCC();
				if (messageId_ > 0)
				{
					messageManagerId_ = dgs.msg.CMessageSys.getInstance().Main().createMessage((uint)messageId_, (ushort)positionCC.vx, (ushort)(positionCC.vy - HelpLift), (dgs.msg.CMessageMng.MSD_HANDLE_KIND)msdHandle, dgs.msg.CMessageMng.MSF_HANDLE_KIND.MSF_HANDLE_KIND_8x8);
				}
				else
				{
					messageManagerId_ = dgs.msg.CMessageSys.getInstance().Main().createMessage(message_, (ushort)positionCC.vx, (ushort)(positionCC.vy - HelpLift), (dgs.msg.CMessageMng.MSD_HANDLE_KIND)msdHandle, dgs.msg.CMessageMng.MSF_HANDLE_KIND.MSF_HANDLE_KIND_8x8);
				}
				dgs.DGSMessage dGSMessage = dgs.msg.CMessageSys.getInstance().Main().Message(messageManagerId_);
				dGSMessage.setDisplaySpeed(byte.MaxValue);
				dGSMessage.setDisplayWait(0);
				dGSMessage.setStyle(1170u);
				dGSMessage.Lettering = OpenFF.Client.BattleSizing.HelpLettering();   // PORT: at the size the options chose
			}

			public void releaseHelpMessage()
			{
				if (messageManagerId_ >= 0)
				{
					dgs.msg.CMessageSys.getInstance().Main().releaseMessage(messageManagerId_);
					messageManagerId_ = -1;
				}
			}

			public void updateMessage(int _id, int msdHandle)
			{
				releaseHelpMessage();
				messageId_ = _id;
				createHelpMessage(msdHandle);
			}

			public void updateMessage(string str)
			{
				releaseHelpMessage();
				messageId_ = 0;   // PORT: the words, not a message number, from here
				strcpy(out message_, str);
				createHelpMessage(0);
			}

			public void show(bool onOff)
			{
				if (messageManagerId_ >= 0)
				{
					dgs.msg.CMessageSys.getInstance().Main().setVisibility(messageManagerId_, onOff);
					helpWindow_.SetShow(onOff, user: true);
					pageIcon_.SetShow(onOff);
				}
			}

			/// <summary>PORT: the window is open or opening (not closed).</summary>
			public bool isActive()
			{
				return helpWindow_.GetState() != sys2d.Window.WINDOW_STATE.wsCLOSED;
			}

			/// <summary>PORT: the words the bar shows now (the second screen draws them itself), or null while it shows none.</summary>
			public string currentText()
			{
				try
				{
					if (!isCreate_ || messageManagerId_ < 0) return null;
					dgs.DGSMessage m = dgs.msg.CMessageSys.getInstance().Main().Message(messageManagerId_);
					string t = m == null ? null : (m.getStringBuffer() ?? m.getString());
					return string.IsNullOrWhiteSpace(t) ? null : t;
				}
				catch (Exception) { return null; }
			}

			public bool isCreate()
			{
				return isCreate_;
			}

			public int messageId()
			{
				return messageId_;
			}

			public int msdHandle()
			{
				return msdHandle_;
			}

			public void setMsdHandle(int handle)
			{
				msdHandle_ = handle;
			}
		}
	}
}
