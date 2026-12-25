# Handoff

_Last updated: 2026-12-25 · Tool: Claude Code · Branch: sprint/02-image-publishing_

Rewritten at the end of every working session, so the next session (in any tool) can carry on.
History lives in the sprint file's checkpoints; this file only says where things stand now.

## Active task

Sprint 02, Image Publishing. B-017 is built and reviewed; it replaced B-016.

## Current state

`develop` now sits between the sprint branches and `main` (D-017); read the Project notes in `AGENTS.md`.
The work is on `sprint/02-image-publishing`, with a pull request into `develop`. See the [sprint file](scrum/sprints/sprint-02.md).
The `latest` images are still the ones from commit `a098a47`. The run that would have replaced them after sprint 01 was cancelled.

## In flight

- CI on the pull request. Semgrep, the page scan, PSScriptAnalyzer and the real image builds run only there.

## Tried and rejected

- Publishing on request (B-016): the user chose the `develop` branch instead

## Next steps

1. Fix anything that CI reports.
2. After the user approves, merge the pull request into `develop` with a merge commit (D-003). Check that its run publishes `nightly` and leaves `latest` alone.
3. Plan sprint 03, from `develop`. The user wants it to be the next patch, from the items marked "next patch" in `docs/scrum/IDEAS.md`, but has not said to start yet.
4. When the user says that `develop` is ready, open the release pull request into `main`. After it publishes `latest`, move B-017 to Done.
   Until then, `main` keeps its old notes and workflow, so merge nothing else into it.
5. The C# cleanup, B-007 and B-008, is meant for the sprint after the patch (D-010).

## Waiting on the user

- approval to merge the sprint 02 pull request into `develop`
