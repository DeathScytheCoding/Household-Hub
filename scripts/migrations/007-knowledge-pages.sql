-- Run as the householdhub database owner after migrations 001 through 005.
-- Number 006 is reserved for task reminders; this migration does not depend on it.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
CREATE TABLE IF NOT EXISTS householdhub.knowledge_pages (
    id uuid PRIMARY KEY,
    owner_id uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    title text NOT NULL CHECK (length(title) BETWEEN 1 AND 200),
    category text NOT NULL DEFAULT '' CHECK (length(category) <= 60),
    body text NOT NULL DEFAULT '' CHECK (length(body) <= 50000),
    is_shared boolean NOT NULL DEFAULT false,
    version integer NOT NULL DEFAULT 1,
    updated_by uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT knowledge_pages_personal_owner_check CHECK (is_shared OR owner_id IS NOT NULL)
);
CREATE INDEX IF NOT EXISTS knowledge_pages_owner_idx ON householdhub.knowledge_pages(owner_id);
CREATE INDEX IF NOT EXISTS knowledge_pages_shared_idx ON householdhub.knowledge_pages(is_shared) WHERE is_shared;

CREATE TABLE IF NOT EXISTS householdhub.knowledge_page_links (
    source_page_id uuid NOT NULL REFERENCES householdhub.knowledge_pages(id) ON DELETE CASCADE,
    target_page_id uuid NOT NULL REFERENCES householdhub.knowledge_pages(id) ON DELETE CASCADE,
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (source_page_id, target_page_id),
    CHECK (source_page_id <> target_page_id)
);
CREATE INDEX IF NOT EXISTS knowledge_page_links_target_idx ON householdhub.knowledge_page_links(target_page_id);

CREATE TABLE IF NOT EXISTS householdhub.task_page_links (
    task_id uuid NOT NULL REFERENCES householdhub.tasks(id) ON DELETE CASCADE,
    page_id uuid NOT NULL REFERENCES householdhub.knowledge_pages(id) ON DELETE CASCADE,
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (task_id, page_id)
);
CREATE INDEX IF NOT EXISTS task_page_links_page_idx ON householdhub.task_page_links(page_id);

GRANT SELECT, INSERT, UPDATE, DELETE ON householdhub.knowledge_pages, householdhub.knowledge_page_links, householdhub.task_page_links TO householdhub_app;
COMMIT;
