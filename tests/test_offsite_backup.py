import contextlib
import io
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scripts import offsite_backup


def write_backup(folder: Path, stamp: str) -> None:
    lines = ""
    for suffix in ("dump.age", "files.tar.age"):
        path = folder / f"household-hub-{stamp}.{suffix}"
        path.write_bytes(f"{stamp} {suffix}".encode())
        lines += f"{offsite_backup.sha256(path)}  {path.name}\n"
    (folder / f"household-hub-{stamp}.sha256").write_text(lines)


def fake_backup(recipient: str, output: Path) -> None:
    output.write_bytes(b"database")
    offsite_backup.db_backup.files_archive(output).write_bytes(b"files")


class OffsiteBackupTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.local, self.away = Path(temporary.name) / "local", Path(temporary.name) / "away"
        self.local.mkdir()
        self.away.mkdir()

    def run_backup(self, same_disk=True):
        with patch.object(offsite_backup.db_backup, "backup", fake_backup), contextlib.redirect_stdout(io.StringIO()):
            offsite_backup.run("age1example", self.away, 14, 8, 12, same_disk, self.local)

    def test_copy_is_complete_and_verified(self):
        self.run_backup()
        [files] = offsite_backup.backups(self.away).values()
        self.assertIsNone(offsite_backup.problem(files))
        self.assertFalse(list(self.away.glob("*.partial")))

    def test_same_disk_and_missing_drive_are_refused(self):
        with self.assertRaisesRegex(SystemExit, "same disk"):
            self.run_backup(same_disk=False)
        self.away.rmdir()
        with self.assertRaisesRegex(SystemExit, "not available"):
            self.run_backup()
        self.assertFalse(self.away.exists())

    def test_damage_is_found(self):
        write_backup(self.away, "20260101T000000Z")
        (self.away / "household-hub-20260101T000000Z.files.tar.age").write_bytes(b"changed")
        with contextlib.redirect_stdout(io.StringIO()) as output, self.assertRaises(SystemExit):
            offsite_backup.verify(self.away, 100000)
        self.assertIn("damaged", output.getvalue())

    def test_retention_keeps_recent_days_then_weeks_then_months(self):
        stamps = [f"2026{month:02}{day:02}T030000Z" for month in range(1, 13) for day in range(1, 29)]
        kept = offsite_backup.keep(stamps, daily=7, weekly=4, monthly=6)
        self.assertTrue({f"202612{day}T030000Z" for day in range(22, 29)} <= kept)
        self.assertEqual({stamp[4:6] for stamp in kept}, {"07", "08", "09", "10", "11", "12"})
        self.assertLessEqual(len(kept), 7 + 4 + 6)
        self.assertEqual(offsite_backup.keep(stamps, 0, 0, 0), {"20261228T030000Z"})

    def test_pruning_leaves_other_files_and_unfinished_backups(self):
        write_backup(self.away, "20250101T000000Z")
        write_backup(self.away, "20260101T000000Z")
        unfinished = self.away / "household-hub-20240101T000000Z.dump.age"
        others = [
            self.away / "photo.jpg",
            self.away / "household-hub-20250101T000000Z.dump.age.old",
            self.away / "my-household-hub-20250101T000000Z.sha256",
            unfinished,
        ]
        for path in others:
            path.write_bytes(b"keep")
        self.assertEqual(offsite_backup.prune(self.away, 1, 1, 1), ["20250101T000000Z"])
        self.assertTrue(all(path.exists() for path in others))
        self.assertEqual(set(offsite_backup.backups(self.away)), {"20240101T000000Z", "20260101T000000Z"})


if __name__ == "__main__":
    unittest.main()
