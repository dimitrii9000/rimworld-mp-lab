import re
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from support import CONFIG_EXAMPLE, NO_LAB_SETTINGS

# isort: split
from lab_settings import LabSettings

WORKSHOP_DEFAULT_PATTERN = re.compile(r"Get-LabSetting 'MPLAB_WORKSHOP'\s+'([^']+)'")
STEAMCMD_WORKSHOP_DEFAULT_PATTERN = re.compile(
    r"Get-LabSetting 'MPLAB_STEAMCMD_WORKSHOP'\s+\(Join-Path \$LabRoot '([^']+)'\)"
)


def read_config_example_workshop_defaults(lab_root: Path) -> tuple[Path, Path]:
    """Returns the defaults of MPLAB_WORKSHOP and MPLAB_STEAMCMD_WORKSHOP in lab/config.example.ps1."""
    text = CONFIG_EXAMPLE.read_text(encoding="utf-8-sig")
    workshop_match = WORKSHOP_DEFAULT_PATTERN.search(text)
    steamcmd_match = STEAMCMD_WORKSHOP_DEFAULT_PATTERN.search(text)
    assert workshop_match is not None and steamcmd_match is not None, "config.example.ps1 changed its default lines"
    return Path(workshop_match.group(1)), lab_root.joinpath(*steamcmd_match.group(1).split("\\"))


class LabSettingsTest(unittest.TestCase):
    def test_parses_the_lab_environment(self) -> None:
        with mock.patch.object(Path, "is_dir", autospec=True, return_value=True):
            settings = LabSettings.from_environment(
                {
                    "MPLAB_ROOT": "D:\\Lab",
                    "MPLAB_WORKSHOP": "C:\\ws1",
                    "MPLAB_STEAMCMD_WORKSHOP": "E:\\ws2",
                    "MPLAB_MANUAL_MODS_DIR": "F:\\labmods",
                }
            )
        self.assertEqual(
            (settings, settings.mod_index_path, settings.community_rules_path),
            (
                LabSettings(
                    mod_index_and_saves_dir=Path("D:\\Lab\\data"),
                    workshop_dirs=(Path("C:\\ws1"), Path("E:\\ws2")),
                    own_mods_dir=Path("D:\\Lab\\buildmods"),
                    manual_mods_dir=Path("F:\\labmods"),
                ),
                Path("D:\\Lab\\data\\mod_index.json"),
                Path("D:\\Lab\\data\\communityRules.json"),
            ),
        )

    def test_takes_the_workshop_defaults_of_the_config_example(self) -> None:
        lab_root = Path("D:\\Lab")
        with mock.patch.object(Path, "is_dir", autospec=True, return_value=True):
            settings = LabSettings.from_environment({"MPLAB_ROOT": str(lab_root)})
        self.assertEqual(
            settings,
            LabSettings(
                mod_index_and_saves_dir=lab_root / "data",
                workshop_dirs=read_config_example_workshop_defaults(lab_root),
                own_mods_dir=lab_root / "buildmods",
                manual_mods_dir=lab_root / "labmods",
            ),
        )

    def test_keeps_only_the_workshop_folders_that_exist(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            lab_root = Path(temp)
            _, steamcmd_dir = read_config_example_workshop_defaults(lab_root)
            steamcmd_dir.mkdir(parents=True)
            settings = LabSettings.from_environment({"MPLAB_ROOT": temp, "MPLAB_WORKSHOP": str(lab_root / "missing")})
        self.assertEqual(
            settings,
            LabSettings(
                mod_index_and_saves_dir=lab_root / "data",
                workshop_dirs=(steamcmd_dir,),
                own_mods_dir=lab_root / "buildmods",
                manual_mods_dir=lab_root / "labmods",
            ),
        )

    def test_parses_an_empty_environment_on_a_pc_without_steam(self) -> None:
        with mock.patch.object(Path, "is_dir", autospec=True, return_value=False):
            settings = LabSettings.from_environment({})
        self.assertEqual(
            (settings, settings.mod_index_path, settings.community_rules_path),
            (NO_LAB_SETTINGS, None, None),
        )


if __name__ == "__main__":
    unittest.main()
