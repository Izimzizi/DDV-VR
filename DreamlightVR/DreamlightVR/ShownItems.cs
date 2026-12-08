using System;
using System.Collections.Generic;
using Mdl.Activities;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// First person ([Hands] RewardsInHand): what the character holds up to show floats above your free controller, the one
/// not holding a tool (a caught fish lands in the hand without the rod; the main one when no tool is held).
///  - A consumable the character collects (CollectConsummableAction): the player's consummablePosition, facing
///    you, [Hands] RewardHeight above it. (Eating from the inventory shows nothing in the hand.)
///  - Rewards (a caught fish, new items, recipe books): the game shows them on its camera
///    (CameraRelativeRewardPosition.RewardTransform, on the player camera); 10 cm higher, turned with your controller
///    ([Hands] RewardFollowsHand, else facing away from you) by [Hands] RewardRotation, at [Hands] RewardScale. Its own
///    scale comes back when nothing is shown there.
/// Runs after HeldItem.Place (VRRig.PoseUpdated).
/// </summary>
internal static class ShownItems
{
	// a reward floats this much higher than a consumable
	private const float RewardExtraHeight = 0.1f;
	// the rod may be put away while the fish is shown: the hand that held a tool this recently still counts
	private const float ToolHandMemorySeconds = 10f;

	private static Transform lastToolController;
	private static float lastToolAt = -100f;

	private static CameraRelativeRewardPosition rewardSpot;
	private static IntPtr rewardCamera;
	private static readonly Dictionary<IntPtr, Vector3> rewardScale = new Dictionary<IntPtr, Vector3>();
	private static readonly HashSet<string> logged = new HashSet<string>();
	private static int errors;

	/// <summary>Pose handler (VRRig.PoseUpdated).</summary>
	public static void Pose()
	{
		VRRig rig = VRRig.I;
		if (!Plugin.RewardsInHand.Value || !VRRig.Ready || !Game.FirstPerson || rig == null || Game.LocalPlayer == null)
		{
			return;
		}
		try
		{
			// every frame, so the hand that last held a tool is known when the reward shows
			Transform aim = FreeAim(rig);
			ConsumableToHand(rig, aim);
			RewardToHand(rig, aim);
		}
		catch (Exception ex)
		{
			if (errors++ < 3)
			{
				Plugin.L.LogWarning("Showing the reward in the hand failed: " + ex.Message);
			}
		}
	}

	// The aim pose of the controller not holding the tool; the main one when no tool is held.
	private static Transform FreeAim(VRRig rig)
	{
		Transform c = HeldItem.Active ? HeldItem.ToolController : null;
		float now = Time.unscaledTime;
		if (c != null)
		{
			lastToolController = c;
			lastToolAt = now;
		}
		else if (now - lastToolAt < ToolHandMemorySeconds)
		{
			c = lastToolController;
		}
		if (c != null && c == rig.LeftHand && rig.RightAim != null)
		{
			return rig.RightAim;
		}
		if (c != null && c == rig.RightHand && rig.LeftAim != null)
		{
			return rig.LeftAim;
		}
		return rig.MainAim;
	}

	private static void ConsumableToHand(VRRig rig, Transform aim)
	{
		Transform shown = Game.LocalPlayer.consummablePosition;
		if (shown == null || !AnyChildShown(shown))
		{
			return;
		}
		if (logged.Add("consumable"))
		{
			Plugin.L.LogInfo("Shown item (" + shown.GetChild(0).name + ") floats above your free controller");
		}
		Vector3 at = aim.position + Vector3.up * Plugin.RewardHeight.Value;
		Vector3 away = Flat(at - rig.Head.position);
		shown.position = at;
		if (away.sqrMagnitude > 1e-4f)
		{
			shown.rotation = Quaternion.LookRotation(-away.normalized, Vector3.up);
		}
	}

	private static void RewardToHand(VRRig rig, Transform aim)
	{
		Transform spot = RewardSpot();
		if (spot == null)
		{
			return;
		}
		if (!rewardScale.TryGetValue(spot.Pointer, out Vector3 scale))
		{
			scale = spot.localScale;
			rewardScale[spot.Pointer] = scale;
			Plugin.L.LogInfo("Reward spot: " + Util.Path(spot));
		}
		Transform item = FirstShownChild(spot);
		if (item == null)
		{
			if (spot.localScale != scale)
			{
				spot.localScale = scale;
			}
			return;
		}
		if (logged.Add(item.name))
		{
			Plugin.L.LogInfo("Reward " + item.name + " floats above your free controller");
		}
		Vector3 at = aim.position + Vector3.up * (Plugin.RewardHeight.Value + RewardExtraHeight);
		Vector3 away = Flat(at - rig.Head.position);
		Quaternion extra = Quaternion.Euler(Plugin.Vec(Plugin.RewardRotation.Value));
		spot.position = at;
		if (Plugin.RewardFollowsHand.Value)
		{
			spot.rotation = aim.rotation * extra;
		}
		else if (away.sqrMagnitude > 1e-4f)
		{
			spot.rotation = Quaternion.LookRotation(away.normalized, Vector3.up) * extra;
		}
		spot.localScale = scale * Mathf.Max(0.01f, Plugin.RewardScale.Value);
	}

	// Where the game shows rewards: the CameraRelativeRewardPosition on its camera, looked up again only when the one
	// found is gone and the camera changed.
	private static Transform RewardSpot()
	{
		if (rewardSpot == null || rewardSpot.WasCollected)
		{
			rewardSpot = null;
			Camera cam = Game.GameCam;
			IntPtr p = cam != null ? cam.Pointer : IntPtr.Zero;
			if (p == rewardCamera)
			{
				return null;
			}
			rewardCamera = p;
			rewardSpot = cam != null ? cam.GetComponentInChildren<CameraRelativeRewardPosition>(true) : null;
			if (rewardSpot == null)
			{
				return null;
			}
		}
		Transform spot = rewardSpot.RewardTransform;
		return spot != null ? spot : rewardSpot.transform;
	}

	private static Transform FirstShownChild(Transform t)
	{
		for (int i = 0; i < t.childCount; i++)
		{
			Transform c = t.GetChild(i);
			if (c.gameObject.activeInHierarchy && c.GetComponentInChildren<Renderer>() != null)
			{
				return c;
			}
		}
		return null;
	}

	private static bool AnyChildShown(Transform t)
	{
		for (int i = 0; i < t.childCount; i++)
		{
			if (t.GetChild(i).gameObject.activeInHierarchy)
			{
				return true;
			}
		}
		return false;
	}

	private static Vector3 Flat(Vector3 v)
	{
		v.y = 0f;
		return v;
	}
}
