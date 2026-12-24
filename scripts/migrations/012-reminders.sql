-- Run as the householdhub database owner after migrations 001 through 011.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
-- reminders_from is when the schedule or reminder settings last changed. Reminder times before it are never sent, so
-- upgrading, editing an old item, or turning reminders back on does not release a burst of old reminders.
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS quiet_hours_start time;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS quiet_hours_end time;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS remind_tasks boolean NOT NULL DEFAULT true;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS remind_calendar boolean NOT NULL DEFAULT true;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS remind_routines boolean NOT NULL DEFAULT true;
ALTER TABLE householdhub.users ADD COLUMN IF NOT EXISTS reminders_from timestamptz NOT NULL DEFAULT now();

ALTER TABLE householdhub.tasks ADD COLUMN IF NOT EXISTS created_by uuid REFERENCES householdhub.users(id) ON DELETE SET NULL;
ALTER TABLE householdhub.tasks ADD COLUMN IF NOT EXISTS reminder_offset_minutes integer NOT NULL DEFAULT 0 CHECK (reminder_offset_minutes BETWEEN 0 AND 10080);
ALTER TABLE householdhub.tasks ADD COLUMN IF NOT EXISTS reminder_local_time time;
ALTER TABLE householdhub.tasks ADD COLUMN IF NOT EXISTS reminders_from timestamptz NOT NULL DEFAULT now();

-- An event without an offset has no reminder.
ALTER TABLE householdhub.calendar_events ADD COLUMN IF NOT EXISTS reminder_offset_minutes integer CHECK (reminder_offset_minutes BETWEEN 0 AND 10080);
ALTER TABLE householdhub.calendar_events ADD COLUMN IF NOT EXISTS reminder_local_time time;
ALTER TABLE householdhub.calendar_events ADD COLUMN IF NOT EXISTS reminders_from timestamptz NOT NULL DEFAULT now();

-- A routine without a time has no reminder. Bit 0 of reminder_days is Sunday.
ALTER TABLE householdhub.routines ADD COLUMN IF NOT EXISTS reminder_time time;
ALTER TABLE householdhub.routines ADD COLUMN IF NOT EXISTS reminder_days smallint NOT NULL DEFAULT 127 CHECK (reminder_days BETWEEN 1 AND 127);
ALTER TABLE householdhub.routines ADD COLUMN IF NOT EXISTS reminders_from timestamptz NOT NULL DEFAULT now();

-- One row for each reminder that has come due, for one member. Rows are added only at the reminder time, so an edit or
-- completion before then has nothing to cancel. The unique key keeps restarts and overlapping passes from repeating one.
CREATE TABLE IF NOT EXISTS householdhub.reminders (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    recipient_id uuid NOT NULL REFERENCES householdhub.users(id) ON DELETE CASCADE,
    task_id uuid REFERENCES householdhub.tasks(id) ON DELETE CASCADE,
    occurrence_id uuid REFERENCES householdhub.task_occurrences(id) ON DELETE CASCADE,
    event_id uuid REFERENCES householdhub.calendar_events(id) ON DELETE CASCADE,
    routine_id uuid REFERENCES householdhub.routines(id) ON DELETE CASCADE,
    item_date date NOT NULL,
    item_at timestamptz,
    remind_at timestamptz NOT NULL,
    stale_at timestamptz NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    read_at timestamptz,
    CONSTRAINT reminders_item_check CHECK (num_nonnulls(task_id, event_id, routine_id) = 1 AND (task_id IS NULL) = (occurrence_id IS NULL)),
    CONSTRAINT reminders_once UNIQUE NULLS NOT DISTINCT (recipient_id, occurrence_id, event_id, routine_id, item_date, remind_at)
);
CREATE INDEX IF NOT EXISTS reminders_remind_at_idx ON householdhub.reminders(remind_at);
CREATE INDEX IF NOT EXISTS reminders_occurrence_idx ON householdhub.reminders(occurrence_id);

-- A browser that a member turned notifications on in. sending_until is a lease: a send that never finishes frees itself.
CREATE TABLE IF NOT EXISTS householdhub.notification_devices (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    user_id uuid NOT NULL REFERENCES householdhub.users(id) ON DELETE CASCADE,
    name text NOT NULL CHECK (length(name) BETWEEN 1 AND 100),
    endpoint text NOT NULL UNIQUE CHECK (length(endpoint) <= 2000),
    p256dh text NOT NULL,
    auth_secret text NOT NULL,
    enabled_at timestamptz NOT NULL DEFAULT now(),
    status text NOT NULL DEFAULT 'ready' CHECK (status IN ('ready','sent','retrying','expired')),
    failures integer NOT NULL DEFAULT 0,
    retry_at timestamptz,
    sending_until timestamptz,
    last_attempt_at timestamptz,
    last_sent_at timestamptz,
    last_error text
);
CREATE INDEX IF NOT EXISTS notification_devices_user_idx ON householdhub.notification_devices(user_id);

CREATE TABLE IF NOT EXISTS householdhub.reminder_pushes (
    reminder_id uuid NOT NULL REFERENCES householdhub.reminders(id) ON DELETE CASCADE,
    device_id uuid NOT NULL REFERENCES householdhub.notification_devices(id) ON DELETE CASCADE,
    pushed_at timestamptz NOT NULL,
    PRIMARY KEY (reminder_id, device_id)
);

GRANT SELECT, INSERT, UPDATE, DELETE ON householdhub.reminders, householdhub.notification_devices, householdhub.reminder_pushes TO householdhub_app;
COMMIT;
