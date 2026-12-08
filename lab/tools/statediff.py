"""Compare the state snapshots of two peers and print the lines that differ.

state_snapshot.py describes the snapshot files, their line kinds and the lines that the comparison ignores.
A spec is "<role>" or "<role>:<session>" (one session only).
Each pair of differing lines comes after the name of its object, for example "map 1, P 0".

Default mode: find the first tick where the two series differ. Per tick, a "<role>" spec takes the snapshot
of the latest session of that role.
--all-sessions compares each snapshot of the first spec with each snapshot of the second spec at the same tick.
The sessions can differ. The tool counts the equal and the different pairs. Use it for a run with rejoins, and
after Run-MacTest.ps1, which copies the state_host folder of the remote host into the local run folder.

Examples:
  python -X utf8 statediff.py <run dir> host client1                 host vs the client's latest session per tick
  python -X utf8 statediff.py <run dir> client1:0 client1:1          first session vs the session after the first rejoin
  python -X utf8 statediff.py <run dir> host arbiter 60              print up to 60 differing lines
  python -X utf8 statediff.py <run dir> host client1 --all-sessions  count equal and different snapshots over the run
"""

import argparse
import difflib
from collections.abc import Iterator
from dataclasses import dataclass
from itertools import zip_longest
from pathlib import Path

from state_snapshot import (
    SnapshotKey,
    SnapshotLine,
    SnapshotSpec,
    read_snapshot_lines,
    select_latest_session_per_tick,
)

MISSING_LINE = "<missing>"
OBJECT_NAME_SEPARATOR = " | "
# --all-sessions prints the lines of this many different pairs. The count covers every pair.
DETAILED_DIFFERENT_PAIRS_LIMIT = 3


@dataclass(frozen=True)
class LinePair:
    """Holds one line of each side at one place of the difference. None means that the side has no line there."""

    first: SnapshotLine | None
    second: SnapshotLine | None

    def describe_objects(self) -> str:
        """Returns the object name of the lines, once when both sides name the same object."""
        names = dict.fromkeys(line.describe_object() for line in (self.first, self.second) if line is not None)
        return OBJECT_NAME_SEPARATOR.join(names)


@dataclass(frozen=True)
class FirstDifference:
    """Holds the first tick where two snapshot series differ, the last equal tick before it and the lines."""

    tick: int
    last_equal_tick: int | None
    pairs: list[LinePair]


@dataclass(frozen=True)
class PeerSnapshotDifference:
    """Holds the comparison of two snapshots at one tick. No pairs means that the snapshots are equal."""

    first_key: SnapshotKey
    second_key: SnapshotKey
    first_line_count: int
    second_line_count: int
    pairs: list[LinePair]


def list_line_differences(first: list[SnapshotLine], second: list[SnapshotLine]) -> list[LinePair]:
    """Returns the lines that differ between two snapshots, aligned by difflib, in file order."""
    pairs = []
    matcher = difflib.SequenceMatcher(a=first, b=second, autojunk=False)
    for tag, first_start, first_end, second_start, second_end in matcher.get_opcodes():
        if tag == "equal":
            continue
        pairs += [
            LinePair(first_line, second_line)
            for first_line, second_line in zip_longest(first[first_start:first_end], second[second_start:second_end])
        ]
    return pairs


def find_first_difference(first_series: dict[int, Path], second_series: dict[int, Path]) -> FirstDifference | None:
    """Returns the first common tick where two series of snapshots (one per tick) differ, or None."""
    last_equal_tick = None
    for tick in sorted(set(first_series) & set(second_series)):
        pairs = list_line_differences(read_snapshot_lines(first_series[tick]), read_snapshot_lines(second_series[tick]))
        if pairs:
            return FirstDifference(tick, last_equal_tick, pairs)
        last_equal_tick = tick
    return None


def iterate_snapshot_pairs(
    first_snapshots: dict[SnapshotKey, Path], second_snapshots: dict[SnapshotKey, Path]
) -> Iterator[PeerSnapshotDifference]:
    """Yields the comparison of every pair of snapshots at the same tick, in any session, sorted by the keys."""
    for first_key, first_file in sorted(first_snapshots.items()):
        for second_key, second_file in sorted(second_snapshots.items()):
            if second_key.tick != first_key.tick:
                continue
            first_lines, second_lines = read_snapshot_lines(first_file), read_snapshot_lines(second_file)
            pairs = list_line_differences(first_lines, second_lines)
            yield PeerSnapshotDifference(first_key, second_key, len(first_lines), len(second_lines), pairs)


def print_line_differences(pairs: list[LinePair], first_label: str, second_label: str, max_lines: int) -> None:
    """Prints up to max_lines pairs: the object name, then one line per side."""
    for pair in pairs[:max_lines]:
        print(f"  {pair.describe_objects()}")
        print(f"  {first_label:>10}: {pair.first.text if pair.first is not None else MISSING_LINE}")
        print(f"  {second_label:>10}: {pair.second.text if pair.second is not None else MISSING_LINE}")


def print_first_difference(run_dir: Path, first: SnapshotSpec, second: SnapshotSpec, max_lines: int) -> None:
    """Prints the snapshot counts and the first tick where the latest snapshots of two specs differ."""
    first_series = select_latest_session_per_tick(first.list_files(run_dir))
    second_series = select_latest_session_per_tick(second.list_files(run_dir))
    ticks = sorted(set(first_series) & set(second_series))
    tick_range = f"{ticks[0]}..{ticks[-1]}" if ticks else "-..-"
    print(
        f"{first}: {len(first_series)} snapshots, {second}: {len(second_series)}, common: {len(ticks)} ({tick_range})"
    )
    difference = find_first_difference(first_series, second_series)
    if difference is None:
        print("no difference in common snapshots")
        return
    print(f"FIRST DIFF at tick {difference.tick} (last equal: {difference.last_equal_tick})")
    print_line_differences(difference.pairs, str(first), str(second), max_lines)


def print_equal_and_different_pair_counts(
    run_dir: Path, first_peer: SnapshotSpec, second_peer: SnapshotSpec, max_lines: int
) -> None:
    """Prints the count of equal and different snapshot pairs at the same tick, and the first different pairs."""
    equal_count = different_count = 0
    for difference in iterate_snapshot_pairs(first_peer.list_files(run_dir), second_peer.list_files(run_dir)):
        if not difference.pairs:
            equal_count += 1
            continue
        different_count += 1
        if different_count > DETAILED_DIFFERENT_PAIRS_LIMIT:
            continue
        print(
            f"DIFF at tick {difference.first_key.tick}: {first_peer.role} session {difference.first_key.session}"
            f" ({difference.first_line_count} lines) vs {second_peer.role} session {difference.second_key.session}"
            f" ({difference.second_line_count} lines), {len(difference.pairs)} differing"
        )
        print_line_differences(difference.pairs, str(first_peer), str(second_peer), max_lines)
    print(f"equal {equal_count}, different {different_count}")


def main(argv: list[str] | None = None) -> None:
    """Prints the comparison of two snapshot specs."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("run", type=Path, help="run folder (contains state_<role> folders)")
    parser.add_argument("first", type=SnapshotSpec.parse, help="first spec: <role> or <role>:<session>")
    parser.add_argument("second", type=SnapshotSpec.parse, help="second spec: <role> or <role>:<session>")
    parser.add_argument(
        "max_lines",
        nargs="?",
        type=int,
        default=30,
        help="maximum differing lines to print per difference (default 30)",
    )
    parser.add_argument(
        "--all-sessions",
        action="store_true",
        help="compare every snapshot pair at the same tick, in any session, and count them",
    )
    args = parser.parse_args(argv)
    for spec in (args.first, args.second):
        if not spec.find_dir(args.run).is_dir():
            parser.error(f"{spec.find_dir(args.run)} does not exist. A run writes snapshots only with -StateDump N.")
    if args.all_sessions:
        print_equal_and_different_pair_counts(args.run, args.first, args.second, args.max_lines)
    else:
        print_first_difference(args.run, args.first, args.second, args.max_lines)


if __name__ == "__main__":
    main()
