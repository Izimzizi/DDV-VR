using System;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// The BepInEx entry point. Load binds the settings (Settings.cs), checks for the OpenXR loader, installs the
/// mod's Harmony patches and makes the hidden object that carries the VR behaviour.
/// </summary>
[BepInPlugin(Guid, Name, Version)]
public partial class Plugin : BasePlugin
{
	public const string Guid = "dreamlightvr";

	public const string Name = "DreamlightVR";

	// The mod's version (major.minor.patch), the only place it is set. 0.2.0 = first release of this fork,
	// based on King-EJ's upstream 0.1.26.
	public const string Version = "0.2.0";

	internal static ManualLogSource L { get; private set; }

	internal static Plugin Instance { get; private set; }

	internal static Harmony Harmony { get; private set; }

	public override void Load()
	{
		L = Log;
		Instance = this;
		CarryOverOldInstall();
		BindSettings();
		WatchConfigFile();
		if (!OwnXR.LoadLoader())
		{
			L.LogError("VR is off: openxr_loader.dll (the Khronos OpenXR loader) is not in " + Dir + ".");
			return;
		}
		try
		{
			ClassInjector.RegisterTypeInIl2Cpp<VrHost>();
		}
		catch (Exception ex)
		{
			L.LogError("VR is off: the VR behaviour could not be registered with the game: " + ex);
			return;
		}
		Harmony = new Harmony(Guid);
		InstallPatches(Harmony);
		Game.ApplyPatches();
		CreateHost();
		L.LogInfo(Name + " " + Version + " - a VR mod for Disney Dreamlight Valley - loaded (Unity " + Application.unityVersion + ", "
			+ SystemInfo.graphicsDeviceType + ")");
		L.LogInfo("Settings: View " + ViewMode.Value + ", diorama 1:" + DioramaScale.Value + ", AimWithHand " + AimWithHand.Value);
	}

	// Each part of the mod that patches game, Unity or Rewired methods installs its own patches.
	private static void InstallPatches(Harmony h)
	{
		GameControls.ApplyPatches(h);
		VrGlyphs.ApplyPatches(h);
		HapticCues.ApplyPatches(h);
		global::DreamlightVR.ToolDiag.ApplyPatches(h);
		global::DreamlightVR.ToolSwing.ApplyPatches(h);
		StartupSkip.ApplyPatches(h);
		KeepOnReset.ApplyPatches(h);
		RenderFix.ApplyPatches(h);
		EyeMatch.ApplyPatches(h);
		TemporalAA.ApplyPatches(h);
		Dlss.ApplyPatches(h);
		EyeCameras.ApplyPatches(h);
		FrameSubmit.ApplyPatches(h);
		HeadAudio.ApplyPatches(h);
	}

	/// <summary>The folder this DLL was loaded from (BepInEx\plugins\DreamlightVR): openxr_loader.dll and the DLSS files
	/// sit next to it.</summary>
	internal static string Dir => System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? System.IO.Path.Combine(Paths.PluginPath, Name);

	// The mod was called DDV-VR (plugin folder BepInEx\plugins\DDVVR, settings BepInEx\config\ddv.vr.cfg, finger poses
	// ddvvr_finger_poses.txt). The first start under the new name takes the old settings and finger poses over (the old
	// files are left as they are), and the old DLL, if still there, is reported: it would load as a second VR mod.
	private void CarryOverOldInstall()
	{
		try
		{
			string oldCfg = System.IO.Path.Combine(Paths.ConfigPath, "ddv.vr.cfg");
			if (System.IO.File.Exists(oldCfg) && !System.IO.File.Exists(Config.ConfigFilePath))
			{
				System.IO.File.Copy(oldCfg, Config.ConfigFilePath);
				Config.Reload();
				L.LogInfo("Settings taken over from the old " + oldCfg + " (left in place; it can be deleted)");
			}
			string oldPoses = System.IO.Path.Combine(Paths.ConfigPath, "ddvvr_finger_poses.txt");
			string newPoses = System.IO.Path.Combine(Paths.ConfigPath, "dreamlightvr_finger_poses.txt");
			if (System.IO.File.Exists(oldPoses) && !System.IO.File.Exists(newPoses))
			{
				System.IO.File.Copy(oldPoses, newPoses);
				L.LogInfo("Finger poses taken over from " + oldPoses);
			}
			string oldDll = System.IO.Path.Combine(Paths.PluginPath, "DDVVR", "DDVVR.dll");
			if (System.IO.File.Exists(oldDll))
			{
				L.LogWarning("The old version of this mod is still installed (" + oldDll + "): delete the folder " + System.IO.Path.GetDirectoryName(oldDll) + ", or both load and fight over the headset.");
			}
		}
		catch (Exception ex)
		{
			L.LogWarning("Taking over the old DDV-VR settings failed: " + ex.Message);
		}
	}

	/// <summary>Makes the hidden object that carries the VR behaviour (again, if the game destroyed it).</summary>
	internal static void CreateHost()
	{
		try
		{
			GameObject host = new GameObject(Name);
			KeepOnReset.Keep(host);
			host.hideFlags = HideFlags.HideAndDontSave;
			host.AddComponent<VrHost>();
		}
		catch (Exception ex)
		{
			L.LogError("The VR behaviour could not be made: " + ex.Message);
		}
	}

	/// <summary>Logs only with [General] VerboseLogging on.</summary>
	internal static void Verbose(string text)
	{
		if (VerboseLogging?.Value == true)
		{
			L.LogInfo(text);
		}
	}
}
