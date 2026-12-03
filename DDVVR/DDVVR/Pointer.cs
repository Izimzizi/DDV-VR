using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Mdl.Navigation;
using UnityEngine;

namespace DDVVR;

internal static class Pointer
{
	private static Beam beam;

	private static Beam beamHit;

	private static GameObject dot;

	private static PlayerNavigation nav;

	private static float nextNav;

	private static bool prevA;

	private static int logs;

	private static readonly RaycastHit[] none = new RaycastHit[0];

	public static bool On;

	private static bool prevCombo;

	private static PlayerTaskCollider pending;

	private static float pendingSince;

	private static float pressUntil;

	private static float arrivedAt;

	private static bool Usable
	{
		get
		{
			if (Plugin.PointerInteract.Value && VRRig.Ready && Game.Driving && !SettingsMenu.Open && !ItemCalibration.Active && !ItemCalibration.WaitRelease)
			{
				return !HandHud.WheelOpen;
			}
			return false;
		}
	}

	public static bool Active
	{
		get
		{
			if (On)
			{
				return Usable;
			}
			return false;
		}
	}

	public static bool InjectA => Time.unscaledTime < pressUntil;

	private static void Toggle()
	{
		bool flag = Usable && Controls.Held(Hand.Main, Btn.Grip) && Controls.Held(Hand.Main, Btn.Primary);
		if (flag && !prevCombo)
		{
			On = !On;
			Plugin.L.LogInfo("Pointer " + (On ? "on" : "off"));
			try
			{
				if (Plugin.Haptics.Value)
				{
					XR.Haptic(Controls.Index(Hand.Main), 0.6f, 0.08f);
				}
			}
			catch
			{
			}
			prevA = true;
		}
		prevCombo = flag;
	}

	private static void Ensure()
	{
		if (beam == null)
		{
			beam = new Beam("VR_PointerBeam", new Color(0.4f, 0.7f, 1f, 0.5f), 0.004f);
			beamHit = new Beam("VR_PointerBeamHit", new Color(0.3f, 1f, 0.4f, 0.7f), 0.005f);
			dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
			UnityEngine.Object.Destroy(dot.GetComponent<Collider>());
			dot.name = "VR_PointerDot";
			UnityEngine.Object.DontDestroyOnLoad(dot);
			Material material = Util.MakeUnlitMaterial(new Color(1f, 1f, 1f, 0.9f), 3001);
			if (material != null)
			{
				dot.GetComponent<Renderer>().material = material;
			}
			dot.SetActive(value: false);
		}
	}

	private static void Hide()
	{
		if (beam != null)
		{
			beam.Show(on: false);
			beamHit.Show(on: false);
			if (dot.activeSelf)
			{
				dot.SetActive(value: false);
			}
		}
	}

	public static void Update()
	{
		Toggle();
		try
		{
			Follow();
		}
		catch
		{
		}
		if (!Active)
		{
			Hide();
			prevA = Controls.Held(Hand.Main, Btn.Primary);
			return;
		}
		VRRig i = VRRig.I;
		if (i == null || !i.TrackingValid)
		{
			Hide();
			return;
		}
		Ensure();
		Transform mainAim = i.MainAim;
		Vector3 position = mainAim.position;
		Vector3 forward = mainAim.forward;
		PlayerTaskCollider playerTaskCollider = null;
		// lengths are real metres times the view's scale (the diorama is much bigger than life)
		float sc = VRRig.S;
		Vector3 vector = position + forward * 15f * sc;
		bool ground = false;
		try
		{
			Il2CppStructArray<RaycastHit> il2CppStructArray = Physics.RaycastAll(position, forward, 40f * sc, -545, QueryTriggerInteraction.Collide);
			RaycastHit[] array = new RaycastHit[il2CppStructArray.Length];
			for (int j = 0; j < il2CppStructArray.Length; j++)
			{
				array[j] = il2CppStructArray[j];
			}
			Array.Sort(array, (RaycastHit x, RaycastHit y) => x.distance.CompareTo(y.distance));
			Transform playerT = Game.PlayerT;
			float num = float.MaxValue;
			RaycastHit[] array2 = array;
			for (int num2 = 0; num2 < array2.Length; num2++)
			{
				RaycastHit raycastHit = array2[num2];
				if (!(raycastHit.collider == null) && !raycastHit.collider.isTrigger && (!(playerT != null) || !raycastHit.collider.transform.IsChildOf(playerT)))
				{
					num = raycastHit.distance;
					vector = raycastHit.point;
					ground = true;
					PlayerTaskCollider componentInParent = raycastHit.collider.GetComponentInParent<PlayerTaskCollider>();
					if (componentInParent != null)
					{
						playerTaskCollider = componentInParent;
						ground = false;
					}
					break;
				}
			}
			if (playerTaskCollider == null)
			{
				array2 = array;
				for (int num2 = 0; num2 < array2.Length; num2++)
				{
					RaycastHit raycastHit2 = array2[num2];
					if (!(raycastHit2.collider == null) && !(raycastHit2.distance > num + 0.3f) && (!(playerT != null) || !raycastHit2.collider.transform.IsChildOf(playerT)))
					{
						PlayerTaskCollider componentInParent2 = raycastHit2.collider.GetComponentInParent<PlayerTaskCollider>();
						if (componentInParent2 != null)
						{
							playerTaskCollider = componentInParent2;
							ground = false;
							break;
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 5)
			{
				Plugin.L.LogWarning("Pointer: " + ex.Message);
			}
		}
		beam.Show(playerTaskCollider == null);
		beamHit.Show(playerTaskCollider != null);
		((playerTaskCollider != null) ? beamHit : beam).Set(position, vector);
		if (!dot.activeSelf)
		{
			dot.SetActive(value: true);
		}
		dot.transform.position = vector;
		float num3 = 0.03f * sc + 0.004f * Vector3.Distance(position, vector);
		dot.transform.localScale = new Vector3(num3, num3, num3);
		int num4;
		if (Controls.Held(Hand.Main, Btn.Primary))
		{
			num4 = ((!Controls.Held(Hand.Main, Btn.Grip)) ? 1 : 0);
			if (num4 != 0 && !prevA)
			{
				Fire(playerTaskCollider, vector, ground);
			}
		}
		else
		{
			num4 = 0;
		}
		prevA = (byte)num4 != 0;
	}

	private static PlayerNavigation Nav()
	{
		if ((nav == null || nav.WasCollected) && Time.unscaledTime > nextNav)
		{
			nextNav = Time.unscaledTime + 1f;
			nav = UnityEngine.Object.FindObjectOfType<PlayerNavigation>();
		}
		return nav;
	}

	private static void Walk(Vector3 point)
	{
		PlayerNavigation playerNavigation = Nav();
		if (!(playerNavigation == null) && !(playerNavigation._walkTaskDefinition == null))
		{
			playerNavigation.QueueTask(playerNavigation._walkTaskDefinition, point, new Il2CppReferenceArray<IPlayerTaskData>(0L));
		}
	}

	private static void Fire(PlayerTaskCollider task, Vector3 point, bool ground)
	{
		try
		{
			if (Nav() == null)
			{
				if (logs++ < 5)
				{
					Plugin.L.LogWarning("Pointer: player navigation not found");
				}
				return;
			}
			if (task != null)
			{
				Vector3 position = task.transform.position;
				try
				{
					if (task.Destination != null)
					{
						position = task.Destination.position;
					}
				}
				catch
				{
				}
				pending = task;
				pendingSince = Time.unscaledTime;
				arrivedAt = -1f;
				if (!Picked(task))
				{
					Walk(position);
				}
				if (logs++ < 40)
				{
					Plugin.L.LogInfo("Pointer: going to " + task.name);
				}
				try
				{
					if (Plugin.Haptics.Value)
					{
						XR.Haptic(Controls.Index(Hand.Main), 0.4f, 0.05f);
					}
					return;
				}
				catch
				{
					return;
				}
			}
			if (ground)
			{
				pending = null;
				Walk(point);
				if (logs++ < 40)
				{
					Plugin.L.LogInfo("Pointer: walk to " + point.ToString("F1"));
				}
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 10)
			{
				Plugin.L.LogWarning("Pointer interact: " + ex.Message);
			}
		}
	}

	private static bool Picked(PlayerTaskCollider task)
	{
		try
		{
			PlayerNavigation playerNavigation = Nav();
			GameObject gameObject = ((playerNavigation != null) ? playerNavigation.CurrentInteractible : null);
			if (gameObject == null || task == null || task.WasCollected)
			{
				return false;
			}
			Transform transform = gameObject.transform;
			Transform transform2 = task.transform;
			return transform.Pointer == transform2.Pointer || transform.IsChildOf(transform2) || transform2.IsChildOf(transform);
		}
		catch
		{
			return false;
		}
	}

	private static void Follow()
	{
		if (pending == null)
		{
			return;
		}
		if (pending.WasCollected || Time.unscaledTime - pendingSince > 10f)
		{
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Pointer: gave up (could not reach it)");
			}
			pending = null;
			return;
		}
		Transform playerT = Game.PlayerT;
		if (Picked(pending))
		{
			pressUntil = Time.unscaledTime + 0.15f;
			if (logs++ < 40)
			{
				Plugin.L.LogInfo("Pointer: interacting with " + pending.name);
			}
			pending = null;
		}
		else
		{
			if (!(playerT != null))
			{
				return;
			}
			Vector3 vector = pending.transform.position - playerT.position;
			vector.y = 0f;
			if (vector.magnitude < 1.6f && arrivedAt < 0f)
			{
				arrivedAt = Time.unscaledTime;
			}
			if (arrivedAt > 0f && Time.unscaledTime - arrivedAt > 0.8f)
			{
				pressUntil = Time.unscaledTime + 0.15f;
				if (logs++ < 40)
				{
					Plugin.L.LogInfo("Pointer: next to " + pending.name + " - pressing A");
				}
				pending = null;
			}
		}
	}
}
