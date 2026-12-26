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

## Review

Not yet.

## Retrospective / flow review

Not yet.

## Merge and release evidence

Not yet.
