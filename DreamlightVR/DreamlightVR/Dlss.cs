using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

// [Camera] AntiAliasing = DLAA: NVIDIA DLSS at full resolution (anti-aliasing only) on each eye, through the
// mod's native bridge ddv_dlss.dll (native/dlss) and NVIDIA's nvngx_dlss.dll, both in the plugin folder.
//
// How the eye frames get to DLSS: the eyes run URP's TAA path (Game.EyeAntialiasing), which jitters their
// projection each frame and draws URP's motion vectors and depth texture. URP's own TAA blend is made a
// pass-through (quality VeryLow, frame influence 1: it outputs the current frame), so DLSS gets plain jittered
// frames. URP submits each camera's GPU work before RenderPipelineManager.endCameraRendering, so at that moment
// a command buffer of ours runs after that eye's frame and before the other eye starts: it hands DLSS the eye's
// finished picture (post-processed, LDR), the depth and motion vector textures caught from URP's TAA pass while the eye was drawn, and
// the frame's jitter (TemporalAA.cs reads it from URP's camera data). DLSS writes its result back into the eye's
// texture, which then goes to the headset as before. Each eye has its own DLSS instance, so its own history.
internal static class Dlss
{
	public static bool Wanted => Plugin.AntiAliasing != null && IsDlss(Plugin.AntiAliasing.Value);

	public static bool IsDlss(string mode) => mode == "DLAA" || (mode != null && mode.StartsWith("DLSS"));

	// [Camera] AntiAliasing DLSS Quality / Balanced / Performance: the eyes are drawn smaller by this factor per
	// side and DLSS brings them up to the headset's size (NVIDIA's standard ratios). 1 = DLAA / no DLSS.
	public static float Scale
	{
		get
		{
			switch (Plugin.AntiAliasing?.Value)
			{
			case "DLSS Quality": return 2f / 3f;
			case "DLSS Balanced": return 0.58f;
			case "DLSS Performance": return 0.5f;
			default: return 1f;
			}
		}
	}

	// NVSDK_NGX_PerfQuality_Value for the mode
	private static int Quality()
	{
		switch (Plugin.AntiAliasing?.Value)
		{
		case "DLSS Quality": return 2;
		case "DLSS Balanced": return 1;
		case "DLSS Performance": return 0;
		default: return QualityDlaa;
		}
	}

	// the frame each eye last had DLSS's full-size result issued into its upscale texture (VRRig.EndOfFrame
	// shows that one then, otherwise the small eye picture stretched)
	private static readonly int[] upscaledFrame = { -1, -1 };

	public static bool Upscaled(int eye) => upscaledFrame[eye] == Time.frameCount;

	// the native bridge's status: 0 not started, 1 ready, -1 failed / not available
	public static int Status => loaded ? DDV_DLSS_Status() : -1;

	private const string Dll = "ddv_dlss.dll";

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr LoadLibraryW(string path);

	[DllImport(Dll)] private static extern int DDV_DLSS_Status();
	[DllImport(Dll)] private static extern int DDV_DLSS_PopLog(byte[] buf, int size);
	[DllImport(Dll)] private static extern IntPtr DDV_DLSS_GetRenderEventFunc();
	[DllImport(Dll)] private static extern int DDV_DLSS_EvalDataSize();
	[DllImport(Dll)] private static extern int DDV_DLSS_InitDataSize();
	[DllImport(Dll)] private static extern int DDV_DLSS_CompositeDataSize();
	[DllImport(Dll)] private static extern int DDV_DLSS_SaveDepthDataSize();
	[DllImport(Dll)] private static extern int DDV_DLSS_UiTargetDataSize();
	[DllImport(Dll)] private static extern int DDV_DLSS_UiDepthStatus();

	// event 5: keep a copy of an eye's world depth; event 6: ready a UI picture (cleared, its depth the world's)
	[StructLayout(LayoutKind.Sequential)]
	private struct SaveDepthData
	{
		public IntPtr src;
		public int eye;
		public int pad;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct UiTargetData
	{
		public IntPtr color;
		public IntPtr depth;
		public int eye;
		public int useDepth;
	}

	private static readonly IntPtr[] depthMem = new IntPtr[2 * 4];
	private static int depthSlot;
	private static CommandBuffer depthCmd;
	private static readonly int[] depthSaved = { -1, -1 };
	private static bool depthLogged;

	/// <summary>The helper can keep the world's depth for the UI pass (a ddv_dlss.dll of this version).</summary>
	public static bool UiDepthReady => Load() && depthMem[0] != IntPtr.Zero && DDV_DLSS_UiDepthStatus() >= 0;

	// event 4: lay a UI picture over an eye picture (UiPass)
	[StructLayout(LayoutKind.Sequential)]
	private struct CompositeData
	{
		public IntPtr over;
		public IntPtr dst;
		public int flipY;
		public int pad;
	}

	private static readonly IntPtr[] compMem = new IntPtr[2 * 4];
	private static int compSlot;
	private static CommandBuffer compCmd;

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct InitData
	{
		public IntPtr anyTexture;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string dllDir;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string dataDir;
		public int verboseLog;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct EvalData
	{
		public int eye;
		public int reset;
		public IntPtr color;
		public IntPtr depth;
		public IntPtr motion;
		public uint renderWidth, renderHeight;
		public uint outWidth, outHeight;
		public float jitterX, jitterY;
		public float mvScaleX, mvScaleY;
		public int quality;
		public int preset;
		public int flags;
		public IntPtr output;
	}

	// NVSDK_NGX_PerfQuality_Value_DLAA and the DLSS create flags used
	private const int QualityDlaa = 5;
	private const int FlagDepthInverted = 1 << 3;
	// motion vectors at the render size, not the output size (DLSS's default assumption): needed when upscaling
	private const int FlagMvLowRes = 1 << 1;

	// the frames a render-thread event may still be pending for: each eye gets its own slots, reused round-robin
	private const int Slots = 4;

	private static bool loadTried, loaded, initIssued;
	private static IntPtr eventFunc;
	private static IntPtr initMem;
	private static readonly IntPtr[,] evalMem = new IntPtr[2, Slots];
	private static readonly int[] slot = new int[2];
	private static readonly bool[] needReset = { true, true };
	private static CommandBuffer cmd;
	private static readonly byte[] logBuf = new byte[1024];

	// this frame's jitter of each eye in render pixels (URP's, from TemporalAA.CameraMatricesPost)
	private static readonly Vector2[] jitter = new Vector2[2];

	// native pointers of render textures, fetched once each (GetNativeTexturePtr waits for the render thread)
	private static readonly Dictionary<IntPtr, (IntPtr ptr, int w, int h)> nativePtrs = new Dictionary<IntPtr, (IntPtr, int, int)>();

	private static int depthId, motionId;
	private static Il2CppSystem.Action<ScriptableRenderContext, Camera> camEndHook;
	private static string lastProblem;

	// The depth and motion vector textures of the eye being drawn, caught as URP's TAA pass puts them on its
	// material (Material.SetTextureImpl, see SetTexturePre). URP (render graph) resets its global texture slots
	// and leaves nothing on the material after a camera, so this is the one place to get them; their contents
	// stay valid until the other eye starts drawing (the pooled textures are reused then).
	private static readonly RenderTexture[] caughtDepth = new RenderTexture[2];
	private static readonly RenderTexture[] caughtMotion = new RenderTexture[2];
	private static readonly int[] caughtFrame = { -1, -1 };

	// the eye URP is drawing now (between begin- and endCameraRendering), -1 = none
	private static int drawingEye = -1;

	private static Il2CppSystem.Action<ScriptableRenderContext, Camera> camStartHook;

	public static void ApplyPatches(Harmony harmony)
	{
		try
		{
			depthId = Shader.PropertyToID("_CameraDepthTexture");
			motionId = Shader.PropertyToID("_TaaMotionVectorTex");
			harmony.Patch(AccessTools.Method(typeof(Material), "SetTextureImpl", new Type[] { typeof(int), typeof(Texture) }), prefix: new HarmonyMethod(typeof(Dlss), nameof(SetTexturePre)));
			camStartHook = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>((Action<ScriptableRenderContext, Camera>)((ScriptableRenderContext ctx, Camera cam) =>
			{
				drawingEye = Wanted || UiPass.WantsDepth ? EyeOf(cam) : -1;
				UiPass.BeforeCamera(cam);
			}));
			Il2CppSystem.Action<ScriptableRenderContext, Camera> b = RenderPipelineManager.beginCameraRendering;
			RenderPipelineManager.beginCameraRendering = (b == null) ? camStartHook : Il2CppSystem.Delegate.Combine(b, camStartHook).Cast<Il2CppSystem.Action<ScriptableRenderContext, Camera>>();
			camEndHook = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>((Action<ScriptableRenderContext, Camera>)((ScriptableRenderContext ctx, Camera cam) => AfterCamera(cam)));
			Il2CppSystem.Action<ScriptableRenderContext, Camera> e = RenderPipelineManager.endCameraRendering;
			RenderPipelineManager.endCameraRendering = (e == null) ? camEndHook : Il2CppSystem.Delegate.Combine(e, camEndHook).Cast<Il2CppSystem.Action<ScriptableRenderContext, Camera>>();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("DLSS hook not installed: " + ex.Message);
		}
	}

	private static int EyeOf(Camera cam)
	{
		VRRig rig = VRRig.I;
		if (rig == null || cam == null)
		{
			return -1;
		}
		return (rig.LeftEye != null && cam.Pointer == rig.LeftEye.Pointer) ? 0 : ((rig.RightEye != null && cam.Pointer == rig.RightEye.Pointer) ? 1 : -1);
	}

	// Every Material.SetTexture goes through here: keep it to an int compare unless an eye is drawing.
	private static void SetTexturePre(Material __instance, int name, Texture value)
	{
		int eye = drawingEye;
		if (eye < 0 || (name != motionId && name != depthId) || value == null)
		{
			return;
		}
		try
		{
			Shader sh = __instance.shader;
			if (sh == null || !sh.name.Contains("TemporalAA"))
			{
				return;
			}
			RenderTexture rt = value.TryCast<RenderTexture>();
			if (name == motionId)
			{
				caughtMotion[eye] = rt;
			}
			else
			{
				caughtDepth[eye] = rt;
			}
			caughtFrame[eye] = Time.frameCount;
		}
		catch
		{
		}
	}

	// Called by TemporalAA.CameraMatricesPost for the eyes: URP's jitter of this frame. URP's projection is
	// jitter (a translation by ox, oy in NDC) x projection, so m02 / m12 move by -ox / -oy.
	private static int jitterLogs;

	public static void NoteJitter(int eye, UniversalCameraData cameraData)
	{
		if (!Wanted)
		{
			return;
		}
		Matrix4x4 p = cameraData.GetProjectionMatrix(0);
		Matrix4x4 n = cameraData.GetProjectionMatrixNoJitter(0);
		RenderTextureDescriptor d = cameraData.cameraTargetDescriptor;
		jitter[eye] = new Vector2(-(p.m02 - n.m02) * d.width * 0.5f, -(p.m12 - n.m12) * d.height * 0.5f);
		// This is URP's jitter in pixels: the picture moves by +jitter. Unity's HDRP moves it by -j and hands DLSS
		// -j, so URP's goes to DLSS as is ([Camera] DlssSigns defaults to 1,1 for the jitter).
		if (jitterLogs < 6 && eye == 0 && jitter[eye] != Vector2.zero)
		{
			jitterLogs++;
			Plugin.L.LogInfo("DLSS: left eye jitter " + jitter[eye].x.ToString("0.###") + ", " + jitter[eye].y.ToString("0.###") + " px (" + d.width + "x" + d.height + ")");
		}
	}

	// Drop each eye's DLSS history at the next frame (setting changed, recentre...).
	public static void Reset()
	{
		needReset[0] = true;
		needReset[1] = true;
	}

	private static bool Load()
	{
		if (loadTried)
		{
			return loaded;
		}
		loadTried = true;
		string dir = Plugin.Dir;
		string path = Path.Combine(dir, Dll);
		if (!File.Exists(path))
		{
			Plugin.L.LogWarning("DLSS: " + Dll + " missing in " + dir + " - DLAA and the separate UI pass not available");
			return false;
		}
		if (LoadLibraryW(path) == IntPtr.Zero)
		{
			Plugin.L.LogWarning("DLSS: could not load " + path + " (Win32 error " + Marshal.GetLastWin32Error() + ")");
			return false;
		}
		if (DDV_DLSS_EvalDataSize() != Marshal.SizeOf<EvalData>() || DDV_DLSS_InitDataSize() != Marshal.SizeOf<InitData>() || DDV_DLSS_CompositeDataSize() != Marshal.SizeOf<CompositeData>())
		{
			Plugin.L.LogWarning("DLSS: " + Dll + " does not match this mod version");
			return false;
		}
		eventFunc = DDV_DLSS_GetRenderEventFunc();
		initMem = Marshal.AllocHGlobal(Marshal.SizeOf<InitData>());
		for (int e = 0; e < 2; e++)
		{
			for (int s = 0; s < Slots; s++)
			{
				evalMem[e, s] = Marshal.AllocHGlobal(Marshal.SizeOf<EvalData>());
			}
		}
		for (int i = 0; i < compMem.Length; i++)
		{
			compMem[i] = Marshal.AllocHGlobal(Marshal.SizeOf<CompositeData>());
		}
		try
		{
			if (DDV_DLSS_SaveDepthDataSize() == Marshal.SizeOf<SaveDepthData>() && DDV_DLSS_UiTargetDataSize() == Marshal.SizeOf<UiTargetData>())
			{
				for (int i = 0; i < depthMem.Length; i++)
				{
					depthMem[i] = Marshal.AllocHGlobal(Math.Max(Marshal.SizeOf<SaveDepthData>(), Marshal.SizeOf<UiTargetData>()));
				}
				depthCmd = new CommandBuffer { name = "DreamlightVR UI depth" };
			}
			else
			{
				Plugin.L.LogWarning("DLSS: " + Dll + "'s UI depth doesn't match this mod version - the UI stays on top");
			}
		}
		catch (EntryPointNotFoundException)
		{
			Plugin.L.LogWarning("DLSS: " + Dll + " is older than this mod (no UI depth) - the UI stays on top");
		}
		cmd = new CommandBuffer { name = "DreamlightVR DLSS" };
		compCmd = new CommandBuffer { name = "DreamlightVR UI composite" };
		loaded = true;
		return true;
	}

	// Main thread, once per frame (VRRig): start NGX when DLAA is wanted, pass its log lines on.
	public static void Tick()
	{
		if (!Wanted && !initIssued && !UiPass.Active)
		{
			return;
		}
		if (!Load())
		{
			return;
		}
		if (!initIssued && Wanted && !File.Exists(Path.Combine(Plugin.Dir, "nvngx_dlss.dll")))
		{
			Problem("nvngx_dlss.dll missing in the plugin folder - DLAA not available");
		}
		else if (!initIssued && Wanted && VRRig.Ready && VRRig.I != null && VRRig.I.LeftEye != null && VRRig.I.LeftEye.targetTexture != null)
		{
			initIssued = true;
			string dir = Plugin.Dir;
			InitData d = new InitData
			{
				anyTexture = VRRig.I.LeftEye.targetTexture.GetNativeTexturePtr(),
				dllDir = dir,
				dataDir = dir,
				verboseLog = Plugin.VerboseLogging != null && Plugin.VerboseLogging.Value ? 1 : 0
			};
			Marshal.StructureToPtr(d, initMem, false);
			cmd.Clear();
			cmd.IssuePluginEventAndData(eventFunc, 1, initMem);
			Graphics.ExecuteCommandBuffer(cmd);
			Plugin.L.LogInfo("DLSS: starting NVIDIA NGX");
		}
		int n;
		while ((n = DDV_DLSS_PopLog(logBuf, logBuf.Length)) > 0)
		{
			Plugin.L.LogInfo("DLSS: " + System.Text.Encoding.UTF8.GetString(logBuf, 0, n));
		}
	}

	// Main thread (VRRig.EndOfFrame): both eyes' UI pictures over the eye pictures, on the render thread in order
	// with the frame's other work.
	public static void Composite(RenderTexture overL, RenderTexture dstL, RenderTexture overR, RenderTexture dstR, bool flipY)
	{
		if (!Load())
		{
			return;
		}
		compCmd.Clear();
		RenderTexture[] over = { overL, overR };
		RenderTexture[] dst = { dstL, dstR };
		for (int e = 0; e < 2; e++)
		{
			if (over[e] == null || dst[e] == null)
			{
				continue;
			}
			CompositeData d = new CompositeData { over = Native(over[e]), dst = Native(dst[e]), flipY = flipY ? 1 : 0 };
			IntPtr mem = compMem[compSlot];
			compSlot = (compSlot + 1) % compMem.Length;
			Marshal.StructureToPtr(d, mem, false);
			compCmd.IssuePluginEventAndData(eventFunc, 4, mem);
		}
		Graphics.ExecuteCommandBuffer(compCmd);
	}

	// the eye's world depth (caught from URP's TAA pass this frame) kept for its UI picture (event 5)
	private static void SaveEyeDepth(Camera cam)
	{
		int eye = EyeOf(cam);
		if (eye < 0 || !UiPass.WantsDepth || !UiDepthReady)
		{
			return;
		}
		RenderTexture depth = caughtFrame[eye] == Time.frameCount ? caughtDepth[eye] : null;
		if (depth == null)
		{
			if (!depthLogged)
			{
				depthLogged = true;
				Plugin.L.LogInfo("VR UI depth: no world depth this frame (caught from URP's TAA pass: TAA, DLAA or DLSS) - the UI is on top");
			}
			return;
		}
		SaveDepthData d = new SaveDepthData { src = Native(depth), eye = eye };
		IntPtr mem = depthMem[depthSlot];
		depthSlot = (depthSlot + 1) % depthMem.Length;
		Marshal.StructureToPtr(d, mem, false);
		depthCmd.Clear();
		depthCmd.IssuePluginEventAndData(eventFunc, 5, mem);
		Graphics.ExecuteCommandBuffer(depthCmd);
		depthSaved[eye] = Time.frameCount;
		if (!depthLogged)
		{
			depthLogged = true;
			Plugin.L.LogInfo("VR UI depth: the world's depth kept for the UI (" + depth.width + "x" + depth.height + ")");
		}
	}

	/// <summary>Before a UI camera draws (UiPass): its picture cleared, its depth the eye's world depth when kept this
	/// frame (else far: the UI on top). False: the helper can't (the camera must clear for itself).</summary>
	public static bool UiTarget(RenderTexture color, int eye, bool wantDepth)
	{
		if (color == null || !UiDepthReady)
		{
			return false;
		}
		UiTargetData d = new UiTargetData
		{
			color = Native(color),
			depth = color.GetNativeDepthBufferPtr(),
			eye = eye,
			useDepth = wantDepth && depthSaved[eye] == Time.frameCount ? 1 : 0
		};
		if (d.color == IntPtr.Zero || d.depth == IntPtr.Zero)
		{
			return false;
		}
		IntPtr mem = depthMem[depthSlot];
		depthSlot = (depthSlot + 1) % depthMem.Length;
		Marshal.StructureToPtr(d, mem, false);
		depthCmd.Clear();
		depthCmd.IssuePluginEventAndData(eventFunc, 6, mem);
		Graphics.ExecuteCommandBuffer(depthCmd);
		return true;
	}

	private static void AfterCamera(Camera cam)
	{
		try
		{
			SaveEyeDepth(cam);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("VR UI depth: " + ex.Message);
		}
		try
		{
			VRRig rig = VRRig.I;
			if (!Wanted || !loaded || rig == null || cam == null || DDV_DLSS_Status() != 1)
			{
				return;
			}
			int eye = (rig.LeftEye != null && cam.Pointer == rig.LeftEye.Pointer) ? 0 : ((rig.RightEye != null && cam.Pointer == rig.RightEye.Pointer) ? 1 : -1);
			if (eye < 0)
			{
				return;
			}
			drawingEye = -1;
			RenderTexture color = cam.targetTexture;
			bool fresh = caughtFrame[eye] == Time.frameCount;
			RenderTexture depth = fresh ? caughtDepth[eye] : null;
			RenderTexture motion = fresh ? caughtMotion[eye] : null;
			if (color == null || depth == null || motion == null)
			{
				Problem("waiting for URP's " + (color == null ? "eye texture" : depth == null ? "depth texture" : "motion vectors") + " (caught from URP's TAA pass; is TAA running on the eyes? see the 'TAA on' lines)");
				return;
			}
			if (depth.width != color.width || motion.width != color.width || depth.height != color.height || motion.height != color.height)
			{
				Problem("texture sizes differ: eye " + color.width + "x" + color.height + ", depth " + depth.width + "x" + depth.height + ", motion " + motion.width + "x" + motion.height);
				return;
			}
			Vector4 s = Signs();
			RenderTexture up = rig.UpscaleTarget(eye);
			int ow = up != null ? up.width : color.width;
			int oh = up != null ? up.height : color.height;
			EvalData d = new EvalData
			{
				eye = eye,
				reset = needReset[eye] ? 1 : 0,
				color = Native(color),
				depth = Native(depth),
				motion = Native(motion),
				renderWidth = (uint)color.width,
				renderHeight = (uint)color.height,
				outWidth = (uint)ow,
				outHeight = (uint)oh,
				jitterX = jitter[eye].x * s.x,
				jitterY = jitter[eye].y * s.y,
				mvScaleX = color.width * s.z,
				mvScaleY = color.height * s.w,
				quality = up != null ? Quality() : QualityDlaa,
				preset = Preset(),
				flags = (SystemInfo.usesReversedZBuffer ? FlagDepthInverted : 0) | (up != null ? FlagMvLowRes : 0),
				output = up != null ? Native(up) : IntPtr.Zero
			};
			needReset[eye] = false;
			IntPtr mem = evalMem[eye, slot[eye]];
			slot[eye] = (slot[eye] + 1) % Slots;
			Marshal.StructureToPtr(d, mem, false);
			cmd.Clear();
			cmd.IssuePluginEventAndData(eventFunc, 2, mem);
			Graphics.ExecuteCommandBuffer(cmd);
			if (up != null)
			{
				upscaledFrame[eye] = Time.frameCount;
			}
			lastProblem = null;
		}
		catch (Exception ex)
		{
			Problem(ex.Message);
		}
	}

	// a render texture about to be destroyed: drop its cached native pointer (a new one may get its address)
	public static void Forget(RenderTexture rt)
	{
		if (rt != null)
		{
			nativePtrs.Remove(rt.Pointer);
		}
	}

	private static IntPtr Native(RenderTexture rt)
	{
		IntPtr key = rt.Pointer;
		if (!nativePtrs.TryGetValue(key, out var v) || v.w != rt.width || v.h != rt.height || v.ptr == IntPtr.Zero)
		{
			v = (rt.GetNativeTexturePtr(), rt.width, rt.height);
			nativePtrs[key] = v;
		}
		return v.ptr;
	}

	// [Camera] DlssSigns: multipliers for jitter x / y and motion vectors x / y (conventions differ between engines;
	// wrong ones show as a blurry, wobbling (jitter) or smearing (motion) picture)
	private static string signsText;

	private static Vector4 signs = new Vector4(1f, 1f, -1f, -1f);

	private static Vector4 Signs()
	{
		string t = Plugin.DlssSigns.Value ?? "";
		if (t != signsText)
		{
			signsText = t;
			string[] parts = t.Split(',');
			Vector4 v = new Vector4(1f, 1f, -1f, -1f);
			for (int i = 0; i < 4 && i < parts.Length; i++)
			{
				if (float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f))
				{
					v[i] = f;
				}
			}
			signs = v;
			Reset();
		}
		return signs;
	}

	private static int Preset()
	{
		switch (Plugin.DlssPreset.Value)
		{
		case "F": return 6;
		case "J": return 10;
		case "K": return 11;
		case "L": return 12;
		case "M": return 13;
		default: return 0;
		}
	}

	private static void Problem(string msg)
	{
		if (msg != lastProblem)
		{
			lastProblem = msg;
			Plugin.L.LogWarning("DLSS: " + msg);
		}
	}
}
