# Household Hub Backlog

Every piece of planned work, and what "done" means for each one. Items are never deleted or renumbered.
**Status is not kept here**: it lives only on [KANBAN.md](KANBAN.md).

**IDs:** new items use `B-001`, `B-002`, and so on. Items brought in from older planning files keep their original IDs.

**Priority:** `P1` next, `P2` soon, `P3` someday.

**Estimate:** story points on the scale 1, 2, 3, 5, 8, 13, comparing items with each other, not hours.
`13` means the item must be split before a sprint takes it. `TBD` means investigation is needed first (make that an item).
Re-estimate when you learn something that changes the work, and keep a dated note of the old estimate.

**Type:** the commit type the item will be squash merged as: `feat`, `fix`, `refactor`, `perf`, `style`, `docs`, `test`, `build`, `ci`, `chore`.

**Title:** a short noun phrase naming the feature or fix. It becomes the branch name (`feat/login-page`) and the commit title (`feat: login page`).

**Requirements:** each item names the spec IDs it delivers (`F-2`, `AC-4`) from [../SPEC.md](../SPEC.md).
Work that is not in the spec yet gets a spec change and a decision first.

## Definition of Ready

An item may move from Proposed to Ready only when:

- Its outcome for the user is clear.
- It has an ID, type, priority, estimate and spec references.
- Its acceptance criteria are observable and testable.
- Its dependencies and known risks are written down.
- It is estimated at 8 points or fewer, or has been split.
- An agent could start it without inventing major requirements. (Investigation can itself be an item.)

## Index

| ID | Title | Type | Priority | Points | Requirements |
| --- | --- | --- | --- | --- | --- |
| B-001 | Dev standards setup | chore | P1 | 3 | none (project process) |
| B-002 | Project documents | docs | P1 | 5 | none (project process) |
| B-003 | Formatter and linter setup | build | P1 | 5 | none (project process) |
| B-004 | Code formatting | style | P1 | 3 | none (project process) |
| B-005 | README layout | docs | P1 | 2 | none (project process) |
| B-006 | Changelog | docs | P1 | 1 | none (project process) |
| B-007 | C# doc comments | docs | P2 | 8 | none (code style) |
| B-008 | C# line length | style | P2 | 5 | none (code style) |
| B-016 | Image publishing on request | ci | P1 | 2 | none (D-014) |
| B-017 | Nightly and stable image trains | ci | P1 | 3 | none (D-019) |
| B-018 | Back navigation and breadcrumbs | feat | P1 | 5 | SPEC §7 |
| B-019 | Settings save feedback | feat | P1 | 2 | SPEC §7 |
| B-020 | Image upload dialog | feat | P1 | 3 | SPEC §3.3 |
| B-021 | Image view with no way back | fix | P1 | 2 | SPEC §3.3 |
| B-022 | ntfy notifications | feat | P1 | 8 | SPEC §8 |
| B-023 | Demo-like dashboard | fix | P1 | 3 | SPEC §3.1 |
| B-024 | Due tasks missing from dashboard | fix | P1 | 3 | SPEC §3.1, §3.2 |
| SEC-01 | Hardened base deployment | feat | P1 | — | [SECURITY-SPEC](../security/SECURITY-SPEC.md) |
| SEC-02 | Target-host network checks | chore | P1 | — | [SECURITY-SPEC](../security/SECURITY-SPEC.md) |
| SEC-03 | Off-host backup and restore exercise | chore | P1 | — | [SECURITY-SPEC](../security/SECURITY-SPEC.md) |
| SEC-04 | Administrator setup and sessions | feat | P1 | — | [SECURITY-SPEC](../security/SECURITY-SPEC.md) |
| SEC-05 | Central authorization | feat | P1 | — | [SECURITY-SPEC](../security/SECURITY-SPEC.md) |
| SEC-06 | Request safety and activity log | feat | P1 | — | [SECURITY-SPEC](../security/SECURITY-SPEC.md) |
| SEC-07 | Security assurance pipeline | ci | P1 | — | [SECURITY-SPEC](../security/SECURITY-SPEC.md) |
| SEC-08 | Public deployment approval | chore | P1 | — | [SECURITY-SPEC](../security/SECURITY-SPEC.md) |
| P1-01 | Household accounts, roles, invitations, account removal/recovery, and retention | feat | P1 | — | SPEC §2 |
| P1-02 | Responsive mobile-first app shell and navigation | feat | P1 | — | SPEC §7 |
| P1-03 | Dashboard | feat | P1 | — | SPEC §3.1 |
| P1-04 | Todo lists and tasks | feat | P1 | — | SPEC §3.2 |
| P1-05 | Fixed-calendar recurrence and missed-occurrence history | feat | P1 | — | SPEC §3.2 |
| P1-06 | Task reminders and notification delivery | feat | P1 | — | SPEC §3.2, §8 |
| P1-07 | Household knowledge base | feat | P1 | — | SPEC §3.3 |
| P1-08 | Shared calendar | feat | P1 | — | SPEC §3.4 |
| P1-09 | Personal routines | feat | P1 | — | SPEC §3.5 |
| P1-10 | Notification platform support | feat | P1 | — | SPEC §8 |
| P2-01 | Quick capture inbox | feat | P1 | 5 | SPEC §4 |
| P2-02 | Shopping lists | feat | P1 | 8 | SPEC §4 |
| P2-03 | Lightweight household inventory | feat | P2 | 5 | SPEC §4 |
| P2-04 | Equipment registry | feat | P2 | 8 | SPEC §4 |
| P2-05 | Household maintenance | feat | P1 | 8 | SPEC §4 |
| P2-06 | Important dates and expiration tracking | feat | P1 | 5 | SPEC §4 |
| P2-07 | Global search | feat | P1 | 8 | SPEC §4 |
| P2-08 | Activity history | feat | P2 | 5 | SPEC §4 |
| P3-01 | Movie and television watchlists | feat | P3 | TBD | SPEC §5 |
| P3-02 | Bills and subscriptions | feat | P3 | TBD | SPEC §5 |
| B-009 | Pet care | feat | P3 | TBD | SPEC §6 |
| B-010 | Vehicle tracking | feat | P3 | TBD | SPEC §6 |
| B-011 | Gift lists | feat | P3 | TBD | SPEC §6 |
| B-012 | Household project tracker | feat | P3 | TBD | SPEC §6 |
| B-013 | Memory journal | feat | P3 | TBD | SPEC §6 |
| B-014 | Document storage | feat | P3 | TBD | SPEC §6 |
| B-015 | Additional integrations | feat | P3 | TBD | SPEC §6 |

## Items

<!--
### B-001 Login page

- **Type:** feat
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** F-1, AC-1
- **From idea:** Users should be able to sign in
- **Depends on:** none
- **Description:** A page where existing users sign in with email and password.
- **Acceptance criteria:**
  - A user with a valid email and password reaches the dashboard
  - A wrong password shows an error and does not say which field was wrong
  - The form works with the keyboard alone
- **Notes:** dated notes when the item changes (re-estimated, split, reworded), never erased
-->

### B-001 Dev standards setup

- **Type:** chore
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** none
- **Description:** The rules, commit hook, editor settings and pull request template from dev-standards 1.3.1, replacing the old commit rules.
- **Acceptance criteria:**
  - `AGENTS.md` holds every FIXED section of the 1.3.1 template character for character, and no `{{PLACEHOLDER}}` remains
  - Its Project notes record the two exceptions the user approved: Claude merges a sprint PR after the user approves that merge, and Claude credits and the "Requested by" line are allowed
  - The commit hook rejects a badly formatted message and accepts a correct one, with or without the credit lines
  - `.gitmessage` and the old commit rules are gone; `.editorconfig`, `.gitattributes`, the PR template and the `.gitignore` additions are in place
- **Notes:** none

### B-002 Project documents

- **Type:** docs
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** B-001
- **Description:** The specification, decisions, known issues, lessons and handoff files, and the old planning files converted into `docs/scrum/`.
- **Acceptance criteria:**
  - Every item of the old `BACKLOG.md` is in `docs/scrum/BACKLOG.md` with its ID and full scope text, and on `KANBAN.md` exactly once
  - Every old planning file is at the place listed in this sprint's plan, moved with `git mv` before it is edited
  - `docs/SPEC.md` keeps the wording and section numbers of `MASTER-DESIGN-SPEC.md` and has the "How to use this document" section
  - No link in a tracked Markdown file points to a file that is missing
- **Notes:** none

### B-003 Formatter and linter setup

- **Type:** build
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** B-001
- **Description:** `dotnet format`, Ruff, shfmt, ShellCheck and PSScriptAnalyzer, with pinned versions, plus the CI step if S01-Q3 is approved.
- **Acceptance criteria:**
  - One documented command each formats and checks C#, Python, shell and PowerShell
  - The linters report nothing except formatting that B-004 fixes; every rule turned off has a written reason
  - `HouseholdHub.csproj` has `<Version>0.1.0</Version>`, warnings are errors, and the app builds
  - If S01-Q3 is approved, CI fails when a file is not formatted or a linter reports a problem
- **Notes:** none

### B-004 Code formatting

- **Type:** style
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** B-003
- **Description:** The formatters run over the whole codebase, and nothing else in the commit.
- **Acceptance criteria:**
  - Every format check passes
  - The commit contains formatting only, and the generated pages behave the same: the full test suite passes after it
  - SQL migrations are unchanged
- **Notes:** none

### B-005 README layout

- **Type:** docs
- **Priority:** P1
- **Estimate:** 2
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** B-002, B-003
- **Description:** `README.md` in the dev-standards layout.
- **Acceptance criteria:**
  - The README has every section of the template, in order
  - All setup, upgrade, push, LAN, proxy and recovery instructions are still in the README or in a document it links to
- **Notes:** none

### B-006 Changelog

- **Type:** docs
- **Priority:** P1
- **Estimate:** 1
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** none
- **Description:** `CHANGELOG.md` for people who use the app.
- **Acceptance criteria:**
  - `CHANGELOG.md` follows the template and says that changes before versioning started were not recorded by version
  - It has no version heading, because this sprint makes no release
- **Notes:** none

### B-007 C# doc comments

- **Type:** docs
- **Priority:** P2
- **Estimate:** 8
- **Requirements:** none (code style)
- **From idea:** Plan the cleanup of the existing C# code as a future sprint too
- **Depends on:** B-004
- **Description:** Doc comments on the public C# members that lack them, 389 when sprint 01 was planned, and the missing-comment warning turned back on. Making a member `internal` or `private` is also a fix where nothing outside its file or project uses it.
- **Acceptance criteria:**
  - `HouseholdHub.csproj` no longer turns off warning CS1591, and the build has no warnings
  - Each comment says what the member does, its parameters, what it returns and what errors it can raise, where they apply
  - The full test suite passes
- **Notes:** 2026-12-25: requested by the user (D-010). Meant for the same sprint as B-008, after the next patch.

### B-008 C# line length

- **Type:** style
- **Priority:** P2
- **Estimate:** 5
- **Requirements:** none (code style)
- **From idea:** Plan the cleanup of the existing C# code as a future sprint too
- **Depends on:** B-004
- **Description:** The C# lines over 120 characters wrapped by hand, because `dotnet format` does not do it. There were 1,167 in the app and its tests when sprint 01 was planned.
- **Acceptance criteria:**
  - No C# line is over 120 characters, except where splitting a string would change the page or the SQL that it produces
  - CI fails when a new line is too long
  - The generated pages are unchanged, and the full test suite passes
- **Notes:** 2026-12-25: requested by the user (D-010). Meant for the same sprint as B-007, after the next patch.

### B-018 Back navigation and breadcrumbs

- **Type:** feat
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** SPEC §7
- **From idea:** Every detail page needs a clear way back; clickable breadcrumbs on every section
- **Depends on:** none
- **Description:** A back button at the top left of every page below a section, and breadcrumbs that are links. The phone app keeps relying on its bottom bar for the first level.
- **Acceptance criteria:**
  - On a wide screen, every page below a section has a back button at the top left that opens its parent page, in near-black text with an arrow
  - On a phone, a page directly below a section in the bottom bar has no back button, and every deeper page has one
  - On a phone, the pages that the bottom bar does not reach (notifications and household accounts) lead back to Account
  - On a wide screen, the top line reads Home / Pages / page name, and every part except the last is a link
  - The old "Back to..." links are replaced by the new button
- **Notes:** 2026-12-25: asked for by the user as part of the first patch

### B-019 Settings save feedback

- **Type:** feat
- **Priority:** P1
- **Estimate:** 2
- **Requirements:** SPEC §7
- **From idea:** Saving settings should confirm that it saved, and the save button should stay grey until something changes
- **Depends on:** none
- **Description:** Settings forms confirm a save, and their button is available only when there is something to save.
- **Acceptance criteria:**
  - After saving notification settings, list settings, the recovery window or the activity retention, "Saved" appears next to the button
  - The save button is grey until a value differs from the saved one, and grey again when it is changed back
  - Without JavaScript the forms still work
- **Notes:** 2026-12-25: asked for by the user as part of the first patch

### B-020 Image upload dialog

- **Type:** feat
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** SPEC §3.3
- **From idea:** Knowledge base pages should look clean when opened
- **Depends on:** none
- **Description:** An "Add images" button next to "Edit page" opens a dialog for adding a file, in place of the form on the page.
- **Acceptance criteria:**
  - A page without files shows no images and files section
  - "Add images" opens a dialog that accepts images and PDFs and can be closed without adding anything
  - Files that were already added stay visible on the page
  - When a file is refused, the dialog is open again and says why
  - Without JavaScript the same form can still be reached
- **Notes:** 2026-12-25: asked for by the user as part of the first patch

### B-021 Image view with no way back

- **Type:** fix
- **Priority:** P1
- **Estimate:** 2
- **Requirements:** SPEC §3.3
- **From idea:** Opening an image leaves no way back in the installed iPhone app (user, 2026-12-25)
- **Depends on:** B-018
- **Description:** Images open on a page inside the app with a back button. PDFs must not trap the installed iPhone app either.
- **Acceptance criteria:**
  - Opening an image from a page shows it in the app with a visible back button, on phones too
  - Nothing in the app opens a bare file in place of the app on an iPhone
  - Only members who can open the page can open the image view
- **Notes:** 2026-12-25: asked for by the user as part of the first patch

### B-022 ntfy notifications

- **Type:** feat
- **Priority:** P1
- **Estimate:** 8
- **Requirements:** SPEC §8
- **From idea:** ntfy notifications alongside push
- **Depends on:** none
- **Description:** Reminders through the household's own ntfy server, next to push, with the same reminders, quiet hours and generic text.
- **Acceptance criteria:**
  - An administrator sets one server address, which may be private, and an optional access token. The token is never shown again
  - Each member chooses a topic under Notifications, can send a test, and can turn ntfy off
  - ntfy gets the same reminders as a device with push: quiet hours, one message for several reminders, retries after a failure, and nothing old after it is turned on
  - Messages name no task, event or person, and tapping one opens the reminder
  - Members cannot make the app send requests to any other address, and redirects are not followed
  - A saved token is never sent to a different server
  - It works without a push key, in Docker Compose and in the Portainer stack
- **Notes:** 2026-12-25: asked for by the user as part of the first patch

### B-023 Demo-like dashboard

- **Type:** fix
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** SPEC §3.1
- **From idea:** The dashboard looks like a demo; it should be clean, show what needs doing and make adding things easy
- **Depends on:** none
- **Description:** A plain dashboard with quick add buttons in place of the welcome card.
- **Acceptance criteria:**
  - The dashboard has no welcome card
  - Tasks due come first, and empty sections are not shown
  - A task, event, page or routine can be started from the dashboard with one tap, plus choosing a list when there are several
- **Notes:** 2026-12-26: asked for by the user after trying the nightly

### B-024 Due tasks missing from dashboard

- **Type:** fix
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** SPEC §3.1, §3.2
- **From idea:** Due tasks should always show, and a task with only a date should simply say it is due today
- **Depends on:** B-023
- **Description:** Tasks without a reminder are hidden from the dashboard, and date-only tasks show "12:00 AM" and read as overdue on their due day.
- **Acceptance criteria:**
  - Every due or overdue task is on the dashboard, with or without a reminder
  - A task with a date and no time shows no time, says "Due today" on its day, and is overdue only afterward
  - Editing such a task does not give it a time
- **Notes:** 2026-12-26: asked for by the user before the merge

### SEC-01 Hardened base deployment

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** [SECURITY-SPEC](../security/SECURITY-SPEC.md)
- **Description:** Hardened base deployment: separate app/database containers, isolated networks, restricted app DB role, non-root app, read-only app filesystem, dropped capabilities, resource limits, health checks, persistent storage, and encrypted backup workflow
- **Depends on and exit condition:** Track the operator backup recovery separately under SEC-03
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: only steps for the user remain

### SEC-02 Target-host network checks

- **Type:** chore
- **Priority:** P1
- **Estimate:** —
- **Requirements:** [SECURITY-SPEC](../security/SECURITY-SPEC.md)
- **Description:** Verify target-host HTTPS proxy, restrictive forwarded-header trust, firewall and egress controls, and network isolation from public/LAN/app/DB vantage points
- **Depends on and exit condition:** Follow [Before going public](../security/go-live.md) and record evidence against [SECURITY-FOUNDATION-A-CHECKLIST.md](../security/SECURITY-FOUNDATION-A-CHECKLIST.md) before public exposure
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: only steps for the user remain

### SEC-03 Off-host backup and restore exercise

- **Type:** chore
- **Priority:** P1
- **Estimate:** —
- **Requirements:** [SECURITY-SPEC](../security/SECURITY-SPEC.md)
- **Description:** Verify off-host encrypted backup retention, recovery-key protection, and a restore exercise against a disposable deployment
- **Depends on and exit condition:** SEC-01; [Before going public](../security/go-live.md) step 5, before public exposure
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: only steps for the user remain

### SEC-04 Administrator setup and sessions

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** [SECURITY-SPEC](../security/SECURITY-SPEC.md)
- **Description:** First-run administrator setup, secure password hashing, optional future MFA, server-side sessions, secure cookies, CSRF protection, and session invalidation
- **Depends on and exit condition:** SEC-01; review again before public exposure
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: the work was built before story points were used

### SEC-05 Central authorization

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** [SECURITY-SPEC](../security/SECURITY-SPEC.md)
- **Description:** Central authorization and ownership enforcement for administrator/standard-user roles and personal/shared visibility
- **Depends on and exit condition:** SEC-04; keep cross-user access and role-escalation checks with each data module
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: the work was built before story points were used

### SEC-06 Request safety and activity log

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** [SECURITY-SPEC](../security/SECURITY-SPEC.md)
- **Description:** API validation, rate limiting, safe errors, security headers, and audit logging
- **Depends on and exit condition:** SEC-04; apply the same checks to each new route, and review again before public exposure
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1. Not estimated: the work was built before story points were used

### SEC-07 Security assurance pipeline

- **Type:** ci
- **Priority:** P1
- **Estimate:** —
- **Requirements:** [SECURITY-SPEC](../security/SECURITY-SPEC.md)
- **Description:** Security assurance pipeline: tests, static analysis, dependency/image/secret scans, Compose and Dockerfile checks, SBOM, provenance, and documented release gates
- **Depends on and exit condition:** SEC-01 and SEC-04/05; keep the map current
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1. Not estimated: the work was built before story points were used

### SEC-08 Public deployment approval

- **Type:** chore
- **Priority:** P1
- **Estimate:** —
- **Requirements:** [SECURITY-SPEC](../security/SECURITY-SPEC.md)
- **Description:** Public deployment approval: manual security review, auth/authorization and network isolation testing, reverse-proxy review, and resolution or approved exceptions for critical/high findings
- **Depends on and exit condition:** No public exposure before this item is complete
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1. Not estimated: only steps for the user remain

### P1-01 Household accounts, roles, invitations, account removal/recovery, and retention

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §2
- **Scope and acceptance criteria:** One household; configurable recovery window (30-day default); removed users cannot log in, personal content is hidden until restoration or deletion at expiry, and shared content always remains
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: the work was built before story points were used

### P1-02 Responsive mobile-first app shell and navigation

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §7
- **Scope and acceptance criteria:** Dashboard-first, installable PWA foundation, mobile bottom navigation, desktop sidebar, accessible touch targets
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: the work was built before story points were used

### P1-03 Dashboard

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §3.1
- **Scope and acceptance criteria:** Actionable today view for due/overdue tasks, calendar, reminders, alerts, and routine progress; hide irrelevant empty sections
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: the work was built before story points were used

### P1-04 Todo lists and tasks

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §3.2
- **Scope and acceptance criteria:** Multiple personal/shared lists; task fields, assignments, completion tracking, and notification preference
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: the work was built before story points were used

### P1-05 Fixed-calendar recurrence and missed-occurrence history

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §3.2
- **Scope and acceptance criteria:** Daily/weekly/monthly/yearly/custom; late completion never shifts schedule; month-end clamping; one visible task for missed occurrences with per-occurrence history
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: the work was built before story points were used

### P1-06 Task reminders and notification delivery

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §3.2, §8
- **Scope and acceptance criteria:** Per-task opt-in, configurable reminder times, each scheduled occurrence notified; notification-disabled tasks remain scheduled/tracked but are omitted from Dashboard Tasks Due
- **Notes:** converted from the old backlog on 2026-12-25; old priority P0. Not estimated: the work was built before story points were used

### P1-07 Household knowledge base

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §3.3
- **Scope and acceptance criteria:** Rich text, personal/shared pages, categories, search, images/files, and explicit links to tasks/pages; include the task linked-page picker and task-detail link rendering, with a warning before exposing a private page from a shared task
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1. Not estimated: the work was built before story points were used

### P1-08 Shared calendar

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §3.4
- **Scope and acceptance criteria:** Personal/shared events, monthly and list views, recurring/all-day events, reminders, locations/notes, task links, timezone/DST correctness
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1. Not estimated: the work was built before story points were used

### P1-09 Personal routines

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §3.5
- **Scope and acceptance criteria:** Multiple checklists, one-tap reset, scheduled resets, optional reminders/history; reset must preserve history
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1. Not estimated: the work was built before story points were used

### P1-10 Notification platform support

- **Type:** feat
- **Priority:** P1
- **Estimate:** —
- **Requirements:** SPEC §8
- **Scope and acceptance criteria:** In-app/push notifications, preferences, quiet hours, retention/cleanup; test iOS installed-PWA and Android behavior early
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1. Not estimated: only steps for the user remain

### P2-01 Quick capture inbox

- **Type:** feat
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** SPEC §4
- **Scope and acceptance criteria:** Low-friction personal/shared text capture; later convert to task, event, knowledge page, shopping item, or watchlist item
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1

### P2-02 Shopping lists

- **Type:** feat
- **Priority:** P1
- **Estimate:** 8
- **Requirements:** SPEC §4
- **Scope and acceptance criteria:** Multiple personal/shared lists, quick add/check-off, optional categories, quantity, frequent and recurring purchases
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1

### P2-03 Lightweight household inventory

- **Type:** feat
- **Priority:** P2
- **Estimate:** 5
- **Requirements:** SPEC §4
- **Scope and acceptance criteria:** Item name/image/category and in-stock/out-of-stock toggle; optionally add out-of-stock items to a shopping list; no quantities or consumption tracking
- **Notes:** converted from the old backlog on 2026-12-25; old priority P2

### P2-04 Equipment registry

- **Type:** feat
- **Priority:** P2
- **Estimate:** 8
- **Requirements:** SPEC §4
- **Scope and acceptance criteria:** Household assets with location, make/model, optional serial/purchase/warranty data, maintenance schedule, and linked knowledge pages
- **Notes:** converted from the old backlog on 2026-12-25; old priority P2

### P2-05 Household maintenance

- **Type:** feat
- **Priority:** P1
- **Estimate:** 8
- **Requirements:** SPEC §4
- **Scope and acceptance criteria:** Build on recurring tasks; associate tasks/equipment; show next/last service and maintenance history; link instructions
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1

### P2-06 Important dates and expiration tracking

- **Type:** feat
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** SPEC §4
- **Scope and acceptance criteria:** Personal/shared renewals and expirations, advance reminders, dashboard alerts, links to related knowledge/equipment
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1

### P2-07 Global search

- **Type:** feat
- **Priority:** P1
- **Estimate:** 8
- **Requirements:** SPEC §4
- **Scope and acceptance criteria:** Search tasks, pages, events, lists, equipment, and dates while enforcing personal/shared visibility
- **Notes:** converted from the old backlog on 2026-12-25; old priority P1

### P2-08 Activity history

- **Type:** feat
- **Priority:** P2
- **Estimate:** 5
- **Requirements:** SPEC §4
- **Scope and acceptance criteria:** Retained record of meaningful household activity with configurable retention; separate from permanent task completion history
- **Notes:** converted from the old backlog on 2026-12-25; old priority P2

### P3-01 Movie and television watchlists

- **Type:** feat
- **Priority:** P3
- **Estimate:** TBD
- **Requirements:** SPEC §5
- **Scope and acceptance criteria:** Personal/shared lists, TMDB metadata/search, watching/watched status, season/episode progress, optional ratings/notes
- **Notes:** converted from the old backlog on 2026-12-25; old priority P3

### P3-02 Bills and subscriptions

- **Type:** feat
- **Priority:** P3
- **Estimate:** TBD
- **Requirements:** SPEC §5
- **Scope and acceptance criteria:** Recurring costs, due dates, renewals, payment status, history; remains deferred due to added financial-data complexity
- **Notes:** converted from the old backlog on 2026-12-25; old priority P3

### B-009 Pet care

- **Type:** feat
- **Priority:** P3
- **Estimate:** TBD
- **Requirements:** SPEC §6
- **Description:** Basic schedules can use recurring tasks; consider only if dedicated workflows prove useful
- **Acceptance criteria:** to be written before it can become Ready
- **Notes:** converted on 2026-12-25 from "Future ideas" in the old backlog, where it had no ID

### B-010 Vehicle tracking

- **Type:** feat
- **Priority:** P3
- **Estimate:** TBD
- **Requirements:** SPEC §6
- **Description:** Could build on equipment, maintenance, and important dates
- **Acceptance criteria:** to be written before it can become Ready
- **Notes:** converted on 2026-12-25 from "Future ideas" in the old backlog, where it had no ID

### B-011 Gift lists

- **Type:** feat
- **Priority:** P3
- **Estimate:** TBD
- **Requirements:** SPEC §6
- **Description:** Personal/shared ideas and notes
- **Acceptance criteria:** to be written before it can become Ready
- **Notes:** converted on 2026-12-25 from "Future ideas" in the old backlog, where it had no ID

### B-012 Household project tracker

- **Type:** feat
- **Priority:** P3
- **Estimate:** TBD
- **Requirements:** SPEC §6
- **Description:** Larger projects, progress, notes, and related tasks
- **Acceptance criteria:** to be written before it can become Ready
- **Notes:** converted on 2026-12-25 from "Future ideas" in the old backlog, where it had no ID

### B-013 Memory journal

- **Type:** feat
- **Priority:** P3
- **Estimate:** TBD
- **Requirements:** SPEC §6
- **Description:** Entries, media, dates/locations, search, export, and scrapbook/slideshow generation
- **Acceptance criteria:** to be written before it can become Ready
- **Notes:** converted on 2026-12-25 from "Future ideas" in the old backlog, where it had no ID

### B-014 Document storage

- **Type:** feat
- **Priority:** P3
- **Estimate:** TBD
- **Requirements:** SPEC §6
- **Description:** Central document and file handling needs storage/security design first
- **Acceptance criteria:** to be written before it can become Ready
- **Notes:** converted on 2026-12-25 from "Future ideas" in the old backlog, where it had no ID

### B-015 Additional integrations

- **Type:** feat
- **Priority:** P3
- **Estimate:** TBD
- **Requirements:** SPEC §6
- **Description:** Add only for a clear household use case and after external-service security review
- **Acceptance criteria:** to be written before it can become Ready
- **Notes:** converted on 2026-12-25 from "Future ideas" in the old backlog, where it had no ID

### B-016 Image publishing on request

- **Type:** ci
- **Priority:** P1
- **Estimate:** 2
- **Requirements:** none (D-014)
- **From idea:** asked for by the user on 2026-12-25
- **Depends on:** none

**Description:** Merging to `main` no longer publishes images. The workflow publishes them only when it is started by hand
with the publish option, once features are done and ready to test. Every image is tagged `latest`.

**Acceptance criteria:**

- [ ] A push to `main`, a pull request and the weekly run never publish images
- [ ] Starting the workflow on `main` with the publish option publishes both images, after every check passes
- [ ] The only tag that is published is `latest`
- [ ] The Portainer guide and the project notes describe this

### B-017 Nightly and stable image trains

- **Type:** ci
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** none (D-019)
- **From idea:** asked for by the user on 2026-12-25
- **Depends on:** none

**Description:** Every merge into the current sprint branch publishes `nightly` images. Merging the sprint into `main`
publishes `latest`, the stable version.

_Note, 2026-12-25: this item was planned for after 1.0.0. The user chose to start now, with a `develop` branch (D-017), so the priority,
the dependency and the criteria changed. Later that day the user dropped `develop`: the sprint branch itself builds the nightlies (D-019)._

**Acceptance criteria:**

- [ ] A push to a sprint branch publishes both images as `nightly`, after every check passes, and never changes `latest`
- [ ] `latest` changes only after a push to `main`
- [ ] Pull requests, the weekly run and pushes that change only documents publish nothing
- [ ] A nightly stack runs beside the normal one with its own data, and the Portainer guide explains how
- [ ] The project notes describe what each branch publishes

### B-025 Dev standards v1.4.0

- **Type:** chore
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** none (D-028)
- **From idea:** asked for by the user on 2026-12-26
- **Depends on:** none

**Description:** `AGENTS.md`, the commit hook and the copied templates follow dev-standards 1.4.0, and the project's exceptions are kept.

**Acceptance criteria:**

- [ ] The fixed sections of `AGENTS.md` match the 1.4.0 template
- [ ] The hook requires a body on `development` and still accepts Claude credit lines

### B-026 Development branch and versioned images

- **Type:** ci
- **Priority:** P1
- **Estimate:** 8
- **Requirements:** none (D-028)
- **From idea:** asked for by the user on 2026-12-26
- **Depends on:** none

**Description:** `development` publishes versioned nightly images and `main` publishes versioned stable ones.

**Acceptance criteria:**

- [ ] A sprint branch never publishes
- [ ] Nothing is published until `CONTAINER_PUBLISH_ENABLED` is `true`
- [ ] A push to `development` with a raised version publishes `vX.Y.Z-nightly.N` and `nightly`
- [ ] A merge into `main` publishes `vX.Y.Z` and `latest` only when it raises the version (D-029)
- [ ] A version tag is never overwritten with other source
- [ ] A pull request into `main` must come from a checked `development`, once that branch exists

### B-027 Dependency updates

- **Type:** build
- **Priority:** P1
- **Estimate:** 2
- **Requirements:** none (D-028)
- **From idea:** asked for by the user on 2026-12-26
- **Depends on:** none

**Description:** The updates of pull requests 19 and 20 are taken in, and Dependabot targets `development`.

**Acceptance criteria:**

- [ ] The full checks pass with the new versions

### B-028 Planning moved to Jira

- **Type:** chore
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** none (D-028)
- **From idea:** asked for by the user on 2026-12-26
- **Depends on:** none

**Description:** Jira project HH becomes the only live plan.

**Acceptance criteria:**

- [ ] The user approves the list of what is imported before anything is created
- [ ] Every live item is in Jira once, with its old ID
- [ ] The live planning files are removed and old sprint records are archived

### B-029 Merged sprint branch cleanup

- **Type:** ci
- **Priority:** P1
- **Estimate:** 1
- **Requirements:** none (D-028)
- **From idea:** asked for by the user on 2026-12-26
- **Depends on:** none

**Description:** A workflow deletes a sprint or delivery branch after its pull request merges.

**Acceptance criteria:**

- [ ] It never deletes `main`, `development` or a branch of another kind
