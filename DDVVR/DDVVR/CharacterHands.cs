using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace DDVVR;

// Test: first person with the character's own hands instead of the VR hand models ([Hands] CharacterHands).
// The body is hidden in first person (Body3P); this draws a copy of the body mesh that keeps only the
// hands, on the real skeleton, so the game's finger animation (open hand, gripping a tool, holding a fish)
// shows on it. HeldItem moves both hand bones to the controllers.
internal static class CharacterHands
{
	private const string CopyName = "DDVVR_CharacterHands";

	private static SkinnedMeshRenderer src;

	private static SkinnedMeshRenderer copy;

	private static IntPtr builtFrom;

	private static float nextCheck;

	private static bool failed;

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
			return t.name == CopyName;
		}
		return false;
	}

	public static void Tick()
	{
		try
		{
			if (!On)
			{
				Show(false);
				return;
			}
			float now = Time.unscaledTime;
			if (copy != null && !copy.WasCollected && now < nextCheck)
			{
				return;
			}
			nextCheck = now + 2f;
			Transform playerT = Game.PlayerT;
			if (playerT == null)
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
			if (copy == null || copy.WasCollected || mesh == null || mesh.Pointer != builtFrom)
			{
				Build();
			}
			if (copy != null && !failed)
			{
				// skin colour etc. are per-renderer properties on the body
				block = block ?? new MaterialPropertyBlock();
				src.GetPropertyBlock(block);
				copy.SetPropertyBlock(block);
				Show(true);
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Plugin.L.LogWarning("Character hands: " + ex.Message + " - switched off for this session");
		}
	}

	private static void Show(bool show)
	{
		if (copy != null && !copy.WasCollected)
		{
			copy.forceRenderingOff = !show;
		}
	}

	private static SkinnedMeshRenderer FindBody(Transform playerT)
	{
		SkinnedMeshRenderer best = null;
		int bestHand = 0;
		foreach (SkinnedMeshRenderer r in playerT.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (r == null || IsOurs(r.transform) || r.sharedMesh == null)
			{
				continue;
			}
			if (r.name == "CombinedBody")
			{
				return r;
			}
			int hand = 0;
			Il2CppReferenceArray<Transform> bones = r.bones;
			if (bones != null)
			{
				foreach (Transform b in bones)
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
		return n.EndsWith(" hand") || n.EndsWith("_hand") || n.EndsWith("hand_l") || n.EndsWith("hand_r");
	}

	private static void Build()
	{
		Mesh mesh = src.sharedMesh;
		Il2CppReferenceArray<Transform> bones = src.bones;
		bool[] handBone = new bool[bones.Length];
		List<string> names = new List<string>();
		for (int i = 0; i < bones.Length; i++)
		{
			handBone[i] = bones[i] != null && IsHandBone(bones[i].name);
			if (handBone[i])
			{
				names.Add(bones[i].name);
			}
		}
		Mesh hands;
		int kept;
		string how;
		if (mesh.isReadable)
		{
			hands = FromWeights(mesh, handBone, out kept);
			how = "skin weights";
		}
		else
		{
			// The game combines the body at runtime and then locks the mesh data. A baked snapshot of the
			// current pose can be read: pick the hand triangles by distance to the bones and skin them anew.
			hands = FromSnapshot(bones, handBone, out kept);
			how = "baked snapshot";
			if (hands == null)
			{
				failed = true;
				Plugin.L.LogWarning("Character hands: the body mesh " + src.name + " can't be read or baked - switched off");
				LogCandidates();
				return;
			}
		}
		if (copy == null || copy.WasCollected)
		{
			GameObject go = new GameObject(CopyName);
			go.transform.SetParent(src.transform.parent, false);
			copy = go.AddComponent<SkinnedMeshRenderer>();
		}
		Transform ct = copy.transform;
		ct.localPosition = src.transform.localPosition;
		ct.localRotation = src.transform.localRotation;
		ct.localScale = src.transform.localScale;
		copy.gameObject.layer = src.gameObject.layer;
		copy.sharedMesh = hands;
		copy.bones = bones;
		copy.rootBone = src.rootBone;
		copy.sharedMaterials = src.sharedMaterials;
		copy.quality = src.quality;
		copy.localBounds = src.localBounds;
		copy.updateWhenOffscreen = true;
		builtFrom = mesh.Pointer;
		Plugin.L.LogInfo("Character hands (" + how + "): " + kept + " triangles from " + Util.Path(src.transform) + " (" + mesh.vertexCount + " vertices, " + mesh.subMeshCount + " parts), hand bones: " + string.Join(", ", names));
		if (kept == 0)
		{
			failed = true;
			Plugin.L.LogWarning("Character hands: no hand triangles found - switched off");
			LogCandidates();
		}
	}

	private static Mesh FromWeights(Mesh mesh, bool[] handBone, out int kept)
	{
		// keep vertices that are mostly moved by the hand / finger bones
		Il2CppStructArray<BoneWeight> weights = mesh.boneWeights;
		bool[] keep = new bool[weights.Length];
		for (int v = 0; v < weights.Length; v++)
		{
			BoneWeight w = weights[v];
			float h = 0f;
			if (Hand(handBone, w.boneIndex0))
			{
				h += w.weight0;
			}
			if (Hand(handBone, w.boneIndex1))
			{
				h += w.weight1;
			}
			if (Hand(handBone, w.boneIndex2))
			{
				h += w.weight2;
			}
			if (Hand(handBone, w.boneIndex3))
			{
				h += w.weight3;
			}
			keep[v] = h >= 0.5f;
		}
		Mesh hands = UnityEngine.Object.Instantiate(mesh);
		hands.name = CopyName;
		kept = 0;
		for (int s = 0; s < mesh.subMeshCount; s++)
		{
			Il2CppStructArray<int> tris = mesh.GetTriangles(s);
			List<int> list = new List<int>();
			for (int t = 0; t + 2 < tris.Length; t += 3)
			{
				int a = tris[t], b = tris[t + 1], c = tris[t + 2];
				if (keep[a] && keep[b] && keep[c])
				{
					list.Add(a);
					list.Add(b);
					list.Add(c);
				}
			}
			kept += list.Count / 3;
			hands.SetTriangles(new Il2CppStructArray<int>(list.ToArray()), s);
		}
		return hands;
	}

	// Each bone as a line segment from its joint to the middle of its child joints (a point if it has none).
	private static void Segments(Il2CppReferenceArray<Transform> bones, Vector3[] a, Vector3[] b)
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

	private static Mesh FromSnapshot(Il2CppReferenceArray<Transform> bones, bool[] handBone, out int kept)
	{
		kept = 0;
		Mesh baked = new Mesh();
		try
		{
			src.BakeMesh(baked, true);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Character hands: baking failed: " + ex.Message);
			return null;
		}
		Il2CppStructArray<Vector3> bv = baked.vertices;
		if (bv == null || bv.Length == 0)
		{
			Plugin.L.LogWarning("Character hands: the baked snapshot is empty");
			return null;
		}
		// baked vertices are in the renderer's space with its scale applied: world = position + rotation * v
		Transform rt = src.transform;
		Vector3 rp = rt.position;
		Quaternion rr = rt.rotation;
		int nb = bones.Length;
		Vector3[] segA = new Vector3[nb];
		Vector3[] segB = new Vector3[nb];
		Segments(bones, segA, segB);
		int nv = bv.Length;
		int[] owner = new int[nv];
		Vector3[] world = new Vector3[nv];
		for (int v = 0; v < nv; v++)
		{
			Vector3 w = rp + rr * bv[v];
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
			// a vertex belongs to the hand when its nearest bone is a hand / finger bone (cuts at the wrist)
			owner[v] = (best >= 0 && handBone[best]) ? best : (-1);
		}
		// a new mesh with only the hand vertices, in the copy's space (placed like the body renderer), each
		// skinned to its nearest hand / finger bone
		Il2CppStructArray<Vector3> bn = baked.normals;
		Il2CppStructArray<Vector4> btan = baked.tangents;
		Il2CppStructArray<Vector2> uvA = baked.uv;
		Il2CppStructArray<Vector2> uvB = baked.uv2;
		Il2CppStructArray<Vector2> uvC = baked.uv3;
		Il2CppStructArray<Vector2> uvD = baked.uv4;
		Il2CppStructArray<Color> col = baked.colors;
		Matrix4x4 toLocal = rt.worldToLocalMatrix;
		int[] remap = new int[nv];
		List<Vector3> pos = new List<Vector3>();
		List<Vector3> nor = new List<Vector3>();
		List<Vector4> tan = new List<Vector4>();
		List<Vector2> u0 = new List<Vector2>();
		List<Vector2> u1 = new List<Vector2>();
		List<Vector2> u2 = new List<Vector2>();
		List<Vector2> u3 = new List<Vector2>();
		List<Color> cl = new List<Color>();
		List<BoneWeight> bw = new List<BoneWeight>();
		for (int v = 0; v < nv; v++)
		{
			remap[v] = -1;
			if (owner[v] < 0)
			{
				continue;
			}
			remap[v] = pos.Count;
			pos.Add(toLocal.MultiplyPoint3x4(world[v]));
			if (bn != null && bn.Length == nv)
			{
				nor.Add(toLocal.MultiplyVector(rr * bn[v]).normalized);
			}
			if (btan != null && btan.Length == nv)
			{
				Vector4 t4 = btan[v];
				Vector3 t3 = toLocal.MultiplyVector(rr * new Vector3(t4.x, t4.y, t4.z)).normalized;
				tan.Add(new Vector4(t3.x, t3.y, t3.z, t4.w));
			}
			if (uvA != null && uvA.Length == nv)
			{
				u0.Add(uvA[v]);
			}
			if (uvB != null && uvB.Length == nv)
			{
				u1.Add(uvB[v]);
			}
			if (uvC != null && uvC.Length == nv)
			{
				u2.Add(uvC[v]);
			}
			if (uvD != null && uvD.Length == nv)
			{
				u3.Add(uvD[v]);
			}
			if (col != null && col.Length == nv)
			{
				cl.Add(col[v]);
			}
			BoneWeight one = default(BoneWeight);
			one.boneIndex0 = owner[v];
			one.weight0 = 1f;
			bw.Add(one);
		}
		Mesh hands = new Mesh();
		hands.name = CopyName;
		if (pos.Count == 0)
		{
			UnityEngine.Object.Destroy(baked);
			return hands;
		}
		hands.indexFormat = (pos.Count > 65000) ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
		hands.vertices = pos.ToArray();
		if (nor.Count == pos.Count)
		{
			hands.normals = nor.ToArray();
		}
		if (tan.Count == pos.Count)
		{
			hands.tangents = tan.ToArray();
		}
		if (u0.Count == pos.Count)
		{
			hands.uv = u0.ToArray();
		}
		if (u1.Count == pos.Count)
		{
			hands.uv2 = u1.ToArray();
		}
		if (u2.Count == pos.Count)
		{
			hands.uv3 = u2.ToArray();
		}
		if (u3.Count == pos.Count)
		{
			hands.uv4 = u3.ToArray();
		}
		if (cl.Count == pos.Count)
		{
			hands.colors = cl.ToArray();
		}
		hands.boneWeights = bw.ToArray();
		// bind poses: the bones as they are now, relative to the copy (placed like the body renderer)
		Matrix4x4 rendererToWorld = rt.localToWorldMatrix;
		Matrix4x4[] bind = new Matrix4x4[nb];
		for (int i = 0; i < nb; i++)
		{
			bind[i] = (bones[i] != null) ? (bones[i].worldToLocalMatrix * rendererToWorld) : Matrix4x4.identity;
		}
		hands.bindposes = bind;
		int subs = baked.subMeshCount;
		hands.subMeshCount = subs;
		for (int s = 0; s < subs; s++)
		{
			Il2CppStructArray<int> tris = baked.GetTriangles(s);
			List<int> list = new List<int>();
			for (int t = 0; t + 2 < tris.Length; t += 3)
			{
				int a = remap[tris[t]];
				int b = remap[tris[t + 1]];
				int c = remap[tris[t + 2]];
				if (a >= 0 && b >= 0 && c >= 0)
				{
					list.Add(a);
					list.Add(b);
					list.Add(c);
				}
			}
			kept += list.Count / 3;
			hands.SetTriangles(new Il2CppStructArray<int>(list.ToArray()), s);
		}
		hands.RecalculateBounds();
		UnityEngine.Object.Destroy(baked);
		return hands;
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
			int n = 0;
			foreach (Mesh m in Resources.FindObjectsOfTypeAll<Mesh>())
			{
				string lower = (m != null) ? m.name.ToLowerInvariant() : "";
				if ((lower.Contains("hand") || lower.Contains("glove") || lower.Contains("body") || lower.Contains("arm")) && n++ < 40)
				{
					sb.Append("\n  loaded mesh '").Append(m.name).Append("' ").Append(m.vertexCount)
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

	private static bool Hand(bool[] handBone, int i)
	{
		if (i >= 0 && i < handBone.Length)
		{
			return handBone[i];
		}
		return false;
	}
}
