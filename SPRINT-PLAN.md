# Sprint Plan: Task Reminders and Minimal Push Delivery

**Sprint status: Implementation in progress.** Backlog item P1-06. Working branch: `feat/task-reminders-in-app-delivery`. The completed prior sprint is archived at [Fixed-Calendar Recurrence and Occurrence History](docs/sprints/fixed-calendar-recurrence-and-occurrence-history.md).

## Starting point

One-time and recurring tasks have stable IDs, a notification-enabled flag, durable scheduled occurrences, and a background occurrence generator. The flag currently controls Dashboard Tasks Due; no reminder is delivered. Recurring occurrences store their scheduled local date/time, timezone, and resolved UTC due instant. The app has a manifest but no service worker, app-managed cache, push subscription, notification inbox, or reminder preferences. Schema migrations run under the database owner, not the app role.

## Sprint goal

Deliver a useful, private reminder for every eligible task occurrence at its configured time, including one real PWA push path. Make generation durable and idempotent across worker restarts, while preserving task schedules, completion history, and the existing dashboard opt-out rule. Build only the push platform needed to deliver and verify task reminders; leave calendar, wiki, and a full notification settings screen out.

## Product decisions for this sprint

- Keep task notifications off by default for new tasks and preserve existing opt-in values. An eligible enabled task occurrence gets one reminder. Completing the next upcoming occurrence early completes that occurrence and cancels its unsent reminder; it does not change later scheduled occurrences. Timed tasks default to the due instant; members can choose at due time, 15 minutes, 1 hour, or 1 day before. Date-only tasks default to 9:00 AM on the scheduled local date; members can choose a local reminder time. Show the task schedule timezone in the form.
- Proposed recipient defaults: personal-list reminders go to the active owner; assigned shared-task reminders go to the active assignee; unassigned shared-task reminders go to the active task creator. Record the task creator explicitly because the current task schema does not. A removed member receives nothing until assignment or ownership is resolved. Reassignment affects reminders that have not yet been delivered; it does not expose earlier reminders to a new recipient.
- Each member can set optional quiet hours in the household timezone through a small account control. A reminder due during quiet hours waits for an allowed time; the worker must avoid a burst of stale pushes afterward. A previous missed occurrence must not suppress the next occurrence's reminder.
- Keep a durable in-app record with a task link and add the minimum PWA push subscription, service worker, and delivery path needed for a real reminder. Default lock-screen text is generic and contains no task title, description, assignee, or other household content. Show each device's permission, subscription, and last known server delivery state clearly; do not call a push delivered merely because the push service accepted it.
- If the worker was offline, it catches up in bounded batches and avoids a burst of stale pushes. At recovery, snapshot a cutoff, process all eligible reminders due by that cutoff, and create a separate in-app record for each occurrence. Then send at most one generic push per recipient/device for that recovery window, keyed for retry deduplication: one reminder can use the normal generic text, while multiple reminders use a count such as “You have 3 task reminders.” Apply the same grouping after quiet hours. Count eligible reminders, not pushes actually received by an offline device. A stopped future schedule, deleted task, completed occurrence, or disabled notification setting must not create a new reminder.
- **Open decision — isolated late reminders:** define the age threshold and whether an old eligible reminder should send immediately, be canceled, or join a later summary. The current implementation provisionally sends still-pending reminders in bounded generic batches and sets a one-hour push TTL; keep that behavior provisional until reviewed with device testing. The server records push-service acceptance or failure but does not require a device receipt or read acknowledgement.
- Keep the new service worker focused on push and notification taps; do not add a fetch handler or CacheStorage for authenticated pages or household data. Serve those pages from the network and make static assets revalidate or use versioned URLs. Detect a new app build or waiting worker and show a top “Update available — Reload” banner. Reload only when the member chooses it, so an open task form is not discarded automatically.

## Scope and delivery order

1. **Data contract and owner-run migration**
   - Add an idempotent `006` migration for task creator identity, reminder settings, member quiet hours, device subscriptions, and a durable reminder/delivery ledger. Key reminder identity by occurrence, recipient, and slot; key push delivery items by reminder and device so retries and restarts reuse the same durable batch. Keep the scheduled time, attempt and status timestamps, task/occurrence references, and a durable counted batch. Require creator identity for new tasks; prerelease data does not need a compatibility backfill.
   - Define one-time and recurring timing from each occurrence's stored local date/time and timezone. Do not infer a date-only task from a midnight UTC timestamp; use an explicit setting for new date-only reminders. Keep the runtime role on the minimum required tables and update fresh-install migration scripts.
2. **Scheduling and delivery**
   - Extend the bounded background pass to resolve reminder times through the occurrence timezone and to queue due reminder records transactionally. Use the recurrence DST gap/overlap policy for a local reminder time. Lock or claim work safely across concurrent passes. After downtime or quiet hours, batch up to 100 eligible reminder records per device into one generic counted push per pass; later batches wait for the next pass to prevent bursts.
   - Recheck task opt-in, occurrence state, recipient activity, assignment, and quiet hours immediately before sending. Completing the next upcoming occurrence early cancels its unsent reminder atomically with completion; recheck at send time to close races. Cancel stale queued reminders after a task edit, schedule change, recipient change, or opt-out; preserve past delivery records. Reopening an occurrence does not replay an already delivered reminder. Do not let an earlier missed occurrence block a later one.
   - Add only the PWA push pieces needed for task reminders: secure per-device subscription, a standards-based encrypted Web Push sender, a service-worker push handler, a generic notification with a stable deduplication tag, and a tap-through to the authorized task. Record push-service acceptance and failures separately from confirmed device display, which may not be observable.
   - Keep the worker at the same scope across releases so subscriptions persist. Use a build identifier and a worker update check on page load and when the app returns to the foreground. When a new version is ready, show the reload banner; on click, activate a waiting worker if present and reload once. Retire any old versioned static caches if a future release adds them, but do not cache authenticated responses in this sprint.
   - Keep notification scheduling and read state separate from recurrence and completion state. Avoid writing task titles or other private content to push payloads or logs by default.
3. **Member workflow**
   - Add timing controls to create/edit task forms only when notifications are enabled. Make the default and timezone clear on mobile and desktop. Add a member quiet-hours setting with server-side validation.
   - Add a compact dashboard reminder section with task links and clear per-device permission and push status in the account area. Do not build a full notification settings screen. Enforce personal/shared visibility again on reminder reads and actions; a task deletion or account purge must not leave accessible private content.
   - Retain the Dashboard Tasks Due rule: notification-disabled tasks stay out of that section, while recurrence, list visibility, and occurrence history continue normally. Update UI text that currently says reminders are not sent.
4. **Verification and documentation**
   - Test one-time, date-only, timed, daily, weekly, monthly, yearly, and custom occurrences; multiple overdue occurrences with independent records; early completion of the next upcoming occurrence and cancellation of its reminder; notification opt-out; schedule edits/stops; reassignment; removed-account recovery and purge; timezone and DST transitions; quiet-hour boundaries; restart catch-up; concurrent workers; and retry/restart deduplication. Test one counted summary push after multi-batch downtime or quiet hours, cancellation of queued reminders after an edit or opt-out, generic lock-screen content, and device status states. Resolve the isolated late reminder policy before calling it final.
   - Exercise reminder, subscription, and quiet-hours routes for authorization, CSRF/origin checks, invalid input, and removed users. Verify a fresh disposable database migration, build and integration checks, and mobile/desktop keyboard flows.
   - On an iPhone, install the PWA to the Home Screen over private HTTPS, grant notification permission, close the app, receive a real test task reminder, then tap it and confirm the correct authorized task opens. Record device/OS/browser conditions and observed push status. Keep the app private; do not change infrastructure or expose it publicly for this test.
   - Publish a new prerelease build in a private test environment while the installed PWA is open. Confirm the update banner appears, an unsaved form is not reloaded automatically, Reload loads the new build, and the push subscription and task tap-through still work. Confirm authenticated pages and household data are absent from CacheStorage.
   - Update the README and backlog with the delivered behavior and the remaining push/device limits. Record actual verification results here when the sprint is complete.

## Acceptance criteria

- An eligible enabled task occurrence produces one durable in-app reminder identity per recipient and one deduplicated push-delivery item per subscribed device, even when an earlier occurrence remains pending. Retry, worker restart, and concurrent passes reuse the durable delivery record and do not intentionally create duplicate visible notifications.
- Completing the next upcoming occurrence early cancels its unsent reminder and leaves the subsequent occurrence on its original schedule. After a worker gap or quiet hours, each still-eligible occurrence has its own in-app record while each recipient/device receives at most one generic counted summary push for the catch-up window.
- Timed and date-only reminders follow their documented local timezone rules, including daylight-saving gaps/overlaps. Quiet hours defer sending without moving task due dates or releasing a burst of stale pushes.
- Personal reminders reach only their active owner. Assigned shared reminders reach the assignee; unassigned shared reminders reach the creator. Personal history remains hidden during account recovery and is purged at expiry; shared task data survives creator removal.
- Members can configure timing and quiet hours, see a reminder record, and open the correct task. Each device shows its permission, subscription, and last known push status. Lock-screen text is generic by default. Notifications off means no new reminders and no Tasks Due dashboard entry, while recurrence and completion history continue.
- Queued reminders made stale by an edit, schedule change, reassignment, or opt-out are canceled before send. Automated checks, mobile/desktop review, and the private-HTTPS iPhone Home Screen push test pass.
- A new build prompts “Update available — Reload” without interrupting an open form. Reload activates the waiting worker when needed, loads current static assets, and keeps the device subscribed to task pushes. No authenticated page or household data is stored in the service-worker cache.

## Boundaries and follow-on work

- P1-10 expands the minimal task push path into broader notification platform support, additional item types, richer preferences, retention/cleanup, and device compatibility work, including Android. This sprint does only what is needed to deliver and verify one real task reminder on an iPhone.
- Multiple reminder slots per occurrence, snooze, email/SMS, and reminder escalation remain outside this sprint. The schema key includes a slot so later work can add more than one without replacing occurrence identity.
- Public deployment remains gated by the deferred network-isolation and off-host restore checks plus Security Foundations C and D.

## Verification record

- RFC 8291 Web Push encryption test vector: passed.
- Recurrence and reminder timing unit checks: 18 passed, including RFC 8291 payload encryption and VAPID JWT signature checks.
- Application build: passed with 0 errors; NuGet vulnerability metadata lookup warned because `api.nuget.org` was unreachable.
- PostgreSQL migration/integration checks and the private-HTTPS iPhone Home Screen test: not yet run in this environment.
- Open decision remains: isolated late-reminder age threshold and send/cancel/summary behavior.

To be filled in after implementation and review.
