"""Profile one latent module in detail, before anyone moves a line of it.

`latent_modules.py` says a module exists and how big it is. That is enough to rank candidates and not
enough to cut one. Before a relocation campaign starts, four things have to be known, and each of them
has already been got wrong on this codebase by assuming instead of measuring:

  its DOORS          -- the exact members called from outside, and by whom. The count alone hides
                        whether they are one coherent entry or a scattered API.
  its INSTANCE state -- what would become constructor parameters. `this.` is optional in C#, so this
                        resolves bare identifiers against the class's real fields, not a grep.
  its OUTBOUND edges -- what it would keep calling on the class it leaves, by call VOLUME and not by
                        method count; a survey once reported 29 methods as "29 calls" when it was 190.
  its SPREAD         -- how its lines sit across the current partials, which is the size of the
                        relocation and says whether gathering it is a morning or a week.

Usage:  python module_profile.py <root-name>
"""
from __future__ import annotations

import os
import re
import sys
from collections import defaultdict, Counter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M
import verify_unreachable as V

SRC = M.SRC


def main() -> None:
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    root = sys.argv[1]

    # BEFORE the closure, not after. This profiler never had a visibility check at all, and it is the
    # one that most needs one: a blind parser hands it zero doors and zero outbound names, which reads
    # as "clean seam, lift it". Placed after `closure_of` it still refused -- but with "no such
    # member", which blames the argument for an instrument fault, and a PARTIALLY blind parser would
    # have got past it with a real-looking profile. Its two siblings each carried a check of their own
    # and each was silently killed by a stale absolute floor, so this is the shared scale-free form
    # rather than a third copy.
    files = M.partial_files()
    per = {f: M.parse_file(os.path.join(SRC, f)) for f in files}
    M.assert_visible(files, per, 'VISIBILITY CHECK')

    members, lines_of, home = V.closure_of(root)
    memberset = set(members)


    calls_of, is_static = defaultdict(set), {}
    for f in files:
        for n, st, s, e, b in per[f]:
            calls_of[n] |= M.calls_in(b)
            is_static[n] = is_static.get(n, True) and st

    print('=' * 94)
    print('MODULE PROFILE   root %s' % root)
    print('  members %d   lines %d   spread %d partials'
          % (len(members), sum(lines_of[m] for m in members),
             len(set().union(*[home[m] for m in members]))))
    print('=' * 94)

    # ---- doors: who outside calls in, and to what -----------------------------------------------
    OUTSIDE = re.compile(r'([A-Za-z_]\w*)\s*(?:<[\w\s,\.\<\>\[\]]+>\s*)?\(')
    doors = defaultdict(Counter)
    for f in files:
        for n, st, s, e, b in per[f]:
            if n in memberset:
                continue
            for c in M.calls_in(b):
                if c in memberset:
                    doors[c][f.replace('FastLoopOrchestrator.', '').replace('.cs', '')] += 1
    for r in (r'C:\APEX\product\source', r'C:\APEX\product\tests'):
        for dp, _d, fns in os.walk(r):
            if os.sep + 'obj' in dp or os.sep + 'bin' in dp:
                continue
            for fn in fns:
                if not fn.endswith('.cs') or (dp == SRC and fn.startswith('FastLoopOrchestrator')):
                    continue
                clean = M.strip_noise(open(os.path.join(dp, fn), encoding='utf-8-sig',
                                           errors='replace').read())
                for c in OUTSIDE.findall(clean):
                    if c in memberset and c not in M.NOT_A_CALL:
                        doors[c]['EXT:' + fn] += 1

    print('\nDOORS -- what a lifted class would have to expose, and to whom')
    for c in sorted(doors, key=lambda x: -sum(doors[x].values())):
        print('  %-52s %s' % (c[:52], ', '.join('%s x%d' % (k, v) for k, v in doors[c].most_common(4))))
    print('  => %d entry points' % len(doors))

    # ---- instance state -------------------------------------------------------------------------
    FIELD = re.compile(r'^\s{8}(?:(?:private|public|internal|protected|readonly|volatile|new)\s+)+'
                       r'[\w\.\<\>\[\],\s\?]+?\s+([A-Za-z_]\w*)\s*(?:=|;)')
    inst_fields = {}
    for f in files:
        for line in M.strip_noise(open(os.path.join(SRC, f), encoding='utf-8-sig',
                                       errors='replace').read()).split('\n'):
            m = FIELD.match(line)
            if m and ' static ' not in line and ' const ' not in line:
                inst_fields[m.group(1)] = f
    IDENT = re.compile(r'(?<![\w\.])([A-Za-z_]\w*)')
    used_fields = Counter()
    for f in files:
        for n, st, s, e, b in per[f]:
            if n in memberset:
                for i in IDENT.findall(b):
                    if i in inst_fields:
                        used_fields[i] += 1
    inst_methods = sorted(m for m in members if not is_static[m])
    print('\nINSTANCE SURFACE -- what becomes constructor parameters')
    print('  instance fields referenced: %s' % (dict(used_fields) or 'none'))
    print('  instance methods in the module: %d %s'
          % (len(inst_methods), inst_methods[:6] if inst_methods else ''))

    # ---- outbound, by call volume ---------------------------------------------------------------
    out = Counter()
    for f in files:
        for n, st, s, e, b in per[f]:
            if n in memberset:
                for c in M.CALL.findall(b):
                    if c in calls_of and c not in memberset:
                        out[c] += 1
    print('\nOUTBOUND -- what it keeps calling on the class it leaves')
    print('  %d distinct names, %d call sites' % (len(out), sum(out.values())))
    for c, v in out.most_common(10):
        print('    %-50s %4d' % (c[:50], v))

    # ---- spread: the size of the relocation -----------------------------------------------------
    by_file = Counter()
    for m in members:
        for f in home[m]:
            by_file[f.replace('FastLoopOrchestrator.', '').replace('.cs', '')] += lines_of[m]
    print('\nSPREAD -- the relocation, file by file')
    for f, ln in by_file.most_common():
        print('    %-46s %6d lines' % (f, ln))


if __name__ == '__main__':
    main()
