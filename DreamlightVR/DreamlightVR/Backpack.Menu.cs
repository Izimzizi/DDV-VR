using System;
using System.Collections.Generic;
using Definitions;
using Definitions.Items;
using Mdl.Systems;
using Mdl.Ui;
using Meta;
using UnityEngine;

namespace DreamlightVR;

// The game's own inventory menu, opened once out of sight, and the game's item actions that belong to it.
// Eating (BackpackContent.EatItem), drinking an elixir (ConsumeBuffElixir), using a consumable (ConsumeConsummable)
// and dropping (DropItem) are methods of the menu's BackpackContent and use its task definitions and sounds; the buy
// button (InventoryExpandButton) is the menu's too. The game keeps a menu it has opened (Menu.IsRecyclingEnabled), so
// it is opened once, the first time the bag comes out with no BackpackContent loaded: the HUD's inventory button
// (HudMenu.OnInventoryClicked), every canvas of the menu switched off the moment it appears, closed again
// (Menu.PopSelf) as soon as it has taken focus, and its canvases switched back on once it is gone. While it is
// open the game isn't counted as being in a menu (Game, ScreenPlace), so your view and the bag stay as they are.
// Moving items between slots doesn't need the menu: the game's transaction service (MoveInContainerInventoryAsync,
// as InventoryDragAndDrop does it).
internal static partial class Backpack
{
	private static BackpackContent content;
	private static bool warming;
	private static float warmUntil, warmFocusAt;
	private static Menu warmMenu;
	private static bool warmPopped;
	private static readonly List<Canvas> warmHidden = new List<Canvas>();

	/// <summary>The game's inventory menu is being opened and closed out of sight.</summary>
	public static bool Warming => warming;

	// the loaded BackpackContent (null until the menu was opened once)
	private static BackpackContent Content()
	{
		if (content != null && !content.WasCollected)
		{
			return content;
		}
		content = null;
		foreach (BackpackContent c in Resources.FindObjectsOfTypeAll<BackpackContent>())
		{
			if (c != null && c.gameObject.scene.IsValid())
			{
				content = c;
				break;
			}
		}
		return content;
	}

	// the bag came out: open the game's inventory once, hidden, if it isn't loaded
	private static void WarmMenu()
	{
		if (warming || Content() != null)
		{
			return;
		}
		try
		{
			HudMenu hud = UnityEngine.Object.FindObjectOfType<HudMenu>();
			if (hud == null)
			{
				Plugin.L.LogInfo("Backpack: the game's inventory isn't loaded and the HUD isn't there to open it");
				return;
			}
			warming = true;
			warmUntil = Time.unscaledTime + 8f;
			warmFocusAt = -1f;
			warmMenu = null;
			warmPopped = false;
			hud.OnInventoryClicked();
			Plugin.L.LogInfo("Backpack: opening the game's inventory out of sight (for eating, dropping and buying)");
		}
		catch (Exception ex)
		{
			warming = false;
			Warn("open the inventory", ex);
		}
	}

	// each frame and just before drawing while warming: hide the menu as soon as it is there, close it once it has
	// focus, show its canvases again once it is gone
	private static void WarmTick()
	{
		if (!warming)
		{
			return;
		}
		try
		{
			if (warmMenu == null || warmMenu.WasCollected)
			{
				warmMenu = FindInventoryMenu();
			}
			if (warmMenu != null)
			{
				HideCanvases(warmMenu);
				if (!warmPopped)
				{
					if (warmFocusAt < 0f)
					{
						warmFocusAt = Time.unscaledTime;
					}
					// it takes focus once its opening is done; a second and a half at most
					if (warmMenu.IsFocused || Time.unscaledTime - warmFocusAt > 1.5f)
					{
						warmPopped = true;
						warmMenu.PopSelf();
					}
				}
				else if (!warmMenu.isActiveAndEnabled)
				{
					WarmDone(Content() != null ? "loaded and closed again" : "closed, but no BackpackContent was left");
				}
			}
			if (warming && Time.unscaledTime > warmUntil)
			{
				WarmDone(warmMenu == null ? "it didn't open in 8 s" : "it didn't close in 8 s");
			}
		}
		catch (Exception ex)
		{
			WarmDone("failed");
			Warn("hidden inventory", ex);
		}
	}

	private static void WarmDone(string how)
	{
		warming = false;
		foreach (Canvas c in warmHidden)
		{
			if (c != null && !c.WasCollected)
			{
				c.enabled = true;
			}
		}
		warmHidden.Clear();
		warmMenu = null;
		Plugin.L.LogInfo("Backpack: the game's inventory, opened out of sight: " + how);
	}

	private static Menu FindInventoryMenu()
	{
		UiRoot ui = BaseUiRoot.Instance?.TryCast<UiRoot>();
		Menu top = ui?._menuStack?.Top;
		return top != null && top.GetIl2CppType().Name == "InventoryMenu" ? top : null;
	}

	private static void HideCanvases(Menu m)
	{
		foreach (Canvas c in m.GetComponentsInChildren<Canvas>(true))
		{
			if (c.enabled)
			{
				c.enabled = false;
				warmHidden.Add(c);
			}
		}
	}

	// ---- the game's item actions ----

	private static ContainerInventory.Types.Slot SlotAt(int index)
	{
		ContainerInventory inv = BackpackContent.LocalPlayerBackpack;
		return inv != null && index >= 0 && index < inv.Size ? inv.GetSlot(index) : null;
	}

	// what can be done with that slot's item: eat, elixir (drink), consumable, present (open), or null: nothing
	// (the flat inventory's actions: BackpackContent.OnItemTapHandler)
	private static string ItemAction(int index, out int stars)
	{
		stars = 0;
		ContainerInventory.Types.Slot s = SlotAt(index);
		if (s == null || s.Amount <= 0)
		{
			return null;
		}
		IItemData d = ItemDatabase.Instance.GetItemData(s.Item);
		if (d == null)
		{
			return null;
		}
		if (d.TryCast<BuffElixirItemData>() != null)
		{
			return "elixir";
		}
		if (d.TryCast<ConsummableItemData>() != null)
		{
			return "consumable";
		}
		if (d.TryCast<LootPresentItemData>() != null)
		{
			return "present";
		}
		if (ManaRecovered.TryGetManaRecovered(s.Item, s.State, out int mana) && mana > 0)
		{
			MealItemData meal = d.TryCast<MealItemData>();
			stars = meal != null ? meal.StarRating : 0;
			return "eat";
		}
		return null;
	}

	// one of the item in that slot: at the mouth eaten or drunk (food, elixirs), with the trigger used or opened
	// (consumables, presents, elixirs); false: not that kind of item (what says what it is), or the menu isn't loaded
	private static bool UseItem(int index, bool mouth, out string what)
	{
		if (!CanUse(index, mouth, out what, out int stars))
		{
			return false;
		}
		BackpackContent c = Content();
		if (c == null)
		{
			what = "the game's inventory isn't loaded";
			return false;
		}
		switch (what)
		{
			case "elixir":
				c.ConsumeBuffElixir(index);
				break;
			case "consumable":
				c.ConsumeConsummable(index);
				break;
			case "present":
				c.ConsumeLootPresent(index, Il2CppSystem.Threading.CancellationToken.None);
				break;
			default:
				c.EatItem(index, stars);
				break;
		}
		RefreshSoon();
		return true;
	}

	// that slot's item can be used this way (what: the action, or why not)
	private static bool CanUse(int index, bool mouth, out string what, out int stars)
	{
		what = ItemAction(index, out stars);
		if (what == null)
		{
			what = "nothing to " + (mouth ? "eat or drink" : "use or open");
			return false;
		}
		bool fits = what == "elixir" || (mouth ? what == "eat" : what != "eat");
		if (!fits)
		{
			what = what + (mouth ? ": use it with the trigger" : ": bring it to your mouth");
			return false;
		}
		return true;
	}

	// the whole stack in that slot onto the ground
	private static bool DropStack(int index)
	{
		BackpackContent c = Content();
		if (c == null)
		{
			return false;
		}
		c.DropItem(index, false, Il2CppSystem.Threading.CancellationToken.None);
		RefreshSoon();
		return true;
	}

	// amount items from one slot of the bag to another (an empty one, the same item's, or a companion slot)
	private static bool MoveInBag(int from, int to, int amount)
	{
		ContainerInventory inv = BackpackContent.LocalPlayerBackpack;
		if (inv == null || Game.LocalPlayer == null)
		{
			return false;
		}
		MoveInContainerInventory.Types.Request req = new MoveInContainerInventory.Types.Request();
		req.SourceInventoryID = inv.ID;
		req.SourcePosition = from;
		req.DestinationInventoryID = new Il2CppSystem.Nullable<uint>(inv.ID);
		req.DestinationPosition = new Il2CppSystem.Nullable<int>(to);
		req.AmountToMove = new Il2CppSystem.Nullable<int>(amount);
		SystemRoot.Instance.Client.TransactionService.MoveInContainerInventoryAsync(req, Game.LocalPlayer.AvatarCallOptions, Il2CppSystem.Threading.CancellationToken.None);
		RefreshSoon();
		return true;
	}

	// the first empty slot, yours first, then the companion's; -1: the bag is full
	private static int FirstEmpty(int except)
	{
		ContainerInventory inv = BackpackContent.LocalPlayerBackpack;
		if (inv == null)
		{
			return -1;
		}
		for (int i = 0; i < inv.Size; i++)
		{
			ContainerInventory.Types.Slot s = inv.GetSlot(i);
			if (i != except && (s == null || s.Amount <= 0))
			{
				return i;
			}
		}
		return -1;
	}
}
