"""Remove a closure the reachability census found unreachable, and let the compiler settle it.

THE CENSUS IS EVIDENCE, THE BUILD IS PROOF. verify_unreachable.py blanks the closure's own text and
searches the entire product for any other mention -- call, delegate, method group, nameof, reflection
string, config, script or document. That is strong, and it is still a survey. This project broke its
build once by trusting a usage survey over the compiler (2026-08-11, sampling class usage in a large
contract file), and the standing rule since is exhaustive-then-compile.

So this tool exists to make the compile cheap to run and trivial to undo: it removes the members, the
solution is built with the deploy's own Framework MSBuild, and if anything referenced them the build
says so by name. Nothing here is a judgement about whether the code SHOULD go -- only about whether
anything can reach it.

Every member is counted in and counted out, and every edited file's brace balance is checked before a
single byte is written.

Usage:  python remove_closure.py <root-name> [--apply]
"""
from __future__ import annotations

import os
import re
import sys
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M
import verify_unreachable as V

SRC = M.SRC
APPLY = '--apply' in sys.argv
COMMENT_OR_ATTR = re.compile(r'^\s*(///|//|\[[A-Za-z])')


def balanced(text: str) -> bool:
    clean = M.strip_noise(text)
    return clean.count('{') == clean.count('}')


def main() -> None:
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    root = sys.argv[1]
    members, lines_of, home = V.closure_of(root)
    memberset = set(members)
    print('closure rooted at %s: %d members, %d lines'
          % (root, len(members), sum(lines_of[m] for m in members)))

    files = sorted(f for f in os.listdir(SRC)
                   if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))
    edits, removed, per_file = {}, 0, defaultdict(int)
    for f in files:
        p = os.path.join(SRC, f)
        raw = open(p, encoding='utf-8-sig', errors='replace').read()
        lines = raw.split('\n')
        cuts = []
        for n, st, s, e, b in M.parse_file(p):
            if n not in memberset:
                continue
            top = s
            while top - 2 >= 0 and COMMENT_OR_ATTR.match(lines[top - 2]):
                top -= 1
            cuts.append((top, e, n))
        if not cuts:
            continue
        cuts.sort()
        prev = 0
        for top, end, n in cuts:
            if top <= prev:
                sys.exit('ABORT: overlapping spans in %s at %s' % (f, n))
            prev = end
        keep, idx = [], 1
        for top, end, n in cuts:
            keep.extend(lines[idx - 1:top - 1])
            idx = end + 1
        keep.extend(lines[idx - 1:])
        new = re.sub(r'\n{4,}', '\n\n\n', '\n'.join(keep))
        if not balanced(new):
            sys.exit('ABORT: %s does not balance braces after removal' % f)
        edits[f] = new
        removed += len(cuts)
        per_file[f] = len(cuts)
        print('  %-52s -%3d members' % (f.replace('FastLoopOrchestrator.', ''), len(cuts)))

    # A NAME may be DECLARED more than once -- overloads. The closure is computed by name, and a name
    # survives the fixed point only if no overload of it is called from outside, so every declaration
    # of a surviving name goes with it. Count declarations, not names, or this check fires on a
    # correct cut and the tool refuses work it just did properly.
    declared = 0
    for f in files:
        for n, st, s, e, b in M.parse_file(os.path.join(SRC, f)):
            if n in memberset:
                declared += 1
    if removed != declared:
        sys.exit('ABORT: %d declarations found, %d removed. A mover that loses one is worse than none.'
                 % (declared, removed))
    print('\n  %d names, %d declarations (overloads included), %d removed, braces ok on %d files'
          % (len(members), declared, removed, len(edits)))

    if not APPLY:
        print('\nDRY RUN -- nothing written. Re-run with --apply, then build with Framework MSBuild.')
        return

    for f, text in edits.items():
        open(os.path.join(SRC, f), 'wb').write(
            text.replace('\r\n', '\n').replace('\n', '\r\n').encode('utf-8-sig'))
    print('\nAPPLIED. Now build. If anything reached this code the compiler names it; if it builds,')
    print('nothing did. `git checkout -- product/source` undoes all of it.')


if __name__ == '__main__':
    main()
