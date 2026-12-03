-- Run as the householdhub database owner after migrations 001-004.
-- Safe to reapply; backfills the latest completion/reopen fields into an event log.
BEGIN;
CREATE TABLE IF NOT EXISTS householdhub.task_occurrence_events (
    id uuid PRIMARY KEY,
    occurrence_id uuid NOT NULL REFERENCES householdhub.task_occurrences(id) ON DELETE CASCADE,
    event_type text NOT NULL CHECK (event_type IN ('completed','reopened')),
    actor_id uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    occurred_at timestamptz NOT NULL,
    UNIQUE(occurrence_id,event_type,occurred_at)
);
CREATE INDEX IF NOT EXISTS task_occurrence_events_occurrence_idx
    ON householdhub.task_occurrence_events(occurrence_id,occurred_at);
INSERT INTO householdhub.task_occurrence_events(id,occurrence_id,event_type,actor_id,occurred_at)
SELECT gen_random_uuid(),o.id,'completed',o.completed_by,o.completed_at
FROM householdhub.task_occurrences o
WHERE o.state='completed' AND o.completed_at IS NOT NULL
ON CONFLICT(occurrence_id,event_type,occurred_at) DO NOTHING;
INSERT INTO householdhub.task_occurrence_events(id,occurrence_id,event_type,actor_id,occurred_at)
SELECT gen_random_uuid(),o.id,'reopened',NULL,o.reopened_at
FROM householdhub.task_occurrences o
WHERE o.reopened_at IS NOT NULL
ON CONFLICT(occurrence_id,event_type,occurred_at) DO NOTHING;
GRANT SELECT, INSERT ON householdhub.task_occurrence_events TO householdhub_app;
COMMIT;
