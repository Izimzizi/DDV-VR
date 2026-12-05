using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace DDVVR;

// The game's flat UI (HUD, menus, pop-ups, fades) in VR.
//
// The game lays its UI out for a window: canvases under UiRoot (MenuStack holds the HUD and every menu,
// PopupStack, SystemPromptStack, MainMenuBar, Messages, FadeEffect...). We point each of those canvases at a
// camera of our own that draws only them into one texture the size of the game window (the game places parts
// of its menus by the window size, so any other size puts them off centre). A quad shows that texture in VR;
// ScreenPlace decides where the quad goes (title room, a panel at arm's length, by a station or a speaker) and
// which part of the texture it shows. FingerTouch presses it.
//
// Menus with a 3D preview (wardrobe, avatar) have a camera of their own under UiRoot: it draws into the same
// texture first, and ours draws the canvases over it without clearing.
//
// The game's render effects (fog, painterly look) are renderer features that run for every camera; they are
// switched off while one of the "plain" cameras draws (ours, the title room eyes, the UI pass cameras).
internal static class VrScreen
{
	// far below the map: nothing of the world is ever near it
	private static readonly Vector3 CamSpot = new Vector3(0f, -5000f, 0f);

	public static Camera Cam;
	public static RenderTexture Tex;

	/// <summary>The quad that shows Tex (its local x / y run -0.5..0.5).</summary>
	public static Transform Quad;

	private static Material mat;

	public static int Width => Tex != null ? Tex.width : 0;
	public static int Height => Tex != null ? Tex.height : 0;

	// canvases the mod made itself (left alone)
	private static readonly HashSet<IntPtr> ours = new HashSet<IntPtr>();
	// canvases already moved to our camera (for the log)
	private static readonly HashSet<IntPtr> moved = new HashSet<IntPtr>();
	// the game's menu cameras that draw into Tex
	private static readonly Dictionary<IntPtr, Camera> menuCams = new Dictionary<IntPtr, Camera>();
	// cameras drawn without the game's render effects
	private static readonly HashSet<IntPtr> plain = new HashSet<IntPtr>();
	private static readonly List<ScriptableRendererFeature> paused = new List<ScriptableRendererFeature>();

	private static float nextScan;

	/// <summary>A canvas of the mod: the screen leaves it where it is.</summary>
	public static void Own(Canvas c)
	{
		if (c != null)
		{
			ours.Add(c.Pointer);
		}
	}

	public static bool IsOwn(Canvas c) => c != null && ours.Contains(c.Pointer);

	/// <summary>Draw this camera without the game's render effects.</summary>
	public static void Plain(Camera c, bool on = true)
	{
		if (c == null)
		{
			return;
		}
		if (on)
		{
			plain.Add(c.Pointer);
		}
		else
		{
			plain.Remove(c.Pointer);
		}
	}

	/// <summary>One of the game's menu cameras (drawing into the screen texture right now).</summary>
	public static bool IsMenuCam(Camera c) => c != null && menuCams.ContainsKey(c.Pointer);

	/// <summary>A game menu camera is drawing (a 3D preview under the menu).</summary>
	public static bool MenuCamOn { get; private set; }

	public static void Create()
	{
		MakeTexture();
		MakeCamera();
		GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
		UnityEngine.Object.Destroy(go.GetComponent<Collider>());
		go.name = "VR_Screen";
		go.layer = UiPass.Layer;
		UnityEngine.Object.DontDestroyOnLoad(go);
		Quad = go.transform;
		mat = new Material(Canvas.GetDefaultCanvasMaterial());
		mat.mainTexture = Tex;
		mat.renderQueue = 4000;
		MeshRenderer r = go.GetComponent<MeshRenderer>();
		r.sharedMaterial = mat;
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
		go.SetActive(false);
		HookCameras();
		ScreenPlace.Init();
	}

	private static void Size(out int w, out int h)
	{
		w = Screen.width;
		h = Screen.height;
		if (w < 320 || h < 240)
		{
			w = 1920;
			h = 1080;
		}
		w = Mathf.Min(w, 4096);
		h = Mathf.Min(h, 4096);
	}

	private static void MakeTexture()
	{
		Size(out int w, out int h);
		Tex = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
		Tex.name = "VR_ScreenTex";
		Tex.hideFlags = HideFlags.DontSave;
		Tex.Create();
		Plugin.L.LogInfo("VR screen texture " + w + "x" + h);
	}

	private static void MakeCamera()
	{
		GameObject go = new GameObject("VR_ScreenCam");
		UnityEngine.Object.DontDestroyOnLoad(go);
		go.transform.position = CamSpot;
		Cam = go.AddComponent<Camera>();
		Cam.clearFlags = CameraClearFlags.SolidColor;
		Cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
		Cam.cullingMask = 1 << 5;
		Cam.nearClipPlane = 0.01f;
		Cam.farClipPlane = 10f;
		// before the eyes, so they show this frame's picture
		Cam.depth = -50f;
		Cam.targetTexture = Tex;
		Cam.stereoTargetEye = StereoTargetEyeMask.None;
		Cam.allowHDR = false;
		Cam.allowMSAA = false;
		Cam.useOcclusionCulling = false;
		try
		{
			UniversalAdditionalCameraData d = Util.UData(Cam);
			d.renderType = CameraRenderType.Base;
			d.renderPostProcessing = false;
			d.antialiasing = AntialiasingMode.None;
			d.renderShadows = false;
			d.requiresDepthOption = CameraOverrideOption.Off;
			d.requiresColorOption = CameraOverrideOption.Off;
			d.allowXRRendering = false;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("VR screen camera: " + ex.Message);
		}
		Plain(Cam);
		// canvases that pointed at the lost camera point at nothing now: move them all again
		moved.Clear();
		nextScan = 0f;
	}

	// ---- the game's render effects off for plain cameras ----

	private static void HookCameras()
	{
		try
		{
			var begin = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(
				new Action<ScriptableRenderContext, Camera>((ctx, cam) => BeginCamera(cam)));
			var end = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(
				new Action<ScriptableRenderContext, Camera>((ctx, cam) => EndCamera(cam)));
			RenderPipelineManager.beginCameraRendering = Combine(RenderPipelineManager.beginCameraRendering, begin);
			RenderPipelineManager.endCameraRendering = Combine(RenderPipelineManager.endCameraRendering, end);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("VR screen: could not watch camera rendering (the game's effects stay on the UI): " + ex.Message);
		}
	}

	private static Il2CppSystem.Action<ScriptableRenderContext, Camera> Combine(Il2CppSystem.Action<ScriptableRenderContext, Camera> a, Il2CppSystem.Action<ScriptableRenderContext, Camera> b)
	{
		return a == null ? b : Il2CppSystem.Delegate.Combine(a, b).Cast<Il2CppSystem.Action<ScriptableRenderContext, Camera>>();
	}

	private static bool IsPlain(Camera cam)
	{
		return cam != null && (plain.Contains(cam.Pointer) || menuCams.ContainsKey(cam.Pointer) || MenuTheater.IsEye(cam));
	}

	private static void BeginCamera(Camera cam)
	{
		try
		{
			Resume();
			if (!IsPlain(cam))
			{
				return;
			}
			foreach (ScriptableRendererFeature f in RenderFix.Features)
			{
				if (f != null && !f.WasCollected && f.isActive)
				{
					f.SetActive(false);
					paused.Add(f);
				}
			}
		}
		catch
		{
		}
	}

	private static void EndCamera(Camera cam)
	{
		try
		{
			Resume();
		}
		catch
		{
		}
	}

	private static void Resume()
	{
		foreach (ScriptableRendererFeature f in paused)
		{
			if (f != null && !f.WasCollected)
			{
				f.SetActive(true);
			}
		}
		paused.Clear();
	}

	// ---- every frame ----

	public static void Tick()
	{
		if (!VRRig.Ready || Tex == null)
		{
			return;
		}
		if (Cam == null || Cam.WasCollected)
		{
			Plugin.L.LogWarning("VR screen camera was destroyed by the game - made again");
			MakeCamera();
		}
		if (!Cam.gameObject.activeSelf)
		{
			Cam.gameObject.SetActive(true);
		}
		Cam.enabled = true;
		Resize();
		if (!Tex.IsCreated())
		{
			Tex.Create();
		}
		MenuCameras();
		// over a menu camera's picture: draw the canvases on top of it; else start from clear
		CameraClearFlags clear = MenuCamOn ? CameraClearFlags.Depth : CameraClearFlags.SolidColor;
		if (Cam.clearFlags != clear)
		{
			Cam.clearFlags = clear;
		}
		if (Time.unscaledTime >= nextScan)
		{
			nextScan = Time.unscaledTime + 0.25f;
			ScanCanvases();
		}
	}

	private static void Resize()
	{
		Size(out int w, out int h);
		if (w == Tex.width && h == Tex.height)
		{
			return;
		}
		RenderTexture old = Tex;
		MakeTexture();
		mat.mainTexture = Tex;
		Cam.targetTexture = Tex;
		foreach (Camera c in menuCams.Values)
		{
			if (c != null && !c.WasCollected && c.targetTexture != null && c.targetTexture.Pointer == old.Pointer)
			{
				c.targetTexture = Tex;
			}
		}
		old.Release();
		UnityEngine.Object.Destroy(old);
	}

	// The game's own UI cameras (under UiRoot) draw their menu's 3D preview into our texture, below our camera.
	private static void MenuCameras()
	{
		bool on = false;
		List<IntPtr> gone = null;
		foreach (KeyValuePair<IntPtr, Camera> e in menuCams)
		{
			Camera c = e.Value;
			if (c == null || c.WasCollected)
			{
				(gone ??= new List<IntPtr>()).Add(e.Key);
				continue;
			}
			if (c.isActiveAndEnabled)
			{
				on = true;
				if (c.targetTexture == null || c.targetTexture.Pointer != Tex.Pointer)
				{
					c.targetTexture = Tex;
				}
				if (c.depth >= Cam.depth)
				{
					c.depth = Cam.depth - 1f;
				}
			}
		}
		if (gone != null)
		{
			foreach (IntPtr p in gone)
			{
				menuCams.Remove(p);
			}
		}
		MenuCamOn = on;
	}

	private static void ScanCanvases()
	{
		int mask = 1 << 5;
		foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
		{
			try
			{
				if (c == null || !c.isRootCanvas || ours.Contains(c.Pointer))
				{
					continue;
				}
				Camera wc = c.worldCamera;
				if (wc != null && wc.Pointer != Cam.Pointer && plain.Contains(wc.Pointer))
				{
					// drawn by another camera of the mod
					continue;
				}
				if (c.renderMode == RenderMode.WorldSpace)
				{
					// the game's world UI stays in the world, except HUD canvases hung on the game camera
					if (!OnGameCamera(c))
					{
						continue;
					}
					Vector2 size = c.GetComponent<RectTransform>().rect.size;
					c.renderMode = RenderMode.ScreenSpaceCamera;
					if (size.x > 10f && size.y > 10f)
					{
						CanvasScaler sc = c.GetComponent<CanvasScaler>() ?? c.gameObject.AddComponent<CanvasScaler>();
						sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
						sc.referenceResolution = size;
						sc.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
					}
					Point(c, "HUD canvas from the game camera");
				}
				else if (c.renderMode == RenderMode.ScreenSpaceCamera && wc != null && wc.Pointer != Cam.Pointer && Game.IsMenuCam(wc))
				{
					// a menu with its own camera: that camera draws it (and its 3D preview) into the texture
					if (!menuCams.ContainsKey(wc.Pointer))
					{
						menuCams[wc.Pointer] = wc;
						Plugin.L.LogInfo("VR screen: " + Util.Path(c.transform) + " is drawn by the game's camera " + Util.Path(wc.transform));
					}
					continue;
				}
				else if (c.renderMode != RenderMode.ScreenSpaceCamera || wc == null || wc.Pointer != Cam.Pointer)
				{
					Point(c, "canvas");
				}
				mask |= 1 << c.gameObject.layer;
			}
			catch
			{
			}
		}
		if (Cam.cullingMask != mask)
		{
			Cam.cullingMask = mask;
		}
	}

	private static void Point(Canvas c, string what)
	{
		c.renderMode = RenderMode.ScreenSpaceCamera;
		c.worldCamera = Cam;
		c.planeDistance = 1f;
		if (moved.Add(c.Pointer))
		{
			Plugin.L.LogInfo("VR screen: " + what + " " + Util.Path(c.transform) + " (order " + c.sortingOrder + ", layer " + c.gameObject.layer + ")");
		}
	}

	// A world-space canvas on the UI layer that hangs on the game camera or the player: a HUD meant to sit in front of the view.
	private static bool OnGameCamera(Canvas c)
	{
		if (c.gameObject.layer != 5)
		{
			return false;
		}
		Transform t = c.transform;
		Camera main = Game.MainCam;
		return (main != null && t.IsChildOf(main.transform)) || (Game.PlayerT != null && t.IsChildOf(Game.PlayerT)) || (Game.Ply != null && t.IsChildOf(Game.Ply.transform));
	}

	// ---- the quad ----

	public static void Show(bool on)
	{
		if (Quad != null && Quad.gameObject.activeSelf != on)
		{
			Quad.gameObject.SetActive(on);
		}
	}

	/// <summary>Place the quad: centre, facing (its front looks along -rot*forward, towards you), size in world units,
	/// and the part of the texture it shows (x, y, w, h in 0..1).</summary>
	public static void Place(Vector3 pos, Quaternion rot, float width, Rect part)
	{
		if (Quad == null)
		{
			return;
		}
		float aspect = (float)Height / Mathf.Max(1, Width) * (part.height / Mathf.Max(0.01f, part.width));
		Quad.SetPositionAndRotation(pos, rot);
		Quad.localScale = new Vector3(width, width * aspect, 1f);
		mat.mainTextureOffset = new Vector2(part.x, part.y);
		mat.mainTextureScale = new Vector2(part.width, part.height);
		shownPart = part;
	}

	private static Rect shownPart = new Rect(0f, 0f, 1f, 1f);

	/// <summary>Where a world point lies on the screen: its distance in front of the quad (world units, + = in
	/// front, on your side) and the texture point (0..1) it is over. False when off the quad's edges.</summary>
	public static bool Over(Vector3 p, out float front, out Vector2 uv)
	{
		front = 0f;
		uv = Vector2.zero;
		if (Quad == null || !Quad.gameObject.activeInHierarchy)
		{
			return false;
		}
		Vector3 local = Quad.InverseTransformPoint(p);
		// the quad's front faces -z
		front = -local.z * Quad.lossyScale.z;
		if (local.x < -0.5f || local.x > 0.5f || local.y < -0.5f || local.y > 0.5f)
		{
			return false;
		}
		uv = new Vector2(shownPart.x + (local.x + 0.5f) * shownPart.width, shownPart.y + (local.y + 0.5f) * shownPart.height);
		return true;
	}

	/// <summary>A texture point (0..1) back on the quad, in the world.</summary>
	public static Vector3 OnQuad(Vector2 uv)
	{
		Vector2 l = new Vector2((uv.x - shownPart.x) / Mathf.Max(0.001f, shownPart.width) - 0.5f, (uv.y - shownPart.y) / Mathf.Max(0.001f, shownPart.height) - 0.5f);
		return Quad.TransformPoint(new Vector3(l.x, l.y, 0f));
	}
}
