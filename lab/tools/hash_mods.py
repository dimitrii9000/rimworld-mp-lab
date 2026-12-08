"""Hash every file in a Mods folder, so you can check that two computers run the same mod files.

Multiplayer needs byte-identical mods on every machine. Run "list" on each computer, bring both lists to
one machine and run "compare". It runs on Windows and macOS with Python 3.9 or newer, no packages needed.

list <Mods folder> [--out FILE]
  Writes one line per file: the path relative to the folder, a tab and the file's MD5 hash, sorted by
  path. Paths use forward slashes and the Unicode NFC form. macOS can store a name like "é" in another
  form (NFD) than Windows does, so NFC makes the same name give the same line on both systems.
  It hashes every file under the folder, hidden files included, so a .DS_Store file that Finder made on
  a Mac shows up in a compare too. It follows symbolic links and directory junctions, so for a lab
  Mods folder made of junctions it hashes the real mod files behind them.
  It never skips a file silently: a broken link, a link loop or a file it can't read stops it with an
  error. Without --out it prints the list. Prefer --out on Windows, because a PowerShell redirect (>)
  rewrites the text as UTF-16.

compare <list A> <list B>
  Prints the files that only list A has, the files that only list B has and the files whose hashes
  differ. It exits with 0 when the lists match, 1 when anything differs and 2 on an error, for
  example a missing list file or a line it can't read.

Examples:
  python -X utf8 hash_mods.py list "<Steam library>\\steamapps\\common\\RimWorld\\Mods" --out pc.txt
  python3 -X utf8 hash_mods.py list /Applications/RimWorld.app/Mods --out mac.txt
  python -X utf8 hash_mods.py compare pc.txt mac.txt
"""

# The Python 3 of macOS is 3.9, which needs this import for the "Path | None" annotations.
from __future__ import annotations

import argparse
import hashlib
import os
import sys
import unicodedata
from collections.abc import Iterator
from dataclasses import dataclass
from pathlib import Path

HASH_CHUNK_BYTES = 1024 * 1024
LIST_SEPARATOR = "\t"
EXIT_LISTS_MATCH = 0
EXIT_LISTS_DIFFER = 1
EXIT_ERROR = 2


class HashListError(Exception):
    """A folder or a list file that the tool can't read completely."""


@dataclass(frozen=True)
class HashListDifference:
    """The paths that differ between two hash lists, each tuple sorted."""

    only_in_a: tuple[str, ...]
    only_in_b: tuple[str, ...]
    different: tuple[str, ...]

    @property
    def is_empty(self) -> bool:
        return not (self.only_in_a or self.only_in_b or self.different)

    def format_report(self, name_a: str, name_b: str) -> list[str]:
        """Returns the report lines: one block per kind of difference that has paths."""
        lines: list[str] = []
        for title, paths in (
            (f"Only in A ({name_a})", self.only_in_a),
            (f"Only in B ({name_b})", self.only_in_b),
            ("Different", self.different),
        ):
            if not paths:
                continue
            lines.append(f"{title}: {len(paths)}")
            lines.extend(f"  {path}" for path in paths)
        return lines


def format_file_count(count: int) -> str:
    """Returns "1 file" or "<count> files"."""
    return "1 file" if count == 1 else f"{count} files"


def normalize_relative_path(parts: tuple[str, ...]) -> str:
    """Returns the path parts joined with "/" in Unicode NFC form.

    Example: ("Textures", "Cafe" + U+0301) -> "Textures/Café" with the single code point U+00E9.
    """
    return unicodedata.normalize("NFC", "/".join(parts))


def hash_file(path: Path) -> str:
    """Returns the MD5 hex digest of the file's bytes."""
    digest = hashlib.md5(usedforsecurity=False)
    with path.open("rb") as file:
        for chunk in iter(lambda: file.read(HASH_CHUNK_BYTES), b""):
            digest.update(chunk)
    return digest.hexdigest()


def walk_files(
    folder: Path, parts: tuple[str, ...], ancestors: frozenset[str]
) -> Iterator[tuple[tuple[str, ...], Path]]:
    """Yields (relative path parts, path) for every file under the folder, through links and junctions.

    Raises HashListError for a link loop and for an entry that is neither a file nor a folder, such as a
    broken link.
    """
    real_folder = os.path.realpath(folder)
    if real_folder in ancestors:
        raise HashListError(f"link loop: {folder} leads back to {real_folder}")
    inner_ancestors = ancestors | {real_folder}
    try:
        entries = sorted(os.scandir(folder), key=lambda entry: entry.name)
    except OSError as error:
        raise HashListError(f"can't read the folder {folder}: {error}") from error
    for entry in entries:
        entry_parts = (*parts, entry.name)
        if entry.is_dir():
            yield from walk_files(Path(entry.path), entry_parts, inner_ancestors)
        elif entry.is_file():
            yield entry_parts, Path(entry.path)
        else:
            raise HashListError(f"not a file or a folder (a broken link?): {entry.path}")


def collect_file_hashes(root: Path) -> dict[str, str]:
    """Returns the MD5 hash of every file under the root, by normalized relative path."""
    if not root.is_dir():
        raise HashListError(f"not a folder: {root}")
    hashes: dict[str, str] = {}
    for parts, path in walk_files(root, (), frozenset()):
        relative_path = normalize_relative_path(parts)
        if relative_path in hashes:
            raise HashListError(f"two files have the same name after NFC normalization: {relative_path}")
        try:
            hashes[relative_path] = hash_file(path)
        except OSError as error:
            raise HashListError(f"can't read the file {path}: {error}") from error
    return hashes


def format_hash_list(hashes: dict[str, str]) -> str:
    """Returns the list text: one "path<TAB>md5" line per file, sorted by path."""
    return "".join(f"{path}{LIST_SEPARATOR}{hashes[path]}\n" for path in sorted(hashes))


def read_hash_list(path: Path) -> dict[str, str]:
    """Returns the hashes of a list file by path. Accepts a BOM and CRLF line ends."""
    try:
        text = path.read_text(encoding="utf-8-sig")
    except (OSError, UnicodeDecodeError) as error:
        raise HashListError(f"can't read the list {path}: {error}") from error
    hashes: dict[str, str] = {}
    for number, line in enumerate(text.splitlines(), start=1):
        if not line:
            continue
        relative_path, separator, digest = line.rpartition(LIST_SEPARATOR)
        if not separator or not relative_path or not digest:
            raise HashListError(f"{path}, line {number}: expected <path><TAB><md5>, got {line!r}")
        relative_path = unicodedata.normalize("NFC", relative_path)
        if relative_path in hashes:
            raise HashListError(f"{path}, line {number}: the path is listed twice: {relative_path}")
        hashes[relative_path] = digest.lower()
    return hashes


def compare_hash_lists(list_a: dict[str, str], list_b: dict[str, str]) -> HashListDifference:
    """Returns the paths only in A, only in B, and in both with different hashes."""
    shared = list_a.keys() & list_b.keys()
    return HashListDifference(
        only_in_a=tuple(sorted(list_a.keys() - list_b.keys())),
        only_in_b=tuple(sorted(list_b.keys() - list_a.keys())),
        different=tuple(sorted(path for path in shared if list_a[path] != list_b[path])),
    )


def write_hash_list(root: Path, out: Path | None) -> None:
    """Writes the hash list of the folder to the out file, or prints it when out is None."""
    hashes = collect_file_hashes(root)
    text = format_hash_list(hashes)
    if out is None:
        # UTF-8 and "\n" on every system, so a printed list matches a written one.
        sys.stdout.reconfigure(encoding="utf-8", newline="\n")
        sys.stdout.write(text)
        return
    out.write_text(text, encoding="utf-8", newline="\n")
    print(f"{format_file_count(len(hashes))} -> {out}")


def report_comparison(path_a: Path, path_b: Path) -> int:
    """Prints the differences of two list files and returns the exit code."""
    list_a = read_hash_list(path_a)
    list_b = read_hash_list(path_b)
    difference = compare_hash_lists(list_a, list_b)
    if difference.is_empty:
        print(f"The lists match: {format_file_count(len(list_a))} in each.")
        return EXIT_LISTS_MATCH
    print("\n".join(difference.format_report(str(path_a), str(path_b))))
    print(
        f"{format_file_count(len(list_a))} in A, {format_file_count(len(list_b))} in B:"
        f" {len(difference.only_in_a)} only in A, {len(difference.only_in_b)} only in B,"
        f" {len(difference.different)} different."
    )
    return EXIT_LISTS_DIFFER


def main(argv: list[str] | None = None) -> int:
    """Runs list or compare and returns the exit code."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    list_command = commands.add_parser("list", help="write the hash list of a Mods folder")
    list_command.add_argument("folder", type=Path, help="the Mods folder")
    list_command.add_argument("--out", type=Path, help="write the list to this file instead of printing it")
    compare_command = commands.add_parser("compare", help="compare two hash lists")
    compare_command.add_argument("list_a", type=Path, help="the first list file")
    compare_command.add_argument("list_b", type=Path, help="the second list file")
    args = parser.parse_args(argv)
    try:
        if args.command == "list":
            write_hash_list(args.folder, args.out)
            return EXIT_LISTS_MATCH
        return report_comparison(args.list_a, args.list_b)
    except HashListError as error:
        print(f"ERROR: {error}", file=sys.stderr)
        return EXIT_ERROR


if __name__ == "__main__":
    sys.exit(main())
