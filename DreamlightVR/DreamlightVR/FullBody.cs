using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Mdl.Avatar;
using Mdl.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

namespace DreamlightVR;

// First person: the character's body, posed by you. [View] BodyShown FullBody: you see the whole body from the
// character's eyes, its arms reaching your controllers, following your head. HandsOnly / HandAndForearm: only its
// hands, cut at the wrist or with the forearm up to the elbow (HandsCut) - the same body, the same arms and fingers,
// the rest of it not drawn.
//
// It is a clone. The game's own character is left exactly as the game drives it, drawn as shadow only
// (FirstPersonBody), so its shadow keeps its head and nothing the game reads (hand anchors, tools, the head the
// eye height comes from) is ever moved by the IK. What you see is our copy:
//  - a skeleton of plain transforms: only the bones the body's renderers use, the IK's bones and their parents up
//    to the character's visual root (no tools, items or scripts are copied);
//  - one skinned renderer per piece of the body, sharing the game's mesh and materials (no mesh data is copied;
//    the game's combined mesh can't be read, but drawing doesn't need that). The game builds the body as one
//    combined mesh (AvatarAppearance.combinedBody) and the head as another (combinedHead); outfit pieces it keeps
//    apart are separate renderers. Taken: every renderer with a bone outside the head and neck. Left out:
//    combinedHead and pieces skinned to the head only (hair, hats...), so the head is out of the view; the clone's
//    head bone is shrunk as well, for the part of the body mesh weighted to it.
// Every frame, before anything moves the game's bones (VRRig.BeforeRender), the clone takes the animated pose
// (CopyPose). After the hands are on the controllers (HeldItem), the IK bends the clone (Pose):
//  - the spine bends and the pelvis moves so the head sits under your eyes (lean, bend, crouch); the feet stay
//    where the game puts them (two-bone leg IK) unless the body moved further than a short step;
//  - each arm reaches the game's hand bone that HeldItem put on that side's controller (two-bone IK; the elbow
//    sits behind the hand along its long axis, the elbow a hinge as in the clips; turning the palm only twists the forearm) - a little
//    shoulder shrug for long reaches, the forearm stretching up to 15% when your arm is longer than the
//    character's); the wrist's roll goes onto the forearm's twist bone, so the forearm turns with the hand.
// In the game's menus the hands go where HeldItem would put them on the controllers.
// Tools in your right hand ([Hands] ToolsHand Right): the game holds tools in the character's left hand, so
// HeldItem puts that hand on your right controller drawn mirrored (a right hand), the tool mirrored with it. The
// clone is not mirrored: its own right arm reaches that drawn right hand. Every left / right arm, hand and finger
// bone of the rig is the exact mirror image of the other across the body's middle with its local z flipped
// (measured in the avatarFull prefab, .decomp/avatar/lr.py), so the drawn hand's pose converts exactly: the
// clone's right hand takes the mirrored left hand's turn with z flipped, and its fingers the left fingers' grip
// (local rotation (-x, -y, z, w), position (x, y, -z)).
// The clone's body turns on its own, smoothly after your headset (the game's character snaps round in steps).
// An outfit change (the game rebuilds its meshes) or a new character rebuilds the clone (checked once a second).
internal static class FullBody
{
	private sealed class Arm
	{
		public Transform Clavicle, Upper, Lower, Hand;
		// the game's hand bone (HeldItem puts it on the controller): the target
		public Transform GameHand;
		public bool Left;
		// where the hand sits on the forearm as animated (the forearm's local space)
		public Vector3 EndLocal;
		public Quaternion EndLocalRot;
		// the forearm's twist bone (bn_foreArm_twist_L/R_01)
		public List<Transform> Twist = new List<Transform>();
		// each finger's joints on the game's hand (Biped: Finger0 thumb, Finger1 index, Finger2 the other three;
		// [f, 0..2] = Fingerf, Fingerf1, Fingerf2), for the fingertip
		public Transform[,] GameFinger = new Transform[3, 3];
		// the other side's game fingers and this side's clone fingers (a converted hand takes their grip)
		public List<(Transform src, Transform dst)> OtherFingers = new List<(Transform, Transform)>();

		// this frame the hand is on a grabbed tool's handle
		public bool OnTool;
		// the thumb side of the hand (hand bone space, from where the finger bases sit) and the elbow's way
		public Vector3 Thumb;
		public bool HasThumb;
		public Vector3 PoleDir;
		public float NextLog;
		public int Logs;
		// the hand's long axis, wrist to knuckles (hand bone space, from where the finger bases sit)
		public Vector3 Knuckles = Vector3.left;
		// test: what the elbow's side came from, and how much
		public bool CueFromForearm;
		// the wrist's turn from thumb-up, followed without the jump at +-180
		public float Roll, RollAt;
		public bool HasRoll;
		// the upper arm's side of the hinge (0 = not known yet), how much the forearm cue is trusted now
		public int ZSign;
		public float CueTrust;
		// the forearm's way (elbow to wrist) the bent-wrist cue chose last
		public Vector3 ForeDir;
		public float ForeAt;
		public bool HasFore;
		public float TraceRoll, TraceAt;
		public float CueW;
		public bool HasPole;
	}

	private sealed class Leg
	{
		public Transform Thigh, Calf, Foot;
		// the game's foot bone (HeldItem sets it on the ground): the target
		public Transform GameFoot;
		public Vector3 EndLocal;
	}

	private sealed class Piece
	{
		public SkinnedMeshRenderer Src, Dst;
		public int BlendShapes;
		// full body off: the hands only (CutHands), on the same bones; null for a piece with no skin on the hands
		public SkinnedMeshRenderer Hands;
		public int HandShapes;
	}

	private const string ObjName = "DreamlightVR_Body";

	// how far the forearm may stretch past its length
	private const float MaxStretch = 1.15f;

	// how far (m, game scale) the body moves under your head before the feet come along
	private const float PlantedReach = 0.18f;

	// the most the spine bends (degrees)
	private const float MaxBend = 70f;

	private static Transform player;
	private static bool hooked;
	private static int logs;
	private static float checkAt;
	private static string signature;

	// the clone: its root (placed on the game's visual root), every copied bone with its game bone, the renderers
	private static GameObject cloneGo;
	private static Transform visualRoot;
	private static readonly List<(Transform game, Transform clone)> pairs = new List<(Transform, Transform)>();
	private static readonly Dictionary<IntPtr, Transform> cloneOf = new Dictionary<IntPtr, Transform>();
	private static readonly List<Piece> pieces = new List<Piece>();
	private static MaterialPropertyBlock block;
	private enum Drawn { Nothing, Whole, Hands }
	private static Drawn drawn;

	// the clone's bones the IK turns
	private static Transform pelvis, head, gameHead;
	private static readonly List<Transform> spine = new List<Transform>();
	private static Arm armL, armR;
	private static Leg legL, legR;
	private static bool built;
	private static bool posedCopy;
	// avatarFull (the visual root's child above the skeleton), the game's and the clone's: the body's turn
	private static Transform gameBody, bodyT;
	// the way the clone's body faces (flat, world) and the game's character
	private static Vector3 facing, gameFacing;
	private static bool hasFacing;

	// the body calibration (BodyCalibration, real metres) this frame: shoulder targets (world) and the shoulders'
	// half width, when the torso follows you
	private static bool calibrated, anchorOn;
	private static BodyCalibration.Body body;
	private static Vector3 shoulderL, shoulderR;
	private static float halfShoulders;
	private static int calLogs;

	// standing still: the body holds one pose instead of the game's idle animation (sway, breathing, fidgets) - all
	// bones but the fingers and the body's turn; blended in and out over a moment
	private static readonly List<int> holdIdx = new List<int>();
	private static Vector3[] holdPos = new Vector3[0];
	private static Quaternion[] holdRot = new Quaternion[0];
	private static float holdW, stillFor;
	private static NavMeshAgent agent;
	private const float HoldBlend = 0.3f;

	// the character's eyes relative to its head bone (up, forward): between its eye bones
	private static float eyeUp = 0.08f, eyeFwd = 0.08f;
	private static Transform gameEyeL, gameEyeR;

	// The view's eye height (EyeHeight), measured once while the character stands idle and then held: the eye bones
	// bob with every step and turn, and following them changed the world's scale (and so the eyes' near plane and the
	// shadow cascades) every frame - every shadow edge swam while you moved (shadow diag: scale 1.199-1.219 in 10 s).
	// Measured again only on a real change: the body built (character or outfit), the end of a loading screen, or
	// Match character size changed. The same in all three of [View] BodyShown, so the world's scale and the arms'
	// fit don't change with what is drawn (the hands were sized for the first-person spot's lower eye height).
	private static float eyeHeld;
	private static bool eyeHasHeld, eyeWanted = true;
	private static string eyeWhy = "first measure";
	private static bool lastCameraOn, eyeHooked;
	private const float EyeIdle = 1f;

	private static void RemeasureEyes(string why)
	{
		eyeWanted = true;
		eyeWhy = why;
	}

	private static void MatchSizeChanged(object sender, EventArgs e) => RemeasureEyes("Match character size changed");

	/// <summary>First person: the clone is built and posed (FirstPersonBody draws the game's character as shadow
	/// only; HeldItem keeps each hand on its own controller). What of it is drawn: Whole, else the hands (HandsOn).</summary>
	public static bool On => Game.FirstPerson && VRRig.Ready;

	/// <summary>[View] BodyShown FullBody: the whole clone is drawn.</summary>
	public static bool Whole => On && WholeChosen;

	private static bool WholeChosen => Plugin.BodyShown.Value == "FullBody";

	/// <summary>The character's hands are on the controllers and drawn (in play and in the game's menus; not in
	/// cutscenes): the whole body, or full body off its hands only.</summary>
	public static bool HandsOn => On && built && (HeldItem.Active || Game.InMenu);

	public static bool IsOurs(Transform t) => t != null && t.name.StartsWith(ObjName);

	/// <summary>The tip of the drawn index finger on the hand nearest that controller (world). The index is the
	/// finger Fingers bends with the trigger (Finger1, Finger11; its last joint Finger12 follows Finger11). The rig
	/// has no tip bone: the tip is past Finger12 by Finger12's own offset from Finger11 again. Read on our drawn copy
	/// (the game's own bones are animated over until the copy takes them); a joint the copy doesn't have is placed
	/// from the game's rig. False when no hands are drawn; why says why.</summary>
	public static bool IndexTip(Vector3 controller, out Vector3 tip, out string why)
	{
		tip = default;
		if (!HandsOn || armL == null || armR == null || armL.Hand == null || armR.Hand == null)
		{
			why = !On ? "not first person" : !built ? "the drawn body isn't built" : (armL == null || armR == null) ? "no arms" : "the hands aren't on the controllers (cutscene?)";
			return false;
		}
		Arm a = Nearest(controller);
		Vector3[] ends = FingerEnds(a);
		if (ends == null)
		{
			why = "the " + (a.Left ? "left" : "right") + " hand has no index joints";
			return false;
		}
		tip = ends[1];
		why = null;
		return true;
	}

	private static Arm Nearest(Vector3 controller) =>
		(armL.Hand.position - controller).sqrMagnitude <= (armR.Hand.position - controller).sqrMagnitude ? armL : armR;

	// each finger's tip on the drawn hand (thumb, index, the others), world; null without the index joints
	private static Vector3[] FingerEnds(Arm a)
	{
		Vector3[] ends = new Vector3[3];
		for (int f = 0; f < 3; f++)
		{
			Transform g1 = a.GameFinger[f, 1], g2 = a.GameFinger[f, 2];
			Transform mid = g1 != null && cloneOf.TryGetValue(g1.Pointer, out Transform c1) ? c1 : null;
			if (mid == null || g2 == null)
			{
				if (f == 1)
				{
					return null;
				}
				continue;
			}
			Vector3 end = cloneOf.TryGetValue(g2.Pointer, out Transform c2) ? c2.position : mid.TransformPoint(g2.localPosition);
			ends[f] = end + (end - mid.position);
		}
		// the index: measured on the skin when it could be
		int side = a.Left ? 0 : 1;
		if (tipBone[side] != null && !tipBone[side].WasCollected)
		{
			ends[1] = tipBone[side].TransformPoint(tipLocal[side]);
		}
		return ends;
	}

	private static bool TipFromMesh(Arm a) => tipBone[a.Left ? 0 : 1] != null && !tipBone[a.Left ? 0 : 1].WasCollected;

	/// <summary>For the log: which hand and joints the fingertip of that controller uses, and each finger's tip in
	/// the controller's axes (real metres).</summary>
	public static string DescribeFingers(Vector3 controller, Transform aim)
	{
		if (armL == null || armR == null || armL.Hand == null || armR.Hand == null)
		{
			return "no arms";
		}
		Arm a = Nearest(controller);
		Vector3[] ends = FingerEnds(a);
		Transform g1 = a.GameFinger[1, 1], g2 = a.GameFinger[1, 2];
		string s = "the drawn " + (a.Left ? "left" : "right") + " hand (" + a.Hand.name + "), index joints " + (g1 != null ? g1.name : "?")
			+ " > " + (g2 != null ? g2.name : "?") + (g2 != null && cloneOf.ContainsKey(g2.Pointer) ? "" : " (last joint placed from the game's rig)")
			+ (TipFromMesh(a) ? ", index tip from the mesh (on " + tipBone[a.Left ? 0 : 1].name + ")" : ", index tip estimated past the last joint");
		if (TipFromMesh(a) && g1 != null && g2 != null && cloneOf.TryGetValue(g1.Pointer, out Transform m1))
		{
			Vector3 e = cloneOf.TryGetValue(g2.Pointer, out Transform m2) ? m2.position : m1.TransformPoint(g2.localPosition);
			s += " (the estimate would be " + aim.InverseTransformPoint(e + (e - m1.position)).ToString("F3") + ")";
		}
		if (ends != null)
		{
			string[] names = { "thumb", "index", "others" };
			for (int f = 0; f < 3; f++)
			{
				s += "; " + names[f] + " tip " + aim.InverseTransformPoint(ends[f]).ToString("F3");
			}
		}
		return s;
	}

	public static void Tick()
	{
		if (VRRig.I != null && !hooked)
		{
			// after HeldItem.Place (it hooks in an earlier step)
			hooked = true;
			VRRig.PoseUpdated += Pose;
		}
		if (Game.PlayerRoot != player)
		{
			player = Game.PlayerRoot;
			Destroy("the player changed");
		}
		if (!eyeHooked)
		{
			eyeHooked = true;
			Plugin.MatchCharacterSize.SettingChanged += MatchSizeChanged;
		}
		if (built && HandsCut != cutAt)
		{
			// hands only <-> hand and forearm
			CutHands();
		}
		if (Game.CameraOn != lastCameraOn)
		{
			lastCameraOn = Game.CameraOn;
			if (lastCameraOn)
			{
				RemeasureEyes("a loading screen ended");
			}
		}
		if (!On)
		{
			Show(Drawn.Nothing);
			return;
		}
		if (built && (cloneGo == null || cloneGo.WasCollected || visualRoot == null || visualRoot.WasCollected))
		{
			// the scene went, or the character's visual
			Destroy(cloneGo == null || cloneGo.WasCollected ? "the clone went" : "the character's visual went");
		}
		if (!Game.CameraOn)
		{
			// Not built (or built again) while the game's camera is off: at load-in the loading screen is still up while
			// you already stand in the world, and the game holds the character turned away in its spawn pose. A body
			// built then measured that pose and folded the arms (log: built during "Menu on ... camera False"). The
			// camera coming back is the end of the loading screen; an existing body stays as it is meanwhile.
			if (!built && !waitLogged)
			{
				waitLogged = true;
				Plugin.L.LogInfo("Full body: waiting for the game's camera (loading screen) before building");
			}
			return;
		}
		if (Time.unscaledTime < checkAt)
		{
			return;
		}
		checkAt = Time.unscaledTime + 1f;
		try
		{
			string sig = Signature();
			if (sig == null)
			{
				return;
			}
			if (!built || sig != signature)
			{
				LogRebuild();
				Destroy(null);
				signature = sig;
				Build();
			}
		}
		catch (Exception ex)
		{
			Log("building the body failed: " + ex.Message);
			Destroy(null);
		}
	}

	// ---------- the game's character ----------

	// The game's visual root: the lowest transform holding both the body renderer and the hand bones.
	private static Transform FindVisualRoot(SkinnedMeshRenderer body, Transform hand)
	{
		for (Transform t = hand; t != null; t = t.parent)
		{
			if (body.transform.IsChildOf(t))
			{
				return t;
			}
		}
		return null;
	}

	private static AvatarAppearance Appearance()
	{
		if (player == null)
		{
			return null;
		}
		AvatarAppearance a = player.GetComponentInChildren<AvatarAppearance>(true);
		if (a == null && HeldItem.HandBone != null)
		{
			a = HeldItem.HandBone.GetComponentInParent<AvatarAppearance>();
		}
		return a;
	}

	// What the clone is made from: every skinned renderer under the visual root and its mesh. A change (outfit,
	// new character) rebuilds the clone.
	private static string Signature()
	{
		AvatarAppearance app = Appearance();
		Transform hand = HeldItem.HandBone;
		if (app == null || hand == null || HeldItem.OtherHandBone == null)
		{
			return null;
		}
		SkinnedMeshRenderer body = app.combinedBody;
		if (body == null || body.sharedMesh == null)
		{
			return null;
		}
		Transform root = FindVisualRoot(body, hand);
		if (root == null)
		{
			return null;
		}
		System.Text.StringBuilder sb = new System.Text.StringBuilder();
		sigNamesNow.Clear();
		sb.Append(root.Pointer.ToInt64()).Append(';');
		foreach (SkinnedMeshRenderer r in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
		{
			if (IsBodyPiece(r))
			{
				sb.Append(r.Pointer.ToInt64()).Append(':').Append(r.sharedMesh.Pointer.ToInt64()).Append(';');
				sigNamesNow.Add(r.name + " (" + r.sharedMesh.name + ")");
			}
		}
		return sb.ToString();
	}

	// Why the clone is built again: the body pieces that came or went since the last build, and what the game is
	// doing right then.
	private static readonly List<string> sigNamesNow = new List<string>();
	private static readonly List<string> sigNamesBuilt = new List<string>();
	private static int rebuildLogs;
	private static int destroyLogs;
	private static bool waitLogged;

	private static void LogRebuild()
	{
		if (built && rebuildLogs++ < 20)
		{
			List<string> added = sigNamesNow.FindAll(n => !sigNamesBuilt.Contains(n));
			List<string> gone = sigNamesBuilt.FindAll(n => !sigNamesNow.Contains(n));
			Tool eq = null;
			try
			{
				eq = Game.LocalPlayer?.Toolbox?.EquippedTool;
			}
			catch
			{
			}
			Plugin.L.LogInfo("Full body: building again - added: " + (added.Count > 0 ? string.Join(", ", added) : "none")
				+ "; gone: " + (gone.Count > 0 ? string.Join(", ", gone) : "none")
				+ "; held item " + HeldItem.HeldName + ", equipped " + (eq != null ? eq.GetIl2CppType().Name + (eq.IsEquippingTool ? " (equipping)" : "") + (eq.IsUsingTool ? " (in use)" : "") : "none")
				+ ", busy " + HeldItem.PlayerBusy() + ", item hand " + (HeldItem.HandBone != null ? HeldItem.HandBone.name : "none"));
		}
		sigNamesBuilt.Clear();
		sigNamesBuilt.AddRange(sigNamesNow);
	}

	// A skinned renderer that belongs to the body: drawn, not our own hands, not something held, not a tool (the
	// fishing rod's mesh hangs under avatarFull/root_rod). Only these are drawn by the clone, and only a change in
	// these builds it again: a tool coming out mid-animation would otherwise rebuild it from the take-out pose.
	private static string EquippedName()
	{
		try
		{
			Tool eq = Game.LocalPlayer?.Toolbox?.EquippedTool;
			return eq != null ? eq.GetIl2CppType().Name + (eq.IsEquippingTool ? " (equipping)" : "") : "none";
		}
		catch
		{
			return "?";
		}
	}

	private static bool IsBodyPiece(SkinnedMeshRenderer r)
	{
		return r != null && r.enabled && r.sharedMesh != null && !HeldItem.InHands(r.transform)
			&& r.GetComponentInParent<Tool>() == null;
	}

	// ---------- building the clone ----------

	private static void Build()
	{
		AvatarAppearance app = Appearance();
		SkinnedMeshRenderer body = app.combinedBody;
		SkinnedMeshRenderer headMesh = app.combinedHead;
		Transform h1 = HeldItem.HandBone, h2 = HeldItem.OtherHandBone;
		Transform gameLH = HeldItem.IsLeftBone(h1) ? h1 : h2;
		Transform gameRH = HeldItem.IsLeftBone(h1) ? h2 : h1;
		visualRoot = FindVisualRoot(body, h1);
		if (visualRoot == null)
		{
			Log("no visual root above " + Util.Path(h1));
			return;
		}
		// the game's skeleton parts the IK needs
		Transform gPelvis = null;
		for (Transform t = gameLH.parent; t != null; t = t.parent)
		{
			string n = t.name.ToLowerInvariant();
			if (n.Contains("pelvis") || n.Contains("hips"))
			{
				gPelvis = t;
				break;
			}
		}
		gameHead = null;
		if (gPelvis != null)
		{
			foreach (Transform t in gPelvis.GetComponentsInChildren<Transform>(true))
			{
				string n = t.name.ToLowerInvariant();
				if (n.EndsWith(" head") || n == "head" || n.EndsWith("_head"))
				{
					gameHead = t;
					break;
				}
			}
		}
		if (gPelvis == null || gameHead == null || gameHead.parent == null)
		{
			Log("no pelvis / head bone above " + Util.Path(gameLH));
			return;
		}
		Transform gNeck = gameHead.parent;
		// the pieces: every enabled skinned renderer with a bone outside the head and neck
		List<SkinnedMeshRenderer> take = new List<SkinnedMeshRenderer>();
		List<string> taken = new List<string>(), left = new List<string>();
		foreach (SkinnedMeshRenderer r in visualRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false))
		{
			if (!IsBodyPiece(r))
			{
				continue;
			}
			if (headMesh != null && r.Pointer == headMesh.Pointer)
			{
				left.Add(r.name + " (the head)");
				continue;
			}
			bool beyondHead = false;
			Il2CppReferenceArray<Transform> bs = r.bones;
			if (bs != null)
			{
				foreach (Transform b in bs)
				{
					if (b != null && b.Pointer != gNeck.Pointer && b.Pointer != gameHead.Pointer && !b.IsChildOf(gameHead))
					{
						beyondHead = true;
						break;
					}
				}
			}
			if (!beyondHead)
			{
				left.Add(r.name + " (on the head)");
				continue;
			}
			take.Add(r);
			taken.Add(r.name + " (" + (bs != null ? bs.Length : 0) + " bones)");
		}
		if (take.Count == 0)
		{
			Log("nothing to clone under " + Util.Path(visualRoot));
			return;
		}
		cloneGo = new GameObject(ObjName);
		cloneOf.Clear();
		pairs.Clear();
		pieces.Clear();
		cloneOf[visualRoot.Pointer] = cloneGo.transform;
		// the bones: every bone the pieces use, the IK's chains, and their parents
		foreach (SkinnedMeshRenderer r in take)
		{
			foreach (Transform b in r.bones)
			{
				CloneOf(b);
			}
			CloneOf(r.rootBone);
		}
		foreach (Transform t in new[] { gameLH, gameRH, gameHead })
		{
			CloneOf(t);
		}
		foreach (Transform g in gPelvis.GetComponentsInChildren<Transform>(true))
		{
			string n = g.name.ToLowerInvariant();
			if (n.EndsWith("foot") || n.StartsWith("bn_forearm_twist"))
			{
				CloneOf(g);
			}
		}
		// the renderers
		foreach (SkinnedMeshRenderer r in take)
		{
			GameObject go = new GameObject(ObjName + "_" + r.name);
			go.layer = r.gameObject.layer;
			go.transform.SetParent(cloneGo.transform, false);
			SkinnedMeshRenderer d = go.AddComponent<SkinnedMeshRenderer>();
			Transform[] mapped = new Transform[r.bones.Length];
			for (int i = 0; i < mapped.Length; i++)
			{
				mapped[i] = CloneOf(r.bones[i]);
			}
			d.sharedMesh = r.sharedMesh;
			d.bones = new Il2CppReferenceArray<Transform>(mapped);
			d.rootBone = CloneOf(r.rootBone);
			d.sharedMaterials = r.sharedMaterials;
			d.localBounds = r.localBounds;
			d.updateWhenOffscreen = true;
			d.shadowCastingMode = ShadowCastingMode.Off;
			d.receiveShadows = r.receiveShadows;
			d.lightProbeUsage = r.lightProbeUsage;
			d.reflectionProbeUsage = r.reflectionProbeUsage;
			d.probeAnchor = r.probeAnchor != null ? r.probeAnchor : r.rootBone;
			d.renderingLayerMask = r.renderingLayerMask;
			d.forceRenderingOff = true;
			pieces.Add(new Piece { Src = r, Dst = d, BlendShapes = r.sharedMesh.blendShapeCount });
		}
		// the IK's chains on the clone
		gameBody = bodyT = null;
		for (Transform g = gameLH; g != null && g.parent != null; g = g.parent)
		{
			if (g.parent.Pointer == visualRoot.Pointer)
			{
				gameBody = g;
				bodyT = CloneOf(g);
				break;
			}
		}
		hasFacing = false;
		armL = MakeArm(gameLH, true);
		armR = MakeArm(gameRH, false);
		SplitFingers();
		CutHands();
		OtherFingers(armL, gameRH);
		OtherFingers(armR, gameLH);
		gameEyeL = gameEyeR = null;
		foreach (Transform t in gameHead.GetComponentsInChildren<Transform>(true))
		{
			if (t.name == "bn_eye_L_01")
			{
				gameEyeL = t;
			}
			else if (t.name == "bn_eye_R_01")
			{
				gameEyeR = t;
			}
		}
		pelvis = CloneOf(gPelvis);
		head = CloneOf(gameHead);
		spine.Clear();
		for (Transform g = gameHead.parent; g != null && g.Pointer != gPelvis.Pointer; g = g.parent)
		{
			spine.Insert(0, CloneOf(g));
		}
		legL = legR = null;
		foreach (Transform g in gPelvis.GetComponentsInChildren<Transform>(true))
		{
			string n = g.name.ToLowerInvariant();
			if (!n.EndsWith("foot") || g.parent == null || g.parent.parent == null)
			{
				continue;
			}
			Leg leg = new Leg { Foot = CloneOf(g), Calf = CloneOf(g.parent), Thigh = CloneOf(g.parent.parent), GameFoot = g };
			if (n.EndsWith("l foot") && legL == null)
			{
				legL = leg;
			}
			else if (n.EndsWith("r foot") && legR == null)
			{
				legR = leg;
			}
		}
		holdIdx.Clear();
		Transform cLH = CloneOf(gameLH), cRH = CloneOf(gameRH);
		for (int i = 0; i < pairs.Count; i++)
		{
			Transform c = pairs[i].clone;
			if ((c != cLH && c.IsChildOf(cLH)) || (c != cRH && c.IsChildOf(cRH)) || c == bodyT)
			{
				continue;
			}
			holdIdx.Add(i);
		}
		FindRest();
		holdPos = new Vector3[pairs.Count];
		holdRot = new Quaternion[pairs.Count];
		holdW = 0f;
		stillFor = 0f;
		try
		{
			// the game's walking agent (the stick sets its velocity)
			agent = Game.LocalPlayer != null ? Game.LocalPlayer.Agent : player.GetComponentInChildren<NavMeshAgent>(true);
		}
		catch
		{
			agent = null;
		}
		built = true;
		drawn = Drawn.Nothing;
		RemeasureEyes("the body was built (character or outfit)");
		Plugin.L.LogInfo("Full body: clone of " + Util.Path(visualRoot) + " with " + pairs.Count + " bones; drawn: " + string.Join(", ", taken)
			+ "; left out: " + (left.Count == 0 ? "nothing" : string.Join(", ", left)) + "; spine " + string.Join(" > ", spine.ConvertAll(t => t.name))
			+ ", legs " + (legL != null ? "L" : "-") + (legR != null ? "R" : "-") + ", forearm twist bones " + armL.Twist.Count + " / " + armR.Twist.Count
			+ ", fingers " + armL.OtherFingers.Count + " / " + armR.OtherFingers.Count + ", thumb " + (armL.HasThumb ? "L" : "-") + (armR.HasThumb ? "R" : "-")
			+ ", eyes " + (gameEyeL != null && gameEyeR != null ? "yes" : "no") + ", body turn " + (gameBody != null ? gameBody.name : "-")
			+ "; built in a menu " + Game.InMenu + ", cutscene " + Game.CutsceneOn + ", equipped " + EquippedName());
	}

	// The rig has one bone for the middle, ring and little fingers (Finger2) beside the index (Finger1); some skin
	// between them is on both, so with the index straight and the others closed it stretches across. The clone draws
	// its own copy of each mesh with that cut: a vertex on both goes wholly to the finger it is mostly on (the same
	// joint of it: Finger1 / 11 / 12 <-> Finger2 / 21 / 22). The game's character keeps its mesh.
	private static readonly List<Mesh> ownMeshes = new List<Mesh>();

	/// <summary>The drawn body's fingers move apart freely (its meshes were split, SplitFingers).</summary>
	public static bool FingersSplit => On && built && ownMeshes.Count > 0;

	// The index fingertip of each drawn hand (0 left, 1 right), from its skin: the vertices that move mostly with the
	// index's last skinned joint (Finger12 if the mesh is skinned to it, else Finger11), in that joint's space; the
	// tip is the middle of the furthest of them along the finger (within 4 mm of the furthest one).
	private static readonly Transform[] tipBone = new Transform[2];
	private static readonly Vector3[] tipLocal = new Vector3[2];
	private static readonly int[] tipVerts = new int[2];

	private static void MeasureIndexTips(string piece, BoneWeight[] bw, Vector3[] vpos, int[,,] slot, Il2CppStructArray<Matrix4x4> bpose, Transform rt,
		Il2CppReferenceArray<Transform> cb)
	{
		try
		{
			for (int side = 0; side < 2; side++)
			{
				for (int c = 2; c >= 1; c--)
				{
					int k = slot[side, 0, c];
					if (k < 0 || cb[k] == null)
					{
						continue;
					}
					List<Vector3> pts = new List<Vector3>();
					for (int v = 0; v < bw.Length && v < vpos.Length; v++)
					{
						if (Strongest(bw[v]) == k)
						{
							pts.Add(bpose != null ? bpose[k].MultiplyPoint3x4(vpos[v]) : cb[k].InverseTransformPoint(rt.TransformPoint(vpos[v])));
						}
					}
					if (pts.Count < 10)
					{
						continue;
					}
					if (pts.Count > tipVerts[side])
					{
						Vector3 sum = Vector3.zero;
						foreach (Vector3 q in pts)
						{
							sum += q;
						}
						// along the finger: from the joint to the middle of its skin
						Vector3 along = (sum / pts.Count).normalized;
						float far = float.MinValue;
						foreach (Vector3 q in pts)
						{
							far = Mathf.Max(far, Vector3.Dot(q, along));
						}
						Vector3 end = Vector3.zero;
						int n = 0;
						foreach (Vector3 q in pts)
						{
							if (Vector3.Dot(q, along) > far - 0.004f)
							{
								end += q;
								n++;
							}
						}
						tipBone[side] = cb[k];
						tipLocal[side] = end / n;
						tipVerts[side] = pts.Count;
						Plugin.L.LogInfo("Fingertip from the mesh (" + piece + "): " + (side == 0 ? "left" : "right") + " index tip " + tipLocal[side].ToString("F3")
							+ " in " + cb[k].name + "'s space (" + pts.Count + " vertices on it, " + n + " at the far end, " + (bpose != null ? "bind pose" : "measured") + ")");
					}
					break;
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Fingertip from the mesh: " + ex.Message);
		}
	}

	private static int Strongest(BoneWeight w)
	{
		int b = w.boneIndex0;
		float m = w.weight0;
		if (w.weight1 > m)
		{
			b = w.boneIndex1;
			m = w.weight1;
		}
		if (w.weight2 > m)
		{
			b = w.boneIndex2;
			m = w.weight2;
		}
		return w.weight3 > m ? w.boneIndex3 : b;
	}

	private static void SplitFingers()
	{
		foreach (Mesh m in ownMeshes)
		{
			if (m != null && !m.WasCollected)
			{
				UnityEngine.Object.Destroy(m);
			}
		}
		ownMeshes.Clear();
		tipBone[0] = tipBone[1] = null;
		tipVerts[0] = tipVerts[1] = 0;
		string[] idx = { "Finger1", "Finger11", "Finger12" }, mid = { "Finger2", "Finger21", "Finger22" };
		List<string> notes = new List<string>();
		foreach (Piece p in pieces)
		{
			try
			{
				Mesh m = p.Dst.sharedMesh;
				Il2CppReferenceArray<Transform> bones = p.Src.bones;
				if (m == null || bones == null)
				{
					continue;
				}
				// slot of each joint, per side: [side, chain(0 index / 1 middle), joint]
				int[,,] slot = new int[2, 2, 3];
				bool any = false;
				for (int a = 0; a < 2; a++)
				{
					for (int b = 0; b < 2; b++)
					{
						for (int c = 0; c < 3; c++)
						{
							slot[a, b, c] = -1;
						}
					}
				}
				for (int k = 0; k < bones.Length; k++)
				{
					Transform t = bones[k];
					if (t == null)
					{
						continue;
					}
					string n = t.name;
					int side = n.Contains(" L ") ? 0 : (n.Contains(" R ") ? 1 : -1);
					if (side < 0)
					{
						continue;
					}
					for (int c = 0; c < 3; c++)
					{
						if (n.EndsWith(" " + idx[c]))
						{
							slot[side, 0, c] = k;
							any = true;
						}
						else if (n.EndsWith(" " + mid[c]))
						{
							slot[side, 1, c] = k;
							any = true;
						}
					}
				}
				if (!any)
				{
					continue;
				}
				Il2CppStructArray<BoneWeight> bw;
				Vector3[] vpos;
				Mesh measured = null;
				string how = "";
				if (m.isReadable)
				{
					bw = m.boneWeights;
					vpos = m.vertices;
				}
				else if (!CopyShapes(p) || !Measure(p.Dst, out measured, out bw, out vpos, out how))
				{
					notes.Add(p.Src.name + ": mesh '" + m.name + "' can't be read, measuring failed (" + how + ")");
					continue;
				}
				// each finger's line (its 3 joints and the tip past them) in the vertices' space: the mesh as modelled
				// (bind poses) or as baked now (the clone's bones)
				Vector3[,,] line = new Vector3[2, 2, 4];
				bool[] hasLine = new bool[2];
				Il2CppStructArray<Matrix4x4> bpose = measured != null ? null : m.bindposes;
				Transform rt = p.Dst.transform;
				Il2CppReferenceArray<Transform> cb = p.Dst.bones;
				for (int side = 0; side < 2; side++)
				{
					hasLine[side] = true;
					for (int ch = 0; ch < 2; ch++)
					{
						for (int c = 0; c < 3; c++)
						{
							int k = slot[side, ch, c];
							if (k < 0)
							{
								hasLine[side] = false;
								continue;
							}
							line[side, ch, c] = bpose != null ? bpose[k].inverse.MultiplyPoint3x4(Vector3.zero) : rt.InverseTransformPoint(cb[k].position);
						}
						line[side, ch, 3] = line[side, ch, 2] + (line[side, ch, 2] - line[side, ch, 1]);
					}
				}
				int mixed = 0, moved = 0;
				// test: the skin round the hands before and after, for .decomp/avatar (ddvvr_fingers_<piece>.csv)
				BoneWeight[] before = new BoneWeight[bw.Length];
				for (int v = 0; v < bw.Length; v++)
				{
					before[v] = bw[v];
				}
				MeasureIndexTips(p.Src.name, before, vpos, slot, bpose, rt, cb);
				for (int v = 0; v < bw.Length; v++)
				{
					BoneWeight w = bw[v];
					int[] bi = { w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3 };
					float[] ww = { w.weight0, w.weight1, w.weight2, w.weight3 };
					for (int side = 0; side < 2; side++)
					{
						float[] on = new float[2];
						for (int j = 0; j < 4; j++)
						{
							for (int ch = 0; ch < 2; ch++)
							{
								for (int c = 0; c < 3; c++)
								{
									if (ww[j] > 0f && bi[j] == slot[side, ch, c])
									{
										on[ch] += ww[j];
									}
								}
							}
						}
						if (on[0] <= 0f && on[1] <= 0f)
						{
							continue;
						}
						// the finger it sits on, when clearly nearer one finger than the other; else the one it is
						// mostly skinned to
						int keep = on[1] >= on[0] ? 1 : 0;
						if (hasLine[side] && vpos != null && v < vpos.Length)
						{
							float d0 = ToLine(vpos[v], line, side, 0), d1 = ToLine(vpos[v], line, side, 1);
							if (d0 < 0.7f * d1)
							{
								keep = 0;
							}
							else if (d1 < 0.7f * d0)
							{
								keep = 1;
							}
						}
						int drop = 1 - keep;
						if (on[drop] <= 0f)
						{
							continue;
						}
						if (on[0] <= 0f || on[1] <= 0f)
						{
							moved++;
						}
						for (int j = 0; j < 4; j++)
						{
							for (int c = 0; c < 3; c++)
							{
								if (ww[j] > 0f && bi[j] == slot[side, drop, c] && slot[side, keep, c] >= 0)
								{
									bi[j] = slot[side, keep, c];
								}
							}
						}
						mixed++;
					}
					// the same bone twice now: one slot with both weights
					for (int j = 0; j < 4; j++)
					{
						for (int k = j + 1; k < 4; k++)
						{
							if (ww[k] > 0f && bi[k] == bi[j])
							{
								ww[j] += ww[k];
								ww[k] = 0f;
							}
						}
					}
					w.boneIndex0 = bi[0];
					w.boneIndex1 = bi[1];
					w.boneIndex2 = bi[2];
					w.boneIndex3 = bi[3];
					w.weight0 = ww[0];
					w.weight1 = ww[1];
					w.weight2 = ww[2];
					w.weight3 = ww[3];
					bw[v] = w;
				}
				int fused = BlendFused(bw, (measured ?? m).triangles, slot);
				DumpHands(p.Src.name, bones, before, bw, vpos, bpose, rt, cb, measured ?? m);
				if (fused > 0)
				{
					how += ", fingers fused past the knuckles: " + fused + " vertices blended";
				}
				if (mixed == 0 && fused == 0)
				{
					notes.Add(p.Src.name + ": no skin on both" + how);
					if (measured != null)
					{
						UnityEngine.Object.Destroy(measured);
					}
					continue;
				}
				Mesh own = measured ?? UnityEngine.Object.Instantiate(m);
				own.name = m.name + " (fingers split)";
				own.boneWeights = bw;
				ownMeshes.Add(own);
				p.Dst.sharedMesh = own;
				if (measured != null)
				{
					// the shape keys are baked in as they are now
					p.BlendShapes = 0;
				}
				notes.Add(p.Src.name + ": " + mixed + " vertices split (" + moved + " of them wholly on the other finger)" + how);
			}
			catch (Exception ex)
			{
				notes.Add(p.Src.name + ": failed (" + ex.Message + ")");
			}
		}
		Log("fingers split from the index: " + (notes.Count == 0 ? "no mesh on the finger bones" : string.Join("; ", notes)));
	}

	// ---------- hands only / hand and forearm ----------

	/// <summary>How much of the forearm is drawn with each hand, from the wrist: 0 = the hand only ([View] BodyShown
	/// HandsOnly), 1 = up to the elbow (HandAndForearm).</summary>
	private static float HandsCut => Plugin.BodyShown.Value == "HandsOnly" ? 0f : 1f;

	// the cut the hands' meshes have now
	private static float cutAt = -1f;

	private static readonly List<Mesh> handMeshes = new List<Mesh>();

	// Each piece with skin on the hands gets a second renderer on the same bones that draws only the triangles of the
	// hands, the fingers and the forearm up to HandsCut: what BodyShown HandsOnly / HandAndForearm shows. Its mesh is a
	// copy of the piece's (the finger split's own copy, else a readable or measured one) with the other triangles
	// left out. Cut again when BodyShown changes between the two.
	private static void CutHands()
	{
		cutAt = HandsCut;
		foreach (Piece p in pieces)
		{
			if (p.Hands != null && !p.Hands.WasCollected)
			{
				UnityEngine.Object.Destroy(p.Hands.gameObject);
			}
			p.Hands = null;
			p.HandShapes = 0;
		}
		drawn = Drawn.Nothing;
		foreach (Mesh m in handMeshes)
		{
			if (m != null && !m.WasCollected)
			{
				UnityEngine.Object.Destroy(m);
			}
		}
		handMeshes.Clear();
		List<string> notes = new List<string>();
		foreach (Piece p in pieces)
		{
			try
			{
				string note = CutHands(p);
				if (note != null)
				{
					notes.Add(p.Src.name + ": " + note);
				}
			}
			catch (Exception ex)
			{
				notes.Add(p.Src.name + ": failed (" + ex.Message + ")");
			}
		}
		Log("hands (forearm " + cutAt.ToString("0.##") + " of its length): " + (notes.Count == 0 ? "no piece on the hands" : string.Join("; ", notes)));
	}

	private static string CutHands(Piece p)
	{
		Il2CppReferenceArray<Transform> cb = p.Dst.bones;
		Mesh m = p.Dst.sharedMesh;
		if (cb == null || m == null)
		{
			return null;
		}
		// each bone: 2 = a hand or a finger, 1 = a forearm or its twist bone, 0 = the rest; and which arm
		int nb = cb.Length;
		int[] kind = new int[nb];
		Arm[] armOf = new Arm[nb];
		int[] handIdx = { -1, -1 }, lowerIdx = { -1, -1 };
		bool any = false;
		for (int k = 0; k < nb; k++)
		{
			Transform t = cb[k];
			if (t == null)
			{
				continue;
			}
			for (int a = 0; a < 2; a++)
			{
				Arm arm = a == 0 ? armL : armR;
				if (t == arm.Hand || t.IsChildOf(arm.Hand))
				{
					kind[k] = 2;
					armOf[k] = arm;
					any = true;
					if (t == arm.Hand)
					{
						handIdx[a] = k;
					}
				}
				else if (t == arm.Lower || arm.Twist.Contains(t))
				{
					kind[k] = 1;
					armOf[k] = arm;
					if (t == arm.Lower)
					{
						lowerIdx[a] = k;
					}
				}
			}
		}
		if (!any)
		{
			return null;
		}
		Mesh src = m;
		string how = "";
		if (!m.isReadable)
		{
			if (!Measure(p.Dst, out src, out Il2CppStructArray<BoneWeight> _, out Vector3[] _, out how))
			{
				return "mesh '" + m.name + "' can't be read, measuring failed (" + how + ")";
			}
		}
		Il2CppStructArray<BoneWeight> bw = src.boneWeights;
		Vector3[] vpos = src.vertices;
		Il2CppStructArray<Matrix4x4> bind = src.bindposes;
		if (bw == null || vpos == null || bw.Length != vpos.Length)
		{
			if (src != m)
			{
				UnityEngine.Object.Destroy(src);
			}
			return "no skin weights";
		}
		// the wrist and the elbow in the mesh's space (from the bind poses), per arm
		Vector3[] wrist = new Vector3[2], elbow = new Vector3[2];
		bool[] hasLine = new bool[2];
		for (int a = 0; a < 2; a++)
		{
			if (handIdx[a] >= 0 && lowerIdx[a] >= 0 && bind != null && bind.Length == nb)
			{
				wrist[a] = bind[handIdx[a]].inverse.MultiplyPoint3x4(Vector3.zero);
				elbow[a] = bind[lowerIdx[a]].inverse.MultiplyPoint3x4(Vector3.zero);
				hasLine[a] = (elbow[a] - wrist[a]).sqrMagnitude > 1e-8f;
			}
		}
		int n = vpos.Length;
		bool[] keep = new bool[n];
		for (int v = 0; v < n; v++)
		{
			BoneWeight w = bw[v];
			int[] bi = { w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3 };
			float[] ww = { w.weight0, w.weight1, w.weight2, w.weight3 };
			float hand = 0f, arm = 0f;
			int side = -1;
			for (int j = 0; j < 4; j++)
			{
				if (ww[j] <= 0f || bi[j] < 0 || bi[j] >= nb || kind[bi[j]] == 0)
				{
					continue;
				}
				if (kind[bi[j]] == 2)
				{
					hand += ww[j];
				}
				arm += ww[j];
				side = armOf[bi[j]] == armL ? 0 : 1;
			}
			if (hand >= 0.5f)
			{
				keep[v] = true;
			}
			else if (arm >= 0.5f && side >= 0 && hasLine[side] && HandsCut > 0f)
			{
				// along the forearm from the wrist (0) to the elbow (1)
				Vector3 along = elbow[side] - wrist[side];
				keep[v] = Vector3.Dot(vpos[v] - wrist[side], along) / along.sqrMagnitude <= HandsCut;
			}
		}
		Mesh cut = src != m ? src : UnityEngine.Object.Instantiate(m);
		cut.name = m.name + " (hands)";
		int kept = 0, total = 0;
		int subs = cut.subMeshCount;
		int[][] allTri = new int[subs][];
		List<int>[] mine = new List<int>[subs];
		for (int sm = 0; sm < subs; sm++)
		{
			int[] tri = cut.GetTriangles(sm);
			allTri[sm] = tri;
			mine[sm] = new List<int>();
			for (int i = 0; i + 2 < tri.Length; i += 3)
			{
				total++;
				if (keep[tri[i]] && keep[tri[i + 1]] && keep[tri[i + 2]])
				{
					mine[sm].Add(tri[i]);
					mine[sm].Add(tri[i + 1]);
					mine[sm].Add(tri[i + 2]);
					kept++;
				}
			}
		}
		if (kept == 0)
		{
			UnityEngine.Object.Destroy(cut);
			return "no triangles on the hands";
		}
		string capped = CapCut(cut, vpos, allTri, mine, wrist, elbow, hasLine);
		for (int sm = 0; sm < subs; sm++)
		{
			cut.SetTriangles(mine[sm].ToArray(), sm);
		}
		how += capped;
		handMeshes.Add(cut);
		SkinnedMeshRenderer d = p.Dst;
		GameObject go = new GameObject(d.gameObject.name + "_Hands");
		go.layer = d.gameObject.layer;
		go.transform.SetParent(cloneGo.transform, false);
		SkinnedMeshRenderer h = go.AddComponent<SkinnedMeshRenderer>();
		h.sharedMesh = cut;
		h.bones = cb;
		h.rootBone = d.rootBone;
		h.sharedMaterials = d.sharedMaterials;
		h.localBounds = d.localBounds;
		h.updateWhenOffscreen = true;
		h.shadowCastingMode = ShadowCastingMode.Off;
		h.receiveShadows = d.receiveShadows;
		h.lightProbeUsage = d.lightProbeUsage;
		h.reflectionProbeUsage = d.reflectionProbeUsage;
		h.probeAnchor = d.probeAnchor;
		h.renderingLayerMask = d.renderingLayerMask;
		h.forceRenderingOff = true;
		p.Hands = h;
		p.HandShapes = Mathf.Min(cut.blendShapeCount, p.Src.sharedMesh != null ? p.Src.sharedMesh.blendShapeCount : 0);
		return kept + " of " + total + " triangles" + how;
	}

	// The cut leaves the hands' meshes open where they were cut (you would see into the arm): each opening is closed
	// with a cap. An opening is a loop of edges with a kept triangle on one side only that had triangles on both
	// sides before the cut (openings the mesh already had, a sleeve's hem, stay open). Vertices on the same spot
	// (UV seams) count as one. Each loop gets a vertex at its middle, skinned like the loop vertex nearest it, and a
	// fan of triangles to the loop drawn from both sides, in the material of the triangles beside it, so it is the
	// colour of the skin or sleeve at the cut and moves with the arm. mine is added to.
	private static string CapCut(Mesh mesh, Vector3[] vpos, int[][] allTri, List<int>[] mine, Vector3[] wrist, Vector3[] elbow, bool[] hasLine)
	{
		int n = vpos.Length;
		// the same spot -> one id
		int[] weld = new int[n];
		Dictionary<(int, int, int), int> spot = new Dictionary<(int, int, int), int>();
		for (int v = 0; v < n; v++)
		{
			Vector3 q = vpos[v] * 100000f;
			(int, int, int) k = (Mathf.RoundToInt(q.x), Mathf.RoundToInt(q.y), Mathf.RoundToInt(q.z));
			if (!spot.TryGetValue(k, out int id))
			{
				id = v;
				spot[k] = id;
			}
			weld[v] = id;
		}
		static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
		Dictionary<long, int> before = new Dictionary<long, int>(), after = new Dictionary<long, int>();
		void Count(Dictionary<long, int> into, int a, int b)
		{
			long k = Key(weld[a], weld[b]);
			into[k] = into.TryGetValue(k, out int c) ? c + 1 : 1;
		}
		foreach (int[] tri in allTri)
		{
			for (int i = 0; i + 2 < tri.Length; i += 3)
			{
				Count(before, tri[i], tri[i + 1]);
				Count(before, tri[i + 1], tri[i + 2]);
				Count(before, tri[i + 2], tri[i]);
			}
		}
		foreach (List<int> tri in mine)
		{
			for (int i = 0; i + 2 < tri.Count; i += 3)
			{
				Count(after, tri[i], tri[i + 1]);
				Count(after, tri[i + 1], tri[i + 2]);
				Count(after, tri[i + 2], tri[i]);
			}
		}
		// the new open edges, chained: welded id -> (next welded id, its vertex, the submesh)
		Dictionary<int, (int next, int v, int sm)> chain = new Dictionary<int, (int, int, int)>();
		for (int sm = 0; sm < mine.Length; sm++)
		{
			List<int> tri = mine[sm];
			for (int i = 0; i + 2 < tri.Count; i += 3)
			{
				for (int e = 0; e < 3; e++)
				{
					int a = tri[i + e], b = tri[i + (e + 1) % 3];
					long k = Key(weld[a], weld[b]);
					if (after[k] == 1 && before.TryGetValue(k, out int was) && was >= 2)
					{
						chain[weld[a]] = (weld[b], a, sm);
					}
				}
			}
		}
		if (chain.Count == 0)
		{
			return ", no openings to close";
		}
		List<(List<int> loop, int sm)> loops = new List<(List<int>, int)>();
		HashSet<int> used = new HashSet<int>();
		foreach (int start in chain.Keys)
		{
			if (used.Contains(start))
			{
				continue;
			}
			List<int> loop = new List<int>();
			int at = start;
			int sm = chain[start].sm;
			while (chain.TryGetValue(at, out (int next, int v, int sm) link) && used.Add(at))
			{
				loop.Add(link.v);
				at = link.next;
			}
			if (loop.Count >= 3)
			{
				loops.Add((loop, sm));
			}
		}
		if (loops.Count == 0)
		{
			return ", no openings to close";
		}
		// the new vertices: one per loop
		Vector3[] nor = mesh.normals;
		Vector4[] tan = mesh.tangents;
		Vector2[] uv = mesh.uv, uv2 = mesh.uv2;
		Color[] col = mesh.colors;
		Il2CppStructArray<BoneWeight> bw = mesh.boneWeights;
		int add = loops.Count, total = n + add;
		Vector3[] nv = new Vector3[total];
		Array.Copy(vpos, nv, n);
		Vector3[] nn = nor != null && nor.Length == n ? new Vector3[total] : null;
		Vector4[] nt = tan != null && tan.Length == n ? new Vector4[total] : null;
		Vector2[] nu = uv != null && uv.Length == n ? new Vector2[total] : null;
		Vector2[] nu2 = uv2 != null && uv2.Length == n ? new Vector2[total] : null;
		Color[] nc = col != null && col.Length == n ? new Color[total] : null;
		BoneWeight[] nb = new BoneWeight[total];
		for (int v = 0; v < n; v++)
		{
			if (nn != null) nn[v] = nor[v];
			if (nt != null) nt[v] = tan[v];
			if (nu != null) nu[v] = uv[v];
			if (nu2 != null) nu2[v] = uv2[v];
			if (nc != null) nc[v] = col[v];
			nb[v] = bw[v];
		}
		int capTris = 0;
		for (int l = 0; l < loops.Count; l++)
		{
			(List<int> loop, int sm) = loops[l];
			Vector3 c = Vector3.zero;
			foreach (int v in loop)
			{
				c += vpos[v];
			}
			c /= loop.Count;
			int near = loop[0];
			float best = float.MaxValue;
			foreach (int v in loop)
			{
				float dd = (vpos[v] - c).sqrMagnitude;
				if (dd < best)
				{
					best = dd;
					near = v;
				}
			}
			// facing up the arm, away from the hand: the nearer arm's wrist -> elbow
			Vector3 outDir = Vector3.zero;
			float armBest = float.MaxValue;
			for (int a = 0; a < 2; a++)
			{
				if (!hasLine[a])
				{
					continue;
				}
				float dd = (c - wrist[a]).sqrMagnitude;
				if (dd < armBest)
				{
					armBest = dd;
					outDir = (elbow[a] - wrist[a]).normalized;
				}
			}
			int cv = n + l;
			nv[cv] = c;
			if (nn != null) nn[cv] = outDir;
			if (nt != null) nt[cv] = tan[near];
			if (nu != null) nu[cv] = uv[near];
			if (nu2 != null) nu2[cv] = uv2[near];
			if (nc != null) nc[cv] = col[near];
			nb[cv] = bw[near];
			for (int i = 0; i < loop.Count; i++)
			{
				int a = loop[i], b = loop[(i + 1) % loop.Count];
				// both sides: the loop's winding isn't known to face out
				mine[sm].Add(cv);
				mine[sm].Add(a);
				mine[sm].Add(b);
				mine[sm].Add(cv);
				mine[sm].Add(b);
				mine[sm].Add(a);
				capTris += 2;
			}
		}
		if (mesh.blendShapeCount > 0)
		{
			// new vertices don't fit the shape keys
			mesh.ClearBlendShapes();
		}
		mesh.vertices = nv;
		if (nn != null) mesh.normals = nn;
		if (nt != null) mesh.tangents = nt;
		if (nu != null) mesh.uv = nu;
		if (nu2 != null) mesh.uv2 = nu2;
		if (nc != null) mesh.colors = nc;
		mesh.boneWeights = nb;
		return ", capped: " + loops.Count + " openings, " + capTris + " triangles";
	}

	// Some outfits (the Dreamlight armour) model the index and the middle finger joined along their length: triangles
	// run straight from skin on one finger to skin on the other, also past the knuckles, so the web tears open when
	// the index bends alone (up to 7x its length; in the game's own animation too). Recorded open / bent hands
	// (.decomp/avatar, ddvvr_fingers_pose_*): blending the vertices on those triangles 40% toward the other finger's
	// matching joint, and the next ring of vertices 20%, brings the worst stretch from 6.9x to 2.7x. Hands joined only at
	// the base (a normal web, as most outfits) are left alone. Returns how many vertices were blended.
	private static int BlendFused(Il2CppStructArray<BoneWeight> bw, Il2CppStructArray<int> tri, int[,,] slot)
	{
		if (tri == null)
		{
			return 0;
		}
		int nv = bw.Length;
		// the matching joint of the other finger (index <-> middle group), per bone slot
		Dictionary<int, int> pair = new Dictionary<int, int>();
		// 0 index, 1 middle group; joint 0 = base
		Dictionary<int, (int side, int ch, int joint)> fing = new Dictionary<int, (int, int, int)>();
		for (int side = 0; side < 2; side++)
		{
			for (int c = 0; c < 3; c++)
			{
				int a = slot[side, 0, c], b = slot[side, 1, c];
				if (a >= 0)
				{
					fing[a] = (side, 0, c);
				}
				if (b >= 0)
				{
					fing[b] = (side, 1, c);
				}
				if (a >= 0 && b >= 0)
				{
					pair[a] = b;
					pair[b] = a;
				}
			}
		}
		// per vertex: the side and finger it is mostly on (more than half), and the joint it is mostly on
		int[] onSide = new int[nv], onCh = new int[nv], onJoint = new int[nv];
		bool[] anyFinger = new bool[nv];
		for (int v = 0; v < nv; v++)
		{
			onSide[v] = -1;
			BoneWeight w = bw[v];
			int[] bi = { w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3 };
			float[] ww = { w.weight0, w.weight1, w.weight2, w.weight3 };
			float[,] sum = new float[2, 2];
			float best = 0f;
			int bestJoint = -1;
			for (int j = 0; j < 4; j++)
			{
				if (ww[j] > 0f && fing.TryGetValue(bi[j], out var f))
				{
					anyFinger[v] |= pair.ContainsKey(bi[j]);
					sum[f.side, f.ch] += ww[j];
					if (ww[j] > best)
					{
						best = ww[j];
						bestJoint = f.joint;
					}
				}
			}
			for (int side = 0; side < 2; side++)
			{
				for (int ch = 0; ch < 2; ch++)
				{
					if (sum[side, ch] > 0.5f)
					{
						onSide[v] = side;
						onCh[v] = ch;
						onJoint[v] = bestJoint;
					}
				}
			}
		}
		// the triangles' edges from one finger to the other, and whether any of them is past the knuckles
		HashSet<int> bridge = new HashSet<int>();
		Dictionary<int, List<int>> next = new Dictionary<int, List<int>>();
		bool pastKnuckle = false;
		for (int i = 0; i + 2 < tri.Length; i += 3)
		{
			for (int e = 0; e < 3; e++)
			{
				int x = tri[i + e], y = tri[i + (e + 1) % 3];
				if (x >= nv || y >= nv || (!anyFinger[x] && !anyFinger[y]))
				{
					continue;
				}
				if (!next.TryGetValue(x, out List<int> nx))
				{
					next[x] = nx = new List<int>();
				}
				nx.Add(y);
				if (!next.TryGetValue(y, out List<int> ny))
				{
					next[y] = ny = new List<int>();
				}
				ny.Add(x);
				if (onSide[x] >= 0 && onSide[x] == onSide[y] && onCh[x] != onCh[y])
				{
					bridge.Add(x);
					bridge.Add(y);
					pastKnuckle |= onJoint[x] > 0 || onJoint[y] > 0;
				}
			}
		}
		if (!pastKnuckle)
		{
			return 0;
		}
		HashSet<int> ring = new HashSet<int>();
		foreach (int v in bridge)
		{
			if (next.TryGetValue(v, out List<int> n))
			{
				foreach (int u in n)
				{
					if (!bridge.Contains(u) && anyFinger[u])
					{
						ring.Add(u);
					}
				}
			}
		}
		foreach (int v in bridge)
		{
			bw[v] = Toward(bw[v], pair, 0.4f);
		}
		foreach (int v in ring)
		{
			bw[v] = Toward(bw[v], pair, 0.2f);
		}
		return bridge.Count + ring.Count;
	}

	// a share of each finger weight moves to the other finger's matching joint; the 4 strongest are kept
	private static BoneWeight Toward(BoneWeight w, Dictionary<int, int> pair, float share)
	{
		Dictionary<int, float> sum = new Dictionary<int, float>();
		int[] bi = { w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3 };
		float[] ww = { w.weight0, w.weight1, w.weight2, w.weight3 };
		for (int j = 0; j < 4; j++)
		{
			if (ww[j] <= 0f)
			{
				continue;
			}
			float keep = ww[j];
			if (pair.TryGetValue(bi[j], out int o))
			{
				keep *= 1f - share;
				sum[o] = (sum.TryGetValue(o, out float a) ? a : 0f) + ww[j] * share;
			}
			sum[bi[j]] = (sum.TryGetValue(bi[j], out float b) ? b : 0f) + keep;
		}
		List<KeyValuePair<int, float>> list = new List<KeyValuePair<int, float>>(sum);
		list.Sort((x, y) => y.Value.CompareTo(x.Value));
		float total = 0f;
		for (int j = 0; j < list.Count && j < 4; j++)
		{
			total += list[j].Value;
		}
		BoneWeight r = new BoneWeight();
		for (int j = 0; j < list.Count && j < 4; j++)
		{
			int k = list[j].Key;
			float x = list[j].Value / total;
			switch (j)
			{
				case 0: r.boneIndex0 = k; r.weight0 = x; break;
				case 1: r.boneIndex1 = k; r.weight1 = x; break;
				case 2: r.boneIndex2 = k; r.weight2 = x; break;
				default: r.boneIndex3 = k; r.weight3 = x; break;
			}
		}
		return r;
	}

	// A mesh the game locked (the combined body: no vertices or skin weights to read) is rebuilt for the clone: baked
	// as it is posed now (positions, normals, UVs, triangles - the shape keys as they are), and its skin weights
	// measured - each bone in turn moved 1 m (its children kept in place) and baked again: how far a vertex followed
	// is its weight on that bone. The bones' bind poses are where they are now.
	// Up to 4 bones per vertex (the strongest), as the GPU skins.
	private static void DumpHands(string piece, Il2CppReferenceArray<Transform> bones, BoneWeight[] before, Il2CppStructArray<BoneWeight> after, Vector3[] vpos,
		Il2CppStructArray<Matrix4x4> bpose, Transform rt, Il2CppReferenceArray<Transform> cb, Mesh tris)
	{
		try
		{
			int nb = bones.Length;
			string[] names = new string[nb];
			bool[] hand = new bool[nb];
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			sb.Append("# bone,index,x,y,z\n");
			for (int k = 0; k < nb; k++)
			{
				names[k] = bones[k] != null ? bones[k].name : "?";
				hand[k] = names[k].Contains("Hand") || names[k].Contains("Finger");
				if (hand[k])
				{
					Vector3 q = bpose != null ? bpose[k].inverse.MultiplyPoint3x4(Vector3.zero) : rt.InverseTransformPoint(cb[k].position);
					sb.Append("bone,").Append(k).Append(',').Append(q.x.ToString("0.#####")).Append(',').Append(q.y.ToString("0.#####")).Append(',').Append(q.z.ToString("0.#####")).Append(',').Append(names[k]).Append('\n');
				}
			}
			sb.Append("# v,index,x,y,z,before b0,w0..b3,w3,after b0,w0..b3,w3\n");
			for (int v = 0; v < before.Length && vpos != null && v < vpos.Length; v++)
			{
				BoneWeight a = before[v], b = after[v];
				if (!(hand[a.boneIndex0] && a.weight0 > 0f) && !(hand[a.boneIndex1] && a.weight1 > 0f) && !(hand[a.boneIndex2] && a.weight2 > 0f) && !(hand[a.boneIndex3] && a.weight3 > 0f))
				{
					continue;
				}
				Vector3 q = vpos[v];
				sb.Append("v,").Append(v).Append(',').Append(q.x.ToString("0.#####")).Append(',').Append(q.y.ToString("0.#####")).Append(',').Append(q.z.ToString("0.#####"));
				foreach (BoneWeight w in new[] { a, b })
				{
					sb.Append(',').Append(w.boneIndex0).Append(',').Append(w.weight0.ToString("0.###"))
						.Append(',').Append(w.boneIndex1).Append(',').Append(w.weight1.ToString("0.###"))
						.Append(',').Append(w.boneIndex2).Append(',').Append(w.weight2.ToString("0.###"))
						.Append(',').Append(w.boneIndex3).Append(',').Append(w.weight3.ToString("0.###"));
				}
				sb.Append('\n');
			}
			// the triangles touching the hands (which skin stretches between which vertices)
			sb.Append("# t,a,b,c\n");
			Il2CppStructArray<int> tri = tris != null ? tris.triangles : null;
			int nv = vpos != null ? Math.Min(before.Length, vpos.Length) : 0;
			for (int i = 0; tri != null && i + 2 < tri.Length; i += 3)
			{
				int a0 = tri[i], a1 = tri[i + 1], a2 = tri[i + 2];
				if (a0 < nv && a1 < nv && a2 < nv && (OnHand(before[a0], hand) || OnHand(before[a1], hand) || OnHand(before[a2], hand)))
				{
					sb.Append("t,").Append(a0).Append(',').Append(a1).Append(',').Append(a2).Append('\n');
				}
			}
			// one file per outfit (its vertex count), so trying another outfit doesn't overwrite the last
			string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "dreamlightvr_fingers_" + piece + "_" + before.Length + ".csv");
			System.IO.File.WriteAllText(path, sb.ToString());
		}
		catch (Exception ex)
		{
			Log("finger skin dump failed: " + ex.Message);
		}
	}

	private static bool OnHand(BoneWeight w, bool[] hand)
	{
		return (hand[w.boneIndex0] && w.weight0 > 0f) || (hand[w.boneIndex1] && w.weight1 > 0f) || (hand[w.boneIndex2] && w.weight2 > 0f) || (hand[w.boneIndex3] && w.weight3 > 0f);
	}

	// distance from a point to a finger's line (joint to joint to tip)
	private static float ToLine(Vector3 q, Vector3[,,] line, int side, int ch)
	{
		float best = float.MaxValue;
		for (int i = 0; i < 3; i++)
		{
			Vector3 a = line[side, ch, i], b = line[side, ch, i + 1], ab = b - a;
			float t = ab.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector3.Dot(q - a, ab) / ab.sqrMagnitude) : 0f;
			best = Mathf.Min(best, (a + t * ab - q).sqrMagnitude);
		}
		return Mathf.Sqrt(best);
	}

	// the game's shape keys (body shape...) onto the clone before it is baked
	private static bool CopyShapes(Piece p)
	{
		for (int i = 0; i < p.BlendShapes; i++)
		{
			p.Dst.SetBlendShapeWeight(i, p.Src.GetBlendShapeWeight(i));
		}
		return true;
	}

	private static bool Measure(SkinnedMeshRenderer d, out Mesh mesh, out Il2CppStructArray<BoneWeight> bw, out Vector3[] pos, out string how)
	{
		mesh = null;
		pos = null;
		bw = null;
		how = "";
		Il2CppReferenceArray<Transform> arr = d.bones;
		if (arr == null || arr.Length == 0)
		{
			how = "no bones";
			return false;
		}
		int nb = arr.Length;
		Transform[] bones = new Transform[nb];
		for (int i = 0; i < nb; i++)
		{
			bones[i] = arr[i];
		}
		Transform rt = d.transform;
		Mesh baseM = new Mesh();
		d.BakeMesh(baseM, true);
		Vector3[] v0 = baseM.vertices;
		int n = v0.Length;
		if (n == 0)
		{
			UnityEngine.Object.Destroy(baseM);
			how = "nothing baked";
			return false;
		}
		// per vertex the 4 strongest (bone, weight)
		int[] bi = new int[n * 4];
		float[] bwt = new float[n * 4];
		Mesh tmp = new Mesh();
		Vector3 oWorld = Vector3.up;
		Vector3 oLocal = rt.InverseTransformVector(oWorld);
		float oo = oLocal.sqrMagnitude;
		HashSet<IntPtr> done = new HashSet<IntPtr>();
		List<(Transform t, Vector3 p, Quaternion r)> kids = new List<(Transform, Vector3, Quaternion)>();
		for (int i = 0; i < nb; i++)
		{
			Transform b = bones[i];
			if (b == null || !done.Add(b.Pointer))
			{
				continue;
			}
			Vector3 bp = b.position;
			kids.Clear();
			for (int c = 0; c < b.childCount; c++)
			{
				Transform k = b.GetChild(c);
				kids.Add((k, k.position, k.rotation));
			}
			b.position = bp + oWorld;
			foreach ((Transform t, Vector3 p, Quaternion r) in kids)
			{
				t.SetPositionAndRotation(p, r);
			}
			d.BakeMesh(tmp, true);
			b.position = bp;
			foreach ((Transform t, Vector3 p, Quaternion r) in kids)
			{
				t.SetPositionAndRotation(p, r);
			}
			Vector3[] v1 = tmp.vertices;
			if (v1.Length != n)
			{
				continue;
			}
			for (int v = 0; v < n; v++)
			{
				float w = Vector3.Dot(v1[v] - v0[v], oLocal) / oo;
				if (w < 0.004f)
				{
					continue;
				}
				// into the 4 strongest
				int o = v * 4, low = 0;
				for (int j = 1; j < 4; j++)
				{
					if (bwt[o + j] < bwt[o + low])
					{
						low = j;
					}
				}
				if (w > bwt[o + low])
				{
					bwt[o + low] = w;
					bi[o + low] = i;
				}
			}
		}
		UnityEngine.Object.Destroy(tmp);
		bw = new Il2CppStructArray<BoneWeight>(n);
		int none = 0;
		float sumOff = 0f;
		for (int v = 0; v < n; v++)
		{
			int o = v * 4;
			float sum = bwt[o] + bwt[o + 1] + bwt[o + 2] + bwt[o + 3];
			if (sum <= 0f)
			{
				none++;
				sum = 1f;
				bwt[o] = 1f;
				bi[o] = 0;
			}
			sumOff = Mathf.Max(sumOff, Mathf.Abs(sum - 1f));
			// strongest first
			for (int a = 0; a < 3; a++)
			{
				for (int c = a + 1; c < 4; c++)
				{
					if (bwt[o + c] > bwt[o + a])
					{
						(bwt[o + a], bwt[o + c]) = (bwt[o + c], bwt[o + a]);
						(bi[o + a], bi[o + c]) = (bi[o + c], bi[o + a]);
					}
				}
			}
			bw[v] = new BoneWeight
			{
				boneIndex0 = bi[o], boneIndex1 = bi[o + 1], boneIndex2 = bi[o + 2], boneIndex3 = bi[o + 3],
				weight0 = bwt[o] / sum, weight1 = bwt[o + 1] / sum, weight2 = bwt[o + 2] / sum, weight3 = bwt[o + 3] / sum
			};
		}
		Matrix4x4 rl = rt.localToWorldMatrix;
		Il2CppStructArray<Matrix4x4> bind = new Il2CppStructArray<Matrix4x4>(nb);
		for (int i = 0; i < nb; i++)
		{
			bind[i] = bones[i] != null ? bones[i].worldToLocalMatrix * rl : Matrix4x4.identity;
		}
		baseM.bindposes = bind;
		mesh = baseM;
		pos = v0;
		how = " (measured: " + n + " vertices, " + nb + " bones, weights summed 1 within " + sumOff.ToString("0.00") + (none > 0 ? ", " + none + " on no bone" : "") + ")";
		return true;
	}

	// The clone of a game bone (made with its parents the first time).
	private static Transform CloneOf(Transform g)
	{
		if (g == null)
		{
			return null;
		}
		if (cloneOf.TryGetValue(g.Pointer, out Transform c))
		{
			return c;
		}
		Transform parent = g.parent != null && g.IsChildOf(visualRoot) ? CloneOf(g.parent) : cloneGo.transform;
		GameObject go = new GameObject(g.name);
		c = go.transform;
		c.SetParent(parent, false);
		c.localPosition = g.localPosition;
		c.localRotation = g.localRotation;
		c.localScale = g.localScale;
		cloneOf[g.Pointer] = c;
		pairs.Add((g, c));
		return c;
	}

	private static Arm MakeArm(Transform gameHand, bool left)
	{
		Arm arm = new Arm { GameHand = gameHand, Hand = CloneOf(gameHand), Left = left };
		arm.Lower = arm.Hand.parent;
		arm.Upper = arm.Lower.parent;
		arm.Clavicle = arm.Upper.parent;
		for (int c = 0; c < arm.Lower.childCount; c++)
		{
			Transform ch = arm.Lower.GetChild(c);
			if (ch != null && ch.name.ToLowerInvariant().StartsWith("bn_forearm_twist"))
			{
				arm.Twist.Add(ch);
			}
		}
		foreach (Transform t in gameHand.GetComponentsInChildren<Transform>(true))
		{
			for (int f = 0; f < 3; f++)
			{
				for (int j = 0; j < 3; j++)
				{
					if (t.name.EndsWith(" Finger" + f + (j == 0 ? "" : j.ToString())))
					{
						arm.GameFinger[f, j] = t;
					}
				}
			}
		}
		// the thumb side: the thumb's base off the line of the finger bases (Biped: Finger0 = thumb)
		Transform thumb = null, f1 = null, f2 = null;
		for (int c = 0; c < arm.Hand.childCount; c++)
		{
			Transform ch = arm.Hand.GetChild(c);
			if (ch.name.EndsWith("Finger0"))
			{
				thumb = ch;
			}
			else if (ch.name.EndsWith("Finger1"))
			{
				f1 = ch;
			}
			else if (ch.name.EndsWith("Finger2"))
			{
				f2 = ch;
			}
		}
		if (thumb != null && f1 != null && f2 != null)
		{
			Vector3 k = (f1.localPosition + f2.localPosition).normalized;
			arm.Knuckles = k;
			Vector3 t = thumb.localPosition - Vector3.Dot(thumb.localPosition, k) * k;
			if (t.sqrMagnitude > 1e-8f)
			{
				arm.Thumb = t.normalized;
				arm.HasThumb = true;
			}
		}
		return arm;
	}

	// The other side's game finger bones, each with this side's clone finger (" L " <-> " R " in the name).
	private static void OtherFingers(Arm arm, Transform otherGameHand)
	{
		Dictionary<string, Transform> mine = new Dictionary<string, Transform>();
		foreach (Transform t in arm.GameHand.GetComponentsInChildren<Transform>(true))
		{
			mine[t.name] = t;
		}
		foreach (Transform t in otherGameHand.GetComponentsInChildren<Transform>(true))
		{
			if (!t.name.Contains("Finger"))
			{
				continue;
			}
			string n = t.name.Contains(" L ") ? t.name.Replace(" L ", " R ") : t.name.Replace(" R ", " L ");
			if (mine.TryGetValue(n, out Transform g) && cloneOf.TryGetValue(g.Pointer, out Transform c))
			{
				arm.OtherFingers.Add((t, c));
			}
		}
	}

	// why: logged when a built clone is thrown away for a reason other than a signature change (which LogRebuild
	// logs), with the menu state, to tell a rebuild at load-in apart from the first build.
	private static void Destroy(string why)
	{
		if (built && why != null && destroyLogs++ < 20)
		{
			Plugin.L.LogInfo("Full body: thrown away (" + why + "); menu " + Game.InMenu + ", cutscene " + Game.CutsceneOn + ", first person " + Game.FirstPerson);
		}
		built = false;
		signature = null;
		pairs.Clear();
		cloneOf.Clear();
		pieces.Clear();
		spine.Clear();
		armL = armR = null;
		legL = legR = null;
		gameBody = bodyT = null;
		gameEyeL = gameEyeR = null;
		if (cloneGo != null && !cloneGo.WasCollected)
		{
			UnityEngine.Object.Destroy(cloneGo);
		}
		cloneGo = null;
		drawn = Drawn.Nothing;
	}

	private static void Show(Drawn what)
	{
		if (drawn == what)
		{
			return;
		}
		drawn = what;
		foreach (Piece p in pieces)
		{
			if (p.Dst != null && !p.Dst.WasCollected)
			{
				p.Dst.forceRenderingOff = what != Drawn.Whole;
			}
			if (p.Hands != null && !p.Hands.WasCollected)
			{
				p.Hands.forceRenderingOff = what != Drawn.Hands;
			}
		}
	}

	// ---------- every frame: the animated pose, before anything moves the game's bones ----------

	/// <summary>VRRig.BeforeRender, before PoseUpdated: the clone takes the game's animated pose (HeldItem moves
	/// the game's hands and feet later this frame).</summary>
	public static void CopyPose()
	{
		posedCopy = false;
		if (!On || !built)
		{
			return;
		}
		try
		{
			if (visualRoot == null || visualRoot.WasCollected || cloneGo == null || cloneGo.WasCollected)
			{
				return;
			}
			Transform root = cloneGo.transform;
			root.SetPositionAndRotation(visualRoot.position, visualRoot.rotation);
			root.localScale = visualRoot.lossyScale;
			foreach ((Transform g, Transform c) in pairs)
			{
				if (g == null || g.WasCollected)
				{
					continue;
				}
				c.localPosition = g.localPosition;
				c.localRotation = g.localRotation;
				c.localScale = g.localScale;
			}
			HoldStill();
			UpperRest();
			block ??= new MaterialPropertyBlock();
			foreach (Piece p in pieces)
			{
				if (p.Src == null || p.Src.WasCollected)
				{
					continue;
				}
				// skin colour, makeup... are per-renderer properties
				p.Src.GetPropertyBlock(block);
				p.Dst.SetPropertyBlock(block);
				for (int i = 0; i < p.BlendShapes; i++)
				{
					p.Dst.SetBlendShapeWeight(i, p.Src.GetBlendShapeWeight(i));
				}
				if (p.Hands != null)
				{
					p.Hands.SetPropertyBlock(block);
					for (int i = 0; i < p.HandShapes; i++)
					{
						p.Hands.SetBlendShapeWeight(i, p.Src.GetBlendShapeWeight(i));
					}
				}
			}
			armL.EndLocal = armL.Hand.localPosition;
			armR.EndLocal = armR.Hand.localPosition;
			armL.EndLocalRot = armL.Hand.localRotation;
			armR.EndLocalRot = armR.Hand.localRotation;
			if (legL != null)
			{
				legL.EndLocal = legL.Foot.localPosition;
			}
			if (legR != null)
			{
				legR.EndLocal = legR.Foot.localPosition;
			}
			// out of the view (the part of the body mesh on the head bone)
			head.localScale = Vector3.one * 0.0001f;
			TurnBody();
			posedCopy = true;
			Show(Whole ? Drawn.Whole : HandsOn ? Drawn.Hands : Drawn.Nothing);
		}
		catch (Exception ex)
		{
			Log("copying the pose failed: " + ex.Message);
		}
	}

	// ---------- the upper body: our pose, not the game's ----------
	// The arms follow your controllers and the chest your head, so the game's upper-body animation (holding a tool:
	// the chest turned, one shoulder ahead; idle sways, tool swings) only gets in the way. While you drive the body
	// the spine, neck, collarbones, arms and twist bones start from the character's rest pose instead - taken from the
	// skin's bind poses (as the mesh was modelled: spine upright, shoulders level and even, arms down at the sides;
	// avatarFull prefab, .decomp/avatar). The legs and pelvis keep the game's animation (walking), the fingers the
	// game's grip (tools). In cutscenes, sitting... the clone shows the game's pose as before.
	private static readonly List<int> restIdx = new List<int>();
	private static readonly List<Quaternion> restRot = new List<Quaternion>();
	private static float restW;
	private const float RestBlend = 0.3f;

	private static Quaternion BindRot(Matrix4x4 m)
	{
		return Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1));
	}

	private static void FindRest()
	{
		restIdx.Clear();
		restRot.Clear();
		restW = 0f;
		if (spine.Count == 0)
		{
			return;
		}
		// each bone in the mesh's space as modelled, from the first piece skinned to both it and its parent
		Dictionary<IntPtr, int> index = new Dictionary<IntPtr, int>();
		for (int i = 0; i < pairs.Count; i++)
		{
			index[pairs[i].game.Pointer] = i;
		}
		Transform top = spine[0];
		Transform cLH = armL.Hand, cRH = armR.Hand;
		Dictionary<int, Quaternion> found = new Dictionary<int, Quaternion>();
		foreach (Piece p in pieces)
		{
			try
			{
				Mesh m = p.Src.sharedMesh;
				Il2CppReferenceArray<Transform> bones = p.Src.bones;
				Il2CppStructArray<Matrix4x4> bp = m != null ? m.bindposes : null;
				if (bones == null || bp == null)
				{
					continue;
				}
				Dictionary<IntPtr, Matrix4x4> inMesh = new Dictionary<IntPtr, Matrix4x4>();
				int n = Math.Min(bones.Length, bp.Length);
				for (int i = 0; i < n; i++)
				{
					if (bones[i] != null)
					{
						inMesh[bones[i].Pointer] = bp[i].inverse;
					}
				}
				for (int i = 0; i < n; i++)
				{
					Transform g = bones[i];
					if (g == null || g.parent == null || !index.TryGetValue(g.Pointer, out int k) || found.ContainsKey(k)
						|| !inMesh.TryGetValue(g.parent.Pointer, out Matrix4x4 mp))
					{
						continue;
					}
					Transform c = pairs[k].clone;
					string nm = c.name.ToLowerInvariant();
					bool upper = (c == top || c.IsChildOf(top)) && (nm.StartsWith("bip001") || nm.Contains("twist"))
						&& !(c != cLH && c.IsChildOf(cLH)) && !(c != cRH && c.IsChildOf(cRH));
					if (!upper)
					{
						continue;
					}
					found[k] = Quaternion.Inverse(BindRot(mp)) * BindRot(inMesh[g.Pointer]);
				}
			}
			catch (Exception ex)
			{
				Log("rest pose from " + (p.Src != null ? p.Src.name : "?") + " failed: " + ex.Message);
			}
		}
		foreach (KeyValuePair<int, Quaternion> kv in found)
		{
			restIdx.Add(kv.Key);
			restRot.Add(kv.Value);
		}
		// test: the left and right collarbones' rest are mirror images (R = (-x, -y, z, w) of L) if this is right
		string check = "";
		int iL = restIdx.FindIndex(k => pairs[k].clone == armL.Clavicle), iR = restIdx.FindIndex(k => pairs[k].clone == armR.Clavicle);
		if (iL >= 0 && iR >= 0)
		{
			Quaternion l = restRot[iL];
			check = ", collarbones " + Quaternion.Angle(restRot[iR], new Quaternion(-l.x, -l.y, l.z, l.w)).ToString("0.0") + " deg from mirror images, the left "
				+ Quaternion.Angle(restRot[iL], armL.Clavicle.localRotation).ToString("0") + " deg off the animation's";
		}
		Log("upper body rest pose: " + restIdx.Count + " bones from the skin's bind poses" + check);
	}

	private static void UpperRest()
	{
		bool want = ((HeldItem.Active && Game.Driving) || Game.InMenu) && !Game.CutsceneOn;
		restW = Mathf.MoveTowards(restW, want ? 1f : 0f, Time.unscaledDeltaTime / RestBlend);
		if (restW <= 0f)
		{
			return;
		}
		float w = Mathf.SmoothStep(0f, 1f, restW);
		for (int i = 0; i < restIdx.Count; i++)
		{
			Transform c = pairs[restIdx[i]].clone;
			c.localRotation = Quaternion.Slerp(c.localRotation, restRot[i], w);
		}
	}

	// Standing still (not walking, not busy with anything, playing): the pose of the moment you stopped is held, so the
	// body doesn't sway with the game's idle animation. A tool's action (digging, a swing...) holds it too, from the
	// moment it starts: you do the action with your arms, the body doesn't bend down to dig on its own.
	private static void HoldStill()
	{
		bool walking = false;
		try
		{
			walking = agent != null && !agent.WasCollected && agent.enabled && agent.velocity.sqrMagnitude > 0.01f;
		}
		catch
		{
		}
		bool tool = !walking && Game.Driving && !Game.CutsceneOn && HeldItem.ToolAction;
		bool still = tool || (!walking && Game.Driving && !Game.CutsceneOn && !HeldItem.PlayerBusy());
		float dt = Time.unscaledDeltaTime;
		stillFor = still ? stillFor + dt : 0f;
		float want = stillFor > 0.4f || tool ? 1f : 0f;
		if (holdW <= 0f && want > 0f)
		{
			// take the pose now
			foreach (int i in holdIdx)
			{
				holdPos[i] = pairs[i].clone.localPosition;
				holdRot[i] = pairs[i].clone.localRotation;
			}
		}
		holdW = Mathf.MoveTowards(holdW, want, dt / HoldBlend);
		if (holdW <= 0f)
		{
			return;
		}
		float w = Mathf.SmoothStep(0f, 1f, holdW);
		foreach (int i in holdIdx)
		{
			Transform c = pairs[i].clone;
			c.localPosition = Vector3.Lerp(c.localPosition, holdPos[i], w);
			c.localRotation = Quaternion.Slerp(c.localRotation, holdRot[i], w);
		}
	}

	// ---------- every frame, after the hands are on the controllers ----------

	private static void Pose()
	{
		if (!posedCopy)
		{
			return;
		}
		VRRig rig = VRRig.I;
		if (rig == null || !rig.TrackingValid || player == null || player.WasCollected)
		{
			return;
		}
		try
		{
			bool menu = Game.InMenu;
			if (!menu && !HeldItem.Active)
			{
				// the game has the hands (a cutscene, sitting...): the clone shows the game's pose
				return;
			}
			// the hands' targets: each side's controller
			if (!HandTarget(armL, out Vector3 lp, out Quaternion lr) || !HandTarget(armR, out Vector3 rp, out Quaternion rr))
			{
				return;
			}
			Vector3 up = Vector3.up;
			if (!Game.CutsceneOn)
			{
				Untwist();
			}
			Vector3 fwd = BodyForward();
			Vector3 right = Vector3.Cross(up, fwd);
			calibrated = BodyCalibration.Saved(out body);
			anchorOn = false;
			halfShoulders = 0.5f * (armR.Upper.position - armL.Upper.position).magnitude;
			// In first person your eyes are in the character's head, so the torso goes under them in a menu too:
			// its arms reach your controllers either way, and a body left where the game stands it folded them
			// back (a "menu" that stays on after loading in, with the game's camera off and walking on).
			if ((!menu || Game.FirstPerson) && !Game.CutsceneOn)
			{
				Torso(rig, up, fwd);
				if (calibrated)
				{
					// your shoulders' height: that far below your eyes (only the height - in a T the arms drift
					// forward, so how far the eyes are in front of them isn't measured well; that stays the
					// character's)
					float y = rig.Head.position.y - body.Drop * VRRig.S;
					// side by side across the chest, square to where it faces: the animation's collarbones push one
					// shoulder forward in some poses (holding a tool), yours don't
					Vector3 mid = 0.5f * (armL.Upper.position + armR.Upper.position);
					Vector3 across = armR.Upper.position - armL.Upper.position;
					float half = 0.5f * new Vector3(across.x, 0f, across.z).magnitude;
					shoulderL = mid - right * half;
					shoulderR = mid + right * half;
					shoulderL.y = y;
					shoulderR.y = y;
					anchorOn = true;
				}
			}
			ReachArm(armL, lp, lr, up, fwd, -right);
			ReachArm(armR, rp, rr, up, fwd, right);
			RecordFingerPose();
		}
		catch (Exception ex)
		{
			Log("posing failed: " + ex.Message);
		}
	}

	// test: the drawn body's skin as it is drawn, once with both hands open, once with both index fingers bent (triggers
	// pulled, grips let go) and once in a fist (grips and triggers held, thumbs on the sticks), with the hand and finger
	// bones in the mesh's space, for .decomp/avatar: which triangles stretch, where the fingers meet the palm and thumb
	// (ddvvr_fingers_pose_<piece>_<vertices>_<open|bent|fist>.csv; the triangles and skin weights are in
	// ddvvr_fingers_<piece>_<vertices>.csv)
	private static readonly HashSet<string> poseRecorded = new HashSet<string>();
	private static string poseState = "";
	private static float poseSince;

	private static void RecordFingerPose()
	{
		float t0 = XR.Trigger(0), t1 = XR.Trigger(1);
		bool open = XR.Grip(0) < 0.1f && XR.Grip(1) < 0.1f, closed = XR.Grip(0) > 0.9f && XR.Grip(1) > 0.9f;
		bool pulled = t0 > 0.9f && t1 > 0.9f;
		bool th0 = XR.ThumbTouch(0, out bool has0), th1 = XR.ThumbTouch(1, out bool has1);
		// controllers without touch sensors: the thumbs can't be told
		bool thumbs = (th0 || !has0) && (th1 || !has1);
		string state = open ? (pulled ? "bent" : (t0 < 0.05f && t1 < 0.05f ? "open" : "")) : (closed && pulled && thumbs ? "fist" : "");
		if (state != poseState)
		{
			poseState = state;
			poseSince = Time.unscaledTime;
			return;
		}
		// the fingers ease over to the new pose first
		if (state == "" || Time.unscaledTime - poseSince < 0.5f)
		{
			return;
		}
		foreach (Piece p in pieces)
		{
			if (p.Dst == null || p.Dst.WasCollected || p.Dst.sharedMesh == null)
			{
				continue;
			}
			string key = p.Src.name + "_" + p.Dst.sharedMesh.vertexCount + "_" + state;
			if (!poseRecorded.Add(key))
			{
				continue;
			}
			Mesh baked = new Mesh();
			try
			{
				p.Dst.BakeMesh(baked, true);
				Il2CppStructArray<Vector3> bv = baked.vertices;
				System.Text.StringBuilder sb = new System.Text.StringBuilder("# v,index,x,y,z (the drawn body's mesh space)\n");
				for (int v = 0; bv != null && v < bv.Length; v++)
				{
					Vector3 q = bv[v];
					sb.Append("v,").Append(v).Append(',').Append(q.x.ToString("0.######")).Append(',').Append(q.y.ToString("0.######")).Append(',').Append(q.z.ToString("0.######")).Append('\n');
				}
				// the hand and finger bones in the mesh's space (rows 0..2 of the 4x4), by their index in the skin
				sb.Append("# b,index,name,m00,m01,m02,m03,m10,m11,m12,m13,m20,m21,m22,m23\n");
				Il2CppReferenceArray<Transform> db = p.Dst.bones;
				Matrix4x4 toMesh = p.Dst.transform.worldToLocalMatrix;
				for (int k = 0; db != null && k < db.Length; k++)
				{
					Transform b = db[k];
					if (b == null || !(b.name.Contains("Hand") || b.name.Contains("Finger")))
					{
						continue;
					}
					Matrix4x4 bm = toMesh * b.localToWorldMatrix;
					sb.Append("b,").Append(k).Append(',').Append(b.name);
					for (int r = 0; r < 3; r++)
					{
						for (int c = 0; c < 4; c++)
						{
							sb.Append(',').Append(bm[r, c].ToString("0.######"));
						}
					}
					sb.Append('\n');
				}
				string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "dreamlightvr_fingers_pose_" + key + ".csv");
				System.IO.File.WriteAllText(path, sb.ToString());
				Plugin.L.LogInfo("Full body: finger pose recorded: " + key + " (" + (bv != null ? bv.Length : 0) + " vertices)");
			}
			catch (Exception ex)
			{
				Plugin.L.LogWarning("Full body: finger pose recording failed: " + ex.Message);
			}
			finally
			{
				UnityEngine.Object.Destroy(baked);
			}
		}
	}

	private static bool HandTarget(Arm arm, out Vector3 p, out Quaternion r)
	{
		// Each drawn hand is placed straight from its own controller with its own hand's grip, the same way for both
		// sides: no tool-hand swap and no mirror in between.
		VRRig rig = VRRig.I;
		Transform ctl = rig == null ? null : (arm.Left ? rig.LeftHand : rig.RightHand);
		if (ctl == null)
		{
			p = Vector3.zero;
			r = Quaternion.identity;
			return false;
		}
		HeldItem.HandTargetAt(arm.GameHand, ctl.position, ctl.rotation * HeldItem.HandFrame(arm.Left), false, out p, out r);
		// a hand holding a grabbed tool (or the reel's crank) goes onto its handle (HeldItem.Handles.cs)
		arm.OnTool = HeldItem.ClonePose(arm.Left, ref p, ref r);
		// the fingers copy the grip of the game hand on this controller (the tool hand when tools are swapped)
		if (HeldItem.OnLeftController(arm.GameHand) == arm.Left)
		{
			return true;
		}
		foreach ((Transform s, Transform d) in arm.OtherFingers)
		{
			if (s == null || s.WasCollected)
			{
				continue;
			}
			Quaternion q = s.localRotation;
			d.localRotation = new Quaternion(-q.x, -q.y, q.z, q.w);
			Vector3 lp = s.localPosition;
			d.localPosition = new Vector3(lp.x, lp.y, -lp.z);
		}
		return true;
	}

	// ---------- the body's turn ----------

	// The game's character snaps round to your headset in steps (BodyFacing) and its body eases after it; the
	// clone's body (avatarFull) instead turns smoothly after your headset while you play, and after the game's
	// facing otherwise (menus, cutscenes, tools in use, BodyFacesHead off).
	private static int menuClampLogs;

	private static float nextMenuClampLog;

	private static void TurnBody()
	{
		if (bodyT == null || gameBody == null || gameBody.WasCollected || player == null || !BodyFacing.Rest(gameBody, out Quaternion rest))
		{
			return;
		}
		Transform parent = gameBody.parent;
		if (parent == null)
		{
			return;
		}
		Vector3 pf = player.forward;
		pf.y = 0f;
		if (pf.sqrMagnitude < 1e-4f)
		{
			return;
		}
		pf.Normalize();
		// the game's facing: BodyFacing's turn of the body (parent * local = yaw * parent * rest)
		Quaternion yaw = parent.rotation * gameBody.localRotation * Quaternion.Inverse(parent.rotation * rest);
		gameFacing = yaw * pf;
		gameFacing.y = 0f;
		gameFacing = gameFacing.sqrMagnitude > 1e-4f ? gameFacing.normalized : pf;
		Vector3 want = gameFacing;
		VRRig rig = VRRig.I;
		if (!hasFacing)
		{
			facing = gameFacing;
			hasFacing = true;
		}
		if (Plugin.BodyFacesHead.Value && rig != null && rig.TrackingValid && HeldItem.Active && !Game.InMenu && !Game.CutsceneOn && Game.Driving && !HeldItem.PlayerBusy())
		{
			Vector3 hf = rig.Head.forward;
			hf.y = 0f;
			if (hf.sqrMagnitude > 0.01f)
			{
				want = TorsoYaw(rig, hf.normalized);
			}
		}
		else if (Game.InMenu && Game.FirstPerson && !Game.CutsceneOn && rig != null && rig.TrackingValid)
		{
			// In a menu the body takes the game's facing, but its arms still reach your controllers: a menu that
			// stays on after loading in (log: torso drifting to 180 deg off your head while "Menu on") turned the
			// body away and folded the arms back over it. Keep it within the neck's reach of where you look.
			Vector3 hf = rig.Head.forward;
			hf.y = 0f;
			if (hf.sqrMagnitude > 0.01f)
			{
				hf.Normalize();
				float off = Vector3.SignedAngle(hf, want, Vector3.up);
				if (Mathf.Abs(off) > MaxNeck)
				{
					want = Quaternion.AngleAxis(Mathf.Sign(off) * MaxNeck, Vector3.up) * hf;
					if (menuClampLogs < 3 && Time.unscaledTime >= nextMenuClampLog)
					{
						menuClampLogs++;
						nextMenuClampLog = Time.unscaledTime + 10f;
						Plugin.L.LogInfo("Full body: in a menu the game faces the body " + off.ToString("0") + " deg off your head; kept within " + MaxNeck.ToString("0"));
					}
				}
			}
		}
		float a = 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime);
		facing = Quaternion.AngleAxis(Vector3.SignedAngle(facing, want, Vector3.up) * a, Vector3.up) * facing;
		float turn = Vector3.SignedAngle(pf, facing, Vector3.up);
		Quaternion cp = bodyT.parent.rotation;
		bodyT.localRotation = Quaternion.Inverse(cp) * Quaternion.AngleAxis(turn, Vector3.up) * cp * rest;
	}

	// A real torso doesn't turn when you only turn your head: the neck turns up to ~70 deg each way. The torso faces
	// where your hands are (square to the line between the controllers, when they are apart and in front of you) and
	// otherwise stays as it is; either way never more than MaxNeck off where your head looks, so a big look round
	// still brings the body along.
	private const float MaxNeck = 45f;

	private static Vector3 TorsoYaw(VRRig rig, Vector3 head)
	{
		Vector3 want = facing;
		Vector3 across = rig.RightHand.position - rig.LeftHand.position;
		across.y = 0f;
		if (across.magnitude > 0.15f * VRRig.S)
		{
			Vector3 hands = Vector3.Cross(across.normalized, Vector3.up);
			if (Vector3.Dot(hands, head) > 0f)
			{
				want = hands;
			}
		}
		float off = Vector3.SignedAngle(head, want, Vector3.up);
		if (Mathf.Abs(off) > MaxNeck)
		{
			want = Quaternion.AngleAxis(Mathf.Sign(off) * MaxNeck, Vector3.up) * head;
		}
		return want;
	}

	// test: the torso's turn from where your head looks
	private static float TorsoOffHead()
	{
		VRRig rig = VRRig.I;
		if (rig == null)
		{
			return 0f;
		}
		Vector3 hf = rig.Head.forward;
		hf.y = 0f;
		return hf.sqrMagnitude > 1e-4f ? Vector3.SignedAngle(hf, facing, Vector3.up) : 0f;
	}

	private static Vector3 BodyForward()
	{
		Vector3 f = player.forward;
		// the drawn body's facing, from shoulder to shoulder (BodyFacing turns avatarFull, not the character)
		Vector3 across = armR.Upper.position - armL.Upper.position;
		across.y = 0f;
		if (across.sqrMagnitude > 1e-4f)
		{
			f = Vector3.Cross(across.normalized, Vector3.up);
		}
		f.y = 0f;
		return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
	}

	// The game's poses turn the chest (holding a tool: the right shoulder ahead of the left); your chest faces
	// where the body does. The spine turns that back round the up axis, shared between its bones.
	private static float chestTwist;

	private static void Untwist()
	{
		Vector3 across = armR.Clavicle.position - armL.Clavicle.position;
		across.y = 0f;
		if (across.sqrMagnitude < 1e-6f || spine.Count == 0 || !hasFacing)
		{
			return;
		}
		Vector3 chest = Vector3.Cross(across.normalized, Vector3.up);
		chestTwist = Vector3.SignedAngle(chest, facing, Vector3.up);
		float share = Mathf.Clamp(chestTwist, -40f, 40f) / spine.Count;
		if (Mathf.Abs(share) < 0.05f)
		{
			return;
		}
		foreach (Transform b in spine)
		{
			b.rotation = Quaternion.AngleAxis(share, Vector3.up) * b.rotation;
		}
	}

	/// <summary>Test logs again from the start (after a body calibration).</summary>
	public static void RestartTrace()
	{
		traces = 0;
		torsoLogs = 0;
		calLogs = 0;
	}

	// ---------- torso: the head under your eyes ----------

	private static float nextTorsoLog;
	private static int torsoLogs;

	private static void Torso(VRRig rig, Vector3 up, Vector3 fwd)
	{
		MeasureEyes();
		// where the head bone goes: your eyes minus the eyes' offset from the head, turned as your head is (no roll)
		Transform hmd = rig.Head;
		Vector3 look = hmd.forward;
		Quaternion headTurn = Mathf.Abs(look.y) < 0.99f ? Quaternion.LookRotation(look, Vector3.up) : Quaternion.LookRotation(fwd, Vector3.up);
		Vector3 headTarget = hmd.position - headTurn * new Vector3(0f, eyeUp, eyeFwd);
		Vector3 h0 = head.position;
		Vector3 baseP = spine[0].position;
		float len = (h0 - baseP).magnitude;
		if (len < 0.1f)
		{
			return;
		}
		bool seated = headTarget.y - h0.y > 0.35f * len;
		if (torsoLogs < 15 && Time.unscaledTime >= nextTorsoLog)
		{
			// test: where the head is against where your eyes want it
			Vector3 dv = headTarget - h0;
			nextTorsoLog = Time.unscaledTime + 3f;
			torsoLogs++;
			Plugin.L.LogInfo("Full body: head " + dv.y.ToString("0.000") + " m below where it should be, " + new Vector3(dv.x, 0f, dv.z).magnitude.ToString("0.000")
				+ " m to the side; chest turned " + chestTwist.ToString("0") + " deg off the body's facing by the animation (turned back); spine " + len.ToString("0.000") + " m, eyes " + eyeUp.ToString("0.000") + " up / " + eyeFwd.ToString("0.000") + " forward of the head bone"
				+ (seated ? " - left as the game has it (sitting?)" : ""));
		}
		// sitting, lying, riding: the head far below your eyes - leave the body as the game has it
		if (seated)
		{
			return;
		}
		// the feet as animated, at the height HeldItem set the game's feet to (the ground)
		FootTarget(legL, out Vector3 flp, out Quaternion flr);
		FootTarget(legR, out Vector3 frp, out Quaternion frr);
		Vector3 off = headTarget - h0;
		// walked off in your room: the body follows only so far (RoomScale moves the character itself)
		Vector3 offH = Vector3.ClampMagnitude(new Vector3(off.x, 0f, off.z), 1.5f);
		// the spine bends for most of a short reach, the pelvis moves for the rest
		Vector3 bendH = Vector3.ClampMagnitude(offH, 0.5f * len) * 0.8f;
		Vector3 moveH = offH - bendH;
		Quaternion bend = Quaternion.FromToRotation(h0 - baseP, h0 + bendH - baseP);
		bend.ToAngleAxis(out float angle, out Vector3 axis);
		if (angle > 180f)
		{
			angle -= 360f;
		}
		angle = Mathf.Clamp(angle, -MaxBend, MaxBend);
		if (Mathf.Abs(angle) > 0.1f && axis.sqrMagnitude > 1e-6f)
		{
			float share = 1f / spine.Count;
			foreach (Transform b in spine)
			{
				b.rotation = Quaternion.AngleAxis(angle * share, axis) * b.rotation;
			}
		}
		// crouch: the pelvis goes down as far as the head is too high (not up: the legs don't stretch)
		float drop = Mathf.Max(0f, head.position.y - headTarget.y);
		float legLen = LegLength();
		drop = legLen > 0f ? Mathf.Min(drop, 0.6f * legLen) : 0f;
		Vector3 move = moveH - up * drop;
		// the feet where the game has them (on the ground), unless the body went further than a short step
		Vector3 feetAlong = moveH - Vector3.ClampMagnitude(moveH, PlantedReach);
		if (move.sqrMagnitude > 1e-6f)
		{
			pelvis.position += move;
		}
		PlantLeg(legL, flp + feetAlong, flr, fwd);
		PlantLeg(legR, frp + feetAlong, frr, fwd);
	}

	/// <summary>Full body: the character's eyes (between its eye bones) above its feet, game metres - the view's
	/// eye height (the game's first-person spot sits lower than the eyes). Held fixed between measures (eyeHeld);
	/// false until the first measure.</summary>
	public static bool EyeHeight(out float h)
	{
		h = 0f;
		if (!On || !built || gameEyeL == null || gameEyeR == null || gameEyeL.WasCollected || gameEyeR.WasCollected || player == null)
		{
			return false;
		}
		if (eyeWanted && stillFor >= EyeIdle && !HeldItem.PlayerBusy())
		{
			float m = 0.5f * (gameEyeL.position.y + gameEyeR.position.y) - player.position.y;
			if (m > 0.5f && m < 3.5f)
			{
				eyeWanted = false;
				Plugin.L.LogInfo("Full body: eye height measured " + m.ToString("F3") + " m (" + eyeWhy + ")" + (eyeHasHeld ? ", was " + eyeHeld.ToString("F3") : "") + "; held until the next change");
				eyeHeld = m;
				eyeHasHeld = true;
			}
		}
		h = eyeHeld;
		return eyeHasHeld;
	}

	// Between the game's eye bones (bn_eye_L/R_01 under the head), relative to its head bone: up and along the
	// game's facing.
	private static void MeasureEyes()
	{
		if (gameEyeL == null || gameEyeR == null || gameEyeL.WasCollected || gameEyeR.WasCollected || gameHead == null || HeldItem.PlayerBusy())
		{
			return;
		}
		Vector3 d = 0.5f * (gameEyeL.position + gameEyeR.position) - gameHead.position;
		float u = Mathf.Clamp(Vector3.Dot(d, Vector3.up), -0.2f, 0.4f);
		float f = Mathf.Clamp(Vector3.Dot(d, hasFacing ? gameFacing : player.forward), -0.2f, 0.4f);
		float a = 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime);
		eyeUp = Mathf.Lerp(eyeUp, u, a);
		eyeFwd = Mathf.Lerp(eyeFwd, f, a);
	}

	private static float LegLength()
	{
		Leg l = legL ?? legR;
		if (l == null)
		{
			return 0f;
		}
		return (l.Calf.position - l.Thigh.position).magnitude + l.Calf.TransformVector(l.EndLocal).magnitude;
	}

	private static void FootTarget(Leg leg, out Vector3 p, out Quaternion r)
	{
		p = Vector3.zero;
		r = Quaternion.identity;
		if (leg == null)
		{
			return;
		}
		p = leg.Foot.position;
		r = leg.Foot.rotation;
		if (leg.GameFoot != null && !leg.GameFoot.WasCollected)
		{
			p.y = leg.GameFoot.position.y;
		}
	}

	private static void PlantLeg(Leg leg, Vector3 p, Quaternion r, Vector3 fwd)
	{
		if (leg == null)
		{
			return;
		}
		// the knee points forward
		Vector3 pole = leg.Thigh.position + fwd * 2f;
		TwoBone(leg.Thigh, leg.Calf, leg.EndLocal, p, pole, 1f);
		leg.Foot.SetPositionAndRotation(p, r);
	}

	// ---------- arms ----------

	private static void ReachArm(Arm arm, Vector3 p, Quaternion r, Vector3 up, Vector3 fwd, Vector3 side)
	{
		if (calibrated)
		{
			Calibrate(arm, side);
		}
		Vector3 a = arm.Upper.position;
		float l1 = (arm.Lower.position - a).magnitude;
		float l2 = arm.Lower.TransformVector(arm.EndLocal).magnitude;
		float reach = (p - a).magnitude / Mathf.Max(l1 + l2, 1e-4f);
		// a long reach: the shoulder comes along a little
		if (reach > 0.75f)
		{
			Vector3 from = a - arm.Clavicle.position;
			Vector3 to = p - arm.Clavicle.position;
			float w = Mathf.Clamp01((reach - 0.75f) / 0.5f) * 0.3f;
			Quaternion q = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(from, to), w);
			q.ToAngleAxis(out float ang, out Vector3 ax);
			if (ang > 180f)
			{
				ang -= 360f;
			}
			ang = Mathf.Clamp(ang, -25f, 25f);
			if (Mathf.Abs(ang) > 0.1f && ax.sqrMagnitude > 1e-6f)
			{
				arm.Clavicle.rotation = Quaternion.AngleAxis(ang, ax) * arm.Clavicle.rotation;
			}
		}
		// the elbow: down, out and a little back, unless your forearm's direction says otherwise - the elbow is
		// where the forearm comes from (wrist across your face to read the watch: elbow out to the side). Only the side, not the place: the IK keeps the elbow on that side and bends
		// it as the hand comes closer or goes away (a real wrist bends; the elbow stays where it is). The hand's
		// direction counts by how far it points off the shoulder-hand line (fully at 30 deg): with the arm near
		// straight it says nothing, and the elbow stays down. That way is never above level.
		Vector3 rest = (-up * 1f + side * 0.6f - fwd * 0.4f).normalized;
		float foreLen = arm.Lower.TransformVector(arm.EndLocal).magnitude;
		Vector3 sa = arm.Upper.position;
		Vector3 line = p - sa;
		Vector3 want = rest;
		if (line.sqrMagnitude > 1e-6f)
		{
			line.Normalize();
			// your forearm's own line, measured in the body calibration in the controller's space: turning the palm
			// turns the controller round that line, so it - and the elbow - stays put (the pointing ray, the old cue,
			// sweeps round it as the palm turns and took the elbow round with it)
			VRRig rig = VRRig.I;
			Transform ctl = rig != null ? (arm.Left ? rig.LeftHand : rig.RightHand) : null;
			arm.CueFromForearm = calibrated && body.HasAxes && ctl != null;
			Vector3 cue = arm.CueFromForearm ? ForearmCue(arm, ctl, sa, p, line, foreLen) : -(r * arm.Knuckles).normalized;
			cue -= Vector3.Dot(cue, line) * line;
			Vector3 restPerp = rest - Vector3.Dot(rest, line) * line;
			float w = Mathf.Clamp01(cue.magnitude / 0.5f);
			arm.CueW = w;
			if (restPerp.sqrMagnitude > 1e-6f)
			{
				want = restPerp.normalized * (1f - w) + (w > 0f ? cue.normalized * w : Vector3.zero);
				want = want.sqrMagnitude > 1e-6f ? want.normalized : restPerp.normalized;
				// the body is in the way: round the shoulder-hand line the elbow goes out from its resting place (up
				// to the side for the watch) but at most ElbowIn toward the body - a bent wrist (palm out, circling)
				// pointed the controller's forearm line inward and took the elbow into the chest (trace: 0.22 m in)
				Vector3 outP = side - Vector3.Dot(side, line) * line;
				if (outP.sqrMagnitude > 1e-6f)
				{
					Vector3 rp = restPerp.normalized;
					float phi = Vector3.SignedAngle(rp, want, line);
					float outSign = Mathf.Sign(Vector3.SignedAngle(rp, outP.normalized, line));
					float o = phi * outSign;
					if (o < -ElbowIn)
					{
						want = Quaternion.AngleAxis(-ElbowIn * outSign, line) * rp;
					}
				}
			}
		}
		float upC = Vector3.Dot(want, up);
		if (upC > 0f)
		{
			want -= up * upC;
			want = want.sqrMagnitude > 1e-6f ? want.normalized : rest;
		}
		if (!arm.HasPole || want.sqrMagnitude < 0.5f)
		{
			arm.PoleDir = want.sqrMagnitude > 0.5f ? want : -up;
			arm.HasPole = true;
		}
		else
		{
			arm.PoleDir = Vector3.Slerp(arm.PoleDir, want, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
		}
		// the elbow on that side; the wrist's turn goes to the forearm (TwistForearm), never to the shoulder
		Vector3 bendDir = ElbowIK(arm.Upper, arm.Lower, arm.EndLocal, p, arm.Upper.position + arm.PoleDir, MaxStretch, ref arm.ZSign, out float bend, out float animBend);
		TwistForearm(arm, r, bendDir, bend, animBend);
		Trace(arm, bend, up, fwd, side);
		// on a tool's handle the hand stays on it (the handle's line through the fist), however bent the wrist
		arm.Hand.SetPositionAndRotation(p, arm.OnTool ? r : LimitWrist(arm, r));
	}


	// The elbow's side from your forearm, with the wrist bent as far as it goes (spider-man: back ~90 deg, arms
	// brought in). The controller only gives the forearm's line with a straight wrist (the calibration); bent, that
	// line turns with the hand. The arm's lengths put the forearm on a cone round the shoulder-hand line; each place
	// on it needs some wrist bend (round the thumb-to-little-finger line) and sideways bend to reach the hand, and the
	// elbow stays put while that is within the wrist's range (the lazy elbow below). Returns the way from the wrist
	// to the elbow.
	private static Vector3 ForearmCue(Arm arm, Transform ctl, Vector3 sa, Vector3 p, Vector3 line, float foreLen)
	{
		Vector3 axL = arm.Left ? body.AxisL : body.AxisR;
		Vector3 c = (ctl.rotation * axL).normalized;
		// the thumb line: measured in the calibration (bending the wrists), else the controller's handle (its grip z)
		// square to your forearm's line - off by 20-30 deg for you (trace: wrist bends of 100-112 deg needed)
		Vector3 tLocal = body.HasFlex ? (arm.Left ? body.FlexL : body.FlexR) : Vector3.forward - Vector3.Dot(Vector3.forward, axL) * axL;
		if (tLocal.sqrMagnitude < 1e-4f)
		{
			arm.CueTrust = 0f;
			return -line;
		}
		Vector3 tl = (ctl.rotation * tLocal).normalized;
		float u1 = (arm.Lower.position - sa).magnitude;
		float dd = Mathf.Clamp((p - sa).magnitude, Mathf.Abs(u1 - foreLen) + 1e-4f, u1 + foreLen - 1e-4f);
		float g = Mathf.Acos(Mathf.Clamp((foreLen * foreLen + dd * dd - u1 * u1) / (2f * foreLen * dd), -1f, 1f));
		float sg = Mathf.Sin(g), cg = Mathf.Cos(g);
		Vector3 e1 = Vector3.Cross(line, Mathf.Abs(line.y) < 0.9f ? Vector3.up : Vector3.forward).normalized;
		Vector3 e2 = Vector3.Cross(line, e1);
		// The arm (nearly) straight: where the elbow points tells nothing about the hand, and the controller's line
		// swings with a bent wrist - it spun the straight arm round its length (trace: right arm at bend 2, the line
		// 76-96 deg off and back). No pull at all then (the elbow rests down and out, the hand's turn is the
		// forearm's).
		if (sg < 0.05f)
		{
			arm.HasFore = false;
			arm.CueTrust = 0f;
			return -line;
		}
		// The lazy elbow: every place on the cone (5 deg apart) gets the wrist strain it needs - bend back/forward
		// (out of 70 deg) and sideways (out of 25) together. The elbow stays where it was while that strain is within
		// the wrist's range, else moves to the nearest place that is; with none, the least strained. Tested on made-up
		// wrist circles (.decomp/avatar/lazyelbow.py): the elbow wanders 0.01 m (0.35 m picking the least strain each
		// frame), forearm >30 deg off in 4.0% of frames (11.1%).
		bool keep = arm.HasFore && Time.unscaledTime - arm.ForeAt < 0.5f;
		Vector3 f = Vector3.zero, nearOk = Vector3.zero, least = Vector3.zero;
		float bestLeast = float.MaxValue, bestNear = -2f, bestNearOk = -2f;
		for (int i = 0; i < 72; i++)
		{
			float q = i * 5f * Mathf.Deg2Rad;
			Vector3 fi = cg * line + sg * (Mathf.Cos(q) * e1 + Mathf.Sin(q) * e2);
			float st = WristStrain(fi, c, tl);
			if (st < bestLeast)
			{
				bestLeast = st;
				least = fi;
			}
			if (!keep)
			{
				continue;
			}
			float near = Vector3.Dot(fi, arm.ForeDir);
			if (near > bestNear)
			{
				bestNear = near;
				f = st <= LazyOk ? fi : Vector3.zero;
			}
			if (st <= LazyOk && near > bestNearOk)
			{
				bestNearOk = near;
				nearOk = fi;
			}
		}
		if (f == Vector3.zero)
		{
			f = bestNearOk > -2f ? nearOk : least;
		}
		arm.ForeDir = f;
		arm.ForeAt = Time.unscaledTime;
		arm.HasFore = true;
		arm.CueTrust = Vector3.Angle(f, c);
		return -f;
	}

	// how much wrist strain the lazy elbow lets pass before moving (1 = the wrist's whole range)
	private const float LazyOk = 1f;

	private static float WristStrain(Vector3 f, Vector3 c, Vector3 tl)
	{
		float dot = Vector3.Dot(f, tl);
		float dev = Mathf.Asin(Mathf.Clamp(Mathf.Abs(dot), 0f, 1f)) * Mathf.Rad2Deg;
		float flex = Vector3.Angle(f - dot * tl, c);
		float x = flex / 70f, y = dev / 25f;
		return Mathf.Sqrt(x * x + y * y);
	}

	// The drawn hand bends at most MaxWrist from its forearm (a real wrist: ~70-85 back or forward): where the
	// controller says more (the forearm guessed wrong, or a pose the wrist can't make) the hand stops there instead
	// of folding the wrist over. Only the drawn hand - the game's hand and tool keep the controller.
	private const float MaxWrist = 85f;

	private static Quaternion LimitWrist(Arm arm, Quaternion r)
	{
		Vector3 axis = arm.Lower.TransformVector(arm.EndLocal);
		if (axis.sqrMagnitude < 1e-8f)
		{
			return r;
		}
		axis.Normalize();
		Vector3 k = r * arm.Knuckles;
		float a = Vector3.Angle(axis, k);
		if (a <= MaxWrist)
		{
			return r;
		}
		Quaternion back = Quaternion.FromToRotation(k, axis);
		back.ToAngleAxis(out float ang, out Vector3 ax);
		return Quaternion.AngleAxis(a - MaxWrist, ax) * r;
	}

	// how far the elbow may swing toward the body from its resting place (down, out, a little back), round the
	// shoulder-hand line
	private const float ElbowIn = 20f;

	// test: a line each time the wrist has turned 8 deg more (at most 10 a second, 300 in all): the elbow's place
	// from the shoulder in the body's frame (out, up, forward), and how far your measured forearm line is from the
	// character's forearm
	private static int traces;

	private static void Trace(Arm arm, float bend, Vector3 up, Vector3 fwd, Vector3 side)
	{
		if (traces >= 300 || !arm.HasRoll || Mathf.Abs(arm.Roll - arm.TraceRoll) < 8f || Time.unscaledTime < arm.TraceAt)
		{
			return;
		}
		arm.TraceRoll = arm.Roll;
		arm.TraceAt = Time.unscaledTime + 0.1f;
		traces++;
		float s = VRRig.S;
		Vector3 e = (arm.Lower.position - arm.Upper.position) / s;
		string axisOff = "";
		VRRig rig = VRRig.I;
		if (calibrated && body.HasAxes && rig != null)
		{
			Transform ctl = arm.Left ? rig.LeftHand : rig.RightHand;
			Vector3 fore = arm.Lower.TransformVector(arm.EndLocal);
			axisOff = ", your forearm line " + Vector3.Angle(ctl.rotation * (arm.Left ? body.AxisL : body.AxisR), fore).ToString("0") + " deg off the character's";
		}
		Plugin.L.LogInfo("Full body trace " + (arm.Left ? "L" : "R") + ": wrist " + arm.Roll.ToString("0") + ", bend " + bend.ToString("0") + ", elbow from shoulder out " + Vector3.Dot(e, side).ToString("0.00")
			+ " up " + Vector3.Dot(e, up).ToString("0.00") + " fwd " + Vector3.Dot(e, fwd).ToString("0.00") + ", cue x" + arm.CueW.ToString("0.00") + ", wrist bent " + arm.CueTrust.ToString("0") + " deg" + ", hinge side " + arm.ZSign + axisOff + ", chest twist " + chestTwist.ToString("0") + ", torso " + TorsoOffHead().ToString("0") + " deg off your head");
	}

	// With the body calibration: the arm takes your length (upper arm and forearm lengthened or shortened by the
	// same share: your shoulder-to-fist length - half the span less the shoulders' half width - over the
	// character's, from its shoulder joint to the middle of its fist), so the elbow bends where yours does; and
	// the collarbone turns (at most 20 deg) to put the shoulder joint where yours is.
	private static void Calibrate(Arm arm, Vector3 side)
	{
		float sc = VRRig.S;
		float l1 = (arm.Lower.position - arm.Upper.position).magnitude;
		float l2 = arm.Lower.TransformVector(arm.EndLocal).magnitude;
		HeldItem.GripFrame g = HeldItem.Grip(arm.GameHand);
		float grip = g != null && g.Ok ? g.G.magnitude : 0f;
		float mine = 0.5f * body.Span * sc - halfShoulders - grip;
		float f = l1 + l2 > 1e-4f ? Mathf.Clamp(mine / (l1 + l2), 0.8f, 1.4f) : 1f;
		if (Mathf.Abs(f - 1f) > 0.005f)
		{
			arm.Lower.localPosition *= f;
			arm.EndLocal *= f;
		}
		float err = 0f;
		if (anchorOn)
		{
			Vector3 target = arm.Left ? shoulderL : shoulderR;
			Vector3 from = arm.Upper.position - arm.Clavicle.position;
			Vector3 to = target - arm.Clavicle.position;
			err = (target - arm.Upper.position).magnitude / sc;
			Quaternion q = Quaternion.FromToRotation(from, to);
			q.ToAngleAxis(out float ang, out Vector3 ax);
			if (ang > 180f)
			{
				ang -= 360f;
			}
			ang = Mathf.Clamp(ang, -20f, 20f);
			if (Mathf.Abs(ang) > 0.1f && ax.sqrMagnitude > 1e-6f)
			{
				arm.Clavicle.rotation = Quaternion.AngleAxis(ang, ax) * arm.Clavicle.rotation;
			}
		}
		if (calLogs < 6 && Time.unscaledTime >= nextCalLog)
		{
			nextCalLog = Time.unscaledTime + 3f;
			calLogs++;
			Plugin.L.LogInfo("Full body: calibrated " + (arm.Left ? "left" : "right") + " arm x" + f.ToString("0.00") + " (yours " + ((mine + grip) / sc).ToString("0.00")
				+ " m to the fist, the character's " + ((l1 + l2 + grip) / sc).ToString("0.00") + " m)" + (anchorOn ? ", shoulder " + err.ToString("0.000") + " m off yours before the collarbone turn" : ""));
		}
	}

	private static float nextCalLog;

	// The hand's turn round the forearm from thumb-up in all 851 clips (left arm, 23,402 samples; the right is its
	// mirror image): 1% below -82 deg, 1% above 98 (.decomp/avatar/roll.py). The forearm keeps to that.
	private const float RollMin = -82f;
	private const float RollMax = 98f;

	// Turning your wrist: the rig carries the forearm's skin on two bones - Bip001 Forearm (the elbow half) and
	// bn_foreArm_twist_L/R_01 (at the elbow, on the forearm's axis, its share of the skin 0.1 at 30% of the forearm,
	// 0.4 at 70%, 0.87 at 90%, 0.36 at the wrist with the hand's 0.6; the same in the body, gloves, wrist pieces and
	// sleeves). The game's clips turn the twist bone half the hand's roll (ratio.py: 0.50 in all clips) and the skin
	// is weighted for that; the twist bone keeps that share of what your hand adds. (All of it - tried - turned the
	// skin near the elbow too far: a candy wrap with the palm up.)
	private const float TwistShare = 0.5f;

	// The roll is measured from a real arm's neutral - the thumb toward the upper arm's side of the forearm (thumb
	// up with the elbow down), fixed to the forearm by the elbow's hinge so it can't flip when the elbow folds
	// far (from the elbow's direction, it turned over past ~150 deg of bend) - for the hand you hold and for the hand as the animation holds it on the
	// forearm; the twist bone turns by the difference. Palm up and palm down are then about +-90 deg from neutral
	// and never meet at 180 (measured from the animation's own hand instead, a palm-down animation put palm up at
	// 180 deg, where the turn flips to the other way round and the forearm turned over).
	private static void TwistForearm(Arm arm, Quaternion handRot, Vector3 bendDir, float bend, float animBend)
	{
		Vector3 axis = arm.Lower.TransformVector(arm.EndLocal);
		if (axis.sqrMagnitude < 1e-8f || !arm.HasThumb)
		{
			return;
		}
		axis.Normalize();
		if (!Neutral(arm, axis, out Vector3 neutral))
		{
			return;
		}
		float lo = arm.Left ? RollMin : -RollMax, hi = arm.Left ? RollMax : -RollMin;
		// your wrist's turn, followed from frame to frame: past half a turn it reads as the other way round (+181 =
		// -179), which flipped the forearm 220 deg backwards (armsim.py); it takes the value nearest the last one
		float raw = RollFrom(neutral, Unbent(arm, handRot, axis), axis);
		if (!arm.HasRoll || Time.unscaledTime - arm.RollAt > 0.5f)
		{
			arm.Roll = raw;
			arm.HasRoll = true;
		}
		else
		{
			// no forearm turns further than its range: the turn stops there (a bent wrist read as more turn went on
			// to -245 and then wrapped round to +100, flipping the forearm). It is compared with the hand anew each
			// frame, so it follows again as soon as the hand comes back - no offset is left.
			arm.Roll = Mathf.Clamp(arm.Roll + Wrap(raw - Wrap(arm.Roll)), lo - 30f, hi + 30f);
		}
		arm.RollAt = Time.unscaledTime;
		float want = Mathf.Clamp(arm.Roll, lo - 20f, hi + 20f);
		float anim = Mathf.Clamp(RollFrom(neutral, Unbent(arm, arm.Lower.rotation * arm.EndLocalRot, axis), axis), lo - 20f, hi + 20f);
		float angle = want - anim;
		if (Time.unscaledTime >= arm.NextLog && arm.Logs < 20)
		{
			// test: the elbow and the wrist's roll
			arm.NextLog = Time.unscaledTime + 2f;
			arm.Logs++;
			Plugin.L.LogInfo("Full body: " + (arm.Left ? "left" : "right") + " arm: elbow bend " + bend.ToString("0") + " (animation " + animBend.ToString("0") + "), elbow toward up "
				+ Vector3.Dot(bendDir, Vector3.up).ToString("0.00") + ", wrist roll from thumb-up " + arm.Roll.ToString("0") + (want != arm.Roll ? " (forearm stops at " + want.ToString("0") + ")" : "") + " (animation " + anim.ToString("0") + "), twist bone turned "
				+ (angle * TwistShare).ToString("0") + " deg, torso " + TorsoOffHead().ToString("0") + " deg off your head, elbow side from " + (arm.CueFromForearm ? "your forearm" : "the pointing ray") + " x" + arm.CueW.ToString("0.00"));
		}
		if (Mathf.Abs(angle) < 0.5f)
		{
			return;
		}
		// the twist bone sits on the forearm's axis: turned round it, it stays in place
		foreach (Transform t in arm.Twist)
		{
			t.rotation = Quaternion.AngleAxis(angle * TwistShare, axis) * t.rotation;
		}
	}

	// Thumb-up: toward the upper arm's side of the forearm, square to it - in the forearm's own space a fixed way (it
	// only bends round its z, and always the same way round: in the clips the bend is above +5 deg in 99% of 20,846
	// samples): the upper arm's direction as a 90 deg bend would see it, off the forearm's axis.
	private static bool Neutral(Arm arm, Vector3 axis, out Vector3 neutral)
	{
		neutral = Vector3.zero;
		Vector3 e = arm.EndLocal.normalized;
		Vector3 u = Quaternion.AngleAxis(-90f, Vector3.forward) * (-arm.Lower.localPosition.normalized);
		u -= Vector3.Dot(u, e) * e;
		if (u.sqrMagnitude < 1e-6f)
		{
			return false;
		}
		neutral = arm.Lower.rotation * u.normalized;
		neutral -= Vector3.Dot(neutral, axis) * axis;
		if (neutral.sqrMagnitude < 1e-6f)
		{
			return false;
		}
		neutral.Normalize();
		return true;
	}

	// Which way the forearm is turned, read from the hand with the wrist's bend left out. Bending the wrist (back for
	// the web-shooter, sideways, round in circles) moves the thumb too and was read as the forearm turning (trace: -8
	// to +96 with the forearm still). A wrist bends back/forward round a line fixed in the forearm and sideways round
	// one fixed in the hand, so the palm's normal stays square to the forearm's bend line - that line (square to the
	// forearm and to the palm's normal) is the forearm's turn. As the wrist bends towards 90 deg the palm faces along
	// the forearm and that gets unsure; from there on the hand is turned back by the smallest turn that puts its
	// knuckles on the forearm's line (swing-twist), right for a bend one way. Checked with the rig's hand
	// (.decomp/avatar/unbend2.py): exact for bends back, sideways, both, and wrist circles; 11 deg off at 75 + 25.
	private static Vector3 Unbent(Arm arm, Quaternion handRot, Vector3 axis)
	{
		Vector3 k = handRot * arm.Knuckles, t = handRot * arm.Thumb;
		Vector3 sw = Quaternion.FromToRotation(k, axis) * t;
		sw -= Vector3.Dot(sw, axis) * axis;
		Vector3 palm = Vector3.Cross(k, t).normalized;
		Vector3 bendLine = Vector3.Cross(axis, palm);
		if (bendLine.sqrMagnitude < 1e-6f || sw.sqrMagnitude < 1e-8f)
		{
			return sw;
		}
		bendLine.Normalize();
		sw.Normalize();
		if (Vector3.Dot(bendLine, sw) < 0f)
		{
			bendLine = -bendLine;
		}
		float wA = Mathf.Clamp01((0.985f - Mathf.Abs(Vector3.Dot(palm, axis))) / 0.045f);
		return Vector3.Slerp(sw, bendLine, wA);
	}

	private static float RollFrom(Vector3 neutral, Vector3 thumb, Vector3 axis)
	{
		thumb -= Vector3.Dot(thumb, axis) * axis;
		return thumb.sqrMagnitude < 1e-8f ? 0f : Vector3.SignedAngle(neutral, thumb, axis);
	}

	// The arm's two-bone IK with the elbow as the hinge it is: in all 851 clips (about 21,000 samples an arm) the
	// forearm turns in the upper arm only round its local z (.decomp/avatar/hinge.py). So the upper arm is turned
	// so its z is square to the plane of shoulder, elbow and hand, and the forearm only bends round z, the same way
	// as the animation bends it (never backwards). The upper arm's roll follows from where the elbow points, as a
	// real one does; the wrist's roll goes to the twist bone (TwistForearm).
	private static Vector3 ElbowIK(Transform upper, Transform lower, Vector3 endLocal, Vector3 p, Vector3 pole, float maxStretch, ref int zSign, out float bendOut, out float animOut)
	{
		bendOut = animOut = 0f;
		Vector3 a = upper.position;
		float l1 = (lower.position - a).magnitude;
		float l2 = lower.TransformVector(endLocal).magnitude;
		Vector3 toP = p - a;
		float dist = toP.magnitude;
		if (l1 < 1e-4f || l2 < 1e-4f || dist < 1e-4f)
		{
			return Vector3.down;
		}
		float s = Mathf.Clamp(dist / (l1 + l2), 1f, maxStretch);
		if (s > 1.0005f)
		{
			lower.localPosition *= s;
			l1 *= s;
			l2 *= s;
		}
		float d = Mathf.Clamp(dist, Mathf.Abs(l1 - l2) + 1e-4f, l1 + l2 - 1e-4f);
		Vector3 dir = toP / dist;
		float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
		float sinA = Mathf.Sqrt(1f - cosA * cosA);
		Vector3 bendDir = pole - a;
		bendDir -= Vector3.Dot(bendDir, dir) * dir;
		if (bendDir.sqrMagnitude < 1e-8f)
		{
			bendDir = Vector3.Cross(dir, Vector3.right);
		}
		bendDir.Normalize();
		Vector3 joint = a + dir * (l1 * cosA) + bendDir * (l1 * sinA);
		Vector3 dirJ = (joint - a).normalized;
		Vector3 n = Vector3.Cross(dir, bendDir).normalized;
		// the animation's bend (round z): the side the elbow bends to
		Quaternion lq = lower.localRotation;
		float animBend = Wrap(2f * Mathf.Atan2(lq.z, lq.w) * Mathf.Rad2Deg);
		// the upper arm's frame: its child's direction and its z, in its own space and in the world
		Vector3 cl = lower.localPosition.normalized;
		Vector3 zl = (Vector3.forward - Vector3.Dot(Vector3.forward, cl) * cl).normalized;
		Vector3 yl = Vector3.Cross(zl, cl);
		Quaternion localFrame = Quaternion.LookRotation(zl, yl);
		Quaternion best = upper.rotation;
		float bestBend = 0f;
		bool found = false;
		// The upper arm's z goes one of two ways; the one that bends the elbow forward (positive) is right. That side
		// is the rig's and never changes - but with the arm (nearly) straight both bend ~0 and the pick flipped from
		// frame to frame, turning the whole arm round its length. So the side, once a clear bend (>10 deg) showed it,
		// is kept; the other only for a clearly backward bend.
		float first = zSign != 0 ? zSign : 1f;
		foreach (float sign in new[] { first, -first })
		{
			Vector3 zw = sign * n;
			zw = (zw - Vector3.Dot(zw, dirJ) * dirJ).normalized;
			Quaternion u = Quaternion.LookRotation(zw, Vector3.Cross(zw, dirJ)) * Quaternion.Inverse(localFrame);
			// the bend round z that points the forearm at p
			Vector3 dl = Quaternion.Inverse(u) * (p - joint);
			float bend = Wrap((Mathf.Atan2(dl.y, dl.x) - Mathf.Atan2(endLocal.y, endLocal.x)) * Mathf.Rad2Deg);
			// the elbow bends one way only (positive round z: 99% of the clips' samples above +5 deg)
			if (zSign != 0 && !found && bend >= -10f)
			{
				best = u;
				bestBend = bend;
				found = true;
				break;
			}
			if (!found || bend >= 0f)
			{
				best = u;
				bestBend = bend;
				found = true;
				if (bend >= 0f)
				{
					break;
				}
			}
		}
		if (bestBend > 10f)
		{
			zSign = Vector3.Dot(best * Vector3.forward, n) > 0f ? 1 : -1;
		}
		upper.rotation = best;
		lower.localRotation = Quaternion.AngleAxis(bestBend, Vector3.forward);
		bendOut = bestBend;
		animOut = animBend;
		return bendDir;
	}

	private static float Wrap(float a)
	{
		a %= 360f;
		return a > 180f ? a - 360f : (a < -180f ? a + 360f : a);
	}

	// Two-bone IK: upper and lower turn so the end (endLocal in lower's space: where the game's animation has it)
	// reaches p, the middle joint toward pole. Both bones may stretch up to maxStretch when p is out of reach. The
	// caller puts the end bone itself on p.
	private static void TwoBone(Transform upper, Transform lower, Vector3 endLocal, Vector3 p, Vector3 pole, float maxStretch)
	{
		Vector3 a = upper.position;
		float l1 = (lower.position - a).magnitude;
		float l2 = lower.TransformVector(endLocal).magnitude;
		if (l1 < 1e-4f || l2 < 1e-4f)
		{
			return;
		}
		Vector3 toP = p - a;
		float dist = toP.magnitude;
		if (dist < 1e-4f)
		{
			return;
		}
		// out of reach: stretch both bones by the same share (the joints' local offsets)
		float s = Mathf.Clamp(dist / (l1 + l2), 1f, maxStretch);
		if (s > 1.0005f)
		{
			lower.localPosition *= s;
			l1 *= s;
			l2 *= s;
		}
		float d = Mathf.Clamp(dist, Mathf.Abs(l1 - l2) + 1e-4f, l1 + l2 - 1e-4f);
		Vector3 dir = toP / dist;
		float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
		float sinA = Mathf.Sqrt(1f - cosA * cosA);
		Vector3 bendDir = pole - a;
		bendDir -= Vector3.Dot(bendDir, dir) * dir;
		if (bendDir.sqrMagnitude < 1e-8f)
		{
			bendDir = Vector3.Cross(dir, Vector3.right);
		}
		bendDir.Normalize();
		Vector3 joint = a + dir * (l1 * cosA) + bendDir * (l1 * sinA);
		upper.rotation = Quaternion.FromToRotation(lower.position - a, joint - a) * upper.rotation;
		lower.rotation = Quaternion.FromToRotation(lower.TransformVector(endLocal), p - lower.position) * lower.rotation;
	}

	private static void Log(string msg)
	{
		if (logs++ < 10)
		{
			Plugin.L.LogWarning("Full body: " + msg);
		}
	}
}
