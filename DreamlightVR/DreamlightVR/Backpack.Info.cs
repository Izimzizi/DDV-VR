using System;
using System.Collections.Generic;
using Definitions.Items;
using Mdl.Ui;
using Mdl.Ui.Game.Items;
using Meta;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// What the game's inventory shows about an item, by the bag's items:
//  - the markers on a slot, as the game's slot sets them (BackpackContent.InitInventoryItem): a quest marker when
//    the item is a mission item or a mission needs it (ItemDataExtensions.IsMissionItem, ProfileWorld.FilterGenerator
//    .GetMissionsByItem), a gift marker when a villager would like it as a gift (ItemUtils.GetGiftRequestersFor). The
//    pictures are the game's own, taken from its inventory slot (BackpackSlotInventoryItem._questMarker /
//    _giftMarker); a plain "!" / heart shape until that slot has been loaded;
//  - the item's name and description (IItemDataExt.GetDisplayName, IBackpackItem.Description through
//    LocalizationManager.FromStringID), on a card above the items for the item your hand is at or holds.
internal static partial class Backpack
{
	private sealed class ItemText
	{
		public string Name;
		public string Description;
	}

	private static readonly Dictionary<int, ItemText> itemTexts = new Dictionary<int, ItemText>();
	private static Sprite questSprite, giftSprite;
	private static bool markerSpritesRead;
	private static Transform infoCard;
	private static TextMeshPro infoName, infoDesc;
	private static SpriteRenderer infoBack;
	private static int infoShown;
	private static int marksWarned;

	// the slot's quest and gift markers, as the game's inventory decides them
	private static void Marks(SlotInfo info, ContainerInventory.Types.Slot s, IItemData d)
	{
		try
		{
			bool quest = ItemDataExtensions.IsMissionItem(d);
			if (!quest)
			{
				Profile p = BackpackContent.FullProfile;
				if (p?.World != null)
				{
					quest = Any(ProfileWorld.FilterGenerator.GetMissionsByItem(p.World, d, s.State).Cast<Il2CppSystem.Collections.IEnumerable>());
				}
			}
			info.Quest = quest;
			info.Gift = Any(ItemUtils.GetGiftRequestersFor(s.Item, true).Cast<Il2CppSystem.Collections.IEnumerable>());
		}
		catch (Exception ex)
		{
			if (marksWarned++ < 2)
			{
				Warn("item markers", ex);
			}
		}
	}

	private static bool Any(Il2CppSystem.Collections.IEnumerable e)
	{
		return e != null && e.GetEnumerator().MoveNext();
	}

	// the game's marker pictures, from its inventory slot (there once the inventory menu was loaded)
	private static void ReadMarkerSprites()
	{
		if (markerSpritesRead)
		{
			return;
		}
		foreach (BackpackSlotInventoryItem slot in Resources.FindObjectsOfTypeAll<BackpackSlotInventoryItem>())
		{
			if (slot == null)
			{
				continue;
			}
			questSprite ??= MarkerSprite(slot._questMarker);
			giftSprite ??= MarkerSprite(slot._giftMarker);
			if (questSprite != null && giftSprite != null)
			{
				break;
			}
		}
		if (questSprite != null || giftSprite != null)
		{
			markerSpritesRead = true;
			Plugin.L.LogInfo("Backpack: the game's slot markers: quest " + (questSprite != null ? questSprite.name : "none")
				+ ", gift " + (giftSprite != null ? giftSprite.name : "none"));
		}
	}

	private static Sprite MarkerSprite(GameObject g)
	{
		if (g == null)
		{
			return null;
		}
		foreach (Image im in g.GetComponentsInChildren<Image>(true))
		{
			if (im != null && im.sprite != null)
			{
				return im.sprite;
			}
		}
		return null;
	}

	// the markers on a spot: quest at its top right, gift at its top left
	private static void SpotMarks(Spot spot, float size)
	{
		ReadMarkerSprites();
		if (spot.Slot.Quest)
		{
			Marker(spot.T, questSprite, "!", new Color(1f, 0.85f, 0.25f), new Vector3(size * 0.5f, size * 0.5f, -size * 0.3f), size * 0.4f);
		}
		if (spot.Slot.Gift)
		{
			Marker(spot.T, giftSprite, "♥", new Color(1f, 0.45f, 0.6f), new Vector3(-size * 0.5f, size * 0.5f, -size * 0.3f), size * 0.4f);
		}
	}

	private static void Marker(Transform parent, Sprite sprite, string fallback, Color color, Vector3 at, float size)
	{
		if (sprite == null)
		{
			TextMeshPro t = Text(parent, fallback, 0.16f, new Vector2(size, size), at);
			t.color = color;
			return;
		}
		GameObject g = new GameObject("Marker");
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = at;
		SpriteRenderer r = g.AddComponent<SpriteRenderer>();
		r.sprite = sprite;
		float w = Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y);
		g.transform.localScale = Vector3.one * (w > 1e-5f ? size / w : 1f);
		Material m = Util.MakeUnlitMaterial(Color.white, 3100);
		if (m != null)
		{
			r.sharedMaterial = m;
		}
	}

	// ---- the name and description card ----

	// the name and description of the item in that slot (kept by item id)
	private static ItemText TextsOf(int slot, int id)
	{
		if (itemTexts.TryGetValue(id, out ItemText t))
		{
			return t;
		}
		t = new ItemText { Name = "", Description = "" };
		try
		{
			ContainerInventory.Types.Slot s = SlotAt(slot);
			IItemData d = s != null && s.Amount > 0 && s.Item.ItemID == id ? ItemDatabase.Instance.GetItemData(s.Item) : null;
			if (d == null)
			{
				return t;
			}
			t.Name = IItemDataExt.GetDisplayName(d, 1) ?? "";
			string desc = d.TryCast<IBackpackItem>()?.Description;
			if (!string.IsNullOrEmpty(desc))
			{
				t.Description = Mdl.LocalizationManager.FromStringID(desc, (Gameloft.Localization.Formatter.IResolver)null, null) ?? "";
			}
		}
		catch (Exception ex)
		{
			Warn("item text " + id, ex);
		}
		itemTexts[id] = t;
		if (itemTexts.Count <= 3)
		{
			Plugin.L.LogInfo("Backpack: item " + id + " text: \"" + t.Name + "\" - \"" + t.Description + "\"");
		}
		return t;
	}

	// just before drawing: the card for the item a hand is at (or holds), above the items, facing you
	private static void InfoPlace()
	{
		int id = hovered != null ? hovered.Slot.Id : 0;
		int slot = hovered != null ? hovered.Slot.Index : -1;
		Spot at = hovered;
		if (id == 0)
		{
			foreach (Held hd in held)
			{
				if (hd != null)
				{
					id = hd.Id;
					slot = hd.Slot;
					break;
				}
			}
		}
		if (id == 0 || cloud == null || cloud.WasCollected)
		{
			if (infoCard != null && !infoCard.WasCollected && infoCard.gameObject.activeSelf)
			{
				infoCard.gameObject.SetActive(false);
			}
			infoShown = 0;
			return;
		}
		if (infoCard == null || infoCard.WasCollected)
		{
			MakeInfoCard();
		}
		if (id != infoShown)
		{
			infoShown = id;
			ItemText t = TextsOf(slot, id);
			infoName.text = t.Name;
			infoDesc.text = t.Description;
		}
		infoCard.gameObject.SetActive(true);
		// above the top row, over the item's column
		float size = Plugin.BackpackItemSize.Value;
		float x = at != null && at.T.parent == mainCloud ? at.Home.x : 0f;
		infoCard.SetParent(cloud, false);
		infoCard.localPosition = new Vector3(Mathf.Clamp(x, -0.12f, 0.12f), panelHeight * 0.5f + size * 1.6f, -size * 0.3f);
		infoCard.localRotation = Quaternion.identity;
	}

	private static void MakeInfoCard()
	{
		GameObject g = new GameObject("VR_BackpackInfo");
		g.layer = UiPass.Layer;
		infoCard = g.transform;
		infoName = Text(infoCard, "", 0.2f, new Vector2(0.3f, 0.03f), new Vector3(0f, 0.022f, 0f));
		infoName.fontStyle = FontStyles.Bold;
		infoDesc = Text(infoCard, "", 0.13f, new Vector2(0.28f, 0.05f), new Vector3(0f, -0.012f, 0f));
		infoDesc.enableWordWrapping = true;
		infoDesc.alignment = TextAlignmentOptions.Top;
		GameObject b = new GameObject("Cloud");
		b.layer = UiPass.Layer;
		b.transform.SetParent(infoCard, false);
		b.transform.localPosition = Vector3.forward * 0.002f;
		b.transform.localScale = new Vector3(0.36f / 2.56f, 0.12f / 2.56f, 1f);
		infoBack = b.AddComponent<SpriteRenderer>();
		infoBack.sprite = Shapes.Cloud;
		infoBack.color = new Color(0.3f, 0.2f, 0.55f, 0.7f);
		Material m = Util.MakeUnlitMaterial(Color.white, 3050);
		if (m != null)
		{
			infoBack.sharedMaterial = m;
		}
	}
}
