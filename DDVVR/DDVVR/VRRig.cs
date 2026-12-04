using System;
using Il2CppInterop.Runtime;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DDVVR;

internal class VRRig
{
	public static VRRig I;

	public static bool Ready;

	public VRBehaviour Host;

	public Transform Root;

	public Transform Holder;

	public Transform Head;

	public Camera LeftEye;

	public Camera RightEye;

	public Transform LeftHand;

	public Transform RightHand;

	public Transform LeftAim;

	public Transform RightAim;

	public float RootYaw;

	private float rootPitch;

	public bool TrackingValid;

	private RenderTexture leftRT;

	private RenderTexture rightRT;

	private RenderTexture leftOut;

	private RenderTexture rightOut;

	// DLSS upscaling ([Camera] AntiAliasing DLSS Quality / Balanced / Performance): the eyes draw into smaller
	// leftRT / rightRT and DLSS writes the full-size picture here; null otherwise
	private RenderTexture leftUp;

	private RenderTexture rightUp;

	public RenderTexture UpscaleTarget(int eye) => (eye == 0) ? leftUp : rightUp;

	// the full-size picture of an eye as it goes to the headset (OpenXR's view size)
	public RenderTexture OutputTexture(int eye) => (eye == 0) ? leftOut : rightOut;

	// Native pointers of the two output textures, fetched once. GetNativeTexturePtr
	// waits for Unity's render thread to catch up, so calling it every frame stalls the main thread until the
	// current frame has been drawn and stops the two threads from overlapping.
	private System.IntPtr leftOutPtr;

	private System.IntPtr rightOutPtr;

	private GraphicsDeviceType deviceType;

	private bool recenterRequested = true;

	// The last re-centre: which way you faced (yaw in the room) and where your head was. Every frame the rig is
	// placed from these, the view's anchor (Game.Anchor) and scale, so zooming keeps the same spot under you.
	private float recYaw;
	private Vector3 recHead;

	// Your real floor in the tracking space (0 with STAGE space; without it, estimated from your eye height), and
	// how far a seated player is lifted to standing eye height. Set by a full re-centre (hold both stick clicks, the
	// settings menu, switching Seated); automatic re-centres (view changes, cutscenes) keep them.
	private bool floorWanted = true;
	private float floorY;
	private float lift;
	private bool lastSeated;

	/// <summary>Your standing eye height above the real floor (metres): [View] YourEyeHeight, 1.60 until measured.</summary>
	public static float UserEyeHeight => Plugin.YourEyeHeight.Value > 0.5f ? Plugin.YourEyeHeight.Value : 1.6f;

	/// <summary>Game metres per real metre right now (1 = life size; the diorama is much bigger).</summary>
	public static float S => I != null && I.Holder != null ? I.Holder.localScale.x : 1f;

	private int lastPoseFrame = -1;

	private float snapCooldown;

	private AudioListener headListener;

	private float nextListenerScan;

	private float nextFpsCheck;

	private int targetFps;

	// [Camera] UnityFrameLimiter: Unity's limiter at the headset rate (as before), or none so that only the OpenXR
	// runtime (xrWaitFrame) paces the frames.
	private int WantedFrameRate => Plugin.UnityFrameLimiter.Value ? targetFps : -1;

	private UnityAction beforeRender;

	private bool hooked;

	private Il2CppSystem.Action<ScriptableRenderContext, List<Camera>> contextHook;

	private readonly float[] p3 = new float[3];

	private readonly float[] q4 = new float[4];

	private readonly float[] p3b = new float[3];

	private readonly float[] q4b = new float[4];

	private readonly float[] proj = new float[16];

	private int eyeFixes;

	private Camera leftOverlay;

	private Camera rightOverlay;

	private int overlayMask;

	public Transform MainAim
	{
		get
		{
			if (!Plugin.LeftHanded.Value)
			{
				return RightAim;
			}
			return LeftAim;
		}
	}

	public Transform OffAim
	{
		get
		{
			if (!Plugin.LeftHanded.Value)
			{
				return LeftAim;
			}
			return RightAim;
		}
	}

	public Transform MainHand
	{
		get
		{
			if (!Plugin.LeftHanded.Value)
			{
				return RightHand;
			}
			return LeftHand;
		}
	}

	public Transform OffHand
	{
		get
		{
			if (!Plugin.LeftHanded.Value)
			{
				return LeftHand;
			}
			return RightHand;
		}
	}

	public float HeadWorldYaw => Head.eulerAngles.y;

	public static event System.Action OnPoseUpdated;

	public static void Create(VRBehaviour host)
	{
		VRRig vRRig = new VRRig
		{
			Host = host
		};
		I = vRRig;
		vRRig.Init();
	}

	private void Init()
	{
		Application.runInBackground = true;
		deviceType = SystemInfo.graphicsDeviceType;
		BuildHierarchy();
		Safe("UI screen", UIPanel.Create);
		try
		{
			beforeRender = DelegateSupport.ConvertDelegate<UnityAction>(new System.Action(OnBeforeRender));
			Application.add_onBeforeRender(beforeRender);
			hooked = true;
			Plugin.L.LogInfo("Hooked Application.onBeforeRender");
		}
		catch (System.Exception ex)
		{
			Plugin.Verbose("Application.onBeforeRender not available: " + ex.Message);
			beforeRender = null;
		}
		if (!hooked)
		{
			try
			{
				contextHook = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, List<Camera>>>((System.Action<ScriptableRenderContext, List<Camera>>)((ScriptableRenderContext ctx, List<Camera> cams) =>
				{
					OnBeforeRender();
				}));
				Il2CppSystem.Action<ScriptableRenderContext, List<Camera>> beginContextRendering = RenderPipelineManager.beginContextRendering;
				RenderPipelineManager.beginContextRendering = ((beginContextRendering == null) ? contextHook : Il2CppSystem.Delegate.Combine(beginContextRendering, contextHook).Cast<Il2CppSystem.Action<ScriptableRenderContext, List<Camera>>>());
				hooked = true;
				Plugin.L.LogInfo("Hooked RenderPipelineManager.beginContextRendering");
			}
			catch (System.Exception ex2)
			{
				Plugin.L.LogError("Could not hook the render event - using LateUpdate instead: " + ex2.Message);
			}
		}
		string text = "built-in";
		try
		{
			RenderPipelineAsset currentRenderPipeline = GraphicsSettings.currentRenderPipeline;
			if (currentRenderPipeline != null)
			{
				text = currentRenderPipeline.name;
			}
		}
		catch
		{
			try
			{
				RenderPipelineAsset defaultRenderPipeline = GraphicsSettings.defaultRenderPipeline;
				if (defaultRenderPipeline != null)
				{
					text = defaultRenderPipeline.name;
				}
			}
			catch
			{
			}
		}
		Plugin.L.LogInfo("Graphics API: " + deviceType.ToString() + ", render pipeline: " + text);
		if (deviceType == GraphicsDeviceType.Direct3D11)
		{
			RenderTexture renderTexture = new RenderTexture(16, 16, 0);
			renderTexture.Create();
			XR.SetD3D11Device(renderTexture.GetNativeTexturePtr());
		}
		else
		{
			Plugin.L.LogWarning("Unsupported graphics API for the OpenXR bridge: " + deviceType.ToString() + " (Direct3D 11 only). Launch the game with -force-d3d11.");
		}
	}

	private static void Safe(string what, System.Action a)
	{
		try
		{
			a();
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogError("Could not create the " + what + ": " + ex);
		}
	}

	public bool TryStartOpenXR(int attempt)
	{
		Plugin.L.LogInfo("Initialising OpenXR (attempt " + attempt + ")...");
		if (XR.Start() && SetupRenderTextures())
		{
			Ready = true;
			Plugin.L.LogInfo("OpenXR ready.");
			ApplyRefreshRate();
			return true;
		}
		Plugin.L.LogWarning("OpenXR not ready - is your headset connected and SteamVR / Oculus / Virtual Desktop running as the OpenXR runtime?");
		return false;
	}

	public void Shutdown()
	{
		if (Ready)
		{
			try
			{
				XR.Cleanup();
			}
			catch
			{
			}
		}
		Ready = false;
	}


	private void ApplyRefreshRate()
	{
		try
		{
			float displayRefreshRate = XR.DisplayRefreshRate;
			if (displayRefreshRate > 30f && displayRefreshRate < 240f)
			{
				targetFps = Mathf.RoundToInt(displayRefreshRate);
				QualitySettings.vSyncCount = 0;
				Application.targetFrameRate = WantedFrameRate;
				Plugin.L.LogInfo("Headset refresh rate " + displayRefreshRate + " Hz");
			}
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Refresh rate query failed: " + ex.Message);
		}
	}

	private void BuildHierarchy()
	{
		Root = new GameObject("VR_Root").transform;
		UnityEngine.Object.DontDestroyOnLoad(Root.gameObject);
		Holder = new GameObject("VR_Holder").transform;
		Holder.SetParent(Root, worldPositionStays: false);
		Head = new GameObject("VR_Head").transform;
		Head.SetParent(Holder, worldPositionStays: false);
		LeftEye = MakeEye("VR_LeftEye", 100f);
		RightEye = MakeEye("VR_RightEye", 101f);
		Vector3 euler = Plugin.ParseVector(Plugin.AimRotationOffset.Value, new Vector3(70f, 0f, 0f));
		LeftHand = new GameObject("VR_LeftHand").transform;
		LeftHand.SetParent(Holder, worldPositionStays: false);
		RightHand = new GameObject("VR_RightHand").transform;
		RightHand.SetParent(Holder, worldPositionStays: false);
		LeftAim = new GameObject("Aim").transform;
		LeftAim.SetParent(LeftHand, worldPositionStays: false);
		LeftAim.localRotation = Quaternion.Euler(euler);
		RightAim = new GameObject("Aim").transform;
		RightAim.SetParent(RightHand, worldPositionStays: false);
		RightAim.localRotation = Quaternion.Euler(euler);
		ControllerMarkers.Create(LeftAim, RightAim);
		TurnVignette.Create(Head);
		if (Plugin.MoveAudioListenerToHead.Value)
		{
			headListener = Head.gameObject.AddComponent<AudioListener>();
			headListener.enabled = false;
		}
	}

	private Camera MakeEye(string name, float depth)
	{
		GameObject gameObject = new GameObject(name);
		gameObject.transform.SetParent(Holder, worldPositionStays: false);
		Camera camera = gameObject.AddComponent<Camera>();
		camera.stereoTargetEye = StereoTargetEyeMask.None;
		camera.depth = depth;
		camera.nearClipPlane = Plugin.NearClip.Value;
		camera.farClipPlane = Plugin.MinFarClip.Value;
		camera.enabled = false;
		try
		{
			UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(camera);
			universalAdditionalCameraData.renderType = CameraRenderType.Base;
			universalAdditionalCameraData.renderPostProcessing = Plugin.PostProcessing.Value;
			universalAdditionalCameraData.antialiasing = Game.EyeAntialiasing(AntialiasingMode.FastApproximateAntialiasing);
			universalAdditionalCameraData.allowXRRendering = false;
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("URP camera data for " + name + ": " + ex.Message);
		}
		return camera;
	}

	private void EnsureEyes()
	{
		if (Ready)
		{
			FixEye(ref LeftEye, "VR_LeftEye", leftRT, 100f);
			FixEye(ref RightEye, "VR_RightEye", rightRT, 101f);
		}
	}

	private void FixEye(ref Camera eye, string name, RenderTexture rt, float depth)
	{
		string text = null;
		if (eye == null)
		{
			eye = MakeEye(name, depth);
			eye.targetTexture = rt;
			eye.enabled = true;
			Game.CopyToEyes(full: true);
			text = "was destroyed - recreated";
		}
		else
		{
			if (!eye.gameObject.activeSelf)
			{
				eye.gameObject.SetActive(value: true);
				text = "was deactivated";
			}
			if (!eye.enabled)
			{
				eye.enabled = true;
				text = "was disabled";
			}
			if (eye.targetTexture == null || eye.targetTexture.Pointer != rt.Pointer)
			{
				eye.targetTexture = rt;
				text = "lost its texture";
			}
		}
		if (text != null && eyeFixes++ < 10)
		{
			Plugin.L.LogWarning(name + " " + text + " by the game - fixed");
		}
	}


	private bool SetupRenderTextures()
	{
		XR.GetViewSize(0, out var width, out var height);
		XR.GetViewSize(1, out var width2, out var height2);
		if (width == 0 || height == 0 || width2 == 0 || height2 == 0)
		{
			Plugin.L.LogError("OpenXR returned an invalid view size.");
			return false;
		}
		leftOut = MakeRT((int)width, (int)height, "VR_LeftOut", 0);
		rightOut = MakeRT((int)width2, (int)height2, "VR_RightOut", 0);
		leftRT = MakeRT(Scaled(leftOut.width), Scaled(leftOut.height), "VR_LeftRT", 24, Plugin.EyeMsaa);
		rightRT = MakeRT(Scaled(rightOut.width), Scaled(rightOut.height), "VR_RightRT", 24, Plugin.EyeMsaa);
		MakeUpscaleTargets();
		LeftEye.targetTexture = leftRT;
		RightEye.targetTexture = rightRT;
		LeftEye.enabled = true;
		RightEye.enabled = true;
		Plugin.L.LogInfo("Eye textures " + width + "x" + height + " / " + width2 + "x" + height2 + ", MSAA " + leftRT.antiAliasing + "x" + (leftUp != null ? (", drawn at " + leftRT.width + "x" + leftRT.height + " for DLSS upscaling") : ""));
		ApplyProjection();
		return true;
	}

	// The eyes' drawing size: smaller for DLSS upscaling (Dlss.Scale), even, at least 64.
	private static int Scaled(int full)
	{
		float k = Dlss.Scale;
		if (k >= 0.999f)
		{
			return full;
		}
		return Mathf.Max(64, Mathf.RoundToInt(full * k / 2f) * 2);
	}

	// full-size textures DLSS upscales into; only while the eyes are drawn smaller
	private void MakeUpscaleTargets()
	{
		bool want = leftRT.width != leftOut.width || leftRT.height != leftOut.height;
		if (want && leftUp == null)
		{
			leftUp = MakeRT(leftOut.width, leftOut.height, "VR_LeftUp", 0);
			rightUp = MakeRT(rightOut.width, rightOut.height, "VR_RightUp", 0);
		}
		else if (!want && leftUp != null)
		{
			FreeRT(leftUp);
			FreeRT(rightUp);
			leftUp = rightUp = null;
		}
	}

	private static void FreeRT(RenderTexture t)
	{
		if (t != null)
		{
			Dlss.Forget(t);
			t.Release();
			UnityEngine.Object.Destroy(t);
		}
	}

	// [Camera] AntiAliasing changed: redraw the eyes into textures with the new MSAA sample count and size. URP
	// takes a camera's sample count from its target texture (once the URP asset's own count is above 1, see
	// RenderFix.Shadows). The end-of-frame blit into leftOut / rightOut resolves the samples (and stretches a
	// smaller picture if DLSS hasn't upscaled it), so the textures handed to OpenXR stay single-sample, full size.
	public void ApplyEyeTextures()
	{
		if (!Ready || leftRT == null || rightRT == null)
		{
			return;
		}
		int msaa = Plugin.EyeMsaa;
		int lw = Scaled(leftOut.width), lh = Scaled(leftOut.height), rw = Scaled(rightOut.width), rh = Scaled(rightOut.height);
		if (leftRT.antiAliasing == msaa && rightRT.antiAliasing == msaa && leftRT.width == lw && leftRT.height == lh && rightRT.width == rw && rightRT.height == rh)
		{
			return;
		}
		RenderTexture oldL = leftRT, oldR = rightRT;
		leftRT = MakeRT(lw, lh, "VR_LeftRT", 24, msaa);
		rightRT = MakeRT(rw, rh, "VR_RightRT", 24, msaa);
		if (LeftEye != null)
		{
			LeftEye.targetTexture = leftRT;
		}
		if (RightEye != null)
		{
			RightEye.targetTexture = rightRT;
		}
		FreeRT(oldL);
		FreeRT(oldR);
		MakeUpscaleTargets();
		Plugin.L.LogInfo("Eye textures " + lw + "x" + lh + " / " + rw + "x" + rh + ", MSAA " + msaa + "x" + (leftUp != null ? (" (DLSS upscales to " + leftOut.width + "x" + leftOut.height + ")") : ""));
	}

	private static RenderTexture MakeRT(int w, int h, string name, int depth, int msaa = 1)
	{
		RenderTextureDescriptor desc = new RenderTextureDescriptor(w, h, RenderTextureFormat.Default, depth);
		desc.graphicsFormat = GraphicsFormat.R8G8B8A8_SRGB;
		desc.sRGB = true;
		desc.useMipMap = false;
		desc.autoGenerateMips = false;
		desc.msaaSamples = msaa;
		RenderTexture renderTexture = new RenderTexture(desc);
		renderTexture.name = name;
		renderTexture.hideFlags = HideFlags.DontSave;
		renderTexture.Create();
		return renderTexture;
	}

	private void ApplyProjection()
	{
		SetProjection(LeftEye, 0);
		SetProjection(RightEye, 1);
	}

	public void SetOverlayMask(int mask)
	{
		if (mask == overlayMask && (mask == 0 || (leftOverlay != null && rightOverlay != null)))
		{
			return;
		}
		overlayMask = mask;
		if (mask != 0)
		{
			if (leftOverlay == null)
			{
				leftOverlay = MakeOverlay(LeftEye, "VR_LeftOverlay");
			}
			if (rightOverlay == null)
			{
				rightOverlay = MakeOverlay(RightEye, "VR_RightOverlay");
			}
		}
		Camera[] array = new Camera[2] { leftOverlay, rightOverlay };
		foreach (Camera camera in array)
		{
			if (camera == null)
			{
				continue;
			}
			camera.cullingMask = mask;
			camera.enabled = mask != 0;
			try
			{
				if (Game.OverlayRenderer >= 0)
				{
					Util.UData(camera).SetRenderer(Game.OverlayRenderer);
				}
			}
			catch
			{
			}
		}
		Plugin.L.LogInfo("VR overlay eyes draw mask 0x" + mask.ToString("X8") + " (renderer " + Game.OverlayRenderer + ")");
	}

	private Camera MakeOverlay(Camera eye, string name)
	{
		if (eye == null)
		{
			return null;
		}
		try
		{
			GameObject gameObject = new GameObject(name);
			gameObject.transform.SetParent(eye.transform, worldPositionStays: false);
			Camera camera = gameObject.AddComponent<Camera>();
			camera.stereoTargetEye = StereoTargetEyeMask.None;
			camera.nearClipPlane = 0.01f;
			camera.farClipPlane = 50f;
			UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(camera);
			universalAdditionalCameraData.renderType = CameraRenderType.Overlay;
			universalAdditionalCameraData.renderPostProcessing = false;
			universalAdditionalCameraData.allowXRRendering = false;
			List<Camera> cameraStack = Util.UData(eye).cameraStack;
			if (cameraStack != null && !cameraStack.Contains(camera))
			{
				cameraStack.Add(camera);
			}
			return camera;
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Overlay eye failed: " + ex.Message);
			return null;
		}
	}

	private void SetProjection(Camera cam, int eye)
	{
		if (cam == null || cam.targetTexture == null)
		{
			return;
		}
		XR.GetProjectionMatrix(eye, proj, cam.nearClipPlane, cam.farClipPlane);
		Matrix4x4 projectionMatrix = default;
		for (int i = 0; i < 16; i++)
		{
			projectionMatrix[i] = proj[i];
		}
		cam.projectionMatrix = projectionMatrix;
		UiPass.Follow(cam, eye);
		Camera camera = ((eye == 0) ? leftOverlay : rightOverlay);
		if (camera != null && camera.enabled)
		{
			XR.GetProjectionMatrix(eye, proj, camera.nearClipPlane, camera.farClipPlane);
			Matrix4x4 projectionMatrix2 = default;
			for (int j = 0; j < 16; j++)
			{
				projectionMatrix2[j] = proj[j];
			}
			camera.projectionMatrix = projectionMatrix2;
		}
	}

	public void Update()
	{
		Plugin.CheckConfigReload();
		Dlss.Tick();
		Quaternion localRotation = Quaternion.Euler(Plugin.Vec(Plugin.AimRotationOffset.Value));
		LeftAim.localRotation = localRotation;
		RightAim.localRotation = localRotation;
		{ long t0 = PerfDiag.Now; Game.Tick(); PerfDiag.Add(PerfDiag.GameTick, t0); }
		{ long t0 = PerfDiag.Now; GameControls.Tick(); PerfDiag.Add(PerfDiag.RewiredBridge, t0); }
		if (Ready)
		{
			{ long t0 = PerfDiag.Now; MenuFallback.Tick(); PerfDiag.Add(PerfDiag.MenuFallback, t0); }
		}
		{ long t0 = PerfDiag.Now; UIPanel.Tick(); PerfDiag.Add(PerfDiag.UIPanelTick, t0); }
		HandleTurning();
		Diorama.Tick(this);
		TurnVignette.Update();
		// both stick clicks: SettingsMenu (click = menu, hold = re-centre)
		EnsureEyes();
		if (headListener != null && Ready && Time.unscaledTime > nextListenerScan)
		{
			nextListenerScan = Time.unscaledTime + 0.5f;
			foreach (AudioListener item in UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
			{
				if (item.Pointer != headListener.Pointer && item.enabled)
				{
					item.enabled = false;
				}
			}
			headListener.enabled = true;
		}
		if (Ready && targetFps > 0 && Time.unscaledTime > nextFpsCheck)
		{
			nextFpsCheck = Time.unscaledTime + 2f;
			if (Application.targetFrameRate != WantedFrameRate)
			{
				Application.targetFrameRate = WantedFrameRate;
				Plugin.L.LogInfo("Frame limiter: " + (Plugin.UnityFrameLimiter.Value ? ("Unity, " + targetFps + " fps") : "off (the VR runtime paces the frames)"));
			}
			if (QualitySettings.vSyncCount != 0)
			{
				QualitySettings.vSyncCount = 0;
			}
		}
		ControllerMarkers.Update(Ready && TrackingValid && !CharacterHands.On);
	}

	public void LateUpdate()
	{
		EnsureEyes();
		if (!hooked)
		{
			OnBeforeRender();
		}
	}

	private static void SetActive(GameObject go, bool on)
	{
		if (go != null && go.activeSelf != on)
		{
			go.SetActive(on);
		}
	}

	/// <summary>Re-centre the view on where you face. full: also takes the floor / seated height again and puts the
	/// diorama back to the character at the starting size (what the player asks for).</summary>
	public void RequestRecenter(bool full = false)
	{
		recenterRequested = true;
		floorWanted |= full;
		if (full)
		{
			Diorama.Reset();
		}
	}

	/// <summary>The last "Measure your height" result, shown next to it in the settings menu.</summary>
	public static string MeasureResult = "";

	/// <summary>Stand up straight and look ahead: your eye height above the floor is stored ([View] YourEyeHeight).
	/// Needs the room's floor (STAGE space), and Seated off: measured sitting it would store the seated height.</summary>
	public void MeasureHeight()
	{
		float h = Head.localPosition.y;
		if (!TrackingValid || !XR.HasFloor)
		{
			MeasureResult = XR.HasFloor ? "No tracking" : "No floor from the VR runtime: type it below";
		}
		else if (Plugin.Seated.Value)
		{
			MeasureResult = "Switch Seated off and stand up first (or type it below)";
		}
		else if (h < 1.3f || h > 2.2f)
		{
			MeasureResult = h.ToString("F2") + " m: not a standing eye height, stand up straight";
		}
		else
		{
			Plugin.YourEyeHeight.Value = (float)System.Math.Round(h, 2);
			RequestRecenter(full: true);
			MeasureResult = "Measured " + h.ToString("F2") + " m";
		}
		Plugin.L.LogInfo("Height: " + MeasureResult);
	}

	private void HandleTurning()
	{
		if (!Ready || Game.MenuContext || !Game.Driving || !Game.FirstPerson || Plugin.RightStickInGameplay.Value || Controls.Held(Hand.Off, Btn.Grip))
		{
			return;
		}
		float x = Controls.Stick(Hand.Main).x;
		if (Plugin.SnapTurn.Value)
		{
			snapCooldown -= Time.unscaledDeltaTime;
			if (Mathf.Abs(x) < 0.3f)
			{
				snapCooldown = 0f;
			}
			else if (Mathf.Abs(x) > 0.7f && snapCooldown <= 0f)
			{
				float num = Mathf.Sign(x) * Plugin.SnapTurnAngle.Value;
				RootYaw += num;
				snapCooldown = 10f;
				TurnVignette.Snap();
			}
		}
		else if (Mathf.Abs(x) > 0.1f)
		{
			RootYaw += x * Plugin.SmoothTurnSpeed.Value * Time.unscaledDeltaTime;
			TurnVignette.Turning();
		}
	}

	private void OnBeforeRender()
	{
		if (Time.frameCount == lastPoseFrame)
		{
			return;
		}
		lastPoseFrame = Time.frameCount;
		long tPose = PerfDiag.Now;
		try
		{
			{ long tq = PerfDiag.Now; Game.BeforeRender(); PerfDiag.Named("pose: Game.BeforeRender", tq); }
			if (!Ready)
			{
				return;
			}
			{ long tq = PerfDiag.Now; UpdatePoses(); PerfDiag.Named("pose: UpdatePoses (incl. xrWaitFrame)", tq); }
			{ long tq = PerfDiag.Now; Game.ApplyAim(this); PerfDiag.Named("pose: ApplyAim", tq); }
			try
			{
				if (PerfDiag.On && OnPoseUpdated != null)
				{
					foreach (System.Delegate d in OnPoseUpdated.GetInvocationList())
					{
						long tq = PerfDiag.Now;
						((System.Action)d)();
						PerfDiag.Named("pose: " + d.Method.DeclaringType?.Name + "." + d.Method.Name, tq);
					}
				}
				else
				{
					OnPoseUpdated?.Invoke();
				}
			}
			catch (System.Exception ex)
			{
				Plugin.L.LogError("Pose update handler failed: " + ex);
			}
			try
			{
				{ long tq = PerfDiag.Now; Pointer.Update(); PerfDiag.Named("pose: Pointer", tq); }
			}
			catch (System.Exception ex2)
			{
				Plugin.L.LogError("Pointer failed: " + ex2.Message);
			}
		}
		catch (System.Exception ex4)
		{
			Plugin.L.LogError("Before-render update failed: " + ex4);
		}
		PerfDiag.Add(PerfDiag.BeforeRender, tPose);
	}

	public void EndOfFrame()
	{
		if (!Ready || leftRT == null || rightRT == null || Time.frameCount != lastPoseFrame)
		{
			return;
		}
		try
		{
			long tq = PerfDiag.Now;
			Graphics.Blit((leftUp != null && Dlss.Upscaled(0)) ? leftUp : leftRT, leftOut, new Vector2(1f, -1f), new Vector2(0f, 1f));
			Graphics.Blit((rightUp != null && Dlss.Upscaled(1)) ? rightUp : rightRT, rightOut, new Vector2(1f, -1f), new Vector2(0f, 1f));
			UiPass.Composite(leftOut, rightOut);
			PerfDiag.Named("submit: eye blits", tq);
			tq = PerfDiag.Now;
			// the output textures are made once at startup (AA / DLSS changes don't touch them): their pointers are
			// fetched once, and again only if Unity has let a texture go
			if (leftOutPtr == System.IntPtr.Zero || rightOutPtr == System.IntPtr.Zero || !leftOut.IsCreated() || !rightOut.IsCreated())
			{
				leftOutPtr = leftOut.GetNativeTexturePtr();
				rightOutPtr = rightOut.GetNativeTexturePtr();
			}
			System.IntPtr lp = leftOutPtr, rp = rightOutPtr;
			PerfDiag.Named("submit: texture pointers", tq);
			tq = PerfDiag.Now;
			XR.Submit(lp, rp);
			PerfDiag.Named("submit: QueueFrame + plugin event", tq);
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogError("Frame submit failed: " + ex.Message);
		}
		if (!Plugin.MirrorToDesktop.Value)
		{
			return;
		}
		try
		{
			long tm = PerfDiag.Now;
			if (UiPass.Active || leftUp != null)
			{
				Graphics.Blit(leftOut, (RenderTexture)null, new Vector2(1f, -1f), new Vector2(0f, 1f));
			}
			else
			{
				Graphics.Blit((Texture)leftRT, (RenderTexture)null);
			}
			PerfDiag.Named("submit: desktop mirror blit", tm);
		}
		catch
		{
		}
	}

	private void UpdatePoses()
	{
		// exact XrTime of the frame (ns); eyes and hands are located at it and the frame is submitted with it
		XR.WaitFrame();
		long lastPredictedDisplayTime = XR.DisplayTime;
		TrackingValid = lastPredictedDisplayTime > 0;
		if (TrackingValid)
		{
			XR.GetEyePose(0, p3, q4);
			XR.GetEyePose(1, p3b, q4b);
			LeftEye.transform.localPosition = ToPos(p3);
			LeftEye.transform.localRotation = ToRot(q4);
			RightEye.transform.localPosition = ToPos(p3b);
			RightEye.transform.localRotation = ToRot(q4b);
			Head.localPosition = (LeftEye.transform.localPosition + RightEye.transform.localPosition) * 0.5f;
			Head.localRotation = Quaternion.Slerp(LeftEye.transform.localRotation, RightEye.transform.localRotation, 0.5f);
			XR.GetHandPose(0, p3, q4, lastPredictedDisplayTime);
			LeftHand.localPosition = ToPos(p3);
			LeftHand.localRotation = ToRot(q4);
			XR.GetHandPose(1, p3, q4, lastPredictedDisplayTime);
			RightHand.localPosition = ToPos(p3);
			RightHand.localRotation = ToRot(q4);
		}
		Game.GetAnchor(this, out var pos, out var yaw, out var followYaw, out var pitch);
		if (followYaw)
		{
			RootYaw = yaw;
		}
		rootPitch = Mathf.Lerp(rootPitch, pitch, 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
		if (Mathf.Abs(rootPitch) < 0.01f && pitch == 0f)
		{
			rootPitch = 0f;
		}
		Root.SetPositionAndRotation(pos, Quaternion.Euler(0f, RootYaw, 0f) * Quaternion.Euler(rootPitch, 0f, 0f));
		if (recenterRequested && TrackingValid)
		{
			recenterRequested = false;
			recHead = Head.localPosition;
			recYaw = Head.localRotation.eulerAngles.y;
			if (floorWanted)
			{
				floorWanted = false;
				TakeFloor();
			}
			Plugin.L.LogInfo("Recentered (yaw " + recYaw.ToString("F1") + ")");
		}
		if (Plugin.Seated.Value != lastSeated)
		{
			lastSeated = Plugin.Seated.Value;
			RequestRecenter(full: true);
		}
		PlaceHolder();
		float num = Mathf.Clamp(Plugin.NearClip.Value, 0.005f, 1f) * S;
		if (LeftEye.nearClipPlane != num)
		{
			LeftEye.nearClipPlane = num;
			RightEye.nearClipPlane = num;
		}
		ApplyProjection();
	}

	// The real floor and, seated, how far you are lifted (your head now to your standing eye height).
	private void TakeFloor()
	{
		float head = Head.localPosition.y;
		if (XR.HasFloor)
		{
			floorY = 0f;
			lift = Plugin.Seated.Value ? Mathf.Max(0f, UserEyeHeight - head) : 0f;
		}
		else
		{
			// no floor from the runtime: your head now is taken as your eye height (standing, or lifted to it seated)
			floorY = head - UserEyeHeight;
			lift = 0f;
		}
		Plugin.L.LogInfo("Floor: " + (XR.HasFloor ? "the room's" : "estimated") + ", your eye height " + UserEyeHeight.ToString("F2") + " m" + (lift > 0f ? ", seated: lifted " + lift.ToString("F2") + " m" : ""));
	}

	// The point of the room that lands on the anchor (Game.Anchor):
	//  - Feet (first person): your floor on the character's feet; the world scaled so your eyes are its eyes;
	//  - Eyes (the game's camera, the title screen room, build mode): your eye height on that camera, life size;
	//  - Table (diorama): the table in front of you, TableTop above your real floor.
	private void PlaceHolder()
	{
		float s = Game.AnchorScale;
		if (Mathf.Abs(Holder.localScale.x - s) > 0.0001f)
		{
			Holder.localScale = new Vector3(s, s, s);
		}
		Quaternion q = Quaternion.Euler(0f, -recYaw, 0f);
		Vector3 t = new Vector3(recHead.x, floorY - lift, recHead.z);
		switch (Game.Anchor)
		{
		case Game.AnchorPoint.Eyes:
			t.y += UserEyeHeight;
			break;
		case Game.AnchorPoint.Table:
			t += Quaternion.Euler(0f, recYaw, 0f) * Vector3.forward * Plugin.DioramaTableDistance.Value;
			t.y = floorY + Plugin.DioramaTableTop.Value;
			break;
		}
		Holder.localRotation = q;
		Holder.localPosition = -(q * t) * s;
	}

	private static Vector3 ToPos(float[] p)
	{
		return new Vector3(p[0], p[1], 0f - p[2]);
	}

	private static Quaternion ToRot(float[] q)
	{
		return new Quaternion(0f - q[0], 0f - q[1], q[2], q[3]);
	}
}
