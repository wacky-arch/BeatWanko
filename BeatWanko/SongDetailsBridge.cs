using System;
using System.Collections.Generic;

namespace BeatWanko;

internal static class SongDetailsBridge
{
	private static bool? _available;

	private static bool _eventWired;

	public static event Action OnDataReady
	{
		add
		{
			EnsureEventWired();
			_onDataReady += value;
		}
		remove
		{
			_onDataReady -= value;
		}
	}

	private static event Action _onDataReady;

	private static void EnsureEventWired()
	{
		if (_eventWired || !Available)
		{
			return;
		}
		_eventWired = true;
		try
		{
			SongDetailsImpl.DataReadyChanged += delegate
			{
				try
				{
					_onDataReady?.Invoke();
				}
				catch
				{
				}
			};
		}
		catch
		{
		}
	}

	public static bool Available
	{
		get
		{
			if (!_available.HasValue)
			{
				bool flag = false;
				try
				{
					flag = Type.GetType("SongDetailsCache.SongDetails, SongDetailsCache") != null;
				}
				catch
				{
					flag = false;
				}
				_available = flag;
			}
			return _available.Value;
		}
	}

	public static bool DataReady
	{
		get
		{
			if (!Available)
			{
				return false;
			}
			try
			{
				return SongDetailsImpl.DataReady;
			}
			catch
			{
				return false;
			}
		}
	}

	public static void KickInit()
	{
		if (!Available)
		{
			return;
		}
		try
		{
			SongDetailsImpl.KickInit();
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] SongDetailsCache init failed: " + ex.Message);
		}
	}

	public static List<DrawCandidate> CollectCandidates(PluginConfig config, HashSet<string> excludeHashesUpper)
	{
		return CollectCandidates(config, excludeHashesUpper, ChallengeMode.Normal, 0);
	}

	public static List<DrawCandidate> CollectCandidates(PluginConfig config, HashSet<string> excludeHashesUpper, ChallengeMode mode, int stepBand)
	{
		if (!Available || !DataReady)
		{
			return null;
		}
		try
		{
			return SongDetailsImpl.CollectCandidates(config, excludeHashesUpper, mode, stepBand);
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] SongDetailsCache scan failed: " + ex.Message);
			return null;
		}
	}

	public static List<DrawCandidate> CollectCandidates(FilterCriteria filter, HashSet<string> excludeHashesUpper, HashSet<string> ownedHashesUpper = null)
	{
		if (!Available || !DataReady)
		{
			return null;
		}
		try
		{
			return SongDetailsImpl.CollectCandidates(filter, excludeHashesUpper, ownedHashesUpper);
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] SongDetailsCache filter scan failed: " + ex.Message);
			return null;
		}
	}

	public static int CountCandidates(FilterCriteria filter, HashSet<string> ownedHashesUpper = null)
	{
		if (!Available || !DataReady)
		{
			return -1;
		}
		try
		{
			return SongDetailsImpl.CountCandidates(filter, ownedHashesUpper);
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] SongDetailsCache count failed: " + ex.Message);
			return -1;
		}
	}
}
