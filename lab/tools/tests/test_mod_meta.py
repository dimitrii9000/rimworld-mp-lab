import dataclasses
import json
import tempfile
import unittest
from pathlib import Path

from support import MODS, PROFILES

# isort: split
from mod_meta import (
    CORE_PACKAGE_ID,
    DLC_PACKAGE_IDS,
    OFFICIAL_PACKAGE_IDS,
    LoadFolder,
    LoadFolderList,
    LoadFolderSource,
    ModAbout,
    ModCopyRank,
    ModDependency,
    list_load_folders,
    read_mod_index,
    read_profile,
)


class ModAboutTest(unittest.TestCase):
    def test_parses_the_about_xml_with_multiline_dependencies(self) -> None:
        self.assertEqual(
            ModAbout.read(MODS / "1000000003"),
            ModAbout(
                package_id="fixture.ruinsaddon",
                name="Ruins Addon",
                authors=("Fixture Author",),
                supported_versions=("1.5",),
                dependencies=(
                    ModDependency("fixture.realruins", "Real Ruins", None),
                    ModDependency("ludeon.rimworld.biotech", "Biotech", None),
                ),
                load_before=("fixture.patches",),
                load_after=(),
                force_load_before=(),
                force_load_after=(),
                incompatible_with=(),
            ),
        )

    def test_parses_the_about_xml_with_an_author_list(self) -> None:
        self.assertEqual(
            ModAbout.read(MODS / "1000000002"),
            ModAbout(
                package_id="fixture.realruins",
                name="Real Ruins",
                authors=("Fixture Author", "Second Author"),
                supported_versions=("1.6",),
                dependencies=(ModDependency("brrainz.harmony", "Harmony", "steam://url/CommunityFilePage/1000000001"),),
                load_before=(),
                load_after=(),
                force_load_before=(),
                force_load_after=(),
                incompatible_with=(),
            ),
        )

    def test_raises_for_a_folder_without_about_xml(self) -> None:
        with self.assertRaises(FileNotFoundError):
            ModAbout.read(PROFILES)


def list_load_folders_of(load_folders_xml: str) -> LoadFolderList:
    """Returns the load folders of a mod folder that holds only this LoadFolders.xml, with mod_dir None."""
    with tempfile.TemporaryDirectory() as temp:
        mod_dir = Path(temp)
        (mod_dir / "LoadFolders.xml").write_text(load_folders_xml, encoding="utf-8")
        return dataclasses.replace(list_load_folders(mod_dir), mod_dir=None)


class LoadFoldersTest(unittest.TestCase):
    def test_parses_the_load_folders_xml_of_the_game_version(self) -> None:
        self.assertEqual(
            list_load_folders(MODS / "1000000005"),
            LoadFolderList(
                MODS / "1000000005",
                (
                    LoadFolder("", {}),
                    LoadFolder("1.6", {}),
                    LoadFolder("Biotech", {"IfModActive": "Ludeon.RimWorld.Biotech"}),
                ),
                LoadFolderSource.LOAD_FOLDERS_XML,
            ),
        )

    def test_takes_the_newest_older_version_list_before_the_default_list(self) -> None:
        # The game takes the v1.5 list for 1.6 when LoadFolders.xml has no v1.6 list, before the default list.
        result = list_load_folders_of(
            "<loadFolders><default><li>/</li></default><v1.4><li>1.4</li></v1.4>"
            '<V1.5><li>/</li><li>1.5</li><li IfModActive="ludeon.rimworld.biotech">Mods/Biotech</li></V1.5>'
            "<v1.7><li>1.7</li></v1.7></loadFolders>"
        )
        self.assertEqual(
            result,
            LoadFolderList(
                None,
                (
                    LoadFolder("", {}),
                    LoadFolder("1.5", {}),
                    LoadFolder("Mods/Biotech", {"IfModActive": "ludeon.rimworld.biotech"}),
                ),
                LoadFolderSource.LOAD_FOLDERS_XML,
            ),
        )

    def test_keeps_an_empty_game_version_list(self) -> None:
        # The empty v1.6 list is the newest list up to 1.6, so the game loads no folder and skips the default list.
        result = list_load_folders_of("<loadFolders><v1.6 /><default><li>Common</li></default></loadFolders>")
        self.assertEqual(result, LoadFolderList(None, (), LoadFolderSource.LOAD_FOLDERS_XML))

    def test_lists_the_root_and_the_version_folder_without_load_folders_xml(self) -> None:
        self.assertEqual(
            list_load_folders(MODS / "1000000002"),
            LoadFolderList(MODS / "1000000002", (LoadFolder("", {}), LoadFolder("1.6", {})), LoadFolderSource.DEFAULT),
        )

    def test_takes_the_newest_older_version_folder_and_common(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            mod_dir = Path(temp)
            for name in ("1.4", "1.5", "1.7", "Common", "Textures"):
                (mod_dir / name).mkdir()
            result = list_load_folders(mod_dir)
        self.assertEqual(
            result,
            LoadFolderList(
                mod_dir,
                (LoadFolder("", {}), LoadFolder("Common", {}), LoadFolder("1.5", {})),
                LoadFolderSource.DEFAULT,
            ),
        )

    def test_reports_a_broken_load_folders_xml(self) -> None:
        result = list_load_folders_of("<loadFolders><v1.6><li>/</li></loadFolders>")
        self.assertTrue(result.parse_error.startswith("mismatched tag"))
        self.assertEqual(
            dataclasses.replace(result, parse_error=None),
            LoadFolderList(None, (LoadFolder("", {}),), LoadFolderSource.LOAD_FOLDERS_XML_BROKEN),
        )

    def test_decides_which_conditional_folders_are_active(self) -> None:
        folders = [
            LoadFolder("Always", {}),
            LoadFolder("AnyOf", {"IfModActive": "Ludeon.RimWorld.Biotech, fixture.other_steam"}),
            LoadFolder("AllOf", {"IfModActiveAll": "ludeon.rimworld.biotech,fixture.other"}),
            LoadFolder("NoneOf", {"IfModNotActive": "fixture.other"}),
        ]
        active_sets = [set(), {"ludeon.rimworld.biotech"}, {"ludeon.rimworld.biotech", "fixture.other"}]
        self.assertEqual(
            [[folder.is_active(active) for folder in folders] for active in active_sets],
            [
                [True, False, False, True],
                [True, True, False, True],
                [True, True, True, False],
            ],
        )


class ProfileAndIndexTest(unittest.TestCase):
    def test_parses_the_profile_file(self) -> None:
        self.assertEqual(
            read_profile(PROFILES / "selection.txt"),
            ["1000000001", "1000000003", "fixture.pack.de", "fixture.patches", "missing.mod"],
        )

    def test_parses_the_official_package_ids_file(self) -> None:
        self.assertEqual(
            (CORE_PACKAGE_ID, DLC_PACKAGE_IDS, OFFICIAL_PACKAGE_IDS),
            (
                "ludeon.rimworld",
                (
                    "ludeon.rimworld.royalty",
                    "ludeon.rimworld.ideology",
                    "ludeon.rimworld.biotech",
                    "ludeon.rimworld.anomaly",
                    "ludeon.rimworld.odyssey",
                ),
                frozenset(
                    {
                        "ludeon.rimworld",
                        "ludeon.rimworld.royalty",
                        "ludeon.rimworld.ideology",
                        "ludeon.rimworld.biotech",
                        "ludeon.rimworld.anomaly",
                        "ludeon.rimworld.odyssey",
                    }
                ),
            ),
        )

    def test_parses_the_mod_index_of_lab_common(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            index_file = Path(temp) / "mod_index.json"
            index_file.write_text(json.dumps({"Fixture.RealRuins": "D:\\mods\\1000000002"}), encoding="utf-8-sig")
            self.assertEqual(read_mod_index(index_file), {"fixture.realruins": Path("D:\\mods\\1000000002")})


class ModCopyRankTest(unittest.TestCase):
    def test_prefers_the_own_mods_copy_then_game_version_support_then_the_newer_id(self) -> None:
        ranks = [
            ModCopyRank(False, False, 3000000000),
            ModCopyRank(False, True, 1000000000),
            ModCopyRank(False, True, 2000000000),
            ModCopyRank(True, False, 0),
        ]
        self.assertEqual(sorted(reversed(ranks)), ranks)

    def test_ranks_a_mod_folder(self) -> None:
        about = ModAbout.read(MODS / "1000000002")
        self.assertEqual(
            ModCopyRank.from_mod_folder(about, MODS / "1000000002", is_in_own_mods_dir=False),
            ModCopyRank(False, True, 1000000002),
        )


if __name__ == "__main__":
    unittest.main()
