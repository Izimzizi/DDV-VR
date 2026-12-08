using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace DreamlightVR;

// Your own finger pose tweaks (Fingers.Tweak), in <BepInEx>\config\ddvvr_finger_poses.txt: one line per pose and
// joint, "pose joint roll sideways bend" in degrees on top of the built-in pose (pose = open, closed, point,
// thumbsup; joint = Finger0/01 thumb, Finger1/11 index, Finger2/21 middle group). FingerEditor writes it; edits by
// hand are read again as soon as the file is saved (a file watcher, no polling of the disk).
internal static class FingerPoses
{
	private static readonly string Path = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "dreamlightvr_finger_poses.txt");

	private static bool loaded;

	// The defaults: the maintainer's poses from the in-game editor (2026-12-07), in the file's own format.
	private static readonly string[] Defaults =
	{
		"open Finger0 0 7.3 -1.8",
		"open Finger01 0 0 0.1",
		"open Finger1 0 7.9 1",
		"open Finger11 0.1 0 0",
		"closed Finger01 0 -0.1 3.2",
		"closed Finger1 0 -8.1 12.1 -2.6 -12.4 0",
		"closed Finger11 0 2.8 29.9",
		"point Finger1 0 6.9 -8",
		"point Finger11 0 -5.5 0.4 0.1 -11.4 0",
		"thumbsup Finger0 -4 10.3 13.2",
		"thumbsup Finger01 0 -3 23.9",
		"ok Finger0 0 0.6 5.5",
		"ok Finger01 0 1.3 10.7",
		"ok Finger1 0 0.7 3.9 0.4 -3.9 0",
		"ok Finger11 0 33.7 83.5 -15.6 5 0",
		"ok Finger2 0 -2.4 9",
		"ok Finger21 0 1.8 9.4"
	};

	private static readonly Vector3[,] defTweak = new Vector3[5, 6];

	private static readonly Vector3[,] defMove = new Vector3[5, 6];

	private static bool defaultsRead;

	/// <summary>A joint's default turn and move in a pose (what "reset" goes back to).</summary>
	public static void Default(int pose, int joint, out Vector3 turn, out Vector3 move)
	{
		ReadDefaults();
		turn = defTweak[pose, joint];
		move = defMove[pose, joint];
	}

	private static void ReadDefaults()
	{
		if (defaultsRead)
		{
			return;
		}
		defaultsRead = true;
		Parse(Defaults, defTweak, defMove);
	}

	private static volatile bool changed;

	private static FileSystemWatcher watcher;

	/// <summary>Once a frame from Fingers: loads the file the first time and after it changed on disk.</summary>
	public static void Poll()
	{
		if (!loaded)
		{
			loaded = true;
			Load();
			Watch();
		}
		else if (changed)
		{
			changed = false;
			Load();
		}
	}

	private static void Watch()
	{
		try
		{
			watcher = new FileSystemWatcher(System.IO.Path.GetDirectoryName(Path), System.IO.Path.GetFileName(Path));
			watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
			watcher.Changed += OnChanged;
			watcher.Created += OnChanged;
			watcher.Renamed += OnRenamed;
			watcher.EnableRaisingEvents = true;
		}
		catch (Exception ex)
		{
			Plugin.L.LogWarning("Finger poses: can't watch the file (" + ex.Message + "), edits by hand need a restart");
		}
	}

	private static void OnChanged(object sender, FileSystemEventArgs e) => changed = true;

	private static void OnRenamed(object sender, RenamedEventArgs e) => changed = true;

	public static void Load()
	{
		ReadDefaults();
		Array.Copy(defTweak, Fingers.Tweak, defTweak.Length);
		Array.Copy(defMove, Fingers.Move, defMove.Length);
		if (!File.Exists(Path))
		{
			return;
		}
		string[] lines;
		try
		{
			lines = File.ReadAllLines(Path);
		}
		catch (IOException)
		{
			changed = true; // still being written: read again next frame
			return;
		}
		int n = Parse(lines, Fingers.Tweak, Fingers.Move);
		Plugin.L.LogInfo("Finger poses: " + n + " changes from the defaults in " + Path);
	}

	// each line sets that pose and joint's turn, and its move when given (else the move is left as it is)
	private static int Parse(string[] lines, Vector3[,] tweak, Vector3[,] move)
	{
		int n = 0;
		foreach (string raw in lines)
		{
			string line = raw.Trim();
			if (line.Length == 0 || line.StartsWith("#"))
			{
				continue;
			}
			string[] p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
			int k = Array.IndexOf(Fingers.PoseNames, p[0].ToLowerInvariant());
			int j = -1;
			for (int i = 0; i < 6 && p.Length > 1; i++)
			{
				if (string.Equals(Fingers.JointName(i), p[1], StringComparison.OrdinalIgnoreCase))
				{
					j = i;
				}
			}
			if (k < 0 || j < 0 || p.Length < 5 || !F(p[2], out float x) || !F(p[3], out float y) || !F(p[4], out float z))
			{
				Plugin.L.LogWarning("Finger poses: can't read line \"" + line + "\"");
				continue;
			}
			tweak[k, j] = new Vector3(x, y, z);
			if (p.Length >= 8 && F(p[5], out float mx) && F(p[6], out float my) && F(p[7], out float mz))
			{
				move[k, j] = new Vector3(mx, my, mz);
			}
			n++;
		}
		return n;
	}

	public static void Save()
	{
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("# DreamlightVR finger pose tweaks, written by the in-game finger editor (you can edit it by hand too).");
		sb.AppendLine("# Only what differs from the mod's defaults is listed; a pose and joint not listed uses the default.");
		sb.AppendLine("# pose joint roll sideways bend [along up side] - degrees on top of the built-in pose (negative bend closes),");
		sb.AppendLine("#   then an optional move in mm along the joint's own axes (along = toward the fingertip).");
		sb.AppendLine("# pose: open, closed, point, thumbsup, ok. joint: Finger0 / Finger01 thumb, Finger1 / Finger11 index, Finger2 / Finger21 middle group.");
		ReadDefaults();
		for (int k = 0; k < Fingers.PoseNames.Length; k++)
		{
			for (int j = 0; j < 6; j++)
			{
				Vector3 v = Fingers.Tweak[k, j];
				Vector3 m = Fingers.Move[k, j];
				if ((v - defTweak[k, j]).sqrMagnitude > 1e-4f || (m - defMove[k, j]).sqrMagnitude > 1e-4f)
				{
					sb.Append(Fingers.PoseNames[k]).Append(' ').Append(Fingers.JointName(j)).Append(' ')
						.Append(S(v.x)).Append(' ').Append(S(v.y)).Append(' ').Append(S(v.z))
						.Append(' ').Append(S(m.x)).Append(' ').Append(S(m.y)).Append(' ').Append(S(m.z)).AppendLine();
				}
			}
		}
		File.WriteAllText(Path, sb.ToString());
		Plugin.L.LogInfo("Finger poses saved to " + Path + ":\n" + sb);
	}

	private static bool F(string s, out float v) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

	private static string S(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);
}
