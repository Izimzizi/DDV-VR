using System;
using UnityEngine;

namespace DreamlightVR;

// Texture streaming (mipmap streaming) state for PerfLog: Unity loads each texture's detail levels as the cameras
// need them, within the game's memory budget, and the uploads land on the render thread.
internal static class TextureStreaming
{
	// per PerfLog window
	private static int frames;

	private static long pendingSum;

	private static long pendingMax;

	private static long loadingMax;

	private static int logs;

	public static void Tick()
	{
		try
		{
			if (!PerfDiag.On)
			{
				return;
			}
			frames++;
			long pending = (long)Texture.streamingTexturePendingLoadCount;
			long loading = (long)Texture.streamingTextureLoadingCount;
			pendingSum += pending;
			if (pending > pendingMax)
			{
				pendingMax = pending;
			}
			if (loading > loadingMax)
			{
				loadingMax = loading;
			}
		}
		catch (Exception ex)
		{
			if (logs++ < 5)
			{
				Plugin.L.LogWarning("Texture streaming: " + ex.Message);
			}
		}
	}

	// PerfDiag, once per log window
	public static string Report()
	{
		try
		{
			const double MB = 1024.0 * 1024.0;
			string s = "texture streaming " + (QualitySettings.streamingMipmapsActive ? "on" : "off")
				+ ", budget " + QualitySettings.streamingMipmapsMemoryBudget.ToString("0") + " MB"
				+ ", wanted " + (Texture.desiredTextureMemory / MB).ToString("0") + " / target " + (Texture.targetTextureMemory / MB).ToString("0")
				+ " / loaded " + (Texture.currentTextureMemory / MB).ToString("0") + " MB (non-streamed " + (Texture.nonStreamingTextureMemory / MB).ToString("0") + " MB)"
				+ ", waiting to load avg " + ((double)pendingSum / Math.Max(1, frames)).ToString("0.#") + " max " + pendingMax
				+ ", loading max " + loadingMax + ", mip uploads " + Texture.streamingMipmapUploadCount;
			frames = 0;
			pendingSum = 0;
			pendingMax = 0;
			loadingMax = 0;
			return s;
		}
		catch (Exception ex)
		{
			return "texture streaming: " + ex.Message;
		}
	}
}
