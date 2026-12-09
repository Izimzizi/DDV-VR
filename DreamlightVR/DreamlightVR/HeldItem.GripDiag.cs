using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

/// <summary>
/// Test ([Diagnostics] ToolGripDiag): shows and logs how a grabbed tool's handles and the hands on them line up.
/// Changes nothing. Markers (6 mm unlit spheres; inside the mesh they may be hidden): white = the handle lines every 2 cm as placed this
/// frame, red = the point a hand holds / rests on, blue = the hand's computed grip point (GripFrame G, as drawn),
/// yellow = where the game's own hold puts the handle in the item hand (as drawn), green = the middle of the hand's
/// finger bones (as drawn). Log lines start with "Grip diag:" - at each take, rest, let go and every 0.5 s while
/// held; once per tool the drawn meshes' bounds against the handle points.
/// </summary>
internal static partial class HeldItem
{
	private static readonly List<GameObject> diagDots = new List<GameObject>();
	private static readonly List<Material> diagMats = new List<Material>();
	private static int diagUsed;
	private static float diagNextLog;
	private static int diagBoundsFor = -1;
	private static readonly string[] diagState = { "", "" };

	private static readonly Color DiagWhite = new Color(1f, 1f, 1f, 1f);
	private static readonly Color DiagRed = new Color(1f, 0.1f, 0.1f, 1f);
	private static readonly Color DiagBlue = new Color(0.15f, 0.35f, 1f, 1f);
	private static readonly Color DiagYellow = new Color(1f, 0.9f, 0.1f, 1f);
	private static readonly Color DiagGreen = new Color(0.1f, 0.9f, 0.2f, 1f);

	private static string F(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);

	private static string Cm(float v) => (v * 100f).ToString("0.0", CultureInfo.InvariantCulture) + " cm";

	private static string V(Vector3 v) => "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")";

	/// <summary>Fingers.Apply, every frame after the fingers are posed.</summary>
	internal static void GripDiagTick()
	{
		diagUsed = 0;
		try
		{
			if (Plugin.ToolGripDiag != null && Plugin.ToolGripDiag.Value && Grabbing && grabState != GrabState.None && itemHand != null && !itemHand.WasCollected)
			{
				DiagFrame();
			}
		}
		catch (System.Exception ex)
		{
			if (diagErrors++ < 5)
			{
				Plugin.L.LogWarning("Grip diag: " + ex.Message);
			}
		}
		for (int i = diagUsed; i < diagDots.Count; i++)
		{
			if (diagDots[i] != null && diagDots[i].activeSelf)
			{
				diagDots[i].SetActive(false);
			}
		}
	}

	private static int diagErrors;

	private static void DiagFrame()
	{
		// the handle lines as placed now
		foreach (ToolLine l in toolLines)
		{
			for (int i = 0; i + 1 < l.P.Length; i++)
			{
				Vector3 a = toolX.Point(l.P[i]);
				Vector3 b = toolX.Point(l.P[i + 1]);
				int n = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / 0.02f));
				for (int k = 0; k <= n; k++)
				{
					Dot(Vector3.Lerp(a, b, (float)k / n), DiagWhite);
				}
			}
		}
		if (diagBoundsFor != pickCount && toolLines.Count > 0)
		{
			diagBoundsFor = pickCount;
			LogBounds();
		}
		bool log = Time.unscaledTime >= diagNextLog;
		Transform[] bones = { itemHand, OtherHandBone };
		for (int k = 0; k < 2; k++)
		{
			Transform bone = bones[k];
			if (bone == null || bone.WasCollected)
			{
				continue;
			}
			HandOn on = handOn[k];
			bool fresh = on.Frame >= Time.frameCount - 1;
			bool holds = k == 0 ? grabState == GrabState.Held : (grabState == GrabState.Held && TwoHanded);
			string state = !fresh || !on.HasHandle ? "free" : holds ? (k == 0 ? "holding" : "second hand") : "on the reel";
			if (state != diagState[k])
			{
				diagState[k] = state;
				log = true;
			}
			Vector3 g = Vector3.zero, game = Vector3.zero, fist = Vector3.zero;
			bool haveG = GripIn(bone, out Vector3 gp, out Vector3 t);
			if (haveG)
			{
				g = bone.position + bone.rotation * gp;
				Dot(g, DiagBlue);
				// where the game's hold puts the handle in this hand: the main handle line's point nearest the hand's own
				// grip point, in the game hand's (the tool frame's) space; drawn mirrored like the grip point
				GripFrame gf = Grip(itemHand);
				if (k == 0 && toolLines.Count > 0 && gf != null && gf.Ok)
				{
					Nearest(toolLines[0].P, gf.G, out Vector3 gl, out _, out _);
					if (Mirrored(bone))
					{
						gl -= 2f * Vector3.Dot(gl, t) * t;
					}
					game = bone.position + bone.rotation * gl;
					Dot(game, DiagYellow);
				}
			}
			fist = FingerMiddle(bone);
			Dot(fist, DiagGreen);
			if (fresh && on.HasHandle)
			{
				Dot(on.At, DiagRed);
			}
			if (log)
			{
				LogHand(k, bone, on, fresh, state, haveG, g, game, fist);
			}
		}
		if (log)
		{
			diagNextLog = Time.unscaledTime + 0.5f;
		}
	}

	private static void LogHand(int k, Transform bone, HandOn on, bool fresh, string state, bool haveG, Vector3 g, Vector3 game, Vector3 fist)
	{
		VRRig rig = VRRig.I;
		bool leftCtl = OnLeftController(bone);
		Transform c = rig == null ? null : (leftCtl ? rig.LeftHand : rig.RightHand);
		StringBuilder sb = new StringBuilder("Grip diag: ");
		sb.Append(HeldName).Append(" ").Append(grabState).Append(", ").Append(k == 0 ? "item hand " : "other hand ").Append(bone.name)
			.Append(" on the ").Append(leftCtl ? "left" : "right").Append(" controller").Append(Mirrored(bone) ? " (drawn mirrored)" : "")
			.Append(": ").Append(state);
		if (fresh && on.HasHandle)
		{
			sb.Append(", handle point ").Append(V(on.At)).Append(" radius ").Append(Cm(on.Radius));
			if (c != null)
			{
				sb.Append(", controller to it ").Append(Cm((c.position - on.At).magnitude));
			}
			if (haveG)
			{
				sb.Append(", grip point G to the line ").Append(Cm(LineDist(g, on.At, on.Dir)));
				if (k == 0)
				{
					sb.Append(", the game's handle point to the line ").Append(Cm(LineDist(game, on.At, on.Dir)));
					sb.Append(", G to the game's handle point ").Append(Cm((game - g).magnitude));
				}
			}
			sb.Append(", finger middle to the line ").Append(Cm(LineDist(fist, on.At, on.Dir)));
		}
		else if (haveG && toolLines.Count > 0)
		{
			NearestHandle(toolX.Inverse().Point(g), out Vector3 at, out _, out _);
			sb.Append(", G to the nearest handle point ").Append(Cm((toolX.Point(at) - g).magnitude));
		}
		if (Fingers.SkipWhy.Length > 0)
		{
			sb.Append("; fingers not posed: ").Append(Fingers.SkipWhy);
		}
		else if (Fingers.Diags.TryGetValue(bone.Pointer, out Fingers.Diag d) && d.Frame >= Time.frameCount - 1)
		{
			if (d.Wrapped)
			{
				sb.Append("; fingers wrapped: thumb curl ").Append(F(d.Curl[0])).Append(" tip ").Append(Cm(d.Tip[0]))
					.Append(" off the surface, index ").Append(F(d.Curl[1])).Append(" tip ").Append(Cm(d.Tip[1]))
					.Append(", middle ").Append(F(d.Curl[2])).Append(" tip ").Append(Cm(d.Tip[2]));
			}
			else
			{
				sb.Append("; fingers not wrapped: ").Append(d.Why);
			}
		}
		else
		{
			sb.Append("; fingers: no record this frame");
		}
		sb.Append("; fist from G: ").Append(Cm(fistAlongF)).Append(" along the knuckles, ").Append(Cm(fistToPalm)).Append(" to the palm; reach: take ").Append(Cm(TakeReach)).Append(", skin ").Append(Cm(Skin));
		Plugin.L.LogInfo(sb.ToString());
	}

	private static float LineDist(Vector3 p, Vector3 at, Vector3 dir) => Vector3.Cross(p - at, dir.normalized).magnitude;

	// The middle of a hand's finger bones (joints and tips), as drawn (a mirrored hand's bones are the mirror image).
	private static Vector3 FingerMiddle(Transform bone)
	{
		Vector3 sum = Vector3.zero;
		int n = 0;
		foreach (Transform t in bone.GetComponentsInChildren<Transform>(false))
		{
			if (t != null && t.Pointer != bone.Pointer && t.name.Contains("Finger"))
			{
				sum += t.position;
				n++;
			}
		}
		if (n == 0)
		{
			return bone.position;
		}
		Vector3 m = sum / n;
		if (Mirrored(bone))
		{
			Vector3 nrm = HandleAxis(bone).normalized;
			m -= 2f * Vector3.Dot(m - bone.position, nrm) * nrm;
		}
		return m;
	}

	// Once per tool: each drawn mesh's world bounds against the handle points (are the lines inside the meshes?).
	private static void LogBounds()
	{
		StringBuilder sb = new StringBuilder("Grip diag: " + HeldName + " meshes and handle lines (world)");
		List<Bounds> bs = new List<Bounds>();
		foreach (GrabRel g in grabRel.Values)
		{
			if (g.T == null || g.T.WasCollected)
			{
				continue;
			}
			foreach (Renderer r in g.T.GetComponentsInChildren<Renderer>(false))
			{
				if (r == null || !r.enabled || r.TryCast<ParticleSystemRenderer>() != null || r.TryCast<SpriteRenderer>() != null)
				{
					continue;
				}
				Bounds b = r.bounds;
				bs.Add(b);
				sb.Append("\n  mesh ").Append(r.name).Append(": ").Append(V(b.min)).Append(" to ").Append(V(b.max));
			}
		}
		foreach (ToolLine l in toolLines)
		{
			sb.Append("\n  handle ").Append(l.Name).Append(" (radius ").Append(Cm(l.R)).Append("):");
			foreach (Vector3 p in l.P)
			{
				Vector3 w = toolX.Point(p);
				bool inside = false;
				foreach (Bounds b in bs)
				{
					inside |= b.Contains(w);
				}
				sb.Append(" ").Append(V(w)).Append(inside ? " in" : " OUTSIDE");
			}
		}
		Plugin.L.LogInfo(sb.ToString());
	}

	private static void Dot(Vector3 p, Color color)
	{
		GameObject go;
		if (diagUsed < diagDots.Count)
		{
			go = diagDots[diagUsed];
		}
		else
		{
			go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
			Object.Destroy(go.GetComponent<Collider>());
			go.name = "VR_GripDiagDot";
			Object.DontDestroyOnLoad(go);
			go.transform.localScale = new Vector3(0.006f, 0.006f, 0.006f);
			Renderer r0 = go.GetComponent<Renderer>();
			r0.shadowCastingMode = ShadowCastingMode.Off;
			r0.receiveShadows = false;
			diagDots.Add(go);
			diagMats.Add(null);
		}
		Renderer r = go.GetComponent<Renderer>();
		Material m = diagMats[diagUsed];
		if (m == null || m.color != color)
		{
			m = Util.MakeUnlitMaterial(color, 4000);
			if (m != null)
			{
				r.material = m;
				diagMats[diagUsed] = m;
			}
		}
		go.transform.position = p;
		if (!go.activeSelf)
		{
			go.SetActive(true);
		}
		diagUsed++;
	}
}
