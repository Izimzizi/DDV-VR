using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// The mod's objects that live across scene loads, kept through the game's own reset. "Return to title" loads the
/// game's reset scene: its Reset object (Reset.ResetGame) destroys every object in the DontDestroyOnLoad scene whose
/// name is not on its gameObjectsToKeep list, then boots the game again. That took the VR rig, the eye cameras and
/// the VR behaviour with it, and the game died. Every such object of ours is made through Keep, and Reset.Start
/// (no arguments: safe to patch) adds their names to the list before the reset runs.
/// </summary>
internal static class KeepOnReset
{
	private static readonly List<GameObject> kept = new List<GameObject>();

	/// <summary>DontDestroyOnLoad, and kept through the game's reset.</summary>
	public static void Keep(GameObject go)
	{
		if (go == null)
		{
			return;
		}
		Object.DontDestroyOnLoad(go);
		kept.Add(go);
	}

	public static void ApplyPatches(Harmony harmony)
	{
		try
		{
			harmony.Patch(AccessTools.Method(typeof(global::Reset), "Start"), prefix: new HarmonyMethod(typeof(KeepOnReset), nameof(ResetStartPre)));
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Keep on reset: could not patch the game's reset: " + ex.Message);
		}
	}

	private static void ResetStartPre(global::Reset __instance)
	{
		try
		{
			var keep = __instance.gameObjectsToKeep;
			if (keep == null)
			{
				return;
			}
			int added = 0;
			kept.RemoveAll(g => g == null || g.WasCollected);
			foreach (GameObject g in kept)
			{
				if (g.transform.parent == null && !keep.Contains(g.name))
				{
					keep.Add(g.name);
					added++;
				}
			}
			GameControls.Drop();
			Plugin.L.LogInfo("Keep on reset: the game resets (Return to title); " + added + " of our objects kept");
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Keep on reset: " + ex.Message);
		}
	}
}
