using System.Globalization;
using UnityEngine;

namespace DDVVR;

// Calibration, started from the VR settings menu:
//  - "Calibrate this item" (holding an item in first person): the other hand's grip grabs the item and moves /
//    turns it freely; saved to that item's entry in [Hands] HeldItemOffsets.
//  - "Calibrate left hand" (CharacterHands test): the right grip grabs the character's left hand; saved to
//    [Hands] OffHandOffset.
//   A = save and leave, B = back to the default (keeps adjusting), right stick click = cancel (nothing saved).
// The game gets no input while it is on, like the hand adjust mode.
internal static class ItemCalibration
{
	public static bool Active;

	public static bool WaitRelease;

	private static int wantStart;

	private static bool offHandMode;

	private static string key = "";

	private static float[] current;

	private static bool grabbing;

	private static Vector3 relP;

	private static Quaternion relR;

	public static void Start()
	{
		wantStart = 1;
	}

	public static void StartOffHand()
	{
		wantStart = 2;
	}

	// The placement used while calibrating (null = not calibrating that one).
	public static float[] Override => (Active && !offHandMode) ? current : null;

	public static float[] OffOverride => (Active && offHandMode) ? current : null;

	public static void Tick()
	{
		if (WaitRelease && !VRInput.IsPressed(VRControl.MainPrimary) && !VRInput.IsPressed(VRControl.MainSecondary) && !VRInput.IsPressed(VRControl.MainStickClick))
		{
			WaitRelease = false;
		}
		if (wantStart != 0)
		{
			bool off = wantStart == 2;
			wantStart = 0;
			Begin(off);
		}
		if (!Active)
		{
			return;
		}
		VRRig rig = VRRig.I;
		bool still = offHandMode ? CharacterHands.On : (HeldItem.Active && HeldItem.CurrentItem == key);
		if (rig == null || !rig.TrackingValid || !still)
		{
			Plugin.L.LogInfo("Calibration: stopped (" + key + " is gone) - nothing saved");
			Finish();
			return;
		}
		if (VRInput.WasPressed(VRControl.MainPrimary))
		{
			if (offHandMode)
			{
				Plugin.OffHandOffset.Value = Format(current);
			}
			else
			{
				HeldItem.SetOffsets(key, current);
			}
			Plugin.L.LogInfo("Calibration: saved " + key + " = " + Format(current));
			VRInput.Haptic(mainHand: true, 0.8f, 0.2f);
			Finish();
			return;
		}
		if (VRInput.WasPressed(VRControl.MainStickClick))
		{
			Plugin.L.LogInfo("Calibration: cancelled - " + key + " unchanged");
			VRInput.Haptic(mainHand: true, 0.3f, 0.05f);
			Finish();
			return;
		}
		if (VRInput.WasPressed(VRControl.MainSecondary))
		{
			current = offHandMode ? Parse((string)Plugin.OffHandOffset.DefaultValue) : HeldItem.Defaults();
			grabbing = false;
			VRInput.Haptic(mainHand: true, 0.5f, 0.1f);
		}
		if (offHandMode)
		{
			Grab(rig.OffHand, rig.MainHand, VRInput.IsPressed(VRControl.MainGrip), mainGrabs: true);
		}
		else
		{
			Grab(rig.MainHand, rig.OffHand, VRInput.IsPressed(VRControl.OffGrip), mainGrabs: false);
		}
	}

	private static void Begin(bool off)
	{
		VRRig rig = VRRig.I;
		if (rig == null || !rig.TrackingValid)
		{
			return;
		}
		if (off)
		{
			if (!CharacterHands.On || HeldItem.OtherHandBone == null)
			{
				Plugin.L.LogInfo("Calibration: switch on \"Character's own hands\" in first person first");
				VRInput.Haptic(mainHand: true, 0.3f, 0.3f);
				return;
			}
			key = "left hand";
			current = (float[])HeldItem.OffHandOffsets().Clone();
		}
		else
		{
			if (!HeldItem.Active || HeldItem.CurrentItem.Length == 0)
			{
				Plugin.L.LogInfo("Calibration: hold an item in first person first");
				VRInput.Haptic(mainHand: true, 0.3f, 0.3f);
				return;
			}
			key = HeldItem.CurrentItem;
			current = (float[])HeldItem.Current().Clone();
		}
		offHandMode = off;
		grabbing = false;
		Active = true;
		VRInput.Haptic(mainHand: true, 0.8f, 0.15f);
		VRInput.Haptic(mainHand: false, 0.8f, 0.15f);
		Plugin.L.LogInfo("Calibration ON for " + key + ": " + (off ? "right" : "left") + " grip = grab and move it, A = save, B = default, right stick click = cancel");
	}

	private static void Finish()
	{
		Active = false;
		WaitRelease = true;
		grabbing = false;
	}

	// The hand bone sits at holder controller * offset. Grabbing moves that pose with the other controller;
	// the new offset is read back relative to the holder.
	private static void Grab(Transform holder, Transform grabber, bool grip, bool mainGrabs)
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
			VRInput.Haptic(mainGrabs, 0.4f, 0.05f);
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

	private static float Signed(float a) => (a > 180f) ? (a - 360f) : a;

	private static float[] Parse(string s)
	{
		float[] o = new float[6];
		string[] parts = (s ?? "").Split(',');
		for (int i = 0; i < 6 && i < parts.Length; i++)
		{
			float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out o[i]);
		}
		return o;
	}

	private static string Format(float[] o) => string.Join(",", System.Array.ConvertAll(o, f => f.ToString("0.###", CultureInfo.InvariantCulture)));
}
