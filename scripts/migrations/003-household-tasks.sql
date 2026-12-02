-- Run as the householdhub database owner after migrations 001 and 002.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
CREATE TABLE IF NOT EXISTS householdhub.task_lists (
    id uuid PRIMARY KEY,
    owner_id uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    name text NOT NULL CHECK (length(name) BETWEEN 1 AND 100),
    description text NOT NULL DEFAULT '' CHECK (length(description) <= 1000),
    is_shared boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE householdhub.task_lists ALTER COLUMN owner_id DROP NOT NULL;
ALTER TABLE householdhub.task_lists DROP CONSTRAINT IF EXISTS task_lists_owner_id_fkey;
ALTER TABLE householdhub.task_lists ADD CONSTRAINT task_lists_owner_id_fkey FOREIGN KEY (owner_id) REFERENCES householdhub.users(id) ON DELETE SET NULL;
ALTER TABLE householdhub.task_lists DROP CONSTRAINT IF EXISTS task_lists_personal_owner_check;
ALTER TABLE householdhub.task_lists ADD CONSTRAINT task_lists_personal_owner_check CHECK (is_shared OR owner_id IS NOT NULL);
CREATE INDEX IF NOT EXISTS task_lists_owner_idx ON householdhub.task_lists(owner_id);
CREATE INDEX IF NOT EXISTS task_lists_shared_idx ON householdhub.task_lists(is_shared) WHERE is_shared;

CREATE TABLE IF NOT EXISTS householdhub.tasks (
    id uuid PRIMARY KEY,
    list_id uuid NOT NULL REFERENCES householdhub.task_lists(id) ON DELETE CASCADE,
    title text NOT NULL CHECK (length(title) BETWEEN 1 AND 200),
    description text NOT NULL DEFAULT '' CHECK (length(description) <= 4000),
    due_at timestamptz,
    priority smallint NOT NULL DEFAULT 2 CHECK (priority BETWEEN 1 AND 3),
    assignee_id uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    notifications_enabled boolean NOT NULL DEFAULT false,
    completed_at timestamptz,
    completed_by uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS tasks_list_due_idx ON householdhub.tasks(list_id,due_at) WHERE due_at IS NOT NULL;
CREATE INDEX IF NOT EXISTS tasks_assignee_idx ON householdhub.tasks(assignee_id) WHERE assignee_id IS NOT NULL;

ALTER TABLE householdhub.tasks ADD COLUMN IF NOT EXISTS completed_at timestamptz;
ALTER TABLE householdhub.tasks ADD COLUMN IF NOT EXISTS completed_by uuid REFERENCES householdhub.users(id) ON DELETE SET NULL;

CREATE TABLE IF NOT EXISTS householdhub.task_completions (
    id uuid PRIMARY KEY,
    task_id uuid NOT NULL REFERENCES householdhub.tasks(id) ON DELETE CASCADE,
    completed_by uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    completed_at timestamptz NOT NULL DEFAULT now(),
    reopened_at timestamptz
);
CREATE INDEX IF NOT EXISTS task_completions_task_idx ON householdhub.task_completions(task_id,completed_at DESC);

GRANT SELECT, INSERT, UPDATE, DELETE ON householdhub.task_lists, householdhub.tasks, householdhub.task_completions TO householdhub_app;
COMMIT;
