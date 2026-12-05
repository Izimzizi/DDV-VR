using System;
using System.Collections.Generic;
using Mdl.Avatar;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

// First person ([View] HideBodyInFirstPerson): your eyes are inside the character's head, so its body, clothes and
// hair would fill the view. They are drawn as shadow only: you don't see them, but the character still casts its
// shadow on the ground under you. Left as they are: the hands on the controllers (CharacterHands), what the
// hands hold (HeldItem) and the tools (the game's Tool objects).
// Outfits change during play (wardrobe, a new hat), so the character is looked over again once a second.
internal static class FirstPersonBody
{
	// each hidden renderer and how it cast shadows before
	private static readonly Dictionary<IntPtr, (Renderer r, ShadowCastingMode was)> hidden = new Dictionary<IntPtr, (Renderer, ShadowCastingMode)>();
	private static float nextLook;
	private static IntPtr lookedAt;

	/// <summary>Once a frame: hide the body while on is true, show it again when it turns false.</summary>
	public static void Apply(bool on)
	{
		if (!on)
		{
			ShowAll();
			return;
		}
		Transform body = Game.PlayerT;
		if (body == null)
		{
			ShowAll();
			return;
		}
		if (body.Pointer != lookedAt)
		{
			// another character (a new scene): forget the old one
			ShowAll();
			lookedAt = body.Pointer;
			nextLook = 0f;
		}
		if (Time.unscaledTime < nextLook)
		{
			return;
		}
		nextLook = Time.unscaledTime + 1f;
		try
		{
			foreach (Renderer r in body.GetComponentsInChildren<Renderer>(true))
			{
				if (r == null || hidden.ContainsKey(r.Pointer) || !IsBody(r))
				{
					continue;
				}
				hidden[r.Pointer] = (r, r.shadowCastingMode);
				r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
			}
			// something taken into the hands since: show it again
			List<IntPtr> back = null;
			foreach (var e in hidden)
			{
				if (e.Value.r == null || e.Value.r.WasCollected || !IsBody(e.Value.r))
				{
					(back ??= new List<IntPtr>()).Add(e.Key);
				}
			}
			if (back != null)
			{
				foreach (IntPtr p in back)
				{
					Show(p);
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.Verbose("First person body: " + ex.Message);
		}
	}

	private static bool IsBody(Renderer r)
	{
		if (r.TryCast<ParticleSystemRenderer>() != null)
		{
			return false;
		}
		Transform t = r.transform;
		return !CharacterHands.IsOurs(t) && !HeldItem.InHands(t) && r.GetComponentInParent<Tool>() == null;
	}

	private static void Show(IntPtr p)
	{
		if (hidden.TryGetValue(p, out var e))
		{
			try
			{
				if (e.r != null && !e.r.WasCollected)
				{
					e.r.shadowCastingMode = e.was;
				}
			}
			catch
			{
			}
			hidden.Remove(p);
		}
	}

	private static void ShowAll()
	{
		if (hidden.Count == 0)
		{
			return;
		}
		foreach (IntPtr p in new List<IntPtr>(hidden.Keys))
		{
			Show(p);
		}
	}
}
