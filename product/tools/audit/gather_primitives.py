"""Gather the class's standard library into one partial.

WHAT THIS IS. Every latent module measured in FastLoopOrchestrator has the same outbound surface, and
it is not domain code: `ExtractDelimitedValue` (23 lines, 2,561 calls, from 17 partials),
`SetDelimitedValue` (29 lines, 2,161 calls), `FirstNonNone` (25 lines, 1,841 calls), `SafeText` (4
lines, 1,557 calls). These are the class's standard library, and they live nowhere -- each sits in
whichever partial someone happened to be editing when it was written.

WHY IT BLOCKS EVERYTHING ELSE. `PublishCandidateClassification` is 10,072 lines with ONE door and no
instance state, and it still cannot be lifted cheaply: its outbound surface is 142 names and 2,176 call
sites, 141 of which are shared with the rest of the class. Until the standard library is a named thing,
every module's dependency reads as "141 names scattered across 17 files" instead of "the primitives".

THE RULE, and each clause is doing work:
    static          -- nothing carrying state is a primitive
    <= 30 lines     -- excludes domain logic that merely happens to be called often
    >= 3 partials   -- excludes a helper that belongs to one subsystem
    one declaration -- an overloaded name is a judgement call, not an automatic move

Relocation only: same class, no call site edited, no behaviour changed. Re-running later gathers any
new member that meets the rule, so the file stays the definition rather than a snapshot.

Usage:  python gather_primitives.py [--apply]
"""
from __future__ import annotations

import os
import re
import sys
from collections import defaultdict, Counter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M

SRC = M.SRC
DEST = 'FastLoopOrchestrator.Primitives.cs'
MAX_LINES = 30
MIN_CALLING_PARTIALS = 3
COMMENT_OR_ATTR = re.compile(r'^\s*(///|//|\[[A-Za-z])')

HEADER = '''using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// The standard library of <c>FastLoopOrchestrator</c>: small, static, general-purpose helpers that
    /// the whole class calls and that belong to no subsystem in it.
    ///
    /// GATHERED 2026-08-19 BY RULE, NOT BY TASTE. static, at most 30 lines, called from at least three
    /// different partials, one declaration. Each clause excludes something: state, domain logic that is
    /// merely popular, a helper owned by one subsystem, and an overload set that deserves a human
    /// decision.
    ///
    /// WHY THIS FILE EXISTS. Every latent module in this class has the same outbound surface, and it is
    /// this. <c>PublishCandidateClassification</c> is 10,072 lines with ONE door and no instance state,
    /// and it still could not be lifted cheaply, because its dependency read as "141 names scattered
    /// across seventeen files". Naming that set is what turns it into one dependency instead of a
    /// hundred and forty-one.
    ///
    /// WHAT IT IS NOT. Not a place to put anything that is hard to file. A member arrives here because
    /// it meets the rule; if the rule stops describing what is in this file, the rule is what to argue
    /// about. <c>product\\tools\\audit\\gather_primitives.py</c> recomputes it.
    ///
    /// Relocation only -- moving a static member between partials of the same class changes no name
    /// resolution, no call site and no behaviour. Not one caller was edited to make this compile.
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {
'''

FOOTER = '''    }
}
'''


def balanced(text: str) -> bool:
    clean = M.strip_noise(text)
    return clean.count('{') == clean.count('}')


def main() -> None:
    apply_it = '--apply' in sys.argv
    files = sorted(f for f in os.listdir(SRC)
                   if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))
    per = {f: M.parse_file(os.path.join(SRC, f)) for f in files}

    lines_of, home, static_of = {}, defaultdict(set), {}
    for f in files:
        for n, st, s, e, b in per[f]:
            lines_of[n] = lines_of.get(n, 0) + (e - s + 1)
            home[n].add(f)
            static_of[n] = static_of.get(n, True) and st
    decl_count = Counter()
    for f in files:
        for n, st, s, e, b in per[f]:
            decl_count[n] += 1

    calling_partials = defaultdict(set)
    for f in files:
        for n, st, s, e, b in per[f]:
            for c in M.calls_in(b):
                if c in lines_of:
                    calling_partials[c].add(f)

    lib = sorted(n for n in lines_of
                 if static_of[n] and lines_of[n] <= MAX_LINES
                 and len(calling_partials[n]) >= MIN_CALLING_PARTIALS
                 and decl_count[n] == 1)

    print('STANDARD LIBRARY BY RULE: static, <=%d lines, called from >=%d partials, one declaration'
          % (MAX_LINES, MIN_CALLING_PARTIALS))
    print('  %d names, %d lines, currently in %d partials'
          % (len(lib), sum(lines_of[n] for n in lib), len({f for n in lib for f in home[n]})))
    if not lib:
        sys.exit('ABORT: the rule matched nothing -- that is a parser failure, not a tidy codebase.')

    libset = set(lib)
    dest_path = os.path.join(SRC, DEST)
    edits, moved = {}, []
    for f in files:
        if f == DEST:
            continue
        p = os.path.join(SRC, f)
        raw = open(p, encoding='utf-8-sig', errors='replace').read()
        lines = raw.split('\n')
        cuts = []
        for n, st, s, e, b in M.parse_file(p):
            if n not in libset:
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
            moved.append((f, n, '\n'.join(lines[top - 1:end])))
            idx = end + 1
        keep.extend(lines[idx - 1:])
        new = re.sub(r'\n{4,}', '\n\n\n', '\n'.join(keep))
        if not balanced(new):
            sys.exit('ABORT: %s does not balance braces after the cut' % f)
        edits[f] = new
        print('  %-50s -%3d' % (f.replace('FastLoopOrchestrator.', ''), len(cuts)))

    if len(moved) != len(lib):
        sys.exit('ABORT: %d members in the rule, %d relocated. A mover that loses one is worse than none.'
                 % (len(lib), len(moved)))

    moved.sort(key=lambda b: (b[0], b[1]))
    parts, current = [], None
    for src_file, name, block in moved:
        if src_file != current:
            current = src_file
            origin = src_file.replace('FastLoopOrchestrator.', '').replace('.cs', '')
            parts.append('        // ' + '-' * 96)
            parts.append('        // gathered from %s' % origin)
            parts.append('        // ' + '-' * 96)
            parts.append('')
        parts.append(block)
        parts.append('')
    text = HEADER + '\n'.join(parts) + FOOTER
    if not balanced(text):
        sys.exit('ABORT: the new partial does not balance braces')
    print('\n  %d members gathered into %s (%d lines), brace balance ok on it and %d donors'
          % (len(moved), DEST, text.count('\n') + 1, len(edits)))

    if not apply_it:
        print('\nDRY RUN -- nothing written. Re-run with --apply.')
        return

    def write(path, t):
        open(path, 'wb').write(t.replace('\r\n', '\n').replace('\n', '\r\n').encode('utf-8-sig'))

    for f, t in edits.items():
        write(os.path.join(SRC, f), t)
    write(dest_path, text)
    print('\nAPPLIED. No call site was edited; build to confirm that was enough.')


if __name__ == '__main__':
    main()
