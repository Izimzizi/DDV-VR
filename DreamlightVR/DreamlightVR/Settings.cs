using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using BepInEx.Configuration;
using UnityEngine;

namespace DreamlightVR;

// The mod's settings (BepInEx/config/dreamlightvr.cfg). Section and key names and the defaults are what players'
// config files already hold: never rename a key or change a default without a migration. Field names are what
// the rest of the mod reads; where one differs from its key, the key is noted next to it.
public partial class Plugin
{
	// [General]
	internal static ConfigEntry<bool> MirrorToDesktop, SnapTurn, SkipIntros, VerboseLogging, Haptics;
	internal static ConfigEntry<float> SnapTurnAngle, SmoothTurnSpeed;
	internal static ConfigEntry<float> WeightPickaxe, WeightShovel, WeightCan, WeightRod, ReelAngle;
	internal static ConfigEntry<string> FloatPoses;
	internal static ConfigEntry<string> MoveDirection;

	// [Camera]: what the eyes draw and how
	internal static ConfigEntry<string> SmartCull, DisabledRenderFeatures, AntiAliasing, UiAntiAliasing /* UiAntiAliasing2 */, DlssPreset, DlssSigns;
	internal static ConfigEntry<bool> OcclusionCulling, ExtraLights, UnityFrameLimiter;
	internal static ConfigEntry<bool> MatchEyeShadows, MatchEyeEffects, SkyNoise, NoDepthOfField, NoFog;
	internal static ConfigEntry<float> SmartCullSize, CullDistance, MaxShadowCascades, AnchorSmoothing;
	internal static ConfigEntry<float> GrassDistance, DetailDistance;

	// [Diagnostics]
	internal static ConfigEntry<bool> PerfLog, ToolDiag, ToolGripDiag;

	// [Gestures]
	internal static ConfigEntry<bool> GesturesOn /* Enabled */;

	// [View], [Diorama], [Comfort]
	internal static ConfigEntry<string> ViewMode, BodyShown, BodyCalibration, TurnVignette /* [Comfort] Vignette */;
	internal static ConfigEntry<float> YourEyeHeight;
	internal static ConfigEntry<bool> Seated, MatchCharacterSize, BodyFacesHead, RoomScale;
	internal static ConfigEntry<float> DioramaScale /* Scale */, DioramaTableTop /* TableTop */, DioramaTableDistance /* TableDistance */;

	// [OpenXR], [SteamPad], [Audio]
	internal static ConfigEntry<bool> FrameBindings, HearFromHead;
	internal static ConfigEntry<string> SteamPadMode /* Mode */, SteamPadButtons /* ExtraButtons */;

	// [Hands]: hands, tools and what the character holds
	internal static ConfigEntry<bool> FingerTouch, GrabTools, FloatTools, ToolWeight, PhysicalSwing, AimWithTool, PhysicalPour, PhysicalCast, TwoHandedReel;
	internal static ConfigEntry<bool> RodInHand, RewardsInHand, RewardFollowsHand, ItemAnimDetach;
	internal static ConfigEntry<float> LooseToolReach, SwingSpeed, CastSpeed, YankSpeed, ReelCrankDegrees, RewardHeight, RewardScale;
	internal static ConfigEntry<string> ToolsHand, ToolHeadEnds, HandOffsets, RewardRotation, HeldItemOffsets;
	internal static ConfigEntry<string> WeaponPositionOffset /* HeldItemPosition */, WeaponRotationOffset /* HeldItemRotation */;

	// [Aiming], [Input]
	internal static ConfigEntry<bool> AimWithHand, RightStickInGameplay, MenuStickSteps;
	internal static ConfigEntry<string> AimStickWhen, AimRotationOffset;
	internal static ConfigEntry<float> MenuRepeatDelay, MenuRepeatRate, StickDeadzone;

	// [UI]: screens, panels, prompts, the tool ring and the backpack
	internal static ConfigEntry<bool> Backpack;
	internal static ConfigEntry<float> BackpackItemSize, BackpackFloatDistance, BackpackTakeAllHold, BackpackThrowSpeed, BackpackUseHold, BackpackEatHold;
	internal static ConfigEntry<float> BackpackCompanionX, BackpackCompanionY, BackpackCompanionZ, BackpackCompanionTurn, BackpackCompanionTilt, BackpackCardOpacity, BackpackSplitPull, BackpackCloudRadius /* BackpackCloudRadius2 */, BackpackCloudBand /* BackpackCloudBand2 */, BackpackCloudPuff /* BackpackCloudPuff2 */, BackpackCloudCount /* BackpackCloudCount2 */, BackpackCloudSpeed /* BackpackCloudSpeed2 */, BackpackCloudLife, BackpackCloudEvery;
	internal static ConfigEntry<string> BackpackHold, BackpackHoldTurn, BackpackItemsPlace /* BackpackItemsPlace2 */, BackpackItemCard, BackpackCardStyle, BackpackCompanionPlace, BackpackFlyBack, BackpackHoverMotion, BackpackMarkerPlace, BackpackSlotLook /* BackpackSlotLook2 */, BackpackLayout /* BackpackLayout2 */;
	internal static ConfigEntry<float> BackpackSlotsPerPage /* BackpackSlotsPerPage4 */, BackpackSlotsPerRow /* BackpackSlotsPerRow3 */, BackpackPanelGap;
	internal static ConfigEntry<bool> ToolRing, WorldPrompts, VRButtonPictures, TouchMenus, MenuTheater;
	internal static ConfigEntry<bool> MenusInFirstPerson, HudOnScreen;
	internal static ConfigEntry<float> ToolCloudScale /* ToolCloudScale2 */, ToolRingRadius, ToolRingModelSize;
	internal static ConfigEntry<float> WorldPromptSize, WorldPromptHeight, PromptNear, PromptLookAngle;
	internal static ConfigEntry<float> UIDistance /* Distance */, UIWidth /* Width */, UIHeightOffset /* HeightOffset */, UIFollowAngle /* FollowAngle */;
	internal static ConfigEntry<float> PanelDistance, PanelHeight, PanelWidth, BubbleHeight, BubbleScale;
	internal static ConfigEntry<float> TheaterScreenDistance, TheaterScreenWidth;
	internal static ConfigEntry<string> ScreenOnlyPrompts, FingerTip;

	/// <summary>Binds the entries of one section of the config file.</summary>
	private readonly struct Section
	{
		private readonly ConfigFile file;

		private readonly string name;

		internal Section(ConfigFile file, string name)
		{
			this.file = file;
			this.name = name;
		}

		internal ConfigEntry<bool> Flag(string key, bool def, string about) => file.Bind(name, key, def, about);

		internal ConfigEntry<float> Number(string key, float def, string about) => file.Bind(name, key, def, about);

		internal ConfigEntry<string> Text(string key, string def, string about) => file.Bind(name, key, def, about);

		/// <summary>A string entry that only takes one of the given values (the menu cycles through them).</summary>
		internal ConfigEntry<string> Choice(string key, string def, string about, params string[] values) =>
			file.Bind(name, key, def, new ConfigDescription(about, new AcceptableValueList<string>(values)));

		/// <summary>The key's line is in this section of the file (bound or not).</summary>
		internal bool Has(string key) => Raw(key) != null;

		/// <summary>The value written for the key in this section of the file, bound or not (a key no longer bound
		/// is kept there by BepInEx): for taking an old key over. Null if it isn't there.</summary>
		internal string Raw(string key)
		{
			try
			{
				string path = file.ConfigFilePath;
				if (!File.Exists(path))
				{
					return null;
				}
				bool inSection = false;
				foreach (string line in File.ReadAllLines(path))
				{
					string t = line.Trim();
					if (t.StartsWith("["))
					{
						inSection = t == "[" + name + "]";
						continue;
					}
					int eq = t.IndexOf('=');
					if (inSection && eq > 0 && !t.StartsWith("#") && t.Substring(0, eq).Trim() == key)
					{
						return t.Substring(eq + 1).Trim();
					}
				}
			}
			catch (IOException)
			{
			}
			return null;
		}
	}

	private void BindSettings()
	{
		Section general = new Section(Config, "General");
		MirrorToDesktop = general.Flag("MirrorToDesktop", true, "The desktop window shows what the left eye sees.");
		SnapTurn = general.Flag("SnapTurn", false,
			"First person: the right stick turns in steps (off = it turns smoothly). Applies with AimWithHand on and RightStickInGameplay off.");
		SnapTurnAngle = general.Number("SnapTurnAngle", 30f, "Snap turn: degrees per step.");
		SmoothTurnSpeed = general.Number("SmoothTurnSpeed", 120f, "Smooth turn: degrees per second.");
		MoveDirection = general.Choice("MovementDirection", "Head",
			"First person: what 'forward' on the move stick follows. Head = where you look, OffHand = where the left controller points, Aim = where the right controller points.",
			"Head", "OffHand", "Aim");
		SkipIntros = general.Flag("SkipIntros", false, "Go straight past the startup logos, notices and the intro video to the main menu.");
		VerboseLogging = general.Flag("VerboseLogging", false, "Write extra diagnostic lines to the log.");
		Haptics = general.Flag("Haptics", true, "The controllers vibrate.");

		Section camera = new Section(Config, "Camera");
		SmartCull = camera.Choice("SmartCull", "Auto",
			"Skip drawing small far objects by how large they look from your head; buildings, the ground and trees are always drawn. Off; Fixed = skip what looks smaller than SmartCullSize; Auto = skip only what keeps the headset at its frame rate, never more than Fixed would.",
			"Off", "Fixed", "Auto");
		OcclusionCulling = camera.Flag("OcclusionCulling", true,
			"Each eye skips what is hidden behind other objects, using the game's occlusion data. Turn off only to measure what it saves.");
		SmartCullSize = camera.Number("SmartCullSize", 1f,
			"Smart cull: hide objects more than 25 m away that look smaller than this (degrees); Auto stays at or under it. At 1, a 1 m object goes past roughly 57 m.");
		CullDistance = camera.Number("CullDistance", 0f,
			"The eyes draw nothing beyond this distance (metres) on the layers the game's Ultra Low preset cuts at 75 m. 0 = no limit, like the game's preset.");
		ExtraLights = camera.Flag("ExtraLights", true, "Lights other than the sun, such as lamps. Off = the sun alone lights the world, which is cheaper per eye.");
		MaxShadowCascades = camera.Number("MaxShadowCascades", 0f,
			"Upper limit on sun shadow cascades, each drawn once per eye. 0 = what the game's preset uses (4 on Ultra High, 2 on Medium). The shadow distance stays; far shadows get coarser.");
		UnityFrameLimiter = camera.Flag("UnityFrameLimiter", true,
			"Unity caps the frame rate at the headset's refresh rate. Off = only the VR runtime paces frames; try it if the view judders.");
		DisabledRenderFeatures = camera.Text("DisabledRenderFeatures", "DepthOfField,MotionBlur,AmbientOcclusion",
			"Comma-separated game render effects turned off in the headset: post-processing effects such as DepthOfField, MotionBlur, Bloom, Vignette, Grain, ChromaticAberration, AmbientOcclusion, ColorGrading, plus Fog. The log names the effects the game has.");
		AnchorSmoothing = camera.Number("AnchorSmoothing", 0f, "Evens out jolts in the view position (try 15). 0 = off.");
		AntiAliasing = camera.Choice("AntiAliasing", "MSAA4",
			"How the headset smooths jagged edges. MSAA2 / MSAA4 / MSAA8: hardware multisampling, stable edges and the usual VR choice; more samples cost more GPU. "
			+ "FXAA / SMAA: a cheap edge-blur pass, a little soft; needs the game's post-processing on. "
			+ "TAA: temporal, gathered over several frames; also smooths foliage and fine detail that MSAA misses, may smear slightly in fast motion; needs the game's post-processing on. "
			+ "DLAA: NVIDIA DLSS at native resolution (RTX cards only); temporal like TAA but sharper, smooths foliage too, costs more than TAA. "
			+ "DLSS Quality / Balanced / Performance: each eye rendered at 67 / 58 / 50 % per side and upscaled by DLSS; faster, softer at the lower settings; uses DlssPreset too. "
			+ "Auto: what the game's graphics preset picks (its TAA turns into SMAA). None: no smoothing.",
			"Auto", "None", "FXAA", "SMAA", "MSAA2", "MSAA4", "MSAA8", "TAA", "DLAA", "DLSS Quality", "DLSS Balanced", "DLSS Performance");
		AntiAliasing.SettingChanged += AntiAliasingChanged;
		UiAntiAliasing = camera.Choice("UiAntiAliasing2", "Off",
			"Whether the VR UI (the backpack, the tool wheel, the UI screen, icons in the world, the hand HUD) goes through the world's anti-aliasing. "
			+ "Either way it sits at the same depth: what is in front of it in the world (your hands) covers it. "
			+ "Off: the UI is drawn by itself after the world, so the anti-aliasing doesn't smear or soften it and the game's colour grading (tonemapping, colour curves) doesn't darken it; a little extra GPU and memory. "
			+ "On: the UI is drawn with the world, smoothed and graded with it.",
			"Off", "On");
		DlssPreset = camera.Choice("DlssPreset", "Default",
			"The DLSS model used by DLAA and the DLSS modes. Default: DLSS decides (K, the transformer model). J: like K, slightly less ghosting, slightly more flicker. L / M: the lighter models DLSS picks for its faster modes. "
			+ "F: the old CNN model, sharper but with more shimmer and ghosting; deprecated by NVIDIA, so a newer nvngx_dlss.dll may ignore it.",
			"Default", "F", "J", "K", "L", "M");
		DlssSigns = camera.Text("DlssSigns", "1,1,-1,-1",
			"DLAA test values: factors for the jitter (x, y) and the motion vectors (x, y) given to DLSS. A jitter sign that is wrong makes the picture blur or wobble; a motion sign that is wrong smears it as you turn your head.");
		MatchEyeShadows = camera.Flag("MatchEyeShadows", true,
			"Both eyes see the same shadows: the right eye reuses the left eye's shadow maps every frame (the maps are also sharper and fit more steadily).");
		MatchEyeEffects = camera.Flag("MatchEyeEffects", true,
			"The game's grass, sky, fog and water light patterns match between the eyes: one view decides culling and the grass mask for both, and the sky, fog and caustics shaders account for each eye's off-centre view.");
		GrassDistance = camera.Number("GrassDistance", 1.5f,
			"The game's grass draw distance is multiplied by this; larger moves the edge where grass pops in and out further away.");
		SkyNoise = camera.Flag("SkyNoise", true, "The weather pass adds noise to the sky and fog. Off = a smooth sky and fog, if its patches differ between the eyes.");
		DetailDistance = camera.Number("DetailDistance", 2f,
			"Models keep their detailed version this many times further than the game's own setting (Unity's LOD bias). The eyes choose models separately, so a model, and the grass it clears around roads and placed objects, can switch at a different moment in each eye; further out you won't notice. 1 = the game's distance.");
		NoDepthOfField = camera.Flag("NoDepthOfField", true, "Turn off the game's depth-of-field and motion blur; a blurred background feels wrong in VR.");
		NoFog = camera.Flag("NoFog", true, "Turn off scene fog and distance haze.");

		Section diagnostics = new Section(Config, "Diagnostics");
		PerfLog = diagnostics.Flag("PerfLog", false,
			"Every 10 s, log the frame rate and the time spent in each part of the mod and in the OpenXR frame calls, to find slowdowns.");
		ToolDiag = diagnostics.Flag("ToolDiag", false,
			"Log tool use, fishing steps and the fishing rod's position, and record the controller motion around them to BepInEx\\dreamlightvr_tooldiag.csv (for working on physical tool use).");

		ToolGripDiag = diagnostics.Flag("ToolGripDiag", false,
			"Test: show markers on a grabbed tool (white = its handle lines, red = where a hand holds / rests on it, blue = the hand's computed grip point, yellow = where the game's own hold puts the handle in the hand, green = the middle of the finger bones) and log the grip and finger distances (Grip diag: lines).");

		Section gestures = new Section(Config, "Gestures");
		GesturesOn = gestures.Flag("Enabled", true,
			"Body gestures: grip with a hand reached over your shoulder = inventory; wave a raised hand at a villager = talk to them (like A).");

		Section view = new Section(Config, "View");
		ViewMode = view.Choice("ViewMode", "Diorama",
			"Diorama: the valley is a model on a table in front of you with your character at its centre; the grips move, zoom and turn it. FirstPerson: you are the character, seeing from its head and aiming with your hand. Can be switched in the mod's settings menu.",
			"Diorama", "FirstPerson");
		YourEyeHeight = view.Number("YourEyeHeight", 0f,
			"Your eye height when standing, above the floor (metres), set by 'Measure your height' in the VR settings menu. 0 = not measured yet (1.60 is assumed).");
		Seated = view.Flag("Seated", false, "Seated play: the view is raised to your standing eye height (measured when you turn this on or re-centre).");
		MatchCharacterSize = view.Flag("MatchCharacterSize", true,
			"First person: the world is scaled so your eyes sit at the character's eyes and your real floor at its feet. Off = life size, one real metre per game metre.");
		BodyFacesHead = view.Flag("BodyFacesHead", true,
			"First person: the character keeps facing where your headset faces, also when you walk sideways or back. Off = it turns towards where it walks, as the game does.");
		// replaces [View] FullBody (true / false): taken over once, the first time BodyShown isn't in the file yet
		string oldFullBody = view.Has("BodyShown") ? null : view.Raw("FullBody");
		BodyShown = view.Choice("BodyShown", "HandAndForearm",
			"First person: how much of the character you see (never the head). FullBody = the whole body follows you: its arms reach for your controllers and it leans, bends and crouches with your head. "
			+ "HandsOnly = only its hands, cut at the wrists; HandAndForearm = its hands and forearms up to the elbows. The hands and fingers move the same in all three. Tools stay in the hand chosen by [Hands] ToolsHand.",
			"FullBody", "HandsOnly", "HandAndForearm");
		if (oldFullBody != null)
		{
			BodyShown.Value = oldFullBody.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) ? "FullBody" : "HandAndForearm";
			L.LogInfo("Settings: [View] FullBody = " + oldFullBody.Trim() + " taken over as BodyShown = " + BodyShown.Value);
		}
		BodyCalibration = view.Text("BodyCalibration", "",
			"FullBody: your measurements in real metres (span = fist to fist in a T-pose, drop = shoulders below the eyes, front = eyes ahead of the shoulders), recorded by \"Calibrate body (T-pose)\" in the VR settings menu. The character's arms get your length and its shoulders sit where yours are. Empty = the character's own proportions.");
		RoomScale = view.Flag("RoomScale", true,
			"First person: when you walk about your room, the character walks along with you (on ground it can walk on), so you stay inside its body.");

		Section diorama = new Section(Config, "Diorama");
		DioramaScale = diorama.Number("Scale", 20f,
			"Diorama: game metres per real metre to start with (larger = a smaller model). Zoom while playing with both grips or the right stick.");
		DioramaTableTop = diorama.Number("TableTop", 0.8f, "Diorama: height of the ground under the character above your real floor (metres).");
		DioramaTableDistance = diorama.Number("TableDistance", 0.45f, "Diorama: distance from you to the character (metres).");

		Section comfort = new Section(Config, "Comfort");
		TurnVignette = comfort.Choice("Vignette", "Medium",
			"First person: the edges of the view go dark while the stick turns you. Off, Light, Medium or High (each step a smaller clear centre and darker edges).",
			"Off", "Light", "Medium", "High");

		Section openXR = new Section(Config, "OpenXR");
		FrameBindings = openXR.Flag("FrameBindings", true,
			"Give the OpenXR session the Steam Frame controller layout (d-pad, bumpers, View, Menu, X/Y on the right controller) and the extra button actions, which can also be rebound in SteamVR's binding screen for the game. Takes effect after a restart.");

		Section steamPad = new Section(Config, "SteamPad");
		SteamPadMode = steamPad.Text("Mode", "Auto",
			"Extra buttons read from Steam Input's XInput gamepad (Steam Frame: d-pad, bumpers, View, Menu, X/Y on the right controller). Auto = use them unless the game reads that gamepad itself; Always = always; Off = only the OpenXR buttons.");
		SteamPadButtons = steamPad.Text("ExtraButtons", "DpadUp,DpadDown,DpadLeft,DpadRight,LB,RB,Menu,View,X,Y",
			"The buttons taken from the Steam pad when the runtime does not give the mod the Steam Frame profile. Any of DpadUp, DpadDown, DpadLeft, DpadRight, LB, RB, Menu, View, A, B, X, Y.");

		Section hands = new Section(Config, "Hands");
		LooseToolReach = hands.Number("LooseToolReach", 1.2f,
			"Tools not held on the hand bone (the fishing rod has a bone of its own) follow your hand while the game's animation keeps their grip within this distance of the hand (metres). 0 = off.");
		ToolsHand = hands.Choice("ToolsHand", "Right",
			"Hands: the hand that holds tools. The game puts them in the character's left hand. Left = each character hand on its own controller; Right = the hands trade controllers and are drawn mirrored.",
			"Left", "Right");
		FingerTouch = hands.Flag("FingerTouch", true,
			"The character's fingers copy yours on the controller: the grip curls the middle, ring and little fingers, the index curls when it touches the trigger and further as you pull, the thumb curls when it rests on the stick, the thumb rest or a face button. A hand holding a tool keeps the game's grip.");
		GrabTools = hands.Flag("GrabTools", true,
			"Hands: a tool you choose floats in front of you (FloatTools); grip close to it to take it: the tool stays where it is and your hand closes on its handle there, in either hand alike, while the grip is held (let go: it floats back). The other hand can hold it too at its own point (the tool aims between your hands); with the fishing rod it takes the reel's crank. Off = it appears in the character's hand.");
		FloatTools = hands.Flag("FloatTools", true,
			"GrabTools: a tool you choose floats in front of you until you grip it. Off = it goes straight into the tools hand (ToolsHand) at the game's grip and stays there until the other hand takes it (grip with the other hand while the first lets go).");
		ToolWeight = hands.Flag("ToolWeight", true,
			"GrabTools: a tool held in one hand has weight: the watering can dangles from its handle, the other tools lag your hand a little and droop a few degrees. In both hands it is held still.");
		// new keys: 1 is now what 3 was under the old WeightPickaxe / ... keys
		WeightPickaxe = hands.Number("PickaxeWeight", 1f, "ToolWeight: how heavy the pickaxe feels (0 = no weight, 1 = normal, up to 3).");
		WeightShovel = hands.Number("ShovelWeight", 1f, "ToolWeight: how heavy the shovel feels (0 = no weight, 1 = normal, up to 3).");
		WeightCan = hands.Number("CanWeight", 1f, "ToolWeight: how heavy the watering can feels and how strongly it swings on its handle (0 = held still, 1 = normal, up to 3).");
		WeightRod = hands.Number("RodWeight", 1f, "ToolWeight: how heavy the fishing rod feels (0 = no weight, 1 = normal, up to 3).");
		ReelAngle = hands.Number("ReelAngle", 45f, "GrabTools: the fishing rod held (or floating) is turned this many degrees round its grip, so the reel sits where you like it (mirrored for the left hand).");
		FloatPoses = hands.Text("FloatPoses", "",
			"FloatTools: where each tool floats, set with \"Set float position\" in the VR settings (name=x,y,z,pitch,yaw,roll;... in metres and degrees, from your head facing level forward). Kept for the right hand (mirrored for a left tools hand). Empty = the built-in places.");
		PhysicalSwing = hands.Flag("PhysicalSwing", true, "First person: a quick downward swing of the pickaxe or shovel uses it, like the use-tool button.");
		SwingSpeed = hands.Number("SwingSpeed", 2.5f, "PhysicalSwing: the speed the tool head needs (metres per second, relative to your head).");
		AimWithTool = hands.Flag("AimWithTool", true,
			"First person: the pickaxe and shovel act at the tool head (where the swing ends, or the ground beneath the head when you press the button); the character turns to that spot and the shovel digs there. Off = in front of the character, as in the game.");
		PhysicalPour = hands.Flag("PhysicalPour", true,
			"First person: tip the watering can spout-down to water where the spout points, like the use-tool button; hold the tilt to go on watering.");
		PhysicalCast = hands.Flag("PhysicalCast", true,
			"First person: hold the fishing rod back (tip behind your head) to push the cast circle out, then throw it forward to cast; jerk it up to hook a fish or reel.");
		CastSpeed = hands.Number("CastSpeed", 2f, "PhysicalCast: the forward speed the rod tip needs to cast (metres per second, relative to your head).");
		YankSpeed = hands.Number("YankSpeed", 2f, "PhysicalCast: the upward speed the rod tip needs to hook or reel (metres per second, relative to your head).");
		TwoHandedReel = hands.Flag("TwoHandedReel", true,
			"GrabTools: with the rod in one hand, gripping near its reel with the other takes the reel instead of the rod; keep the grip and wind it round to reel once a fish bites.");
		ReelCrankDegrees = hands.Number("ReelCrankDegrees", 120f,
			"TwoHandedReel: how far to wind the reel (degrees, either direction) after a bite to answer it; with nothing biting, to pull the line in and cancel.");
		ToolHeadEnds = hands.Text("ToolHeadEnds", "",
			"Which end of each tool is the head (A or B), learned from the game's animation the first time the tool is used. Empty = learn it again.");
		HandOffsets = hands.Text("HandOffsets", "",
			"Hands: the hands find the controllers on their own; this fine-tunes the grip on each one (right=px,py,pz metres, rx,ry,rz degrees;left=...). Set by \"Calibrate left / right hand\" in the VR settings menu. A controller with no entry mirrors the other one. Empty = defaults.");
		RodInHand = hands.Flag("RodInHand", true,
			"The fishing rod stays in your hand through the whole catch (cast, wait, land). Off = it follows the game's fishing animation like other tools (see ItemAnimDetach).");
		WeaponPositionOffset = hands.Text("HeldItemPosition", "0,-0.1,0.02", "Where the character's hand sits on your controller (metres; x right, y up, z forward).");
		WeaponRotationOffset = hands.Text("HeldItemRotation", "-15,150,-15", "How the character's hand is turned on your controller (degrees x,y,z). Adjust in the VR settings menu.");
		RewardsInHand = hands.Flag("RewardsInHand", true,
			"First person: things the character holds up to show (a caught fish, rewards, recipe books, food) float over your free controller, the one without a tool such as the rod.");
		RewardHeight = hands.Number("RewardHeight", 0.15f, "Height of those above the controller (metres).");
		RewardFollowsHand = hands.Flag("RewardFollowHand", true, "The fish or reward turns with your controller, so you can twist your hand to see it from all sides.");
		RewardRotation = hands.Text("RewardRotation", "0,0,0", "An extra turn for the fish or reward in your hand (degrees x,y,z).");
		RewardScale = hands.Number("RewardScale", 0.5f, "Size of a fish or reward shown over the controller (1 = the game's own size).");
		ItemAnimDetach = hands.Flag("ItemAnimDetach", true,
			"While the character uses an item (watering, digging, mining...) it leaves your controller to play the game's animation, then returns to your hand.");
		HeldItemOffsets = hands.Text("HeldItemOffsets",
			"acc_wateringcan=0,0.08,0.04,-30,180,120;acc_gardeningShovel=-0.02,-0.36,-0.1,-90,120,-15;acc_pickaxe=-0.14,-0.08,-0.1,30,-165,15;acc_phone=-0.04,-0.1,0.04,0,165,-60",
			"Placement per held item, set in the VR settings menu while holding it: name=px,py,pz,rx,ry,rz;...");

		Section audio = new Section(Config, "Audio");
		HearFromHead = audio.Flag("HearFromHead", true,
			"The game is heard from your head: sounds stay where they are around you as you turn (in the diorama, as if you stood at the table's centre). Off = heard from the game's own camera.");

		Section aiming = new Section(Config, "Aiming");
		AimWithHand = aiming.Flag("AimWithHand", false, "First person: the character aims where the right controller points, given to the game as its right stick.");
		AimStickWhen = aiming.Choice("AimStickWhen", "Always",
			"First person: when the pointing direction is given to the game. Aiming = while LT (aim) or the right trigger is held; Always = all the time.",
			"Aiming", "Always");
		AimRotationOffset = aiming.Text("AimRotationOffset", "70,0,0", "Euler angles from the controller's raw pose to the pointing direction (x tilts it up or down).");
		RightStickInGameplay = aiming.Flag("RightStickInGameplay", false,
			"First person: the right stick goes to the game as its right stick, in place of hand aiming and turning. The normal view always works this way.");

		Section input = new Section(Config, "Input");
		MenuStickSteps = input.Flag("MenuStickSteps", true, "Menus: the left stick steps one item at a time (slowly repeating while held) instead of racing down lists.");
		MenuRepeatDelay = input.Number("MenuRepeatDelay", 0.45f, "Menus: seconds a held stick waits before repeating.");
		MenuRepeatRate = input.Number("MenuRepeatRate", 0.18f, "Menus: seconds between repeats while the stick is held.");
		StickDeadzone = input.Number("StickDeadzone", 0.15f, "Dead zone of the thumbsticks.");

		Section ui = new Section(Config, "UI");
		Backpack = ui.Flag("Backpack", true,
			"Reach over a shoulder and grip: your backpack comes into that hand, with your items floating above it (instead of the flat inventory).");
		BackpackItemSize = ui.Number("BackpackItemSize", 0.06f, "Size of each item floating above the backpack (metres).");
		BackpackFloatDistance = ui.Number("BackpackFloatDistance", 2f, "A backpack you let go of stays where it is; it goes away when you are this far from it (metres).");
		// the watch will be a second place for the card
		BackpackItemCard = ui.Choice("BackpackItemCard", "AboveItem", "The card with the name, values and description of the item your hand is at in the bag: AboveItem = over the item, Off = none.", "AboveItem", "Off");
		BackpackCardStyle = ui.Choice("BackpackCardStyle", "Collectible", "The item card's look: Collectible = a band with the item's kind over a deep blue face, Art = a window with the item's inventory picture over it.", "Collectible", "Art");
		BackpackCompanionPlace = ui.Choice("BackpackCompanionPlace", "Lower", "Where the companion's slots are: Lower = under the items with a gap around the bag's handle (to grab it), Handle = at the handle's height, Left / Right = a column beside the items.", "Lower", "Handle", "Left", "Right");
		BackpackCompanionX = ui.Number("BackpackCompanionX", 0f, "The companion's slots moved to your right (cm; - to your left), from where BackpackCompanionPlace puts them.");
		BackpackCompanionY = ui.Number("BackpackCompanionY", 0f, "The companion's slots moved up (cm; - down).");
		BackpackCompanionZ = ui.Number("BackpackCompanionZ", 0f, "The companion's slots moved towards you (cm; - away).");
		BackpackCompanionTurn = ui.Number("BackpackCompanionTurn", 0f, "The companion's slots face you, then turned this much more (degrees; + to your right).");
		BackpackCompanionTilt = ui.Number("BackpackCompanionTilt", 0f, "The companion's slots tipped (degrees; + their top away from you).");
		BackpackFlyBack = ui.Choice("BackpackFlyBack", "Ball", "A bag left behind when you walk away goes back to your back: Ball = it shrinks to a small ball and flies over your shoulder, Bag = the whole bag flies back in an arc.", "Ball", "Bag");
		BackpackCardOpacity = ui.Number("BackpackCardOpacity", 0.7f, "How solid the item card is (0 = see-through, 1 = solid); its texts and pictures stay solid.");
		BackpackSplitPull = ui.Number("BackpackSplitPull", 0.4f, "Splitting a stack (grip at a held stack with your other hand and pull apart): this far apart (metres, from where you gripped) takes all but one.");
		BackpackHoverMotion = ui.Choice("BackpackHoverMotion", "Sway", "The item your hand is at: Sway = it rocks and bobs gently, Spin = it turns slowly, Off = still.", "Sway", "Spin", "Off");
		BackpackMarkerPlace = ui.Choice("BackpackMarkerPlace", "Front", "The quest, gift and amount markers on the items: Front = a little in front of its middle; Clear = further in front, clear of the item; Beside = at its middle.", "Front", "Clear", "Beside");
		BackpackCloudRadius = ui.Number("BackpackCloudRadius2", 0.2f, "Cloud slots: the ring's radius, times the item size.");
		BackpackCloudBand = ui.Number("BackpackCloudBand2", 0f, "Cloud slots: how far each puff may sit off the ring line, as a part of its radius (0.06 = 6%).");
		BackpackCloudPuff = ui.Number("BackpackCloudPuff2", 1.2f, "Cloud slots: each puff's size, times the item size.");
		BackpackCloudCount = ui.Number("BackpackCloudCount2", 60f, "Cloud slots: the most puffs on a ring at once (new ones come at 0.7 of this a second).");
		BackpackCloudSpeed = ui.Number("BackpackCloudSpeed2", 0f, "Cloud slots: how fast the puffs go round (turns of a radian a second, on average; each its own).");
		BackpackCloudLife = ui.Number("BackpackCloudLife", 0.4f, "Cloud slots: how fast the puffs come and go (1 = the effect's own pace; lower = each lasts longer, fewer changing at once). Their circling is set by BackpackCloudSpeed2.");
		BackpackCloudEvery = ui.Number("BackpackCloudEvery", 1f, "Cloud slots: the puffs are placed on their rings every this many frames (1 to 4; more = cheaper, the circling less smooth). Compare in the log's \"Backpack: perf\" lines.");
		// TEMPORARY, until the card's place is chosen: then these go and the chosen values are written in
		BackpackSlotLook = ui.Choice("BackpackSlotLook2", "Cloud", "What marks each slot in the bag: Ring = a faint disc, Cloud = a ring of the tool wheel's cloud circling it (BackpackCloud*).", "Ring", "Cloud");
		BackpackItemsPlace = ui.Choice("BackpackItemsPlace2", "Above", "Where your items float: Front = in front of the bag, Above = over its opening.", "Front", "Above");
		BackpackLayout = ui.Choice("BackpackLayout2", "Rows", "How a page of slots is laid out: Blocks = two of the game's sets of 7, each a block of 4 over 3; Rows = rows of BackpackSlotsPerRow3, BackpackSlotsPerPage4 a page.", "Blocks", "Rows");
		BackpackSlotsPerPage = ui.Number("BackpackSlotsPerPage4", 14f, "Rows layout: how many slots show at a time; more slots go on further pages (14: two of the game's sets of 7).");
		BackpackSlotsPerRow = ui.Number("BackpackSlotsPerRow3", 5f, "Rows layout: how many slots side by side in a row.");
		BackpackPanelGap = ui.Number("BackpackPanelGap", 0.15f, "How far the items float in front of the bag's front face (metres).");
		BackpackTakeAllHold = ui.Number("BackpackTakeAllHold", 0.5f, "Keep your hand on an item this long after gripping it and you hold the whole stack (seconds); pull away sooner and you hold one.");
		BackpackEatHold = ui.Number("BackpackEatHold", 0.4f, "Keep food or an elixir at your mouth this long to eat or drink it (seconds); move it away sooner and nothing is used.");
		BackpackUseHold = ui.Number("BackpackUseHold", 0.8f, "Hold the trigger this long to use or open the item in your hand (seconds); let go sooner and nothing is used.");
		BackpackThrowSpeed = ui.Number("BackpackThrowSpeed", 1.5f, "Letting go of an item from the bag with the hand moving faster than this, away from the bag, drops it on the ground (metres per second).");
		BackpackHold = ui.Text("BackpackHold", "0,-0.02,0.02", "The backpack's handle relative to the hand holding it (metres; x right, y up, z forward).");
		BackpackHoldTurn = ui.Text("BackpackHoldTurn", "0,0,0", "The backpack's turn in the hand holding it (degrees: pitch, yaw, roll).");
		ToolCloudScale = ui.Number("ToolCloudScale2", 0.6f, "Size of the purple tool cloud at the centre of the tool ring.");
		ToolRing = ui.Flag("ToolRing", true, "The tool wheel puts your actual tools in a ring around your hand; reach into one to choose it.");
		ToolRingRadius = ui.Number("ToolRingRadius", 0.12f, "Radius of the tool ring (metres).");
		ToolRingModelSize = ui.Number("ToolRingModelSize", 0.07f, "Size of each tool in the ring (metres).");
		WorldPrompts = ui.Flag("WorldPrompts", true,
			"The game's floating prompts (interact button, progress circle, locked, speech) hang in the world above what they belong to, shown when it is close or you look at it.");
		ScreenOnlyPrompts = ui.Text("ScreenOnlyPrompts",
			"ItemSelector,GardeningTaskInfo,ItemAmount,HudLimit,AddressablesHud,FishingReel,StallShelf,HourglassMaterialization",
			"Game pop-ups, by type name and comma-separated, kept on the VR screen rather than floating in the world: item pickers (seeds...), items gained or given.");
		WorldPromptSize = ui.Number("WorldPromptSize", 0.0006f, "Size of prompts in the world (they scale with distance, so they always look the same size).");
		WorldPromptHeight = ui.Number("WorldPromptHeight", 0.3f, "How far above the top of their object prompts float (game units).");
		PromptNear = ui.Number("PromptNear", 4f, "Prompts appear for things within this distance of your character (game units)...");
		PromptLookAngle = ui.Number("PromptLookAngle", 10f, "...or when your gaze is within this angle of them (degrees).");
		VRButtonPictures = ui.Flag("VRButtonPictures", true,
			"Button prompts show the VR controller's own buttons (Steam Frame, or Quest / Index) that do the action right now. Off = the game's Xbox pictures.");
		UIDistance = ui.Number("Distance", 1.6f, "Distance of the HUD screen shown when no menu is open (metres).");
		UIWidth = ui.Number("Width", 1.6f, "Width of the HUD screen (metres).");
		UIHeightOffset = ui.Number("HeightOffset", -0.1f, "Height of the HUD screen relative to your eyes (metres).");
		UIFollowAngle = ui.Number("FollowAngle", 40f, "The HUD screen (no menu open) turns to follow you once you look this far away from it (degrees).");
		PanelDistance = ui.Number("PanelDistance", 0.5f, "Menus open on a panel this far in front of you (metres), within reach of your fingers.");
		PanelHeight = ui.Number("PanelHeight", -0.25f, "Height of the menu panel relative to your eyes (metres).");
		PanelWidth = ui.Number("PanelWidth", 0.7f, "Width of the menu panel (metres).");
		BubbleHeight = ui.Number("BubbleHeight", 0.1f, "Conversations: space between the speaker's head and the bottom of their text bubble (metres).");
		BubbleScale = ui.Number("BubbleScale", 1f, "Conversations: size of the speaker's text bubble (1 = the text size of the menu panel).");
		TouchMenus = ui.Flag("TouchMenus", true, "Press the menu panel with a fingertip of either hand; the stick and buttons still work too.");
		FingerTip = ui.Text("FingerTip", "0,-0.01,0.06", "Your fingertip's place relative to the controller when no hand is drawn (metres; x right, y up, z forward); a drawn hand's index fingertip is used otherwise.");
		MenuTheater = ui.Flag("MenuTheater", true,
			"The title screen, intros and loading before the world appear on a big fixed screen in a quiet room.");
		TheaterScreenDistance = ui.Number("TheaterScreenDistance", 3f, "Title screen room: distance to the big screen (metres).");
		TheaterScreenWidth = ui.Number("TheaterScreenWidth", 3.6f, "Title screen room: width of the big screen (metres).");
		MenusInFirstPerson = ui.Flag("MenusInFirstPerson", true,
			"First person: you stay in first person while a menu (map, quests, settings, inventory...) or a conversation is open. Scenes where the game moves its own camera to show something (build mode, wardrobe) still use that camera.");
		HudOnScreen = ui.Flag("HudOnScreen", true, "The game's HUD and menus appear on the floating VR screen.");
	}

	/// <summary>MSAA samples per pixel for the eyes, from [Camera] AntiAliasing (1 = no MSAA).</summary>
	internal static int EyeMsaa => AntiAliasing?.Value switch
	{
		"MSAA2" => 2,
		"MSAA4" => 4,
		"MSAA8" => 8,
		_ => 1,
	};

	// A new anti-aliasing mode needs new eye textures, the right URP asset, the eye cameras' AA set again and a
	// fresh DLSS state.
	private static void AntiAliasingChanged(object sender, EventArgs e)
	{
		VRRig.I?.ApplyEyeTextures();
		RenderFix.RefreshAssets();
		EyeCameras.FollowGameCamera(full: true);
		Dlss.Reset();
	}

	// ---- "x,y,z" settings ----

	private static readonly Dictionary<string, Vector3> parsedVectors = new Dictionary<string, Vector3>();

	/// <summary>Reads "x,y,z" (invariant culture); anything else gives <paramref name="fallback"/>.</summary>
	internal static Vector3 ParseVector(string text, Vector3 fallback)
	{
		string[] parts = text?.Split(',');
		if (parts == null || parts.Length != 3)
		{
			return fallback;
		}
		Vector3 v = default;
		for (int i = 0; i < 3; i++)
		{
			if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float f))
			{
				return fallback;
			}
			v[i] = f;
		}
		return v;
	}

	/// <summary>ParseVector with zero as the fallback, remembered per string (called every frame).</summary>
	internal static Vector3 Vec(string text)
	{
		if (text == null)
		{
			return Vector3.zero;
		}
		if (!parsedVectors.TryGetValue(text, out Vector3 v))
		{
			v = ParseVector(text, Vector3.zero);
			parsedVectors[text] = v;
		}
		return v;
	}

	// ---- Live reload: an edit to dreamlightvr.cfg takes effect without a restart ----
	// A file watcher flags the change (on its own thread); the main thread reloads in ConfigTick. The
	// file's write time tells our own saves (from the settings menu) apart from edits made outside the game.

	private static FileSystemWatcher cfgWatcher;

	private static int cfgTouched;

	private static DateTime cfgSavedAt;

	private void WatchConfigFile()
	{
		MarkOwnSave();
		try
		{
			string path = Config.ConfigFilePath;
			cfgWatcher = new FileSystemWatcher(Path.GetDirectoryName(path), Path.GetFileName(path))
			{
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
			};
			cfgWatcher.Changed += ConfigTouched;
			cfgWatcher.Created += ConfigTouched;
			cfgWatcher.Renamed += ConfigTouched;
			cfgWatcher.EnableRaisingEvents = true;
		}
		catch (Exception ex)
		{
			L.LogWarning("Config edits outside the game will need a restart (the file can't be watched: " + ex.Message + ").");
		}
	}

	// The watcher's thread: only note it, the reload happens on the main thread.
	private static void ConfigTouched(object sender, FileSystemEventArgs e)
	{
		Interlocked.Exchange(ref cfgTouched, 1);
	}

	/// <summary>Main thread, every frame: reloads the config if the file was changed outside the game.</summary>
	internal static void ConfigTick()
	{
		if (Interlocked.Exchange(ref cfgTouched, 0) == 1)
		{
			ReloadIfEdited();
		}
	}

	/// <summary>Called after the mod saved the config itself, so that save is not reloaded.</summary>
	internal static void MarkOwnSave()
	{
		cfgSavedAt = ConfigWriteTime();
	}

	internal static void ReloadIfEdited()
	{
		if (Instance == null)
		{
			return;
		}
		DateTime written = ConfigWriteTime();
		if (written == default || written == cfgSavedAt)
		{
			return;
		}
		ConfigFile cfg = Instance.Config;
		bool saveOnSet = cfg.SaveOnConfigSet;
		cfg.SaveOnConfigSet = false;
		try
		{
			cfg.Reload();
			L.LogInfo("Config file changed: settings reloaded.");
		}
		catch (Exception ex)
		{
			L.LogWarning("Reloading the config failed: " + ex.Message);
		}
		finally
		{
			cfg.SaveOnConfigSet = saveOnSet;
			cfgSavedAt = ConfigWriteTime();
		}
	}

	private static DateTime ConfigWriteTime()
	{
		try
		{
			string path = Instance?.Config.ConfigFilePath;
			return path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
		}
		catch (IOException)
		{
			return default;
		}
		catch (UnauthorizedAccessException)
		{
			return default;
		}
	}
}
