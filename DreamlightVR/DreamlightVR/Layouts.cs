namespace DreamlightVR;

/// <summary>
/// What the VR controls do in the game, per game context. A context is one of the game's input map categories
/// (walking, build mode, each menu, fishing, photo mode, ...); the game switches them on and off itself and only the
/// actions of the active ones do anything.
///
/// Each line: context, game action, the control on Steam Frame controllers, the control on Quest / Index
/// controllers. The Frame has every gamepad button, so its column follows the game's own gamepad layout. Quest /
/// Index have no d-pad and no bumpers, so those actions get another control in that context, or are left out where
/// the stick already does the same. Menu and View exist on both (Quest / Index: hold Y = Menu, hold X = View; the
/// Quest's own Menu button works too). On Quest / Index the left-hand X sits far from the tool hand, so in walking
/// mode "use tool" goes to B and the B actions to X.
/// </summary>
internal static class Layouts
{
	/// <summary>Our controller's elements. Axes use the element ids 0-3, buttons 5 and up (the ids the game's
	/// "Mobile controller" definition has, which our controller is made from).</summary>
	internal enum El
	{
		None = -1,
		LeftX = 0, LeftY = 1, RightX = 2, RightY = 3,
		A = 5, B = 6, X = 7, Y = 8,
		LeftTrigger = 9, RightTrigger = 10, LeftStickClick = 11, RightStickClick = 12,
		DpadUp = 13, DpadDown = 14, DpadLeft = 15, DpadRight = 16,
		LeftBumper = 17, RightBumper = 18, Menu = 19, View = 20,
		/// <summary>A physical tool use (swing, pour, cast).</summary>
		ToolUse = 21,
		/// <summary>The pointer's "interact with what I point at".</summary>
		PointerUse = 22,
		/// <summary>Quest / Index in menus: right stick left / right = previous / next tab.</summary>
		TabPrev = 23, TabNext = 25,
		Same = 100
	}

	/// <summary>How an element drives the action.</summary>
	internal enum Use
	{
		/// <summary>Button pressed = action on (+1); axis = the axis value.</summary>
		Normal,
		/// <summary>Button pressed = action -1; axis = the axis value turned around.</summary>
		Negative,
		/// <summary>Axis pushed to its + side = action on.</summary>
		PlusSide,
		/// <summary>Axis pushed to its - side = action on.</summary>
		MinusSide
	}

	internal readonly struct Entry
	{
		public readonly string Context;
		public readonly string Action;
		public readonly El Frame;
		public readonly El Touch;
		public readonly Use Use;

		public Entry(string context, string action, El frame, El touch, Use use)
		{
			Context = context;
			Action = action;
			Frame = frame;
			Touch = touch == El.Same ? frame : touch;
			Use = use;
		}

		public bool IsAxis(bool frame) => (int)(frame ? Frame : Touch) is >= 0 and <= 3;
	}

	private const string Walk = "PlayerMovement";
	private const string Build = "GridEditMovement";
	private const string Global = "[UI] GP - Global";
	private const string Hud = "[UI] GP - HUD";
	private const string Module = "UI - InputModule";

	private static Entry E(string c, string a, El frame, El touch = El.Same, Use use = Use.Normal) => new Entry(c, a, frame, touch, use);

	private static Entry N(string c, string a, El frame, El touch = El.Same) => new Entry(c, a, frame, touch, Use.Negative);

	public static readonly Entry[] All =
	{
		// walking around (first person and Normal view)
		E(Walk, "MoveHorizontal", El.LeftX),
		E(Walk, "MoveVertical", El.LeftY),
		E(Walk, "CameraRotateYaw", El.RightX),
		E(Walk, "CameraRotatePitch", El.RightY),
		E(Walk, "Interact", El.A),
		E(Walk, "Interact", El.PointerUse),
		E(Walk, "InteractY", El.Y),
		E(Walk, "InteractX", El.X, El.B),
		E(Walk, "InteractB", El.B, El.X),
		E(Walk, "UseTool", El.X, El.B),
		E(Walk, "UseTool", El.ToolUse),
		E(Walk, "Cancel", El.B, El.X),
		E(Walk, "Dismount", El.B, El.X),
		E(Walk, "SprintOld", El.B, El.X),
		E(Walk, "Sprint", El.LeftBumper, El.LeftStickClick),
		E(Walk, "DismountOldSprint", El.LeftBumper, El.LeftStickClick),
		E(Walk, "ResetPlayerCamera", El.RightStickClick),
		E(Walk, "UseMermaidPhotoMode", El.X, El.B),
		E(Walk, "BoatPhotoMode", El.X, El.B),
		E(Walk, "BoatCabinAccess", El.DpadUp, El.Y),
		E(Walk, "SwimUp", El.RightTrigger),
		E(Walk, "SwimDown", El.LeftTrigger),
		E(Walk, "UseCrane", El.RightTrigger),
		E(Walk, "CancelCrane", El.RightTrigger),

		// the tool and emote wheels
		E(Hud, "GP - Hud - Toggle Tool", El.RightTrigger),
		E(Hud, "GP - Hud - Toggle Emote", El.LeftTrigger),

		// build mode (furniture / house editing)
		E(Build, "CursorHorizontal", El.LeftX),
		E(Build, "CursorVertical", El.LeftY),
		E(Build, "EditModeCam_TriggerPanHorizontal", El.LeftX),
		E(Build, "EditModeCam_TriggerPanVertical", El.LeftY),
		E(Build, "EditMode_FloatingHeightY", El.LeftY),
		E(Build, "EditModeCam_RotateYaw", El.RightX),
		E(Build, "EditModeCam_RotatePitch", El.RightY),
		E(Build, "EditModeCam_Zoom", El.RightY),
		E(Build, "Interact", El.A),
		E(Build, "EditMode_StartMarker", El.A),
		E(Build, "EditMode_Cancel", El.B),
		E(Build, "EditMode_Remove", El.X),
		E(Build, "EditMode_Duplicate", El.X),
		E(Build, "EditMode_ChangeGroundSameDiagonal", El.X),
		E(Build, "EditMode_ChangeGroundAllSuitable", El.X),
		E(Build, "EditMode_ReportPreset", El.X),
		E(Build, "EditMode_Replace", El.Y),
		E(Build, "EditMode_QuickSave", El.Y),
		E(Build, "EditMode_ChangeFloatingHeight", El.Y),
		E(Build, "EditMode_RotateCounter", El.LeftBumper, El.LeftTrigger),
		E(Build, "EditMode_Undo", El.LeftBumper, El.LeftTrigger),
		E(Build, "EditMode_RotateClockwise", El.RightBumper, El.RightTrigger),
		E(Build, "EditMode_ClearRoom", El.RightBumper, El.RightTrigger),
		E(Build, "EditModeCam_Toggle1", El.LeftTrigger, El.None),
		E(Build, "EditModeCam_Toggle2", El.RightTrigger, El.None),
		E(Build, "EditMode_CenterCursor", El.LeftStickClick),
		E(Build, "EditMode_FindSimilar", El.RightStickClick),
		E(Build, "EditMode_ToggleDiagonalMode", El.Menu),
		E(Build, "EditMode_ToggleGroupMode", El.Menu),
		E(Build, "EditMode_SavePreset", El.Menu),
		N(Build, "EditModeCam_PrecisionPanHorizontal", El.DpadLeft, El.None),
		E(Build, "EditModeCam_PrecisionPanHorizontal", El.DpadRight, El.None),
		E(Build, "EditModeCam_PrecisionPanVertical", El.DpadUp, El.None),
		N(Build, "EditModeCam_PrecisionPanVertical", El.DpadDown, El.None),

		// the game's general gamepad buttons (HUD and every menu)
		E(Global, "[ A ]", El.A),
		E(Global, "[ B ]", El.B),
		E(Global, "[ X ]", El.X),
		E(Global, "[ Y ]", El.Y),
		E(Global, "[LB]", El.LeftBumper, El.TabPrev),
		E(Global, "[RB]", El.RightBumper, El.TabNext),
		E(Global, "[LT]", El.LeftTrigger),
		E(Global, "[RT]", El.RightTrigger),
		E(Global, "[Start]", El.Menu),
		E(Global, "[Back]", El.View),
		E(Global, "[LStick Click]", El.LeftStickClick),
		E(Global, "[RStick Click]", El.RightStickClick),
		E(Global, "[LStick Axis X]", El.LeftX),
		new Entry(Global, "[LStick Axis Y]", El.LeftY, El.Same, Use.Negative),
		new Entry(Global, "[LStick Left]", El.LeftX, El.Same, Use.MinusSide),
		new Entry(Global, "[LStick Right]", El.LeftX, El.Same, Use.PlusSide),
		new Entry(Global, "[LStick Up]", El.LeftY, El.Same, Use.PlusSide),
		new Entry(Global, "[LStick Down]", El.LeftY, El.Same, Use.MinusSide),
		E(Global, "[RStick Axis X]", El.RightX),
		new Entry(Global, "[RStick Axis Y]", El.RightY, El.Same, Use.Negative),
		E(Global, "[DPad Up]", El.DpadUp, El.None),
		E(Global, "[DPad Down]", El.DpadDown, El.None),
		E(Global, "[DPad Left]", El.DpadLeft, El.None),
		E(Global, "[DPad Right]", El.DpadRight, El.None),
		E(Global, "[DPad Axis Y]", El.DpadUp, El.None),
		N(Global, "[DPad Axis Y]", El.DpadDown, El.None),
		N(Global, "[DPad Axis X]", El.DpadLeft, El.None),
		E(Global, "[DPad Axis X]", El.DpadRight, El.None),

		// menu navigation (Unity's UI input)
		E(Module, "UISubmit", El.A),
		E(Module, "UICancel", El.B),
		E(Module, "UIHorizontal", El.LeftX),
		E(Module, "UIVertical", El.LeftY),
		E(Module, "UIHorizontal", El.DpadRight, El.None),
		N(Module, "UIHorizontal", El.DpadLeft, El.None),
		E(Module, "UIVertical", El.DpadUp, El.None),
		N(Module, "UIVertical", El.DpadDown, El.None),
		new Entry(Module, "UIPrev", El.RightY, El.Same, Use.PlusSide),
		new Entry(Module, "UINext", El.RightY, El.Same, Use.MinusSide),

		// menus with their own extra buttons
		E("[UI] Catalog", "Mark Item/Recipe", El.Y),
		E("[UI] Catalog", "Sort", El.X),
		E("[UI] Catalog", "Show Filters", El.Menu),
		E("[UI] Catalog", "Show/Hide UI", El.View),
		E("[UI] Catalog", "Reset Filters", El.View),
		E("[UI] Cooking", "Mark Item/Recipe", El.LeftBumper, El.TabPrev),
		E("[UI] Cooking", "Show Filters", El.RightBumper, El.TabNext),
		E("[UI] Cooking", "Reset Filters - Alt", El.RightStickClick),
		E("[UI] Cooking", "Autofill Recipe", El.View),
		E("[UI] Cooking", "Sort", El.LeftTrigger),
		E("[UI] Crafting", "Mark Item/Recipe", El.Y),
		E("[UI] Crafting", "Sort", El.X),
		E("[UI] Crafting", "Track", El.View),
		E("[UI] Crafting", "Reset Filters", El.View),
		E("[UI] Menus In MenuNav", "Track", El.View),
		E("[UI] Menus In MenuNav", "Reset Filters", El.View),
		E("[UI] Wardrobe", "Mark Item/Recipe", El.Y),
		E("[UI] Wardrobe", "ShowPetSettings", El.Y),
		E("[UI] Wardrobe", "Sort", El.X),
		E("[UI] Wardrobe", "Assign", El.X),
		E("[UI] Wardrobe", "Show Filters", El.Menu),
		E("[UI] Wardrobe", "Reset Filters", El.View),
		E("[UI] Wardrobe", "Rename", El.View),
		E("[UI] Map", "Unlock", El.X),
		E("[UI] Inventory", "Sort", El.X),
		E("[UI] Inventory", "Inventory - Smart Transfer", El.Y),
		E("[UI] Inventory", "Request Item", El.RightTrigger),
		E("[UI] Menu - TimeBending", "[ B ]", El.B),
		E("[UI] PC - Start FTUE", "AvatarCustomization_RotateYaw", El.RightX),
		E("[UI] PC - Start FTUE", "AvatarCustomization_ResetCamera", El.RightStickClick),
		E("[UI] Paint By Numbers", "PaintByNumbersZoom", El.RightY),
		E("[UI] Paint By Numbers", "PaintByNumbersPreviousColor", El.LeftTrigger),
		E("[UI] Paint By Numbers", "PaintByNumbersNextColor", El.RightTrigger),
		E("[UI] Paint By Numbers", "Show/Hide UI", El.Menu),

		// photo mode and the photo gallery
		E("[UI] Photo", "Show/Hide UI", El.View),
		E("[UI] Photo", "PhotoMode_SaveToGallery", El.LeftTrigger),
		E("[UI] Photo", "PhotoMode_Undo", El.LeftBumper, El.None),
		E("[UI] Photo", "PhotoMode_SendToTeamFeed", El.RightBumper, El.None),
		E("CameraTool_Avatar", "CameraTool_RotateYaw", El.RightX),
		E("CameraTool_Avatar", "CameraTool_RotatePitch", El.RightY),
		E("CameraTool_Selfie", "CameraTool_RotateAvatar", El.RightX),
		E("CameraTool_Selfie", "CameraTool_RotatePitch", El.RightY),
		E("CameraTool_Free", "CameraTool_TriggerPanHorizontal", El.LeftX),
		E("CameraTool_Free", "CameraTool_TriggerPanVertical", El.LeftY),
		E("CameraTool_Free", "CameraTool_RotateYaw", El.RightX),
		E("CameraTool_Free", "CameraTool_RotatePitch", El.RightY),
		E("CameraTool_Free", "CameraTool_TriggerZoom", El.RightY),
		E("CameraTool_Free", "CameraTool_TriggerRotateButton", El.LeftTrigger),
		E("CameraTool_Free", "CameraTool_TriggerZoomButton", El.LeftTrigger),
		E("CameraTool_Free", "CameraTool_TriggerPanButton", El.LeftTrigger),
		E("[UI] Photo Gallery", "PhotoGalleryShare", El.X),
		E("[UI] Photo Gallery", "PhotoGallleryTeamFeed", El.Y),
		E("[UI] Photo Gallery", "PhotoGalleryPin", El.Y),
		E("[UI] Photo Gallery", "PhotoGalleryHideUI", El.View),
		E("[UI] Photo Gallery", "PhotoGalleryDelete", El.LeftTrigger),
		E("[UI] Photo Gallery", "PhotoGalleryDreamsnaps", El.RightTrigger),

		// fishing, cooking stall, conversations, mini games
		E("FishingMinigame", "FishingReel", El.A),
		E("FishingMinigame", "FishingReel", El.X),
		E("FishingMinigame", "FishingReel", El.ToolUse),
		E("FishingMinigame", "CameraRotateYaw", El.RightX),
		E("FishingMinigame", "CameraRotatePitch", El.RightY),
		E("CookingStall", "CookingStall_DropIngredient", El.LeftX),
		E("CookingStall", "CookingStall_DropIngredient", El.LeftY),
		E("Dialogue", "Dialogue_RotateYaw", El.RightX),
		E("Dialogue", "Dialogue_RotatePitch", El.RightY),
		E("BoardGame", "BoardGame_Confirm", El.A),
		E("BoardGame", "BoardGame_Cancel", El.B),
		E("BoardGame", "BoardGame_ToggleControllerFocus", El.Y),
		E("BoardGame", "BoardGame_HorizontalMove", El.LeftX),
		E("BoardGame", "BoardGame_VerticalMove", El.LeftY),
		E("BoardGame", "BoardGame_ControllerCameraRotation", El.RightX),
		E("BoardGame", "BoardGame_HorizontalMove", El.DpadRight, El.None),
		N("BoardGame", "BoardGame_HorizontalMove", El.DpadLeft, El.None),
		E("BoardGame", "BoardGame_VerticalMove", El.DpadUp, El.None),
		N("BoardGame", "BoardGame_VerticalMove", El.DpadDown, El.None),

		// character creation and decal editing
		E("AvatarCustomization", "AvatarCustomization_RotateYaw", El.RightX),
		E("AvatarCustomization", "AvatarCustomization_ResetCamera", El.RightStickClick),
		E("AvatarCustomization", "AvatarCustomization_Zoom", El.RightTrigger),
		N("AvatarCustomization", "AvatarCustomization_Zoom", El.LeftTrigger),
		E("AvatarCustomization", "AvatarCustomization_Undo", El.LeftBumper, El.None),
		E("DecalCustomization", "DecalDesign_MoveHorizontal", El.LeftX),
		E("DecalCustomization", "DecalDesign_MoveVertical", El.LeftY),
		E("DecalCustomization", "DecalCamera_RotateYaw", El.RightX),
		E("DecalCustomization", "DecalCamera_RotatePitch", El.RightY),
		E("DecalCustomization", "DecalCamera_Zoom", El.RightStickClick),
		E("DecalCustomization", "DecalDesign_TriggerRotateButton", El.RightTrigger),
		E("DecalCustomization", "DecalDesign_TriggerScaleButton", El.LeftTrigger),
		E("DecalCustomization", "Show Filters", El.Menu),
		E("DecalCustomization", "DecalDesign_Undo", El.LeftBumper, El.None),
	};
}
