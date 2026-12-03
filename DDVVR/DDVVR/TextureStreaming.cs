using System;
using UnityEngine;

namespace DDVVR;

// Texture streaming (mipmap streaming). Unity loads each texture's detail levels as the cameras need them, within
// a memory budget. Two VR eyes with a wide view can need more than the game's budget, so Unity keeps loading and
// dropping detail, and the uploads land on the render thread as frame-time jumps. [Camera] TextureBudget multiplies
// the game's budget; PerfLog logs the streaming state each window.
internal static class TextureStreaming
{
	private static float gameBudget = -1f;

	private static float setBudget = -1f;

	private static float nextApply;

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
			if (Time.unscaledTime > nextApply)
			{
				nextApply = Time.unscaledTime + 2f;
				float cur = QualitySettings.streamingMipmapsMemoryBudget;
				// the game sets (and may change) its own budget: remember it whenever it isn't the one we set
				if (setBudget < 0f || Mathf.Abs(cur - setBudget) > 0.5f)
				{
					gameBudget = cur;
				}
				float want = gameBudget * Mathf.Clamp(Plugin.TextureBudget.Value, 0.5f, 16f);
				if (Mathf.Abs(cur - want) > 0.5f)
				{
					QualitySettings.streamingMipmapsMemoryBudget = want;
					Plugin.L.LogInfo("Texture streaming budget " + want.ToString("0") + " MB (the game's " + gameBudget.ToString("0") + " MB x " + Plugin.TextureBudget.Value.ToString("0.##") + ")");
				}
				setBudget = want;
			}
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
