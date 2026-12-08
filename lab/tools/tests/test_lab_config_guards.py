import json
import os
import shutil
import tempfile
import unittest
from pathlib import Path
from typing import Any

from support import CONFIG_EXAMPLE, LAB_COMMON, POWERSHELL, quote_powershell_text, run_powershell_command

OFFICIAL_PACKAGE_IDS = CONFIG_EXAMPLE.parent / "official_package_ids.txt"
STEAM_GAME = r"C:\Program Files (x86)\Steam\steamapps\common\RimWorld"
PRINT_LOADED_PATHS = "ConvertTo-Json @{ config = $LabConfigFile; game = $LabGame }"


def build_missing_config_error(lab_dir: Path) -> str:
    """Returns the error of Get-LabConfigFile for a lab folder without config.ps1 and without MPLAB_ROOT."""
    return (
        f"No lab configuration: {lab_dir / 'config.ps1'} is missing. Copy config.example.ps1 to config.ps1 in"
        f" {lab_dir} and set your paths in it. To use config.example.ps1 as it is, set the MPLAB_ROOT environment"
        " variable (and the other MPLAB_* variables it names) first."
    )


def build_steam_game_error(game: str, config_file: Path) -> str:
    """Returns the error of Assert-LabGameIsACopy for a lab game in a steamapps\\common folder."""
    return (
        f"The lab must run on its own copy of RimWorld, not on the Steam install: {game} is in a steamapps\\common"
        " folder. Copy the game folder into your lab folder (for example <LabRoot>\\game), then point $LabGame and"
        f" $LabExe in lab\\config.ps1 (or MPLAB_GAME and MPLAB_EXE) at the copy. Configuration: {config_file}"
    )


@unittest.skipIf(POWERSHELL is None, "powershell.exe is missing")
class LabConfigGuardsTest(unittest.TestCase):
    """Runs a copy of LabCommon.ps1 in a temporary lab folder, so a lab\\config.ps1 of this PC can't interfere."""

    def setUp(self) -> None:
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.lab_dir = Path(temp.name) / "lab"
        (self.lab_dir / "tools").mkdir(parents=True)
        shutil.copy(LAB_COMMON, self.lab_dir / "tools")
        shutil.copy(CONFIG_EXAMPLE, self.lab_dir)
        shutil.copy(OFFICIAL_PACKAGE_IDS, self.lab_dir)
        self.lab_root = Path(temp.name) / "root"

    def load_lab_common(self, settings: dict[str, str]) -> Any:
        """Dot-sources the copy of LabCommon.ps1 with only these MPLAB_ variables and prints the loaded paths.

        Returns the printed JSON, or {"loadError": <message>} when the dot-source throws.
        """
        environment = {name: value for name, value in os.environ.items() if not name.upper().startswith("MPLAB_")}
        lab_common = quote_powershell_text(str(self.lab_dir / "tools" / "LabCommon.ps1"))
        result = run_powershell_command(
            f"try {{ . {lab_common} }} catch {{ ConvertTo-Json @{{ loadError = $_.Exception.Message }}; exit }}; "
            + PRINT_LOADED_PATHS,
            {**environment, **settings},
        )
        if result.returncode != 0:
            raise AssertionError(f"powershell.exe exit code {result.returncode}: {result.stderr}")
        return json.loads(result.stdout)

    def test_stops_without_config_ps1_and_without_mplab_root(self) -> None:
        self.assertEqual(self.load_lab_common({}), {"loadError": build_missing_config_error(self.lab_dir)})

    def test_loads_config_example_when_mplab_root_is_set(self) -> None:
        self.assertEqual(
            self.load_lab_common({"MPLAB_ROOT": str(self.lab_root)}),
            {"config": str(self.lab_dir / "config.example.ps1"), "game": str(self.lab_root / "game")},
        )

    def test_loads_config_ps1_without_mplab_root(self) -> None:
        config = self.lab_dir / "config.ps1"
        shutil.copy(CONFIG_EXAMPLE, config)
        self.assertEqual(self.load_lab_common({}), {"config": str(config), "game": r"D:\RimWorldLab\game"})

    def test_refuses_a_lab_game_in_steamapps_common(self) -> None:
        self.assertEqual(
            self.load_lab_common({"MPLAB_ROOT": str(self.lab_root), "MPLAB_GAME": STEAM_GAME}),
            {"loadError": build_steam_game_error(STEAM_GAME, self.lab_dir / "config.example.ps1")},
        )

    def test_refuses_a_game_exe_in_steamapps_common(self) -> None:
        exe = STEAM_GAME + r"\RimWorldWin64.exe"
        self.assertEqual(
            self.load_lab_common({"MPLAB_ROOT": str(self.lab_root), "MPLAB_EXE": exe}),
            {"loadError": build_steam_game_error(exe, self.lab_dir / "config.example.ps1")},
        )


if __name__ == "__main__":
    unittest.main()
