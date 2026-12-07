using UnityEngine;

namespace DDVVR;

/// <summary>
/// The player's body in the game world: a tracking-space holder placed on the current view's anchor (Game.Anchor),
/// with the headset, the two eye cameras (EyeCameras) and the two controllers under it.
///
///   VR_Root (world: the anchor point, turned to RootYaw)
///     VR_Holder (scale S, turned and moved so your recentred spot in the room lands on VR_Root)
///       VR_Head, VR_LeftEye, VR_RightEye, VR_LeftHand/Aim, VR_RightHand/Aim (tracking space, metres)
///
/// Once a frame, just before Unity draws (Application.onBeforeRender), the headset's frame is waited for, the eyes
/// and hands are read at that frame's display time and the holder is placed. FrameSubmit sends the pictures at the
/// end of the frame.
/// </summary>
internal class VRRig
{
	public static VRRig I;

	/// <summary>OpenXR is running and the eye textures exist.</summary>
	public static bool Ready;

	public VRBehaviour Host;

	public Transform Root;
	public Transform Holder;
	public Transform Head;
	public Transform LeftHand;
	public Transform RightHand;
	public Transform LeftAim;
	public Transform RightAim;

	public EyeCameras Eyes;

	public Camera LeftEye => Eyes?.Left;
	public Camera RightEye => Eyes?.Right;

	/// <summary>Which way VR_Root faces in the world (degrees).</summary>
	public float RootYaw;

	/// <summary>The headset reported a pose this frame.</summary>
	public bool TrackingValid;

	/// <summary>Raised every frame once the eyes and hands are placed (before the frame is drawn).</summary>
	public static event System.Action OnPoseUpdated;

	public Transform MainHand => Plugin.LeftHanded.Value ? LeftHand : RightHand;
	public Transform OffHand => Plugin.LeftHanded.Value ? RightHand : LeftHand;
	public Transform MainAim => Plugin.LeftHanded.Value ? LeftAim : RightAim;
	public Transform OffAim => Plugin.LeftHanded.Value ? RightAim : LeftAim;

	public float HeadWorldYaw => Head.eulerAngles.y;

	/// <summary>Your standing eye height above the real floor (metres): [View] YourEyeHeight, 1.60 until measured.</summary>
	public static float UserEyeHeight => Plugin.YourEyeHeight.Value > 0.5f ? Plugin.YourEyeHeight.Value : 1.6f;

	/// <summary>Game metres per real metre right now (1 = life size; the diorama is much bigger).</summary>
	public static float S => I != null && I.Holder != null ? I.Holder.localScale.x : 1f;

	/// <summary>The last "Measure your height" result, shown next to it in the settings menu.</summary>
	public static string MeasureResult = "";

	// The recentred spot: where your head was in the room and which way it faced. The holder is rebuilt from these
	// every frame, so a change of scale keeps the same spot under you.
	private Vector3 centre;
	private float centreYaw;
	private bool centreWanted = true;

	// Your real floor in the room (0 with a STAGE space; else guessed from your eye height) and, seated, how far you
	// are lifted to your standing eye height. Taken again only by a full recentre.
	private float floor;
	private float seatLift;
	private bool floorWanted = true;
	private bool wasSeated;

	private int posedFrame = -1;
	private bool snapHeld;
	private Quaternion aimTilt = Quaternion.identity;

	private readonly float[] pos = new float[3];
	private readonly float[] rot = new float[4];

	public static void Create(VRBehaviour host)
	{
		I = new VRRig { Host = host };
		I.Build();
	}

	private void Build()
	{
		Application.runInBackground = true;
		Root = new GameObject("VR_Root").transform;
		Object.DontDestroyOnLoad(Root.gameObject);
		Holder = Child("VR_Holder", Root);
		Head = Child("VR_Head", Holder);
		Eyes = new EyeCameras(Holder);
		LeftHand = Child("VR_LeftHand", Holder);
		RightHand = Child("VR_RightHand", Holder);
		LeftAim = Child("Aim", LeftHand);
		RightAim = Child("Aim", RightHand);
		ReadAimTilt();
		Plugin.AimRotationOffset.SettingChanged += (object s, System.EventArgs e) => ReadAimTilt();
		ControllerMarkers.Create(LeftAim, RightAim);
		TurnVignette.Create(Head);
		HeadAudio.Create();
		try
		{
			VrScreen.Create();
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogError("Could not create the UI screen: " + ex);
		}
		FrameSubmit.Init(this);
	}

	private static Transform Child(string name, Transform parent)
	{
		Transform t = new GameObject(name).transform;
		t.SetParent(parent, false);
		return t;
	}

	// [Aiming] AimRotationOffset: the pointing direction relative to the controller's grip pose.
	private void ReadAimTilt()
	{
		aimTilt = Quaternion.Euler(Plugin.ParseVector(Plugin.AimRotationOffset.Value, new Vector3(70f, 0f, 0f)));
		LeftAim.localRotation = aimTilt;
		RightAim.localRotation = aimTilt;
	}

	public bool TryStartOpenXR(int attempt)
	{
		Plugin.L.LogInfo("Starting OpenXR (try " + attempt + ")");
		if (!XR.Start() || !Eyes.CreateTextures())
		{
			Plugin.L.LogWarning("OpenXR is not ready. Is the headset on and SteamVR (or another OpenXR runtime) running?");
			return false;
		}
		Ready = true;
		FrameSubmit.ApplyFrameRate();
		HeadAudio.Apply();
		Plugin.L.LogInfo("OpenXR running");
		return true;
	}

	public void Shutdown()
	{
		if (Ready)
		{
			try
			{
				XR.Cleanup();
			}
			catch
			{
			}
		}
		Ready = false;
	}

	public void ApplyEyeTextures() => Eyes?.Rebuild();

	public RenderTexture OutputTexture(int eye) => Eyes?.Output(eye);

	public RenderTexture UpscaleTarget(int eye) => Eyes?.Upscaled(eye);

	public void EndOfFrame() => FrameSubmit.EndOfFrame(this);

	/// <summary>The character was moved by worldDelta to follow you (RoomScale): the recentred spot of your room moves
	/// with it, so your view stays where it is and only the character comes under you.</summary>
	public void ShiftCentre(Vector3 worldDelta)
	{
		if (Holder == null)
		{
			return;
		}
		Vector3 d = Holder.InverseTransformVector(worldDelta);
		centre.x += d.x;
		centre.z += d.z;
	}

	/// <summary>Recentre the view on where you face now. full: also takes your floor / seated height again and puts
	/// the diorama back on the character at its starting size (what the player asks for).</summary>
	public void RequestRecenter(bool full = false)
	{
		centreWanted = true;
		if (full)
		{
			floorWanted = true;
			Diorama.Reset();
		}
	}

	/// <summary>Stand up straight and look ahead: your eye height above the floor is stored ([View] YourEyeHeight).
	/// Needs the room's floor (STAGE space) and Seated off.</summary>
	public void MeasureHeight()
	{
		float h = Head.localPosition.y;
		if (!XR.HasFloor)
		{
			MeasureResult = "No floor from the VR runtime: type it below";
		}
		else if (!TrackingValid)
		{
			MeasureResult = "No tracking";
		}
		else if (Plugin.Seated.Value)
		{
			MeasureResult = "Switch Seated off and stand up first (or type it below)";
		}
		else if (h < 1.3f || h > 2.2f)
		{
			MeasureResult = h.ToString("F2") + " m: not a standing eye height, stand up straight";
		}
		else
		{
			Plugin.YourEyeHeight.Value = Mathf.Round(h * 100f) / 100f;
			RequestRecenter(full: true);
			MeasureResult = "Measured " + h.ToString("F2") + " m";
		}
		Plugin.L.LogInfo("Height: " + MeasureResult);
	}

	/// <summary>Once a frame: snap / smooth turning with the main stick in first person.</summary>
	public void Turn()
	{
		bool allowed = Ready && Game.FirstPerson && Game.Driving && !Game.MenuContext && !Plugin.RightStickInGameplay.Value && !Controls.Held(Hand.Off, Btn.Grip);
		float x = allowed ? Controls.Stick(Hand.Main).x : 0f;
		if (!Plugin.SnapTurn.Value)
		{
			if (Mathf.Abs(x) > 0.1f)
			{
				RootYaw += x * Plugin.SmoothTurnSpeed.Value * Time.unscaledDeltaTime;
				TurnVignette.Turning();
			}
			return;
		}
		// one step per push: the stick has to come back to the middle before the next one
		if (snapHeld)
		{
			snapHeld = Mathf.Abs(x) > 0.3f;
		}
		else if (Mathf.Abs(x) > 0.7f)
		{
			snapHeld = true;
			RootYaw += Mathf.Sign(x) * Plugin.SnapTurnAngle.Value;
			TurnVignette.Snap();
		}
	}

	/// <summary>Application.onBeforeRender (FrameSubmit): once a frame, the last moment before the eyes draw.</summary>
	public void BeforeRender()
	{
		if (posedFrame == Time.frameCount)
		{
			return;
		}
		posedFrame = Time.frameCount;
		long t0 = PerfDiag.Now;
		try
		{
			long t = PerfDiag.Now;
			Game.ReadCamera();
			PerfDiag.Named("pose: game camera", t);
			MenuTheater.ApplyEyes(this);
			if (!Ready)
			{
				return;
			}
			t = PerfDiag.Now;
			Eyes.Check();
			FlatCamera.Silence(Game.MainCam);
			Eyes.SetCullingMask(UiPass.EyeMask(this, FlatCamera.SceneMask()));
			MenuTheater.ApplyEyes(this);
			PerfDiag.Named("pose: eye cameras", t);
			t = PerfDiag.Now;
			ReadPoses();
			Place();
			Eyes.UpdateProjection(S);
			PerfDiag.Named("pose: UpdatePoses (incl. xrWaitFrame)", t);
			Game.ReadAim(this);
			HeadAudio.Follow(this);
			Fingers.Apply();
			FullBody.CopyPose();
			RaisePoseUpdated();
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogError("Before-render update failed: " + ex);
		}
		finally
		{
			PerfDiag.Add(PerfDiag.BeforeRender, t0);
		}
	}

	/// <summary>True when the poses of this frame were read (FrameSubmit only sends those frames).</summary>
	public bool PosedThisFrame => posedFrame == Time.frameCount;

	private static void RaisePoseUpdated()
	{
		System.Action handlers = OnPoseUpdated;
		if (handlers == null)
		{
			return;
		}
		foreach (System.Delegate d in handlers.GetInvocationList())
		{
			long t = PerfDiag.Now;
			try
			{
				((System.Action)d)();
			}
			catch (System.Exception ex)
			{
				Plugin.L.LogError("Pose handler " + d.Method.DeclaringType?.Name + "." + d.Method.Name + " failed: " + ex);
			}
			if (PerfDiag.On)
			{
				PerfDiag.Named("pose: " + d.Method.DeclaringType?.Name + "." + d.Method.Name, t);
			}
		}
	}

	// The headset's frame: wait for it, then read both eyes and both hands at its display time.
	private void ReadPoses()
	{
		XR.WaitFrame();
		long when = XR.DisplayTime;
		TrackingValid = when > 0;
		if (!TrackingValid)
		{
			return;
		}
		Transform l = Eyes.Left.transform, r = Eyes.Right.transform;
		XR.GetEyePose(0, pos, rot);
		l.SetLocalPositionAndRotation(OpenXRPosition(pos), OpenXRRotation(rot));
		XR.GetEyePose(1, pos, rot);
		r.SetLocalPositionAndRotation(OpenXRPosition(pos), OpenXRRotation(rot));
		Head.SetLocalPositionAndRotation(Vector3.Lerp(l.localPosition, r.localPosition, 0.5f), Quaternion.Slerp(l.localRotation, r.localRotation, 0.5f));
		XR.GetHandPose(0, pos, rot, when);
		LeftHand.SetLocalPositionAndRotation(OpenXRPosition(pos), OpenXRRotation(rot));
		XR.GetHandPose(1, pos, rot, when);
		RightHand.SetLocalPositionAndRotation(OpenXRPosition(pos), OpenXRRotation(rot));
		for (int h = 0; h < 2; h++)
		{
			if (XR.GetAimInGrip(h, pos, rot))
			{
				gripToAim[h] = OpenXRRotation(rot);
				hasAim[h] = true;
				if (!aimLogged[h])
				{
					aimLogged[h] = true;
					Vector3 e = gripToAim[h].eulerAngles;
					Plugin.L.LogInfo("Controllers: the runtime's aim pose on the " + (h == 0 ? "left" : "right") + " grip pose: turned (" + e.x.ToString("0.0") + ", " + e.y.ToString("0.0")
						+ ", " + e.z.ToString("0.0") + ") deg, offset " + OpenXRPosition(pos).ToString("F3") + " m");
				}
			}
		}
	}

	private readonly Quaternion[] gripToAim = new Quaternion[2] { Quaternion.identity, Quaternion.identity };
	private readonly bool[] hasAim = new bool[2];
	private readonly bool[] aimLogged = new bool[2];

	/// <summary>How the runtime's aim pose (its pointing ray: forward along the controller, up on its top) is turned
	/// on the grip pose of a controller; false until the runtime has given one.</summary>
	public bool GripToAim(bool left, out Quaternion q)
	{
		q = gripToAim[left ? 0 : 1];
		return hasAim[left ? 0 : 1];
	}

	// OpenXR is right-handed (-z forward), Unity left-handed (+z forward): flip z.
	private static Vector3 OpenXRPosition(float[] p) => new Vector3(p[0], p[1], -p[2]);

	private static Quaternion OpenXRRotation(float[] q) => new Quaternion(-q[0], -q[1], q[2], q[3]);

	// Puts the rig on the view's anchor and the recentred spot of your room on it.
	private void Place()
	{
		ViewAnchor.Update(this);
		if (ViewAnchor.FollowYaw)
		{
			RootYaw = ViewAnchor.Yaw;
		}
		Root.SetPositionAndRotation(ViewAnchor.Position, Quaternion.Euler(0f, RootYaw, 0f));
		if (Plugin.Seated.Value != wasSeated)
		{
			wasSeated = Plugin.Seated.Value;
			RequestRecenter(full: true);
		}
		if (centreWanted && TrackingValid)
		{
			centreWanted = false;
			centre = Head.localPosition;
			centreYaw = Head.localEulerAngles.y;
			if (floorWanted)
			{
				floorWanted = false;
				TakeFloor();
			}
			Plugin.L.LogInfo("Recentred (facing " + centreYaw.ToString("F1") + " degrees in the room)");
		}
		float s = ViewAnchor.Scale;
		if (!Mathf.Approximately(Holder.localScale.x, s))
		{
			Holder.localScale = new Vector3(s, s, s);
		}
		Quaternion facing = Quaternion.Euler(0f, centreYaw, 0f);
		Holder.localRotation = Quaternion.Inverse(facing);
		Holder.localPosition = -(Holder.localRotation * SpotOnAnchor(facing)) * s;
	}

	// The point of the room (tracking space) that lands on the anchor:
	//  Eyes  - your eye height above your floor at the recentred spot (the game's camera, the title room);
	//  Feet  - your floor at the recentred spot (first person: your feet on the character's);
	//  Table - the table top in front of the recentred spot (diorama).
	private Vector3 SpotOnAnchor(Quaternion facing)
	{
		float ground = floor - seatLift;
		switch (ViewAnchor.Point)
		{
		case ViewAnchor.Kind.Feet:
			return new Vector3(centre.x, ground, centre.z);
		case ViewAnchor.Kind.Table:
		{
			Vector3 t = centre + facing * new Vector3(0f, 0f, Plugin.DioramaTableDistance.Value);
			return new Vector3(t.x, floor + Plugin.DioramaTableTop.Value, t.z);
		}
		default:
			return new Vector3(centre.x, ground + UserEyeHeight, centre.z);
		}
	}

	private void TakeFloor()
	{
		float head = Head.localPosition.y;
		if (XR.HasFloor)
		{
			floor = 0f;
			seatLift = Plugin.Seated.Value ? Mathf.Max(0f, UserEyeHeight - head) : 0f;
		}
		else
		{
			// no floor from the runtime: your head now is taken to be at your eye height
			floor = head - UserEyeHeight;
			seatLift = 0f;
		}
		Plugin.L.LogInfo("Floor: " + (XR.HasFloor ? "from the room" : "guessed") + ", your eye height " + UserEyeHeight.ToString("F2") + " m" + (seatLift > 0f ? ", seated: lifted " + seatLift.ToString("F2") + " m" : ""));
	}
}
