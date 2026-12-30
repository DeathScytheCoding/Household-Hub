#!/usr/bin/env python3
"""Decide whether a CI run needs the full checks, or whether the same content has already passed them.

Two commits have the same content when they differ only in documents (Markdown files and docs/). A run is light when
a commit with the same content as this one passed the full checks in the last seven days. Anything unexpected,
including a failed lookup, gives the full checks.

Reads EVENT_NAME, TARGET_SHA, GITHUB_REPOSITORY, GITHUB_RUN_ID and GH_TOKEN from the environment, and writes
"mode=full" or "mode=light" to GITHUB_OUTPUT.
"""

from __future__ import annotations

import json
import os
import subprocess
import sys
from collections.abc import Callable
from datetime import UTC, datetime, timedelta
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WORKFLOW = "security.yml"
FULL_JOB = "checks"
# Only these events can be light. The monthly run and a run started by hand always check everything.
LIGHT_EVENTS = ("push", "pull_request")
# No build or image reads these, so a change to them alone does not need the checks to run again.
DOCUMENTS = (":(exclude,glob)**/*.md", ":(exclude,glob)docs/**")
MAX_AGE = timedelta(days=7)
MAX_COMMITS = 50


def same_content(first: str, second: str, root: Path = ROOT) -> bool:
    """Return whether two commits differ in nothing but documents.

    Args:
        first: A commit.
        second: Another commit.
        root: The repository's folder.

    Raises:
        subprocess.CalledProcessError: Git could not compare the commits.
    """
    compared = subprocess.run(
        ["git", "diff", "--quiet", "--no-renames", first, second, "--", ".", *DOCUMENTS], cwd=root
    )
    if compared.returncode not in (0, 1):
        raise subprocess.CalledProcessError(compared.returncode, compared.args)
    return compared.returncode == 0


def history(target: str, root: Path = ROOT) -> list[str]:
    """Return the commit and its latest ancestors, newest first."""
    listed = subprocess.run(
        ["git", "rev-list", f"--max-count={MAX_COMMITS}", target], cwd=root, check=True, capture_output=True, text=True
    )
    return listed.stdout.split()


def api(path: str) -> dict:
    """Return what the GitHub API answers for a path."""
    answered = subprocess.run(["gh", "api", path], check=True, capture_output=True, text=True)
    return json.loads(answered.stdout)


def passed_run(
    repository: str, commit: str, current_run: str, now: datetime, ask: Callable[[str], dict] = api
) -> str | None:
    """Return the address of a recent run that passed the full checks on a commit, or None.

    Args:
        repository: The repository as owner/name.
        commit: The commit that the run checked.
        current_run: The number of this run, which never counts.
        now: The present time.
        ask: Looks up a path in the GitHub API.
    """
    path = f"repos/{repository}/actions/workflows/{WORKFLOW}/runs?head_sha={commit}&status=success&per_page=20"
    for run in ask(path)["workflow_runs"]:
        # A run for a fork could have used a changed copy of the workflow.
        if str(run["id"]) == current_run or (run["head_repository"] or {}).get("full_name") != repository:
            continue
        if now - datetime.fromisoformat(run["created_at"]) > MAX_AGE:
            continue
        jobs = ask(f"repos/{repository}/actions/runs/{run['id']}/jobs?per_page=50")["jobs"]
        # A light run skips this job, so it never counts as proof for a later one.
        if any(job["name"] == FULL_JOB and job["conclusion"] == "success" for job in jobs):
            return run["html_url"]
    return None


def earlier_check(
    target: str,
    repository: str,
    current_run: str,
    now: datetime,
    ask: Callable[[str], dict] = api,
    root: Path = ROOT,
) -> tuple[str, str] | None:
    """Return a commit with the same content as the target that passed the full checks, and the run's address."""
    for commit in history(target, root):
        if same_content(commit, target, root):
            address = passed_run(repository, commit, current_run, now, ask)
            if address:
                return commit, address
    return None


def report(line: str) -> None:
    """Print a line and add it to the run's summary."""
    print(line, flush=True)
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as file:
            file.write(f"{line}\n")


def main() -> int:
    """Write the mode of this run."""
    mode = "full"
    try:
        found = None
        if os.environ["EVENT_NAME"] in LIGHT_EVENTS:
            found = earlier_check(
                os.environ["TARGET_SHA"],
                os.environ["GITHUB_REPOSITORY"],
                os.environ["GITHUB_RUN_ID"],
                datetime.now(UTC),
            )
        if found:
            mode = "light"
            report(f"Only the secret scan runs. The content passed the full checks at {found[0]}: {found[1]}")
        else:
            report("The full checks run.")
    except (OSError, KeyError, TypeError, ValueError, subprocess.CalledProcessError) as error:
        print(f"::warning::Could not look for an earlier check, so the full checks run: {error}")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as file:
        file.write(f"mode={mode}\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
