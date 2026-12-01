using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace DDVVR;

// Test: first person with the character's own hands instead of the VR hand models ([Hands] CharacterHands).
// The body is hidden in first person (Body3P). The game's combined body mesh is locked, so a snapshot of it is
// baked once (with both hands moved far away from the body, so nothing else is near them), and the vertices
// whose nearest bone is a hand / finger bone become two hand meshes. Every frame they are posed from those
// bones - so the game's finger animation (open hand, gripping a tool, holding a fish) shows - after HeldItem has
// moved the hand bones to the controllers.
// The game holds tools in the character's LEFT hand, which the mod puts on your RIGHT controller (and the
// right hand on the left one). A hand on the other side's controller is drawn mirrored, like the VR hand
// models, across the plane through its thumb-to-little-finger axis, so a fist still wraps the tool.
internal static class CharacterHands
{
	private sealed class HandMesh
	{
		public Transform Bone;

		public bool LeftBone;

		public Vector3 MirrorAxis;

		public int[] VertBone;

		public Vector3[] Pos;

		public Vector3[] Nor;

		public Vector4[] Tan;

		public Vector2[] Uv;

		public Color[] Col;

		public int[][] Tris;

		public Vector3[] OutPos;

		public Vector3[] OutNor;

		public Vector4[] OutTan;

		public GameObject Go;

		public Mesh Mesh;

		public MeshRenderer Renderer;

		public bool Mirrored;

		public int Triangles;
	}

	private const string ObjName = "DDVVR_CharacterHand";

	private static SkinnedMeshRenderer src;

	private static IntPtr builtFrom;

	private static Transform[] bones;

	private static Matrix4x4[] boneMats;

	private static readonly List<HandMesh> hands = new List<HandMesh>();

	private static float nextCheck;

	private static bool failed;

	private static bool hooked;

	private static MaterialPropertyBlock block;

	public static bool On
	{
		get
		{
			if (Plugin.CharacterHands.Value && HeldItem.Active)
			{
				return !failed;
			}
			return false;
		}
	}

	public static bool IsOurs(Transform t)
	{
		if (t != null)
		{
			return t.name.StartsWith(ObjName);
		}
		return false;
	}

	public static void Tick()
	{
		try
		{
			if (!hooked && VRRig.I != null)
			{
				hooked = true;
				VRRig.OnPoseUpdated += Pose;
			}
			if (!On)
			{
				Show(false);
				return;
			}
			float now = Time.unscaledTime;
			if (hands.Count > 0 && Alive() && now < nextCheck)
			{
				return;
			}
			nextCheck = now + 2f;
			Transform playerT = Game.PlayerT;
			if (playerT == null || HeldItem.HandBone == null)
			{
				return;
			}
			if (src == null || src.WasCollected)
			{
				src = FindBody(playerT);
				if (src == null)
				{
					return;
				}
			}
			Mesh mesh = src.sharedMesh;
			// the combined body mesh is rebuilt when the outfit changes
			if (hands.Count == 0 || !Alive() || mesh == null || mesh.Pointer != builtFrom)
			{
				Build();
			}
			if (hands.Count > 0 && !failed)
			{
				// skin colour etc. are per-renderer properties on the body
				block = block ?? new MaterialPropertyBlock();
				src.GetPropertyBlock(block);
				foreach (HandMesh h in hands)
				{
					h.Renderer.SetPropertyBlock(block);
					h.Renderer.sharedMaterials = src.sharedMaterials;
				}
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Show(false);
			Plugin.L.LogWarning("Character hands: " + ex.Message + " - switched off for this session");
		}
	}

	private static bool Alive()
	{
		foreach (HandMesh h in hands)
		{
			if (h.Go == null || h.Go.WasCollected || h.Bone == null || h.Bone.WasCollected)
			{
				return false;
			}
		}
		return true;
	}

	private static void Show(bool show)
	{
		foreach (HandMesh h in hands)
		{
			if (h.Renderer != null && !h.Renderer.WasCollected)
			{
				h.Renderer.forceRenderingOff = !show;
			}
		}
	}

	// ---------- every frame, after the hand bones are on the controllers ----------

	private static void Pose()
	{
		if (!On || hands.Count == 0)
		{
			Show(false);
			return;
		}
		try
		{
			VRRig rig = VRRig.I;
			Transform main = HeldItem.HandBone;
			for (int i = 0; i < bones.Length; i++)
			{
				if (bones[i] != null)
				{
					boneMats[i] = bones[i].localToWorldMatrix;
				}
			}
			foreach (HandMesh h in hands)
			{
				// on the main controller when it is the item hand, else on the other one
				bool onMain = main != null && h.Bone.Pointer == main.Pointer;
				Transform controller = onMain ? rig.MainHand : rig.OffHand;
				bool controllerLeft = controller != null && rig.LeftHand != null && controller.Pointer == rig.LeftHand.Pointer;
				bool mirror = h.LeftBone != controllerLeft;
				if (mirror != h.Mirrored)
				{
					h.Mirrored = mirror;
					SetTriangles(h);
				}
				Vector3 p = h.Bone.position;
				Vector3 n = h.Bone.TransformDirection(h.MirrorAxis).normalized;
				for (int v = 0; v < h.Pos.Length; v++)
				{
					Matrix4x4 m = boneMats[h.VertBone[v]];
					Vector3 w = m.MultiplyPoint3x4(h.Pos[v]);
					Vector3 nn = m.MultiplyVector(h.Nor[v]);
					Vector4 t4 = h.Tan[v];
					Vector3 t = m.MultiplyVector(new Vector3(t4.x, t4.y, t4.z));
					if (mirror)
					{
						w -= 2f * Vector3.Dot(w - p, n) * n;
						nn -= 2f * Vector3.Dot(nn, n) * n;
						t -= 2f * Vector3.Dot(t, n) * n;
						t4.w = 0f - t4.w;
					}
					h.OutPos[v] = w;
					h.OutNor[v] = nn.normalized;
					h.OutTan[v] = new Vector4(t.x, t.y, t.z, t4.w);
				}
				h.Mesh.vertices = h.OutPos;
				h.Mesh.normals = h.OutNor;
				h.Mesh.tangents = h.OutTan;
				h.Mesh.RecalculateBounds();
				h.Renderer.forceRenderingOff = false;
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Show(false);
			Plugin.L.LogWarning("Character hands: posing failed: " + ex.Message + " - switched off for this session");
		}
	}

	private static void SetTriangles(HandMesh h)
	{
		h.Mesh.subMeshCount = h.Tris.Length;
		for (int s = 0; s < h.Tris.Length; s++)
		{
			int[] src3 = h.Tris[s];
			int[] tris = new int[src3.Length];
			for (int i = 0; i + 2 < src3.Length; i += 3)
			{
				// a mirror image turns the faces inside out: swap the winding
				tris[i] = src3[i];
				tris[i + 1] = h.Mirrored ? src3[i + 2] : src3[i + 1];
				tris[i + 2] = h.Mirrored ? src3[i + 1] : src3[i + 2];
			}
			h.Mesh.SetTriangles(new Il2CppStructArray<int>(tris), s);
		}
	}

	// ---------- building the hand meshes from a snapshot of the body ----------

	private static SkinnedMeshRenderer FindBody(Transform playerT)
	{
		SkinnedMeshRenderer best = null;
		int bestHand = 0;
		foreach (SkinnedMeshRenderer r in playerT.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (r == null || r.sharedMesh == null)
			{
				continue;
			}
			if (r.name == "CombinedBody")
			{
				return r;
			}
			int hand = 0;
			Il2CppReferenceArray<Transform> bs = r.bones;
			if (bs != null)
			{
				foreach (Transform b in bs)
				{
					if (b != null && IsHandBone(b.name))
					{
						hand++;
					}
				}
			}
			if (hand > bestHand)
			{
				best = r;
				bestHand = hand;
			}
		}
		return best;
	}

	private static bool IsHandBone(string name)
	{
		string n = name.ToLowerInvariant();
		if (n.Contains("finger"))
		{
			return true;
		}
		return IsHandRoot(n);
	}

	private static bool IsHandRoot(string lower)
	{
		return lower.EndsWith(" hand") || lower.EndsWith("_hand") || lower.EndsWith("hand_l") || lower.EndsWith("hand_r");
	}

	private static bool IsLeftName(string name)
	{
		string n = " " + name.ToLowerInvariant().Replace('_', ' ').Replace('.', ' ') + " ";
		return n.Contains(" l ") || n.Contains("left");
	}

	private static void Clear()
	{
		foreach (HandMesh h in hands)
		{
			if (h.Go != null && !h.Go.WasCollected)
			{
				UnityEngine.Object.Destroy(h.Go);
			}
			if (h.Mesh != null && !h.Mesh.WasCollected)
			{
				UnityEngine.Object.Destroy(h.Mesh);
			}
		}
		hands.Clear();
	}

	private static void Build()
	{
		Clear();
		Mesh mesh = src.sharedMesh;
		Il2CppReferenceArray<Transform> bs = src.bones;
		int nb = bs.Length;
		bones = new Transform[nb];
		boneMats = new Matrix4x4[nb];
		bool[] handBone = new bool[nb];
		List<Transform> roots = new List<Transform>();
		for (int i = 0; i < nb; i++)
		{
			bones[i] = bs[i];
			handBone[i] = bones[i] != null && IsHandBone(bones[i].name);
			if (handBone[i] && IsHandRoot(bones[i].name.ToLowerInvariant()))
			{
				roots.Add(bones[i]);
			}
		}
		if (roots.Count == 0)
		{
			failed = true;
			Plugin.L.LogWarning("Character hands: no hand bones in " + src.name + " - switched off");
			return;
		}
		// Move the hands 3 m above the body for the snapshot, so only the hands themselves are near the hand
		// bones (not the clothes / armour they touched), and put them back right after.
		Transform root = src.rootBone != null ? src.rootBone : src.transform;
		Vector3[] savedP = new Vector3[roots.Count];
		Quaternion[] savedR = new Quaternion[roots.Count];
		Mesh baked = new Mesh();
		Vector3[] segA = new Vector3[nb];
		Vector3[] segB = new Vector3[nb];
		Matrix4x4[] worldToBone = new Matrix4x4[nb];
		Vector3[] axisLocal = new Vector3[roots.Count];
		for (int r = 0; r < roots.Count; r++)
		{
			savedP[r] = roots[r].position;
			savedR[r] = roots[r].rotation;
		}
		try
		{
			for (int r = 0; r < roots.Count; r++)
			{
				roots[r].position = root.position + Vector3.up * 3f + root.right * (IsLeftName(roots[r].name) ? -0.6f : 0.6f);
			}
			src.BakeMesh(baked, true);
			Segments(segA, segB);
			for (int i = 0; i < nb; i++)
			{
				worldToBone[i] = (bones[i] != null) ? bones[i].worldToLocalMatrix : Matrix4x4.identity;
			}
			for (int r = 0; r < roots.Count; r++)
			{
				axisLocal[r] = MirrorAxis(roots[r]);
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Character hands: baking failed: " + ex.Message);
		}
		finally
		{
			for (int r = 0; r < roots.Count; r++)
			{
				roots[r].SetPositionAndRotation(savedP[r], savedR[r]);
			}
		}
		Il2CppStructArray<Vector3> bv = baked.vertices;
		if (bv == null || bv.Length == 0)
		{
			failed = true;
			Plugin.L.LogWarning("Character hands: the body snapshot is empty - switched off");
			LogCandidates();
			return;
		}
		// baked vertices are in the renderer's space with its scale applied: world = position + rotation * v
		Transform rt = src.transform;
		Vector3 rp = rt.position;
		Quaternion rq = rt.rotation;
		int nv = bv.Length;
		int[] owner = new int[nv];
		Vector3[] world = new Vector3[nv];
		for (int v = 0; v < nv; v++)
		{
			Vector3 w = rp + rq * bv[v];
			world[v] = w;
			int best = -1;
			float bestD = float.MaxValue;
			for (int i = 0; i < nb; i++)
			{
				float d = SegDist(w, segA[i], segB[i]);
				if (d < bestD)
				{
					bestD = d;
					best = i;
				}
			}
			// a hand vertex: its nearest bone is a hand / finger bone, and it is close to it (0.25 m)
			owner[v] = (best >= 0 && handBone[best] && bestD < 0.0625f) ? best : (-1);
		}
		Il2CppStructArray<Vector3> bn = baked.normals;
		Il2CppStructArray<Vector4> bt = baked.tangents;
		Il2CppStructArray<Vector2> buv = baked.uv;
		Il2CppStructArray<Color> bc = baked.colors;
		int subs = baked.subMeshCount;
		Il2CppStructArray<int>[] subTris = new Il2CppStructArray<int>[subs];
		for (int s = 0; s < subs; s++)
		{
			subTris[s] = baked.GetTriangles(s);
		}
		List<string> report = new List<string>();
		for (int r = 0; r < roots.Count; r++)
		{
			HandMesh h = MakeHand(roots[r], axisLocal[r], owner, world, bn, bt, buv, bc, subTris, worldToBone, rq, nv);
			if (h != null)
			{
				hands.Add(h);
				report.Add(roots[r].name + ": " + h.Pos.Length + " vertices, " + h.Triangles + " triangles");
			}
		}
		UnityEngine.Object.Destroy(baked);
		builtFrom = mesh.Pointer;
		Plugin.L.LogInfo("Character hands from a snapshot of " + Util.Path(src.transform) + " (" + nv + " vertices): " + string.Join("; ", report));
		if (hands.Count == 0)
		{
			failed = true;
			Plugin.L.LogWarning("Character hands: no hand triangles found - switched off");
			LogCandidates();
		}
	}

	private static HandMesh MakeHand(Transform handRoot, Vector3 axis, int[] owner, Vector3[] world, Il2CppStructArray<Vector3> bn, Il2CppStructArray<Vector4> bt, Il2CppStructArray<Vector2> buv, Il2CppStructArray<Color> bc, Il2CppStructArray<int>[] subTris, Matrix4x4[] worldToBone, Quaternion rq, int nv)
	{
		int[] remap = new int[nv];
		List<int> vb = new List<int>();
		List<Vector3> pos = new List<Vector3>();
		List<Vector3> nor = new List<Vector3>();
		List<Vector4> tan = new List<Vector4>();
		List<Vector2> uv = new List<Vector2>();
		List<Color> col = new List<Color>();
		bool hasN = bn != null && bn.Length == nv;
		bool hasT = bt != null && bt.Length == nv;
		bool hasUv = buv != null && buv.Length == nv;
		bool hasC = bc != null && bc.Length == nv;
		for (int v = 0; v < nv; v++)
		{
			remap[v] = -1;
			int o = owner[v];
			if (o < 0 || (bones[o].Pointer != handRoot.Pointer && !bones[o].IsChildOf(handRoot)))
			{
				continue;
			}
			remap[v] = pos.Count;
			vb.Add(o);
			Matrix4x4 m = worldToBone[o];
			pos.Add(m.MultiplyPoint3x4(world[v]));
			nor.Add(hasN ? m.MultiplyVector(rq * bn[v]) : Vector3.up);
			if (hasT)
			{
				Vector4 t4 = bt[v];
				Vector3 t = m.MultiplyVector(rq * new Vector3(t4.x, t4.y, t4.z));
				tan.Add(new Vector4(t.x, t.y, t.z, t4.w));
			}
			else
			{
				tan.Add(new Vector4(1f, 0f, 0f, 1f));
			}
			uv.Add(hasUv ? buv[v] : Vector2.zero);
			col.Add(hasC ? bc[v] : Color.white);
		}
		if (pos.Count == 0)
		{
			return null;
		}
		int[][] tris = new int[subTris.Length][];
		int count = 0;
		for (int s = 0; s < subTris.Length; s++)
		{
			Il2CppStructArray<int> st = subTris[s];
			List<int> list = new List<int>();
			for (int t = 0; t + 2 < st.Length; t += 3)
			{
				int a = remap[st[t]];
				int b = remap[st[t + 1]];
				int c = remap[st[t + 2]];
				if (a >= 0 && b >= 0 && c >= 0)
				{
					list.Add(a);
					list.Add(b);
					list.Add(c);
				}
			}
			tris[s] = list.ToArray();
			count += list.Count / 3;
		}
		if (count == 0)
		{
			return null;
		}
		HandMesh h = new HandMesh
		{
			Bone = handRoot,
			LeftBone = IsLeftName(handRoot.name),
			MirrorAxis = axis,
			VertBone = vb.ToArray(),
			Pos = pos.ToArray(),
			Nor = nor.ToArray(),
			Tan = tan.ToArray(),
			Uv = uv.ToArray(),
			Col = col.ToArray(),
			Tris = tris,
			Triangles = count
		};
		h.OutPos = new Vector3[h.Pos.Length];
		h.OutNor = new Vector3[h.Pos.Length];
		h.OutTan = new Vector4[h.Pos.Length];
		h.Go = new GameObject(ObjName + (h.LeftBone ? "L" : "R"));
		h.Go.layer = src.gameObject.layer;
		h.Mesh = new Mesh();
		h.Mesh.name = h.Go.name;
		h.Mesh.MarkDynamic();
		h.Mesh.indexFormat = (h.Pos.Length > 65000) ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
		h.Mesh.vertices = h.Pos;
		h.Mesh.uv = h.Uv;
		h.Mesh.colors = h.Col;
		SetTriangles(h);
		h.Go.AddComponent<MeshFilter>().sharedMesh = h.Mesh;
		h.Renderer = h.Go.AddComponent<MeshRenderer>();
		h.Renderer.sharedMaterials = src.sharedMaterials;
		h.Renderer.forceRenderingOff = true;
		return h;
	}

	// The axis a hand is mirrored across (in the hand bone's space): from the thumb side to the little-finger
	// side, at right angles to the fingers.
	private static Vector3 MirrorAxis(Transform hand)
	{
		Vector3 fingers = Vector3.zero;
		Vector3 thumb = Vector3.zero;
		int n = 0;
		for (int c = 0; c < hand.childCount; c++)
		{
			Transform ch = hand.GetChild(c);
			string lower = ch.name.ToLowerInvariant();
			if (!lower.Contains("finger"))
			{
				continue;
			}
			Vector3 d = ch.position - hand.position;
			if (lower.EndsWith("finger0") || lower.Contains("thumb"))
			{
				thumb = d;
			}
			else
			{
				fingers += d;
				n++;
			}
		}
		if (n > 0 && thumb != Vector3.zero)
		{
			Vector3 f = (fingers / n).normalized;
			Vector3 side = thumb - Vector3.Dot(thumb, f) * f;
			if (side.sqrMagnitude > 1e-8f)
			{
				return hand.InverseTransformDirection(side.normalized);
			}
		}
		return Vector3.forward;
	}

	// Each bone as a line segment from its joint to the middle of its child joints (a point if it has none).
	private static void Segments(Vector3[] a, Vector3[] b)
	{
		HashSet<IntPtr> set = new HashSet<IntPtr>();
		foreach (Transform t in bones)
		{
			if (t != null)
			{
				set.Add(t.Pointer);
			}
		}
		for (int i = 0; i < bones.Length; i++)
		{
			Transform t = bones[i];
			if (t == null)
			{
				a[i] = (b[i] = new Vector3(1e6f, 1e6f, 1e6f));
				continue;
			}
			a[i] = t.position;
			Vector3 sum = Vector3.zero;
			int n = 0;
			for (int c = 0; c < t.childCount; c++)
			{
				Transform ch = t.GetChild(c);
				if (set.Contains(ch.Pointer))
				{
					sum += ch.position;
					n++;
				}
			}
			b[i] = (n > 0) ? (sum / n) : a[i];
		}
	}

	private static float SegDist(Vector3 p, Vector3 a, Vector3 b)
	{
		Vector3 ab = b - a;
		float len = ab.sqrMagnitude;
		float t = (len > 1e-10f) ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / len) : 0f;
		return (p - (a + ab * t)).sqrMagnitude;
	}

	// If nothing works: which of the avatar's meshes could be read instead (for the next try)?
	private static void LogCandidates()
	{
		try
		{
			System.Text.StringBuilder sb = new System.Text.StringBuilder("Character hands: avatar meshes:");
			foreach (SkinnedMeshRenderer r in Game.PlayerT.GetComponentsInChildren<SkinnedMeshRenderer>(true))
			{
				Mesh m = (r != null) ? r.sharedMesh : null;
				if (m != null)
				{
					sb.Append("\n  ").Append(Util.Path(r.transform)).Append(" mesh '").Append(m.name).Append("' ")
						.Append(m.vertexCount)
						.Append(" vertices, readable ")
						.Append(m.isReadable);
				}
			}
			Plugin.L.LogInfo(sb.ToString());
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Character hands: mesh list failed: " + ex.Message);
		}
	}
}
