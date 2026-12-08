import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path

from support import FIXTURE_FOLDER_BY_PACKAGE_ID, NO_LAB_SETTINGS, PROFILES, capture_output

# isort: split
import check_order

MISORDERED_PROFILE = PROFILES / "misordered.txt"


class CheckOrderTest(unittest.TestCase):
    def test_reports_dependencies_of_multiline_about_xml(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            index_file = Path(temp) / "mod_index.json"
            raw_index = {package_id: str(folder) for package_id, folder in FIXTURE_FOLDER_BY_PACKAGE_ID.items()}
            index_file.write_text(json.dumps(raw_index), encoding="utf-8")
            printed = capture_output(
                lambda arguments: check_order.main(arguments, NO_LAB_SETTINGS),
                [str(MISORDERED_PROFILE), "--index", str(index_file)],
            )
        self.assertEqual(
            printed,
            [
                "ORDER: fixture.ruinsaddon must load after fixture.realruins",
                "MISSING DEP: fixture.realruins needs brrainz.harmony",
                "NO DIR: fixture.unknown",
                "4 mods, 2 problems",
            ],
        )

    def test_requires_an_index_without_lab_settings(self) -> None:
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            check_order.main([str(MISORDERED_PROFILE)], NO_LAB_SETTINGS)


if __name__ == "__main__":
    unittest.main()
