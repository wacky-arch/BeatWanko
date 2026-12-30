-- BeatWanko D1 Migration 0003: Extensible Rankings Foundation (Phase 1)
--
-- IMPORTANT Cloudflare D1 notes:
--   1. Do NOT wrap in explicit BEGIN/COMMIT (D1 runs migration files in its own transaction).
--   2. D1 enforces PRAGMA foreign_keys = ON and ignores PRAGMA foreign_keys = OFF inside a transaction.
--      PRAGMA defer_foreign_keys = ON does NOT stop ON DELETE CASCADE.
--      Therefore we back up run_songs into run_songs_bak (no FK) and DROP TABLE run_songs
--      BEFORE recreating runs, then restore run_songs preserving original IDs.
--   3. All existing runs columns (including 0002's hidden and submit_ip_hash) are preserved.
--   4. No CHECK constraints on rankings.rule_type / category / status / score_policy so future
--      ranking rules can be added without recreating tables (validated in Worker).

CREATE TABLE IF NOT EXISTS rankings (
  slug TEXT PRIMARY KEY,
  title TEXT NOT NULL,
  short_title TEXT NOT NULL DEFAULT '',
  icon TEXT NOT NULL DEFAULT '🏆',
  mod_icon TEXT NOT NULL DEFAULT '★',
  description TEXT NOT NULL DEFAULT '',
  category TEXT NOT NULL DEFAULT 'permanent',
  status TEXT NOT NULL DEFAULT 'active',
  rule_type TEXT NOT NULL,
  rule_version INTEGER NOT NULL DEFAULT 1,
  rule_config_json TEXT NOT NULL DEFAULT '{}',
  score_policy TEXT NOT NULL DEFAULT 'cups_then_score',
  starts_at TEXT,
  ends_at TEXT,
  submit_grace_seconds INTEGER NOT NULL DEFAULT 86400,
  sort_order INTEGER NOT NULL DEFAULT 100,
  min_mod_version TEXT NOT NULL DEFAULT '1.1.0',
  frozen_reason TEXT NOT NULL DEFAULT '',
  created_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
  updated_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now'))
);

CREATE INDEX IF NOT EXISTS idx_rankings_list
  ON rankings (sort_order ASC, slug ASC);

INSERT OR IGNORE INTO rankings (
  slug, title, short_title, icon, mod_icon, description,
  category, status, rule_type, rule_version, rule_config_json,
  score_policy, starts_at, ends_at, submit_grace_seconds,
  sort_order, min_mod_version, frozen_reason
) VALUES
(
  'unconditional',
  '無条件ランキング',
  '無条件',
  '☠️',
  '☠️',
  'フィルタなしの完全ランダム抽選（全モディファイア OFF 固定・Noodle/ME除外・Fail で終了）',
  'permanent',
  'active',
  'unconditional',
  1,
  '{"max_songs":200,"min_seconds_per_cleared":8,"disable_pause":false,"exclude_mods":["NoodleExtensions","MappingExtensions"]}',
  'cups_then_score',
  NULL,
  NULL,
  86400,
  10,
  '1.1.0',
  ''
),
(
  'stepup_bl',
  'BLステップアップ',
  'BLステップアップ',
  '⭐️',
  '⭐️',
  'BeatLeader Ranked（Standard限定）★〜2台から★14+まで13曲連続攻略（全モディファイア OFF 固定・Fail または 13曲完走で終了）',
  'permanent',
  'active',
  'stepup',
  1,
  '{"star_source":"beatleader","characteristic":"Standard","exclude_mods":["NoodleExtensions","MappingExtensions"],"disable_pause":false,"min_seconds_per_cleared":20,"star_tolerance":0.02,"steps":[{"band":1,"label":"★〜2台","min_stars":0.01,"max_stars":3.0},{"band":2,"label":"★3台","min_stars":3.0,"max_stars":4.0},{"band":3,"label":"★4台","min_stars":4.0,"max_stars":5.0},{"band":4,"label":"★5台","min_stars":5.0,"max_stars":6.0},{"band":5,"label":"★6台","min_stars":6.0,"max_stars":7.0},{"band":6,"label":"★7台","min_stars":7.0,"max_stars":8.0},{"band":7,"label":"★8台","min_stars":8.0,"max_stars":9.0},{"band":8,"label":"★9台","min_stars":9.0,"max_stars":10.0},{"band":9,"label":"★10台","min_stars":10.0,"max_stars":11.0},{"band":10,"label":"★11台","min_stars":11.0,"max_stars":12.0},{"band":11,"label":"★12台","min_stars":12.0,"max_stars":13.0},{"band":12,"label":"★13台","min_stars":13.0,"max_stars":14.0},{"band":13,"label":"★14+","min_stars":14.0,"max_stars":null}]}',
  'cups_then_score',
  NULL,
  NULL,
  86400,
  20,
  '1.2.1',
  ''
),
(
  'endurance',
  '耐久ランキング',
  '耐久',
  '💪',
  '💪',
  'NPS 8.0 以下のみ出題＋曲中ポーズ完全禁止（全モディファイア OFF 固定・Noodle/ME除外・Fail で終了）',
  'permanent',
  'active',
  'filter',
  1,
  '{"max_songs":200,"min_seconds_per_cleared":8,"disable_pause":true,"exclude_mods":["NoodleExtensions","MappingExtensions"],"filter":{"max_nps":8.0,"characteristic":"all"}}',
  'cups_then_score',
  NULL,
  NULL,
  86400,
  30,
  '1.1.0',
  ''
),
(
  'stepup',
  'SSステップアップ (旧)',
  'SSステップアップ (旧)',
  '⭐️',
  '⭐️',
  'ScoreSaber ★0.00〜1.99〜★14台へ1曲ずつ昇格（全モディファイア OFF 固定・Fail または 14曲完走で終了／2026/12/31 24:00 JST 受付終了・旧MODからのみ参加可）',
  'permanent',
  'active',
  'stepup',
  1,
  '{"star_source":"scoresaber","characteristic":null,"exclude_mods":["NoodleExtensions","MappingExtensions"],"disable_pause":false,"min_seconds_per_cleared":20,"star_tolerance":0.02,"steps":[{"band":1,"label":"★0〜1台","min_stars":0.01,"max_stars":2.0},{"band":2,"label":"★2台","min_stars":2.0,"max_stars":3.0},{"band":3,"label":"★3台","min_stars":3.0,"max_stars":4.0},{"band":4,"label":"★4台","min_stars":4.0,"max_stars":5.0},{"band":5,"label":"★5台","min_stars":5.0,"max_stars":6.0},{"band":6,"label":"★6台","min_stars":6.0,"max_stars":7.0},{"band":7,"label":"★7台","min_stars":7.0,"max_stars":8.0},{"band":8,"label":"★8台","min_stars":8.0,"max_stars":9.0},{"band":9,"label":"★9台","min_stars":9.0,"max_stars":10.0},{"band":10,"label":"★10台","min_stars":10.0,"max_stars":11.0},{"band":11,"label":"★11台","min_stars":11.0,"max_stars":12.0},{"band":12,"label":"★12台","min_stars":12.0,"max_stars":13.0},{"band":13,"label":"★13台","min_stars":13.0,"max_stars":14.0},{"band":14,"label":"★14台","min_stars":14.0,"max_stars":15.0}]}',
  'cups_then_score',
  NULL,
  '2026-12-31T15:00:00Z',
  86400,
  90,
  '1.1.0',
  'SSステップアップは 2026/12/31 24:00 JST をもって受付終了しました（新バージョンでBLステップアップをご利用ください）'
);

-- Step A: Back up run_songs into a table without foreign keys so DROP TABLE runs cannot CASCADE.
CREATE TABLE run_songs_bak (
  id INTEGER NOT NULL,
  run_id INTEGER NOT NULL,
  song_order INTEGER NOT NULL,
  song_hash TEXT NOT NULL,
  song_name TEXT NOT NULL,
  difficulty TEXT NOT NULL,
  characteristic TEXT NOT NULL DEFAULT 'Standard',
  score INTEGER NOT NULL DEFAULT 0,
  accuracy_percent REAL NOT NULL DEFAULT 0,
  cleared INTEGER NOT NULL DEFAULT 0,
  stars REAL NOT NULL DEFAULT 0,
  step_band INTEGER NOT NULL DEFAULT 0
);

INSERT INTO run_songs_bak (
  id, run_id, song_order, song_hash, song_name, difficulty,
  characteristic, score, accuracy_percent, cleared, stars, step_band
)
SELECT
  id, run_id, song_order, song_hash, song_name, difficulty,
  characteristic, score, accuracy_percent, cleared, stars, step_band
FROM run_songs;

DROP TABLE run_songs;

-- Step B: Recreate runs without mode CHECK constraint, referencing rankings(slug), preserving ALL columns.
CREATE TABLE runs_new (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  player_id TEXT NOT NULL,
  mode TEXT NOT NULL,
  played_at TEXT NOT NULL,
  total_play_seconds REAL NOT NULL DEFAULT 0,
  end_reason TEXT NOT NULL CHECK (end_reason IN ('fail', 'close_lid', 'complete')),
  cleared_count INTEGER NOT NULL DEFAULT 0,
  total_score INTEGER NOT NULL DEFAULT 0,
  mod_version TEXT NOT NULL DEFAULT '1.1.0',
  game_version TEXT NOT NULL DEFAULT '1.40.8',
  created_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
  hidden INTEGER NOT NULL DEFAULT 0,
  submit_ip_hash TEXT NOT NULL DEFAULT '',
  rule_version INTEGER NOT NULL DEFAULT 1,
  FOREIGN KEY (player_id) REFERENCES players(player_id),
  FOREIGN KEY (mode) REFERENCES rankings(slug)
);

INSERT INTO runs_new (
  id, player_id, mode, played_at, total_play_seconds, end_reason,
  cleared_count, total_score, mod_version, game_version, created_at,
  hidden, submit_ip_hash, rule_version
)
SELECT
  id, player_id, mode, played_at, total_play_seconds, end_reason,
  cleared_count, total_score, mod_version, game_version, created_at,
  COALESCE(hidden, 0), COALESCE(submit_ip_hash, ''), 1
FROM runs;

DROP TABLE runs;
ALTER TABLE runs_new RENAME TO runs;

CREATE INDEX IF NOT EXISTS idx_runs_mode_rank
  ON runs (mode, cleared_count DESC, total_score DESC, played_at ASC);

CREATE INDEX IF NOT EXISTS idx_runs_player_mode
  ON runs (player_id, mode, cleared_count DESC, total_score DESC, played_at DESC);

CREATE INDEX IF NOT EXISTS idx_runs_rate_limit
  ON runs (player_id, created_at DESC);

-- Step C: Recreate run_songs with original FK (ON DELETE CASCADE) and restore all rows with original IDs.
CREATE TABLE run_songs (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  run_id INTEGER NOT NULL,
  song_order INTEGER NOT NULL,
  song_hash TEXT NOT NULL,
  song_name TEXT NOT NULL,
  difficulty TEXT NOT NULL,
  characteristic TEXT NOT NULL DEFAULT 'Standard',
  score INTEGER NOT NULL DEFAULT 0,
  accuracy_percent REAL NOT NULL DEFAULT 0,
  cleared INTEGER NOT NULL DEFAULT 0,
  stars REAL NOT NULL DEFAULT 0,
  step_band INTEGER NOT NULL DEFAULT 0,
  FOREIGN KEY (run_id) REFERENCES runs(id) ON DELETE CASCADE
);

INSERT INTO run_songs (
  id, run_id, song_order, song_hash, song_name, difficulty,
  characteristic, score, accuracy_percent, cleared, stars, step_band
)
SELECT
  id, run_id, song_order, song_hash, song_name, difficulty,
  characteristic, score, accuracy_percent, cleared, stars, step_band
FROM run_songs_bak;

CREATE INDEX IF NOT EXISTS idx_run_songs_run_id
  ON run_songs (run_id, song_order ASC);

DROP TABLE run_songs_bak;
