using System;
using System.Collections.Generic;
using Definitions.Items;
using Il2CppInterop.Runtime;
using Mdl.Ui;
using Mdl.Utils;
using Meta;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace DreamlightVR;

// The items over the backpack's opening, while the bag is out: one category at a time (the game's own item types,
// as Item.GetSubTypeEnum names them; the flat inventory has no category tabs of its own, only sorting), each slot
// of that category a spot in a shallow dome facing you: the item's model with its count under it, a faint ring
// for each empty slot. The categories are small tabs on the side of the bag facing you; touch one with a
// fingertip ([UI] FingerTip) to show it. The companion's slots (the backpack's extra slots, SizeWithoutExtras ..
// Size - 1) are a small cloud of their own beside the main one, under the pet's picture, with a pouch card on the
// bag's side.
// A fingertip near an item makes it grow a little, with a light buzz. Nothing is taken or moved yet.
// The models are not the game's prefabs: each prefab is loaded (MdlAddressables) and its meshes are drawn by our
// own renderers (without the "Grass Mask" quad and the LOD1 / LOD2 copies), sized so the largest side is
// [UI] BackpackItemSize. Items without meshes show their icon on a card. The loads are kept while the bag is out
// (releasing them would let the meshes we draw be unloaded) and released when it is put away.
// The cloud is rebuilt from the game's inventory events (item added / removed / moved, sorted, companion changed).
internal static partial class Backpack
{
	private sealed class SlotInfo
	{
		public int Index;
		public int Id;
		public int Amount;
		public string Category;
		public string Prefab;
		public string Icon;
	}

	private sealed class Spot
	{
		public SlotInfo Slot;
		public Transform T;
		public Transform Inner;
		public bool HasModel;
		public float Grow;
		public bool Companion;
	}

	private sealed class Tab
	{
		public string Category;
		public Transform T;
		public MeshRenderer Back;
	}

	private sealed class Loaded
	{
		public AsyncOperationHandle<GameObject> Handle;
		public bool Done;
		public GameObject Prefab;
	}

	private sealed class LoadedIcon
	{
		public AsyncOperationHandle<Sprite> Handle;
		public bool Done;
		public Sprite Sprite;
	}

	private static readonly List<SlotInfo> mainSlots = new List<SlotInfo>();
	private static readonly List<SlotInfo> petSlots = new List<SlotInfo>();
	private static readonly List<string> categories = new List<string>();
	private static readonly List<Spot> spots = new List<Spot>();
	private static readonly List<Tab> tabs = new List<Tab>();
	private static readonly Dictionary<string, Loaded> prefabs = new Dictionary<string, Loaded>();
	private static readonly Dictionary<string, LoadedIcon> icons = new Dictionary<string, LoadedIcon>();
	private static readonly HashSet<string> sizeLogged = new HashSet<string>();
	private static string category;
	private static int mainEmpty;
	private static string petIcon;
	private static Transform cloud, mainCloud, petCloud, tabRow, pouch;
	private static bool cloudDirty = true;
	private static Spot hovered;
	private static readonly bool[] tabArmed = { true, true };
	private static Material discMat;
	private static TMP_FontAsset font;
	private static IntPtr dispatcherHooked;

	// spacing of the spots, in item sizes
	private const float Spacing = 1.7f;

	// ---- the inventory ----

	private static void ReadInventory()
	{
		mainSlots.Clear();
		petSlots.Clear();
		mainEmpty = 0;
		ContainerInventory inv = BackpackContent.LocalPlayerBackpack;
		if (inv == null)
		{
			return;
		}
		ItemDatabase db = ItemDatabase.Instance;
		int own = inv.SizeWithoutExtras;
		int size = inv.Size;
		for (int i = 0; i < size; i++)
		{
			ContainerInventory.Types.Slot s = inv.GetSlot(i);
			bool pet = i >= own;
			if (s == null || s.Amount <= 0)
			{
				if (pet)
				{
					petSlots.Add(new SlotInfo { Index = i });
				}
				else
				{
					mainEmpty++;
				}
				continue;
			}
			Item item = s.Item;
			SlotInfo info = new SlotInfo { Index = i, Id = item.ItemID, Amount = s.Amount };
			try
			{
				string sub = item.GetSubTypeEnum()?.ToString();
				info.Category = string.IsNullOrEmpty(sub) ? item.Type.ToString() : sub;
			}
			catch
			{
				info.Category = "Other";
			}
			try
			{
				IItemData d = db.GetItemData(item);
				if (d != null)
				{
					info.Prefab = d.PrefabAddress;
					info.Icon = d.IconAddress;
				}
			}
			catch
			{
			}
			(pet ? petSlots : mainSlots).Add(info);
		}
		categories.Clear();
		foreach (SlotInfo s in mainSlots)
		{
			if (!categories.Contains(s.Category))
			{
				categories.Add(s.Category);
			}
		}
		if (category == null || !categories.Contains(category))
		{
			category = categories.Count > 0 ? categories[0] : null;
		}
		petIcon = PetIcon();
	}

	// the assigned companion's picture
	private static string PetIcon()
	{
		try
		{
			ProfilePlayer pp = BackpackContent.PlayerProfile;
			var pets = pp?.Pets;
			int n = pets != null ? pets.Count : 0;
			for (int i = 0; i < n; i++)
			{
				Pet p = pets[i];
				if (p != null && p.IsAssigned)
				{
					return p.AvatarIconAddress;
				}
			}
		}
		catch
		{
		}
		return null;
	}

	// the game's inventory events: the cloud is rebuilt on the next frame
	private static ProfileEventDispatcher.ItemAdded onAdded;
	private static ProfileEventDispatcher.ItemRemoved onRemoved;
	private static ProfileEventDispatcher.ItemMoved onMoved;
	private static ProfileEventDispatcher.InventorySorted onSorted;
	private static ProfileEventDispatcher.CurrentPetChanged onPet;

	private static void HookEvents()
	{
		try
		{
			ProfileEventDispatcher d = Game.LocalPlayer?.AvatarDispatcher;
			if (d == null || d.Pointer == dispatcherHooked)
			{
				return;
			}
			onAdded ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.ItemAdded>(
				(Action<IInventory, Item, int, ItemState, AddDetail>)((a, b, c, e, f) => cloudDirty = true));
			onRemoved ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.ItemRemoved>(
				(Action<IInventory, Item, int, ItemState, InvActionType>)((a, b, c, e, f) => cloudDirty = true));
			onMoved ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.ItemMoved>(
				(Action<ContainerInventory, int, ContainerInventory, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>, Item, ItemState, int, Item, ItemState, int, ContainerInventoryMoveAction>)
				((a, b, c, e, f, g, h, i, j, k, l) => cloudDirty = true));
			onSorted ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.InventorySorted>((Action<ContainerInventory>)(a => cloudDirty = true));
			onPet ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.CurrentPetChanged>((Action<int, Item, Item>)((a, b, c) => cloudDirty = true));
			d.add_OnItemAdded(onAdded);
			d.add_OnItemRemoved(onRemoved);
			d.add_OnItemMoved(onMoved);
			d.add_OnInventorySorted(onSorted);
			d.add_OnCurrentPetChanged(onPet);
			dispatcherHooked = d.Pointer;
			Plugin.L.LogInfo("Backpack: listening to the inventory's events");
		}
		catch (Exception ex)
		{
			// without them the cloud is only read when the bag comes out
			Warn("inventory events", ex);
		}
	}

	// ---- open / close ----

	private static void CloudOpen()
	{
		HookEvents();
		cloudDirty = true;
		hovered = null;
	}

	private static void CloudClose()
	{
		ClearCloud();
		foreach (Loaded l in prefabs.Values)
		{
			try
			{
				MdlAddressables.Release(l.Handle);
			}
			catch
			{
			}
		}
		prefabs.Clear();
		foreach (LoadedIcon l in icons.Values)
		{
			try
			{
				MdlAddressables.Release(l.Handle);
			}
			catch
			{
			}
		}
		icons.Clear();
	}

	private static void ClearCloud()
	{
		spots.Clear();
		tabs.Clear();
		hovered = null;
		if (cloud != null && !cloud.WasCollected)
		{
			UnityEngine.Object.Destroy(cloud.gameObject);
		}
		cloud = mainCloud = petCloud = tabRow = pouch = null;
	}

	// ---- each frame ----

	private static void CloudTick()
	{
		if (cloudDirty)
		{
			cloudDirty = false;
			ReadInventory();
			BuildCloud();
		}
		// models that finished loading
		foreach (Spot s in spots)
		{
			if (!s.HasModel && s.Slot.Id != 0)
			{
				TryModel(s);
			}
		}
		PendingIcons();
		Tabs();
	}

	private static void BuildCloud()
	{
		ClearCloud();
		VRRig rig = VRRig.I;
		GameObject go = new GameObject("VR_BackpackCloud");
		cloud = go.transform;
		cloud.SetParent(rig.Holder, false);
		cloud.localScale = Vector3.one;
		mainCloud = new GameObject("Items").transform;
		mainCloud.SetParent(cloud, false);
		float size = Plugin.BackpackItemSize.Value;

		List<SlotInfo> shown = new List<SlotInfo>();
		foreach (SlotInfo s in mainSlots)
		{
			if (s.Category == category)
			{
				shown.Add(s);
			}
		}
		int n = shown.Count + mainEmpty;
		int cols = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(n * 1.6f)), 1, 8);
		for (int i = 0; i < n; i++)
		{
			SlotInfo s = i < shown.Count ? shown[i] : new SlotInfo { Index = -1 };
			spots.Add(MakeSpot(s, mainCloud, Layout(i, n, cols, size), size, false));
		}

		// the companion's slots, beside the main cloud
		if (petSlots.Count > 0)
		{
			petCloud = new GameObject("Companion").transform;
			petCloud.SetParent(cloud, false);
			float width = Mathf.Min(n, cols) * size * Spacing;
			petCloud.localPosition = new Vector3(width * 0.5f + size * 2f, 0f, 0f);
			float small = size * 0.8f;
			int pc = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(petSlots.Count)), 1, 4);
			for (int i = 0; i < petSlots.Count; i++)
			{
				spots.Add(MakeSpot(petSlots[i], petCloud, Layout(i, petSlots.Count, pc, small), small, true));
			}
			int rows = (petSlots.Count + pc - 1) / pc;
			Transform pic = Card(petCloud, "Pet", small * 1.2f);
			pic.localPosition = new Vector3(0f, rows * small * Spacing + small * 0.6f, 0f);
			SetIcon(pic, petIcon);
			pouch = Card(cloud, "Pouch", 0.05f);
			SetIcon(pouch, petIcon);
		}

		// the tabs
		tabRow = new GameObject("Tabs").transform;
		tabRow.SetParent(cloud, false);
		const float tabW = 0.07f, tabH = 0.024f;
		int perRow = Mathf.Max(1, Mathf.FloorToInt(Mathf.Max(BagBounds.size.x, 0.2f) / (tabW + 0.005f)));
		for (int i = 0; i < categories.Count; i++)
		{
			Tab t = new Tab { Category = categories[i] };
			GameObject tg = new GameObject("Tab " + categories[i]);
			t.T = tg.transform;
			t.T.SetParent(tabRow, false);
			int r = i / perRow, c = i % perRow;
			int inRow = Mathf.Min(perRow, categories.Count - r * perRow);
			t.T.localPosition = new Vector3((c - (inRow - 1) * 0.5f) * (tabW + 0.005f), -r * (tabH + 0.005f), 0f);
			t.Back = Quad(t.T, "Back", new Vector2(tabW, tabH), new Color(1f, 1f, 1f, 0.25f));
			Text(t.T, Pretty(categories[i]), 0.1f, new Vector2(tabW, tabH), Vector3.back * 0.001f);
			tabs.Add(t);
		}
		Plugin.Verbose("Backpack: " + category + ": " + shown.Count + " items, " + mainEmpty + " empty, " + petSlots.Count + " companion slots, " + categories.Count + " tabs");
	}

	// rows from the bottom up, centred; the outer spots curve towards you (a shallow dome)
	private static Vector3 Layout(int i, int n, int cols, float size)
	{
		int r = i / cols, c = i % cols;
		int inRow = Mathf.Min(cols, n - r * cols);
		float x = (c - (inRow - 1) * 0.5f) * size * Spacing;
		float y = r * size * Spacing;
		float z = -x * x * 1.5f;
		return new Vector3(x, y, z);
	}

	private static Spot MakeSpot(SlotInfo s, Transform parent, Vector3 at, float size, bool companion)
	{
		GameObject g = new GameObject(s.Id != 0 ? "Item " + s.Id : "Empty");
		Spot spot = new Spot { Slot = s, T = g.transform, Companion = companion };
		spot.T.SetParent(parent, false);
		spot.T.localPosition = at;
		// a faint ring: an empty slot, or the place of an item
		Quad(spot.T, "Ring", new Vector2(size * 1.2f, size * 1.2f), new Color(1f, 1f, 1f, s.Id != 0 ? 0.08f : 0.18f), Vector3.forward * size * 0.4f);
		if (s.Id != 0)
		{
			if (s.Amount > 1)
			{
				Text(spot.T, s.Amount.ToString(), 0.12f, new Vector2(size * 1.2f, size * 0.4f), new Vector3(0f, -size * 0.75f, 0f));
			}
			Request(s);
		}
		return spot;
	}

	private static void Request(SlotInfo s)
	{
		if (!string.IsNullOrEmpty(s.Prefab) && !prefabs.ContainsKey(s.Prefab))
		{
			try
			{
				prefabs[s.Prefab] = new Loaded { Handle = MdlAddressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)s.Prefab) };
			}
			catch (Exception ex)
			{
				Warn("load " + s.Prefab, ex);
			}
		}
		RequestIcon(s.Icon);
	}

	private static void RequestIcon(string addr)
	{
		if (string.IsNullOrEmpty(addr) || icons.ContainsKey(addr))
		{
			return;
		}
		try
		{
			icons[addr] = new LoadedIcon { Handle = MdlAddressables.LoadAssetAsync<Sprite>((Il2CppSystem.Object)(Il2CppSystem.String)addr) };
		}
		catch (Exception ex)
		{
			Warn("icon " + addr, ex);
		}
	}

	// the item's model once its prefab is loaded; no meshes (or no prefab): its icon on a card
	private static void TryModel(Spot s)
	{
		float size = s.Companion ? Plugin.BackpackItemSize.Value * 0.8f : Plugin.BackpackItemSize.Value;
		Loaded l = null;
		if (!string.IsNullOrEmpty(s.Slot.Prefab) && prefabs.TryGetValue(s.Slot.Prefab, out l))
		{
			if (!l.Done)
			{
				if (!l.Handle.IsDone)
				{
					return;
				}
				l.Done = true;
				l.Prefab = l.Handle.Status == AsyncOperationStatus.Succeeded ? l.Handle.Result : null;
			}
			if (l.Prefab != null)
			{
				s.Inner = ItemModel(l.Prefab, s.T, size, s.Slot.Prefab);
			}
		}
		if (s.Inner == null)
		{
			if (!string.IsNullOrEmpty(s.Slot.Icon) && icons.TryGetValue(s.Slot.Icon, out LoadedIcon li) && !li.Handle.IsDone)
			{
				return;
			}
			Transform card = Card(s.T, "Icon", size);
			SetIcon(card, s.Slot.Icon);
			s.Inner = card;
		}
		s.HasModel = true;
	}

	private static Transform ItemModel(GameObject prefab, Transform parent, float size, string addr)
	{
		GameObject inner = new GameObject("Model");
		Transform t = inner.transform;
		t.SetParent(parent, false);
		GameObject body = new GameObject("Meshes");
		body.transform.SetParent(t, false);
		Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
		Bounds b = default;
		bool any = false;
		var renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
		foreach (MeshRenderer mr in renderers)
		{
			if (mr == null || mr.name.IndexOf("Grass Mask", StringComparison.OrdinalIgnoreCase) >= 0 || IsLowerLod(mr))
			{
				continue;
			}
			MeshFilter mf = mr.GetComponent<MeshFilter>();
			if (mf == null || mf.sharedMesh == null)
			{
				continue;
			}
			AddMesh(body.transform, mf.sharedMesh, mr.sharedMaterials, toRoot * mr.transform.localToWorldMatrix, ref b, ref any);
		}
		if (!any)
		{
			UnityEngine.Object.Destroy(inner);
			return null;
		}
		foreach (Transform c in body.GetComponentsInChildren<Transform>(true))
		{
			c.gameObject.layer = 0;
		}
		if (sizeLogged.Add(addr))
		{
			Plugin.L.LogInfo("Backpack: item " + prefab.name + " drawn size " + b.size.ToString("F3") + " (" + addr + ")");
		}
		float k = size / Mathf.Max(1e-4f, Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)));
		body.transform.localScale = new Vector3(k, k, k);
		body.transform.localPosition = -b.center * k;
		return t;
	}

	// a "_LOD1" / "_LOD2" copy with an LOD0 next to it
	private static bool IsLowerLod(MeshRenderer mr)
	{
		string n = mr.name;
		int at = n.IndexOf("LOD", StringComparison.OrdinalIgnoreCase);
		if (at < 0 || at + 3 >= n.Length || n[at + 3] == '0')
		{
			return false;
		}
		Transform p = mr.transform.parent;
		if (p == null)
		{
			return false;
		}
		string zero = n.Substring(0, at + 3) + "0";
		for (int i = 0; i < p.childCount; i++)
		{
			if (p.GetChild(i).name.StartsWith(zero, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		// LOD0 as the parent itself (e.g. Peridot: OvalCut_LOD0 with OvalCut_LOD1 beside it under the root)
		return false;
	}

	// ---- placing, hover, tabs ----

	private static void CloudPlace()
	{
		if (cloud == null || cloud.WasCollected)
		{
			return;
		}
		VRRig rig = VRRig.I;
		float s = VRRig.S;
		Vector3 head = rig.Head.position;
		Vector3 top = root.position;
		Vector3 up = rig.Holder.up;
		Vector3 at = top + up * (Plugin.BackpackItemSize.Value * 1.2f * s);
		Vector3 look = at - head;
		look = Vector3.ProjectOnPlane(look, up);
		Quaternion face = Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : rig.Head.forward, up);
		cloud.position = at;
		cloud.rotation = face;

		// tabs and pouch on the bag's side towards you
		Vector3 c = BagCentre();
		Vector3 towards = Vector3.ProjectOnPlane(head - c, up).normalized;
		float depth = BagBounds.extents.z * s;
		float side = BagBounds.extents.x * s;
		if (tabRow != null)
		{
			tabRow.position = c + towards * (depth + 0.01f * s) + up * (BagBounds.extents.y * 0.3f * s);
			tabRow.rotation = Quaternion.LookRotation(-towards, up);
		}
		if (pouch != null)
		{
			Vector3 right = Vector3.Cross(up, towards);
			pouch.position = c - right * (side + 0.01f * s) + towards * (depth * 0.3f);
			pouch.rotation = Quaternion.LookRotation(-towards, up);
		}

		Hover(rig);
	}

	private static void Hover(VRRig rig)
	{
		Spot near = null;
		float best = float.MaxValue;
		Hand who = Hand.Main;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			if (state == State.InHand && h == holder)
			{
				continue;
			}
			Vector3 tip = Tip(h);
			foreach (Spot sp in spots)
			{
				if (sp.Slot.Id == 0)
				{
					continue;
				}
				float d = (sp.T.position - tip).magnitude;
				if (d < best)
				{
					best = d;
					near = sp;
					who = h;
				}
			}
		}
		float reach = Plugin.BackpackItemSize.Value * 0.8f * VRRig.S;
		if (near != null && best < reach)
		{
			if (near != hovered)
			{
				hovered = near;
				Controls.Haptic(who, 0.25f, 0.02f);
			}
		}
		else if (hovered != null && (near != hovered || best > reach * 1.3f))
		{
			hovered = null;
		}
		float dt = Time.unscaledDeltaTime;
		foreach (Spot sp in spots)
		{
			sp.Grow = Mathf.MoveTowards(sp.Grow, sp == hovered ? 1f : 0f, dt * 6f);
			float k = 1f + 0.3f * sp.Grow;
			sp.T.localScale = new Vector3(k, k, k);
		}
	}

	// a fingertip pressing a tab shows its category (once per touch)
	private static void Tabs()
	{
		if (tabs.Count == 0)
		{
			return;
		}
		const float press = 0.015f;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			if (state == State.InHand && h == holder)
			{
				continue;
			}
			int i = (int)h;
			Vector3 tip = Tip(h);
			Tab hit = null;
			foreach (Tab t in tabs)
			{
				Vector3 local = t.T.InverseTransformPoint(tip);
				if (Mathf.Abs(local.x) < 0.035f && Mathf.Abs(local.y) < 0.012f && local.z > -press && local.z < press)
				{
					hit = t;
					break;
				}
			}
			if (hit == null)
			{
				tabArmed[i] = true;
				continue;
			}
			if (!tabArmed[i])
			{
				continue;
			}
			tabArmed[i] = false;
			Controls.Haptic(h, 0.3f, 0.03f);
			if (hit.Category != category)
			{
				category = hit.Category;
				BuildCloud();
				return;
			}
		}
		foreach (Tab t in tabs)
		{
			if (t.Back != null)
			{
				t.Back.material.color = new Color(1f, 1f, 1f, t.Category == category ? 0.55f : 0.2f);
			}
		}
	}

	// ---- small pieces ----

	private static string Pretty(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "";
		}
		if (s == "Consummable")
		{
			s = "Consumable";
		}
		System.Text.StringBuilder sb = new System.Text.StringBuilder();
		for (int i = 0; i < s.Length; i++)
		{
			if (i > 0 && char.IsUpper(s[i]) && !char.IsUpper(s[i - 1]))
			{
				sb.Append(' ');
			}
			sb.Append(s[i]);
		}
		return sb.ToString();
	}

	private static MeshRenderer Quad(Transform parent, string name, Vector2 size, Color color, Vector3 at = default)
	{
		GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
		UnityEngine.Object.Destroy(q.GetComponent<Collider>());
		q.name = name;
		q.layer = UiPass.Layer;
		q.transform.SetParent(parent, false);
		q.transform.localPosition = at;
		q.transform.localScale = new Vector3(size.x, size.y, 1f);
		discMat ??= new Material(Canvas.GetDefaultCanvasMaterial()) { mainTexture = Shapes.Circle.texture };
		MeshRenderer r = q.GetComponent<MeshRenderer>();
		r.material = new Material(discMat);
		r.material.color = color;
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
		return r;
	}

	// a square card for a picture (set by SetIcon)
	private static Transform Card(Transform parent, string name, float size)
	{
		GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
		UnityEngine.Object.Destroy(q.GetComponent<Collider>());
		q.name = name;
		q.layer = UiPass.Layer;
		q.transform.SetParent(parent, false);
		q.transform.localScale = new Vector3(size, size, 1f);
		MeshRenderer r = q.GetComponent<MeshRenderer>();
		r.material = new Material(Canvas.GetDefaultCanvasMaterial());
		r.material.color = new Color(1f, 1f, 1f, 0.9f);
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
		return q.transform;
	}

	// the icon's sprite on a card (its part of the atlas), once loaded; else left plain
	private static void SetIcon(Transform card, string addr)
	{
		if (card == null || string.IsNullOrEmpty(addr))
		{
			return;
		}
		RequestIcon(addr);
		if (!icons.TryGetValue(addr, out LoadedIcon li))
		{
			return;
		}
		if (!li.Done)
		{
			if (!li.Handle.IsDone)
			{
				pendingIcons.Add((card, addr));
				return;
			}
			li.Done = true;
			li.Sprite = li.Handle.Status == AsyncOperationStatus.Succeeded ? li.Handle.Result : null;
		}
		Sprite sp = li.Sprite;
		if (sp == null || sp.texture == null)
		{
			return;
		}
		Material m = card.GetComponent<MeshRenderer>().material;
		m.mainTexture = sp.texture;
		Rect r = sp.textureRect;
		float w = sp.texture.width, h = sp.texture.height;
		m.mainTextureScale = new Vector2(r.width / w, r.height / h);
		m.mainTextureOffset = new Vector2(r.x / w, r.y / h);
	}

	private static readonly List<(Transform card, string addr)> pendingIcons = new List<(Transform, string)>();

	// cards whose icon was still loading
	private static void PendingIcons()
	{
		for (int i = pendingIcons.Count - 1; i >= 0; i--)
		{
			var (card, addr) = pendingIcons[i];
			if (card == null || card.WasCollected)
			{
				pendingIcons.RemoveAt(i);
				continue;
			}
			if (icons.TryGetValue(addr, out LoadedIcon li) && (li.Done || li.Handle.IsDone))
			{
				pendingIcons.RemoveAt(i);
				SetIcon(card, addr);
			}
		}
	}

	private static void Text(Transform parent, string s, float fontSize, Vector2 box, Vector3 at)
	{
		GameObject g = new GameObject("Text");
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = at;
		TextMeshPro t = g.AddComponent<TextMeshPro>();
		t.rectTransform.sizeDelta = box;
		t.text = s;
		t.fontSize = fontSize;
		t.alignment = TextAlignmentOptions.Center;
		t.color = Color.white;
		t.enableWordWrapping = false;
		t.overflowMode = TextOverflowModes.Overflow;
		TMP_FontAsset f = Font();
		if (f != null)
		{
			t.font = f;
		}
	}

	// the game's own font (a new text has none)
	private static TMP_FontAsset Font()
	{
		if (font != null && !font.WasCollected)
		{
			return font;
		}
		foreach (TMP_Text t in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
		{
			if (t != null && t.font != null)
			{
				font = t.font;
				break;
			}
		}
		return font;
	}
}
