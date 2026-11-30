using System;
using System.Runtime.InteropServices;

namespace DDVVR;

internal static class Native
{
	private const string Dll = "OpenXR";

	[DllImport("OpenXR")]
	public static extern void SetGraphicsAPI(int deviceType);

	[DllImport("OpenXR")]
	public static extern int IsPluginInitialized();

	[DllImport("OpenXR")]
	public static extern void InitializeOpenXR();

	[DllImport("OpenXR")]
	public static extern void FinalizeOpenXR();

	[DllImport("OpenXR")]
	public static extern int IsOpenXRInitialized();

	[DllImport("OpenXR")]
	public static extern int IsOpenGLInteropInitialized();

	[DllImport("OpenXR")]
	public static extern void GetViewConfig(int viewIndex, out uint width, out uint height, out float fovLeft, out float fovRight, out float fovUp, out float fovDown, out float posX, out float posY, out float posZ, out float oriX, out float oriY, out float oriZ, out float oriW);

	[DllImport("OpenXR")]
	public static extern long GetLastPredictedDisplayTime();

	[DllImport("OpenXR")]
	public static extern long ComputePredictedTime();

	[DllImport("OpenXR")]
	public static extern void GetHeadTracking(float[] position, float[] orientation, long displayTime);

	[DllImport("OpenXR")]
	public static extern void GetHandPose(int hand, float[] position, float[] orientation, long displayTime);

	[DllImport("OpenXR")]
	public static extern void CleanupOpenXR();

	[DllImport("OpenXR")]
	public static extern void QueueFrame(IntPtr textureLeft, IntPtr textureRight);

	[DllImport("OpenXR")]
	public static extern IntPtr GetRenderEventFunc();

	[DllImport("OpenXR")]
	public static extern void GetD3D11DeviceFromTexture(IntPtr texturePtr);

	[DllImport("OpenXR")]
	public static extern void GetD3D12DeviceFromTexture(IntPtr texturePtr);

	[DllImport("OpenXR")]
	public static extern void GetProjectionMatrix(int viewIndex, float[] projectionMatrix, float nearClip, float farClip);

	[DllImport("OpenXR")]
	public static extern void GetEyePose(int viewIndex, float[] pos, float[] ori, long displayTime);

	[DllImport("OpenXR")]
	public static extern float GetTriggerValue(int handIndex);

	[DllImport("OpenXR")]
	public static extern float GetGripValue(int handIndex);

	[DllImport("OpenXR")]
	public static extern bool GetPrimaryButton(int handIndex);

	[DllImport("OpenXR")]
	public static extern bool GetSecondaryButton(int handIndex);

	[DllImport("OpenXR")]
	public static extern bool GetThumbstickClick(int handIndex);

	[DllImport("OpenXR")]
	public static extern void GetThumbstickAxis(int handIndex, out float x, out float y);

	[DllImport("OpenXR")]
	public static extern void SendHapticPulse(int handIndex, float amplitude, float durationSec);

	[DllImport("OpenXR")]
	public static extern float GetDisplayRefreshRate();

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	public static extern IntPtr LoadLibrary(string lpFileName);
}
