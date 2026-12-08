import tempfile
import unittest
from pathlib import Path

from support import FIXTURES, capture_output

# isort: split
import mooddiff_peers
import mooddiff_same_peer
from mood_trace import MoodEntry, MoodTrace, MoodValue, ThoughtListEntry, describe_thought_difference

RUN = FIXTURES / "run_moods"
OTHER_THOUGHTS = (
    "MNewColonyOptimism:0=10.00,SExpectations:4=24.00,SOpinionOfMyLover:0=6.00,SWearingDesiredApparel_Soft:0=1.00,"
    "SIdeoRoleEmpty:-1=NaN,"
)
TWO_CRASHES = "MCrashedTogether:0=0.00,MCrashedTogether:0=0.00," + OTHER_THOUGHTS
ONE_CRASH = "MCrashedTogether:0=0.00," + OTHER_THOUGHTS
EXPECTATIONS = "SExpectations:5=30.00,"
FIRST_VALUE = MoodValue("0.62000", "0.50000", "-2077250454")
CAPTURED_VALUE = MoodValue("0.73000", "0.50720", "1661158639")
EDITED_VALUE = MoodValue("0.71000", "0.50720", "905120377")


class MoodTraceReaderTest(unittest.TestCase):
    def test_parses_the_mood_trace_and_skips_the_partial_last_line(self) -> None:
        self.assertEqual(
            MoodTrace.read(RUN / "mood_client1.txt"),
            MoodTrace(
                moods=[
                    MoodEntry(0, 6, "589", FIRST_VALUE),
                    MoodEntry(0, 86, "658", CAPTURED_VALUE),
                    MoodEntry(1, 6, "589", FIRST_VALUE),
                    MoodEntry(1, 86, "658", EDITED_VALUE),
                    MoodEntry(1, 156, "589", FIRST_VALUE),
                ],
                thought_lists=[
                    ThoughtListEntry(0, 6, "589", EXPECTATIONS),
                    ThoughtListEntry(0, 86, "658", TWO_CRASHES),
                    ThoughtListEntry(1, 6, "589", EXPECTATIONS),
                    ThoughtListEntry(1, 86, "658", ONE_CRASH),
                ],
            ),
        )

    def test_parses_a_thought_list_line_with_an_empty_list(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            trace = Path(temp) / "mood_host.txt"
            trace.write_text("s2 3 123 0.62000 0.50000 17\nL s2 3 123 \n", encoding="utf-8")
            self.assertEqual(
                MoodTrace.read(trace),
                MoodTrace(
                    moods=[MoodEntry(2, 3, "123", MoodValue("0.62000", "0.50000", "17"))],
                    thought_lists=[ThoughtListEntry(2, 3, "123", "")],
                ),
            )

    def test_rejects_a_line_without_a_session(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            trace = Path(temp) / "mood_host.txt"
            trace.write_text("s0 3 123 0.62000 0.50000 1944109605\n3 123 0.62000 0.50000 1\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, r"mood_host.txt:2: unknown mood trace line: 3 123 0.62000"):
                MoodTrace.read(trace)

    def test_each_line_parser_rejects_the_other_line_kind(self) -> None:
        mood_line, thought_list_line = "s0 3 123 0.62000 0.50000 17", "L s0 3 123 SExpectations:5=30.00,"
        self.assertEqual(
            [
                MoodEntry.parse(mood_line),
                MoodEntry.parse(thought_list_line),
                ThoughtListEntry.parse(thought_list_line),
                ThoughtListEntry.parse(mood_line),
            ],
            [
                MoodEntry(0, 3, "123", MoodValue("0.62000", "0.50000", "17")),
                None,
                ThoughtListEntry(0, 3, "123", EXPECTATIONS),
                None,
            ],
        )


class ThoughtDifferenceTest(unittest.TestCase):
    def test_describes_nothing_for_a_missing_or_an_equal_list(self) -> None:
        crash_list = ThoughtListEntry(0, 86, "658", ONE_CRASH)
        self.assertEqual(
            [
                describe_thought_difference("host", None, "client1", crash_list),
                describe_thought_difference("host", crash_list, "client1", None),
                describe_thought_difference("host", crash_list, "client1", ThoughtListEntry(1, 80, "658", ONE_CRASH)),
            ],
            [[], [], []],
        )


class MoodDiffTest(unittest.TestCase):
    def test_prints_the_differences_between_two_peers(self) -> None:
        self.assertEqual(
            capture_output(mooddiff_peers.main, [str(RUN), "host", "client1"]),
            [
                "host session 0: 3 entries, client1 session 1: 3 entries, common 3",
                "DIFF tick=86 pawn=658  host inst=0.73000 lvl=0.50720 fp=1661158639"
                " | client1 inst=0.71000 lvl=0.50720 fp=905120377",
                "   only host (list@86): ['MCrashedTogether:0=0.00']",
                "   only client1 (list@86): []",
            ],
        )

    def test_prints_the_resimulated_tick_divergences_of_each_role(self) -> None:
        self.assertEqual(
            capture_output(mooddiff_same_peer.main, [str(RUN)]),
            [
                "client1: 1 resimulated tick divergences",
                "  tick=86 pawn=658 session 0 inst=0.73000 lvl=0.50720 fp=1661158639"
                " | session 1 inst=0.71000 lvl=0.50720 fp=905120377",
                "    only session 0 (list@86): ['MCrashedTogether:0=0.00']",
                "    only session 1 (list@86): []",
                "host: 0 resimulated tick divergences",
            ],
        )


if __name__ == "__main__":
    unittest.main()
