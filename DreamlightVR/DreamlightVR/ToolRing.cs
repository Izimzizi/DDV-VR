using System;
using System.Collections.Generic;
using Mdl.Avatar;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// The tool wheel as a ring of the real tools around your hand ([UI] ToolRing).
//
// Holding the tool button opens the game's tool wheel (RadialToolMenu) as always. While it is open, a ring of
// your tools floats around where your main hand was when it opened, standing towards you, each tool on a faint
// disc in the same place as on the game's flat wheel (so the stick still points at the same one). Reach into a
// tool to pick it (it grows and turns, a short buzz); let go of the button and the game equips it, as with the
// stick. The flat wheel is hidden meanwhile. The models are copies of the meshes of the game's own tool objects
// (the game keeps every tool you own loaded); a tool with no model shows the wheel's icon instead.
// The emote wheel stays the game's flat wheel. The tool cloud of the game sits in the ring's middle (HeldItem).
internal static class ToolRing
{
	private sealed class Model
	{
		public int Slot;
		public Toolbox.ToolType Type;
		public Transform T;
		public Transform Inner;
		public MeshRenderer Disc;
		public float Grow;
	}

	private static HudMenu hudRoot;
	private static float findAt;
	private static RadialToolMenu tools;
	private static RadialEmoteMenu emotes;
	private static Transform ring;
	private static readonly List<Model> models = new List<Model>();
	private static readonly List<CanvasGroup> flat = new List<CanvasGroup>();
	private static Material discMat;
	private static bool open;
	private static bool hooked;
	private static int hovered = -1;
	private static int warns;

	public static bool Active => VRRig.Ready && Plugin.ToolRing.Value;

	/// <summary>The game's tool or emote wheel is up.</summary>
	public static bool WheelOpen => Visible(tools) || Visible(emotes);

	/// <summary>The middle of the ring while it is up.</summary>
	public static bool Centre(out Vector3 pos)
	{
		pos = Vector3.zero;
		if (!open || ring == null || ring.WasCollected)
		{
			return false;
		}
		pos = ring.position;
		return true;
	}

	private static bool Visible(RadialMenu m)
	{
		try
		{
			return m != null && !m.WasCollected && m.isActiveAndEnabled && m.IsVisible;
		}
		catch
		{
			return false;
		}
	}

	public static void Tick()
	{
		if (VRRig.I != null && !hooked)
		{
			hooked = true;
			VRRig.PoseUpdated += Place;
		}
		Find();
		bool want = Active && Visible(tools) && !tools._isHiding;
		if (want == open)
		{
			return;
		}
		try
		{
			if (want)
			{
				Open();
			}
			else
			{
				Close();
			}
		}
		catch (Exception ex)
		{
			if (warns++ < 5)
			{
				Plugin.L.LogWarning("Tool ring: " + ex);
			}
			Close();
		}
	}

	// the HUD's wheels: looked for while there is none (at most once a second)
	private static void Find()
	{
		if (hudRoot != null && !hudRoot.WasCollected)
		{
			return;
		}
		tools = null;
		emotes = null;
		if (Time.unscaledTime < findAt)
		{
			return;
		}
		findAt = Time.unscaledTime + 1f;
		foreach (HudMenu h in UnityEngine.Object.FindObjectsByType<HudMenu>(FindObjectsSortMode.None))
		{
			if (h != null)
			{
				hudRoot = h;
				tools = h._radialToolMenu;
				emotes = h._radialEmoteMenu;
				return;
			}
		}
	}

	private static void Open()
	{
		VRRig rig = VRRig.I;
		if (rig == null || rig.MainHand == null)
		{
			return;
		}
		open = true;
		hovered = -1;
		Clear();
		GameObject go = new GameObject("VR_ToolRing");
		ring = go.transform;
		// in the rig's space, so it stays put around you while you reach (the rig's scale makes its units metres)
		ring.SetParent(rig.Holder, false);
		Vector3 centre = rig.MainHand.position;
		Vector3 look = centre - rig.Head.position;
		ring.position = centre;
		ring.rotation = Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : rig.Head.forward, Vector3.up);
		ring.localScale = Vector3.one;

		Toolbox box = Game.LocalPlayer?.Toolbox;
		var slots = tools._slots;
		float radius = Plugin.ToolRingRadius.Value;
		float size = Plugin.ToolRingModelSize.Value;
		for (int i = 0; i < slots.Length; i++)
		{
			var slot = slots[i];
			if (!slot.Available)
			{
				continue;
			}
			var type = tools.SlotToolType(i);
			Vector2 dir = Vector2.zero;
			try
			{
				dir = slot.Icon != null ? slot.Icon.rectTransform.anchoredPosition : Vector2.zero;
			}
			catch
			{
			}
			if (dir.sqrMagnitude < 1f)
			{
				float a = slot.Angle * Mathf.Deg2Rad;
				dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
			}
			dir.Normalize();
			Model m = new Model { Slot = i, Type = type };
			GameObject holder = new GameObject("Slot " + type);
			m.T = holder.transform;
			m.T.SetParent(ring, false);
			m.T.localPosition = new Vector3(dir.x, dir.y, 0f) * radius;
			m.Disc = Disc(m.T, size * 1.4f);
			Tool tool = null;
			try
			{
				if (box != null && box.toolsByType.ContainsKey(type))
				{
					tool = box.toolsByType[type];
				}
			}
			catch
			{
			}
			m.Inner = tool != null ? Copy(tool, m.T, size) : null;
			if (m.Inner == null)
			{
				m.Inner = Icon(slot.Icon?.texture, m.T, size);
			}
			models.Add(m);
		}
		// the flat wheel stays working (stick, commit) but is not drawn
		flat.Clear();
		foreach (RectTransform part in new[] { tools._backgrounds, tools._icons, tools._highlight, tools._shortcuts })
		{
			if (part == null)
			{
				continue;
			}
			CanvasGroup g = part.GetComponent<CanvasGroup>() ?? part.gameObject.AddComponent<CanvasGroup>();
			g.alpha = 0f;
			flat.Add(g);
		}
		Plugin.Verbose("Tool ring: " + models.Count + " tools");
	}

	private static void Close()
	{
		open = false;
		Clear();
		foreach (CanvasGroup g in flat)
		{
			if (g != null && !g.WasCollected)
			{
				g.alpha = 1f;
			}
		}
		flat.Clear();
	}

	private static void Clear()
	{
		models.Clear();
		if (ring != null && !ring.WasCollected)
		{
			UnityEngine.Object.Destroy(ring.gameObject);
		}
		ring = null;
	}

	// Just before the frame is drawn: what the hand is in picks the tool, the picked one grows and turns.
	private static void Place()
	{
		if (!open || ring == null || ring.WasCollected || models.Count == 0)
		{
			return;
		}
		try
		{
			VRRig rig = VRRig.I;
			Vector3 hand = rig.MainHand.position;
			float s = VRRig.S;
			float reach = Plugin.ToolRingModelSize.Value * 0.9f * s;
			Model near = null;
			float best = float.MaxValue;
			foreach (Model m in models)
			{
				float d = (m.T.position - hand).magnitude;
				if (d < best)
				{
					best = d;
					near = m;
				}
			}
			if (near != null && best < reach && near.Slot != hovered)
			{
				hovered = near.Slot;
				if (tools._selectedSlot != near.Slot)
				{
					tools.SelectTool(near.Type);
				}
				Controls.Haptic(Hand.Main, 0.35f, 0.03f);
			}
			else if (near == null || best >= reach * 1.3f)
			{
				hovered = -1;
			}
			int selected = tools._selectedSlot;
			float dt = Time.unscaledDeltaTime;
			foreach (Model m in models)
			{
				bool on = m.Slot == selected;
				m.Grow = Mathf.MoveTowards(m.Grow, on ? 1f : 0f, dt * 6f);
				float k = 1f + 0.35f * m.Grow;
				m.T.localScale = new Vector3(k, k, k);
				if (on && m.Inner != null)
				{
					m.Inner.localRotation = Quaternion.Euler(0f, 90f * dt, 0f) * m.Inner.localRotation;
				}
				if (m.Disc != null)
				{
					m.Disc.material.color = new Color(1f, 1f, 1f, 0.15f + 0.35f * m.Grow);
				}
			}
		}
		catch (Exception ex)
		{
			if (warns++ < 5)
			{
				Plugin.L.LogWarning("Tool ring: " + ex.Message);
			}
		}
	}

	// ---- models ----

	private static MeshRenderer Disc(Transform parent, float size)
	{
		GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
		UnityEngine.Object.Destroy(q.GetComponent<Collider>());
		q.name = "Disc";
		q.layer = UiPass.Layer;
		q.transform.SetParent(parent, false);
		q.transform.localPosition = new Vector3(0f, 0f, size * 0.3f);
		q.transform.localScale = new Vector3(size, size, 1f);
		discMat ??= new Material(Canvas.GetDefaultCanvasMaterial()) { mainTexture = Shapes.Circle.texture };
		MeshRenderer r = q.GetComponent<MeshRenderer>();
		r.material = new Material(discMat);
		r.material.color = new Color(1f, 1f, 1f, 0.15f);
		UiPass.DepthTested(r.material);
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
		return r;
	}

	private static Transform Icon(Texture tex, Transform parent, float size)
	{
		if (tex == null)
		{
			return null;
		}
		GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
		UnityEngine.Object.Destroy(q.GetComponent<Collider>());
		q.name = "Icon";
		q.layer = UiPass.Layer;
		q.transform.SetParent(parent, false);
		q.transform.localScale = new Vector3(size, size, 1f);
		MeshRenderer r = q.GetComponent<MeshRenderer>();
		r.material = new Material(Canvas.GetDefaultCanvasMaterial()) { mainTexture = tex };
		UiPass.DepthTested(r.material);
		r.shadowCastingMode = ShadowCastingMode.Off;
		return q.transform;
	}

	// A still copy of a tool's meshes, centred and sized to fit a cube of the given side.
	private static Transform Copy(Tool tool, Transform parent, float size)
	{
		GameObject inner = new GameObject("Model");
		Transform t = inner.transform;
		t.SetParent(parent, false);
		GameObject body = new GameObject("Meshes");
		body.transform.SetParent(t, false);
		Matrix4x4 toTool = tool.transform.worldToLocalMatrix;
		Bounds bounds = default;
		bool any = false;
		foreach (MeshRenderer mr in tool.GetComponentsInChildren<MeshRenderer>(true))
		{
			MeshFilter mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
			if (mf == null || mf.sharedMesh == null)
			{
				continue;
			}
			Add(body.transform, mf.sharedMesh, mr.sharedMaterials, toTool * mr.transform.localToWorldMatrix, ref bounds, ref any);
		}
		foreach (SkinnedMeshRenderer sr in tool.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (sr == null || sr.sharedMesh == null)
			{
				continue;
			}
			Mesh baked = new Mesh();
			sr.BakeMesh(baked, true);
			Add(body.transform, baked, sr.sharedMaterials, toTool * Matrix4x4.TRS(sr.transform.position, sr.transform.rotation, Vector3.one), ref bounds, ref any);
		}
		if (!any)
		{
			UnityEngine.Object.Destroy(inner);
			return null;
		}
		float k = size / Mathf.Max(1e-4f, Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z)));
		body.transform.localScale = new Vector3(k, k, k);
		body.transform.localPosition = -bounds.center * k;
		return t;
	}

	private static void Add(Transform parent, Mesh mesh, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material> mats, Matrix4x4 m, ref Bounds bounds, ref bool any)
	{
		GameObject g = new GameObject(mesh.name);
		g.layer = 0;
		Transform t = g.transform;
		t.SetParent(parent, false);
		t.localPosition = m.GetColumn(3);
		t.localRotation = m.rotation;
		t.localScale = m.lossyScale;
		g.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer r = g.AddComponent<MeshRenderer>();
		r.sharedMaterials = mats;
		r.shadowCastingMode = ShadowCastingMode.Off;
		r.receiveShadows = false;
		Bounds b = mesh.bounds;
		for (int i = 0; i < 8; i++)
		{
			Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
			Vector3 p = m.MultiplyPoint3x4(c);
			if (!any)
			{
				bounds = new Bounds(p, Vector3.zero);
				any = true;
			}
			else
			{
				bounds.Encapsulate(p);
			}
		}
	}
}
