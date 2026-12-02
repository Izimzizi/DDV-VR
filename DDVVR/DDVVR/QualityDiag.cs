using System;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DDVVR;

// [Diagnostics] PerfLog: when the game's graphics preset changes (its settings menu), log what the preset sets:
// the game's own GraphicSettingsData (grass, SSAO, culling, lights...) and the URP asset (shadows, scale, MSAA),
// to find which part of a preset costs the frame time.
internal static class QualityDiag
{
	private static int level = -1;

	private static float nextCheck;

	private static int logs;

	public static void Tick()
	{
		if (!PerfDiag.On || logs >= 20 || Time.unscaledTime < nextCheck)
		{
			return;
		}
		nextCheck = Time.unscaledTime + 2f;
		int l = QualitySettings.GetQualityLevel();
		if (l == level)
		{
			return;
		}
		level = l;
		logs++;
		StringBuilder sb = new StringBuilder("Graphics preset: ");
		try
		{
			sb.Append(QualitySettings.names[l]).Append(" (level ").Append(l).Append("), LOD bias ").Append(QualitySettings.lodBias.ToString("0.##"))
				.Append(", max LOD level ").Append(QualitySettings.maximumLODLevel).Append(", pixel lights ").Append(QualitySettings.pixelLightCount)
				.Append(", anisotropic ").Append(QualitySettings.anisotropicFiltering).Append(", texture mip limit ").Append(QualitySettings.globalTextureMipmapLimit);
		}
		catch (Exception ex)
		{
			sb.Append(ex.Message);
		}
		try
		{
			UniversalRenderPipelineAsset a = GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
			if (a != null)
			{
				sb.Append("\n  URP ").Append(a.name).Append(": render scale ").Append(a.renderScale.ToString("0.##")).Append(", MSAA ").Append(a.msaaSampleCount)
					.Append(", HDR ").Append(a.supportsHDR).Append(", shadows: map ").Append(a.mainLightShadowmapResolution).Append(", cascades ").Append(a.shadowCascadeCount)
					.Append(", distance ").Append(a.shadowDistance.ToString("0")).Append(", soft ").Append(a.supportsSoftShadows).Append(", refresh every ").Append(a.mainLightShadowmapRefreshRate).Append(" frames")
					.Append("; additional lights ").Append(a.additionalLightsRenderingMode).Append(" max ").Append(a.maxAdditionalLightsCount)
					.Append("; depth texture ").Append(a.supportsCameraDepthTexture).Append(", opaque texture ").Append(a.supportsCameraOpaqueTexture);
			}
		}
		catch (Exception ex)
		{
			sb.Append("\n  URP: ").Append(ex.Message);
		}
		try
		{
			global::GraphicSettingsData d = global::GraphicSettings.CurrentGraphicSettingsData;
			if (d != null)
			{
				sb.Append("\n  game: ").Append(d.Name).Append(", post ").Append(d.EnablePostProcess).Append(", AA ").Append(d.AntialiasingMode)
					.Append(", SSAO ").Append(d.HasSSAO).Append(", DOF ").Append(d.HasDOF).Append(", extra lights ").Append(d.MaxAdditionalLightsCount)
					.Append(" (off in village ").Append(d.AdditionalLightsDisabledInVillage).Append("), complexity ").Append(d.GraphicLevelComplexity)
					.Append(", grass distance bias ").Append(d.GrassDistanceBias.ToString("0.##")).Append(", grass density ").Append(d.GrassDensityFactor.ToString("0.##"))
					.Append(", sky prepass res ").Append(d.SkyPrepassResFactor.ToString("0.##")).Append(", sky colour update ").Append(d.SkyColorUpdateFrequency.ToString("0.##"))
					.Append(", occlusion culling ").Append(d.EnableOcclusionCulling).Append(", depth priming ").Append(d.forceDepthPriming)
					.Append(", mesh combiner ").Append(d.UseRuntimeMeshCombiner).Append(" LOD ").Append(d.RuntimeMeshCombinerUseLOD)
					.Append(", VFX distance x").Append(d.VFXPoolGlobalDistanceMultiplier.ToString("0.##")).Append(", max characters ").Append(d.MaxCharactersInVillage)
					.Append(", no distance sort ").Append(d.NoDistanceSort).Append(", fog culling offset ").Append(d.FogCullingOffsetOverride.ToString("0.##"))
					.Append(", jobs sync ").Append(d.GraphicsJobsSyncPoint);
				if (d.LayerCullDistances != null)
				{
					sb.Append("\n  layer cull distances:");
					for (int i = 0; i < d.LayerCullDistances.Length; i++)
					{
						if (d.LayerCullDistances[i] > 0f)
						{
							sb.Append(' ').Append(LayerMask.LayerToName(i)).Append('=').Append(d.LayerCullDistances[i].ToString("0"));
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			sb.Append("\n  game settings: ").Append(ex.Message);
		}
		Plugin.L.LogInfo(sb.ToString());
	}
}
