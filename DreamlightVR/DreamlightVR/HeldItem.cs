using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Mdl.Avatar;
using Mdl.Navigation;
using Mdl.Utils;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// The character's hands and what they hold, in first person.
///  - The hand bones come from the game's own visual nodes: CharacterVisualNodes' VFX anchors
///    "_anchor_vfx_hand_left / right" sit right on the hand bones (Bip001 L / R Hand). They are looked up when the
///    player changes (Game), when the game swaps the character's visual (PlayerAvatar.CharacterVisualNodesChangedEvent,
///    raised by SetFormAsCurrent), and every 2 s while the visual is still loading.
///  - The item hand is the one holding something (a tool or an accessory on its item anchor); the game uses the
///    character's left hand for tools. The held item's name is its key in [Hands] HeldItemOffsets.
///  - Once a frame, after the controllers are read (VRRig.PoseUpdated), Place puts the item hand on its controller,
///    carries along the tools that sit on their own bones (the fishing rod), and with character hands puts the other
///    hand on the other controller. While the character uses the item ([Hands] ItemAnimDetach) the hand blends over
///    to the game's animation and back.
///  - The player is busy when the equipped tool is in use or a task other than walking runs (PlayerBusy).
///  - EndOfFrame puts back the local poses that were changed only for drawing.
/// The rest of HeldItem: HeldItem.Offsets.cs (placements from the config), HeldItem.Hands.cs (each hand bone on a
/// controller), HeldItem.Grab.cs (grabbing tools), HeldItem.Loose.cs (tools on their own bones),
/// HeldItem.Rod.cs (the fishing rod, reel and hook).
/// </summary>
internal static partial class HeldItem
{
	// how often the hand bones are looked for while the character's visual is still loading
	private const float BoneSearchSeconds = 2f;
	// how often the hands are checked for what they hold
	private const float PickSeconds = 0.2f;
	// tries after which a missing hand bone is logged again (the visual can take half a minute to load)
	private const int BoneLogAgainAt = 5;
	// ItemAnimDetach: how fast the hand blends between your controller and the game's animation (per second, eased),
	// the smallest step a frame, and how much faster it lets go to the animation than it comes back
	private const float BlendRate = 12f;
	private const float BlendMinStep = 0.02f;
	private const float BlendToGameFaster = 1.5f;

	private static Transform itemHand;
	private static Transform leftBone;
	private static Transform rightBone;

	/// <summary>The name of what the item hand holds (its key in [Hands] HeldItemOffsets), "" until something is held.</summary>
	public static string HeldName = "";

	// hand bones
	private static PlayerAvatar avatar;
	private static Il2CppSystem.EventHandler visualChanged;
	private static float nextBoneSearch;
	private static int boneTries;
	private static float pickAt;

	// the hand's weight on the controller (1) against the game's animation (0), ItemAnimDetach
	private static float holdWeight = 1f;

	// busy: worked out once a frame
	private static int busyFrame = -1;
	private static bool busy;
	// the equipped tool while it is in use, else null
	private static Tool usingTool;
	private static bool toolUseLogged;
	private static string taskSeen = "";

	private static bool hooked;
	private static int placeErrors;

	/// <summary>The hand bone that holds the item (moved to the VR controller), or null.</summary>
	internal static Transform HandBone => Alive(itemHand) ? itemHand : null;

	/// <summary>The same as HandBone.</summary>
	public static Transform Hand => HandBone;

	/// <summary>The character's left hand bone, null until found.</summary>
	internal static Transform LeftHandBone => Alive(leftBone) ? leftBone : null;

	/// <summary>The character's right hand bone, null until found.</summary>
	internal static Transform RightHandBone => Alive(rightBone) ? rightBone : null;

	/// <summary>The game's visual nodes of the character the hand bones were found on (HandVfx), or null.</summary>
	internal static CharacterVisualNodes VisualNodes { get; private set; }

	/// <summary>The hands follow the controllers: VR runs, first person, walking the world.</summary>
	public static bool Active => VRRig.Ready && Game.FirstPerson && Game.Driving;

	/// <summary>t is under one of the character's hand bones.</summary>
	public static bool InHands(Transform node)
	{
		return node != null && ((Alive(rightBone) && node.IsChildOf(rightBone)) || (Alive(leftBone) && node.IsChildOf(leftBone)));
	}

	/// <summary>
	/// The bone holds a tool or item the game put in it (something drawn under it besides the fingers), so its fingers
	/// keep the game's grip. Grabbing tools: only once the tool is taken (floating, the hand is empty), and then also
	/// for a tool on its own bone (the rod), and with the grip let go.
	/// </summary>
	internal static bool HoldsItem(Transform bone)
	{
		if (!Alive(itemHand) || bone == null || bone.Pointer != itemHand.Pointer)
		{
			return false;
		}
		if (Grabbing)
		{
			return grabState == GrabState.Held && Time.unscaledTime - grabLastSeen < PutAwaySeconds;
		}
		for (int c = 0; c < itemHand.childCount; c++)
		{
			Transform ch = itemHand.GetChild(c);
			if (IsCarried(ch) && Shows(ch))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>The player is doing something: the equipped tool is in use, or a task other than walking runs.</summary>
	internal static bool PlayerBusy()
	{
		return Using();
	}

	/// <summary>A tool's action (dig, swing, water...) is playing, with the tools in VR hands.</summary>
	internal static bool ToolAction => Active && Using() && usingTool != null;

	private static bool Alive(Transform t)
	{
		return t != null && !t.WasCollected;
	}

	// ---------- the player and its hand bones ----------

	/// <summary>Game: the local player changed (null when there is none).</summary>
	internal static void PlayerChanged(PlayerAvatar ply)
	{
		try
		{
			if (avatar != null && !avatar.WasCollected && visualChanged != null)
			{
				avatar.remove_CharacterVisualNodesChangedEvent(visualChanged);
			}
		}
		catch
		{
		}
		avatar = ply;
		itemHand = leftBone = rightBone = null;
		VisualNodes = null;
		boneTries = 0;
		nextBoneSearch = 0f;
		if (ply == null)
		{
			return;
		}
		try
		{
			visualChanged ??= DelegateSupport.ConvertDelegate<Il2CppSystem.EventHandler>(
				new Action<Il2CppSystem.Object, Il2CppSystem.EventArgs>((s, e) => VisualChanged()));
			ply.add_CharacterVisualNodesChangedEvent(visualChanged);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Held item: the character's visual is not watched (" + ex.Message + ")");
		}
	}

	// The game swapped the character's visual (another form): look for the bones again on the next tick.
	private static void VisualChanged()
	{
		boneTries = 0;
		nextBoneSearch = 0f;
		itemHand = leftBone = rightBone = null;
	}

	private static void FindBones()
	{
		nextBoneSearch = Time.unscaledTime + BoneSearchSeconds;
		boneTries++;
		CharacterVisualNodes nodes = null;
		try
		{
			nodes = avatar?.CharacterVisualNodes;
		}
		catch
		{
		}
		Transform l = BoneUnder(nodes?.LeftHand, " l hand");
		Transform r = BoneUnder(nodes?.RightHand, " r hand");
		if (l == null || r == null)
		{
			SearchBones(ref l, ref r);
		}
		bool changed = (l != null && (leftBone == null || l.Pointer != leftBone.Pointer)) || (r != null && (rightBone == null || r.Pointer != rightBone.Pointer));
		leftBone = l;
		rightBone = r;
		VisualNodes = nodes;
		if (changed)
		{
			grips.Clear();
			locks.Clear();
			itemHand = leftBone ?? rightBone;
			Plugin.L.LogInfo("Held item: hand bones " + (l != null ? Util.Path(l) : "left not found") + ", " + (r != null ? r.name : "right not found")
				+ (boneTries > 1 ? " (try " + boneTries + ")" : ""));
		}
		else if (l == null && r == null && (boneTries == 1 || boneTries == BoneLogAgainAt))
		{
			Plugin.L.LogInfo("Held item: no hand bones yet (try " + boneTries + "), the character's visual is still loading");
		}
	}

	// The hand bone a visual node sits on, when it is named like one ("Bip001 L Hand").
	private static Transform BoneUnder(GameObject node, string suffix)
	{
		Transform bone = node != null ? node.transform.parent : null;
		return bone != null && bone.name.ToLowerInvariant().EndsWith(suffix) ? bone : null;
	}

	// The hand bones by name, when the visual nodes don't lead to them.
	private static void SearchBones(ref Transform l, ref Transform r)
	{
		Transform player = Game.PlayerRoot;
		if (player == null)
		{
			return;
		}
		try
		{
			foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
			{
				string n = t.name.ToLowerInvariant();
				if (l == null && n.EndsWith(" l hand"))
				{
					l = t;
				}
				else if (r == null && n.EndsWith(" r hand"))
				{
					r = t;
				}
			}
		}
		catch
		{
		}
	}

	// ---------- which hand holds what ----------

	// Item slots on a hand bone: the game's item anchors (item_anc_L_01), accessories (acc_...) and, for Holds, the
	// hand's VFX anchor (the tool cloud).
	private static bool IsSlot(string lowerName, bool orVfx)
	{
		return lowerName.StartsWith("item_anc") || lowerName.StartsWith("acc_") || (orVfx && lowerName.StartsWith("_anchor_vfx_hand"));
	}

	// Something is drawn in one of the bone's slots.
	private static bool Holds(Transform bone)
	{
		if (!Alive(bone))
		{
			return false;
		}
		for (int i = 0; i < bone.childCount; i++)
		{
			Transform slot = bone.GetChild(i);
			if (!IsSlot(slot.name.ToLowerInvariant(), true))
			{
				continue;
			}
			foreach (Renderer r in slot.GetComponentsInChildren<Renderer>(false))
			{
				if (r != null && r.enabled)
				{
					return true;
				}
			}
		}
		return false;
	}

	// The name of the item drawn in one of the bone's item slots: the object right under the slot that holds a drawn
	// mesh (effects left out), without "(Clone)". "" when nothing is.
	private static string ItemName(Transform bone)
	{
		if (bone == null)
		{
			return "";
		}
		for (int i = 0; i < bone.childCount; i++)
		{
			Transform slot = bone.GetChild(i);
			if (!IsSlot(slot.name.ToLowerInvariant(), false))
			{
				continue;
			}
			foreach (Renderer r in slot.GetComponentsInChildren<Renderer>(false))
			{
				if (r == null || !r.enabled || r.TryCast<ParticleSystemRenderer>() != null)
				{
					continue;
				}
				Transform item = r.transform;
				while (item != null && item.Pointer != slot.Pointer && (item.parent == null || item.parent.Pointer != slot.Pointer))
				{
					item = item.parent;
				}
				if (item == null)
				{
					continue;
				}
				string name = item.name.Replace("(Clone)", "").Trim();
				if (!name.ToLowerInvariant().StartsWith("vfx"))
				{
					return name;
				}
			}
		}
		return "";
	}

	// The item hand: the left hand when it holds something (the game's tool hand), else the right when it does, else
	// the left. Its item names the placement to use.
	private static void Pick()
	{
		if (Time.unscaledTime < pickAt)
		{
			return;
		}
		pickAt = Time.unscaledTime + PickSeconds;
		Transform holder = Holds(leftBone) ? leftBone : Holds(rightBone) ? rightBone : (leftBone ?? rightBone);
		string item = ItemName(holder);
		if (item.Length > 0 && item != HeldName)
		{
			HeldName = item;
			Plugin.L.LogInfo("Held item: " + item);
		}
		if (holder != null && (itemHand == null || holder.Pointer != itemHand.Pointer))
		{
			itemHand = holder;
			Plugin.L.LogInfo("Held item: in the character's " + holder.name);
		}
	}

	// ---------- every frame ----------

	public static void Tick()
	{
		ItemCalibration.Tick();
		FloatEditTick();
		FingerEditor.Tick();
		if (VRRig.I != null && !hooked)
		{
			// in this order, before FullBody hooks in (it reads the placed hands)
			hooked = true;
			VRRig.PoseUpdated += Place;
			VRRig.PoseUpdated += HandVfx.Pose;
			VRRig.PoseUpdated += ShownItems.Pose;
		}
		if (avatar == null || Game.PlayerRoot == null)
		{
			return;
		}
		if ((!Alive(leftBone) || !Alive(rightBone)) && Time.unscaledTime >= nextBoneSearch)
		{
			FindBones();
		}
		if (Game.FirstPerson)
		{
			try
			{
				Pick();
			}
			catch
			{
			}
		}
	}

	/// <summary>The equipped tool is in use, or a task other than walking runs (worked out once a frame).</summary>
	private static bool Using()
	{
		if (busyFrame == Time.frameCount)
		{
			return busy;
		}
		busyFrame = Time.frameCount;
		busy = false;
		usingTool = null;
		PlayerAvatar ply = Game.LocalPlayer;
		if (ply == null)
		{
			return false;
		}
		try
		{
			Tool tool = ply.Toolbox?.EquippedTool;
			if (tool != null && tool.IsUsingTool)
			{
				usingTool = tool;
				if (!toolUseLogged)
				{
					toolUseLogged = true;
					Plugin.L.LogInfo("Tool in use: " + tool.GetIl2CppType().Name + ", its animation plays");
				}
				busy = true;
				return true;
			}
			PlayerTask task = ply.Navigation?.CurrentTask;
			string name = task != null ? task.name : "";
			if (name != taskSeen)
			{
				Plugin.L.LogInfo(name.Length > 0 ? "Player task: " + name : "Player task finished: " + taskSeen);
				taskSeen = name;
			}
			busy = task != null && !IsWalking(name.ToLowerInvariant());
		}
		catch
		{
		}
		return busy;
	}

	private static bool IsWalking(string task)
	{
		return task.Contains("walk") || task.Contains("move") || task.Contains("goto") || task.Contains("navigat");
	}

	// Pose handler: the item hand on its controller (or blending to the game's animation while the item is used),
	// the carried tools with it, and with character hands the other hand on the other controller.
	private static void Place()
	{
		if (!Active || !Alive(itemHand))
		{
			return;
		}
		VRRig rig = VRRig.I;
		if (rig == null || !rig.TrackingValid)
		{
			return;
		}
		// the tool still sits as the game's animation holds it
		ToolSwing.BeforePlace();
		CaptureAnimatedHand();
		try
		{
			PlaceHands(rig);
		}
		catch (Exception ex)
		{
			if (placeErrors++ < 3)
			{
				Plugin.L.LogWarning("Held item: placing the hands failed: " + ex.Message);
			}
		}
	}

	private static void PlaceHands(VRRig rig)
	{
		// Character hands: the item hand lines up with its own controller (HandTarget) and the item stays in the fist.
		// Otherwise the hand is placed by the item's own offset on the main controller.
		bool own = FullBody.HandsOn;
		Vector3 pos;
		Quaternion rot;
		if (own)
		{
			if (!HandTarget(itemHand, out pos, out rot))
			{
				return;
			}
		}
		else
		{
			Transform c = rig.MainHand;
			float[] o = OffsetNow();
			rot = c.rotation * Quaternion.Euler(o[3], o[4], o[5]);
			pos = c.position + c.rotation * new Vector3(o[0], o[1], o[2]);
		}
		usingNow = Using();
		if (usingNow && grabState == GrabState.Held)
		{
			// an action done with the tool in your hand: it doesn't play on in the air if you let go (AddHandAnimation)
			animHeldUse = true;
		}
		bool grab = own && Grabbing;
		// While fishing the rod stays on the controller ([Hands] RodInHand): the game's fishing animation would
		// otherwise hold the hand (and the rod) for the whole cast / wait / catch.
		bool rodStays = Plugin.RodInHand.Value && usingTool != null && usingTool.TryCast<FishingRod>() != null;
		bool toGame = !grab && !ItemCalibration.Active && Plugin.ItemAnimDetach.Value && usingNow && !rodStays;
		animatedGrip = toGame;
		// tools on their own bones (the fishing rod): where they sit on the hand now...
		int carried = CaptureLooseTools();
		BlendHand(toGame ? 0f : 1f, pos, rot);
		// ...and put back at that spot on the moved hand
		if (carried > 0)
		{
			ApplyLooseTools();
		}
		if (grab)
		{
			// the tool floats in front of you / sits where you grabbed it
			GrabTick(rig);
		}
		else if (own && Mirrored(itemHand))
		{
			// a hand drawn mirrored holds a mirrored tool, so the tool sits in it as the game holds it
			MirrorHeld();
		}
		if (pinT.Count > 0 || carriedLine != null || carriedRod != null)
		{
			ApplyPins();
		}
		if (own)
		{
			PlaceOtherHand();
		}
		ToolSwing.Placed();
		ToolPour.Placed();
		ToolCast.Placed();
	}

	// Moves the hand's weight towards target (1 = on the controller, 0 = the game's animation) and places it.
	private static void BlendHand(float target, Vector3 pos, Quaternion rot)
	{
		float step = Mathf.Max(1f - Mathf.Exp(-BlendRate * Time.unscaledDeltaTime), BlendMinStep);
		holdWeight = Mathf.MoveTowards(holdWeight, target, step * (target < holdWeight ? BlendToGameFaster : 1f));
		if (holdWeight >= 0.999f)
		{
			itemHand.SetPositionAndRotation(pos, rot);
		}
		else if (holdWeight > 0.001f)
		{
			itemHand.SetPositionAndRotation(Vector3.Lerp(itemHand.position, pos, holdWeight), Quaternion.Slerp(itemHand.rotation, rot, holdWeight));
		}
	}

	// ---------- local poses put back after drawing ----------
	// Moving the rod (and putting the cast circle / hook back in the world) changes their local poses; if those
	// stayed, the next frame's animation would carry the change along and the cast circle would drift further every
	// frame. Each one changed is remembered first and put back at the end of the frame.

	private static readonly List<Transform> undoT = new List<Transform>();
	private static readonly List<Vector3> undoP = new List<Vector3>();
	private static readonly List<Quaternion> undoR = new List<Quaternion>();
	private static readonly List<Vector3> undoS = new List<Vector3>();

	private static void Remember(Transform t)
	{
		undoT.Add(t);
		undoP.Add(t.localPosition);
		undoR.Add(t.localRotation);
		undoS.Add(t.localScale);
	}

	/// <summary>After the frame is drawn: the reel and rod model, the hook string, and the remembered local poses.</summary>
	internal static void EndOfFrame()
	{
		ToolReel.EndOfFrame();
		RodModel.EndOfFrame();
		HideHookString();
		UnhideCarried();
		for (int i = undoT.Count - 1; i >= 0; i--)
		{
			try
			{
				Transform t = undoT[i];
				if (Alive(t))
				{
					t.localPosition = undoP[i];
					t.localRotation = undoR[i];
					t.localScale = undoS[i];
				}
			}
			catch
			{
			}
		}
		undoT.Clear();
		undoP.Clear();
		undoR.Clear();
		undoS.Clear();
	}
}
