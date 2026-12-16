using System;
using System.Collections.Generic;

namespace BeatWanko;

internal sealed class OfficialPresetDefinition
{
	public string Id { get; }

	public string Name { get; }

	public string Description { get; }

	public FilterCriteria TemplateFilter { get; }

	public OfficialPresetDefinition(string id, string name, string description, FilterCriteria templateFilter)
	{
		Id = id;
		Name = name;
		Description = description;
		TemplateFilter = templateFilter;
	}

	/// <summary>
	/// Returns a fresh clone of this preset's filter criteria.
	/// </summary>
	public FilterCriteria CreateFilter()
	{
		return TemplateFilter.Clone();
	}
}

internal static class OfficialPresets
{
	private static readonly string[] JpopGenreSlugs = new string[] { "j-pop", "j-rock", "anime", "vocaloid" };

	public static readonly IReadOnlyList<OfficialPresetDefinition> All = new OfficialPresetDefinition[]
	{
		new OfficialPresetDefinition(
			"jpop_beginner",
			"JPOP 初級",
			"JPOP・アニソン・ボカロ／Easy〜Hard／NPS 1.5〜3.2／評価80%以上・Upvote 10+／Curated・Verified・2022年以降",
			CreatePresetFilter(isJpop: true, minDiff: 0, maxDiff: 2, minNps: 1.5f, maxNps: 3.2f, minRating: 80f, minUpvotes: 10, curatedOnly: true, verifiedMapperOnly: true, minUploadYear: 2022)),
		new OfficialPresetDefinition(
			"jpop_intermediate",
			"JPOP 中級",
			"JPOP・アニソン・ボカロ／Normal〜Expert／NPS 3.2〜5.2／評価80%以上・Upvote 10+",
			CreatePresetFilter(isJpop: true, minDiff: 1, maxDiff: 3, minNps: 3.2f, maxNps: 5.2f, minRating: 80f, minUpvotes: 10)),
		new OfficialPresetDefinition(
			"jpop_advanced",
			"JPOP 上級",
			"JPOP・アニソン・ボカロ／Hard〜Expert+／NPS 5.2〜8.5／評価80%以上・Upvote 10+",
			CreatePresetFilter(isJpop: true, minDiff: 2, maxDiff: 4, minNps: 5.2f, maxNps: 8.5f, minRating: 80f, minUpvotes: 10)),
		new OfficialPresetDefinition(
			"world_beginner",
			"全世界 初級",
			"全ジャンル／Easy〜Hard／NPS 1.5〜3.2／評価85%以上・Upvote 20+／Curated・Verified・2022年以降",
			CreatePresetFilter(isJpop: false, minDiff: 0, maxDiff: 2, minNps: 1.5f, maxNps: 3.2f, minRating: 85f, minUpvotes: 20, curatedOnly: true, verifiedMapperOnly: true, minUploadYear: 2022)),
		new OfficialPresetDefinition(
			"world_intermediate",
			"全世界 中級",
			"全ジャンル／Normal〜Expert／NPS 3.2〜5.2／評価85%以上・Upvote 20+",
			CreatePresetFilter(isJpop: false, minDiff: 1, maxDiff: 3, minNps: 3.2f, maxNps: 5.2f, minRating: 85f, minUpvotes: 20)),
		new OfficialPresetDefinition(
			"world_advanced",
			"全世界 上級",
			"全ジャンル／Hard〜Expert+／NPS 5.2〜8.5／評価85%以上・Upvote 20+",
			CreatePresetFilter(isJpop: false, minDiff: 2, maxDiff: 4, minNps: 5.2f, maxNps: 8.5f, minRating: 85f, minUpvotes: 20))
	};

	/// <summary>
	/// Finds an official preset definition by its ID.
	/// </summary>
	public static OfficialPresetDefinition FindById(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return null;
		}
		for (int i = 0; i < All.Count; i++)
		{
			if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase))
			{
				return All[i];
			}
		}
		return null;
	}

	private static FilterCriteria CreatePresetFilter(
		bool isJpop,
		int minDiff,
		int maxDiff,
		float minNps,
		float maxNps,
		float minRating,
		int minUpvotes,
		bool curatedOnly = false,
		bool verifiedMapperOnly = false,
		int minUploadYear = 0)
	{
		return new FilterCriteria
		{
			MinDifficulty = minDiff,
			MaxDifficulty = maxDiff,
			MinNps = minNps,
			MaxNps = maxNps,
			MinLengthSeconds = 60,
			MaxLengthSeconds = 360,
			CharacteristicFilter = CharacteristicFilter.StandardOnly,
			OwnershipFilter = OwnershipFilter.All,
			RankedFilter = RankedFilter.All,
			MinRatingPercent = minRating,
			MinUpvotes = minUpvotes,
			CuratedOnly = curatedOnly,
			VerifiedMapperOnly = verifiedMapperOnly,
			ExcludeAiMaps = true,
			NoodleModFilter = ModRequirementFilter.AutoDetect,
			MappingExtModFilter = ModRequirementFilter.AutoDetect,
			ChromaModFilter = ChromaFilter.Allow,
			MinUploadYear = minUploadYear,
			Genres = isJpop ? new List<string>(JpopGenreSlugs) : new List<string>(),
			EnableJapaneseTitleRescue = isJpop,
			MapStyles = new List<string>(),
			SearchKeyword = string.Empty
		};
	}
}
