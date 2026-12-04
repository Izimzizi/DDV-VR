using UnityEngine;

namespace DDVVR;

/// <summary>Which controller: the one you aim / use tools with (Main, right unless LeftHanded) or the other one.</summary>
internal enum Hand { Main, Off }

/// <summary>The buttons every supported VR controller has, per hand. On the Steam Frame all four face buttons sit
/// on the right controller: X / Y count as the Off hand's Primary / Secondary there, like on Quest.</summary>
internal enum Btn { Trigger, Grip, Primary, Secondary, StickClick }

/// <summary>Buttons only some controllers have (Steam Frame: all of them; Quest: Menu). XInput bit layout, the same
/// as FrameControls.Buttons and SteamPad.</summary>
internal static class Extra
{
	public const int DpadUp = 0x0001, DpadDown = 0x0002, DpadLeft = 0x0004, DpadRight = 0x0008;
	public const int Menu = 0x0010, View = 0x0020, LeftBumper = 0x0100, RightBumper = 0x0200;
	public const int A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
}

/// <summary>
/// The VR controllers as the mod sees them, read once per frame from the OpenXR bridge (plus the Steam Frame's extra
/// buttons). Everything that reads VR buttons directly (settings menu, calibration, tools, pointer) asks here; what
/// reaches the game goes through GameControls.
/// </summary>
internal static class Controls
{
	private const int Buttons = 5;

	private static readonly bool[,] held = new bool[2, Buttons];
	private static readonly bool[,] wasHeld = new bool[2, Buttons];
	private static readonly float[] trigger = new float[2];
	private static readonly float[] grip = new float[2];
	private static readonly Vector2[] stick = new Vector2[2];
	private static int extra, prevExtra;
	private static int frame = -1;

	/// <summary>XR hand index (0 = left, 1 = right) of a hand.</summary>
	public static int Index(Hand h) => (h == Hand.Main) != Plugin.LeftHanded.Value ? 1 : 0;

	/// <summary>Steam Frame controllers are in use (all gamepad buttons exist for real).</summary>
	public static bool Frame => FrameControls.FrameActive;

	public static bool Held(Hand h, Btn b) { Read(); return held[(int)h, (int)b]; }

	/// <summary>Went down this frame.</summary>
	public static bool Pressed(Hand h, Btn b) { Read(); return held[(int)h, (int)b] && !wasHeld[(int)h, (int)b]; }

	/// <summary>Went up this frame.</summary>
	public static bool Released(Hand h, Btn b) { Read(); return !held[(int)h, (int)b] && wasHeld[(int)h, (int)b]; }

	public static float Trigger(Hand h) { Read(); return trigger[(int)h]; }

	public static float Grip(Hand h) { Read(); return grip[(int)h]; }

	/// <summary>Thumbstick with the dead zone taken out (0..1 outside it).</summary>
	public static Vector2 Stick(Hand h) { Read(); return stick[(int)h]; }

	/// <summary>Extra buttons held now (Extra.* bits).</summary>
	public static int ExtraHeld { get { Read(); return extra; } }

	public static bool ExtraPressed(int bit) { Read(); return (extra & bit) != 0 && (prevExtra & bit) == 0; }

	/// <summary>Anything on the controllers is pressed or pushed (for "which input is in use" checks).</summary>
	public static bool AnyActive
	{
		get
		{
			Read();
			if (extra != 0 || stick[0].sqrMagnitude > 0.1f || stick[1].sqrMagnitude > 0.1f)
			{
				return true;
			}
			for (int h = 0; h < 2; h++)
			{
				for (int b = 0; b < Buttons; b++)
				{
					if (held[h, b])
					{
						return true;
					}
				}
			}
			return false;
		}
	}

	public static void Haptic(Hand h, float amplitude, float seconds)
	{
		if (!VRRig.Ready || !Plugin.Haptics.Value)
		{
			return;
		}
		try
		{
			XR.Haptic(Index(h), amplitude, seconds);
		}
		catch
		{
		}
	}

	private static void Read()
	{
		int f = Time.frameCount;
		if (f == frame)
		{
			return;
		}
		frame = f;
		System.Array.Copy(held, wasHeld, held.Length);
		prevExtra = extra;
		if (!VRRig.Ready)
		{
			System.Array.Clear(held, 0, held.Length);
			trigger[0] = trigger[1] = grip[0] = grip[1] = 0f;
			stick[0] = stick[1] = Vector2.zero;
			extra = 0;
			return;
		}
		extra = FrameControls.Active ? FrameControls.Buttons : 0;
		extra |= SteamPad.Buttons();
		for (int h = 0; h < 2; h++)
		{
			int xr = Index((Hand)h);
			trigger[h] = XR.Trigger(xr);
			grip[h] = XR.Grip(xr);
			XR.Stick(xr, out float x, out float y);
			stick[h] = DeadZone(new Vector2(x, y));
			// analog buttons: press a little deeper than they release, so they don't flicker at the edge
			held[h, (int)Btn.Trigger] = trigger[h] > (wasHeld[h, (int)Btn.Trigger] ? 0.35f : 0.55f);
			held[h, (int)Btn.Grip] = grip[h] > (wasHeld[h, (int)Btn.Grip] ? 0.35f : 0.55f);
			held[h, (int)Btn.Primary] = XR.Primary(xr);
			held[h, (int)Btn.Secondary] = XR.Secondary(xr);
			held[h, (int)Btn.StickClick] = XR.StickClick(xr);
		}
		if (Frame)
		{
			// the Frame's A / B / X / Y are all on the right controller: A / B = Main, X / Y = Off
			held[0, (int)Btn.Primary] |= (extra & Extra.A) != 0;
			held[0, (int)Btn.Secondary] |= (extra & Extra.B) != 0;
			held[1, (int)Btn.Primary] |= (extra & Extra.X) != 0;
			held[1, (int)Btn.Secondary] |= (extra & Extra.Y) != 0;
		}
	}

	private static Vector2 DeadZone(Vector2 v)
	{
		float dz = Plugin.StickDeadzone.Value;
		float m = v.magnitude;
		return m <= dz ? Vector2.zero : v * (Mathf.Clamp01((m - dz) / (1f - dz)) / m);
	}
}
