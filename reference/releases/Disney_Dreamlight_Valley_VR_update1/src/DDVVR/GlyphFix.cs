using System;
using System.Reflection;
using Assets.Scripts.Gestures;
using HarmonyLib;
using Il2CppSystem;
using Mdl.Ui;
using Meta.Util;
using Rewired;
using UnityEngine;

namespace DDVVR;

internal static class GlyphFix
{
	private static int ok;

	private static int failed;

	private static float nextCheck;

	private static int fixes;

	private static float lastVR = 0.001f;

	private static float lastKb;

	private static bool kbBroken;

	public static bool VRInUse => lastKb <= lastVR;

	private static bool On
	{
		get
		{
			if (VRRig.Ready && Plugin.XboxButtonIcons.Value)
			{
				return lastKb <= lastVR;
			}
			return false;
		}
	}

	private static void Watch()
	{
		float unscaledTime = Time.unscaledTime;
		if (VRInput.PadButtons != 0 || VRInput.MainStick.sqrMagnitude > 0.1f || VRInput.OffStick.sqrMagnitude > 0.1f)
		{
			lastVR = unscaledTime;
		}
		if (kbBroken)
		{
			return;
		}
		try
		{
			if (Input.anyKeyDown)
			{
				lastKb = unscaledTime;
			}
		}
		catch
		{
			kbBroken = true;
		}
	}

	public static void Install(Harmony h)
	{
		System.Type typeFromHandle = typeof(InputDetectionHelper);
		System.Type[] args = new System.Type[1] { typeof(bool) };
		P(h, typeFromHandle, "IsKeyboard", args, "False");
		P(h, typeFromHandle, "IsGamepadController", args, "True");
		P(h, typeFromHandle, "IsControllerInUse", args, "True");
		P(h, typeFromHandle, "IsXboxOneController", System.Type.EmptyTypes, "True");
		P(h, typeFromHandle, "IsPs5Controller", System.Type.EmptyTypes, "False");
		P(h, typeFromHandle, "IsPs4Controller", System.Type.EmptyTypes, "False");
		P(h, typeFromHandle, "IsPsController", System.Type.EmptyTypes, "False");
		P(h, typeFromHandle, "IsNintendoController", System.Type.EmptyTypes, "False");
		P(h, typeFromHandle, "GetController", args, "Ctrl");
		P(h, typeFromHandle, "GetCurrentController", args, "CType");
		P(h, typeFromHandle, "GetLastControllerType", System.Type.EmptyTypes, "RType");
		System.Type typeFromHandle2 = typeof(UiRoot);
		P(h, typeFromHandle2, "GetCurrentController", args, "CType");
		P(h, typeFromHandle2, "IsControllerConnected", args, "True");
		P(h, typeFromHandle2, "IsPs5Controller", System.Type.EmptyTypes, "False");
		try
		{
			MethodInfo methodInfo = AccessTools.PropertyGetter(typeFromHandle2, "IsLastInputFromJoystick");
			if (methodInfo != null)
			{
				h.Patch(methodInfo, null, new HarmonyMethod(typeof(GlyphFix), "True"));
				ok++;
			}
			else
			{
				failed++;
			}
		}
		catch (System.Exception ex)
		{
			failed++;
			Plugin.L.LogWarning("Button pictures: IsLastInputFromJoystick: " + ex.Message);
		}
		Plugin.L.LogInfo("Button pictures (Xbox) patches: " + ok + " ok, " + failed + " failed");
	}

	private static void P(Harmony h, System.Type t, string name, System.Type[] args, string post)
	{
		try
		{
			MethodInfo methodInfo = AccessTools.Method(t, name, args);
			if (methodInfo == null)
			{
				failed++;
				Plugin.L.LogWarning("Button pictures: " + t.Name + "." + name + " not found");
			}
			else
			{
				h.Patch(methodInfo, null, new HarmonyMethod(typeof(GlyphFix), post));
				ok++;
			}
		}
		catch (System.Exception ex)
		{
			failed++;
			Plugin.L.LogWarning("Button pictures: " + name + ": " + ex.Message);
		}
	}

	private static void True(ref bool __result)
	{
		if (On)
		{
			__result = true;
		}
	}

	private static void False(ref bool __result)
	{
		if (On)
		{
			__result = false;
		}
	}

	private static void Ctrl(ref InputDetectionHelper.InputController __result)
	{
		if (On)
		{
			__result = InputDetectionHelper.InputController.XboxOne;
		}
	}

	private static void CType(ref ControlType __result)
	{
		if (On)
		{
			__result = ControlType.XboxOne;
		}
	}

	private static void RType(ref ControllerType __result)
	{
		if (On)
		{
			__result = ControllerType.Joystick;
		}
	}

	public static void Tick()
	{
		Watch();
		if (!On || Time.unscaledTime < nextCheck)
		{
			return;
		}
		nextCheck = Time.unscaledTime + 0.5f;
		try
		{
			BaseUiRoot instance = BaseUiRoot.Instance;
			if (instance == null)
			{
				return;
			}
			UiRoot uiRoot = instance.TryCast<UiRoot>();
			if (uiRoot == null)
			{
				return;
			}
			InputDetectionHelper.InputController currentControlType = uiRoot.CurrentControlType;
			if (currentControlType == InputDetectionHelper.InputController.XboxOne && uiRoot._rewiredControlType == ControlType.XboxOne)
			{
				return;
			}
			uiRoot.CurrentControlType = InputDetectionHelper.InputController.XboxOne;
			uiRoot._rewiredControlType = ControlType.XboxOne;
			try
			{
				uiRoot.OnJoystickChangeHander(active: true);
			}
			catch (System.Exception ex)
			{
				if (fixes < 3)
				{
					Plugin.L.LogWarning("Button pictures refresh: " + ex.Message);
				}
			}
			uiRoot.CurrentControlType = InputDetectionHelper.InputController.XboxOne;
			uiRoot._rewiredControlType = ControlType.XboxOne;
			try
			{
				Il2CppSystem.EventHandler onNewInputReceived = uiRoot.OnNewInputReceived;
				if (onNewInputReceived != null)
				{
					onNewInputReceived.Invoke(null, Il2CppSystem.EventArgs.Empty);
				}
			}
			catch
			{
			}
			if (fixes++ < 5)
			{
				Plugin.L.LogInfo("Button pictures: game was on " + currentControlType.ToString() + " - switched to Xbox One pad");
			}
		}
		catch (System.Exception ex2)
		{
			if (fixes++ < 5)
			{
				Plugin.L.LogWarning("Button pictures: " + ex2.Message);
			}
		}
	}
}
