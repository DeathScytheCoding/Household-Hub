# Household Hub Backlog

This backlog turns the product and security specifications into a status snapshot and a practical delivery order. Update the status here when work starts or finishes; keep the specifications as the source of detailed behavior.

The completed sprint [Household Lists and One-Time Tasks](docs/sprints/household-lists-and-one-time-tasks.md) delivered personal/shared lists, one-time task workflows, the first dashboard task view, and the responsive minimal list interface. The [recurrence sprint](docs/sprints/fixed-calendar-recurrence-and-occurrence-history.md) delivered fixed-calendar recurrence, occurrence history, and a minimal task detail view. The [knowledge base slice](docs/sprints/knowledge-base-pages-and-links.md) of P1-07 adds pages and visibility-checked links. The completed app shell sprint is archived at [Responsive App Shell and PWA Foundation](docs/sprints/responsive-app-shell-and-pwa-foundation.md). The completed and reviewed account lifecycle sprint is archived at [Household Accounts and Recovery](docs/sprints/household-accounts-and-recovery.md) ([PR #3](https://github.com/DeathScytheCoding/Personal-Tracker/pull/3)). The completed authentication sprint is archived at [Security Foundation B — Authentication and Sessions](docs/sprints/security-foundation-b-authentication-and-sessions.md).

**Current product state:** the repository contains the hardened Docker/database foundation, the Security Foundation B MVP identity surface, administrator-managed household accounts, a responsive app shell, personal/shared one-time and recurring task lists, durable scheduled occurrences, task occurrence history, and a due/overdue dashboard view. Knowledge base pages with task and page links, images, and PDFs are available. A shared calendar with month and list views is available, and members can keep personal routines. Tasks, events, and routines can send reminders in the app and as push notifications. Other household modules remain future work. Liveness/readiness endpoints are available.

## Status key

- **Done** — implemented and verified to the stated scope.
- **Planned** — scoped for the next sprint; implementation has not started.
- **In progress** — implementation or verification is underway.
- **Not started** — planned work with no implementation yet.
- **Blocked** — cannot proceed until the listed dependency is resolved.
- **Deferred** — intentionally later phase or parking lot.

## Delivery order

### 0. Secure foundation and release prerequisites

| ID | Priority | Work item | Status | Depends on / exit condition |
|---|---|---|---|---|
| SEC-01 | P0 | Hardened base deployment: separate app/database containers, isolated networks, restricted app DB role, non-root app, read-only app filesystem, dropped capabilities, resource limits, health checks, persistent storage, and encrypted backup workflow | **In progress** — repository controls and CI checks are implemented; off-host recovery exercise is deferred until after MVP | Track the operator backup recovery separately under SEC-03 |
| SEC-02 | P0 | Verify target-host HTTPS proxy, restrictive forwarded-header trust, firewall and egress controls, and network isolation from public/LAN/app/DB vantage points | **In progress** — proxy, firewall, and egress checks reported verified; `scripts/security_check.py` now runs the network-isolation matrix and the public checks; running it on the real host is left | Follow [Before going public](docs/security/go-live.md) and record evidence against [SECURITY-FOUNDATION-A-CHECKLIST.md](SECURITY-FOUNDATION-A-CHECKLIST.md) before public exposure |
| SEC-03 | P0 | Verify off-host encrypted backup retention, recovery-key protection, and a restore exercise against a disposable deployment | **Ready for the operator** — off-site copy with checks and retention, restore drill, and key handling are scripted and tested in CI; setting them up and restoring a real off-site backup is left, after MVP at operator direction | SEC-01; [Before going public](docs/security/go-live.md) step 5, before public exposure |
| SEC-04 | P0 | First-run administrator setup, secure password hashing, optional future MFA, server-side sessions, secure cookies, CSRF protection, and session invalidation | **Done for MVP scope** — one-time admin setup, ASP.NET Identity password hashing, login/logout/password change, operator recovery procedure, secure server-side sessions, origin/CSRF checks, per-IP login throttling, and tests implemented; MFA is a possible future feature | SEC-01; review again before public exposure |
| SEC-05 | P0 | Central authorization and ownership enforcement for administrator/standard-user roles and personal/shared visibility | **Done for current modules** — every route is tried as a visitor, another member, and an administrator in CI, and a new route fails CI until it is listed in `tests/RouteAccess.Integration.py` | SEC-04; keep cross-user access and role-escalation checks with each data module |
| SEC-06 | P1 | API validation, rate limiting, safe errors, security headers, and audit logging | **Done for MVP scope** — security headers, plain error pages, form and query checks, app-wide and per-action rate limits, and an administrator activity log are implemented and tested; see the [sprint record](docs/sprints/request-safety-and-activity-log.md) | SEC-04; apply the same checks to each new route, and review again before public exposure |
| SEC-07 | P1 | Security assurance pipeline: tests, static analysis, dependency/image/secret scans, Compose and Dockerfile checks, SBOM, provenance, and documented release gates | **Done for MVP scope** — each check required by the specification is mapped to CI in [Security checks for every release](docs/security/release-checks.md), with its limits; build records are not signed because the repository's plan does not support it | SEC-01 and SEC-04/05; keep the map current |
| SEC-08 | P1 | Public deployment approval: manual security review, auth/authorization and network isolation testing, reverse-proxy review, and resolution or approved exceptions for critical/high findings | **In progress** — the [repository review](docs/security/review-2026-12-24.md) found nothing critical or high still open; blocked on the operator steps in SEC-02 and SEC-03 | No public exposure before this item is complete |

### 1. Phase 1 — Core household product

Start these after the secure foundation is verified. Account, ownership, and privacy controls (SEC-04/05) are dependencies for features that store household data.

| ID | Priority | Work item | Status | Scope / exit condition |
|---|---|---|---|---|
| P1-01 | P0 | Household accounts, roles, invitations, account removal/recovery, and retention | **Account lifecycle foundation done and reviewed** in merged PR #3 — invitations, enrollment, account list, removal/restoration, session revocation, recovery-window setting, and expired-account purge are implemented and verified. Each future content module still must hide personal records during recovery, purge them at expiry, and preserve shared records. | One household; configurable recovery window (30-day default); removed users cannot log in, personal content is hidden until restoration or deletion at expiry, and shared content always remains |
| P1-02 | P0 | Responsive mobile-first app shell and navigation | **Done** — dashboard, role-aware responsive shell, PWA manifest and icons were implemented and verified; see the [sprint verification record](docs/sprints/responsive-app-shell-and-pwa-foundation.md#verification-record) | Dashboard-first, installable PWA foundation, mobile bottom navigation, desktop sidebar, accessible touch targets |
| P1-03 | P0 | Dashboard | **Done for MVP** — reminders, calendar, due and overdue tasks, and routine progress are shown, and empty sections are hidden; alerts depend on Phase 2 modules | Actionable today view for due/overdue tasks, calendar, reminders, alerts, and routine progress; hide irrelevant empty sections |
| P1-04 | P0 | Todo lists and tasks | **One-time task slice done** — personal/shared lists, task create/edit/complete/reopen/delete, completion history, mobile/desktop list workflows, and dashboard due-task integration are implemented. Recurrence, occurrence history, and a minimal detail view are planned in P1-05; reminders were delivered in P1-06. Defer linked wiki relationships and rendering to P1-07. | Multiple personal/shared lists; task fields, assignments, completion tracking, and notification preference |
| P1-05 | P0 | Fixed-calendar recurrence and missed-occurrence history | **Done** — fixed-calendar rules, durable occurrences, timezone/DST policy, consolidated overdue workflow, task history, schedule edits/stops, and restart/catch-up behavior shipped on `feat/fixed-calendar-recurrence`; see the [sprint verification record](docs/sprints/fixed-calendar-recurrence-and-occurrence-history.md#verification-record) | Daily/weekly/monthly/yearly/custom; late completion never shifts schedule; month-end clamping; one visible task for missed occurrences with per-occurrence history |
| P1-06 | P0 | Task reminders and notification delivery | **Done for MVP** — one reminder time per task occurrence, in the app and by push; delivery to a real iPhone is still to be tested by hand. See the [sprint record](docs/sprints/reminders-and-notifications.md) | Per-task opt-in, configurable reminder times, each scheduled occurrence notified; notification-disabled tasks remain scheduled/tracked but are omitted from Dashboard Tasks Due |
| P1-07 | P1 | Household knowledge base | **Done for MVP** — personal/shared pages, formatting, categories, search, page links, and the task page picker with private-page warnings are implemented; see the [pages](docs/sprints/knowledge-base-pages-and-links.md) and [images and files](docs/sprints/knowledge-base-images-and-files.md) sprint records | Rich text, personal/shared pages, categories, search, images/files, and explicit links to tasks/pages; include the task linked-page picker and task-detail link rendering, with a warning before exposing a private page from a shared task |
| P1-08 | P1 | Shared calendar | **Done for MVP** — personal/shared, timed, all-day, and repeating events, month and list views, task links, event reminders, and the dashboard section are implemented. See the [sprint record](docs/sprints/shared-calendar.md) | Personal/shared events, monthly and list views, recurring/all-day events, reminders, locations/notes, task links, timezone/DST correctness |
| P1-09 | P1 | Personal routines | **Done for MVP** — private checklists, one-tap and scheduled resets, optional history, and dashboard progress are implemented, plus optional reminders; see the [sprint record](docs/sprints/personal-routines.md) | Multiple checklists, one-tap reset, scheduled resets, optional reminders/history; reset must preserve history |
| P1-10 | P1 | Notification platform support | **In progress** — push, per-member preferences, quiet hours, retries, and cleanup are implemented; the iPhone and Android device tests remain. See the [sprint record](docs/sprints/reminders-and-notifications.md) | In-app/push notifications, preferences, quiet hours, retention/cleanup; test iOS installed-PWA and Android behavior early |

### 2. Phase 2 — Household convenience modules

| ID | Priority | Work item | Status | Scope / exit condition |
|---|---|---|---|---|
| P2-01 | P1 | Quick capture inbox | **Not started** | Low-friction personal/shared text capture; later convert to task, event, knowledge page, shopping item, or watchlist item |
| P2-02 | P1 | Shopping lists | **Not started** | Multiple personal/shared lists, quick add/check-off, optional categories, quantity, frequent and recurring purchases |
| P2-03 | P2 | Lightweight household inventory | **Not started** | Item name/image/category and in-stock/out-of-stock toggle; optionally add out-of-stock items to a shopping list; no quantities or consumption tracking |
| P2-04 | P2 | Equipment registry | **Not started** | Household assets with location, make/model, optional serial/purchase/warranty data, maintenance schedule, and linked knowledge pages |
| P2-05 | P1 | Household maintenance | **Not started** | Build on recurring tasks; associate tasks/equipment; show next/last service and maintenance history; link instructions |
| P2-06 | P1 | Important dates and expiration tracking | **Not started** | Personal/shared renewals and expirations, advance reminders, dashboard alerts, links to related knowledge/equipment |
| P2-07 | P1 | Global search | **Not started** | Search tasks, pages, events, lists, equipment, and dates while enforcing personal/shared visibility |
| P2-08 | P2 | Activity history | **Not started** | Retained record of meaningful household activity with configurable retention; separate from permanent task completion history |

### 3. Phase 3 — Optional modules

| ID | Priority | Work item | Status | Scope / exit condition |
|---|---|---|---|---|
| P3-01 | P3 | Movie and television watchlists | **Deferred** | Personal/shared lists, TMDB metadata/search, watching/watched status, season/episode progress, optional ratings/notes |
| P3-02 | P3 | Bills and subscriptions | **Deferred** | Recurring costs, due dates, renewals, payment status, history; remains deferred due to added financial-data complexity |

### 4. Future ideas — not committed to a release

| Work item | Status | Notes |
|---|---|---|
| Pet care | **Deferred** | Basic schedules can use recurring tasks; consider only if dedicated workflows prove useful |
| Vehicle tracking | **Deferred** | Could build on equipment, maintenance, and important dates |
| Gift lists | **Deferred** | Personal/shared ideas and notes |
| Household project tracker | **Deferred** | Larger projects, progress, notes, and related tasks |
| Memory journal | **Deferred** | Entries, media, dates/locations, search, export, and scrapbook/slideshow generation |
| Document storage | **Deferred** | Central document and file handling needs storage/security design first |
| Additional integrations | **Deferred** | Add only for a clear household use case and after external-service security review |

## Cross-cutting requirements

Track these with the owning feature rather than as separate product silos:

- Personal/shared visibility and server-side authorization apply to every content module.
- On account removal, hide personal content from everyone until restoration or retention expiry; delete it at expiry. Shared content remains available throughout.
- Keep common actions fast on mobile and avoid burdensome setup or upkeep.
- Use a modular monolith and preserve the PostgreSQL boundary; do not introduce microservices without a specific need.
- Keep task completion history independent from configurable activity-log retention.
- Support backups, tested restores, secure updates, and useful privacy-conscious logs as the application grows.
- Do not describe the app as production-ready or publicly deployable until Security Foundation D is complete.

## Open product decisions to resolve before the affected work

- How shared content assigned to a removed member should be reassigned or shown in each affected module.
- Malware scanning for uploaded files. Storage, limits, backups, and deletion are settled in the [images and files record](docs/sprints/knowledge-base-images-and-files.md).
- Account enrollment uses administrator-issued, single-use codes shared out of band; revisit delivery only if the household needs automated invitations. MFA remains a possible future feature and is deferred from MVP.

## Updating this backlog

Move an item to **In progress** when implementation begins. Mark it **Done** only when its stated exit condition is met and verification exists. For operator and deployment work, link evidence or record where it was performed; a CI pass alone does not complete host-specific security items.
