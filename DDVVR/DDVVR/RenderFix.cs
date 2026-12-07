using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DDVVR;

/// <summary>
/// The mod's changes to how the game renders, for the eyes:
/// - this file: the game's render passes (renderer features), listed once, and those named in
///   [Camera] DisabledRenderFeatures switched off;
/// - RenderFix.Picture.cs: depth of field / motion blur, fog, the detail distance (LOD bias);
/// - RenderFix.Urp.cs: the URP asset (shadows, extra lights, MSAA) and the eyes' cull distance.
/// A setting change applies at once (its SettingChanged); the slow checks only catch the game changing something
/// back on its own (its graphics preset, a boat ride's LOD bias, effects in newly loaded profiles).
/// </summary>
internal static partial class RenderFix
{
	public static void Install(HarmonyLib.Harmony h)
	{
		InstallPicture(h);
		InstallUrp(h);
		Plugin.DisabledRenderFeatures.SettingChanged += PassSettingChanged;
	}

	private static void PassSettingChanged(object sender, EventArgs e)
	{
		passesDue = 0f;
	}

	/// <summary>Every frame (VRBehaviour).</summary>
	public static void Tick()
	{
		if (!VRRig.Ready)
		{
			return;
		}
		TickPicture();
		TickUrp();
		if (passesListed)
		{
			if (Time.unscaledTime >= passesDue)
			{
				passesDue = Time.unscaledTime + 2f;
				ApplyPassSwitches();
			}
		}
		else if (Time.unscaledTime >= listDue)
		{
			listDue = Time.unscaledTime + 5f;
			ListPasses();
		}
	}

	/// <summary>The game's URP assets: the one in use, the quality level's and, with <paramref name="withDefault"/>, the default.</summary>
	private static List<UniversalRenderPipelineAsset> UrpAssets(bool withDefault)
	{
		List<UniversalRenderPipelineAsset> found = new List<UniversalRenderPipelineAsset>();
		void Take(Func<RenderPipelineAsset> get)
		{
			try
			{
				UniversalRenderPipelineAsset urp = get()?.TryCast<UniversalRenderPipelineAsset>();
				if (urp != null && !found.Exists(a => a.Pointer == urp.Pointer))
				{
					found.Add(urp);
				}
			}
			catch (Exception)
			{
				// not set at this point of loading
			}
		}
		Take(() => GraphicsSettings.currentRenderPipeline);
		Take(() => QualitySettings.renderPipeline);
		if (withDefault)
		{
			Take(() => GraphicsSettings.defaultRenderPipeline);
		}
		return found;
	}

	// ---- Render passes ----

	/// <summary>Every renderer feature of the game's URP renderers (the settings menu, EyeMatch and VrScreen read it).</summary>
	public static readonly List<ScriptableRendererFeature> Features = new List<ScriptableRendererFeature>();

	private static bool passesListed;

	private static float listDue, passesDue;

	// Per feature: whether the game wants it on, and what the mod last set it to (to notice the game changing it).
	private static readonly Dictionary<IntPtr, bool> gameWants = new Dictionary<IntPtr, bool>();

	private static readonly Dictionary<IntPtr, bool> weSet = new Dictionary<IntPtr, bool>();

	private static void ListPasses()
	{
		try
		{
			StringBuilder log = new StringBuilder("Render passes:");
			foreach (UniversalRenderPipelineAsset urp in UrpAssets(withDefault: true))
			{
				var renderers = urp.m_RendererDataList;
				if (renderers == null)
				{
					continue;
				}
				for (int r = 0; r < renderers.Length; r++)
				{
					ScriptableRendererData data = renderers[r];
					if (data == null)
					{
						continue;
					}
					log.Append("\n  renderer ").Append(r).Append(" '").Append(data.name).Append('\'');
					var features = data.rendererFeatures;
					for (int f = 0; features != null && f < features.Count; f++)
					{
						ScriptableRendererFeature feature = features[f];
						if (feature == null)
						{
							continue;
						}
						if (!Features.Exists(x => x.Pointer == feature.Pointer))
						{
							Features.Add(feature);
							gameWants[feature.Pointer] = feature.isActive;
						}
						log.Append("\n    ").Append(feature.name).Append(" [").Append(feature.GetIl2CppType().Name)
							.Append(feature.isActive ? "]" : ", off]");
					}
				}
			}
			Plugin.L.LogInfo(log.ToString());
			passesListed = true;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("The render passes could not be listed: " + ex.Message);
		}
	}

	private static List<string> SwitchedOff()
	{
		List<string> names = new List<string>();
		foreach (string part in (Plugin.DisabledRenderFeatures.Value ?? "").Split(','))
		{
			string name = part.Trim();
			if (name.Length > 0)
			{
				names.Add(name);
			}
		}
		return names;
	}

	private static bool InList(List<string> names, string name)
	{
		return names.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
	}

	// A pass is on when the game wants it and it is not in DisabledRenderFeatures. The game switches some passes
	// itself (SSAO with its graphics preset): a pass found not as the mod left it was changed by the game, and that
	// is then what the game wants.
	private static void ApplyPassSwitches()
	{
		List<string> off = SwitchedOff();
		foreach (ScriptableRendererFeature feature in Features)
		{
			try
			{
				if (feature == null || feature.WasCollected)
				{
					continue;
				}
				IntPtr key = feature.Pointer;
				if (weSet.TryGetValue(key, out bool mine) && feature.isActive != mine)
				{
					gameWants[key] = feature.isActive;
				}
				bool wanted = !gameWants.TryGetValue(key, out bool game) || game;
				bool on = wanted && !InList(off, feature.name);
				if (feature.isActive != on)
				{
					feature.SetActive(on);
					Plugin.L.LogInfo("Render effect '" + feature.name + "' " + (on ? "on" : "off") + (wanted ? "" : " (off in the game's preset)"));
				}
				weSet[key] = on;
			}
			catch (Exception)
			{
				// a feature unloaded with its renderer: skipped
			}
		}
	}

	/// <summary>Whether the pass is in [Camera] DisabledRenderFeatures.</summary>
	public static bool IsOff(ScriptableRendererFeature f)
	{
		return InList(SwitchedOff(), f.name);
	}

	/// <summary>Adds the pass to [Camera] DisabledRenderFeatures or takes it out, and applies that.</summary>
	public static void Toggle(ScriptableRendererFeature f)
	{
		List<string> off = SwitchedOff();
		int at = off.FindIndex(n => string.Equals(n, f.name, StringComparison.OrdinalIgnoreCase));
		if (at >= 0)
		{
			off.RemoveAt(at);
		}
		else
		{
			off.Add(f.name);
		}
		Plugin.DisabledRenderFeatures.Value = string.Join(",", off);
		ApplyPassSwitches();
	}
}
