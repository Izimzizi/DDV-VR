using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Mdl.Avatar;
using UnityEngine;

namespace DDVVR;

// The grabbed fishing rod with a reel that turns ([Hands] TwoHandedReel). The rod model is one skinned mesh
// (FishingRod_lod0) with no reel bone, and it is locked (not readable). As for the character hands, it is read
// from snapshots: baked once, then each rod bone in turn moved 1 m and baked again - how far a vertex moved is
// its weight on that bone. From that, two copies are drawn instead of the game's rod:
//  - the rod without the reel: a skinned mesh on the game's own rod bones and bind poses with the measured
//    weights, so it bends with the cast animation like the original (skinned by Unity, nothing per frame);
//  - the reel alone (the model's separate pieces that reach more than ReelCut off the rod's line), on the
//    handle, turned round its axle by ToolReel's crank: the axle the reel's flat discs face along (else square
//    to the rod and the reel's side). A reel piece touching the rod (its foot) stays on the rod.
// The game's renderer stays enabled (it is only not drawn), so everything that looks at the rod still finds it.
internal static class RodModel
{
	private const float ReelCut = 0.035f;

	private const string ObjName = "DDVVR_Rod";

	private static SkinnedMeshRenderer src;

	private static IntPtr builtFor;

	private static IntPtr failedFor;

	private static GameObject copyGo;

	private static SkinnedMeshRenderer copy;

	private static Mesh copyMesh;

	private static GameObject reelRoot;

	private static Transform spinner;

	private static Mesh reelMesh;

	private static MeshRenderer reelR;

	private static Transform builtHandle;

	// the reel's centre and axle in the handle's space
	private static Vector3 reelCenter;

	private static Vector3 reelAxle;

	private static int shownFrame = -10;

	private static MaterialPropertyBlock block;

	private static int logs;

	private static void Log(string s)
	{
		if (logs++ < 30)
		{
			Plugin.L.LogInfo("Rod model: " + s);
		}
	}

	// Each frame the rod is held, after it is placed (and mirrored). False = the game's rod is drawn as it is.
	internal static bool Tick(FishingRod rod, Transform handle, Vector3 axisLocal, float angle, out Vector3 centerW, out Vector3 axleW)
	{
		centerW = axleW = Vector3.zero;
		try
		{
			SkinnedMeshRenderer s = FindSkin(rod, handle);
			if (s == null || s.sharedMesh == null)
			{
				return false;
			}
			IntPtr key = s.sharedMesh.Pointer;
			if (key == failedFor)
			{
				return false;
			}
			if (src == null || src.WasCollected || src.Pointer != s.Pointer || builtFor != key || builtHandle == null || builtHandle.Pointer != handle.Pointer || !Alive())
			{
				Restore();
				src = s;
				builtHandle = handle;
				if (!Build(handle, axisLocal))
				{
					failedFor = key;
					Clear();
					return false;
				}
				builtFor = key;
			}
			Pose(handle, angle);
			centerW = handle.TransformPoint(reelCenter);
			axleW = handle.TransformVector(reelAxle).normalized;
			return true;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Rod model: " + ex.Message + " - the game's rod is drawn");
			if (src != null && !src.WasCollected && src.sharedMesh != null)
			{
				failedFor = src.sharedMesh.Pointer;
			}
			Restore();
			Clear();
			return false;
		}
	}

	private static SkinnedMeshRenderer FindSkin(FishingRod rod, Transform handle)
	{
		foreach (SkinnedMeshRenderer r in rod.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (r == null || r.WasCollected || r.name.StartsWith(ObjName) || r.sharedMesh == null)
			{
				continue;
			}
			Il2CppReferenceArray<Transform> bs = r.bones;
			if (bs == null)
			{
				continue;
			}
			foreach (Transform b in bs)
			{
				if (b != null && b.Pointer == handle.Pointer)
				{
					return r;
				}
			}
		}
		return null;
	}

	private static bool Alive()
	{
		return copyGo != null && !copyGo.WasCollected && reelRoot != null && !reelRoot.WasCollected && copyMesh != null && !copyMesh.WasCollected && reelMesh != null && !reelMesh.WasCollected;
	}

	private static void Pose(Transform handle, float angle)
	{
		Transform st = src.transform;
		copyGo.transform.SetPositionAndRotation(st.position, st.rotation);
		copyGo.transform.localScale = st.lossyScale;
		reelRoot.transform.SetPositionAndRotation(handle.position, handle.rotation);
		Vector3 hs = handle.lossyScale;
		reelRoot.transform.localScale = hs;
		spinSign = (hs.x * hs.y * hs.z < 0f) ? -1f : 1f;
		spinner.localPosition = reelCenter;
		SetAngle(angle);
		block = block ?? new MaterialPropertyBlock();
		src.GetPropertyBlock(block);
		copy.SetPropertyBlock(block);
		reelR.SetPropertyBlock(block);
		copy.sharedMaterials = src.sharedMaterials;
		reelR.sharedMaterials = src.sharedMaterials;
		copyGo.layer = src.gameObject.layer;
		reelRoot.layer = spinner.gameObject.layer = src.gameObject.layer;
		copy.shadowCastingMode = reelR.shadowCastingMode = src.shadowCastingMode;
		bool drawn = src.gameObject.activeInHierarchy;
		copy.forceRenderingOff = !drawn;
		reelR.forceRenderingOff = !drawn;
		src.forceRenderingOff = true;
		shownFrame = Time.frameCount;
	}

	// a mirrored handle (rod in the right hand) turns the reel the other way round as seen
	private static float spinSign = 1f;

	private static bool haveKnob;

	// the crank handle and its length, on the turning reel (its own space)
	private static Vector3 knobSpin;

	private static Vector3 knobAxisSpin;

	// The crank handle's length (world, either way along it).
	internal static bool KnobAxis(out Vector3 axis)
	{
		axis = Vector3.zero;
		if (!haveKnob || spinner == null || spinner.WasCollected || Time.frameCount - shownFrame > 1)
		{
			return false;
		}
		axis = spinner.TransformVector(knobAxisSpin);
		if (axis.sqrMagnitude < 1e-10f)
		{
			return false;
		}
		axis.Normalize();
		return true;
	}

	// Turns the reel (after ToolReel has followed your hand this frame).
	internal static void SetAngle(float angle)
	{
		if (spinner != null && !spinner.WasCollected)
		{
			spinner.localRotation = Quaternion.AngleAxis(spinSign * angle, reelAxle);
		}
	}

	// Where the crank handle is now.
	internal static bool Knob(out Vector3 at)
	{
		at = Vector3.zero;
		if (!haveKnob || spinner == null || spinner.WasCollected || Time.frameCount - shownFrame > 1)
		{
			return false;
		}
		at = spinner.TransformPoint(knobSpin);
		return true;
	}

	// Near the drawn reel (within margin of its box).
	internal static bool NearReel(Vector3 p, float margin)
	{
		if (reelR == null || reelR.WasCollected || Time.frameCount - shownFrame > 1)
		{
			return false;
		}
		return reelR.bounds.SqrDistance(p) < margin * margin;
	}

	// End of every frame: once the rod is no longer held, the game's own rod is drawn again.
	internal static void EndOfFrame()
	{
		if (Time.frameCount - shownFrame > 1)
		{
			Restore();
		}
	}

	private static void Restore()
	{
		if (src != null && !src.WasCollected)
		{
			src.forceRenderingOff = false;
		}
		if (copy != null && !copy.WasCollected)
		{
			copy.forceRenderingOff = true;
		}
		if (reelR != null && !reelR.WasCollected)
		{
			reelR.forceRenderingOff = true;
		}
	}

	private static void Clear()
	{
		if (copyGo != null && !copyGo.WasCollected)
		{
			UnityEngine.Object.Destroy(copyGo);
		}
		if (reelRoot != null && !reelRoot.WasCollected)
		{
			UnityEngine.Object.Destroy(reelRoot);
		}
		if (copyMesh != null && !copyMesh.WasCollected)
		{
			UnityEngine.Object.Destroy(copyMesh);
		}
		if (reelMesh != null && !reelMesh.WasCollected)
		{
			UnityEngine.Object.Destroy(reelMesh);
		}
		copyGo = reelRoot = null;
		copy = null;
		reelR = null;
		spinner = null;
		copyMesh = reelMesh = null;
	}

	// ---------- building ----------

	private static bool Build(Transform handle, Vector3 axisLocal)
	{
		Clear();
		Mesh sm = src.sharedMesh;
		Il2CppReferenceArray<Transform> bs = src.bones;
		Il2CppStructArray<Matrix4x4> bp = sm.bindposes;
		if (bs == null || bp == null || bs.Length == 0 || bp.Length != bs.Length)
		{
			Log("no bones / bind poses on " + sm.name + " - the game's rod is drawn");
			return false;
		}
		int nb = bs.Length;
		Transform[] bones = new Transform[nb];
		int h = -1;
		for (int i = 0; i < nb; i++)
		{
			bones[i] = bs[i];
			if (bones[i] != null && bones[i].Pointer == handle.Pointer)
			{
				h = i;
			}
		}
		if (h < 0)
		{
			return false;
		}
		Transform rt = src.transform;
		Vector3 rp = rt.position;
		Quaternion rq = rt.rotation;
		Mesh baked = new Mesh();
		src.BakeMesh(baked, true);
		Il2CppStructArray<Vector3> bv = baked.vertices;
		if (bv == null || bv.Length == 0)
		{
			UnityEngine.Object.Destroy(baked);
			Log("the snapshot of " + sm.name + " is empty - the game's rod is drawn");
			return false;
		}
		int nv = bv.Length;
		Vector3[] world = new Vector3[nv];
		for (int v = 0; v < nv; v++)
		{
			world[v] = rp + rq * bv[v];
		}
		// weights[v, i]: how far vertex v moves with bone i
		float[,] weights = new float[nv, nb];
		for (int i = 0; i < nb; i++)
		{
			if (bones[i] != null)
			{
				Measure(bones[i], world, weights, i);
			}
		}
		Il2CppStructArray<Vector3> bn = baked.normals;
		Il2CppStructArray<Vector4> bt = baked.tangents;
		Il2CppStructArray<Vector2> buv = baked.uv;
		Il2CppStructArray<Color> bc = baked.colors;
		bool hasN = bn != null && bn.Length == nv;
		bool hasT = bt != null && bt.Length == nv;
		bool hasUv = buv != null && buv.Length == nv;
		bool hasC = bc != null && bc.Length == nv;
		int subs = baked.subMeshCount;
		int[][] subTris = new int[subs][];
		for (int s = 0; s < subs; s++)
		{
			Il2CppStructArray<int> gt = baked.GetTriangles(s);
			subTris[s] = new int[gt.Length];
			for (int t = 0; t < gt.Length; t++)
			{
				subTris[s][t] = gt[t];
			}
		}
		UnityEngine.Object.Destroy(baked);
		Matrix4x4[] skin = new Matrix4x4[nb];
		for (int i = 0; i < nb; i++)
		{
			skin[i] = (bones[i] != null) ? (bones[i].localToWorldMatrix * bp[i]) : Matrix4x4.identity;
		}
		// each vertex: up to 4 bones, and its place in the model (undoing the blended skinning)
		BoneWeight[] bw = new BoneWeight[nv];
		Vector3[] mPos = new Vector3[nv];
		Vector3[] mNor = new Vector3[nv];
		Vector4[] mTan = new Vector4[nv];
		int[] idx = new int[4];
		float[] wt = new float[4];
		for (int v = 0; v < nv; v++)
		{
			for (int k = 0; k < 4; k++)
			{
				idx[k] = h;
				wt[k] = 0f;
			}
			for (int i = 0; i < nb; i++)
			{
				float w = weights[v, i];
				if (w < 0.01f)
				{
					continue;
				}
				for (int k = 0; k < 4; k++)
				{
					if (w > wt[k])
					{
						for (int m = 3; m > k; m--)
						{
							wt[m] = wt[m - 1];
							idx[m] = idx[m - 1];
						}
						wt[k] = w;
						idx[k] = i;
						break;
					}
				}
			}
			float sum = wt[0] + wt[1] + wt[2] + wt[3];
			if (sum < 0.01f)
			{
				idx[0] = h;
				wt[0] = 1f;
				sum = 1f;
			}
			Matrix4x4 blend = new Matrix4x4();
			for (int k = 0; k < 4; k++)
			{
				wt[k] /= sum;
				if (wt[k] > 0f)
				{
					Matrix4x4 m = skin[idx[k]];
					for (int e = 0; e < 16; e++)
					{
						blend[e] += wt[k] * m[e];
					}
				}
			}
			Matrix4x4 inv = blend.inverse;
			mPos[v] = inv.MultiplyPoint3x4(world[v]);
			Vector3 wn = hasN ? (rq * bn[v]) : Vector3.up;
			mNor[v] = inv.MultiplyVector(wn).normalized;
			Vector4 t4 = hasT ? bt[v] : new Vector4(1f, 0f, 0f, 1f);
			Vector3 t3 = inv.MultiplyVector(rq * new Vector3(t4.x, t4.y, t4.z)).normalized;
			mTan[v] = new Vector4(t3.x, t3.y, t3.z, t4.w);
			bw[v] = new BoneWeight
			{
				boneIndex0 = idx[0],
				weight0 = wt[0],
				boneIndex1 = idx[1],
				weight1 = wt[1],
				boneIndex2 = idx[2],
				weight2 = wt[2],
				boneIndex3 = idx[3],
				weight3 = wt[3]
			};
		}
		// the reel: in the model, more than ReelCut off the rod's line (the handle bone to the furthest bone)
		Vector3 b0 = bp[h].inverse.MultiplyPoint3x4(Vector3.zero);
		Vector3 end = b0;
		float far = 0f;
		for (int i = 0; i < nb; i++)
		{
			Vector3 bi = bp[i].inverse.MultiplyPoint3x4(Vector3.zero);
			float d = (bi - b0).sqrMagnitude;
			if (d > far)
			{
				far = d;
				end = bi;
			}
		}
		if (far < 1e-4f)
		{
			Log("the rod's bones are all in one place - the game's rod is drawn");
			return false;
		}
		Vector3 ax = (end - b0).normalized;
		// The model's separate pieces: vertices joined by triangles (and across seams: the same place). The reel
		// is every piece that reaches more than ReelCut off the rod's line without running along the rod - the
		// whole piece, also where it touches the rod.
		float[] perp = new float[nv];
		float[] along = new float[nv];
		int[] parent = new int[nv];
		for (int v = 0; v < nv; v++)
		{
			Vector3 o = mPos[v] - b0;
			along[v] = Vector3.Dot(o, ax);
			perp[v] = (o - along[v] * ax).magnitude;
			parent[v] = v;
		}
		int Find(int x)
		{
			while (parent[x] != x)
			{
				parent[x] = parent[parent[x]];
				x = parent[x];
			}
			return x;
		}
		void Join(int a, int b)
		{
			a = Find(a);
			b = Find(b);
			if (a != b)
			{
				parent[a] = b;
			}
		}
		for (int s = 0; s < subs; s++)
		{
			int[] st = subTris[s];
			for (int t = 0; t + 2 < st.Length; t += 3)
			{
				Join(st[t], st[t + 1]);
				Join(st[t + 1], st[t + 2]);
			}
		}
		Dictionary<(int, int, int), int> samePlace = new Dictionary<(int, int, int), int>();
		for (int v = 0; v < nv; v++)
		{
			Vector3 k = mPos[v] * 10000f;
			(int, int, int) key = (Mathf.RoundToInt(k.x), Mathf.RoundToInt(k.y), Mathf.RoundToInt(k.z));
			if (samePlace.TryGetValue(key, out int other))
			{
				Join(v, other);
			}
			else
			{
				samePlace[key] = v;
			}
		}
		Dictionary<int, float> pOff = new Dictionary<int, float>();
		Dictionary<int, float> pLo = new Dictionary<int, float>();
		Dictionary<int, float> pHi = new Dictionary<int, float>();
		Dictionary<int, int> pN = new Dictionary<int, int>();
		Dictionary<int, float> pNear = new Dictionary<int, float>();
		for (int v = 0; v < nv; v++)
		{
			int r = Find(v);
			if (!pN.ContainsKey(r))
			{
				pN[r] = 0;
				pOff[r] = 0f;
				pLo[r] = float.MaxValue;
				pHi[r] = float.MinValue;
				pNear[r] = float.MaxValue;
			}
			pNear[r] = Mathf.Min(pNear[r], perp[v]);
			pN[r]++;
			pOff[r] = Mathf.Max(pOff[r], perp[v]);
			pLo[r] = Mathf.Min(pLo[r], along[v]);
			pHi[r] = Mathf.Max(pHi[r], along[v]);
		}
		HashSet<int> reelPieces = new HashSet<int>();
		foreach (int r in pN.Keys)
		{
			if (pOff[r] > ReelCut && pHi[r] - pLo[r] < 0.5f && pN[r] < nv / 2)
			{
				reelPieces.Add(r);
			}
		}
		// a piece of it that touches the rod (the reel's foot) stays on the rod; the rest turns (unless all of it
		// touches the rod: then it all turns)
		List<int> feet = new List<int>();
		foreach (int r in reelPieces)
		{
			if (pNear[r] < 0.02f)
			{
				feet.Add(r);
			}
		}
		int foot = 0;
		if (feet.Count < reelPieces.Count)
		{
			foreach (int r in feet)
			{
				reelPieces.Remove(r);
				foot++;
			}
		}
		bool[] isReel = new bool[nv];
		int reelCount = 0;
		for (int v = 0; v < nv; v++)
		{
			// one piece for everything: just what is off the rod
			isReel[v] = reelPieces.Count > 0 ? reelPieces.Contains(Find(v)) : perp[v] > ReelCut;
			if (isReel[v])
			{
				reelCount++;
			}
		}
		Log(sm.name + ": " + pN.Count + " pieces, " + reelPieces.Count + " of them the reel's turning part" + (foot > 0 ? " (" + foot + " on the rod: its foot)" : "") + (reelPieces.Count == 0 ? " (none apart: cut at " + (ReelCut * 100f).ToString("0.0") + " cm off the rod)" : ""));
		// the reel's triangles: all three corners on the reel
		List<int>[] rodTris = new List<int>[subs];
		List<int>[] reelTris = new List<int>[subs];
		int[] remap = new int[nv];
		List<int> reelVerts = new List<int>();
		for (int v = 0; v < nv; v++)
		{
			remap[v] = -1;
		}
		int nReelTris = 0, nRodTris = 0;
		for (int s = 0; s < subs; s++)
		{
			rodTris[s] = new List<int>();
			reelTris[s] = new List<int>();
			int[] st = subTris[s];
			for (int t = 0; t + 2 < st.Length; t += 3)
			{
				int a = st[t], b = st[t + 1], c = st[t + 2];
				if (isReel[a] && isReel[b] && isReel[c])
				{
					foreach (int q in new int[] { a, b, c })
					{
						if (remap[q] < 0)
						{
							remap[q] = reelVerts.Count;
							reelVerts.Add(q);
						}
						reelTris[s].Add(remap[q]);
					}
					nReelTris++;
				}
				else
				{
					rodTris[s].Add(a);
					rodTris[s].Add(b);
					rodTris[s].Add(c);
					nRodTris++;
				}
			}
		}
		if (nReelTris == 0)
		{
			Log(sm.name + ": nothing found more than " + (ReelCut * 100f).ToString("0.0") + " cm off the rod - the game's rod is drawn");
			return false;
		}
		// the reel in the handle's space: its centre (middle of its box) and axle (thinnest direction)
		Matrix4x4 toHandle = handle.worldToLocalMatrix;
		int nr = reelVerts.Count;
		Vector3[] rq3 = new Vector3[nr];
		Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity, mean = Vector3.zero;
		for (int i = 0; i < nr; i++)
		{
			rq3[i] = toHandle.MultiplyPoint3x4(world[reelVerts[i]]);
			min = Vector3.Min(min, rq3[i]);
			max = Vector3.Max(max, rq3[i]);
			mean += rq3[i];
		}
		mean /= nr;
		// The spool turns round its axle: the flat pieces (the discs either side of the spool) face along it and
		// their centres are on it. With no flat piece: square to the rod and to the side the reel sits on.
		Vector3 e1 = axisLocal.normalized;
		Vector3 e2 = mean - Vector3.Dot(mean, e1) * e1;
		if (e2.sqrMagnitude < 1e-8f)
		{
			e2 = Vector3.Cross(e1, Mathf.Abs(e1.x) < 0.9f ? Vector3.right : Vector3.up);
		}
		e2.Normalize();
		Vector3 e3 = Vector3.Cross(e1, e2).normalized;
		Dictionary<int, List<Vector3>> piecePts = new Dictionary<int, List<Vector3>>();
		for (int i = 0; i < nr; i++)
		{
			int r = Find(reelVerts[i]);
			if (!piecePts.TryGetValue(r, out List<Vector3> l))
			{
				piecePts[r] = l = new List<Vector3>();
			}
			l.Add(rq3[i]);
		}
		// The spool is the biggest piece; it turns round its own axis through its middle: a round section (a
		// cylinder) turns round its length, a flat round one (a disc) round its face. The crank handle is the piece
		// furthest off that axis.
		int spoolKey = -1;
		foreach (KeyValuePair<int, List<Vector3>> kv in piecePts)
		{
			if (spoolKey < 0 || kv.Value.Count > piecePts[spoolKey].Count)
			{
				spoolKey = kv.Key;
			}
		}
		List<string> pieceLog = new List<string>();
		Dictionary<int, Vector3> centres = new Dictionary<int, Vector3>();
		Dictionary<int, Vector3> axes = new Dictionary<int, Vector3>();
		string how = "square to the rod";
		reelAxle = e3;
		reelCenter = BoxCentre(rq3, e1, e2, e3);
		foreach (KeyValuePair<int, List<Vector3>> kv in piecePts)
		{
			Vector3[] pts = kv.Value.ToArray();
			Vector3 pm = Vector3.zero;
			foreach (Vector3 q in pts)
			{
				pm += q;
			}
			pm /= pts.Length;
			Axes(pts, pm, out Vector3 a1, out Vector3 a2, out Vector3 a3);
			Vector3 pc = BoxCentre(pts, a1, a2, a3);
			centres[kv.Key] = pc;
			axes[kv.Key] = a1;
			float w1 = Spread(pts, pc, a1), w2 = Spread(pts, pc, a2), w3 = Spread(pts, pc, a3);
			bool spool = kv.Key == spoolKey;
			pieceLog.Add(pts.Length + " vertices " + (w1 * 200f).ToString("0.0") + " x " + (w2 * 200f).ToString("0.0") + " x " + (w3 * 200f).ToString("0.0") + " cm" + (spool ? " (the spool)" : ""));
			if (!spool)
			{
				continue;
			}
			if (w3 > 0.75f * w2)
			{
				reelAxle = a1;
				reelCenter = pc;
				how = "the spool's length";
			}
			else if (w2 > 0.75f * w1)
			{
				reelAxle = a3;
				reelCenter = pc;
				how = "the spool's face";
			}
		}
		reelAxle.Normalize();
		haveKnob = false;
		float knobOff = 0f;
		foreach (KeyValuePair<int, Vector3> kv in centres)
		{
			if (kv.Key == spoolKey)
			{
				continue;
			}
			Vector3 o = kv.Value - reelCenter;
			o -= Vector3.Dot(o, reelAxle) * reelAxle;
			float off = builtHandle.TransformVector(o).magnitude;
			if (off > knobOff)
			{
				knobOff = off;
				knobSpin = kv.Value - reelCenter;
				knobAxisSpin = axes[kv.Key];
				haveKnob = true;
			}
		}
		Log("reel pieces: " + string.Join("; ", pieceLog) + " - turns round " + how + (haveKnob ? ", crank handle " + (knobOff * 100f).ToString("0.0") + " cm off its axis" : ", no crank handle found"));
		float s1 = Spread(rq3, reelCenter, e1), s2 = Spread(rq3, reelCenter, e2), s3 = Spread(rq3, reelCenter, e3);
		// the rod copy: the game's bones, bind poses and materials, the measured weights, without the reel
		copyMesh = new Mesh();
		copyMesh.name = ObjName + "Mesh";
		copyMesh.indexFormat = (nv > 65000) ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
		copyMesh.vertices = mPos;
		copyMesh.normals = mNor;
		copyMesh.tangents = mTan;
		if (hasUv)
		{
			copyMesh.uv = buv;
		}
		if (hasC)
		{
			copyMesh.colors = bc;
		}
		copyMesh.subMeshCount = subs;
		for (int s = 0; s < subs; s++)
		{
			copyMesh.SetTriangles(new Il2CppStructArray<int>(rodTris[s].ToArray()), s);
		}
		copyMesh.boneWeights = bw;
		copyMesh.bindposes = bp;
		copyMesh.RecalculateBounds();
		copyGo = new GameObject(ObjName);
		UnityEngine.Object.DontDestroyOnLoad(copyGo);
		copy = copyGo.AddComponent<SkinnedMeshRenderer>();
		copy.sharedMesh = copyMesh;
		copy.bones = bs;
		copy.rootBone = src.rootBone;
		copy.updateWhenOffscreen = true;
		copy.sharedMaterials = src.sharedMaterials;
		// the reel: a plain mesh on a pivot at its centre, under an object that follows the handle
		reelMesh = new Mesh();
		reelMesh.name = ObjName + "ReelMesh";
		Vector3[] rv = new Vector3[nr];
		Vector3[] rn = new Vector3[nr];
		Vector4[] rtan = new Vector4[nr];
		Vector2[] ruv = new Vector2[nr];
		Color[] rc = new Color[nr];
		for (int i = 0; i < nr; i++)
		{
			int v = reelVerts[i];
			rv[i] = rq3[i] - reelCenter;
			Vector3 wn = hasN ? (rq * bn[v]) : Vector3.up;
			rn[i] = toHandle.MultiplyVector(wn).normalized;
			Vector4 t4 = hasT ? bt[v] : new Vector4(1f, 0f, 0f, 1f);
			Vector3 t3 = toHandle.MultiplyVector(rq * new Vector3(t4.x, t4.y, t4.z)).normalized;
			rtan[i] = new Vector4(t3.x, t3.y, t3.z, t4.w);
			ruv[i] = hasUv ? buv[v] : Vector2.zero;
			rc[i] = hasC ? bc[v] : Color.white;
		}
		reelMesh.vertices = rv;
		reelMesh.normals = rn;
		reelMesh.tangents = rtan;
		reelMesh.uv = ruv;
		reelMesh.colors = rc;
		reelMesh.subMeshCount = subs;
		for (int s = 0; s < subs; s++)
		{
			reelMesh.SetTriangles(new Il2CppStructArray<int>(reelTris[s].ToArray()), s);
		}
		reelMesh.RecalculateBounds();
		reelRoot = new GameObject(ObjName + "Reel");
		UnityEngine.Object.DontDestroyOnLoad(reelRoot);
		GameObject sp = new GameObject(ObjName + "ReelSpin");
		spinner = sp.transform;
		spinner.SetParent(reelRoot.transform, false);
		sp.AddComponent<MeshFilter>().sharedMesh = reelMesh;
		reelR = sp.AddComponent<MeshRenderer>();
		reelR.sharedMaterials = src.sharedMaterials;
		Vector3 cW = handle.TransformPoint(reelCenter);
		Log(sm.name + " (" + nv + " vertices, " + nb + " bones): reel " + reelCount + " vertices / " + nReelTris + " triangles (rod " + nRodTris + "), centre " + ((cW - handle.position).magnitude * 100f).ToString("0.0") + " cm from the handle, size " + (s1 * 200f).ToString("0.0") + " along the rod x " + (s2 * 200f).ToString("0.0") + " out x " + (s3 * 200f).ToString("0.0") + " along the axle cm, axle " + reelAxle.ToString("F2") + " in the handle, rod axis " + axisLocal.normalized.ToString("F2"));
		return true;
	}

	// how far the points reach from c along dir (half the size), in metres in the world
	private static float Spread(Vector3[] pts, Vector3 c, Vector3 dir)
	{
		float lo = 0f, hi = 0f;
		foreach (Vector3 p in pts)
		{
			float d = Vector3.Dot(p - c, dir);
			lo = Mathf.Min(lo, d);
			hi = Mathf.Max(hi, d);
		}
		float sc = builtHandle != null ? builtHandle.TransformVector(dir).magnitude : 1f;
		return (hi - lo) * 0.5f * sc;
	}

	// the middle of the points' box along three directions
	private static Vector3 BoxCentre(Vector3[] pts, Vector3 a, Vector3 b, Vector3 c)
	{
		Vector3 centre = Vector3.zero;
		foreach (Vector3 e in new Vector3[] { a, b, c })
		{
			float lo = float.MaxValue, hi = float.MinValue;
			foreach (Vector3 q in pts)
			{
				float d = Vector3.Dot(q, e);
				lo = Mathf.Min(lo, d);
				hi = Mathf.Max(hi, d);
			}
			centre += (lo + hi) * 0.5f * e;
		}
		return centre;
	}

	// principal axes of the points: e1 widest, e3 thinnest
	private static void Axes(Vector3[] pts, Vector3 mean, out Vector3 e1, out Vector3 e2, out Vector3 e3)
	{
		float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
		foreach (Vector3 p in pts)
		{
			Vector3 d = p - mean;
			xx += d.x * d.x;
			xy += d.x * d.y;
			xz += d.x * d.z;
			yy += d.y * d.y;
			yz += d.y * d.z;
			zz += d.z * d.z;
		}
		Vector3 Mul(Vector3 v) => new Vector3(xx * v.x + xy * v.y + xz * v.z, xy * v.x + yy * v.y + yz * v.z, xz * v.x + yz * v.y + zz * v.z);
		e1 = new Vector3(0.577f, 0.577f, 0.577f);
		for (int i = 0; i < 60; i++)
		{
			Vector3 n = Mul(e1);
			if (n.sqrMagnitude < 1e-20f)
			{
				break;
			}
			e1 = n.normalized;
		}
		Vector3 first = e1;
		e2 = Vector3.Cross(first, Mathf.Abs(first.x) < 0.9f ? Vector3.right : Vector3.up).normalized;
		for (int i = 0; i < 60; i++)
		{
			Vector3 n = Mul(e2);
			n -= Vector3.Dot(n, first) * first;
			if (n.sqrMagnitude < 1e-20f)
			{
				break;
			}
			e2 = n.normalized;
		}
		e3 = Vector3.Cross(e1, e2).normalized;
	}

	// Moves one bone 1 m up (its children stay where they are), bakes, and reads how far each vertex moved with
	// it: with linear skinning that distance is the vertex's weight on the bone.
	private static void Measure(Transform b, Vector3[] world, float[,] weights, int j)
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
			Quaternion rq = src.transform.rotation;
			for (int v = 0; v < world.Length; v++)
			{
				Vector3 w = rp + rq * mv[v];
				weights[v, j] = Mathf.Clamp01(w.y - world[v].y);
			}
		}
		UnityEngine.Object.Destroy(moved);
	}
}
