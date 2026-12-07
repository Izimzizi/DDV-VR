using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace DDVVR;

// The character's fingers follow yours on the controller ([Hands] FingerTouch): the grip closes the middle finger
// (the rig has three fingers: Finger0 thumb, Finger1 index, Finger2 for the other three), the index closes as it
// touches the trigger and more as you pull it, the thumb closes when it touches the stick, the thumb rest or a face
// button. Controllers without touch sensors: the index goes by the trigger's pull, the thumb by the stick.
// The poses are the game's own, from its clips (.decomp/avatar, poses.py; every finger joint bends round its local z,
// 83-97% of the motion in 851 clips, negative closes): open = locomotion_idle_01 (the hand as the character stands),
// fist and thumb closed = locomotion_run_01 (a loose fist; the fully curled
// photomode_body_happy_pose_01 went into the palm). They are turns from the prefab rest pose of the left hand; the right hand is
// its mirror image with local z flipped, so its turns are (-x, -y, z, w).
// The game's own hand bones are posed, every frame before the body copies them (VRRig.BeforeRender), so both the
// first-person hands (CharacterHands) and the full body (FullBody) show it. A hand holding a tool keeps the game's
// grip round it.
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

	// the index resting on the trigger without pulling: this far closed
	private const float IndexTouched = 0.45f;

	// how fast a finger follows (1/s)
	private const float Speed = 18f;

	private sealed class HandRig
	{
		public Transform Bone;
		public bool LeftBone;
		public readonly Transform[] J = new Transform[6];
		public readonly Quaternion[] Rest = new Quaternion[6];
		public bool Ok;
		public float Thumb, Index, Middle;
		public bool Seen;
		public float RetryAt;
		public int Tries;
	}

	private static readonly Dictionary<IntPtr, HandRig> rigs = new Dictionary<IntPtr, HandRig>();

	private static int logs;

	/// <summary>VRRig.BeforeRender, before FullBody.CopyPose: the game's finger bones take your fingers.</summary>
	public static void Apply()
	{
		if (!Plugin.FingerTouch.Value || !VRRig.Ready || !Game.FirstPerson || Game.InCutscene || (!HeldItem.Active && !Game.MenuContext))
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
		if (!h.Ok || HeldItem.HoldsItem(bone))
		{
			h.Seen = false;
			return;
		}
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
		float index = onTrig ? IndexTouched + (1f - IndexTouched) * Mathf.Clamp01(trig) : Mathf.Clamp01(trig);
		float thumb = onThumb ? 1f : 0f;
		float middle = Mathf.Clamp01(XR.Grip(c));
		if (!FullBody.FingersSplit)
		{
			index = Mathf.Clamp(index, middle - MaxSpread, middle + MaxSpread);
		}
		if (!h.Seen)
		{
			h.Thumb = thumb;
			h.Index = index;
			h.Middle = middle;
			h.Seen = true;
		}
		float a = 1f - Mathf.Exp(-Speed * Time.unscaledDeltaTime);
		h.Thumb += (thumb - h.Thumb) * a;
		h.Index += (index - h.Index) * a;
		h.Middle += (middle - h.Middle) * a;
		for (int i = 0; i < 6; i++)
		{
			float t = i < 2 ? h.Thumb : (i < 4 ? h.Index : h.Middle);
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
			Quaternion d = Quaternion.Slerp(open, PrefabRest[i] * cq, t);
			h.J[i].localRotation = Side(d, h.LeftBone);
		}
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
