using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace DDVVR;

// Test: first person with the character's own hands instead of the VR hand models ([Hands] CharacterHands).
// The body is hidden in first person (Body3P); this draws a copy of the body mesh that keeps only the
// triangles skinned to the hand and finger bones. It uses the real skeleton, so the game's finger animation
// (open hand, gripping a tool, holding a fish) shows on it. HeldItem moves both hand bones to the controllers.
internal static class CharacterHands
{
	private const string CopyName = "DDVVR_CharacterHands";

	private static SkinnedMeshRenderer src;

	private static SkinnedMeshRenderer copy;

	private static IntPtr builtFrom;

	private static float nextCheck;

	private static bool failed;

	private static MaterialPropertyBlock block;

	public static bool On
	{
		get
		{
			if (Plugin.CharacterHands.Value && HeldItem.Active)
			{
				return !failed;
			}
			return false;
		}
	}

	public static bool IsOurs(Transform t)
	{
		if (t != null)
		{
			return t.name == CopyName;
		}
		return false;
	}

	public static void Tick()
	{
		try
		{
			if (!On)
			{
				Show(false);
				return;
			}
			float now = Time.unscaledTime;
			if (copy != null && !copy.WasCollected && now < nextCheck)
			{
				return;
			}
			nextCheck = now + 2f;
			Transform playerT = Game.PlayerT;
			if (playerT == null)
			{
				return;
			}
			if (src == null || src.WasCollected)
			{
				src = FindBody(playerT);
				if (src == null)
				{
					return;
				}
			}
			Mesh mesh = src.sharedMesh;
			// the combined body mesh is rebuilt when the outfit changes
			if (copy == null || copy.WasCollected || mesh == null || mesh.Pointer != builtFrom)
			{
				Build();
			}
			if (copy != null)
			{
				// skin colour etc. are per-renderer properties on the body
				block = block ?? new MaterialPropertyBlock();
				src.GetPropertyBlock(block);
				copy.SetPropertyBlock(block);
				Show(true);
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Plugin.L.LogWarning("Character hands: " + ex.Message + " - switched off for this session");
		}
	}

	private static void Show(bool show)
	{
		if (copy != null && !copy.WasCollected)
		{
			copy.forceRenderingOff = !show;
		}
	}

	private static SkinnedMeshRenderer FindBody(Transform playerT)
	{
		SkinnedMeshRenderer best = null;
		int bestHand = 0;
		foreach (SkinnedMeshRenderer r in playerT.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (r == null || IsOurs(r.transform) || r.sharedMesh == null)
			{
				continue;
			}
			if (r.name == "CombinedBody")
			{
				return r;
			}
			int hand = 0;
			Il2CppReferenceArray<Transform> bones = r.bones;
			if (bones != null)
			{
				foreach (Transform b in bones)
				{
					if (b != null && IsHandBone(b.name))
					{
						hand++;
					}
				}
			}
			if (hand > bestHand)
			{
				best = r;
				bestHand = hand;
			}
		}
		return best;
	}

	private static bool IsHandBone(string name)
	{
		string n = name.ToLowerInvariant();
		if (n.Contains("finger"))
		{
			return true;
		}
		return n.EndsWith(" hand") || n.EndsWith("_hand") || n.EndsWith("hand_l") || n.EndsWith("hand_r");
	}

	private static void Build()
	{
		Mesh mesh = src.sharedMesh;
		if (!mesh.isReadable)
		{
			failed = true;
			Plugin.L.LogWarning("Character hands: the body mesh " + src.name + " can't be read - switched off");
			return;
		}
		Il2CppReferenceArray<Transform> bones = src.bones;
		bool[] handBone = new bool[bones.Length];
		List<string> names = new List<string>();
		for (int i = 0; i < bones.Length; i++)
		{
			handBone[i] = bones[i] != null && IsHandBone(bones[i].name);
			if (handBone[i])
			{
				names.Add(bones[i].name);
			}
		}
		// keep vertices that are mostly moved by the hand / finger bones
		Il2CppStructArray<BoneWeight> weights = mesh.boneWeights;
		bool[] keep = new bool[weights.Length];
		for (int v = 0; v < weights.Length; v++)
		{
			BoneWeight w = weights[v];
			float h = 0f;
			if (Hand(handBone, w.boneIndex0))
			{
				h += w.weight0;
			}
			if (Hand(handBone, w.boneIndex1))
			{
				h += w.weight1;
			}
			if (Hand(handBone, w.boneIndex2))
			{
				h += w.weight2;
			}
			if (Hand(handBone, w.boneIndex3))
			{
				h += w.weight3;
			}
			keep[v] = h >= 0.5f;
		}
		Mesh hands = UnityEngine.Object.Instantiate(mesh);
		hands.name = CopyName;
		int kept = 0;
		for (int s = 0; s < mesh.subMeshCount; s++)
		{
			Il2CppStructArray<int> tris = mesh.GetTriangles(s);
			List<int> list = new List<int>();
			for (int t = 0; t + 2 < tris.Length; t += 3)
			{
				int a = tris[t], b = tris[t + 1], c = tris[t + 2];
				if (keep[a] && keep[b] && keep[c])
				{
					list.Add(a);
					list.Add(b);
					list.Add(c);
				}
			}
			kept += list.Count / 3;
			hands.SetTriangles(new Il2CppStructArray<int>(list.ToArray()), s);
		}
		if (copy == null || copy.WasCollected)
		{
			GameObject go = new GameObject(CopyName);
			go.transform.SetParent(src.transform.parent, false);
			copy = go.AddComponent<SkinnedMeshRenderer>();
		}
		Transform ct = copy.transform;
		ct.localPosition = src.transform.localPosition;
		ct.localRotation = src.transform.localRotation;
		ct.localScale = src.transform.localScale;
		copy.gameObject.layer = src.gameObject.layer;
		copy.sharedMesh = hands;
		copy.bones = bones;
		copy.rootBone = src.rootBone;
		copy.sharedMaterials = src.sharedMaterials;
		copy.quality = src.quality;
		copy.localBounds = src.localBounds;
		copy.updateWhenOffscreen = true;
		builtFrom = mesh.Pointer;
		Plugin.L.LogInfo("Character hands: " + kept + " triangles from " + Util.Path(src.transform) + " (" + mesh.vertexCount + " vertices, " + mesh.subMeshCount + " parts), hand bones: " + string.Join(", ", names));
		if (kept == 0)
		{
			failed = true;
			Plugin.L.LogWarning("Character hands: no hand triangles found - switched off");
		}
	}

	private static bool Hand(bool[] handBone, int i)
	{
		if (i >= 0 && i < handBone.Length)
		{
			return handBone[i];
		}
		return false;
	}
}
