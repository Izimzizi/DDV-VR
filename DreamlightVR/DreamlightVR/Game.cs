using System;
using Il2CppInterop.Runtime;
using Mdl.Avatar;
using Mdl.Ftue.Cutscenes;
using Mdl.Systems;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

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

	public static PlayerAvatar LocalPlayer;
	public static Transform PlayerRoot;
	public static Camera GameCam;

	/// <summary>The game is paused (time scale 0).</summary>
	public static bool Paused;

	/// <summary>The game's own camera draws. It is off while the game loads the world (the loading screen, also
	/// after you already stand in the world) and in some menus.</summary>
	public static bool CameraOn;

	/// <summary>A menu, pause, conversation or anything else that takes the walking controls away.</summary>
	public static bool InMenu;

	/// <summary>The game's build mode (furniture / decorating).</summary>
	public static bool BuildMode;

	public static bool CutsceneOn;

	/// <summary>The world has been played in since the title screen (player and game camera on, no menu).</summary>
	public static bool InWorld;

	/// <summary>VR is running, tracked, and the player walks the world (no menu).</summary>
	public static bool Driving;

	public static bool FirstPerson => View == ViewKind.FirstPerson;

	/// <summary>The diorama around the character (not build mode's).</summary>
	public static bool DioramaView => View == ViewKind.Diorama;

	/// <summary>Where the game's camera (or the cutscene's) is and which way it looks, read every frame.</summary>
	public static bool GameYawKnown;
	public static float GameYaw;
	public static Vector3 GameCamPos;
	public static Vector3 GameCamForward = Vector3.forward;

	/// <summary>The main hand's pointing direction as a right-stick value relative to the game's camera.</summary>
	public static Vector2 AimStickValue;

	// player / camera finding
	private static float findAt;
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

	public static void ApplyPatches()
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
			if (IsMenuCamera(cam))
			{
				menuCamDrawing = true;
				return;
			}
			if (cam.targetTexture != null || (GameCam != null && cam.Pointer == GameCam.Pointer) || cam.name.StartsWith("VR_") || (cam.cullingMask & ~(1 << 5)) == 0)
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
	public static bool IsMenuCamera(Camera c)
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

	/// <summary>Once a frame, early in VrHost.Update.</summary>
	public static void Tick()
	{
		// what drew last frame
		menuCam = menuCamDrawing;
		menuCamDrawing = false;
		otherCamDrew = otherCamDrawing;
		otherCamDrawing = null;

		bool lost = LocalPlayer == null || LocalPlayer.WasCollected || GameCam == null || GameCam.WasCollected || !GameCam.isActiveAndEnabled;
		bool newCamera = otherCamDrew != null && !CutsceneOn;
		if ((lost || newCamera) && Time.unscaledTime >= findAt)
		{
			findAt = Time.unscaledTime + 1f;
			long t = PerfDiag.Now;
			Find();
			PerfDiag.Named("tick: Game.Find", t);
		}

		Paused = Time.timeScale < 0.01f;
		bool playerOn = Alive(LocalPlayer);
		bool cameraOn = GameCam != null && GameCam.isActiveAndEnabled;
		CameraOn = cameraOn;
		bool? walking = GameControls.ContextOn("PlayerMovement");
		bool fishing = GameControls.ContextOn("FishingMinigame") == true;
		InMenu = Paused || !playerOn || !cameraOn || (walking == false && !ToolRing.WheelOpen && !fishing) || menuCam;
		// the game's inventory opened out of sight for the backpack (Backpack.Menu.cs) isn't a menu you see
		if (Backpack.Warming && !Paused && playerOn)
		{
			InMenu = false;
		}
		LogMenu(playerOn, cameraOn, walking);
		BuildMode = GameControls.ContextOn("GridEditMovement") == true && !Paused && cameraOn;
		Driving = VRRig.Ready && VRRig.I != null && VRRig.I.TrackingValid && playerOn && cameraOn && !InMenu;

		if (Time.frameCount <= cutsceneCheckUntil)
		{
			SetCutscene(CutscenePlaying());
		}
		if (MenuFallback.OnStartMenu)
		{
			InWorld = false;
		}
		else if (playerOn && cameraOn && !InMenu)
		{
			InWorld = true;
		}
		MenuTheater.Set(Plugin.MenuTheater.Value && !InWorld && !CutsceneOn);

		if (InMenu != wasMenu)
		{
			wasMenu = InMenu;
			if (InMenu)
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
		if (CutsceneOn)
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
		bool keep = !InMenu || (Plugin.MenusInFirstPerson.Value && InWorld && !ScreenPlace.GameCameraMenu);
		if (PlayerRoot != null && playerOn && keep)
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
			sb.Append(GameCam == null ? "none" : Util.Path(GameCam.transform) + " (enabled " + GameCam.enabled + ", object active " + GameCam.gameObject.activeInHierarchy + ")");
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
			Plugin.L.LogInfo(sb);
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
			Plugin.L.LogInfo("Menu " + (InMenu ? "on" : "off") + " (paused " + Paused + ", player " + playerOn + ", camera " + cameraOn + ", walking controls " + (walking?.ToString() ?? "unknown") + ", UI camera " + menuCam + ", view " + View + ")");
			if (InMenu && playerOn && !cameraOn && walking == true)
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
			LocalPlayer = AvatarSystem.Instance?.LocalAvatar;
		}
		catch
		{
			LocalPlayer = null;
		}
		PlayerRoot = LocalPlayer != null ? LocalPlayer.transform : null;
		IntPtr p = PlayerRoot != null ? PlayerRoot.Pointer : IntPtr.Zero;
		if (p != playerPtr)
		{
			playerPtr = p;
			ViewAnchor.PlayerChanged(PlayerRoot);
			HeldItem.PlayerChanged(LocalPlayer);
		}

		Camera cam = WorldCamera();
		if (cam == null && GameCam != null && !GameCam.WasCollected)
		{
			cam = GameCam;
		}
		GameCam = cam;
		IntPtr c = cam != null ? cam.Pointer : IntPtr.Zero;
		if (c != camPtr && cam != null)
		{
			camPtr = c;
			Plugin.L.LogInfo("Game camera: " + Util.Path(cam.transform) + (PlayerRoot != null ? " (player " + Util.Path(PlayerRoot) + ")" : " (no player: a menu?)"));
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
		if (main != null && !IsMenuCamera(main) && main.isActiveAndEnabled)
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
		return best ?? (main != null && !IsMenuCamera(main) ? main : null);
	}

	private static bool IsWorldCamera(Camera cam)
	{
		return cam != null && cam.isActiveAndEnabled && cam.targetTexture == null && !cam.name.StartsWith("VR_") && !IsMenuCamera(cam) && (cam.cullingMask & ~(1 << 5)) != 0;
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
		if (on == CutsceneOn)
		{
			return;
		}
		CutsceneOn = on;
		cutsceneCam = null;
		Plugin.L.LogInfo(on ? "Cutscene: seen from the game's camera" : "Cutscene over");
	}

	// During a cutscene the game may draw it with another camera than its world camera: the topmost one drawing.
	private static Camera FindCutsceneCamera()
	{
		if (!CutsceneOn)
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
		if (GameCam == null || GameCam.WasCollected)
		{
			return;
		}
		Transform t = (FindCutsceneCamera() ?? GameCam).transform;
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
		GameYawKnown = true;
	}

	/// <summary>After the poses: the main hand's direction on the ground as a stick value, 0 when not walking.</summary>
	public static void ReadAim(VRRig rig)
	{
		Vector3 f = rig.MainAim.forward;
		f.y = 0f;
		if (!Driving || f.sqrMagnitude < 1e-4f)
		{
			AimStickValue = Vector2.zero;
			return;
		}
		float a = Mathf.DeltaAngle(GameYaw, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
		AimStickValue = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
	}
}
