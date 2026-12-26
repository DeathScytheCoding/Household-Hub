# Handoff

_Last updated: 2026-12-26 · Tool: Claude Code · Branch: sprint/05-second-patch_

Rewritten at the end of every working session, so the next session (in any tool) can carry on.
This file only says where things stand now. Live planning is in Jira, project HH.

## Active task

Sprint 05, second patch ([record](jira/deliveries/sprint-05.md)): HH-57, HH-58, HH-22 and HH-19, candidate 0.3.0.

## Current state

All four issues are built and reviewed. The pull request into `development` is waiting for checks and the user's approval.

## In flight

- the pull request from `sprint/05-second-patch` into `development`

## Tried and rejected

- deleting branches, pushing tags and creating releases from the agent's environment: GitHub refuses it
- building `Dockerfile.postgres` in the cloud environment: it downloads source that the network refuses

## Next steps

1. After the user approves, merge with a merge commit (D-031). Check the nightly images if publishing is on.
2. Move the merged issues to Done when their checks pass, and complete sprint 1 in Jira with the user's approval.

## Pending container publication (registry profile only)

- Publishing is off until the user sets `CONTAINER_PUBLISH_ENABLED` to `true`.

## Pending Jira reconciliation (Jira mode only)

- Version `v0.2.0` (id 10000) is unreleased. Mark it released once the user has pushed tag `v0.2.0` on `51b1de1` and made the GitHub release.

## Waiting on the user

- approval of the merge
- the iPhone checks of HH-19 and HH-57, on the nightly
- the `v0.2.0` tag and release, if not done yet
- checks of HH-1, HH-2 and HH-3, whenever convenient
