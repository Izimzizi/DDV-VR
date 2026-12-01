using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DDVVR;

// [General] SkipIntros: skips the logo / health-notice splash screens at startup and the intro video, as if the
// skip button had been pressed, so the game reaches the main menu sooner (they are hard to sit through in VR).
// It uses the game's own skip, so whatever loads behind the splash screens still loads: the screens get no display
// time, and the skip is pressed for each one as it comes (the game takes one press only once a screen is up).
// Unity's own start-up splash is stopped too.
internal static class StartupSkip
{
	private static float nextSkip;

	private static string shown = "";

	private static int logs;

	private static float nextScan;

	private static string lastScreens = "";

	private static int scanLogs;

	private const string Sep = "\n    ";

	// Startup diagnostic (SkipIntros on, first 3 minutes): which UI screens are up and
	// when, to find the ones the skip doesn't reach yet.
	public static void Tick()
	{
		float t = Time.realtimeSinceStartup;
		if (!Plugin.SkipIntros.Value || t > 180f || scanLogs >= 40 || Time.unscaledTime < nextScan)
		{
			return;
		}
		nextScan = Time.unscaledTime + 0.5f;
		try
		{
			System.Collections.Generic.SortedSet<string> set = new System.Collections.Generic.SortedSet<string>();
			foreach (UnityEngine.UI.Graphic g in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Graphic>())
			{
				if (g == null || !g.isActiveAndEnabled || g.canvasRenderer == null || g.canvasRenderer.GetAlpha() < 0.05f)
				{
					continue;
				}
				Rect r = g.rectTransform.rect;
				if (r.width * r.height < 200f * 100f)
				{
					continue;
				}
				// the screen: the object 3 levels under the canvas root
				Transform x = g.transform;
				System.Collections.Generic.List<Transform> chain = new System.Collections.Generic.List<Transform>();
				while (x != null)
				{
					chain.Insert(0, x);
					x = x.parent;
				}
				// the screen: 3 levels under the canvas root, or the panel inside the start menu
				int depth = 3;
				for (int ci = 0; ci < chain.Count; ci++)
				{
					if (chain[ci].name.StartsWith("NewStartMenu"))
					{
						depth = ci + 1;
						break;
					}
				}
				Transform scr = chain[Math.Min(depth, chain.Count - 1)];
				string comps = "";
				foreach (Component c in scr.GetComponents<Component>())
				{
					string n = c != null ? c.GetIl2CppType().Name : "";
					if (n.Length > 0 && n != "RectTransform" && n != "CanvasRenderer" && n != "Image" && n != "CanvasGroup")
					{
						comps += " " + n;
					}
				}
				set.Add(Util.Path(scr) + " [" + comps.Trim() + "]");
				if (set.Count > 12)
				{
					break;
				}
			}
			string now = string.Join(Sep, set);
			if (now != lastScreens)
			{
				lastScreens = now;
				scanLogs++;
				Plugin.L.LogInfo("Intros: at " + t.ToString("0.0") + " s on screen:" + Sep +(now.Length > 0 ? now : "(nothing)"));
			}
		}
		catch (Exception ex)
		{
			scanLogs++;
			Plugin.L.LogWarning("Intros scan: " + ex.Message);
		}
	}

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
			// the start menu's own steps before "press any key": the copyright / warning screen is skipped, the
			// others are only logged (the disclaimer may need an answer)
			h.Patch(AccessTools.Method(typeof(Mdl.Ui.NewStartMenu), "ShowCopyright"), prefix: new HarmonyMethod(typeof(StartupSkip), nameof(CopyrightPre)));
			foreach (string m in new string[] { "ShowDisclaimer", "ShowInitialCutscene", "ShowCutscene", "ShowNotificationsOptIn", "ShowDLCDownloader", "ShowStart" })
			{
				h.Patch(AccessTools.Method(typeof(Mdl.Ui.NewStartMenu), m), prefix: new HarmonyMethod(typeof(StartupSkip), nameof(StepPre)));
			}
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

	private static bool CopyrightPre(ref Il2CppSystem.Threading.Tasks.Task __result)
	{
		if (!Plugin.SkipIntros.Value)
		{
			StepLog("ShowCopyright");
			return true;
		}
		Plugin.L.LogInfo("Intros: at " + Time.realtimeSinceStartup.ToString("0.0") + " s start menu copyright / warning screen skipped");
		__result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
		return false;
	}

	private static void StepPre(MethodBase __originalMethod)
	{
		StepLog(__originalMethod.Name);
	}

	private static void StepLog(string step)
	{
		if (logs++ < 40)
		{
			Plugin.L.LogInfo("Intros: at " + Time.realtimeSinceStartup.ToString("0.0") + " s start menu step " + step);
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
