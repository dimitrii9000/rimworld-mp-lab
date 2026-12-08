import unittest

from support import FIXTURES, capture_output

# isort: split
import desync_diff
import desync_trace_diff
from desync_trace_diff import OpinionDump
from multiplayer_trace import TraceEntry, normalize_frame, parse_trace_entries

REPORT = FIXTURES / "desync_report"
OPINIONS = FIXTURES / "run_opinions"
JOB_SIGNATURE = "Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage <- Verse.AI.Pawn_JobTracker.DetermineNextJob"


class TraceParserTest(unittest.TestCase):
    def test_parses_the_host_traces_of_a_desync_report(self) -> None:
        entries = parse_trace_entries((REPORT / "host_traces.txt").read_text(encoding="utf-8"))
        self.assertEqual(
            [
                (
                    entry.index,
                    entry.tick,
                    entry.hash,
                    entry.info,
                    len(entry.stack),
                    entry.random_state,
                    entry.subject,
                    entry.game_frames,
                )
                for entry in entries
            ],
            [
                (
                    0,
                    2941,
                    "1400737601",
                    "3437 Human131 HostBot's faction 19 7002111944150 ",
                    8,
                    "7002111944150",
                    "3437 Human131 HostBot's faction",
                    [
                        "RimWorld.InspirationHandler.CheckStartRandomInspiration",
                        "Verse.AI.Pawn_MindState.MindStateTickInterval",
                        "Verse.Pawn.TickInterval",
                    ],
                ),
                (
                    1,
                    2941,
                    "-1968400245",
                    "3434 MonitorLizard16620 HostBot's faction 23 747620336967567 ",
                    5,
                    "747620336967567",
                    "3434 MonitorLizard16620 HostBot's faction",
                    [
                        "Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage",
                        "Verse.AI.Pawn_JobTracker.DetermineNextJob",
                    ],
                ),
                (
                    2,
                    2942,
                    "1634055146",
                    "3435 0 HostBot's faction 24 764173140926351 ",
                    3,
                    "764173140926351",
                    "3435 0 HostBot's faction",
                    ["RimWorld.UniqueIDsManager.GetNextJobID", "Verse.JobMaker.MakeJob"],
                ),
            ],
        )

    def test_normalizes_the_frames_of_harmony_wrappers(self) -> None:
        lines = [
            "at (wrapper dynamic-method) MonoMod.Utils.DynamicMethodDefinition.Verse.Pawn.TickInterval_Patch1 "
            "(Verse.Pawn,int) [0x004b5] in <024a0e6ec8c2437ead047b6279389c23>:0",
            "at (wrapper runtime-invoke) object.runtime_invoke_void__this__ (object,intptr,intptr,intptr) "
            "[0x0006e] in <51fded79cd284d4d911c5949aff4cb21>:0",
            "at Verse.Rand.Range (int,int) [0x00017] in <61e4173561894da49d210260257b5097>:0",
        ]
        self.assertEqual(
            [normalize_frame(line) for line in lines],
            ["Verse.Pawn.TickInterval", "object.runtime_invoke_void__this__", "Verse.Rand.Range"],
        )

    def test_builds_the_signature_from_the_top_game_frames(self) -> None:
        entry = TraceEntry(
            0,
            1,
            "0",
            "info",
            [
                "at Verse.Rand.Range (int,int)",
                "at A.B ()",
                "at C.D ()",
                "at Multiplayer.Client.X ()",
                "at E.F ()",
                "at G.H ()",
                "at I.J ()",
            ],
        )
        self.assertEqual(entry.build_signature(), "A.B <- C.D <- E.F <- G.H")


class DesyncDiffTest(unittest.TestCase):
    def test_prints_the_first_divergence_of_the_report(self) -> None:
        lines = capture_output(desync_diff.main, [str(REPORT), "1"])
        host = parse_trace_entries((REPORT / "host_traces.txt").read_text(encoding="utf-8"))
        local = parse_trace_entries((REPORT / "local_traces.txt").read_text(encoding="utf-8"))
        self.assertEqual(
            lines,
            [
                "###Tick Data###",
                "Arbiter Connected And Playing|||False",
                "Last Valid Tick - Local|||2821",
                "Last Valid Tick - Arbiter|||False",
                "###Version Data###",
                "",
                "FIRST DIVERGENCE at trace #1 (tick 2941 local / 2941 host)",
                "  local: 3434 MonitorLizard16620 HostBot's faction 23 747624631934863 ",
                "  host : 3434 MonitorLizard16620 HostBot's faction 23 747620336967567 ",
                f"  local signature: {JOB_SIGNATURE}",
                f"  host  signature: {JOB_SIGNATURE}",
                "",
                "--- local stack ---",
                *local[1].stack,
                "",
                "--- host stack ---",
                *host[1].stack,
                "",
                "--- preceding (matching) entries ---",
                "#0 t2941 3437 Human131 HostBot's faction 19 7002111944150  :: "
                "RimWorld.InspirationHandler.CheckStartRandomInspiration <- "
                "Verse.AI.Pawn_MindState.MindStateTickInterval <- Verse.Pawn.TickInterval",
            ],
        )


class DesyncTraceDiffTest(unittest.TestCase):
    def test_prints_the_first_different_trace_of_two_dumps(self) -> None:
        lines = capture_output(
            desync_trace_diff.main,
            [str(OPINIONS / "opdump_host_2941.txt"), str(OPINIONS / "opdump_client1_2941.txt"), "0"],
        )
        self.assertEqual(
            lines,
            [
                "first: opinion 2941 cmd=18 world=180 traces=3",
                "second: opinion 2941 cmd=17 world=180 traces=3",
                "FIRST DIVERGENCE at trace #1",
                ">>first #1 3434 MonitorLizard16620 HostBot's faction 23 747620336967567 ",
                "        Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage",
                "        Verse.AI.Pawn_JobTracker.DetermineNextJob",
                ">>second #1 3434 MonitorLizard16620 HostBot's faction 23 747624631934863 ",
                "        Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage",
                "        Verse.AI.Pawn_JobTracker.DetermineNextJob",
            ],
        )

    def test_ignores_tick_loop_frames_that_differ(self) -> None:
        # Trace 1 of the client ends in a different Multiplayer tick-loop frame. Only its random state differs.
        host = OpinionDump.read(OPINIONS / "opdump_host_2941.txt").traces
        client = OpinionDump.read(OPINIONS / "opdump_client1_2941.txt").traces
        self.assertEqual(
            [first.is_same_trace(second) for first, second in zip(host, client, strict=True)],
            [True, False, True],
        )


if __name__ == "__main__":
    unittest.main()
