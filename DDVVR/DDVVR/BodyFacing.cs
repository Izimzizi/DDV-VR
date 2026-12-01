using System;
using System.Reflection;
using HarmonyLib;
using Mdl.Navigation;
using UnityEngine;

namespace DDVVR;

// First person ([Movement] BodyFacesHead): the character faces where your headset faces, also when you walk
// sideways or backwards (the game would turn it to the walking direction). Right after the game moves the
// character each frame. Not while the character is busy (using a tool, talking, sitting, ...), where the game
// turns it to what it is doing.
internal static class BodyFacing
{
	private static int logs;

	public static void Install(Harmony h)
	{
		try
		{
			MethodInfo m = AccessTools.Method(typeof(PlayerNavigation), "MoveCharacter");
			if (m == null)
			{
				Plugin.L.LogWarning("BodyFacing: PlayerNavigation.MoveCharacter not found - the body follows the game's facing");
				return;
			}
			h.Patch(m, null, new HarmonyMethod(typeof(BodyFacing), nameof(MovePost)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("BodyFacing: patch failed: " + ex.Message);
		}
	}

	private static void MovePost()
	{
		try
		{
			VRRig rig = VRRig.I;
			if (!Plugin.BodyFacesHead.Value || rig == null || !rig.TrackingValid || !Game.FirstPerson || !Game.Driving || Game.MenuContext || Game.BuildMode || Game.InCutscene || Game.Ply == null || HeldItem.PlayerBusy())
			{
				return;
			}
			Vector3 f = rig.Head.forward;
			f.y = 0f;
			if (f.sqrMagnitude < 0.01f)
			{
				// looking straight up or down: keep the facing
				return;
			}
			Quaternion want = Quaternion.LookRotation(f.normalized, Vector3.up);
			if (Quaternion.Angle(Game.Ply.transform.rotation, want) > 0.5f)
			{
				Game.Ply.ForceAvatarRotation(want);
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
}
