# Sprint: Personal Routines

Backlog item P1-09, plus the routines section of the dashboard (P1-03).

## Delivered

- Each member can keep any number of named checklists under **Routines**. Items are typed one per line, can be reordered by moving lines, and can also be added from the checklist itself.
- One tap checks or clears an item. One tap on **Reset checklist** clears them all.
- A checklist can reset itself daily, weekly on a chosen day, or every set number of days, weeks, or months from a chosen date, at a chosen time. The default is daily at 4:00 AM, so a night routine that runs past midnight stays together.
- History lists each past run with the items that were finished and when. It can be turned off for a routine.
- The dashboard shows progress and the next item for each routine that has items. A routine can be left off the dashboard, and the section is hidden when there is nothing to show.
- Migration `011` adds the routine tables. `006` is reserved for task reminders and `010` for the calendar; `011` depends on neither.

## Rules

- Routines are always personal. No other member can open one, including administrators. They are hidden while an account is in recovery and deleted when it is purged.
- Resetting copies the checklist into history before clearing it. The app's database role can add and read history but cannot change or delete it. Only deleting the routine or its owner's account removes it.
- A reset with nothing checked is not recorded. If several scheduled resets pass before the routine is opened, one entry is recorded, at the first missed time.
- Scheduled resets are applied when the member next opens the app, before anything is shown or changed. No background job is involved, so a restart cannot miss one.
- Editing keeps the check marks of lines whose text is unchanged. Rewording a line clears its check mark.
- A routine can have up to 100 items of up to 200 characters.

## Upgrading

Run `scripts/Initialize-AuthSchema.ps1` to apply migration `011` before starting the new version. Until then, the home page shows "Setup required".

## Not included

- Routine reminders wait for the notification work (P1-06 and P1-10), which is on hold until the rest of the MVP is ready.

## Verification record

- Reset schedule checks cover first, missed, and custom dates, short months, and both clock changes. They run with the authorization checks in CI.
- `tests/HouseholdHub.Integration.ps1` passed against a fresh disposable database, covering access, editing, manual and missed scheduled resets, history, database permissions, recovery, and purge. This local run used locally built stand-in images; CI builds the production images.
- The routine, history, and dashboard pages were reviewed in Chromium at desktop and 390px widths. iPhone Safari was not tested.
