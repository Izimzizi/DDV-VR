using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DDVVR;

internal static class RenderFix
{
	private class ShadowOrig
	{
		public int Res;

		public int Cascades;

		public bool Sphere;

		public bool Soft;

		public UnityEngine.Rendering.Universal.LightRenderingMode LightsMode;

		public int Msaa;
	}

	// Re-apply the URP asset settings now (e.g. after [Camera] AntiAliasing changed) instead of at the next 5 s check.
	public static void RefreshAssets()
	{
		nextShadow = 0f;
	}

	private static bool done;

	private static float nextTry;

	private static float nextApply;

	public static readonly System.Collections.Generic.List<ScriptableRendererFeature> Features = new System.Collections.Generic.List<ScriptableRendererFeature>();

	private static readonly System.Collections.Generic.Dictionary<IntPtr, bool> WasActive = new System.Collections.Generic.Dictionary<IntPtr, bool>();

	// what ApplyDisabled last set each effect to
	private static readonly System.Collections.Generic.Dictionary<IntPtr, bool> LastSet = new System.Collections.Generic.Dictionary<IntPtr, bool>();

	private static float nextFx;

	private static readonly System.Collections.Generic.Dictionary<IntPtr, bool> fxOrig = new System.Collections.Generic.Dictionary<IntPtr, bool>();

	private static readonly System.Collections.Generic.List<VolumeComponent> fxComps = new System.Collections.Generic.List<VolumeComponent>();

	private static bool fogSaved;

	private static bool fogDrawn = true;

	private static float lodBiasGame = 1f;

	private static float lodBiasSet = -1f;

	private static int fxLogged;

	private static readonly System.Collections.Generic.Dictionary<IntPtr, ShadowOrig> shadowOrig = new System.Collections.Generic.Dictionary<IntPtr, ShadowOrig>();

	private static float nextShadow;

	private static bool shadowWarned;

	private static bool Listed(string name)
	{
		string[] array = (Plugin.DisabledRenderFeatures.Value ?? "").Split(',');
		foreach (string text in array)
		{
			if (text.Trim().Length > 0 && string.Equals(text.Trim(), name, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private static void ApplyDisabled()
	{
		foreach (ScriptableRendererFeature feature in Features)
		{
			try
			{
				if (!(feature == null) && !feature.WasCollected)
				{
					// the game switches some effects itself (SSAO by the graphics preset): when the effect isn't as we
					// left it, the game changed it, and that is what the game wants now
					if (LastSet.TryGetValue(feature.Pointer, out var set) && feature.isActive != set)
					{
						WasActive[feature.Pointer] = feature.isActive;
					}
					if (!WasActive.TryGetValue(feature.Pointer, out var value))
					{
						value = true;
					}
					bool flag = value && !Listed(feature.name);
					if (feature.isActive != flag)
					{
						feature.SetActive(flag);
						Plugin.L.LogInfo("Render effect '" + feature.name + "' " + (flag ? "on" : "off") + (value ? "" : " (off in the game's preset)"));
					}
					LastSet[feature.Pointer] = flag;
				}
			}
			catch
			{
			}
		}
	}

	public static bool IsOff(ScriptableRendererFeature f)
	{
		return Listed(f.name);
	}

	public static void Toggle(ScriptableRendererFeature f)
	{
		System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>();
		string[] array = (Plugin.DisabledRenderFeatures.Value ?? "").Split(',');
		foreach (string text in array)
		{
			if (text.Trim().Length > 0)
			{
				list.Add(text.Trim());
			}
		}
		int num = list.FindIndex((string n) => string.Equals(n, f.name, StringComparison.OrdinalIgnoreCase));
		if (num >= 0)
		{
			list.RemoveAt(num);
		}
		else
		{
			list.Add(f.name);
		}
		Plugin.DisabledRenderFeatures.Value = string.Join(",", list);
		ApplyDisabled();
	}

	private static int fxScenes = -1;

	private static float nextFxScan;

	private static void Effects()
	{
		if (Time.unscaledTime < nextFx)
		{
			return;
		}
		nextFx = Time.unscaledTime + 3f;
		// searching every picture-effect profile is slow (a frame hitch): only when a scene was loaded or
		// unloaded, and every 30 s to be safe; the found effects are kept switched every 3 s
		int scenes = UnityEngine.SceneManagement.SceneManager.sceneCount;
		bool scan = scenes != fxScenes || Time.unscaledTime > nextFxScan;
		fxScenes = scenes;
		if (scan)
		{
			nextFxScan = Time.unscaledTime + 30f;
		}
		try
		{
			foreach (VolumeProfile item in scan ? Resources.FindObjectsOfTypeAll<VolumeProfile>() : new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<VolumeProfile>(0))
			{
				if (item == null || item.components == null)
				{
					continue;
				}
				foreach (VolumeComponent component in item.components)
				{
					if (component == null || fxOrig.ContainsKey(component.Pointer))
					{
						continue;
					}
					string name = component.GetIl2CppType().Name;
					if (!(name != "DepthOfField") || !(name != "MotionBlur"))
					{
						fxOrig[component.Pointer] = component.active;
						fxComps.Add(component);
						if (fxLogged++ < 10)
						{
							Plugin.L.LogInfo("Picture effect found: " + name + " in " + item.name + (component.active ? "" : " (off)"));
						}
					}
				}
			}
			for (int num = fxComps.Count - 1; num >= 0; num--)
			{
				VolumeComponent volumeComponent = fxComps[num];
				if (volumeComponent == null || volumeComponent.WasCollected)
				{
					fxComps.RemoveAt(num);
				}
				else
				{
					bool flag = fxOrig[volumeComponent.Pointer] && !Plugin.NoDepthOfField.Value;
					if (volumeComponent.active != flag)
					{
						volumeComponent.active = flag;
					}
				}
			}
		}
		catch (Exception ex)
		{
			if (fxLogged++ < 10)
			{
				Plugin.L.LogWarning("Depth of field switch: " + ex.Message);
			}
		}
		try
		{
			if (Plugin.NoFog.Value)
			{
				if (RenderSettings.fog)
				{
					fogSaved = true;
					RenderSettings.fog = false;
					Plugin.L.LogInfo("Scene fog off");
				}
			}
			else if (fogSaved)
			{
				fogSaved = false;
				RenderSettings.fog = true;
				Plugin.L.LogInfo("Scene fog back on");
			}
		}
		catch
		{
		}
		// detail distance: Unity's LOD bias, times [Camera] DetailDistance (the game's own value kept, and taken
		// again if the game changes it, e.g. a quality setting)
		try
		{
			float bias = QualitySettings.lodBias;
			if (lodBiasSet < 0f || Mathf.Abs(bias - lodBiasSet) > 0.001f)
			{
				lodBiasGame = bias;
			}
			float want = lodBiasGame * Mathf.Clamp(Plugin.DetailDistance.Value, 0.25f, 10f);
			if (Mathf.Abs(bias - want) > 0.001f)
			{
				QualitySettings.lodBias = want;
				Plugin.L.LogInfo("Detail distance: LOD bias " + want.ToString("0.##") + " (the game's " + lodBiasGame.ToString("0.##") + " x " + Plugin.DetailDistance.Value.ToString("0.##") + ")");
			}
			lodBiasSet = want;
		}
		catch
		{
		}
	}

	// The game's own fog / haze is its weather render pass (Unity's scene fog is not used). Its static switch
	// FogPass.drawFog is set by the game itself as the weather changes (setting it from here flickered), so with
	// [Camera] NoFog the pass is skipped instead.
	public static void Install(HarmonyLib.Harmony h)
	{
		try
		{
			h.Patch(HarmonyLib.AccessTools.Method(typeof(Mdl.Graphic.FogPass), "RecordRenderGraph"), prefix: new HarmonyLib.HarmonyMethod(typeof(RenderFix), nameof(FogPre)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Weather fog switch not installed: " + ex.Message);
		}
	}

	private static bool FogPre()
	{
		bool draw = !Plugin.NoFog.Value;
		if (draw != fogDrawn)
		{
			fogDrawn = draw;
			Plugin.L.LogInfo("Weather fog / haze " + (draw ? "on" : "off"));
		}
		return draw;
	}

	// [Camera] CullDistance (0 = off): the eyes stop drawing objects past this distance, on the layers the game's
	// Ultra Low preset culls (Default, GridObjects, Ground, VFX, GroundModifier; NearClip at 40/75 of it). Every
	// object is checked and drawn once per eye, so far objects cost main-thread time twice.
	private static readonly string[] cullLayers = new string[] { "Default", "GridObjects", "Ground", "VFX", "GroundModifier", "NearClip" };

	private static float cullLogged = -1f;

	private static void EyeCullDistance()
	{
		try
		{
			VRRig rig = VRRig.I;
			if (rig == null)
			{
				return;
			}
			float d = Mathf.Max(0f, Plugin.CullDistance.Value);
			float[] want = new float[32];
			if (d > 0f)
			{
				foreach (string n in cullLayers)
				{
					int l = LayerMask.NameToLayer(n);
					if (l >= 0)
					{
						want[l] = (n == "NearClip") ? d * 40f / 75f : d;
					}
				}
			}
			foreach (Camera eye in new Camera[] { rig.LeftEye, rig.RightEye })
			{
				if (eye == null)
				{
					continue;
				}
				Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float> cur = eye.layerCullDistances;
				bool same = cur != null && cur.Length == 32;
				for (int i = 0; same && i < 32; i++)
				{
					same = Mathf.Abs(cur[i] - want[i]) < 0.01f;
				}
				if (!same)
				{
					eye.layerCullDistances = want;
				}
			}
			if (cullLogged != d)
			{
				cullLogged = d;
				Plugin.L.LogInfo("Eyes: cull distance " + (d > 0f ? d.ToString("0") + " m" : "off (the game's)"));
			}
		}
		catch (Exception ex)
		{
			if (!shadowWarned)
			{
				shadowWarned = true;
				Plugin.L.LogWarning("Cull distance: " + ex.Message);
			}
		}
	}

	private static void Shadows()
	{
		if (Time.unscaledTime < nextShadow)
		{
			return;
		}
		nextShadow = Time.unscaledTime + 5f;
		EyeCullDistance();
		System.Collections.Generic.List<UniversalRenderPipelineAsset> list = new System.Collections.Generic.List<UniversalRenderPipelineAsset>();
		try
		{
			Add(GraphicsSettings.currentRenderPipeline);
		}
		catch
		{
		}
		try
		{
			Add(QualitySettings.renderPipeline);
		}
		catch
		{
		}
		foreach (UniversalRenderPipelineAsset item in list)
		{
			try
			{
				if (!shadowOrig.TryGetValue(item.Pointer, out var value))
				{
					value = new ShadowOrig
					{
						Res = item.mainLightShadowmapResolution,
						Cascades = item.shadowCascadeCount,
						Sphere = item.conservativeEnclosingSphere,
						Soft = item.supportsSoftShadows,
						LightsMode = item.additionalLightsRenderingMode,
						Msaa = item.msaaSampleCount
					};
					shadowOrig[item.Pointer] = value;
					Plugin.L.LogInfo("Shadows (" + item.name + "): map " + value.Res + ", cascades " + item.shadowCascadeCount + ", distance " + item.shadowDistance.ToString("F0") + ", stable fit " + value.Sphere + ", soft " + value.Soft);
				}
				bool value2 = Plugin.MatchEyeShadows.Value;
				int num = (value2 ? Mathf.Max(value.Res, 4096) : value.Res);
				if (item.mainLightShadowmapResolution != num)
				{
					item.m_MainLightShadowmapResolution = (UnityEngine.Rendering.Universal.ShadowResolution)num;
				}
				// [Camera] MaxShadowCascades: fewer shadow layers, each drawn for both eyes (0 = the game's)
				int maxC = Mathf.RoundToInt(Plugin.MaxShadowCascades.Value);
				int cascades = (maxC >= 1 && maxC < value.Cascades) ? maxC : value.Cascades;
				if (item.shadowCascadeCount != cascades)
				{
					item.shadowCascadeCount = cascades;
					Plugin.L.LogInfo("Shadows (" + item.name + "): " + cascades + " cascades (the game's " + value.Cascades + ")");
				}
				bool flag = value2 || value.Sphere;
				if (item.conservativeEnclosingSphere != flag)
				{
					item.conservativeEnclosingSphere = flag;
				}
				bool flag2 = value2 || value.Soft;
				if (item.supportsSoftShadows != flag2)
				{
					item.supportsSoftShadows = flag2;
				}
				// [Camera] ExtraLights off: no lamps / other lights besides the sun (each lit object costs work per eye)
				UnityEngine.Rendering.Universal.LightRenderingMode mode = Plugin.ExtraLights.Value ? value.LightsMode : UnityEngine.Rendering.Universal.LightRenderingMode.Disabled;
				if (item.additionalLightsRenderingMode != mode)
				{
					item.additionalLightsRenderingMode = mode;
					Plugin.L.LogInfo("Lights (" + item.name + "): extra lights " + mode + " (the game's " + value.LightsMode + ")");
				}
				// [Camera] AntiAliasing MSAA: URP uses MSAA only while the asset's count is above 1, and then takes a
				// camera's count from its target texture (the eyes' textures carry the wanted count, see
				// VRRig.ApplyEyeTextures). The flat camera has MSAA switched off in Game.CopyToEyes.
				int eyeMsaa = Plugin.EyeMsaa;
				int msaa = (eyeMsaa > 1) ? eyeMsaa : value.Msaa;
				if (item.msaaSampleCount != msaa)
				{
					item.msaaSampleCount = msaa;
					Plugin.L.LogInfo("MSAA (" + item.name + "): " + msaa + "x (the game's " + value.Msaa + "x)");
				}
			}
			catch (Exception ex)
			{
				if (!shadowWarned)
				{
					shadowWarned = true;
					Plugin.L.LogWarning("Shadow settings: " + ex.Message);
				}
			}
		}
		void Add(RenderPipelineAsset a)
		{
			UniversalRenderPipelineAsset u = ((a != null) ? a.TryCast<UniversalRenderPipelineAsset>() : null);
			if (u != null && !list.Exists((UniversalRenderPipelineAsset x) => x.Pointer == u.Pointer))
			{
				list.Add(u);
			}
		}
	}

	public static void Tick()
	{
		if (VRRig.Ready)
		{
			Effects();
			Shadows();
		}
		if (done && VRRig.Ready && Time.unscaledTime > nextApply)
		{
			nextApply = Time.unscaledTime + 2f;
			ApplyDisabled();
		}
		if (done || !VRRig.Ready || Time.unscaledTime < nextTry)
		{
			return;
		}
		nextTry = Time.unscaledTime + 5f;
		try
		{
			System.Collections.Generic.List<UniversalRenderPipelineAsset> assets = new System.Collections.Generic.List<UniversalRenderPipelineAsset>();
			try
			{
				Add(GraphicsSettings.currentRenderPipeline);
			}
			catch
			{
			}
			try
			{
				Add(QualitySettings.renderPipeline);
			}
			catch
			{
			}
			try
			{
				Add(GraphicsSettings.defaultRenderPipeline);
			}
			catch
			{
			}
			StringBuilder stringBuilder = new StringBuilder("Render passes:");
			int num = 0;
			foreach (UniversalRenderPipelineAsset item in assets)
			{
				Il2CppReferenceArray<ScriptableRendererData> rendererDataList = item.m_RendererDataList;
				if (rendererDataList == null)
				{
					continue;
				}
				for (int i = 0; i < rendererDataList.Length; i++)
				{
					ScriptableRendererData scriptableRendererData = rendererDataList[i];
					if (scriptableRendererData == null)
					{
						continue;
					}
					stringBuilder.Append("\n  renderer ").Append(i).Append(" '")
						.Append(scriptableRendererData.name)
						.Append('\'');
					Il2CppSystem.Collections.Generic.List<ScriptableRendererFeature> rendererFeatures = scriptableRendererData.rendererFeatures;
					if (rendererFeatures == null)
					{
						continue;
					}
					for (int j = 0; j < rendererFeatures.Count; j++)
					{
						ScriptableRendererFeature feat = rendererFeatures[j];
						if (!(feat == null))
						{
							if (!Features.Exists((ScriptableRendererFeature x) => x.Pointer == feat.Pointer))
							{
								Features.Add(feat);
								WasActive[feat.Pointer] = feat.isActive;
							}
							stringBuilder.Append("\n    ").Append(feat.name).Append(" [")
								.Append(feat.GetIl2CppType().Name)
								.Append(feat.isActive ? "" : ", off")
								.Append(']');
						}
					}
				}
			}
			Plugin.L.LogInfo(stringBuilder.ToString() + ((num > 0) ? ("\n  " + num + " flat-screen camera override(s) switched off") : ""));
			done = true;
			void Add(RenderPipelineAsset a)
			{
				UniversalRenderPipelineAsset u = ((a != null) ? a.TryCast<UniversalRenderPipelineAsset>() : null);
				if (u != null && !assets.Exists((UniversalRenderPipelineAsset x) => x.Pointer == u.Pointer))
				{
					assets.Add(u);
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Render pass check failed: " + ex.Message);
		}
	}
}
