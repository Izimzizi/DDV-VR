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

	internal static ConfigEntry<bool> FastFrameHandover;

	internal static ConfigEntry<bool> Haptics;

	internal static ConfigEntry<string> MovementDirection;

	internal static ConfigEntry<float> SnapTurnAngle;

	internal static ConfigEntry<float> SmoothTurnSpeed;

	internal static ConfigEntry<float> StickDeadzone;

	internal static ConfigEntry<string> ViewMode;

	internal static ConfigEntry<string> ViewToggleButton;

	internal static ConfigEntry<float> NormalViewZoom;

	internal static ConfigEntry<float> NormalViewHeightOffset;

	internal static ConfigEntry<float> NormalViewPitch;

	internal static ConfigEntry<float> EyeHeight;

	internal static ConfigEntry<bool> BodyFacesHead;

	internal static ConfigEntry<float> BuildModeTilt;

	internal static ConfigEntry<bool> BuildModeGamepad;

	internal static ConfigEntry<float> LooseToolReach;

	internal static ConfigEntry<bool> RodInHand;

	internal static ConfigEntry<bool> CharacterHands;

	internal static ConfigEntry<string> HandOffsets;

	internal static ConfigEntry<string> ToolsHand;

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

	internal static ConfigEntry<bool> FrameLayout;

	internal static ConfigEntry<bool> FrameSwapXBFirstPerson;

	internal static ConfigEntry<string> SteamPadMode;

	internal static ConfigEntry<string> SteamPadButtons;

	internal static ConfigEntry<bool> SteamPadSticks;

	internal static ConfigEntry<bool> EyeFromHeadBone;

	internal static ConfigEntry<bool> HideBodyInFirstPerson;

	internal static ConfigEntry<string> DisabledRenderFeatures;

	internal static ConfigEntry<float> WorldScale;

	internal static ConfigEntry<float> EyeHeightOffset;

	internal static ConfigEntry<float> AnchorSmoothing;

	internal static ConfigEntry<float> MinFarClip;

	internal static ConfigEntry<float> NearClip;

	internal static ConfigEntry<bool> MoveAudioListenerToHead;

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

	internal static ConfigEntry<string> LaserSight;

	internal static ConfigEntry<string> LaserButton;

	internal static ConfigEntry<string> AimStickWhen;

	internal static ConfigEntry<bool> MenuStickSteps;

	internal static ConfigEntry<bool> HandHud;

	internal static ConfigEntry<bool> WorldPrompts;

	internal static ConfigEntry<bool> XboxButtonIcons;

	internal static ConfigEntry<bool> AimWithHand;

	internal static ConfigEntry<bool> RightStickInGameplay;

	internal static ConfigEntry<bool> ForceGamepadMode;

	internal static ConfigEntry<bool> WeaponInHand;

	internal static ConfigEntry<string> WeaponPositionOffset;

	internal static ConfigEntry<string> WeaponRotationOffset;

	internal static ConfigEntry<string> UIFollowMode;

	internal static ConfigEntry<string> UIHandOffset;

	internal static ConfigEntry<float> UIDistance;

	internal static ConfigEntry<float> UIWidth;

	internal static ConfigEntry<float> UIHeightOffset;

	internal static ConfigEntry<float> UIFollowAngle;

	internal static ConfigEntry<float> UIHandWidth;

	internal static ConfigEntry<int> UIResolutionX;

	internal static ConfigEntry<int> UIResolutionY;

	internal static ConfigEntry<bool> UIMatchGameResolution;

	internal static ConfigEntry<bool> MenuTheater;

	internal static ConfigEntry<float> TheaterScreenDistance;

	internal static ConfigEntry<float> TheaterScreenWidth;

	internal static ConfigEntry<bool> MenusInFirstPerson;

	internal static ConfigEntry<bool> HudOnScreen;

	internal static ConfigEntry<bool> RewardFollowHand;

	internal static ConfigEntry<bool> ItemAnimDetach;

	internal static ConfigEntry<bool> PointerInteract;

	internal static ConfigEntry<bool> RewardsInHand;

	internal static ConfigEntry<bool> UIPlainRender;

	internal static ConfigEntry<bool> NoDepthOfField;

	internal static ConfigEntry<bool> NoFog;



	internal static ConfigEntry<bool> VirtualGamepad;

	internal static ConfigEntry<bool> SwapXBFirstPerson;

	internal static ConfigEntry<bool> MatchEyeShadows;

	internal static ConfigEntry<bool> MatchEyeEffects;

	internal static ConfigEntry<float> GrassDistance;


	internal static ConfigEntry<bool> SkyNoise;


	internal static ConfigEntry<float> DetailDistance;

	internal static ConfigEntry<bool> HandWheels;

	internal static ConfigEntry<float> HandWheelScale;

	internal static ConfigEntry<float> HandWheelSize;

	internal static ConfigEntry<float> ViewToggleHold;

	internal static ConfigEntry<float> ToolCloudScale;

	internal static ConfigEntry<string> HeldItemOffsets;

	internal static ConfigEntry<string> HandHudRightOffset;

	internal static ConfigEntry<string> FlatCameraMode;

	internal static ConfigEntry<string> ScreenOnlyPrompts;

	internal static ConfigEntry<float> HandHudRightScale;

	internal static ConfigEntry<float> PickerDistance;

	internal static ConfigEntry<float> PickerHeight;

	internal static ConfigEntry<float> PickerSize;

	internal static ConfigEntry<float> WorldPromptItemHeight;

	internal static ConfigEntry<float> RewardHeight;

	internal static ConfigEntry<float> RewardScale;

	internal static ConfigEntry<float> CustomHandSize;

	internal static ConfigEntry<string> HandWheelOffset;

	internal static ConfigEntry<string> HandShader;

	internal static ConfigEntry<string> RewardRotation;

	internal static ConfigEntry<string> HandModel;

	internal static ConfigEntry<string> CustomHandFile;

	internal static ConfigEntry<string> CustomHandObject;

	internal static ConfigEntry<string> CustomHandTexture;

	internal static ConfigEntry<string> HandColor;

	internal static ConfigEntry<string> LeftHandPosition;

	internal static ConfigEntry<string> LeftHandRotation;

	internal static ConfigEntry<string> RightHandPosition;

	internal static ConfigEntry<string> RightHandRotation;

	internal static ConfigEntry<string> HandHudLeftOffset;

	internal static ConfigEntry<float> MenuRepeatDelay;

	internal static ConfigEntry<float> MenuRepeatRate;

	internal static ConfigEntry<float> HandHudScale;

	internal static ConfigEntry<float> LeftHandScale;

	internal static ConfigEntry<float> RightHandScale;

	internal static ConfigEntry<float> WorldPromptSize;

	internal static ConfigEntry<float> WorldPromptHeight;

	internal static ConfigEntry<bool> SwapHandShape;

	internal static ConfigEntry<bool> FlipHandFaces;

	internal static ConfigEntry<bool> HandDoubleSided;

	internal static ConfigEntry<bool> MirrorRightFromLeft;

	internal static ConfigEntry<string> ActionOverrides;

	internal static ConfigEntry<int> RewiredPlayer;

	internal static readonly Dictionary<PadControl, ConfigEntry<string>> PadMap = new Dictionary<PadControl, ConfigEntry<string>>();

	private static string helpText;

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
		Patches.Install(Harmony);
		global::DDVVR.ToolDiag.Install(Harmony);
		global::DDVVR.ToolSwing.Install(Harmony);
		StartupSkip.Install(Harmony);
		RenderFix.Install(Harmony);
		EyeMatch.Install(Harmony);
		TemporalAA.Install(Harmony);
		Dlss.Install(Harmony);
		SpawnHost();
		L.LogInfo("Disney Dreamlight Valley VR " + Version + " (DDV-VR fork) loaded (Unity " + Application.unityVersion + ", " + SystemInfo.graphicsDeviceType.ToString() + ")");
		try
		{
			L.LogInfo("Settings: View " + ViewMode.Value + ", Zoom " + NormalViewZoom.Value + ", AimWithHand " + AimWithHand.Value);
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
			UnityEngine.Object.DontDestroyOnLoad(gameObject);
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
		FastFrameHandover = Config.Bind("Camera", "FastFrameHandover", defaultValue: true, "Hand each frame to the VR bridge without waiting for Unity's render thread (the eye textures' native pointers are fetched once). false = fetch them every frame as before (for testing).");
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
		ViewMode = Config.Bind("View", "ViewMode", "Normal", new ConfigDescription("Normal = you look down on the game from where its own camera is (like the flat game, but in 3D). FirstPerson = you are the character (view at its head, aim with your hand). ViewToggleButton switches.", new AcceptableValueList<string>("Normal", "FirstPerson")));
		ViewToggleButton = Config.Bind("View", "ViewToggleCombo", "MainGrip+MainStickClick", "VR controls held together to switch Normal <-> FirstPerson view (empty = off). Default: right grip + right stick click.");
		ViewToggleHold = Config.Bind("View", "ViewToggleHold", 1.7f, "How long (seconds) the view-toggle combo must be held.");
		NormalViewZoom = Config.Bind("View", "NormalViewZoom", 1f, "Normal view: 1 = exactly where the game's camera is, smaller = closer to the player (along the same line), e.g. 0.4.");
		NormalViewHeightOffset = Config.Bind("View", "NormalViewHeightOffset", 0f, "Normal view: metres up (+) or down (-).");
		NormalViewPitch = Config.Bind("View", "NormalViewPitch", 0f, "Normal view: tilts the whole world towards you (degrees) so you don't have to look so far down. 0 = off (natural), e.g. 25.");
		BuildModeTilt = Config.Bind("View", "BuildModeTilt", 1f, "Build mode (furniture / decorating): how much the view tilts with the game's camera. 1 = exactly like the game (looking down at the grid), 0.5 = half, 0 = level.");
		FrameBindings = Config.Bind("OpenXR", "FrameBindings", true, "Add the Steam Frame controller layout (d-pad, bumpers, View, Menu, X/Y on the right controller) and extra button actions to the OpenXR session. The extra actions can also be rebound in SteamVR's controller binding screen for the game. Restart the game after changing.");
		FrameLayout = Config.Bind("OpenXR", "FrameLayout", true, "Detected automatically: with Steam Frame controllers the d-pad, bumpers, Menu and View come from the Frame's real buttons (1:1 like a gamepad) and the grips are left for VR interaction (no LB/RB, no grip shortcuts). With Quest/Index controllers the original controls in [Controls] are used unchanged. false = always use the original controls.");
		FrameSwapXBFirstPerson = Config.Bind("OpenXR", "FrameSwapXBFirstPerson", false, "Steam Frame controllers: swap X and B in first person (like [Controls] SwapXBFirstPerson, which is for Quest-style controllers). Off by default because X and B sit in their normal gamepad places on the Frame.");
		SteamPadMode = Config.Bind("SteamPad", "Mode", "Auto", "Extra buttons from Steam Input (Steam Frame: d-pad, bumpers, View, Menu, X/Y on the right controller), read as an XInput gamepad. Auto = use them unless the game already reads that gamepad itself. Always = always add them. Off = only the VR (OpenXR) buttons. Not used while the ViGEm virtual pad is on.");
		SteamPadButtons = Config.Bind("SteamPad", "Buttons", "DpadUp,DpadDown,DpadLeft,DpadRight,LeftShoulder,RightShoulder,Start,Select,ButtonWest,ButtonNorth", "Gamepad buttons taken from the Steam pad (the rest come from the VR controllers with the mod's own handling). Names: DpadUp DpadDown DpadLeft DpadRight ButtonNorth(Y) ButtonEast(B) ButtonSouth(A) ButtonWest(X) LeftStickButton RightStickButton LeftShoulder RightShoulder Start(Menu) Select(View) LeftTrigger RightTrigger.");
		SteamPadSticks = Config.Bind("SteamPad", "Sticks", false, "Also take the thumbsticks from the Steam pad (normally they come from the VR controllers, which keeps hand-relative walking and turning).");
		LooseToolReach = Config.Bind("Hands", "LooseToolReach", 1.2f, "Tools that are not on the hand bone (the fishing rod is on its own bone) follow your hand when the game's animation has them within this distance of the hand (metres, measured at the tool's grip). 0 = off.");
		CharacterHands = Config.Bind("Hands", "CharacterHands", defaultValue: false, "First person: your character's own hands (animated by the game: open, gripping tools) follow the controllers instead of the VR hand models; held tools sit where the game puts them in the hand.");
		ToolsHand = Config.Bind("Hands", "ToolsHand", "Right", new ConfigDescription("CharacterHands: which of your hands holds tools. The game holds them in the character's left hand: Left = each hand on its own controller; Right = the hands swap controllers and are drawn mirrored.", new AcceptableValueList<string>("Left", "Right")));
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
		BuildModeGamepad = Config.Bind("Controls", "BuildModeGamepad", defaultValue: true, "Build mode: the VR controllers are a plain gamepad (left stick moves the cursor smoothly, right stick turns / tilts / zooms the camera) instead of the menu controls.");
		EyeFromHeadBone = Config.Bind("View", "EyeFromHeadBone", defaultValue: true, "First person: eye height follows the character's head (crouching etc.). false = fixed EyeHeight.");
		EyeHeight = Config.Bind("View", "EyeHeight", 0.8f, "First person: eye height above the character's feet when the head is not used (metres).");
		BodyFacesHead = Config.Bind("View", "BodyFacesHead", defaultValue: true, "First person: the character faces where your headset faces, also when walking sideways or backwards. Off = it turns to the walking direction, as in the game.");
		HideBodyInFirstPerson = Config.Bind("View", "HideBodyInFirstPerson", defaultValue: true, "First person: hide the character's body (so you don't look out of its head).");
		DisabledRenderFeatures = Config.Bind("Camera", "DisabledRenderFeatures", "DepthOfField,MotionBlur,AmbientOcclusion", "Game render effects switched off in VR (post-processing effect names like DepthOfField, MotionBlur, Bloom, Vignette, Grain, ChromaticAberration, AmbientOcclusion, ColorGrading, and Fog; comma separated). The log lists the effects the game uses.");
		WorldScale = Config.Bind("Camera", "WorldScale", 1f, "Scales your real movement / eye distance. >1 = you feel bigger (the world looks like a model / diorama), <1 = smaller.");
		EyeHeightOffset = Config.Bind("Camera", "FirstPersonEyeOffset", 0f, "First person: metres added to the eye height (up +, down -).");
		AnchorSmoothing = Config.Bind("Camera", "AnchorSmoothing", 0f, "Smooths out bumps of the view position (e.g. 15). 0 = off.");
		NearClip = Config.Bind("Camera", "NearClip", 0.03f, "Near clip plane of the VR eyes (metres).");
		MinFarClip = Config.Bind("Camera", "MinFarClip", 300f, "Minimum draw distance for the VR eyes.");
		FlatCameraMode = Config.Bind("Camera", "FlatCameraMode", "Full", new ConfigDescription("The game's own (flat) camera, which the headset does not need (the desktop window shows the headset's view either way): Off = draws nothing (fastest), Lite = draws only water / effects (cheap), Full = draws the whole scene again (slowest, nothing to see for it).", new AcceptableValueList<string>("Off", "Lite", "Full")));
		MoveAudioListenerToHead = Config.Bind("Camera", "MoveAudioListenerToHead", defaultValue: false, "Hear the game from your headset position (false = from the game's own listener).");
		PostProcessing = Config.Bind("Camera", "PostProcessing", defaultValue: true, "Render the game's post-processing (colour grading, bloom...) in the headset.");
		AntiAliasing = Config.Bind("Camera", "AntiAliasing", "MSAA4", new ConfigDescription("Smooths jagged edges in the headset. MSAA2 / MSAA4 / MSAA8 = hardware multisampling (steady edges, best in VR; costs GPU, more samples cost more); FXAA / SMAA = an edge-blur pass (cheap, slightly soft, needs PostProcessing and the game's post-processing on); TAA = temporal anti-aliasing, built up over several frames (also smooths leaves and other fine detail MSAA can't; can smear a little on fast movement; needs post-processing on); DLAA = NVIDIA DLSS at full resolution (NVIDIA RTX graphics cards only): temporal like TAA but sharper, also smooths leaves; costs more GPU than TAA; DLSS Quality / Balanced / Performance = the eyes drawn at 67 / 58 / 50 % size per side and brought up to full size by DLSS (faster, a little softer the lower you go; same DlssPreset); Auto = whatever the game's graphics preset uses (its TAA becomes SMAA); None = off.", new AcceptableValueList<string>("Auto", "None", "FXAA", "SMAA", "MSAA2", "MSAA4", "MSAA8", "TAA", "DLAA", "DLSS Quality", "DLSS Balanced", "DLSS Performance")));
		AntiAliasing.SettingChanged += AntiAliasingChanged;
		UiAntiAliasing = Config.Bind("Camera", "UiAntiAliasing", "Auto", new ConfigDescription("The VR UI (the UI screen, world icons, hand HUD) and the world's anti-aliasing. Separate = the UI is drawn on its own and laid over the world after its anti-aliasing, so it stays sharp (TAA / DLAA would smear it as you move your head, FXAA / SMAA blur its text); it needs no anti-aliasing of its own (the screen is a filtered texture, the text is smooth at any size), but it is then always drawn on top, so world icons show through walls; costs a little GPU and memory. SameAsWorld = the UI goes through the world's anti-aliasing, as before. Auto = Separate when the world uses FXAA, SMAA, TAA or DLAA, otherwise SameAsWorld.", new AcceptableValueList<string>("Auto", "Separate", "SameAsWorld")));
		DlssPreset = Config.Bind("Camera", "DlssPreset", "Default", new ConfigDescription("DLAA and the DLSS modes: which DLSS model. Default = DLSS's own choice (K, the transformer model); J = like K, a little less ghosting, a little more flicker; L / M = the lighter models DLSS uses for its faster modes; F = the older CNN model (sharper but more shimmer and ghosting; NVIDIA marks it deprecated, a newer nvngx_dlss.dll may ignore it and use the default).", new AcceptableValueList<string>("Default", "F", "J", "K", "L", "M")));
		DlssSigns = Config.Bind("Camera", "DlssSigns", "1,1,-1,-1", "DLAA, for testing: multipliers for the jitter (x, y) and the motion vectors (x, y) handed to DLSS. A wrong jitter sign shows as a blurry or wobbling picture, a wrong motion sign as smearing when you turn your head.");
		AimWithHand = Config.Bind("Aiming", "AimWithHand", defaultValue: false, "First person view: the character aims where your right controller points (sent to the game as its right stick).");
		AimStickWhen = Config.Bind("Aiming", "AimStickWhen", "Always", new ConfigDescription("First person: when the pointing direction goes to the game. Aiming = while LT (aim) or the right trigger is held, Always = all the time.", new AcceptableValueList<string>("Aiming", "Always")));
		AimRotationOffset = Config.Bind("Aiming", "AimRotationOffset", "70,0,0", "Euler offset from the raw controller pose to the pointing direction (x = tilt up/down).");
		LaserSight = Config.Bind("Aiming", "LaserSight", "Off", new ConfigDescription("First person: when to draw a laser from your right hand.", new AcceptableValueList<string>("Always", "Aiming", "Off")));
		LaserButton = Config.Bind("Aiming", "LaserButton", "MainGrip", "VR control(s) that show the laser when LaserSight = Aiming. Default: right grip (= aim).");
		WeaponInHand = Config.Bind("Hands", "HeldItemInHand", defaultValue: true, "First person: the character's right hand - and the tool / item it holds - follows your right controller.");
		WeaponPositionOffset = Config.Bind("Hands", "HeldItemPosition", "0,-0.1,0.02", "Where the character's hand sits on your controller (metres: x right, y up, z forward).");
		WeaponRotationOffset = Config.Bind("Hands", "HeldItemRotation", "-15,150,-15", "How the character's hand is turned on your controller (degrees x,y,z). Change in the VR settings menu.");
		PointerInteract = Config.Bind("Controls", "PointerInteract", defaultValue: true, "Right grip + A switches the pointer on / off. While on, a beam comes from the right controller and A interacts with what it points at (the character walks there and does it); pointing at the ground walks there.");
		RewardsInHand = Config.Bind("Hands", "RewardsInHand", defaultValue: true, "First person: what the character holds up to show (a caught fish, rewards, recipe books, food) floats above your free controller (the one not holding a tool, e.g. the fishing rod).");
		RewardHeight = Config.Bind("Hands", "RewardHeight", 0.15f, "How high above the right controller those float (metres).");
		RewardFollowHand = Config.Bind("Hands", "RewardFollowHand", defaultValue: true, "The caught fish / reward turns with your right controller (twist your hand to look at it from every side).");
		RewardRotation = Config.Bind("Hands", "RewardRotation", "0,0,0", "Extra turn of the fish / reward in your hand (degrees x,y,z).");
		RewardScale = Config.Bind("Hands", "RewardScale", 0.5f, "Size of a caught fish / reward shown above the right controller (1 = the game's size).");
		ItemAnimDetach = Config.Bind("Hands", "ItemAnimDetach", defaultValue: true, "While the character uses the item (watering, digging, mining...) it leaves your controller and plays the game's animation, then comes back to your hand.");
		HeldItemOffsets = Config.Bind("Hands", "HeldItemOffsets", "acc_wateringcan=0,0.08,0.04,-30,180,120;acc_gardeningShovel=-0.02,-0.36,-0.1,-90,120,-15;acc_pickaxe=-0.14,-0.08,-0.1,30,-165,15;acc_phone=-0.04,-0.1,0.04,0,165,-60", "Each held item's own placement (set in the VR settings menu while holding it): name=px,py,pz,rx,ry,rz;...");
		ToolCloudScale = Config.Bind("UI", "ToolCloudScale2", 0.6f, "Size of the purple tool cloud inside the tool wheel.");
		SwapXBFirstPerson = Config.Bind("Controls", "SwapXBFirstPerson", defaultValue: true, "First person: X and B swap places (B = use tool, X = the B actions). Menus are not affected.");
		MatchEyeShadows = Config.Bind("Camera", "MatchEyeShadows", defaultValue: true, "Shadows the same in both eyes: the right eye uses the left eye's shadow maps each frame (also a sharper shadow map and steadier fitting).");
		MatchEyeEffects = Config.Bind("Camera", "MatchEyeEffects", defaultValue: true, "The game's grass, sky, fog and water light patterns look the same in both eyes: both eyes cull with one view and share one grass mask, and the sky / fog / caustics shaders get each eye's off-centre view right.");
		GrassDistance = Config.Bind("Camera", "GrassDistance", 1.5f, "How far the game's grass is drawn, times the game's own distance: further pushes the grass popping in / out at its edge away from you.");
		SkyNoise = Config.Bind("Camera", "SkyNoise", defaultValue: true, "The weather pass's noise on the sky / fog (off: a smooth sky / fog, in case its patches look different in each eye).");
		DetailDistance = Config.Bind("Camera", "DetailDistance", 2f, "Models keep their detailed version this many times further than the game's own setting (Unity LOD bias). Each eye picks the model on its own, so a model (and the grass it cuts out of the ground, like roads and placed objects) can switch at a different moment in each eye: further away, you don't see it. 1 = the game's.");
		RightStickInGameplay = Config.Bind("Aiming", "RightStickInGameplay", defaultValue: false, "First person: send the right stick to the game as its right stick (instead of hand aiming + turning). Normal view always does this.");
		MenuStickSteps = Config.Bind("Input", "MenuStickSteps", defaultValue: true, "Menus: the left stick moves one item at a time (then repeats slowly while held) instead of racing through lists.");
		MenuRepeatDelay = Config.Bind("Input", "MenuRepeatDelay", 0.45f, "Menus: seconds before a held stick starts repeating.");
		MenuRepeatRate = Config.Bind("Input", "MenuRepeatRate", 0.18f, "Menus: seconds between repeats while the stick is held.");
		HandHud = Config.Bind("UI", "HandHud", defaultValue: true, "Health, stamina and objective float by your left hand, the weapon / ammo / quick slot icons to the right of your weapon (instead of on the VR screen).");
		HandWheels = Config.Bind("UI", "HandWheels", defaultValue: true, "The tool wheel (and the equipped-tool cloud) float by the right hand, the emote wheel by the left hand.");
		HandWheelScale = Config.Bind("UI", "HandWheelScale", 0.00015f, "Size of the tool / emote wheels (metres per HUD pixel).");
		HandWheelSize = Config.Bind("UI", "HandWheelSize", 0.35f, "Width of the tool / emote wheel by the hand (metres).");
		HandWheelOffset = Config.Bind("UI", "HandWheelOffset", "0,0.15,0.05", "Where the wheels sit from the controller (metres: y up, z towards you).");
		HandHudRightOffset = Config.Bind("UI", "HandHudRightOffset", "0,0.07,0", "Where the right-hand icons (emote / tool / backpack, tool action) sit from the right controller (metres: x right, y up, z forward).");
		HandHudRightScale = Config.Bind("UI", "HandHudRightScale", 1f, "Size of the right-hand icons (x the left-hand HUD size).");
		HandHudScale = Config.Bind("UI", "HandHudScale", 0.0003f, "Size of the hand HUD (metres per HUD pixel).");
		HandHudLeftOffset = Config.Bind("UI", "HandHudLeftOffset", "0,0.07,0", "Where the left-hand HUD sits from the left controller (metres: x right, y up, z forward).");
		WorldPrompts = Config.Bind("UI", "WorldPrompts", defaultValue: true, "The game's floating prompts (interact button, progress circle, locked, speech bubbles) hang in the world at what they belong to, instead of on the flat screen.");
		ScreenOnlyPrompts = Config.Bind("UI", "ScreenOnlyPrompts", "ItemSelector,GardeningTaskInfo,ItemAmount,HudLimit,AddressablesHud,FishingReel,StallShelf,HourglassMaterialization", "Game pop-ups (by type name, comma separated) that stay on the VR screen instead of floating in the world: item pickers (seeds...), item gained / given pop-ups.");
		PickerDistance = Config.Bind("UI", "PickerDistance", 0.7f, "Seed / item picker screen: distance in front of you (metres).");
		PickerHeight = Config.Bind("UI", "PickerHeight", -0.25f, "Seed / item picker screen: height from your eyes (metres).");
		PickerSize = Config.Bind("UI", "PickerWidth", 1f, "Seed / item picker screen: width (metres).");
		WorldPromptItemHeight = Config.Bind("UI", "WorldPromptItemHeight", 0.6f, "Prompts over objects (not people) float this much higher (metres).");
		WorldPromptSize = Config.Bind("UI", "WorldPromptSize", 0.0008f, "Size of those prompts (grows with distance, so they always look the same size).");
		WorldPromptHeight = Config.Bind("UI", "WorldPromptHeight", 0.3f, "Raise the prompts above the top of their target (metres).");
		XboxButtonIcons = Config.Bind("UI", "XboxButtonIcons", defaultValue: true, "The game's button prompts show Xbox pictures (with no real gamepad plugged in it shows keyboard keys).");
		VirtualGamepad = Config.Bind("Input", "VirtualGamepad", defaultValue: false, "Plug in a virtual Xbox 360 pad driven by the VR controllers (needs the free ViGEmBus driver). The game then treats them exactly like a real pad. Restart the game after changing.");
		ForceGamepadMode = Config.Bind("Input", "ForceGamepadMode", defaultValue: true, "Keep the game in gamepad mode (aiming with the stick, not the mouse cursor).");
		UIFollowMode = Config.Bind("UI", "FollowMode", "Lazy", new ConfigDescription("Where the HUD / menu screen lives.", new AcceptableValueList<string>("Lazy", "Head", "GunHand", "OffHand")));
		UIDistance = Config.Bind("UI", "Distance", 1.6f, "Screen distance (metres).");
		UIWidth = Config.Bind("UI", "Width", 1.6f, "Screen width (metres).");
		UIHeightOffset = Config.Bind("UI", "HeightOffset", -0.1f, "Screen height relative to your eyes.");
		UIFollowAngle = Config.Bind("UI", "FollowAngle", 40f, "Lazy mode: re-centre after looking this far away (degrees).");
		UIHandWidth = Config.Bind("UI", "HandWidth", 0.45f, "Screen width when held on a controller.");
		UIHandOffset = Config.Bind("UI", "HandOffset", "0,0.15,0.05", "Screen position relative to the controller when held.");
		UIResolutionX = Config.Bind("UI", "ResolutionX", 1920, "UI render width (restart).");
		UIResolutionY = Config.Bind("UI", "ResolutionY", 1080, "UI render height (restart). Used only when MatchGameResolution is off.");
		UIMatchGameResolution = Config.Bind("UI", "MatchGameResolution", defaultValue: true, "Draw the VR screen at the game window's resolution. The game places parts of its menus by the window size, so a different size cuts menus off or moves them off centre. For sharper text, set the game's own resolution higher (e.g. 1920x1080). false = use ResolutionX / ResolutionY.");
		MenuTheater = Config.Bind("UI", "MenuTheater", defaultValue: true, "Title screen, intros and loading before the game world: you stand in a quiet room in front of a big fixed screen.");
		TheaterScreenDistance = Config.Bind("UI", "TheaterScreenDistance", 3f, "Title screen room: distance to the big screen (metres).");
		TheaterScreenWidth = Config.Bind("UI", "TheaterScreenWidth", 3.6f, "Title screen room: width of the big screen (metres).");
		MenusInFirstPerson = Config.Bind("UI", "MenusInFirstPerson", defaultValue: true, "First person view: stay in first person while a menu (map, quest log, settings, inventory...) is open. Scenes where the game moves its own camera to show something (build mode, wardrobe, conversations) still use the game's camera.");
		HudOnScreen = Config.Bind("UI", "HudOnScreen", defaultValue: true, "Show the game's HUD and menus on the floating VR screen.");
		NoDepthOfField = Config.Bind("Camera", "NoDepthOfField", defaultValue: true, "Switch off the game's depth-of-field blur (and motion blur) - blurry backgrounds feel wrong in VR.");
		NoFog = Config.Bind("Camera", "NoFog", defaultValue: true, "Switch off the scene fog / distance haze.");
		UIPlainRender = Config.Bind("UI", "UIPlainRender", defaultValue: true, "Skip the game's picture effects (painterly / film look, weather) when drawing the VR screen, so it stays see-through.");
		HandModel = Config.Bind("Hands", "HandModel", "Custom", new ConfigDescription("VR hands: Hand = built-in hand, Custom = your own .obj mesh (CustomHandFile), Box = small blocks, None = invisible. The right hand hides while it holds the weapon (first person).", new AcceptableValueList<string>("Hand", "Custom", "Box", "None")));
		CustomHandFile = Config.Bind("Hands", "CustomHandFile", "hand_left.obj", "Custom = a LEFT hand .obj file in BepInEx\\plugins\\DDVVR (the right hand is its mirror image).");
		CustomHandObject = Config.Bind("Hands", "CustomHandObject", "", "If the .obj holds more than one hand: empty = the first one, 2 = the second..., or part of its name. All = everything.");
		CustomHandTexture = Config.Bind("Hands", "CustomHandTexture", "", "Optional .png texture for the custom hand (same folder).");
		CustomHandSize = Config.Bind("Hands", "CustomHandSize", 0.19f, "Custom hand: its length in metres - the mesh is centred on the controller, turned fingers-forward and sized to this (files are often in centimetres). 0 = use the file as it is.");
		HandShader = Config.Bind("Hands", "HandShader", "Game", new ConfigDescription("How the VR hands are drawn: Game = with your character's own skin material (always drawn by the game), Lit = standard lit shader, Unlit = flat colour.", new AcceptableValueList<string>("Game", "Lit", "Unlit")));
		SwapHandShape = Config.Bind("Hands", "SwapHandShape", defaultValue: true, "The left hand looks like a right hand and the other way round? Set true.");
		FlipHandFaces = Config.Bind("Hands", "FlipHandFaces", defaultValue: false, "Custom hand looks hollow / inside-out: set true.");
		HandDoubleSided = Config.Bind("Hands", "HandDoubleSided", defaultValue: true, "Draw both sides of the hand surfaces.");
		HandColor = Config.Bind("Hands", "HandColor", "0.86,0.67,0.55", "Hand colour r,g,b (0-1).");
		LeftHandPosition = Config.Bind("Hands", "LeftHandPosition", "0,0,0", "Moves the left hand (metres: x right, y up, z forward).");
		LeftHandRotation = Config.Bind("Hands", "LeftHandRotation", "0,0,0", "Turns the left hand (degrees x,y,z).");
		LeftHandScale = Config.Bind("Hands", "LeftHandScale", 1f, "Size of the left hand.");
		MirrorRightFromLeft = Config.Bind("Hands", "MirrorRightFromLeft", defaultValue: true, "true = the right hand uses the left hand's settings mirrored.");
		RightHandPosition = Config.Bind("Hands", "RightHandPosition", "0,0,0", "Moves the right hand (only when MirrorRightFromLeft = false).");
		RightHandRotation = Config.Bind("Hands", "RightHandRotation", "0,0,0", "Turns the right hand (only when MirrorRightFromLeft = false).");
		RightHandScale = Config.Bind("Hands", "RightHandScale", 1f, "Size of the right hand (only when MirrorRightFromLeft = false).");
		StickDeadzone = Config.Bind("Input", "StickDeadzone", 0.15f, "Thumbstick dead zone.");
		helpText = " VR controls: MainTrigger, MainGrip, MainPrimary (A), MainSecondary (B), MainStickClick, MainStickUp/Down/Left/Right, and the same with Off (other hand: X / Y). Add :tap or :hold (e.g. MainPrimary:hold). A+B = both pressed together. Comma separated = any of them. Empty = unused.";
		BindPad(PadControl.ButtonSouth, "MainPrimary", "Gamepad A. Default: A.");
		BindPad(PadControl.ButtonEast, "MainSecondary", "Gamepad B. Default: B.");
		BindPad(PadControl.ButtonWest, "OffPrimary", "Gamepad X. Default: X.");
		BindPad(PadControl.ButtonNorth, "OffSecondary", "Gamepad Y. Default: Y.");
		BindPad(PadControl.LeftShoulder, "OffGrip", "Gamepad LB. Default: left grip.");
		BindPad(PadControl.RightShoulder, "MainGrip", "Gamepad RB. Default: right grip.");
		BindPad(PadControl.LeftTrigger, "OffTrigger", "Gamepad LT. Default: left trigger.");
		BindPad(PadControl.RightTrigger, "MainTrigger", "Gamepad RT. Default: right trigger.");
		BindPad(PadControl.LeftStickButton, "OffStickClick", "Gamepad L3. Default: left stick click.");
		BindPad(PadControl.RightStickButton, "MainStickClick", "Gamepad R3. Default: right stick click.");
		BindPad(PadControl.Start, "OffGrip+OffSecondary", "Gamepad Start / Menu (pause). Default: hold the left grip + press Y.");
		BindPad(PadControl.Select, "OffGrip+OffPrimary", "Gamepad Back / View (hub: inventory, map...). Default: hold the left grip + press X.");
		BindPad(PadControl.DpadUp, "OffGrip+MainStickUp", "D-pad up. Default: hold the left grip + right stick up (in menus: right stick up).");
		BindPad(PadControl.DpadDown, "OffGrip+MainStickDown", "D-pad down. Default: hold the left grip + right stick down.");
		BindPad(PadControl.DpadLeft, "OffGrip+MainStickLeft", "D-pad left. Default: hold the left grip + right stick left.");
		BindPad(PadControl.DpadRight, "OffGrip+MainStickRight", "D-pad right. Default: hold the left grip + right stick right.");
		ActionOverrides = Config.Bind("Input", "ActionOverrides", "", "Normally each game action (Rewired) gets the gamepad button the game itself uses for it. Override here: Action=Button pairs, ';' separated, e.g. 'Dodge=B;Reload=X'. Buttons: A B X Y LB RB LT RT L3 R3 Start Back DpadUp DpadDown DpadLeft DpadRight LeftStickX LeftStickY RightStickX RightStickY (axes: add - to invert). The log lists all actions.");
		RewiredPlayer = Config.Bind("Input", "GamePlayer", 0, "Which game player (Rewired player id) the VR controllers drive. 0 = player 1.");
	}

	private void BindPad(PadControl c, string def, string desc)
	{
		PadMap[c] = Config.Bind("Controls", c.ToString(), def, desc + helpText);
	}

	internal static uint StickMappedButtons()
	{
		uint num = 0u;
		foreach (KeyValuePair<PadControl, ConfigEntry<string>> item in PadMap)
		{
			if (item.Value.Value != null && item.Value.Value.Contains("MainStick") && !item.Value.Value.Contains("MainStickClick"))
			{
				num |= (uint)(1 << (int)item.Key);
			}
		}
		return num;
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
		Game.CopyToEyes(full: true);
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
				VRInput.LoadMapping();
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
