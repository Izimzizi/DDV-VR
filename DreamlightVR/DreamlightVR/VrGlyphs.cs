using System;
using System.Collections.Generic;
using HarmonyLib;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// The game's button prompts (ShortcutIndicator: the button pictures by "Talk", "Use tool", the menu tabs...) show
// the VR controller's own button ([UI] VRButtonPictures): the one that does that action now, from our layout
// (GameControls / Layouts, Steam Frame or Quest / Index column).
//
// The game draws each prompt in ShortcutIndicator.RefreshVisuals (on enable, and when the controller changes):
// a background shape and an icon, both sprites named after the gamepad button. After it, our picture goes on top
// of the icon and the game's two images are switched off: a dark disc with the button's letter, a stick with its
// arrows, a d-pad arrow, a trigger or bumper label, Menu's bars. On Quest / Index, Menu and View are a held Y / X,
// drawn with a ring around the letter. Prompts for an action with no VR control keep the game's picture.
// When the layout changes (Frame <-> Quest / Index) the prompts that are up are drawn again.
internal static class VrGlyphs
{
	private const string Name = "VR_Glyph";
	private static readonly Color Disc = new Color(0.12f, 0.16f, 0.32f, 0.95f);
	private static readonly Color Ink = new Color(1f, 1f, 1f, 1f);

	private static Sprite circle;
	private static Sprite ring;
	private static Sprite triangle;
	private static Sprite square;
	private static TMP_FontAsset font;
	// the game's images we switched off, to give back when the pictures are turned off
	private static readonly Dictionary<IntPtr, Image> switchedOff = new Dictionary<IntPtr, Image>();
	private static int warns;
	private static int logs;

	public static void ApplyPatches(Harmony harmony)
	{
		try
		{
			harmony.Patch(AccessTools.Method(typeof(ShortcutIndicator), nameof(ShortcutIndicator.RefreshVisuals)),
				postfix: new HarmonyMethod(typeof(VrGlyphs), nameof(RefreshPost)));
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("VR button pictures: patch failed: " + ex.Message);
		}
		Plugin.VRButtonPictures.SettingChanged += (object sender, EventArgs e) => RefreshAll();
	}

	/// <summary>Draws every prompt that is up again (the layout or the setting changed).</summary>
	public static void RefreshAll()
	{
		try
		{
			foreach (ShortcutIndicator s in UnityEngine.Object.FindObjectsByType<ShortcutIndicator>(FindObjectsSortMode.None))
			{
				if (s != null && s.isActiveAndEnabled)
				{
					s.RefreshVisuals();
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.Verbose("VR button pictures: refresh: " + ex.Message);
		}
	}

	private static void RefreshPost(ShortcutIndicator __instance)
	{
		try
		{
			Apply(__instance);
		}
		catch (Exception ex)
		{
			if (warns++ < 5)
			{
				Plugin.L.LogWarning("VR button pictures: " + ex.Message);
			}
		}
	}

	private static void Apply(ShortcutIndicator s)
	{
		if (s == null)
		{
			return;
		}
		Image ico = s.Ico;
		Image bg = s.BG;
		ShortcutIndicatorView view = null;
		try
		{
			view = s.View;
		}
		catch
		{
		}
		GameObject host = ico != null ? ico.gameObject : view?.IconObject;
		if (host == null)
		{
			return;
		}
		Transform old = host.transform.Find(Name);
		Layouts.El el = VRRig.Ready && Plugin.VRButtonPictures.Value ? Control(s) : Layouts.El.None;
		if (el == Layouts.El.None)
		{
			if (old != null)
			{
				UnityEngine.Object.Destroy(old.gameObject);
				GiveBack(ico);
				GiveBack(bg);
				GiveBack(view?.BackgroundObject?.GetComponent<Image>());
			}
			return;
		}
		if (old != null)
		{
			UnityEngine.Object.Destroy(old.gameObject);
		}
		// the game hides the icon when the gamepad has no button for the action; ours has one
		for (Transform t = host.transform; t != null && t != s.transform; t = t.parent)
		{
			if (!t.gameObject.activeSelf)
			{
				t.gameObject.SetActive(true);
			}
		}
		SwitchOff(ico ?? host.GetComponent<Image>());
		SwitchOff(bg);
		SwitchOff(view?.BackgroundObject?.GetComponent<Image>());
		Draw(host.transform, el, Font(s));
		if (logs++ < 20)
		{
			Plugin.Verbose("VR button pictures: " + s.name + " -> " + el);
		}
	}

	private static Layouts.El Control(ShortcutIndicator s)
	{
		Layouts.El el = s.RewiredActionIdGP > 0 ? GameControls.ControlFor(s.RewiredActionIdGP) : Layouts.El.None;
		if (el == Layouts.El.None && s.RewiredActionIdPC > 0)
		{
			el = GameControls.ControlFor(s.RewiredActionIdPC);
		}
		// a swing or a finger press is not a button to show
		return el is Layouts.El.ToolUse or Layouts.El.PointerUse ? Layouts.El.None : el;
	}

	private static void SwitchOff(Image img)
	{
		if (img != null && img.enabled)
		{
			img.enabled = false;
			switchedOff[img.Pointer] = img;
		}
	}

	private static void GiveBack(Image img)
	{
		if (img != null && switchedOff.Remove(img.Pointer))
		{
			img.enabled = true;
		}
	}

	// ---- drawing ----

	private static void Draw(Transform parent, Layouts.El el, TMP_FontAsset f)
	{
		RectTransform root = Rect(Name, parent, Vector2.zero, Vector2.one);
		Image disc = root.gameObject.AddComponent<Image>();
		disc.sprite = Circle();
		disc.color = Disc;
		disc.raycastTarget = false;
		disc.preserveAspect = true;
		bool frame = Controls.Frame;
		switch (el)
		{
			case Layouts.El.A: Label(root, "A", f); break;
			case Layouts.El.B: Label(root, "B", f); break;
			case Layouts.El.X: Label(root, "X", f); break;
			case Layouts.El.Y: Label(root, "Y", f); break;
			case Layouts.El.LeftTrigger: Label(root, "LT", f); break;
			case Layouts.El.RightTrigger: Label(root, "RT", f); break;
			case Layouts.El.LeftBumper: Label(root, "LB", f); break;
			case Layouts.El.RightBumper: Label(root, "RB", f); break;
			case Layouts.El.LeftStickClick: Label(root, "L", f); Ring(root); break;
			case Layouts.El.RightStickClick: Label(root, "R", f); Ring(root); break;
			case Layouts.El.LeftX: Label(root, "L", f); Arrow(root, 90f); Arrow(root, -90f); break;
			case Layouts.El.LeftY: Label(root, "L", f); Arrow(root, 0f); Arrow(root, 180f); break;
			case Layouts.El.RightX: Label(root, "R", f); Arrow(root, 90f); Arrow(root, -90f); break;
			case Layouts.El.RightY: Label(root, "R", f); Arrow(root, 0f); Arrow(root, 180f); break;
			case Layouts.El.TabPrev: Label(root, "R", f); Arrow(root, 90f); break;
			case Layouts.El.TabNext: Label(root, "R", f); Arrow(root, -90f); break;
			case Layouts.El.DpadUp: Arrow(root, 0f, 0f, 0.5f); break;
			case Layouts.El.DpadDown: Arrow(root, 180f, 0f, 0.5f); break;
			case Layouts.El.DpadLeft: Arrow(root, 90f, 0f, 0.5f); break;
			case Layouts.El.DpadRight: Arrow(root, -90f, 0f, 0.5f); break;
			case Layouts.El.Menu:
				if (frame)
				{
					Bars(root);
				}
				else
				{
					Label(root, "Y", f);
					Ring(root);
				}
				break;
			case Layouts.El.View:
				if (frame)
				{
					Squares(root);
				}
				else
				{
					Label(root, "X", f);
					Ring(root);
				}
				break;
			default: Label(root, "?", f); break;
		}
	}

	private static RectTransform Rect(string name, Transform parent, Vector2 min, Vector2 max)
	{
		GameObject go = new GameObject(name);
		go.layer = parent.gameObject.layer;
		RectTransform rt = go.AddComponent<RectTransform>();
		rt.SetParent(parent, false);
		rt.anchorMin = min;
		rt.anchorMax = max;
		rt.offsetMin = rt.offsetMax = Vector2.zero;
		rt.localScale = Vector3.one;
		rt.localRotation = Quaternion.identity;
		return rt;
	}

	private static Image Part(RectTransform parent, string name, Sprite sprite, Vector2 center, Vector2 size, float angle = 0f)
	{
		RectTransform rt = Rect(name, parent, center - size * 0.5f, center + size * 0.5f);
		rt.localRotation = Quaternion.Euler(0f, 0f, angle);
		Image img = rt.gameObject.AddComponent<Image>();
		img.sprite = sprite;
		img.color = Ink;
		img.raycastTarget = false;
		return img;
	}

	private static void Label(RectTransform root, string text, TMP_FontAsset f)
	{
		RectTransform rt = Rect("Text", root, new Vector2(0.18f, 0.18f), new Vector2(0.82f, 0.82f));
		TextMeshProUGUI t = rt.gameObject.AddComponent<TextMeshProUGUI>();
		if (f != null)
		{
			t.font = f;
		}
		t.text = text;
		t.color = Ink;
		t.alignment = TextAlignmentOptions.Center;
		t.enableAutoSizing = true;
		t.fontSizeMin = 4f;
		t.fontSizeMax = 200f;
		t.fontStyle = FontStyles.Bold;
		t.enableWordWrapping = false;
		t.raycastTarget = false;
	}

	// angle 0 = up; at the disc's edge unless from is given (0 = the middle)
	private static void Arrow(RectTransform root, float angle, float from = 0.4f, float size = 0.18f)
	{
		Vector2 dir = Quaternion.Euler(0f, 0f, angle) * Vector2.up;
		Part(root, "Arrow", Triangle(), new Vector2(0.5f, 0.5f) + dir * from, new Vector2(size, size), angle);
	}

	private static void Ring(RectTransform root)
	{
		Part(root, "Ring", RingSprite(), new Vector2(0.5f, 0.5f), new Vector2(1f, 1f));
	}

	private static void Bars(RectTransform root)
	{
		for (int i = -1; i <= 1; i++)
		{
			Part(root, "Bar", Square(), new Vector2(0.5f, 0.5f + i * 0.14f), new Vector2(0.44f, 0.07f));
		}
	}

	private static void Squares(RectTransform root)
	{
		Part(root, "Back", RingSquare(), new Vector2(0.45f, 0.55f), new Vector2(0.3f, 0.3f));
		Part(root, "Front", Square(), new Vector2(0.56f, 0.44f), new Vector2(0.3f, 0.3f));
	}

	private static TMP_FontAsset Font(ShortcutIndicator s)
	{
		try
		{
			TMP_Text own = s.GetComponentInChildren<TMP_Text>(true);
			if (own != null && own.font != null)
			{
				return font = own.font;
			}
		}
		catch
		{
		}
		if (font == null)
		{
			try
			{
				font = TMP_Settings.defaultFontAsset;
			}
			catch
			{
			}
		}
		return font;
	}

	// ---- sprites, made once ----

	private static Sprite Make(int w, int h, Func<float, float, float> alpha)
	{
		Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		Color[] px = new Color[w * h];
		for (int y = 0; y < h; y++)
		{
			for (int x = 0; x < w; x++)
			{
				px[y * w + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha((x + 0.5f) / w, (y + 0.5f) / h)));
			}
		}
		tex.SetPixels(px);
		tex.Apply(false, true);
		Sprite sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
		sp.hideFlags = HideFlags.HideAndDontSave;
		tex.hideFlags = HideFlags.HideAndDontSave;
		return sp;
	}

	private const int Res = 128;

	// distance from the middle in pixels, for a soft one-pixel edge
	private static float R(float u, float v) => new Vector2(u - 0.5f, v - 0.5f).magnitude * Res;

	private static Sprite Circle() => circle ??= Make(Res, Res, (u, v) => Res * 0.5f - R(u, v));

	private static Sprite RingSprite() => ring ??= Make(Res, Res, (u, v) =>
	{
		float r = R(u, v);
		return Mathf.Min(Res * 0.5f - r, r - Res * 0.42f);
	});

	private static Sprite Triangle() => triangle ??= Make(64, 64, (u, v) =>
	{
		// point up: inside when below the two slanted edges and above the base
		float edge = (1f - v) * 0.5f - Mathf.Abs(u - 0.5f);
		return Mathf.Min(edge * 64f, (v - 0.1f) * 64f);
	});

	private static Sprite Square() => square ??= Make(8, 8, (u, v) => 1f);

	private static Sprite ringSquare;

	private static Sprite RingSquare() => ringSquare ??= Make(64, 64, (u, v) =>
	{
		float d = Mathf.Max(Mathf.Abs(u - 0.5f), Mathf.Abs(v - 0.5f));
		return d < 0.5f && d > 0.36f ? 1f : 0f;
	});
}
