# Sprint 02: Image Publishing

| Field | Value |
| --- | --- |
| Status | In progress |
| Branch | `sprint/02-image-publishing`, cut from `main` at `873b346` |
| Planned | 2026-12-25 |
| Approved | 2026-12-25, asked for directly by the user (D-014, D-016) |
| Review passed | not yet |
| Version | no release |
| Points | planned 2 (capacity 20); completed: filled in at the review |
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
| B-016 | Image publishing on request | ci | 2 | `ci/image-publishing-on-request` | filled in when the item reaches Verify |

## Acceptance criteria

### B-016 Image publishing on request

- [ ] A push to `main`, a pull request and the weekly run never publish images
- [ ] Starting the workflow on `main` with the publish option publishes both images, after every check passes
- [ ] The only tag that is published is `latest`
- [ ] The Portainer guide and the project notes describe this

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

## Review

- **Date:** YYYY-MM-DD
- **Outcome:** Accepted / Accepted with items left to verify / Not accepted

| Check | Result | Notes |
| --- | --- | --- |
| Acceptance criteria, every item | | |
| Test suite | | |
| Formatter | | |
| Linter | | |
| Full diff read (style, debug code, secrets) | | |
| Security audit | | |
| Branch and commit rules | | |
| README and docs up to date | | |
| KANBAN.md matches reality | | |
| Checks that could not run here | | listed as known issues |

### Problems found and fixed

- none

### Left for the user to verify

- none

### Carried over

- none

## Retrospective

### What worked

- 

### What did not work

- 

### Improvement actions

Carried into the next sprint's plan.

| Action | Owner | Due | Status |
| --- | --- | --- | --- |
| none | | | |

### Added to LESSONS.md

- none
