using System;
using System.Collections.Generic;
using Definitions;
using Definitions.Items;
using Definitions.Shops;
using Mdl.Ui;
using UnityEngine;

namespace DreamlightVR;

// The bag's slots you don't have yet, shown the way the game's inventory shows them. The bag grows in sets: bag
// upgrades (UpgradeBackpackItemData), each adding BackpackExpansionSize slots, bought with coins. The game's
// inventory (BackpackContent.FindNextBackpackUpgrade) orders the upgrades by that size and takes the first one you
// can still get (Profile.CanAddItem: not owned yet); its price comes from ItemPriceDatabases.TryGetPrices (the first
// CurrencyCost). We show that set as locked slots with a buy button, and the set after it crossed out (it can't be
// bought before the first one).
// Buying goes through the game's own button, InventoryExpandButton.OnExpandButtonClicked: it opens the game's
// confirmation popup, and on yes BackpackContent.OnPurchaseConfirmed runs ExecuteExpand, which buys through
// Client.GenericBuyItem. That button belongs to the game's inventory menu, and only that menu sets it up (its
// ExpandedItem and cost, in FindNextBackpackUpgrade). When no such button is loaded for the next upgrade, our button
// can't buy, and the log says so.
internal static partial class Backpack
{
	private sealed class Upgrade
	{
		public int Id;
		public int Size;
		public string Name;
	}

	private static List<Upgrade> upgrades;
	private static int buyId, buyCount, laterCount, buyPrice;
	private static string buyCurrencyIcon;
	private static bool canAfford;

	// every bag upgrade in the game's data, once (it doesn't change while playing)
	private static void ReadUpgrades()
	{
		if (upgrades != null)
		{
			return;
		}
		upgrades = new List<Upgrade>();
		try
		{
			var all = ItemDatabase.Instance.AllItemsData;
			var en = all.GetEnumerator();
			var walk = en.Cast<Il2CppSystem.Collections.IEnumerator>();
			while (walk.MoveNext())
			{
				UpgradeBackpackItemData u = en.Current?.TryCast<UpgradeBackpackItemData>();
				if (u != null)
				{
					upgrades.Add(new Upgrade { Id = u.ID, Size = u.BackpackExpansionSize, Name = u.Name });
				}
			}
			upgrades.Sort((a, b) => a.Size != b.Size ? a.Size.CompareTo(b.Size) : a.Id.CompareTo(b.Id));
			string list = "";
			foreach (Upgrade u in upgrades)
			{
				list += (list.Length > 0 ? ", " : "") + u.Id + " " + u.Name + " +" + u.Size + " (" + PriceText(u.Id) + ")";
			}
			Plugin.L.LogInfo("Backpack: bag upgrades in the game's data: " + upgrades.Count + (upgrades.Count > 0 ? ": " + list : ""));
		}
		catch (Exception ex)
		{
			Warn("bag upgrades", ex);
		}
	}

	private static string PriceText(int id)
	{
		CurrencyCost c = Price(id);
		return c != null ? c.Amount + " of item " + c.Id : "no price";
	}

	private static CurrencyCost Price(int id)
	{
		try
		{
			if (ItemPriceDatabases.TryGetPrices(Item.New(id), out var prices) && prices != null && prices.Count > 0)
			{
				return prices[0];
			}
		}
		catch
		{
		}
		return null;
	}

	// the next set you can buy and the one after it, as the game picks them
	private static void FindLockedSets(int unlocked)
	{
		ReadUpgrades();
		buyId = 0;
		buyCount = laterCount = 0;
		buyPrice = 0;
		buyCurrencyIcon = null;
		canAfford = false;
		if (upgrades == null || upgrades.Count == 0)
		{
			return;
		}
		Upgrade next = null, after = null;
		try
		{
			var profile = BackpackContent.FullProfile;
			foreach (Upgrade u in upgrades)
			{
				if (profile != null && !profile.CanAddItem(Item.New(u.Id), 1, null, null))
				{
					continue;
				}
				if (next == null)
				{
					next = u;
				}
				else
				{
					after = u;
					break;
				}
			}
		}
		catch (Exception ex)
		{
			Warn("next bag upgrade", ex);
		}
		if (next == null)
		{
			return;
		}
		buyId = next.Id;
		// (a size bigger than the bag is the bag's new total; else the slots it adds)
		buyCount = next.Size > unlocked ? next.Size - unlocked : next.Size;
		if (after != null)
		{
			int then = unlocked + buyCount;
			laterCount = after.Size > then ? after.Size - then : after.Size;
		}
		CurrencyCost cost = Price(next.Id);
		if (cost != null)
		{
			buyPrice = cost.Amount;
			try
			{
				buyCurrencyIcon = ItemDatabase.Instance.GetItemData(Item.New(cost.Id))?.IconAddress;
				canAfford = BackpackContent.PlayerProfile?.HasEnoughCurrency(cost, false) ?? false;
			}
			catch
			{
			}
		}
		if (buyLogged != buyId)
		{
			buyLogged = buyId;
			Plugin.L.LogInfo("Backpack: " + unlocked + " slots; next set " + next.Id + " " + next.Name + ": " + buyCount + " slots for "
				+ PriceText(next.Id) + (canAfford ? " (enough coins)" : " (not enough)") + (after != null ? "; then " + after.Id + ": " + laterCount + " slots" : "; no set after it"));
		}
	}

	private static int buyLogged;

	// the buy button pressed: the game's own expand button for that upgrade, if its inventory menu has set one up
	private static void Buy(Hand h)
	{
		InventoryExpandButton game = null;
		try
		{
			foreach (InventoryExpandButton b in Resources.FindObjectsOfTypeAll<InventoryExpandButton>())
			{
				if (b != null && b.ExpandedItem.ItemID == buyId)
				{
					game = b;
					break;
				}
			}
		}
		catch (Exception ex)
		{
			Warn("find expand button", ex);
		}
		if (game == null)
		{
			Plugin.L.LogInfo("Backpack: buy: no game expand button set up for set " + buyId
				+ " (the game's inventory menu sets it up when it opens), nothing bought");
			Controls.Haptic(h, 0.1f, 0.02f);
			return;
		}
		Plugin.L.LogInfo("Backpack: buy: the game's expand button for set " + buyId + " (active " + game.isActiveAndEnabled + ") pressed: its confirmation popup");
		Controls.Haptic(h, 0.35f, 0.04f);
		try
		{
			game.OnExpandButtonClicked();
		}
		catch (Exception ex)
		{
			Warn("buy", ex);
		}
	}

	// ---- drawing ----

	private static Sprite square, ring, roundRect;

	// a padlock: a shackle (a ring, its lower half behind the body) over a square body
	private static void Padlock(Transform parent, float size, float alpha = 0.95f)
	{
		ring ??= Shapes.Make(64, (u, v) => 1f - Mathf.Abs(new Vector2(u - 0.5f, v - 0.5f).magnitude - 0.38f) * 14f);
		square ??= Shapes.Make(16, (u, v) => 1f);
		Color c = new Color(0.85f, 0.82f, 0.7f, alpha);
		Sprited(parent, "Shackle", ring, new Vector2(size * 0.42f, size * 0.42f), c, new Vector3(0f, size * 0.12f, -0.001f));
		Sprited(parent, "Lock", square, new Vector2(size * 0.48f, size * 0.38f), c, new Vector3(0f, -size * 0.1f, -0.002f));
		Sprited(parent, "Keyhole", Shapes.Circle, new Vector2(size * 0.1f, size * 0.1f), new Color(0.1f, 0.1f, 0.12f, 1f), new Vector3(0f, -size * 0.1f, -0.003f));
	}

	// a thin bar across the slot (two make a cross)
	private static void Bar(Transform parent, Vector2 size, float angle, Color color)
	{
		square ??= Shapes.Make(16, (u, v) => 1f);
		Transform t = Sprited(parent, "Bar", square, size, color, new Vector3(0f, 0f, -0.001f)).transform;
		t.localRotation = Quaternion.Euler(0f, 0f, angle);
	}

	// "Buy N slots" with the price (the currency's icon and the amount), pressed with a fingertip like a page button
	private static void BuyButton(Vector3 at, float size)
	{
		roundRect ??= Shapes.Make(64, (u, v) => (0.5f - Mathf.Max(Mathf.Abs(u - 0.5f), Mathf.Abs(v - 0.5f))) * 24f);
		GameObject g = new GameObject("Buy");
		Transform t = g.transform;
		t.SetParent(mainCloud, false);
		t.localPosition = at;
		Vector2 box = new Vector2(size * 3.4f, size * 1.1f);
		Color back = canAfford ? new Color(0.25f, 0.6f, 0.3f, 0.92f) : new Color(0.35f, 0.35f, 0.38f, 0.92f);
		MeshRenderer r = Sprited(t, "Back", roundRect, box, back, Vector3.zero);
		Text(t, "Buy " + buyCount + " slots", 0.12f, new Vector2(box.x, box.y * 0.5f), new Vector3(0f, box.y * 0.2f, -0.001f));
		if (buyPrice > 0)
		{
			Text(t, buyPrice.ToString("N0"), 0.11f, new Vector2(box.x * 0.6f, box.y * 0.45f), new Vector3(size * 0.25f, -box.y * 0.22f, -0.001f));
			if (!string.IsNullOrEmpty(buyCurrencyIcon))
			{
				Transform coin = Card(t, "Coin", box.y * 0.38f);
				coin.localPosition = new Vector3(-size * 0.55f, -box.y * 0.22f, -0.001f);
				SetIcon(coin, buyCurrencyIcon);
			}
		}
		tabs.Add(new Tab { Page = -1, T = t, Back = r, Half = box * 0.5f });
	}

	private static MeshRenderer Sprited(Transform parent, string name, Sprite sp, Vector2 size, Color color, Vector3 at)
	{
		GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
		UnityEngine.Object.Destroy(q.GetComponent<Collider>());
		q.name = name;
		q.layer = UiPass.Layer;
		q.transform.SetParent(parent, false);
		q.transform.localPosition = at;
		q.transform.localScale = new Vector3(size.x, size.y, 1f);
		MeshRenderer r = q.GetComponent<MeshRenderer>();
		r.material = new Material(Canvas.GetDefaultCanvasMaterial()) { mainTexture = sp.texture, color = color };
		r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		r.receiveShadows = false;
		return r;
	}
}
