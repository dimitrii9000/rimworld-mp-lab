"""Print the output of analyze_mods.py as one table line per mod, with risk flags.

Line format: <mpStatus> | <kind> | <workshopId> | <packageId> | <name> | <risks>
  kind:  XML (no DLLs), NATIVE (DLL uses Multiplayer's API), MPC (patched by Multiplayer Compatibility), DLL (other)
  risks: NO-<game version>-TAG, XMLERR<n>, MISSINGDEP:<ids>, DLC:<names>, INCOMPAT:<ids> (only against mods in
         the same analysis)
Lines starting with "!!" are mods that analyze_mods.py couldn't analyze (for example "not downloaded").

Examples:
  python -X utf8 report_analysis.py analysis.json
  python -X utf8 report_analysis.py analysis.json MISSINGDEP
"""

import argparse
import json
from enum import Enum
from pathlib import Path

from analyze_mods import ModAnalysis
from mod_meta import GAME_VERSION, OFFICIAL_PACKAGE_IDS, shorten_dlc_package_id

UNSUPPORTED_GAME_VERSION_RISK = f"NO-{GAME_VERSION}-TAG"


class MultiplayerSyncKind(Enum):
    """Says how a mod can affect Multiplayer: through XML only, or through which kind of DLL.

    The value is the label in the kind column of the report.
    """

    XML_ONLY = "XML"
    MULTIPLAYER_API = "NATIVE"
    MPCOMPAT_PATCHED = "MPC"
    UNPATCHED_DLL = "DLL"


def list_risks(record: ModAnalysis, analysed_ids: set[str]) -> list[str]:
    """Returns the risk flags of one analyzed mod."""
    risks = []
    if GAME_VERSION not in record["supportedVersions"]:
        risks.append(UNSUPPORTED_GAME_VERSION_RISK)
    if record["xmlErrorCount"]:
        risks.append(f"XMLERR{record['xmlErrorCount']}")
    known = analysed_ids | OFFICIAL_PACKAGE_IDS
    missing = [dependency["packageId"] for dependency in record["deps"] if dependency["packageId"] not in known]
    if missing:
        risks.append("MISSINGDEP:" + ",".join(missing))
    if record["hardDlcDeps"]:
        risks.append("DLC:" + ",".join(shorten_dlc_package_id(package_id) for package_id in record["hardDlcDeps"]))
    incompatible = [other for other in record["incompatibleWith"] if other in analysed_ids]
    if incompatible:
        risks.append("INCOMPAT:" + ",".join(incompatible))
    return risks


def classify_mod_kind(record: ModAnalysis) -> MultiplayerSyncKind:
    """Returns the kind of one analyzed mod."""
    if record["xmlOnly"]:
        return MultiplayerSyncKind.XML_ONLY
    if record["nativeMpApi"]:
        return MultiplayerSyncKind.MULTIPLAYER_API
    if record["mpCompatPatch"]:
        return MultiplayerSyncKind.MPCOMPAT_PATCHED
    return MultiplayerSyncKind.UNPATCHED_DLL


def format_report_line(record: ModAnalysis, analysed_ids: set[str]) -> str:
    """Returns the table line of one record."""
    if "error" in record:
        return f"!! {record['workshopId']} {record['error']}"
    status = record["mpStatus"] if record["mpStatus"] is not None else "-"
    package_id = (record["packageId"] or "")[:45]
    name = (record["name"] or "")[:42]
    risks = " ".join(list_risks(record, analysed_ids))
    kind = classify_mod_kind(record).value
    return f"{status} | {kind:6} | {record['workshopId']:>10} | {package_id:45} | {name:42} | {risks}"


def main(argv: list[str] | None = None) -> None:
    """Prints the table."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("analysis", type=Path, help="JSON written by analyze_mods.py")
    parser.add_argument("filter", nargs="?", default="", help="print only lines that contain this text")
    args = parser.parse_args(argv)
    records: list[ModAnalysis] = json.loads(args.analysis.read_text(encoding="utf-8"))
    analysed_ids = {record["packageId"] for record in records if record.get("packageId")}
    for record in sorted(records, key=lambda record: (record.get("name") or "").lower()):
        line = format_report_line(record, analysed_ids)
        # A mod that could not be analyzed needs attention whatever the filter is.
        if "error" in record or args.filter in line:
            print(line)


if __name__ == "__main__":
    main()
