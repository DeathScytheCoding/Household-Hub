# Sprint 03: First Patch

| Field | Value |
| --- | --- |
| Status | Ready to merge |
| Branch | `sprint/03-first-patch`, cut from `main` at `24b0466` |
| Planned | 2026-12-25 |
| Approved | 2026-12-25, asked for directly by the user (D-021) |
| Review passed | 2026-12-26 |
| Version | v0.1.0 → v0.2.0 |
| Points | planned 20 (capacity 20), 26 with B-023 and B-024; completed: 26 |
| Sprint goal | The problems that the user found in the first days of use are fixed, and reminders can also arrive through ntfy |
| Traceability | SPEC §3.3, §7, §8; D-021 to D-024 |
| Carried in | Retro action: suggest the constant naming rules and a PowerShell section for dev-standards (User, still open) |
| Not in this sprint | Household-wide search (P2-07); one Household Hub image; What's Growing On? tasks; C# cleanup (B-007, B-008) |

## Why this sprint

The user has used the app since it was installed and listed what gets in the way. These fixes come before new features.

## Plan decisions for the user

| ID | Question | Recommendation |
| --- | --- | --- |
| S03-Q1 | none; the user settled the open points while listing the changes (D-022, D-023) | |

## Items

Work in this order. Status is tracked on `KANBAN.md`; this table records what proves each item is done.

| ID | Title | Type | Points | Branch | Evidence of done |
| --- | --- | --- | --- | --- | --- |
| B-018 | Back navigation and breadcrumbs | feat | 5 | `feat/back-navigation-and-breadcrumbs` | `PageTrailChecks`; integration test; clicked through at desktop and phone size |
| B-019 | Settings save feedback | feat | 2 | `feat/settings-save-feedback` | Integration test; changed, changed back and saved in a browser |
| B-020 | Image upload dialog | feat | 3 | `feat/image-upload-dialog` | Integration test; dialog opened, cancelled, refused and used in a browser |
| B-021 | Image view with no way back | fix | 2 | `fix/image-view-with-no-way-back` | Integration test, route access test; image and PDF opened with the installed iPhone app imitated. A real iPhone is left (K-007) |
| B-022 | ntfy notifications | feat | 8 | `feat/ntfy-notifications` | `NtfySenderChecks`, 4 new reminder checks, integration and route access tests; a test message arrived on a real ntfy server |
| B-023 | Demo-like dashboard | fix | 3 | `fix/demo-like-dashboard` | Integration test; used in a browser with no, one and several lists |
| B-024 | Due tasks missing from dashboard | fix | 3 | `fix/due-tasks-missing-from-dashboard` | `TaskDueChecks`; integration test with a date-only task and no reminder |

## Acceptance criteria

### B-018 Back navigation and breadcrumbs

- [x] On a wide screen, every page below a section has a back button at the top left that opens its parent page, in near-black text with an arrow
- [x] On a phone, a page directly below a section in the bottom bar has no back button, and every deeper page has one
- [x] On a phone, the pages that the bottom bar does not reach (notifications and household accounts) lead back to Account
- [x] On a wide screen, the top line reads Home / Pages / page name, and every part except the last is a link
- [x] The old "Back to..." links are replaced by the new button

### B-019 Settings save feedback

- [x] After saving notification settings, list settings, the recovery window or the activity retention, "Saved" appears next to the button
- [x] The save button is grey until a value differs from the saved one, and grey again when it is changed back
- [x] Without JavaScript the forms still work

### B-020 Image upload dialog

- [x] A page without files shows no images and files section
- [x] "Add images" opens a dialog that accepts images and PDFs and can be closed without adding anything
- [x] Files that were already added stay visible on the page
- [x] When a file is refused, the dialog is open again and says why

_2026-12-26, after trying the nightly, the user asked for a cleaner page (D-025). "Add images" moved into Edit page, and these were added:_

- [x] An opened page offers no adding, linking, removing or deleting, and shows no section for files or related pages it does not have
- [x] Pages are linked only at the bottom of Edit page
- [x] Text typed in the editor is kept when a file or link is added before saving
- [x] Without JavaScript the same form can still be reached

### B-021 Image view with no way back

- [x] Opening an image from a page shows it in the app with a visible back button, on phones too
- [ ] Nothing in the app opens a bare file in place of the app on an iPhone
- [x] Only members who can open the page can open the image view

### B-022 ntfy notifications

- [x] An administrator sets one server address, which may be private, and an optional access token. The token is never shown again
- [x] Each member chooses a topic under Notifications, can send a test, and can turn ntfy off
- [x] ntfy gets the same reminders as a device with push: quiet hours, one message for several reminders, retries after a failure, and nothing old after it is turned on
- [x] Messages name no task, event or person, and tapping one opens the reminder
- [x] Members cannot make the app send requests to any other address, and redirects are not followed
- [x] A saved token is never sent to a different server
- [x] It works without a push key, in Docker Compose and in the Portainer stack

### B-023 Demo-like dashboard

_Added 2026-12-26, asked for by the user after trying the nightly (D-026)._

- [x] The dashboard has no welcome card
- [x] Tasks due come first, and empty sections are not shown
- [x] A task, event, page or routine can be started from the dashboard with one tap, plus choosing a list when there are several

### B-024 Due tasks missing from dashboard

_Added 2026-12-26, asked for by the user before the merge (D-027)._

- [x] Every due or overdue task is on the dashboard, with or without a reminder
- [x] A task with a date and no time shows no time, says "Due today" on its day, and is overdue only afterward
- [x] Editing such a task does not give it a time

## Risks and dependencies

| Risk or dependency | Effect | Plan |
| --- | --- | --- |
| No iPhone here | How the installed app behaves can only be imitated in a browser | Leave the phone checks to the user, with steps |
| ntfy adds a database column (migration 013) | A nightly stack updates its database | The column is optional, so `latest` still works with the updated database, and ignores ntfy |
| The app can now send requests to a private address | A member could try to reach other machines | Only an administrator sets the address; members choose a topic from a narrow set of characters |
| New dependencies | none | |

## Expected version bump

MINOR, v0.2.0: new features. It is made when the user approves the merge, because more fixes may join this sprint first.

## Verification commands

```
python scripts/code_style.py check
dotnet test tests/recurrence-checks/HouseholdHub.RecurrenceChecks.csproj -c Release
python tests/Reminders.Integration.py
pwsh -File tests/HouseholdHub.Integration.ps1
python tests/RouteAccess.Integration.py
python tests/PortainerStack.Integration.py
```

---

## Checkpoints

One row per working session. Keep entries short and factual.

| Date | Done since last checkpoint | Next | Blockers / decisions needed | Goal confidence |
| --- | --- | --- | --- | --- |
| 2026-12-25 | Sprint planned and started | B-018 | none | High |
| 2026-12-25 | B-018 to B-022 built and tested; nightly build started | The user tries the nightly build | Fixes the user asks for, then approval to merge | High |
| 2026-12-26 | Cleaned up knowledge pages after the user tried the nightly | The user tries the new nightly | Approval to merge | High |

## Review

- **Date:** 2026-12-26
- **Outcome:** Accepted with items left to verify

| Check | Result | Notes |
| --- | --- | --- |
| Acceptance criteria, every item | Pass, one left | B-021: opening files in the installed iPhone app was only imitated (K-007) |
| Test suite | Pass | Unit, container, route access, reminder and Portainer tests here; CI runs all of them again |
| Formatter | Pass | |
| Linter | Pass | |
| Full diff read (style, debug code, secrets) | Pass | |
| Security audit | Pass | No vulnerable packages |
| Branch and commit rules | Pass | Every commit message passes the hook |
| README and docs up to date | Pass | |
| KANBAN.md matches reality | Pass | |
| Checks that could not run here | Left to CI | Semgrep, the page scan and the image scans (K-001) |

### Problems found and fixed

- After trying the nightly, the user asked for cleaner pages, a plain dashboard and due tasks that always show: built as changes to B-020 and as B-023 and B-024

### Left for the user to verify

- B-021, B-022 and B-023, with the steps on `KANBAN.md`

### Carried over

- none

## Retrospective

### What worked

- A nightly build let the user try each change and correct it before anything reached `latest`

### What did not work

- The first version of the clean page still showed options that the user wanted out of the way
- Old behaviour that hid due tasks was only noticed after the dashboard was redesigned

### Improvement actions

Carried into the next sprint's plan.

| Action | Owner | Due | Status |
| --- | --- | --- | --- |
| Suggest the constant naming rules and a PowerShell section for dev-standards | User | When convenient | Open |

### Added to LESSONS.md

- Forms outside the editor reload the edit page; typed text must be kept
