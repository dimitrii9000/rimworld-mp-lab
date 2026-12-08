"""Reads the mood traces that the lab harness writes when state dumps are on (-labstatedump=N).

A mood trace is <run>/mood_<role>.txt. LabMoodTrace.cs writes it. Line kinds:
  s<session> <tick> <pawn id> <instant mood> <mood level> <thought fingerprint>
  L s<session> <tick> <pawn id> <thought list>
An L line comes after the first mood line of a pawn in a session, and after each mood line whose thought
fingerprint differs from the previous one of that pawn in that session.
Thought list items: M<def>:<stage>=<offset> (memory) and S<def>:<stage>=<offset> (situational), each
followed by a comma.
The session is LabHarness.Session of the peer, as in the snapshot file names (state_snapshot.py). It grows by one
with each rejoin. A rejoined client simulates the ticks after the join point again in the new session and appends
the lines to the same file. So one (tick, pawn) can appear once in each session.
"""

from collections import Counter
from dataclasses import dataclass
from pathlib import Path

THOUGHT_LIST_MARK = "L"
SESSION_MARK = "s"
THOUGHT_SEPARATOR = ","
MOOD_TRACE_PREFIX = "mood_"
MOOD_TRACE_SUFFIX = ".txt"
MOOD_LINE_FIELD_COUNT = 6

# (tick, pawn id)
MoodKey = tuple[int, str]


@dataclass(frozen=True)
class MoodValue:
    """Holds the mood numbers of one pawn at one tick, as the harness printed them."""

    instant_mood: str
    mood_level: str
    thought_fingerprint: str

    def __str__(self) -> str:
        return f"inst={self.instant_mood} lvl={self.mood_level} fp={self.thought_fingerprint}"


@dataclass(frozen=True)
class MoodEntry:
    """Holds one mood line."""

    session: int
    tick: int
    pawn_id: str
    value: MoodValue

    @classmethod
    def parse(cls, line: str) -> "MoodEntry | None":
        """Reads one mood line. Returns None for a line of another form."""
        fields = line.split(" ")
        session = _parse_session(fields[0])
        if session is None or len(fields) != MOOD_LINE_FIELD_COUNT or not fields[1].isdigit():
            return None
        return cls(session, int(fields[1]), fields[2], MoodValue(*fields[3:]))


@dataclass(frozen=True)
class ThoughtListEntry:
    """Holds one "L" line."""

    session: int
    tick: int
    pawn_id: str
    thoughts: str

    @classmethod
    def parse(cls, line: str) -> "ThoughtListEntry | None":
        """Reads one "L" line. Returns None for a line of another form.

        The thought list can be empty: "L s0 3 123 ".
        """
        parts = line.split(" ", 4)
        if len(parts) < 4 or parts[0] != THOUGHT_LIST_MARK:
            return None
        session = _parse_session(parts[1])
        if session is None or not parts[2].isdigit():
            return None
        return cls(session, int(parts[2]), parts[3], parts[4] if len(parts) > 4 else "")

    def count_thoughts(self) -> Counter[str]:
        """Returns each thought item with the number of times the list holds it."""
        return Counter(item for item in self.thoughts.split(THOUGHT_SEPARATOR) if item)

    def list_thoughts_missing_in(self, other: "ThoughtListEntry") -> list[str]:
        """Returns the thought items of this list that the other list lacks, sorted. Each copy counts.

        Example: "MA:0=1.00,MA:0=1.00,SB:1=2.00," against "MA:0=1.00,SB:1=2.00," gives ["MA:0=1.00"].
        """
        return sorted((self.count_thoughts() - other.count_thoughts()).elements())


@dataclass(frozen=True)
class ResimulatedTickDivergence:
    """Holds a (tick, pawn) whose value in a later session differs from its value in the first session that has it."""

    tick: int
    pawn_id: str
    first_session: int
    first_value: MoodValue
    resimulated_session: int
    resimulated_value: MoodValue


@dataclass(frozen=True)
class MoodTrace:
    """Holds every line of one mood trace in file order."""

    moods: list[MoodEntry]
    thought_lists: list[ThoughtListEntry]

    @classmethod
    def read(cls, path: Path) -> "MoodTrace":
        """Reads one mood trace. Raises ValueError with the line number for a line of an unknown form.

        The harness can still write the file, so a last line without a line end is skipped.
        """
        text = path.read_text(encoding="utf-8", errors="replace")
        complete_text = text[: text.rfind("\n") + 1]
        moods, thought_lists = [], []
        for line_number, line in enumerate(complete_text.splitlines(), start=1):
            if not line:
                continue
            if line.startswith(THOUGHT_LIST_MARK + " "):
                entry, entries = ThoughtListEntry.parse(line), thought_lists
            else:
                entry, entries = MoodEntry.parse(line), moods
            if entry is None:
                raise ValueError(f"{path}:{line_number}: unknown mood trace line: {line[:80]}")
            entries.append(entry)
        return cls(moods, thought_lists)

    @property
    def last_session(self) -> int:
        """Returns the highest session of the mood lines, 0 for a trace without mood lines."""
        return max((entry.session for entry in self.moods), default=0)

    def index_session_values(self, session: int) -> dict[MoodKey, MoodValue]:
        """Returns the mood value of each (tick, pawn) of one session."""
        return {(entry.tick, entry.pawn_id): entry.value for entry in self.moods if entry.session == session}

    def find_thought_list_at(self, session: int, tick: int, pawn_id: str) -> ThoughtListEntry | None:
        """Returns the last thought list of a pawn in the session, written at or before the tick."""
        latest = None
        for entry in self.thought_lists:
            if entry.session == session and entry.pawn_id == pawn_id and entry.tick <= tick:
                latest = entry
        return latest

    def find_resimulated_tick_divergences(self) -> list[ResimulatedTickDivergence]:
        """Returns every (tick, pawn) of a later session whose value differs from its first session.

        The result is sorted by tick, pawn and session.
        """
        first_sessions: dict[MoodKey, MoodEntry] = {}
        divergences = []
        for entry in sorted(self.moods, key=lambda mood: mood.session):
            first = first_sessions.setdefault((entry.tick, entry.pawn_id), entry)
            if entry.session != first.session and entry.value != first.value:
                divergences.append(
                    ResimulatedTickDivergence(
                        entry.tick, entry.pawn_id, first.session, first.value, entry.session, entry.value
                    )
                )
        return sorted(
            divergences, key=lambda divergence: (divergence.tick, divergence.pawn_id, divergence.resimulated_session)
        )


def find_mood_trace_file(run_dir: Path, role: str) -> Path:
    """Returns the path of the mood trace of one role."""
    return run_dir / f"{MOOD_TRACE_PREFIX}{role}{MOOD_TRACE_SUFFIX}"


def list_mood_trace_roles(run_dir: Path) -> list[str]:
    """Returns the roles that have a mood trace in the run folder."""
    return sorted(
        path.name.removeprefix(MOOD_TRACE_PREFIX).removesuffix(MOOD_TRACE_SUFFIX)
        for path in run_dir.glob(f"{MOOD_TRACE_PREFIX}*{MOOD_TRACE_SUFFIX}")
    )


def describe_thought_difference(
    first_label: str, first_list: ThoughtListEntry | None, second_label: str, second_list: ThoughtListEntry | None
) -> list[str]:
    """Returns two lines with the thoughts that only one of the two lists holds.

    Returns no line when a list is missing or when both lists hold the same thoughts.
    Example line: "only host (list@86): ['MCrashedTogether:0=0.00']".
    """
    if first_list is None or second_list is None or first_list.thoughts == second_list.thoughts:
        return []
    return [
        f"only {first_label} (list@{first_list.tick}): {first_list.list_thoughts_missing_in(second_list)}",
        f"only {second_label} (list@{second_list.tick}): {second_list.list_thoughts_missing_in(first_list)}",
    ]


def _parse_session(field: str) -> int | None:
    number = field.removeprefix(SESSION_MARK)
    return int(number) if field.startswith(SESSION_MARK) and number.isdigit() else None
