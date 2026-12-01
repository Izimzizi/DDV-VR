using UnityEngine;

namespace DDVVR;

// Physical use, step 1: swing the pickaxe or shovel to use it ([Hands] PhysicalSwing). The tool head's speed is
// measured relative to your head (so walking or turning doesn't count): a fast enough downward swing presses
// the game's "use tool" (pad X) once - the game then picks the target and plays the hit as with the button.
// The button keeps working as before.
internal static class ToolSwing
{
	private static float injectUntil;

	private static float cooldownUntil;

	private static bool armed = true;

	private static bool havePrev;

	private static Vector3 prevTip;

	private static Transform lastController;

	private static Vector3? headLocal;

	private static float nextHead;

	private static int logs;

	// pad X (the game's "use tool") is held down for this frame
	public static bool InjectX => Time.unscaledTime < injectUntil;

	private static bool SwingTool(out bool pickaxe)
	{
		string n = HeldItem.CurrentItem.ToLowerInvariant();
		pickaxe = n.Contains("pickaxe");
		return pickaxe || n.Contains("shovel");
	}

	public static void Tick()
	{
		VRRig rig = VRRig.I;
		if (!Plugin.PhysicalSwing.Value || rig == null || !rig.TrackingValid || !HeldItem.Active || !Game.Driving || SettingsMenu.Open || ItemCalibration.Active || !SwingTool(out bool pickaxe))
		{
			havePrev = false;
			return;
		}
		Transform c = HeldItem.ToolController;
		if (c == null)
		{
			havePrev = false;
			return;
		}
		float now = Time.unscaledTime;
		// where the tool head is, in the controller's space (found again when you grab it differently)
		if (c != lastController || HeldItem.GrabVersion != grabVersion || now > nextHead)
		{
			lastController = c;
			grabVersion = HeldItem.GrabVersion;
			nextHead = now + 1f;
			// null = nothing drawn in the hand (the tool was put away)
			headLocal = HeldItem.ToolHeadLocal(c);
			// a new head estimate is not a movement
			havePrev = false;
		}
		if (!headLocal.HasValue)
		{
			return;
		}
		Transform head = rig.Head;
		Quaternion toRoot = Quaternion.Inverse(rig.Root.rotation);
		Vector3 tip = toRoot * (c.position + c.rotation * headLocal.Value - head.position);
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
		if (!armed)
		{
			// ready again once the swing has slowed down and the game has had time for the hit
			if (speed < 1f && now > cooldownUntil)
			{
				armed = true;
			}
			return;
		}
		if (speed > Plugin.SwingSpeed.Value && v.y < -0.5f * speed)
		{
			armed = false;
			injectUntil = now + 0.12f;
			cooldownUntil = now + (pickaxe ? 1.1f : 0.8f);
			VRInput.Haptic(c == rig.MainHand, 0.9f, 0.12f);
			if (logs++ < 20)
			{
				Plugin.L.LogInfo("Swing: " + HeldItem.CurrentItem + " at " + speed.ToString("0.0") + " m/s - use");
			}
		}
	}

	private static int grabVersion = -1;
}
