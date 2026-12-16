using System;
using System.Collections.Generic;
using IPA.Config.Stores.Attributes;
using IPA.Config.Stores.Converters;

namespace BeatWanko;

public enum CharacteristicFilter
{
	All = 0,
	StandardOnly = 1,
	OneSaber = 2,
	NoArrows = 3,
	Degree90 = 4,
	Degree360 = 5,
	Lightshow = 6,
	Lawless = 7
}

public enum OwnershipFilter
{
	All = 0,
	OwnedOnly = 1,
	UnownedOnly = 2
}

public enum RankedFilter
{
	All = 0,
	ScoreSaberRanked = 1,
	BeatLeaderRanked = 2,
	AnyRanked = 3,
	UnrankedOnly = 4
}

public enum ModRequirementFilter
{
	AutoDetect = 0,
	Exclude = 1,
	RequireOnly = 2
}

public enum ChromaFilter
{
	Allow = 0,
	Exclude = 1,
	RequireOnly = 2
}

public class FilterCriteria
{
	public static readonly (string Slug, string Label)[] GenreDefinitions = new (string, string)[]
	{
		("j-pop", "J-Pop"),
		("j-rock", "J-Rock"),
		("anime", "Anime"),
		("vocaloid", "Vocaloid"),
		("pop", "Pop"),
		("electronic", "Electronic"),
		("rock", "Rock"),
		("video-game-soundtrack", "Video Game"),
		("hip-hop-rap", "Hip Hop & Rap"),
		("dance", "Dance"),
		("metal", "Metal"),
		("jazz", "Jazz"),
		("classical-orchestral", "Classical"),
		("k-pop", "K-Pop"),
		("dubstep", "Dubstep"),
		("drum-and-bass", "Drum & Bass"),
		("hardcore", "Hardcore"),
		("nightcore", "Nightcore"),
		("tv-movie-soundtrack", "TV & Film"),
		("instrumental", "Instrumental")
	};

	public static readonly (string Slug, string Label)[] MapStyleDefinitions = new (string, string)[]
	{
		("balanced", "Balanced"),
		("tech", "Tech"),
		("dance-style", "Dance"),
		("speed", "Speed"),
		("accuracy", "Accuracy"),
		("fitness", "Fitness"),
		("challenge", "Challenge"),
		("poodle", "Poodle")
	};

	public virtual int MinDifficulty { get; set; } = 0;

	public virtual int MaxDifficulty { get; set; } = 4;

	public virtual float MinNps { get; set; } = 0f;

	public virtual float MaxNps { get; set; } = 0f;

	public virtual int MinLengthSeconds { get; set; } = 0;

	public virtual int MaxLengthSeconds { get; set; } = 0;

	public virtual CharacteristicFilter CharacteristicFilter { get; set; } = CharacteristicFilter.StandardOnly;

	public virtual float MinBpm { get; set; } = 0f;

	public virtual float MaxBpm { get; set; } = 0f;

	public virtual float MinNjs { get; set; } = 0f;

	public virtual float MaxNjs { get; set; } = 0f;

	public virtual OwnershipFilter OwnershipFilter { get; set; } = OwnershipFilter.All;

	public virtual RankedFilter RankedFilter { get; set; } = RankedFilter.All;

	public virtual float MinScoreSaberStars { get; set; } = 0f;

	public virtual float MaxScoreSaberStars { get; set; } = 0f;

	public virtual float MinBeatLeaderStars { get; set; } = 0f;

	public virtual float MaxBeatLeaderStars { get; set; } = 0f;

	public virtual float MinRatingPercent { get; set; } = 0f;

	public virtual float MaxRatingPercent { get; set; } = 0f;

	public virtual int MinUpvotes { get; set; } = 0;

	public virtual bool CuratedOnly { get; set; } = false;

	public virtual bool VerifiedMapperOnly { get; set; } = false;

	public virtual bool ExcludeAiMaps { get; set; } = true;

	public virtual ModRequirementFilter NoodleModFilter { get; set; } = ModRequirementFilter.AutoDetect;

	public virtual ModRequirementFilter MappingExtModFilter { get; set; } = ModRequirementFilter.AutoDetect;

	public virtual ChromaFilter ChromaModFilter { get; set; } = ChromaFilter.Allow;

	public virtual int MinUploadYear { get; set; } = 0;

	[UseConverter(typeof(ListConverter<string>))]
	public virtual List<string> Genres { get; set; } = new List<string>();

	public virtual bool EnableJapaneseTitleRescue { get; set; } = false;

	[UseConverter(typeof(ListConverter<string>))]
	public virtual List<string> MapStyles { get; set; } = new List<string>();

	public virtual string SearchKeyword { get; set; } = string.Empty;

	/// <summary>
	/// Creates an independent deep copy of this filter criteria.
	/// </summary>
	public FilterCriteria Clone()
	{
		FilterCriteria copy = new FilterCriteria();
		copy.CopyFrom(this);
		return copy;
	}

	/// <summary>
	/// Copies all filter values from another instance into this instance.
	/// </summary>
	public void CopyFrom(FilterCriteria other)
	{
		if (other == null)
		{
			Reset();
			return;
		}
		MinDifficulty = other.MinDifficulty;
		MaxDifficulty = other.MaxDifficulty;
		MinNps = other.MinNps;
		MaxNps = other.MaxNps;
		MinLengthSeconds = other.MinLengthSeconds;
		MaxLengthSeconds = other.MaxLengthSeconds;
		CharacteristicFilter = other.CharacteristicFilter;
		MinBpm = other.MinBpm;
		MaxBpm = other.MaxBpm;
		MinNjs = other.MinNjs;
		MaxNjs = other.MaxNjs;
		OwnershipFilter = other.OwnershipFilter;
		RankedFilter = other.RankedFilter;
		MinScoreSaberStars = other.MinScoreSaberStars;
		MaxScoreSaberStars = other.MaxScoreSaberStars;
		MinBeatLeaderStars = other.MinBeatLeaderStars;
		MaxBeatLeaderStars = other.MaxBeatLeaderStars;
		MinRatingPercent = other.MinRatingPercent;
		MaxRatingPercent = other.MaxRatingPercent;
		MinUpvotes = other.MinUpvotes;
		CuratedOnly = other.CuratedOnly;
		VerifiedMapperOnly = other.VerifiedMapperOnly;
		ExcludeAiMaps = other.ExcludeAiMaps;
		NoodleModFilter = other.NoodleModFilter;
		MappingExtModFilter = other.MappingExtModFilter;
		ChromaModFilter = other.ChromaModFilter;
		MinUploadYear = other.MinUploadYear;
		Genres = CopyStringList(other.Genres);
		EnableJapaneseTitleRescue = other.EnableJapaneseTitleRescue;
		MapStyles = CopyStringList(other.MapStyles);
		SearchKeyword = other.SearchKeyword ?? string.Empty;
	}

	/// <summary>
	/// Resets all filter criteria back to v1.2.0 defaults.
	/// </summary>
	public void Reset()
	{
		MinDifficulty = 0;
		MaxDifficulty = 4;
		MinNps = 0f;
		MaxNps = 0f;
		MinLengthSeconds = 0;
		MaxLengthSeconds = 0;
		CharacteristicFilter = CharacteristicFilter.StandardOnly;
		MinBpm = 0f;
		MaxBpm = 0f;
		MinNjs = 0f;
		MaxNjs = 0f;
		OwnershipFilter = OwnershipFilter.All;
		RankedFilter = RankedFilter.All;
		MinScoreSaberStars = 0f;
		MaxScoreSaberStars = 0f;
		MinBeatLeaderStars = 0f;
		MaxBeatLeaderStars = 0f;
		MinRatingPercent = 0f;
		MaxRatingPercent = 0f;
		MinUpvotes = 0;
		CuratedOnly = false;
		VerifiedMapperOnly = false;
		ExcludeAiMaps = true;
		NoodleModFilter = ModRequirementFilter.AutoDetect;
		MappingExtModFilter = ModRequirementFilter.AutoDetect;
		ChromaModFilter = ChromaFilter.Allow;
		MinUploadYear = 0;
		Genres = new List<string>();
		EnableJapaneseTitleRescue = false;
		MapStyles = new List<string>();
		SearchKeyword = string.Empty;
	}

	private static List<string> CopyStringList(List<string> source)
	{
		List<string> list = new List<string>();
		if (source == null)
		{
			return list;
		}
		foreach (string item in source)
		{
			if (!string.IsNullOrWhiteSpace(item))
			{
				list.Add(item.Trim());
			}
		}
		return list;
	}
}
