using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

/// <summary>Small helpers shared by many files.</summary>
internal static class Util
{
	private static Shader flatShader;

	/// <summary>A camera's URP settings component, added if the camera has none yet.</summary>
	public static UniversalAdditionalCameraData UData(Camera cam)
	{
		var data = cam.GetComponent<UniversalAdditionalCameraData>();
		return data != null ? data : cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
	}

	/// <summary>A material of one colour, unlit, alpha-blended (the sprite shader), drawn in the given render queue.
	/// Null if the game has no such shader.</summary>
	public static Material MakeUnlitMaterial(Color color, int queue)
	{
		try
		{
			if (flatShader == null)
			{
				flatShader = Shader.Find("Sprites/Default");
				if (flatShader == null)
				{
					flatShader = Shader.Find("UI/Default");
				}
			}
			if (flatShader == null)
			{
				return null;
			}
			return new Material(flatShader) { color = color, renderQueue = queue };
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Could not make a plain material: " + ex.Message);
			return null;
		}
	}

	/// <summary>The object's place in the scene, "Root/Child/Grandchild" (for the log).</summary>
	public static string Path(Transform node)
	{
		if (node == null)
		{
			return "<null>";
		}
		string path = node.name;
		for (Transform p = node.parent; p != null; p = p.parent)
		{
			path = p.name + "/" + path;
		}
		return path;
	}
}
