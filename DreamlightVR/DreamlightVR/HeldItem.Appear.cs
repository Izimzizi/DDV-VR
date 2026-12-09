using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// A tool picked from the tool wheel appears in place instead of jumping there. While it floats, each carried
/// object's place in the game's hand (its GrabRel) is read again every frame, and right after a pick the game is
/// still moving the tool into the character's hand (its take-out animation): the tool moved with it and then
/// snapped into place. The log showed it: the same tool's mirror plane, which is fixed in the tool, came out in a
/// different direction in the hand's frame on each pick (the pickaxe's (0.98, -0.13, 0.17) and (0.21, -0.97, -0.10)).
/// So once a tool's objects have sat still in the game's hand for a moment their places are kept for that tool
/// (settledRel), and the next picks use those from the first frame. A tool with no kept places yet is hidden until
/// it settles (at most MaxHide), then grows in quickly. It can't be taken while hidden.
/// </summary>
internal static partial class HeldItem
{
	// each tool's objects' places in the game's hand once settled, by tool and object name
	private static readonly Dictionary<string, (Vector3 P, Quaternion R)> settledRel = new Dictionary<string, (Vector3, Quaternion)>();

	// this pick: each object's place last frame and how many frames it has stayed there
	private sealed class Still
	{
		public Vector3 P;
		public Quaternion R;
		public int Frames;
		public bool Seen;
	}

	private static readonly Dictionary<System.IntPtr, Still> still = new Dictionary<System.IntPtr, Still>();
	private static bool pickSettled;
	private static bool pickAllKept;
	private static float appearFrom = -1f;

	// still: moved less than this a frame, for this many frames, and not before MinSettle after the pick
	private const float StillMove = 0.002f;
	private const float StillTurn = 1f;
	private const int StillFrames = 8;
	private const float MinSettle = 0.2f;
	private const float MaxHide = 2f;
	private const float AppearTime = 0.15f;

	/// <summary>The tool is hidden (waiting to settle): it can't be taken.</summary>
	private static bool ToolHidden => grabState == GrabState.Float && !pickSettled && !pickAllKept;

	private static void NewPickAppear()
	{
		still.Clear();
		pickSettled = false;
		pickAllKept = true;
		appearFrom = -1f;
	}

	private static string RelKey(Transform t) => HeldName + "/" + t.name;

	/// <summary>
	/// GrabTick, floating, for each carried object's place in the game's hand read this frame (p, r): counts how long
	/// it has been still, and until the pick settles gives the place kept for it (if any).
	/// </summary>
	private static void SettleRel(Transform t, bool loose, ref Vector3 p, ref Quaternion r)
	{
		if (pickSettled)
		{
			return;
		}
		if (!still.TryGetValue(t.Pointer, out Still s))
		{
			s = new Still();
			still[t.Pointer] = s;
		}
		bool same = s.Seen && (p - s.P).magnitude < StillMove && Quaternion.Angle(r, s.R) < StillTurn;
		s.Frames = same ? s.Frames + 1 : 0;
		s.P = p;
		s.R = r;
		s.Seen = true;
		if (loose)
		{
			// the rod's grip bone: placed as it settled (FloatPlace); it is still once that is known
			if (!settledGrip.ContainsKey(grabKey))
			{
				pickAllKept = false;
			}
			return;
		}
		if (settledRel.TryGetValue(RelKey(t), out var kept))
		{
			p = kept.P;
			r = kept.R;
		}
		else
		{
			pickAllKept = false;
		}
	}

	/// <summary>GrabTick, floating, after the objects' places are read: has the pick settled?</summary>
	private static void SettleTick()
	{
		if (pickSettled || grabState != GrabState.Float)
		{
			return;
		}
		float age = Time.unscaledTime - pickTime;
		bool all = still.Count > 0;
		foreach (Still s in still.Values)
		{
			all &= s.Frames >= StillFrames;
		}
		if (all && age >= MinSettle)
		{
			pickSettled = true;
			// the places as the game holds them (still), not the kept ones used meanwhile
			foreach (GrabRel g in grabRel.Values)
			{
				if (g.T != null && !g.T.WasCollected && !looseG.Contains(g.T) && still.TryGetValue(g.T.Pointer, out Still s))
				{
					settledRel[RelKey(g.T)] = (s.P, s.R);
				}
			}
			Plugin.L.LogInfo("Grab: " + HeldName + " settled in the game's hand after " + age.ToString("0.00") + " s" + (pickAllKept ? " (its kept places were used)" : " - shown now"));
		}
		else if (age >= MaxHide)
		{
			pickSettled = true;
			Plugin.L.LogInfo("Grab: " + HeldName + " not still in the game's hand after " + MaxHide + " s - shown as it is");
		}
		if (pickSettled && !pickAllKept)
		{
			appearFrom = Time.unscaledTime;
		}
	}

	/// <summary>GrabTick, after the tool is placed: hidden while it settles, then grown in (scales put back after the frame).</summary>
	private static void ApplyAppear()
	{
		float f;
		if (ToolHidden)
		{
			f = 0.001f;
		}
		else if (appearFrom >= 0f && Time.unscaledTime - appearFrom < AppearTime)
		{
			float u = (Time.unscaledTime - appearFrom) / AppearTime;
			f = Mathf.Max(0.001f, 1f - (1f - u) * (1f - u));
		}
		else
		{
			return;
		}
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected || !t.gameObject.activeInHierarchy)
			{
				continue;
			}
			// once per tool: an object under another one carried is scaled with it
			bool under = false;
			foreach (GrabRel o in grabRel.Values)
			{
				under |= o.T != null && !o.T.WasCollected && o.T.Pointer != t.Pointer && t.IsChildOf(o.T);
			}
			if (under)
			{
				continue;
			}
			Remember(t);
			t.localScale *= f;
		}
	}
}
