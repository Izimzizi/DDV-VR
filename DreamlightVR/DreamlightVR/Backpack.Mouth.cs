using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// The bag's opening, our own (the game's bags have no lid or flap to open): a dark, soft-edged hole lying on the
// bag body's top face, with a warm glow around its rim that breathes while the bag is out. The items rise out of
// it (Backpack.Cloud.cs). In the world with the bag (layer 0), so the bag's own mesh hides what is behind it.
internal static partial class Backpack
{
	private static Transform mouth;
	private static Material glowMat;
	private static Sprite holeTex, rimTex;

	// where it lies on the bag (bag space: origin the handle)
	private static Vector3 mouthLocal = new Vector3(0f, -0.03f, 0f);

	/// <summary>The middle of the opening, in the world.</summary>
	private static Vector3 MouthWorld() => root != null && !root.WasCollected ? root.TransformPoint(mouthLocal) : BagCentre();

	private static void MakeMouth(Vector3 at, Vector2 size)
	{
		mouthLocal = at;
		if (model == null || model.WasCollected)
		{
			return;
		}
		// a disc, solid to 3/4 of its radius, then fading out; a ring, brightest just outside the disc's edge
		holeTex ??= Shapes.Make(128, (u, v) => (0.5f - new Vector2(u - 0.5f, v - 0.5f).magnitude) * 8f);
		rimTex ??= Shapes.Make(128, (u, v) => 1f - Mathf.Abs(new Vector2(u - 0.5f, v - 0.5f).magnitude - 0.36f) * 9f);
		GameObject g = new GameObject("Mouth");
		mouth = g.transform;
		mouth.SetParent(model, false);
		mouth.localPosition = at;
		// lying flat, facing up
		mouth.localRotation = Quaternion.Euler(90f, 0f, 0f);
		Flat(mouth, "Hole", holeTex, new Color(0.06f, 0.04f, 0.03f, 0.97f), size, 0f);
		glowMat = Flat(mouth, "Glow", rimTex, new Color(1f, 0.85f, 0.45f, 0.5f), size * 1.35f, 0.002f);
	}

	private static Material Flat(Transform parent, string name, Sprite tex, Color color, Vector2 size, float lift)
	{
		GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
		Object.Destroy(q.GetComponent<Collider>());
		q.name = name;
		q.layer = 0;
		q.transform.SetParent(parent, false);
		// (the quad's -z is up here)
		q.transform.localPosition = Vector3.back * lift;
		q.transform.localScale = new Vector3(size.x, size.y, 1f);
		MeshRenderer r = q.GetComponent<MeshRenderer>();
		Material m = new Material(Canvas.GetDefaultCanvasMaterial()) { mainTexture = tex.texture, color = color };
		r.material = m;
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
		return m;
	}

	private static void MouthTick()
	{
		if (glowMat == null || glowMat.WasCollected)
		{
			return;
		}
		Color c = glowMat.color;
		c.a = 0.4f + 0.15f * Mathf.Sin(Time.unscaledTime * 2.5f);
		glowMat.color = c;
	}
}
