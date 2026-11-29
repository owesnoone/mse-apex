"""Lift a gathered module into a NESTED class -- the extraction that costs nothing.

WHY NESTED AND NOT A SIBLING. The sibling version was built, measured and reverted: under C# 5 it
costs 154 declarations their `private` for one module and 429 for all of them. In this codebase that
price is far worse than it looks, because `Apex.Domains` is ONE assembly -- `internal` there is nearly
`public`, so the boundary bought (a module becomes a type) is paid for with a much larger boundary
lost (a third of the orchestrator's internals exposed to the whole domain).

A nested type resolves names through its enclosing type. So a nested class needs:
    zero qualification of the 2,174 outbound static calls
    zero widening of helpers, constants, properties and nested types
    one owner reference, for the handful of INSTANCE members it touches -- nested types get no
    implicit outer instance in C#, unlike Java
    one widened entry point, because the enclosing type cannot see a nested type's privates

THE WEAKNESS, AND WHAT ANSWERS IT. A nested class can still read everything private in its parent, so
nothing stops the dependency growing back. That is a discipline problem rather than an exposure one,
and this project's answer to discipline problems is a measured guard: module_profile.py already reports
the outbound surface, so a test can pin it and fail when it grows.

Usage:  python lift_nested.py <root> <NestedClassName> [--apply]
"""
from __future__ import annotations

import io
import os
import re
import sys
from collections import Counter, defaultdict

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
    root, cls = sys.argv[1], sys.argv[2]
    apply_it = '--apply' in sys.argv

    members, lines_of, home = V.closure_of(root)
    mod = set(members)
    files = sorted(f for f in os.listdir(SRC)
                   if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))
    per = {f: M.parse_file(os.path.join(SRC, f)) for f in files}

    static_of = {}
    for f in files:
        for n, st, s, e, b in per[f]:
            static_of[n] = static_of.get(n, True) and st

    out_inst = set()
    for f in files:
        for n, st, s, e, b in per[f]:
            if n in mod:
                for c in M.calls_in(b):
                    if c in static_of and c not in mod and not static_of[c]:
                        out_inst.add(c)

    print('LIFT %s -> nested %s' % (root, cls))
    print('  members %d, lines %d' % (len(members), sum(lines_of[m] for m in members)))
    print('  outbound INSTANCE members needing the owner: %d %s' % (len(out_inst), sorted(out_inst)))
    print('  outbound STATIC calls needing qualification: 0 -- a nested type resolves through its parent')

    edits, blocks = {}, []
    for f in files:
        p = os.path.join(SRC, f)
        raw = io.open(p, encoding='utf-8-sig', errors='replace').read()
        lines = raw.split('\n')
        cuts = []
        for n, st, s, e, b in M.parse_file(p):
            if n not in mod:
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
            blocks.append((n, '\n'.join(lines[top - 1:end])))
            idx = end + 1
        keep.extend(lines[idx - 1:])
        new = re.sub(r'\n{4,}', '\n\n\n', '\n'.join(keep))
        if not balanced(new):
            sys.exit('ABORT: %s does not balance braces after the cut' % f)
        edits[f] = new

    declared = sum(1 for f in files for n, st, s, e, b in per[f] if n in mod)
    if len(blocks) != declared:
        sys.exit('ABORT: %d declarations, %d cut' % (declared, len(blocks)))

    # everything moves in one more level of indentation, and instance calls route through the owner
    body_parts = []
    for name, block in blocks:
        b = block
        for inst in out_inst:
            b = re.sub(r'(?<![\w\.])this\s*\.\s*' + re.escape(inst) + r'\s*\(',
                       'this.owner.' + inst + '(', b)
            b = re.sub(r'(?<![\w\.])' + re.escape(inst) + r'\s*\(', 'this.owner.' + inst + '(', b)
        b = re.sub(r'(?<![\w\.])this\s*\.\s*store(?![\w])', 'this.owner.store', b)
        b = '\n'.join(('    ' + ln) if ln.strip() else ln for ln in b.split('\n'))
        body_parts.append(b)

    header = '''using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        /// <summary>
        /// %s: %d members, %d lines, one entry point. Lifted out of the orchestrator's own member list
        /// on 2026-08-20 as a NESTED type.
        ///
        /// WHY NESTED. The sibling version was built and measured first: under C# 5 it costs 154
        /// declarations their <c>private</c> for this module alone, 429 across all of them. That price
        /// is worse than it looks here, because <c>Apex.Domains</c> is ONE assembly -- <c>internal</c>
        /// is nearly <c>public</c>, so the boundary bought would have been paid for with a much larger
        /// boundary lost. A nested type resolves names through its parent: zero qualification of 2,174
        /// static calls, zero widening, one owner reference for the instance members it touches.
        ///
        /// WHAT NESTING GIVES UP, AND WHAT ANSWERS IT. This class can still read everything private in
        /// the orchestrator, so nothing structurally stops the dependency growing back. That is why its
        /// outbound surface is PINNED BY A TEST rather than trusted: measured today at %d instance
        /// members and nothing else that needs naming. If that number moves, the boundary moved.
        /// </summary>
        internal sealed class %s
        {
            private readonly FastLoopOrchestrator owner;

            internal %s(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

''' % (cls, len(members), sum(lines_of[m] for m in members), len(out_inst), cls, cls)

    text = header + '\n\n'.join(body_parts) + '\n        }\n    }\n}\n'
    if not balanced(text):
        sys.exit('ABORT: the nested class does not balance braces')
    print('  new file %s.cs: %d lines' % (cls, text.count('\n') + 1))

    if not apply_it:
        print('\nDRY RUN -- nothing written.')
        return

    def write(p, t):
        open(p, 'wb').write(t.replace('\r\n', '\n').replace('\n', '\r\n').encode('utf-8-sig'))

    for f, t in edits.items():
        write(os.path.join(SRC, f), t)
    write(os.path.join(SRC, cls + '.cs'), text)
    print('\nAPPLIED. Widen only the entry point and wire the call sites, then build.')


if __name__ == '__main__':
    main()
