#!/usr/bin/env python3
"""Catch the most common "it compiled on my machine only" mistake without Revit.

Revit 2026 assemblies cannot be installed in CI, so the add-in is never compiled
there. A missing `using` is invisible until a real build, which costs a full
update round trip (the exact failure mode behind CS0246 'Pipe' / CS0122 'Conduit').

This checker does one narrow thing: if a file uses a well-known Revit MEP type in
type position, it must import the namespace that publishes it (or fully qualify it).
Comments and string literals are ignored.

Usage:
    python scripts/check-revit-usings.py
"""

from __future__ import annotations

import pathlib
import re
import sys

# type name -> (namespace, regex that looks like a *type* use)
TYPES = {
    "Pipe": (
        "Autodesk.Revit.DB.Plumbing",
        r"(\bis\s+(not\s+)?Pipe\b|\bas\s+Pipe\b|\btypeof\s*\(\s*Pipe\s*\)|\bnew\s+Pipe\s*\(|\bPipe\s*[{(]|\bPipe\s+[A-Za-z_]|<Pipe>|\bPipe\[\])",
    ),
    "Duct": (
        "Autodesk.Revit.DB.Mechanical",
        r"(\bis\s+(not\s+)?Duct\b|\bas\s+Duct\b|\btypeof\s*\(\s*Duct\s*\)|\bnew\s+Duct\s*\(|\bDuct\s*[{(]|\bDuct\s+[A-Za-z_]|<Duct>|\bDuct\[\])",
    ),
    "Conduit": (
        "Autodesk.Revit.DB.Electrical",
        r"(\bis\s+(not\s+)?Conduit\b|\bas\s+Conduit\b|\btypeof\s*\(\s*Conduit\s*\)|\bnew\s+Conduit\s*\(|\bConduit\s*[{(]|\bConduit\s+[A-Za-z_]|<Conduit>|\bConduit\[\])",
    ),
}


def strip_comments_and_strings(text: str) -> str:
    out: list[str] = []
    i, n = 0, len(text)
    while i < n:
        if text.startswith("//", i):
            while i < n and text[i] != "\n":
                i += 1
        elif text.startswith("/*", i):
            i = text.find("*/", i + 2)
            i = n if i < 0 else i + 2
        elif text.startswith('@"', i) or text.startswith('$@"', i):
            i = text.find('"', i) + 1
            while i < n:
                if text[i] == '"':
                    if i + 1 < n and text[i + 1] == '"':
                        i += 2
                        continue
                    i += 1
                    break
                i += 1
        elif text[i] == '"':
            i += 1
            while i < n and text[i] != '"':
                i += 2 if text[i] == "\\" else 1
            i += 1
        else:
            out.append(text[i])
            i += 1
    return "".join(out)


def main() -> int:
    root = pathlib.Path(__file__).resolve().parent.parent
    files = sorted(root.glob("revit/**/*.cs"))
    if not files:
        print("No C# files found; run from a checkout.", file=sys.stderr)
        return 1
    problems: list[str] = []
    for path in files:
        raw = path.read_text(encoding="utf-8", errors="replace")
        code = strip_comments_and_strings(raw)
        for type_name, (namespace, pattern) in TYPES.items():
            if namespace in code:
                continue  # imported
            if f"Autodesk.Revit.DB.{type_name}" in code.replace(f"Autodesk.Revit.DB.{namespace.split('.')[-1]}", ""):
                pass
            uses = re.search(pattern, code)
            if not uses:
                continue
            snippet = code[max(0, uses.start() - 40): uses.end() + 20].replace("\n", " ").strip()
            problems.append(f"{path.relative_to(root)}: uses '{type_name}' in type position without "
                            f"'using {namespace};'  ...{snippet}...")
    if problems:
        print(f"{len(problems)} file(s) look like they are missing a Revit namespace import:", file=sys.stderr)
        for problem in problems:
            print(f"  {problem}", file=sys.stderr)
        print("\nAdd the using directive (or fully qualify the type). This check is a heuristic.", file=sys.stderr)
        return 1
    print(f"Revit MEP type imports OK: {len(files)} files checked.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
