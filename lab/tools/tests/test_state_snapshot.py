import tempfile
import unittest
from pathlib import Path

from support import FIXTURES, capture_output

# isort: split
import statediff
from state_snapshot import SnapshotKey, SnapshotLine, SnapshotSpec, read_snapshot_lines

RUN = FIXTURES / "run_snapshots"
HOST_SNAPSHOT_LINES = [
    SnapshotLine(0, "M0 Settlement"),
    SnapshotLine(
        0,
        "T658 Human p=131,110 n=1 hp=-1 job=GotoWander a=(131, 0, 114) b=null toil=0 left=-148 inv=0 carry=-1"
        " md=0.69440 mem=3/10.000 mb=0,0,0,",
    ),
    SnapshotLine(0, "T1762 Luciferium p=198,210 n=10 hp=50 f=1 st=0"),
    SnapshotLine(0, "T1837 Door p=137,49 n=1 hp=148 f=0 o=0"),
    SnapshotLine(
        0,
        "T2240 LabradorRetriever p=125,107 n=1 hp=-1 job=Wait_MaintainPosture a=null b=null toil=0 left=-1 inv=0"
        " carry=-1",
    ),
    SnapshotLine(0, "T2489 Plant_Grass p=162,134 n=1 hp=65"),
    SnapshotLine(0, "P0 c=3101+, b=3102:600,"),
    SnapshotLine(0, "A0 Home n=0 h=0"),
    SnapshotLine(0, "A1 Build roof n=0 h=0"),
    SnapshotLine(0, "LBC n=0 orderHash=17"),
    SnapshotLine(0, "V VehicleRegions dirty=0 grid=1 regions=40 invalidCells=0 rooms=12 ph=8812"),
    SnapshotLine(1, "M1 Site"),
    SnapshotLine(1, "T2689 Plant_Grass p=117,53 n=1 hp=65"),
    SnapshotLine(1, "P0 c=3201+, b="),
    SnapshotLine(1, "A0 Home n=0 h=0"),
    SnapshotLine(1, "LBC n=0 orderHash=17"),
    SnapshotLine(1, "V VehicleRegions dirty=0 grid=1 regions=4 invalidCells=0 rooms=1 ph=40"),
]


def run_statediff(arguments: list[str]) -> list[str]:
    """Runs statediff.main on the fixture run and returns the printed lines."""
    return capture_output(statediff.main, [str(RUN), *arguments])


class SnapshotReaderTest(unittest.TestCase):
    def test_parses_the_snapshot_with_the_ignore_rules(self) -> None:
        self.assertEqual(read_snapshot_lines(RUN / "state_host" / "0004000_s0.txt"), HOST_SNAPSHOT_LINES)

    def test_parses_a_snapshot_with_bom_and_crlf(self) -> None:
        self.assertEqual(read_snapshot_lines(RUN / "state_client1" / "0004000_s1.txt"), HOST_SNAPSHOT_LINES)

    def test_drops_the_process_local_vehicle_fields(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            snapshot = Path(temp) / "0000010_s0.txt"
            snapshot.write_text(
                "M3 Settlement\n"
                "V VehicleRegions next=80 dirty=0 grid=1 regions=40 invalidCells=0 rooms=12 rh=-60 ph=8812 gh=999"
                " ids=4,5,6...\n"
                "T-12 Mote_Speech p=1,1 n=1 hp=0\n",
                encoding="utf-8",
            )
            self.assertEqual(
                read_snapshot_lines(snapshot),
                [
                    SnapshotLine(3, "M3 Settlement"),
                    SnapshotLine(3, "V VehicleRegions dirty=0 grid=1 regions=40 invalidCells=0 rooms=12 ph=8812"),
                ],
            )

    def test_rejects_a_line_before_the_first_map_line(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            snapshot = Path(temp) / "0000010_s0.txt"
            snapshot.write_text("T101 Steel p=10,12 n=70 hp=100 f=0 st=1\nM0 Settlement\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, r"0000010_s0.txt:1: line before the first map line: T101 Steel"):
                read_snapshot_lines(snapshot)

    def test_names_the_object_of_each_line_kind(self) -> None:
        self.assertEqual(
            [line.describe_object() for line in HOST_SNAPSHOT_LINES],
            [
                "map 0",
                "map 0, T 658",
                "map 0, T 1762",
                "map 0, T 1837",
                "map 0, T 2240",
                "map 0, T 2489",
                "map 0, P 0",
                "map 0, A 0",
                "map 0, A 1",
                "map 0, LBC",
                "map 0, V VehicleRegions",
                "map 1",
                "map 1, T 2689",
                "map 1, P 0",
                "map 1, A 0",
                "map 1, LBC",
                "map 1, V VehicleRegions",
            ],
        )

    def test_lists_the_snapshot_files_of_a_spec(self) -> None:
        self.assertEqual(
            [SnapshotSpec.parse(text).list_files(RUN) for text in ("client1", "client1:1")],
            [
                {
                    SnapshotKey(2000, 0): RUN / "state_client1" / "0002000_s0.txt",
                    SnapshotKey(4000, 0): RUN / "state_client1" / "0004000_s0.txt",
                    SnapshotKey(4000, 1): RUN / "state_client1" / "0004000_s1.txt",
                },
                {SnapshotKey(4000, 1): RUN / "state_client1" / "0004000_s1.txt"},
            ],
        )


class StatediffTest(unittest.TestCase):
    def test_prints_a_difference_in_a_repeated_line_kind(self) -> None:
        # Both maps write an "A0" line. Only the line of the second map differs.
        self.assertEqual(
            run_statediff(["host", "client1:0"]),
            [
                "host: 2 snapshots, client1:0: 2, common: 2 (2000..4000)",
                "FIRST DIFF at tick 4000 (last equal: 2000)",
                "  map 1, A 0",
                "        host: A0 Home n=0 h=0",
                "   client1:0: A0 Home n=1 h=0",
            ],
        )

    def test_takes_the_latest_session_per_tick(self) -> None:
        # At tick 2000 the two peers differ only in the lines and fields that the ignore rules skip.
        self.assertEqual(
            run_statediff(["host", "client1"]),
            ["host: 2 snapshots, client1: 2, common: 2 (2000..4000)", "no difference in common snapshots"],
        )

    def test_counts_every_snapshot_pair_with_the_all_sessions_option(self) -> None:
        self.assertEqual(
            run_statediff(["host", "client1", "--all-sessions"]),
            [
                "DIFF at tick 4000: host session 0 (17 lines) vs client1 session 0 (17 lines), 1 differing",
                "  map 1, A 0",
                "        host: A0 Home n=0 h=0",
                "     client1: A0 Home n=1 h=0",
                "equal 2, different 1",
            ],
        )


if __name__ == "__main__":
    unittest.main()
