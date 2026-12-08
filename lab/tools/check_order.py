"""Check a lab profile against the ordering rules in every mod's About.xml.

Checks loadAfter / loadBefore / modDependencies (with their ...ByVersion variants for the game version) and
incompatibleWith. It only reports problems and never changes the profile.
Mod folders come from mod_index.json (packageId -> folder). Update-LabModIndex in LabCommon.ps1 writes it.

Output lines: "ORDER: <mod> must load after|before <other>", "MISSING DEP: <mod> needs <dep>",
"INCOMPATIBLE: <a> vs <b>", "NO DIR: <mod>" (not in the index), "BAD ABOUT: <mod> <error>",
and a final "<n> mods, <k> problems".

Examples:
  python -X utf8 check_order.py ..\\profiles\\mypack.txt --index D:\\RimWorldLab\\data\\mod_index.json
  $env:MPLAB_ROOT = 'D:\\RimWorldLab'; python -X utf8 check_order.py ..\\profiles\\mypack.txt
"""

import argparse
import xml.etree.ElementTree as ET
from pathlib import Path

from lab_settings import LabSettings
from mod_meta import OFFICIAL_PACKAGE_IDS, ModAbout, read_mod_index, read_profile


def check_mod_order(package_id: str, about: ModAbout, positions: dict[str, int]) -> list[str]:
    """Returns the ORDER, MISSING DEP and INCOMPATIBLE lines of one mod of the profile."""
    position = positions[package_id]
    problems = []
    # A mod often names its dependency in loadAfter too. One ORDER line is enough.
    for other in dict.fromkeys(about.load_after + about.dependency_ids):
        if other in positions and positions[other] > position:
            problems.append(f"ORDER: {package_id} must load after {other}")
    for other in about.load_before:
        if other in positions and positions[other] < position:
            problems.append(f"ORDER: {package_id} must load before {other}")
    for dependency in about.dependency_ids:
        if dependency not in positions and dependency not in OFFICIAL_PACKAGE_IDS:
            problems.append(f"MISSING DEP: {package_id} needs {dependency}")
    for other in about.incompatible_with:
        if other in positions:
            problems.append(f"INCOMPATIBLE: {package_id} vs {other}")
    return problems


def check_profile(profile: list[str], mod_index: dict[str, Path]) -> tuple[list[str], int]:
    """Returns the report lines of a profile and the count of problems."""
    positions = {package_id: index for index, package_id in enumerate(profile)}
    lines: list[str] = []
    problem_count = 0
    for package_id in profile:
        mod_dir = mod_index.get(package_id)
        if mod_dir is None:
            if package_id not in OFFICIAL_PACKAGE_IDS:
                lines.append(f"NO DIR: {package_id}")
            continue
        try:
            about = ModAbout.read(mod_dir)
        except (OSError, ET.ParseError) as error:
            lines.append(f"BAD ABOUT: {package_id} {error}")
            continue
        problems = check_mod_order(package_id, about, positions)
        lines += problems
        problem_count += len(problems)
    return lines, problem_count


def main(argv: list[str] | None = None, settings: LabSettings | None = None) -> None:
    """Prints the report of one profile. The settings default to the environment."""
    if settings is None:
        settings = LabSettings.from_environment()
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("profile", type=Path, help="profile file: one packageId per line, in load order")
    settings.add_mod_index_file_argument(parser)
    args = parser.parse_args(argv)
    profile = read_profile(args.profile)
    lines, problem_count = check_profile(profile, read_mod_index(args.index))
    for line in lines:
        print(line)
    print(len(profile), "mods,", problem_count, "problems")


if __name__ == "__main__":
    main()
