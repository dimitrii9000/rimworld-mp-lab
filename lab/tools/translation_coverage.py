"""Measure the translation coverage of one mod: Keyed strings and DefInjected defs.

Compares the mod's English Keyed keys with the target language's Keyed keys in the translation mod and in the
mod itself. Also compares the mod's labeled Defs with the translation mod's DefInjected defs.
It reads only the load folders for the game version set in mod_meta.py (shown below), and it takes every
IfModActive condition as true.
Prints two lines: Keyed coverage (with keys only in the translation: "obsolete") and Def coverage.

--lang is a regular expression that must match the start of the language folder name, for example
"German" for "German (Deutsch)".

Examples:
  python -X utf8 translation_coverage.py <mod folder> <translation mod folder> --lang German
"""

import argparse
import re
import xml.etree.ElementTree as ET
from collections.abc import Iterator
from pathlib import Path

from mod_meta import DEFS_FOLDER_NAME, GAME_VERSION_HELP, LANGUAGES_FOLDER_NAME, list_load_folders

# RimWorld keeps the base text of every mod in this language folder.
SOURCE_LANGUAGE_PATTERN = "English"


def list_language_dirs(mod_dir: Path, language_pattern: str) -> list[Path]:
    """Returns the Languages/<language> folders whose name starts with a match of the pattern."""
    return [
        language_dir
        for content_dir in list_load_folders(mod_dir).list_existing_paths()
        if (content_dir / LANGUAGES_FOLDER_NAME).is_dir()
        for language_dir in sorted((content_dir / LANGUAGES_FOLDER_NAME).iterdir())
        if language_dir.is_dir() and re.match(language_pattern, language_dir.name, re.IGNORECASE)
    ]


def list_language_xml_files(mod_dir: Path, language_pattern: str, subfolder: str) -> list[Path]:
    """Returns the XML files under Languages/<language>/<subfolder> of every matching language folder."""
    return [
        file
        for language_dir in list_language_dirs(mod_dir, language_pattern)
        for file in sorted((language_dir / subfolder).rglob("*.xml"))
    ]


def iterate_xml_roots(xml_files: list[Path]) -> Iterator[ET.Element]:
    """Yields the root element of each file. A file that does not parse is reported and skipped."""
    for xml_file in xml_files:
        try:
            yield ET.fromstring(xml_file.read_bytes())
        except ET.ParseError as error:
            print("parse error", xml_file, error)


def collect_keyed_keys(mod_dir: Path, language_pattern: str) -> set[str]:
    """Returns the Keyed keys of one language of a mod."""
    xml_files = list_language_xml_files(mod_dir, language_pattern, "Keyed")
    return {element.tag for root in iterate_xml_roots(xml_files) for element in root}


def collect_injected_def_names(mod_dir: Path, language_pattern: str) -> set[str]:
    """Returns the defNames that the DefInjected files of one language translate."""
    xml_files = list_language_xml_files(mod_dir, language_pattern, "DefInjected")
    return {element.tag.split(".")[0] for root in iterate_xml_roots(xml_files) for element in root}


def collect_labelled_def_names(mod_dir: Path) -> set[str]:
    """Returns the defNames of the Defs of a mod that have a label."""
    xml_files = [
        file
        for content_dir in list_load_folders(mod_dir).list_existing_paths()
        for file in sorted((content_dir / DEFS_FOLDER_NAME).rglob("*.xml"))
    ]
    return {
        def_name
        for root in iterate_xml_roots(xml_files)
        for element in root
        if (def_name := element.findtext("defName")) and element.find("label") is not None
    }


def format_share(part: int, whole: int) -> str:
    """Returns part/whole as a whole percent. An empty whole gives 0%."""
    return f"{100 * part / max(1, whole):.0f}%"


def main(argv: list[str] | None = None) -> None:
    """Prints the Keyed line and the Def line."""
    parser = argparse.ArgumentParser(
        description=__doc__, epilog=GAME_VERSION_HELP, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("mod_dir", type=Path, help="mod folder")
    parser.add_argument("translation_dir", type=Path, help="translation mod folder")
    parser.add_argument("--lang", required=True, help="target language folder pattern")
    args = parser.parse_args(argv)
    source_keys = collect_keyed_keys(args.mod_dir, SOURCE_LANGUAGE_PATTERN)
    target_keys = collect_keyed_keys(args.translation_dir, args.lang) | collect_keyed_keys(args.mod_dir, args.lang)
    covered_keys = source_keys & target_keys
    obsolete_keys = target_keys - source_keys
    print(
        f"Keyed: english={len(source_keys)} {args.lang.lower()}={len(target_keys)} covered={len(covered_keys)} "
        f"({format_share(len(covered_keys), len(source_keys))}) obsolete_in_translation={len(obsolete_keys)}"
    )
    labelled_defs = collect_labelled_def_names(args.mod_dir)
    injected_defs = collect_injected_def_names(args.translation_dir, args.lang)
    covered_defs = labelled_defs & injected_defs
    print(
        f"Defs with label: {len(labelled_defs)}. DefInjected defs in translation: {len(injected_defs)}. "
        f"covered={len(covered_defs)} ({format_share(len(covered_defs), len(labelled_defs))})"
    )


if __name__ == "__main__":
    main()
