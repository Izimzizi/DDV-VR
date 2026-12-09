using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// The cloud behind the backpack's notes ("no") and item cards: the game's own tool cloud (the purple cloud a tool
// comes out of, HandVfx.CloudTexture: its particle texture from the tools' own effect prefab, one tile of it per
// puff) as a few overlapping puffs; our own soft cloud shape (Shapes.Cloud) if no tool is loaded. Drawn over everything (no depth test).
internal static partial class Backpack
{
	private sealed class CloudBack
	{
		public Transform T;
		public readonly List<Material> Mats = new List<Material>();
		public Color Tint;
		public bool Game;
	}

	// puffs: x, y (of a 3 x 1 box, -1.5 .. 1.5, -0.5 .. 0.5), radius
	private static readonly float[] BackPuffs =
	{
		-1.0f, -0.05f, 0.42f, -0.45f, 0.1f, 0.5f, 0.1f, 0.12f, 0.52f, 0.65f, 0.08f, 0.48f, 1.05f, -0.05f, 0.4f,
		-0.5f, -0.12f, 0.45f, 0.25f, -0.12f, 0.45f
	};

	private static Shader uiShader;

	// a cloud covering a box of size (metres, before the parent's scale) around mid (the parent's space), behind the
	// text: puffs in a grid over the box, a little past its edges, each slightly moved and sized so it reads as a cloud
	private static CloudBack MakeCloudBack(Transform parent, Vector2 size, Color tint, int queue, Vector2 mid = default)
	{
		HandVfx.FindCloudLook();
		CloudBack c = new CloudBack { Tint = tint };
		GameObject g = new GameObject("Cloud");
		g.layer = UiPass.Layer;
		c.T = g.transform;
		c.T.SetParent(parent, false);
		c.T.localPosition = new Vector3(mid.x, mid.y, 0.003f);
		uiShader ??= Shader.Find("UI/Default");
		Texture tex = HandVfx.CloudTexture;
		if (tex != null && uiShader != null)
		{
			c.Game = true;
			Vector4 tile = HandVfx.CloudTile;
			Color look = HandVfx.CloudColor;
			float d = Mathf.Clamp(Mathf.Min(size.x, size.y) * 1.1f, 0.04f, 0.12f);
			float step = d * 0.5f;
			int cols = Mathf.Max(1, Mathf.CeilToInt(size.x / step));
			int rows = Mathf.Max(1, Mathf.CeilToInt(size.y / step));
			int n = 0;
			for (int row = 0; row < rows; row++)
			{
				for (int col = 0; col < cols; col++, n++)
				{
				GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
				Object.Destroy(q.GetComponent<Collider>());
				q.name = "Puff";
				q.layer = UiPass.Layer;
				q.transform.SetParent(c.T, false);
				float x = cols == 1 ? 0f : Mathf.Lerp(-size.x * 0.5f, size.x * 0.5f, col / (float)(cols - 1));
				float y = rows == 1 ? 0f : Mathf.Lerp(-size.y * 0.5f, size.y * 0.5f, row / (float)(rows - 1));
				int k = (col * 37 + row * 11) % 5 - 2;
				float pd = d * (1f + k * 0.06f);
				// each a little nearer than the last, so they overlap the same way every frame
				q.transform.localPosition = new Vector3(x + k * d * 0.03f, y - k * d * 0.04f, -n * 0.0001f);
				q.transform.localScale = new Vector3(pd, pd, 1f);
				Material m = new Material(uiShader) { mainTexture = tex, renderQueue = queue };
				m.mainTextureScale = new Vector2(tile.x, tile.y);
				m.mainTextureOffset = new Vector2(tile.z, tile.w);
				m.color = new Color(tint.r * look.r, tint.g * look.g, tint.b * look.b, tint.a);
				m.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
				q.GetComponent<MeshRenderer>().sharedMaterial = m;
				c.Mats.Add(m);
				}
			}
			return c;
		}
		// our own until the game's has been seen
		c.T.localScale = new Vector3(size.x * 1.25f / 2.56f, size.y * 1.6f / 2.56f, 1f);
		SpriteRenderer r = g.AddComponent<SpriteRenderer>();
		r.sprite = Shapes.Cloud;
		if (uiShader != null)
		{
			Material m = new Material(uiShader) { renderQueue = queue, color = tint };
			m.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
			r.sharedMaterial = m;
			c.Mats.Add(m);
		}
		return c;
	}

	// the box the texts cover (their rendered text, in the parent's space), with a margin: what the cloud must cover
	private static Rect TextBox(Transform parent, params TMPro.TextMeshPro[] texts)
	{
		bool any = false;
		Rect r = default;
		foreach (TMPro.TextMeshPro t in texts)
		{
			if (t == null || string.IsNullOrEmpty(t.text))
			{
				continue;
			}
			t.ForceMeshUpdate();
			Bounds b = t.textBounds;
			if (b.size.x <= 0f)
			{
				continue;
			}
			Vector3 lp = t.transform.localPosition;
			Rect one = new Rect(lp.x + b.min.x, lp.y + b.min.y, b.size.x, b.size.y);
			r = any ? Rect.MinMaxRect(Mathf.Min(r.xMin, one.xMin), Mathf.Min(r.yMin, one.yMin), Mathf.Max(r.xMax, one.xMax), Mathf.Max(r.yMax, one.yMax)) : one;
			any = true;
		}
		if (!any)
		{
			return new Rect(-0.05f, -0.015f, 0.1f, 0.03f);
		}
		const float pad = 0.012f;
		return Rect.MinMaxRect(r.xMin - pad, r.yMin - pad, r.xMax + pad, r.yMax + pad);
	}

	// a cloud of that colour behind those texts, sized to them (the old one replaced)
	private static CloudBack CoverTexts(CloudBack old, Transform parent, Color tint, int queue, params TMPro.TextMeshPro[] texts)
	{
		if (old?.T != null && !old.T.WasCollected)
		{
			Object.Destroy(old.T.gameObject);
		}
		Rect box = TextBox(parent, texts);
		return MakeCloudBack(parent, box.size, tint, queue, box.center);
	}

	private static void FadeCloud(CloudBack c, float a)
	{
		if (c == null)
		{
			return;
		}
		foreach (Material m in c.Mats)
		{
			if (m != null)
			{
				Color k = m.color;
				k.a = c.Tint.a * a;
				m.color = k;
			}
		}
	}

	// a text drawn over everything (TextMeshPro reads unity_GUIZTestMode)
	private static void OnTop(TMPro.TextMeshPro t, int queue)
	{
		Material tm = t.fontMaterial;
		tm.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
		tm.renderQueue = queue;
	}
}
