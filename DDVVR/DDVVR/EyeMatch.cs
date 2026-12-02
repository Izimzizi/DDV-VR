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
			h.Patch(AccessTools.Method(typeof(Mdl.Graphic.GrassRenderFeature.GrassPass), "RecordRenderGraph"), prefix: new HarmonyMethod(typeof(EyeMatch), nameof(GrassPre)));
			h.Patch(AccessTools.Method(typeof(Mdl.Graphic.SkyPrepass), "RecordRenderGraph"), prefix: new HarmonyMethod(typeof(EyeMatch), nameof(SkyPre)));
			h.Patch(AccessTools.Method(typeof(Mdl.Graphic.FogPass), "RecordRenderGraph"), prefix: new HarmonyMethod(typeof(EyeMatch), nameof(FogBlendPre)));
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
	// (Read from the game's sky shader, Hidden/SkyPrePass; the fog shader Hidden/Disney/FogBlend does the same.) It works out each pixel's direction as
	// unity_CameraToWorld x (x / P.m00, y / P.m11, 1): only the middle of the inverse projection, as if the view were
	// centred. A VR eye's view is off-centre (each eye to its own side), so each eye's sky was turned a little to
	// its side and the gradients did not line up. The sky material gets its own camera-to-world matrix with the
	// off-centre part folded into the forward column, which gives the exact direction per pixel. Sideways only:
	// both eyes are off-centre the same way up / down, so that doesn't differ between them. Every camera gets one
	// (the material is shared); other cameras get the plain matrix, the same as URP's.
	private static readonly int camToWorldId = Shader.PropertyToID("unity_CameraToWorld");

	private static int skyLogged;

	private static void SkyPre(Mdl.Graphic.SkyPrepass __instance)
	{
		Directions(__instance != null ? __instance.material : null, "sky");
	}

	private static void FogBlendPre(Mdl.Graphic.FogPass __instance)
	{
		Directions(__instance != null ? __instance.blendMat : null, "fog");
	}

	private static void Directions(Material m, string what)
	{
		try
		{
			Camera cam = current;
			if (m == null || cam == null)
			{
				return;
			}
			// URP: unity_CameraToWorld = (Scale(1, 1, -1) x view).inverse
			Matrix4x4 c = (Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * cam.worldToCameraMatrix).inverse;
			bool eye = IsEye(cam, left: true) || IsEye(cam, left: false);
			if (eye && Plugin.MatchEyeEffects.Value)
			{
				Matrix4x4 p = cam.projectionMatrix;
				float ox = p.m00 != 0f ? p.m02 / p.m00 : 0f;
				Vector4 fwd = c.GetColumn(2) + c.GetColumn(0) * ox;
				c.SetColumn(2, fwd);
				if (skyLogged++ < 4)
				{
					Plugin.L.LogInfo("Eyes: " + what + " directions for " + cam.name + " moved sideways by " + ox.ToString("0.000") + " (off-centre view)");
				}
			}
			m.SetMatrix(camToWorldId, c);
		}
		catch (Exception ex)
		{
			if (skyLogged++ < 8)
			{
				Plugin.L.LogWarning("Eyes: " + what + " directions: " + ex.Message);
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
			try
			{
				SkyDome.Tick(VRRig.I);
			}
			catch
			{
			}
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
