"""Turn a mod selection into a load order (a lab profile).

selection.txt: lines "<workshopId or packageId>  # comment". Text after "#" is a comment.
The tool skips Core and the DLC in the selection. --dlc chooses the DLC.
Output: one packageId per line (the lab runner format). The report goes to stdout:
  NOT FOUND, BAD ABOUT, AUTO-ADDED dependency, MISSING dependency, REQUIRES DLC, INCOMPATIBLE, NOTE, CYCLE.
load_order.py describes the order rules.

A translation mod matches --translation-regex in its name or packageId, has a Languages folder and has
no Assemblies folder in any load folder. Give a pattern for your language, for example
--translation-regex "(?i)\\b(german|deutsch)\\b".

Where it looks for mods (it scans these folders and writes no mod index):
  --mods-root     a folder with one <workshopId> folder per mod. Repeat it for more folders.
                  Default: $MPLAB_WORKSHOP and $MPLAB_STEAMCMD_WORKSHOP. The tool skips a folder that doesn't exist.
                  Without the variables, it takes lab/config.example.ps1's defaults.
                  If $MPLAB_ROOT isn't set, it skips the steamcmd folder.
  --extra-root    a folder of local mods with any folder names. Repeat it for more folders.
The tool also scans the own mods folder ($MPLAB_OWN_MODS_DIR, default <$MPLAB_ROOT>\\buildmods) and the
manual mods folder ($MPLAB_MANUAL_MODS_DIR, default <$MPLAB_ROOT>\\labmods). When two folders hold one
packageId, mod_meta.ModCopyRank picks the copy.
--rules: the RimSort community rules (communityRules.json of the RimSort Community Rules Database).
  Default: communityRules.json in $MPLAB_MOD_INDEX_AND_SAVES_DIR (default <$MPLAB_ROOT>\\data), when it exists.

Examples:
  python -X utf8 build_profile.py selection.txt ..\\profiles\\mypack.txt --mods-root D:\\ws
  python -X utf8 build_profile.py selection.txt out.txt --dlc royalty,biotech --load-last mypack.compat
  python -X utf8 build_profile.py selection.txt out.txt --dlc none --rules communityRules.json
"""

import argparse
from pathlib import Path

from lab_settings import LabSettings
from load_order import LoadOrderBuilder, read_community_rules
from mod_catalog import ModCatalog, ModSelection
from mod_meta import CORE_PACKAGE_ID, DLC_PACKAGE_IDS, read_profile, shorten_dlc_package_id

DEFAULT_TRANSLATION_MOD_NAME_PATTERN = r"(?i)\b(translation|translations|localization|localisation)\b"
NO_DLC_ARGUMENT = "none"


def dlc_package_ids_by_short_name() -> dict[str, str]:
    """Returns the packageId of each DLC by its short name, in release order."""
    return {shorten_dlc_package_id(package_id): package_id for package_id in DLC_PACKAGE_IDS}


def parse_dlc_argument(value: str) -> list[str]:
    """Returns the DLC packageIds of a --dlc value: short names joined by commas, or "none"."""
    if value == NO_DLC_ARGUMENT:
        return []
    known = dlc_package_ids_by_short_name()
    names = [name.strip().lower() for name in value.split(",") if name.strip()]
    unknown = [name for name in names if name not in known]
    if unknown:
        raise argparse.ArgumentTypeError(f"unknown DLC {', '.join(unknown)}. Known: {', '.join(known)}")
    return [known[name] for name in names]


def parse_package_id_list(value: str) -> frozenset[str]:
    """Returns the lower-case packageIds of a comma-separated argument."""
    return frozenset(part.strip().lower() for part in value.split(",") if part.strip())


def build_argument_parser() -> argparse.ArgumentParser:
    """Returns the parser of the command line."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("selection", type=Path, help="selection file")
    parser.add_argument("out", type=Path, help="output profile file")
    parser.add_argument(
        "--dlc",
        type=parse_dlc_argument,
        default=list(DLC_PACKAGE_IDS),
        help=f'comma-separated DLC short names ({",".join(dlc_package_ids_by_short_name())}) or "{NO_DLC_ARGUMENT}". '
        "Default: all",
    )
    parser.add_argument("--mods-root", type=Path, action="append", default=[], help="Workshop folder")
    parser.add_argument("--extra-root", type=Path, action="append", default=[], help="folder of local mods")
    parser.add_argument("--rules", type=Path, default=None, help="communityRules.json")
    parser.add_argument(
        "--load-last",
        type=parse_package_id_list,
        default=frozenset(),
        help="comma-separated packageIds that load after all other mods except translation mods, "
        "for example your own sync-fix mod",
    )
    parser.add_argument(
        "--translation-regex",
        default=DEFAULT_TRANSLATION_MOD_NAME_PATTERN,
        help=f"name or packageId pattern of translation mods. Default: {DEFAULT_TRANSLATION_MOD_NAME_PATTERN!r}",
    )
    return parser


def main(argv: list[str] | None = None, settings: LabSettings | None = None) -> None:
    """Writes the ordered profile and prints the report. The settings default to the environment."""
    parser = build_argument_parser()
    args = parser.parse_args(argv)
    if settings is None:
        settings = LabSettings.from_environment()
    workshop_dirs = args.mods_root or list(settings.workshop_dirs)
    manual_mod_roots = args.extra_root + ([settings.manual_mods_dir] if settings.manual_mods_dir else [])
    if not workshop_dirs and not manual_mod_roots and settings.own_mods_dir is None:
        parser.error(
            "give --mods-root or --extra-root, or set MPLAB_ROOT, or set MPLAB_WORKSHOP to a folder that exists"
        )
    catalog = ModCatalog.scan(workshop_dirs, settings.own_mods_dir, manual_mod_roots, args.translation_regex)
    rules = read_community_rules(args.rules or settings.community_rules_path)

    selection, problems = ModSelection.resolve(read_profile(args.selection), catalog, {CORE_PACKAGE_ID, *args.dlc})
    problems = catalog.problems + problems + selection.add_missing_dependencies(catalog)
    problems += selection.list_incompatibilities()
    order, order_problems = LoadOrderBuilder(selection, rules, args.load_last).order()

    args.out.write_text("".join(package_id + "\n" for package_id in order), encoding="utf-8")
    print(f"{len(order)} mods ordered -> {args.out}")
    for problem in problems + order_problems:
        print(problem)


if __name__ == "__main__":
    main()
