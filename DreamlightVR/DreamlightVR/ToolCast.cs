using System;
using Mdl.Activities;
using Mdl.Avatar;
using UnityEngine;

namespace DreamlightVR;

// Physical fishing ([Hands] PhysicalCast, first person, rod in your hand).
//  - Cast: hold the rod back with its tip behind your head and the game's cast button is held: the white circle
//    moves out over the water as long as you hold it back. Fling the rod forward (tip faster than CastSpeed) and
//    the button is let go: the game casts to the circle. (After 8 s held back it casts by itself.)
//    The fling only counts once the game has really started the cast (it cancels one let go too soon).
//    Only a back swing starts it (the tip swung back fast); just tilting the rod back doesn't.
//  - Yank: each time a fish bites (the prompt, also in every reeling round), a quick pull of the rod up (tip
//    faster than YankSpeed, upwards) presses the button once. The same pull with no fish biting reels the line in
//    (cancels), as the button does - but not in the follow-through of a cast or of a pull that answered a bite.
//  - All motion is measured at a point fixed to your controller 40 cm along the rod: the game animates the rod
//    itself (it bends and whips), which made casts and pulls fire on their own, and the far end of a long rod
//    moves fast on a mere flick of the wrist. A motion counts only when it stays fast for 50 ms.
//  - Reel (TwoHandedReel): grip the reel with the other hand and crank; ReelCrankDegrees cranked after a bite began
//    answers it, like the pull (ToolReel); the same crank with nothing biting reels the line in (cancels).
// The button keeps working as before.
internal static class ToolCast
{
	private static bool holding;

	private static float holdStart;

	private static float cockedFor;

	private static bool flung;

	// how long the current back / forward / pull motion has been fast enough
	private static float backFor;

	private static float fwdFor;

	private static float pullFor;

	private const float Deliberate = 0.05f;

	private static Transform tipController;

	private static int tipGrab = -1;

	private static Vector3 tipLocal;

	// when the last bite was answered: the pull's follow-through is not a cancel
	private static float answeredAt = -10f;

	private static float backSwingAt = -10f;

	// the fish bite (prompt) already answered
	private static bool biteAnswered;

	private static bool wasBite;

	// the reel's turn when cranking with nothing biting began
	private static float crankFrom;

	private static float crankWhy;

	// a fish bit on this cast (the reeling minigame runs while the line just waits too, so it can't tell) - for the log
	private static bool hooked;

	private static float flingSpeed;

	// when the last cast was let go: the follow-through is not a pull
	private static float castAt;

	private static float yankReady;

	private static bool havePrev;

	private static Vector3 prevTip;

	private static FishingMiniGame minigame;

	private static float findAt;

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
		if (now > findAt && (minigame == null || minigame.WasCollected))
		{
			findAt = now + 2f;
			minigame = UnityEngine.Object.FindObjectOfType<FishingMiniGame>();
		}
		// Where the rod tip is on your controller: taken once from the rod in your hand (again when you grab it
		// differently). The game animates the rod's own tip (it bends and whips: 10-50 m/s in the log), so the
		// motion is measured from your controller, not from it.
		FishingRod.BobberState state = rod.bobberState;
		if (c != tipController || HeldItem.GrabVersion != tipGrab)
		{
			if (state != FishingRod.BobberState.None)
			{
				havePrev = false;
				return;
			}
			tipController = c;
			tipGrab = HeldItem.GrabVersion;
			tipLocal = Quaternion.Inverse(c.rotation) * (tipT.position - c.position);
			if (tipLocal.magnitude > 1.5f)
			{
				tipLocal = tipLocal.normalized * 1.5f;
			}
			havePrev = false;
		}
		// the rod tip relative to your head, in the play space (walking or turning doesn't move it)
		Transform head = rig.Head;
		Quaternion toRoot = Quaternion.Inverse(rig.Root.rotation);
		// in real metres (the world can be scaled to your height), so cast / yank speeds mean the same arm movement
		Vector3 tip = toRoot * (c.position + c.rotation * tipLocal - head.position) / VRRig.S;
		// motion is measured 40 cm along the rod: a flick of the wrist moves the far end of a long rod fast, so it
		// has to come from the arm
		Vector3 arm = toRoot * (c.position + c.rotation * (tipLocal.normalized * 0.4f) - head.position) / VRRig.S;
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
			prevTip = arm;
			backFor = fwdFor = pullFor = 0f;
			return;
		}
		Vector3 v = (arm - prevTip) / dt;
		prevTip = arm;
		float speed = v.magnitude;
		Vector3 vflat = v;
		vflat.y = 0f;
		float vForward = Vector3.Dot(vflat, fwd);
		// a deliberate move: fast enough for a little while (not one jittery frame)
		backFor = (-vForward > 0.75f * Plugin.CastSpeed.Value) ? backFor + dt : 0f;
		fwdFor = (vForward > Plugin.CastSpeed.Value) ? fwdFor + dt : 0f;
		// a pull: up and / or back towards you
		pullFor = (speed > Plugin.YankSpeed.Value && (v.y - vForward) > 0.8f * speed) ? pullFor + dt : 0f;
		bool bite = minigame != null && !minigame.WasCollected && minigame.CurrentFishingState == FishingMiniGame.FishingState.FishBit;
		bool reeling = minigame != null && !minigame.WasCollected && minigame.Gameplay != null && minigame.Gameplay.State == FishingMinigameGameplay.MinigameState.Active;
		if (state == FishingRod.BobberState.None || state == FishingRod.BobberState.WaitingForThrow)
		{
			Vector3 flat = tip;
			flat.y = 0f;
			float behind = -Vector3.Dot(flat, fwd);
			if (!holding)
			{
				// a back swing: the tip swung back fast (in the last 0.4 s) and is now behind your head, not hanging
				// down - just tilting the rod back doesn't start a cast
				if (backFor > Deliberate)
				{
					backSwingAt = now;
				}
				bool cocked = state == FishingRod.BobberState.None && behind > 0.05f && tip.y > -0.2f && now - backSwingAt < 0.4f && !HeldItem.PlayerBusy();
				if (cocked)
				{
					holding = true;
					holdStart = now;
					Controls.Haptic(c == rig.MainHand ? Hand.Main : Hand.Off, 0.3f, 0.08f);
					if (logs++ < 40)
					{
						Plugin.L.LogInfo("Cast: back swing - holding cast (the circle moves out)");
					}
				}
				return;
			}
			// fling forward (the tip coming forward fast, over or past your head): cast. The game cancels a cast let
			// go too soon, so a fling before that is kept until the game is ready.
			float minHold = 0.5f;
			try
			{
				minHold = Mathf.Max(minHold, rod._minimumTimeToCast + 0.1f);
			}
			catch
			{
			}
			if (fwdFor > Deliberate && behind < 0.15f)
			{
				flung = true;
				flingSpeed = vForward;
			}
			if (flung && now - holdStart >= minHold)
			{
				Controls.Haptic(c == rig.MainHand ? Hand.Main : Hand.Off, 0.8f, 0.12f);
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
		// only while a fish bites (the prompt), once per bite: a press at any other time - waiting for the bite, or
		// between the reeling rounds - makes the game lose the fish
		if (!bite)
		{
			biteAnswered = false;
		}
		else if (!wasBite)
		{
			HapticCues.FishBite();
			// cranking counts from the moment the fish bites
			ToolReel.Mark();
		}
		wasBite = bite;
		bool pull = now > yankReady && now - castAt > 1f && pullFor > Deliberate;
		// cranked the reel a full ReelCrankDegrees with nothing biting: reel the line in, like the button
		if (state != FishingRod.BobberState.WaitingForBite)
		{
			hooked = false;
		}
		else if (bite)
		{
			hooked = true;
		}
		// also with a fish on: a crank outside the bite's zone presses like a mistimed button (the fish gets away),
		// so the cranks have to be timed to the zone
		bool cancelWindow = !bite && state == FishingRod.BobberState.WaitingForBite && now - answeredAt > 1f && now - castAt > 1f && now > yankReady && ToolReel.Held;
		if (!cancelWindow)
		{
			crankFrom = ToolReel.Cranked;
			if (bite || !ToolReel.Held)
			{
				crankWhy = ToolReel.Cranked;
			}
			else if (Mathf.Abs(ToolReel.Cranked - crankWhy) >= Plugin.ReelCrankDegrees.Value)
			{
				crankWhy = ToolReel.Cranked;
				if (logs++ < 60)
				{
					Plugin.L.LogInfo("Cast: reel cranked with no bite, not reeled in: line " + state + ((now - answeredAt <= 1f) ? ", a bite was just answered" : "") + ((now - castAt <= 1f) ? ", just cast" : "") + ((now <= yankReady) ? ", just pressed" : ""));
				}
			}
		}
		else if (Mathf.Abs(ToolReel.Cranked - crankFrom) >= Plugin.ReelCrankDegrees.Value)
		{
			crankFrom = ToolReel.Cranked;
			yankReady = now + 0.5f;
			ToolSwing.PressUse();
			Controls.Haptic(c == rig.MainHand ? Hand.Main : Hand.Off, 0.5f, 0.1f);
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Cast: reel cranked with no bite - press (" + (hooked ? "outside the zone: the fish gets away" : "reel in / cancel") + ")");
			}
			return;
		}
		if (!bite && pull && state == FishingRod.BobberState.WaitingForBite && now - answeredAt > 1f)
		{
			// pulled up with no fish on the hook: reel the line in (the button does the same)
			yankReady = now + 0.5f;
			ToolSwing.PressUse();
			Controls.Haptic(c == rig.MainHand ? Hand.Main : Hand.Off, 0.5f, 0.1f);
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Cast: pulled up with no bite at " + speed.ToString("0.0") + " m/s - reel in (cancel)");
			}
			return;
		}
		if (bite && !biteAnswered && ToolReel.Held && ToolReel.SinceMark >= Plugin.ReelCrankDegrees.Value)
		{
			yankReady = now + 0.3f;
			biteAnswered = true;
			answeredAt = now;
			ToolSwing.PressUse();
			Controls.Haptic(c == rig.MainHand ? Hand.Main : Hand.Off, 0.9f, 0.1f);
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Cast: reel cranked " + ToolReel.SinceMark.ToString("0") + " deg (" + (reeling ? "reeling round" : "fish bit") + ") - press");
			}
			return;
		}
		if (bite && !biteAnswered && pull)
		{
			yankReady = now + 0.3f;
			biteAnswered = true;
			answeredAt = now;
			ToolSwing.PressUse();
			Controls.Haptic(c == rig.MainHand ? Hand.Main : Hand.Off, 0.9f, 0.1f);
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Cast: yank at " + speed.ToString("0.0") + " m/s (" + (reeling ? "reeling round" : "fish bit") + ") - press");
			}
		}
	}
}
