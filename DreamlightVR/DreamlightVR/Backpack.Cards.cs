using System;
using System.Collections.Generic;
using Mdl.Avatar;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DreamlightVR;

// What the backpack's texts sit on, drawn over everything (no depth test, after the bag and the slots):
//  - notes ("no"): the game's own tool wheel cloud, the real particle effect (Toolbox._selectingToolVFXPrefab, the
//    cloud the game plays on the hand while you pick a tool), a copy of it behind the text, grown to cover the whole
//    text; our own soft cloud shape (Shapes.Cloud) if the player's toolbox has no such effect;
//  - item cards (Backpack.Info.cs): rounded parts (CardPart), sliced so their corners keep their shape at any size.
internal static partial class Backpack
{
	private sealed class CloudBack
	{
		public Transform T;
		public ParticleSystem[] Particles;
		// bound to a ring: its slot's item size (0: not); the puff count set
		public float Ring;
		public int Count;
		// time not placed yet (BackpackCloudEvery), the frames since; the puffs' own speed set
		public float Owed;
		public int Frames;
		public float Life = -1f;
		// the effect's growing over a puff's life (GrowthOf)
		public float[] Grow;
		public Material Flat;
		public float Alpha;
	}

	private static Shader uiShader;
	private static bool cloudLogged;

	// the box the texts cover (their rendered text, in the parent's space), with a margin
	private static Rect TextBox(float pad, params TextMeshPro[] texts)
	{
		bool any = false;
		Rect r = default;
		foreach (TextMeshPro t in texts)
		{
			if (t == null || string.IsNullOrEmpty(t.text))
			{
				continue;
			}
			t.ForceMeshUpdate();
			Bounds b = t.textBounds;
			if (b.size.x <= 0f)
			{
				continue;
			}
			Vector3 lp = t.transform.localPosition;
			Rect one = new Rect(lp.x + b.min.x, lp.y + b.min.y, b.size.x, b.size.y);
			r = any ? Rect.MinMaxRect(Mathf.Min(r.xMin, one.xMin), Mathf.Min(r.yMin, one.yMin), Mathf.Max(r.xMax, one.xMax), Mathf.Max(r.yMax, one.yMax)) : one;
			any = true;
		}
		if (!any)
		{
			r = new Rect(-0.05f, -0.015f, 0.1f, 0.03f);
		}
		return Rect.MinMaxRect(r.xMin - pad, r.yMin - pad, r.xMax + pad, r.yMax + pad);
	}

	private static Material OnTopMaterial(int queue, Color color)
	{
		uiShader ??= Shader.Find("UI/Default");
		if (uiShader == null)
		{
			return null;
		}
		Material m = new Material(uiShader) { renderQueue = queue, color = color };
		m.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
		return m;
	}

	// a text drawn over everything (TextMeshPro reads unity_GUIZTestMode)
	private static void OnTop(TextMeshPro t, int queue)
	{
		Material tm = t.fontMaterial;
		tm.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
		tm.renderQueue = queue;
	}

	private static void SetLayer(Transform t, int layer)
	{
		t.gameObject.layer = layer;
		for (int i = 0; i < t.childCount; i++)
		{
			SetLayer(t.GetChild(i), layer);
		}
	}

	// ---- the cloud behind a note ----

	// the tool wheel's cloud effect, from the player's toolbox
	private static GameObject WheelCloud()
	{
		try
		{
			Toolbox box = Game.LocalPlayer?.Toolbox;
			GameObject fx = box != null ? box._selectingToolVFXPrefab : null;
			if (fx == null)
			{
				foreach (Toolbox b in Resources.FindObjectsOfTypeAll<Toolbox>())
				{
					if (b != null && b._selectingToolVFXPrefab != null)
					{
						fx = b._selectingToolVFXPrefab;
						break;
					}
				}
			}
			return fx;
		}
		catch (Exception ex)
		{
			Warn("tool wheel cloud", ex);
			return null;
		}
	}

	// a cloud behind the texts (the parent's origin, facing away from you: +z is further), covering them; the old
	// one replaced
	private static CloudBack CoverTexts(CloudBack old, Transform parent, int queue, params TextMeshPro[] texts)
	{
		if (old?.T != null && !old.T.WasCollected)
		{
			Object.Destroy(old.T.gameObject);
		}
		Rect box = TextBox(0.012f, texts);
		CloudBack c = MakeCloud(parent, new Vector3(box.center.x, box.center.y, 0.01f), new Vector2(box.width * 1.15f, box.height * 1.3f), queue, true, UiPass.Layer);
		if (c != null)
		{
			return c;
		}
		c = new CloudBack { Alpha = 1f };
		// our own until the game's can be found
		GameObject f = new GameObject("Cloud");
		f.layer = UiPass.Layer;
		c.T = f.transform;
		c.T.SetParent(parent, false);
		c.T.localPosition = new Vector3(box.center.x, box.center.y, 0.003f);
		c.T.localScale = new Vector3(box.width * 1.25f / 2.56f, box.height * 1.6f / 2.56f, 1f);
		SpriteRenderer sr = f.AddComponent<SpriteRenderer>();
		sr.sprite = Shapes.Cloud;
		c.Flat = OnTopMaterial(queue, new Color(0.6f, 0.45f, 1f, 0.85f));
		if (c.Flat != null)
		{
			sr.sharedMaterial = c.Flat;
		}
		return c;
	}

	private static readonly string[] BrightNames = { "flash", "glow", "spark", "star", "shine", "flare", "light", "burst", "glitter", "twinkle" };

	// a bright part of the effect: named so, or drawn additive (its colour added on, as flashes and glows are)
	private static bool Bright(ParticleSystem ps, out string why)
	{
		string n = ps.name.ToLowerInvariant();
		foreach (string b in BrightNames)
		{
			if (n.Contains(b))
			{
				why = "named " + b;
				return true;
			}
		}
		ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
		Material m = r != null ? r.sharedMaterial : null;
		if (m != null)
		{
			string sh = m.shader != null ? m.shader.name : "";
			if (sh.ToLowerInvariant().Contains("add"))
			{
				why = "shader " + sh;
				return true;
			}
			if (m.HasProperty("_DstBlend") && (int)m.GetFloat("_DstBlend") == (int)BlendMode.One)
			{
				why = "additive blend (" + sh + ")";
				return true;
			}
		}
		why = null;
		return false;
	}

	// the effect's width and height (in the parent's space) after a second of play
	private static Vector2? cloudNatural;

	// the tool wheel's cloud (its puffs only), at `at` in parent, grown to cover `cover` (its local size); onTop: over
	// everything; null when the game's effect can't be found
	private static CloudBack MakeCloud(Transform parent, Vector3 at, Vector2 cover, int queue, bool onTop, int layer, float ring = 0f)
	{
		GameObject fx = WheelCloud();
		if (fx == null)
		{
			return null;
		}
		CloudBack c = new CloudBack { Alpha = 1f };
		GameObject g = Object.Instantiate(fx);
		g.name = "VR_NoteCloud";
		c.T = g.transform;
		c.T.position = Vector3.zero;
		c.T.rotation = Quaternion.identity;
		c.T.localScale = Vector3.one;
		SetLayer(c.T, layer);
		// any animator on it would play the effect's own end, and lights flash: the particles only
		foreach (Animator a in g.GetComponentsInChildren<Animator>(true))
		{
			a.enabled = false;
		}
		foreach (Light l in g.GetComponentsInChildren<Light>(true))
		{
			l.enabled = false;
		}
		// the cloud's own puffs only: the bright parts (flashes, sparkles, glows) left out
		List<ParticleSystem> kept = new List<ParticleSystem>();
		List<string> parts = new List<string>();
		foreach (ParticleSystem ps in g.GetComponentsInChildren<ParticleSystem>(true))
		{
			bool bright = Bright(ps, out string why);
			parts.Add(ps.name + (bright ? " (left out: " + why + ")" : ""));
			if (bright)
			{
				ps.gameObject.SetActive(false);
				continue;
			}
			kept.Add(ps);
		}
		if (kept.Count == 0)
		{
			// all of it looked bright: keep it all rather than nothing
			foreach (ParticleSystem ps in g.GetComponentsInChildren<ParticleSystem>(true))
			{
				ps.gameObject.SetActive(true);
				kept.Add(ps);
			}
			parts.Add("all kept");
		}
		c.Particles = kept.ToArray();
		if (!cloudLogged)
		{
			Plugin.L.LogInfo("Backpack: the tool wheel cloud's parts: " + string.Join(", ", parts));
		}
		foreach (ParticleSystem ps in c.Particles)
		{
			ParticleSystem.MainModule main = ps.main;
			main.scalingMode = ParticleSystemScalingMode.Hierarchy;
			main.simulationSpace = ParticleSystemSimulationSpace.Local;
			main.loop = true;
			ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
			if (r != null)
			{
				Material[] ms = r.materials;
				foreach (Material m in ms)
				{
					if (m != null)
					{
						m.renderQueue = queue;
						if (onTop)
						{
							m.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
							m.SetFloat("_ZTest", (float)CompareFunction.Always);
						}
					}
				}
			}
		}
		if (ring > 0f)
		{
			// bound to a ring: its puffs circle it, none drifting off
			c.T.SetParent(parent, false);
			c.T.localPosition = at;
			c.T.localRotation = Quaternion.identity;
			c.T.localScale = Vector3.one;
			BindToRing(c, ring);
			foreach (ParticleSystem ps in c.Particles)
			{
				ps.Play(true);
			}
			RingTick(c);
			return c;
		}
		// its size once settled (measured once, on its own at scale 1), then grown (never shrunk) to cover
		if (cloudNatural == null)
		{
			cloudNatural = CloudSize(c, c.T);
		}
		Vector2 natural = cloudNatural.Value;
		float grow = Mathf.Max(1f, Mathf.Max(cover.x / Mathf.Max(1e-3f, natural.x), cover.y / Mathf.Max(1e-3f, natural.y)));
		c.T.SetParent(parent, false);
		c.T.localPosition = at;
		c.T.localRotation = Quaternion.identity;
		c.T.localScale = new Vector3(grow, grow, grow);
		foreach (ParticleSystem ps in c.Particles)
		{
			ps.Play(true);
		}
		if (!cloudLogged)
		{
			cloudLogged = true;
			Plugin.L.LogInfo("Backpack: note cloud from the tool wheel's effect " + fx.name + ": " + c.Particles.Length + " particle systems, "
				+ natural.ToString("F3") + " m, grown x" + grow.ToString("F2") + " to cover " + cover.ToString("F3") + " m");
		}
		return c;
	}

	// a cloud bound to a ring around its middle (its parent's plane), for a slot of item size `size`: the game strips the
	// particle modules' setters (shape, velocity), so its puffs are put on the ring by hand each frame (RingTick). Its
	// look follows [UI] BackpackCloudRadius / Band / Puff / Count / Speed live: a new puff (still near the middle) gets
	// a random place on the ring and a distance from the middle within the band, which also sets its speed round (each
	// its own); each keeps its size all its life.
	private static void BindToRing(CloudBack c, float size)
	{
		c.Ring = size;
		foreach (ParticleSystem ps in c.Particles)
		{
			ps.transform.localPosition = Vector3.zero;
			ps.transform.localRotation = Quaternion.identity;
			ps.transform.localScale = Vector3.one;
			ParticleSystem.MainModule main = ps.main;
			main.startSizeMultiplier = size * Plugin.BackpackCloudPuff.Value;
			main.startSpeedMultiplier = 0f;
		}
		c.Count = -1;
		c.Grow = GrowthOf(c.Particles.Length > 0 ? c.Particles[0] : null);
	}

	// Placing the puffs straight in the particle buffer's memory (PlaceRaw), not through the interop's getters and
	// setters (about 8 trips into the game per puff): Unity 6's Particle is 132 bytes, position at 0x0, velocity at
	// 0xC, start size at 0x54, remaining life at 0x6C, start life at 0x70 (.decomp DiffableCs ParticleSystem.cs).
	// Checked once against the setters (RawOk); if the layout differs (a game update), the old way is used.
	private const int ParticleBytes = 0x84;
	private static int rawState;

	private static unsafe bool RawOk()
	{
		if (rawState != 0)
		{
			return rawState > 0;
		}
		rawState = -1;
		try
		{
			int size = System.Runtime.InteropServices.Marshal.SizeOf<ParticleSystem.Particle>();
			var buf = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ParticleSystem.Particle>(2);
			ParticleSystem.Particle q = new ParticleSystem.Particle();
			q.position = new Vector3(1.5f, 2.5f, 3.5f);
			q.velocity = new Vector3(4.5f, 5.5f, 6.5f);
			q.startSize = 0.75f;
			q.startLifetime = 9.5f;
			q.remainingLifetime = 8.5f;
			buf[1] = q;
			float* f = (float*)((byte*)RawStart(buf) + ParticleBytes);
			bool ok = size == ParticleBytes && f[0] == 1.5f && f[1] == 2.5f && f[2] == 3.5f && f[3] == 4.5f && f[5] == 6.5f
				&& f[0x54 / 4] == 0.75f && f[0x6C / 4] == 8.5f && f[0x70 / 4] == 9.5f;
			rawState = ok ? 1 : -1;
			Plugin.L.LogInfo("Backpack: cloud puffs placed " + (ok ? "in the particle memory (layout checked)" : "through the interop (the particle layout isn't the expected one: " + size + " bytes)"));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Backpack: cloud puffs placed through the interop (the layout check failed: " + ex.Message + ")");
		}
		return rawState > 0;
	}

	// the first element of an IL2CPP array: after its header (class, monitor, bounds, length)
	private static IntPtr RawStart(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ParticleSystem.Particle> a)
	{
		return a.Pointer + 4 * IntPtr.Size;
	}

	// the effect's own growing over a puff's life (its size over lifetime, which can't be read or switched off here),
	// sampled once through GetCurrentSize: GrowSteps + 1 values over the age 0..1
	private const int GrowSteps = 32;

	private static float[] GrowthOf(ParticleSystem ps)
	{
		if (ps == null)
		{
			return null;
		}
		try
		{
			float[] g = new float[GrowSteps + 1];
			ParticleSystem.Particle q = new ParticleSystem.Particle();
			q.startSize = 1f;
			q.startLifetime = 1f;
			for (int k = 0; k <= GrowSteps; k++)
			{
				q.remainingLifetime = Mathf.Max(1e-4f, 1f - (float)k / GrowSteps);
				g[k] = Mathf.Max(1e-3f, q.GetCurrentSize(ps));
			}
			return g;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Backpack: the cloud's growing couldn't be read: " + ex.Message);
			return null;
		}
	}

	// all plain .NET maths here (MathF, System.Random): Unity's Mathf and Random are calls into the game under IL2CPP
	private static readonly System.Random ringRandom = new System.Random();

	private static unsafe void PlaceRaw(CloudBack c, int n, float r, float band, float want, float speed, float dt)
	{
		byte* b = (byte*)RawStart(ringBuf);
		float[] grow = c.Grow;
		const float Tau = MathF.PI * 2f;
		for (int i = 0; i < n; i++, b += ParticleBytes)
		{
			float* p = (float*)b;
			float f = MathF.Sqrt(p[0] * p[0] + p[1] * p[1]) / r;
			float a;
			if (f < 1f - band - 0.02f || f > 1f + band + 0.02f)
			{
				a = f < 0.5f ? (float)ringRandom.NextDouble() * Tau : MathF.Atan2(p[1], p[0]);
				f = 1f + ((float)ringRandom.NextDouble() * 2f - 1f) * band;
			}
			else
			{
				a = MathF.Atan2(p[1], p[0]);
			}
			float own = band > 1e-4f ? 1f + 0.4f * (f - 1f) / band : 1f;
			a += speed * own * dt;
			float rf = r * f;
			p[0] = MathF.Cos(a) * rf;
			p[1] = MathF.Sin(a) * rf;
			p[2] = 0f;
			p[3] = 0f;
			p[4] = 0f;
			p[5] = 0f;
			// its size now: the start size divided by the effect's growing at its age
			float left = *(float*)(b + 0x6C);
			float all = *(float*)(b + 0x70);
			float age = all > 1e-5f ? Math.Clamp(1f - left / all, 0f, 1f) * GrowSteps : 0f;
			int k = Math.Min((int)age, GrowSteps - 1);
			float g = grow[k] + (grow[k + 1] - grow[k]) * (age - k);
			float s = Math.Clamp(want / g, want * 0.1f, want * 3f);
			float* size = (float*)(b + 0x54);
			size[0] = s;
			size[1] = s;
			size[2] = s;
		}
	}

	private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ParticleSystem.Particle> ringBuf;

	private static void RingTick(CloudBack c)
	{
		if (c?.Particles == null || c.Ring <= 0f || c.T == null || c.T.WasCollected)
		{
			return;
		}
		// placed every BackpackCloudEvery frames, with the time owed since
		c.Owed += Time.unscaledDeltaTime;
		int every = Mathf.Clamp(Mathf.RoundToInt(Plugin.BackpackCloudEvery.Value), 1, 4);
		if (++c.Frames < every)
		{
			return;
		}
		c.Frames = 0;
		float dt = c.Owed;
		c.Owed = 0f;
		// the puffs' own life (coming, fading, going) slowed: their circling is ours and keeps its speed
		float life = Mathf.Clamp(Plugin.BackpackCloudLife.Value, 0.05f, 2f);
		float r = c.Ring * Mathf.Max(0.01f, Plugin.BackpackCloudRadius.Value);
		float band = Mathf.Clamp(Plugin.BackpackCloudBand.Value, 0f, 0.45f);
		float want = c.Ring * Mathf.Max(0.005f, Plugin.BackpackCloudPuff.Value);
		float speed = Plugin.BackpackCloudSpeed.Value;
		int count = Mathf.Clamp(Mathf.RoundToInt(Plugin.BackpackCloudCount.Value), 1, 200);
		if (ringBuf == null || ringBuf.Length < count)
		{
			ringBuf = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ParticleSystem.Particle>(Mathf.Max(64, count));
		}
		foreach (ParticleSystem ps in c.Particles)
		{
			if (ps == null || ps.WasCollected)
			{
				continue;
			}
			if (c.Life != life)
			{
				ParticleSystem.MainModule main = ps.main;
				main.simulationSpeed = life;
			}
			if (c.Count != count)
			{
				ParticleSystem.MainModule main = ps.main;
				main.maxParticles = count;
				ParticleSystem.EmissionModule em = ps.emission;
				em.rateOverTime = new ParticleSystem.MinMaxCurve(count * 0.7f);
			}
			int n = ps.GetParticles(ringBuf);
			if (RawOk() && c.Grow != null)
			{
				PlaceRaw(c, n, r, band, want, speed, dt);
				ps.SetParticles(ringBuf, n);
				continue;
			}
			for (int i = 0; i < n; i++)
			{
				ParticleSystem.Particle q = ringBuf[i];
				Vector3 pos = q.position;
				float f = new Vector2(pos.x, pos.y).magnitude / r;
				float a;
				if (f < 1f - band - 0.02f || f > 1f + band + 0.02f)
				{
					// new (born in the middle), or left out by a change of the ring
					a = f < 0.5f ? UnityEngine.Random.Range(0f, Mathf.PI * 2f) : Mathf.Atan2(pos.y, pos.x);
					f = 1f + UnityEngine.Random.Range(-band, band);
				}
				else
				{
					a = Mathf.Atan2(pos.y, pos.x);
				}
				// 0.6 to 1.4 times the speed, by its place in the band
				float own = band > 1e-4f ? 1f + 0.4f * (f - 1f) / band : 1f;
				a += speed * own * dt;
				q.position = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (r * f);
				q.velocity = Vector3.zero;
				// the effect's own growing (its size over lifetime can't be switched off here) undone
				q.startSize = want;
				float grown = q.GetCurrentSize(ps) / want;
				q.startSize = grown > 1e-3f ? Mathf.Clamp(want / grown, want * 0.1f, want * 3f) : want;
				ringBuf[i] = q;
			}
			ps.SetParticles(ringBuf, n);
		}
		c.Count = count;
		c.Life = life;
	}

	private static Vector2 CloudSize(CloudBack c, Transform parent)
	{
		Bounds? all = null;
		foreach (ParticleSystem ps in c.Particles)
		{
			ps.Simulate(1f, false, true);
			ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
			if (r == null || ps.particleCount == 0)
			{
				continue;
			}
			Bounds b = r.bounds;
			if (all == null)
			{
				all = b;
			}
			else
			{
				Bounds a = all.Value;
				a.Encapsulate(b);
				all = a;
			}
		}
		if (all == null)
		{
			return new Vector2(0.1f, 0.1f);
		}
		Vector3 size = parent.InverseTransformVector(all.Value.size);
		return new Vector2(Mathf.Abs(size.x), Mathf.Abs(size.y));
	}

	// fading out: the particles stop coming (those there fade on their own), the flat one fades
	private static void FadeCloud(CloudBack c, float a)
	{
		if (c == null || c.T == null || c.T.WasCollected)
		{
			return;
		}
		if (c.Particles != null)
		{
			if (a < 1f && c.Alpha >= 1f)
			{
				foreach (ParticleSystem ps in c.Particles)
				{
					ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
				}
			}
		}
		else if (c.Flat != null)
		{
			Color k = c.Flat.color;
			k.a = 0.85f * a;
			c.Flat.color = k;
		}
		c.Alpha = a;
	}

	// ---- the item card ----

	// one rounded part of a card, of that size and colour, its middle at "at"
	private static void CardPart(Transform parent, string name, Vector2 size, Vector3 at, Color color, int queue)
	{
		GameObject g = new GameObject(name);
		g.layer = UiPass.Layer;
		g.transform.SetParent(parent, false);
		g.transform.localPosition = at;
		SpriteRenderer r = g.AddComponent<SpriteRenderer>();
		r.sprite = Shapes.RoundRect;
		r.drawMode = SpriteDrawMode.Sliced;
		r.size = size;
		Material m = OnTopMaterial(queue, Color.white);
		if (m != null)
		{
			r.sharedMaterial = m;
		}
		r.color = color;
	}
}
