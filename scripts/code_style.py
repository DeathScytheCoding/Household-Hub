#!/usr/bin/env python3
"""Format the C#, Python, shell and PowerShell code, or check that it is formatted and has no lint findings.

Needs the .NET SDK, PowerShell 7 with PSScriptAnalyzer 1.24.0, and the tools in requirements-dev.txt.
"""

from __future__ import annotations

import argparse
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PROJECTS = (
    "HouseholdHub/HouseholdHub.csproj",
    "tests/HouseholdHub.AuthorizationChecks.csproj",
    "tests/recurrence-checks/HouseholdHub.RecurrenceChecks.csproj",
    "tests/reminder-checks/ReminderChecks.csproj",
)
POWERSHELL = ["pwsh", "-NoProfile", "-File", "scripts/Format-PowerShell.ps1"]


def shell_files() -> list[str]:
    """Return the tracked shell scripts, including the git hooks."""
    listed = subprocess.run(
        ["git", "ls-files", "*.sh", ".githooks/*"], cwd=ROOT, check=True, capture_output=True, text=True
    )
    return listed.stdout.split()


def commands(check: bool) -> list[list[str]]:
    """Return the commands to run.

    Args:
        check: Return the commands that only report problems, instead of the ones that change files.

    Returns:
        One argument list for each command.
    """
    shell = shell_files()
    if check:
        return [
            ["ruff", "format", "--check", "."],
            ["ruff", "check", "."],
            ["shfmt", "-i", "4", "-ci", "-d", *shell],
            ["shellcheck", *shell],
            [*POWERSHELL, "-Check"],
            *(["dotnet", "format", project, "--verify-no-changes"] for project in PROJECTS),
        ]
    return [
        ["ruff", "check", "--fix", "--exit-zero", "--quiet", "."],
        ["ruff", "format", "."],
        ["shfmt", "-i", "4", "-ci", "-w", *shell],
        POWERSHELL,
        *(["dotnet", "format", project] for project in PROJECTS),
        # Braces added by the first pass can need moving to their own lines.
        *(["dotnet", "format", "whitespace", project] for project in PROJECTS),
    ]


def main() -> int:
    """Run every command, even after a failure, and return 1 if any of them failed."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("action", choices=("format", "check"))
    failed = []
    for command in commands(parser.parse_args().action == "check"):
        label = " ".join(command[:3])
        print(f"== {label}", flush=True)
        try:
            if subprocess.run(command, cwd=ROOT, check=False).returncode:
                failed.append(label)
        except FileNotFoundError:
            print(f"{command[0]} is not installed.", file=sys.stderr)
            failed.append(label)
    print(f"Failed: {', '.join(failed)}" if failed else "Code style: no problems.")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
