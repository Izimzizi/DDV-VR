using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

/// <summary>
/// Comfort vignette: the edges of the view darken while you turn with the stick in first person (a short fade
/// on a snap turn, held while smooth turning), which eases motion sickness. [Comfort] TurnVignette: Off, Light,
/// Medium, High (a smaller clear middle and darker edges). A quad with a soft dark ring, just in front of the eyes
/// on the head.
/// </summary>
internal static class TurnVignette
{
	// The quad: 10 cm in front of the eyes, 70 cm wide, so it covers about 74 degrees to each side.
	private const float Distance = 0.1f, HalfSize = 0.35f;

	private static Transform quad;
	private static Material mat;
	private static Texture2D tex;
	private static string madeFor;
	private static float strength;
	private static float alpha;
	private static float target;
	private static float pulseUntil;
	private static bool shownLogged;

	public static void Create(Transform head)
	{
		tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
		tex.wrapMode = TextureWrapMode.Clamp;
		GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
		UnityEngine.Object.Destroy(go.GetComponent<Collider>());
		go.name = "VR_TurnVignette";
		go.layer = 0;
		quad = go.transform;
		quad.SetParent(head, worldPositionStays: false);
		quad.localPosition = new Vector3(0f, 0f, Distance);
		quad.localRotation = Quaternion.identity;
		quad.localScale = new Vector3(HalfSize * 2f, HalfSize * 2f, 1f);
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

	// Clear up to `clear` degrees from the middle of the view, fully dark (times `dark`) from `full` degrees out.
	// Headsets show about 50-60 degrees to each side, so the ring has to start well inside that.
	private static void Make(string level)
	{
		madeFor = level;
		float clear, full;
		switch (level)
		{
		case "Light":
			clear = 32f; full = 58f; strength = 0.6f;
			break;
		case "High":
			clear = 18f; full = 42f; strength = 0.97f;
			break;
		default:
			clear = 25f; full = 50f; strength = 0.85f;
			break;
		}
		float r0 = Mathf.Tan(clear * Mathf.Deg2Rad) * Distance / HalfSize;
		float r1 = Mathf.Tan(full * Mathf.Deg2Rad) * Distance / HalfSize;
		const int n = 64;
		Color[] px = new Color[n * n];
		for (int y = 0; y < n; y++)
		{
			for (int x = 0; x < n; x++)
			{
				float dx = (x + 0.5f) / n * 2f - 1f;
				float dy = (y + 0.5f) / n * 2f - 1f;
				float r = Mathf.Sqrt(dx * dx + dy * dy);
				px[y * n + x] = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(r0, r1, r)));
			}
		}
		tex.SetPixels(px);
		tex.Apply();
	}

	/// <summary>A snap turn happened.</summary>
	public static void Snap() => pulseUntil = Time.unscaledTime + 0.25f;

	/// <summary>Smooth turning this frame.</summary>
	public static void Turning() => target = 1f;

	/// <summary>Once a frame, after the turning code.</summary>
	public static void Update()
	{
		if (quad == null)
		{
			return;
		}
		string level = Plugin.TurnVignette.Value ?? "Medium";
		bool off = level == "Off";
		if (!off && level != madeFor)
		{
			Make(level);
		}
		float want = (!off && (target > 0f || Time.unscaledTime < pulseUntil)) ? strength : 0f;
		target = 0f;
		// quick in, a little slower out
		alpha = Mathf.MoveTowards(alpha, want, Time.unscaledDeltaTime * (want > alpha ? 10f : 4f));
		bool show = alpha > 0.005f;
		if (quad.gameObject.activeSelf != show)
		{
			quad.gameObject.SetActive(show);
			if (show && !shownLogged)
			{
				shownLogged = true;
				Plugin.L.LogInfo("Turn vignette: " + level);
			}
		}
		if (show)
		{
			mat.color = new Color(1f, 1f, 1f, alpha);
		}
	}
}
