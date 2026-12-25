# Sprint 01: Standards Migration

| Field | Value |
| --- | --- |
| Status | Ready to merge |
| Branch | `sprint/01-standards-migration`, cut from `main` at `a098a47` |
| Planned | 2026-12-25 |
| Approved | 2026-12-25 (D-001) |
| Review passed | 2026-12-25 |
| Version | no release (the version is set to 0.1.0 as the starting point) |
| Points | planned 19 (capacity 20); completed: 19 |
| Sprint goal | The project is planned, written, committed and released by dev-standards 1.3.1, and the app behaves exactly as before |
| Traceability | None: this sprint changes how the project is run, not what the app does |
| Carried in | none |
| Not in this sprint | The next patch and any new feature; the two open Dependabot pull requests (19 and 20); the old reminders branch; missing doc comments and long C# lines (see S01-Q1) |

## Why this sprint

The user asked for the project to follow dev-standards. Doing it before the next patch means that the patch is the first
work planned the new way, and that the large formatting change does not collide with it.

## Answers already given

The user answered the setup questions on 2026-12-25. They become entries in `docs/DECISIONS.md` in B-002.

- The version starts at 0.1.0. The user decides when it becomes 1.0.0. There are no past versions to tag.
- Other branches are left alone. There is no unpushed work.
- The old commit rules are replaced. The planning files are converted as listed below, and this is sprint 01.
- SEC-01, SEC-02, SEC-03 and P1-10 go to **Verify**, because only checks on the user's server and phones remain. SEC-08 goes to **Blocked**.
- The saved requests go to `IDEAS.md`.
- **Exception to the standards:** Claude merges sprint pull requests, but only after the user approves that merge.
- **Exception to the standards:** Claude credits and the "Requested by" line are allowed in commits and pull requests.
  The standard hook rejects credit lines, so this project's copy accepts them at the end of a message. Nothing else in the hook changes.

## Plan decisions for the user

| ID | Question | Recommendation |
| --- | --- | --- |
| S01-Q1 | The existing C# code has 389 public members without a doc comment and 1,167 lines over 120 characters, counted before formatting, which the formatter does not wrap. Fix them in this sprint? | No. Turn off only the missing-comment warning for now, record it as a known issue, and keep the cleanup in `IDEAS.md`. New and changed code follows the rules from now on. |
| S01-Q2 | The only JavaScript is the 19-line `sw.js` and small scripts inside the C# pages. Add Node, npm and ESLint for it? | No. Follow the JavaScript rules by hand, and add ESLint if the app gets more JavaScript. |
| S01-Q3 | Add the format and lint checks to the CI workflow, so that a pull request fails when they do? | Yes. It adds one job to `security.yml` and changes no existing check. |
| S01-Q4 | The Python tests use `unittest` and the C# checks are partly small console programs. The standards name pytest and xUnit. Convert them? | No. They work and CI runs them. New C# unit tests use xUnit, which the project already has. |

## Where each old file goes

| Old file | New place |
| --- | --- |
| `BACKLOG.md` | `docs/scrum/BACKLOG.md`, with every status on `docs/scrum/KANBAN.md`. "Open product decisions" become open entries in `docs/DECISIONS.md`. "Cross-cutting requirements" move to `docs/SPEC.md`. |
| `SPRINT-PLAN.md` | removed; it only points to other files |
| `MASTER-DESIGN-SPEC.md` | `docs/SPEC.md`: same wording and numbering, with Markdown headings and the "How to use this document" section added |
| `SECURITY-SPEC.md` | `docs/security/SECURITY-SPEC.md`, linked from `docs/SPEC.md` |
| `SECURITY-FOUNDATION-A-CHECKLIST.md`, `SECURITY-FOUNDATION-B-CHECKLIST.md` | `docs/security/`, linked from the backlog |
| `docs/sprints/*.md` (11 records without numbers) | `docs/archive/sprints/`, with only their links updated |
| `AGENTS.md` | rebuilt from the template; the old commit rules are replaced |
| `.gitmessage` | removed; it describes the old commit rules |
| `docs/security/*.md`, `docs/portainer.md`, `scripts/README.md` | stay where they are, with links updated |

Backlog statuses map as follows: Done, and Done for MVP → **Done**; Not started → **Ready**; Deferred → **Deferred**.
The "Updating this backlog" and "Status key" sections are dropped, because `AGENTS.md` and the board replace them.
The rule that a passing CI run does not complete work on the user's server moves to Project notes.

## Items

Work in this order. Status is tracked on `KANBAN.md`; this table records what proves each item is done.

| ID | Title | Type | Points | Branch | Evidence of done |
| --- | --- | --- | --- | --- | --- |
| B-001 | Dev standards setup | chore | 3 | `chore/dev-standards-setup` | FIXED sections compared with the template (10 of 10 identical); hook tried on 7 messages (3 accepted, 4 rejected, as intended) |
| B-002 | Project documents | docs | 5 | `docs/project-documents` | Script checks: all 43 item IDs on the board exactly once; every line of the old spec present; no text lost except the dropped sections; every Markdown link resolves |
| B-003 | Formatter and linter setup | build | 5 | `build/formatter-and-linter-setup` | On a copy formatted with `code_style.py format`: `code_style.py check` reports no problems, and all four C# projects build with warnings as errors |
| B-004 | Code formatting | style | 3 | `style/code-formatting` | `code_style.py check` passes. All 1,696 text strings in the compiled app are identical to `main`. Passed: authorization checks, 53 schedule tests, 11 Python tests, integration test, 272 route checks, 24 reminder checks, Portainer stack, backup and restore, deployment check. No SQL file changed |
| B-005 | README layout | docs | 2 | `docs/readme-layout` | Script check: every old README paragraph is in `README.md` or `docs/self-hosting.md`, and every link resolves |
| B-006 | Changelog | docs | 1 | `docs/changelog` | `CHANGELOG.md` follows the template and has no version heading |

## Acceptance criteria

### B-001 Dev standards setup

- [x] `AGENTS.md` holds every FIXED section of the 1.3.1 template character for character, and no `{{PLACEHOLDER}}` remains
- [x] Its Project notes record the two exceptions the user approved: Claude merges a sprint PR after the user approves that merge, and Claude credits and the "Requested by" line are allowed
- [x] The commit hook rejects a badly formatted message and accepts a correct one, with or without the credit lines
- [x] `.gitmessage` and the old commit rules are gone; `.editorconfig`, `.gitattributes`, the PR template and the `.gitignore` additions are in place

### B-002 Project documents

- [x] Every item of the old `BACKLOG.md` is in `docs/scrum/BACKLOG.md` with its ID and full scope text, and on `KANBAN.md` exactly once
- [x] Every old planning file is at the place listed in this sprint's plan, moved with `git mv` before it is edited
- [x] `docs/SPEC.md` keeps the wording and section numbers of `MASTER-DESIGN-SPEC.md` and has the "How to use this document" section
- [x] No link in a tracked Markdown file points to a file that is missing

### B-003 Formatter and linter setup

- [x] One documented command each formats and checks C#, Python, shell and PowerShell
- [x] The linters report nothing except formatting that B-004 fixes; every rule turned off has a written reason
- [x] `HouseholdHub.csproj` has `<Version>0.1.0</Version>`, warnings are errors, and the app builds
- [x] If S01-Q3 is approved, CI fails when a file is not formatted or a linter reports a problem

### B-004 Code formatting

- [x] Every format check passes
- [x] The commit contains formatting only, and the generated pages behave the same: the full test suite passes after it
- [x] SQL migrations are unchanged

### B-005 README layout

- [x] The README has every section of the template, in order
- [x] All setup, upgrade, push, LAN, proxy and recovery instructions are still in the README or in a document it links to

### B-006 Changelog

- [x] `CHANGELOG.md` follows the template and says that changes before versioning started were not recorded by version
- [x] It has no version heading, because this sprint makes no release

## Risks and dependencies

| Risk or dependency | Effect | Plan |
| --- | --- | --- |
| Large formatting change | On a trial run, about 2,500 lines added and 700 removed in the 22 C# app files, and about 800 added and 200 removed in 13 Python files. PowerShell, shell and test C# come on top. | Keep it in one formatting-only commit, and run the full test suite after it |
| Formatting moves the published example push keys used in tests | The secret scan reports them again | Add the new locations to `.gitleaksignore` in a separate commit |
| Rules in the linters that need code changes | Ruff reported 147 findings, 18 of them fixed automatically; most are missing docstrings and warnings about running commands | Fix them in B-003, or turn a rule off with a written reason |
| Merging publishes new images | The server gets the reformatted app at its next update | No database change is involved; the full test suite and CI must pass first |
| New dependencies | Development tools only: Ruff, shfmt, ShellCheck, PSScriptAnalyzer | Pin the versions; nothing is added to the app or its images |
| Semgrep and the page scan cannot run in the agent's environment | They are checked only in CI | Confirm them on the pull request |

## Expected version bump

None. Nothing a user would notice changes, so the sprint makes no release. The project file gets version 0.1.0 as its
starting point, and the first release comes with the next sprint that changes the app.

## Verification commands

```
dotnet format HouseholdHub/HouseholdHub.csproj --verify-no-changes
dotnet build HouseholdHub/HouseholdHub.csproj -c Release -p:SecurityAnalysis=true
dotnet run --project tests/HouseholdHub.AuthorizationChecks.csproj -c Release
dotnet test tests/recurrence-checks/HouseholdHub.RecurrenceChecks.csproj -c Release
ruff format --check . && ruff check .
python -m unittest discover -s tests -p "test_*.py"
docker compose -f compose.yaml -f compose.dev.yaml -f compose.push.yaml up --build -d --wait
pwsh -File tests/HouseholdHub.Integration.ps1
python tests/RouteAccess.Integration.py
```

---

## Checkpoints

One row per working session. Keep entries short and factual.

| Date | Done since last checkpoint | Next | Blockers / decisions needed | Goal confidence |
| --- | --- | --- | --- | --- |
| 2026-12-25 | Sprint planned | Waiting for approval | Plan approval | Not assessed |
| 2026-12-25 | Plan approved | B-001 Dev standards setup | none | High |
| 2026-12-25 | All six items built, reviewed and handed off | CI, then the user's approval to merge | Approval of the merge | High |

## Review

- **Date:** 2026-12-25
- **Outcome:** Accepted

| Check | Result | Notes |
| --- | --- | --- |
| Acceptance criteria, every item | Pass | The CI job itself first runs on the pull request |
| Test suite | Pass | Authorization checks, 53 schedule tests, 11 Python tests, integration test, 272 route checks, 24 reminder checks, Portainer stack, backup and restore. The container images were stand-ins built from the same base images; CI builds the real ones |
| Formatter | Pass | `python scripts/code_style.py check` |
| Linter | Pass | The same command, and the .NET security build with no warnings |
| Full diff read (style, debug code, secrets) | Pass | The formatting diff was compared by tool instead of by eye: the compiled code of all 2,055 app methods and all 1,696 text strings are identical to `main`; the operator PowerShell scripts have the same tokens; the Python scripts differ only in the edits listed in B-003. No secrets found by Gitleaks |
| Security audit | Pass | No vulnerable packages |
| Branch and commit rules | Pass | Every commit message passes the hook |
| README and docs up to date | Pass | Every link in the Markdown files resolves |
| KANBAN.md matches reality | Pass | Every backlog item is on the board exactly once |
| Checks that could not run here | Left to CI | Semgrep, the page scan, image scans and the real image builds (K-001) |

### Problems found and fixed

- the C# naming rule from the standards also wanted an underscore on constants, so rules for constants were added
- formatting moved a published example key, which the secret scan then reported again; its new location is in `.gitleaksignore`

### Left for the user to verify

- none

### Carried over

- none

## Retrospective

### What worked

- Trying the formatters on a scratch copy before planning gave realistic sizes and risks
- Comparing the compiled app before and after proved that formatting changed nothing

### What did not work

- The first format run left braces that needed a second pass, and the PowerShell formatter left spaces at line ends

### Improvement actions

Carried into the next sprint's plan.

| Action | Owner | Due | Status |
| --- | --- | --- | --- |
| Suggest the constant naming rules and a PowerShell section for dev-standards | User | When convenient | Open |

### Added to LESSONS.md

- how to prove that a formatting change is harmless
- the C# formatter needs two passes
- build warnings are errors, except security advisories
