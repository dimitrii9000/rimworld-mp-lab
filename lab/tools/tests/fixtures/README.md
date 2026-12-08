# Test fixtures

Sample input files for the unit tests in `lab/tools/tests`. They're cut-down state snapshots and mood
traces from a lab run, plus hand-made lines for the cases that run didn't cover.

## run_snapshots and run_moods

Captured from a lab run on 2026-12-07 (minimal profile: Core, DLC, Harmony, Prepatcher, Multiplayer and the
harness), then cut to a few lines. lab/tools/state_snapshot.py and lab/tools/mood_trace.py describe the
formats.

Captured lines: the M0, T, A and LBC lines of the host snapshots at ticks 2000 and 4000, and the session 0 lines
of mood_host.txt.

Hand-made, because the captured run had only one map and no power net, motes, Vehicle Framework or rejoins:
- the T- (mote), P and V lines, and map 1 ("M1 Site") with the captured line T2689;
- the state_client1 files, which start as copies of the host files:
  - 0002000_s0.txt has another mote id and another V rh value (the ignore rules skip both);
  - 0004000_s0.txt has one edited value: "A0 Home n=1" on map 1;
  - 0004000_s1.txt has another mote id, a BOM and CRLF line ends;
- mood_client1.txt: session 0 is the first 4 host lines. Session 1 is a copy of the host lines with one edited
  mood line (pawn 658, tick 86) and one MCrashedTogether item removed from its thought list. The file ends with
  a truncated mood line that has no newline, on purpose.
