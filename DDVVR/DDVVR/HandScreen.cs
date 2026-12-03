using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace DDVVR;

internal class HandScreen
{
	public Canvas Canvas;

	public Camera Cam;

	public Transform Quad;

	private RenderTexture rt;

	private Material mat;

	private readonly int w;

	private readonly int h;

	public bool Alive
	{
		get
		{
			if (Canvas != null && !Canvas.WasCollected && Cam != null && !Cam.WasCollected && Quad != null)
			{
				return !Quad.WasCollected;
			}
			return false;
		}
	}

	public HandScreen(string name, int index, int width = 1024, int height = 1024, float refW = 1080f, float refH = 1080f)
	{
		w = width;
		h = height;
		rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32)
		{
			name = name + "_RT",
			hideFlags = HideFlags.DontSave
		};
		rt.Create();
		GameObject gameObject = new GameObject(name + "_Cam");
		Object.DontDestroyOnLoad(gameObject);
		gameObject.transform.position = new Vector3(0f, -7000f - 1000f * (float)index, 0f);
		Cam = gameObject.AddComponent<Camera>();
		Cam.clearFlags = CameraClearFlags.Color;
		Cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
		Cam.cullingMask = 32;
		Cam.nearClipPlane = 0.01f;
		Cam.farClipPlane = 10f;
		Cam.depth = -49f;
		Cam.targetTexture = rt;
		Cam.stereoTargetEye = StereoTargetEyeMask.None;
		Cam.allowHDR = false;
		Cam.allowMSAA = false;
		Cam.useOcclusionCulling = false;
		try
		{
			UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(Cam);
			universalAdditionalCameraData.renderType = CameraRenderType.Base;
			universalAdditionalCameraData.renderPostProcessing = false;
			universalAdditionalCameraData.antialiasing = AntialiasingMode.None;
			universalAdditionalCameraData.renderShadows = false;
			universalAdditionalCameraData.requiresDepthTexture = false;
			universalAdditionalCameraData.requiresColorTexture = false;
			universalAdditionalCameraData.allowXRRendering = false;
		}
		catch
		{
		}
		UIPanel.PlainCams.Add(Cam.Pointer);
		GameObject gameObject2 = new GameObject(name + "_Canvas");
		Object.DontDestroyOnLoad(gameObject2);
		gameObject2.layer = 5;
		Canvas = gameObject2.AddComponent<Canvas>();
		Canvas.renderMode = RenderMode.ScreenSpaceCamera;
		Canvas.worldCamera = Cam;
		Canvas.planeDistance = 1f;
		CanvasScaler canvasScaler = gameObject2.AddComponent<CanvasScaler>();
		canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		canvasScaler.referenceResolution = new Vector2(refW, refH);
		canvasScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
		GameObject gameObject3 = GameObject.CreatePrimitive(PrimitiveType.Quad);
		Object.Destroy(gameObject3.GetComponent<Collider>());
		gameObject3.name = name;
		gameObject3.layer = UiPass.Layer;
		Object.DontDestroyOnLoad(gameObject3);
		Quad = gameObject3.transform;
		mat = new Material(Canvas.GetDefaultCanvasMaterial());
		mat.mainTexture = rt;
		mat.renderQueue = 4001;
		mat.SetInt("unity_GUIZTestMode", 8);
		mat.SetInt("_ZTest", 8);
		MeshRenderer component = gameObject3.GetComponent<MeshRenderer>();
		component.sharedMaterial = mat;
		component.shadowCastingMode = ShadowCastingMode.Off;
		component.receiveShadows = false;
	}

	public void Show(bool on)
	{
		if (Alive)
		{
			if (Cam.enabled != on)
			{
				Cam.enabled = on;
			}
			if (Quad.gameObject.activeSelf != on)
			{
				Quad.gameObject.SetActive(on);
			}
			if (on && !rt.IsCreated())
			{
				rt.Create();
			}
		}
	}

	public void Place(Vector3 pos, Vector3 head, float width)
	{
		if (Alive)
		{
			Quad.position = pos;
			Vector3 forward = pos - head;
			if (forward.sqrMagnitude > 0.0001f)
			{
				Quad.rotation = Quaternion.LookRotation(forward, Vector3.up);
			}
			Quad.localScale = new Vector3(width, width * (float)h / (float)w, 1f);
		}
	}
}
