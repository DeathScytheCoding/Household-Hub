# Sprint: Reminders and Notifications

Backlog items P1-06 and P1-10, the event reminders of P1-08, the routine reminders of P1-09, and the reminders section of the dashboard (P1-03).

## Delivered

- Tasks, calendar events, and routines can each have a reminder. Due reminders appear on the dashboard, with those of the next 24 hours, and stay under **Notifications** for 30 days.
- Members can turn on push notifications per device, send a test, see each device's last result, and remove devices.
- Each member chooses which kinds of reminders they get and can set quiet hours.
- Migration `012` adds the tables and columns. It replaces the unreleased draft `006`.

## Rules

- **When:** timed items count back from their time; whole days keep the clock time across daylight-saving changes. Items with only a date are reminded at a chosen time, 9:00 AM by default. Tasks and events use their own time zone; routines and quiet hours use the household's.
- **Who:** personal items remind their owner. Shared events remind every active member. Shared tasks remind the assignee, or else whoever added the task, or else the list's owner for older tasks. A task assigned to a removed member reminds nobody until it is reassigned.
- **Defaults:** reminders are off for new items. Tasks already set to show on the dashboard start reminding at their due time after the upgrade, from then on only.
- **Every occurrence** of a repeating task or event gets its own reminder. The dashboard shows an item that was missed several times once.
- **Changes:** reminders are worked out from the current items every 30 seconds and recorded only when due, so nothing planned can go stale. Finishing, turning off, rescheduling, or reassigning an item also drops a reminder that is due but not yet sent. A reminder time that has already passed when an item is saved is not sent.
- **Late reminders:** after downtime, the last seven days are recorded in the app. Task and routine reminders are pushed up to 24 hours late, and event reminders until the event ends. Everything waiting for a device arrives as one notification with a count.
- **Quiet hours** hold pushes only. The dashboard still shows the reminder.
- **Retries:** a timeout or an error is tried again after 1, 2, 4, and up to 60 minutes. A send interrupted by a restart frees itself after two minutes. Retries reuse the same tag, so a repeat replaces the first notification. A timeout can therefore cause a second alert, but not a lost reminder.
- **Privacy:** a notification says only "Task reminder", "Calendar reminder", "Routine reminder", or a count. A browser belongs to the last member who turned it on. Removing an account stops its pushes at once.
- **Security:** only the known push services are contacted, checked when a device is added and again before each send, and redirects are not followed. The signing key is a file secret. Device addresses are not shown or logged.
- Tapping a notification opens its item, after signing in if needed.
- The service worker has no fetch handler and stores nothing. A new version shows "Update available" and waits for the member to reload.

## Upgrading

Run `scripts/Initialize-AuthSchema.ps1` before starting the new version. Push is optional; the README covers its setup.

## Not included

- Several reminder times per item, snooze, email or text messages, and titles in notifications.

## Verification record

- Unit checks cover reminder times, daylight-saving changes, quiet hours, message encryption (the RFC 8291 example), signing, refused addresses, and timeouts. They run in CI.
- `tests/Reminders.Integration.py` upgrades a database with existing tasks from `011` to `012`, then checks scheduling and delivery with a chosen clock and a pretend push service. It runs in CI.
- `tests/HouseholdHub.Integration.ps1` covers the pages, access, settings, devices, and the background pass.
- Chromium showed a notification from the service worker, and the pages were reviewed at desktop and 390px widths.
- Not yet tested: delivery through a real push service, and any real iPhone or Android device.
