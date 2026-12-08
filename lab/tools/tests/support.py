"""Shared setup of the tests of lab/tools. Every test module imports it before the tools.

"python -m unittest discover -s lab/tools/tests" puts only this folder on sys.path. The tools import each
other from lab/tools, so this module puts lab/tools on sys.path too.
"""

import contextlib
import io
import os
import shutil
import subprocess
import sys
from collections.abc import Callable, Mapping
from pathlib import Path

TOOLS_DIR = Path(__file__).resolve().parents[1]
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

from lab_settings import LabSettings  # noqa: E402  (needs lab/tools on sys.path)

FIXTURES = Path(__file__).resolve().parent / "fixtures"
MODS = FIXTURES / "mods"
PROFILES = FIXTURES / "profiles"
CONFIG_EXAMPLE = TOOLS_DIR.parent / "config.example.ps1"
LAB_COMMON = TOOLS_DIR / "LabCommon.ps1"
# None on a PC without Windows PowerShell. The tests that run LabCommon.ps1 skip there.
POWERSHELL = shutil.which("powershell.exe")
POWERSHELL_TIMEOUT_SECONDS = 120
# Settings without any lab folder. LabSettings.from_environment({}) can hold the Steam Workshop folder of the test PC.
NO_LAB_SETTINGS = LabSettings(mod_index_and_saves_dir=None, workshop_dirs=(), own_mods_dir=None, manual_mods_dir=None)
# The mod index (packageId -> folder) of the fixture mods, as Update-LabModIndex writes it.
FIXTURE_FOLDER_BY_PACKAGE_ID = {
    "brrainz.harmony": MODS / "1000000001",
    "fixture.realruins": MODS / "1000000002",
    "fixture.ruinsaddon": MODS / "1000000003",
    "fixture.pack.de": MODS / "1000000004",
    "fixture.patches": MODS / "1000000005",
}


def capture_output(main: Callable[[list[str]], None], arguments: list[str]) -> list[str]:
    """Runs a tool main and returns the printed lines."""
    printed = io.StringIO()
    with contextlib.redirect_stdout(printed):
        main(arguments)
    return printed.getvalue().splitlines()


def quote_powershell_text(text: str) -> str:
    """Returns the text as a PowerShell string literal. Example: it's -> 'it''s'."""
    return "'" + text.replace("'", "''") + "'"


def build_lab_common_environment(settings: Mapping[str, str]) -> dict[str, str]:
    """Returns the environment of this process without its MPLAB_ variables, plus config.example.ps1 and the settings.

    So a lab setting of the test PC cannot change what LabCommon.ps1 loads.
    """
    environment = {name: value for name, value in os.environ.items() if not name.upper().startswith("MPLAB_")}
    return {**environment, "MPLAB_CONFIG": str(CONFIG_EXAMPLE), **settings}


def run_powershell_command(command: str, environment: Mapping[str, str]) -> subprocess.CompletedProcess[str]:
    # The lab paths can hold non-ASCII letters. Without this line, PowerShell writes them in the OEM code page.
    utf8_command = "[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false; " + command
    # The default policy of Windows refuses a script file. -ExecutionPolicy Bypass changes it for this one process.
    return subprocess.run(
        [POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", utf8_command],
        env=environment,
        capture_output=True,
        text=True,
        encoding="utf-8",
        timeout=POWERSHELL_TIMEOUT_SECONDS,
        check=False,
    )
