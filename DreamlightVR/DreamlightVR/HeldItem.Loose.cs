using System;
using System.Collections.Generic;
using Mdl.Avatar;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Tools that are not under the hand bone: the fishing rod sits on its own animated bone next to the skeleton
/// (avatarFull/root_rod). Each frame, the player's tools (its Toolbox: the ones by type and any previewed one) that the
/// animation has put in or near the hand are carried with it: their place on the hand is taken before the hand moves
/// and put back on the moved hand.
/// With character hands a carried tool also keeps the place it settled in, in the fist: the game moves it around in the
/// hand as the character changes pose (standing, walking, getting ready); its place is taken once it has held still
/// for half a second after coming into the hand, and kept until it leaves the hand (while it is used with
/// ItemAnimDetach the game's animation shows instead).
/// </summary>
internal static partial class HeldItem
{
	// a tool out of the hand this long comes back as new (settles again)
	private const float LockForgetSeconds = 1f;
	// still = moved less than this in the hand from one frame to the next...
	private const float StillMetres = 0.004f;
	private const float StillDegrees = 1.5f;
	// ...for this long
	private const float SettleSeconds = 0.5f;

	private sealed class ToolLock
	{
		public Vector3 P;
		public Quaternion R;
		public bool Locked;
		public float StillSince;
		public float LastSeen;
		public Vector3 LastP;
		public Quaternion LastR;
	}

	private static readonly Dictionary<IntPtr, ToolLock> locks = new Dictionary<IntPtr, ToolLock>();

	// the player uses the tool this frame (set by Place)
	private static bool usingNow;

	// the hand follows the game's animation this frame (ItemAnimDetach): a settled tool moves with it as animated
	private static bool animatedGrip;

	// each carried tool, its place on the hand, and its grip (fishing rod: bn_rod_01 - the handle is animated inside
	// root_rod)
	private static readonly List<Transform> looseT = new List<Transform>();
	private static readonly List<Vector3> looseP = new List<Vector3>();
	private static readonly List<Quaternion> looseR = new List<Quaternion>();
	private static readonly List<Transform> looseG = new List<Transform>();
	private static readonly HashSet<string> looseLogged = new HashSet<string>();

	private static void LockTool(Transform t, ref Vector3 relP, ref Quaternion relR)
	{
		float now = Time.unscaledTime;
		if (!locks.TryGetValue(t.Pointer, out ToolLock l) || now - l.LastSeen > LockForgetSeconds)
		{
			l = new ToolLock { StillSince = now, LastP = relP, LastR = relR };
			locks[t.Pointer] = l;
		}
		l.LastSeen = now;
		if (!l.Locked)
		{
			if (usingNow || Vector3.Distance(relP, l.LastP) > StillMetres || Quaternion.Angle(relR, l.LastR) > StillDegrees)
			{
				l.StillSince = now;
			}
			l.LastP = relP;
			l.LastR = relR;
			if (now - l.StillSince > SettleSeconds)
			{
				l.Locked = true;
				l.P = relP;
				l.R = relR;
				Plugin.L.LogInfo("Held item: " + t.name + " settled in the hand - kept there");
			}
			return;
		}
		if (!animatedGrip)
		{
			relP = l.P;
			relR = l.R;
		}
	}

	// The point that sits in the character's hand: the tool's visual root when it is inside the tool (fishing rod:
	// avatarFull/root_rod/bn_rod_01, the grip), else the tool itself. root_rod's own origin is at the avatar root,
	// 1.6 m from the hand.
	private static Transform ToolGrip(Tool tool, Transform t)
	{
		try
		{
			GameObject v = tool._visualGameObject;
			if (v != null && v.transform.IsChildOf(t))
			{
				return v.transform;
			}
		}
		catch
		{
		}
		return t;
	}

	// Takes the carried tools' places on the hand (and their pins, for the rod) before the hand is moved. Returns how
	// many there are.
	private static int CaptureLooseTools()
	{
		looseT.Clear();
		looseP.Clear();
		looseR.Clear();
		looseG.Clear();
		pinT.Clear();
		pinP.Clear();
		pinR.Clear();
		carriedLine = null;
		carriedRod = null;
		Toolbox box = Game.LocalPlayer?.Toolbox;
		if (box == null || !Alive(itemHand))
		{
			return 0;
		}
		Quaternion inv = Quaternion.Inverse(itemHand.rotation);
		try
		{
			foreach (Tool tool in box.toolsByType.Values)
			{
				CaptureLoose(tool, inv);
			}
			foreach (Tool tool in box.previewTools.Values)
			{
				CaptureLoose(tool, inv);
			}
		}
		catch
		{
		}
		return looseT.Count;
	}

	private static void CaptureLoose(Tool tool, Quaternion inv)
	{
		try
		{
			if (tool == null || tool.WasCollected || !tool.gameObject.activeInHierarchy)
			{
				return;
			}
			Transform t = tool.transform;
			if (t.IsChildOf(itemHand) || itemHand.IsChildOf(t) || looseT.Contains(t) || !Shows(t))
			{
				return;
			}
			// only tools the animation has put in (or near) the hand, not ones stowed elsewhere; measured at the
			// grip, not at the tool's origin
			Transform grip = ToolGrip(tool, t);
			if (Vector3.Distance(grip.position, itemHand.position) > Plugin.LooseToolReach.Value)
			{
				return;
			}
			Vector3 relP = inv * (t.position - itemHand.position);
			Quaternion relR = inv * t.rotation;
			if (FullBody.HandsOn)
			{
				LockTool(t, ref relP, ref relR);
			}
			looseT.Add(t);
			looseP.Add(relP);
			looseR.Add(relR);
			looseG.Add(grip);
			FishingRod rod = tool.TryCast<FishingRod>();
			if (rod != null)
			{
				PinFishing(rod);
				// the rod isn't under the hand bone, so it never shows up as the held item by name; it gets its own
				// entry so it has (and can be calibrated to) its own placement
				if (HeldName != "FishingRod")
				{
					HeldName = "FishingRod";
					Plugin.L.LogInfo("Held item: FishingRod");
				}
			}
			string n = tool.GetIl2CppType().Name;
			if (looseLogged.Add(n))
			{
				Plugin.L.LogInfo("Held item: " + n + " (" + Util.Path(t) + ") is not on the hand bone - it is carried with your hand");
			}
		}
		catch
		{
		}
	}

	private static void ApplyLooseTools()
	{
		for (int i = 0; i < looseT.Count; i++)
		{
			try
			{
				Transform t = looseT[i];
				if (Alive(t))
				{
					Remember(t);
					t.SetPositionAndRotation(itemHand.position + itemHand.rotation * looseP[i], itemHand.rotation * looseR[i]);
				}
			}
			catch
			{
			}
		}
	}
}
