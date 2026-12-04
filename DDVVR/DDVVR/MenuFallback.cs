using System;
using System.Text;
using Rewired;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DDVVR;

// Added fix: on the title / start menu, the game sometimes ignores the virtual pad
// (Steam Frame creates many fake "Steam Controller" pads). This clicks the start
// menu's buttons directly when you press A / d-pad on the VR controllers, and logs
// what the menu is doing so the real cause can be found.
internal static class MenuFallback
{
	private const uint BitSouth = 1u;
	private const uint BitUp = 2u;
	private const uint BitDown = 4u;

	private static GameObject startMenu;
	private static float nextFind;
	private static float nextDiag;
	private static int diagCount;
	private static uint prevButtons;
	private static float lastClick = -10f;
	private static bool announced;
	private static int vrPresses;
	private static int padPresses;

	// The title / start menu is up (checked once a second).
	public static bool OnStartMenu => startMenu != null;

	public static void Tick()
	{
		try
		{
			TickInner();
		}
		catch (Exception ex)
		{
			if (diagCount++ < 40)
			{
				Plugin.L.LogWarning("Menu fallback: " + ex.Message);
			}
		}
	}

	private static void TickInner()
	{
		float now = Time.unscaledTime;
		if (now > nextFind)
		{
			nextFind = now + 1f;
			FocusFix();
			startMenu = GameObject.Find("NewStartMenu(Clone)");
			if (startMenu != null && !startMenu.activeInHierarchy)
			{
				startMenu = null;
			}
			if (startMenu != null && !announced)
			{
				announced = true;
				Plugin.L.LogInfo("Menu fallback: start menu found - A / d-pad on the VR controllers will press its buttons directly");
				DumpMenu();
			}
		}
		// A, and up / down on the d-pad or the left stick
		float y = Controls.Stick(Hand.Off).y;
		uint b = (Controls.Held(Hand.Main, Btn.Primary) ? BitSouth : 0u)
			| (((Controls.ExtraHeld & Extra.DpadUp) != 0 || y > 0.6f) ? BitUp : 0u)
			| (((Controls.ExtraHeld & Extra.DpadDown) != 0 || y < -0.6f) ? BitDown : 0u);
		uint pressedNow = b & ~prevButtons;
		prevButtons = b;
		if (startMenu == null)
		{
			return;
		}
		if (pressedNow != 0)
		{
			vrPresses++;
		}
		try
		{
			if (ReInput.isReady)
			{
				for (int i = 0; i < ReInput.controllers.joystickCount; i++)
				{
					Joystick j = ReInput.controllers.Joysticks[i];
					if (j != null && !(j.name ?? "").Contains("Steam") && j.GetAnyButtonDown())
					{
						padPresses++;
					}
				}
			}
		}
		catch
		{
		}
		EventSystem es = EventSystem.current;
		if (now > nextDiag && diagCount < 40)
		{
			nextDiag = now + 3f;
			diagCount++;
			Diag(es);
		}
		if (pressedNow == 0)
		{
			return;
		}
		// The game's start menu is driven by NewStartMenu._trigger (its main loop waits for it),
		// not by Unity UI buttons. Pressing A on the main panel sets it to Play (= Continue / New game).
		Mdl.Ui.NewStartMenu nsm = startMenu.GetComponent<Mdl.Ui.NewStartMenu>();
		if (nsm != null)
		{
			float mainAlpha = (nsm._mainPanel != null) ? nsm._mainPanel.alpha : -1f;
			if ((pressedNow & BitSouth) != 0 && now - lastClick > 1.5f)
			{
				float startAlpha = (nsm._startPanel != null && nsm._startPanel.gameObject.activeInHierarchy) ? nsm._startPanel.alpha : 0f;
				bool mainShown = mainAlpha > 0.5f && nsm._mainPanel.gameObject.activeInHierarchy && nsm._mainPanel.interactable;
				if (mainShown && startAlpha < 0.1f && nsm._trigger == Mdl.Ui.NewStartMenu.Trigger.None)
				{
					lastClick = now;
					nsm._trigger = Mdl.Ui.NewStartMenu.Trigger.Play;
					Plugin.L.LogInfo("Menu fallback: A on the main menu -> start menu trigger set to Play (Continue)");
				}
				else
				{
					Plugin.L.LogInfo("Menu fallback: A pressed, not on the main menu yet (main panel alpha " + mainAlpha.ToString("F2") + ", trigger " + nsm._trigger.ToString() + ")");
				}
			}
			return;
		}
		GameObject sel = (es != null) ? es.currentSelectedGameObject : null;
		if (sel == null || !sel.activeInHierarchy)
		{
			Selectable first = FirstSelectable();
			if (first != null && es != null)
			{
				es.SetSelectedGameObject(first.gameObject);
				sel = first.gameObject;
				Plugin.L.LogInfo("Menu fallback: nothing was selected, selected " + Util.Path(first.transform));
			}
		}
		if (sel == null)
		{
			Plugin.L.LogInfo("Menu fallback: VR press, but no button to select on the start menu");
			return;
		}
		if ((pressedNow & (BitUp | BitDown)) != 0)
		{
			Selectable s = sel.GetComponent<Selectable>();
			Selectable next = (s == null) ? null : (((pressedNow & BitUp) != 0) ? s.FindSelectableOnUp() : s.FindSelectableOnDown());
			if (next != null && es != null)
			{
				es.SetSelectedGameObject(next.gameObject);
				Plugin.L.LogInfo("Menu fallback: moved to " + Util.Path(next.transform));
			}
		}
		if ((pressedNow & BitSouth) != 0 && now - lastClick > 1.5f)
		{
			Button btn = sel.GetComponent<Button>();
			if (btn != null && btn.IsInteractable())
			{
				lastClick = now;
				Plugin.L.LogInfo("Menu fallback: clicking " + Util.Path(sel.transform));
				btn.onClick.Invoke();
			}
			else if (btn == null)
			{
				lastClick = now;
				Plugin.L.LogInfo("Menu fallback: sending submit + click to " + Util.Path(sel.transform));
				try
				{
					ExecuteEvents.Execute<ISubmitHandler>(sel, new BaseEventData(es), ExecuteEvents.submitHandler);
				}
				catch (Exception ex)
				{
					Plugin.L.LogWarning("Menu fallback: submit failed: " + ex.Message);
				}
				try
				{
					PointerEventData ped = new PointerEventData(es);
					ped.button = PointerEventData.InputButton.Left;
					ExecuteEvents.Execute<IPointerClickHandler>(sel, ped, ExecuteEvents.pointerClickHandler);
				}
				catch (Exception ex2)
				{
					Plugin.L.LogWarning("Menu fallback: click failed: " + ex2.Message);
				}
			}
			else
			{
				Plugin.L.LogInfo("Menu fallback: A pressed on " + Util.Path(sel.transform) + " but it is not interactable right now");
			}
		}
	}

	private static bool focusLogged;

	private static void FocusFix()
	{
		try
		{
			if (ReInput.isReady && ReInput.configuration.ignoreInputWhenAppNotInFocus)
			{
				InputManager_Base im = UnityEngine.Object.FindObjectOfType<InputManager_Base>();
				Rewired.Data.ConfigVars cv = (im != null && im.userData != null) ? im.userData.ConfigVars : null;
				if (cv != null && cv.platformVars_windowsStandalone != null)
				{
					cv.platformVars_windowsStandalone.ignoreInputWhenAppNotInFocus = false;
				}
				Plugin.L.LogInfo("Focus fix: setting changed in " + ((cv != null) ? "Rewired config" : "nothing (config not found)") + ", Rewired now reports " + ReInput.configuration.ignoreInputWhenAppNotInFocus);
				Plugin.L.LogInfo("Focus fix: Rewired was set to ignore input when the window is not focused - switched that off (window focused now: " + Application.isFocused + ")");
				focusLogged = true;
			}
			else if (ReInput.isReady && !focusLogged)
			{
				focusLogged = true;
				Plugin.L.LogInfo("Focus fix: Rewired already reads input when unfocused (window focused now: " + Application.isFocused + ")");
			}
		}
		catch (Exception ex)
		{
			if (!focusLogged)
			{
				focusLogged = true;
				Plugin.L.LogWarning("Focus fix failed: " + ex.Message);
			}
		}
	}

	private static void DumpMenu()
	{
		try
		{
			StringBuilder sb = new StringBuilder("Menu fallback: start menu contents:");
			int n = 0;
			foreach (Selectable s in startMenu.GetComponentsInChildren<Selectable>(true))
			{
				if (s != null && n++ < 30)
				{
					sb.Append("\n  selectable ").Append(Util.Path(s.transform)).Append(" [").Append(s.GetIl2CppType().FullName).Append(s.gameObject.activeInHierarchy ? ", shown" : ", hidden").Append(s.IsInteractable() ? "" : ", locked").Append(']');
				}
			}
			int m = 0;
			foreach (MonoBehaviour mb in startMenu.GetComponentsInChildren<MonoBehaviour>(true))
			{
				if (mb == null)
				{
					continue;
				}
				string nm = mb.name.ToLowerInvariant();
				string tn = mb.GetIl2CppType().FullName;
				if ((nm.Contains("button") || nm.Contains("continue") || nm.Contains("play") || nm.Contains("press") || nm.Contains("load") || tn.ToLowerInvariant().Contains("button")) && m++ < 40)
				{
					sb.Append("\n  ").Append(Util.Path(mb.transform)).Append(" [").Append(tn).Append(mb.gameObject.activeInHierarchy ? ", shown" : ", hidden").Append(']');
				}
			}
			if (n == 0 && m == 0)
			{
				sb.Append(" nothing that looks like a button");
			}
			Plugin.L.LogInfo(sb.ToString());
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Menu fallback: dump failed: " + ex.Message);
		}
	}

	private static Selectable FirstSelectable()
	{
		foreach (Selectable s in startMenu.GetComponentsInChildren<Selectable>(false))
		{
			if (s != null && s.gameObject.activeInHierarchy && s.IsInteractable())
			{
				return s;
			}
		}
		return null;
	}

	private static void Diag(EventSystem es)
	{
		StringBuilder sb = new StringBuilder("Menu fallback diag: ");
		if (es == null)
		{
			sb.Append("no EventSystem");
		}
		else
		{
			sb.Append("EventSystem ").Append(es.name).Append(es.isActiveAndEnabled ? " on" : " OFF");
			BaseInputModule m = es.currentInputModule;
			sb.Append(", input module ").Append((m != null) ? (m.GetIl2CppType().Name + (m.isActiveAndEnabled ? " on" : " OFF")) : "none");
			GameObject sel = es.currentSelectedGameObject;
			sb.Append(", selected ").Append((sel != null) ? Util.Path(sel.transform) : "nothing");
		}
		sb.Append(", window focused ").Append(Application.isFocused);
		try
		{
			sb.Append(", game Input: blocked ").Append(global::Input.IsInputBlocked).Append(", ready ").Append(global::Input.IsReady).Append(", has pad ").Append(global::Input.HasGameController());
		}
		catch (Exception exg)
		{
			sb.Append(", game Input error: ").Append(exg.Message);
		}
		try
		{
			if (ReInput.isReady)
			{
				sb.Append(", Rewired ignores unfocused ").Append(ReInput.configuration.ignoreInputWhenAppNotInFocus);
			}
		}
		catch
		{
		}
		try
		{
			Mdl.Ui.NewStartMenu nsm = startMenu.GetComponent<Mdl.Ui.NewStartMenu>();
			if (nsm != null)
			{
				sb.Append(", start menu: trigger ").Append(nsm._trigger.ToString());
				sb.Append(", 'press any key' panel ").Append((nsm._startPanel != null) ? (nsm._startPanel.alpha.ToString("F2") + (nsm._startPanel.gameObject.activeInHierarchy ? " shown" : " hidden")) : "-");
				sb.Append(", main panel ").Append((nsm._mainPanel != null) ? (nsm._mainPanel.alpha.ToString("F2") + (nsm._mainPanel.gameObject.activeInHierarchy ? " shown" : " hidden") + (nsm._mainPanel.interactable ? " interactable" : " locked")) : "-");
				sb.Append(", popups showing ").Append(nsm._inShowPopup);
			}
			else
			{
				sb.Append(", start menu: no NewStartMenu component");
			}
		}
		catch (Exception ex)
		{
			sb.Append(", start menu state error: ").Append(ex.Message);
		}
		sb.Append(", buttons:");
		int n = 0;
		foreach (Button bt in startMenu.GetComponentsInChildren<Button>(false))
		{
			if (bt != null && n++ < 8)
			{
				sb.Append(' ').Append(bt.name).Append(bt.IsInteractable() ? "" : "(locked)");
			}
		}
		sb.Append(", since last report: VR presses ").Append(vrPresses).Append(", presses the game saw on the Xbox pad ").Append(padPresses);
		vrPresses = 0;
		padPresses = 0;
		Plugin.L.LogInfo(sb.ToString());
	}
}
