using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Where each tool floats ([Hands] FloatPoses), and the editor that sets it ("Set float position ..." on the Hands
/// page, like the calibrations): while a tool floats, either hand's grip grabs the floating tool and moves / turns it
/// freely without taking it; A = save it for that tool, B = back to the built-in place (keeps adjusting), right stick
/// click = cancel. The game gets no input while it is on. A saved place is kept relative to your head's level frame
/// (your head, facing level forward) and replaces the built-in spot and turn (FloatTurns) whenever that tool floats;
/// the bob and sway go on top of it.
/// Places are kept for the right hand. When the tools hand is Left ([Hands] ToolsHand; each pick goes back to the
/// setting), the tool floats as the mirror image of its right-hand place across your head's level frame's middle
/// (x -> -x): a tool is not mirrored itself, so its mirror image is the tool turned so that its own mirror plane
/// (ToolMirror, from its mesh) lands mirrored (Mirrored). The editor stores what it saves in its right-hand form the
/// same way (mirroring twice gives the place back).
/// </summary>
internal static partial class HeldItem
{
	internal static bool FloatEditing;
	private static bool floatEditWant;
	private static string floatEditKey = "";
	// the floating tool's frame while editing (and the saved / built-in one this pick), in the rig root's space
	private static Pose floatEdit;
	private static bool floatEditDefault;
	// the grabbing controller and the tool's frame relative to it
	private static int floatEditGrabber = -1;
	private static Pose floatEditRel;

	// this pick's saved place, right-hand form, in your head's level frame at the pick (none: the built-in one)
	private static bool floatSavedOn;
	private static Pose floatSaved;
	// the built-in place this frame (before the bob and sway), in the rig root's space
	private static Pose floatBuiltIn;
	// this pick's default place (DefaultFloatPoses), right-hand form, in your head's level frame at the pick
	private static bool floatDefaultOn;
	private static Pose floatDefault;
	// your head's level frame at the pick, in the rig root's space
	private static Pose floatHead;
	private static int floatMirrorLogged = -1;
	// the tools hand when the tool was picked (its float places are mirrored for the left hand)
	private static bool floatLeft;

	private static Pose P(float x, float y, float z, float rx, float ry, float rz) => new Pose(new Vector3(x, y, z), Quaternion.Euler(rx, ry, rz));

	/// <summary>A place mirrored across your head's level frame's middle (x -> -x; the turn mirrored the same way).</summary>
	private static Pose MirrorX(Pose p) => new Pose(new Vector3(0f - p.P.x, p.P.y, p.P.z), new Quaternion(p.R.x, 0f - p.R.y, 0f - p.R.z, p.R.w));

	/// <summary>
	/// The mirror image of the tool at x (its frame, in your head's level frame) across that frame's middle (x -> -x),
	/// as an unmirrored tool: x' = M x L, M flipping the head frame's x and L the tool's own mirror plane (unit normal
	/// n, n . p = d, in the tool's frame). Every point p of the tool is drawn at x'(p) = M(x(L p)): the reflection of
	/// x(L p), and the tool's mesh at L p is the same as at p. Mirroring twice gives x back.
	/// </summary>
	private static Pose Mirrored(Pose x, Vector3 n, float d)
	{
		Vector3 Flip(Vector3 v) => new Vector3(0f - v.x, v.y, v.z);
		Vector3 fwd = Flip(x.R * (Vector3.forward - 2f * n.z * n));
		Vector3 up = Flip(x.R * (Vector3.up - 2f * n.y * n));
		return new Pose(Flip(x.P + 2f * d * (x.R * n)), Quaternion.LookRotation(fwd, up));
	}

	/// <summary>
	/// A float place set for one hand (relLeft: the left), for this pick's tools hand: the same, or its mirror image
	/// (Mirrored; MirrorX with no plane).
	/// </summary>
	private static Pose ForSide(Pose rel, bool relLeft = false)
	{
		if (floatLeft == relLeft)
		{
			return rel;
		}
		return MirrorPlane(out Vector3 n, out float d) ? Mirrored(rel, n, d) : MirrorX(rel);
	}

	// The built-in float places, set with the float position editor in play (2026-12-08): for the right hand, but the
	// pickaxe's was set with the tools hand left (DefaultSetLeft): kept as set, so the right hand gets its mirror image.
	private static readonly Dictionary<string, Pose> DefaultFloatPoses = new Dictionary<string, Pose>
	{
		["acc_wateringcan"] = P(0.113f, -0.112f, 0.539f, 13.7f, 118.2f, 102.3f),
		["acc_pickaxe"] = P(-0.078f, -0.321f, 0.679f, 88.0f, 5.5f, 169.1f),
		["FishingRod"] = P(-0.012f, -0.342f, 0.482f, 48.8f, 162.2f, 63.4f),
		["acc_gardeningShovel"] = P(-0.016f, -0.497f, 0.624f, 298.4f, 125.9f, 336.3f),
		["acc_phone"] = P(-0.082f, -0.328f, 0.573f, 53.2f, 141.1f, 327.6f)
	};

	private static readonly HashSet<string> DefaultSetLeft = new HashSet<string> { "acc_pickaxe" };
	// this pick's saved / default place is in its left-hand form
	private static bool floatSavedLeft;
	private static bool floatDefaultLeft;

	/// <summary>Settings menu: start the float position editor.</summary>
	internal static void StartFloatEdit() => floatEditWant = true;

	// your head's level frame: at your head, facing level forward
	private static Pose HeadLevel(VRRig rig)
	{
		Transform head = rig.Head;
		Vector3 fwd = head.forward;
		fwd.y = 0f;
		if (fwd.sqrMagnitude < 1e-4f)
		{
			fwd = rig.Root.forward;
		}
		return new Pose(head.position, Quaternion.LookRotation(fwd.normalized));
	}

	/// <summary>A new pick: the tool's saved float place (if any), from your head where you are now.</summary>
	private static void FloatSavedForPick(VRRig rig)
	{
		floatLeft = ToolsLeftNow;
		floatHead = new Pose(rig.Root).Inverse() * HeadLevel(rig);
		floatDefaultOn = DefaultFloatPoses.TryGetValue(HeldName, out floatDefault);
		bool own = FloatPoses().TryGetValue(HeldName, out Pose saved);
		floatSavedOn = own || floatDefaultOn;
		floatDefaultLeft = floatDefaultOn && DefaultSetLeft.Contains(HeldName);
		floatSaved = own ? saved : floatDefault;
		floatSavedLeft = !own && floatDefaultLeft;
	}

	// a place (head frame at the pick, set for the left hand or not) for this pick's hand, in the rig root's space
	private static Pose FloatToRoot(Pose rel, bool relLeft) => floatHead * ForSide(rel, relLeft);

	// Once per pick: the place's mirror and where the tool's middle (its centre of mass, else its plane's point) ends up
	// for each hand, in your head's level frame: the same distance, x mirrored.
	private static void LogFloatMirror()
	{
		if (floatMirrorLogged == pickCount || !floatSavedOn)
		{
			return;
		}
		bool plane = MirrorPlane(out Vector3 n, out float d);
		if (!plane && (ToolMirror.ContainsKey(HeldName) || GripMirror.ContainsKey(HeldName) || HeldName == "FishingRod"))
		{
			// its parts not found yet
			return;
		}
		floatMirrorLogged = pickCount;
		// the right hand's place
		Pose r = floatSavedLeft ? (plane ? Mirrored(floatSaved, n, d) : MirrorX(floatSaved)) : floatSaved;
		Pose l = plane ? Mirrored(r, n, d) : MirrorX(r);
		Vector3 c = comLine != null ? comLine.P[0] : n * d;
		Vector3 cr = r.Point(c);
		// the same point of the tool's mesh in the mirror image: its reflection across the tool's plane
		Vector3 cl = l.Point(plane ? c - 2f * (Vector3.Dot(n, c) - d) * n : c);
		// two directions in the tool's plane (its frame's y and z, put into the plane): in the mirror image they are the
		// right hand's with x negated (the can's up and spout point the same way up / ahead)
		Vector3 u = (Vector3.up - n.y * n).normalized, f = (Vector3.forward - n.z * n).normalized;
		Plugin.L.LogInfo("Float mirror: " + HeldName + (floatLeft ? " (tools hand left)" : " (tools hand right)") + ", " + (plane ? "mirror plane n " + n.ToString("F3") + " d " + d.ToString("F3") + " in the tool's frame" : "no mirror plane: x -> -x") + "; middle right " + cr.ToString("F3") + " (" + cr.magnitude.ToString("F3") + " m from the eyes), left " + cl.ToString("F3") + " (" + cl.magnitude.ToString("F3") + " m); in-plane y right " + (r.R * u).ToString("F2") + " left " + (l.R * u).ToString("F2") + ", in-plane z right " + (r.R * f).ToString("F2") + " left " + (l.R * f).ToString("F2") + "; right " + FormatPose(r) + ", left " + FormatPose(l));
	}

	/// <summary>
	/// GrabTick, floating: the tool's frame from the editor or its saved place (true, hp / hr set), else false (the
	/// built-in place). builtIn: the built-in frame this frame (before the bob and sway).
	/// </summary>
	private static bool FloatPlace(VRRig rig, Vector3 bp, Quaternion br, out Vector3 hp, out Quaternion hr)
	{
		Pose root = new Pose(rig.Root);
		floatBuiltIn = root.Inverse() * new Pose(bp, br);
		Pose x;
		if (FloatEditing && floatEditKey == HeldName)
		{
			x = root * floatEdit;
		}
		else if (floatSavedOn)
		{
			if (pickSettled)
			{
				LogFloatMirror();
			}
			x = root * FloatToRoot(floatSaved, floatSavedLeft);
		}
		else
		{
			hp = bp;
			hr = br;
			return false;
		}
		hp = x.P;
		hr = x.R;
		return true;
	}

	/// <summary>Every frame (HeldItem.Tick): the float position editor.</summary>
	private static void FloatEditTick()
	{
		VRRig rig = VRRig.I;
		if (floatEditWant)
		{
			floatEditWant = false;
			if (rig == null || !rig.TrackingValid || !Grabbing || grabState != GrabState.Float || !Plugin.FloatTools.Value)
			{
				Plugin.L.LogInfo("Float position: no tool is floating - pick one from the tool wheel first");
				Controls.Haptic(global::DreamlightVR.Hand.Main, 0.3f, 0.3f);
				return;
			}
			FloatEditing = true;
			floatEditKey = HeldName;
			floatEdit = floatSavedOn ? FloatToRoot(floatSaved, floatSavedLeft) : floatBuiltIn;
			floatEditDefault = !FloatPoses().ContainsKey(HeldName);
			floatEditGrabber = -1;
			Controls.Haptic(global::DreamlightVR.Hand.Main, 0.5f, 0.1f);
			Plugin.L.LogInfo("Float position: " + floatEditKey + " - grip it to move it, A = save, B = default, right stick click = cancel");
		}
		if (!FloatEditing)
		{
			return;
		}
		if (rig == null || !rig.TrackingValid || !Grabbing || grabState != GrabState.Float || HeldName != floatEditKey)
		{
			Plugin.L.LogInfo("Float position: stopped (" + floatEditKey + " no longer floats) - nothing saved");
			FloatEditing = false;
			return;
		}
		global::DreamlightVR.Hand main = global::DreamlightVR.Hand.Main;
		if (Controls.Pressed(main, Btn.Primary))
		{
			Dictionary<string, Pose> all = FloatPoses();
			if (floatEditDefault)
			{
				all.Remove(floatEditKey);
				floatSavedOn = floatDefaultOn;
				floatSaved = floatDefault;
				floatSavedLeft = floatDefaultLeft;
			}
			else
			{
				// kept in its right-hand form (mirroring again gives it back), relative to your head now; this pick
				// keeps it where you left it
				all[floatEditKey] = ForSide(HeadLevel(rig).Inverse() * (new Pose(rig.Root) * floatEdit));
				floatSavedOn = true;
				floatSaved = ForSide(floatHead.Inverse() * floatEdit);
				floatSavedLeft = false;
			}
			Plugin.FloatPoses.Value = FormatPoses(all);
			Plugin.L.LogInfo("Float position: saved " + floatEditKey + (floatEditDefault ? " = the built-in place" : " = " + FormatPose(all[floatEditKey])));
			Controls.Haptic(main, 0.8f, 0.2f);
			FloatEditing = false;
			return;
		}
		if (Controls.Pressed(main, Btn.StickClick))
		{
			Plugin.L.LogInfo("Float position: cancelled - " + floatEditKey + " unchanged");
			Controls.Haptic(main, 0.3f, 0.05f);
			FloatEditing = false;
			return;
		}
		if (Controls.Pressed(main, Btn.Secondary))
		{
			floatEdit = floatDefaultOn ? FloatToRoot(floatDefault, floatDefaultLeft) : floatBuiltIn;
			floatEditDefault = true;
			floatEditGrabber = -1;
			Controls.Haptic(main, 0.5f, 0.1f);
		}
		// either grip grabs the floating tool and moves it with that controller
		Pose root = new Pose(rig.Root);
		for (int k = 0; k < 2; k++)
		{
			Transform c = k == 0 ? rig.LeftHand : rig.RightHand;
			if (c == null)
			{
				continue;
			}
			global::DreamlightVR.Hand h = HandOf(rig, c);
			if (floatEditGrabber == -1 && Controls.Pressed(h, Btn.Grip))
			{
				floatEditGrabber = k;
				floatEditRel = new Pose(c).Inverse() * (root * floatEdit);
				Controls.Haptic(h, 0.4f, 0.05f);
			}
			if (floatEditGrabber == k)
			{
				if (!Controls.Held(h, Btn.Grip))
				{
					floatEditGrabber = -1;
					continue;
				}
				floatEdit = root.Inverse() * (new Pose(c) * floatEditRel);
				floatEditDefault = false;
			}
		}
	}

	// ---------- [Hands] FloatPoses: name=px,py,pz,rx,ry,rz;... (metres and Euler degrees, in your head's level frame) ----------

	private static Dictionary<string, Pose> FloatPoses()
	{
		Dictionary<string, Pose> all = new Dictionary<string, Pose>();
		foreach (string item in (Plugin.FloatPoses.Value ?? "").Split(';'))
		{
			int eq = item.IndexOf('=');
			if (eq <= 0)
			{
				continue;
			}
			string[] n = item.Substring(eq + 1).Split(',');
			if (n.Length != 6)
			{
				continue;
			}
			float[] v = new float[6];
			bool ok = true;
			for (int i = 0; i < 6 && ok; i++)
			{
				ok = float.TryParse(n[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]);
			}
			if (ok)
			{
				all[item.Substring(0, eq).Trim()] = new Pose(new Vector3(v[0], v[1], v[2]), Quaternion.Euler(v[3], v[4], v[5]));
			}
		}
		return all;
	}

	private static string FormatPose(Pose p)
	{
		Vector3 e = p.R.eulerAngles;
		float[] v = { p.P.x, p.P.y, p.P.z, e.x, e.y, e.z };
		StringBuilder sb = new StringBuilder();
		for (int i = 0; i < v.Length; i++)
		{
			sb.Append(i > 0 ? "," : "").Append(v[i].ToString(i < 3 ? "0.000" : "0.0", CultureInfo.InvariantCulture));
		}
		return sb.ToString();
	}

	private static string FormatPoses(Dictionary<string, Pose> all)
	{
		StringBuilder sb = new StringBuilder();
		foreach (KeyValuePair<string, Pose> kv in all)
		{
			sb.Append(sb.Length > 0 ? ";" : "").Append(kv.Key).Append('=').Append(FormatPose(kv.Value));
		}
		return sb.ToString();
	}
}
