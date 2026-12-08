import subprocess
import tempfile
import unittest
from pathlib import Path

from support import (
    FIXTURE_FOLDER_BY_PACKAGE_ID,
    FIXTURES,
    LAB_COMMON,
    MODS,
    POWERSHELL,
    build_lab_common_environment,
    quote_powershell_text,
    run_powershell_command,
)

# isort: split
from build_profile import DEFAULT_TRANSLATION_MOD_NAME_PATTERN
from lab_settings import LabSettings
from mod_catalog import ModCatalog
from mod_meta import ModAbout, read_mod_index

# Each packageId of these roots has two copies. The copy that the rank rule picks is in the comment.
MOD_ROOTS = FIXTURES / "mod_roots"
STEAMCMD_WORKSHOP = MOD_ROOTS / "steamcmd_workshop"  # fixture.rank.number: 1000000050, the larger Workshop id
OWN_MODS = MOD_ROOTS / "own_mods"  # fixture.rank.own: RankOwn, the own-mods copy without game version support
MANUAL_MODS = MOD_ROOTS / "manual_mods"  # fixture.rank.version: RankVersion, the copy with game version support

# A local copy of Real Ruins (1000000002) that does not support the game version.
LOCAL_REAL_RUINS_ABOUT = """<ModMetaData>
  <packageId>Fixture.RealRuins</packageId>
  <name>Real Ruins (local build)</name>
  <supportedVersions><li>1.5</li></supportedVersions>
</ModMetaData>
"""


class TranslationModTest(unittest.TestCase):
    def test_detects_translation_mods_by_name_languages_and_assemblies(self) -> None:
        # The prefix pattern has no closing \b, so "Real Ruins" matches it. Its 1.6/Assemblies keeps it a normal mod.
        catalog = ModCatalog(r"(?i)\b(ru|german)")
        cases = {
            folder: catalog.is_translation(ModAbout.read(MODS / folder), MODS / folder)
            for folder in ("1000000001", "1000000002", "1000000004", "1000000005")
        }
        self.assertEqual(cases, {"1000000001": False, "1000000002": False, "1000000004": True, "1000000005": False})

    def test_detects_translation_mods_with_the_default_pattern(self) -> None:
        catalog = ModCatalog(DEFAULT_TRANSLATION_MOD_NAME_PATTERN)
        cases = {
            folder: catalog.is_translation(ModAbout.read(MODS / folder), MODS / folder)
            for folder in ("1000000002", "1000000004", "1000000005")
        }
        self.assertEqual(cases, {"1000000002": False, "1000000004": True, "1000000005": False})


class ModCopyChoiceTest(unittest.TestCase):
    def test_takes_the_own_mods_copy_over_a_workshop_copy_with_game_version_support(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            local_root = Path(temp)
            about_dir = local_root / "RealRuinsLocal" / "About"
            about_dir.mkdir(parents=True)
            (about_dir / "About.xml").write_text(LOCAL_REAL_RUINS_ABOUT, encoding="utf-8")
            chosen = {
                "own mods": ModCatalog.scan([MODS], local_root, [], DEFAULT_TRANSLATION_MOD_NAME_PATTERN),
                "manual mods": ModCatalog.scan([MODS], None, [local_root], DEFAULT_TRANSLATION_MOD_NAME_PATTERN),
            }
            result = {kind: catalog.by_package_id["fixture.realruins"].folder for kind, catalog in chosen.items()}
        self.assertEqual(result, {"own mods": local_root / "RealRuinsLocal", "manual mods": MODS / "1000000002"})


def run_powershell_mod_index(index_dir: Path) -> subprocess.CompletedProcess[str]:
    """Runs Update-LabModIndex of LabCommon.ps1 on the fixture mod roots. It writes mod_index.json to index_dir."""
    environment = build_lab_common_environment(
        {
            "MPLAB_WORKSHOP": str(MODS),
            "MPLAB_STEAMCMD_WORKSHOP": str(STEAMCMD_WORKSHOP),
            "MPLAB_OWN_MODS_DIR": str(OWN_MODS),
            "MPLAB_MANUAL_MODS_DIR": str(MANUAL_MODS),
            "MPLAB_MOD_INDEX_AND_SAVES_DIR": str(index_dir),
        }
    )
    return run_powershell_command(
        f". {quote_powershell_text(str(LAB_COMMON))}; Update-LabModIndex | Out-Null", environment
    )


@unittest.skipIf(POWERSHELL is None, "powershell.exe is missing")
class ModIndexParityTest(unittest.TestCase):
    def test_lab_common_and_the_catalog_choose_the_same_copy_of_each_mod(self) -> None:
        catalog = ModCatalog.scan(
            [MODS, STEAMCMD_WORKSHOP], OWN_MODS, [MANUAL_MODS], DEFAULT_TRANSLATION_MOD_NAME_PATTERN
        )
        with tempfile.TemporaryDirectory() as temp:
            result = run_powershell_mod_index(Path(temp))
            self.assertEqual(result.returncode, 0, result.stderr)
            powershell_index = read_mod_index(Path(temp) / LabSettings.MOD_INDEX_FILE_NAME)
        self.assertEqual(
            powershell_index,
            {
                **FIXTURE_FOLDER_BY_PACKAGE_ID,
                "fixture.rank.own": OWN_MODS / "RankOwn",
                "fixture.rank.version": MANUAL_MODS / "RankVersion",
                "fixture.rank.number": STEAMCMD_WORKSHOP / "1000000050",
            },
        )
        self.assertEqual(
            {package_id: mod.folder for package_id, mod in catalog.by_package_id.items()}, powershell_index
        )


if __name__ == "__main__":
    unittest.main()
