# Sprint 02: Image Publishing

| Field | Value |
| --- | --- |
| Status | Ready to merge |
| Branch | `sprint/02-image-publishing`, cut from `main` at `873b346` |
| Planned | 2026-12-25 |
| Approved | 2026-12-25, asked for directly by the user (D-014, D-016) |
| Review passed | 2026-12-25 |
| Version | no release |
| Points | planned 2 (capacity 20); completed: 2 |
| Sprint goal | Merging to `main` no longer changes the images that the user's server installs |
| Traceability | D-014, D-015 |
| Carried in | Retro action: suggest the constant naming rules and a PowerShell section for dev-standards (User, still open) |
| Not in this sprint | The next patch; the nightly and stable trains (B-017), which wait for 1.0.0; Dependabot pull requests 19 and 20 |

## Why this sprint

The user asked on 2026-12-25 that images change only when features are ready to test. Until this is merged, every merge to
`main` publishes, so it comes before the next patch.

## Plan decisions for the user

| ID | Question | Recommendation |
| --- | --- | --- |
| S02-Q1 | none | |

## Items

Work in this order. Status is tracked on `KANBAN.md`; this table records what proves each item is done.

| ID | Title | Type | Points | Branch | Evidence of done |
| --- | --- | --- | --- | --- | --- |
| B-016 | Image publishing on request | ci | 2 | `ci/image-publishing-on-request` | actionlint and the workflow's conditions, read for each trigger; the first publish on request is left |

## Acceptance criteria

### B-016 Image publishing on request

- [x] A push to `main`, a pull request and the weekly run never publish images
- [ ] Starting the workflow on `main` with the publish option publishes both images, after every check passes
- [x] The only tag that is published is `latest`
- [x] The Portainer guide and the project notes describe this

## Risks and dependencies

| Risk or dependency | Effect | Plan |
| --- | --- | --- |
| Publishing runs only on `main` | It cannot be tried before the merge | Check the conditions on the branch; the first publish on request is the real test |
| Only one tag | An older version cannot be chosen by its commit any more | Go back by building the older commit on the server |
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

## Review

- **Date:** 2026-12-25
- **Outcome:** Accepted with items left to verify

| Check | Result | Notes |
| --- | --- | --- |
| Acceptance criteria, every item | Pass, one left | Publishing on request can run only after the merge |
| Test suite | Left to CI | No app, script or container file changed. The 11 Python tests passed; the rest runs on the pull request |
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

- none; the agent checks B-016 at the first publish that the user asks for

### Carried over

- none

## Retrospective

### What worked

- A one-item sprint kept the change small

### What did not work

- Publishing on every merge was set up without asking the user when images should change

### Improvement actions

Carried into the next sprint's plan.

| Action | Owner | Due | Status |
| --- | --- | --- | --- |
| Suggest the constant naming rules and a PowerShell section for dev-standards | User | When convenient | Open |

### Added to LESSONS.md

- none
