# Handoff

_Last updated: 2026-12-25 · Tool: Claude Code · Branch: sprint/02-image-publishing_

Rewritten at the end of every working session, so the next session (in any tool) can carry on.
History lives in the sprint file's checkpoints; this file only says where things stand now.

## Active task

Sprint 02, Image Publishing. Its one item, B-016, is built and reviewed.

## Current state

The work is on `sprint/02-image-publishing`, with a pull request into `main`. See the [sprint file](scrum/sprints/sprint-02.md).
The published images are still the ones from commit `a098a47`. The run that would have replaced them after sprint 01 was cancelled.

## In flight

- CI on the pull request. Semgrep, the page scan, PSScriptAnalyzer and the real image builds run only there.

## Tried and rejected

- nothing

## Next steps

1. Fix anything that CI reports.
2. After the user approves, merge the pull request with a merge commit (D-003). Until then, any other merge to `main` still publishes images.
3. Plan sprint 03. The user wants it to be the next patch, from the items marked "next patch" in `docs/scrum/IDEAS.md`, but has not said to start yet.
4. When those features are done and the user agrees, publish the images on request and move B-016 to Done.
5. The C# cleanup, B-007 and B-008, is meant for the sprint after the patch (D-010).

## Waiting on the user

- approval to merge the sprint 02 pull request
