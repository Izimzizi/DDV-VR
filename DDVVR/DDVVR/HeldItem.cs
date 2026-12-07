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

	// the character's two hand bones (null until found)
	internal static Transform LeftHandBone => lHand != null && !lHand.WasCollected ? lHand : null;

	internal static Transform RightHandBone => rHand != null && !rHand.WasCollected ? rHand : null;

	/// <summary>The bone holds a tool or item the game put in it (something drawn under it besides the fingers).</summary>
	internal static bool HoldsItem(Transform bone)
	{
		if (hand == null || hand.WasCollected || bone == null || bone.Pointer != hand.Pointer)
		{
			return false;
		}
		for (int c = 0; c < hand.childCount; c++)
		{
			Transform ch = hand.GetChild(c);
			if (ch != null && !ch.name.ToLowerInvariant().Contains("finger") && !CharacterHands.IsOurs(ch) && Shows(ch))
			{
				return true;
			}
		}
		return false;
	}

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
	private static int quickSearches;

	// the equipped tool when the tool list was last searched: the list is searched again only when it changes
	private static IntPtr toolsEquipped;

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
			if (VRRig.Ready && Game.FirstPerson)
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
		FingerEditor.Tick();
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
						long tq = PerfDiag.Now;
						CloudToWheel();
						PerfDiag.Named("pose: HeldItem cloud to wheel", tq);
						tq = PerfDiag.Now;
						FeetToGround();
						PerfDiag.Named("pose: HeldItem feet to ground", tq);
						tq = PerfDiag.Now;
						ShowOffToHand();
						PerfDiag.Named("pose: HeldItem show-off to hand", tq);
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
			grips.Clear();
			locks.Clear();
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
		if (!ToolRing.Centre(out var pos))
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
		// developer diagnostic (searches the whole scene): only with [Diagnostics] ToolDiag
		if (!Plugin.ToolDiag.Value || diagLogs >= 30 || Time.unscaledTime < nextDiag)
		{
			return;
		}
		nextDiag = Time.unscaledTime + 5f;
		try
		{
			foreach (Tool item in UnityEngine.Object.FindObjectsByType<Tool>(FindObjectsSortMode.None))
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
			Il2CppArrayBase<FishRipple> il2CppArrayBase = UnityEngine.Object.FindObjectsByType<FishRipple>(FindObjectsSortMode.None);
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
					foreach (Renderer item3 in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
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
		// keeps track of the hand holding a tool (every frame)
		FreeAim(i);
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
				Plugin.L.LogInfo("Shown item (" + showOff.GetChild(0).name + ") floats above your free controller");
			}
			Vector3 vector = FreeAim(i).position + Vector3.up * Plugin.RewardHeight.Value;
			Vector3 vector2 = vector - i.Head.position;
			vector2.y = 0f;
			showOff.position = vector;
			if (vector2.sqrMagnitude > 0.0001f)
			{
				showOff.rotation = Quaternion.LookRotation(-vector2.normalized, Vector3.up);
			}
		}
	}

	// The controller not holding the tool (a caught fish lands in the hand without the rod); the main one when
	// no tool is in a hand.
	private static Transform lastToolC;

	private static float lastToolAt = -100f;

	private static Transform FreeAim(VRRig rig)
	{
		Transform c = null;
		try
		{
			c = Active ? ToolController : null;
		}
		catch
		{
		}
		// the rod may be put away while the fish is shown: the hand that last held a tool
		float now = Time.unscaledTime;
		if (c != null)
		{
			lastToolC = c;
			lastToolAt = now;
		}
		else if (now - lastToolAt < 10f)
		{
			c = lastToolC;
		}
		if (c != null && c == rig.LeftHand && rig.RightAim != null)
		{
			return rig.RightAim;
		}
		if (c != null && c == rig.RightHand && rig.LeftAim != null)
		{
			return rig.LeftAim;
		}
		return rig.MainAim;
	}

	private static void CameraRewardToHand(VRRig rig)
	{
		if (Time.unscaledTime > nextCamRew)
		{
			nextCamRew = Time.unscaledTime + 1f;
			Il2CppArrayBase<CameraRelativeRewardPosition> il2CppArrayBase = UnityEngine.Object.FindObjectsByType<CameraRelativeRewardPosition>(FindObjectsSortMode.None);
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
				Plugin.L.LogInfo("Reward " + text + " (shown at " + Util.Path(transform) + ") floats above your free controller");
			}
			Transform mainAim = FreeAim(rig);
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
		// search the character's whole hierarchy only while the feet are not found (it costs several ms)
		if ((footL == null || footL.WasCollected || footR == null || footR.WasCollected) && Time.unscaledTime > nextFeet)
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
		// the tool still sits as the game's animation holds it
		ToolSwing.BeforePlace();
		CaptureAnimatedHand();
		try
		{
			// Character hands: the hand holding the item is lined up with its own controller (HandTarget) and the
			// item stays in the fist. Otherwise the item is placed by its own offset.
			bool own = CharacterHands.On;
			Quaternion quaternion;
			Vector3 vector2;
			if (own)
			{
				if (!HandTarget(hand, out vector2, out quaternion))
				{
					return;
				}
			}
			else
			{
				Transform mainHand = i.MainHand;
				float[] array = Current();
				quaternion = mainHand.rotation * Quaternion.Euler(array[3], array[4], array[5]);
				vector2 = mainHand.position + mainHand.rotation * new Vector3(array[0], array[1], array[2]);
			}
			// While fishing the rod stays on the controller ([Hands] RodInHand): the game's fishing animation
			// would otherwise hold the hand (and the rod) for the whole cast / wait / catch.
			usingNow = Using();
			bool grab = own && Grabbing;
			float num = ((!grab && !ItemCalibration.Active && Plugin.ItemAnimDetach.Value && usingNow && !(Plugin.RodInHand.Value && usingTool != null && usingTool.TryCast<FishingRod>() != null)) ? 0f : 1f);
			animatedGrip = num < 0.5f;
			// Local fix: some tools (fishing rod = avatarFull/root_rod) are not under the hand bone but on their
			// own animated bone next to the skeleton. Remember where they sit relative to the hand (as animated,
			// or with character hands where they settled in the fist)...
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
			if (grab)
			{
				// the tool floats in front of you / sits where you grabbed it
				GrabTick(i);
			}
			else if (own && Mirrored(hand))
			{
				// a hand drawn mirrored holds a mirrored tool, so the tool sits in it as the game holds it
				MirrorHeld();
			}
			if (pinT.Count > 0 || carriedLine != null || carriedRod != null)
			{
				ApplyPins();
			}
			if (own)
			{
				PlaceOtherHand();
			}
			ToolSwing.Placed();
			ToolPour.Placed();
			ToolCast.Placed();
		}
		catch
		{
		}
	}

	// ---------- character hands: each hand bone on a controller ----------
	// The game holds tools in one hand (the character's left). [Hands] ToolsHand picks the controller for that
	// hand; the other hand goes on the other controller. A hand on the other side's controller is drawn mirrored
	// (CharacterHands).
	// Each hand is lined up with its controller automatically: its grip (the point inside the fist, the line
	// from the little finger to the index knuckle, the way the knuckles point) comes from where the finger
	// bases sit on the hand bone, which the animation doesn't change. That grip frame is put on the controller's
	// grip frame: [Hands] HandOffsets "right" / "left" (position + turn in the controller's space; "Calibrate
	// right / left hand" fine-tunes it). Without its own entry a controller uses the mirror image of the other.

	internal sealed class GripFrame
	{
		public bool Ok;

		// in the hand bone's rotation space (no scale): knuckle direction, thumb side (handle axis), grip point
		public Vector3 F;

		public Vector3 T;

		public Vector3 G;
	}

	private static readonly Dictionary<IntPtr, GripFrame> grips = new Dictionary<IntPtr, GripFrame>();

	private static string handCfg;

	private static readonly Dictionary<string, float[]> handOffs = new Dictionary<string, float[]>();

	// The hand's frame on a controller, turned from its grip pose: the runtime's aim pose (SteamVR: the controller's
	// pointing ray - forward along the controller, up on its top), so the knuckles point where it points and the
	// thumb side is up, at the grip pose's point (the middle of the fist). Until the runtime gives an aim pose, the
	// grip pose tilted 25 deg forward (the old default).
	internal static Quaternion HandFrame(bool left)
	{
		VRRig rig = VRRig.I;
		if (rig != null && rig.GripToAim(left, out Quaternion q))
		{
			return q;
		}
		return Quaternion.Euler(25f, 0f, 0f);
	}

	// the grip frame on the hand's frame (HandFrame): no offset or tilt of our own
	private static readonly float[] defGrip = new float[6] { 0f, 0f, 0f, 0f, 0f, 0f };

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

	// The hand is drawn mirrored (it is on the other side's controller).
	internal static bool Mirrored(Transform bone)
	{
		return IsLeftBone(bone) != OnLeftController(bone);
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
		return OnLeftController(bone) ? "left" : "right";
	}

	private static float[] Mirror(float[] o)
	{
		return new float[6] { 0f - o[0], o[1], o[2], o[3], 0f - o[4], 0f - o[5] };
	}

	internal static float[] DefaultHandOffset(string key)
	{
		return (float[])defGrip.Clone();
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
			string key = part.Substring(0, eq).Trim();
			if (ok && (key == "left" || key == "right"))
			{
				handOffs[key] = o;
			}
		}
	}

	// The grip frame on a controller (px,py,pz, rx,ry,rz in the controller's space).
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
		// the controllers are mirror images of each other
		if (handOffs.TryGetValue((key == "left") ? "right" : "left", out o))
		{
			return Mirror(o);
		}
		return defGrip;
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

	internal static GripFrame Grip(Transform bone)
	{
		if (bone == null)
		{
			return null;
		}
		if (grips.TryGetValue(bone.Pointer, out GripFrame g))
		{
			return g;
		}
		g = new GripFrame();
		grips[bone.Pointer] = g;
		try
		{
			Vector3 wrist = bone.position;
			Quaternion inv = Quaternion.Inverse(bone.rotation);
			Vector3 knuckles = Vector3.zero;
			Vector3 thumb = Vector3.zero;
			bool hasThumb = false;
			int count = 0;
			int lo = int.MaxValue;
			int hi = int.MinValue;
			Vector3 index = Vector3.zero;
			Vector3 pinky = Vector3.zero;
			for (int c = 0; c < bone.childCount; c++)
			{
				Transform ch = bone.GetChild(c);
				string lower = ch.name.ToLowerInvariant();
				int at = lower.LastIndexOf("finger");
				if (at < 0)
				{
					continue;
				}
				string num = lower.Substring(at + 6).Trim();
				int n = (num.Length > 0 && char.IsDigit(num[0])) ? (num[0] - '0') : (-1);
				Vector3 d = inv * (ch.position - wrist);
				if (n == 0 || lower.Contains("thumb"))
				{
					thumb = d;
					hasThumb = true;
					continue;
				}
				knuckles += d;
				count++;
				if (n >= 0 && n < lo)
				{
					lo = n;
					index = d;
				}
				if (n >= 0 && n > hi)
				{
					hi = n;
					pinky = d;
				}
			}
			if (count == 0)
			{
				Plugin.L.LogInfo("Hand grip: no finger bones under " + bone.name + " - the controller offset is used as it is");
				return g;
			}
			knuckles /= count;
			float len = knuckles.magnitude;
			Vector3 f = knuckles / len;
			// the handle axis: from the little finger to the index knuckle (or toward the thumb)
			Vector3 side = (hi > lo) ? (index - pinky) : (hasThumb ? thumb : Vector3.zero);
			side -= Vector3.Dot(side, f) * f;
			if (side.sqrMagnitude < 1e-10f)
			{
				Plugin.L.LogInfo("Hand grip: can't tell the sides of " + bone.name + " - the controller offset is used as it is");
				return g;
			}
			Vector3 t = side.normalized;
			// palm: a right hand's is Cross(knuckles, thumb side), a left hand's the other way
			Vector3 palm = IsLeftBone(bone) ? Vector3.Cross(t, f) : Vector3.Cross(f, t);
			g.F = f;
			g.T = t;
			g.G = f * (0.7f * len) + palm * (0.35f * len);
			g.Ok = true;
			Plugin.L.LogInfo("Hand grip of " + bone.name + ": " + len.ToString("0.000") + " m to the knuckles, " + count + " fingers");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Hand grip: " + ex.Message);
		}
		return g;
	}

	// The thumb-side axis in world space (the mirror plane's normal for CharacterHands).
	internal static Vector3 HandleAxis(Transform bone)
	{
		return HandleAxisAt(bone, bone.rotation);
	}

	// The same for the bone turned to rot.
	internal static Vector3 HandleAxisAt(Transform bone, Quaternion rot)
	{
		GripFrame g = Grip(bone);
		return (g != null && g.Ok) ? (rot * g.T) : (rot * Vector3.forward);
	}

	// Where a hand bone goes so that its grip - as drawn, mirrored or not - sits on its controller's grip frame.
	internal static bool HandTarget(Transform bone, out Vector3 pos, out Quaternion rot)
	{
		pos = Vector3.zero;
		rot = Quaternion.identity;
		Transform c = ControllerFor(bone);
		if (c == null)
		{
			return false;
		}
		return HandTargetAt(bone, c.position, c.rotation * HandFrame(c == VRRig.I.LeftHand), Mirrored(bone), out pos, out rot);
	}

	// The same for a controller at cPos / cRot.
	internal static bool HandTargetAt(Transform bone, Vector3 cPos, Quaternion cRot, bool drawnMirrored, out Vector3 pos, out Quaternion rot)
	{
		float[] o = HandOffset(bone);
		Quaternion w = cRot * Quaternion.Euler(o[3], o[4], o[5]);
		Vector3 p = cPos + cRot * new Vector3(o[0], o[1], o[2]);
		GripFrame g = Grip(bone);
		if (g == null || !g.Ok)
		{
			pos = p;
			rot = w;
			return true;
		}
		Vector3 t = g.T;
		Vector3 gp = g.G;
		if (drawnMirrored)
		{
			// drawn mirrored across the plane through the bone, normal = thumb side
			gp -= 2f * Vector3.Dot(gp, t) * t;
			t = -t;
		}
		// knuckles -> the controller's forward, thumb side -> its up
		rot = w * Quaternion.Inverse(Quaternion.LookRotation(g.F, t));
		pos = p - rot * gp;
		return true;
	}

	// the cranking hand: which way along the crank handle its thumb points (set when the reel is taken)
	private static int handHoldId = -1;

	private static float handAlong = 1f;

	// The hand's grip point (inside the fist) and grip line (thumb side), in the hand bone's rotation space, as the
	// hand is drawn (mirrored or not).
	private static bool GripIn(Transform bone, out Vector3 gp, out Vector3 t)
	{
		gp = t = Vector3.zero;
		GripFrame g = Grip(bone);
		if (g == null || !g.Ok)
		{
			return false;
		}
		gp = g.G;
		t = g.T;
		if (Mirrored(bone))
		{
			gp -= 2f * Vector3.Dot(gp, t) * t;
			t = -t;
		}
		return true;
	}

	private static void PlaceOtherHand()
	{
		Transform other = OtherHandBone;
		if (other == null || !HandTarget(other, out Vector3 p, out Quaternion r))
		{
			return;
		}
		// cranking the reel: the fist is closed round the crank handle - its grip line (little finger to index,
		// inside the fist) along the handle's length, the middle of the fist on the handle. The handle turns freely
		// in the hand, as a real one does: the hand keeps your wrist's roll round the handle (it doesn't go round
		// with the reel and end up upside down), but can't twist off the handle's line.
		Transform rc = ToolReel.Hand;
		if (rc != null && RodModel.Knob(out Vector3 knob))
		{
			if (RodModel.KnobAxis(out Vector3 kAxis) && GripIn(other, out Vector3 gp, out Vector3 tAxis))
			{
				Vector3 tW = r * tAxis;
				// which way along the handle the thumb points: kept from when you took the reel
				if (ToolReel.HoldId != handHoldId)
				{
					handHoldId = ToolReel.HoldId;
					handAlong = (Vector3.Dot(tW, kAxis) < 0f) ? -1f : 1f;
				}
				r = Quaternion.FromToRotation(tW, kAxis * handAlong) * r;
				p = knob - r * gp;
			}
			else
			{
				p += knob - rc.position;
			}
		}
		other.SetPositionAndRotation(p, r);
	}

	// ---------- the held tool, mirrored with the hand ----------

	private static readonly List<Transform> mirrorList = new List<Transform>();

	private static void MirrorHeld()
	{
		Vector3 p = hand.position;
		Vector3 n = HandleAxis(hand).normalized;
		mirrorList.Clear();
		mirrorList.AddRange(looseT);
		// items on the hand bone itself (not the fingers)
		for (int c = 0; c < hand.childCount; c++)
		{
			Transform ch = hand.GetChild(c);
			if (ch != null && !ch.name.ToLowerInvariant().Contains("finger") && !CharacterHands.IsOurs(ch) && ch.GetComponentInChildren<Renderer>() != null)
			{
				mirrorList.Add(ch);
			}
		}
		for (int k = 0; k < mirrorList.Count; k++)
		{
			Transform t = mirrorList[k];
			try
			{
				if (t == null || t.WasCollected)
				{
					continue;
				}
				if (k >= looseT.Count)
				{
					Remember(t);
				}
				// a reflection = a turn plus flipping the local x axis
				Vector3 pos = t.position;
				Vector3 fwd = t.forward;
				Vector3 up = t.up;
				pos -= 2f * Vector3.Dot(pos - p, n) * n;
				fwd -= 2f * Vector3.Dot(fwd, n) * n;
				up -= 2f * Vector3.Dot(up, n) * n;
				t.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, up));
				Vector3 s = t.localScale;
				t.localScale = new Vector3(0f - s.x, s.y, s.z);
			}
			catch
			{
			}
		}
	}

	// ---------- grabbing tools ([Hands] GrabTools, with character hands) ----------
	// A tool you pick floats in front of you (as if held upright at chest height; it moves with you). Press a
	// grip with that controller near it and it attaches to the controller exactly where and how you grabbed it -
	// no need to keep holding the grip. Grab it again (with either hand) whenever you want to hold it differently
	// or move it to the other hand; the character's gripping hand goes with it (ToolsHand follows). Nothing is
	// saved: every time a tool is picked it floats again.
	// The tool is moved as a whole through a "virtual hand": the pose the character's item hand would need to
	// hold it there; everything carried (the tool, its anchors on the hand) keeps its place relative to it.

	private enum GrabState
	{
		None,
		Float,
		Held
	}

	private static GrabState grabState;

	private static string grabKey = "";

	private static float grabLastSeen;

	// the virtual hand relative to the holding controller
	private static Vector3 grabP;

	private static Quaternion grabR;

	private static Vector3 floatP;

	private static Quaternion floatR;

	private static bool heldLeft;

	private static readonly List<Transform> grabObjs = new List<Transform>();

	// Each carried object's place on the virtual hand. While the tool floats it follows the game (so it settles
	// the way the game holds it); from the grab on it is frozen, and the objects are moved even on frames the
	// game takes them out of the hand - nothing the animation does moves a grabbed tool.
	private sealed class GrabRel
	{
		public Transform T;

		public Vector3 P;

		public Quaternion R;
	}

	private static readonly Dictionary<IntPtr, GrabRel> grabRel = new Dictionary<IntPtr, GrabRel>();

	private const float GrabReach = 0.12f;

	internal static bool Grabbing
	{
		get
		{
			if (CharacterHands.On)
			{
				return Plugin.GrabTools.Value;
			}
			return false;
		}
	}

	// The carried tool: the grips of tools the game put in / near the hand, and items on the hand bone itself.
	// A drawn-or-not child of the held tool whose name contains this (e.g. the watering can's spout emitter).
	internal static Transform FindHeld(string part)
	{
		if (hand == null)
		{
			return null;
		}
		CollectHeld(headObjs);
		headObjs.AddRange(looseT);
		foreach (Transform t in headObjs)
		{
			if (t == null)
			{
				continue;
			}
			foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
			{
				if (c != null && c.name.ToLowerInvariant().Contains(part))
				{
					return c;
				}
			}
		}
		return null;
	}

	private static void CollectHeld(List<Transform> list)
	{
		list.Clear();
		list.AddRange(looseG);
		for (int c = 0; c < hand.childCount; c++)
		{
			Transform ch = hand.GetChild(c);
			if (ch != null && !ch.name.ToLowerInvariant().Contains("finger") && !CharacterHands.IsOurs(ch) && Shows(ch))
			{
				list.Add(ch);
			}
		}
	}

	// has something drawn besides effects
	private static bool Shows(Transform t)
	{
		foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
		{
			if (r != null && r.enabled && r.TryCast<ParticleSystemRenderer>() == null)
			{
				return true;
			}
		}
		return false;
	}

	private static void GrabTick(VRRig rig)
	{
		int loose = looseT.Count;
		CollectHeld(grabObjs);
		float now = Time.unscaledTime;
		if (grabObjs.Count == 0)
		{
			// put away (not just a frame or two out of the hand)
			if (now - grabLastSeen > 0.5f)
			{
				grabState = GrabState.None;
			}
			return;
		}
		grabLastSeen = now;
		for (int k = loose; k < grabObjs.Count; k++)
		{
			Remember(grabObjs[k]);
		}
		if (grabState == GrabState.None || CurrentItem != grabKey)
		{
			// a new tool: float it in front of you, about 35 cm ahead and 30 cm below your eyes
			grabKey = CurrentItem;
			grabState = GrabState.Float;
			grabRel.Clear();
			GrabVersion++;
			Transform head = rig.Head;
			Vector3 fwd = head.forward;
			fwd.y = 0f;
			if (fwd.sqrMagnitude < 1e-4f)
			{
				fwd = rig.Root.forward;
			}
			fwd.Normalize();
			Vector3 at = head.position + fwd * 0.35f + Vector3.down * 0.3f;
			floatP = rig.Root.InverseTransformPoint(at);
			floatR = Quaternion.Inverse(rig.Root.rotation) * Quaternion.LookRotation(fwd);
			Plugin.L.LogInfo("Grab: " + CurrentItem + " floats in front of you - grip near it to take it");
		}
		Vector3 hp;
		Quaternion hr;
		if (grabState == GrabState.Float)
		{
			// where an (unmirrored) hand holding it upright at that spot would be
			if (!HandTargetAt(hand, rig.Root.TransformPoint(floatP), rig.Root.rotation * floatR, drawnMirrored: false, out hp, out hr))
			{
				return;
			}
			// used while floating: it moves as the character's hand does in the game's animation (a swing, a dig...)
			AddHandAnimation(ref hp, ref hr);
		}
		else
		{
			Transform c = heldLeft ? rig.LeftHand : rig.RightHand;
			hp = c.position + c.rotation * grabP;
			hr = c.rotation * grabR;
		}
		Quaternion inv = Quaternion.Inverse(hand.rotation);
		foreach (Transform t in grabObjs)
		{
			if (grabState == GrabState.Float || !grabRel.ContainsKey(t.Pointer))
			{
				Vector3 p = inv * (t.position - hand.position);
				Quaternion r = inv * t.rotation;
				if (grabState == GrabState.Float)
				{
					FloatPlace(t, ref p, ref r);
				}
				grabRel[t.Pointer] = new GrabRel
				{
					T = t,
					P = p,
					R = r
				};
			}
		}
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected || !t.gameObject.activeInHierarchy)
			{
				continue;
			}
			if (!looseT.Contains(t))
			{
				Remember(t);
				// the rod out of the hand for a frame: its cast circle / hook still stay in the world
				FishingRod rod = t.GetComponent<FishingRod>();
				if (rod != null)
				{
					PinFishing(rod);
				}
			}
			t.SetPositionAndRotation(hp + hr * g.P, hr * g.R);
		}
		if (grabState == GrabState.Held && !heldLeft)
		{
			MirrorRodOnRight(rig.RightHand);
		}
		if (grabState == GrabState.Held)
		{
			ReelTick(rig);
		}
		TryGrab(rig, left: true, hp, hr);
		TryGrab(rig, left: false, hp, hr);
	}

	// A carried tool (the fishing rod) that hasn't settled in the character's hand yet is still moved by the game's
	// take-out animation, which holds it at the character's side: floating, it would hang off to one side or
	// inside you. Until it settles it floats with its grip on the float spot, in the pose it settled in last time
	// it was picked (when known). Once settled, that pose is remembered for the next time.
	private static readonly Dictionary<string, (Vector3 P, Quaternion R)> settledGrip = new Dictionary<string, (Vector3, Quaternion)>();

	private static void FloatPlace(Transform t, ref Vector3 p, ref Quaternion r)
	{
		int k = looseG.IndexOf(t);
		if (k < 0 || k >= looseT.Count)
		{
			return;
		}
		Transform root = looseT[k];
		if (root != null && locks.TryGetValue(root.Pointer, out ToolLock l) && l.Locked)
		{
			settledGrip[grabKey] = (p, r);
			return;
		}
		if (settledGrip.TryGetValue(grabKey, out var s))
		{
			p = s.P;
			r = s.R;
		}
		else
		{
			p = Vector3.zero;
		}
	}

	// bumped on every new float / grab (ToolSwing finds the tool head again)
	internal static int GrabVersion;

	// ---------- a floating tool moves with the game's animation when used ----------
	// The hand's animated pose relative to the character, now and when last not using the tool.
	private static Vector3 animP;

	private static Quaternion animR = Quaternion.identity;

	private static Vector3 restP;

	private static Quaternion restR = Quaternion.identity;

	private static bool haveRest;

	private static float animBlend;

	private static void CaptureAnimatedHand()
	{
		Transform pl = Game.PlayerT;
		if (pl == null || hand == null)
		{
			haveRest = false;
			return;
		}
		Quaternion inv = Quaternion.Inverse(pl.rotation);
		animP = inv * (hand.position - pl.position);
		animR = inv * hand.rotation;
		if (!Using())
		{
			restP = animP;
			restR = animR;
			haveRest = true;
		}
	}

	// The hand's move from its rest pose (in the character's space) added to a floating tool's hand pose: the tool
	// swings / digs / pours in front of you as if worked by magic.
	private static void AddHandAnimation(ref Vector3 hp, ref Quaternion hr)
	{
		Transform pl = Game.PlayerT;
		float target = (haveRest && usingNow && pl != null) ? 1f : 0f;
		animBlend = Mathf.MoveTowards(animBlend, target, Time.unscaledDeltaTime * 6f);
		if (animBlend <= 0f || pl == null || !haveRest)
		{
			return;
		}
		Quaternion pr = pl.rotation;
		Vector3 dPos = pr * (animP - restP);
		Quaternion dRot = pr * (animR * Quaternion.Inverse(restR)) * Quaternion.Inverse(pr);
		hp += dPos * animBlend;
		hr = Quaternion.Slerp(Quaternion.identity, dRot, animBlend) * hr;
	}

	// ---------- the fishing rod in the right hand, mirrored ----------
	// The game holds the rod in the character's left hand, reel on that hand's side. Grabbed with the right
	// controller it is mirrored across a plane along the rod, so the reel is on the other side of the rod for
	// that hand: the rod itself stays where it was grabbed.
	private static void MirrorRodOnRight(Transform c)
	{
		if (c == null)
		{
			return;
		}
		FishingRod rod = null;
		Transform handle = null;
		foreach (GrabRel g in grabRel.Values)
		{
			// what is grabbed is the rod's visual (bn_rod_01), under the object with the FishingRod
			if (g.T != null && !g.T.WasCollected)
			{
				rod = g.T.GetComponentInParent<FishingRod>() ?? g.T.GetComponentInChildren<FishingRod>(true);
				if (rod != null)
				{
					handle = g.T;
					break;
				}
			}
		}
		Transform tip = rod != null ? rod.fishingLineAttachStart : null;
		if (rod == null || tip == null || !tip.IsChildOf(handle))
		{
			return;
		}
		// the mirror plane runs along the rod, square to the side the reel sticks out on: the rod stays where you
		// grabbed it and the reel goes straight to the other side. It is fixed on the rod's handle (worked out once
		// per grab) - not taken from the bending tip or from how the controller is turned.
		if (mirrorHandle != handle.Pointer || mirrorVersion != GrabVersion)
		{
			mirrorHandle = handle.Pointer;
			mirrorVersion = GrabVersion;
			mirrorN = ReelSide(rod, handle, out _);
			if (mirrorN == Vector3.zero)
			{
				// no rod model to read: the controller's side when grabbed, kept on the rod from then on
				Vector3 a = tip.position - handle.position;
				Vector3 s = (a.sqrMagnitude < 1e-4f) ? c.right : (c.right - Vector3.Dot(c.right, a.normalized) * a.normalized);
				mirrorN = handle.InverseTransformDirection(s).normalized;
				Plugin.L.LogInfo("Rod mirror: no rod model, mirrored across the controller's side");
			}
		}
		Vector3 p = handle.position;
		Vector3 n = handle.TransformDirection(mirrorN);
		if (n.sqrMagnitude < 1e-8f)
		{
			return;
		}
		n.Normalize();
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected || !t.gameObject.activeInHierarchy)
			{
				continue;
			}
			Vector3 pos = t.position;
			Vector3 fwd = t.forward;
			Vector3 up = t.up;
			pos -= 2f * Vector3.Dot(pos - p, n) * n;
			fwd -= 2f * Vector3.Dot(fwd, n) * n;
			up -= 2f * Vector3.Dot(up, n) * n;
			t.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, up));
			Vector3 sc = t.localScale;
			t.localScale = new Vector3(0f - sc.x, sc.y, sc.z);
		}
	}

	// The grabbed rod's handle (bn_rod_01, under the object with the FishingRod), or false.
	private static bool GrabbedRod(out FishingRod rod, out Transform handle)
	{
		rod = null;
		handle = null;
		foreach (GrabRel g in grabRel.Values)
		{
			if (g.T != null && !g.T.WasCollected)
			{
				rod = g.T.GetComponentInParent<FishingRod>() ?? g.T.GetComponentInChildren<FishingRod>(true);
				if (rod != null)
				{
					handle = g.T;
					break;
				}
			}
		}
		Transform tip = rod != null ? rod.fishingLineAttachStart : null;
		return rod != null && tip != null && tip.IsChildOf(handle);
	}

	// ---------- the reel, cranked with the other hand (ToolReel) ----------
	private static IntPtr reelHandle;

	private static int reelVersion = -1;

	// the rod's axis and the reel's offset from it, in the handle's own space (from the model, once per grab)
	private static Vector3 reelSideLocal;

	private static Vector3 rodAxisLocal;

	private static void ReelTick(VRRig rig)
	{
		if (!GrabbedRod(out FishingRod rod, out Transform handle))
		{
			return;
		}
		if (reelHandle != handle.Pointer || reelVersion != GrabVersion)
		{
			reelHandle = handle.Pointer;
			reelVersion = GrabVersion;
			ReelSide(rod, handle, out rodAxisLocal, out reelSideLocal);
			if (rodAxisLocal == Vector3.zero)
			{
				// no rod model to read: the rod runs from the handle to its tip, as it is now
				rodAxisLocal = handle.InverseTransformVector(rod.fishingLineAttachStart.position - handle.position);
			}
		}
		// TransformVector keeps the mirror (the handle's negative scale): the reel is on the mirrored side in the
		// right hand
		// the rod drawn with a reel that turns (its real centre and axle), else the reel estimated from the model
		Vector3 reelC = Vector3.zero, reelA = Vector3.zero;
		bool model = Plugin.TwoHandedReel.Value && RodModel.Tick(rod, handle, rodAxisLocal, ToolReel.Angle, out reelC, out reelA);
		ToolReel.Tick(rig, heldLeft, handle, handle.TransformVector(rodAxisLocal), handle.TransformVector(reelSideLocal), model, reelC, reelA);
		if (model)
		{
			RodModel.SetAngle(ToolReel.Angle);
		}
	}

	private static IntPtr mirrorHandle;

	private static int mirrorVersion = -1;

	// the mirror plane's normal, in the handle's own space
	private static Vector3 mirrorN;

	// The side the reel sticks out on, in the handle's space, from the rod's skinned mesh in its straight bind
	// pose: the rod runs from the handle bone to the furthest bone, and the mesh's centre lies off that line
	// towards the reel. Zero if there is no such mesh.
	private static Vector3 ReelSide(FishingRod rod, Transform handle, out Vector3 axisLocal)
	{
		return ReelSide(rod, handle, out axisLocal, out _);
	}

	// also the reel's offset from the rod (in the handle's space, not normalised)
	private static Vector3 ReelSide(FishingRod rod, Transform handle, out Vector3 axisLocal, out Vector3 offLocal)
	{
		axisLocal = Vector3.zero;
		offLocal = Vector3.zero;
		foreach (SkinnedMeshRenderer smr in rod.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (smr == null || smr.sharedMesh == null)
			{
				continue;
			}
			Mesh m = smr.sharedMesh;
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Transform> bones = smr.bones;
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Matrix4x4> bp = m.bindposes;
			if (bones == null || bp == null)
			{
				continue;
			}
			int n = Math.Min(bones.Length, bp.Length);
			int h = -1;
			for (int i = 0; i < n; i++)
			{
				if (bones[i] != null && bones[i].Pointer == handle.Pointer)
				{
					h = i;
					break;
				}
			}
			if (h < 0)
			{
				continue;
			}
			Vector3 b0 = bp[h].inverse.MultiplyPoint3x4(Vector3.zero);
			Vector3 end = b0;
			float far = 0f;
			for (int i = 0; i < n; i++)
			{
				Vector3 bi = bp[i].inverse.MultiplyPoint3x4(Vector3.zero);
				float d = (bi - b0).sqrMagnitude;
				if (d > far)
				{
					far = d;
					end = bi;
				}
			}
			if (far < 1e-4f)
			{
				continue;
			}
			Vector3 a = (end - b0).normalized;
			Vector3 off = m.bounds.center - b0;
			off -= Vector3.Dot(off, a) * a;
			if (off.sqrMagnitude < 1e-10f)
			{
				continue;
			}
			Vector3 local = bp[h].MultiplyVector(off).normalized;
			axisLocal = bp[h].MultiplyVector(a).normalized;
			offLocal = bp[h].MultiplyVector(off);
			Plugin.L.LogInfo("Rod mirror: reel side " + local.ToString("F2") + " on " + handle.name + " (mesh " + m.name + ", " + (off.magnitude * 100f).ToString("F1") + " cm off the rod, mesh " + (m.isReadable ? "readable" : "not readable") + ", " + m.vertexCount + " vertices)");
			return local;
		}
		return Vector3.zero;
	}

	// The controller the held tool moves with (null while it floats).
	internal static Transform ToolController
	{
		get
		{
			VRRig rig = VRRig.I;
			if (rig == null || hand == null)
			{
				return null;
			}
			if (Grabbing)
			{
				if (grabState != GrabState.Held)
				{
					return null;
				}
				return heldLeft ? rig.LeftHand : rig.RightHand;
			}
			return CharacterHands.On ? ControllerFor(hand) : rig.MainHand;
		}
	}

	private static readonly List<Transform> headObjs = new List<Transform>();

	// The two ends of the held tool along its length, as points on one of the held objects (in its own space):
	// the middle of each end face of the box around what is drawn of it (effects and the cast circle left out).
	internal static bool ToolEnds(out Transform obj, out Vector3 endA, out Vector3 endB)
	{
		obj = null;
		endA = endB = default(Vector3);
		if (hand == null)
		{
			return false;
		}
		CollectHeld(headObjs);
		headObjs.AddRange(looseT);
		foreach (Transform t in headObjs)
		{
			if (t == null)
			{
				continue;
			}
			headPts.Clear();
			foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
			{
				if (r == null || !r.enabled || r.TryCast<ParticleSystemRenderer>() != null || r.TryCast<SpriteRenderer>() != null)
				{
					continue;
				}
				Bounds lb = r.localBounds;
				SkinnedMeshRenderer sk = r.TryCast<SkinnedMeshRenderer>();
				Transform space = (sk != null && sk.rootBone != null) ? sk.rootBone : r.transform;
				Vector3 e = lb.extents;
				for (int k = 0; k < 8; k++)
				{
					Vector3 corner = lb.center + new Vector3((k & 1) != 0 ? e.x : -e.x, (k & 2) != 0 ? e.y : -e.y, (k & 4) != 0 ? e.z : -e.z);
					headPts.Add(t.InverseTransformPoint(space.TransformPoint(corner)));
				}
			}
			if (headPts.Count == 0)
			{
				continue;
			}
			Vector3 min = headPts[0], max = headPts[0];
			foreach (Vector3 q in headPts)
			{
				min = Vector3.Min(min, q);
				max = Vector3.Max(max, q);
			}
			Vector3 size = max - min;
			int axis = (size.x >= size.y && size.x >= size.z) ? 0 : (size.y >= size.z ? 1 : 2);
			Vector3 mid = (min + max) * 0.5f;
			endA = mid;
			endB = mid;
			endA[axis] = min[axis];
			endB[axis] = max[axis];
			obj = t;
			return true;
		}
		return false;
	}

	// Which end is the head, per tool, learned from the game's own animation (ToolSwing): "item=A" or "item=B".
	private static readonly Dictionary<string, bool> headIsB = new Dictionary<string, bool>();

	private static bool headsLoaded;

	private static void LoadHeads()
	{
		if (headsLoaded)
		{
			return;
		}
		headsLoaded = true;
		foreach (string part in Plugin.ToolHeadEnds.Value.Split(';'))
		{
			int eq = part.IndexOf('=');
			if (eq > 0)
			{
				headIsB[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim() == "B";
			}
		}
	}

	internal static void LearnHead(bool isB)
	{
		LoadHeads();
		string key = CurrentItem;
		if (key.Length == 0 || (headIsB.TryGetValue(key, out bool was) && was == isB))
		{
			return;
		}
		headIsB[key] = isB;
		List<string> parts = new List<string>();
		foreach (KeyValuePair<string, bool> kv in headIsB)
		{
			parts.Add(kv.Key + "=" + (kv.Value ? "B" : "A"));
		}
		Plugin.ToolHeadEnds.Value = string.Join(";", parts);
		Plugin.L.LogInfo("Tool head: " + key + " - learned which end is the head from the game's animation");
	}

	// Where the tool's head and handle end are, as points on one of the held objects (in its own space). The
	// head is the end learned from the game's animation, else (not learned yet) the end further from where the
	// game holds the tool. A little in from the very ends.
	internal static bool ToolHeadInTool(out Transform obj, out Vector3 head, out Vector3 tail, out bool learned)
	{
		head = tail = default(Vector3);
		learned = false;
		if (!ToolEnds(out obj, out Vector3 a, out Vector3 b))
		{
			return false;
		}
		LoadHeads();
		bool isB;
		if (headIsB.TryGetValue(CurrentItem, out bool l))
		{
			isB = l;
			learned = true;
		}
		else
		{
			Vector3 handIn = obj.InverseTransformPoint(hand.position);
			isB = (b - handIn).sqrMagnitude > (a - handIn).sqrMagnitude;
		}
		Vector3 mid = (a + b) * 0.5f;
		head = Vector3.Lerp(mid, isB ? b : a, 0.95f);
		tail = Vector3.Lerp(mid, isB ? a : b, 0.95f);
		return true;
	}

	private static readonly List<Vector3> headPts = new List<Vector3>();

	private static void TryGrab(VRRig rig, bool left, Vector3 hp, Quaternion hr)
	{
		Transform c = left ? rig.LeftHand : rig.RightHand;
		if (c == null)
		{
			return;
		}
		bool main = c == rig.MainHand;
		if (!Controls.Pressed(main ? global::DDVVR.Hand.Main : global::DDVVR.Hand.Off, Btn.Grip) || !Near(c.position))
		{
			return;
		}
		// the other hand gripping near the reel of the held rod takes the reel, not the rod
		if (grabState == GrabState.Held && left != heldLeft && ToolReel.TryTake(c, left, main))
		{
			return;
		}
		Quaternion inv = Quaternion.Inverse(c.rotation);
		grabP = inv * (hp - c.position);
		grabR = inv * hr;
		grabState = GrabState.Held;
		heldLeft = left;
		GrabVersion++;
		// the character's gripping hand goes to the hand that holds the tool
		string side = left ? "Left" : "Right";
		if (Plugin.ToolsHand.Value != side)
		{
			Plugin.ToolsHand.Value = side;
		}
		Controls.Haptic(main ? global::DDVVR.Hand.Main : global::DDVVR.Hand.Off, 0.6f, 0.08f);
		Plugin.L.LogInfo("Grab: " + CurrentItem + " in your " + side.ToLowerInvariant() + " hand");
	}

	// Close enough to grab: near a drawn part of the tool (the whole tool, not just its grip - the rod's mesh
	// hangs off root_rod; not the cast circle on the ground) or near a grip point.
	private static bool Near(Vector3 p)
	{
		const float reach2 = GrabReach * GrabReach;
		foreach (Transform t in grabObjs)
		{
			if (t != null && (t.position - p).sqrMagnitude < 4f * reach2)
			{
				return true;
			}
		}
		for (int k = 0; k < looseT.Count + grabObjs.Count; k++)
		{
			Transform t = (k < looseT.Count) ? looseT[k] : grabObjs[k - looseT.Count];
			if (t == null)
			{
				continue;
			}
			foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
			{
				if (r != null && r.enabled && r.TryCast<ParticleSystemRenderer>() == null && r.TryCast<SpriteRenderer>() == null && r.bounds.SqrDistance(p) < reach2)
				{
					return true;
				}
			}
		}
		return false;
	}

	// ---------- the tool stays where it settled in the fist ----------
	// The game moves a carried tool around in the hand as the character changes pose (standing, walking,
	// getting ready). With character hands the tool's place in the hand is taken once it has held still for
	// half a second after coming into the hand, and kept until it leaves the hand (while it is used with
	// ItemAnimDetach the game's animation shows instead).

	private sealed class ToolLock
	{
		public Vector3 P;

		public Quaternion R;

		public bool Locked;

		public float StillSince;

		public float LastSeen;

		public Vector3 LastP;

		public Quaternion LastR;
	}

	private static readonly Dictionary<IntPtr, ToolLock> locks = new Dictionary<IntPtr, ToolLock>();

	private static bool usingNow;

	private static bool animatedGrip;

	private static void LockTool(Transform t, ref Vector3 relP, ref Quaternion relR)
	{
		float now = Time.unscaledTime;
		if (!locks.TryGetValue(t.Pointer, out ToolLock l) || now - l.LastSeen > 1f)
		{
			l = new ToolLock
			{
				StillSince = now,
				LastP = relP,
				LastR = relR
			};
			locks[t.Pointer] = l;
		}
		l.LastSeen = now;
		if (!l.Locked)
		{
			if (usingNow || Vector3.Distance(relP, l.LastP) > 0.004f || Quaternion.Angle(relR, l.LastR) > 1.5f)
			{
				l.StillSince = now;
			}
			l.LastP = relP;
			l.LastR = relR;
			if (now - l.StillSince > 0.5f)
			{
				l.Locked = true;
				l.P = relP;
				l.R = relR;
				Plugin.L.LogInfo("Held item: " + t.name + " settled in the hand - kept there");
			}
			return;
		}
		if (!animatedGrip)
		{
			relP = l.P;
			relR = l.R;
		}
	}

	private static readonly List<Transform> looseT = new List<Transform>();

	private static readonly List<Vector3> looseP = new List<Vector3>();

	private static readonly List<Quaternion> looseR = new List<Quaternion>();

	// each carried tool's grip (fishing rod: bn_rod_01 - the handle is animated inside root_rod)
	private static readonly List<Transform> looseG = new List<Transform>();

	private static readonly HashSet<string> looseLogged = new HashSet<string>();

	// Children of a carried tool that the game places in the world (the fishing rod's cast circle, and the
	// hook / bobber once it is thrown): they keep their world pose when the tool is moved to the hand.
	private static readonly List<Transform> pinT = new List<Transform>();

	private static readonly List<Vector3> pinP = new List<Vector3>();

	private static readonly List<Quaternion> pinR = new List<Quaternion>();

	private static FishingLine carriedLine;

	private static FishingRod carriedRod;

	private static string hookLogged = "";

	// the short string from the rod tip to the hook before a cast (the game draws no line then)
	private static LineRenderer hookString;

	private static int hookStringFrame = -1;

	private static FishingRod baubleRod;

	private static Transform bauble;

	private static Vector3 baubleCentre;

	private const float HookDrop = 0.18f;

	// Hangs the hook upright on a short string under the rod tip: its line socket straight below the tip, the
	// body of the bauble below its socket (the game animates it wobbling about, and upside down in your hand).
	private static void HangHook(FishingRod rod, Transform hook, Transform tip)
	{
		Transform end = rod.fishingLineAttachEnd;
		if (end == null || !end.IsChildOf(hook))
		{
			Remember(hook);
			hook.position = tip.position + Vector3.down * HookDrop;
			return;
		}
		if (baubleRod != rod || bauble == null || bauble.WasCollected)
		{
			baubleRod = rod;
			bauble = null;
			foreach (MeshRenderer r in hook.GetComponentsInChildren<MeshRenderer>(true))
			{
				if (r != null && r.name.Contains("bauble"))
				{
					bauble = r.transform;
					MeshFilter mf = r.GetComponent<MeshFilter>();
					baubleCentre = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.center : Vector3.zero;
					break;
				}
			}
		}
		Remember(hook);
		if (bauble != null)
		{
			Vector3 up = end.position - bauble.TransformPoint(baubleCentre);
			if (up.sqrMagnitude > 1e-6f)
			{
				hook.rotation = Quaternion.FromToRotation(up, Vector3.up) * hook.rotation;
			}
		}
		Vector3 hangAt = tip.position + Vector3.down * HookDrop;
		hook.position += hangAt - end.position;
		DrawHookString(tip.position, end.position);
	}

	private static void DrawHookString(Vector3 a, Vector3 b)
	{
		if (hookString == null || hookString.WasCollected)
		{
			GameObject go = new GameObject("DDVVR_HookString");
			UnityEngine.Object.DontDestroyOnLoad(go);
			hookString = go.AddComponent<LineRenderer>();
			hookString.useWorldSpace = true;
			hookString.positionCount = 2;
			hookString.startWidth = hookString.endWidth = 0.004f;
			hookString.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			hookString.receiveShadows = false;
			Material m = null;
			try
			{
				LineRenderer game = carriedLine != null ? carriedLine.GetComponent<LineRenderer>() : null;
				m = game != null ? game.sharedMaterial : null;
			}
			catch
			{
			}
			hookString.sharedMaterial = m ?? Util.MakeUnlitMaterial(new Color(0.95f, 0.95f, 0.9f, 1f), 3000);
			hookString.startColor = hookString.endColor = new Color(0.95f, 0.95f, 0.9f, 1f);
		}
		hookString.SetPosition(0, a);
		hookString.SetPosition(1, b);
		hookString.enabled = true;
		hookStringFrame = Time.frameCount;
	}

	private static int hookLogs;

	// Where the hook is and what is drawn of it, compared with the rod tip (to find the hook that was missing).
	private static void LogHook(FishingRod rod, Transform hook, Transform tip, bool placing)
	{
		try
		{
			System.Text.StringBuilder sb = new System.Text.StringBuilder("Fishing hook (" + rod.bobberState + "): ");
			sb.Append(hook != null ? Util.Path(hook) + (hook.gameObject.activeInHierarchy ? " shown" : " hidden") : "none");
			if (hook != null && tip != null)
			{
				sb.Append(", " + Vector3.Distance(hook.position, tip.position).ToString("0.00") + " m from the rod tip" + (placing ? " - hung from the tip" : ""));
			}
			foreach (Renderer r in rod.GetComponentsInChildren<Renderer>(true))
			{
				if (r == null)
				{
					continue;
				}
				string n = Util.Path(r.transform);
				if (n.Contains("hook") || n.Contains("bauble") || n.Contains("bobber") || n.Contains("Bobber") || r.TryCast<LineRenderer>() != null)
				{
					sb.Append("\n    " + r.GetIl2CppType().Name + " " + n + (r.enabled && r.gameObject.activeInHierarchy ? "" : " (hidden)") + ", centre " + (tip != null ? Vector3.Distance(r.bounds.center, tip.position).ToString("0.00") + " m from the tip" : ""));
				}
			}
			Plugin.L.LogInfo(sb.ToString());
		}
		catch
		{
		}
	}

	// the fishing rod carried this frame (set while placing it), or null
	internal static FishingRod CarriedRod => carriedRod;

	// Local poses as the game left them, put back after the frame is drawn. Moving the rod (and putting the
	// circle / hook back in the world) changes their local poses; if those stayed, the next frame's animation
	// would carry the change along and the cast circle would drift further every frame.
	private static readonly List<Transform> undoT = new List<Transform>();

	private static readonly List<Vector3> undoP = new List<Vector3>();

	private static readonly List<Quaternion> undoR = new List<Quaternion>();

	private static readonly List<Vector3> undoS = new List<Vector3>();

	private static void Remember(Transform t)
	{
		undoT.Add(t);
		undoP.Add(t.localPosition);
		undoR.Add(t.localRotation);
		undoS.Add(t.localScale);
	}

	internal static void EndOfFrame()
	{
		ToolReel.EndOfFrame();
		RodModel.EndOfFrame();
		// the string is drawn only in a frame the hook was hung
		if (hookString != null && !hookString.WasCollected && hookString.enabled && hookStringFrame != Time.frameCount)
		{
			hookString.enabled = false;
		}
		for (int i = undoT.Count - 1; i >= 0; i--)
		{
			try
			{
				Transform t = undoT[i];
				if (t != null && !t.WasCollected)
				{
					t.localPosition = undoP[i];
					t.localRotation = undoR[i];
					t.localScale = undoS[i];
				}
			}
			catch
			{
			}
		}
		undoT.Clear();
		undoP.Clear();
		undoR.Clear();
		undoS.Clear();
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
			carriedRod = rod;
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
		looseG.Clear();
		pinT.Clear();
		pinP.Clear();
		pinR.Clear();
		carriedLine = null;
		carriedRod = null;
		// The scene-wide search for tools costs several ms. A tool in use is the equipped one, so search again only
		// when the player's equipped tool changes (or every 30 s, for safety), not every second as before.
		IntPtr eq = IntPtr.Zero;
		try
		{
			Tool e = Game.Ply?.Toolbox?.EquippedTool;
			eq = (e == null) ? IntPtr.Zero : e.Pointer;
		}
		catch
		{
		}
		if (tools == null || eq != toolsEquipped || Time.unscaledTime > nextTools)
		{
			// The fishing rod's own bone (root_rod) is switched on a moment after the rod is equipped, and may be
			// created then: inactive tools are included, and the search is repeated a few times in the first
			// seconds after a change, or the rod would stay unseen (at the character's side, not grabbable) for 30 s.
			if (eq != toolsEquipped)
			{
				quickSearches = 4;
			}
			toolsEquipped = eq;
			nextTools = Time.unscaledTime + (quickSearches-- > 0 ? 0.5f : 30f);
			try
			{
				tools = UnityEngine.Object.FindObjectsByType<Tool>(FindObjectsInactive.Include, FindObjectsSortMode.None);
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
				Vector3 relP = inv * (t.position - hand.position);
				Quaternion relR = inv * t.rotation;
				if (CharacterHands.On)
				{
					LockTool(t, ref relP, ref relR);
				}
				looseT.Add(t);
				looseP.Add(relP);
				looseR.Add(relR);
				looseG.Add(Grip(tool, t));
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
	}

	private static void ApplyPins()
	{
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
		// not cast yet: the hook hangs from the rod tip in your hand (the game leaves it where its own animated rod
		// is, which can be in the floor)
		try
		{
			if (carriedRod != null && !carriedRod.WasCollected)
			{
				FishingRod.BobberState st = carriedRod.bobberState;
				Transform hook = carriedRod.HookRoot;
				Transform tip = carriedRod.fishingLineAttachStart;
				bool place = (st == FishingRod.BobberState.None || st == FishingRod.BobberState.WaitingForThrow) && hook != null && tip != null && hook.gameObject.activeInHierarchy && !tip.IsChildOf(hook);
				string seen = st + "/" + (hook != null && hook.gameObject.activeInHierarchy);
				if (seen != hookLogged && hookLogs++ < 20)
				{
					hookLogged = seen;
					LogHook(carriedRod, hook, tip, place);
				}
				if (place)
				{
					HangHook(carriedRod, hook, tip);
				}
			}
		}
		catch
		{
		}
		// the line was drawn in LateUpdate from where the rod was; draw it again from the rod tip in the hand
		try
		{
			if (carriedLine != null && !carriedLine.WasCollected && carriedLine.isActiveAndEnabled)
			{
				// the line's ends are positions the rod set in its LateUpdate, before the rod was moved here:
				// take them from the rod tip (and the hook) again
				if (carriedRod != null && !carriedRod.WasCollected)
				{
					Transform a = carriedRod.fishingLineAttachStart;
					Transform b = carriedRod.fishingLineAttachEnd;
					if (a != null)
					{
						carriedLine.lineStart = a.position;
					}
					if (b != null)
					{
						carriedLine.lineEnd = b.position;
					}
				}
				carriedLine.UpdatePoints();
			}
		}
		catch
		{
		}
	}

	// the tool the character is using right now (set by ToolInUse)
	private static Tool usingTool;

	// The player is doing something (using a tool, a task other than walking).
	internal static bool PlayerBusy()
	{
		return Using();
	}

	private static bool ToolInUse()
	{
		if (tools == null || Time.unscaledTime > nextTools)
		{
			nextTools = Time.unscaledTime + 1f;
			try
			{
				tools = UnityEngine.Object.FindObjectsByType<Tool>(FindObjectsInactive.Include, FindObjectsSortMode.None);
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
