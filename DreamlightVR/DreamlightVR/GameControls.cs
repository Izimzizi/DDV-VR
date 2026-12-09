using System;
using System.Collections.Generic;
using Assets.Scripts.Gestures;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Rewired;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// How the VR controllers reach the game: a controller of our own inside the game's input system (Rewired), made
/// from the game's "Mobile controller" definition, with one map per game context built from Layouts. Rewired treats it
/// like any other controller, so presses, releases, held times, repeats, menu events and "any button" all come from
/// Rewired itself, and the game switches our maps on and off together with its own when the context changes.
///
/// Each frame, while Rewired reads its input sources, the VR state (Controls) is turned into our controller's
/// values: sticks turned to where you look in first person, menu stick steps, the pointer and physical tools, and the
/// Quest / Index long presses.
/// </summary>
internal static class GameControls
{
	private const int MobileControllerSource = 1;
	private const float LongPress = 0.5f;
	private const float TapPulse = 0.1f;

	/// <summary>The game's local player (the one the VR controllers drive).</summary>
	public static Player Player { get; private set; }

	public static bool Ready => pad != null && built;

	private static CustomController pad;
	private static bool built;
	private static bool builtForFrame;
	private static bool failed;
	private static float tryAt;
	private static Il2CppSystem.Action feedDelegate;
	private static int madeOnReInput = -1;
	private static int droppedReInput = -1;
	private static readonly Dictionary<string, int> actionIds = new Dictionary<string, int>();
	private static readonly Dictionary<string, int> contextIds = new Dictionary<string, int>();
	private static readonly Dictionary<int, ControllerMap> maps = new Dictionary<int, ControllerMap>();

	private static readonly bool[] button = new bool[34];
	private static readonly bool[] prevButton = new bool[34];
	private static readonly bool[] latched = new bool[34];
	private static bool wasMenu;
	private static readonly float[] axis = new float[4];
	private static int computedFrame = -1;
	private static bool anyDown;

	// Quest / Index: X and Y are a tap (X / Y) or a long press (View / Menu)
	private static readonly float[] pressStart = { -1f, -1f };
	private static readonly bool[] longFired = new bool[2];
	private static readonly float[] tapUntil = new float[2];

	private static bool bothClicks;
	private static int stepX, stepY;
	private static float stepNextX, stepNextY;
	private static int tabDir;
	private static int logs;

	/// <summary>Something on our controller went down this frame.</summary>
	public static bool AnyButtonDown { get { Compute(); return anyDown; } }

	public static void ApplyPatches(Harmony harmony)
	{
		Type t = typeof(InputDetectionHelper);
		Post(harmony, t, "GetController", nameof(ControllerPost));
		Post(harmony, t, "GetLastControllerType", nameof(LastControllerTypePost));
		Post(harmony, t, "IsGamepadController", nameof(TruePost));
		Post(harmony, t, "IsKeyboard", nameof(FalsePost));
		try
		{
			// the game's own Input wrapper (Imported.dll): the start menu's "press any button" asks it, and its
			// original throws in some states while VR runs
			harmony.Patch(AccessTools.PropertyGetter(typeof(global::Input), "anyKeyDown"), new HarmonyMethod(typeof(GameControls), nameof(AnyKeyDownPre)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Game input: Input.anyKeyDown patch failed: " + ex.Message);
		}
	}

	private static void Post(Harmony h, Type t, string method, string post)
	{
		try
		{
			h.Patch(AccessTools.Method(t, method), postfix: new HarmonyMethod(typeof(GameControls), post));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Game input: patch " + t.Name + "." + method + " failed: " + ex.Message);
		}
	}

	// While VR runs the game stays in gamepad mode: button prompts for a pad, stick aiming, no mouse cursor.
	private static void ControllerPost(ref InputDetectionHelper.InputController __result)
	{
		if (VRRig.Ready && __result is InputDetectionHelper.InputController.None or InputDetectionHelper.InputController.Keyboard or InputDetectionHelper.InputController.Touch)
		{
			__result = InputDetectionHelper.InputController.XboxOne;
		}
	}

	private static void LastControllerTypePost(ref ControllerType __result)
	{
		if (VRRig.Ready && __result != ControllerType.Joystick)
		{
			__result = ControllerType.Joystick;
		}
	}

	private static void TruePost(ref bool __result)
	{
		if (VRRig.Ready)
		{
			__result = true;
		}
	}

	private static void FalsePost(ref bool __result)
	{
		if (VRRig.Ready)
		{
			__result = false;
		}
	}

	private static bool AnyKeyDownPre(ref bool __result)
	{
		if (!VRRig.Ready)
		{
			return true;
		}
		bool any = AnyButtonDown;
		try
		{
			any |= ReInput.isReady && ReInput.controllers.GetAnyButtonDown();
		}
		catch
		{
		}
		__result = any;
		return false;
	}

	/// <summary>Once a frame: makes our controller when Rewired is up, and rebuilds the maps when the controllers
	/// change between Steam Frame and Quest / Index.</summary>
	public static void Tick()
	{
		if (failed)
		{
			return;
		}
		if (pad == null)
		{
			if (Time.unscaledTime < tryAt)
			{
				return;
			}
			tryAt = Time.unscaledTime + 2f;
			if (!Create())
			{
				return;
			}
		}
		if (!built || builtForFrame != Controls.Frame)
		{
			Build(Controls.Frame);
			VrGlyphs.RefreshAll();
		}
	}

	/// <summary>The VR control that triggers a game action now: one in a context the game has on, else any;
	/// a real button before a physical tool use or a finger press. None if the action has no VR control.</summary>
	public static Layouts.El ControlFor(int actionId)
	{
		if (!Ready)
		{
			return Layouts.El.None;
		}
		string name = null;
		foreach (var kv in actionIds)
		{
			if (kv.Value == actionId)
			{
				name = kv.Key;
				break;
			}
		}
		if (name == null)
		{
			return Layouts.El.None;
		}
		bool frame = builtForFrame;
		Layouts.El best = Layouts.El.None;
		int bestScore = -1;
		foreach (Layouts.Entry e in Layouts.All)
		{
			if (e.Action != name)
			{
				continue;
			}
			Layouts.El el = frame ? e.Frame : e.Touch;
			if (el == Layouts.El.None)
			{
				continue;
			}
			int score = (ContextOn(e.Context) == true ? 2 : 0) + (el is Layouts.El.ToolUse or Layouts.El.PointerUse ? 0 : 1);
			if (score > bestScore)
			{
				best = el;
				bestScore = score;
			}
		}
		return best;
	}

	private static bool Create()
	{
		try
		{
			if (!ReInput.isReady || ReInput.id == droppedReInput)
			{
				return false;
			}
			madeOnReInput = ReInput.id;
			Player = null;
			var players = ReInput.players.Players;
			int n = players.Cast<Il2CppSystem.Collections.Generic.ICollection<Player>>().Count;
			for (int i = 0; i < n; i++)
			{
				Player p = players[i];
				if (p != null && (p.name ?? "").IndexOf("local", StringComparison.OrdinalIgnoreCase) >= 0)
				{
					Player = p;
				}
			}
			Player ??= ReInput.players.GetPlayer(0);
			if (Player == null)
			{
				return false;
			}
			var actions = ReInput.mapping.Actions;
			n = actions.Cast<Il2CppSystem.Collections.Generic.ICollection<Rewired.InputAction>>().Count;
			for (int i = 0; i < n; i++)
			{
				actionIds[actions[i].name] = actions[i].id;
			}
			var cats = ReInput.mapping.MapCategories;
			n = cats.Cast<Il2CppSystem.Collections.Generic.ICollection<InputMapCategory>>().Count;
			for (int i = 0; i < n; i++)
			{
				contextIds[cats[i].name] = cats[i].id;
			}
			pad = ReInput.controllers.CreateCustomController(MobileControllerSource);
			if (pad == null)
			{
				failed = true;
				Plugin.L.LogError("Game input: the game has no controller definition to build the VR controller from - no VR controls");
				return false;
			}
			Player.controllers.AddController(pad, removeFromOtherPlayers: true);
			feedDelegate = DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(new Action(Feed));
			ReInput.add_InputSourceUpdateEvent(feedDelegate);
			Plugin.L.LogInfo("Game input: VR controller added to player " + Player.id + " (" + Player.name + "), " + actionIds.Count + " game actions, " + contextIds.Count + " contexts");
			return true;
		}
		catch (Exception ex)
		{
			failed = true;
			Plugin.L.LogError("Game input: could not set up the VR controller - no VR controls: " + ex);
			return false;
		}
	}

	private static void Build(bool frame)
	{
		try
		{
			int made = 0;
			var missing = new SortedSet<string>();
			var byContext = new Dictionary<int, List<Layouts.Entry>>();
			foreach (Layouts.Entry e in Layouts.All)
			{
				if (!contextIds.TryGetValue(e.Context, out int cat))
				{
					missing.Add("context " + e.Context);
					continue;
				}
				if (!byContext.TryGetValue(cat, out var list))
				{
					byContext[cat] = list = new List<Layouts.Entry>();
				}
				list.Add(e);
			}
			foreach (var kv in byContext)
			{
				ControllerMap map = MapFor(kv.Key);
				if (map == null)
				{
					missing.Add("map for context " + kv.Key);
					continue;
				}
				map.ClearElementMaps();
				foreach (Layouts.Entry e in kv.Value)
				{
					Layouts.El el = frame ? e.Frame : e.Touch;
					if (el == Layouts.El.None)
					{
						continue;
					}
					if (!actionIds.TryGetValue(e.Action, out int action))
					{
						missing.Add(e.Action);
						continue;
					}
					bool isAxis = e.IsAxis(frame);
					Pole pole = (!isAxis && e.Use == Layouts.Use.Negative) || e.Use == Layouts.Use.MinusSide ? Pole.Negative : Pole.Positive;
					AxisRange range = e.Use switch
					{
						Layouts.Use.PlusSide => AxisRange.Positive,
						Layouts.Use.MinusSide => AxisRange.Negative,
						_ => AxisRange.Full
					};
					bool invert = isAxis && e.Use == Layouts.Use.Negative;
					if (map.CreateElementMap(action, pole, (int)el, isAxis ? ControllerElementType.Axis : ControllerElementType.Button, range, invert, out _))
					{
						made++;
					}
				}
			}
			built = true;
			builtForFrame = frame;
			Plugin.L.LogInfo("Game input: " + (frame ? "Steam Frame" : "Quest / Index") + " layout, " + made + " controls in " + byContext.Count + " contexts"
				+ (missing.Count > 0 ? "; not in this game version: " + string.Join(", ", missing) : ""));
		}
		catch (Exception ex)
		{
			failed = true;
			Plugin.L.LogError("Game input: building the control maps failed - no VR controls: " + ex);
		}
	}

	// Our map for a context: the one already on the player, or a new one that starts on or off like the game's own
	// maps of that context (after that the game switches it together with its own).
	private static ControllerMap MapFor(int cat)
	{
		if (maps.TryGetValue(cat, out var known) && known != null)
		{
			return known;
		}
		ControllerMap map = Player.controllers.maps.GetMap(pad, cat, 0);
		if (map == null)
		{
			Player.controllers.maps.LoadMap(ControllerType.Custom, pad.id, cat, 0, GameHasOn(cat));
			map = Player.controllers.maps.GetMap(pad, cat, 0);
		}
		else
		{
			map.enabled = GameHasOn(cat);
		}
		maps[cat] = map;
		return map;
	}

	private static bool GameHasOn(int cat)
	{
		var all = new Il2CppSystem.Collections.Generic.List<ControllerMap>();
		Player.controllers.maps.GetAllMaps(all);
		for (int i = 0; i < all.Count; i++)
		{
			ControllerMap m = all[i];
			if (m != null && m.categoryId == cat && m.controllerType != ControllerType.Custom && m.enabled)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>Whether the game has a context switched on (null = not known yet).</summary>
	public static bool? ContextOn(string name)
	{
		if (!Ready || !contextIds.TryGetValue(name, out int cat) || !maps.TryGetValue(cat, out var map) || map == null)
		{
			return null;
		}
		try
		{
			return map.enabled;
		}
		catch
		{
			return null;
		}
	}

	/// <summary>The game resets (Return to title, KeepOnReset): it destroys Rewired and makes a new one, so our
	/// controller, its maps and the player go with the old one. Drop them; Tick makes them again once the new Rewired
	/// is up (not on the old one, which is still ready until the reset destroys it).</summary>
	public static void Drop()
	{
		try
		{
			if (feedDelegate != null && ReInput.isReady)
			{
				ReInput.remove_InputSourceUpdateEvent(feedDelegate);
			}
		}
		catch
		{
		}
		feedDelegate = null;
		pad = null;
		Player = null;
		built = false;
		failed = false;
		maps.Clear();
		actionIds.Clear();
		contextIds.Clear();
		droppedReInput = madeOnReInput;
		tryAt = 0f;
		Plugin.L.LogInfo("Game input: the game resets - the VR controller is made again with the new Rewired");
	}

	// Rewired asks its input sources for their values: hand it ours
	private static void Feed()
	{
		if (pad == null || !built)
		{
			return;
		}
		try
		{
			Compute();
			for (int i = 0; i < 4; i++)
			{
				pad.SetAxisValue(i, axis[i]);
			}
			for (int id = 5; id < button.Length; id++)
			{
				if (id != 24)
				{
					pad.SetButtonValueById(id, button[id]);
				}
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 5)
			{
				Plugin.L.LogWarning("Game input: " + ex.Message);
			}
		}
	}

	private static void Set(Layouts.El el, bool on)
	{
		button[(int)el] |= on;
	}

	private static void Compute()
	{
		int f = Time.frameCount;
		if (f == computedFrame)
		{
			return;
		}
		computedFrame = f;
		Array.Copy(button, prevButton, button.Length);
		Array.Clear(button, 0, button.Length);
		Array.Clear(axis, 0, axis.Length);
		ComputeInto();
		// A button still held from a menu (e.g. the one that picked a tool on the wheel) must not reach the
		// gameplay controls when the menu closes, or the other way round: it counts only after it is let go.
		bool menuNow = VRRig.Ready && Game.InMenu;
		if (menuNow != wasMenu)
		{
			wasMenu = menuNow;
			Array.Copy(button, latched, button.Length);
		}
		for (int i = 0; i < button.Length; i++)
		{
			if (latched[i])
			{
				latched[i] = button[i];
				button[i] = false;
			}
		}
		anyDown = false;
		for (int i = 0; i < button.Length; i++)
		{
			anyDown |= button[i] && !prevButton[i];
		}
	}

	private static void ComputeInto()
	{
		if (!VRRig.Ready)
		{
			return;
		}
		float now = Time.unscaledTime;
		bool calibrating = ItemCalibration.Active || ItemCalibration.HoldUntilRelease || FingerEditor.HoldUntilRelease;
		if (SettingsMenu.Open || SettingsMenu.HoldUntilRelease || ItemCalibration.Active || BodyCalibration.Active || FingerEditor.Active || HeldItem.FloatEditing)
		{
			return;
		}
		bool menu = Game.InMenu;
		bool frame = Controls.Frame;

		// sticks
		Vector2 move = Controls.Stick(Hand.Off);
		Vector2 look = Controls.Stick(Hand.Main);
		if (menu && !Game.BuildMode && Plugin.MenuStickSteps.Value)
		{
			move = new Vector2(Step(move.x, ref stepX, ref stepNextX, now), Step(move.y, ref stepY, ref stepNextY, now));
		}
		else if (!menu && (Game.FirstPerson || Game.DioramaView) && !ToolRing.WheelOpen)
		{
			move = TowardsView(move);
		}
		Vector2 right = Vector2.zero;
		if (!menu && Game.DioramaView)
		{
			// the diorama uses the right stick itself (turn / zoom the table)
		}
		else if (menu || Game.BuildMode || !Game.FirstPerson || Plugin.RightStickInGameplay.Value)
		{
			right = look;
		}
		else if (Game.Driving && Plugin.AimWithHand.Value && (Plugin.AimStickWhen.Value == "Always" || Controls.Held(Hand.Main, Btn.Trigger) || Controls.Held(Hand.Off, Btn.Trigger)))
		{
			right = Game.AimStickValue;
		}
		axis[0] = move.x;
		axis[1] = move.y;
		axis[2] = right.x;
		axis[3] = right.y;
		if (calibrating)
		{
			return;
		}

		// face buttons
		Set(Layouts.El.A, Controls.Held(Hand.Main, Btn.Primary));
		Set(Layouts.El.B, Controls.Held(Hand.Main, Btn.Secondary));
		if (frame)
		{
			Set(Layouts.El.X, Controls.Held(Hand.Off, Btn.Primary));
			Set(Layouts.El.Y, Controls.Held(Hand.Off, Btn.Secondary));
		}
		else
		{
			TapOrHold(0, Controls.Held(Hand.Off, Btn.Primary), Layouts.El.X, Layouts.El.View, now);
			TapOrHold(1, Controls.Held(Hand.Off, Btn.Secondary), Layouts.El.Y, Layouts.El.Menu, now);
		}
		// a hand holding the backpack keeps its trigger (it lets the bag float)
		Set(Layouts.El.LeftTrigger, Controls.Held(Hand.Off, Btn.Trigger) && !Backpack.OwnsHand(Hand.Off));
		Set(Layouts.El.RightTrigger, Controls.Held(Hand.Main, Btn.Trigger) && !Backpack.OwnsHand(Hand.Main));

		// stick clicks: both together open the VR settings menu, main grip + main click switches the view
		bool l3 = Controls.Held(Hand.Off, Btn.StickClick);
		bool r3 = Controls.Held(Hand.Main, Btn.StickClick);
		if (l3 && r3)
		{
			bothClicks = true;
		}
		else if (!l3 && !r3)
		{
			bothClicks = false;
		}
		if (!bothClicks)
		{
			Set(Layouts.El.LeftStickClick, l3);
			Set(Layouts.El.RightStickClick, r3 && !Controls.Held(Hand.Main, Btn.Grip));
		}

		// d-pad, bumpers, Menu, View (Steam Frame, Steam pad, the Quest's Menu button)
		int ex = Controls.ExtraHeld;
		Set(Layouts.El.DpadUp, (ex & Extra.DpadUp) != 0);
		Set(Layouts.El.DpadDown, (ex & Extra.DpadDown) != 0);
		Set(Layouts.El.DpadLeft, (ex & Extra.DpadLeft) != 0);
		Set(Layouts.El.DpadRight, (ex & Extra.DpadRight) != 0);
		Set(Layouts.El.LeftBumper, (ex & Extra.LeftBumper) != 0);
		Set(Layouts.El.RightBumper, (ex & Extra.RightBumper) != 0);
		Set(Layouts.El.Menu, (ex & Extra.Menu) != 0);
		Set(Layouts.El.View, (ex & Extra.View) != 0);

		// Quest / Index in menus: right stick left / right = previous / next tab
		if (!frame && menu)
		{
			float x = look.x;
			tabDir = x < -0.6f ? -1 : x > 0.6f ? 1 : Mathf.Abs(x) < 0.4f ? 0 : tabDir;
			Set(Layouts.El.TabPrev, tabDir < 0);
			Set(Layouts.El.TabNext, tabDir > 0);
		}
		else
		{
			tabDir = 0;
		}

		// the mod's own ways to act
		Set(Layouts.El.ToolUse, !menu && (ToolSwing.InjectX || ToolCast.HoldX));
		Set(Layouts.El.PointerUse, Gestures.TalkPulse);
	}

	// Quest / Index X and Y: a short press is the button itself (sent when let go), a long press is View / Menu
	private static void TapOrHold(int i, bool held, Layouts.El tap, Layouts.El hold, float now)
	{
		if (held)
		{
			if (pressStart[i] < 0f)
			{
				pressStart[i] = now;
				longFired[i] = false;
			}
			if (now - pressStart[i] >= LongPress)
			{
				longFired[i] = true;
				Set(hold, true);
			}
		}
		else if (pressStart[i] >= 0f)
		{
			if (!longFired[i])
			{
				tapUntil[i] = now + TapPulse;
			}
			pressStart[i] = -1f;
		}
		Set(tap, now < tapUntil[i]);
	}

	// Menus: the stick moves one item, then repeats slowly while held
	private static float Step(float v, ref int dir, ref float due, float now)
	{
		int d = v > 0.6f ? 1 : v < -0.6f ? -1 : Mathf.Abs(v) < 0.4f ? 0 : dir;
		if (d == 0)
		{
			dir = 0;
			return 0f;
		}
		if (d != dir)
		{
			dir = d;
			due = now + Plugin.MenuRepeatDelay.Value;
			return d;
		}
		if (now >= due)
		{
			due = now + Plugin.MenuRepeatRate.Value;
			return d;
		}
		return 0f;
	}

	// First person: "forward" on the move stick is where you look (or where a hand points), turned into the game
	// camera's frame
	private static Vector2 TowardsView(Vector2 stick)
	{
		VRRig rig = VRRig.I;
		if (rig == null || !rig.TrackingValid || !Game.GameYawKnown || stick == Vector2.zero)
		{
			return stick;
		}
		string mode = Plugin.MoveDirection.Value;
		float yaw = mode == "OffHand" ? rig.OffAim.eulerAngles.y : mode == "Aim" ? rig.MainAim.eulerAngles.y : rig.HeadYaw;
		float a = Mathf.DeltaAngle(Game.GameYaw, yaw) * Mathf.Deg2Rad;
		float c = Mathf.Cos(a);
		float s = Mathf.Sin(a);
		return new Vector2(stick.x * c + stick.y * s, stick.y * c - stick.x * s);
	}
}
