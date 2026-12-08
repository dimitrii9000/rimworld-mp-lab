"""Static analyzer for a set of RimWorld mods, for the game version set in mod_meta.py (shown below).

Reads each mod's About.xml, LoadFolders.xml, assemblies and XML files as data. It runs no mod code.
ids_file: one Workshop id per line. The tool ignores the text after the id and skips a line that doesn't
start with a digit. It looks up each id as <mods root>/<id> and takes the first root that has it.
Output JSON: one ModAnalysis record per mod (see the class). report_analysis.py prints it as a table.

Optional inputs:
  --compat FILE        JSON list of {"workshopId", "status", "notes"}: your Multiplayer compatibility list
                       (for example exported from the community compatibility sheet). Fills mpStatus / mpNotes.
  --mpcompat-ids FILE  JSON list of packageIds that the Multiplayer Compatibility mod patches. Fills mpCompatPatch.

Examples:
  python -X utf8 analyze_mods.py ids.txt analysis.json --mods-root D:\\Steam\\steamapps\\workshop\\content\\294100
  python -X utf8 analyze_mods.py ids.txt analysis.json --mods-root D:\\ws1 --mods-root D:\\ws2 --compat compat.json
"""

import argparse
import json
import re
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field
from pathlib import Path
from typing import NotRequired, TypedDict

from lab_settings import LabSettings
from mod_meta import (
    DEFS_FOLDER_NAME,
    DLC_PACKAGE_IDS,
    GAME_VERSION_HELP,
    LoadFolderList,
    ModAbout,
    list_assemblies,
    list_load_folders,
)

MAX_LISTED_XML_ERRORS = 20
# A DLL that references Multiplayer's API holds one of these names in its metadata.
MULTIPLAYER_API_MARKERS = (b"0MultiplayerAPI", b"Multiplayer.API")
MAY_REQUIRE_PATTERN = re.compile(r'MayRequire(?:AnyOf)?="([^"]+)"')
# WsFetch (lab/tools/src/WsFetch/Program.cs) reads the same ids file and splits a line at the same characters.
WORKSHOP_ID_DELIMITER_PATTERN = re.compile(r"[\s|]")


class ModDependencyRecord(TypedDict):
    """Holds one dependency of a ModAnalysis record."""

    packageId: str
    name: str | None
    url: str | None


class LoadFolderRecord(TypedDict):
    """Holds one load folder of a ModAnalysis record with its LoadFolders.xml conditions."""

    path: str
    cond: dict[str, str]


class DllRecord(TypedDict):
    """Holds one DLL of a ModAnalysis record. The file is relative to the mod folder."""

    file: str
    cond: dict[str, str]
    size: int


class CommunityCompatRow(TypedDict):
    """Holds one row of the --compat list."""

    workshopId: str
    status: str
    notes: NotRequired[str]


class ModAnalysis(TypedDict, total=False):
    """Holds one record of the output JSON. A record with "error" holds only workshopId and error."""

    workshopId: str
    dir: str
    error: str
    packageId: str | None
    name: str | None
    author: str
    supportedVersions: list[str]
    deps: list[ModDependencyRecord]
    loadBefore: list[str]
    loadAfter: list[str]
    forceLoadBefore: list[str]
    forceLoadAfter: list[str]
    incompatibleWith: list[str]
    loadFoldersMode: str
    loadFolders: list[LoadFolderRecord]
    dlls: list[DllRecord]
    xmlOnly: bool
    xmlFiles: int
    xmlErrors: list[str]
    xmlErrorCount: int
    mayRequire: list[str]
    hardDlcDeps: list[str]
    conditionalDlcFolders: list[str]
    nativeMpApi: bool
    mpStatus: str | None
    mpNotes: str | None
    mpCompatPatch: bool


@dataclass
class ContentScan:
    """Holds the DLLs and the XML statistics of the load folders of one mod."""

    dlls: list[DllRecord] = field(default_factory=list)
    xml_file_count: int = 0
    xml_errors: list[str] = field(default_factory=list)
    may_require: set[str] = field(default_factory=set)

    @classmethod
    def scan(cls, load_folders: LoadFolderList) -> "ContentScan":
        """Returns the DLLs and the XML statistics of every load folder."""
        mod_dir = load_folders.mod_dir
        content = cls()
        seen: set[Path] = set()
        for folder, path in load_folders.resolve():
            if not path.is_dir():
                continue
            for dll in list_assemblies(path):
                content.dlls.append(
                    {"file": str(dll.relative_to(mod_dir)), "cond": dict(folder.conditions), "size": dll.stat().st_size}
                )
            xml_files = [
                file
                for content_dir in (DEFS_FOLDER_NAME, "Patches")
                for file in sorted((path / content_dir).rglob("*.xml"))
            ]
            # LoadFolders.xml can list one folder twice. Each file counts once.
            for xml_file in (file for file in xml_files if file not in seen):
                seen.add(xml_file)
                content.add_xml_file(xml_file, mod_dir)
        return content

    def add_xml_file(self, xml_file: Path, mod_dir: Path) -> None:
        """Counts one Defs or Patches file, records a parse error, and collects its MayRequire ids."""
        raw = xml_file.read_bytes()
        self.xml_file_count += 1
        try:
            ET.fromstring(raw)
        except ET.ParseError as error:
            self.xml_errors.append(f"{xml_file.relative_to(mod_dir)}: {error}")
            return
        for match in MAY_REQUIRE_PATTERN.finditer(raw.decode("utf-8", "ignore")):
            self.may_require.update(
                package_id.lower() for package_id in re.split(r"[,\s]+", match.group(1)) if package_id
            )


def describe_about(about: ModAbout) -> ModAnalysis:
    """Returns the About.xml part of the record."""
    return {
        "packageId": about.package_id,
        "name": about.name,
        "author": ",".join(about.authors),
        "supportedVersions": list(about.supported_versions),
        "deps": [
            {"packageId": dependency.package_id, "name": dependency.display_name, "url": dependency.workshop_url}
            for dependency in about.dependencies
        ],
        "loadBefore": list(about.load_before),
        "loadAfter": list(about.load_after),
        "forceLoadBefore": list(about.force_load_before),
        "forceLoadAfter": list(about.force_load_after),
        "incompatibleWith": list(about.incompatible_with),
    }


def has_multiplayer_api_reference(mod_dir: Path, dlls: list[DllRecord]) -> bool:
    """Returns True when a DLL of the mod references Multiplayer's API."""
    for dll in dlls:
        content = (mod_dir / dll["file"]).read_bytes()
        if any(marker in content for marker in MULTIPLAYER_API_MARKERS):
            return True
    return False


def scan_mod(mod_dir: Path, workshop_id: str) -> ModAnalysis:
    """Returns the analysis record of one mod folder."""
    record: ModAnalysis = {"workshopId": workshop_id, "dir": str(mod_dir)}
    try:
        about = ModAbout.read(mod_dir)
    except FileNotFoundError:
        record["error"] = "no About.xml"
        return record
    except ET.ParseError as error:
        record["error"] = f"About.xml parse error: {error}"
        return record
    record.update(describe_about(about))
    load_folders = list_load_folders(mod_dir)
    mode = load_folders.source.value
    record["loadFoldersMode"] = f"{mode}:{load_folders.parse_error}" if load_folders.parse_error else mode
    record["loadFolders"] = [{"path": folder.path, "cond": dict(folder.conditions)} for folder in load_folders.folders]
    content = ContentScan.scan(load_folders)
    record["dlls"] = content.dlls
    record["xmlOnly"] = not content.dlls
    record["xmlFiles"] = content.xml_file_count
    record["xmlErrors"] = content.xml_errors[:MAX_LISTED_XML_ERRORS]
    record["xmlErrorCount"] = len(content.xml_errors)
    record["mayRequire"] = sorted(content.may_require)
    record["hardDlcDeps"] = sorted(set(about.dependency_ids) & set(DLC_PACKAGE_IDS))
    record["conditionalDlcFolders"] = load_folders.list_conditional_dlc()
    record["nativeMpApi"] = has_multiplayer_api_reference(mod_dir, content.dlls)
    return record


def read_workshop_ids(path: Path) -> list[str]:
    """Returns the id at the start of every line that starts with a digit."""
    lines = (line.strip() for line in path.read_text(encoding="utf-8-sig").splitlines())
    return [WORKSHOP_ID_DELIMITER_PATTERN.split(line, 1)[0] for line in lines if line and line[0].isdigit()]


def find_mod_dir(roots: list[Path], workshop_id: str) -> Path | None:
    """Returns <root>/<workshop_id> of the first root that has it."""
    return next((root / workshop_id for root in roots if (root / workshop_id).is_dir()), None)


def analyze_mods(
    workshop_ids: list[str], roots: list[Path], compat: dict[str, CommunityCompatRow], mpcompat_ids: set[str]
) -> list[ModAnalysis]:
    """Returns one record per Workshop id, in input order."""
    records: list[ModAnalysis] = []
    for workshop_id in workshop_ids:
        mod_dir = find_mod_dir(roots, workshop_id)
        if mod_dir is None:
            records.append({"workshopId": workshop_id, "error": "not downloaded"})
            continue
        record = scan_mod(mod_dir, workshop_id)
        compat_row = compat.get(workshop_id)
        record["mpStatus"] = compat_row["status"] if compat_row else None
        record["mpNotes"] = compat_row.get("notes") if compat_row else None
        record["mpCompatPatch"] = record.get("packageId") in mpcompat_ids
        records.append(record)
    return records


def read_community_compat_rows(path: Path) -> dict[str, CommunityCompatRow]:
    """Returns the rows of a --compat list by Workshop id. A JSON number id becomes text."""
    rows: list[CommunityCompatRow] = json.loads(path.read_text(encoding="utf-8-sig"))
    return {str(row["workshopId"]): row for row in rows}


def main(argv: list[str] | None = None, settings: LabSettings | None = None) -> None:
    """Writes the analysis JSON. The settings default to the environment."""
    parser = argparse.ArgumentParser(
        description=__doc__, epilog=GAME_VERSION_HELP, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("ids_file", type=Path, help="text file with one Workshop id per line")
    parser.add_argument("out_json", type=Path, help="output JSON file")
    parser.add_argument(
        "--mods-root",
        type=Path,
        action="append",
        default=[],
        help="folder with <workshopId> mod folders, repeatable. Default: MPLAB_WORKSHOP and MPLAB_STEAMCMD_WORKSHOP, "
        "when the folder exists (build_profile.py --help lists their defaults)",
    )
    parser.add_argument("--compat", type=Path, help="Multiplayer compatibility list")
    parser.add_argument("--mpcompat-ids", type=Path, help="packageIds of Multiplayer Compatibility")
    args = parser.parse_args(argv)
    if settings is None:
        settings = LabSettings.from_environment()
    roots = args.mods_root or list(settings.workshop_dirs)
    if not roots:
        parser.error(
            "--mods-root is required when the folders of MPLAB_WORKSHOP and MPLAB_STEAMCMD_WORKSHOP do not exist"
        )
    compat = read_community_compat_rows(args.compat) if args.compat else {}
    mpcompat_ids = set()
    if args.mpcompat_ids:
        mpcompat_ids = {
            package_id.lower() for package_id in json.loads(args.mpcompat_ids.read_text(encoding="utf-8-sig"))
        }
    records = analyze_mods(read_workshop_ids(args.ids_file), roots, compat, mpcompat_ids)
    args.out_json.write_text(json.dumps(records, ensure_ascii=False, indent=1), encoding="utf-8")
    print("analyzed", len(records))


if __name__ == "__main__":
    main()
