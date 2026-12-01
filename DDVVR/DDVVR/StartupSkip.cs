using System;
using HarmonyLib;
using UnityEngine;

namespace DDVVR;

// [General] SkipIntros: skips the logo / health-notice splash screens at startup and the intro video, as if the
// skip button had been pressed, so the game reaches the main menu sooner (they are hard to sit through in VR).
// It uses the game's own skip, so whatever loads behind the splash screens still loads.
internal static class StartupSkip
{
	private static SplashScreenManager skipped;

	public static void Install(Harmony h)
	{
		try
		{
			h.Patch(AccessTools.Method(typeof(SplashScreenManager), "Update"), postfix: new HarmonyMethod(typeof(StartupSkip), nameof(SplashUpdatePost)));
			h.Patch(AccessTools.Method(typeof(IntroVideoMenu), "PlayVideo"), postfix: new HarmonyMethod(typeof(StartupSkip), nameof(IntroVideoPost)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Intro skip not installed: " + ex.Message);
		}
	}

	// once per splash screen, its first frame after Start
	private static void SplashUpdatePost(SplashScreenManager __instance)
	{
		if (!Plugin.SkipIntros.Value || __instance == null || __instance == skipped)
		{
			return;
		}
		skipped = __instance;
		try
		{
			__instance.SkipSplashScreen();
			Plugin.L.LogInfo("Intros: splash screens skipped");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Intros: could not skip the splash screens: " + ex.Message);
		}
	}

	private static void IntroVideoPost(IntroVideoMenu __instance)
	{
		if (!Plugin.SkipIntros.Value || __instance == null)
		{
			return;
		}
		try
		{
			__instance.OnSkipClickedHandler();
			Plugin.L.LogInfo("Intros: intro video skipped");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Intros: could not skip the intro video: " + ex.Message);
		}
	}
}
