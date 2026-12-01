using System;
using UnityEngine;

namespace DDVVR;

// Physical use of the watering can ([Hands] PhysicalPour, first person): tilt the can so its spout is below the
// middle of the can and it waters, like pressing the use-tool button, aimed at the ground under the spout (the
// character turns there, and steps closer for a far spot). Keep it tilted to keep watering. The button keeps
// working, aimed under the spout too. Not instant yet: the game still plays its watering animation first.
// (Patching the game's animation event dispatcher - WaitForEvent / DispatchAnimationEvent - to give its event
// early broke equipping tools and then crashed the game: don't.)
internal static class ToolPour
{
	private static bool ready;

	private static Transform controller;

	// the spout (the can's water emitter) and the middle of the can, as a point on one of the held objects
	private static Transform spout;

	private static Transform bodyObj;

	private static Vector3 bodyMid;

	private static float nextFind;

	private static string lastItem = "";

	private static int grabVersion = -1;

	private static float tiltedFor;

	private static float nextPour;

	private static int logs;

	private static bool Can()
	{
		string n = HeldItem.CurrentItem.ToLowerInvariant();
		return n.Contains("watering");
	}

	// Update: a watering can in hand, and where its spout and middle are (found again when it changes).
	public static void Tick()
	{
		ready = false;
		VRRig rig = VRRig.I;
		if (rig == null || !rig.TrackingValid || !HeldItem.Active || !Game.Driving || !Game.FirstPerson || SettingsMenu.Open || ItemCalibration.Active || Game.PlayerT == null || !Can())
		{
			tiltedFor = 0f;
			return;
		}
		Transform c = HeldItem.ToolController;
		if (c == null)
		{
			tiltedFor = 0f;
			return;
		}
		float now = Time.unscaledTime;
		if (HeldItem.CurrentItem != lastItem || HeldItem.GrabVersion != grabVersion || now > nextFind || spout == null || spout.WasCollected || bodyObj == null || bodyObj.WasCollected)
		{
			lastItem = HeldItem.CurrentItem;
			grabVersion = HeldItem.GrabVersion;
			nextFind = now + 2f;
			spout = HeldItem.FindHeld("spout");
			bodyObj = null;
			if (HeldItem.ToolEnds(out Transform obj, out Vector3 a, out Vector3 b))
			{
				bodyObj = obj;
				bodyMid = (a + b) * 0.5f;
			}
			if (logs++ < 10)
			{
				Plugin.L.LogInfo("Pour: " + lastItem + (spout != null ? ", spout " + Util.Path(spout) : ", no spout found") + (bodyObj != null ? ", can " + bodyObj.name : ""));
			}
		}
		if (spout == null || bodyObj == null)
		{
			return;
		}
		ready = true;
		controller = c;
	}

	// After the can has been placed on the controller this frame.
	public static void Placed()
	{
		if (!ready || spout == null || spout.WasCollected || bodyObj == null || bodyObj.WasCollected)
		{
			return;
		}
		try
		{
			Vector3 s = spout.position;
			Vector3 mid = bodyObj.TransformPoint(bodyMid);
			float ground = ToolSwing.GroundAt(s);
			Vector3 at = new Vector3(s.x, ground, s.z);
			// the button waters under the spout too
			if (Plugin.AimWithTool.Value)
			{
				ToolSwing.SetAim(at);
			}
			if (!Plugin.PhysicalPour.Value)
			{
				tiltedFor = 0f;
				return;
			}
			// tilted: the spout is clearly below the middle of the can
			float drop = mid.y - s.y;
			float dt = Time.unscaledDeltaTime;
			if (drop > 0.03f)
			{
				tiltedFor += dt;
			}
			else
			{
				tiltedFor = 0f;
			}
			float now = Time.unscaledTime;
			if (tiltedFor > 0.12f && now > nextPour && !HeldItem.PlayerBusy())
			{
				nextPour = now + 0.6f;
				ToolSwing.PhysicalUse(at, controller);
				if (logs++ < 40)
				{
					Plugin.L.LogInfo("Pour: can tilted (spout " + drop.ToString("0.00") + " m below its middle) - water");
				}
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 40)
			{
				Plugin.L.LogWarning("Pour: " + ex.Message);
			}
		}
	}
}
