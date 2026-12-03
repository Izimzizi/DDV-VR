using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Mdl.Avatar;
using Mdl.Navigation;
using UnityEngine;

namespace DDVVR;

/// <summary>
/// Short vibrations for things the game confirms:
///  - an interaction of your character goes through (pick up, harvest, open, talk...): a tap on the main hand;
///  - a fish bites: three quick pulses on the rod hand.
/// Off with [General] Haptics like every other vibration.
/// </summary>
internal static class HapticCues
{
	private static float lastTap;
	private static float bitePulseAt = -1f;
	private static int bitePulsesLeft;

	public static void Install(Harmony h)
	{
		int n = 0;
		HarmonyMethod post = new HarmonyMethod(typeof(HapticCues), nameof(ActionPost));
		foreach (Type t in typeof(PlayerAction).Assembly.GetTypes().Where(t => typeof(PlayerAction).IsAssignableFrom(t) && !t.IsAbstract))
		{
			MethodInfo m = t.GetMethod("ExecuteAction", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
			if (m == null)
			{
				continue;
			}
			try
			{
				h.Patch(m, postfix: post);
				n++;
			}
			catch (Exception ex)
			{
				Plugin.Verbose("Haptic cue: " + t.Name + ": " + ex.Message);
			}
		}
		Plugin.L.LogInfo("Haptic cues: " + n + " interaction types");
	}

	private static void ActionPost(PlayerAvatar avatar)
	{
		try
		{
			if (avatar == null || Game.PlayerT == null || avatar.transform.Pointer != Game.PlayerT.Pointer)
			{
				return;
			}
			float now = Time.unscaledTime;
			if (now - lastTap > 0.15f)
			{
				lastTap = now;
				Controls.Haptic(Hand.Main, 0.35f, 0.04f);
			}
		}
		catch
		{
		}
	}

	/// <summary>A fish has just bitten (ToolCast).</summary>
	public static void FishBite()
	{
		bitePulsesLeft = 3;
		bitePulseAt = Time.unscaledTime;
	}

	/// <summary>Once a frame: plays the rest of a pulse pattern.</summary>
	public static void Update()
	{
		if (bitePulsesLeft > 0 && Time.unscaledTime >= bitePulseAt)
		{
			bitePulsesLeft--;
			bitePulseAt = Time.unscaledTime + 0.12f;
			Controls.Haptic(Hand.Main, 0.9f, 0.06f);
		}
	}
}
