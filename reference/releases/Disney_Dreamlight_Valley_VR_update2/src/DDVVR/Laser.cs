using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

internal static class Laser
{
	private static Beam line;

	private static GameObject dot;

	public static void Ensure()
	{
		if (line == null)
		{
			line = new Beam("VR_Laser", new Color(1f, 0.15f, 0.1f, 0.55f), 0.0025f);
			dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
			Object.Destroy(dot.GetComponent<Collider>());
			dot.name = "VR_LaserDot";
			Object.DontDestroyOnLoad(dot);
			Renderer component = dot.GetComponent<Renderer>();
			Material material = Util.MakeUnlitMaterial(new Color(1f, 0.15f, 0.1f, 0.9f), 3001);
			if (material != null)
			{
				component.material = material;
			}
			component.shadowCastingMode = ShadowCastingMode.Off;
			component.receiveShadows = false;
			line.Show(on: false);
			dot.SetActive(value: false);
		}
	}

	public static void UpdateLaser()
	{
		Ensure();
		VRRig i = VRRig.I;
		string value = Plugin.LaserSight.Value;
		if (SettingsMenu.Open || !Game.FirstPerson || !Game.Driving || !Plugin.AimWithHand.Value || i == null || !i.TrackingValid || (!(value == "Always") && (!(value == "Aiming") || !VRInput.LaserHeld())))
		{
			line.Show(on: false);
			dot.SetActive(value: false);
			return;
		}
		Vector3 aimPos = Game.AimPos;
		Vector3 vector = Game.AimRot * Vector3.forward;
		bool flag = Physics.Raycast(aimPos + vector * 0.05f, vector, out var hitInfo, 200f, -5, QueryTriggerInteraction.Ignore);
		Vector3 vector2 = (flag ? hitInfo.point : (aimPos + vector * 200f));
		line.Set(Muzzle(aimPos), vector2);
		dot.SetActive(flag);
		if (flag)
		{
			dot.transform.position = vector2;
			float num = Vector3.Distance(i.Head.position, vector2);
			dot.transform.localScale = Vector3.one * Mathf.Clamp(num * 0.006f, 0.006f, 0.25f);
		}
	}

	private static Vector3 Muzzle(Vector3 fallback)
	{
		try
		{
			return fallback;
		}
		catch
		{
			return fallback;
		}
	}
}
