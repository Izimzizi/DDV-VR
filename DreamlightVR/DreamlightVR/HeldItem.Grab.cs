using System;
using System.Collections.Generic;
using Mdl.Avatar;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Grabbing tools ([Hands] GrabTools, with character hands).
/// A tool you pick floats in front of you (as if held upright at chest height; it moves with you). Press a grip with
/// a controller near it and it goes into that hand the way the game's character holds it: the hand on the handle at
/// the game's grip, the fingers in the game's grip round it, and the tool always turned the same way in the hand
/// (whatever way you reached for it) - no need to keep holding the grip. Grab it with the other hand to move it
/// there; the character's gripping hand goes with it (ToolsHand follows). Nothing is saved: every time a tool is
/// picked it floats again.
/// The tool is moved as a whole through a "virtual hand": the pose the character's item hand would need to hold it
/// there; everything carried (the tool, its anchors on the hand) keeps its place relative to it.
/// Also here: what the hand carries (CollectHeld, FindHeld) and the tool's ends and head (ToolEnds, ToolHeadInTool).
/// </summary>
internal static partial class HeldItem
{
	// a new tool floats this far ahead of your eyes (level) and this far below them
	private const float FloatAhead = 0.35f;
	private const float FloatBelow = 0.3f;
	// out of the hand this long = put away (not just a frame or two between animations)
	private const float PutAwaySeconds = 0.5f;
	// how fast a floating tool takes up / lets go of the game's animation (per second)
	private const float AnimBlendPerSecond = 6f;

	private enum GrabState
	{
		None,
		Float,
		Held
	}

	private static GrabState grabState;
	private static string grabKey = "";
	private static float grabLastSeen;

	private static Vector3 floatP;
	private static Quaternion floatR;
	private static bool heldLeft;
	private static readonly List<Transform> grabObjs = new List<Transform>();

	// Each carried object's place on the virtual hand. While the tool floats it follows the game (so it settles
	// the way the game holds it); from the grab on it is frozen, and the objects are moved even on frames the
	// game takes them out of the hand - nothing the animation does moves a grabbed tool.
	private sealed class GrabRel
	{
		public Transform T;
		public Vector3 P;
		public Quaternion R;
	}

	private static readonly Dictionary<IntPtr, GrabRel> grabRel = new Dictionary<IntPtr, GrabRel>();

	// a controller this near a drawn part of the tool can grab it (near its grip points: twice as far)
	private const float GrabReach = 0.12f;

	/// <summary>Tools are grabbed ([Hands] GrabTools, with character hands).</summary>
	internal static bool Grabbing => FullBody.HandsOn && Plugin.GrabTools.Value;

	/// <summary>A drawn-or-not child of the held tool whose name contains part (e.g. the watering can's spout emitter).</summary>
	internal static Transform FindHeld(string part)
	{
		if (itemHand == null)
		{
			return null;
		}
		CollectHeld(headObjs);
		headObjs.AddRange(looseT);
		foreach (Transform t in headObjs)
		{
			if (t == null)
			{
				continue;
			}
			foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
			{
				if (c != null && c.name.ToLowerInvariant().Contains(part))
				{
					return c;
				}
			}
		}
		return null;
	}

	// The carried tool: the grips of tools the game put in / near the hand, and items on the hand bone itself.
	private static void CollectHeld(List<Transform> list)
	{
		list.Clear();
		list.AddRange(looseG);
		for (int c = 0; c < itemHand.childCount; c++)
		{
			Transform ch = itemHand.GetChild(c);
			if (IsCarried(ch) && Shows(ch))
			{
				list.Add(ch);
			}
		}
	}

	// A child of the hand bone that the game put there (not a finger bone, not our own hand copy).
	private static bool IsCarried(Transform child)
	{
		return child != null && !child.name.ToLowerInvariant().Contains("finger");
	}

	// Something is drawn under t besides effects.
	private static bool Shows(Transform t)
	{
		foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
		{
			if (r != null && r.enabled && r.TryCast<ParticleSystemRenderer>() == null)
			{
				return true;
			}
		}
		return false;
	}

	private static void GrabTick(VRRig rig)
	{
		int loose = looseT.Count;
		CollectHeld(grabObjs);
		float now = Time.unscaledTime;
		if (grabObjs.Count == 0)
		{
			// put away (not just a frame or two out of the hand)
			if (now - grabLastSeen > PutAwaySeconds)
			{
				grabState = GrabState.None;
			}
			return;
		}
		grabLastSeen = now;
		for (int k = loose; k < grabObjs.Count; k++)
		{
			Remember(grabObjs[k]);
		}
		if (grabState == GrabState.None || HeldName != grabKey)
		{
			// a new tool: float it in front of you, about 35 cm ahead and 30 cm below your eyes
			grabKey = HeldName;
			grabState = GrabState.Float;
			grabRel.Clear();
			GrabVersion++;
			Transform head = rig.Head;
			Vector3 fwd = head.forward;
			fwd.y = 0f;
			if (fwd.sqrMagnitude < 1e-4f)
			{
				fwd = rig.Root.forward;
			}
			fwd.Normalize();
			Vector3 at = head.position + fwd * FloatAhead + Vector3.down * FloatBelow;
			floatP = rig.Root.InverseTransformPoint(at);
			floatR = Quaternion.Inverse(rig.Root.rotation) * Quaternion.LookRotation(fwd);
			Plugin.L.LogInfo("Grab: " + HeldName + " floats in front of you - grip near it to take it");
		}
		Vector3 hp;
		Quaternion hr;
		if (grabState == GrabState.Float)
		{
			// where an (unmirrored) hand holding it upright at that spot would be
			if (!HandTargetAt(itemHand, rig.Root.TransformPoint(floatP), rig.Root.rotation * floatR, drawnMirrored: false, out hp, out hr))
			{
				return;
			}
			// used while floating: it moves as the character's hand does in the game's animation (a swing, a dig...)
			AddHandAnimation(ref hp, ref hr);
		}
		else
		{
			// in the holding controller's fist, as the game's (unmirrored) hand holds it: the handle's line runs through
			// the grip point along the thumb side, so a mirrored hand drawn there closes round the same handle, and the
			// tool keeps its own turn in the hand whichever way you reached for it
			Transform c = heldLeft ? rig.LeftHand : rig.RightHand;
			if (c == null || !HandTargetAt(itemHand, c.position, c.rotation * HandFrame(heldLeft), drawnMirrored: false, out hp, out hr))
			{
				return;
			}
		}
		Quaternion inv = Quaternion.Inverse(itemHand.rotation);
		foreach (Transform t in grabObjs)
		{
			// a carried tool on its own bone (the rod) still settling in the game's hand keeps following it once held
			bool settling = grabState == GrabState.Held && looseG.Contains(t);
			if (grabState == GrabState.Float || settling || !grabRel.ContainsKey(t.Pointer))
			{
				Vector3 p = inv * (t.position - itemHand.position);
				Quaternion r = inv * t.rotation;
				FloatPlace(t, ref p, ref r, grabState == GrabState.Float);
				grabRel[t.Pointer] = new GrabRel
				{
					T = t,
					P = p,
					R = r
				};
			}
		}
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected || !t.gameObject.activeInHierarchy)
			{
				continue;
			}
			if (!looseT.Contains(t))
			{
				Remember(t);
				// the rod out of the hand for a frame: its cast circle / hook still stay in the world
				FishingRod rod = t.GetComponent<FishingRod>();
				if (rod != null)
				{
					PinFishing(rod);
				}
			}
			t.SetPositionAndRotation(hp + hr * g.P, hr * g.R);
		}
		if (grabState == GrabState.Held)
		{
			ToolHoldLog.Held(grabObjs, looseT, hp, hr);
		}
		if (grabState == GrabState.Held && Mirrored(itemHand))
		{
			MirrorGrabbed(hp, hr);
		}
		if (grabState == GrabState.Held)
		{
			ReelTick(rig);
		}
		TryGrab(rig, left: true, hp, hr);
		TryGrab(rig, left: false, hp, hr);
	}

	// A carried tool (the fishing rod) that hasn't settled in the character's hand yet is still moved by the game's
	// take-out animation, which holds it at the character's side: floating, it would hang off to one side or
	// inside you. Until it settles it floats with its grip on the float spot, in the pose it settled in last time
	// it was picked (when known); held, it sits in that pose too, or (never settled yet) moves as the game's hand
	// holds it until it settles. Once settled, that pose is kept, also for the next time (the grip bone is animated
	// inside the settled root: the rod would sway in the hand with the game's idle).
	private static readonly Dictionary<string, (Vector3 P, Quaternion R)> settledGrip = new Dictionary<string, (Vector3, Quaternion)>();

	private static void FloatPlace(Transform t, ref Vector3 p, ref Quaternion r, bool floating)
	{
		int k = looseG.IndexOf(t);
		if (k < 0 || k >= looseT.Count)
		{
			return;
		}
		Transform root = looseT[k];
		if (root != null && locks.TryGetValue(root.Pointer, out ToolLock l) && l.Locked && !settledGrip.ContainsKey(grabKey))
		{
			// the grip bone is still animated inside its settled root (the rod sways with the idle): its place the
			// moment it settled is kept from then on
			settledGrip[grabKey] = (p, r);
		}
		if (settledGrip.TryGetValue(grabKey, out var s))
		{
			p = s.P;
			r = s.R;
		}
		else if (floating)
		{
			p = Vector3.zero;
		}
	}

	// The hand drawn mirrored (on the other side's controller) is the mirror image of the unmirrored hand the tool
	// was placed on: both have the knuckles where the controller points, the thumb up and the grip point on the
	// controller's, only the palms face opposite ways. So the tool is mirrored across the plane through the grip
	// point square to the palm, and sits in the drawn fist exactly as the game's tool sits in the game's hand (the
	// rod's reel goes to that hand's side with it).
	private static void MirrorGrabbed(Vector3 hp, Quaternion hr)
	{
		GripFrame g = Grip(itemHand);
		if (g == null || !g.Ok)
		{
			return;
		}
		Vector3 p = hp + hr * g.G;
		Vector3 n = (hr * Vector3.Cross(g.F, g.T)).normalized;
		foreach (GrabRel r in grabRel.Values)
		{
			Transform t = r.T;
			if (t == null || t.WasCollected || !t.gameObject.activeInHierarchy)
			{
				continue;
			}
			Vector3 pos = t.position;
			Vector3 fwd = t.forward;
			Vector3 up = t.up;
			pos -= 2f * Vector3.Dot(pos - p, n) * n;
			fwd -= 2f * Vector3.Dot(fwd, n) * n;
			up -= 2f * Vector3.Dot(up, n) * n;
			t.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, up));
			Vector3 sc = t.localScale;
			t.localScale = new Vector3(0f - sc.x, sc.y, sc.z);
		}
	}

	/// <summary>bumped on every new float / grab (ToolSwing finds the tool head again)</summary>
	internal static int GrabVersion;

	// ---------- a floating tool moves with the game's animation when used ----------
	// The hand's animated pose relative to the character, now and when last not using the tool.
	private static Vector3 animP;
	private static Quaternion animR = Quaternion.identity;
	private static Vector3 restP;
	private static Quaternion restR = Quaternion.identity;
	private static bool haveRest;
	private static float animBlend;

	private static void CaptureAnimatedHand()
	{
		Transform pl = Game.PlayerRoot;
		if (pl == null || itemHand == null)
		{
			haveRest = false;
			return;
		}
		Quaternion inv = Quaternion.Inverse(pl.rotation);
		animP = inv * (itemHand.position - pl.position);
		animR = inv * itemHand.rotation;
		if (!Using())
		{
			restP = animP;
			restR = animR;
			haveRest = true;
		}
	}

	// The hand's move from its rest pose (in the character's space) added to a floating tool's hand pose: the tool
	// swings / digs / pours in front of you as if worked by magic.
	private static void AddHandAnimation(ref Vector3 hp, ref Quaternion hr)
	{
		Transform pl = Game.PlayerRoot;
		float target = (haveRest && usingNow && pl != null) ? 1f : 0f;
		animBlend = Mathf.MoveTowards(animBlend, target, Time.unscaledDeltaTime * AnimBlendPerSecond);
		if (animBlend <= 0f || pl == null || !haveRest)
		{
			return;
		}
		Quaternion pr = pl.rotation;
		Vector3 dPos = pr * (animP - restP);
		Quaternion dRot = pr * (animR * Quaternion.Inverse(restR)) * Quaternion.Inverse(pr);
		hp += dPos * animBlend;
		hr = Quaternion.Slerp(Quaternion.identity, dRot, animBlend) * hr;
	}

	/// <summary>The controller the held tool moves with (null while it floats).</summary>
	internal static Transform ToolController
	{
		get
		{
			VRRig rig = VRRig.I;
			if (rig == null || itemHand == null)
			{
				return null;
			}
			if (Grabbing)
			{
				if (grabState != GrabState.Held)
				{
					return null;
				}
				return heldLeft ? rig.LeftHand : rig.RightHand;
			}
			return FullBody.HandsOn ? ControllerFor(itemHand) : rig.MainHand;
		}
	}

	private static readonly List<Transform> headObjs = new List<Transform>();

	/// <summary>
	/// The two ends of the held tool along its length, as points on one of the held objects (in its own space):
	/// the middle of each end face of the box around what is drawn of it (effects and the cast circle left out).
	/// </summary>
	internal static bool ToolEnds(out Transform obj, out Vector3 endA, out Vector3 endB)
	{
		obj = null;
		endA = endB = default(Vector3);
		if (itemHand == null)
		{
			return false;
		}
		CollectHeld(headObjs);
		headObjs.AddRange(looseT);
		foreach (Transform t in headObjs)
		{
			if (t == null)
			{
				continue;
			}
			headPts.Clear();
			foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
			{
				if (r == null || !r.enabled || r.TryCast<ParticleSystemRenderer>() != null || r.TryCast<SpriteRenderer>() != null)
				{
					continue;
				}
				Bounds lb = r.localBounds;
				SkinnedMeshRenderer sk = r.TryCast<SkinnedMeshRenderer>();
				Transform space = (sk != null && sk.rootBone != null) ? sk.rootBone : r.transform;
				Vector3 e = lb.extents;
				for (int k = 0; k < 8; k++)
				{
					Vector3 corner = lb.center + new Vector3((k & 1) != 0 ? e.x : -e.x, (k & 2) != 0 ? e.y : -e.y, (k & 4) != 0 ? e.z : -e.z);
					headPts.Add(t.InverseTransformPoint(space.TransformPoint(corner)));
				}
			}
			if (headPts.Count == 0)
			{
				continue;
			}
			Vector3 min = headPts[0], max = headPts[0];
			foreach (Vector3 q in headPts)
			{
				min = Vector3.Min(min, q);
				max = Vector3.Max(max, q);
			}
			Vector3 size = max - min;
			int axis = (size.x >= size.y && size.x >= size.z) ? 0 : (size.y >= size.z ? 1 : 2);
			Vector3 mid = (min + max) * 0.5f;
			endA = mid;
			endB = mid;
			endA[axis] = min[axis];
			endB[axis] = max[axis];
			obj = t;
			return true;
		}
		return false;
	}

	// Which end is the head, per tool, learned from the game's own animation (ToolSwing): "item=A" or "item=B".
	private static readonly Dictionary<string, bool> headIsB = new Dictionary<string, bool>();
	private static bool headsLoaded;

	private static void LoadHeads()
	{
		if (headsLoaded)
		{
			return;
		}
		headsLoaded = true;
		foreach (string part in Plugin.ToolHeadEnds.Value.Split(';'))
		{
			int eq = part.IndexOf('=');
			if (eq > 0)
			{
				headIsB[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim() == "B";
			}
		}
	}

	internal static void LearnHead(bool isB)
	{
		LoadHeads();
		string key = HeldName;
		if (key.Length == 0 || (headIsB.TryGetValue(key, out bool was) && was == isB))
		{
			return;
		}
		headIsB[key] = isB;
		List<string> parts = new List<string>();
		foreach (KeyValuePair<string, bool> kv in headIsB)
		{
			parts.Add(kv.Key + "=" + (kv.Value ? "B" : "A"));
		}
		Plugin.ToolHeadEnds.Value = string.Join(";", parts);
		Plugin.L.LogInfo("Tool head: " + key + " - learned which end is the head from the game's animation");
	}

	/// <summary>
	/// Where the tool's head and handle end are, as points on one of the held objects (in its own space). The
	/// head is the end learned from the game's animation, else (not learned yet) the end further from where the
	/// game holds the tool. A little in from the very ends.
	/// </summary>
	internal static bool ToolHeadInTool(out Transform obj, out Vector3 head, out Vector3 tail, out bool learned)
	{
		head = tail = default(Vector3);
		learned = false;
		if (!ToolEnds(out obj, out Vector3 a, out Vector3 b))
		{
			return false;
		}
		LoadHeads();
		bool isB;
		if (headIsB.TryGetValue(HeldName, out bool l))
		{
			isB = l;
			learned = true;
		}
		else
		{
			Vector3 handIn = obj.InverseTransformPoint(itemHand.position);
			isB = (b - handIn).sqrMagnitude > (a - handIn).sqrMagnitude;
		}
		Vector3 mid = (a + b) * 0.5f;
		head = Vector3.Lerp(mid, isB ? b : a, 0.95f);
		tail = Vector3.Lerp(mid, isB ? a : b, 0.95f);
		return true;
	}

	private static readonly List<Vector3> headPts = new List<Vector3>();

	private static void TryGrab(VRRig rig, bool left, Vector3 hp, Quaternion hr)
	{
		Transform c = left ? rig.LeftHand : rig.RightHand;
		if (c == null)
		{
			return;
		}
		bool main = c == rig.MainHand;
		if (!Controls.Pressed(main ? global::DreamlightVR.Hand.Main : global::DreamlightVR.Hand.Off, Btn.Grip) || !Near(c.position))
		{
			return;
		}
		// the other hand gripping near the reel of the held rod takes the reel, not the rod
		if (grabState == GrabState.Held && left != heldLeft && ToolReel.TryTake(c, left, main))
		{
			return;
		}
		bool wasFloating = grabState == GrabState.Float;
		bool seenMirrored = !wasFloating && Mirrored(itemHand);
		// the character's gripping hand goes to the hand that holds the tool
		string side = left ? "Left" : "Right";
		if (Plugin.ToolsHand.Value != side)
		{
			Plugin.ToolsHand.Value = side;
		}
		// a tool with a handle goes into the fist where you take it; others to the game's grip
		bool onHandle = GrabOnHandle(c, left, hp, hr, wasFloating, seenMirrored);
		grabState = GrabState.Held;
		heldLeft = left;
		GrabVersion++;
		Controls.Haptic(main ? global::DreamlightVR.Hand.Main : global::DreamlightVR.Hand.Off, 0.6f, 0.08f);
		Plugin.L.LogInfo("Grab: " + HeldName + " in your " + side.ToLowerInvariant() + " hand" + (onHandle ? "" : ", at the game's grip"));
	}

	// Close enough to grab: near a drawn part of the tool (the whole tool, not just its grip - the rod's mesh
	// hangs off root_rod; not the cast circle on the ground) or near a grip point.
	private static bool Near(Vector3 p)
	{
		const float reach2 = GrabReach * GrabReach;
		foreach (Transform t in grabObjs)
		{
			if (t != null && (t.position - p).sqrMagnitude < 4f * reach2)
			{
				return true;
			}
		}
		for (int k = 0; k < looseT.Count + grabObjs.Count; k++)
		{
			Transform t = (k < looseT.Count) ? looseT[k] : grabObjs[k - looseT.Count];
			if (t == null)
			{
				continue;
			}
			foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
			{
				if (r != null && r.enabled && r.TryCast<ParticleSystemRenderer>() == null && r.TryCast<SpriteRenderer>() == null && r.bounds.SqrDistance(p) < reach2)
				{
					return true;
				}
			}
		}
		return false;
	}
}
