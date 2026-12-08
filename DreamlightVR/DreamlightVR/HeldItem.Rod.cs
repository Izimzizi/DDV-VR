using System;
using System.Collections.Generic;
using Mdl.Avatar;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// The fishing rod: mirrored when grabbed with the right controller, its reel cranked with the other hand
/// (ToolReel / RodModel), and what of it stays in the world while the rod is moved to the hand - the cast circle and
/// the thrown hook keep their place (pins), the hook hangs from the rod tip before a cast, and the line is drawn
/// again from the tip in the hand.
/// </summary>
internal static partial class HeldItem
{
	// ---------- the fishing rod in the right hand, mirrored ----------
	// The game holds the rod in the character's left hand, reel on that hand's side. Grabbed with the right
	// controller it is mirrored across a plane along the rod, so the reel is on the other side of the rod for
	// that hand: the rod itself stays where it was grabbed.
	private static void MirrorRodOnRight(Transform c)
	{
		if (c == null)
		{
			return;
		}
		FishingRod rod = null;
		Transform handle = null;
		foreach (GrabRel g in grabRel.Values)
		{
			// what is grabbed is the rod's visual (bn_rod_01), under the object with the FishingRod
			if (g.T != null && !g.T.WasCollected)
			{
				rod = g.T.GetComponentInParent<FishingRod>() ?? g.T.GetComponentInChildren<FishingRod>(true);
				if (rod != null)
				{
					handle = g.T;
					break;
				}
			}
		}
		Transform tip = rod != null ? rod.fishingLineAttachStart : null;
		if (rod == null || tip == null || !tip.IsChildOf(handle))
		{
			return;
		}
		// the mirror plane runs along the rod, square to the side the reel sticks out on: the rod stays where you
		// grabbed it and the reel goes straight to the other side. It is fixed on the rod's handle (worked out once
		// per grab) - not taken from the bending tip or from how the controller is turned.
		if (mirrorHandle != handle.Pointer || mirrorVersion != GrabVersion)
		{
			mirrorHandle = handle.Pointer;
			mirrorVersion = GrabVersion;
			mirrorN = ReelSide(rod, handle, out _);
			if (mirrorN == Vector3.zero)
			{
				// no rod model to read: the controller's side when grabbed, kept on the rod from then on
				Vector3 a = tip.position - handle.position;
				Vector3 s = (a.sqrMagnitude < 1e-4f) ? c.right : (c.right - Vector3.Dot(c.right, a.normalized) * a.normalized);
				mirrorN = handle.InverseTransformDirection(s).normalized;
				Plugin.L.LogInfo("Rod mirror: no rod model, mirrored across the controller's side");
			}
		}
		Vector3 p = handle.position;
		Vector3 n = handle.TransformDirection(mirrorN);
		if (n.sqrMagnitude < 1e-8f)
		{
			return;
		}
		n.Normalize();
		foreach (GrabRel g in grabRel.Values)
		{
			Transform t = g.T;
			if (t == null || t.WasCollected || !t.gameObject.activeInHierarchy)
			{
				continue;
			}
			Vector3 pos = t.position;
			Vector3 fwd = t.forward;
			Vector3 up = t.up;
			pos -= 2f * Vector3.Dot(pos - p, n) * n;
			fwd -= 2f * Vector3.Dot(fwd, n) * n;
			up -= 2f * Vector3.Dot(up, n) * n;
			t.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, up));
			Vector3 sc = t.localScale;
			t.localScale = new Vector3(0f - sc.x, sc.y, sc.z);
		}
	}

	// The grabbed rod's handle (bn_rod_01, under the object with the FishingRod), or false.
	private static bool GrabbedRod(out FishingRod rod, out Transform handle)
	{
		rod = null;
		handle = null;
		foreach (GrabRel g in grabRel.Values)
		{
			if (g.T != null && !g.T.WasCollected)
			{
				rod = g.T.GetComponentInParent<FishingRod>() ?? g.T.GetComponentInChildren<FishingRod>(true);
				if (rod != null)
				{
					handle = g.T;
					break;
				}
			}
		}
		Transform tip = rod != null ? rod.fishingLineAttachStart : null;
		return rod != null && tip != null && tip.IsChildOf(handle);
	}

	// ---------- the reel, cranked with the other hand (ToolReel) ----------
	private static IntPtr reelHandle;
	private static int reelVersion = -1;

	// the rod's axis and the reel's offset from it, in the handle's own space (from the model, once per grab)
	private static Vector3 reelSideLocal;
	private static Vector3 rodAxisLocal;

	private static void ReelTick(VRRig rig)
	{
		if (!GrabbedRod(out FishingRod rod, out Transform handle))
		{
			return;
		}
		if (reelHandle != handle.Pointer || reelVersion != GrabVersion)
		{
			reelHandle = handle.Pointer;
			reelVersion = GrabVersion;
			ReelSide(rod, handle, out rodAxisLocal, out reelSideLocal);
			if (rodAxisLocal == Vector3.zero)
			{
				// no rod model to read: the rod runs from the handle to its tip, as it is now
				rodAxisLocal = handle.InverseTransformVector(rod.fishingLineAttachStart.position - handle.position);
			}
		}
		// TransformVector keeps the mirror (the handle's negative scale): the reel is on the mirrored side in the
		// right hand
		// the rod drawn with a reel that turns (its real centre and axle), else the reel estimated from the model
		Vector3 reelC = Vector3.zero, reelA = Vector3.zero;
		bool model = Plugin.TwoHandedReel.Value && RodModel.Tick(rod, handle, rodAxisLocal, ToolReel.Angle, out reelC, out reelA);
		ToolReel.Tick(rig, heldLeft, handle, handle.TransformVector(rodAxisLocal), handle.TransformVector(reelSideLocal), model, reelC, reelA);
		if (model)
		{
			RodModel.SetAngle(ToolReel.Angle);
		}
	}

	private static IntPtr mirrorHandle;
	private static int mirrorVersion = -1;

	// the mirror plane's normal, in the handle's own space
	private static Vector3 mirrorN;

	// The side the reel sticks out on, in the handle's space, from the rod's skinned mesh in its straight bind
	// pose: the rod runs from the handle bone to the furthest bone, and the mesh's centre lies off that line
	// towards the reel. Zero if there is no such mesh.
	private static Vector3 ReelSide(FishingRod rod, Transform handle, out Vector3 axisLocal)
	{
		return ReelSide(rod, handle, out axisLocal, out _);
	}

	// also the reel's offset from the rod (in the handle's space, not normalised)
	private static Vector3 ReelSide(FishingRod rod, Transform handle, out Vector3 axisLocal, out Vector3 offLocal)
	{
		axisLocal = Vector3.zero;
		offLocal = Vector3.zero;
		foreach (SkinnedMeshRenderer smr in rod.GetComponentsInChildren<SkinnedMeshRenderer>(true))
		{
			if (smr == null || smr.sharedMesh == null)
			{
				continue;
			}
			Mesh m = smr.sharedMesh;
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Transform> bones = smr.bones;
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Matrix4x4> bp = m.bindposes;
			if (bones == null || bp == null)
			{
				continue;
			}
			int n = Math.Min(bones.Length, bp.Length);
			int h = -1;
			for (int i = 0; i < n; i++)
			{
				if (bones[i] != null && bones[i].Pointer == handle.Pointer)
				{
					h = i;
					break;
				}
			}
			if (h < 0)
			{
				continue;
			}
			Vector3 b0 = bp[h].inverse.MultiplyPoint3x4(Vector3.zero);
			Vector3 end = b0;
			float far = 0f;
			for (int i = 0; i < n; i++)
			{
				Vector3 bi = bp[i].inverse.MultiplyPoint3x4(Vector3.zero);
				float d = (bi - b0).sqrMagnitude;
				if (d > far)
				{
					far = d;
					end = bi;
				}
			}
			if (far < 1e-4f)
			{
				continue;
			}
			Vector3 a = (end - b0).normalized;
			Vector3 off = m.bounds.center - b0;
			off -= Vector3.Dot(off, a) * a;
			if (off.sqrMagnitude < 1e-10f)
			{
				continue;
			}
			Vector3 local = bp[h].MultiplyVector(off).normalized;
			axisLocal = bp[h].MultiplyVector(a).normalized;
			offLocal = bp[h].MultiplyVector(off);
			Plugin.L.LogInfo("Rod mirror: reel side " + local.ToString("F2") + " on " + handle.name + " (mesh " + m.name + ", " + (off.magnitude * 100f).ToString("F1") + " cm off the rod, mesh " + (m.isReadable ? "readable" : "not readable") + ", " + m.vertexCount + " vertices)");
			return local;
		}
		return Vector3.zero;
	}

	// Children of a carried tool that the game places in the world (the fishing rod's cast circle, and the
	// hook / bobber once it is thrown): they keep their world pose when the tool is moved to the hand.
	private static readonly List<Transform> pinT = new List<Transform>();
	private static readonly List<Vector3> pinP = new List<Vector3>();
	private static readonly List<Quaternion> pinR = new List<Quaternion>();
	private static FishingLine carriedLine;
	private static FishingRod carriedRod;
	private static string hookLogged = "";

	// the short string from the rod tip to the hook before a cast (the game draws no line then)
	private static LineRenderer hookString;
	private static int hookStringFrame = -1;
	private static FishingRod baubleRod;
	private static Transform bauble;
	private static Vector3 baubleCentre;
	private const float HookDrop = 0.18f;

	// Hangs the hook upright on a short string under the rod tip: its line socket straight below the tip, the
	// body of the bauble below its socket (the game animates it wobbling about, and upside down in your hand).
	private static void HangHook(FishingRod rod, Transform hook, Transform tip)
	{
		Transform end = rod.fishingLineAttachEnd;
		if (end == null || !end.IsChildOf(hook))
		{
			Remember(hook);
			hook.position = tip.position + Vector3.down * HookDrop;
			return;
		}
		if (baubleRod != rod || bauble == null || bauble.WasCollected)
		{
			baubleRod = rod;
			bauble = null;
			foreach (MeshRenderer r in hook.GetComponentsInChildren<MeshRenderer>(true))
			{
				if (r != null && r.name.Contains("bauble"))
				{
					bauble = r.transform;
					MeshFilter mf = r.GetComponent<MeshFilter>();
					baubleCentre = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.center : Vector3.zero;
					break;
				}
			}
		}
		Remember(hook);
		if (bauble != null)
		{
			Vector3 up = end.position - bauble.TransformPoint(baubleCentre);
			if (up.sqrMagnitude > 1e-6f)
			{
				hook.rotation = Quaternion.FromToRotation(up, Vector3.up) * hook.rotation;
			}
		}
		Vector3 hangAt = tip.position + Vector3.down * HookDrop;
		hook.position += hangAt - end.position;
		DrawHookString(tip.position, end.position);
	}

	// The string is drawn only in a frame the hook was hung (EndOfFrame).
	private static void HideHookString()
	{
		if (hookString != null && !hookString.WasCollected && hookString.enabled && hookStringFrame != Time.frameCount)
		{
			hookString.enabled = false;
		}
	}

	private static void DrawHookString(Vector3 a, Vector3 b)
	{
		if (hookString == null || hookString.WasCollected)
		{
			GameObject go = new GameObject("DreamlightVR_HookString");
			KeepOnReset.Keep(go);
			hookString = go.AddComponent<LineRenderer>();
			hookString.useWorldSpace = true;
			hookString.positionCount = 2;
			hookString.startWidth = hookString.endWidth = 0.004f;
			hookString.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			hookString.receiveShadows = false;
			Material m = null;
			try
			{
				LineRenderer game = carriedLine != null ? carriedLine.GetComponent<LineRenderer>() : null;
				m = game != null ? game.sharedMaterial : null;
			}
			catch
			{
			}
			hookString.sharedMaterial = m ?? Util.MakeUnlitMaterial(new Color(0.95f, 0.95f, 0.9f, 1f), 3000);
			hookString.startColor = hookString.endColor = new Color(0.95f, 0.95f, 0.9f, 1f);
		}
		hookString.SetPosition(0, a);
		hookString.SetPosition(1, b);
		hookString.enabled = true;
		hookStringFrame = Time.frameCount;
	}

	private static int hookLogs;

	// Where the hook is and what is drawn of it, compared with the rod tip (to find the hook that was missing).
	private static void LogHook(FishingRod rod, Transform hook, Transform tip, bool placing)
	{
		try
		{
			System.Text.StringBuilder sb = new System.Text.StringBuilder("Fishing hook (" + rod.bobberState + "): ");
			sb.Append(hook != null ? Util.Path(hook) + (hook.gameObject.activeInHierarchy ? " shown" : " hidden") : "none");
			if (hook != null && tip != null)
			{
				sb.Append(", " + Vector3.Distance(hook.position, tip.position).ToString("0.00") + " m from the rod tip" + (placing ? " - hung from the tip" : ""));
			}
			foreach (Renderer r in rod.GetComponentsInChildren<Renderer>(true))
			{
				if (r == null)
				{
					continue;
				}
				string n = Util.Path(r.transform);
				if (n.Contains("hook") || n.Contains("bauble") || n.Contains("bobber") || n.Contains("Bobber") || r.TryCast<LineRenderer>() != null)
				{
					sb.Append("\n    " + r.GetIl2CppType().Name + " " + n + (r.enabled && r.gameObject.activeInHierarchy ? "" : " (hidden)") + ", centre " + (tip != null ? Vector3.Distance(r.bounds.center, tip.position).ToString("0.00") + " m from the tip" : ""));
				}
			}
			Plugin.L.LogInfo(sb);
		}
		catch
		{
		}
	}

	/// <summary>the fishing rod carried this frame (set while placing it), or null</summary>
	internal static FishingRod CarriedRod => carriedRod;

	private static void Pin(Transform t)
	{
		if (t != null && !t.WasCollected && t.gameObject.activeInHierarchy)
		{
			pinT.Add(t);
			pinP.Add(t.position);
			pinR.Add(t.rotation);
		}
	}

	private static void PinFishing(FishingRod rod)
	{
		try
		{
			Component target = rod._target;
			Pin(target != null ? target.transform : null);
			FishingRod.BobberState s = rod.bobberState;
			if (s == FishingRod.BobberState.Throw || s == FishingRod.BobberState.WaitingForBite)
			{
				Pin(rod.HookRoot);
			}
			carriedLine = rod.fishingLine;
			carriedRod = rod;
		}
		catch
		{
		}
	}

	private static void ApplyPins()
	{
		for (int i = 0; i < pinT.Count; i++)
		{
			try
			{
				if (pinT[i] != null && !pinT[i].WasCollected)
				{
					Remember(pinT[i]);
					pinT[i].SetPositionAndRotation(pinP[i], pinR[i]);
				}
			}
			catch
			{
			}
		}
		// not cast yet: the hook hangs from the rod tip in your hand (the game leaves it where its own animated rod
		// is, which can be in the floor)
		try
		{
			if (carriedRod != null && !carriedRod.WasCollected)
			{
				FishingRod.BobberState st = carriedRod.bobberState;
				Transform hook = carriedRod.HookRoot;
				Transform tip = carriedRod.fishingLineAttachStart;
				bool place = (st == FishingRod.BobberState.None || st == FishingRod.BobberState.WaitingForThrow) && hook != null && tip != null && hook.gameObject.activeInHierarchy && !tip.IsChildOf(hook);
				string seen = st + "/" + (hook != null && hook.gameObject.activeInHierarchy);
				if (seen != hookLogged && hookLogs++ < 20)
				{
					hookLogged = seen;
					LogHook(carriedRod, hook, tip, place);
				}
				if (place)
				{
					HangHook(carriedRod, hook, tip);
				}
			}
		}
		catch
		{
		}
		// the line was drawn in LateUpdate from where the rod was; draw it again from the rod tip in the hand
		try
		{
			if (carriedLine != null && !carriedLine.WasCollected && carriedLine.isActiveAndEnabled)
			{
				// the line's ends are positions the rod set in its LateUpdate, before the rod was moved here:
				// take them from the rod tip (and the hook) again
				if (carriedRod != null && !carriedRod.WasCollected)
				{
					Transform a = carriedRod.fishingLineAttachStart;
					Transform b = carriedRod.fishingLineAttachEnd;
					if (a != null)
					{
						carriedLine.lineStart = a.position;
					}
					if (b != null)
					{
						carriedLine.lineEnd = b.position;
					}
				}
				carriedLine.UpdatePoints();
			}
		}
		catch
		{
		}
	}
}
