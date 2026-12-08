using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace DreamlightVR;

// [Diagnostics] PerfLog: Unity's own per-frame timings (FrameTimingManager; the game has "Frame Timing Stats" on):
// the main thread, the render thread and the GPU, each frame. The mod's own timers only see the main thread, so a
// main thread that waits for a busy render thread or GPU shows up there as random slow sections. This tells which
// of the three is over the headset's frame time on the slow frames.
internal static class FrameStats
{
	private static Il2CppStructArray<FrameTiming> buf;

	private static ulong lastStart;

	private static bool enabled;

	private static bool checkedEnabled;

	private static int logs;

	// per PerfLog window
	private static int n;

	private static double sumFrame, sumMain, sumRender, sumGpu, sumWait;

	private static double maxFrame, maxMain, maxRender, maxGpu, maxWait;

	private static int overMain, overRender, overGpu;

	// slow frames (CPU frame time over the headset period + 2 ms), by the part that took longest
	private static int slow, slowMain, slowRender, slowGpu;

	public static void Tick()
	{
		try
		{
			if (!checkedEnabled)
			{
				checkedEnabled = true;
				enabled = FrameTimingManager.IsFeatureEnabled();
				Plugin.L.LogInfo("Frame timing stats (main / render thread / GPU): " + (enabled ? "available" : "not available in this build"));
			}
			if (!enabled)
			{
				return;
			}
			FrameTimingManager.CaptureFrameTimings();
			if (buf == null)
			{
				buf = new Il2CppStructArray<FrameTiming>(1);
			}
			if (FrameTimingManager.GetLatestTimings(1u, buf) < 1)
			{
				return;
			}
			FrameTiming t = buf[0];
			if (t.frameStartTimestamp == lastStart || t.cpuFrameTime <= 0.0)
			{
				return;
			}
			lastStart = t.frameStartTimestamp;
			n++;
			Add(t.cpuFrameTime, ref sumFrame, ref maxFrame);
			Add(t.cpuMainThreadFrameTime, ref sumMain, ref maxMain);
			Add(t.cpuRenderThreadFrameTime, ref sumRender, ref maxRender);
			Add(t.gpuFrameTime, ref sumGpu, ref maxGpu);
			Add(t.cpuMainThreadPresentWaitTime, ref sumWait, ref maxWait);
			double period = PerfDiag.Period > 0 ? PerfDiag.Period / 1e6 : 1000.0 / 72.0;
			if (t.cpuMainThreadFrameTime > period)
			{
				overMain++;
			}
			if (t.cpuRenderThreadFrameTime > period)
			{
				overRender++;
			}
			if (t.gpuFrameTime > period)
			{
				overGpu++;
			}
			if (t.cpuFrameTime > period + 2.0)
			{
				slow++;
				double main = t.cpuMainThreadFrameTime - t.cpuMainThreadPresentWaitTime;
				if (t.gpuFrameTime >= main && t.gpuFrameTime >= t.cpuRenderThreadFrameTime)
				{
					slowGpu++;
				}
				else if (t.cpuRenderThreadFrameTime >= main)
				{
					slowRender++;
				}
				else
				{
					slowMain++;
				}
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 3)
			{
				Plugin.L.LogWarning("Frame timing stats: " + ex.Message);
			}
		}
	}

	private static void Add(double v, ref double sum, ref double max)
	{
		sum += v;
		if (v > max)
		{
			max = v;
		}
	}

	// PerfDiag, once per log window
	public static string Report()
	{
		if (!enabled)
		{
			return "Unity frame timings: not available";
		}
		int d = Math.Max(1, n);
		string s = "Unity frame timings, avg / max ms (" + n + " frames): CPU frame " + (sumFrame / d).ToString("F2") + " / " + maxFrame.ToString("F1")
			+ ", main thread " + (sumMain / d).ToString("F2") + " / " + maxMain.ToString("F1")
			+ " (of it waiting for present " + (sumWait / d).ToString("F2") + " / " + maxWait.ToString("F1") + ")"
			+ ", render thread " + (sumRender / d).ToString("F2") + " / " + maxRender.ToString("F1")
			+ ", GPU " + (sumGpu / d).ToString("F2") + " / " + maxGpu.ToString("F1")
			+ "\n  over the headset period: main " + overMain + ", render thread " + overRender + ", GPU " + overGpu + " frames"
			+ "; slow frames " + slow + ", longest part: main " + slowMain + ", render thread " + slowRender + ", GPU " + slowGpu;
		n = 0;
		sumFrame = sumMain = sumRender = sumGpu = sumWait = 0.0;
		maxFrame = maxMain = maxRender = maxGpu = maxWait = 0.0;
		overMain = overRender = overGpu = 0;
		slow = slowMain = slowRender = slowGpu = 0;
		return s;
	}
}
