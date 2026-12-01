using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace DDVVR;

// First person with the character's own hands instead of the VR hand models ([Hands] CharacterHands).
// The body is hidden in first person (Body3P). The game's combined body mesh is locked (no skin weights to
// read), so they are measured: a snapshot of the body is baked, then each hand / finger / forearm bone in turn
// is moved 1 m (its children kept in place) and baked again - how far a vertex moved is its weight on that
// bone. Vertices on a hand, plus a short piece of the forearm, become two hand meshes, skinned here on the
// CPU from those weights (forearm weight rides on the hand), so the game's finger animation (open hand,
// gripping a tool) shows with nothing stretched and nothing else (armour, clothes) picked up.
// In play HeldItem puts the hand bones on the controllers ([Hands] ToolsHand) and the meshes follow the bones.
// In the game's menus the skeleton is left alone and the meshes are drawn on the controllers instead.
// A hand on the other side's controller (tools in your right hand: the game holds them in the character's
// left) is drawn mirrored across the plane through its thumb-to-little-finger axis, so a fist still wraps
// the tool.
internal static class CharacterHands
{
	private sealed class HandMesh
	{
		public Transform Bone;

		public bool LeftBone;

		public Vector3 MirrorAxis;

		// Inf influences per vertex: bone index, weight, and the vertex in that bone's space
		public int[] InfBone;

		public float[] InfW;

		public Vector3[] InfPos;

		public Vector3[] InfNor;

		public Vector3[] InfTan;

		public float[] TanW;

		public int[][] Tris;

		public Vector3[] OutPos;

		public Vector3[] OutNor;

		public Vector4[] OutTan;

		public GameObject Go;

		public Mesh Mesh;

		public MeshRenderer Renderer;

		public bool Mirrored;

		public int Triangles;

		public int Count => OutPos.Length;
	}

	private const string ObjName = "DDVVR_CharacterHand";

	private const int Inf = 4;

	// how much forearm comes along with the hand (metres from the wrist)
	private const float ForearmLength = 0.14f;

	private static SkinnedMeshRenderer src;

	private static IntPtr builtFrom;

	private static Transform[] bones;

	private static Matrix4x4[] boneMats;

	private static readonly List<HandMesh> hands = new List<HandMesh>();

	private static float nextCheck;

	private static bool failed;

	private static bool hooked;

	private static MaterialPropertyBlock block;

	// In play: the hand bones are on the controllers (HeldItem).
	private static bool Live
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

	// In the game's menus (first person view chosen): drawn on the controllers, the skeleton is left alone.
	private static bool InMenu
	{
		get
		{
			if (Plugin.CharacterHands.Value && !failed && VRRig.Ready && Game.MenuContext && Plugin.ViewMode.Value == "FirstPerson" && Game.PlayerT != null && HeldItem.Hand != null)
			{
				return hands.Count > 0;
			}
			return false;
		}
	}

	public static bool On => Live || InMenu;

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
			if (!Live)
			{
				if (!InMenu)
				{
					Show(false);
				}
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
		bool live = Live;
		if ((!live && !InMenu) || hands.Count == 0 || !Alive())
		{
			Show(false);
			return;
		}
		try
		{
			for (int i = 0; i < bones.Length; i++)
			{
				if (bones[i] != null)
				{
					boneMats[i] = bones[i].localToWorldMatrix;
				}
			}
			foreach (HandMesh h in hands)
			{
				bool mirror = h.LeftBone != HeldItem.OnLeftController(h.Bone);
				if (mirror != h.Mirrored)
				{
					h.Mirrored = mirror;
					SetTriangles(h);
				}
				// in menus: carry the hand, as the game poses it, over to its controller
				bool move = !live;
				Matrix4x4 to = Matrix4x4.identity;
				if (move)
				{
					Transform c = HeldItem.ControllerFor(h.Bone);
					if (c == null)
					{
						h.Renderer.forceRenderingOff = true;
						continue;
					}
					float[] o = HeldItem.HandOffset(h.Bone);
					Matrix4x4 target = Matrix4x4.TRS(c.position + c.rotation * new Vector3(o[0], o[1], o[2]), c.rotation * Quaternion.Euler(o[3], o[4], o[5]), h.Bone.lossyScale);
					to = target * h.Bone.worldToLocalMatrix;
				}
				Vector3 p = h.Bone.position;
				Vector3 n = h.Bone.TransformDirection(h.MirrorAxis).normalized;
				int count = h.Count;
				for (int v = 0; v < count; v++)
				{
					Vector3 w = Vector3.zero;
					Vector3 nn = Vector3.zero;
					Vector3 t = Vector3.zero;
					int k0 = v * Inf;
					for (int k = k0; k < k0 + Inf; k++)
					{
						float wt = h.InfW[k];
						if (wt <= 0f)
						{
							break;
						}
						Matrix4x4 m = boneMats[h.InfBone[k]];
						w += wt * m.MultiplyPoint3x4(h.InfPos[k]);
						nn += wt * m.MultiplyVector(h.InfNor[k]);
						t += wt * m.MultiplyVector(h.InfTan[k]);
					}
					float tw = h.TanW[v];
					if (mirror)
					{
						w -= 2f * Vector3.Dot(w - p, n) * n;
						nn -= 2f * Vector3.Dot(nn, n) * n;
						t -= 2f * Vector3.Dot(t, n) * n;
						tw = 0f - tw;
					}
					if (move)
					{
						w = to.MultiplyPoint3x4(w);
						nn = to.MultiplyVector(nn);
						t = to.MultiplyVector(t);
					}
					h.OutPos[v] = w;
					h.OutNor[v] = nn.normalized;
					t.Normalize();
					h.OutTan[v] = new Vector4(t.x, t.y, t.z, tw);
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

	// ---------- building the hand meshes ----------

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
					if (b != null && b.name.ToLowerInvariant().Contains("finger"))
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
		List<Transform> roots = new List<Transform>();
		for (int i = 0; i < nb; i++)
		{
			bones[i] = bs[i];
			if (bones[i] != null && IsHandRoot(bones[i].name.ToLowerInvariant()))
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
		// Which hand each bone belongs to (-1 = none), and whether it is a forearm bone of that side.
		int[] side = new int[nb];
		bool[] fore = new bool[nb];
		List<int> measure = new List<int>();
		for (int i = 0; i < nb; i++)
		{
			side[i] = -1;
			Transform b = bones[i];
			if (b == null)
			{
				continue;
			}
			for (int r = 0; r < roots.Count; r++)
			{
				if (b.Pointer == roots[r].Pointer || b.IsChildOf(roots[r]))
				{
					side[i] = r;
					break;
				}
			}
			if (side[i] < 0 && b.name.ToLowerInvariant().Contains("fore"))
			{
				bool left = IsLeftName(b.name);
				for (int r = 0; r < roots.Count; r++)
				{
					if (IsLeftName(roots[r].name) == left)
					{
						side[i] = r;
						fore[i] = true;
						break;
					}
				}
			}
			if (side[i] >= 0)
			{
				measure.Add(i);
			}
		}
		Transform rt = src.transform;
		Vector3 rp = rt.position;
		Quaternion rq = rt.rotation;
		Mesh baked = new Mesh();
		src.BakeMesh(baked, true);
		Il2CppStructArray<Vector3> bv = baked.vertices;
		if (bv == null || bv.Length == 0)
		{
			failed = true;
			UnityEngine.Object.Destroy(baked);
			Plugin.L.LogWarning("Character hands: the body snapshot is empty - switched off");
			LogCandidates();
			return;
		}
		int nv = bv.Length;
		// candidates: vertices within 40 cm of a hand
		List<int> cand = new List<int>();
		Vector3[] world = new Vector3[nv];
		for (int v = 0; v < nv; v++)
		{
			Vector3 w = rp + rq * bv[v];
			world[v] = w;
			foreach (Transform r in roots)
			{
				if ((w - r.position).sqrMagnitude < 0.16f)
				{
					cand.Add(v);
					break;
				}
			}
		}
		Matrix4x4[] worldToBone = new Matrix4x4[nb];
		for (int i = 0; i < nb; i++)
		{
			worldToBone[i] = (bones[i] != null) ? bones[i].worldToLocalMatrix : Matrix4x4.identity;
		}
		Vector3[] axisLocal = new Vector3[roots.Count];
		Vector3[] rootPos = new Vector3[roots.Count];
		int[] rootIdx = new int[roots.Count];
		for (int r = 0; r < roots.Count; r++)
		{
			axisLocal[r] = MirrorAxis(roots[r]);
			rootPos[r] = roots[r].position;
			rootIdx[r] = Array.IndexOf(bones, roots[r]);
		}
		// weights[c, j] = weight of candidate c on measured bone j
		int nc = cand.Count;
		float[,] weights = new float[nc, measure.Count];
		for (int j = 0; j < measure.Count; j++)
		{
			MeasureBone(bones[measure[j]], cand, world, rq, weights, j);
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
		// Each candidate: which hand it belongs to and its influences (forearm and anything else -> the hand).
		int[] vSide = new int[nv];
		for (int v = 0; v < nv; v++)
		{
			vSide[v] = -1;
		}
		List<KeyValuePair<int, float>>[] infl = new List<KeyValuePair<int, float>>[nv];
		for (int c = 0; c < nc; c++)
		{
			int v = cand[c];
			float[] hand = new float[roots.Count];
			float[] arm = new float[roots.Count];
			for (int j = 0; j < measure.Count; j++)
			{
				float wt = weights[c, j];
				if (wt < 0.01f)
				{
					continue;
				}
				int i = measure[j];
				if (fore[i])
				{
					arm[side[i]] += wt;
				}
				else
				{
					hand[side[i]] += wt;
				}
			}
			int best = -1;
			float bestW = 0f;
			for (int r = 0; r < roots.Count; r++)
			{
				float sum = hand[r] + arm[r];
				if (sum > bestW)
				{
					bestW = sum;
					best = r;
				}
			}
			if (best < 0 || rootIdx[best] < 0)
			{
				continue;
			}
			bool onHand = hand[best] >= 0.02f;
			bool onArm = arm[best] >= 0.02f && (world[v] - rootPos[best]).magnitude < ForearmLength;
			if (!onHand && !onArm)
			{
				continue;
			}
			List<KeyValuePair<int, float>> list = new List<KeyValuePair<int, float>>();
			float handSum = 0f;
			for (int j = 0; j < measure.Count; j++)
			{
				int i = measure[j];
				float wt = weights[c, j];
				if (wt >= 0.01f && !fore[i] && side[i] == best)
				{
					list.Add(new KeyValuePair<int, float>(i, wt));
					handSum += wt;
				}
			}
			// whatever is not on the hand / fingers (the forearm piece) moves with the hand itself
			float rest = Mathf.Max(0f, 1f - handSum);
			if (rest > 0.001f)
			{
				int ri = rootIdx[best];
				int at = list.FindIndex(e => e.Key == ri);
				if (at >= 0)
				{
					list[at] = new KeyValuePair<int, float>(ri, list[at].Value + rest);
				}
				else
				{
					list.Add(new KeyValuePair<int, float>(ri, rest));
				}
			}
			list.Sort((a, b) => b.Value.CompareTo(a.Value));
			if (list.Count > Inf)
			{
				list.RemoveRange(Inf, list.Count - Inf);
			}
			float total = 0f;
			foreach (KeyValuePair<int, float> e in list)
			{
				total += e.Value;
			}
			for (int e = 0; e < list.Count; e++)
			{
				list[e] = new KeyValuePair<int, float>(list[e].Key, list[e].Value / total);
			}
			vSide[v] = best;
			infl[v] = list;
		}
		List<string> report = new List<string>();
		for (int r = 0; r < roots.Count; r++)
		{
			HandMesh h = MakeHand(r, roots[r], axisLocal[r], vSide, infl, world, bn, bt, buv, bc, subTris, worldToBone, rq, nv);
			if (h != null)
			{
				hands.Add(h);
				report.Add(roots[r].name + ": " + h.Count + " vertices, " + h.Triangles + " triangles");
			}
		}
		UnityEngine.Object.Destroy(baked);
		builtFrom = mesh.Pointer;
		Plugin.L.LogInfo("Character hands from " + Util.Path(src.transform) + " (" + nv + " vertices, " + measure.Count + " bones measured): " + string.Join("; ", report));
		if (hands.Count == 0)
		{
			failed = true;
			Plugin.L.LogWarning("Character hands: no hand triangles found - switched off");
			LogCandidates();
		}
	}

	// Moves one bone 1 m up (its children stay where they are), bakes, and reads how far each candidate moved
	// with it: with linear skinning that distance is the vertex's weight on the bone.
	private static void MeasureBone(Transform b, List<int> cand, Vector3[] world, Quaternion rq, float[,] weights, int j)
	{
		int cc = b.childCount;
		Transform[] kids = new Transform[cc];
		Vector3[] kp = new Vector3[cc];
		Quaternion[] kr = new Quaternion[cc];
		for (int c = 0; c < cc; c++)
		{
			kids[c] = b.GetChild(c);
			kp[c] = kids[c].position;
			kr[c] = kids[c].rotation;
		}
		Vector3 saved = b.position;
		Mesh moved = new Mesh();
		try
		{
			b.position = saved + Vector3.up;
			for (int c = 0; c < cc; c++)
			{
				kids[c].SetPositionAndRotation(kp[c], kr[c]);
			}
			src.BakeMesh(moved, true);
		}
		finally
		{
			b.position = saved;
			for (int c = 0; c < cc; c++)
			{
				kids[c].SetPositionAndRotation(kp[c], kr[c]);
			}
		}
		Il2CppStructArray<Vector3> mv = moved.vertices;
		if (mv != null && mv.Length == world.Length)
		{
			Vector3 rp = src.transform.position;
			for (int c = 0; c < cand.Count; c++)
			{
				int v = cand[c];
				Vector3 w = rp + rq * mv[v];
				weights[c, j] = Mathf.Clamp01(w.y - world[v].y);
			}
		}
		UnityEngine.Object.Destroy(moved);
	}

	private static HandMesh MakeHand(int r, Transform handRoot, Vector3 axis, int[] vSide, List<KeyValuePair<int, float>>[] infl, Vector3[] world, Il2CppStructArray<Vector3> bn, Il2CppStructArray<Vector4> bt, Il2CppStructArray<Vector2> buv, Il2CppStructArray<Color> bc, Il2CppStructArray<int>[] subTris, Matrix4x4[] worldToBone, Quaternion rq, int nv)
	{
		int[] remap = new int[nv];
		List<int> verts = new List<int>();
		for (int v = 0; v < nv; v++)
		{
			remap[v] = -1;
			if (vSide[v] == r)
			{
				remap[v] = verts.Count;
				verts.Add(v);
			}
		}
		if (verts.Count == 0)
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
		bool hasN = bn != null && bn.Length == nv;
		bool hasT = bt != null && bt.Length == nv;
		bool hasUv = buv != null && buv.Length == nv;
		bool hasC = bc != null && bc.Length == nv;
		int n = verts.Count;
		HandMesh h = new HandMesh
		{
			Bone = handRoot,
			LeftBone = IsLeftName(handRoot.name),
			MirrorAxis = axis,
			InfBone = new int[n * Inf],
			InfW = new float[n * Inf],
			InfPos = new Vector3[n * Inf],
			InfNor = new Vector3[n * Inf],
			InfTan = new Vector3[n * Inf],
			TanW = new float[n],
			Tris = tris,
			Triangles = count,
			OutPos = new Vector3[n],
			OutNor = new Vector3[n],
			OutTan = new Vector4[n]
		};
		Vector2[] uv = new Vector2[n];
		Color[] col = new Color[n];
		for (int i = 0; i < n; i++)
		{
			int v = verts[i];
			Vector3 wn = hasN ? (rq * bn[v]) : Vector3.up;
			Vector4 t4 = hasT ? bt[v] : new Vector4(1f, 0f, 0f, 1f);
			Vector3 wt = rq * new Vector3(t4.x, t4.y, t4.z);
			h.TanW[i] = t4.w;
			List<KeyValuePair<int, float>> list = infl[v];
			for (int k = 0; k < list.Count; k++)
			{
				int at = i * Inf + k;
				Matrix4x4 m = worldToBone[list[k].Key];
				h.InfBone[at] = list[k].Key;
				h.InfW[at] = list[k].Value;
				h.InfPos[at] = m.MultiplyPoint3x4(world[v]);
				h.InfNor[at] = m.MultiplyVector(wn);
				h.InfTan[at] = m.MultiplyVector(wt);
			}
			h.OutPos[i] = world[v];
			uv[i] = hasUv ? buv[v] : Vector2.zero;
			col[i] = hasC ? bc[v] : Color.white;
		}
		h.Go = new GameObject(ObjName + (h.LeftBone ? "L" : "R"));
		h.Go.layer = src.gameObject.layer;
		h.Mesh = new Mesh();
		h.Mesh.name = h.Go.name;
		h.Mesh.MarkDynamic();
		h.Mesh.indexFormat = (n > 65000) ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
		h.Mesh.vertices = h.OutPos;
		h.Mesh.uv = uv;
		h.Mesh.colors = col;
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
