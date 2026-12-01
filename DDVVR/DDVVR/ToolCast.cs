using System;
using Mdl.Activities;
using Mdl.Avatar;
using UnityEngine;

namespace DDVVR;

// Physical fishing ([Hands] PhysicalCast, first person, rod in your hand).
//  - Cast: hold the rod back with its tip behind your head and the game's cast button is held: the white circle
//    moves out over the water as long as you hold it back. Fling the rod forward (tip faster than CastSpeed) and
//    the button is let go: the game casts to the circle. (After 8 s held back it casts by itself.)
//    The fling only counts once the game has really started the cast (it cancels one let go too soon).
//  - Yank: once a fish bites and during the reeling game, a quick pull of the rod up (tip faster than YankSpeed,
//    upwards) presses the button once - hooking the fish / reeling at the right moment. Not while waiting for a
//    bite (that would reel the line back in), nor in the cast's follow-through.
// The button keeps working as before.
internal static class ToolCast
{
	private static bool holding;

	private static float holdStart;

	private static float cockedFor;

	private static bool flung;

	private static float flingSpeed;

	// when the last cast was let go: the follow-through is not a pull
	private static float castAt;

	private static float yankReady;

	private static bool havePrev;

	private static Vector3 prevTip;

	private static FishingMiniGame minigame;

	private static float nextFind;

	private static int logs;

	private static int lastRunFrame;

	// the game's cast button (pad X) is held down (only while the rod is being placed each frame: if that stops,
	// e.g. a menu opens, the button is let go)
	public static bool HoldX => holding && Time.frameCount - lastRunFrame <= 2;

	private static void Release(string why)
	{
		if (holding && logs++ < 40)
		{
			Plugin.L.LogInfo("Cast: " + why);
		}
		holding = false;
		cockedFor = 0f;
		flung = false;
	}

	// After the rod has been placed on the controller this frame.
	public static void Placed()
	{
		lastRunFrame = Time.frameCount;
		try
		{
			Run();
		}
		catch (Exception ex)
		{
			Release("stopped (" + ex.Message + ")");
			if (logs++ < 40)
			{
				Plugin.L.LogWarning("Cast: " + ex.Message);
			}
		}
	}

	private static void Run()
	{
		VRRig rig = VRRig.I;
		FishingRod rod = HeldItem.CarriedRod;
		Transform c = HeldItem.ToolController;
		if (!Plugin.PhysicalCast.Value || rig == null || !rig.TrackingValid || !Game.FirstPerson || !Game.Driving || SettingsMenu.Open || ItemCalibration.Active || rod == null || rod.WasCollected || c == null)
		{
			Release("let go (rod not in hand)");
			havePrev = false;
			return;
		}
		Transform tipT = rod.fishingLineAttachStart;
		if (tipT == null)
		{
			havePrev = false;
			return;
		}
		float now = Time.unscaledTime;
		if (now > nextFind && (minigame == null || minigame.WasCollected))
		{
			nextFind = now + 2f;
			minigame = UnityEngine.Object.FindObjectOfType<FishingMiniGame>();
		}
		// the rod tip relative to your head, in the play space (walking or turning doesn't move it)
		Transform head = rig.Head;
		Quaternion toRoot = Quaternion.Inverse(rig.Root.rotation);
		Vector3 tip = toRoot * (tipT.position - head.position);
		Vector3 fwd = toRoot * head.forward;
		fwd.y = 0f;
		if (fwd.sqrMagnitude < 1e-4f)
		{
			havePrev = false;
			return;
		}
		fwd.Normalize();
		float dt = Time.unscaledDeltaTime;
		if (!havePrev || dt <= 0f)
		{
			havePrev = true;
			prevTip = tip;
			return;
		}
		Vector3 v = (tip - prevTip) / dt;
		prevTip = tip;
		float speed = v.magnitude;
		FishingRod.BobberState state = rod.bobberState;
		bool bite = minigame != null && !minigame.WasCollected && minigame.CurrentFishingState == FishingMiniGame.FishingState.FishBit;
		bool reeling = minigame != null && !minigame.WasCollected && minigame.Gameplay != null && minigame.Gameplay.State == FishingMinigameGameplay.MinigameState.Active;
		if (state == FishingRod.BobberState.None || state == FishingRod.BobberState.WaitingForThrow)
		{
			Vector3 flat = tip;
			flat.y = 0f;
			float behind = -Vector3.Dot(flat, fwd);
			if (!holding)
			{
				// rod back: the tip behind your head, not hanging down
				cockedFor = (state == FishingRod.BobberState.None && behind > 0.05f && tip.y > -0.2f && !HeldItem.PlayerBusy()) ? cockedFor + dt : 0f;
				if (cockedFor > 0.15f)
				{
					holding = true;
					holdStart = now;
					VRInput.Haptic(c == rig.MainHand, 0.3f, 0.08f);
					if (logs++ < 40)
					{
						Plugin.L.LogInfo("Cast: rod back - holding cast (the circle moves out)");
					}
				}
				return;
			}
			// fling forward (the tip coming forward fast, over or past your head): cast. The game cancels a cast let
			// go too soon, so a fling before that is kept until the game is ready.
			Vector3 vf = v;
			vf.y = 0f;
			float forward = Vector3.Dot(vf, fwd);
			float minHold = 0.5f;
			try
			{
				minHold = Mathf.Max(minHold, rod._minimumTimeToCast + 0.1f);
			}
			catch
			{
			}
			if (forward > Plugin.CastSpeed.Value && behind < 0.15f)
			{
				flung = true;
				flingSpeed = forward;
			}
			if (flung && now - holdStart >= minHold)
			{
				VRInput.Haptic(c == rig.MainHand, 0.8f, 0.12f);
				Release("flung forward at " + flingSpeed.ToString("0.0") + " m/s - cast (held " + (now - holdStart).ToString("0.00") + " s)");
				castAt = now;
			}
			else if (now - holdStart > 8f)
			{
				Release("held back 8 s - cast");
			}
			return;
		}
		Release("let go (the game is casting)");
		// only once a fish has bitten (a pull before that reels the line back in, as the button would)
		if ((bite || reeling) && now > yankReady && now - castAt > 1f && speed > Plugin.YankSpeed.Value && v.y > 0.5f * speed)
		{
			yankReady = now + 0.5f;
			ToolSwing.PressUse();
			VRInput.Haptic(c == rig.MainHand, 0.9f, 0.1f);
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Cast: yank at " + speed.ToString("0.0") + " m/s (" + (reeling ? "reeling" : "fish bit") + ") - press");
			}
		}
	}
}
