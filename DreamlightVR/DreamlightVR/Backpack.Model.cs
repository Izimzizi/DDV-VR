using System;
using System.Collections.Generic;
using Definitions.Items;
using Il2CppInterop.Runtime;
using Mdl.Avatar;
using Mdl.Utils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace DreamlightVR;

// The backpack's model: a still copy of the back accessory your character wears (its clothing item of type AccBack,
// read from the avatar's working copy), as it looks on the character right now (SkinnedMeshRenderer.BakeMesh), at
// the size it has on the character. Its address comes from the item's data (MalePrefabAddress or PrefabAddress,
// as the game picks them); the prefab is loaded through the game's own loader (MdlAddressables) to learn its root's
// name, and the worn instance under the character ("<root>(Clone)") is copied. Nothing worn on the back, or no worn
// instance found: the plain Backpack01 (item 50800022) is copied from a hidden instance of its prefab instead.
// Rebuilt when the avatar changes (AvatarAppearance.OnAvatarChanged), not polled.
internal static partial class Backpack
{
	private const int DefaultBagItem = 50800022;

	private static Transform model;
	private static bool modelDirty = true;
	private static bool loading;
	private static AsyncOperationHandle<GameObject> modelHandle;
	private static bool modelHandleSet;
	private static Bounds bagBounds = new Bounds(new Vector3(0f, -0.2f, 0f), new Vector3(0.35f, 0.4f, 0.25f));
	private static AvatarAppearance appHooked;
	private static AvatarAppearance.AvatarChanged avatarChanged;

	/// <summary>The middle of the bag, in the world.</summary>
	private static Vector3 BagCentre() => root.TransformPoint(bagBounds.center);

	/// <summary>The bag's size and place in its own space (origin: the handle, at the top).</summary>
	private static Bounds BagBounds => bagBounds;

	private static AvatarAppearance Appearance()
	{
		PlayerAvatar p = Game.LocalPlayer;
		return p != null && !p.WasCollected ? p.GetComponentInChildren<AvatarAppearance>(true) : null;
	}

	private static void ModelEnsure()
	{
		HookAvatar();
		if (!modelDirty || loading)
		{
			return;
		}
		modelDirty = false;
		string addr = WornAddress(out string what);
		if (string.IsNullOrEmpty(addr))
		{
			Plugin.L.LogInfo("Backpack: no bag model (" + what + ")");
			return;
		}
		ReleaseModelHandle();
		modelHandle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)addr);
		modelHandleSet = true;
		loading = true;
		Plugin.L.LogInfo("Backpack: model from " + what + " (" + addr + ")");
	}

	// the worn back accessory's prefab address, or the default bag's
	private static string WornAddress(out string what)
	{
		AvatarAppearance app = Appearance();
		bool male = app != null && app.IsMale;
		Item item = default;
		bool worn = false;
		try
		{
			if (app != null && app.CurrentAvatar != null)
			{
				item = app.CurrentAvatar.CurrentClothingItem(ClothingItemType.AccBack);
				worn = item.ItemID != 0;
			}
		}
		catch
		{
		}
		if (!worn)
		{
			item = Item.New(DefaultBagItem);
		}
		ClothingItemData data = null;
		try
		{
			data = ItemDatabase.Instance.GetItemData(item)?.TryCast<ClothingItemData>();
		}
		catch
		{
		}
		what = (worn ? "worn " : "default ") + item.ItemID + " " + (data != null ? data.Name : "?") + (male ? " (male)" : " (female)");
		if (data == null)
		{
			return null;
		}
		string addr = male ? data.MalePrefabAddress : data.PrefabAddress;
		return string.IsNullOrEmpty(addr) ? data.PrefabAddress : addr;
	}

	private static void ModelTick()
	{
		if (!loading || !modelHandle.IsDone)
		{
			return;
		}
		loading = false;
		try
		{
			GameObject prefab = modelHandle.Status == AsyncOperationStatus.Succeeded ? modelHandle.Result : null;
			if (prefab == null)
			{
				Plugin.L.LogWarning("Backpack: the bag's prefab didn't load (" + modelHandle.Status + ")");
				return;
			}
			BuildModel(prefab);
		}
		catch (Exception ex)
		{
			Warn("model", ex);
		}
	}

	private static void BuildModel(GameObject prefab)
	{
		if (root == null || root.WasCollected)
		{
			modelDirty = true;
			return;
		}
		if (model != null && !model.WasCollected)
		{
			UnityEngine.Object.Destroy(model.gameObject);
		}
		GameObject m = new GameObject("Model");
		model = m.transform;
		model.SetParent(root, false);
		GameObject body = new GameObject("Meshes");
		body.transform.SetParent(model, false);

		// the worn instance on the character, else a hidden copy of the prefab
		Transform src = FindWorn(prefab.name);
		GameObject temp = null;
		string from = "worn";
		if (src == null)
		{
			GameObject hide = new GameObject("VR_BackpackTemp");
			hide.SetActive(false);
			temp = hide;
			src = UnityEngine.Object.Instantiate(prefab, hide.transform).transform;
			from = "prefab";
		}
		Bounds b = default;
		bool any = false;
		bagPts.Clear();
		strapPts.Clear();
		Quaternion inv = Quaternion.Inverse(src.rotation);
		foreach (SkinnedMeshRenderer sr in src.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (sr == null || sr.sharedMesh == null)
			{
				continue;
			}
			LogRig(prefab.name, sr);
			Mesh baked = new Mesh();
			sr.BakeMesh(baked, true);
			baked.name = sr.sharedMesh.name;
			Matrix4x4 rel = Matrix4x4.TRS(inv * (sr.transform.position - src.position), inv * sr.transform.rotation, Vector3.one);
			AddMesh(body.transform, baked, sr.sharedMaterials, rel, ref b, ref any);
			SplitBagAndStraps(sr, baked, rel);
		}
		foreach (MeshRenderer mr in src.GetComponentsInChildren<MeshRenderer>(true))
		{
			MeshFilter mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
			if (mf == null || mf.sharedMesh == null)
			{
				continue;
			}
			Vector3 ls = mr.transform.lossyScale;
			Matrix4x4 rel = Matrix4x4.TRS(inv * (mr.transform.position - src.position), inv * mr.transform.rotation, ls);
			AddMesh(body.transform, mf.sharedMesh, mr.sharedMaterials, rel, ref b, ref any);
		}
		if (temp != null)
		{
			UnityEngine.Object.Destroy(temp);
		}
		if (!any)
		{
			Plugin.L.LogWarning("Backpack: " + prefab.name + " has no meshes");
			return;
		}
		Plugin.L.LogInfo("Backpack: model " + prefab.name + " from the " + from + " instance, size " + b.size.ToString("F3") + " m");
		FindHandleAndFront(b, out Vector3 handle, out Vector3 front, out Vector3 axis, out Bounds bag);
		// turned so the bag's front is -z (root's -z faces you) and the handle is at the origin
		Quaternion turn = Quaternion.FromToRotation(front, Vector3.back);
		body.transform.localRotation = turn;
		body.transform.localPosition = -(turn * handle);
		// the body's box in the bag's own (turned) axes, from its vertices: turning the model-space box instead
		// shrinks its depth when the worn bag was copied in a turned pose (backpack5: the panel too close)
		Vector3 bs = turn * bag.size;
		Bounds turned = new Bounds(turn * (bag.center - handle), new Vector3(Mathf.Abs(bs.x), Mathf.Abs(bs.y), Mathf.Abs(bs.z)));
		if (bagPts.Count >= 20)
		{
			Bounds tb = new Bounds(turn * (bagPts[0] - handle), Vector3.zero);
			foreach (Vector3 p in bagPts)
			{
				tb.Encapsulate(turn * (p - handle));
			}
			Plugin.L.LogInfo("Backpack: body box in the bag's axes " + tb.size.ToString("F3") + " m (the turned model box would be " + turned.size.ToString("F3") + ")");
			turned = tb;
		}
		bagBounds = turned;
		handleAxis = turn * axis;
		riseLocal = turn * (riseAt - handle);
		// the handle's front: its top band's reach towards the bag's front (-z here), from the handle's middle
		Vector3 he = turn * handleBand.extents;
		handleFront = bagPts.Count >= 20 ? Mathf.Max(Mathf.Abs(he.z), 0.01f) : 0.03f;
	}

	// the handle's top band (model space) and its reach towards the bag's front (bag space, metres)
	private static Bounds handleBand;
	private static float handleFront = 0.03f;

	private static float HandleFront => handleFront;

	// where the items come out: the middle of the bag body's top face, just in front of the handle (model space; the
	// game's bags have no opening of their own: no lid or flap bone), and the same in the bag's space
	private static Vector3 riseAt;
	private static Vector3 riseLocal = new Vector3(0f, -0.03f, -0.04f);

	/// <summary>Where the items come out of the bag, in the world.</summary>
	private static Vector3 RiseFrom() => root != null && !root.WasCollected ? root.TransformPoint(riseLocal) : BagCentre();

	// the bag body's vertices and the straps' (model space), from the bones that move them
	private static readonly List<Vector3> bagPts = new List<Vector3>();
	private static readonly List<Vector3> strapPts = new List<Vector3>();

	/// <summary>The handle's grip axis (the way the hand closes around it), in the bag's space.</summary>
	private static Vector3 handleAxis = Vector3.right;

	// A vertex belongs to the bag body when the bone that moves it most is the bag's own bone (bn_backpack_*;
	// failing that, the bone moving the most vertices); the others (spine, clavicles) are the shoulder straps.
	private static void SplitBagAndStraps(SkinnedMeshRenderer sr, Mesh baked, Matrix4x4 rel)
	{
		try
		{
			Mesh mesh = sr.sharedMesh;
			var bones = sr.bones;
			int nb = bones != null ? bones.Length : 0;
			if (!mesh.isReadable || nb == 0)
			{
				return;
			}
			var weights = mesh.boneWeights;
			var verts = baked.vertices;
			int bagBone = -1;
			for (int i = 0; i < nb; i++)
			{
				if (bones[i] != null && bones[i].name.IndexOf("backpack", StringComparison.OrdinalIgnoreCase) >= 0)
				{
					bagBone = i;
					break;
				}
			}
			if (bagBone < 0)
			{
				int[] count = new int[nb];
				foreach (BoneWeight w in weights)
				{
					if (w.boneIndex0 >= 0 && w.boneIndex0 < nb)
					{
						count[w.boneIndex0]++;
					}
				}
				for (int i = 0; i < nb; i++)
				{
					if (bagBone < 0 || count[i] > count[bagBone])
					{
						bagBone = i;
					}
				}
			}
			for (int v = 0; v < verts.Length && v < weights.Length; v++)
			{
				Vector3 p = rel.MultiplyPoint3x4(verts[v]);
				(weights[v].boneIndex0 == bagBone ? bagPts : strapPts).Add(p);
			}
		}
		catch (Exception ex)
		{
			Warn("bag / straps", ex);
		}
	}

	// The handle: the top of the bag body (the topmost 2 cm of its vertices, their middle); its grip axis: the way
	// those vertices spread out level. The front: level, from the straps' middle to the body's middle (the straps
	// are on the back). Without bone data: the top middle of the whole model, front -z.
	private static void FindHandleAndFront(Bounds all, out Vector3 handle, out Vector3 front, out Vector3 axis, out Bounds bag)
	{
		handle = new Vector3(all.center.x, all.max.y, all.center.z);
		riseAt = new Vector3(all.center.x, all.max.y - 0.03f, all.center.z - 0.04f);
		front = Vector3.back;
		axis = Vector3.right;
		bag = all;
		if (bagPts.Count < 20)
		{
			Plugin.L.LogInfo("Backpack: handle / front: no bone data, top middle of the model, front -z");
			return;
		}
		bag = new Bounds(bagPts[0], Vector3.zero);
		Vector3 sum = Vector3.zero;
		foreach (Vector3 p in bagPts)
		{
			bag.Encapsulate(p);
			sum += p;
		}
		Vector3 bodyMid = sum / bagPts.Count;
		float top = bag.max.y;
		Vector3 hs = Vector3.zero;
		int n = 0;
		Bounds band = default;
		foreach (Vector3 p in bagPts)
		{
			if (p.y > top - 0.02f)
			{
				hs += p;
				band = n == 0 ? new Bounds(p, Vector3.zero) : Enc(band, p);
				n++;
			}
		}
		handle = hs / Mathf.Max(1, n);
		axis = band.size.x >= band.size.z ? Vector3.right : Vector3.forward;
		handleBand = band;

		// the top face: the highest body vertex in the middle of the top, outside the handle's footprint (+2 cm)
		float face = float.MinValue;
		foreach (Vector3 p in bagPts)
		{
			bool inHandle = Mathf.Abs(p.x - band.center.x) < band.extents.x + 0.02f && Mathf.Abs(p.z - band.center.z) < band.extents.z + 0.02f;
			if (!inHandle && Mathf.Abs(p.x - bag.center.x) < bag.extents.x * 0.7f && Mathf.Abs(p.z - bag.center.z) < bag.extents.z * 0.7f)
			{
				face = Mathf.Max(face, p.y);
			}
		}
		string faceHow = "beside the handle";
		if (face == float.MinValue)
		{
			face = top - 0.03f;
			faceHow = "none beside the handle: 3 cm under it";
		}
		string how = "no straps found: front -z";
		if (strapPts.Count > 0)
		{
			Vector3 ss = Vector3.zero;
			foreach (Vector3 p in strapPts)
			{
				ss += p;
			}
			Vector3 strapMid = ss / strapPts.Count;
			Vector3 f = bodyMid - strapMid;
			f.y = 0f;
			if (f.sqrMagnitude > 1e-6f)
			{
				front = f.normalized;
				how = "front away from the straps (straps' middle " + strapMid.ToString("F3") + ")";
			}
		}
		riseAt = new Vector3(handle.x, face, handle.z) + front * 0.04f;
		Plugin.L.LogInfo("Backpack: handle " + handle.ToString("F3") + " (" + n + " top vertices over " + band.size.ToString("F3")
			+ ", grip along " + (axis == Vector3.right ? "x" : "z") + "), body " + bag.min.ToString("F3") + " .. " + bag.max.ToString("F3")
			+ ", body middle " + bodyMid.ToString("F3") + ", front " + front.ToString("F2") + ": " + how
			+ "; " + bagPts.Count + " body / " + strapPts.Count + " strap vertices; top face at " + face.ToString("F3") + " (" + faceHow + ")");
	}

	private static Bounds Enc(Bounds b, Vector3 p)
	{
		b.Encapsulate(p);
		return b;
	}

	private static readonly HashSet<string> rigLogged = new HashSet<string>();

	// Once per bag: its bones (rest pose), blend shapes and the part of the mesh each bone moves, to see whether the
	// bag has a flap or lid that could open.
	private static void LogRig(string bag, SkinnedMeshRenderer sr)
	{
		if (!rigLogged.Add(bag + "/" + sr.name))
		{
			return;
		}
		try
		{
			Mesh mesh = sr.sharedMesh;
			var bones = sr.bones;
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			sb.Append("Backpack rig: ").Append(bag).Append(" / ").Append(sr.name).Append(" mesh ").Append(mesh.name)
				.Append(" vertices ").Append(mesh.vertexCount).Append(" readable ").Append(mesh.isReadable)
				.Append(", root bone ").Append(sr.rootBone != null ? sr.rootBone.name : "-");
			int nb = bones != null ? bones.Length : 0;
			for (int i = 0; i < nb; i++)
			{
				Transform b = bones[i];
				sb.Append("\n  bone ").Append(i).Append(' ').Append(b != null ? b.name : "-");
				if (b != null)
				{
					sb.Append(" parent ").Append(b.parent != null ? b.parent.name : "-")
						.Append(" pos ").Append(b.localPosition.ToString("F3")).Append(" rot ").Append(b.localEulerAngles.ToString("F1"));
				}
			}
			int shapes = mesh.blendShapeCount;
			sb.Append("\n  blend shapes: ").Append(shapes);
			for (int i = 0; i < shapes; i++)
			{
				sb.Append(i == 0 ? " " : ", ").Append(mesh.GetBlendShapeName(i));
			}
			if (mesh.isReadable && nb > 0)
			{
				var verts = mesh.vertices;
				var weights = mesh.boneWeights;
				Bounds[] per = new Bounds[nb];
				int[] count = new int[nb];
				for (int v = 0; v < verts.Length && v < weights.Length; v++)
				{
					int bi = weights[v].boneIndex0;
					if (bi < 0 || bi >= nb)
					{
						continue;
					}
					if (count[bi]++ == 0)
					{
						per[bi] = new Bounds(verts[v], Vector3.zero);
					}
					else
					{
						per[bi].Encapsulate(verts[v]);
					}
				}
				for (int i = 0; i < nb; i++)
				{
					sb.Append("\n  bone ").Append(i).Append(" moves ").Append(count[i]).Append(" vertices")
						.Append(count[i] > 0 ? " in " + per[i].min.ToString("F3") + " .. " + per[i].max.ToString("F3") : "");
				}
			}
			else
			{
				sb.Append("\n  (mesh not readable: no per-bone vertex bounds)");
			}
			Plugin.L.LogInfo(sb.ToString());
		}
		catch (Exception ex)
		{
			Warn("rig log", ex);
		}
	}

	// "<prefab root>(Clone)" under the character's visual
	private static Transform FindWorn(string rootName)
	{
		Transform player = Game.PlayerRoot;
		if (player == null || string.IsNullOrEmpty(rootName))
		{
			return null;
		}
		string want = rootName + "(Clone)";
		foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
		{
			// (first person may hide parts of the character: a hidden one is still the worn bag)
			if (t != null && t.name == want)
			{
				return t;
			}
		}
		return null;
	}

	private static void AddMesh(Transform parent, Mesh mesh, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material> mats, Matrix4x4 m, ref Bounds bounds, ref bool any)
	{
		GameObject g = new GameObject(mesh.name);
		g.layer = 0;
		Transform t = g.transform;
		t.SetParent(parent, false);
		t.localPosition = m.GetColumn(3);
		t.localRotation = m.rotation;
		t.localScale = m.lossyScale;
		g.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer r = g.AddComponent<MeshRenderer>();
		r.sharedMaterials = mats;
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
		Bounds mb = mesh.bounds;
		for (int i = 0; i < 8; i++)
		{
			Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
			Vector3 p = m.MultiplyPoint3x4(c);
			if (!any)
			{
				bounds = new Bounds(p, Vector3.zero);
				any = true;
			}
			else
			{
				bounds.Encapsulate(p);
			}
		}
	}

	private static void ReleaseModelHandle()
	{
		if (!modelHandleSet)
		{
			return;
		}
		modelHandleSet = false;
		try
		{
			MdlAddressables.Release(modelHandle);
		}
		catch
		{
		}
	}

	// the avatar's change event (outfit, character): the model is rebuilt next time it is needed
	private static void HookAvatar()
	{
		AvatarAppearance app = Appearance();
		if (app == null || (appHooked != null && !appHooked.WasCollected && appHooked.Pointer == app.Pointer))
		{
			return;
		}
		try
		{
			avatarChanged ??= DelegateSupport.ConvertDelegate<AvatarAppearance.AvatarChanged>((Action<AvatarAppearance>)(a =>
			{
				modelDirty = true;
				if (state != State.Away)
				{
					ModelEnsure();
				}
			}));
			app.add_OnAvatarChanged(avatarChanged);
			appHooked = app;
			modelDirty = true;
		}
		catch (Exception ex)
		{
			Warn("avatar event", ex);
		}
	}
}
