import json
import unittest
from typing import Any

from support import (
    CONFIG_EXAMPLE,
    LAB_COMMON,
    POWERSHELL,
    build_lab_common_environment,
    quote_powershell_text,
    run_powershell_command,
)

TIMEOUT_SETTING = "MPLAB_HOST_START_TIMEOUT_MINUTES"
VALID_MINUTES_BY_TEXT = {"15": 15.0, "2.5": 2.5}
# '' is the text of a setting that the configuration file does not set.
INVALID_TEXTS = ("0", "-3", "NaN", "abc", "Infinity", "")


def build_timeout_error(text: str) -> str:
    """Returns the error of ConvertTo-LabPositiveNumber for the timeout text, with config.example.ps1 loaded."""
    return (
        f"{TIMEOUT_SETTING} must be a positive number, not '{text}'. Set it in the environment or in {CONFIG_EXAMPLE}."
    )


def load_lab_common(timeout_text: str | None, command: str) -> Any:
    """Dot-sources LabCommon.ps1 with config.example.ps1 and the timeout text (None: unset), then runs the command.

    Returns the JSON that the command prints, or {"loadError": <message>} when the dot-source throws.
    """
    settings = {} if timeout_text is None else {TIMEOUT_SETTING: timeout_text}
    result = run_powershell_command(
        f"try {{ . {quote_powershell_text(str(LAB_COMMON))} }}"
        " catch { ConvertTo-Json @{ loadError = $_.Exception.Message }; exit }; " + command,
        build_lab_common_environment(settings),
    )
    if result.returncode != 0:
        raise AssertionError(f"powershell.exe exit code {result.returncode}: {result.stderr}")
    return json.loads(result.stdout)


@unittest.skipIf(POWERSHELL is None, "powershell.exe is missing")
class HostStartTimeoutTest(unittest.TestCase):
    def test_converts_positive_texts_and_rejects_the_others_with_the_setting_name(self) -> None:
        texts = ", ".join(quote_powershell_text(text) for text in (*VALID_MINUTES_BY_TEXT, *INVALID_TEXTS))
        results = load_lab_common(
            None,
            f"$results = foreach ($text in @({texts})) {{"
            f" try {{ @{{ text = $text; minutes = ConvertTo-LabPositiveNumber $text '{TIMEOUT_SETTING}' }} }}"
            " catch { @{ text = $text; error = $_.Exception.Message } } }; ConvertTo-Json @($results)",
        )
        self.assertEqual(
            results,
            [{"text": text, "minutes": minutes} for text, minutes in VALID_MINUTES_BY_TEXT.items()]
            + [{"text": text, "error": build_timeout_error(text)} for text in INVALID_TEXTS],
        )

    def test_stops_the_load_when_the_setting_is_zero(self) -> None:
        loaded = load_lab_common("0", "ConvertTo-Json @{ minutes = $LabHostStartTimeoutMinutes }")
        self.assertEqual(loaded, {"loadError": build_timeout_error("0")})


if __name__ == "__main__":
    unittest.main()
