# Sprint 04: Standards 1.4.0

| Field | Value |
| --- | --- |
| Status | Ready to merge |
| Branch | `sprint/04-standards-v1-4-0`, cut from `main` at `51b1de1` |
| Planned | 2026-12-26 |
| Approved | 2026-12-26, as the upgrade plan (D-028, D-032) |
| Review passed | 2026-12-26, accepted with items left to verify |
| Version | no release |
| Points | planned 19 (capacity 20); completed: none counted until the merge and publication are verified |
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
| B-025 | Dev standards v1.4.0 | chore | 3 | `chore/dev-standards-v1-4-0` | Fixed sections copied by script; hook rejects a bodyless commit on `development` and accepts credit lines |
| B-026 | Development branch and versioned images | ci | 8 | `ci/development-branch-and-versioned-images` | `tests/test_publish_images.py`; actionlint (one known false report); live publication left |
| B-027 | Dependency updates | build | 2 | `build/dependency-updates` | Full checks of the sprint branch passed |
| B-028 | Planning moved to Jira | chore | 5 | `chore/planning-moved-to-jira` | 56 issues in HH, statuses checked by search; see `docs/jira/MIGRATION.md` |
| B-029 | Merged sprint branch cleanup | ci | 1 | `ci/merged-sprint-branch-cleanup` | actionlint; checked after the merge |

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

## Review results

| Check | Result | Notes |
| --- | --- | --- |
| Acceptance criteria | Pass, two left | B-026 needs a live publication, B-029 needs the merge |
| Tests | Pass | 17 Python tests here; all C# and container checks in the run of the sprint branch (run 51972629546) |
| Formatter and linter | Pass | `code-style` job of the same run |
| Security audit | Pass | Static analysis, secret, dependency and image scans of the same run |
| Branch and commit rules | Pass | One squash commit for each item |

### Left for the user to verify

- B-026: after the merge, create `development`, set `CONTAINER_PUBLISH_ENABLED`, and check the first nightly and the first `latest`
- B-029: the sprint branch is gone after the merge

## Retrospective

### What worked

- One script checked the new publishing rules without a registry

### What did not work

- The first Jira list missed a request that was made in chat and not yet written down
- GitHub refused the agent's branch deletions, tags and releases

### Improvement actions

| Action | Owner | Due | Status |
| --- | --- | --- | --- |
| Write requests from chat into Jira as Proposed when they are made | Agent | From now | Open |
| Suggest a merged-branch rule, the constant naming rules and a PowerShell section for dev-standards | User | When convenient | Open |

### Added to LESSONS.md

- Sprint branch pushes start no checks; `queue: max` and actionlint
