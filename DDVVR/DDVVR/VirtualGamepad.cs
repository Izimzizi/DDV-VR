using System;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx;
using UnityEngine;

namespace DDVVR;

internal static class VirtualGamepad
{
	private struct XUSB_REPORT
	{
		public ushort wButtons;

		public byte bLeftTrigger;

		public byte bRightTrigger;

		public short sThumbLX;

		public short sThumbLY;

		public short sThumbRX;

		public short sThumbRY;
	}

	private const string Dll = "ViGEmClient";

	private const uint OK = 536870912u;

	private const uint BUS_NOT_FOUND = 3758096385u;

	private static IntPtr client;

	private static IntPtr target;

	private static bool tried;

	public static bool Active;

	private static XUSB_REPORT last;

	private static int errors;

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr LoadLibraryW(string path);

	[DllImport("ViGEmClient", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr vigem_alloc();

	[DllImport("ViGEmClient", CallingConvention = CallingConvention.Cdecl)]
	private static extern uint vigem_connect(IntPtr client);

	[DllImport("ViGEmClient", CallingConvention = CallingConvention.Cdecl)]
	private static extern void vigem_disconnect(IntPtr client);

	[DllImport("ViGEmClient", CallingConvention = CallingConvention.Cdecl)]
	private static extern void vigem_free(IntPtr client);

	[DllImport("ViGEmClient", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr vigem_target_x360_alloc();

	[DllImport("ViGEmClient", CallingConvention = CallingConvention.Cdecl)]
	private static extern uint vigem_target_add(IntPtr client, IntPtr target);

	[DllImport("ViGEmClient", CallingConvention = CallingConvention.Cdecl)]
	private static extern uint vigem_target_remove(IntPtr client, IntPtr target);

	[DllImport("ViGEmClient", CallingConvention = CallingConvention.Cdecl)]
	private static extern void vigem_target_free(IntPtr target);

	[DllImport("ViGEmClient", CallingConvention = CallingConvention.Cdecl)]
	private static extern uint vigem_target_x360_update(IntPtr client, IntPtr target, XUSB_REPORT report);

	public static void Start()
	{
		if (tried)
		{
			return;
		}
		tried = true;
		if (!Plugin.VirtualGamepad.Value)
		{
			Plugin.L.LogInfo("Virtual Xbox pad: switched off ([Input] VirtualGamepad)");
			return;
		}
		try
		{
			string text = Path.Combine(Paths.PluginPath, "DDVVR", "ViGEmClient.dll");
			if (!File.Exists(text))
			{
				Plugin.L.LogWarning("Virtual Xbox pad: ViGEmClient.dll missing next to DDVVR.dll");
				return;
			}
			if (LoadLibraryW(text) == IntPtr.Zero)
			{
				Plugin.L.LogWarning("Virtual Xbox pad: could not load ViGEmClient.dll (error " + Marshal.GetLastWin32Error() + ")");
				return;
			}
			client = vigem_alloc();
			if (client == IntPtr.Zero)
			{
				Plugin.L.LogWarning("Virtual Xbox pad: vigem_alloc failed");
				return;
			}
			uint num = vigem_connect(client);
			if (num != 536870912)
			{
				Plugin.L.LogWarning((num == 3758096385u) ? "Virtual Xbox pad: the ViGEmBus driver is not installed - install ViGEmBus (see README) for the title screen, pause and menu buttons to work with the VR controllers." : ("Virtual Xbox pad: could not connect to ViGEmBus (0x" + num.ToString("X8") + ")"));
				vigem_free(client);
				client = IntPtr.Zero;
				return;
			}
			target = vigem_target_x360_alloc();
			num = vigem_target_add(client, target);
			if (num != 536870912)
			{
				Plugin.L.LogWarning("Virtual Xbox pad: could not plug in the pad (0x" + num.ToString("X8") + ")");
				vigem_target_free(target);
				target = IntPtr.Zero;
				vigem_disconnect(client);
				vigem_free(client);
				client = IntPtr.Zero;
			}
			else
			{
				Active = true;
				Plugin.L.LogInfo("Virtual Xbox pad plugged in - the VR controllers are an Xbox 360 pad for the game");
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Virtual Xbox pad unavailable: " + ex.Message);
			Active = false;
		}
	}

	private static short Stick(float v)
	{
		return (short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32767, 32767);
	}

	public static void Tick()
	{
		if (!Active)
		{
			return;
		}
		VRInput.EnsureFrame();
		uint b = VRInput.PadButtons;
		ushort w = 0;
		Bit(PadControl.DpadUp, 1);
		Bit(PadControl.DpadDown, 2);
		Bit(PadControl.DpadLeft, 4);
		Bit(PadControl.DpadRight, 8);
		Bit(PadControl.Start, 16);
		Bit(PadControl.Select, 32);
		Bit(PadControl.LeftStickButton, 64);
		Bit(PadControl.RightStickButton, 128);
		Bit(PadControl.LeftShoulder, 256);
		Bit(PadControl.RightShoulder, 512);
		Bit(PadControl.ButtonSouth, 4096);
		Bit(PadControl.ButtonEast, 8192);
		Bit(PadControl.ButtonWest, 16384);
		Bit(PadControl.ButtonNorth, 32768);
		float num = Mathf.Max(VRInput.PadLeftTrigger, ((b & 0x4000) != 0) ? 1f : 0f);
		float num2 = Mathf.Max(VRInput.PadRightTrigger, ((b & 0x8000) != 0) ? 1f : 0f);
		XUSB_REPORT report = new XUSB_REPORT
		{
			wButtons = w,
			bLeftTrigger = (byte)Mathf.Clamp(Mathf.RoundToInt(num * 255f), 0, 255),
			bRightTrigger = (byte)Mathf.Clamp(Mathf.RoundToInt(num2 * 255f), 0, 255),
			sThumbLX = Stick(VRInput.PadLeftStick.x),
			sThumbLY = Stick(VRInput.PadLeftStick.y),
			sThumbRX = Stick(VRInput.PadRightStick.x),
			sThumbRY = Stick(VRInput.PadRightStick.y)
		};
		if (report.wButtons == last.wButtons && report.bLeftTrigger == last.bLeftTrigger && report.bRightTrigger == last.bRightTrigger && report.sThumbLX == last.sThumbLX && report.sThumbLY == last.sThumbLY && report.sThumbRX == last.sThumbRX && report.sThumbRY == last.sThumbRY)
		{
			return;
		}
		last = report;
		try
		{
			uint num3 = vigem_target_x360_update(client, target, report);
			if (num3 != 536870912 && errors++ < 5)
			{
				Plugin.L.LogWarning("Virtual Xbox pad update failed (0x" + num3.ToString("X8") + ")");
			}
		}
		catch (Exception ex)
		{
			if (errors++ < 5)
			{
				Plugin.L.LogWarning("Virtual Xbox pad: " + ex.Message);
			}
		}
		void Bit(PadControl c, ushort x)
		{
			if ((b & (uint)(1 << (int)c)) != 0)
			{
				w |= x;
			}
		}
	}

	public static void Stop()
	{
		if (client == IntPtr.Zero)
		{
			return;
		}
		try
		{
			if (target != IntPtr.Zero)
			{
				vigem_target_remove(client, target);
				vigem_target_free(target);
				target = IntPtr.Zero;
			}
			vigem_disconnect(client);
			vigem_free(client);
		}
		catch
		{
		}
		client = IntPtr.Zero;
		Active = false;
	}
}
