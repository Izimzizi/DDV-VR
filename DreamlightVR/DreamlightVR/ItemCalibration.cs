using UnityEngine;

namespace DreamlightVR;

// Calibration, started from the VR settings menu:
//  - "Calibrate this item" (holding an item in first person): the other hand's grip grabs the
//    item and moves / turns it freely; saved to that item's entry in [Hands] HeldItemOffsets.
//  - "Calibrate left / right hand" (the character's hands): the other controller's grip grabs the character's hand on
//    that controller; saved to that hand / controller pair in [Hands] HandOffsets.
//  - "Adjust tool in hand" (a tool held in the fist with character hands): the other controller's grip grabs the
//    tool and turns / moves it in the hand; saved per tool and handle part in [Hands] ToolGrips.
//   A = save and leave, B = back to the default (keeps adjusting), right stick click = cancel (nothing saved).
// The game gets no input while it is on, like the hand adjust mode.
internal static class ItemCalibration
{
	private enum Mode
	{
		None,
		Item,
		LeftHand,
		RightHand,
		Tool
	}

	public static bool Active;

	public static bool HoldUntilRelease;

	private static Mode wantStart;

	private static Mode mode;

	private static string key = "";

	private static float[] current;

	private static bool grabbing;

	private static Vector3 relP;

	private static Quaternion relR;

	public static void Start()
	{
		wantStart = Mode.Item;
	}

	public static void StartTool()
	{
		wantStart = Mode.Tool;
	}

	public static void StartHand(bool leftController)
	{
		wantStart = leftController ? Mode.LeftHand : Mode.RightHand;
	}

	private static bool HandMode => mode == Mode.LeftHand || mode == Mode.RightHand;

	// The placement used while calibrating (null = not calibrating that one).
	public static float[] Override => (Active && mode == Mode.Item) ? current : null;

	public static float[] HandOverride(string handKey) => (Active && HandMode && handKey == key) ? current : null;

	public static float[] ToolOverride(string toolKey) => (Active && mode == Mode.Tool && toolKey == key) ? current : null;

	public static void Tick()
	{
		if (HoldUntilRelease && !Controls.Held(Hand.Main, Btn.Primary) && !Controls.Held(Hand.Main, Btn.Secondary) && !Controls.Held(Hand.Main, Btn.StickClick))
		{
			HoldUntilRelease = false;
		}
		if (wantStart != Mode.None)
		{
			Mode m = wantStart;
			wantStart = Mode.None;
			Begin(m);
		}
		if (!Active)
		{
			return;
		}
		VRRig rig = VRRig.I;
		bool still;
		if (mode == Mode.Tool)
		{
			still = HeldItem.ToolGripKey == key && HeldItem.ToolController != null;
		}
		else if (HandMode)
		{
			Transform bone = HeldItem.BoneOn(mode == Mode.LeftHand);
			still = FullBody.HandsOn && bone != null && HeldItem.HandKey(bone) == key;
		}
		else
		{
			still = HeldItem.Active && !FullBody.HandsOn && HeldItem.HeldName == key;
		}
		if (rig == null || !rig.TrackingValid || !still)
		{
			Plugin.L.LogInfo("Calibration: stopped (" + key + " is gone) - nothing saved");
			Finish();
			return;
		}
		if (Controls.Pressed(Hand.Main, Btn.Primary))
		{
			if (mode == Mode.Tool)
			{
				HeldItem.SetToolGrip(key, current);
			}
			else if (HandMode)
			{
				HeldItem.SetHandOffset(key, current);
			}
			else
			{
				HeldItem.SetOffsets(key, current);
			}
			Plugin.L.LogInfo("Calibration: saved " + key + " = " + Format(current));
			Controls.Haptic(Hand.Main, 0.8f, 0.2f);
			Finish();
			return;
		}
		if (Controls.Pressed(Hand.Main, Btn.StickClick))
		{
			Plugin.L.LogInfo("Calibration: cancelled - " + key + " unchanged");
			Controls.Haptic(Hand.Main, 0.3f, 0.05f);
			Finish();
			return;
		}
		if (Controls.Pressed(Hand.Main, Btn.Secondary))
		{
			current = mode == Mode.Tool ? new float[6] : HandMode ? HeldItem.DefaultHandOffset(key) : HeldItem.Defaults();
			grabbing = false;
			Controls.Haptic(Hand.Main, 0.5f, 0.1f);
		}
		if (mode == Mode.Tool)
		{
			Transform toolHand = HeldItem.ToolController;
			Transform other = (toolHand == rig.LeftHand) ? rig.RightHand : rig.LeftHand;
			bool otherMain = other == rig.MainHand;
			GrabTool(other, Controls.Held(otherMain ? Hand.Main : Hand.Off, Btn.Grip), otherMain);
			return;
		}
		Transform holder = HandMode ? ((mode == Mode.LeftHand) ? rig.LeftHand : rig.RightHand) : rig.MainHand;
		Transform grabber = (holder == rig.LeftHand) ? rig.RightHand : rig.LeftHand;
		bool grabberMain = grabber == rig.MainHand;
		Grab(holder, grabber, Controls.Held(grabberMain ? Hand.Main : Hand.Off, Btn.Grip), grabberMain);
	}

	private static void Begin(Mode m)
	{
		VRRig rig = VRRig.I;
		if (rig == null || !rig.TrackingValid)
		{
			return;
		}
		if (m == Mode.Tool)
		{
			string k = HeldItem.ToolGripKey;
			if (k == null)
			{
				Plugin.L.LogInfo("Calibration: take a tool in your hand first (character hands, tools float - grip to take)");
				Controls.Haptic(Hand.Main, 0.3f, 0.3f);
				return;
			}
			key = k;
			current = (float[])HeldItem.ToolGrip(key).Clone();
		}
		else if (m == Mode.Item)
		{
			if (FullBody.HandsOn)
			{
				Plugin.L.LogInfo("Calibration: with the character's own hands the item sits where the game puts it - calibrate the hands instead");
				Controls.Haptic(Hand.Main, 0.3f, 0.3f);
				return;
			}
			if (!HeldItem.Active || HeldItem.HeldName.Length == 0)
			{
				Plugin.L.LogInfo("Calibration: hold an item in first person first");
				Controls.Haptic(Hand.Main, 0.3f, 0.3f);
				return;
			}
			key = HeldItem.HeldName;
			current = (float[])HeldItem.OffsetNow().Clone();
		}
		else
		{
			Transform bone = FullBody.HandsOn ? HeldItem.BoneOn(m == Mode.LeftHand) : null;
			if (bone == null)
			{
				Plugin.L.LogInfo("Calibration: switch on \"Character's own hands\" in first person first");
				Controls.Haptic(Hand.Main, 0.3f, 0.3f);
				return;
			}
			key = HeldItem.HandKey(bone);
			current = (float[])HeldItem.HandOffset(bone).Clone();
		}
		mode = m;
		grabbing = false;
		Active = true;
		Controls.Haptic(Hand.Main, 0.8f, 0.15f);
		Controls.Haptic(Hand.Off, 0.8f, 0.15f);
		Plugin.L.LogInfo("Calibration ON for " + key + ": other grip = grab and move it, A = save, B = default, right stick click = cancel");
	}

	private static void Finish()
	{
		Active = false;
		HoldUntilRelease = true;
		grabbing = false;
		mode = Mode.None;
	}

	// The hand bone sits at holder controller * offset. Grabbing moves that pose with the other controller;
	// the new offset is read back relative to the holder.
	private static void Grab(Transform holder, Transform grabber, bool grip, bool grabberMain)
	{
		if (holder == null || grabber == null)
		{
			return;
		}
		Vector3 p = holder.position + holder.rotation * new Vector3(current[0], current[1], current[2]);
		Quaternion r = holder.rotation * Quaternion.Euler(current[3], current[4], current[5]);
		if (grip && !grabbing)
		{
			grabbing = true;
			relP = Quaternion.Inverse(grabber.rotation) * (p - grabber.position);
			relR = Quaternion.Inverse(grabber.rotation) * r;
			Controls.Haptic(grabberMain ? Hand.Main : Hand.Off, 0.4f, 0.05f);
		}
		else if (!grip)
		{
			grabbing = false;
		}
		if (!grabbing)
		{
			return;
		}
		Vector3 np = grabber.position + grabber.rotation * relP;
		Quaternion nr = grabber.rotation * relR;
		Vector3 v = Quaternion.Inverse(holder.rotation) * (np - holder.position);
		Vector3 e = (Quaternion.Inverse(holder.rotation) * nr).eulerAngles;
		current[0] = v.x;
		current[1] = v.y;
		current[2] = v.z;
		current[3] = Signed(e.x);
		current[4] = Signed(e.y);
		current[5] = Signed(e.z);
	}

	// The tool's pose (as the pose of the hand holding it) moves with the grabbing controller; the adjustment is read
	// back against the hand it is placed on.
	private static void GrabTool(Transform grabber, bool grip, bool grabberMain)
	{
		if (grabber == null)
		{
			return;
		}
		HeldItem.ToolGripWorld(current, out Vector3 p, out Quaternion r);
		if (grip && !grabbing)
		{
			grabbing = true;
			relP = Quaternion.Inverse(grabber.rotation) * (p - grabber.position);
			relR = Quaternion.Inverse(grabber.rotation) * r;
			Controls.Haptic(grabberMain ? Hand.Main : Hand.Off, 0.4f, 0.05f);
		}
		else if (!grip)
		{
			grabbing = false;
		}
		if (grabbing)
		{
			current = HeldItem.ToolGripFrom(grabber.position + grabber.rotation * relP, grabber.rotation * relR);
		}
	}

	private static float Signed(float a) => (a > 180f) ? (a - 360f) : a;

	private static string Format(float[] o) => string.Join(",", System.Array.ConvertAll(o, f => f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
}
