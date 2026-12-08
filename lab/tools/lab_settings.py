"""Reads the lab folders that the Python tools need from the MPLAB_* environment variables."""

import argparse
import os
from collections.abc import Mapping
from dataclasses import dataclass
from pathlib import Path
from typing import ClassVar


@dataclass(frozen=True)
class LabSettings:
    """Holds the lab folders of the MPLAB_* environment variables.

    lab/config.example.ps1 reads the same variables for the PowerShell scripts. Each folder gets the default of that
    file. Only MPLAB_ROOT has no default here. When MPLAB_ROOT is not set, a folder with a default below it is None.
    """

    MOD_INDEX_FILE_NAME: ClassVar[str] = "mod_index.json"
    COMMUNITY_RULES_FILE_NAME: ClassVar[str] = "communityRules.json"
    # The defaults of $WorkshopDir and $SteamCmdWorkshopDir in lab/config.example.ps1.
    _STEAM_WORKSHOP_DIR: ClassVar[Path] = Path(r"C:\Program Files (x86)\Steam\steamapps\workshop\content\294100")
    _STEAMCMD_WORKSHOP_PARTS: ClassVar[tuple[str, ...]] = (
        "tools",
        "steamcmd",
        "steamapps",
        "workshop",
        "content",
        "294100",
    )

    mod_index_and_saves_dir: Path | None
    workshop_dirs: tuple[Path, ...]
    own_mods_dir: Path | None
    manual_mods_dir: Path | None

    @classmethod
    def from_environment(cls, environ: Mapping[str, str] = os.environ) -> "LabSettings":
        """Reads the settings once from the environment.

        workshop_dirs holds only the Workshop folders that exist, as Get-LabModRoots in LabCommon.ps1 does.
        """
        lab_root = _read_path_variable(environ, "MPLAB_ROOT")
        steamcmd_default = lab_root.joinpath(*cls._STEAMCMD_WORKSHOP_PARTS) if lab_root is not None else None
        workshop_dirs = (
            _read_path_variable(environ, "MPLAB_WORKSHOP") or cls._STEAM_WORKSHOP_DIR,
            _read_path_variable(environ, "MPLAB_STEAMCMD_WORKSHOP") or steamcmd_default,
        )
        return cls(
            mod_index_and_saves_dir=(
                _read_path_variable(environ, "MPLAB_MOD_INDEX_AND_SAVES_DIR") or _join_if_set(lab_root, "data")
            ),
            workshop_dirs=tuple(path for path in workshop_dirs if path is not None and path.is_dir()),
            own_mods_dir=_read_path_variable(environ, "MPLAB_OWN_MODS_DIR") or _join_if_set(lab_root, "buildmods"),
            manual_mods_dir=_read_path_variable(environ, "MPLAB_MANUAL_MODS_DIR") or _join_if_set(lab_root, "labmods"),
        )

    @property
    def mod_index_path(self) -> Path | None:
        """Returns the mod index that Update-LabModIndex in LabCommon.ps1 writes."""
        return _join_if_set(self.mod_index_and_saves_dir, self.MOD_INDEX_FILE_NAME)

    @property
    def community_rules_path(self) -> Path | None:
        """Returns the place of the RimSort community rules."""
        return _join_if_set(self.mod_index_and_saves_dir, self.COMMUNITY_RULES_FILE_NAME)

    def add_mod_index_file_argument(self, parser: argparse.ArgumentParser) -> None:
        """Adds the --index option. It is required when these settings have no mod index."""
        parser.add_argument(
            "--index",
            type=Path,
            default=self.mod_index_path,
            required=self.mod_index_path is None,
            help="mod_index.json. Default: mod_index.json in $MPLAB_MOD_INDEX_AND_SAVES_DIR "
            "(default <$MPLAB_ROOT>\\data)",
        )


def _read_path_variable(environ: Mapping[str, str], name: str) -> Path | None:
    value = environ.get(name, "").strip()
    return Path(value) if value else None


def _join_if_set(folder: Path | None, name: str) -> Path | None:
    return folder / name if folder is not None else None
