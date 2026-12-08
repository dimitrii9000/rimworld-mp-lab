"""List the assemblies that the game loads for a profile, for the game version set in mod_meta.py (shown below).

LoadFolders.xml conditions (IfModActive and the others) are checked against the mods in the profile.
Output file: one line per DLL, "<packageId><TAB><dll path>", in profile order. ApiCheck.exe reads this format.
Mod folders come from mod_index.json (see check_order.py).

Examples:
  python -X utf8 list_profile_dlls.py ..\\profiles\\mypack.txt dlls.txt --index D:\\RimWorldLab\\data\\mod_index.json
"""

import argparse
from pathlib import Path

from lab_settings import LabSettings
from mod_meta import GAME_VERSION_HELP, list_assemblies, list_load_folders, read_mod_index, read_profile


def list_profile_assemblies(profile: list[str], mod_index: dict[str, Path]) -> list[tuple[str, Path]]:
    """Returns (packageId, DLL path) for each assembly that the game loads, in profile order."""
    active = set(profile)
    assemblies = []
    for package_id in profile:
        mod_dir = mod_index.get(package_id)
        if mod_dir is None:
            continue
        for folder, path in list_load_folders(mod_dir).resolve():
            if folder.is_active(active):
                assemblies += [(package_id, dll) for dll in list_assemblies(path)]
    return assemblies


def main(argv: list[str] | None = None, settings: LabSettings | None = None) -> None:
    """Writes the assembly list of one profile. The settings default to the environment."""
    if settings is None:
        settings = LabSettings.from_environment()
    parser = argparse.ArgumentParser(
        description=__doc__, epilog=GAME_VERSION_HELP, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("profile", type=Path, help="profile file: one packageId per line, in load order")
    parser.add_argument("out", type=Path, help="output text file")
    settings.add_mod_index_file_argument(parser)
    args = parser.parse_args(argv)
    assemblies = list_profile_assemblies(read_profile(args.profile), read_mod_index(args.index))
    args.out.write_text("\n".join(f"{package_id}\t{dll}" for package_id, dll in assemblies), encoding="utf-8")
    print(len(assemblies), "assemblies")


if __name__ == "__main__":
    main()
