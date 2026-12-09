using System;
using UnityEngine;

namespace DreamlightVR;

// The backpack you can look into ([UI] Backpack), instead of the flat inventory.
//
// Reach over a shoulder and grip (Gestures): the backpack comes into that hand, held by the handle at its top and
// hanging down from it, swinging with the hand's movement like a real bag (a damped pendulum; [UI] BackpackHold,
// BackpackHoldTurn place the handle in the hand). Your items float in front of it or above it (Backpack.Cloud.cs),
// the backpack itself is a copy of the one your character wears (Backpack.Model.cs). While you hold it, that
// hand's grip and trigger belong to the bag: tools aren't grabbed with it and the game doesn't get its trigger.
//  - Let go of the grip: the bag stays where it is in the world, hanging from where its handle was and still
//    swinging (walk away and it stays behind). A free hand moving into it pushes it.
//  - Grip near the bag (either hand): it comes back into that hand.
//  - Bring the bag back over your shoulder and let go, or go more than [UI] BackpackFloatDistance away from the
//    bag you left: it is put away.
// Taking items out, moving, dropping and eating them: Backpack.Use.cs. The flat inventory never opens while this is
// on; the HUD's inventory button still opens it.
internal static partial class Backpack
{
	private enum State { Away, InHand, Left }

	private static State state;
	private static Hand holder;
	private static Transform root;
	private static bool hooked;
	private static int warns;

	// the pendulum: the bag's bottom, now and a frame ago (world)
	private static Vector3 swing, swingPrev;
	private static bool swingSet;

	// gripping this close to the bag takes it (real metres)
	private const float TakeReach = 0.25f;

	public static bool Active => VRRig.Ready && Plugin.Backpack.Value;

	/// <summary>The bag is out (in a hand or left in the world).</summary>
	public static bool Out => state != State.Away;

	/// <summary>That hand's grip and trigger belong to the bag: it holds it, or it is near the bag left in the world.</summary>
	public static bool OwnsHand(Hand h)
	{
		if (state == State.InHand && h == holder)
		{
			return true;
		}
		// the free hand holding an item from the bag, or at one
		if (UsesHand(h))
		{
			return true;
		}
		return state == State.Left && NearBag(h);
	}

	/// <summary>Gestures: a grip over the shoulder.</summary>
	public static void TakeOut(Hand h)
	{
		try
		{
			VRRig rig = VRRig.I;
			if (rig == null || rig.Holder == null)
			{
				return;
			}
			if (root == null || root.WasCollected)
			{
				// in the world, not the rig: a bag you let go of stays where it is
				GameObject go = new GameObject("VR_Backpack");
				root = go.transform;
			}
			root.gameObject.SetActive(true);
			Hold(h);
			HookOnce();
			ModelEnsure();
			CloudOpen();
			WarmMenu();
			Plugin.L.LogInfo("Backpack: out, in your " + (h == Hand.Main ? "main" : "off") + " hand");
		}
		catch (Exception ex)
		{
			Warn("take out", ex);
			PutAway();
		}
	}

	private static void Hold(Hand h)
	{
		// taken back from the world: it keeps swinging from where it is
		if (state == State.Away)
		{
			swingSet = false;
		}
		holder = h;
		state = State.InHand;
	}

	// ---- flying back: a bag left behind when you walk [UI] BackpackFloatDistance away goes back to your back, its
	// items put away first. [UI] BackpackFlyBack: Ball = it shrinks to a small ball where it is, then flies up and over
	// the shoulder on its side onto your back; Bag = the whole bag flies at you in an arc (eased, quicker for a shorter
	// way) ----

	private const float BallShrink = 0.3f, BallSize = 0.22f;

	private static float flyStart = -1f, flyTime;
	private static Vector3 flyFrom;

	private static void FlyBack()
	{
		try
		{
			CloudClose();
		}
		catch (Exception ex)
		{
			Warn("cloud close", ex);
		}
		flyStart = Time.unscaledTime;
		flyFrom = hangAt;
		flyBall = Plugin.BackpackFlyBack.Value == "Ball";
		flyBodyFrom = root.position;
		flyTime = Mathf.Clamp(0.45f + (BackSpot() - flyFrom).magnitude / VRRig.S * 0.15f, 0.45f, 1.1f) + (flyBall ? BallShrink : 0f);
		// over the shoulder on the bag's side
		Transform head = VRRig.I.Head;
		Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
		flySide = (Quaternion.Inverse(yaw) * (flyFrom - head.position)).x >= 0f ? 1f : -1f;
	}

	// behind your head, a little down: where the bag goes onto your back
	private static Vector3 BackSpot()
	{
		Transform head = VRRig.I.Head;
		Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
		return head.position + yaw * new Vector3(0f, -0.2f, -0.25f) * VRRig.S;
	}

	private static bool flyBall;
	private static float flySide = 1f;
	private static Vector3 flyBodyFrom;

	// Ball, after Hang: the bag shrunk to a ball, then on its way over your shoulder (a curve through a point above it)
	private static void BallPlace()
	{
		if (flyStart < 0f || !flyBall)
		{
			return;
		}
		float s = VRRig.S;
		float since = Time.unscaledTime - flyStart;
		if (since < BallShrink)
		{
			float u = since / BallShrink;
			// a little squeeze before it goes
			root.localScale = Vector3.one * (s * Mathf.Lerp(1f, BallSize, u * u * (3f - 2f * u)));
			root.position = flyBodyFrom;
			return;
		}
		float t = Mathf.Clamp01((since - BallShrink) / Mathf.Max(0.05f, flyTime - BallShrink));
		float e = t * t * (3f - 2f * t);
		Transform head = VRRig.I.Head;
		Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
		Vector3 over = head.position + yaw * new Vector3(0.3f * flySide, 0.4f, 0.05f) * s;
		Vector3 a = Vector3.Lerp(flyBodyFrom, over, e), b = Vector3.Lerp(over, BackSpot(), e);
		root.position = Vector3.Lerp(a, b, e);
		// smaller still as it lands
		root.localScale = Vector3.one * (s * BallSize * Mathf.Lerp(1f, 0.5f, e));
		root.rotation = Quaternion.AngleAxis(since * 540f, Vector3.up) * yaw;
	}

	// Bag: while flying, the handle on its way (an arc: up over the way, then down onto your back)
	private static void FlyPlace()
	{
		if (flyStart < 0f || flyBall)
		{
			return;
		}
		float t = Mathf.Clamp01((Time.unscaledTime - flyStart) / flyTime);
		float e = t * t * (3f - 2f * t);
		Vector3 to = BackSpot();
		hangAt = Vector3.Lerp(flyFrom, to, e) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 0.3f * VRRig.S);
	}

	private static void PutAway()
	{
		bool was = state != State.Away;
		flyStart = -1f;
		state = State.Away;
		try
		{
			CloudClose();
		}
		catch (Exception ex)
		{
			Warn("cloud close", ex);
		}
		if (root != null && !root.WasCollected)
		{
			root.gameObject.SetActive(false);
		}
		if (was)
		{
			Plugin.L.LogInfo("Backpack: put away");
		}
	}

	private static void HookOnce()
	{
		if (hooked || VRRig.I == null)
		{
			return;
		}
		hooked = true;
		VRRig.PoseUpdated += Place;
		HookEvents();
	}

	/// <summary>Each frame (VrHost): the grip moves the bag between hand, world and away.</summary>
	public static void Tick()
	{
		WarmTick();
		if (state == State.Away)
		{
			ModelTick();
			return;
		}
		VRRig rig = VRRig.I;
		if (!Active || rig == null || !rig.TrackingValid || root == null || root.WasCollected || Game.InMenu)
		{
			PutAway();
			return;
		}
		// the VR settings open: the bag stays out to look at while you change its settings (one in your hand is left
		// floating where it is, both hands free for the menu); taking things and using them waits until it closes
		if (SettingsMenu.Open)
		{
			try
			{
				ModelTick();
				float s = VRRig.S;
				root.localScale = new Vector3(s, s, s);
				if (state == State.InHand)
				{
					state = State.Left;
					hangAt = root.position;
				}
				CloudTick();
			}
			catch (Exception ex)
			{
				Warn("tick", ex);
				PutAway();
			}
			return;
		}
		try
		{
			ModelTick();
			// real size in the world, whatever the view's scale
			float s = VRRig.S;
			root.localScale = new Vector3(s, s, s);
			if (state == State.InHand)
			{
				if (!Controls.Held(holder, Btn.Grip))
				{
					if (Gestures.AtShoulder(holder))
					{
						Controls.Haptic(holder, 0.4f, 0.05f);
						PutAway();
						return;
					}
					state = State.Left;
					// the handle stays where you let go; the bag keeps swinging from it
					hangAt = root.position;
					Controls.Haptic(holder, 0.2f, 0.03f);
				}
			}
			else
			{
				foreach (Hand h in new[] { Hand.Main, Hand.Off })
				{
					// a hand that holds an item or is at one takes that, not the bag
					if (flyStart < 0f && Controls.Pressed(h, Btn.Grip) && NearBag(h) && !UsesHand(h))
					{
						Hold(h);
						Controls.Haptic(h, 0.4f, 0.05f);
						break;
					}
				}
				if (state == State.Left && flyStart < 0f && (rig.Head.position - root.position).magnitude > Plugin.BackpackFloatDistance.Value * s)
				{
					FlyBack();
				}
				if (flyStart >= 0f)
				{
					// flying back to your back: nothing to take on the way; away once there
					if (Time.unscaledTime - flyStart >= flyTime)
					{
						Controls.Haptic(Hand.Main, 0.15f, 0.03f);
						Controls.Haptic(Hand.Off, 0.15f, 0.03f);
						PutAway();
					}
					return;
				}
			}
			CloudTick();
			UseTick();
		}
		catch (Exception ex)
		{
			Warn("tick", ex);
			PutAway();
		}
	}

	// Just before the frame is drawn: the bag hanging from its hand, the items by it.
	private static void Place()
	{
		WarmTick();
		if (state == State.Away || root == null || root.WasCollected)
		{
			return;
		}
		try
		{
			FlyPlace();
			Hang();
			BallPlace();
			if (flyStart < 0f)
			{
				CloudPlace();
			}
		}
		catch (Exception ex)
		{
			Warn("place", ex);
		}
	}

	// The handle in the hand (or where you let go of it), the bag hanging from it: its bottom is a weight on a rod from
	// the handle (Verlet, with damping), so it swings when the hand moves and settles straight down. A free hand moving
	// into the bag body pushes it.
	private static void Hang()
	{
		VRRig rig = VRRig.I;
		Transform hand = holder == Hand.Main ? rig.MainHand : rig.OffHand;
		float s = VRRig.S;
		// the hand's scale is the view's scale: the offset stays real metres
		Vector3 handle = state == State.InHand ? hand.TransformPoint(Plugin.Vec(Plugin.BackpackHold.Value)) : hangAt;
		float len = Mathf.Max(0.1f, BagBounds.size.y) * s;
		if (!swingSet)
		{
			swingSet = true;
			swing = swingPrev = handle + Vector3.down * len;
		}
		float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.05f);
		Vector3 velocity = (swing - swingPrev) * 0.9f;
		swingPrev = swing;
		swing += velocity + Vector3.down * (9.81f * s * dt * dt) + Bop(dt);
		Vector3 rod = swing - handle;
		swing = handle + (rod.sqrMagnitude > 1e-8f ? rod.normalized : Vector3.down) * len;

		// the front (-z) towards your head, turned about the hanging line only
		Vector3 up = (handle - swing).normalized;
		Vector3 fwd = Vector3.ProjectOnPlane(handle - rig.Head.position, up);
		if (fwd.sqrMagnitude < 1e-6f)
		{
			fwd = Vector3.ProjectOnPlane(state == State.InHand ? hand.forward : root.forward, up);
		}
		root.position = handle;
		root.rotation = Quaternion.LookRotation(fwd, up) * Quaternion.Euler(Plugin.Vec(Plugin.BackpackHoldTurn.Value));
	}

	private static Vector3 hangAt;
	private static readonly bool[] bopIn = new bool[2];

	// a free hand (not gripping) moving into the bag body passes through it, giving it a slight nudge on the way in
	// (with its velocity, a third of a frame's travel, at most 1.5 cm; the rod keeps only the part across it) and a
	// light tap
	private static Vector3 Bop(float dt)
	{
		VRRig rig = VRRig.I;
		Vector3 push = Vector3.zero;
		if (root == null || root.WasCollected)
		{
			return push;
		}
		float s = VRRig.S;
		Vector3 c = BagCentre();
		float reach = (Mathf.Max(BagBounds.extents.x, BagBounds.extents.z) + 0.03f) * s;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			int i = (int)h;
			bool near = (HandT(h).position - c).magnitude < reach;
			bool inside = near && !(state == State.InHand && h == holder) && !Controls.Held(h, Btn.Grip);
			if (inside)
			{
				// the hand's speed in real m/s (Backpack.Use.cs); as world metres this frame, along the swing only
				Vector3 v = HandVelocity(h) * s;
				if (!bopIn[i] && v.magnitude > 0.2f * s)
				{
					Controls.Haptic(h, 0.2f, 0.02f);
					push += Vector3.ClampMagnitude(v * (dt * 0.3f), 0.015f * s);
				}
			}
			bopIn[i] = inside;
		}
		return push;
	}

	private static bool NearBag(Hand h)
	{
		VRRig rig = VRRig.I;
		if (rig == null || root == null || root.WasCollected)
		{
			return false;
		}
		Transform hand = h == Hand.Main ? rig.MainHand : rig.OffHand;
		return hand != null && (hand.position - BagCentre()).magnitude < TakeReach * VRRig.S;
	}

	/// <summary>The fingertip of that hand (FingerPoint), in the world.</summary>
	private static Vector3 Tip(Hand h) => FingerPoint.Of(h);

	private static void Warn(string what, Exception ex)
	{
		if (warns++ < 8)
		{
			Plugin.L.LogWarning("Backpack: " + what + ": " + ex);
		}
	}
}
