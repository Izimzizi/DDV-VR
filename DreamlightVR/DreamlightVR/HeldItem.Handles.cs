using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Holding a grabbed tool by its handles. The hand comes to the tool, never the other way round: taking it doesn't
/// move or turn the tool, the drawn hand goes onto the nearest point of a handle (its grip point on the handle, its
/// grip line turned the least it must to lie along it; the roll round the handle is your wrist's). Either hand holds
/// a tool the same way, nothing is mirrored.
///  - A hand holds the tool only while its grip is held. Let go with no other hand holding it and the tool floats back
///    to its spot in front of you, where it appeared.
///  - A free hand near a handle (not gripping) rests on it and slides along it as you move, fingers half closed round
///    it. Gripping there takes the tool at that spot.
///  - The first hand holding it holds it firm (the tool moves with it). A second hand gripping at the same time is the
///    support hand: it slides along the handle while gripping, and the tool turns round the first hand's point to aim
///    at it (it stays aimed when the support hand lets go). If the first hand lets go while the support hand still
///    holds, the support hand becomes the holding hand where it is; the tool doesn't move. With the fishing rod the
///    other hand takes the reel instead (ToolReel).
///  - The fingers of a hand on a handle curl round it (Fingers.cs: HandleFor).
/// The handles are centre lines in each mesh's (or bone's) own space, with their radius, measured from the game's
/// meshes (.decomp/tools, sections.txt).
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
		// the handle's radius (metres, in the part's scale)
		public float Radius;
	}

	private static HandleDef H(string name, string part, bool slide, float radius, params Vector3[] points) => new HandleDef { Name = name, Part = part, Points = points, Slide = slide, Radius = radius };

	// key: the held item's name (HeldName)
	private static readonly Dictionary<string, HandleDef[]> Handles = new Dictionary<string, HandleDef[]>
	{
		// the shaft between the blade's collar (y 0.55) and the collar under the D-grip (y 1.30), straight at
		// x -0.0048, z -0.0031, radius 1.5 cm at the blade to 2.3 cm at the top (ends kept half a fist from the
		// collars); the D-grip's top bar at y ~1.54, 0.2 m wide in x (its middle, about 2.2 cm round)
		["acc_gardeningShovel"] = new[]
		{
			H("shaft", "acc_gardeningShovel01", true, 0.019f, new Vector3(-0.0048f, 0.60f, -0.0031f), new Vector3(-0.0048f, 1.25f, -0.0031f)),
			H("dgrip", "acc_gardeningShovel01", true, 0.022f, new Vector3(-0.05f, 1.54f, -0.002f), new Vector3(0.05f, 1.54f, -0.002f))
		},
		// the arched tube (radius 1.5 cm): its straight top (through the mesh's origin, where the game holds it), the
		// back part down to the knob at its foot (-0.05, -0.07, -0.14), the front part curving down into the body
		// (join at z 0.17), and the lower handle from the knob back to the body's bottom (rings at x -0.133 / -0.186)
		["acc_wateringcan"] = new[]
		{
			H("top", "WateringCan01", true, 0.0155f, new Vector3(0.004f, -0.020f, -0.04f), new Vector3(-0.006f, 0f, 0.05f)),
			H("back", "WateringCan01", true, 0.0155f, new Vector3(-0.0069f, -0.0358f, -0.08f), new Vector3(0.0008f, -0.0262f, -0.06f), new Vector3(0.004f, -0.020f, -0.04f)),
			H("front", "WateringCan01", true, 0.016f, new Vector3(-0.006f, 0f, 0.05f), new Vector3(-0.0179f, 0.0019f, 0.08f), new Vector3(-0.0319f, -0.0008f, 0.10f),
				new Vector3(-0.0452f, -0.0028f, 0.12f), new Vector3(-0.0643f, -0.0075f, 0.14f)),
			H("lower", "WateringCan01", true, 0.015f, new Vector3(-0.120f, -0.124f, -0.182f), new Vector3(-0.133f, -0.131f, -0.184f), new Vector3(-0.186f, -0.157f, -0.178f),
				new Vector3(-0.210f, -0.162f, -0.168f))
		},
		// the shaft, straight along z at x = y = 0 (radius 2.5-2.8 cm), from the butt knob (z -0.04) to below the head
		["acc_pickaxe"] = new[] { H("shaft", "acc_pickaxe", true, 0.026f, new Vector3(0f, 0f, -0.02f), new Vector3(0f, 0f, 0.6f)) },
		// the butt grip, from the handle bone (the mesh's origin) 0.2 m along its x (radius 1.3-3.3 cm); held at the
		// game's grip
		["FishingRod"] = new[] { H("grip", "bn_rod_01", false, 0.02f, Vector3.zero, new Vector3(0.2f, 0f, 0f)) }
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

	// the handle lines in the tool's frame (the space of each object's GrabRel), built for each tool picked
	private sealed class ToolLine
	{
		public string Name;
		public Vector3[] P;
		public float R;
	}

	private static readonly List<ToolLine> toolLines = new List<ToolLine>();
	private static int linesFor = -1;
	private static int linesTriedFrame = -100;
	// bumped when a tool is picked (the lines are built again)
	private static int pickCount;

	// the tool's frame in the world: each carried object sits at toolX * its GrabRel
	private static Pose toolX = Pose.Id;
	// held: the tool's frame and the drawn holding hand, relative to the holding controller
	private static Pose toolOnCtl = Pose.Id;
	private static Pose handOnCtl = Pose.Id;
	private static bool handOnHandle;
	// the holding hand's point on the handle (tool frame), its part
	private static Vector3 primaryAt;
	private static string primaryPart = "";
	// the other hand holds too (its grip held)
	private static bool twoHanded;

	// a hand this near a handle rests on it (not gripping), and can take it (gripping)
	private const float HoverReach = 0.08f;
	private const float TakeReach = 0.12f;
	// the two hands' points nearer than this: no aiming
	private const float AimMin = 0.08f;
	// the fingers stop this far out from a handle's surface (skin)
	private const float Skin = 0.005f;

	// Each hand bone's place this frame: on a handle (holding or resting), and the handle there for the fingers.
	private sealed class HandOn
	{
		public int Frame = -1;
		public Pose Hand;
		public bool Snapped;
		public bool HasHandle;
		public Vector3 At;
		public Vector3 Dir;
		public float Radius;
		public float Close;
	}

	// [0] = the item hand (holds the tool), [1] = the other hand
	private static readonly HandOn[] handOn = { new HandOn(), new HandOn() };

	private static global::DreamlightVR.Hand HandOf(VRRig rig, Transform c) => c == rig.MainHand ? global::DreamlightVR.Hand.Main : global::DreamlightVR.Hand.Off;

	/// <summary>The tool was picked (it floats): its handle lines are built again.</summary>
	private static void NewPick()
	{
		pickCount++;
		twoHanded = false;
		handOnHandle = false;
		primaryPart = "";
	}

	// The handle lines in the tool's frame (from the parts as the objects carry them and their GrabRels).
	private static void BuildLines()
	{
		if (linesFor == pickCount && (toolLines.Count > 0 || Time.frameCount - linesTriedFrame < 30))
		{
			return;
		}
		linesFor = pickCount;
		linesTriedFrame = Time.frameCount;
		toolLines.Clear();
		if (!Handles.TryGetValue(HeldName, out HandleDef[] defs) || grabRel.Count == 0)
		{
			return;
		}
		GripFrame grip = Grip(itemHand);
		foreach (HandleDef h in defs)
		{
			Vector3[] pts = PartInTool(h, out float scale);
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
			toolLines.Add(new ToolLine { Name = h.Name, P = pts, R = h.Radius * scale });
		}
		Plugin.L.LogInfo("Grab: " + HeldName + " - " + toolLines.Count + " of " + defs.Length + " handle parts found");
	}

	// A handle part's points in the tool's frame (and the part's scale), or null when the part isn't carried.
	private static Vector3[] PartInTool(HandleDef h, out float scale)
	{
		scale = 1f;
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
				Vector3 ps = part.lossyScale;
				scale = (Mathf.Abs(ps.x) + Mathf.Abs(ps.y) + Mathf.Abs(ps.z)) / 3f;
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
	private static bool NearestHandle(Vector3 p, out Vector3 at, out Vector3 dir, out ToolLine line)
	{
		at = dir = Vector3.zero;
		line = null;
		float best = float.MaxValue;
		foreach (ToolLine l in toolLines)
		{
			Nearest(l.P, p, out Vector3 q, out Vector3 u, out float d);
			if (d < best)
			{
				best = d;
				at = q;
				dir = u;
				line = l;
			}
		}
		return line != null;
	}

	/// <summary>
	/// Where a hand bone goes to hold the tool (at frame x) at the handle point nearest its natural grip on its
	/// controller: from that natural pose (HandTarget, as drawn - mirrored or not), turned the least it must to lay
	/// its grip line along the handle, then moved so its grip point is on it. dist: from the natural grip point to
	/// the handle. False: no handle known (the hand stays on its controller).
	/// </summary>
	private static bool SnapHand(Transform bone, Pose x, HandOn on, out Vector3 atX, out ToolLine line, out float dist)
	{
		atX = Vector3.zero;
		line = null;
		dist = float.MaxValue;
		if (bone == null || !HandTarget(bone, out Vector3 p, out Quaternion r) || !GripIn(bone, out Vector3 gp, out Vector3 t))
		{
			return false;
		}
		Vector3 natural = p + r * gp;
		if (!NearestHandle(x.Inverse().Point(natural), out atX, out Vector3 uX, out line))
		{
			return false;
		}
		Vector3 q = x.Point(atX);
		Vector3 u = x.R * uX;
		dist = (q - natural).magnitude;
		Vector3 tw = r * t;
		Quaternion turn = Quaternion.FromToRotation(tw, Vector3.Dot(tw, u) < 0f ? -u : u);
		Quaternion r2 = turn * r;
		on.Hand = new Pose(q - r2 * gp, r2);
		on.At = q;
		on.Dir = u;
		on.Radius = line.R;
		return true;
	}

	/// <summary>
	/// GrabTick, before the tool is placed: who takes, holds and lets go of the tool this frame (both hands). Floating
	/// tools are taken here too.
	/// </summary>
	private static void HandsTick(VRRig rig)
	{
		BuildLines();
		if (ItemCalibration.Active)
		{
			return;
		}
		if (grabState == GrabState.Held)
		{
			Transform c = heldLeft ? rig.LeftHand : rig.RightHand;
			Transform o = heldLeft ? rig.RightHand : rig.LeftHand;
			if (c == null || o == null)
			{
				return;
			}
			global::DreamlightVR.Hand ho = HandOf(rig, o);
			if (twoHanded && !Controls.Held(ho, Btn.Grip))
			{
				twoHanded = false;
				Plugin.L.LogInfo("Grab: " + HeldName + " - back to one hand");
			}
			if (!Controls.Held(HandOf(rig, c), Btn.Grip))
			{
				if (twoHanded)
				{
					// the support hand holds on: it becomes the holding hand where it is
					Take(rig, !heldLeft, "the other hand holds it now");
				}
				else
				{
					// let go: back to floating where it appeared
					grabState = GrabState.Float;
					twoHanded = false;
					handOnHandle = false;
					GrabVersion++;
					Plugin.L.LogInfo("Grab: " + HeldName + " let go - floats back in front of you");
				}
				return;
			}
			if (!twoHanded && Controls.Pressed(ho, Btn.Grip))
			{
				if (HeldName == "FishingRod")
				{
					ToolReel.TryTake(o, !heldLeft, o == rig.MainHand);
				}
				else if (CanTake(OtherHandBone, o))
				{
					twoHanded = true;
					Controls.Haptic(ho, 0.5f, 0.06f);
					Plugin.L.LogInfo("Grab: " + HeldName + " in both hands");
				}
			}
			return;
		}
		if (grabState != GrabState.Float)
		{
			return;
		}
		foreach (bool left in new[] { true, false })
		{
			Transform c = left ? rig.LeftHand : rig.RightHand;
			if (c == null || !Controls.Pressed(HandOf(rig, c), Btn.Grip))
			{
				continue;
			}
			Transform bone = BoneOn(left);
			if (CanTake(bone, c))
			{
				Take(rig, left, "taken");
				return;
			}
		}
	}

	// The hand on controller c (bone) is near enough to take the tool: near a handle, or (no handle known) near the tool.
	private static bool CanTake(Transform bone, Transform c)
	{
		if (toolLines.Count == 0)
		{
			return Near(c.position);
		}
		return SnapHand(bone, toolX, handOn[1], out _, out _, out float d) && d < TakeReach;
	}

	// The hand on that side takes the tool where it is (from floating, or from the other hand); the tool doesn't move.
	private static void Take(VRRig rig, bool left, string why)
	{
		string side = left ? "Left" : "Right";
		if (Plugin.ToolsHand.Value != side)
		{
			Plugin.ToolsHand.Value = side;
		}
		heldLeft = left;
		grabState = GrabState.Held;
		twoHanded = false;
		GrabVersion++;
		Transform c = left ? rig.LeftHand : rig.RightHand;
		Pose inv = new Pose(c).Inverse();
		toolOnCtl = inv * toolX;
		HandOn on = handOn[0];
		handOnHandle = SnapHand(itemHand, toolX, on, out primaryAt, out ToolLine line, out _);
		handOnCtl = handOnHandle ? inv * on.Hand : Pose.Id;
		primaryPart = line != null ? line.Name : "";
		Controls.Haptic(HandOf(rig, c), 0.6f, 0.08f);
		Plugin.L.LogInfo("Grab: " + HeldName + " " + why + " - your " + side.ToLowerInvariant() + " hand" + (primaryPart.Length > 0 ? " on its " + primaryPart : ""));
	}

	/// <summary>GrabTick, held: the tool's frame this frame (it moves with the holding hand; aimed at the support hand).</summary>
	private static Pose HeldFrame(VRRig rig)
	{
		Transform c = heldLeft ? rig.LeftHand : rig.RightHand;
		if (c == null)
		{
			return toolX;
		}
		Pose ctl = new Pose(c);
		toolX = ctl * toolOnCtl;
		if (twoHanded && handOnHandle && SnapHand(OtherHandBone, toolX, handOn[1], out Vector3 at2, out _, out _))
		{
			// the tool turns round the holding hand's handle point to aim the support hand's point at its grip
			Vector3 pivot = toolX.Point(primaryAt);
			Vector3 cur = toolX.Point(at2) - pivot;
			Vector3 want = handOn[1].Hand.Point(Vector3.zero);
			if (GripIn(OtherHandBone, out Vector3 gp, out _) && HandTarget(OtherHandBone, out Vector3 p2, out Quaternion r2))
			{
				want = p2 + r2 * gp;
			}
			Vector3 aim = want - pivot;
			if (cur.magnitude > AimMin && aim.magnitude > AimMin)
			{
				Quaternion turn = Quaternion.FromToRotation(cur, aim);
				toolX = new Pose(pivot + turn * (toolX.P - pivot), turn * toolX.R);
				// stays aimed after the support hand lets go
				toolOnCtl = ctl.Inverse() * toolX;
			}
		}
		return toolX;
	}

	/// <summary>
	/// GrabTick, after the tool's frame is set: where each hand goes this frame - the holding hand where it took the
	/// tool, the support hand sliding on the handle, a free hand near a handle resting on it - and its handle for the
	/// fingers.
	/// </summary>
	private static void PlaceHandsOnTool(VRRig rig)
	{
		int f = Time.frameCount;
		HandOn item = handOn[0];
		HandOn other = handOn[1];
		item.Snapped = item.HasHandle = false;
		other.Snapped = other.HasHandle = false;
		item.Frame = other.Frame = f;
		if (toolLines.Count == 0 || ItemCalibration.Active)
		{
			return;
		}
		if (grabState == GrabState.Held)
		{
			Transform c = heldLeft ? rig.LeftHand : rig.RightHand;
			if (c != null && handOnHandle)
			{
				item.Hand = new Pose(c) * handOnCtl;
				item.At = toolX.Point(primaryAt);
				NearestHandle(primaryAt, out _, out Vector3 u, out ToolLine line);
				item.Dir = toolX.R * u;
				item.Radius = line != null ? line.R : 0.02f;
				item.Snapped = item.HasHandle = true;
				item.Close = 1f;
			}
		}
		else
		{
			Rest(itemHand, item);
		}
		if (grabState == GrabState.Held && twoHanded)
		{
			if (SnapHand(OtherHandBone, toolX, other, out _, out _, out _))
			{
				other.Snapped = other.HasHandle = true;
				other.Close = 1f;
			}
		}
		else if (ToolReel.Hand == null)
		{
			Rest(OtherHandBone, other);
		}
	}

	// A free hand near a handle rests on it (and slides along it), fingers half closed.
	private static void Rest(Transform bone, HandOn on)
	{
		if (SnapHand(bone, toolX, on, out _, out _, out float d) && d < HoverReach)
		{
			on.Snapped = on.HasHandle = true;
			on.Close = 0.5f;
		}
	}

	/// <summary>PlaceOtherHand: the other hand on the tool's handle this frame (support or resting).</summary>
	private static bool OtherHandOnTool(out Vector3 p, out Quaternion r)
	{
		HandOn on = handOn[1];
		p = on.Hand.P;
		r = on.Hand.R;
		return on.Snapped && on.Frame == Time.frameCount && Grabbing && grabState != GrabState.None;
	}

	/// <summary>
	/// Fingers: the handle a hand bone closes round this frame - a point on its centre line, its direction, its radius
	/// (with skin) - and how far to close (1 = holding, 0.5 = resting on it). False: no handle at that hand.
	/// </summary>
	internal static bool HandleFor(Transform bone, out Vector3 at, out Vector3 dir, out float radius, out float close)
	{
		at = dir = Vector3.zero;
		radius = close = 0f;
		if (bone == null || !Grabbing || grabState == GrabState.None)
		{
			return false;
		}
		HandOn on = null;
		if (itemHand != null && bone.Pointer == itemHand.Pointer)
		{
			on = handOn[0];
		}
		else
		{
			Transform other = OtherHandBone;
			if (other != null && bone.Pointer == other.Pointer)
			{
				on = handOn[1];
			}
		}
		if (on == null || !on.HasHandle || Time.frameCount - on.Frame > 1)
		{
			return false;
		}
		at = on.At;
		dir = on.Dir;
		if (Mirrored(bone))
		{
			// the bones of a hand drawn mirrored are the mirror image of what is drawn (across the plane through the
			// bone square to its thumb side): the handle goes into their space the same way
			Vector3 n = HandleAxis(bone).normalized;
			at -= 2f * Vector3.Dot(at - bone.position, n) * n;
			dir -= 2f * Vector3.Dot(dir, n) * n;
		}
		radius = on.Radius + Skin;
		close = on.Close;
		return true;
	}
}
