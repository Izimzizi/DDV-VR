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

	// a cloud of size (metres, before the parent's scale) behind the text at the parent's origin
	private static CloudBack MakeCloudBack(Transform parent, Vector2 size, Color tint, int queue)
	{
		HandVfx.FindCloudLook();
		CloudBack c = new CloudBack { Tint = tint };
		GameObject g = new GameObject("Cloud");
		g.layer = UiPass.Layer;
		c.T = g.transform;
		c.T.SetParent(parent, false);
		c.T.localPosition = Vector3.forward * 0.003f;
		uiShader ??= Shader.Find("UI/Default");
		Texture tex = HandVfx.CloudTexture;
		if (tex != null && uiShader != null)
		{
			c.Game = true;
			Vector4 tile = HandVfx.CloudTile;
			Color look = HandVfx.CloudColor;
			for (int i = 0; i < BackPuffs.Length; i += 3)
			{
				GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
				Object.Destroy(q.GetComponent<Collider>());
				q.name = "Puff";
				q.layer = UiPass.Layer;
				q.transform.SetParent(c.T, false);
				float d = BackPuffs[i + 2] * 2.4f * size.y;
				// each a little nearer than the last, so they overlap the same way every frame
				q.transform.localPosition = new Vector3(BackPuffs[i] * size.x / 3f, BackPuffs[i + 1] * size.y, i * 0.0001f);
				q.transform.localScale = new Vector3(d, d, 1f);
				Material m = new Material(uiShader) { mainTexture = tex, renderQueue = queue };
				m.mainTextureScale = new Vector2(tile.x, tile.y);
				m.mainTextureOffset = new Vector2(tile.z, tile.w);
				m.color = new Color(tint.r * look.r, tint.g * look.g, tint.b * look.b, tint.a);
				m.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
				q.GetComponent<MeshRenderer>().sharedMaterial = m;
				c.Mats.Add(m);
			}
			return c;
		}
		// our own until the game's has been seen
		c.T.localScale = new Vector3(size.x / 2.56f, size.y / 2.56f, 1f);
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
