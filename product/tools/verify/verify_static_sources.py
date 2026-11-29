#!/usr/bin/env python3
"""Read-only static integrity checks for the MSE APEX source tree.

This intentionally never imports project scripts, compiles C#, runs tests,
starts services, contacts exchanges, or reads environment credentials.
"""

from __future__ import annotations

import argparse
import ast
import json
import re
import sys
import tokenize
from pathlib import Path
import xml.etree.ElementTree as ET


BASELINE_MINIMUMS = {"python": 86, "json": 132, "csproj": 11, "solution": 2}
SKIP_DIRECTORIES = {".git", ".venv", "venv", "node_modules", "bin", "obj", "__pycache__"}
SOLUTION_REFERENCE = re.compile(r'^Project\([^\n]+?\)\s*=\s*"[^"]+",\s*"([^"]+\.csproj)"', re.M | re.I)


def source_files(root: Path, suffix: str) -> list[Path]:
    return sorted(
        path for path in root.rglob("*" + suffix)
        if path.is_file() and not SKIP_DIRECTORIES.intersection(path.relative_to(root).parts)
    )


def check(root: Path) -> tuple[dict[str, int], list[str]]:
    problems: list[str] = []
    totals: dict[str, int] = {}
    py_files = source_files(root, ".py")
    json_files = source_files(root, ".json")
    csproj_files = source_files(root, ".csproj")
    sln_files = source_files(root, ".sln")

    totals.update(python=len(py_files), json=len(json_files), csproj=len(csproj_files), solution=len(sln_files))
    for kind, minimum in BASELINE_MINIMUMS.items():
        if totals[kind] < minimum:
            problems.append(f"{kind}: found {totals[kind]}, baseline had at least {minimum}")

    for path in py_files:
        try:
            with tokenize.open(path) as handle:
                ast.parse(handle.read(), filename=str(path))
        except (SyntaxError, UnicodeError, OSError) as exc:
            problems.append(f"Python syntax {path.relative_to(root)}: {exc}")

    for path in json_files:
        try:
            with path.open("r", encoding="utf-8-sig") as handle:
                json.load(handle)
        except (ValueError, UnicodeError, OSError) as exc:
            problems.append(f"JSON {path.relative_to(root)}: {exc}")

    for path in csproj_files:
        try:
            xml = ET.parse(path)
        except (ET.ParseError, OSError) as exc:
            problems.append(f"C# project XML {path.relative_to(root)}: {exc}")
            continue
        for node in xml.iter():
            if node.tag.split("}")[-1] != "ProjectReference":
                continue
            ref = node.attrib.get("Include", "")
            if not ref or "$(" in ref:
                problems.append(f"Dynamic/blank C# ProjectReference {path.relative_to(root)}: {ref!r}")
                continue
            resolved = (path.parent / ref.replace("\\", "/")).resolve()
            if not resolved.is_file() or not resolved.is_relative_to(root):
                problems.append(f"Missing project dependency {path.relative_to(root)} -> {ref}")

    sln_refs = 0
    for path in sln_files:
        try:
            data = path.read_text(encoding="utf-8-sig")
        except (UnicodeError, OSError) as exc:
            problems.append(f"Solution read {path.relative_to(root)}: {exc}")
            continue
        for ref in SOLUTION_REFERENCE.findall(data):
            sln_refs += 1
            resolved = (path.parent / ref.replace("\\", "/")).resolve()
            if not resolved.is_file() or not resolved.is_relative_to(root):
                problems.append(f"Missing solution project {path.relative_to(root)} -> {ref}")
    totals["solution_project_references"] = sln_refs
    if not sln_refs:
        problems.append("No C# solution project references found")

    return totals, problems


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[3], help="Repository root")
    args = parser.parse_args()
    root = args.root.resolve()
    if not (root / "product" / "workspace" / "APEX.sln").is_file():
        print(f"ERROR: not an APEX repository root: {root}", file=sys.stderr)
        return 2
    totals, problems = check(root)
    print("MSE APEX static source audit (read-only; no project code executed)")
    print(json.dumps(totals, ensure_ascii=False, indent=2))
    if problems:
        print(f"FAILED: {len(problems)} issue(s):", file=sys.stderr)
        for item in problems:
            print(" - " + item, file=sys.stderr)
        return 1
    print("PASSED: Python AST, JSON, csproj XML and project/solution references")
    print("NOT CHECKED: Windows build, ValidationSuite, offline integration or live trading")
    return 0


if __name__ == "__main__":
    sys.exit(main())
