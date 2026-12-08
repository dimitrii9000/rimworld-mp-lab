import tempfile
import unittest
from pathlib import Path

from support import MODS, NO_LAB_SETTINGS, PROFILES, capture_output

# isort: split
import bisect_make


class BisectMakeTest(unittest.TestCase):
    def test_keeps_the_dlc_of_the_full_profile_and_prints_the_build_report(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            out = Path(temp) / "bis_A.txt"
            arguments = [
                str(PROFILES / "full.txt"),
                str(PROFILES / "base.txt"),
                "1",
                "2",
                str(out),
                "--",
                "--mods-root",
                str(MODS),
            ]
            printed = capture_output(lambda all_arguments: bisect_make.main(all_arguments, NO_LAB_SETTINGS), arguments)
            result = (
                out.read_text(encoding="utf-8").splitlines(),
                Path(str(out) + ".selection.txt").read_text(encoding="utf-8").splitlines(),
                [line.replace(str(out), "<out>") for line in printed],
            )
        self.assertEqual(
            result,
            (
                [
                    "brrainz.harmony",
                    "ludeon.rimworld",
                    "ludeon.rimworld.biotech",
                    "fixture.realruins",
                    "fixture.ruinsaddon",
                ],
                ["brrainz.harmony", "fixture.ruinsaddon"],
                [
                    "5 mods ordered -> <out>",
                    "AUTO-ADDED dependency fixture.realruins (Real Ruins) for Ruins Addon",
                    "candidates=3 slice[1:2] -> 5 mods in profile",
                    "slice: fixture.ruinsaddon",
                ],
            ),
        )

    def test_passes_none_for_a_profile_without_dlc(self) -> None:
        profiles = (["ludeon.rimworld", "a.mod"], ["ludeon.rimworld.odyssey", "ludeon.rimworld.royalty"])
        self.assertEqual([bisect_make.build_dlc_argument(profile) for profile in profiles], ["none", "royalty,odyssey"])


if __name__ == "__main__":
    unittest.main()
