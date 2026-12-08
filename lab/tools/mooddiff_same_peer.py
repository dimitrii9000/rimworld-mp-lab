"""Compare the sessions in the mood trace of one peer: the first session and each session after a rejoin.

A different value for one (tick, pawn) in two sessions (mood_trace.py) means that save and load do not
restore some mood input.
Prints per role the count of resimulated tick divergences and the first few. For each, it prints the thoughts
that only the first session or only the later session has.
mooddiff_peers.py compares two peers with each other instead.

Examples:
  python -X utf8 mooddiff_same_peer.py <run dir>
  python -X utf8 mooddiff_same_peer.py <run dir> client1
"""

import argparse
from pathlib import Path

from mood_trace import (
    MoodTrace,
    ResimulatedTickDivergence,
    describe_thought_difference,
    find_mood_trace_file,
    list_mood_trace_roles,
)

REPORTED_DIVERGENCES = 3


def print_resimulated_tick_divergence(trace: MoodTrace, divergence: ResimulatedTickDivergence) -> None:
    """Prints one divergence and the thoughts that only the first session or only the later session holds."""
    first_session, later_session = divergence.first_session, divergence.resimulated_session
    print(
        f"  tick={divergence.tick} pawn={divergence.pawn_id} session {first_session} {divergence.first_value}"
        f" | session {later_session} {divergence.resimulated_value}"
    )
    first_list = trace.find_thought_list_at(first_session, divergence.tick, divergence.pawn_id)
    later_list = trace.find_thought_list_at(later_session, divergence.tick, divergence.pawn_id)
    for line in describe_thought_difference(
        f"session {first_session}", first_list, f"session {later_session}", later_list
    ):
        print("    " + line)


def main(argv: list[str] | None = None) -> None:
    """Prints the resimulated tick divergences of each role."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("run", type=Path, help="run folder (contains mood_<role>.txt)")
    parser.add_argument("roles", nargs="*", help="roles to check (default: every mood_<role>.txt)")
    args = parser.parse_args(argv)
    for role in args.roles or list_mood_trace_roles(args.run):
        trace_file = find_mood_trace_file(args.run, role)
        if not trace_file.is_file():
            print(f"{role}: no {trace_file.name}")
            continue
        trace = MoodTrace.read(trace_file)
        divergences = trace.find_resimulated_tick_divergences()
        print(f"{role}: {len(divergences)} resimulated tick divergences")
        for divergence in divergences[:REPORTED_DIVERGENCES]:
            print_resimulated_tick_divergence(trace, divergence)


if __name__ == "__main__":
    main()
