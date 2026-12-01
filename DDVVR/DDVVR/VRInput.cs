using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace DDVVR;

internal static class VRInput
{
	public struct Source
	{
		public int Control;

		public int Mode;

		public int Control2;
	}

	public const int ControlCount = 18;

	private const float TapTime = 0.35f;

	private const float HoldTime = 0.5f;

	private const float PulseTime = 0.12f;

	private static readonly Dictionary<PadControl, List<Source>> map = new Dictionary<PadControl, List<Source>>();

	private static readonly bool[] pressed = new bool[18];

	private static readonly bool[] prevPressed = new bool[18];

	private static readonly float[] analog = new float[18];

	private static readonly float[] downTime = new float[18];

	private static readonly float[] tapUntil = new float[18];

	private static readonly bool[] holdFired = new bool[18];

	private static readonly bool[] suppressed = new bool[18];

	private static int lastFrame = -1;

	public static Vector2 MainStick;

	public static Vector2 OffStick;

	public static bool MenuContext;

	private static List<Source> laserSources = new List<Source>();

	public static uint PadButtons;

	public static Vector2 PadLeftStick;

	public static Vector2 PadRightStick;

	public static float PadLeftTrigger;

	public static float PadRightTrigger;

	private static readonly List<int[]> combos = new List<int[]>();

	private const float ComboWait = 0.2f;

	private static int stepDirX;

	private static int stepDirY;

	private static float stepNextX;

	private static float stepNextY;

	private static List<Source> viewToggle;

	private static string viewToggleCfg;

	private static bool viewTogglePrev;

	private static bool viewToggleFired;

	private static float viewToggleSince = -1f;

	/// <summary>Pad buttons the Steam Frame has for real (d-pad, LB, RB, Start, Back). With Frame controllers
	/// these come only from the real buttons; with Quest/Index controllers the original VR shortcuts stay.</summary>
	public static uint FrameOwned => (OpenXRExtra.FrameActive && Plugin.FrameLayout.Value) ? 0x3C0Fu : 0u;

	public static int MainIndex => (!Plugin.LeftHanded.Value) ? 1 : 0;

	public static int OffIndex => Plugin.LeftHanded.Value ? 1 : 0;

	public static bool Active => VRRig.Ready;

	public static bool ViewToggleHeld => viewToggleSince >= 0f;

	public static List<Source> Parse(string value, string what)
	{
		List<Source> list = new List<Source>();
		string[] array = (value ?? "").Split(',');
		for (int i = 0; i < array.Length; i++)
		{
			string text = array[i].Trim();
			if (text.Length == 0)
			{
				continue;
			}
			int mode = 0;
			if (text.EndsWith(":tap", StringComparison.OrdinalIgnoreCase))
			{
				mode = 1;
				text = text.Substring(0, text.Length - 4);
			}
			else if (text.EndsWith(":hold", StringComparison.OrdinalIgnoreCase))
			{
				mode = 2;
				text = text.Substring(0, text.Length - 5);
			}
			try
			{
				bool flag = text.Contains("*");
				string[] array2 = text.Split('+', '*');
				Source item = new Source
				{
					Control = (int)(VRControl)Enum.Parse(typeof(VRControl), array2[0].Trim(), ignoreCase: true),
					Mode = mode,
					Control2 = -1
				};
				if (array2.Length > 1)
				{
					item.Control2 = (int)(VRControl)Enum.Parse(typeof(VRControl), array2[1].Trim(), ignoreCase: true);
					item.Mode = 0;
					combos.Add(new int[4]
					{
						item.Control,
						item.Control2,
						flag ? 1 : 0,
						0
					});
				}
				list.Add(item);
			}
			catch
			{
				Plugin.L.LogWarning("Unknown VR control '" + text + "' for " + what);
			}
		}
		return list;
	}

	public static void LoadMapping()
	{
		map.Clear();
		combos.Clear();
		foreach (KeyValuePair<PadControl, ConfigEntry<string>> item in Plugin.PadMap)
		{
			int before = combos.Count;
			map[item.Key] = Parse(item.Value.Value, item.Key.ToString());
			// remember which shortcut combos belong to buttons the Steam Frame has for real
			if ((0x3C0Fu & (1u << (int)item.Key)) != 0)
			{
				for (int k = before; k < combos.Count; k++)
				{
					combos[k][3] = 1;
				}
			}
		}
		laserSources = Parse(Plugin.LaserButton.Value, "LaserButton");
		viewToggleCfg = Plugin.ViewToggleButton.Value;
		viewToggle = Parse(viewToggleCfg, "ViewToggleButton");
	}

	public static void EnsureFrame()
	{
		int frameCount = Time.frameCount;
		if (frameCount == lastFrame)
		{
			return;
		}
		lastFrame = frameCount;
		if (map.Count == 0)
		{
			LoadMapping();
		}
		Array.Copy(pressed, prevPressed, 18);
		MenuContext = Game.MenuContext;
		if (!Active)
		{
			for (int i = 0; i < 18; i++)
			{
				pressed[i] = false;
				analog[i] = 0f;
			}
			MainStick = (OffStick = Vector2.zero);
			ClearPad();
			return;
		}
		try
		{
			Poll();
		}
		catch (Exception ex)
		{
			Plugin.L.LogError("VR input poll failed: " + ex.Message);
			return;
		}
		bool flag = pressed[4] && pressed[13];
		bool flag2 = pressed[12] && pressed[13];
		bool flag3 = pressed[10] && pressed[1] && Game.FirstPerson;
		float unscaledTime = Time.unscaledTime;
		for (int j = 0; j < 18; j++)
		{
			if (pressed[j] && !prevPressed[j])
			{
				downTime[j] = unscaledTime;
				holdFired[j] = false;
				suppressed[j] = false;
			}
			if (flag && (j == 4 || j == 13))
			{
				suppressed[j] = true;
			}
			if (flag2 && (j == 12 || j == 13))
			{
				suppressed[j] = true;
			}
			if (flag3 && j == 10)
			{
				suppressed[j] = true;
			}
			foreach (int[] combo in combos)
			{
				if (combo[3] == 1 && FrameOwned != 0)
				{
					continue;
				}
				if (((j == combo[0] && combo[2] == 0) || j == combo[1]) && pressed[combo[0]] && pressed[combo[1]])
				{
					suppressed[j] = true;
				}
			}
			if (!pressed[j] && prevPressed[j] && !suppressed[j] && !holdFired[j] && unscaledTime - downTime[j] <= 0.35f)
			{
				tapUntil[j] = unscaledTime + 0.12f;
			}
			if (pressed[j] && !suppressed[j] && unscaledTime - downTime[j] >= 0.5f)
			{
				holdFired[j] = true;
			}
		}
		ComputePad(unscaledTime);
	}

	private static void ClearPad()
	{
		PadButtons = 0u;
		PadLeftStick = (PadRightStick = Vector2.zero);
		PadLeftTrigger = (PadRightTrigger = 0f);
	}

	private static void Poll()
	{
		int mainIndex = MainIndex;
		int offIndex = OffIndex;
		Native.GetThumbstickAxis(mainIndex, out var x, out var y);
		MainStick = Dead(new Vector2(x, y));
		Native.GetThumbstickAxis(offIndex, out x, out y);
		OffStick = Dead(new Vector2(x, y));
		SetAnalog(VRControl.MainTrigger, Native.GetTriggerValue(mainIndex));
		SetAnalog(VRControl.MainGrip, Native.GetGripValue(mainIndex));
		SetAnalog(VRControl.OffTrigger, Native.GetTriggerValue(offIndex));
		SetAnalog(VRControl.OffGrip, Native.GetGripValue(offIndex));
		SetDigital(VRControl.MainPrimary, Native.GetPrimaryButton(mainIndex));
		SetDigital(VRControl.MainSecondary, Native.GetSecondaryButton(mainIndex));
		SetDigital(VRControl.MainStickClick, Native.GetThumbstickClick(mainIndex));
		SetDigital(VRControl.OffPrimary, Native.GetPrimaryButton(offIndex));
		SetDigital(VRControl.OffSecondary, Native.GetSecondaryButton(offIndex));
		SetDigital(VRControl.OffStickClick, Native.GetThumbstickClick(offIndex));
		if (OpenXRExtra.Active && OpenXRExtra.FrameActive)
		{
			// Steam Frame: A/B/X/Y all sit on the right controller. X/Y act as the mod's "left X/Y" (OffPrimary/OffSecondary).
			int xb = OpenXRExtra.Buttons;
			if ((xb & 0x1000) != 0) SetDigital(VRControl.MainPrimary, on: true);
			if ((xb & 0x2000) != 0) SetDigital(VRControl.MainSecondary, on: true);
			if ((xb & 0x4000) != 0) SetDigital(VRControl.OffPrimary, on: true);
			if ((xb & 0x8000) != 0) SetDigital(VRControl.OffSecondary, on: true);
		}
		SetStick(VRControl.MainStickUp, MainStick);
		SetStick(VRControl.OffStickUp, OffStick);
	}

	private static void SetDigital(VRControl c, bool on)
	{
		pressed[(int)c] = on;
		analog[(int)c] = (on ? 1f : 0f);
	}

	private static void SetAnalog(VRControl c, float v)
	{
		analog[(int)c] = v;
		pressed[(int)c] = (prevPressed[(int)c] ? (v > 0.35f) : (v > 0.55f));
	}

	private static void SetStick(VRControl up, Vector2 v)
	{
		analog[(int)up] = Mathf.Max(0f, v.y);
		analog[(int)(up + 1)] = Mathf.Max(0f, 0f - v.y);
		analog[(int)(up + 2)] = Mathf.Max(0f, 0f - v.x);
		analog[(int)(up + 3)] = Mathf.Max(0f, v.x);
		pressed[(int)up] = (prevPressed[(int)up] ? (v.y > 0.45f) : (v.y > 0.6f));
		pressed[(int)(up + 1)] = (prevPressed[(int)(up + 1)] ? (v.y < -0.45f) : (v.y < -0.6f));
		pressed[(int)(up + 2)] = (prevPressed[(int)(up + 2)] ? (v.x < -0.45f) : (v.x < -0.6f));
		pressed[(int)(up + 3)] = (prevPressed[(int)(up + 3)] ? (v.x > 0.45f) : (v.x > 0.6f));
	}

	private static Vector2 Dead(Vector2 v)
	{
		float value = Plugin.StickDeadzone.Value;
		float magnitude = v.magnitude;
		if (magnitude < value)
		{
			return Vector2.zero;
		}
		return v / magnitude * Mathf.Clamp01((magnitude - value) / (1f - value));
	}

	public static bool SourceActive(Source s, float now)
	{
		if (s.Control2 >= 0)
		{
			if (pressed[s.Control])
			{
				return pressed[s.Control2];
			}
			return false;
		}
		int control = s.Control;
		if (suppressed[control])
		{
			return false;
		}
		switch (s.Mode)
		{
		case 1:
			return now < tapUntil[control];
		case 2:
			if (pressed[control])
			{
				return holdFired[control];
			}
			return false;
		default:
			return pressed[control];
		}
	}

	private static bool ComboFirst(int c)
	{
		foreach (int[] combo in combos)
		{
			if (combo[0] == c && combo[2] == 0 && !(combo[3] == 1 && FrameOwned != 0))
			{
				return true;
			}
		}
		return false;
	}

	private static float SourceValue(Source s, float now)
	{
		if (s.Mode != 0 || s.Control2 >= 0)
		{
			if (!SourceActive(s, now))
			{
				return 0f;
			}
			return 1f;
		}
		int control = s.Control;
		if (suppressed[control])
		{
			return 0f;
		}
		if (ComboFirst(control))
		{
			if (pressed[control] && now - downTime[control] < 0.2f)
			{
				return 0f;
			}
			if (!pressed[control] && now < tapUntil[control])
			{
				return 1f;
			}
		}
		return analog[control];
	}

	private static float Value(PadControl c, float now)
	{
		if (!map.TryGetValue(c, out var value))
		{
			return 0f;
		}
		float num = 0f;
		foreach (Source item in value)
		{
			num = Mathf.Max(num, SourceValue(item, now));
		}
		return num;
	}

	private static void ComputePad(float now)
	{
		ClearPad();
		bool menuContext = MenuContext;
		bool flag = Game.BuildMode && Plugin.BuildModeGamepad.Value;
		// Steam Frame: d-pad, LB, RB, Start, Back are real buttons (merged in SteamPad.Merge), not VR shortcuts
		uint frameOwned = FrameOwned;
		for (int i = 0; i <= 13; i++)
		{
			if ((frameOwned & (1u << i)) != 0)
			{
				continue;
			}
			if (Value((PadControl)i, now) > 0.5f)
			{
				PadButtons |= (uint)(1 << i);
			}
		}
		PadLeftTrigger = Value(PadControl.LeftTrigger, now);
		PadRightTrigger = Value(PadControl.RightTrigger, now);
		if (ViewToggleHeld)
		{
			PadButtons &= 4294964735u;
		}
		if (!menuContext && Plugin.PointerInteract.Value && (pressed[1] || Pointer.On) && Game.Driving && !SettingsMenu.Open)
		{
			VRControl[] array = new VRControl[1] { VRControl.MainPrimary };
			foreach (VRControl vRControl in array)
			{
				foreach (KeyValuePair<PadControl, List<Source>> item in map)
				{
					foreach (Source item2 in item.Value)
					{
						if (item2.Control == (int)vRControl && item2.Control2 < 0)
						{
							PadButtons &= (uint)(~(1 << (int)item.Key));
						}
					}
				}
			}
		}
		if (Pointer.InjectA)
		{
			PadButtons |= 64u;
		}
		if (!menuContext && Game.FirstPerson && (OpenXRExtra.FrameActive ? Plugin.FrameSwapXBFirstPerson.Value : Plugin.SwapXBFirstPerson.Value))
		{
			uint num = 128u;
			uint num2 = 32u;
			bool flag2 = (PadButtons & num) != 0;
			bool flag3 = (PadButtons & num2) != 0;
			PadButtons &= ~(num | num2);
			if (flag2)
			{
				PadButtons |= num2;
			}
			if (flag3)
			{
				PadButtons |= num;
			}
		}
		// a physical swing presses the game's "use tool" (pad X, after the X/B swap)
		if (!menuContext && (ToolSwing.InjectX || ToolCast.HoldX))
		{
			PadButtons |= 128u;
		}
		bool flag4 = !menuContext && Game.Driving && Game.FirstPerson && Plugin.AimWithHand.Value && !Plugin.RightStickInGameplay.Value;
		if (flag)
		{
			PadButtons &= ~Plugin.StickMappedButtons();
			PadRightStick = MainStick;
		}
		else if (menuContext)
		{
			PadButtons &= ~Plugin.StickMappedButtons();
			if (pressed[5])
			{
				PadButtons |= 1u;
			}
			if (pressed[6])
			{
				PadButtons |= 2u;
			}
			if (pressed[7])
			{
				PadButtons |= 4u;
			}
			if (pressed[8])
			{
				PadButtons |= 8u;
			}
			PadRightStick = MainStick;
		}
		else
		{
			bool flag5 = false;
			foreach (KeyValuePair<PadControl, List<Source>> item3 in map)
			{
				if ((frameOwned & (1u << (int)item3.Key)) != 0)
				{
					continue;
				}
				foreach (Source item4 in item3.Value)
				{
					if (item4.Control2 >= 0 && item4.Control2 >= 5 && item4.Control2 <= 8 && pressed[item4.Control])
					{
						flag5 = true;
					}
				}
			}
			if (flag4)
			{
				if (Plugin.AimStickWhen.Value == "Always" || PadLeftTrigger > 0.5f || PadRightTrigger > 0.3f)
				{
					PadRightStick = Game.AimStick;
				}
			}
			else if (!flag5 && (!Game.FirstPerson || Plugin.RightStickInGameplay.Value))
			{
				PadRightStick = MainStick;
			}
		}
		PadLeftStick = ((menuContext || !Game.FirstPerson || HandHud.WheelOpen) ? OffStick : RotateMovement(OffStick));
		if (menuContext && !flag && Plugin.MenuStickSteps.Value)
		{
			PadLeftStick = MenuSteps(OffStick, now);
		}
		try
		{
			SteamPad.Merge(ref PadButtons, ref PadLeftTrigger, ref PadRightTrigger, ref PadLeftStick, ref PadRightStick);
		}
		catch (Exception exSp)
		{
			Plugin.L.LogWarning("SteamPad merge failed: " + exSp.Message);
		}
		if (HandModels.Adjusting || HandModels.WaitRelease || ItemCalibration.Active || ItemCalibration.WaitRelease)
		{
			PadButtons = 0u;
			PadRightStick = Vector2.zero;
			PadLeftTrigger = (PadRightTrigger = 0f);
			if (HandModels.Adjusting || ItemCalibration.Active)
			{
				PadLeftStick = Vector2.zero;
			}
		}
		if (SettingsMenu.Open || SettingsMenu.WaitRelease)
		{
			PadButtons = 0u;
			PadRightStick = (PadLeftStick = Vector2.zero);
			PadLeftTrigger = (PadRightTrigger = 0f);
		}
	}

	private static Vector2 MenuSteps(Vector2 st, float now)
	{
		return new Vector2(Step(st.x, ref stepDirX, ref stepNextX, now), Step(st.y, ref stepDirY, ref stepNextY, now));
	}

	private static float Step(float v, ref int dir, ref float next, float now)
	{
		int num = ((v > 0.6f) ? 1 : ((v < -0.6f) ? (-1) : ((!(Mathf.Abs(v) < 0.4f)) ? dir : 0)));
		if (num == 0)
		{
			dir = 0;
			return 0f;
		}
		if (num != dir)
		{
			dir = num;
			next = now + Plugin.MenuRepeatDelay.Value;
			return num;
		}
		if (now >= next)
		{
			next = now + Plugin.MenuRepeatRate.Value;
			return num;
		}
		return 0f;
	}

	private static Vector2 RotateMovement(Vector2 stick)
	{
		return RotateStick(stick, Plugin.MovementDirection.Value);
	}

	private static Vector2 RotateStick(Vector2 stick, string mode)
	{
		VRRig i = VRRig.I;
		if (i == null || !i.TrackingValid || !Game.HasGameYaw)
		{
			return stick;
		}
		float target;
		if (mode == "OffHand")
		{
			target = i.OffAim.eulerAngles.y;
		}
		else
		{
			target = ((mode == "Aim") ? i.MainAim.eulerAngles.y : i.HeadWorldYaw);
		}
		float f = Mathf.DeltaAngle(Game.GameYaw, target) * Mathf.Deg2Rad;
		float num = Mathf.Cos(f);
		float num2 = Mathf.Sin(f);
		return new Vector2(stick.x * num + stick.y * num2, (0f - stick.x) * num2 + stick.y * num);
	}

	public static bool ViewTogglePressed()
	{
		EnsureFrame();
		if (viewToggle == null)
		{
			return false;
		}
		bool flag = false;
		foreach (Source item in viewToggle)
		{
			int num;
			if (item.Control2 < 0)
			{
				if (!pressed[item.Control])
				{
					continue;
				}
				num = ((!suppressed[item.Control]) ? 1 : 0);
			}
			else
			{
				if (!pressed[item.Control])
				{
					continue;
				}
				num = (pressed[item.Control2] ? 1 : 0);
			}
			if (num != 0)
			{
				flag = true;
			}
		}
		if (pressed[13])
		{
			flag = false;
		}
		float unscaledTime = Time.unscaledTime;
		if (!flag)
		{
			viewToggleSince = -1f;
			viewToggleFired = false;
			viewTogglePrev = false;
			return false;
		}
		if (viewToggleSince < 0f)
		{
			viewToggleSince = unscaledTime;
		}
		viewTogglePrev = true;
		if (!viewToggleFired && unscaledTime - viewToggleSince >= Plugin.ViewToggleHold.Value)
		{
			viewToggleFired = true;
			return true;
		}
		return false;
	}

	public static bool LaserHeld()
	{
		float unscaledTime = Time.unscaledTime;
		foreach (Source laserSource in laserSources)
		{
			if (SourceActive(laserSource, unscaledTime))
			{
				return true;
			}
		}
		return false;
	}

	public static bool IsPressed(VRControl c)
	{
		EnsureFrame();
		return pressed[(int)c];
	}

	public static bool WasPressed(VRControl c)
	{
		EnsureFrame();
		if (pressed[(int)c])
		{
			return !prevPressed[(int)c];
		}
		return false;
	}

	public static bool Tapped(VRControl c)
	{
		EnsureFrame();
		return SourceActive(new Source
		{
			Control = (int)c,
			Mode = 1,
			Control2 = -1
		}, Time.unscaledTime);
	}

	public static bool IsMapped(VRControl c)
	{
		foreach (KeyValuePair<PadControl, List<Source>> item in map)
		{
			foreach (Source item2 in item.Value)
			{
				if (item2.Control == (int)c)
				{
					return true;
				}
			}
		}
		return false;
	}

	public static void Haptic(bool mainHand, float amplitude, float seconds)
	{
		if (!Active || !Plugin.Haptics.Value)
		{
			return;
		}
		try
		{
			Native.SendHapticPulse(mainHand ? MainIndex : OffIndex, amplitude, seconds);
		}
		catch
		{
		}
	}
}
