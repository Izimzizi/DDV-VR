using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DreamlightVR;

// What is on each page of the settings menu. Every change is saved to dreamlightvr.cfg at once (BepInEx saves on set).
internal static partial class SettingsMenu
{
	/// <summary>One line on a page: a heading, or a setting / action that can be picked.</summary>
	private sealed class Row
	{
		internal string Heading;

		internal string Label;

		internal string Help;

		// The value shown on the right (null = none).
		internal Func<string> Shows;

		// Left / right (-1 / +1).
		internal Action<int> Step;

		// A or the trigger; null = the same as a step to the right.
		internal Action Press;
	}

	private sealed class Page
	{
		internal readonly string Title;

		internal readonly bool Testing;

		internal readonly List<Row> Rows = new List<Row>();

		internal Page(string title, bool testing)
		{
			Title = title;
			Testing = testing;
		}
	}

	private static readonly List<Page> pages = new List<Page>();

	private static Page filling;

	/// <summary>(Re)builds every page from the current settings; the picked row stays picked if it still exists.</summary>
	private static void BuildPages()
	{
		pages.Clear();

		NewPage("General");
		Button("Re-centre view", () => VRRig.I?.RequestRecenter(full: true),
			"Also: hold both stick clicks. Seated: takes how far you are lifted again; the diorama goes back to the character.");
		Toggle("Skip startup logos / intro video", Plugin.SkipIntros, "Takes effect the next time the game starts.");
		Toggle("Hear from your head", Plugin.HearFromHead, "Sounds come from around you as you turn your head. Off = from the game's camera.");
		Toggle("Show the headset view on the monitor", Plugin.MirrorToDesktop, "The game window shows what your left eye sees. Off = the window keeps its last picture (saves a little GPU).");

		NewPage("View");
		Options("View", Plugin.ViewMode, "Diorama = the valley as a model on a table in front of you. FirstPerson = you are the character.");
		Slider("Diorama: starting scale", Plugin.DioramaScale, 2f, Diorama.MinScale, Diorama.MaxScale, "0",
			"Game metres per real metre (bigger = a smaller model). Zoom while playing: both grips or the right stick.");
		Slider("Diorama: table top above floor (m)", Plugin.DioramaTableTop, 0.05f, 0.2f, 1.8f);
		Slider("Diorama: table distance (m)", Plugin.DioramaTableDistance, 0.05f, 0f, 1.5f);

		NewPage("First person");
		Add(new Row
		{
			Label = "Measure your height",
			Help = "Stand up straight (Seated off), look ahead and press: your eye height above the floor is stored. Playing seated: type it below instead.",
			Shows = () => VRRig.MeasureResult,
			Press = () => VRRig.I?.MeasureHeight(),
		});
		Slider("Your eye height (m)", Plugin.YourEyeHeight, 0.01f, 0f, 2.3f, "0.00", "Standing, above the floor (0 = not measured: 1.60).");
		Toggle("Seated", Plugin.Seated, "You play sitting: you are lifted to your standing eye height (taken when you switch this on or re-centre).");
		Toggle("Match the character's size", Plugin.MatchCharacterSize,
			"The world is scaled so your eyes are at the character's eyes (your floor on its feet). Off = life size.");
		Toggle("Body faces where you look", Plugin.BodyFacesHead, "Off = the character turns to the walking direction, as in the game.");
		Options("Body", Plugin.BodyShown,
			"FullBody = your whole body (not the head): its arms reach your controllers, it leans and crouches with you. HandsOnly = just the hands. HandAndForearm = hands and forearms. Tools stay in your tools hand.");
		Button("  Calibrate body (T-pose) ...", LeaveFor(BodyCalibration.Start),
			"Arms straight out to the sides, hold both triggers for 2 s, let go to save: your arm length and shoulders for the full body.");
		Toggle("Room scale", Plugin.RoomScale, "Walk around your room and the character comes with you (where it can walk).");

		NewPage("Controls");
		Heading("Turning / walking (first person)");
		Toggle("Snap turn", Plugin.SnapTurn, "Off = smooth turn.");
		Slider("Snap turn angle", Plugin.SnapTurnAngle, 15f, 15f, 90f, "0");
		Slider("Smooth turn speed", Plugin.SmoothTurnSpeed, 15f, 30f, 360f, "0");
		Options("Turn vignette", Plugin.TurnVignette, "First person: the edges of the view darken while you turn with the stick.");
		Options("Walk direction", Plugin.MoveDirection,
			"Head = where you look, OffHand = where the left controller points, Aim = where the right controller points.");
		Heading("Buttons");
		Toggle("Gestures", Plugin.GesturesOn,
			"Reach over your shoulder + grip = inventory, wave a raised hand at a villager = talk to them.");

		NewPage("Hands");
		Toggle("  grab tools by their handles", Plugin.GrabTools,
			"Grip near a tool's handle to hold it there, with either or both hands. Off = the tool sits in the character's hand as in the game.");
		Toggle("  tools float in front - grip to take", Plugin.FloatTools,
			"A tool you pick floats in front of you until you grip it; let go and it floats back. Off = it goes straight into your tools hand and stays there.");
		Toggle("  tools have weight", Plugin.ToolWeight,
			"Held in one hand, the watering can dangles from its handle and the other tools feel heavy (a little lag and droop). In both hands they are held still.");
		Slider("    pickaxe weight", Plugin.WeightPickaxe, 0.25f, 0f, 3f, "0.00", "0 = no weight, 1 = normal.");
		Slider("    shovel weight", Plugin.WeightShovel, 0.25f, 0f, 3f, "0.00", "0 = no weight, 1 = normal.");
		Slider("    watering can swing", Plugin.WeightCan, 0.25f, 0f, 3f, "0.00", "0 = held still, 1 = normal.");
		Slider("    fishing rod weight", Plugin.WeightRod, 0.25f, 0f, 3f, "0.00", "0 = no weight, 1 = normal.");
		Slider("  fishing rod: reel angle", Plugin.ReelAngle, 5f, -90f, 90f, "0",
			"Turns the rod round its grip in your hand, so the reel sits where you like it (mirrored for the left hand).");
		Button("  Set float position ...", LeaveFor(HeldItem.StartFloatEdit),
			"With a tool floating: grip it with either hand to move and turn it, A = save for that tool, B = default, right stick click = cancel.");
		Options("  tools in which hand", Plugin.ToolsHand);
		Button("  Calibrate left hand ...", LeaveFor(() => ItemCalibration.StartHand(leftController: true)),
			"Right grip = grab and move it, A = save, B = default, right stick click = cancel.");
		Button("  Calibrate right hand ...", LeaveFor(() => ItemCalibration.StartHand(leftController: false)),
			"Left grip = grab and move it, A = save, B = default, right stick click = cancel.");
		Button("  Adjust finger poses ...", LeaveFor(FingerEditor.Start),
			"Make the pose with your other hand. Tools-hand stick = bend / sideways, grip + stick = roll, trigger + stick = move the joint "
			+ "(up / down along the finger, left / right toward the palm), A / B = next / previous joint, trigger + A = reset joint, "
			+ "stick click = save, trigger + B = cancel.");

		NewPage("Tools");
		Toggle("Item plays the game's animation", Plugin.ItemAnimDetach,
			"While used (watering, digging...) the item leaves your hand, plays the game's animation, then comes back.");
		Heading("Pickaxe / shovel");
		Toggle("Swing to use", Plugin.PhysicalSwing);
		Slider("  swing speed needed (m/s)", Plugin.SwingSpeed, 0.25f, 1f, 6f);
		Toggle("Hit where the tool head is", Plugin.AimWithTool, "Off = in front of the character, as in the game.");
		Heading("Watering can");
		Toggle("Tilt to water", Plugin.PhysicalPour);
		Heading("Fishing");
		Toggle("Rod back + fling to cast, pull up to hook", Plugin.PhysicalCast);
		Slider("  cast speed needed (m/s)", Plugin.CastSpeed, 0.25f, 0.5f, 6f);
		Slider("  hook / reel pull speed needed (m/s)", Plugin.YankSpeed, 0.25f, 0.5f, 6f);
		Toggle("Grip the reel with your other hand, crank", Plugin.TwoHandedReel, "Needs 'tools float in front' (Hands).");
		Slider("  crank needed (degrees)", Plugin.ReelCrankDegrees, 30f, 30f, 720f, "0");

		NewPage("Backpack");
		Toggle("Backpack over your shoulder", Plugin.Backpack, "Reach over a shoulder + grip: the backpack comes into your hand, your items float above it.");
		Slider("  item size (m)", Plugin.BackpackItemSize, 0.01f, 0.02f, 0.2f, "0.00");
		Options("  item card", Plugin.BackpackItemCard, "AboveItem: name, values and description over the item your hand is at in the bag.");
		Slider("  card opacity", Plugin.BackpackCardOpacity, 0.05f, 0.2f, 1f, "0.00");
		Options("  card look", Plugin.BackpackCardStyle, "Collectible: the item's kind on a band. Art: the item's picture in a window.");
		Options("  companion", Plugin.BackpackCompanionPlace, "Lower: under the items, a gap to grab the handle. Handle: at the handle. Left / Right: beside the items.");
		Slider("    companion right (cm)", Plugin.BackpackCompanionX, 1f, -40f, 40f, "0");
		Slider("    companion up (cm)", Plugin.BackpackCompanionY, 1f, -40f, 40f, "0");
		Slider("    companion towards you (cm)", Plugin.BackpackCompanionZ, 1f, -30f, 30f, "0");
		Slider("    companion turn (degrees)", Plugin.BackpackCompanionTurn, 5f, -90f, 90f, "0");
		Slider("    companion tilt (degrees)", Plugin.BackpackCompanionTilt, 5f, -60f, 60f, "0");
		Options("  fly back", Plugin.BackpackFlyBack, "Ball: shrinks to a ball and flies over your shoulder. Bag: the whole bag flies back.");
		Slider("  split: pull for all but one (m)", Plugin.BackpackSplitPull, 0.05f, 0.15f, 0.8f, "0.00");
		Options("  hovered item", Plugin.BackpackHoverMotion, "Sway: rocks and bobs gently. Spin: turns slowly. Off: still.");
		Options("  markers", Plugin.BackpackMarkerPlace, "Front: a little in front of each item's middle. Clear: further, clear of the item. Beside: at its middle.");
		Options("  slots", Plugin.BackpackSlotLook, "Ring: a faint disc. Cloud: a ring of the tool wheel's cloud circling it.");
		Slider("    cloud ring size", Plugin.BackpackCloudRadius, 0.02f, 0.2f, 0.8f, "0.00");
		Slider("    cloud band width", Plugin.BackpackCloudBand, 0.01f, 0f, 0.4f, "0.00");
		Slider("    cloud puff size", Plugin.BackpackCloudPuff, 0.01f, 0.05f, 1.2f, "0.00");
		Slider("    cloud puffs", Plugin.BackpackCloudCount, 1f, 4f, 60f, "0");
		Slider("    cloud speed", Plugin.BackpackCloudSpeed, 0.1f, 0f, 5f, "0.0");
		Slider("    cloud puff life pace", Plugin.BackpackCloudLife, 0.05f, 0.05f, 1.5f, "0.00");
		Slider("    cloud update every (frames)", Plugin.BackpackCloudEvery, 1f, 1f, 4f, "0");
		Options("  items", Plugin.BackpackItemsPlace, "Front: in front of the bag. Above: over its opening.");
		Slider("  items in front of the bag (m)", Plugin.BackpackPanelGap, 0.01f, 0.02f, 0.5f, "0.00");
		Options("  layout", Plugin.BackpackLayout, "Blocks: the game's sets of 7 as blocks of 4 over 3. Rows: rows of slots.");
		Slider("  rows: slots per page", Plugin.BackpackSlotsPerPage, 1f, 4f, 40f, "0");
		Slider("  rows: slots per row", Plugin.BackpackSlotsPerRow, 1f, 2f, 10f, "0");
		Slider("  let go: away at (m)", Plugin.BackpackFloatDistance, 0.5f, 0.5f, 10f, "0.0");
		Slider("  hand on item: whole stack after (s)", Plugin.BackpackTakeAllHold, 0.1f, 0.2f, 2f, "0.0");
		Slider("  at the mouth to eat (s)", Plugin.BackpackEatHold, 0.1f, 0.2f, 1f, "0.0");
		Slider("  hold trigger to use (s)", Plugin.BackpackUseHold, 0.1f, 0.5f, 1.5f, "0.0");
		Slider("  throw to drop: speed (m/s)", Plugin.BackpackThrowSpeed, 0.1f, 0.5f, 5f, "0.0");

		NewPage("Tool wheel");
		Toggle("Real tools in a ring", Plugin.ToolRing, "Hold the tool button: your tools float around your hand; reach into one to pick it.");
		Slider("  ring size (m)", Plugin.ToolRingRadius, 0.01f, 0.06f, 0.3f, "0.00");
		Slider("  tool size (m)", Plugin.ToolRingModelSize, 0.005f, 0.03f, 0.15f, "0.000");
		Slider("  purple cloud size", Plugin.ToolCloudScale, 0.1f, 0.1f, 3f);

		NewPage("Screen");
		Heading("Menu panel");
		Toggle("Press menus with a finger", Plugin.TouchMenus, "Push a fingertip into the panel to press; drag to scroll. Stick and buttons work as well.");
		Slider("  panel distance (m)", Plugin.PanelDistance, 0.05f, 0.25f, 1.5f);
		Slider("  panel width (m)", Plugin.PanelWidth, 0.05f, 0.3f, 2f);
		Slider("  panel height", Plugin.PanelHeight, 0.05f, -1f, 0.5f);
		Heading("HUD screen (no menu open)");
		Slider("  distance (m)", Plugin.UIDistance, 0.1f, 0.5f, 4f);
		Slider("  width (m)", Plugin.UIWidth, 0.1f, 0.4f, 4f);
		Slider("  height", Plugin.UIHeightOffset, 0.05f, -1f, 1f);
		Toggle("Menus stay in first person", Plugin.MenusInFirstPerson, "Map, quest log, settings... open in front of you without leaving first person.");
		Heading("Title screen");
		Toggle("Title screen room", Plugin.MenuTheater, "Before the game world: a quiet room with a big fixed screen.");
		Slider("  big screen distance (m)", Plugin.TheaterScreenDistance, 0.25f, 1f, 10f);
		Slider("  big screen width (m)", Plugin.TheaterScreenWidth, 0.25f, 1f, 12f);
		Heading("Prompts");
		Toggle("Prompts float in the world", Plugin.WorldPrompts,
			"Interact buttons, progress circles, speech hang over what they belong to, when it is near you or you look at it.");
		Slider("  prompt size", Plugin.WorldPromptSize, 0.0001f, 0.0001f, 0.005f, "0.####");
		Slider("  show within (game units)", Plugin.PromptNear, 0.5f, 0f, 30f, "0.0");
		Toggle("VR button pictures", Plugin.VRButtonPictures, "Button prompts show your VR controller's buttons. Off: Xbox pictures.");

		NewPage("Picture");
		Options("Anti-aliasing", Plugin.AntiAliasing,
			"Smooths jagged edges. MSAA = steadiest in VR, costs GPU (more samples, more cost). FXAA / SMAA = cheap blur pass. "
			+ "TAA = temporal, also smooths leaves, a little soft; may smear a little on fast moves. DLAA = NVIDIA DLSS, temporal and sharper (RTX cards). "
			+ "DLSS Quality / Balanced / Performance = drawn smaller and upscaled by DLSS: faster, softer. Auto = the game's preset.");
		Options("DLSS preset", Plugin.DlssPreset,
			"DLAA and DLSS modes: which DLSS model. Default = DLSS's choice (K). J = like K, a little less ghosting, a little more flicker. "
			+ "L / M = lighter models. F = the older CNN model (deprecated). Applies at once.");
		Options("UI anti-aliasing", Plugin.UiAntiAliasing,
			"Off = the UI (backpack, tool wheel, screen) is drawn after the world: sharp, and in its own colours. On = smoothed and colour-graded with the world. "
			+ "Either way your hands and the world in front cover it.");
		Toggle("No depth-of-field blur", Plugin.NoDepthOfField);
		Toggle("No fog / haze", Plugin.NoFog);
		Options("Smart cull (small far objects)", Plugin.SmartCull,
			"Hides small objects far away; buildings, ground and trees stay. Auto = only as much as the frame rate needs, up to the size below.");
		Slider("  smart cull size (deg)", Plugin.SmartCullSize, 0.25f, 0.25f, 5f, "0.##",
			"Objects that look smaller than this are hidden past 25 m (Auto: at most this).");
		Toggle("Occlusion culling (objects behind others)", Plugin.OcclusionCulling, "The game's own skipping of hidden objects. Off only to test what it saves.");
		Slider("Cull distance (m, 0 = off)", Plugin.CullDistance, 25f, 0f, 300f, "0",
			"The eyes stop drawing objects past this distance (Ultra Low uses 75 m). Less work per eye.");
		Toggle("Extra lights (lamps...)", Plugin.ExtraLights, "Off = only the sun lights the world. Less work per eye.");
		Slider("Shadow layers (0 = game)", Plugin.MaxShadowCascades, 1f, 0f, 4f, "0",
			"At most this many sun shadow layers; each is drawn for both eyes. Fewer = less work, coarser far shadows.");
		Toggle("Unity frame limiter", Plugin.UnityFrameLimiter, "Off = only the VR runtime paces the frames. Try off if the view judders.");
		RenderPassRows();

		NewPage("Eye matching", testing: true);
		Toggle("Match shadows in both eyes", Plugin.MatchEyeShadows);
		Slider("Detail distance (x game)", Plugin.DetailDistance, 0.25f, 1f, 6f, "0.##",
			"Models keep their detailed version further away, so they don't switch differently in each eye nearby.");
		Toggle("Match grass / sky / fog in both eyes", Plugin.MatchEyeEffects);
		Slider("  grass distance (x game)", Plugin.GrassDistance, 0.25f, 0.5f, 4f);
		Toggle("  sky / fog noise", Plugin.SkyNoise);

		if (Current == null || Current.Heading != null)
		{
			row = FirstRow(page);
		}
	}

	// Each of the game's own render effects on / off (saved in [Camera] DisabledRenderFeatures).
	private static void RenderPassRows()
	{
		Heading("Game effects");
		HashSet<string> listed = new HashSet<string>();
		foreach (var feature in RenderFix.Features)
		{
			if (feature == null || feature.WasCollected || !listed.Add(feature.name))
			{
				continue;
			}
			ScriptableRendererFeature pass = feature;
			Action flip = () => Apply(() => RenderFix.Flip(pass));
			Add(new Row
			{
				Label = "  " + pass.name,
				Help = "One of the game's own render effects (weather / haze, film look, painterly look, SSAO...). Off = skipped in the headset. Saved.",
				Shows = () => RenderFix.IsSwitchedOff(pass) ? "off" : "ON",
				Step = _ => flip(),
				Press = flip,
			});
		}
	}

	// ---- Row makers ----

	private static void NewPage(string title, bool testing = false)
	{
		filling = new Page(title, testing);
		pages.Add(filling);
	}

	private static void Add(Row r)
	{
		filling.Rows.Add(r);
	}

	private static void Heading(string text)
	{
		Add(new Row { Heading = text });
	}

	private static void Toggle(string label, ConfigEntry<bool> entry, string help = null)
	{
		Action flip = () => Apply(() => entry.Value = !entry.Value);
		Add(new Row
		{
			Label = label,
			Help = help,
			Shows = () => entry.Value ? "ON" : "off",
			Step = _ => flip(),
			Press = flip,
		});
	}

	/// <summary>A number changed in steps of <paramref name="step"/>, kept on the step grid and inside min..max.</summary>
	private static void Slider(string label, ConfigEntry<float> entry, float step, float min, float max, string format = "0.##", string help = null)
	{
		Add(new Row
		{
			Label = label,
			Help = help,
			Shows = () => entry.Value.ToString(format, CultureInfo.InvariantCulture),
			Step = dir => Apply(() => entry.Value = Mathf.Clamp(OnGrid(entry.Value + dir * step, step), min, max)),
		});
	}

	/// <summary>One of the entry's allowed values; left / right go round them. Skipped if the entry has no list.</summary>
	private static void Options(string label, ConfigEntry<string> entry, string help = null)
	{
		string[] values = (entry.Description.AcceptableValues as AcceptableValueList<string>)?.AcceptableValues;
		if (values == null || values.Length == 0)
		{
			return;
		}
		Action<int> turn = dir =>
		{
			int at = Array.IndexOf(values, entry.Value);
			int next = at < 0 ? 0 : ((at + dir) % values.Length + values.Length) % values.Length;
			Apply(() => entry.Value = values[next]);
		};
		Add(new Row
		{
			Label = label,
			Help = help,
			Shows = () => entry.Value,
			Step = turn,
			Press = () => turn(1),
		});
	}

	/// <summary>One component (0 = x, 1 = y, 2 = z) of an "x,y,z" entry, in steps.</summary>
	private static void Axis(string label, ConfigEntry<string> entry, int axis, float step)
	{
		Add(new Row
		{
			Label = label,
			Shows = () => Plugin.Vec(entry.Value)[axis].ToString("0.##", CultureInfo.InvariantCulture),
			Step = dir => Apply(() =>
			{
				Vector3 v = Plugin.Vec(entry.Value);
				v[axis] = OnGrid(v[axis] + dir * step, step);
				entry.Value = string.Join(",", Num3(v.x), Num3(v.y), Num3(v.z));
			}),
		});
	}

	private static void Button(string label, Action run, string help = null)
	{
		Add(new Row { Label = label, Help = help, Press = run });
	}

	/// <summary>An action that has its own controls (calibration, finger poses): the menu closes first.</summary>
	private static Action LeaveFor(Action start)
	{
		return () =>
		{
			Close();
			start();
		};
	}

	private static float OnGrid(float value, float step)
	{
		return (float)Math.Round(value / step) * step;
	}

	private static string Num3(float f)
	{
		return f.ToString("0.###", CultureInfo.InvariantCulture);
	}

	/// <summary>Makes a change, then rebuilds the pages so every row shows the new state, keeping the picked row.</summary>
	private static void Apply(Action change)
	{
		try
		{
			change();
			Plugin.MarkOwnSave();
			string picked = Current?.Label;
			BuildPages();
			int again = pages[page].Rows.FindIndex(r => r.Heading == null && r.Label == picked);
			if (again >= 0)
			{
				row = again;
			}
			Controls.Haptic(Hand.Main, 0.25f, 0.03f);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("The setting could not be changed: " + ex.Message);
		}
	}
}
