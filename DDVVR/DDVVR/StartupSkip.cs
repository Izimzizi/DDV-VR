using System;
using HarmonyLib;
using UnityEngine;

namespace DDVVR;

// [General] SkipIntros (off by default): skips the logo / notice splash screens at startup, the start menu's
// copyright / warning screen and the intro video, so the game reaches the main menu sooner (they are hard to sit
// through in VR). It uses the game's own skip, so whatever loads behind the splash screens still loads: the
// screens get no display time, and the skip is pressed for each one as it comes (the game takes one press only
// once a screen is up). Unity's own start-up splash is stopped too.
internal static class StartupSkip
{
	private static float nextSkip;

	private static string shown = "";

	private static int logs;

	public static void Install(Harmony h)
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
			h.Patch(AccessTools.Method(typeof(SplashScreenManager), "Start"), prefix: new HarmonyMethod(typeof(StartupSkip), nameof(SplashStartPre)));
			h.Patch(AccessTools.Method(typeof(SplashScreenManager), "Update"), postfix: new HarmonyMethod(typeof(StartupSkip), nameof(SplashUpdatePost)));
			h.Patch(AccessTools.Method(typeof(IntroVideoMenu), "PlayVideo"), postfix: new HarmonyMethod(typeof(StartupSkip), nameof(IntroVideoPost)));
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

	// The start menu's copyright / warning screen gets no delay, display or fade time. Its steps are async methods
	// (CancellationToken in, Task out) and patching them crashed the game at times, so the start menu is not
	// patched. The game reads the copyright times in the frame it creates the start menu, so Tick (every frame from
	// VRBehaviour) sets them on the loaded start menu prefab before then, and the menu made from it starts with
	// them. As a fallback the copyright panel is shrunk to nothing while it is up (its fade sets the alpha each
	// frame, but not the scale). The screen itself still runs, as it sets up the start menu.
	private static bool menuDone;

	private static Mdl.Ui.NewStartMenu menu;

	private static float menuFoundAt;

	private static float panelUpAt = -1f;

	private static CanvasGroup hiddenPanel;

	private static Vector3 panelScale;

	private static int prefabs;

	public static void Tick()
	{
		if (menuDone)
		{
			return;
		}
		if (!Plugin.SkipIntros.Value)
		{
			menuDone = true;
			return;
		}
		try
		{
			Mdl.Ui.NewStartMenu cur = FindStartMenu();
			if (cur == null)
			{
				ShortenLoaded();
				return;
			}
			if (menu == null || menu.Pointer != cur.Pointer)
			{
				menu = cur;
				menuFoundAt = Time.realtimeSinceStartup;
				Plugin.L.LogInfo("Intros: at " + menuFoundAt.ToString("0.0") + " s start menu found (" + cur.gameObject.name + "), copyright / warning screen (delay " + cur._copyrightDelay + " s, shown " + cur._copyrightShowDuration + " s, fades " + cur._copyrightFadeInDuration + " / " + cur._copyrightFadeOutDuration + " s)" + (prefabs > 0 ? "" : " - start menu prefab not seen before it"));
				Shorten(cur);
			}
			CanvasGroup panel = menu._copyrightPanel;
			float now = Time.realtimeSinceStartup;
			if (panel != null)
			{
				bool up = panel.alpha > 0.001f && panel.gameObject.activeInHierarchy;
				if (up && panelUpAt < 0f)
				{
					panelUpAt = now;
					hiddenPanel = panel;
					panelScale = panel.transform.localScale;
					panel.transform.localScale = Vector3.zero;
					Plugin.L.LogInfo("Intros: at " + now.ToString("0.0") + " s copyright panel up (" + panel.gameObject.name + ") - hidden");
				}
				else if (!up && panelUpAt >= 0f && now - panelUpAt > 0.05f)
				{
					Plugin.L.LogInfo("Intros: at " + now.ToString("0.0") + " s copyright panel done after " + (now - panelUpAt).ToString("0.00") + " s");
					RestorePanel();
					menuDone = true;
				}
			}
			if (!menuDone && now - menuFoundAt > 20f)
			{
				Plugin.L.LogInfo("Intros: copyright panel " + (panelUpAt < 0f ? "never seen" : "still up") + " 20 s after the start menu was found - no longer watched");
				RestorePanel();
				menuDone = true;
			}
		}
		catch (Exception ex)
		{
			menuDone = true;
			try
			{
				RestorePanel();
			}
			catch
			{
			}
			Plugin.L.LogWarning("Intros: start menu copyright screen not shortened: " + ex.Message);
		}
	}

	private static void RestorePanel()
	{
		if (hiddenPanel != null)
		{
			hiddenPanel.transform.localScale = panelScale;
		}
		hiddenPanel = null;
	}

	// start menus loaded but not in the scene yet (the prefab the game makes the start menu from)
	private static void ShortenLoaded()
	{
		foreach (Mdl.Ui.NewStartMenu x in Resources.FindObjectsOfTypeAll<Mdl.Ui.NewStartMenu>())
		{
			if (x._copyrightShowDuration > 0.01f || x._copyrightDelay > 0f)
			{
				Plugin.L.LogInfo("Intros: at " + Time.realtimeSinceStartup.ToString("0.0") + " s start menu prefab loaded (" + x.gameObject.name + ", delay " + x._copyrightDelay + " s, shown " + x._copyrightShowDuration + " s, fades " + x._copyrightFadeInDuration + " / " + x._copyrightFadeOutDuration + " s) - no display time");
				Shorten(x);
				prefabs++;
			}
		}
	}

	private static void Shorten(Mdl.Ui.NewStartMenu m)
	{
		m._copyrightDelay = 0f;
		m._copyrightShowDuration = 0.01f;
		m._copyrightFadeInDuration = 0.01f;
		m._copyrightFadeOutDuration = 0.01f;
	}

	// the running start menu (the game's own Instance), else the active one of those that exist
	private static Mdl.Ui.NewStartMenu FindStartMenu()
	{
		Mdl.Ui.IStartMenu inst = Mdl.Ui.NewStartMenu.Instance;
		Mdl.Ui.NewStartMenu m = inst != null ? inst.TryCast<Mdl.Ui.NewStartMenu>() : null;
		if (m != null)
		{
			return m;
		}
		Mdl.Ui.NewStartMenu found = null;
		foreach (Mdl.Ui.NewStartMenu x in UnityEngine.Object.FindObjectsOfType<Mdl.Ui.NewStartMenu>(true))
		{
			if (found == null || x.isActiveAndEnabled)
			{
				found = x;
			}
		}
		return found;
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
