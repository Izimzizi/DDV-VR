using System;
using UnityEngine;

namespace DreamlightVR;

// The backpack you can look into ([UI] Backpack), instead of the flat inventory.
//
// Reach over a shoulder and grip (Gestures): the backpack comes into that hand, handle in the palm, opening up
// ([UI] BackpackHold, BackpackHoldTurn). Your items float above its opening (Backpack.Cloud.cs), the backpack itself
// is a copy of the one your character wears (Backpack.Model.cs). While you hold it, that hand's grip and trigger
// belong to the bag: tools aren't grabbed with it and the game doesn't get its trigger.
//  - Pull the holding hand's trigger, or let go of the grip away from your shoulder: the bag stays floating where it
//    is (in the rig's space, so it stays with you as you turn and move the view, like the menu panels).
//  - Grip near the floating bag (either hand): it comes back into that hand.
//  - Bring the bag back over your shoulder and let go, or go more than [UI] BackpackFloatDistance away from the
//    floating bag: it is put away.
// The flat inventory never opens while this is on; the HUD's inventory button still opens it.
internal static partial class Backpack
{
	private enum State { Away, InHand, Floating }

	private static State state;
	private static Hand holder;
	private static Transform root;
	private static bool hooked;
	private static int warns;

	// gripping this close to the floating bag takes it (real metres)
	private const float TakeReach = 0.25f;

	public static bool Active => VRRig.Ready && Plugin.Backpack.Value;

	/// <summary>The bag is out (in a hand or floating).</summary>
	public static bool Out => state != State.Away;

	/// <summary>That hand's grip and trigger belong to the bag: it holds it, or it is near the floating bag.</summary>
	public static bool OwnsHand(Hand h)
	{
		if (state == State.InHand)
		{
			return h == holder;
		}
		return state == State.Floating && NearBag(h);
	}

	/// <summary>Gestures: a grip over the shoulder.</summary>
	public static void TakeOut(Hand h)
	{
		try
		{
			VRRig rig = VRRig.I;
			if (rig == null || rig.Holder == null)
			{
				return;
			}
			if (root == null || root.WasCollected)
			{
				GameObject go = new GameObject("VR_Backpack");
				root = go.transform;
				root.SetParent(rig.Holder, false);
				root.localScale = Vector3.one;
			}
			root.gameObject.SetActive(true);
			holder = h;
			state = State.InHand;
			HookOnce();
			ModelEnsure();
			CloudOpen();
			Plugin.L.LogInfo("Backpack: out, in your " + (h == Hand.Main ? "main" : "off") + " hand");
		}
		catch (Exception ex)
		{
			Warn("take out", ex);
			PutAway();
		}
	}

	private static void PutAway()
	{
		bool was = state != State.Away;
		state = State.Away;
		try
		{
			CloudClose();
		}
		catch (Exception ex)
		{
			Warn("cloud close", ex);
		}
		if (root != null && !root.WasCollected)
		{
			root.gameObject.SetActive(false);
		}
		if (was)
		{
			Plugin.L.LogInfo("Backpack: put away");
		}
	}

	private static void HookOnce()
	{
		if (hooked || VRRig.I == null)
		{
			return;
		}
		hooked = true;
		VRRig.PoseUpdated += Place;
		HookEvents();
	}

	/// <summary>Each frame (VrHost): the hand's buttons move the bag between hand, air and away.</summary>
	public static void Tick()
	{
		if (state == State.Away)
		{
			ModelTick();
			return;
		}
		VRRig rig = VRRig.I;
		if (!Active || rig == null || !rig.TrackingValid || root == null || root.WasCollected || Game.InMenu || SettingsMenu.Open)
		{
			PutAway();
			return;
		}
		try
		{
			ModelTick();
			if (state == State.InHand)
			{
				if (Controls.Pressed(holder, Btn.Trigger))
				{
					state = State.Floating;
					Controls.Haptic(holder, 0.2f, 0.03f);
				}
				else if (!Controls.Held(holder, Btn.Grip))
				{
					if (Gestures.AtShoulder(holder))
					{
						Controls.Haptic(holder, 0.4f, 0.05f);
						PutAway();
						return;
					}
					state = State.Floating;
				}
			}
			else
			{
				foreach (Hand h in new[] { Hand.Main, Hand.Off })
				{
					if (Controls.Pressed(h, Btn.Grip) && NearBag(h))
					{
						holder = h;
						state = State.InHand;
						Controls.Haptic(h, 0.4f, 0.05f);
						break;
					}
				}
				if (state == State.Floating && (rig.Head.position - root.position).magnitude > Plugin.BackpackFloatDistance.Value * VRRig.S)
				{
					PutAway();
					return;
				}
			}
			CloudTick();
		}
		catch (Exception ex)
		{
			Warn("tick", ex);
			PutAway();
		}
	}

	// Just before the frame is drawn: the bag in its hand, the items over it.
	private static void Place()
	{
		if (state == State.Away || root == null || root.WasCollected)
		{
			return;
		}
		try
		{
			VRRig rig = VRRig.I;
			if (state == State.InHand)
			{
				Transform hand = holder == Hand.Main ? rig.MainHand : rig.OffHand;
				// the hand's scale is the view's scale: the offset stays real metres
				root.position = hand.TransformPoint(Plugin.Vec(Plugin.BackpackHold.Value));
				root.rotation = hand.rotation * Quaternion.Euler(Plugin.Vec(Plugin.BackpackHoldTurn.Value));
			}
			CloudPlace();
		}
		catch (Exception ex)
		{
			Warn("place", ex);
		}
	}

	private static bool NearBag(Hand h)
	{
		VRRig rig = VRRig.I;
		if (rig == null || root == null || root.WasCollected)
		{
			return false;
		}
		Transform hand = h == Hand.Main ? rig.MainHand : rig.OffHand;
		return hand != null && (hand.position - BagCentre()).magnitude < TakeReach * VRRig.S;
	}

	/// <summary>A fingertip ([UI] FingerTip) of that hand, in the world.</summary>
	private static Vector3 Tip(Hand h)
	{
		VRRig rig = VRRig.I;
		Transform aim = h == Hand.Main ? rig.MainAim : rig.OffAim;
		return aim.TransformPoint(Plugin.Vec(Plugin.FingerTip.Value));
	}

	private static void Warn(string what, Exception ex)
	{
		if (warns++ < 8)
		{
			Plugin.L.LogWarning("Backpack: " + what + ": " + ex);
		}
	}
}
