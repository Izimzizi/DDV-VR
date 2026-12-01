using System;
using System.Reflection;
using HarmonyLib;
using Mdl.Activities;
using Mdl.Avatar;
using UnityEngine.AI;
using UnityEngine;

namespace DDVVR;

// Physical use of the pickaxe and shovel (first person, character hands or VR hands).
//  - Swing ([Hands] PhysicalSwing): a fast downward swing of the tool head in front of you (measured relative to
//    your head, so walking or turning doesn't count; behind your head = a back swing, ignored) presses the game's
//    "use tool" (pad X) once, when the head stops - the point of contact. The button keeps working as before.
//  - Aim ([Hands] AimWithTool): when the tool is used (swing or button) the character turns to face the spot the
//    tool's head is over, and the shovel digs there: where the swing stopped, or for the button, the ground under
//    the head. The game still checks what can be hit there. The pickaxe swing only mines when its head goes into
//    something mineable; a swing in the air does nothing.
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
			if (__instance == null || (__instance.TryCast<Pickaxe>() == null && __instance.TryCast<GardeningShovel>() == null))
			{
				return;
			}
			PlayerAvatar ply = Game.Ply;
			PlayerAvatar owner = __instance._avatarOwner;
			if (ply == null || (owner != null && owner.Pointer != ply.Pointer) || !Aim(out Vector3 p))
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
			if (__instance.TryCast<GardeningShovel>() != null)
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

	// Update: is a pickaxe / shovel in hand, and where is its head on the tool (worked out while the tool still
	// sits where the game holds it; found again when you grab it differently).
	public static void Tick()
	{
		VRRig rig = VRRig.I;
		ready = false;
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
			if (!HeldItem.ToolHeadInTool(out headObj, out headInTool))
			{
				headObj = null;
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
		float ground = Game.PlayerT.position.y;
		// the ground under the tool's head
		aimNow = Clamp(new Vector3(tipWorld.x, ground, tipWorld.z));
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
			// the shovel digs where its head stops (slows to well below the swing's peak), or after 0.35 s
			if (ended)
			{
				swinging = false;
				Fire(rig, c, pickaxe, tipWorld, ground, now);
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
		if (speed > Plugin.SwingSpeed.Value && v.y < -0.5f * speed && InFront(rig, tip))
		{
			armed = false;
			swinging = true;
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

	// no further than 3 m from the character
	private static Vector3 Clamp(Vector3 p)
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
