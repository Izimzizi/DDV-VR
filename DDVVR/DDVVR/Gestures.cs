using System;
using Mdl.Characters;
using Mdl.Navigation;
using Mdl.Ui;
using UnityEngine;

namespace DDVVR;

/// <summary>
/// Body gestures with the VR controllers, checked once a frame (VRRig):
///  - look at the back of the off-hand wrist (like checking a watch): WristLook is on while you do;
///  - reach over a shoulder and squeeze the grip there: the inventory opens (like the HUD's inventory button);
///  - bring a hand to the mouth: logged for now (eating comes with the held-items rework);
///  - wave a raised hand from side to side at a villager: you start talking to them (like pressing A).
/// Measured in the head's frame (yaw only), so they work wherever you face. [Gestures] Enabled switches them off.
/// </summary>
internal static class Gestures
{
	/// <summary>The off-hand wrist is turned towards your eyes (held for a moment).</summary>
	public static bool WristLook { get; private set; }

	private static float wristSince = -1f;
	private static HudMenu hud;
	private static readonly bool[] gripWasHeld = new bool[2];
	private static float mouthLogged;

	// waving: direction changes of a raised hand moving sideways
	private static readonly int[] waveDir = new int[2];
	private static readonly int[] waveTurns = new int[2];
	private static readonly float[] waveLastTurn = new float[2];
	private static readonly float[] waveTurnX = new float[2];
	private static readonly Vector3[] prevLocal = new Vector3[2];
	private static float waveCooldown;

	private static PlayerNavigation nav;

	public static void Update()
	{
		VRRig rig = VRRig.I;
		if (!VRRig.Ready || rig == null || !rig.TrackingValid || !Plugin.GesturesOn.Value || SettingsMenu.Open)
		{
			WristLook = false;
			wristSince = -1f;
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
		float scale = Mathf.Max(0.5f, Plugin.WorldScale.Value);
		mainLocal /= scale;
		offLocal /= scale;

		Wrist(head, off, now);
		Shoulder(Hand.Main, mainLocal, now);
		Shoulder(Hand.Off, offLocal, now);
		Mouth(mainLocal, offLocal, now);
		Wave(0, mainLocal, now);
		Wave(1, offLocal, now);
		prevLocal[0] = mainLocal;
		prevLocal[1] = offLocal;
	}

	// The back of the off-hand wrist faces the eyes and the head looks at it.
	private static void Wrist(Transform head, Transform off, float now)
	{
		Vector3 toHead = (head.position - off.position).normalized;
		// the top of the wrist (where a watch sits) is -x of the left hand's grip pose and +x of the right hand's
		Vector3 back = Plugin.LeftHanded.Value ? off.right : -off.right;
		bool facing = Vector3.Dot(back, toHead) > 0.7f;
		bool lookedAt = Vector3.Dot(head.forward, -toHead) > 0.8f;
		bool near = (head.position - off.position).magnitude < 0.6f * Plugin.WorldScale.Value;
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
		bool behind = local.z < 0.02f && local.z > -0.35f;
		bool height = local.y > -0.35f && local.y < 0.15f;
		bool side = Mathf.Abs(local.x) > 0.05f && Mathf.Abs(local.x) < 0.4f;
		if (justGripped && behind && height && side && !Game.MenuContext)
		{
			Controls.Haptic(h, 0.4f, 0.05f);
			OpenInventory();
		}
	}

	// The same as the HUD's inventory button.
	private static void OpenInventory()
	{
		try
		{
			if (hud == null || hud.WasCollected)
			{
				hud = UnityEngine.Object.FindObjectOfType<HudMenu>();
			}
			if (hud == null)
			{
				Plugin.L.LogInfo("Gesture: inventory - the HUD isn't loaded");
				return;
			}
			hud.OnInventoryClicked();
			Plugin.L.LogInfo("Gesture: reach over the shoulder -> inventory");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Gesture: inventory failed: " + ex.Message);
		}
	}

	private static void Mouth(Vector3 mainLocal, Vector3 offLocal, float now)
	{
		Vector3 mouth = new Vector3(0f, -0.1f, 0.08f);
		if (((mainLocal - mouth).magnitude < 0.12f || (offLocal - mouth).magnitude < 0.12f) && now > mouthLogged)
		{
			mouthLogged = now + 3f;
			Plugin.Verbose("Gesture: hand to mouth");
		}
	}

	// A raised hand moving left / right: three turns of at least 8 cm within about a second.
	private static void Wave(int i, Vector3 local, float now)
	{
		if (local.y < -0.35f || now < waveCooldown)
		{
			waveTurns[i] = 0;
			waveDir[i] = 0;
			return;
		}
		float dx = local.x - prevLocal[i].x;
		int dir = dx > 0.002f ? 1 : dx < -0.002f ? -1 : waveDir[i];
		if (dir != waveDir[i] && waveDir[i] != 0)
		{
			bool wide = Mathf.Abs(local.x - waveTurnX[i]) > 0.08f;
			waveTurns[i] = wide && now - waveLastTurn[i] < 0.6f ? waveTurns[i] + 1 : (wide ? 1 : waveTurns[i]);
			if (wide)
			{
				waveLastTurn[i] = now;
				waveTurnX[i] = local.x;
			}
			if (waveTurns[i] >= 3)
			{
				waveTurns[i] = 0;
				Talk();
			}
		}
		waveDir[i] = dir;
	}

	/// <summary>A wave asks the game to talk to the villager in front of you: its Interact is pressed for a few frames
	/// (GameControls).</summary>
	public static bool TalkPulse => Time.frameCount < talkUntilFrame;

	private static int talkUntilFrame;

	// The same as pressing A at a villager: only when the thing the game would interact with is a villager.
	private static void Talk()
	{
		waveCooldown = Time.unscaledTime + 2f;
		if (Game.MenuContext || !Game.Driving)
		{
			return;
		}
		try
		{
			if (nav == null || nav.WasCollected)
			{
				nav = UnityEngine.Object.FindObjectOfType<PlayerNavigation>();
			}
			GameObject target = nav != null ? nav.CurrentInteractible : null;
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
