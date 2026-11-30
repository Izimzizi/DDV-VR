using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Rewired;
using UnityEngine;

namespace DDVVR;

/// <summary>
/// Local addition: the native OpenXR layer only knows Quest/Index-style inputs (A, B, X, Y, triggers, grips,
/// sticks), so controllers with more buttons (Steam Frame: d-pad, bumpers, View, Menu, X/Y on the right
/// controller) lose them. Steam Input still delivers the whole controller as a gamepad (XInput), so this reads
/// that pad and merges the buttons OpenXR can't see into the mod's virtual pad.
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

	// XInput bit for each PadControl (same order as the PadControl enum; triggers are analog, handled separately)
	private static readonly ushort[] xBit = new ushort[14]
	{
		0x0001, 0x0002, 0x0004, 0x0008, // d-pad up, down, left, right
		0x8000, 0x2000, 0x1000, 0x4000, // Y (north), B (east), A (south), X (west)
		0x0040, 0x0080,                 // left / right stick click
		0x0100, 0x0200,                 // left / right bumper
		0x0010, 0x0020                  // Menu (Start), View (Back/Select)
	};

	private static int api;
	private static readonly bool[] connected = new bool[4];
	private static float nextScan;
	private static int lastFrame = -1;
	private static ushort raw;
	private static ushort prevRaw;
	private static byte rawLT;
	private static byte rawRT;
	private static short rawLX, rawLY, rawRX, rawRY;
	private static uint take;
	private static string takeCfg;
	private static ushort comboMask;
	private static string comboCfg;
	private static bool comboLatched;
	private static bool foundLogged;
	private static bool missingLogged;
	private static bool failed;
	private static int pendingUntil = -1;
	private static int nativeHits;
	private static int nativeMisses;
	private static bool nativeDecided;
	private static int pressLogs;

	/// <summary>True when the game already reads the Steam pad itself (then its buttons are not added again).</summary>
	public static bool GameReadsItNatively;

	public static bool Connected { get; private set; }

	/// <summary>The settings-menu combo (default View + Menu) is held.</summary>
	public static bool ComboHeld => Connected && comboMask != 0 && (raw & comboMask) == comboMask;

	/// <summary>A button of the combo is still held (to wait for release after the settings menu toggles).</summary>
	public static bool ComboAnyHeld => Connected && (raw & comboMask) != 0;

	private static bool Enabled
	{
		get
		{
			string m = Plugin.SteamPadMode.Value ?? "Auto";
			return !m.Equals("Off", StringComparison.OrdinalIgnoreCase) && !VirtualGamepad.Active;
		}
	}

	private static uint ParseList(string s, char sep)
	{
		uint m = 0;
		foreach (string part in (s ?? "").Split(sep))
		{
			string p = part.Trim();
			if (p.Length == 0)
			{
				continue;
			}
			if (Enum.TryParse<PadControl>(p, true, out var c))
			{
				m |= (uint)(1 << (int)c);
			}
			else
			{
				Plugin.L.LogWarning("SteamPad: unknown pad button '" + p + "' (names: DpadUp, ButtonNorth, LeftShoulder, Start, Select, LeftTrigger...)");
			}
		}
		return m;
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
		if (Time.frameCount == lastFrame)
		{
			return;
		}
		lastFrame = Time.frameCount;
		prevRaw = raw;
		raw = 0;
		rawLT = rawRT = 0;
		rawLX = rawLY = rawRX = rawRY = 0;
		Connected = false;
		if (OpenXRExtra.Active && OpenXRExtra.FrameActive)
		{
			// buttons from the OpenXR extra actions (Steam Frame); A/B/X/Y already go through the VR controls
			raw = (ushort)(OpenXRExtra.Buttons & 0x0FFF);
			Connected = true;
			return;
		}
		if (failed || !Enabled)
		{
			return;
		}
		bool rescan = Time.unscaledTime >= nextScan;
		if (rescan)
		{
			nextScan = Time.unscaledTime + 2f;
		}
		try
		{
			for (uint i = 0; i < 4; i++)
			{
				// polling an empty slot is slow, so empty slots are only re-checked every 2 s
				if (!connected[i] && !rescan)
				{
					continue;
				}
				connected[i] = Get(i, out var s) == 0;
				if (!connected[i])
				{
					continue;
				}
				Connected = true;
				raw |= s.Buttons;
				rawLT = Math.Max(rawLT, s.LT);
				rawRT = Math.Max(rawRT, s.RT);
				if (Math.Abs((int)s.LX) + Math.Abs((int)s.LY) > Math.Abs((int)rawLX) + Math.Abs((int)rawLY))
				{
					rawLX = s.LX;
					rawLY = s.LY;
				}
				if (Math.Abs((int)s.RX) + Math.Abs((int)s.RY) > Math.Abs((int)rawRX) + Math.Abs((int)rawRY))
				{
					rawRX = s.RX;
					rawRY = s.RY;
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
			Plugin.L.LogInfo("SteamPad: gamepad found through Steam Input / XInput - d-pad, bumpers, View, Menu and X/Y come from it");
		}
		if (!Connected && !missingLogged && Time.unscaledTime > 30f)
		{
			missingLogged = true;
			Plugin.L.LogInfo("SteamPad: no XInput gamepad yet. For the extra Steam Frame buttons, Steam Input must be on for the game (and SteamVR's 'use as gamepad' if needed).");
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
		if ((raw & ~prevRaw & ~comboMask) != 0 && pendingUntil < 0)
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
			Player p = ReInput.players.GetPlayer(Plugin.RewiredPlayer.Value);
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
			Plugin.L.LogInfo("SteamPad: the game reads this gamepad itself - its buttons are left to the game (only the settings combo is used)");
		}
		else if (nativeMisses >= 3)
		{
			nativeDecided = true;
			Plugin.L.LogInfo("SteamPad: the game does not see this gamepad - the mod passes its buttons on");
		}
	}

	/// <summary>Called at the end of VRInput.ComputePad: adds the Steam pad's buttons to the mod's virtual pad.</summary>
	public static void Merge(ref uint buttons, ref float lt, ref float rt, ref Vector2 ls, ref Vector2 rs)
	{
		if (takeCfg != Plugin.SteamPadButtons.Value)
		{
			takeCfg = Plugin.SteamPadButtons.Value;
			take = ParseList(takeCfg, ',');
		}
		if (comboCfg != Plugin.SteamPadSettingsCombo.Value)
		{
			comboCfg = Plugin.SteamPadSettingsCombo.Value;
			uint m = ParseList(comboCfg, '+');
			comboMask = 0;
			for (int i = 0; i < 14; i++)
			{
				if ((m & (1u << i)) != 0)
				{
					comboMask |= xBit[i];
				}
			}
		}
		Poll();
		if (!Connected)
		{
			return;
		}
		// While the settings combo is used, its buttons don't reach the game (until all are released).
		if (ComboHeld)
		{
			comboLatched = true;
		}
		else if ((raw & comboMask) == 0)
		{
			comboLatched = false;
		}
		if (GameReadsItNatively && !(OpenXRExtra.Active && OpenXRExtra.FrameActive))
		{
			return;
		}
		ushort use = raw;
		if (comboLatched)
		{
			use = (ushort)(use & ~comboMask);
		}
		uint added = 0;
		for (int i = 0; i < 14; i++)
		{
			if ((take & (1u << i)) != 0 && (use & xBit[i]) != 0)
			{
				added |= 1u << i;
			}
		}
		if ((added & ~buttons) != 0 && pressLogs++ < 20)
		{
			Plugin.L.LogInfo("SteamPad press: " + Names(added & ~buttons));
		}
		buttons |= added;
		if ((take & (1u << (int)PadControl.LeftTrigger)) != 0)
		{
			lt = Mathf.Max(lt, rawLT / 255f);
		}
		if ((take & (1u << (int)PadControl.RightTrigger)) != 0)
		{
			rt = Mathf.Max(rt, rawRT / 255f);
		}
		if (Plugin.SteamPadSticks.Value)
		{
			Vector2 l = Stick(rawLX, rawLY);
			Vector2 r = Stick(rawRX, rawRY);
			if (l.sqrMagnitude > ls.sqrMagnitude)
			{
				ls = l;
			}
			if (r.sqrMagnitude > rs.sqrMagnitude)
			{
				rs = r;
			}
		}
	}

	private static Vector2 Stick(short x, short y)
	{
		Vector2 v = new Vector2(x / 32767f, y / 32767f);
		if (v.magnitude < Plugin.StickDeadzone.Value)
		{
			return Vector2.zero;
		}
		return Vector2.ClampMagnitude(v, 1f);
	}

	private static string Names(uint m)
	{
		List<string> l = new List<string>();
		for (int i = 0; i < 16; i++)
		{
			if ((m & (1u << i)) != 0)
			{
				l.Add(((PadControl)i).ToString());
			}
		}
		return string.Join(" ", l);
	}
}
