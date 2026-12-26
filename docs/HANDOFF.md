# Handoff

_Last updated: 2026-12-26 · Tool: Claude Code · Branch: sprint/04-standards-v1-4-0_

Rewritten at the end of every working session, so the next session (in any tool) can carry on.
This file only says where things stand now. Live planning is in Jira, project HH.

## Active task

Sprint 04, Standards 1.4.0 ([record](archive/scrum/sprint-04.md)), waiting for the user to approve its merge into `main`.

## Current state

All five items are built. Planning moved to Jira.

## In flight

- the pull request into `main`

## Tried and rejected

- deleting branches, pushing tags and creating releases from the agent's environment: GitHub refuses it

## Next steps

1. After the user approves, merge the pull request with a merge commit (D-003). Nothing is published.
2. Create `development` from `main`, ask the user to set the repository variable `CONTAINER_PUBLISH_ENABLED` to `true`,
   and close pull requests 19 and 20 if still open.
3. Start `sprint/05-...` from `development` when the user asks for the next work.

## Pending container publication (registry profile only)

- None. Publishing is off until `CONTAINER_PUBLISH_ENABLED` is set.

## Pending Jira reconciliation (Jira mode only)

- Version `v0.2.0` (id 10000) is unreleased. Mark it released once the user has pushed tag `v0.2.0` on `51b1de1` and made the GitHub release.

## Waiting on the user

- approval of the merge
- the `v0.2.0` tag and release
- checks of HH-1, HH-2 and HH-3, whenever convenient
