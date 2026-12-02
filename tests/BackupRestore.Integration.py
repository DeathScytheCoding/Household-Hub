"""Exercise encrypted backup and restoration against the disposable CI stack."""

from pathlib import Path
import re
import subprocess
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scripts import db_backup


def run(*command: str) -> str:
    return subprocess.run(command, check=True, capture_output=True, text=True).stdout


with tempfile.TemporaryDirectory() as directory:
    temp = Path(directory)
    identity = temp / "identity.txt"
    archive = temp / "roundtrip.dump.age"
    key_output = subprocess.run(
        ["age-keygen", "-o", str(identity)], check=True, capture_output=True, text=True
    )
    public_key = re.search(r"age1[0-9a-z]+", key_output.stderr).group(0)

    run(
        "docker", "compose", "-f", "compose.yaml", "exec", "-T", "db", "psql",
        "-U", "householdhub", "-d", "householdhub", "-v", "ON_ERROR_STOP=1",
        "-c", "CREATE TABLE householdhub.restore_probe (value text NOT NULL)",
        "-c", "INSERT INTO householdhub.restore_probe VALUES ('roundtrip-ok')",
    )
    db_backup.backup(public_key, archive)

    # Match the documented recovery sequence: stop writes before replacing data.
    run("docker", "compose", "-f", "compose.yaml", "stop", "app")
    try:
        run(
            "docker", "compose", "-f", "compose.yaml", "exec", "-T", "db", "psql",
            "-U", "householdhub", "-d", "householdhub", "-v", "ON_ERROR_STOP=1",
            "-c", "DELETE FROM householdhub.restore_probe",
        )
        db_backup.restore(archive, identity, confirm=True)
        restored = run(
            "docker", "compose", "-f", "compose.yaml", "exec", "-T", "db", "psql",
            "-U", "householdhub_app", "-d", "householdhub", "-Atc",
            "SELECT value FROM householdhub.restore_probe",
        ).strip()
        assert restored == "roundtrip-ok", f"unexpected restored marker: {restored!r}"
    finally:
        run("docker", "compose", "-f", "compose.yaml", "-f", "compose.dev.yaml", "start", "app")

print("PASS: encrypted backup restored data and runtime-role access into the disposable stack.")
