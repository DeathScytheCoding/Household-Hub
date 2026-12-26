#!/usr/bin/env python3
"""Build and publish the app and database images for a push to development or main.

Reads TARGET_BRANCH, SOURCE_SHA, BEFORE_SHA, CI_RUN_ID, GITHUB_REPOSITORY and GH_TOKEN from the environment.
The rules are in docs/docker/WORKFLOW.md, with the project's exceptions in AGENTS.md.
"""

from __future__ import annotations

import json
import os
import re
import subprocess
import sys
from pathlib import Path

from container_tags import compute_tags, parse_version

ROOT = Path(__file__).resolve().parent.parent
PROJECT_FILE = "HouseholdHub/HouseholdHub.csproj"
CHANNEL = "nightly"
# The database image is pushed first, so that a new app never meets an old database image.
IMAGES = (
    ("ghcr.io/deathscythecoding/household-hub-database", "Dockerfile.postgres"),
    ("ghcr.io/deathscythecoding/household-hub", "Dockerfile"),
)
IMAGE_SOURCES = ("HouseholdHub/", "Dockerfile", "scripts/container/", "scripts/migrations/", "scripts/postgres-init/")
MISSING_TAG = ("manifest unknown", "no such manifest")
REVISION_LABEL = "org.opencontainers.image.revision"


def run(*command: str) -> str:
    """Run a command from the repository's folder and return what it printed."""
    return subprocess.run(command, cwd=ROOT, check=True, capture_output=True, text=True).stdout.strip()


def version_in(project: str, ref: str) -> str:
    """Return the version in the text of the project file."""
    match = re.search(r"<Version>([^<]+)</Version>", project)
    if match is None:
        raise SystemExit(f"{ref} has no version in {PROJECT_FILE}.")
    return match.group(1)


def version_at(ref: str) -> str:
    """Return the version in the project file as of a commit in this checkout."""
    return version_in(run("git", "show", f"{ref}:{PROJECT_FILE}"), ref)


def plan(branch: str, candidate: str, stable: str, changed: list[str], run_id: str) -> dict | None:
    """Decide what a push publishes.

    Args:
        branch: The branch that was pushed to.
        candidate: The version of the pushed commit.
        stable: The last stable version.
        changed: The files that differ from the last stable version.
        run_id: The number of the CI run.

    Returns:
        The tags to publish, or None when there is no new version.

    Raises:
        ValueError: The version went down, or development changed the images without a new version.
    """
    if parse_version(candidate) < parse_version(stable):
        raise ValueError(f"version {candidate} is lower than the stable version {stable}")
    if candidate == stable:
        if branch == "development" and any(name.startswith(IMAGE_SOURCES) for name in changed):
            raise ValueError(f"the images changed, so raise the version above {stable}")
        return None
    return compute_tags(candidate, stable, branch, CHANNEL, run_id)


def alias_is_stale(branch: str, source: str, tip: str, candidate: str, tip_version: str) -> bool:
    """Return whether a newer push will move the alias itself, so that this run must leave it alone.

    A newer push to main with the same version publishes nothing, so this run still has to move latest.
    """
    if tip == source:
        return False
    return branch != "main" or tip_version != candidate


def published_revision(reference: str) -> str | None:
    """Return the source commit of a published image, or None when the tag does not exist."""
    looked_up = subprocess.run(["docker", "manifest", "inspect", reference], capture_output=True, text=True)
    if looked_up.returncode:
        if any(text in looked_up.stderr.lower() for text in MISSING_TAG):
            return None
        raise SystemExit(f"Could not look up {reference}: {looked_up.stderr.strip()}")
    run("docker", "pull", "--quiet", reference)
    return run("docker", "image", "inspect", "--format", f'{{{{index .Config.Labels "{REVISION_LABEL}"}}}}', reference)


def digest(repository: str, reference: str) -> str:
    """Return the registry digest of a local image that was pushed or pulled."""
    digests = json.loads(run("docker", "image", "inspect", "--format", "{{json .RepoDigests}}", reference))
    for entry in digests:
        name, _, value = entry.partition("@")
        if name == repository:
            return value
    raise SystemExit(f"{reference} has no digest in {repository}.")


def publish_version(repository: str, dockerfile: str, tag: str, source: str) -> str:
    """Push the version tag, or reuse it when it already holds this commit, and return its digest."""
    reference = f"{repository}:{tag}"
    revision = published_revision(reference)
    if revision is None:
        # No build records: with them the registry makes a package that this workflow may not write to.
        run(
            "docker",
            "build",
            "--provenance=false",
            "--sbom=false",
            "--build-arg",
            f"SOURCE_REVISION={source}",
            "--tag",
            reference,
            "--file",
            dockerfile,
            ".",
        )
        run("docker", "push", reference)
    elif revision != source:
        raise SystemExit(f"{reference} already holds commit {revision}. A version tag is never overwritten.")
    return digest(repository, reference)


def move_alias(repository: str, tag: str, alias: str, expected: str) -> None:
    """Point a moving tag at the published version, and check that the registry agrees."""
    reference = f"{repository}:{alias}"
    run("docker", "tag", f"{repository}:{tag}", reference)
    run("docker", "push", reference)
    run("docker", "pull", "--quiet", reference)
    if digest(repository, reference) != expected:
        raise SystemExit(f"{reference} does not match {repository}:{tag}.")


def report(line: str) -> None:
    """Print a line and add it to the run's summary."""
    print(line, flush=True)
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as file:
            file.write(f"{line}\n")


def main() -> int:
    """Publish what this push calls for."""
    branch = os.environ["TARGET_BRANCH"]
    source = os.environ["SOURCE_SHA"]
    # main compares with its own previous commit, and development with main.
    base = os.environ["BEFORE_SHA"] if branch == "main" else "origin/main"
    candidate = version_at(source)
    changed = run("git", "diff", "--name-only", base, source).splitlines()
    try:
        tags = plan(branch, candidate, version_at(base), changed, os.environ["CI_RUN_ID"])
    except ValueError as error:
        print(f"::error::{error}")
        return 1
    if tags is None:
        if any(name.startswith(IMAGE_SOURCES) for name in changed):
            print("::warning::The images changed but the version did not, so nothing is published.")
        report(f"Version {candidate} is not new. Nothing was published.")
        return 0

    version_tag, alias = tags["version_tag"], tags["alias"]
    published = []
    for repository, dockerfile in IMAGES:
        value = publish_version(repository, dockerfile, version_tag, source)
        published.append((repository, value))
        report(f"{repository}:{version_tag} {value} from {source}")

    # A newer push may have arrived. Its run moves the alias, so this one must not move it back.
    tip = run("gh", "api", f"repos/{os.environ['GITHUB_REPOSITORY']}/git/ref/heads/{branch}", "--jq", ".object.sha")
    tip_version = candidate
    if tip != source:
        # The newer commit is not in this checkout, and the checkout keeps no credentials to fetch it with.
        path = f"repos/{os.environ['GITHUB_REPOSITORY']}/contents/{PROJECT_FILE}?ref={tip}"
        tip_version = version_in(run("gh", "api", path, "-H", "Accept: application/vnd.github.raw"), tip)
    if alias_is_stale(branch, source, tip, candidate, tip_version):
        report(f"{branch} has moved on, so {alias} was left alone.")
        return 0
    for repository, value in published:
        move_alias(repository, version_tag, alias, value)
        report(f"{repository}:{alias} now points at {version_tag}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
