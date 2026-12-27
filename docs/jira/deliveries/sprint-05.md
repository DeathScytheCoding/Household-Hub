# Delivery 05: Second patch

Jira is authoritative for issue details, status and membership. This file records the approved plan and evidence.

- Method: Scrum
- Jira sprint ID and link: 1, "Sprint 05: second patch" (https://deathscythecoding.atlassian.net/jira/software/projects/HH/boards/2)
- Branch and base commit: `sprint/05-second-patch` from `development` at fd65eaa
- Approved scope and decision ID: D-034 to D-037 (2026-12-26)
- Goal and non-goals: fix old styles after an update and pages kept after sign-out, stay signed in, shorter passwords.
  Not in this sprint: offline use (HH-59 to HH-62), the C# cleanup, household-wide search.
- Jira issue keys in approved order: HH-57, HH-58, HH-22, HH-19
- Planned point capacity: 12 of 20 (HH-57 2, HH-58 3, HH-22 2, HH-19 5)
- Risks: a lost, unlocked phone stays signed in for up to 90 days unless "Sign out all devices" is used. HH-19 adds
  migration 014, which only adds a column. The installed iPhone app cannot be tested by the agent.
- Proposed version: 0.3.0
- Verification commands: see "Commands" in AGENTS.md

## Acceptance criteria added by this plan

- HH-22: 12 characters for setup, invitations and password changes. Common passwords are refused with a clear message.
  Current passwords keep working, and the sign-in attempt limit stays.
- HH-19: D-035 and D-036 work. Sessions survive an app update. Changing the password or "Sign out all devices" still
  ends them.

## Checkpoints

| Date | Issue keys | Evidence / commit | Next action | Blocker or pending Jira operation |
| --- | --- | --- | --- | --- |
| 2026-12-26 | all | plan approved | build HH-57 | None |
| 2026-12-26 | HH-57, HH-58, HH-22, HH-19 | 606f12e, 146cf25, d3501c5, abe5eaa; review below | pull request into `development` | None |

## Review

2026-12-26, in the agent's cloud environment. All passed:

- Unit checks: authorization checks, 100 xUnit tests, 22 Python tests.
- `tests/HouseholdHub.Integration.ps1` on an empty database, including the new checks for the stylesheet address,
  cache headers, sign-out, common passwords, the confirmation of invitations, how long sign-ins last, and a restart.
- `tests/RouteAccess.Integration.py` (91 routes) and `tests/Reminders.Integration.py` (28 checks).
- `scripts/code_style.py check`, the security rules build, the vulnerable package list and `scripts/validate-compose.py`.
- HH-58 in Chromium: before the fix, Back after signing out showed the account page. After it, every Back shows sign-in.
- Sign-in page and household accounts page looked at at phone width.

Not run here, left to CI: the production image builds (the local run used stand-in images), the backup and restore test,
the Portainer stack test, the ZAP page scan and Semgrep.

For the user to check: the installed iPhone app stays signed in after it is closed and after a day (HH-19), and shows
the new styles after the update (HH-57).

One change in behaviour: because the browser keeps no copy of pages, a form left with Back may be empty on return.

## Retrospective / flow review

Not yet.

## Merge and release evidence

- PR 27 merged into `development` with the user's approval (6531cb6). Published as `v0.3.0-nightly.51987698390`,
  app image sha256:34faeedfa9cf786cb49701998c85ad8da13cd3728e627eeccd1ff792e46b5279.
- 2026-12-27: the user approved releasing v0.3.0 ("Looks good. Approved.").
