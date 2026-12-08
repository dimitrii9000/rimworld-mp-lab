"""Make a bisect profile: base mods + a slice of candidate mods, ordered by build_profile.py.

The candidates are the mods in the full profile that aren't in the base profile and aren't Core or a DLC, in
full-profile order. You pick a slice of them with start (inclusive, counting from 0) and end (exclusive).
build_profile.py orders the result and adds missing dependencies. It gets the full profile's DLC as --dlc, plus
every extra argument given after "--" (mod roots, rules). This tool prints build_profile.py's report (NOT FOUND,
REQUIRES DLC, CYCLE and the rest) and keeps the selection as <out>.selection.txt.
Use it to find which mod causes a desync: run Run-LabTest.ps1 on each half, then split again.
Profile entries are packageIds. --drop takes packageIds too.

Examples (D:\\ws is a folder with one <workshopId> folder per mod):
  python -X utf8 bisect_make.py full.txt base.txt 0 40 bis_A.txt -- --mods-root D:\\ws
  python -X utf8 bisect_make.py full.txt base.txt 40 80 bis_B.txt --drop some.mod.id -- --mods-root D:\\ws
"""

import argparse
import sys
from pathlib import Path

import build_profile
from lab_settings import LabSettings
from mod_meta import DLC_PACKAGE_IDS, OFFICIAL_PACKAGE_IDS, read_profile, shorten_dlc_package_id

PASSTHROUGH_SEPARATOR = "--"


def split_passthrough_arguments(argv: list[str]) -> tuple[list[str], list[str]]:
    """Returns the arguments of this tool and the arguments after "--" for build_profile.py."""
    if PASSTHROUGH_SEPARATOR not in argv:
        return argv, []
    index = argv.index(PASSTHROUGH_SEPARATOR)
    return argv[:index], argv[index + 1 :]


def list_bisect_candidates(full_profile: list[str], base_profile: list[str]) -> list[str]:
    """Returns the mods of the full profile that the base lacks, without official content, in full order."""
    base = set(base_profile)
    return [
        package_id for package_id in full_profile if package_id not in base and package_id not in OFFICIAL_PACKAGE_IDS
    ]


def build_dlc_argument(full_profile: list[str]) -> str:
    """Returns the --dlc value of build_profile.py for the DLC that the full profile lists."""
    names = [shorten_dlc_package_id(package_id) for package_id in DLC_PACKAGE_IDS if package_id in full_profile]
    return ",".join(names) if names else build_profile.NO_DLC_ARGUMENT


def build_selection(base_profile: list[str], candidate_slice: list[str]) -> list[str]:
    """Returns the selection for build_profile.py: the base mods, then the slice."""
    return [package_id for package_id in base_profile if package_id not in OFFICIAL_PACKAGE_IDS] + candidate_slice


def main(argv: list[str] | None = None, settings: LabSettings | None = None) -> None:
    """Writes the bisect profile and prints the report of build_profile.py. The settings go to build_profile.py."""
    own_arguments, build_profile_arguments = split_passthrough_arguments(sys.argv[1:] if argv is None else argv)
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("full", type=Path, help="full profile")
    parser.add_argument("base", type=Path, help="base profile (always included)")
    parser.add_argument("start", type=int, help="first candidate index (inclusive)")
    parser.add_argument("end", type=int, help="last candidate index (exclusive)")
    parser.add_argument("out", type=Path, help="output profile")
    parser.add_argument("--drop", action="append", default=[], help="packageId to remove from the result (repeatable)")
    args = parser.parse_args(own_arguments)
    full_profile, base_profile = read_profile(args.full), read_profile(args.base)
    candidates = list_bisect_candidates(full_profile, base_profile)
    candidate_slice = candidates[args.start : args.end]
    selection_file = args.out.with_name(args.out.name + ".selection.txt")
    selection_file.write_text("\n".join(build_selection(base_profile, candidate_slice)) + "\n", encoding="utf-8")

    # The --dlc of the full profile goes first, so that a --dlc after "--" replaces it.
    build_profile_argv = [
        str(selection_file),
        str(args.out),
        "--dlc",
        build_dlc_argument(full_profile),
        *build_profile_arguments,
    ]
    build_profile.main(build_profile_argv, settings)
    dropped = {package_id.lower() for package_id in args.drop}
    profile = [package_id for package_id in read_profile(args.out) if package_id not in dropped]
    args.out.write_text("\n".join(profile) + "\n", encoding="utf-8")
    print(f"candidates={len(candidates)} slice[{args.start}:{args.end}] -> {len(profile)} mods in profile")
    print("slice:", ", ".join(candidate_slice))


if __name__ == "__main__":
    main()
