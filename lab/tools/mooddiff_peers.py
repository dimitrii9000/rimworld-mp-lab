"""Compare the mood traces of two peers and print the first (tick, pawn) entries that differ.

mood_trace.py describes the mood trace format. The tool compares the last session of each peer. For a
client that rejoined, that is the session after its last rejoin.
When the thought lists differ, it prints the thoughts that only one side has.
mooddiff_same_peer.py compares the sessions of one peer with each other instead.

Examples:
  python -X utf8 mooddiff_peers.py <run dir> host client1
  python -X utf8 mooddiff_peers.py <run dir> host arbiter 20
"""

import argparse
from pathlib import Path

from mood_trace import MoodTrace, describe_thought_difference, find_mood_trace_file


def print_mood_differences(
    first_role: str, first_trace: MoodTrace, second_role: str, second_trace: MoodTrace, max_reports: int
) -> None:
    """Prints the entry counts of the last sessions and up to max_reports differing (tick, pawn) entries."""
    first_session, second_session = first_trace.last_session, second_trace.last_session
    first_values = first_trace.index_session_values(first_session)
    second_values = second_trace.index_session_values(second_session)
    common = sorted(set(first_values) & set(second_values))
    print(
        f"{first_role} session {first_session}: {len(first_values)} entries,"
        f" {second_role} session {second_session}: {len(second_values)} entries, common {len(common)}"
    )
    reported = 0
    for tick, pawn_id in common:
        first_value, second_value = first_values[(tick, pawn_id)], second_values[(tick, pawn_id)]
        if first_value == second_value:
            continue
        print(f"DIFF tick={tick} pawn={pawn_id}  {first_role} {first_value} | {second_role} {second_value}")
        first_list = first_trace.find_thought_list_at(first_session, tick, pawn_id)
        second_list = second_trace.find_thought_list_at(second_session, tick, pawn_id)
        for line in describe_thought_difference(first_role, first_list, second_role, second_list):
            print("   " + line)
        reported += 1
        if reported >= max_reports:
            break
    if reported == 0:
        print("no mood differences")


def main(argv: list[str] | None = None) -> None:
    """Prints the comparison of two peers."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("run", type=Path, help="run folder (contains mood_<role>.txt)")
    parser.add_argument("first", help="first role, for example host")
    parser.add_argument("second", help="second role, for example client1")
    parser.add_argument("max_reports", nargs="?", type=int, default=5, help="maximum differences to print (default 5)")
    args = parser.parse_args(argv)
    first_trace = MoodTrace.read(find_mood_trace_file(args.run, args.first))
    second_trace = MoodTrace.read(find_mood_trace_file(args.run, args.second))
    print_mood_differences(args.first, first_trace, args.second, second_trace, args.max_reports)


if __name__ == "__main__":
    main()
