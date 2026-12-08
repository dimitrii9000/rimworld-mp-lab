import contextlib
import hashlib
import io
import os
import subprocess
import tempfile
import unicodedata
import unittest
from pathlib import Path

import support  # noqa: F401  (puts lab/tools on sys.path)

# isort: split
import hash_mods

NFC_NAME = unicodedata.normalize("NFC", "Café.xml")
NFD_NAME = unicodedata.normalize("NFD", "Café.xml")
LF_TEXT = b"<Defs>\n</Defs>\n"
CRLF_TEXT = b"<Defs>\r\n</Defs>\r\n"


def md5_of(data: bytes) -> str:
    return hashlib.md5(data, usedforsecurity=False).hexdigest()


def run_main(arguments: list[str]) -> tuple[int, list[str], list[str]]:
    """Runs hash_mods.main and returns the exit code, the printed lines and the error lines."""
    printed = io.StringIO()
    errors = io.StringIO()
    with contextlib.redirect_stdout(printed), contextlib.redirect_stderr(errors):
        exit_code = hash_mods.main(arguments)
    return exit_code, printed.getvalue().splitlines(), errors.getvalue().splitlines()


def write_files(root: Path, files: dict[str, bytes]) -> None:
    """Creates the files under the root; each key is a relative path with "/"."""
    for relative_path, data in files.items():
        path = root.joinpath(*relative_path.split("/"))
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)


def link_folder(link: Path, target: Path) -> None:
    """Makes the link point at the target folder: a directory junction on Windows, a symbolic link elsewhere."""
    if os.name != "nt":
        os.symlink(target, link, target_is_directory=True)
        return
    # A junction needs no admin rights or developer mode, unlike a symbolic link. The lab makes junctions too.
    subprocess.run(["cmd", "/c", "mklink", "/J", str(link), str(target)], check=True, capture_output=True)


class HashModsTest(unittest.TestCase):
    def setUp(self) -> None:
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.temp = Path(temp.name)

    def list_folder(self, name: str, files: dict[str, bytes]) -> Path:
        """Writes the files into a new folder, lists it with the tool and returns the list file."""
        folder = self.temp / name
        write_files(folder, files)
        out = self.temp / f"{name}.txt"
        exit_code, printed, errors = run_main(["list", str(folder), "--out", str(out)])
        self.assertEqual((exit_code, printed, errors), (0, [f"{hash_mods.format_file_count(len(files))} -> {out}"], []))
        return out

    def test_writes_sorted_nfc_paths_with_forward_slashes(self) -> None:
        out = self.list_folder("mods", {f"ModB/Defs/{NFD_NAME}": LF_TEXT, "ModA/About/About.xml": b"about"})
        self.assertEqual(
            out.read_bytes().decode("utf-8"),
            f"ModA/About/About.xml\t{md5_of(b'about')}\nModB/Defs/{NFC_NAME}\t{md5_of(LF_TEXT)}\n",
        )

    def test_nfd_and_nfc_names_of_the_same_file_match(self) -> None:
        list_a = self.list_folder("pc", {f"Mod/{NFC_NAME}": LF_TEXT})
        list_b = self.list_folder("mac", {f"Mod/{NFD_NAME}": LF_TEXT})
        self.assertEqual(run_main(["compare", str(list_a), str(list_b)]), (0, ["The lists match: 1 file in each."], []))

    def test_reports_only_in_a_only_in_b_and_different_with_exit_code_1(self) -> None:
        list_a = self.list_folder(
            "pc", {"Mod/Defs/Things.xml": LF_TEXT, "Mod/About/About.xml": b"about", "Old/About/About.xml": b"old"}
        )
        list_b = self.list_folder(
            "mac", {"Mod/Defs/Things.xml": CRLF_TEXT, "Mod/About/About.xml": b"about", "Mod/.DS_Store": b"finder"}
        )
        self.assertEqual(
            run_main(["compare", str(list_a), str(list_b)]),
            (
                1,
                [
                    f"Only in A ({list_a}): 1",
                    "  Old/About/About.xml",
                    f"Only in B ({list_b}): 1",
                    "  Mod/.DS_Store",
                    "Different: 1",
                    "  Mod/Defs/Things.xml",
                    "3 files in A, 3 files in B: 1 only in A, 1 only in B, 1 different.",
                ],
                [],
            ),
        )

    def test_returns_exit_code_2_for_a_missing_list(self) -> None:
        list_a = self.list_folder("pc", {"Mod/About/About.xml": b"about"})
        missing = self.temp / "missing.txt"
        exit_code, printed, errors = run_main(["compare", str(list_a), str(missing)])
        self.assertEqual((exit_code, printed, len(errors)), (2, [], 1))
        self.assertTrue(errors[0].startswith(f"ERROR: can't read the list {missing}: "), errors)

    def test_returns_exit_code_2_for_a_line_without_a_tab(self) -> None:
        list_a = self.list_folder("pc", {"Mod/About/About.xml": b"about"})
        broken = self.temp / "broken.txt"
        broken.write_text("Mod/About/About.xml 1234\n", encoding="utf-8")
        self.assertEqual(
            run_main(["compare", str(list_a), str(broken)]),
            (2, [], [f"ERROR: {broken}, line 1: expected <path><TAB><md5>, got 'Mod/About/About.xml 1234'"]),
        )

    def test_reads_a_list_with_a_bom_and_crlf_line_ends(self) -> None:
        list_a = self.list_folder("pc", {"Mod/About/About.xml": b"about"})
        edited = self.temp / "edited.txt"
        edited.write_bytes(b"\xef\xbb\xbf" + list_a.read_bytes().replace(b"\n", b"\r\n"))
        self.assertEqual(run_main(["compare", str(list_a), str(edited)]), (0, ["The lists match: 1 file in each."], []))

    def test_follows_a_folder_link_like_a_lab_junction(self) -> None:
        mods = self.temp / "game_mods"
        write_files(mods, {"Local/About/About.xml": b"local"})
        write_files(self.temp / "workshop" / "1000000001", {"About/About.xml": b"workshop"})
        link_folder(mods / "Harmony", self.temp / "workshop" / "1000000001")
        out = self.temp / "mods.txt"
        self.assertEqual(run_main(["list", str(mods), "--out", str(out)]), (0, [f"2 files -> {out}"], []))
        self.assertEqual(
            out.read_text(encoding="utf-8"),
            f"Harmony/About/About.xml\t{md5_of(b'workshop')}\nLocal/About/About.xml\t{md5_of(b'local')}\n",
        )

    def test_returns_exit_code_2_for_a_link_loop(self) -> None:
        mods = self.temp / "game_mods"
        write_files(mods, {"Mod/About/About.xml": b"about"})
        link_folder(mods / "Mod" / "Back", mods)
        exit_code, printed, errors = run_main(["list", str(mods)])
        self.assertEqual((exit_code, printed, len(errors)), (2, [], 1))
        self.assertTrue(errors[0].startswith(f"ERROR: link loop: {mods / 'Mod' / 'Back'} leads back to "), errors)

    def test_returns_exit_code_2_for_a_folder_that_does_not_exist(self) -> None:
        missing = self.temp / "no_mods"
        self.assertEqual(run_main(["list", str(missing)]), (2, [], [f"ERROR: not a folder: {missing}"]))


if __name__ == "__main__":
    unittest.main()
