using System;
using System.Collections.Generic;
using Mdl.Ui;
using UnityEngine;

namespace DDVVR;

internal static class WorldIcons
{
	private static Canvas canvas;

	private static readonly List<InfoGizmo> gizmos = new List<InfoGizmo>();

	private static readonly HashSet<IntPtr> logged = new HashSet<IntPtr>();

	private static readonly Dictionary<IntPtr, float> tops = new Dictionary<IntPtr, float>();

	private static float nextScan;

	// gizmo type names by object (the type lookup goes through the game's reflection)
	private static readonly System.Collections.Generic.Dictionary<IntPtr, string> typeNames = new System.Collections.Generic.Dictionary<IntPtr, string>();

	private static float nextCountLog;

	private static int countLogs;

	private static int logs;

	private static bool hooked;

	private static readonly HashSet<string> screenLogged = new HashSet<string>();

	private static HandScreen picker;

	private static readonly List<RectTransform> pickerParts = new List<RectTransform>();

	private static readonly Dictionary<IntPtr, bool> isChar = new Dictionary<IntPtr, bool>();

	public static bool Active
	{
		get
		{
			if (VRRig.Ready)
			{
				return Plugin.WorldPrompts.Value;
			}
			return false;
		}
	}

	private static bool ScreenOnly(string type)
	{
		string[] array = (Plugin.ScreenOnlyPrompts.Value ?? "").Split(',');
		foreach (string text in array)
		{
			if (text.Trim().Length > 0 && type.IndexOf(text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return true;
			}
		}
		return false;
	}

	private static void ToPicker(InfoGizmo g, string tn)
	{
		if (picker == null || !picker.Alive)
		{
			picker = new HandScreen("VR_PickerScreen", 2, 1920, 1080, 1920f);
			pickerParts.Clear();
		}
		RectTransform rt = g.GetComponent<RectTransform>();
		if (rt == null)
		{
			return;
		}
		if (rt.parent == null || rt.parent.Pointer != picker.Canvas.transform.Pointer)
		{
			rt.SetParent(picker.Canvas.transform, worldPositionStays: false);
			RectTransform rectTransform = rt;
			Vector2 anchorMin = (rt.anchorMax = new Vector2(0.5f, 0.5f));
			rectTransform.anchorMin = anchorMin;
			rt.localRotation = Quaternion.identity;
			rt.localScale = Vector3.one;
			rt.anchoredPosition = Vector2.zero;
			if (screenLogged.Add(tn))
			{
				Plugin.L.LogInfo("World prompt: " + tn + " shown on its own screen in front of you");
			}
		}
		if (!pickerParts.Exists((RectTransform x) => x.Pointer == rt.Pointer))
		{
			pickerParts.Add(rt);
		}
	}

	private static void PlacePicker(VRRig rig)
	{
		if (picker == null || !picker.Alive)
		{
			return;
		}
		bool flag = false;
		for (int num = pickerParts.Count - 1; num >= 0; num--)
		{
			RectTransform rectTransform = pickerParts[num];
			if (rectTransform == null || rectTransform.WasCollected)
			{
				pickerParts.RemoveAt(num);
			}
			else if (rectTransform.gameObject.activeInHierarchy)
			{
				flag = true;
				rectTransform.anchoredPosition3D = Vector3.zero;
			}
		}
		picker.Show(flag && Active);
		if (flag)
		{
			Transform head = rig.Head;
			Vector3 forward = head.forward;
			forward.y = 0f;
			if (forward.sqrMagnitude < 0.0001f)
			{
				forward = Vector3.forward;
			}
			forward.Normalize();
			Vector3 pos = head.position + forward * Plugin.PickerDistance.Value + Vector3.up * Plugin.PickerHeight.Value;
			picker.Place(pos, head.position, Plugin.PickerSize.Value);
		}
	}

	public static bool IsOurs(Canvas c)
	{
		if (canvas != null && !canvas.WasCollected && c != null)
		{
			return c.Pointer == canvas.Pointer;
		}
		return false;
	}

	private static void Ensure()
	{
		if (!(canvas != null) || canvas.WasCollected)
		{
			GameObject gameObject = new GameObject("VR_WorldPrompts");
			UnityEngine.Object.DontDestroyOnLoad(gameObject);
			gameObject.layer = 5;
			canvas = gameObject.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.WorldSpace;
			canvas.sortingOrder = 100;
			gameObject.transform.position = Vector3.zero;
			gameObject.transform.localScale = Vector3.one;
			Plugin.L.LogInfo("World prompts: canvas ready");
		}
	}

	public static void Tick()
	{
		if (!hooked && VRRig.I != null)
		{
			hooked = true;
			VRRig.OnPoseUpdated += Place;
		}
		if (canvas != null && !canvas.WasCollected)
		{
			bool flag = Active && !Game.MenuContext;
			if (canvas.enabled != flag)
			{
				canvas.enabled = flag;
			}
		}
		if (!Active || Time.unscaledTime < nextScan)
		{
			return;
		}
		nextScan = Time.unscaledTime + 0.3f;
		try
		{
			gizmos.Clear();
			long tq = PerfDiag.Now;
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<InfoGizmo> found = UnityEngine.Object.FindObjectsByType<InfoGizmo>(FindObjectsSortMode.None);
			PerfDiag.Named("icons: find gizmos", tq);
			tq = PerfDiag.Now;
			int seenCount = 0;
			foreach (InfoGizmo item in found)
			{
				seenCount++;
				if (item == null)
				{
					continue;
				}
				Canvas componentInParent = item.GetComponentInParent<Canvas>();
				if (componentInParent == null)
				{
					continue;
				}
				Canvas rootCanvas = componentInParent.rootCanvas;
				if (!IsOurs(rootCanvas) && rootCanvas.name != "World" && (picker == null || !picker.Alive || !(rootCanvas.Pointer == picker.Canvas.Pointer)))
				{
					continue;
				}
				GameObject gameObject = null;
				try
				{
					gameObject = item.GetTarget();
				}
				catch
				{
				}
				if (!(gameObject == null) && !(gameObject.GetComponent<RectTransform>() != null))
				{
					if (!typeNames.TryGetValue(item.Pointer, out var name))
					{
						name = item.GetIl2CppType().Name;
						if (typeNames.Count > 4000)
						{
							typeNames.Clear();
						}
						typeNames[item.Pointer] = name;
					}
					if (ScreenOnly(name))
					{
						ToPicker(item, name);
					}
					else
					{
						gizmos.Add(item);
					}
				}
			}
			PerfDiag.Named("icons: sort gizmos", tq);
			if (PerfDiag.On && countLogs < 20 && Time.unscaledTime > nextCountLog)
			{
				nextCountLog = Time.unscaledTime + 30f;
				countLogs++;
				Plugin.L.LogInfo("World icons: " + seenCount + " gizmos in the scene, " + gizmos.Count + " placed in the world");
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 5)
			{
				Plugin.L.LogWarning("World prompts scan: " + ex.Message);
			}
		}
	}

	private static bool IsCharacter(GameObject t)
	{
		if (isChar.TryGetValue(t.Pointer, out var value))
		{
			return value;
		}
		value = false;
		try
		{
			Transform transform = t.transform;
			while (transform != null && !value)
			{
				if (transform.name.ToLowerInvariant().Contains("character") || transform.name.StartsWith("Avatar"))
				{
					value = true;
				}
				transform = transform.parent;
			}
		}
		catch
		{
		}
		if (isChar.Count > 500)
		{
			isChar.Clear();
		}
		isChar[t.Pointer] = value;
		return value;
	}

	private static float Top(GameObject t, Vector3 pos)
	{
		if (tops.TryGetValue(t.Pointer, out var value))
		{
			return pos.y + value;
		}
		value = 0f;
		try
		{
			foreach (Renderer componentsInChild in t.GetComponentsInChildren<Renderer>())
			{
				if (!(componentsInChild == null) && componentsInChild.enabled && !(componentsInChild.TryCast<ParticleSystemRenderer>() != null))
				{
					float num = componentsInChild.bounds.max.y - pos.y;
					if (num > value && num < 3f)
					{
						value = num;
					}
				}
			}
		}
		catch
		{
		}
		if (tops.Count > 500)
		{
			tops.Clear();
		}
		tops[t.Pointer] = value;
		return pos.y + value;
	}

	private static void Place()
	{
		VRRig i = VRRig.I;
		if (i == null)
		{
			return;
		}
		try
		{
			PlacePicker(i);
		}
		catch
		{
		}
		if (!Active || gizmos.Count == 0)
		{
			return;
		}
		Vector3 position = i.Head.position;
		for (int num = gizmos.Count - 1; num >= 0; num--)
		{
			InfoGizmo infoGizmo = gizmos[num];
			try
			{
				if (!(infoGizmo == null) && !infoGizmo.WasCollected && infoGizmo.gameObject.activeInHierarchy)
				{
					GameObject target = infoGizmo.GetTarget();
					if (!(target == null))
					{
						RectTransform component = infoGizmo.GetComponent<RectTransform>();
						if (!(component == null))
						{
							Ensure();
							if (component.parent == null || component.parent.Pointer != canvas.transform.Pointer)
							{
								component.SetParent(canvas.transform, worldPositionStays: false);
								if (logged.Add(component.Pointer) && logs++ < 15)
								{
									Plugin.L.LogInfo("World prompt: " + infoGizmo.GetIl2CppType().Name + " (" + component.name + ") over " + target.name);
								}
							}
							Vector3 position2 = target.transform.position;
							Vector3 vector = Vector3.zero;
							try
							{
								vector = infoGizmo.TargetOffset;
							}
							catch
							{
							}
							Vector3 vector2 = new Vector3(position2.x, Top(target, position2), position2.z) + vector + Vector3.up * Plugin.WorldPromptHeight.Value;
							if (!IsCharacter(target))
							{
								vector2 += Vector3.up * Plugin.WorldPromptItemHeight.Value;
							}
							float num2 = 1f;
							if (Game.FirstPerson && Game.PlayerT != null && target.transform.IsChildOf(Game.PlayerT))
							{
								vector2 = i.MainAim.position + Vector3.up * 0.16f;
								num2 = 0.6f;
							}
							float num3 = Mathf.Max(0.3f, Vector3.Distance(position, vector2));
							component.position = vector2;
							Vector3 forward = vector2 - position;
							if (forward.sqrMagnitude > 0.0001f)
							{
								component.rotation = Quaternion.LookRotation(forward, Vector3.up);
							}
							float num4 = Plugin.WorldPromptSize.Value * num3 * num2;
							component.localScale = new Vector3(num4, num4, num4);
						}
					}
				}
			}
			catch (Exception ex)
			{
				gizmos.RemoveAt(num);
				if (logs++ < 15)
				{
					Plugin.L.LogWarning("World prompt: " + ex.Message);
				}
			}
		}
	}
}
