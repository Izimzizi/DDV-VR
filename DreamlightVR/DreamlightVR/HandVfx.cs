using System;
using System.Collections.Generic;
using Mdl.Utils;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// The game's VFX anchors on the character (CharacterVisualNodes), in first person:
///  - the tool cloud: the purple cloud the game plays on the hand's VFX anchor ("_anchor_vfx_hand_left") while you
///    pick a tool sits in the middle of the tool ring while the ring is up, a little behind it, at
///    [UI] ToolCloudScale2; its particles scale with it and stay with it.
///  - the feet: the foot VFX anchors (dust, splashes) stay on the ground under the character, wherever your room-scale
///    feet put the legs.
/// Runs after HeldItem.Place, on the anchors of the visual the hand bones came from (HeldItem.VisualNodes).
/// </summary>
internal static class HandVfx
{
	// the cloud sits this far behind the ring's middle, seen from your head
	private const float CloudBehind = 0.05f;
	// the foot anchors' height over the character's origin
	private const float FootLift = 0.02f;

	private static IntPtr nodesRead;
	private static Transform cloud, footL, footR;
	private static bool cloudSeen;
	private static readonly HashSet<IntPtr> particlesSet = new HashSet<IntPtr>();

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
			CloudToRing();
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
		cloud = footL = footR = null;
		if (p == IntPtr.Zero)
		{
			return;
		}
		try
		{
			GameObject left = nodes.LeftHand;
			cloud = left != null ? left.transform : nodes.RightHand?.transform;
			footL = nodes.LeftFoot?.transform;
			footR = nodes.RightFoot?.transform;
		}
		catch
		{
		}
		if (cloud != null && !cloudSeen)
		{
			cloudSeen = true;
			Plugin.L.LogInfo("Tool effect cloud: " + Util.Path(cloud));
		}
	}

	private static bool Alive(Transform t)
	{
		return t != null && !t.WasCollected;
	}

	private static void CloudToRing()
	{
		if (!Alive(cloud) || !ToolRing.Centre(out Vector3 centre))
		{
			return;
		}
		Vector3 head = VRRig.I.Head.position;
		cloud.position = centre + (centre - head).normalized * CloudBehind;
		float s = Plugin.ToolCloudScale.Value;
		cloud.localScale = new Vector3(s, s, s);
		foreach (ParticleSystem ps in cloud.GetComponentsInChildren<ParticleSystem>(true))
		{
			if (ps == null || !particlesSet.Add(ps.Pointer))
			{
				continue;
			}
			try
			{
				ParticleSystem.MainModule main = ps.main;
				main.scalingMode = ParticleSystemScalingMode.Hierarchy;
				main.simulationSpace = ParticleSystemSimulationSpace.Local;
			}
			catch
			{
			}
		}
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
