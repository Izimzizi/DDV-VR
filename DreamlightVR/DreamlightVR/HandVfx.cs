using System;
using Mdl.Utils;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// The game's foot VFX anchors on the character (CharacterVisualNodes), in first person: the dust and splashes stay
/// on the ground under the character, wherever your room-scale feet put the legs.
/// Runs after HeldItem.Place, on the anchors of the visual the hand bones came from (HeldItem.VisualNodes).
/// </summary>
internal static class HandVfx
{
	// the foot anchors' height over the character's origin
	private const float FootLift = 0.02f;

	private static IntPtr nodesRead;
	private static Transform footL, footR;

	/// <summary>Pose handler (VRRig.PoseUpdated).</summary>
	public static void Pose()
	{
		if (!VRRig.Ready || !Game.FirstPerson || Game.PlayerRoot == null)
		{
			return;
		}
		ReadNodes();
		try
		{
			PinToFeet();
		}
		catch
		{
		}
	}

	// The anchors, read once per visual (the game's node getters search the hierarchy when a node is missing).
	private static void ReadNodes()
	{
		CharacterVisualNodes nodes = HeldItem.VisualNodes;
		IntPtr p = nodes != null && !nodes.WasCollected ? nodes.Pointer : IntPtr.Zero;
		if (p == nodesRead)
		{
			return;
		}
		nodesRead = p;
		footL = footR = null;
		if (p == IntPtr.Zero)
		{
			return;
		}
		try
		{
			footL = nodes.LeftFoot?.transform;
			footR = nodes.RightFoot?.transform;
		}
		catch
		{
		}
	}

	private static bool Alive(Transform t)
	{
		return t != null && !t.WasCollected;
	}

	private static void PinToFeet()
	{
		float y = Game.PlayerRoot.position.y + FootLift;
		ToHeight(footL, y);
		ToHeight(footR, y);
	}

	private static void ToHeight(Transform t, float y)
	{
		if (Alive(t))
		{
			Vector3 p = t.position;
			p.y = y;
			t.position = p;
		}
	}
}
