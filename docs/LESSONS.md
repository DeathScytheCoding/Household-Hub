# Household Hub — Lessons

> What hurt while working here, so no agent has to learn it twice. Every agent reads this before planning a sprint
> or starting work, and the retrospective adds to it. Keep entries short and concrete: name the file, command or API.
> If a lesson stops being true, remove it during a retrospective and say so in that sprint's retro.

## Landmines

Things in this codebase that look wrong or harmless but break something if changed.

- `scripts/migrations/` has no `006`. An unreleased draft used that number, so a new file must not take it.
- The edit page of a knowledge page has forms beside the editor. Each reload would lose typed text without `KeepDraftScript`.
- A task time of midnight means that the task has a date and no time. Use `LateAfter`, not `DueAt`, to decide whether it is late.
- `HouseholdHub/packages.lock.json` is checked with `--locked-mode`. After changing a package, run `dotnet restore` and commit the lock file.
- `.gitleaksignore` names findings by commit, file and line. The published example push keys in the tests are reported again
  when their lines change; add the new commit and line, and keep the old entries for the monthly scan of the whole history.
- The publish job builds images with `--provenance=false --sbom=false`. Without that, the registry creates a package that the workflow may not write to.

## Pitfalls and workarounds

Problems that come up again, and the way around them.

- A push to a sprint branch starts no checks. Start `security.yml` by hand on the branch (`workflow_dispatch`), or open the pull request.
- `actionlint` 1.7 does not know `queue: max` under `concurrency` and reports it. GitHub accepts it.
- Tests that run on the host need the time zone name `America/Indiana/Indianapolis`. The short name `America/Indianapolis`
  needs the `tzdata-legacy` package.
- `tests/HouseholdHub.Integration.ps1` needs an empty database. Run `docker compose ... down -v` on the test stack between runs, never on a real one.
- `dotnet build` can hang the shell in a cloud container after it finishes. Set `MSBUILDDISABLENODEREUSE=1`.
- To prove that a formatting change is harmless, compare the compiled method bodies and strings of the app before and after. They should be identical.
- `dotnet format` can leave a one-line block half expanded. `scripts/code_style.py format` therefore runs a second, whitespace-only pass.
- Build warnings are errors, except NuGet security advisories (NU1901 to NU1904). Otherwise a new advisory would stop the server from
  rebuilding an older version. The build with `-p:SecurityAnalysis=true` still fails on them.
- Semgrep rules and the ZAP image cannot be downloaded in the agent's cloud environment (K-001).

- The security rules build is incremental: after an ordinary build it reports nothing. Run it with `--no-incremental`.

## Dead ends (don't retry)

Approaches that were tried and failed, with the reason, so they are not tried again.

- none yet
