using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace BeatWanko;

internal sealed class BlRankedEntry
{
	public string HashUpper;

	public int DifficultyRank;

	public string CharacteristicName;

	public float Stars;
}

internal sealed class BlRankedCatalogSnapshot
{
	public DateTimeOffset FetchedAtUtc { get; set; }

	public DateTimeOffset ExpiresAtUtc { get; set; }

	public DateTimeOffset LoadedAtUtc { get; set; }

	public bool ServerStale { get; set; }

	public int SongCount { get; set; }

	public int DifficultyCount { get; set; }

	public int StandardDifficultyCount { get; set; }

	public Dictionary<string, List<BlRankedEntry>> ByHash { get; set; } = new Dictionary<string, List<BlRankedEntry>>(StringComparer.Ordinal);

	public Dictionary<string, float> ExactStars { get; set; } = new Dictionary<string, float>(StringComparer.Ordinal);

	public bool HasSong(string hashUpper)
	{
		if (string.IsNullOrEmpty(hashUpper))
		{
			return false;
		}
		return ByHash.ContainsKey(hashUpper.ToUpperInvariant());
	}

	public bool TryGetEntries(string hashUpper, out List<BlRankedEntry> entries)
	{
		if (string.IsNullOrEmpty(hashUpper))
		{
			entries = null;
			return false;
		}
		return ByHash.TryGetValue(hashUpper.ToUpperInvariant(), out entries);
	}

	public bool TryGetStars(string hashUpper, string characteristicName, int difficultyRank, out float stars)
	{
		stars = 0f;
		if (string.IsNullOrEmpty(hashUpper) || string.IsNullOrEmpty(characteristicName))
		{
			return false;
		}
		return ExactStars.TryGetValue(BuildExactKey(hashUpper.ToUpperInvariant(), characteristicName, difficultyRank), out stars);
	}

	internal static string BuildExactKey(string hashUpper, string characteristicName, int difficultyRank)
	{
		return hashUpper + "|" + characteristicName + "|" + difficultyRank;
	}
}

internal sealed class BlRankedCatalogFetchResult
{
	public bool Ok { get; set; }

	public string ErrorMessage { get; set; }

	public BlRankedCatalogSnapshot Snapshot { get; set; }
}

internal static class BlRankedCatalog
{
	private static readonly HttpClient Http = CreateClient();

	private static readonly object FetchLock = new object();

	private static readonly TimeSpan StaleRetryCooldown = TimeSpan.FromMinutes(10.0);

	private static volatile BlRankedCatalogSnapshot _current;

	private static Task<BlRankedCatalogFetchResult> _inFlightTask;

	private static DateTimeOffset _lastFetchAttemptUtc = DateTimeOffset.MinValue;

	public static event Action OnCatalogReady;

	public static BlRankedCatalogSnapshot Current => _current;

	public static string LastError { get; private set; }

	public static bool IsLoaded
	{
		get
		{
			BlRankedCatalogSnapshot snap = _current;
			return snap != null && snap.DifficultyCount > 0;
		}
	}

	public static bool NeedsRefresh
	{
		get
		{
			BlRankedCatalogSnapshot snap = _current;
			if (snap == null || snap.DifficultyCount <= 0)
			{
				return true;
			}
			DateTimeOffset now = DateTimeOffset.UtcNow;
			if (snap.ExpiresAtUtc != default(DateTimeOffset) && now >= snap.ExpiresAtUtc)
			{
				if (now - _lastFetchAttemptUtc < StaleRetryCooldown)
				{
					return false;
				}
				return true;
			}
			return false;
		}
	}

	private static HttpClient CreateClient()
	{
		try
		{
			ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
		}
		catch
		{
		}
		HttpClient client = new HttpClient();
		client.Timeout = TimeSpan.FromSeconds(12.0);
		client.DefaultRequestHeaders.UserAgent.ParseAdd("BeatWanko/" + LeaderboardClient.ModVersion + " (+https://github.com/wacky-arch/BeatWanko)");
		return client;
	}

	public static bool FilterRequiresBlCatalog(FilterCriteria filter)
	{
		if (filter == null)
		{
			return false;
		}
		return filter.RankedFilter == RankedFilter.BeatLeaderRanked
			|| filter.MinBeatLeaderStars > 0f
			|| filter.MaxBeatLeaderStars > 0f;
	}

	public static void KickFetch()
	{
		try
		{
			EnsureLoadedAsync(CancellationToken.None, forceRefresh: false);
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] BL Ranked catalog KickFetch warning: " + ex.Message);
		}
	}

	public static Task<BlRankedCatalogFetchResult> EnsureLoadedAsync(CancellationToken token, bool forceRefresh = false)
	{
		lock (FetchLock)
		{
			if (!forceRefresh && IsLoaded && !NeedsRefresh)
			{
				return Task.FromResult(new BlRankedCatalogFetchResult
				{
					Ok = true,
					Snapshot = _current
				});
			}
			if (_inFlightTask != null && !_inFlightTask.IsCompleted)
			{
				return _inFlightTask;
			}
			_lastFetchAttemptUtc = DateTimeOffset.UtcNow;
			_inFlightTask = FetchInternalAsync(token);
			return _inFlightTask;
		}
	}

	private static async Task<BlRankedCatalogFetchResult> FetchInternalAsync(CancellationToken token)
	{
		string baseUrl = (PluginConfig.Instance?.LeaderboardApiUrl ?? string.Empty).Trim().TrimEnd('/');
		if (string.IsNullOrEmpty(baseUrl))
		{
			string msg = "ランキングAPI URLが未設定です";
			LastError = msg;
			Plugin.Log?.Warn("[BeatWanko] BL Ranked catalog fetch skipped: " + msg);
			return new BlRankedCatalogFetchResult { Ok = false, ErrorMessage = msg };
		}
		string endpoint = baseUrl + "/api/bl-ranked-catalog";
		try
		{
			using HttpResponseMessage response = await Http.GetAsync(endpoint, token).ConfigureAwait(continueOnCapturedContext: false);
			string body = await response.Content.ReadAsStringAsync().ConfigureAwait(continueOnCapturedContext: false);
			if (!response.IsSuccessStatusCode)
			{
				string serverMsg = TryExtractErrorReason(body);
				string msg = string.IsNullOrEmpty(serverMsg)
					? $"HTTP {(int)response.StatusCode}"
					: $"HTTP {(int)response.StatusCode}: {serverMsg}";
				LastError = msg;
				Plugin.Log?.Warn("[BeatWanko] BL Ranked catalog fetch failed: " + msg);
				return new BlRankedCatalogFetchResult { Ok = false, ErrorMessage = msg };
			}
			if (!TryParseSnapshot(body, out BlRankedCatalogSnapshot snapshot, out string parseError))
			{
				LastError = parseError;
				Plugin.Log?.Warn("[BeatWanko] BL Ranked catalog parse failed: " + parseError);
				return new BlRankedCatalogFetchResult { Ok = false, ErrorMessage = parseError };
			}
			_current = snapshot;
			LastError = null;
			Plugin.Log?.Info($"[BeatWanko] BL Ranked catalog ready: {snapshot.SongCount} songs / {snapshot.DifficultyCount} diffs (Standard={snapshot.StandardDifficultyCount}, stale={snapshot.ServerStale}, fetched={snapshot.FetchedAtUtc:O}).");
			MainThread.Post(delegate
			{
				try
				{
					OnCatalogReady?.Invoke();
				}
				catch
				{
				}
			});
			return new BlRankedCatalogFetchResult
			{
				Ok = true,
				Snapshot = snapshot
			};
		}
		catch (OperationCanceledException)
		{
			string msg = "取得がキャンセルまたはタイムアウトしました";
			LastError = msg;
			Plugin.Log?.Warn("[BeatWanko] BL Ranked catalog fetch cancelled/timed out.");
			return new BlRankedCatalogFetchResult { Ok = false, ErrorMessage = msg };
		}
		catch (Exception ex)
		{
			string msg = "通信エラー: " + ex.Message;
			LastError = msg;
			Plugin.Log?.Warn("[BeatWanko] BL Ranked catalog fetch failed: " + ex.Message);
			return new BlRankedCatalogFetchResult { Ok = false, ErrorMessage = msg };
		}
	}

	internal static bool TryParseSnapshot(string json, out BlRankedCatalogSnapshot snapshot, out string error)
	{
		snapshot = null;
		error = null;
		if (string.IsNullOrWhiteSpace(json))
		{
			error = "空のレスポンス";
			return false;
		}
		try
		{
			JObject root = JObject.Parse(json);
			bool ok = root.Value<bool?>("ok") ?? false;
			if (!ok)
			{
				error = root.Value<string>("error") ?? root.Value<string>("reason") ?? "サーバー応答がok=falseでした";
				return false;
			}
			JArray items = root["items"] as JArray;
			if (items == null || items.Count == 0)
			{
				error = "カタログ項目が空です";
				return false;
			}
			Dictionary<string, List<BlRankedEntry>> byHash = new Dictionary<string, List<BlRankedEntry>>(StringComparer.Ordinal);
			Dictionary<string, float> exactStars = new Dictionary<string, float>(items.Count, StringComparer.Ordinal);
			int standardCount = 0;
			int validDiffs = 0;
			for (int i = 0; i < items.Count; i++)
			{
				JArray tuple = items[i] as JArray;
				if (tuple == null || tuple.Count < 4)
				{
					continue;
				}
				string hashUpper = (tuple[0]?.ToString() ?? string.Empty).Trim().ToUpperInvariant();
				if (hashUpper.Length != 40)
				{
					continue;
				}
				int diffRank = ParseDifficultyRank(tuple[1]?.ToString());
				if (diffRank < 0)
				{
					continue;
				}
				string charName = (tuple[2]?.ToString() ?? "Standard").Trim();
				if (charName.Length == 0)
				{
					charName = "Standard";
				}
				float stars = tuple[3]?.Value<float>() ?? 0f;
				if (float.IsNaN(stars) || float.IsInfinity(stars) || stars <= 0f)
				{
					continue;
				}
				stars = (float)Math.Round(stars, 2);
				string exactKey = BlRankedCatalogSnapshot.BuildExactKey(hashUpper, charName, diffRank);
				if (exactStars.ContainsKey(exactKey))
				{
					continue;
				}
				exactStars[exactKey] = stars;
				if (!byHash.TryGetValue(hashUpper, out List<BlRankedEntry> list))
				{
					list = new List<BlRankedEntry>(4);
					byHash[hashUpper] = list;
				}
				list.Add(new BlRankedEntry
				{
					HashUpper = hashUpper,
					DifficultyRank = diffRank,
					CharacteristicName = charName,
					Stars = stars
				});
				validDiffs++;
				if (string.Equals(charName, "Standard", StringComparison.Ordinal))
				{
					standardCount++;
				}
			}
			if (validDiffs == 0)
			{
				error = "有効なランク難易度データがありませんでした";
				return false;
			}
			DateTimeOffset fetchedAt = TryParseUtcTimestamp(root["fetched_at"], DateTimeOffset.UtcNow);
			DateTimeOffset expiresAt = TryParseUtcTimestamp(root["expires_at"], fetchedAt.AddHours(6.0));
			snapshot = new BlRankedCatalogSnapshot
			{
				FetchedAtUtc = fetchedAt,
				ExpiresAtUtc = expiresAt,
				LoadedAtUtc = DateTimeOffset.UtcNow,
				ServerStale = root.Value<bool?>("stale") ?? false,
				SongCount = byHash.Count,
				DifficultyCount = validDiffs,
				StandardDifficultyCount = standardCount,
				ByHash = byHash,
				ExactStars = exactStars
			};
			return true;
		}
		catch (Exception ex)
		{
			error = "JSON解析失敗: " + ex.Message;
			return false;
		}
	}

	internal static bool StepUpBLBandMatches(float stars, int stepBand)
	{
		if (stars <= 0f)
		{
			return false;
		}
		if (stepBand == 1)
		{
			return stars > 0f && stars < 3f;
		}
		if (stepBand >= 2 && stepBand <= 12)
		{
			float minStars = (float)(stepBand + 1);
			float maxStars = (float)(stepBand + 2);
			return stars >= minStars && stars < maxStars;
		}
		if (stepBand == ChallengeModeExtensions.StepUpBLMaxStep)
		{
			return stars >= 14f;
		}
		return false;
	}

	private static DateTimeOffset TryParseUtcTimestamp(JToken token, DateTimeOffset fallback)
	{
		if (token == null || token.Type == JTokenType.Null)
		{
			return fallback;
		}
		if (token.Type == JTokenType.Date && token is JValue jv)
		{
			if (jv.Value is DateTimeOffset dto)
			{
				return dto.ToUniversalTime();
			}
			if (jv.Value is DateTime dt)
			{
				DateTime utc = (dt.Kind == DateTimeKind.Local) ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
				return new DateTimeOffset(utc, TimeSpan.Zero);
			}
		}
		string raw = token.ToString();
		if (!string.IsNullOrWhiteSpace(raw) && DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed))
		{
			return parsed.ToUniversalTime();
		}
		return fallback;
	}

	private static int ParseDifficultyRank(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return -1;
		}
		switch (name.Trim())
		{
		case "Easy":
			return 0;
		case "Normal":
			return 1;
		case "Hard":
			return 2;
		case "Expert":
			return 3;
		case "ExpertPlus":
		case "Expert+":
			return 4;
		default:
			return -1;
		}
	}

	private static string TryExtractErrorReason(string body)
	{
		if (string.IsNullOrWhiteSpace(body))
		{
			return string.Empty;
		}
		try
		{
			JObject obj = JObject.Parse(body);
			return obj.Value<string>("error") ?? obj.Value<string>("reason") ?? string.Empty;
		}
		catch
		{
			return string.Empty;
		}
	}
}
