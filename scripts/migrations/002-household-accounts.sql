-- Run as the householdhub database owner after 001-authentication.sql.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS removed_at timestamptz;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS purge_after timestamptz;
CREATE TABLE IF NOT EXISTS householdhub.invitations (
    token_hash text PRIMARY KEY CHECK (length(token_hash) = 64),
    email text NOT NULL,
    email_normalized text NOT NULL,
    created_by uuid NOT NULL REFERENCES householdhub.users(id) ON DELETE CASCADE,
    created_at timestamptz NOT NULL DEFAULT now(),
    expires_at timestamptz NOT NULL,
    claimed_at timestamptz
);
CREATE TABLE IF NOT EXISTS householdhub.settings (
    key text PRIMARY KEY,
    value text NOT NULL
);
INSERT INTO householdhub.settings(key, value)
VALUES ('account_recovery_days', '30')
ON CONFLICT (key) DO NOTHING;
GRANT SELECT, INSERT, UPDATE, DELETE ON householdhub.invitations, householdhub.settings TO householdhub_app;
COMMIT;
