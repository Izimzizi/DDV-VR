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
		// the handle (the top of the bag, in the middle) at the origin
		Vector3 top = new Vector3(b.center.x, b.max.y, b.center.z);
		body.transform.localPosition = -top;
		bagBounds = new Bounds(b.center - top, b.size);
		Plugin.L.LogInfo("Backpack: model " + prefab.name + " from the " + from + " instance, size " + b.size.ToString("F3") + " m");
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
