using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BepInEx.Configuration;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;

namespace DDVVR;

internal static class SettingsMenu
{
	private class Item
	{
		public string Label;

		public string Header;

		public Func<string> Value;

		public Action<int> Change;

		public Action Activate;
	}

	public static bool Open;

	public static bool WaitRelease;

	private static readonly List<Item> items = new List<Item>();

	private static int sel;

	private static float comboSince = -1f;

	private static float sticksSince = -1f;

	private static bool sticksFired;

	private static float nextRepeatY;

	private static float nextRepeatX;

	private static bool comboFired;

	private static int lastDirY;

	private static int lastDirX;

	private static GameObject canvasGo;

	private static Text text;

	private static Font cachedFont;

	private static void Build()
	{
		items.Clear();
		Head("View");
		Choice("View (hold right grip + right stick click 1.7 s)", Plugin.ViewMode);
		Num("Normal view zoom (smaller = closer)", Plugin.NormalViewZoom, 0.05f, 0.05f, 2f);
		Num("Normal view height", Plugin.NormalViewHeightOffset, 0.25f, -20f, 20f);
		Num("Normal view tilt (deg)", Plugin.NormalViewPitch, 5f, -30f, 80f, "0");
		Num("Build mode: view tilt (1 = like the game)", Plugin.BuildModeTilt, 0.1f, 0f, 1.5f);
		Bool("Build mode: plain gamepad controls", Plugin.BuildModeGamepad);
		Num("World scale (bigger = model / diorama look)", Plugin.WorldScale, 0.1f, 0.3f, 10f);
		Num("First person eye height offset", Plugin.EyeHeightOffset, 0.05f, -2f, 3f);
		Bool("First person: eye follows the head (off = fixed height)", Plugin.EyeFromHeadBone);
		Num("First person fixed eye height", Plugin.EyeHeight, 0.05f, 0.5f, 3f);
		Bool("First person: body faces where you look", Plugin.BodyFacesHead);
		Bool("Hide body in first person", Plugin.HideBodyInFirstPerson);
		Head("Turning / walking (first person)");
		Bool("Snap turn", Plugin.SnapTurn);
		Num("Snap turn angle", Plugin.SnapTurnAngle, 15f, 15f, 90f);
		Num("Smooth turn speed", Plugin.SmoothTurnSpeed, 15f, 30f, 360f);
		Choice("Walk direction", Plugin.MovementDirection);
		Bool("Left handed", Plugin.LeftHanded);
		Head("Hands");
		Bool("Character's own hands (off = VR hand models)", Plugin.CharacterHands);
		if (Plugin.CharacterHands.Value)
		{
			Bool("  tools float in front - grip near one to take it", Plugin.GrabTools);
			Choice("  tools in which hand", Plugin.ToolsHand);
			Act("  Calibrate left hand ... (right grip = grab and move it, A = save, B = default, right stick click = cancel)", () =>
			{
				Close();
				ItemCalibration.StartHand(leftController: true);
			});
			Act("  Calibrate right hand ... (left grip = grab and move it, A = save, B = default, right stick click = cancel)", () =>
			{
				Close();
				ItemCalibration.StartHand(leftController: false);
			});
			Bool("  fishing: grip the reel with your other hand and crank", Plugin.TwoHandedReel);
			Num("    crank needed (degrees)", Plugin.ReelCrankDegrees, 30f, 30f, 720f, "0");
		}
		else
		{
			Choice("  hand model", Plugin.HandModel);
			Choice("  hand look", Plugin.HandShader);
			Act("  Adjust hands ... (grip = grab the other hand, sticks = size, A = save, B = reset)", () =>
			{
				Close();
				HandModels.StartAdjust();
			});
			Bool("  swap hand shape", Plugin.SwapHandShape);
			Bool("  right hand mirrors left", Plugin.MirrorRightFromLeft);
			Bool("  first person: held item in your right hand", Plugin.WeaponInHand);
			Act("  Calibrate this item ... (left grip = grab and move it, A = save, B = default, right stick click = cancel)", () =>
			{
				Close();
				ItemCalibration.Start();
			});
			Item1("    item in hand now", () => (HeldItem.CurrentItem.Length <= 0) ? "(none)" : HeldItem.CurrentItem);
		}
		Bool("Item plays the game's animation when used", Plugin.ItemAnimDetach);
		Bool("Swing the pickaxe / shovel to use it", Plugin.PhysicalSwing);
		Num("  swing speed needed (m/s)", Plugin.SwingSpeed, 0.25f, 1f, 6f);
		Bool("Pickaxe / shovel hit where the tool head is", Plugin.AimWithTool);
		Bool("Tilt the watering can to water", Plugin.PhysicalPour);
		Bool("Fishing: rod back + fling to cast, pull up to hook", Plugin.PhysicalCast);
		Num("  cast speed needed (m/s)", Plugin.CastSpeed, 0.25f, 0.5f, 6f);
		Num("  hook / reel pull speed needed (m/s)", Plugin.YankSpeed, 0.25f, 0.5f, 6f);
		Bool("First person: swap X and B", Plugin.SwapXBFirstPerson);
		Bool("Pointer (right grip + A = on/off, then A = interact / walk)", Plugin.PointerInteract);
		Bool("Energy + objectives on left hand", Plugin.HandHud);
		Num("  their size", Plugin.HandHudScale, 5E-05f, 0.0001f, 0.002f, "0.#####");
		Vec("  right icons: left / right", Plugin.HandHudRightOffset, 0, 0.02f);
		Vec("  right icons: up / down", Plugin.HandHudRightOffset, 1, 0.02f);
		Vec("  right icons: forward / back", Plugin.HandHudRightOffset, 2, 0.02f);
		Num("  right icons: size", Plugin.HandHudRightScale, 0.1f, 0.3f, 3f);
		Bool("Tool wheel on right hand, emote wheel on left", Plugin.HandWheels);
		Num("  purple cloud size", Plugin.ToolCloudScale, 0.1f, 0.1f, 3f);
		Num("  wheel size (m)", Plugin.HandWheelSize, 0.05f, 0.1f, 1.5f);
		Head("Picture");
		Bool("Same picture in both eyes (if the eyes look different)", Plugin.SameImageBothEyes);
		Bool("Post processing", Plugin.PostProcessing);
		Bool("No depth-of-field blur", Plugin.NoDepthOfField);
		Bool("No fog / haze", Plugin.NoFog);
		Bool("Match shadows in both eyes", Plugin.MatchEyeShadows);
		Bool("Match grass / sky / fog in both eyes", Plugin.MatchEyeEffects);
		Num("  grass distance (x game)", Plugin.GrassDistance, 0.25f, 0.5f, 4f);
		Num("  grass beyond view edges (m)", Plugin.GrassEdgeMargin, 0.5f, 0f, 10f);
		Bool("  sky / fog noise", Plugin.SkyNoise);
		Num("Detail distance (x game)", Plugin.DetailDistance, 0.25f, 1f, 6f);
		// the game's own render passes, each on / off (to find one that looks different in each eye)
		HashSet<string> passNames = new HashSet<string>();
		foreach (UnityEngine.Rendering.Universal.ScriptableRendererFeature f in RenderFix.Features)
		{
			if (f == null || f.WasCollected || !passNames.Add(f.name))
			{
				continue;
			}
			UnityEngine.Rendering.Universal.ScriptableRendererFeature feat = f;
			items.Add(new Item
			{
				Label = "  game pass: " + feat.name,
				Value = () => RenderFix.IsOff(feat) ? "off" : "ON",
				Change = (int d) =>
				{
					Set(() =>
					{
						RenderFix.Toggle(feat);
					});
				},
				Activate = () =>
				{
					Set(() =>
					{
						RenderFix.Toggle(feat);
					});
				}
			});
		}
		Choice("Flat game camera (Full = slower, not seen in VR)", Plugin.FlatCameraMode);
		Head("Screen (HUD / menus)");
		Choice("Screen position", Plugin.UIFollowMode);
		Num("Screen distance", Plugin.UIDistance, 0.1f, 0.5f, 4f);
		Num("Screen width", Plugin.UIWidth, 0.1f, 0.4f, 4f);
		Num("Screen height", Plugin.UIHeightOffset, 0.05f, -1f, 1f);
		Bool("Prompts float in the world", Plugin.WorldPrompts);
		Num("Prompt size", Plugin.WorldPromptSize, 0.0001f, 0.0001f, 0.005f, "0.####");
		Bool("Xbox button pictures", Plugin.XboxButtonIcons);
		Bool("Skip startup logos / intro video (next launch)", Plugin.SkipIntros);
		Head("");
		Act("Re-centre view (or hold both stick clicks)", () =>
		{
			VRRig.I?.RequestRecenter();
		});
		Act("Close", Close);
		if (sel >= items.Count || items[sel].Header != null)
		{
			sel = NextSelectable(-1, 1);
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
				foreach (Text item in UnityEngine.Object.FindObjectsOfType<Text>())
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

	private static void Head(string h)
	{
		items.Add(new Item
		{
			Header = h
		});
	}

	private static void Item1(string label, Func<string> value)
	{
		items.Add(new Item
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
		items.Add(new Item
		{
			Label = label,
			Value = () => Plugin.Vec(e.Value)[idx].ToString("0.##", CultureInfo.InvariantCulture),
			Change = (int d) =>
			{
				Set(() =>
				{
					Vector3 vector = Plugin.Vec(e.Value);
					vector[idx] = (float)Math.Round((vector[idx] + (float)d * step) / step) * step;
					if (step >= 1f)
					{
						if (vector[idx] > 180f)
						{
							vector[idx] -= 360f;
						}
						if (vector[idx] <= -180f)
						{
							vector[idx] += 360f;
						}
					}
					e.Value = vector.x.ToString("0.###", CultureInfo.InvariantCulture) + "," + vector.y.ToString("0.###", CultureInfo.InvariantCulture) + "," + vector.z.ToString("0.###", CultureInfo.InvariantCulture);
				});
			}
		});
	}

	private static void Bool(string label, ConfigEntry<bool> e)
	{
		items.Add(new Item
		{
			Label = label,
			Value = () => (!e.Value) ? "off" : "ON",
			Change = (int d) =>
			{
				Set(() =>
				{
					e.Value = !e.Value;
				});
			},
			Activate = () =>
			{
				Set(() =>
				{
					e.Value = !e.Value;
				});
			}
		});
	}

	private static void Num(string label, ConfigEntry<float> e, float step, float min, float max, string fmt = "0.##")
	{
		items.Add(new Item
		{
			Label = label,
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

	private static void Choice(string label, ConfigEntry<string> e)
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
		items.Add(new Item
		{
			Label = label,
			Value = () => e.Value,
			Change = cycle,
			Activate = () =>
			{
				cycle(1);
			}
		});
	}

	private static void VecTune(string label, ConfigEntry<string> e, int axis, float step, float show)
	{
		items.Add(new Item
		{
			Label = label,
			Value = () =>
			{
				Vector3 vector = Plugin.Vec(e.Value);
				return (((axis == 0) ? vector.x : ((axis == 1) ? vector.y : vector.z)) * show).ToString("0.#", CultureInfo.InvariantCulture);
			},
			Change = (int d) =>
			{
				Set(() =>
				{
					Vector3 vector = Plugin.Vec(e.Value);
					if (axis == 0)
					{
						vector.x += (float)d * step;
					}
					else if (axis == 1)
					{
						vector.y += (float)d * step;
					}
					else
					{
						vector.z += (float)d * step;
					}
					e.Value = string.Format(CultureInfo.InvariantCulture, "{0:0.####},{1:0.####},{2:0.####}", vector.x, vector.y, vector.z);
				});
			}
		});
	}

	private static void Act(string label, Action a)
	{
		items.Add(new Item
		{
			Label = label,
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
			int again = items.FindIndex(it => it.Label == label);
			if (again >= 0)
			{
				sel = again;
			}
			VRInput.Haptic(mainHand: true, 0.25f, 0.03f);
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
		if (WaitRelease && !VRInput.IsPressed(VRControl.MainSecondary) && !VRInput.IsPressed(VRControl.MainPrimary) && !VRInput.IsPressed(VRControl.OffSecondary) && !VRInput.IsPressed(VRControl.OffStickClick) && !VRInput.IsPressed(VRControl.MainStickClick) && !VRInput.IsPressed(VRControl.MainTrigger))
		{
			WaitRelease = false;
		}
		// Both stick clicks: a short click opens / closes the menu, holding them ~0.8 s re-centres the view.
		bool both = VRInput.IsPressed(VRControl.MainStickClick) && VRInput.IsPressed(VRControl.OffStickClick);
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
				VRRig.I?.RequestRecenter();
				VRInput.Haptic(mainHand: true, 0.6f, 0.1f);
				VRInput.Haptic(mainHand: false, 0.6f, 0.1f);
			}
		}
		else if (sticksSince >= 0f && !VRInput.IsPressed(VRControl.MainStickClick) && !VRInput.IsPressed(VRControl.OffStickClick))
		{
			sticksSince = -1f;
			if (!sticksFired && !ItemCalibration.Active && !HandModels.Adjusting)
			{
				Toggle();
			}
		}
		// The original Y + left stick click hold still opens / closes it too.
		if (!VRInput.IsPressed(VRControl.OffSecondary) || !VRInput.IsPressed(VRControl.OffStickClick))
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
		if (!Open)
		{
			return;
		}
		if (canvasGo == null || text == null)
		{
			Open = false;
			return;
		}
		if (VRInput.WasPressed(VRControl.MainSecondary))
		{
			Close();
			return;
		}
		Vector2 mainStick = VRInput.MainStick;
		// either stick or the d-pad (Steam Frame) navigates
		if (mainStick.sqrMagnitude < VRInput.OffStick.sqrMagnitude)
		{
			mainStick = VRInput.OffStick;
		}
		int dir = ((mainStick.y > 0.6f) ? (-1) : ((mainStick.y < -0.6f) ? 1 : 0));
		int num = ((mainStick.x > 0.6f) ? 1 : ((mainStick.x < -0.6f) ? (-1) : 0));
		int xb = OpenXRExtra.Buttons;
		if ((xb & 0x1) != 0)
		{
			dir = -1;
		}
		else if ((xb & 0x2) != 0)
		{
			dir = 1;
		}
		if ((xb & 0x4) != 0)
		{
			num = -1;
		}
		else if ((xb & 0x8) != 0)
		{
			num = 1;
		}
		if (Repeat(dir, ref lastDirY, ref nextRepeatY))
		{
			sel = NextSelectable(sel, dir);
		}
		if (Repeat(num, ref lastDirX, ref nextRepeatX))
		{
			Item item = items[sel];
			if (item.Change != null)
			{
				item.Change(num);
			}
		}
		if (VRInput.WasPressed(VRControl.MainPrimary) || VRInput.WasPressed(VRControl.MainTrigger))
		{
			Item item2 = items[sel];
			if (item2.Activate != null)
			{
				item2.Activate();
			}
			else if (item2.Change != null)
			{
				item2.Change(1);
			}
		}
		if (Open)
		{
			Render();
		}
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

	private static int NextSelectable(int from, int dir)
	{
		int count = items.Count;
		for (int i = 1; i <= count; i++)
		{
			int num = ((from + dir * i) % count + count) % count;
			if (items[num].Header == null)
			{
				return num;
			}
		}
		return 0;
	}

	private static void Render()
	{
		int num = Mathf.Clamp(sel - 8, 0, Mathf.Max(0, items.Count - 17));
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("<size=46><b>Disney Dreamlight Valley VR  -  settings</b></size>\n");
		for (int i = num; i < Mathf.Min(items.Count, num + 17); i++)
		{
			Item item = items[i];
			if (item.Header != null)
			{
				stringBuilder.Append("\n<color=#f0b848><b>").Append(item.Header).Append("</b></color>\n");
				continue;
			}
			bool flag = i == sel;
			string text = ((item.Value != null) ? item.Value() : "");
			if (flag)
			{
				stringBuilder.Append("<color=#7fe0ff><b>> ");
			}
			else
			{
				stringBuilder.Append("   ");
			}
			stringBuilder.Append(item.Label);
			if (text.Length > 0)
			{
				stringBuilder.Append(":  ").Append(flag ? ("< " + text + " >") : text);
			}
			if (flag)
			{
				stringBuilder.Append("</b></color>");
			}
			stringBuilder.Append('\n');
		}
		stringBuilder.Append("\n<size=26><color=#bbbbbb>Stick or d-pad: up/down choose, left/right change   A: toggle / select   B: close</color></size>");
		SettingsMenu.text.text = stringBuilder.ToString();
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
				Build();
				Open = true;
				canvasGo.SetActive(value: true);
				UIPanel.RecenterForMenu();
				Render();
				VRInput.Haptic(mainHand: false, 0.6f, 0.1f);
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
		VRInput.Haptic(mainHand: false, 0.4f, 0.05f);
	}

	private static void CreateCanvas()
	{
		if (!(UIPanel.UICamera == null))
		{
			canvasGo = new GameObject("DDVVR_SettingsMenu");
			UnityEngine.Object.DontDestroyOnLoad(canvasGo);
			canvasGo.layer = 5;
			Canvas canvas = canvasGo.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceCamera;
			canvas.worldCamera = UIPanel.UICamera;
			canvas.planeDistance = 0.5f;
			canvas.sortingOrder = 32000;
			GameObject gameObject = new GameObject("Background");
			gameObject.layer = 5;
			gameObject.transform.SetParent(canvasGo.transform, worldPositionStays: false);
			gameObject.AddComponent<Image>().color = new Color(0.03f, 0.03f, 0.06f, 0.88f);
			RectTransform component = gameObject.GetComponent<RectTransform>();
			component.anchorMin = new Vector2(0.18f, 0.04f);
			component.anchorMax = new Vector2(0.82f, 0.96f);
			Vector2 offsetMin = (component.offsetMax = Vector2.zero);
			component.offsetMin = offsetMin;
			GameObject gameObject2 = new GameObject("Text");
			gameObject2.layer = 5;
			gameObject2.transform.SetParent(gameObject.transform, worldPositionStays: false);
			text = gameObject2.AddComponent<Text>();
			Font font = UIFont();
			text.font = font;
			text.fontSize = 32;
			text.lineSpacing = 1.05f;
			text.supportRichText = true;
			text.color = Color.white;
			text.alignment = TextAnchor.UpperLeft;
			text.horizontalOverflow = HorizontalWrapMode.Overflow;
			text.verticalOverflow = VerticalWrapMode.Overflow;
			RectTransform component2 = gameObject2.GetComponent<RectTransform>();
			component2.anchorMin = Vector2.zero;
			component2.anchorMax = Vector2.one;
			component2.offsetMin = new Vector2(40f, 30f);
			component2.offsetMax = new Vector2(-40f, -30f);
			canvasGo.SetActive(value: false);
			Plugin.L.LogInfo("Settings menu ready (font " + ((font != null) ? font.name : "none") + ")");
		}
	}
}
