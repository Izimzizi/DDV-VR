using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;

namespace DDVVR;

/// <summary>
/// The in-game VR settings menu: a sidebar of sections on the left, the chosen section's settings on the right.
/// Opens / closes with both stick clicks (or the original Y + left stick click hold).
/// Sidebar: up/down picks a section, right / A / trigger enters it. Page: up/down picks a setting, left/right
/// changes it, A / trigger toggles or runs it, B goes back to the sidebar (B on the sidebar closes).
/// The bumpers (Steam Frame) or the grips (other controllers) switch sections from anywhere.
/// </summary>
internal static class SettingsMenu
{
	private class Item
	{
		public int Section;

		public string Label;

		public string Header;

		public string Help;

		public Func<string> Value;

		public Action<int> Change;

		public Action Activate;
	}

	private static readonly string[] Sections = new string[10]
	{
		"General", "View", "First person", "Controls", "Hands", "Tools", "Watch & wheel", "Screen", "Picture", "Eye matching"
	};

	private const int SecGeneral = 0;

	private const int SecView = 1;

	private const int SecFirstPerson = 2;

	private const int SecControls = 3;

	private const int SecHands = 4;

	private const int SecTools = 5;

	private const int SecWatch = 6;

	private const int SecScreen = 7;

	private const int SecPicture = 8;

	private const int SecEyes = 9;

	private const int PageLines = 15;

	public static bool Open;

	public static bool WaitRelease;

	private static readonly List<Item> items = new List<Item>();

	private static int curSection;

	private static int buildSection;

	// selected item (index into items, always inside curSection)
	private static int sel;

	// true = the page has the focus, false = the sidebar
	private static bool inPage;

	private static float comboSince = -1f;

	private static float sticksSince = -1f;

	private static bool sticksFired;

	private static float nextRepeatY;

	private static float nextRepeatX;

	private static bool comboFired;

	private static int lastDirY;

	private static int lastDirX;

	private static int prevXButtons;

	private static GameObject canvasGo;

	private static Text pageTitle;

	private static Text pageCount;

	private static Text labels;

	private static Text values;

	private static Text help;

	private static Text hint;

	private static Image[] tabBg;

	private static Text[] tabText;

	private static Font cachedFont;

	private static void Build()
	{
		items.Clear();

		Page(SecGeneral);
		Bool("Left handed", Plugin.LeftHanded, "Aim / point with the left hand, walk with the right stick.");
		Act("Re-centre view", () =>
		{
			VRRig.I?.RequestRecenter(full: true);
		}, "Also: hold both stick clicks. Seated: takes how far you are lifted again; the diorama goes back to the character.");
		Bool("Skip startup logos / intro video", Plugin.SkipIntros, "Takes effect the next time the game starts.");
		Bool("Hear from your head", Plugin.HearFromHead, "Sounds come from around you as you turn your head. Off = from the game's camera.");

		Page(SecView);
		Choice("View", Plugin.ViewMode, "Diorama = the valley as a model on a table in front of you. FirstPerson = you are the character.");
		Num("Diorama: starting scale", Plugin.DioramaScale, 2f, Diorama.MinScale, Diorama.MaxScale, "0", "Game metres per real metre (bigger = a smaller model). Zoom while playing: both grips or the right stick.");
		Num("Diorama: table top above floor (m)", Plugin.DioramaTableTop, 0.05f, 0.2f, 1.8f, "0.##");
		Num("Diorama: table distance (m)", Plugin.DioramaTableDistance, 0.05f, 0f, 1.5f, "0.##");

		Page(SecFirstPerson);
		Add(new Item
		{
			Label = "Measure your height",
			Help = "Stand up straight (Seated off), look ahead and press: your eye height above the floor is stored. Playing seated: type it below instead.",
			Value = () => VRRig.MeasureResult,
			Activate = () => VRRig.I?.MeasureHeight()
		});
		Num("Your eye height (m)", Plugin.YourEyeHeight, 0.01f, 0f, 2.3f, "0.00", "Standing, above the floor (0 = not measured: 1.60).");
		Bool("Seated", Plugin.Seated, "You play sitting: you are lifted to your standing eye height (taken when you switch this on or re-centre).");
		Bool("Match the character's size", Plugin.MatchCharacterSize, "The world is scaled so your eyes are at the character's eyes (your floor on its feet). Off = life size.");
		Bool("Body faces where you look", Plugin.BodyFacesHead, "Off = the character turns to the walking direction, as in the game.");
		Bool("Hide body", Plugin.HideBodyInFirstPerson, "So you don't look out of the character's head.");
		Bool("Full body", Plugin.FullBody, "See your whole body (not the head): its arms reach your controllers, it leans and crouches with you. Tools stay in your tools hand.");
		Act("  Calibrate body (T-pose) ...", () =>
		{
			Close();
			BodyCalibration.Start();
		}, "Arms straight out to the sides, hold both triggers for 2 s, let go to save: your arm length and shoulders for the full body.");
		Bool("Room scale", Plugin.RoomScale, "Walk around your room and the character comes with you (where it can walk).");

		Page(SecControls);
		Head("Turning / walking (first person)");
		Bool("Snap turn", Plugin.SnapTurn, "Off = smooth turn.");
		Num("Snap turn angle", Plugin.SnapTurnAngle, 15f, 15f, 90f, "0");
		Num("Smooth turn speed", Plugin.SmoothTurnSpeed, 15f, 30f, 360f, "0");
		Choice("Turn vignette", Plugin.TurnVignette, "First person: the edges of the view darken while you turn with the stick.");
		Choice("Walk direction", Plugin.MovementDirection, "Head = where you look, OffHand = where the left controller points, Aim = where the right controller points.");
		Head("Buttons");
		Bool("Gestures", Plugin.GesturesOn, "Over the shoulder + grip = inventory, wave / clap = emote, look at your wrist = watch.");
		Bool("Watch shows only on a wrist look", Plugin.WristHud);

		Page(SecHands);
		{
			Bool("  tools float in front - grip to take", Plugin.GrabTools, "A tool you pick floats in front of you; grip near it to take it. Off = it sits in the character's hand.");
			Choice("  tools in which hand", Plugin.ToolsHand);
			Act("  Calibrate left hand ...", () =>
			{
				Close();
				ItemCalibration.StartHand(leftController: true);
			}, "Right grip = grab and move it, A = save, B = default, right stick click = cancel.");
			Act("  Calibrate right hand ...", () =>
			{
				Close();
				ItemCalibration.StartHand(leftController: false);
			}, "Left grip = grab and move it, A = save, B = default, right stick click = cancel.");
			Act("  Adjust finger poses ...", () =>
			{
				Close();
				FingerEditor.Start();
			}, "Make the pose with your other hand. Tools-hand stick = bend / sideways, grip + stick = roll, trigger + stick = move the joint (up / down along the finger, left / right toward the palm), A / B = next / previous joint, trigger + A = reset joint, stick click = save, trigger + B = cancel.");
		}

		Page(SecTools);
		Bool("Item plays the game's animation", Plugin.ItemAnimDetach, "While used (watering, digging...) the item leaves your hand, plays the game's animation, then comes back.");
		Head("Pickaxe / shovel");
		Bool("Swing to use", Plugin.PhysicalSwing);
		Num("  swing speed needed (m/s)", Plugin.SwingSpeed, 0.25f, 1f, 6f);
		Bool("Hit where the tool head is", Plugin.AimWithTool, "Off = in front of the character, as in the game.");
		Head("Watering can");
		Bool("Tilt to water", Plugin.PhysicalPour);
		Head("Fishing");
		Bool("Rod back + fling to cast, pull up to hook", Plugin.PhysicalCast);
		Num("  cast speed needed (m/s)", Plugin.CastSpeed, 0.25f, 0.5f, 6f);
		Num("  hook / reel pull speed needed (m/s)", Plugin.YankSpeed, 0.25f, 0.5f, 6f);
		{
			Bool("Grip the reel with your other hand, crank", Plugin.TwoHandedReel, "Needs 'tools float in front' (Hands).");
			Num("  crank needed (degrees)", Plugin.ReelCrankDegrees, 30f, 30f, 720f, "0");
		}

		Page(SecWatch);
		Bool("Watch on your wrist", Plugin.Watch, "Time, energy and currencies on the back of your off-hand wrist; quest and pop-ups over it.");
		Num("  watch size (m)", Plugin.WatchSize, 0.005f, 0.03f, 0.15f, "0.000");
		Vec("  out of the wrist", Plugin.WatchOffset, 0, 0.005f);
		Vec("  along the arm", Plugin.WatchOffset, 2, 0.01f);
		Head("In your hand");
		Bool("Inventory, map, journal in your hand", Plugin.HandMenus, "Held in your off hand: a backpack, a paper map, a book.");
		Num("  their width (m)", Plugin.HandMenuWidth, 0.05f, 0.2f, 1f, "0.00");
		Head("Tool wheel");
		Bool("Real tools in a ring", Plugin.ToolRing, "Hold the tool button: your tools float around your hand; reach into one to pick it.");
		Num("  ring size (m)", Plugin.ToolRingRadius, 0.01f, 0.06f, 0.3f, "0.00");
		Num("  tool size (m)", Plugin.ToolRingModelSize, 0.005f, 0.03f, 0.15f, "0.000");
		Num("  purple cloud size", Plugin.ToolCloudScale, 0.1f, 0.1f, 3f);

		Page(SecScreen);
		Head("Menu panel");
		Bool("Press menus with a finger", Plugin.TouchMenus, "Push a fingertip into the panel to press; drag to scroll. Stick and buttons work as well.");
		Num("  panel distance (m)", Plugin.PanelDistance, 0.05f, 0.25f, 1.5f);
		Num("  panel width (m)", Plugin.PanelWidth, 0.05f, 0.3f, 2f);
		Num("  panel height", Plugin.PanelHeight, 0.05f, -1f, 0.5f);
		Head("HUD screen (no menu open)");
		Num("  distance (m)", Plugin.UIDistance, 0.1f, 0.5f, 4f);
		Num("  width (m)", Plugin.UIWidth, 0.1f, 0.4f, 4f);
		Num("  height", Plugin.UIHeightOffset, 0.05f, -1f, 1f);
		Bool("Menus stay in first person", Plugin.MenusInFirstPerson, "Map, quest log, settings... open in front of you without leaving first person.");
		Head("Title screen");
		Bool("Title screen room", Plugin.MenuTheater, "Before the game world: a quiet room with a big fixed screen.");
		Num("  big screen distance (m)", Plugin.TheaterScreenDistance, 0.25f, 1f, 10f);
		Num("  big screen width (m)", Plugin.TheaterScreenWidth, 0.25f, 1f, 12f);
		Head("Prompts");
		Bool("Prompts float in the world", Plugin.WorldPrompts, "Interact buttons, progress circles, speech hang over what they belong to, when it is near you or you look at it.");
		Num("  prompt size", Plugin.WorldPromptSize, 0.0001f, 0.0001f, 0.005f, "0.####");
		Num("  show within (game units)", Plugin.PromptNear, 0.5f, 0f, 30f, "0.0");
		Bool("VR button pictures", Plugin.VRButtonPictures, "Button prompts show your VR controller's buttons. Off: Xbox pictures.");

		Page(SecPicture);
		Bool("Post processing", Plugin.PostProcessing, "The game's colour grading, bloom...");
		Choice("Anti-aliasing", Plugin.AntiAliasing, "Smooths jagged edges. MSAA = steadiest in VR, costs GPU (more samples, more cost). FXAA / SMAA = cheap blur pass, needs post processing. TAA = temporal, also smooths leaves, a little soft; may smear a little on fast moves. DLAA = NVIDIA DLSS, temporal and sharper (RTX cards). DLSS Quality / Balanced / Performance = drawn smaller and upscaled by DLSS: faster, softer. Auto = the game's preset.");
		Choice("DLSS preset", Plugin.DlssPreset, "DLAA and DLSS modes: which DLSS model. Default = DLSS's choice (K). J = like K, a little less ghosting, a little more flicker. L / M = lighter models. F = the older CNN model (deprecated). Applies at once.");
		Choice("UI anti-aliasing", Plugin.UiAntiAliasing, "Separate = the UI is laid over the world after its anti-aliasing, so TAA / DLAA don't smear it and FXAA / SMAA don't blur its text (world icons then show through walls). SameAsWorld = as before. Auto = Separate with FXAA, SMAA, TAA or DLAA.");
		Bool("No depth-of-field blur", Plugin.NoDepthOfField);
		Bool("No fog / haze", Plugin.NoFog);
		Choice("Smart cull (small far objects)", Plugin.SmartCull, "Hides small objects far away; buildings, ground and trees stay. Auto = only as much as the frame rate needs, up to the size below.");
		Num("  smart cull size (deg)", Plugin.SmartCullSize, 0.25f, 0.25f, 5f, "0.##", "Objects that look smaller than this are hidden past 25 m (Auto: at most this).");
		Bool("Occlusion culling (objects behind others)", Plugin.OcclusionCulling, "The game's own skipping of hidden objects. Off only to test what it saves.");
		Num("Cull distance (m, 0 = off)", Plugin.CullDistance, 25f, 0f, 300f, "0", "The eyes stop drawing objects past this distance (Ultra Low uses 75 m). Less work per eye.");
		Bool("Extra lights (lamps...)", Plugin.ExtraLights, "Off = only the sun lights the world. Less work per eye.");
		Num("Shadow layers (0 = game)", Plugin.MaxShadowCascades, 1f, 0f, 4f, "0", "At most this many sun shadow layers; each is drawn for both eyes. Fewer = less work, coarser far shadows.");
		Bool("Unity frame limiter", Plugin.UnityFrameLimiter, "Off = only the VR runtime paces the frames. Try off if the view judders.");

		Page(SecEyes);
		Bool("Match shadows in both eyes", Plugin.MatchEyeShadows);
		Num("Detail distance (x game)", Plugin.DetailDistance, 0.25f, 1f, 6f, "0.##", "Models keep their detailed version further away, so they don't switch differently in each eye nearby.");
		Bool("Match grass / sky / fog in both eyes", Plugin.MatchEyeEffects);
		Num("  grass distance (x game)", Plugin.GrassDistance, 0.25f, 0.5f, 4f);
		Bool("  sky / fog noise", Plugin.SkyNoise);
		// the game's own render passes, each on / off (to find one that looks different in each eye)
		Head("Game render passes (testing)");
		HashSet<string> passNames = new HashSet<string>();
		foreach (UnityEngine.Rendering.Universal.ScriptableRendererFeature f in RenderFix.Features)
		{
			if (f == null || f.WasCollected || !passNames.Add(f.name))
			{
				continue;
			}
			UnityEngine.Rendering.Universal.ScriptableRendererFeature feat = f;
			Action toggle = () =>
			{
				Set(() =>
				{
					RenderFix.Toggle(feat);
				});
			};
			Add(new Item
			{
				Label = "  " + feat.name,
				Value = () => RenderFix.IsOff(feat) ? "off" : "ON",
				Change = (int d) => toggle(),
				Activate = toggle,
				Help = "Switch a game pass off to see whether it is the one that looks different in each eye. Not saved."
			});
		}

		if (sel >= items.Count || items[sel].Header != null || items[sel].Section != curSection)
		{
			sel = FirstSelectable(curSection);
		}
	}

	public static Font UIFont()
	{
		if (cachedFont != null && !cachedFont.WasCollected)
		{
			return cachedFont;
		}
		Font font = null;
		try
		{
			font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
		}
		catch
		{
		}
		if (font == null)
		{
			try
			{
				font = Resources.GetBuiltinResource<Font>("Arial.ttf");
			}
			catch
			{
			}
		}
		if (font == null)
		{
			try
			{
				foreach (Text item in UnityEngine.Object.FindObjectsByType<Text>(FindObjectsSortMode.None))
				{
					if (item != null && item.font != null)
					{
						font = item.font;
						break;
					}
				}
			}
			catch
			{
			}
			if (font == null)
			{
				try
				{
					Il2CppArrayBase<Font> il2CppArrayBase = Resources.FindObjectsOfTypeAll<Font>();
					if (il2CppArrayBase != null && il2CppArrayBase.Length > 0)
					{
						font = il2CppArrayBase[0];
					}
				}
				catch
				{
				}
			}
		}
		if (font == null)
		{
			try
			{
				font = Font.CreateDynamicFontFromOSFont("Arial", 32);
			}
			catch
			{
			}
		}
		cachedFont = font;
		return font;
	}

	private static void Page(int section)
	{
		buildSection = section;
	}

	private static void Add(Item it)
	{
		it.Section = buildSection;
		items.Add(it);
	}

	private static void Head(string h)
	{
		Add(new Item
		{
			Header = h
		});
	}

	private static void Info(string label, Func<string> value)
	{
		Add(new Item
		{
			Label = label,
			Value = value,
			Change = (int d) =>
			{
			}
		});
	}

	private static void Vec(string label, ConfigEntry<string> e, int idx, float step)
	{
		Add(new Item
		{
			Label = label,
			Value = () => Plugin.Vec(e.Value)[idx].ToString("0.##", CultureInfo.InvariantCulture),
			Change = (int d) =>
			{
				Set(() =>
				{
					Vector3 vector = Plugin.Vec(e.Value);
					vector[idx] = (float)Math.Round((vector[idx] + (float)d * step) / step) * step;
					e.Value = vector.x.ToString("0.###", CultureInfo.InvariantCulture) + "," + vector.y.ToString("0.###", CultureInfo.InvariantCulture) + "," + vector.z.ToString("0.###", CultureInfo.InvariantCulture);
				});
			}
		});
	}

	private static void Bool(string label, ConfigEntry<bool> e, string helpText = null)
	{
		Action flip = () =>
		{
			Set(() =>
			{
				e.Value = !e.Value;
			});
		};
		Add(new Item
		{
			Label = label,
			Help = helpText,
			Value = () => (!e.Value) ? "off" : "ON",
			Change = (int d) => flip(),
			Activate = flip
		});
	}

	private static void Num(string label, ConfigEntry<float> e, float step, float min, float max, string fmt = "0.##", string helpText = null)
	{
		Add(new Item
		{
			Label = label,
			Help = helpText,
			Value = () => e.Value.ToString(fmt, CultureInfo.InvariantCulture),
			Change = (int d) =>
			{
				Set(() =>
				{
					e.Value = Mathf.Clamp((float)Math.Round((e.Value + (float)d * step) / step) * step, min, max);
				});
			}
		});
	}

	private static void Choice(string label, ConfigEntry<string> e, string helpText = null)
	{
		string[] opts = null;
		try
		{
			if (e.Description.AcceptableValues is AcceptableValueList<string> acceptableValueList)
			{
				opts = acceptableValueList.AcceptableValues;
			}
		}
		catch
		{
		}
		if (opts == null || opts.Length == 0)
		{
			return;
		}
		Action<int> cycle = (int d) =>
		{
			int i = Array.IndexOf(opts, e.Value);
			i = (((i >= 0) ? (i + d) : 0) % opts.Length + opts.Length) % opts.Length;
			Set(() =>
			{
				e.Value = opts[i];
			});
		};
		Add(new Item
		{
			Label = label,
			Help = helpText,
			Value = () => e.Value,
			Change = cycle,
			Activate = () =>
			{
				cycle(1);
			}
		});
	}

	private static void Act(string label, Action a, string helpText = null)
	{
		Add(new Item
		{
			Label = label,
			Help = helpText,
			Activate = a
		});
	}

	private static void Set(Action a)
	{
		try
		{
			a();
			Plugin.NoteOwnSave();
			string label = (sel < items.Count) ? items[sel].Label : null;
			Build();
			int again = items.FindIndex(it => it.Section == curSection && it.Label == label);
			if (again >= 0)
			{
				sel = again;
			}
			Controls.Haptic(Hand.Main, 0.25f, 0.03f);
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Setting change failed: " + ex.Message);
		}
	}

	public static void Tick()
	{
		if (!VRRig.Ready)
		{
			return;
		}
		if (WaitRelease && !Controls.Held(Hand.Main, Btn.Secondary) && !Controls.Held(Hand.Main, Btn.Primary) && !Controls.Held(Hand.Off, Btn.Secondary) && !Controls.Held(Hand.Off, Btn.StickClick) && !Controls.Held(Hand.Main, Btn.StickClick) && !Controls.Held(Hand.Main, Btn.Trigger))
		{
			WaitRelease = false;
		}
		// Both stick clicks: a short click opens / closes the menu, holding them ~0.8 s re-centres the view.
		bool both = Controls.Held(Hand.Main, Btn.StickClick) && Controls.Held(Hand.Off, Btn.StickClick);
		if (both)
		{
			if (sticksSince < 0f)
			{
				sticksSince = Time.unscaledTime;
				sticksFired = false;
			}
			else if (!sticksFired && Time.unscaledTime - sticksSince > 0.8f)
			{
				sticksFired = true;
				VRRig.I?.RequestRecenter(full: true);
				Controls.Haptic(Hand.Main, 0.6f, 0.1f);
				Controls.Haptic(Hand.Off, 0.6f, 0.1f);
			}
		}
		else if (sticksSince >= 0f && !Controls.Held(Hand.Main, Btn.StickClick) && !Controls.Held(Hand.Off, Btn.StickClick))
		{
			sticksSince = -1f;
			if (!sticksFired && !ItemCalibration.Active)
			{
				Toggle();
			}
		}
		// The original Y + left stick click hold still opens / closes it too.
		if (!Controls.Held(Hand.Off, Btn.Secondary) || !Controls.Held(Hand.Off, Btn.StickClick))
		{
			comboSince = -1f;
			comboFired = false;
		}
		else if (comboSince < 0f)
		{
			comboSince = Time.unscaledTime;
		}
		else if (!comboFired && Time.unscaledTime - comboSince > 1.7f)
		{
			comboFired = true;
			sticksSince = -1f;
			Toggle();
		}
		int xb = FrameControls.Buttons;
		int xbDown = xb & ~prevXButtons;
		prevXButtons = xb;
		if (!Open)
		{
			return;
		}
		if (canvasGo == null || labels == null)
		{
			Open = false;
			return;
		}
		if (Controls.Pressed(Hand.Main, Btn.Secondary))
		{
			if (inPage)
			{
				inPage = false;
				Controls.Haptic(Hand.Main, 0.2f, 0.02f);
			}
			else
			{
				Close();
				return;
			}
		}
		// Section switching from anywhere: the bumpers on the Steam Frame (its grips are kept for VR grabbing),
		// the grips on other controllers (they are LB / RB there).
		int tab = 0;
		if (FrameControls.FrameActive)
		{
			if ((xbDown & 0x100) != 0)
			{
				tab = -1;
			}
			else if ((xbDown & 0x200) != 0)
			{
				tab = 1;
			}
		}
		else if (Controls.Pressed(Hand.Off, Btn.Grip))
		{
			tab = -1;
		}
		else if (Controls.Pressed(Hand.Main, Btn.Grip))
		{
			tab = 1;
		}
		if (tab != 0)
		{
			SwitchSection(curSection + tab, inPage);
		}
		Vector2 stick = Controls.Stick(Hand.Main);
		// either stick or the d-pad (Steam Frame) navigates
		if (stick.sqrMagnitude < Controls.Stick(Hand.Off).sqrMagnitude)
		{
			stick = Controls.Stick(Hand.Off);
		}
		int dirY = ((stick.y > 0.6f) ? (-1) : ((stick.y < -0.6f) ? 1 : 0));
		int dirX = ((stick.x > 0.6f) ? 1 : ((stick.x < -0.6f) ? (-1) : 0));
		if ((xb & 0x1) != 0)
		{
			dirY = -1;
		}
		else if ((xb & 0x2) != 0)
		{
			dirY = 1;
		}
		if ((xb & 0x4) != 0)
		{
			dirX = -1;
		}
		else if ((xb & 0x8) != 0)
		{
			dirX = 1;
		}
		bool activate = Controls.Pressed(Hand.Main, Btn.Primary) || Controls.Pressed(Hand.Main, Btn.Trigger);
		if (!inPage)
		{
			if (Repeat(dirY, ref lastDirY, ref nextRepeatY))
			{
				SwitchSection(curSection + dirY, page: false);
			}
			bool enter = Repeat(dirX, ref lastDirX, ref nextRepeatX) && dirX > 0;
			if ((enter || activate) && FirstSelectable(curSection) >= 0)
			{
				inPage = true;
				sel = FirstSelectable(curSection);
				Controls.Haptic(Hand.Main, 0.2f, 0.02f);
			}
		}
		else
		{
			if (Repeat(dirY, ref lastDirY, ref nextRepeatY))
			{
				sel = NextSelectable(sel, dirY);
			}
			if (Repeat(dirX, ref lastDirX, ref nextRepeatX) && sel >= 0 && sel < items.Count)
			{
				items[sel].Change?.Invoke(dirX);
			}
			if (activate && sel >= 0 && sel < items.Count)
			{
				Item item = items[sel];
				if (item.Activate != null)
				{
					item.Activate();
				}
				else
				{
					item.Change?.Invoke(1);
				}
			}
		}
		if (Open)
		{
			Render();
		}
	}

	private static void SwitchSection(int to, bool page)
	{
		int n = Sections.Length;
		curSection = (to % n + n) % n;
		sel = FirstSelectable(curSection);
		inPage = page && sel >= 0;
		Controls.Haptic(Hand.Main, 0.15f, 0.02f);
	}

	private static bool Repeat(int dir, ref int last, ref float next)
	{
		float unscaledTime = Time.unscaledTime;
		if (dir == 0)
		{
			last = 0;
			return false;
		}
		if (dir != last)
		{
			last = dir;
			next = unscaledTime + 0.4f;
			return true;
		}
		if (unscaledTime >= next)
		{
			next = unscaledTime + 0.12f;
			return true;
		}
		return false;
	}

	private static int FirstSelectable(int section)
	{
		for (int i = 0; i < items.Count; i++)
		{
			if (items[i].Section == section && items[i].Header == null)
			{
				return i;
			}
		}
		return -1;
	}

	/// <summary>The next selectable item in the current section (wraps round inside it).</summary>
	private static int NextSelectable(int from, int dir)
	{
		int count = items.Count;
		for (int i = 1; i <= count; i++)
		{
			int num = ((from + dir * i) % count + count) % count;
			if (items[num].Header == null && items[num].Section == curSection)
			{
				return num;
			}
		}
		return from;
	}

	private static string Esc(string s)
	{
		return s.Replace("<", "‹").Replace(">", "›");
	}

	private static void Render()
	{
		for (int t = 0; t < Sections.Length; t++)
		{
			bool cur = t == curSection;
			tabBg[t].color = !cur ? new Color(1f, 1f, 1f, 0.06f) : (inPage ? new Color(0.2f, 0.45f, 0.6f, 0.55f) : new Color(0.3f, 0.7f, 0.95f, 0.85f));
			tabText[t].color = cur ? Color.white : new Color(0.78f, 0.8f, 0.85f);
			tabText[t].fontStyle = cur ? FontStyle.Bold : FontStyle.Normal;
		}
		pageTitle.text = Sections[curSection] + ((curSection == SecEyes) ? "  <size=26><color=#bbbbbb>(being tested)</color></size>" : "");
		List<int> page = new List<int>();
		int selRow = 0;
		int selectable = 0;
		int selNo = 0;
		for (int i = 0; i < items.Count; i++)
		{
			if (items[i].Section != curSection)
			{
				continue;
			}
			if (i == sel)
			{
				selRow = page.Count;
			}
			if (items[i].Header == null)
			{
				selectable++;
				if (i == sel)
				{
					selNo = selectable;
				}
			}
			page.Add(i);
		}
		int top = inPage ? Mathf.Clamp(selRow - PageLines / 2, 0, Mathf.Max(0, page.Count - PageLines)) : 0;
		int end = Mathf.Min(page.Count, top + PageLines);
		System.Text.StringBuilder lb = new System.Text.StringBuilder();
		System.Text.StringBuilder vb = new System.Text.StringBuilder();
		for (int r = top; r < end; r++)
		{
			Item item = items[page[r]];
			if (r > top)
			{
				lb.Append('\n');
				vb.Append('\n');
			}
			if (item.Header != null)
			{
				lb.Append("<color=#f0b848><b>").Append(Esc(item.Header)).Append("</b></color>");
				continue;
			}
			bool on = inPage && page[r] == sel;
			string v = (item.Value != null) ? Esc(item.Value()) : "";
			if (on)
			{
				lb.Append("<color=#7fe0ff><b>► ").Append(Esc(item.Label)).Append("</b></color>");
				if (v.Length > 0)
				{
					vb.Append("<color=#7fe0ff><b>◄  ").Append(v).Append("  ►</b></color>");
				}
			}
			else
			{
				lb.Append("    ").Append(Esc(item.Label));
				if (v.Length > 0)
				{
					vb.Append((v == "ON") ? "<color=#9be88a>" : ((v == "off") ? "<color=#9a9a9a>" : "<color=#ffffff>")).Append(v).Append("</color>");
				}
			}
		}
		labels.text = lb.ToString();
		values.text = vb.ToString();
		string more = ((top > 0) ? "▲ more   " : "") + ((end < page.Count) ? "▼ more" : "");
		pageCount.text = (inPage && selectable > 0) ? (more + "    " + selNo + " / " + selectable) : more;
		string h = (inPage && sel >= 0 && sel < items.Count) ? items[sel].Help : null;
		help.text = string.IsNullOrEmpty(h) ? "" : Esc(h);
		string sw = FrameControls.FrameActive ? "Bumpers" : "Grips";
		hint.text = inPage
			? ("Up/down: choose   Left/right: change   A / trigger: toggle / run   B: back to sections   " + sw + ": switch section")
			: ("Up/down: choose section   Right / A: open it   B: close   " + sw + ": switch section");
	}

	private static void Toggle()
	{
		if (Open)
		{
			Close();
		}
		else
		{
			Show();
		}
	}

	private static void Show()
	{
		try
		{
			if (canvasGo == null)
			{
				CreateCanvas();
			}
			if (!(canvasGo == null))
			{
				inPage = false;
				Build();
				Open = true;
				canvasGo.SetActive(value: true);
				ScreenPlace.Again();
				Render();
				Controls.Haptic(Hand.Off, 0.6f, 0.1f);
				Plugin.L.LogInfo("Settings menu opened");
			}
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Settings menu failed: " + ex.Message);
			Open = false;
		}
	}

	private static void Close()
	{
		Open = false;
		WaitRelease = true;
		if (canvasGo != null)
		{
			canvasGo.SetActive(value: false);
		}
		Controls.Haptic(Hand.Off, 0.4f, 0.05f);
	}

	private static GameObject Child(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
	{
		GameObject go = new GameObject(name);
		go.layer = 5;
		go.transform.SetParent(parent, worldPositionStays: false);
		RectTransform rt = go.AddComponent<RectTransform>();
		rt.anchorMin = anchorMin;
		rt.anchorMax = anchorMax;
		rt.offsetMin = offsetMin;
		rt.offsetMax = offsetMax;
		return go;
	}

	private static Text MakeText(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, int size, TextAnchor align, Font font)
	{
		Text t = Child(name, parent, anchorMin, anchorMax, offsetMin, offsetMax).AddComponent<Text>();
		t.font = font;
		t.fontSize = size;
		t.lineSpacing = 1.15f;
		t.supportRichText = true;
		t.color = Color.white;
		t.alignment = align;
		t.horizontalOverflow = HorizontalWrapMode.Overflow;
		t.verticalOverflow = VerticalWrapMode.Overflow;
		return t;
	}

	private static Image MakeImage(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color c)
	{
		Image img = Child(name, parent, anchorMin, anchorMax, offsetMin, offsetMax).AddComponent<Image>();
		img.color = c;
		return img;
	}

	private static void CreateCanvas()
	{
		if (VrScreen.Cam == null)
		{
			return;
		}
		canvasGo = new GameObject("DDVVR_SettingsMenu");
		UnityEngine.Object.DontDestroyOnLoad(canvasGo);
		canvasGo.layer = 5;
		Canvas canvas = canvasGo.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceCamera;
		canvas.worldCamera = VrScreen.Cam;
		canvas.planeDistance = 0.5f;
		canvas.sortingOrder = 32000;
		Font font = UIFont();
		Transform bg = MakeImage("Background", canvasGo.transform, new Vector2(0.1f, 0.04f), new Vector2(0.9f, 0.96f), Vector2.zero, Vector2.zero, new Color(0.03f, 0.03f, 0.06f, 0.9f)).transform;
		// title bar
		MakeText("Title", bg, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(36f, -78f), new Vector2(-36f, -14f), 40, TextAnchor.MiddleLeft, font).text = "<b>Disney Dreamlight Valley VR  -  settings</b>";
		MakeImage("TitleLine", bg, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(24f, -84f), new Vector2(-24f, -82f), new Color(1f, 1f, 1f, 0.25f));
		// sidebar: one button per section
		const float sideW = 300f;
		const float bodyTop = -104f;
		const float tabH = 58f;
		const float tabGap = 8f;
		tabBg = new Image[Sections.Length];
		tabText = new Text[Sections.Length];
		for (int i = 0; i < Sections.Length; i++)
		{
			float y = bodyTop - i * (tabH + tabGap);
			tabBg[i] = MakeImage("Tab" + i, bg, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, y - tabH), new Vector2(24f + sideW, y), new Color(1f, 1f, 1f, 0.06f));
			tabText[i] = MakeText("Label", tabBg[i].transform, Vector2.zero, Vector2.one, new Vector2(20f, 0f), new Vector2(-10f, 0f), 30, TextAnchor.MiddleLeft, font);
			tabText[i].text = Sections[i];
		}
		// divider between the sidebar and the page
		MakeImage("Divider", bg, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(sideW + 44f, 120f), new Vector2(sideW + 47f, -100f), new Color(1f, 1f, 1f, 0.25f));
		// the page
		float px = sideW + 70f;
		pageTitle = MakeText("PageTitle", bg, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(px, bodyTop - 56f), new Vector2(-36f, bodyTop), 36, TextAnchor.MiddleLeft, font);
		pageTitle.color = new Color(0.94f, 0.72f, 0.28f);
		pageTitle.fontStyle = FontStyle.Bold;
		pageCount = MakeText("PageCount", bg, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(px, bodyTop - 56f), new Vector2(-36f, bodyTop), 24, TextAnchor.MiddleRight, font);
		pageCount.color = new Color(0.7f, 0.7f, 0.7f);
		labels = MakeText("Labels", bg, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(px, 130f), new Vector2(-36f, bodyTop - 70f), 30, TextAnchor.UpperLeft, font);
		values = MakeText("Values", bg, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(px, 130f), new Vector2(-36f, bodyTop - 70f), 30, TextAnchor.UpperRight, font);
		// footer: help for the chosen setting, then the controls
		MakeImage("FooterLine", bg, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(24f, 110f), new Vector2(-24f, 112f), new Color(1f, 1f, 1f, 0.25f));
		help = MakeText("Help", bg, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(36f, 52f), new Vector2(-36f, 106f), 26, TextAnchor.MiddleLeft, font);
		help.color = new Color(0.85f, 0.9f, 1f);
		help.horizontalOverflow = HorizontalWrapMode.Wrap;
		hint = MakeText("Hint", bg, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(36f, 10f), new Vector2(-36f, 48f), 22, TextAnchor.MiddleLeft, font);
		hint.color = new Color(0.73f, 0.73f, 0.73f);
		canvasGo.SetActive(value: false);
		Plugin.L.LogInfo("Settings menu ready (font " + ((font != null) ? font.name : "none") + ")");
	}
}
