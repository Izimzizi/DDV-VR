using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DDVVR;

// Body calibration for the full body ("Calibrate body (T-pose)" in the VR settings menu), saved to
// [View] BodyCalibration. A panel in front of you says what to do:
//  1. stand up straight, look ahead, arms straight out to the sides (a T), palms down;
//  2. pull and hold both triggers: two seconds of holding still are measured (moving, dropping the arms or letting
//     go starts the count again);
//  3. let go of the triggers: saved.
// Measured, in your real metres: the span between your fists (the controllers' grip points), how far your
// shoulders are below your eyes (the fists are level with the shoulders in a T) and how far your eyes are in front
// of the shoulders (the line between the fists runs through them). FullBody makes the character's arms your length
// and puts its shoulders where yours are. Nothing is sent to the game while it runs.
internal static class BodyCalibration
{
	private enum St
	{
		Off,
		Wait,
		Measure,
		Twist,
		Flex,
		Release
	}

	internal readonly struct Body
	{
		public readonly float Span, Drop, Front;
		// your forearm's line (elbow to wrist) in each controller's grip space, from the T: the arm straight out
		public readonly Vector3 AxisL, AxisR;
		public readonly bool HasAxes;
		// the line your wrist bends back and forward round (thumb side to little finger), in the grip space, square
		// to the forearm's line: measured by bending the wrists
		public readonly Vector3 FlexL, FlexR;
		public readonly bool HasFlex;

		public Body(float span, float drop, float front, Vector3 axisL, Vector3 axisR, bool hasAxes, Vector3 flexL = default, Vector3 flexR = default, bool hasFlex = false)
		{
			Span = span;
			Drop = drop;
			Front = front;
			AxisL = axisL;
			AxisR = axisR;
			HasAxes = hasAxes;
			FlexL = flexL;
			FlexR = flexR;
			HasFlex = hasFlex;
		}
	}

	private const float HoldTime = 2f;
	// degrees of palm turning to measure (up and down twice is ~360)
	private const float TwistNeeded = 270f;
	// the wrist bending: a pause first, then this much bending (back and forward a few times)
	private const float FlexPause = 2f;
	private const float FlexNeeded = 400f;
	private static float flexAt;

	// one hand's turn axis: the frame-to-frame turns of the controller (its own space), summed as axis x angle
	private sealed class TurnAxis
	{
		private Quaternion prev;
		private Vector3 sum, guess;
		private float maxOff = 50f;
		private Vector3 avoid;
		public float Total;

		// avoid: a line turns round which are not counted (the forearm's, while measuring the wrist's bend); without
		// it only turns near the guess count (a palm turn is round the forearm)
		public void Begin(Quaternion q, Vector3 straightArm, float maxOff = 50f, Vector3 avoid = default)
		{
			prev = q;
			guess = straightArm;
			this.maxOff = maxOff;
			this.avoid = avoid;
			sum = Vector3.zero;
			Total = 0f;
		}

		public void Add(Quaternion q)
		{
			Quaternion d = Quaternion.Inverse(prev) * q;
			prev = q;
			d.ToAngleAxis(out float ang, out Vector3 ax);
			if (ang > 180f)
			{
				ang = 360f - ang;
				ax = -ax;
			}
			if (ang < 0.2f || ang > 30f || float.IsNaN(ax.x))
			{
				return;
			}
			if (avoid != Vector3.zero ? Mathf.Abs(Vector3.Dot(ax, avoid)) > 0.77f : Mathf.Abs(Vector3.Dot(ax, guess)) < 0.7f)
			{
				return;
			}
			if (Vector3.Dot(ax, guess) < 0f)
			{
				ax = -ax;
			}
			sum += ax * ang;
			Total += ang;
		}

		// the measured axis, pointing the way of the straight-arm line; off = the angle between them
		public bool Axis(out Vector3 axis, out float off)
		{
			axis = guess;
			off = 0f;
			if (Total < 90f || sum.sqrMagnitude < 1e-6f)
			{
				return false;
			}
			Vector3 a = sum.normalized;
			off = Vector3.Angle(a, guess);
			if (off > maxOff)
			{
				return false;
			}
			axis = a;
			return true;
		}
	}

	private static readonly TurnAxis twL = new TurnAxis(), twR = new TurnAxis();

	// v made square to the line a (both in the grip space), unit; zero if along it
	private static Vector3 Square(Vector3 v, Vector3 a)
	{
		Vector3 r = v - Vector3.Dot(v, a) * a;
		return r.sqrMagnitude > 1e-4f ? r.normalized : Vector3.zero;
	}

	private static St st;
	private static bool want;
	private static float since, timeout;
	private static Vector3 firstL, firstR, sumL, sumR, sumH, sumF, sumAL, sumAR;
	private static int n;
	private static Body result;

	private static Canvas canvas;
	private static TextMeshProUGUI text;
	private static bool fontSet;

	private static string cfgSeen;
	private static Body saved;
	private static bool hasSaved;

	/// <summary>True while it runs (the game gets no input).</summary>
	public static bool Active => st != St.Off;

	public static void Start()
	{
		want = true;
	}

	/// <summary>The saved measurements (real metres), if any.</summary>
	public static bool Saved(out Body b)
	{
		string cfg = Plugin.BodyCalibration.Value ?? "";
		if (cfg != cfgSeen)
		{
			cfgSeen = cfg;
			hasSaved = Parse(cfg, out saved);
		}
		b = saved;
		return hasSaved;
	}

	public static void Tick()
	{
		VRRig rig = VRRig.I;
		if (want)
		{
			want = false;
			if (rig != null && VRRig.Ready && rig.TrackingValid)
			{
				st = St.Wait;
				timeout = Time.unscaledTime + 120f;
				Buzz(0.6f, 0.1f);
				Plugin.L.LogInfo("Body calibration: started");
			}
		}
		if (st == St.Off)
		{
			Panel(false);
			return;
		}
		if (rig == null || !rig.TrackingValid || Time.unscaledTime > timeout)
		{
			Plugin.L.LogInfo("Body calibration: stopped - nothing saved");
			st = St.Off;
			Panel(false);
			return;
		}
		bool both = Controls.Trigger(Hand.Main) > 0.8f && Controls.Trigger(Hand.Off) > 0.8f;
		bool none = Controls.Trigger(Hand.Main) < 0.3f && Controls.Trigger(Hand.Off) < 0.3f;
		// tracking space: real metres
		Vector3 l = rig.LeftHand.localPosition, r = rig.RightHand.localPosition, h = rig.Head.localPosition;
		Vector3 f = rig.Head.localRotation * Vector3.forward;
		f.y = 0f;
		f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
		switch (st)
		{
			case St.Wait:
				Say("<b>Body calibration</b>\n\nStand up straight and look ahead.\nHold your arms straight out to the sides (a T), palms down.\n\nThen pull and <b>hold both triggers</b>\n(after 2 s you turn your palms up and down).");
				if (both)
				{
					st = St.Measure;
					Restart(l, r);
					Buzz(0.4f, 0.05f);
				}
				break;
			case St.Measure:
				if (!both)
				{
					st = St.Wait;
					break;
				}
				string wrong = PoseProblem(l, r, h);
				if (wrong != null)
				{
					Say("<b>Body calibration</b>\n\n" + wrong + "\n\nKeep holding both triggers.");
					Restart(l, r);
					break;
				}
				if ((l - firstL).magnitude > 0.06f || (r - firstR).magnitude > 0.06f)
				{
					Restart(l, r);
				}
				sumL += l;
				sumR += r;
				sumH += h;
				sumF += f;
				// the forearms point straight out: left fist away from the right one and the other way round
				Vector3 outL = l - r;
				outL.y = 0f;
				if (outL.sqrMagnitude > 1e-4f)
				{
					outL.Normalize();
					sumAL += Quaternion.Inverse(rig.LeftHand.localRotation) * outL;
					sumAR += Quaternion.Inverse(rig.RightHand.localRotation) * -outL;
				}
				n++;
				float left = HoldTime - (Time.unscaledTime - since);
				Say("<b>Body calibration</b>\n\nHold still...\n" + Mathf.Max(0f, left).ToString("0.0") + " s");
				if (left <= 0f && n > 10)
				{
					Vector3 al = sumL / n, ar = sumR / n, ah = sumH / n;
					Vector3 af = sumF / n;
					af.y = 0f;
					af = af.sqrMagnitude > 1e-4f ? af.normalized : f;
					Vector3 mid = 0.5f * (al + ar);
					Vector3 d = ah - mid;
					bool axes = sumAL.sqrMagnitude > 1e-4f && sumAR.sqrMagnitude > 1e-4f;
					result = new Body((al - ar).magnitude, ah.y - mid.y, Vector3.Dot(new Vector3(d.x, 0f, d.z), af), axes ? sumAL.normalized : Vector3.zero, axes ? sumAR.normalized : Vector3.zero, axes);
					st = axes ? St.Twist : St.Release;
					twL.Begin(rig.LeftHand.localRotation, result.AxisL);
					twR.Begin(rig.RightHand.localRotation, result.AxisR);
					Buzz(0.9f, 0.25f);
				}
				break;
			case St.Twist:
			{
				// the line your forearm turns round, measured: the controller's turn from frame to frame, in its own
				// space, is a turn round that line (the straight-arm line above is only where the fist points)
				twL.Add(rig.LeftHand.localRotation);
				twR.Add(rig.RightHand.localRotation);
				float done = Mathf.Min(twL.Total, twR.Total) / TwistNeeded;
				Say("<b>Body calibration</b>\n\nKeep holding the triggers, arms out.\nNow <b>turn both palms up and down</b>, slowly, a few times.\n\n" + Mathf.Min(100f, done * 100f).ToString("0") + " %");
				if (done >= 1f || !both)
				{
					bool okL = twL.Axis(out Vector3 axL, out float offL), okR = twR.Axis(out Vector3 axR, out float offR);
					Plugin.L.LogInfo("Body calibration: forearm turn axes " + (okL ? "left " + offL.ToString("0") + " deg" : "left not measured") + ", " + (okR ? "right " + offR.ToString("0") + " deg" : "right not measured")
						+ " from the straight-arm line (" + twL.Total.ToString("0") + " / " + twR.Total.ToString("0") + " deg turned)");
					result = new Body(result.Span, result.Drop, result.Front, okL ? axL : result.AxisL, okR ? axR : result.AxisR, true);
					st = both ? St.Flex : St.Release;
					// the first guess for the bend line: the handle (grip z) square to the forearm's line
					flexAt = Time.unscaledTime + FlexPause;
					Buzz(0.9f, 0.25f);
				}
				break;
			}
			case St.Flex:
			{
				// the line your wrist bends round, measured the same way: the controller's turn while you bend the wrist
				// (turns round the forearm - the palms still turning - don't count). First a pause: stop turning.
				if (Time.unscaledTime < flexAt)
				{
					twL.Begin(rig.LeftHand.localRotation, Square(Vector3.forward, result.AxisL), 60f, result.AxisL);
					twR.Begin(rig.RightHand.localRotation, Square(Vector3.forward, result.AxisR), 60f, result.AxisR);
					Say("<b>Body calibration</b>\n\n<b>Stop turning.</b> Keep holding the triggers, arms out.\n\nNext: bend your wrists back and forward\n(knuckles up, then down) in " +(flexAt - Time.unscaledTime).ToString("0.0") + " s");
					break;
				}
				twL.Add(rig.LeftHand.localRotation);
				twR.Add(rig.RightHand.localRotation);
				float done = Mathf.Min(twL.Total, twR.Total) / FlexNeeded;
				Say("<b>Body calibration</b>\n\nKeep holding the triggers, arms out.\nNow <b>bend both wrists back and forward</b>\n(knuckles up, then down), a few times.\n\n" + Mathf.Min(100f, done * 100f).ToString("0") + " %");
				if (done >= 1f || !both)
				{
					bool okL = twL.Axis(out Vector3 flL, out float offL), okR = twR.Axis(out Vector3 flR, out float offR);
					flL = Square(flL, result.AxisL);
					flR = Square(flR, result.AxisR);
					okL &= flL.sqrMagnitude > 0.5f;
					okR &= flR.sqrMagnitude > 0.5f;
					Plugin.L.LogInfo("Body calibration: wrist bend lines " + (okL ? "left " + offL.ToString("0") + " deg" : "left not measured") + ", " + (okR ? "right " + offR.ToString("0") + " deg" : "right not measured")
						+ " from the controller's handle (" + twL.Total.ToString("0") + " / " + twR.Total.ToString("0") + " deg bent)");
					if (okL && okR)
					{
						result = new Body(result.Span, result.Drop, result.Front, result.AxisL, result.AxisR, true, flL, flR, true);
					}
					st = St.Release;
					Buzz(0.9f, 0.25f);
				}
				break;
			}
			case St.Release:
				Say("<b>Body calibration</b>\n\nDone: fist to fist " + result.Span.ToString("0.00") + " m, shoulders " + result.Drop.ToString("0.00") + " m below your eyes.\n\n<b>Let go of the triggers</b> to save.");
				if (none)
				{
					Plugin.BodyCalibration.Value = Format(result);
					Plugin.L.LogInfo("Body calibration: saved " + Plugin.BodyCalibration.Value + AxisNote(true) + AxisNote(false));
					FullBody.RestartTrace();
					st = St.Off;
					Panel(false);
					Buzz(0.5f, 0.1f);
				}
				break;
		}
		if (st != St.Off)
		{
			Place(rig);
		}
	}

	// null = a good T
	private static string PoseProblem(Vector3 l, Vector3 r, Vector3 h)
	{
		Vector3 flat = l - r;
		flat.y = 0f;
		if (flat.magnitude < 1f)
		{
			return "Stretch your arms out wide to the sides.";
		}
		if (Mathf.Abs(l.y - r.y) > 0.15f)
		{
			return "Hold both arms at the same height.";
		}
		float drop = h.y - 0.5f * (l.y + r.y);
		if (drop < 0.05f || drop > 0.5f)
		{
			return "Hold your arms level with your shoulders.";
		}
		return null;
	}

	private static void Restart(Vector3 l, Vector3 r)
	{
		since = Time.unscaledTime;
		firstL = l;
		firstR = r;
		sumL = sumR = sumH = sumF = sumAL = sumAR = Vector3.zero;
		n = 0;
	}

	private static void Buzz(float a, float s)
	{
		Controls.Haptic(Hand.Main, a, s);
		Controls.Haptic(Hand.Off, a, s);
	}

	// test: how far your forearm's line is from the controller's pointing ray (the old cue for the elbow)
	private static string AxisNote(bool left)
	{
		if (!result.HasAxes || VRRig.I == null || !VRRig.I.GripToAim(left, out Quaternion aim))
		{
			return "";
		}
		Vector3 a = left ? result.AxisL : result.AxisR;
		return "; " + (left ? "left" : "right") + " forearm " + Vector3.Angle(a, aim * Vector3.forward).ToString("0") + " deg off the pointing ray";
	}

	private static string Format(Body b)
	{
		CultureInfo c = CultureInfo.InvariantCulture;
		string s = "span=" + b.Span.ToString("0.000", c) + ";drop=" + b.Drop.ToString("0.000", c) + ";front=" + b.Front.ToString("0.000", c);
		if (b.HasAxes)
		{
			s += ";axl=" + Vec(b.AxisL) + ";axr=" + Vec(b.AxisR);
			if (b.HasFlex)
			{
				s += ";afl=" + Vec(b.FlexL) + ";afr=" + Vec(b.FlexR);
			}
		}
		return s;
	}

	private static string Vec(Vector3 v)
	{
		CultureInfo c = CultureInfo.InvariantCulture;
		return v.x.ToString("0.0000", c) + "," + v.y.ToString("0.0000", c) + "," + v.z.ToString("0.0000", c);
	}

	private static bool ParseVec(string s, out Vector3 v)
	{
		v = Vector3.zero;
		string[] p = s.Split(',');
		if (p.Length != 3 || !float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
			|| !float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) || !float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
		{
			return false;
		}
		v = new Vector3(x, y, z);
		return v.sqrMagnitude > 0.5f;
	}

	private static bool Parse(string cfg, out Body b)
	{
		b = default;
		float span = 0f, drop = 0f, front = 0f;
		Vector3 axl = Vector3.zero, axr = Vector3.zero, afl = Vector3.zero, afr = Vector3.zero;
		int got = 0;
		foreach (string part in cfg.Split(';'))
		{
			int eq = part.IndexOf('=');
			if (eq > 0 && part.Substring(0, eq).Trim().StartsWith("a"))
			{
				string key = part.Substring(0, eq).Trim();
				if (ParseVec(part.Substring(eq + 1), out Vector3 av))
				{
					if (key == "axl")
					{
						axl = av.normalized;
						got |= 8;
					}
					else if (key == "axr")
					{
						axr = av.normalized;
						got |= 16;
					}
					else if (key == "afl")
					{
						afl = av.normalized;
						got |= 32;
					}
					else if (key == "afr")
					{
						afr = av.normalized;
						got |= 64;
					}
				}
				continue;
			}
			if (eq <= 0 || !float.TryParse(part.Substring(eq + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
			{
				continue;
			}
			switch (part.Substring(0, eq).Trim())
			{
				case "span":
					span = v;
					got |= 1;
					break;
				case "drop":
					drop = v;
					got |= 2;
					break;
				case "front":
					front = v;
					got |= 4;
					break;
			}
		}
		if ((got & 7) != 7 || span < 0.8f || span > 2.6f || drop < 0f || drop > 0.6f)
		{
			return false;
		}
		bool axes = (got & 24) == 24;
		bool flex = axes && (got & 96) == 96;
		b = new Body(span, drop, Mathf.Clamp(front, -0.1f, 0.3f), axl, axr, axes, afl, afr, flex);
		return true;
	}

	// ---------- the panel: 1 m in front of your eyes, a little low ----------

	private const float Width = 900f;

	private static void Say(string s)
	{
		Panel(true);
		if (text != null && text.text != s)
		{
			text.text = s;
		}
	}

	private static void Panel(bool on)
	{
		if (!on)
		{
			if (canvas != null && !canvas.WasCollected && canvas.gameObject.activeSelf)
			{
				canvas.gameObject.SetActive(false);
			}
			return;
		}
		if (canvas == null || canvas.WasCollected)
		{
			GameObject go = new GameObject("VR_BodyCalibration");
			UnityEngine.Object.DontDestroyOnLoad(go);
			go.layer = 5;
			canvas = go.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.WorldSpace;
			canvas.sortingOrder = 230;
			RectTransform root = go.GetComponent<RectTransform>();
			root.sizeDelta = new Vector2(Width, 420f);
			VrScreen.Own(canvas);
			GameObject bgo = new GameObject("Back");
			bgo.layer = 5;
			RectTransform br = bgo.AddComponent<RectTransform>();
			br.SetParent(root, false);
			br.anchorMin = Vector2.zero;
			br.anchorMax = Vector2.one;
			br.offsetMin = br.offsetMax = Vector2.zero;
			Image bg = bgo.AddComponent<Image>();
			bg.color = new Color(0.08f, 0.1f, 0.22f, 0.92f);
			bg.raycastTarget = false;
			GameObject tgo = new GameObject("Text");
			tgo.layer = 5;
			RectTransform tr = tgo.AddComponent<RectTransform>();
			tr.SetParent(root, false);
			tr.anchorMin = Vector2.zero;
			tr.anchorMax = Vector2.one;
			tr.offsetMin = new Vector2(40f, 30f);
			tr.offsetMax = new Vector2(-40f, -30f);
			text = tgo.AddComponent<TextMeshProUGUI>();
			text.alignment = TextAlignmentOptions.Center;
			text.fontSize = 40f;
			text.color = Color.white;
			text.raycastTarget = false;
			text.enableWordWrapping = true;
			fontSet = false;
		}
		if (!fontSet)
		{
			// the game's own font (a new text has none)
			foreach (TMP_Text t in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
			{
				if (t != null && t.font != null && t != text)
				{
					text.font = t.font;
					fontSet = true;
					break;
				}
			}
		}
		if (!canvas.gameObject.activeSelf)
		{
			canvas.gameObject.SetActive(true);
		}
	}

	private static void Place(VRRig rig)
	{
		if (canvas == null || canvas.WasCollected)
		{
			return;
		}
		Transform head = rig.Head;
		Vector3 f = head.forward;
		f.y = 0f;
		f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
		float s = VRRig.S;
		Vector3 at = head.position + f * (1f * s) + Vector3.down * (0.15f * s);
		Transform t = canvas.transform;
		t.SetPositionAndRotation(at, Quaternion.LookRotation(f, Vector3.up));
		// 900 px = 0.9 m
		t.localScale = Vector3.one * (0.001f * s);
	}
}
