# Delivery 07: Actions minutes

Jira is authoritative for issue details, status and membership. This file records the approved plan and evidence.

- Method: Scrum
- Jira sprint ID and link: 5, "Sprint 07: actions minutes" (https://deathscythecoding.atlassian.net/jira/software/projects/HH/boards/2)
- Branch and base commit: `sprint/07-actions-minutes` from `development` at d61d1fb
- Approved scope and decision ID: D-041. Plan: https://claude.ai/artifact/MfPoiehkqWfSGDCcjYteiD
- Goal and non-goals: spend fewer Actions minutes without publishing anything unchecked. Not in this sprint: caching,
  running checks on the user's server, or changing what the full checks do.
- Jira issue keys in approved order: HH-73, HH-70, HH-72, HH-71
- Planned point capacity: 11 of 20 (HH-73 1, HH-70 2, HH-72 3, HH-71 5)
- Risks: a wrong rule could publish unchecked content. A vulnerability disclosed after the earlier run waits for a
  later full run.
- Proposed version: none
- Verification commands: see "Commands" in AGENTS.md

## Acceptance criteria

See HH-70 to HH-73 in Jira.

## Checkpoints

| Date | Issue keys | Evidence / commit | Next action | Blocker or pending Jira operation |
| --- | --- | --- | --- | --- |
| 2026-12-30 | all | plan approved; start moved to today | build | Sprint 06 is still open in Jira |
| 2026-12-30 | HH-73, HH-70, HH-71, HH-72 | a35c8b5, bb222a6; review below | pull request into `development` | None |

## Review

2026-12-30, in the agent's cloud environment:

- `python -m unittest discover -s tests -p 'test_*.py'`: 30 tests passed, 8 of them new for the rule.
- `ruff check` passed. `actionlint` reported only `queue: max`, which GitHub accepts.
- `scripts/ci_scope.py`'s search, run against the real run history, found the earlier full runs for 81a83a3, d61d1fb and
  67e4f54, and none for this branch.

HH-70, HH-71 and HH-72 are one rule in one commit, not three. Because of that rule, a promotion is only light when the
full run is under 7 days old, like every other reuse.

Not run here: `code_style.py check` as a whole (no .NET or PowerShell; no file of those kinds changed). The workflow
itself can only be tried by real runs: the pull request (full), the merge into `development` (expected light) and the
promotion (expected light). Publishing after a light run is first tried at the next release with a new version.

## Retrospective / flow review

Not yet.

## Merge and release evidence

Not yet.
