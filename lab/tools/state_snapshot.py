"""Reads the state snapshots that the lab harness writes with -labstatedump=N (runner: -StateDump N).

A snapshot is <run>/state_<role>/<tick>_s<session>.txt. LabStateDump.cs writes the files. The session
number is LabHarness.Session of that peer. It grows by one with each rejoin, so the ticks that a rejoined
client simulates again go into new files.

Each line describes one object of the game state, in the order of the game lists. Each map starts with its map
line, and the lines after it, up to the next map line, belong to that map:
  M<map id> <def>   one map and the def of the world object that holds it, for example "M0 Settlement"
  T<thing id> ...   one spawned thing
  P<n> ...          one power net of the map, in list order
  A<area id> ...    one area
  LBC ...           the order of the colonist building list of the map
  V <owner def> ... the Vehicle Framework regions of one owner def on the map (LabVehicles.cs, only with
                    Vehicle Framework)
The map, the line kind and the number (the owner def for V) name one object, for example "map 1, P 0".
Compare the snapshots as line lists, in order.

Ignore rules. The comparison skips the state that differs between processes by design:
  - Lines of things with a negative id ("T-..."). The game gives local things, like motes, negative ids.
  - The fields rh, gh, next and ids of V lines. Vehicle Framework numbers its regions with a counter of
    the process, so a peer that builds its regions after a join gets other numbers. The field ph holds
    the region partition without the numbers and stays in the comparison.
"""

import re
from dataclasses import dataclass
from pathlib import Path

SNAPSHOT_FILE_PATTERN = re.compile(r"(?P<tick>\d+)_s(?P<session>\d+)\.txt")
SNAPSHOT_DIR_PREFIX = "state_"
MAP_LINE_PATTERN = re.compile(r"M(?P<map_id>\d+)(?= |$)")
LOCAL_THING_LINE_PREFIX = "T-"
VEHICLE_REGION_LINE_PREFIX = "V"
PROCESS_LOCAL_VEHICLE_FIELDS = re.compile(r" (?:rh|gh|next|ids)=\S*")
OBJECT_NUMBER_CHARACTERS = "0123456789-"
SESSION_SEPARATOR = ":"


@dataclass(frozen=True, order=True)
class SnapshotKey:
    """Names one snapshot of one peer."""

    tick: int
    session: int


@dataclass(frozen=True)
class SnapshotSpec:
    """Selects the snapshots of one peer: a role and an optional session.

    The text form is "<role>" or "<role>:<session>".
    """

    role: str
    session: int | None

    @classmethod
    def parse(cls, text: str) -> "SnapshotSpec":
        """Reads "<role>" or "<role>:<session>". Raises ValueError for a session that is not a number."""
        role, separator, session = text.partition(SESSION_SEPARATOR)
        return cls(role, int(session) if separator else None)

    def __str__(self) -> str:
        return self.role if self.session is None else f"{self.role}{SESSION_SEPARATOR}{self.session}"

    def find_dir(self, run_dir: Path) -> Path:
        """Returns the snapshot folder of the role."""
        return run_dir / (SNAPSHOT_DIR_PREFIX + self.role)

    def list_files(self, run_dir: Path) -> dict[SnapshotKey, Path]:
        """Returns every snapshot file of the spec, by tick and session."""
        snapshots = {}
        for snapshot_file in self.find_dir(run_dir).iterdir():
            match = SNAPSHOT_FILE_PATTERN.fullmatch(snapshot_file.name)
            if match is None:
                continue
            key = SnapshotKey(int(match["tick"]), int(match["session"]))
            if self.session is None or key.session == self.session:
                snapshots[key] = snapshot_file
        return snapshots


def select_latest_session_per_tick(snapshots: dict[SnapshotKey, Path]) -> dict[int, Path]:
    """Returns one snapshot per tick: the one of the highest session."""
    latest: dict[int, SnapshotKey] = {}
    for key in snapshots:
        if key.tick not in latest or key.session > latest[key.tick].session:
            latest[key.tick] = key
    return {tick: snapshots[key] for tick, key in latest.items()}


def normalize_snapshot_line(line: str) -> str | None:
    """Returns the comparable form of one line, or None for a line that the ignore rules skip."""
    if not line or line.startswith(LOCAL_THING_LINE_PREFIX):
        return None
    if line.startswith(VEHICLE_REGION_LINE_PREFIX):
        return PROCESS_LOCAL_VEHICLE_FIELDS.sub("", line)
    return line


@dataclass(frozen=True)
class SnapshotLine:
    """Holds one comparable line of a snapshot and the id of its map. Equal text on two maps gives two unequal lines."""

    map_id: int
    text: str

    def describe_object(self) -> str:
        """Returns the name of the object of the line.

        Examples: "map 0" (a map line), "map 0, T 101", "map 1, P 0", "map 1, V VehicleRegions", "map 0, LBC".
        """
        first_word, _, rest = self.text.partition(" ")
        if MAP_LINE_PATTERN.match(first_word):
            return f"map {self.map_id}"
        kind = first_word.rstrip(OBJECT_NUMBER_CHARACTERS)
        number = first_word[len(kind) :]
        if kind == VEHICLE_REGION_LINE_PREFIX:
            number = rest.partition(" ")[0]
        return f"map {self.map_id}, {kind} {number}" if number else f"map {self.map_id}, {kind}"


def read_snapshot_lines(snapshot_file: Path) -> list[SnapshotLine]:
    """Returns the comparable lines of one snapshot, in file order.

    The file can come from Windows or macOS, so a BOM and CR characters are accepted. Raises ValueError with the
    line number for a line before the first map line.
    """
    text = snapshot_file.read_text(encoding="utf-8-sig", errors="replace")
    lines = []
    map_id = None
    for line_number, line in enumerate(text.splitlines(), start=1):
        map_line = MAP_LINE_PATTERN.match(line)
        if map_line is not None:
            map_id = int(map_line["map_id"])
        comparable = normalize_snapshot_line(line)
        if comparable is None:
            continue
        if map_id is None:
            raise ValueError(f"{snapshot_file}:{line_number}: line before the first map line: {line[:80]}")
        lines.append(SnapshotLine(map_id, comparable))
    return lines
