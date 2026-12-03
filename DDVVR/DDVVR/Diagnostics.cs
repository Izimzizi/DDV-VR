using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Il2CppSystem.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DDVVR;

internal static class Diagnostics
{
	private static readonly Regex bindingRx = new Regex("\"path\"\\s*:\\s*\"(<Gamepad>[^\"]*)\"[^{}]*?\"action\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.Compiled);

	public static void DumpScene()
	{
		StringBuilder stringBuilder = new StringBuilder("=== DDVVR report ===");
		try
		{
			stringBuilder.Append("\nCameras:");
			foreach (Camera allCamera in Camera.allCameras)
			{
				if (allCamera == null)
				{
					continue;
				}
				stringBuilder.Append("\n  ").Append(Util.Path(allCamera.transform)).Append(" [enabled ")
					.Append(allCamera.enabled)
					.Append(", depth ")
					.Append(allCamera.depth)
					.Append(", ")
					.Append(allCamera.clearFlags)
					.Append(", mask 0x")
					.Append(allCamera.cullingMask.ToString("X8"))
					.Append(allCamera.orthographic ? (", ORTHO size " + allCamera.orthographicSize.ToString("F1")) : (", fov " + allCamera.fieldOfView.ToString("F0")))
					.Append(", near ")
					.Append(allCamera.nearClipPlane.ToString("F3"))
					.Append(", far ")
					.Append(allCamera.farClipPlane.ToString("F0"))
					.Append((allCamera.targetTexture != null) ? (", RT " + allCamera.targetTexture.width + "x" + allCamera.targetTexture.height) : "");
				try
				{
					UniversalAdditionalCameraData universalAdditionalCameraData = Util.UData(allCamera);
					stringBuilder.Append(", ").Append(universalAdditionalCameraData.renderType).Append(", renderer ")
						.Append(universalAdditionalCameraData.m_RendererIndex)
						.Append(", post ")
						.Append(universalAdditionalCameraData.renderPostProcessing)
						.Append(", AA ")
						.Append(universalAdditionalCameraData.antialiasing);
					Il2CppSystem.Collections.Generic.List<Camera> cameraStack = universalAdditionalCameraData.cameraStack;
					if (cameraStack != null)
					{
						for (int i = 0; i < cameraStack.Count; i++)
						{
							if (cameraStack[i] != null)
							{
								stringBuilder.Append(", stacked ").Append(cameraStack[i].name);
							}
						}
					}
				}
				catch
				{
				}
				stringBuilder.Append(']');
			}
			if (Game.MainCam != null)
			{
				Transform transform = Game.MainCam.transform;
				stringBuilder.Append("\nGame camera at ").Append(transform.position.ToString("F1")).Append(" angles ")
					.Append(transform.eulerAngles.ToString("F0"));
				if (Game.PlayerT != null)
				{
					stringBuilder.Append(", ").Append((transform.position - Game.PlayerT.position).magnitude.ToString("F1")).Append(" m from the player");
				}
			}
		}
		catch (Exception ex)
		{
			stringBuilder.Append("\n  (cameras failed: " + ex.Message + ")");
		}
		try
		{
			if (Game.PlayerT != null)
			{
				stringBuilder.Append("\nPlayer " + Util.Path(Game.PlayerT) + " at " + Game.PlayerT.position.ToString("F1") + ":");
				Dump(stringBuilder, Game.PlayerT, 1, 3);
			}
		}
		catch (Exception ex2)
		{
			stringBuilder.Append("\n  (hierarchy failed: " + ex2.Message + ")");
		}
		try
		{
			stringBuilder.Append("\nCanvases:");
			foreach (Canvas item in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
			{
				if (item != null && item.isRootCanvas)
				{
					stringBuilder.Append("\n  ").Append(Util.Path(item.transform)).Append(" [")
						.Append(item.renderMode)
						.Append(", layer ")
						.Append(item.gameObject.layer)
						.Append(", order ")
						.Append(item.sortingOrder)
						.Append((item.worldCamera != null) ? (", camera " + item.worldCamera.name) : "")
						.Append(']');
				}
			}
			stringBuilder.Append("\nLayers:");
			for (int j = 0; j < 32; j++)
			{
				string value = LayerMask.LayerToName(j);
				if (!string.IsNullOrEmpty(value))
				{
					stringBuilder.Append(' ').Append(j).Append('=')
						.Append(value);
				}
			}
		}
		catch (Exception ex3)
		{
			stringBuilder.Append("\n  (canvases failed: " + ex3.Message + ")");
		}
		Plugin.L.LogInfo(stringBuilder.ToString());
	}

	private static void AppendGamepadBindings(StringBuilder sb, string json, string what)
	{
		if (string.IsNullOrEmpty(json))
		{
			return;
		}
		sb.Append("\nGamepad bindings (").Append(what).Append("):");
		HashSet<string> hashSet = new HashSet<string>();
		foreach (Match item in bindingRx.Matches(json))
		{
			string text = item.Groups[1].Value.Replace("<Gamepad>/", "") + " = " + item.Groups[2].Value;
			if (hashSet.Add(text))
			{
				sb.Append("\n  ").Append(text);
			}
		}
	}

	public static void Dump(StringBuilder sb, Transform t, int depth, int maxDepth)
	{
		if (t == null)
		{
			return;
		}
		for (int i = 0; i < t.childCount && i < 40; i++)
		{
			Transform child = t.GetChild(i);
			sb.Append('\n').Append(new string(' ', depth * 2)).Append(child.name)
				.Append(child.gameObject.activeSelf ? "" : " (off)")
				.Append(" layer ")
				.Append(child.gameObject.layer)
				.Append(" pos ")
				.Append(child.localPosition.ToString("F2"));
			Renderer component = child.GetComponent<Renderer>();
			if (component != null)
			{
				sb.Append(" [").Append(component.GetIl2CppType().Name).Append(']');
			}
			if (child.GetComponent<Camera>() != null)
			{
				sb.Append(" [Camera]");
			}
			if (depth < maxDepth)
			{
				Dump(sb, child, depth + 1, maxDepth);
			}
		}
	}
}
