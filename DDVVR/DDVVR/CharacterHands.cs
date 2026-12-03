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
// left) is drawn mirrored across the plane through its handle axis (little finger to index), and HeldItem
// mirrors the tool with it.
internal static class CharacterHands
{
	private sealed class HandMesh
	{
		public Transform Bone;

		public bool LeftBone;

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

		// the same in game memory, filled directly each frame (no conversion or new arrays per frame)
		public Il2CppStructArray<Vector3> PosArr;

		public Il2CppStructArray<Vector3> NorArr;

		public Il2CppStructArray<Vector4> TanArr;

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

	// bone matrices as plain floats (rows 0..2, 4 each): Unity's Vector3 / Matrix4x4 methods are calls into the game's
	// native code here, far too slow for thousands of vertices a frame, so the skinning uses plain float maths
	private static float[] bm;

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
			if (bm == null || bm.Length != bones.Length * 12)
			{
				bm = new float[bones.Length * 12];
			}
			for (int i = 0; i < bones.Length; i++)
			{
				if (bones[i] != null)
				{
					Matrix4x4 m = bones[i].localToWorldMatrix;
					boneMats[i] = m;
					int o = i * 12;
					bm[o] = m.m00; bm[o + 1] = m.m01; bm[o + 2] = m.m02; bm[o + 3] = m.m03;
					bm[o + 4] = m.m10; bm[o + 5] = m.m11; bm[o + 6] = m.m12; bm[o + 7] = m.m13;
					bm[o + 8] = m.m20; bm[o + 9] = m.m21; bm[o + 10] = m.m22; bm[o + 11] = m.m23;
				}
			}
			foreach (HandMesh h in hands)
			{
				bool mirror = HeldItem.Mirrored(h.Bone);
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
					if (!HeldItem.HandTarget(h.Bone, out Vector3 tp, out Quaternion tr))
					{
						h.Renderer.forceRenderingOff = true;
						continue;
					}
					Matrix4x4 target = Matrix4x4.TRS(tp, tr, h.Bone.lossyScale);
					to = target * h.Bone.worldToLocalMatrix;
				}
				SkinFast(h, mirror, h.Bone.position, HeldItem.HandleAxis(h.Bone), move, to);
				h.Mesh.vertices = h.PosArr;
				h.Mesh.normals = h.NorArr;
				h.Mesh.tangents = h.TanArr;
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

	// Skinning with plain floats, written straight into the mesh's game-memory arrays.
	private static unsafe void SkinFast(HandMesh h, bool mirror, Vector3 p, Vector3 axis, bool move, Matrix4x4 to)
	{
		int count = h.Count;
		if (h.PosArr == null || h.PosArr.Length != count)
		{
			h.PosArr = new Il2CppStructArray<Vector3>(count);
			h.NorArr = new Il2CppStructArray<Vector3>(count);
			h.TanArr = new Il2CppStructArray<Vector4>(count);
		}
		// Il2Cpp array data starts after its header (object header, bounds, length)
		float* pos = (float*)(h.PosArr.Pointer + 4 * IntPtr.Size);
		float* nor = (float*)(h.NorArr.Pointer + 4 * IntPtr.Size);
		float* tan = (float*)(h.TanArr.Pointer + 4 * IntPtr.Size);
		float px = p.x, py = p.y, pz = p.z;
		float nl = (float)Math.Sqrt(axis.x * axis.x + axis.y * axis.y + axis.z * axis.z);
		float nx = 0f, ny = 0f, nz = 0f;
		if (nl > 1e-6f)
		{
			nx = axis.x / nl;
			ny = axis.y / nl;
			nz = axis.z / nl;
		}
		float t00 = to.m00, t01 = to.m01, t02 = to.m02, t03 = to.m03;
		float t10 = to.m10, t11 = to.m11, t12 = to.m12, t13 = to.m13;
		float t20 = to.m20, t21 = to.m21, t22 = to.m22, t23 = to.m23;
		float[] b = bm;
		int[] infBone = h.InfBone;
		float[] infW = h.InfW;
		Vector3[] infPos = h.InfPos;
		Vector3[] infNor = h.InfNor;
		Vector3[] infTan = h.InfTan;
		float[] tanW = h.TanW;
		for (int v = 0; v < count; v++)
		{
			float wx = 0f, wy = 0f, wz = 0f, ax = 0f, ay = 0f, az = 0f, tx = 0f, ty = 0f, tz = 0f;
			int k0 = v * Inf;
			for (int k = k0; k < k0 + Inf; k++)
			{
				float wt = infW[k];
				if (wt <= 0f)
				{
					break;
				}
				int o = infBone[k] * 12;
				Vector3 ip = infPos[k];
				Vector3 inn = infNor[k];
				Vector3 it = infTan[k];
				wx += wt * (b[o] * ip.x + b[o + 1] * ip.y + b[o + 2] * ip.z + b[o + 3]);
				wy += wt * (b[o + 4] * ip.x + b[o + 5] * ip.y + b[o + 6] * ip.z + b[o + 7]);
				wz += wt * (b[o + 8] * ip.x + b[o + 9] * ip.y + b[o + 10] * ip.z + b[o + 11]);
				ax += wt * (b[o] * inn.x + b[o + 1] * inn.y + b[o + 2] * inn.z);
				ay += wt * (b[o + 4] * inn.x + b[o + 5] * inn.y + b[o + 6] * inn.z);
				az += wt * (b[o + 8] * inn.x + b[o + 9] * inn.y + b[o + 10] * inn.z);
				tx += wt * (b[o] * it.x + b[o + 1] * it.y + b[o + 2] * it.z);
				ty += wt * (b[o + 4] * it.x + b[o + 5] * it.y + b[o + 6] * it.z);
				tz += wt * (b[o + 8] * it.x + b[o + 9] * it.y + b[o + 10] * it.z);
			}
			float tw = tanW[v];
			if (mirror)
			{
				float d = (wx - px) * nx + (wy - py) * ny + (wz - pz) * nz;
				wx -= 2f * d * nx; wy -= 2f * d * ny; wz -= 2f * d * nz;
				d = ax * nx + ay * ny + az * nz;
				ax -= 2f * d * nx; ay -= 2f * d * ny; az -= 2f * d * nz;
				d = tx * nx + ty * ny + tz * nz;
				tx -= 2f * d * nx; ty -= 2f * d * ny; tz -= 2f * d * nz;
				tw = 0f - tw;
			}
			if (move)
			{
				float x = wx, y = wy, z = wz;
				wx = t00 * x + t01 * y + t02 * z + t03;
				wy = t10 * x + t11 * y + t12 * z + t13;
				wz = t20 * x + t21 * y + t22 * z + t23;
				x = ax; y = ay; z = az;
				ax = t00 * x + t01 * y + t02 * z;
				ay = t10 * x + t11 * y + t12 * z;
				az = t20 * x + t21 * y + t22 * z;
				x = tx; y = ty; z = tz;
				tx = t00 * x + t01 * y + t02 * z;
				ty = t10 * x + t11 * y + t12 * z;
				tz = t20 * x + t21 * y + t22 * z;
			}
			float l = (float)Math.Sqrt(ax * ax + ay * ay + az * az);
			if (l > 1e-8f)
			{
				ax /= l; ay /= l; az /= l;
			}
			l = (float)Math.Sqrt(tx * tx + ty * ty + tz * tz);
			if (l > 1e-8f)
			{
				tx /= l; ty /= l; tz /= l;
			}
			int i3 = v * 3;
			pos[i3] = wx; pos[i3 + 1] = wy; pos[i3 + 2] = wz;
			nor[i3] = ax; nor[i3 + 1] = ay; nor[i3 + 2] = az;
			int i4 = v * 4;
			tan[i4] = tx; tan[i4 + 1] = ty; tan[i4 + 2] = tz; tan[i4 + 3] = tw;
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
		Vector3[] rootPos = new Vector3[roots.Count];
		int[] rootIdx = new int[roots.Count];
		for (int r = 0; r < roots.Count; r++)
		{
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
			HandMesh h = MakeHand(r, roots[r], vSide, infl, world, bn, bt, buv, bc, subTris, worldToBone, rq, nv);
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

	private static HandMesh MakeHand(int r, Transform handRoot, int[] vSide, List<KeyValuePair<int, float>>[] infl, Vector3[] world, Il2CppStructArray<Vector3> bn, Il2CppStructArray<Vector4> bt, Il2CppStructArray<Vector2> buv, Il2CppStructArray<Color> bc, Il2CppStructArray<int>[] subTris, Matrix4x4[] worldToBone, Quaternion rq, int nv)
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
