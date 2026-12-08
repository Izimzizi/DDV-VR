using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;

namespace DreamlightVR;

/// <summary>
/// Getting each frame to the headset:
///  - Application.onBeforeRender runs the rig's pose update (VRRig.BeforeRender) right before Unity draws;
///  - at the end of the frame (VrHost's WaitForEndOfFrame loop) both eye pictures are copied, flipped
///    upright for OpenXR, into the output textures (from DLSS's upscaled picture when it made one), the VR UI is laid
///    over them, and XR.Submit hands them to the render thread;
///  - [Camera] MirrorToDesktop shows the left eye in the game window;
///  - the frame limiter: Unity's at the headset's refresh rate ([Camera] UnityFrameLimiter) or none. Set again
///    whenever the game applies its own frame rate or v-sync (SettingScope), and when the setting changes.
/// </summary>
internal static class FrameSubmit
{
	private static UnityAction beforeRender;
	private static int headsetHz;
	private static readonly System.IntPtr[] outPtr = new System.IntPtr[2];

	private static readonly Vector2 FlipScale = new Vector2(1f, -1f);
	private static readonly Vector2 FlipOffset = new Vector2(0f, 1f);

	public static void Init(VRRig rig)
	{
		beforeRender = DelegateSupport.ConvertDelegate<UnityAction>(new System.Action(rig.BeforeRender));
		Application.add_onBeforeRender(beforeRender);
		Plugin.UnityFrameLimiter.SettingChanged += (object s, System.EventArgs e) => ApplyFrameRate();
		GraphicsDeviceType api = SystemInfo.graphicsDeviceType;
		string pipeline = GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : "built-in";
		Plugin.L.LogInfo("Graphics API " + api + ", render pipeline " + pipeline);
		if (api != GraphicsDeviceType.Direct3D11)
		{
			Plugin.L.LogWarning("The OpenXR bridge needs Direct3D 11 (this is " + api + "): start the game with -force-d3d11");
			return;
		}
		// the bridge finds the D3D11 device through any texture of Unity's
		var probe = new RenderTexture(16, 16, 0);
		probe.Create();
		XR.SetD3D11Device(probe.GetNativeTexturePtr());
	}

	/// <summary>Unity's frame limiter at the headset rate, or off; v-sync always off (the headset paces the frames).</summary>
	public static void ApplyFrameRate()
	{
		if (!VRRig.Ready)
		{
			return;
		}
		if (headsetHz == 0)
		{
			float hz = 0f;
			try
			{
				hz = XR.DisplayRefreshRate;
			}
			catch (System.Exception ex)
			{
				Plugin.L.LogWarning("No refresh rate from the headset: " + ex.Message);
			}
			if (hz <= 30f || hz >= 240f)
			{
				return;
			}
			headsetHz = Mathf.RoundToInt(hz);
			Plugin.L.LogInfo("Headset refresh rate " + hz + " Hz");
		}
		int want = Plugin.UnityFrameLimiter.Value ? headsetHz : -1;
		if (QualitySettings.vSyncCount != 0)
		{
			QualitySettings.vSyncCount = 0;
		}
		if (Application.targetFrameRate != want)
		{
			Application.targetFrameRate = want;
			Plugin.L.LogInfo("Frame limiter: " + (want > 0 ? "Unity, " + want + " fps" : "off (the VR runtime paces the frames)"));
		}
	}

	public static void ApplyPatches(Harmony harmony)
	{
		var after = new HarmonyMethod(typeof(FrameSubmit), nameof(GameSetFrameRate));
		foreach (string name in new[] { "ApplyTargetFrameRateSetting", "ApplyVSyncSetting" })
		{
			try
			{
				harmony.Patch(AccessTools.Method(typeof(SettingScope), name), postfix: after);
			}
			catch (System.Exception ex)
			{
				Plugin.L.LogWarning("Frame rate hook " + name + " not installed: " + ex.Message);
			}
		}
	}

	private static void GameSetFrameRate()
	{
		try
		{
			ApplyFrameRate();
		}
		catch
		{
		}
	}

	public static void EndOfFrame(VRRig rig)
	{
		EyeCameras eyes = rig.Eyes;
		if (!VRRig.Ready || eyes?.Drawn(0) == null || eyes.Drawn(1) == null || !rig.PosedThisFrame)
		{
			return;
		}
		RenderTexture l = eyes.Output(0), r = eyes.Output(1);
		try
		{
			long t = PerfDiag.Now;
			for (int eye = 0; eye < 2; eye++)
			{
				RenderTexture up = eyes.Upscaled(eye);
				Graphics.Blit(up != null && Dlss.Upscaled(eye) ? up : eyes.Drawn(eye), eyes.Output(eye), FlipScale, FlipOffset);
			}
			UiPass.Composite(l, r);
			PerfDiag.Named("submit: eye blits", t);
			// The output textures live as long as the game: their native pointers are fetched once (fetching them
			// waits for the render thread) and again only if Unity has let a texture go.
			t = PerfDiag.Now;
			if (outPtr[0] == System.IntPtr.Zero || outPtr[1] == System.IntPtr.Zero || !l.IsCreated() || !r.IsCreated())
			{
				outPtr[0] = l.GetNativeTexturePtr();
				outPtr[1] = r.GetNativeTexturePtr();
			}
			PerfDiag.Named("submit: texture pointers", t);
			t = PerfDiag.Now;
			XR.Submit(outPtr[0], outPtr[1]);
			PerfDiag.Named("submit: QueueFrame + plugin event", t);
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogError("Submitting the frame failed: " + ex.Message);
		}
		if (Plugin.MirrorToDesktop.Value)
		{
			Mirror(eyes);
		}
	}

	// The left eye in the game window: the finished output (flipped back) when the UI or DLSS went into it, else
	// the eye's own picture.
	private static void Mirror(EyeCameras eyes)
	{
		try
		{
			long t = PerfDiag.Now;
			if (UiPass.Active || eyes.Upscaled(0) != null)
			{
				Graphics.Blit(eyes.Output(0), (RenderTexture)null, FlipScale, FlipOffset);
			}
			else
			{
				Graphics.Blit(eyes.Drawn(0), (RenderTexture)null);
			}
			PerfDiag.Named("submit: desktop mirror blit", t);
		}
		catch
		{
		}
	}
}
