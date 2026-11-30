using System;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DDVVR;

internal static class Util
{
	private static Shader unlit;

	public static UniversalAdditionalCameraData UData(Camera c)
	{
		UniversalAdditionalCameraData universalAdditionalCameraData = c.GetComponent<UniversalAdditionalCameraData>();
		if (universalAdditionalCameraData == null)
		{
			universalAdditionalCameraData = c.gameObject.AddComponent<UniversalAdditionalCameraData>();
		}
		return universalAdditionalCameraData;
	}

	public static Material MakeUnlitMaterial(Color c, int queue)
	{
		try
		{
			if (unlit == null)
			{
				unlit = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
			}
			if (unlit == null)
			{
				return null;
			}
			Material material = new Material(unlit);
			if (unlit.name == "Universal Render Pipeline/Unlit")
			{
				material.SetFloat("_Surface", 1f);
				material.SetFloat("_Blend", 0f);
				material.SetInt("_SrcBlend", 5);
				material.SetInt("_DstBlend", 10);
				material.SetInt("_ZWrite", 0);
				material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
				material.SetColor("_BaseColor", c);
			}
			material.color = c;
			material.renderQueue = queue;
			return material;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Material creation failed: " + ex.Message);
			return null;
		}
	}

	public static string Path(Transform t)
	{
		if (t == null)
		{
			return "<null>";
		}
		StringBuilder stringBuilder = new StringBuilder(t.name);
		Transform parent = t.parent;
		while (parent != null)
		{
			stringBuilder.Insert(0, parent.name + "/");
			parent = parent.parent;
		}
		return stringBuilder.ToString();
	}
}
