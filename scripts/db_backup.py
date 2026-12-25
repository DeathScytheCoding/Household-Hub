#!/usr/bin/env python3
"""Create encrypted backups of the database and page files, and restore them from age archives."""

from __future__ import annotations

import argparse
import contextlib
import datetime as dt
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_BACKUP_DIR = ROOT / "backups"
COMPOSE = ["docker", "compose", "-f", str(ROOT / "compose.yaml")]
DATABASE = "householdhub"
PAGE_FILES = "/data/page-files"
STAGED = f"{PAGE_FILES}/.restore"
# PageFileStore skips deleting file contents while this lock is held.
CLEANUP_LOCK = 728104238


def files_archive(archive: Path) -> Path:
    """Return where the page files archive belonging to a database archive is kept."""
    name = archive.name
    for suffix in (".dump.age", ".age"):
        if name.endswith(suffix):
            name = name[: -len(suffix)]
            break
    return archive.with_name(f"{name}.files.tar.age")


def app_command(*command: str) -> list[str]:
    """Return the command that runs something in a one-off app container."""
    # A one-off container reaches the page files volume whether or not the app is running.
    return COMPOSE + ["run", "--rm", "--no-deps", "-T", "--entrypoint", command[0], "app", *command[1:]]


def require_command(name: str) -> None:
    """Stop with a message when a program is not installed."""
    if shutil.which(name) is None:
        raise SystemExit(f"Required command not found on PATH: {name}")


@contextlib.contextmanager
def hold_page_file_cleanup():
    """Keep removed files on disk until both archives are written."""
    session = subprocess.Popen(
        COMPOSE + ["exec", "-T", "db", "psql", "-qAt", "-v", "ON_ERROR_STOP=1", "-U", "householdhub", "-d", DATABASE],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        text=True,
    )
    try:
        session.stdin.write(f"SELECT pg_advisory_lock({CLEANUP_LOCK});\n\\echo held\n")
        session.stdin.flush()
        if not any(line.strip() == "held" for line in iter(session.stdout.readline, "")):
            raise SystemExit("Backup failed (could not pause page file cleanup).")
        yield
        if session.poll() is not None:
            raise SystemExit("Backup failed (the pause on page file cleanup ended early).")
    finally:
        # Ending the session releases the lock.
        with contextlib.suppress(OSError):
            session.stdin.close()
        session.wait()
        session.stdout.close()


def encrypt_output(command: list[str], recipient: str, output: Path, accepted: tuple[int, ...] = (0,)) -> None:
    """Stream a command's output into an encrypted file, removing the file if anything fails."""
    encrypt = subprocess.Popen(["age", "-r", recipient, "-o", str(output)], stdin=subprocess.PIPE)
    try:
        source = subprocess.run(command, stdout=encrypt.stdin, check=False)
        encrypt.stdin.close()
        encryption_status = encrypt.wait()
        if source.returncode not in accepted or encryption_status:
            raise SystemExit(f"Backup failed (source exit {source.returncode}, age exit {encryption_status}).")
    except BaseException:
        if encrypt.poll() is None:
            encrypt.kill()
            encrypt.wait()
        output.unlink(missing_ok=True)
        raise


def decrypt_input(archive: Path, identity: Path, command: list[str]) -> None:
    """Stream a decrypted archive into a command."""
    decrypt = subprocess.Popen(["age", "-d", "-i", str(identity), str(archive)], stdout=subprocess.PIPE)
    try:
        target = subprocess.Popen(command, stdin=decrypt.stdout)
        decrypt.stdout.close()
        target_status = target.wait()
        decrypt_status = decrypt.wait()
        if target_status or decrypt_status:
            raise SystemExit(f"Restore failed (restore exit {target_status}, age exit {decrypt_status}).")
    except BaseException:
        if decrypt.poll() is None:
            decrypt.kill()
            decrypt.wait()
        raise


def backup(recipient: str, output: Path) -> None:
    """Write encrypted archives of the database and the page files.

    Args:
        recipient: The age public key that can open the archives.
        output: Where the database archive goes. The page files archive is written beside it.

    Raises:
        SystemExit: If a file already exists or any step fails. Nothing half-written is kept.
    """
    require_command("docker")
    require_command("age")
    output.parent.mkdir(parents=True, exist_ok=True)
    files_output = files_archive(output)
    for path in (output, files_output):
        if path.exists():
            raise SystemExit(f"Refusing to overwrite existing backup: {path}")

    try:
        with hold_page_file_cleanup():
            encrypt_output(
                COMPOSE + ["exec", "-T", "db", "pg_dump", "-Fc", "-U", "householdhub", "-d", DATABASE],
                recipient,
                output,
            )
            # Files are copied after the database, so an upload in between is only an unused extra.
            # tar exits with status 1 when such an upload changes the folder while it is read.
            encrypt_output(
                app_command("tar", "-C", PAGE_FILES, "--exclude=./incoming", "--exclude=./.restore", "-cf", "-", "."),
                recipient,
                files_output,
                accepted=(0, 1),
            )
    except BaseException:
        output.unlink(missing_ok=True)
        files_output.unlink(missing_ok=True)
        raise
    print(f"Encrypted backup written: {output} and {files_output}")


def restore(archive: Path, identity: Path, confirm: bool, database_only: bool = False) -> None:
    """Replace the database, and usually the page files, with the contents of a backup.

    Args:
        archive: The database archive, with the page files archive beside it.
        identity: The age private key file.
        confirm: Must be true, because current data is replaced.
        database_only: Leave the current page files unchanged.

    Raises:
        SystemExit: If a file is missing, the restore was not confirmed, or any step fails.
    """
    require_command("docker")
    require_command("age")
    if not archive.is_file():
        raise SystemExit(f"Backup archive does not exist: {archive}")
    files = files_archive(archive)
    if not database_only and not files.is_file():
        raise SystemExit(
            f"Page files archive does not exist: {files}. Keep both archives together, or rerun with "
            "--database-only to leave the current page files unchanged."
        )
    if not identity.is_file():
        raise SystemExit(f"Age identity file does not exist: {identity}")
    if not confirm:
        raise SystemExit(
            "Restore replaces database contents and page files; rerun with --confirm after stopping the app."
        )

    if not database_only:
        # Unpack beside the current files first, so a damaged archive changes nothing.
        decrypt_input(
            files, identity, app_command("sh", "-c", f"rm -rf {STAGED} && mkdir {STAGED} && tar -C {STAGED} -xf -")
        )
    decrypt_input(
        archive,
        identity,
        COMPOSE
        + [
            "exec",
            "-T",
            "db",
            "pg_restore",
            "--clean",
            "--if-exists",
            "--no-owner",
            "-U",
            "householdhub",
            "-d",
            DATABASE,
        ],
    )
    if database_only:
        print("Database restore completed. Page files were not changed.")
        return
    swap = subprocess.run(
        app_command(
            "sh",
            "-c",
            f"find {PAGE_FILES} -mindepth 1 -maxdepth 1 ! -name .restore -exec rm -rf {{}} + "
            f"&& find {STAGED} -mindepth 1 -maxdepth 1 -exec mv -t {PAGE_FILES} {{}} + && rmdir {STAGED}",
        ),
        check=False,
    )
    if swap.returncode:
        raise SystemExit(
            f"The database was restored, but replacing the page files failed (exit {swap.returncode}). "
            "Run the restore again."
        )
    print("Database and page files restore completed.")


def main() -> int:
    """Run the backup or restore named on the command line, and return the exit code."""
    parser = argparse.ArgumentParser(description=__doc__)
    subparsers = parser.add_subparsers(dest="operation", required=True)
    make = subparsers.add_parser("backup", help="write encrypted database and page files archives")
    make.add_argument("--recipient", required=True, help="age public recipient (age1...)")
    make.add_argument(
        "--output",
        type=Path,
        help="database archive path; the page files archive is written beside it "
        "(default: timestamped files under backups/)",
    )
    recover = subparsers.add_parser("restore", help="restore a database archive and the page files archive beside it")
    recover.add_argument("archive", type=Path)
    recover.add_argument("--identity", type=Path, required=True, help="age private identity file")
    recover.add_argument("--confirm", action="store_true", help="confirm replacing database contents and page files")
    recover.add_argument(
        "--database-only",
        action="store_true",
        help="restore only the database, for a backup that has no page files archive",
    )
    args = parser.parse_args()

    try:
        if args.operation == "backup":
            timestamp = dt.datetime.now(dt.UTC).strftime("%Y%m%dT%H%M%SZ")
            backup(args.recipient, args.output or DEFAULT_BACKUP_DIR / f"household-hub-{timestamp}.dump.age")
        else:
            restore(args.archive, args.identity, args.confirm, args.database_only)
    except (OSError, subprocess.SubprocessError) as exc:
        print(f"Backup/restore error: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
