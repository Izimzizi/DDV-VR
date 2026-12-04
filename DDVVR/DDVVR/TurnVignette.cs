using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

/// <summary>
/// Comfort vignette: the edges of the view darken while you turn with the stick in first person (a short fade
/// on a snap turn, held while smooth turning), which eases motion sickness. [Comfort] TurnVignette sets how dark
/// (0 = off). A quad with a soft dark ring, just in front of the eyes on the head.
/// </summary>
internal static class TurnVignette
{
	private static Transform quad;
	private static Material mat;
	private static float alpha;
	private static float target;
	private static float pulseUntil;

	public static void Create(Transform head)
	{
		const int n = 64;
		Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
		tex.wrapMode = TextureWrapMode.Clamp;
		Color[] px = new Color[n * n];
		for (int y = 0; y < n; y++)
		{
			for (int x = 0; x < n; x++)
			{
				float dx = (x + 0.5f) / n * 2f - 1f;
				float dy = (y + 0.5f) / n * 2f - 1f;
				float r = Mathf.Sqrt(dx * dx + dy * dy);
				// clear in the middle, dark from about half way out
				px[y * n + x] = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.85f, r)));
			}
		}
		tex.SetPixels(px);
		tex.Apply();
		GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
		Object.Destroy(go.GetComponent<Collider>());
		go.name = "VR_TurnVignette";
		go.layer = 0;
		quad = go.transform;
		quad.SetParent(head, worldPositionStays: false);
		// 10 cm in front of the eyes, wide enough to cover the whole view
		quad.localPosition = new Vector3(0f, 0f, 0.1f);
		quad.localRotation = Quaternion.identity;
		quad.localScale = new Vector3(0.7f, 0.7f, 1f);
		mat = new Material(Canvas.GetDefaultCanvasMaterial());
		mat.mainTexture = tex;
		mat.renderQueue = 4100;
		mat.SetInt("unity_GUIZTestMode", 8);
		mat.SetInt("_ZTest", 8);
		mat.color = new Color(1f, 1f, 1f, 0f);
		MeshRenderer mr = go.GetComponent<MeshRenderer>();
		mr.sharedMaterial = mat;
		mr.shadowCastingMode = ShadowCastingMode.Off;
		mr.receiveShadows = false;
		go.SetActive(false);
	}

	/// <summary>A snap turn happened.</summary>
	public static void Snap() => pulseUntil = Time.unscaledTime + 0.2f;

	/// <summary>Smooth turning this frame.</summary>
	public static void Turning() => target = 1f;

	/// <summary>Once a frame, after the turning code.</summary>
	public static void Update()
	{
		if (quad == null)
		{
			return;
		}
		float strength = Mathf.Clamp01(Plugin.TurnVignette.Value);
		float want = (target > 0f || Time.unscaledTime < pulseUntil) ? strength : 0f;
		target = 0f;
		// quick in, a little slower out
		alpha = Mathf.MoveTowards(alpha, want, Time.unscaledDeltaTime * (want > alpha ? 10f : 4f));
		bool show = alpha > 0.005f;
		if (quad.gameObject.activeSelf != show)
		{
			quad.gameObject.SetActive(show);
		}
		if (show)
		{
			mat.color = new Color(1f, 1f, 1f, alpha);
		}
	}
}
