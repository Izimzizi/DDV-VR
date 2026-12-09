using System.Collections.Generic;
using Mdl.Avatar;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// A floating tool faces the hand that reaches for it. Its float place is set for the right hand; as your left hand
/// comes nearer to it than your right, it turns (over FloatSideTime) into the mirror image of that place, so the left
/// hand takes it as the right would, mirrored, and it turns back as the right hand comes nearer. A tool isn't
/// mirrored itself: its mirror image is the tool turned so that its own mirror plane (ToolMirror, measured from its
/// mesh) lands mirrored (Mirrored). The fishing rod's plane is the one it is drawn mirrored across (along the rod,
/// square to the reel): its right-hand form is drawn mirrored, so its left-hand form is the rod as the game has it,
/// turned, with the reel on the other side.
/// </summary>
internal static partial class HeldItem
{
	// Each tool's mirror plane (the plane its mesh is mirror-symmetric about), in a part's own space: a point on it and
	// that point plus the plane's normal. Found by reflecting the exported mesh's vertices (.decomp/tools) across
	// planes and keeping the one with the smallest mean distance from each reflected vertex to the nearest vertex:
	//  - pickaxe: normal y, through y 0.001 (mean 2.2 mm; x scored 9.4 mm, z 41 mm)
	//  - shovel: normal x, through x -0.004 (mean 3.4 mm; z 7.6 mm, y 45 mm)
	//  - watering can: normal (-0.457, 0.860, -0.225), 0.010 m on its negative side (mean 3.6 mm): the plane through
	//    its top handle, its body's axis and its spout
	// A floating tool turns into the mirror image of its place as your left hand reaches for it (FloatSide).
	private static readonly Dictionary<string, HandleDef> ToolMirror = new Dictionary<string, HandleDef>
	{
		["acc_pickaxe"] = H("mirror", "acc_pickaxe", 0f, new Vector3(0f, 0.001f, 0f), new Vector3(0f, 1.001f, 0f)),
		["acc_gardeningShovel"] = H("mirror", "acc_gardeningShovel01", 0f, new Vector3(-0.004f, 0f, 0f), new Vector3(0.996f, 0f, 0f)),
		["acc_wateringcan"] = H("mirror", "WateringCan01", 0f, new Vector3(0.00457f, -0.00860f, 0.00225f), new Vector3(-0.45287f, 0.85171f, -0.22275f))
	};

	// The phone has no part mesh exported: its plane is in the grip frame (+x right, +y thumb side, +z knuckles), from
	// its drawn mesh as held (BepInEx\dreamlightvr_tool_holds\acc_phone.obj): the plane across its width, normal
	// (0, -0.358, 0.934) through 0.005 m (mean 8.4 mm; the one across its length scored 7.9 mm, its thickness 4.4 mm,
	// but those would swap its top and bottom or its screen and back).
	private static readonly Dictionary<string, (Vector3 N, float D)> GripMirror = new Dictionary<string, (Vector3, float)>
	{
		["acc_phone"] = (new Vector3(0f, -0.358f, 0.934f), 0.005f)
	};

	private static ToolLine mirrorLine;

	/// <summary>This tool's mirror plane in the tool's frame now (unit normal n, n . x = d on it), or false.</summary>
	private static bool MirrorPlane(out Vector3 n, out float d)
	{
		n = Vector3.zero;
		d = 0f;
		if (mirrorLine != null)
		{
			Vector3 u = mirrorLine.P[1] - mirrorLine.P[0];
			if (u.sqrMagnitude < 1e-8f)
			{
				return false;
			}
			n = u.normalized;
			d = Vector3.Dot(n, mirrorLine.P[0]);
			return true;
		}
		if (HeldName == "FishingRod")
		{
			return RodPlane(out n, out d);
		}
		if (GripMirror.TryGetValue(HeldName, out var gm))
		{
			GripFrame g = Grip(itemHand);
			if (g == null || !g.Ok)
			{
				return false;
			}
			Quaternion q = Quaternion.LookRotation(g.F, g.T);
			n = (q * gm.N).normalized;
			d = Vector3.Dot(n, g.G + n * gm.D);
			return true;
		}
		return false;
	}

	/// <summary>
	/// The rod's mirror plane in the tool's frame: along the rod through its grip, square to the reel's side (the plane
	/// it is drawn mirrored across).
	/// </summary>
	private static bool RodPlane(out Vector3 n, out float d)
	{
		n = Vector3.zero;
		d = 0f;
		if (!GrabbedRod(out FishingRod rod, out Transform handle))
		{
			return false;
		}
		ReelN(rod, handle);
		if (mirrorN == Vector3.zero || !grabRel.TryGetValue(handle.Pointer, out GrabRel hg))
		{
			return false;
		}
		n = (hg.R * mirrorN).normalized;
		d = Vector3.Dot(n, hg.P);
		return true;
	}

	// 0 = the right-hand form, 1 = its mirror image for the left hand; the side it turns to (kept between picks)
	private static float floatSide;
	private static bool floatSideLeft;
	private const float FloatSideTime = 0.25f;
	// a hand this much nearer than the other one (and within FloatSideReach) turns it to its side
	private const float FloatSideMargin = 0.04f;
	private const float FloatSideReach = 0.6f;
	// the float place in its right-hand form this frame (world): the rod's reel side is decided on that (RodSide)
	private static Pose floatRightWorld;

	// The hand nearer the tool (its nearest handle, else its frame) picks its side; while editing the float place, the
	// right-hand form.
	private static void FloatSideTick(VRRig rig)
	{
		bool want = floatSideLeft;
		if (!pickSettled)
		{
			// where the tool is isn't known yet (toolX is still last pick's): it keeps its side
		}
		else if (FloatEditing)
		{
			want = false;
		}
		else if (rig.LeftHand != null && rig.RightHand != null)
		{
			float dl = ToolDistance(rig.LeftHand.position), dr = ToolDistance(rig.RightHand.position);
			if (dl < FloatSideReach && dl < dr - FloatSideMargin)
			{
				want = true;
			}
			else if (dr < FloatSideReach && dr < dl - FloatSideMargin)
			{
				want = false;
			}
		}
		if (want != floatSideLeft)
		{
			floatSideLeft = want;
			Plugin.L.LogInfo("Float side: " + HeldName + " turns to your " + (want ? "left" : "right") + " hand");
		}
		floatSide = Mathf.MoveTowards(floatSide, want ? 1f : 0f, Time.unscaledDeltaTime / FloatSideTime);
	}

	private static float ToolDistance(Vector3 p)
	{
		float best = Vector3.Distance(p, toolX.P);
		foreach (ToolLine l in toolLines)
		{
			Vector3[] w = new Vector3[l.P.Length];
			for (int i = 0; i < w.Length; i++)
			{
				w[i] = toolX.Point(l.P[i]);
			}
			Nearest(w, p, out _, out _, out float d2);
			best = Mathf.Min(best, Mathf.Sqrt(d2));
		}
		return best;
	}

	/// <summary>
	/// The mirror image of the tool at x (its frame, in your head's level frame) across that frame's middle (x -> -x),
	/// as an unmirrored tool: x' = M x L, M flipping the head frame's x and L the tool's own mirror plane (unit normal
	/// n, n . p = d, in the tool's frame). Every point p of the tool is drawn at x'(p) = M(x(L p)): the reflection of
	/// x(L p), and the tool's mesh at L p is the same as at p.
	/// </summary>
	private static Pose Mirrored(Pose x, Vector3 n, float d)
	{
		Vector3 Flip(Vector3 v) => new Vector3(0f - v.x, v.y, v.z);
		Vector3 fwd = Flip(x.R * (Vector3.forward - 2f * n.z * n));
		Vector3 up = Flip(x.R * (Vector3.up - 2f * n.y * n));
		return new Pose(Flip(x.P + 2f * d * (x.R * n)), Quaternion.LookRotation(fwd, up));
	}

	/// <summary>A float place (head frame, right-hand form) turned to this frame's side.</summary>
	private static Pose ToSide(Pose rel)
	{
		if (floatSide <= 0f || !MirrorPlane(out Vector3 n, out float d))
		{
			return rel;
		}
		Pose l = Mirrored(rel, n, d);
		float w = Mathf.SmoothStep(0f, 1f, floatSide);
		return new Pose(Vector3.Lerp(rel.P, l.P, w), Quaternion.Slerp(rel.R, l.R, w));
	}
}
