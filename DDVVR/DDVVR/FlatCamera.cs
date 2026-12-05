using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DDVVR;

/// <summary>
/// The game's flat camera (the one that draws to the window) must not draw the scene a third time: the VR eyes do.
///  - The game camera is made a URP Overlay camera, which draws nothing outside a camera stack.
///  - Cameras the game stacks on it (except the VR screen's UI camera) get an empty culling mask.
/// The layers they drew are remembered: together they are what the eyes draw (SceneMask).
/// </summary>
internal static class FlatCamera
{
	// every silenced camera and the layers it drew
	private static readonly Dictionary<IntPtr, (Camera cam, int mask)> silenced = new Dictionary<IntPtr, (Camera, int)>();

	// the game camera's own post-processing flag, before anything of ours changed it
	private static readonly Dictionary<IntPtr, bool> gamePost = new Dictionary<IntPtr, bool>();

	private static bool logged;

	/// <summary>Before the eyes draw, every frame (the game may put things back or stack new cameras).</summary>
	public static void Silence(Camera game)
	{
		if (game == null || game.WasCollected)
		{
			return;
		}
		try
		{
			UniversalAdditionalCameraData data = Util.UData(game);
			OriginalPostProcessing(game, data);
			// the game camera keeps its mask (the game changes it) but draws nothing as an overlay
			silenced[game.Pointer] = (game, game.cullingMask);
			if (data.renderType != CameraRenderType.Overlay)
			{
				data.renderType = CameraRenderType.Overlay;
				if (!logged)
				{
					logged = true;
					Plugin.L.LogInfo("Flat game camera switched off (the VR eyes draw the scene)");
				}
			}
			Il2CppSystem.Collections.Generic.List<Camera> stack = data.cameraStack;
			if (stack == null)
			{
				return;
			}
			for (int i = 0; i < stack.Count; i++)
			{
				Camera c = stack[i];
				if (c != null && (UIPanel.UICamera == null || c.Pointer != UIPanel.UICamera.Pointer))
				{
					Empty(c);
				}
			}
		}
		catch (Exception ex)
		{
			if (!logged)
			{
				logged = true;
				Plugin.L.LogWarning("Could not switch the flat camera off: " + ex.Message);
			}
		}
	}

	private static void Empty(Camera c)
	{
		int mask = c.cullingMask;
		bool known = silenced.ContainsKey(c.Pointer);
		if (mask != 0)
		{
			if (!known)
			{
				Plugin.L.LogInfo("Camera " + Util.Path(c.transform) + " (stacked on the game camera, mask 0x" + mask.ToString("X8") + ") is drawn by the VR eyes");
			}
			silenced[c.Pointer] = (c, mask);
			c.cullingMask = 0;
		}
		else if (!known)
		{
			silenced[c.Pointer] = (c, 0);
		}
	}

	/// <summary>The game camera's post-processing flag as the game set it (first value seen).</summary>
	public static bool OriginalPostProcessing(Camera game, UniversalAdditionalCameraData data)
	{
		if (game == null)
		{
			return true;
		}
		if (!gamePost.TryGetValue(game.Pointer, out bool post))
		{
			post = data == null || data.renderPostProcessing;
			gamePost[game.Pointer] = post;
		}
		return post;
	}

	/// <summary>A camera the mod stopped drawing to the window (or the game camera itself).</summary>
	public static bool IsFlat(Camera c)
	{
		return c != null && (silenced.ContainsKey(c.Pointer) || (Game.MainCam != null && c.Pointer == Game.MainCam.Pointer));
	}

	/// <summary>The layers the eyes draw: everything the silenced cameras drew (layer 0 always). [UI] HudOnScreen
	/// leaves the UI layer (5) to the VR screen unless world prompts or the hand HUD take it.</summary>
	public static int SceneMask()
	{
		int mask = 0;
		foreach (var entry in silenced.Values)
		{
			if (entry.cam != null && !entry.cam.WasCollected)
			{
				mask |= entry.mask;
			}
		}
		if (Game.MainCam != null && !Game.MainCam.WasCollected)
		{
			mask |= Game.MainCam.cullingMask;
		}
		if (Plugin.HudOnScreen.Value && !WorldIcons.Active && !HandHud.Active)
		{
			mask &= ~(1 << 5);
		}
		return mask == 0 ? -1 : mask | 1;
	}
}
