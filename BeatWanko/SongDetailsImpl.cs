using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using SongDetailsCache;
using SongDetailsCache.Structs;

namespace BeatWanko;

internal static class SongDetailsImpl
{
	private struct MatchingDifficulty
	{
		public int Rank;

		public string CharacteristicName;

		public float Stars;
	}

	private sealed class CompiledFilter
	{
		public int MinDifficulty;
		public int MaxDifficulty;
		public float MinNps;
		public float MaxNps;
		public int MinLengthSeconds;
		public int MaxLengthSeconds;
		public CharacteristicFilter CharacteristicFilter;
		public float MinBpm;
		public float MaxBpm;
		public float MinNjs;
		public float MaxNjs;
		public OwnershipFilter OwnershipFilter;
		public HashSet<string> OwnedHashesUpper;
		public RankedFilter RankedFilter;
		public float MinSsStars;
		public float MaxSsStars;
		public float MinBlStars;
		public float MaxBlStars;
		public BlRankedCatalogSnapshot BlCatalog;
		public bool NeedsBlCatalogHash;
		public float MinRatingPercent;
		public float MaxRatingPercent;
		public int MinUpvotes;
		public bool CuratedOnly;
		public bool VerifiedMapperOnly;
		public bool ExcludeAiMaps;
		public ModRequirementFilter NoodleFilter;
		public ModRequirementFilter MappingExtFilter;
		public ChromaFilter ChromaFilter;
		public bool HasNoodleCapability;
		public bool HasMappingExtCapability;
		public uint MinUploadUnix;
		public ulong AiTagMask;
		public bool FallbackCheckAiTag;
		public bool HasGenreFilter;
		public ulong GenreTagMask;
		public List<string> FallbackGenreSlugs;
		public bool EnableJapaneseTitleRescue;
		public bool HasStyleFilter;
		public ulong StyleTagMask;
		public List<string> FallbackStyleSlugs;
		public string SearchKeyword;
	}

	private static readonly Random Rng = new Random();

	private static readonly PropertyInfo TagsProperty = typeof(SongDetails).GetProperty("tags", BindingFlags.Instance | BindingFlags.Public);

	public static Task<SongDetails> InitTask;

	public static event Action DataReadyChanged;

	public static bool DataReady
	{
		get
		{
			Task<SongDetails> initTask = InitTask;
			if (initTask != null && initTask.IsCompleted && !initTask.IsFaulted)
			{
				return !initTask.IsCanceled;
			}
			return false;
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void KickInit()
	{
		InitTask = SongDetails.Init();
		InitTask.ContinueWith(delegate(Task<SongDetails> t)
		{
			if (t.IsFaulted)
			{
				Plugin.Log?.Warn("[BeatWanko] SongDetailsCache init failed: " + t.Exception?.GetBaseException().Message);
			}
			else if (!t.IsCanceled)
			{
				Plugin.Log?.Info("[BeatWanko] SongDetailsCache data is ready.");
				MainThread.Post(delegate
				{
					try
					{
						DataReadyChanged?.Invoke();
					}
					catch
					{
					}
				});
			}
		});
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	public static List<DrawCandidate> CollectCandidates(PluginConfig config, HashSet<string> excludeHashesUpper)
	{
		return CollectCandidates(config, excludeHashesUpper, ChallengeMode.Normal, 0);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	public static List<DrawCandidate> CollectCandidates(PluginConfig config, HashSet<string> excludeHashesUpper, ChallengeMode mode, int stepBand)
	{
		if (!mode.IsRanked())
		{
			FilterCriteria filter = config?.GetCustomFilter() ?? new FilterCriteria();
			return CollectCandidates(filter, excludeHashesUpper);
		}
		List<DrawCandidate> list = new List<DrawCandidate>();
		SongDetails songDetails = InitTask?.Result;
		if (songDetails == null)
		{
			return list;
		}
		if (mode == ChallengeMode.StepUpBL)
		{
			return CollectStepUpBLCandidatesFromCatalog(songDetails, excludeHashesUpper, stepBand);
		}
		bool strictDifficulty = mode == ChallengeMode.Endurance;
		List<MatchingDifficulty> matching = new List<MatchingDifficulty>();
		foreach (Song song in songDetails.songs)
		{
			try
			{
				string hashUpper = song.hash?.ToUpperInvariant();
				if (string.IsNullOrEmpty(hashUpper) || (excludeHashesUpper != null && excludeHashesUpper.Contains(hashUpper)))
				{
					continue;
				}
				uint songDurationSeconds = song.songDurationSeconds;
				matching.Clear();
				foreach (SongDifficulty difficulty in song.difficulties)
				{
					if (RankedDifficultyMatches(difficulty, songDurationSeconds, mode, stepBand))
					{
						string charName = CharacteristicSerializedName(difficulty.characteristic);
						if (charName != null)
						{
							matching.Add(new MatchingDifficulty
							{
								Rank = (int)difficulty.difficulty,
								CharacteristicName = charName,
								Stars = difficulty.stars
							});
						}
					}
				}
				if (matching.Count != 0)
				{
					MatchingDifficulty picked = matching[Rng.Next(matching.Count)];
					string songAuthor = song.songAuthorName;
					string displayName = (string.IsNullOrWhiteSpace(songAuthor) ? (song.songName ?? string.Empty) : (song.songName + " / " + songAuthor));
					string mapperName = (!string.IsNullOrWhiteSpace(song.levelAuthorName) ? song.levelAuthorName.Trim() : (song.uploaderName ?? string.Empty).Trim());
					list.Add(new DrawCandidate
					{
						HashUpper = hashUpper,
						LevelId = "custom_level_" + hashUpper,
						DisplayName = displayName,
						MapperName = mapperName,
						DifficultyRank = picked.Rank,
						CharacteristicName = picked.CharacteristicName,
						Stars = picked.Stars,
						StepBand = 0,
						StrictDifficulty = strictDifficulty
					});
				}
			}
			catch
			{
			}
		}
		return list;
	}

	private static List<DrawCandidate> CollectStepUpBLCandidatesFromCatalog(SongDetails songDetails, HashSet<string> excludeHashesUpper, int stepBand)
	{
		List<DrawCandidate> list = new List<DrawCandidate>();
		if (stepBand < 1 || stepBand > ChallengeModeExtensions.StepUpBLMaxStep)
		{
			return list;
		}
		BlRankedCatalogSnapshot catalog = BlRankedCatalog.Current;
		if (catalog == null || catalog.DifficultyCount <= 0)
		{
			Plugin.Log?.Warn("[BeatWanko] StepUpBL draw blocked: BL Ranked catalog is not loaded (no SDC fallback).");
			return list;
		}
		MapMods excludedMods = MapMods.NoodleExtensions | MapMods.MappingExtensions;
		List<MatchingDifficulty> matching = new List<MatchingDifficulty>();
		foreach (KeyValuePair<string, List<BlRankedEntry>> kv in catalog.ByHash)
		{
			try
			{
				string hashUpper = kv.Key;
				if (string.IsNullOrEmpty(hashUpper) || (excludeHashesUpper != null && excludeHashesUpper.Contains(hashUpper)))
				{
					continue;
				}
				List<BlRankedEntry> entries = kv.Value;
				if (entries == null || entries.Count == 0)
				{
					continue;
				}
				bool hasSdcSong = false;
				Song sdcSong = default(Song);
				if (songDetails != null)
				{
					hasSdcSong = songDetails.songs.FindByHash(hashUpper, out sdcSong);
				}
				matching.Clear();
				for (int i = 0; i < entries.Count; i++)
				{
					BlRankedEntry entry = entries[i];
					if (entry == null || !string.Equals(entry.CharacteristicName, "Standard", StringComparison.Ordinal))
					{
						continue;
					}
					if (!BlRankedCatalog.StepUpBLBandMatches(entry.Stars, stepBand))
					{
						continue;
					}
					if (hasSdcSong)
					{
						bool excludedBySdc = false;
						foreach (SongDifficulty diff in sdcSong.difficulties)
						{
							if (diff.characteristic == MapCharacteristic.Standard && (int)diff.difficulty == entry.DifficultyRank)
							{
								if ((diff.mods & excludedMods) != 0 || diff.notes == 0)
								{
									excludedBySdc = true;
								}
								break;
							}
						}
						if (excludedBySdc)
						{
							continue;
						}
					}
					matching.Add(new MatchingDifficulty
					{
						Rank = entry.DifficultyRank,
						CharacteristicName = entry.CharacteristicName,
						Stars = entry.Stars
					});
				}
				if (matching.Count == 0)
				{
					continue;
				}
				MatchingDifficulty picked = matching[Rng.Next(matching.Count)];
				string displayName;
				string mapperName;
				if (hasSdcSong)
				{
					string songAuthor = sdcSong.songAuthorName;
					displayName = (string.IsNullOrWhiteSpace(songAuthor) ? (sdcSong.songName ?? string.Empty) : (sdcSong.songName + " / " + songAuthor));
					mapperName = (!string.IsNullOrWhiteSpace(sdcSong.levelAuthorName) ? sdcSong.levelAuthorName.Trim() : (sdcSong.uploaderName ?? string.Empty).Trim());
				}
				else
				{
					displayName = hashUpper.Substring(0, 8);
					mapperName = string.Empty;
				}
				list.Add(new DrawCandidate
				{
					HashUpper = hashUpper,
					LevelId = "custom_level_" + hashUpper,
					DisplayName = displayName,
					MapperName = mapperName,
					DifficultyRank = picked.Rank,
					CharacteristicName = picked.CharacteristicName,
					Stars = picked.Stars,
					StepBand = stepBand,
					StrictDifficulty = true
				});
			}
			catch
			{
			}
		}
		return list;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	public static List<DrawCandidate> CollectCandidates(FilterCriteria filter, HashSet<string> excludeHashesUpper, HashSet<string> ownedHashesUpper = null)
	{
		List<DrawCandidate> list = new List<DrawCandidate>();
		FilterCriteria effectiveFilter = filter ?? new FilterCriteria();
		if (BlRankedCatalog.FilterRequiresBlCatalog(effectiveFilter) && !BlRankedCatalog.IsLoaded)
		{
			Plugin.Log?.Warn("[BeatWanko] Custom filter draw blocked: BL Ranked catalog is not loaded (no SDC fallback).");
			return list;
		}
		SongDetails songDetails = InitTask?.Result;
		if (songDetails == null)
		{
			return list;
		}
		bool hasNoodle = SongCoreBridge.HasNoodleExtensions();
		bool hasMe = SongCoreBridge.HasMappingExtensions();
		CompiledFilter compiled = CompileFilter(songDetails, effectiveFilter, ownedHashesUpper, hasNoodle, hasMe);
		List<MatchingDifficulty> matching = new List<MatchingDifficulty>();
		foreach (Song song in songDetails.songs)
		{
			try
			{
				string hashUpper = song.hash?.ToUpperInvariant();
				if (string.IsNullOrEmpty(hashUpper) || (excludeHashesUpper != null && excludeHashesUpper.Contains(hashUpper)))
				{
					continue;
				}
				if (!SongMatchesFilter(in song, hashUpper, compiled))
				{
					continue;
				}
				uint songDurationSeconds = song.songDurationSeconds;
				matching.Clear();
				foreach (SongDifficulty difficulty in song.difficulties)
				{
					if (DifficultyMatchesFilter(in difficulty, in song, hashUpper, songDurationSeconds, compiled))
					{
						string charName = CharacteristicSerializedName(difficulty.characteristic);
						if (charName != null)
						{
							float blStars = 0f;
							bool isBlRanked = compiled.BlCatalog != null && compiled.BlCatalog.TryGetStars(hashUpper, charName, (int)difficulty.difficulty, out blStars);
							float stars = (difficulty.stars > 0f && (song.rankedStates & RankedStates.ScoresaberRanked) != 0)
								? difficulty.stars
								: (isBlRanked ? blStars : 0f);
							matching.Add(new MatchingDifficulty
							{
								Rank = (int)difficulty.difficulty,
								CharacteristicName = charName,
								Stars = stars
							});
						}
					}
				}
				if (matching.Count != 0)
				{
					MatchingDifficulty picked = matching[Rng.Next(matching.Count)];
					string songAuthor = song.songAuthorName;
					string displayName = (string.IsNullOrWhiteSpace(songAuthor) ? (song.songName ?? string.Empty) : (song.songName + " / " + songAuthor));
					string mapperName = (!string.IsNullOrWhiteSpace(song.levelAuthorName) ? song.levelAuthorName.Trim() : (song.uploaderName ?? string.Empty).Trim());
					list.Add(new DrawCandidate
					{
						HashUpper = hashUpper,
						LevelId = "custom_level_" + hashUpper,
						DisplayName = displayName,
						MapperName = mapperName,
						DifficultyRank = picked.Rank,
						CharacteristicName = picked.CharacteristicName,
						Stars = picked.Stars,
						StepBand = 0,
						StrictDifficulty = true
					});
				}
			}
			catch
			{
			}
		}
		return list;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	public static int CountCandidates(FilterCriteria filter, HashSet<string> ownedHashesUpper = null)
	{
		FilterCriteria effectiveFilter = filter ?? new FilterCriteria();
		if (BlRankedCatalog.FilterRequiresBlCatalog(effectiveFilter) && !BlRankedCatalog.IsLoaded)
		{
			return -2;
		}
		SongDetails songDetails = InitTask?.Result;
		if (songDetails == null)
		{
			return -1;
		}
		bool hasNoodle = SongCoreBridge.HasNoodleExtensions();
		bool hasMe = SongCoreBridge.HasMappingExtensions();
		CompiledFilter compiled = CompileFilter(songDetails, effectiveFilter, ownedHashesUpper, hasNoodle, hasMe);
		return CountCandidatesInternal(songDetails.songs, compiled);
	}

	internal static int CountCandidatesForSongs(IEnumerable<Song> songs, IReadOnlyDictionary<string, ulong> tagMap, FilterCriteria filter, HashSet<string> ownedHashesUpper, bool hasNoodle, bool hasMappingExt)
	{
		CompiledFilter compiled = CompileFilter(tagMap, filter ?? new FilterCriteria(), ownedHashesUpper, hasNoodle, hasMappingExt);
		return CountCandidatesInternal(songs, compiled);
	}

	private static int CountCandidatesInternal(IEnumerable<Song> songs, CompiledFilter compiled)
	{
		if (songs == null)
		{
			return 0;
		}
		int count = 0;
		bool needHash = compiled.OwnershipFilter != OwnershipFilter.All || compiled.NeedsBlCatalogHash;
		foreach (Song song in songs)
		{
			try
			{
				string hashUpper = needHash ? song.hash?.ToUpperInvariant() : null;
				if (!SongMatchesFilter(in song, hashUpper, compiled))
				{
					continue;
				}
				uint songDurationSeconds = song.songDurationSeconds;
				foreach (SongDifficulty difficulty in song.difficulties)
				{
					if (DifficultyMatchesFilter(in difficulty, in song, hashUpper, songDurationSeconds, compiled) && CharacteristicSerializedName(difficulty.characteristic) != null)
					{
						count++;
						break;
					}
				}
			}
			catch
			{
			}
		}
		return count;
	}

	private static CompiledFilter CompileFilter(SongDetails songDetails, FilterCriteria filter, HashSet<string> ownedHashesUpper, bool hasNoodle, bool hasMe)
	{
		IReadOnlyDictionary<string, ulong> tagMap = null;
		try
		{
			tagMap = TagsProperty?.GetValue(songDetails) as IReadOnlyDictionary<string, ulong>;
		}
		catch
		{
		}
		return CompileFilter(tagMap, filter, ownedHashesUpper, hasNoodle, hasMe);
	}

	private static CompiledFilter CompileFilter(IReadOnlyDictionary<string, ulong> tagMap, FilterCriteria filter, HashSet<string> ownedHashesUpper, bool hasNoodle, bool hasMe)
	{
		int d1 = Math.Max(0, Math.Min(4, filter.MinDifficulty));
		int d2 = Math.Max(0, Math.Min(4, filter.MaxDifficulty));
		NormalizePositiveRange(filter.MinNps, filter.MaxNps, out float minNps, out float maxNps);
		NormalizePositiveRange(filter.MinLengthSeconds, filter.MaxLengthSeconds, out int minLen, out int maxLen);
		NormalizePositiveRange(filter.MinBpm, filter.MaxBpm, out float minBpm, out float maxBpm);
		NormalizePositiveRange(filter.MinNjs, filter.MaxNjs, out float minNjs, out float maxNjs);
		NormalizePositiveRange(filter.MinScoreSaberStars, filter.MaxScoreSaberStars, out float minSsStars, out float maxSsStars);
		NormalizePositiveRange(filter.MinBeatLeaderStars, filter.MaxBeatLeaderStars, out float minBlStars, out float maxBlStars);
		float rMin = Math.Max(0f, Math.Min(100f, filter.MinRatingPercent));
		float rMax = Math.Max(0f, Math.Min(100f, filter.MaxRatingPercent));
		NormalizePositiveRange(rMin, rMax, out float minRating, out float maxRating);

		HashSet<string> effectiveOwned = ownedHashesUpper;
		if (filter.OwnershipFilter != OwnershipFilter.All && effectiveOwned == null)
		{
			effectiveOwned = SongCoreBridge.GetOwnedLevelHashesUpper();
		}

		uint minUploadUnix = 0u;
		if (filter.MinUploadYear > 0)
		{
			int clampedYear = Math.Max(1970, Math.Min(9999, filter.MinUploadYear));
			long unix = new DateTimeOffset(clampedYear, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
			minUploadUnix = (uint)Math.Max(0L, unix);
		}

		ulong aiMask = 0UL;
		bool fallbackAi = false;
		if (filter.ExcludeAiMaps)
		{
			if (tagMap != null)
			{
				if (tagMap.TryGetValue("ai", out ulong aiBit))
				{
					aiMask |= aiBit;
				}
				if (tagMap.TryGetValue("automapper", out ulong autoBit))
				{
					aiMask |= autoBit;
				}
			}
			else
			{
				fallbackAi = true;
			}
		}

		ResolveTagMask(tagMap, filter.Genres, out ulong genreMask, out List<string> fallbackGenres);
		ResolveTagMask(tagMap, filter.MapStyles, out ulong styleMask, out List<string> fallbackStyles);

		return new CompiledFilter
		{
			MinDifficulty = Math.Min(d1, d2),
			MaxDifficulty = Math.Max(d1, d2),
			MinNps = minNps,
			MaxNps = maxNps,
			MinLengthSeconds = minLen,
			MaxLengthSeconds = maxLen,
			CharacteristicFilter = filter.CharacteristicFilter,
			MinBpm = minBpm,
			MaxBpm = maxBpm,
			MinNjs = minNjs,
			MaxNjs = maxNjs,
			OwnershipFilter = filter.OwnershipFilter,
			OwnedHashesUpper = effectiveOwned,
			RankedFilter = filter.RankedFilter,
			MinSsStars = minSsStars,
			MaxSsStars = maxSsStars,
			MinBlStars = minBlStars,
			MaxBlStars = maxBlStars,
			BlCatalog = BlRankedCatalog.Current,
			NeedsBlCatalogHash = (filter.RankedFilter == RankedFilter.BeatLeaderRanked || filter.RankedFilter == RankedFilter.AnyRanked || filter.RankedFilter == RankedFilter.UnrankedOnly || minBlStars > 0f || maxBlStars > 0f),
			MinRatingPercent = minRating,
			MaxRatingPercent = maxRating,
			MinUpvotes = Math.Max(0, filter.MinUpvotes),
			CuratedOnly = filter.CuratedOnly,
			VerifiedMapperOnly = filter.VerifiedMapperOnly,
			ExcludeAiMaps = filter.ExcludeAiMaps,
			NoodleFilter = filter.NoodleModFilter,
			MappingExtFilter = filter.MappingExtModFilter,
			ChromaFilter = filter.ChromaModFilter,
			HasNoodleCapability = hasNoodle,
			HasMappingExtCapability = hasMe,
			MinUploadUnix = minUploadUnix,
			AiTagMask = aiMask,
			FallbackCheckAiTag = fallbackAi,
			HasGenreFilter = (filter.Genres != null && filter.Genres.Count > 0),
			GenreTagMask = genreMask,
			FallbackGenreSlugs = fallbackGenres,
			EnableJapaneseTitleRescue = filter.EnableJapaneseTitleRescue,
			HasStyleFilter = (filter.MapStyles != null && filter.MapStyles.Count > 0),
			StyleTagMask = styleMask,
			FallbackStyleSlugs = fallbackStyles,
			SearchKeyword = (filter.SearchKeyword ?? string.Empty).Trim()
		};
	}

	private static void ResolveTagMask(IReadOnlyDictionary<string, ulong> tagMap, List<string> slugs, out ulong mask, out List<string> fallbackSlugs)
	{
		mask = 0UL;
		fallbackSlugs = null;
		if (slugs == null || slugs.Count == 0)
		{
			return;
		}
		for (int i = 0; i < slugs.Count; i++)
		{
			string slug = slugs[i]?.Trim();
			if (string.IsNullOrEmpty(slug))
			{
				continue;
			}
			if (tagMap != null && tagMap.TryGetValue(slug, out ulong bit))
			{
				mask |= bit;
			}
			else if (tagMap == null)
			{
				if (fallbackSlugs == null)
				{
					fallbackSlugs = new List<string>();
				}
				fallbackSlugs.Add(slug);
			}
		}
	}

	private static bool SongMatchesFilter(in Song song, string hashUpper, CompiledFilter f)
	{
		if (f.OwnershipFilter != OwnershipFilter.All)
		{
			if (string.IsNullOrEmpty(hashUpper))
			{
				return false;
			}
			bool owned = f.OwnedHashesUpper != null && f.OwnedHashesUpper.Contains(hashUpper);
			if (f.OwnershipFilter == OwnershipFilter.OwnedOnly && !owned)
			{
				return false;
			}
			if (f.OwnershipFilter == OwnershipFilter.UnownedOnly && owned)
			{
				return false;
			}
		}

		uint duration = song.songDurationSeconds;
		if ((f.MinLengthSeconds > 0 && duration < (uint)f.MinLengthSeconds) || (f.MaxLengthSeconds > 0 && duration > (uint)f.MaxLengthSeconds))
		{
			return false;
		}

		if (f.MinBpm > 0f && song.bpm < f.MinBpm)
		{
			return false;
		}
		if (f.MaxBpm > 0f && song.bpm > f.MaxBpm)
		{
			return false;
		}

		if (f.MinRatingPercent > 0f || f.MaxRatingPercent > 0f)
		{
			float ratingPct = song.rating * 100f;
			if (f.MinRatingPercent > 0f && ratingPct < f.MinRatingPercent)
			{
				return false;
			}
			if (f.MaxRatingPercent > 0f && ratingPct > f.MaxRatingPercent)
			{
				return false;
			}
		}

		if (f.MinUpvotes > 0 && song.upvotes < (uint)f.MinUpvotes)
		{
			return false;
		}

		if (f.CuratedOnly && (song.uploadFlags & UploadFlags.Curated) == 0)
		{
			return false;
		}
		if (f.VerifiedMapperOnly && (song.uploadFlags & UploadFlags.VerifiedUploader) == 0)
		{
			return false;
		}

		if (f.ExcludeAiMaps)
		{
			if (f.AiTagMask != 0UL && (song.tags & f.AiTagMask) != 0UL)
			{
				return false;
			}
			if (f.FallbackCheckAiTag && (song.HasTag("ai") || song.HasTag("automapper")))
			{
				return false;
			}
		}

		if (f.MinUploadUnix > 0u && song.uploadTimeUnix < f.MinUploadUnix)
		{
			return false;
		}

		switch (f.RankedFilter)
		{
		case RankedFilter.ScoreSaberRanked:
			if ((song.rankedStates & RankedStates.ScoresaberRanked) == 0)
			{
				return false;
			}
			break;
		case RankedFilter.BeatLeaderRanked:
			if (f.BlCatalog == null || !f.BlCatalog.HasSong(hashUpper))
			{
				return false;
			}
			break;
		case RankedFilter.AnyRanked:
			if ((song.rankedStates & RankedStates.ScoresaberRanked) == 0 && (f.BlCatalog == null || !f.BlCatalog.HasSong(hashUpper)))
			{
				return false;
			}
			break;
		case RankedFilter.UnrankedOnly:
			if ((song.rankedStates & RankedStates.ScoresaberRanked) != 0)
			{
				return false;
			}
			if (f.BlCatalog != null ? f.BlCatalog.HasSong(hashUpper) : (song.rankedStates & RankedStates.BeatleaderRanked) != 0)
			{
				return false;
			}
			break;
		}

		if ((f.MinSsStars > 0f || f.MaxSsStars > 0f) && (song.rankedStates & RankedStates.ScoresaberRanked) == 0)
		{
			return false;
		}
		if ((f.MinBlStars > 0f || f.MaxBlStars > 0f) && (f.BlCatalog == null || !f.BlCatalog.HasSong(hashUpper)))
		{
			return false;
		}

		if (f.HasGenreFilter)
		{
			bool genreMatch = (f.GenreTagMask != 0UL && (song.tags & f.GenreTagMask) != 0UL);
			if (!genreMatch && f.FallbackGenreSlugs != null)
			{
				for (int i = 0; i < f.FallbackGenreSlugs.Count; i++)
				{
					if (song.HasTag(f.FallbackGenreSlugs[i]))
					{
						genreMatch = true;
						break;
					}
				}
			}
			if (!genreMatch && !(f.EnableJapaneseTitleRescue && ContainsJapaneseKana(song.songName, song.songAuthorName)))
			{
				return false;
			}
		}

		if (f.HasStyleFilter)
		{
			bool styleMatch = (f.StyleTagMask != 0UL && (song.tags & f.StyleTagMask) != 0UL);
			if (!styleMatch && f.FallbackStyleSlugs != null)
			{
				for (int i = 0; i < f.FallbackStyleSlugs.Count; i++)
				{
					if (song.HasTag(f.FallbackStyleSlugs[i]))
					{
						styleMatch = true;
						break;
					}
				}
			}
			if (!styleMatch)
			{
				return false;
			}
		}

		if (f.SearchKeyword.Length > 0)
		{
			string kw = f.SearchKeyword;
			bool kwMatch = ContainsIgnoreCase(song.songName, kw)
				|| ContainsIgnoreCase(song.songAuthorName, kw)
				|| ContainsIgnoreCase(song.levelAuthorName, kw)
				|| ContainsIgnoreCase(song.uploaderName, kw);
			if (!kwMatch)
			{
				return false;
			}
		}

		return true;
	}

	private static bool DifficultyMatchesFilter(in SongDifficulty diff, in Song song, string hashUpper, uint durationSeconds, CompiledFilter f)
	{
		if (diff.notes == 0)
		{
			return false;
		}

		if (!CharacteristicMatches(diff.characteristic, f.CharacteristicFilter))
		{
			return false;
		}

		int difficulty = (int)diff.difficulty;
		if (difficulty < f.MinDifficulty || difficulty > f.MaxDifficulty)
		{
			return false;
		}

		bool hasNoodleMod = (diff.mods & MapMods.NoodleExtensions) != 0;
		switch (f.NoodleFilter)
		{
		case ModRequirementFilter.AutoDetect:
			if (!f.HasNoodleCapability && hasNoodleMod)
			{
				return false;
			}
			break;
		case ModRequirementFilter.Exclude:
			if (hasNoodleMod)
			{
				return false;
			}
			break;
		case ModRequirementFilter.RequireOnly:
			if (!hasNoodleMod)
			{
				return false;
			}
			break;
		}

		bool hasMeMod = (diff.mods & MapMods.MappingExtensions) != 0;
		switch (f.MappingExtFilter)
		{
		case ModRequirementFilter.AutoDetect:
			if (!f.HasMappingExtCapability && hasMeMod)
			{
				return false;
			}
			break;
		case ModRequirementFilter.Exclude:
			if (hasMeMod)
			{
				return false;
			}
			break;
		case ModRequirementFilter.RequireOnly:
			if (!hasMeMod)
			{
				return false;
			}
			break;
		}

		bool hasChromaMod = (diff.mods & MapMods.Chroma) != 0;
		switch (f.ChromaFilter)
		{
		case ChromaFilter.Exclude:
			if (hasChromaMod)
			{
				return false;
			}
			break;
		case ChromaFilter.RequireOnly:
			if (!hasChromaMod)
			{
				return false;
			}
			break;
		}

		if (f.MinNps > 0f || f.MaxNps > 0f)
		{
			if (durationSeconds == 0)
			{
				return false;
			}
			float nps = (float)diff.notes / (float)durationSeconds;
			if (f.MinNps > 0f && nps < f.MinNps)
			{
				return false;
			}
			if (f.MaxNps > 0f && nps > f.MaxNps)
			{
				return false;
			}
		}

		if (f.MinNjs > 0f && diff.njs < f.MinNjs)
		{
			return false;
		}
		if (f.MaxNjs > 0f && diff.njs > f.MaxNjs)
		{
			return false;
		}

		string blCharName = CharacteristicSerializedName(diff.characteristic);
		float blStars = 0f;
		bool isBlRanked = f.BlCatalog != null && blCharName != null && f.BlCatalog.TryGetStars(hashUpper, blCharName, (int)diff.difficulty, out blStars);
		switch (f.RankedFilter)
		{
		case RankedFilter.ScoreSaberRanked:
			if (diff.stars <= 0f)
			{
				return false;
			}
			break;
		case RankedFilter.BeatLeaderRanked:
			if (!isBlRanked)
			{
				return false;
			}
			break;
		case RankedFilter.AnyRanked:
			if (((song.rankedStates & RankedStates.ScoresaberRanked) == 0 || diff.stars <= 0f) && !isBlRanked)
			{
				return false;
			}
			break;
		case RankedFilter.UnrankedOnly:
			if ((song.rankedStates & RankedStates.ScoresaberRanked) != 0)
			{
				return false;
			}
			if (f.BlCatalog != null ? isBlRanked : (song.rankedStates & RankedStates.BeatleaderRanked) != 0)
			{
				return false;
			}
			break;
		}

		if (f.MinSsStars > 0f || f.MaxSsStars > 0f)
		{
			if ((song.rankedStates & RankedStates.ScoresaberRanked) == 0 || diff.stars <= 0f)
			{
				return false;
			}
			if (f.MinSsStars > 0f && diff.stars < f.MinSsStars)
			{
				return false;
			}
			if (f.MaxSsStars > 0f && diff.stars > f.MaxSsStars)
			{
				return false;
			}
		}

		if (f.MinBlStars > 0f || f.MaxBlStars > 0f)
		{
			if (!isBlRanked)
			{
				return false;
			}
			if (f.MinBlStars > 0f && blStars < f.MinBlStars)
			{
				return false;
			}
			if (f.MaxBlStars > 0f && blStars > f.MaxBlStars)
			{
				return false;
			}
		}

		return true;
	}

	private static bool CharacteristicMatches(MapCharacteristic characteristic, CharacteristicFilter filter)
	{
		return filter switch
		{
			CharacteristicFilter.StandardOnly => characteristic == MapCharacteristic.Standard,
			CharacteristicFilter.OneSaber => characteristic == MapCharacteristic.OneSaber,
			CharacteristicFilter.NoArrows => characteristic == MapCharacteristic.NoArrows,
			CharacteristicFilter.Degree90 => characteristic == MapCharacteristic.NinetyDegree,
			CharacteristicFilter.Degree360 => characteristic == MapCharacteristic.ThreeSixtyDegree,
			CharacteristicFilter.Lightshow => characteristic == MapCharacteristic.Lightshow,
			CharacteristicFilter.Lawless => characteristic == MapCharacteristic.Lawless,
			_ => true,
		};
	}

	private static bool RankedDifficultyMatches(SongDifficulty diff, uint durationSeconds, ChallengeMode mode, int stepBand)
	{
		MapMods mapMods = MapMods.NoodleExtensions | MapMods.MappingExtensions;
		if ((diff.mods & mapMods) != 0)
		{
			return false;
		}
		if (diff.notes == 0)
		{
			return false;
		}
		switch (mode)
		{
		case ChallengeMode.Unconditional:
			return true;
		case ChallengeMode.StepUpBL:
			return false;
		case ChallengeMode.StepUp:
			return false;
		case ChallengeMode.Endurance:
			if (durationSeconds == 0)
			{
				return false;
			}
			return ((float)diff.notes / (float)durationSeconds) <= ChallengeModeExtensions.EnduranceMaxNps;
		default:
			return false;
		}
	}

	/// <summary>
	/// Checks if songName or songAuthorName contains at least one Hiragana (U+3040..U+309F) or Katakana (U+30A0..U+30FF) character.
	/// Kanji (U+4E00..U+9FFF) is intentionally excluded to prevent C-Pop false positives.
	/// </summary>
	internal static bool ContainsJapaneseKana(string songName, string songAuthorName)
	{
		return ContainsKana(songName) || ContainsKana(songAuthorName);
	}

	private static bool ContainsKana(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return false;
		}
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if ((c >= '\u3040' && c <= '\u309F') || (c >= '\u30A0' && c <= '\u30FF'))
			{
				return true;
			}
		}
		return false;
	}

	private static bool ContainsIgnoreCase(string source, string value)
	{
		if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(value))
		{
			return false;
		}
		return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
	}

	private static void NormalizePositiveRange(float a, float b, out float min, out float max)
	{
		if (a > 0f && b > 0f && a > b)
		{
			min = b;
			max = a;
		}
		else
		{
			min = a;
			max = b;
		}
	}

	private static void NormalizePositiveRange(int a, int b, out int min, out int max)
	{
		if (a > 0 && b > 0 && a > b)
		{
			min = b;
			max = a;
		}
		else
		{
			min = a;
			max = b;
		}
	}

	private static string CharacteristicSerializedName(MapCharacteristic characteristic)
	{
		return characteristic switch
		{
			MapCharacteristic.Standard => "Standard",
			MapCharacteristic.OneSaber => "OneSaber",
			MapCharacteristic.NoArrows => "NoArrows",
			MapCharacteristic.NinetyDegree => "90Degree",
			MapCharacteristic.ThreeSixtyDegree => "360Degree",
			MapCharacteristic.Lightshow => "Lightshow",
			MapCharacteristic.Lawless => "Lawless",
			_ => null,
		};
	}
}
