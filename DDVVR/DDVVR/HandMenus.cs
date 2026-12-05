using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

// Menus you hold in your off hand ([UI] HandMenus): the inventory comes out of a backpack, the map is a paper map,
// the quest log and the other journal pages are an open book. The menu panel (VrScreen) follows your off hand,
// facing you, and you press it with the other hand's finger as always; the prop is drawn around it.
// The props are made of plain shapes, lit like the world.
internal static class HandMenus
{
	public enum Prop
	{
		None,
		Backpack,
		Map,
		Book
	}

	private static readonly Dictionary<string, Prop> menus = new Dictionary<string, Prop>
	{
		{ "InventoryMenu", Prop.Backpack },
		{ "InventorySideMenu", Prop.Backpack },
		{ "MapMenu", Prop.Map },
		{ "QuestLogMenu", Prop.Book },
		{ "CollectionMenu", Prop.Book },
		{ "DreamlightMenu", Prop.Book }
	};

	private static readonly Dictionary<Prop, Transform> props = new Dictionary<Prop, Transform>();
	private static readonly Dictionary<Prop, float> builtFor = new Dictionary<Prop, float>();
	private static Shader lit;
	private static bool smoothed;
	private static Vector3 pos;

	public static Prop For(string menu) => Plugin.HandMenus.Value && menu != null && menus.TryGetValue(menu, out Prop p) ? p : Prop.None;

	/// <summary>The panel's pose in holder space (real metres) for a menu held in the off hand.</summary>
	public static void Pose(VRRig rig, Transform holder, Vector3 head, Prop prop, float width, out Vector3 localPos, out Quaternion localRot)
	{
		Vector3 hand = holder.InverseTransformPoint(rig.OffHand.position);
		float h = width * VrScreen.Height / Mathf.Max(1, VrScreen.Width);
		// the hand holds the bottom edge of the map / book; the backpack hangs from the hand under the panel
		float lift = prop == Prop.Backpack ? h * 0.5f + 0.05f : h * 0.5f - 0.02f;
		Vector3 towards = head - hand;
		towards.y = 0f;
		towards = towards.sqrMagnitude > 1e-6f ? towards.normalized : Vector3.back;
		Vector3 want = hand + Vector3.up * lift + towards * 0.03f;
		// a little smoothing takes out the hand's tremble without lagging
		pos = smoothed ? Vector3.Lerp(pos, want, 1f - Mathf.Exp(-25f * Time.unscaledDeltaTime)) : want;
		smoothed = true;
		localPos = pos;
		Vector3 look = pos - head;
		localRot = Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : Vector3.forward, Vector3.up);
	}

	/// <summary>Once a frame after the panel is placed: the prop around it (None hides them).</summary>
	public static void Show(Prop prop, float width)
	{
		if (prop == Prop.None)
		{
			smoothed = false;
		}
		foreach (var kv in props)
		{
			if (kv.Value != null && !kv.Value.WasCollected && kv.Value.gameObject.activeSelf != (kv.Key == prop))
			{
				kv.Value.gameObject.SetActive(kv.Key == prop);
			}
		}
		Transform quad = VrScreen.Quad;
		if (prop == Prop.None || quad == null)
		{
			return;
		}
		float h = width * VrScreen.Height / Mathf.Max(1, VrScreen.Width);
		if (!props.TryGetValue(prop, out Transform t) || t == null || t.WasCollected)
		{
			props[prop] = t = Build(prop, width, h);
			builtFor[prop] = width;
			t.gameObject.SetActive(true);
		}
		t.position = quad.position;
		t.rotation = quad.rotation;
		float s = VRRig.S;
		// built for one panel size; the size setting may change while it is up
		float k = width / Mathf.Max(1e-4f, builtFor.TryGetValue(prop, out float b) ? b : width);
		t.localScale = new Vector3(s * k, s * k, s * k);
	}

	// ---- the props: x right, y up, z away from you; the panel is the plane z = 0 ----

	private static Transform Build(Prop prop, float w, float h)
	{
		GameObject root = new GameObject("VR_HandProp " + prop);
		Object.DontDestroyOnLoad(root);
		Transform r = root.transform;
		switch (prop)
		{
		case Prop.Backpack:
		{
			Color bag = new Color(0.42f, 0.28f, 0.55f);
			Color dark = new Color(0.3f, 0.19f, 0.4f);
			float bw = Mathf.Min(w * 0.6f, 0.3f);
			float bottom = -h * 0.5f - 0.05f;
			Box(r, "Body", new Vector3(0f, bottom - 0.15f, 0.06f), new Vector3(bw, 0.3f, 0.16f), bag);
			Box(r, "Pocket", new Vector3(0f, bottom - 0.2f, -0.03f), new Vector3(bw * 0.7f, 0.13f, 0.04f), new Color(0.5f, 0.36f, 0.62f));
			Box(r, "Buckle", new Vector3(0f, bottom - 0.14f, -0.052f), new Vector3(0.03f, 0.025f, 0.006f), new Color(0.95f, 0.8f, 0.35f));
			// the flap thrown open behind, the panel rising out of the opening
			Transform flap = Box(r, "Flap", new Vector3(0f, bottom + 0.01f, 0.2f), new Vector3(bw, 0.012f, 0.16f), dark);
			flap.localRotation = Quaternion.Euler(-35f, 0f, 0f);
			Box(r, "Rim", new Vector3(0f, bottom, 0.06f), new Vector3(bw + 0.01f, 0.012f, 0.17f), dark);
			// the strap your hand holds
			Box(r, "Strap", new Vector3(0f, bottom + 0.035f, 0.02f), new Vector3(0.025f, 0.07f, 0.01f), dark);
			break;
		}
		case Prop.Map:
		{
			Color paper = new Color(0.88f, 0.8f, 0.62f);
			Box(r, "Paper", new Vector3(0f, 0f, 0.004f), new Vector3(w + 0.03f, h + 0.03f, 0.004f), paper);
			Roll(r, "LeftRoll", new Vector3(-w * 0.5f - 0.02f, 0f, 0f), h + 0.03f, 0.022f, new Color(0.8f, 0.72f, 0.54f));
			Roll(r, "RightRoll", new Vector3(w * 0.5f + 0.02f, 0f, 0f), h + 0.03f, 0.022f, new Color(0.8f, 0.72f, 0.54f));
			break;
		}
		case Prop.Book:
		{
			Box(r, "Cover", new Vector3(0f, 0f, 0.016f), new Vector3(w + 0.05f, h + 0.04f, 0.012f), new Color(0.45f, 0.18f, 0.2f));
			Box(r, "Pages", new Vector3(0f, 0f, 0.006f), new Vector3(w + 0.02f, h + 0.015f, 0.01f), new Color(0.95f, 0.92f, 0.82f));
			Box(r, "Spine", new Vector3(0f, 0f, 0.024f), new Vector3(0.03f, h + 0.04f, 0.012f), new Color(0.35f, 0.12f, 0.14f));
			Box(r, "Ribbon", new Vector3(w * 0.25f, -h * 0.5f - 0.03f, 0.003f), new Vector3(0.012f, 0.06f, 0.002f), new Color(0.95f, 0.78f, 0.3f));
			break;
		}
		}
		return r;
	}

	private static Transform Box(Transform parent, string name, Vector3 at, Vector3 size, Color color)
	{
		return Shape(PrimitiveType.Cube, parent, name, at, size, color);
	}

	private static void Roll(Transform parent, string name, Vector3 at, float length, float thick, Color color)
	{
		// Unity's cylinder stands along y, 2 units long
		Shape(PrimitiveType.Cylinder, parent, name, at, new Vector3(thick, length * 0.5f, thick), color);
	}

	private static Transform Shape(PrimitiveType type, Transform parent, string name, Vector3 at, Vector3 size, Color color)
	{
		GameObject g = GameObject.CreatePrimitive(type);
		Object.Destroy(g.GetComponent<Collider>());
		g.name = name;
		g.layer = 0;
		Transform t = g.transform;
		t.SetParent(parent, false);
		t.localPosition = at;
		t.localScale = size;
		MeshRenderer r = g.GetComponent<MeshRenderer>();
		r.material = Material(color);
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
		return t;
	}

	private static Material Material(Color color)
	{
		if (lit == null)
		{
			lit = Shader.Find("Universal Render Pipeline/Lit");
			if (lit == null)
			{
				lit = Shader.Find("Universal Render Pipeline/Simple Lit");
			}
			if (lit == null)
			{
				Plugin.L.LogInfo("Hand menus: no lit shader, the props are drawn flat");
			}
		}
		if (lit != null)
		{
			Material m = new Material(lit);
			m.SetColor("_BaseColor", color);
			m.color = color;
			return m;
		}
		return Util.MakeUnlitMaterial(color, 2000) ?? new Material(Canvas.GetDefaultCanvasMaterial()) { color = color };
	}
}
