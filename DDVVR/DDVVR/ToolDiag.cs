using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Mdl.Activities;
using Mdl.Avatar;
using UnityEngine;

namespace DDVVR;

// Diagnostic for physical tool use (pickaxe swing, shovel, watering-can tilt, fishing cast / yank) and for the
// fishing rod that doesn't follow the hand. Off unless [Diagnostics] ToolDiag = true.
//  - LogOutput.log: "ToolDiag:" lines - tool use calls, animation events (the game's hit moments), fishing rod
//    and minigame state changes, and where the rod's objects and renderers are compared with the hand.
//  - BepInEx\ddvvr_tooldiag.csv: controller / head motion at frame rate around every tool use and fishing step,
//    with the events above in the same rows, so swing speed and tilt can be matched to the game's actions.
internal static class ToolDiag
{
	private static bool on;
	private static bool hooked;
	private static StreamWriter csv;
	private static readonly StringBuilder sb = new StringBuilder();
	private static readonly Queue<string> preRoll = new Queue<string>();
	private static readonly List<string> pendingEvents = new List<string>();
	private static float recordUntil = -1f;
	private static Vector3 lastMain, lastOff;
	private static float lastT;
	private static int logs;

	private static Tool[] tools;
	private static float nextFind;
	private static FishingMiniGame minigame;
	private static readonly Dictionary<IntPtr, bool> usingState = new Dictionary<IntPtr, bool>();
	private static string lastBobber = "", lastFishing = "", lastGameplay = "";
	private static float nextRodDump, nextTarget;
	private static int rodDumps;

	public static void Install(Harmony h)
	{
		on = Plugin.ToolDiag.Value;
		if (!on)
		{
			return;
		}
		int ok = 0, failed = 0;
		void P(Type t, string name, string pre)
		{
			try
			{
				MethodInfo m = AccessTools.Method(t, name);
				if (m == null)
				{
					failed++;
					Plugin.L.LogWarning("ToolDiag: " + t.Name + "." + name + " not found");
					return;
				}
				h.Patch(m, new HarmonyMethod(typeof(ToolDiag), pre));
				ok++;
			}
			catch (Exception ex)
			{
				failed++;
				Plugin.L.LogWarning("ToolDiag: patch " + t.Name + "." + name + " failed: " + ex.Message);
			}
		}
		P(typeof(Tool), "Use", nameof(UsePre));
		P(typeof(Tool), "OnToolInteractedWithObject", nameof(InteractedPre));
		P(typeof(Pickaxe), "OnAvatarAnimationEvent", nameof(AnimPre));
		P(typeof(GardeningShovel), "OnAvatarAnimationEvent", nameof(AnimPre));
		P(typeof(FishingRod), "OnAvatarAnimationEvent", nameof(AnimPre));
		P(typeof(FishingRod), "SpawnFishingLine", nameof(CallPre));
		P(typeof(FishingRod), "HideBobber", nameof(CallPre));
		P(typeof(FishingMiniGame), "OnMinigameBeginRound", nameof(CallPre));
		P(typeof(FishingMiniGame), "OnMinigameEnterTriggerZone", nameof(CallPre));
		P(typeof(FishingMiniGame), "OnMinigameExitTriggerZone", nameof(CallPre));
		P(typeof(FishingMiniGame), "OnMinigameInputSuccess", nameof(CallPre));
		P(typeof(FishingMiniGame), "OnMinigameInputFail", nameof(CallPre));
		P(typeof(FishingMiniGame), "OnMinigameEndRound", nameof(CallPre));
		P(typeof(FishingMiniGame), "OnMinigameCompleted", nameof(CallPre));
		Plugin.L.LogInfo("ToolDiag: on - " + ok + " patches ok, " + failed + " failed. Motion: " + CsvPath());
	}

	private static string CsvPath() => Path.Combine(BepInEx.Paths.BepInExRootPath, "ddvvr_tooldiag.csv");

	// ---------- Harmony prefixes (log only, never change anything) ----------

	private static void UsePre(Tool __instance, object[] __args)
	{
		string target = "";
		try
		{
			if (__args != null && __args.Length > 1 && __args[1] is Il2CppSystem.Object o)
			{
				Component c = o.TryCast<Component>();
				GameObject g = (c != null) ? c.gameObject : o.TryCast<GameObject>();
				target = (g != null) ? Util.Path(g.transform) : o.GetIl2CppType().Name;
			}
		}
		catch
		{
		}
		Event("use " + Name(__instance) + (target.Length > 0 ? " -> " + target : ""));
	}

	private static void InteractedPre(Tool __instance, GameObject gameObject)
	{
		Event("interacted " + Name(__instance) + " -> " + (gameObject != null ? Util.Path(gameObject.transform) : "null"));
	}

	private static void AnimPre(Tool __instance, string eventName)
	{
		Event("anim " + Name(__instance) + " '" + eventName + "'");
	}

	private static void CallPre(object __instance, MethodBase __originalMethod)
	{
		Event(__originalMethod.DeclaringType.Name + "." + __originalMethod.Name);
	}

	private static string Name(Tool t)
	{
		try
		{
			return t.GetIl2CppType().Name;
		}
		catch
		{
			return "?";
		}
	}

	private static void Event(string what)
	{
		if (!on)
		{
			return;
		}
		Log(what);
		pendingEvents.Add(what.Replace(',', ';'));
		Record(2f);
	}

	private static void Log(string what)
	{
		if (logs++ < 3000)
		{
			Plugin.L.LogInfo("ToolDiag: [" + Time.unscaledTime.ToString("F2") + "] " + what);
		}
	}

	private static void Record(float seconds)
	{
		recordUntil = Mathf.Max(recordUntil, Time.unscaledTime + seconds);
	}

	// ---------- per frame, after the VR poses and the held item are placed ----------

	public static void Tick()
	{
		if (!on || hooked || VRRig.I == null)
		{
			return;
		}
		hooked = true;
		VRRig.OnPoseUpdated += Sample;
	}

	private static void Sample()
	{
		try
		{
			VRRig rig = VRRig.I;
			if (rig == null || !rig.TrackingValid || !Game.Driving)
			{
				return;
			}
			float now = Time.unscaledTime;
			if (tools == null || now > nextFind)
			{
				nextFind = now + 1f;
				tools = UnityEngine.Object.FindObjectsByType<Tool>(FindObjectsSortMode.None);
				minigame = UnityEngine.Object.FindObjectOfType<FishingMiniGame>();
			}
			string active = WatchTools(now);
			WatchFishing(now);

			// motion row
			Transform main = rig.MainHand, off = rig.OffHand, head = rig.Head;
			float dt = Mathf.Max(now - lastT, 1e-4f);
			Vector3 vMain = (main.position - lastMain) / dt, vOff = (off.position - lastOff) / dt;
			lastMain = main.position;
			lastOff = off.position;
			lastT = now;
			sb.Clear();
			sb.Append(now.ToString("F3")).Append(',').Append(active).Append(',').Append(lastBobber).Append(',').Append(lastFishing)
				.Append(',').Append(VRInput.PadButtons.ToString("X4"));
			V(main.position); Q(main.rotation); V(vMain); sb.Append(',').Append(vMain.magnitude.ToString("F2"));
			V(off.position); Q(off.rotation); V(vOff); sb.Append(',').Append(vOff.magnitude.ToString("F2"));
			V(head.position); Q(head.rotation);
			// tilt of the main controller: angle of its forward axis below the horizon (watering can pour)
			sb.Append(',').Append((-Mathf.Asin(Mathf.Clamp(main.forward.y, -1f, 1f)) * Mathf.Rad2Deg).ToString("F0"));
			sb.Append(',').Append(string.Join(" | ", pendingEvents));
			pendingEvents.Clear();
			string row = sb.ToString();

			if (active.Length > 0 || lastBobber.Length > 0 && lastBobber != "None" || lastFishing.Length > 0 && lastFishing != "Hidden")
			{
				Record(1.5f);
			}
			if (now <= recordUntil)
			{
				EnsureCsv();
				while (preRoll.Count > 0)
				{
					csv.WriteLine(preRoll.Dequeue());
				}
				csv.WriteLine(row);
			}
			else
			{
				preRoll.Enqueue(row);
				while (preRoll.Count > 120)
				{
					preRoll.Dequeue();
				}
				csv?.Flush();
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 3000)
			{
				Plugin.L.LogWarning("ToolDiag sample: " + ex.Message);
			}
		}
	}

	private static void V(Vector3 v) => sb.Append(',').Append(v.x.ToString("F3")).Append(',').Append(v.y.ToString("F3")).Append(',').Append(v.z.ToString("F3"));

	private static void Q(Quaternion q) => sb.Append(',').Append(q.x.ToString("F3")).Append(',').Append(q.y.ToString("F3")).Append(',').Append(q.z.ToString("F3")).Append(',').Append(q.w.ToString("F3"));

	private static void EnsureCsv()
	{
		if (csv != null)
		{
			return;
		}
		csv = new StreamWriter(CsvPath(), append: false) { AutoFlush = true };
		csv.WriteLine("# DDVVR tool diagnostic, " + DateTime.Now.ToString("s") + ", mod " + Plugin.Version + ", left-handed " + Plugin.LeftHanded.Value);
		csv.WriteLine("t,toolInUse,bobber,fishing,pad,mainX,mainY,mainZ,mainQx,mainQy,mainQz,mainQw,mainVx,mainVy,mainVz,mainSpeed,offX,offY,offZ,offQx,offQy,offQz,offQw,offVx,offVy,offVz,offSpeed,headX,headY,headZ,headQx,headQy,headQz,headQw,mainPitchDown,events");
	}

	private static string WatchTools(float now)
	{
		string active = "";
		if (tools == null)
		{
			return active;
		}
		foreach (Tool t in tools)
		{
			try
			{
				if (t == null || t.WasCollected)
				{
					continue;
				}
				bool use = t.IsUsingTool;
				usingState.TryGetValue(t.Pointer, out bool was);
				if (use != was)
				{
					usingState[t.Pointer] = use;
					Event((use ? "START " : "END ") + Name(t));
				}
				if (use)
				{
					active = Name(t);
				}
				if (t.TryCast<FishingRod>() is FishingRod rod && Shown(t.gameObject) && now > nextRodDump && rodDumps < 40)
				{
					nextRodDump = now + 2f;
					rodDumps++;
					DumpRod(rod);
				}
			}
			catch
			{
			}
		}
		return active;
	}

	private static void WatchFishing(float now)
	{
		FishingRod rod = null;
		if (tools != null)
		{
			foreach (Tool t in tools)
			{
				try
				{
					if (t != null && !t.WasCollected && t.gameObject.activeInHierarchy)
					{
						rod = t.TryCast<FishingRod>();
						if (rod != null)
						{
							break;
						}
					}
				}
				catch
				{
				}
			}
		}
		try
		{
			string b = rod != null ? rod.bobberState.ToString() : "";
			if (b != lastBobber)
			{
				lastBobber = b;
				if (b.Length > 0)
				{
					Event("bobber " + b + " (timer " + rod.timer.ToString("F2") + ", water " + Safe(() => rod.ClosestBodyOfWater?.ToString()) + ")");
				}
			}
			// the white circle that moves out while the cast button is held
			if (rod != null && b == "WaitingForThrow" && now > nextTarget)
			{
				nextTarget = now + 0.25f;
				Log("cast target " + Safe(() => Where(rod._target)) + ", timer " + rod.timer.ToString("F2"));
			}
		}
		catch (Exception ex)
		{
			Log("rod state: " + ex.Message);
		}
		try
		{
			if (minigame != null && minigame.WasCollected)
			{
				minigame = null;
			}
			string f = minigame != null ? minigame.CurrentFishingState.ToString() : "";
			if (f != lastFishing)
			{
				lastFishing = f;
				if (f.Length > 0)
				{
					Event("fishing " + f);
				}
			}
			string g = (minigame != null && minigame.Gameplay != null) ? minigame.Gameplay.State.ToString() : "";
			if (g != lastGameplay)
			{
				lastGameplay = g;
				if (g.Length > 0)
				{
					Event("minigame " + g + Safe(() => ", progress " + minigame.Gameplay.GetNormalizedProgress().ToString("F2")));
				}
			}
		}
		catch (Exception ex)
		{
			Log("minigame state: " + ex.Message);
		}
	}

	// Where are the rod's pieces compared with the hand bone the mod moves, and with the VR controller?
	private static void DumpRod(FishingRod rod)
	{
		Transform hand = HeldItem.HandBone;
		Transform ctrl = VRRig.I.MainHand;
		StringBuilder s = new StringBuilder("rod placement #" + rodDumps + ": hand bone " + (hand != null ? Util.Path(hand) : "none"));
		void Line(string label, Transform t)
		{
			if (t == null)
			{
				s.Append("\n    ").Append(label).Append(": none");
				return;
			}
			s.Append("\n    ").Append(label).Append(": ").Append(Util.Path(t))
				.Append(t.gameObject.activeInHierarchy ? "" : " (off)")
				.Append(", to hand ").Append(hand != null ? Vector3.Distance(t.position, hand.position).ToString("F2") + " m" : "-")
				.Append(", to controller ").Append(Vector3.Distance(t.position, ctrl.position).ToString("F2")).Append(" m")
				.Append(hand != null && (t.IsChildOf(hand) || hand.IsChildOf(t)) ? ", UNDER HAND" : "");
		}
		Line("tool object", rod.transform);
		Line("visual", Safe(() => rod._visualGameObject != null ? rod._visualGameObject.transform : null));
		Line("grid visual", Safe(() => rod._gridObjectVisualTransform));
		s.Append("\n    attachment point: ").Append(Safe(() => rod._attachmentPointType.ToString()));
		Line("hook root", Safe(() => rod.HookRoot));
		Line("line start", Safe(() => rod.fishingLineAttachStart));
		Line("line end", Safe(() => rod.fishingLineAttachEnd));
		Line("cast target", Safe(() => Tr(rod._target)));
		// every visible renderer of the rod, wherever it lives
		foreach (GameObject root in new[] { rod.gameObject, Safe(() => rod._visualGameObject) })
		{
			if (root == null)
			{
				continue;
			}
			foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
			{
				if (r == null)
				{
					continue;
				}
				s.Append("\n    renderer ").Append(r.GetIl2CppType().Name).Append(' ').Append(Util.Path(r.transform))
					.Append(r.enabled && r.gameObject.activeInHierarchy ? "" : " (hidden)")
					.Append(", bounds centre to hand ").Append(hand != null ? Vector3.Distance(r.bounds.center, hand.position).ToString("F2") : "-")
					.Append(", to controller ").Append(Vector3.Distance(r.bounds.center, ctrl.position).ToString("F2"));
				SkinnedMeshRenderer sk = r.TryCast<SkinnedMeshRenderer>();
				if (sk != null)
				{
					s.Append(", SKINNED root bone ").Append(sk.rootBone != null ? Util.Path(sk.rootBone) : "none")
						.Append(", ").Append(sk.bones != null ? sk.bones.Length : 0).Append(" bones");
				}
			}
		}
		Log(s.ToString());
	}

	private static bool Shown(GameObject g)
	{
		if (!g.activeInHierarchy)
		{
			return false;
		}
		foreach (Renderer r in g.GetComponentsInChildren<Renderer>(false))
		{
			if (r != null && r.enabled)
			{
				return true;
			}
		}
		return false;
	}

	private static Transform Tr(object o)
	{
		if (o is Component c)
		{
			return c.transform;
		}
		if (o is GameObject g)
		{
			return g.transform;
		}
		return null;
	}

	private static string Where(object o)
	{
		Transform t = Tr(o);
		if (t == null)
		{
			return "none";
		}
		Transform player = VRRig.I.Head;
		Vector3 d = t.position - player.position;
		d.y = 0f;
		return t.position.ToString("F2") + " (" + d.magnitude.ToString("F2") + " m from the head, " + (t.gameObject.activeInHierarchy ? "shown" : "hidden") + ")";
	}

	private static T Safe<T>(Func<T> f)
	{
		try
		{
			return f();
		}
		catch
		{
			return default(T);
		}
	}

	public static void Stop()
	{
		try
		{
			csv?.Flush();
			csv?.Dispose();
		}
		catch
		{
		}
		csv = null;
	}
}
