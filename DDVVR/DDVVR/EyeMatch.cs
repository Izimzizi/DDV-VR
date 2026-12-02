using System;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

// [Camera] MatchEyeEffects: the game's own grass and sky / fog passes are worked out again for each camera, so the
// two eyes got different results (grass blades in one eye only, sky gradient patches lighter in one eye):
//  - the right eye draws with the same random numbers as the left eye did that frame (the grass pass places and
//    thins its blades with them);
//  - the sky / fog set-up (SkyFogOccluder.UpdateCullParams) is done for the left eye for both eyes.
internal static class EyeMatch
{
	private static Il2CppSystem.Action<ScriptableRenderContext, Camera> beginCam;

	private static Il2CppSystem.Action<ScriptableRenderContext, Camera> endCam;

	private static UnityEngine.Random.State leftState;

	private static UnityEngine.Random.State afterRight;

	private static int leftFrame = -1;

	private static bool restore;

	public static void Install(Harmony h)
	{
		try
		{
			beginCam = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>((Action<ScriptableRenderContext, Camera>)((ScriptableRenderContext ctx, Camera cam) =>
			{
				OnBegin(cam);
			}));
			endCam = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>((Action<ScriptableRenderContext, Camera>)((ScriptableRenderContext ctx, Camera cam) =>
			{
				OnEnd(cam);
			}));
			Il2CppSystem.Action<ScriptableRenderContext, Camera> b = RenderPipelineManager.beginCameraRendering;
			RenderPipelineManager.beginCameraRendering = (b == null) ? beginCam : Il2CppSystem.Delegate.Combine(b, beginCam).Cast<Il2CppSystem.Action<ScriptableRenderContext, Camera>>();
			Il2CppSystem.Action<ScriptableRenderContext, Camera> e = RenderPipelineManager.endCameraRendering;
			RenderPipelineManager.endCameraRendering = (e == null) ? endCam : Il2CppSystem.Delegate.Combine(e, endCam).Cast<Il2CppSystem.Action<ScriptableRenderContext, Camera>>();
			h.Patch(AccessTools.Method(typeof(Mdl.Graphic.SkyFogOccluder), "UpdateCullParams"), prefix: new HarmonyMethod(typeof(EyeMatch), nameof(FogCullPre)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Eye effect matching not installed: " + ex.Message);
		}
		try
		{
			h.Patch(AccessTools.Method(typeof(UnityEngine.Rendering.Universal.UniversalRenderer), "SetupCullingParameters"), postfix: new HarmonyMethod(typeof(EyeMatch), nameof(CullPost)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Eye detail matching not installed: " + ex.Message);
		}
	}

	// the camera URP is drawing now (culling is set up right after it starts)
	private static Camera current;

	private static int lodLogged;

	// Level of detail (which model, how far into a fade) is chosen per camera from its position and field of
	// view: each eye chose on its own, so trees faded and models switched detail at different moments in each
	// eye. Both eyes now choose from the point between the eyes, with the same field of view.
	private static void CullPost(ref ScriptableCullingParameters cullingParameters)
	{
		if (!Plugin.MatchEyeEffects.Value || current == null)
		{
			return;
		}
		try
		{
			VRRig rig = VRRig.I;
			if (rig == null || rig.Head == null || rig.LeftEye == null || (!IsEye(current, left: true) && !IsEye(current, left: false)))
			{
				return;
			}
			LODParameters lod = cullingParameters.lodParameters;
			lod.cameraPosition = rig.Head.position;
			lod.fieldOfView = rig.LeftEye.fieldOfView;
			cullingParameters.lodParameters = lod;
			if (lodLogged++ < 2)
			{
				Plugin.L.LogInfo("Eyes: " + current.name + " chooses detail / fades from between the eyes (field of view " + lod.fieldOfView.ToString("0.#") + ")");
			}
		}
		catch (Exception ex)
		{
			if (lodLogged++ < 2)
			{
				Plugin.L.LogWarning("Eye detail matching: " + ex.Message);
			}
		}
	}

	private static bool IsEye(Camera cam, bool left)
	{
		VRRig rig = VRRig.I;
		if (rig == null || cam == null)
		{
			return false;
		}
		Camera eye = left ? rig.LeftEye : rig.RightEye;
		return eye != null && cam.Pointer == eye.Pointer;
	}

	private static void OnBegin(Camera cam)
	{
		current = cam;
		if (!Plugin.MatchEyeEffects.Value)
		{
			return;
		}
		try
		{
			if (IsEye(cam, left: true))
			{
				leftState = UnityEngine.Random.state;
				leftFrame = Time.frameCount;
			}
			else if (IsEye(cam, left: false) && leftFrame == Time.frameCount)
			{
				afterRight = UnityEngine.Random.state;
				UnityEngine.Random.state = leftState;
				restore = true;
			}
		}
		catch
		{
		}
	}

	private static void OnEnd(Camera cam)
	{
		if (!restore || !IsEye(cam, left: false))
		{
			return;
		}
		restore = false;
		try
		{
			// the game's random numbers carry on as if the right eye had used none
			UnityEngine.Random.state = afterRight;
		}
		catch
		{
		}
	}

	private static void FogCullPre(ref Camera camera)
	{
		if (Plugin.MatchEyeEffects.Value && IsEye(camera, left: false))
		{
			Camera l = VRRig.I.LeftEye;
			if (l != null && l.isActiveAndEnabled)
			{
				camera = l;
			}
		}
	}
}
