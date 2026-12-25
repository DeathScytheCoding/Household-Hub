# Handoff

_Last updated: 2026-12-25 · Tool: Claude Code · Branch: sprint/02-image-publishing_

Rewritten at the end of every working session, so the next session (in any tool) can carry on.
History lives in the sprint file's checkpoints; this file only says where things stand now.

## Active task

Sprint 02, Image Publishing. B-017 is built and reviewed; it replaced B-016.

## Current state

The work is on `sprint/02-image-publishing`, with a pull request into `main`. See the [sprint file](scrum/sprints/sprint-02.md).
Sprint branches now publish `nightly` images, and merging into `main` publishes `latest` (D-019).
Before this merge, the `latest` images are still the ones from commit `a098a47`.

## In flight

- CI on the sprint branch and the pull request. Semgrep, the page scan, PSScriptAnalyzer and the real image builds run only there.

## Tried and rejected

- Publishing on request (B-016), and a separate `develop` branch (D-017): the user chose nightlies from the sprint branch

## Next steps

1. Fix anything that CI reports, and check that the run on the sprint branch published `nightly` only.
2. After the user approves, merge the pull request into `main` with a merge commit (D-003). That publishes `latest`; check it, then move B-017 to Done.
3. Plan sprint 03. The user wants it to be the next patch, from the items marked "next patch" in `docs/scrum/IDEAS.md`, but has not said to start yet.
4. The C# cleanup, B-007 and B-008, is meant for the sprint after the patch (D-010).

## Waiting on the user

- approval to merge the sprint 02 pull request
