# AGENTS.md — Household Hub

<!-- dev-standards: v1.5.0 -->
<!-- FIXED sections belong to dev-standards. Keep the markers. Edit FILL sections for this project. -->

Read this file first. Before taking an action listed below, read the matching local rule files and follow their gates. Apply project notes and the selected profiles.

<!-- BEGIN FILL: project -->
## Project

- **Name:** Household Hub
- **Description:** A self-hosted household app for tasks, calendar, routines, reminders and a shared knowledge base.
- **Languages and stack:** C# on ASP.NET Core 10 with PostgreSQL 18, run with Docker Compose; Python, PowerShell and shell scripts
- **Version is stored in:** `HouseholdHub/HouseholdHub.csproj` (`<Version>`)
- **Repository:** https://github.com/DeathScytheCoding/Household-Hub
- **Planning backend:** jira
- **Planning methodology:** scrum
- **Container publishing:** registry

## Commands

| Task | Command |
| --- | --- |
| Install dependencies | `dotnet restore HouseholdHub/HouseholdHub.csproj --locked-mode` |
| Run the project | `docker compose -f compose.yaml -f compose.dev.yaml up --build -d` |
| Run unit tests | `dotnet run --project tests/HouseholdHub.AuthorizationChecks.csproj -c Release`<br>`dotnet test tests/recurrence-checks/HouseholdHub.RecurrenceChecks.csproj -c Release`<br>`python -m unittest discover -s tests -p "test_*.py"` |
| Check before a push | `sh scripts/ci/check.sh` ([docs/CI.md](docs/CI.md)) |
| Run container tests | See [docs/testing.md](docs/testing.md) |
| Install the style tools | `python -m pip install -r requirements-dev.txt`<br>`pwsh -Command "Install-Module PSScriptAnalyzer -RequiredVersion 1.24.0 -Scope CurrentUser"` |
| Format | `python scripts/code_style.py format` |
| Lint | `python scripts/code_style.py check` |
| Security rules (.NET) | `dotnet build HouseholdHub/HouseholdHub.csproj -c Release -p:SecurityAnalysis=true` |
| Security audit | `dotnet list HouseholdHub/HouseholdHub.csproj package --vulnerable --include-transitive` |

## Layout

| Path | What it holds |
| --- | --- |
| `HouseholdHub/` | The app. `*Pages.cs` holds routes and HTML, `*Store.cs` the database access, `wwwroot/` the static files |
| `scripts/` | Set-up, backup, restore and security scripts; `migrations/` holds the database changes, in order |
| `tests/` | Unit checks and container tests |
| `deploy/` | The Portainer stack |
| `docs/` | Standards rules (`dev-standards/`), specification, decisions, Jira settings and delivery records (`jira/`), security documents and old records (`archive/`) |
| `compose*.yaml`, `Dockerfile*` | The containers and their optional overlays |
<!-- END FILL: project -->

<!-- BEGIN FIXED: routing -->
## Read before acting

| When | Read and apply |
| --- | --- |
| Start or finish project work, or resume after context loss | [Session rules](docs/dev-standards/rules/session.md) and [project handoff skill](docs/dev-standards/handoff/SKILL.md) |
| Capture, triage, plan or execute delivery work | For Markdown, [Scrum rules](docs/dev-standards/rules/scrum.md). For Jira, `docs/jira/WORKFLOW.md` and `docs/jira/CONFIG.yml`. Use only the configured planning backend. |
| Change code or documentation | [Engineering rules](docs/dev-standards/rules/engineering.md) and [this project's language rules](docs/dev-standards/rules/language.md) |
| Verify acceptance or review delivery work | [Shared Definition of Done](docs/dev-standards/rules/delivery-review.md), engineering rules and the review procedure for the configured backend |
| Create or clean up a branch, commit, squash merge or push | [Git rules](docs/dev-standards/rules/git.md) |
| Prepare or open a pull request | [Pull request rules](docs/dev-standards/rules/pull-requests.md) and Git rules |
| Decide a version bump, tag or finalize a release | [Release rules](docs/dev-standards/rules/releases.md) |
| Run a named command | [Project command files](docs/dev-standards/commands/) and the rules that command names |
| Check or update these standards on request | [Standards maintenance](docs/dev-standards/rules/maintenance.md) |

When container publishing is `registry`, read `docs/docker/WORKFLOW.md` and `docs/docker/CONFIG.yml` first for session start, delivery, branching, PRs, merge acceptance and releases. Their branch, completion and release rules take precedence. Use the active planning backend for its approvals and records. A missing Jira connection blocks Jira work. Keep Jira as the source of truth.
<!-- END FIXED: routing -->

<!-- BEGIN FIXED: agent-rules -->
## Always follow these rules

- Work within approved sprint or delivery scope or the user's direct request. Capture new ideas, bugs and improvements in the configured intake for later approval.
- Ask before unplanned dependencies, deleting files you did not create in this sprint, public interface or CI changes, Jira administration, material changes to scope, security, stored data or the spec, and irreversible actions. Make small decisions within scope and record them with Author `Agent`.
- Treat `docs/SPEC.md` as authoritative. Record a decision and update the spec in the same change when approved scope changes. Preserve decisions and evidence as history.
- Never fake completion, stub functionality to make it look done, or claim a check passed without running it. Run tests, formatter and linter before squash merges. Report unverified work in the summary and environment limits in `docs/KNOWN_ISSUES.md`. Record Jira product bugs in Jira.
- Keep credentials out of commits and handoffs. Never add AI attribution to commits, PRs or files.
- Never commit directly to `main` or registry `development`, force-push those branches or any sprint or delivery branch, rewrite pushed history, delete, move or rename a tag, or merge the integration or promotion PR. Bootstrap's approved first commit is the only main exception.
- Read `docs/LESSONS.md` before planning or starting a sprint or delivery. Tell the user immediately if a rule was broken.
- Read `docs/HANDOFF.md` through the handoff skill when current work state is missing. Update it before finishing a work session. Apply the configured checkpoint workflow for commits, pushes and planning records.
<!-- END FIXED: agent-rules -->

<!-- BEGIN FILL: language-style -->
## Language rules

Read [the project language rules](docs/dev-standards/rules/language.md) for the applicable stack.
<!-- END FILL: language-style -->

<!-- BEGIN FILL: notes -->
## Project notes

These notes win over the sections above where they differ.

**Exceptions to dev-standards, approved by the user**

- **Merging (D-003, D-031).** Claude merges a pull request, with a merge commit, but only after the user approves that merge.
  This covers pull requests into `development` and from `development` into `main`. An approval covers one pull request.
- **Publishing (D-028, D-042).** As in `docs/docker/WORKFLOW.md`: every merge into `development` publishes `nightly` images, and a
  merge into `main` publishes only when it raises the version number. Nothing is published unless the repository variable
  `CONTAINER_PUBLISH_ENABLED` is `true`.
- **Merged branches (D-043).** GitHub's "Automatically delete head branches" deletes merged branches, once a branch rule protects
  every branch except `sprint/`, `delivery/`, `claude/` and `dependabot/` from deletion. Until the user turns both on, merged
  branches stay. Never delete `main` or `development`. Delete local task branches after their squash merge.
- **Reused check results (D-041).** Content that passed the full checks in the last 7 days is not checked again, documents
  alone need only the secret scan, and the scheduled check runs monthly (`docs/CI.md`).
- **Credits (D-004).** Claude credits are allowed in commits and pull requests, and the "Requested by" line in pull request descriptions.
  In a commit the credit lines come last, after a blank line. The commit hook accepts them there; the rest of the hook is the standard one.
- **Existing C# code (D-006).** Members without doc comments and lines over 120 characters stay until B-007 and B-008. New and changed code follows the rules.
- **JavaScript (D-007).** There is no Node, ESLint, Vitest or `package.json`. Follow the JavaScript rules by hand.
- **Tests (D-009).** Python tests use `unittest`, and the container tests are scripts. New C# unit tests use xUnit, in `tests/recurrence-checks`.
- **Python.** The scripts use only the standard library, so there is no package or lock file, and `pip-audit` has nothing to check.
  Tool versions are pinned in `requirements-dev.txt`. The version of the project is in the C# project file only.

**This project**

- Jira project `HH` on deathscythecoding.atlassian.net. Old IDs such as `B-021` map to keys in `docs/jira/MIGRATION.md`.
  Sprint numbers continue from the newest record in `docs/jira/deliveries/`.
- The agent cannot push tags or create releases here; give the user the commands.
- Scopes for commits: `auth`, `lists`, `calendar`, `pages`, `routines`, `reminders`, `backup`, `deploy`.
- Dependabot opens its own pull requests. Leave them open, and take their updates into a sprint.
- Every route needs an entry in `tests/RouteAccess.Integration.py`, or CI fails.
- Migration number `006` is unused on purpose. A new migration must also be added to
  `scripts/Initialize-AuthSchema.ps1` and to the volume list in `compose.yaml`; check `Dockerfile.postgres` and
  `scripts/container/update-database.sh` too.
- A passing CI run does not complete work on the user's server. Record where that was checked, and by whom.
- Do not call the app production-ready or fit for the public internet until SEC-08 is done.
- Tests that run on the host must use the time zone name `America/Indiana/Indianapolis`.
<!-- END FILL: notes -->
