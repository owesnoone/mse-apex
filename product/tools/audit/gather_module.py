"""Gather a latent module's members into one partial file. A relocation, nothing else.

WHY THIS IS A STEP AT ALL. `latent_modules.py` finds modules that exist in the call graph and nowhere
in the file layout -- `PublishCandidateClassification` is 10,072 lines with one door, spread across
sixteen partials. Nothing names it. No per-file survey can see it, because it does not live in a file.
Gathering it does not shrink the class by a line; it turns a thing you discover with an instrument into
a file you open, which is the precondition for lifting it later. That sequence has now worked three
times on this codebase.

WHY IT IS SAFE. Moving a member between partial files of the SAME class changes no name resolution, no
call site and no behaviour. Not one caller is edited. That nothing outside needed touching is the proof,
not the convenience.

Every member is counted in and counted out, and every edited file's brace balance is checked before a
byte is written. A mover that loses one member is worse than no mover.

Usage:  python gather_module.py <root-name> <destination-partial.cs> [--apply]
"""
from __future__ import annotations

import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M
import verify_unreachable as V

SRC = M.SRC
COMMENT_OR_ATTR = re.compile(r'^\s*(///|//|\[[A-Za-z])')


def balanced(text: str) -> bool:
    clean = M.strip_noise(text)
    return clean.count('{') == clean.count('}')


def main() -> None:
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    root, dest = sys.argv[1], sys.argv[2]
    apply_it = '--apply' in sys.argv

    members, lines_of, home = V.closure_of(root)
    memberset = set(members)
    dest_path = os.path.join(SRC, dest)
    if not os.path.exists(dest_path):
        sys.exit('destination partial does not exist: ' + dest_path)

    print('module rooted at %s: %d members, %d lines, %d partials'
          % (root, len(members), sum(lines_of[m] for m in members),
             len(set().union(*[home[m] for m in members]))))

    files = sorted(f for f in os.listdir(SRC)
                   if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))
    edits, moved, declared = {}, [], 0

    for f in files:
        p = os.path.join(SRC, f)
        raw = open(p, encoding='utf-8-sig', errors='replace').read()
        lines = raw.split('\n')
        cuts = []
        for n, st, s, e, b in M.parse_file(p):
            if n not in memberset:
                continue
            declared += 1
            if f == dest:
                continue                      # already home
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
            moved.append((f, n, '\n'.join(lines[top - 1:end])))
            idx = end + 1
        keep.extend(lines[idx - 1:])
        new = re.sub(r'\n{4,}', '\n\n\n', '\n'.join(keep))
        if not balanced(new):
            sys.exit('ABORT: %s does not balance braces after the cut' % f)
        edits[f] = new
        print('  %-50s -%3d members' % (f.replace('FastLoopOrchestrator.', ''), len(cuts)))

    if not moved:
        print('\n  nothing to move -- the module already lives in one file.')
        return

    # append to the destination, grouped by where each block came from so a reviewer can trace it home
    dest_raw = open(dest_path, encoding='utf-8-sig', errors='replace').read()
    tail = dest_raw.rstrip()
    close = '\n    }\n}\n'
    if not tail.endswith('}\n}') and not tail.endswith('}'):
        sys.exit('ABORT: cannot find the destination partial\'s closing braces')
    body = tail
    # strip the final two closing braces (member container + namespace)
    for _ in range(2):
        body = body.rstrip()
        if not body.endswith('}'):
            sys.exit('ABORT: destination does not end in two closing braces')
        body = body[:-1]

    moved.sort(key=lambda b: (b[0], b[1]))
    parts, current = [], None
    for src_file, name, block in moved:
        if src_file != current:
            current = src_file
            origin = src_file.replace('FastLoopOrchestrator.', '').replace('.cs', '')
            parts.append('')
            parts.append('        // ' + '-' * 96)
            parts.append('        // gathered from %s' % origin)
            parts.append('        // ' + '-' * 96)
            parts.append('')
        parts.append(block)
        parts.append('')
    new_dest = body.rstrip() + '\n' + '\n'.join(parts).rstrip() + close

    if not balanced(new_dest):
        sys.exit('ABORT: the destination does not balance braces after the gather')

    print('\n  %d declarations in the module, %d relocated, %d already home'
          % (declared, len(moved), declared - len(moved)))
    print('  destination %s: %d -> %d lines'
          % (dest, dest_raw.count('\n') + 1, new_dest.count('\n') + 1))
    print('  brace balance ok on the destination and %d donors' % len(edits))

    if not apply_it:
        print('\nDRY RUN -- nothing written. Re-run with --apply.')
        return

    def write(path, text):
        open(path, 'wb').write(text.replace('\r\n', '\n').replace('\n', '\r\n').encode('utf-8-sig'))

    for f, text in edits.items():
        write(os.path.join(SRC, f), text)
    write(dest_path, new_dest)
    print('\nAPPLIED. No call site was edited; build to confirm that was enough.')


if __name__ == '__main__':
    main()
