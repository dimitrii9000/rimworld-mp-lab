"""Reads the metadata of RimWorld mods for the lab tools: About.xml, load folders and profile files.

Every tool that needs a packageId, a dependency, a load folder or the official content imports it
from here. The game version that the tools check is GAME_VERSION.
"""

import json
import re
import xml.etree.ElementTree as ET
from collections.abc import Mapping
from dataclasses import dataclass
from enum import Enum
from pathlib import Path
from typing import ClassVar

GAME_VERSION = "1.6"
GAME_VERSION_TAG = "v" + GAME_VERSION
# The last line of the --help of each tool that reads version-specific folders, so the help shows the real value.
GAME_VERSION_HELP = f"Game version: {GAME_VERSION} (set in mod_meta.py)."
VERSION_PATTERN = re.compile(r"\d+\.\d+")
PROFILE_COMMENT_MARK = "#"


def read_profile(path: Path) -> list[str]:
    """Returns the lower-case entries of a profile or selection file, in file order.

    Each line holds one packageId or Workshop id. Text after "#" is a comment. Blank lines are skipped.
    Read-LabProfile in LabCommon.ps1 reads the same format.
    """
    entries = []
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        entry = line.split(PROFILE_COMMENT_MARK, 1)[0].strip().lower()
        if entry:
            entries.append(entry)
    return entries


# The official content in the profile format: Core first, then the DLC in release order.
_OFFICIAL_PACKAGE_ID_LIST = read_profile(Path(__file__).resolve().parent.parent / "official_package_ids.txt")
CORE_PACKAGE_ID = _OFFICIAL_PACKAGE_ID_LIST[0]
DLC_PACKAGE_ID_PREFIX = CORE_PACKAGE_ID + "."
DLC_PACKAGE_IDS = tuple(_OFFICIAL_PACKAGE_ID_LIST[1:])
OFFICIAL_PACKAGE_IDS = frozenset(_OFFICIAL_PACKAGE_ID_LIST)

# RimWorld adds this suffix to the packageId of a Workshop mod when a local mod has the same packageId.
STEAM_DUPLICATE_SUFFIX = "_steam"

LOAD_FOLDERS_FILE_NAME = "LoadFolders.xml"
DEFAULT_LOAD_FOLDERS_TAG = "default"
ASSEMBLIES_FOLDER_NAME = "Assemblies"
LANGUAGES_FOLDER_NAME = "Languages"
DEFS_FOLDER_NAME = "Defs"


@dataclass(frozen=True)
class ModDependency:
    """Holds one <li> of modDependencies."""

    package_id: str
    display_name: str | None
    workshop_url: str | None


@dataclass(frozen=True)
class ModAbout:
    """Holds the fields of About/About.xml that the lab tools read, for GAME_VERSION.

    Every packageId is in lower case. Each list joins the plain tag and its ...ByVersion/v<GAME_VERSION> variant.
    """

    package_id: str | None
    name: str | None
    authors: tuple[str, ...]
    supported_versions: tuple[str, ...]
    dependencies: tuple[ModDependency, ...]
    load_before: tuple[str, ...]
    load_after: tuple[str, ...]
    force_load_before: tuple[str, ...]
    force_load_after: tuple[str, ...]
    incompatible_with: tuple[str, ...]

    @classmethod
    def read(cls, mod_dir: Path) -> "ModAbout":
        """Reads <mod_dir>/About/About.xml. Raises OSError or ET.ParseError for a missing or broken file."""
        about = ET.fromstring((mod_dir / "About" / "About.xml").read_bytes())
        author = _read_child_text(about, "author")
        return cls(
            package_id=_lower_or_none(_read_child_text(about, "packageId")),
            name=_read_child_text(about, "name"),
            authors=(author,) if author else _read_list_texts(about.find("authors")),
            supported_versions=_read_list_texts(about.find("supportedVersions")),
            dependencies=_read_dependencies(about),
            load_before=_read_package_ids(about, "loadBefore"),
            load_after=_read_package_ids(about, "loadAfter"),
            force_load_before=_read_package_ids(about, "forceLoadBefore"),
            force_load_after=_read_package_ids(about, "forceLoadAfter"),
            incompatible_with=_read_package_ids(about, "incompatibleWith"),
        )

    @property
    def dependency_ids(self) -> tuple[str, ...]:
        """Returns the packageIds of the dependencies, in file order."""
        return tuple(dependency.package_id for dependency in self.dependencies)

    def has_game_version_support(self) -> bool:
        """Returns True when supportedVersions lists GAME_VERSION."""
        return GAME_VERSION in self.supported_versions


def _read_child_text(element: ET.Element, tag: str) -> str | None:
    text = element.findtext(tag)
    if text is None:
        return None
    return text.strip() or None


def _lower_or_none(text: str | None) -> str | None:
    return text.lower() if text else None


def _read_list_texts(list_element: ET.Element | None) -> tuple[str, ...]:
    if list_element is None:
        return ()
    texts = ((item.text or "").strip() for item in list_element.findall("li"))
    return tuple(text for text in texts if text)


def _find_version_variant(about: ET.Element, tag: str) -> ET.Element | None:
    by_version = about.find(tag + "ByVersion")
    return by_version.find(GAME_VERSION_TAG) if by_version is not None else None


def _read_item_package_id(item: ET.Element) -> str:
    # A dependency <li> holds a <packageId> child. Its own text is then only the indentation.
    return (item.findtext("packageId") or item.text or "").strip().lower()


def _read_package_ids(about: ET.Element, tag: str) -> tuple[str, ...]:
    items = [*_list_items(about.find(tag)), *_list_items(_find_version_variant(about, tag))]
    package_ids = (_read_item_package_id(item) for item in items)
    return tuple(package_id for package_id in package_ids if package_id)


def _list_items(list_element: ET.Element | None) -> list[ET.Element]:
    return list_element.findall("li") if list_element is not None else []


def _read_dependencies(about: ET.Element) -> tuple[ModDependency, ...]:
    tag = "modDependencies"
    items = [*_list_items(about.find(tag)), *_list_items(_find_version_variant(about, tag))]
    dependencies = []
    for item in items:
        package_id = _read_item_package_id(item)
        if not package_id:
            continue
        dependencies.append(
            ModDependency(
                package_id=package_id,
                display_name=_read_child_text(item, "displayName"),
                workshop_url=_read_child_text(item, "steamWorkshopUrl"),
            )
        )
    return tuple(dependencies)


class LoadFolderSource(Enum):
    """Says where a list of load folders comes from."""

    LOAD_FOLDERS_XML = "LoadFolders"
    LOAD_FOLDERS_XML_BROKEN = "LoadFolders-parse-error"
    DEFAULT = "default"


@dataclass(frozen=True)
class LoadFolder:
    """Holds one content folder of a mod and its conditions from LoadFolders.xml."""

    IF_MOD_ACTIVE: ClassVar[str] = "IfModActive"
    IF_MOD_ACTIVE_ALL: ClassVar[str] = "IfModActiveAll"
    IF_MOD_NOT_ACTIVE: ClassVar[str] = "IfModNotActive"

    path: str
    conditions: Mapping[str, str]

    def list_condition_package_ids(self, condition: str) -> list[str]:
        """Returns the lower-case packageIds of one condition attribute, without the Steam suffix."""
        package_ids = [part.strip().lower() for part in re.split(r"[,\s]+", self.conditions.get(condition, ""))]
        return [_strip_steam_suffix(package_id) for package_id in package_ids if package_id]

    def is_active(self, active_package_ids: set[str]) -> bool:
        """Returns True when the game loads this folder with the given active mods."""
        any_of = self.list_condition_package_ids(self.IF_MOD_ACTIVE)
        all_of = self.list_condition_package_ids(self.IF_MOD_ACTIVE_ALL)
        none_of = self.list_condition_package_ids(self.IF_MOD_NOT_ACTIVE)
        if any_of and not any(package_id in active_package_ids for package_id in any_of):
            return False
        if all_of and not all(package_id in active_package_ids for package_id in all_of):
            return False
        return not any(package_id in active_package_ids for package_id in none_of)


def _strip_steam_suffix(package_id: str) -> str:
    return package_id.removesuffix(STEAM_DUPLICATE_SUFFIX)


@dataclass(frozen=True)
class LoadFolderList:
    """Holds the content folders that the game loads for a mod, and where that list comes from."""

    mod_dir: Path
    folders: tuple[LoadFolder, ...]
    source: LoadFolderSource
    parse_error: str | None = None

    def resolve(self) -> list[tuple[LoadFolder, Path]]:
        """Returns each folder with its absolute path. The root folder has the path ""."""
        return [(folder, self.mod_dir / folder.path if folder.path else self.mod_dir) for folder in self.folders]

    def list_existing_paths(self) -> list[Path]:
        """Returns the absolute paths of the folders that exist, with every condition taken as true."""
        return [path for _, path in self.resolve() if path.is_dir()]

    def list_conditional_dlc(self) -> list[str]:
        """Returns the DLC packageIds that IfModActive or IfModActiveAll of a folder names, sorted."""
        named = {
            package_id
            for folder in self.folders
            for condition in (LoadFolder.IF_MOD_ACTIVE, LoadFolder.IF_MOD_ACTIVE_ALL)
            for package_id in folder.list_condition_package_ids(condition)
        }
        return sorted(named & set(DLC_PACKAGE_IDS))


def list_load_folders(mod_dir: Path) -> LoadFolderList:
    """Returns the content folders that RimWorld GAME_VERSION loads for a mod.

    LoadFolders.xml decides when it has a list that applies to GAME_VERSION. Without one, the game loads
    the root, Common and a version folder. A broken LoadFolders.xml gives the root folder only, with the
    parse error.
    """
    load_folders_file = mod_dir / LOAD_FOLDERS_FILE_NAME
    if load_folders_file.is_file():
        try:
            root = ET.fromstring(load_folders_file.read_bytes())
        except ET.ParseError as error:
            return LoadFolderList(mod_dir, (LoadFolder("", {}),), LoadFolderSource.LOAD_FOLDERS_XML_BROKEN, str(error))
        items = _select_version_list(_read_version_lists(root))
        if items is not None:
            folders = tuple(LoadFolder((item.text or "").strip().strip("/\\"), dict(item.attrib)) for item in items)
            return LoadFolderList(mod_dir, folders, LoadFolderSource.LOAD_FOLDERS_XML)
    return LoadFolderList(mod_dir, _list_default_load_folders(mod_dir), LoadFolderSource.DEFAULT)


def _read_version_lists(root: ET.Element) -> dict[str, list[ET.Element]]:
    # Like Verse.ModLoadFolders: the key is the tag in lower case without a leading "v", and the
    # lists of two tags with the same key are joined.
    lists: dict[str, list[ET.Element]] = {}
    for version_list in root:
        lists.setdefault(version_list.tag.lower().removeprefix("v"), []).extend(version_list.findall("li"))
    return lists


def _select_version_list(lists: dict[str, list[ET.Element]]) -> list[ET.Element] | None:
    # Like Verse.ModContentPack.InitLoadFolders: the GAME_VERSION list when it has items, else the list
    # of the newest version up to GAME_VERSION, else the default list.
    if lists.get(GAME_VERSION):
        return lists[GAME_VERSION]
    game_version = _parse_version(GAME_VERSION)
    versions = [key for key in lists if VERSION_PATTERN.fullmatch(key) and _parse_version(key) <= game_version]
    if versions:
        return lists[max(versions, key=_parse_version)]
    return lists.get(DEFAULT_LOAD_FOLDERS_TAG)


def _list_default_load_folders(mod_dir: Path) -> tuple[LoadFolder, ...]:
    # When the folder of GAME_VERSION is missing, the game takes the newest older version folder.
    folders = [LoadFolder("", {})]
    if (mod_dir / "Common").is_dir():
        folders.append(LoadFolder("Common", {}))
    version_folder = _find_version_folder(mod_dir)
    if version_folder is not None:
        folders.append(LoadFolder(version_folder, {}))
    return tuple(folders)


def _find_version_folder(mod_dir: Path) -> str | None:
    game_version = _parse_version(GAME_VERSION)
    versions = [
        _parse_version(child.name)
        for child in mod_dir.iterdir()
        if child.is_dir() and VERSION_PATTERN.fullmatch(child.name)
    ]
    older_or_equal = sorted(version for version in versions if version <= game_version)
    if not older_or_equal:
        return None
    major, minor = older_or_equal[-1]
    return f"{major}.{minor}"


def _parse_version(text: str) -> tuple[int, int]:
    major, minor = text.split(".")
    return int(major), int(minor)


def list_assemblies(content_dir: Path) -> list[Path]:
    """Returns the DLLs of the Assemblies folder of one content folder, sorted by name."""
    return sorted((content_dir / ASSEMBLIES_FOLDER_NAME).glob("*.dll"))


def read_mod_index(path: Path) -> dict[str, Path]:
    """Returns the mod index that Update-LabModIndex in LabCommon.ps1 writes: packageId -> mod folder."""
    raw_index = json.loads(path.read_text(encoding="utf-8-sig"))
    return {package_id.lower(): Path(folder) for package_id, folder in raw_index.items()}


@dataclass(frozen=True, order=True)
class ModCopyRank:
    """Orders the copies of one packageId. The lab takes the copy with the larger rank.

    A copy in the own mods folder (MPLAB_OWN_MODS_DIR) has the largest rank. Among the other copies, a copy with
    GAME_VERSION support ranks higher, then the larger numeric folder name (the newer Workshop id).
    Update-LabModIndex in LabCommon.ps1 applies the same rule.
    """

    is_in_own_mods_dir: bool
    has_game_version_support: bool
    numeric_folder_name: int

    @classmethod
    def from_mod_folder(cls, about: ModAbout, mod_dir: Path, is_in_own_mods_dir: bool) -> "ModCopyRank":
        """Returns the rank of one mod folder."""
        number = int(mod_dir.name) if mod_dir.name.isdigit() else 0
        return cls(is_in_own_mods_dir, about.has_game_version_support(), number)


def shorten_dlc_package_id(package_id: str) -> str:
    """Returns the short name of a DLC packageId: "ludeon.rimworld.biotech" -> "biotech"."""
    return package_id.removeprefix(DLC_PACKAGE_ID_PREFIX)
