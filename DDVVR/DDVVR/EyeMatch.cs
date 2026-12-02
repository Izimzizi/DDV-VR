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
				long tq = PerfDiag.Now;
				OnBegin(cam);
				PerfDiag.Named("render: EyeMatch begin camera", tq);
			}));
			endCam = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>((Action<ScriptableRenderContext, Camera>)((ScriptableRenderContext ctx, Camera cam) =>
			{
				long tq = PerfDiag.Now;
				OnEnd(cam);
				PerfDiag.Named("render: EyeMatch end camera", tq);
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
			h.Patch(AccessTools.Method(typeof(Mdl.Graphic.GrassRenderFeature.GrassPass), "RecordRenderGraph"), prefix: new HarmonyMethod(typeof(EyeMatch), nameof(GrassPre)));
			h.Patch(AccessTools.Method(typeof(UnityEngine.Rendering.Universal.ScriptableRenderer), "SetCameraMatrices"), postfix: new HarmonyMethod(typeof(EyeMatch), nameof(CameraMatricesPost)));
			h.Patch(AccessTools.Method(typeof(UnityEngine.Rendering.Universal.Internal.MainLightShadowCasterPass), "Setup"), prefix: new HarmonyMethod(typeof(EyeMatch), nameof(ShadowSetupPre)), postfix: new HarmonyMethod(typeof(EyeMatch), nameof(ShadowSetupPost)));
			h.Patch(AccessTools.Method(typeof(GeometryUtility), "CalculateFrustumPlanes", new Type[] { typeof(Camera), typeof(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane>) }), prefix: new HarmonyMethod(typeof(EyeMatch), nameof(PlanesPre)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Grass culling not installed: " + ex.Message);
		}
	}

	// ---------- grass: one mask window and one culling view for both eyes ----------
	// (Read from the game's code.) For each camera GrassRenderFeature.AddRenderPasses works out the camera's view
	// planes (GeometryUtility.CalculateFrustumPlanes(camera, frustrumPlanes)) and from them the patch of ground
	// the grass can be on; that patch becomes the window of the top-down grass mask (1024 x 1024: roads and placed
	// objects are stamped into it and cut the grass). Each eye's view differs, so each eye got its own window and
	// its own grid of mask pixels: at the edge of a cut-out a blade fell on a cut pixel in one eye and an uncut
	// pixel in the other. For the VR eyes the planes now come from the one view both eyes cull with
	// (SharedCulling), so both eyes get the same planes, window and mask in a frame.
	private static float grassDistOrig = -1f;

	private static int planesLogged;

	private static bool PlanesPre(Camera camera, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> planes)
	{
		if (!sharedCull || camera == null || planes == null || !Plugin.MatchEyeEffects.Value || (!IsEye(camera, left: true) && !IsEye(camera, left: false)))
		{
			return true;
		}
		try
		{
			GeometryUtility.CalculateFrustumPlanes(camera.cullingMatrix, planes);
			if (planesLogged++ < 1)
			{
				Plugin.L.LogInfo("Eyes: grass and its mask set up with the shared view (" + camera.name + ")");
			}
			return false;
		}
		catch (Exception ex)
		{
			if (planesLogged++ < 3)
			{
				Plugin.L.LogWarning("Eyes: grass view: " + ex.Message);
			}
			return true;
		}
	}

	// [Camera] GrassDistance scales the game's grass distance (read when the grass is set up for a camera, so the
	// mask window grows with it)
	private static void GrassPre()
	{
		try
		{
			Mdl.Graphic.GrassRenderFeature g = Mdl.Graphic.GrassRenderFeature.instance;
			Mdl.Graphic.GrassSettings s = g != null ? g.settings : null;
			if (s == null)
			{
				return;
			}
			if (grassDistOrig < 0f)
			{
				grassDistOrig = s.maxGrassDistance;
			}
			float want = grassDistOrig * Mathf.Clamp(Plugin.GrassDistance.Value, 0.25f, 8f);
			if (Mathf.Abs(s.maxGrassDistance - want) > 0.01f)
			{
				s.maxGrassDistance = want;
				Plugin.L.LogInfo("Grass drawn to " + want.ToString("0") + " m (the game's " + grassDistOrig.ToString("0") + " m x " + Plugin.GrassDistance.Value.ToString("0.##") + ")");
			}
		}
		catch
		{
		}
	}

	// ---------- the sky and fog steps' view directions ----------
	// (Read from the game's shaders Hidden/SkyPrePass and Hidden/Disney/FogBlend.) They work out each pixel's
	// direction as unity_CameraToWorld x (x / P.m00, y / P.m11, 1): only the middle of the inverse projection, as
	// if the view were centred. A VR eye's view is off-centre (each eye to its own side), so each eye's sky and fog
	// were turned about 12 deg to its side and did not line up. After URP sets a VR eye's camera matrices, its
	// unity_CameraToWorld gets the off-centre part folded into the forward column, which gives those shaders the
	// exact direction per pixel. Sideways only: both eyes are off-centre the same way up / down. (Setting it on
	// the materials did nothing: the camera's own value wins.)
	private static readonly int camToWorldId = Shader.PropertyToID("unity_CameraToWorld");

	private static int skyLogged;

	private static void CameraMatricesPost(UnityEngine.Rendering.RasterCommandBuffer cmd, UnityEngine.Rendering.Universal.UniversalCameraData cameraData, bool setInverseMatrices)
	{
		try
		{
			if (!setInverseMatrices || cmd == null || cameraData == null || !Plugin.MatchEyeEffects.Value)
			{
				return;
			}
			Camera cam = cameraData.camera;
			if (cam == null || (!IsEye(cam, left: true) && !IsEye(cam, left: false)))
			{
				return;
			}
			// URP: unity_CameraToWorld = (Scale(1, 1, -1) x view).inverse
			Matrix4x4 c = (Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * cameraData.GetViewMatrix(0)).inverse;
			Matrix4x4 p = cameraData.GetProjectionMatrix(0);
			float ox = p.m00 != 0f ? p.m02 / p.m00 : 0f;
			c.SetColumn(2, c.GetColumn(2) + c.GetColumn(0) * ox);
			cmd.SetGlobalMatrix(camToWorldId, c);
			if (skyLogged++ < 2)
			{
				Plugin.L.LogInfo("Eyes: sky / fog directions for " + cam.name + " moved sideways by " + ox.ToString("0.000") + " (off-centre view)");
			}
		}
		catch (Exception ex)
		{
			if (skyLogged++ < 6)
			{
				Plugin.L.LogWarning("Eyes: sky / fog directions: " + ex.Message);
			}
		}
	}

	// ---------- one shadow layout for both eyes ----------
	// (Read from URP's MainLightShadowCasterPass.) Setup fits the sun's shadow cascades to the drawing camera's
	// view every frame, so each eye had its own shadow maps, placed and sized a little differently: shadow edges
	// fell on different shadow pixels in each eye. [Camera] MatchEyeShadows: after the right eye's Setup, its
	// cascades (where each shadow map sits, its split distances and the casters it culls) are replaced by the
	// left eye's from the same frame, so both eyes draw and read the same shadow maps.
	private static UnityEngine.Rendering.Universal.ShadowSliceData[] leftSlices;

	private static Vector4[] leftSplits;

	private static int leftShadowFrame = -1;

	private static int shadowLogged;

	// ---------- the right eye keeps the left eye's shadow map ----------
	// (Read from the game's URP MainLightShadowCasterPass.) With a refresh rate above 1 the pass draws into one
	// shadow texture kept between cameras, and when it needs no "cascade refresh" it redraws only the first cascade
	// (each cascade clears only its own square) and keeps the others. The refresh is forced whenever the camera
	// differs from the last one, so with two eyes every eye drew every cascade every frame. With MatchEyeShadows the
	// right eye's cascades are the left eye's anyway, so [Camera] ShareEyeShadowMap lets the right eye keep the left
	// eye's far cascades. The left eye still draws all of them every frame, as before.
	private static IntPtr lastShadowCam;

	private static int sharedLogged;

	private static int leftShadowCascades = -1;

	private static bool leftShadowKept;

	private static void ShadowSetupPre(UnityEngine.Rendering.Universal.Internal.MainLightShadowCasterPass __instance, UnityEngine.Rendering.Universal.UniversalCameraData cameraData, UnityEngine.Rendering.Universal.UniversalShadowData shadowData, ref int __state)
	{
		__state = -1;
		try
		{
			if (__instance == null || cameraData == null || shadowData == null || !Plugin.MatchEyeShadows.Value || !Plugin.ShareEyeShadowMap.Value)
			{
				return;
			}
			Camera cam = cameraData.camera;
			bool left = IsEye(cam, left: true);
			if (!left && !IsEye(cam, left: false))
			{
				return;
			}
			// a rate above 1 makes Setup keep the shadow texture between cameras
			__state = shadowData.refreshRate;
			if (__state < 2)
			{
				shadowData.refreshRate = 2;
			}
			if (left)
			{
				// the left eye always draws every cascade
				__instance.m_LastFullRefreshCamera = null;
			}
		}
		catch (Exception ex)
		{
			if (shadowLogged++ < 3)
			{
				Plugin.L.LogWarning("Eyes: shadow map sharing: " + ex.Message);
			}
		}
	}

	private static void ShadowSetupPost(UnityEngine.Rendering.Universal.Internal.MainLightShadowCasterPass __instance, UnityEngine.Rendering.Universal.UniversalCameraData cameraData, UnityEngine.Rendering.Universal.UniversalShadowData shadowData, bool __result, int __state)
	{
		IntPtr prevCam = lastShadowCam;
		try
		{
			lastShadowCam = (cameraData == null || cameraData.camera == null) ? IntPtr.Zero : cameraData.camera.Pointer;
			if (__state >= 0 && shadowData != null)
			{
				shadowData.refreshRate = __state;
			}
		}
		catch
		{
		}
		try
		{
			if (!__result || __instance == null || cameraData == null || !Plugin.MatchEyeShadows.Value)
			{
				return;
			}
			Camera cam = cameraData.camera;
			var slices = __instance.m_CascadeSlices;
			var splits = __instance.m_CascadeSplitDistances;
			if (cam == null || slices == null || splits == null)
			{
				return;
			}
			if (IsEye(cam, left: true))
			{
				if (leftSlices == null || leftSlices.Length != slices.Length)
				{
					leftSlices = new UnityEngine.Rendering.Universal.ShadowSliceData[slices.Length];
				}
				if (leftSplits == null || leftSplits.Length != splits.Length)
				{
					leftSplits = new Vector4[splits.Length];
				}
				for (int i = 0; i < slices.Length; i++)
				{
					leftSlices[i] = slices[i];
				}
				for (int i = 0; i < splits.Length; i++)
				{
					leftSplits[i] = splits[i];
				}
				leftShadowFrame = Time.frameCount;
				leftShadowCascades = __instance.m_ShadowCasterCascadesCount;
				leftShadowKept = __state >= 0 && __instance.m_RefreshRate > 1 && __instance.m_needsCascadeRefresh;
			}
			else if (IsEye(cam, left: false) && leftShadowFrame == Time.frameCount && leftSlices.Length == slices.Length && leftSplits.Length == splits.Length)
			{
				for (int i = 0; i < slices.Length; i++)
				{
					slices[i] = leftSlices[i];
				}
				for (int i = 0; i < splits.Length; i++)
				{
					splits[i] = leftSplits[i];
				}
				// keep the left eye's far cascades: only when the left eye drew all of them into the kept texture
				// just now, with nothing else drawing shadows in between
				bool keep = __state >= 0 && leftShadowKept && prevCam == VRRig.I.LeftEye.Pointer && __instance.m_RefreshRate > 1
					&& __instance.m_ShadowCasterCascadesCount == leftShadowCascades && leftShadowCascades > 1;
				if (keep)
				{
					__instance.m_needsCascadeRefresh = false;
				}
				if (shadowLogged++ < 1 || (keep && sharedLogged++ < 1))
				{
					Plugin.L.LogInfo("Eyes: the right eye uses the left eye's shadow cascades (" + slices.Length + ")"
						+ (keep ? ", and keeps " + (leftShadowCascades - 1) + " of " + leftShadowCascades + " drawn by the left eye (game refresh rate " + __state + ")" : ""));
				}
			}
		}
		catch (Exception ex)
		{
			if (shadowLogged++ < 3)
			{
				Plugin.L.LogWarning("Eyes: shadows: " + ex.Message);
			}
		}
	}

	// ---------- the weather pass's sky / fog noise ----------
	private static float noiseOrig = -1f;

	private static void ApplySkyNoise()
	{
		try
		{
			foreach (UnityEngine.Rendering.Universal.ScriptableRendererFeature f in RenderFix.Features)
			{
				Mdl.Graphic.WeatherRenderFeature w = (f != null && !f.WasCollected) ? f.TryCast<Mdl.Graphic.WeatherRenderFeature>() : null;
				if (w == null || w.settings == null)
				{
					continue;
				}
				if (noiseOrig < 0f)
				{
					noiseOrig = w.settings.noiseTiling;
				}
				float want = Plugin.SkyNoise.Value ? noiseOrig : 0f;
				if (w.settings.noiseTiling != want)
				{
					w.settings.noiseTiling = want;
					Plugin.L.LogInfo("Sky / fog noise " + (Plugin.SkyNoise.Value ? "on" : "off") + " (tiling " + want + ")");
				}
			}
		}
		catch
		{
		}
	}

	// the camera URP is drawing now (culling is set up right after it starts)
	private static Camera current;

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

	// ---------- one culling view for both eyes ----------
	// Each eye left out the objects outside its own view, and an object left out is not stamped into the grass
	// mask either (roads and placed objects cut the grass out a little beyond themselves): next to a building
	// just outside one eye's view, that eye showed grass in its cut-out and the other did not. Both eyes now
	// cull with one view from just behind the point between the eyes that holds both eyes' views, so they draw
	// (and stamp) the same objects. Set when the left eye starts, before either eye culls.
	private static bool sharedCull;

	private static int cullLogged;

	private static float Tan(Matrix4x4 p, bool vertical, bool high)
	{
		return vertical ? ((p.m12 + (high ? 1f : -1f)) / p.m11) : ((p.m02 + (high ? 1f : -1f)) / p.m00);
	}

	private static void SharedCulling(VRRig rig)
	{
		Camera l = rig.LeftEye;
		Camera r = rig.RightEye;
		if (l == null || r == null)
		{
			return;
		}
		Matrix4x4 pl = l.projectionMatrix;
		Matrix4x4 pr = r.projectionMatrix;
		if (pl.m00 == 0f || pl.m11 == 0f || pr.m00 == 0f || pr.m11 == 0f)
		{
			return;
		}
		float tanH = 0f;
		float tanV = 0f;
		foreach (Matrix4x4 p in new Matrix4x4[] { pl, pr })
		{
			tanH = Mathf.Max(tanH, Mathf.Abs(Tan(p, vertical: false, high: false)), Mathf.Abs(Tan(p, vertical: false, high: true)));
			tanV = Mathf.Max(tanV, Mathf.Abs(Tan(p, vertical: true, high: false)), Mathf.Abs(Tan(p, vertical: true, high: true)));
		}
		tanH *= 1.05f;
		tanV *= 1.05f;
		Vector3 lp = l.transform.position;
		Vector3 rp = r.transform.position;
		Quaternion q = Quaternion.Slerp(l.transform.rotation, r.transform.rotation, 0.5f);
		// far enough back that the eyes' views, each starting at its eye, lie inside this one
		float back = Vector3.Distance(lp, rp) * 0.5f / tanH + 0.02f;
		Vector3 origin = (lp + rp) * 0.5f - q * Vector3.forward * back;
		Matrix4x4 view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(origin, q, Vector3.one).inverse;
		float fov = 2f * Mathf.Atan(tanV) * Mathf.Rad2Deg;
		Matrix4x4 proj = Matrix4x4.Perspective(fov, tanH / tanV, Mathf.Max(0.01f, l.nearClipPlane), l.farClipPlane + back);
		Matrix4x4 m = proj * view;
		l.cullingMatrix = m;
		r.cullingMatrix = m;
		sharedCull = true;
		if (cullLogged++ < 1)
		{
			Plugin.L.LogInfo("Eyes: both cull with one view (" + fov.ToString("0") + " deg high, aspect " + (tanH / tanV).ToString("0.00") + ", " + (back * 100f).ToString("0.#") + " cm behind the eyes)");
		}
	}

	private static void OnBegin(Camera cam)
	{
		current = cam;
		if (IsEye(cam, left: true))
		{
		}
		if (!Plugin.MatchEyeEffects.Value)
		{
			if (sharedCull && IsEye(cam, left: true))
			{
				sharedCull = false;
				VRRig.I.LeftEye.ResetCullingMatrix();
				VRRig.I.RightEye.ResetCullingMatrix();
			}
			return;
		}
		try
		{
			if (IsEye(cam, left: true))
			{
				try
				{
					SharedCulling(VRRig.I);
				}
				catch (Exception ex)
				{
					if (cullLogged++ < 3)
					{
						Plugin.L.LogWarning("Eyes: shared culling failed: " + ex.GetType().Name + ": " + ex.Message);
					}
				}
				ApplySkyNoise();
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
		catch (Exception ex)
		{
			if (beginLogged++ < 3)
			{
				Plugin.L.LogWarning("Eyes: camera start: " + ex.GetType().Name + ": " + ex.Message);
			}
		}
	}

	private static int beginLogged;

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
