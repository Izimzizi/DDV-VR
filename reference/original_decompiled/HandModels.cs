using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

internal static class HandModels
{
	public static GameObject Left;

	public static GameObject Right;

	private static Transform leftParent;

	private static Transform rightParent;

	private static string builtSig;

	private static readonly Dictionary<string, Mesh> meshCache = new Dictionary<string, Mesh>();

	private static Texture2D handTex;

	private static Texture2D white;

	private static Color handCol;

	private static bool gameLook;

	private static float nextLook;

	public static bool Adjusting;

	public static bool WaitRelease;

	private static float comboSince = -1f;

	private static bool comboFired;

	private static bool grabL;

	private static bool grabR;

	private static bool wantBegin;

	private static bool wantFinish;

	private static Vector3 aLp;

	private static Vector3 aLr;

	private static Vector3 aRp;

	private static Vector3 aRr;

	private static Vector3 relPosL;

	private static Vector3 relPosR;

	private static float aLs;

	private static float aRs;

	private static Quaternion relRotL;

	private static Quaternion relRotR;

	private static string Dir
	{
		get
		{
			try
			{
				return Path.GetDirectoryName(typeof(HandModels).Assembly.Location);
			}
			catch
			{
				return "";
			}
		}
	}

	public static void Create(Transform leftAim, Transform rightAim)
	{
		leftParent = leftAim;
		rightParent = rightAim;
		Rebuild();
	}

	private static string Sig()
	{
		return Plugin.HandModel.Value + "|" + Plugin.CustomHandFile.Value + "|" + Plugin.CustomHandObject.Value + "|" + Plugin.CustomHandTexture.Value + "|" + Plugin.HandColor.Value + "|" + Plugin.FlipHandFaces.Value + "|" + Plugin.HandDoubleSided.Value + "|" + Plugin.CustomHandSize.Value + "|" + Plugin.HandShader.Value;
	}

	private static void Rebuild()
	{
		builtSig = Sig();
		if (Left != null)
		{
			UnityEngine.Object.Destroy(Left);
		}
		if (Right != null)
		{
			UnityEngine.Object.Destroy(Right);
		}
		Left = (Right = null);
		string value = Plugin.HandModel.Value;
		if (!(value == "None") && !(leftParent == null))
		{
			Color c = ParseColor(Plugin.HandColor.Value, new Color(0.86f, 0.67f, 0.55f));
			handTex = LoadTexture((value == "Custom") ? Plugin.CustomHandTexture.Value : "");
			handCol = c;
			Material mat = ((Plugin.HandShader.Value == "Unlit") ? Util.MakeUnlitMaterial(c, 2450) : MakeLitMaterial(c, handTex));
			gameLook = false;
			nextLook = 0f;
			Left = Build(value, mat, right: false);
			Right = Build(value, mat, right: true);
			if (Left != null)
			{
				Left.transform.SetParent(leftParent, worldPositionStays: false);
			}
			if (Right != null)
			{
				Right.transform.SetParent(rightParent, worldPositionStays: false);
			}
			Plugin.L.LogInfo("Hand models: " + value + ((value == "Custom") ? (" (" + Plugin.CustomHandFile.Value + ")") : ""));
		}
	}

	private static void GameLook()
	{
		if (gameLook || Left == null || Time.unscaledTime < nextLook)
		{
			return;
		}
		nextLook = Time.unscaledTime + 2f;
		Transform playerT = Game.PlayerT;
		if (playerT == null)
		{
			return;
		}
		Renderer renderer = null;
		int num = -1;
		foreach (Renderer componentsInChild in playerT.GetComponentsInChildren<Renderer>(includeInactive: true))
		{
			if (!(componentsInChild == null) && !(componentsInChild.sharedMaterial == null) && !(componentsInChild.TryCast<ParticleSystemRenderer>() != null))
			{
				string text = componentsInChild.name.ToLowerInvariant();
				int num2 = ((componentsInChild.TryCast<SkinnedMeshRenderer>() != null) ? 1 : 0);
				if (text.Contains("body") || text.Contains("skin"))
				{
					num2 += 4;
				}
				if (text.Contains("hand") || text.Contains("arm"))
				{
					num2 += 6;
				}
				if (text.Contains("head") || text.Contains("face"))
				{
					num2 += 2;
				}
				if (text.Contains("hair") || text.Contains("acc_") || text.Contains("item") || text.Contains("eye"))
				{
					num2 -= 5;
				}
				if (num2 > num)
				{
					num = num2;
					renderer = componentsInChild;
				}
			}
		}
		if (renderer == null)
		{
			return;
		}
		gameLook = true;
		int layer = renderer.gameObject.layer;
		Material material = null;
		if (Plugin.HandShader.Value == "Game")
		{
			try
			{
				material = new Material(renderer.sharedMaterial);
				if (white == null)
				{
					white = new Texture2D(2, 2);
					Color[] array = new Color[4];
					for (int i = 0; i < 4; i++)
					{
						array[i] = Color.white;
					}
					white.SetPixels(array);
					white.Apply();
					white.hideFlags = HideFlags.DontUnloadUnusedAsset;
				}
				Texture texture = ((handTex != null) ? handTex : white);
				string[] array2 = new string[6] { "_BaseMap", "_MainTex", "_BaseColorMap", "_Albedo", "_AlbedoMap", "_Diffuse" };
				foreach (string name in array2)
				{
					if (material.HasProperty(name))
					{
						material.SetTexture(name, texture);
					}
				}
				try
				{
					material.mainTexture = texture;
				}
				catch
				{
				}
				array2 = new string[4] { "_BaseColor", "_Color", "_Tint", "_MainColor" };
				foreach (string name2 in array2)
				{
					if (material.HasProperty(name2))
					{
						material.SetColor(name2, handCol);
					}
				}
				try
				{
					material.color = handCol;
				}
				catch
				{
				}
			}
			catch (Exception ex)
			{
				material = null;
				Plugin.L.LogWarning("Hands: game material copy failed: " + ex.Message);
			}
		}
		GameObject[] array3 = new GameObject[2] { Left, Right };
		foreach (GameObject gameObject in array3)
		{
			if (gameObject == null)
			{
				continue;
			}
			foreach (Transform componentsInChild2 in gameObject.GetComponentsInChildren<Transform>(includeInactive: true))
			{
				componentsInChild2.gameObject.layer = layer;
			}
			if (!(material != null))
			{
				continue;
			}
			foreach (Renderer componentsInChild3 in gameObject.GetComponentsInChildren<Renderer>(includeInactive: true))
			{
				componentsInChild3.sharedMaterial = material;
			}
		}
		Plugin.L.LogInfo("Hands: layer " + layer + ((material != null) ? (", material copied from " + renderer.name + " (shader " + renderer.sharedMaterial.shader.name + ")") : (", shader " + Plugin.HandShader.Value)));
	}

	public static void Update()
	{
		if (builtSig != Sig())
		{
			Rebuild();
		}
		try
		{
			GameLook();
		}
		catch (Exception ex)
		{
			gameLook = true;
			Plugin.L.LogWarning("Hands: " + ex.Message);
		}
		Vector3 lp = Plugin.Vec(Plugin.LeftHandPosition.Value);
		Vector3 lr = Plugin.Vec(Plugin.LeftHandRotation.Value);
		float ls = Plugin.LeftHandScale.Value;
		Vector3 rp;
		Vector3 rr;
		float rs;
		if (Plugin.MirrorRightFromLeft.Value)
		{
			rp = new Vector3(0f - lp.x, lp.y, lp.z);
			rr = new Vector3(lr.x, 0f - lr.y, 0f - lr.z);
			rs = ls;
		}
		else
		{
			rp = Plugin.Vec(Plugin.RightHandPosition.Value);
			rr = Plugin.Vec(Plugin.RightHandRotation.Value);
			rs = Plugin.RightHandScale.Value;
		}
		AdjustTick(ref lp, ref lr, ref ls, ref rp, ref rr, ref rs);
		bool value = Plugin.SwapHandShape.Value;
		Apply(Left, lp, lr, ls, value);
		Apply(Right, rp, rr, rs, !value);
	}

	private static void AdjustTick(ref Vector3 lp, ref Vector3 lr, ref float ls, ref Vector3 rp, ref Vector3 rr, ref float rs)
	{
		if (WaitRelease && !VRInput.IsPressed(VRControl.MainPrimary) && !VRInput.IsPressed(VRControl.OffSecondary) && !VRInput.IsPressed(VRControl.MainStickClick))
		{
			WaitRelease = false;
		}
		if (!VRInput.IsPressed(VRControl.OffSecondary) || !VRInput.IsPressed(VRControl.MainStickClick))
		{
			comboSince = -1f;
			comboFired = false;
		}
		else if (comboSince < 0f)
		{
			comboSince = Time.unscaledTime;
		}
		else if (!comboFired && Time.unscaledTime - comboSince > 1.5f)
		{
			comboFired = true;
			if (Adjusting)
			{
				wantFinish = true;
			}
			else
			{
				wantBegin = true;
			}
		}
		if (wantBegin && Left != null)
		{
			wantBegin = false;
			Adjusting = true;
			grabL = (grabR = false);
			aLp = lp;
			aLr = lr;
			aLs = ls;
			aRp = rp;
			aRr = rr;
			aRs = rs;
			VRInput.Haptic(mainHand: true, 0.8f, 0.15f);
			VRInput.Haptic(mainHand: false, 0.8f, 0.15f);
			Plugin.L.LogInfo("Hand adjust mode ON: right grip = move the left hand, left grip = move the right hand, sticks up/down = size, B = reset, A = save");
		}
		if (!Adjusting)
		{
			wantBegin = false;
			return;
		}
		if (wantFinish || VRInput.WasPressed(VRControl.MainPrimary))
		{
			wantFinish = false;
			FinishAdjust();
			return;
		}
		if (VRInput.WasPressed(VRControl.MainSecondary))
		{
			aLp = (aRp = Vector3.zero);
			aLr = (aRr = Vector3.zero);
			aLs = (aRs = 1f);
			VRInput.Haptic(mainHand: true, 0.5f, 0.1f);
		}
		float unscaledDeltaTime = Time.unscaledDeltaTime;
		if (Mathf.Abs(VRInput.OffStick.y) > 0.2f)
		{
			aLs = Mathf.Clamp(aLs * Mathf.Exp(VRInput.OffStick.y * 0.6f * unscaledDeltaTime), 0.05f, 20f);
		}
		if (Mathf.Abs(VRInput.MainStick.y) > 0.2f)
		{
			aRs = Mathf.Clamp(aRs * Mathf.Exp(VRInput.MainStick.y * 0.6f * unscaledDeltaTime), 0.05f, 20f);
		}
		VRRig i = VRRig.I;
		if (i != null)
		{
			Grab(Left, leftParent, i.RightAim, VRInput.IsPressed((!Plugin.LeftHanded.Value) ? VRControl.MainGrip : VRControl.OffGrip), ref grabL, ref relPosL, ref relRotL, ref aLp, ref aLr, !Plugin.LeftHanded.Value);
			Grab(Right, rightParent, i.LeftAim, VRInput.IsPressed(Plugin.LeftHanded.Value ? VRControl.MainGrip : VRControl.OffGrip), ref grabR, ref relPosR, ref relRotR, ref aRp, ref aRr, Plugin.LeftHanded.Value);
		}
		lp = aLp;
		lr = aLr;
		ls = aLs;
		rp = aRp;
		rr = aRr;
		rs = aRs;
	}

	private static void Grab(GameObject model, Transform parent, Transform grabber, bool grip, ref bool grabbing, ref Vector3 relPos, ref Quaternion relRot, ref Vector3 pos, ref Vector3 rot, bool mainHand)
	{
		if (!(model == null) && !(parent == null) && !(grabber == null))
		{
			Transform transform = model.transform;
			if (grip && !grabbing)
			{
				grabbing = true;
				relPos = grabber.InverseTransformPoint(transform.position);
				relRot = Quaternion.Inverse(grabber.rotation) * transform.rotation;
				VRInput.Haptic(mainHand, 0.4f, 0.05f);
			}
			else if (!grip)
			{
				grabbing = false;
			}
			if (grabbing)
			{
				pos = parent.InverseTransformPoint(grabber.TransformPoint(relPos));
				rot = (Quaternion.Inverse(parent.rotation) * (grabber.rotation * relRot)).eulerAngles;
			}
		}
	}

	public static void StartAdjust()
	{
		if (!Adjusting)
		{
			wantBegin = true;
		}
	}

	private static void FinishAdjust()
	{
		Adjusting = false;
		WaitRelease = true;
		grabL = (grabR = false);
		try
		{
			Plugin.LeftHandPosition.Value = V(aLp);
			Plugin.LeftHandRotation.Value = V(Wrap(aLr));
			Plugin.LeftHandScale.Value = (float)Math.Round(aLs, 3);
			Plugin.RightHandPosition.Value = V(aRp);
			Plugin.RightHandRotation.Value = V(Wrap(aRr));
			Plugin.RightHandScale.Value = (float)Math.Round(aRs, 3);
			Plugin.MirrorRightFromLeft.Value = false;
			Plugin.NoteOwnSave();
			Plugin.L.LogInfo("Saved hands: left " + Plugin.LeftHandPosition.Value + " / " + Plugin.LeftHandRotation.Value + " / " + aLs.ToString("F2") + ", right " + Plugin.RightHandPosition.Value + " / " + Plugin.RightHandRotation.Value + " / " + aRs.ToString("F2"));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Saving hands failed: " + ex.Message);
		}
		VRInput.Haptic(mainHand: true, 0.8f, 0.3f);
		VRInput.Haptic(mainHand: false, 0.8f, 0.3f);
		Plugin.L.LogInfo("Hand adjust mode OFF (saved)");
	}

	private static Vector3 Wrap(Vector3 e)
	{
		return new Vector3(Mathf.DeltaAngle(0f, e.x), Mathf.DeltaAngle(0f, e.y), Mathf.DeltaAngle(0f, e.z));
	}

	private static string V(Vector3 v)
	{
		return string.Format(CultureInfo.InvariantCulture, "{0:0.####},{1:0.####},{2:0.####}", v.x, v.y, v.z);
	}

	private static void Apply(GameObject go, Vector3 p, Vector3 r, float s, bool mirror)
	{
		if (!(go == null))
		{
			Transform transform = go.transform;
			s = Mathf.Clamp(s, 0.05f, 20f);
			Vector3 vector = new Vector3(mirror ? (0f - s) : s, s, s);
			if (transform.localPosition != p)
			{
				transform.localPosition = p;
			}
			Quaternion quaternion = Quaternion.Euler(r);
			if (transform.localRotation != quaternion)
			{
				transform.localRotation = quaternion;
			}
			if (transform.localScale != vector)
			{
				transform.localScale = vector;
			}
		}
	}

	private static GameObject Build(string mode, Material mat, bool right)
	{
		try
		{
			GameObject gameObject = new GameObject(right ? "VR_RightHandModel" : "VR_LeftHandModel");
			UnityEngine.Object.DontDestroyOnLoad(gameObject);
			if (mode == "Box")
			{
				Part(gameObject, PrimitiveType.Cube, mat, new Vector3(0f, -0.015f, -0.03f), Vector3.zero, new Vector3(0.035f, 0.05f, 0.11f));
			}
			else if (mode == "Custom")
			{
				Mesh mesh = LoadObj(Plugin.CustomHandFile.Value);
				if (mesh == null)
				{
					Plugin.L.LogWarning("Custom hand mesh not loaded - using the built-in hand");
					BuildHand(gameObject, mat);
				}
				else
				{
					GameObject gameObject2 = new GameObject("Mesh");
					gameObject2.transform.SetParent(gameObject.transform, worldPositionStays: false);
					gameObject2.AddComponent<MeshFilter>().sharedMesh = mesh;
					MeshRenderer meshRenderer = gameObject2.AddComponent<MeshRenderer>();
					meshRenderer.sharedMaterial = mat;
					meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
				}
			}
			else
			{
				BuildHand(gameObject, mat);
			}
			return gameObject;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Hand model failed: " + ex.Message);
			return null;
		}
	}

	private static void BuildHand(GameObject root, Material mat)
	{
		Part(root, PrimitiveType.Cube, mat, new Vector3(-0.012f, -0.035f, -0.045f), new Vector3(0f, 0f, 0f), new Vector3(0.028f, 0.085f, 0.075f));
		for (int i = 0; i < 4; i++)
		{
			float y = -0.004f - (float)i * 0.021f;
			Part(root, PrimitiveType.Capsule, mat, new Vector3(0.012f, y, -0.012f), new Vector3(0f, 0f, 90f), new Vector3(0.019f, 0.024f, 0.019f));
			Part(root, PrimitiveType.Capsule, mat, new Vector3(0.03f, y, -0.028f), new Vector3(90f, 0f, 0f), new Vector3(0.017f, 0.014f, 0.017f));
		}
		Part(root, PrimitiveType.Capsule, mat, new Vector3(0.006f, 0.016f, -0.02f), new Vector3(70f, 10f, 0f), new Vector3(0.019f, 0.026f, 0.019f));
		Part(root, PrimitiveType.Capsule, mat, new Vector3(-0.012f, -0.035f, -0.105f), new Vector3(90f, 0f, 0f), new Vector3(0.05f, 0.035f, 0.04f));
	}

	private static void Part(GameObject root, PrimitiveType type, Material mat, Vector3 pos, Vector3 euler, Vector3 scale)
	{
		GameObject gameObject = GameObject.CreatePrimitive(type);
		UnityEngine.Object.Destroy(gameObject.GetComponent<Collider>());
		gameObject.transform.SetParent(root.transform, worldPositionStays: false);
		gameObject.transform.localPosition = pos;
		gameObject.transform.localRotation = Quaternion.Euler(euler);
		gameObject.transform.localScale = scale;
		Renderer component = gameObject.GetComponent<Renderer>();
		if (mat != null)
		{
			component.sharedMaterial = mat;
		}
		component.shadowCastingMode = ShadowCastingMode.Off;
	}

	private static Material MakeLitMaterial(Color c, Texture2D tex)
	{
		try
		{
			Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit");
			if (shader == null)
			{
				return Util.MakeUnlitMaterial(c, 2000);
			}
			Material material = new Material(shader);
			if (Plugin.HandDoubleSided.Value)
			{
				material.SetFloat("_Cull", 0f);
				material.SetInt("_Cull", 0);
				material.doubleSidedGI = true;
			}
			material.SetColor("_BaseColor", c);
			material.color = c;
			if (tex != null)
			{
				material.SetTexture("_BaseMap", tex);
				material.mainTexture = tex;
			}
			return material;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Hand material failed: " + ex.Message);
			return Util.MakeUnlitMaterial(c, 2000);
		}
	}

	private static Texture2D LoadTexture(string file)
	{
		if (string.IsNullOrEmpty(file))
		{
			return null;
		}
		try
		{
			string text = (Path.IsPathRooted(file) ? file : Path.Combine(Dir, file));
			if (!File.Exists(text))
			{
				Plugin.L.LogWarning("Hand texture not found: " + text);
				return null;
			}
			Texture2D texture2D = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true);
			if (!texture2D.LoadImage(File.ReadAllBytes(text)))
			{
				Plugin.L.LogWarning("Hand texture could not be read: " + text);
				return null;
			}
			texture2D.hideFlags = HideFlags.DontUnloadUnusedAsset;
			return texture2D;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Hand texture failed: " + ex.Message);
			return null;
		}
	}

	private static Mesh LoadObj(string file)
	{
		if (string.IsNullOrEmpty(file))
		{
			return null;
		}
		string text = (Path.IsPathRooted(file) ? file : Path.Combine(Dir, file));
		string key = text + "|" + Plugin.FlipHandFaces.Value + "|" + Plugin.CustomHandObject.Value + "|" + Plugin.CustomHandSize.Value;
		if (meshCache.TryGetValue(key, out var value) && value != null && !value.WasCollected)
		{
			return value;
		}
		try
		{
			if (!File.Exists(text))
			{
				Plugin.L.LogWarning("Custom hand mesh not found: " + text);
				return null;
			}
			List<Vector3> list = new List<Vector3>();
			List<Vector2> list2 = new List<Vector2>();
			List<Vector3> list3 = new List<Vector3>();
			List<Vector3> list4 = new List<Vector3>();
			List<Vector2> list5 = new List<Vector2>();
			List<Vector3> list6 = new List<Vector3>();
			List<int> list7 = new List<int>();
			Dictionary<string, int> dictionary = new Dictionary<string, int>();
			List<int> list8 = new List<int>();
			List<string> list9 = new List<string>();
			string item = "(unnamed)";
			string want = (Plugin.CustomHandObject.Value ?? "").Trim();
			CultureInfo invariantCulture = CultureInfo.InvariantCulture;
			string[] array = File.ReadAllLines(text);
			for (int i = 0; i < array.Length; i++)
			{
				string text2 = array[i].Trim();
				if (text2.Length < 2 || text2[0] == '#')
				{
					continue;
				}
				string[] array2 = text2.Split(new char[2] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
				switch (array2[0])
				{
				case "v":
					list.Add(new Vector3(0f - float.Parse(array2[1], invariantCulture), float.Parse(array2[2], invariantCulture), float.Parse(array2[3], invariantCulture)));
					break;
				case "vt":
					list2.Add(new Vector2(float.Parse(array2[1], invariantCulture), (array2.Length > 2) ? float.Parse(array2[2], invariantCulture) : 0f));
					break;
				case "vn":
					list3.Add(new Vector3(0f - float.Parse(array2[1], invariantCulture), float.Parse(array2[2], invariantCulture), float.Parse(array2[3], invariantCulture)));
					break;
				case "o":
				case "g":
					if (array2.Length > 1)
					{
						item = string.Join(" ", array2, 1, array2.Length - 1);
					}
					break;
				case "f":
				{
					List<int> list10 = new List<int>();
					for (int j = 1; j < array2.Length; j++)
					{
						if (!dictionary.TryGetValue(array2[j], out var value2))
						{
							string[] array3 = array2[j].Split('/');
							int num = Idx(array3[0], list.Count);
							list4.Add(list[num]);
							list8.Add(num);
							list5.Add((array3.Length > 1 && array3[1].Length > 0) ? list2[Idx(array3[1], list2.Count)] : Vector2.zero);
							list6.Add((array3.Length > 2 && array3[2].Length > 0) ? list3[Idx(array3[2], list3.Count)] : Vector3.zero);
							value2 = list4.Count - 1;
							dictionary[array2[j]] = value2;
						}
						list10.Add(value2);
					}
					for (int k = 1; k + 1 < list10.Count; k++)
					{
						list7.Add(list10[0]);
						list7.Add(list10[k + 1]);
						list7.Add(list10[k]);
						list9.Add(item);
					}
					break;
				}
				}
			}
			if (list4.Count == 0 || list7.Count == 0)
			{
				Plugin.L.LogWarning("Custom hand mesh is empty: " + text);
				return null;
			}
			list7 = PickPart(list7, list9, list4, list8, list.Count, want, text);
			Fit(list4, list6, list7);
			bool flag = list3.Count > 0;
			Vector3 zero = Vector3.zero;
			foreach (Vector3 item2 in list4)
			{
				zero += item2;
			}
			zero /= (float)list4.Count;
			double num2 = 0.0;
			for (int l = 0; l + 2 < list7.Count; l += 3)
			{
				Vector3 vector = list4[list7[l]];
				Vector3 vector2 = list4[list7[l + 1]];
				Vector3 vector3 = list4[list7[l + 2]];
				Vector3 lhs = Vector3.Cross(vector2 - vector, vector3 - vector);
				Vector3 rhs = (flag ? (list6[list7[l]] + list6[list7[l + 1]] + list6[list7[l + 2]]) : ((vector + vector2 + vector3) / 3f - zero));
				num2 += (double)Vector3.Dot(lhs, rhs);
			}
			bool flag2 = num2 < 0.0;
			if (Plugin.FlipHandFaces.Value)
			{
				flag2 = !flag2;
			}
			if (flag2)
			{
				for (int m = 0; m + 2 < list7.Count; m += 3)
				{
					int value3 = list7[m + 1];
					list7[m + 1] = list7[m + 2];
					list7[m + 2] = value3;
				}
			}
			Plugin.L.LogInfo("Custom hand mesh faces " + (flag2 ? "turned round" : "kept as they are") + (flag ? " (checked against the file's normals)" : ""));
			Mesh mesh = new Mesh();
			mesh.name = Path.GetFileNameWithoutExtension(text);
			if (list4.Count > 65000)
			{
				mesh.indexFormat = IndexFormat.UInt32;
			}
			mesh.vertices = list4.ToArray();
			mesh.uv = list5.ToArray();
			bool flag3 = list3.Count > 0;
			if (flag3)
			{
				mesh.normals = list6.ToArray();
			}
			mesh.triangles = list7.ToArray();
			if (!flag3)
			{
				mesh.RecalculateNormals();
			}
			mesh.RecalculateBounds();
			mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
			meshCache[key] = mesh;
			Plugin.L.LogInfo("Custom hand mesh loaded: " + text + " (" + list4.Count + " vertices, " + list7.Count / 3 + " triangles, size " + mesh.bounds.size.ToString("F3") + ")");
			return mesh;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Custom hand mesh could not be read (" + text + "): " + ex.Message);
			return null;
		}
	}

	private static List<int> PickPart(List<int> tris, List<string> triObj, List<Vector3> outV, List<int> outVi, int posCount, string want, string path)
	{
		if (want.Equals("All", StringComparison.OrdinalIgnoreCase))
		{
			return tris;
		}
		int num = tris.Count / 3;
		int[] parent = new int[posCount];
		for (int i = 0; i < posCount; i++)
		{
			parent[i] = i;
		}
		Func<int, int> func = null;
		func = (int x) =>
		{
			while (parent[x] != x)
			{
				parent[x] = parent[parent[x]];
				x = parent[x];
			}
			return x;
		};
		for (int num2 = 0; num2 < num; num2++)
		{
			int num3 = func(outVi[tris[num2 * 3]]);
			int num4 = func(outVi[tris[num2 * 3 + 1]]);
			int arg = func(outVi[tris[num2 * 3 + 2]]);
			parent[num4] = num3;
			parent[func(arg)] = func(num3);
		}
		Dictionary<int, int> dictionary = new Dictionary<int, int>();
		List<Bounds> list = new List<Bounds>();
		List<string> list2 = new List<string>();
		List<int> list3 = new List<int>();
		int[] array = new int[num];
		for (int num5 = 0; num5 < num; num5++)
		{
			int key = func(outVi[tris[num5 * 3]]);
			if (!dictionary.TryGetValue(key, out var value))
			{
				value = (dictionary[key] = list.Count);
				list.Add(new Bounds(outV[tris[num5 * 3]], Vector3.zero));
				list2.Add(triObj[num5]);
				list3.Add(0);
			}
			Bounds value2 = list[value];
			for (int num6 = 0; num6 < 3; num6++)
			{
				value2.Encapsulate(outV[tris[num5 * 3 + num6]]);
			}
			list[value] = value2;
			list3[value]++;
			array[num5] = value;
		}
		int count2 = list.Count;
		int[] group = new int[count2];
		for (int num7 = 0; num7 < count2; num7++)
		{
			group[num7] = num7;
		}
		Func<int, int> func2 = null;
		func2 = (int x) =>
		{
			while (group[x] != x)
			{
				x = group[x];
			}
			return x;
		};
		for (int num8 = 0; num8 < count2; num8++)
		{
			for (int num9 = num8 + 1; num9 < count2; num9++)
			{
				Bounds bounds = list[num8];
				bounds.Expand(0.002f);
				if (bounds.Intersects(list[num9]))
				{
					int num10 = func2(num8);
					int num11 = func2(num9);
					if (num10 != num11)
					{
						group[num11] = num10;
					}
				}
			}
		}
		List<int> list4 = new List<int>();
		foreach (int item3 in Enumerable(count2))
		{
			int item = func2(item3);
			if (!list4.Contains(item))
			{
				list4.Add(item);
			}
		}
		if (list4.Count <= 1)
		{
			return tris;
		}
		StringBuilder stringBuilder = new StringBuilder("Custom hand file " + Path.GetFileName(path) + " has " + list4.Count + " separate parts:");
		List<Bounds> list5 = new List<Bounds>();
		List<string> list6 = new List<string>();
		List<int> list7 = new List<int>();
		for (int num12 = 0; num12 < list4.Count; num12++)
		{
			Bounds item2 = default;
			bool flag = true;
			string text = null;
			int num13 = 0;
			for (int num14 = 0; num14 < count2; num14++)
			{
				if (func2(num14) == list4[num12])
				{
					if (flag)
					{
						item2 = list[num14];
						flag = false;
					}
					else
					{
						item2.Encapsulate(list[num14]);
					}
					if (text == null)
					{
						text = list2[num14];
					}
					num13 += list3[num14];
				}
			}
			list5.Add(item2);
			list6.Add(text);
			list7.Add(num13);
			stringBuilder.Append("\n  ").Append(num12 + 1).Append(": '")
				.Append(text)
				.Append("' ")
				.Append(num13)
				.Append(" faces, centre ")
				.Append(item2.center.ToString("F3"))
				.Append(", size ")
				.Append(item2.size.ToString("F3"));
		}
		int num15 = 0;
		if (want.Length > 0 && int.TryParse(want, out var result) && result >= 1 && result <= list4.Count)
		{
			num15 = result - 1;
		}
		else if (want.Length > 0)
		{
			for (int num16 = 0; num16 < list4.Count; num16++)
			{
				if (list6[num16] != null && list6[num16].IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0)
				{
					num15 = num16;
					break;
				}
			}
		}
		stringBuilder.Append("\n  -> using part ").Append(num15 + 1).Append(" (CustomHandObject = number or name to choose, All = everything)");
		Plugin.L.LogInfo(stringBuilder.ToString());
		List<int> list8 = new List<int>();
		for (int num17 = 0; num17 < num; num17++)
		{
			if (func2(array[num17]) == list4[num15])
			{
				list8.Add(tris[num17 * 3]);
				list8.Add(tris[num17 * 3 + 1]);
				list8.Add(tris[num17 * 3 + 2]);
			}
		}
		return list8;
	}

	private static void Fit(List<Vector3> v, List<Vector3> n, List<int> tris)
	{
		float value = Plugin.CustomHandSize.Value;
		if (value <= 0f || tris.Count == 0)
		{
			return;
		}
		Bounds bounds = new Bounds(v[tris[0]], Vector3.zero);
		foreach (int tri in tris)
		{
			bounds.Encapsulate(v[tri]);
		}
		Vector3 size = bounds.size;
		Vector3[] array = new Vector3[3]
		{
			Vector3.right,
			Vector3.up,
			Vector3.forward
		};
		float[] array2 = new float[3] { size.x, size.y, size.z };
		int num = 0;
		int num2 = 0;
		for (int i = 1; i < 3; i++)
		{
			if (array2[i] > array2[num])
			{
				num = i;
			}
			if (array2[i] < array2[num2])
			{
				num2 = i;
			}
		}
		if (num2 == num)
		{
			num2 = (num + 1) % 3;
		}
		int num3 = 3 - num - num2;
		float num4 = Mathf.Max(array2[num], 1E-06f);
		float num5 = value / num4;
		Quaternion quaternion = Quaternion.Inverse(Quaternion.LookRotation(array[num], array[num3]));
		Vector3 center = bounds.center;
		for (int j = 0; j < v.Count; j++)
		{
			v[j] = quaternion * ((v[j] - center) * num5);
		}
		for (int k = 0; k < n.Count; k++)
		{
			n[k] = quaternion * n[k];
		}
		Plugin.L.LogInfo("Custom hand: file size " + size.ToString("F2") + " -> " + value.ToString("F2") + " m long (x" + num5.ToString("G3") + "), centred on the controller. Turn / move it with Adjust hands in the VR settings, CustomHandSize = 0 uses the file as it is.");
	}

	private static IEnumerable<int> Enumerable(int n)
	{
		for (int i = 0; i < n; i++)
		{
			yield return i;
		}
	}

	private static int Idx(string s, int count)
	{
		int num = int.Parse(s, CultureInfo.InvariantCulture);
		if (num >= 0)
		{
			return num - 1;
		}
		return count + num;
	}

	private static Color ParseColor(string s, Color fallback)
	{
		Vector3 vector = Plugin.ParseVector(s, new Vector3(-1f, -1f, -1f));
		if (!(vector.x < 0f))
		{
			return new Color(vector.x, vector.y, vector.z, 1f);
		}
		return fallback;
	}
}
