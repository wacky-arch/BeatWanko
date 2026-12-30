-- BeatWanko D1 Migration 0004: Replay link resolution cache on run_songs (Additive only)

ALTER TABLE run_songs ADD COLUMN ss_score_id TEXT;
ALTER TABLE run_songs ADD COLUMN bl_score_id TEXT;
ALTER TABLE run_songs ADD COLUMN ss_replay_state TEXT NOT NULL DEFAULT 'pending';
ALTER TABLE run_songs ADD COLUMN bl_replay_state TEXT NOT NULL DEFAULT 'pending';
ALTER TABLE run_songs ADD COLUMN replay_checked_at TEXT;
ALTER TABLE run_songs ADD COLUMN replay_resolved_at TEXT;
ALTER TABLE run_songs ADD COLUMN replay_attempts INTEGER NOT NULL DEFAULT 0;
