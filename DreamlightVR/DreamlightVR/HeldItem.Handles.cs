using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Holding a grabbed tool by its handles. The hand comes to the tool, never the other way round: a grab doesn't move
/// or turn the tool, the drawn hand snaps onto the nearest point of a handle instead (its grip point on the handle,
/// its grip line turned the least it must to lie along it; the roll round the handle is your wrist's). Either hand
/// holds a tool the same way, nothing is mirrored.
///  - The holding hand: the grip press takes the tool. While the grip stays held the tool stays where it is in the
///    world and the hand slides along the handle, following its curves; letting go locks the tool to the hand there
///    (it stays in the hand without holding the grip).
///  - The other hand: a grip press near a handle holds it with both hands while the grip is held. That hand snaps
///    onto its nearest handle point and the tool turns round the holding hand's point to aim at it; it stays aimed
///    when the second hand lets go. With the fishing rod the other hand takes the reel instead (ToolReel).
///  - Handing over: while holding with both hands, a new grip press by the holding hand gives the tool to the other
///    hand, which then slides (its grip is still held). The tool doesn't move.
/// The handles are centre lines in each mesh's (or bone's) own space, measured from the game's meshes
/// (.decomp/tools, sections.txt).
/// </summary>
internal static partial class HeldItem
{
	private sealed class HandleDef
	{
		// names the handle part in the log
		public string Name;
		// the drawn part (or bone) the points are in
		public string Part;
		// the handle's centre line, in the part's own space
		public Vector3[] Points;
		// the hand slides along it (else it holds it at the game's grip)
		public bool Slide;
	}

	private static HandleDef H(string name, string part, bool slide, params Vector3[] points) => new HandleDef { Name = name, Part = part, Points = points, Slide = slide };

	// key: the held item's name (HeldName)
	private static readonly Dictionary<string, HandleDef[]> Handles = new Dictionary<string, HandleDef[]>
	{
		// the shaft between the blade's collar (y 0.55) and the collar under the D-grip (y 1.30), straight at
		// x -0.0048, z -0.0031, 1.5-3 cm thick (ends kept half a fist from the collars); the D-grip's top bar at
		// y ~1.54, 0.2 m wide in x (its middle)
		["acc_gardeningShovel"] = new[]
		{
			H("shaft", "acc_gardeningShovel01", true, new Vector3(-0.0048f, 0.60f, -0.0031f), new Vector3(-0.0048f, 1.25f, -0.0031f)),
			H("dgrip", "acc_gardeningShovel01", true, new Vector3(-0.05f, 1.54f, -0.002f), new Vector3(0.05f, 1.54f, -0.002f))
		},
		// the arched 1.5 cm tube: its straight top (through the mesh's origin, where the game holds it), the back
		// part down to the knob at its foot (-0.05, -0.07, -0.14), the front part curving down into the body (join at
		// z 0.17), and the lower handle from the knob back to the body's bottom (rings measured at x -0.133 / -0.186)
		["acc_wateringcan"] = new[]
		{
			H("top", "WateringCan01", true, new Vector3(0.004f, -0.020f, -0.04f), new Vector3(-0.006f, 0f, 0.05f)),
			H("back", "WateringCan01", true, new Vector3(-0.0069f, -0.0358f, -0.08f), new Vector3(0.0008f, -0.0262f, -0.06f), new Vector3(0.004f, -0.020f, -0.04f)),
			H("front", "WateringCan01", true, new Vector3(-0.006f, 0f, 0.05f), new Vector3(-0.0179f, 0.0019f, 0.08f), new Vector3(-0.0319f, -0.0008f, 0.10f),
				new Vector3(-0.0452f, -0.0028f, 0.12f), new Vector3(-0.0643f, -0.0075f, 0.14f)),
			H("lower", "WateringCan01", true, new Vector3(-0.120f, -0.124f, -0.182f), new Vector3(-0.133f, -0.131f, -0.184f), new Vector3(-0.186f, -0.157f, -0.178f),
				new Vector3(-0.210f, -0.162f, -0.168f))
		},
		// the shaft, straight along z at x = y = 0, from the butt knob (z -0.04) to below the head (z 0.68)
		["acc_pickaxe"] = new[] { H("shaft", "acc_pickaxe", true, new Vector3(0f, 0f, -0.02f), new Vector3(0f, 0f, 0.6f)) },
		// the butt grip, from the handle bone (the mesh's origin) 0.2 m along its x; held at the game's grip
		["FishingRod"] = new[] { H("grip", "bn_rod_01", false, Vector3.zero, new Vector3(0.2f, 0f, 0f)) }
	};

	/// <summary>A rigid pose: x -> P + R * x.</summary>
	private struct Pose
	{
		public Vector3 P;
		public Quaternion R;

		public static readonly Pose Id = new Pose(Vector3.zero, Quaternion.identity);

		public Pose(Vector3 p, Quaternion r)
		{
			P = p;
			R = r;
		}

		public Pose(Transform t)
		{
			P = t.position;
			R = t.rotation;
		}

		public Vector3 Point(Vector3 x) => P + R * x;

		public static Pose operator *(Pose a, Pose b) => new Pose(a.P + a.R * b.P, a.R * b.R);

		public Pose Inverse()
		{
			Quaternion ir = Quaternion.Inverse(R);
			return new Pose(ir * -P, ir);
		}
	}

	// the handle lines in the tool's frame (the space of each object's GrabRel), built at each grab from floating
	private sealed class ToolLine
	{
		public string Name;
		public Vector3[] P;
	}

	private static readonly List<ToolLine> toolLines = new List<ToolLine>();

	// the tool's frame in the world: each carried object sits at toolX * its GrabRel
	private static Pose toolX = Pose.Id;
	// locked in the hand: the tool's frame and the drawn hand, relative to the holding controller
	private static Pose toolOnCtl = Pose.Id;
	private static Pose handOnCtl = Pose.Id;
	private static bool handLocked;
	// the holding hand's grip is held: the tool stays put, the hand slides along the handle
	private static bool sliding;
	// the holding hand's point on the handle (tool frame) and the part it holds
	private static Vector3 primaryAt;
	private static string primaryPart = "";
	// both hands on the tool (the other one's grip held)
	private static bool twoHanded;
	// after a hand over: the old holding hand's grip must be let go before it can hold the tool as the other hand
	private static bool otherNeedsRelease;
	// the other hand's place on the handle this frame (PlaceOtherHand puts it there)
	private static int otherSnapFrame = -1;
	private static Pose otherSnap;

	// the other hand's grip this near a handle holds it too
	private const float TwoHandReach = 0.15f;
	// the two hands' points nearer than this: no aiming
	private const float AimMin = 0.08f;

	private static global::DreamlightVR.Hand HandOf(VRRig rig, Transform c) => c == rig.MainHand ? global::DreamlightVR.Hand.Main : global::DreamlightVR.Hand.Off;

	// The handle lines in the tool's frame (from the parts as the objects carry them and their GrabRels).
	private static void BuildLines()
	{
		toolLines.Clear();
		if (!Handles.TryGetValue(HeldName, out HandleDef[] defs))
		{
			Plugin.L.LogInfo("Grab: " + HeldName + " has no handle known - the hand holds it where it takes it");
			return;
		}
		GripFrame grip = Grip(itemHand);
		foreach (HandleDef h in defs)
		{
			Vector3[] pts = PartInTool(h);
			if (pts == null || pts.Length < 2)
			{
				continue;
			}
			if (!h.Slide && grip != null && grip.Ok)
			{
				// held at the game's grip: the point of the line nearest the game hand's grip point (the tool frame is
				// the game's hand), keeping the line's direction
				Nearest(pts, grip.G, out Vector3 at, out Vector3 u, out _);
				pts = new[] { at - u * 0.001f, at + u * 0.001f };
			}
			toolLines.Add(new ToolLine { Name = h.Name, P = pts });
		}
		if (toolLines.Count == 0)
		{
			Plugin.L.LogInfo("Grab: " + HeldName + " - its handle parts weren't found; the hand holds it where it takes it");
		}
	}

	// A handle part's points in the tool's frame, or null when the part isn't carried.
	private static Vector3[] PartInTool(HandleDef h)
	{
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected)
			{
				continue;
			}
			foreach (Transform part in t.GetComponentsInChildren<Transform>(true))
			{
				if (part == null || part.name != h.Part)
				{
					continue;
				}
				Vector3 s = t.lossyScale;
				s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
				Vector3[] pts = new Vector3[h.Points.Length];
				for (int i = 0; i < pts.Length; i++)
				{
					pts[i] = g.P + g.R * Vector3.Scale(s, t.InverseTransformPoint(part.TransformPoint(h.Points[i])));
				}
				return pts;
			}
		}
		return null;
	}

	// The point of a polyline nearest p, the line's direction there and the squared distance.
	private static void Nearest(Vector3[] pts, Vector3 p, out Vector3 at, out Vector3 dir, out float dist2)
	{
		at = pts[0];
		dir = (pts[1] - pts[0]).normalized;
		dist2 = float.MaxValue;
		for (int i = 0; i + 1 < pts.Length; i++)
		{
			Vector3 a = pts[i];
			Vector3 u = pts[i + 1] - a;
			float len = u.magnitude;
			if (len < 1e-6f)
			{
				continue;
			}
			u /= len;
			Vector3 q = a + u * Mathf.Clamp(Vector3.Dot(p - a, u), 0f, len);
			float d = (q - p).sqrMagnitude;
			if (d < dist2)
			{
				dist2 = d;
				at = q;
				dir = u;
			}
		}
	}

	// The handle point nearest p (tool frame), over all parts. False: no handle known.
	private static bool NearestHandle(Vector3 p, out Vector3 at, out Vector3 dir, out string part)
	{
		at = dir = Vector3.zero;
		part = "";
		float best = float.MaxValue;
		foreach (ToolLine l in toolLines)
		{
			Nearest(l.P, p, out Vector3 q, out Vector3 u, out float d);
			if (d < best)
			{
				best = d;
				at = q;
				dir = u;
				part = l.Name;
			}
		}
		return best < float.MaxValue;
	}

	/// <summary>
	/// Where a hand bone goes to hold the tool (at frame x) at the handle point nearest its natural grip on its
	/// controller: from that natural pose (HandTarget, as drawn - mirrored or not), turned the least it must to lay
	/// its grip line along the handle, then moved so its grip point is on it. atX: the handle point (tool frame);
	/// natural: the natural grip point in the world. False: no handle known (the hand stays on its controller).
	/// </summary>
	private static bool SnapHand(Transform bone, Pose x, out Pose hand, out Vector3 atX, out string part, out Vector3 natural)
	{
		hand = Pose.Id;
		atX = natural = Vector3.zero;
		part = "";
		if (bone == null || !HandTarget(bone, out Vector3 p, out Quaternion r))
		{
			return false;
		}
		hand = new Pose(p, r);
		if (!GripIn(bone, out Vector3 gp, out Vector3 t))
		{
			natural = p;
			return false;
		}
		natural = p + r * gp;
		if (!NearestHandle(x.Inverse().Point(natural), out atX, out Vector3 uX, out part))
		{
			return false;
		}
		Vector3 q = x.Point(atX);
		Vector3 u = x.R * uX;
		Vector3 tw = r * t;
		Quaternion turn = Quaternion.FromToRotation(tw, Vector3.Dot(tw, u) < 0f ? -u : u);
		Quaternion r2 = turn * r;
		hand = new Pose(q - r2 * gp, r2);
		return true;
	}

	/// <summary>TryGrab from floating: the tool stays where it floats (frame x); the hand slides while the grip is held.</summary>
	private static void StartHold(Pose x)
	{
		toolX = x;
		BuildLines();
		sliding = true;
		handLocked = false;
		twoHanded = false;
		otherNeedsRelease = false;
		primaryPart = "";
	}

	/// <summary>
	/// GrabTick, held: the tool's frame this frame and the holding hand's pose (false = the hand stays on its
	/// controller). Handles sliding, the second hand and handing over.
	/// </summary>
	private static bool HoldTick(VRRig rig, out Pose x, out Pose hand)
	{
		hand = Pose.Id;
		Transform c = heldLeft ? rig.LeftHand : rig.RightHand;
		Transform o = heldLeft ? rig.RightHand : rig.LeftHand;
		x = toolX;
		if (c == null || o == null)
		{
			return false;
		}
		Pose ctl = new Pose(c);
		global::DreamlightVR.Hand hc = HandOf(rig, c);
		global::DreamlightVR.Hand ho = HandOf(rig, o);
		bool calibrating = ItemCalibration.Active;
		if (sliding && !Controls.Held(hc, Btn.Grip))
		{
			// let go: the tool locks to the hand where it holds it
			sliding = false;
			Lock(rig, c);
		}
		else if (!sliding && Controls.Pressed(hc, Btn.Grip) && !calibrating)
		{
			if (twoHanded)
			{
				HandOver(rig);
				return HoldTick(rig, out x, out hand);
			}
			sliding = true;
		}
		if (!sliding && handLocked)
		{
			toolX = ctl * toolOnCtl;
		}
		// the other hand
		if (!Controls.Held(ho, Btn.Grip))
		{
			otherNeedsRelease = false;
		}
		if (twoHanded && !Controls.Held(ho, Btn.Grip))
		{
			twoHanded = false;
			Plugin.L.LogInfo("Grab: " + HeldName + " - back to one hand");
		}
		else if (!twoHanded && !otherNeedsRelease && Controls.Pressed(ho, Btn.Grip) && !calibrating)
		{
			bool rodHeld = HeldName == "FishingRod";
			if (rodHeld)
			{
				ToolReel.TryTake(o, !heldLeft, o == rig.MainHand);
			}
			else if (SnapHand(OtherHandBone, toolX, out _, out _, out string part2, out Vector3 nat2) && (nat2 - toolX.Point(NearestPoint(toolX.Inverse().Point(nat2)))).magnitude < TwoHandReach)
			{
				twoHanded = true;
				Controls.Haptic(ho, 0.5f, 0.06f);
				Plugin.L.LogInfo("Grab: " + HeldName + " in both hands (other hand on its " + part2 + ")");
			}
		}
		// the holding hand: sliding along the handle, or where it locked
		bool placed;
		if (sliding)
		{
			placed = SnapHand(itemHand, toolX, out hand, out primaryAt, out string part, out _);
			if (placed && part != primaryPart)
			{
				primaryPart = part;
				Controls.Haptic(hc, 0.2f, 0.03f);
			}
		}
		else
		{
			placed = handLocked;
			hand = ctl * handOnCtl;
		}
		if (twoHanded && SnapHand(OtherHandBone, toolX, out _, out Vector3 at2, out _, out Vector3 want))
		{
			// the tool turns round the holding hand's handle point to aim the second hand's point at its grip
			Vector3 pivot = toolX.Point(primaryAt);
			Vector3 cur = toolX.Point(at2) - pivot;
			Vector3 aim = want - pivot;
			if (cur.magnitude > AimMin && aim.magnitude > AimMin)
			{
				Quaternion turn = Quaternion.FromToRotation(cur, aim);
				toolX = new Pose(pivot + turn * (toolX.P - pivot), turn * toolX.R);
				if (!sliding)
				{
					// stays aimed after the second hand lets go
					toolOnCtl = ctl.Inverse() * toolX;
				}
			}
			if (SnapHand(OtherHandBone, toolX, out Pose h2, out _, out _, out _))
			{
				otherSnap = h2;
				otherSnapFrame = Time.frameCount;
			}
		}
		x = toolX;
		return placed;
	}

	private static Vector3 NearestPoint(Vector3 pX)
	{
		NearestHandle(pX, out Vector3 at, out _, out _);
		return at;
	}

	// The tool and the hand where they are now, fixed to the holding controller from here on.
	private static void Lock(VRRig rig, Transform c)
	{
		Pose ctl = new Pose(c);
		Pose inv = ctl.Inverse();
		toolOnCtl = inv * toolX;
		handLocked = SnapHand(itemHand, toolX, out Pose hand, out primaryAt, out _, out _);
		handOnCtl = handLocked ? inv * hand : Pose.Id;
		Plugin.L.LogInfo("Grab: " + HeldName + " locked in the hand" + (primaryPart.Length > 0 ? " on its " + primaryPart : ""));
	}

	// Both hands on the tool and the holding hand pressed its grip again: the other hand takes it (and slides, its
	// grip being held); the tool stays where it is.
	private static void HandOver(VRRig rig)
	{
		bool left = !heldLeft;
		string side = left ? "Left" : "Right";
		if (Plugin.ToolsHand.Value != side)
		{
			Plugin.ToolsHand.Value = side;
		}
		heldLeft = left;
		twoHanded = false;
		otherNeedsRelease = true;
		sliding = true;
		handLocked = false;
		primaryPart = "";
		GrabVersion++;
		Transform c = left ? rig.LeftHand : rig.RightHand;
		if (c != null)
		{
			Controls.Haptic(HandOf(rig, c), 0.6f, 0.08f);
		}
		Plugin.L.LogInfo("Grab: " + HeldName + " handed over to your " + side.ToLowerInvariant() + " hand");
	}

	/// <summary>PlaceOtherHand: the other hand on the tool's handle this frame (holding it with both hands).</summary>
	private static bool OtherHandOnTool(out Vector3 p, out Quaternion r)
	{
		p = otherSnap.P;
		r = otherSnap.R;
		return twoHanded && otherSnapFrame == Time.frameCount && grabState == GrabState.Held && Grabbing;
	}
}
