using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UrpLights = UnityEngine.Rendering.Universal.LightRenderingMode;
using UrpShadowRes = UnityEngine.Rendering.Universal.ShadowResolution;

namespace DreamlightVR;

// The URP asset's settings for the eyes (shadows, extra lights, MSAA) and the eyes' cull distance. The game's own
// values are kept per asset, so a setting switched back gives the game's value again.
internal static partial class RenderFix
{
	private sealed class GameUrp
	{
		internal int ShadowRes, Cascades, Msaa;

		internal bool StableFit, SoftShadows;

		internal UrpLights Lights;
	}

	private static readonly Dictionary<IntPtr, GameUrp> gameUrp = new Dictionary<IntPtr, GameUrp>();

	private static float urpDue;

	private static bool urpWarned;

	private static float cullDistanceLogged = -1f;

	// Layers the game's Ultra Low preset culls at 75 m (NearClip at 40 m).
	private static readonly string[] CulledLayers = { "Default", "GridObjects", "Ground", "VFX", "GroundModifier", "NearClip" };

	/// <summary>Applies the URP asset settings on the next frame (after [Camera] AntiAliasing changed).</summary>
	public static void RefreshAssets()
	{
		urpDue = 0f;
	}

	private static void InstallUrp(HarmonyLib.Harmony h)
	{
		// The game writes the shadow map size into the URP asset when it applies its graphics settings: put the
		// eyes' settings back right after.
		try
		{
			h.Patch(HarmonyLib.AccessTools.Method(typeof(Mdl.Systems.GameSettingsSystem), "ApplyShadowResolution"),
				postfix: new HarmonyLib.HarmonyMethod(typeof(RenderFix), nameof(AfterGameShadowSettings)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("The game's shadow settings are not followed (checked every 5 s): " + ex.Message);
		}
		Plugin.MatchEyeShadows.SettingChanged += UrpSettingChanged;
		Plugin.MaxShadowCascades.SettingChanged += UrpSettingChanged;
		Plugin.ExtraLights.SettingChanged += UrpSettingChanged;
		Plugin.CullDistance.SettingChanged += UrpSettingChanged;
	}

	private static void UrpSettingChanged(object sender, EventArgs e)
	{
		urpDue = 0f;
	}

	private static void AfterGameShadowSettings()
	{
		urpDue = 0f;
	}

	// Every 5 s (the game can switch its asset or settings), or at once after a setting or the game's shadow settings changed.
	private static void TickUrp()
	{
		if (Time.unscaledTime < urpDue)
		{
			return;
		}
		urpDue = Time.unscaledTime + 5f;
		EyeCullDistance();
		foreach (UniversalRenderPipelineAsset urp in UrpAssets(withDefault: false))
		{
			try
			{
				ApplyToAsset(urp);
			}
			catch (Exception ex)
			{
				WarnOnce("Shadow settings: " + ex.Message);
			}
		}
	}

	private static void ApplyToAsset(UniversalRenderPipelineAsset urp)
	{
		if (!gameUrp.TryGetValue(urp.Pointer, out GameUrp game))
		{
			game = new GameUrp
			{
				ShadowRes = urp.mainLightShadowmapResolution,
				Cascades = urp.shadowCascadeCount,
				StableFit = urp.conservativeEnclosingSphere,
				SoftShadows = urp.supportsSoftShadows,
				Lights = urp.additionalLightsRenderingMode,
				Msaa = urp.msaaSampleCount,
			};
			gameUrp[urp.Pointer] = game;
			Plugin.L.LogInfo("Shadows (" + urp.name + "): map " + game.ShadowRes + ", cascades " + game.Cascades + ", distance "
				+ urp.shadowDistance.ToString("F0") + ", stable fit " + game.StableFit + ", soft " + game.SoftShadows);
		}

		// MatchEyeShadows: a sharper map (at least 4096), the stable (enclosing sphere) fit and soft shadows, so
		// both eyes' shadows agree.
		bool match = Plugin.MatchEyeShadows.Value;
		int res = match ? Mathf.Max(game.ShadowRes, 4096) : game.ShadowRes;
		if (urp.mainLightShadowmapResolution != res)
		{
			urp.m_MainLightShadowmapResolution = (UrpShadowRes)res;
		}
		if (urp.conservativeEnclosingSphere != (match || game.StableFit))
		{
			urp.conservativeEnclosingSphere = match || game.StableFit;
		}
		if (urp.supportsSoftShadows != (match || game.SoftShadows))
		{
			urp.supportsSoftShadows = match || game.SoftShadows;
		}

		// MaxShadowCascades: fewer cascades (each is drawn for both eyes); 0 or more than the game's = the game's.
		int limit = Mathf.RoundToInt(Plugin.MaxShadowCascades.Value);
		int cascades = limit >= 1 && limit < game.Cascades ? limit : game.Cascades;
		if (urp.shadowCascadeCount != cascades)
		{
			urp.shadowCascadeCount = cascades;
			Plugin.L.LogInfo("Shadows (" + urp.name + "): " + cascades + " cascades (the game's " + game.Cascades + ")");
		}

		// ExtraLights off: only the sun lights the world (every other light costs work per eye).
		UrpLights lights = Plugin.ExtraLights.Value ? game.Lights : UrpLights.Disabled;
		if (urp.additionalLightsRenderingMode != lights)
		{
			urp.additionalLightsRenderingMode = lights;
			Plugin.L.LogInfo("Lights (" + urp.name + "): extra lights " + lights + " (the game's " + game.Lights + ")");
		}

		// AntiAliasing MSAA: URP only multisamples while the asset's count is above 1, and then takes each camera's
		// count from its target texture; the eye textures carry the count wanted (VRRig.ApplyEyeTextures) and the
		// flat camera has MSAA off (Game.CopyToEyes).
		int msaa = Plugin.EyeMsaa > 1 ? Plugin.EyeMsaa : game.Msaa;
		if (urp.msaaSampleCount != msaa)
		{
			urp.msaaSampleCount = msaa;
			Plugin.L.LogInfo("MSAA (" + urp.name + "): " + msaa + "x (the game's " + game.Msaa + "x)");
		}
	}

	// CullDistance (0 = off): the eyes skip objects past it on the layers the Ultra Low preset culls (NearClip at
	// 40/75 of it). Each object is culled and drawn once per eye, so far objects cost main-thread time twice.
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
			float[] perLayer = new float[32];
			for (int i = 0; d > 0f && i < CulledLayers.Length; i++)
			{
				int layer = LayerMask.NameToLayer(CulledLayers[i]);
				if (layer >= 0)
				{
					perLayer[layer] = CulledLayers[i] == "NearClip" ? d * 40f / 75f : d;
				}
			}
			SetCullDistances(rig.LeftEye, perLayer);
			SetCullDistances(rig.RightEye, perLayer);
			if (cullDistanceLogged != d)
			{
				cullDistanceLogged = d;
				Plugin.L.LogInfo("Eyes: cull distance " + (d > 0f ? d.ToString("0") + " m" : "off (the game's)"));
			}
		}
		catch (Exception ex)
		{
			WarnOnce("Cull distance: " + ex.Message);
		}
	}

	private static void SetCullDistances(Camera eye, float[] perLayer)
	{
		if (eye == null)
		{
			return;
		}
		var now = eye.layerCullDistances;
		if (now != null && now.Length == perLayer.Length)
		{
			int i = 0;
			while (i < perLayer.Length && Mathf.Abs(now[i] - perLayer[i]) < 0.01f)
			{
				i++;
			}
			if (i == perLayer.Length)
			{
				return;
			}
		}
		eye.layerCullDistances = perLayer;
	}

	private static void WarnOnce(string msg)
	{
		if (!urpWarned)
		{
			urpWarned = true;
			Plugin.L.LogWarning(msg);
		}
	}
}
