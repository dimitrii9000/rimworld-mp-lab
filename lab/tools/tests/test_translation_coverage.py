import contextlib
import io
import unittest

from support import MODS, capture_output

# isort: split
import translation_coverage


class TranslationCoverageTest(unittest.TestCase):
    def test_counts_keyed_and_def_injected_coverage(self) -> None:
        self.assertEqual(
            capture_output(
                translation_coverage.main, [str(MODS / "1000000005"), str(MODS / "1000000004"), "--lang", "German"]
            ),
            [
                "Keyed: english=3 german=3 covered=2 (67%) obsolete_in_translation=1",
                "Defs with label: 2. DefInjected defs in translation: 1. covered=1 (50%)",
            ],
        )

    def test_requires_the_language(self) -> None:
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            translation_coverage.main([str(MODS / "1000000005"), str(MODS / "1000000004")])


if __name__ == "__main__":
    unittest.main()
