using System;
using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Where a grabbed tool sits in the fist.
///  - Every tool is held the way the game's character holds it (its "game hold"), turned the same way every time and
///    the same way in either hand: a mirrored hand (on the other side's controller) gets the tool moved into its own
///    fist, not mirrored.
///  - Tools with long handles are taken anywhere along them (the shovel's shaft and the top of its D-grip, the
///    watering can's whole handle): the point of the handle nearest your hand goes into the fist, turned so that
///    stretch of the handle lies on the line the game's hand holds a handle on. Where you take it changes only that;
///    the turn is set by the handle stretch, not by how you reach.
///  - Your own adjustment per tool and handle part ([Hands] ToolGrips, "Adjust tool in hand" in the settings menu)
///    turns and moves the tool round the fist on top of that.
/// The handles are lines in each mesh's own space, measured from the game's meshes (.decomp/tools, sections.txt).
/// </summary>
internal static partial class HeldItem
{
	private sealed class HandleDef
	{
		// names the part in [Hands] ToolGrips (tool/part)
		public string Name;
		// the drawn part (or bone) the points are in
		public string Part;
		// the handle's centre line, in the part's own space (all parts of a tool listed the same way round)
		public Vector3[] Points;
		// taken anywhere along it (else only at the game's grip)
		public bool Slide;
	}

	private static HandleDef H(string name, string part, bool slide, params Vector3[] points) => new HandleDef { Name = name, Part = part, Points = points, Slide = slide };

	// key: the held item's name (HeldName). The first part's first stretch is the one the game holds it by.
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
		// the arched 1.5 cm tube, from back to front: its straight top (through the mesh's origin, where the game
		// holds it), the back part down to the join at z -0.09, and the front part curving down into the body
		// (join at z 0.17)
		["acc_wateringcan"] = new[]
		{
			H("top", "WateringCan01", true, new Vector3(0.004f, -0.020f, -0.04f), new Vector3(-0.006f, 0f, 0.05f)),
			H("back", "WateringCan01", true, new Vector3(-0.0069f, -0.0358f, -0.08f), new Vector3(0.0008f, -0.0262f, -0.06f), new Vector3(0.004f, -0.020f, -0.04f)),
			H("front", "WateringCan01", true, new Vector3(-0.006f, 0f, 0.05f), new Vector3(-0.0179f, 0.0019f, 0.08f), new Vector3(-0.0319f, -0.0008f, 0.10f),
				new Vector3(-0.0452f, -0.0028f, 0.12f), new Vector3(-0.0643f, -0.0075f, 0.14f))
		},
		// the shaft, straight along z at x = y = 0, from the butt knob (z -0.04) to the head (z 0.74)
		["acc_pickaxe"] = new[] { H("shaft", "acc_pickaxe", false, new Vector3(0f, 0f, -0.03f), new Vector3(0f, 0f, 0.73f)) },
		// the butt grip, from the handle bone (the mesh's origin) 0.2 m along its x
		["FishingRod"] = new[] { H("grip", "bn_rod_01", false, Vector3.zero, new Vector3(0.2f, 0f, 0f)) }
	};

	// Built-in adjustments per tool/part (px,py,pz metres, rx,ry,rz degrees, round the grip point in the hand's
	// space); [Hands] ToolGrips overrides them.
	private static readonly Dictionary<string, float[]> DefaultToolGrips = new Dictionary<string, float[]>();

	private static OffsetTable toolGrips;

	private static OffsetTable ToolGrips => toolGrips ??= new OffsetTable(Plugin.ToolGrips, null);

	// the game hold of each carried object (taken while the tool floats), in the hand bone's space
	private static readonly Dictionary<IntPtr, (Vector3 P, Quaternion R)> gameRel = new Dictionary<IntPtr, (Vector3, Quaternion)>();

	// the line the game's hand holds the handle on, in the hand bone's space: a point in the fist and its direction
	private static string gameLineKey = "";
	private static Vector3 gameLineP;
	private static Vector3 gameLineD;

	// the handle part held now ("" = the tool has none listed)
	private static string heldPart = "";

	// the hand the tool was placed on last, before the adjustment (ItemCalibration moves the tool against it)
	private static Vector3 baseP;
	private static Quaternion baseR = Quaternion.identity;
	private static int baseFrame = -1;

	/// <summary>The held tool and handle part ("acc_pickaxe/shaft"), or null when no tool is held in a fist.</summary>
	internal static string ToolGripKey
	{
		get
		{
			if (!Grabbing || grabState != GrabState.Held || HeldName.Length == 0 || Time.frameCount - baseFrame > 2)
			{
				return null;
			}
			return heldPart.Length > 0 ? HeldName + "/" + heldPart : HeldName;
		}
	}

	/// <summary>The adjustment for tool/part: the calibration's while it runs, else [Hands] ToolGrips, else built in, else none.</summary>
	internal static float[] ToolGrip(string key)
	{
		float[] cal = ItemCalibration.ToolOverride(key);
		if (cal != null)
		{
			return cal;
		}
		if (ToolGrips.TryGet(key, out float[] o) || DefaultToolGrips.TryGetValue(key, out o))
		{
			return o;
		}
		return NoOffset;
	}

	internal static void SetToolGrip(string key, float[] value)
	{
		ToolGrips.Set(key, value);
	}

	// The grip point the adjustment turns round, in the hand bone's space.
	private static Vector3 GripPivot()
	{
		GripFrame g = Grip(itemHand);
		return (g != null && g.Ok) ? g.G : Vector3.zero;
	}

	/// <summary>The tool's pose (as a hand pose) in the world with the adjustment o, on the last placed hand.</summary>
	internal static void ToolGripWorld(float[] o, out Vector3 p, out Quaternion r)
	{
		Quaternion q = Quaternion.Euler(o[3], o[4], o[5]);
		Vector3 g = GripPivot();
		Vector3 ap = g + new Vector3(o[0], o[1], o[2]) - q * g;
		p = baseP + baseR * ap;
		r = baseR * q;
	}

	/// <summary>The adjustment that puts the tool (as a hand pose) at p / r, on the last placed hand.</summary>
	internal static float[] ToolGripFrom(Vector3 p, Quaternion r)
	{
		Quaternion inv = Quaternion.Inverse(baseR);
		Quaternion q = inv * r;
		Vector3 ap = inv * (p - baseP);
		Vector3 g = GripPivot();
		Vector3 t = ap + q * g - g;
		Vector3 e = q.eulerAngles;
		return new float[6] { t.x, t.y, t.z, Signed(e.x), Signed(e.y), Signed(e.z) };
	}

	private static float Signed(float a) => (a > 180f) ? (a - 360f) : a;

	private static Vector3 Reflect(Vector3 p, Vector3 at, Vector3 n) => p - 2f * Vector3.Dot(p - at, n) * n;

	private static Vector3 ReflectDir(Vector3 d, Vector3 n) => d - 2f * Vector3.Dot(d, n) * n;

	/// <summary>
	/// The pose the held tool is placed on (as a hand pose): the unmirrored hand on controller c; when the drawn hand
	/// is mirrored, moved so the game's handle line lands in the drawn fist (that line mirrored across the palm; the
	/// tool keeps its turn); then the adjustment for the tool and part.
	/// </summary>
	private static bool HeldHand(Transform c, bool left, out Vector3 hp, out Quaternion hr)
	{
		if (!HandTargetAt(itemHand, c.position, c.rotation * HandFrame(left), drawnMirrored: false, out hp, out hr))
		{
			return false;
		}
		GripFrame g = Grip(itemHand);
		if (Mirrored(itemHand) && gameLineKey == grabKey && g != null && g.Ok)
		{
			Vector3 n = Vector3.Cross(g.F, g.T).normalized;
			Vector3 o = Reflect(gameLineP, g.G, n);
			Quaternion qf = Quaternion.FromToRotation(gameLineD, ReflectDir(gameLineD, n));
			hp += hr * (o - qf * gameLineP);
			hr *= qf;
		}
		baseP = hp;
		baseR = hr;
		baseFrame = Time.frameCount;
		string key = ToolGripKey;
		if (key != null)
		{
			ToolGripWorld(ToolGrip(key), out hp, out hr);
		}
		return true;
	}

	// A handle part's points in the hand bone's space with the tool in its game hold. False: the part isn't there.
	private static bool PartInGameHold(HandleDef h, List<Vector3> pts)
	{
		pts.Clear();
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected || !gameRel.TryGetValue(t.Pointer, out var gr))
			{
				continue;
			}
			foreach (Transform part in t.GetComponentsInChildren<Transform>(false))
			{
				if (part == null || part.name != h.Part)
				{
					continue;
				}
				Vector3 s = t.lossyScale;
				s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
				foreach (Vector3 q in h.Points)
				{
					pts.Add(gr.P + gr.R * Vector3.Scale(s, t.InverseTransformPoint(part.TransformPoint(q))));
				}
				return true;
			}
		}
		return false;
	}

	// A point in the world as it would be with the tool in its game hold (in the hand bone's space).
	private static bool InGameHold(Vector3 world, out Vector3 p)
	{
		p = Vector3.zero;
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected || !t.gameObject.activeInHierarchy || !gameRel.TryGetValue(t.Pointer, out var gr))
			{
				continue;
			}
			Vector3 s = t.lossyScale;
			s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
			p = gr.P + gr.R * Vector3.Scale(s, t.InverseTransformPoint(world));
			return true;
		}
		return false;
	}

	private static readonly List<Vector3> partPts = new List<Vector3>();

	/// <summary>
	/// TryGrab, before the hand changes: where the tool sits on the hand that takes it (controller c). True when the
	/// tool has handle parts listed (it may have moved along one); false = it sits at the game's grip.
	/// </summary>
	private static bool GrabOnHandle(Transform c, bool wasFloating)
	{
		if (wasFloating || gameLineKey != grabKey)
		{
			// floating, the tool sits as the game holds it
			gameRel.Clear();
			foreach (GrabRel g in grabRel.Values)
			{
				if (g.T != null && !g.T.WasCollected)
				{
					gameRel[g.T.Pointer] = (g.P, g.R);
				}
			}
			gameLineKey = "";
		}
		heldPart = "";
		if (!Handles.TryGetValue(HeldName, out HandleDef[] defs))
		{
			return false;
		}
		GripFrame grip = Grip(itemHand);
		if (grip == null || !grip.Ok)
		{
			return false;
		}
		if (gameLineKey != grabKey)
		{
			if (!PartInGameHold(defs[0], partPts) || partPts.Count < 2)
			{
				return false;
			}
			Vector3 d = (partPts[1] - partPts[0]).normalized;
			gameLineD = d;
			gameLineP = partPts[0] + d * Vector3.Dot(grip.G - partPts[0], d);
			gameLineKey = grabKey;
		}
		// the nearest point to your hand on a handle part that can be taken anywhere
		bool found = false;
		float best = float.MaxValue;
		Vector3 at = Vector3.zero, dir = Vector3.zero;
		string name = defs[0].Name;
		if (InGameHold(c.position, out Vector3 hand))
		{
			foreach (HandleDef h in defs)
			{
				if (!h.Slide || !PartInGameHold(h, partPts))
				{
					continue;
				}
				for (int i = 0; i + 1 < partPts.Count; i++)
				{
					Vector3 a = partPts[i];
					Vector3 u = partPts[i + 1] - a;
					float len = u.magnitude;
					if (len < 1e-5f)
					{
						continue;
					}
					u /= len;
					Vector3 q = a + u * Mathf.Clamp(Vector3.Dot(hand - a, u), 0f, len);
					float dist = (q - hand).sqrMagnitude;
					if (dist < best)
					{
						best = dist;
						at = q;
						dir = u;
						name = h.Name;
						found = true;
					}
				}
			}
		}
		heldPart = name;
		if (!found)
		{
			// at the game's grip
			foreach (GrabRel g in grabRel.Values)
			{
				if (g.T != null && gameRel.TryGetValue(g.T.Pointer, out var gr))
				{
					g.P = gr.P;
					g.R = gr.R;
				}
			}
			return true;
		}
		// that point into the fist, that stretch of handle on the game's handle line (each stretch the way round it is
		// listed, so a part always sits the same way)
		Quaternion turn = Quaternion.FromToRotation(dir, gameLineD);
		foreach (GrabRel g in grabRel.Values)
		{
			if (g.T != null && gameRel.TryGetValue(g.T.Pointer, out var gr))
			{
				g.P = gameLineP + turn * (gr.P - at);
				g.R = turn * gr.R;
			}
		}
		Plugin.L.LogInfo("Grab: " + HeldName + " taken by its " + name + " (" + (Mathf.Sqrt(best) * 100f).ToString("0") + " cm from your hand)");
		return true;
	}
}
