using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Holding a grabbed tool by its handles. The hand comes to the tool, never the other way round: taking it doesn't
/// move or turn the tool. The drawn hand closes on the handle point nearest its fist and stays on that point until
/// it lets go (no sliding: let go and take it again somewhere else). On the handle its fist's line lies along the
/// handle (which way round is set when it takes it and never flips); the only freedom left is the roll round the
/// handle, which is your wrist's. Either hand holds a tool the same way, nothing is mirrored (except the fishing rod
/// in the right hand, whose reel goes to the other side: HeldItem.Rod.cs).
///  - A hand holds the tool only while its grip is held. Let go with no other hand holding it and the tool floats back
///    to its spot in front of you, where it appeared.
///  - The first hand holding it holds it firm (the tool moves with it). A second hand gripping near a handle holds it
///    too, at its own point: the tool turns round the first hand's point to aim at it (and stays aimed when it lets
///    go). If the first hand lets go while the second still holds, the second holds it alone where it is; the tool
///    doesn't move. With the fishing rod the other hand takes the reel's crank instead (ToolReel, PlaceOtherHand).
///  - The middle of the fist is where the game's own hold of the tool puts the handle in the hand (measured on each
///    pick, in the hand's grip frame), so the drawn fist closes round the handle and not next to it.
///  - The drawn hands are FullBody's: each hand's move onto the handle this frame is handed to it (ClonePose).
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
		// the handle's radius (metres, in the part's scale)
		public float Radius;
	}

	private static HandleDef H(string name, string part, float radius, params Vector3[] points) => new HandleDef { Name = name, Part = part, Points = points, Radius = radius };

	// key: the held item's name (HeldName)
	// Each tool's centre of mass, in a part's own space: the surface-area weighted centroid of its exported mesh
	// (.decomp/tools, area_centroid: every triangle's centre weighted by its area). The watering can's is its body
	// shell only (z < 0.22, before the spout; away from the handle tube), which lies on the can's own axis below the
	// top handle, so it hangs upright from it. The rod's mesh is in mesh space: bn_rod_01's bind pose takes mesh
	// (x, y, z) to (x, -z, y).
	private static readonly Dictionary<string, HandleDef> ToolCom = new Dictionary<string, HandleDef>
	{
		["acc_pickaxe"] = H("com", "acc_pickaxe", 0f, new Vector3(-0.024f, 0f, 0.475f)),
		["acc_gardeningShovel"] = H("com", "acc_gardeningShovel01", 0f, new Vector3(-0.003f, 0.709f, 0.004f)),
		["acc_wateringcan"] = H("com", "WateringCan01", 0f, new Vector3(-0.286f, -0.154f, 0.034f)),
		["FishingRod"] = H("com", "bn_rod_01", 0f, new Vector3(-0.579f, -0.041f, -0.013f))
	};

	// Each tool's mirror plane (the plane its mesh is mirror-symmetric about), in a part's own space: a point on it and
	// that point plus the plane's normal. Found by reflecting the exported mesh's vertices (.decomp/tools) across
	// planes and keeping the one with the smallest mean distance from each reflected vertex to the nearest vertex:
	//  - pickaxe: normal y, through y 0.001 (mean 2.2 mm; x scored 9.4 mm, z 41 mm)
	//  - shovel: normal x, through x -0.004 (mean 3.4 mm; z 7.6 mm, y 45 mm)
	//  - watering can: normal (-0.457, 0.860, -0.225), 0.010 m on its negative side (mean 3.6 mm): the plane through
	//    its top handle, its body's axis and its spout
	// A tool floating for a left tools hand is the mirror image of its right-hand place (HeldItem.FloatEdit.cs).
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

	private static readonly Dictionary<string, HandleDef[]> Handles =new Dictionary<string, HandleDef[]>
	{
		// the shaft between the blade's collar (y 0.55) and the collar under the D-grip (y 1.30), straight at
		// x -0.0048, z -0.0031, radius 1.5 cm at the blade to 2.3 cm at the top (ends kept half a fist from the
		// collars); the D-grip's top bar at y ~1.54, 0.2 m wide in x (its middle, about 2.2 cm round)
		["acc_gardeningShovel"] = new[]
		{
			H("shaft", "acc_gardeningShovel01", 0.019f, new Vector3(-0.0048f, 0.60f, -0.0031f), new Vector3(-0.0048f, 1.25f, -0.0031f)),
			H("dgrip", "acc_gardeningShovel01", 0.022f, new Vector3(-0.05f, 1.54f, -0.002f), new Vector3(0.05f, 1.54f, -0.002f))
		},
		// the arched tube (radius 1.5 cm): its straight top (through the mesh's origin, where the game holds it), the
		// back part down to the knob at its foot (-0.05, -0.07, -0.14), the front part curving down into the body
		// (join at z 0.17), and the lower handle from the knob back to the body's bottom (rings at x -0.133 / -0.186)
		["acc_wateringcan"] = new[]
		{
			H("top", "WateringCan01", 0.0155f, new Vector3(0.004f, -0.020f, -0.04f), new Vector3(-0.006f, 0f, 0.05f)),
			H("back", "WateringCan01", 0.0155f, new Vector3(-0.0069f, -0.0358f, -0.08f), new Vector3(0.0008f, -0.0262f, -0.06f), new Vector3(0.004f, -0.020f, -0.04f)),
			H("front", "WateringCan01", 0.016f, new Vector3(-0.006f, 0f, 0.05f), new Vector3(-0.0179f, 0.0019f, 0.08f), new Vector3(-0.0319f, -0.0008f, 0.10f),
				new Vector3(-0.0452f, -0.0028f, 0.12f), new Vector3(-0.0643f, -0.0075f, 0.14f)),
			H("lower", "WateringCan01", 0.015f, new Vector3(-0.120f, -0.124f, -0.182f), new Vector3(-0.133f, -0.131f, -0.184f), new Vector3(-0.186f, -0.157f, -0.178f),
				new Vector3(-0.210f, -0.162f, -0.168f))
		},
		// the shaft, straight along z at x = y = 0 (radius 2.5-2.8 cm), from the butt knob (z -0.04) to below the head
		["acc_pickaxe"] = new[] { H("shaft", "acc_pickaxe", 0.026f, new Vector3(0f, 0f, -0.02f), new Vector3(0f, 0f, 0.6f)) },
		// the rod's thin grip between the reel seat (mesh x -0.06) and the butt knob (x 0.12), on the rod's axis (y = z =
		// 0, radius 1.3 cm; FishingRod_lod0 sliced, its bind pose on bn_rod_01 keeps x). The game holds it at x ~0.
		["FishingRod"] = new[] { H("grip", "bn_rod_01", 0.013f, new Vector3(-0.04f, 0f, 0f), new Vector3(0.10f, 0f, 0f)) }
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
		public HandleDef Def;
		public Transform Owner;
		public Transform Part;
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
	// held: the tool's frame relative to the holding controller
	private static Pose toolOnCtl = Pose.Id;
	// the tool easing into the holding hand (Resnap): from this frame relative to the controller, 0..1
	private static Pose blendFrom = Pose.Id;
	private static float blendT = 1f;
	private const float BlendTime = 0.15f;

	// Where a hand holds the tool, set when it takes it: its point on a handle's centre line and the way its fist's
	// line (thumb side) points along the handle there, in the tool's frame.
	private sealed class Hold
	{
		public bool On;
		public Vector3 AtX;
		public Vector3 DirX;
		public float R;
		public string Part = "";

		public void Set(Hold h)
		{
			On = h.On;
			AtX = h.AtX;
			DirX = h.DirX;
			R = h.R;
			Part = h.Part;
		}
	}

	// [0] = the holding hand (the item hand), [1] = the second hand holding it
	private static readonly Hold[] holds = { new Hold(), new Hold() };
	private static readonly Hold tryHold = new Hold();
	// FloatTools off: when the tool was picked, and how long it is left to settle in the game's hand first
	private static float pickTime;
	private const float SettleTime = 0.5f;

	private static bool TwoHanded => holds[1].On;

	// the middle of the fist from the grip point G, in the hand's grip frame: along the knuckles and towards the palm.
	// Where the game's own hold puts the handle, from the holds logged once the tools sat in the game's hand (pickaxe
	// +1.1 / -1.1 cm, shovel +2.1 / -1.5, watering can 0.0 / -1.7). Measured on every pick it was wrong whenever the
	// tool was still being taken out (a second pick: -1.5 / -1.3, the can 36 cm off, the rod beyond 4 cm).
	private const float fistAlongF = 0.011f;
	private const float fistToPalm = -0.014f;

	// a hand's fist this near a handle takes it
	private const float TakeReach = 0.12f;
	// the two hands' points nearer than this: no aiming
	private const float AimMin = 0.08f;
	// the fingers stop this far out from a handle's surface (skin)
	private const float Skin = 0.005f;
	// the reel's crank knob: its radius for the fingers
	private const float KnobRadius = 0.01f;

	// Each hand bone's place this frame: on a handle, and the handle there for the fingers.
	private sealed class HandOn
	{
		public int Frame = -1;
		// the bone's pose on the handle
		public Pose Hand;
		// the move from the hand's own place on its controller to there (world): FullBody's drawn hand takes it too
		public Pose Delta;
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
		pickTime = Time.unscaledTime;
		// a new pick: the tools hand is the setting's again
		toolsSideNow = null;
		holds[0].On = holds[1].On = false;
		blendT = 1f;
	}

	// The handle lines in the tool's frame, from the parts as the objects carry them and their GrabRels. The parts are
	// found once per pick; the points are worked out again every frame (while floating each GrabRel is read again
	// from the game's hand, and a tool taken out again can still be moving into that hand for a while).
	private static void BuildLines()
	{
		if (linesFor != pickCount || (toolLines.Count == 0 && Time.frameCount - linesTriedFrame >= 30))
		{
			linesFor = pickCount;
			linesTriedFrame = Time.frameCount;
			toolLines.Clear();
			comLine = null;
			if (ToolCom.TryGetValue(HeldName, out HandleDef cd) && FindPart(cd, out Transform co, out Transform cp))
			{
				comLine = new ToolLine { Name = cd.Name, Def = cd, Owner = co, Part = cp, P = new Vector3[1] };
			}
			mirrorLine = null;
			if (ToolMirror.TryGetValue(HeldName, out HandleDef md) && FindPart(md, out Transform mo, out Transform mp))
			{
				mirrorLine = new ToolLine { Name = md.Name, Def = md, Owner = mo, Part = mp, P = new Vector3[2] };
			}
			if (!Handles.TryGetValue(HeldName, out HandleDef[] defs) || grabRel.Count == 0)
			{
				return;
			}
			foreach (HandleDef h in defs)
			{
				if (FindPart(h, out Transform owner, out Transform part))
				{
					toolLines.Add(new ToolLine { Name = h.Name, Def = h, Owner = owner, Part = part, P = new Vector3[h.Points.Length] });
				}
			}
			Plugin.L.LogInfo("Grab: " + HeldName + " - " + toolLines.Count + " of " + defs.Length + " handle parts found");
		}
		if (comLine != null && !LineInTool(comLine))
		{
			comLine = null;
		}
		if (mirrorLine != null && !LineInTool(mirrorLine))
		{
			mirrorLine = null;
		}
		for (int k = toolLines.Count - 1; k >= 0; k--)
		{
			if (!LineInTool(toolLines[k]))
			{
				toolLines.RemoveAt(k);
			}
		}
	}

	// the tool's centre of mass (ToolCom), worked out with the lines
	private static ToolLine comLine;

	// A line's points in the tool's frame now. False: its part is gone.
	private static bool LineInTool(ToolLine l)
	{
		{
			if (!Alive(l.Owner) || !Alive(l.Part) || !grabRel.TryGetValue(l.Owner.Pointer, out GrabRel g))
			{
				return false;
			}
			Vector3 s = l.Owner.lossyScale;
			s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
			for (int i = 0; i < l.P.Length; i++)
			{
				l.P[i] = g.P + g.R * Vector3.Scale(s, l.Owner.InverseTransformPoint(l.Part.TransformPoint(l.Def.Points[i])));
			}
			Vector3 ps = l.Part.lossyScale;
			l.R = l.Def.Radius * (Mathf.Abs(ps.x) + Mathf.Abs(ps.y) + Mathf.Abs(ps.z)) / 3f;
		}
		return true;
	}

	// The carried object (a GrabRel's) holding a handle's part.
	private static bool FindPart(HandleDef h, out Transform owner, out Transform part)
	{
		owner = part = null;
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected)
			{
				continue;
			}
			foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
			{
				if (c != null && c.name == h.Part)
				{
					owner = t;
					part = c;
					return true;
				}
			}
		}
		return false;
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

	// The middle of the fist (fp), its line (thumb side, t) and the way to the knuckles (f), in the hand bone's
	// rotation space, as the hand is drawn (mirrored or not).
	private static bool FistIn(Transform bone, out Vector3 fp, out Vector3 t, out Vector3 f)
	{
		fp = f = Vector3.zero;
		if (!GripIn(bone, out Vector3 gp, out t))
		{
			return false;
		}
		GripFrame g = Grip(bone);
		f = g.F;
		// F and the palm are square to the thumb line: a mirror across it leaves them as they are
		fp = gp + g.F * fistAlongF + g.P * fistToPalm;
		return true;
	}

	// The hand's turn r, turned so its fist line (t) lies along u, keeping your wrist's roll round it (the knuckles
	// (f) as near as they can be to where your hand points them).
	private static Quaternion OnLine(Quaternion r, Vector3 t, Vector3 f, Vector3 u)
	{
		Vector3 fw = r * f;
		fw -= Vector3.Dot(fw, u) * u;
		if (fw.sqrMagnitude < 0.04f)
		{
			// the knuckles point along the handle: the least turn
			return Quaternion.FromToRotation(r * t, u) * r;
		}
		return Quaternion.LookRotation(fw.normalized, u) * Quaternion.Inverse(Quaternion.LookRotation(f, t));
	}

	/// <summary>
	/// The handle point a hand bone would take the tool (at frame x) at: the one nearest its fist on its controller,
	/// and which way its fist's line points along the handle there. dist: from the fist to it. False: no handle
	/// known.
	/// </summary>
	private static bool TakePoint(Transform bone, Pose x, Hold h, out float dist)
	{
		dist = float.MaxValue;
		h.On = false;
		if (bone == null || !HandTarget(bone, out Vector3 p, out Quaternion r) || !FistIn(bone, out Vector3 fp, out Vector3 t, out _))
		{
			return false;
		}
		Vector3 fist = p + r * fp;
		Pose inv = x.Inverse();
		if (!NearestHandle(inv.Point(fist), out Vector3 atX, out Vector3 uX, out ToolLine line))
		{
			return false;
		}
		dist = (x.Point(atX) - fist).magnitude;
		Vector3 tX = inv.R * (r * t);
		h.On = true;
		h.AtX = atX;
		h.DirX = Vector3.Dot(tX, uX) < 0f ? -uX : uX;
		h.R = line.R;
		h.Part = line.Name;
		return true;
	}

	/// <summary>
	/// A hand bone on a handle this frame: its fist on q, its fist's line along u, the roll round it your wrist's.
	/// </summary>
	private static bool OnHandle(Transform bone, Vector3 q, Vector3 u, float radius, HandOn on)
	{
		if (bone == null || !HandTarget(bone, out Vector3 p, out Quaternion r) || !FistIn(bone, out Vector3 fp, out Vector3 t, out Vector3 f))
		{
			return false;
		}
		Quaternion r2 = OnLine(r, t, f, u);
		on.Hand = new Pose(q - r2 * fp, r2);
		on.Delta = on.Hand * new Pose(p, r).Inverse();
		on.At = q;
		on.Dir = u;
		on.Radius = radius;
		on.Snapped = on.HasHandle = true;
		on.Close = 1f;
		on.Frame = Time.frameCount;
		return true;
	}

	private static bool OnHold(Transform bone, Hold h, HandOn on) => OnHold(bone, h, on, toolX);

	private static bool OnHold(Transform bone, Hold h, HandOn on, Pose x) => h.On && OnHandle(bone, x.Point(h.AtX), (x.R * h.DirX).normalized, h.R, on);

	/// <summary>
	/// GrabTick, before the tool is placed: who takes, holds and lets go of the tool this frame (both hands). Floating
	/// tools are taken here too.
	/// </summary>
	private static void HandsTick(VRRig rig)
	{
		BuildLines();
		if (ItemCalibration.Active || FloatEditing)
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
			if (TwoHanded && !Controls.Held(ho, Btn.Grip))
			{
				holds[1].On = false;
				Resnap(rig);
				Plugin.L.LogInfo("Grab: " + HeldName + " - back to one hand");
			}
			if (!Controls.Held(HandOf(rig, c), Btn.Grip))
			{
				if (TwoHanded)
				{
					// the second hand holds on: it holds it alone where it is
					tryHold.Set(holds[1]);
					Take(rig, !heldLeft, "the other hand holds it now", tryHold);
				}
				else if (!Plugin.FloatTools.Value)
				{
					// no floating: it stays in that hand
					return;
				}
				else
				{
					// let go: back to floating where it appeared
					grabState = GrabState.Float;
					holds[0].On = holds[1].On = false;
					GrabVersion++;
					Plugin.L.LogInfo("Grab: " + HeldName + " let go - floats back in front of you");
				}
				return;
			}
			if (!TwoHanded && Controls.Pressed(ho, Btn.Grip))
			{
				if (HeldName == "FishingRod")
				{
					Transform ob = OtherHandBone;
					Vector3 from = o.position;
					if (ob != null && HandTarget(ob, out Vector3 op, out Quaternion or) && FistIn(ob, out Vector3 ofp, out _, out _))
					{
						from = op + or * ofp;
					}
					ToolReel.TryTake(o, !heldLeft, o == rig.MainHand, from);
				}
				else if (toolLines.Count > 0 && TakePoint(OtherHandBone, toolX, tryHold, out float d) && d < TakeReach)
				{
					holds[1].Set(tryHold);
					Controls.Haptic(ho, 0.5f, 0.06f);
					Plugin.L.LogInfo("Grab: " + HeldName + " in both hands - the other hand on its " + holds[1].Part + " (" + (d * 100f).ToString("0") + " cm from the fist)");
				}
			}
			return;
		}
		if (grabState != GrabState.Float)
		{
			return;
		}
		if (!Plugin.FloatTools.Value)
		{
			// no floating: the tools hand takes it once it has settled in the game's hand (the take-out animation)
			if (Time.unscaledTime - pickTime > SettleTime && !ToolHidden && (toolLines.Count > 0 || !Handles.ContainsKey(HeldName)))
			{
				Take(rig, ToolsLeftNow, "put in", null);
			}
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
				Take(rig, left, "taken", null);
				return;
			}
		}
	}

	// The hand on controller c (bone) is near enough to take the tool: near a handle, or (no handle known) near the tool.
	private static bool CanTake(Transform bone, Transform c)
	{
		if (ToolHidden)
		{
			return false;
		}
		if (toolLines.Count == 0)
		{
			return Near(c.position);
		}
		return TakePoint(bone, toolX, tryHold, out float d) && d < TakeReach;
	}

	// The hand on that side takes the tool where it is (from floating, or from the other hand, keeping that hand's
	// point: keep); the tool doesn't move.
	private static void Take(VRRig rig, bool left, string why, Hold keep)
	{
		string side = left ? "Left" : "Right";
		// the character's tool hand goes to the hand holding it, for this pick only ([Hands] ToolsHand isn't changed)
		toolsSideNow = side;
		heldLeft = left;
		grabState = GrabState.Held;
		holds[1].On = false;
		GrabVersion++;
		Transform c = left ? rig.LeftHand : rig.RightHand;
		toolOnCtl = new Pose(c).Inverse() * toolX;
		if (keep != null)
		{
			// the hand that held on: the tool eases into its fist as it is now (it isn't left twisted on the handle)
			holds[0].Set(keep);
			Resnap(rig);
		}
		else
		{
			TakePoint(itemHand, toolX, holds[0], out _);
		}
		Controls.Haptic(HandOf(rig, c), 0.6f, 0.08f);
		Plugin.L.LogInfo("Grab: " + HeldName + " " + why + " - your " + side.ToLowerInvariant() + " hand" + (holds[0].On ? " on its " + holds[0].Part : ""));
	}

	/// <summary>
	/// One hand holds the tool (again): the tool turns round that hand's point (the least it must) so the handle lies
	/// in the hand as it is on its controller now - not the hand bent onto the handle as it was while the other hand
	/// steered. It eases there (BlendTime).
	/// </summary>
	private static void Resnap(VRRig rig)
	{
		Transform c = heldLeft ? rig.LeftHand : rig.RightHand;
		HandOn tmp = resnapOn;
		if (c == null || !holds[0].On || !HandTarget(itemHand, out Vector3 p, out Quaternion r) || !OnHold(itemHand, holds[0], tmp))
		{
			return;
		}
		// the hand bent onto the handle (tmp.Hand) goes back to its own place (p, r): the tool with it
		Pose move = new Pose(p, r) * tmp.Hand.Inverse();
		Pose inv = new Pose(c).Inverse();
		blendFrom = inv * toolX;
		toolOnCtl = inv * (move * toolX);
		blendT = 0f;
	}

	private static readonly HandOn resnapOn = new HandOn();

	/// <summary>GrabTick, held: the tool's frame this frame (it moves with the holding hand; aimed at the second hand).</summary>
	private static Pose HeldFrame(VRRig rig)
	{
		Transform c = heldLeft ? rig.LeftHand : rig.RightHand;
		if (c == null)
		{
			return toolX;
		}
		Pose ctl = new Pose(c);
		Pose rel = toolOnCtl;
		if (blendT < 1f && !TwoHanded)
		{
			blendT = Mathf.Min(1f, blendT + Time.unscaledDeltaTime / BlendTime);
			float w = Mathf.SmoothStep(0f, 1f, blendT);
			rel = new Pose(Vector3.Lerp(blendFrom.P, toolOnCtl.P, w), Quaternion.Slerp(blendFrom.R, toolOnCtl.R, w));
		}
		else
		{
			blendT = 1f;
		}
		toolX = ctl * rel;
		Transform ob = OtherHandBone;
		if (holds[0].On && TwoHanded && ob != null && HandTarget(ob, out Vector3 p2, out Quaternion r2) && FistIn(ob, out Vector3 fp, out _, out _))
		{
			// the tool turns round the holding hand's point to aim the second hand's point at its fist
			Vector3 pivot = toolX.Point(holds[0].AtX);
			Vector3 cur = toolX.Point(holds[1].AtX) - pivot;
			Vector3 aim = p2 + r2 * fp - pivot;
			if (cur.magnitude > AimMin && aim.magnitude > AimMin)
			{
				Quaternion turn = Quaternion.FromToRotation(cur, aim);
				toolX = new Pose(pivot + turn * (toolX.P - pivot), turn * toolX.R);
				// stays aimed after the second hand lets go
				toolOnCtl = ctl.Inverse() * toolX;
			}
		}
		// its weight in one hand (HeldItem.Weight.cs)
		ApplyWeight();
		return toolX;
	}

	/// <summary>GrabTick, after the tool's frame is set: each hand holding it on its point of the handle this frame.</summary>
	private static void PlaceHandsOnTool(VRRig rig)
	{
		int f = Time.frameCount;
		foreach (HandOn on in handOn)
		{
			on.Snapped = on.HasHandle = false;
			on.Frame = f;
		}
		if (grabState != GrabState.Held || ItemCalibration.Active)
		{
			return;
		}
		// one hand: on the tool as your hand holds it, without its weight (the tool droops and lags in the hand)
		OnHold(itemHand, holds[0], handOn[0], TwoHanded ? toolX : toolRigid);
		if (TwoHanded)
		{
			OnHold(OtherHandBone, holds[1], handOn[1]);
		}
	}

	/// <summary>PlaceOtherHand: the other hand on the tool's handle this frame.</summary>
	private static bool OtherHandOnTool(out Vector3 p, out Quaternion r)
	{
		HandOn on = handOn[1];
		p = on.Hand.P;
		r = on.Hand.R;
		return on.Snapped && on.Frame == Time.frameCount && Grabbing && grabState != GrabState.None;
	}

	// The hand bone's place this frame, if it is on the tool (or the reel's crank).
	private static HandOn HandOnFor(Transform bone)
	{
		if (bone == null)
		{
			return null;
		}
		if (itemHand != null && bone.Pointer == itemHand.Pointer)
		{
			return handOn[0];
		}
		Transform other = OtherHandBone;
		return other != null && bone.Pointer == other.Pointer ? handOn[1] : null;
	}

	/// <summary>
	/// FullBody: the drawn hand on that controller, from its place on the controller (p, r) to its place on the tool's
	/// handle (or the reel's crank) this frame. False: it isn't on one (p, r unchanged).
	/// </summary>
	internal static bool ClonePose(bool leftController, ref Vector3 p, ref Quaternion r)
	{
		if (!Grabbing || grabState == GrabState.None)
		{
			return false;
		}
		HandOn on = HandOnFor(BoneOn(leftController));
		if (on == null || !on.Snapped || on.Frame != Time.frameCount)
		{
			return false;
		}
		Pose d = on.Delta * new Pose(p, r);
		p = d.P;
		r = d.R;
		return true;
	}

	/// <summary>
	/// Fingers: the handle a hand bone closes round - a point on its centre line, its direction, its radius (with
	/// skin) - placed for the bone where it is now (the hand is put on the handle later in the frame), and how far to
	/// close. False: no handle at that hand.
	/// </summary>
	internal static bool HandleFor(Transform bone, out Vector3 at, out Vector3 dir, out float radius, out float close)
	{
		at = dir = Vector3.zero;
		radius = close = 0f;
		if (bone == null || !Grabbing || grabState == GrabState.None)
		{
			return false;
		}
		HandOn on = HandOnFor(bone);
		if (on == null || !on.HasHandle || Time.frameCount - on.Frame > 1)
		{
			return false;
		}
		// the handle in the bone's space, from the bone's place on it
		Pose inv = on.Hand.Inverse();
		Vector3 la = inv.Point(on.At);
		Vector3 ld = inv.R * on.Dir;
		GripFrame g = Grip(bone);
		if (Mirrored(bone) && g != null && g.Ok)
		{
			// the bones of a hand drawn mirrored are the mirror image of what is drawn (across the plane through the
			// bone square to its thumb side): the handle goes into their space the same way
			Vector3 n = g.T.normalized;
			la -= 2f * Vector3.Dot(la, n) * n;
			ld -= 2f * Vector3.Dot(ld, n) * n;
		}
		at = bone.position + bone.rotation * la;
		dir = bone.rotation * ld;
		radius = on.Radius + Skin;
		close = on.Close;
		return true;
	}
}
