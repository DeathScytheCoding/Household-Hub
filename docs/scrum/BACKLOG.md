# Household Hub Backlog

Every piece of planned work, and what "done" means for each one. Items are never deleted or renumbered.
**Status is not kept here**: it lives only on [KANBAN.md](KANBAN.md).

**IDs:** new items use `B-001`, `B-002`, and so on. Items brought in from older planning files keep their original IDs.

**Priority:** `P1` next, `P2` soon, `P3` someday.

**Estimate:** story points on the scale 1, 2, 3, 5, 8, 13, comparing items with each other, not hours.
`13` means the item must be split before a sprint takes it. `TBD` means investigation is needed first (make that an item).
Re-estimate when you learn something that changes the work, and keep a dated note of the old estimate.

**Type:** the commit type the item will be squash merged as: `feat`, `fix`, `refactor`, `perf`, `style`, `docs`, `test`, `build`, `ci`, `chore`.

**Title:** a short noun phrase naming the feature or fix. It becomes the branch name (`feat/login-page`) and the commit title (`feat: login page`).

**Requirements:** each item names the spec IDs it delivers (`F-2`, `AC-4`) from [../SPEC.md](../SPEC.md).
Work that is not in the spec yet gets a spec change and a decision first.

## Definition of Ready

An item may move from Proposed to Ready only when:

- Its outcome for the user is clear.
- It has an ID, type, priority, estimate and spec references.
- Its acceptance criteria are observable and testable.
- Its dependencies and known risks are written down.
- It is estimated at 8 points or fewer, or has been split.
- An agent could start it without inventing major requirements. (Investigation can itself be an item.)

## Index

| ID | Title | Type | Priority | Points | Requirements |
| --- | --- | --- | --- | --- | --- |
| B-001 | Dev standards setup | chore | P1 | 3 | none (project process) |
| B-002 | Project documents | docs | P1 | 5 | none (project process) |
| B-003 | Formatter and linter setup | build | P1 | 5 | none (project process) |
| B-004 | Code formatting | style | P1 | 3 | none (project process) |
| B-005 | README layout | docs | P1 | 2 | none (project process) |
| B-006 | Changelog | docs | P1 | 1 | none (project process) |
| B-007 | C# doc comments | docs | P2 | 8 | none (code style) |
| B-008 | C# line length | style | P2 | 5 | none (code style) |

## Items

<!--
### B-001 Login page

- **Type:** feat
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** F-1, AC-1
- **From idea:** Users should be able to sign in
- **Depends on:** none
- **Description:** A page where existing users sign in with email and password.
- **Acceptance criteria:**
  - A user with a valid email and password reaches the dashboard
  - A wrong password shows an error and does not say which field was wrong
  - The form works with the keyboard alone
- **Notes:** dated notes when the item changes (re-estimated, split, reworded), never erased
-->

### B-001 Dev standards setup

- **Type:** chore
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** none
- **Description:** The rules, commit hook, editor settings and pull request template from dev-standards 1.3.1, replacing the old commit rules.
- **Acceptance criteria:**
  - `AGENTS.md` holds every FIXED section of the 1.3.1 template character for character, and no `{{PLACEHOLDER}}` remains
  - Its Project notes record the two exceptions the user approved: Claude merges a sprint PR after the user approves that merge, and Claude credits and the "Requested by" line are allowed
  - The commit hook rejects a badly formatted message and accepts a correct one, with or without the credit lines
  - `.gitmessage` and the old commit rules are gone; `.editorconfig`, `.gitattributes`, the PR template and the `.gitignore` additions are in place
- **Notes:** none

### B-002 Project documents

- **Type:** docs
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** B-001
- **Description:** The specification, decisions, known issues, lessons and handoff files, and the old planning files converted into `docs/scrum/`.
- **Acceptance criteria:**
  - Every item of the old `BACKLOG.md` is in `docs/scrum/BACKLOG.md` with its ID and full scope text, and on `KANBAN.md` exactly once
  - Every old planning file is at the place listed in this sprint's plan, moved with `git mv` before it is edited
  - `docs/SPEC.md` keeps the wording and section numbers of `MASTER-DESIGN-SPEC.md` and has the "How to use this document" section
  - No link in a tracked Markdown file points to a file that is missing
- **Notes:** none

### B-003 Formatter and linter setup

- **Type:** build
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** B-001
- **Description:** `dotnet format`, Ruff, shfmt, ShellCheck and PSScriptAnalyzer, with pinned versions, plus the CI step if S01-Q3 is approved.
- **Acceptance criteria:**
  - One documented command each formats and checks C#, Python, shell and PowerShell
  - The linters report nothing except formatting that B-004 fixes; every rule turned off has a written reason
  - `HouseholdHub.csproj` has `<Version>0.1.0</Version>`, warnings are errors, and the app builds
  - If S01-Q3 is approved, CI fails when a file is not formatted or a linter reports a problem
- **Notes:** none

### B-004 Code formatting

- **Type:** style
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** B-003
- **Description:** The formatters run over the whole codebase, and nothing else in the commit.
- **Acceptance criteria:**
  - Every format check passes
  - The commit contains formatting only, and the generated pages behave the same: the full test suite passes after it
  - SQL migrations are unchanged
- **Notes:** none

### B-005 README layout

- **Type:** docs
- **Priority:** P1
- **Estimate:** 2
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** B-002, B-003
- **Description:** `README.md` in the dev-standards layout.
- **Acceptance criteria:**
  - The README has every section of the template, in order
  - All setup, upgrade, push, LAN, proxy and recovery instructions are still in the README or in a document it links to
- **Notes:** none

### B-006 Changelog

- **Type:** docs
- **Priority:** P1
- **Estimate:** 1
- **Requirements:** none (project process)
- **From idea:** Set up this project with my development standards
- **Depends on:** none
- **Description:** `CHANGELOG.md` for people who use the app.
- **Acceptance criteria:**
  - `CHANGELOG.md` follows the template and says that changes before versioning started were not recorded by version
  - It has no version heading, because this sprint makes no release
- **Notes:** none

### B-007 C# doc comments

- **Type:** docs
- **Priority:** P2
- **Estimate:** 8
- **Requirements:** none (code style)
- **From idea:** Plan the cleanup of the existing C# code as a future sprint too
- **Depends on:** B-004
- **Description:** Doc comments on the public C# members that lack them, 389 when sprint 01 was planned, and the missing-comment warning turned back on. Making a member `internal` or `private` is also a fix where nothing outside its file or project uses it.
- **Acceptance criteria:**
  - `HouseholdHub.csproj` no longer turns off warning CS1591, and the build has no warnings
  - Each comment says what the member does, its parameters, what it returns and what errors it can raise, where they apply
  - The full test suite passes
- **Notes:** 2026-12-25: requested by the user (D-010). Meant for the same sprint as B-008, after the next patch.

### B-008 C# line length

- **Type:** style
- **Priority:** P2
- **Estimate:** 5
- **Requirements:** none (code style)
- **From idea:** Plan the cleanup of the existing C# code as a future sprint too
- **Depends on:** B-004
- **Description:** The C# lines over 120 characters wrapped by hand, because `dotnet format` does not do it. There were 1,167 in the app and its tests when sprint 01 was planned.
- **Acceptance criteria:**
  - No C# line is over 120 characters, except where splitting a string would change the page or the SQL that it produces
  - CI fails when a new line is too long
  - The generated pages are unchanged, and the full test suite passes
- **Notes:** 2026-12-25: requested by the user (D-010). Meant for the same sprint as B-007, after the next patch.
