using System;
using UnityEngine;

namespace DDVVR;

// The mod's OpenXR calls, sent to the bridge chosen with [OpenXR] Bridge: Original = King-EJ's closed OpenXR.dll
// (Native), Own = our managed bridge against the Khronos loader (OwnXR). Set once at start (restart to change).
internal static class XR
{
	public static bool Own;

	public static string Name => Own ? "own (managed, Khronos loader)" : "original (OpenXR.dll)";

	public static void SetGraphicsAPI(int code)
	{
		if (!Own)
		{
			Native.SetGraphicsAPI(code);
		}
	}

	public static void SetD3D11Device(IntPtr texture)
	{
		if (Own)
		{
			OwnXR.SetDeviceFromTexture(texture);
		}
		else
		{
			Native.GetD3D11DeviceFromTexture(texture);
		}
	}

	public static void SetD3D12Device(IntPtr texture)
	{
		if (Own)
		{
			Plugin.L.LogWarning("The own OpenXR bridge supports Direct3D 11 only - set [OpenXR] Bridge = Original or start the game with -force-d3d11.");
		}
		else
		{
			Native.GetD3D12DeviceFromTexture(texture);
		}
	}

	/// <summary>Starts OpenXR; true = ready.</summary>
	public static bool Start()
	{
		if (Own)
		{
			OwnXR.Initialize();
			return OwnXR.Initialized;
		}
		Native.InitializeOpenXR();
		Native.FinalizeOpenXR();
		return Native.IsOpenXRInitialized() == 1;
	}

	public static void Cleanup()
	{
		if (Own)
		{
			OwnXR.Cleanup();
		}
		else
		{
			Native.CleanupOpenXR();
		}
	}

	public static float DisplayRefreshRate => Own ? OwnXR.DisplayRefreshRate : Native.GetDisplayRefreshRate();

	public static void GetViewSize(int eye, out uint width, out uint height)
	{
		if (Own)
		{
			OwnXR.GetViewConfig(eye, out width, out height, out _, out _);
			return;
		}
		Native.GetViewConfig(eye, out width, out height, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _);
	}

	private static bool loggedProjection;

	public static void GetProjectionMatrix(int eye, float[] m, float near, float far)
	{
		if (Own)
		{
			OwnXR.GetProjectionMatrix(eye, m, near, far);
			return;
		}
		Native.GetProjectionMatrix(eye, m, near, far);
		if (!loggedProjection && eye == 1 && Plugin.PerfLog.Value)
		{
			// for comparing the two bridges: the closed bridge's matrix and its view FOVs
			loggedProjection = true;
			Native.GetViewConfig(eye, out _, out _, out float l, out float r, out float u, out float d, out _, out _, out _, out _, out _, out _, out _);
			Plugin.L.LogInfo("Original bridge, right eye: FOV " + l + "/" + r + "/" + u + "/" + d + ", projection " + string.Join(" ", Array.ConvertAll(m, v => v.ToString("F4"))));
		}
	}

	/// <summary>Waits for the next frame (xrWaitFrame) and locates the eyes for it. Main thread.</summary>
	public static void WaitFrame()
	{
		if (Own)
		{
			OwnXR.WaitFrame();
		}
		else
		{
			Native.ComputePredictedTime();
		}
	}

	/// <summary>The display time of the frame being drawn; > 0 = tracking. Original bridge: whole milliseconds.</summary>
	public static long DisplayTime => Own ? OwnXR.DisplayTime : Native.GetLastPredictedDisplayTime();

	public static void GetEyePose(int eye, float[] pos, float[] ori, long time)
	{
		if (Own)
		{
			OwnXR.GetEyePose(eye, pos, ori);
		}
		else
		{
			Native.GetEyePose(eye, pos, ori, time);
		}
	}

	public static void GetHandPose(int hand, float[] pos, float[] ori, long time)
	{
		if (Own)
		{
			OwnXR.GetHandPose(hand, pos, ori, time);
		}
		else
		{
			Native.GetHandPose(hand, pos, ori, time);
		}
	}

	/// <summary>Hands the drawn eye textures to the bridge, which submits them on the render thread.</summary>
	public static void Submit(IntPtr left, IntPtr right)
	{
		if (Own)
		{
			OwnXR.Submit(left, right);
			return;
		}
		Native.QueueFrame(left, right);
		GL.IssuePluginEvent(Native.GetRenderEventFunc(), 1);
	}

	public static float Trigger(int hand) => Own ? OwnXR.Trigger(hand) : Native.GetTriggerValue(hand);

	public static float Grip(int hand) => Own ? OwnXR.Grip(hand) : Native.GetGripValue(hand);

	public static bool Primary(int hand) => Own ? OwnXR.Primary(hand) : Native.GetPrimaryButton(hand);

	public static bool Secondary(int hand) => Own ? OwnXR.Secondary(hand) : Native.GetSecondaryButton(hand);

	public static bool StickClick(int hand) => Own ? OwnXR.StickClick(hand) : Native.GetThumbstickClick(hand);

	public static void Stick(int hand, out float x, out float y)
	{
		if (Own)
		{
			OwnXR.Stick(hand, out x, out y);
		}
		else
		{
			Native.GetThumbstickAxis(hand, out x, out y);
		}
	}

	public static void Haptic(int hand, float amplitude, float seconds)
	{
		if (Own)
		{
			OwnXR.Haptic(hand, amplitude, seconds);
		}
		else
		{
			Native.SendHapticPulse(hand, amplitude, seconds);
		}
	}
}
