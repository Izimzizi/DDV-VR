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
	// The crank works like a real one under your hand: each frame the hand's move (relative to the reel, so moving
	// the rod doesn't count) along the way the knob goes round - square to its arm, in the reel's plane - turns the
	// knob that far round its circle (crankR, the arm's length from the model). Moving the hand out from or in
	// towards the axle, or along it, turns nothing; a circle drawn off-centre or tilted still drives the knob round
	// with it, and slowly as much as fast. Builds 18-23 measured the angle round where the hand had been lately: slow
	// turns hardly counted (that middle caught up with the hand) and small moves near it counted too much.
	private static float crankR = 0.05f;
	// the knob's angle round the axle (u towards v, degrees) and the hand's place last frame (relative to the reel)
	private static float knobAng;
	// The way round is taken square to the hand's offset from the middle of the circle it is making (in the reel's
	// plane, averaged over CircleTau, at most CircleDrift off the axle), not from the knob's counted angle: build 25
	// counted the knob round by the hand's moves, and with the hand's circle off the axle the two came apart - after
	// a few turns the hand moved across the knob's way and it hardly turned.
	private const float CircleTau = 2f;
	private const float CircleDrift = 0.2f;
	private static Vector3 circleMid;
	private static Vector3 fPrev;
	private static bool fPrevOk;
	// per log: how far the hand moved along the knob's way, and across it (cm)
	private static float movedAlong, movedAcross;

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
			knobAng = Mathf.Atan2(y, x) * Mathf.Rad2Deg;
			if (RodModel.Knob(out Vector3 knob))
			{
				Vector3 k = knob - centre;
				crankR = Mathf.Clamp(Vector3.ProjectOnPlane(k, axle).magnitude, 0.03f, 0.1f);
				turned += Mathf.DeltaAngle(Mathf.Atan2(Vector3.Dot(k, v), Vector3.Dot(k, u)) * Mathf.Rad2Deg, knobAng);
			}
			// turning it to your hand is not cranking
			mark = takenAt = logTurned = turned;
			fPrev = d;
			fPrevOk = true;
			movedAlong = movedAcross = 0f;
			circleMid = Vector3.zero;
			return;
		}
		Vector3 flat = Vector3.ProjectOnPlane(d, axle);
		float dtc = Time.unscaledDeltaTime;
		if (dtc > 0f)
		{
			circleMid += (flat - circleMid) * (1f - Mathf.Exp(-dtc / CircleTau));
			if (circleMid.magnitude > CircleDrift)
			{
				circleMid *= CircleDrift / circleMid.magnitude;
			}
		}
		Vector3 off = flat - circleMid;
		lastRadius = off.magnitude;
		if (fPrevOk)
		{
			Vector3 arm;
			if (lastRadius > 0.015f)
			{
				arm = off / lastRadius;
			}
			else
			{
				// right on the circle's middle: the knob's own way
				float a = knobAng * Mathf.Deg2Rad;
				arm = u * Mathf.Cos(a) + v * Mathf.Sin(a);
			}
			Vector3 way = Vector3.Cross(axle, arm);
			Vector3 move = d - fPrev;
			float along = Vector3.Dot(move, way);
			movedAlong += Mathf.Abs(along);
			movedAcross += (move - along * way).magnitude;
			float deg = Mathf.Clamp(along / crankR * Mathf.Rad2Deg, -60f, 60f);
			knobAng += deg;
			Turn(deg, main);
		}
		fPrev = d;
		fPrevOk = true;
		float now = Time.unscaledTime;
		if (now > nextLog)
		{
			nextLog = now + 1f;
			float rate = Mathf.Abs(turned - logTurned) / 360f;
			logTurned = turned;
			if (rate > 0.05f)
			{
				Log("cranking " + rate.ToString("0.00") + " turns/s, crank arm " + (crankR * 100f).ToString("0.0") + " cm, hand circle " + (lastRadius * 100f).ToString("0") + " cm round a middle " + (circleMid.magnitude * 100f).ToString("0") + " cm off the axle; moved " + (movedAlong * 100f).ToString("0") + " cm along the knob's way, " + (movedAcross * 100f).ToString("0") + " cm across it");
			}
			movedAlong = movedAcross = 0f;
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
