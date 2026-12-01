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
	private static float fixNextHandSearch;

	private static int fixSearches;

	private static Transform hand;

	// the character's hand bone that holds the item (moved to the VR controller)
	internal static Transform HandBone => hand;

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

	private static Transform showOff;

	private static float nextShow;

	private static bool showLogged;

	private static CameraRelativeRewardPosition[] camRew = new CameraRelativeRewardPosition[0];

	private static readonly Dictionary<IntPtr, Vector3> camRewScale = new Dictionary<IntPtr, Vector3>();

	private static readonly HashSet<string> camRewLogged = new HashSet<string>();

	private static float nextCamRew;

	private static int camRewLogs;

	private static Transform footL;

	private static Transform footR;

	private static float nextFeet;

	private static float weight = 1f;

	private static Tool[] tools;

	private static float nextTools;

	private static bool toolLogged;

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

	internal static float[] Defaults()
	{
		Vector3 vector = Plugin.Vec(Plugin.WeaponPositionOffset.Value);
		Vector3 vector2 = Plugin.Vec(Plugin.WeaponRotationOffset.Value);
		return new float[6] { vector.x, vector.y, vector.z, vector2.x, vector2.y, vector2.z };
	}

	public static float[] Current()
	{
		float[] cal = ItemCalibration.Override;
		if (cal != null)
		{
			return cal;
		}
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
		Save();
	}

	// Stores an item's placement (from the calibration mode) in [Hands] HeldItemOffsets.
	internal static void SetOffsets(string key, float[] value)
	{
		LoadOffs();
		offs[key] = (float[])value.Clone();
		Save();
	}

	private static void Save()
	{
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
		ItemCalibration.Tick();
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
						FeetToGround();
						ShowOffToHand();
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
		bool newOwner = owner != playerT.Pointer || (hand != null && hand.WasCollected);
		bool retry = !newOwner && hand == null && Time.unscaledTime > fixNextHandSearch;
		if (newOwner || retry)
		{
			fixNextHandSearch = Time.unscaledTime + 2f;
			if (newOwner)
			{
				fixSearches = 0;
				logged = false;
			}
			fixSearches++;
			owner = playerT.Pointer;
			hand = null;
			rHand = null;
			lHand = null;
			System.Collections.Generic.List<string> fixHandNames = new System.Collections.Generic.List<string>();
			try
			{
				foreach (Transform componentsInChild in playerT.GetComponentsInChildren<Transform>(includeInactive: true))
				{
					if (!(componentsInChild == null))
					{
						string text = componentsInChild.name.ToLowerInvariant();
						if (text.Contains("hand") && fixHandNames.Count < 30)
						{
							fixHandNames.Add(componentsInChild.name);
						}
						if (rHand == null && (text.EndsWith("r_hand") || text.EndsWith("hand_r") || text.EndsWith("righthand") || text.EndsWith("hand.r") || text.EndsWith("r hand")))
						{
							rHand = componentsInChild;
						}
						if (lHand == null && (text.EndsWith("l_hand") || text.EndsWith("hand_l") || text.EndsWith("lefthand") || text.EndsWith("hand.l") || text.EndsWith("l hand")))
						{
							lHand = componentsInChild;
						}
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
			if (hand != null && fixSearches > 1)
			{
				logged = false;
				Plugin.L.LogInfo("Held item: hand bone found on try " + fixSearches);
			}
			if (hand == null && (fixSearches == 1 || fixSearches == 5))
			{
				Plugin.L.LogInfo("Held item: no hand bone yet (try " + fixSearches + "), bones with 'hand' in the name: " + ((fixHandNames.Count == 0) ? "none" : string.Join(", ", fixHandNames)));
			}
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

	private static void ShowOffToHand()
	{
		if (!Plugin.RewardsInHand.Value)
		{
			return;
		}
		Transform playerT = Game.PlayerT;
		VRRig i = VRRig.I;
		if (playerT == null || i == null)
		{
			return;
		}
		if (Time.unscaledTime > nextShow || (showOff != null && showOff.WasCollected))
		{
			nextShow = Time.unscaledTime + 2f;
			showOff = null;
			for (int j = 0; j < playerT.childCount; j++)
			{
				if (playerT.GetChild(j).name == "ConsummablePosition")
				{
					showOff = playerT.GetChild(j);
					break;
				}
			}
		}
		try
		{
			CameraRewardToHand(i);
		}
		catch (Exception ex)
		{
			if (camRewLogs++ < 3)
			{
				Plugin.L.LogWarning("Reward in hand: " + ex.Message);
			}
		}
		if (showOff == null)
		{
			return;
		}
		bool flag = false;
		for (int k = 0; k < showOff.childCount; k++)
		{
			if (showOff.GetChild(k).gameObject.activeInHierarchy)
			{
				flag = true;
				break;
			}
		}
		if (flag)
		{
			if (!showLogged)
			{
				showLogged = true;
				Plugin.L.LogInfo("Shown item (" + showOff.GetChild(0).name + ") floats above your right controller");
			}
			Vector3 vector = i.MainAim.position + Vector3.up * Plugin.RewardHeight.Value;
			Vector3 vector2 = vector - i.Head.position;
			vector2.y = 0f;
			showOff.position = vector;
			if (vector2.sqrMagnitude > 0.0001f)
			{
				showOff.rotation = Quaternion.LookRotation(-vector2.normalized, Vector3.up);
			}
		}
	}

	private static void CameraRewardToHand(VRRig rig)
	{
		if (Time.unscaledTime > nextCamRew)
		{
			nextCamRew = Time.unscaledTime + 1f;
			Il2CppArrayBase<CameraRelativeRewardPosition> il2CppArrayBase = UnityEngine.Object.FindObjectsOfType<CameraRelativeRewardPosition>();
			List<CameraRelativeRewardPosition> list = new List<CameraRelativeRewardPosition>();
			if (il2CppArrayBase != null)
			{
				foreach (CameraRelativeRewardPosition item in il2CppArrayBase)
				{
					if (item != null)
					{
						list.Add(item);
					}
				}
			}
			camRew = list.ToArray();
		}
		CameraRelativeRewardPosition[] array = camRew;
		foreach (CameraRelativeRewardPosition cameraRelativeRewardPosition in array)
		{
			if (cameraRelativeRewardPosition == null || cameraRelativeRewardPosition.WasCollected)
			{
				continue;
			}
			Transform transform = null;
			try
			{
				transform = cameraRelativeRewardPosition.RewardTransform;
			}
			catch
			{
			}
			if (transform == null)
			{
				transform = cameraRelativeRewardPosition.transform;
			}
			if (camRewLogged.Add("#" + transform.Pointer))
			{
				Plugin.L.LogInfo("Reward spot: " + Util.Path(transform) + " (" + transform.childCount + " children, on " + Util.Path(cameraRelativeRewardPosition.transform) + ")");
			}
			bool flag = false;
			string text = null;
			for (int j = 0; j < transform.childCount; j++)
			{
				Transform child = transform.GetChild(j);
				if (child.gameObject.activeInHierarchy && child.GetComponentInChildren<Renderer>() != null)
				{
					flag = true;
					text = child.name;
					break;
				}
			}
			if (!camRewScale.TryGetValue(transform.Pointer, out var value))
			{
				value = transform.localScale;
				camRewScale[transform.Pointer] = value;
			}
			if (!flag)
			{
				if (transform.localScale != value)
				{
					transform.localScale = value;
				}
				continue;
			}
			if (camRewLogged.Add(text ?? "?"))
			{
				Plugin.L.LogInfo("Reward " + text + " (shown at " + Util.Path(transform) + ") floats above your right controller");
			}
			Transform mainAim = rig.MainAim;
			Vector3 vector = mainAim.position + Vector3.up * (Plugin.RewardHeight.Value + 0.1f);
			Vector3 vector2 = vector - rig.Head.position;
			vector2.y = 0f;
			transform.position = vector;
			Quaternion quaternion = Quaternion.Euler(Plugin.Vec(Plugin.RewardRotation.Value));
			if (Plugin.RewardFollowHand.Value)
			{
				transform.rotation = mainAim.rotation * quaternion;
			}
			else if (vector2.sqrMagnitude > 0.0001f)
			{
				transform.rotation = Quaternion.LookRotation(vector2.normalized, Vector3.up) * quaternion;
			}
			transform.localScale = value * Mathf.Max(0.01f, Plugin.RewardScale.Value);
		}
	}

	private static void FeetToGround()
	{
		Transform playerT = Game.PlayerT;
		if (playerT == null)
		{
			return;
		}
		if (Time.unscaledTime > nextFeet || (footL != null && footL.WasCollected))
		{
			nextFeet = Time.unscaledTime + 2f;
			footL = (footR = null);
			foreach (Transform componentsInChild in playerT.GetComponentsInChildren<Transform>(includeInactive: true))
			{
				if (!(componentsInChild == null))
				{
					if (componentsInChild.name == "_anchor_vfx_foot_left")
					{
						footL = componentsInChild;
					}
					else if (componentsInChild.name == "_anchor_vfx_foot_right")
					{
						footR = componentsInChild;
					}
				}
			}
		}
		float y = playerT.position.y + 0.02f;
		Transform[] array = new Transform[2] { footL, footR };
		foreach (Transform transform in array)
		{
			if (!(transform == null) && !transform.WasCollected)
			{
				Vector3 position = transform.position;
				position.y = y;
				transform.position = position;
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
			// Character hands: the hand holding the item sits on its own controller with that hand's offset and
			// the item stays where the game put it in the hand. Otherwise the item is placed by its own offset.
			bool own = CharacterHands.On;
			Transform mainHand = own ? ControllerFor(hand) : i.MainHand;
			float[] array = own ? HandOffset(hand) : Current();
			if (mainHand == null)
			{
				return;
			}
			Quaternion quaternion = mainHand.rotation * Quaternion.Euler(array[3], array[4], array[5]);
			Vector3 vector = new Vector3(array[0], array[1], array[2]);
			Vector3 vector2 = mainHand.position + mainHand.rotation * vector;
			// While fishing the rod stays on the controller ([Hands] RodInHand): the game's fishing animation
			// would otherwise hold the hand (and the rod) for the whole cast / wait / catch.
			float num = ((!ItemCalibration.Active && Plugin.ItemAnimDetach.Value && Using() && !(Plugin.RodInHand.Value && usingTool != null && usingTool.TryCast<FishingRod>() != null)) ? 0f : 1f);
			// Local fix: some tools (fishing rod = avatarFull/root_rod) are not under the hand bone but on their
			// own animated bone next to the skeleton. Remember where they sit relative to the hand (as animated)...
			int carried = CaptureLooseTools();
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
			// ...and put them back at that spot on the moved hand.
			if (carried > 0)
			{
				ApplyLooseTools();
			}
			if (own)
			{
				PlaceOtherHand();
			}
		}
		catch
		{
		}
	}

	// ---------- character hands: each hand bone on a controller ----------
	// The game holds tools in one hand (the character's left). [Hands] ToolsHand picks the controller for that
	// hand; the other hand goes on the other controller. A hand on the other side's controller is drawn mirrored
	// (CharacterHands). Each hand / controller pair has its own offset in [Hands] HandOffsets.

	private static string handCfg;

	private static readonly Dictionary<string, float[]> handOffs = new Dictionary<string, float[]>();

	// The default for the left hand on the right controller is the mod's item offset; the right hand on the
	// left controller has its own; the natural pairs start as mirror images of those.
	private static readonly float[] defRonL = new float[6] { 0f, -0.1f, 0.02f, -15f, -150f, 15f };

	internal static Transform OtherHandBone
	{
		get
		{
			Transform other = (hand != null && lHand != null && hand.Pointer == lHand.Pointer) ? rHand : lHand;
			if (other == null || other.WasCollected || (hand != null && other.Pointer == hand.Pointer))
			{
				return null;
			}
			return other;
		}
	}

	internal static bool IsLeftBone(Transform bone)
	{
		return bone != null && lHand != null && !lHand.WasCollected && bone.Pointer == lHand.Pointer;
	}

	// Which controller a hand bone follows (left = true).
	internal static bool OnLeftController(Transform bone)
	{
		bool toolsLeft = Plugin.ToolsHand.Value == "Left";
		bool itemLeft = IsLeftBone(hand);
		bool swap = itemLeft != toolsLeft;
		bool boneLeft = IsLeftBone(bone);
		return swap ? !boneLeft : boneLeft;
	}

	internal static Transform ControllerFor(Transform bone)
	{
		VRRig rig = VRRig.I;
		if (rig == null || bone == null)
		{
			return null;
		}
		return OnLeftController(bone) ? rig.LeftHand : rig.RightHand;
	}

	// The hand bone on the left / right controller now.
	internal static Transform BoneOn(bool leftController)
	{
		Transform other = OtherHandBone;
		if (hand != null && !hand.WasCollected && OnLeftController(hand) == leftController)
		{
			return hand;
		}
		if (other != null && OnLeftController(other) == leftController)
		{
			return other;
		}
		return null;
	}

	internal static string HandKey(Transform bone)
	{
		return (IsLeftBone(bone) ? "L" : "R") + ">" + (OnLeftController(bone) ? "left" : "right");
	}

	private static float[] Mirror(float[] o)
	{
		return new float[6] { 0f - o[0], o[1], o[2], o[3], 0f - o[4], 0f - o[5] };
	}

	internal static float[] DefaultHandOffset(string key)
	{
		switch (key)
		{
		case "L>right":
			return Defaults();
		case "R>left":
			return (float[])defRonL.Clone();
		case "L>left":
			return Mirror(Defaults());
		default:
			return Mirror(defRonL);
		}
	}

	private static void LoadHandOffs()
	{
		string cfg = Plugin.HandOffsets.Value ?? "";
		if (cfg == handCfg)
		{
			return;
		}
		handCfg = cfg;
		handOffs.Clear();
		foreach (string part in cfg.Split(';'))
		{
			int eq = part.IndexOf('=');
			if (eq <= 0)
			{
				continue;
			}
			string[] v = part.Substring(eq + 1).Split(',');
			if (v.Length != 6)
			{
				continue;
			}
			float[] o = new float[6];
			bool ok = true;
			for (int i = 0; i < 6; i++)
			{
				ok &= float.TryParse(v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out o[i]);
			}
			if (ok)
			{
				handOffs[part.Substring(0, eq).Trim()] = o;
			}
		}
	}

	internal static float[] HandOffset(Transform bone)
	{
		string key = HandKey(bone);
		float[] cal = ItemCalibration.HandOverride(key);
		if (cal != null)
		{
			return cal;
		}
		LoadHandOffs();
		if (handOffs.TryGetValue(key, out float[] o))
		{
			return o;
		}
		return DefaultHandOffset(key);
	}

	internal static void SetHandOffset(string key, float[] value)
	{
		LoadHandOffs();
		handOffs[key] = (float[])value.Clone();
		List<string> parts = new List<string>();
		foreach (KeyValuePair<string, float[]> kv in handOffs)
		{
			parts.Add(kv.Key + "=" + string.Join(",", Array.ConvertAll(kv.Value, f => f.ToString("0.###", CultureInfo.InvariantCulture))));
		}
		handCfg = string.Join(";", parts);
		Plugin.HandOffsets.Value = handCfg;
	}

	private static void PlaceOtherHand()
	{
		Transform other = OtherHandBone;
		Transform controller = ControllerFor(other);
		if (other == null || controller == null)
		{
			return;
		}
		float[] o = HandOffset(other);
		other.SetPositionAndRotation(controller.position + controller.rotation * new Vector3(o[0], o[1], o[2]), controller.rotation * Quaternion.Euler(o[3], o[4], o[5]));
	}

	private static readonly List<Transform> looseT = new List<Transform>();

	private static readonly List<Vector3> looseP = new List<Vector3>();

	private static readonly List<Quaternion> looseR = new List<Quaternion>();

	private static readonly HashSet<string> looseLogged = new HashSet<string>();

	// Children of a carried tool that the game places in the world (the fishing rod's cast circle, and the
	// hook / bobber once it is thrown): they keep their world pose when the tool is moved to the hand.
	private static readonly List<Transform> pinT = new List<Transform>();

	private static readonly List<Vector3> pinP = new List<Vector3>();

	private static readonly List<Quaternion> pinR = new List<Quaternion>();

	private static FishingLine carriedLine;

	// Local poses as the game left them, put back after the frame is drawn. Moving the rod (and putting the
	// circle / hook back in the world) changes their local poses; if those stayed, the next frame's animation
	// would carry the change along and the cast circle would drift further every frame.
	private static readonly List<Transform> undoT = new List<Transform>();

	private static readonly List<Vector3> undoP = new List<Vector3>();

	private static readonly List<Quaternion> undoR = new List<Quaternion>();

	private static void Remember(Transform t)
	{
		undoT.Add(t);
		undoP.Add(t.localPosition);
		undoR.Add(t.localRotation);
	}

	internal static void EndOfFrame()
	{
		for (int i = undoT.Count - 1; i >= 0; i--)
		{
			try
			{
				Transform t = undoT[i];
				if (t != null && !t.WasCollected)
				{
					t.localPosition = undoP[i];
					t.localRotation = undoR[i];
				}
			}
			catch
			{
			}
		}
		undoT.Clear();
		undoP.Clear();
		undoR.Clear();
	}

	// The point that sits in the character's hand: the tool's visual root when it is inside the tool
	// (fishing rod: avatarFull/root_rod/bn_rod_01, the grip), else the tool itself. root_rod's own origin is
	// at the avatar root, 1.6 m from the hand.
	private static Transform Grip(Tool tool, Transform t)
	{
		try
		{
			GameObject v = tool._visualGameObject;
			if (v != null && v.transform.IsChildOf(t))
			{
				return v.transform;
			}
		}
		catch
		{
		}
		return t;
	}

	private static void Pin(Transform t)
	{
		if (t != null && !t.WasCollected && t.gameObject.activeInHierarchy)
		{
			pinT.Add(t);
			pinP.Add(t.position);
			pinR.Add(t.rotation);
		}
	}

	private static void PinFishing(FishingRod rod)
	{
		try
		{
			Component target = rod._target;
			Pin(target != null ? target.transform : null);
			FishingRod.BobberState s = rod.bobberState;
			if (s == FishingRod.BobberState.Throw || s == FishingRod.BobberState.WaitingForBite)
			{
				Pin(rod.HookRoot);
			}
			carriedLine = rod.fishingLine;
		}
		catch
		{
		}
	}

	private static int CaptureLooseTools()
	{
		looseT.Clear();
		looseP.Clear();
		looseR.Clear();
		pinT.Clear();
		pinP.Clear();
		pinR.Clear();
		carriedLine = null;
		if (tools == null || Time.unscaledTime > nextTools)
		{
			nextTools = Time.unscaledTime + 1f;
			try
			{
				tools = UnityEngine.Object.FindObjectsOfType<Tool>();
			}
			catch
			{
				tools = null;
			}
		}
		if (tools == null || hand == null)
		{
			return 0;
		}
		Quaternion inv = Quaternion.Inverse(hand.rotation);
		foreach (Tool tool in tools)
		{
			try
			{
				if (tool == null || tool.WasCollected || !tool.gameObject.activeInHierarchy)
				{
					continue;
				}
				Transform t = tool.transform;
				if (t.IsChildOf(hand) || hand.IsChildOf(t))
				{
					continue;
				}
				bool shown = false;
				foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
				{
					if (r != null && r.enabled && r.TryCast<ParticleSystemRenderer>() == null)
					{
						shown = true;
						break;
					}
				}
				// only tools the animation has put in (or near) the hand, not ones stowed elsewhere; measured at
				// the grip, not at the tool's origin
				if (!shown || Vector3.Distance(Grip(tool, t).position, hand.position) > Plugin.LooseToolReach.Value)
				{
					continue;
				}
				looseT.Add(t);
				looseP.Add(inv * (t.position - hand.position));
				looseR.Add(inv * t.rotation);
				FishingRod rod = tool.TryCast<FishingRod>();
				if (rod != null)
				{
					PinFishing(rod);
					// the rod isn't under the hand bone, so it never shows up as the held item by name; give it
					// its own entry so it gets (and can be calibrated to) its own placement
					if (CurrentItem != "FishingRod")
					{
						CurrentItem = "FishingRod";
						Plugin.L.LogInfo("Held item: FishingRod");
					}
				}
				string n = tool.GetIl2CppType().Name;
				if (looseLogged.Add(n))
				{
					Plugin.L.LogInfo("Held item: " + n + " (" + Util.Path(t) + ") is not on the hand bone - it is carried with your hand");
				}
			}
			catch
			{
			}
		}
		return looseT.Count;
	}

	private static void ApplyLooseTools()
	{
		for (int i = 0; i < looseT.Count; i++)
		{
			try
			{
				Transform t = looseT[i];
				if (t != null && !t.WasCollected)
				{
					Remember(t);
					t.SetPositionAndRotation(hand.position + hand.rotation * looseP[i], hand.rotation * looseR[i]);
				}
			}
			catch
			{
			}
		}
		for (int i = 0; i < pinT.Count; i++)
		{
			try
			{
				if (pinT[i] != null && !pinT[i].WasCollected)
				{
					Remember(pinT[i]);
					pinT[i].SetPositionAndRotation(pinP[i], pinR[i]);
				}
			}
			catch
			{
			}
		}
		// the line was drawn in LateUpdate from where the rod was; draw it again from the rod tip in the hand
		try
		{
			if (carriedLine != null && !carriedLine.WasCollected && carriedLine.isActiveAndEnabled)
			{
				carriedLine.UpdatePoints();
			}
		}
		catch
		{
		}
	}

	// the tool the character is using right now (set by ToolInUse)
	private static Tool usingTool;

	private static bool ToolInUse()
	{
		if (tools == null || Time.unscaledTime > nextTools)
		{
			nextTools = Time.unscaledTime + 1f;
			try
			{
				tools = UnityEngine.Object.FindObjectsOfType<Tool>();
			}
			catch
			{
				tools = null;
			}
		}
		usingTool = null;
		if (tools == null)
		{
			return false;
		}
		Tool[] array = tools;
		foreach (Tool tool in array)
		{
			try
			{
				if (tool == null || tool.WasCollected || !tool.IsUsingTool)
				{
					continue;
				}
				usingTool = tool;
				if (!toolLogged)
				{
					toolLogged = true;
					Plugin.L.LogInfo("Tool in use: " + tool.GetIl2CppType().Name + " - it plays its animation");
				}
				return true;
			}
			catch
			{
			}
		}
		return false;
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
			if (ToolInUse())
			{
				return true;
			}
			if (nav == null)
			{
				return false;
			}
			PlayerTask currentTask = nav.CurrentTask;
			string text = ((currentTask != null) ? currentTask.name : "");
			if (text != lastTask)
			{
				Plugin.L.LogInfo((text.Length > 0) ? ("Player task: " + text) : ("Player task finished: " + lastTask));
				lastTask = text;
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
