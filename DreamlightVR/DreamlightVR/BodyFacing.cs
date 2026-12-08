using System;
using UnityEngine;

namespace DreamlightVR;

// First person ([View] BodyFacesHead): the character's body faces where your headset faces, also when you walk
// sideways or backwards. While walking only the drawn body (avatarFull) is turned and the character itself keeps
// the game's facing (turning it stopped the walk when going backwards); standing still, the character itself
// turns too, so the game highlights and targets what you look at. Not while
// the character is busy (using a tool, talking, sitting, ...): the body eases back to the game's facing.
internal static class BodyFacing
{
	private static Transform player;

	private static Transform body;

	private static Quaternion bodyRest;

	private static bool turned;

	private static int logs;

	private static Vector3 lastPos;

	private static float stillFor;

	private static float findAt;

	public static void Tick()
	{
		try
		{
			Transform p = Game.PlayerRoot;
			if (p != player)
			{
				// a new character: put the old body back and find the new one
				Restore();
				player = p;
				body = (p != null) ? FindBody(p) : null;
				if (body != null)
				{
					bodyRest = body.localRotation;
					Plugin.L.LogInfo("BodyFacing: body " + Util.Path(body));
				}
			}
			if (body != null && body.WasCollected)
			{
				body = null;
			}
			if (body == null && player != null && Time.unscaledTime > findAt)
			{
				// the body may be built after the character: look again now and then until it is there
				findAt = Time.unscaledTime + 2f;
				body = FindBody(player);
				if (body != null)
				{
					bodyRest = body.localRotation;
					Plugin.L.LogInfo("BodyFacing: body " + Util.Path(body));
				}
			}
			if (player == null)
			{
				return;
			}
			VRRig rig = VRRig.I;
			long tq = PerfDiag.Now;
			bool on = Plugin.BodyFacesHead.Value && rig != null && rig.TrackingValid && Game.FirstPerson && Game.Driving && !Game.InMenu && !Game.BuildMode && !Game.CutsceneOn && !HeldItem.PlayerBusy();
			PerfDiag.Named("tick: BodyFacing busy check", tq);
			Quaternion want = bodyRest;
			// standing still: the character itself turns to where you look, so the game highlights and uses
			// what you look at (while walking it keeps the walking direction, or the walk would stop)
			Vector3 moved = player.position - lastPos;
			moved.y = 0f;
			lastPos = player.position;
			float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
			stillFor = (moved.magnitude / dt < 0.15f) ? stillFor + dt : 0f;
			if (on)
			{
				Vector3 f = rig.Head.forward;
				f.y = 0f;
				if (f.sqrMagnitude > 0.01f && stillFor > 0.25f && Game.LocalPlayer != null)
				{
					Quaternion face = Quaternion.LookRotation(f.normalized, Vector3.up);
					if (Quaternion.Angle(player.rotation, face) > 3f)
					{
						long tr = PerfDiag.Now;
						Game.LocalPlayer.ForceAvatarRotation(face);
						PerfDiag.Named("tick: BodyFacing turn character (game)", tr);
					}
				}
				if (f.sqrMagnitude > 0.01f && body != null)
				{
					// turn the body by the angle between the character's facing and your headset's (about the up axis)
					Vector3 pf = player.forward;
					pf.y = 0f;
					if (pf.sqrMagnitude > 0.01f)
					{
						float yaw = Vector3.SignedAngle(pf, f, Vector3.up);
						Quaternion parent = body.parent.rotation;
						want = Quaternion.Inverse(parent) * Quaternion.AngleAxis(yaw, Vector3.up) * parent * bodyRest;
					}
				}
			}
			if (body == null || (!on && !turned))
			{
				return;
			}
			float a = 1f - Mathf.Exp(-15f * Time.unscaledDeltaTime);
			body.localRotation = Quaternion.Slerp(body.localRotation, want, a);
			turned = on || Quaternion.Angle(body.localRotation, bodyRest) > 0.5f;
			if (!turned)
			{
				body.localRotation = bodyRest;
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 10)
			{
				Plugin.L.LogWarning("BodyFacing: " + ex.Message);
			}
		}
	}

	private static void Restore()
	{
		try
		{
			if (body != null && !body.WasCollected && turned)
			{
				body.localRotation = bodyRest;
			}
		}
		catch
		{
		}
		turned = false;
	}

	/// <summary>The drawn body's own rotation (as the game set it, before any turn) if t is that body.</summary>
	internal static bool Rest(Transform t, out Quaternion rest)
	{
		rest = bodyRest;
		return t != null && body != null && !body.WasCollected && body.Pointer == t.Pointer;
	}

	// The drawn body: "avatarFull" above the character's hand bone (it need not be under the character's own
	// object), else under the character.
	private static Transform FindBody(Transform root)
	{
		Transform h = HeldItem.HandBone;
		for (Transform t = (h != null && !h.WasCollected) ? h.parent : null; t != null; t = t.parent)
		{
			if (t.name == "avatarFull")
			{
				return t;
			}
		}
		foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
		{
			if (t != null && t.name == "avatarFull")
			{
				return t;
			}
		}
		return null;
	}
}
