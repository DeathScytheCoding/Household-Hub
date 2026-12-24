-- Run as the householdhub database owner after migrations 001 and 002.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
-- Routines are always personal, so they are deleted with their owner's account.
CREATE TABLE IF NOT EXISTS householdhub.routines (
    id uuid PRIMARY KEY,
    owner_id uuid NOT NULL REFERENCES householdhub.users(id) ON DELETE CASCADE,
    name text NOT NULL CHECK (length(name) BETWEEN 1 AND 100),
    on_dashboard boolean NOT NULL DEFAULT true,
    keep_history boolean NOT NULL DEFAULT true,
    reset_frequency text CHECK (reset_frequency IN ('daily','weekly','custom-days','custom-weeks','custom-months')),
    reset_interval integer NOT NULL DEFAULT 1 CHECK (reset_interval BETWEEN 1 AND 999),
    reset_anchor date,
    reset_time time,
    next_reset_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT routines_schedule_check CHECK (num_nulls(reset_frequency, reset_anchor, reset_time, next_reset_at) IN (0, 4))
);
CREATE INDEX IF NOT EXISTS routines_owner_idx ON householdhub.routines(owner_id);

CREATE TABLE IF NOT EXISTS householdhub.routine_items (
    id uuid PRIMARY KEY,
    routine_id uuid NOT NULL REFERENCES householdhub.routines(id) ON DELETE CASCADE,
    position integer NOT NULL,
    title text NOT NULL CHECK (length(title) BETWEEN 1 AND 200),
    checked_at timestamptz
);
CREATE INDEX IF NOT EXISTS routine_items_routine_idx ON householdhub.routine_items(routine_id, position);

-- Each reset copies the checklist here first. Titles are copied so that later edits do not change the past.
CREATE TABLE IF NOT EXISTS householdhub.routine_runs (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    routine_id uuid NOT NULL REFERENCES householdhub.routines(id) ON DELETE CASCADE,
    reset_at timestamptz NOT NULL,
    scheduled boolean NOT NULL
);
CREATE INDEX IF NOT EXISTS routine_runs_routine_idx ON householdhub.routine_runs(routine_id, id DESC);
CREATE TABLE IF NOT EXISTS householdhub.routine_run_items (
    run_id bigint NOT NULL REFERENCES householdhub.routine_runs(id) ON DELETE CASCADE,
    position integer NOT NULL,
    title text NOT NULL,
    checked_at timestamptz,
    PRIMARY KEY (run_id, position)
);

GRANT SELECT, INSERT, UPDATE, DELETE ON householdhub.routines, householdhub.routine_items TO householdhub_app;
-- History can be added and read. Only deleting the routine or its owner's account removes it.
REVOKE ALL ON householdhub.routine_runs, householdhub.routine_run_items FROM householdhub_app;
GRANT SELECT, INSERT ON householdhub.routine_runs, householdhub.routine_run_items TO householdhub_app;
COMMIT;
