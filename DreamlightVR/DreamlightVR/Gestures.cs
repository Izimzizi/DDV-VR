using System;
using Mdl.Characters;
using Mdl.Navigation;
using Mdl.Ui;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Body gestures with the VR controllers, checked once a frame (VRRig):
///  - look at the back of the off-hand wrist (like checking a watch): WristLook is on while you do;
///  - reach over a shoulder and squeeze the grip there: the backpack comes into that hand ([UI] Backpack; off: the
///    inventory opens, like the HUD's inventory button);
///  - bring a hand to the mouth: AtMouth (the backpack eats / drinks the item you hold from it);
///  - wave a raised hand from side to side at a villager: you start talking to them (like pressing A).
/// Measured in the head's frame (yaw only), so they work wherever you face. [Gestures] Enabled switches them off.
/// </summary>
internal static class Gestures
{
	/// <summary>The off-hand wrist is turned towards your eyes (held for a moment).</summary>
	public static bool WristLook { get; private set; }

	private static float wristSince = -1f;
	private static HudMenu hudRoot;
	private static readonly bool[] gripWasHeld = new bool[2];
	private static float mouthLogged;

	private static float waveCooldown;

	private static PlayerNavigation walker;

	public static void Update()
	{
		VRRig rig = VRRig.I;
		if (!VRRig.Ready || rig == null || !rig.TrackingValid || !Plugin.GesturesOn.Value || SettingsMenu.Open || FingerEditor.Active)
		{
			WristLook = false;
			wristSince = -1f;
			atMouth[0] = atMouth[1] = false;
			return;
		}
		float now = Time.unscaledTime;
		Transform head = rig.Head;
		Quaternion yawOnly = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
		Quaternion toLocal = Quaternion.Inverse(yawOnly);
		Transform main = rig.MainHand;
		Transform off = rig.OffHand;
		if (head == null || main == null || off == null)
		{
			return;
		}
		Vector3 mainLocal = toLocal * (main.position - head.position);
		Vector3 offLocal = toLocal * (off.position - head.position);
		float scale = Mathf.Max(0.05f, VRRig.S);
		mainLocal /= scale;
		offLocal /= scale;

		Wrist(head, off, now);
		Shoulder(Hand.Main, mainLocal, now);
		Shoulder(Hand.Off, offLocal, now);
		Mouth(mainLocal, offLocal, now);
		Wave(0, mainLocal, main, yawOnly, now);
		Wave(1, offLocal, off, yawOnly, now);
	}

	// The back of the off-hand wrist faces the eyes and the head looks at it.
	private static void Wrist(Transform head, Transform off, float now)
	{
		Vector3 toHead = (head.position - off.position).normalized;
		// the top of the wrist (where a watch sits) is -x of the left hand's grip pose and +x of the right hand's
		Vector3 back = -off.right;
		bool facing = Vector3.Dot(back, toHead) > 0.7f;
		bool lookedAt = Vector3.Dot(head.forward, -toHead) > 0.8f;
		bool near = (head.position - off.position).magnitude < 0.6f * VRRig.S;
		if (facing && lookedAt && near)
		{
			if (wristSince < 0f)
			{
				wristSince = now;
			}
		}
		else
		{
			wristSince = -1f;
		}
		bool on = wristSince >= 0f && now - wristSince > 0.25f;
		if (on != WristLook)
		{
			WristLook = on;
			Plugin.Verbose("Gesture: wrist look " + (on ? "on" : "off"));
		}
	}

	// A hand just behind and above the shoulder on its side, grip squeezed there: open the inventory.
	private static void Shoulder(Hand h, Vector3 local, float now)
	{
		int i = (int)h;
		bool grip = Controls.Held(h, Btn.Grip);
		bool justGripped = grip && !gripWasHeld[i];
		gripWasHeld[i] = grip;
		bool zone = InShoulderZone(local);
		atShoulder[i] = zone;
		if (justGripped && zone && !Game.InMenu && !Backpack.OwnsHand(h))
		{
			Controls.Haptic(h, 0.4f, 0.05f);
			if (Backpack.Active)
			{
				Backpack.TakeOut(h);
			}
			else
			{
				OpenInventory();
			}
		}
	}

	private static readonly bool[] atShoulder = new bool[2];

	/// <summary>The hand is just behind and above the shoulder on its side (as of this frame's gesture check).</summary>
	public static bool AtShoulder(Hand h) => atShoulder[(int)h];

	// in the head's yaw frame, in real metres
	private static bool InShoulderZone(Vector3 local)
	{
		bool behind = local.z < 0.02f && local.z > -0.35f;
		bool height = local.y > -0.35f && local.y < 0.15f;
		bool side = Mathf.Abs(local.x) > 0.05f && Mathf.Abs(local.x) < 0.4f;
		return behind && height && side;
	}

	// The same as the HUD's inventory button.
	private static void OpenInventory()
	{
		try
		{
			if (hudRoot == null || hudRoot.WasCollected)
			{
				hudRoot = UnityEngine.Object.FindObjectOfType<HudMenu>();
			}
			if (hudRoot == null)
			{
				Plugin.L.LogInfo("Gesture: inventory - the HUD isn't loaded");
				return;
			}
			hudRoot.OnInventoryClicked();
			Plugin.L.LogInfo("Gesture: reach over the shoulder -> inventory");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Gesture: inventory failed: " + ex.Message);
		}
	}

	private static readonly bool[] atMouth = new bool[2];

	/// <summary>That hand is at your mouth.</summary>
	public static bool AtMouth(Hand h) => atMouth[(int)h];

	private static void Mouth(Vector3 mainLocal, Vector3 offLocal, float now)
	{
		Vector3 mouth = new Vector3(0f, -0.1f, 0.08f);
		atMouth[(int)Hand.Main] = (mainLocal - mouth).magnitude < 0.12f;
		atMouth[(int)Hand.Off] = (offLocal - mouth).magnitude < 0.12f;
		if ((atMouth[0] || atMouth[1]) && now > mouthLogged)
		{
			mouthLogged = now + 3f;
			Plugin.Verbose("Gesture: hand to mouth");
		}
	}

	// A raised hand waving: the hand moving left / right, or the wrist rocking (the controller rolling), back and
	// forth: there, back and there again (two reversals of at least 5 cm / 25 degrees, each within 0.8 s of the
	// last). The first move only sets the direction, so raising or lowering the hand doesn't count.
	private sealed class Swing
	{
		private int dir;
		private float low, high, extreme;
		private float lastTurn = -10f;
		private int turns;

		public void Reset()
		{
			dir = 0;
			turns = 0;
			low = float.MaxValue;
			high = float.MinValue;
		}

		public Swing() => Reset();

		// true when this sample completes the wave
		public bool Feed(float v, float min, float now)
		{
			if (dir == 0)
			{
				// not moving one way yet: wait for a move of the minimum size
				low = Mathf.Min(low, v);
				high = Mathf.Max(high, v);
				if (v - low >= min)
				{
					dir = 1;
				}
				else if (high - v >= min)
				{
					dir = -1;
				}
				extreme = v;
				lastTurn = now;
				return false;
			}
			if ((v - extreme) * dir > 0f)
			{
				extreme = v;
				return false;
			}
			if (Mathf.Abs(v - extreme) < min)
			{
				return false;
			}
			// reversed far enough
			if (now - lastTurn > 0.8f)
			{
				// too slow: this move starts over
				turns = 0;
			}
			turns++;
			lastTurn = now;
			dir = -dir;
			extreme = v;
			if (turns >= 2)
			{
				Reset();
				return true;
			}
			return false;
		}
	}

	private static readonly Swing[] waveSide = { new Swing(), new Swing() };
	private static readonly Swing[] waveRoll = { new Swing(), new Swing() };

	private static void Wave(int i, Vector3 local, Transform hand, Quaternion yawOnly, float now)
	{
		if (local.y < -0.35f || now < waveCooldown)
		{
			waveSide[i].Reset();
			waveRoll[i].Reset();
			return;
		}
		bool side = waveSide[i].Feed(local.x, 0.05f, now);
		// the controller's roll around the way you face; not measured while it points steeply up or down (then
		// the angle jumps around)
		Vector3 fwd = yawOnly * Vector3.forward;
		Vector3 up = Vector3.ProjectOnPlane(hand.up, fwd);
		bool rock = false;
		if (up.magnitude > 0.7f)
		{
			rock = waveRoll[i].Feed(Vector3.SignedAngle(yawOnly * Vector3.up, up, fwd), 25f, now);
		}
		else
		{
			waveRoll[i].Reset();
		}
		if (side || rock)
		{
			waveSide[i].Reset();
			waveRoll[i].Reset();
			Talk();
		}
	}

	/// <summary>A wave asks the game to talk to the villager in front of you: its Interact is pressed for a few frames
	/// (GameControls).</summary>
	public static bool TalkPulse => Time.frameCount < talkUntilFrame;

	private static int talkUntilFrame;

	// The same as pressing A at a villager: only when the thing the game would interact with is a villager.
	private static void Talk()
	{
		waveCooldown = Time.unscaledTime + 2f;
		if (Game.InMenu || !Game.Driving)
		{
			return;
		}
		try
		{
			if (walker == null || walker.WasCollected)
			{
				walker = UnityEngine.Object.FindObjectOfType<PlayerNavigation>();
			}
			GameObject target = walker != null ? walker.CurrentInteractible : null;
			Character villager = target != null ? target.GetComponentInParent<Character>() : null;
			if (villager == null)
			{
				Plugin.Verbose("Gesture: wave - no villager to talk to in front of you");
				return;
			}
			talkUntilFrame = Time.frameCount + 3;
			Plugin.L.LogInfo("Gesture: wave -> talk to " + villager.name);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Gesture: wave failed: " + ex.Message);
		}
	}
}
