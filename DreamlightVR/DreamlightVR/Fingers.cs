using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace DreamlightVR;

// The character's fingers follow yours on the controller ([Hands] FingerTouch): the grip closes the middle finger
// (the rig has three fingers: Finger0 thumb, Finger1 index, Finger2 for the other three), the index closes as you
// pull the trigger, the thumb closes on the stick or a face button only when the others close too. Grip held with the
// index off the trigger = pointing (index straight), with the thumb off = thumbs-up, trigger pulled with the grip let
// go and the thumb on = OK sign. Controllers without touch sensors: the index goes by the trigger's pull, the thumb by
// the stick. Every pose can be tuned in game (FingerEditor, FingerPoses: the defaults are tuned there too).
// The poses are the game's own, from its clips (.decomp/avatar, poses.py; every finger joint bends round its local z,
// 83-97% of the motion in 851 clips, negative closes): open = locomotion_idle_01 (the hand as the character stands),
// fist and thumb closed = locomotion_run_01 (a loose fist; the fully curled
// photomode_body_happy_pose_01 went into the palm). They are turns from the prefab rest pose of the left hand; the right hand is
// its mirror image with local z flipped, so its turns are (-x, -y, z, w).
// The game's own hand bones are posed, every frame before the body copies them (VRRig.BeforeRender), so the drawn
// body (FullBody, whole or hands only) shows it. A hand on a tool's handle (holding it, or resting on it:
// HeldItem.HandleFor) curls each finger until its tip meets the handle's surface (resting: half as far); a hand
// holding a tool without a known handle keeps the game's grip round it.
internal static class Fingers
{
	// order: Finger0, Finger01 (thumb), Finger1, Finger11 (index), Finger2, Finger21 (middle)
	private static readonly string[] Joints = { "Finger0", "Finger01", "Finger1", "Finger11", "Finger2", "Finger21" };

	private static readonly Quaternion[] Open =
	{
		new Quaternion(0.0198f, -0.0647f, -0.2465f, 0.9668f),
		new Quaternion(-0.0272f, -0.0187f, -0.0098f, 0.9994f),
		new Quaternion(0.0195f, 0.0754f, 0.1423f, 0.9868f),
		new Quaternion(0.0568f, 0.0668f, 0.2345f, 0.9682f),
		new Quaternion(0.0314f, -0.0805f, 0.0724f, 0.9936f),
		new Quaternion(0.0329f, -0.0209f, 0.1966f, 0.9797f)
	};

	private static readonly Quaternion[] Closed =
	{
		new Quaternion(-0.0995f, -0.2909f, -0.3553f, 0.8827f),
		new Quaternion(-0.0403f, 0.0446f, -0.3810f, 0.9226f),
		new Quaternion(-0.0876f, 0.0267f, -0.4277f, 0.8993f),
		new Quaternion(0f, 0f, -0.5689f, 0.8224f),
		new Quaternion(0.0063f, 0.0376f, -0.3581f, 0.9329f),
		new Quaternion(0f, 0f, -0.4510f, 0.8925f)
	};

	// The left hand's rest turns in the avatarFull prefab (= the bind pose), for when no skin gives them; the right
	// hand's are their mirror (-x, -y, z, w), as the prefab has them.
	private static readonly Quaternion[] PrefabRest =
	{
		new Quaternion(0.66967f, -0.39433f, 0.17379f, 0.60485f),
		new Quaternion(0f, 0f, -0.13940f, 0.99024f),
		new Quaternion(0.02294f, -0.03099f, -0.33421f, 0.94171f),
		new Quaternion(0f, 0f, -0.47311f, 0.88100f),
		new Quaternion(-0.11447f, 0.09649f, -0.34965f, 0.92484f),
		new Quaternion(0f, 0f, -0.47791f, 0.87841f)
	};

	// the open hand: the standing idle's (all of it; the spread flying pose bent the index out)
	private const float OpenShare = 1f;

	// The index and the middle group (one bone for three fingers) bend apart at most this share of the way between
	// open and closed: the game's clips keep them within ~35 deg of each other (index - middle, p1 -36 / p99 +26 at
	// the base, 747 clips), and the middle finger's skin, partly on the index, stretches beyond that.
	private const float MaxSpread = 0.45f;

	// The closed index curls this much further than the run's loose fist (degrees round each joint's z, base / tip):
	// in the run's pose its tip stops on the closed thumb and 13 of its vertices sit inside the thumb. Replayed on a
	// recorded fist (.decomp/avatar, ddvvr_fingers_pose_*_fist): 20 / 40 takes that to 2 (as few as any) with the tip
	// 6 mm off the palm; more curl pushes it into the palm and back into the thumb.
	private const float IndexCurlBase = 20f;

	private const float IndexCurlTip = 40f;

	// how fast a finger follows (1/s)
	private const float Speed = 18f;

	/// <summary>The poses a joint can be tuned in (FingerEditor, ddvvr_finger_poses.txt).</summary>
	internal enum PoseKind { Open, Closed, Point, ThumbsUp, Ok }

	internal static readonly string[] PoseNames = { "open", "closed", "point", "thumbsup", "ok" };

	internal static string JointName(int i) => Joints[i];

	/// <summary>Your own turns on top of each pose, per pose and joint: x = roll along the finger, y = sideways,
	/// z = bend (negative closes), degrees, in the left hand's axes (the right hand gets the mirror).</summary>
	internal static readonly Vector3[,] Tweak = new Vector3[5, 6];

	/// <summary>Your own moves of each joint, per pose and joint, in millimetres along the joint's own rest axes
	/// (x = along the finger toward the tip, y = up / down, z = sideways), left hand's axes (the right gets the mirror).</summary>
	internal static readonly Vector3[,] Move = new Vector3[5, 6];

	private static Quaternion Tw(PoseKind k, int i) => Quaternion.Euler(Tweak[(int)k, i]);

	private sealed class HandRig
	{
		public Transform Bone;
		public bool LeftBone;
		public readonly Transform[] J = new Transform[6];
		public readonly Quaternion[] Rest = new Quaternion[6];
		public readonly Vector3[] Pos = new Vector3[6];
		public readonly bool[] Moved = new bool[6];
		public bool Ok;
		public float Thumb, Index, Middle, Point, Up, Sign;
		public bool Logged;
		public bool Seen;
		public float RetryAt;
		public int Tries;
	}

	private static readonly Dictionary<IntPtr, HandRig> rigs = new Dictionary<IntPtr, HandRig>();

	private static int logs;

	/// <summary>VRRig.BeforeRender, before FullBody.CopyPose: the game's finger bones take your fingers.</summary>
	public static void Apply()
	{
		try
		{
			ApplyHands();
		}
		finally
		{
			// test: the grip markers and log, once the fingers are posed
			HeldItem.GripDiagTick();
		}
	}

	/// <summary>Test (HeldItem.GripDiag): why the fingers weren't posed this frame ("" = they were).</summary>
	internal static string SkipWhy = "";

	/// <summary>Test (HeldItem.GripDiag): per hand bone, what the fingers did last frame.</summary>
	internal sealed class Diag
	{
		public int Frame = -1;
		public string Why = "";
		public bool Wrapped;
		public readonly float[] Curl = new float[3];
		public readonly float[] Tip = new float[3];
	}

	internal static readonly Dictionary<IntPtr, Diag> Diags = new Dictionary<IntPtr, Diag>();

	private static Diag DiagOf(Transform bone)
	{
		if (!Diags.TryGetValue(bone.Pointer, out Diag d))
		{
			d = new Diag();
			Diags[bone.Pointer] = d;
		}
		d.Frame = Time.frameCount;
		return d;
	}

	private static void ApplyHands()
	{
		SkipWhy = !Plugin.FingerTouch.Value ? "FingerTouch off" : !VRRig.Ready ? "VR not ready" : !Game.FirstPerson ? "not first person" : Game.CutsceneOn ? "cutscene" : (!HeldItem.Active && !Game.InMenu) ? "HeldItem not active" : "";
		if (SkipWhy.Length > 0)
		{
			return;
		}
		try
		{
			Pose(HeldItem.LeftHandBone);
			Pose(HeldItem.RightHandBone);
		}
		catch (Exception ex)
		{
			SkipWhy = "error: " + ex.Message;
			if (logs++ < 5)
			{
				Plugin.L.LogWarning("Fingers: " + ex.Message);
			}
		}
	}

	private static void Pose(Transform bone)
	{
		if (bone == null)
		{
			return;
		}
		if (!rigs.TryGetValue(bone.Pointer, out HandRig h) || h.Bone == null || h.Bone.WasCollected || (!h.Ok && h.Tries < 5 && Time.unscaledTime >= h.RetryAt))
		{
			int tries = h != null && h.Bone != null && !h.Bone.WasCollected ? h.Tries + 1 : 1;
			h = Build(bone, tries);
			rigs[bone.Pointer] = h;
		}
		bool onHandle = HeldItem.HandleFor(bone, out Vector3 hAt, out Vector3 hDir, out float hRad, out float hClose);
		Diag dg = DiagOf(bone);
		dg.Wrapped = false;
		dg.Why = !h.Ok ? "finger joints not set up" : (!onHandle && HeldItem.HoldsItem(bone)) ? "holds an item but no handle at this hand: keeps the game's grip" : !onHandle ? "no handle at this hand: follows the controller" : "";
		if (!h.Ok || (!onHandle && HeldItem.HoldsItem(bone)))
		{
			h.Seen = false;
			return;
		}
		FingerPoses.Poll();
		int c = HeldItem.OnLeftController(bone) ? 0 : 1;
		float trig = XR.Trigger(c);
		bool onTrig = XR.TriggerTouch(c, out bool hasTrig);
		bool onThumb = XR.ThumbTouch(c, out bool hasThumb);
		if (!hasTrig)
		{
			onTrig = trig > 0.05f;
		}
		if (!hasThumb)
		{
			XR.Stick(c, out float sx, out float sy);
			onThumb = sx * sx + sy * sy > 0.01f;
		}
		// the index closes only with the trigger's pull: resting on it doesn't close it part way
		float index = Mathf.Clamp01(trig);
		float middle = Mathf.Clamp01(XR.Grip(c));
		// the thumb closes only with the other fingers: pointing (or an open hand) keeps it where it rests even on the
		// stick
		float thumb = onThumb ? Mathf.Min(middle, index) : 0f;
		// OK sign: the trigger pulled with the grip let go and the thumb on the stick or a button
		float sign = onThumb ? index * (1f - middle) : 0f;
		// pointing: the index off the trigger while the grip closes the other fingers straightens it (as far as the
		// grip is closed); otherwise it keeps the idle's relaxed curve. Without a touch sensor it can't be told.
		float point = hasTrig && !onTrig ? middle : 0f;
		// thumbs-up: the thumb off the stick and buttons while the grip closes the hand stands it up (to the hand's
		// modelled thumb, the skin's rest), as far as the grip is closed. Without a touch sensor it can't be told.
		float up = hasThumb && !onThumb ? middle : 0f;
		if (onHandle)
		{
			// round the handle (set below, once the poses are known): no pointing, thumbs-up or OK sign
			point = up = sign = 0f;
			if (h.Seen)
			{
				thumb = h.Thumb;
				index = h.Index;
				middle = h.Middle;
			}
		}
		else if (!FullBody.FingersSplit)
		{
			index = Mathf.Clamp(index, middle - MaxSpread, middle + MaxSpread);
		}
		if (!h.Seen)
		{
			h.Thumb = thumb;
			h.Index = index;
			h.Middle = middle;
			h.Point = point;
			h.Up = up;
			h.Sign = sign;
			h.Seen = true;
		}
		float a = 1f - Mathf.Exp(-Speed * Time.unscaledDeltaTime);
		h.Thumb += (thumb - h.Thumb) * a;
		h.Index += (index - h.Index) * a;
		h.Middle += (middle - h.Middle) * a;
		h.Point += (point - h.Point) * a;
		h.Up += (up - h.Up) * a;
		h.Sign += (sign - h.Sign) * a;
		Quaternion[] opens = new Quaternion[6], closeds = new Quaternion[6], oks = new Quaternion[6];
		for (int i = 0; i < 6; i++)
		{
			// the clips' own turns (prefab rest x clip turn = what the clip sets), not added to the skin's rest: that
			// is up to 11.5 deg off the prefab's (log), and the clips were made on the prefab's skeleton
			Quaternion oq = Open[i], cq = Closed[i];
			if (i == 2 || i == 3)
			{
				// the index: only its bend (round z) - the clips also turn it toward the thumb and twist it - and in a
				// fist the middle group's bend (the run's index curls further: it sat lower and forward)
				oq = ZOnly(oq);
				cq = ZOnly(Closed[i + 2]) * Quaternion.AngleAxis(i == 2 ? -IndexCurlBase : -IndexCurlTip, Vector3.forward);
			}
			Quaternion open = PrefabRest[i] * Quaternion.Slerp(Quaternion.identity, oq, OpenShare);
			Quaternion closed = PrefabRest[i] * cq;
			if (i >= 2)
			{
				// The fingers only bend, round their hinge as the hand was modelled (the skin's rest). The prefab's
				// rest sits 5-9 deg sideways of it and the idle turns the middle group 9 deg further (log: open from the
				// skin's rest -8 / -7 deg sideways for the index, -15 for the middle group): the fingers leaned toward
				// the thumb. The sideways turn and roll off the skin's rest are taken out.
				Quaternion rest = h.LeftBone ? h.Rest[i] : Side(h.Rest[i], false);
				Quaternion inv = Quaternion.Inverse(rest);
				open = rest * ZOnly(inv * open);
				closed = rest * ZOnly(inv * closed);
			}
			// the OK sign: thumb and index from the plain fist, the others from the plain open hand, then its own tweaks
			oks[i] = (i < 4 ? closed : open) * Tw(PoseKind.Ok, i);
			closed *= Tw(PoseKind.Closed, i);
			if (i != 2 && i != 3)
			{
				open *= Tw(PoseKind.Open, i);
			}
			if (i < 2 && h.Up > 0.001f)
			{
				Quaternion upPose = (h.LeftBone ? h.Rest[i] : Side(h.Rest[i], false)) * Tw(PoseKind.ThumbsUp, i);
				open = Quaternion.Slerp(open, upPose, h.Up);
			}
			opens[i] = open;
			closeds[i] = closed;
		}
		// the open pose each joint closes from. At rest the index lies along the middle group: it is turned round its
		// own hinge until it points the same way as the matching middle joint (the middle group droops more than the
		// index, which left a gap). Pointing then straightens it.
		Quaternion[] froms = new Quaternion[6];
		for (int i = 0; i < 6; i++)
		{
			Quaternion open = opens[i];
			if (i == 2 || i == 3)
			{
				open = Follow(open, opens[i + 2]);
				Quaternion straight = Straight(open) * Tw(PoseKind.Point, i);
				open *= Tw(PoseKind.Open, i);
				if (h.Point > 0.001f)
				{
					open = Quaternion.Slerp(open, straight, h.Point);
				}
			}
			froms[i] = open;
		}
		if (onHandle)
		{
			// each finger closes until its tip meets the handle (resting on it: part of the way)
			float k = 1f - Mathf.Exp(-Speed * Time.unscaledDeltaTime);
			h.Thumb += (Wrap(h, 0, froms, closeds, hAt, hDir, hRad) * hClose - h.Thumb) * k;
			h.Index += (Wrap(h, 2, froms, closeds, hAt, hDir, hRad) * hClose - h.Index) * k;
			h.Middle += (Wrap(h, 4, froms, closeds, hAt, hDir, hRad) * hClose - h.Middle) * k;
		}
		for (int i = 0; i < 6; i++)
		{
			Quaternion open = froms[i];
			float t = i < 2 ? h.Thumb : (i < 4 ? h.Index : h.Middle);
			Quaternion d = Quaternion.Slerp(open, closeds[i], t);
			if (h.Sign > 0.001f)
			{
				d = Quaternion.Slerp(d, oks[i], h.Sign);
			}
			h.J[i].localRotation = Side(d, h.LeftBone);
			Vector3 mo = Move[(int)PoseKind.Open, i];
			if (i < 2)
			{
				mo = Vector3.Lerp(mo, Move[(int)PoseKind.ThumbsUp, i], h.Up);
			}
			else if (i < 4)
			{
				mo = Vector3.Lerp(mo, Move[(int)PoseKind.Point, i], h.Point);
			}
			Vector3 mm = Vector3.Lerp(mo, Move[(int)PoseKind.Closed, i], t);
			mm = Vector3.Lerp(mm, Move[(int)PoseKind.Ok, i], h.Sign);
			if (mm.sqrMagnitude > 1e-6f || h.Moved[i])
			{
				// along the joint's rest axes (fingers run along -x: + along = toward the tip), in the parent's
				Quaternion rest = h.LeftBone ? h.Rest[i] : Side(h.Rest[i], false);
				Vector3 p = rest * new Vector3(-mm.x, mm.y, mm.z) * 0.001f;
				if (!h.LeftBone)
				{
					p.z = -p.z;
				}
				h.J[i].localPosition = h.Pos[i] + p;
				h.Moved[i] = mm.sqrMagnitude > 1e-6f;
			}
		}
		if (onHandle)
		{
			// test: the curl of each finger and its tip's distance from the handle's surface (with skin) as posed
			dg.Wrapped = true;
			dg.Curl[0] = h.Thumb;
			dg.Curl[1] = h.Index;
			dg.Curl[2] = h.Middle;
			for (int g = 0; g < 3; g++)
			{
				dg.Tip[g] = Vector3.Cross(Tip(h, 2 * g + 1) - hAt, hDir).magnitude - hRad;
			}
		}
		if (!h.Logged)
		{
			h.Logged = true;
			LogTurns(h);
		}
	}

	// How far (0 open .. 1 closed) the finger whose base joint is i0 closes before its tip meets a handle (centre line
	// through at along dir, radius r with skin): the first closing where the tip is within r of the line, else where it
	// passes nearest. The finger's two joints are posed to try it (the real pose is set after).
	private static float Wrap(HandRig h, int i0, Quaternion[] froms, Quaternion[] closeds, Vector3 at, Vector3 dir, float r)
	{
		const int Steps = 24;
		float best = 0f, bestD = float.MaxValue, prevT = 0f;
		for (int s = 0; s <= Steps; s++)
		{
			float t = (float)s / Steps;
			float d = TipDistance(h, i0, froms, closeds, t, at, dir);
			if (d <= r)
			{
				if (s == 0)
				{
					return 0f;
				}
				// between the last miss and this: halve the step a few times
				float lo = prevT, hi = t;
				for (int k = 0; k < 5; k++)
				{
					float mid = (lo + hi) * 0.5f;
					if (TipDistance(h, i0, froms, closeds, mid, at, dir) <= r)
					{
						hi = mid;
					}
					else
					{
						lo = mid;
					}
				}
				return hi;
			}
			if (d < bestD)
			{
				bestD = d;
				best = t;
			}
			prevT = t;
		}
		return best;
	}

	// The fingertip's distance from the handle's centre line with the finger (joints i0, i0 + 1) closed t of the way.
	private static float TipDistance(HandRig h, int i0, Quaternion[] froms, Quaternion[] closeds, float t, Vector3 at, Vector3 dir)
	{
		for (int i = i0; i <= i0 + 1; i++)
		{
			h.J[i].localRotation = Side(Quaternion.Slerp(froms[i], closeds[i], t), h.LeftBone);
		}
		Vector3 tip = Tip(h, i0 + 1);
		return Vector3.Cross(tip - at, dir).magnitude;
	}

	// The fingertip of the finger ending in joint j: its tip bone (Nub) if it has one, else as far past the joint as the
	// joint is long, along the finger (-x).
	private static Vector3 Tip(HandRig h, int j)
	{
		Transform last = h.J[j];
		for (int c = 0; c < last.childCount; c++)
		{
			Transform ch = last.GetChild(c);
			if (ch.name.Contains("Nub"))
			{
				return ch.position;
			}
		}
		float len = (last.position - h.J[j - 1].position).magnitude;
		return last.position + last.rotation * Vector3.left * len;
	}

	/// <summary>For FingerEditor: the joint of the hand on that bone, and the pose it shows most now.</summary>
	internal static Transform Joint(Transform bone, int i, out PoseKind kind)
	{
		kind = PoseKind.Open;
		if (bone == null || !rigs.TryGetValue(bone.Pointer, out HandRig h) || !h.Ok || !h.Seen)
		{
			return null;
		}
		if (h.Sign > 0.5f)
		{
			kind = PoseKind.Ok;
		}
		else if (i < 2)
		{
			kind = h.Thumb > 0.5f ? PoseKind.Closed : (h.Up > 0.5f ? PoseKind.ThumbsUp : PoseKind.Open);
		}
		else if (i < 4)
		{
			kind = h.Index > 0.5f ? PoseKind.Closed : (h.Point > 0.5f ? PoseKind.Point : PoseKind.Open);
		}
		else
		{
			kind = h.Middle > 0.5f ? PoseKind.Closed : PoseKind.Open;
		}
		return h.J[i];
	}

	// turns a finger joint (local rotation, fingers along -x) round its own hinge (z) until, seen along that hinge, it
	// points the same way as another joint with the same parent frame
	private static Quaternion Follow(Quaternion local, Quaternion other)
	{
		Vector3 axis = local * Vector3.forward;
		Vector3 a = Vector3.ProjectOnPlane(local * Vector3.left, axis);
		Vector3 b = Vector3.ProjectOnPlane(other * Vector3.left, axis);
		if (a.sqrMagnitude < 1e-6f || b.sqrMagnitude < 1e-6f)
		{
			return local;
		}
		return Quaternion.AngleAxis(Vector3.SignedAngle(a, b, axis), axis) * local;
	}

	// test, for the sideways tilt toward the thumb: each joint's open and closed turn from the skin's rest (the hand as
	// modelled) and from the prefab's, as a rotation vector in the bone's axes: x = roll along the finger, y = sideways,
	// z = bend (negative closes), degrees
	private static void LogTurns(HandRig h)
	{
		System.Text.StringBuilder sb = new System.Text.StringBuilder("Fingers: turns of " + h.Bone.name + " (roll / sideways / bend, deg):");
		for (int i = 0; i < 6; i++)
		{
			Quaternion oq = i == 2 || i == 3 ? ZOnly(Open[i]) : Open[i];
			Quaternion cq = i == 2 || i == 3 ? ZOnly(Closed[i + 2]) * Quaternion.AngleAxis(i == 2 ? -IndexCurlBase : -IndexCurlTip, Vector3.forward) : Closed[i];
			Quaternion rest = h.LeftBone ? h.Rest[i] : Side(h.Rest[i], false);
			sb.Append("\n  ").Append(Joints[i]).Append(": skin rest from prefab ").Append(Vec(Quaternion.Inverse(PrefabRest[i]) * rest))
				.Append(", open from skin rest ").Append(Vec(Quaternion.Inverse(rest) * PrefabRest[i] * oq))
				.Append(", closed from skin rest ").Append(Vec(Quaternion.Inverse(rest) * PrefabRest[i] * cq))
				.Append(", open from prefab ").Append(Vec(oq));
		}
		Plugin.L.LogInfo(sb);
	}

	private static string Vec(Quaternion q)
	{
		if (q.w < 0f)
		{
			q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
		}
		float s = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z);
		float ang = 2f * Mathf.Atan2(s, q.w) * Mathf.Rad2Deg;
		if (s < 1e-6f)
		{
			return "0 / 0 / 0";
		}
		return (q.x / s * ang).ToString("0.0") + " / " + (q.y / s * ang).ToString("0.0") + " / " + (q.z / s * ang).ToString("0.0");
	}

	// The idle's open hand is a relaxed one: in a recorded open hand the index bends 23 deg at the knuckle and 29 at
	// the middle joint, the middle group 32 and 34 - the index can't point. Each finger bone runs along its
	// local -x (the next joint sits on it), so a finger is straight when its -x lines up with its parent's: the bend
	// round z is taken out, the clip's small sideways turn is kept. Replayed on the recording, straight fingers stretch
	// the skin over the knuckles at most 1.7x.
	private static Quaternion Straight(Quaternion local)
	{
		Vector3 d = local * Vector3.left;
		float bend = Mathf.Atan2(-d.y, -d.x) * Mathf.Rad2Deg;
		return Quaternion.AngleAxis(-bend, Vector3.forward) * local;
	}

	private static Quaternion ZOnly(Quaternion q)
	{
		return Quaternion.AngleAxis(2f * Mathf.Atan2(q.z, q.w) * Mathf.Rad2Deg, Vector3.forward);
	}

	private static Quaternion Side(Quaternion q, bool left)
	{
		return left ? q : new Quaternion(-q.x, -q.y, q.z, q.w);
	}

	// the finger joints under the hand and their rest (bind pose) turns, from a skinned mesh of the character
	private static HandRig Build(Transform bone, int tries)
	{
		HandRig h = new HandRig { Bone = bone, LeftBone = HeldItem.IsLeftBone(bone), Tries = tries, RetryAt = Time.unscaledTime + 2f };
		foreach (Transform t in bone.GetComponentsInChildren<Transform>(true))
		{
			for (int i = 0; i < 6; i++)
			{
				if (t.name.EndsWith(" " + Joints[i]))
				{
					h.J[i] = t;
					h.Pos[i] = t.localPosition;
				}
			}
		}
		int found = 0, joints = 0, skins = 0, withHand = 0;
		string err = "";
		bool[] got = new bool[6];
		foreach (Transform t in h.J)
		{
			joints += t != null ? 1 : 0;
		}
		if (joints == 6)
		{
			// every skinned mesh of the character (the combined body is not under the bones' own object)
			foreach (SkinnedMeshRenderer r in bone.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
			{
				if (found == 6)
				{
					break;
				}
				try
				{
					skins++;
					Il2CppReferenceArray<Transform> bones = r.bones;
					Mesh m = r.sharedMesh;
					Il2CppStructArray<Matrix4x4> bp = m != null ? m.bindposes : null;
					if (bones == null || bp == null)
					{
						continue;
					}
					int n = Math.Min(bones.Length, bp.Length);
					for (int k = 0; k < bones.Length; k++)
					{
						if (bones[k] != null && bones[k].Pointer == bone.Pointer)
						{
							withHand++;
							break;
						}
					}
					for (int i = 0; i < 6; i++)
					{
						if (got[i])
						{
							continue;
						}
						int ji = -1, pi = -1;
						for (int k = 0; k < n; k++)
						{
							Transform b = bones[k];
							if (b == null)
							{
								continue;
							}
							if (b.Pointer == h.J[i].Pointer)
							{
								ji = k;
							}
							else if (b.Pointer == h.J[i].parent.Pointer)
							{
								pi = k;
							}
						}
						if (ji < 0 || pi < 0)
						{
							continue;
						}
						Matrix4x4 mj = bp[ji].inverse, mp = bp[pi].inverse;
						h.Rest[i] = Quaternion.Inverse(Quaternion.LookRotation(mp.GetColumn(2), mp.GetColumn(1))) * Quaternion.LookRotation(mj.GetColumn(2), mj.GetColumn(1));
						got[i] = true;
						found++;
					}
				}
				catch (Exception ex)
				{
					err = ex.Message;
				}
			}
		}
		h.Ok = found == 6;
		string how = " - 6 finger joints with their rest pose from the skin";
		if (!h.Ok && joints == 6 && tries >= 5)
		{
			// no skin gave them: the prefab's
			for (int i = 0; i < 6; i++)
			{
				h.Rest[i] = Side(PrefabRest[i], h.LeftBone);
			}
			h.Ok = true;
			how = " - 6 finger joints, rest pose from the prefab (none in the skin: " + skins + " skinned meshes, " + withHand + " skinned to the hand" + (err != "" ? ", error: " + err : "") + ")";
		}
		else if (h.Ok)
		{
			// test: the skin's rest against the prefab's
			float off = 0f;
			for (int i = 0; i < 6; i++)
			{
				off = Mathf.Max(off, Quaternion.Angle(h.Rest[i], Side(PrefabRest[i], h.LeftBone)));
			}
			how += " (at most " + off.ToString("0.0") + " deg from the prefab's)";
		}
		Plugin.L.LogInfo("Fingers: " + bone.name + " (try " + tries + ")" + (h.Ok ? how : (" - not posed (" + joints + " of 6 finger joints under the hand, " + skins + " skinned meshes, " + withHand + " skinned to the hand, " + found + " rest turns" + (err != "" ? ", error: " + err : "") + ")")));
		return h;
	}
}
