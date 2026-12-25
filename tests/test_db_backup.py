import contextlib
import importlib.util
import tempfile
import unittest
from pathlib import Path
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
            db_backup.files_archive(archive).touch()
            identity.touch()
            with patch.object(db_backup, "require_command"):
                with self.assertRaisesRegex(SystemExit, "--confirm"):
                    db_backup.restore(archive, identity, False)

    def test_backup_refuses_to_overwrite_page_files(self):
        with tempfile.TemporaryDirectory() as directory:
            archive = Path(directory) / "new.dump.age"
            files = Path(directory) / "new.files.tar.age"
            files.write_bytes(b"preserve")
            with patch.object(db_backup, "require_command"):
                with self.assertRaisesRegex(SystemExit, "Refusing to overwrite"):
                    db_backup.backup("age1example", archive)
            self.assertEqual(files.read_bytes(), b"preserve")
            self.assertFalse(archive.exists())

    def test_restore_requires_the_matching_page_files_archive(self):
        with tempfile.TemporaryDirectory() as directory:
            archive = Path(directory) / "backup.dump.age"
            identity = Path(directory) / "identity.txt"
            archive.touch()
            identity.touch()
            with patch.object(db_backup, "require_command"), patch.object(db_backup, "decrypt_input") as decrypt:
                with self.assertRaisesRegex(SystemExit, "Page files archive does not exist"):
                    db_backup.restore(archive, identity, True)
                decrypt.assert_not_called()
                db_backup.restore(archive, identity, True, database_only=True)
                self.assertEqual(decrypt.call_count, 1)

    def test_failed_page_files_backup_leaves_no_partial_backup(self):
        with tempfile.TemporaryDirectory() as directory:
            archive = Path(directory) / "backup.dump.age"

            def encrypt(command, recipient, output, accepted=(0,)):
                if output != archive:
                    raise SystemExit("files failed")
                output.touch()

            with (
                patch.object(db_backup, "require_command"),
                patch.object(db_backup, "encrypt_output", encrypt),
                patch.object(db_backup, "hold_page_file_cleanup", contextlib.nullcontext),
            ):
                with self.assertRaisesRegex(SystemExit, "files failed"):
                    db_backup.backup("age1example", archive)
            self.assertEqual(list(Path(directory).iterdir()), [])

    def test_restore_checks_archive_and_identity_before_running_commands(self):
        with patch.object(db_backup, "require_command"):
            with self.assertRaisesRegex(SystemExit, "archive does not exist"):
                db_backup.restore(Path("missing.age"), Path("missing-identity"), True)


if __name__ == "__main__":
    unittest.main()
