using System;
using System.Collections.Generic;
using Definitions.Items;
using Il2CppInterop.Runtime;
using Mdl.Systems;
using Mdl.Ui;
using Mdl.Utils;
using Meta;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace DreamlightVR;

// The items by the backpack while it is out, in front of it (a curved panel between the bag and you) or above its
// opening ([UI] BackpackItemsPlace): a page of 14 slots at a time (two of the game's sets of 7), in the game's slot
// order, laid out as [UI] BackpackLayout: Blocks = each set a block of 4 over 3, Rows = rows of 5, each slot a spot facing you: the item's model with its count under
// it, a faint ring for an empty slot. After your slots come the next set you can buy (padlocked, with a buy button
// over it) and the set after that (crossed out): Backpack.Locked.cs. The page buttons (1, 2, ...) are a column of
// round buttons at the panel's right edge; touch one with a fingertip to show that page. The companion's slots (the
// backpack's extra slots, SizeWithoutExtras .. Size - 1) are a row below the panel with the pet's picture at its
// left.
// The hand at an item makes it grow a little, with a light buzz; gripping there takes it (Backpack.Use.cs).
// The models are not the game's prefabs: each prefab is loaded (MdlAddressables) and its meshes are drawn by our
// own renderers (without the "Grass Mask" quad and the LOD1 / LOD2 copies), sized so the largest side is
// [UI] BackpackItemSize. Items without meshes show their icon on a card. The loads are kept while the bag is out
// (releasing them would let the meshes we draw be unloaded) and released when it is put away.
// The cloud is rebuilt when the inventory changes: the game's inventory events (item added / removed / moved, sorted,
// companion changed), a re-read after each of our own actions, and a comparison of the slots four times a second while
// the bag is out (the events never arrived in backpack8 / 9).
internal static partial class Backpack
{
	private sealed class SlotInfo
	{
		public int Index;
		public int Id;
		public int Amount;
		// 0 a slot you have, 1 in the next set you can buy, 2 in the set after it, 3 a companion slot not yet had
		public int Lock;
		public string Prefab;
		public string Icon;
		// the game's slot markers (Backpack.Info.cs)
		public bool Quest, Gift;
	}

	private sealed class Spot
	{
		public SlotInfo Slot;
		public Transform T;
		public Transform Inner;
		public bool HasModel;
		public float Grow;
		// [UI] BackpackSlotLook2 Cloud: the cloud ring around it
		public CloudBack Ring;
		// the model's place in the spot, and its turn while hovered ([UI] BackpackHoverMotion Spin)
		public Vector3 InnerPos;
		public Quaternion InnerRot = Quaternion.identity;
		public float Spin;
		public bool Companion;
		public Vector3 Home;
		public int Order;
		// the count under it, and what it shows (what is left while some is in a hand)
		public TextMeshPro Count;
		public int Shown;
	}

	private sealed class Tab
	{
		// -1: the buy button
		public int Page;
		public Vector2 Half;
		public Transform T;
		public MeshRenderer Back;
		// an item went to a slot on its page: it pulses from then
		public float FlashAt = -10f;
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
	private static readonly List<Spot> spots = new List<Spot>();
	private static readonly List<Tab> tabs = new List<Tab>();
	private static readonly Dictionary<string, Loaded> prefabs = new Dictionary<string, Loaded>();
	private static readonly Dictionary<string, LoadedIcon> icons = new Dictionary<string, LoadedIcon>();
	private static readonly HashSet<string> sizeLogged = new HashSet<string>();
	private static int page, pages;
	private static string petIcon;
	private static Transform cloud, mainCloud, petCloud, tabRow;
	private static Vector3 petHome;
	private static bool cloudDirty = true;
	private static string markersBuilt;
	private static Spot hovered;
	// the cost of the slots' look, logged every PerfEvery s while the bag is open: frames, the ring placing, puffs
	private const float PerfEvery = 5f;
	private static float perfFrom = -1f;
	private static int perfFrames;
	private static double perfRingTicks;
	private static float perfWorst;
	// per hand: the slot its held item would go to on letting go
	private static readonly Spot[] dropAt = new Spot[2];
	private static readonly bool[] tabArmed = { true, true };
	private static Material discMat;
	private static TMP_FontAsset font;
	private static IntPtr dispatcherHooked;

	// spacing of the spots, in item sizes
	private const float Spacing = 1.4f;

	// ---- the inventory ----

	private static void ReadInventory()
	{
		mainSlots.Clear();
		petSlots.Clear();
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
				(pet ? petSlots : mainSlots).Add(new SlotInfo { Index = i });
				continue;
			}
			Item item = s.Item;
			SlotInfo info = new SlotInfo { Index = i, Id = item.ItemID, Amount = s.Amount };
			try
			{
				IItemData d = db.GetItemData(item);
				if (d != null)
				{
					info.Prefab = d.PrefabAddress;
					info.Icon = d.IconAddress;
					Marks(info, s, d);
				}
			}
			catch
			{
			}
			(pet ? petSlots : mainSlots).Add(info);
		}
		FindLockedSets(own);
		for (int i = 0; i < buyCount + laterCount; i++)
		{
			mainSlots.Add(new SlotInfo { Index = -1, Lock = i < buyCount ? 1 : 2 });
		}
		int per = PerPage;
		pages = Mathf.Max(1, (mainSlots.Count + per - 1) / per);
		page = Mathf.Clamp(page, 0, pages - 1);
		petIcon = ReadPet(out petMax);
		// the companion's slots it can't hold yet (it gets more as it grows: Pet.MaxInventorySlotsBonus)
		for (int i = petSlots.Count; i < petMax; i++)
		{
			petSlots.Add(new SlotInfo { Index = -1, Lock = 3 });
		}
	}

	private static int petMax, petMaxLogged = -1;

	// the assigned companion's picture and the most slots it can have (the game's companion row:
	// ExtraSlots.Initialize(icon, maxExtraSlots, extraSlotsCount) from the pet's IIsAssignable)
	private static string ReadPet(out int max)
	{
		max = 0;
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
					max = p.MaxInventorySlotsBonus;
					if (max != petMaxLogged)
					{
						petMaxLogged = max;
						Plugin.L.LogInfo("Backpack: companion slots: " + p.GrantedInventorySlots + " granted, " + p.GetCurrentInventorySlotsBonus() + " now, at most " + max);
					}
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

	private static int eventsLogged;
	private static float sigAt;
	private static long sigRead;
	private static int sigLogged;

	// the bag's size and each slot's item and amount, as one number
	private static long Signature()
	{
		ContainerInventory inv = BackpackContent.LocalPlayerBackpack;
		if (inv == null)
		{
			return 0;
		}
		int size = inv.Size;
		long h = size * 7919L + inv.SizeWithoutExtras;
		for (int i = 0; i < size; i++)
		{
			ContainerInventory.Types.Slot s = inv.GetSlot(i);
			int id = s != null && s.Amount > 0 ? s.Item.ItemID : 0;
			int n = s != null ? s.Amount : 0;
			h = h * 1000003L + id * 31L + n;
		}
		return h;
	}
	private static readonly List<float> refreshAt = new List<float>();

	// after something we asked the game for (move, drop, eat): read the inventory again in a moment
	private static void RefreshSoon()
	{
		refreshAt.Add(Time.unscaledTime + 0.5f);
		refreshAt.Add(Time.unscaledTime + 1.5f);
	}

	// an inventory event: the cloud is read again (the first 30 are logged)
	private static void Changed(string what, int id, int amount)
	{
		cloudDirty = true;
		if (eventsLogged++ < 30)
		{
			Plugin.L.LogInfo("Backpack: inventory event: " + what + (id != 0 ? " (item " + id + " x " + amount + ")" : ""));
		}
	}

	private static void HookEvents()
	{
		try
		{
			// the local player's dispatcher, the one the game's inventory menu listens to (InventoryContent.Dispatcher:
			// SystemRoot.Client.MetaClient.LocalPlayer.Dispatcher); the avatar's (PlayerAvatar.AvatarDispatcher) never
			// sent these (backpack8)
			ProfileEventDispatcher d = SystemRoot.Instance?.Client?.MetaClient?.LocalPlayer.Dispatcher;
			if (d == null || d.Pointer == dispatcherHooked)
			{
				return;
			}
			onAdded ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.ItemAdded>(
				(Action<IInventory, Item, int, ItemState, AddDetail>)((a, b, c, e, f) => Changed("item added", b.ItemID, c)));
			onRemoved ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.ItemRemoved>(
				(Action<IInventory, Item, int, ItemState, InvActionType>)((a, b, c, e, f) => Changed("item removed", b.ItemID, c)));
			onMoved ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.ItemMoved>(
				(Action<ContainerInventory, int, ContainerInventory, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>, Item, ItemState, int, Item, ItemState, int, ContainerInventoryMoveAction>)
				((a, b, c, e, f, g, h, i, j, k, l) => Changed("item moved", f.ItemID, h)));
			onSorted ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.InventorySorted>((Action<ContainerInventory>)(a => Changed("sorted", 0, 0)));
			onPet ??= DelegateSupport.ConvertDelegate<ProfileEventDispatcher.CurrentPetChanged>((Action<int, Item, Item>)((a, b, c) => Changed("companion changed", 0, 0)));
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
		riseArmed = true;
		// out of the bag: the items come out RiseDelayOut after the bag is taken, a little slower, the companion's too
		riseOpening = true;
		openedAt = Time.unscaledTime;
		distLogAt = Time.unscaledTime + 1f;
		hovered = null;
	}

	private static void CloudClose()
	{
		UseClose();
		ClearCloud();
		TipDots(false);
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
		cloud = mainCloud = petCloud = tabRow = null;
	}

	// ---- each frame ----

	private static void CloudTick()
	{
		// a marker place changed in the settings: built again, to compare
		if (MarkerKey() != markersBuilt && markersBuilt != null)
		{
			cloudDirty = true;
		}
		// our own actions read the inventory again a moment later too, whatever the events do
		for (int i = refreshAt.Count - 1; i >= 0; i--)
		{
			if (Time.unscaledTime >= refreshAt[i])
			{
				refreshAt.RemoveAt(i);
				cloudDirty = true;
			}
		}
		// the game's inventory events never reached us (backpack8 / 9 logged none: picking things up didn't show), so
		// while the bag is out its slots are compared four times a second
		if (!cloudDirty && Time.unscaledTime >= sigAt)
		{
			sigAt = Time.unscaledTime + 0.25f;
			if (Signature() != sigRead)
			{
				cloudDirty = true;
				if (sigLogged++ < 10)
				{
					Plugin.L.LogInfo("Backpack: the inventory changed; reading it again");
				}
			}
		}
		if (cloudDirty)
		{
			cloudDirty = false;
			sigRead = Signature();
			ReadInventory();
			LogMarks();
			CheckHeld();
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
		// in the world like the bag; real size (Place keeps the scale)
		cloud.localScale = Vector3.one * VRRig.S;
		mainCloud = new GameObject("Items").transform;
		mainCloud.SetParent(cloud, false);
		float size = Plugin.BackpackItemSize.Value;

		int per = PerPage;
		int first = page * per;
		int n = Mathf.Clamp(mainSlots.Count - first, 0, per);
		bool blocks = Blocks;
		int cols = blocks ? 4 : Mathf.Clamp(Mathf.RoundToInt(Plugin.BackpackSlotsPerRow.Value), 1, 12);
		int rowsAll = blocks ? (per + 6) / 7 * 2 : (per + cols - 1) / cols;
		float blockGap = blocks ? size * 0.4f : 0f;
		panelHeight = rowsAll * size * Spacing + (blocks ? (rowsAll / 2 - 1) * blockGap : 0f);
		for (int i = 0; i < n; i++)
		{
			Vector3 at = blocks ? BlockLayout(i, size, panelHeight, blockGap) : Layout(i, Mathf.Min(per, n), cols, rowsAll, size);
			spots.Add(MakeSpot(mainSlots[first + i], mainCloud, at, size, false));
		}
		float halfW = cols * size * Spacing * 0.5f;
		float topY = panelHeight * 0.5f - size * Spacing * 0.5f;

		// the buy button over the set you can buy (its slots on this page)
		Vector3 sum = Vector3.zero;
		int locked = 0;
		foreach (Spot sp in spots)
		{
			if (sp.Slot.Lock == 1)
			{
				sum += sp.Home;
				locked++;
			}
		}
		if (locked > 0)
		{
			BuyButton(sum / locked + Vector3.back * size * 0.7f, size);
		}

		// the companion's slots: a row (of 7) below the panel, the pet's picture at its left
		if (petSlots.Count > 0)
		{
			petCloud = new GameObject("Companion").transform;
			petCloud.SetParent(cloud, false);
			float small = size * 0.8f;
			// smaller slots: a row of up to 7 fits under a panel 4 or 5 wide
			int pc = 7;
			int rows = (petSlots.Count + pc - 1) / pc;
			// [UI] BackpackCompanionPlace: Lower / Handle under the panel, Left / Right beside it (a column of 2)
			string where = Plugin.BackpackCompanionPlace.Value;
			bool side = where == "Left" || where == "Right";
			if (side)
			{
				pc = 2;
				rows = (petSlots.Count + pc - 1) / pc;
				// past the panel's edge (on the right past the page buttons too)
				float half = (blocks ? 4 : cols) * size * Spacing * 0.5f + small * Spacing + (where == "Right" ? TabD + 0.02f : 0.01f);
				float x = where == "Right" ? half : -half;
				petCloud.localPosition = new Vector3(x, panelHeight * 0.5f - rows * small * Spacing * 0.5f - small * 0.6f, -x * x * 1.5f);
			}
			else
			{
				// above the bag the row is at the handle's height: moved towards you past the handle (only this row);
				// Lower takes it further down, leaving a gap around the handle to grab it
				bool above = Plugin.BackpackItemsPlace.Value == "Above";
				float clear = above ? HandleFront + HandleClear + small * 0.7f : 0f;
				float drop = above && where == "Lower" ? CompanionGap : 0f;
				petCloud.localPosition = new Vector3(0f, -(panelHeight * 0.5f + size * 0.4f + rows * small * Spacing * 0.5f + drop), -clear);
			}
			for (int i = 0; i < petSlots.Count; i++)
			{
				spots.Add(MakeSpot(petSlots[i], petCloud, Layout(i, petSlots.Count, pc, rows, small), small, true));
			}
			Transform pic = Card(petCloud, "Pet", small * 1.2f);
			if (side)
			{
				// over the column
				pic.localPosition = new Vector3(0f, (rows * 0.5f + 0.2f) * small * Spacing + small * 0.6f, 0f);
			}
			else
			{
				float px = Mathf.Min(pc, petSlots.Count) * small * Spacing * 0.5f + small;
				pic.localPosition = new Vector3(-px, (rows - 1) * 0.5f * small * Spacing, -px * px * 1.5f);
			}
			SetIcon(pic, petIcon);
			petHome = petCloud.localPosition;
		}

		// the page buttons: a column of round buttons at the panel's right edge, in its plane
		tabRow = new GameObject("Pages").transform;
		tabRow.SetParent(cloud, false);
		float tx = halfW + size * 0.6f;
		tabRow.localPosition = new Vector3(tx, topY, -tx * tx * 1.5f);
		for (int i = 0; i < pages && pages > 1; i++)
		{
			Tab t = new Tab { Page = i, Half = new Vector2(TabD, TabD) * 0.5f };
			GameObject tg = new GameObject("Page " + (i + 1));
			t.T = tg.transform;
			t.T.SetParent(tabRow, false);
			t.T.localPosition = new Vector3(0f, -i * (TabD + 0.008f), 0f);
			t.Back = Quad(t.T, "Back", new Vector2(TabD, TabD), new Color(1f, 1f, 1f, 0.55f));
			// dark and bold on the light disc, drawn after it
			TextMeshPro num = Text(t.T, (i + 1).ToString(), 0.15f, new Vector2(TabD, TabD), Vector3.back * 0.001f);
			num.color = new Color(0.12f, 0.1f, 0.22f, 1f);
			num.fontStyle = FontStyles.Bold;
			num.fontMaterial.renderQueue = t.Back.material.renderQueue + 1;
			tabs.Add(t);
		}
		for (int i = 0; i < spots.Count; i++)
		{
			spots[i].Order = i;
		}
		// drawn with the world or in the UI's own pass ([UI] BackpackPass); the notes and the item card are always in
		// the UI's pass, over everything
		ToPanelLayer(cloud);
		// and after the world's see-through things (smoke, mist, glows), so they draw over the panel only where they
		// are in front of it, not over all of it: its see-through parts (rings, buttons, texts, markers) 500 queues on
		AfterWorld(cloud);
		markersBuilt = MarkerKey();
		// the items come up out of the bag when it comes out and when the page changes (not when an item changes)
		riseStart = riseArmed ? (riseOpening ? openedAt + RiseDelayOut : Time.unscaledTime) : -100f;
		riseSlow = riseArmed && riseOpening;
		riseCompanion = riseArmed && riseOpening;
		riseArmed = riseOpening = false;
		Plugin.Verbose("Backpack: page " + (page + 1) + " of " + pages + ": " + n + " slots, " + petSlots.Count + " companion slots");
	}

	// a page change: quick; out of the bag: RiseDelayOut after it is taken (it comes round in front of you), a little
	// slower
	private const float RiseTime = 0.4f, RiseStagger = 0.025f, RiseTimeOut = 0.55f, RiseStaggerOut = 0.035f, RiseDelayOut = 0.4f;
	private static float riseStart = -100f, openedAt;
	private static bool riseArmed, riseOpening, riseSlow, riseCompanion;

	private static float RiseT => riseSlow ? RiseTimeOut : RiseTime;
	private static float RiseS => riseSlow ? RiseStaggerOut : RiseStagger;

	// a spot that comes out this time (the companion's only when the bag comes out, not on a page change)
	private static bool Rises(Spot sp) => !sp.Companion || riseCompanion;

	// each item from the bag's opening up to its place, one after another, in a small arc
	private static void Rise()
	{
		float now = Time.unscaledTime - riseStart;
		if (now > RiseT + spots.Count * RiseS + 0.1f)
		{
			foreach (Spot sp in spots)
			{
				sp.T.localPosition = sp.Home;
			}
			return;
		}
		Vector3 from = RiseFrom();
		float s = VRRig.S;
		foreach (Spot sp in spots)
		{
			if (!Rises(sp))
			{
				sp.T.localPosition = sp.Home;
				continue;
			}
			float t = Mathf.Clamp01((now - sp.Order * RiseS) / RiseT);
			float e = 1f - (1f - t) * (1f - t) * (1f - t);
			Vector3 home = sp.T.parent.TransformPoint(sp.Home);
			sp.T.position = Vector3.Lerp(from, home, e) + Vector3.up * (Mathf.Sin(e * Mathf.PI) * 0.05f * s);
		}
	}

	private static float RiseScale(Spot sp)
	{
		if (!Rises(sp))
		{
			return 1f;
		}
		float t = Mathf.Clamp01((Time.unscaledTime - riseStart - sp.Order * RiseS) / RiseT);
		return Mathf.Lerp(0.2f, 1f, 1f - (1f - t) * (1f - t));
	}

	private static bool Blocks => Plugin.BackpackLayout.Value == "Blocks";

	// above the bag: the companion row (under the panel, at the handle's height) is moved towards you until its
	// slots' backs are this far in front of the handle's front (real metres)
	private const float HandleClear = 0.02f;
	// [UI] BackpackCompanionPlace Lower: how much further down the companion row goes, for a gap around the handle
	private const float CompanionGap = 0.09f;

	// how far the companion row's middle slot's back is in front of the handle's front (real metres)
	private static float PetClearance() => -petCloud.localPosition.z - Plugin.BackpackItemSize.Value * 0.8f * 0.7f - HandleFront;

	// Blocks: two sets of 7 a page; Rows: [UI] BackpackSlotsPerPage4
	private static int PerPage => Blocks ? 14 : Mathf.Clamp(Mathf.RoundToInt(Plugin.BackpackSlotsPerPage.Value), 1, 64);

	// a set of 7 as a block: a row of 4, then a row of 3 under it, centred; the sets one under the other
	private static Vector3 BlockLayout(int i, float size, float height, float gap)
	{
		int set = i / 7, j = i % 7;
		int row = set * 2 + (j < 4 ? 0 : 1);
		int inRow = j < 4 ? 4 : 3;
		int col = j < 4 ? j : j - 4;
		float x = (col - (inRow - 1) * 0.5f) * size * Spacing;
		float y = height * 0.5f - size * Spacing * 0.5f - row * size * Spacing - set * gap;
		return new Vector3(x, y, -x * x * 1.5f);
	}

	// a page button's size (round)
	private const float TabD = 0.03f;


	private static float distLogAt = float.MaxValue;

	// the height of the item panel (local), for placing it above the bag
	private static float panelHeight;

	// rows from the top down, centred on the panel's middle; the outer spots curve towards you
	private static Vector3 Layout(int i, int n, int cols, int rows, float size)
	{
		int r = i / cols, c = i % cols;
		int inRow = Mathf.Min(cols, n - r * cols);
		float x = (c - (inRow - 1) * 0.5f) * size * Spacing;
		float y = ((rows - 1) * 0.5f - r) * size * Spacing;
		float z = -x * x * 1.5f;
		return new Vector3(x, y, z);
	}

	private static Spot MakeSpot(SlotInfo s, Transform parent, Vector3 at, float size, bool companion)
	{
		GameObject g = new GameObject(s.Id != 0 ? "Item " + s.Id : "Empty");
		Spot spot = new Spot { Slot = s, T = g.transform, Companion = companion };
		spot.T.SetParent(parent, false);
		spot.T.localPosition = at;
		spot.Home = at;
		if (s.Lock == 1)
		{
			// a slot to buy: a dark disc with a padlock
			Quad(spot.T, "Ring", new Vector2(size * 1.2f, size * 1.2f), new Color(0.05f, 0.05f, 0.08f, 0.55f), Vector3.forward * size * 0.4f);
			Padlock(spot.T, size);
			return spot;
		}
		if (s.Lock == 3)
		{
			// a companion slot it can't hold yet: a dim disc with a dim padlock
			Quad(spot.T, "Ring", new Vector2(size * 1.2f, size * 1.2f), new Color(0.05f, 0.05f, 0.08f, 0.3f), Vector3.forward * size * 0.4f);
			Padlock(spot.T, size, 0.4f);
			return spot;
		}
		if (s.Lock == 2)
		{
			// a slot that can't be bought yet: a faint ring, crossed out
			Quad(spot.T, "Ring", new Vector2(size * 1.2f, size * 1.2f), new Color(1f, 1f, 1f, 0.06f), Vector3.forward * size * 0.4f);
			Bar(spot.T, new Vector2(size * 0.9f, size * 0.06f), 45f, new Color(1f, 1f, 1f, 0.22f));
			Bar(spot.T, new Vector2(size * 0.9f, size * 0.06f), -45f, new Color(1f, 1f, 1f, 0.22f));
			return spot;
		}
		// a faint ring: an empty slot, or the place of an item; or ([UI] BackpackSlotLook2 Cloud, the default) a ring of the
		// tool wheel's cloud around it, circling it
		if (Plugin.BackpackSlotLook.Value == "Cloud")
		{
			spot.Ring = MakeCloud(spot.T, Vector3.forward * size * 0.4f, Vector2.zero, 3000, false, 0, size);
		}
		if (spot.Ring == null)
		{
			Quad(spot.T, "Ring", new Vector2(size * 1.2f, size * 1.2f), new Color(1f, 1f, 1f, s.Id != 0 ? 0.08f : 0.18f), Vector3.forward * size * 0.4f);
		}
		if (s.Id != 0)
		{
			spot.Count = CountBadge(spot.T, size);
			SetCount(spot.Count, s.Amount);
			spot.Shown = s.Amount;
			SpotMarks(spot, size);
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
		ToPanelLayer(s.T);
		s.InnerPos = s.Inner.localPosition;
		s.InnerRot = s.Inner.localRotation;
		s.HasModel = true;
		// shown again by UsePlace as what is left in the slot (a model loaded while its item is in a hand stays hidden)
		s.Shown = int.MinValue;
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
		if (PanelLayer != 0)
		{
			AlphaFill(t, body.transform);
		}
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
		cloud.localScale = new Vector3(s, s, s);
		Vector3 head = rig.Head.position;
		Vector3 up = Vector3.up;
		Vector3 c = BagCentre();
		Vector3 towards = Vector3.ProjectOnPlane(head - c, up);
		towards = towards.sqrMagnitude > 1e-6f ? towards.normalized : -rig.Head.forward;
		Vector3 at;
		bool above = Plugin.BackpackItemsPlace.Value == "Above";
		if (above)
		{
			// over the bag, its lowest row just above the handle (the companion row under it is moved clear of the
			// handle in BuildCloud)
			at = root.position + up * ((panelHeight * 0.5f + Plugin.BackpackItemSize.Value) * s);
		}
		else
		{
			// [UI] BackpackPanelGap in front of the bag body's front face (towards you), at the body's middle height
			at = c + towards * ((BagBounds.extents.z + Plugin.BackpackPanelGap.Value) * s);
		}
		Vector3 look = Vector3.ProjectOnPlane(at - head, up);
		Quaternion face = Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : rig.Head.forward, up);
		cloud.position = at;
		cloud.rotation = face;
		// once each time the bag comes out, a second after
		if (Time.unscaledTime > distLogAt)
		{
			distLogAt = float.MaxValue;
			string where;
			if (above)
			{
				where = "above the bag" + (petCloud != null ? "; the companion row's back " + PetClearance().ToString("F3") + " m in front of the handle's front" : "");
			}
			else
			{
				where = ((at - c).magnitude / s - BagBounds.extents.z).ToString("F2") + " m from the bag body's front face ("
					+ ((at - c).magnitude / s).ToString("F2") + " m from its middle, body " + BagBounds.size.z.ToString("F2") + " m deep)";
			}
			Plugin.L.LogInfo("Backpack: items " + where + ", " + ((at - head).magnitude / s).ToString("F2") + " m from your head; bag "
				+ ((c - head).magnitude / s).ToString("F2") + " m (view scale " + s.ToString("F2") + ")");
		}

		// the companion's slots: where they were built plus [UI] BackpackCompanionX / Y / Z (cm; x to your right, z
		// towards you), turned to face you, then [UI] BackpackCompanionTurn more (degrees, + to your right) and tipped by
		// [UI] BackpackCompanionTilt (degrees, + tops away from you)
		if (petCloud != null)
		{
			petCloud.localPosition = petHome + new Vector3(Plugin.BackpackCompanionX.Value, Plugin.BackpackCompanionY.Value, -Plugin.BackpackCompanionZ.Value) * 0.01f;
			Vector3 flat = Vector3.ProjectOnPlane(petCloud.position - head, up);
			Quaternion faceYou = Quaternion.LookRotation(flat.sqrMagnitude > 1e-6f ? flat : rig.Head.forward, up);
			petCloud.rotation = faceYou * Quaternion.Euler(Plugin.BackpackCompanionTilt.Value, Plugin.BackpackCompanionTurn.Value, 0f);
		}

		Rise();
		Hover(rig);
		UsePlace();
		InfoPlace();
	}

	// a small dot on each free hand's fingertip while the bag is out, to see what touches
	private static readonly Transform[] tipDots = new Transform[2];

	private static void TipDots(bool on)
	{
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			int i = (int)h;
			bool show = on && !(state == State.InHand && h == holder);
			if (tipDots[i] == null || tipDots[i].WasCollected)
			{
				if (!show)
				{
					continue;
				}
				GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
				UnityEngine.Object.Destroy(go.GetComponent<Collider>());
				go.name = "VR_BackpackTip";
				go.layer = UiPass.Layer;
				go.GetComponent<MeshRenderer>().sharedMaterial = Util.MakeUnlitMaterial(new Color(1f, 1f, 1f, 0.85f), 4001);
				tipDots[i] = go.transform;
			}
			if (tipDots[i].gameObject.activeSelf != show)
			{
				tipDots[i].gameObject.SetActive(show);
			}
			if (show)
			{
				tipDots[i].position = Tip(h);
				tipDots[i].localScale = Vector3.one * (0.008f * VRRig.S);
			}
		}
	}

	private static void Hover(VRRig rig)
	{
		TipDots(true);
		Spot near = null;
		float best = float.MaxValue;
		Hand who = Hand.Main;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			if (!Free(h) || held[(int)h] != null)
			{
				continue;
			}
			// the hand's grip point, the one that takes the item (Backpack.Use.cs)
			Vector3 tip = HandT(h).position;
			foreach (Spot sp in spots)
			{
				if (sp.Slot.Id == 0 || sp.Slot.Lock != 0)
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
		float reach = Plugin.BackpackItemSize.Value * VRRig.S;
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
		// a held item over another slot: that slot grows too, where letting go puts it
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			Held hd = Free(h) ? held[(int)h] : null;
			Spot to = hd != null ? SpotAtHand(h) : null;
			// its own slot too, once it looks empty (the whole stack in hand)
			if (to != null && to.Slot.Index == hd.Slot && to.Slot.Amount - HeldFrom(to.Slot.Index) > 0)
			{
				to = null;
			}
			if (to != dropAt[(int)h])
			{
				dropAt[(int)h] = to;
				if (to != null)
				{
					Controls.Haptic(h, 0.25f, 0.02f);
				}
			}
		}
		float dt = Time.unscaledDeltaTime;
		foreach (Spot sp in spots)
		{
			bool grow = sp == hovered || sp == dropAt[0] || sp == dropAt[1];
			sp.Grow = Mathf.MoveTowards(sp.Grow, grow ? 1f : 0f, dt * 6f);
			float k = (1f + 0.3f * sp.Grow) * RiseScale(sp);
			sp.T.localScale = new Vector3(k, k, k);
			HoverMotion(sp, dt);
			var sw = System.Diagnostics.Stopwatch.StartNew();
			RingTick(sp.Ring);
			perfRingTicks += sw.Elapsed.TotalMilliseconds;
		}
		TabPulse();
		Perf();
	}

	private static void AfterWorld(Transform t)
	{
		foreach (TextMeshPro tm in t.GetComponentsInChildren<TextMeshPro>(true))
		{
			Material fm = tm != null ? tm.fontMaterial : null;
			if (fm != null && fm.renderQueue >= 2450 && fm.renderQueue < 3500)
			{
				fm.renderQueue += 500;
			}
		}
		foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
		{
			// texts done above, through their own material
			if (r == null || r.GetComponent<TextMeshPro>() != null)
			{
				continue;
			}
			foreach (Material m in r.materials)
			{
				if (m != null && m.renderQueue >= 2450 && m.renderQueue < 3500)
				{
					m.renderQueue += 500;
				}
			}
		}
	}

	private static void Perf()
	{
		float now = Time.unscaledTime;
		float dt = Time.unscaledDeltaTime;
		if (perfFrom < 0f || now - perfFrom > PerfEvery * 3f)
		{
			// (re)started: the bag was just opened
			perfFrom = now;
			perfFrames = 0;
			perfRingTicks = 0;
			perfWorst = 0f;
			return;
		}
		perfFrames++;
		perfWorst = Mathf.Max(perfWorst, dt);
		if (now - perfFrom < PerfEvery)
		{
			return;
		}
		int rings = 0, puffs = 0, systems = 0;
		foreach (Spot sp in spots)
		{
			if (sp.Ring?.Particles == null)
			{
				continue;
			}
			rings++;
			foreach (ParticleSystem ps in sp.Ring.Particles)
			{
				if (ps != null && !ps.WasCollected)
				{
					systems++;
					puffs += ps.particleCount;
				}
			}
		}
		float span = now - perfFrom;
		Plugin.L.LogInfo("Backpack: perf, slots " + Plugin.BackpackSlotLook.Value
			+ (Plugin.BackpackSlotLook.Value == "Cloud" ? " (placed every " + Mathf.Clamp(Mathf.RoundToInt(Plugin.BackpackCloudEvery.Value), 1, 4) + " frames, life pace " + Plugin.BackpackCloudLife.Value.ToString("F2") + (rawState > 0 ? ", in memory" : ", through the interop") + ")" : "") + ": " + perfFrames + " frames in " + span.ToString("F1") + " s, "
			+ (span * 1000f / Mathf.Max(1, perfFrames)).ToString("F2") + " ms a frame (worst " + (perfWorst * 1000f).ToString("F1") + " ms), "
			+ spots.Count + " slots, " + rings + " cloud rings (" + systems + " particle systems, " + puffs + " puffs), placing the puffs "
			+ (perfRingTicks / Mathf.Max(1, perfFrames)).ToString("F3") + " ms a frame");
		perfFrom = now;
		perfFrames = 0;
		perfRingTicks = 0;
		perfWorst = 0f;
	}

	// a page button an item went to pulses twice
	private static void TabPulse()
	{
		float now = Time.unscaledTime;
		foreach (Tab t in tabs)
		{
			if (t.T == null || t.T.WasCollected)
			{
				continue;
			}
			float x = (now - t.FlashAt) / 0.7f;
			float k = x >= 0f && x < 1f ? 1f + 0.35f * Mathf.Abs(Mathf.Sin(x * Mathf.PI * 2f)) : 1f;
			t.T.localScale = new Vector3(k, k, k);
		}
	}

	// the page button of a slot not on this page (null: on it, a companion slot, or no buttons)
	private static Tab PageTabOf(int slot)
	{
		int k = mainSlots.FindIndex(x => x.Index == slot);
		if (k < 0)
		{
			return null;
		}
		int p = k / PerPage;
		return p == page ? null : tabs.Find(t => t.Page == p);
	}

	// [UI] BackpackPass: the layer the bag's panel and the items taken from it are drawn on. AsUI: the UI's own layer
	// when the VR UI is drawn apart from the world (UiPass: after the world's anti-aliasing and upscaling, so sharp;
	// laid over the world without its depth), else the world's (0). World: always 0.
	private static int PanelLayer => Plugin.BackpackPass.Value == "AsUI" && UiPass.Active ? UiPass.Layer : 0;

	// a part of the panel (or a held item) onto PanelLayer. In the UI's pass our see-through pieces get a plain depth
	// test: their shader (UI/Default, TMP) otherwise takes the canvases' global one, which can be Always there (the
	// slot discs were drawn over the models).
	private static void ToPanelLayer(Transform t)
	{
		int layer = PanelLayer;
		SetLayer(t, layer);
		if (layer == 0)
		{
			return;
		}
		foreach (TextMeshPro tm in t.GetComponentsInChildren<TextMeshPro>(true))
		{
			Material m = tm != null ? tm.fontMaterial : null;
			m?.SetFloat("unity_GUIZTestMode", (float)CompareFunction.LessEqual);
		}
		foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
		{
			if (r == null || r.GetComponent<TextMeshPro>() != null)
			{
				continue;
			}
			foreach (Material m in r.sharedMaterials)
			{
				if (m != null && m.shader != null && m.shader.name == "UI/Default" && m != alphaFillMat)
				{
					m.SetFloat("unity_GUIZTestMode", (float)CompareFunction.LessEqual);
				}
			}
		}
	}

	// In the UI's pass the picture is laid over the world by its alpha; the game's shaders don't write a solid alpha
	// (it holds their own data), so the items came out see-through (grey). An alpha-only copy of each model sets it
	// solid where the model is: drawn after the opaque things, writing alpha only, no depth test (where something
	// of the panel is in front, that is drawn over it anyway).
	private static Material alphaFillMat;

	private static void AlphaFill(Transform model, Transform body)
	{
		if (alphaFillMat == null)
		{
			Shader ui = Shader.Find("UI/Default");
			if (ui == null)
			{
				return;
			}
			alphaFillMat = new Material(ui) { color = Color.white, renderQueue = 2460 };
			alphaFillMat.SetFloat("_ColorMask", (float)ColorWriteMask.Alpha);
			alphaFillMat.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
		}
		GameObject fill = new GameObject("AlphaFill");
		fill.transform.SetParent(model, false);
		fill.transform.localPosition = body.localPosition;
		fill.transform.localRotation = body.localRotation;
		fill.transform.localScale = body.localScale;
		for (int i = 0; i < body.childCount; i++)
		{
			Transform c = body.GetChild(i);
			MeshFilter mf = c.GetComponent<MeshFilter>();
			if (mf == null || mf.sharedMesh == null)
			{
				continue;
			}
			GameObject g = new GameObject("Fill");
			g.transform.SetParent(fill.transform, false);
			g.transform.localPosition = c.localPosition;
			g.transform.localRotation = c.localRotation;
			g.transform.localScale = c.localScale;
			g.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
			MeshRenderer r = g.AddComponent<MeshRenderer>();
			int n = Mathf.Max(1, mf.sharedMesh.subMeshCount);
			var mats = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(n);
			for (int k = 0; k < n; k++)
			{
				mats[k] = alphaFillMat;
			}
			r.sharedMaterials = mats;
			r.shadowCastingMode = ShadowCastingMode.Off;
			r.receiveShadows = false;
		}
	}

	// [UI] BackpackHoverMotion: the hovered item sways gently (rocking and bobbing) or turns slowly, easing in and out
	// with the hover; Off keeps it still
	private static void HoverMotion(Spot sp, float dt)
	{
		if (sp.Inner == null || sp.Inner.WasCollected || !sp.HasModel)
		{
			return;
		}
		string mode = Plugin.BackpackHoverMotion.Value;
		float w = mode == "Off" ? 0f : sp.Grow;
		float t = Time.unscaledTime + sp.Order * 0.37f;
		if (mode == "Spin" && w > 0f)
		{
			sp.Spin = (sp.Spin + dt * 70f * w) % 360f;
		}
		else
		{
			// back to facing you, the short way round
			sp.Spin = Mathf.MoveTowardsAngle(sp.Spin, 0f, dt * 200f);
		}
		Quaternion turn = Quaternion.Euler(0f, sp.Spin, 0f);
		Vector3 pos = sp.InnerPos;
		if (mode == "Sway" && w > 0f)
		{
			float size = Plugin.BackpackItemSize.Value;
			turn = Quaternion.Euler(Mathf.Sin(t * 1.7f) * 7f * w, Mathf.Sin(t * 1.1f) * 10f * w, Mathf.Sin(t * 1.3f) * 6f * w) * turn;
			pos += Vector3.up * (Mathf.Sin(t * 2.2f) * 0.05f * size * w);
		}
		sp.Inner.localRotation = turn * sp.InnerRot;
		sp.Inner.localPosition = pos;
	}

	// a fingertip pressing a page button shows that page (once per touch)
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
				if (Mathf.Abs(local.x) < t.Half.x && Mathf.Abs(local.y) < t.Half.y && local.z > -press && local.z < press)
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
			if (hit.Page < 0)
			{
				Buy(h);
				continue;
			}
			Controls.Haptic(h, 0.3f, 0.03f);
			if (hit.Page != page)
			{
				page = hit.Page;
				riseArmed = true;
				BuildCloud();
				return;
			}
		}
		foreach (Tab t in tabs)
		{
			if (t.Back != null && t.Page >= 0)
			{
				t.Back.material.color = new Color(1f, 1f, 1f, t.Page == page ? 0.92f : 0.55f);
			}
		}
	}

	// ---- small pieces ----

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

	private static TextMeshPro Text(Transform parent, string s, float fontSize, Vector2 box, Vector3 at)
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
		return t;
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
