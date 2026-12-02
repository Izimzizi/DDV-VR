using System;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

// [Camera] GameSky off skips the weather pass's sky step (it looked different in each eye); without it the
// daytime sky is black. This dome stands in: a big sphere around your head, drawn first (behind everything)
// with a gradient from the horizon colour up to the sky colour, the same in both eyes. The colours are the
// scene's ambient sky / horizon colours, which follow the time of day. The game's stars still show over it.
// The sky material's own colours are logged so the dome can be matched to them.
internal static class SkyDome
{
	private static GameObject dome;

	private static Mesh mesh;

	private static Color[] cols;

	private static Vector3[] verts;

	private static Color lastTop;

	private static Color lastHorizon;

	private static float nextColour;

	private static float nextLog;

	private static int logs;

	private const float Radius = 500f;

	// called when the left eye starts drawing (once per frame)
	public static void Tick(VRRig rig)
	{
		bool want = !Plugin.GameSky.Value && rig != null && rig.Head != null;
		if (!want)
		{
			if (dome != null && dome.activeSelf)
			{
				dome.SetActive(false);
			}
			return;
		}
		if (dome == null || dome.WasCollected)
		{
			Make();
			if (dome == null)
			{
				return;
			}
		}
		if (!dome.activeSelf)
		{
			dome.SetActive(true);
		}
		dome.transform.position = rig.Head.position;
		if (Time.unscaledTime > nextColour)
		{
			nextColour = Time.unscaledTime + 0.5f;
			Colour();
		}
		if (Time.unscaledTime > nextLog && logs < 6)
		{
			nextLog = Time.unscaledTime + 20f;
			logs++;
			LogSky();
		}
	}

	private static void Make()
	{
		try
		{
			Material m = Util.MakeUnlitMaterial(Color.white, 1000);
			if (m == null)
			{
				Plugin.L.LogWarning("Sky dome: no unlit shader");
				return;
			}
			const int seg = 48;
			const int rings = 24;
			verts = new Vector3[(seg + 1) * (rings + 1)];
			cols = new Color[verts.Length];
			int[] tris = new int[seg * rings * 6];
			for (int r = 0; r <= rings; r++)
			{
				float el = Mathf.Lerp(-90f, 90f, (float)r / rings) * Mathf.Deg2Rad;
				for (int s = 0; s <= seg; s++)
				{
					float az = (float)s / seg * Mathf.PI * 2f;
					verts[r * (seg + 1) + s] = new Vector3(Mathf.Cos(el) * Mathf.Cos(az), Mathf.Sin(el), Mathf.Cos(el) * Mathf.Sin(az)) * Radius;
				}
			}
			int t = 0;
			for (int r = 0; r < rings; r++)
			{
				for (int s = 0; s < seg; s++)
				{
					int a = r * (seg + 1) + s;
					int b = a + seg + 1;
					tris[t++] = a;
					tris[t++] = b;
					tris[t++] = a + 1;
					tris[t++] = a + 1;
					tris[t++] = b;
					tris[t++] = b + 1;
				}
			}
			mesh = new Mesh();
			mesh.name = "DDVVR_SkyDome";
			mesh.vertices = verts;
			mesh.triangles = tris;
			mesh.colors = cols;
			mesh.bounds = new Bounds(Vector3.zero, Vector3.one * Radius * 2f);
			dome = new GameObject("DDVVR_SkyDome");
			UnityEngine.Object.DontDestroyOnLoad(dome);
			dome.AddComponent<MeshFilter>().sharedMesh = mesh;
			MeshRenderer mr = dome.AddComponent<MeshRenderer>();
			mr.sharedMaterial = m;
			mr.shadowCastingMode = ShadowCastingMode.Off;
			mr.receiveShadows = false;
			lastTop = lastHorizon = Color.clear;
			Colour();
			Plugin.L.LogInfo("Sky dome: on in place of the weather sky step");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Sky dome: " + ex.Message);
			dome = null;
		}
	}

	private static void Colour()
	{
		Color top = RenderSettings.ambientSkyColor;
		Color horizon = RenderSettings.ambientEquatorColor;
		if (top.maxColorComponent < 0.001f && horizon.maxColorComponent < 0.001f)
		{
			top = new Color(0.33f, 0.58f, 0.92f);
			horizon = new Color(0.72f, 0.84f, 0.95f);
		}
		top.a = horizon.a = 1f;
		if (top == lastTop && horizon == lastHorizon)
		{
			return;
		}
		lastTop = top;
		lastHorizon = horizon;
		for (int i = 0; i < verts.Length; i++)
		{
			float y = verts[i].y / Radius;
			cols[i] = y >= 0f ? Color.Lerp(horizon, top, Mathf.Pow(y, 0.6f)) : horizon * 0.85f;
			cols[i].a = 1f;
		}
		mesh.colors = cols;
	}

	// what the game's sky step works with: its material's colours, the ambient colours
	private static void LogSky()
	{
		StringBuilder sb = new StringBuilder("Sky dome colours: ambient sky ");
		sb.Append(RenderSettings.ambientSkyColor).Append(", horizon ").Append(RenderSettings.ambientEquatorColor).Append(", ground ").Append(RenderSettings.ambientGroundColor).Append(", mode ").Append(RenderSettings.ambientMode);
		try
		{
			foreach (UnityEngine.Rendering.Universal.ScriptableRendererFeature f in RenderFix.Features)
			{
				Mdl.Graphic.WeatherRenderFeature w = (f != null && !f.WasCollected) ? f.TryCast<Mdl.Graphic.WeatherRenderFeature>() : null;
				Material mat = (w != null && w.skyPrepass != null) ? w.skyPrepass.material : null;
				if (mat == null || mat.shader == null)
				{
					continue;
				}
				Shader sh = mat.shader;
				sb.Append("\n  sky material ").Append(mat.name).Append(" (").Append(sh.name).Append("):");
				int n = sh.GetPropertyCount();
				for (int i = 0; i < n; i++)
				{
					ShaderPropertyType pt = sh.GetPropertyType(i);
					string pn = sh.GetPropertyName(i);
					if (pt == ShaderPropertyType.Color)
					{
						sb.Append("\n    ").Append(pn).Append(" = ").Append(mat.GetColor(pn));
					}
					else if (pt == ShaderPropertyType.Vector)
					{
						sb.Append("\n    ").Append(pn).Append(" = ").Append(mat.GetVector(pn));
					}
				}
				break;
			}
		}
		catch (Exception ex)
		{
			sb.Append(" (sky material: ").Append(ex.Message).Append(')');
		}
		Plugin.L.LogInfo(sb.ToString());
	}
}
