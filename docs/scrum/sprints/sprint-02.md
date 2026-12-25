# Sprint 02: Image Publishing

| Field | Value |
| --- | --- |
| Status | Ready to merge |
| Branch | `sprint/02-image-publishing`, cut from `main` at `873b346` |
| Planned | 2026-12-25 |
| Approved | 2026-12-25, asked for directly by the user (D-014, D-016), changed the same day (D-017, then D-019) |
| Review passed | 2026-12-25 |
| Version | no release |
| Points | planned 2, changed to 3 (capacity 20); completed: 3 |
| Sprint goal | Development builds become `nightly` images, and `latest` changes only when the user approves the merge into `main` |
| Traceability | D-019, D-020 |
| Carried in | Retro action: suggest the constant naming rules and a PowerShell section for dev-standards (User, still open) |
| Not in this sprint | The next patch; Dependabot pull requests 19 and 20 |

## Why this sprint

The user asked on 2026-12-25 that images change only when features are ready to test. Until this is merged, every merge to
`main` publishes, so it comes before the next patch.

_Changed on 2026-12-25, before the merge: the user chose a `develop` branch with `nightly` images instead of publishing on request.
B-017 replaces B-016. The sprint's pull request now goes into `develop`, which was created from `main` at `873b346`._

_Changed again on 2026-12-25, before any merge: there is no `develop` branch. The sprint branch itself publishes `nightly`, and the pull
request goes into `main` again (D-019)._

## Plan decisions for the user

| ID | Question | Recommendation |
| --- | --- | --- |
| S02-Q1 | none | |

## Items

Work in this order. Status is tracked on `KANBAN.md`; this table records what proves each item is done.

| ID | Title | Type | Points | Branch | Evidence of done |
| --- | --- | --- | --- | --- | --- |
| B-016 | Image publishing on request | ci | 2 | `ci/image-publishing-on-request` | actionlint and the workflow's conditions, read for each trigger; replaced by B-017 before the merge |
| B-017 | Nightly and stable image trains | ci | 3 | `ci/nightly-and-stable-image-trains`, `ci/nightly-from-sprint-branch` | actionlint; the conditions read for each trigger; a `latest` and a `nightly` stack run side by side with separate volumes, passwords and databases. The first runs on the sprint branch and `main` are left |

## Acceptance criteria

### B-016 Image publishing on request (replaced by B-017)

- [x] A push to `main`, a pull request and the weekly run never publish images
- [ ] Starting the workflow on `main` with the publish option publishes both images, after every check passes
- [x] The only tag that is published is `latest`
- [x] The Portainer guide and the project notes describe this

### B-017 Nightly and stable image trains

- [ ] A push to a sprint branch publishes both images as `nightly`, after every check passes, and never changes `latest`
- [ ] `latest` changes only after a push to `main`
- [x] Pull requests, the weekly run and pushes that change only documents publish nothing
- [x] A nightly stack runs beside the normal one with its own data, and the Portainer guide explains how
- [x] The project notes describe what each branch publishes

## Risks and dependencies

| Risk or dependency | Effect | Plan |
| --- | --- | --- |
| Merging this sprint publishes `latest` | The server gets the version from sprint 01 at its next update. The app behaves the same | Say so when asking for approval |
| A nightly can change the database in ways that `latest` cannot undo | Switching a stack from `nightly` back to `latest` can break it | Run nightlies in a second stack with its own data |
| No tag for a single commit | An older version cannot be chosen by its commit any more | Go back by building the older commit on the server |
| New dependencies | none | |

## Expected version bump

None. Only the CI configuration and documents change.

## Verification commands

```
python scripts/code_style.py check
python tests/PortainerStack.Integration.py
```

---

## Checkpoints

One row per working session. Keep entries short and factual.

| Date | Done since last checkpoint | Next | Blockers / decisions needed | Goal confidence |
| --- | --- | --- | --- | --- |
| 2026-12-25 | Sprint planned and started | B-016 | none | High |
| 2026-12-25 | B-016 built and reviewed | CI, then the user's approval to merge | Approval of the merge | High |
| 2026-12-25 | The user changed the plan (D-017); B-017 built in its place and reviewed | CI, then the user's approval to merge into `develop` | Approval of the merge | High |
| 2026-12-25 | The user dropped `develop` (D-019); B-017 changed to match and reviewed | CI and the first nightly, then the user's approval to merge into `main` | Approval of the merge | High |

## Review

- **Date:** 2026-12-25
- **Outcome:** Accepted with items left to verify

| Check | Result | Notes |
| --- | --- | --- |
| Acceptance criteria, every item | Pass, two left | B-017: `nightly` is checked in the run on this branch, and `latest` after the merge |
| Test suite | Left to CI | No app, script or container file changed. The 11 Python tests passed; the rest runs on the pull request. The two stacks were started from locally built stand-in images |
| Formatter | Pass, PowerShell left to CI | PSScriptAnalyzer could not be installed here; no PowerShell file changed |
| Linter | Pass, PowerShell left to CI | `python scripts/code_style.py check`, and actionlint for the workflow |
| Full diff read (style, debug code, secrets) | Pass | |
| Security audit | Not run | No dependency changed; CI scans them |
| Branch and commit rules | Pass | Every commit message passes the hook |
| README and docs up to date | Pass | |
| KANBAN.md matches reality | Pass | |
| Checks that could not run here | Left to CI | Semgrep, the page scan, image scans (K-001), PSScriptAnalyzer |

### Problems found and fixed

- `docs/self-hosting.md` still said that every merge publishes images

### Left for the user to verify

- none; the agent checks B-017 in the run on the sprint branch, and in the run on `main` after the merge

### Carried over

- none

## Retrospective

### What worked

- Asking for approval before merging let the user choose a better design while it was still cheap to change

### What did not work

- Publishing on every merge was set up without asking the user when images should change

### Improvement actions

Carried into the next sprint's plan.

| Action | Owner | Due | Status |
| --- | --- | --- | --- |
| Suggest the constant naming rules and a PowerShell section for dev-standards | User | When convenient | Open |

### Added to LESSONS.md

- none
