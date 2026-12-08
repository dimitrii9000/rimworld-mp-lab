"""Find the first trace that differs between host and local in a Multiplayer desync report.

Input: the desync report zip that Multiplayer writes, unchanged (<save data folder>/MpDesyncs/Desync-NN.zip),
or its unpacked folder.
Prints the report summary and the first differing trace entry of both sides with stacks. It also prints a
signature of the top game frames (see multiplayer_trace.py). The signature groups desyncs across runs.

Examples:
  python -X utf8 desync_diff.py <run>/sd_client1/MpDesyncs/Desync-00.zip
  python -X utf8 desync_diff.py <unpacked folder> 6
"""

import argparse
import zipfile
from pathlib import Path

from multiplayer_trace import TraceEntry, parse_trace_entries

SUMMARY_LINE_COUNT = 6
RAW_TRACE_LINE_COUNT = 16
STACK_LINE_COUNT = 25


def read_desync_report(source: Path) -> dict[str, str]:
    """Returns the text of every file of a report zip or of its unpacked folder, by file name."""
    if source.is_dir():
        return {
            path.name: path.read_text(encoding="utf-8", errors="replace") for path in source.iterdir() if path.is_file()
        }
    with zipfile.ZipFile(source) as report:
        return {name: report.read(name).decode("utf-8", "replace") for name in report.namelist()}


def find_first_divergence(local: list[TraceEntry], host: list[TraceEntry]) -> tuple[TraceEntry, TraceEntry] | None:
    """Returns the first local entry whose host entry with the same index has another hash, with that host entry."""
    host_by_index = {entry.index: entry for entry in host}
    for local_entry in local:
        host_entry = host_by_index.get(local_entry.index)
        if host_entry is not None and host_entry.hash != local_entry.hash:
            return local_entry, host_entry
    return None


def print_divergence(local: list[TraceEntry], local_entry: TraceEntry, host_entry: TraceEntry, context: int) -> None:
    """Prints the two differing entries, their stacks and the matching entries before them."""
    print(f"\nFIRST DIVERGENCE at trace #{local_entry.index} (tick {local_entry.tick} local / {host_entry.tick} host)")
    print(f"  local: {local_entry.info}\n  host : {host_entry.info}")
    print("  local signature:", local_entry.build_signature())
    print("  host  signature:", host_entry.build_signature())
    print("\n--- local stack ---\n" + "\n".join(local_entry.stack[:STACK_LINE_COUNT]))
    print("\n--- host stack ---\n" + "\n".join(host_entry.stack[:STACK_LINE_COUNT]))
    preceding = [entry for entry in local if local_entry.index - context <= entry.index < local_entry.index]
    if preceding:
        print("\n--- preceding (matching) entries ---")
        for entry in preceding:
            print(f"#{entry.index} t{entry.tick} {entry.info} :: {entry.build_signature()}")


def main(argv: list[str] | None = None) -> None:
    """Prints the summary and the first divergence of one report."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("report", type=Path, help="Desync-NN.zip or the unpacked report folder")
    parser.add_argument(
        "context", nargs="?", type=int, default=3, help="matching entries to show before the divergence (default 3)"
    )
    args = parser.parse_args(argv)
    files = read_desync_report(args.report)
    summary = files.get("desync_info", "")
    print("\n".join(line for line in summary.splitlines()[:SUMMARY_LINE_COUNT] if line.strip()))
    local_text = files.get("local_traces.txt", "")
    local = parse_trace_entries(local_text)
    host = parse_trace_entries(files.get("host_traces.txt", ""))
    if not host:
        print("\nHost traces are not available. The local first desynced trace follows:")
        print("\n".join(local_text.splitlines()[:RAW_TRACE_LINE_COUNT]))
        return
    divergence = find_first_divergence(local, host)
    if divergence is None:
        print(
            "\nNo trace entry differs within the common range. The desync is in the random states of commands"
            " or outside the traced window."
        )
        return
    print_divergence(local, *divergence, args.context)


if __name__ == "__main__":
    main()
