using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Mdl.Activities;
using Mdl.Avatar;
using Mdl.Navigation;
using Mdl.Utils;
using UnityEngine;

namespace DDVVR;

internal static class HeldItem
{
	private static Transform hand;

	private static Transform rHand;

	private static Transform lHand;

	public static string CurrentItem = "";

	private static string offsCfg;

	private static readonly Dictionary<string, float[]> offs = new Dictionary<string, float[]>();

	private static float nextPick;

	private static IntPtr owner;

	private static bool hooked;

	private static bool logged;

	private static readonly HashSet<IntPtr> seenR = new HashSet<IntPtr>();

	private static float nextWatch;

	private static int watchLogs;

	private static Transform cloud;

	private static float nextCloud;

	private static bool cloudLogged;

	private static bool cloudPlacedLogged;

	private static readonly HashSet<IntPtr> scaled = new HashSet<IntPtr>();

	private static float nextDiag;

	private static int diagLogs;

	private static readonly HashSet<IntPtr> toolSeen = new HashSet<IntPtr>();

	private static float weight = 1f;

	private static PlayerNavigation nav;

	private static float nextNav;

	private static string lastTask = "";

	public static Transform Hand
	{
		get
		{
			if (!(hand != null) || hand.WasCollected)
			{
				return null;
			}
			return hand;
		}
	}

	public static bool Active
	{
		get
		{
			if (VRRig.Ready && Plugin.WeaponInHand.Value && Game.FirstPerson)
			{
				return Game.Driving;
			}
			return false;
		}
	}

	public static bool InHands(Transform t)
	{
		if (t != null)
		{
			if (!(rHand != null) || rHand.WasCollected || !t.IsChildOf(rHand))
			{
				if (lHand != null && !lHand.WasCollected)
				{
					return t.IsChildOf(lHand);
				}
				return false;
			}
			return true;
		}
		return false;
	}

	private static void LoadOffs()
	{
		if (offsCfg == Plugin.HeldItemOffsets.Value)
		{
			return;
		}
		offsCfg = Plugin.HeldItemOffsets.Value;
		offs.Clear();
		string[] array = (offsCfg ?? "").Split(';');
		foreach (string text in array)
		{
			int num = text.IndexOf('=');
			if (num <= 0)
			{
				continue;
			}
			string[] array2 = text.Substring(num + 1).Split(',');
			if (array2.Length == 6)
			{
				float[] array3 = new float[6];
				bool flag = true;
				for (int j = 0; j < 6; j++)
				{
					flag &= float.TryParse(array2[j], NumberStyles.Float, CultureInfo.InvariantCulture, out array3[j]);
				}
				if (flag)
				{
					offs[text.Substring(0, num).Trim()] = array3;
				}
			}
		}
	}

	private static float[] Defaults()
	{
		Vector3 vector = Plugin.Vec(Plugin.WeaponPositionOffset.Value);
		Vector3 vector2 = Plugin.Vec(Plugin.WeaponRotationOffset.Value);
		return new float[6] { vector.x, vector.y, vector.z, vector2.x, vector2.y, vector2.z };
	}

	public static float[] Current()
	{
		LoadOffs();
		if (CurrentItem.Length <= 0 || !offs.TryGetValue(CurrentItem, out var value))
		{
			return Defaults();
		}
		return value;
	}

	public static void Adjust(int idx, float delta)
	{
		LoadOffs();
		string key = ((CurrentItem.Length > 0) ? CurrentItem : "default");
		if (!offs.TryGetValue(key, out var value))
		{
			value = Defaults();
			offs[key] = value;
		}
		value[idx] += delta;
		if (idx >= 3)
		{
			if (value[idx] > 180f)
			{
				value[idx] -= 360f;
			}
			if (value[idx] <= -180f)
			{
				value[idx] += 360f;
			}
		}
		StringBuilder stringBuilder = new StringBuilder();
		CultureInfo invariantCulture = CultureInfo.InvariantCulture;
		foreach (KeyValuePair<string, float[]> off in offs)
		{
			if (stringBuilder.Length > 0)
			{
				stringBuilder.Append(';');
			}
			stringBuilder.Append(off.Key).Append('=');
			for (int i = 0; i < 6; i++)
			{
				if (i > 0)
				{
					stringBuilder.Append(',');
				}
				stringBuilder.Append(off.Value[i].ToString("0.###", invariantCulture));
			}
		}
		Plugin.HeldItemOffsets.Value = stringBuilder.ToString();
		offsCfg = Plugin.HeldItemOffsets.Value;
	}

	private static string ItemName(Transform h)
	{
		if (h == null)
		{
			return "";
		}
		for (int i = 0; i < h.childCount; i++)
		{
			Transform child = h.GetChild(i);
			if (!child.name.ToLowerInvariant().StartsWith("item_anc") && !child.name.ToLowerInvariant().StartsWith("acc_"))
			{
				continue;
			}
			foreach (Renderer componentsInChild in child.GetComponentsInChildren<Renderer>(includeInactive: false))
			{
				if (componentsInChild == null || !componentsInChild.enabled || componentsInChild.TryCast<ParticleSystemRenderer>() != null)
				{
					continue;
				}
				Transform transform = componentsInChild.transform;
				while (transform != null && transform.Pointer != h.Pointer)
				{
					if ((transform.parent != null && transform.parent.Pointer == child.Pointer) || transform.Pointer == child.Pointer)
					{
						string text = transform.name.Replace("(Clone)", "").Trim();
						if (text.ToLowerInvariant().StartsWith("vfx"))
						{
							break;
						}
						return text;
					}
					transform = transform.parent;
				}
			}
		}
		return "";
	}

	private static bool Holds(Transform h)
	{
		if (h == null || h.WasCollected)
		{
			return false;
		}
		for (int i = 0; i < h.childCount; i++)
		{
			Transform child = h.GetChild(i);
			string text = child.name.ToLowerInvariant();
			if (!text.StartsWith("item_anc") && !text.StartsWith("_anchor_vfx_hand") && !text.StartsWith("acc_"))
			{
				continue;
			}
			foreach (Renderer componentsInChild in child.GetComponentsInChildren<Renderer>(includeInactive: false))
			{
				if (componentsInChild != null && componentsInChild.enabled)
				{
					return true;
				}
			}
		}
		return false;
	}

	private static void Pick()
	{
		if (!(Time.unscaledTime < nextPick))
		{
			nextPick = Time.unscaledTime + 0.2f;
			Transform transform;
			if (Holds(lHand))
			{
				transform = lHand;
			}
			else
			{
				transform = (Holds(rHand) ? rHand : (lHand ?? rHand));
			}
			string text = ItemName(transform);
			if (text.Length > 0 && text != CurrentItem)
			{
				CurrentItem = text;
				Plugin.L.LogInfo("Held item: " + text);
			}
			if (transform != null && (hand == null || transform.Pointer != hand.Pointer))
			{
				hand = transform;
				Plugin.L.LogInfo("Held item: using the character's " + hand.name + " (it holds the item)");
			}
		}
	}

	public static void Tick()
	{
		if (!hooked && VRRig.I != null)
		{
			hooked = true;
			VRRig.OnPoseUpdated += Place;
			VRRig.OnPoseUpdated += () =>
			{
				try
				{
					if (VRRig.Ready && Game.FirstPerson)
					{
						CloudToWheel();
					}
				}
				catch
				{
				}
			};
		}
		Transform playerT = Game.PlayerT;
		if (playerT == null)
		{
			hand = null;
			return;
		}
		if (owner != playerT.Pointer || (hand != null && hand.WasCollected))
		{
			owner = playerT.Pointer;
			hand = null;
			rHand = null;
			lHand = null;
			logged = false;
			try
			{
				foreach (Transform componentsInChild in playerT.GetComponentsInChildren<Transform>(includeInactive: true))
				{
					if (!(componentsInChild == null))
					{
						string text = componentsInChild.name.ToLowerInvariant();
						if (rHand == null && (text == "bip001 r hand" || text.EndsWith(" r hand") || text == "r_hand" || text == "hand_r"))
						{
							rHand = componentsInChild;
						}
						if (lHand == null && (text == "bip001 l hand" || text.EndsWith(" l hand") || text == "l_hand" || text == "hand_l"))
						{
							lHand = componentsInChild;
						}
					}
				}
			}
			catch
			{
			}
			hand = lHand ?? rHand;
		}
		if (Game.FirstPerson)
		{
			Watch(playerT);
			try
			{
				Pick();
			}
			catch
			{
			}
		}
		Diag();
		if (hand != null && !logged && Game.FirstPerson)
		{
			logged = true;
			StringBuilder stringBuilder = new StringBuilder("Held item: right hand bone " + Util.Path(hand) + ", holding:");
			try
			{
				int num = 0;
				foreach (Renderer componentsInChild2 in hand.GetComponentsInChildren<Renderer>(includeInactive: true))
				{
					if (componentsInChild2 != null && num++ < 12)
					{
						stringBuilder.Append(' ').Append(componentsInChild2.name).Append(componentsInChild2.gameObject.activeInHierarchy ? "" : "(off)");
					}
				}
				if (num == 0)
				{
					stringBuilder.Append(" nothing right now");
				}
			}
			catch
			{
			}
			Plugin.L.LogInfo(stringBuilder.ToString());
		}
		else if (hand == null && !logged && Game.FirstPerson)
		{
			logged = true;
			Plugin.L.LogWarning("Held item: right hand bone not found");
		}
	}

	private static void Watch(Transform p)
	{
		if (watchLogs >= 60 || Time.unscaledTime < nextWatch)
		{
			return;
		}
		nextWatch = Time.unscaledTime + 1f;
		try
		{
			foreach (Renderer componentsInChild in p.GetComponentsInChildren<Renderer>(includeInactive: false))
			{
				if (!(componentsInChild == null) && !(componentsInChild.TryCast<ParticleSystemRenderer>() != null) && seenR.Add(componentsInChild.Pointer))
				{
					string text = Util.Path(componentsInChild.transform);
					if ((!text.Contains("avatarFull/") || text.Contains("Bip001")) && watchLogs++ < 60)
					{
						Plugin.L.LogInfo("Held item watch: " + componentsInChild.GetIl2CppType().Name + " " + text + ((hand != null && componentsInChild.transform.IsChildOf(hand)) ? " (in the right hand)" : ""));
					}
				}
			}
		}
		catch
		{
		}
	}

	private static void CloudToWheel()
	{
		if (Time.unscaledTime > nextCloud || (cloud != null && cloud.WasCollected))
		{
			nextCloud = Time.unscaledTime + 1f;
			cloud = null;
			Transform[] array = new Transform[2] { lHand, rHand };
			foreach (Transform transform in array)
			{
				if (transform == null || transform.WasCollected)
				{
					continue;
				}
				for (int j = 0; j < transform.childCount; j++)
				{
					if (transform.GetChild(j).name.StartsWith("_anchor_vfx_hand"))
					{
						cloud = transform.GetChild(j);
						break;
					}
				}
				if (cloud != null && !cloudLogged)
				{
					cloudLogged = true;
					Plugin.L.LogInfo("Tool cloud: " + Util.Path(cloud));
				}
				if (cloud != null)
				{
					break;
				}
			}
		}
		if (cloud == null)
		{
			return;
		}
		Vector3 position = VRRig.I.Head.position;
		if (!HandHud.ToolWheelCentre(out var pos))
		{
			return;
		}
		cloud.position = pos + (pos - position).normalized * 0.05f;
		if (!cloudPlacedLogged)
		{
			cloudPlacedLogged = true;
			Plugin.L.LogInfo("Tool cloud moved into the tool wheel");
		}
		float value = Plugin.ToolCloudScale.Value;
		cloud.localScale = new Vector3(value, value, value);
		foreach (ParticleSystem componentsInChild in cloud.GetComponentsInChildren<ParticleSystem>(includeInactive: true))
		{
			if (!(componentsInChild == null) && scaled.Add(componentsInChild.Pointer))
			{
				try
				{
					ParticleSystem.MainModule main = componentsInChild.main;
					main.scalingMode = ParticleSystemScalingMode.Hierarchy;
					main.simulationSpace = ParticleSystemSimulationSpace.Local;
				}
				catch
				{
				}
			}
		}
	}

	private static void Diag()
	{
		if (diagLogs >= 30 || Time.unscaledTime < nextDiag)
		{
			return;
		}
		nextDiag = Time.unscaledTime + 5f;
		try
		{
			foreach (Tool item in UnityEngine.Object.FindObjectsOfType<Tool>())
			{
				if (item == null || !toolSeen.Add(item.Pointer))
				{
					continue;
				}
				int num = 0;
				string text = "";
				foreach (Renderer componentsInChild in item.GetComponentsInChildren<Renderer>(includeInactive: true))
				{
					if (componentsInChild != null && num++ < 4)
					{
						text = text + " " + componentsInChild.name + (componentsInChild.gameObject.activeInHierarchy ? "" : "(off)") + "[layer " + componentsInChild.gameObject.layer + (componentsInChild.forceRenderingOff ? ", hidden" : "") + "]";
					}
				}
				if (diagLogs++ < 30)
				{
					Plugin.L.LogInfo("Tool " + item.GetIl2CppType().Name + " at " + Util.Path(item.transform) + (item.gameObject.activeInHierarchy ? "" : " (off)") + ":" + text);
				}
			}
			int num2 = ((VRRig.I != null && VRRig.I.LeftEye != null) ? VRRig.I.LeftEye.cullingMask : (-1));
			Il2CppArrayBase<FishRipple> il2CppArrayBase = UnityEngine.Object.FindObjectsOfType<FishRipple>();
			if (il2CppArrayBase == null || il2CppArrayBase.Length <= 0 || diagLogs >= 30)
			{
				return;
			}
			diagLogs++;
			StringBuilder stringBuilder = new StringBuilder("Fish ripples: " + il2CppArrayBase.Length);
			int num3 = 0;
			foreach (FishRipple item2 in il2CppArrayBase)
			{
				if (item2 == null || num3++ >= 2)
				{
					continue;
				}
				try
				{
					Vector3 position = item2.transform.position;
					stringBuilder.Append("\n  at ").Append(position.ToString("F1"));
					GameObject gizmo = item2.GetGizmo();
					if (gizmo != null)
					{
						stringBuilder.Append(" gizmo ").Append(Util.Path(gizmo.transform));
					}
					AttentionVFX hiddenAttentionVFX = item2.HiddenAttentionVFX;
					if (hiddenAttentionVFX != null)
					{
						stringBuilder.Append(" attentionVFX ").Append(Util.Path(hiddenAttentionVFX.transform)).Append(hiddenAttentionVFX.gameObject.activeInHierarchy ? "" : " (off)");
					}
					int num4 = 0;
					foreach (Renderer item3 in UnityEngine.Object.FindObjectsOfType<Renderer>())
					{
						if (!(item3 == null) && num4 < 8 && !((item3.transform.position - position).sqrMagnitude > 4f) && !(item3.bounds.size.magnitude > 8f))
						{
							num4++;
							stringBuilder.Append("\n    near: ").Append(item3.GetIl2CppType().Name).Append(' ')
								.Append(Util.Path(item3.transform))
								.Append(" layer ")
								.Append(item3.gameObject.layer)
								.Append((((num2 >> item3.gameObject.layer) & 1) != 0) ? "" : " NOT IN EYE MASK")
								.Append(item3.isVisible ? " visible" : " not-visible");
						}
					}
				}
				catch (Exception ex)
				{
					stringBuilder.Append(" (" + ex.Message + ")");
				}
				stringBuilder.Append("\n  ").Append(Util.Path(item2.transform)).Append(item2.gameObject.activeInHierarchy ? "" : " (off)");
				foreach (Renderer componentsInChild2 in item2.GetComponentsInChildren<Renderer>(includeInactive: true))
				{
					stringBuilder.Append(" | ").Append(componentsInChild2.name).Append(" layer ")
						.Append(componentsInChild2.gameObject.layer)
						.Append((((num2 >> componentsInChild2.gameObject.layer) & 1) != 0) ? "" : " NOT IN EYE MASK")
						.Append(componentsInChild2.enabled ? "" : " disabled")
						.Append(componentsInChild2.gameObject.activeInHierarchy ? "" : " off")
						.Append(componentsInChild2.forceRenderingOff ? " hidden" : "");
				}
			}
			Plugin.L.LogInfo(stringBuilder.ToString());
		}
		catch (Exception ex2)
		{
			if (diagLogs++ < 30)
			{
				Plugin.L.LogWarning("Tool diag: " + ex2.Message);
			}
		}
	}

	private static void Place()
	{
		if (!Active || hand == null || hand.WasCollected)
		{
			return;
		}
		VRRig i = VRRig.I;
		if (i == null || !i.TrackingValid)
		{
			return;
		}
		try
		{
			Transform mainHand = i.MainHand;
			float[] array = Current();
			Quaternion quaternion = mainHand.rotation * Quaternion.Euler(array[3], array[4], array[5]);
			Vector3 vector = new Vector3(array[0], array[1], array[2]);
			Vector3 vector2 = mainHand.position + mainHand.rotation * vector;
			float num = ((Plugin.ItemAnimDetach.Value && Using()) ? 0f : 1f);
			float a = 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime);
			weight = Mathf.MoveTowards(weight, num, Mathf.Max(a, 0.02f) * ((num < weight) ? 1.5f : 1f));
			if (weight >= 0.999f)
			{
				hand.rotation = quaternion;
				hand.position = vector2;
			}
			else if (weight > 0.001f)
			{
				hand.position = Vector3.Lerp(hand.position, vector2, weight);
				hand.rotation = Quaternion.Slerp(hand.rotation, quaternion, weight);
			}
		}
		catch
		{
		}
	}

	private static bool Using()
	{
		try
		{
			if ((nav == null || nav.WasCollected) && Time.unscaledTime > nextNav)
			{
				nextNav = Time.unscaledTime + 2f;
				nav = UnityEngine.Object.FindObjectOfType<PlayerNavigation>();
			}
			if (nav == null)
			{
				return false;
			}
			PlayerTask currentTask = nav.CurrentTask;
			string text = ((currentTask != null) ? currentTask.name : "");
			if (text != lastTask)
			{
				lastTask = text;
				if (text.Length > 0)
				{
					Plugin.L.LogInfo("Player task: " + text);
				}
			}
			if (currentTask == null)
			{
				return false;
			}
			string text2 = text.ToLowerInvariant();
			return !text2.Contains("walk") && !text2.Contains("move") && !text2.Contains("goto") && !text2.Contains("navigat");
		}
		catch
		{
			return false;
		}
	}
}
