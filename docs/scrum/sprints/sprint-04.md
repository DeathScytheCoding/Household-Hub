# Sprint 04: Standards 1.4.0

| Field | Value |
| --- | --- |
| Status | In progress |
| Branch | `sprint/04-standards-v1-4-0`, cut from `main` at `51b1de1` |
| Planned | 2026-12-26 |
| Approved | 2026-12-26, as the upgrade plan (D-028, D-032) |
| Review passed | not yet |
| Version | no release |
| Points | planned 19 (capacity 20); completed: filled in at the review |
| Sprint goal | The project follows dev-standards 1.4.0, plans in Jira and builds its images from `development` and `main` |
| Traceability | D-028 to D-033 |
| Carried in | Retro action: suggest the constant naming rules and a PowerShell section for dev-standards (User, still open) |
| Not in this sprint | New app features; the second patch list; switching publishing on, which follows the merge |

## Why this sprint

The user's development standards changed, and they asked for both new options: Jira and the image publishing profile.

## Plan decisions for the user

| ID | Question | Recommendation |
| --- | --- | --- |
| S04-Q1 | none open; the plan was approved (D-028) | |

## Items

| ID | Title | Type | Points | Branch | Evidence of done |
| --- | --- | --- | --- | --- | --- |
| B-025 | Dev standards v1.4.0 | chore | 3 | `chore/dev-standards-v1-4-0` | |
| B-026 | Development branch and versioned images | ci | 8 | `ci/development-branch-and-versioned-images` | |
| B-027 | Dependency updates | build | 2 | `build/dependency-updates` | |
| B-028 | Planning moved to Jira | chore | 5 | `chore/planning-moved-to-jira` | |
| B-029 | Merged sprint branch cleanup | ci | 1 | `ci/merged-sprint-branch-cleanup` | |

## Acceptance criteria

See each item in [BACKLOG.md](../BACKLOG.md).

## Risks

| Risk | Effect | Response |
| --- | --- | --- |
| GitHub cannot protect the branches on this plan (K-002) | A direct push to `main` or `development` is possible | Agent rules and a pull request check |
| The first nightly and stable publication are the first live test | A publishing fault shows only then | Publishing stays off until the user switches it on |

## Checkpoints

| Date | Done | Next | Waiting on | Confidence |
| --- | --- | --- | --- | --- |
| 2026-12-26 | B-025 to B-027 and B-029 built | Full checks, then the Jira import list | The user's approval of the list | Medium |
