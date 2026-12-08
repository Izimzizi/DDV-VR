using HarmonyLib;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

/// <summary>
/// The two eye cameras and their textures.
///  - Each eye draws into its own texture ("drawn": the eye's size, or smaller for DLSS upscaling, with the eye MSAA
///    sample count). DLSS writes the full-size picture into "upscaled"; FrameSubmit copies the result into "output",
///    the single-sample texture of OpenXR's view size that goes to the headset.
///  - The eyes take their look from the game's camera (FollowGameCamera): background, far plane, HDR, URP renderer,
///    shadows, volumes, post-processing, anti-aliasing. That copy is made when the game camera changes and when the
///    game applies its graphics settings, not every frame.
/// </summary>
internal sealed class EyeCameras
{
	public Camera Left;
	public Camera Right;

	private readonly Transform parent;
	private readonly RenderTexture[] drawn = new RenderTexture[2];
	private readonly RenderTexture[] output = new RenderTexture[2];
	private readonly RenderTexture[] upscaled = new RenderTexture[2];
	private readonly float[] matrix = new float[16];
	private int repairs;

	private static readonly string[] Names = { "VR_LeftEye", "VR_RightEye" };

	// the game camera whose MSAA was switched off (eye MSAA raises the URP asset's count for every camera)
	private static System.IntPtr flatMsaaOff;

	private static bool lastPost = true;
	private static bool lastOcclusion = true;

	public EyeCameras(Transform parent)
	{
		this.parent = parent;
		Left = Make(0);
		Right = Make(1);
	}

	public Camera this[int eye] => eye == 0 ? Left : Right;

	public RenderTexture Drawn(int eye) => drawn[eye];

	public RenderTexture Output(int eye) => output[eye];

	public RenderTexture Upscaled(int eye) => upscaled[eye];

	private Camera Make(int eye)
	{
		var go = new GameObject(Names[eye]);
		go.transform.SetParent(parent, false);
		Camera cam = go.AddComponent<Camera>();
		cam.enabled = false;
		cam.stereoTargetEye = StereoTargetEyeMask.None;
		cam.depth = 100 + eye;
		cam.nearClipPlane = NearClip;
		cam.farClipPlane = MinFarClip;
		try
		{
			UniversalAdditionalCameraData data = Util.UData(cam);
			data.renderType = CameraRenderType.Base;
			data.allowXRRendering = false;
			data.renderPostProcessing = true;
			data.antialiasing = PostAntialiasing(AntialiasingMode.FastApproximateAntialiasing);
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("URP data for " + Names[eye] + ": " + ex.Message);
		}
		return cam;
	}

	/// <summary>After OpenXR started: make the textures at the headset's view size and switch the eyes on.</summary>
	public bool CreateTextures()
	{
		for (int eye = 0; eye < 2; eye++)
		{
			XR.GetViewSize(eye, out uint w, out uint h);
			if (w == 0 || h == 0)
			{
				Plugin.L.LogError("OpenXR gave no view size for eye " + eye);
				return false;
			}
			output[eye] = NewTexture((int)w, (int)h, eye == 0 ? "VR_LeftOut" : "VR_RightOut", 0, 1);
		}
		MakeDrawTextures();
		for (int eye = 0; eye < 2; eye++)
		{
			this[eye].enabled = true;
		}
		UpdateProjection(1f);
		return true;
	}

	/// <summary>[Camera] AntiAliasing changed: new draw textures if the sample count or the DLSS size changed.</summary>
	public void Rebuild()
	{
		if (!VRRig.Ready || output[0] == null)
		{
			return;
		}
		int msaa = Plugin.EyeMsaa;
		bool same = true;
		for (int eye = 0; eye < 2; eye++)
		{
			RenderTexture d = drawn[eye];
			same &= d != null && d.antiAliasing == msaa && d.width == DrawSize(output[eye].width) && d.height == DrawSize(output[eye].height);
		}
		if (!same)
		{
			MakeDrawTextures();
		}
	}

	private void MakeDrawTextures()
	{
		int msaa = Plugin.EyeMsaa;
		bool upscale = false;
		for (int eye = 0; eye < 2; eye++)
		{
			RenderTexture old = drawn[eye];
			int w = DrawSize(output[eye].width), h = DrawSize(output[eye].height);
			drawn[eye] = NewTexture(w, h, eye == 0 ? "VR_LeftRT" : "VR_RightRT", 24, msaa);
			if (this[eye] != null)
			{
				this[eye].targetTexture = drawn[eye];
			}
			Free(old);
			upscale = w != output[eye].width || h != output[eye].height;
		}
		for (int eye = 0; eye < 2; eye++)
		{
			if (upscale && upscaled[eye] == null)
			{
				upscaled[eye] = NewTexture(output[eye].width, output[eye].height, eye == 0 ? "VR_LeftUp" : "VR_RightUp", 0, 1);
			}
			else if (!upscale && upscaled[eye] != null)
			{
				Free(upscaled[eye]);
				upscaled[eye] = null;
			}
		}
		Plugin.L.LogInfo("Eye textures " + output[0].width + "x" + output[0].height + " / " + output[1].width + "x" + output[1].height + ", MSAA " + msaa + "x" + (upscale ? ", drawn at " + drawn[0].width + "x" + drawn[0].height + " for DLSS upscaling" : ""));
	}

	// the size an eye draws at: Dlss.Scale of the headset's size, even, at least 64
	private static int DrawSize(int full)
	{
		float k = Dlss.Scale;
		return k >= 0.999f ? full : Mathf.Max(64, 2 * Mathf.RoundToInt(full * k * 0.5f));
	}

	private static RenderTexture NewTexture(int w, int h, string name, int depthBits, int msaa)
	{
		var desc = new RenderTextureDescriptor(w, h, RenderTextureFormat.Default, depthBits)
		{
			graphicsFormat = GraphicsFormat.R8G8B8A8_SRGB,
			sRGB = true,
			useMipMap = false,
			autoGenerateMips = false,
			msaaSamples = msaa,
		};
		var t = new RenderTexture(desc) { name = name, hideFlags = HideFlags.DontSave };
		t.Create();
		return t;
	}

	private static void Free(RenderTexture t)
	{
		if (t == null)
		{
			return;
		}
		Dlss.Forget(t);
		t.Release();
		Object.Destroy(t);
	}

	/// <summary>Once a frame: put back an eye the game destroyed, switched off or took the texture from.</summary>
	public void Check()
	{
		for (int eye = 0; eye < 2; eye++)
		{
			Camera cam = this[eye];
			string what = null;
			if (cam == null)
			{
				cam = Make(eye);
				if (eye == 0) Left = cam; else Right = cam;
				cam.enabled = true;
				FollowGameCamera(full: true);
				what = "destroyed";
			}
			else if (!cam.gameObject.activeSelf || !cam.enabled)
			{
				cam.gameObject.SetActive(true);
				cam.enabled = true;
				what = "switched off";
			}
			if (cam.targetTexture == null || cam.targetTexture.Pointer != drawn[eye].Pointer)
			{
				cam.targetTexture = drawn[eye];
				what ??= "given another texture";
			}
			if (what != null && repairs++ < 10)
			{
				Plugin.L.LogWarning(Names[eye] + " was " + what + " by the game: put back");
			}
		}
	}

	public void SetCullingMask(int mask)
	{
		for (int eye = 0; eye < 2; eye++)
		{
			Camera cam = this[eye];
			if (cam != null && cam.cullingMask != mask)
			{
				cam.cullingMask = mask;
			}
		}
	}

	// The eyes' near plane (metres, times the world scale) and their least far plane (metres). Were the settings
	// [Camera] NearClip and MinFarClip; these are their defaults.
	private const float NearClip = 0.03f, MinFarClip = 300f;

	/// <summary>Every frame (the field of view can change): near plane by the world scale, OpenXR's projection.</summary>
	public void UpdateProjection(float scale)
	{
		float near = NearClip * scale;
		for (int eye = 0; eye < 2; eye++)
		{
			Camera cam = this[eye];
			if (cam == null || cam.targetTexture == null)
			{
				continue;
			}
			if (cam.nearClipPlane != near)
			{
				cam.nearClipPlane = near;
			}
			XR.GetProjectionMatrix(eye, matrix, cam.nearClipPlane, cam.farClipPlane);
			Matrix4x4 m = default;
			for (int k = 0; k < 16; k++)
			{
				m[k] = matrix[k];
			}
			cam.projectionMatrix = m;
			UiPass.Follow(cam, eye);
		}
	}

	/// <summary>The eyes' URP anti-aliasing pass for [Camera] AntiAliasing. Auto = the game camera's, except TAA becomes
	/// SMAA (TAA's history and jitter don't suit two off-centre eyes); TAA, DLAA and DLSS run URP's TAA (TemporalAA.cs,
	/// Dlss.cs); MSAA modes need no pass.</summary>
	public static AntialiasingMode PostAntialiasing(AntialiasingMode game)
	{
		string mode = Plugin.AntiAliasing.Value;
		if (mode == "FXAA")
		{
			return AntialiasingMode.FastApproximateAntialiasing;
		}
		if (mode == "SMAA")
		{
			return AntialiasingMode.SubpixelMorphologicalAntiAliasing;
		}
		if (mode == "TAA" || mode == "DLAA" || mode.StartsWith("DLSS"))
		{
			return AntialiasingMode.TemporalAntiAliasing;
		}
		if (mode == "Auto")
		{
			return game == AntialiasingMode.TemporalAntiAliasing ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : game;
		}
		return AntialiasingMode.None;
	}

	// The game's graphics preset decides post-processing (GraphicSettingsData.EnablePostProcess). Not
	// GraphicSettings.EnablePostProcess: that is the flat camera's own flag, which a lite flat camera switches off.
	private static bool GamePostProcessing(bool fallback)
	{
		try
		{
			GraphicSettingsData d = GraphicSettings.CurrentGraphicSettingsData;
			return d != null ? d.EnablePostProcess : fallback;
		}
		catch
		{
			return fallback;
		}
	}

	/// <summary>Give both eyes the game camera's look. full: also its URP renderer (on a new game camera).</summary>
	public static void FollowGameCamera(bool full)
	{
		VRRig rig = VRRig.I;
		Camera game = Game.GameCam;
		if (rig?.Eyes == null || game == null || MenuTheater.Active)
		{
			return;
		}
		KeepFlatCameraSingleSample(game);
		UniversalAdditionalCameraData from = null;
		try
		{
			from = Util.UData(game);
		}
		catch
		{
		}
		bool post = GamePostProcessing(FlatCamera.OriginalPostProcessing(game, from));
		bool eyePost = post;
		bool occlusion = game.useOcclusionCulling && Plugin.OcclusionCulling.Value;
		for (int eye = 0; eye < 2; eye++)
		{
			Camera cam = rig.Eyes[eye];
			if (cam == null)
			{
				continue;
			}
			// the game's camera may only clear depth (something else drew its sky): the eyes draw the sky themselves
			cam.clearFlags = game.clearFlags == CameraClearFlags.Depth || game.clearFlags == CameraClearFlags.Nothing ? CameraClearFlags.Skybox : game.clearFlags;
			cam.backgroundColor = game.backgroundColor;
			cam.farClipPlane = Mathf.Max(game.farClipPlane, MinFarClip);
			cam.allowHDR = game.allowHDR;
			cam.useOcclusionCulling = occlusion;
			if (from != null)
			{
				CopyUrp(from, Util.UData(cam), eyePost, full);
			}
		}
		if (full)
		{
			Plugin.L.LogInfo("Eyes follow the game camera " + Util.Path(game.transform) + " (post-processing " + eyePost + ", occlusion culling " + occlusion + ")");
		}
		else
		{
			if (eyePost != lastPost)
			{
				Plugin.L.LogInfo("Eyes: post-processing " + (eyePost ? "on" : "off") + " (game " + post + ")");
			}
			if (occlusion != lastOcclusion)
			{
				Plugin.L.LogInfo("Eyes: occlusion culling " + (occlusion ? "on" : "off") + " (game " + game.useOcclusionCulling + ", [Camera] OcclusionCulling " + Plugin.OcclusionCulling.Value + ")");
			}
		}
		lastPost = eyePost;
		lastOcclusion = occlusion;
	}

	private static void CopyUrp(UniversalAdditionalCameraData from, UniversalAdditionalCameraData to, bool post, bool full)
	{
		try
		{
			to.renderPostProcessing = post;
			to.antialiasing = PostAntialiasing(from.antialiasing);
			to.antialiasingQuality = from.antialiasingQuality;
			to.renderShadows = from.renderShadows;
			to.volumeLayerMask = from.volumeLayerMask;
			to.volumeTrigger = from.volumeTrigger;
			to.requiresDepthTexture = from.requiresDepthTexture;
			to.requiresColorTexture = from.requiresColorTexture;
			to.stopNaN = from.stopNaN;
			to.dithering = from.dithering;
			SetTaa(to);
			if (full)
			{
				to.SetRenderer(from.m_RendererIndex);
			}
		}
		catch (System.Exception ex)
		{
			if (full)
			{
				Plugin.L.LogWarning("Copying the game camera's URP settings failed: " + ex.Message);
			}
		}
	}

	// DLAA / DLSS: URP's TAA only jitters and writes motion vectors; with quality VeryLow and frame influence 1 it
	// passes the frame through and DLSS does the rest. DLSS upscaling samples textures sharper (mip bias
	// log2(render / output)). Plain TAA: high quality, 0.1 frame influence.
	private static void SetTaa(UniversalAdditionalCameraData d)
	{
		UnityEngine.Rendering.Universal.TemporalAA.Settings taa = d.m_TaaSettings;
		bool dlss = Dlss.Wanted;
		TemporalAAQuality quality = dlss ? TemporalAAQuality.VeryLow : TemporalAAQuality.High;
		float influence = dlss ? 1f : 0.1f;
		float bias = dlss ? Mathf.Log(Dlss.Scale, 2f) : taa.m_MipBias;
		if (taa.m_Quality == quality && taa.m_FrameInfluence == influence && taa.m_MipBias == bias)
		{
			return;
		}
		taa = UnityEngine.Rendering.Universal.TemporalAA.Settings.Create();
		taa.m_Quality = quality;
		taa.m_FrameInfluence = influence;
		if (dlss)
		{
			taa.m_ContrastAdaptiveSharpening = 0f;
			taa.m_MipBias = bias;
		}
		d.m_TaaSettings = taa;
	}

	// With eye MSAA the URP asset's sample count goes up for every camera: keep the flat (window) camera at one.
	private static void KeepFlatCameraSingleSample(Camera game)
	{
		try
		{
			if (Plugin.EyeMsaa > 1 && game.allowMSAA)
			{
				game.allowMSAA = false;
				flatMsaaOff = game.Pointer;
			}
			else if (Plugin.EyeMsaa <= 1 && flatMsaaOff == game.Pointer)
			{
				game.allowMSAA = true;
				flatMsaaOff = System.IntPtr.Zero;
			}
		}
		catch
		{
		}
	}

	/// <summary>The game applying its graphics settings (preset, post-processing switch, scene change) is when the
	/// game camera's look changes: the eyes copy it then.</summary>
	public static void ApplyPatches(Harmony harmony)
	{
		var after = new HarmonyMethod(typeof(EyeCameras), nameof(GraphicsApplied));
		foreach (string name in new[] { "ApplyGraphicQualitySettings", "set_CurrentGraphicSettingsData", "set_EnablePostProcess", "ChangeScene" })
		{
			try
			{
				harmony.Patch(AccessTools.Method(typeof(GraphicSettings), name), postfix: after);
			}
			catch (System.Exception ex)
			{
				Plugin.L.LogWarning("Graphics settings hook " + name + " not installed: " + ex.Message);
			}
		}
	}

	private static void GraphicsApplied()
	{
		try
		{
			FollowGameCamera(full: false);
		}
		catch
		{
		}
	}
}
