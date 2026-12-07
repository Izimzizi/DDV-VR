using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace DDVVR;

[BepInPlugin(Guid, "Disney Dreamlight Valley VR", Version)]
public class Plugin : BasePlugin
{
	public const string Guid = "ddv.vr";

	// The mod's version (major.minor.patch), the only place it is set. 0.2.0 = first release of this fork,
	// based on King-EJ's upstream 0.1.26.
	public const string Version = "0.2.0";

	internal static ManualLogSource L;

	internal static Plugin Instance;

	internal static Harmony Harmony;

	private static DateTime cfgStamp;

	private static float nextCfgCheck;

	internal static ConfigEntry<bool> LeftHanded;

	internal static ConfigEntry<bool> MirrorToDesktop;

	internal static ConfigEntry<bool> SkipIntros;

	internal static ConfigEntry<bool> SnapTurn;

	internal static ConfigEntry<bool> VerboseLogging;

	internal static ConfigEntry<bool> ToolDiag;

	internal static ConfigEntry<bool> PerfLog;

	internal static ConfigEntry<bool> UnityFrameLimiter;

	internal static ConfigEntry<float> MaxShadowCascades;

	internal static ConfigEntry<float> CullDistance;

	internal static ConfigEntry<string> SmartCull;

	internal static ConfigEntry<float> SmartCullSize;

	internal static ConfigEntry<bool> OcclusionCulling;

	internal static ConfigEntry<bool> ExtraLights;

	internal static ConfigEntry<bool> Haptics;

	internal static ConfigEntry<bool> GesturesOn;

	internal static ConfigEntry<bool> WristHud;

	internal static ConfigEntry<string> MovementDirection;

	internal static ConfigEntry<float> SnapTurnAngle;

	internal static ConfigEntry<float> SmoothTurnSpeed;

	internal static ConfigEntry<float> StickDeadzone;

	internal static ConfigEntry<string> ViewMode;


	internal static ConfigEntry<float> DioramaScale;

	internal static ConfigEntry<float> DioramaTableTop;

	internal static ConfigEntry<float> DioramaTableDistance;

	internal static ConfigEntry<string> TurnVignette;

	internal static ConfigEntry<float> YourEyeHeight;

	internal static ConfigEntry<bool> Seated;

	internal static ConfigEntry<bool> MatchCharacterSize;

	internal static ConfigEntry<bool> BodyFacesHead;



	internal static ConfigEntry<float> LooseToolReach;

	internal static ConfigEntry<bool> RodInHand;

	internal static ConfigEntry<string> HandOffsets;

	internal static ConfigEntry<string> ToolsHand;

	internal static ConfigEntry<bool> FingerTouch;

	internal static ConfigEntry<bool> GrabTools;

	internal static ConfigEntry<bool> PhysicalSwing;

	internal static ConfigEntry<float> SwingSpeed;

	internal static ConfigEntry<bool> AimWithTool;

	internal static ConfigEntry<bool> PhysicalPour;

	internal static ConfigEntry<bool> PhysicalCast;

	internal static ConfigEntry<float> CastSpeed;

	internal static ConfigEntry<float> YankSpeed;

	internal static ConfigEntry<bool> TwoHandedReel;

	internal static ConfigEntry<float> ReelCrankDegrees;

	internal static ConfigEntry<string> ToolHeadEnds;

	internal static ConfigEntry<bool> FrameBindings;



	internal static ConfigEntry<string> SteamPadMode;

	internal static ConfigEntry<string> SteamPadButtons;


	internal static ConfigEntry<bool> HideBodyInFirstPerson;

	internal static ConfigEntry<bool> FullBody;

	internal static ConfigEntry<string> BodyCalibration;

	internal static ConfigEntry<bool> RoomScale;

	internal static ConfigEntry<string> DisabledRenderFeatures;

	internal static ConfigEntry<float> AnchorSmoothing;

	internal static ConfigEntry<float> MinFarClip;

	internal static ConfigEntry<float> NearClip;

	internal static ConfigEntry<bool> HearFromHead;

	internal static ConfigEntry<bool> PostProcessing;

	internal static ConfigEntry<string> AntiAliasing;

	internal static ConfigEntry<string> UiAntiAliasing;

	internal static ConfigEntry<string> DlssPreset;

	internal static ConfigEntry<string> DlssSigns;

	// Samples per pixel the eyes are drawn with ([Camera] AntiAliasing MSAA2/4/8); 1 = no MSAA
	internal static int EyeMsaa
	{
		get
		{
			switch (AntiAliasing?.Value)
			{
			case "MSAA2": return 2;
			case "MSAA4": return 4;
			case "MSAA8": return 8;
			default: return 1;
			}
		}
	}

	internal static ConfigEntry<string> AimRotationOffset;

	internal static ConfigEntry<string> AimStickWhen;

	internal static ConfigEntry<bool> MenuStickSteps;


	internal static ConfigEntry<bool> WorldPrompts;

	internal static ConfigEntry<bool> VRButtonPictures;

	internal static ConfigEntry<bool> AimWithHand;

	internal static ConfigEntry<bool> RightStickInGameplay;


	internal static ConfigEntry<string> WeaponPositionOffset;

	internal static ConfigEntry<string> WeaponRotationOffset;

	internal static ConfigEntry<float> UIDistance;

	internal static ConfigEntry<float> UIWidth;

	internal static ConfigEntry<float> UIHeightOffset;

	internal static ConfigEntry<float> UIFollowAngle;

	internal static ConfigEntry<float> PanelDistance;

	internal static ConfigEntry<float> PanelHeight;

	internal static ConfigEntry<float> PanelWidth;

	internal static ConfigEntry<float> BubbleHeight;

	internal static ConfigEntry<float> BubbleScale;

	internal static ConfigEntry<bool> TouchMenus;

	internal static ConfigEntry<string> FingerTip;

	internal static ConfigEntry<bool> MenuTheater;

	internal static ConfigEntry<float> TheaterScreenDistance;

	internal static ConfigEntry<float> TheaterScreenWidth;

	internal static ConfigEntry<bool> MenusInFirstPerson;

	internal static ConfigEntry<bool> HudOnScreen;

	internal static ConfigEntry<bool> RewardFollowHand;

	internal static ConfigEntry<bool> ItemAnimDetach;

	internal static ConfigEntry<bool> RewardsInHand;

	internal static ConfigEntry<bool> NoDepthOfField;

	internal static ConfigEntry<bool> NoFog;




	internal static ConfigEntry<bool> MatchEyeShadows;

	internal static ConfigEntry<bool> MatchEyeEffects;

	internal static ConfigEntry<float> GrassDistance;


	internal static ConfigEntry<bool> SkyNoise;


	internal static ConfigEntry<float> DetailDistance;




	internal static ConfigEntry<float> ToolCloudScale;

	internal static ConfigEntry<bool> Watch;

	internal static ConfigEntry<string> WatchOffset;

	internal static ConfigEntry<float> WatchSize;

	internal static ConfigEntry<bool> ToolRing;

	internal static ConfigEntry<bool> HandMenus;

	internal static ConfigEntry<float> HandMenuWidth;

	internal static ConfigEntry<float> ToolRingRadius;

	internal static ConfigEntry<float> ToolRingModelSize;

	internal static ConfigEntry<string> HeldItemOffsets;



	internal static ConfigEntry<string> ScreenOnlyPrompts;


	internal static ConfigEntry<float> RewardHeight;

	internal static ConfigEntry<float> RewardScale;


	internal static ConfigEntry<string> RewardRotation;


	internal static ConfigEntry<float> MenuRepeatDelay;

	internal static ConfigEntry<float> MenuRepeatRate;


	internal static ConfigEntry<float> WorldPromptSize;

	internal static ConfigEntry<float> WorldPromptHeight;

	internal static ConfigEntry<float> PromptNear;

	internal static ConfigEntry<float> PromptLookAngle;





	private static readonly Dictionary<string, Vector3> vecCache = new Dictionary<string, Vector3>();

	public override void Load()
	{
		L = Log;
		Instance = this;
		BindConfig();
		if (!OwnXR.LoadLoader())
		{
			L.LogError("openxr_loader.dll (the Khronos OpenXR loader) is missing from BepInEx/plugins/DDVVR - VR disabled.");
			return;
		}
		try
		{
			ClassInjector.RegisterTypeInIl2Cpp<VRBehaviour>();
		}
		catch (Exception ex)
		{
			L.LogError("Could not register the VR behaviour: " + ex);
			return;
		}
		Harmony = new Harmony("ddv.vr");
		GameControls.Install(Harmony);
		VrGlyphs.Install(Harmony);
		HapticCues.Install(Harmony);
		global::DDVVR.ToolDiag.Install(Harmony);
		global::DDVVR.ToolSwing.Install(Harmony);
		StartupSkip.Install(Harmony);
		KeepOnReset.Install(Harmony);
		RenderFix.Install(Harmony);
		EyeMatch.Install(Harmony);
		TemporalAA.Install(Harmony);
		Dlss.Install(Harmony);
		EyeCameras.Install(Harmony);
		FrameSubmit.Install(Harmony);
		HeadAudio.Install(Harmony);
		Game.Install();
		SpawnHost();
		L.LogInfo("Disney Dreamlight Valley VR " + Version + " (DDV-VR fork) loaded (Unity " + Application.unityVersion + ", " + SystemInfo.graphicsDeviceType.ToString() + ")");
		try
		{
			L.LogInfo("Settings: View " + ViewMode.Value + ", diorama 1:" + DioramaScale.Value + ", AimWithHand " + AimWithHand.Value);
		}
		catch
		{
		}
	}

	internal static void SpawnHost()
	{
		try
		{
			GameObject gameObject = new GameObject("DDVVR");
			KeepOnReset.Keep(gameObject);
			gameObject.hideFlags = HideFlags.HideAndDontSave;
			gameObject.AddComponent<VRBehaviour>();
		}
		catch (Exception ex)
		{
			L.LogError("Could not create the VR behaviour: " + ex.Message);
		}
	}


	private void BindConfig()
	{
		LeftHanded = Config.Bind("General", "LeftHanded", defaultValue: false, "Aim with the left hand, movement on the right stick.");
		MirrorToDesktop = Config.Bind("General", "MirrorToDesktop", defaultValue: true, "Show the left-eye view in the desktop window.");
		SnapTurn = Config.Bind("General", "SnapTurn", defaultValue: false, "First person view: snap turn with the right stick (false = smooth turn). Only when RightStickInGameplay = false and AimWithHand is on.");
		SnapTurnAngle = Config.Bind("General", "SnapTurnAngle", 30f, "Degrees per snap turn.");
		SmoothTurnSpeed = Config.Bind("General", "SmoothTurnSpeed", 120f, "Degrees per second for smooth turn.");
		MovementDirection = Config.Bind("General", "MovementDirection", "Head", new ConfigDescription("First person view: which way 'forward' on the move stick goes: Head (where you look), OffHand (where the left controller points) or Aim (where the right controller points).", new AcceptableValueList<string>("Head", "OffHand", "Aim")));
		SkipIntros = Config.Bind("General", "SkipIntros", defaultValue: false, "Skip the logo / notice screens at startup and the intro video, to reach the main menu sooner.");
		VerboseLogging = Config.Bind("General", "VerboseLogging", defaultValue: false, "Extra diagnostics in the log.");
		SmartCull = Config.Bind("Camera", "SmartCull", "Auto", new ConfigDescription("Hide small objects far away, by how big they look from your head (buildings, ground and trees stay). Off; Fixed = hide objects smaller than SmartCullSize; Auto = hide only as much as needed to keep the headset's frame rate, at most what Fixed would hide.", new AcceptableValueList<string>("Off", "Fixed", "Auto")));
		OcclusionCulling = Config.Bind("Camera", "OcclusionCulling", defaultValue: true, "The eyes skip objects hidden behind others (the game\'s own occlusion data). Off is only for testing what it saves.");
		SmartCullSize = Config.Bind("Camera", "SmartCullSize", 1f, "Smart cull: objects that look smaller than this many degrees (and are over 25 m away) are hidden; Auto goes up to it. 1 = a 1 m object past about 57 m.");
		CullDistance = Config.Bind("Camera", "CullDistance", 0f, "The eyes stop drawing objects past this many metres (on the layers the game's Ultra Low preset culls at 75 m). 0 = off, as the game's preset.");
		ExtraLights = Config.Bind("Camera", "ExtraLights", defaultValue: true, "Lamps and other lights besides the sun. Off = only the sun lights the world (less work per eye).");
		MaxShadowCascades = Config.Bind("Camera", "MaxShadowCascades", 0f, "At most this many sun shadow layers (cascades); each is drawn for both eyes. 0 = the game's preset (Ultra High has 4, Medium 2). Same shadow distance, coarser far shadows.");
		UnityFrameLimiter = Config.Bind("Camera", "UnityFrameLimiter", defaultValue: true, "Unity's frame limiter at the headset's refresh rate. Off = only the VR runtime paces the frames (test this if the view judders).");
		PerfLog = Config.Bind("Diagnostics", "PerfLog", defaultValue: false, "Every 10 s, logs the frame rate and how long each part of the mod and the OpenXR frame calls take (for finding slowdowns).");
		ToolDiag = Config.Bind("Diagnostics", "ToolDiag", defaultValue: false, "Logs tool use, fishing steps and where the fishing rod sits, and records controller motion around them to BepInEx\\ddvvr_tooldiag.csv (for developing physical tool use).");
		Haptics = Config.Bind("General", "Haptics", defaultValue: true, "Controller vibration.");
		GesturesOn = Config.Bind("Gestures", "Enabled", defaultValue: true, "Body gestures: reach over a shoulder and grip = inventory, wave a raised hand at a villager = talk to them (like A), look at your left wrist = hand HUD.");
		WristHud = Config.Bind("Gestures", "WristHud", defaultValue: true, "What is on the watch (time, energy, quest) shows only while you look at your wrist.");
		ViewMode = Config.Bind("View", "ViewMode", "Diorama", new ConfigDescription("Diorama = the valley as a model on a table in front of you, your character in the middle (grips drag / zoom / turn it). FirstPerson = you are the character (view at its head, aim with your hand). Switch in the mod's settings menu.", new AcceptableValueList<string>("Diorama", "FirstPerson")));
		DioramaScale = Config.Bind("Diorama", "Scale", 20f, "Diorama view: game metres per real metre at the start (bigger = a smaller model). Both grips or the right stick zoom it while playing.");
		DioramaTableTop = Config.Bind("Diorama", "TableTop", 0.8f, "Diorama view: how high above your real floor the ground under the character is (metres).");
		DioramaTableDistance = Config.Bind("Diorama", "TableDistance", 0.45f, "Diorama view: how far in front of you the character stands (metres).");
		TurnVignette = Config.Bind("Comfort", "Vignette", "Medium", new ConfigDescription("First person: the edges of the view darken while you turn with the stick. Off, Light, Medium or High (a smaller clear middle, darker edges).", new AcceptableValueList<string>("Off", "Light", "Medium", "High")));
		FrameBindings = Config.Bind("OpenXR", "FrameBindings", true, "Add the Steam Frame controller layout (d-pad, bumpers, View, Menu, X/Y on the right controller) and extra button actions to the OpenXR session. The extra actions can also be rebound in SteamVR's controller binding screen for the game. Restart the game after changing.");
		SteamPadMode = Config.Bind("SteamPad", "Mode", "Auto", "Extra buttons from Steam Input (Steam Frame: d-pad, bumpers, View, Menu, X/Y on the right controller), read as an XInput gamepad. Auto = use them unless the game already reads that gamepad itself. Always = always add them. Off = only the VR (OpenXR) buttons.");
		SteamPadButtons = Config.Bind("SteamPad", "ExtraButtons", "DpadUp,DpadDown,DpadLeft,DpadRight,LB,RB,Menu,View,X,Y", "Buttons taken from the Steam pad when the runtime does not give the mod the Steam Frame profile: DpadUp, DpadDown, DpadLeft, DpadRight, LB, RB, Menu, View, A, B, X, Y.");
		LooseToolReach = Config.Bind("Hands", "LooseToolReach", 1.2f, "Tools that are not on the hand bone (the fishing rod is on its own bone) follow your hand when the game's animation has them within this distance of the hand (metres, measured at the tool's grip). 0 = off.");
		ToolsHand = Config.Bind("Hands", "ToolsHand", "Right", new ConfigDescription("CharacterHands: which of your hands holds tools. The game holds them in the character's left hand: Left = each hand on its own controller; Right = the hands swap controllers and are drawn mirrored.", new AcceptableValueList<string>("Left", "Right")));
		FingerTouch = Config.Bind("Hands", "FingerTouch", defaultValue: true, "The character's fingers follow yours on the controller: the grip closes the middle, ring and little fingers, the index closes on the trigger as you touch it (more as you pull), the thumb closes when it touches the stick, the thumb rest or a face button. A hand holding a tool keeps the game's grip.");
		GrabTools = Config.Bind("Hands", "GrabTools", defaultValue: true, "CharacterHands: a tool you pick floats in front of you; grip near it to take it, exactly where and how you grab it (grab it again with either hand any time). Off = it sits in the character's hand.");
		PhysicalSwing = Config.Bind("Hands", "PhysicalSwing", defaultValue: true, "First person: swing the pickaxe or shovel (a fast downward swing) to use it, like pressing the use-tool button.");
		SwingSpeed = Config.Bind("Hands", "SwingSpeed", 2.5f, "PhysicalSwing: how fast the tool head must move (metres per second, relative to your head).");
		AimWithTool = Config.Bind("Hands", "AimWithTool", defaultValue: true, "First person: the pickaxe and shovel are used where the tool head is (where a swing stops, or the ground under the head when you press the button): the character turns to face that spot and the shovel digs there. Off = in front of the character, as in the game.");
		PhysicalPour = Config.Bind("Hands", "PhysicalPour", defaultValue: true, "First person: tilt the watering can (spout down) to water where the spout is, like pressing the use-tool button; keep it tilted to keep watering.");
		PhysicalCast = Config.Bind("Hands", "PhysicalCast", defaultValue: true, "First person: hold the fishing rod back (tip behind your head) to move the cast circle out, fling it forward to cast; pull it up quickly to hook a fish / reel.");
		CastSpeed = Config.Bind("Hands", "CastSpeed", 2f, "PhysicalCast: how fast the rod tip must move forward to cast (metres per second, relative to your head).");
		YankSpeed = Config.Bind("Hands", "YankSpeed", 2f, "PhysicalCast: how fast the rod tip must move up to hook / reel (metres per second, relative to your head).");
		TwoHandedReel = Config.Bind("Hands", "TwoHandedReel", defaultValue: true, "GrabTools: while one hand holds the fishing rod, gripping with the other hand near the reel takes the reel (not the rod); keep gripping and crank round to reel when a fish bites.");
		ReelCrankDegrees = Config.Bind("Hands", "ReelCrankDegrees", 120f, "TwoHandedReel: how far you must crank the reel (degrees, either way) after a fish bites to answer it - or, with nothing biting, to reel the line in (cancel).");
		ToolHeadEnds = Config.Bind("Hands", "ToolHeadEnds", "", "Which end of each tool is its head (A / B), learned from the game's own animation the first time you use the tool. Empty = learn again.");
		HandOffsets = Config.Bind("Hands", "HandOffsets", "", "CharacterHands: the hands line up with the controllers by themselves; this fine-tunes where the grip sits on each controller (right=px,py,pz metres, rx,ry,rz degrees;left=...). Set with \"Calibrate left / right hand\" in the VR settings menu. A controller without its own entry uses the mirror image of the other. Empty = defaults.");
		RodInHand = Config.Bind("Hands", "RodInHand", defaultValue: true, "The fishing rod stays in your hand while fishing (cast, wait, catch). Off = it follows the game's fishing animation like the other tools (ItemAnimDetach).");
		YourEyeHeight = Config.Bind("View", "YourEyeHeight", 0f, "Your standing eye height above the floor (metres), from 'Measure your height' in the VR settings menu. 0 = not measured (1.60 is used).");
		Seated = Config.Bind("View", "Seated", defaultValue: false, "You play sitting: the view is lifted to your standing eye height (measured when switched on or on a re-centre).");
		MatchCharacterSize = Config.Bind("View", "MatchCharacterSize", defaultValue: true, "First person: the world is scaled so your eyes are at the character's eyes, with your real floor on its feet. false = life size (1 real metre = 1 game metre).");
		BodyFacesHead = Config.Bind("View", "BodyFacesHead", defaultValue: true, "First person: the character faces where your headset faces, also when walking sideways or backwards. Off = it turns to the walking direction, as in the game.");
		HideBodyInFirstPerson = Config.Bind("View", "HideBodyInFirstPerson", defaultValue: true, "First person: hide the character's body (so you don't look out of its head).");
		FullBody = Config.Bind("View", "FullBody", defaultValue: false, "First person: show the whole body (all but the head) and pose it to you: its arms reach your controllers, it leans, bends and crouches with your head. Tools stay in the hand set by [Hands] ToolsHand. Takes the place of HideBodyInFirstPerson.");
		BodyCalibration = Config.Bind("View", "BodyCalibration", "", "FullBody: your body's measurements in real metres (span = fist to fist with arms out in a T, drop = shoulders below the eyes, front = eyes in front of the shoulders), set by \"Calibrate body (T-pose)\" in the VR settings menu. The character's arms take your length and its shoulders sit where yours are. Empty = the character's own proportions.");
		RoomScale = Config.Bind("View", "RoomScale", defaultValue: true, "First person: when you walk around your room the character walks with you (along the ground it can walk on), so you stay in its body.");
		DisabledRenderFeatures = Config.Bind("Camera", "DisabledRenderFeatures", "DepthOfField,MotionBlur,AmbientOcclusion", "Game render effects switched off in VR (post-processing effect names like DepthOfField, MotionBlur, Bloom, Vignette, Grain, ChromaticAberration, AmbientOcclusion, ColorGrading, and Fog; comma separated). The log lists the effects the game uses.");
		AnchorSmoothing = Config.Bind("Camera", "AnchorSmoothing", 0f, "Smooths out bumps of the view position (e.g. 15). 0 = off.");
		NearClip = Config.Bind("Camera", "NearClip", 0.03f, "Near clip plane of the VR eyes (metres).");
		MinFarClip = Config.Bind("Camera", "MinFarClip", 300f, "Minimum draw distance for the VR eyes.");
		HearFromHead = Config.Bind("Audio", "HearFromHead", defaultValue: true, "Hear the game from your head: sounds come from where they are around you as you turn (diorama: as if you stood at the table's middle). Off = from the game's own camera.");
		PostProcessing = Config.Bind("Camera", "PostProcessing", defaultValue: true, "Render the game's post-processing (colour grading, bloom...) in the headset.");
		AntiAliasing = Config.Bind("Camera", "AntiAliasing", "MSAA4", new ConfigDescription("Smooths jagged edges in the headset. MSAA2 / MSAA4 / MSAA8 = hardware multisampling (steady edges, best in VR; costs GPU, more samples cost more); FXAA / SMAA = an edge-blur pass (cheap, slightly soft, needs PostProcessing and the game's post-processing on); TAA = temporal anti-aliasing, built up over several frames (also smooths leaves and other fine detail MSAA can't; can smear a little on fast movement; needs post-processing on); DLAA = NVIDIA DLSS at full resolution (NVIDIA RTX graphics cards only): temporal like TAA but sharper, also smooths leaves; costs more GPU than TAA; DLSS Quality / Balanced / Performance = the eyes drawn at 67 / 58 / 50 % size per side and brought up to full size by DLSS (faster, a little softer the lower you go; same DlssPreset); Auto = whatever the game's graphics preset uses (its TAA becomes SMAA); None = off.", new AcceptableValueList<string>("Auto", "None", "FXAA", "SMAA", "MSAA2", "MSAA4", "MSAA8", "TAA", "DLAA", "DLSS Quality", "DLSS Balanced", "DLSS Performance")));
		AntiAliasing.SettingChanged += AntiAliasingChanged;
		UiAntiAliasing = Config.Bind("Camera", "UiAntiAliasing", "Auto", new ConfigDescription("The VR UI (the UI screen, world icons, hand HUD) and the world's anti-aliasing. Separate = the UI is drawn on its own and laid over the world after its anti-aliasing, so it stays sharp (TAA / DLAA would smear it as you move your head, FXAA / SMAA blur its text); it needs no anti-aliasing of its own (the screen is a filtered texture, the text is smooth at any size), but it is then always drawn on top, so world icons show through walls; costs a little GPU and memory. SameAsWorld = the UI goes through the world's anti-aliasing, as before. Auto = Separate when the world uses FXAA, SMAA, TAA or DLAA, otherwise SameAsWorld.", new AcceptableValueList<string>("Auto", "Separate", "SameAsWorld")));
		DlssPreset = Config.Bind("Camera", "DlssPreset", "Default", new ConfigDescription("DLAA and the DLSS modes: which DLSS model. Default = DLSS's own choice (K, the transformer model); J = like K, a little less ghosting, a little more flicker; L / M = the lighter models DLSS uses for its faster modes; F = the older CNN model (sharper but more shimmer and ghosting; NVIDIA marks it deprecated, a newer nvngx_dlss.dll may ignore it and use the default).", new AcceptableValueList<string>("Default", "F", "J", "K", "L", "M")));
		DlssSigns = Config.Bind("Camera", "DlssSigns", "1,1,-1,-1", "DLAA, for testing: multipliers for the jitter (x, y) and the motion vectors (x, y) handed to DLSS. A wrong jitter sign shows as a blurry or wobbling picture, a wrong motion sign as smearing when you turn your head.");
		AimWithHand = Config.Bind("Aiming", "AimWithHand", defaultValue: false, "First person view: the character aims where your right controller points (sent to the game as its right stick).");
		AimStickWhen = Config.Bind("Aiming", "AimStickWhen", "Always", new ConfigDescription("First person: when the pointing direction goes to the game. Aiming = while LT (aim) or the right trigger is held, Always = all the time.", new AcceptableValueList<string>("Aiming", "Always")));
		AimRotationOffset = Config.Bind("Aiming", "AimRotationOffset", "70,0,0", "Euler offset from the raw controller pose to the pointing direction (x = tilt up/down).");
		WeaponPositionOffset = Config.Bind("Hands", "HeldItemPosition", "0,-0.1,0.02", "Where the character's hand sits on your controller (metres: x right, y up, z forward).");
		WeaponRotationOffset = Config.Bind("Hands", "HeldItemRotation", "-15,150,-15", "How the character's hand is turned on your controller (degrees x,y,z). Change in the VR settings menu.");
		RewardsInHand = Config.Bind("Hands", "RewardsInHand", defaultValue: true, "First person: what the character holds up to show (a caught fish, rewards, recipe books, food) floats above your free controller (the one not holding a tool, e.g. the fishing rod).");
		RewardHeight = Config.Bind("Hands", "RewardHeight", 0.15f, "How high above the right controller those float (metres).");
		RewardFollowHand = Config.Bind("Hands", "RewardFollowHand", defaultValue: true, "The caught fish / reward turns with your right controller (twist your hand to look at it from every side).");
		RewardRotation = Config.Bind("Hands", "RewardRotation", "0,0,0", "Extra turn of the fish / reward in your hand (degrees x,y,z).");
		RewardScale = Config.Bind("Hands", "RewardScale", 0.5f, "Size of a caught fish / reward shown above the right controller (1 = the game's size).");
		ItemAnimDetach = Config.Bind("Hands", "ItemAnimDetach", defaultValue: true, "While the character uses the item (watering, digging, mining...) it leaves your controller and plays the game's animation, then comes back to your hand.");
		HeldItemOffsets = Config.Bind("Hands", "HeldItemOffsets", "acc_wateringcan=0,0.08,0.04,-30,180,120;acc_gardeningShovel=-0.02,-0.36,-0.1,-90,120,-15;acc_pickaxe=-0.14,-0.08,-0.1,30,-165,15;acc_phone=-0.04,-0.1,0.04,0,165,-60", "Each held item's own placement (set in the VR settings menu while holding it): name=px,py,pz,rx,ry,rz;...");
		ToolCloudScale = Config.Bind("UI", "ToolCloudScale2", 0.6f, "Size of the purple tool cloud in the middle of the tool ring.");
		Watch = Config.Bind("UI", "Watch", defaultValue: true, "A watch on the back of your off-hand wrist: the time, your energy and currencies; the quest tracker and the game's pop-ups over it.");
		WatchOffset = Config.Bind("UI", "WatchOffset", "0.035,0,-0.07", "Where the watch sits from the off-hand controller (metres: x out of the back of the wrist, y up, z forward).");
		WatchSize = Config.Bind("UI", "WatchSize", 0.055f, "Width of the watch face (metres).");
		HandMenus = Config.Bind("UI", "HandMenus", defaultValue: true, "The inventory, the map and the journal are held in your off hand: the inventory rises out of a backpack, the map is a paper map, the journal an open book.");
		HandMenuWidth = Config.Bind("UI", "HandMenuWidth", 0.45f, "Width of a menu held in your hand (metres).");
		ToolRing = Config.Bind("UI", "ToolRing", defaultValue: true, "The tool wheel shows your real tools in a ring around your hand; reach into one to pick it.");
		ToolRingRadius = Config.Bind("UI", "ToolRingRadius", 0.12f, "Radius of the tool ring (metres).");
		ToolRingModelSize = Config.Bind("UI", "ToolRingModelSize", 0.07f, "Size of each tool in the ring (metres).");
		MatchEyeShadows = Config.Bind("Camera", "MatchEyeShadows", defaultValue: true, "Shadows the same in both eyes: the right eye uses the left eye's shadow maps each frame (also a sharper shadow map and steadier fitting).");
		MatchEyeEffects = Config.Bind("Camera", "MatchEyeEffects", defaultValue: true, "The game's grass, sky, fog and water light patterns look the same in both eyes: both eyes cull with one view and share one grass mask, and the sky / fog / caustics shaders get each eye's off-centre view right.");
		GrassDistance = Config.Bind("Camera", "GrassDistance", 1.5f, "How far the game's grass is drawn, times the game's own distance: further pushes the grass popping in / out at its edge away from you.");
		SkyNoise = Config.Bind("Camera", "SkyNoise", defaultValue: true, "The weather pass's noise on the sky / fog (off: a smooth sky / fog, in case its patches look different in each eye).");
		DetailDistance = Config.Bind("Camera", "DetailDistance", 2f, "Models keep their detailed version this many times further than the game's own setting (Unity LOD bias). Each eye picks the model on its own, so a model (and the grass it cuts out of the ground, like roads and placed objects) can switch at a different moment in each eye: further away, you don't see it. 1 = the game's.");
		RightStickInGameplay = Config.Bind("Aiming", "RightStickInGameplay", defaultValue: false, "First person: send the right stick to the game as its right stick (instead of hand aiming + turning). Normal view always does this.");
		MenuStickSteps = Config.Bind("Input", "MenuStickSteps", defaultValue: true, "Menus: the left stick moves one item at a time (then repeats slowly while held) instead of racing through lists.");
		MenuRepeatDelay = Config.Bind("Input", "MenuRepeatDelay", 0.45f, "Menus: seconds before a held stick starts repeating.");
		MenuRepeatRate = Config.Bind("Input", "MenuRepeatRate", 0.18f, "Menus: seconds between repeats while the stick is held.");
		WorldPrompts = Config.Bind("UI", "WorldPrompts", defaultValue: true, "The game's floating prompts (interact button, progress circle, locked, speech) hang in the world over what they belong to, shown when it is near you or you look at it.");
		ScreenOnlyPrompts = Config.Bind("UI", "ScreenOnlyPrompts", "ItemSelector,GardeningTaskInfo,ItemAmount,HudLimit,AddressablesHud,FishingReel,StallShelf,HourglassMaterialization", "Game pop-ups (by type name, comma separated) that stay on the VR screen instead of floating in the world: item pickers (seeds...), item gained / given pop-ups.");
		WorldPromptSize = Config.Bind("UI", "WorldPromptSize", 0.0006f, "Size of the prompts in the world (they grow with distance, so they always look the same size).");
		WorldPromptHeight = Config.Bind("UI", "WorldPromptHeight", 0.3f, "Prompts float this far above the top of what they belong to (game units).");
		PromptNear = Config.Bind("UI", "PromptNear", 4f, "Prompts show for things this near your character (game units)...");
		PromptLookAngle = Config.Bind("UI", "PromptLookAngle", 10f, "...or when you look this close to them (degrees).");
		VRButtonPictures = Config.Bind("UI", "VRButtonPictures", defaultValue: true, "The game's button prompts show the VR controller's own buttons (Steam Frame, or Quest / Index), the ones that do that action now. Off: the game's Xbox pictures.");
		UIDistance = Config.Bind("UI", "Distance", 1.6f, "HUD screen (no menu open) distance (metres).");
		UIWidth = Config.Bind("UI", "Width", 1.6f, "HUD screen width (metres).");
		UIHeightOffset = Config.Bind("UI", "HeightOffset", -0.1f, "HUD screen height from your eyes (metres).");
		UIFollowAngle = Config.Bind("UI", "FollowAngle", 40f, "The HUD screen (no menu open) turns after you once you look this far away (degrees).");
		PanelDistance = Config.Bind("UI", "PanelDistance", 0.5f, "Menus open on a panel this far in front of you (metres), within reach of your fingers.");
		PanelHeight = Config.Bind("UI", "PanelHeight", -0.25f, "Menu panel height from your eyes (metres).");
		PanelWidth = Config.Bind("UI", "PanelWidth", 0.7f, "Menu panel width (metres).");
		BubbleHeight = Config.Bind("UI", "BubbleHeight", 0.1f, "Conversations: gap between the speaker's head and the bottom of their text bubble (metres).");
		BubbleScale = Config.Bind("UI", "BubbleScale", 1f, "Conversations: size of the speaker's text bubble (1 = the menu panel's text size).");
		TouchMenus = Config.Bind("UI", "TouchMenus", defaultValue: true, "Press the menu panel with a fingertip (either hand). Stick and buttons work as well.");
		FingerTip = Config.Bind("UI", "FingerTip", "0,-0.01,0.06", "Where your fingertip is from the controller (metres: x right, y up, z forward).");
		MenuTheater = Config.Bind("UI", "MenuTheater", defaultValue: true, "Title screen, intros and loading before the game world: you stand in a quiet room in front of a big fixed screen.");
		TheaterScreenDistance = Config.Bind("UI", "TheaterScreenDistance", 3f, "Title screen room: distance to the big screen (metres).");
		TheaterScreenWidth = Config.Bind("UI", "TheaterScreenWidth", 3.6f, "Title screen room: width of the big screen (metres).");
		MenusInFirstPerson = Config.Bind("UI", "MenusInFirstPerson", defaultValue: true, "First person view: stay in first person while a menu (map, quest log, settings, inventory...) or a conversation is open. Scenes where the game moves its own camera to show something (build mode, wardrobe) still use the game's camera.");
		HudOnScreen = Config.Bind("UI", "HudOnScreen", defaultValue: true, "Show the game's HUD and menus on the floating VR screen.");
		NoDepthOfField = Config.Bind("Camera", "NoDepthOfField", defaultValue: true, "Switch off the game's depth-of-field blur (and motion blur) - blurry backgrounds feel wrong in VR.");
		NoFog = Config.Bind("Camera", "NoFog", defaultValue: true, "Switch off the scene fog / distance haze.");
		StickDeadzone = Config.Bind("Input", "StickDeadzone", 0.15f, "Thumbstick dead zone.");
	}

	internal static Vector3 ParseVector(string s, Vector3 fallback)
	{
		try
		{
			string[] array = s.Split(',');
			if (array.Length != 3)
			{
				return fallback;
			}
			return new Vector3(float.Parse(array[0].Trim(), CultureInfo.InvariantCulture), float.Parse(array[1].Trim(), CultureInfo.InvariantCulture), float.Parse(array[2].Trim(), CultureInfo.InvariantCulture));
		}
		catch
		{
			return fallback;
		}
	}

	internal static Vector3 Vec(string s)
	{
		if (s == null)
		{
			return Vector3.zero;
		}
		if (!vecCache.TryGetValue(s, out var value))
		{
			value = ParseVector(s, Vector3.zero);
			vecCache[s] = value;
		}
		return value;
	}

	// [Camera] AntiAliasing changed (live config reload): new eye textures, URP asset count, eye AA pass
	private static void AntiAliasingChanged(object sender, EventArgs e)
	{
		VRRig.I?.ApplyEyeTextures();
		RenderFix.RefreshAssets();
		EyeCameras.FollowGameCamera(full: true);
		Dlss.Reset();
	}

	internal static void CheckConfigReload()
	{
		if (Instance != null && !(Time.unscaledTime < nextCfgCheck))
		{
			nextCfgCheck = Time.unscaledTime + 1f;
			ReloadIfChanged();
		}
	}

	internal static void NoteOwnSave()
	{
		try
		{
			cfgStamp = File.GetLastWriteTimeUtc(Instance.Config.ConfigFilePath);
		}
		catch
		{
		}
	}

	internal static void ReloadIfChanged()
	{
		if (Instance == null)
		{
			return;
		}
		try
		{
			string configFilePath = Instance.Config.ConfigFilePath;
			if (!File.Exists(configFilePath))
			{
				return;
			}
			DateTime lastWriteTimeUtc = File.GetLastWriteTimeUtc(configFilePath);
			if (cfgStamp == default(DateTime))
			{
				cfgStamp = lastWriteTimeUtc;
			}
			else if (!(lastWriteTimeUtc == cfgStamp))
			{
				bool saveOnConfigSet = Instance.Config.SaveOnConfigSet;
				Instance.Config.SaveOnConfigSet = false;
				try
				{
					Instance.Config.Reload();
				}
				finally
				{
					Instance.Config.SaveOnConfigSet = saveOnConfigSet;
				}
				cfgStamp = File.GetLastWriteTimeUtc(configFilePath);
				L.LogInfo("Config reloaded (live).");
			}
		}
		catch (Exception ex)
		{
			L.LogWarning("Config reload failed: " + ex.Message);
		}
	}

	internal static void Verbose(string msg)
	{
		if (VerboseLogging != null && VerboseLogging.Value)
		{
			L.LogInfo(msg);
		}
	}
}
