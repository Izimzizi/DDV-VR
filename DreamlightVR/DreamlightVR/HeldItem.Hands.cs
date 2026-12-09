using System;
using System.Collections.Generic;
using Mdl.Avatar;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Character hands: each hand bone on a controller.
/// The game holds tools in one hand (the character's left). [Hands] ToolsHand picks the controller for that hand; the
/// other hand goes on the other controller. A hand on the other side's controller is a mirror image (FullBody draws its own arm reaching it).
/// Each hand lines up with its controller by itself: its grip (the point inside the fist, the line from the little
/// finger to the index knuckle, the way the knuckles point) comes from where the finger bases sit on the hand bone,
/// which the animation doesn't change. That grip frame is put on the controller's frame (HandFrame), fine-tuned by
/// [Hands] HandOffsets (HeldItem.Offsets.cs).
/// </summary>
internal static partial class HeldItem
{
	// a hand's frame on a controller while the runtime gives no aim pose: the grip pose tilted forward
	private const float NoAimTilt = 25f;
	// the grip point: this far along the knuckle line and this far towards the palm (of the wrist-to-knuckle length)
	private const float GripAlong = 0.7f;
	private const float GripTowardsPalm = 0.35f;

	/// <summary>A hand bone's grip, in the bone's rotation space (no scale).</summary>
	internal sealed class GripFrame
	{
		/// <summary>Worked out (the bone has finger bones to read).</summary>
		public bool Ok;

		/// <summary>The direction to the knuckles.</summary>
		public Vector3 F;

		/// <summary>The thumb side: the line of a handle held in the fist.</summary>
		public Vector3 T;

		/// <summary>The grip point, inside the fist.</summary>
		public Vector3 G;

		/// <summary>The palm's way (square to F and T).</summary>
		public Vector3 P;
	}

	// per hand bone, read once (cleared when the bones are found again)
	private static readonly Dictionary<IntPtr, GripFrame> grips = new Dictionary<IntPtr, GripFrame>();

	/// <summary>
	/// The hand's frame on a controller, turned from its grip pose: the runtime's aim pose (SteamVR: the controller's
	/// pointing ray - forward along the controller, up on its top), so the knuckles point where it points and the thumb
	/// side is up, at the grip pose's point (the middle of the fist).
	/// </summary>
	internal static Quaternion HandFrame(bool left)
	{
		VRRig rig = VRRig.I;
		if (rig != null && rig.GripToAim(left, out Quaternion q))
		{
			return q;
		}
		return Quaternion.Euler(NoAimTilt, 0f, 0f);
	}

	/// <summary>The hand bone that doesn't hold the item, or null.</summary>
	internal static Transform OtherHandBone
	{
		get
		{
			Transform other = (itemHand != null && leftBone != null && itemHand.Pointer == leftBone.Pointer) ? rightBone : leftBone;
			if (other == null || other.WasCollected || (itemHand != null && other.Pointer == itemHand.Pointer))
			{
				return null;
			}
			return other;
		}
	}

	internal static bool IsLeftBone(Transform bone)
	{
		return bone != null && leftBone != null && !leftBone.WasCollected && bone.Pointer == leftBone.Pointer;
	}

	// The hand holding tools now: [Hands] ToolsHand, or (grabbing) the hand that took the tool this pick. Changing the
	// setting takes over again.
	private static string toolsSideNow;
	private static string toolsSetting;

	internal static bool ToolsLeftNow
	{
		get
		{
			string set = Plugin.ToolsHand.Value;
			if (set != toolsSetting)
			{
				toolsSetting = set;
				toolsSideNow = null;
			}
			return (toolsSideNow ?? set) == "Left";
		}
	}

	/// <summary>Which controller a hand bone follows (left = true).</summary>
	internal static bool OnLeftController(Transform bone)
	{
		bool toolsLeft = ToolsLeftNow;
		bool itemLeft = IsLeftBone(itemHand);
		bool swap = itemLeft != toolsLeft;
		bool boneLeft = IsLeftBone(bone);
		return swap ? !boneLeft : boneLeft;
	}

	/// <summary>The hand is drawn mirrored (it is on the other side's controller).</summary>
	internal static bool Mirrored(Transform bone)
	{
		return IsLeftBone(bone) != OnLeftController(bone);
	}

	internal static Transform ControllerFor(Transform bone)
	{
		VRRig rig = VRRig.I;
		if (rig == null || bone == null)
		{
			return null;
		}
		return OnLeftController(bone) ? rig.LeftHand : rig.RightHand;
	}

	/// <summary>The hand bone on the left / right controller now.</summary>
	internal static Transform BoneOn(bool leftController)
	{
		Transform other = OtherHandBone;
		if (itemHand != null && !itemHand.WasCollected && OnLeftController(itemHand) == leftController)
		{
			return itemHand;
		}
		if (other != null && OnLeftController(other) == leftController)
		{
			return other;
		}
		return null;
	}

	internal static GripFrame Grip(Transform bone)
	{
		if (bone == null)
		{
			return null;
		}
		if (grips.TryGetValue(bone.Pointer, out GripFrame g))
		{
			return g;
		}
		g = new GripFrame();
		grips[bone.Pointer] = g;
		try
		{
			Vector3 wrist = bone.position;
			Quaternion inv = Quaternion.Inverse(bone.rotation);
			Vector3 knuckles = Vector3.zero;
			Vector3 thumb = Vector3.zero;
			bool hasThumb = false;
			int count = 0;
			int lo = int.MaxValue;
			int hi = int.MinValue;
			Vector3 index = Vector3.zero;
			Vector3 pinky = Vector3.zero;
			for (int c = 0; c < bone.childCount; c++)
			{
				Transform ch = bone.GetChild(c);
				string lower = ch.name.ToLowerInvariant();
				int at = lower.LastIndexOf("finger");
				if (at < 0)
				{
					continue;
				}
				string num = lower.Substring(at + 6).Trim();
				int n = (num.Length > 0 && char.IsDigit(num[0])) ? (num[0] - '0') : (-1);
				Vector3 d = inv * (ch.position - wrist);
				if (n == 0 || lower.Contains("thumb"))
				{
					thumb = d;
					hasThumb = true;
					continue;
				}
				knuckles += d;
				count++;
				if (n >= 0 && n < lo)
				{
					lo = n;
					index = d;
				}
				if (n >= 0 && n > hi)
				{
					hi = n;
					pinky = d;
				}
			}
			if (count == 0)
			{
				Plugin.L.LogInfo("Hand grip: no finger bones under " + bone.name + " - the controller offset is used as it is");
				return g;
			}
			knuckles /= count;
			float len = knuckles.magnitude;
			Vector3 f = knuckles / len;
			// the handle axis: from the little finger to the index knuckle (or toward the thumb)
			Vector3 side = (hi > lo) ? (index - pinky) : (hasThumb ? thumb : Vector3.zero);
			side -= Vector3.Dot(side, f) * f;
			if (side.sqrMagnitude < 1e-10f)
			{
				Plugin.L.LogInfo("Hand grip: can't tell the sides of " + bone.name + " - the controller offset is used as it is");
				return g;
			}
			Vector3 t = side.normalized;
			// palm: a right hand's is Cross(knuckles, thumb side), a left hand's the other way
			Vector3 palm = IsLeftBone(bone) ? Vector3.Cross(t, f) : Vector3.Cross(f, t);
			g.F = f;
			g.T = t;
			g.G = f * (GripAlong * len) + palm * (GripTowardsPalm * len);
			g.P = palm;
			g.Ok = true;
			Plugin.L.LogInfo("Hand grip of " + bone.name + ": " + len.ToString("0.000") + " m to the knuckles, " + count + " fingers");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Hand grip: " + ex.Message);
		}
		return g;
	}

	/// <summary>The thumb-side axis in world space (the mirror plane's normal).</summary>
	internal static Vector3 HandleAxis(Transform bone)
	{
		return HandleAxisAt(bone, bone.rotation);
	}

	/// <summary>The same for the bone turned to rot.</summary>
	internal static Vector3 HandleAxisAt(Transform bone, Quaternion rot)
	{
		GripFrame g = Grip(bone);
		return (g != null && g.Ok) ? (rot * g.T) : (rot * Vector3.forward);
	}

	/// <summary>Where a hand bone goes so that its grip - as drawn, mirrored or not - sits on its controller's grip frame.</summary>
	internal static bool HandTarget(Transform bone, out Vector3 pos, out Quaternion rot)
	{
		pos = Vector3.zero;
		rot = Quaternion.identity;
		Transform c = ControllerFor(bone);
		if (c == null)
		{
			return false;
		}
		return HandTargetAt(bone, c.position, c.rotation * HandFrame(c == VRRig.I.LeftHand), Mirrored(bone), out pos, out rot);
	}

	/// <summary>The same for a controller at cPos / cRot.</summary>
	internal static bool HandTargetAt(Transform bone, Vector3 cPos, Quaternion cRot, bool drawnMirrored, out Vector3 pos, out Quaternion rot)
	{
		float[] o = HandOffset(bone);
		Quaternion w = cRot * Quaternion.Euler(o[3], o[4], o[5]);
		Vector3 p = cPos + cRot * new Vector3(o[0], o[1], o[2]);
		GripFrame g = Grip(bone);
		if (g == null || !g.Ok)
		{
			pos = p;
			rot = w;
			return true;
		}
		Vector3 t = g.T;
		Vector3 gp = g.G;
		if (drawnMirrored)
		{
			// drawn mirrored across the plane through the bone, normal = thumb side
			gp -= 2f * Vector3.Dot(gp, t) * t;
			t = -t;
		}
		// knuckles -> the controller's forward, thumb side -> its up
		rot = w * Quaternion.Inverse(Quaternion.LookRotation(g.F, t));
		pos = p - rot * gp;
		return true;
	}

	// the cranking hand: which way along the crank handle its thumb points (set when the reel is taken)
	private static int handHoldId = -1;
	private static float handAlong = 1f;

	// The hand's grip point (inside the fist) and grip line (thumb side), in the hand bone's rotation space, as the
	// hand is drawn (mirrored or not).
	private static bool GripIn(Transform bone, out Vector3 gp, out Vector3 t)
	{
		gp = t = Vector3.zero;
		GripFrame g = Grip(bone);
		if (g == null || !g.Ok)
		{
			return false;
		}
		gp = g.G;
		t = g.T;
		if (Mirrored(bone))
		{
			gp -= 2f * Vector3.Dot(gp, t) * t;
			t = -t;
		}
		return true;
	}

	private static void PlaceOtherHand()
	{
		Transform other = OtherHandBone;
		if (other == null)
		{
			return;
		}
		// holding the tool with both hands: on its handle (HeldItem.Handles.cs)
		if (OtherHandOnTool(out Vector3 hp, out Quaternion hr))
		{
			other.SetPositionAndRotation(hp, hr);
			return;
		}
		if (!HandTarget(other, out Vector3 p, out Quaternion r))
		{
			return;
		}
		// cranking the reel: the fist is closed round the crank handle - its grip line (little finger to index,
		// inside the fist) along the handle's length, the middle of the fist on the handle. The handle turns freely
		// in the hand, as a real one does: the hand keeps your wrist's roll round the handle (it doesn't go round
		// with the reel and end up upside down), but can't twist off the handle's line.
		Transform rc = ToolReel.Hand;
		if (rc != null && RodModel.Knob(out Vector3 knob))
		{
			if (RodModel.KnobAxis(out Vector3 kAxis) && FistIn(other, out _, out Vector3 tAxis, out _))
			{
				Vector3 tW = r * tAxis;
				// which way along the handle the thumb points: kept from when you took the reel
				if (ToolReel.HoldId != handHoldId)
				{
					handHoldId = ToolReel.HoldId;
					handAlong = (Vector3.Dot(tW, kAxis) < 0f) ? -1f : 1f;
				}
				// the middle of the fist on the knob, its line along the knob's axle (FullBody's drawn hand and the
				// fingers take it from handOn)
				HandOn on = handOn[1];
				if (OnHandle(other, knob, kAxis * handAlong, KnobRadius, on))
				{
					other.SetPositionAndRotation(on.Hand.P, on.Hand.R);
					return;
				}
			}
			else
			{
				p += knob - rc.position;
			}
		}
		other.SetPositionAndRotation(p, r);
	}

	// ---------- the held tool, mirrored with the hand ----------

	private static readonly List<Transform> mirrorList = new List<Transform>();

	private static void MirrorHeld()
	{
		Vector3 p = itemHand.position;
		Vector3 n = HandleAxis(itemHand).normalized;
		mirrorList.Clear();
		mirrorList.AddRange(looseT);
		// items on the hand bone itself (not the fingers)
		for (int c = 0; c < itemHand.childCount; c++)
		{
			Transform ch = itemHand.GetChild(c);
			if (IsCarried(ch) && ch.GetComponentInChildren<Renderer>() != null)
			{
				mirrorList.Add(ch);
			}
		}
		for (int k = 0; k < mirrorList.Count; k++)
		{
			Transform t = mirrorList[k];
			try
			{
				if (t == null || t.WasCollected)
				{
					continue;
				}
				if (k >= looseT.Count)
				{
					Remember(t);
				}
				// a reflection = a turn plus flipping the local x axis
				Vector3 pos = t.position;
				Vector3 fwd = t.forward;
				Vector3 up = t.up;
				pos -= 2f * Vector3.Dot(pos - p, n) * n;
				fwd -= 2f * Vector3.Dot(fwd, n) * n;
				up -= 2f * Vector3.Dot(up, n) * n;
				t.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, up));
				Vector3 s = t.localScale;
				t.localScale = new Vector3(0f - s.x, s.y, s.z);
			}
			catch
			{
			}
		}
	}
}
