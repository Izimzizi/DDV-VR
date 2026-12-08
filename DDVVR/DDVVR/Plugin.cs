using System;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace DDVVR;

/// <summary>
/// The BepInEx entry point. Load binds the settings (Settings.cs), checks for the OpenXR loader, installs the
/// mod's Harmony patches and makes the hidden object that carries the VR behaviour.
/// </summary>
[BepInPlugin(Guid, "Disney Dreamlight Valley VR", Version)]
public partial class Plugin : BasePlugin
{
	public const string Guid = "ddv.vr";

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
		BindSettings();
		WatchConfigFile();
		if (!OwnXR.LoadLoader())
		{
			L.LogError("VR is off: openxr_loader.dll (the Khronos OpenXR loader) is not in BepInEx/plugins/DDVVR.");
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
		L.LogInfo("Disney Dreamlight Valley VR " + Version + " (DDV-VR fork) loaded (Unity " + Application.unityVersion + ", "
			+ SystemInfo.graphicsDeviceType + ")");
		L.LogInfo("Settings: View " + ViewMode.Value + ", diorama 1:" + DioramaScale.Value + ", AimWithHand " + AimWithHand.Value);
	}

	// Each part of the mod that patches game, Unity or Rewired methods installs its own patches.
	private static void InstallPatches(Harmony h)
	{
		GameControls.ApplyPatches(h);
		VrGlyphs.ApplyPatches(h);
		HapticCues.ApplyPatches(h);
		global::DDVVR.ToolDiag.ApplyPatches(h);
		global::DDVVR.ToolSwing.ApplyPatches(h);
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

	/// <summary>Makes the hidden object that carries the VR behaviour (again, if the game destroyed it).</summary>
	internal static void CreateHost()
	{
		try
		{
			GameObject host = new GameObject("DDVVR");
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
