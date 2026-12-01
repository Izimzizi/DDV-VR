using System.Collections.Generic;
using UnityEngine;

namespace DDVVR;

internal static class Body3P
{
	private static readonly List<Renderer> hidden = new List<Renderer>();

	private static bool on;

	private static float nextScan;

	private static bool IsTool(Transform t)
	{
		Transform transform = t;
		while (transform != null)
		{
			string text = transform.name.ToLowerInvariant();
			if (text.StartsWith("acc_") || text.StartsWith("item_anc") || text.Contains("fishing") || text.Contains("rod") || text.Contains("tool"))
			{
				return true;
			}
			if (text == "avatarfull" || text.StartsWith("avatar_prefab"))
			{
				break;
			}
			transform = transform.parent;
		}
		return false;
	}

	public static void Apply(bool hide)
	{
		if (hide)
		{
			if (on && !(Time.unscaledTime > nextScan))
			{
				return;
			}
			nextScan = Time.unscaledTime + 2f;
			on = true;
			try
			{
				Transform playerT = Game.PlayerT;
				if (playerT == null)
				{
					return;
				}
				foreach (SkinnedMeshRenderer componentsInChild in playerT.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: true))
				{
					if (!(componentsInChild == null) && !componentsInChild.forceRenderingOff && !HeldItem.InHands(componentsInChild.transform) && !IsTool(componentsInChild.transform) && !CharacterHands.IsOurs(componentsInChild.transform))
					{
						componentsInChild.forceRenderingOff = true;
						hidden.Add(componentsInChild);
					}
				}
				return;
			}
			catch
			{
				return;
			}
		}
		if (!on)
		{
			return;
		}
		on = false;
		foreach (Renderer item in hidden)
		{
			try
			{
				if (item != null && !item.WasCollected)
				{
					item.forceRenderingOff = false;
				}
			}
			catch
			{
			}
		}
		hidden.Clear();
	}
}
