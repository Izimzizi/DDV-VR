using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

// [Camera] UiAntiAliasing Off: the VR UI drawn apart from the world, so the world's TAA / DLAA / DLSS don't touch it
// (they smear the UI as it has no motion vectors, and DLSS draws it at its lower resolution). Only with those: the
// world's depth, which the UI is drawn against, is caught from URP's TAA pass; with the other anti-aliasing the UI
// is drawn with the world.
//
// When apart, each eye gets a second camera (child of the eye, same view and projection) that draws only the UI
// (layer 5 = Unity's UI layer: world icons, hand HUD, the game's world-space canvases; and Layer: the VR screen
// quads) into a transparent texture of its own; the eye cameras leave those layers out. At the end of the frame,
// after the eye pictures are copied to the textures handed to OpenXR, the native helper (ddv_dlss.dll, event 4)
// lays each UI picture over its eye (premultiplied alpha). Each UI picture starts from its eye's world depth (see
// WantsDepth), so the world in front of the UI (your hands, walls) covers it as when it is drawn with the world.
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
	public static bool WantsDepth => Active;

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

	// TEMPORARY: once per [Camera] AntiAliasing, whether URP's depth texture can be had after an eye draws without its
	// TAA pass (the global _CameraDepthTexture), so the UI could be drawn apart with any anti-aliasing
	private static string probed;

	public static void ProbeDepth()
	{
		string aa = Plugin.AntiAliasing?.Value ?? "?";
		if (aa == probed)
		{
			return;
		}
		probed = aa;
		Texture t = Shader.GetGlobalTexture("_CameraDepthTexture");
		RenderTexture rt = t != null ? t.TryCast<RenderTexture>() : null;
		Plugin.L.LogInfo("VR UI depth probe (" + aa + "): global _CameraDepthTexture " + (t == null ? "none" : "'" + t.name + "' " + t.width + "x" + t.height + (rt != null ? ", " + rt.graphicsFormat + " / " + rt.depthStencilFormat + ", created " + rt.IsCreated() : ", not a render texture")));
	}

	// TEMPORARY: which of the eyes' passes get URP's depth through Material.SetTexture (once per anti-aliasing,
	// shader and name), to find a depth to draw the UI against without TAA
	private static readonly System.Collections.Generic.HashSet<string> depthUsers = new System.Collections.Generic.HashSet<string>();

	public static void ProbeDepthUser(string shader, string name, Texture value)
	{
		string key = (Plugin.AntiAliasing?.Value ?? "?") + "|" + shader + "|" + name;
		if (depthUsers.Count > 60 || !depthUsers.Add(key))
		{
			return;
		}
		RenderTexture rt = value.TryCast<RenderTexture>();
		Plugin.L.LogInfo("VR UI depth probe (" + (Plugin.AntiAliasing?.Value ?? "?") + "): '" + shader + "' gets " + name + " '" + value.name + "' " + value.width + "x" + value.height
			+ (rt != null ? ", " + rt.graphicsFormat + " / " + rt.depthStencilFormat : ""));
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
		string state = on ? "with the world's depth (your hands cover it)" : depthFailed ? "on top (the depth quads could not be made)" : "on top (no world depth this frame: it comes from TAA, DLAA or DLSS)";
		if (state != depthState)
		{
			depthState = state;
			Plugin.L.LogInfo("VR UI: drawn " + state);
		}
	}

	// The game's renderer has depth priming (Auto, which is on for a desktop GPU): a camera first draws its opaque
	// things' depth, then draws them again with ZTest Equal and no depth writes, which stops the depth quad writing
	// anything. So the UI cameras use a copy of the current URP asset's renderer with depth priming off, added to
	// its renderer list. URP makes all its renderers again when the list grows: done here, from EyeMask
	// (Application.onBeforeRender, before any camera draws), and the renderers made at once (GetRenderer). Doing it
	// between two cameras broke URP's frame data for good. Per asset, as the graphics preset can change the asset.
	private static readonly System.Collections.Generic.Dictionary<IntPtr, int> ownRenderer = new System.Collections.Generic.Dictionary<IntPtr, int>();

	private static bool ownFailed;

	private static void UseOwnRenderer(Camera cam)
	{
		if (ownFailed || cam == null)
		{
			return;
		}
		try
		{
			UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
			if (urp == null)
			{
				return;
			}
			if (!ownRenderer.TryGetValue(urp.Pointer, out int index))
			{
				index = -1;
				var list = urp.m_RendererDataList;
				int from = Util.UData(cam).m_RendererIndex;
				from = from >= 0 && list != null && from < list.Length ? from : urp.m_DefaultRendererIndex;
				UniversalRendererData data = list != null && from >= 0 && from < list.Length ? list[from]?.TryCast<UniversalRendererData>() : null;
				if (data != null && data.depthPrimingMode == DepthPrimingMode.Disabled)
				{
					index = from;
				}
				else if (data != null)
				{
					UniversalRendererData copy = UnityEngine.Object.Instantiate(data).TryCast<UniversalRendererData>();
					copy.name = "VR UI renderer (no depth priming)";
					copy.hideFlags = HideFlags.DontSave;
					copy.depthPrimingMode = DepthPrimingMode.Disabled;
					var grown = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<ScriptableRendererData>(list.Length + 1);
					for (int i = 0; i < list.Length; i++)
					{
						grown[i] = list[i];
					}
					grown[list.Length] = copy;
					urp.m_RendererDataList = grown;
					index = list.Length;
					urp.GetRenderer(index);
				}
				ownRenderer[urp.Pointer] = index;
				Plugin.L.LogInfo("VR UI: its cameras use " + (index < 0 ? "the game's renderer (no renderer to copy)" : "renderer " + index + " of '" + urp.name + "' (depth priming off)"));
			}
			if (index >= 0)
			{
				UniversalAdditionalCameraData d = Util.UData(cam);
				if (d.m_RendererIndex != index)
				{
					d.SetRenderer(index);
				}
			}
		}
		catch (Exception ex)
		{
			ownFailed = true;
			Plugin.L.LogWarning("VR UI: own renderer: " + ex.Message + " - the UI may stay in front of the world");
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

	// TEMPORARY [Camera] UiDepthCheck: a see-through magenta sheet half a metre ahead on the UI layer, depth-tested:
	// where the world is nearer (a hand, a wall) it has a hole, whether the UI is drawn apart or with the world.
	private static Transform sheet;

	private static void CheckSheet(VRRig rig)
	{
		bool on = Plugin.UiDepthCheck != null && Plugin.UiDepthCheck.Value && rig != null && rig.Head != null && Layer != 0;
		if (!on)
		{
			if (sheet != null && !sheet.WasCollected && sheet.gameObject.activeSelf)
			{
				sheet.gameObject.SetActive(false);
			}
			return;
		}
		if (sheet == null || sheet.WasCollected)
		{
			GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
			UnityEngine.Object.Destroy(q.GetComponent<Collider>());
			q.name = "VR_UIDepthCheck";
			q.layer = Layer;
			Material m = new Material(Canvas.GetDefaultCanvasMaterial()) { renderQueue = 3000, color = new Color(1f, 0f, 1f, 0.4f) };
			DepthTested(m);
			MeshRenderer r = q.GetComponent<MeshRenderer>();
			r.sharedMaterial = m;
			r.shadowCastingMode = ShadowCastingMode.Off;
			r.receiveShadows = false;
			sheet = q.transform;
			Plugin.L.LogInfo("VR UI depth check: magenta sheet shown");
		}
		if (sheet.parent == null || sheet.parent.Pointer != rig.Head.Pointer)
		{
			sheet.SetParent(rig.Head, false);
			sheet.localPosition = new Vector3(0f, 0f, 0.5f);
			sheet.localRotation = Quaternion.identity;
			sheet.localScale = new Vector3(0.8f, 0.8f, 1f);
		}
		if (!sheet.gameObject.activeSelf)
		{
			sheet.gameObject.SetActive(true);
		}
	}

	// once, for the UI depth: how URP's renderer draws, and how the player's materials (the hands) draw
	private static bool factsLogged;

	private static void LogDepthFacts()
	{
		if (factsLogged)
		{
			return;
		}
		factsLogged = true;
		System.Text.StringBuilder log = new System.Text.StringBuilder("VR UI depth facts:");
		try
		{
			UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
			var list = urp?.m_RendererDataList;
			for (int i = 0; list != null && i < list.Length; i++)
			{
				UniversalRendererData d = list[i]?.TryCast<UniversalRendererData>();
				if (d != null)
				{
					log.Append("\n  renderer ").Append(i).Append(" '").Append(d.name).Append("': opaque layers 0x").Append(((int)d.opaqueLayerMask).ToString("X8"))
						.Append(", transparent layers 0x").Append(((int)d.transparentLayerMask).ToString("X8"))
						.Append(", depth priming ").Append(d.depthPrimingMode).Append(", depth copy ").Append(d.copyDepthMode)
						.Append(", path ").Append(d.renderingMode).Append(", intermediate ").Append(d.intermediateTextureMode)
						.Append(" (UI layer ").Append(Layer).Append(')');
				}
			}
		}
		catch (Exception ex)
		{
			log.Append("\n  renderer: ").Append(ex.Message);
		}
		try
		{
			Transform p = Game.PlayerRoot;
			if (p != null)
			{
				int n = 0;
				foreach (Renderer r in p.GetComponentsInChildren<Renderer>(true))
				{
					var mats = r.sharedMaterials;
					for (int i = 0; mats != null && i < mats.Length && n < 24; i++)
					{
						Material m = mats[i];
						if (m == null)
						{
							continue;
						}
						n++;
						log.Append("\n  player '").Append(r.name).Append("' layer ").Append(r.gameObject.layer).Append(": '").Append(m.name).Append("' shader '")
							.Append(m.shader != null ? m.shader.name : "?").Append("' queue ").Append(m.renderQueue);
						foreach (string k in new[] { "_ZWrite", "_Surface", "_AlphaClip", "_ZTest" })
						{
							if (m.HasProperty(k))
							{
								log.Append(", ").Append(k).Append(' ').Append(m.GetFloat(k));
							}
						}
					}
				}
			}
			else
			{
				log.Append("\n  no player yet");
			}
		}
		catch (Exception ex)
		{
			log.Append("\n  player: ").Append(ex.Message);
		}
		Plugin.L.LogInfo(log.ToString());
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

	// Is the UI to be drawn apart right now? With UiAntiAliasing Off, when the eyes run URP's TAA pass (TAA, DLAA,
	// DLSS): the world's depth comes from it. Without it the UI is drawn with the world, so it always has the world's
	// depth.
	private static bool Wanted(Camera eye)
	{
		if (Plugin.UiAntiAliasing?.Value == "On" || Layer == 0 || eye == null)
		{
			return false;
		}
		try
		{
			UniversalAdditionalCameraData d = Util.UData(eye);
			return d.renderPostProcessing && d.antialiasing == AntialiasingMode.TemporalAntiAliasing;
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
		CheckSheet(rig);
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
		UseOwnRenderer(leftCam);
		UseOwnRenderer(rightCam);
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
		LogDepthFacts();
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
