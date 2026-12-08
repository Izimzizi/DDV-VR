using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// Small markers where the controllers are, shown while the character's own hands are not on them (Normal view, the
// game's menus in Normal view). A rounded grip in dark grey with a coloured tip pointing where the controller aims:
// teal = left, orange = right. Built from Unity primitives; no model file.
internal static class ControllerMarkers
{
	private static readonly GameObject[] markers = new GameObject[2];

	public static void Create(Transform aimL, Transform rightAim)
	{
		markers[0] = Make(aimL, "VR_LeftMarker", new Color(0.2f, 0.85f, 0.8f, 1f));
		markers[1] = Make(rightAim, "VR_RightMarker", new Color(1f, 0.55f, 0.15f, 1f));
	}

	private static GameObject Make(Transform aim, string name, Color tip)
	{
		if (aim == null)
		{
			return null;
		}
		try
		{
			GameObject root = new GameObject(name);
			root.transform.SetParent(aim, worldPositionStays: false);
			// the grip: a capsule lying along the aim direction, a little behind the aim point
			Part(root.transform, PrimitiveType.Capsule, new Vector3(0f, 0f, -0.04f), new Vector3(90f, 0f, 0f), new Vector3(0.03f, 0.05f, 0.03f), new Color(0.18f, 0.18f, 0.2f, 1f));
			// the tip: a small sphere at the aim point
			Part(root.transform, PrimitiveType.Sphere, Vector3.zero, Vector3.zero, new Vector3(0.022f, 0.022f, 0.022f), tip);
			root.SetActive(false);
			return root;
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Controller marker: " + ex.Message);
			return null;
		}
	}

	private static void Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 euler, Vector3 scale, Color color)
	{
		GameObject go = GameObject.CreatePrimitive(type);
		UnityEngine.Object.Destroy(go.GetComponent<Collider>());
		go.transform.SetParent(parent, worldPositionStays: false);
		go.transform.localPosition = pos;
		go.transform.localRotation = Quaternion.Euler(euler);
		go.transform.localScale = scale;
		Renderer r = go.GetComponent<Renderer>();
		Material m = Util.MakeUnlitMaterial(color, 3000);
		if (m != null)
		{
			r.material = m;
		}
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
	}

	/// <summary>Once a frame: markers on while tracking and the character's hands are not on the controllers.</summary>
	public static void Update(bool show)
	{
		for (int i = 0; i < 2; i++)
		{
			GameObject m = markers[i];
			if (m != null && m.activeSelf != show)
			{
				m.SetActive(show);
			}
		}
	}
}
