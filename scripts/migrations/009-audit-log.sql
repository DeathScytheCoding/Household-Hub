-- Run as the householdhub database owner after migrations 001 and 002.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
CREATE TABLE IF NOT EXISTS householdhub.audit_events (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    event text NOT NULL CHECK (length(event) BETWEEN 1 AND 60),
    actor_id uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    subject_id uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    detail text NOT NULL DEFAULT '' CHECK (length(detail) <= 200),
    client_address inet
);
CREATE INDEX IF NOT EXISTS audit_events_occurred_idx ON householdhub.audit_events(occurred_at);
CREATE INDEX IF NOT EXISTS audit_events_actor_idx ON householdhub.audit_events(actor_id);
CREATE INDEX IF NOT EXISTS audit_events_subject_idx ON householdhub.audit_events(subject_id);

INSERT INTO householdhub.settings(key, value)
VALUES ('audit_retention_days', '180')
ON CONFLICT (key) DO NOTHING;

-- The app may add and read entries. It cannot change, backdate, or delete them, except through
-- the function below, which never removes entries newer than 30 days.
REVOKE ALL ON householdhub.audit_events FROM householdhub_app;
GRANT SELECT, INSERT (event, actor_id, subject_id, detail, client_address) ON householdhub.audit_events TO householdhub_app;

CREATE OR REPLACE FUNCTION householdhub.purge_audit_events() RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    DELETE FROM householdhub.audit_events
    WHERE occurred_at < now() - greatest(30, coalesce((SELECT value::int FROM householdhub.settings WHERE key = 'audit_retention_days'), 180)) * interval '1 day';
$$;
REVOKE ALL ON FUNCTION householdhub.purge_audit_events() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION householdhub.purge_audit_events() TO householdhub_app;
COMMIT;
