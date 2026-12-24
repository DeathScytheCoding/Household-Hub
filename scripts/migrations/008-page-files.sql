-- Run as the householdhub database owner after migration 007.
-- File contents live in the app's page files folder, named by id. This table holds everything else.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
CREATE TABLE IF NOT EXISTS householdhub.page_files (
    id uuid PRIMARY KEY,
    page_id uuid NOT NULL REFERENCES householdhub.knowledge_pages(id) ON DELETE CASCADE,
    name text NOT NULL CHECK (length(name) BETWEEN 1 AND 200),
    content_type text NOT NULL CHECK (content_type IN ('image/jpeg','image/png','image/webp','image/gif','application/pdf')),
    size bigint NOT NULL CHECK (size BETWEEN 1 AND 10485760),
    uploaded_by uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS page_files_page_idx ON householdhub.page_files(page_id);

-- Every deleted row, including one removed with its page or account, leaves its id here until the app
-- has deleted the matching file from the folder.
CREATE TABLE IF NOT EXISTS householdhub.page_file_deletions (
    id uuid PRIMARY KEY,
    deleted_at timestamptz NOT NULL DEFAULT now()
);
CREATE OR REPLACE FUNCTION householdhub.queue_page_file_deletion() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    INSERT INTO householdhub.page_file_deletions(id) VALUES (OLD.id) ON CONFLICT DO NOTHING;
    RETURN NULL;
END
$$;
CREATE OR REPLACE TRIGGER page_files_queue_deletion AFTER DELETE ON householdhub.page_files
    FOR EACH ROW EXECUTE FUNCTION householdhub.queue_page_file_deletion();

GRANT SELECT, INSERT, DELETE ON householdhub.page_files, householdhub.page_file_deletions TO householdhub_app;
COMMIT;
