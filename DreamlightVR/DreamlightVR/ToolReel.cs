using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace DreamlightVR;

// Two-handed fishing ([Hands] TwoHandedReel, grabbed rod). While one hand holds the rod, gripping with the other
// hand near the reel takes the reel instead of the rod (further up the rod, the grip still takes the rod over).
// Keep the grip held and crank: the controller going round the reel's axle turns the reel. The game's reeling is
// a timed press per round (press while the fish bites / the circle is in the zone), so ToolCast presses once per
// bite after you have cranked ReelCrankDegrees since that bite began. A haptic click every 45 degrees.
// The rod model has no reel bone; RodModel draws the rod with the reel cut out as its own piece, turned by the
// crank, and gives its centre and axle. Without it, a small marker shows where the reel is estimated to be.
internal static class ToolReel
{
	private static bool held;

	private static bool heldLeft;

	private static int tickFrame = -10;

	private static Vector3 reelPoint;

	private static bool haveFrame;

	// the crank, in the plane square to the axle (along the rod, towards the reel side), relative to the handle
	private static bool havePrev;

	private static float cu, cv;

	private static bool prevValid;

	private static float prevAng;

	// signed degrees the reel has turned
	private static float turned;

	private static float mark;

	private static float takenAt;

	private static float tickAcc;

	private static float logTurned;

	private static float nextLog;

	private static float lastRadius;

	private static int logs;

	private static bool haveModel;

	private static bool align;

	private static Transform gripHand;

	// The rod is held (with or without a hand on the reel).
	public static bool RodHeld => haveFrame && Time.frameCount - tickFrame <= 2;

	// Counts every time the reel is taken (the hand is fixed on the handle anew).
	public static int HoldId;

	// The controller cranking the reel (null when nobody is).
	public static Transform Hand => Held ? gripHand : null;

	private static GameObject marker;

	private static Renderer markerR;

	// how far the reel sits off the rod when the model doesn't say
	private const float ReelOut = 0.16f;

	private const float Reach = 0.18f;

	// The reel is gripped (by the hand not holding the rod) this frame.
	public static bool Held => held && Time.frameCount - tickFrame <= 2;

	// What your hand has cranked (degrees, signed): not the turn that brings the handle to your hand.
	public static float Cranked => cranked;

	private static float cranked;

	// The reel's turn (degrees, signed, round its axle), for drawing it.
	public static float Angle => turned;

	// Degrees cranked (either way) since Mark().
	public static float SinceMark => Mathf.Abs(turned - mark);

	public static void Mark()
	{
		mark = turned;
	}

	private static void Log(string s)
	{
		if (logs++ < 60)
		{
			Plugin.L.LogInfo("Reel: " + s);
		}
	}

	private static void Drop(string why)
	{
		if (held)
		{
			Log(why + " (cranked " + (Mathf.Abs(turned - takenAt) / 360f).ToString("0.0") + " turns)");
		}
		held = false;
		havePrev = false;
	}

	// The off-hand grip was pressed near the held rod: take the reel if it is near enough.
	internal static bool TryTake(Transform c, bool left, bool main, Vector3 from)
	{
		if (!Plugin.TwoHandedReel.Value || !haveFrame || Time.frameCount - tickFrame > 2 || c == null || left == heldLeft)
		{
			return false;
		}
		// from the middle of the fist (from)
		float d = Mathf.Min((c.position - reelPoint).magnitude, (from - reelPoint).magnitude);
		// anywhere on the drawn reel counts
		if (d > Reach && !(haveModel && (RodModel.NearReel(c.position, 0.06f) || RodModel.NearReel(from, 0.06f))))
		{
			Log("grip " + (d * 100f).ToString("0") + " cm from the reel - takes the rod instead");
			return false;
		}
		held = true;
		gripHand = c;
		HoldId++;
		havePrev = false;
		align = true;
		// the reel keeps the turn it was left at
		mark = takenAt = logTurned = turned;
		tickAcc = 0f;
		Controls.Haptic(main ? global::DreamlightVR.Hand.Main : global::DreamlightVR.Hand.Off, 0.4f, 0.06f);
		Log("taken in your " + (left ? "left" : "right") + " hand (" + (d * 100f).ToString("0") + " cm from it) - crank to reel");
		return true;
	}

	// Each frame the rod is held, after it is placed (and mirrored): the rod's handle, the rod's axis and the reel's
	// offset from the rod (world; its length is how far the reel sticks out, measured on the model; zero = unknown).
	// With the rod model: the reel's real centre and axle (world).
	internal static void Tick(VRRig rig, bool rodLeft, Transform handle, Vector3 axis, Vector3 side, bool model, Vector3 modelCenter, Vector3 modelAxle)
	{
		heldLeft = rodLeft;
		haveFrame = false;
		if (!Plugin.TwoHandedReel.Value || handle == null || axis.sqrMagnitude < 1e-6f)
		{
			Drop("off");
			return;
		}
		axis.Normalize();
		float out_ = side.magnitude;
		if (out_ < 0.03f || out_ > 0.4f)
		{
			out_ = ReelOut;
		}
		if (side.sqrMagnitude < 1e-6f || Mathf.Abs(Vector3.Dot(side.normalized, axis)) > 0.95f)
		{
			// no rod model to read: the reel hangs under the rod
			side = Vector3.down;
		}
		Vector3 axle = Vector3.Cross(axis, side);
		if (axle.sqrMagnitude < 1e-6f)
		{
			return;
		}
		axle.Normalize();
		side = Vector3.Cross(axle, axis).normalized;
		reelPoint = handle.position + side * out_;
		haveModel = model && modelAxle.sqrMagnitude > 0.5f;
		if (haveModel)
		{
			reelPoint = modelCenter;
			axle = modelAxle.normalized;
		}
		// the crank's plane, square to the axle
		Vector3 pu = Vector3.Cross(axle, Mathf.Abs(Vector3.Dot(axle, axis)) < 0.9f ? axis : side).normalized;
		Vector3 pv = Vector3.Cross(axle, pu);
		tickFrame = Time.frameCount;
		haveFrame = true;
		Transform c = rodLeft ? rig.RightHand : rig.LeftHand;
		bool main = c != null && c == rig.MainHand;
		if (held && (c == null || !Controls.Held(main ? global::DreamlightVR.Hand.Main : global::DreamlightVR.Hand.Off, Btn.Grip)))
		{
			Drop("let go");
		}
		ShowMarker(c);
		if (!held)
		{
			return;
		}
		if (haveModel)
		{
			Follow(c, main, reelPoint, pu, pv);
			return;
		}
		Vector3 d = c.position - handle.position;
		float u = Vector3.Dot(d, pu);
		float v = Vector3.Dot(d, pv);
		float dt = Time.unscaledDeltaTime;
		if (!havePrev || dt <= 0f)
		{
			havePrev = true;
			cu = u;
			cv = v;
			prevValid = false;
			return;
		}
		// the circle's centre: where the hand has been on average lately (a crank goes round it)
		float k = 1f - Mathf.Exp(-dt / 0.6f);
		cu += (u - cu) * k;
		cv += (v - cv) * k;
		float du = u - cu, dv = v - cv;
		lastRadius = Mathf.Sqrt(du * du + dv * dv);
		if (lastRadius < 0.02f)
		{
			prevValid = false;
			return;
		}
		float ang = Mathf.Atan2(dv, du) * Mathf.Rad2Deg;
		if (prevValid)
		{
			float delta = Mathf.DeltaAngle(prevAng, ang);
			if (Mathf.Abs(delta) < 90f)
			{
				Turn(delta, main);
			}
		}
		prevAng = ang;
		prevValid = true;
		float now = Time.unscaledTime;
		if (now > nextLog)
		{
			nextLog = now + 1f;
			float rate = Mathf.Abs(turned - logTurned) / 360f;
			logTurned = turned;
			if (rate > 0.1f)
			{
				Log("cranking " + rate.ToString("0.0") + " turns/s, circle " + (lastRadius * 100f).ToString("0") + " cm");
			}
		}
	}

	private static void Turn(float delta, bool main)
	{
		turned += delta;
		cranked += delta;
		tickAcc += Mathf.Abs(delta);
		if (tickAcc >= 45f)
		{
			tickAcc -= 45f;
			Controls.Haptic(main ? global::DreamlightVR.Hand.Main : global::DreamlightVR.Hand.Off, 0.25f, 0.02f);
		}
	}

	// With the rod model: the reel goes round with your hand, round the spool's own axis (centre, plane u / v): the
	// crank handle is turned to your hand when you take it and stays under it.
	// The turn is measured round the middle of the circle your hand actually makes (where it has been on average
	// lately, relative to the reel: FollowTau), in whatever plane you make it: each frame the hand's turn round that
	// middle (the angle between its last two offsets from it), counted as a crank as far as that turn is round the
	// reel's axle (its sense from the axle, nothing while it is nearly square to it). Build 18 measured it in the
	// reel's own plane round a middle that could drift 8 cm: the log showed it pinned at 8 cm and the hand's circle
	// shrunk to 1-3 cm in that plane (circles made tilted or drifting further), and it hardly turned.
	private const float FollowTau = 0.35f;
	private const float FollowDrift = 0.25f;
	// the way the hand goes round, averaged over AlongTau: a circle tilted far from the reel's plane still counts
	private const float AlongTau = 0.25f;
	private static float alongAvg;
	// per log: frames counted, and those not counted (circle too small, sense unclear, jump)
	private static int fCounted, fSmall, fUnclear, fJump;
	// the crank's arm (the knob's distance from the axle, from the model when taken): a hand going round a circle
	// smaller than that turns the reel less, as far as it would turn a real crank of that length (build 22: a small
	// move of the hand turned it 45 degrees, round a middle that had caught up with the hand)
	private static float crankR = 0.05f;
	private static Vector3 fc;
	private static Vector3 fPrev;
	private static bool fPrevOk;

	private static void Follow(Transform c, bool main, Vector3 centre, Vector3 u, Vector3 v)
	{
		Vector3 d = c.position - centre;
		Vector3 axle = Vector3.Cross(u, v).normalized;
		if (align)
		{
			float x = Vector3.Dot(d, u), y = Vector3.Dot(d, v);
			if (x * x + y * y < 1e-4f)
			{
				return;
			}
			align = false;
			if (RodModel.Knob(out Vector3 knob))
			{
				Vector3 k = knob - centre;
				crankR = Mathf.Clamp(Vector3.ProjectOnPlane(k, axle).magnitude, 0.03f, 0.1f);
				turned += Mathf.DeltaAngle(Mathf.Atan2(Vector3.Dot(k, v), Vector3.Dot(k, u)) * Mathf.Rad2Deg, Mathf.Atan2(y, x) * Mathf.Rad2Deg);
			}
			// turning it to your hand is not cranking
			mark = takenAt = logTurned = turned;
			// the middle starts on the axle, level with the hand
			fc = Vector3.Dot(d, axle) * axle;
			fPrevOk = false;
			alongAvg = 0f;
			return;
		}
		float dt = Time.unscaledDeltaTime;
		if (dt > 0f)
		{
			fc += (d - fc) * (1f - Mathf.Exp(-dt / FollowTau));
			if (fc.magnitude > FollowDrift)
			{
				fc *= FollowDrift / fc.magnitude;
			}
		}
		Vector3 r = d - fc;
		lastRadius = r.magnitude;
		if (lastRadius < 0.008f)
		{
			fPrevOk = false;
			fSmall++;
			return;
		}
		if (fPrevOk)
		{
			Vector3 n = Vector3.Cross(fPrev, r);
			float turn = Mathf.Atan2(n.magnitude, Vector3.Dot(fPrev, r)) * Mathf.Rad2Deg;
			float along = n.sqrMagnitude > 1e-12f ? Vector3.Dot(n.normalized, axle) : 0f;
			// the sense from the last moments, not this frame alone (a tilted or wobbly circle)
			alongAvg += (along - alongAvg) * (dt > 0f ? 1f - Mathf.Exp(-dt / AlongTau) : 0f);
			if (turn >= 120f)
			{
				fJump++;
			}
			else if (Mathf.Abs(alongAvg) < 0.1f)
			{
				fUnclear++;
			}
			else
			{
				fCounted++;
				Turn(Mathf.Sign(alongAvg) * turn * Mathf.Min(1f, lastRadius / crankR), main);
			}
		}
		fPrev = r;
		fPrevOk = true;
		float now = Time.unscaledTime;
		if (now > nextLog)
		{
			nextLog = now + 1f;
			float rate = Mathf.Abs(turned - logTurned) / 360f;
			logTurned = turned;
			if (rate > 0.1f)
			{
				Log("cranking " + rate.ToString("0.0") + " turns/s, hand circle " + (lastRadius * 100f).ToString("0") + " cm, its middle " + (Vector3.ProjectOnPlane(fc, axle).magnitude * 100f).ToString("0") + " cm off the spool's axis, " + (Mathf.Abs(Vector3.Dot(fc, axle)) * 100f).ToString("0") + " cm out along it; frames counted " + fCounted + ", circle too small " + fSmall + ", sense unclear " + fUnclear + " (round the axle " + alongAvg.ToString("0.00") + "), jumps " + fJump);
			}
			fCounted = fSmall = fUnclear = fJump = 0;
		}
	}

	// A small marker on the reel: dim while your free hand is near enough to grab it, bright while you crank.
	private static void ShowMarker(Transform c)
	{
		bool near = c != null && (c.position - reelPoint).sqrMagnitude < Reach * Reach;
		bool show = !haveModel && (held || near);
		if (marker == null)
		{
			if (!show)
			{
				return;
			}
			marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
			UnityEngine.Object.Destroy(marker.GetComponent<Collider>());
			marker.name = "VR_ReelMarker";
			KeepOnReset.Keep(marker);
			marker.transform.localScale = Vector3.one * 0.035f;
			markerR = marker.GetComponent<Renderer>();
			markerR.shadowCastingMode = ShadowCastingMode.Off;
			markerR.receiveShadows = false;
		}
		if (marker.activeSelf != show)
		{
			marker.SetActive(show);
		}
		if (!show)
		{
			return;
		}
		marker.transform.position = reelPoint;
		if (dimMat == null)
		{
			dimMat = Util.MakeUnlitMaterial(new Color(1f, 1f, 1f, 0.35f), 3001);
			brightMat = Util.MakeUnlitMaterial(new Color(1f, 0.8f, 0.2f, 0.85f), 3001);
		}
		Material want = held ? brightMat : dimMat;
		if (want != null && markerR.sharedMaterial != want)
		{
			markerR.sharedMaterial = want;
		}
	}

	private static Material dimMat;

	private static Material brightMat;

	// End of every frame: the marker goes when the rod isn't held (put away, a menu...).
	internal static void EndOfFrame()
	{
		if (Time.frameCount - tickFrame > 2)
		{
			if (held)
			{
				Drop("rod no longer held");
			}
			if (marker != null && marker.activeSelf)
			{
				marker.SetActive(false);
			}
		}
	}
}
