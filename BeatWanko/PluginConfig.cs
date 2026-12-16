using System;
using System.Collections.Generic;
using IPA.Config.Stores.Attributes;
using IPA.Config.Stores.Converters;

namespace BeatWanko;

public class PluginConfig
{
	public const int CurrentConfigVersion = 2;

	public static PluginConfig Instance { get; set; }

	public virtual int ConfigVersion { get; set; } = 0;

	public virtual float IntervalSeconds { get; set; } = 5f;

	public virtual float DownloadTimeoutSeconds { get; set; } = 15f;

	public virtual bool AutoPostDownloadWait { get; set; } = true;

	public virtual float PostDownloadWaitSeconds { get; set; } = 2.0f;

	public virtual bool EnableRankingSubmission { get; set; } = true;

	public virtual string LeaderboardApiUrl { get; set; } = "https://beatwanko-api.wackimu-vr.workers.dev";

	public virtual string LeaderboardWebUrl { get; set; } = "https://beatwanko.pages.dev/";

	public virtual bool ContinueOnFail { get; set; }

	public virtual int MinDifficulty { get; set; }

	public virtual int MaxDifficulty { get; set; } = 4;

	public virtual float MinStars { get; set; }

	public virtual float MaxStars { get; set; }

	public virtual float MinNps { get; set; }

	public virtual float MaxNps { get; set; }

	public virtual int MinLengthSeconds { get; set; }

	public virtual int MaxLengthSeconds { get; set; }

	public virtual FilterCriteria CurrentCustomFilter { get; set; }

	[UseConverter(typeof(ListConverter<SavedPreset>))]
	public virtual List<SavedPreset> SavedPresets { get; set; } = new List<SavedPreset>();

	public virtual void OnReload()
	{
	}

	public virtual void Changed()
	{
	}

	/// <summary>
	/// Ensures v1.1.9 or earlier config values are migrated into CurrentCustomFilter once.
	/// </summary>
	public void EnsureMigrated()
	{
		bool changed = false;
		if (ConfigVersion < CurrentConfigVersion || CurrentCustomFilter == null)
		{
			bool migrateLegacy = CurrentCustomFilter == null && ConfigVersion < CurrentConfigVersion;
			FilterCriteria filter = CurrentCustomFilter ?? new FilterCriteria();
			if (migrateLegacy)
			{
				filter.MinDifficulty = Math.Max(0, Math.Min(4, MinDifficulty));
				filter.MaxDifficulty = Math.Max(0, Math.Min(4, MaxDifficulty));
				filter.MinScoreSaberStars = Math.Max(0f, MinStars);
				filter.MaxScoreSaberStars = Math.Max(0f, MaxStars);
				filter.MinNps = Math.Max(0f, MinNps);
				filter.MaxNps = Math.Max(0f, MaxNps);
				filter.MinLengthSeconds = Math.Max(0, MinLengthSeconds);
				filter.MaxLengthSeconds = Math.Max(0, MaxLengthSeconds);
				Plugin.Log?.Info($"[BeatWanko] Migrated legacy config (v1 -> v{CurrentConfigVersion}): diff={filter.MinDifficulty}..{filter.MaxDifficulty}, stars={filter.MinScoreSaberStars:0.##}..{filter.MaxScoreSaberStars:0.##}, nps={filter.MinNps:0.##}..{filter.MaxNps:0.##}, len={filter.MinLengthSeconds}..{filter.MaxLengthSeconds}s.");
			}
			SanitizeFilter(filter);
			CurrentCustomFilter = filter;
			ConfigVersion = CurrentConfigVersion;
			changed = true;
		}
		else
		{
			SanitizeFilter(CurrentCustomFilter);
		}
		if (SavedPresets == null)
		{
			SavedPresets = new List<SavedPreset>();
			changed = true;
		}
		else
		{
			for (int i = SavedPresets.Count - 1; i >= 0; i--)
			{
				SavedPreset p = SavedPresets[i];
				if (p == null)
				{
					SavedPresets.RemoveAt(i);
					changed = true;
					continue;
				}
				if (string.IsNullOrEmpty(p.Id))
				{
					p.Id = Guid.NewGuid().ToString("N");
					changed = true;
				}
				if (p.Name == null)
				{
					p.Name = string.Empty;
					changed = true;
				}
				if (p.Filter == null)
				{
					p.Filter = new FilterCriteria();
					changed = true;
				}
				else
				{
					SanitizeFilter(p.Filter);
				}
			}
		}
		if (changed)
		{
			Changed();
		}
	}

	/// <summary>
	/// Returns the active custom filter, running migration first if needed.
	/// </summary>
	public FilterCriteria GetCustomFilter()
	{
		if (CurrentCustomFilter == null || ConfigVersion < CurrentConfigVersion)
		{
			EnsureMigrated();
		}
		return CurrentCustomFilter;
	}

	private static void SanitizeFilter(FilterCriteria filter)
	{
		if (filter == null)
		{
			return;
		}
		filter.MinDifficulty = Math.Max(0, Math.Min(4, filter.MinDifficulty));
		filter.MaxDifficulty = Math.Max(0, Math.Min(4, filter.MaxDifficulty));
		if (filter.Genres == null)
		{
			filter.Genres = new List<string>();
		}
		if (filter.MapStyles == null)
		{
			filter.MapStyles = new List<string>();
		}
		if (filter.SearchKeyword == null)
		{
			filter.SearchKeyword = string.Empty;
		}
	}
}
