using System;
using UnityEngine;
using Mdl.Ui;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DDVVR;

// Pressing the VR screen with a fingertip, either hand.
//
// The fingertip is a point a little in front of each controller ([UI] FingerTip). Near the screen a dot shows
// where it is over; touching the screen's surface presses and clicks there at once (like a real button), pulling
// it back lets go. The game's menus get the same pointer events a mouse or a touch screen gives them (the game
// also runs on phones, so its menus take touches): enter / exit for the highlight, down / click / up, and drag
// (sliding a held finger 3 cm scrolls lists).
// The point on the screen is the texture pixel, which is a pixel of the game's own layout (VrScreen draws it at
// the window's size), so the game's raycasters find what is under it.
internal static class FingerTouch
{
	private sealed class Finger
	{
		public Hand Hand;
		public int Id;
		public PointerEventData Data;
		public GameObject Over;
		public bool Down;
		public bool Behind;
		// where the press started (the press stays there until the finger slides far enough to drag)
		public Vector3 PressAt;
		public Vector2 PressPx;
		public Transform Dot;
		public Material DotMat;
	}

	// how near the screen the dot shows, where a press starts and ends (real metres in front of the surface)
	private const float Near = 0.12f;
	private const float PressDepth = 0.008f;
	private const float LetGoAt = 0.013f;
	// a finger pushing in at an angle slides along the surface: only this much sliding (real metres) is a drag
	private const float DragAfter = 0.03f;

	private static readonly Finger[] fingers = { new Finger { Hand = Hand.Main, Id = 11 }, new Finger { Hand = Hand.Off, Id = 12 } };
	private static bool hooked;

	private static readonly Color DotIdle = new Color(1f, 1f, 1f, 0.85f);
	private static readonly Color DotPress = new Color(0.35f, 0.85f, 1f, 1f);

	/// <summary>A finger is pressing the screen (the mod's own buttons wait for it to let go).</summary>
	public static bool Pressing => fingers[0].Down || fingers[1].Down;

	public static void Tick()
	{
		if (!hooked && VRRig.I != null)
		{
			hooked = true;
			VRRig.OnPoseUpdated += Update;
		}
	}

	private static bool On => VRRig.Ready && Plugin.TouchMenus.Value && ScreenPlace.Current != ScreenPlace.Spot.Off;

	private static void Update()
	{
		VRRig rig = VRRig.I;
		EventSystem es = null;
		try
		{
			es = EventSystem.current;
		}
		catch
		{
		}
		foreach (Finger f in fingers)
		{
			try
			{
				Step(f, rig, es);
			}
			catch (Exception ex)
			{
				Plugin.Verbose("Finger touch: " + ex.Message);
				Lift(f, es);
			}
		}
	}

	private static void Step(Finger f, VRRig rig, EventSystem es)
	{
		if (!On || rig == null || !rig.TrackingValid || es == null || ScreenPlace.Current == ScreenPlace.Spot.Hud)
		{
			Lift(f, es);
			ShowDot(f, false, Vector3.zero, false);
			return;
		}
		Transform aim = f.Hand == Hand.Main ? rig.MainAim : rig.OffAim;
		// the aim's scale is the view's scale: the offset stays real metres
		Vector3 tip = aim.TransformPoint(Plugin.Vec(Plugin.FingerTip.Value));
		bool over = VrScreen.Main.Over(tip, out float front, out Vector2 uv);
		front /= Mathf.Max(1e-4f, VRRig.S);
		if (!over || front > Near || front < -0.08f)
		{
			// off the screen, too far, or well through it: no touch
			if (!over || front > Near)
			{
				f.Behind = false;
			}
			Lift(f, es);
			ShowDot(f, false, Vector3.zero, false);
			return;
		}
		if (front < 0f && !f.Down && !f.Behind && f.Data == null)
		{
			// came in from behind or the side: not a press until it has been in front again
			f.Behind = true;
		}
		if (f.Behind)
		{
			if (front > LetGoAt)
			{
				f.Behind = false;
			}
			ShowDot(f, false, Vector3.zero, false);
			return;
		}

		Vector2 px = new Vector2(uv.x * VrScreen.Width, uv.y * VrScreen.Height);
		Vector3 onSurface = VrScreen.Main.OnQuad(uv);
		bool slid = f.Down && (onSurface - f.PressAt).magnitude / Mathf.Max(1e-4f, VRRig.S) > DragAfter;
		if (f.Down && !slid && !f.Data.dragging)
		{
			// held still on the press point
			px = f.PressPx;
		}
		if (f.Data == null)
		{
			f.Data = new PointerEventData(es);
			f.Data.pointerId = f.Id;
			f.Data.button = PointerEventData.InputButton.Left;
		}
		PointerEventData d = f.Data;
		d.delta = px - d.position;
		d.position = px;
		RaycastResult hit = Hit(es, d);
		d.pointerCurrentRaycast = hit;
		GameObject target = hit.gameObject;
		Hover(f, target);

		if (!f.Down && front <= PressDepth)
		{
			f.PressAt = onSurface;
			f.PressPx = px;
			Press(f, target, hit);
		}
		else if (f.Down && front >= LetGoAt)
		{
			Release(f, target);
		}
		else if (f.Down && slid)
		{
			Drag(f);
		}
		ShowDot(f, true, f.Down && !d.dragging ? f.PressAt : onSurface, f.Down);
	}

	private static RaycastResult Hit(EventSystem es, PointerEventData d)
	{
		var results = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
		es.RaycastAll(d, results);
		for (int i = 0; i < results.Count; i++)
		{
			if (results[i].gameObject != null)
			{
				return results[i];
			}
		}
		return default;
	}

	private static void Hover(Finger f, GameObject target)
	{
		PointerEventData d = f.Data;
		if (Same(f.Over, target))
		{
			return;
		}
		if (f.Over != null && !f.Over.WasCollected)
		{
			ExecuteEvents.ExecuteHierarchy(f.Over, d, ExecuteEvents.pointerExitHandler);
		}
		f.Over = target;
		d.pointerEnter = target;
		if (target != null)
		{
			GameObject h = ExecuteEvents.ExecuteHierarchy(target, d, ExecuteEvents.pointerEnterHandler);
			if (h != null && Plugin.Haptics.Value)
			{
				Controls.Haptic(f.Hand, 0.08f, 0.01f);
			}
		}
	}

	private static void Press(Finger f, GameObject target, RaycastResult hit)
	{
		PointerEventData d = f.Data;
		f.Down = true;
		d.eligibleForClick = true;
		d.delta = Vector2.zero;
		d.dragging = false;
		d.useDragThreshold = true;
		d.pressPosition = d.position;
		d.pointerPressRaycast = hit;
		d.clickTime = Time.unscaledTime;
		d.clickCount = 1;
		GameObject pressed = null;
		GameObject drag = null;
		GameObject hitGo = target;
		if (target == null || ExecuteEvents.GetEventHandler<IPointerClickHandler>(target) == null)
		{
			// some of the game's bars (menu tabs) take no raycasts while it is in gamepad mode: find the button
			GameObject b = ButtonAt(d.position);
			if (b != null)
			{
				target = b;
			}
		}
		if (target != null)
		{
			pressed = ExecuteEvents.ExecuteHierarchy(target, d, ExecuteEvents.pointerDownHandler) ?? ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
			drag = ExecuteEvents.GetEventHandler<IDragHandler>(target);
			if (drag != null)
			{
				ExecuteEvents.Execute(drag, d, ExecuteEvents.initializePotentialDrag);
			}
		}
		d.pointerPress = pressed;
		d.rawPointerPress = target;
		d.pointerDrag = drag;
		// the press acts at once, not on letting go
		if (pressed != null)
		{
			Click(pressed, d);
		}
		d.eligibleForClick = false;
		if (pressLogs++ < 60)
		{
			Plugin.L.LogInfo("Finger press at " + d.position.ToString("F0") + ": hit " + (hitGo != null ? Util.Path(hitGo.transform) : "nothing") + (Same(hitGo, target) ? "" : ", button found under it: " + Util.Path(target.transform)) + " -> " + (pressed != null ? pressed.name : "no button"));
		}
		if (Plugin.Haptics.Value)
		{
			Controls.Haptic(f.Hand, 0.35f, 0.02f);
		}
	}

	private static int pressLogs;

	private static void Click(GameObject pressed, PointerEventData d)
	{
		ExecuteEvents.Execute(pressed, d, ExecuteEvents.pointerClickHandler);
		// The game's TemplateButton (menu tabs, the inventory's side bar...) ignores clicks on PC while the mouse
		// cursor is hidden, which it always is in gamepad mode; it then does what the click would have done:
		// its OnClicked event, unless the button is off or the game blocks shortcuts right now.
		try
		{
			TemplateButton tb = pressed.GetComponent<TemplateButton>();
			if (tb == null || !tb.IsInteractable || Cursor.visible)
			{
				return;
			}
			UiRoot root = BaseUiRoot.Instance?.TryCast<UiRoot>();
			if (root != null && root.ShouldBlockShortcuts)
			{
				return;
			}
			tb.OnClicked?.Invoke();
		}
		catch (Exception ex)
		{
			Plugin.Verbose("Finger click: " + ex.Message);
		}
	}

	// The game's visible button under a screen point (the topmost canvas, the deepest in it), found without the
	// raycasters. Only on a press, so the search over all buttons is fine.
	private static GameObject ButtonAt(Vector2 px)
	{
		GameObject best = null;
		int bestOrder = int.MinValue, bestDepth = -1;
		try
		{
			foreach (BaseButton b in UnityEngine.Object.FindObjectsByType<BaseButton>(FindObjectsSortMode.None))
			{
				Consider(b, px, ref best, ref bestOrder, ref bestDepth);
			}
			foreach (Selectable b in UnityEngine.Object.FindObjectsByType<Selectable>(FindObjectsSortMode.None))
			{
				if (b != null && b.isActiveAndEnabled && b.interactable)
				{
					Consider(b, px, ref best, ref bestOrder, ref bestDepth);
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.Verbose("Finger touch button search: " + ex.Message);
		}
		return best;
	}

	private static void Consider(Component b, Vector2 px, ref GameObject best, ref int bestOrder, ref int bestDepth)
	{
		if (b == null || !b.gameObject.activeInHierarchy)
		{
			return;
		}
		RectTransform rt = b.GetComponent<RectTransform>();
		Canvas c = b.GetComponentInParent<Canvas>();
		if (rt == null || c == null)
		{
			return;
		}
		Canvas root = c.rootCanvas;
		Camera cam = root.worldCamera;
		if (cam == null || (cam.Pointer != VrScreen.Cam.Pointer && !VrScreen.IsMenuCam(cam)))
		{
			return;
		}
		if (!RectTransformUtility.RectangleContainsScreenPoint(rt, px, cam))
		{
			return;
		}
		foreach (CanvasGroup g in b.GetComponentsInParent<CanvasGroup>())
		{
			if (g != null && g.alpha < 0.05f)
			{
				return;
			}
		}
		int order = root.sortingOrder;
		int depth = 0;
		for (Transform t = b.transform; t != null; t = t.parent)
		{
			depth++;
		}
		if (order > bestOrder || (order == bestOrder && depth > bestDepth))
		{
			best = b.gameObject;
			bestOrder = order;
			bestDepth = depth;
		}
	}

	private static void Drag(Finger f)
	{
		PointerEventData d = f.Data;
		GameObject drag = d.pointerDrag;
		if (drag == null || drag.WasCollected)
		{
			return;
		}
		if (!d.dragging)
		{
			ExecuteEvents.Execute(drag, d, ExecuteEvents.beginDragHandler);
			d.dragging = true;
			d.eligibleForClick = false;
			if (d.pointerPress != null && !Same(d.pointerPress, drag))
			{
				ExecuteEvents.Execute(d.pointerPress, d, ExecuteEvents.pointerUpHandler);
				d.pointerPress = null;
				d.rawPointerPress = null;
			}
		}
		ExecuteEvents.Execute(drag, d, ExecuteEvents.dragHandler);
	}

	private static void Release(Finger f, GameObject unused)
	{
		PointerEventData d = f.Data;
		f.Down = false;
		GameObject pressed = d.pointerPress;
		if (pressed != null && !pressed.WasCollected)
		{
			ExecuteEvents.Execute(pressed, d, ExecuteEvents.pointerUpHandler);
		}
		if (d.dragging && d.pointerDrag != null && !d.pointerDrag.WasCollected)
		{
			ExecuteEvents.Execute(d.pointerDrag, d, ExecuteEvents.endDragHandler);
		}
		d.dragging = false;
		d.pointerPress = null;
		d.rawPointerPress = null;
		d.pointerDrag = null;
		d.eligibleForClick = false;
	}

	// The finger left: finish a press without a click, leave the highlight.
	private static void Lift(Finger f, EventSystem es)
	{
		if (f.Data == null)
		{
			f.Down = false;
			return;
		}
		PointerEventData d = f.Data;
		if (f.Down)
		{
			d.eligibleForClick = false;
			Release(f, null);
		}
		if (f.Over != null && !f.Over.WasCollected)
		{
			ExecuteEvents.ExecuteHierarchy(f.Over, d, ExecuteEvents.pointerExitHandler);
		}
		f.Over = null;
		f.Data = null;
	}

	private static bool Same(GameObject a, GameObject b)
	{
		if (a == null || b == null)
		{
			return a == null && b == null;
		}
		return a.Pointer == b.Pointer;
	}

	private static void ShowDot(Finger f, bool on, Vector3 at, bool down)
	{
		if (!on)
		{
			if (f.Dot != null && f.Dot.gameObject.activeSelf)
			{
				f.Dot.gameObject.SetActive(false);
			}
			return;
		}
		if (f.Dot == null)
		{
			GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
			UnityEngine.Object.Destroy(go.GetComponent<Collider>());
			go.name = "VR_FingerDot";
			go.layer = UiPass.Layer;
			UnityEngine.Object.DontDestroyOnLoad(go);
			f.DotMat = Util.MakeUnlitMaterial(DotIdle, 4001);
			go.GetComponent<MeshRenderer>().sharedMaterial = f.DotMat;
			f.Dot = go.transform;
		}
		if (!f.Dot.gameObject.activeSelf)
		{
			f.Dot.gameObject.SetActive(true);
		}
		f.Dot.position = at;
		f.Dot.localScale = Vector3.one * ((down ? 0.009f : 0.012f) * VRRig.S);
		f.DotMat.color = down ? DotPress : DotIdle;
	}
}
