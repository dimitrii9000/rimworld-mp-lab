import json
import tempfile
import unittest
from pathlib import Path

from support import MODS, capture_output

# isort: split
import analyze_mods
import report_analysis
from analyze_mods import CommunityCompatRow


class AnalyzeModsTest(unittest.TestCase):
    def test_parses_the_mod_folders(self) -> None:
        compat = {"1000000005": CommunityCompatRow(workshopId="1000000005", status="works")}
        records = analyze_mods.analyze_mods(
            ["1000000003", "1000000005", "1000000009"], [MODS], compat, {"fixture.ruinsaddon"}
        )
        for record in records:
            record.pop("dir", None)
        broken_xml_error = records[0]["xmlErrors"].pop()
        self.assertTrue(broken_xml_error.startswith(f"{Path('Defs') / 'Broken.xml'}: mismatched tag"))
        self.assertEqual(
            records,
            [
                {
                    "workshopId": "1000000003",
                    "packageId": "fixture.ruinsaddon",
                    "name": "Ruins Addon",
                    "author": "Fixture Author",
                    "supportedVersions": ["1.5"],
                    "deps": [
                        {"packageId": "fixture.realruins", "name": "Real Ruins", "url": None},
                        {"packageId": "ludeon.rimworld.biotech", "name": "Biotech", "url": None},
                    ],
                    "loadBefore": ["fixture.patches"],
                    "loadAfter": [],
                    "forceLoadBefore": [],
                    "forceLoadAfter": [],
                    "incompatibleWith": [],
                    "loadFoldersMode": "default",
                    "loadFolders": [{"path": "", "cond": {}}],
                    "dlls": [],
                    "xmlOnly": True,
                    "xmlFiles": 2,
                    "xmlErrors": [],
                    "xmlErrorCount": 1,
                    "mayRequire": ["ludeon.rimworld.ideology", "ludeon.rimworld.royalty"],
                    "hardDlcDeps": ["ludeon.rimworld.biotech"],
                    "conditionalDlcFolders": [],
                    "nativeMpApi": False,
                    "mpStatus": None,
                    "mpNotes": None,
                    "mpCompatPatch": True,
                },
                {
                    "workshopId": "1000000005",
                    "packageId": "fixture.patches",
                    "name": "Fixture Patches",
                    "author": "Fixture Author",
                    "supportedVersions": ["1.6"],
                    "deps": [],
                    "loadBefore": [],
                    "loadAfter": ["fixture.realruins"],
                    "forceLoadBefore": [],
                    "forceLoadAfter": [],
                    "incompatibleWith": ["fixture.absent"],
                    "loadFoldersMode": "LoadFolders",
                    "loadFolders": [
                        {"path": "", "cond": {}},
                        {"path": "1.6", "cond": {}},
                        {"path": "Biotech", "cond": {"IfModActive": "Ludeon.RimWorld.Biotech"}},
                    ],
                    "dlls": [
                        {
                            "file": str(Path("Biotech") / "Assemblies" / "FixturePatchesBiotech.dll"),
                            "cond": {"IfModActive": "Ludeon.RimWorld.Biotech"},
                            "size": (MODS / "1000000005" / "Biotech" / "Assemblies" / "FixturePatchesBiotech.dll")
                            .stat()
                            .st_size,
                        }
                    ],
                    "xmlOnly": False,
                    "xmlFiles": 1,
                    "xmlErrors": [],
                    "xmlErrorCount": 0,
                    "mayRequire": [],
                    "hardDlcDeps": [],
                    "conditionalDlcFolders": ["ludeon.rimworld.biotech"],
                    "nativeMpApi": True,
                    "mpStatus": "works",
                    "mpNotes": None,
                    "mpCompatPatch": False,
                },
                {"workshopId": "1000000009", "error": "not downloaded"},
            ],
        )

    def test_prints_the_report_table(self) -> None:
        records = analyze_mods.analyze_mods(["1000000003", "1000000005", "1000000009"], [MODS], {}, set())
        with tempfile.TemporaryDirectory() as temp:
            analysis = Path(temp) / "analysis.json"
            analysis.write_text(json.dumps(records), encoding="utf-8")
            printed = capture_output(report_analysis.main, [str(analysis), "fixture"])
        self.assertEqual(
            printed,
            [
                "!! 1000000009 not downloaded",
                f"- | NATIVE | 1000000005 | {'fixture.patches':45} | {'Fixture Patches':42} | ",
                f"- | XML    | 1000000003 | {'fixture.ruinsaddon':45} | {'Ruins Addon':42} | "
                "NO-1.6-TAG XMLERR1 MISSINGDEP:fixture.realruins DLC:biotech",
            ],
        )


if __name__ == "__main__":
    unittest.main()
