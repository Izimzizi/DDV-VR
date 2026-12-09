using System;
using System.Collections.Generic;
using Definitions;
using Definitions.Items;
using Definitions.Shops;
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
//    pictures are the game's own: every image of its inventory slot's marker (BackpackSlotInventoryItem._questMarker /
//    _giftMarker: a background and the icon over it), laid out as the slot lays them out; a plain "!" / heart until
//    that slot has been loaded;
//  - a small card over the item your hand is at, or the one it holds ([UI] BackpackItemCard; the watch will be a
//    second place for it): the item's name and description (IItemData.DisplayName, IBackpackItem.Description, both
//    string ids, through LocalizationManager.FromStringID) and its values as the inventory's item info shows them:
//    the energy it gives (ManaRecovered), a meal's stars, what it sells for (ItemPriceDatabases
//    .GetSoftCurrencySellPrice), on the tool cloud (Backpack.Cards.cs).
internal static partial class Backpack
{
	private sealed class ItemText
	{
		public string Name;
		public string Values;
		public string Description;
	}

	// one image of a game marker: its sprite and colour, its middle and size as parts of the marker's size
	private sealed class MarkerPart
	{
		public Sprite Sprite;
		public Color Color;
		public Vector2 At;
		public Vector2 Size;
	}

	private static readonly Dictionary<int, ItemText> itemTexts = new Dictionary<int, ItemText>();
	private static List<MarkerPart> questParts, giftParts;
	private static bool markerSpritesRead;
	private static Transform infoCard;
	private static TextMeshPro infoName, infoValues, infoDesc;
	private static CloudBack infoBack;
	private static int infoShown;
	private static int marksWarned;
	private static int marksQuest, marksGift;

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
			marksQuest += quest ? 1 : 0;
			marksGift += info.Gift ? 1 : 0;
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

	// the game's markers, from its inventory slot (there once the inventory menu was loaded)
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
			questParts ??= MarkerParts(slot._questMarker);
			giftParts ??= MarkerParts(slot._giftMarker);
			if (questParts != null && giftParts != null)
			{
				break;
			}
		}
		if (questParts != null || giftParts != null)
		{
			markerSpritesRead = true;
			Plugin.L.LogInfo("Backpack: the game's slot markers: quest " + Describe(questParts) + "; gift " + Describe(giftParts));
		}
	}

	private static string Describe(List<MarkerPart> parts)
	{
		if (parts == null)
		{
			return "none";
		}
		List<string> s = new List<string>();
		foreach (MarkerPart p in parts)
		{
			s.Add(p.Sprite.name + " at " + p.At.ToString("F2") + " size " + p.Size.ToString("F2"));
		}
		return string.Join(", ", s);
	}

	// every image of the marker (inactive ones too: the slot shows the marker only when it applies), in drawing order,
	// placed and sized as parts of the marker's own rectangle
	private static List<MarkerPart> MarkerParts(GameObject g)
	{
		if (g == null)
		{
			return null;
		}
		RectTransform box = g.GetComponent<RectTransform>();
		if (box == null)
		{
			return null;
		}
		Vector2 boxSize = box.rect.size;
		if (boxSize.x < 1e-3f || boxSize.y < 1e-3f)
		{
			return null;
		}
		List<MarkerPart> parts = new List<MarkerPart>();
		foreach (Image im in g.GetComponentsInChildren<Image>(true))
		{
			if (im == null || im.sprite == null || !im.enabled)
			{
				continue;
			}
			RectTransform rt = im.rectTransform;
			Vector3 mid = box.InverseTransformPoint(rt.TransformPoint(rt.rect.center)) - (Vector3)box.rect.center;
			Vector3 scale = new Vector3(rt.lossyScale.x / Mathf.Max(1e-6f, box.lossyScale.x), rt.lossyScale.y / Mathf.Max(1e-6f, box.lossyScale.y), 1f);
			parts.Add(new MarkerPart
			{
				Sprite = im.sprite,
				Color = im.color,
				At = new Vector2(mid.x / boxSize.x, mid.y / boxSize.y),
				Size = new Vector2(rt.rect.width * scale.x / boxSize.x, rt.rect.height * scale.y / boxSize.y)
			});
		}
		return parts.Count > 0 ? parts : null;
	}

	// the markers on a spot, beside the item's model at its depth (so they belong to the item, not to the slot's
	// ring in front of it): quest at its top right, gift at its top left
	private static void SpotMarks(Spot spot, float size)
	{
		ReadMarkerSprites();
		if (spot.Slot.Quest)
		{
			Marker(spot.T, questParts, "!", new Color(1f, 0.85f, 0.25f), new Vector3(size * 0.45f, size * 0.35f, 0f), size * 0.35f);
		}
		if (spot.Slot.Gift)
		{
			Marker(spot.T, giftParts, "♥", new Color(1f, 0.45f, 0.6f), new Vector3(-size * 0.45f, size * 0.35f, 0f), size * 0.35f);
		}
	}

	private static void Marker(Transform parent, List<MarkerPart> parts, string fallback, Color color, Vector3 at, float size)
	{
		if (parts == null)
		{
			TextMeshPro t = Text(parent, fallback, 0.16f, new Vector2(size, size), at);
			t.color = color;
			return;
		}
		GameObject g = new GameObject("Marker");
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = at;
		for (int i = 0; i < parts.Count; i++)
		{
			MarkerPart p = parts[i];
			GameObject q = new GameObject("Part");
			q.layer = UiPass.Layer;
			q.transform.SetParent(g.transform, false);
			// later images in front (nearer you: -z)
			q.transform.localPosition = new Vector3(p.At.x * size, p.At.y * size, -i * 0.0005f);
			SpriteRenderer r = q.AddComponent<SpriteRenderer>();
			r.sprite = p.Sprite;
			r.color = p.Color;
			Vector3 b = p.Sprite.bounds.size;
			q.transform.localScale = new Vector3(b.x > 1e-5f ? p.Size.x * size / b.x : 1f, b.y > 1e-5f ? p.Size.y * size / b.y : 1f, 1f);
			Material m = Util.MakeUnlitMaterial(Color.white, 3100 + i);
			if (m != null)
			{
				r.sharedMaterial = m;
			}
		}
	}

	// once per read of the inventory, when it changed: how many slots got a marker
	private static void LogMarks()
	{
		if (marksLoggedQ != marksQuest || marksLoggedG != marksGift)
		{
			marksLoggedQ = marksQuest;
			marksLoggedG = marksGift;
			Plugin.L.LogInfo("Backpack: markers: " + marksQuest + " quest, " + marksGift + " gift");
		}
		marksQuest = marksGift = 0;
	}

	private static int marksLoggedQ = -1, marksLoggedG = -1;
	private static readonly Color InfoCloud = new Color(0.6f, 0.45f, 1f, 0.85f);

	// ---- the item card ----

	// the name, values and description of the item in that slot (kept by item id)
	private static ItemText TextsOf(int slot, int id)
	{
		if (itemTexts.TryGetValue(id, out ItemText t))
		{
			return t;
		}
		t = new ItemText { Name = "", Values = "", Description = "" };
		try
		{
			ContainerInventory.Types.Slot s = SlotAt(slot);
			IItemData d = s != null && s.Amount > 0 && s.Item.ItemID == id ? ItemDatabase.Instance.GetItemData(s.Item) : null;
			if (d == null)
			{
				return t;
			}
			t.Name = Localized(d.DisplayName);
			t.Description = Localized(d.TryCast<IBackpackItem>()?.Description);
			List<string> v = new List<string>();
			if (ManaRecovered.TryGetManaRecovered(s.Item, s.State, out int mana) && mana > 0)
			{
				v.Add("<color=#9fe870>+" + mana + " energy</color>");
			}
			MealItemData meal = d.TryCast<MealItemData>();
			if (meal != null && meal.StarRating > 0)
			{
				v.Add("<color=#ffd94a>" + meal.StarRating + (meal.StarRating == 1 ? " star" : " stars") + "</color>");
			}
			int price = ItemPriceDatabases.GetSoftCurrencySellPrice(s.Item, s.State, 0);
			if (price > 0)
			{
				v.Add("<color=#ffe08a>sells for " + price + "</color>");
			}
			t.Values = string.Join("   ", v);
		}
		catch (Exception ex)
		{
			Warn("item text " + id, ex);
		}
		itemTexts[id] = t;
		if (itemTexts.Count <= 3)
		{
			Plugin.L.LogInfo("Backpack: item " + id + " card: \"" + t.Name + "\" | " + t.Values + " | \"" + t.Description + "\"");
		}
		return t;
	}

	private static string Localized(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return "";
		}
		try
		{
			string s = Mdl.LocalizationManager.FromStringID(id, (Gameloft.Localization.Formatter.IResolver)null, null);
			return string.IsNullOrEmpty(s) ? id : s;
		}
		catch
		{
			return id;
		}
	}

	// just before drawing: the card over the item a hand is at (or holds), facing you
	private static void InfoPlace()
	{
		int id = 0, slot = -1;
		Transform over = null;
		if (Plugin.BackpackItemCard.Value == "AboveItem")
		{
			if (hovered != null && hovered.Slot.Id != 0)
			{
				id = hovered.Slot.Id;
				slot = hovered.Slot.Index;
				over = hovered.T;
			}
			else
			{
				foreach (Held hd in held)
				{
					if (hd?.T != null && !hd.T.WasCollected)
					{
						id = hd.Id;
						slot = hd.Slot;
						over = hd.T;
						break;
					}
				}
			}
		}
		if (id == 0)
		{
			if (infoCard != null && !infoCard.WasCollected && infoCard.gameObject.activeSelf)
			{
				infoCard.gameObject.SetActive(false);
			}
			infoShown = 0;
			return;
		}
		if (infoCard == null || infoCard.WasCollected || (infoBack != null && !infoBack.Game && HandVfx.CloudTexture != null))
		{
			MakeInfoCard();
		}
		if (id != infoShown)
		{
			infoShown = id;
			ItemText t = TextsOf(slot, id);
			infoName.text = t.Name;
			infoValues.text = t.Values;
			infoDesc.text = t.Description;
			// the cloud behind all of it, sized to the texts
			infoBack = CoverTexts(infoBack, infoCard, InfoCloud, 4400, infoName, infoValues, infoDesc);
		}
		infoCard.gameObject.SetActive(true);
		float s = VRRig.S;
		Vector3 head = VRRig.I.Head.position;
		// just over the item, a little towards you
		Vector3 p = over.position + Vector3.up * (Plugin.BackpackItemSize.Value * 1.3f * s);
		p += (head - p).normalized * (0.03f * s);
		infoCard.position = p;
		infoCard.rotation = Quaternion.LookRotation(p - head, Vector3.up);
		infoCard.localScale = new Vector3(s, s, s);
	}

	private static void MakeInfoCard()
	{
		if (infoCard != null && !infoCard.WasCollected)
		{
			UnityEngine.Object.Destroy(infoCard.gameObject);
		}
		GameObject g = new GameObject("VR_BackpackCard");
		g.layer = UiPass.Layer;
		infoCard = g.transform;
		infoName = Text(infoCard, "", 0.11f, new Vector2(0.2f, 0.018f), new Vector3(0f, 0.022f, 0f));
		infoName.fontStyle = FontStyles.Bold;
		infoValues = Text(infoCard, "", 0.08f, new Vector2(0.2f, 0.014f), new Vector3(0f, 0.007f, 0f));
		infoDesc = Text(infoCard, "", 0.07f, new Vector2(0.17f, 0.03f), new Vector3(0f, -0.018f, 0f));
		infoDesc.enableWordWrapping = true;
		infoDesc.alignment = TextAlignmentOptions.Top;
		foreach (TextMeshPro t in new[] { infoName, infoValues, infoDesc })
		{
			OnTop(t, 4401);
		}
		infoBack = null;
		infoShown = 0;
	}
}
