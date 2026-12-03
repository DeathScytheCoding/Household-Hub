-- Run as the householdhub database owner after migrations 001-005.
BEGIN;
ALTER TABLE householdhub.tasks ADD COLUMN IF NOT EXISTS created_by uuid REFERENCES householdhub.users(id) ON DELETE SET NULL;
ALTER TABLE householdhub.tasks ADD COLUMN IF NOT EXISTS reminder_offset_minutes integer NOT NULL DEFAULT 0 CHECK(reminder_offset_minutes BETWEEN 0 AND 10080);
ALTER TABLE householdhub.tasks ADD COLUMN IF NOT EXISTS reminder_local_time time;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS quiet_hours_start time;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS quiet_hours_end time;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS notification_time_zone text NOT NULL DEFAULT 'America/Indianapolis';
CREATE TABLE IF NOT EXISTS householdhub.push_devices(
 id uuid PRIMARY KEY, user_id uuid NOT NULL REFERENCES householdhub.users(id) ON DELETE CASCADE,
 endpoint text NOT NULL UNIQUE, p256dh text NOT NULL, auth_secret text NOT NULL,
 created_at timestamptz NOT NULL DEFAULT now(), last_status text NOT NULL DEFAULT 'subscribed',
 last_attempt_at timestamptz, last_error text
);
CREATE TABLE IF NOT EXISTS householdhub.task_reminders(
 id uuid PRIMARY KEY, task_id uuid NOT NULL REFERENCES householdhub.tasks(id) ON DELETE CASCADE,
 occurrence_id uuid NOT NULL REFERENCES householdhub.task_occurrences(id) ON DELETE CASCADE,
 recipient_id uuid NOT NULL REFERENCES householdhub.users(id) ON DELETE CASCADE,
 reminder_slot smallint NOT NULL DEFAULT 0, due_at timestamptz NOT NULL, state text NOT NULL DEFAULT 'queued'
 CHECK(state IN ('queued','sent','cancelled','failed')), created_at timestamptz NOT NULL DEFAULT now(),
 read_at timestamptz,
 UNIQUE(occurrence_id,recipient_id,reminder_slot)
);
CREATE INDEX IF NOT EXISTS task_reminders_due_idx ON householdhub.task_reminders(due_at) WHERE state='queued';
CREATE TABLE IF NOT EXISTS householdhub.push_deliveries(
 id uuid PRIMARY KEY, recipient_id uuid NOT NULL REFERENCES householdhub.users(id) ON DELETE CASCADE,
 device_id uuid NOT NULL REFERENCES householdhub.push_devices(id) ON DELETE CASCADE,
 summary_count integer NOT NULL CHECK(summary_count>0),
 state text NOT NULL DEFAULT 'queued' CHECK(state IN('queued','sending','accepted','failed','cancelled')),
 attempt_count integer NOT NULL DEFAULT 0, next_attempt_at timestamptz NOT NULL DEFAULT now(),
 created_at timestamptz NOT NULL DEFAULT now(), last_attempt_at timestamptz, last_error text
);
CREATE INDEX IF NOT EXISTS push_deliveries_due_idx ON householdhub.push_deliveries(next_attempt_at) WHERE state='queued';
CREATE TABLE IF NOT EXISTS householdhub.push_delivery_items(
 delivery_id uuid NOT NULL REFERENCES householdhub.push_deliveries(id) ON DELETE CASCADE,
 device_id uuid NOT NULL REFERENCES householdhub.push_devices(id) ON DELETE CASCADE,
 reminder_id uuid NOT NULL REFERENCES householdhub.task_reminders(id) ON DELETE CASCADE,
 PRIMARY KEY(delivery_id,reminder_id), UNIQUE(reminder_id,device_id)
);
GRANT SELECT,INSERT,UPDATE,DELETE ON householdhub.push_devices,householdhub.task_reminders,householdhub.push_deliveries,householdhub.push_delivery_items TO householdhub_app;
GRANT SELECT,UPDATE ON householdhub.users,householdhub.tasks TO householdhub_app;
COMMIT;
