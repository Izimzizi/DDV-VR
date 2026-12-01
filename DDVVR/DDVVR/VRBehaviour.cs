using System;
using System.Collections;
using BepInEx.Unity.IL2CPP.Utils;
using UnityEngine;

namespace DDVVR;

public class VRBehaviour(IntPtr ptr) : MonoBehaviour(ptr)
{
	private static bool started;

	private static bool quitting;

	private float startAt = -1f;

	private bool loops;

	private void Update()
	{
		StartupSkip.Tick();
		try
		{
			if (!started)
			{
				if (startAt < 0f)
				{
					startAt = Time.realtimeSinceStartup + 1f;
				}
				if (!(Time.realtimeSinceStartup < startAt))
				{
					started = true;
					StartLoops();
					VRRig.Create(this);
				}
			}
			else
			{
				if (!loops)
				{
					StartLoops();
				}
				VRRig.I?.Update();
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogError("Update failed: " + ex);
		}
	}

	private void LateUpdate()
	{
		try
		{
			VRRig.I?.LateUpdate();
		}
		catch (Exception ex)
		{
			Plugin.L.LogError("LateUpdate failed: " + ex);
		}
	}

	private void StartLoops()
	{
		loops = true;
		if (VRRig.I != null)
		{
			VRRig.I.Host = this;
		}
		this.StartCoroutine(StartupRoutine());
		this.StartCoroutine(EndOfFrameLoop());
	}

	private void OnApplicationQuit()
	{
		quitting = true;
	}

	private void OnDestroy()
	{
		if (quitting)
		{
			Plugin.L.LogInfo("Game closing - VR off");
			VirtualGamepad.Stop();
			VRRig.I?.Shutdown();
		}
		else
		{
			Plugin.L.LogWarning("VR behaviour destroyed by the game - making a new one");
			Plugin.SpawnHost();
		}
	}

	private IEnumerator StartupRoutine()
	{
		while (VRRig.I == null)
		{
			yield return null;
		}
		VRRig rig = VRRig.I;
		for (int attempt = 1; attempt <= 5; attempt++)
		{
			if (VRRig.Ready)
			{
				break;
			}
			if (rig.TryStartOpenXR(attempt))
			{
				break;
			}
			yield return new WaitForSecondsRealtime(3f);
		}
	}

	private IEnumerator EndOfFrameLoop()
	{
		WaitForEndOfFrame wait = new WaitForEndOfFrame();
		while (true)
		{
			yield return wait;
			try
			{
				VRRig.I?.EndOfFrame();
				HeldItem.EndOfFrame();
			}
			catch (Exception ex)
			{
				Plugin.L.LogError("End of frame failed: " + ex.Message);
			}
		}
	}
}
