"""Print a reproducible manifest of a committed APEX tree."""

import argparse
import json
from pathlib import Path, PurePosixPath
import subprocess


ROOT = Path(__file__).resolve().parents[3]


def git(*arguments):
    return subprocess.check_output(["git", "-C", str(ROOT), *arguments])


def category(path):
    if path.startswith(".github/"):
        return "ci"
    if path.startswith("product/docs/") or PurePosixPath(path).suffix == ".md":
        return "documentation"
    if path.startswith("product/tests/"):
        return "test"
    if path.startswith("product/research/"):
        return "research"
    if path.startswith(("product/configuration/", "product/contracts/")):
        return "configuration"
    return "source"


def make_manifest(revision):
    commit = git("rev-parse", "--verify", "--end-of-options", f"{revision}^{{commit}}").strip().decode()
    tree = git("rev-parse", f"{commit}^{{tree}}").strip().decode()
    entries = []
    for entry in git("ls-tree", "-rlz", "--full-tree", commit).split(b"\0"):
        if not entry:
            continue
        metadata, raw_path = entry.split(b"\t", 1)
        mode, git_type, object_id, size = metadata.decode("ascii").split()
        if git_type != "blob" or mode not in {"100644", "100755"}:
            raise ValueError(f"Unsupported release tree entry: {raw_path!r}")
        path = raw_path.decode("utf-8")
        entries.append({
            "path": path,
            "mode": mode,
            "bytes": int(size),
            "blob": object_id,
            "category": category(path),
        })
    return {"commit": commit, "tree": tree, "files": entries}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("revision", help="Git commit SHA or tag")
    args = parser.parse_args()
    print(json.dumps(make_manifest(args.revision), indent=2))


if __name__ == "__main__":
    main()
