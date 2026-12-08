"""Finds the mods under the mod folders of the lab, in memory, and resolves a mod selection against them.

Update-LabModIndex in LabCommon.ps1 writes mod_index.json. This module does not read that file.
"""

import re
import xml.etree.ElementTree as ET
from collections import deque
from collections.abc import Iterable
from dataclasses import dataclass, field
from enum import Enum
from pathlib import Path

from mod_meta import (
    ASSEMBLIES_FOLDER_NAME,
    LANGUAGES_FOLDER_NAME,
    OFFICIAL_PACKAGE_IDS,
    ModAbout,
    ModCopyRank,
    list_load_folders,
)


class ModRootKind(Enum):
    """Says which kind of folder holds mod folders."""

    WORKSHOP = "workshop"  # one <workshopId> folder per mod
    OWN_MODS = "own mods"  # MPLAB_OWN_MODS_DIR. Its copy of a mod has the largest rank (mod_meta.ModCopyRank).
    MANUAL_MODS = "manual mods"  # MPLAB_MANUAL_MODS_DIR or an --extra-root folder, with any folder names


@dataclass(frozen=True)
class IndexedMod:
    """Holds one mod folder found under the mod roots."""

    package_id: str
    about: ModAbout
    folder: Path
    root_kind: ModRootKind
    is_translation: bool

    @property
    def workshop_id(self) -> str | None:
        """Returns the Workshop id of a mod under a Workshop folder, else None."""
        return self.folder.name if self.root_kind is ModRootKind.WORKSHOP else None

    @property
    def display_name(self) -> str:
        """Returns the name of the mod, or its packageId when About.xml has no name."""
        return self.about.name or self.package_id

    @property
    def rank(self) -> ModCopyRank:
        """Returns the rank that picks one copy of a packageId."""
        return ModCopyRank.from_mod_folder(self.about, self.folder, self.root_kind is ModRootKind.OWN_MODS)


@dataclass
class ModCatalog:
    """Holds the mods under the mod roots, by Workshop id and by packageId."""

    translation_pattern: str
    by_workshop_id: dict[str, IndexedMod] = field(default_factory=dict)
    by_package_id: dict[str, IndexedMod] = field(default_factory=dict)
    problems: list[str] = field(default_factory=list)

    @classmethod
    def scan(
        cls,
        workshop_dirs: Iterable[Path],
        own_mods_dir: Path | None,
        manual_mod_roots: Iterable[Path],
        translation_pattern: str,
    ) -> "ModCatalog":
        """Reads the About.xml of every mod folder under the roots."""
        catalog = cls(translation_pattern)
        for root in workshop_dirs:
            catalog.scan_root(root, ModRootKind.WORKSHOP)
        if own_mods_dir is not None:
            catalog.scan_root(own_mods_dir, ModRootKind.OWN_MODS)
        for root in manual_mod_roots:
            catalog.scan_root(root, ModRootKind.MANUAL_MODS)
        return catalog

    def find(self, entry: str) -> IndexedMod | None:
        """Returns the mod of a selection entry: a Workshop id or a packageId."""
        return self.by_workshop_id.get(entry) or self.by_package_id.get(entry)

    def scan_root(self, root: Path, root_kind: ModRootKind) -> None:
        """Adds every mod folder of one root. A duplicate packageId keeps the copy with the larger rank."""
        if not root.is_dir():
            return
        for mod_dir in sorted(child for child in root.iterdir() if child.is_dir()):
            mod = self._read_mod(mod_dir, root_kind)
            if mod is None:
                continue
            current = self.by_package_id.get(mod.package_id)
            if current is None or mod.rank > current.rank:
                self.by_package_id[mod.package_id] = mod
            if mod.workshop_id is not None:
                self.by_workshop_id.setdefault(mod.workshop_id, mod)

    def _read_mod(self, mod_dir: Path, root_kind: ModRootKind) -> IndexedMod | None:
        try:
            about = ModAbout.read(mod_dir)
        except FileNotFoundError:
            # A folder without About.xml is not a mod, for example a download in progress.
            return None
        except ET.ParseError as error:
            self.problems.append(f"BAD ABOUT: {mod_dir}: {error}")
            return None
        if not about.package_id:
            self.problems.append(f"BAD ABOUT: {mod_dir}: no packageId")
            return None
        return IndexedMod(about.package_id, about, mod_dir, root_kind, self.is_translation(about, mod_dir))

    def is_translation(self, about: ModAbout, mod_dir: Path) -> bool:
        """Returns True for a mod that only translates other mods. The rule is in the --help of build_profile.py."""
        label = f"{about.name or ''} {about.package_id or ''}"
        if not re.search(self.translation_pattern, label):
            return False
        folders = list_load_folders(mod_dir).list_existing_paths()
        has_languages = any((path / LANGUAGES_FOLDER_NAME).is_dir() for path in folders)
        has_assemblies = any((path / ASSEMBLIES_FOLDER_NAME).is_dir() for path in folders)
        return has_languages and not has_assemblies


@dataclass
class ModSelection:
    """Holds the selected mods of the catalog by packageId, and every active packageId with Core and DLC."""

    selected: dict[str, IndexedMod]
    active: set[str]

    @classmethod
    def resolve(
        cls, entries: Iterable[str], catalog: ModCatalog, official: Iterable[str]
    ) -> tuple["ModSelection", list[str]]:
        """Returns the selection of the entries and a NOT FOUND line for each unknown entry.

        The official content that the caller passes is active too. An entry for Core or a DLC is skipped and gives
        no NOT FOUND line, because only the caller chooses the official content.
        """
        selected: dict[str, IndexedMod] = {}
        problems = []
        for entry in entries:
            if entry in OFFICIAL_PACKAGE_IDS:
                continue
            mod = catalog.find(entry)
            if mod is None:
                problems.append(f"NOT FOUND: {entry}")
                continue
            selected[mod.package_id] = mod
        return cls(selected, set(selected) | set(official)), problems

    def is_translation(self, package_id: str) -> bool:
        """Returns True for a selected translation mod."""
        mod = self.selected.get(package_id)
        return mod is not None and mod.is_translation

    def add_missing_dependencies(self, catalog: ModCatalog) -> list[str]:
        """Adds every dependency that the catalog holds, also the dependencies of added mods, and reports the rest.

        Each mod is checked once, so each problem is reported once.
        """
        problems = []
        queue = deque(self.selected.values())
        while queue:
            mod = queue.popleft()
            for dependency in mod.about.dependency_ids:
                if dependency in self.active:
                    continue
                if dependency in OFFICIAL_PACKAGE_IDS:
                    problems.append(f"REQUIRES DLC {dependency}: {mod.display_name} ({mod.package_id})")
                elif dependency in catalog.by_package_id:
                    added = catalog.by_package_id[dependency]
                    self.selected[dependency] = added
                    self.active.add(dependency)
                    queue.append(added)
                    problems.append(f"AUTO-ADDED dependency {dependency} ({added.display_name}) for {mod.display_name}")
                else:
                    problems.append(f"MISSING dependency {dependency} for {mod.display_name} ({mod.package_id})")
        return problems

    def list_incompatibilities(self) -> list[str]:
        """Returns an INCOMPATIBLE line for each incompatibleWith entry that is active."""
        return [
            f"INCOMPATIBLE: {mod.display_name} ({package_id}) declares incompatibleWith {other}"
            for package_id, mod in self.selected.items()
            for other in mod.about.incompatible_with
            if other in self.active
        ]
