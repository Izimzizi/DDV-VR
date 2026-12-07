using System;
using Il2CppInterop.Runtime;
using Mdl.Avatar;
using Mdl.Ftue.Cutscenes;
using Mdl.Systems;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.Rendering;

namespace DDVVR;

/// <summary>
/// What the game is doing, worked out once a frame (Tick), and which view that gives (View).
///  - the local player (AvatarSystem.LocalAvatar) and the game's world camera, found again only when one is gone or
///    another world camera starts drawing;
///  - menus: the game takes the walking controls away (Rewired PlayerMovement maps off), pauses, or draws a camera
///    under UiRoot; build mode = its GridEditMovement maps on; cutscenes = UiRoot's playing cutscenes, checked when
///    the game starts or finishes one (Cutscene.OnStartedPlaying / OnFinishedPlaying);
///  - which cameras draw comes from URP's beginCameraRendering, not from looking through all cameras.
/// </summary>
internal static class Game
{
	/// <summary>The views, in the order they win.</summary>
	public enum ViewKind
	{
		/// <summary>No VR view chosen yet: the rig stays where it is.</summary>
		None,
		/// <summary>The title screen room (MenuTheater).</summary>
		TitleRoom,
		/// <summary>From the game's own camera, life size: cutscenes, conversations, the wardrobe...</summary>
		GameCamera,
		/// <summary>Build mode: the diorama table, centred where the game's build camera looks.</summary>
		BuildDiorama,
		/// <summary>First person ([View] ViewMode FirstPerson).</summary>
		FirstPerson,
		/// <summary>The valley on a table around the character ([View] ViewMode Diorama).</summary>
		Diorama,
	}

	public static ViewKind View { get; private set; }

	public static PlayerAvatar Ply;
	public static Transform PlayerT;
	public static Camera MainCam;

	/// <summary>The game is paused (time scale 0).</summary>
	public static bool Paused;

	/// <summary>The game's own camera draws. It is off while the game loads the world (the loading screen, also
	/// after you already stand in the world) and in some menus.</summary>
	public static bool CameraOn;

	/// <summary>A menu, pause, conversation or anything else that takes the walking controls away.</summary>
	public static bool MenuContext;

	/// <summary>The game's build mode (furniture / decorating).</summary>
	public static bool BuildMode;

	public static bool InCutscene;

	/// <summary>The world has been played in since the title screen (player and game camera on, no menu).</summary>
	public static bool InWorld;

	/// <summary>VR is running, tracked, and the player walks the world (no menu).</summary>
	public static bool Driving;

	public static bool FirstPerson => View == ViewKind.FirstPerson;

	/// <summary>The diorama around the character (not build mode's).</summary>
	public static bool DioramaView => View == ViewKind.Diorama;

	/// <summary>Where the game's camera (or the cutscene's) is and which way it looks, read every frame.</summary>
	public static bool HasGameYaw;
	public static float GameYaw;
	public static Vector3 GameCamPos;
	public static Vector3 GameCamForward = Vector3.forward;

	/// <summary>The main hand's pointing direction as a right-stick value relative to the game's camera.</summary>
	public static Vector2 AimStick;

	// player / camera finding
	private static float nextFind;
	private static IntPtr playerPtr;
	private static IntPtr camPtr;

	// cameras seen drawing (URP beginCameraRendering), per frame
	private static Il2CppSystem.Action<ScriptableRenderContext, Camera> onCamera;
	private static readonly System.Collections.Generic.Dictionary<IntPtr, bool> menuCamCache = new System.Collections.Generic.Dictionary<IntPtr, bool>();
	private static bool menuCamDrawing;
	private static Camera otherCamDrawing, otherCamDrew;
	private static bool menuCam;

	// cutscenes
	private static int cutsceneCheckUntil = int.MaxValue;
	private static Camera cutsceneCam;

	private static int lastMenuBits = -1;
	private static int menuLogs;
	private static bool wasMenu;

	public static void Install()
	{
		try
		{
			onCamera = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>((Action<ScriptableRenderContext, Camera>)((ctx, cam) => CameraDrawing(cam)));
			Il2CppSystem.Action<ScriptableRenderContext, Camera> b = RenderPipelineManager.beginCameraRendering;
			RenderPipelineManager.beginCameraRendering = b == null ? onCamera : Il2CppSystem.Delegate.Combine(b, onCamera).Cast<Il2CppSystem.Action<ScriptableRenderContext, Camera>>();
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Camera watch not installed: " + ex.Message);
		}
		try
		{
			Cutscene.add_OnStartedPlaying(DelegateSupport.ConvertDelegate<Cutscene.StartedPlaying>((Action<Cutscene>)(c => CutsceneEvent())));
			Cutscene.add_OnFinishedPlaying(DelegateSupport.ConvertDelegate<Cutscene.FinishedPlaying>((Action<Cutscene>)(c => CutsceneEvent())));
			cutsceneCheckUntil = 0;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Cutscene events not hooked, checking every frame: " + ex.Message);
		}
	}

	// The game's cutscene list is read for the next half second (it may change just after the event).
	private static void CutsceneEvent()
	{
		if (cutsceneCheckUntil != int.MaxValue)
		{
			cutsceneCheckUntil = Time.frameCount + 30;
		}
	}

	private static void CameraDrawing(Camera cam)
	{
		try
		{
			if (cam == null || cam.cameraType != CameraType.Game)
			{
				return;
			}
			if (IsMenuCam(cam))
			{
				menuCamDrawing = true;
				return;
			}
			if (cam.targetTexture != null || (MainCam != null && cam.Pointer == MainCam.Pointer) || cam.name.StartsWith("VR_") || (cam.cullingMask & ~(1 << 5)) == 0)
			{
				return;
			}
			if (otherCamDrawing == null || cam.depth > otherCamDrawing.depth)
			{
				otherCamDrawing = cam;
			}
		}
		catch
		{
		}
	}

	/// <summary>A camera of the game's UI (under UiRoot): menus drawn by their own camera.</summary>
	public static bool IsMenuCam(Camera c)
	{
		if (c == null)
		{
			return false;
		}
		if (!menuCamCache.TryGetValue(c.Pointer, out bool menu))
		{
			try
			{
				menu = Util.Path(c.transform).StartsWith("UiRoot/");
			}
			catch
			{
				menu = false;
			}
			menuCamCache[c.Pointer] = menu;
		}
		return menu;
	}

	/// <summary>Once a frame, early in VRBehaviour.Update.</summary>
	public static void Tick()
	{
		// what drew last frame
		menuCam = menuCamDrawing;
		menuCamDrawing = false;
		otherCamDrew = otherCamDrawing;
		otherCamDrawing = null;

		bool lost = Ply == null || Ply.WasCollected || MainCam == null || MainCam.WasCollected || !MainCam.isActiveAndEnabled;
		bool newCamera = otherCamDrew != null && !InCutscene;
		if ((lost || newCamera) && Time.unscaledTime >= nextFind)
		{
			nextFind = Time.unscaledTime + 1f;
			long t = PerfDiag.Now;
			Find();
			PerfDiag.Named("tick: Game.Find", t);
		}

		Paused = Time.timeScale < 0.01f;
		bool playerOn = Alive(Ply);
		bool cameraOn = MainCam != null && MainCam.isActiveAndEnabled;
		CameraOn = cameraOn;
		bool? walking = GameControls.ContextOn("PlayerMovement");
		bool fishing = GameControls.ContextOn("FishingMinigame") == true;
		MenuContext = Paused || !playerOn || !cameraOn || (walking == false && !ToolRing.WheelOpen && !fishing) || menuCam;
		LogMenu(playerOn, cameraOn, walking);
		BuildMode = GameControls.ContextOn("GridEditMovement") == true && !Paused && cameraOn;
		Driving = VRRig.Ready && VRRig.I != null && VRRig.I.TrackingValid && playerOn && cameraOn && !MenuContext;

		if (Time.frameCount <= cutsceneCheckUntil)
		{
			SetCutscene(CutscenePlaying());
		}
		if (MenuFallback.OnStartMenu)
		{
			InWorld = false;
		}
		else if (playerOn && cameraOn && !MenuContext)
		{
			InWorld = true;
		}
		MenuTheater.Set(Plugin.MenuTheater.Value && !InWorld && !InCutscene);

		if (MenuContext != wasMenu)
		{
			wasMenu = MenuContext;
			if (MenuContext)
			{
				ScreenPlace.Again();
			}
		}
		SetView(PickView(playerOn, cameraOn));
	}

	private static bool Alive(Behaviour b)
	{
		try
		{
			return b != null && b.isActiveAndEnabled;
		}
		catch
		{
			return false;
		}
	}

	private static ViewKind PickView(bool playerOn, bool cameraOn)
	{
		if (MenuTheater.Active)
		{
			return ViewKind.TitleRoom;
		}
		if (InCutscene)
		{
			return ViewKind.GameCamera;
		}
		if (BuildMode)
		{
			return ViewKind.BuildDiorama;
		}
		// Menus and conversations keep your view; only menus that show something with the game's own camera
		// (wardrobe, photo mode, house expansion...) switch to it.
		ScreenPlace.ReadTop();
		bool keep = !MenuContext || (Plugin.MenusInFirstPerson.Value && InWorld && !ScreenPlace.GameCameraMenu);
		if (PlayerT != null && playerOn && keep)
		{
			if (Plugin.ViewMode.Value == "FirstPerson")
			{
				return ViewKind.FirstPerson;
			}
			if (InWorld)
			{
				return ViewKind.Diorama;
			}
		}
		return ViewKind.GameCamera;
	}

	private static void SetView(ViewKind v)
	{
		if (v == View)
		{
			return;
		}
		Plugin.L.LogInfo("View: " + v + " (was " + View + ")");
		View = v;
		ViewAnchor.ViewChanged(v);
		EyeCameras.FollowGameCamera(full: false);
		VRRig.I?.RequestRecenter();
	}

	private static void LogCameras()
	{
		try
		{
			System.Text.StringBuilder sb = new System.Text.StringBuilder("Menu: the game's camera is off while walking is on; game camera ");
			sb.Append(MainCam == null ? "none" : Util.Path(MainCam.transform) + " (enabled " + MainCam.enabled + ", object active " + MainCam.gameObject.activeInHierarchy + ")");
			sb.Append(", Camera.main ").Append(Camera.main != null ? Util.Path(Camera.main.transform) : "none").Append(", cameras:");
			foreach (Camera c in Resources.FindObjectsOfTypeAll<Camera>())
			{
				if (c == null || c.name.StartsWith("VR_"))
				{
					continue;
				}
				sb.Append("\n  ").Append(Util.Path(c.transform)).Append(" enabled ").Append(c.enabled).Append(" active ").Append(c.gameObject.activeInHierarchy)
					.Append(" depth ").Append(c.depth).Append(" target ").Append(c.targetTexture != null);
			}
			Plugin.L.LogInfo(sb.ToString());
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Menu: camera list failed: " + ex.Message);
		}
	}

	private static void LogMenu(bool playerOn, bool cameraOn, bool? walking)
	{
		int bits = (Paused ? 1 : 0) | (playerOn ? 2 : 0) | (cameraOn ? 4 : 0) | (walking == null ? 8 : walking.Value ? 16 : 0) | (menuCam ? 32 : 0);
		if (bits != lastMenuBits && menuLogs++ < 60)
		{
			Plugin.L.LogInfo("Menu " + (MenuContext ? "on" : "off") + " (paused " + Paused + ", player " + playerOn + ", camera " + cameraOn + ", walking controls " + (walking?.ToString() ?? "unknown") + ", UI camera " + menuCam + ", view " + View + ")");
			if (MenuContext && playerOn && !cameraOn && walking == true)
			{
				// test: the game's camera goes off while you can still walk (seen after loading in, until a wardrobe
				// visit): what is drawing then
				LogCameras();
			}
		}
		lastMenuBits = bits;
	}

	private static void Find()
	{
		try
		{
			Ply = AvatarSystem.Instance?.LocalAvatar;
		}
		catch
		{
			Ply = null;
		}
		PlayerT = Ply != null ? Ply.transform : null;
		IntPtr p = PlayerT != null ? PlayerT.Pointer : IntPtr.Zero;
		if (p != playerPtr)
		{
			playerPtr = p;
			ViewAnchor.PlayerChanged(PlayerT);
			HeldItem.PlayerChanged(Ply);
		}

		Camera cam = WorldCamera();
		if (cam == null && MainCam != null && !MainCam.WasCollected)
		{
			cam = MainCam;
		}
		MainCam = cam;
		IntPtr c = cam != null ? cam.Pointer : IntPtr.Zero;
		if (c != camPtr && cam != null)
		{
			camPtr = c;
			Plugin.L.LogInfo("Game camera: " + Util.Path(cam.transform) + (PlayerT != null ? " (player " + Util.Path(PlayerT) + ")" : " (no player: a menu?)"));
			ViewAnchor.ViewChanged(View);
			VRRig.I?.RequestRecenter();
			EyeCameras.FollowGameCamera(full: true);
		}
	}

	// Camera.main if it is a world camera, else the first-drawn (lowest depth) active world camera.
	private static Camera WorldCamera()
	{
		Camera main = null;
		try
		{
			main = Camera.main;
		}
		catch
		{
		}
		if (main != null && !IsMenuCam(main) && main.isActiveAndEnabled)
		{
			return main;
		}
		Camera best = null;
		try
		{
			foreach (Camera cam in Camera.allCameras)
			{
				if (IsWorldCamera(cam) && (best == null || cam.depth < best.depth))
				{
					best = cam;
				}
			}
		}
		catch
		{
		}
		return best ?? (main != null && !IsMenuCam(main) ? main : null);
	}

	private static bool IsWorldCamera(Camera cam)
	{
		return cam != null && cam.isActiveAndEnabled && cam.targetTexture == null && !cam.name.StartsWith("VR_") && !IsMenuCam(cam) && (cam.cullingMask & ~(1 << 5)) != 0;
	}

	private static bool CutscenePlaying()
	{
		try
		{
			UiRoot root = BaseUiRoot.Instance?.TryCast<UiRoot>();
			return root?.Cutscenes != null && root.Cutscenes.Count > 0;
		}
		catch
		{
			return false;
		}
	}

	private static void SetCutscene(bool on)
	{
		if (on == InCutscene)
		{
			return;
		}
		InCutscene = on;
		cutsceneCam = null;
		Plugin.L.LogInfo(on ? "Cutscene: seen from the game's camera" : "Cutscene over");
	}

	// During a cutscene the game may draw it with another camera than its world camera: the topmost one drawing.
	private static Camera CutsceneCamera()
	{
		if (!InCutscene)
		{
			return null;
		}
		Camera now = otherCamDrew;
		if (now != null && (cutsceneCam == null || now.Pointer != cutsceneCam.Pointer))
		{
			Plugin.L.LogInfo("Cutscene camera: " + Util.Path(now.transform));
			cutsceneCam = now;
		}
		if (cutsceneCam != null && (cutsceneCam.WasCollected || !cutsceneCam.isActiveAndEnabled))
		{
			cutsceneCam = null;
		}
		return cutsceneCam;
	}

	/// <summary>Before the eyes draw: where the game's (or the cutscene's) camera is and which way it looks.</summary>
	public static void ReadCamera()
	{
		if (MainCam == null || MainCam.WasCollected)
		{
			return;
		}
		Transform t = (CutsceneCamera() ?? MainCam).transform;
		GameCamPos = t.position;
		GameCamForward = t.forward;
		Vector3 flat = new Vector3(GameCamForward.x, 0f, GameCamForward.z);
		if (flat.sqrMagnitude < 1e-4f)
		{
			// looking straight down: the camera's up is its forward on the ground
			flat = new Vector3(t.up.x, 0f, t.up.z);
		}
		if (flat.sqrMagnitude > 1e-4f)
		{
			GameYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
		}
		HasGameYaw = true;
	}

	/// <summary>After the poses: the main hand's direction on the ground as a stick value, 0 when not walking.</summary>
	public static void ReadAim(VRRig rig)
	{
		Vector3 f = rig.MainAim.forward;
		f.y = 0f;
		if (!Driving || f.sqrMagnitude < 1e-4f)
		{
			AimStick = Vector2.zero;
			return;
		}
		float a = Mathf.DeltaAngle(GameYaw, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
		AimStick = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
	}
}
