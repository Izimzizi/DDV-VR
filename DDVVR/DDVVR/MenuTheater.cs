using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

// Title screen room: before the game world is loaded (intros, title / start menu, loading) the player stands in
// a quiet room far above the map, in front of a big fixed screen that shows the game's menus. The VR screen
// quad (UIPanel) is placed on the frame here; the room is a night-sky dome with sharp stars (small quads, not
// texture pixels) and the game's own constellation pictures (ConstellationAtlas, loaded with the render pipeline
// from the start), a floor and a glow behind the screen.
// Everything uses the plain UI shader (unlit), and the game's render effects are skipped for the eyes here
// (UIPanel.IsUICam), so no fog / sky / weather of the game's scene reaches the room.
internal static class MenuTheater
{
	private static readonly Vector3 Origin = new Vector3(0f, 5000f, 0f);

	private const float FloorBelowEyes = 1.55f;

	private static GameObject root;

	private static Transform backing;

	private static Transform glow;

	private static bool active;

	private static bool built;

	private static bool failed;

	public static bool Active => active;

	public static Vector3 EyePos => Origin;

	public static float ScreenWidth => Mathf.Clamp(Plugin.TheaterScreenWidth.Value, 0.5f, 20f);

	public static Vector3 ScreenPos => Origin + Vector3.forward * Mathf.Clamp(Plugin.TheaterScreenDistance.Value, 0.5f, 20f) + Vector3.up * 0.05f;

	public static Quaternion ScreenRot => Quaternion.identity;

	// Called by Game.Tick with the room wanted or not (title screen / before the world).
	public static void Set(bool on)
	{
		on = on && !failed && VRRig.Ready;
		if (on && !built)
		{
			Build();
			on = !failed;
		}
		if (on == active)
		{
			return;
		}
		active = on;
		if (root != null)
		{
			root.SetActive(on);
		}
		Plugin.L.LogInfo(on ? "Title screen room: on (big screen in front of you)" : "Title screen room: off");
		VRRig.I?.RequestRecenter();
		if (!on)
		{
			EyeCameras.FollowGameCamera(full: false);
		}
	}

	public static bool IsEye(Camera cam)
	{
		if (!active || cam == null)
		{
			return false;
		}
		VRRig i = VRRig.I;
		if (i == null)
		{
			return false;
		}
		return (i.LeftEye != null && cam.Pointer == i.LeftEye.Pointer) || (i.RightEye != null && cam.Pointer == i.RightEye.Pointer);
	}

	// Eyes in the room: plain dark background, nothing of the game's far scene, no post-processing.
	public static void ApplyEyes(VRRig rig)
	{
		if (!active || rig == null)
		{
			return;
		}
		Camera[] eyes = new Camera[2] { rig.LeftEye, rig.RightEye };
		foreach (Camera camera in eyes)
		{
			if (camera == null)
			{
				continue;
			}
			if (camera.clearFlags != CameraClearFlags.SolidColor)
			{
				camera.clearFlags = CameraClearFlags.SolidColor;
			}
			camera.backgroundColor = new Color(0.02f, 0.02f, 0.05f, 1f);
			if (camera.farClipPlane != 200f)
			{
				camera.farClipPlane = 200f;
			}
			try
			{
				var data = Util.UData(camera);
				if (data.renderPostProcessing)
				{
					data.renderPostProcessing = false;
				}
			}
			catch
			{
			}
		}
	}

	// Frame and glow sized to the screen (its height follows the texture's aspect).
	public static void FitScreen(float w, float h)
	{
		if (backing == null)
		{
			return;
		}
		Vector3 pos = ScreenPos;
		backing.SetPositionAndRotation(pos + Vector3.forward * 0.02f, ScreenRot);
		backing.localScale = new Vector3(w + 0.1f, h + 0.1f, 1f);
		glow.SetPositionAndRotation(pos + Vector3.forward * 0.05f, ScreenRot);
		glow.localScale = new Vector3(w * 1.9f, h * 2.2f, 1f);
	}

	private static void Build()
	{
		built = true;
		try
		{
			root = new GameObject("VR_TitleRoom");
			Object.DontDestroyOnLoad(root);
			root.transform.position = Origin;
			Part(PrimitiveType.Sphere, "Dome", SkyTexture(), 2600, Origin, Quaternion.identity, new Vector3(80f, 80f, 80f));
			MeshPart("Stars", StarMesh(), StarTexture(), 2601);
			Constellations(2602);
			Part(PrimitiveType.Quad, "Floor", FloorTexture(), 2603, Origin + Vector3.down * FloorBelowEyes + Vector3.forward * 1.5f, Quaternion.Euler(90f, 0f, 0f), new Vector3(24f, 24f, 1f));
			glow = Part(PrimitiveType.Quad, "Glow", GlowTexture(), 2604, ScreenPos, ScreenRot, Vector3.one).transform;
			backing = Part(PrimitiveType.Quad, "Frame", Solid(new Color(0.01f, 0.01f, 0.02f, 1f)), 2605, ScreenPos, ScreenRot, Vector3.one).transform;
			FitScreen(ScreenWidth, ScreenWidth * 9f / 16f);
			root.SetActive(false);
		}
		catch (System.Exception ex)
		{
			failed = true;
			Plugin.L.LogWarning("Title screen room could not be built: " + ex.Message);
			if (root != null)
			{
				Object.Destroy(root);
				root = null;
			}
		}
	}

	private static Material UnlitMaterial(Texture tex, int queue)
	{
		Material material = new Material(Canvas.GetDefaultCanvasMaterial());
		material.mainTexture = tex;
		material.renderQueue = queue;
		material.SetInt("unity_GUIZTestMode", 4);
		return material;
	}

	private static GameObject MeshPart(string name, Mesh mesh, Texture tex, int queue)
	{
		GameObject go = new GameObject("VR_TitleRoom_" + name);
		go.layer = 0;
		go.transform.SetParent(root.transform, worldPositionStays: false);
		go.transform.SetPositionAndRotation(Origin, Quaternion.identity);
		go.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer meshRenderer = go.AddComponent<MeshRenderer>();
		meshRenderer.sharedMaterial = UnlitMaterial(tex, queue);
		meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
		meshRenderer.receiveShadows = false;
		return go;
	}

	// Adds a quad facing the middle of the room, centred at dir * dist.
	private static void AddQuad(List<Vector3> v, List<Vector2> uv, List<Color> c, List<int> t, Vector3 dir, float dist, float w, float h, float roll, Color col, Vector2 uvMin, Vector2 uvMax)
	{
		Quaternion q = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(0f, 0f, roll);
		Vector3 centre = dir * dist;
		Vector3 right = q * Vector3.right * (w * 0.5f);
		Vector3 up = q * Vector3.up * (h * 0.5f);
		int n = v.Count;
		v.Add(centre - right - up);
		v.Add(centre - right + up);
		v.Add(centre + right + up);
		v.Add(centre + right - up);
		uv.Add(new Vector2(uvMin.x, uvMin.y));
		uv.Add(new Vector2(uvMin.x, uvMax.y));
		uv.Add(new Vector2(uvMax.x, uvMax.y));
		uv.Add(new Vector2(uvMax.x, uvMin.y));
		for (int i = 0; i < 4; i++)
		{
			c.Add(col);
		}
		t.Add(n);
		t.Add(n + 1);
		t.Add(n + 2);
		t.Add(n);
		t.Add(n + 2);
		t.Add(n + 3);
	}

	private static Mesh ToMesh(string name, List<Vector3> v, List<Vector2> uv, List<Color> c, List<int> t)
	{
		Mesh mesh = new Mesh();
		mesh.name = name;
		mesh.indexFormat = (v.Count > 65000) ? IndexFormat.UInt32 : IndexFormat.UInt16;
		mesh.vertices = v.ToArray();
		mesh.uv = uv.ToArray();
		mesh.colors = c.ToArray();
		mesh.triangles = t.ToArray();
		mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100f);
		return mesh;
	}

	private static Vector3 SkyDir(float azimuth, float elevation)
	{
		return Quaternion.Euler(0f - elevation, azimuth, 0f) * Vector3.forward;
	}

	// Stars: small soft dots spread evenly over the sky above the horizon, a few bright ones, slight tints.
	private static Mesh StarMesh()
	{
		List<Vector3> v = new List<Vector3>();
		List<Vector2> uv = new List<Vector2>();
		List<Color> c = new List<Color>();
		List<int> t = new List<int>();
		System.Random random = new System.Random(11);
		for (int i = 0; i < 2200; i++)
		{
			float y = Mathf.Lerp(0.035f, 1f, (float)random.NextDouble());
			float az = (float)random.NextDouble() * 360f;
			float el = Mathf.Asin(y) * Mathf.Rad2Deg;
			float b = Mathf.Pow((float)random.NextDouble(), 3f);
			float size = Mathf.Lerp(0.07f, 0.32f, b);
			float tint = (float)random.NextDouble();
			Color col = (tint < 0.15f) ? new Color(1f, 0.85f, 0.7f) : ((tint < 0.5f) ? new Color(0.8f, 0.87f, 1f) : Color.white);
			col.a = Mathf.Lerp(0.45f, 1f, b) * Mathf.Clamp01(el / 6f);
			AddQuad(v, uv, c, t, SkyDir(az, el), 37f, size, size, 0f, col, Vector2.zero, Vector2.one);
		}
		return ToMesh("VR_TitleRoom_Stars", v, uv, c, t);
	}

	private static Texture2D StarTexture()
	{
		const int S = 64;
		Texture2D texture2D = NewTex(S, S);
		Color[] array = new Color[S * S];
		for (int y = 0; y < S; y++)
		{
			for (int x = 0; x < S; x++)
			{
				float dx = (x + 0.5f) / S * 2f - 1f;
				float dy = (y + 0.5f) / S * 2f - 1f;
				float d = Mathf.Sqrt(dx * dx + dy * dy);
				float core = Mathf.Clamp01(1f - d * 3.2f);
				float halo = Mathf.Pow(Mathf.Clamp01(1f - d), 3f) * 0.5f;
				array[y * S + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(core + halo));
			}
		}
		texture2D.SetPixels(array);
		texture2D.Apply();
		return texture2D;
	}

	// The game's constellation pictures. ConstellationAtlas holds them in a 4 x 4 grid of cells with one picture in
	// each colour channel of a cell (Constellation.atlasIndex). The texture can't be read directly, so it is copied
	// through a render texture, and each non-empty picture becomes a white glow in its own cell of a new texture.
	private static void Constellations(int queue)
	{
		Texture atlas = null;
		try
		{
			foreach (Texture2D item in Resources.FindObjectsOfTypeAll<Texture2D>())
			{
				if (item != null && item.name == "ConstellationAtlas")
				{
					atlas = item;
					break;
				}
			}
		}
		catch
		{
		}
		if (atlas == null)
		{
			Plugin.L.LogInfo("Title screen room: the game's constellation pictures are not loaded - stars only");
			return;
		}
		const int Cells = 4;
		const int Src = 1024;
		const int Cell = Src / Cells;
		const int Out = 128;
		const int K = Cell / Out;
		RenderTexture renderTexture = RenderTexture.GetTemporary(Src, Src, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
		RenderTexture active = RenderTexture.active;
		Graphics.Blit(atlas, renderTexture);
		RenderTexture.active = renderTexture;
		Texture2D read = new Texture2D(Src, Src, TextureFormat.RGBA32, mipChain: false);
		read.ReadPixels(new Rect(0f, 0f, Src, Src), 0, 0, recalculateMipMaps: false);
		read.Apply();
		RenderTexture.active = active;
		RenderTexture.ReleaseTemporary(renderTexture);
		Color[] px = read.GetPixels();
		Object.Destroy(read);
		List<int> pics = new List<int>();
		for (int cy = Cells - 1; cy >= 0; cy--)
		{
			for (int cx = 0; cx < Cells; cx++)
			{
				for (int ch = 0; ch < 4; ch++)
				{
					int lit = 0;
					for (int y = cy * Cell; y < (cy + 1) * Cell; y += 4)
					{
						for (int x = cx * Cell; x < (cx + 1) * Cell; x += 4)
						{
							if (px[y * Src + x][ch] > 0.3f)
							{
								lit++;
							}
						}
					}
					if (lit > 60)
					{
						pics.Add(cx | (cy << 4) | (ch << 8));
					}
				}
			}
		}
		if (pics.Count == 0)
		{
			Plugin.L.LogInfo("Title screen room: no constellation pictures in the atlas - stars only");
			return;
		}
		int grid = Mathf.CeilToInt(Mathf.Sqrt(pics.Count));
		Texture2D texture2D = NewTex(grid * Out, grid * Out);
		Color[] dst = new Color[grid * Out * grid * Out];
		for (int i = 0; i < pics.Count; i++)
		{
			int cx = pics[i] & 15;
			int cy = (pics[i] >> 4) & 15;
			int ch = pics[i] >> 8;
			int gx = i % grid;
			int gy = i / grid;
			for (int y = 0; y < Out; y++)
			{
				for (int x = 0; x < Out; x++)
				{
					float a = 0f;
					for (int sy = 0; sy < K; sy++)
					{
						for (int sx = 0; sx < K; sx++)
						{
							a += px[(cy * Cell + y * K + sy) * Src + cx * Cell + x * K + sx][ch];
						}
					}
					dst[(gy * Out + y) * grid * Out + gx * Out + x] = new Color(1f, 1f, 1f, a / (K * K));
				}
			}
		}
		texture2D.SetPixels(dst);
		texture2D.Apply();
		// spots in the sky: around and above the screen, none right behind it
		float[] spots = new float[28]
		{
			-30f, 42f, 28f, 40f, 0f, 62f, -62f, 22f, 62f, 24f, -95f, 40f, 95f, 38f,
			-130f, 20f, 130f, 22f, -160f, 45f, 160f, 48f, 180f, 18f, -50f, 70f, 60f, 68f
		};
		List<Vector3> v = new List<Vector3>();
		List<Vector2> uv = new List<Vector2>();
		List<Color> c = new List<Color>();
		List<int> t = new List<int>();
		System.Random random = new System.Random(5);
		int count = Mathf.Min(pics.Count, spots.Length / 2);
		float cellUv = 1f / grid;
		for (int j = 0; j < count; j++)
		{
			int gx = j % grid;
			int gy = j / grid;
			float size = 5.5f + (float)random.NextDouble() * 2f;
			AddQuad(v, uv, c, t, SkyDir(spots[j * 2], spots[j * 2 + 1]), 36f, size, size, (float)(random.NextDouble() * 16.0 - 8.0), new Color(0.62f, 0.72f, 1f, 0.42f), new Vector2(gx * cellUv, gy * cellUv), new Vector2((gx + 1) * cellUv, (gy + 1) * cellUv));
		}
		MeshPart("Constellations", ToMesh("VR_TitleRoom_Constellations", v, uv, c, t), texture2D, queue);
		Plugin.L.LogInfo("Title screen room: " + count + " of the game's " + pics.Count + " constellation pictures in the sky");
	}

	private static GameObject Part(PrimitiveType type, string name, Texture2D tex, int queue, Vector3 pos, Quaternion rot, Vector3 scale)
	{
		GameObject go = GameObject.CreatePrimitive(type);
		Collider collider = go.GetComponent<Collider>();
		if (collider != null)
		{
			Object.Destroy(collider);
		}
		go.name = "VR_TitleRoom_" + name;
		go.layer = 0;
		go.transform.SetParent(root.transform, worldPositionStays: false);
		go.transform.SetPositionAndRotation(pos, rot);
		go.transform.localScale = scale;
		Material material = UnlitMaterial(tex, queue);
		MeshRenderer component = go.GetComponent<MeshRenderer>();
		component.sharedMaterial = material;
		component.shadowCastingMode = ShadowCastingMode.Off;
		component.receiveShadows = false;
		return go;
	}

	private static Texture2D NewTex(int w, int h)
	{
		Texture2D texture2D = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true);
		texture2D.wrapMode = TextureWrapMode.Clamp;
		texture2D.filterMode = FilterMode.Bilinear;
		texture2D.hideFlags = HideFlags.DontSave;
		return texture2D;
	}

	private static Texture2D Solid(Color c)
	{
		Texture2D texture2D = NewTex(4, 4);
		Color[] array = new Color[16];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = c;
		}
		texture2D.SetPixels(array);
		texture2D.Apply();
		return texture2D;
	}

	// Night sky: deep blue at the top, violet glow at the horizon, dark below (a smooth gradient; stars are geometry).
	private static Texture2D SkyTexture()
	{
		const int H = 512;
		Texture2D texture2D = NewTex(4, H);
		Color top = new Color(0.03f, 0.04f, 0.13f, 1f);
		Color horizon = new Color(0.2f, 0.11f, 0.3f, 1f);
		Color below = new Color(0.03f, 0.02f, 0.06f, 1f);
		Color[] array = new Color[4 * H];
		for (int y = 0; y < H; y++)
		{
			float v = (float)y / (H - 1);
			Color c = (v >= 0.5f) ? Color.Lerp(horizon, top, Mathf.Pow((v - 0.5f) * 2f, 0.6f)) : Color.Lerp(below, horizon, Mathf.Pow(v * 2f, 3f));
			for (int x = 0; x < 4; x++)
			{
				array[y * 4 + x] = c;
			}
		}
		texture2D.SetPixels(array);
		texture2D.Apply();
		return texture2D;
	}

	// Floor: soft violet light pool in the middle, fading out into the dark.
	private static Texture2D FloorTexture()
	{
		const int S = 256;
		Texture2D texture2D = NewTex(S, S);
		Color[] array = new Color[S * S];
		for (int y = 0; y < S; y++)
		{
			for (int x = 0; x < S; x++)
			{
				float dx = (x + 0.5f) / S * 2f - 1f;
				float dy = (y + 0.5f) / S * 2f - 1f;
				float d = Mathf.Sqrt(dx * dx + dy * dy);
				float a = Mathf.Clamp01(1f - d);
				Color c = Color.Lerp(new Color(0.05f, 0.04f, 0.09f), new Color(0.2f, 0.15f, 0.3f), a * a);
				c.a = Mathf.SmoothStep(0f, 1f, a * 1.4f);
				array[y * S + x] = c;
			}
		}
		texture2D.SetPixels(array);
		texture2D.Apply();
		return texture2D;
	}

	// Soft glow round the screen.
	private static Texture2D GlowTexture()
	{
		const int S = 128;
		Texture2D texture2D = NewTex(S, S);
		Color[] array = new Color[S * S];
		for (int y = 0; y < S; y++)
		{
			for (int x = 0; x < S; x++)
			{
				float dx = (x + 0.5f) / S * 2f - 1f;
				float dy = (y + 0.5f) / S * 2f - 1f;
				float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
				array[y * S + x] = new Color(0.55f, 0.45f, 0.9f, a * a * 0.35f);
			}
		}
		texture2D.SetPixels(array);
		texture2D.Apply();
		return texture2D;
	}
}
