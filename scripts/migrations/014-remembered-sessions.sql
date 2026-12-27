-- Sessions on devices where the member asked to stay signed in last longer than others.
ALTER TABLE householdhub.sessions ADD COLUMN IF NOT EXISTS remembered boolean NOT NULL DEFAULT false;
