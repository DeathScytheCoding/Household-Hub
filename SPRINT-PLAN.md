# Sprint Plan: Household Lists and One-Time Tasks

**Sprint status: Complete for the scoped one-time task slice.** Personal/shared lists, one-time task workflows, the dashboard due-task section, and the simplified responsive list interface are implemented and verified. On phones, Add task opens a focused full-page form; on desktop, it opens a side composer. Each task has its own Edit control, and list settings are tucked under a disclosure. P1-04 recurrence and P1-06 reminder delivery remain follow-on work. The previous sprint is archived at [Responsive App Shell and PWA Foundation](docs/sprints/responsive-app-shell-and-pwa-foundation.md).

## Starting point

Members can sign in and use the responsive dashboard shell, but cannot store household content. The database has users, sessions, invitations, and account settings. The app has central role and personal/shared authorization helpers, but no resource endpoints. Schema migrations are applied by the database owner, while the runtime role has no schema creation rights.

## Sprint goal

Let a member create a personal or shared list, add and complete one-time tasks, and see relevant tasks on the dashboard. Make personal content private, preserve shared content when an account is removed, and make the entire flow practical on a phone.

## Scope and delivery order

1. **Data model and ownership boundary**
   - Add an idempotent `003` migration for lists, tasks, and durable completion records. Give lists a creator, name, optional description, and personal/shared visibility. Give tasks a stable ID, list ID, title, optional description, optional due date and time, priority, optional assignee, notification-enabled flag, completion state, and creation/update timestamps.
   - Define a single household timezone in configuration for displaying and interpreting task due times; store instants in UTC. Show the configured timezone in forms. Keep due time optional so date-only tasks remain unambiguous. Do not add recurrence fields or occurrence records until P1-05 defines that model.
   - Enforce personal/shared visibility in database queries and every read/write route. A personal list belongs to its creator; a shared list is available to active members. Shared task assignment may target only an active member. On account removal, keep shared lists, tasks, and completion history without a cascading user deletion; display a removed assignee as a former member and allow an active member to reassign or clear it. Personal lists must be hidden throughout recovery and deleted with their tasks and completion records at purge expiry; restoration before expiry reveals them again.
   - Update fresh-volume initialization and existing-volume migration instructions. Do not rely on app runtime schema privileges.
2. **List and task workflow**
   - Add a Lists destination to desktop and mobile navigation only when its route works. Members can create, rename, and delete their own personal lists; active members can manage shared lists. Require a deliberate confirmation before deleting a list and its tasks.
   - Provide list/detail pages with quick task entry and accessible forms for title, description, priority, due date/time, notification preference, and optional assignee. Keep the list view minimal: a per-task Edit control, a collapsed list-settings disclosure, a focused full-page task form on mobile, and a side composer on desktop. Support editing, completing, reopening, and deleting tasks. Keep completion history with completion time and actor, independent of activity-log retention.
   - Validate lengths, dates, IDs, list ownership, and assignees on the server. Preserve same-origin and CSRF checks for every mutation, encode user-entered text, and return safe errors. Make repeated completion requests idempotent so they do not create duplicate history entries.
3. **First actionable dashboard section**
   - Replace the generic task placeholder with overdue and due-today one-time tasks that are visible to the member **and have notifications enabled**, as required by the product spec. Link each row to its task and offer a direct completion action. Exclude completed tasks and tasks with notifications disabled; those remain visible in their lists.
   - Show a clear path to create a list or task when there is no task data. Hide empty task sections and leave calendar, routines, alerts, and reminders absent until their modules exist.
4. **Verification and documentation**
   - Add integration checks for personal/shared access, direct URL and mutation authorization, removed-account visibility/restoration/purge, shared content survival, assignee behavior, CSRF/origin, input validation, and completion history. Cover date boundaries in the configured timezone and dashboard filtering.
   - Run the build and existing CI checks against a fresh disposable Compose database, then exercise the idempotent migration against an existing disposable volume. Inspect the list, task, and dashboard flows at narrow and wide widths with keyboard access.
   - Update README and backlog with delivered behavior, migration steps, and the remaining recurrence and notification limits.

## Acceptance criteria

- An active member can create a personal or shared list and complete a one-time task from a phone or desktop. A task can be reopened without losing its prior completion record.
- A member cannot read or change another member's personal list or task through either navigation or direct requests. Shared content remains usable after its creator is removed.
- Removing an account immediately hides that member's personal content. Restoring it within the recovery window restores access; expiry purges it while retaining shared lists, tasks, and completion history.
- Dashboard task rows include only visible, incomplete, notification-enabled tasks due today or overdue in the configured household timezone. Empty sections are absent.
- Every state-changing route enforces an active session, origin/CSRF checks, server-side validation, and resource authorization. Automated checks and mobile/desktop review pass.

## Boundaries and follow-on work

- This sprint completes **one-time task behavior**, not all of P1-04. P1-05 adds fixed-calendar recurrence, missed-occurrence history, and schedule-specific timezone rules. P1-06 adds reminder scheduling and delivery. The notification-enabled setting controls dashboard inclusion now; no reminder is sent in this sprint, and the UI must say so clearly.
- P1-03 remains partial until calendar events, reminders, alerts, and routines can supply their sections. Do not show fabricated data or inactive links.
- Knowledge-page links, attachments, and subtasks are outside this sprint. Knowledge-page links belong with P1-07; subtasks are excluded by the product specification.
- A dedicated task detail view is follow-on task work under P1-04. Keep task titles as the future entry point, with Complete and Edit as distinct actions. Add wiki-page relationships and the linked-page picker with P1-07, where private-page access checks can be implemented together with page visibility. Do not ask users to type Markdown links into descriptions.
- Public deployment remains gated by the deferred host network-isolation and off-host restore checks plus Security Foundations C and D.

## Verification record

- The release Docker image and PostgreSQL image built successfully. A fresh disposable Compose project started healthy; migrations `001`–`003` were reapplied without errors, confirming idempotency.
- `tests/HouseholdHub.Integration.ps1` passed against the isolated disposable database, including personal/shared list access, task creation and assignment, dashboard inclusion and completion filtering, idempotent completion, reopen history preservation, invalid CSRF rejection, account recovery hiding, shared-content retention, and expired-account purge of personal content.
- `dotnet run --project tests/HouseholdHub.AuthorizationChecks.csproj --configuration Release -p:NuGetAudit=false` passed for administrator, standard-user, ownership, shared-resource, anonymous, and forwarded-proxy checks.
- `dotnet build HouseholdHub/HouseholdHub.csproj --no-restore -p:NuGetAudit=false` succeeded with zero warnings and errors. The in-app browser verified list navigation, desktop task-composer opening, task creation/editing, list settings, and the mobile full-page Add task flow at 390 px. Browser testing exposed and verified a fix for the CSP-blocked desktop Add task handler.
- Docker emitted a warning that the preexisting `household-hub-proxy` network belongs to the normal project. The full integration run used an isolated Compose project with its own backend network and disposable data volumes; that test project was removed after verification. The existing household data volume was retained.
