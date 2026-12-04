using UnityEngine;

namespace DDVVR;

/// <summary>
/// The diorama view (replaces the old Normal view): the valley as a model on a table in front of you, centred on
/// your character, who you steer with the move stick as usual.
///  - one grip held: drag the valley (it stays where you leave it, relative to the character);
///  - both grips: pull apart / push together to zoom, twist to turn it;
///  - right stick: left / right turns the table in steps, up / down zooms;
///  - re-centre (hold both stick clicks, or the settings menu) puts the character back in the middle at the
///    starting size.
/// VRRig scales the rig by Scale (real 1 m = Scale game metres) and puts the table point of your room on Pivot.
/// </summary>
internal static class Diorama
{
	/// <summary>Game metres per real metre.</summary>
	public static float Scale { get; private set; } = 20f;

	private static Vector3 pan;
	private static float yaw;
	private static bool started;
	private static bool wasOn;
	private static readonly bool[] gripWas = new bool[2];
	private static Vector3 prevLeft, prevRight;
	private static float prevDist, prevAngle;
	private static bool turnHeld;

	public const float MinScale = 4f, MaxScale = 80f;

	/// <summary>The world point at the middle of the table.</summary>
	public static Vector3 Pivot
	{
		get
		{
			Transform p = Game.PlayerT;
			return (p != null ? p.position : Vector3.zero) + pan;
		}
	}

	/// <summary>Back to the character in the middle at the starting size, turned the way the game's camera looks.</summary>
	public static void Reset()
	{
		pan = Vector3.zero;
		started = false;
	}

	/// <summary>Once a frame (VRRig.Update).</summary>
	public static void Tick(VRRig rig)
	{
		bool on = Game.DioramaView;
		if (on != wasOn)
		{
			wasOn = on;
			if (on)
			{
				// back from a conversation / cutscene the table is as you left it
				rig.RootYaw = yaw;
				Plugin.L.LogInfo("Diorama view: 1:" + Scale.ToString("0") + ", " + Plugin.DioramaTableDistance.Value.ToString("0.##") + " m in front, " + Plugin.DioramaTableHeight.Value.ToString("0.##") + " m below your eyes");
			}
		}
		if (!on || !rig.TrackingValid)
		{
			gripWas[0] = gripWas[1] = false;
			return;
		}
		if (!started)
		{
			// first time (or after a re-centre): turned the way the game's camera looks
			started = true;
			Scale = Mathf.Clamp(Plugin.DioramaScale.Value, MinScale, MaxScale);
			if (Game.HasGameYaw)
			{
				rig.RootYaw = Game.GameYaw;
			}
		}
		bool free = !Game.MenuContext && !SettingsMenu.Open && !HandHud.WheelOpen && !ItemCalibration.Active;
		bool l = free && Controls.Held(Plugin.LeftHanded.Value ? Hand.Main : Hand.Off, Btn.Grip);
		bool r = free && Controls.Held(Plugin.LeftHanded.Value ? Hand.Off : Hand.Main, Btn.Grip);
		// hand positions in the room (the rig's tracking space, unscaled)
		Vector3 lp = rig.LeftHand.localPosition;
		Vector3 rp = rig.RightHand.localPosition;
		Vector3 between = rp - lp;
		float dist = new Vector2(between.x, between.z).magnitude;
		float angle = Mathf.Atan2(between.x, between.z) * Mathf.Rad2Deg;
		if (l && r)
		{
			if (gripWas[0] && gripWas[1] && prevDist > 0.05f && dist > 0.05f)
			{
				Scale = Mathf.Clamp(Scale * prevDist / dist, MinScale, MaxScale);
				rig.RootYaw -= Mathf.DeltaAngle(prevAngle, angle);
			}
		}
		else if (l || r)
		{
			Vector3 now = l ? lp : rp;
			Vector3 prev = l ? prevLeft : prevRight;
			if (l ? gripWas[0] : gripWas[1])
			{
				// the valley follows the hand: the room movement turned into game metres
				Vector3 d = rig.Root.rotation * (rig.Holder.localRotation * (now - prev)) * Scale;
				d.y = 0f;
				pan -= d;
			}
		}
		if ((l && !gripWas[0]) || (r && !gripWas[1]))
		{
			Controls.Haptic(l && !gripWas[0] ? Hand.Off : Hand.Main, 0.25f, 0.03f);
		}
		gripWas[0] = l;
		gripWas[1] = r;
		prevLeft = lp;
		prevRight = rp;
		prevDist = dist;
		prevAngle = angle;
		if (!free)
		{
			yaw = rig.RootYaw;
			return;
		}
		// right stick: turn in steps, zoom
		Vector2 s = Controls.Stick(Hand.Main);
		if (Mathf.Abs(s.x) > 0.7f && !turnHeld)
		{
			turnHeld = true;
			rig.RootYaw += Mathf.Sign(s.x) * Plugin.SnapTurnAngle.Value;
		}
		else if (Mathf.Abs(s.x) < 0.3f)
		{
			turnHeld = false;
		}
		if (Mathf.Abs(s.y) > 0.2f && Mathf.Abs(s.y) > Mathf.Abs(s.x))
		{
			Scale = Mathf.Clamp(Scale * Mathf.Exp(-s.y * 1.2f * Time.unscaledDeltaTime), MinScale, MaxScale);
		}
		yaw = rig.RootYaw;
	}
}
