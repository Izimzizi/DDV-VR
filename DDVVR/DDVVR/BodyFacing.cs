using System;
using UnityEngine;

namespace DDVVR;

// First person ([View] BodyFacesHead): the character's body faces where your headset faces, also when you walk
// sideways or backwards. Only the drawn body (avatarFull) is turned; the character itself keeps the game's
// facing, so walking is unchanged (turning the character itself stopped it when walking backwards). Not while
// the character is busy (using a tool, talking, sitting, ...): the body eases back to the game's facing.
internal static class BodyFacing
{
	private static Transform player;

	private static Transform body;

	private static Quaternion bodyRest;

	private static bool turned;

	private static int logs;

	public static void Tick()
	{
		try
		{
			Transform p = Game.PlayerT;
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
			if (body == null || body.WasCollected)
			{
				body = null;
				return;
			}
			VRRig rig = VRRig.I;
			bool on = Plugin.BodyFacesHead.Value && rig != null && rig.TrackingValid && Game.FirstPerson && Game.Driving && !Game.MenuContext && !Game.BuildMode && !Game.InCutscene && !HeldItem.PlayerBusy();
			Quaternion want = bodyRest;
			if (on)
			{
				Vector3 f = rig.Head.forward;
				f.y = 0f;
				if (f.sqrMagnitude > 0.01f)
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
			if (!on && !turned)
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

	private static Transform FindBody(Transform root)
	{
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
