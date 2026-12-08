using Mdl.Navigation;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Where the current view (Game.View) puts you, worked out every frame before the eyes draw (VRRig.Place):
///  Position - the world point the rig is placed on;
///  Point    - what of your room lands there: your eyes, your floor, or the diorama table top;
///  Scale    - game metres per real metre;
///  Yaw      - the rig's facing, taken over when FollowYaw (else the rig keeps its own: turning, diorama twist).
/// </summary>
internal static class ViewAnchor
{
	public enum Kind { Eyes, Feet, Table }

	public static Vector3 Position { get; private set; }
	public static Kind Point { get; private set; } = Kind.Eyes;
	public static float Scale { get; private set; } = 1f;
	public static float Yaw { get; private set; }
	public static bool FollowYaw { get; private set; }

	/// <summary>The character's eye height above its feet (game metres), steadied. First person scales the world by
	/// it over your own eye height, so your eyes are where the character's are.</summary>
	public static float CharacterEyeHeight { get; private set; } = 1.8f;

	private static bool eyeKnown;
	private static bool fromEyes;
	private static Transform gameAnchor;
	private static Transform headT;

	private static Vector3 smoothed;
	private static bool smoothing;

	// build mode: the point the game's build camera looks at
	private static Vector3 buildFocus;
	private static bool buildFocusKnown;

	/// <summary>A new view or game camera: no smoothing from the old spot.</summary>
	public static void ViewChanged(Game.ViewKind v)
	{
		smoothing = false;
		buildFocusKnown = false;
		if (v == Game.ViewKind.FirstPerson)
		{
			eyeKnown = false;
			ReadCharacterEye();
			Plugin.L.LogInfo("First person: the character's eyes are " + CharacterEyeHeight.ToString("F2") + " m above its feet, yours " + VRRig.UserEyeHeight.ToString("F2") + " m" + (Plugin.MatchCharacterSize.Value ? ": the world is scaled by " + FirstPersonScale.ToString("0.00") : " (life size)"));
		}
	}

	/// <summary>A new local player: find its first-person camera spot and head again.</summary>
	public static void PlayerChanged(Transform player)
	{
		gameAnchor = null;
		headT = null;
		eyeKnown = false;
		if (player == null)
		{
			return;
		}
		try
		{
			// the game's own first-person camera sits on OrbitCameraTarget.anchor (FirstPersonCamera.GetAnchorPosition)
			OrbitCameraTarget target = player.GetComponentInChildren<OrbitCameraTarget>(true);
			gameAnchor = target != null ? target.anchor : null;
		}
		catch
		{
		}
		headT = HeadBone(player);
		Plugin.L.LogInfo("Player: " + Util.Path(player) + ", first-person spot " + (gameAnchor != null ? Util.Path(gameAnchor) : "not found") + ", head " + (headT != null ? Util.Path(headT) : "not found"));
	}

	private static Transform HeadBone(Transform player)
	{
		try
		{
			foreach (Animator a in player.GetComponentsInChildren<Animator>(true))
			{
				Transform head = a != null && a.isHuman ? a.GetBoneTransform(HumanBodyBones.Head) : null;
				if (head != null)
				{
					return head;
				}
			}
			foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
			{
				string n = t.name.ToLowerInvariant();
				if (n == "head" || n.EndsWith("_head") || n.EndsWith(":head") || n.EndsWith(" head"))
				{
					return t;
				}
			}
		}
		catch
		{
		}
		return null;
	}

	private static float FirstPersonScale => Plugin.MatchCharacterSize.Value ? Mathf.Clamp(CharacterEyeHeight / VRRig.UserEyeHeight, 0.3f, 3f) : 1f;

	// The character's eye height from the game's first-person spot (steady), else its head bone. Followed slowly and
	// only while the character stands normally, so sitting, digging or emotes don't change the world's scale.
	private static void ReadCharacterEye()
	{
		Transform player = Game.PlayerRoot;
		if (player == null)
		{
			return;
		}
		float h;
		bool full = FullBody.EyeHeight(out float eyes);
		if (full != fromEyes)
		{
			// Full body on / off: take the new height at once
			fromEyes = full;
			eyeKnown = false;
			if (gameAnchor != null && !gameAnchor.WasCollected)
			{
				Plugin.L.LogInfo("First person: eye height from " + (full ? "the eye bones " + eyes.ToString("F2") : "the first-person spot") + " (the spot gives "
					+ (gameAnchor.position.y - player.position.y - 0.1f).ToString("F2") + ") m above the feet");
			}
		}
		if (full)
		{
			h = eyes;
		}
		else if (gameAnchor != null && !gameAnchor.WasCollected)
		{
			h = gameAnchor.position.y - player.position.y - 0.1f;
		}
		else if (headT != null && !headT.WasCollected)
		{
			h = headT.position.y - player.position.y + 0.08f;
		}
		else
		{
			return;
		}
		if (h < 0.5f || h > 3.5f)
		{
			return;
		}
		if (!eyeKnown || full)
		{
			// full body's height is already held steady (FullBody.EyeHeight): taken as it is, never eased
			eyeKnown = true;
			CharacterEyeHeight = h;
		}
		else if (!HeldItem.PlayerBusy())
		{
			CharacterEyeHeight = Mathf.MoveTowards(CharacterEyeHeight, h, 0.05f * Time.unscaledDeltaTime);
		}
	}

	public static void Update(VRRig rig)
	{
		Scale = 1f;
		Point = Kind.Eyes;
		FollowYaw = false;
		Yaw = rig.RootYaw;
		switch (Game.View)
		{
		case Game.ViewKind.TitleRoom:
			Position = MenuTheater.EyePos;
			FollowYaw = true;
			Yaw = 0f;
			smoothing = false;
			break;
		case Game.ViewKind.FirstPerson when Game.PlayerRoot != null:
			ReadCharacterEye();
			Scale = FirstPersonScale;
			Point = Kind.Feet;
			Position = Smooth(Game.PlayerRoot.position);
			break;
		case Game.ViewKind.Diorama:
			Scale = Diorama.Scale;
			Point = Kind.Table;
			Position = Smooth(Diorama.Pivot);
			break;
		case Game.ViewKind.BuildDiorama when Game.GameYawKnown:
			// the table turns with the game's build camera, so the stick moves the cursor away from you
			Scale = Diorama.Scale;
			Point = Kind.Table;
			FollowYaw = true;
			Yaw = Game.GameYaw;
			Position = Smooth(BuildFocus() + Diorama.Pan);
			break;
		default:
			if (Game.GameYawKnown)
			{
				// from the game's camera, life size
				FollowYaw = true;
				Yaw = Game.GameYaw;
				Position = Smooth(Game.GameCamPos);
			}
			else
			{
				Position = rig.Root.position;
			}
			break;
		}
	}

	// Build mode: where the build camera's view ray meets the ground (what it is looking at), height steadied so
	// the table doesn't jump when the ray crosses furniture.
	private static Vector3 BuildFocus()
	{
		Vector3 from = Game.GameCamPos, dir = Game.GameCamForward;
		Vector3 hitPoint;
		if (Physics.Raycast(from, dir, out RaycastHit hit, 300f, Physics.DefaultRaycastLayers & ~(1 << 5), QueryTriggerInteraction.Ignore))
		{
			hitPoint = hit.point;
		}
		else
		{
			// nothing hit: the floor at the last height (or the character's)
			float y = buildFocusKnown ? buildFocus.y : (Game.PlayerRoot != null ? Game.PlayerRoot.position.y : from.y - 10f);
			float down = -dir.y;
			hitPoint = down > 0.05f ? from + dir * ((from.y - y) / down) : new Vector3(from.x, y, from.z) + new Vector3(dir.x, 0f, dir.z).normalized * 10f;
		}
		if (!buildFocusKnown)
		{
			buildFocusKnown = true;
			buildFocus = hitPoint;
		}
		else
		{
			buildFocus.x = hitPoint.x;
			buildFocus.z = hitPoint.z;
			buildFocus.y = Mathf.Lerp(buildFocus.y, hitPoint.y, 1f - Mathf.Exp(-2f * Time.unscaledDeltaTime));
		}
		return buildFocus;
	}

	// [Camera] AnchorSmoothing: eases out bumps of the anchor (0 = off); a jump of 2 m or more is taken at once.
	private static Vector3 Smooth(Vector3 target)
	{
		float rate = Plugin.AnchorSmoothing.Value;
		if (rate > 0f && smoothing && (target - smoothed).sqrMagnitude < 4f)
		{
			smoothed = Vector3.Lerp(smoothed, target, 1f - Mathf.Exp(-rate * Time.unscaledDeltaTime));
		}
		else
		{
			smoothed = target;
		}
		smoothing = true;
		return smoothed;
	}
}
