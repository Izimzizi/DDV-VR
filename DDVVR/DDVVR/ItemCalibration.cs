using UnityEngine;

namespace DDVVR;

// Held item calibration: started from the VR settings menu while the character holds an item.
//   other hand's grip (hold) = grab the item and move / turn it freely
//   A = save (this item's entry in [Hands] HeldItemOffsets) and leave
//   B = back to the default placement (keeps adjusting)
//   right stick click = cancel (nothing saved)
// The game gets no input while it is on, like the hand adjust mode.
internal static class ItemCalibration
{
	public static bool Active;

	public static bool WaitRelease;

	private static bool wantStart;

	private static string key = "";

	private static float[] original;

	private static float[] current;

	private static bool grabbing;

	private static Vector3 relP;

	private static Quaternion relR;

	public static void Start()
	{
		wantStart = true;
	}

	// The placement used while calibrating (null = not calibrating).
	public static float[] Override => Active ? current : null;

	public static void Tick()
	{
		if (WaitRelease && !VRInput.IsPressed(VRControl.MainPrimary) && !VRInput.IsPressed(VRControl.MainSecondary) && !VRInput.IsPressed(VRControl.MainStickClick))
		{
			WaitRelease = false;
		}
		if (wantStart)
		{
			wantStart = false;
			Begin();
		}
		if (!Active)
		{
			return;
		}
		VRRig rig = VRRig.I;
		if (rig == null || !rig.TrackingValid || !HeldItem.Active || HeldItem.CurrentItem != key)
		{
			Plugin.L.LogInfo("Item calibration: stopped (the item is no longer in your hand) - nothing saved");
			Finish();
			return;
		}
		if (VRInput.WasPressed(VRControl.MainPrimary))
		{
			HeldItem.SetOffsets(key, current);
			Plugin.L.LogInfo("Item calibration: saved " + key + " = " + Format(current));
			VRInput.Haptic(mainHand: true, 0.8f, 0.2f);
			Finish();
			return;
		}
		if (VRInput.WasPressed(VRControl.MainStickClick))
		{
			Plugin.L.LogInfo("Item calibration: cancelled - " + key + " unchanged");
			VRInput.Haptic(mainHand: true, 0.3f, 0.05f);
			Finish();
			return;
		}
		if (VRInput.WasPressed(VRControl.MainSecondary))
		{
			current = HeldItem.Defaults();
			grabbing = false;
			VRInput.Haptic(mainHand: true, 0.5f, 0.1f);
		}
		Grab(rig.MainHand, rig.OffHand, VRInput.IsPressed(VRControl.OffGrip));
	}

	private static void Begin()
	{
		VRRig rig = VRRig.I;
		string item = HeldItem.CurrentItem;
		if (rig == null || !rig.TrackingValid || !HeldItem.Active || item.Length == 0)
		{
			Plugin.L.LogInfo("Item calibration: hold an item in first person first");
			VRInput.Haptic(mainHand: true, 0.3f, 0.3f);
			return;
		}
		key = item;
		original = (float[])HeldItem.Current().Clone();
		current = (float[])original.Clone();
		grabbing = false;
		Active = true;
		VRInput.Haptic(mainHand: true, 0.8f, 0.15f);
		VRInput.Haptic(mainHand: false, 0.8f, 0.15f);
		Plugin.L.LogInfo("Item calibration ON for " + key + ": other hand's grip = grab and move it, A = save, B = default, right stick click = cancel");
	}

	private static void Finish()
	{
		Active = false;
		WaitRelease = true;
		grabbing = false;
	}

	// The item hangs on the character's hand bone, which sits at controller * offset. Grabbing moves that
	// pose with the other hand; the new offset is read back relative to the holding controller.
	private static void Grab(Transform holder, Transform grabber, bool grip)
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
			VRInput.Haptic(mainHand: false, 0.4f, 0.05f);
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

	private static string Format(float[] o) => string.Join(",", System.Array.ConvertAll(o, f => f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
}
