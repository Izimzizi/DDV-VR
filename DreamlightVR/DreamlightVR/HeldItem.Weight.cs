using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// A grabbed tool's weight ([Hands] ToolWeight), held in one hand, and the floating tool's magic sway.
///  - The watering can dangles: it turns freely round the handle line through the fist (the hand stays on the handle
///    with its own wrist roll), its centre of mass a weight hanging below the handle - a damped pendulum, the same
///    Verlet weight-on-a-rod as the backpack (UI thread: Backpack.Hang): the weight's last move times a damping
///    factor, plus gravity, then put back at its distance from the handle. Swinging your hand swings it.
///  - The other tools feel heavy but don't tip: a stiff spring-damper on the tool's turn round the fist, pulled by
///    gravity on its centre of mass: it lags your hand a little on quick moves and droops a few degrees, capped.
///  - Held in both hands the tool is pinned between them: no dangle or droop. The effect eases in and out as the
///    number of hands changes.
/// </summary>
internal static partial class HeldItem
{
	// the can's pendulum: the weight's move kept per 1/90 s (the backpack's 0.9 a frame at 90 fps: settles in ~1-2 s)
	private const float DangleDamping = 0.9f;
	// how far it may swing round the handle either way (degrees; it can't spin round)
	private const float DangleMax = 70f;
	// no dangle when the centre of mass is this near the handle line (metres): gravity has no lever
	private const float DangleMinLever = 0.02f;

	// The spring for the other tools, per unit of the tool's mass: a stiffness round the fist (K, N m/rad per kg,
	// divided by the tool's weight setting) and the tool's inertia round it taken as its centre of mass's lever squared
	// plus a spread (R0^2, m^2: the tool isn't a point). Gravity pulls the centre of mass; the damping is on the turn
	// relative to your hand's (no drag while you turn steadily), ZETA a little under critical so a quick move
	// overshoots a touch and springs back.
	// Resting droop at weight 1 (what 3 was before), held level: g r / K = 9.81 r / 10 rad - pickaxe held at the butt
	// (r 0.48 m) 27 deg and rod (r 0.58) 33 deg, both held at the cap; shovel held mid-shaft (r ~0.2) 11 deg; held near
	// its centre of mass a tool barely droops. A quick 300 deg/s turn started from rest lags about
	// 0.6 * 5.24 / sqrt(K / (r^2 + R0^2)) rad: the pickaxe ~30 deg, capped.
	private const float WeightK = 10f;
	private const float WeightR0 = 0.2f;
	private const float WeightZeta = 0.55f;
	// how far gravity and lag may turn the tool off your hand (degrees; it never tips)
	private const float WeightMax = 25f;
	// the effect easing in / out when a hand takes hold or lets go (seconds)
	private const float WeightBlend = 0.2f;

	// the floating watering can: its centre of mass this far ahead of and below your eyes (metres; it is a big can:
	// with its fist at the float spot its back reached into you)
	private const float CanFloatAhead = 0.5f;
	private const float CanFloatBelow = 0.45f;

	// the floating tool: a slow bob (metres, Hz) and a slow sway on two axes (degrees, Hz; unrelated rates, so it
	// never looks looped)
	private const float BobHeight = 0.012f;
	private const float BobRate = 0.3f;
	private const float SwayA = 2.5f;
	private const float SwayRateA = 0.21f;
	private const float SwayB = 2f;
	private const float SwayRateB = 0.137f;

	private static float weightW;
	// the tool's frame as your hand holds it, before its weight (the holding hand is placed on this)
	private static Pose toolRigid = Pose.Id;

	// the pendulum's weight now and a frame ago (world)
	private static bool dangleSet;
	private static Vector3 dangle, danglePrev;

	// the spring: the tool's turn now (world), how fast it turns (rad/s), your hand's turn a frame ago
	private static bool springSet;
	private static Quaternion springR, lastTarget;
	private static Vector3 springW;

	// A pendulum round the handle held: the watering can by its top / back handle (its body hangs under it) and the
	// shovel by its D-grip's bar (it swings forward and back round the bar). Held elsewhere (the can's lower or front
	// handle past the knob, with its body in front of the hand; the shovel's shaft) it is a solid weight.
	private static bool Dangles => (HeldName == "acc_wateringcan" && (holds[0].Part == "top" || holds[0].Part == "back"))
		|| (HeldName == "acc_gardeningShovel" && holds[0].Part == "dgrip");

	// the held tool's weight setting ([Hands] Weight...)
	private static float ToolWeightScale => Mathf.Clamp(HeldName switch
	{
		"acc_pickaxe" => Plugin.WeightPickaxe.Value,
		"acc_gardeningShovel" => Plugin.WeightShovel.Value,
		"acc_wateringcan" => Plugin.WeightCan.Value,
		"FishingRod" => Plugin.WeightRod.Value,
		_ => 1f
	}, 0f, 3f);

	/// <summary>HeldFrame, after the tool's frame is set: its weight in one hand (toolX is changed).</summary>
	private static void ApplyWeight()
	{
		float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.05f);
		toolRigid = toolX;
		bool want = Plugin.ToolWeight.Value && ToolWeightScale > 0.01f && !TwoHanded && holds[0].On && comLine != null && !ItemCalibration.Active;
		weightW = Mathf.MoveTowards(weightW, want ? 1f : 0f, dt / WeightBlend);
		if (!holds[0].On || comLine == null)
		{
			dangleSet = springSet = false;
			return;
		}
		Vector3 pivot = toolX.Point(holds[0].AtX);
		Vector3 com = toolX.Point(comLine.P[0]);
		float g = 9.81f * VRRig.S;
		float w = Mathf.SmoothStep(0f, 1f, weightW);
		if (w <= 0f)
		{
			dangleSet = springSet = false;
			return;
		}
		if (Dangles)
		{
			Vector3 u = (toolX.R * holds[0].DirX).normalized;
			Vector3 axial = Vector3.Dot(com - pivot, u) * u;
			Vector3 radial = com - pivot - axial;
			float lever = radial.magnitude;
			if (lever < DangleMinLever)
			{
				dangleSet = false;
				return;
			}
			if (!dangleSet || w <= 0f)
			{
				dangleSet = true;
				dangle = danglePrev = com;
			}
			// the backpack's pendulum, on a circle round the handle line
			Vector3 v = (dangle - danglePrev) * Mathf.Pow(DangleDamping, dt * 90f);
			danglePrev = dangle;
			// the swing setting scales gravity on it: stronger, it swings faster and further
			dangle += v + Vector3.down * (g * Mathf.Max(ToolWeightScale, 0.01f) * dt * dt);
			Vector3 d = dangle - pivot;
			Vector3 r = d - Vector3.Dot(d, u) * u;
			r = r.sqrMagnitude > 1e-10f ? r.normalized * lever : radial;
			float a = Mathf.Clamp(Vector3.SignedAngle(radial, r, u), -DangleMax, DangleMax);
			r = Quaternion.AngleAxis(a, u) * radial;
			dangle = pivot + axial + r;
			Turn(pivot, Quaternion.AngleAxis(a * w, u));
			return;
		}
		// the spring: toward the hand's turn, pulled down by gravity on the centre of mass
		Quaternion target = toolX.R;
		if (!springSet || w <= 0f)
		{
			springSet = true;
			springR = lastTarget = target;
			springW = Vector3.zero;
			return;
		}
		Vector3 handW = RotVec(target * Quaternion.Inverse(lastTarget)) / dt;
		lastTarget = target;
		Vector3 err = RotVec(target * Quaternion.Inverse(springR));
		Vector3 lev = springR * Quaternion.Inverse(target) * (com - pivot);
		float inertia = lev.sqrMagnitude + WeightR0 * WeightR0;
		float k = WeightK / Mathf.Max(ToolWeightScale, 0.25f);
		float damping = 2f * WeightZeta * Mathf.Sqrt(k * inertia);
		// torque per kg: the spring, the damping (relative to your hand's turn) and gravity (r x g)
		Vector3 torque = k * err - damping * (springW - handW) + Vector3.Cross(lev, Vector3.down * g);
		springW += torque / inertia * dt;
		float spin = springW.magnitude * dt;
		if (spin > 1e-7f)
		{
			springR = Quaternion.AngleAxis(spin * Mathf.Rad2Deg, springW / springW.magnitude) * springR;
		}
		// capped: never more than WeightMax off your hand
		float off = Quaternion.Angle(target, springR);
		if (off > WeightMax)
		{
			springR = Quaternion.Slerp(target, springR, WeightMax / off);
			springW = handW + (springW - handW) * 0.5f;
		}
		Turn(pivot, Quaternion.Slerp(Quaternion.identity, springR * Quaternion.Inverse(target), w));
	}

	// A turn as a rotation vector (axis * radians, the short way round).
	private static Vector3 RotVec(Quaternion q)
	{
		q.ToAngleAxis(out float ang, out Vector3 ax);
		if (ang > 180f)
		{
			ang -= 360f;
		}
		return (float.IsNaN(ax.x) || ax.sqrMagnitude < 1e-8f) ? Vector3.zero : ax.normalized * (ang * Mathf.Deg2Rad);
	}

	// Turns the tool's frame by q round a point.
	private static void Turn(Vector3 pivot, Quaternion q)
	{
		toolX = new Pose(pivot + q * (toolX.P - pivot), q * toolX.R);
	}

	/// <summary>
	/// The floating watering can: moved so its centre of mass is CanFloatAhead in front of and CanFloatBelow below
	/// your eyes (the float spot is FloatAhead / FloatBelow), so all of it is in front of you.
	/// </summary>
	private static void FloatCentre(Vector3 spot, Quaternion fr, ref Vector3 hp, Quaternion hr)
	{
		if (HeldName != "acc_wateringcan" || comLine == null)
		{
			return;
		}
		Vector3 want = spot + fr * Vector3.forward * (CanFloatAhead - FloatAhead) + Vector3.down * (CanFloatBelow - FloatBelow);
		hp += want - (hp + hr * comLine.P[0]);
	}

	/// <summary>The floating tool's slow bob and sway round the middle of the fist (hp, hr: its hand frame).</summary>
	private static void FloatSway(ref Vector3 hp, ref Quaternion hr)
	{
		float t = Time.unscaledTime;
		GripFrame g = Grip(itemHand);
		Vector3 pivot = (g != null && g.Ok) ? hp + hr * g.G : hp;
		Quaternion q = Quaternion.AngleAxis(SwayA * Mathf.Sin(t * SwayRateA * 2f * Mathf.PI), Vector3.forward)
			* Quaternion.AngleAxis(SwayB * Mathf.Sin(t * SwayRateB * 2f * Mathf.PI + 1.3f), Vector3.right);
		Vector3 bob = Vector3.up * (BobHeight * Mathf.Sin(t * BobRate * 2f * Mathf.PI));
		hp = pivot + bob + q * (hp - pivot);
		hr = q * hr;
	}
}
