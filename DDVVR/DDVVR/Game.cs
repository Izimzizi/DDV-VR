using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem.Collections.Generic;
using Mdl.Avatar;
using Mdl.Ftue.Cutscenes;
using Mdl.Systems;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DDVVR;

internal static class Game
{
	public static PlayerAvatar Ply;

	public static Transform PlayerT;

	public static Camera MainCam;

	private static Transform headBone;

	public static bool Driving;

	public static bool MenuContext;

	public static bool BuildMode;

	private static bool lastBuild;

	private static float camPitch;

	public static bool Paused;

	public static bool HasGameYaw;

	public static float GameYaw;

	public static bool FirstPerson;

	public static Quaternion AimRot = Quaternion.identity;

	public static Vector3 AimPos;

	public static Vector2 AimStick;

	private static float nextFind;

	private static float diagAt = -1f;

	private static bool diagDone;

	private static Vector3 camPos;

	private static Vector3 smoothAnchor;

	private static float camYaw;

	private static bool haveCamPos;

	private static bool haveSmooth;

	private static IntPtr lastMainCam;

	private static IntPtr lastPlayer;

	private static float nextCopy;

	private static bool lastFirst;

	private static int lastState = -1;

	private static int stateLogs;

	private static readonly System.Collections.Generic.Dictionary<IntPtr, System.Collections.Generic.KeyValuePair<Camera, int>> blanked = new System.Collections.Generic.Dictionary<IntPtr, System.Collections.Generic.KeyValuePair<Camera, int>>();

	private static readonly System.Collections.Generic.Dictionary<IntPtr, bool> savedPost = new System.Collections.Generic.Dictionary<IntPtr, bool>();

	private static string lastFlatMode;

	private static bool lastEyePost;

	private static bool lastEyeOcc;

	private static bool menuCamOn;

	private static float nextMenuCam;

	private static Transform fpAnchor;

	private static IntPtr fpOwner;

	public static bool InCutscene;

	// The game world has been played in since the title screen (player and game camera on, no menu).
	public static bool InWorld;

	private static bool lastMenu;

	private static Camera cutCam;

	private static float nextCut;

	private static bool cutLogged;

	public static float MeleeLockUntil;

	private static float lockedEyeY;

	private static bool haveLockedEye;

	private static bool loggedOverlay;

	private const int LiteMask = 3932176;

	private static bool liteOn;

	public static int OverlayRenderer = -1;

	public static Transform Body => PlayerT;

	public static Camera BaseCam => MainCam;

	public static void Tick()
	{
		if (Time.unscaledTime > nextFind || (Ply != null && Ply.WasCollected) || (MainCam != null && MainCam.WasCollected))
		{
			nextFind = Time.unscaledTime + 1f;
			{ long tq = PerfDiag.Now; Find(); PerfDiag.Named("tick: Game.Find", tq); }
		}
		bool flag = Time.timeScale < 0.01f;
		bool flag2 = false;
		bool flag3 = false;
		try
		{
			flag2 = Ply != null && Ply.isActiveAndEnabled;
		}
		catch
		{
		}
		try
		{
			flag3 = MainCam != null && MainCam.isActiveAndEnabled;
		}
		catch
		{
		}
		long tc = PerfDiag.Now;
		bool? flag4 = RewiredBridge.CategoryOn("PlayerMovement");
		bool flag5 = flag4 ?? true;
		Paused = flag;
		bool flag6 = MenuCamActive();
		bool flag7 = RewiredBridge.CategoryOn("FishingMinigame") == true;
		PerfDiag.Named("tick: Rewired categories + menu cameras", tc);
		bool flag8 = (flag || !flag2 || !flag3 || (!flag5 && !HandHud.WheelOpen && !flag7)) | flag6;
		int num = (int)((flag ? 1u : 0u) | (uint)(flag2 ? 2 : 0) | (uint)(flag3 ? 4 : 0)) | ((!flag4.HasValue) ? 8 : (flag5 ? 16 : 0));
		if (num != lastState)
		{
			lastState = num;
			if (stateLogs++ < 60)
			{
				Plugin.L.LogInfo("Menu " + (flag8 ? "on" : "off") + " (paused " + flag + ", player " + flag2 + ", camera " + flag3 + ", walking controls " + ((!flag4.HasValue) ? "unknown" : flag5.ToString()) + ")");
			}
		}
		MenuContext = flag8;
		BuildMode = (RewiredBridge.CategoryOn("GridEditMovement") == true && !flag) & flag3;
		if (BuildMode != lastBuild)
		{
			lastBuild = BuildMode;
			Plugin.L.LogInfo(BuildMode ? ("Build mode: plain gamepad controls, the view tilts with the game's camera (x" + Plugin.BuildModeTilt.Value.ToString("0.##") + ")") : "Build mode off");
			haveSmooth = false;
			VRRig.I?.RequestRecenter();
		}
		VRRig i = VRRig.I;
		Driving = ((VRRig.Ready && i != null && i.TrackingValid) & flag2 & flag3) && !flag8;
		HasGameYaw = haveCamPos;
		if (VRRig.Ready && !ItemCalibration.Active && !ItemCalibration.WaitRelease && VRInput.ViewTogglePressed())
		{
			Plugin.ViewMode.Value = ((Plugin.ViewMode.Value == "FirstPerson") ? "Normal" : "FirstPerson");
			VRInput.Haptic(mainHand: true, 0.4f, 0.05f);
			Plugin.L.LogInfo("View: " + Plugin.ViewMode.Value);
		}
		long tcs = PerfDiag.Now;
		InCutscene = CutsceneOn();
		PerfDiag.Named("tick: CutsceneOn", tcs);
		if (MenuFallback.OnStartMenu)
		{
			InWorld = false;
		}
		else if (flag2 && flag3 && !flag8)
		{
			InWorld = true;
		}
		MenuTheater.Set(Plugin.MenuTheater.Value && !InWorld && !InCutscene);
		// Menus: the game switches its camera off for its menu screens (map, quest log, settings...) or shows
		// them with a UI camera; first person stays on for those. When the game keeps its own camera on and
		// takes the walking controls with no menu screen (build mode, wardrobe, conversations) it is showing
		// something with that camera, so the view goes to it as before.
		bool flag11 = !flag8 || (Plugin.MenusInFirstPerson.Value && InWorld && (!flag3 || flag6));
		FirstPerson = (Plugin.ViewMode.Value == "FirstPerson" && PlayerT != null) & flag2 && flag11 && !InCutscene && !MenuTheater.Active;
		if (flag8 != lastMenu)
		{
			lastMenu = flag8;
			if (flag8)
			{
				UIPanel.RecenterForMenu();
			}
		}
		if (FirstPerson != lastFirst)
		{
			lastFirst = FirstPerson;
			haveSmooth = false;
			if (FirstPerson)
			{
				bool flag9 = HeadHeight(out var y);
				bool flag10 = AnchorHeight(out var y2);
				Plugin.L.LogInfo("First person eye: " + ((flag9 && Plugin.EyeFromHeadBone.Value) ? ("head bone " + y.ToString("F2") + " m above the feet") : ((flag10 && Plugin.EyeFromHeadBone.Value) ? ("game's first-person spot " + y2.ToString("F2") + " m above the feet") : ("fixed " + Plugin.EyeHeight.Value.ToString("F2") + " m"))) + ", offset " + Plugin.EyeHeightOffset.Value.ToString("F2") + ((headBone != null) ? (" (head " + Util.Path(headBone) + " at " + y.ToString("F2") + " m)") : ""));
			}
			VRRig.I?.RequestRecenter();
		}
		{ long tq = PerfDiag.Now; Body3P.Apply(FirstPerson && Plugin.HideBodyInFirstPerson.Value); PerfDiag.Named("tick: Body3P", tq); }
		long t1 = PerfDiag.Now;
		RenderFix.Tick();
		QualityDiag.Tick();
		TextureStreaming.Tick();
		SmartCull.Tick();
		PerfDiag.Named("tick: RenderFix", t1);
		PerfDiag.Add(PerfDiag.OtherTicks, t1);
		{ long t0 = PerfDiag.Now; SettingsMenu.Tick(); PerfDiag.Add(PerfDiag.SettingsMenu, t0); }
		t1 = PerfDiag.Now;
		GlyphFix.Tick();
		PerfDiag.Named("tick: GlyphFix", t1);
		PerfDiag.Add(PerfDiag.OtherTicks, t1);
		if (!VirtualGamepad.Active)
		{
			try
			{
				{ long t0 = PerfDiag.Now; EventBridge.Tick(); PerfDiag.Named("tick: EventBridge", t0); PerfDiag.Add(PerfDiag.EventBridge, t0); }
			}
			catch (Exception ex)
			{
				Plugin.L.LogWarning("Input event bridge: " + ex.Message);
			}
		}
		{ long t0 = PerfDiag.Now; WorldIcons.Tick(); PerfDiag.Named("tick: WorldIcons", t0); PerfDiag.Add(PerfDiag.WorldIcons, t0); }
		{ long t0 = PerfDiag.Now; HandHud.Tick(); PerfDiag.Named("tick: HandHud", t0); PerfDiag.Add(PerfDiag.HandHud, t0); }
		{ long t0 = PerfDiag.Now; HeldItem.Tick(); PerfDiag.Add(PerfDiag.HeldItem, t0); }
		{ long t0 = PerfDiag.Now; CharacterHands.Tick(); PerfDiag.Add(PerfDiag.CharacterHands, t0); }
		{ long t0 = PerfDiag.Now; ToolSwing.Tick(); ToolPour.Tick(); PerfDiag.Add(PerfDiag.ToolSwing, t0); }
		{ long t0 = PerfDiag.Now; BodyFacing.Tick(); PerfDiag.Named("tick: BodyFacing", t0); PerfDiag.Add(PerfDiag.OtherTicks, t0); }
		{ long t0 = PerfDiag.Now; ToolDiag.Tick(); PerfDiag.Add(PerfDiag.ToolDiag, t0); }
		if (!diagDone && PlayerT != null && VRRig.Ready)
		{
			if (diagAt < 0f)
			{
				diagAt = Time.unscaledTime + 4f;
			}
			else if (Time.unscaledTime > diagAt)
			{
				diagDone = true;
				Diagnostics.DumpScene();
			}
		}
	}

	private static void Find()
	{
		try
		{
			AvatarSystem instance = AvatarSystem.Instance;
			Ply = ((instance != null) ? instance.LocalAvatar : null);
		}
		catch
		{
			Ply = null;
		}
		PlayerT = null;
		try
		{
			if (Ply != null)
			{
				PlayerT = Ply.transform;
			}
		}
		catch
		{
		}
		Camera camera = null;
		try
		{
			camera = Camera.main;
		}
		catch
		{
		}
		if (camera != null && IsMenuCam(camera))
		{
			camera = null;
		}
		if (camera == null || !camera.isActiveAndEnabled)
		{
			try
			{
				foreach (Camera allCamera in Camera.allCameras)
				{
					if (!(allCamera == null) && !(allCamera.targetTexture != null) && !allCamera.name.StartsWith("VR_") && !IsMenuCam(allCamera) && (allCamera.cullingMask & -33) != 0 && (camera == null || !camera.isActiveAndEnabled || allCamera.depth < camera.depth))
					{
						camera = allCamera;
					}
				}
			}
			catch
			{
			}
		}
		if (camera == null && MainCam != null && !MainCam.WasCollected)
		{
			camera = MainCam;
		}
		MainCam = camera;
		IntPtr intPtr = ((PlayerT != null) ? PlayerT.Pointer : IntPtr.Zero);
		if (intPtr != lastPlayer)
		{
			lastPlayer = intPtr;
			if (PlayerT != null)
			{
				headBone = FindHead(PlayerT);
				Plugin.L.LogInfo("Player: " + Util.Path(PlayerT) + ", head " + ((headBone != null) ? Util.Path(headBone) : "not found (using a fixed eye height)"));
				diagDone = false;
				diagAt = -1f;
			}
		}
		if (MainCam != null && MainCam.Pointer != lastMainCam)
		{
			lastMainCam = MainCam.Pointer;
			haveCamPos = false;
			haveSmooth = false;
			Plugin.L.LogInfo("Game camera: " + Util.Path(MainCam.transform) + ((PlayerT != null) ? (" (player " + Util.Path(PlayerT) + ")") : " (no player - menu?)"));
			VRRig.I?.RequestRecenter();
			CopyToEyes(full: true);
		}
	}

	public static bool IsMenuCam(Camera c)
	{
		try
		{
			return c != null && Util.Path(c.transform).StartsWith("UiRoot/");
		}
		catch
		{
			return false;
		}
	}

	private static bool MenuCamActive()
	{
		if (Time.unscaledTime < nextMenuCam)
		{
			return menuCamOn;
		}
		nextMenuCam = Time.unscaledTime + 0.25f;
		menuCamOn = false;
		try
		{
			foreach (Camera allCamera in Camera.allCameras)
			{
				if (allCamera != null && allCamera.isActiveAndEnabled && IsMenuCam(allCamera))
				{
					menuCamOn = true;
					break;
				}
			}
		}
		catch
		{
		}
		return menuCamOn;
	}

	private static Transform FindHead(Transform root)
	{
		if (root == null)
		{
			return null;
		}
		try
		{
			foreach (Animator componentsInChild in root.GetComponentsInChildren<Animator>(includeInactive: true))
			{
				if (!(componentsInChild == null) && componentsInChild.isHuman)
				{
					Transform boneTransform = componentsInChild.GetBoneTransform(HumanBodyBones.Head);
					if (boneTransform != null)
					{
						return boneTransform;
					}
				}
			}
		}
		catch
		{
		}
		Transform result = null;
		int num = -1;
		try
		{
			foreach (SkinnedMeshRenderer componentsInChild2 in root.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: true))
			{
				if (componentsInChild2 == null)
				{
					continue;
				}
				Il2CppReferenceArray<Transform> bones = componentsInChild2.bones;
				if (bones == null)
				{
					continue;
				}
				foreach (Transform item in bones)
				{
					if (item == null)
					{
						continue;
					}
					string text = item.name.ToLowerInvariant();
					if (text.Contains("head") && !text.Contains("end") && !text.Contains("top") && !text.Contains("nub") && !text.Contains("hair") && !text.Contains("look"))
					{
						int num2 = ((text == "head" || text.EndsWith("_head") || text.EndsWith(":head") || text.EndsWith(" head")) ? 3 : ((!text.StartsWith("head")) ? 1 : 2));
						if (num2 > num)
						{
							result = item;
							num = num2;
						}
					}
				}
			}
		}
		catch
		{
		}
		return result;
	}

	private static bool AnchorHeight(out float y)
	{
		y = 0f;
		if (PlayerT == null)
		{
			return false;
		}
		if (fpOwner != PlayerT.Pointer || (fpAnchor != null && fpAnchor.WasCollected))
		{
			fpOwner = PlayerT.Pointer;
			fpAnchor = null;
			try
			{
				foreach (Transform componentsInChild in PlayerT.GetComponentsInChildren<Transform>(includeInactive: true))
				{
					if (componentsInChild != null && componentsInChild.name == "FirstPersonCameraAnchor")
					{
						fpAnchor = componentsInChild;
						break;
					}
				}
			}
			catch
			{
			}
		}
		if (fpAnchor == null)
		{
			return false;
		}
		y = fpAnchor.position.y - PlayerT.position.y - 0.1f;
		if (y > 0.5f)
		{
			return y < 4f;
		}
		return false;
	}

	private static bool HeadHeight(out float y)
	{
		y = 0f;
		if (headBone == null || headBone.WasCollected || PlayerT == null)
		{
			return false;
		}
		y = headBone.position.y - PlayerT.position.y;
		if (y > 0.5f)
		{
			return y < 3f;
		}
		return false;
	}

	private static bool CutsceneOn()
	{
		bool flag = false;
		try
		{
			BaseUiRoot instance = BaseUiRoot.Instance;
			UiRoot uiRoot = ((instance != null) ? instance.TryCast<UiRoot>() : null);
			Il2CppSystem.Collections.Generic.List<Cutscene> list = ((uiRoot != null) ? uiRoot.Cutscenes : null);
			flag = list != null && list.Count > 0;
		}
		catch
		{
		}
		if (flag != cutLogged)
		{
			cutLogged = flag;
			Plugin.L.LogInfo(flag ? "Cutscene: watching from the game's camera" : "Cutscene over");
			if (!flag)
			{
				cutCam = null;
				VRRig.I?.RequestRecenter();
			}
		}
		return flag;
	}

	private static Camera CutsceneCamera()
	{
		if (!InCutscene)
		{
			return null;
		}
		if (Time.unscaledTime > nextCut || (cutCam != null && (cutCam.WasCollected || !cutCam.isActiveAndEnabled)))
		{
			nextCut = Time.unscaledTime + 0.5f;
			Camera camera = null;
			try
			{
				foreach (Camera allCamera in Camera.allCameras)
				{
					if (!(allCamera == null) && allCamera.isActiveAndEnabled && !(allCamera.targetTexture != null) && !allCamera.name.StartsWith("VR_") && !IsMenuCam(allCamera) && (!(MainCam != null) || !(allCamera.Pointer == MainCam.Pointer)) && (allCamera.cullingMask & -33) != 0 && (camera == null || allCamera.depth > camera.depth))
					{
						camera = allCamera;
					}
				}
			}
			catch
			{
			}
			if (camera != null && (cutCam == null || camera.Pointer != cutCam.Pointer))
			{
				Plugin.L.LogInfo("Cutscene camera: " + Util.Path(camera.transform));
			}
			cutCam = camera;
		}
		return cutCam;
	}

	public static void BeforeRender()
	{
		if (VRRig.Ready && VRRig.I != null)
		{
			MenuTheater.ApplyEyes(VRRig.I);
		}
		if (MainCam == null || MainCam.WasCollected)
		{
			return;
		}
		Camera camera = CutsceneCamera();
		Transform transform = ((camera != null) ? camera.transform : MainCam.transform);
		camPos = transform.position;
		Vector3 forward = transform.forward;
		forward.y = 0f;
		if (forward.sqrMagnitude < 0.0001f)
		{
			forward = transform.up;
		}
		forward.y = 0f;
		if (forward.sqrMagnitude > 0.0001f)
		{
			camYaw = Quaternion.LookRotation(forward).eulerAngles.y;
		}
		camPitch = Mathf.DeltaAngle(0f, transform.eulerAngles.x);
		GameYaw = camYaw;
		haveCamPos = true;
		if (!VRRig.Ready)
		{
			return;
		}
		string value = Plugin.FlatCameraMode.Value;
		if (value != lastFlatMode)
		{
			// log the cameras again (post-processing per camera) a few seconds after the flat camera mode changes
			if (lastFlatMode != null)
			{
				diagDone = false;
				diagAt = -1f;
				Plugin.L.LogInfo("Flat game camera mode: " + lastFlatMode + " -> " + value);
			}
			lastFlatMode = value;
		}
		if (value == "Off")
		{
			BlankFlatCameras();
		}
		else if (value == "Lite")
		{
			LiteFlatCamera();
		}
		else
		{
			UnblankFlatCamera();
		}
		if (Time.unscaledTime > nextCopy)
		{
			nextCopy = Time.unscaledTime + 1f;
			CopyToEyes(full: false);
		}
		VRRig i = VRRig.I;
		if (i != null)
		{
			int num = UiPass.EyeMask(i, EyeMask());
			i.SetOverlayMask(0);
			if (i.LeftEye != null && i.LeftEye.cullingMask != num)
			{
				i.LeftEye.cullingMask = num;
			}
			if (i.RightEye != null && i.RightEye.cullingMask != num)
			{
				i.RightEye.cullingMask = num;
			}
			MenuTheater.ApplyEyes(i);
		}
	}

	public static void LockEye()
	{
		haveLockedEye = false;
		try
		{
			if (headBone != null && !headBone.WasCollected)
			{
				lockedEyeY = headBone.position.y - ((PlayerT != null) ? PlayerT.position.y : 0f);
				haveLockedEye = true;
			}
		}
		catch
		{
		}
	}

	public static void GetAnchor(VRRig rig, out Vector3 pos, out float yaw, out bool followYaw)
	{
		GetAnchor(rig, out pos, out yaw, out followYaw, out var _);
	}

	public static void GetAnchor(VRRig rig, out Vector3 pos, out float yaw, out bool followYaw, out float pitch)
	{
		pitch = 0f;
		if (MenuTheater.Active)
		{
			followYaw = true;
			yaw = 0f;
			pos = MenuTheater.EyePos;
			haveSmooth = false;
			return;
		}
		if (BuildMode && haveCamPos && !FirstPerson)
		{
			followYaw = true;
			yaw = camYaw;
			pitch = Mathf.Clamp(camPitch * Mathf.Clamp(Plugin.BuildModeTilt.Value, 0f, 1.5f), -89f, 89f);
			pos = camPos + Vector3.up * Plugin.NormalViewHeightOffset.Value;
			return;
		}
		if (!FirstPerson && haveCamPos && !MenuContext)
		{
			pitch = Mathf.Clamp(Plugin.NormalViewPitch.Value, -80f, 80f);
		}
		if (FirstPerson && PlayerT != null)
		{
			followYaw = false;
			yaw = rig.RootYaw;
			Vector3 p;
			if (!Plugin.EyeFromHeadBone.Value || !HeadHeight(out var y))
			{
				p = ((!Plugin.EyeFromHeadBone.Value || !AnchorHeight(out y)) ? (PlayerT.position + Vector3.up * Plugin.EyeHeight.Value) : (PlayerT.position + Vector3.up * y));
			}
			else
			{
				float num = PlayerT.position.y + y;
				if (haveLockedEye && Time.unscaledTime < MeleeLockUntil)
				{
					num = PlayerT.position.y + lockedEyeY;
				}
				p = new Vector3(PlayerT.position.x, num + 0.08f, PlayerT.position.z);
			}
			p += Vector3.up * Plugin.EyeHeightOffset.Value;
			pos = Smooth(p);
			return;
		}
		followYaw = haveCamPos;
		yaw = camYaw;
		if (!haveCamPos)
		{
			pos = rig.Root.position;
			return;
		}
		Vector3 p2 = camPos;
		if (PlayerT != null && !InCutscene)
		{
			float num2 = Mathf.Clamp(Plugin.NormalViewZoom.Value, 0.2f, 2f);
			p2 = PlayerT.position + (camPos - PlayerT.position) * num2;
		}
		p2 += Vector3.up * Plugin.NormalViewHeightOffset.Value;
		pos = Smooth(p2);
	}

	private static Vector3 Smooth(Vector3 p)
	{
		float value = Plugin.AnchorSmoothing.Value;
		if (value > 0f && haveSmooth && (p - smoothAnchor).sqrMagnitude < 4f)
		{
			smoothAnchor = Vector3.Lerp(smoothAnchor, p, 1f - Mathf.Exp((0f - value) * Time.unscaledDeltaTime));
		}
		else
		{
			smoothAnchor = p;
		}
		haveSmooth = true;
		return smoothAnchor;
	}

	public static bool SnapTurn(float deg)
	{
		return false;
	}

	public static void ApplyAim(VRRig rig)
	{
		Transform mainAim = rig.MainAim;
		AimPos = mainAim.position;
		Vector3 forward = mainAim.forward;
		AimRot = ((forward.sqrMagnitude > 1E-06f) ? Quaternion.LookRotation(forward, Vector3.up) : mainAim.rotation);
		Vector3 forward2 = forward;
		forward2.y = 0f;
		if (!Driving || forward2.sqrMagnitude < 0.0001f)
		{
			AimStick = Vector2.zero;
			return;
		}
		forward2.Normalize();
		float f = Mathf.DeltaAngle(camYaw, Quaternion.LookRotation(forward2).eulerAngles.y) * Mathf.Deg2Rad;
		AimStick = new Vector2(Mathf.Sin(f), Mathf.Cos(f));
	}

	private static void BlankFlatCameras()
	{
		Camera mainCam = MainCam;
		IntPtr pointer = mainCam.Pointer;
		try
		{
			UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(mainCam);
			if (liteOn)
			{
				liteOn = false;
				if (blanked.TryGetValue(pointer, out var value) && value.Value != 0)
				{
					mainCam.cullingMask = value.Value;
				}
			}
			if (mainCam.cullingMask != 3932176)
			{
				blanked[pointer] = new System.Collections.Generic.KeyValuePair<Camera, int>(mainCam, mainCam.cullingMask);
			}
			if (!savedPost.ContainsKey(pointer))
			{
				savedPost[pointer] = universalAdditionalCameraData.renderPostProcessing;
			}
			if (universalAdditionalCameraData.renderType != CameraRenderType.Overlay)
			{
				universalAdditionalCameraData.renderType = CameraRenderType.Overlay;
				if (!loggedOverlay)
				{
					loggedOverlay = true;
					Plugin.L.LogInfo("Flat game camera switched off");
				}
			}
			Il2CppSystem.Collections.Generic.List<Camera> cameraStack = universalAdditionalCameraData.cameraStack;
			if (cameraStack == null)
			{
				return;
			}
			for (int i = 0; i < cameraStack.Count; i++)
			{
				Camera camera = cameraStack[i];
				if (!(camera == null) && (!(UIPanel.UICamera != null) || !(camera.Pointer == UIPanel.UICamera.Pointer)))
				{
					if (!blanked.ContainsKey(camera.Pointer))
					{
						Plugin.L.LogInfo("Camera " + Util.Path(camera.transform) + " (stacked, mask 0x" + camera.cullingMask.ToString("X8") + ") is drawn by the VR eyes");
					}
					Blank(camera);
				}
			}
		}
		catch (Exception ex)
		{
			if (!loggedOverlay)
			{
				loggedOverlay = true;
				Plugin.L.LogWarning("Could not switch the flat camera off (" + ex.Message + ")");
			}
		}
	}

	private static void UnblankFlatCamera()
	{
		Camera mainCam = MainCam;
		if (mainCam == null || !blanked.ContainsKey(mainCam.Pointer))
		{
			return;
		}
		try
		{
			UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(mainCam);
			if (universalAdditionalCameraData.renderType != CameraRenderType.Base)
			{
				universalAdditionalCameraData.renderType = CameraRenderType.Base;
			}
			int value = blanked[mainCam.Pointer].Value;
			if (value != 0 && mainCam.cullingMask != value)
			{
				mainCam.cullingMask = value;
			}
			// the game's own setting now: the value saved when the camera was first switched off can be from another
			// graphics preset (e.g. the title screen or Ultra Low, both without post-processing)
			bool post = savedPost.TryGetValue(mainCam.Pointer, out var value2) && value2;
			try
			{
				post = global::GraphicSettings.EnablePostProcess;
			}
			catch
			{
			}
			universalAdditionalCameraData.renderPostProcessing = post;
			savedPost.Remove(mainCam.Pointer);
			blanked.Remove(mainCam.Pointer);
			liteOn = false;
			Plugin.L.LogInfo("Flat game camera drawing everything again");
		}
		catch
		{
		}
	}

	private static void LiteFlatCamera()
	{
		Camera mainCam = MainCam;
		if (mainCam == null)
		{
			return;
		}
		IntPtr pointer = mainCam.Pointer;
		try
		{
			UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(mainCam);
			if (mainCam.cullingMask != 3932176 && mainCam.cullingMask != 0)
			{
				blanked[pointer] = new System.Collections.Generic.KeyValuePair<Camera, int>(mainCam, mainCam.cullingMask);
			}
			else if (!blanked.ContainsKey(pointer))
			{
				blanked[pointer] = new System.Collections.Generic.KeyValuePair<Camera, int>(mainCam, mainCam.cullingMask);
			}
			if (!savedPost.ContainsKey(pointer))
			{
				savedPost[pointer] = universalAdditionalCameraData.renderPostProcessing;
			}
			if (universalAdditionalCameraData.renderType != CameraRenderType.Base)
			{
				universalAdditionalCameraData.renderType = CameraRenderType.Base;
			}
			if (mainCam.cullingMask != 3932176)
			{
				mainCam.cullingMask = 3932176;
			}
			if (universalAdditionalCameraData.renderPostProcessing)
			{
				universalAdditionalCameraData.renderPostProcessing = false;
			}
			if (!liteOn)
			{
				liteOn = true;
				Plugin.L.LogInfo("Flat game camera: lite (water / effects only, for the fish bubbles)");
			}
		}
		catch (Exception ex)
		{
			if (!liteOn)
			{
				liteOn = true;
				Plugin.L.LogWarning("Flat camera lite: " + ex.Message);
			}
		}
	}

	private static void Blank(Camera c)
	{
		if (!(c == null))
		{
			IntPtr pointer = c.Pointer;
			int cullingMask = c.cullingMask;
			if (cullingMask != 0)
			{
				blanked[pointer] = new System.Collections.Generic.KeyValuePair<Camera, int>(c, cullingMask);
				c.cullingMask = 0;
			}
			else if (!blanked.ContainsKey(pointer))
			{
				blanked[pointer] = new System.Collections.Generic.KeyValuePair<Camera, int>(c, 0);
			}
		}
	}

	public static bool IsFlatCamera(Camera c)
	{
		if (c != null)
		{
			if (!blanked.ContainsKey(c.Pointer))
			{
				if (MainCam != null)
				{
					return c.Pointer == MainCam.Pointer;
				}
				return false;
			}
			return true;
		}
		return false;
	}

	public static int EyeMask()
	{
		int num = 0;
		bool flag = false;
		foreach (System.Collections.Generic.KeyValuePair<IntPtr, System.Collections.Generic.KeyValuePair<Camera, int>> item in blanked)
		{
			Camera key = item.Value.Key;
			if (!(key == null) && !key.WasCollected)
			{
				num |= item.Value.Value;
				flag = true;
			}
		}
		if (!flag && MainCam != null)
		{
			num = MainCam.cullingMask;
		}
		if (MainCam != null && !blanked.ContainsKey(MainCam.Pointer))
		{
			num |= MainCam.cullingMask;
		}
		if (Plugin.HudOnScreen.Value && !WorldIcons.Active && !HandHud.Active)
		{
			num &= -33;
		}
		if (num == 0)
		{
			num = -1;
		}
		return num | 1 | 1;
	}

	// The eyes' post-processing AA ([Camera] AntiAliasing): Auto = the game camera's (its TAA becomes SMAA: TAA's
	// history and jitter don't suit two off-centre eyes); MSAA modes need no AA pass on top; TAA = URP's TAA
	// (see TemporalAA.cs).
	// the flat camera whose MSAA CopyToEyes switched off
	private static IntPtr flatMsaaOff;

	public static AntialiasingMode EyeAntialiasing(AntialiasingMode game)
	{
		switch (Plugin.AntiAliasing.Value)
		{
		case "FXAA": return AntialiasingMode.FastApproximateAntialiasing;
		case "SMAA": return AntialiasingMode.SubpixelMorphologicalAntiAliasing;
		case "TAA":
		case "DLAA":
		case "DLSS Quality":
		case "DLSS Balanced":
		case "DLSS Performance": return AntialiasingMode.TemporalAntiAliasing;
		case "Auto": return (game == AntialiasingMode.TemporalAntiAliasing) ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : game;
		default: return AntialiasingMode.None;
		}
	}

	public static void CopyToEyes(bool full)
	{
		VRRig i = VRRig.I;
		if (i == null || MainCam == null)
		{
			return;
		}
		// With eye MSAA the URP asset's sample count is raised, which would also multisample the flat camera
		// (drawing to the window). Keep it off there.
		try
		{
			if (Plugin.EyeMsaa > 1)
			{
				if (MainCam.allowMSAA)
				{
					flatMsaaOff = MainCam.Pointer;
					MainCam.allowMSAA = false;
				}
			}
			else if (flatMsaaOff == MainCam.Pointer)
			{
				flatMsaaOff = IntPtr.Zero;
				MainCam.allowMSAA = true;
			}
		}
		catch
		{
		}
		int cullingMask = UiPass.EyeMask(i, EyeMask());
		UniversalAdditionalCameraData universalAdditionalCameraData = null;
		bool flag = true;
		try
		{
			universalAdditionalCameraData = Util.UData(MainCam);
			flag = (savedPost.TryGetValue(MainCam.Pointer, out var value) ? value : universalAdditionalCameraData.renderPostProcessing);
		}
		catch
		{
		}
		// The game's own post-processing setting (from its graphics preset). The flat camera's state is not usable
		// once the flat camera is switched off or lite: it is saved once, and that can happen on the title screen,
		// where the game has post-processing off, so the eyes stayed without it and the switch did nothing.
		try
		{
			flag = global::GraphicSettings.EnablePostProcess;
		}
		catch
		{
		}
		Camera[] array = new Camera[2] { i.LeftEye, i.RightEye };
		foreach (Camera camera in array)
		{
			if (camera == null || MenuTheater.Active)
			{
				continue;
			}
			camera.cullingMask = cullingMask;
			camera.clearFlags = ((MainCam.clearFlags == CameraClearFlags.Depth || MainCam.clearFlags == CameraClearFlags.Nothing) ? CameraClearFlags.Skybox : MainCam.clearFlags);
			camera.backgroundColor = MainCam.backgroundColor;
			camera.farClipPlane = Mathf.Max(MainCam.farClipPlane, Plugin.MinFarClip.Value);
			camera.allowHDR = MainCam.allowHDR;
			camera.useOcclusionCulling = MainCam.useOcclusionCulling && Plugin.OcclusionCulling.Value;
			if (universalAdditionalCameraData == null)
			{
				continue;
			}
			try
			{
				UniversalAdditionalCameraData universalAdditionalCameraData2 = Util.UData(camera);
				universalAdditionalCameraData2.renderPostProcessing = flag && Plugin.PostProcessing.Value;
				universalAdditionalCameraData2.antialiasing = EyeAntialiasing(universalAdditionalCameraData.antialiasing);
				// DLAA: URP's TAA only jitters and draws motion vectors; its blend outputs the current frame as is
				// (quality VeryLow: no filter; frame influence 1: no history), and DLSS does the rest (Dlss.cs)
				UnityEngine.Rendering.Universal.TemporalAA.Settings taa = universalAdditionalCameraData2.m_TaaSettings;
				bool through = Dlss.Wanted;
				TemporalAAQuality q = through ? TemporalAAQuality.VeryLow : TemporalAAQuality.High;
				float fi = through ? 1f : 0.1f;
				// DLSS upscaling: textures sampled sharper to match the output size (NVIDIA: log2(render / output);
				// URP applies TAA's mip bias to the game's texture sampling while TAA runs)
				float mb = through ? Mathf.Log(Dlss.Scale, 2f) : taa.m_MipBias;
				if (taa.m_Quality != q || taa.m_FrameInfluence != fi || taa.m_MipBias != mb)
				{
					taa = UnityEngine.Rendering.Universal.TemporalAA.Settings.Create();
					taa.m_Quality = q;
					taa.m_FrameInfluence = fi;
					if (through)
					{
						taa.m_ContrastAdaptiveSharpening = 0f;
						taa.m_MipBias = mb;
					}
					universalAdditionalCameraData2.m_TaaSettings = taa;
				}
				universalAdditionalCameraData2.antialiasingQuality = universalAdditionalCameraData.antialiasingQuality;
				universalAdditionalCameraData2.renderShadows = universalAdditionalCameraData.renderShadows;
				universalAdditionalCameraData2.volumeLayerMask = universalAdditionalCameraData.volumeLayerMask;
				universalAdditionalCameraData2.volumeTrigger = universalAdditionalCameraData.volumeTrigger;
				universalAdditionalCameraData2.requiresDepthTexture = universalAdditionalCameraData.requiresDepthTexture;
				universalAdditionalCameraData2.requiresColorTexture = universalAdditionalCameraData.requiresColorTexture;
				universalAdditionalCameraData2.stopNaN = universalAdditionalCameraData.stopNaN;
				universalAdditionalCameraData2.dithering = universalAdditionalCameraData.dithering;
				if (full)
				{
					universalAdditionalCameraData2.SetRenderer(universalAdditionalCameraData.m_RendererIndex);
				}
			}
			catch (Exception ex)
			{
				if (full)
				{
					Plugin.L.LogWarning("Copying URP camera settings failed: " + ex.Message);
				}
			}
		}
		bool eyePost = flag && Plugin.PostProcessing.Value;
		if (full)
		{
			Plugin.L.LogInfo("VR eyes follow the game camera settings (mask 0x" + cullingMask.ToString("X8") + ", post-processing " + eyePost + ", occlusion culling: game " + MainCam.useOcclusionCulling + ", eyes " + (MainCam.useOcclusionCulling && Plugin.OcclusionCulling.Value) + ")");
		}
		else if (eyePost != lastEyePost)
		{
			Plugin.L.LogInfo("VR eyes: post-processing " + (eyePost ? "on" : "off") + " (game " + flag + ", VR switch " + Plugin.PostProcessing.Value + ")");
		}
		lastEyePost = eyePost;
		bool occ = MainCam.useOcclusionCulling && Plugin.OcclusionCulling.Value;
		if (!full && occ != lastEyeOcc)
		{
			Plugin.L.LogInfo("VR eyes: occlusion culling " + (occ ? "on" : "off") + " (game " + MainCam.useOcclusionCulling + ", VR switch " + Plugin.OcclusionCulling.Value + ")");
		}
		lastEyeOcc = occ;
	}
}
