using System;
using System.Collections.Generic;
using Mdl.Navigation;
using Mdl.Ui;
using UnityEngine;

namespace DDVVR;

// Where the VR screen (VrScreen) hangs, picked from what the game shows:
//  - Theater: the title room's big screen (MenuTheater).
//  - Hud: no menu open, only the HUD and notices: a screen further away that turns after you lazily.
//  - Panel: a menu (inventory, map, quest log, our settings...): a panel at arm's length in front of you, a
//    little low and tilted towards your eyes, so you can press it with a finger (FingerTouch). It stays where it
//    opened and only comes back in front of you when you turn well away.
//  - Station: a menu you opened at something in the world (crafting, cooking, a chest, a stall, the mailbox): the
//    same panel, but towards that thing.
//  - Dialogue: a conversation or a gift: only the text box part of the screen, below the speaker's face.
// Poses are kept in the rig's holder space (real metres), so the panel stays put in your room while the view
// scales or turns.
internal static class ScreenPlace
{
	public enum Spot
	{
		Off,
		Theater,
		Hud,
		Panel,
		Station,
		Dialogue
	}

	public static Spot Current { get; private set; } = Spot.Off;

	// menus opened at a thing in the world
	private static readonly HashSet<string> StationMenus = new HashSet<string>
	{
		"CraftingMenu", "CookingMenu", "StorageMenu", "StoreMenu", "RemiShopMenu", "GardeningStallMenu", "OpenStallMenu",
		"OpenStoreMenu", "MailboxMenu", "BeeHouseMenu", "UncraftingStationMenu", "TimeBendingStationMenu",
		"SalvagingActivityMenu", "AncientMachineMenu", "BoatMenu", "CatalogMenu", "SnippetTrapMenu"
	};

	// menus that belong to a villager
	private static readonly HashSet<string> SpeakerMenus = new HashSet<string> { "DialogueMenu", "GiftMenu" };

	private static IntPtr topMenu;
	private static Menu topRef;
	private static string topName = "";

	// the pose in holder space
	private static Vector3 localPos;
	private static Quaternion localRot = Quaternion.identity;
	private static float width;
	private static Rect part = new Rect(0f, 0f, 1f, 1f);
	private static bool placed;

	// Hud: the direction it lazily follows
	private static float hudYaw;
	private static float hudTargetYaw;

	// Panel: since when you look well away from it
	private static float awaySince = -1f;

	public static void Init()
	{
		VRRig.OnPoseUpdated += Update;
	}

	/// <summary>Put the screen in front of you again (a menu opened, the view was recentred).</summary>
	public static void Again()
	{
		placed = false;
	}

	/// <summary>The type name of the game's menu or pop-up on top ("" when only the HUD shows).</summary>
	public static string TopMenu => topName;

	private static Menu FindTop()
	{
		UiRoot root = BaseUiRoot.Instance?.TryCast<UiRoot>();
		if (root == null)
		{
			return null;
		}
		foreach (MenuStack s in new[] { root._systemPromptStack, root._popupStack })
		{
			Menu m = s?.Top;
			if (m != null && m.isActiveAndEnabled)
			{
				return m;
			}
		}
		MenuStack main = root._menuStack;
		if (main == null || main.IsHudOnTop)
		{
			return null;
		}
		Menu top = main.Top;
		return top != null && top.isActiveAndEnabled ? top : null;
	}

	private static Spot Pick()
	{
		if (MenuTheater.Active)
		{
			return Spot.Theater;
		}
		Menu top = null;
		try
		{
			top = FindTop();
		}
		catch
		{
		}
		IntPtr p = top != null ? top.Pointer : IntPtr.Zero;
		if (p != topMenu)
		{
			topMenu = p;
			topRef = top;
			topName = top != null ? top.GetIl2CppType().Name : "";
			placed = false;
			if (top != null)
			{
				Plugin.Verbose("VR screen: menu " + topName);
			}
		}
		if (SettingsMenu.Open)
		{
			return Spot.Panel;
		}
		if (top == null)
		{
			return Game.MenuContext && !Game.InWorld ? Spot.Panel : Spot.Hud;
		}
		if (SpeakerMenus.Contains(topName))
		{
			return Spot.Dialogue;
		}
		return StationMenus.Contains(topName) ? Spot.Station : Spot.Panel;
	}

	private static void Update()
	{
		VRRig rig = VRRig.I;
		if (rig == null || VrScreen.Quad == null || rig.Holder == null)
		{
			return;
		}
		Spot spot = Pick();
		if (spot != Current)
		{
			Current = spot;
			placed = false;
			awaySince = -1f;
		}
		VrScreen.Show(spot != Spot.Off);
		if (spot == Spot.Theater)
		{
			float w = MenuTheater.ScreenWidth;
			float h = w * VrScreen.Height / Mathf.Max(1, VrScreen.Width);
			VrScreen.Place(MenuTheater.ScreenPos, MenuTheater.ScreenRot, w, new Rect(0f, 0f, 1f, 1f));
			MenuTheater.FitScreen(w, h);
			return;
		}
		Transform holder = rig.Holder;
		Vector3 head = holder.InverseTransformPoint(rig.Head.position);
		Vector3 fwd = holder.InverseTransformDirection(rig.Head.forward);
		fwd.y = 0f;
		if (fwd.sqrMagnitude < 1e-6f)
		{
			fwd = Vector3.forward;
		}
		fwd.Normalize();
		switch (spot)
		{
		case Spot.Hud:
			Hud(head, fwd);
			break;
		case Spot.Panel:
			if (!placed || TurnedAway(head, fwd))
			{
				AtArm(head, fwd);
			}
			break;
		case Spot.Station:
			if (!placed)
			{
				AtArm(head, Towards(holder, head, fwd, StationPoint()));
			}
			else if (TurnedAway(head, fwd))
			{
				AtArm(head, fwd);
			}
			break;
		case Spot.Dialogue:
			Dialogue(holder, head, fwd);
			break;
		}
		VrScreen.Place(holder.TransformPoint(localPos), holder.rotation * localRot, width * VRRig.S, part);
	}

	// ---- the spots ----

	private static void Hud(Vector3 head, Vector3 fwd)
	{
		float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
		if (!placed)
		{
			hudYaw = hudTargetYaw = yaw;
			placed = true;
		}
		if (Mathf.Abs(Mathf.DeltaAngle(hudTargetYaw, yaw)) > Plugin.UIFollowAngle.Value)
		{
			hudTargetYaw = yaw;
		}
		hudYaw = Mathf.LerpAngle(hudYaw, hudTargetYaw, 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime));
		Quaternion q = Quaternion.Euler(0f, hudYaw, 0f);
		localPos = head + q * Vector3.forward * Plugin.UIDistance.Value + Vector3.up * Plugin.UIHeightOffset.Value;
		localRot = q;
		width = Plugin.UIWidth.Value;
		part = new Rect(0f, 0f, 1f, 1f);
	}

	// A panel within reach: in front of you along fwd, below your eyes, its face tilted towards them.
	private static void AtArm(Vector3 head, Vector3 fwd)
	{
		localPos = head + fwd * Plugin.PanelDistance.Value + Vector3.up * Plugin.PanelHeight.Value;
		localRot = Quaternion.LookRotation(localPos - head, Vector3.up);
		width = Plugin.PanelWidth.Value;
		part = new Rect(0f, 0f, 1f, 1f);
		placed = true;
		awaySince = -1f;
	}

	// You look more than 70 degrees away from the panel for a second: it comes back in front of you.
	private static bool TurnedAway(Vector3 head, Vector3 fwd)
	{
		Vector3 to = localPos - head;
		to.y = 0f;
		if (Vector3.Angle(fwd, to) < 70f)
		{
			awaySince = -1f;
			return false;
		}
		if (awaySince < 0f)
		{
			awaySince = Time.unscaledTime;
		}
		return Time.unscaledTime - awaySince > 1f;
	}

	// The level direction from your head towards a world point (fwd when there is none).
	private static Vector3 Towards(Transform holder, Vector3 head, Vector3 fwd, Vector3? world)
	{
		if (world == null)
		{
			return fwd;
		}
		Vector3 d = holder.InverseTransformPoint(world.Value) - head;
		d.y = 0f;
		return d.sqrMagnitude > 1e-4f ? d.normalized : fwd;
	}

	// The thing the player is using: the nearest interaction collider within 3 m of the character.
	private static Vector3? StationPoint()
	{
		Transform ply = Game.PlayerT;
		if (ply == null)
		{
			return null;
		}
		Vector3 at = ply.position;
		float best = 3f * 3f;
		Vector3? found = null;
		try
		{
			foreach (PlayerTaskCollider c in UnityEngine.Object.FindObjectsByType<PlayerTaskCollider>(FindObjectsSortMode.None))
			{
				if (c == null || !c.isActiveAndEnabled)
				{
					continue;
				}
				Vector3 p = c.transform.position;
				float d = (p - at).sqrMagnitude;
				if (d < best && d > 0.01f)
				{
					best = d;
					found = p;
				}
			}
		}
		catch
		{
		}
		return found;
	}

	// Conversations: the text box part of the screen at arm's length, towards the speaker, below their face.
	private static void Dialogue(Transform holder, Vector3 head, Vector3 fwd)
	{
		if (!placed)
		{
			Vector3 dir = Towards(holder, head, fwd, Speaker());
			localPos = head + dir * Plugin.PanelDistance.Value + Vector3.up * (Plugin.PanelHeight.Value - 0.05f);
			localRot = Quaternion.LookRotation(localPos - head, Vector3.up);
			placed = true;
		}
		// the game's dialogue box is the lower part of its layout
		part = new Rect(0f, 0f, 1f, Plugin.DialoguePart.Value);
		width = Plugin.PanelWidth.Value;
	}

	private static Vector3? Speaker()
	{
		try
		{
			DialogueMenu menu = topRef?.TryCast<DialogueMenu>();
			var actor = menu?._currentSubtitleInfo?.actor;
			if (actor != null)
			{
				return actor.dialoguePosition;
			}
		}
		catch
		{
		}
		return null;
	}
}
