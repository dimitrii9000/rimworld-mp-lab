import unittest

from support import FIXTURE_FOLDER_BY_PACKAGE_ID, MODS

# isort: split
from list_profile_dlls import list_profile_assemblies


class ListProfileDllsTest(unittest.TestCase):
    def test_lists_the_assemblies_of_active_load_folders(self) -> None:
        with_biotech = ["ludeon.rimworld", "ludeon.rimworld.biotech", "fixture.realruins", "fixture.patches"]
        without_biotech = ["ludeon.rimworld", "fixture.realruins", "fixture.patches"]
        self.assertEqual(
            [
                list_profile_assemblies(profile, FIXTURE_FOLDER_BY_PACKAGE_ID)
                for profile in (with_biotech, without_biotech)
            ],
            [
                [
                    ("fixture.realruins", MODS / "1000000002" / "1.6" / "Assemblies" / "RealRuins.dll"),
                    ("fixture.patches", MODS / "1000000005" / "Biotech" / "Assemblies" / "FixturePatchesBiotech.dll"),
                ],
                [("fixture.realruins", MODS / "1000000002" / "1.6" / "Assemblies" / "RealRuins.dll")],
            ],
        )


if __name__ == "__main__":
    unittest.main()
