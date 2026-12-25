#!/usr/bin/env python3
"""Make an encrypted backup, copy it off this computer, and remove copies that are no longer needed."""

from __future__ import annotations

import argparse
import datetime as dt
import hashlib
import os
import re
import shutil
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scripts import db_backup

# Only files with exactly these names are ever removed.
NAME = re.compile(r"household-hub-(\d{8}T\d{6}Z)\.(dump\.age|files\.tar\.age|sha256)")


def sha256(path: Path) -> str:
    """Return the SHA-256 checksum of a file."""
    with path.open("rb") as file:
        return hashlib.file_digest(file, "sha256").hexdigest()


def backups(folder: Path) -> dict[str, dict[str, Path]]:
    """Group the files in a folder by the time their backup was made."""
    found: dict[str, dict[str, Path]] = {}
    for path in folder.iterdir():
        if match := NAME.fullmatch(path.name):
            found.setdefault(match[1], {})[match[2]] = path
    return found


def problem(files: dict[str, Path]) -> str | None:
    """Say what is wrong with one backup, or nothing when all of it is there and unchanged."""
    if "sha256" not in files:
        return "its checksum file is missing, so the copy did not finish"
    expected = dict(reversed(line.split("  ", 1)) for line in files["sha256"].read_text(encoding="utf-8").splitlines())
    if len(expected) != 2:
        return "its checksum file is damaged"
    for name, digest in expected.items():
        path = files["sha256"].with_name(name)
        if not path.is_file():
            return f"{name} is missing"
        if sha256(path) != digest:
            return f"{name} is damaged"
    return None


def keep(stamps: list[str], daily: int, weekly: int, monthly: int) -> set[str]:
    """Choose the newest backup of each recent day, week, and month. The newest one of all always stays."""
    newest_first = sorted(stamps, reverse=True)
    kept = set(newest_first[:1])
    for count, period in ((daily, "%Y-%j"), (weekly, "%G-%V"), (monthly, "%Y-%m")):
        periods: dict[str, str] = {}
        for stamp in newest_first:
            periods.setdefault(dt.datetime.strptime(stamp, "%Y%m%dT%H%M%SZ").strftime(period), stamp)
        kept.update(list(periods.values())[:count])
    return kept


def prune(folder: Path, daily: int, weekly: int, monthly: int) -> list[str]:
    """Delete the backups that no longer need to be kept, and return the times they were made."""
    found = backups(folder)
    # A backup that did not finish must not push out a good one.
    complete = [stamp for stamp, files in found.items() if len(files) == 3]
    kept = keep(complete, daily, weekly, monthly)
    removed = sorted(set(complete) - kept)
    for stamp in removed:
        for path in found[stamp].values():
            path.unlink()
    return removed


def copy(source: Path, destination: Path) -> None:
    """Copy under a temporary name first, so an interrupted copy never looks finished."""
    partial = destination.with_name(destination.name + ".partial")
    try:
        with source.open("rb") as reader, partial.open("wb") as writer:
            shutil.copyfileobj(reader, writer, 1024 * 1024)
            writer.flush()
            os.fsync(writer.fileno())
        partial.replace(destination)
    finally:
        partial.unlink(missing_ok=True)


def run(recipient: str, folder: Path, daily: int, weekly: int, monthly: int, same_disk: bool, local: Path) -> None:
    """Make a backup, copy it to another place, check the copy, and remove old backups.

    Args:
        recipient: The age public key that can open the backup.
        folder: Where the copy goes. It must already exist.
        daily: How many daily backups to keep.
        weekly: How many weekly backups to keep.
        monthly: How many monthly backups to keep.
        same_disk: Allow a folder on this computer's own disk.
        local: Where this computer's own copy goes.

    Raises:
        SystemExit: If the folder is not usable or the copy is not good.
    """
    # Creating the folder here would hide a drive that is not connected.
    if not folder.is_dir():
        raise SystemExit(
            f"The backup folder is not available: {folder}. Connect the drive or network folder, "
            "and create the folder once by hand."
        )
    local.mkdir(parents=True, exist_ok=True)
    if not same_disk and folder.stat().st_dev == local.stat().st_dev:
        raise SystemExit(
            f"{folder} is on the same disk as this computer's own copy, so one failure could lose both. "
            "Choose another drive or a network folder. "
            "If the folder is synchronized to another place, add --synced-folder."
        )
    stamp = dt.datetime.now(dt.UTC).strftime("%Y%m%dT%H%M%SZ")
    archive = local / f"household-hub-{stamp}.dump.age"
    db_backup.backup(recipient, archive)
    archives = [archive, db_backup.files_archive(archive)]
    checksums = local / f"household-hub-{stamp}.sha256"
    checksums.write_text("".join(f"{sha256(path)}  {path.name}\n" for path in archives), encoding="utf-8", newline="\n")
    # The checksum file goes last. Its presence marks a finished copy.
    for path in [*archives, checksums]:
        copy(path, folder / path.name)
    if failure := problem(backups(folder)[stamp]):
        raise SystemExit(f"The copy in {folder} is not good: {failure}. The backup in {local} is still there.")
    print(f"Copied and checked: {folder / archive.name}")
    for place in (folder, local):
        if removed := prune(place, daily, weekly, monthly):
            print(f"Removed {len(removed)} older backup(s) from {place}")


def verify(folder: Path, max_age_days: int) -> None:
    """Check every backup in a folder.

    Args:
        folder: The folder to check.
        max_age_days: How old the newest good backup may be.

    Raises:
        SystemExit: If a backup is damaged or there is no recent one.
    """
    if not folder.is_dir():
        raise SystemExit(f"The backup folder is not available: {folder}")
    found = backups(folder)
    failures = {stamp: failure for stamp, files in sorted(found.items()) if (failure := problem(files))}
    for stamp, failure in failures.items():
        print(f"BAD   {stamp}: {failure}")
    good = sorted(set(found) - set(failures))
    print(f"{len(good)} good backup(s) in {folder}" + (f", newest {good[-1]}" if good else ""))
    if not good or dt.datetime.now(dt.UTC) - dt.datetime.strptime(
        good[-1] + "+0000", "%Y%m%dT%H%M%SZ%z"
    ) > dt.timedelta(days=max_age_days):
        raise SystemExit(f"There is no good backup from the last {max_age_days} days.")
    if failures:
        raise SystemExit("Some backups are not usable.")


def count(value: str) -> int:
    """Read a number of backups to keep from the command line."""
    number = int(value)
    if number < 0:
        raise argparse.ArgumentTypeError("use 0 or more")
    return number


def main() -> int:
    """Run the command named on the command line, and return the exit code."""
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    make = commands.add_parser("run", help="back up, copy, check the copy, and remove old backups")
    make.add_argument("--recipient", required=True, help="age public recipient (age1...)")
    make.add_argument(
        "--to", type=Path, required=True, help="folder on another drive, a network folder, or a synchronized folder"
    )
    make.add_argument("--keep-daily", type=count, default=14)
    make.add_argument("--keep-weekly", type=count, default=8)
    make.add_argument("--keep-monthly", type=count, default=12)
    make.add_argument(
        "--synced-folder",
        action="store_true",
        help="the folder is on this disk, but another program copies it elsewhere",
    )
    look = commands.add_parser("verify", help="check every backup in a folder against its checksums")
    look.add_argument("folder", type=Path)
    look.add_argument(
        "--max-age-days", type=int, default=3, help="fail when the newest good backup is older than this (default: 3)"
    )
    args = parser.parse_args()
    try:
        if args.command == "run":
            run(
                args.recipient,
                args.to,
                args.keep_daily,
                args.keep_weekly,
                args.keep_monthly,
                args.synced_folder,
                db_backup.DEFAULT_BACKUP_DIR,
            )
        else:
            verify(args.folder, args.max_age_days)
    except OSError as exc:
        print(f"Backup error: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
