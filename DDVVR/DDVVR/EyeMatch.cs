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
			h.Patch(AccessTools.Method(typeof(Mdl.Graphic.GrassRenderFeature.GrassMaskPass), "RecordRenderGraph"), prefix: new HarmonyMethod(typeof(EyeMatch), nameof(MaskPre)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Grass culling not installed: " + ex.Message);
		}
	}

	// ---------- grass: drawn past the edges of each eye's view, and further out ----------
	// The grass pass culls its blades with the drawing eye's view (GrassRenderFeature.frustrumPlanes, worked out
	// for each camera just before the pass): a blade whose root is just outside one eye's view pops in and out
	// there, differently in each eye. For the VR eyes the sides are moved out by [Camera] GrassEdgeMargin and the
	// far end by GrassDistance (the game's own grass distance is scaled the same).
	private static int grassFrame = -1;

	private static IntPtr grassCam;

	private static float grassDistOrig = -1f;

	private static int grassLogged;

	// ---------- one grass mask window for both eyes ----------
	// Roads and placed objects cut the grass out through a top-down mask. Its window (GrassPass.grassMaskVP) is
	// placed from each eye's own view - the two came out about 12 m apart in the same frame (the eyes look in
	// slightly different directions) - so each eye's mask fell on different texels and cut different blades at
	// every edge. The right eye now uses the left eye's window, both when the mask is drawn and when the grass
	// reads it.
	private static Matrix4x4 leftMaskVP;

	private static Rect leftMaskRect;

	private static int maskFrame = -1;

	private static int maskLogged;

	private static void MaskWindow()
	{
		if (!Plugin.MatchEyeEffects.Value || current == null)
		{
			return;
		}
		Mdl.Graphic.GrassRenderFeature g = Mdl.Graphic.GrassRenderFeature.instance;
		Mdl.Graphic.GrassRenderFeature.GrassPass gp = g != null ? g.grassPass : null;
		if (gp == null)
		{
			return;
		}
		if (IsEye(current, left: true))
		{
			leftMaskVP = gp.grassMaskVP;
			leftMaskRect = gp.grassMaskRect;
			maskFrame = Time.frameCount;
		}
		else if (IsEye(current, left: false) && maskFrame == Time.frameCount)
		{
			if (maskLogged++ < 2)
			{
				Plugin.L.LogInfo("Eyes: right eye grass mask window moved to the left eye's (offset " + gp.grassMaskVP.m03.ToString("F3") + " " + gp.grassMaskVP.m13.ToString("F3") + " -> " + leftMaskVP.m03.ToString("F3") + " " + leftMaskVP.m13.ToString("F3") + ")");
			}
			gp.grassMaskVP = leftMaskVP;
			gp.grassMaskRect = leftMaskRect;
		}
	}

	private static void MaskPre()
	{
		try
		{
			MaskWindow();
		}
		catch (Exception ex)
		{
			if (maskLogged++ < 2)
			{
				Plugin.L.LogWarning("Grass mask window: " + ex.Message);
			}
		}
	}

	private static void GrassPre()
	{
		try
		{
			MaskWindow();
		}
		catch
		{
		}
		try
		{
			Mdl.Graphic.GrassRenderFeature g = Mdl.Graphic.GrassRenderFeature.instance;
			if (g == null)
			{
				return;
			}
			Mdl.Graphic.GrassSettings s = g.settings;
			if (s != null)
			{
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
			if (current == null || (!IsEye(current, left: true) && !IsEye(current, left: false)))
			{
				return;
			}
			// once per eye per frame (the planes are worked out again for each camera)
			if (grassFrame == Time.frameCount && grassCam == current.Pointer)
			{
				return;
			}
			grassFrame = Time.frameCount;
			grassCam = current.Pointer;
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> planes = g.frustrumPlanes;
			if (planes == null || planes.Length < 6)
			{
				return;
			}
			float margin = Mathf.Max(0f, Plugin.GrassEdgeMargin.Value);
			for (int i = 0; i < 4; i++)
			{
				Plane p = planes[i];
				p.distance += margin;
				planes[i] = p;
			}
			float mult = Mathf.Clamp(Plugin.GrassDistance.Value, 0.25f, 8f);
			Plane far = planes[5];
			float farDist = Vector3.Dot(far.normal, current.transform.position) + far.distance;
			if (farDist > 0f)
			{
				far.distance += (mult - 1f) * farDist;
				planes[5] = far;
			}
			if (grassLogged++ < 2)
			{
				Plugin.L.LogInfo("Grass for " + current.name + ": culled " + margin.ToString("0.#") + " m past the view edges, out to " + (farDist * mult).ToString("0") + " m");
			}
		}
		catch (Exception ex)
		{
			if (grassLogged++ < 2)
			{
				Plugin.L.LogWarning("Grass culling: " + ex.Message);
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
