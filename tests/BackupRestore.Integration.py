"""Exercise encrypted backup and restoration against the disposable CI stack."""

import re
import subprocess
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scripts import db_backup


def run(*command: str) -> str:
    return subprocess.run(command, check=True, capture_output=True, text=True).stdout


def app_shell(script: str) -> str:
    return run(*db_backup.app_command("sh", "-c", script))


with tempfile.TemporaryDirectory() as directory:
    temp = Path(directory)
    identity = temp / "identity.txt"
    archive = temp / "roundtrip.dump.age"
    key_output = subprocess.run(["age-keygen", "-o", str(identity)], check=True, capture_output=True, text=True)
    public_key = re.search(r"age1[0-9a-z]+", key_output.stderr).group(0)

    run(
        "docker",
        "compose",
        "-f",
        "compose.yaml",
        "exec",
        "-T",
        "db",
        "psql",
        "-U",
        "householdhub",
        "-d",
        "householdhub",
        "-v",
        "ON_ERROR_STOP=1",
        "-c",
        "CREATE TABLE householdhub.restore_probe (value text NOT NULL)",
        "-c",
        "INSERT INTO householdhub.restore_probe VALUES ('roundtrip-ok')",
    )
    app_shell("printf files-ok > /data/page-files/restore-probe")
    db_backup.backup(public_key, archive)

    # Match the documented recovery sequence: stop writes before replacing data.
    run("docker", "compose", "-f", "compose.yaml", "stop", "app")
    try:
        run(
            "docker",
            "compose",
            "-f",
            "compose.yaml",
            "exec",
            "-T",
            "db",
            "psql",
            "-U",
            "householdhub",
            "-d",
            "householdhub",
            "-v",
            "ON_ERROR_STOP=1",
            "-c",
            "DELETE FROM householdhub.restore_probe",
        )
        app_shell("rm /data/page-files/restore-probe && touch /data/page-files/added-after-backup")

        # A damaged files archive must be refused before anything is replaced.
        files = db_backup.files_archive(archive)
        intact = files.read_bytes()
        files.write_bytes(intact[:-20])
        try:
            db_backup.restore(archive, identity, confirm=True)
        except SystemExit:
            pass
        else:
            raise AssertionError("a damaged page files archive was restored")
        assert app_shell("ls /data/page-files").split().count("added-after-backup") == 1
        files.write_bytes(intact)

        db_backup.restore(archive, identity, confirm=True)
        restored = run(
            "docker",
            "compose",
            "-f",
            "compose.yaml",
            "exec",
            "-T",
            "db",
            "psql",
            "-U",
            "householdhub_app",
            "-d",
            "householdhub",
            "-Atc",
            "SELECT value FROM householdhub.restore_probe",
        ).strip()
        assert restored == "roundtrip-ok", f"unexpected restored marker: {restored!r}"
        listing = app_shell("cat /data/page-files/restore-probe; echo; ls -A /data/page-files").split()
        assert listing[0] == "files-ok" and "restore-probe" in listing, f"page file was not restored: {listing}"
        assert "added-after-backup" not in listing and ".restore" not in listing, (
            f"page files were not replaced: {listing}"
        )
    finally:
        run("docker", "compose", "-f", "compose.yaml", "-f", "compose.dev.yaml", "start", "app")

    # The restore drill must work beside a running installation and leave nothing behind.
    containers = run("docker", "ps", "-q", "--no-trunc")
    drill = subprocess.run(
        [sys.executable, "scripts/restore_drill.py", str(archive), "--identity", str(identity)],
        check=False,
        capture_output=True,
        text=True,
    )
    assert drill.returncode == 0 and "PASS:" in drill.stdout, f"the restore drill failed: {drill.stdout}{drill.stderr}"
    assert run("docker", "ps", "-q", "--no-trunc") == containers, "the restore drill changed the running containers"
    assert "household-hub-drill" not in run("docker", "volume", "ls", "-q") + run(
        "docker", "network", "ls", "--format", "{{.Name}}"
    ), "the restore drill left data behind"

print(
    "PASS: encrypted backup restored data, page files, and runtime-role access into the disposable stack, and the restore drill passed."
)
