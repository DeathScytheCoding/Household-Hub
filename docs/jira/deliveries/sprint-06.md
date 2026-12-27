# Delivery 06: Simple lists

Jira is authoritative for issue details, status and membership. This file records the approved plan and evidence.

- Method: Scrum
- Jira sprint ID and link: 3, "Sprint 06: simple lists" (https://deathscythecoding.atlassian.net/jira/software/projects/HH/boards/2)
- Branch and base commit: `sprint/06-simple-lists` from `development` at 8c5c701
- Approved scope and decision ID: D-038 to D-040 (2026-12-27). Plan: https://claude.ai/artifact/E8ZPgwz4EAsdaoYJJvKmCZ
- Goal and non-goals: grocery-style lists that are quick to add to and can be read with no connection.
  Not in this sprint: ticking or adding offline (HH-61), list categories and the other extras (HH-64), changing a
  list's kind.
- Jira issue keys in approved order: HH-12, HH-60, HH-59
- Planned point capacity: 16 of 20 (HH-12 5, HH-60 8, HH-59 3)
- Risks: the copy keeps private items on the device. Offline use needs HTTPS. The installed iPhone app cannot be
  tested by the agent.
- Proposed version: 0.4.0
- Verification commands: see "Commands" in AGENTS.md

## Acceptance criteria

See HH-12, HH-60 and HH-59 in Jira.

## Checkpoints

| Date | Issue keys | Evidence / commit | Next action | Blocker or pending Jira operation |
| --- | --- | --- | --- | --- |
| 2026-12-27 | all | plan approved | build HH-12 | None |
| 2026-12-27 | HH-12, HH-60, HH-59 | 3fd0449, 20dfe1f, 1c43006 and one fix; review below | pull request into `development` | Merge waits for the v0.3.0 release |

## Review

2026-12-27, in the agent's cloud environment. All passed:

- Unit checks: authorization checks, 100 xUnit tests, 22 Python tests.
- `tests/HouseholdHub.Integration.ps1` on an empty database, with new checks for simple lists and for what a member's
  saved copy lists. `tests/RouteAccess.Integration.py` (96 routes) and `tests/Reminders.Integration.py` (28 checks).
- `scripts/code_style.py check`, the security rules build, the vulnerable package list and `scripts/validate-compose.py`.
- Browser tests in Chromium, with the network off and with the app stopped: simple lists, the saved copy and its
  erasing, an image opened before, and the offline banner and notice.
- After the last fix (the banner's connection check) only lint and the banner browser test were run again.

One integration check was replaced: it required the service worker to store nothing, which D-040 changes. It now
requires that the worker erases its copy.

Not run here, left to CI: the production image builds (the local run used stand-in images), the backup and restore test,
the Portainer stack test, the ZAP page scan and Semgrep.

For the user to check on the iPhone (K-008): the keyboard stays open between items (HH-12), the saved copy opens with
no connection (HH-60), and the banner and notice in airplane mode (HH-59).

2026-12-27, correction: the security rules build reported above as passing had not compiled anything. CI then found
CA2100 in `SimpleListStore.cs`. Fixed the same day; the build passes with `--no-incremental`.

## Retrospective / flow review

Not yet.

## Merge and release evidence

Not yet.
