# Handoff

_Last updated: 2026-12-30 · Tool: Claude Code · Branch: sprint/08-dev-standards-v1-5-0_

Update this file through the project-handoff skill when meaningful work finishes or pauses.
This file only says where things stand now. Live planning is in Jira, project HH.

## Active task

Sprint 08, dev-standards 1.5.0, HH-76 ([record](jira/deliveries/sprint-08.md)).

## Current state

Built and reviewed. No version change (0.4.0).

## In flight

- the sprint pull request into `development`

## Tried and rejected

- deleting branches, pushing tags and creating releases from the agent's environment: GitHub refuses it
- building `Dockerfile.postgres` in the cloud environment: it downloads source that the network refuses

## Next steps

1. Merge the pull request only with the user's approval (D-003, D-031), then confirm the nightly is published.
2. Ask the user to add the branch rules and turn on automatic branch deletion (D-043, D-045).

## Pending container publication (registry profile only)

- The first nightly under the new rule, after the merge.

## Pending Jira reconciliation (Jira mode only)

- Sprints 06 and 07 are still open in Jira.

## Waiting on the user

- approval of the merge
