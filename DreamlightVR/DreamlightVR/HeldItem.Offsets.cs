using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BepInEx.Configuration;
using UnityEngine;

namespace DreamlightVR;

/// <summary>
/// Placements kept in the config as "name=px,py,pz,rx,ry,rz;name=..." (metres and degrees, in the controller's space):
///  - [Hands] HeldItemOffsets: where the item hand sits on the main controller, per held item (without character
///    hands); [Hands] HeldItemPosition / HeldItemRotation for items without an entry.
///  - [Hands] HandOffsets: with character hands, the fine-tuning of each hand's grip on its controller ("right" /
///    "left"); a controller without its own entry uses the mirror image of the other one.
/// The calibration mode (ItemCalibration) overrides both while it runs and saves through SetOffsets / SetHandOffset.
/// </summary>
internal static partial class HeldItem
{
	private static OffsetTable itemOffsets;
	private static OffsetTable handOffsets;

	private static OffsetTable ItemOffsets => itemOffsets ??= new OffsetTable(Plugin.HeldItemOffsets, null);

	private static OffsetTable HandOffsets => handOffsets ??= new OffsetTable(Plugin.HandOffsets, key => key == "left" || key == "right");

	// the grip frame right on the hand's frame (HandFrame): no offset or turn of our own
	private static readonly float[] NoOffset = new float[6];

	/// <summary>The placement for items without an entry: [Hands] HeldItemPosition and HeldItemRotation.</summary>
	internal static float[] Defaults()
	{
		Vector3 p = Plugin.Vec(Plugin.WeaponPositionOffset.Value);
		Vector3 r = Plugin.Vec(Plugin.WeaponRotationOffset.Value);
		return new float[6] { p.x, p.y, p.z, r.x, r.y, r.z };
	}

	/// <summary>The placement of the held item now: the calibration's while it runs, else the item's entry, else the default.</summary>
	public static float[] OffsetNow()
	{
		float[] cal = ItemCalibration.Override;
		if (cal != null)
		{
			return cal;
		}
		return HeldName.Length > 0 && ItemOffsets.TryGet(HeldName, out float[] o) ? o : Defaults();
	}

	/// <summary>Stores an item's placement in [Hands] HeldItemOffsets.</summary>
	internal static void SetOffsets(string key, float[] value)
	{
		ItemOffsets.Set(key, value);
	}

	/// <summary>"left" or "right": the controller the bone follows, which names its entry in [Hands] HandOffsets.</summary>
	internal static string HandKey(Transform bone)
	{
		return OnLeftController(bone) ? "left" : "right";
	}

	/// <summary>The starting point when a hand is calibrated: no offset.</summary>
	internal static float[] DefaultHandOffset(string key)
	{
		return (float[])NoOffset.Clone();
	}

	/// <summary>The grip frame on the bone's controller (px,py,pz, rx,ry,rz in the controller's space).</summary>
	internal static float[] HandOffset(Transform bone)
	{
		string key = HandKey(bone);
		float[] cal = ItemCalibration.HandOverride(key);
		if (cal != null)
		{
			return cal;
		}
		if (HandOffsets.TryGet(key, out float[] o))
		{
			return o;
		}
		// the controllers are mirror images of each other
		if (HandOffsets.TryGet(key == "left" ? "right" : "left", out o))
		{
			return new float[6] { -o[0], o[1], o[2], o[3], -o[4], -o[5] };
		}
		return NoOffset;
	}

	/// <summary>Stores a hand's grip offset in [Hands] HandOffsets.</summary>
	internal static void SetHandOffset(string key, float[] value)
	{
		HandOffsets.Set(key, value);
	}
}

/// <summary>
/// A config string of named six-number entries, "name=px,py,pz,rx,ry,rz;name=...". Read again whenever the config
/// value changes (the file can be edited while the game runs); written back in the same form.
/// </summary>
internal sealed class OffsetTable
{
	private readonly ConfigEntry<string> entry;
	private readonly Func<string, bool> accept;
	private readonly Dictionary<string, float[]> values = new Dictionary<string, float[]>();
	private string read;

	/// <param name="accept">Which names to keep (null: all).</param>
	public OffsetTable(ConfigEntry<string> entry, Func<string, bool> accept)
	{
		this.entry = entry;
		this.accept = accept;
	}

	public bool TryGet(string key, out float[] value)
	{
		Load();
		return values.TryGetValue(key, out value);
	}

	public void Set(string key, float[] value)
	{
		Load();
		values[key] = (float[])value.Clone();
		StringBuilder sb = new StringBuilder();
		foreach (KeyValuePair<string, float[]> kv in values)
		{
			if (sb.Length > 0)
			{
				sb.Append(';');
			}
			sb.Append(kv.Key).Append('=');
			for (int i = 0; i < 6; i++)
			{
				sb.Append(i > 0 ? "," : "").Append(kv.Value[i].ToString("0.###", CultureInfo.InvariantCulture));
			}
		}
		read = sb.ToString();
		entry.Value = read;
	}

	private void Load()
	{
		string cfg = entry.Value ?? "";
		if (cfg == read)
		{
			return;
		}
		read = cfg;
		values.Clear();
		foreach (string part in cfg.Split(';'))
		{
			int eq = part.IndexOf('=');
			if (eq <= 0)
			{
				continue;
			}
			string key = part.Substring(0, eq).Trim();
			string[] nums = part.Substring(eq + 1).Split(',');
			if (nums.Length != 6 || (accept != null && !accept(key)))
			{
				continue;
			}
			float[] v = new float[6];
			bool ok = true;
			for (int i = 0; i < 6; i++)
			{
				ok &= float.TryParse(nums[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]);
			}
			if (ok)
			{
				values[key] = v;
			}
		}
	}
}
