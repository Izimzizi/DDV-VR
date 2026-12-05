using System;
using System.Collections;
using BepInEx.Unity.IL2CPP.Utils;
using UnityEngine;

namespace DDVVR;

/// <summary>
/// The mod's one MonoBehaviour (on a hidden DontDestroyOnLoad object made by Plugin.SpawnHost).
///  - A second after the game's first frame it builds the rig and starts OpenXR (5 tries, 3 s apart).
///  - Every frame it runs the mod's modules in a fixed order (Steps); the rig's pose update runs later, just before
///    Unity draws, and the frame goes to the headset at the end of the frame.
///  - If the game destroys it, a new one is made; when the game quits, OpenXR is shut down.
/// </summary>
public class VRBehaviour(IntPtr ptr) : MonoBehaviour(ptr)
{
	private static bool rigMade;
	private static bool quitting;

	private float buildAt = -1f;
	private bool running;

	private readonly struct Step
	{
		public readonly string Name;
		public readonly int Bucket;
		public readonly Action Run;

		public Step(string name, int bucket, Action run)
		{
			Name = name;
			Bucket = bucket;
			Run = run;
		}
	}

	// The modules, in the order they run each frame. Game state first (everything reads it), then rendering
	// settings, the menus and UI, held items and tools, the game's input, and last the view's own controls.
	private static readonly Step[] Steps =
	{
		new Step("tick: config / DLSS", -1, () => { Plugin.CheckConfigReload(); Dlss.Tick(); }),
		new Step("tick: Game.Tick", PerfDiag.GameTick, Game.Tick),
		new Step("tick: RoomScale", PerfDiag.OtherTicks, RoomScale.Tick),
		new Step("tick: FirstPersonBody", PerfDiag.OtherTicks, () => FirstPersonBody.Apply(Game.FirstPerson && (Plugin.HideBodyInFirstPerson.Value || FullBody.On))),
		new Step("tick: RenderFix", PerfDiag.OtherTicks, () => { RenderFix.Tick(); QualityDiag.Tick(); TextureStreaming.Tick(); SmartCull.Tick(); }),
		new Step("tick: SettingsMenu", PerfDiag.SettingsMenu, SettingsMenu.Tick),
		new Step("tick: gestures / haptics", PerfDiag.OtherTicks, () => { Gestures.Update(); HapticCues.Update(); }),
		new Step("tick: WorldPrompts", PerfDiag.WorldIcons, WorldPrompts.Tick),
		new Step("tick: Watch", PerfDiag.HandHud, Watch.Tick),
		new Step("tick: ToolRing", PerfDiag.HandHud, ToolRing.Tick),
		new Step("tick: HeldItem", PerfDiag.HeldItem, HeldItem.Tick),
		new Step("tick: CharacterHands", PerfDiag.CharacterHands, CharacterHands.Tick),
		new Step("tick: FullBody", PerfDiag.OtherTicks, () => { BodyCalibration.Tick(); FullBody.Tick(); }),
		new Step("tick: tools", PerfDiag.ToolSwing, () => { ToolSwing.Tick(); ToolPour.Tick(); }),
		new Step("tick: BodyFacing", PerfDiag.OtherTicks, BodyFacing.Tick),
		new Step("tick: ToolDiag", PerfDiag.ToolDiag, ToolDiag.Tick),
		new Step("tick: game input", PerfDiag.RewiredBridge, GameControls.Tick),
		new Step("tick: MenuFallback", PerfDiag.MenuFallback, () => { if (VRRig.Ready) MenuFallback.Tick(); }),
		new Step("tick: UI screen", PerfDiag.UIPanelTick, VrScreen.Tick),
		new Step("tick: FingerTouch", PerfDiag.OtherTicks, FingerTouch.Tick),
		new Step("tick: turning / diorama", -1, () =>
		{
			VRRig rig = VRRig.I;
			rig.Turn();
			Diorama.Tick(rig);
			TurnVignette.Update();
			ControllerMarkers.Update(VRRig.Ready && rig.TrackingValid && !CharacterHands.On);
		}),
	};

	private void Update()
	{
		if (!rigMade)
		{
			if (buildAt < 0f)
			{
				buildAt = Time.realtimeSinceStartup + 1f;
			}
			if (Time.realtimeSinceStartup < buildAt)
			{
				return;
			}
			rigMade = true;
			try
			{
				VRRig.Create(this);
			}
			catch (Exception ex)
			{
				Plugin.L.LogError("Could not build the VR rig: " + ex);
			}
		}
		if (!running)
		{
			Run();
		}
		if (VRRig.I == null)
		{
			return;
		}
		long t0 = PerfDiag.Now;
		foreach (Step step in Steps)
		{
			long t = PerfDiag.Now;
			try
			{
				step.Run();
			}
			catch (Exception ex)
			{
				Plugin.L.LogError(step.Name.Substring(6) + " failed: " + ex);
			}
			PerfDiag.Named(step.Name, t);
			if (step.Bucket >= 0)
			{
				PerfDiag.Add(step.Bucket, t);
			}
		}
		PerfDiag.Add(PerfDiag.Update, t0);
		PerfDiag.Frame();
	}

	// (again on a new behaviour after the game destroyed the old one)
	private void Run()
	{
		running = true;
		if (VRRig.I != null)
		{
			VRRig.I.Host = this;
		}
		this.StartCoroutine(StartOpenXR());
		this.StartCoroutine(SubmitEveryFrame());
	}

	private IEnumerator StartOpenXR()
	{
		for (int attempt = 1; attempt <= 5 && !VRRig.Ready; attempt++)
		{
			if (VRRig.I != null && VRRig.I.TryStartOpenXR(attempt))
			{
				yield break;
			}
			yield return new WaitForSecondsRealtime(3f);
		}
	}

	private IEnumerator SubmitEveryFrame()
	{
		var endOfFrame = new WaitForEndOfFrame();
		while (true)
		{
			yield return endOfFrame;
			long t0 = PerfDiag.Now;
			try
			{
				VRRig.I?.EndOfFrame();
				long t = PerfDiag.Now;
				HeldItem.EndOfFrame();
				PerfDiag.Named("submit: HeldItem.EndOfFrame (reel / rod)", t);
			}
			catch (Exception ex)
			{
				Plugin.L.LogError("End of frame failed: " + ex.Message);
			}
			PerfDiag.Add(PerfDiag.EndOfFrame, t0);
		}
	}

	private void OnApplicationQuit()
	{
		quitting = true;
	}

	private void OnDestroy()
	{
		if (quitting)
		{
			Plugin.L.LogInfo("The game is closing: VR off");
			VRRig.I?.Shutdown();
			return;
		}
		Plugin.L.LogWarning("The game destroyed the VR behaviour: making a new one");
		Plugin.SpawnHost();
	}
}
