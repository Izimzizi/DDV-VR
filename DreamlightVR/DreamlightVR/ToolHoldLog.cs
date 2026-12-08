using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Records how each tool sits in the fist once grabbed, to turn tools into a ready-to-use pose and to find their
/// handles from data instead of guesses. Once per tool and game session, a second after it is taken:
///  - LogOutput.log: "Tool hold:" lines - the held objects, the tool's long axis and head end, and each drawn part's
///    box, all in the grip frame.
///  - BepInEx\dreamlightvr_tool_holds\&lt;tool&gt;.obj: the drawn meshes in the grip frame, where they can be read.
/// The grip frame: origin at the grip point inside the fist, +y along the handle line out of the thumb side
/// (the controller's up), +z toward the knuckles (where the controller points), +x to the right. Metres.
/// </summary>
internal static class ToolHoldLog
{
	// this long after the grab (the tool has settled in the hand)
	private const float AfterGrabSeconds = 1f;
	// a mesh with more vertices is written with every n-th vertex and no faces
	private const int MaxVertices = 6000;

	private static readonly HashSet<string> done = new HashSet<string>();
	private static int version = -1;
	private static float at;

	private static string Dir => Path.Combine(BepInEx.Paths.BepInExRootPath, "dreamlightvr_tool_holds");

	/// <summary>HeldItem.GrabTick, every frame a tool is held, right after it is placed (before any mirroring).</summary>
	internal static void Held(List<Transform> objs, List<Transform> loose, Vector3 hp, Quaternion hr)
	{
		if (version != HeldItem.GrabVersion)
		{
			version = HeldItem.GrabVersion;
			at = Time.unscaledTime + AfterGrabSeconds;
			return;
		}
		string name = HeldItem.HeldName;
		if (at < 0f || Time.unscaledTime < at || name.Length == 0 || done.Contains(name))
		{
			return;
		}
		at = -1f;
		done.Add(name);
		try
		{
			Write(name, objs, loose, hp, hr);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Tool hold: " + name + " not recorded (" + ex.Message + ")");
		}
	}

	private static string V(Vector3 v) => "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")";

	private static string F(float f) => f.ToString("0.0000", CultureInfo.InvariantCulture);

	private static void Write(string name, List<Transform> objs, List<Transform> loose, Vector3 hp, Quaternion hr)
	{
		Transform hand = HeldItem.HandBone;
		HeldItem.GripFrame g = HeldItem.Grip(hand);
		if (hand == null || g == null || !g.Ok)
		{
			Plugin.L.LogInfo("Tool hold: " + name + " - no grip frame on the hand, not recorded");
			return;
		}
		// the grip frame of the (unmirrored) hand the tool was placed on
		Vector3 origin = hp + hr * g.G;
		Quaternion frame = hr * Quaternion.LookRotation(g.F, g.T);
		Quaternion inv = Quaternion.Inverse(frame);
		Vector3 In(Vector3 world) => inv * (world - origin);
		Vector3 Dir3(Vector3 world) => inv * world;

		Vector3 palm = Dir3(hr * (HeldItem.IsLeftBone(hand) ? Vector3.Cross(g.T, g.F) : Vector3.Cross(g.F, g.T)));
		StringBuilder log = new StringBuilder();
		log.Append("Tool hold: ").Append(name).Append(" (grip frame: +y handle line / thumb side, +z knuckles, +x right; palm toward ")
			.Append(V(palm)).Append("), hand ").Append(hand.name).Append(", in your ").Append(Plugin.ToolsHand.Value.ToLowerInvariant()).Append(" hand");
		List<Transform> all = new List<Transform>(objs);
		foreach (Transform t in loose)
		{
			if (t != null && !all.Contains(t))
			{
				all.Add(t);
			}
		}
		foreach (Transform t in all)
		{
			if (t == null)
			{
				continue;
			}
			log.Append("\n  object ").Append(Util.Path(t)).Append(": at ").Append(V(In(t.position)))
				.Append(", its forward ").Append(V(Dir3(t.forward))).Append(", up ").Append(V(Dir3(t.up)))
				.Append(", scale ").Append(V(t.lossyScale));
		}
		if (HeldItem.ToolHeadInTool(out Transform headObj, out Vector3 head, out Vector3 tail, out bool learned))
		{
			log.Append("\n  long axis: head ").Append(V(In(headObj.TransformPoint(head)))).Append(", handle end ").Append(V(In(headObj.TransformPoint(tail))))
				.Append(learned ? " (head learned from the game's animation)" : " (head not learned yet: the end further from the hand)");
		}

		Directory.CreateDirectory(Dir);
		string file = Path.Combine(Dir, Safe(name) + ".obj");
		StringBuilder obj = new StringBuilder();
		obj.Append("# ").Append(name).Append(" in the grip frame (+y handle line / thumb, +z knuckles, +x right), metres\n");
		int vBase = 1;
		int meshes = 0;
		foreach (Transform t in all)
		{
			if (t == null)
			{
				continue;
			}
			foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
			{
				if (r == null || !r.enabled || r.TryCast<ParticleSystemRenderer>() != null)
				{
					continue;
				}
				Bounds lb = r.localBounds;
				SkinnedMeshRenderer sk = r.TryCast<SkinnedMeshRenderer>();
				Transform space = (sk != null && sk.rootBone != null) ? sk.rootBone : r.transform;
				Vector3 e = lb.extents;
				Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
				for (int k = 0; k < 8; k++)
				{
					Vector3 corner = lb.center + new Vector3((k & 1) != 0 ? e.x : -e.x, (k & 2) != 0 ? e.y : -e.y, (k & 4) != 0 ? e.z : -e.z);
					Vector3 q = In(space.TransformPoint(corner));
					min = Vector3.Min(min, q);
					max = Vector3.Max(max, q);
				}
				string kind = r.GetIl2CppType().Name;
				Mesh mesh = MeshOf(r, sk, out bool baked, out bool readable);
				log.Append("\n  part ").Append(Util.Path(r.transform)).Append(" [").Append(kind)
					.Append(mesh != null ? ", mesh " + mesh.name + (readable ? "" : " (not readable)") : "").Append("]: box ")
					.Append(V(min)).Append(" to ").Append(V(max));
				if (mesh == null || !readable)
				{
					continue;
				}
				try
				{
					vBase += Dump(obj, r.name, mesh, baked ? r.transform : null, r.transform, In, vBase);
					meshes++;
				}
				catch (Exception ex)
				{
					log.Append(" (mesh not written: ").Append(ex.Message).Append(')');
				}
				if (baked)
				{
					UnityEngine.Object.Destroy(mesh);
				}
			}
		}
		File.WriteAllText(file, obj.ToString());
		log.Append("\n  ").Append(meshes).Append(" mesh(es) written to ").Append(file);
		Plugin.L.LogInfo(log.ToString());
	}

	// The drawn mesh: a skinned one baked as it is posed now, else the mesh filter's.
	private static Mesh MeshOf(Renderer r, SkinnedMeshRenderer sk, out bool baked, out bool readable)
	{
		baked = false;
		readable = false;
		Mesh m = null;
		try
		{
			if (sk != null)
			{
				if (sk.sharedMesh == null)
				{
					return null;
				}
				readable = sk.sharedMesh.isReadable;
				if (!readable)
				{
					return sk.sharedMesh;
				}
				m = new Mesh();
				sk.BakeMesh(m, true);
				baked = true;
				return m;
			}
			MeshFilter mf = r.GetComponent<MeshFilter>();
			m = mf != null ? mf.sharedMesh : null;
			readable = m != null && m.isReadable;
		}
		catch
		{
			readable = false;
		}
		return m;
	}

	// Writes the mesh's vertices (and faces when all are written) in the grip frame. A baked mesh is in the renderer's
	// space with its scale applied (position and turn only), else in the renderer's local space.
	private static int Dump(StringBuilder obj, string name, Mesh mesh, Transform bakedOn, Transform local, Func<Vector3, Vector3> toGrip, int vBase)
	{
		Vector3[] verts = mesh.vertices;
		int step = verts.Length > MaxVertices ? (verts.Length + MaxVertices - 1) / MaxVertices : 1;
		obj.Append("o ").Append(Safe(name)).Append('\n');
		int written = 0;
		for (int i = 0; i < verts.Length; i += step)
		{
			Vector3 w = bakedOn != null ? bakedOn.position + bakedOn.rotation * verts[i] : local.TransformPoint(verts[i]);
			Vector3 q = toGrip(w);
			obj.Append("v ").Append(F(q.x)).Append(' ').Append(F(q.y)).Append(' ').Append(F(q.z)).Append('\n');
			written++;
		}
		if (step == 1)
		{
			int[] tris = mesh.triangles;
			for (int i = 0; i + 2 < tris.Length; i += 3)
			{
				obj.Append("f ").Append(vBase + tris[i]).Append(' ').Append(vBase + tris[i + 1]).Append(' ').Append(vBase + tris[i + 2]).Append('\n');
			}
		}
		return written;
	}

	private static string Safe(string s)
	{
		StringBuilder b = new StringBuilder();
		foreach (char c in s)
		{
			b.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
		}
		return b.ToString();
	}
}
