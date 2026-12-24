# Sprint: Shared Calendar

Backlog item P1-08, without event reminders. Reminders (P1-06) are on hold until the rest of the MVP is ready.

## Delivered

- Personal and shared events with a title, optional location and notes, and either a start time with an optional end or a whole day. Events can span up to a year.
- A month view and a 30-day list. On phones the month shows a mark for each event and lists the chosen day below it.
- Repeating events on the same schedules as tasks. One date can be removed and put back.
- Links between events and tasks, shown on both.
- A dashboard section with today's events and the next seven days. It is hidden when there is nothing to show, and lists a repeating event once.
- Migration `010` adds the event, removed-date, and task-link tables.

## Rules

- Shared events follow shared pages: any active member can read, edit, and delete them. Only the creator can change whether an event is shared. A stale save is held with the member's text intact.
- Events store the local date and time that was entered, with its time zone, instead of a UTC instant. Occurrences are worked out when the calendar is shown, so nothing has to be generated in advance.
- Repeating events keep their local time across daylight-saving changes. A time that a clock change skips moves to the next valid time, and a repeated time uses the earlier one, as for tasks. All-day events keep their date in every time zone.
- Edits apply to every date of a repeating event. Changing its start date or repeat schedule clears its removed dates.
- A task link shows only to members who can open both the event and the task. The owner of a personal task sees a note when it is linked to a shared event.
- Personal events are hidden while an account is in recovery and deleted when it is purged. Shared events remain.

## Navigation

The phone bar holds five items at most, so Account and Members moved out of it. The phone header links to the account page, which links to household accounts.

## Upgrading

Run `scripts/Initialize-AuthSchema.ps1` to apply migration `010` before starting the new version. Until then, the home page shows "Setup required".

## Not included

- Event reminders, assigning events to members, turning events into tasks, and syncing with other calendars.
- Changing one date of a repeating event. Remove that date and add a separate event instead.
- Repeating on several weekdays with one event.

## Verification record

- Calendar checks cover repeats, month-end and leap-day dates, clock changes, time zones, removed dates, and rejected input. They run with the authorization checks in CI.
- `tests/HouseholdHub.Integration.ps1` passed against a fresh disposable database, covering event access, editing, stale saves, removed dates, task links, the dashboard, recovery, and purge. This local run used locally built stand-in images; CI builds the production images.
- The calendar, event, form, and dashboard pages were reviewed in Chromium at desktop and 390px widths. iPhone Safari was not tested.
