using UnityEngine;

namespace DreamlightVR;

// The point that touches things (the flat menus: FingerTouch; the backpack's items and buttons): the tip of the
// index finger of the hand we draw on that controller (FullBody.IndexTip), so it follows your finger (pointing,
// curling). With no drawn hand (third person, the diorama, cutscenes) it is the [UI] FingerTip offset from the
// controller. Which one is in use is logged when it changes, with the tip's place in the controller's own axes
// (real metres).
internal static class FingerPoint
{
	private static readonly string[] lastSource = { null, null };

	/// <summary>The fingertip of that hand, in the world.</summary>
	public static Vector3 Of(Hand h)
	{
		VRRig rig = VRRig.I;
		Transform aim = h == Hand.Main ? rig.MainAim : rig.OffAim;
		Transform ctl = h == Hand.Main ? rig.MainHand : rig.OffHand;
		Vector3 tip = default;
		string why = "no controller";
		bool drawn = ctl != null && FullBody.IndexTip(ctl.position, out tip, out why);
		if (!drawn)
		{
			tip = aim.TransformPoint(Plugin.Vec(Plugin.FingerTip.Value));
		}
		int i = (int)h;
		string source = drawn ? "drawn" : why;
		if (lastSource[i] != source)
		{
			lastSource[i] = source;
			// (the aim's scale is the view's scale, so its local space is real metres)
			Plugin.L.LogInfo("Fingertip (" + h + " hand): " + (drawn ? "the drawn index finger's tip" : "[UI] FingerTip (" + why + ")")
				+ ", " + aim.InverseTransformPoint(tip).ToString("F3") + " m from the controller (x right, y up, z forward)"
				+ (drawn ? "; " + FullBody.DescribeFingers(ctl.position, aim) : ""));
		}
		return tip;
	}
}
