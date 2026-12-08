using System;
using System.Runtime.InteropServices;

namespace DreamlightVR;

// OpenXR 1.0 structures used by OwnXR, laid out by hand for x64 (offsets from openxr.h; handles, XrPath, XrTime and
// pointers are 8 bytes, XrBool32 / enums 4 bytes).
internal static class XrT
{
	public const int TypeExtensionProperties = 2;
	public const int TypeInstanceCreateInfo = 3;
	public const int TypeSystemGetInfo = 4;
	public const int TypeViewLocateInfo = 6;
	public const int TypeView = 7;
	public const int TypeSessionCreateInfo = 8;
	public const int TypeSwapchainCreateInfo = 9;
	public const int TypeSessionBeginInfo = 10;
	public const int TypeViewState = 11;
	public const int TypeFrameEndInfo = 12;
	public const int TypeHapticVibration = 13;
	public const int TypeEventDataBuffer = 16;
	public const int TypeEventInstanceLossPending = 17;
	public const int TypeEventSessionStateChanged = 18;
	public const int TypeActionStateBoolean = 23;
	public const int TypeActionStateFloat = 24;
	public const int TypeActionStateVector2f = 25;
	public const int TypeActionSetCreateInfo = 28;
	public const int TypeActionCreateInfo = 29;
	public const int TypeFrameWaitInfo = 33;
	public const int TypeCompositionLayerProjection = 35;
	public const int TypeReferenceSpaceCreateInfo = 37;
	public const int TypeActionSpaceCreateInfo = 38;
	public const int TypeEventReferenceSpaceChangePending = 40;
	public const int TypeViewConfigurationView = 41;
	public const int TypeSpaceLocation = 42;
	public const int TypeFrameState = 44;
	public const int TypeFrameBeginInfo = 46;
	public const int TypeCompositionLayerProjectionView = 48;
	public const int TypeInteractionProfileSuggestedBinding = 51;
	public const int TypeEventInteractionProfileChanged = 52;
	public const int TypeInteractionProfileState = 53;
	public const int TypeSwapchainImageAcquireInfo = 55;
	public const int TypeSwapchainImageWaitInfo = 56;
	public const int TypeSwapchainImageReleaseInfo = 57;
	public const int TypeActionStateGetInfo = 58;
	public const int TypeHapticActionInfo = 59;
	public const int TypeSessionActionSetsAttachInfo = 60;
	public const int TypeActionsSyncInfo = 61;
	public const int TypeGraphicsBindingD3D11 = 1000027000;
	public const int TypeSwapchainImageD3D11 = 1000027001;
	public const int TypeGraphicsRequirementsD3D11 = 1000027002;

	public const int FormFactorHmd = 1;
	public const int ViewConfigPrimaryStereo = 2;
	public const int RefSpaceView = 1;
	public const int RefSpaceLocal = 2;
	public const int RefSpaceStage = 3;
	public const int BlendOpaque = 1;
	public const int ActionBoolean = 1;
	public const int ActionFloat = 2;
	public const int ActionVector2f = 3;
	public const int ActionPose = 4;
	public const int ActionVibration = 100;

	public const int StateIdle = 1, StateReady = 2, StateSynchronized = 3, StateVisible = 4, StateFocused = 5,
		StateStopping = 6, StateLossPending = 7, StateExiting = 8;

	public const ulong LocOrientationValid = 0x1, LocPositionValid = 0x2;

	public const ulong SwapchainColorAttachment = 0x1, SwapchainTransferDst = 0x10, SwapchainSampled = 0x20;

	public const long InfiniteDuration = 0x7fffffffffffffff;

	public static ulong MakeVersion(ulong major, ulong minor, ulong patch) => (major << 48) | (minor << 32) | patch;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrPosef
{
	public float Qx, Qy, Qz, Qw, Px, Py, Pz;

	public static XrPosef Identity => new XrPosef { Qw = 1f };
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrFovf
{
	public float Left, Right, Up, Down;
}

[StructLayout(LayoutKind.Explicit, Size = 16)]
internal struct XrHeader
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
}

[StructLayout(LayoutKind.Explicit, Size = 328)]
internal unsafe struct XrInstanceCreateInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong CreateFlags;
	[FieldOffset(24)] public fixed byte ApplicationName[128];
	[FieldOffset(152)] public uint ApplicationVersion;
	[FieldOffset(156)] public fixed byte EngineName[128];
	[FieldOffset(284)] public uint EngineVersion;
	[FieldOffset(288)] public ulong ApiVersion;
	[FieldOffset(296)] public uint EnabledApiLayerCount;
	[FieldOffset(304)] public IntPtr EnabledApiLayerNames;
	[FieldOffset(312)] public uint EnabledExtensionCount;
	[FieldOffset(320)] public IntPtr EnabledExtensionNames;
}

[StructLayout(LayoutKind.Explicit, Size = 152)]
internal unsafe struct XrExtensionProperties
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public fixed byte ExtensionName[128];
	[FieldOffset(144)] public uint ExtensionVersion;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct XrSystemGetInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public int FormFactor;
}

[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct XrGraphicsRequirementsD3D11
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public long AdapterLuid;
	[FieldOffset(24)] public int MinFeatureLevel;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct XrGraphicsBindingD3D11
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public IntPtr Device;
}

[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct XrSessionCreateInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong CreateFlags;
	[FieldOffset(24)] public ulong SystemId;
}

// XrPosef is all floats (4-byte aligned), so it follows the enum directly at 20
[StructLayout(LayoutKind.Explicit, Size = 48)]
internal struct XrReferenceSpaceCreateInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public int ReferenceSpaceType;
	[FieldOffset(20)] public XrPosef PoseInReferenceSpace;
}

[StructLayout(LayoutKind.Explicit, Size = 64)]
internal struct XrActionSpaceCreateInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong Action;
	[FieldOffset(24)] public ulong SubactionPath;
	[FieldOffset(32)] public XrPosef PoseInActionSpace;
}

[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct XrViewConfigurationView
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public uint RecommendedWidth;
	[FieldOffset(20)] public uint MaxWidth;
	[FieldOffset(24)] public uint RecommendedHeight;
	[FieldOffset(28)] public uint MaxHeight;
	[FieldOffset(32)] public uint RecommendedSamples;
	[FieldOffset(36)] public uint MaxSamples;
}

[StructLayout(LayoutKind.Explicit, Size = 64)]
internal struct XrSwapchainCreateInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong CreateFlags;
	[FieldOffset(24)] public ulong UsageFlags;
	[FieldOffset(32)] public long Format;
	[FieldOffset(40)] public uint SampleCount;
	[FieldOffset(44)] public uint Width;
	[FieldOffset(48)] public uint Height;
	[FieldOffset(52)] public uint FaceCount;
	[FieldOffset(56)] public uint ArraySize;
	[FieldOffset(60)] public uint MipCount;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct XrSwapchainImageD3D11
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public IntPtr Texture;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct XrSwapchainImageWaitInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public long Timeout;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct XrSessionBeginInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public int PrimaryViewConfigurationType;
}

[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct XrFrameState
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public long PredictedDisplayTime;
	[FieldOffset(24)] public long PredictedDisplayPeriod;
	[FieldOffset(32)] public int ShouldRender;
}

[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct XrFrameEndInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public long DisplayTime;
	[FieldOffset(24)] public int EnvironmentBlendMode;
	[FieldOffset(28)] public uint LayerCount;
	[FieldOffset(32)] public IntPtr Layers;
}

[StructLayout(LayoutKind.Explicit, Size = 48)]
internal struct XrCompositionLayerProjection
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong LayerFlags;
	[FieldOffset(24)] public ulong Space;
	[FieldOffset(32)] public uint ViewCount;
	[FieldOffset(40)] public IntPtr Views;
}

[StructLayout(LayoutKind.Explicit, Size = 96)]
internal struct XrCompositionLayerProjectionView
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public XrPosef Pose;
	[FieldOffset(44)] public XrFovf Fov;
	[FieldOffset(64)] public ulong Swapchain;
	[FieldOffset(72)] public int RectX;
	[FieldOffset(76)] public int RectY;
	[FieldOffset(80)] public int RectWidth;
	[FieldOffset(84)] public int RectHeight;
	[FieldOffset(88)] public uint ImageArrayIndex;
}

[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct XrViewLocateInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public int ViewConfigurationType;
	[FieldOffset(24)] public long DisplayTime;
	[FieldOffset(32)] public ulong Space;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct XrViewState
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong ViewStateFlags;
}

[StructLayout(LayoutKind.Explicit, Size = 64)]
internal struct XrView
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public XrPosef Pose;
	[FieldOffset(44)] public XrFovf Fov;
}

[StructLayout(LayoutKind.Explicit, Size = 56)]
internal struct XrSpaceLocation
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong LocationFlags;
	[FieldOffset(24)] public XrPosef Pose;
}

[StructLayout(LayoutKind.Explicit, Size = 4016)]
internal unsafe struct XrEventDataBuffer
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public fixed byte Varying[4000];
}

[StructLayout(LayoutKind.Explicit, Size = 216)]
internal unsafe struct XrActionSetCreateInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public fixed byte ActionSetName[64];
	[FieldOffset(80)] public fixed byte LocalizedActionSetName[128];
	[FieldOffset(208)] public uint Priority;
}

[StructLayout(LayoutKind.Explicit, Size = 224)]
internal unsafe struct XrActionCreateInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public fixed byte ActionName[64];
	[FieldOffset(80)] public int ActionType;
	[FieldOffset(84)] public uint CountSubactionPaths;
	[FieldOffset(88)] public IntPtr SubactionPaths;
	[FieldOffset(96)] public fixed byte LocalizedActionName[128];
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrActionSuggestedBinding
{
	public ulong Action;
	public ulong Binding;
}

[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct XrInteractionProfileSuggestedBinding
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong InteractionProfile;
	[FieldOffset(24)] public uint CountSuggestedBindings;
	[FieldOffset(32)] public IntPtr SuggestedBindings;
}

[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct XrSessionActionSetsAttachInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public uint CountActionSets;
	[FieldOffset(24)] public IntPtr ActionSets;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrActiveActionSet
{
	public ulong ActionSet;
	public ulong SubactionPath;
}

[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct XrActionsSyncInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public uint CountActiveActionSets;
	[FieldOffset(24)] public IntPtr ActiveActionSets;
}

[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct XrActionStateGetInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong Action;
	[FieldOffset(24)] public ulong SubactionPath;
}

[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct XrActionStateBoolean
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public int CurrentState;
	[FieldOffset(20)] public int ChangedSinceLastSync;
	[FieldOffset(24)] public long LastChangeTime;
	[FieldOffset(32)] public int IsActive;
}

[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct XrActionStateFloat
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public float CurrentState;
	[FieldOffset(20)] public int ChangedSinceLastSync;
	[FieldOffset(24)] public long LastChangeTime;
	[FieldOffset(32)] public int IsActive;
}

[StructLayout(LayoutKind.Explicit, Size = 48)]
internal struct XrActionStateVector2f
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public float X;
	[FieldOffset(20)] public float Y;
	[FieldOffset(24)] public int ChangedSinceLastSync;
	[FieldOffset(32)] public long LastChangeTime;
	[FieldOffset(40)] public int IsActive;
}

[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct XrHapticActionInfo
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong Action;
	[FieldOffset(24)] public ulong SubactionPath;
}

[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct XrHapticVibration
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public long Duration;
	[FieldOffset(24)] public float Frequency;
	[FieldOffset(28)] public float Amplitude;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct XrInteractionProfileState
{
	[FieldOffset(0)] public int Type;
	[FieldOffset(8)] public IntPtr Next;
	[FieldOffset(16)] public ulong InteractionProfile;
}

// D3D11_TEXTURE2D_DESC
[StructLayout(LayoutKind.Sequential)]
internal struct D3D11Texture2DDesc
{
	public uint Width, Height, MipLevels, ArraySize;
	public int Format;
	public uint SampleCount, SampleQuality;
	public int Usage;
	public uint BindFlags, CpuAccessFlags, MiscFlags;
}
