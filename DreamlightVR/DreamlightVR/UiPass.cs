using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

// [Camera] UiAntiAliasing: the VR UI drawn apart from the world, so the world's anti-aliasing doesn't touch it.
// FXAA / SMAA blur text, and TAA / DLAA smear the UI screen (it moves with the head and has no motion vectors, so
// the temporal history drags it).
//
// When apart, each eye gets a second camera (child of the eye, same view and projection) that draws only the UI
// (layer 5 = Unity's UI layer: world icons, hand HUD, the game's world-space canvases; and Layer: the VR screen
// quads) into a transparent texture of its own; the eye cameras leave those layers out. At the end of the frame,
// after the eye pictures are copied to the textures handed to OpenXR, the native helper (ddv_dlss.dll, event 4)
// lays each UI picture over its eye (premultiplied alpha). The UI is then drawn on top of the world, without the
// world's depth, so world icons are no longer hidden behind walls.
//
// The UI needs no anti-aliasing of its own: the screen is a texture (filtered) and the game's text is
// signed-distance-field text, smooth at any size.
internal static class UiPass
{
	private const int UiLayer = 5;

	// The layer of the mod's screen quads (VrScreen): a free (unnamed) one, so the UI cameras can draw
	// them without drawing the world. 0 (the default layer, as before) if none is free.
	public static int Layer
	{
		get
		{
			if (layer < 0)
			{
				layer = 0;
				for (int i = 31; i >= 8; i--)
				{
					if (string.IsNullOrEmpty(LayerMask.LayerToName(i)))
					{
						layer = i;
						break;
					}
				}
				Plugin.L.LogInfo("VR screen layer: " + layer + (layer == 0 ? " (no free layer: the UI can't be drawn apart)" : ""));
			}
			return layer;
		}
	}

	private static int layer = -1;

	public static bool Active { get; private set; }

	// [Camera] UiDepth WithWorld: each UI picture gets its eye's world depth before the UI draws, so the world in
	// front (your hands) covers the UI as when it is drawn with the world.
	//
	// URP clears a base camera's depth when it starts (even with clearFlags Nothing), so the depth can't be laid in
	// beforehand: the UI camera draws it itself, first (queue 1000), with a quad on the UI layer using URP's own
	// CopyDepth shader (its _OUTPUT_DEPTH variant: a fullscreen triangle from the vertex ids that writes only
	// SV_Depth, ZTest Always). Its texture is a copy of the eye's depth, made when the eye finishes (URP's depth
	// texture, caught from its TAA pass, is reused by the other eye). It samples by UV, so the lower-resolution depth
	// of DLSS fits the full-size UI picture. A second quad (queue 1001) then writes 0 to the colour channels, as the
	// depth pass declares no colour output and its colour mask (R) would leave that channel undefined.
	public static bool WantsDepth => Active && Plugin.UiDepth?.Value != "OnTop";

	private static readonly RenderTexture[] keptDepth = new RenderTexture[2];
	private static readonly int[] keptFrame = { -1, -1 };
	private static readonly MeshRenderer[] fill = new MeshRenderer[2];
	private static MeshRenderer wipe;
	private static CommandBuffer depthCmd;
	private static bool depthFailed;
	private static string depthState;

	/// <summary>Our UI pieces drawn with a plain depth test (UI/Default and TMP otherwise take the canvases' global
	/// one, which can be Always).</summary>
	public static void DepthTested(Material m)
	{
		m?.SetFloat("unity_GUIZTestMode", (float)CompareFunction.LessEqual);
	}

	// Dlss end-camera hook, when an eye has finished: keep a copy of its world depth (null: none caught this frame).
	public static void KeepDepth(int eye, RenderTexture depth)
	{
		if (!WantsDepth || depthFailed || depth == null)
		{
			return;
		}
		RenderTexture k = keptDepth[eye];
		if (k == null || k.width != depth.width || k.height != depth.height || k.graphicsFormat != depth.graphicsFormat || k.depthStencilFormat != depth.depthStencilFormat)
		{
			if (k != null)
			{
				k.Release();
				UnityEngine.Object.Destroy(k);
			}
			RenderTextureDescriptor desc = depth.descriptor;
			desc.useMipMap = false;
			desc.autoGenerateMips = false;
			desc.msaaSamples = 1;
			desc.bindMS = false;
			desc.enableRandomWrite = false;
			k = new RenderTexture(desc) { name = eye == 0 ? "VR_LeftWorldDepth" : "VR_RightWorldDepth", hideFlags = HideFlags.DontSave, filterMode = FilterMode.Point };
			k.Create();
			keptDepth[eye] = k;
			if (fill[eye] != null)
			{
				fill[eye].sharedMaterial.SetTexture("_CameraDepthAttachment", k);
			}
			Plugin.L.LogInfo("VR UI depth: keeping eye " + eye + "'s world depth (" + depth.width + "x" + depth.height + ", " + depth.graphicsFormat + " / " + depth.depthStencilFormat + ")");
		}
		depthCmd ??= new CommandBuffer { name = "DreamlightVR UI depth" };
		depthCmd.Clear();
		depthCmd.CopyTexture(new RenderTargetIdentifier(depth), new RenderTargetIdentifier(k));
		Graphics.ExecuteCommandBuffer(depthCmd);
		keptFrame[eye] = Time.frameCount;
	}

	// Dlss begin-camera hook: a UI camera draws its eye's world depth first when it was kept this frame (only that
	// eye's quad on: culling happens inside the camera's own rendering, after this).
	public static void BeforeCamera(Camera cam)
	{
		if (cam == null || !Active)
		{
			return;
		}
		int eye = leftCam != null && cam.Pointer == leftCam.Pointer ? 0 : rightCam != null && cam.Pointer == rightCam.Pointer ? 1 : -1;
		if (eye < 0)
		{
			return;
		}
		bool on = WantsDepth && keptFrame[eye] == Time.frameCount && MakeFill();
		for (int e = 0; e < 2; e++)
		{
			if (fill[e] != null && fill[e].enabled != (on && e == eye))
			{
				fill[e].enabled = on && e == eye;
			}
		}
		if (wipe != null && wipe.enabled != on)
		{
			wipe.enabled = on;
		}
		string state = on ? "with the world's depth (your hands cover it)" : !WantsDepth ? "on top (UiDepth OnTop)" : depthFailed ? "on top (the depth quads could not be made)" : "on top (no world depth this frame: it comes from TAA, DLAA or DLSS)";
		if (state != depthState)
		{
			depthState = state;
			Plugin.L.LogInfo("VR UI: drawn " + state);
		}
	}

	// the depth quads, children of the left UI camera (the right one sees them too)
	private static bool MakeFill()
	{
		if (fill[0] != null && fill[1] != null && wipe != null)
		{
			return true;
		}
		if (depthFailed || leftCam == null)
		{
			return false;
		}
		try
		{
			Shader copy = Shader.Find("Hidden/Universal Render Pipeline/CopyDepth");
			if (copy == null)
			{
				depthFailed = true;
				Plugin.L.LogWarning("VR UI depth: URP's CopyDepth shader not found - the UI stays on top");
				return false;
			}
			for (int e = 0; e < 2; e++)
			{
				Material m = new Material(copy) { name = "VR_UIDepthFill", renderQueue = 1000 };
				m.EnableKeyword("_OUTPUT_DEPTH");
				m.SetFloat("_ZWrite", 1f);
				m.SetVector("_BlitScaleBias", new Vector4(1f, 1f, 0f, 0f));
				m.SetFloat("_GlobalMipBias", 0f);
				if (keptDepth[e] != null)
				{
					m.SetTexture("_CameraDepthAttachment", keptDepth[e]);
				}
				fill[e] = Quad(e == 0 ? "VR_UIDepthLeft" : "VR_UIDepthRight", m, 0.1f);
			}
			Material w = new Material(Canvas.GetDefaultCanvasMaterial()) { name = "VR_UIDepthWipe", renderQueue = 1001, color = new Color(0f, 0f, 0f, 1f) };
			w.SetFloat("_ColorMask", (float)(ColorWriteMask.Red | ColorWriteMask.Green | ColorWriteMask.Blue));
			w.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
			wipe = Quad("VR_UIDepthWipe", w, 6f);
			Plugin.L.LogInfo("VR UI depth: depth quads made (URP's CopyDepth)");
			return true;
		}
		catch (Exception ex)
		{
			depthFailed = true;
			Plugin.L.LogWarning("VR UI depth: " + ex.Message + " - the UI stays on top");
			return false;
		}
	}

	private static MeshRenderer Quad(string name, Material m, float size)
	{
		GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
		UnityEngine.Object.Destroy(q.GetComponent<Collider>());
		q.name = name;
		q.layer = Layer;
		q.transform.SetParent(leftCam.transform, false);
		q.transform.localPosition = new Vector3(0f, 0f, 0.5f);
		q.transform.localScale = new Vector3(size, size, 1f);
		MeshRenderer r = q.GetComponent<MeshRenderer>();
		r.sharedMaterial = m;
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
		r.enabled = false;
		return r;
	}

	private static Camera leftCam, rightCam;
	private static RenderTexture leftTex, rightTex;
	private static string lastState;

	// Is the UI to be drawn apart right now? Auto: when the eyes run a post-processing AA (FXAA, SMAA, TAA, DLAA).
	private static bool Wanted(Camera eye)
	{
		string mode = Plugin.UiAntiAliasing?.Value ?? "Auto";
		if (mode == "SameAsWorld" || Layer == 0 || eye == null)
		{
			return false;
		}
		if (mode == "Separate")
		{
			return true;
		}
		try
		{
			UniversalAdditionalCameraData d = Util.UData(eye);
			return d.renderPostProcessing && d.antialiasing != AntialiasingMode.None;
		}
		catch
		{
			return false;
		}
	}

	// Game.Tick, every frame: the eyes' culling mask with the UI taken out (or the screen layer put in), and the UI
	// cameras switched on or off.
	public static int EyeMask(VRRig rig, int mask)
	{
		bool on = rig != null && Wanted(rig.LeftEye);
		if (on != Active)
		{
			Active = on;
			if (on)
			{
				on = Start(rig);
				Active = on;
			}
			else
			{
				Stop();
			}
			string state = Active ? "drawn apart from the world (after its anti-aliasing)" : "drawn with the world";
			if (state != lastState)
			{
				lastState = state;
				Plugin.L.LogInfo("VR UI: " + state);
			}
		}
		int screen = (Layer != 0) ? (1 << Layer) : 0;
		if (!Active)
		{
			return mask | screen;
		}
		int ui = (mask & (1 << UiLayer)) | screen;
		if (leftCam != null && leftCam.cullingMask != ui)
		{
			leftCam.cullingMask = ui;
		}
		if (rightCam != null && rightCam.cullingMask != ui)
		{
			rightCam.cullingMask = ui;
		}
		return mask & ~(1 << UiLayer) & ~screen;
	}

	private static bool Start(VRRig rig)
	{
		try
		{
			RenderTexture l = rig.OutputTexture(0), r = rig.OutputTexture(1);
			if (l == null || r == null)
			{
				return false;
			}
			leftTex = MakeTexture(l.width, l.height, "VR_LeftUI");
			rightTex = MakeTexture(r.width, r.height, "VR_RightUI");
			leftCam = MakeCamera(rig.LeftEye, "VR_LeftUICam", leftTex);
			rightCam = MakeCamera(rig.RightEye, "VR_RightUICam", rightTex);
			return leftCam != null && rightCam != null;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("VR UI apart: " + ex.Message);
			Stop();
			return false;
		}
	}

	private static void Stop()
	{
		foreach (Camera c in new[] { leftCam, rightCam })
		{
			if (c != null)
			{
				VrScreen.Plain(c, false);
				UnityEngine.Object.Destroy(c.gameObject);
			}
		}
		leftCam = rightCam = null;
		fill[0] = fill[1] = wipe = null;
		for (int e = 0; e < 2; e++)
		{
			if (keptDepth[e] != null)
			{
				keptDepth[e].Release();
				UnityEngine.Object.Destroy(keptDepth[e]);
				keptDepth[e] = null;
			}
			keptFrame[e] = -1;
		}
		depthState = null;
		foreach (RenderTexture t in new[] { leftTex, rightTex })
		{
			if (t != null)
			{
				Dlss.Forget(t);
				t.Release();
				UnityEngine.Object.Destroy(t);
			}
		}
		leftTex = rightTex = null;
	}

	private static RenderTexture MakeTexture(int w, int h, string name)
	{
		RenderTextureDescriptor desc = new RenderTextureDescriptor(w, h, RenderTextureFormat.Default, 24);
		desc.graphicsFormat = GraphicsFormat.R8G8B8A8_SRGB;
		desc.sRGB = true;
		desc.useMipMap = false;
		desc.autoGenerateMips = false;
		desc.msaaSamples = 1;
		RenderTexture t = new RenderTexture(desc);
		t.name = name;
		t.hideFlags = HideFlags.DontSave;
		t.Create();
		return t;
	}

	private static Camera MakeCamera(Camera eye, string name, RenderTexture target)
	{
		GameObject go = new GameObject(name);
		go.transform.SetParent(eye.transform, worldPositionStays: false);
		Camera c = go.AddComponent<Camera>();
		c.stereoTargetEye = StereoTargetEyeMask.None;
		c.depth = eye.depth + 0.5f;
		c.clearFlags = CameraClearFlags.SolidColor;
		c.backgroundColor = new Color(0f, 0f, 0f, 0f);
		c.allowHDR = false;
		c.allowMSAA = false;
		c.useOcclusionCulling = false;
		c.cullingMask = 0;
		c.nearClipPlane = eye.nearClipPlane;
		c.farClipPlane = eye.farClipPlane;
		c.projectionMatrix = eye.projectionMatrix;
		c.targetTexture = target;
		UniversalAdditionalCameraData d = Util.UData(c);
		d.renderType = CameraRenderType.Base;
		d.renderPostProcessing = false;
		d.antialiasing = AntialiasingMode.None;
		d.renderShadows = false;
		d.requiresColorOption = CameraOverrideOption.Off;
		d.requiresDepthOption = CameraOverrideOption.Off;
		d.allowXRRendering = false;
		// the game's render effects (fog, painterly look...) are skipped for it, as for the VR screen's camera
		VrScreen.Plain(c);
		return c;
	}

	// VRRig.ApplyProjection / SetProjection: keep the UI cameras' view the eyes' view.
	public static void Follow(Camera eye, int index)
	{
		Camera c = (index == 0) ? leftCam : rightCam;
		if (c == null || eye == null)
		{
			return;
		}
		c.nearClipPlane = eye.nearClipPlane;
		c.farClipPlane = eye.farClipPlane;
		c.projectionMatrix = eye.projectionMatrix;
	}

	// VRRig.EndOfFrame, after the eye pictures went to the OpenXR textures (upside down): lay the UI over them.
	public static void Composite(RenderTexture leftOut, RenderTexture rightOut)
	{
		if (!Active || leftTex == null || rightTex == null)
		{
			return;
		}
		Dlss.Composite(leftTex, leftOut, rightTex, rightOut, flipY: true);
	}
}
