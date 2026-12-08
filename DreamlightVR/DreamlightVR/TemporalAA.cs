using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

// [Camera] AntiAliasing = TAA: URP's temporal anti-aliasing on the eyes. It builds up each pixel over several
// frames from a jittered projection and URP's motion vectors, so it also smooths what MSAA can't: the game's
// leaves are cut out in the shader (PBR/PBR Wind clips them and has alpha-to-coverage fixed off), so their edges
// stay jagged with MSAA.
//
// The eyes' AA mode is set to TAA (Game.EyeAntialiasing) and their textures to one sample (URP runs TAA only
// without MSAA). URP keeps a TAA history per camera, so each eye has its own; it also needs post-processing on
// for the camera, and no camera stack. The jitter goes into URP's own projection (from the eyes'
// camera.projectionMatrix), so the off-centre eye views keep it. (Unity's STP was tried first: the game's build
// has no STP shaders.)
//
// This file only reports, for each eye, whether URP actually runs TAA and, if not, why.
internal static class TemporalAA
{
	// DLAA runs on URP's TAA path too (see Dlss.cs)
	public static bool Wanted => Plugin.AntiAliasing != null && (Plugin.AntiAliasing.Value == "TAA" || Dlss.IsDlss(Plugin.AntiAliasing.Value));

	// what was last logged for each eye (0 = left, 1 = right), so a change is logged once
	private static readonly string[] lastState = new string[2];

	public static void ApplyPatches(Harmony harmony)
	{
		try
		{
			harmony.Patch(AccessTools.Method(typeof(ScriptableRenderer), "SetCameraMatrices"), postfix: new HarmonyMethod(typeof(TemporalAA), nameof(CameraMatricesPost)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("TAA report not installed: " + ex.Message);
		}
	}

	private static void CameraMatricesPost(UniversalCameraData cameraData, bool setInverseMatrices)
	{
		if (!setInverseMatrices || cameraData == null)
		{
			return;
		}
		try
		{
			VRRig rig = VRRig.I;
			Camera cam = cameraData.camera;
			if (rig == null || cam == null)
			{
				return;
			}
			int eye = (rig.LeftEye != null && cam.Pointer == rig.LeftEye.Pointer) ? 0 : ((rig.RightEye != null && cam.Pointer == rig.RightEye.Pointer) ? 1 : -1);
			if (eye < 0)
			{
				return;
			}
			Dlss.NoteJitter(eye, cameraData);
			bool taa = cameraData.IsTemporalAAEnabled();
			string state = taa ? "running" : ("off (AA " + cameraData.antialiasing + ", post " + cameraData.postProcessEnabled + ", MSAA " + cameraData.cameraTargetDescriptor.msaaSamples + ")");
			if (!Wanted && !taa)
			{
				lastState[eye] = state;
				return;
			}
			if (state != lastState[eye])
			{
				lastState[eye] = state;
				Plugin.L.LogInfo("TAA on " + cam.name + ": " + state);
			}
		}
		catch (Exception ex)
		{
			if (lastState[0] != "error")
			{
				lastState[0] = "error";
				Plugin.L.LogWarning("TAA report: " + ex.Message);
			}
		}
	}
}
