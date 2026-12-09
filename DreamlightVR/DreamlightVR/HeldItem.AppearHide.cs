using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

// The appear, part 3: every mesh the game draws in or with the hand is kept from drawing while a new tool is hidden.
internal static partial class HeldItem
{
	// renderers kept from drawing this frame (forceRenderingOff, put back after the frame)
	private static readonly List<Renderer> offR = new List<Renderer>();

	/// <summary>
	/// Keeps every mesh carried in either hand or with it from drawing this frame. Not the effects: the game's
	/// summon cloud and sparkles (emitter_smokeburst, emitter_Burst_sparkles, ... next to "Tool" under
	/// item_anc_L_01, build 24's trace) play where the tool appears; build 24 hid them too and the cloud was gone.
	/// </summary>
	private static void HideCarried()
	{
		HideUnder(leftBone, true);
		HideUnder(rightBone, true);
		foreach (Transform t in looseT)
		{
			HideUnder(t, false);
		}
	}

	private static void HideUnder(Transform t, bool children)
	{
		if (!Alive(t))
		{
			return;
		}
		if (!children)
		{
			HideRenderers(t);
			return;
		}
		for (int c = 0; c < t.childCount; c++)
		{
			Transform ch = t.GetChild(c);
			if (IsCarried(ch))
			{
				HideRenderers(ch);
			}
		}
	}

	private static void HideRenderers(Transform t)
	{
		foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
		{
			if (r != null && !r.forceRenderingOff && r.TryCast<ParticleSystemRenderer>() == null)
			{
				r.forceRenderingOff = true;
				offR.Add(r);
			}
		}
	}

	/// <summary>
	/// While a tool floats: the game's summon silhouette ("Tool", the mesh its summon sparkles come off, next to the
	/// summon effects) is kept from drawing. Build 24's trace: it is switched on before the tool itself at every
	/// summon and stays on; the phone, shown 0.2 s after its pick, flashed in as a whole silhouette.
	/// </summary>
	private static void HideSilhouette()
	{
		foreach (Transform t in grabObjs)
		{
			if (!Alive(t) || looseT.Contains(t))
			{
				continue;
			}
			foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
			{
				if (r != null && r.name == "Tool" && !r.forceRenderingOff && r.TryCast<ParticleSystemRenderer>() == null)
				{
					r.forceRenderingOff = true;
					offR.Add(r);
				}
			}
		}
	}

	/// <summary>EndOfFrame: the hidden renderers draw again (the game's own state is untouched).</summary>
	private static void UnhideCarried()
	{
		foreach (Renderer r in offR)
		{
			try
			{
				if (r != null && !r.WasCollected)
				{
					r.forceRenderingOff = false;
				}
			}
			catch
			{
			}
		}
		offR.Clear();
	}
}
