using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DreamlightVR;

// Picture effects: [Camera] NoDepthOfField (depth of field and motion blur), NoFog (the game's weather fog pass and
// Unity's scene fog) and DetailDistance (Unity's LOD bias).
internal static partial class RenderFix
{
	private static float pictureDue;

	// Picture-effect profiles are searched again after a scene loads or unloads (and every 30 s, for profiles that
	// come in some other way): the search is slow enough to hitch a frame.
	private static bool scenesChanged = true;

	private static float searchDue;

	private static UnityAction<Scene, LoadSceneMode> onSceneLoaded;

	private static UnityAction<Scene> onSceneUnloaded;

	// The depth of field / motion blur components found, with whether the game had each on.
	private static readonly List<VolumeComponent> blurs = new List<VolumeComponent>();

	private static readonly Dictionary<IntPtr, bool> blurGameOn = new Dictionary<IntPtr, bool>();

	private static int pictureLogs;

	private static bool sceneFogTaken;

	private static bool weatherFogShown = true;

	// LOD bias: the game's own value, and what the mod last set (a different value means the game set a new one).
	private static float gameLodBias = 1f;

	private static float lodBiasWeSet = -1f;

	private static void InstallPicture(HarmonyLib.Harmony h)
	{
		// The game's fog / haze is its weather render pass (it doesn't use Unity's scene fog). The game sets the
		// pass's own static switch as the weather changes (setting it from the mod flickered), so NoFog skips the pass.
		try
		{
			h.Patch(HarmonyLib.AccessTools.Method(typeof(Mdl.Graphic.FogPass), "RecordRenderGraph"),
				prefix: new HarmonyLib.HarmonyMethod(typeof(RenderFix), nameof(WeatherFogPrefix)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("The weather fog switch is not installed: " + ex.Message);
		}
		try
		{
			onSceneLoaded = DelegateSupport.ConvertDelegate<UnityAction<Scene, LoadSceneMode>>(
				new Action<Scene, LoadSceneMode>((Scene s, LoadSceneMode m) => scenesChanged = true));
			onSceneUnloaded = DelegateSupport.ConvertDelegate<UnityAction<Scene>>(new Action<Scene>((Scene s) => scenesChanged = true));
			SceneManager.add_sceneLoaded(onSceneLoaded);
			SceneManager.add_sceneUnloaded(onSceneUnloaded);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Scene changes are not followed for picture effects (searched every 30 s): " + ex.Message);
		}
		Plugin.NoDepthOfField.SettingChanged += PictureSettingChanged;
		Plugin.NoFog.SettingChanged += PictureSettingChanged;
		Plugin.DetailDistance.SettingChanged += PictureSettingChanged;
	}

	private static void PictureSettingChanged(object sender, EventArgs e)
	{
		pictureDue = 0f;
	}

	private static bool WeatherFogPrefix()
	{
		bool show = !Plugin.NoFog.Value;
		if (show != weatherFogShown)
		{
			weatherFogShown = show;
			Plugin.L.LogInfo("Weather fog / haze " + (show ? "on" : "off"));
		}
		return show;
	}

	// Every 3 s, or at once after one of the settings changed.
	private static void TickPicture()
	{
		if (Time.unscaledTime < pictureDue)
		{
			return;
		}
		pictureDue = Time.unscaledTime + 3f;
		SwitchBlurs();
		SceneFog();
		DetailDistance();
	}

	private static void SwitchBlurs()
	{
		try
		{
			if (scenesChanged || Time.unscaledTime >= searchDue)
			{
				scenesChanged = false;
				searchDue = Time.unscaledTime + 30f;
				FindBlurs();
			}
			bool allow = !Plugin.NoDepthOfField.Value;
			for (int i = blurs.Count - 1; i >= 0; i--)
			{
				VolumeComponent c = blurs[i];
				if (c == null || c.WasCollected)
				{
					blurs.RemoveAt(i);
					continue;
				}
				bool on = allow && blurGameOn[c.Pointer];
				if (c.active != on)
				{
					c.active = on;
				}
			}
		}
		catch (Exception ex)
		{
			if (pictureLogs++ < 10)
			{
				Plugin.L.LogWarning("Switching depth of field failed: " + ex.Message);
			}
		}
	}

	// TEMPORARY: each post-processing profile's effects, once (what changes the look of things drawn with the world,
	// the VR UI included when drawn with it)
	private static readonly HashSet<IntPtr> profilesListed = new HashSet<IntPtr>();

	private static void ListProfile(VolumeProfile profile)
	{
		if (!profilesListed.Add(profile.Pointer))
		{
			return;
		}
		try
		{
			System.Text.StringBuilder s = new System.Text.StringBuilder("Picture profile '" + profile.name + "':");
			foreach (VolumeComponent c in profile.components)
			{
				if (c == null)
				{
					continue;
				}
				s.Append(' ').Append(c.GetIl2CppType().Name).Append(c.active ? "" : " (off)");
				UnityEngine.Rendering.Universal.Tonemapping tm = c.TryCast<UnityEngine.Rendering.Universal.Tonemapping>();
				if (tm != null)
				{
					s.Append(" [").Append(tm.mode.value).Append(']');
				}
				s.Append(',');
			}
			Plugin.L.LogInfo(s.ToString());
		}
		catch (Exception ex)
		{
			Plugin.L.LogInfo("Picture profile '" + profile.name + "': " + ex.Message);
		}
	}

	private static void FindBlurs()
	{
		foreach (VolumeProfile profile in Resources.FindObjectsOfTypeAll<VolumeProfile>())
		{
			var components = profile?.components;
			if (components == null)
			{
				continue;
			}
			ListProfile(profile);
			foreach (VolumeComponent c in components)
			{
				if (c == null || blurGameOn.ContainsKey(c.Pointer))
				{
					continue;
				}
				string type = c.GetIl2CppType().Name;
				if (type != "DepthOfField" && type != "MotionBlur")
				{
					continue;
				}
				blurGameOn[c.Pointer] = c.active;
				blurs.Add(c);
				if (pictureLogs++ < 10)
				{
					Plugin.L.LogInfo("Picture effect found: " + type + " in " + profile.name + (c.active ? "" : " (off)"));
				}
			}
		}
	}

	// Unity's own scene fog, should a scene turn it on: off with NoFog, and back on if the mod turned it off.
	private static void SceneFog()
	{
		try
		{
			if (Plugin.NoFog.Value)
			{
				if (RenderSettings.fog)
				{
					RenderSettings.fog = false;
					sceneFogTaken = true;
					Plugin.L.LogInfo("Scene fog: off");
				}
			}
			else if (sceneFogTaken)
			{
				RenderSettings.fog = true;
				sceneFogTaken = false;
				Plugin.L.LogInfo("Scene fog: on again");
			}
		}
		catch (Exception)
		{
			// RenderSettings not there between scenes
		}
	}

	// LOD bias = the game's value x DetailDistance. The game sets its own now and then (graphics settings, boat
	// rides): a value that isn't the mod's is taken as the game's new one.
	private static void DetailDistance()
	{
		try
		{
			float now = QualitySettings.lodBias;
			if (lodBiasWeSet < 0f || Mathf.Abs(now - lodBiasWeSet) > 0.001f)
			{
				gameLodBias = now;
			}
			float factor = Mathf.Clamp(Plugin.DetailDistance.Value, 0.25f, 10f);
			float want = gameLodBias * factor;
			if (Mathf.Abs(now - want) > 0.001f)
			{
				QualitySettings.lodBias = want;
				Plugin.L.LogInfo("Detail distance: LOD bias " + want.ToString("0.##") + " (the game's " + gameLodBias.ToString("0.##") + " x "
					+ Plugin.DetailDistance.Value.ToString("0.##") + ")");
			}
			lodBiasWeSet = want;
		}
		catch (Exception)
		{
			// QualitySettings not ready yet
		}
	}
}
