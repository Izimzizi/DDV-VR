using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DDVVR;

/// <summary>
/// Hearing the game from your head ([Audio] HearFromHead). The game plays its sound through Wwise, which hears from
/// its default listeners (AkAudioListener; the game's sits on its camera rig, moved by Mdl.Audio.AudioListenerOffset),
/// so sounds came from where the game's camera faced, not from where you look.
/// Our own listener ("VR_Ears") becomes the only default listener and follows your head every frame:
///  - first person and the game's camera views: at your head;
///  - diorama / build table: as if you were life size, standing at the table's middle (the head's offset from the
///    table divided by the table's scale), turned the way your head is.
/// Game listeners that switch on later are taken off the default list as they enable (AkAudioListener.OnEnable),
/// and given back when the setting is switched off.
/// </summary>
internal static class HeadAudio
{
	private static Transform ears;
	private static AkAudioListener listener;
	private static IntPtr ours;
	private static bool on;
	private static readonly List<AkAudioListener> demoted = new List<AkAudioListener>();

	public static void Install(Harmony h)
	{
		try
		{
			h.Patch(AccessTools.Method(typeof(AkAudioListener), "OnEnable"), postfix: new HarmonyMethod(typeof(HeadAudio), nameof(ListenerEnabled)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Wwise listener hook not installed: " + ex.Message);
		}
	}

	public static void Create()
	{
		try
		{
			var go = new GameObject("VR_Ears");
			go.SetActive(false);
			UnityEngine.Object.DontDestroyOnLoad(go);
			ears = go.transform;
			listener = go.AddComponent<AkAudioListener>();
			ours = listener.Pointer;
			listener.isDefaultListener = false;
			go.SetActive(true);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Could not make the VR ears (Wwise listener): " + ex.Message);
			listener = null;
		}
		Plugin.HearFromHead.SettingChanged += (object s, System.EventArgs e) => Apply();
		Apply();
	}

	/// <summary>[Audio] HearFromHead on (and VR running): ours is the default listener, the game's are not; off: the
	/// other way round.</summary>
	public static void Apply()
	{
		bool want = Plugin.HearFromHead.Value && listener != null && VRRig.Ready;
		if (want == on)
		{
			return;
		}
		on = want;
		try
		{
			if (on)
			{
				listener.SetIsDefaultListener(true);
				foreach (AkAudioListener l in UnityEngine.Object.FindObjectsByType<AkAudioListener>(FindObjectsSortMode.None))
				{
					Demote(l);
				}
			}
			else
			{
				listener?.SetIsDefaultListener(false);
				foreach (AkAudioListener l in demoted)
				{
					if (l != null && !l.WasCollected)
					{
						l.SetIsDefaultListener(true);
					}
				}
				demoted.Clear();
			}
			Plugin.L.LogInfo("Sound heard from " + (on ? "your head (VR ears)" : "the game's listener"));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Switching the Wwise listener failed: " + ex.Message);
		}
	}

	private static void Demote(AkAudioListener l)
	{
		if (l == null || l.Pointer == ours || !l.isDefaultListener)
		{
			return;
		}
		l.SetIsDefaultListener(false);
		demoted.Add(l);
		Plugin.L.LogInfo("Game sound listener " + Util.Path(l.transform) + " replaced by the VR ears");
	}

	private static void ListenerEnabled(AkAudioListener __instance)
	{
		if (!on)
		{
			return;
		}
		try
		{
			demoted.RemoveAll(l => l == null || l.WasCollected);
			Demote(__instance);
		}
		catch
		{
		}
	}

	/// <summary>Every frame after the poses (VRRig.BeforeRender).</summary>
	public static void Follow(VRRig rig)
	{
		if (!on || ears == null || !rig.TrackingValid)
		{
			return;
		}
		Vector3 head = rig.Head.position;
		if (ViewAnchor.Point == ViewAnchor.Kind.Table)
		{
			Vector3 middle = rig.Root.position;
			head = middle + (head - middle) / Mathf.Max(0.01f, VRRig.S);
		}
		ears.SetPositionAndRotation(head, rig.Head.rotation);
	}
}
