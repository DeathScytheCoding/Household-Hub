-- Run as the householdhub database owner after migrations 001 through 012.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
-- A row with a topic is a member's ntfy topic instead of a browser. It has no push keys, and its endpoint is
-- 'ntfy:' and the member's id, so each member has at most one. The server is in the settings table.
ALTER TABLE householdhub.notification_devices ADD COLUMN IF NOT EXISTS topic text CHECK (topic ~ '^[-_A-Za-z0-9]{1,64}$');
COMMIT;
