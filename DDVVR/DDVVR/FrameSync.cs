using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;

namespace DDVVR;

// Frame / pose matching for the native bridge ([Camera] SubmitMatchingPose).
//
// Only for the original (closed) bridge; the own bridge (OwnXR) submits the drawn values itself.
//
// The main thread asks the runtime for the next frame (xrWaitFrame, in Native.ComputePredictedTime) and places the
// eye cameras for that frame's predicted display time. Unity's render thread draws the frame later and the bridge
// submits it there (xrBeginFrame / xrEndFrame), while the main thread may already have asked for the frame after.
// If the bridge then submits the frame with the newer display time or eye poses, the runtime corrects the picture
// for the wrong moment and the whole view jumps. That starts once the two threads drift into that overlap (a few
// seconds after loading, then it stays).
//
// Seen in the log: on hundreds of frames per 10 s the bridge submits the next frame's display time (one period,
// 13.9 ms at 72 Hz, later) and that frame's eye poses, so the view jumps by a frame while the picture stays.
//
// Fix: when the main thread hands a frame to the render thread (VRRig.EndOfFrame), the display time and eye poses
// it was drawn with go into a queue; xrEndFrame takes the oldest entry and writes those values into the frame's
// end info and projection views. The log counts how often the bridge's values differed.
internal static class FrameSync
{
	private struct FrameData
	{
		public long Time;
		public float L0, L1, L2, L3, L4, L5, L6;
		public float R0, R1, R2, R3, R4, R5, R6;
	}

	private static readonly ConcurrentQueue<FrameData> queue = new ConcurrentQueue<FrameData>();

	private static FrameData current;

	private static bool haveCurrent;

	private static int frames;

	private static int timeDiffers;

	private static int poseDiffers;

	private static long timeDiffSum;

	private static int queueEmpty;

	private static int stale;

	private static int enqueued;

	private static int logs;

	private const int TypeProjection = 35; // XR_TYPE_COMPOSITION_LAYER_PROJECTION

	public static bool Enabled => !layoutBad && checkedFrames >= 120 && Plugin.SubmitMatchingPose != null && Plugin.SubmitMatchingPose.Value;

	// Safety: the first frames check that the bridge's eye positions are near the drawn ones (same layout and space).
	// If they are far apart in most of them, nothing is written.
	private static bool layoutBad;

	private static int checkedFrames;

	private static int farFrames;

	// Real display time (XrTime, ns) of the last xrWaitFrame, read in the hook. The bridge's own
	// GetLastPredictedDisplayTime turned out to be in another unit / time base, so frames are matched with this one.
	private static long waitTime;

	public static long WaitTime => Interlocked.Read(ref waitTime);

	public static void OnWait(long t)
	{
		Interlocked.Exchange(ref waitTime, t);
	}

	// Main thread, VRRig.UpdatePoses: the time and raw OpenXR eye poses (position xyz, orientation xyzw) this frame
	// is drawn with.
	public static void Record(long time, float[] lp, float[] lq, float[] rp, float[] rq)
	{
		current = new FrameData
		{
			Time = time,
			L0 = lq[0], L1 = lq[1], L2 = lq[2], L3 = lq[3], L4 = lp[0], L5 = lp[1], L6 = lp[2],
			R0 = rq[0], R1 = rq[1], R2 = rq[2], R3 = rq[3], R4 = rp[0], R5 = rp[1], R6 = rp[2]
		};
		haveCurrent = true;
	}

	// Main thread, VRRig.EndOfFrame, right before the frame is handed to the render thread.
	public static void Queued()
	{
		if (!haveCurrent || XR.Own)
		{
			return;
		}
		queue.Enqueue(current);
		enqueued++;
		while (queue.Count > 4)
		{
			queue.TryDequeue(out _);
		}
	}

	// Render thread, inside xrEndFrame before the runtime sees it.
	public static void OnEndFrame(IntPtr endInfo)
	{
		if (endInfo == IntPtr.Zero)
		{
			return;
		}
		long nativeTime = Marshal.ReadInt64(endInfo, 16);
		// drop entries of frames that were never submitted: older than the bridge's time by more than 1.5 frames
		long period = PerfDiag.Period;
		while (period > 0 && queue.TryPeek(out FrameData old) && old.Time < nativeTime - period * 3 / 2)
		{
			queue.TryDequeue(out _);
			stale++;
		}
		if (!queue.TryDequeue(out FrameData f))
		{
			queueEmpty++;
			return;
		}
		try
		{
			frames++;
			if (nativeTime != f.Time)
			{
				timeDiffers++;
				timeDiffSum += nativeTime - f.Time;
			}
			int layerCount = Marshal.ReadInt32(endInfo, 28);
			IntPtr layers = Marshal.ReadIntPtr(endInfo, 32);
			bool posed = false;
			for (int i = 0; i < layerCount && layers != IntPtr.Zero; i++)
			{
				IntPtr layer = Marshal.ReadIntPtr(layers, i * IntPtr.Size);
				if (layer == IntPtr.Zero || Marshal.ReadInt32(layer, 0) != TypeProjection)
				{
					continue;
				}
				int viewCount = Marshal.ReadInt32(layer, 32);
				IntPtr views = Marshal.ReadIntPtr(layer, 40);
				if (viewCount < 2 || views == IntPtr.Zero)
				{
					continue;
				}
				// XrCompositionLayerProjectionView (96 bytes): pose = orientation xyzw at 16, position xyz at 32
				if (checkedFrames < 120)
				{
					checkedFrames++;
					float dx = F(views, 32) - f.L4;
					float dy = F(views, 36) - f.L5;
					float dz = F(views, 40) - f.L6;
					if (dx * dx + dy * dy + dz * dz > 0.09f)
					{
						farFrames++;
					}
					if (checkedFrames == 120 && farFrames > 60)
					{
						layoutBad = true;
						Plugin.L.LogWarning("Frame submit fix: the bridge's eye positions are far from the drawn ones in " + farFrames + " of 120 frames (other layout or space) - not correcting");
					}
				}
				posed |= Differs(views, f.L0, f.L1, f.L2, f.L3, f.L4, f.L5, f.L6);
				posed |= Differs(views + 96, f.R0, f.R1, f.R2, f.R3, f.R4, f.R5, f.R6);
				if (Enabled)
				{
					Write(views, f.L0, f.L1, f.L2, f.L3, f.L4, f.L5, f.L6);
					Write(views + 96, f.R0, f.R1, f.R2, f.R3, f.R4, f.R5, f.R6);
				}
			}
			if (posed)
			{
				poseDiffers++;
			}
			if (Enabled)
			{
				Marshal.WriteInt64(endInfo, 16, f.Time);
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 5)
			{
				Plugin.L.LogWarning("Frame submit fix: " + ex.Message);
			}
		}
	}

	private static float F(IntPtr p, int off)
	{
		return BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, off));
	}

	private static void W(IntPtr p, int off, float v)
	{
		Marshal.WriteInt32(p, off, BitConverter.SingleToInt32Bits(v));
	}

	private static bool Differs(IntPtr v, float qx, float qy, float qz, float qw, float px, float py, float pz)
	{
		const float Eps = 0.0005f;
		return Math.Abs(F(v, 16) - qx) > Eps || Math.Abs(F(v, 20) - qy) > Eps || Math.Abs(F(v, 24) - qz) > Eps || Math.Abs(F(v, 28) - qw) > Eps
			|| Math.Abs(F(v, 32) - px) > Eps || Math.Abs(F(v, 36) - py) > Eps || Math.Abs(F(v, 40) - pz) > Eps;
	}

	private static void Write(IntPtr v, float qx, float qy, float qz, float qw, float px, float py, float pz)
	{
		W(v, 16, qx);
		W(v, 20, qy);
		W(v, 24, qz);
		W(v, 28, qw);
		W(v, 32, px);
		W(v, 36, py);
		W(v, 40, pz);
	}

	// Main thread, every 10 s for a while with [Diagnostics] PerfLog: how often the bridge's frame data differed from what was drawn.
	private static float nextLog;

	private static int reports;

	public static void Report()
	{
		float now = UnityEngine.Time.realtimeSinceStartup;
		if (XR.Own || !PerfDiag.On || now < nextLog || (frames == 0 && queueEmpty == 0 && stale == 0 && enqueued == 0))
		{
			return;
		}
		nextLog = now + 10f;
		if (reports++ < 40)
		{
			Plugin.L.LogInfo("Frame submit: " + enqueued + " handed over, " + frames + " matched, bridge sent another display time on " + timeDiffers + ((timeDiffers > 0) ? (" (avg " + (timeDiffSum / timeDiffers / 1e6).ToString("F2") + " ms off)") : "") + ", other eye poses on " + poseDiffers + ", no queued frame " + queueEmpty + ", skipped " + stale + (Enabled ? " - corrected to what was drawn" : " - not corrected (SubmitMatchingPose off)") + (MenuTheater.Active ? ", title room" : ""));
		}
		frames = 0;
		timeDiffers = 0;
		poseDiffers = 0;
		timeDiffSum = 0;
		queueEmpty = 0;
		stale = 0;
		enqueued = 0;
	}
}
