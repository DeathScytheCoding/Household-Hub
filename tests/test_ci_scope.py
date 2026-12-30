import os
import subprocess
import sys
import tempfile
import unittest
from datetime import UTC, datetime
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "scripts"))

import ci_scope

REPOSITORY = "owner/app"
NOW = datetime(2027, 1, 10, tzinfo=UTC)


class Repository:
    """A throwaway Git repository."""

    def __init__(self, folder: str):
        self.root = Path(folder)
        self.git("init", "--quiet", "--initial-branch=main")

    def git(self, *command: str) -> str:
        identity = ["-c", "user.name=t", "-c", "user.email=t@example.test", "-c", "core.hooksPath=/dev/null"]
        done = subprocess.run(["git", *identity, *command], cwd=self.root, check=True, capture_output=True, text=True)
        return done.stdout.strip()

    def commit(self, name: str, text: str) -> str:
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")
        self.git("add", "--all")
        self.git("commit", "--quiet", "--message", name)
        return self.git("rev-parse", "HEAD")


def github(runs: dict[str, dict]):
    """Answer like the GitHub API, from one run per commit."""

    def ask(path: str) -> dict:
        if "head_sha=" in path:
            commit = path.split("head_sha=")[1].split("&")[0]
            run = runs.get(commit)
            if run is None:
                return {"workflow_runs": []}
            return {
                "workflow_runs": [
                    {
                        "id": run.get("id", 7),
                        "created_at": run.get("created_at", "2027-01-09T00:00:00Z"),
                        "head_repository": {"full_name": run.get("repository", REPOSITORY)},
                        "html_url": f"https://example.test/{commit}",
                    }
                ]
            }
        run_id = int(path.split("/runs/")[1].split("/")[0])
        conclusion = next(run.get("checks", "success") for run in runs.values() if run.get("id", 7) == run_id)
        return {"jobs": [{"name": "checks", "conclusion": conclusion}]}

    return ask


class ScopeTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.repository = Repository(folder.name)
        self.base = self.repository.commit("app.cs", "one")

    def find(self, target: str, runs: dict[str, dict]) -> str | None:
        found = ci_scope.earlier_check(target, REPOSITORY, "99", NOW, github(runs), self.repository.root)
        return found[0] if found else None

    def test_documents_only_change_uses_the_earlier_check(self):
        self.repository.commit("README.md", "words")
        target = self.repository.commit("docs/jira/CONFIG.yml", "more")
        self.assertEqual(self.find(target, {self.base: {}}), self.base)

    def test_changed_code_needs_the_full_checks(self):
        target = self.repository.commit("app.cs", "two")
        self.assertIsNone(self.find(target, {self.base: {}}))

    def test_code_moved_into_documents_needs_the_full_checks(self):
        self.repository.git("mv", "app.cs", "app.md")
        self.repository.git("commit", "--quiet", "--message", "moved")
        self.assertIsNone(self.find(self.repository.git("rev-parse", "HEAD"), {self.base: {}}))

    def test_merge_commit_uses_the_check_of_the_merged_commit(self):
        self.repository.git("switch", "--quiet", "--create", "sprint")
        head = self.repository.commit("app.cs", "two")
        self.repository.git("switch", "--quiet", "main")
        self.repository.git("merge", "--quiet", "--no-ff", "--message", "merge", "sprint")
        self.assertEqual(self.find(self.repository.git("rev-parse", "HEAD"), {head: {}}), head)

    def test_merge_that_combines_two_changes_needs_the_full_checks(self):
        self.repository.git("switch", "--quiet", "--create", "sprint")
        head = self.repository.commit("app.cs", "two")
        self.repository.git("switch", "--quiet", "main")
        other = self.repository.commit("other.cs", "three")
        self.repository.git("merge", "--quiet", "--no-ff", "--message", "merge", "sprint")
        merged = self.repository.git("rev-parse", "HEAD")
        self.assertIsNone(self.find(merged, {head: {}, other: {"id": 8}}))

    def test_runs_that_prove_nothing_are_ignored(self):
        for run in (
            {"checks": "skipped"},
            {"created_at": "2027-01-02T00:00:00Z"},
            {"repository": "someone/fork"},
            {"id": 99},
        ):
            with self.subTest(run=run):
                self.assertIsNone(self.find(self.base, {self.base: run}))


class MainTests(unittest.TestCase):
    def mode(self, event: str, target: str) -> str:
        with tempfile.TemporaryDirectory() as folder:
            output = Path(folder) / "output"
            environment = {
                "EVENT_NAME": event,
                "TARGET_SHA": target,
                "GITHUB_REPOSITORY": REPOSITORY,
                "GITHUB_RUN_ID": "99",
                "GITHUB_OUTPUT": str(output),
                "GITHUB_STEP_SUMMARY": "",
            }
            with mock.patch.dict(os.environ, environment), mock.patch("builtins.print"):
                ci_scope.main()
            return output.read_text(encoding="utf-8")

    def test_failed_lookup_gives_the_full_checks(self):
        self.assertEqual(self.mode("push", "no-such-commit"), "mode=full\n")

    def test_scheduled_run_is_never_light(self):
        with mock.patch.object(ci_scope, "earlier_check", return_value=("a", "b")):
            self.assertEqual(self.mode("schedule", "a"), "mode=full\n")


if __name__ == "__main__":
    unittest.main()
