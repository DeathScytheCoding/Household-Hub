-- Run as the householdhub database owner after migrations 001 through 003.
-- Safe to reapply to an existing PostgreSQL volume.
BEGIN;
-- Dates and times are the wall-clock values the member entered, in time_zone_id, so a repeating
-- event keeps its local time across daylight-saving changes. An all-day event has no times.
-- end_date is the last day of the event, not the day after it.
CREATE TABLE IF NOT EXISTS householdhub.calendar_events (
    id uuid PRIMARY KEY,
    owner_id uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    title text NOT NULL CHECK (length(title) BETWEEN 1 AND 200),
    location text NOT NULL DEFAULT '' CHECK (length(location) <= 200),
    notes text NOT NULL DEFAULT '' CHECK (length(notes) <= 4000),
    is_shared boolean NOT NULL DEFAULT false,
    start_date date NOT NULL,
    start_time time,
    end_date date NOT NULL,
    end_time time,
    time_zone_id text NOT NULL,
    frequency text NOT NULL DEFAULT 'none' CHECK (frequency IN ('none','daily','weekly','monthly','yearly','custom-days','custom-weeks','custom-months','custom-years')),
    interval_count integer NOT NULL DEFAULT 1 CHECK (interval_count BETWEEN 1 AND 999),
    until_date date,
    version integer NOT NULL DEFAULT 1,
    updated_by uuid REFERENCES householdhub.users(id) ON DELETE SET NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT calendar_events_personal_owner_check CHECK (is_shared OR owner_id IS NOT NULL),
    CONSTRAINT calendar_events_end_check CHECK (end_date >= start_date AND (start_time IS NOT NULL OR end_time IS NULL)),
    CONSTRAINT calendar_events_until_check CHECK (until_date IS NULL OR (frequency <> 'none' AND until_date >= start_date))
);
CREATE INDEX IF NOT EXISTS calendar_events_owner_idx ON householdhub.calendar_events(owner_id);
CREATE INDEX IF NOT EXISTS calendar_events_start_idx ON householdhub.calendar_events(start_date);

-- Single dates removed from a repeating event.
CREATE TABLE IF NOT EXISTS householdhub.calendar_event_skips (
    event_id uuid NOT NULL REFERENCES householdhub.calendar_events(id) ON DELETE CASCADE,
    occurrence_date date NOT NULL,
    PRIMARY KEY (event_id, occurrence_date)
);

CREATE TABLE IF NOT EXISTS householdhub.calendar_event_tasks (
    event_id uuid NOT NULL REFERENCES householdhub.calendar_events(id) ON DELETE CASCADE,
    task_id uuid NOT NULL REFERENCES householdhub.tasks(id) ON DELETE CASCADE,
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (event_id, task_id)
);
CREATE INDEX IF NOT EXISTS calendar_event_tasks_task_idx ON householdhub.calendar_event_tasks(task_id);

GRANT SELECT, INSERT, UPDATE, DELETE ON householdhub.calendar_events, householdhub.calendar_event_skips, householdhub.calendar_event_tasks TO householdhub_app;
COMMIT;
