import contextlib
import io
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from support import MODS, NO_LAB_SETTINGS, PROFILES, capture_output

# isort: split
import build_profile

SELECTION = PROFILES / "selection.txt"


def run_build_profile(arguments: list[str], selection: Path = SELECTION) -> tuple[list[str], list[str]]:
    """Runs build_profile.main without lab settings and returns the profile and the printed report lines."""
    with tempfile.TemporaryDirectory() as temp:
        out = Path(temp) / "out.txt"
        printed = capture_output(
            lambda all_arguments: build_profile.main(all_arguments, NO_LAB_SETTINGS),
            [str(selection), str(out), *arguments],
        )
        return out.read_text(encoding="utf-8").splitlines(), [line.replace(str(out), "<out>") for line in printed]


class BuildProfileTest(unittest.TestCase):
    def test_orders_the_fixture_selection(self) -> None:
        profile, report = run_build_profile(
            ["--mods-root", str(MODS), "--dlc", "biotech", "--load-last", "fixture.patches"]
        )
        self.assertEqual(
            (profile, report),
            (
                [
                    "brrainz.harmony",
                    "ludeon.rimworld",
                    "ludeon.rimworld.biotech",
                    "fixture.realruins",
                    "fixture.ruinsaddon",
                    "fixture.patches",
                    "fixture.pack.de",
                ],
                [
                    "7 mods ordered -> <out>",
                    "NOT FOUND: missing.mod",
                    "AUTO-ADDED dependency fixture.realruins (Real Ruins) for Ruins Addon",
                ],
            ),
        )

    def test_reports_a_missing_dlc(self) -> None:
        # Ruins Addon needs Biotech through modDependenciesByVersion/v1.6.
        profile, report = run_build_profile(["--mods-root", str(MODS), "--dlc", "none"])
        self.assertEqual(
            (profile, report),
            (
                [
                    "brrainz.harmony",
                    "ludeon.rimworld",
                    "fixture.realruins",
                    "fixture.ruinsaddon",
                    "fixture.patches",
                    "fixture.pack.de",
                ],
                [
                    "6 mods ordered -> <out>",
                    "NOT FOUND: missing.mod",
                    "AUTO-ADDED dependency fixture.realruins (Real Ruins) for Ruins Addon",
                    "REQUIRES DLC ludeon.rimworld.biotech: Ruins Addon (fixture.ruinsaddon)",
                ],
            ),
        )

    def test_skips_the_official_package_ids_of_the_selection(self) -> None:
        # --dlc chooses the DLC. Core and a DLC in the selection give no NOT FOUND line.
        with tempfile.TemporaryDirectory() as temp:
            selection = Path(temp) / "selection.txt"
            selection.write_text("ludeon.rimworld\nludeon.rimworld.biotech\nfixture.patches\n", encoding="utf-8")
            profile, report = run_build_profile(["--mods-root", str(MODS), "--dlc", "none"], selection)
        self.assertEqual(
            (profile, report),
            (["ludeon.rimworld", "fixture.patches"], ["2 mods ordered -> <out>"]),
        )

    def test_rejects_an_unknown_dlc(self) -> None:
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            run_build_profile(["--mods-root", str(MODS), "--dlc", "biotec"])

    def test_lists_the_dlc_of_official_package_ids_in_the_help(self) -> None:
        dlc_package_ids = ("ludeon.rimworld.royalty", "ludeon.rimworld.newdlc")
        with mock.patch.object(build_profile, "DLC_PACKAGE_IDS", dlc_package_ids):
            parser = build_profile.build_argument_parser()
        dlc_action = next(action for action in parser._actions if action.dest == "dlc")
        self.assertEqual(
            (dlc_action.help, dlc_action.default),
            ('comma-separated DLC short names (royalty,newdlc) or "none". Default: all', list(dlc_package_ids)),
        )


if __name__ == "__main__":
    unittest.main()
