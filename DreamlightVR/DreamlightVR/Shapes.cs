using System;
using UnityEngine;

namespace DreamlightVR;

/// <summary>Plain shapes for the mod's own UI, made once.</summary>
internal static class Shapes
{
	private static Sprite circle;

	public static Sprite Circle => circle ??= Make(128, (u, v) => 64f - new Vector2(u - 0.5f, v - 0.5f).magnitude * 128f);

	public static Sprite Make(int res, Func<float, float, float> alpha)
	{
		Texture2D tex = new Texture2D(res, res, TextureFormat.RGBA32, false);
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		Color[] px = new Color[res * res];
		for (int y = 0; y < res; y++)
		{
			for (int x = 0; x < res; x++)
			{
				px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha((x + 0.5f) / res, (y + 0.5f) / res)));
			}
		}
		tex.SetPixels(px);
		tex.Apply(false, true);
		tex.hideFlags = HideFlags.HideAndDontSave;
		Sprite sp = Sprite.Create(tex, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f), 100f);
		sp.hideFlags = HideFlags.HideAndDontSave;
		return sp;
	}
}
