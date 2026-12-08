using Mdl.Ui;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// The HUD's tool and emote wheels (RadialToolMenu / RadialEmoteMenu): whether one is up. While a wheel is up the
/// game turns walking off, but it is not a menu (Game.InMenu), and the grips and right stick are left to it.
/// </summary>
internal static class Wheels
{
	private static HudMenu hudRoot;
	private static float findAt;
	private static RadialToolMenu tools;
	private static RadialEmoteMenu emotes;

	/// <summary>The game's tool or emote wheel is up.</summary>
	public static bool Open
	{
		get
		{
			Find();
			return Visible(tools) || Visible(emotes);
		}
	}

	private static bool Visible(RadialMenu m)
	{
		try
		{
			return m != null && !m.WasCollected && m.isActiveAndEnabled && m.IsVisible;
		}
		catch
		{
			return false;
		}
	}

	// the HUD's wheels: looked for while there is none (at most once a second)
	private static void Find()
	{
		if (hudRoot != null && !hudRoot.WasCollected)
		{
			return;
		}
		tools = null;
		emotes = null;
		if (Time.unscaledTime < findAt)
		{
			return;
		}
		findAt = Time.unscaledTime + 1f;
		foreach (HudMenu h in Object.FindObjectsByType<HudMenu>(FindObjectsSortMode.None))
		{
			if (h != null)
			{
				hudRoot = h;
				tools = h._radialToolMenu;
				emotes = h._radialEmoteMenu;
				return;
			}
		}
	}
}
