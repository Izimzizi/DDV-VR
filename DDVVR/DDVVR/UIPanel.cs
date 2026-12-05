using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Logging;
using Il2CppInterop.Runtime;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace DDVVR;

internal static class UIPanel
{
	public const int PanelLayer = 0;

	public static Camera UICamera;

	private static readonly Vector3 UICamPosition = new Vector3(0f, -5000f, 0f);

	private static RenderTexture rt;

	private static Transform panel;

	private static Material mat;

	private static float nextScan;

	private static float curYaw;

	private static float targetYaw;

	private static bool placed;

	private static int width;

	private static int height;

	private static readonly HashSet<System.IntPtr> converted = new HashSet<System.IntPtr>();

	private static Il2CppSystem.Action<ScriptableRenderContext, Camera> beginCam;

	private static Il2CppSystem.Action<ScriptableRenderContext, Camera> endCam;

	private static readonly System.Collections.Generic.List<ScriptableRendererFeature> pausedFeatures = new System.Collections.Generic.List<ScriptableRendererFeature>();

	private static bool uiRendering;

	public static readonly HashSet<System.IntPtr> PlainCams = new HashSet<System.IntPtr>();

	private static float nextProbe = 20f;

	private static int probes;

	private static Texture2D probeTex;

	public static Camera ScreenCam;

	private static Camera stackedOn;

	private static readonly HashSet<System.IntPtr> overlayCams = new HashSet<System.IntPtr>();

	private static bool stackWarned;

	private static readonly System.Collections.Generic.Dictionary<System.IntPtr, Camera> screenCams = new System.Collections.Generic.Dictionary<System.IntPtr, Camera>();

	private static readonly HashSet<System.IntPtr> screenLogged = new HashSet<System.IntPtr>();

	private static readonly System.Collections.Generic.Dictionary<System.IntPtr, CameraClearFlags> origClear = new System.Collections.Generic.Dictionary<System.IntPtr, CameraClearFlags>();

	private static readonly System.Collections.Generic.Dictionary<System.IntPtr, long> camStart = new System.Collections.Generic.Dictionary<System.IntPtr, long>();

	private static readonly System.Collections.Generic.Dictionary<System.IntPtr, string> camNames = new System.Collections.Generic.Dictionary<System.IntPtr, string>();

	private static readonly HashSet<System.IntPtr> seen = new HashSet<System.IntPtr>();

	public static int Width => width;

	public static int Height => height;

	public static bool Raycast(Vector3 origin, Vector3 dir, out float dist, out Vector2 uv)
	{
		dist = 0f;
		uv = Vector2.zero;
		if (panel == null || !panel.gameObject.activeInHierarchy)
		{
			return false;
		}
		Vector3 forward = panel.forward;
		float num = Vector3.Dot(dir, forward);
		if (Mathf.Abs(num) < 1E-05f)
		{
			return false;
		}
		float num2 = Vector3.Dot(panel.position - origin, forward) / num;
		if (num2 <= 0f)
		{
			return false;
		}
		Vector3 vector = panel.InverseTransformPoint(origin + dir * num2);
		if (vector.x < -0.5f || vector.x > 0.5f || vector.y < -0.5f || vector.y > 0.5f)
		{
			return false;
		}
		dist = num2;
		uv = new Vector2(vector.x + 0.5f, vector.y + 0.5f);
		return true;
	}

	// The game sizes and places parts of its menus by the window size (e.g. UiRoot.GetScaleDifference =
	// Screen size / reference resolution, used by list scrolling and focus navigation). The canvases draw
	// into our texture, so a texture with a different size than the window puts those parts off centre or
	// cuts them off. By default the texture follows the window size.
	private static void WantedSize(out int w, out int h)
	{
		if (Plugin.UIMatchGameResolution.Value)
		{
			w = Screen.width;
			h = Screen.height;
			if (w >= 320 && h >= 240)
			{
				w = Mathf.Min(w, 4096);
				h = Mathf.Min(h, 4096);
				return;
			}
		}
		w = Mathf.Clamp(Plugin.UIResolutionX.Value, 320, 4096);
		h = Mathf.Clamp(Plugin.UIResolutionY.Value, 240, 4096);
	}

	private static void MakeTexture()
	{
		WantedSize(out width, out height);
		rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
		rt.name = "VR_UI_RT";
		rt.hideFlags = HideFlags.DontSave;
		rt.Create();
		Plugin.L.LogInfo("VR screen texture " + width + "x" + height + " (game window " + Screen.width + "x" + Screen.height + ")");
	}

	private static void ResizeIfNeeded()
	{
		WantedSize(out var w, out var h);
		if (w == width && h == height)
		{
			return;
		}
		RenderTexture old = rt;
		MakeTexture();
		if (mat != null)
		{
			mat.mainTexture = rt;
		}
		try
		{
			if (UICamera != null && UICamera.targetTexture != null && UICamera.targetTexture.Pointer == old.Pointer)
			{
				UICamera.targetTexture = rt;
			}
			foreach (System.Collections.Generic.KeyValuePair<System.IntPtr, Camera> screenCam in screenCams)
			{
				Camera value = screenCam.Value;
				if (value != null && !value.WasCollected && value.targetTexture != null && value.targetTexture.Pointer == old.Pointer)
				{
					value.targetTexture = rt;
				}
			}
		}
		catch
		{
		}
		old.Release();
		UnityEngine.Object.Destroy(old);
	}

	public static void Create()
	{
		MakeTexture();
		CreateCamera();
		UICamera.enabled = false;
		GameObject gameObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
		UnityEngine.Object.Destroy(gameObject.GetComponent<Collider>());
		gameObject.name = "VR_UIPanel";
		gameObject.layer = UiPass.Layer;
		UnityEngine.Object.DontDestroyOnLoad(gameObject);
		panel = gameObject.transform;
		mat = new Material(Canvas.GetDefaultCanvasMaterial());
		mat.mainTexture = rt;
		mat.renderQueue = 4000;
		mat.SetInt("unity_GUIZTestMode", 8);
		mat.SetInt("_ZTest", 8);
		MeshRenderer component = gameObject.GetComponent<MeshRenderer>();
		component.sharedMaterial = mat;
		component.shadowCastingMode = ShadowCastingMode.Off;
		component.receiveShadows = false;
		gameObject.SetActive(value: false);
		VRRig.OnPoseUpdated += UpdatePose;
		HookCameraEvents();
	}

	private static void HookCameraEvents()
	{
		try
		{
			beginCam = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>((System.Action<ScriptableRenderContext, Camera>)((ScriptableRenderContext ctx, Camera cam) =>
			{
				long tq = PerfDiag.Now;
				if (PerfDiag.On && cam != null)
				{
					camStart[cam.Pointer] = tq;
				}
				OnBeginCamera(cam);
				PerfDiag.Named("render: UI screen begin camera", tq);
			}));
			endCam = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>((System.Action<ScriptableRenderContext, Camera>)((ScriptableRenderContext ctx, Camera cam) =>
			{
				long tq = PerfDiag.Now;
				if (PerfDiag.On && cam != null && camStart.TryGetValue(cam.Pointer, out var t0))
				{
					if (!camNames.TryGetValue(cam.Pointer, out var nm))
					{
						nm = "camera (CPU, begin to end): " + cam.name;
						camNames[cam.Pointer] = nm;
					}
					PerfDiag.Named(nm, t0);
				}
				OnEndCamera(cam);
				PerfDiag.Named("render: UI screen end camera", tq);
			}));
			Il2CppSystem.Action<ScriptableRenderContext, Camera> beginCameraRendering = RenderPipelineManager.beginCameraRendering;
			RenderPipelineManager.beginCameraRendering = ((beginCameraRendering == null) ? beginCam : Il2CppSystem.Delegate.Combine(beginCameraRendering, beginCam).Cast<Il2CppSystem.Action<ScriptableRenderContext, Camera>>());
			Il2CppSystem.Action<ScriptableRenderContext, Camera> endCameraRendering = RenderPipelineManager.endCameraRendering;
			RenderPipelineManager.endCameraRendering = ((endCameraRendering == null) ? endCam : Il2CppSystem.Delegate.Combine(endCameraRendering, endCam).Cast<Il2CppSystem.Action<ScriptableRenderContext, Camera>>());
			Plugin.L.LogInfo("UI camera: game render effects are skipped for the VR screen");
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Could not hook camera rendering (UI effects stay on): " + ex.Message);
		}
	}

	private static bool IsUICam(Camera cam)
	{
		if (cam == null || UICamera == null)
		{
			return false;
		}
		if (cam.Pointer == UICamera.Pointer || PlainCams.Contains(cam.Pointer))
		{
			return true;
		}
		if (ScreenCam != null && cam.Pointer == ScreenCam.Pointer)
		{
			return overlayCams.Contains(cam.Pointer);
		}
		return MenuTheater.IsEye(cam);
	}

	private static void OnBeginCamera(Camera cam)
	{
		try
		{
			if (!Plugin.UIPlainRender.Value || !IsUICam(cam))
			{
				return;
			}
			if (uiRendering)
			{
				RestoreFeatures();
			}
			uiRendering = true;
			foreach (ScriptableRendererFeature feature in RenderFix.Features)
			{
				if (!(feature == null) && !feature.WasCollected && feature.isActive)
				{
					feature.SetActive(active: false);
					pausedFeatures.Add(feature);
				}
			}
		}
		catch
		{
		}
	}

	private static void OnEndCamera(Camera cam)
	{
		try
		{
			if (uiRendering && IsUICam(cam))
			{
				RestoreFeatures();
			}
		}
		catch
		{
		}
	}

	private static void RestoreFeatures()
	{
		foreach (ScriptableRendererFeature pausedFeature in pausedFeatures)
		{
			try
			{
				if (pausedFeature != null && !pausedFeature.WasCollected)
				{
					pausedFeature.SetActive(active: true);
				}
			}
			catch
			{
			}
		}
		pausedFeatures.Clear();
		uiRendering = false;
	}

	private static void Probe()
	{
		if (probes >= 6 || Time.unscaledTime < nextProbe || ScreenCam != null)
		{
			return;
		}
		nextProbe = Time.unscaledTime + 30f;
		probes++;
		try
		{
			if (probeTex == null)
			{
				probeTex = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false);
			}
			RenderTexture active = RenderTexture.active;
			RenderTexture.active = rt;
			probeTex.ReadPixels(new Rect((float)width * 0.5f, (float)height * 0.5f, 1f, 1f), 0, 0, recalculateMipMaps: false);
			RenderTexture.active = active;
			Color pixel = probeTex.GetPixel(0, 0);
			ManualLogSource l = Plugin.L;
			string[] array = new string[5] { "VR screen centre pixel: ", null, null, null, null };
			Color color = pixel;
			array[1] = color.ToString();
			array[2] = ((pixel.a > 0.5f) ? "  (opaque!)" : " (see-through)");
			array[3] = ", menu ";
			array[4] = Game.MenuContext.ToString();
			l.LogInfo(string.Concat(array));
			if (pixel.a > 0.5f)
			{
				LogBlockers();
			}
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Screen probe: " + ex.Message);
			probes = 99;
		}
	}

	private static void LogBlockers()
	{
		StringBuilder stringBuilder = new StringBuilder("Big UI graphics on the VR screen:");
		int num = 0;
		foreach (Graphic item in UnityEngine.Object.FindObjectsByType<Graphic>(FindObjectsSortMode.None))
		{
			try
			{
				if (item == null || !item.isActiveAndEnabled || item.canvas == null)
				{
					continue;
				}
				Canvas rootCanvas = item.canvas.rootCanvas;
				if (rootCanvas == null || rootCanvas.worldCamera == null || rootCanvas.worldCamera.Pointer != UICamera.Pointer)
				{
					continue;
				}
				Rect rect = item.rectTransform.rect;
				Rect rect2 = rootCanvas.GetComponent<RectTransform>().rect;
				float num2 = item.rectTransform.lossyScale.x / Mathf.Max(1E-06f, rootCanvas.transform.lossyScale.x);
				float num3 = rect.width * rect.height * num2 * num2 / Mathf.Max(1f, rect2.width * rect2.height);
				if (!(num3 < 0.6f) && !(item.color.a < 0.05f))
				{
					stringBuilder.Append("\n  ").Append(Util.Path(item.transform)).Append(" [")
						.Append(item.GetIl2CppType().Name)
						.Append(", cover ")
						.Append(num3.ToString("F2"))
						.Append(", colour ")
						.Append(item.color)
						.Append(", material ")
						.Append((item.material != null) ? (item.material.name + "/" + item.material.shader.name) : "-")
						.Append(']');
					if (++num > 40)
					{
						break;
					}
				}
			}
			catch
			{
			}
		}
		Plugin.L.LogInfo(stringBuilder.ToString());
	}

	private static void CreateCamera()
	{
		GameObject gameObject = new GameObject("VR_UICamera");
		UnityEngine.Object.DontDestroyOnLoad(gameObject);
		gameObject.transform.position = UICamPosition;
		UICamera = gameObject.AddComponent<Camera>();
		UICamera.clearFlags = CameraClearFlags.Color;
		UICamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
		UICamera.cullingMask = 32;
		UICamera.nearClipPlane = 0.01f;
		UICamera.farClipPlane = 10f;
		UICamera.depth = -50f;
		UICamera.targetTexture = rt;
		UICamera.stereoTargetEye = StereoTargetEyeMask.None;
		UICamera.allowHDR = false;
		UICamera.allowMSAA = false;
		UICamera.useOcclusionCulling = false;
		try
		{
			UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(UICamera);
			universalAdditionalCameraData.renderType = CameraRenderType.Base;
			universalAdditionalCameraData.renderPostProcessing = false;
			universalAdditionalCameraData.antialiasing = AntialiasingMode.None;
			universalAdditionalCameraData.renderShadows = false;
			universalAdditionalCameraData.requiresDepthTexture = false;
			universalAdditionalCameraData.requiresColorTexture = false;
			universalAdditionalCameraData.allowXRRendering = false;
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("UI camera URP settings: " + ex.Message);
		}
	}

	public static void Tick()
	{
		if (VRRig.Ready && !(rt == null))
		{
			if (UICamera == null)
			{
				Plugin.L.LogWarning("VR UI camera was destroyed by the game - recreated");
				CreateCamera();
				converted.Clear();
				nextScan = 0f;
			}
			if (!UICamera.gameObject.activeSelf)
			{
				UICamera.gameObject.SetActive(value: true);
			}
			if (!UICamera.enabled)
			{
				UICamera.enabled = true;
			}
			ResizeIfNeeded();
			if (!rt.IsCreated())
			{
				rt.Create();
			}
			UpdateScreenCamera();
			if (ScreenCam == null && (UICamera.targetTexture == null || UICamera.targetTexture.Pointer != rt.Pointer))
			{
				UICamera.targetTexture = rt;
			}
			if (UICamera.clearFlags != CameraClearFlags.Color)
			{
				UICamera.clearFlags = CameraClearFlags.Color;
			}
			if (UICamera.backgroundColor.a != 0f)
			{
				UICamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
			}
			if (!panel.gameObject.activeSelf)
			{
				panel.gameObject.SetActive(value: true);
			}
			if (Time.unscaledTime > nextScan)
			{
				nextScan = Time.unscaledTime + 0.25f;
				ScanCanvases();
			}
			Probe();
		}
	}

	public static bool IsScreenCamera(Camera c)
	{
		if (c == null)
		{
			return false;
		}
		if (screenCams.ContainsKey(c.Pointer))
		{
			return true;
		}
		if (Game.IsMenuCam(c) && c.targetTexture == null)
		{
			screenCams[c.Pointer] = c;
			return true;
		}
		try
		{
			if ((c.clearFlags == CameraClearFlags.Depth || c.clearFlags == CameraClearFlags.Nothing) && c.targetTexture == null && c.cameraType == CameraType.Game && !c.name.StartsWith("VR_") && !FlatCamera.IsFlat(c) && (Game.MainCam == null || (c.Pointer != Game.MainCam.Pointer && !c.transform.IsChildOf(Game.MainCam.transform))))
			{
				screenCams[c.Pointer] = c;
				overlayCams.Add(c.Pointer);
				return true;
			}
		}
		catch
		{
		}
		return false;
	}

	private static void ReleaseGameCameras()
	{
		Camera mainCam = Game.MainCam;
		if (mainCam == null)
		{
			return;
		}
		System.Collections.Generic.List<System.IntPtr> list = null;
		foreach (System.Collections.Generic.KeyValuePair<System.IntPtr, Camera> screenCam in screenCams)
		{
			Camera value = screenCam.Value;
			if (value == null || value.WasCollected)
			{
				(list ?? (list = new System.Collections.Generic.List<System.IntPtr>())).Add(screenCam.Key);
			}
			else
			{
				if (!value.transform.IsChildOf(mainCam.transform) && !(value.Pointer == mainCam.Pointer))
				{
					continue;
				}
				(list ?? (list = new System.Collections.Generic.List<System.IntPtr>())).Add(screenCam.Key);
				try
				{
					if (value.targetTexture != null && value.targetTexture.Pointer == rt.Pointer)
					{
						value.targetTexture = null;
					}
					if (origClear.TryGetValue(value.Pointer, out var value2))
					{
						value.clearFlags = value2;
						origClear.Remove(value.Pointer);
					}
					UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(value);
					if (universalAdditionalCameraData.renderType != CameraRenderType.Overlay)
					{
						universalAdditionalCameraData.renderType = CameraRenderType.Overlay;
					}
					try
					{
						Il2CppSystem.Collections.Generic.List<Camera> cameraStack = universalAdditionalCameraData.cameraStack;
						if (cameraStack != null && cameraStack.Contains(UICamera))
						{
							cameraStack.Remove(UICamera);
						}
					}
					catch
					{
					}
					Il2CppSystem.Collections.Generic.List<Camera> cameraStack2 = Util.UData(mainCam).cameraStack;
					if (cameraStack2 != null && !cameraStack2.Contains(value))
					{
						cameraStack2.Add(value);
					}
					Plugin.L.LogInfo("Camera " + Util.Path(value.transform) + " belongs to the player's view - given back (overlay of the game camera)");
				}
				catch (System.Exception ex)
				{
					Plugin.L.LogWarning("Could not give back camera " + value.name + ": " + ex.Message);
				}
				if (stackedOn != null && stackedOn.Pointer == value.Pointer)
				{
					stackedOn = null;
				}
			}
		}
		if (list == null)
		{
			return;
		}
		foreach (System.IntPtr item in list)
		{
			screenCams.Remove(item);
			overlayCams.Remove(item);
		}
	}

	private static void UpdateScreenCamera()
	{
		ReleaseGameCameras();
		Camera camera = null;
		foreach (System.Collections.Generic.KeyValuePair<System.IntPtr, Camera> screenCam in screenCams)
		{
			Camera value = screenCam.Value;
			if (!(value == null) && !value.WasCollected && value.enabled && value.gameObject.activeInHierarchy)
			{
				camera = value;
				break;
			}
		}
		if (camera == null)
		{
			try
			{
				foreach (Camera allCamera in Camera.allCameras)
				{
					if (allCamera != null && allCamera.Pointer != UICamera.Pointer && IsScreenCamera(allCamera))
					{
						camera = allCamera;
						break;
					}
				}
			}
			catch
			{
			}
		}
		try
		{
			UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(UICamera);
			if (stackedOn != null && (camera == null || stackedOn.Pointer != camera.Pointer))
			{
				try
				{
					if (!stackedOn.WasCollected)
					{
						Util.UData(stackedOn).cameraStack?.Remove(UICamera);
					}
				}
				catch
				{
				}
				stackedOn = null;
			}
			if (camera == null)
			{
				if (universalAdditionalCameraData.renderType != CameraRenderType.Base)
				{
					universalAdditionalCameraData.renderType = CameraRenderType.Base;
				}
			}
			else
			{
				if (universalAdditionalCameraData.renderType != CameraRenderType.Overlay)
				{
					universalAdditionalCameraData.renderType = CameraRenderType.Overlay;
				}
				if (UICamera.targetTexture != null)
				{
					UICamera.targetTexture = null;
				}
				Il2CppSystem.Collections.Generic.List<Camera> cameraStack = Util.UData(camera).cameraStack;
				if (cameraStack != null && !cameraStack.Contains(UICamera))
				{
					cameraStack.Add(UICamera);
				}
				stackedOn = camera;
			}
		}
		catch (System.Exception ex)
		{
			if (!stackWarned)
			{
				stackWarned = true;
				Plugin.L.LogWarning("Menu camera stacking failed: " + ex.Message);
			}
		}
		if (camera != null)
		{
			try
			{
				if (camera.targetTexture == null || camera.targetTexture.Pointer != rt.Pointer)
				{
					camera.targetTexture = rt;
				}
				UniversalAdditionalCameraData universalAdditionalCameraData2 = Util.UData(camera);
				if (universalAdditionalCameraData2.renderType != CameraRenderType.Base)
				{
					universalAdditionalCameraData2.renderType = CameraRenderType.Base;
				}
				if (overlayCams.Contains(camera.Pointer))
				{
					if (!origClear.ContainsKey(camera.Pointer))
					{
						origClear[camera.Pointer] = camera.clearFlags;
					}
					if (camera.clearFlags != CameraClearFlags.Color)
					{
						camera.clearFlags = CameraClearFlags.Color;
					}
					if (camera.backgroundColor.a != 0f)
					{
						camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
					}
				}
				else if (camera.clearFlags == CameraClearFlags.Color && camera.backgroundColor.a < 1f)
				{
					Color backgroundColor = camera.backgroundColor;
					backgroundColor.a = 1f;
					camera.backgroundColor = backgroundColor;
				}
				if (screenLogged.Add(camera.Pointer))
				{
					Plugin.L.LogInfo("Menu / close-up camera shown on the VR screen: " + Util.Path(camera.transform) + " (mask 0x" + camera.cullingMask.ToString("X8") + ")");
				}
			}
			catch
			{
			}
		}
		ScreenCam = camera;
	}

	private static void ScanCanvases()
	{
		int num = UICamera.cullingMask;
		foreach (Canvas item in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
		{
			if (item == null || !item.isRootCanvas || WorldIcons.IsOurs(item) || HandHud.IsOurs(item))
			{
				continue;
			}
			try
			{
				if (item.worldCamera != null && PlainCams.Contains(item.worldCamera.Pointer))
				{
					continue;
				}
			}
			catch
			{
			}
			if (item.renderMode == RenderMode.WorldSpace)
			{
				bool flag = false;
				try
				{
					Camera baseCam = Game.MainCam;
					Transform transform = ((Game.Ply != null) ? Game.Ply.transform : null);
					Transform body = Game.PlayerT;
					flag = ((baseCam != null && item.transform.IsChildOf(baseCam.transform)) || (body != null && item.transform.IsChildOf(body)) || (transform != null && item.transform.IsChildOf(transform))) && item.gameObject.layer == 5;
					if (!flag)
					{
						flag = HangsInFrontOfCamera(item);
					}
				}
				catch
				{
				}
				Seen(item);
				if (!flag || !Plugin.HudOnScreen.Value)
				{
					continue;
				}
				Vector2 referenceResolution = Vector2.zero;
				try
				{
					referenceResolution = item.GetComponent<RectTransform>().rect.size;
				}
				catch
				{
				}
				item.renderMode = RenderMode.ScreenSpaceCamera;
				try
				{
					if (referenceResolution.x > 10f && referenceResolution.y > 10f)
					{
						CanvasScaler canvasScaler = item.GetComponent<CanvasScaler>();
						if (canvasScaler == null)
						{
							canvasScaler = item.gameObject.AddComponent<CanvasScaler>();
						}
						canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
						canvasScaler.referenceResolution = referenceResolution;
						canvasScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
					}
				}
				catch (System.Exception ex)
				{
					Plugin.L.LogWarning("HUD scaling failed: " + ex.Message);
				}
				if (converted.Add(item.Pointer))
				{
					Plugin.L.LogInfo("Helmet HUD canvas moved to VR screen: " + Util.Path(item.transform) + " (layer " + item.gameObject.layer + ", size " + referenceResolution.ToString("F0") + ")");
				}
				item.worldCamera = UICamera;
				item.planeDistance = 1f;
				num |= 1 << item.gameObject.layer;
				continue;
			}
			Seen(item);
			if (item.renderMode == RenderMode.ScreenSpaceCamera && item.worldCamera != null && item.worldCamera.Pointer != UICamera.Pointer && (Game.MainCam == null || item.worldCamera.Pointer != Game.MainCam.Pointer) && !item.worldCamera.name.StartsWith("VR_"))
			{
				if (!screenCams.ContainsKey(item.worldCamera.Pointer))
				{
					screenCams[item.worldCamera.Pointer] = item.worldCamera;
					Plugin.L.LogInfo("UI canvas " + item.name + " stays on its own camera " + Util.Path(item.worldCamera.transform) + " (shown on the VR screen)");
				}
				continue;
			}
			if (item.renderMode != RenderMode.ScreenSpaceCamera || !(item.worldCamera != null) || !(item.worldCamera.Pointer == UICamera.Pointer))
			{
				item.renderMode = RenderMode.ScreenSpaceCamera;
				item.worldCamera = UICamera;
				item.planeDistance = 1f;
				if (converted.Add(item.Pointer))
				{
					Plugin.L.LogInfo("UI canvas moved to VR screen: " + item.name + " (order " + item.sortingOrder + ", layer " + item.gameObject.layer + ")");
				}
			}
			num |= 1 << item.gameObject.layer;
		}
		if (UICamera.cullingMask != num)
		{
			UICamera.cullingMask = num;
		}
	}

	private static void Seen(Canvas c)
	{
		if (!seen.Add(c.Pointer))
		{
			return;
		}
		try
		{
			string text = "";
			Camera mainCam = Game.MainCam;
			if (mainCam != null)
			{
				Vector3 to = c.transform.position - mainCam.transform.position;
				text = ", " + to.magnitude.ToString("F2") + " m from the game camera, " + Vector3.Angle(mainCam.transform.forward, to).ToString("F0") + " deg off its view";
			}
			Plugin.L.LogInfo("Canvas seen: " + Util.Path(c.transform) + " [" + c.renderMode.ToString() + ", layer " + c.gameObject.layer + ", size " + c.GetComponent<RectTransform>().rect.size.ToString("F0") + ", scale " + c.transform.lossyScale.x.ToString("F4") + ((c.worldCamera != null) ? (", camera " + c.worldCamera.name) : "") + text + "]");
		}
		catch
		{
		}
	}

	private static bool HangsInFrontOfCamera(Canvas c)
	{
		if (!Game.Driving || Game.MainCam == null)
		{
			return false;
		}
		string text = Util.Path(c.transform);
		if (text.Contains("RetrOS") || text.Contains("Retros") || text.Contains("Interactable") || text.StartsWith("VR_"))
		{
			return false;
		}
		Transform transform = Game.MainCam.transform;
		Vector3 to = c.transform.position - transform.position;
		float magnitude = to.magnitude;
		if (magnitude > 2.5f)
		{
			return false;
		}
		Transform transform2 = ((Game.Ply != null) ? Game.Ply.transform : null);
		if (!(transform2 != null) || !c.transform.IsChildOf(transform2))
		{
			if (magnitude < 0.02f)
			{
				return false;
			}
			if (Vector3.Angle(transform.forward, to) > 25f)
			{
				return false;
			}
			if (Vector3.Angle(transform.forward, c.transform.forward) > 35f)
			{
				return false;
			}
		}
		return true;
	}

	public static void RecenterForMenu()
	{
		placed = false;
	}

	private static void UpdatePose()
	{
		VRRig i = VRRig.I;
		if (i == null || panel == null)
		{
			return;
		}
		Transform head = i.Head;
		if (MenuTheater.Active)
		{
			float w = MenuTheater.ScreenWidth;
			panel.SetPositionAndRotation(MenuTheater.ScreenPos, MenuTheater.ScreenRot);
			panel.localScale = new Vector3(w, w * (float)height / (float)width, 1f);
			MenuTheater.FitScreen(w, w * (float)height / (float)width);
			placed = false;
			return;
		}
		string text = (SettingsMenu.Open ? "Lazy" : Plugin.UIFollowMode.Value);
		// distances and sizes are real metres: times the view's scale (the diorama is much bigger than life)
		float sc = VRRig.S;
		float value = Plugin.UIWidth.Value * sc;
		float y = head.eulerAngles.y;
		if (!placed)
		{
			curYaw = (targetYaw = y);
			placed = true;
		}
		switch (text)
		{
		case "Head":
			panel.SetPositionAndRotation(head.position + (head.forward * Plugin.UIDistance.Value + head.up * Plugin.UIHeightOffset.Value) * sc, Quaternion.LookRotation(head.forward, head.up));
			curYaw = (targetYaw = y);
			break;
		case "GunHand":
		case "OffHand":
		{
			Transform transform = ((text == "GunHand") ? i.MainAim : i.OffAim);
			Vector3 vector = Plugin.Vec(Plugin.UIHandOffset.Value) * sc;
			Vector3 vector2 = transform.position + head.right * vector.x + Vector3.up * vector.y + transform.forward * vector.z;
			Vector3 forward = vector2 - head.position;
			if (forward.sqrMagnitude < 0.0001f)
			{
				forward = head.forward;
			}
			panel.SetPositionAndRotation(vector2, Quaternion.LookRotation(forward, Vector3.up));
			value = Plugin.UIHandWidth.Value * sc;
			curYaw = (targetYaw = y);
			break;
		}
		default:
		{
			if (Mathf.Abs(Mathf.DeltaAngle(targetYaw, y)) > Plugin.UIFollowAngle.Value)
			{
				targetYaw = y;
			}
			curYaw = Mathf.LerpAngle(curYaw, targetYaw, 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime));
			Quaternion quaternion = Quaternion.Euler(0f, curYaw, 0f);
			panel.SetPositionAndRotation(head.position + (quaternion * Vector3.forward * Plugin.UIDistance.Value + Vector3.up * Plugin.UIHeightOffset.Value) * sc, quaternion);
			break;
		}
		}
		panel.localScale = new Vector3(value, value * (float)height / (float)width, 1f);
	}
}
