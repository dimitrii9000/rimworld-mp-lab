import json
import tempfile
import unittest
from pathlib import Path

from support import MODS

# isort: split
from build_profile import DEFAULT_TRANSLATION_MOD_NAME_PATTERN
from load_order import CommunityRule, LoadOrderBuilder, read_community_rules
from mod_catalog import ModCatalog, ModSelection


def select_fixture_mods(package_ids: tuple[str, ...]) -> ModSelection:
    """Returns a selection of fixture mods with no official content."""
    catalog = ModCatalog.scan([MODS], None, [], DEFAULT_TRANSLATION_MOD_NAME_PATTERN)
    selection, problems = ModSelection.resolve(package_ids, catalog, ())
    assert problems == [], problems
    return selection


class LoadOrderBuilderTest(unittest.TestCase):
    def test_reports_one_cycle(self) -> None:
        selection = select_fixture_mods(("fixture.realruins", "fixture.patches"))
        rules = {"fixture.realruins": CommunityRule(load_after=frozenset({"fixture.patches"}))}
        self.assertEqual(
            LoadOrderBuilder(selection, rules, frozenset()).order(),
            (
                ["fixture.patches", "fixture.realruins"],
                ["CYCLE: fixture.patches -> fixture.realruins -> fixture.patches (blocked 2)"],
            ),
        )

    def test_loads_the_load_last_mod_and_the_translation_after_a_bottom_mod(self) -> None:
        # Real Ruins has loadBottom. The load-last mod and the translation still load after it, without a CYCLE.
        selection = select_fixture_mods(("brrainz.harmony", "fixture.realruins", "fixture.patches", "fixture.pack.de"))
        rules = {"fixture.realruins": CommunityRule(is_load_bottom=True)}
        self.assertEqual(
            LoadOrderBuilder(selection, rules, frozenset({"fixture.patches"})).order(),
            (["brrainz.harmony", "fixture.realruins", "fixture.patches", "fixture.pack.de"], []),
        )


class CommunityRulesTest(unittest.TestCase):
    def test_parses_the_community_rules_file(self) -> None:
        raw_rules = {
            "rules": {
                "Fixture.RealRuins": {"loadAfter": {"Fixture.Patches": {"name": ["Fixture Patches"]}}},
                "fixture.patches": {"loadBefore": {"fixture.pack.de": {}}, "loadBottom": {"value": True}},
            }
        }
        with tempfile.TemporaryDirectory() as temp:
            rules_file = Path(temp) / "communityRules.json"
            rules_file.write_text(json.dumps(raw_rules), encoding="utf-8")
            rules = read_community_rules(rules_file)
        self.assertEqual(
            rules,
            {
                "fixture.realruins": CommunityRule(load_after=frozenset({"fixture.patches"})),
                "fixture.patches": CommunityRule(load_before=frozenset({"fixture.pack.de"}), is_load_bottom=True),
            },
        )


if __name__ == "__main__":
    unittest.main()
