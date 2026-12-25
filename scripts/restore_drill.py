#!/usr/bin/env python3
"""Restore a backup into a separate, temporary copy of Household Hub, check it, and delete the copy.

The real installation is not touched. The copy has no way out to the network, so it cannot send reminders.
It can run on the same computer or a different one.
"""

from __future__ import annotations

import argparse
import datetime as dt
import os
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scripts import db_backup

PROJECT = "household-hub-drill"
# Every Docker name the drill uses comes from these, so it cannot reach the real project's containers or volumes.
SETTINGS = {
    "COMPOSE_PROJECT_NAME": PROJECT,
    "PROXY_NETWORK": f"{PROJECT}-proxy",
    "PROXY_NETWORK_EXTERNAL": "false",
    # The app needs a trusted proxy to start. This address is reserved for documentation, so nothing can use it.
    "REQUIRE_TRUSTED_PROXY": "true",
    "TRUSTED_PROXY_IPS": "192.0.2.1",
    "TRUSTED_PROXY_CIDRS": "",
    "ALLOW_INSECURE_HTTP": "false",
}
COUNTS = {
    "accounts": "users",
    "task lists": "task_lists",
    "tasks": "tasks",
    "pages": "knowledge_pages",
    "page files": "page_files",
    "calendar events": "calendar_events",
    "routines": "routines",
    "activity entries": "audit_events",
}


def compose(*command: str, capture: bool = False) -> str:
    """Run Docker Compose for the temporary copy, and return its output when asked to capture it."""
    result = subprocess.run([*db_backup.COMPOSE, *command], check=True, capture_output=capture, text=True)
    return result.stdout.strip() if capture else ""


def query(sql: str, role: str = "householdhub_app") -> str:
    """Run SQL in the temporary database and return the result as text."""
    return compose(
        "exec",
        "-T",
        "db",
        "psql",
        "-U",
        role,
        "-d",
        db_backup.DATABASE,
        "-v",
        "ON_ERROR_STOP=1",
        "-Atc",
        sql,
        capture=True,
    )


def drill(archive: Path, identity: Path) -> list[str]:
    """Restore a backup into a temporary copy, check it, and remove the copy.

    Args:
        archive: The database archive, with the page files archive beside it.
        identity: The age private key file.

    Returns:
        What is wrong with the restored data, or an empty list.
    """
    os.environ.update(SETTINGS)
    db_backup.COMPOSE += ["-f", str(db_backup.ROOT / "compose.drill.yaml")]
    existing = subprocess.run(
        ["docker", "ps", "-aq", "--filter", f"label=com.docker.compose.project={PROJECT}"],
        check=True,
        capture_output=True,
        text=True,
    ).stdout.split()
    if existing:
        raise SystemExit(f"An earlier drill is still here. Remove it with: docker compose -p {PROJECT} down -v")
    # Reuse the installed app image when there is one. Otherwise Compose builds it from this checkout.
    if (
        subprocess.run(["docker", "image", "inspect", "household-hub-app"], capture_output=True, check=False).returncode
        == 0
    ):
        subprocess.run(["docker", "tag", "household-hub-app", f"{PROJECT}-app"], check=True)
    problems = []
    try:
        compose("up", "-d", "--wait", "--wait-timeout", "180", "db")
        db_backup.restore(archive, identity, confirm=True)
        compose("up", "-d", "--wait", "--wait-timeout", "180", "app")

        print("\nRestored, as the app's own database account sees it:")
        for label, table in COUNTS.items():
            print(f"  {label}: {query(f'SELECT count(*) FROM householdhub.{table}')}")
        print(f"  newest activity: {query('SELECT max(occurred_at) FROM householdhub.audit_events') or 'none'}")

        if query("SELECT count(*) FROM householdhub.users WHERE role='administrator' AND removed_at IS NULL") == "0":
            problems.append("there is no administrator account")
        if query("SELECT has_schema_privilege('householdhub_app','householdhub','CREATE')") != "f":
            problems.append("the app's database account has more rights than it should")
        # Every file named in the database must be there with the size recorded for it.
        wanted = dict(
            row.split("|")
            for row in query("SELECT replace(id::text,'-',''),size FROM householdhub.page_files").splitlines()
        )
        listing = compose(
            "exec",
            "-T",
            "app",
            "sh",
            "-c",
            f"find {db_backup.PAGE_FILES} -maxdepth 1 -type f -exec stat -c '%n %s' {{}} +",
            capture=True,
        )
        stored = dict(line.rsplit("/", 1)[1].split(" ") for line in listing.splitlines())
        bad = [name for name, size in wanted.items() if stored.get(name) != size]
        if bad:
            problems.append(f"{len(bad)} of {len(wanted)} page files are missing or the wrong size")
        else:
            print(f"  page file contents: all {len(wanted)} present")
        compose("exec", "-T", "app", "dotnet", "HouseholdHub.dll", "--healthcheck")
        print("  app: started and connected to the restored database")
    finally:
        # Only this project's containers, volumes, and image name go. Its name is fixed above.
        subprocess.run([*db_backup.COMPOSE, "down", "-v", "--rmi", "local"], check=False, capture_output=True)
    return problems


def main() -> int:
    """Run the drill and return the exit code."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("archive", type=Path, help="the .dump.age file, with its .files.tar.age file beside it")
    parser.add_argument("--identity", type=Path, required=True, help="age private identity file")
    args = parser.parse_args()
    started = dt.datetime.now()
    try:
        problems = drill(args.archive.resolve(), args.identity.resolve())
    except (OSError, subprocess.SubprocessError) as exc:
        print(f"FAIL: the drill did not finish: {exc}", file=sys.stderr)
        return 1
    seconds = round((dt.datetime.now() - started).total_seconds())
    if problems:
        print("\nFAIL: " + "; ".join(problems))
        return 1
    print(f"\nPASS: {args.archive.name} restored and checked in {seconds} seconds. The temporary copy was removed.")
    print("Compare the counts and newest activity above with the real app.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
