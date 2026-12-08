"""Compare two opinion dumps and print the first trace that differs.

After a desync, the lab harness asks every peer to dump its opinion (see Terms in README.md) for that timer tick,
with all traces and stacks (LabTraceArchive.cs). Every lab peer writes opdump_<role>_<timer tick>.txt.
A peer without that opinion writes only the line "no archived opinion for <timer tick>".
The tool compares traces by random state, by subject (game tick, thing, faction) and by the game frames of the
stack. multiplayer_trace.py lists the frames that the comparison skips.

Examples:
  python -X utf8 desync_trace_diff.py <run>/opdump_host_51452.txt <run>/opdump_client1_51452.txt
  python -X utf8 desync_trace_diff.py <run>/opdump_host_51452.txt <run>/opdump_arbiter_51452.txt 6
"""

import argparse
from dataclasses import dataclass
from pathlib import Path

from multiplayer_trace import TraceEntry, parse_trace_entries

INFO_PRINT_CHARS = 110
FRAME_PRINT_CHARS = 170
FRAMES_PRINTED = 9
FIRST_LABEL = "first"
SECOND_LABEL = "second"


@dataclass(frozen=True)
class OpinionDump:
    """Holds the header line of one opinion dump and its traces in order."""

    header: str
    traces: list[TraceEntry]

    @classmethod
    def read(cls, path: Path) -> "OpinionDump":
        """Reads one opdump_<role>_<timer tick>.txt file."""
        text = path.read_text(encoding="utf-8", errors="replace")
        header, _, _ = text.partition("\n")
        return cls(header.strip(), parse_trace_entries(text))


def find_first_different_trace(first: list[TraceEntry], second: list[TraceEntry]) -> int | None:
    """Returns the position of the first trace pair that differs, within the shorter list."""
    pairs = enumerate(zip(first, second, strict=False))
    return next(
        (position for position, (first_trace, second_trace) in pairs if not first_trace.is_same_trace(second_trace)),
        None,
    )


def print_traces_around(first: list[TraceEntry], second: list[TraceEntry], position: int, context: int) -> None:
    """Prints the traces of both dumps around one position. ">>" marks the differing pair."""
    common = min(len(first), len(second))
    for shown in range(max(0, position - context), min(common, position + context + 1)):
        for label, trace in ((FIRST_LABEL, first[shown]), (SECOND_LABEL, second[shown])):
            mark = ">>" if shown == position else "  "
            print(f"{mark}{label} #{shown} {trace.info[:INFO_PRINT_CHARS]}")
            for frame in trace.game_frames[:FRAMES_PRINTED]:
                print("        " + frame[:FRAME_PRINT_CHARS])


def main(argv: list[str] | None = None) -> None:
    """Prints the headers and the first differing trace of two dumps."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("first", type=Path, help="first opdump_<role>_<timer tick>.txt")
    parser.add_argument("second", type=Path, help="second opdump_<role>_<timer tick>.txt")
    parser.add_argument(
        "context", nargs="?", type=int, default=3, help="traces to show around the divergence (default 3)"
    )
    args = parser.parse_args(argv)
    first, second = OpinionDump.read(args.first), OpinionDump.read(args.second)
    print(f"{FIRST_LABEL}: {first.header}\n{SECOND_LABEL}: {second.header}")
    position = find_first_different_trace(first.traces, second.traces)
    if position is None:
        common = min(len(first.traces), len(second.traces))
        print(
            f"no divergence in the first {common} traces "
            f"({FIRST_LABEL} has {len(first.traces)}, {SECOND_LABEL} has {len(second.traces)})"
        )
        return
    print(f"FIRST DIVERGENCE at trace #{position}")
    print_traces_around(first.traces, second.traces, position, args.context)


if __name__ == "__main__":
    main()
