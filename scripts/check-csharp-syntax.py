#!/usr/bin/env python3
"""Fail on C# syntax errors in every add-in and test source file.

Revit 2026's API assemblies cannot be installed on a hosted CI runner, so the
add-in itself cannot be compiled in GitHub Actions. This script is the cheapest
guard that still catches the "it will not even parse" class of mistake (unbalanced
braces, broken strings, truncated expressions) before a Revit round trip.

It does not type-check; `tests/SmoothRoute.CoreTests` covers behaviour for the
Revit-free geometry/decision layer.

Usage (from the repository root):
    pip install tree_sitter tree_sitter_c_sharp
    python scripts/check-csharp-syntax.py
"""

from __future__ import annotations

import pathlib
import re
import sys

from tree_sitter import Language, Parser
import tree_sitter_c_sharp


# `$"... {cond ? "a" : "b"} ..."` does not compile: the ':' is read as a format specifier
# (CS8361/CS8076). tree-sitter parses it happily, so the C# compiler is the only thing that
# used to catch it — and only after a Revit round trip. Require the parentheses, as the rest
# of the codebase already does.
_HOLE = re.compile(r"\{([^{}]*)\}")


def unparenthesized_conditionals(path: pathlib.Path) -> list[tuple[int, str]]:
    found = []
    for number, line in enumerate(path.read_text().splitlines(), 1):
        if '$"' not in line and '$@"' not in line:
            continue
        for match in _HOLE.finditer(line):
            hole = match.group(1).strip()
            if " ? " in hole and " : " in hole and not hole.startswith("("):
                found.append((number, match.group(0)))
    return found


def main() -> int:
    root = pathlib.Path(__file__).resolve().parent.parent
    parser = Parser(Language(tree_sitter_c_sharp.language()))
    files = sorted(root.glob("revit/**/*.cs")) + sorted(root.glob("tests/**/*.cs"))
    if not files:
        print("No C# files found. Run this from a checkout of the repository.", file=sys.stderr)
        return 1
    broken = []
    for path in files:
        if parser.parse(path.read_bytes()).root_node.has_error:
            broken.append(path.relative_to(root))
    if broken:
        print(f"{len(broken)} of {len(files)} C# files have syntax errors:", file=sys.stderr)
        for path in broken:
            print(f"  {path}", file=sys.stderr)
        return 1
    conditionals = [(path, hit) for path in files for hit in unparenthesized_conditionals(path)]
    if conditionals:
        print(f"{len(conditionals)} interpolation hole(s) need parentheses around a conditional:", file=sys.stderr)
        for path, (number, hole) in conditionals:
            print(f"  {path.relative_to(root)}:{number}: {hole}", file=sys.stderr)
        return 1
    print(f"C# syntax OK: {len(files)} files parsed, 0 errors.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
