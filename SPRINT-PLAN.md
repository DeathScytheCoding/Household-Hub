# Sprint Plan: Task Reminders and In-App Delivery

**Sprint status: Planned.** Backlog item P1-06. Implementation branch: `feat/task-reminders-in-app-delivery`. The completed prior sprint is archived at [Fixed-Calendar Recurrence and Occurrence History](docs/sprints/fixed-calendar-recurrence-and-occurrence-history.md).

## Starting point

One-time and recurring tasks have stable IDs, a notification-enabled flag, durable scheduled occurrences, and a background occurrence generator. The flag currently controls Dashboard Tasks Due; no reminder is delivered. Recurring occurrences store their scheduled local date/time, timezone, and resolved UTC due instant. The app has no service worker, push subscription, notification inbox, or reminder preferences. Schema migrations run under the database owner, not the app role.

## Sprint goal

Deliver a useful, private in-app reminder for every enabled, pending task occurrence at its configured time. Make generation durable and idempotent across worker restarts, while preserving task schedules, completion history, and the existing dashboard opt-out rule.

## Product decisions for this sprint

- Keep task notifications off by default for new tasks and preserve existing opt-in values. An enabled task gets one reminder per occurrence. Timed tasks default to the due instant; members can choose at due time, 15 minutes, 1 hour, or 1 day before. Date-only tasks default to 9:00 AM on the scheduled local date; members can choose a local reminder time. Show the task schedule timezone in the form.
- Personal-list reminders go to the active list owner. Shared-task reminders go to the active assignee when one is set; otherwise they go to every active household member. A removed member receives nothing. Reassignment affects reminders that have not yet been delivered; it does not expose earlier reminders to a new recipient.
- Each member can set optional quiet hours in the household timezone. A reminder due during quiet hours becomes visible at the next allowed time. A completed occurrence is not newly reminded. The inbox shows who a shared task is assigned to, where relevant.
- In-app delivery means a durable inbox item that appears on the dashboard and a dedicated notifications page, with an unread count and a link to the task. It does not mean browser, device, email, or push delivery. P1-10 owns those transports and broader notification platform behavior.
- If the worker was offline, it catches up on still-pending occurrences. Each occurrence retains a separate reminder record, while the inbox may group display by task. A completed occurrence, stopped future schedule, deleted task, or disabled notification setting must not create a new reminder.

## Scope and delivery order

1. **Data contract and owner-run migration**
   - Add an idempotent `006` migration for task reminder settings, member quiet hours, and an in-app notification ledger. Key delivery uniquely by occurrence, recipient, and reminder slot so retries cannot duplicate an inbox item. Keep the scheduled delivery time, actual delivery time, read time, and task/occurrence references. Preserve existing task and occurrence rows.
   - Define one-time and recurring timing from each occurrence's stored local date/time and timezone. Do not infer a date-only task from a midnight UTC timestamp; use an explicit setting for new date-only reminders and a documented migration default for existing tasks. Keep the runtime role on the minimum required tables and update fresh/existing-volume migration scripts.
2. **Scheduling and delivery**
   - Extend the bounded background pass to resolve reminder times through the occurrence timezone and to create due inbox records transactionally. Use the recurrence DST gap/overlap policy for a local reminder time. Lock or claim work safely across concurrent passes; continue in batches after downtime.
   - Recheck task opt-in, occurrence state, recipient activity, assignment, and quiet hours at delivery. Edits to timing or assignment replace future undelivered work without changing past delivery records. Reopening an occurrence does not replay an already delivered reminder.
   - Keep notification scheduling and read state separate from recurrence and completion state. Avoid writing task titles or other private content to logs.
3. **Member workflow**
   - Add timing controls to create/edit task forms only when notifications are enabled. Make the default and timezone clear on mobile and desktop. Add a member quiet-hours setting with server-side validation.
   - Add an authenticated notifications page and dashboard reminder section with unread count, read action, and task links. Enforce personal/shared visibility again on inbox reads and actions; a task deletion or account purge must not leave accessible private content.
   - Retain the Dashboard Tasks Due rule: notification-disabled tasks stay out of that section, while recurrence, list visibility, and occurrence history continue normally. Update UI text that currently says reminders are not sent.
4. **Verification and documentation**
   - Test one-time, date-only, timed, daily, weekly, monthly, yearly, and custom occurrences; multiple overdue occurrences; completion before reminder; late completion of an earlier occurrence; notification opt-out; schedule edits/stops; reassignment; removed-account recovery and purge; timezone and DST transitions; quiet-hour boundaries; restart catch-up; concurrent workers; and duplicate retries.
   - Exercise direct inbox and preference routes for authorization, CSRF/origin checks, invalid input, and removed users. Verify fresh and existing disposable database migrations, build and integration checks, and mobile/desktop keyboard flows.
   - Update the README and backlog with the delivered behavior and the remaining push/device limits. Record actual verification results here when the sprint is complete.

## Acceptance criteria

- An enabled task produces one durable in-app reminder for each pending occurrence at its configured time, even when an earlier occurrence remains pending. The same worker pass or request retried does not duplicate it.
- Timed and date-only reminders follow their documented local timezone rules, including daylight-saving gaps/overlaps. Quiet hours defer visibility without moving task due dates.
- Personal reminders reach only their active owner. Shared reminders follow assignment or reach active household members when unassigned. Personal history remains hidden during account recovery and is purged at expiry; shared task data survives creator removal.
- Members can configure timing and quiet hours, find and mark reminders read, and open the correct task. Notifications off means no new reminders and no Tasks Due dashboard entry, while recurrence and completion history continue.
- Automated checks and mobile/desktop review pass. The UI accurately identifies delivery as in-app; it makes no push or offline delivery promise.

## Boundaries and follow-on work

- P1-10 adds browser/PWA push, service-worker subscriptions, device permissions, delivery receipts/retries for external transports, and broader preferences. Test iOS installed-PWA and Android behavior early in that sprint.
- Multiple reminder slots per occurrence, snooze, email/SMS, and reminder escalation remain outside this sprint. The schema key includes a slot so later work can add more than one without replacing occurrence identity.
- Public deployment remains gated by the deferred network-isolation and off-host restore checks plus Security Foundations C and D.

## Verification record

To be filled in after implementation and review.
