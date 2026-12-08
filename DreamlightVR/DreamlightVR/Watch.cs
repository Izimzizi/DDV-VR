using System;
using System.Collections.Generic;
using Mdl.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// A watch on the back of your off-hand wrist ([UI] Watch) instead of the HUD's corner pieces.
//
// The face sits flat on the wrist and turns with it, so you read it like a real watch: bring the wrist up and look.
// On it: the time (the valley runs on your real clock, so it is your PC's time), your energy (the game's ManaBar)
// and your currencies (the game's currency list). Over the watch, facing you: the quest tracker while you look at
// the watch, and the game's pop-ups (item gained, notifications, currency changes), which rise out of the watch
// when they come and stay above it while they are up.
// The face's own disc is always there; what is on it shows while you look at the wrist (Gestures.WristLook;
// [Gestures] WristHud off: always). Everything hides while the game hides its HUD (menus, cutscenes).
//
// The game's pieces are taken out of its HUD canvas into ours once they exist (looked for once a second until
// all are found; a new HUD after a scene load is found the same way).
internal static class Watch
{
	private sealed class Piece
	{
		public RectTransform T;
		public Transform WasParent;
	}

	private static Canvas face;
	private static Canvas above;
	private static CanvasGroup faceContent;
	private static CanvasGroup aboveGroup;
	private static RectTransform faceRoot;
	private static RectTransform faceStack;
	private static RectTransform questHolder;
	private static RectTransform popupHolder;
	private static TextMeshProUGUI clock;
	private static HudMenu hudRoot;
	private static readonly Dictionary<string, Piece> pieces = new Dictionary<string, Piece>();
	private static float lookAt;
	private static bool hooked;
	private static float shown;
	private static float rise = 1f;
	private static bool popupWasUp;
	private static int lastMinute = -1;
	private static int warns;
	private static bool fontSet;

	// face size in canvas pixels; the canvas is scaled so FaceWidth px = [UI] WatchSize metres
	private const float FaceWidth = 420f;
	private const float AboveWidth = 600f;

	public static bool Active => VRRig.Ready && Plugin.Watch.Value;

	public static bool IsOurs(Canvas c) => c != null && ((face != null && !face.WasCollected && c.Pointer == face.Pointer) || (above != null && !above.WasCollected && c.Pointer == above.Pointer));

	public static void Tick()
	{
		if (!Active)
		{
			Show(false);
			GiveBackAll();
			return;
		}
		Ensure();
		bool hudUp = HudUp(out float hudAlpha);
		bool looking = Gestures.WristLook || !Plugin.WristHud.Value || !Plugin.GesturesOn.Value;
		float fade = 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime);
		shown = Mathf.Lerp(shown, hudUp && looking ? 1f : 0f, fade);
		Show(hudUp);
		faceContent.alpha = shown < 0.02f ? 0f : shown * hudAlpha;

		// the quest tracker only while you look; pop-ups whenever one is up, rising out of the watch
		bool popupUp = AnyUp(popupHolder);
		if (popupUp && !popupWasUp)
		{
			rise = 0f;
		}
		popupWasUp = popupUp;
		rise = Mathf.MoveTowards(rise, 1f, Time.unscaledDeltaTime / 0.35f);
		bool quest = shown > 0.02f;
		if (questHolder.gameObject.activeSelf != quest)
		{
			questHolder.gameObject.SetActive(quest);
		}
		aboveGroup.alpha = hudAlpha;

		int minute = DateTime.Now.Hour * 60 + DateTime.Now.Minute;
		if (minute != lastMinute)
		{
			lastMinute = minute;
			clock.text = DateTime.Now.ToString("HH:mm");
		}

		if (Time.unscaledTime >= lookAt)
		{
			lookAt = Time.unscaledTime + 1f;
			try
			{
				TakePieces();
			}
			catch (Exception ex)
			{
				if (warns++ < 5)
				{
					Plugin.L.LogWarning("Watch: " + ex.Message);
				}
			}
		}
	}

	private static void Show(bool on)
	{
		if (face != null && !face.WasCollected && face.enabled != on)
		{
			face.enabled = on;
		}
		if (above != null && !above.WasCollected && above.enabled != on)
		{
			above.enabled = on;
		}
	}

	private static bool HudUp(out float alpha)
	{
		alpha = 0f;
		try
		{
			if (hudRoot == null || hudRoot.WasCollected || !hudRoot.isActiveAndEnabled || Game.Paused || Game.PlayerRoot == null)
			{
				return false;
			}
			CanvasGroup g = hudRoot._contentCanvasGroup;
			alpha = g != null ? g.alpha : 1f;
			return alpha > 0.05f;
		}
		catch
		{
			return false;
		}
	}

	private static bool AnyUp(RectTransform holder)
	{
		for (int i = 0; i < holder.childCount; i++)
		{
			if (holder.GetChild(i).gameObject.activeInHierarchy)
			{
				return true;
			}
		}
		return false;
	}

	private static Canvas MakeCanvas(string name, float width, out RectTransform root)
	{
		GameObject go = new GameObject(name);
		KeepOnReset.Keep(go);
		go.layer = 5;
		Canvas c = go.AddComponent<Canvas>();
		c.renderMode = RenderMode.WorldSpace;
		c.sortingOrder = 220;
		root = go.GetComponent<RectTransform>();
		root.sizeDelta = new Vector2(width, width);
		VrScreen.Own(c);
		return c;
	}

	private static RectTransform Child(string name, Transform parent, Vector2 pos, Vector2 size, Vector2 pivot)
	{
		GameObject go = new GameObject(name);
		go.layer = 5;
		RectTransform rt = go.AddComponent<RectTransform>();
		rt.SetParent(parent, false);
		rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
		rt.pivot = pivot;
		rt.anchoredPosition = pos;
		rt.sizeDelta = size;
		return rt;
	}

	private static void Ensure()
	{
		if (face == null || face.WasCollected)
		{
			face = MakeCanvas("VR_Watch", FaceWidth, out faceRoot);
			// the watch itself: a dark round face with a thin light rim
			Image rim = Child("Rim", faceRoot, Vector2.zero, new Vector2(FaceWidth, FaceWidth), new Vector2(0.5f, 0.5f)).gameObject.AddComponent<Image>();
			rim.sprite = Shapes.Circle;
			rim.color = new Color(0.85f, 0.8f, 0.95f, 0.9f);
			rim.raycastTarget = false;
			Image disc = Child("Face", faceRoot, Vector2.zero, new Vector2(FaceWidth - 16f, FaceWidth - 16f), new Vector2(0.5f, 0.5f)).gameObject.AddComponent<Image>();
			disc.sprite = Shapes.Circle;
			disc.color = new Color(0.08f, 0.1f, 0.22f, 0.95f);
			disc.raycastTarget = false;
			RectTransform content = Child("Content", faceRoot, Vector2.zero, new Vector2(FaceWidth, FaceWidth), new Vector2(0.5f, 0.5f));
			faceContent = content.gameObject.AddComponent<CanvasGroup>();
			faceContent.interactable = false;
			faceContent.blocksRaycasts = false;
			RectTransform clockT = Child("Clock", content, new Vector2(0f, 95f), new Vector2(300f, 110f), new Vector2(0.5f, 0.5f));
			clock = clockT.gameObject.AddComponent<TextMeshProUGUI>();
			clock.alignment = TextAlignmentOptions.Center;
			clock.fontSize = 96f;
			clock.fontStyle = FontStyles.Bold;
			clock.color = Color.white;
			clock.raycastTarget = false;
			lastMinute = -1;
			fontSet = false;
			faceStack = Child("Stack", content, new Vector2(0f, 20f), new Vector2(FaceWidth * 0.8f, 10f), new Vector2(0.5f, 1f));
			pieces.Clear();
		}
		if (above == null || above.WasCollected)
		{
			above = MakeCanvas("VR_WatchAbove", AboveWidth, out RectTransform root);
			aboveGroup = root.gameObject.AddComponent<CanvasGroup>();
			aboveGroup.interactable = false;
			aboveGroup.blocksRaycasts = false;
			popupHolder = Child("Popups", root, Vector2.zero, new Vector2(AboveWidth, 10f), new Vector2(0.5f, 0f));
			questHolder = Child("Quest", root, Vector2.zero, new Vector2(AboveWidth, 10f), new Vector2(0.5f, 0f));
			pieces.Clear();
		}
		if (!hooked)
		{
			hooked = true;
			VRRig.PoseUpdated += Place;
		}
	}

	private static void TakePieces()
	{
		if (hudRoot == null || hudRoot.WasCollected)
		{
			hudRoot = null;
			foreach (HudMenu h in UnityEngine.Object.FindObjectsByType<HudMenu>(FindObjectsSortMode.None))
			{
				if (h != null)
				{
					hudRoot = h;
					break;
				}
			}
			if (hudRoot == null)
			{
				return;
			}
			pieces.Clear();
		}
		if (clock.font == null || !fontSet)
		{
			TMP_Text any = hudRoot.GetComponentInChildren<TMP_Text>(true);
			if (any != null && any.font != null)
			{
				clock.font = any.font;
				fontSet = true;
			}
		}
		Take("energy", hudRoot._manaBar, faceStack);
		Take("currency", hudRoot._currencyItems, faceStack);
		Take("quest", hudRoot._questTracker, questHolder);
		Take("item", hudRoot._hudItemNotif, popupHolder);
		Take("notes", hudRoot._hudNotifications, popupHolder);
		Take("coins", hudRoot._currencyNotification, popupHolder);
	}

	private static void Take(string key, Component c, RectTransform into)
	{
		if (c == null)
		{
			return;
		}
		RectTransform rt = c.GetComponent<RectTransform>();
		if (rt == null)
		{
			return;
		}
		if (pieces.TryGetValue(key, out Piece p) && p.T != null && !p.T.WasCollected && p.T.Pointer == rt.Pointer && rt.parent != null && rt.parent.Pointer == into.Pointer)
		{
			return;
		}
		Vector2 size = rt.rect.size;
		Transform was = rt.parent;
		rt.SetParent(into, false);
		rt.anchorMin = rt.anchorMax = new Vector2(0.5f, into == faceStack ? 1f : 0f);
		rt.pivot = new Vector2(0.5f, into == faceStack ? 1f : 0f);
		if (size.x > 1f && size.y > 1f)
		{
			rt.sizeDelta = size;
		}
		rt.localRotation = Quaternion.identity;
		rt.localScale = Vector3.one;
		pieces[key] = new Piece { T = rt, WasParent = was };
		Plugin.L.LogInfo("Watch: " + c.GetIl2CppType().Name + " (" + size.ToString("F0") + " px) taken onto the watch");
	}

	private static void GiveBackAll()
	{
		if (pieces.Count == 0)
		{
			return;
		}
		foreach (Piece p in pieces.Values)
		{
			try
			{
				if (p.T != null && !p.T.WasCollected && p.WasParent != null && !p.WasParent.WasCollected)
				{
					p.T.SetParent(p.WasParent, false);
				}
			}
			catch
			{
			}
		}
		pieces.Clear();
	}

	// Stacks the pieces of one holder from its anchor: on the face downwards, above the watch upwards.
	private static float Stack(RectTransform holder, bool down, float scaleTo = 0f)
	{
		float at = 0f;
		for (int i = 0; i < holder.childCount; i++)
		{
			RectTransform t = holder.GetChild(i).TryCast<RectTransform>();
			if (t == null || !t.gameObject.activeSelf)
			{
				continue;
			}
			float k = 1f;
			if (scaleTo > 0f && t.rect.width > scaleTo)
			{
				k = scaleTo / t.rect.width;
			}
			t.localScale = new Vector3(k, k, 1f);
			t.anchoredPosition = new Vector2(0f, down ? -at : at);
			at += t.rect.height * k + 10f;
		}
		return at;
	}

	// Just before the frame is drawn: the face on the wrist, the rest over it facing you.
	private static void Place()
	{
		if (!Active || face == null || face.WasCollected || !face.enabled)
		{
			return;
		}
		VRRig rig = VRRig.I;
		Transform wrist = rig?.OffHand;
		if (wrist == null || !rig.TrackingValid)
		{
			return;
		}
		float s = VRRig.S;
		const bool left = true; // the watch is on the left (off-hand) wrist
		// the back of the wrist: -x of the left grip pose, +x of the right
		Vector3 back = left ? -wrist.right : wrist.right;
		Vector3 off = Plugin.Vec(Plugin.WatchOffset.Value);
		Vector3 pos = wrist.position + wrist.rotation * new Vector3(left ? -off.x : off.x, off.y, off.z) * s;
		Transform f = face.transform;
		f.position = pos;
		// upright when the arm lies across in front of you, like a real watch
		Vector3 top = left ? Vector3.Cross(wrist.forward, back) : Vector3.Cross(back, wrist.forward);
		f.rotation = Quaternion.LookRotation(-back, top);
		float k = Plugin.WatchSize.Value * s / FaceWidth;
		f.localScale = new Vector3(k, k, k);
		Stack(faceStack, true, FaceWidth * 0.8f);

		// over the watch: pop-ups rise from the face, the quest tracker on top of them
		Vector3 head = rig.Head.position;
		float popups = Stack(popupHolder, false, AboveWidth);
		questHolder.anchoredPosition = new Vector2(0f, popups);
		Stack(questHolder, false, AboveWidth);
		float up = Mathf.SmoothStep(0f, 1f, rise) * 0.05f * s;
		Vector3 apos = pos + Vector3.up * (0.02f * s + up);
		Transform a = above.transform;
		a.position = apos;
		Vector3 look = apos - head;
		if (look.sqrMagnitude > 1e-6f)
		{
			a.rotation = Quaternion.LookRotation(look, Vector3.up);
		}
		float ka = Plugin.WatchSize.Value * 1.6f * s / AboveWidth * Mathf.Lerp(0.3f, 1f, Mathf.SmoothStep(0f, 1f, rise));
		a.localScale = new Vector3(ka, ka, ka);
	}
}

/// <summary>Plain shapes for the mod's own UI, made once.</summary>
internal static class Shapes
{
	private static Sprite circle;

	public static Sprite Circle => circle ??= Make(128, (u, v) => 64f - new Vector2(u - 0.5f, v - 0.5f).magnitude * 128f);

	public static Sprite Make(int res, Func<float, float, float> alpha)
	{
		Texture2D tex = new Texture2D(res, res, TextureFormat.RGBA32, false);
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		Color[] px = new Color[res * res];
		for (int y = 0; y < res; y++)
		{
			for (int x = 0; x < res; x++)
			{
				px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha((x + 0.5f) / res, (y + 0.5f) / res)));
			}
		}
		tex.SetPixels(px);
		tex.Apply(false, true);
		tex.hideFlags = HideFlags.HideAndDontSave;
		Sprite sp = Sprite.Create(tex, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f), 100f);
		sp.hideFlags = HideFlags.HideAndDontSave;
		return sp;
	}
}
