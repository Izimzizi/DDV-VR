using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace DreamlightVR;

// Controller input of the bridge: one action set (trigger, grip, primary
// and secondary button, stick click, stick, haptics, grip pose) for both hands, bound for Quest (Touch), Index, the
// Khronos simple controller and the Steam Frame, plus the extra action set (A, B, X, Y, d-pad, bumpers,
// Menu, View) for the Frame layout. The results are published where the mod reads them (FrameControls.Buttons,
// FrameActive), so Controls, SteamPad and the settings menu work the same on both bridges.
internal static unsafe partial class OwnXR
{
	private static delegate* unmanaged<ulong, XrActionSetCreateInfo*, ulong*, int> xrCreateActionSet;
	private static delegate* unmanaged<ulong, XrActionCreateInfo*, ulong*, int> xrCreateAction;
	private static delegate* unmanaged<ulong, XrInteractionProfileSuggestedBinding*, int> xrSuggestInteractionProfileBindings;
	private static delegate* unmanaged<ulong, XrSessionActionSetsAttachInfo*, int> xrAttachSessionActionSets;
	private static delegate* unmanaged<ulong, XrActionsSyncInfo*, int> xrSyncActions;
	private static delegate* unmanaged<ulong, XrActionStateGetInfo*, XrActionStateBoolean*, int> xrGetActionStateBoolean;
	private static delegate* unmanaged<ulong, XrActionStateGetInfo*, XrActionStateFloat*, int> xrGetActionStateFloat;
	private static delegate* unmanaged<ulong, XrActionStateGetInfo*, XrActionStateVector2f*, int> xrGetActionStateVector2f;
	private static delegate* unmanaged<ulong, XrHapticActionInfo*, XrHapticVibration*, int> xrApplyHapticFeedback;
	private static delegate* unmanaged<ulong, ulong, XrInteractionProfileState*, int> xrGetCurrentInteractionProfile;

	private static ulong mainSet;
	private static ulong extraSet;
	private static bool inputReady;
	private static bool extraAttached;
	private static volatile bool profileDirty;

	private static ulong aTrigger, aGrip, aPrimary, aSecondary, aStickClick, aStick, aHaptic, aPose, aAim;
	// finger touch (capacitive): the index on the trigger, the thumb anywhere on the top (stick, thumb rest, face buttons)
	// the thumb's touch sensors as three actions (stick; face buttons; thumb rest / trackpad), so the log tells which
	// one reports a touch (test: the thumb stayed closed with the stick let go)
	private static ulong aTriggerTouch, aThumbTouch, aThumbButtons, aThumbRest;
	private static readonly bool[,] thumbSrc = new bool[2, 3];
	private static int thumbLogs;
	private static readonly ulong[] extraActions = new ulong[FrameControls.Extras.Length];
	private static readonly ulong[] handPath = new ulong[2];
	private static readonly ulong[] handSpace = new ulong[2];
	// the runtime's aim pose (input/aim/pose), only to know how it sits on the grip pose
	private static readonly ulong[] aimSpace = new ulong[2];
	private static readonly XrPosef[] aimInGrip = new XrPosef[2];
	private static readonly bool[] hasAim = new bool[2];
	private static readonly XrPosef[] lastHand = new XrPosef[2] { XrPosef.Identity, XrPosef.Identity };
	private static readonly string[] lastProfile = new string[2];

	// cached state, read once per Unity frame after xrSyncActions
	private static int syncedFrame = -1;
	private static readonly float[] trigger = new float[2];
	private static readonly float[] grip = new float[2];
	private static readonly bool[] primary = new bool[2];
	private static readonly bool[] secondary = new bool[2];
	private static readonly bool[] stickClick = new bool[2];
	private static readonly Vector2[] stick = new Vector2[2];
	private static readonly bool[] triggerTouch = new bool[2];
	private static readonly bool[] thumbTouch = new bool[2];
	// whether the controller has that touch sensor bound at all (else the fingers go by the trigger's pull / the stick)
	private static readonly bool[] hasTriggerTouch = new bool[2];
	private static readonly bool[] hasThumbTouch = new bool[2];
	private static int syncErrors;
	private static int pressLogs;
	private static int prevExtra;

	private static void LoadInputFunctions()
	{
		xrCreateActionSet = (delegate* unmanaged<ulong, XrActionSetCreateInfo*, ulong*, int>)Need("xrCreateActionSet");
		xrCreateAction = (delegate* unmanaged<ulong, XrActionCreateInfo*, ulong*, int>)Need("xrCreateAction");
		xrSuggestInteractionProfileBindings = (delegate* unmanaged<ulong, XrInteractionProfileSuggestedBinding*, int>)Need("xrSuggestInteractionProfileBindings");
		xrAttachSessionActionSets = (delegate* unmanaged<ulong, XrSessionActionSetsAttachInfo*, int>)Need("xrAttachSessionActionSets");
		xrSyncActions = (delegate* unmanaged<ulong, XrActionsSyncInfo*, int>)Need("xrSyncActions");
		xrGetActionStateBoolean = (delegate* unmanaged<ulong, XrActionStateGetInfo*, XrActionStateBoolean*, int>)Need("xrGetActionStateBoolean");
		xrGetActionStateFloat = (delegate* unmanaged<ulong, XrActionStateGetInfo*, XrActionStateFloat*, int>)Need("xrGetActionStateFloat");
		xrGetActionStateVector2f = (delegate* unmanaged<ulong, XrActionStateGetInfo*, XrActionStateVector2f*, int>)Need("xrGetActionStateVector2f");
		xrApplyHapticFeedback = (delegate* unmanaged<ulong, XrHapticActionInfo*, XrHapticVibration*, int>)Need("xrApplyHapticFeedback");
		xrGetCurrentInteractionProfile = (delegate* unmanaged<ulong, ulong, XrInteractionProfileState*, int>)Need("xrGetCurrentInteractionProfile");
	}

	private static void ResetInput()
	{
		inputReady = false;
		extraAttached = false;
		mainSet = extraSet = 0;
		handSpace[0] = handSpace[1] = 0;
		aimSpace[0] = aimSpace[1] = 0;
		hasAim[0] = hasAim[1] = false;
		lastProfile[0] = lastProfile[1] = null;
		FrameControls.Active = false;
		FrameControls.FrameActive = false;
		FrameControls.Buttons = 0;
	}

	private static ulong XrPath(string s)
	{
		byte[] b = Encoding.ASCII.GetBytes(s + "\0");
		ulong p = 0;
		fixed (byte* n = b)
		{
			return xrStringToPath(instance, n, &p) >= 0 ? p : 0;
		}
	}

	private static string PathStr(ulong path)
	{
		if (path == 0)
		{
			return "";
		}
		byte* buf = stackalloc byte[256];
		uint n = 0;
		return xrPathToString(instance, path, 256, &n, buf) >= 0 ? Marshal.PtrToStringAnsi((IntPtr)buf) : ("path#" + path);
	}

	private static ulong CreateSet(string name, string label, uint priority)
	{
		XrActionSetCreateInfo ci = default;
		ci.Type = XrT.TypeActionSetCreateInfo;
		CopyStr(ci.ActionSetName, name, 64);
		CopyStr(ci.LocalizedActionSetName, label, 128);
		ci.Priority = priority;
		ulong set = 0;
		int r = xrCreateActionSet(instance, &ci, &set);
		if (r < 0)
		{
			throw new Exception("xrCreateActionSet " + name + " failed (" + Result(r) + ")");
		}
		return set;
	}

	private static ulong CreateAction(ulong set, string name, string label, int type, bool perHand)
	{
		XrActionCreateInfo ci = default;
		ci.Type = XrT.TypeActionCreateInfo;
		CopyStr(ci.ActionName, name, 64);
		CopyStr(ci.LocalizedActionName, label, 128);
		ci.ActionType = type;
		ulong a = 0;
		int r;
		fixed (ulong* hp = handPath)
		{
			if (perHand)
			{
				ci.CountSubactionPaths = 2;
				ci.SubactionPaths = (IntPtr)hp;
			}
			r = xrCreateAction(set, &ci, &a);
		}
		if (r < 0)
		{
			Warn("xrCreateAction " + name + " failed (" + Result(r) + ")");
			return 0;
		}
		return a;
	}

	private static void CreateInput()
	{
		handPath[0] = XrPath("/user/hand/left");
		handPath[1] = XrPath("/user/hand/right");
		mainSet = CreateSet("ddvvr", "DreamlightVR", 0);
		aTrigger = CreateAction(mainSet, "trigger", "Trigger", XrT.ActionFloat, true);
		aGrip = CreateAction(mainSet, "grip", "Grip", XrT.ActionFloat, true);
		aPrimary = CreateAction(mainSet, "primary", "Primary button (A / X)", XrT.ActionBoolean, true);
		aSecondary = CreateAction(mainSet, "secondary", "Secondary button (B / Y)", XrT.ActionBoolean, true);
		aStickClick = CreateAction(mainSet, "stick_click", "Thumbstick click", XrT.ActionBoolean, true);
		aStick = CreateAction(mainSet, "stick", "Thumbstick", XrT.ActionVector2f, true);
		aHaptic = CreateAction(mainSet, "haptic", "Vibration", XrT.ActionVibration, true);
		aPose = CreateAction(mainSet, "hand_pose", "Hand pose", XrT.ActionPose, true);
		aAim = CreateAction(mainSet, "aim_pose", "Aim pose", XrT.ActionPose, true);
		aTriggerTouch = CreateAction(mainSet, "trigger_touch", "Index finger on the trigger", XrT.ActionBoolean, true);
		aThumbTouch = CreateAction(mainSet, "thumb_touch", "Thumb on the stick", XrT.ActionBoolean, true);
		aThumbButtons = CreateAction(mainSet, "thumb_touch_buttons", "Thumb on a face button", XrT.ActionBoolean, true);
		aThumbRest = CreateAction(mainSet, "thumb_touch_rest", "Thumb on the thumb rest", XrT.ActionBoolean, true);
		bool extras = Plugin.FrameBindings.Value;
		if (extras)
		{
			// same names as before, so rebinds made in SteamVR's binding screen carry over
			extraSet = CreateSet("ddvvr_extra", "DreamlightVR extra buttons", 0);
			for (int i = 0; i < FrameControls.Extras.Length; i++)
			{
				extraActions[i] = CreateAction(extraSet, FrameControls.Extras[i].id, FrameControls.Extras[i].label, XrT.ActionBoolean, false);
			}
		}
		SuggestStandardProfiles();
		if (frameExt && extras)
		{
			SuggestFrame();
		}
		else if (extras)
		{
			Log("Steam Frame profile not used (" + (Plugin.FrameBindings.Value ? "the runtime has no " + ExtFrame : "FrameBindings off") + ")");
		}
		ulong* sets = stackalloc ulong[2];
		sets[0] = mainSet;
		sets[1] = extraSet;
		XrSessionActionSetsAttachInfo ai = new XrSessionActionSetsAttachInfo { Type = XrT.TypeSessionActionSetsAttachInfo, CountActionSets = extraSet != 0 ? 2u : 1u, ActionSets = (IntPtr)sets };
		int r = xrAttachSessionActionSets(session, &ai);
		if (r < 0)
		{
			throw new Exception("xrAttachSessionActionSets failed (" + Result(r) + ")");
		}
		extraAttached = extraSet != 0;
		FrameControls.Active = extraAttached;
		for (int h = 0; h < 2; h++)
		{
			XrActionSpaceCreateInfo sci = new XrActionSpaceCreateInfo { Type = XrT.TypeActionSpaceCreateInfo, Action = aPose, SubactionPath = handPath[h], PoseInActionSpace = XrPosef.Identity };
			ulong sp = 0;
			r = xrCreateActionSpace(session, &sci, &sp);
			if (r < 0)
			{
				Warn("hand space " + h + " failed (" + Result(r) + ")");
			}
			handSpace[h] = sp;
			sci.Action = aAim;
			sp = 0;
			r = xrCreateActionSpace(session, &sci, &sp);
			if (r < 0)
			{
				Warn("aim space " + h + " failed (" + Result(r) + ")");
			}
			aimSpace[h] = sp;
		}
		inputReady = true;
		profileDirty = true;
		Log("controller actions attached" + (extraAttached ? " (with the extra buttons)" : ""));
	}

	private struct Bind
	{
		public ulong Action;
		public string Path;

		public Bind(ulong a, string p)
		{
			Action = a;
			Path = p;
		}
	}

	private static void Both(List<Bind> l, ulong a, string input)
	{
		l.Add(new Bind(a, "/user/hand/left/" + input));
		l.Add(new Bind(a, "/user/hand/right/" + input));
	}

	private static List<Bind> TouchBindings()
	{
		List<Bind> l = new List<Bind>();
		Both(l, aTrigger, "input/trigger/value");
		Both(l, aGrip, "input/squeeze/value");
		l.Add(new Bind(aPrimary, "/user/hand/left/input/x/click"));
		l.Add(new Bind(aSecondary, "/user/hand/left/input/y/click"));
		l.Add(new Bind(aPrimary, "/user/hand/right/input/a/click"));
		l.Add(new Bind(aSecondary, "/user/hand/right/input/b/click"));
		Both(l, aStickClick, "input/thumbstick/click");
		Both(l, aStick, "input/thumbstick");
		Both(l, aHaptic, "output/haptic");
		Both(l, aPose, "input/grip/pose");
		Both(l, aAim, "input/aim/pose");
		// the Quest's own Menu button (left controller) -> the extra "menu" action, so Menu works without holding Y
		int menu = Array.FindIndex(FrameControls.Extras, e => e.id == "menu");
		if (menu >= 0 && extraActions[menu] != 0)
		{
			l.Add(new Bind(extraActions[menu], "/user/hand/left/input/menu/click"));
		}
		return l;
	}

	private static List<Bind> IndexBindings(bool frame)
	{
		List<Bind> l = new List<Bind>();
		Both(l, aTrigger, "input/trigger/value");
		Both(l, aGrip, "input/squeeze/value");
		if (!frame)
		{
			// the Frame's left controller has no A/B; X/Y come from the extra actions there
			l.Add(new Bind(aPrimary, "/user/hand/left/input/a/click"));
			l.Add(new Bind(aSecondary, "/user/hand/left/input/b/click"));
		}
		l.Add(new Bind(aPrimary, "/user/hand/right/input/a/click"));
		l.Add(new Bind(aSecondary, "/user/hand/right/input/b/click"));
		Both(l, aStickClick, "input/thumbstick/click");
		Both(l, aStick, "input/thumbstick");
		Both(l, aHaptic, "output/haptic");
		Both(l, aPose, "input/grip/pose");
		Both(l, aAim, "input/aim/pose");
		return l;
	}

	// The touch sensors per controller, suggested one by one where the runtime refuses them together (unknown paths
	// on a profile): what it takes is used, the rest goes by the trigger's pull and the stick.
	private static List<Bind> TouchSensors(string kind)
	{
		List<Bind> l = new List<Bind>();
		Both(l, aTriggerTouch, "input/trigger/touch");
		Both(l, aThumbTouch, "input/thumbstick/touch");
		if (kind == "touch")
		{
			Both(l, aThumbRest, "input/thumbrest/touch");
			l.Add(new Bind(aThumbButtons, "/user/hand/left/input/x/touch"));
			l.Add(new Bind(aThumbButtons, "/user/hand/left/input/y/touch"));
			l.Add(new Bind(aThumbButtons, "/user/hand/right/input/a/touch"));
			l.Add(new Bind(aThumbButtons, "/user/hand/right/input/b/touch"));
		}
		else
		{
			if (kind == "index")
			{
				Both(l, aThumbRest, "input/trackpad/touch");
				Both(l, aThumbButtons, "input/a/touch");
				Both(l, aThumbButtons, "input/b/touch");
			}
			else
			{
				// the Frame: its thumb rest and face buttons, if the runtime has those paths
				Both(l, aThumbRest, "input/thumbrest/touch");
				l.Add(new Bind(aThumbButtons, "/user/hand/right/input/a/touch"));
				l.Add(new Bind(aThumbButtons, "/user/hand/right/input/b/touch"));
				l.Add(new Bind(aThumbButtons, "/user/hand/left/input/x/touch"));
				l.Add(new Bind(aThumbButtons, "/user/hand/left/input/y/touch"));
				Both(l, aThumbRest, "input/trackpad/touch");
			}
		}
		return l;
	}

	// base + as many of the optional bindings as the runtime takes; returns the refused paths
	private static List<string> SuggestOptional(string profile, List<Bind> ok, List<Bind> optional)
	{
		List<string> refused = new List<string>();
		List<Bind> all = new List<Bind>(ok);
		all.AddRange(optional);
		if (Suggest(profile, all) >= 0)
		{
			ok.Clear();
			ok.AddRange(all);
			return refused;
		}
		foreach (Bind b in optional)
		{
			ok.Add(b);
			if (Suggest(profile, ok) < 0)
			{
				ok.RemoveAt(ok.Count - 1);
				refused.Add(b.Path);
			}
		}
		Suggest(profile, ok);
		return refused;
	}

	private static List<Bind> SimpleBindings()
	{
		List<Bind> l = new List<Bind>();
		Both(l, aTrigger, "input/select/click");
		Both(l, aSecondary, "input/menu/click");
		Both(l, aHaptic, "output/haptic");
		Both(l, aPose, "input/grip/pose");
		Both(l, aAim, "input/aim/pose");
		return l;
	}

	private static int Suggest(string profile, List<Bind> binds)
	{
		ulong prof = XrPath(profile);
		if (prof == 0)
		{
			return -19;
		}
		XrActionSuggestedBinding* arr = stackalloc XrActionSuggestedBinding[Math.Max(1, binds.Count)];
		int n = 0;
		foreach (Bind b in binds)
		{
			ulong p = b.Action != 0 ? XrPath(b.Path) : 0;
			if (p != 0)
			{
				arr[n++] = new XrActionSuggestedBinding { Action = b.Action, Binding = p };
			}
		}
		XrInteractionProfileSuggestedBinding s = new XrInteractionProfileSuggestedBinding
		{
			Type = XrT.TypeInteractionProfileSuggestedBinding,
			InteractionProfile = prof,
			CountSuggestedBindings = (uint)n,
			SuggestedBindings = (IntPtr)arr
		};
		return xrSuggestInteractionProfileBindings(instance, &s);
	}

	private static void SuggestStandardProfiles()
	{
		(string profile, List<Bind> binds)[] all = new (string, List<Bind>)[]
		{
			("/interaction_profiles/oculus/touch_controller", TouchBindings()),
			("/interaction_profiles/valve/index_controller", IndexBindings(frame: false)),
			("/interaction_profiles/khr/simple_controller", SimpleBindings())
		};
		foreach (var (profile, binds) in all)
		{
			int r = Suggest(profile, binds);
			string touch = "";
			if (r >= 0 && !profile.EndsWith("simple_controller"))
			{
				List<Bind> opt = TouchSensors(profile.Contains("oculus") ? "touch" : "index");
				List<string> refused = SuggestOptional(profile, binds, opt);
				touch = ", finger touch " + (opt.Count - refused.Count) + " of " + opt.Count + (refused.Count > 0 ? " (refused: " + string.Join(" ", refused) + ")" : "");
			}
			Log("bindings for " + profile + (r >= 0 ? " accepted" : (" refused (" + Result(r) + ")")) + touch);
		}
	}

	// The mod's Index bindings moved onto the Frame plus the extra buttons; if the
	// runtime refuses them all at once, the extra buttons are added one by one and the refused ones left out.
	private static void SuggestFrame()
	{
		const string Profile = "/interaction_profiles/valve/frame_controller";
		List<Bind> app = IndexBindings(frame: true);
		List<Bind> all = new List<Bind>(app);
		for (int i = 0; i < FrameControls.Extras.Length; i++)
		{
			foreach (string p in FrameControls.Extras[i].paths)
			{
				all.Add(new Bind(extraActions[i], p));
			}
		}
		List<Bind> touchOpt = TouchSensors("frame");
		int r = Suggest(Profile, all);
		if (r >= 0)
		{
			List<string> tRefused = SuggestOptional(Profile, all, touchOpt);
			Log("Steam Frame bindings accepted (" + app.Count + " of the mod's own + " + (all.Count - app.Count - (touchOpt.Count - tRefused.Count)) + " extra), finger touch "
				+ (touchOpt.Count - tRefused.Count) + " of " + touchOpt.Count + (tRefused.Count > 0 ? " (refused: " + string.Join(" ", tRefused) + ")" : ""));
			return;
		}
		r = Suggest(Profile, app);
		if (r < 0)
		{
			Warn("the mod's own bindings don't map onto the Steam Frame profile (" + Result(r) + "), Frame profile not used");
			return;
		}
		List<Bind> ok = new List<Bind>(app);
		List<string> refused = new List<string>();
		for (int i = 0; i < FrameControls.Extras.Length; i++)
		{
			foreach (string p in FrameControls.Extras[i].paths)
			{
				ok.Add(new Bind(extraActions[i], p));
				if (Suggest(Profile, ok) < 0)
				{
					ok.RemoveAt(ok.Count - 1);
					refused.Add(p);
				}
			}
		}
		List<string> touchRefused = SuggestOptional(Profile, ok, touchOpt);
		refused.AddRange(touchRefused);
		Log("Steam Frame bindings: " + app.Count + " of the mod's own + " + (ok.Count - app.Count) + " extra" + (refused.Count > 0 ? (", refused: " + string.Join(" ", refused)) : ""));
	}

	// ---------------------------------------------------------------- per frame (main thread)

	private static void EnsureSynced()
	{
		int f = Time.frameCount;
		if (f == syncedFrame)
		{
			return;
		}
		syncedFrame = f;
		if (!inputReady || !running)
		{
			ClearInput();
			return;
		}
		long t0 = PerfDiag.Now;
		XrActiveActionSet* sets = stackalloc XrActiveActionSet[2];
		sets[0] = new XrActiveActionSet { ActionSet = mainSet };
		sets[1] = new XrActiveActionSet { ActionSet = extraSet };
		XrActionsSyncInfo si = new XrActionsSyncInfo { Type = XrT.TypeActionsSyncInfo, CountActiveActionSets = extraAttached ? 2u : 1u, ActiveActionSets = (IntPtr)sets };
		int r = xrSyncActions(session, &si);
		if (r < 0)
		{
			if (syncErrors++ < 5)
			{
				Warn("xrSyncActions failed (" + Result(r) + ")");
			}
			ClearInput();
			return;
		}
		for (int h = 0; h < 2; h++)
		{
			trigger[h] = GetFloat(aTrigger, handPath[h]);
			grip[h] = GetFloat(aGrip, handPath[h]);
			primary[h] = GetBool(aPrimary, handPath[h]);
			secondary[h] = GetBool(aSecondary, handPath[h]);
			stickClick[h] = GetBool(aStickClick, handPath[h]);
			stick[h] = GetVec(aStick, handPath[h]);
			triggerTouch[h] = GetBool(aTriggerTouch, handPath[h], out hasTriggerTouch[h]);
			bool s0 = GetBool(aThumbTouch, handPath[h], out bool h0);
			bool s1 = GetBool(aThumbButtons, handPath[h], out bool h1);
			bool s2 = GetBool(aThumbRest, handPath[h], out bool h2);
			thumbTouch[h] = s0 || s1 || s2;
			hasThumbTouch[h] = h0 || h1 || h2;
			bool[] now = { s0, s1, s2 };
			for (int k = 0; k < 3; k++)
			{
				if (now[k] != thumbSrc[h, k])
				{
					thumbSrc[h, k] = now[k];
					if (thumbLogs++ < 60)
					{
						Log("thumb touch " + (h == 0 ? "left " : "right ") + (k == 0 ? "stick" : (k == 1 ? "face button" : "thumb rest")) + (now[k] ? " on" : " off")
							+ " (stick " + stick[h].x.ToString("0.00") + ", " + stick[h].y.ToString("0.00") + ")");
					}
				}
			}
		}
		if (extraAttached)
		{
			int bits = 0;
			for (int i = 0; i < extraActions.Length; i++)
			{
				if (GetBool(extraActions[i], 0))
				{
					bits |= FrameControls.Extras[i].bit;
				}
			}
			FrameControls.Buttons = bits;
			if ((bits & ~prevExtra) != 0 && pressLogs++ < 30)
			{
				StringBuilder sb = new StringBuilder();
				for (int i = 0; i < extraActions.Length; i++)
				{
					if ((bits & ~prevExtra & FrameControls.Extras[i].bit) != 0)
					{
						sb.Append(' ').Append(FrameControls.Extras[i].label);
					}
				}
				Log("press" + sb);
			}
			prevExtra = bits;
		}
		if (profileDirty)
		{
			profileDirty = false;
			CheckProfile(0);
			CheckProfile(1);
		}
		PerfDiag.Named("xr own: xrSyncActions + read actions", t0);
	}

	private static void ClearInput()
	{
		for (int h = 0; h < 2; h++)
		{
			trigger[h] = grip[h] = 0f;
			triggerTouch[h] = thumbTouch[h] = hasTriggerTouch[h] = hasThumbTouch[h] = false;
			primary[h] = secondary[h] = stickClick[h] = false;
			stick[h] = Vector2.zero;
		}
		FrameControls.Buttons = 0;
	}

	private static void CheckProfile(int h)
	{
		XrInteractionProfileState st = new XrInteractionProfileState { Type = XrT.TypeInteractionProfileState };
		if (xrGetCurrentInteractionProfile(session, handPath[h], &st) < 0)
		{
			return;
		}
		string p = PathStr(st.InteractionProfile);
		if (p == lastProfile[h])
		{
			return;
		}
		lastProfile[h] = p;
		Log((h == 0 ? "/user/hand/left" : "/user/hand/right") + " uses " + (p.Length > 0 ? p : "(nothing yet)"));
		bool frame = (lastProfile[0] ?? "").EndsWith("/valve/frame_controller") || (lastProfile[1] ?? "").EndsWith("/valve/frame_controller");
		if (frame != FrameControls.FrameActive)
		{
			FrameControls.FrameActive = frame;
			Log(frame ? "Steam Frame controllers -> Frame layout (real d-pad, bumpers, Menu, View; grips free for VR)" : "Quest/Index-style controllers -> original mod controls");
		}
	}

	private static float GetFloat(ulong action, ulong sub)
	{
		if (action == 0)
		{
			return 0f;
		}
		XrActionStateGetInfo gi = new XrActionStateGetInfo { Type = XrT.TypeActionStateGetInfo, Action = action, SubactionPath = sub };
		XrActionStateFloat st = new XrActionStateFloat { Type = XrT.TypeActionStateFloat };
		return xrGetActionStateFloat(session, &gi, &st) >= 0 && st.IsActive != 0 ? st.CurrentState : 0f;
	}

	private static bool GetBool(ulong action, ulong sub)
	{
		if (action == 0)
		{
			return false;
		}
		XrActionStateGetInfo gi = new XrActionStateGetInfo { Type = XrT.TypeActionStateGetInfo, Action = action, SubactionPath = sub };
		XrActionStateBoolean st = new XrActionStateBoolean { Type = XrT.TypeActionStateBoolean };
		return xrGetActionStateBoolean(session, &gi, &st) >= 0 && st.IsActive != 0 && st.CurrentState != 0;
	}

	private static bool GetBool(ulong action, ulong sub, out bool active)
	{
		active = false;
		if (action == 0)
		{
			return false;
		}
		XrActionStateGetInfo gi = new XrActionStateGetInfo { Type = XrT.TypeActionStateGetInfo, Action = action, SubactionPath = sub };
		XrActionStateBoolean st = new XrActionStateBoolean { Type = XrT.TypeActionStateBoolean };
		if (xrGetActionStateBoolean(session, &gi, &st) < 0)
		{
			return false;
		}
		active = st.IsActive != 0;
		return active && st.CurrentState != 0;
	}

	private static Vector2 GetVec(ulong action, ulong sub)
	{
		if (action == 0)
		{
			return Vector2.zero;
		}
		XrActionStateGetInfo gi = new XrActionStateGetInfo { Type = XrT.TypeActionStateGetInfo, Action = action, SubactionPath = sub };
		XrActionStateVector2f st = new XrActionStateVector2f { Type = XrT.TypeActionStateVector2f };
		return xrGetActionStateVector2f(session, &gi, &st) >= 0 && st.IsActive != 0 ? new Vector2(st.X, st.Y) : Vector2.zero;
	}

	public static float Trigger(int hand)
	{
		EnsureSynced();
		return trigger[hand & 1];
	}

	/// <summary>The index finger on the trigger (has = the controller reports it).</summary>
	public static bool TriggerTouch(int hand, out bool has)
	{
		EnsureSynced();
		has = hasTriggerTouch[hand & 1];
		return triggerTouch[hand & 1];
	}

	/// <summary>The thumb on the stick, thumb rest or a face button (has = the controller reports it).</summary>
	public static bool ThumbTouch(int hand, out bool has)
	{
		EnsureSynced();
		has = hasThumbTouch[hand & 1];
		return thumbTouch[hand & 1];
	}

	public static float Grip(int hand)
	{
		EnsureSynced();
		return grip[hand & 1];
	}

	public static bool Primary(int hand)
	{
		EnsureSynced();
		return primary[hand & 1];
	}

	public static bool Secondary(int hand)
	{
		EnsureSynced();
		return secondary[hand & 1];
	}

	public static bool StickClick(int hand)
	{
		EnsureSynced();
		return stickClick[hand & 1];
	}

	public static void Stick(int hand, out float x, out float y)
	{
		EnsureSynced();
		x = stick[hand & 1].x;
		y = stick[hand & 1].y;
	}

	public static void Haptic(int hand, float amplitude, float seconds)
	{
		if (!inputReady || !running || aHaptic == 0)
		{
			return;
		}
		XrHapticActionInfo hi = new XrHapticActionInfo { Type = XrT.TypeHapticActionInfo, Action = aHaptic, SubactionPath = handPath[hand & 1] };
		XrHapticVibration v = new XrHapticVibration
		{
			Type = XrT.TypeHapticVibration,
			Duration = (long)(Mathf.Max(0f, seconds) * 1e9f),
			Frequency = 0f,
			Amplitude = Mathf.Clamp01(amplitude)
		};
		xrApplyHapticFeedback(session, &hi, &v);
	}

	/// <summary>Grip pose of a hand at the given XrTime (the last good one while it is not tracked).</summary>
	public static void GetHandPose(int hand, float[] pos, float[] ori, long time)
	{
		hand &= 1;
		if (handSpace[hand] != 0 && running && time > 0)
		{
			long t0 = PerfDiag.Now;
			XrSpaceLocation loc = new XrSpaceLocation { Type = XrT.TypeSpaceLocation };
			if (xrLocateSpace(handSpace[hand], localSpace, time, &loc) >= 0)
			{
				if ((loc.LocationFlags & XrT.LocOrientationValid) != 0)
				{
					lastHand[hand].Qx = loc.Pose.Qx;
					lastHand[hand].Qy = loc.Pose.Qy;
					lastHand[hand].Qz = loc.Pose.Qz;
					lastHand[hand].Qw = loc.Pose.Qw;
				}
				if ((loc.LocationFlags & XrT.LocPositionValid) != 0)
				{
					lastHand[hand].Px = loc.Pose.Px;
					lastHand[hand].Py = loc.Pose.Py;
					lastHand[hand].Pz = loc.Pose.Pz;
				}
			}
			PerfDiag.Named("xr own: xrLocateSpace (hand)", t0);
			if (aimSpace[hand] != 0)
			{
				// the aim pose in the grip pose's space: fixed for a controller model
				XrSpaceLocation al = new XrSpaceLocation { Type = XrT.TypeSpaceLocation };
				if (xrLocateSpace(aimSpace[hand], handSpace[hand], time, &al) >= 0 && (al.LocationFlags & XrT.LocOrientationValid) != 0 && (al.LocationFlags & XrT.LocPositionValid) != 0)
				{
					aimInGrip[hand] = al.Pose;
					hasAim[hand] = true;
				}
			}
		}
		Write(lastHand[hand], pos, ori);
	}

	/// <summary>The runtime's aim pose in its grip pose's space (OpenXR axes), once it has been seen.</summary>
	public static bool GetAimInGrip(int hand, float[] pos, float[] ori)
	{
		hand &= 1;
		if (!hasAim[hand])
		{
			return false;
		}
		Write(aimInGrip[hand], pos, ori);
		return true;
	}
}
