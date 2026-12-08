using System;
using System.Collections.Generic;
using Mdl.Navigation;
using Mdl.Ui;
using UnityEngine;

namespace DreamlightVR;

// Where the VR screen (VrScreen) hangs, picked from what the game shows:
//  - Theater: the title room's big screen (MenuTheater).
//  - Hud: no menu open, only the HUD and notices: a screen further away that turns after you lazily.
//  - Panel: a menu (inventory, map, quest log, our settings...): a panel at arm's length in front of you, a
//    little low and tilted towards your eyes, so you can press it with a finger (FingerTouch). It stays where it
//    opened while you go from menu to menu (tabs, pages, details), until every menu has been closed for a moment.
//  - Station: a menu you opened at something in the world (crafting, cooking, a chest, a stall, the mailbox): the
//    same panel, but towards that thing.
//  - Dialogue: a conversation or a gift: the answers on the panel, what the speaker says in a bubble over them.
//  - Held: the inventory, the map, the journal: in your off hand, with a backpack / paper map / book (HandMenus).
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
		Dialogue,
		Held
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

	// when a menu (panel, station or conversation) last showed
	private static float lastMenu = -10f;

	// the menus were closed for longer than a page change takes: the next one is placed anew
	private static bool Fresh => Time.unscaledTime - lastMenu > 1f;

	// the HUD screen's own pose (it never moves the menu panel)
	private static Vector3 hudPos;
	private static Quaternion hudRot = Quaternion.identity;
	private static bool hudPlaced;

	public static void Init()
	{
		VRRig.PoseUpdated += Update;
	}

	/// <summary>Put the screen in front of you again (a menu opened, the view was recentred).</summary>
	public static void Again()
	{
		if (Fresh)
		{
			placed = false;
		}
	}

	/// <summary>A conversation (or a gift to a villager) is open.</summary>
	public static bool Talking => SpeakerMenus.Contains(topName);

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

	/// <summary>Read which game menu is on top (Game.Tick calls it before picking the view, so a menu that keeps
	/// the view never shows a frame of the game's camera).</summary>
	public static void ReadTop()
	{
		Menu top = null;
		try
		{
			top = FindTop();
		}
		catch
		{
		}
		IntPtr p = top != null ? top.Pointer : IntPtr.Zero;
		if (p == topMenu)
		{
			return;
		}
		topMenu = p;
		topRef = top;
		topName = top != null ? top.GetIl2CppType().Name : "";
		turnedToSpeaker = false;
		if (top != null)
		{
			Plugin.L.LogInfo("VR screen: menu " + topName);
		}
	}

	// menus that show something with the game's own camera (your character, your house, a mount): the view
	// changes to the game's camera for them; every other menu stays in your view
	private static readonly HashSet<string> GameCameraMenus = new HashSet<string>
	{
		"WardrobeMenu", "PhotoMenu", "HouseExpansionMenu", "MountsMenu", "CreateMountPresetMenu", "CompanionPlaygroundMenu",
		"ImportAvatarCodeMenu"
	};

	/// <summary>The menu on top shows something with the game's camera.</summary>
	public static bool GameCameraMenu => GameCameraMenus.Contains(topName);

	private static bool turnedToSpeaker;

	private static Spot Pick()
	{
		if (MenuTheater.Active)
		{
			return Spot.Theater;
		}
		ReadTop();
		Menu top = topRef;
		if (SettingsMenu.Open)
		{
			return Spot.Panel;
		}
		if (top == null)
		{
			// an item picker (seeds...) of the game is up: within reach, so it can be pressed
			return (Game.InMenu && !Game.InWorld) || WorldPrompts.PickerUp ? Spot.Panel : Spot.Hud;
		}
		if (topName == "DialogueMenu")
		{
			return Spot.Dialogue;
		}
		if (HandMenus.For(topName) != HandMenus.Prop.None)
		{
			return Spot.Held;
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
		bool menu = spot == Spot.Panel || spot == Spot.Station || spot == Spot.Dialogue || spot == Spot.Held;
		if (spot == Spot.Hud && !Fresh && Time.unscaledTime - lastMenu < 0.3f)
		{
			// between two menus the game shows the HUD for a moment: keep the panel
			spot = Current;
			menu = true;
		}
		if (spot != Current)
		{
			// a new conversation is placed towards its speaker; other menus keep the panel where it is
			if ((menu && Fresh) || spot == Spot.Dialogue)
			{
				placed = false;
			}
			if (spot == Spot.Hud)
			{
				hudPlaced = false;
			}
			Current = spot;
		}
		if (menu)
		{
			lastMenu = Time.unscaledTime;
		}
		bool mainOn = spot != Spot.Off;
		bool bubbleOn = false;
		if (spot == Spot.Theater)
		{
			VrScreen.Main.Show(true);
			VrScreen.Bubble.Show(false);
			float w = MenuTheater.ScreenWidth;
			float h = w * VrScreen.Height / Mathf.Max(1, VrScreen.Width);
			VrScreen.Main.Place(MenuTheater.ScreenPos, MenuTheater.ScreenRot, w, new Rect(0f, 0f, 1f, 1f));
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
			if (!placed)
			{
				AtArm(head, fwd);
			}
			Full();
			break;
		case Spot.Station:
			if (!placed)
			{
				AtArm(head, Towards(holder, head, fwd, StationPoint()));
			}
			Full();
			break;
		case Spot.Dialogue:
			Dialogue(rig, holder, head, fwd, out mainOn, out bubbleOn);
			break;
		case Spot.Held:
			// in your off hand, with its backpack / map / book
			width = Plugin.HandMenuWidth.Value;
			part = new Rect(0f, 0f, 1f, 1f);
			HandMenus.Pose(rig, holder, head, HandMenus.For(topName), width, out localPos, out localRot);
			placed = true;
			break;
		}
		VrScreen.Main.Show(mainOn);
		VrScreen.Bubble.Show(bubbleOn);
		if (mainOn && spot == Spot.Hud)
		{
			VrScreen.Main.Place(holder.TransformPoint(hudPos), holder.rotation * hudRot, Plugin.UIWidth.Value * VRRig.S, new Rect(0f, 0f, 1f, 1f));
		}
		else if (mainOn)
		{
			VrScreen.Main.Place(holder.TransformPoint(localPos), holder.rotation * localRot, width * VRRig.S, part);
		}
		HandMenus.Show(mainOn && spot == Spot.Held ? HandMenus.For(topName) : HandMenus.Prop.None, width);
	}

	// ---- the spots ----

	private static void Hud(Vector3 head, Vector3 fwd)
	{
		float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
		if (!hudPlaced)
		{
			hudYaw = hudTargetYaw = yaw;
			hudPlaced = true;
		}
		if (Mathf.Abs(Mathf.DeltaAngle(hudTargetYaw, yaw)) > Plugin.UIFollowAngle.Value)
		{
			hudTargetYaw = yaw;
		}
		hudYaw = Mathf.LerpAngle(hudYaw, hudTargetYaw, 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime));
		Quaternion q = Quaternion.Euler(0f, hudYaw, 0f);
		hudPos = head + q * Vector3.forward * Plugin.UIDistance.Value + Vector3.up * Plugin.UIHeightOffset.Value;
		hudRot = q;
	}

	// A panel within reach: in front of you along fwd, below your eyes, its face tilted towards them.
	private static void AtArm(Vector3 head, Vector3 fwd)
	{
		localPos = head + fwd * Plugin.PanelDistance.Value + Vector3.up * Plugin.PanelHeight.Value;
		localRot = Quaternion.LookRotation(localPos - head, Vector3.up);
		placed = true;
	}

	// the whole screen on the panel
	private static void Full()
	{
		width = Plugin.PanelWidth.Value;
		part = new Rect(0f, 0f, 1f, 1f);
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
		Transform ply = Game.PlayerRoot;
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

	// Conversations: the game's dialogue menu has the speaker's text box and, when you answer, your choices (and
	// your own line). The choices are cut out of the screen onto the panel at arm's length (towards the speaker,
	// at the panel's size per pixel, so a long quest answer only makes it bigger); the speaker's text box goes
	// into a bubble over the speaker's head, keeping the same size in your view whatever the distance.
	private static void Dialogue(VRRig rig, Transform holder, Vector3 head, Vector3 fwd, out bool mainOn, out bool bubbleOn)
	{
		mainOn = bubbleOn = false;
		DialogueMenu dm = topRef?.TryCast<DialogueMenu>();
		if (dm == null)
		{
			return;
		}
		Vector3? speaker = Speaker(dm);
		if (!turnedToSpeaker && speaker != null)
		{
			turnedToSpeaker = true;
			if (TurnTo(rig, speaker.Value))
			{
				// placed from the new direction next frame
				placed = false;
				return;
			}
		}
		if (!placed)
		{
			Vector3 dir = Towards(holder, head, fwd, speaker);
			localPos = head + dir * Plugin.PanelDistance.Value + Vector3.up * Plugin.PanelHeight.Value;
			localRot = Quaternion.LookRotation(localPos - head, Vector3.up);
			placed = true;
		}
		Rect speech = Rect.zero, answers = Rect.zero;
		try
		{
			CanvasGroup g = dm._subtitleCanvasGroup;
			if (g == null || g.alpha > 0.05f)
			{
				speech = VrScreen.PartOf(dm._subtitleContainer, 10f);
			}
			RectTransform options = dm._dialogueOption != null && dm._dialogueOption.gameObject.activeInHierarchy ? dm._dialogueOption : dm.optionsGroup;
			if (dm.optionsGroup != null && dm.optionsGroup.gameObject.activeInHierarchy && dm.optionsGroup.childCount > 0)
			{
				answers = VrScreen.PartOf(options, 10f);
			}
			answers = VrScreen.Union(answers, VrScreen.PartOf(dm.playerDialogueGroup, 10f));
		}
		catch (Exception ex)
		{
			Plugin.Verbose("Dialogue layout: " + ex.Message);
			// unknown layout: the whole screen on the panel
			answers = new Rect(0f, 0f, 1f, 1f);
		}
		if (answers.width > 0f)
		{
			mainOn = true;
			part = answers;
			width = Plugin.PanelWidth.Value * answers.width;
		}
		if (speech.width > 0f)
		{
			bubbleOn = true;
			PlaceBubble(rig, speaker, speech);
		}
	}

	// First person: a conversation starts with the speaker well off to the side: turn the view to face them.
	private static bool TurnTo(VRRig rig, Vector3 world)
	{
		if (!Game.FirstPerson)
		{
			return false;
		}
		Vector3 to = world - rig.Head.position;
		Vector3 f = rig.Head.forward;
		to.y = f.y = 0f;
		if (to.sqrMagnitude < 1e-4f || f.sqrMagnitude < 1e-6f)
		{
			return false;
		}
		float a = Vector3.SignedAngle(f, to, Vector3.up);
		if (Mathf.Abs(a) < 30f)
		{
			return false;
		}
		rig.RootYaw += a;
		TurnVignette.Snap();
		Plugin.L.LogInfo("Conversation: view turned " + a.ToString("F0") + " deg to face the speaker");
		return true;
	}

	// The bubble: over the speaker (or further out in front of the panel when unknown), facing you.
	private static void PlaceBubble(VRRig rig, Vector3? speaker, Rect speech)
	{
		float s = VRRig.S;
		Vector3 eye = rig.Head.position;
		Vector3 at;
		bool bottomAligned = false;
		if (speaker != null)
		{
			at = speaker.Value + Vector3.up * (Plugin.BubbleHeight.Value * s);
			bottomAligned = true;
		}
		else
		{
			Vector3 panel = rig.Holder.TransformPoint(localPos);
			Vector3 d = panel - eye;
			d.y = 0f;
			at = eye + d.normalized * (1.5f * s) + Vector3.up * (0.1f * s);
		}
		Vector3 to = at - eye;
		float dist = Mathf.Max(0.3f * s, to.magnitude);
		// the panel's size per pixel, seen from the panel's distance, kept the same in your view
		float w = Plugin.PanelWidth.Value * speech.width * dist / Mathf.Max(0.1f, Plugin.PanelDistance.Value) * Plugin.BubbleScale.Value;
		if (bottomAligned)
		{
			// the bubble's lower edge sits over the head, however tall the text is
			float h = w * VrScreen.Height / Mathf.Max(1, VrScreen.Width) * speech.height / Mathf.Max(0.001f, speech.width);
			at += Vector3.up * (h * 0.5f);
			to = at - eye;
		}
		VrScreen.Bubble.Place(at, Quaternion.LookRotation(to, Vector3.up), w, speech);
	}

	private static Vector3? Speaker(DialogueMenu dm)
	{
		try
		{
			var actor = dm._currentSubtitleInfo?.actor;
			if (actor != null)
			{
				// the game's speech point is a camera framing point, for some characters far above the head
				Transform root = actor.transform;
				Vector3? top = root != null ? HeadTop(root) : null;
				Vector3 p = top ?? actor.dialoguePosition;
				if (spokeLog++ < 6)
				{
					Plugin.L.LogInfo("Dialogue: speaker " + actor.name + ", head top " + (top?.ToString("F2") ?? "not found") + ", game's speech point " + actor.dialoguePosition.ToString("F2") + (root != null ? ", feet " + root.position.ToString("F2") : ""));
				}
				return p;
			}
		}
		catch
		{
		}
		return null;
	}

	private static int spokeLog;

	private static readonly Dictionary<IntPtr, Transform> heads = new Dictionary<IntPtr, Transform>();

	// The top of a character's head: its head bone (plus a little), else the top of its model.
	private static Vector3? HeadTop(Transform root)
	{
		if (!heads.TryGetValue(root.Pointer, out Transform head))
		{
			foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
			{
				string n = t.name.ToLowerInvariant();
				if ((n == "head" || n.EndsWith(" head") || n.EndsWith("_head") || n.EndsWith(":head")) && !n.Contains("end"))
				{
					head = t;
					break;
				}
			}
			if (heads.Count > 200)
			{
				heads.Clear();
			}
			heads[root.Pointer] = head;
		}
		if (head != null && !head.WasCollected)
		{
			return head.position + Vector3.up * (0.12f * root.lossyScale.y);
		}
		float y = float.MinValue;
		foreach (SkinnedMeshRenderer m in root.GetComponentsInChildren<SkinnedMeshRenderer>())
		{
			if (m != null && m.enabled)
			{
				y = Mathf.Max(y, m.bounds.max.y);
			}
		}
		return y > float.MinValue ? new Vector3(root.position.x, y, root.position.z) : null;
	}
}
