-- Run as the householdhub database owner (the PostgreSQL bootstrap role), not the app role.
BEGIN;
CREATE TABLE IF NOT EXISTS householdhub.users (
    id uuid PRIMARY KEY,
    email text NOT NULL,
    email_normalized text NOT NULL UNIQUE,
    password_hash text NOT NULL,
    role text NOT NULL CHECK (role IN ('administrator', 'standard')),
    created_at timestamptz NOT NULL DEFAULT now(),
    password_changed_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS householdhub.sessions (
    token_hash text PRIMARY KEY CHECK (length(token_hash) = 64),
    user_id uuid NOT NULL REFERENCES householdhub.users(id) ON DELETE CASCADE,
    csrf_token text NOT NULL CHECK (length(csrf_token) = 64),
    created_at timestamptz NOT NULL DEFAULT now(),
    last_seen_at timestamptz NOT NULL DEFAULT now(),
    expires_at timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS sessions_user_id_idx ON householdhub.sessions(user_id);
CREATE INDEX IF NOT EXISTS sessions_expires_at_idx ON householdhub.sessions(expires_at);
GRANT SELECT, INSERT, UPDATE, DELETE ON householdhub.users, householdhub.sessions TO householdhub_app;
COMMIT;
