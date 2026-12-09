using System.Collections.Generic;
using UnityEngine;

namespace DreamlightVR;

// The appear, part 3: everything the game draws in or with the hand is kept from drawing while a new tool is hidden,
// and the first seconds of each pick are traced to the log.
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

	// ---- trace: what is in or with the hands and how it is drawn, at each change, for TraceTime after a pick ----

	private const float TraceTime = 3f;
	private const int TraceLines = 80;
	private static float traceFrom = -9f;
	private static int traceCount;
	private static readonly Dictionary<System.IntPtr, string> traceState = new Dictionary<System.IntPtr, string>();
	private static string tracePhase = "";

	private static void TraceStart()
	{
		if (Time.unscaledTime - traceFrom < 0.5f)
		{
			return;
		}
		traceFrom = Time.unscaledTime;
		traceCount = 0;
		traceState.Clear();
		tracePhase = "";
	}

	/// <summary>GrabTick (each frame): logs every change in what the hands carry for TraceTime after a pick.</summary>
	private static void AppearTrace(string where)
	{
		float age = Time.unscaledTime - traceFrom;
		if (age > TraceTime || traceCount >= TraceLines)
		{
			return;
		}
		string phase = "name '" + HeldName + "', " + (grabState == GrabState.Float ? (ToolHidden ? "hidden" : appearFrom >= 0f && Time.unscaledTime - appearFrom < AppearTime ? "growing" : "shown") : grabState.ToString()) + ", game equipping " + Equipping() + " (" + where + ")";
		if (phase != tracePhase)
		{
			tracePhase = phase;
			TraceLog(age, phase);
		}
		TraceUnder(leftBone, "L", age);
		TraceUnder(rightBone, "R", age);
		foreach (Transform t in looseT)
		{
			if (Alive(t))
			{
				TraceTree(t, "loose", age);
			}
		}
	}

	private static void TraceUnder(Transform bone, string hand, float age)
	{
		if (!Alive(bone))
		{
			return;
		}
		for (int c = 0; c < bone.childCount; c++)
		{
			Transform ch = bone.GetChild(c);
			if (IsCarried(ch))
			{
				TraceTree(ch, hand, age);
			}
		}
	}

	private static void TraceTree(Transform root, string hand, float age)
	{
		bool collected = grabRel.ContainsKey(root.Pointer) || grabObjs.Contains(root);
		foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
		{
			if (r == null || traceCount >= TraceLines)
			{
				continue;
			}
			Transform t = r.transform;
			bool particles = r.TryCast<ParticleSystemRenderer>() != null;
			Vector3 s = t.lossyScale;
			string state = (t.gameObject.activeInHierarchy ? "on" : "off") + (r.enabled ? "" : ", renderer off") + (r.forceRenderingOff ? ", kept from drawing" : "") + ", scale " + s.x.ToString("0.00") + (particles ? ", effect" : "") + (collected ? "" : ", NOT collected");
			if (!traceState.TryGetValue(r.Pointer, out string was) || was != state)
			{
				traceState[r.Pointer] = state;
				TraceLog(age, hand + " " + root.name + "/" + (t == root ? "" : t.name) + ": " + state);
			}
		}
	}

	private static void TraceLog(float age, string what)
	{
		traceCount++;
		Plugin.L.LogInfo("Appear trace +" + age.ToString("0.00") + " s: " + what);
	}
}
