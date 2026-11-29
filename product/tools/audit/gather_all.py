"""Gather every scattered latent module into a file of its own. Relocation only.

WHY ALL OF THEM, AND WHY NOW. Lifting one module into a sibling class was built, measured and reverted
on 2026-08-19: under C# 5 it costs 154 declarations their `private`, and the suite guards some of those
keywords deliberately. Paying that for ONE module is a bad trade made blind.

Gathering is free -- proven three times, zero call-site edits, zero behaviour change -- and it is what
turns the class's structure from something an instrument discovers into something a reader sees. Once
every module is a file, the extraction question gets asked ONCE, with the total price known, instead of
per module with the price re-discovered each time.

Modules are taken from latent_modules.json: those with a private closure worth a file and a spread
greater than one. A module already in one file is skipped -- it is already what this produces.

Usage:  python gather_all.py [--apply] [--min-lines N]
"""
from __future__ import annotations

import io
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M
import verify_unreachable as V

SRC = M.SRC
COMMENT_OR_ATTR = re.compile(r'^\s*(///|//|\[[A-Za-z])')

HEADER = '''using System;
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
    /// <summary>
    /// The %s module: %d members, %d lines, %d entry point(s).
    ///
    /// Gathered here 2026-08-19 from %d partials. It was a module the whole time -- the largest set of
    /// members nothing outside it calls -- and it was invisible because it did not live in a file, and
    /// every instrument that asks about files is blind to a module that is not one.
    ///
    /// Relocation only. Moving a member between partials of the same class changes no name resolution,
    /// no call site and no behaviour; not one caller was edited to make this compile. Whether it should
    /// become a class of its own is a separate decision with a measured price -- see
    /// orchestrator-extraction-plan.md, "The price of lifting a module into a sibling class".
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
    min_lines = 800
    if '--min-lines' in sys.argv:
        min_lines = int(sys.argv[sys.argv.index('--min-lines') + 1])

    here = os.path.dirname(os.path.abspath(__file__))
    rows = json.load(open(os.path.join(here, 'latent_modules.json'), encoding='utf-8'))
    # RunCycle is the live loop itself, not a module inside the class; gathering it would just rename
    # the orchestrator. Anything already in one file is already what this produces.
    todo = [r for r in rows
            if r['root'] != 'RunCycle' and r['lines'] >= min_lines and r['spread'] > 1]
    todo.sort(key=lambda r: -r['lines'])

    # MODULES NEST, AND A NESTED ONE MUST NOT BE GATHERED TWICE. Two of the nine are strict subsets of
    # another: ApplyCanonicalSmartOpportunitySelection sits entirely inside
    # ResolveCanonicalExecutionCandidate, and HandlePositionActive inside AdvanceSessionStateMachine.
    # The outer gather takes the inner with it; gathering both would move the same members twice, into
    # two files, and only the compiler would notice. Keep the maximal ones.
    closures = {}
    for r in todo:
        members, _l, _h = V.closure_of(r['root'])
        closures[r['root']] = set(members)
    maximal, dropped = [], []
    for r in todo:
        s = closures[r['root']]
        if any(s < closures[o['root']] for o in todo if o['root'] != r['root']):
            dropped.append(r['root'])
        else:
            maximal.append(r)
    if dropped:
        print('nested inside a larger module, gathered with it: %s' % ', '.join(dropped))
    todo = maximal
    print('MODULES TO GATHER: %d (>= %d lines, spread > 1)' % (len(todo), min_lines))
    for r in todo:
        print('  %-46s %4d members %6d lines  %d doors  %d partials'
              % (r['root'][:46], r['members'], r['lines'], r['callers_of_root'], r['spread']))

    total_moved = 0
    for r in todo:
        root = r['root']
        members, lines_of, home = V.closure_of(root)
        mod = set(members)
        dest = 'FastLoopOrchestrator.' + root + 'Module.cs'
        files = sorted(f for f in os.listdir(SRC)
                       if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))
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
                blocks.append((f, n, '\n'.join(lines[top - 1:end])))
                idx = end + 1
            keep.extend(lines[idx - 1:])
            new = re.sub(r'\n{4,}', '\n\n\n', '\n'.join(keep))
            if not balanced(new):
                sys.exit('ABORT: %s does not balance braces after cutting %s' % (f, root))
            edits[f] = new

        declared = sum(1 for f in files for n, st, s, e, b in M.parse_file(os.path.join(SRC, f))
                       if n in mod)
        if len(blocks) != declared:
            sys.exit('ABORT: %s -- %d declarations, %d cut' % (root, declared, len(blocks)))

        blocks.sort(key=lambda b: (b[0], b[1]))
        parts, current = [], None
        for src_file, name, block in blocks:
            if src_file != current:
                current = src_file
                origin = src_file.replace('FastLoopOrchestrator.', '').replace('.cs', '')
                parts.append('        // ' + '-' * 96)
                parts.append('        // gathered from %s' % origin)
                parts.append('        // ' + '-' * 96)
                parts.append('')
            parts.append(block)
            parts.append('')
        text = (HEADER % (root, len(members), sum(lines_of[m] for m in members),
                          r['callers_of_root'], r['spread'])) + '\n'.join(parts) + FOOTER
        if not balanced(text):
            sys.exit('ABORT: %s does not balance braces' % dest)
        print('\n  %-44s -> %s (%d lines, %d members from %d files)'
              % (root, dest, text.count('\n') + 1, len(blocks), len(edits)))
        total_moved += len(blocks)

        if apply_it:
            def write(p, t):
                open(p, 'wb').write(t.replace('\r\n', '\n').replace('\n', '\r\n').encode('utf-8-sig'))
            for f, t in edits.items():
                write(os.path.join(SRC, f), t)
            write(os.path.join(SRC, dest), text)

    print('\n%s %d members across %d modules'
          % ('MOVED' if apply_it else 'WOULD MOVE', total_moved, len(todo)))
    if not apply_it:
        print('DRY RUN -- nothing written. Re-run with --apply.')


if __name__ == '__main__':
    main()
