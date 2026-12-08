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

	// the spring for the other tools: stiffness (1/s^2: ~3 Hz) and damping (1/s: a little under critical, so a
	// quick move overshoots a touch and settles)
	private const float WeightStiffness = 400f;
	private const float WeightDamping = 26f;
	// how far gravity and lag may turn the tool off your hand (degrees)
	private const float WeightMax = 7f;
	// the effect easing in / out when a hand takes hold or lets go (seconds)
	private const float WeightBlend = 0.2f;

	// the floating tool: a slow bob (metres, Hz) and a slow sway on two axes (degrees, Hz; unrelated rates, so it
	// never looks looped)
	private const float BobHeight = 0.012f;
	private const float BobRate = 0.3f;
	private const float SwayA = 2.5f;
	private const float SwayRateA = 0.21f;
	private const float SwayB = 2f;
	private const float SwayRateB = 0.137f;

	private static float weightW;
	private static int comFor = -1;
	private static Vector3 comX;
	private static bool comOk;

	// the pendulum's weight now and a frame ago (world)
	private static bool dangleSet;
	private static Vector3 dangle, danglePrev;

	// the spring: the tool's turn now (world) and how fast it turns (rad/s)
	private static bool springSet;
	private static Quaternion springR;
	private static Vector3 springW;

	private static bool Dangles => HeldName == "acc_wateringcan";

	/// <summary>HeldFrame, after the tool's frame is set: its weight in one hand (toolX is changed).</summary>
	private static void ApplyWeight()
	{
		float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.05f);
		bool want = Plugin.ToolWeight.Value && !TwoHanded && holds[0].On && !ItemCalibration.Active;
		weightW = Mathf.MoveTowards(weightW, want ? 1f : 0f, dt / WeightBlend);
		if (comFor != GrabVersion)
		{
			comFor = GrabVersion;
			comOk = CentreOfMass(out comX);
			dangleSet = springSet = false;
		}
		Vector3 pivot = toolX.Point(holds[0].AtX);
		Vector3 com = toolX.Point(comX);
		if (!holds[0].On || !comOk)
		{
			dangleSet = springSet = false;
			return;
		}
		float g = 9.81f * VRRig.S;
		float w = Mathf.SmoothStep(0f, 1f, weightW);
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
			dangle += v + Vector3.down * (g * dt * dt);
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
			springR = target;
			springW = Vector3.zero;
			return;
		}
		(target * Quaternion.Inverse(springR)).ToAngleAxis(out float ang, out Vector3 ax);
		if (ang > 180f)
		{
			ang -= 360f;
		}
		Vector3 err = (float.IsNaN(ax.x) || ax.sqrMagnitude < 1e-8f) ? Vector3.zero : ax.normalized * (ang * Mathf.Deg2Rad);
		Vector3 lev = springR * Quaternion.Inverse(target) * (com - pivot);
		Vector3 grav = lev.sqrMagnitude > 1e-6f ? Vector3.Cross(lev, Vector3.down * g) / lev.sqrMagnitude : Vector3.zero;
		springW += (WeightStiffness * err - WeightDamping * springW + grav) * dt;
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
			springW *= 0.5f;
		}
		Turn(pivot, Quaternion.Slerp(Quaternion.identity, springR * Quaternion.Inverse(target), w));
	}

	// Turns the tool's frame by q round a point.
	private static void Turn(Vector3 pivot, Quaternion q)
	{
		toolX = new Pose(pivot + q * (toolX.P - pivot), q * toolX.R);
	}

	// The middle of the tool's drawn meshes, in the tool's frame (the objects sit at toolX * their GrabRel now).
	private static bool CentreOfMass(out Vector3 at)
	{
		at = Vector3.zero;
		bool any = false;
		Bounds b = default;
		foreach (GrabRel g in grabRel.Values)
		{
			if (g.T == null || g.T.WasCollected)
			{
				continue;
			}
			foreach (Renderer r in g.T.GetComponentsInChildren<Renderer>(false))
			{
				if (r == null || !r.enabled || r.name.Contains("glow"))
				{
					continue;
				}
				if (!any)
				{
					b = r.bounds;
					any = true;
				}
				else
				{
					b.Encapsulate(r.bounds);
				}
			}
		}
		if (!any)
		{
			return false;
		}
		at = toolX.Inverse().Point(b.center);
		return true;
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
