-- Run as the householdhub database owner after migrations 001-014.
-- Safe to reapply. A simple list holds one-line items instead of tasks, such as a grocery list.
BEGIN;
ALTER TABLE householdhub.task_lists ADD COLUMN IF NOT EXISTS is_simple boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS householdhub.simple_list_items (
    id uuid PRIMARY KEY,
    list_id uuid NOT NULL REFERENCES householdhub.task_lists(id) ON DELETE CASCADE,
    title text NOT NULL CHECK (length(title) BETWEEN 1 AND 200),
    created_at timestamptz NOT NULL DEFAULT now(),
    checked_at timestamptz
);
CREATE INDEX IF NOT EXISTS simple_list_items_list_idx ON householdhub.simple_list_items(list_id, created_at);
GRANT SELECT, INSERT, UPDATE, DELETE ON householdhub.simple_list_items TO householdhub_app;
COMMIT;
