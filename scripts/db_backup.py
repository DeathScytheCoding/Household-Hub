#!/usr/bin/env python3
"""Create encrypted PostgreSQL backups and restore them from age archives."""

from __future__ import annotations

import argparse
import datetime as dt
from pathlib import Path
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_BACKUP_DIR = ROOT / "backups"
COMPOSE = ["docker", "compose", "-f", str(ROOT / "compose.yaml")]
DATABASE = "householdhub"


def require_command(name: str) -> None:
    if shutil.which(name) is None:
        raise SystemExit(f"Required command not found on PATH: {name}")


def backup(recipient: str, output: Path) -> None:
    require_command("docker")
    require_command("age")
    output.parent.mkdir(parents=True, exist_ok=True)
    if output.exists():
        raise SystemExit(f"Refusing to overwrite existing backup: {output}")

    encrypt = subprocess.Popen(
        ["age", "-r", recipient, "-o", str(output)], stdin=subprocess.PIPE
    )
    try:
        dump = subprocess.run(
            COMPOSE
            + ["exec", "-T", "db", "pg_dump", "-Fc", "-U", "householdhub", "-d", DATABASE],
            stdout=encrypt.stdin,
            check=False,
        )
        encrypt.stdin.close()
        encryption_status = encrypt.wait()
        if dump.returncode or encryption_status:
            output.unlink(missing_ok=True)
            raise SystemExit(
                f"Backup failed (pg_dump exit {dump.returncode}, age exit {encryption_status})."
            )
    except BaseException:
        if encrypt.poll() is None:
            encrypt.kill()
            encrypt.wait()
        output.unlink(missing_ok=True)
        raise
    print(f"Encrypted backup written: {output}")


def restore(archive: Path, identity: Path, confirm: bool) -> None:
    require_command("docker")
    require_command("age")
    if not archive.is_file():
        raise SystemExit(f"Backup archive does not exist: {archive}")
    if not identity.is_file():
        raise SystemExit(f"Age identity file does not exist: {identity}")
    if not confirm:
        raise SystemExit("Restore replaces database contents; rerun with --confirm after stopping the app.")

    decrypt = subprocess.Popen(
        ["age", "-d", "-i", str(identity), str(archive)], stdout=subprocess.PIPE
    )
    try:
        restore_process = subprocess.Popen(
            COMPOSE
            + [
                "exec", "-T", "db", "pg_restore", "--clean", "--if-exists",
                "--no-owner", "--no-privileges", "-U", "householdhub", "-d", DATABASE,
            ],
            stdin=decrypt.stdout,
        )
        decrypt.stdout.close()
        restore_status = restore_process.wait()
        decrypt_status = decrypt.wait()
        if restore_status or decrypt_status:
            raise SystemExit(
                f"Restore failed (pg_restore exit {restore_status}, age exit {decrypt_status})."
            )
    except BaseException:
        if decrypt.poll() is None:
            decrypt.kill()
            decrypt.wait()
        raise
    print("Database restore completed.")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    subparsers = parser.add_subparsers(dest="operation", required=True)
    make = subparsers.add_parser("backup", help="stream an encrypted custom-format backup")
    make.add_argument("--recipient", required=True, help="age public recipient (age1...)")
    make.add_argument(
        "--output", type=Path,
        help="output archive path (default: timestamped file under backups/)",
    )
    recover = subparsers.add_parser("restore", help="restore an encrypted archive")
    recover.add_argument("archive", type=Path)
    recover.add_argument("--identity", type=Path, required=True, help="age private identity file")
    recover.add_argument("--confirm", action="store_true", help="confirm replacing database contents")
    args = parser.parse_args()

    try:
        if args.operation == "backup":
            timestamp = dt.datetime.now(dt.timezone.utc).strftime("%Y%m%dT%H%M%SZ")
            backup(args.recipient, args.output or DEFAULT_BACKUP_DIR / f"household-hub-{timestamp}.dump.age")
        else:
            restore(args.archive, args.identity, args.confirm)
    except (OSError, subprocess.SubprocessError) as exc:
        print(f"Backup/restore error: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
