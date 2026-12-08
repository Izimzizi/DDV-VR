using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine.LowLevel;

namespace DreamlightVR;

// [Diagnostics] PerfLog: the main thread's time per stage of Unity's frame (the player loop: scripts' Update,
// animation, particles, physics, rendering...). A marker is put before every stage; each stage's time is the time
// from its marker to the next. Installed the first time PerfLog is on; the markers do nothing while it is off.
internal static class LoopStats
{
	private static bool installed;

	private static int logs;

	private static string[] names = Array.Empty<string>();

	private static string[] phaseOf = Array.Empty<string>();

	private static long[] sum = Array.Empty<long>();

	private static long[] max = Array.Empty<long>();

	private static int last = -1;

	private static long lastTime;

	private static int frames;

	// keeps the converted delegates alive
	private static readonly List<PlayerLoopSystem.UpdateFunction> keep = new List<PlayerLoopSystem.UpdateFunction>();

	public static void ApplyPatches()
	{
		if (installed)
		{
			return;
		}
		installed = true;
		try
		{
			PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
			Il2CppReferenceArray<PlayerLoopSystem> phases = root.subSystemList;
			if (phases == null)
			{
				return;
			}
			List<string> n = new List<string>();
			List<string> ph = new List<string>();
			for (int p = 0; p < phases.Length; p++)
			{
				PlayerLoopSystem phase = phases[p];
				string phaseName = Name(phase, "phase " + p);
				Il2CppReferenceArray<PlayerLoopSystem> subs = phase.subSystemList;
				int count = (subs == null) ? 0 : subs.Length;
				Il2CppReferenceArray<PlayerLoopSystem> res = new Il2CppReferenceArray<PlayerLoopSystem>(count * 2 + 1);
				for (int i = 0; i < count; i++)
				{
					PlayerLoopSystem sub = subs[i];
					res[i * 2] = Marker(n.Count);
					n.Add(Name(sub, "?"));
					ph.Add(phaseName);
					res[i * 2 + 1] = sub;
				}
				// the gap after the phase's last stage (to the next phase, or to the next frame)
				res[count * 2] = Marker(n.Count);
				n.Add(p == phases.Length - 1 ? "(end of frame to the next frame)" : "(after " + phaseName + ")");
				ph.Add(phaseName);
				phase.subSystemList = res;
				phases[p] = phase;
			}
			root.subSystemList = phases;
			names = n.ToArray();
			phaseOf = ph.ToArray();
			sum = new long[names.Length];
			max = new long[names.Length];
			PlayerLoop.SetPlayerLoop(root);
			Plugin.L.LogInfo("Perf: timing " + names.Length + " player loop stages");
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Perf: player loop timing not installed: " + ex.Message);
		}
	}

	private static string Name(PlayerLoopSystem s, string fallback)
	{
		try
		{
			return (s.type == null) ? fallback : s.type.Name;
		}
		catch
		{
			return fallback;
		}
	}

	private static PlayerLoopSystem Marker(int idx)
	{
		PlayerLoopSystem.UpdateFunction f = DelegateSupport.ConvertDelegate<PlayerLoopSystem.UpdateFunction>(new Action(() => Mark(idx)));
		keep.Add(f);
		PlayerLoopSystem m = new PlayerLoopSystem();
		m.updateDelegate = f;
		return m;
	}

	private static void Mark(int idx)
	{
		if (!PerfDiag.On)
		{
			last = -1;
			return;
		}
		long now = Stopwatch.GetTimestamp();
		try
		{
			if (last >= 0 && last < sum.Length)
			{
				long d = now - lastTime;
				sum[last] += d;
				if (d > max[last])
				{
					max[last] = d;
				}
			}
			if (idx == 0)
			{
				frames++;
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 3)
			{
				Plugin.L.LogWarning("Perf: player loop timing: " + ex.Message);
			}
		}
		last = idx;
		lastTime = now;
	}

	private static string Ms(double ticks)
	{
		return (ticks * 1000.0 / Stopwatch.Frequency).ToString("F2");
	}

	// PerfDiag, once per log window: time per phase, then the slowest stages
	public static string Report()
	{
		if (names.Length == 0)
		{
			return "player loop stages: not timed";
		}
		int f = Math.Max(1, frames);
		StringBuilder sb = new StringBuilder("main thread by Unity frame stage, ms per frame (" + frames + " frames):");
		Dictionary<string, long> byPhase = new Dictionary<string, long>();
		List<string> order = new List<string>();
		for (int i = 0; i < names.Length; i++)
		{
			if (!byPhase.ContainsKey(phaseOf[i]))
			{
				byPhase[phaseOf[i]] = 0;
				order.Add(phaseOf[i]);
			}
			byPhase[phaseOf[i]] += sum[i];
		}
		sb.Append("\n    phases:");
		foreach (string p in order)
		{
			sb.Append(' ').Append(p).Append(' ').Append(Ms((double)byPhase[p] / f));
		}
		int[] idx = new int[names.Length];
		for (int i = 0; i < idx.Length; i++)
		{
			idx[i] = i;
		}
		long[] s = sum;
		Array.Sort(idx, (a, b) => s[b].CompareTo(s[a]));
		sb.Append("\n    slowest stages (avg / max):");
		for (int k = 0; k < Math.Min(16, idx.Length); k++)
		{
			int i = idx[k];
			if (sum[i] * 1000.0 / Stopwatch.Frequency / f < 0.05)
			{
				break;
			}
			sb.Append("\n      ").Append(phaseOf[i]).Append('.').Append(names[i]).Append(": ").Append(Ms((double)sum[i] / f)).Append(" / ").Append(Ms(max[i]));
		}
		Array.Clear(sum, 0, sum.Length);
		Array.Clear(max, 0, max.Length);
		frames = 0;
		return sb.ToString();
	}
}
