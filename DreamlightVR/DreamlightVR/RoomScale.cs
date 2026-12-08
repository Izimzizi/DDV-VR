using Mdl.Avatar;
using UnityEngine;
using UnityEngine.AI;

namespace DreamlightVR;

// First person ([View] RoomScale): walk around your room and the character comes with you. When your neck (your
// head, less how far you lean forward) is more than a few centimetres from the character, the character is moved
// under you, smoothly (closing most of the gap in a fraction of a second), along the ground it can walk on: with
// the game's own walking agent (PlayerAvatar.Agent - the one the stick drives, by its velocity), and the recentred
// spot of your room moves by the same amount, so your view stays put and only the character follows. A wall or a
// drop stops it: then you are out of the body until you step back. Only while you play (not in menus, build
// mode, cutscenes or while the character is busy with something).
internal static class RoomScale
{
	// real metres (times the world's scale): start following past this, stop when this close
	private const float Start = 0.12f;
	private const float Stop = 0.02f;
	// how fast the gap closes (1/s) and the fastest the character follows (real metres a second)
	private const float Rate = 8f;
	private const float Speed = 2.5f;

	private static bool following;
	// blocked: how far you were then (no new try until you are a step further, or back near the character)
	private static float blockedAt = -1f;
	private static NavMeshAgent agent;
	private static Transform agentOf;
	private static int logs;

	public static void Tick()
	{
		VRRig rig = VRRig.I;
		PlayerAvatarAccess();
		if (!Plugin.RoomScale.Value || rig == null || !VRRig.Ready || !rig.TrackingValid || !Game.FirstPerson || !Game.Driving || Game.InMenu
			|| Game.BuildMode || Game.CutsceneOn || Game.PlayerRoot == null || HeldItem.PlayerBusy())
		{
			following = false;
			return;
		}
		Transform ply = Game.PlayerRoot;
		float s = VRRig.S;
		// your neck: the eyes sit in front of it, so a nod or a look down doesn't count as a step
		Vector3 look = rig.Head.forward;
		look.y = 0f;
		Vector3 neck = rig.Head.position - (look.sqrMagnitude > 1e-4f ? look.normalized : Vector3.zero) * (0.1f * s);
		Vector3 off = neck - ply.position;
		off.y = 0f;
		float dist = off.magnitude;
		if (blockedAt >= 0f)
		{
			if (dist < Start * s)
			{
				blockedAt = -1f;
			}
			else if (dist < blockedAt + 0.15f * s)
			{
				return;
			}
		}
		if (!following)
		{
			if (dist < Start * s)
			{
				return;
			}
			following = true;
		}
		if (dist <= Stop * s)
		{
			following = false;
			return;
		}
		float dt = Time.unscaledDeltaTime;
		Vector3 want = off.normalized * Mathf.Min((dist - Stop * s) * (1f - Mathf.Exp(-Rate * dt)), Speed * s * dt);
		Vector3 before = ply.position;
		if (!Move(want))
		{
			return;
		}
		Vector3 moved = ply.position - before;
		moved.y = 0f;
		if (moved.sqrMagnitude > 1e-8f)
		{
			rig.ShiftCentre(moved);
		}
		// blocked (a wall, the edge of the walkable ground): stop until you step out again
		if (want.magnitude > 0.002f * s && moved.magnitude < 0.3f * want.magnitude)
		{
			following = false;
			blockedAt = dist;
			if (logs++ < 20)
			{
				// test: why (the agent's state, how far it went of what was asked)
				string how = agent == null || agent.WasCollected ? "no agent"
					: "agent " + (agent.enabled ? "on" : "off") + ", on navmesh " + agent.isOnNavMesh + ", updatePosition " + agent.updatePosition
						+ ", velocity " + agent.velocity.magnitude.ToString("0.00") + ", path " + agent.hasPath;
				Plugin.L.LogInfo("Room scale: the character can't follow you further (" + dist.ToString("0.00") + " m away; moved " + moved.magnitude.ToString("0.000")
					+ " of " + want.magnitude.ToString("0.000") + " m; " + how + ")");
			}
		}
	}

	private static void PlayerAvatarAccess()
	{
		Transform p = Game.PlayerRoot;
		if (p != agentOf || agent == null || agent.WasCollected)
		{
			agentOf = p;
			agent = null;
			try
			{
				// the game's own (the stick sets its velocity); a child's GetComponentInChildren found another, off
				agent = Game.LocalPlayer != null ? Game.LocalPlayer.Agent : null;
				if (agent == null && p != null)
				{
					agent = p.GetComponentInChildren<NavMeshAgent>();
				}
			}
			catch
			{
			}
		}
	}

	// false: not moved yet (the game is still turning its walking on)
	private static bool Move(Vector3 delta)
	{
		if (agent == null || agent.WasCollected)
		{
			return false;
		}
		if (agent.enabled && agent.isOnNavMesh)
		{
			agent.Move(delta);
			return true;
		}
		// Standing still the game has the agent off and the player's NavMeshObstacle on, which cuts the walkable
		// ground away right round the character (so nothing can be placed next to it). The stick turns walking
		// on first (ControlSchemesUtil.MoveWithAxes: PlayerAvatar.ChangeMovementEnabled(true) - the obstacle off,
		// a frame later the agent on); the same here, then the agent moves the character.
		PlayerAvatar ply = Game.LocalPlayer;
		if (ply != null && Time.unscaledTime >= nextEnable)
		{
			nextEnable = Time.unscaledTime + 0.5f;
			try
			{
				ply.ChangeMovementEnabled(true);
			}
			catch (System.Exception ex)
			{
				Plugin.L.LogWarning("Room scale: turning walking on failed: " + ex.Message);
			}
			if (enableLogs++ < 10)
			{
				// test: how often walking has to be turned on (the game turns it off again when you stand)
				Plugin.L.LogInfo("Room scale: turned the character's walking on (agent " + (agent.enabled ? "on" : "off") + ", on navmesh " + agent.isOnNavMesh + ")");
			}
		}
		return false;
	}

	private static float nextEnable;
	private static int enableLogs;
}
