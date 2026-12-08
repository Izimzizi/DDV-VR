using System;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace DDVVR;

// The settings menu's panel: a uGUI canvas on the VR screen camera, built once, and the text drawn into it.
internal static partial class SettingsMenu
{
	private const int RowsShown = 15;

	private static GameObject panel;

	private static Image[] tabBacks;

	private static Text[] tabLabels;

	private static Text titleText, positionText, labelColumn, valueColumn, helpText, controlsText;

	private static Font font;

	private static bool PanelReady => panel != null && labelColumn != null;

	private static void SetPanelVisible(bool on)
	{
		if (panel != null)
		{
			panel.SetActive(on);
		}
	}

	// ---- Drawing ----

	private static readonly Color TabIdle = new Color(1f, 1f, 1f, 0.06f);

	private static readonly Color TabPicked = new Color(0.3f, 0.7f, 0.95f, 0.85f);

	private static readonly Color TabOpen = new Color(0.2f, 0.45f, 0.6f, 0.55f);

	private static readonly Color TabLabelIdle = new Color(0.78f, 0.8f, 0.85f);

	private static void Draw()
	{
		for (int i = 0; i < tabBacks.Length; i++)
		{
			bool shown = i == page;
			tabBacks[i].color = !shown ? TabIdle : onPage ? TabOpen : TabPicked;
			tabLabels[i].color = shown ? Color.white : TabLabelIdle;
			tabLabels[i].fontStyle = shown ? FontStyle.Bold : FontStyle.Normal;
		}
		Page p = pages[page];
		titleText.text = p.Title + (p.Testing ? "  <size=26><color=#bbbbbb>(being tested)</color></size>" : "");

		// Scroll so the picked row sits in the middle where the page allows.
		int count = p.Rows.Count;
		int first = onPage ? Mathf.Clamp(row - RowsShown / 2, 0, Mathf.Max(0, count - RowsShown)) : 0;
		int last = Mathf.Min(count, first + RowsShown);
		StringBuilder left = new StringBuilder();
		StringBuilder right = new StringBuilder();
		for (int i = first; i < last; i++)
		{
			if (i > first)
			{
				left.Append('\n');
				right.Append('\n');
			}
			DrawRow(p.Rows[i], onPage && i == row, left, right);
		}
		labelColumn.text = left.ToString();
		valueColumn.text = right.ToString();

		string scroll = (first > 0 ? "▲ more   " : "") + (last < count ? "▼ more" : "");
		int pickable = 0, pickedNo = 0;
		for (int i = 0; i < count; i++)
		{
			if (p.Rows[i].Heading == null)
			{
				pickable++;
				if (i == row)
				{
					pickedNo = pickable;
				}
			}
		}
		positionText.text = onPage && pickable > 0 ? scroll + "    " + pickedNo + " / " + pickable : scroll;
		string help = onPage ? Current?.Help : null;
		helpText.text = string.IsNullOrEmpty(help) ? "" : Plain(help);
		string flip = FrameControls.FrameActive ? "Bumpers" : "Grips";
		controlsText.text = onPage
			? "Up/down: choose   Left/right: change   A / trigger: toggle / run   B: back to sections   " + flip + ": switch section"
			: "Up/down: choose section   Right / A: open it   B: close   " + flip + ": switch section";
	}

	private static void DrawRow(Row r, bool picked, StringBuilder left, StringBuilder right)
	{
		if (r.Heading != null)
		{
			left.Append("<color=#f0b848><b>").Append(Plain(r.Heading)).Append("</b></color>");
			return;
		}
		string value = r.Shows != null ? Plain(r.Shows()) : "";
		if (picked)
		{
			left.Append("<color=#7fe0ff><b>► ").Append(Plain(r.Label)).Append("</b></color>");
			if (value.Length > 0)
			{
				right.Append("<color=#7fe0ff><b>◄  ").Append(value).Append("  ►</b></color>");
			}
			return;
		}
		left.Append("    ").Append(Plain(r.Label));
		if (value.Length > 0)
		{
			string colour = value == "ON" ? "#9be88a" : value == "off" ? "#9a9a9a" : "#ffffff";
			right.Append("<color=").Append(colour).Append('>').Append(value).Append("</color>");
		}
	}

	// Text is shown with rich text on: angle brackets in it would be read as tags.
	private static string Plain(string s)
	{
		return s.Replace('<', '‹').Replace('>', '›');
	}

	// ---- Building the panel ----

	private static readonly Color Line = new Color(1f, 1f, 1f, 0.25f);

	/// <summary>Builds the panel the first time (needs the VR screen camera). False = not possible yet.</summary>
	private static bool MakePanel()
	{
		if (panel != null)
		{
			return true;
		}
		if (VrScreen.Cam == null)
		{
			return false;
		}
		panel = new GameObject("DDVVR_SettingsMenu");
		KeepOnReset.Keep(panel);
		panel.layer = 5;
		Canvas c = panel.AddComponent<Canvas>();
		c.renderMode = RenderMode.ScreenSpaceCamera;
		c.worldCamera = VrScreen.Cam;
		c.planeDistance = 0.5f;
		c.sortingOrder = 32000;
		Font f = UIFont();
		Vector2 topL = new Vector2(0f, 1f), topR = Vector2.one, botL = Vector2.zero, botR = new Vector2(1f, 0f);

		Transform back = Box("Background", panel.transform, new Vector2(0.1f, 0.04f), new Vector2(0.9f, 0.96f), Vector2.zero, Vector2.zero,
			new Color(0.03f, 0.03f, 0.06f, 0.9f)).transform;
		Label("Title", back, topL, topR, new Vector2(36f, -78f), new Vector2(-36f, -14f), 40, TextAnchor.MiddleLeft, f).text =
			"<b>Disney Dreamlight Valley VR  -  settings</b>";
		Box("TitleLine", back, topL, topR, new Vector2(24f, -84f), new Vector2(-24f, -82f), Line);

		// The column of page tabs.
		const float columnW = 300f, bodyTop = -104f, tabH = 58f, tabGap = 8f;
		tabBacks = new Image[pages.Count];
		tabLabels = new Text[pages.Count];
		for (int i = 0; i < pages.Count; i++)
		{
			float top = bodyTop - i * (tabH + tabGap);
			tabBacks[i] = Box("Tab" + i, back, topL, topL, new Vector2(24f, top - tabH), new Vector2(24f + columnW, top), TabIdle);
			tabLabels[i] = Label("Label", tabBacks[i].transform, botL, topR, new Vector2(20f, 0f), new Vector2(-10f, 0f), 30, TextAnchor.MiddleLeft, f);
			tabLabels[i].text = pages[i].Title;
		}
		Box("Divider", back, botL, topL, new Vector2(columnW + 44f, 120f), new Vector2(columnW + 47f, -100f), Line);

		// The page: title and position on top, then the labels left and the values right.
		float x = columnW + 70f;
		titleText = Label("PageTitle", back, topL, topR, new Vector2(x, bodyTop - 56f), new Vector2(-36f, bodyTop), 36, TextAnchor.MiddleLeft, f);
		titleText.color = new Color(0.94f, 0.72f, 0.28f);
		titleText.fontStyle = FontStyle.Bold;
		positionText = Label("PageCount", back, topL, topR, new Vector2(x, bodyTop - 56f), new Vector2(-36f, bodyTop), 24, TextAnchor.MiddleRight, f);
		positionText.color = new Color(0.7f, 0.7f, 0.7f);
		labelColumn = Label("Labels", back, botL, topR, new Vector2(x, 130f), new Vector2(-36f, bodyTop - 70f), 30, TextAnchor.UpperLeft, f);
		valueColumn = Label("Values", back, botL, topR, new Vector2(x, 130f), new Vector2(-36f, bodyTop - 70f), 30, TextAnchor.UpperRight, f);

		// Footer: the picked row's help, then the controls.
		Box("FooterLine", back, botL, botR, new Vector2(24f, 110f), new Vector2(-24f, 112f), Line);
		helpText = Label("Help", back, botL, botR, new Vector2(36f, 52f), new Vector2(-36f, 106f), 26, TextAnchor.MiddleLeft, f);
		helpText.color = new Color(0.85f, 0.9f, 1f);
		helpText.horizontalOverflow = HorizontalWrapMode.Wrap;
		controlsText = Label("Hint", back, botL, botR, new Vector2(36f, 10f), new Vector2(-36f, 48f), 22, TextAnchor.MiddleLeft, f);
		controlsText.color = new Color(0.73f, 0.73f, 0.73f);

		panel.SetActive(false);
		Plugin.L.LogInfo("VR settings menu built (font: " + (f != null ? f.name : "none") + ")");
		return true;
	}

	private static GameObject Node(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
	{
		GameObject go = new GameObject(name) { layer = 5 };
		go.transform.SetParent(parent, false);
		RectTransform rt = go.AddComponent<RectTransform>();
		rt.anchorMin = anchorMin;
		rt.anchorMax = anchorMax;
		rt.offsetMin = offsetMin;
		rt.offsetMax = offsetMax;
		return go;
	}

	private static Image Box(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color colour)
	{
		Image img = Node(name, parent, anchorMin, anchorMax, offsetMin, offsetMax).AddComponent<Image>();
		img.color = colour;
		return img;
	}

	private static Text Label(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, int size,
		TextAnchor align, Font f)
	{
		Text t = Node(name, parent, anchorMin, anchorMax, offsetMin, offsetMax).AddComponent<Text>();
		t.font = f;
		t.fontSize = size;
		t.lineSpacing = 1.15f;
		t.supportRichText = true;
		t.color = Color.white;
		t.alignment = align;
		t.horizontalOverflow = HorizontalWrapMode.Overflow;
		t.verticalOverflow = VerticalWrapMode.Overflow;
		return t;
	}

	// ---- Font ----

	// Where a font for uGUI text can come from, best first: Unity's built-in fonts, a font the game's own UI text
	// uses, any font loaded, and last the system's Arial.
	private static readonly Func<Font>[] FontSources =
	{
		() => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"),
		() => Resources.GetBuiltinResource<Font>("Arial.ttf"),
		() =>
		{
			foreach (Text t in UnityEngine.Object.FindObjectsByType<Text>(FindObjectsSortMode.None))
			{
				if (t != null && t.font != null)
				{
					return t.font;
				}
			}
			return null;
		},
		() =>
		{
			var loaded = Resources.FindObjectsOfTypeAll<Font>();
			return loaded != null && loaded.Length > 0 ? loaded[0] : null;
		},
		() => Font.CreateDynamicFontFromOSFont("Arial", 32),
	};

	/// <summary>A font for the mod's uGUI text (found once, found again if Unity unloaded it).</summary>
	public static Font UIFont()
	{
		if (font != null && !font.WasCollected)
		{
			return font;
		}
		font = null;
		foreach (Func<Font> source in FontSources)
		{
			try
			{
				font = source();
			}
			catch (Exception)
			{
				font = null;
			}
			if (font != null)
			{
				break;
			}
		}
		return font;
	}
}
