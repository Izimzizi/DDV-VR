using System;
using System.Reflection;
using HarmonyLib;
using Mdl.Activities;
using Mdl.Avatar;
using Mdl.Utils;
using UnityEngine.AI;
using UnityEngine;

namespace DDVVR;

// Physical use of the pickaxe and shovel (first person, character hands or VR hands).
//  - Swing ([Hands] PhysicalSwing): a fast downward swing of the tool head in front of you (measured relative to
//    your head, so walking or turning doesn't count; behind your head = a back swing, ignored) presses the game's
//    "use tool" (pad X) once, at contact: the pickaxe when its head goes into a rock, the shovel when its blade
//    reaches the ground. A swing that hits nothing does nothing. The game's hit moment (normally ~0.9 s / 0.6 s
//    into its own swing / dig animation) is then given as soon as the game waits for it, so it happens at once.
//    The button keeps working as before.
//  - Aim ([Hands] AimWithTool): when the tool is used (swing or button) the character turns to face the spot and
//    the shovel digs there (stepping closer first for a far spot): the contact point of a swing; for the button,
//    the ground under the pickaxe head, or where the shovel points (along it to the ground). The game still checks
//    what can be hit there. Which end of the shovel is the blade is learned from the game's own dig animation.
internal static class ToolSwing
{
	private static float injectUntil;

	private static float cooldownUntil;

	private static bool armed = true;

	private static bool swinging;

	private static float swingStart;

	private static float peak;

	private static bool havePrev;

	private static Vector3 prevTip;

	private static Vector3 prevTipWorld;

	private static readonly Collider[] hits = new Collider[32];

	// rocks and blockers near you, found when a pickaxe swing starts
	private static readonly System.Collections.Generic.List<Transform> rocks = new System.Collections.Generic.List<Transform>();

	private static float nearestMiss;

	private static Transform lastController;

	private static int grabVersion = -1;

	// the tool's head: a point on one of the held objects, in that object's space
	private static Transform headObj;

	private static Vector3 headInTool;

	private static Vector3 tailInTool;

	private static string headLogged = "";

	private static bool headLearned;

	// the game's shovel hit happened: look at the shovel once the animation has posed the hand (an animation
	// event comes before the pose is written, while the hand is still on your controller from the last frame)
	private static bool learnPending;

	// the shovel blade's lowest height above the ground during the current swing
	private static float lowestAbove;

	private static string lowestInfo = "";

	private static float prevAbove = float.MaxValue;

	// After a physical hit the game's own hit moment is brought forward: the tool waiting for it, and until when
	// its later (animation) hit moment is skipped.
	private static Tool earlyTool;

	private static float earlyUntil;

	private static float skipHitUntil;

	private static bool injecting;

	// Tools without their own hit wait (watering can): the animation event the game waits for after a physical
	// use is given at once. Until when a wait counts, the wait seen, and the real event to skip later.
	private static float earlyWaitUntil;

	private static AnimationEventDispatcher waitDispatcher;

	private static string waitEvent;

	private static AnimationEventDispatcher skipDispatcher;

	private static string skipEvent;

	private static float skipEventUntil;

	private static int eventLogs;

	private static readonly RaycastHit[] groundHits = new RaycastHit[16];

	private static bool ready;

	private static bool readyPickaxe;

	private static Transform readyController;

	private static float nextHead;

	// where the tool is aimed now (world, on the ground), and the frozen aim of the last swing
	private static Vector3? aimNow;

	private static Vector3 swingAim;

	private static float swingAimUntil;

	private static int logs;

	// pad X (the game's "use tool") is held down for this frame
	public static bool InjectX => Time.unscaledTime < injectUntil;

	private static bool SwingTool(out bool pickaxe)
	{
		string n = HeldItem.CurrentItem.ToLowerInvariant();
		pickaxe = n.Contains("pickaxe");
		return pickaxe || n.Contains("shovel");
	}

	public static void Install(Harmony h)
	{
		void P(Type t, string name, string pre, string post)
		{
			try
			{
				MethodInfo m = AccessTools.Method(t, name);
				if (m == null)
				{
					Plugin.L.LogWarning("ToolSwing: " + t.Name + "." + name + " not found - tool aiming is off for it");
					return;
				}
				h.Patch(m, pre != null ? new HarmonyMethod(typeof(ToolSwing), pre) : null, post != null ? new HarmonyMethod(typeof(ToolSwing), post) : null);
			}
			catch (Exception ex)
			{
				Plugin.L.LogWarning("ToolSwing: patch " + t.Name + "." + name + " failed: " + ex.Message);
			}
		}
		P(typeof(Tool), "Use", nameof(UsePre), null);
		P(typeof(GardeningShovel), "GetToolUseWorldPosition", null, nameof(ShovelPosPost));
		P(typeof(Pickaxe), "MoveAvatarIntoPosition", nameof(PickaxeMovePre), null);
		P(typeof(Pickaxe), "OnAvatarAnimationEvent", nameof(AnimEventPre), null);
		P(typeof(GardeningShovel), "OnAvatarAnimationEvent", nameof(AnimEventPre), null);
		P(typeof(AnimationEventDispatcher), "WaitForEvent", nameof(WaitPre), null);
		try
		{
			foreach (MethodInfo m in typeof(AnimationEventDispatcher).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
			{
				if (m.Name == "DispatchAnimationEvent")
				{
					h.Patch(m, new HarmonyMethod(typeof(ToolSwing), nameof(DispatchPre)));
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("ToolSwing: patch DispatchAnimationEvent failed: " + ex.Message);
		}
	}

	// The aim for a use happening now: the swing's contact point right after a swing, else where the tool points.
	private static bool Aim(out Vector3 p)
	{
		p = default(Vector3);
		if (!Plugin.AimWithTool.Value || !HeldItem.Active || Game.PlayerT == null)
		{
			return false;
		}
		if (Time.unscaledTime < swingAimUntil)
		{
			p = swingAim;
			return true;
		}
		if (aimNow.HasValue)
		{
			p = aimNow.Value;
			return true;
		}
		return false;
	}

	// The character turns to face the aim before the tool looks for its target.
	private static void UsePre(Tool __instance)
	{
		try
		{
			if (__instance == null || (__instance.TryCast<Pickaxe>() == null && __instance.TryCast<GardeningShovel>() == null && __instance.TryCast<WateringCan>() == null))
			{
				return;
			}
			PlayerAvatar ply = Game.Ply;
			PlayerAvatar owner = __instance._avatarOwner;
			if (ply == null || (owner != null && owner.Pointer != ply.Pointer))
			{
				return;
			}
			// a physical hit has already happened: the game's hit comes as soon as the tool waits for it
			if (Time.unscaledTime < swingAimUntil)
			{
				if (__instance.TryCast<WateringCan>() != null)
				{
					earlyWaitUntil = Time.unscaledTime + 1.5f;
					waitDispatcher = null;
				}
				else
				{
					earlyTool = __instance;
					earlyUntil = Time.unscaledTime + 1.5f;
				}
			}
			if (!Aim(out Vector3 p))
			{
				return;
			}
			Vector3 d = p - ply.transform.position;
			d.y = 0f;
			if (d.sqrMagnitude < 0.09f)
			{
				// right at the feet: keep facing as you are
				return;
			}
			ply.ForceAvatarRotation(Quaternion.LookRotation(d.normalized, Vector3.up));
			if (__instance.TryCast<Pickaxe>() == null)
			{
				StepTowards(ply, p, d.magnitude);
			}
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Aim: " + __instance.GetIl2CppType().Name + " at " + d.magnitude.ToString("0.00") + " m, turned to face it");
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 40)
			{
				Plugin.L.LogWarning("Aim: " + ex.Message);
			}
		}
	}

	// First person: the pickaxe doesn't walk you to its own distance from the rock when you are already within
	// reach (it stepped you back, out of reach of your swing); further away it walks you there as in the game.
	private static bool PickaxeMovePre(PlayerAvatar avatar, Collider collider, ref Il2CppSystem.Threading.Tasks.Task __result)
	{
		try
		{
			PlayerAvatar ply = Game.Ply;
			if (!Game.FirstPerson || ply == null || avatar == null || avatar.Pointer != ply.Pointer || collider == null)
			{
				return true;
			}
			Vector3 me = avatar.transform.position;
			Vector3 d = collider.ClosestPoint(me) - me;
			d.y = 0f;
			if (d.magnitude > 1.6f)
			{
				return true;
			}
			__result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Aim: rock within reach (" + d.magnitude.ToString("0.00") + " m), mining from where you stand");
			}
			return false;
		}
		catch (Exception ex)
		{
			if (logs++ < 40)
			{
				Plugin.L.LogWarning("Aim: pickaxe move: " + ex.Message);
			}
			return true;
		}
	}

	// The shovel digs at the aimed spot instead of in front of the character.
	private static void ShovelPosPost(PlayerAvatar avatar, ref Vector3 __result)
	{
		try
		{
			PlayerAvatar ply = Game.Ply;
			if (ply != null && avatar != null && avatar.Pointer == ply.Pointer && Aim(out Vector3 p))
			{
				p.y = __result.y;
				__result = p;
			}
		}
		catch
		{
		}
	}

	// The game's animation moments: a hit already brought forward is skipped; the shovel's real hit (blade in the
	// ground) shows which end of the shovel is its blade.
	private static bool AnimEventPre(Tool __instance, string eventName)
	{
		try
		{
			if (injecting || __instance == null || (eventName != "miningHit" && eventName != "shovelHit"))
			{
				return true;
			}
			bool shovel = __instance.TryCast<GardeningShovel>() != null;
			if (shovel != (eventName == "shovelHit") || (!shovel && __instance.TryCast<Pickaxe>() == null))
			{
				// the event goes to every tool; only the one it is for matters
				return true;
			}
			PlayerAvatar owner = __instance._avatarOwner;
			if (Game.Ply == null || (owner != null && owner.Pointer != Game.Ply.Pointer))
			{
				return true;
			}
			if (shovel)
			{
				learnPending = true;
			}
			if (Time.unscaledTime < skipHitUntil)
			{
				skipHitUntil = 0f;
				return false;
			}
		}
		catch
		{
		}
		return true;
	}

	// The tool is waiting for its hit moment (after the game started its swing / dig): give it now.
	private static void EarlyHit()
	{
		if (earlyTool == null)
		{
			return;
		}
		float now = Time.unscaledTime;
		if (now > earlyUntil || earlyTool.WasCollected)
		{
			earlyTool = null;
			return;
		}
		Pickaxe pick = earlyTool.TryCast<Pickaxe>();
		GardeningShovel shovel = earlyTool.TryCast<GardeningShovel>();
		Il2CppSystem.Threading.Tasks.TaskCompletionSource<bool> tcs = (pick != null) ? pick.miningHitTCS : (shovel != null ? shovel.shovelHitTCS : null);
		if (tcs == null || tcs.Task.IsCompleted)
		{
			return;
		}
		earlyTool = null;
		injecting = true;
		try
		{
			if (pick != null)
			{
				pick.OnAvatarAnimationEvent("miningHit", null);
			}
			else
			{
				shovel.OnAvatarAnimationEvent("shovelHit", null);
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 40)
			{
				Plugin.L.LogWarning("Swing: early hit: " + ex.Message);
			}
		}
		finally
		{
			injecting = false;
		}
		if (!tcs.Task.IsCompleted)
		{
			tcs.TrySetResult(true);
		}
		skipHitUntil = now + 1.5f;
		if (logs++ < 40)
		{
			Plugin.L.LogInfo("Swing: " + (pick != null ? "pickaxe" : "shovel") + " hit given to the game now (" + (1.5f - (earlyUntil - now)).ToString("0.00") + " s after the use)");
		}
	}

	// Is this the local character's animation event dispatcher?
	private static bool Mine(AnimationEventDispatcher dispatcher)
	{
		Transform hand = HeldItem.HandBone;
		if (dispatcher == null || hand == null || hand.WasCollected)
		{
			return false;
		}
		if (hand.IsChildOf(dispatcher.transform))
		{
			return true;
		}
		// the character's own top object (just under the scene root, e.g. Avatar_prefab)
		Transform top = hand;
		while (top.parent != null && top.parent.parent != null)
		{
			top = top.parent;
		}
		return dispatcher.transform.IsChildOf(top);
	}

	// The game waits for an animation event (watering can): right after a physical use, remember it to give at once.
	private static void WaitPre(AnimationEventDispatcher __instance, string eventName)
	{
		try
		{
			if (Time.unscaledTime >= earlyWaitUntil || !Mine(__instance))
			{
				return;
			}
			waitDispatcher = __instance;
			waitEvent = eventName;
			if (eventLogs++ < 40)
			{
				Plugin.L.LogInfo("Pour: the game waits for animation event '" + eventName + "'");
			}
		}
		catch
		{
		}
	}

	// Animation events: the real one already given early is skipped; while a physical use waits, they are logged.
	private static bool DispatchPre(AnimationEventDispatcher __instance, MethodBase __originalMethod, object[] __args)
	{
		try
		{
			if (injecting || (Time.unscaledTime >= skipEventUntil && Time.unscaledTime >= earlyWaitUntil))
			{
				return true;
			}
			string name = null;
			ParameterInfo[] ps = __originalMethod.GetParameters();
			for (int i = 0; i < ps.Length && i < __args.Length; i++)
			{
				if (ps[i].Name == "eventName")
				{
					name = __args[i] as string;
				}
			}
			if (name == null || !Mine(__instance))
			{
				return true;
			}
			if (Time.unscaledTime < skipEventUntil && name == skipEvent && skipDispatcher != null && skipDispatcher.Pointer == __instance.Pointer)
			{
				skipEventUntil = 0f;
				return false;
			}
			if (eventLogs++ < 40)
			{
				Plugin.L.LogInfo("Pour: animation event '" + name + "'");
			}
		}
		catch
		{
		}
		return true;
	}

	// Give a waited-for animation event now (the frame after the wait started).
	private static void EarlyEvent()
	{
		if (waitDispatcher == null)
		{
			return;
		}
		AnimationEventDispatcher disp = waitDispatcher;
		string name = waitEvent;
		waitDispatcher = null;
		earlyWaitUntil = 0f;
		if (disp.WasCollected || string.IsNullOrEmpty(name))
		{
			return;
		}
		injecting = true;
		try
		{
			disp.DispatchAnimationEvent(name);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Pour: early event: " + ex.Message);
		}
		finally
		{
			injecting = false;
		}
		skipDispatcher = disp;
		skipEvent = name;
		skipEventUntil = Time.unscaledTime + 2f;
		if (eventLogs++ < 40)
		{
			Plugin.L.LogInfo("Pour: gave '" + name + "' to the game now");
		}
	}

	// A physical use by another tool (watering can): press use now, aimed at this spot.
	internal static void PhysicalUse(Vector3 at, Transform c)
	{
		float now = Time.unscaledTime;
		injectUntil = now + 0.12f;
		swingAim = Clamp(at);
		swingAimUntil = now + 0.6f;
		VRRig rig = VRRig.I;
		if (rig != null && c != null)
		{
			VRInput.Haptic(c == rig.MainHand, 0.5f, 0.15f);
		}
	}

	// The button's aim for another tool (watering can), set after it is placed each frame.
	internal static void SetAim(Vector3 at)
	{
		aimNow = Clamp(at);
	}

	// LateUpdate, after the animation and before the held tool is moved onto your controller.
	public static void BeforePlace()
	{
		if (!learnPending)
		{
			return;
		}
		learnPending = false;
		try
		{
			if (HeldItem.ToolEnds(out Transform obj, out Vector3 a, out Vector3 b))
			{
				float ya = obj.TransformPoint(a).y, yb = obj.TransformPoint(b).y;
				Plugin.L.LogInfo("Tool head: at the game's dig the ends are " + ya.ToString("0.00") + " / " + yb.ToString("0.00") + " m high");
				if (Mathf.Abs(ya - yb) > 0.1f)
				{
					HeldItem.LearnHead(yb < ya);
					nextHead = 0f;
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Tool head: " + ex.Message);
		}
	}

	// Update: is a pickaxe / shovel in hand, and where is its head on the tool (worked out while the tool still
	// sits where the game holds it; found again when you grab it differently).
	public static void Tick()
	{
		VRRig rig = VRRig.I;
		ready = false;
		try
		{
			EarlyHit();
			EarlyEvent();
		}
		catch
		{
			earlyTool = null;
			waitDispatcher = null;
		}
		if (rig == null || !rig.TrackingValid || !HeldItem.Active || !Game.Driving || SettingsMenu.Open || ItemCalibration.Active || !SwingTool(out bool pickaxe) || Game.PlayerT == null)
		{
			havePrev = false;
			swinging = false;
			return;
		}
		Transform c = HeldItem.ToolController;
		if (c == null)
		{
			havePrev = false;
			swinging = false;
			return;
		}
		float now = Time.unscaledTime;
		if (c != lastController || HeldItem.GrabVersion != grabVersion || now > nextHead || headObj == null || headObj.WasCollected)
		{
			lastController = c;
			grabVersion = HeldItem.GrabVersion;
			nextHead = now + 1f;
			// false = nothing drawn in the hand (the tool was put away)
			if (!HeldItem.ToolHeadInTool(out headObj, out headInTool, out tailInTool, out bool learned))
			{
				headObj = null;
			}
			headLearned = learned;
			if (headObj != null && headLogged != HeldItem.CurrentItem + learned)
			{
				headLogged = HeldItem.CurrentItem + learned;
				Plugin.L.LogInfo("Tool head: " + HeldItem.CurrentItem + " on " + headObj.name + ", " + (headInTool - tailInTool).magnitude.ToString("0.00") + " m long, head end " + (learned ? "learned from the game's animation" : "guessed (the end away from the game's grip) until the game's own dig shows it"));
			}
			// a new head estimate is not a movement
			havePrev = false;
		}
		if (headObj == null)
		{
			swinging = false;
			return;
		}
		ready = true;
		readyPickaxe = pickaxe;
		readyController = c;
	}

	// After the held tool has been placed on the controller this frame: where its head is now, the aim, and the
	// swing.
	public static void Placed()
	{
		aimNow = null;
		if (!ready || headObj == null || headObj.WasCollected || Game.PlayerT == null)
		{
			return;
		}
		try
		{
			Swing(VRRig.I, readyController, readyPickaxe, Time.unscaledTime);
		}
		catch (Exception ex)
		{
			if (logs++ < 40)
			{
				Plugin.L.LogWarning("Swing: " + ex.Message);
			}
		}
	}

	private static void Swing(VRRig rig, Transform c, bool pickaxe, float now)
	{
		Vector3 tipWorld = headObj.TransformPoint(headInTool);
		Vector3 tailWorld = headObj.TransformPoint(tailInTool);
		float ground = GroundAt(tipWorld);
		// the button's aim: the pickaxe at the ground under its head; the shovel where it points, along its
		// length from the handle through the blade to the ground (or under the blade when held level)
		aimNow = pickaxe ? Clamp(new Vector3(tipWorld.x, ground, tipWorld.z)) : PointedAt(tailWorld, tipWorld, ground);
		if (!Plugin.PhysicalSwing.Value)
		{
			havePrev = false;
			swinging = false;
			return;
		}
		Transform head = rig.Head;
		Quaternion toRoot = Quaternion.Inverse(rig.Root.rotation);
		Vector3 tip = toRoot * (tipWorld - head.position);
		float dt = Time.unscaledDeltaTime;
		if (!havePrev || dt <= 0f)
		{
			havePrev = true;
			prevTip = tip;
			prevTipWorld = tipWorld;
			return;
		}
		Vector3 v = (tip - prevTip) / dt;
		Vector3 fromWorld = prevTipWorld;
		prevTip = tip;
		prevTipWorld = tipWorld;
		float speed = v.magnitude;
		// the shovel blade's height above the ground (until the game's own dig has shown which end is the blade,
		// either end counts); the ground is never taken lower than the character's feet
		Vector3 blade = tipWorld;
		float above = 0f;
		bool crossed = false;
		if (!pickaxe)
		{
			blade = (!headLearned && tailWorld.y < tipWorld.y) ? tailWorld : tipWorld;
			above = blade.y - Mathf.Max(GroundAt(blade), Game.PlayerT.position.y);
			// pushed into the ground at a fair speed (no big swing needed)
			crossed = prevAbove >= 0.06f && above < 0.06f && v.y < -1f;
			prevAbove = above;
		}
		if (swinging)
		{
			peak = Mathf.Max(peak, speed);
			bool ended = speed < 0.35f * peak || v.y > 0f || now - swingStart > 0.35f;
			if (pickaxe)
			{
				// the pickaxe only mines when its head goes into a rock (or a blocker it can break)
				if (HitRock(fromWorld, tipWorld, out Vector3 at))
				{
					swinging = false;
					Fire(rig, c, pickaxe, at, ground, now);
				}
				else if (ended)
				{
					// a swing in the air: nothing happens, ready again once it slows down
					swinging = false;
					cooldownUntil = now;
					if (logs++ < 40)
					{
						Plugin.L.LogInfo("Swing: pickaxe hit nothing to mine (" + rocks.Count + " rocks / blockers within 4 m" + (rocks.Count > 0 ? ", the nearest " + nearestMiss.ToString("0.00") + " m from the head's path" : "") + ")");
					}
				}
				return;
			}
			// the shovel digs when its blade reaches the ground, there
			if (above < lowestAbove)
			{
				lowestInfo = "blade " + blade.y.ToString("0.00") + ", other end " + ((blade == tipWorld) ? tailWorld.y : tipWorld.y).ToString("0.00") + ", ground " + GroundAt(blade).ToString("0.00") + ", feet " + Game.PlayerT.position.y.ToString("0.00");
			}
			lowestAbove = Mathf.Min(lowestAbove, above);
			if (above < 0.06f)
			{
				swinging = false;
				Fire(rig, c, pickaxe, blade, ground, now);
			}
			else if (speed < 0.35f * peak || now - swingStart > 0.6f)
			{
				swinging = false;
				cooldownUntil = now;
				if (logs++ < 40)
				{
					Plugin.L.LogInfo("Swing: shovel blade didn't reach the ground (" + lowestAbove.ToString("0.00") + " m above it at the lowest: " + lowestInfo + ")");
				}
			}
			return;
		}
		if (!armed)
		{
			// ready again once the swing has slowed down and the game has had time for the hit
			if (speed < 1f && now > cooldownUntil)
			{
				armed = true;
			}
			return;
		}
		if (crossed)
		{
			armed = false;
			peak = speed;
			Fire(rig, c, pickaxe, blade, ground, now);
			return;
		}
		if (speed > Plugin.SwingSpeed.Value && v.y < -0.5f * speed && InFront(rig, tip))
		{
			armed = false;
			swinging = true;
			lowestAbove = float.MaxValue;
			if (pickaxe)
			{
				FindRocks();
			}
			swingStart = now;
			peak = speed;
		}
	}

	// The tool head is in front of your face (not over or behind your head, where a back swing comes down).
	private static bool InFront(VRRig rig, Vector3 tipFromHead)
	{
		Vector3 fwd = Quaternion.Inverse(rig.Root.rotation) * rig.Head.forward;
		fwd.y = 0f;
		if (fwd.sqrMagnitude < 1e-4f)
		{
			return true;
		}
		fwd.Normalize();
		Vector3 flat = tipFromHead;
		flat.y = 0f;
		return Vector3.Dot(flat, fwd) > 0.15f;
	}

	private static void Fire(VRRig rig, Transform c, bool pickaxe, Vector3 tipWorld, float ground, float now)
	{
		injectUntil = now + 0.12f;
		cooldownUntil = now + (pickaxe ? 1.1f : 0.8f);
		// the contact point: the ground under the tool head where it stopped
		swingAim = Clamp(new Vector3(tipWorld.x, ground, tipWorld.z));
		swingAimUntil = now + 0.6f;
		VRInput.Haptic(c == rig.MainHand, 0.9f, 0.12f);
		if (logs++ < 40)
		{
			Plugin.L.LogInfo("Swing: " + HeldItem.CurrentItem + " at " + peak.ToString("0.0") + " m/s - use");
		}
	}

	private static void FindRocks()
	{
		rocks.Clear();
		nearestMiss = float.MaxValue;
		Vector3 me = Game.PlayerT.position;
		try
		{
			foreach (MiningRock r in UnityEngine.Object.FindObjectsOfType<MiningRock>())
			{
				if (r != null && (r.transform.position - me).sqrMagnitude < 16f)
				{
					rocks.Add(r.transform);
				}
			}
			foreach (Blocker r in UnityEngine.Object.FindObjectsOfType<Blocker>())
			{
				if (r != null && (r.transform.position - me).sqrMagnitude < 16f)
				{
					rocks.Add(r.transform);
				}
			}
		}
		catch
		{
		}
	}

	// Does the pickaxe head's path this frame (from last frame's spot to this one) go into a rock or a blocker the
	// pickaxe breaks? Their solid colliders (12 cm around the path; not the larger trigger zones around them), or
	// else what is drawn of them (15 cm around it).
	// at = where the rock is.
	private static bool HitRock(Vector3 from, Vector3 to, out Vector3 at)
	{
		at = to;
		int n = Physics.OverlapCapsuleNonAlloc(from, to, 0.12f, hits, -1, QueryTriggerInteraction.Ignore);
		for (int i = 0; i < n; i++)
		{
			Collider col = hits[i];
			try
			{
				if (col == null)
				{
					continue;
				}
				Component rock = col.GetComponentInParent<MiningRock>();
				if (rock == null)
				{
					rock = col.GetComponentInParent<Blocker>();
				}
				if (rock != null)
				{
					at = rock.transform.position;
					return true;
				}
				if (Pickaxe.IsValidMiningRock(col) || Pickaxe.IsValidBlocker(col))
				{
					at = col.bounds.center;
					return true;
				}
			}
			catch
			{
			}
		}
		Vector3 mid = (from + to) * 0.5f;
		foreach (Transform r in rocks)
		{
			try
			{
				if (r == null || r.WasCollected)
				{
					continue;
				}
				foreach (Renderer rd in r.GetComponentsInChildren<Renderer>(false))
				{
					if (rd == null || !rd.enabled || rd.TryCast<ParticleSystemRenderer>() != null)
					{
						continue;
					}
					Bounds b = rd.bounds;
					float d = Mathf.Sqrt(Mathf.Min(b.SqrDistance(to), b.SqrDistance(mid)));
					if (d < 0.15f)
					{
						at = r.position;
						return true;
					}
					nearestMiss = Mathf.Min(nearestMiss, d);
				}
			}
			catch
			{
			}
		}
		return false;
	}

	// The shovel only digs next to the character: for a spot further away, the character first steps towards
	// it (to 0.8 m from it), along the walkable ground.
	private static void StepTowards(PlayerAvatar ply, Vector3 spot, float dist)
	{
		if (dist <= 1.1f)
		{
			return;
		}
		Vector3 me = ply.transform.position;
		Vector3 dir = spot - me;
		dir.y = 0f;
		Vector3 to = me + dir.normalized * (dist - 0.8f);
		if (!NavMesh.SamplePosition(to, out NavMeshHit hit, 0.6f, NavMesh.AllAreas))
		{
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Aim: no walkable ground towards the spot, digging next to you");
			}
			return;
		}
		NavMeshAgent agent = ply.GetComponentInChildren<NavMeshAgent>();
		if (agent != null && agent.enabled && agent.isOnNavMesh)
		{
			agent.Warp(hit.position);
		}
		else
		{
			ply.transform.position = hit.position;
		}
		if (logs++ < 40)
		{
			Plugin.L.LogInfo("Aim: stepped " + (dist - 0.8f).ToString("0.00") + " m towards the spot");
		}
	}

	// The height of the ground (or whatever solid is there) under a point, else the character's feet. The
	// character and what it holds are skipped.
	internal static float GroundAt(Vector3 p)
	{
		float y = Game.PlayerT.position.y;
		try
		{
			Transform hand = HeldItem.HandBone;
			Transform body = (hand != null) ? BodyRoot(hand) : null;
			int n = Physics.RaycastNonAlloc(p + Vector3.up * 1.5f, Vector3.down, groundHits, 4f, -1, QueryTriggerInteraction.Ignore);
			float best = float.MaxValue;
			for (int i = 0; i < n; i++)
			{
				RaycastHit h = groundHits[i];
				Collider col = h.collider;
				if (col == null || h.distance >= best || col.transform.IsChildOf(Game.PlayerT) || (body != null && col.transform.IsChildOf(body)))
				{
					continue;
				}
				best = h.distance;
				y = h.point.y;
			}
		}
		catch
		{
		}
		return y;
	}

	private static Transform BodyRoot(Transform hand)
	{
		for (Transform t = hand; t != null; t = t.parent)
		{
			if (t.name == "avatarFull")
			{
				return t;
			}
		}
		return null;
	}

	// Along the tool from its handle end through its head down to the ground, or the ground under the head when
	// the tool isn't pointing down.
	private static Vector3 PointedAt(Vector3 tail, Vector3 head, float ground)
	{
		Vector3 d = head - tail;
		float len = d.magnitude;
		if (len > 1e-3f)
		{
			d /= len;
			if (d.y < -0.25f)
			{
				float t = (ground - head.y) / d.y;
				if (t >= 0f && t < 3f)
				{
					return Clamp(head + d * t);
				}
			}
		}
		return Clamp(new Vector3(head.x, ground, head.z));
	}

	// no further than 3 m from the character
	internal static Vector3 Clamp(Vector3 p)
	{
		Vector3 o = Game.PlayerT.position;
		Vector3 d = p - o;
		d.y = 0f;
		if (d.magnitude > 3f)
		{
			d = d.normalized * 3f;
		}
		return new Vector3(o.x + d.x, p.y, o.z + d.z);
	}
}
