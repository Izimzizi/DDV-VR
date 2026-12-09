using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// A tool picked from the tool wheel appears in place instead of jumping there. While it floats, each carried
/// object's place in the game's hand (its GrabRel) is read again every frame, and right after a pick the game is
/// still moving the tool into the character's hand (its take-out animation): the tool moved with it and then
/// snapped into place. The log showed it: the same tool's mirror plane, which is fixed in the tool, came out in a
/// different direction in the hand's frame on each pick (the pickaxe's (0.98, -0.13, 0.17) and (0.21, -0.97, -0.10)).
/// So once a tool's objects sit still in the game's hand, with a handle in the character's fist (InFist: the game's
/// take-out also stops for a moment with the tool elsewhere - build 15 kept the watering can 0.4 m off to one side
/// that way), their places are kept for that tool (settledRel) and used for as long as it floats, on every pick
/// from the first frame: the game's own place in its hand is not used again while floating. On every pick the tool
/// is hidden until it settles (at most MaxHide), then grows in quickly (ToolHidden). It can't be taken while hidden.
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
	private const float MaxHide = 2.5f;
	// the grow-in: long enough to see it pop up in front of you (0.15 s was too quick), with a small overshoot; it
	// can be taken while it grows
	private const float AppearTime = 0.4f;
	private const float AppearOvershoot = 1.2f;
	// a handle this near the fist: in the hand
	private const float FistReach = 0.04f;

	/// <summary>
	/// The tool is hidden (waiting to settle): it can't be taken. On every pick, kept places or not: the game's own
	/// summon effect plays over those first moments (build 18: shown at once with its kept places, the tool flashed
	/// bright, went and came back; the first pick of each tool, hidden until settled, didn't).
	/// </summary>
	private static bool ToolHidden => grabState == GrabState.Float && !pickSettled;

	private static void NewPickAppear()
	{
		still.Clear();
		pickSettled = false;
		pickAllKept = true;
		TraceStart();
		appearFrom = -1f;
	}

	private static string RelKey(Transform t) => HeldName + "/" + t.name;

	// the objects in the hand last frame
	private static readonly HashSet<System.IntPtr> inHand = new HashSet<System.IntPtr>();
	private static readonly HashSet<System.IntPtr> inHandNow = new HashSet<System.IntPtr>();

	/// <summary>
	/// GrabTick: is anything in the hand that wasn't last frame? The objects and the parts switched on in each: the
	/// game keeps every tool under one anchor in the hand (item_anc_L_01, build 24's trace) and only switches the
	/// tool's part on, so a tool switched straight from another kept the one before's name and place until the next
	/// name look (build 25: the can drawn at your hand on its first summon).
	/// </summary>
	private static bool NewInHand()
	{
		inHandNow.Clear();
		bool fresh = false;
		foreach (Transform t in grabObjs)
		{
			inHandNow.Add(t.Pointer);
			fresh |= !inHand.Contains(t.Pointer);
			for (int c = 0; c < t.childCount; c++)
			{
				Transform ch = t.GetChild(c);
				if (ch.gameObject.activeSelf && ch.GetComponent<Renderer>() is Renderer r && r.TryCast<ParticleSystemRenderer>() == null)
				{
					inHandNow.Add(ch.Pointer);
					fresh |= !inHand.Contains(ch.Pointer);
				}
			}
		}
		inHand.Clear();
		inHand.UnionWith(inHandNow);
		return fresh;
	}

	/// <summary>
	/// GrabTick, floating, for each carried object's place in the game's hand read this frame (p, r): counts how long
	/// it has been still, and until the pick settles gives the place kept for it (if any).
	/// </summary>
	private static void SettleRel(Transform t, bool loose, ref Vector3 p, ref Quaternion r)
	{
		if (pickSettled)
		{
			// settled: the kept places stay (the game's can differ from pick to pick)
			if (!loose && settledRel.TryGetValue(RelKey(t), out var k2))
			{
				p = k2.P;
				r = k2.R;
			}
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
		float off = InFist();
		// the game's equip (Tool.Equip: the take-out animation and its summon effect, Tool.IsEquippingTool) has to
		// be over: build 22 showed the can and shovel once still and in the fist (0.42 s), the game's equip then
		// still showed them, flashing; only the pickaxe's equip was over by then
		bool equipping = Equipping();
		// and a moment after it (the tool before's part is switched off and the new name read just after)
		all &= !equipping && Time.unscaledTime - equipEndedAt > 0.3f;
		// the rod (carried beside the hand): not before the game's take-out has left it still in the hand this pick
		// (LockTool, "settled in the hand - kept there"); build 24 showed the rod's second summon at 0.12 s with its
		// kept grip, during the take-out, and it didn't grow visibly
		foreach (Transform t in looseT)
		{
			if (t != null && locks.TryGetValue(t.Pointer, out ToolLock l) && !l.Locked)
			{
				all = false;
			}
		}
		// the rod's grip bone: not until the rod has settled in the game's hand (its place kept, FloatPlace); build 16
		// showed it after 0.2 s, before the rod settled, and it then jumped
		foreach (GrabRel g in grabRel.Values)
		{
			if (g.T != null && looseG.Contains(g.T) && !settledGrip.ContainsKey(grabKey))
			{
				all = false;
			}
		}
		if (all && age >= MinSettle && off < FistReach)
		{
			pickSettled = true;
			// kept: the places as the game holds them now (still), for objects that have none yet; kept ones stay
			bool had = pickAllKept;
			foreach (GrabRel g in grabRel.Values)
			{
				if (g.T != null && !g.T.WasCollected && !looseG.Contains(g.T) && still.TryGetValue(g.T.Pointer, out Still s) && !settledRel.ContainsKey(RelKey(g.T)))
				{
					settledRel[RelKey(g.T)] = (s.P, s.R);
				}
			}
			Plugin.L.LogInfo("Grab: " + HeldName + " settled in the game's hand after " + age.ToString("0.00") + " s, handle " + (off < 1f ? (off * 100f).ToString("0.0") + " cm from the fist" : "not checked") + (had ? " (its kept places are used)" : " - shown now"));
		}
		else if (age >= MaxHide)
		{
			pickSettled = true;
			Plugin.L.LogInfo("Grab: " + HeldName + " not settled in the game's hand after " + MaxHide + " s (equipping: " + equipping + ", still: " + all + ", handle " + (off * 100f).ToString("0.0") + " cm from the fist) - shown as it is");
		}
		if (pickSettled)
		{
			appearFrom = Time.unscaledTime;
		}
	}

	// The game is still equipping the tool (Tool.IsEquippingTool; false for what isn't a Tool).
	private static bool Equipping()
	{
		try
		{
			Mdl.Avatar.Tool t = Game.LocalPlayer?.Toolbox?.EquippedTool;
			return t != null && t.IsEquippingTool;
		}
		catch
		{
			return false;
		}
	}

	// How far the nearest handle is from the middle of the game hand's fist, with each object where the game holds it
	// now (still); 0 when the tool has no handles or the rod's grip is placed by FloatPlace.
	private static float InFist()
	{
		GripFrame g = Grip(itemHand);
		if (toolLines.Count == 0 || g == null || !g.Ok)
		{
			return Handles.ContainsKey(HeldName) && HeldName != "FishingRod" ? 9f : 0f;
		}
		Vector3 fist = g.G + g.F * fistAlongF + g.P * fistToPalm;
		float best = 9f;
		foreach (ToolLine l in toolLines)
		{
			if (looseG.Contains(l.Owner))
			{
				return 0f;
			}
			if (!still.TryGetValue(l.Owner.Pointer, out Still s) || !Alive(l.Part))
			{
				continue;
			}
			Vector3 sc = l.Owner.lossyScale;
			sc = new Vector3(Mathf.Abs(sc.x), Mathf.Abs(sc.y), Mathf.Abs(sc.z));
			Vector3[] pts = new Vector3[l.Def.Points.Length];
			for (int i = 0; i < pts.Length; i++)
			{
				pts[i] = s.P + s.R * Vector3.Scale(sc, l.Owner.InverseTransformPoint(l.Part.TransformPoint(l.Def.Points[i])));
			}
			Nearest(pts, fist, out _, out _, out float d2);
			best = Mathf.Min(best, Mathf.Sqrt(d2) - l.R);
		}
		return Mathf.Max(0f, best);
	}

	/// <summary>GrabTick, after the tool is placed: hidden while it settles, then grown in (scales put back after the frame).</summary>
	/// <summary>The tool's size now: 0.001 while hidden, growing to 1 (with a slight overshoot), else 1.</summary>
	private static float AppearFactor()
	{
		if (ToolHidden)
		{
			return 0.001f;
		}
		if (grabState == GrabState.Float && appearFrom >= 0f && Time.unscaledTime - appearFrom < AppearTime)
		{
			// ease-out with a slight overshoot (about 5 % bigger, then settling)
			float u = (Time.unscaledTime - appearFrom) / AppearTime - 1f;
			return Mathf.Max(0.001f, 1f + (AppearOvershoot + 1f) * u * u * u + AppearOvershoot * u * u);
		}
		return 1f;
	}

	private static void ApplyAppear()
	{
		if (grabState == GrabState.Float)
		{
			HideSilhouette();
		}
		if (ToolHidden)
		{
			HideCarried();
		}
		float f = AppearFactor();
		if (f == 1f)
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
