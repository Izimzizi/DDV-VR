using System;
using System.Runtime.InteropServices;
using Rewired;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Extra buttons from Steam Input. When the runtime doesn't give the mod the Steam Frame profile (so OpenXR only has
/// Quest/Index-style inputs), Steam Input still delivers the whole controller as an XInput gamepad; this reads the
/// buttons OpenXR can't see from that pad (d-pad, bumpers, Menu, View, X / Y). With the Frame profile active the
/// OpenXR extra actions already have them and this stays out.
/// </summary>
public static class SteamPad
{
	[StructLayout(LayoutKind.Sequential)]
	private struct XState
	{
		public uint Packet;
		public ushort Buttons;
		public byte LT;
		public byte RT;
		public short LX;
		public short LY;
		public short RX;
		public short RY;
	}

	[DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
	private static extern uint Get14(uint user, out XState s);

	[DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
	private static extern uint Get910(uint user, out XState s);

	private static readonly (string name, int bit)[] names =
	{
		("DpadUp", Extra.DpadUp), ("DpadDown", Extra.DpadDown), ("DpadLeft", Extra.DpadLeft), ("DpadRight", Extra.DpadRight),
		("LB", Extra.LeftBumper), ("RB", Extra.RightBumper), ("Menu", Extra.Menu), ("View", Extra.View),
		("X", Extra.X), ("Y", Extra.Y), ("A", Extra.A), ("B", Extra.B)
	};

	private static int api;
	private static readonly bool[] connected = new bool[4];
	private static float scanAt;
	private static int seenFrame = -1;
	private static int raw, prevRaw;
	private static int take = -1;
	private static string takeCfg;
	private static bool foundLogged, missingLogged, failed;
	private static int pendingUntil = -1;
	private static int nativeHits, nativeMisses;
	private static bool nativeDecided;

	/// <summary>True when the game already reads the Steam pad itself (then its buttons are not added again).</summary>
	public static bool GameReadsItNatively;

	public static bool Connected { get; private set; }

	/// <summary>The pad's buttons the mod should add this frame (Extra.* bits), 0 when not used.</summary>
	public static int Buttons()
	{
		if (FrameControls.Active && FrameControls.FrameActive)
		{
			return 0;
		}
		string mode = Plugin.SteamPadMode.Value ?? "Auto";
		if (failed || mode.Equals("Off", StringComparison.OrdinalIgnoreCase))
		{
			return 0;
		}
		Poll();
		if (!Connected || (GameReadsItNatively && !mode.Equals("Always", StringComparison.OrdinalIgnoreCase)))
		{
			return 0;
		}
		if (takeCfg != Plugin.SteamPadButtons.Value)
		{
			takeCfg = Plugin.SteamPadButtons.Value;
			take = 0;
			foreach (string part in (takeCfg ?? "").Split(','))
			{
				string p = part.Trim();
				int bit = Array.Find(names, n => n.name.Equals(p, StringComparison.OrdinalIgnoreCase)).bit;
				if (bit != 0)
				{
					take |= bit;
				}
				else if (p.Length > 0)
				{
					Plugin.L.LogWarning("SteamPad: unknown button '" + p + "' (DpadUp, DpadDown, DpadLeft, DpadRight, LB, RB, Menu, View, A, B, X, Y)");
				}
			}
		}
		return raw & take;
	}

	private static uint Get(uint user, out XState s)
	{
		s = default(XState);
		if (api == 0)
		{
			try
			{
				uint r = Get14(user, out s);
				api = 1;
				return r;
			}
			catch
			{
				api = 2;
			}
		}
		return (api == 1) ? Get14(user, out s) : Get910(user, out s);
	}

	private static void Poll()
	{
		if (Time.frameCount == seenFrame)
		{
			return;
		}
		seenFrame = Time.frameCount;
		prevRaw = raw;
		raw = 0;
		Connected = false;
		bool rescan = Time.unscaledTime >= scanAt;
		if (rescan)
		{
			scanAt = Time.unscaledTime + 2f;
		}
		try
		{
			for (uint i = 0; i < 4; i++)
			{
				// asking an empty slot is slow, so empty slots are only checked again every 2 s
				if (!connected[i] && !rescan)
				{
					continue;
				}
				connected[i] = Get(i, out var s) == 0;
				if (connected[i])
				{
					Connected = true;
					raw |= s.Buttons;
				}
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Plugin.L.LogWarning("SteamPad: XInput not available (" + ex.Message + ") - extra buttons off");
			return;
		}
		if (Connected && !foundLogged)
		{
			foundLogged = true;
			Plugin.L.LogInfo("SteamPad: gamepad found through Steam Input / XInput - its extra buttons can be used");
		}
		if (!Connected && !missingLogged && Time.unscaledTime > 30f)
		{
			missingLogged = true;
			Plugin.L.LogInfo("SteamPad: no XInput gamepad. For the Steam Frame's extra buttons without the Frame profile, Steam Input must be on for the game.");
		}
		WatchNative();
	}

	// Find out once whether the game (Rewired) also reads this pad. If it does, adding the buttons again would
	// double every press (menus opening and closing again), so the pad is left to the game.
	private static void WatchNative()
	{
		if (nativeDecided || !(Plugin.SteamPadMode.Value ?? "").Equals("Auto", StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		if ((raw & ~prevRaw) != 0 && pendingUntil < 0)
		{
			pendingUntil = Time.frameCount + 6;
		}
		if (pendingUntil < 0)
		{
			return;
		}
		bool seen = false;
		try
		{
			Player p = GameControls.Player;
			int n = ReInput.controllers.joystickCount;
			for (int i = 0; i < n && !seen; i++)
			{
				Joystick j = ReInput.controllers.Joysticks[i];
				if (j != null && p != null && p.controllers.ContainsController(j) && j.GetAnyButtonDown())
				{
					seen = true;
				}
			}
		}
		catch
		{
		}
		if (seen)
		{
			nativeHits++;
			pendingUntil = -1;
		}
		else if (Time.frameCount > pendingUntil)
		{
			nativeMisses++;
			pendingUntil = -1;
		}
		if (nativeHits >= 3)
		{
			nativeDecided = true;
			GameReadsItNatively = true;
			Plugin.L.LogInfo("SteamPad: the game reads this gamepad itself - its buttons are left to the game");
		}
		else if (nativeMisses >= 3)
		{
			nativeDecided = true;
			Plugin.L.LogInfo("SteamPad: the game does not see this gamepad - the mod passes its buttons on");
		}
	}
}
