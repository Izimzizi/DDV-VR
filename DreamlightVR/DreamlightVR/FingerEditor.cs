using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// Finger pose editor, started from the VR settings menu ("Adjust finger poses"). Make the pose with your other hand
// (open, point, fist, thumbs-up) and its character hand shows it; the tools-hand controller tunes the marked joint
// in the pose that hand shows now:
//   stick up / down = bend, stick left / right = turn sideways, grip + stick left / right = roll,
//   trigger + stick up / down = move the joint along the finger (tip / wrist),
//   trigger + stick left / right = move it toward the palm / the back of the hand,
//   A / B = next / previous joint, trigger + A = this joint back to the built-in pose,
//   stick click = save and leave, trigger + B = leave without saving.
// The marker's colour tells the pose: white open, red closed, blue pointing, green thumbs-up, yellow OK sign. Both hands use the same
// tweaks (mirrored). Saved to ddvvr_finger_poses.txt (FingerPoses). The game gets no input while it is on.
internal static class FingerEditor
{
	public static bool Active;

	public static bool HoldUntilRelease;

	private static bool wantStart;

	private static int joint = 2;

	private static Vector3[,] before;

	private static Vector3[,] beforeMove;

	// millimetres per second at a full stick
	private const float MoveRate = 10f;

	private static GameObject marker;

	private static Material[] mats;

	// degrees per second at a full stick
	private const float Rate = 45f;

	private static readonly string[] JointLabel = { "thumb base", "thumb tip", "index base", "index tip", "middle base", "middle tip" };

	public static void Start() => wantStart = true;

	public static void Tick()
	{
		if (HoldUntilRelease && !Controls.Held(Hand.Main, Btn.Primary) && !Controls.Held(Hand.Main, Btn.Secondary) && !Controls.Held(Hand.Main, Btn.StickClick) && Controls.Stick(Hand.Main).sqrMagnitude < 0.01f)
		{
			HoldUntilRelease = false;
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
		Transform bone = HeldItem.BoneOn(Controls.Index(Hand.Off) == 0);
		Transform j = Fingers.Joint(bone, joint, out Fingers.PoseKind kind);
		if (rig == null || !rig.TrackingValid || bone == null)
		{
			Plugin.L.LogInfo("Finger editor: the hand is gone - nothing saved");
			Leave(save: false);
			return;
		}
		bool trig = Controls.Held(Hand.Main, Btn.Trigger);
		if (Controls.Pressed(Hand.Main, Btn.StickClick))
		{
			Leave(save: true);
			return;
		}
		if (Controls.Pressed(Hand.Main, Btn.Secondary) && trig)
		{
			Leave(save: false);
			return;
		}
		if (Controls.Pressed(Hand.Main, Btn.Primary))
		{
			if (trig)
			{
				FingerPoses.Default((int)kind, joint, out Vector3 dt, out Vector3 dm);
				Fingers.Tweak[(int)kind, joint] = dt;
				Fingers.Move[(int)kind, joint] = dm;
				Plugin.L.LogInfo("Finger editor: " + JointLabel[joint] + " " + Fingers.PoseNames[(int)kind] + " back to the default");
				Controls.Haptic(Hand.Main, 0.6f, 0.15f);
			}
			else
			{
				Select(joint + 1);
			}
		}
		else if (Controls.Pressed(Hand.Main, Btn.Secondary))
		{
			Select(joint + 5);
		}
		Vector2 s = Controls.Stick(Hand.Main);
		if (s.sqrMagnitude > 0.0001f && j != null)
		{
			float d = Rate * Time.unscaledDeltaTime;
			Vector3 v = Fingers.Tweak[(int)kind, joint];
			if (trig)
			{
				Vector3 m = Fingers.Move[(int)kind, joint];
				float md = MoveRate * Time.unscaledDeltaTime;
				// up / down: along the finger (toward the tip / the wrist); left / right: across the palm's face
				// (toward the palm / the back of the hand)
				m.x += s.y * md;
				m.y += s.x * md;
				Fingers.Move[(int)kind, joint] = m;
			}
			else if (Controls.Held(Hand.Main, Btn.Grip))
			{
				v.x += s.x * d;
			}
			else
			{
				// stick up opens (bend is negative to close); left / right as you look at the back of the hand
				v.z += s.y * d;
				v.y += s.x * d * (Controls.Index(Hand.Off) == 0 ? 1f : -1f);
			}
			Fingers.Tweak[(int)kind, joint] = v;
		}
		Mark(j, kind);
	}

	private static void Begin()
	{
		VRRig rig = VRRig.I;
		Transform bone = HeldItem.BoneOn(Controls.Index(Hand.Off) == 0);
		if (rig == null || !rig.TrackingValid || !Plugin.FingerTouch.Value || bone == null || Fingers.Joint(bone, 0, out _) == null)
		{
			Plugin.L.LogInfo("Finger editor: needs [Hands] FingerTouch on, first person, and the other hand free");
			Controls.Haptic(Hand.Main, 0.3f, 0.3f);
			return;
		}
		before = (Vector3[,])Fingers.Tweak.Clone();
		beforeMove = (Vector3[,])Fingers.Move.Clone();
		Active = true;
		Controls.Haptic(Hand.Main, 0.8f, 0.15f);
		Controls.Haptic(Hand.Off, 0.8f, 0.15f);
		Plugin.L.LogInfo("Finger editor ON: pose your other hand; stick = bend / sideways, grip + stick = roll, trigger + stick up / down = move along the finger, trigger + stick left / right = move toward the palm / back of the hand, A / B = next / previous joint, trigger + A = reset joint, stick click = save, trigger + B = cancel");
		Select(joint);
	}

	private static void Select(int i)
	{
		joint = i % 6;
		Plugin.L.LogInfo("Finger editor: " + JointLabel[joint]);
		Controls.Haptic(Hand.Main, 0.4f, 0.05f);
	}

	private static void Leave(bool save)
	{
		Active = false;
		HoldUntilRelease = true;
		if (marker != null)
		{
			marker.SetActive(false);
		}
		if (save)
		{
			try
			{
				FingerPoses.Save();
				Controls.Haptic(Hand.Main, 0.8f, 0.2f);
			}
			catch (System.Exception ex)
			{
				Plugin.L.LogWarning("Finger editor: can't save (" + ex.Message + ")");
			}
		}
		else
		{
			if (before != null)
			{
				System.Array.Copy(before, Fingers.Tweak, before.Length);
				System.Array.Copy(beforeMove, Fingers.Move, beforeMove.Length);
			}
			Plugin.L.LogInfo("Finger editor: left without saving");
			Controls.Haptic(Hand.Main, 0.3f, 0.05f);
		}
	}

	private static void Mark(Transform j, Fingers.PoseKind kind)
	{
		if (marker == null)
		{
			marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
			Object.Destroy(marker.GetComponent<Collider>());
			KeepOnReset.Keep(marker);
			marker.transform.localScale = Vector3.one * 0.018f;
			Renderer r = marker.GetComponent<Renderer>();
			r.shadowCastingMode = ShadowCastingMode.Off;
			r.receiveShadows = false;
			mats = new[] { Util.MakeUnlitMaterial(Color.white, 3000), Util.MakeUnlitMaterial(Color.red, 3000), Util.MakeUnlitMaterial(new Color(0.2f, 0.5f, 1f), 3000), Util.MakeUnlitMaterial(Color.green, 3000), Util.MakeUnlitMaterial(Color.yellow, 3000) };
		}
		marker.SetActive(j != null);
		if (j == null)
		{
			return;
		}
		marker.transform.position = j.position;
		Material m = mats[(int)kind];
		Renderer rr = marker.GetComponent<Renderer>();
		if (m != null && rr.sharedMaterial != m)
		{
			rr.sharedMaterial = m;
		}
	}
}
