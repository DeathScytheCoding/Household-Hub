# Delivery 08: Standards 1.5.0

Jira is authoritative for issue details, status and membership. This file records the approved plan and evidence.

- Method: Scrum
- Jira sprint ID and link: 6, "Sprint 08: standards 1.5.0" (https://deathscythecoding.atlassian.net/jira/software/projects/HH/boards/2)
- Branch and base commit: `sprint/08-dev-standards-v1-5-0` from `development` at cf6e728
- Approved scope and decision ID: D-042 to D-045. Plan: https://claude.ai/artifact/LFhxi9Wsc6EKeGA6a4BMsg
- Goal and non-goals: the project follows dev-standards 1.5.0. No app change, and old branches are not swept.
- Jira issue keys in approved order: HH-76
- Planned point capacity: 5 of 20
- Risks: the new nightly rule is first tried by the merge into `development`.
- Proposed version: none
- Verification commands: `sh scripts/ci/check.sh`, and the workflow on the pull request

## Acceptance criteria

See HH-76 in Jira.

## Checkpoints

| Date | Issue keys | Evidence / commit | Next action | Blocker or pending Jira operation |
| --- | --- | --- | --- | --- |
| 2026-12-30 | HH-76 | installed and reviewed; review below | pull request into `development` | None |

## Review

2026-12-30, in the agent's cloud environment:

- `python3 -m unittest discover -s tests -p 'test_*.py'`: 29 tests passed.
- `ruff`, `shfmt` and `shellcheck` passed. `actionlint` reported only `queue: max`, which GitHub accepts.
- The standards' `setup.cjs route` reports 1.5.0 as current, and the installed files match `install.json`.
- The one Markdown link with no target is the rule table's Scrum row, which is for Markdown projects.
- Not run here: the .NET and PowerShell parts of `scripts/ci/check.sh`. No C# or PowerShell file changed. The workflow runs them.
- The handoff hooks have not been tried in a client. Codex may ask the user to trust them.

## Retrospective / flow review

Not yet.

## Merge and release evidence

Not yet.
