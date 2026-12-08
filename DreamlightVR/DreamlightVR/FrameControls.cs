namespace DreamlightVR;

/// <summary>
/// The Steam Frame's extra buttons and which controllers are connected, as the OpenXR bridge (OwnXR) reads them.
///
/// OwnXR enables XR_VALVE_frame_controller_interaction when the runtime has it, creates the extra action set
/// "ddvvr_extra" (A, B, X, Y, d-pad, bumpers, Menu, View), suggests bindings for
/// /interaction_profiles/valve/frame_controller and reads the actions after every xrSyncActions. The extra actions
/// also show up in SteamVR's controller binding screen for the game, so they can be rebound there.
/// Controls (and through it GameControls and the settings menu) reads the results from here.
/// </summary>
public static class FrameControls
{
	/// <summary>Extra buttons; the bits use the XInput layout (shared with SteamPad).</summary>
	internal static readonly (string id, string label, ushort bit, string[] paths)[] Extras = new (string, string, ushort, string[])[]
	{
		("button_a", "A", 0x1000, new[] { "/user/hand/right/input/a/click" }),
		("button_b", "B", 0x2000, new[] { "/user/hand/right/input/b/click" }),
		("button_x", "X", 0x4000, new[] { "/user/hand/right/input/x/click" }),
		("button_y", "Y", 0x8000, new[] { "/user/hand/right/input/y/click" }),
		("dpad_up", "D-pad up", 0x0001, new[] { "/user/hand/left/input/dpad_up/click" }),
		("dpad_down", "D-pad down", 0x0002, new[] { "/user/hand/left/input/dpad_down/click" }),
		("dpad_left", "D-pad left", 0x0004, new[] { "/user/hand/left/input/dpad_left/click" }),
		("dpad_right", "D-pad right", 0x0008, new[] { "/user/hand/left/input/dpad_right/click" }),
		("menu", "Menu (Start)", 0x0010, new[] { "/user/hand/right/input/menu/click", "/user/hand/left/input/menu/click" }),
		("view", "View (Back)", 0x0020, new[] { "/user/hand/left/input/view/click", "/user/hand/right/input/view/click" }),
		("left_bumper", "Left bumper (LB)", 0x0100, new[] { "/user/hand/left/input/bumper/click" }),
		("right_bumper", "Right bumper (RB)", 0x0200, new[] { "/user/hand/right/input/bumper/click" })
	};

	/// <summary>Current extra buttons (XInput bit layout).</summary>
	public static volatile int Buttons;

	/// <summary>The extra action set is attached and read.</summary>
	public static volatile bool Active;

	/// <summary>The runtime is using the Steam Frame profile right now (a Frame controller is connected).
	/// With a Quest/Index controller this stays false and the Quest / Index column of Layouts is used.</summary>
	public static volatile bool FrameActive;
}
