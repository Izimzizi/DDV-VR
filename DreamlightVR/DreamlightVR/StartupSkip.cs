using System;
using HarmonyLib;
using UnityEngine;

namespace DreamlightVR;

// [General] SkipIntros (off by default): skips the logo / notice splash screens at startup and the intro video,
// so the game reaches the main menu sooner (they are hard to sit through in VR). The start menu's copyright /
// warning screen stays: its times can't be changed without patching the start menu's async steps, which crashed
// the game. It uses the game's own skip, so whatever loads behind the splash screens still loads: the
// screens get no display time, and the skip is pressed for each one as it comes (the game takes one press only
// once a screen is up). Unity's own start-up splash is stopped too.
internal static class StartupSkip
{
	private static float nextSkip;

	private static string shown = "";

	private static int logs;

	public static void ApplyPatches(Harmony harmony)
	{
		try
		{
			if (Plugin.SkipIntros.Value && !UnityEngine.Rendering.SplashScreen.isFinished)
			{
				UnityEngine.Rendering.SplashScreen.Stop(UnityEngine.Rendering.SplashScreen.StopBehavior.StopImmediate);
				Plugin.L.LogInfo("Intros: Unity splash stopped");
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Intros: Unity splash not stopped: " + ex.Message);
		}
		try
		{
			harmony.Patch(AccessTools.Method(typeof(SplashScreenManager), "Start"), prefix: new HarmonyMethod(typeof(StartupSkip), nameof(SplashStartPre)));
			harmony.Patch(AccessTools.Method(typeof(SplashScreenManager), "Update"), postfix: new HarmonyMethod(typeof(StartupSkip), nameof(SplashUpdatePost)));
			harmony.Patch(AccessTools.Method(typeof(IntroVideoMenu), "PlayVideo"), postfix: new HarmonyMethod(typeof(StartupSkip), nameof(IntroVideoPost)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Intro skip not installed: " + ex.Message);
		}
	}

	// no display or fade time for the screens; not the first launch (which shows them unskippable)
	private static void SplashStartPre(SplashScreenManager __instance)
	{
		if (!Plugin.SkipIntros.Value || __instance == null)
		{
			return;
		}
		try
		{
			Plugin.L.LogInfo("Intros: splash screens (interval " + __instance._intervalSeconds + " s, fade " + __instance._fadeSeconds + " s, first launch " + __instance.firstLaunch + ") - no display time");
			__instance._intervalSeconds = 0.01f;
			__instance._fadeSeconds = 0.01f;
			__instance.firstLaunch = false;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Intros: " + ex.Message);
		}
	}

	// press the skip for each screen as it comes up
	private static void SplashUpdatePost(SplashScreenManager __instance)
	{
		if (!Plugin.SkipIntros.Value || __instance == null)
		{
			return;
		}
		try
		{
			GameObject cur = __instance._currentObject;
			string n = cur != null ? cur.name : "";
			if (n != shown)
			{
				shown = n;
				nextSkip = 0f;
				if (logs++ < 20)
				{
					Plugin.L.LogInfo("Intros: at " + Time.realtimeSinceStartup.ToString("0.0") + " s splash screen now " + (n.Length > 0 ? n : "(none)"));
				}
			}
			if (Time.unscaledTime < nextSkip)
			{
				return;
			}
			nextSkip = Time.unscaledTime + 0.2f;
			__instance.SkipSplashScreen();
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
