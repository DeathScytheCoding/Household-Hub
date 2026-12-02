import importlib.util
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

SCRIPT = Path(__file__).resolve().parents[1] / "scripts" / "db_backup.py"
SPEC = importlib.util.spec_from_file_location("db_backup", SCRIPT)
db_backup = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(db_backup)


class BackupWorkflowTests(unittest.TestCase):
    def test_backup_refuses_to_overwrite(self):
        with tempfile.TemporaryDirectory() as directory:
            archive = Path(directory) / "existing.dump.age"
            archive.write_bytes(b"preserve")
            with patch.object(db_backup, "require_command"):
                with self.assertRaisesRegex(SystemExit, "Refusing to overwrite"):
                    db_backup.backup("age1example", archive)
            self.assertEqual(archive.read_bytes(), b"preserve")

    def test_restore_requires_explicit_destructive_confirmation(self):
        with tempfile.TemporaryDirectory() as directory:
            archive = Path(directory) / "backup.dump.age"
            identity = Path(directory) / "identity.txt"
            archive.touch()
            identity.touch()
            with patch.object(db_backup, "require_command"):
                with self.assertRaisesRegex(SystemExit, "--confirm"):
                    db_backup.restore(archive, identity, False)

    def test_restore_checks_archive_and_identity_before_running_commands(self):
        with patch.object(db_backup, "require_command"):
            with self.assertRaisesRegex(SystemExit, "archive does not exist"):
                db_backup.restore(Path("missing.age"), Path("missing-identity"), True)


if __name__ == "__main__":
    unittest.main()
