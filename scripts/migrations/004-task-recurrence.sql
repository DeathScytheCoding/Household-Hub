-- Run as the householdhub database owner after migrations 001-003.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
CREATE TABLE IF NOT EXISTS householdhub.task_recurrences (
    task_id uuid PRIMARY KEY REFERENCES householdhub.tasks(id) ON DELETE CASCADE,
    frequency text NOT NULL CHECK (frequency IN ('daily','weekly','monthly','yearly','custom-days','custom-weeks','custom-months','custom-years')),
    interval_count integer NOT NULL DEFAULT 1 CHECK (interval_count BETWEEN 1 AND 999),
    anchor_date date NOT NULL,
    anchor_time time,
    time_zone_id text NOT NULL,
    until_date date,
    enabled boolean NOT NULL DEFAULT true,
    effective_after date NOT NULL,
    schedule_version integer NOT NULL DEFAULT 1,
    sequence_offset bigint NOT NULL DEFAULT 0 CHECK (sequence_offset >= 0),
    next_sequence bigint NOT NULL DEFAULT 0 CHECK (next_sequence >= 0),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CHECK (until_date IS NULL OR until_date >= anchor_date)
);
ALTER TABLE householdhub.task_recurrences ADD COLUMN IF NOT EXISTS sequence_offset bigint NOT NULL DEFAULT 0;
ALTER TABLE householdhub.task_recurrences ADD COLUMN IF NOT EXISTS next_sequence bigint NOT NULL DEFAULT 0;
CREATE TABLE IF NOT EXISTS householdhub.task_occurrences (
    id uuid PRIMARY KEY,
    task_id uuid NOT NULL REFERENCES householdhub.tasks(id) ON DELETE CASCADE,
    schedule_version integer NOT NULL DEFAULT 1,
    sequence_no bigint NOT NULL CHECK (sequence_no >= 0),
    scheduled_local_date date NOT NULL,
    scheduled_local_time time,
    time_zone_id text NOT NULL,
    due_at timestamptz NOT NULL,
    state text NOT NULL DEFAULT 'pending' CHECK (state IN ('pending','completed')),
    completed_by uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    completed_at timestamptz,
    reopened_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE(task_id, schedule_version, sequence_no),
    CHECK ((state='pending' AND completed_at IS NULL) OR (state='completed' AND completed_at IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS task_occurrences_task_due_idx ON householdhub.task_occurrences(task_id,due_at,state);
CREATE INDEX IF NOT EXISTS task_occurrences_due_idx ON householdhub.task_occurrences(due_at) WHERE state='pending';
GRANT SELECT, INSERT, UPDATE, DELETE ON householdhub.task_recurrences, householdhub.task_occurrences TO householdhub_app;
COMMIT;
