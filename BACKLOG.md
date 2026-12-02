# Household Hub Backlog

This backlog turns the product and security specifications into a status snapshot and a practical delivery order. Update the status here when work starts or finishes; keep the specifications as the source of detailed behavior.

**Current product state:** the repository contains the Docker foundation, a welcome page, and liveness/readiness endpoints. No household product module has been implemented yet.

## Status key

- **Done** — implemented and verified to the stated scope.
- **In progress** — implementation or verification is underway.
- **Not started** — planned work with no implementation yet.
- **Blocked** — cannot proceed until the listed dependency is resolved.
- **Deferred** — intentionally later phase or parking lot.

## Delivery order

### 0. Secure foundation and release prerequisites

| ID | Priority | Work item | Status | Depends on / exit condition |
|---|---|---|---|---|
| SEC-01 | P0 | Hardened base deployment: separate app/database containers, isolated networks, restricted app DB role, non-root app, read-only app filesystem, dropped capabilities, resource limits, health checks, persistent storage, and encrypted backup workflow | **In progress** — CI green as of 2026-12-02, including the custom `18.7-trixie` PostgreSQL image scan and integration checks; off-host recovery exercise remains future verification | Track the operator backup recovery separately under SEC-03 |
| SEC-02 | P0 | Verify target-host HTTPS proxy, restrictive forwarded-header trust, firewall and egress controls, and network isolation from public/LAN/app/DB vantage points | **In progress** — proxy, firewall, and egress checks reported verified; full network isolation test deferred | Record evidence against [SECURITY-FOUNDATION-A-CHECKLIST.md](SECURITY-FOUNDATION-A-CHECKLIST.md) |
| SEC-03 | P0 | Verify off-host encrypted backup retention, recovery-key protection, and a restore exercise against a disposable deployment | **Deferred for future verification** at operator direction | SEC-01; record a successful application-data recovery |
| SEC-04 | P0 | First-run administrator setup, secure password hashing, MFA, server-side sessions, secure cookies, CSRF protection, and session invalidation | **In progress** — one-time admin setup, ASP.NET Identity password hashing, login/logout/password change, secure server-side sessions, origin/CSRF checks, and per-IP login throttling implemented; mandatory administrator MFA, account recovery, and deployment verification remain | SEC-01; must be in place before household accounts or personal/shared content are exposed |
| SEC-05 | P0 | Central authorization and ownership enforcement for administrator/standard-user roles and personal/shared visibility | **In progress** — centralized role and owner/shared authorization helpers are in place; resource-level enforcement and cross-user tests must be added with data modules | SEC-04; include cross-user access and role-escalation tests |
| SEC-06 | P1 | API validation, rate limiting, safe errors, security headers, and audit logging | **Not started** | SEC-04; avoid logging secrets or unnecessary personal data |
| SEC-07 | P1 | Security assurance pipeline: tests, static analysis, dependency/image/secret scans, Compose and Dockerfile checks, SBOM, provenance, and documented release gates | **In progress** — CI has build, integration, secret/dependency/image scans, Hadolint, and Compose validation; other specified controls remain | SEC-01 and SEC-04/05; map each required check to CI evidence |
| SEC-08 | P1 | Public deployment approval: manual security review, auth/authorization and network isolation testing, reverse-proxy review, and resolution or approved exceptions for critical/high findings | **Blocked** until SEC-02 through SEC-07 are complete | No public exposure before this item is complete |

### 1. Phase 1 — Core household product

Start these after the secure foundation is verified. Account, ownership, and privacy controls (SEC-04/05) are dependencies for features that store household data.

| ID | Priority | Work item | Status | Scope / exit condition |
|---|---|---|---|---|
| P1-01 | P0 | Household accounts, roles, invitations, account removal/recovery, and retention | **Not started** | One household; administrator and standard user; 30-day recovery default; define orphaned personal content and ownership transfer before implementation |
| P1-02 | P0 | Responsive mobile-first app shell and navigation | **Not started** | Dashboard-first, installable PWA foundation, mobile bottom navigation, desktop sidebar, accessible touch targets |
| P1-03 | P0 | Dashboard | **Not started** | Actionable today view for due/overdue tasks, calendar, reminders, alerts, and routine progress; hide irrelevant empty sections |
| P1-04 | P0 | Todo lists and tasks | **Not started** | Multiple personal/shared lists; task fields, assignments, completion tracking, and notification preference |
| P1-05 | P0 | Fixed-calendar recurrence and missed-occurrence history | **Not started** | Daily/weekly/monthly/yearly/custom; late completion never shifts schedule; month-end clamping; one visible task for missed occurrences with per-occurrence history |
| P1-06 | P0 | Task reminders and notification delivery | **Not started** | Per-task opt-in, configurable reminder times, each scheduled occurrence notified; notification-disabled tasks remain scheduled/tracked but are omitted from Dashboard Tasks Due |
| P1-07 | P1 | Household knowledge base | **Not started** | Rich text, personal/shared pages, categories, search, images/files, links to pages and tasks; warn before exposing a private linked page |
| P1-08 | P1 | Shared calendar | **Not started** | Personal/shared events, monthly and list views, recurring/all-day events, reminders, locations/notes, task links, timezone/DST correctness |
| P1-09 | P1 | Personal routines | **Not started** | Multiple checklists, one-tap reset, scheduled resets, optional reminders/history; reset must preserve history |
| P1-10 | P1 | Notification platform support | **Not started** | In-app/push notifications, preferences, quiet hours, retention/cleanup; test iOS installed-PWA and Android behavior early |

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
- Keep common actions fast on mobile and avoid burdensome setup or upkeep.
- Use a modular monolith and preserve the PostgreSQL boundary; do not introduce microservices without a specific need.
- Keep task completion history independent from configurable activity-log retention.
- Support backups, tested restores, secure updates, and useful privacy-conscious logs as the application grows.
- Do not describe the app as production-ready or publicly deployable until Security Foundation D is complete.

## Open product decisions to resolve before the affected work

- How personal content is handled when its owner is removed: transfer, retain, or purge after the recovery period.
- Exact ownership transfer and administrator visibility rules for retained personal data.
- Detailed recurrence representation and timezone policy for tasks, calendar events, and notification delivery.
- Notification quiet hours, delivery retries, and cleanup/retention policy.
- Attachment storage, upload limits, scanning, backup behavior, and deletion policy.
- Which authentication/MFA method and invitation flow fit a small self-hosted household.

## Updating this backlog

Move an item to **In progress** when implementation begins. Mark it **Done** only when its stated exit condition is met and verification exists. For operator and deployment work, link evidence or record where it was performed; a CI pass alone does not complete host-specific security items.
