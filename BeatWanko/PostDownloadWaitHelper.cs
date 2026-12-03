using System;
using System.IO;
using UnityEngine;

namespace BeatWanko;

internal static class PostDownloadWaitHelper
{
	internal const float DefaultWaitSeconds = 2.0f;

	internal const float MinAutoMaxWaitSeconds = 3.0f;

	internal const float MaxAutoMaxWaitSeconds = 12.0f;

	internal const float MaxManualWaitSeconds = 15.0f;

	internal const float MinSettleSeconds = 0.6f;

	internal const float RequiredStableWindowSeconds = 0.5f;

	internal const int RequiredStableFrames = 18;

	internal const float AbsoluteHitchThresholdSeconds = 0.035f;

	internal const float AdaptiveHitchMultiplier = 1.65f;

	internal const float AdaptiveHitchMarginSeconds = 0.008f;

	private static readonly object CacheLock = new object();

	private static DateTime _playlistCachedAtUtc = DateTime.MinValue;

	private static int _cachedPlaylistCount = -1;

	internal sealed class FrameStabilityTracker
	{
		private float _baselineDt = 0.014f;

		private int _baselineSamples;

		private int _lastGen2GcCount;

		internal float TotalElapsed { get; private set; }

		internal float StableElapsed { get; private set; }

		internal int StableFrames { get; private set; }

		internal float MaxWaitSeconds { get; }

		internal bool IsStable { get; private set; }

		internal bool TimedOut { get; private set; }

		internal bool IsReady => IsStable || TimedOut;

		internal FrameStabilityTracker(float maxWaitSeconds, int initialGen2GcCount)
		{
			MaxWaitSeconds = Math.Max(MinSettleSeconds, maxWaitSeconds);
			_lastGen2GcCount = initialGen2GcCount;
		}

		internal bool Step(float rawDt, bool isSongCoreLoading, int currentGen2GcCount, bool isPaused)
		{
			if (IsReady)
			{
				return true;
			}
			if (isPaused)
			{
				_lastGen2GcCount = currentGen2GcCount;
				return false;
			}
			float dt = ((rawDt > 0f) ? Math.Min(rawDt, 0.25f) : 0f);
			bool gcSpiked = currentGen2GcCount != _lastGen2GcCount;
			_lastGen2GcCount = currentGen2GcCount;
			TotalElapsed += dt;

			bool isHitch = isSongCoreLoading
				|| gcSpiked
				|| dt > AbsoluteHitchThresholdSeconds
				|| (_baselineSamples >= 6 && dt > Math.Max(_baselineDt * AdaptiveHitchMultiplier, _baselineDt + AdaptiveHitchMarginSeconds));

			if (isHitch)
			{
				StableElapsed = 0f;
				StableFrames = 0;
				if (!isSongCoreLoading && !gcSpiked && dt > 0.002f && dt <= AbsoluteHitchThresholdSeconds && _baselineSamples > 0)
				{
					_baselineDt = Mathf.Clamp(_baselineDt * 0.95f + dt * 0.05f, 0.006f, 0.028f);
				}
			}
			else
			{
				if (dt > 0.002f)
				{
					if (_baselineSamples == 0)
					{
						_baselineDt = Mathf.Clamp(dt, 0.006f, 0.028f);
					}
					else
					{
						_baselineDt = Mathf.Clamp(_baselineDt * 0.85f + dt * 0.15f, 0.006f, 0.028f);
					}
					_baselineSamples++;
				}
				StableElapsed += dt;
				StableFrames++;
			}

			if (!isSongCoreLoading && TotalElapsed >= MinSettleSeconds && StableElapsed >= RequiredStableWindowSeconds && StableFrames >= RequiredStableFrames)
			{
				IsStable = true;
				return true;
			}
			if (!isSongCoreLoading && TotalElapsed >= MaxWaitSeconds)
			{
				TimedOut = true;
				return true;
			}
			if (TotalElapsed >= MaxWaitSeconds + 6f)
			{
				TimedOut = true;
				return true;
			}
			return false;
		}
	}

	internal static float ComputeRecommendedWaitSeconds(int customSongCount, int playlistCount)
	{
		float songBonus = customSongCount switch
		{
			< 500 => 0.0f,
			< 1500 => 1.0f,
			< 3000 => 2.0f,
			< 6000 => 3.0f,
			< 10000 => 4.0f,
			_ => 5.0f
		};
		float playlistBonus = playlistCount switch
		{
			< 20 => 0.0f,
			< 60 => 1.0f,
			< 150 => 1.5f,
			< 300 => 2.0f,
			_ => 3.0f
		};
		return Mathf.Clamp(MinAutoMaxWaitSeconds + songBonus + playlistBonus, MinAutoMaxWaitSeconds, MaxAutoMaxWaitSeconds);
	}

	internal static int GetCustomSongCount()
	{
		try
		{
			int count = SongCoreBridge.CustomLevelCount();
			if (count > 0)
			{
				return count;
			}
			string dir = SongCoreBridge.CustomLevelsDirectory;
			if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
			{
				return Directory.GetDirectories(dir).Length;
			}
		}
		catch
		{
		}
		return 0;
	}

	internal static int GetPlaylistCount(bool forceRefresh = false)
	{
		lock (CacheLock)
		{
			if (!forceRefresh && _cachedPlaylistCount >= 0 && (DateTime.UtcNow - _playlistCachedAtUtc).TotalSeconds < 60.0)
			{
				return _cachedPlaylistCount;
			}
		}
		int count = 0;
		try
		{
			string playlistsDir = ResolvePlaylistsDirectory();
			if (!string.IsNullOrEmpty(playlistsDir) && Directory.Exists(playlistsDir))
			{
				foreach (string file in Directory.EnumerateFiles(playlistsDir, "*.*", SearchOption.AllDirectories))
				{
					string ext = Path.GetExtension(file);
					if (string.Equals(ext, ".bplist", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase))
					{
						count++;
					}
				}
			}
		}
		catch
		{
			count = 0;
		}
		lock (CacheLock)
		{
			_cachedPlaylistCount = count;
			_playlistCachedAtUtc = DateTime.UtcNow;
		}
		return count;
	}

	private static string ResolvePlaylistsDirectory()
	{
		try
		{
			string cwdPlaylists = Path.Combine(Environment.CurrentDirectory, "Playlists");
			if (Directory.Exists(cwdPlaylists))
			{
				return cwdPlaylists;
			}
			string customDir = SongCoreBridge.CustomLevelsDirectory;
			if (!string.IsNullOrEmpty(customDir))
			{
				DirectoryInfo parent = Directory.GetParent(customDir);
				DirectoryInfo root = parent?.Parent;
				if (root != null)
				{
					string candidate = Path.Combine(root.FullName, "Playlists");
					if (Directory.Exists(candidate))
					{
						return candidate;
					}
				}
			}
		}
		catch
		{
		}
		return null;
	}

	internal static float GetEffectiveWaitSeconds(out bool isAuto, out float autoRecommended, out int customSongCount, out int playlistCount, bool forceRefresh = false)
	{
		PluginConfig cfg = PluginConfig.Instance ?? new PluginConfig();
		isAuto = cfg.AutoPostDownloadWait;
		customSongCount = GetCustomSongCount();
		playlistCount = GetPlaylistCount(forceRefresh);
		autoRecommended = ComputeRecommendedWaitSeconds(customSongCount, playlistCount);
		if (isAuto)
		{
			return autoRecommended;
		}
		return Mathf.Clamp(cfg.PostDownloadWaitSeconds, 0f, MaxManualWaitSeconds);
	}
}
