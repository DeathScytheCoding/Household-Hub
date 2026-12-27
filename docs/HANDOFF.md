# Handoff

_Last updated: 2026-12-27 · Tool: Claude Code · Branch: sprint/05-second-patch_

Rewritten at the end of every working session, so the next session (in any tool) can carry on.
This file only says where things stand now. Live planning is in Jira, project HH.

## Active task

Releasing v0.3.0 ([record](jira/deliveries/sprint-05.md)).

## Current state

PR 27 is in `development` and its nightly is published. The changelog section is ready; its date stays pending until the release is confirmed.

## In flight

- the release notes pull request into `development`, then the promotion pull request into `main`

## Tried and rejected

- deleting branches, pushing tags and creating releases from the agent's environment: GitHub refuses it
- building `Dockerfile.postgres` in the cloud environment: it downloads source that the network refuses

## Next steps

1. Merge both pull requests with merge commits, each only with the user's approval (D-003, D-031).
2. Confirm that `v0.3.0` and `latest` are published, then give the user the tag and release commands.
3. After the GitHub release, mark Jira version `v0.3.0` Released, and complete sprint 1 with the user's approval.

## Pending container publication (registry profile only)

- Stable `v0.3.0`.

## Pending Jira reconciliation (Jira mode only)

- Version `v0.2.0` (id 10000) is unreleased until the user has pushed tag `v0.2.0` on `51b1de1` and made the GitHub release.
- HH-19 and HH-57 are in Verify for the iPhone checks.

## Waiting on the user

- approval of the two merges
- the tags and GitHub releases
- checks of HH-1, HH-2 and HH-3, whenever convenient
