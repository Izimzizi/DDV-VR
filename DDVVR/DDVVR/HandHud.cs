using System;
using System.Collections.Generic;
using System.Text;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.UI;

namespace DDVVR;

internal static class HandHud
{
	private class Part
	{
		public RectTransform T;

		public string Name;

		public int Order;
	}

	private static Canvas left;

	private static Canvas toolWheel;

	private static Canvas emoteWheel;

	private static Canvas toolButton;

	private static HandScreen toolScreen;

	private static HandScreen emoteScreen;

	private static readonly List<Graphic> hiddenHints = new List<Graphic>();

	private static CanvasGroup group;

	private static readonly List<Part> parts = new List<Part>();

	private static readonly HashSet<IntPtr> taken = new HashSet<IntPtr>();

	private static HudMenu hud;

	private static float nextScan;

	private static bool hooked;

	private static readonly Dictionary<IntPtr, RectTransform> wheelTaken = new Dictionary<IntPtr, RectTransform>();

	private static RectTransform toolWheelT;

	private static RectTransform emoteWheelT;

	private static RectTransform toolButtonT;

	private static readonly List<RectTransform> row = new List<RectTransform>();

	private static bool dumped;

	private static RectTransform toolActionT;

	public static bool WheelOpen
	{
		get
		{
			if (!(toolWheelT != null) || toolWheelT.WasCollected || !toolWheelT.gameObject.activeInHierarchy)
			{
				if (emoteWheelT != null && !emoteWheelT.WasCollected)
				{
					return emoteWheelT.gameObject.activeInHierarchy;
				}
				return false;
			}
			return true;
		}
	}

	public static bool Active
	{
		get
		{
			if (VRRig.Ready)
			{
				return Plugin.HandHud.Value;
			}
			return false;
		}
	}

	public static bool ToolWheelCentre(out Vector3 pos)
	{
		pos = Vector3.zero;
		if (toolScreen == null || !toolScreen.Alive || toolWheelT == null || toolWheelT.WasCollected || !toolWheelT.gameObject.activeInHierarchy)
		{
			return false;
		}
		pos = toolScreen.Quad.position;
		return true;
	}

	private static bool HudShown()
	{
		try
		{
			if (hud == null || hud.WasCollected || !hud.isActiveAndEnabled || Game.Paused || Game.PlayerT == null)
			{
				return false;
			}
			CanvasGroup contentCanvasGroup = hud._contentCanvasGroup;
			return (contentCanvasGroup == null || contentCanvasGroup.alpha > 0.05f) && (!Plugin.WristHud.Value || !Plugin.GesturesOn.Value || Gestures.WristLook);
		}
		catch
		{
			return false;
		}
	}

	public static bool IsOurs(Canvas c)
	{
		if (c == null)
		{
			return false;
		}
		Canvas[] array = new Canvas[4] { left, toolWheel, emoteWheel, toolButton };
		foreach (Canvas canvas in array)
		{
			if (canvas != null && !canvas.WasCollected && c.Pointer == canvas.Pointer)
			{
				return true;
			}
		}
		return false;
	}

	private static void Ensure()
	{
		if (left == null || left.WasCollected)
		{
			GameObject gameObject = new GameObject("VR_HandHud_Left");
			UnityEngine.Object.DontDestroyOnLoad(gameObject);
			gameObject.layer = 5;
			left = gameObject.AddComponent<Canvas>();
			left.renderMode = RenderMode.WorldSpace;
			left.sortingOrder = 200;
			gameObject.GetComponent<RectTransform>().sizeDelta = new Vector2(10f, 10f);
			group = gameObject.AddComponent<CanvasGroup>();
			group.interactable = false;
			group.blocksRaycasts = false;
			parts.Clear();
			taken.Clear();
		}
		if (toolScreen == null || !toolScreen.Alive)
		{
			toolScreen = new HandScreen("VR_ToolWheel", 0);
			toolWheel = toolScreen.Canvas;
			wheelTaken.Clear();
		}
		if (emoteScreen == null || !emoteScreen.Alive)
		{
			emoteScreen = new HandScreen("VR_EmoteWheel", 1);
			emoteWheel = emoteScreen.Canvas;
			wheelTaken.Clear();
		}
		if (toolButton == null || toolButton.WasCollected)
		{
			toolButton = Make("VR_ToolButton");
			wheelTaken.Clear();
		}
		if (!hooked)
		{
			hooked = true;
			VRRig.OnPoseUpdated += Place;
		}
	}

	private static Canvas Make(string name)
	{
		GameObject gameObject = new GameObject(name);
		UnityEngine.Object.DontDestroyOnLoad(gameObject);
		gameObject.layer = 5;
		Canvas canvas = gameObject.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.WorldSpace;
		canvas.sortingOrder = 210;
		gameObject.GetComponent<RectTransform>().sizeDelta = new Vector2(10f, 10f);
		return canvas;
	}

	private static RectTransform TakeRow(Transform tr, int slot)
	{
		if (tr == null)
		{
			return null;
		}
		RectTransform component = tr.GetComponent<RectTransform>();
		if (component == null)
		{
			return null;
		}
		if (!wheelTaken.ContainsKey(component.Pointer) || component.parent == null || component.parent.Pointer != toolButton.transform.Pointer)
		{
			string text = ((component.parent != null) ? Util.Path(component.parent) : "-");
			Vector2 size = component.rect.size;
			component.SetParent(toolButton.transform, worldPositionStays: false);
			Vector2 anchorMin = (component.anchorMax = new Vector2(0.5f, 0.5f));
			component.anchorMin = anchorMin;
			component.pivot = new Vector2(0.5f, 0.5f);
			if (size.x > 1f && size.y > 1f)
			{
				component.sizeDelta = size;
			}
			component.localRotation = Quaternion.identity;
			component.localScale = Vector3.one;
			wheelTaken[component.Pointer] = component;
			Plugin.L.LogInfo("Hand HUD: " + tr.name + " (" + size.ToString("F0") + " px, was under " + text + ") now in the right-hand row");
		}
		while (row.Count <= slot)
		{
			row.Add(null);
		}
		row[slot] = component;
		try
		{
			foreach (Graphic g in component.GetComponentsInChildren<Graphic>(includeInactive: true))
			{
				if (g == null)
				{
					continue;
				}
				bool flag = false;
				Transform transform = g.transform;
				while (transform != null && transform.Pointer != component.Pointer)
				{
					string text2 = transform.name.ToLowerInvariant();
					if (text2.Contains("shortcut") || text2.Contains("touchregion") || text2.Contains("hint"))
					{
						flag = true;
						break;
					}
					transform = transform.parent;
				}
				if (!flag)
				{
					try
					{
						flag = g.GetComponentInParent<ShortcutIndicator>() != null;
					}
					catch
					{
					}
				}
				if (flag && !hiddenHints.Exists((Graphic h) => h.Pointer == g.Pointer))
				{
					hiddenHints.Add(g);
				}
			}
		}
		catch
		{
		}
		return component;
	}

	private static Transform FindByPath(Transform root, string parent, string name)
	{
		foreach (Transform componentsInChild in root.GetComponentsInChildren<Transform>(includeInactive: true))
		{
			if (componentsInChild != null && componentsInChild.name == name && componentsInChild.parent != null && componentsInChild.parent.name == parent)
			{
				return componentsInChild;
			}
		}
		return null;
	}

	private static RectTransform TakeBelow(Transform tr)
	{
		RectTransform component = tr.GetComponent<RectTransform>();
		if (component == null)
		{
			return null;
		}
		if (wheelTaken.ContainsKey(component.Pointer) && component.parent != null && component.parent.Pointer == toolButton.transform.Pointer)
		{
			return component;
		}
		string text = ((component.parent != null) ? Util.Path(component.parent) : "-");
		component.SetParent(toolButton.transform, worldPositionStays: false);
		Vector2 anchorMin = (component.anchorMax = new Vector2(0.5f, 0.5f));
		component.anchorMin = anchorMin;
		component.pivot = new Vector2(0.5f, 1f);
		component.localRotation = Quaternion.identity;
		component.localScale = Vector3.one;
		wheelTaken[component.Pointer] = component;
		Plugin.L.LogInfo("Hand HUD: " + tr.name + " (was under " + text + ") now under the right-hand icons");
		StringBuilder stringBuilder = new StringBuilder("Tool action hint parts:");
		foreach (RectTransform componentsInChild in component.GetComponentsInChildren<RectTransform>(includeInactive: true))
		{
			if (!(componentsInChild == null))
			{
				Vector3 localEulerAngles = componentsInChild.localEulerAngles;
				Vector3 localScale = componentsInChild.localScale;
				stringBuilder.Append("\n  ").Append(componentsInChild.name).Append(" rot ")
					.Append(localEulerAngles.ToString("F0"))
					.Append(" scale ")
					.Append(localScale.ToString("F2"))
					.Append(" size ")
					.Append(componentsInChild.rect.size.ToString("F0"));
				if (componentsInChild.Pointer != component.Pointer && (Mathf.Abs(Mathf.DeltaAngle(localEulerAngles.y, 0f)) > 1f || Mathf.Abs(Mathf.DeltaAngle(localEulerAngles.x, 0f)) > 1f))
				{
					componentsInChild.localRotation = Quaternion.Euler(0f, 0f, localEulerAngles.z);
				}
				if (localScale.x < 0f || localScale.y < 0f)
				{
					componentsInChild.localScale = new Vector3(Mathf.Abs(localScale.x), Mathf.Abs(localScale.y), Mathf.Abs(localScale.z));
				}
			}
		}
		Plugin.L.LogInfo(stringBuilder.ToString());
		return component;
	}

	private static Transform FindBackpack(Transform root)
	{
		foreach (Transform componentsInChild in root.GetComponentsInChildren<Transform>(includeInactive: true))
		{
			if (componentsInChild == null || componentsInChild.name.ToLowerInvariant() != "inventorybutton" || componentsInChild.parent == null || componentsInChild.parent.name != "Buttons")
			{
				continue;
			}
			RectTransform component = componentsInChild.GetComponent<RectTransform>();
			if (!(component == null))
			{
				Vector2 size = component.rect.size;
				if (!(size.x < 20f) && !(size.x > 400f) && !(size.y > 400f))
				{
					return componentsInChild;
				}
			}
		}
		return null;
	}

	private static void Dump(Transform root)
	{
		StringBuilder sb;
		if (!dumped)
		{
			dumped = true;
			sb = new StringBuilder("HUD parts (for placing on the hands):");
			Walk(root, 0);
			Plugin.L.LogInfo(sb.ToString());
		}
		void Walk(Transform t, int depth)
		{
			if (depth <= 3)
			{
				for (int i = 0; i < t.childCount; i++)
				{
					Transform child = t.GetChild(i);
					RectTransform component = child.GetComponent<RectTransform>();
					sb.Append("\n  ").Append(new string(' ', depth * 2)).Append(child.name)
						.Append(child.gameObject.activeSelf ? "" : " (off)");
					if (component != null)
					{
						sb.Append(' ').Append(component.rect.size.ToString("F0"));
					}
					Walk(child, depth + 1);
				}
			}
		}
	}

	private static RectTransform TakeCentred(Component c, Canvas onto)
	{
		if (c == null)
		{
			return null;
		}
		RectTransform component = c.GetComponent<RectTransform>();
		if (component == null)
		{
			return null;
		}
		if (wheelTaken.ContainsKey(component.Pointer) && component.parent != null && component.parent.Pointer == onto.transform.Pointer)
		{
			return component;
		}
		string text = ((component.parent != null) ? Util.Path(component.parent) : "-");
		Vector2 size = component.rect.size;
		component.SetParent(onto.transform, worldPositionStays: false);
		Vector2 anchorMin = (component.anchorMax = new Vector2(0.5f, 0.5f));
		component.anchorMin = anchorMin;
		component.pivot = new Vector2(0.5f, 0.5f);
		if (size.x > 1f && size.y > 1f)
		{
			component.sizeDelta = size;
		}
		component.anchoredPosition = Vector2.zero;
		component.localRotation = Quaternion.identity;
		component.localScale = Vector3.one;
		wheelTaken[component.Pointer] = component;
		Plugin.L.LogInfo("Hand HUD: " + c.GetIl2CppType().Name + " (" + size.ToString("F0") + " px, was under " + text + ") now at " + onto.name);
		return component;
	}

	private static void Take(Component c, int order)
	{
		if (c == null)
		{
			return;
		}
		RectTransform component = c.GetComponent<RectTransform>();
		if (!(component == null) && !taken.Contains(component.Pointer))
		{
			string text = ((component.parent != null) ? Util.Path(component.parent) : "-");
			Vector2 size = component.rect.size;
			component.SetParent(left.transform, worldPositionStays: false);
			Vector2 anchorMin = (component.anchorMax = new Vector2(0.5f, 0.5f));
			component.anchorMin = anchorMin;
			component.pivot = new Vector2(0.5f, 0f);
			component.sizeDelta = size;
			component.localRotation = Quaternion.identity;
			component.localScale = Vector3.one;
			taken.Add(component.Pointer);
			parts.Add(new Part
			{
				T = component,
				Name = c.GetIl2CppType().Name,
				Order = order
			});
			parts.Sort((Part a, Part b) => a.Order.CompareTo(b.Order));
			Plugin.L.LogInfo("Hand HUD: " + c.GetIl2CppType().Name + " (" + size.ToString("F0") + " px, was under " + text + ") now on the left hand");
		}
	}

	public static void Tick()
	{
		if (!Active)
		{
			if (left != null && !left.WasCollected && left.enabled)
			{
				left.enabled = false;
			}
			return;
		}
		Ensure();
		bool flag = HudShown();
		if (left.enabled != flag)
		{
			left.enabled = flag;
		}
		bool flag2 = VRRig.Ready && Plugin.HandWheels.Value && !Game.Paused && !SettingsMenu.Open;
		toolScreen.Show(flag2 && toolWheelT != null && !toolWheelT.WasCollected && toolWheelT.gameObject.activeInHierarchy);
		emoteScreen.Show(flag2 && emoteWheelT != null && !emoteWheelT.WasCollected && emoteWheelT.gameObject.activeInHierarchy);
		bool flag3 = flag2 && HudShown();
		if (toolButton.enabled != flag3)
		{
			toolButton.enabled = flag3;
		}
		try
		{
			float alpha = 1f;
			if (hud != null && !hud.WasCollected)
			{
				if (!hud.isActiveAndEnabled)
				{
					alpha = 0f;
				}
				else
				{
					CanvasGroup contentCanvasGroup = hud._contentCanvasGroup;
					if (contentCanvasGroup != null)
					{
						alpha = contentCanvasGroup.alpha;
					}
				}
			}
			group.alpha = alpha;
		}
		catch
		{
		}
		if (Time.unscaledTime < nextScan)
		{
			return;
		}
		nextScan = Time.unscaledTime + 1f;
		parts.RemoveAll((Part p) => p.T == null || p.T.WasCollected);
		try
		{
			if (hud == null || hud.WasCollected)
			{
				hud = null;
				foreach (HudMenu item in UnityEngine.Object.FindObjectsByType<HudMenu>(FindObjectsSortMode.None))
				{
					if (item != null)
					{
						hud = item;
						break;
					}
				}
			}
			if (hud == null)
			{
				return;
			}
			Take(hud._manaBar, 0);
			Take(hud._questTracker, 1);
			Transform transform = FindByPath(hud.transform, "Buttons", "MainMenuButton");
			if (transform != null)
			{
				Take(transform, 2);
			}
			if (Plugin.HandWheels.Value)
			{
				toolWheelT = TakeCentred(hud._radialToolMenu, toolWheel);
				emoteWheelT = TakeCentred(hud._radialEmoteMenu, emoteWheel);
				GameObject emoteButton = hud._emoteButton;
				TakeRow((emoteButton != null) ? emoteButton.transform : null, 0);
				toolButtonT = TakeRow((hud._toolButton != null) ? hud._toolButton.transform : null, 1);
				try
				{
					Dump(hud.transform);
				}
				catch
				{
				}
				Transform transform2 = FindBackpack(hud.transform);
				if (transform2 != null)
				{
					TakeRow(transform2, 2);
				}
				Transform transform3 = FindByPath(hud.transform, "BottomLeftCorner", "SprintBuffShortcut");
				if (transform3 != null)
				{
					TakeRow(transform3, 3);
				}
				Transform transform4 = FindByPath(hud.transform, "BottomLeftCorner", "InteractionToolAction");
				if (transform4 != null)
				{
					toolActionT = TakeBelow(transform4);
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.Verbose("Hand HUD: " + ex.Message);
		}
	}

	private static void Layout()
	{
		float num = 0f;
		foreach (Part part in parts)
		{
			if (!(part.T == null) && !part.T.WasCollected && part.T.gameObject.activeInHierarchy)
			{
				part.T.anchoredPosition = new Vector2(0f, num);
				num += part.T.rect.height + 8f;
			}
		}
	}

	private static void Place()
	{
		if (!Active || left == null || left.WasCollected)
		{
			return;
		}
		VRRig i = VRRig.I;
		if (i == null || !i.TrackingValid)
		{
			return;
		}
		Layout();
		// sizes and offsets are real metres: times the view's scale (the diorama is much bigger than life)
		float sc = VRRig.S;
		float value = Plugin.HandHudScale.Value * sc;
		Vector3 position = i.Head.position;
		Transform offAim = i.OffAim;
		Vector3 vector = Plugin.Vec(Plugin.HandHudLeftOffset.Value) * sc;
		Vector3 pos = offAim.position + offAim.rotation * new Vector3(vector.x, 0f, vector.z) + Vector3.up * vector.y;
		Face(left.transform, pos, position, value);
		if (!Plugin.HandWheels.Value)
		{
			return;
		}
		_ = Plugin.HandWheelScale.Value;
		Vector3 vector2 = Plugin.Vec(Plugin.HandWheelOffset.Value) * sc;
		Transform mainAim = i.MainAim;
		toolScreen.Place(mainAim.position + Vector3.up * vector2.y + head2(i, mainAim.position) * vector2.z, position, Plugin.HandWheelSize.Value * sc);
		emoteScreen.Place(offAim.position + Vector3.up * vector2.y + head2(i, offAim.position) * vector2.z, position, Plugin.HandWheelSize.Value * sc);
		for (int num = hiddenHints.Count - 1; num >= 0; num--)
		{
			Graphic graphic = hiddenHints[num];
			if (graphic == null || graphic.WasCollected)
			{
				hiddenHints.RemoveAt(num);
			}
			else if (graphic.enabled)
			{
				graphic.enabled = false;
			}
		}
		Vector3 vector3 = Plugin.Vec(Plugin.HandHudRightOffset.Value) * sc;
		Face(toolButton.transform, mainAim.position + mainAim.rotation * new Vector3(vector3.x, 0f, vector3.z) + Vector3.up * vector3.y, position, value * Plugin.HandHudRightScale.Value);
		float num2 = 0f;
		foreach (RectTransform item in row)
		{
			if (item != null && !item.WasCollected)
			{
				num2 = Mathf.Max(num2, item.rect.height);
			}
		}
		if (toolActionT != null && !toolActionT.WasCollected)
		{
			toolActionT.anchoredPosition = new Vector2(0f, (0f - num2) * 0.5f - 10f);
		}
		if (toolWheelT != null && !toolWheelT.WasCollected)
		{
			toolWheelT.anchoredPosition = Vector2.zero;
		}
		if (emoteWheelT != null && !emoteWheelT.WasCollected)
		{
			emoteWheelT.anchoredPosition = Vector2.zero;
		}
		float num3 = 0f;
		foreach (RectTransform item2 in row)
		{
			if (item2 != null && !item2.WasCollected)
			{
				num3 += item2.rect.width + 12f;
			}
		}
		float num4 = (0f - num3) * 0.5f;
		foreach (RectTransform item3 in row)
		{
			if (!(item3 == null) && !item3.WasCollected)
			{
				float width = item3.rect.width;
				item3.anchoredPosition = new Vector2(num4 + width * 0.5f, 0f);
				num4 += width + 12f;
			}
		}
	}

	private static Vector3 head2(VRRig rig, Vector3 p)
	{
		Vector3 vector = rig.Head.position - p;
		vector.y = 0f;
		if (!(vector.sqrMagnitude > 0.0001f))
		{
			return Vector3.zero;
		}
		return vector.normalized;
	}

	private static void Face(Transform t, Vector3 pos, Vector3 head, float s)
	{
		t.position = pos;
		Vector3 forward = pos - head;
		if (forward.sqrMagnitude > 0.0001f)
		{
			t.rotation = Quaternion.LookRotation(forward, Vector3.up);
		}
		t.localScale = new Vector3(s, s, s);
	}
}
