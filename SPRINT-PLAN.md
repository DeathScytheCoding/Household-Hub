# Sprint Plan: Fixed-Calendar Recurrence and Occurrence History

**Sprint status: Complete.** Backlog item P1-05. Implementation branch: `feat/fixed-calendar-recurrence`. The prior sprint is archived at [Household Lists and One-Time Tasks](docs/sprints/household-lists-and-one-time-tasks.md).

## Starting point

Members can create personal and shared lists, manage one-time tasks, and see notification-enabled due tasks on the dashboard. A task has one UTC `due_at`, a current completion state, and completion records that are not tied to scheduled occurrences. The current form accepts a due date with an optional time, but the database does not retain whether a time was entered. The household timezone is configured as `HouseholdTimeZone`. Schema changes are applied by the database owner; the app runtime role cannot create schema.

## Sprint goal

Let members repeat tasks on a fixed local-calendar schedule, complete individual occurrences without moving future due dates, and see one consolidated task with an accurate missed count and durable occurrence history. Keep one-time task behavior and personal/shared access intact.

## Scope and delivery order

1. **Schedule contract and migration**
   - Define daily, weekly, monthly, yearly, and custom every-N-days/weeks/months/years schedules. Anchor each schedule to its original local date, optional local time, and stored timezone ID. A recurring task requires a start due date; a date-only recurrence stays date-only. A weekly schedule repeats on the anchor weekday. Monthly and yearly schedules use the original day, clamping to the final day of a shorter month or year without drifting the anchor. Reject invalid interval values and dates on the server.
   - Add an idempotent `004` owner-run migration for recurrence rules and occurrence records, with a unique `(task_id, scheduled_local_date, scheduled_local_time)` identity or equivalent stable occurrence key. Store each occurrence's scheduled local date/time and resolved UTC instant, state, completion actor/time, and timestamps needed for history. Preserve one-time tasks and existing `task_completions`; do not reinterpret old midnight `due_at` values as proof that a time was entered. Extend initialization and existing-volume migration instructions and grant only required runtime table rights.
   - Keep the task ID stable. Define how creating, editing, and stopping recurrence affects future occurrences: completed history stays immutable; a schedule edit applies to future uncompleted occurrences, with an explicit effective date and no duplicate occurrence keys. A one-time task can become recurring only after a member supplies a valid anchor. Do not silently convert completed one-time history into recurring occurrences.
2. **Calendar engine and durable occurrence generation**
   - Implement calendar arithmetic independently of completion time. Resolve each local date/time through the stored timezone. For a spring-forward gap, move that occurrence to the first valid local time after the gap; for a fall-back overlap, choose the earlier instant once. Later occurrences return to the configured wall time. Record the resolution so a timezone configuration change does not rewrite past due instants.
   - Generate due occurrences and the next upcoming occurrence through a bounded, idempotent background pass, independent of a member opening the app. On restart or downtime, catch up in batches; use a database uniqueness constraint and transaction/locking rules so retries and concurrent passes cannot duplicate rows. Keep generation bounded for long-running schedules and large downtime gaps, with a continuation path.
   - Complete the oldest outstanding occurrence (or the next upcoming one when none is due) using its occurrence ID in the form and an atomic state transition. Retrying the same submitted ID is a no-op; it must not complete the next occurrence. A late completion never changes the schedule. If another due occurrence is already pending, the consolidated task remains overdue immediately. Reopening targets the specific completed occurrence and retains its completion history.
3. **Member workflow and dashboard**
   - Add recurrence controls to the existing mobile task form and desktop composer/edit flow, showing the household timezone and explaining the selected interval. Show the interval input only for custom every-N schedules; fixed daily, weekly, monthly, and yearly schedules use an interval of one. Display priority as a text-labeled colored pill in task rows and details. Keep one visible row per task in a list or dashboard. Count each uncompleted occurrence whose scheduled instant has passed as missed; show that count, the oldest outstanding due date, elapsed overdue time, and clear red overdue styling. Show the next scheduled date when nothing is due. Do not present multiple duplicate task rows.
   - Add a minimal task detail view reached from the task title for both one-time and recurring tasks. Show the recurrence rule where applicable, scheduled due dates, completion date/time and actor, late completion, and missed/pending occurrences. Keep Complete and Edit as separate controls. Apply the same list-level authorization to history and direct occurrence actions.
   - Include a recurring task in Dashboard Tasks Due only when it is visible, has notifications enabled, and has an outstanding occurrence due today or earlier in its schedule timezone. A notification-disabled recurring task still generates occurrences, appears in its list, and retains history. Keep the UI explicit that reminder delivery is not implemented.
4. **Verification and documentation**
   - Test daily/weekly/monthly/yearly/custom generation, the 31st across short months, leap day, spring/fall clock changes, date-only schedules, late completion, multiple missed occurrences, early completion, restart/catch-up, concurrent generation, duplicate completion requests, schedule edits, a stopped schedule with overdue pending occurrences retained, date/time edits scoped to this occurrence or all future occurrences, and completion/reopen event history. Assert one visible row and correct dashboard filtering.
   - Extend integration checks for personal/shared history access, removed-account recovery and purge, shared-content survival, CSRF/origin protection, invalid recurrence input, and direct occurrence mutation authorization. Verify the migration on fresh and existing disposable databases, run the build and existing checks, and review mobile/desktop and keyboard flows.
   - Update the README and backlog when the behavior is delivered, including timezone rules, migration steps, and reminder limitations. Record verification results in this plan at sprint completion.

## Acceptance criteria

- A member can create and edit a recurring personal or shared task on mobile and desktop, using each supported cadence, and can see its next scheduled date and history.
- Completing a Monday task on Thursday leaves the next occurrence on the following Monday. If that Monday is already past, the task remains immediately overdue. Repeated submission of the same completion does not advance another occurrence.
- A task missed several times occupies one list/dashboard row, with the correct missed count and oldest overdue date. Every scheduled occurrence and its completion actor/time remains available in history.
- Monthly 31st and yearly leap-day schedules clamp correctly without drifting. Recurrence preserves local wall time across daylight-saving changes under the documented gap/overlap policy.
- Personal occurrence data is inaccessible to other members; shared history survives creator removal. Account recovery and purge preserve the existing visibility and retention rules.
- Existing one-time tasks continue to work. Notification opt-out does not stop recurrence or history, and no reminder delivery is implied. Automated checks and mobile/desktop review pass.
- Task priority is visible as a labeled colored pill in task rows and details. The interval input appears only when a custom every-N recurrence is selected. Editing recurring date/time offers “this occurrence only” or “this and future occurrences.” The first moves the oldest pending occurrence without changing the recurrence anchor; the second starts a new schedule version.

## Boundaries and follow-on work

- P1-06 adds reminder timing and delivery for every occurrence, including idempotent delivery, preferences, and quiet hours. This sprint records occurrence identity so that work can key notifications to a specific scheduled occurrence; it does not send notifications.
- Intentional skip, moving a single occurrence, and per-occurrence snooze are unresolved product choices and are excluded. Completing an occurrence is the only action that clears it; stopping the schedule prevents future occurrences without erasing history.
- Knowledge-page links and the linked-page picker remain P1-07. The minimal task detail view in this sprint shows recurrence history only.
- Public deployment remains gated by the deferred host network-isolation and off-host restore checks plus Security Foundations C and D.

## Verification record

- `dotnet build HouseholdHub/HouseholdHub.csproj --no-restore -p:NuGetAudit=false` — passed with 0 warnings and 0 errors.
- `dotnet test tests/recurrence-checks/HouseholdHub.RecurrenceChecks.csproj --configuration Release --no-restore -p:NuGetAudit=false` — passed, 10 recurrence checks. Covers weekly/daily/custom calendar arithmetic, month-end/leap-year clamping, date-only occurrences, invalid dates, and daylight-saving gaps/overlaps.
- `dotnet run --project tests/HouseholdHub.AuthorizationChecks.csproj --configuration Release --no-restore -p:NuGetAudit=false` — passed administrator, standard-user, ownership, shared-resource, anonymous, and trusted-proxy checks.
- `tests/HouseholdHub.Integration.ps1` — passed against a fresh disposable Compose database. Reapplied migrations `001`–`005`; verified invalid anchor rejection, recurring creation, late and early completion, same-ID idempotency, next-date preservation, schedule versioning and immutable prior history, a 300-day restart catch-up over the 250-row batch limit, concurrent generation with unique sequence keys, recurrence stop with history retained, personal/shared access, one-time completion/reopen/detail history, account recovery/purge, CSRF/origin checks, and security headers.
- Reviewed the task list, detail, and recurrence form in the desktop viewport and at a 390px mobile viewport. The mobile form kept native labeled controls and the detail page exposed only the oldest pending occurrence as actionable. Recurring date/time edits offer a radio choice between one occurrence and future occurrences.
- `git diff --check` — passed.
