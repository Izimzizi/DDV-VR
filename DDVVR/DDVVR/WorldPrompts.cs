using System;
using System.Collections.Generic;
using Mdl.Ui;
using UnityEngine;

namespace DDVVR;

// The game's floating prompts (InfoGizmo: interact button, progress circle, "locked", quest marks, speech) in
// the world at what they belong to ([UI] WorldPrompts).
//
// The game keeps them in its screen canvas "World" and moves them each frame to where their target is on the
// flat screen. Each one is taken into a world-space canvas of ours, in a holder of its own, and placed above its
// target (just before the frame is drawn, after the game moved it), facing you, the same size in your view at
// any distance. A prompt shows only when its target is near your character or you look right at it, and fades
// in and out. Your own character's prompts (in first person) sit by your main hand.
// Item pickers and pop-ups ([UI] ScreenOnlyPrompts) stay on the screen; while one is up the screen comes within
// reach (ScreenPlace), so it can be pressed.
internal static class WorldPrompts
{
	private sealed class Prompt
	{
		public InfoGizmo G;
		public RectTransform Holder;
		public CanvasGroup Group;
		public float Alpha;
		public float Top = float.NaN;
	}

	private static Canvas canvas;
	private static Canvas world;
	private static readonly Dictionary<IntPtr, Prompt> prompts = new Dictionary<IntPtr, Prompt>();
	private static readonly Dictionary<IntPtr, string> typeNames = new Dictionary<IntPtr, string>();
	private static readonly HashSet<string> logged = new HashSet<string>();
	private static float nextScan;
	private static bool hooked;
	private static int warns;

	public static bool Active => VRRig.Ready && Plugin.WorldPrompts.Value;

	/// <summary>An item picker / pop-up of the game is up on the screen.</summary>
	public static bool PickerUp { get; private set; }

	public static void Tick()
	{
		if (!hooked && VRRig.I != null)
		{
			hooked = true;
			VRRig.OnPoseUpdated += Place;
		}
		if (canvas != null && !canvas.WasCollected)
		{
			bool on = Active && !Game.MenuContext;
			if (canvas.enabled != on)
			{
				canvas.enabled = on;
			}
		}
		if (!Active)
		{
			PickerUp = false;
			return;
		}
		if (Time.unscaledTime < nextScan)
		{
			return;
		}
		nextScan = Time.unscaledTime + 0.3f;
		try
		{
			Scan();
		}
		catch (Exception ex)
		{
			if (warns++ < 5)
			{
				Plugin.L.LogWarning("World prompts: " + ex.Message);
			}
		}
	}

	private static void Ensure()
	{
		if (canvas != null && !canvas.WasCollected)
		{
			return;
		}
		GameObject go = new GameObject("VR_WorldPrompts");
		UnityEngine.Object.DontDestroyOnLoad(go);
		go.layer = 5;
		canvas = go.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.WorldSpace;
		canvas.sortingOrder = 100;
		VrScreen.Own(canvas);
		prompts.Clear();
	}

	// The game's screen canvas that holds its prompts.
	private static Canvas World()
	{
		if (world != null && !world.WasCollected)
		{
			return world;
		}
		world = null;
		foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
		{
			if (c != null && c.isRootCanvas && c.name == "World" && c.transform.parent != null && c.transform.parent.name == "UiRoot")
			{
				world = c;
				break;
			}
		}
		return world;
	}

	private static string TypeOf(InfoGizmo g)
	{
		if (!typeNames.TryGetValue(g.Pointer, out string n))
		{
			n = g.GetIl2CppType().Name;
			if (typeNames.Count > 2000)
			{
				typeNames.Clear();
			}
			typeNames[g.Pointer] = n;
		}
		return n;
	}

	private static bool ScreenOnly(string type)
	{
		foreach (string part in (Plugin.ScreenOnlyPrompts.Value ?? "").Split(','))
		{
			string p = part.Trim();
			if (p.Length > 0 && type.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return true;
			}
		}
		return false;
	}

	private static void Scan()
	{
		Ensure();
		// prompts that are gone, or that the game took back
		List<IntPtr> gone = null;
		foreach (var e in prompts)
		{
			Prompt p = e.Value;
			if (p.G == null || p.G.WasCollected || p.Holder == null || p.Holder.WasCollected || p.G.transform.parent == null || p.G.transform.parent.Pointer != p.Holder.Pointer)
			{
				(gone ??= new List<IntPtr>()).Add(e.Key);
			}
		}
		if (gone != null)
		{
			foreach (IntPtr k in gone)
			{
				Prompt p = prompts[k];
				if (p.Holder != null && !p.Holder.WasCollected)
				{
					UnityEngine.Object.Destroy(p.Holder.gameObject);
				}
				prompts.Remove(k);
			}
		}

		bool picker = false;
		Canvas w = World();
		if (w == null)
		{
			PickerUp = false;
			return;
		}
		foreach (InfoGizmo g in w.GetComponentsInChildren<InfoGizmo>(false))
		{
			if (g == null || prompts.ContainsKey(g.Pointer))
			{
				continue;
			}
			string type = TypeOf(g);
			if (ScreenOnly(type))
			{
				picker = true;
				continue;
			}
			GameObject target = null;
			try
			{
				target = g.GetTarget();
			}
			catch
			{
			}
			// a prompt about another piece of UI stays where it is
			if (target == null || target.GetComponent<RectTransform>() != null)
			{
				continue;
			}
			Adopt(g, type, target);
		}
		PickerUp = picker;
	}

	private static void Adopt(InfoGizmo g, string type, GameObject target)
	{
		GameObject h = new GameObject("VR_Prompt");
		h.layer = 5;
		RectTransform holder = h.AddComponent<RectTransform>();
		holder.SetParent(canvas.transform, false);
		CanvasGroup group = h.AddComponent<CanvasGroup>();
		group.interactable = false;
		group.blocksRaycasts = false;
		group.alpha = 0f;
		RectTransform rt = g.GetComponent<RectTransform>();
		rt.SetParent(holder, false);
		rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
		rt.anchoredPosition3D = Vector3.zero;
		rt.localRotation = Quaternion.identity;
		rt.localScale = Vector3.one;
		prompts[g.Pointer] = new Prompt { G = g, Holder = holder, Group = group };
		if (logged.Add(type))
		{
			Plugin.L.LogInfo("World prompt: " + type + " placed in the world (over " + target.name + ")");
		}
	}

	// Just before the frame is drawn: every prompt above its target, faded by distance and gaze.
	private static void Place()
	{
		VRRig rig = VRRig.I;
		if (rig == null || prompts.Count == 0 || !Active)
		{
			return;
		}
		Vector3 eye = rig.Head.position;
		Vector3 look = rig.Head.forward;
		Transform me = Game.PlayerT;
		float s = VRRig.S;
		float fade = 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime);
		foreach (Prompt p in prompts.Values)
		{
			try
			{
				if (p.G == null || p.G.WasCollected || p.Holder == null || p.Holder.WasCollected)
				{
					continue;
				}
				GameObject target = p.G.isActiveAndEnabled ? p.G.GetTarget() : null;
				if (target == null)
				{
					p.Group.alpha = p.Alpha = 0f;
					continue;
				}
				Transform t = target.transform;
				p.G.GetComponent<RectTransform>().anchoredPosition3D = Vector3.zero;
				Vector3 pos;
				float size = Plugin.WorldPromptSize.Value;
				bool mine = Game.FirstPerson && me != null && t.IsChildOf(me);
				bool wanted;
				if (mine)
				{
					// your own character's prompt: by your main hand
					pos = rig.MainAim.position + Vector3.up * (0.12f * s);
					size *= 0.6f;
					wanted = true;
				}
				else
				{
					if (float.IsNaN(p.Top))
					{
						p.Top = TopOf(target);
					}
					Vector3 at = t.position;
					pos = new Vector3(at.x, at.y + p.Top + Plugin.WorldPromptHeight.Value, at.z) + Offset(p.G);
					wanted = Wanted(pos, eye, look, me);
				}
				p.Alpha = Mathf.Lerp(p.Alpha, wanted ? 1f : 0f, fade);
				p.Group.alpha = p.Alpha < 0.02f ? 0f : p.Alpha;
				if (p.Alpha < 0.02f)
				{
					continue;
				}
				Vector3 to = pos - eye;
				float dist = Mathf.Max(0.3f * s, to.magnitude);
				p.Holder.position = pos;
				if (to.sqrMagnitude > 1e-6f)
				{
					p.Holder.rotation = Quaternion.LookRotation(to, Vector3.up);
				}
				float k = size * dist;
				p.Holder.localScale = new Vector3(k, k, k);
			}
			catch (Exception ex)
			{
				if (warns++ < 10)
				{
					Plugin.L.LogWarning("World prompt: " + ex.Message);
				}
			}
		}
	}

	// Near your character (game units, so the same in the diorama), or right where you look.
	private static bool Wanted(Vector3 pos, Vector3 eye, Vector3 look, Transform me)
	{
		if (me != null)
		{
			Vector3 d = pos - me.position;
			d.y = 0f;
			if (d.magnitude < Plugin.PromptNear.Value)
			{
				return true;
			}
		}
		return Vector3.Angle(look, pos - eye) < Plugin.PromptLookAngle.Value;
	}

	private static Vector3 Offset(InfoGizmo g)
	{
		try
		{
			return g.TargetOffset;
		}
		catch
		{
			return Vector3.zero;
		}
	}

	// How far the target's top is above its position (its visible models, at most 4 units).
	private static float TopOf(GameObject target)
	{
		float top = 0f;
		try
		{
			float y = target.transform.position.y;
			foreach (Renderer r in target.GetComponentsInChildren<Renderer>())
			{
				if (r == null || !r.enabled || r.TryCast<ParticleSystemRenderer>() != null)
				{
					continue;
				}
				float h = r.bounds.max.y - y;
				if (h > top && h < 4f)
				{
					top = h;
				}
			}
		}
		catch
		{
		}
		return top;
	}
}
