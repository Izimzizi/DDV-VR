using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace DreamlightVR;

// [Camera] SmartCull: hide small objects that are far away, by how big they look (their size over their distance),
// so buildings, ground and trees stay and only small props far off go. The eyes check and draw every object once
// each, and on high presets the many small objects 50-100 m away are what pushes a frame over the headset's time.
//   Fixed: hide objects smaller than SmartCullSize (degrees seen from your head).
//   Auto: start with nothing hidden and raise the size step by step while frames miss the headset's time, lower
//         it again while they all fit.
// Only still objects are handled (no characters, animals, animated or physics objects, effects): the mod lists the
// scene's mesh renderers once after a scene loads, then hides / shows them with Renderer.forceRenderingOff.
internal static class SmartCull
{
	private sealed class Entry
	{
		public Renderer R;

		public Vector3 Center;

		public float Size;

		public bool Hidden;
	}

	private static readonly List<Entry> entries = new List<Entry>();

	// scan in progress: renderers found, not yet checked
	private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<MeshRenderer> found;

	private static int foundPos;

	private static float scanAt = -1f;

	private static bool hooked;

	private static UnityAction<Scene, LoadSceneMode> loadedCb;

	private static int pass;

	private static int refresh;

	private static int hiddenCount;

	// hide below this apparent size (size / distance, ~radians); 0 = nothing hidden
	private static float level;

	private static string lastMode = "";

	// Auto
	private static float windowStart = -1f;

	private static int windowFrames;

	private static int windowMissed;

	private static int goodWindows;

	private static int logs;

	private const float MinDistance = 25f;

	private const float MaxLevel = 0.06f;

	public static float Level => level;

	public static int HiddenCount => hiddenCount;

	public static int Count => entries.Count;

	public static void Tick()
	{
		try
		{
			string mode = Plugin.SmartCull.Value ?? "Off";
			if (mode != lastMode)
			{
				Plugin.L.LogInfo("Smart cull: " + mode + (mode == "Fixed" ? " (" + Plugin.SmartCullSize.Value.ToString("0.##") + " deg)" : ""));
				lastMode = mode;
				if (mode == "Off")
				{
					ShowAll();
					level = 0f;
				}
			}
			if (mode == "Off")
			{
				return;
			}
			Hook();
			if (scanAt > 0f && Time.unscaledTime > scanAt)
			{
				StartScan();
			}
			if (found != null)
			{
				long t0 = PerfDiag.Now;
				ScanStep();
				PerfDiag.Named("tick: smart cull listing", t0);
			}
			if (mode == "Fixed")
			{
				level = Mathf.Clamp(Plugin.SmartCullSize.Value, 0f, 5f) * Mathf.Deg2Rad;
			}
			else
			{
				Auto();
			}
			long t1 = PerfDiag.Now;
			Apply();
			PerfDiag.Named("tick: smart cull", t1);
		}
		catch (Exception ex)
		{
			if (logs++ < 5)
			{
				Plugin.L.LogWarning("Smart cull: " + ex.Message);
			}
		}
	}

	private static void Hook()
	{
		if (hooked)
		{
			return;
		}
		hooked = true;
		loadedCb = DelegateSupport.ConvertDelegate<UnityAction<Scene, LoadSceneMode>>(new Action<Scene, LoadSceneMode>((Scene s, LoadSceneMode m) =>
		{
			// the game streams many scenes in a row: list once they have settled
			scanAt = Time.unscaledTime + 3f;
		}));
		SceneManager.add_sceneLoaded(loadedCb);
		scanAt = Time.unscaledTime + 1f;
	}

	private static void StartScan()
	{
		scanAt = -1f;
		ShowAll();
		entries.Clear();
		found = UnityEngine.Object.FindObjectsOfType<MeshRenderer>();
		foundPos = 0;
	}

	// a hundred renderers per frame, so the listing doesn't stall a frame
	private static void ScanStep()
	{
		int end = Math.Min(found.Length, foundPos + 100);
		for (; foundPos < end; foundPos++)
		{
			try
			{
				MeshRenderer r = found[foundPos];
				if (r == null || !r.enabled || r.forceRenderingOff)
				{
					continue;
				}
				GameObject go = r.gameObject;
				if (!go.activeInHierarchy || Skip(go))
				{
					continue;
				}
				Bounds b = r.bounds;
				float size = b.size.magnitude;
				if (size <= 0.001f || size > 60f)
				{
					continue;
				}
				entries.Add(new Entry { R = r, Center = b.center, Size = size });
			}
			catch
			{
			}
		}
		if (foundPos >= found.Length)
		{
			Plugin.L.LogInfo("Smart cull: " + entries.Count + " still objects listed (of " + found.Length + " mesh renderers)");
			found = null;
			pass = 0;
		}
	}

	private static bool Skip(GameObject go)
	{
		string layer = LayerMask.LayerToName(go.layer);
		if (layer == "UI" || layer == "Player" || layer == "Water" || layer == "IconRendering" || layer == "TransparentFX" || layer == "PostProcessing")
		{
			return true;
		}
		// characters, animals, doors, held items: anything that moves
		if (go.GetComponentInParent<Animator>() != null || go.GetComponentInParent<Rigidbody>() != null || go.GetComponentInParent<ParticleSystem>() != null)
		{
			return true;
		}
		Transform root = go.transform.root;
		return root != null && (root.name.StartsWith("VR_") || root.name.StartsWith(Plugin.Name));
	}

	// every second: frames that missed the headset's time raise the level, a few clean seconds lower it
	private static void Auto()
	{
		float now = Time.unscaledTime;
		if (windowStart < 0f)
		{
			windowStart = now;
		}
		double period = PerfDiag.Period > 0 ? PerfDiag.Period / 1e9 : 1.0 / 72.0;
		windowFrames++;
		if (Time.unscaledDeltaTime > period * 1.4)
		{
			windowMissed++;
		}
		if (now - windowStart < 1f)
		{
			return;
		}
		// A few late frames a second happen anyway (Ultra Low too: about 4%), whatever is drawn, so only clearly
		// more raises the level; and it never goes past SmartCullSize (what Fixed would hide).
		// Frames that each miss the headset's time by only a little (15-19 ms at 72 Hz, when the main thread is the
		// limit) are not "late" by that measure, but the headset still gets fewer frames than it shows: fewer than
		// 94% of its rate in the second raises the level too, and lowering needs (nearly) the full rate.
		float ratio = (float)windowMissed / Math.Max(1, windowFrames);
		float rate = (float)(windowFrames / Math.Max(0.001, now - windowStart) * period);
		float before = level;
		float max = Mathf.Min(Mathf.Clamp(Plugin.SmartCullSize.Value, 0.25f, 5f) * Mathf.Deg2Rad, MaxLevel);
		if (ratio > 0.08f || rate < 0.94f)
		{
			level = (level <= 0f) ? 0.0044f : Mathf.Min(level * 1.25f, max);
			goodWindows = 0;
		}
		else if (ratio <= 0.02f && rate >= 0.985f && ++goodWindows >= 5 && level > 0f)
		{
			level *= 0.9f;
			if (level < 0.0035f)
			{
				level = 0f;
			}
			goodWindows = 0;
		}
		else if (ratio > 0.02f || rate < 0.985f)
		{
			goodWindows = 0;
		}
		if (level > max)
		{
			level = max;
		}
		if (PerfDiag.On && before != level && logs < 200)
		{
			logs++;
			Plugin.L.LogInfo("Smart cull: " + (before * Mathf.Rad2Deg).ToString("0.###") + " -> " + (level * Mathf.Rad2Deg).ToString("0.###") + " deg (" + windowMissed + " of " + windowFrames + " frames late, " + (rate * 100f).ToString("0") + "% of the headset's rate)");
		}
		windowStart = now;
		windowFrames = 0;
		windowMissed = 0;
	}

	// a tenth of the list per frame
	private static void Apply()
	{
		int n = entries.Count;
		if (n == 0)
		{
			return;
		}
		VRRig rig = VRRig.I;
		Camera eye = rig?.LeftEye;
		if (eye == null)
		{
			return;
		}
		Vector3 head = eye.transform.position;
		int step = n / 10 + 1;
		int start = pass;
		int end = Math.Min(n, start + step);
		for (int i = start; i < end; i++)
		{
			Entry e = entries[i];
			float d = Vector3.Distance(head, e.Center);
			bool hide = level > 0f && d > MinDistance && e.Size < level * d;
			if (e.Hidden && !hide && e.Size < level * 1.15f * d && d > MinDistance)
			{
				hide = true; // a little margin, so objects at the edge don't flicker
			}
			if (hide != e.Hidden)
			{
				Set(e, hide);
			}
		}
		pass = (end >= n) ? 0 : end;
		// keep the listed places fresh (objects placed / moved in build mode): a few each frame
		for (int k = 0; k < 20 && n > 0; k++)
		{
			refresh = (refresh + 1) % n;
			Entry e = entries[refresh];
			try
			{
				if (e.R == null || e.R.WasCollected)
				{
					continue;
				}
				Bounds b = e.R.bounds;
				e.Center = b.center;
			}
			catch
			{
			}
		}
	}

	private static void Set(Entry e, bool hide)
	{
		try
		{
			if (e.R == null || e.R.WasCollected)
			{
				return;
			}
			e.R.forceRenderingOff = hide;
			e.Hidden = hide;
			hiddenCount += hide ? 1 : -1;
		}
		catch
		{
		}
	}

	private static void ShowAll()
	{
		foreach (Entry e in entries)
		{
			if (e.Hidden)
			{
				Set(e, hide: false);
			}
		}
		hiddenCount = 0;
	}

	// PerfDiag, once per log window
	public static string Report()
	{
		return "smart cull " + (Plugin.SmartCull.Value ?? "Off") + ": hiding objects under " + (level * Mathf.Rad2Deg).ToString("0.###") + " deg, " + hiddenCount + " of " + entries.Count + " hidden";
	}
}
