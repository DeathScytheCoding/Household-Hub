# Household Hub Kanban

This board shows where every backlog item stands. It is the only place an item's status is recorded.
Item details (description, acceptance criteria, priority, estimate) live in [BACKLOG.md](BACKLOG.md).

Move an item by cutting its row from one table and pasting it into another, then update its Detail column.
Every backlog item is on this board exactly once. Keep "Nothing here" rows only when a table is empty.

## Proposed

Written by the agent, waiting for the user's approval.

| ID | Backlog item | Detail |
| --- | --- | --- |
| — | Nothing here | |

## Ready

Approved and waiting for a sprint, in priority order.

| ID | Backlog item | Detail |
| --- | --- | --- |
| B-007 | C# doc comments | Future cleanup sprint, after the next patch; not approved to start |
| B-008 | C# line length | Future cleanup sprint, after the next patch; not approved to start |
| P2-01 | Quick capture inbox | Phase 2 |
| P2-02 | Shopping lists | Phase 2 |
| P2-03 | Lightweight household inventory | Phase 2 |
| P2-04 | Equipment registry | Phase 2 |
| P2-05 | Household maintenance | Phase 2 |
| P2-06 | Important dates and expiration tracking | Phase 2 |
| P2-07 | Global search | Phase 2 |
| P2-08 | Activity history | Phase 2 |

## Sprint planned

In the current sprint plan, not started yet.

| ID | Backlog item | Sprint |
| --- | --- | --- |
| — | Nothing here | |

## In progress

Being worked on its task branch.

| ID | Backlog item | Detail |
| --- | --- | --- |
| B-028 | Planning moved to Jira | Waiting for the user to approve the import list |

## Blocked / needs decision

Cannot continue until the user answers or something outside the project changes.

| ID | Backlog item | Blocker or decision |
| --- | --- | --- |
| SEC-08 | Public deployment approval | **In progress** — the [repository review](../security/review-2026-12-24.md) found nothing critical or high still open; blocked on the operator steps in SEC-02 and SEC-03 |

## Verify

Squash merged into the sprint branch. Waiting for the sprint review, or for a check only the user can do
(real hardware, a packaged build, how something looks or feels).

| ID | Backlog item | Verification needed |
| --- | --- | --- |
| B-025 | Dev standards v1.4.0 | Sprint review |
| B-026 | Development branch and versioned images | After the merge: create `development`, set `CONTAINER_PUBLISH_ENABLED`, and check the first nightly and stable images |
| B-027 | Dependency updates | Full checks on the sprint branch |
| B-029 | Merged sprint branch cleanup | The sprint branch is deleted after the merge |
| B-021 | Image view with no way back | On an iPhone, in the installed app: open an image and a PDF from a page and come back (K-007) |
| B-022 | ntfy notifications | Under Household accounts, set the ntfy server, then a topic under Notifications, and send a test |
| B-023 | Demo-like dashboard | Open the dashboard on a phone and a computer and try the four quick add buttons |
| SEC-01 | Hardened base deployment | **In progress** — repository controls and CI checks are implemented; off-host recovery exercise is deferred until after MVP |
| SEC-02 | Target-host network checks | **In progress** — proxy, firewall, and egress checks reported verified; `scripts/security_check.py` now runs the network-isolation matrix and the public checks; running it on the real host is left |
| SEC-03 | Off-host backup and restore exercise | **Ready for the operator** — off-site copy with checks and retention, restore drill, and key handling are scripted and tested in CI; setting them up and restoring a real off-site backup is left, after MVP at operator direction |
| P1-10 | Notification platform support | **In progress** — push, per-member preferences, quiet hours, retries, and cleanup are implemented; the iPhone and Android device tests remain. See the [sprint record](../archive/sprints/reminders-and-notifications.md) |

## Done

Passed verification. Newest first.

| ID | Backlog item | Sprint / evidence |
| --- | --- | --- |
| B-018 | Back navigation and breadcrumbs | Sprint 03 |
| B-019 | Settings save feedback | Sprint 03 |
| B-020 | Image upload dialog | Sprint 03 |
| B-024 | Due tasks missing from dashboard | Sprint 03 |
| B-017 | Nightly and stable image trains | Sprint 02 — both images were published as `nightly` from the sprint branch and as `latest` after the merge |
| B-006 | Changelog | Sprint 01 |
| B-005 | README layout | Sprint 01 |
| B-004 | Code formatting | Sprint 01 |
| B-003 | Formatter and linter setup | Sprint 01 |
| B-002 | Project documents | Sprint 01 |
| B-001 | Dev standards setup | Sprint 01 |
| SEC-04 | Administrator setup and sessions | **Done for MVP scope** — one-time admin setup, ASP.NET Identity password hashing, login/logout/password change, operator recovery procedure, secure server-side sessions, origin/CSRF checks, per-IP login throttling, and tests implemented; MFA is a possible future feature |
| SEC-05 | Central authorization | **Done for current modules** — every route is tried as a visitor, another member, and an administrator in CI, and a new route fails CI until it is listed in `tests/RouteAccess.Integration.py` |
| SEC-06 | Request safety and activity log | **Done for MVP scope** — security headers, plain error pages, form and query checks, app-wide and per-action rate limits, and an administrator activity log are implemented and tested; see the [sprint record](../archive/sprints/request-safety-and-activity-log.md) |
| SEC-07 | Security assurance pipeline | **Done for MVP scope** — each check required by the specification is mapped to CI in [Security checks for every release](../security/release-checks.md), with its limits; build records are not signed because the repository's plan does not support it |
| P1-01 | Household accounts, roles, invitations, account removal/recovery, and retention | **Account lifecycle foundation done and reviewed** in merged PR #3 — invitations, enrollment, account list, removal/restoration, session revocation, recovery-window setting, and expired-account purge are implemented and verified. Each future content module still must hide personal records during recovery, purge them at expiry, and preserve shared records. |
| P1-02 | Responsive mobile-first app shell and navigation | **Done** — dashboard, role-aware responsive shell, PWA manifest and icons were implemented and verified; see the [sprint verification record](../archive/sprints/responsive-app-shell-and-pwa-foundation.md#verification-record) |
| P1-03 | Dashboard | **Done for MVP** — reminders, calendar, due and overdue tasks, and routine progress are shown, and empty sections are hidden; alerts depend on Phase 2 modules |
| P1-04 | Todo lists and tasks | **One-time task slice done** — personal/shared lists, task create/edit/complete/reopen/delete, completion history, mobile/desktop list workflows, and dashboard due-task integration are implemented. Recurrence, occurrence history, and a minimal detail view are planned in P1-05; reminders were delivered in P1-06. Defer linked wiki relationships and rendering to P1-07. |
| P1-05 | Fixed-calendar recurrence and missed-occurrence history | **Done** — fixed-calendar rules, durable occurrences, timezone/DST policy, consolidated overdue workflow, task history, schedule edits/stops, and restart/catch-up behavior shipped on `feat/fixed-calendar-recurrence`; see the [sprint verification record](../archive/sprints/fixed-calendar-recurrence-and-occurrence-history.md#verification-record) |
| P1-06 | Task reminders and notification delivery | **Done for MVP** — one reminder time per task occurrence, in the app and by push; delivery to a real iPhone is still to be tested by hand. See the [sprint record](../archive/sprints/reminders-and-notifications.md) |
| P1-07 | Household knowledge base | **Done for MVP** — personal/shared pages, formatting, categories, search, page links, and the task page picker with private-page warnings are implemented; see the [pages](../archive/sprints/knowledge-base-pages-and-links.md) and [images and files](../archive/sprints/knowledge-base-images-and-files.md) sprint records |
| P1-08 | Shared calendar | **Done for MVP** — personal/shared, timed, all-day, and repeating events, month and list views, task links, event reminders, and the dashboard section are implemented. See the [sprint record](../archive/sprints/shared-calendar.md) |
| P1-09 | Personal routines | **Done for MVP** — private checklists, one-tap and scheduled resets, optional history, and dashboard progress are implemented, plus optional reminders; see the [sprint record](../archive/sprints/personal-routines.md) |

## Deferred

Kept for later, deliberately not planned (for example **[LATER]** spec items). Moving one back to Ready needs the user.

| ID | Backlog item | Why deferred |
| --- | --- | --- |
| P3-01 | Movie and television watchlists | Phase 3, optional |
| P3-02 | Bills and subscriptions | Phase 3, optional |
| B-009 | Pet care | Future idea, not committed to a release |
| B-010 | Vehicle tracking | Future idea, not committed to a release |
| B-011 | Gift lists | Future idea, not committed to a release |
| B-012 | Household project tracker | Future idea, not committed to a release |
| B-013 | Memory journal | Future idea, not committed to a release |
| B-014 | Document storage | Future idea, not committed to a release |
| B-015 | Additional integrations | Future idea, not committed to a release |

## Dropped

Will not be done. Kept so the ID is never reused.

| ID | Backlog item | Reason |
| --- | --- | --- |
| B-016 | Image publishing on request | Built in sprint 02, then replaced by B-017 before it was merged (D-017, D-019) |
