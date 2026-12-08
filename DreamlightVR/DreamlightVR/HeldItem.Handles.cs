using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Tools with a long handle (the shovel, the watering can) are taken anywhere along it: gripping one puts the handle
/// in your fist at the point nearest your hand, on the line the game's own hand holds it on, so the fingers close
/// round it just as they do at the game's grip. The tool turns only as little as it must to bring its handle onto
/// that line (it keeps its turn round the handle, and which end points where), so it stays as you see it when you
/// take it. Other tools (the pickaxe, the rod) go to the game's grip (HeldItem.Grab.cs).
/// The handles are straight lines in each mesh's own space, measured from the game's meshes (.decomp/tools).
/// </summary>
internal static partial class HeldItem
{
	private sealed class HandleDef
	{
		// the drawn part that holds the mesh
		public string Part;
		// the ends of the handle's centre line, in the part's own space
		public Vector3 A;
		public Vector3 B;
	}

	// key: the held item's name (HeldName)
	private static readonly Dictionary<string, HandleDef> Handles = new Dictionary<string, HandleDef>
	{
		// the shaft between the blade's collar (y 0.55) and the collar under the D-grip (y 1.30), straight at
		// x -0.0048, z -0.0031, 1.5-3 cm thick; the ends kept half a fist away from the collars
		["acc_gardeningShovel"] = new HandleDef { Part = "acc_gardeningShovel01", A = new Vector3(-0.0048f, 0.60f, -0.0031f), B = new Vector3(-0.0048f, 1.25f, -0.0031f) },
		// the top of the arched handle (a 1.5 cm tube that rises from the back join at z -0.09 and curves into the
		// body after z 0.07): its straight middle, through the mesh's origin where the game holds it
		["acc_wateringcan"] = new HandleDef { Part = "WateringCan01", A = new Vector3(0.002f, -0.024f, -0.05f), B = new Vector3(-0.006f, 0f, 0.05f) },
	};

	// the line the game's own hand holds the handle on, in the hand bone's space (taken while the tool floats,
	// where it sits as the game holds it): a point in the fist and the line's direction
	private static string gameLineKey = "";
	private static Vector3 gameLineP;
	private static Vector3 gameLineD;

	private static Vector3 Reflect(Vector3 p, Vector3 at, Vector3 n) => p - 2f * Vector3.Dot(p - at, n) * n;

	private static Vector3 ReflectDir(Vector3 d, Vector3 n) => d - 2f * Vector3.Dot(d, n) * n;

	private static Quaternion ReflectRot(Quaternion r, Vector3 n) => Quaternion.LookRotation(ReflectDir(r * Vector3.forward, n), ReflectDir(r * Vector3.up, n));

	// The handle's ends in the hand bone's space, as the tool is placed now (unmirrored), and the entry that
	// carries the part.
	private static bool HandleNow(HandleDef h, out Vector3 a, out Vector3 b)
	{
		a = b = Vector3.zero;
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected)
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
				a = g.P + g.R * Vector3.Scale(s, t.InverseTransformPoint(part.TransformPoint(h.A)));
				b = g.P + g.R * Vector3.Scale(s, t.InverseTransformPoint(part.TransformPoint(h.B)));
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// TryGrab: a tool with a handle taken by the controller c - its new place on the (unmirrored) hand that will
	/// hold it (ToolsHand already moved to that hand). hp / hr: the hand it is placed on now; seenMirrored: it is
	/// drawn mirrored now. False = no handle known, it goes to the game's grip.
	/// </summary>
	private static bool GrabOnHandle(Transform c, bool left, Vector3 hp, Quaternion hr, bool wasFloating, bool seenMirrored)
	{
		if (!Handles.TryGetValue(HeldName, out HandleDef h) || !HandleNow(h, out Vector3 a, out Vector3 b))
		{
			return false;
		}
		GripFrame grip = Grip(itemHand);
		if (grip == null || !grip.Ok)
		{
			return false;
		}
		Vector3 gp = grip.G;
		Vector3 n = Vector3.Cross(grip.F, grip.T).normalized;
		if (wasFloating || gameLineKey != grabKey)
		{
			// floating, the tool sits as the game holds it: its handle's line through the fist
			Vector3 d = (b - a).normalized;
			gameLineD = d;
			gameLineP = a + d * Vector3.Dot(gp - a, d);
			gameLineKey = grabKey;
		}
		// the tool as you see it now, in the hand's space (held in a mirrored hand it is drawn mirrored)
		bool mirroredAfter = Mirrored(itemHand);
		List<GrabRel> rels = new List<GrabRel>(grabRel.Values);
		Vector3[] p = new Vector3[rels.Count];
		Quaternion[] r = new Quaternion[rels.Count];
		for (int i = 0; i < rels.Count; i++)
		{
			p[i] = rels[i].P;
			r[i] = rels[i].R;
			if (seenMirrored)
			{
				p[i] = Reflect(p[i], gp, n);
				r[i] = ReflectRot(r[i], n);
			}
		}
		if (seenMirrored)
		{
			a = Reflect(a, gp, n);
			b = Reflect(b, gp, n);
		}
		// into the space of the hand that will hold it
		if (!HandTargetAt(itemHand, c.position, c.rotation * HandFrame(left), drawnMirrored: false, out Vector3 vp, out Quaternion vr))
		{
			return false;
		}
		Quaternion toV = Quaternion.Inverse(vr) * hr;
		Vector3 offV = Quaternion.Inverse(vr) * (hp - vp);
		a = offV + toV * a;
		b = offV + toV * b;
		// the line the drawn fist holds a handle on (a mirrored hand: the mirror image of the game's)
		Vector3 o = gameLineP;
		Vector3 dir = gameLineD;
		if (mirroredAfter)
		{
			o = Reflect(o, gp, n);
			dir = ReflectDir(dir, n);
		}
		// the point of the handle nearest the fist goes into it; the handle turns onto the line, keeping its ends'
		// way round and its turn round the handle
		Vector3 u = b - a;
		float len = u.magnitude;
		if (len < 1e-4f)
		{
			return false;
		}
		u /= len;
		float along = Mathf.Clamp(Vector3.Dot(o - a, u), 0f, len);
		Vector3 at = a + u * along;
		Quaternion q = Quaternion.FromToRotation(u, Vector3.Dot(u, dir) < 0f ? -dir : dir);
		for (int i = 0; i < rels.Count; i++)
		{
			Vector3 pp = o + q * (offV + toV * p[i] - at);
			Quaternion rr = q * (toV * r[i]);
			if (mirroredAfter)
			{
				// placed unmirrored: MirrorGrabbed draws it in the mirrored fist
				pp = Reflect(pp, gp, n);
				rr = ReflectRot(rr, n);
			}
			rels[i].P = pp;
			rels[i].R = rr;
		}
		Plugin.L.LogInfo("Grab: " + HeldName + " taken on its handle, " + (along * 100f).ToString("0") + " cm from its end (handle " + (len * 100f).ToString("0") + " cm)");
		return true;
	}
}
