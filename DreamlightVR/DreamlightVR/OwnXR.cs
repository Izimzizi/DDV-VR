using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using BepInEx;
using UnityEngine;

namespace DreamlightVR;

// The mod's own OpenXR bridge, in managed code against the official Khronos openxr_loader.dll (the mod calls it
// through XR.cs):
//  - instance + session with XR_KHR_D3D11_enable (the D3D11 device comes from a Unity texture, fetched once),
//  - STAGE reference space (y = 0 on your real floor) for everything, LOCAL if the runtime has no STAGE; VIEW
//    space for the head,
//  - main thread: xrWaitFrame, then the eye views, head and hands located at that frame's exact XrTime,
//  - render thread (GL.IssuePluginEvent): acquire, CopyResource of the eye textures into the swapchain images,
//    release, xrBeginFrame / xrEndFrame with the display time, eye poses and FOVs the frame was drawn with,
//  - input actions in OwnXRInput.cs (Quest/Index bindings and the Steam Frame layout).
//
// Every xrWaitFrame must be followed by an xrBeginFrame, or the next xrWaitFrame blocks for ever. A waited frame that
// the main thread does not hand over (e.g. while loading) is ended empty on the render thread before the next wait.
internal static unsafe partial class OwnXR
{
	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr LoadLibraryW(string path);

	[DllImport("kernel32", CharSet = CharSet.Ansi)]
	private static extern IntPtr GetProcAddress(IntPtr module, string name);

	private const string ExtD3D11 = "XR_KHR_D3D11_enable";
	private const string ExtFrame = "XR_VALVE_frame_controller_interaction";
	private const string ExtRefresh = "XR_FB_display_refresh_rate";

	private static IntPtr loader;

	private static delegate* unmanaged<ulong, byte*, IntPtr*, int> gipa;

	// instance-level functions
	private static delegate* unmanaged<byte*, uint, uint*, XrExtensionProperties*, int> xrEnumerateInstanceExtensionProperties;
	private static delegate* unmanaged<XrInstanceCreateInfo*, ulong*, int> xrCreateInstance;
	private static delegate* unmanaged<ulong, int> xrDestroyInstance;
	private static delegate* unmanaged<ulong, XrSystemGetInfo*, ulong*, int> xrGetSystem;
	private static delegate* unmanaged<ulong, ulong, XrGraphicsRequirementsD3D11*, int> xrGetD3D11GraphicsRequirementsKHR;
	private static delegate* unmanaged<ulong, XrSessionCreateInfo*, ulong*, int> xrCreateSession;
	private static delegate* unmanaged<ulong, int> xrDestroySession;
	private static delegate* unmanaged<ulong, ulong, int, uint, uint*, XrViewConfigurationView*, int> xrEnumerateViewConfigurationViews;
	private static delegate* unmanaged<ulong, uint, uint*, long*, int> xrEnumerateSwapchainFormats;
	private static delegate* unmanaged<ulong, XrSwapchainCreateInfo*, ulong*, int> xrCreateSwapchain;
	private static delegate* unmanaged<ulong, int> xrDestroySwapchain;
	private static delegate* unmanaged<ulong, uint, uint*, XrSwapchainImageD3D11*, int> xrEnumerateSwapchainImages;
	private static delegate* unmanaged<ulong, XrHeader*, uint*, int> xrAcquireSwapchainImage;
	private static delegate* unmanaged<ulong, XrSwapchainImageWaitInfo*, int> xrWaitSwapchainImage;
	private static delegate* unmanaged<ulong, XrHeader*, int> xrReleaseSwapchainImage;
	private static delegate* unmanaged<ulong, XrReferenceSpaceCreateInfo*, ulong*, int> xrCreateReferenceSpace;
	private static delegate* unmanaged<ulong, XrActionSpaceCreateInfo*, ulong*, int> xrCreateActionSpace;
	private static delegate* unmanaged<ulong, int> xrDestroySpace;
	private static delegate* unmanaged<ulong, ulong, long, XrSpaceLocation*, int> xrLocateSpace;
	private static delegate* unmanaged<ulong, XrViewLocateInfo*, XrViewState*, uint, uint*, XrView*, int> xrLocateViews;
	private static delegate* unmanaged<ulong, XrSessionBeginInfo*, int> xrBeginSession;
	private static delegate* unmanaged<ulong, int> xrEndSession;
	private static delegate* unmanaged<ulong, XrHeader*, XrFrameState*, int> xrWaitFrame;
	private static delegate* unmanaged<ulong, XrHeader*, int> xrBeginFrame;
	private static delegate* unmanaged<ulong, XrFrameEndInfo*, int> xrEndFrame;
	private static delegate* unmanaged<ulong, XrEventDataBuffer*, int> xrPollEvent;
	private static delegate* unmanaged<ulong, byte*, ulong*, int> xrStringToPath;
	private static delegate* unmanaged<ulong, ulong, uint, uint*, byte*, int> xrPathToString;
	private static delegate* unmanaged<ulong, float*, int> xrGetDisplayRefreshRateFB;

	private static ulong instance;
	private static ulong systemId;
	private static ulong session;
	// STAGE (floor level) when the runtime has it, else LOCAL; eyes and hands are located in it
	private static ulong localSpace;

	/// <summary>Poses are measured from the real floor (STAGE space); false = from where the head was at the start
	/// (LOCAL space, the runtime has no STAGE).</summary>
	public static bool HasFloor { get; private set; }
	private static ulong viewSpace;

	private static IntPtr d3dDevice;
	private static IntPtr d3dContext;
	private static delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> copyResource;

	private static bool initialized;
	private static bool frameExt;
	private static bool refreshExt;

	private static readonly XrViewConfigurationView[] viewConfig = new XrViewConfigurationView[2];

	// session state (main thread)
	private static int sessionState;
	private static volatile bool running;

	// frame state (main thread)
	private static bool waitPending;
	private static long displayTime;
	private static long displayPeriod;
	private static bool shouldRender;
	private static readonly XrView[] views = new XrView[2];
	private static bool viewsValid;
	private static bool fovKnown;
	private static float refreshRate;

	// frames handed to the render thread; GL.IssuePluginEvent's event id is the slot
	private const int SlotCount = 8;
	private const int EventEndSession = 1000;

	private struct Slot
	{
		public long Time;
		public bool Project;
		public IntPtr TexL, TexR;
		public XrPosef PoseL, PoseR;
		public XrFovf FovL, FovR;
	}

	private static readonly Slot[] slots = new Slot[SlotCount];
	private static int slotPos;

	// swapchains (render thread)
	private static readonly ulong[] swapchain = new ulong[2];
	private static readonly IntPtr[][] swapImages = new IntPtr[2][];
	private static readonly IntPtr[] swapSource = new IntPtr[2];
	private static bool swapFailed;
	private static readonly XrCompositionLayerProjectionView* projViews = (XrCompositionLayerProjectionView*)Marshal.AllocHGlobal(2 * sizeof(XrCompositionLayerProjectionView));
	private static readonly XrCompositionLayerProjection* projLayer = (XrCompositionLayerProjection*)Marshal.AllocHGlobal(sizeof(XrCompositionLayerProjection));
	private static readonly IntPtr* layerList = (IntPtr*)Marshal.AllocHGlobal(IntPtr.Size);

	private static int renderErrors;
	private static int frameErrors;

	private static IntPtr renderEventFunc;

	public static bool Initialized => initialized;

	private static void Log(string s)
	{
		try
		{
			Plugin.L.LogInfo("OpenXR: " + s);
		}
		catch
		{
		}
	}

	private static void Warn(string s)
	{
		try
		{
			Plugin.L.LogWarning("OpenXR: " + s);
		}
		catch
		{
		}
	}

	// ---------------------------------------------------------------- loader

	/// <summary>Loads the Khronos loader from the mod's folder. false = not there.</summary>
	public static bool LoadLoader()
	{
		string[] paths = new string[2]
		{
			Path.Combine(Plugin.Dir, "openxr_loader.dll"),
			Path.Combine(Paths.PluginPath, "openxr_loader.dll")
		};
		foreach (string p in paths)
		{
			if (!File.Exists(p))
			{
				continue;
			}
			loader = LoadLibraryW(p);
			if (loader == IntPtr.Zero)
			{
				Warn("LoadLibrary failed for " + p + " (Win32 error " + Marshal.GetLastWin32Error() + ")");
				continue;
			}
			IntPtr g = GetProcAddress(loader, "xrGetInstanceProcAddr");
			if (g == IntPtr.Zero)
			{
				Warn(p + " has no xrGetInstanceProcAddr");
				continue;
			}
			gipa = (delegate* unmanaged<ulong, byte*, IntPtr*, int>)g;
			string ver = "";
			try
			{
				ver = " " + System.Diagnostics.FileVersionInfo.GetVersionInfo(p).FileVersion;
			}
			catch
			{
			}
			Log("loaded the OpenXR loader" + ver + ": " + p);
			return true;
		}
		return false;
	}

	private static IntPtr Proc(string name)
	{
		IntPtr fn = IntPtr.Zero;
		byte[] b = Encoding.ASCII.GetBytes(name + "\0");
		fixed (byte* n = b)
		{
			if (gipa(instance, n, &fn) < 0)
			{
				return IntPtr.Zero;
			}
		}
		return fn;
	}

	private static IntPtr Need(string name)
	{
		IntPtr p = Proc(name);
		if (p == IntPtr.Zero)
		{
			throw new Exception("the runtime has no " + name);
		}
		return p;
	}

	private static void CopyStr(byte* dst, string s, int max)
	{
		byte[] b = Encoding.ASCII.GetBytes(s);
		int n = Math.Min(b.Length, max - 1);
		for (int i = 0; i < n; i++)
		{
			dst[i] = b[i];
		}
		dst[n] = 0;
	}

	internal static string Result(int r)
	{
		return r switch
		{
			-1 => "XR_ERROR_VALIDATION_FAILURE",
			-2 => "XR_ERROR_RUNTIME_FAILURE",
			-3 => "XR_ERROR_OUT_OF_MEMORY",
			-4 => "XR_ERROR_API_VERSION_UNSUPPORTED",
			-6 => "XR_ERROR_INITIALIZATION_FAILED",
			-7 => "XR_ERROR_FUNCTION_UNSUPPORTED",
			-8 => "XR_ERROR_FEATURE_UNSUPPORTED",
			-9 => "XR_ERROR_EXTENSION_NOT_PRESENT",
			-10 => "XR_ERROR_LIMIT_REACHED",
			-11 => "XR_ERROR_SIZE_INSUFFICIENT",
			-12 => "XR_ERROR_HANDLE_INVALID",
			-13 => "XR_ERROR_INSTANCE_LOST",
			-14 => "XR_ERROR_SESSION_RUNNING",
			-16 => "XR_ERROR_SESSION_NOT_RUNNING",
			-17 => "XR_ERROR_SESSION_LOST",
			-18 => "XR_ERROR_SYSTEM_INVALID",
			-19 => "XR_ERROR_PATH_INVALID",
			-22 => "XR_ERROR_PATH_UNSUPPORTED",
			-25 => "XR_ERROR_SWAPCHAIN_RECT_INVALID",
			-26 => "XR_ERROR_SWAPCHAIN_FORMAT_UNSUPPORTED",
			-27 => "XR_ERROR_ACTION_TYPE_MISMATCH",
			-28 => "XR_ERROR_SESSION_NOT_READY",
			-29 => "XR_ERROR_SESSION_NOT_STOPPING",
			-30 => "XR_ERROR_TIME_INVALID",
			-31 => "XR_ERROR_REFERENCE_SPACE_UNSUPPORTED",
			-34 => "XR_ERROR_FORM_FACTOR_UNSUPPORTED",
			-35 => "XR_ERROR_FORM_FACTOR_UNAVAILABLE",
			-37 => "XR_ERROR_CALL_ORDER_INVALID",
			-38 => "XR_ERROR_GRAPHICS_DEVICE_INVALID",
			-39 => "XR_ERROR_POSE_INVALID",
			-46 => "XR_ERROR_ACTIONSET_NOT_ATTACHED",
			-47 => "XR_ERROR_ACTIONSETS_ALREADY_ATTACHED",
			-50 => "XR_ERROR_GRAPHICS_REQUIREMENTS_CALL_MISSING",
			-51 => "XR_ERROR_RUNTIME_UNAVAILABLE",
			_ => r.ToString()
		};

	}

	// ---------------------------------------------------------------- D3D11 device

	/// <summary>Takes the D3D11 device (and its immediate context) from a Unity texture's native pointer.</summary>
	public static void SetDeviceFromTexture(IntPtr texture)
	{
		if (texture == IntPtr.Zero)
		{
			Warn("no texture to take the D3D11 device from");
			return;
		}
		IntPtr* vt = *(IntPtr**)texture;
		IntPtr dev = IntPtr.Zero;
		// ID3D11DeviceChild::GetDevice (vtable 3)
		((delegate* unmanaged<IntPtr, IntPtr*, void>)vt[3])(texture, &dev);
		if (dev == IntPtr.Zero)
		{
			Warn("the texture gave no D3D11 device");
			return;
		}
		IntPtr* dvt = *(IntPtr**)dev;
		IntPtr ctx = IntPtr.Zero;
		// ID3D11Device::GetImmediateContext (vtable 40), GetFeatureLevel (37)
		((delegate* unmanaged<IntPtr, IntPtr*, void>)dvt[40])(dev, &ctx);
		int level = ((delegate* unmanaged<IntPtr, int>)dvt[37])(dev);
		d3dDevice = dev;
		d3dContext = ctx;
		// ID3D11DeviceContext::CopyResource (vtable 47)
		copyResource = (delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)(*(IntPtr**)ctx)[47];
		Log("D3D11 device 0x" + dev.ToString("X") + ", feature level 0x" + level.ToString("X"));
	}

	// ---------------------------------------------------------------- start / stop

	private static HashSet<string> RuntimeExtensions()
	{
		HashSet<string> set = new HashSet<string>();
		uint count = 0;
		if (xrEnumerateInstanceExtensionProperties(null, 0, &count, null) < 0 || count == 0)
		{
			return set;
		}
		XrExtensionProperties[] props = new XrExtensionProperties[count];
		for (int i = 0; i < count; i++)
		{
			props[i].Type = XrT.TypeExtensionProperties;
		}
		fixed (XrExtensionProperties* p = props)
		{
			if (xrEnumerateInstanceExtensionProperties(null, count, &count, p) < 0)
			{
				return set;
			}
			for (int i = 0; i < count; i++)
			{
				set.Add(Marshal.PtrToStringAnsi((IntPtr)p[i].ExtensionName));
			}
		}
		return set;
	}

	private static int CreateInstance(List<string> exts)
	{
		IntPtr[] names = new IntPtr[exts.Count];
		for (int i = 0; i < exts.Count; i++)
		{
			names[i] = Marshal.StringToHGlobalAnsi(exts[i]);
		}
		try
		{
			XrInstanceCreateInfo ci = default;
			ci.Type = XrT.TypeInstanceCreateInfo;
			// kept from the old name: SteamVR files your controller bindings under it (and the action sets' names)
			CopyStr(ci.ApplicationName, "Disney Dreamlight Valley VR", 128);
			ci.ApplicationVersion = 1;
			CopyStr(ci.EngineName, Plugin.Name, 128);
			ci.EngineVersion = 1;
			ci.ApiVersion = XrT.MakeVersion(1, 0, 0);
			ci.EnabledExtensionCount = (uint)exts.Count;
			fixed (IntPtr* n = names)
			{
				ci.EnabledExtensionNames = (IntPtr)n;
				ulong inst = 0;
				int r = xrCreateInstance(&ci, &inst);
				if (r >= 0)
				{
					instance = inst;
				}
				return r;
			}
		}
		finally
		{
			foreach (IntPtr n in names)
			{
				Marshal.FreeHGlobal(n);
			}
		}
	}

	/// <summary>Creates the instance, session, spaces and actions. Main thread.</summary>
	public static void Initialize()
	{
		if (initialized)
		{
			return;
		}
		try
		{
			if (gipa == null)
			{
				Warn("the OpenXR loader is not loaded");
				return;
			}
			if (d3dDevice == IntPtr.Zero)
			{
				Warn("no D3D11 device (the bridge supports Direct3D 11 only; start the game with -force-d3d11)");
				return;
			}
			instance = 0;
			xrEnumerateInstanceExtensionProperties = (delegate* unmanaged<byte*, uint, uint*, XrExtensionProperties*, int>)Need("xrEnumerateInstanceExtensionProperties");
			xrCreateInstance = (delegate* unmanaged<XrInstanceCreateInfo*, ulong*, int>)Need("xrCreateInstance");
			HashSet<string> have = RuntimeExtensions();
			if (!have.Contains(ExtD3D11))
			{
				Warn("the OpenXR runtime has no " + ExtD3D11 + " (is SteamVR running and set as the OpenXR runtime?)");
				return;
			}
			List<string> exts = new List<string> { ExtD3D11 };
			refreshExt = have.Contains(ExtRefresh);
			if (refreshExt)
			{
				exts.Add(ExtRefresh);
			}
			frameExt = Plugin.FrameBindings.Value && have.Contains(ExtFrame);
			if (frameExt)
			{
				exts.Add(ExtFrame);
			}
			int r = CreateInstance(exts);
			if (r < 0 && frameExt)
			{
				Warn("instance with " + ExtFrame + " refused (" + Result(r) + "), trying without it");
				exts.Remove(ExtFrame);
				frameExt = false;
				r = CreateInstance(exts);
			}
			if (r < 0)
			{
				Warn("xrCreateInstance failed (" + Result(r) + ")");
				return;
			}
			Log("instance created with " + string.Join(", ", exts));
			LoadFunctions();
			XrSystemGetInfo sgi = new XrSystemGetInfo { Type = XrT.TypeSystemGetInfo, FormFactor = XrT.FormFactorHmd };
			ulong sys = 0;
			r = xrGetSystem(instance, &sgi, &sys);
			if (r < 0)
			{
				Warn("no headset found (xrGetSystem " + Result(r) + ")");
				Cleanup();
				return;
			}
			systemId = sys;
			XrGraphicsRequirementsD3D11 req = new XrGraphicsRequirementsD3D11 { Type = XrT.TypeGraphicsRequirementsD3D11 };
			r = xrGetD3D11GraphicsRequirementsKHR(instance, systemId, &req);
			if (r < 0)
			{
				Warn("xrGetD3D11GraphicsRequirementsKHR failed (" + Result(r) + ")");
				Cleanup();
				return;
			}
			uint vc = 0;
			viewConfig[0].Type = viewConfig[1].Type = XrT.TypeViewConfigurationView;
			fixed (XrViewConfigurationView* v = viewConfig)
			{
				r = xrEnumerateViewConfigurationViews(instance, systemId, XrT.ViewConfigPrimaryStereo, 2, &vc, v);
			}
			if (r < 0 || vc != 2)
			{
				Warn("no stereo view configuration (" + Result(r) + ", " + vc + " views)");
				Cleanup();
				return;
			}
			XrGraphicsBindingD3D11 bind = new XrGraphicsBindingD3D11 { Type = XrT.TypeGraphicsBindingD3D11, Device = d3dDevice };
			XrSessionCreateInfo sci = new XrSessionCreateInfo { Type = XrT.TypeSessionCreateInfo, Next = (IntPtr)(&bind), SystemId = systemId };
			ulong s = 0;
			r = xrCreateSession(instance, &sci, &s);
			if (r < 0)
			{
				Warn("xrCreateSession failed (" + Result(r) + ")");
				Cleanup();
				return;
			}
			session = s;
			localSpace = CreateRefSpace(XrT.RefSpaceStage, quiet: true);
			HasFloor = localSpace != 0;
			if (localSpace == 0)
			{
				localSpace = CreateRefSpace(XrT.RefSpaceLocal);
			}
			Log(HasFloor ? "tracking from the room's floor (STAGE space)" : "no STAGE space: tracking from where the head was at the start (LOCAL space)");
			viewSpace = CreateRefSpace(XrT.RefSpaceView);
			if (localSpace == 0 || viewSpace == 0)
			{
				Cleanup();
				return;
			}
			try
			{
				CreateInput();
			}
			catch (Exception ex)
			{
				Warn("controller actions failed: " + ex.Message);
			}
			initialized = true;
			Log("session created, eye views " + viewConfig[0].RecommendedWidth + "x" + viewConfig[0].RecommendedHeight + " / " + viewConfig[1].RecommendedWidth + "x" + viewConfig[1].RecommendedHeight);
			// begin the session (the runtime says READY shortly after creation) and run one empty frame on the main thread,
			// for the FOVs and the refresh rate
			float until = Time.realtimeSinceStartup + 3f;
			while (!running && Time.realtimeSinceStartup < until && sessionState != XrT.StateExiting && sessionState != XrT.StateLossPending)
			{
				PollEvents();
				if (!running)
				{
					Thread.Sleep(10);
				}
			}
			if (running)
			{
				FirstFrame();
			}
			else
			{
				Warn("the session is not ready yet - frames start when it is");
			}
		}
		catch (Exception ex)
		{
			Warn("start failed: " + ex);
			Cleanup();
		}
	}

	private static void LoadFunctions()
	{
		xrDestroyInstance = (delegate* unmanaged<ulong, int>)Need("xrDestroyInstance");
		xrGetSystem = (delegate* unmanaged<ulong, XrSystemGetInfo*, ulong*, int>)Need("xrGetSystem");
		xrGetD3D11GraphicsRequirementsKHR = (delegate* unmanaged<ulong, ulong, XrGraphicsRequirementsD3D11*, int>)Need("xrGetD3D11GraphicsRequirementsKHR");
		xrCreateSession = (delegate* unmanaged<ulong, XrSessionCreateInfo*, ulong*, int>)Need("xrCreateSession");
		xrDestroySession = (delegate* unmanaged<ulong, int>)Need("xrDestroySession");
		xrEnumerateViewConfigurationViews = (delegate* unmanaged<ulong, ulong, int, uint, uint*, XrViewConfigurationView*, int>)Need("xrEnumerateViewConfigurationViews");
		xrEnumerateSwapchainFormats = (delegate* unmanaged<ulong, uint, uint*, long*, int>)Need("xrEnumerateSwapchainFormats");
		xrCreateSwapchain = (delegate* unmanaged<ulong, XrSwapchainCreateInfo*, ulong*, int>)Need("xrCreateSwapchain");
		xrDestroySwapchain = (delegate* unmanaged<ulong, int>)Need("xrDestroySwapchain");
		xrEnumerateSwapchainImages = (delegate* unmanaged<ulong, uint, uint*, XrSwapchainImageD3D11*, int>)Need("xrEnumerateSwapchainImages");
		xrAcquireSwapchainImage = (delegate* unmanaged<ulong, XrHeader*, uint*, int>)Need("xrAcquireSwapchainImage");
		xrWaitSwapchainImage = (delegate* unmanaged<ulong, XrSwapchainImageWaitInfo*, int>)Need("xrWaitSwapchainImage");
		xrReleaseSwapchainImage = (delegate* unmanaged<ulong, XrHeader*, int>)Need("xrReleaseSwapchainImage");
		xrCreateReferenceSpace = (delegate* unmanaged<ulong, XrReferenceSpaceCreateInfo*, ulong*, int>)Need("xrCreateReferenceSpace");
		xrCreateActionSpace = (delegate* unmanaged<ulong, XrActionSpaceCreateInfo*, ulong*, int>)Need("xrCreateActionSpace");
		xrDestroySpace = (delegate* unmanaged<ulong, int>)Need("xrDestroySpace");
		xrLocateSpace = (delegate* unmanaged<ulong, ulong, long, XrSpaceLocation*, int>)Need("xrLocateSpace");
		xrLocateViews = (delegate* unmanaged<ulong, XrViewLocateInfo*, XrViewState*, uint, uint*, XrView*, int>)Need("xrLocateViews");
		xrBeginSession = (delegate* unmanaged<ulong, XrSessionBeginInfo*, int>)Need("xrBeginSession");
		xrEndSession = (delegate* unmanaged<ulong, int>)Need("xrEndSession");
		xrWaitFrame = (delegate* unmanaged<ulong, XrHeader*, XrFrameState*, int>)Need("xrWaitFrame");
		xrBeginFrame = (delegate* unmanaged<ulong, XrHeader*, int>)Need("xrBeginFrame");
		xrEndFrame = (delegate* unmanaged<ulong, XrFrameEndInfo*, int>)Need("xrEndFrame");
		xrPollEvent = (delegate* unmanaged<ulong, XrEventDataBuffer*, int>)Need("xrPollEvent");
		xrStringToPath = (delegate* unmanaged<ulong, byte*, ulong*, int>)Need("xrStringToPath");
		xrPathToString = (delegate* unmanaged<ulong, ulong, uint, uint*, byte*, int>)Need("xrPathToString");
		LoadInputFunctions();
		xrGetDisplayRefreshRateFB = refreshExt ? (delegate* unmanaged<ulong, float*, int>)Proc("xrGetDisplayRefreshRateFB") : null;
	}

	private static ulong CreateRefSpace(int type, bool quiet = false)
	{
		XrReferenceSpaceCreateInfo ci = new XrReferenceSpaceCreateInfo { Type = XrT.TypeReferenceSpaceCreateInfo, ReferenceSpaceType = type, PoseInReferenceSpace = XrPosef.Identity };
		ulong sp = 0;
		int r = xrCreateReferenceSpace(session, &ci, &sp);
		if (r < 0)
		{
			if (!quiet)
			{
				Warn("xrCreateReferenceSpace(" + type + ") failed (" + Result(r) + ")");
			}
			return 0;
		}
		return sp;
	}

	private static void FirstFrame()
	{
		XrHeader wi = new XrHeader { Type = XrT.TypeFrameWaitInfo };
		XrFrameState fs = new XrFrameState { Type = XrT.TypeFrameState };
		if (xrWaitFrame(session, &wi, &fs) < 0)
		{
			return;
		}
		displayPeriod = fs.PredictedDisplayPeriod;
		LocateViews(fs.PredictedDisplayTime);
		XrHeader bi = new XrHeader { Type = XrT.TypeFrameBeginInfo };
		xrBeginFrame(session, &bi);
		XrFrameEndInfo ei = new XrFrameEndInfo { Type = XrT.TypeFrameEndInfo, DisplayTime = fs.PredictedDisplayTime, EnvironmentBlendMode = XrT.BlendOpaque };
		xrEndFrame(session, &ei);
		Log("first frame: period " + (displayPeriod / 1e6).ToString("F2") + " ms, FOV left eye " + FovStr(views[0].Fov) + ", right eye " + FovStr(views[1].Fov));
	}

	private static string FovStr(XrFovf f)
	{
		const float D = 57.29578f;
		return (f.Left * D).ToString("F1") + "/" + (f.Right * D).ToString("F1") + "/" + (f.Up * D).ToString("F1") + "/" + (f.Down * D).ToString("F1");
	}

	public static void Cleanup()
	{
		try
		{
			for (int i = 0; i < 2; i++)
			{
				if (swapchain[i] != 0 && xrDestroySwapchain != null)
				{
					xrDestroySwapchain(swapchain[i]);
				}
				swapchain[i] = 0;
				swapImages[i] = null;
				swapSource[i] = IntPtr.Zero;
			}
			if (session != 0)
			{
				if (running && xrEndSession != null)
				{
					xrEndSession(session);
				}
				xrDestroySession(session);
			}
			if (instance != 0 && xrDestroyInstance != null)
			{
				xrDestroyInstance(instance);
			}
		}
		catch (Exception ex)
		{
			Warn("cleanup: " + ex.Message);
		}
		session = 0;
		instance = 0;
		localSpace = viewSpace = 0;
		running = false;
		initialized = false;
		waitPending = false;
		ResetInput();
	}

	// ---------------------------------------------------------------- events

	private static XrEventDataBuffer eventBuf;

	private static void PollEvents()
	{
		if (instance == 0)
		{
			return;
		}
		for (int n = 0; n < 32; n++)
		{
			int r;
			fixed (XrEventDataBuffer* e = &eventBuf)
			{
				e->Type = XrT.TypeEventDataBuffer;
				e->Next = IntPtr.Zero;
				r = xrPollEvent(instance, e);
				if (r != 0)
				{
					return; // XR_EVENT_UNAVAILABLE (4) or an error
				}
				switch (e->Type)
				{
					case XrT.TypeEventSessionStateChanged:
						OnSessionState(*(int*)((byte*)e + 24));
						break;
					case XrT.TypeEventInteractionProfileChanged:
						profileDirty = true;
						break;
					case XrT.TypeEventInstanceLossPending:
						Warn("the OpenXR runtime is going away (instance loss pending)");
						running = false;
						break;
					case XrT.TypeEventReferenceSpaceChangePending:
						Log("reference space change pending (re-centred in SteamVR?)");
						break;
				}
			}
		}
	}

	private static void OnSessionState(int state)
	{
		sessionState = state;
		Log("session state " + state switch
		{
			XrT.StateIdle => "IDLE",
			XrT.StateReady => "READY",
			XrT.StateSynchronized => "SYNCHRONIZED",
			XrT.StateVisible => "VISIBLE",
			XrT.StateFocused => "FOCUSED",
			XrT.StateStopping => "STOPPING",
			XrT.StateLossPending => "LOSS_PENDING",
			XrT.StateExiting => "EXITING",
			_ => state.ToString()
		});
		if (state == XrT.StateReady && !running)
		{
			XrSessionBeginInfo bi = new XrSessionBeginInfo { Type = XrT.TypeSessionBeginInfo, PrimaryViewConfigurationType = XrT.ViewConfigPrimaryStereo };
			int r = xrBeginSession(session, &bi);
			if (r >= 0)
			{
				running = true;
				Log("session running");
			}
			else
			{
				Warn("xrBeginSession failed (" + Result(r) + ")");
			}
		}
		else if (state == XrT.StateStopping && running)
		{
			// end the waited frame first, then end the session on the render thread after the frames queued there
			if (waitPending)
			{
				Submit(IntPtr.Zero, IntPtr.Zero);
			}
			running = false;
			if (renderEventFunc != IntPtr.Zero)
			{
				GL.IssuePluginEvent(renderEventFunc, EventEndSession);
			}
			else
			{
				xrEndSession(session);
			}
		}
		else if (state == XrT.StateExiting || state == XrT.StateLossPending)
		{
			running = false;
		}
	}

	// ---------------------------------------------------------------- main thread frame

	public static float DisplayRefreshRate
	{
		get
		{
			if (refreshRate > 0f)
			{
				return refreshRate;
			}
			float hz = 0f;
			if (xrGetDisplayRefreshRateFB != null && session != 0 && xrGetDisplayRefreshRateFB(session, &hz) >= 0 && hz > 0f)
			{
				refreshRate = hz;
				Log("display refresh rate " + hz + " Hz (XR_FB_display_refresh_rate)");
			}
			else if (displayPeriod > 0)
			{
				refreshRate = (float)(1e9 / displayPeriod);
				Log("display refresh rate " + refreshRate.ToString("F1") + " Hz (from the frame period)");
			}
			return refreshRate;
		}
	}

	/// <summary>xrWaitFrame and the eye views for the next frame. Main thread, once per Unity frame.</summary>
	public static void WaitFrame()
	{
		PollEvents();
		if (!initialized || !running)
		{
			displayTime = 0;
			viewsValid = false;
			return;
		}
		if (waitPending)
		{
			// the frame waited for last time was never handed over: end it empty, or this wait would block for ever
			Submit(IntPtr.Zero, IntPtr.Zero);
		}
		XrHeader wi = new XrHeader { Type = XrT.TypeFrameWaitInfo };
		XrFrameState fs = new XrFrameState { Type = XrT.TypeFrameState };
		long t0 = PerfDiag.Now;
		int r = xrWaitFrame(session, &wi, &fs);
		PerfDiag.Add(PerfDiag.XrWait, t0);
		if (r < 0)
		{
			if (frameErrors++ < 10)
			{
				Warn("xrWaitFrame failed (" + Result(r) + ")");
			}
			displayTime = 0;
			viewsValid = false;
			return;
		}
		waitPending = true;
		displayTime = fs.PredictedDisplayTime;
		displayPeriod = fs.PredictedDisplayPeriod;
		shouldRender = fs.ShouldRender != 0;
		PerfDiag.XrPeriod(displayPeriod);
		long t1 = PerfDiag.Now;
		LocateViews(displayTime);
		PerfDiag.Named("xr own: xrLocateViews", t1);
	}

	private static void LocateViews(long time)
	{
		XrViewLocateInfo li = new XrViewLocateInfo { Type = XrT.TypeViewLocateInfo, ViewConfigurationType = XrT.ViewConfigPrimaryStereo, DisplayTime = time, Space = localSpace };
		XrViewState vs = new XrViewState { Type = XrT.TypeViewState };
		XrView* v = stackalloc XrView[2];
		v[0] = new XrView { Type = XrT.TypeView };
		v[1] = new XrView { Type = XrT.TypeView };
		uint n = 0;
		int r = xrLocateViews(session, &li, &vs, 2, &n, v);
		viewsValid = r >= 0 && n == 2 && (vs.ViewStateFlags & (XrT.LocOrientationValid | XrT.LocPositionValid)) == (XrT.LocOrientationValid | XrT.LocPositionValid);
		if (r >= 0 && n == 2)
		{
			// keep the last good poses when tracking is lost for a moment; the FOV is always given
			if (viewsValid)
			{
				views[0] = v[0];
				views[1] = v[1];
			}
			else
			{
				views[0].Fov = v[0].Fov;
				views[1].Fov = v[1].Fov;
			}
			fovKnown = v[0].Fov.Right - v[0].Fov.Left > 0.1f;
		}
	}

	/// <summary>XrTime (ns) of the frame being drawn, 0 = none (not running).</summary>
	public static long DisplayTime => displayTime;

	public static void GetViewConfig(int eye, out uint width, out uint height, out XrFovf fov, out XrPosef pose)
	{
		eye &= 1;
		width = viewConfig[eye].RecommendedWidth;
		height = viewConfig[eye].RecommendedHeight;
		fov = views[eye].Fov;
		pose = views[eye].Pose;
	}

	public static void GetEyePose(int eye, float[] pos, float[] ori)
	{
		XrPosef p = views[eye & 1].Pose;
		Write(p, pos, ori);
	}

	private static void Write(XrPosef p, float[] pos, float[] ori)
	{
		if (p.Qx == 0f && p.Qy == 0f && p.Qz == 0f && p.Qw == 0f)
		{
			p.Qw = 1f;
		}
		pos[0] = p.Px;
		pos[1] = p.Py;
		pos[2] = p.Pz;
		ori[0] = p.Qx;
		ori[1] = p.Qy;
		ori[2] = p.Qz;
		ori[3] = p.Qw;
	}

	private static XrPosef lastHead = XrPosef.Identity;

	public static void GetHeadPose(float[] pos, float[] ori, long time)
	{
		if (session != 0 && time > 0)
		{
			XrSpaceLocation loc = new XrSpaceLocation { Type = XrT.TypeSpaceLocation };
			if (xrLocateSpace(viewSpace, localSpace, time, &loc) >= 0 && (loc.LocationFlags & (XrT.LocOrientationValid | XrT.LocPositionValid)) != 0)
			{
				lastHead = loc.Pose;
			}
		}
		Write(lastHead, pos, ori);
	}

	/// <summary>Unity projection matrix (column-major, like Matrix4x4's index) from the eye's FOV.</summary>
	public static void GetProjectionMatrix(int eye, float[] m, float near, float far)
	{
		XrFovf f = views[eye & 1].Fov;
		if (!fovKnown)
		{
			f = new XrFovf { Left = -0.8f, Right = 0.8f, Up = 0.8f, Down = -0.8f };
		}
		float l = MathF.Tan(f.Left), r = MathF.Tan(f.Right), u = MathF.Tan(f.Up), d = MathF.Tan(f.Down);
		Array.Clear(m, 0, 16);
		m[0] = 2f / (r - l);            // [0,0]
		m[5] = 2f / (u - d);            // [1,1]
		m[8] = (r + l) / (r - l);       // [0,2]
		m[9] = (u + d) / (u - d);       // [1,2]
		m[10] = -(far + near) / (far - near); // [2,2]
		m[11] = -1f;                    // [3,2]
		m[14] = -2f * far * near / (far - near); // [2,3]
	}

	/// <summary>Hands the frame drawn for the last WaitFrame to the render thread (null textures = end it empty).
	/// Main thread, after the eye textures were drawn.</summary>
	public static void Submit(IntPtr texL, IntPtr texR)
	{
		if (!waitPending)
		{
			return;
		}
		waitPending = false;
		if (renderEventFunc == IntPtr.Zero)
		{
			renderEventFunc = Marshal.GetFunctionPointerForDelegate(renderEvent);
		}
		int id = slotPos;
		slotPos = (slotPos + 1) % SlotCount;
		slots[id] = new Slot
		{
			Time = displayTime,
			Project = shouldRender && texL != IntPtr.Zero && texR != IntPtr.Zero,
			TexL = texL,
			TexR = texR,
			PoseL = views[0].Pose,
			PoseR = views[1].Pose,
			FovL = views[0].Fov,
			FovR = views[1].Fov
		};
		GL.IssuePluginEvent(renderEventFunc, id);
	}

	// ---------------------------------------------------------------- render thread

	// UnityRenderingEvent: void (int eventId). A delegate kept alive here (UnmanagedCallersOnly clashes with Unity's
	// own copy of that attribute).
	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate void RenderEventFn(int id);

	private static readonly RenderEventFn renderEvent = OnRenderEvent;

	private static void OnRenderEvent(int id)
	{
		try
		{
			if (id == EventEndSession)
			{
				int r = xrEndSession(session);
				Log("session ended (" + Result(r) + ")");
				return;
			}
			if (id < 0 || id >= SlotCount || session == 0)
			{
				return;
			}
			Slot s = slots[id];
			XrHeader bi = new XrHeader { Type = XrT.TypeFrameBeginInfo };
			long t0 = PerfDiag.Now;
			int rb = xrBeginFrame(session, &bi);
			PerfDiag.Add(PerfDiag.XrBegin, t0);
			if (rb < 0)
			{
				if (renderErrors++ < 10)
				{
					Warn("xrBeginFrame failed (" + Result(rb) + ")");
				}
				return;
			}
			uint layers = 0;
			if (s.Project && CopyEyes(s))
			{
				layers = 1;
			}
			XrFrameEndInfo ei = new XrFrameEndInfo
			{
				Type = XrT.TypeFrameEndInfo,
				DisplayTime = s.Time,
				EnvironmentBlendMode = XrT.BlendOpaque,
				LayerCount = layers,
				Layers = (IntPtr)layerList
			};
			t0 = PerfDiag.Now;
			int re = xrEndFrame(session, &ei);
			PerfDiag.Add(PerfDiag.XrEnd, t0);
			if (re < 0 && renderErrors++ < 10)
			{
				Warn("xrEndFrame failed (" + Result(re) + ")");
			}
		}
		catch (Exception ex)
		{
			if (renderErrors++ < 10)
			{
				Warn("render thread: " + ex);
			}
		}
	}

	private static bool CopyEyes(in Slot s)
	{
		if (!EnsureSwapchains(s.TexL, s.TexR))
		{
			return false;
		}
		long t0 = PerfDiag.Now;
		for (int eye = 0; eye < 2; eye++)
		{
			ulong sc = swapchain[eye];
			XrHeader ai = new XrHeader { Type = XrT.TypeSwapchainImageAcquireInfo };
			uint idx = 0;
			int r = xrAcquireSwapchainImage(sc, &ai, &idx);
			if (r < 0)
			{
				if (renderErrors++ < 10)
				{
					Warn("xrAcquireSwapchainImage failed (" + Result(r) + ")");
				}
				return false;
			}
			XrSwapchainImageWaitInfo wi = new XrSwapchainImageWaitInfo { Type = XrT.TypeSwapchainImageWaitInfo, Timeout = XrT.InfiniteDuration };
			r = xrWaitSwapchainImage(sc, &wi);
			if (r >= 0)
			{
				copyResource(d3dContext, swapImages[eye][idx], eye == 0 ? s.TexL : s.TexR);
			}
			XrHeader ri = new XrHeader { Type = XrT.TypeSwapchainImageReleaseInfo };
			xrReleaseSwapchainImage(sc, &ri);
			if (r < 0)
			{
				return false;
			}
		}
		PerfDiag.Named("xr own render: acquire + copy + release eyes", t0);
		for (int eye = 0; eye < 2; eye++)
		{
			XrCompositionLayerProjectionView* v = projViews + eye;
			*v = default;
			v->Type = XrT.TypeCompositionLayerProjectionView;
			v->Pose = eye == 0 ? s.PoseL : s.PoseR;
			v->Fov = eye == 0 ? s.FovL : s.FovR;
			v->Swapchain = swapchain[eye];
			v->RectWidth = swapWidth[eye];
			v->RectHeight = swapHeight[eye];
		}
		*projLayer = new XrCompositionLayerProjection
		{
			Type = XrT.TypeCompositionLayerProjection,
			Space = localSpace,
			ViewCount = 2,
			Views = (IntPtr)projViews
		};
		*layerList = (IntPtr)projLayer;
		return true;
	}

	private static readonly int[] swapWidth = new int[2];
	private static readonly int[] swapHeight = new int[2];

	// DXGI format families: what to ask the runtime for, for a given texture format
	private static long[] Wanted(int dxgi)
	{
		return dxgi switch
		{
			27 or 28 or 29 => new long[] { 29, 28 },          // R8G8B8A8 typeless / unorm / srgb -> srgb
			87 or 90 or 91 => new long[] { 91, 87 },          // B8G8R8A8
			9 or 10 => new long[] { 10 },                    // R16G16B16A16 float
			23 or 24 => new long[] { 24 },                   // R10G10B10A2
			_ => new long[] { dxgi }
		};
	}

	private static bool EnsureSwapchains(IntPtr texL, IntPtr texR)
	{
		if (swapFailed)
		{
			return false;
		}
		if (swapchain[0] != 0 && swapSource[0] == texL && swapSource[1] == texR)
		{
			return true;
		}
		for (int eye = 0; eye < 2; eye++)
		{
			if (swapchain[eye] != 0)
			{
				xrDestroySwapchain(swapchain[eye]);
				swapchain[eye] = 0;
			}
		}
		uint fc = 0;
		xrEnumerateSwapchainFormats(session, 0, &fc, null);
		long[] formats = new long[Math.Max(1, fc)];
		fixed (long* f = formats)
		{
			xrEnumerateSwapchainFormats(session, fc, &fc, f);
		}
		for (int eye = 0; eye < 2; eye++)
		{
			IntPtr tex = eye == 0 ? texL : texR;
			D3D11Texture2DDesc desc = default;
			// ID3D11Texture2D::GetDesc (vtable 10)
			((delegate* unmanaged<IntPtr, D3D11Texture2DDesc*, void>)(*(IntPtr**)tex)[10])(tex, &desc);
			long format = 0;
			foreach (long w in Wanted(desc.Format))
			{
				if (Array.IndexOf(formats, w) >= 0)
				{
					format = w;
					break;
				}
			}
			if (format == 0)
			{
				Warn("the runtime offers no swapchain format for the eye texture's DXGI format " + desc.Format + " (offered: " + string.Join(",", formats) + ")");
				swapFailed = true;
				return false;
			}
			XrSwapchainCreateInfo ci = new XrSwapchainCreateInfo
			{
				Type = XrT.TypeSwapchainCreateInfo,
				UsageFlags = XrT.SwapchainColorAttachment | XrT.SwapchainTransferDst | XrT.SwapchainSampled,
				Format = format,
				SampleCount = Math.Max(1u, desc.SampleCount),
				Width = desc.Width,
				Height = desc.Height,
				FaceCount = 1,
				ArraySize = 1,
				MipCount = 1
			};
			ulong sc = 0;
			int r = xrCreateSwapchain(session, &ci, &sc);
			if (r < 0)
			{
				Warn("xrCreateSwapchain failed (" + Result(r) + ") for " + desc.Width + "x" + desc.Height + " format " + format);
				swapFailed = true;
				return false;
			}
			uint ic = 0;
			xrEnumerateSwapchainImages(sc, 0, &ic, null);
			XrSwapchainImageD3D11[] imgs = new XrSwapchainImageD3D11[ic];
			for (int i = 0; i < ic; i++)
			{
				imgs[i].Type = XrT.TypeSwapchainImageD3D11;
			}
			fixed (XrSwapchainImageD3D11* p = imgs)
			{
				r = xrEnumerateSwapchainImages(sc, ic, &ic, p);
			}
			if (r < 0)
			{
				Warn("xrEnumerateSwapchainImages failed (" + Result(r) + ")");
				xrDestroySwapchain(sc);
				swapFailed = true;
				return false;
			}
			swapImages[eye] = new IntPtr[ic];
			for (int i = 0; i < ic; i++)
			{
				swapImages[eye][i] = imgs[i].Texture;
			}
			swapchain[eye] = sc;
			swapSource[eye] = tex;
			swapWidth[eye] = (int)desc.Width;
			swapHeight[eye] = (int)desc.Height;
			Log((eye == 0 ? "left" : "right") + " eye swapchain " + desc.Width + "x" + desc.Height + ", DXGI format " + desc.Format + " -> " + format + ", " + ic + " images");
		}
		return true;
	}
}
