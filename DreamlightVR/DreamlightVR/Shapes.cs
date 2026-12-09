using System;
using UnityEngine;

namespace DreamlightVR;

/// <summary>Plain shapes for the mod's own UI, made once.</summary>
internal static class Shapes
{
	private static Sprite circle, cloud, roundRect;

	public static Sprite Circle => circle ??= Make(128, (u, v) => 64f - new Vector2(u - 0.5f, v - 0.5f).magnitude * 128f);

	/// <summary>A soft cloud three times as wide as it is high (drawn stretched to 3:1), puffs along a flatter bottom.</summary>
	public static Sprite Cloud => cloud ??= Make(256, (u, v) =>
	{
		// in the cloud's own units: x -1.5 .. 1.5, y -0.5 .. 0.5
		float x = (u - 0.5f) * 3f, y = v - 0.5f;
		float best = float.MinValue;
		for (int i = 0; i < Puffs.Length; i += 3)
		{
			best = Mathf.Max(best, Puffs[i + 2] - new Vector2(x - Puffs[i], y - Puffs[i + 1]).magnitude);
		}
		// a soft edge about 0.06 wide
		return best / 0.06f;
	});

	// x, y, radius of each puff
	private static readonly float[] Puffs =
	{
		-1.05f, -0.08f, 0.3f, -0.55f, 0.08f, 0.36f, 0.05f, 0.12f, 0.38f, 0.65f, 0.06f, 0.34f, 1.08f, -0.06f, 0.3f,
		-0.6f, -0.14f, 0.3f, 0f, -0.14f, 0.33f, 0.6f, -0.14f, 0.3f
	};

	/// <summary>A rounded rectangle, 0.064 m square with 0.01 m corners, with a border for sliced drawing
	/// (SpriteDrawMode.Sliced): any size keeps those corners.</summary>
	public static Sprite RoundRect
	{
		get
		{
			if (roundRect == null)
			{
				// 64 px at 1000 per unit; corners of 10 px
				Sprite s = Make(64, (u, v) =>
				{
					float x = Mathf.Max(Mathf.Abs(u - 0.5f) * 64f - 22f, 0f), y = Mathf.Max(Mathf.Abs(v - 0.5f) * 64f - 22f, 0f);
					return 10f - new Vector2(x, y).magnitude;
				});
				roundRect = Sprite.Create(s.texture, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 1000f, 0, SpriteMeshType.FullRect, new Vector4(12, 12, 12, 12));
			}
			return roundRect;
		}
	}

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
