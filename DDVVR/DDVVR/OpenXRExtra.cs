using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DDVVR;

/// <summary>
/// Local addition: a small in-process OpenXR "API layer" written in C#.
///
/// The native OpenXR.dll (closed source, OpenXR loader linked in) only creates Quest/Index-style actions and
/// only suggests bindings for khr/simple, oculus/touch and valve/index. On a Steam Frame the d-pad, bumpers,
/// View, Menu and the right-hand X/Y never reach the mod.
///
/// This hooks the OpenXR runtime's xrNegotiateLoaderRuntimeInterface (SteamVR's vrclient_x64.dll), wraps the
/// runtime's xrGetInstanceProcAddr, and with that:
///  - enables XR_VALVE_frame_controller_interaction when the runtime has it,
///  - creates an extra action set (A, B, X, Y, d-pad, bumpers, Menu, View) and attaches it with the mod's own,
///  - suggests bindings for /interaction_profiles/valve/frame_controller: the mod's own actions (copied from its
///    Index bindings) plus the extra buttons, so SteamVR uses the Frame's real layout,
///  - reads the extra actions after every xrSyncActions.
/// The extra actions also show up in SteamVR's controller binding screen for the game, so they can be rebound.
/// </summary>
public static class OpenXRExtra
{
	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int NegotiateFn(IntPtr loaderInfo, IntPtr runtimeRequest);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int GipaFn(ulong instance, IntPtr name, IntPtr function);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int CreateInstanceFn(IntPtr createInfo, IntPtr instance);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int SuggestFn(ulong instance, IntPtr suggested);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int AttachFn(ulong session, IntPtr attachInfo);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int SyncFn(ulong session, IntPtr syncInfo);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int PollEventFn(ulong instance, IntPtr eventData);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int StringToPathFn(ulong instance, IntPtr pathString, out ulong path);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int PathToStringFn(ulong instance, ulong path, uint capacity, out uint count, IntPtr buffer);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int CreateActionSetFn(ulong instance, IntPtr createInfo, out ulong actionSet);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int CreateActionFn(ulong actionSet, IntPtr createInfo, out ulong action);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int GetBoolFn(ulong session, IntPtr getInfo, IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int EnumExtFn(IntPtr layerName, uint capacity, out uint count, IntPtr properties);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int CurProfileFn(ulong session, ulong topLevelUserPath, IntPtr state);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr LoadLibraryW(string path);

	[DllImport("kernel32", CharSet = CharSet.Ansi, SetLastError = true)]
	private static extern IntPtr GetProcAddress(IntPtr module, string name);

	[DllImport("kernel32", SetLastError = true)]
	private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);

	[DllImport("kernel32")]
	private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

	[DllImport("kernel32")]
	private static extern IntPtr GetCurrentProcess();

	private const int XR_TYPE_EXTENSION_PROPERTIES = 2;
	private const int XR_TYPE_ACTION_STATE_BOOLEAN = 23;
	private const int XR_TYPE_ACTION_SET_CREATE_INFO = 28;
	private const int XR_TYPE_ACTION_CREATE_INFO = 29;
	private const int XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING = 51;
	private const int XR_TYPE_INTERACTION_PROFILE_STATE = 53;
	private const int XR_TYPE_ACTION_STATE_GET_INFO = 58;
	private const int XR_ACTION_TYPE_BOOLEAN = 1;
	private const string FrameExt = "XR_VALVE_frame_controller_interaction";
	private const string FrameProfile = "/interaction_profiles/valve/frame_controller";

	// Extra buttons. Bits use the XInput layout (shared with SteamPad).
	private static readonly (string id, string label, ushort bit, string[] paths)[] extras = new (string, string, ushort, string[])[]
	{
		("button_a", "A", 0x1000, new[] { "/user/hand/right/input/a/click" }),
		("button_b", "B", 0x2000, new[] { "/user/hand/right/input/b/click" }),
		("button_x", "X", 0x4000, new[] { "/user/hand/right/input/x/click" }),
		("button_y", "Y", 0x8000, new[] { "/user/hand/right/input/y/click" }),
		("dpad_up", "D-pad up", 0x0001, new[] { "/user/hand/left/input/dpad_up/click" }),
		("dpad_down", "D-pad down", 0x0002, new[] { "/user/hand/left/input/dpad_down/click" }),
		("dpad_left", "D-pad left", 0x0004, new[] { "/user/hand/left/input/dpad_left/click" }),
		("dpad_right", "D-pad right", 0x0008, new[] { "/user/hand/left/input/dpad_right/click" }),
		("menu", "Menu (Start)", 0x0010, new[] { "/user/hand/right/input/menu/click", "/user/hand/left/input/menu/click" }),
		("view", "View (Back)", 0x0020, new[] { "/user/hand/left/input/view/click", "/user/hand/right/input/view/click" }),
		("left_bumper", "Left bumper (LB)", 0x0100, new[] { "/user/hand/left/input/bumper/click" }),
		("right_bumper", "Right bumper (RB)", 0x0200, new[] { "/user/hand/right/input/bumper/click" })
	};

	// keep the delegates alive (native code holds pointers to them)
	private static readonly NegotiateFn negotiateHook = NegotiateHook;
	private static readonly GipaFn gipaHook = GipaHook;
	private static readonly CreateInstanceFn createInstanceHook = CreateInstanceHook;
	private static readonly SuggestFn suggestHook = SuggestHook;
	private static readonly AttachFn attachHook = AttachHook;
	private static readonly SyncFn syncHook = SyncHook;
	private static readonly PollEventFn pollHook = PollHook;

	// frame calls, timed for PerfDiag
	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int FrameCallFn(ulong session, IntPtr info, IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate int FrameCall2Fn(ulong session, IntPtr info);

	private static FrameCallFn origWait;
	private static FrameCall2Fn origBegin;
	private static FrameCall2Fn origEnd;
	private static readonly FrameCallFn waitHook = WaitHook;
	private static readonly FrameCall2Fn beginHook = BeginHook;
	private static readonly FrameCall2Fn endHook = EndHook;

	private static int WaitHook(ulong session, IntPtr info, IntPtr state)
	{
		long t0 = PerfDiag.Now;
		int r = origWait(session, info, state);
		PerfDiag.Add(PerfDiag.XrWait, t0);
		if (r >= 0 && state != IntPtr.Zero)
		{
			// XrFrameState: type, next, predictedDisplayTime, predictedDisplayPeriod (ns), shouldRender
			PerfDiag.XrPeriod(Marshal.ReadInt64(state, 24));
			FrameSync.OnWait(Marshal.ReadInt64(state, 16));
		}
		return r;
	}

	private static int BeginHook(ulong session, IntPtr info)
	{
		long t0 = PerfDiag.Now;
		int r = origBegin(session, info);
		PerfDiag.Add(PerfDiag.XrBegin, t0);
		return r;
	}

	private static int EndHook(ulong session, IntPtr info)
	{
		long t0 = PerfDiag.Now;
		FrameSync.OnEndFrame(info);
		int r = origEnd(session, info);
		PerfDiag.Add(PerfDiag.XrEnd, t0);
		return r;
	}
	private static PollEventFn origPoll;

	// set when the runtime reports XR_TYPE_EVENT_DATA_INTERACTION_PROFILE_CHANGED (controllers detected or
	// swapped): the controller type is checked once then, no polling.
	private static volatile bool profileDirty;

	private static IntPtr negotiateAddr;
	private static readonly byte[] negotiateOrig = new byte[12];
	private static byte[] negotiatePatch;
	private static GipaFn origGipa;
	private static IntPtr origGipaPtr;
	private static CreateInstanceFn origCreateInstance;
	private static SuggestFn origSuggest;
	private static AttachFn origAttach;
	private static SyncFn origSync;
	private static StringToPathFn stringToPath;
	private static PathToStringFn pathToString;
	private static CreateActionSetFn createActionSet;
	private static CreateActionFn createAction;
	private static GetBoolFn getBool;
	private static CurProfileFn curProfile;

	private static ulong instance;
	private static ulong actionSet;
	private static readonly ulong[] actions = new ulong[extras.Length];
	private static bool setCreated;
	private static bool setAttached;
	private static bool frameExtEnabled;
	private static bool frameSuggested;
	private static bool failed;
	private static readonly List<(ulong action, string path)> appIndex = new List<(ulong, string)>();
	private static readonly List<(ulong action, string path)> appTouch = new List<(ulong, string)>();
	private static IntPtr syncBuf;
	private static int syncCap;
	private static IntPtr getInfoBuf;
	private static IntPtr stateBuf;
	private static int syncs;
	private static readonly string[] lastProfile = new string[2];
	private static readonly List<string> pending = new List<string>();
	private static int pressLogs;
	private static ushort prevButtons;

	/// <summary>Current extra buttons (XInput bit layout).</summary>
	public static volatile int Buttons;

	/// <summary>The extra action set is attached and read (by this hook, or by the own bridge, OwnXR).</summary>
	public static bool Active => (setAttached && !failed) || OwnActive;

	/// <summary>Set by the own bridge (OwnXR), which creates the same extra action set itself.</summary>
	public static volatile bool OwnActive;

	/// <summary>The extra buttons (shared with the own bridge, which binds the same actions).</summary>
	internal static (string id, string label, ushort bit, string[] paths)[] Extras => extras;

	/// <summary>The runtime is using the Steam Frame profile right now (a Frame controller is connected).
	/// With a Quest/Index controller this stays false and the mod keeps its original Quest-style controls.</summary>
	public static volatile bool FrameActive;

	/// <summary>The Steam Frame profile was accepted by the runtime.</summary>
	public static bool FrameProfileOn => frameSuggested;

	private static void Log(string s)
	{
		// may run on the render thread
		try
		{
			Plugin.L.LogInfo("OpenXR extra: " + s);
		}
		catch
		{
		}
	}

	// ---------------------------------------------------------------- install

	public static void Install()
	{
		if (!Plugin.FrameBindings.Value)
		{
			Log("off in the config ([OpenXR] FrameBindings = false)");
			return;
		}
		try
		{
			string json = Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
			if (string.IsNullOrEmpty(json))
			{
				using RegistryKey k = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Khronos\\OpenXR\\1");
				json = k?.GetValue("ActiveRuntime") as string;
			}
			if (string.IsNullOrEmpty(json) || !File.Exists(json))
			{
				Log("no active OpenXR runtime found - not installed");
				return;
			}
			Match m = Regex.Match(File.ReadAllText(json), "\"library_path\"\\s*:\\s*\"([^\"]+)\"");
			if (!m.Success)
			{
				Log("runtime json has no library_path - not installed");
				return;
			}
			string lib = m.Groups[1].Value.Replace("\\\\", "\\");
			if (!Path.IsPathRooted(lib))
			{
				lib = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(json), lib));
			}
			IntPtr mod = LoadLibraryW(lib);
			if (mod == IntPtr.Zero)
			{
				Log("could not load the runtime " + lib + " (error " + Marshal.GetLastWin32Error() + ")");
				return;
			}
			negotiateAddr = GetProcAddress(mod, "xrNegotiateLoaderRuntimeInterface");
			if (negotiateAddr == IntPtr.Zero)
			{
				Log("runtime has no xrNegotiateLoaderRuntimeInterface - not installed");
				return;
			}
			Marshal.Copy(negotiateAddr, negotiateOrig, 0, 12);
			IntPtr hook = Marshal.GetFunctionPointerForDelegate(negotiateHook);
			negotiatePatch = new byte[12];
			negotiatePatch[0] = 0x48;
			negotiatePatch[1] = 0xB8; // mov rax, imm64
			BitConverter.GetBytes(hook.ToInt64()).CopyTo(negotiatePatch, 2);
			negotiatePatch[10] = 0xFF;
			negotiatePatch[11] = 0xE0; // jmp rax
			WriteCode(negotiateAddr, negotiatePatch);
			Log("hooked the OpenXR runtime (" + lib + ")");
		}
		catch (Exception ex)
		{
			Log("install failed: " + ex.Message);
		}
	}

	private static void WriteCode(IntPtr at, byte[] bytes)
	{
		VirtualProtect(at, (UIntPtr)(uint)bytes.Length, 0x40, out uint old);
		Marshal.Copy(bytes, 0, at, bytes.Length);
		VirtualProtect(at, (UIntPtr)(uint)bytes.Length, old, out _);
		FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)(uint)bytes.Length);
	}

	// ---------------------------------------------------------------- hooks

	private static int NegotiateHook(IntPtr loaderInfo, IntPtr request)
	{
		// put the original code back for the call, then hook again (the loader may negotiate more than once)
		WriteCode(negotiateAddr, negotiateOrig);
		int r;
		try
		{
			r = Marshal.GetDelegateForFunctionPointer<NegotiateFn>(negotiateAddr)(loaderInfo, request);
		}
		finally
		{
			WriteCode(negotiateAddr, negotiatePatch);
		}
		try
		{
			if (r >= 0)
			{
				// XrNegotiateRuntimeRequest.getInstanceProcAddr is at offset 32
				IntPtr gipa = Marshal.ReadIntPtr(request, 32);
				IntPtr mine = Marshal.GetFunctionPointerForDelegate(gipaHook);
				if (gipa != IntPtr.Zero && gipa != mine)
				{
					origGipaPtr = gipa;
					origGipa = Marshal.GetDelegateForFunctionPointer<GipaFn>(gipa);
					Marshal.WriteIntPtr(request, 32, mine);
					Log("runtime negotiated - wrapping xrGetInstanceProcAddr");
				}
			}
		}
		catch (Exception ex)
		{
			Log("negotiate hook: " + ex.Message);
		}
		return r;
	}

	private static int GipaHook(ulong inst, IntPtr name, IntPtr function)
	{
		int r = origGipa(inst, name, function);
		if (r < 0 || function == IntPtr.Zero)
		{
			return r;
		}
		try
		{
			string n = Marshal.PtrToStringAnsi(name);
			IntPtr fn = Marshal.ReadIntPtr(function);
			if (fn == IntPtr.Zero)
			{
				return r;
			}
			switch (n)
			{
				case "xrCreateInstance":
					origCreateInstance ??= Marshal.GetDelegateForFunctionPointer<CreateInstanceFn>(fn);
					Marshal.WriteIntPtr(function, Marshal.GetFunctionPointerForDelegate(createInstanceHook));
					break;
				case "xrSuggestInteractionProfileBindings":
					origSuggest ??= Marshal.GetDelegateForFunctionPointer<SuggestFn>(fn);
					Marshal.WriteIntPtr(function, Marshal.GetFunctionPointerForDelegate(suggestHook));
					break;
				case "xrAttachSessionActionSets":
					origAttach ??= Marshal.GetDelegateForFunctionPointer<AttachFn>(fn);
					Marshal.WriteIntPtr(function, Marshal.GetFunctionPointerForDelegate(attachHook));
					break;
				case "xrPollEvent":
					origPoll ??= Marshal.GetDelegateForFunctionPointer<PollEventFn>(fn);
					Marshal.WriteIntPtr(function, Marshal.GetFunctionPointerForDelegate(pollHook));
					break;
				case "xrWaitFrame":
					origWait ??= Marshal.GetDelegateForFunctionPointer<FrameCallFn>(fn);
					Marshal.WriteIntPtr(function, Marshal.GetFunctionPointerForDelegate(waitHook));
					break;
				case "xrBeginFrame":
					origBegin ??= Marshal.GetDelegateForFunctionPointer<FrameCall2Fn>(fn);
					Marshal.WriteIntPtr(function, Marshal.GetFunctionPointerForDelegate(beginHook));
					break;
				case "xrEndFrame":
					origEnd ??= Marshal.GetDelegateForFunctionPointer<FrameCall2Fn>(fn);
					Marshal.WriteIntPtr(function, Marshal.GetFunctionPointerForDelegate(endHook));
					break;
				case "xrSyncActions":
					origSync ??= Marshal.GetDelegateForFunctionPointer<SyncFn>(fn);
					Marshal.WriteIntPtr(function, Marshal.GetFunctionPointerForDelegate(syncHook));
					break;
			}
		}
		catch (Exception ex)
		{
			Log("xrGetInstanceProcAddr hook: " + ex.Message);
		}
		return r;
	}

	private static T Fn<T>(ulong inst, string name) where T : Delegate
	{
		IntPtr n = Marshal.StringToHGlobalAnsi(name);
		IntPtr slot = Marshal.AllocHGlobal(8);
		try
		{
			Marshal.WriteIntPtr(slot, IntPtr.Zero);
			if (origGipa(inst, n, slot) < 0)
			{
				return null;
			}
			IntPtr p = Marshal.ReadIntPtr(slot);
			return (p == IntPtr.Zero) ? null : Marshal.GetDelegateForFunctionPointer<T>(p);
		}
		finally
		{
			Marshal.FreeHGlobal(n);
			Marshal.FreeHGlobal(slot);
		}
	}

	private static bool RuntimeHasExtension(string ext)
	{
		EnumExtFn en = Fn<EnumExtFn>(0, "xrEnumerateInstanceExtensionProperties");
		if (en == null || en(IntPtr.Zero, 0, out uint count, IntPtr.Zero) < 0 || count == 0)
		{
			return false;
		}
		const int size = 152;
		IntPtr buf = Marshal.AllocHGlobal(size * (int)count);
		try
		{
			for (int i = 0; i < count; i++)
			{
				IntPtr e = buf + i * size;
				for (int b = 0; b < size; b += 8)
				{
					Marshal.WriteInt64(e, b, 0);
				}
				Marshal.WriteInt32(e, XR_TYPE_EXTENSION_PROPERTIES);
			}
			if (en(IntPtr.Zero, count, out count, buf) < 0)
			{
				return false;
			}
			for (int i = 0; i < count; i++)
			{
				if (Marshal.PtrToStringAnsi(buf + i * size + 16) == ext)
				{
					return true;
				}
			}
			return false;
		}
		finally
		{
			Marshal.FreeHGlobal(buf);
		}
	}

	private static int CreateInstanceHook(IntPtr info, IntPtr instOut)
	{
		IntPtr copy = IntPtr.Zero;
		IntPtr names = IntPtr.Zero;
		IntPtr extName = IntPtr.Zero;
		try
		{
			if (RuntimeHasExtension(FrameExt))
			{
				// XrInstanceCreateInfo: enabledExtensionCount @312, enabledExtensionNames @320, size 328
				int n = Marshal.ReadInt32(info, 312);
				IntPtr old = Marshal.ReadIntPtr(info, 320);
				bool already = false;
				for (int i = 0; i < n; i++)
				{
					if (Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(old, i * 8)) == FrameExt)
					{
						already = true;
					}
				}
				if (!already)
				{
					copy = Marshal.AllocHGlobal(328);
					byte[] tmp = new byte[328];
					Marshal.Copy(info, tmp, 0, 328);
					Marshal.Copy(tmp, 0, copy, 328);
					names = Marshal.AllocHGlobal((n + 1) * 8);
					for (int i = 0; i < n; i++)
					{
						Marshal.WriteIntPtr(names, i * 8, Marshal.ReadIntPtr(old, i * 8));
					}
					extName = Marshal.StringToHGlobalAnsi(FrameExt);
					Marshal.WriteIntPtr(names, n * 8, extName);
					Marshal.WriteInt32(copy, 312, n + 1);
					Marshal.WriteIntPtr(copy, 320, names);
					int r = origCreateInstance(copy, instOut);
					if (r >= 0)
					{
						frameExtEnabled = true;
						instance = (ulong)Marshal.ReadInt64(instOut);
						Log("OpenXR instance created with " + FrameExt);
						return r;
					}
					Log("runtime refused " + FrameExt + " (" + r + "), creating the instance without it");
				}
				else
				{
					frameExtEnabled = true;
				}
			}
			else
			{
				Log("runtime has no " + FrameExt + " (not SteamVR, or an old version) - only extra actions for SteamVR's binding screen");
			}
		}
		catch (Exception ex)
		{
			Log("create instance hook: " + ex.Message);
		}
		// note: the extension name strings are kept alive on purpose (the runtime may keep pointers)
		int res = origCreateInstance(info, instOut);
		if (res >= 0)
		{
			instance = (ulong)Marshal.ReadInt64(instOut);
		}
		return res;
	}

	private static ulong XrPath(string s)
	{
		IntPtr p = Marshal.StringToHGlobalAnsi(s);
		try
		{
			return (stringToPath(instance, p, out ulong path) >= 0) ? path : 0;
		}
		finally
		{
			Marshal.FreeHGlobal(p);
		}
	}

	private static string PathStr(ulong path)
	{
		if (path == 0)
		{
			return "";
		}
		IntPtr buf = Marshal.AllocHGlobal(256);
		try
		{
			return (pathToString(instance, path, 256, out uint _, buf) >= 0) ? Marshal.PtrToStringAnsi(buf) : ("path#" + path);
		}
		finally
		{
			Marshal.FreeHGlobal(buf);
		}
	}

	private static void WriteStr(IntPtr at, string s, int max)
	{
		byte[] b = Encoding.ASCII.GetBytes(s);
		int n = Math.Min(b.Length, max - 1);
		Marshal.Copy(b, 0, at, n);
		Marshal.WriteByte(at, n, 0);
	}

	private static void CreateActions(ulong inst)
	{
		if (setCreated || failed)
		{
			return;
		}
		setCreated = true;
		instance = inst;
		stringToPath = Fn<StringToPathFn>(inst, "xrStringToPath");
		pathToString = Fn<PathToStringFn>(inst, "xrPathToString");
		createActionSet = Fn<CreateActionSetFn>(inst, "xrCreateActionSet");
		createAction = Fn<CreateActionFn>(inst, "xrCreateAction");
		getBool = Fn<GetBoolFn>(inst, "xrGetActionStateBoolean");
		curProfile = Fn<CurProfileFn>(inst, "xrGetCurrentInteractionProfile");
		if (stringToPath == null || pathToString == null || createActionSet == null || createAction == null || getBool == null)
		{
			failed = true;
			Log("runtime functions missing - extra buttons off");
			return;
		}
		IntPtr ci = Marshal.AllocHGlobal(232);
		try
		{
			for (int b = 0; b < 232; b += 8)
			{
				Marshal.WriteInt64(ci, b, 0);
			}
			Marshal.WriteInt32(ci, XR_TYPE_ACTION_SET_CREATE_INFO);
			WriteStr(ci + 16, "ddvvr_extra", 64);
			WriteStr(ci + 80, "DDV VR extra buttons", 128);
			Marshal.WriteInt32(ci, 208, 0);
			int r = createActionSet(inst, ci, out actionSet);
			if (r < 0)
			{
				failed = true;
				Log("xrCreateActionSet failed (" + r + ")");
				return;
			}
			for (int i = 0; i < extras.Length; i++)
			{
				for (int b = 0; b < 232; b += 8)
				{
					Marshal.WriteInt64(ci, b, 0);
				}
				Marshal.WriteInt32(ci, XR_TYPE_ACTION_CREATE_INFO);
				WriteStr(ci + 16, extras[i].id, 64);
				Marshal.WriteInt32(ci, 80, XR_ACTION_TYPE_BOOLEAN);
				WriteStr(ci + 96, extras[i].label, 128);
				r = createAction(actionSet, ci, out actions[i]);
				if (r < 0)
				{
					Log("xrCreateAction " + extras[i].id + " failed (" + r + ")");
					actions[i] = 0;
				}
			}
			Log("created " + extras.Length + " extra actions (A, B, X, Y, d-pad, Menu, View, bumpers)");
		}
		finally
		{
			Marshal.FreeHGlobal(ci);
		}
	}

	private static int SuggestHook(ulong inst, IntPtr sugg)
	{
		try
		{
			CreateActions(inst);
			if (!failed)
			{
				string prof = PathStr((ulong)Marshal.ReadInt64(sugg, 16));
				int n = Marshal.ReadInt32(sugg, 24);
				IntPtr arr = Marshal.ReadIntPtr(sugg, 32);
				List<(ulong, string)> into = prof.EndsWith("/valve/index_controller") ? appIndex : (prof.EndsWith("/oculus/touch_controller") ? appTouch : null);
				into?.Clear();
				StringBuilder sb = new StringBuilder();
				for (int i = 0; i < n; i++)
				{
					ulong a = (ulong)Marshal.ReadInt64(arr, i * 16);
					string p = PathStr((ulong)Marshal.ReadInt64(arr, i * 16 + 8));
					into?.Add((a, p));
					sb.Append(' ').Append(p);
				}
				pending.Add("the mod suggests " + prof + ":" + sb);
			}
		}
		catch (Exception ex)
		{
			Log("suggest hook: " + ex.Message);
		}
		return origSuggest(inst, sugg);
	}

	private static int SuggestList(List<(ulong action, ulong path)> list)
	{
		IntPtr arr = Marshal.AllocHGlobal(Math.Max(1, list.Count) * 16);
		IntPtr s = Marshal.AllocHGlobal(40);
		try
		{
			for (int i = 0; i < list.Count; i++)
			{
				Marshal.WriteInt64(arr, i * 16, (long)list[i].action);
				Marshal.WriteInt64(arr, i * 16 + 8, (long)list[i].path);
			}
			Marshal.WriteInt32(s, 0, XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING);
			Marshal.WriteInt32(s, 4, 0);
			Marshal.WriteInt64(s, 8, 0);
			Marshal.WriteInt64(s, 16, (long)XrPath(FrameProfile));
			Marshal.WriteInt64(s, 24, list.Count);
			Marshal.WriteIntPtr(s, 32, arr);
			return origSuggest(instance, s);
		}
		finally
		{
			Marshal.FreeHGlobal(arr);
			Marshal.FreeHGlobal(s);
		}
	}

	// The mod's own Index bindings, moved onto the Frame controller. Left a/b (and Touch x/y) don't exist on the
	// Frame's left controller - X/Y come from the extra actions instead.
	private static List<(ulong action, ulong path)> AppOnFrame()
	{
		List<(ulong, ulong)> l = new List<(ulong, ulong)>();
		List<(ulong action, string path)> src = (appIndex.Count > 0) ? appIndex : appTouch;
		foreach (var (action, path) in src)
		{
			bool left = path.StartsWith("/user/hand/left");
			if (Regex.IsMatch(path, "/input/(x|y)/") || (left && Regex.IsMatch(path, "/input/(a|b)/")))
			{
				continue;
			}
			if (path.Contains("/input/trackpad") || path.Contains("/input/system") || path.Contains("/input/menu"))
			{
				continue;
			}
			ulong p = XrPath(path);
			if (p != 0)
			{
				l.Add((action, p));
			}
		}
		return l;
	}

	private static void SuggestFrame()
	{
		if (frameSuggested || !frameExtEnabled || failed || (appIndex.Count == 0 && appTouch.Count == 0))
		{
			if (!frameExtEnabled)
			{
				Log("Steam Frame profile not used (extension off)");
			}
			return;
		}
		ulong prof = XrPath(FrameProfile);
		if (prof == 0)
		{
			Log("runtime does not know " + FrameProfile);
			return;
		}
		List<(ulong action, ulong path)> app = AppOnFrame();
		List<(ulong action, ulong path)> all = new List<(ulong, ulong)>(app);
		List<string> names = new List<string>();
		for (int i = 0; i < extras.Length; i++)
		{
			if (actions[i] == 0)
			{
				continue;
			}
			foreach (string ps in extras[i].paths)
			{
				ulong p = XrPath(ps);
				if (p != 0)
				{
					all.Add((actions[i], p));
				}
			}
		}
		int r = SuggestList(all);
		if (r >= 0)
		{
			frameSuggested = true;
			Log("Steam Frame bindings accepted (" + app.Count + " of the mod's own + " + (all.Count - app.Count) + " extra)");
			return;
		}
		Log("all-in-one Frame bindings refused (" + r + "), checking them one by one");
		// A failed suggestion changes nothing, so first make sure the mod's own bindings work on the Frame...
		r = SuggestList(app);
		if (r < 0)
		{
			StringBuilder sb = new StringBuilder();
			foreach (var (a, p) in app)
			{
				sb.Append(' ').Append(PathStr(p));
			}
			Log("the mod's own bindings don't map onto the Frame profile (" + r + "), Frame profile not used. Paths:" + sb);
			return;
		}
		frameSuggested = true;
		// ...then add the extra buttons that the runtime accepts.
		List<(ulong action, ulong path)> ok = new List<(ulong, ulong)>(app);
		List<string> refused = new List<string>();
		for (int i = 0; i < extras.Length; i++)
		{
			if (actions[i] == 0)
			{
				continue;
			}
			foreach (string ps in extras[i].paths)
			{
				ulong p = XrPath(ps);
				if (p == 0)
				{
					continue;
				}
				ok.Add((actions[i], p));
				if (SuggestList(ok) < 0)
				{
					ok.RemoveAt(ok.Count - 1);
					refused.Add(ps);
				}
			}
		}
		SuggestList(ok);
		Log("Steam Frame bindings: " + app.Count + " of the mod's own + " + (ok.Count - app.Count) + " extra" + ((refused.Count > 0) ? (", refused: " + string.Join(" ", refused)) : ""));
	}

	private static int AttachHook(ulong session, IntPtr info)
	{
		try
		{
			foreach (string s in pending)
			{
				Log(s);
			}
			pending.Clear();
			if (setCreated && !failed && actionSet != 0)
			{
				SuggestFrame();
				// XrSessionActionSetsAttachInfo: count @16, actionSets @24, size 32
				int n = Marshal.ReadInt32(info, 16);
				IntPtr old = Marshal.ReadIntPtr(info, 24);
				IntPtr arr = Marshal.AllocHGlobal((n + 1) * 8);
				IntPtr copy = Marshal.AllocHGlobal(32);
				try
				{
					for (int i = 0; i < n; i++)
					{
						Marshal.WriteInt64(arr, i * 8, Marshal.ReadInt64(old, i * 8));
					}
					Marshal.WriteInt64(arr, n * 8, (long)actionSet);
					Marshal.WriteInt64(copy, 0, Marshal.ReadInt64(info, 0));
					Marshal.WriteInt64(copy, 8, Marshal.ReadInt64(info, 8));
					Marshal.WriteInt64(copy, 16, n + 1);
					Marshal.WriteIntPtr(copy, 24, arr);
					int r = origAttach(session, copy);
					if (r >= 0)
					{
						setAttached = true;
						profileDirty = true;
						Log("extra action set attached" + (frameSuggested ? " - Steam Frame layout active" : " - bind the extra buttons in SteamVR's controller binding screen for this game"));
						return r;
					}
					Log("attaching the extra action set failed (" + r + "), going on without it");
				}
				finally
				{
					Marshal.FreeHGlobal(arr);
					Marshal.FreeHGlobal(copy);
				}
			}
		}
		catch (Exception ex)
		{
			Log("attach hook: " + ex.Message);
		}
		return origAttach(session, info);
	}

	private static int PollHook(ulong inst, IntPtr eventData)
	{
		int r = origPoll(inst, eventData);
		// XR_SUCCESS with an event; XR_TYPE_EVENT_DATA_INTERACTION_PROFILE_CHANGED = 52
		if (r == 0 && eventData != IntPtr.Zero && Marshal.ReadInt32(eventData) == 52)
		{
			profileDirty = true;
		}
		return r;
	}

	private static int SyncHook(ulong session, IntPtr info)
	{
		if (!setAttached || failed)
		{
			return origSync(session, info);
		}
		int r;
		try
		{
			// XrActionsSyncInfo: count @16, activeActionSets @24 (XrActiveActionSet = set + subaction path, 16 bytes)
			int n = Marshal.ReadInt32(info, 16);
			IntPtr old = Marshal.ReadIntPtr(info, 24);
			if (syncBuf == IntPtr.Zero || syncCap < n + 1)
			{
				if (syncBuf != IntPtr.Zero)
				{
					Marshal.FreeHGlobal(syncBuf);
				}
				syncCap = n + 4;
				syncBuf = Marshal.AllocHGlobal(32 + syncCap * 16);
				getInfoBuf = Marshal.AllocHGlobal(32);
				stateBuf = Marshal.AllocHGlobal(40);
			}
			IntPtr arr = syncBuf + 32;
			for (int i = 0; i < n * 2; i++)
			{
				Marshal.WriteInt64(arr, i * 8, Marshal.ReadInt64(old, i * 8));
			}
			Marshal.WriteInt64(arr, n * 16, (long)actionSet);
			Marshal.WriteInt64(arr, n * 16 + 8, 0);
			Marshal.WriteInt64(syncBuf, 0, Marshal.ReadInt64(info, 0));
			Marshal.WriteInt64(syncBuf, 8, Marshal.ReadInt64(info, 8));
			Marshal.WriteInt64(syncBuf, 16, n + 1);
			Marshal.WriteIntPtr(syncBuf, 24, arr);
			r = origSync(session, syncBuf);
			if (r < 0)
			{
				failed = true;
				Log("xrSyncActions with the extra set failed (" + r + ") - extra buttons off");
				return origSync(session, info);
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Log("sync hook: " + ex.Message + " - extra buttons off");
			return origSync(session, info);
		}
		try
		{
			int bits = 0;
			for (int i = 0; i < extras.Length; i++)
			{
				if (actions[i] == 0)
				{
					continue;
				}
				Marshal.WriteInt32(getInfoBuf, 0, XR_TYPE_ACTION_STATE_GET_INFO);
				Marshal.WriteInt32(getInfoBuf, 4, 0);
				Marshal.WriteInt64(getInfoBuf, 8, 0);
				Marshal.WriteInt64(getInfoBuf, 16, (long)actions[i]);
				Marshal.WriteInt64(getInfoBuf, 24, 0);
				for (int b = 0; b < 40; b += 8)
				{
					Marshal.WriteInt64(stateBuf, b, 0);
				}
				Marshal.WriteInt32(stateBuf, 0, XR_TYPE_ACTION_STATE_BOOLEAN);
				if (getBool(session, getInfoBuf, stateBuf) >= 0 && Marshal.ReadInt32(stateBuf, 16) != 0)
				{
					bits |= extras[i].bit;
				}
			}
			Buttons = bits;
			ushort now = (ushort)bits;
			if ((now & ~prevButtons) != 0 && pressLogs++ < 30)
			{
				StringBuilder sb = new StringBuilder();
				for (int i = 0; i < extras.Length; i++)
				{
					if ((now & ~prevButtons & extras[i].bit) != 0)
					{
						sb.Append(' ').Append(extras[i].label);
					}
				}
				Log("press" + sb);
			}
			prevButtons = now;
			if (curProfile != null && profileDirty)
			{
				profileDirty = false;
				LogProfile(session, 0, "/user/hand/left");
				LogProfile(session, 1, "/user/hand/right");
			}
		}
		catch (Exception ex2)
		{
			Log("reading extra buttons: " + ex2.Message);
		}
		return r;
	}

	private static void LogProfile(ulong session, int idx, string hand)
	{
		IntPtr st = Marshal.AllocHGlobal(24);
		try
		{
			Marshal.WriteInt64(st, 0, XR_TYPE_INTERACTION_PROFILE_STATE);
			Marshal.WriteInt64(st, 8, 0);
			Marshal.WriteInt64(st, 16, 0);
			if (curProfile(session, XrPath(hand), st) >= 0)
			{
				string p = PathStr((ulong)Marshal.ReadInt64(st, 16));
				if (p != lastProfile[idx])
				{
					lastProfile[idx] = p;
					Log(hand + " uses " + ((p.Length > 0) ? p : "(nothing yet)"));
					bool frame = (lastProfile[0] ?? "").EndsWith("/valve/frame_controller") || (lastProfile[1] ?? "").EndsWith("/valve/frame_controller");
					if (frame != FrameActive)
					{
						FrameActive = frame;
						Log(frame ? "Steam Frame controllers -> Frame layout (real d-pad, bumpers, Menu, View; grips free for VR)" : "Quest/Index-style controllers -> original mod controls");
					}
				}
			}
		}
		finally
		{
			Marshal.FreeHGlobal(st);
		}
	}
}
