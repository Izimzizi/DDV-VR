using System;
using System.Reflection;
using HarmonyLib;
using Mdl.InputSystem;
using Rewired;
using UnityEngine;

namespace DDVVR;

internal static class Patches
{
	private static Harmony h;

	private static int ok;

	private static int failed;

	private static Joystick padCache;

	private static float padCheck;

	private static bool provLogged;

	private static bool provHit;

	public static void Install(Harmony harmony)
	{
		h = harmony;
		Type[] array = new Type[1] { typeof(string) };
		Type[] array2 = new Type[1] { typeof(int) };
		Type typeFromHandle = typeof(Player);
		string[][] array3 = new string[19][]
		{
			new string[2] { "GetButton", "Btn" },
			new string[2] { "GetButtonDown", "Down" },
			new string[2] { "GetButtonUp", "Up" },
			new string[2] { "GetButtonPrev", "Prev" },
			new string[2] { "GetButtonSinglePressHold", "Btn" },
			new string[2] { "GetButtonSinglePressDown", "Down" },
			new string[2] { "GetButtonSinglePressUp", "Up" },
			new string[2] { "GetButtonRepeating", "Down" },
			new string[2] { "GetNegativeButton", "NBtn" },
			new string[2] { "GetNegativeButtonDown", "NDown" },
			new string[2] { "GetNegativeButtonUp", "NUp" },
			new string[2] { "GetNegativeButtonPrev", "NPrev" },
			new string[2] { "GetNegativeButtonSinglePressHold", "NBtn" },
			new string[2] { "GetNegativeButtonSinglePressDown", "NDown" },
			new string[2] { "GetNegativeButtonRepeating", "NDown" },
			new string[2] { "GetAxis", "Ax" },
			new string[2] { "GetAxisRaw", "Ax" },
			new string[2] { "GetAxisPrev", "AxPrev" },
			new string[2] { "GetAxisRawPrev", "AxPrev" }
		};
		foreach (string[] array4 in array3)
		{
			Post(typeFromHandle, array4[0], array, array4[1] + "S");
			Post(typeFromHandle, array4[0], array2, array4[1] + "I");
		}
		Type[][] array5 = new Type[2][] { array, array2 };
		foreach (Type[] array6 in array5)
		{
			MethodInfo methodInfo = AccessTools.Method(typeFromHandle, "GetButtonTimePressed", array6);
			if (methodInfo != null)
			{
				Post(typeFromHandle, "GetButtonTimePressed", array6, ((methodInfo.ReturnType == typeof(double)) ? "TimeD" : "TimeF") + ((array6 == array) ? "S" : "I"));
			}
		}
		Post(typeFromHandle, "GetAxis2D", new Type[2]
		{
			typeof(int),
			typeof(int)
		}, "Ax2I");
		Post(typeFromHandle, "GetAxis2D", new Type[2]
		{
			typeof(string),
			typeof(string)
		}, "Ax2S");
		Post(typeFromHandle, "GetAxis2DRaw", new Type[2]
		{
			typeof(int),
			typeof(int)
		}, "Ax2I");
		Post(typeFromHandle, "GetAxis2DRaw", new Type[2]
		{
			typeof(string),
			typeof(string)
		}, "Ax2S");
		Post(typeFromHandle, "GetAnyButton", Type.EmptyTypes, "AnyPost");
		Post(typeFromHandle, "GetAnyButtonDown", Type.EmptyTypes, "AnyDownPost");
		Type[] array7 = new Type[2]
		{
			typeof(ReInput),
			typeof(Player)
		};
		for (int i = 0; i < array7.Length; i++)
		{
			Type[] nestedTypes = array7[i].GetNestedTypes();
			foreach (Type type in nestedTypes)
			{
				if (!type.Name.Contains("ControllerHelper"))
				{
					continue;
				}
				MethodInfo[] methods = type.GetMethods();
				foreach (MethodInfo methodInfo2 in methods)
				{
					try
					{
						if (methodInfo2.GetParameters().Length == 0)
						{
							if (methodInfo2.Name == "GetLastActiveController" && methodInfo2.ReturnType == typeof(Controller))
							{
								h.Patch(methodInfo2, null, new HarmonyMethod(typeof(Patches), "LastPost"));
								ok++;
							}
							else if (methodInfo2.Name == "GetLastActiveControllerType" && methodInfo2.ReturnType == typeof(ControllerType))
							{
								h.Patch(methodInfo2, null, new HarmonyMethod(typeof(Patches), "LastTypePost"));
								ok++;
							}
						}
					}
					catch (Exception ex)
					{
						failed++;
						Plugin.L.LogWarning("Patch " + methodInfo2.Name + ": " + ex.Message);
					}
				}
			}
		}
		Type typeFromHandle2 = typeof(RewiredInputProvider.RewiredPlayerInputProvider);
		Post(typeFromHandle2, "GetBool", array, "PBool");
		Post(typeFromHandle2, "GetFloat", array, "PFloat");
		Post(typeFromHandle2, "GetFloatRaw", array, "PFloat");
		Post(typeFromHandle2, "GetAxis2D", new Type[2]
		{
			typeof(string),
			typeof(string)
		}, "PAxis2");
		Post(typeFromHandle2, "GetAxis2DRaw", new Type[2]
		{
			typeof(string),
			typeof(string)
		}, "PAxis2");
		GlyphFix.Install(h);
		EventBridge.Install(h);
		Plugin.L.LogInfo("Harmony patches: " + ok + " ok, " + failed + " failed (missing Rewired overloads are normal for this game)");
	}

	private static void Post(Type t, string name, Type[] args, string post)
	{
		try
		{
			MethodInfo methodInfo = AccessTools.Method(t, name, args);
			if (methodInfo == null)
			{
				failed++;
				Plugin.Verbose("Patch target not found: " + t.Name + "." + name);
			}
			else
			{
				h.Patch(methodInfo, null, new HarmonyMethod(typeof(Patches), post));
				ok++;
			}
		}
		catch (Exception ex)
		{
			failed++;
			Plugin.L.LogWarning("Failed to patch " + t.Name + "." + name + ": " + ex.Message);
		}
	}

	private static void Pre(Type t, string name, Type[] args, string pre)
	{
		try
		{
			MethodInfo methodInfo = AccessTools.Method(t, name, args);
			if (methodInfo == null)
			{
				failed++;
				Plugin.L.LogWarning("Patch target not found: " + t.Name + "." + name);
			}
			else
			{
				h.Patch(methodInfo, new HarmonyMethod(typeof(Patches), pre));
				ok++;
			}
		}
		catch (Exception ex)
		{
			failed++;
			Plugin.L.LogWarning("Failed to patch " + t.Name + "." + name + ": " + ex.Message);
		}
	}

	private static Joystick Pad()
	{
		if (Time.unscaledTime > padCheck || (padCache != null && padCache.WasCollected))
		{
			padCheck = Time.unscaledTime + 1f;
			padCache = null;
			try
			{
				if (ReInput.controllers.joystickCount > 0)
				{
					padCache = ReInput.controllers.Joysticks[0];
				}
			}
			catch
			{
			}
		}
		return padCache;
	}

	private static bool PadMode()
	{
		if (VRRig.Ready)
		{
			return Plugin.ForceGamepadMode.Value;
		}
		return false;
	}

	private static void LastPost(ref Controller __result)
	{
		if (!PadMode())
		{
			return;
		}
		try
		{
			if (__result == null || __result.type != ControllerType.Joystick)
			{
				Joystick joystick = Pad();
				if (joystick != null)
				{
					__result = joystick;
				}
			}
		}
		catch
		{
		}
	}

	private static void LastTypePost(ref ControllerType __result)
	{
		if (PadMode())
		{
			__result = ControllerType.Joystick;
		}
	}

	private static int Id(string n)
	{
		return RewiredBridge.Id(n);
	}

	private static void BtnS(Player __instance, string __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.Button(__instance, Id(__0));
		}
	}

	private static void BtnI(Player __instance, int __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.Button(__instance, __0);
		}
	}

	private static void DownS(Player __instance, string __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.Down(__instance, Id(__0));
		}
	}

	private static void DownI(Player __instance, int __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.Down(__instance, __0);
		}
	}

	private static void UpS(Player __instance, string __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.Up(__instance, Id(__0));
		}
	}

	private static void UpI(Player __instance, int __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.Up(__instance, __0);
		}
	}

	private static void PrevS(Player __instance, string __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.ButtonPrev(__instance, Id(__0));
		}
	}

	private static void PrevI(Player __instance, int __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.ButtonPrev(__instance, __0);
		}
	}

	private static void NBtnS(Player __instance, string __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.NegButton(__instance, Id(__0));
		}
	}

	private static void NBtnI(Player __instance, int __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.NegButton(__instance, __0);
		}
	}

	private static void NDownS(Player __instance, string __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.NegDown(__instance, Id(__0));
		}
	}

	private static void NDownI(Player __instance, int __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.NegDown(__instance, __0);
		}
	}

	private static void NUpS(Player __instance, string __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.NegUp(__instance, Id(__0));
		}
	}

	private static void NUpI(Player __instance, int __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.NegUp(__instance, __0);
		}
	}

	private static void NPrevS(Player __instance, string __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.NegButtonPrev(__instance, Id(__0));
		}
	}

	private static void NPrevI(Player __instance, int __0, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.NegButtonPrev(__instance, __0);
		}
	}

	private static void TimeDS(Player __instance, string __0, ref double __result)
	{
		if (__result <= 0.0 && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.TimePressed(__instance, Id(__0));
		}
	}

	private static void TimeDI(Player __instance, int __0, ref double __result)
	{
		if (__result <= 0.0 && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.TimePressed(__instance, __0);
		}
	}

	private static void TimeFS(Player __instance, string __0, ref float __result)
	{
		if (__result <= 0f && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.TimePressed(__instance, Id(__0));
		}
	}

	private static void TimeFI(Player __instance, int __0, ref float __result)
	{
		if (__result <= 0f && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.TimePressed(__instance, __0);
		}
	}

	private static void AxS(Player __instance, string __0, ref float __result)
	{
		if (RewiredBridge.Live(__instance))
		{
			float num = RewiredBridge.Axis(__instance, Id(__0));
			if (Math.Abs(num) > Math.Abs(__result))
			{
				__result = num;
			}
		}
	}

	private static void AxI(Player __instance, int __0, ref float __result)
	{
		if (RewiredBridge.Live(__instance))
		{
			float num = RewiredBridge.Axis(__instance, __0);
			if (Math.Abs(num) > Math.Abs(__result))
			{
				__result = num;
			}
		}
	}

	private static void AxPrevS(Player __instance, string __0, ref float __result)
	{
		if (RewiredBridge.Live(__instance))
		{
			float num = RewiredBridge.AxisPrev(__instance, Id(__0));
			if (Math.Abs(num) > Math.Abs(__result))
			{
				__result = num;
			}
		}
	}

	private static void AxPrevI(Player __instance, int __0, ref float __result)
	{
		if (RewiredBridge.Live(__instance))
		{
			float num = RewiredBridge.AxisPrev(__instance, __0);
			if (Math.Abs(num) > Math.Abs(__result))
			{
				__result = num;
			}
		}
	}

	private static void Ax2I(Player __instance, int __0, int __1, ref Vector2 __result)
	{
		if (RewiredBridge.Live(__instance))
		{
			Vector2 vector = new Vector2(RewiredBridge.Axis(__instance, __0), RewiredBridge.Axis(__instance, __1));
			if (vector.sqrMagnitude > __result.sqrMagnitude)
			{
				__result = vector;
			}
		}
	}

	private static void Ax2S(Player __instance, string __0, string __1, ref Vector2 __result)
	{
		if (RewiredBridge.Live(__instance))
		{
			Vector2 vector = new Vector2(RewiredBridge.Axis(__instance, Id(__0)), RewiredBridge.Axis(__instance, Id(__1)));
			if (vector.sqrMagnitude > __result.sqrMagnitude)
			{
				__result = vector;
			}
		}
	}

	private static Player ProvPlayer(RewiredInputProvider.RewiredPlayerInputProvider p)
	{
		Player player = null;
		try
		{
			player = p.rewiredPlayer;
		}
		catch
		{
		}
		bool flag = RewiredBridge.Live(player);
		if (!provLogged && VRRig.Ready && RewiredBridge.Ready)
		{
			provLogged = true;
			string text = "?";
			try
			{
				text = ((player != null) ? (player.id + " " + player.name) : "none");
			}
			catch
			{
			}
			Plugin.L.LogInfo("Game input provider reads Rewired player " + text + (flag ? " - VR controllers feed it" : " - not the VR player"));
		}
		if (!flag)
		{
			return null;
		}
		return player;
	}

	private static void Hit(string n)
	{
		if (!provHit)
		{
			provHit = true;
			Plugin.L.LogInfo("VR controllers reach the game (first action: " + n + ")");
		}
	}

	private static void PBool(RewiredInputProvider.RewiredPlayerInputProvider __instance, string __0, ref bool __result)
	{
		if (__result)
		{
			return;
		}
		try
		{
			Player player = ProvPlayer(__instance);
			if (player != null && RewiredBridge.Button(player, Id(__0)))
			{
				__result = true;
				Hit(__0);
			}
		}
		catch
		{
		}
	}

	private static void PFloat(RewiredInputProvider.RewiredPlayerInputProvider __instance, string __0, ref float __result)
	{
		try
		{
			Player player = ProvPlayer(__instance);
			if (player == null)
			{
				return;
			}
			float num = RewiredBridge.Axis(player, Id(__0));
			if (Math.Abs(num) > Math.Abs(__result))
			{
				__result = num;
				if (Math.Abs(num) > 0.3f)
				{
					Hit(__0);
				}
			}
		}
		catch
		{
		}
	}

	private static void PAxis2(RewiredInputProvider.RewiredPlayerInputProvider __instance, string __0, string __1, ref Vector2 __result)
	{
		try
		{
			Player player = ProvPlayer(__instance);
			if (player == null)
			{
				return;
			}
			Vector2 vector = new Vector2(RewiredBridge.Axis(player, Id(__0)), RewiredBridge.Axis(player, Id(__1)));
			if (vector.sqrMagnitude > __result.sqrMagnitude)
			{
				__result = vector;
				if (vector.sqrMagnitude > 0.1f)
				{
					Hit(__0 + "/" + __1);
				}
			}
		}
		catch
		{
		}
	}

	private static void AnyPost(Player __instance, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.AnyButton(__instance);
		}
	}

	private static void AnyDownPost(Player __instance, ref bool __result)
	{
		if (!__result && RewiredBridge.Live(__instance))
		{
			__result = RewiredBridge.AnyButtonDown(__instance);
		}
	}
}
