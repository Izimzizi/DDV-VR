using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

internal class Beam
{
	private readonly GameObject go;

	private readonly float width;

	public Beam(string name, Color color, float width)
	{
		this.width = width;
		go = GameObject.CreatePrimitive(PrimitiveType.Cube);
		Object.Destroy(go.GetComponent<Collider>());
		go.name = name;
		Object.DontDestroyOnLoad(go);
		Renderer component = go.GetComponent<Renderer>();
		Material material = Util.MakeUnlitMaterial(color, 3001);
		if (material != null)
		{
			component.material = material;
		}
		component.shadowCastingMode = ShadowCastingMode.Off;
		component.receiveShadows = false;
		go.SetActive(value: false);
	}

	public void Show(bool on)
	{
		if (go != null && go.activeSelf != on)
		{
			go.SetActive(on);
		}
	}

	public void Set(Vector3 a, Vector3 b)
	{
		Vector3 vector = b - a;
		float magnitude = vector.magnitude;
		if (magnitude < 0.0001f)
		{
			Show(on: false);
			return;
		}
		Show(on: true);
		go.transform.SetPositionAndRotation((a + b) * 0.5f, Quaternion.LookRotation(vector / magnitude));
		go.transform.localScale = new Vector3(width * VRRig.S, width * VRRig.S, magnitude);
	}
}
