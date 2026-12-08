"""Reads the sync traces that Multiplayer writes: desync reports and the opinion dumps of the lab harness.

One trace entry is a header line and its stack, one "at ..." line per frame:
  <index> Tick:<tick> Hash:<hash> '<info>'
Multiplayer formats it in Source/Client/Desyncs/StackTraceLogItem.cs (ToString and AdditionalInfo).
The info of a random-state trace is "<game tick> <thing> <faction> <stack depth> <random state> <more info>".
"""

import re
from dataclasses import dataclass, field

TRACE_ENTRY_PATTERN = re.compile(r"^(?P<index>\d+) Tick:(?P<tick>\d+) Hash:(?P<hash>-?\d+) '(?P<info>.*)'$")
STACK_FRAME_PREFIX = "at "
# The stack depth and the random state follow the faction. A random state has many digits.
DEPTH_AND_RANDOM_STATE = re.compile(r"\s+(?P<depth>\d+)\s+(?P<random_state>\d{9,})\b.*$")
# Harmony moves a patched method into a dynamic method with this prefix and a _Patch<n> suffix.
HARMONY_WRAPPER_PREFIX = "(wrapper dynamic-method) MonoMod.Utils.DynamicMethodDefinition."
FRAME_NOISE = re.compile(r"_Patch\d+| \[0x[0-9a-f]+\] in <[0-9a-f]+>:0|\(.*?\)")
# Frames of the tick loop, of Multiplayer and of the random generator. They are not the cause of a
# desync, and a client that catches up runs the tick loop through other frames than the host.
FRAMEWORK_FRAME_PREFIXES = (
    "Multiplayer.",
    "Verse.TickManager",
    "Verse.Root",
    "Verse.Game.",
    "Verse.Rand.",
    "object.runtime_invoke",
)
SIGNATURE_FRAME_COUNT = 4


def normalize_frame(stack_line: str) -> str:
    """Returns the method of one "at ..." line, without the Harmony wrapper, the arguments and the IL offset.

    Example: "at (wrapper dynamic-method) MonoMod.Utils.DynamicMethodDefinition.Verse.Pawn.TickInterval_Patch1
    (Verse.Pawn,int) [0x004b5] in <024a...>:0" gives "Verse.Pawn.TickInterval".
    """
    frame = stack_line.strip().removeprefix(STACK_FRAME_PREFIX).replace(HARMONY_WRAPPER_PREFIX, "")
    return FRAME_NOISE.sub("", frame).strip()


def is_framework_frame(frame: str) -> bool:
    """Returns True for a normalized frame of FRAMEWORK_FRAME_PREFIXES."""
    return frame.startswith(FRAMEWORK_FRAME_PREFIXES)


@dataclass
class TraceEntry:
    """Holds one trace entry with its raw stack lines."""

    index: int
    tick: int
    hash: str
    info: str
    stack: list[str] = field(default_factory=list)

    @property
    def random_state(self) -> str | None:
        """Returns the random state of the info, or None for a trace without one."""
        match = DEPTH_AND_RANDOM_STATE.search(self.info)
        return match["random_state"] if match else None

    @property
    def subject(self) -> str:
        """Returns the info before the stack depth: the game tick, the thing and the faction."""
        return DEPTH_AND_RANDOM_STATE.sub("", self.info)

    @property
    def game_frames(self) -> list[str]:
        """Returns the normalized frames without the framework frames, top of the stack first."""
        frames = (normalize_frame(line) for line in self.stack)
        return [frame for frame in frames if frame and not is_framework_frame(frame)]

    def is_same_trace(self, other: "TraceEntry") -> bool:
        """Returns True when two traces have the same random state, subject and game frames."""
        own_content = (self.random_state, self.subject, self.game_frames)
        return own_content == (other.random_state, other.subject, other.game_frames)

    def build_signature(self) -> str:
        """Returns the top game frames joined by " <- ". It groups the desyncs of many runs by cause."""
        return " <- ".join(self.game_frames[:SIGNATURE_FRAME_COUNT])


def parse_trace_entries(text: str) -> list[TraceEntry]:
    """Returns the trace entries of a file in file order. Lines outside an entry are skipped."""
    entries: list[TraceEntry] = []
    current: TraceEntry | None = None
    for line in text.splitlines():
        stripped = line.strip()
        match = TRACE_ENTRY_PATTERN.match(stripped)
        if match:
            current = TraceEntry(int(match["index"]), int(match["tick"]), match["hash"], match["info"])
            entries.append(current)
        elif current is not None and stripped.startswith(STACK_FRAME_PREFIX):
            current.stack.append(stripped)
    return entries
