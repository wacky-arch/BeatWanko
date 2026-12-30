const API_VERSION = '1.2.2';
const VALID_END_REASONS = new Set(['fail', 'close_lid', 'complete']);
const VALID_RULE_TYPES = new Set(['unconditional', 'stepup', 'filter']);
const VALID_CATEGORIES = new Set(['permanent', 'limited']);
const VALID_STATUSES = new Set(['draft', 'active', 'frozen', 'hidden']);
const VALID_SCORE_POLICIES = new Set(['cups_then_score']);
const VALID_DIFFICULTIES = ['Easy', 'Normal', 'Hard', 'Expert', 'ExpertPlus'];
const SLUG_REGEX = /^[a-z0-9][a-z0-9_-]{1,63}$/;

const PROFILE_TTL_MS = 6 * 60 * 60 * 1000;
const START_CLOCK_SKEW_MS = 2 * 60 * 1000;
const DEFAULT_SUBMIT_GRACE_SECONDS = 86400;

const BL_CATALOG_KV_KEY = 'bl_ranked_catalog:v1';
const BL_CATALOG_STAGING_KEY = 'bl_ranked_catalog:staging:v1';
const BL_CATALOG_TTL_SECONDS = 6 * 60 * 60;
const BL_CATALOG_PAGE_SIZE = 250;
const BL_CATALOG_MIN_SONGS = 100;
const BL_CATALOG_MIN_DIFFS = 500;
const BL_CATALOG_STAGING_TTL_MS = 30 * 60 * 1000;
const BL_CATALOG_MEM_TTL_MS = 60 * 1000;
const BL_CATALOG_WARM_COOLDOWN_MS = 1000;
const BL_CATALOG_REFRESH_COOLDOWN_MS = 30 * 1000;

let _memBlCatalog = null;
let _lastRefreshAttemptMs = 0;

// Replay link resolution configuration
const REPLAY_WINDOW_BEFORE_MS = 2 * 60 * 1000;
const REPLAY_WINDOW_AFTER_MS = 5 * 60 * 1000;
const REPLAY_SS_MAX_PAGES = 5;
const REPLAY_BL_MAX_PAGES = 2;
const REPLAY_FETCH_TIMEOUT_MS = 5000;
const REPLAY_MAX_ATTEMPTS = 4;
const REPLAY_RETRY_BACKOFF_MS = [0, 60 * 1000, 5 * 60 * 1000, 15 * 60 * 1000];
const REPLAY_OLD_RUN_THRESHOLD_MS = 60 * 60 * 1000;
const REPLAY_RECHECK_TTL_MS = 14 * 24 * 60 * 60 * 1000;
const REPLAY_RECHECK_BUDGET = 12;
const REPLAY_LOCK_KV_PREFIX = 'replay_lock:v1:';
const REPLAY_LOCK_TTL_SECONDS = 60;
const STEAM_ID64_REGEX = /^7656119\d{10}$/;
const NUMERIC_ID_REGEX = /^\d+$/;

const LEADERBOARD_BG_RESOLVE_MAX_RUNS = 2;
const LEADERBOARD_BG_RESOLVE_COOLDOWN_MS = 15 * 1000;

const _inflightReplayResolves = new Map();
const _leaderboardBgCooldown = new Map();

const CORS_HEADERS = {
  'Access-Control-Allow-Origin': '*',
  'Access-Control-Allow-Methods': 'GET, POST, PATCH, DELETE, OPTIONS',
  'Access-Control-Allow-Headers': 'Content-Type, Authorization',
};

function jsonResponse(data, status = 200, extraHeaders = {}) {
  return new Response(JSON.stringify(data), {
    status,
    headers: {
      'Content-Type': 'application/json; charset=utf-8',
      'Cache-Control': 'no-store',
      ...CORS_HEADERS,
      ...extraHeaders,
    },
  });
}

function normalizeDiffName(diff) {
  const s = String(diff || '').trim();
  if (s === 'Expert+' || s === 'ExpertPlus') return 'ExpertPlus';
  if (['Easy', 'Normal', 'Hard', 'Expert'].includes(s)) return s;
  return 'Expert';
}

function diffNameToRank(diff) {
  const idx = VALID_DIFFICULTIES.indexOf(normalizeDiffName(diff));
  return idx >= 0 ? idx : 3;
}

function normalizeCharacteristic(ch) {
  const s = String(ch || 'Standard').trim();
  return s.length > 0 ? s.slice(0, 32) : 'Standard';
}

function isBetterRun(clearedCount, totalScore, existingBest) {
  if (!existingBest) return true;
  if (clearedCount !== existingBest.cleared_count) {
    return clearedCount > existingBest.cleared_count;
  }
  return totalScore > existingBest.total_score;
}

function parseRuleConfig(row) {
  if (!row) return {};
  if (typeof row.rule_config_json === 'object' && row.rule_config_json !== null) {
    return row.rule_config_json;
  }
  try {
    const parsed = JSON.parse(String(row.rule_config_json || '{}'));
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed) ? parsed : {};
  } catch {
    return {};
  }
}

function parseIsoMs(value) {
  if (value === null || value === undefined) return null;
  const s = String(value).trim();
  if (!s) return null;
  const ms = Date.parse(s);
  return Number.isFinite(ms) ? ms : null;
}

function compareSemver(a, b) {
  const pa = String(a || '0.0.0').replace(/^v/i, '').split('.').map((n) => parseInt(n, 10) || 0);
  const pb = String(b || '0.0.0').replace(/^v/i, '').split('.').map((n) => parseInt(n, 10) || 0);
  const len = Math.max(pa.length, pb.length, 3);
  for (let i = 0; i < len; i++) {
    const av = pa[i] || 0;
    const bv = pb[i] || 0;
    if (av !== bv) return av < bv ? -1 : 1;
  }
  return 0;
}

function computeEffectiveStatus(row, nowMs = Date.now()) {
  const status = String(row?.status || 'active').trim();
  if (status === 'hidden') {
    return {
      effective_status: 'hidden',
      is_archived: true,
      accepts_new_start: false,
      accepts_submissions: false,
    };
  }
  if (status === 'draft') {
    return {
      effective_status: 'draft',
      is_archived: false,
      accepts_new_start: false,
      accepts_submissions: false,
    };
  }
  if (status === 'frozen') {
    return {
      effective_status: 'frozen',
      is_archived: true,
      accepts_new_start: false,
      accepts_submissions: false,
    };
  }

  const startsAtMs = parseIsoMs(row?.starts_at);
  const endsAtMs = parseIsoMs(row?.ends_at);
  const rawGrace = Number(row?.submit_grace_seconds);
  const graceSec = Number.isFinite(rawGrace) && rawGrace >= 0 ? rawGrace : DEFAULT_SUBMIT_GRACE_SECONDS;

  if (startsAtMs !== null && nowMs < startsAtMs) {
    return {
      effective_status: 'upcoming',
      is_archived: false,
      accepts_new_start: false,
      accepts_submissions: false,
    };
  }
  if (endsAtMs !== null) {
    if (nowMs > endsAtMs + graceSec * 1000) {
      return {
        effective_status: 'ended',
        is_archived: true,
        accepts_new_start: false,
        accepts_submissions: false,
      };
    }
    if (nowMs > endsAtMs) {
      return {
        effective_status: 'grace',
        is_archived: true,
        accepts_new_start: false,
        accepts_submissions: true,
      };
    }
  }
  return {
    effective_status: 'active',
    is_archived: false,
    accepts_new_start: true,
    accepts_submissions: true,
  };
}

function formatRankingForApi(row, stats = null, nowMs = Date.now()) {
  const eff = computeEffectiveStatus(row, nowMs);
  const ruleConfig = parseRuleConfig(row);
  return {
    slug: row.slug,
    title: row.title,
    short_title: row.short_title || row.title,
    icon: row.icon || '🏆',
    mod_icon: row.mod_icon || '★',
    description: row.description || '',
    category: row.category || 'permanent',
    status: row.status || 'active',
    effective_status: eff.effective_status,
    is_archived: eff.is_archived,
    accepts_new_start: eff.accepts_new_start,
    accepts_submissions: eff.accepts_submissions,
    rule_type: row.rule_type,
    rule_version: Number(row.rule_version) || 1,
    rule_config: ruleConfig,
    score_policy: row.score_policy || 'cups_then_score',
    starts_at: row.starts_at || null,
    ends_at: row.ends_at || null,
    submit_grace_seconds:
      row.submit_grace_seconds !== null && row.submit_grace_seconds !== undefined
        ? Number(row.submit_grace_seconds)
        : DEFAULT_SUBMIT_GRACE_SECONDS,
    sort_order: Number(row.sort_order) || 100,
    min_mod_version: row.min_mod_version || '1.1.0',
    frozen_reason: row.frozen_reason || '',
    player_count: stats ? Number(stats.player_count) || 0 : undefined,
    run_count: stats ? Number(stats.run_count) || 0 : undefined,
    top_entry: stats ? stats.top_entry || null : undefined,
    created_at: row.created_at || null,
    updated_at: row.updated_at || null,
  };
}

async function getRankingBySlug(env, slug) {
  if (!slug) return null;
  return await env.DB.prepare('SELECT * FROM rankings WHERE slug = ? LIMIT 1').bind(slug).first();
}

/**
 * Evaluates whether a POST /api/runs submission is allowed under the ranking's
 * lifecycle state, start/end timestamps (start-time + server grace window),
 * and min_mod_version.
 *
 * Pause-friendly policy: unexplained overhead (now - played_at - total_play_seconds)
 * is NOT capped during the grace window so players who pause for long periods
 * before finishing a run started prior to ends_at are accepted.
 *
 * Returns null if accepted, or { ok: false, saved: false, reason, error }.
 */
function evaluateSubmissionWindow(ranking, body, nowMs = Date.now()) {
  const status = String(ranking?.status || 'active').trim();
  const modeTitle = ranking?.title || ranking?.slug || 'このランキング';

  // 1. Status check
  if (status === 'frozen') {
    return {
      ok: false,
      saved: false,
      reason: 'mode_frozen',
      error: ranking.frozen_reason || `${modeTitle}は受付終了しました`,
    };
  }
  if (status === 'draft' || status === 'hidden') {
    return {
      ok: false,
      saved: false,
      reason: 'ranking_unavailable',
      error: `${modeTitle}は現在受付していません`,
    };
  }

  const parsedPlayedAt = parseIsoMs(body?.played_at);
  const hasValidPlayedAt = parsedPlayedAt !== null;
  const startsAtMs = parseIsoMs(ranking?.starts_at);
  const endsAtMs = parseIsoMs(ranking?.ends_at);
  const rawGrace = Number(ranking?.submit_grace_seconds);
  const graceSec = Number.isFinite(rawGrace) && rawGrace >= 0 ? rawGrace : DEFAULT_SUBMIT_GRACE_SECONDS;

  // 2. Start time check
  if (startsAtMs !== null) {
    if (nowMs < startsAtMs) {
      return {
        ok: false,
        saved: false,
        reason: 'ranking_not_started',
        error: `${modeTitle}はまだ開始前です（開始後に改めて挑戦してください）`,
      };
    }
    if (hasValidPlayedAt && parsedPlayedAt < startsAtMs - START_CLOCK_SKEW_MS) {
      return {
        ok: false,
        saved: false,
        reason: 'ranking_not_started',
        error: `${modeTitle}の開始時刻前に開始されたランは登録できません`,
      };
    }
  }

  // 3. End time check (start time < ends_at AND server arrival <= ends_at + grace; pause-friendly, no overhead cap)
  if (endsAtMs !== null) {
    if (nowMs > endsAtMs + graceSec * 1000) {
      return {
        ok: false,
        saved: false,
        reason: 'ranking_ended',
        error: `${modeTitle}の受付期間は終了しました（送信猶予を超過しています）`,
      };
    }
    if (nowMs > endsAtMs) {
      if (!hasValidPlayedAt || parsedPlayedAt >= endsAtMs) {
        return {
          ok: false,
          saved: false,
          reason: 'ranking_ended',
          error: `${modeTitle}の受付期間は終了しました（終了時刻以降に開始されたランは登録できません）`,
        };
      }
    }
  }

  // 4. Minimum MOD version check
  const minModVersion = String(ranking?.min_mod_version || '').trim();
  const clientModVersion = String(body?.mod_version || API_VERSION).trim();
  if (minModVersion && compareSemver(clientModVersion, minModVersion) < 0) {
    return {
      ok: false,
      saved: false,
      reason: 'mod_version_too_old',
      error: `${modeTitle}に参加するには BeatWanko v${minModVersion} 以上への更新が必要です`,
    };
  }

  return null;
}

async function computeIpHash(request, env) {
  const ip = (request.headers.get('CF-Connecting-IP') || request.headers.get('x-real-ip') || 'unknown').trim();
  const salt = env.IP_HASH_SALT || env.ADMIN_TOKEN || 'beatwanko-v1';
  const buf = new TextEncoder().encode(`${ip}:${salt}`);
  const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', buf));
  return Array.from(digest).map((b) => b.toString(16).padStart(2, '0')).join('').slice(0, 32);
}

async function isAuthorizedAdmin(request, env) {
  const expected = String(env.ADMIN_TOKEN || '').trim();
  if (!expected) return false;
  const auth = request.headers.get('Authorization') || '';
  const m = auth.match(/^Bearer\s+(.+)$/i);
  if (!m) return false;
  const provided = m[1].trim();
  const enc = new TextEncoder();
  const a = new Uint8Array(await crypto.subtle.digest('SHA-256', enc.encode(expected)));
  const b = new Uint8Array(await crypto.subtle.digest('SHA-256', enc.encode(provided)));
  let diff = 0;
  for (let i = 0; i < a.length; i++) {
    diff |= a[i] ^ b[i];
  }
  return diff === 0;
}

async function fetchJsonWithTimeout(url, timeoutMs = 3500) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  try {
    const res = await fetch(url, {
      signal: controller.signal,
      headers: {
        'User-Agent': `BeatWanko-Leaderboard/${API_VERSION} (+https://github.com/wacky-arch/BeatWanko)`,
        Accept: 'application/json',
      },
    });
    if (!res.ok) return null;
    return await res.json();
  } catch {
    return null;
  } finally {
    clearTimeout(timer);
  }
}

async function resolvePlayerProfile(env, playerId, platformUserName) {
  const existing = await env.DB.prepare(
    'SELECT player_id, display_name, avatar_url, profile_source, profile_url, platform_user_name, profile_updated_at FROM players WHERE player_id = ?'
  )
    .bind(playerId)
    .first();

  if (existing && existing.profile_updated_at) {
    const ageMs = Date.now() - Date.parse(existing.profile_updated_at);
    if (Number.isFinite(ageMs) && ageMs >= 0 && ageMs < PROFILE_TTL_MS) {
      if (existing.profile_source === 'platform' && platformUserName && platformUserName !== existing.display_name) {
        return {
          display_name: platformUserName,
          avatar_url: '',
          profile_source: 'platform',
          profile_url: '',
        };
      }
      return existing;
    }
  }

  // 1. ScoreSaber API (works for both SteamID64 and Meta/Oculus 64-bit User ID)
  const ss = await fetchJsonWithTimeout(`https://scoresaber.com/api/player/${encodeURIComponent(playerId)}/basic`);
  if (ss && ss.name && !ss.errorMessage) {
    return {
      display_name: String(ss.name).slice(0, 64),
      avatar_url: String(ss.profilePicture || ''),
      profile_source: 'scoresaber',
      profile_url: `https://scoresaber.com/u/${encodeURIComponent(playerId)}`,
    };
  }

  // 2. BeatLeader API
  const bl = await fetchJsonWithTimeout(`https://api.beatleader.xyz/player/${encodeURIComponent(playerId)}?stats=false`);
  if (bl && bl.name) {
    return {
      display_name: String(bl.name).slice(0, 64),
      avatar_url: String(bl.avatar || ''),
      profile_source: 'beatleader',
      profile_url: `https://beatleader.com/u/${encodeURIComponent(playerId)}`,
    };
  }

  // 3. Steam / Meta Platform Name fallback
  const fallbackName = String(platformUserName || existing?.display_name || playerId).slice(0, 64);
  return {
    display_name: fallbackName,
    avatar_url: '',
    profile_source: 'platform',
    profile_url: '',
  };
}

async function getPlayerModeRank(env, mode, playerId) {
  const row = await env.DB.prepare(`
    WITH best_runs AS (
      SELECT
        r.player_id,
        r.cleared_count,
        r.total_score,
        r.played_at,
        ROW_NUMBER() OVER (
          PARTITION BY r.player_id
          ORDER BY r.cleared_count DESC, r.total_score DESC, r.played_at ASC
        ) AS rn
      FROM runs r
      WHERE r.mode = ?
        AND COALESCE(r.hidden, 0) = 0
        AND r.player_id NOT IN (SELECT player_id FROM banned_players)
    ),
    ranked AS (
      SELECT
        player_id,
        ROW_NUMBER() OVER (
          ORDER BY cleared_count DESC, total_score DESC, played_at ASC
        ) AS rank_pos,
        COUNT(*) OVER () AS total_players
      FROM best_runs
      WHERE rn = 1
    )
    SELECT rank_pos, total_players FROM ranked WHERE player_id = ?
  `)
    .bind(mode, playerId)
    .first();

  if (row) {
    return { rank: Number(row.rank_pos) || 0, total_players: Number(row.total_players) || 0 };
  }
  const totalRow = await env.DB.prepare(`
    SELECT COUNT(DISTINCT r.player_id) AS cnt
    FROM runs r
    WHERE r.mode = ?
      AND COALESCE(r.hidden, 0) = 0
      AND r.player_id NOT IN (SELECT player_id FROM banned_players)
  `)
    .bind(mode)
    .first();
  return { rank: 0, total_players: Number(totalRow?.cnt) || 0 };
}

function validateAndNormalizePayload(body, ranking) {
  if (!body || typeof body !== 'object') {
    return { error: 'Invalid JSON payload' };
  }
  const playerId = String(body.player_id || '').trim();
  if (!/^[1-9][0-9]{9,20}$/.test(playerId)) {
    return { error: 'Invalid player_id (must be a 10-21 digit numeric platform ID)' };
  }
  const mode = String(ranking?.slug || body.mode || '').trim();
  const ruleType = String(ranking?.rule_type || '').trim();
  const cfg = parseRuleConfig(ranking);
  const steps = ruleType === 'stepup' && Array.isArray(cfg.steps) ? cfg.steps : null;
  if (ruleType === 'stepup' && (!steps || steps.length === 0)) {
    return { error: `Ranking ${mode} has invalid stepup rule configuration` };
  }

  const endReason = String(body.end_reason || '').trim();
  if (!VALID_END_REASONS.has(endReason)) {
    return { error: 'Invalid end_reason' };
  }

  const maxSongs =
    ruleType === 'stepup'
      ? steps.length
      : Math.max(1, Math.min(500, Math.floor(Number(cfg.max_songs) || 200)));

  if (!Array.isArray(body.songs) || body.songs.length === 0 || body.songs.length > maxSongs) {
    return { error: `songs must be a non-empty array (1..${maxSongs})` };
  }

  const parsedDate = Date.parse(String(body.played_at || ''));
  const playedAt = Number.isFinite(parsedDate) ? new Date(parsedDate).toISOString() : new Date().toISOString();
  const rawTotalPlaySeconds = Number(body.total_play_seconds);
  if (!Number.isFinite(rawTotalPlaySeconds) || rawTotalPlaySeconds < 0.5 || rawTotalPlaySeconds > 86400) {
    return { error: 'total_play_seconds must be between 0.5 and 86400' };
  }
  const totalPlaySeconds = Math.round(rawTotalPlaySeconds * 100) / 100;
  const platformUserName = String(body.platform_user_name || '').trim().slice(0, 64);
  const modVersion = String(body.mod_version || API_VERSION).trim().slice(0, 24);
  const gameVersion = String(body.game_version || '1.40.8').trim().slice(0, 24);

  const requiredChar =
    ruleType === 'stepup'
      ? (cfg.characteristic ? String(cfg.characteristic).trim() : null)
      : ruleType === 'filter'
        ? (cfg.filter?.characteristic && String(cfg.filter.characteristic).toLowerCase() !== 'all'
          ? String(cfg.filter.characteristic).trim()
          : null)
        : null;

  const starTolerance = Number.isFinite(Number(cfg.star_tolerance)) ? Number(cfg.star_tolerance) : 0.02;

  const filterMinDiff =
    ruleType === 'filter' && cfg.filter?.min_difficulty !== undefined && cfg.filter?.min_difficulty !== null
      ? Number(cfg.filter.min_difficulty)
      : null;
  const filterMaxDiff =
    ruleType === 'filter' && cfg.filter?.max_difficulty !== undefined && cfg.filter?.max_difficulty !== null
      ? Number(cfg.filter.max_difficulty)
      : null;

  const songs = [];
  const seenHashes = new Set();
  let clearedCount = 0;
  let totalScore = 0;

  for (let i = 0; i < body.songs.length; i++) {
    const s = body.songs[i];
    if (!s || typeof s !== 'object') {
      return { error: `Invalid song entry at index ${i}` };
    }
    const songHash = String(s.song_hash || '').trim().toUpperCase();
    if (!/^[0-9A-F]{40}$/.test(songHash)) {
      return { error: `Invalid song_hash at index ${i}` };
    }
    if (seenHashes.has(songHash)) {
      return { error: `Duplicate song_hash in single run at index ${i}` };
    }
    seenHashes.add(songHash);

    const songName = String(s.song_name || 'Unknown').trim().slice(0, 200) || 'Unknown';
    const difficulty = normalizeDiffName(s.difficulty);
    const characteristic = normalizeCharacteristic(s.characteristic);

    if (requiredChar && characteristic !== requiredChar) {
      return { error: `Invalid characteristic at index ${i} (expected ${requiredChar}, got ${characteristic})` };
    }

    if (filterMinDiff !== null && Number.isFinite(filterMinDiff) && diffNameToRank(difficulty) < filterMinDiff) {
      return { error: `Difficulty ${difficulty} below minimum at index ${i}` };
    }
    if (filterMaxDiff !== null && Number.isFinite(filterMaxDiff) && diffNameToRank(difficulty) > filterMaxDiff) {
      return { error: `Difficulty ${difficulty} above maximum at index ${i}` };
    }

    const rawScore = Number(s.score);
    if (!Number.isFinite(rawScore) || rawScore < 0 || rawScore > 15000000) {
      return { error: `Score out of range at index ${i}` };
    }
    const score = Math.floor(rawScore);

    const rawAcc = Number(s.accuracy_percent);
    if (!Number.isFinite(rawAcc) || rawAcc < 0 || rawAcc > 100) {
      return { error: `accuracy_percent out of range at index ${i}` };
    }
    const accuracyPercent = Math.round(rawAcc * 100) / 100;
    if (score >= 10000 && accuracyPercent <= 0) {
      return { error: `Inconsistent score/accuracy at index ${i}` };
    }

    const cleared = Boolean(s.cleared);
    if (endReason === 'fail') {
      if (i < body.songs.length - 1 && !cleared) {
        return { error: `Non-final song must be cleared when end_reason=fail (index ${i})` };
      }
      if (i === body.songs.length - 1 && cleared) {
        return { error: 'Final song must not be cleared when end_reason=fail' };
      }
    } else if (!cleared) {
      return { error: `All songs must be cleared when end_reason=${endReason} (index ${i})` };
    }

    const rawStars = Number(s.stars || 0);
    if (!Number.isFinite(rawStars) || rawStars < 0 || rawStars > 99) {
      return { error: `stars out of range at index ${i}` };
    }
    const stars = Math.round(rawStars * 100) / 100;
    const stepBand = Math.max(0, Math.min(30, Math.floor(Number(s.step_band) || 0)));

    if (ruleType === 'stepup') {
      const stepDef = steps[i];
      const expectedBand = Number(stepDef?.band) || i + 1;
      if (stepBand !== expectedBand) {
        return { error: `Invalid step_band progression at index ${i} (expected ${expectedBand}, got ${stepBand})` };
      }
      const minStars = stepDef?.min_stars !== undefined && stepDef?.min_stars !== null ? Number(stepDef.min_stars) : 0;
      const maxStars = stepDef?.max_stars !== undefined && stepDef?.max_stars !== null ? Number(stepDef.max_stars) : null;

      if (minStars <= 0.05) {
        if (!(stars > 0)) {
          return { error: `Invalid step ${expectedBand} stars (${stars}; must be > 0)` };
        }
      } else if (stars < minStars - starTolerance) {
        return { error: `Invalid step ${expectedBand} stars (${stars}; minimum ${minStars})` };
      }
      if (maxStars !== null && Number.isFinite(maxStars) && stars >= maxStars + starTolerance) {
        return { error: `Invalid step ${expectedBand} stars (${stars}; must be < ${maxStars})` };
      }
    }

    if (cleared) clearedCount++;
    totalScore += score;
    songs.push({
      song_order: i + 1,
      song_hash: songHash,
      song_name: songName,
      difficulty,
      characteristic,
      score,
      accuracy_percent: accuracyPercent,
      cleared: cleared ? 1 : 0,
      stars,
      step_band: stepBand,
    });
  }

  if (endReason === 'complete') {
    if (ruleType === 'stepup') {
      if (clearedCount !== steps.length || songs.length !== steps.length) {
        return { error: `end_reason=complete requires ${steps.length} cleared songs in ${mode}` };
      }
    } else if (ruleType === 'filter' && cfg.complete_on_max_songs) {
      if (clearedCount !== maxSongs || songs.length !== maxSongs) {
        return { error: `end_reason=complete requires ${maxSongs} cleared songs in ${mode}` };
      }
    } else if (!cfg.allow_complete) {
      return { error: `end_reason=complete is not allowed for mode ${mode}` };
    }
  }

  const defaultMinSec = ruleType === 'stepup' ? 20 : 8;
  const minSecondsPerCleared = Number.isFinite(Number(cfg.min_seconds_per_cleared))
    ? Math.max(0, Number(cfg.min_seconds_per_cleared))
    : defaultMinSec;
  if (totalPlaySeconds < clearedCount * minSecondsPerCleared) {
    return { error: 'total_play_seconds too short for cleared_count' };
  }

  return {
    data: {
      playerId,
      platformUserName,
      mode,
      ruleVersion: Number(ranking?.rule_version) || 1,
      playedAt,
      totalPlaySeconds,
      endReason,
      clearedCount,
      totalScore,
      modVersion,
      gameVersion,
      songs,
    },
  };
}

function roundStars2(val) {
  return Math.round(Number(val) * 100) / 100;
}

function buildBlCatalogLookupMap(items) {
  const map = new Map();
  if (!Array.isArray(items)) return map;
  for (let i = 0; i < items.length; i++) {
    const entry = items[i];
    if (!Array.isArray(entry) || entry.length < 4) continue;
    const hash = String(entry[0] || '').toUpperCase();
    const diff = normalizeDiffName(entry[1]);
    const charName = normalizeCharacteristic(entry[2]);
    const stars = roundStars2(entry[3]);
    if (/^[0-9A-F]{40}$/.test(hash) && Number.isFinite(stars) && stars > 0) {
      map.set(`${hash}|${charName}|${diff}`, stars);
    }
  }
  return map;
}

async function fetchBeatLeaderRankedPage(page, count = BL_CATALOG_PAGE_SIZE) {
  const url = `https://api.beatleader.xyz/maps?type=ranked&count=${encodeURIComponent(count)}&page=${encodeURIComponent(page)}&sortBy=timestamp&order=asc`;
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), 12000);
  try {
    const res = await fetch(url, {
      signal: controller.signal,
      headers: {
        'User-Agent': `BeatWanko-Leaderboard/${API_VERSION} (+https://github.com/wacky-arch/BeatWanko)`,
        Accept: 'application/json',
      },
    });
    if (!res.ok) {
      throw new Error(`BeatLeader API HTTP ${res.status}`);
    }
    const data = await res.json();
    if (!data || !Array.isArray(data.data) || !data.metadata) {
      throw new Error('BeatLeader API returned unexpected payload');
    }
    const entries = [];
    for (const song of data.data) {
      const hash = String(song?.hash || '').trim().toUpperCase();
      if (!/^[0-9A-F]{40}$/.test(hash)) continue;
      const diffs = Array.isArray(song?.difficulties) ? song.difficulties : [];
      for (const d of diffs) {
        if (Number(d?.status) !== 3) continue;
        const rawStars = Number(d?.stars);
        if (!Number.isFinite(rawStars) || rawStars <= 0) continue;
        const diffName = normalizeDiffName(d?.difficultyName);
        const charName = normalizeCharacteristic(d?.modeName);
        const stars = roundStars2(rawStars);
        if (stars > 0) {
          entries.push([hash, diffName, charName, stars]);
        }
      }
    }
    const total = Number(data.metadata.total) || 0;
    return {
      rowsCount: data.data.length,
      total,
      entries,
    };
  } finally {
    clearTimeout(timer);
  }
}

async function advanceCatalogRefreshStep(env, options = {}) {
  const kv = env?.BL_CATALOG_KV;
  if (!kv) {
    return { ok: false, error: 'BL_CATALOG_KV binding is not configured' };
  }
  const nowMs = Date.now();
  const forceReset = Boolean(options.forceReset);
  try {
    let staging = null;
    if (!forceReset) {
      const rawStaging = await kv.get(BL_CATALOG_STAGING_KEY);
      if (rawStaging) {
        try {
          const parsed = JSON.parse(rawStaging);
          if (
            parsed &&
            typeof parsed === 'object' &&
            Number.isFinite(Number(parsed.started_at_ms)) &&
            nowMs - Number(parsed.started_at_ms) < BL_CATALOG_STAGING_TTL_MS &&
            Number.isInteger(parsed.next_page) &&
            parsed.next_page >= 1 &&
            parsed.entries &&
            typeof parsed.entries === 'object'
          ) {
            staging = parsed;
          }
        } catch {
          staging = null;
        }
      }
    }

    if (!staging) {
      staging = {
        started_at_ms: nowMs,
        next_page: 1,
        page_size: BL_CATALOG_PAGE_SIZE,
        total_songs_reported: 0,
        entries: {},
      };
    }

    const page = staging.next_page;
    const pageSize = Number(staging.page_size) || BL_CATALOG_PAGE_SIZE;
    const fetched = await fetchBeatLeaderRankedPage(page, pageSize);
    for (const [hash, diffName, charName, stars] of fetched.entries) {
      staging.entries[`${hash}|${charName}|${diffName}`] = stars;
    }
    const total = fetched.total || staging.total_songs_reported || 0;
    staging.total_songs_reported = total;
    const pagesTotal = Math.max(1, Math.ceil(total / pageSize));
    const accumulatedDiffs = Object.keys(staging.entries).length;

    if (page < pagesTotal && fetched.rowsCount > 0) {
      staging.next_page = page + 1;
      await kv.put(BL_CATALOG_STAGING_KEY, JSON.stringify(staging), { expirationTtl: 3600 });
      return {
        ok: true,
        completed: false,
        page,
        pages_total: pagesTotal,
        next_page: staging.next_page,
        total_songs_reported: total,
        accumulated_diffs: accumulatedDiffs,
      };
    }

    // Finalize snapshot
    const songSet = new Set();
    let standardCount = 0;
    const items = [];
    for (const [k, stars] of Object.entries(staging.entries)) {
      const parts = k.split('|');
      if (parts.length !== 3) continue;
      const [hash, charName, diffName] = parts;
      if (!/^[0-9A-F]{40}$/.test(hash) || !Number.isFinite(stars) || stars <= 0) continue;
      songSet.add(hash);
      if (charName === 'Standard') standardCount++;
      items.push([hash, diffName, charName, roundStars2(stars)]);
    }

    const songCount = songSet.size;
    const diffCount = items.length;
    if (songCount < BL_CATALOG_MIN_SONGS || diffCount < BL_CATALOG_MIN_DIFFS) {
      await kv.delete(BL_CATALOG_STAGING_KEY);
      return {
        ok: false,
        completed: false,
        error: `Sanity check failed (songs=${songCount}, diffs=${diffCount}); existing cache preserved`,
      };
    }

    items.sort((a, b) => {
      if (a[0] !== b[0]) return a[0] < b[0] ? -1 : 1;
      if (a[2] !== b[2]) return a[2] < b[2] ? -1 : 1;
      return diffNameToRank(a[1]) - diffNameToRank(b[1]);
    });

    const fetchedAt = new Date(nowMs).toISOString();
    const expiresAt = new Date(nowMs + BL_CATALOG_TTL_SECONDS * 1000).toISOString();
    const snapshot = {
      ok: true,
      schema_version: 1,
      source: 'beatleader',
      fields: ['hash', 'difficulty', 'characteristic', 'stars'],
      fetched_at: fetchedAt,
      expires_at: expiresAt,
      ttl_seconds: BL_CATALOG_TTL_SECONDS,
      stale: false,
      song_count: songCount,
      difficulty_count: diffCount,
      standard_difficulty_count: standardCount,
      items,
    };
    const rawJson = JSON.stringify(snapshot);
    await kv.put(BL_CATALOG_KV_KEY, rawJson);
    await kv.delete(BL_CATALOG_STAGING_KEY);

    _memBlCatalog = {
      rawJson,
      parsed: snapshot,
      lookupMap: buildBlCatalogLookupMap(items),
      expiresAtMs: nowMs + BL_CATALOG_TTL_SECONDS * 1000,
      loadedAtMs: nowMs,
    };

    return {
      ok: true,
      completed: true,
      page,
      pages_total: pagesTotal,
      song_count: songCount,
      difficulty_count: diffCount,
      standard_difficulty_count: standardCount,
      fetched_at: fetchedAt,
      expires_at: expiresAt,
      bytes: rawJson.length,
    };
  } catch (err) {
    return {
      ok: false,
      completed: false,
      error: err?.message || 'Catalog refresh step failed',
    };
  }
}

function scheduleBackgroundCatalogRefresh(env, ctx, nowMs) {
  if (!env?.BL_CATALOG_KV) return;
  if (nowMs - _lastRefreshAttemptMs < BL_CATALOG_REFRESH_COOLDOWN_MS) return;
  _lastRefreshAttemptMs = nowMs;
  const p = advanceCatalogRefreshStep(env).catch(() => null);
  if (ctx && typeof ctx.waitUntil === 'function') {
    ctx.waitUntil(p);
  }
}

async function loadBlRankedCatalog(env, ctx, options = {}) {
  const allowWarmStep = Boolean(options.allowWarmStep);
  const nowMs = Date.now();

  if (_memBlCatalog && nowMs - _memBlCatalog.loadedAtMs < BL_CATALOG_MEM_TTL_MS) {
    const stale = nowMs >= _memBlCatalog.expiresAtMs;
    if (stale) {
      scheduleBackgroundCatalogRefresh(env, ctx, nowMs);
    }
    return { catalog: _memBlCatalog, stale };
  }

  const kv = env?.BL_CATALOG_KV;
  if (!kv) {
    return { catalog: null, stale: false, error: 'BL_CATALOG_KV binding is not configured' };
  }

  try {
    const rawJson = await kv.get(BL_CATALOG_KV_KEY);
    if (rawJson) {
      const parsed = JSON.parse(rawJson);
      if (parsed && parsed.ok && Array.isArray(parsed.items) && parsed.items.length > 0) {
        const expiresAtMs = parseIsoMs(parsed.expires_at) ?? 0;
        _memBlCatalog = {
          rawJson,
          parsed,
          lookupMap: buildBlCatalogLookupMap(parsed.items),
          expiresAtMs,
          loadedAtMs: nowMs,
        };
        const stale = nowMs >= expiresAtMs;
        if (stale) {
          scheduleBackgroundCatalogRefresh(env, ctx, nowMs);
        }
        return { catalog: _memBlCatalog, stale };
      }
    }
  } catch (err) {
    // Fall through to unavailable / warm attempt without throwing
    if (!allowWarmStep) {
      return { catalog: null, stale: false, error: err?.message || 'Failed to read catalog from KV' };
    }
  }

  if (allowWarmStep && nowMs - _lastRefreshAttemptMs >= BL_CATALOG_WARM_COOLDOWN_MS) {
    _lastRefreshAttemptMs = nowMs;
    const warm = await advanceCatalogRefreshStep(env);
    if (warm.ok && warm.completed && _memBlCatalog) {
      return { catalog: _memBlCatalog, stale: false, warming: warm };
    }
    return { catalog: null, stale: false, warming: warm, error: warm.ok ? 'catalog_warming' : warm.error };
  }

  return { catalog: null, stale: false, error: 'catalog_unavailable' };
}

function validateStepUpBlAgainstCatalog(run, ranking, catalog) {
  if (!ranking || String(ranking.rule_type || '') !== 'stepup') {
    return null;
  }
  const cfg = parseRuleConfig(ranking);
  if (String(cfg.star_source || '').toLowerCase() !== 'beatleader') {
    return null;
  }
  if (!catalog || !catalog.lookupMap) {
    return {
      status: 503,
      body: {
        ok: false,
        saved: false,
        reason: 'catalog_unavailable',
        error: 'BeatLeader Rankedカタログを取得できないため、BLステップアップの記録検証を実行できませんでした。時間をおいて再試行してください。',
      },
    };
  }
  const steps = Array.isArray(cfg.steps) ? cfg.steps : [];
  const starTolerance = Number.isFinite(Number(cfg.star_tolerance)) ? Number(cfg.star_tolerance) : 0.02;

  for (let i = 0; i < run.songs.length; i++) {
    const s = run.songs[i];
    const key = `${s.song_hash}|${s.characteristic}|${s.difficulty}`;
    const catStars = catalog.lookupMap.get(key);
    if (catStars === undefined) {
      return {
        status: 400,
        body: {
          ok: false,
          saved: false,
          reason: 'unranked_difficulty',
          error: `Song at index ${i} (${s.song_name} [${s.characteristic}/${s.difficulty}]) is not BeatLeader Ranked`,
        },
      };
    }
    if (Math.abs(s.stars - catStars) > starTolerance + 1e-6) {
      return {
        status: 400,
        body: {
          ok: false,
          saved: false,
          reason: 'star_mismatch',
          error: `Song at index ${i} stars mismatch (declared ${s.stars}, catalog ${catStars})`,
        },
      };
    }
    const stepDef = steps[i];
    if (stepDef) {
      const expectedBand = Number(stepDef.band) || i + 1;
      const minStars = stepDef.min_stars !== undefined && stepDef.min_stars !== null ? Number(stepDef.min_stars) : 0;
      const maxStars = stepDef.max_stars !== undefined && stepDef.max_stars !== null ? Number(stepDef.max_stars) : null;
      if (minStars <= 0.05) {
        if (!(catStars > 0)) {
          return {
            status: 400,
            body: {
              ok: false,
              saved: false,
              reason: 'catalog_band_mismatch',
              error: `Song at index ${i} catalog stars (${catStars}) out of step ${expectedBand} band`,
            },
          };
        }
      } else if (catStars < minStars - starTolerance) {
        return {
          status: 400,
          body: {
            ok: false,
            saved: false,
            reason: 'catalog_band_mismatch',
            error: `Song at index ${i} catalog stars (${catStars}) below step ${expectedBand} minimum (${minStars})`,
          },
        };
      }
      if (maxStars !== null && Number.isFinite(maxStars) && catStars >= maxStars + starTolerance) {
        return {
          status: 400,
          body: {
            ok: false,
            saved: false,
            reason: 'catalog_band_mismatch',
            error: `Song at index ${i} catalog stars (${catStars}) above step ${expectedBand} maximum (${maxStars})`,
          },
        };
      }
    }
  }
  return null;
}

async function handleGetBlRankedCatalog(env, ctx) {
  const loaded = await loadBlRankedCatalog(env, ctx, { allowWarmStep: true });
  if (!loaded.catalog) {
    return jsonResponse(
      {
        ok: false,
        reason: 'catalog_unavailable',
        warming: loaded.warming || null,
        error: 'BeatLeader Rankedカタログを現在取得できません',
      },
      503
    );
  }
  const bodyJson = loaded.stale
    ? loaded.catalog.rawJson.replace('"stale":false,', '"stale":true,')
    : loaded.catalog.rawJson;
  return new Response(bodyJson, {
    status: 200,
    headers: {
      'Content-Type': 'application/json; charset=utf-8',
      'Cache-Control': 'public, max-age=300',
      'X-Catalog-Stale': loaded.stale ? 'true' : 'false',
      'X-Catalog-Count': String(loaded.catalog.parsed?.difficulty_count || 0),
      ...CORS_HEADERS,
    },
  });
}

async function handleAdminRefreshBlCatalog(url, env) {
  const forceReset = url.searchParams.get('reset') === '1' || url.searchParams.get('reset') === 'true';
  const result = await advanceCatalogRefreshStep(env, { forceReset });
  return jsonResponse(result, result.ok ? 200 : 500);
}

async function handleSubmitRun(request, env, ctx) {
  let body;
  try {
    body = await request.json();
  } catch {
    return jsonResponse({ ok: false, error: 'Malformed JSON body' }, 400);
  }

  if (!body || typeof body !== 'object') {
    return jsonResponse({ ok: false, error: 'Invalid JSON payload' }, 400);
  }

  const mode = String(body.mode || '').trim();
  const ranking = await getRankingBySlug(env, mode);
  if (!ranking) {
    return jsonResponse({ ok: false, error: 'Invalid mode' }, 400);
  }

  // Lifecycle, period, and min_mod_version gates BEFORE any DB writes
  const rejection = evaluateSubmissionWindow(ranking, body, Date.now());
  if (rejection) {
    return jsonResponse(rejection, 200);
  }

  const validated = validateAndNormalizePayload(body, ranking);
  if (validated.error) {
    return jsonResponse({ ok: false, error: validated.error }, 400);
  }
  const run = validated.data;

  // Authoritative BeatLeader Ranked catalog validation for stepup_bl (fail-closed)
  const rankingCfg = parseRuleConfig(ranking);
  if (String(ranking.rule_type || '') === 'stepup' && String(rankingCfg.star_source || '').toLowerCase() === 'beatleader') {
    const loadedCatalog = await loadBlRankedCatalog(env, ctx, { allowWarmStep: false });
    const catalogError = validateStepUpBlAgainstCatalog(run, ranking, loadedCatalog.catalog);
    if (catalogError) {
      return jsonResponse(catalogError.body, catalogError.status);
    }
  }

  const ipHash = await computeIpHash(request, env);

  // Best-effort cleanup of stale rate-limit windows
  await env.DB.prepare("DELETE FROM rate_limit_events WHERE created_at < strftime('%Y-%m-%dT%H:%M:%fZ', 'now', '-2 hours')").run();

  // IP ban check (silent drop)
  const bannedIp = await env.DB.prepare('SELECT ip_hash FROM banned_ips WHERE ip_hash = ? LIMIT 1').bind(ipHash).first();
  if (bannedIp) {
    return jsonResponse({
      ok: true,
      saved: false,
      is_new_best: false,
      reason: 'ignored',
      display_name: run.platformUserName || run.playerId,
      rank: 0,
      total_players: 0,
    });
  }

  // Player ban check
  const bannedPlayer = await env.DB.prepare('SELECT shadowban FROM banned_players WHERE player_id = ? LIMIT 1')
    .bind(run.playerId)
    .first();
  if (bannedPlayer) {
    if (Number(bannedPlayer.shadowban) === 1) {
      return jsonResponse({
        ok: true,
        saved: false,
        is_new_best: false,
        reason: 'saved_history',
        display_name: run.platformUserName || run.playerId,
        rank: 0,
        total_players: 0,
      });
    }
    return jsonResponse({ ok: false, error: 'Player is banned' }, 403);
  }

  // Duplicate guard
  const dup = await env.DB.prepare(
    'SELECT id FROM runs WHERE player_id = ? AND mode = ? AND played_at = ? AND cleared_count = ? AND total_score = ? AND COALESCE(hidden, 0) = 0 LIMIT 1'
  )
    .bind(run.playerId, run.mode, run.playedAt, run.clearedCount, run.totalScore)
    .first();
  if (dup) {
    const rankInfo = await getPlayerModeRank(env, run.mode, run.playerId);
    const player = await env.DB.prepare('SELECT display_name FROM players WHERE player_id = ?').bind(run.playerId).first();
    return jsonResponse({
      ok: true,
      saved: false,
      is_new_best: false,
      reason: 'duplicate_run',
      run_id: dup.id,
      display_name: player?.display_name || run.platformUserName,
      ...rankInfo,
    });
  }

  // IP rate limit: max 15 uploads per 10 minutes per IP
  const recentIpRow = await env.DB.prepare(
    "SELECT COUNT(*) AS cnt FROM rate_limit_events WHERE ip_hash = ? AND created_at >= strftime('%Y-%m-%dT%H:%M:%fZ', 'now', '-10 minutes')"
  )
    .bind(ipHash)
    .first();
  if (Number(recentIpRow?.cnt || 0) >= 15) {
    return jsonResponse({ ok: false, error: 'IP rate limit exceeded; please try again shortly.' }, 429);
  }

  // Multi-ID spam limit: max 3 other player_ids from the same IP in 60 minutes
  const distinctIdRow = await env.DB.prepare(
    "SELECT COUNT(DISTINCT player_id) AS cnt FROM rate_limit_events WHERE ip_hash = ? AND player_id != ? AND created_at >= strftime('%Y-%m-%dT%H:%M:%fZ', 'now', '-60 minutes')"
  )
    .bind(ipHash, run.playerId)
    .first();
  if (Number(distinctIdRow?.cnt || 0) >= 3) {
    return jsonResponse({ ok: false, error: 'Too many distinct player IDs from this IP.' }, 429);
  }

  // Player rate limit: max 15 uploads per 10 minutes per player_id
  const recentPlayerRow = await env.DB.prepare(
    "SELECT COUNT(*) AS cnt FROM runs WHERE player_id = ? AND created_at >= strftime('%Y-%m-%dT%H:%M:%fZ', 'now', '-10 minutes')"
  )
    .bind(run.playerId)
    .first();
  if (Number(recentPlayerRow?.cnt || 0) >= 15) {
    return jsonResponse({ ok: false, error: 'Rate limit exceeded; please try again shortly.' }, 429);
  }

  await env.DB.prepare('INSERT INTO rate_limit_events (ip_hash, player_id) VALUES (?, ?)').bind(ipHash, run.playerId).run();

  const profile = await resolvePlayerProfile(env, run.playerId, run.platformUserName);
  const nowIso = new Date().toISOString();

  await env.DB.prepare(`
    INSERT INTO players (player_id, display_name, avatar_url, profile_source, profile_url, platform_user_name, profile_updated_at)
    VALUES (?, ?, ?, ?, ?, ?, ?)
    ON CONFLICT(player_id) DO UPDATE SET
      display_name = excluded.display_name,
      avatar_url = excluded.avatar_url,
      profile_source = excluded.profile_source,
      profile_url = excluded.profile_url,
      platform_user_name = excluded.platform_user_name,
      profile_updated_at = excluded.profile_updated_at
  `)
    .bind(
      run.playerId,
      profile.display_name,
      profile.avatar_url || '',
      profile.profile_source || 'platform',
      profile.profile_url || '',
      run.platformUserName,
      nowIso
    )
    .run();

  const existingBest = await env.DB.prepare(
    'SELECT id, cleared_count, total_score FROM runs WHERE player_id = ? AND mode = ? AND COALESCE(hidden, 0) = 0 ORDER BY cleared_count DESC, total_score DESC, played_at ASC LIMIT 1'
  )
    .bind(run.playerId, run.mode)
    .first();

  const isNewBest = isBetterRun(run.clearedCount, run.totalScore, existingBest);

  if (run.endReason === 'close_lid' && !isNewBest) {
    const rankInfo = await getPlayerModeRank(env, run.mode, run.playerId);
    return jsonResponse({
      ok: true,
      saved: false,
      is_new_best: false,
      reason: 'skipped_not_new_best',
      display_name: profile.display_name,
      ...rankInfo,
    });
  }

  const inserted = await env.DB.prepare(`
    INSERT INTO runs (player_id, mode, played_at, total_play_seconds, end_reason, cleared_count, total_score, mod_version, game_version, hidden, submit_ip_hash, rule_version)
    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, 0, ?, ?)
    RETURNING id
  `)
    .bind(
      run.playerId,
      run.mode,
      run.playedAt,
      run.totalPlaySeconds,
      run.endReason,
      run.clearedCount,
      run.totalScore,
      run.modVersion,
      run.gameVersion,
      ipHash,
      run.ruleVersion
    )
    .first();

  const runId = inserted?.id;
  if (!runId) {
    return jsonResponse({ ok: false, error: 'Failed to insert run' }, 500);
  }

  const songInsertStmt = env.DB.prepare(`
    INSERT INTO run_songs (run_id, song_order, song_hash, song_name, difficulty, characteristic, score, accuracy_percent, cleared, stars, step_band)
    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
  `);
  const songBatch = run.songs.map((s) =>
    songInsertStmt.bind(
      runId,
      s.song_order,
      s.song_hash,
      s.song_name,
      s.difficulty,
      s.characteristic,
      s.score,
      s.accuracy_percent,
      s.cleared,
      s.stars,
      s.step_band
    )
  );
  await env.DB.batch(songBatch);

  if (isSteamId64(run.playerId) && ctx && typeof ctx.waitUntil === 'function') {
    ctx.waitUntil(resolveRunReplays(env, runId, { source: 'submit' }).catch(() => null));
  }

  const rankInfo = await getPlayerModeRank(env, run.mode, run.playerId);
  return jsonResponse({
    ok: true,
    saved: true,
    run_id: runId,
    is_new_best: isNewBest,
    reason: isNewBest ? 'new_best' : 'saved_history',
    display_name: profile.display_name,
    ...rankInfo,
  });
}

async function handleGetRankings(env) {
  const nowMs = Date.now();
  const rowsRes = await env.DB.prepare(
    "SELECT * FROM rankings WHERE status NOT IN ('draft', 'hidden') ORDER BY sort_order ASC, slug ASC"
  ).all();
  const rows = rowsRes.results || [];

  const countsRes = await env.DB.prepare(`
    SELECT
      r.mode,
      COUNT(DISTINCT r.player_id) AS player_count,
      COUNT(*) AS run_count
    FROM runs r
    WHERE COALESCE(r.hidden, 0) = 0
      AND r.player_id NOT IN (SELECT player_id FROM banned_players)
    GROUP BY r.mode
  `).all();

  const topRes = await env.DB.prepare(`
    WITH best_per_player AS (
      SELECT
        r.mode,
        r.player_id,
        r.cleared_count,
        r.total_score,
        r.played_at,
        ROW_NUMBER() OVER (
          PARTITION BY r.mode, r.player_id
          ORDER BY r.cleared_count DESC, r.total_score DESC, r.played_at ASC
        ) AS prn
      FROM runs r
      WHERE COALESCE(r.hidden, 0) = 0
        AND r.player_id NOT IN (SELECT player_id FROM banned_players)
    ),
    ranked AS (
      SELECT
        b.mode,
        b.cleared_count,
        b.total_score,
        p.display_name,
        ROW_NUMBER() OVER (
          PARTITION BY b.mode
          ORDER BY b.cleared_count DESC, b.total_score DESC, b.played_at ASC
        ) AS rn
      FROM best_per_player b
      JOIN players p ON p.player_id = b.player_id
      WHERE b.prn = 1
    )
    SELECT mode, display_name, cleared_count, total_score
    FROM ranked
    WHERE rn = 1
  `).all();

  const statsMap = new Map();
  for (const c of countsRes.results || []) {
    statsMap.set(c.mode, {
      player_count: Number(c.player_count) || 0,
      run_count: Number(c.run_count) || 0,
      top_entry: null,
    });
  }
  for (const t of topRes.results || []) {
    const entry = statsMap.get(t.mode) || { player_count: 0, run_count: 0, top_entry: null };
    entry.top_entry = {
      display_name: t.display_name,
      cleared_count: Number(t.cleared_count) || 0,
      total_score: Number(t.total_score) || 0,
    };
    statsMap.set(t.mode, entry);
  }

  const rankings = rows.map((row) =>
    formatRankingForApi(row, statsMap.get(row.slug) || { player_count: 0, run_count: 0, top_entry: null }, nowMs)
  );

  return jsonResponse({
    ok: true,
    server_time: new Date(nowMs).toISOString(),
    rankings,
  });
}

async function handleGetLeaderboard(url, env, ctx) {
  const mode = String(url.searchParams.get('mode') || 'unconditional').trim();
  const ranking = await getRankingBySlug(env, mode);
  if (!ranking) {
    return jsonResponse({ ok: false, error: 'Invalid mode' }, 400);
  }
  if (ranking.status === 'draft' || ranking.status === 'hidden') {
    return jsonResponse({ ok: false, error: 'Ranking not found' }, 404);
  }

  const limit = Math.max(1, Math.min(200, Math.floor(Number(url.searchParams.get('limit')) || 100)));
  const res = await env.DB.prepare(`
    WITH scoped AS (
      SELECT
        r.*,
        COUNT(*) OVER (PARTITION BY r.player_id) AS run_count,
        ROW_NUMBER() OVER (
          PARTITION BY r.player_id
          ORDER BY r.cleared_count DESC, r.total_score DESC, r.played_at ASC
        ) AS rn
      FROM runs r
      WHERE r.mode = ?
        AND COALESCE(r.hidden, 0) = 0
        AND r.player_id NOT IN (SELECT player_id FROM banned_players)
    ),
    best AS (
      SELECT * FROM scoped WHERE rn = 1
    ),
    last_songs AS (
      SELECT
        rs.run_id,
        rs.song_order,
        rs.song_name,
        rs.cleared,
        rs.ss_score_id,
        rs.bl_score_id,
        rs.ss_replay_state,
        rs.bl_replay_state,
        rs.replay_checked_at,
        rs.replay_attempts,
        ROW_NUMBER() OVER (
          PARTITION BY rs.run_id
          ORDER BY rs.song_order DESC, rs.id DESC
        ) AS lrn
      FROM run_songs rs
      WHERE rs.run_id IN (SELECT id FROM best)
    )
    SELECT
      s.id AS run_id,
      s.player_id,
      p.display_name,
      p.avatar_url,
      p.profile_source,
      p.profile_url,
      s.mode,
      s.played_at,
      s.total_play_seconds,
      s.end_reason,
      s.cleared_count,
      s.total_score,
      s.run_count,
      (SELECT COUNT(*) FROM run_songs rs WHERE rs.run_id = s.id) AS total_songs_count,
      ls.song_order AS last_song_order,
      ls.song_name AS last_song_name,
      ls.cleared AS last_song_cleared,
      ls.ss_score_id AS last_song_ss_score_id,
      ls.bl_score_id AS last_song_bl_score_id,
      ls.ss_replay_state AS last_song_ss_replay_state,
      ls.bl_replay_state AS last_song_bl_replay_state,
      ls.replay_checked_at AS last_song_replay_checked_at,
      ls.replay_attempts AS last_song_replay_attempts
    FROM best s
    JOIN players p ON p.player_id = s.player_id
    LEFT JOIN last_songs ls ON ls.run_id = s.id AND ls.lrn = 1
    ORDER BY s.cleared_count DESC, s.total_score DESC, s.played_at ASC
    LIMIT ?
  `)
    .bind(mode, limit)
    .all();

  const nowMs = Date.now();
  const rows = res.results || [];
  const bgRunIds = [];
  const entries = rows.map((row, index) => {
    const rawSsId = row.last_song_ss_score_id !== null && row.last_song_ss_score_id !== undefined
      ? String(row.last_song_ss_score_id).trim()
      : '';
    const ssScoreId = NUMERIC_ID_REGEX.test(rawSsId) ? rawSsId : null;
    const rawBlId = row.last_song_bl_score_id !== null && row.last_song_bl_score_id !== undefined
      ? String(row.last_song_bl_score_id).trim()
      : '';
    const blScoreId = NUMERIC_ID_REGEX.test(rawBlId) ? rawBlId : null;

    const hasLastSong = row.last_song_order !== null && row.last_song_order !== undefined;
    if (
      hasLastSong &&
      bgRunIds.length < LEADERBOARD_BG_RESOLVE_MAX_RUNS &&
      isSteamId64(row.player_id) &&
      !_inflightReplayResolves.has(Number(row.run_id))
    ) {
      const act = computeSongNeedsAction(
        {
          cleared: row.last_song_cleared,
          ss_score_id: ssScoreId,
          bl_score_id: blScoreId,
          ss_replay_state: row.last_song_ss_replay_state,
          bl_replay_state: row.last_song_bl_replay_state,
          replay_checked_at: row.last_song_replay_checked_at,
          replay_attempts: row.last_song_replay_attempts,
        },
        nowMs
      );
      if (act.ssPendingDue || act.blPendingDue || act.ssRecheckDue || act.blRecheckDue) {
        bgRunIds.push(Number(row.run_id));
      }
    }

    return {
      rank: index + 1,
      run_id: row.run_id,
      player_id: row.player_id,
      display_name: row.display_name,
      avatar_url: row.avatar_url,
      profile_source: row.profile_source,
      profile_url: row.profile_url,
      mode: row.mode,
      played_at: row.played_at,
      total_play_seconds: row.total_play_seconds,
      end_reason: row.end_reason,
      cleared_count: row.cleared_count,
      total_score: row.total_score,
      run_count: row.run_count,
      total_songs_count: row.total_songs_count,
      last_song_order: hasLastSong ? Number(row.last_song_order) : null,
      last_song_name: row.last_song_name || null,
      last_song_ss_score_id: ssScoreId,
      last_song_bl_score_id: blScoreId,
      last_song_ss_replay_url: buildSsReplayUrl(ssScoreId),
      last_song_bl_replay_url: buildBlReplayUrl(blScoreId),
    };
  });

  if (bgRunIds.length > 0 && ctx && typeof ctx.waitUntil === 'function') {
    const lastBgMs = _leaderboardBgCooldown.get(mode) || 0;
    if (nowMs - lastBgMs >= LEADERBOARD_BG_RESOLVE_COOLDOWN_MS) {
      _leaderboardBgCooldown.set(mode, nowMs);
      ctx.waitUntil((async () => {
        for (const runId of bgRunIds) {
          try {
            const resolveRes = await resolveRunReplays(env, runId, { source: 'leaderboard' });
            if (resolveRes?.degraded) break;
          } catch {
            break;
          }
        }
      })());
    }
  }

  const formattedRanking = formatRankingForApi(ranking, null, nowMs);

  return jsonResponse({
    ok: true,
    mode,
    mode_label: ranking.title,
    frozen: formattedRanking.effective_status === 'frozen' || formattedRanking.effective_status === 'ended',
    effective_status: formattedRanking.effective_status,
    is_archived: formattedRanking.is_archived,
    ranking: formattedRanking,
    total_players: entries.length,
    entries,
  });
}

function isSteamId64(playerId) {
  return STEAM_ID64_REGEX.test(String(playerId || '').trim());
}

function buildSsReplayUrl(scoreId) {
  const s = String(scoreId ?? '').trim();
  return NUMERIC_ID_REGEX.test(s) ? `https://watch.scoresaber.com/?scoreId=${s}` : null;
}

function buildBlReplayUrl(scoreId) {
  const s = String(scoreId ?? '').trim();
  return NUMERIC_ID_REGEX.test(s) ? `https://replay.beatleader.com/?scoreId=${s}` : null;
}

function mapSsDifficulty(diffObj) {
  const num = Number(diffObj?.difficulty);
  if (num === 1) return 'Easy';
  if (num === 3) return 'Normal';
  if (num === 5) return 'Hard';
  if (num === 7) return 'Expert';
  if (num === 9) return 'ExpertPlus';
  const raw = String(diffObj?.rawDifficulty || '');
  const m = raw.match(/^_?(Easy|Normal|Hard|ExpertPlus|Expert\+?|Expert)(?:_|$)/i);
  if (m) return normalizeDiffName(m[1]);
  return normalizeDiffName(diffObj?.difficultyName || raw);
}

function mapSsCharacteristic(gameMode) {
  const s = String(gameMode || '').trim();
  const stripped = s.replace(/^Solo/i, '');
  return normalizeCharacteristic(stripped || 'Standard');
}

function computeRunReplayWindow(run) {
  const playedAtMs = parseIsoMs(run?.played_at);
  const createdAtMs = parseIsoMs(run?.created_at);
  const totalPlaySec = Math.max(0, Number(run?.total_play_seconds) || 0);
  const baseMs = playedAtMs !== null ? playedAtMs : createdAtMs !== null ? createdAtMs - totalPlaySec * 1000 : Date.now();
  const durationEndMs = baseMs + totalPlaySec * 1000;
  const runEndMs =
    createdAtMs !== null && createdAtMs >= baseMs && createdAtMs - baseMs <= 24 * 60 * 60 * 1000
      ? Math.max(durationEndMs, createdAtMs)
      : durationEndMs;
  return {
    windowStartMs: baseMs - REPLAY_WINDOW_BEFORE_MS,
    windowEndMs: runEndMs + REPLAY_WINDOW_AFTER_MS,
    runEndMs,
  };
}

function makeReplayMatchKey(hash, difficulty, characteristic, score) {
  return `${String(hash || '').trim().toUpperCase()}|${normalizeDiffName(difficulty)}|${normalizeCharacteristic(characteristic)}|${Math.floor(Number(score) || 0)}`;
}

function formatSongWithReplays(row) {
  const ssScoreId = row?.ss_score_id !== null && row?.ss_score_id !== undefined && String(row.ss_score_id).trim() !== ''
    ? String(row.ss_score_id).trim()
    : null;
  const blScoreId = row?.bl_score_id !== null && row?.bl_score_id !== undefined && String(row.bl_score_id).trim() !== ''
    ? String(row.bl_score_id).trim()
    : null;
  return {
    song_order: row.song_order,
    song_hash: row.song_hash,
    song_name: row.song_name,
    difficulty: row.difficulty,
    characteristic: row.characteristic,
    score: row.score,
    accuracy_percent: row.accuracy_percent,
    cleared: row.cleared,
    stars: row.stars,
    step_band: row.step_band,
    ss_score_id: ssScoreId,
    bl_score_id: blScoreId,
    ss_replay_url: buildSsReplayUrl(ssScoreId),
    bl_replay_url: buildBlReplayUrl(blScoreId),
    ss_replay_state: row.ss_replay_state || 'pending',
    bl_replay_state: row.bl_replay_state || 'pending',
    replay_checked_at: row.replay_checked_at || null,
    replay_resolved_at: row.replay_resolved_at || null,
    replay_attempts: Number(row.replay_attempts) || 0,
  };
}

function computeSongNeedsAction(song, nowMs = Date.now()) {
  const attempts = Number(song?.replay_attempts) || 0;
  const checkedMs = parseIsoMs(song?.replay_checked_at);
  const backoff = REPLAY_RETRY_BACKOFF_MS[Math.min(attempts, REPLAY_RETRY_BACKOFF_MS.length - 1)] || 0;
  const cooldownPassed = attempts === 0 || checkedMs === null || nowMs - checkedMs >= backoff;

  const ssState = String(song?.ss_replay_state || 'pending');
  const blState = String(song?.bl_replay_state || 'pending');
  const isCleared = Number(song?.cleared) === 1;

  const ssPendingDue = ssState === 'pending' && attempts < REPLAY_MAX_ATTEMPTS && cooldownPassed;
  const blPendingDue = blState === 'pending' && isCleared && attempts < REPLAY_MAX_ATTEMPTS && cooldownPassed;

  const ssRecheckDue =
    ssState === 'found' &&
    Boolean(song?.ss_score_id) &&
    checkedMs !== null &&
    nowMs - checkedMs >= REPLAY_RECHECK_TTL_MS;
  const blRecheckDue =
    blState === 'found' &&
    Boolean(song?.bl_score_id) &&
    checkedMs !== null &&
    nowMs - checkedMs >= REPLAY_RECHECK_TTL_MS;

  return { ssPendingDue, blPendingDue, ssRecheckDue, blRecheckDue };
}

function runNeedsReplayResolution(run, songs, nowMs = Date.now()) {
  if (!run || !isSteamId64(run.player_id) || !Array.isArray(songs) || songs.length === 0) {
    return false;
  }
  for (const song of songs) {
    const a = computeSongNeedsAction(song, nowMs);
    if (a.ssPendingDue || a.blPendingDue || a.ssRecheckDue || a.blRecheckDue) {
      return true;
    }
  }
  return false;
}

async function fetchReplayApiJson(url, timeoutMs = REPLAY_FETCH_TIMEOUT_MS) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  try {
    const res = await fetch(url, {
      signal: controller.signal,
      headers: {
        'User-Agent': `BeatWanko-Leaderboard/${API_VERSION} (+https://github.com/wacky-arch/BeatWanko)`,
        Accept: 'application/json',
      },
    });
    if (res.status === 404) {
      return { ok: false, status: 404, notFound: true, rateLimited: false, data: null };
    }
    if (res.status === 429) {
      return { ok: false, status: 429, notFound: false, rateLimited: true, error: 'HTTP 429', data: null };
    }
    if (!res.ok) {
      return { ok: false, status: res.status, notFound: false, rateLimited: false, error: `HTTP ${res.status}`, data: null };
    }
    const data = await res.json();
    return { ok: true, status: res.status, notFound: false, rateLimited: false, data };
  } catch (err) {
    return { ok: false, status: 0, notFound: false, rateLimited: false, error: err?.message || 'fetch failed', data: null };
  } finally {
    clearTimeout(timer);
  }
}

async function fetchScoreSaberWindowScores(playerId, windowStartMs, windowEndMs) {
  const matches = [];
  let apiCalls = 0;
  let reachedBeforeWindow = false;
  let error = false;
  let rateLimited = false;

  for (let page = 1; page <= REPLAY_SS_MAX_PAGES; page++) {
    const url = `https://scoresaber.com/api/v2/players/${encodeURIComponent(playerId)}/scores?personalBest=all&sort=recent&limit=100&page=${page}`;
    apiCalls++;
    const res = await fetchReplayApiJson(url);
    if (!res.ok) {
      if (res.notFound) {
        reachedBeforeWindow = true;
        break;
      }
      error = true;
      rateLimited = Boolean(res.rateLimited);
      break;
    }

    const items = Array.isArray(res.data?.data) ? res.data.data : [];
    const totalPages = Number(res.data?.metadata?.totalPages) || 0;
    if (items.length === 0) {
      reachedBeforeWindow = true;
      break;
    }

    for (const item of items) {
      const scoreObj = item?.score;
      const lbObj = item?.leaderboard;
      if (!scoreObj || !lbObj) continue;
      const timeMs = parseIsoMs(scoreObj.createdAt);
      if (timeMs === null) continue;
      if (timeMs < windowStartMs) {
        reachedBeforeWindow = true;
        continue;
      }
      if (timeMs > windowEndMs) continue;

      const hash = String(lbObj.map?.hash || '').trim().toUpperCase();
      const scoreId = scoreObj.id !== undefined && scoreObj.id !== null ? String(scoreObj.id).trim() : '';
      const rawScore = Number(scoreObj.unmodifiedScore);
      if (!/^[0-9A-F]{40}$/.test(hash) || !NUMERIC_ID_REGEX.test(scoreId) || !Number.isFinite(rawScore)) {
        continue;
      }
      matches.push({
        hash,
        difficulty: mapSsDifficulty(lbObj.difficulty),
        characteristic: mapSsCharacteristic(lbObj.difficulty?.gameMode),
        baseScore: Math.floor(rawScore),
        scoreId,
        hasReplay: Boolean(scoreObj.hasReplay),
        playOutcome: String(scoreObj.playOutcome || '').trim().toUpperCase(),
        timeMs,
      });
    }

    if (reachedBeforeWindow || items.length < 100 || (totalPages > 0 && page >= totalPages)) {
      if (items.length < 100 || (totalPages > 0 && page >= totalPages)) {
        reachedBeforeWindow = true;
      }
      break;
    }
  }

  return { apiCalls, error, rateLimited, reachedBeforeWindow, matches };
}

async function fetchBeatLeaderWindowScores(playerId, windowStartMs, windowEndMs) {
  const matches = [];
  let apiCalls = 0;
  let error = false;
  let rateLimited = false;

  const timeFrom = Math.floor(windowStartMs / 1000);
  const timeTo = Math.ceil(windowEndMs / 1000);

  for (let page = 1; page <= REPLAY_BL_MAX_PAGES; page++) {
    const url = `https://api.beatleader.com/player/${encodeURIComponent(playerId)}/scores?count=100&page=${page}&sortBy=date&order=desc&time_from=${timeFrom}&time_to=${timeTo}`;
    apiCalls++;
    const res = await fetchReplayApiJson(url);
    if (!res.ok) {
      if (res.notFound) {
        break;
      }
      error = true;
      rateLimited = Boolean(res.rateLimited);
      break;
    }

    const items = Array.isArray(res.data?.data) ? res.data.data : [];
    const total = Number(res.data?.metadata?.total) || 0;
    if (items.length === 0) break;

    for (const item of items) {
      const rawTs = Number(item?.timeset);
      const rawTp = Number(item?.timepost);
      const unixSec = Number.isFinite(rawTs) && rawTs > 0 ? rawTs : (Number.isFinite(rawTp) && rawTp > 0 ? rawTp : 0);
      if (unixSec <= 0) continue;
      const timeMs = unixSec * 1000;
      if (timeMs < windowStartMs || timeMs > windowEndMs) continue;

      const hash = String(item?.leaderboard?.song?.hash || '').trim().toUpperCase();
      const scoreId = item?.id !== undefined && item?.id !== null ? String(item.id).trim() : '';
      const rawScore = Number(item?.baseScore);
      if (!/^[0-9A-F]{40}$/.test(hash) || !NUMERIC_ID_REGEX.test(scoreId) || !Number.isFinite(rawScore)) {
        continue;
      }
      const replayStr = typeof item?.replay === 'string' ? item.replay.trim() : '';
      matches.push({
        hash,
        difficulty: normalizeDiffName(item?.leaderboard?.difficulty?.difficultyName),
        characteristic: normalizeCharacteristic(item?.leaderboard?.difficulty?.modeName),
        baseScore: Math.floor(rawScore),
        scoreId,
        hasReplay: replayStr.length > 0,
        timeMs,
      });
    }

    if (items.length < 100 || (total > 0 && page * 100 >= total)) {
      break;
    }
  }

  return { apiCalls, error, rateLimited, matches };
}

async function resolveRunReplays(env, runId, options = {}) {
  const id = Math.floor(Number(runId));
  if (!Number.isFinite(id) || id <= 0) {
    return null;
  }

  if (_inflightReplayResolves.has(id)) {
    return await _inflightReplayResolves.get(id);
  }

  const workPromise = (async () => {
    const nowMs = Date.now();
    const nowIso = new Date(nowMs).toISOString();

    const run = await env.DB.prepare(
      'SELECT id, player_id, mode, played_at, total_play_seconds, created_at, end_reason, cleared_count, total_score FROM runs WHERE id = ? LIMIT 1'
    )
      .bind(id)
      .first();

    if (!run) {
      return null;
    }

    const songsRes = await env.DB.prepare(
      `SELECT id, song_order, song_hash, song_name, difficulty, characteristic, score, accuracy_percent, cleared, stars, step_band,
              ss_score_id, bl_score_id, ss_replay_state, bl_replay_state, replay_checked_at, replay_resolved_at, replay_attempts
       FROM run_songs
       WHERE run_id = ?
       ORDER BY song_order ASC`
    )
      .bind(id)
      .all();

    const songRows = songsRes.results || [];

    if (!isSteamId64(run.player_id)) {
      return {
        cached: true,
        skipped_non_steam: true,
        in_progress: false,
        degraded: false,
        ss_degraded: false,
        bl_degraded: false,
        ss_api_calls: 0,
        bl_api_calls: 0,
        songs: songRows.map(formatSongWithReplays),
      };
    }

    const actions = songRows.map((row) => computeSongNeedsAction(row, nowMs));
    const needSsPending = actions.some((a) => a.ssPendingDue);
    const needBlPending = actions.some((a) => a.blPendingDue);
    const needAnyRecheck = actions.some((a) => a.ssRecheckDue || a.blRecheckDue);

    if (!needSsPending && !needBlPending && !needAnyRecheck) {
      return {
        cached: true,
        skipped_non_steam: false,
        in_progress: false,
        degraded: false,
        ss_degraded: false,
        bl_degraded: false,
        ss_api_calls: 0,
        bl_api_calls: 0,
        songs: songRows.map(formatSongWithReplays),
      };
    }

    const kv = env?.BL_CATALOG_KV || null;
    const lockKey = `${REPLAY_LOCK_KV_PREFIX}${id}`;
    let lockAcquired = false;

    if (kv) {
      try {
        const existingLock = await kv.get(lockKey);
        if (existingLock) {
          return {
            cached: true,
            skipped_non_steam: false,
            in_progress: true,
            degraded: false,
            ss_degraded: false,
            bl_degraded: false,
            ss_api_calls: 0,
            bl_api_calls: 0,
            songs: songRows.map(formatSongWithReplays),
          };
        }
        await kv.put(lockKey, nowIso, { expirationTtl: REPLAY_LOCK_TTL_SECONDS });
        lockAcquired = true;
      } catch {
        // Proceed without distributed lock if KV is temporarily unavailable
      }
    }

    try {
      const { windowStartMs, windowEndMs, runEndMs } = computeRunReplayWindow(run);
      const isOldRun = nowMs - runEndMs > REPLAY_OLD_RUN_THRESHOLD_MS;

      let ssApiCalls = 0;
      let blApiCalls = 0;
      let degraded = false;
      let ssDegraded = false;
      let blDegraded = false;

      const [ssRes, blRes] = await Promise.all([
        needSsPending
          ? fetchScoreSaberWindowScores(run.player_id, windowStartMs, windowEndMs)
          : Promise.resolve(null),
        needBlPending
          ? fetchBeatLeaderWindowScores(run.player_id, windowStartMs, windowEndMs)
          : Promise.resolve(null),
      ]);

      if (ssRes) {
        ssApiCalls += ssRes.apiCalls;
        if (ssRes.error) {
          degraded = true;
          ssDegraded = true;
        }
      }
      if (blRes) {
        blApiCalls += blRes.apiCalls;
        if (blRes.error) {
          degraded = true;
          blDegraded = true;
        }
      }

      // Build match lookup maps
      const ssMap = new Map();
      if (ssRes && !ssRes.error) {
        for (const m of ssRes.matches) {
          const key = makeReplayMatchKey(m.hash, m.difficulty, m.characteristic, m.baseScore);
          if (!ssMap.has(key)) ssMap.set(key, []);
          ssMap.get(key).push(m);
        }
      }

      const blMap = new Map();
      if (blRes && !blRes.error) {
        for (const m of blRes.matches) {
          const key = makeReplayMatchKey(m.hash, m.difficulty, m.characteristic, m.baseScore);
          if (!blMap.has(key)) blMap.set(key, []);
          blMap.get(key).push(m);
        }
      }

      const updatedRows = [];
      const dirtyUpdates = [];
      let recheckBudget = REPLAY_RECHECK_BUDGET;

      for (let i = 0; i < songRows.length; i++) {
        const orig = songRows[i];
        const act = actions[i];
        const next = { ...orig };
        let changed = false;
        let attemptedCleanly = false;
        let resolvedNow = false;
        let touchCheckedAt = false;

        const key = makeReplayMatchKey(orig.song_hash, orig.difficulty, orig.characteristic, orig.score);
        const isCleared = Number(orig.cleared) === 1;
        const nextAttempts = (Number(orig.replay_attempts) || 0) + 1;

        // ScoreSaber pending resolution
        if (act.ssPendingDue && ssRes) {
          touchCheckedAt = true;
          changed = true;
          if (!ssRes.error) {
            attemptedCleanly = true;
            const candidates = ssMap.get(key) || [];
            const outcomeFiltered = candidates.filter((c) => {
              if (!c.playOutcome) return true;
              return isCleared ? c.playOutcome === 'CLEAR' : c.playOutcome !== 'CLEAR';
            });
            const best = outcomeFiltered.find((c) => c.hasReplay) || outcomeFiltered[0] || null;
            if (best && best.hasReplay) {
              next.ss_score_id = best.scoreId;
              next.ss_replay_state = 'found';
              resolvedNow = true;
            } else if (best && !best.hasReplay) {
              next.ss_score_id = null;
              next.ss_replay_state = 'no_replay';
            } else if (isOldRun || nextAttempts >= REPLAY_MAX_ATTEMPTS) {
              next.ss_score_id = null;
              next.ss_replay_state = 'none';
            }
          }
        }

        // BeatLeader pending resolution
        if (act.blPendingDue && blRes) {
          touchCheckedAt = true;
          changed = true;
          if (!blRes.error) {
            attemptedCleanly = true;
            const candidates = blMap.get(key) || [];
            const best = candidates.find((c) => c.hasReplay) || candidates[0] || null;
            if (best && best.hasReplay) {
              next.bl_score_id = best.scoreId;
              next.bl_replay_state = 'found';
              resolvedNow = true;
            } else if (best && !best.hasReplay) {
              next.bl_score_id = null;
              next.bl_replay_state = 'no_replay';
            } else if (isOldRun || nextAttempts >= REPLAY_MAX_ATTEMPTS) {
              next.bl_score_id = null;
              next.bl_replay_state = 'none';
            }
          }
        } else if (!isCleared && String(next.bl_replay_state || 'pending') === 'pending') {
          // BeatLeader only stores cleared personal bests; mark fail songs as 'none' without calling BL
          next.bl_score_id = null;
          next.bl_replay_state = 'none';
          changed = true;
          if (touchCheckedAt || act.ssPendingDue) {
            touchCheckedAt = true;
          }
        }

        // ScoreSaber expiration recheck
        if (act.ssRecheckDue && recheckBudget > 0 && next.ss_score_id) {
          recheckBudget--;
          ssApiCalls++;
          const checkRes = await fetchReplayApiJson(`https://scoresaber.com/api/v2/scores/${encodeURIComponent(next.ss_score_id)}`);
          if (checkRes.notFound || (checkRes.ok && !checkRes.data?.score?.hasReplay)) {
            next.ss_score_id = null;
            next.ss_replay_state = 'expired';
            touchCheckedAt = true;
            changed = true;
          } else if (checkRes.ok && checkRes.data?.score?.hasReplay) {
            resolvedNow = true;
            touchCheckedAt = true;
            changed = true;
          } else {
            degraded = true;
            ssDegraded = true;
          }
        }

        // BeatLeader expiration recheck
        if (act.blRecheckDue && recheckBudget > 0 && next.bl_score_id) {
          recheckBudget--;
          blApiCalls++;
          const checkRes = await fetchReplayApiJson(`https://api.beatleader.com/score/${encodeURIComponent(next.bl_score_id)}`);
          const hasBlReplay = Boolean(typeof checkRes.data?.replay === 'string' && checkRes.data.replay.trim().length > 0);
          if (checkRes.notFound || (checkRes.ok && !hasBlReplay)) {
            next.bl_score_id = null;
            next.bl_replay_state = 'expired';
            touchCheckedAt = true;
            changed = true;
          } else if (checkRes.ok && hasBlReplay) {
            resolvedNow = true;
            touchCheckedAt = true;
            changed = true;
          } else {
            degraded = true;
            blDegraded = true;
          }
        }

        if (changed) {
          if (attemptedCleanly) {
            next.replay_attempts = nextAttempts;
          }
          if (touchCheckedAt) {
            next.replay_checked_at = nowIso;
          }
          if (resolvedNow) {
            next.replay_resolved_at = nowIso;
          }
          dirtyUpdates.push(next);
        }

        updatedRows.push(next);
      }

      if (dirtyUpdates.length > 0) {
        const updateStmt = env.DB.prepare(
          `UPDATE run_songs
           SET ss_score_id = ?, bl_score_id = ?, ss_replay_state = ?, bl_replay_state = ?,
               replay_checked_at = ?, replay_resolved_at = ?, replay_attempts = ?
           WHERE id = ?`
        );
        const batch = dirtyUpdates.map((s) =>
          updateStmt.bind(
            s.ss_score_id || null,
            s.bl_score_id || null,
            s.ss_replay_state || 'pending',
            s.bl_replay_state || 'pending',
            s.replay_checked_at || null,
            s.replay_resolved_at || null,
            Number(s.replay_attempts) || 0,
            s.id
          )
        );
        await env.DB.batch(batch);
      }

      return {
        cached: false,
        skipped_non_steam: false,
        in_progress: false,
        degraded,
        ss_degraded: ssDegraded,
        bl_degraded: blDegraded,
        ss_api_calls: ssApiCalls,
        bl_api_calls: blApiCalls,
        songs: updatedRows.map(formatSongWithReplays),
      };
    } finally {
      if (lockAcquired && kv) {
        await kv.delete(lockKey).catch(() => null);
      }
    }
  })();

  _inflightReplayResolves.set(id, workPromise);
  try {
    return await workPromise;
  } finally {
    _inflightReplayResolves.delete(id);
  }
}

async function handleGetRunDetail(runId, env) {
  const id = Math.floor(Number(runId));
  if (!Number.isFinite(id) || id <= 0) {
    return jsonResponse({ ok: false, error: 'Invalid run id' }, 400);
  }

  const run = await env.DB.prepare(`
    SELECT
      r.id, r.player_id, r.mode, r.played_at, r.total_play_seconds, r.end_reason, r.cleared_count, r.total_score, r.mod_version, r.game_version, r.created_at,
      COALESCE(r.rule_version, 1) AS rule_version,
      COALESCE(rk.title, r.mode) AS mode_label,
      p.display_name,
      p.avatar_url,
      p.profile_source,
      p.profile_url
    FROM runs r
    JOIN players p ON p.player_id = r.player_id
    LEFT JOIN rankings rk ON rk.slug = r.mode
    WHERE r.id = ?
      AND COALESCE(r.hidden, 0) = 0
      AND r.player_id NOT IN (SELECT player_id FROM banned_players)
  `)
    .bind(id)
    .first();

  if (!run) {
    return jsonResponse({ ok: false, error: 'Run not found' }, 404);
  }

  const songsRes = await env.DB.prepare(
    `SELECT song_order, song_hash, song_name, difficulty, characteristic, score, accuracy_percent, cleared, stars, step_band,
            ss_score_id, bl_score_id, ss_replay_state, bl_replay_state, replay_checked_at, replay_resolved_at, replay_attempts
     FROM run_songs
     WHERE run_id = ?
     ORDER BY song_order ASC`
  )
    .bind(id)
    .all();

  const songs = (songsRes.results || []).map(formatSongWithReplays);
  const replaysNeedsResolve = runNeedsReplayResolution(run, songs, Date.now());

  return jsonResponse({
    ok: true,
    run,
    songs,
    replays_supported: isSteamId64(run.player_id),
    replays_needs_resolve: replaysNeedsResolve,
  });
}

async function handleGetRunReplays(runId, env) {
  const id = Math.floor(Number(runId));
  if (!Number.isFinite(id) || id <= 0) {
    return jsonResponse({ ok: false, error: 'Invalid run id' }, 400);
  }

  const visible = await env.DB.prepare(`
    SELECT r.id
    FROM runs r
    WHERE r.id = ?
      AND COALESCE(r.hidden, 0) = 0
      AND r.player_id NOT IN (SELECT player_id FROM banned_players)
    LIMIT 1
  `)
    .bind(id)
    .first();

  if (!visible) {
    return jsonResponse({ ok: false, error: 'Run not found' }, 404);
  }

  const result = await resolveRunReplays(env, id, { source: 'api' });
  if (!result) {
    return jsonResponse({ ok: false, error: 'Run not found' }, 404);
  }

  return jsonResponse({
    ok: true,
    run_id: id,
    ...result,
  });
}

async function handleGetPlayerRuns(playerId, url, env) {
  const pid = String(playerId || '').trim();
  const mode = String(url.searchParams.get('mode') || '').trim();
  if (!pid) {
    return jsonResponse({ ok: false, error: 'Missing playerId' }, 400);
  }
  const limit = Math.max(1, Math.min(100, Math.floor(Number(url.searchParams.get('limit')) || 50)));

  const banned = await env.DB.prepare('SELECT player_id FROM banned_players WHERE player_id = ?').bind(pid).first();
  if (banned) {
    return jsonResponse({ ok: false, error: 'Player not found' }, 404);
  }

  const player = await env.DB.prepare(
    'SELECT player_id, display_name, avatar_url, profile_source, profile_url FROM players WHERE player_id = ?'
  )
    .bind(pid)
    .first();
  if (!player) {
    return jsonResponse({ ok: false, error: 'Player not found' }, 404);
  }

  const modeRanking = mode ? await getRankingBySlug(env, mode) : null;
  const filterByMode = Boolean(modeRanking);

  const sql = filterByMode
    ? `SELECT r.id, r.player_id, r.mode, COALESCE(rk.title, r.mode) AS mode_label, r.played_at, r.total_play_seconds, r.end_reason, r.cleared_count, r.total_score, r.mod_version, r.game_version, r.created_at,
       (SELECT COUNT(*) FROM run_songs rs WHERE rs.run_id = r.id) AS total_songs_count
       FROM runs r LEFT JOIN rankings rk ON rk.slug = r.mode
       WHERE r.player_id = ? AND r.mode = ? AND COALESCE(r.hidden, 0) = 0
       ORDER BY r.cleared_count DESC, r.total_score DESC, r.played_at DESC LIMIT ?`
    : `SELECT r.id, r.player_id, r.mode, COALESCE(rk.title, r.mode) AS mode_label, r.played_at, r.total_play_seconds, r.end_reason, r.cleared_count, r.total_score, r.mod_version, r.game_version, r.created_at,
       (SELECT COUNT(*) FROM run_songs rs WHERE rs.run_id = r.id) AS total_songs_count
       FROM runs r LEFT JOIN rankings rk ON rk.slug = r.mode
       WHERE r.player_id = ? AND COALESCE(r.hidden, 0) = 0
       ORDER BY r.played_at DESC LIMIT ?`;

  const runsRes = filterByMode
    ? await env.DB.prepare(sql).bind(pid, mode, limit).all()
    : await env.DB.prepare(sql).bind(pid, limit).all();

  return jsonResponse({
    ok: true,
    player,
    mode: filterByMode ? mode : 'all',
    runs: runsRes.results || [],
  });
}

async function handleGetRunPlaylist(runId, env) {
  const id = Math.floor(Number(runId));
  if (!Number.isFinite(id) || id <= 0) {
    return jsonResponse({ ok: false, error: 'Invalid run id' }, 400);
  }

  const run = await env.DB.prepare(`
    SELECT r.id, r.mode, r.played_at, r.cleared_count, r.total_score, p.display_name, COALESCE(rk.title, r.mode) AS mode_label
    FROM runs r
    JOIN players p ON p.player_id = r.player_id
    LEFT JOIN rankings rk ON rk.slug = r.mode
    WHERE r.id = ?
      AND COALESCE(r.hidden, 0) = 0
      AND r.player_id NOT IN (SELECT player_id FROM banned_players)
  `)
    .bind(id)
    .first();

  if (!run) {
    return jsonResponse({ ok: false, error: 'Run not found' }, 404);
  }

  const songsRes = await env.DB.prepare(
    'SELECT song_order, song_hash, song_name, difficulty, characteristic, cleared FROM run_songs WHERE run_id = ? ORDER BY song_order ASC'
  )
    .bind(id)
    .all();

  const seen = new Set();
  const songs = [];
  for (const s of songsRes.results || []) {
    const hash = String(s.song_hash || '').trim().toUpperCase();
    if (!hash || seen.has(hash)) continue;
    seen.add(hash);
    songs.push({
      hash,
      songName: s.song_name,
      difficulties: [
        {
          characteristic: normalizeCharacteristic(s.characteristic),
          name: normalizeDiffName(s.difficulty),
        },
      ],
    });
  }

  const modeLabel = run.mode_label || run.mode;
  const playlist = {
    playlistTitle: `BeatWanko [${modeLabel}] - ${run.display_name} (${run.cleared_count}杯)`,
    playlistAuthor: 'BeatWanko Leaderboard',
    playlistDescription: `Played on ${run.played_at} | Cleared: ${run.cleared_count} | Total Score: ${run.total_score}`,
    songs,
  };

  const fileName = `beatwanko_${run.mode}_run${run.id}.bplist`;
  return new Response(JSON.stringify(playlist, null, 2), {
    status: 200,
    headers: {
      'Content-Type': 'application/octet-stream',
      'Content-Disposition': `attachment; filename="${fileName}"`,
      'Cache-Control': 'public, max-age=300',
      ...CORS_HEADERS,
    },
  });
}

function validateRuleConfigJson(ruleType, rawConfig) {
  let obj;
  if (rawConfig === undefined) {
    obj = {};
  } else if (typeof rawConfig === 'string') {
    try {
      obj = JSON.parse(rawConfig);
    } catch {
      return { error: 'rule_config_json must be valid JSON' };
    }
  } else if (typeof rawConfig === 'object' && rawConfig !== null && !Array.isArray(rawConfig)) {
    obj = rawConfig;
  } else {
    return { error: 'rule_config must be a JSON object' };
  }

  if (!obj || typeof obj !== 'object' || Array.isArray(obj)) {
    return { error: 'rule_config must be a JSON object' };
  }

  if (ruleType === 'stepup') {
    if (!Array.isArray(obj.steps) || obj.steps.length === 0) {
      return { error: 'rule_config.steps must be a non-empty array for rule_type=stepup' };
    }
    for (let i = 0; i < obj.steps.length; i++) {
      const step = obj.steps[i];
      if (!step || typeof step !== 'object') {
        return { error: `Invalid step definition at index ${i}` };
      }
      const band = Number(step.band);
      if (!Number.isFinite(band) || band <= 0) {
        return { error: `step.band must be a positive number at index ${i}` };
      }
      if (step.min_stars !== undefined && step.min_stars !== null && !Number.isFinite(Number(step.min_stars))) {
        return { error: `step.min_stars must be numeric at index ${i}` };
      }
      if (step.max_stars !== undefined && step.max_stars !== null && !Number.isFinite(Number(step.max_stars))) {
        return { error: `step.max_stars must be numeric or null at index ${i}` };
      }
    }
  }

  return { json: JSON.stringify(obj), obj };
}

function normalizeOptionalIso(value, fieldName) {
  if (value === undefined) return { omitted: true };
  if (value === null || String(value).trim() === '') return { value: null };
  const ms = Date.parse(String(value).trim());
  if (!Number.isFinite(ms)) return { error: `${fieldName} must be a valid ISO 8601 date string or null` };
  return { value: new Date(ms).toISOString() };
}

async function handleAdminListRankings(env) {
  const nowMs = Date.now();
  const rowsRes = await env.DB.prepare('SELECT * FROM rankings ORDER BY sort_order ASC, slug ASC').all();
  return jsonResponse({
    ok: true,
    server_time: new Date(nowMs).toISOString(),
    rankings: (rowsRes.results || []).map((row) => formatRankingForApi(row, null, nowMs)),
  });
}

async function handleAdminCreateRanking(request, env) {
  let body;
  try {
    body = await request.json();
  } catch {
    return jsonResponse({ ok: false, error: 'Invalid JSON body' }, 400);
  }
  if (!body || typeof body !== 'object') {
    return jsonResponse({ ok: false, error: 'Invalid JSON payload' }, 400);
  }

  const slug = String(body.slug || '').trim();
  if (!SLUG_REGEX.test(slug)) {
    return jsonResponse({ ok: false, error: 'Invalid slug (2-64 chars: a-z, 0-9, -, _)' }, 400);
  }
  const existing = await getRankingBySlug(env, slug);
  if (existing) {
    return jsonResponse({ ok: false, error: `Ranking '${slug}' already exists` }, 409);
  }

  const title = String(body.title || '').trim().slice(0, 100);
  if (!title) {
    return jsonResponse({ ok: false, error: 'title is required' }, 400);
  }
  const shortTitle = String(body.short_title || title).trim().slice(0, 40);
  const icon = String(body.icon || '🏆').trim().slice(0, 16) || '🏆';
  const modIcon = String(body.mod_icon || '★').trim().slice(0, 16) || '★';
  const description = String(body.description || '').trim().slice(0, 500);
  const category = String(body.category || 'limited').trim();
  if (!VALID_CATEGORIES.has(category)) {
    return jsonResponse({ ok: false, error: 'Invalid category (permanent|limited)' }, 400);
  }
  const status = String(body.status || 'draft').trim();
  if (!VALID_STATUSES.has(status)) {
    return jsonResponse({ ok: false, error: 'Invalid status (draft|active|frozen|hidden)' }, 400);
  }
  const ruleType = String(body.rule_type || '').trim();
  if (!VALID_RULE_TYPES.has(ruleType)) {
    return jsonResponse({ ok: false, error: 'Invalid rule_type (unconditional|stepup|filter)' }, 400);
  }
  const scorePolicy = String(body.score_policy || 'cups_then_score').trim();
  if (!VALID_SCORE_POLICIES.has(scorePolicy)) {
    return jsonResponse({ ok: false, error: 'Invalid score_policy (cups_then_score)' }, 400);
  }

  const starts = normalizeOptionalIso(body.starts_at, 'starts_at');
  if (starts.error) return jsonResponse({ ok: false, error: starts.error }, 400);
  const ends = normalizeOptionalIso(body.ends_at, 'ends_at');
  if (ends.error) return jsonResponse({ ok: false, error: ends.error }, 400);
  const startsAt = starts.omitted ? null : starts.value;
  const endsAt = ends.omitted ? null : ends.value;
  if (startsAt && endsAt && Date.parse(startsAt) >= Date.parse(endsAt)) {
    return jsonResponse({ ok: false, error: 'starts_at must be earlier than ends_at' }, 400);
  }

  const rawGrace = body.submit_grace_seconds !== undefined ? Number(body.submit_grace_seconds) : DEFAULT_SUBMIT_GRACE_SECONDS;
  if (!Number.isFinite(rawGrace) || rawGrace < 0 || rawGrace > 86400) {
    return jsonResponse({ ok: false, error: 'submit_grace_seconds must be between 0 and 86400' }, 400);
  }
  const submitGraceSeconds = Math.floor(rawGrace);

  const sortOrder = body.sort_order !== undefined ? Math.floor(Number(body.sort_order) || 100) : 100;
  const ruleVersion = body.rule_version !== undefined ? Math.max(1, Math.floor(Number(body.rule_version) || 1)) : 1;
  const minModVersion = String(body.min_mod_version || '1.2.2').trim().slice(0, 24);
  const frozenReason = String(body.frozen_reason || '').trim().slice(0, 300);

  const rawRuleConfig = body.rule_config !== undefined ? body.rule_config : body.rule_config_json;
  const validatedCfg = validateRuleConfigJson(ruleType, rawRuleConfig);
  if (validatedCfg.error) {
    return jsonResponse({ ok: false, error: validatedCfg.error }, 400);
  }

  const nowIso = new Date().toISOString();
  await env.DB.prepare(`
    INSERT INTO rankings (
      slug, title, short_title, icon, mod_icon, description,
      category, status, rule_type, rule_version, rule_config_json,
      score_policy, starts_at, ends_at, submit_grace_seconds,
      sort_order, min_mod_version, frozen_reason, created_at, updated_at
    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
  `)
    .bind(
      slug,
      title,
      shortTitle,
      icon,
      modIcon,
      description,
      category,
      status,
      ruleType,
      ruleVersion,
      validatedCfg.json,
      scorePolicy,
      startsAt,
      endsAt,
      submitGraceSeconds,
      sortOrder,
      minModVersion,
      frozenReason,
      nowIso,
      nowIso
    )
    .run();

  const created = await getRankingBySlug(env, slug);
  return jsonResponse({ ok: true, ranking: formatRankingForApi(created) }, 201);
}

async function handleAdminPatchRanking(slug, request, env) {
  const targetSlug = String(slug || '').trim();
  const existing = await getRankingBySlug(env, targetSlug);
  if (!existing) {
    return jsonResponse({ ok: false, error: 'Ranking not found' }, 404);
  }

  let body;
  try {
    body = await request.json();
  } catch {
    return jsonResponse({ ok: false, error: 'Invalid JSON body' }, 400);
  }
  if (!body || typeof body !== 'object') {
    return jsonResponse({ ok: false, error: 'Invalid JSON payload' }, 400);
  }

  const updates = [];
  const params = [];

  if (body.title !== undefined) {
    const title = String(body.title || '').trim().slice(0, 100);
    if (!title) return jsonResponse({ ok: false, error: 'title cannot be empty' }, 400);
    updates.push('title = ?');
    params.push(title);
  }
  if (body.short_title !== undefined) {
    updates.push('short_title = ?');
    params.push(String(body.short_title || '').trim().slice(0, 40));
  }
  if (body.icon !== undefined) {
    updates.push('icon = ?');
    params.push(String(body.icon || '').trim().slice(0, 16) || '🏆');
  }
  if (body.mod_icon !== undefined) {
    updates.push('mod_icon = ?');
    params.push(String(body.mod_icon || '').trim().slice(0, 16) || '★');
  }
  if (body.description !== undefined) {
    updates.push('description = ?');
    params.push(String(body.description || '').trim().slice(0, 500));
  }
  if (body.category !== undefined) {
    const category = String(body.category || '').trim();
    if (!VALID_CATEGORIES.has(category)) {
      return jsonResponse({ ok: false, error: 'Invalid category (permanent|limited)' }, 400);
    }
    updates.push('category = ?');
    params.push(category);
  }
  if (body.status !== undefined) {
    const status = String(body.status || '').trim();
    if (!VALID_STATUSES.has(status)) {
      return jsonResponse({ ok: false, error: 'Invalid status (draft|active|frozen|hidden)' }, 400);
    }
    updates.push('status = ?');
    params.push(status);
  }
  let nextRuleType = existing.rule_type;
  if (body.rule_type !== undefined) {
    const ruleType = String(body.rule_type || '').trim();
    if (!VALID_RULE_TYPES.has(ruleType)) {
      return jsonResponse({ ok: false, error: 'Invalid rule_type (unconditional|stepup|filter)' }, 400);
    }
    nextRuleType = ruleType;
    updates.push('rule_type = ?');
    params.push(ruleType);
  }
  if (body.score_policy !== undefined) {
    const scorePolicy = String(body.score_policy || '').trim();
    if (!VALID_SCORE_POLICIES.has(scorePolicy)) {
      return jsonResponse({ ok: false, error: 'Invalid score_policy (cups_then_score)' }, 400);
    }
    updates.push('score_policy = ?');
    params.push(scorePolicy);
  }
  if (body.rule_version !== undefined) {
    updates.push('rule_version = ?');
    params.push(Math.max(1, Math.floor(Number(body.rule_version) || 1)));
  }

  let nextStartsAt = existing.starts_at;
  let nextEndsAt = existing.ends_at;
  if (body.starts_at !== undefined) {
    const starts = normalizeOptionalIso(body.starts_at, 'starts_at');
    if (starts.error) return jsonResponse({ ok: false, error: starts.error }, 400);
    nextStartsAt = starts.value;
    updates.push('starts_at = ?');
    params.push(nextStartsAt);
  }
  if (body.ends_at !== undefined) {
    const ends = normalizeOptionalIso(body.ends_at, 'ends_at');
    if (ends.error) return jsonResponse({ ok: false, error: ends.error }, 400);
    nextEndsAt = ends.value;
    updates.push('ends_at = ?');
    params.push(nextEndsAt);
  }
  if (nextStartsAt && nextEndsAt && Date.parse(nextStartsAt) >= Date.parse(nextEndsAt)) {
    return jsonResponse({ ok: false, error: 'starts_at must be earlier than ends_at' }, 400);
  }

  if (body.submit_grace_seconds !== undefined) {
    const rawGrace = Number(body.submit_grace_seconds);
    if (!Number.isFinite(rawGrace) || rawGrace < 0 || rawGrace > 86400) {
      return jsonResponse({ ok: false, error: 'submit_grace_seconds must be between 0 and 86400' }, 400);
    }
    updates.push('submit_grace_seconds = ?');
    params.push(Math.floor(rawGrace));
  }
  if (body.sort_order !== undefined) {
    updates.push('sort_order = ?');
    params.push(Math.floor(Number(body.sort_order) || 100));
  }
  if (body.min_mod_version !== undefined) {
    updates.push('min_mod_version = ?');
    params.push(String(body.min_mod_version || '').trim().slice(0, 24));
  }
  if (body.frozen_reason !== undefined) {
    updates.push('frozen_reason = ?');
    params.push(String(body.frozen_reason || '').trim().slice(0, 300));
  }
  if (body.rule_config !== undefined || body.rule_config_json !== undefined) {
    const rawRuleConfig = body.rule_config !== undefined ? body.rule_config : body.rule_config_json;
    const validatedCfg = validateRuleConfigJson(nextRuleType, rawRuleConfig);
    if (validatedCfg.error) {
      return jsonResponse({ ok: false, error: validatedCfg.error }, 400);
    }
    updates.push('rule_config_json = ?');
    params.push(validatedCfg.json);
  }

  if (updates.length === 0) {
    return jsonResponse({ ok: false, error: 'No fields to update' }, 400);
  }

  updates.push('updated_at = ?');
  params.push(new Date().toISOString());
  params.push(targetSlug);

  await env.DB.prepare(`UPDATE rankings SET ${updates.join(', ')} WHERE slug = ?`).bind(...params).run();
  const updated = await getRankingBySlug(env, targetSlug);
  return jsonResponse({ ok: true, ranking: formatRankingForApi(updated) });
}

async function handleAdminSummary(env) {
  const runsRes = await env.DB.prepare(`
    SELECT r.id, r.player_id, p.display_name, r.mode, r.cleared_count, r.total_score, r.total_play_seconds, r.end_reason, COALESCE(r.hidden, 0) AS hidden, r.played_at
    FROM runs r
    LEFT JOIN players p ON p.player_id = r.player_id
    ORDER BY r.id DESC
    LIMIT 30
  `).all();
  const bannedPlayersRes = await env.DB.prepare('SELECT player_id, reason, shadowban, created_at FROM banned_players ORDER BY created_at DESC').all();
  const bannedIpsRes = await env.DB.prepare('SELECT ip_hash, reason, created_at FROM banned_ips ORDER BY created_at DESC').all();
  const rankingsRes = await env.DB.prepare('SELECT slug, title, category, status, rule_type, starts_at, ends_at, sort_order FROM rankings ORDER BY sort_order ASC, slug ASC').all();
  return jsonResponse({
    ok: true,
    rankings: rankingsRes.results || [],
    recent_runs: runsRes.results || [],
    banned_players: bannedPlayersRes.results || [],
    banned_ips: bannedIpsRes.results || [],
  });
}

async function handleAdminDeleteRun(runId, env) {
  const id = Math.floor(Number(runId));
  if (!Number.isFinite(id) || id <= 0) {
    return jsonResponse({ ok: false, error: 'Invalid run id' }, 400);
  }
  await env.DB.prepare('DELETE FROM run_songs WHERE run_id = ?').bind(id).run();
  const res = await env.DB.prepare('DELETE FROM runs WHERE id = ?').bind(id).run();
  return jsonResponse({ ok: true, deleted_run_id: id, changes: res.meta?.changes || 0 });
}

async function handleAdminHideRun(runId, request, env) {
  const id = Math.floor(Number(runId));
  if (!Number.isFinite(id) || id <= 0) {
    return jsonResponse({ ok: false, error: 'Invalid run id' }, 400);
  }
  let body = {};
  try {
    body = await request.json();
  } catch {
    body = {};
  }
  const hiddenVal = body.hidden === false ? 0 : 1;
  const res = await env.DB.prepare('UPDATE runs SET hidden = ? WHERE id = ?').bind(hiddenVal, id).run();
  return jsonResponse({ ok: true, run_id: id, hidden: hiddenVal, changes: res.meta?.changes || 0 });
}

async function handleAdminBanPlayer(request, env) {
  let body;
  try {
    body = await request.json();
  } catch {
    return jsonResponse({ ok: false, error: 'Invalid JSON body' }, 400);
  }
  const playerId = String(body?.player_id || '').trim();
  if (!playerId) {
    return jsonResponse({ ok: false, error: 'player_id required' }, 400);
  }
  const reason = String(body?.reason || '').trim().slice(0, 200);
  const shadowban = body?.shadowban === false ? 0 : 1;
  const deleteRuns = Boolean(body?.delete_runs);

  await env.DB.prepare(`
    INSERT INTO banned_players (player_id, reason, shadowban)
    VALUES (?, ?, ?)
    ON CONFLICT(player_id) DO UPDATE SET
      reason = excluded.reason,
      shadowban = excluded.shadowban
  `)
    .bind(playerId, reason, shadowban)
    .run();

  let deletedRuns = 0;
  if (deleteRuns) {
    await env.DB.prepare('DELETE FROM run_songs WHERE run_id IN (SELECT id FROM runs WHERE player_id = ?)').bind(playerId).run();
    const del = await env.DB.prepare('DELETE FROM runs WHERE player_id = ?').bind(playerId).run();
    deletedRuns = del.meta?.changes || 0;
  }

  return jsonResponse({ ok: true, player_id: playerId, shadowban, deleted_runs: deletedRuns });
}

async function handleAdminUnbanPlayer(playerId, env) {
  const pid = String(playerId || '').trim();
  if (!pid) {
    return jsonResponse({ ok: false, error: 'player_id required' }, 400);
  }
  const res = await env.DB.prepare('DELETE FROM banned_players WHERE player_id = ?').bind(pid).run();
  return jsonResponse({ ok: true, unbanned_player_id: pid, changes: res.meta?.changes || 0 });
}

async function handleAdminBanIpFromRun(runId, request, env) {
  const id = Math.floor(Number(runId));
  if (!Number.isFinite(id) || id <= 0) {
    return jsonResponse({ ok: false, error: 'Invalid run id' }, 400);
  }
  let body = {};
  try {
    body = await request.json();
  } catch {
    body = {};
  }
  const row = await env.DB.prepare('SELECT submit_ip_hash FROM runs WHERE id = ?').bind(id).first();
  if (!row || !row.submit_ip_hash) {
    return jsonResponse({ ok: false, error: 'Run or submit_ip_hash not found' }, 404);
  }
  const reason = String(body?.reason || `Run #${id}`).trim().slice(0, 200);
  await env.DB.prepare(`
    INSERT INTO banned_ips (ip_hash, reason)
    VALUES (?, ?)
    ON CONFLICT(ip_hash) DO UPDATE SET reason = excluded.reason
  `)
    .bind(row.submit_ip_hash, reason)
    .run();

  if (body?.delete_run) {
    await env.DB.prepare('DELETE FROM run_songs WHERE run_id = ?').bind(id).run();
    await env.DB.prepare('DELETE FROM runs WHERE id = ?').bind(id).run();
  } else if (body?.hide_run !== false) {
    await env.DB.prepare('UPDATE runs SET hidden = 1 WHERE id = ?').bind(id).run();
  }

  return jsonResponse({ ok: true, banned_ip_hash: row.submit_ip_hash, run_id: id });
}

export default {
  async fetch(request, env, ctx) {
    if (request.method === 'OPTIONS') {
      return new Response(null, { status: 204, headers: CORS_HEADERS });
    }

    const url = new URL(request.url);
    const path = url.pathname.replace(/\/+$/, '') || '/';

    try {
      if (request.method === 'GET' && path === '/api/health') {
        await env.DB.prepare('SELECT 1').first();
        return jsonResponse({ ok: true, service: 'beatwanko-api', version: API_VERSION });
      }

      if (path.startsWith('/api/admin/')) {
        if (!(await isAuthorizedAdmin(request, env))) {
          return jsonResponse({ ok: false, error: 'Unauthorized' }, 401);
        }
        if (request.method === 'GET' && path === '/api/admin/summary') {
          return await handleAdminSummary(env);
        }
        if (request.method === 'POST' && path === '/api/admin/bl-catalog/refresh') {
          return await handleAdminRefreshBlCatalog(url, env);
        }
        if (request.method === 'GET' && path === '/api/admin/rankings') {
          return await handleAdminListRankings(env);
        }
        if (request.method === 'POST' && path === '/api/admin/rankings') {
          return await handleAdminCreateRanking(request, env);
        }
        const patchRankingMatch = path.match(/^\/api\/admin\/rankings\/([^/]+)$/);
        if (request.method === 'PATCH' && patchRankingMatch) {
          return await handleAdminPatchRanking(decodeURIComponent(patchRankingMatch[1]), request, env);
        }
        const delRunMatch = path.match(/^\/api\/admin\/runs\/(\d+)$/);
        if (request.method === 'DELETE' && delRunMatch) {
          return await handleAdminDeleteRun(delRunMatch[1], env);
        }
        const hideRunMatch = path.match(/^\/api\/admin\/runs\/(\d+)\/hide$/);
        if (request.method === 'POST' && hideRunMatch) {
          return await handleAdminHideRun(hideRunMatch[1], request, env);
        }
        if (request.method === 'POST' && path === '/api/admin/bans/player') {
          return await handleAdminBanPlayer(request, env);
        }
        const unbanPlayerMatch = path.match(/^\/api\/admin\/bans\/player\/([^/]+)$/);
        if (request.method === 'DELETE' && unbanPlayerMatch) {
          return await handleAdminUnbanPlayer(decodeURIComponent(unbanPlayerMatch[1]), env);
        }
        const banIpMatch = path.match(/^\/api\/admin\/bans\/ip-from-run\/(\d+)$/);
        if (request.method === 'POST' && banIpMatch) {
          return await handleAdminBanIpFromRun(banIpMatch[1], request, env);
        }
        return jsonResponse({ ok: false, error: 'Admin endpoint not found' }, 404);
      }

      if (request.method === 'GET' && (path === '/api/bl-ranked-catalog' || path === '/api/catalog/bl-ranked')) {
        return await handleGetBlRankedCatalog(env, ctx);
      }

      if (request.method === 'GET' && path === '/api/rankings') {
        return await handleGetRankings(env);
      }

      if (request.method === 'POST' && path === '/api/runs') {
        return await handleSubmitRun(request, env, ctx);
      }

      if (request.method === 'GET' && path === '/api/leaderboard') {
        return await handleGetLeaderboard(url, env, ctx);
      }

      const playlistMatch = path.match(/^\/api\/runs\/(\d+)\/playlist\.bplist$/);
      if (request.method === 'GET' && playlistMatch) {
        return await handleGetRunPlaylist(playlistMatch[1], env);
      }

      const replaysMatch = path.match(/^\/api\/runs\/(\d+)\/replays$/);
      if (request.method === 'GET' && replaysMatch) {
        return await handleGetRunReplays(replaysMatch[1], env);
      }

      const runMatch = path.match(/^\/api\/runs\/(\d+)$/);
      if (request.method === 'GET' && runMatch) {
        return await handleGetRunDetail(runMatch[1], env);
      }

      const playerRunsMatch = path.match(/^\/api\/players\/([^/]+)\/runs$/);
      if (request.method === 'GET' && playerRunsMatch) {
        return await handleGetPlayerRuns(decodeURIComponent(playerRunsMatch[1]), url, env);
      }

      return jsonResponse({ ok: false, error: 'Not Found' }, 404);
    } catch (err) {
      return jsonResponse({ ok: false, error: err?.message || 'Internal Server Error' }, 500);
    }
  },

  async scheduled(event, env, ctx) {
    const kv = env?.BL_CATALOG_KV;
    if (!kv) return;
    const nowMs = Date.now();
    try {
      const staging = await kv.get(BL_CATALOG_STAGING_KEY);
      if (staging) {
        const res = await advanceCatalogRefreshStep(env);
        console.log(JSON.stringify({ event: 'bl_catalog_cron_step', ...res }));
        return;
      }
      const raw = await kv.get(BL_CATALOG_KV_KEY);
      if (raw) {
        const parsed = JSON.parse(raw);
        const expiresAtMs = parseIsoMs(parsed?.expires_at) ?? 0;
        if (nowMs < expiresAtMs) {
          return;
        }
      }
      const res = await advanceCatalogRefreshStep(env);
      console.log(JSON.stringify({ event: 'bl_catalog_cron_start', ...res }));
    } catch (err) {
      console.log(JSON.stringify({ event: 'bl_catalog_cron_error', error: err?.message || String(err) }));
    }
  },
};
