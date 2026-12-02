using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

// Diagnostic for "the eyes don't match" (grass in one eye only, sky / fog gradient different per eye). The game
// draws grass, fog and sky in its own render passes (DDV.GraphicsPipeline: GrassRenderFeature, WeatherRenderFeature)
// that are set up from a camera. Every 10 s one frame is sampled: which cameras render, in what order, and for each
// VR eye which camera the grass culling planes and the fog / sky set-up belong to. Temporary: remove once fixed.
internal static class EyeDiag
{
	private static int sampleFrame = -1;

	private static float nextSample = 20f;

	private static int samples;

	private static readonly StringBuilder line = new StringBuilder();

	private static string fogCam = "-";

	private static int fogCalls;

	private static Il2CppSystem.Action<ScriptableRenderContext, Camera> endCam;

	public static void Install(Harmony h)
	{
		try
		{
			endCam = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>((Action<ScriptableRenderContext, Camera>)((ScriptableRenderContext ctx, Camera cam) =>
			{
				OnEndCamera(cam);
			}));
			Il2CppSystem.Action<ScriptableRenderContext, Camera> cur = RenderPipelineManager.endCameraRendering;
			RenderPipelineManager.endCameraRendering = (cur == null) ? endCam : Il2CppSystem.Delegate.Combine(cur, endCam).Cast<Il2CppSystem.Action<ScriptableRenderContext, Camera>>();
			h.Patch(AccessTools.Method(typeof(Mdl.Graphic.SkyFogOccluder), "UpdateCullParams"), prefix: new HarmonyMethod(typeof(EyeDiag), nameof(FogCullPre)));
			Plugin.L.LogInfo("Eye diagnostic on: a sample every 10 s (lines start with 'Eyes:')");
			LogCodeAddresses();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Eye diagnostic not installed: " + ex.Message);
		}
	}

	// Where the game's grass / weather / sky code sits in GameAssembly.dll (offsets from its start), so it can be
	// read with a disassembler: every method of these types, from the interop's method info pointers.
	private static void LogCodeAddresses()
	{
		try
		{
			IntPtr gameAssembly = IntPtr.Zero;
			foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
			{
				if (string.Equals(m.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase))
				{
					gameAssembly = m.BaseAddress;
					break;
				}
			}
			if (gameAssembly == IntPtr.Zero)
			{
				Plugin.L.LogWarning("Code addresses: GameAssembly.dll not found");
				return;
			}
			Type[] types =
			{
				typeof(Mdl.Graphic.GrassRenderFeature),
				typeof(Mdl.Graphic.GrassRenderFeature.GrassPass),
				typeof(Mdl.Graphic.GrassRenderFeature.GrassMaskPass),
				typeof(Mdl.Graphic.WeatherRenderFeature),
				typeof(Mdl.Graphic.SkyPrepass),
				typeof(Mdl.Graphic.FogPass),
				typeof(Mdl.Graphic.SkyFogOccluder),
				typeof(Mdl.Graphic.GrassData)
			};
			StringBuilder sb = new StringBuilder("Code addresses (GameAssembly.dll offsets):");
			foreach (Type t in types)
			{
				// the lambdas the passes record (render functions) are in nested classes
				List<Type> all = new List<Type> { t };
				all.AddRange(t.GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic));
				foreach (Type tt in all)
				{
					foreach (System.Reflection.FieldInfo f in tt.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
					{
						if (!f.Name.StartsWith("NativeMethodInfoPtr_") || f.FieldType != typeof(IntPtr))
						{
							continue;
						}
						IntPtr info = (IntPtr)f.GetValue(null);
						if (info == IntPtr.Zero)
						{
							continue;
						}
						IntPtr code = System.Runtime.InteropServices.Marshal.ReadIntPtr(info);
						long rva = code == IntPtr.Zero ? 0 : code.ToInt64() - gameAssembly.ToInt64();
						sb.Append("\n  ").Append(tt.FullName).Append(' ').Append(f.Name.Substring("NativeMethodInfoPtr_".Length)).Append(" = 0x").Append(rva.ToString("X"));
					}
				}
			}
			Plugin.L.LogInfo(sb.ToString());
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Code addresses: " + ex.Message);
		}
	}

	private static void FogCullPre(Camera camera)
	{
		if (Time.frameCount == sampleFrame)
		{
			fogCalls++;
			fogCam = camera != null ? camera.name : "null";
		}
	}

	public static void Tick()
	{
		if (samples >= 30 || !VRRig.Ready || Time.unscaledTime < nextSample)
		{
			return;
		}
		nextSample = Time.unscaledTime + 10f;
		sampleFrame = Time.frameCount + 1;
		samples++;
		line.Clear();
		fogCalls = 0;
		fogCam = "-";
		try
		{
			line.Append("Eyes: sample ").Append(samples).Append(", fog pass drawFog ").Append(Mdl.Graphic.FogPass.drawFog).Append(", scene fog ").Append(RenderSettings.fog);
		}
		catch (Exception ex)
		{
			line.Append("Eyes: sample ").Append(samples).Append(" (").Append(ex.Message).Append(')');
		}
	}

	private static void OnEndCamera(Camera cam)
	{
		if (cam == null)
		{
			return;
		}
		int f = Time.frameCount;
		if (f == sampleFrame + 1 && line.Length > 0)
		{
			Plugin.L.LogInfo(line.ToString());
			line.Clear();
			return;
		}
		if (f != sampleFrame)
		{
			return;
		}
		try
		{
			line.Append("\n  ").Append(cam.name).Append(" (depth ").Append(cam.depth).Append(')');
			if (!cam.name.StartsWith("VR_"))
			{
				return;
			}
			line.Append(": fog set up for ").Append(fogCam).Append(" (").Append(fogCalls).Append(" calls so far)");
			Mdl.Graphic.GrassRenderFeature g = Mdl.Graphic.GrassRenderFeature.instance;
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> planes = g != null ? g.frustrumPlanes : null;
			if (planes == null || planes.Length < 6)
			{
				line.Append(", grass planes none");
				return;
			}
			line.Append(", grass culled with ").Append(BestMatch(planes));
			// how far each grass culling side is turned from this eye's real view (left, right, bottom, top), and
			// the camera's field of view / aspect
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> own = GeometryUtility.CalculateFrustumPlanes(cam);
			line.Append(", sides off by");
			for (int i = 0; i < 4; i++)
			{
				line.Append(' ').Append(Vector3.Angle(own[i].normal, planes[i].normal).ToString("0.0"));
			}
			line.Append(" deg, far ").Append(planes[5].distance.ToString("0")).Append(" vs ").Append(own[5].distance.ToString("0"));
			line.Append(", fov ").Append(cam.fieldOfView.ToString("0.0")).Append(" aspect ").Append(cam.aspect.ToString("0.00"));
			// the grass mask's view: whose is it, and where it puts this eye and a point 3 m ahead on the ground
			Mdl.Graphic.GrassRenderFeature.GrassPass gp = g.grassPass;
			if (gp != null)
			{
				Matrix4x4 vp = gp.grassMaskVP;
				Vector3 ahead = cam.transform.position + Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized * 3f;
				ahead.y -= 1.5f;
				line.Append("\n      grass mask: eye at ").Append(vp.MultiplyPoint(cam.transform.position).ToString("F3"))
					.Append(", 3 m ahead at ").Append(vp.MultiplyPoint(ahead).ToString("F3"))
					.Append(", rect ").Append(gp.grassMaskRect.ToString())
					.Append(", matches ").Append(MaskMatch(vp))
					.Append(", offset ").Append(vp.m03.ToString("F5")).Append(' ').Append(vp.m13.ToString("F5")).Append(' ').Append(vp.m23.ToString("F5"))
					.Append(", scale ").Append(vp.m00.ToString("F5")).Append(' ').Append(vp.m11.ToString("F5")).Append(' ').Append(vp.m22.ToString("F5"));
			}
		}
		catch (Exception ex)
		{
			line.Append(" (").Append(ex.Message).Append(')');
		}
	}

	// which camera's view-projection the mask matrix is (as is, or in GPU form)
	private static string MaskMatch(Matrix4x4 vp)
	{
		VRRig rig = VRRig.I;
		StringBuilder sb = new StringBuilder();
		foreach (Camera c in new Camera[] { rig != null ? rig.LeftEye : null, rig != null ? rig.RightEye : null, Game.MainCam })
		{
			if (c == null)
			{
				continue;
			}
			Matrix4x4 a = c.projectionMatrix * c.worldToCameraMatrix;
			Matrix4x4 b = GL.GetGPUProjectionMatrix(c.projectionMatrix, true) * c.worldToCameraMatrix;
			float ea = 0f;
			float eb = 0f;
			for (int i = 0; i < 16; i++)
			{
				ea += Mathf.Abs(a[i] - vp[i]);
				eb += Mathf.Abs(b[i] - vp[i]);
			}
			sb.Append(c.name).Append('=').Append(Mathf.Min(ea, eb).ToString("0.000")).Append(' ');
		}
		return sb.ToString().Trim();
	}

	// which camera's view the planes are
	private static string BestMatch(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> planes)
	{
		List<Camera> cams = new List<Camera>();
		VRRig rig = VRRig.I;
		if (rig != null)
		{
			cams.Add(rig.LeftEye);
			cams.Add(rig.RightEye);
		}
		if (Game.MainCam != null)
		{
			cams.Add(Game.MainCam);
		}
		if (Camera.main != null)
		{
			cams.Add(Camera.main);
		}
		string best = "none";
		float bestErr = float.MaxValue;
		StringBuilder all = new StringBuilder();
		foreach (Camera c in cams)
		{
			if (c == null)
			{
				continue;
			}
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> p = GeometryUtility.CalculateFrustumPlanes(c);
			float err = 0f;
			for (int i = 0; i < 6; i++)
			{
				err += (p[i].normal - planes[i].normal).magnitude + Mathf.Abs(p[i].distance - planes[i].distance) * 0.1f;
			}
			all.Append(' ').Append(c.name).Append('=').Append(err.ToString("0.000"));
			if (err < bestErr)
			{
				bestErr = err;
				best = c.name;
			}
		}
		return best + " [" + all.ToString().Trim() + "]";
	}
}
