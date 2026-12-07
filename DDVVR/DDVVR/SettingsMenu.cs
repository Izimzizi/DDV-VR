using UnityEngine;

namespace DDVVR;

/// <summary>
/// The mod's own settings menu in the headset: a column of pages on the left, the chosen page's rows on the right.
/// Both stick clicks open and close it (or the older Y + left stick click hold); holding both stick clicks re-centres.
/// In the column: up / down picks a page, right, A or the trigger goes into it, B closes. On a page: up / down picks
/// a row, left / right changes it, A or the trigger toggles or runs it, B goes back to the column. The bumpers (Steam
/// Frame) or grips (other controllers) flip pages from anywhere.
/// Rows are in SettingsMenu.Pages.cs, the panel and its drawing in SettingsMenu.Panel.cs.
/// </summary>
internal static partial class SettingsMenu
{
	/// <summary>The menu is on screen (the game's input and the mod's hand actions keep still meanwhile).</summary>
	public static bool Open { get; private set; }

	/// <summary>Just closed: the buttons used in the menu are still down and must not reach the game.</summary>
	public static bool WaitRelease { get; private set; }

	// Which page is shown, which of its rows is picked, and whether the focus is on the page (else the column).
	private static int page;

	private static int row = -1;

	private static bool onPage;

	// Steam Frame button bits (FrameControls.Buttons) the menu reads.
	private const int DpadUp = 0x1, DpadDown = 0x2, DpadLeft = 0x4, DpadRight = 0x8, BumperLeft = 0x100, BumperRight = 0x200;

	private const float StickTilt = 0.6f;

	private const float RecentreHold = 0.8f, LegacyComboHold = 1.7f;

	private static int frameButtonsBefore;

	// Both stick clicks: when they went down (-1 = not down) and whether the hold already re-centred.
	private static float bothSticksAt = -1f;

	private static bool bothSticksRecentred;

	// Y + left stick click (the older way to open the menu).
	private static float comboAt = -1f;

	private static bool comboDone;

	/// <summary>Turns a held direction into steps: one at once, then repeats after a pause.</summary>
	private struct Repeater
	{
		private int heldDir;

		private float nextAt;

		internal bool Step(int dir)
		{
			float now = Time.unscaledTime;
			if (dir == 0)
			{
				heldDir = 0;
				return false;
			}
			if (dir != heldDir)
			{
				heldDir = dir;
				nextAt = now + 0.4f;
				return true;
			}
			if (now < nextAt)
			{
				return false;
			}
			nextAt = now + 0.12f;
			return true;
		}
	}

	private static Repeater vertical, horizontal;

	/// <summary>Every frame (VRBehaviour): opening gestures, then the menu's own input and drawing while it is open.</summary>
	public static void Tick()
	{
		if (!VRRig.Ready)
		{
			return;
		}
		if (WaitRelease && !AnyMenuButtonHeld())
		{
			WaitRelease = false;
		}
		WatchStickClicks();
		WatchLegacyCombo();
		int frameButtons = FrameControls.Buttons;
		int frameDown = frameButtons & ~frameButtonsBefore;
		frameButtonsBefore = frameButtons;
		if (!Open)
		{
			return;
		}
		if (!PanelReady)
		{
			Open = false;
			return;
		}
		if (Controls.Pressed(Hand.Main, Btn.Secondary))
		{
			if (!onPage)
			{
				Close();
				return;
			}
			onPage = false;
			Controls.Haptic(Hand.Main, 0.2f, 0.02f);
		}
		int flip = PageFlip(frameDown);
		if (flip != 0)
		{
			GoToPage(page + flip, onPage);
		}
		Direction(frameButtons, out int down, out int right);
		bool press = Controls.Pressed(Hand.Main, Btn.Primary) || Controls.Pressed(Hand.Main, Btn.Trigger);
		if (onPage)
		{
			OnPageInput(down, right, press);
		}
		else
		{
			OnColumnInput(down, right, press);
		}
		if (Open)
		{
			Draw();
		}
	}

	private static bool AnyMenuButtonHeld()
	{
		return Controls.Held(Hand.Main, Btn.Secondary) || Controls.Held(Hand.Main, Btn.Primary) || Controls.Held(Hand.Main, Btn.StickClick)
			|| Controls.Held(Hand.Main, Btn.Trigger) || Controls.Held(Hand.Off, Btn.Secondary) || Controls.Held(Hand.Off, Btn.StickClick);
	}

	// Both stick clicks: let go quickly = open / close; keep holding = re-centre the view (and leave the menu as it is).
	private static void WatchStickClicks()
	{
		bool mainDown = Controls.Held(Hand.Main, Btn.StickClick);
		bool offDown = Controls.Held(Hand.Off, Btn.StickClick);
		if (mainDown && offDown)
		{
			if (bothSticksAt < 0f)
			{
				bothSticksAt = Time.unscaledTime;
				bothSticksRecentred = false;
			}
			else if (!bothSticksRecentred && Time.unscaledTime - bothSticksAt > RecentreHold)
			{
				bothSticksRecentred = true;
				VRRig.I?.RequestRecenter(full: true);
				Controls.Haptic(Hand.Main, 0.6f, 0.1f);
				Controls.Haptic(Hand.Off, 0.6f, 0.1f);
			}
			return;
		}
		if (bothSticksAt < 0f || mainDown || offDown)
		{
			return;
		}
		bothSticksAt = -1f;
		if (!bothSticksRecentred && !ItemCalibration.Active)
		{
			ShowOrHide();
		}
	}

	private static void WatchLegacyCombo()
	{
		if (!Controls.Held(Hand.Off, Btn.Secondary) || !Controls.Held(Hand.Off, Btn.StickClick))
		{
			comboAt = -1f;
			comboDone = false;
			return;
		}
		if (comboAt < 0f)
		{
			comboAt = Time.unscaledTime;
		}
		else if (!comboDone && Time.unscaledTime - comboAt > LegacyComboHold)
		{
			comboDone = true;
			bothSticksAt = -1f;
			ShowOrHide();
		}
	}

	// The Steam Frame keeps its grips for grabbing, so its bumpers flip pages; other controllers use the grips.
	private static int PageFlip(int frameDown)
	{
		if (FrameControls.FrameActive)
		{
			return (frameDown & BumperLeft) != 0 ? -1 : (frameDown & BumperRight) != 0 ? 1 : 0;
		}
		return Controls.Pressed(Hand.Off, Btn.Grip) ? -1 : Controls.Pressed(Hand.Main, Btn.Grip) ? 1 : 0;
	}

	// The stick tilted further (either hand), overridden by the Frame's d-pad. down: +1 = next row, right: +1 = more.
	private static void Direction(int frameButtons, out int down, out int right)
	{
		Vector2 main = Controls.Stick(Hand.Main);
		Vector2 off = Controls.Stick(Hand.Off);
		Vector2 s = off.sqrMagnitude > main.sqrMagnitude ? off : main;
		down = s.y < -StickTilt ? 1 : s.y > StickTilt ? -1 : 0;
		right = s.x > StickTilt ? 1 : s.x < -StickTilt ? -1 : 0;
		if ((frameButtons & DpadUp) != 0)
		{
			down = -1;
		}
		else if ((frameButtons & DpadDown) != 0)
		{
			down = 1;
		}
		if ((frameButtons & DpadLeft) != 0)
		{
			right = -1;
		}
		else if ((frameButtons & DpadRight) != 0)
		{
			right = 1;
		}
	}

	private static void OnColumnInput(int down, int right, bool press)
	{
		if (vertical.Step(down))
		{
			GoToPage(page + down, stayOnPage: false);
		}
		bool enter = horizontal.Step(right) && right > 0;
		int first = FirstRow(page);
		if ((enter || press) && first >= 0)
		{
			onPage = true;
			row = first;
			Controls.Haptic(Hand.Main, 0.2f, 0.02f);
		}
	}

	private static void OnPageInput(int down, int right, bool press)
	{
		if (vertical.Step(down))
		{
			row = NextRow(down);
		}
		Row r = Current;
		if (r == null)
		{
			return;
		}
		if (horizontal.Step(right))
		{
			r.Step?.Invoke(right);
		}
		if (press)
		{
			if (r.Press != null)
			{
				r.Press();
			}
			else
			{
				r.Step?.Invoke(1);
			}
		}
	}

	private static void GoToPage(int index, bool stayOnPage)
	{
		int n = pages.Count;
		page = (index % n + n) % n;
		row = FirstRow(page);
		onPage = stayOnPage && row >= 0;
		Controls.Haptic(Hand.Main, 0.15f, 0.02f);
	}

	private static Row Current => row >= 0 && row < pages[page].Rows.Count ? pages[page].Rows[row] : null;

	private static int FirstRow(int pageIndex)
	{
		return pages[pageIndex].Rows.FindIndex(r => r.Heading == null);
	}

	/// <summary>The next row that can be picked, going <paramref name="dir"/> and wrapping round the page.</summary>
	private static int NextRow(int dir)
	{
		var rows = pages[page].Rows;
		int n = rows.Count;
		for (int k = 1; k <= n; k++)
		{
			int i = ((row + dir * k) % n + n) % n;
			if (rows[i].Heading == null)
			{
				return i;
			}
		}
		return row;
	}

	private static void ShowOrHide()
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
			BuildPages();
			if (!MakePanel())
			{
				return;
			}
			onPage = false;
			Open = true;
			SetPanelVisible(true);
			ScreenPlace.Again();
			Draw();
			Controls.Haptic(Hand.Off, 0.6f, 0.1f);
			Plugin.L.LogInfo("VR settings menu shown");
		}
		catch (System.Exception ex)
		{
			Open = false;
			Plugin.L.LogWarning("The VR settings menu could not open: " + ex.Message);
		}
	}

	private static void Close()
	{
		Open = false;
		WaitRelease = true;
		SetPanelVisible(false);
		Controls.Haptic(Hand.Off, 0.4f, 0.05f);
	}
}
