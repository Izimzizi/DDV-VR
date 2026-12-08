using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Hearing the game from your head ([Audio] HearFromHead). The game plays its sound through Wwise, which hears from
/// the game's listener (an AkAudioListener on SystemRoot/PlayerCamera/PlayerCamera_AudioListener, which is also the
/// Wwise Spatial Audio listener and sits in the game's audio rooms), so sounds came from where the game's camera
/// faced, not from where you look.
/// The game's own listener is kept (a listener of our own heard nothing: it was in none of the game's rooms). Only
/// the pose Wwise reads changes: around AkGameObj.UpdateImpl, the call in which Wwise takes a game object's position
/// and orientation, the listener is put on your head and straight back, so nothing else of the game sees it move.
///  - first person and the game's camera views: at your head;
///  - diorama / build table: as if you were life size, standing at the table's middle (the head's offset from the
///    table divided by the table's scale), turned the way your head is.
/// </summary>
internal static class HeadAudio
{
	// the AkGameObj of each of the game's default listeners
	private static readonly HashSet<IntPtr> listeners = new HashSet<IntPtr>();
	private static bool on;

	// where the ears are this frame (VRRig.BeforeRender)
	private static Vector3 earPos;
	private static Quaternion earRot = Quaternion.identity;
	private static bool earKnown;

	// the listener's own pose while Wwise reads ours
	private static Vector3 keptPos;
	private static Quaternion keptRot;
	private static Transform moved;

	public static void ApplyPatches(Harmony harmony)
	{
		try
		{
			harmony.Patch(AccessTools.Method(typeof(AkGameObj), nameof(AkGameObj.UpdateImpl)), prefix: new HarmonyMethod(typeof(HeadAudio), nameof(BeforeWwiseReads)), postfix: new HarmonyMethod(typeof(HeadAudio), nameof(AfterWwiseRead)));
			harmony.Patch(AccessTools.Method(typeof(AkAudioListener), "OnEnable"), postfix: new HarmonyMethod(typeof(HeadAudio), nameof(ListenerEnabled)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Wwise listener hook not installed: " + ex.Message);
		}
	}

	public static void Create()
	{
		Plugin.HearFromHead.SettingChanged += (object s, EventArgs e) => Apply();
		Apply();
	}

	/// <summary>[Audio] HearFromHead on and VR running: the game's listeners hear from your head.</summary>
	public static void Apply()
	{
		bool want = Plugin.HearFromHead.Value && VRRig.Ready;
		if (want == on)
		{
			return;
		}
		on = want;
		if (on)
		{
			try
			{
				foreach (AkAudioListener l in UnityEngine.Object.FindObjectsByType<AkAudioListener>(FindObjectsSortMode.None))
				{
					Add(l);
				}
			}
			catch (Exception ex)
			{
				Plugin.L.LogWarning("Looking for the game's sound listener failed: " + ex.Message);
			}
		}
		Plugin.L.LogInfo("Sound heard from " + (on ? "your head" : "the game's camera"));
	}

	private static void Add(AkAudioListener l)
	{
		if (l == null || !l.isDefaultListener)
		{
			return;
		}
		AkGameObj g = l.GetComponent<AkGameObj>();
		if (g != null && listeners.Add(g.Pointer))
		{
			Plugin.L.LogInfo("Game sound listener " + Util.Path(l.transform) + " hears from your head");
		}
	}

	private static void ListenerEnabled(AkAudioListener __instance)
	{
		try
		{
			Add(__instance);
		}
		catch
		{
		}
	}

	private static void BeforeWwiseReads(AkGameObj __instance)
	{
		if (!on || !earKnown || !listeners.Contains(__instance.Pointer))
		{
			return;
		}
		try
		{
			Transform t = __instance.transform;
			keptPos = t.position;
			keptRot = t.rotation;
			t.SetPositionAndRotation(earPos, earRot);
			moved = t;
		}
		catch
		{
			moved = null;
		}
	}

	private static void AfterWwiseRead()
	{
		if (moved == null)
		{
			return;
		}
		try
		{
			moved.SetPositionAndRotation(keptPos, keptRot);
		}
		catch
		{
		}
		moved = null;
	}

	/// <summary>Every frame after the poses (VRRig.BeforeRender): where the ears go.</summary>
	public static void Follow(VRRig rig)
	{
		earKnown = on && rig.TrackingValid;
		if (!earKnown)
		{
			return;
		}
		Vector3 head = rig.Head.position;
		if (ViewAnchor.Point == ViewAnchor.Kind.Table)
		{
			Vector3 middle = rig.Root.position;
			head = middle + (head - middle) / Mathf.Max(0.01f, VRRig.S);
		}
		earPos = head;
		earRot = rig.Head.rotation;
	}
}
