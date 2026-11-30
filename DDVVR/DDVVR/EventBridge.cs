using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppSystem;
using Rewired;
using UnityEngine;

namespace DDVVR;

internal static class EventBridge
{
	private class Reg
	{
		public Il2CppSystem.Action<InputActionEventData> Cb;

		public int Loop;

		public int Type;

		public int Action;

		public int Player;
	}

	private static readonly List<Reg> regs = new List<Reg>();

	private static readonly Dictionary<int, float> prevVal = new Dictionary<int, float>();

	private static readonly Dictionary<int, float> heldSince = new Dictionary<int, float>();

	private static bool adding;

	private static int logs;

	private static int fired;

	private static System.IntPtr template = System.IntPtr.Zero;

	private static Il2CppSystem.Action<InputActionEventData> templateCb;

	private static bool templateAsked;

	public static void Install(Harmony h)
	{
		System.Type typeFromHandle = typeof(Player);
		int num = 0;
		MethodInfo[] methods = typeFromHandle.GetMethods();
		foreach (MethodInfo methodInfo in methods)
		{
			try
			{
				if (methodInfo.Name == "AddInputEventDelegate")
				{
					h.Patch(methodInfo, null, new HarmonyMethod(typeof(EventBridge), "AddPost"));
					num++;
				}
				else if (methodInfo.Name == "RemoveInputEventDelegate")
				{
					h.Patch(methodInfo, null, new HarmonyMethod(typeof(EventBridge), "RemovePost"));
					num++;
				}
				else if (methodInfo.Name == "ClearInputEventDelegates" && methodInfo.GetParameters().Length == 0)
				{
					h.Patch(methodInfo, null, new HarmonyMethod(typeof(EventBridge), "ClearPost"));
					num++;
				}
			}
			catch (System.Exception ex)
			{
				Plugin.L.LogWarning("Input events patch " + methodInfo.Name + ": " + ex.Message);
			}
		}
		foreach (MethodInfo m in typeof(InputActionEventData).GetMethods())
		{
			try
			{
				if (m.GetParameters().Length != 0)
				{
					continue;
				}
				if (m.Name == "GetAxis")
				{
					h.Patch(m, new HarmonyMethod(typeof(EventBridge), "DataAxisPre"));
					num++;
				}
				else if (m.Name == "GetButton" || m.Name == "GetButtonUp")
				{
					h.Patch(m, new HarmonyMethod(typeof(EventBridge), "DataButtonPre"));
					num++;
				}
			}
			catch (System.Exception ex2)
			{
				Plugin.L.LogWarning("Input event data patch " + m.Name + ": " + ex2.Message);
			}
		}
		try
		{
			MethodInfo any = typeof(ReInput.ControllerHelper).GetMethod("GetAnyButtonDown", System.Type.EmptyTypes);
			if (any != null)
			{
				h.Patch(any, null, new HarmonyMethod(typeof(EventBridge), "AnyDownPost"));
				num++;
			}
		}
		catch (System.Exception ex3)
		{
			Plugin.L.LogWarning("Input event bridge: GetAnyButtonDown patch: " + ex3.Message);
		}
		try
		{
			// The game's own Input wrapper (Imported.dll, global::Input) - the start menu's "press any button" uses it
			PropertyInfo pk = typeof(global::Input).GetProperty("anyKeyDown");
			if (pk != null)
			{
				h.Patch(pk.GetGetMethod(), new HarmonyMethod(typeof(EventBridge), "GameAnyKeyDownPre"));
				num++;
			}
			PropertyInfo pk2 = typeof(global::Input).GetProperty("anyKey");
			if (pk2 != null)
			{
				h.Patch(pk2.GetGetMethod(), null, new HarmonyMethod(typeof(EventBridge), "GameAnyKeyPost"));
				num++;
			}
		}
		catch (System.Exception ex4)
		{
			Plugin.L.LogWarning("Input event bridge: game Input patch: " + ex4.Message);
		}
		Plugin.L.LogInfo("Input event bridge: " + num + " patches");
	}

	private static void AddPost(Player __instance, object[] __args)
	{
		if (adding || __args == null || __args.Length < 3)
		{
			return;
		}
		try
		{
			Il2CppSystem.Action<InputActionEventData> action = __args[0] as Il2CppSystem.Action<InputActionEventData>;
			if (!(action == null))
			{
				Reg reg = new Reg
				{
					Cb = action,
					Loop = System.Convert.ToInt32(__args[1]),
					Type = System.Convert.ToInt32(__args[2]),
					Action = -1,
					Player = __instance.id
				};
				if (__args.Length >= 4 && __args[3] is int action2)
				{
					reg.Action = action2;
				}
				regs.Add(reg);
				if (logs++ < 30)
				{
					string[] array = new string[7]
					{
						"Input event registered: ",
						RewiredBridge.Name(reg.Action),
						" ",
						null,
						null,
						null,
						null
					};
					InputActionEventType type = (InputActionEventType)reg.Type;
					array[3] = type.ToString();
					array[4] = " (player ";
					array[5] = reg.Player.ToString();
					array[6] = ")";
					Plugin.Verbose(string.Concat(array));
				}
			}
		}
		catch (System.Exception ex)
		{
			if (logs++ < 30)
			{
				Plugin.L.LogWarning("Input event record: " + ex.Message);
			}
		}
	}

	private static void RemovePost(Player __instance, object[] __args)
	{
		try
		{
			Il2CppSystem.Action<InputActionEventData> cb = __args[0] as Il2CppSystem.Action<InputActionEventData>;
			if (!(cb == null))
			{
				int pid = __instance.id;
				bool all = __args.Length < 4;
				int type = ((!all) ? System.Convert.ToInt32(__args[2]) : 0);
				int act = ((!all) ? System.Convert.ToInt32(__args[3]) : 0);
				regs.RemoveAll((Reg r) => r.Player == pid && (r.Cb.Pointer == cb.Pointer || SafeEq(r.Cb, cb)) && (all || (r.Type == type && r.Action == act)));
			}
		}
		catch
		{
		}
	}

	private static void ClearPost(Player __instance)
	{
		try
		{
			int pid = __instance.id;
			regs.RemoveAll((Reg r) => r.Player == pid);
		}
		catch
		{
		}
	}

	private static bool SafeEq(Il2CppSystem.Action<InputActionEventData> a, Il2CppSystem.Action<InputActionEventData> b)
	{
		try
		{
			return a.Equals(b);
		}
		catch
		{
			return false;
		}
	}

	private static void OnTemplate(InputActionEventData d)
	{
		try
		{
			if (!(template != System.IntPtr.Zero) && d != null)
			{
				System.IntPtr data = IL2CPP.il2cpp_object_unbox(d.Pointer);
				System.IntPtr obj = IL2CPP.il2cpp_value_box(Il2CppClassPointerStore<InputActionEventData>.NativeClassPtr, data);
				IL2CPP.il2cpp_gchandle_new(obj, pinned: true);
				template = obj;
				Plugin.L.LogInfo("Input event bridge ready");
			}
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Input event template: " + ex.Message);
		}
	}

	private static void AskTemplate(Player p)
	{
		if (templateAsked)
		{
			return;
		}
		templateAsked = true;
		try
		{
			// Local fix: Il2CppInterop cannot turn a managed callback into Action<InputActionEventData>
			// (non-blittable struct), so create a blank boxed InputActionEventData ourselves.
			System.IntPtr obj = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<InputActionEventData>.NativeClassPtr);
			if (obj != System.IntPtr.Zero)
			{
				IL2CPP.il2cpp_gchandle_new(obj, pinned: true);
				template = obj;
				Plugin.L.LogInfo("Input event bridge ready (own event data - VR presses go straight to the game's input events)");
				return;
			}
		}
		catch (System.Exception ex0)
		{
			Plugin.L.LogWarning("Input event bridge: could not make event data: " + ex0.Message);
		}
		try
		{
			int num = RewiredBridge.Id("[ A ]");
			if (num < 0)
			{
				foreach (Reg reg in regs)
				{
					if (reg.Action >= 0)
					{
						num = reg.Action;
						break;
					}
				}
			}
			if (num < 0)
			{
				templateAsked = false;
				return;
			}
			templateCb = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<InputActionEventData>>(new System.Action<InputActionEventData>(OnTemplate));
			adding = true;
			p.AddInputEventDelegate(templateCb, UpdateLoopType.Update, InputActionEventType.Update, num);
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Input event bridge: " + ex.Message);
		}
		finally
		{
			adding = false;
		}
	}

	private static int dataLogs;

	private static int anyFrame = -1;

	private static uint anyPrev;

	private static bool anyNow;

	private static int anyLogs;

	public static bool VRAnyButtonDown()
	{
		int f = Time.frameCount;
		if (f != anyFrame)
		{
			anyFrame = f;
			VRInput.EnsureFrame();
			uint b = VRInput.PadButtons;
			if (VRInput.PadLeftTrigger > 0.5f)
			{
				b |= 1u << 14;
			}
			if (VRInput.PadRightTrigger > 0.5f)
			{
				b |= 1u << 15;
			}
			anyNow = (b & ~anyPrev) != 0;
			anyPrev = b;
		}
		return anyNow;
	}

	public static int GameAnyKeyDownCalls;

	// Replaces the game's Input.anyKeyDown while VR runs: the original throws a NullReferenceException in
	// some states (logged every frame through the patch), so answer from the VR buttons + Rewired directly.
	private static bool GameAnyKeyDownPre(ref bool __result)
	{
		GameAnyKeyDownCalls++;
		if (!VRRig.Ready || VirtualGamepad.Active)
		{
			return true;
		}
		bool vr = false;
		try
		{
			vr = VRAnyButtonDown();
		}
		catch
		{
		}
		bool other = false;
		try
		{
			other = ReInput.isReady && ReInput.controllers.GetAnyButtonDown();
		}
		catch
		{
		}
		__result = vr || other;
		if (vr && anyLogs++ < 10)
		{
			Plugin.L.LogInfo("VR -> game: 'any key pressed' (game Input.anyKeyDown)");
		}
		return false;
	}

	private static void GameAnyKeyDownPost(ref bool __result)
	{
		GameAnyKeyDownCalls++;
		try
		{
			if (!__result && VRRig.Ready && !VirtualGamepad.Active && VRAnyButtonDown())
			{
				__result = true;
				if (anyLogs++ < 10)
				{
					Plugin.L.LogInfo("VR -> game: 'any key pressed' (game Input.anyKeyDown)");
				}
			}
		}
		catch
		{
		}
	}

	private static void GameAnyKeyPost(ref bool __result)
	{
		try
		{
			if (!__result && VRRig.Ready && !VirtualGamepad.Active && VRInput.PadButtons != 0)
			{
				__result = true;
			}
		}
		catch
		{
		}
	}

	private static void AnyDownPost(ref bool __result)
	{
		try
		{
			if (!__result && VRRig.Ready && !VirtualGamepad.Active && VRAnyButtonDown())
			{
				__result = true;
				if (anyLogs++ < 10)
				{
					Plugin.L.LogInfo("VR -> game: 'any button pressed' (ReInput.controllers.GetAnyButtonDown)");
				}
			}
		}
		catch
		{
		}
	}

	private static bool IsOurs(InputActionEventData d)
	{
		try
		{
			return d != null && d.mVxhQdiGrJXjmqbgvgbNzyqABDgj == null;
		}
		catch
		{
			return false;
		}
	}

	private static bool DataAxisPre(InputActionEventData __instance, ref float __result)
	{
		if (!IsOurs(__instance))
		{
			return true;
		}
		try
		{
			Player p = ReInput.players.GetPlayer(__instance.playerId);
			__result = (p != null) ? RewiredBridge.Axis(p, __instance.actionId) : 0f;
			return false;
		}
		catch (System.Exception ex)
		{
			if (dataLogs++ < 10)
			{
				Plugin.L.LogWarning("Input event data GetAxis: " + ex.Message);
			}
			__result = 0f;
			return false;
		}
	}

	private static bool DataButtonPre(InputActionEventData __instance, MethodBase __originalMethod, ref bool __result)
	{
		if (!IsOurs(__instance))
		{
			return true;
		}
		try
		{
			Player p = ReInput.players.GetPlayer(__instance.playerId);
			int a = __instance.actionId;
			if (p == null)
			{
				__result = false;
			}
			else if (__originalMethod.Name == "GetButtonUp")
			{
				__result = !RewiredBridge.Button(p, a) && RewiredBridge.ButtonPrev(p, a);
			}
			else
			{
				__result = RewiredBridge.Button(p, a);
			}
			return false;
		}
		catch (System.Exception ex)
		{
			if (dataLogs++ < 10)
			{
				Plugin.L.LogWarning("Input event data " + __originalMethod.Name + ": " + ex.Message);
			}
			__result = false;
			return false;
		}
	}

	private static InputActionEventData Make(int player, int action, int type, int loop)
	{
		return new InputActionEventData(IL2CPP.il2cpp_value_box(Il2CppClassPointerStore<InputActionEventData>.NativeClassPtr, IL2CPP.il2cpp_object_unbox(template)))
		{
			playerId = player,
			actionId = action,
			updateLoop = (UpdateLoopType)loop,
			QNThhANejUMncygNnpspokwavnvk = (InputActionEventType)type
		};
	}

	private static bool KeyboardMode()
	{
		return !GlyphFix.VRInUse;
	}

	public static void Tick()
	{
		if (!VRRig.Ready || !RewiredBridge.Ready || regs.Count == 0)
		{
			return;
		}
		Player player;
		try
		{
			player = ReInput.players.GetPlayer(RewiredBridge.PlayerId);
		}
		catch
		{
			return;
		}
		if (player == null)
		{
			return;
		}
		if (template == System.IntPtr.Zero)
		{
			AskTemplate(player);
			return;
		}
		HashSet<int> hashSet = new HashSet<int>();
		bool flag = false;
		foreach (Reg reg2 in regs)
		{
			if (reg2.Player == player.id)
			{
				if (reg2.Action < 0)
				{
					flag = true;
				}
				else
				{
					hashSet.Add(reg2.Action);
				}
			}
		}
		if (flag)
		{
			foreach (int item in RewiredBridge.AllActionIds())
			{
				hashSet.Add(item);
			}
		}
		float unscaledTime = Time.unscaledTime;
		Dictionary<int, float> dictionary = new Dictionary<int, float>();
		foreach (int item2 in hashSet)
		{
			dictionary[item2] = RewiredBridge.Axis(player, item2);
		}
		if (KeyboardMode())
		{
			foreach (KeyValuePair<int, float> item3 in dictionary)
			{
				prevVal[item3.Key] = 0f;
			}
			return;
		}
		for (int num = regs.Count - 1; num >= 0; num--)
		{
			if (num < regs.Count)
			{
				Reg reg = regs[num];
				if (reg.Player == player.id)
				{
					if (reg.Action < 0)
					{
						foreach (int item4 in hashSet)
						{
							Fire(reg, item4, dictionary, unscaledTime);
						}
					}
					else
					{
						Fire(reg, reg.Action, dictionary, unscaledTime);
					}
				}
			}
		}
		foreach (KeyValuePair<int, float> item5 in dictionary)
		{
			prevVal.TryGetValue(item5.Key, out var value);
			bool flag2 = item5.Value > 0.5f;
			bool flag3 = value > 0.5f;
			if (flag2 && !flag3)
			{
				heldSince[item5.Key] = unscaledTime;
			}
			prevVal[item5.Key] = item5.Value;
		}
	}

	private static void Fire(Reg r, int a, Dictionary<int, float> cur, float now)
	{
		if (!cur.TryGetValue(a, out var value))
		{
			return;
		}
		prevVal.TryGetValue(a, out var value2);
		bool flag = value > 0.5f;
		bool flag2 = value2 > 0.5f;
		bool flag3 = value < -0.5f;
		bool flag4 = value2 < -0.5f;
		bool flag5;
		switch ((InputActionEventType)r.Type)
		{
		case InputActionEventType.ButtonJustPressed:
		case InputActionEventType.ButtonJustShortPressed:
		case InputActionEventType.ButtonJustSinglePressed:
			flag5 = flag && !flag2;
			break;
		case InputActionEventType.ButtonJustReleased:
		case InputActionEventType.ButtonPressedForTimeJustReleased:
		case InputActionEventType.ButtonShortPressJustReleased:
		case InputActionEventType.ButtonSinglePressJustReleased:
			flag5 = !flag & flag2;
			break;
		case InputActionEventType.ButtonPressed:
		case InputActionEventType.ButtonSinglePressed:
			flag5 = flag;
			break;
		case InputActionEventType.ButtonRepeating:
		{
			heldSince.TryGetValue(a, out var value3);
			flag5 = flag && (!flag2 || (now - value3 > 0.45f && Time.frameCount % 6 == 0));
			break;
		}
		case InputActionEventType.NegativeButtonJustPressed:
			flag5 = flag3 && !flag4;
			break;
		case InputActionEventType.NegativeButtonJustReleased:
			flag5 = !flag3 & flag4;
			break;
		case InputActionEventType.NegativeButtonPressed:
			flag5 = flag3;
			break;
		case InputActionEventType.Update:
			flag5 = r.Action >= 0 || Mathf.Abs(value) > 0.1f || Mathf.Abs(value2) > 0.1f;
			break;
		case InputActionEventType.AxisActive:
		case InputActionEventType.AxisRawActive:
			flag5 = Mathf.Abs(value) > 0.1f;
			break;
		case InputActionEventType.AxisActiveOrJustInactive:
		case InputActionEventType.AxisRawActiveOrJustInactive:
			flag5 = Mathf.Abs(value) > 0.1f || Mathf.Abs(value2) > 0.1f;
			break;
		default:
			flag5 = false;
			break;
		}
		if (!flag5)
		{
			return;
		}
		try
		{
			InputActionEventData obj = Make(r.Player, a, r.Type, r.Loop);
			r.Cb.Invoke(obj);
			if (r.Type != 0 && fired++ < 60)
			{
				ManualLogSource l = Plugin.L;
				string text = RewiredBridge.Name(a);
				InputActionEventType type = (InputActionEventType)r.Type;
				l.LogInfo("VR -> game event: " + text + " " + type);
			}
		}
		catch (System.Exception ex)
		{
			if (fired++ < 40)
			{
				Plugin.L.LogWarning("VR -> game event " + RewiredBridge.Name(a) + ": " + ex.Message);
			}
		}
	}
}
