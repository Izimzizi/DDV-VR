using System;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DDVVR;

// Lamps (street lights and other point / spot lights). URP draws the shadows of these "additional" lights for every
// camera, so in VR both eyes pay for them. [Camera] LampShadows (on = as the game has them) switches their shadows
// off for testing. With [Diagnostics] PerfLog, the lights near you are logged now and then.
internal static class Lamps
{
	private static readonly System.Collections.Generic.Dictionary<IntPtr, LightShadows> orig = new System.Collections.Generic.Dictionary<IntPtr, LightShadows>();

	private static int scenes = -1;

	private static bool lastSetting = true;

	private static float nextScan;

	private static float nextLog;

	private static int logs;

	private static bool assetLogged;

	public static void Tick()
	{
		try
		{
			bool want = Plugin.LampShadows.Value;
			int sc = UnityEngine.SceneManagement.SceneManager.sceneCount;
			bool log = PerfDiag.On && logs < 20 && Time.unscaledTime > nextLog;
			// scan only when something can have changed: a scene loaded, the setting flipped, every 30 s while
			// the shadows are switched off (lamps that appear later), or for the log
			if (sc == scenes && want == lastSetting && !log && (want || Time.unscaledTime < nextScan))
			{
				return;
			}
			scenes = sc;
			nextScan = Time.unscaledTime + 30f;
			bool flipped = want != lastSetting;
			lastSetting = want;
			if (want && !flipped && !log)
			{
				return;
			}
			Light[] lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
			Vector3 head = (VRRig.I != null && VRRig.I.Head != null) ? VRRig.I.Head.position : Vector3.zero;
			int point = 0, spot = 0, dir = 0, other = 0, active = 0, shadowed = 0, near = 0, nearShadowed = 0, changed = 0;
			foreach (Light l in lights)
			{
				if (l == null)
				{
					continue;
				}
				LightType t = l.type;
				if (t == LightType.Directional)
				{
					dir++;
					continue;
				}
				if (t == LightType.Point)
				{
					point++;
				}
				else if (t == LightType.Spot)
				{
					spot++;
				}
				else
				{
					other++;
				}
				IntPtr key = l.Pointer;
				if (!want)
				{
					if (!orig.ContainsKey(key))
					{
						orig[key] = l.shadows;
					}
					if (l.shadows != LightShadows.None)
					{
						l.shadows = LightShadows.None;
						changed++;
					}
				}
				else if (orig.TryGetValue(key, out var s))
				{
					if (l.shadows != s)
					{
						l.shadows = s;
						changed++;
					}
				}
				bool on = l.isActiveAndEnabled && l.intensity > 0f;
				LightShadows cur = orig.TryGetValue(key, out var o) && !want ? o : l.shadows;
				if (on)
				{
					active++;
					if (cur != LightShadows.None)
					{
						shadowed++;
					}
					if ((l.transform.position - head).sqrMagnitude < l.range * l.range + 900f)
					{
						near++;
						if (cur != LightShadows.None)
						{
							nearShadowed++;
						}
					}
				}
			}
			if (want)
			{
				orig.Clear();
			}
			if (flipped)
			{
				Plugin.L.LogInfo("Lamp shadows " + (want ? "back as the game has them" : "off") + " (" + changed + " lights changed)");
			}
			if (log)
			{
				nextLog = Time.unscaledTime + 30f;
				logs++;
				StringBuilder sb = new StringBuilder("Lamps: ");
				sb.Append(point).Append(" point, ").Append(spot).Append(" spot, ").Append(other).Append(" other, ").Append(dir).Append(" directional; ")
					.Append(active).Append(" on (").Append(shadowed).Append(" with shadows), ").Append(near).Append(" on near you (")
					.Append(nearShadowed).Append(" with shadows)").Append(want ? "" : " - lamp shadows switched off");
				if (!assetLogged)
				{
					assetLogged = true;
					try
					{
						UniversalRenderPipelineAsset a = GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
						if (a != null)
						{
							sb.Append("; URP: additional lights ").Append(a.additionalLightsRenderingMode).Append(", max ").Append(a.maxAdditionalLightsCount)
								.Append(" per object, shadows ").Append(a.supportsAdditionalLightShadows ? "on" : "off")
								.Append(", shadow atlas ").Append(a.additionalLightsShadowmapResolution);
						}
					}
					catch (Exception ex)
					{
						sb.Append("; URP asset: ").Append(ex.Message);
					}
				}
				Plugin.L.LogInfo(sb.ToString());
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 20)
			{
				Plugin.L.LogWarning("Lamps: " + ex.Message);
			}
		}
	}
}
