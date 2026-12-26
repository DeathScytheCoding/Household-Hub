import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "scripts"))

from publish_images import plan


class PlanTests(unittest.TestCase):
    def test_development_publishes_a_numbered_nightly(self):
        tags = plan("development", "0.3.0", "0.2.0", ["HouseholdHub/Program.cs"], "41")
        self.assertEqual(tags["version_tag"], "v0.3.0-nightly.41")
        self.assertEqual(tags["alias"], "nightly")

    def test_main_publishes_latest_for_a_raised_version(self):
        tags = plan("main", "0.3.0", "0.2.0", ["HouseholdHub/Program.cs"], "42")
        self.assertEqual(tags["version_tag"], "v0.3.0")
        self.assertEqual(tags["alias"], "latest")

    def test_main_publishes_nothing_without_a_new_version(self):
        self.assertIsNone(plan("main", "0.2.0", "0.2.0", ["HouseholdHub/Program.cs"], "43"))

    def test_development_allows_a_documents_only_change_without_a_new_version(self):
        self.assertIsNone(plan("development", "0.2.0", "0.2.0", ["docs/HANDOFF.md"], "44"))

    def test_development_refuses_changed_images_without_a_new_version(self):
        with self.assertRaises(ValueError):
            plan("development", "0.2.0", "0.2.0", ["Dockerfile"], "45")

    def test_a_lower_version_is_refused(self):
        with self.assertRaises(ValueError):
            plan("main", "0.1.0", "0.2.0", [], "46")


if __name__ == "__main__":
    unittest.main()
