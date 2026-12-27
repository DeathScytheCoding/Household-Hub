# Handoff

_Last updated: 2026-12-27 · Tool: Claude Code · Branch: sprint/06-simple-lists_

Rewritten at the end of every working session, so the next session (in any tool) can carry on.
This file only says where things stand now. Live planning is in Jira, project HH.

## Active task

Sprint 06, simple lists and offline reading ([record](jira/deliveries/sprint-06.md)).

## Current state

HH-12, HH-60 and HH-59 are built, reviewed and in Verify. The version is 0.4.0.

## In flight

- the sprint pull request into `development`
- the v0.3.0 release into `main`, handled by another session

## Tried and rejected

- deleting branches, pushing tags and creating releases from the agent's environment: GitHub refuses it
- building `Dockerfile.postgres` in the cloud environment: it downloads source that the network refuses

## Next steps

1. After v0.3.0 is released, bring `development` into the sprint branch and run the checks again if it changed.
2. Merge the pull request into `development` only with the user's approval (D-003, D-031), then confirm the nightly.
3. Ask the user to check HH-12, HH-60 and HH-59 on the iPhone with the nightly.

## Pending container publication (registry profile only)

- Nightly of v0.4.0, after the merge.

## Pending Jira reconciliation (Jira mode only)

- Versions `v0.2.0` and `v0.3.0`: released once the user has made the tags and GitHub releases.
- Version `v0.4.0` does not exist yet; create it with the merge.

## Waiting on the user

- approval of the merge
- the tags and GitHub releases
