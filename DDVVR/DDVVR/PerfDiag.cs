using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using System.Text;
using System.Threading;
using UnityEngine;

namespace DDVVR;

// Performance log ([Diagnostics] PerfLog): every 10 s, the frame rate, the slowest frame, the time the mod spends in
// each of its parts (main thread), the time spent in the OpenXR frame calls (xrWaitFrame blocks until the runtime
// wants the next frame) and on which thread, and garbage collections. For finding why the game runs below the
// headset's refresh rate.
internal static class PerfDiag
{
	public const int Update = 0, GameTick = 1, UIPanelTick = 2, HandHud = 3, HeldItem = 4, CharacterHands = 5, ToolSwing = 6,
		ToolDiag = 7, WorldIcons = 8, LateUpdate = 9, BeforeRender = 10, EndOfFrame = 11, MenuFallback = 12, RewiredBridge = 13,
		EventBridge = 14, SettingsMenu = 15, OtherTicks = 16, XrWait = 17, XrBegin = 18, XrEnd = 19, Count = 20;

	private static readonly string[] names = new string[Count]
	{
		"mod Update", "  Game.Tick", "  UI screen", "  hand HUD", "  held item", "  character hands", "  tool swing/pour",
		"  tool diag", "  world icons", "mod LateUpdate", "before render (poses)", "end of frame (submit)", "  menu fallback",
		"  Rewired bridge", "  event bridge", "  settings menu", "  render fix / glyphs / facing", "xrWaitFrame", "xrBeginFrame", "xrEndFrame"
	};

	private static readonly long[] sum = new long[Count];

	private static readonly long[] max = new long[Count];

	private static readonly int[] calls = new int[Count];

	private static readonly int[] thread = new int[Count];

	private static long xrPeriod;

	private static int mainThread;

	private static float windowStart = -1f;

	private static int frames;

	private static float worstFrame;

	private static int gc0;

	private static int gc1;

	private static int gc2;

	private static int logs;

	private static bool on;

	public static bool On => on;

	private sealed class Acc
	{
		public long Sum;
		public long Max;
		public int Calls;
		public long Alloc;   // managed bytes allocated inside (main thread only)
		public int Slow;     // calls over 3 ms
		public int SlowGc;   // of those, with a managed or game (Il2Cpp) garbage collection during the call
	}

	// Allocation / GC state at each start timestamp handed out by Now (main thread), so Named can tell how much a
	// section allocated and whether a garbage collection ran inside it.
	private const int Ring = 64;

	private static readonly long[] ringTs = new long[Ring];

	private static readonly long[] ringAlloc = new long[Ring];

	private static readonly int[] ringGc = new int[Ring];

	private static int ringPos;

	private static int GcCount()
	{
		int n = System.GC.CollectionCount(0);
		try
		{
			n += Il2CppSystem.GC.CollectionCount(0) * 1000;
		}
		catch
		{
		}
		return n;
	}

	private static int slowFrames;

	private static int slowFramesGc;

	private static int il2cppGc0;

	private static int lastFrameGc;

	private static long frameAlloc0;

	private static readonly Dictionary<string, Acc> named = new Dictionary<string, Acc>();

	private static readonly Dictionary<MethodBase, string> patchKeys = new Dictionary<MethodBase, string>();

	private static readonly object lk = new object();

	private static bool instrumented;

	private static float startTime = -1f;

	// Named section (any thread): time and number of calls.
	public static void Named(string key, long start)
	{
		if (!on)
		{
			return;
		}
		long d = Stopwatch.GetTimestamp() - start;
		long alloc = 0;
		bool gc = false;
		if (Thread.CurrentThread.ManagedThreadId == mainThread)
		{
			for (int i = 0, k = ringPos; i < Ring; i++)
			{
				k = (k + Ring - 1) % Ring;
				if (ringTs[k] == start)
				{
					alloc = System.GC.GetAllocatedBytesForCurrentThread() - ringAlloc[k];
					gc = d * 1000.0 / Stopwatch.Frequency > 3.0 && GcCount() != ringGc[k];
					break;
				}
			}
		}
		lock (lk)
		{
			if (!named.TryGetValue(key, out var a))
			{
				a = new Acc();
				named[key] = a;
			}
			a.Sum += d;
			a.Calls++;
			a.Alloc += alloc;
			if (d > a.Max)
			{
				a.Max = d;
			}
			if (d * 1000.0 / Stopwatch.Frequency > 3.0)
			{
				a.Slow++;
				if (gc)
				{
					a.SlowGc++;
				}
			}
		}
	}

	// Every method patched with Harmony (by this mod: input, rendering...) gets a timing prefix / postfix, so the log
	// shows how often the game calls it and how long the call takes in all (the original method plus our patches).
	private static void InstrumentPatches()
	{
		instrumented = true;
		int n = 0;
		try
		{
			Harmony harmony = new Harmony("ddv.vr.perflog");
			HarmonyMethod pre = new HarmonyMethod(typeof(PerfDiag), nameof(TimePre)) { priority = Priority.First };
			HarmonyMethod post = new HarmonyMethod(typeof(PerfDiag), nameof(TimePost)) { priority = Priority.Last };
			foreach (MethodBase m in Harmony.GetAllPatchedMethods().ToList())
			{
				try
				{
					harmony.Patch(m, pre, post);
					n++;
				}
				catch (System.Exception ex)
				{
					Plugin.L.LogWarning("Perf: could not time " + m.DeclaringType?.Name + "." + m.Name + ": " + ex.Message);
				}
			}
		}
		catch (System.Exception ex2)
		{
			Plugin.L.LogWarning("Perf: timing patched methods failed: " + ex2.Message);
		}
		Plugin.L.LogInfo("Perf: timing " + n + " patched game methods");
		InstrumentRenderPasses();
	}

	// Each render pass's RecordRenderGraph (URP's and the game's own passes: shadows, SSAO, opaques, grass, sky...)
	// and the render graph's execution, so the log shows what an eye camera spends its main-thread time on. Only
	// methods with class arguments (patching URP methods with struct arguments breaks them).
	private static void InstrumentRenderPasses()
	{
		int n = 0;
		try
		{
			Harmony harmony = new Harmony("ddv.vr.perflog.passes");
			HarmonyMethod pre = new HarmonyMethod(typeof(PerfDiag), nameof(TimePre)) { priority = Priority.First };
			HarmonyMethod post = new HarmonyMethod(typeof(PerfDiag), nameof(PassPost)) { priority = Priority.Last };
			HashSet<MethodBase> done = new HashSet<MethodBase>(Harmony.GetAllPatchedMethods());
			System.Type passType = typeof(UnityEngine.Rendering.Universal.ScriptableRenderPass);
			System.Type[] args = new System.Type[]
			{
				typeof(UnityEngine.Rendering.RenderGraphModule.RenderGraph),
				typeof(UnityEngine.Rendering.ContextContainer)
			};
			foreach (Assembly asm in System.AppDomain.CurrentDomain.GetAssemblies())
			{
				string an = asm.GetName().Name ?? "";
				if (an.StartsWith("System") || an.StartsWith("Il2Cppmscorlib") || an.StartsWith("Microsoft") || an.StartsWith("BepInEx") || an.StartsWith("Il2CppInterop") || an.StartsWith("0Harmony") || an.StartsWith("Mono"))
				{
					continue;
				}
				System.Type[] types;
				try
				{
					types = asm.GetTypes();
				}
				catch (ReflectionTypeLoadException ex)
				{
					types = ex.Types.Where((System.Type t) => t != null).ToArray();
				}
				catch
				{
					continue;
				}
				foreach (System.Type t in types)
				{
					try
					{
						if (t == null || t.IsAbstract || !t.IsSubclassOf(passType))
						{
							continue;
						}
						MethodInfo m = t.GetMethod("RecordRenderGraph", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, args, null);
						if (m == null || done.Contains(m))
						{
							continue;
						}
						harmony.Patch(m, pre, post);
						done.Add(m);
						n++;
					}
					catch (System.Exception ex)
					{
						Plugin.L.LogWarning("Perf: could not time pass " + t?.Name + ": " + ex.Message);
					}
				}
			}
			MethodInfo exec = AccessTools.Method(typeof(UnityEngine.Rendering.RenderGraphModule.RenderGraph), "EndRecordingAndExecute");
			if (exec != null && exec.GetParameters().Length == 0)
			{
				harmony.Patch(exec, pre, post);
				n++;
			}
		}
		catch (System.Exception ex2)
		{
			Plugin.L.LogWarning("Perf: timing render passes failed: " + ex2.Message);
		}
		Plugin.L.LogInfo("Perf: timing " + n + " render passes");
	}

	private static void PassPost(long __state, MethodBase __originalMethod)
	{
		string key;
		lock (lk)
		{
			if (!patchKeys.TryGetValue(__originalMethod, out key))
			{
				key = (__originalMethod.Name == "EndRecordingAndExecute") ? "render: render graph execute (all passes)" : ("pass: " + __originalMethod.DeclaringType?.Name + " (record)");
				patchKeys[__originalMethod] = key;
			}
		}
		Named(key, __state);
	}

	private static void TimePre(out long __state)
	{
		__state = Stopwatch.GetTimestamp();
	}

	private static void TimePost(long __state, MethodBase __originalMethod)
	{
		string key;
		lock (lk)
		{
			if (!patchKeys.TryGetValue(__originalMethod, out key))
			{
				key = "[patched] " + __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name;
				patchKeys[__originalMethod] = key;
			}
		}
		Named(key, __state);
	}

	public static long Now
	{
		get
		{
			long t = Stopwatch.GetTimestamp();
			if (on && mainThread != 0 && Thread.CurrentThread.ManagedThreadId == mainThread)
			{
				ringTs[ringPos] = t;
				ringAlloc[ringPos] = System.GC.GetAllocatedBytesForCurrentThread();
				ringGc[ringPos] = GcCount();
				ringPos = (ringPos + 1) % Ring;
			}
			return t;
		}
	}

	public static void Add(int id, long start)
	{
		long d = Stopwatch.GetTimestamp() - start;
		Interlocked.Add(ref sum[id], d);
		Interlocked.Increment(ref calls[id]);
		if (d > max[id])
		{
			max[id] = d;
		}
		thread[id] = Thread.CurrentThread.ManagedThreadId;
	}

	public static long Period => xrPeriod;

	public static void XrPeriod(long ns)
	{
		xrPeriod = ns;
	}

	private static string Ms(long ticks)
	{
		return ((double)ticks * 1000.0 / Stopwatch.Frequency).ToString("F2");
	}

	// Once a frame from the main thread.
	public static void Frame()
	{
		on = Plugin.PerfLog != null && Plugin.PerfLog.Value;
		if (!on)
		{
			return;
		}
		FrameStats.Tick();
		LoopStats.Install();
		if (startTime < 0f)
		{
			startTime = Time.realtimeSinceStartup;
		}
		if (!instrumented && Time.realtimeSinceStartup - startTime > 20f)
		{
			InstrumentPatches();
		}
		if (mainThread == 0)
		{
			mainThread = Thread.CurrentThread.ManagedThreadId;
		}
		float now = Time.realtimeSinceStartup;
		if (windowStart < 0f)
		{
			windowStart = now;
			gc0 = System.GC.CollectionCount(0);
			gc1 = System.GC.CollectionCount(1);
			gc2 = System.GC.CollectionCount(2);
			il2cppGc0 = GcCount() / 1000;
			lastFrameGc = GcCount();
			frameAlloc0 = System.GC.GetAllocatedBytesForCurrentThread();
			return;
		}
		frames++;
		int gcNow = GcCount();
		if (Time.unscaledDeltaTime > 0.02f)
		{
			slowFrames++;
			if (gcNow != lastFrameGc)
			{
				slowFramesGc++;
			}
		}
		lastFrameGc = gcNow;
		if (Time.unscaledDeltaTime > worstFrame)
		{
			worstFrame = Time.unscaledDeltaTime;
		}
		float span = now - windowStart;
		if (span < 10f)
		{
			return;
		}
		if (logs++ < 60)
		{
			StringBuilder sb = new StringBuilder("Perf: ");
			sb.Append(((float)frames / span).ToString("F1")).Append(" fps (target ").Append(Application.targetFrameRate)
				.Append(", headset period ").Append((xrPeriod / 1e6).ToString("F2")).Append(" ms), slowest frame ")
				.Append((worstFrame * 1000f).ToString("F0")).Append(" ms, ")
				.Append(MenuTheater.Active ? "title room" : (Game.Driving ? "walking" : "menu / other"))
				.Append(", managed GC ").Append(System.GC.CollectionCount(0) - gc0).Append('/')
				.Append(System.GC.CollectionCount(1) - gc1).Append('/').Append(System.GC.CollectionCount(2) - gc2)
					.Append(", game (Il2Cpp) GC ").Append(GcCount() / 1000 - il2cppGc0)
					.Append(", main-thread managed allocations ").Append(((System.GC.GetAllocatedBytesForCurrentThread() - frameAlloc0) / 1024.0 / System.Math.Max(1, frames)).ToString("F1")).Append(" KB/frame")
					.Append(", ").Append(TextureStreaming.Report())
					.Append(", frames over 20 ms ").Append(slowFrames).Append(" (").Append(slowFramesGc).Append(" with a GC)")
				.Append("\n  ").Append(FrameStats.Report())
				.Append("\n  ").Append(LoopStats.Report())
				.Append("\n  ").Append(SmartCull.Report())
				.Append("\n  mod, per frame avg / max ms:");
			for (int i = 0; i < Count; i++)
			{
				int n = calls[i];
				if (n == 0)
				{
					continue;
				}
				sb.Append("\n  ").Append(names[i]).Append(": ").Append(Ms(sum[i] / System.Math.Max(1, frames)))
					.Append(" / ").Append(Ms(max[i]));
				if (i >= XrWait)
				{
					sb.Append(" (").Append(n).Append(" calls, ").Append(thread[i] == mainThread ? "main thread" : ("thread " + thread[i])).Append(')');
				}
			}
			lock (lk)
			{
				sb.Append("\n  details (total ms per frame / calls per frame / slowest call ms / KB allocated per frame):");
				foreach (KeyValuePair<string, Acc> item in named.OrderByDescending((KeyValuePair<string, Acc> k) => k.Value.Sum).Take(45))
				{
					sb.Append("\n    ").Append(item.Key).Append(": ").Append(Ms(item.Value.Sum / System.Math.Max(1, frames)))
						.Append(" / ").Append(((float)item.Value.Calls / System.Math.Max(1, frames)).ToString("F1"))
						.Append(" / ").Append(Ms(item.Value.Max))
						.Append(" / ").Append((item.Value.Alloc / 1024.0 / System.Math.Max(1, frames)).ToString("F1"));
				}
				// biggest allocators (managed garbage makes the GC run)
				sb.Append("\n  allocations (KB per frame):");
				foreach (KeyValuePair<string, Acc> item in named.Where((KeyValuePair<string, Acc> k) => k.Value.Alloc > 0).OrderByDescending((KeyValuePair<string, Acc> k) => k.Value.Alloc).Take(12))
				{
					sb.Append("\n    ").Append(item.Key).Append(": ").Append((item.Value.Alloc / 1024.0 / System.Math.Max(1, frames)).ToString("F1"));
				}
				// the sections behind the slow frames: slowest single call over 2 ms
				sb.Append("\n  spikes (slowest call ms / calls over 3 ms / of those with a GC inside):");
				foreach (KeyValuePair<string, Acc> item in named.Where((KeyValuePair<string, Acc> k) => k.Value.Max * 1000.0 / Stopwatch.Frequency > 2.0).OrderByDescending((KeyValuePair<string, Acc> k) => k.Value.Max).Take(15))
				{
					sb.Append("\n    ").Append(item.Key).Append(": ").Append(Ms(item.Value.Max))
						.Append(" / ").Append(item.Value.Slow).Append(" / ").Append(item.Value.SlowGc);
				}
			}
			Plugin.L.LogInfo(sb.ToString());
		}
		lock (lk)
		{
			named.Clear();
		}
		for (int i = 0; i < Count; i++)
		{
			sum[i] = 0;
			max[i] = 0;
			calls[i] = 0;
		}
		windowStart = now;
		frames = 0;
		slowFrames = 0;
		slowFramesGc = 0;
		il2cppGc0 = GcCount() / 1000;
		frameAlloc0 = System.GC.GetAllocatedBytesForCurrentThread();
		worstFrame = 0f;
		gc0 = System.GC.CollectionCount(0);
		gc1 = System.GC.CollectionCount(1);
		gc2 = System.GC.CollectionCount(2);
	}
}
