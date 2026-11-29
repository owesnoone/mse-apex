"""Lift every gathered module into a nested class. The recipe, applied.

The nested lift was proven on CandidateClassificationRuntime: one widening, one compiler round, zero
qualification of 2,174 outbound static calls, because a nested type resolves names through its parent.
This applies the same recipe to the rest.

FOR EACH MODULE it emits a nested class holding an owner reference, routes the module's INSTANCE calls
through that owner, widens the entry points (an enclosing type cannot see a nested type's privates),
and repoints `this.Entry(` call sites to `this.<field>.Entry(`.

WHAT IT REFUSES TO GUESS. A module whose members are called from OUTSIDE FastLoopOrchestrator is not
liftable this way -- the caller cannot name a private nested type. Those are reported and skipped.

Modules nest: one closure can be a strict subset of another. Only maximal ones are lifted; the inner
ones travel inside them.

Usage:  python lift_nested_all.py [--apply] [--min-lines N]
"""
from __future__ import annotations

import io
import json
import os
import re
import sys
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M
import verify_unreachable as V

SRC = M.SRC

# A MODULE THAT REACHES BACK MORE THAN THIS IS NOT A MODULE.
#
# Measured on the first batch: two of six candidates need 10 and 11 instance members of the
# orchestrator. Lifting those produces a nested class that reaches back eleven times and a boundary
# guard pinning eleven names -- which is not a boundary, it is the same coupling relocated with a claim
# attached. They are stateful orchestration; the honest thing is to leave them inline and say so rather
# than bank a number.
#
# Four is the working line: CandidateClassificationRuntime needed 2 plus the store, the money path 1.
MAX_OWNER_DEPS = 4

COMMENT_OR_ATTR = re.compile(r'^\s*(///|//|\[[A-Za-z])')
OUTSIDE_CALL = re.compile(r'([A-Za-z_]\w*)\s*(?:<[\w\s,\.\<\>\[\]]+>\s*)?\(')


def balanced(text: str) -> bool:
    clean = M.strip_noise(text)
    return clean.count('{') == clean.count('}')


def field_name(cls: str) -> str:
    return cls[0].lower() + cls[1:]


def main() -> None:
    apply_it = '--apply' in sys.argv
    min_lines = 800
    if '--min-lines' in sys.argv:
        min_lines = int(sys.argv[sys.argv.index('--min-lines') + 1])

    here = os.path.dirname(os.path.abspath(__file__))
    rows = json.load(open(os.path.join(here, 'latent_modules.json'), encoding='utf-8'))
    cand = [r for r in rows if r['root'] != 'RunCycle' and r['lines'] >= min_lines]
    cand.sort(key=lambda r: -r['lines'])

    closures = {}
    for r in cand:
        members, _l, _h = V.closure_of(r['root'])
        closures[r['root']] = set(members)
    maximal = [r for r in cand
               if not any(closures[r['root']] < closures[o['root']] for o in cand if o['root'] != r['root'])]

    # anything the rest of the product calls cannot live in a private nested type
    external = set()
    for root in (r'C:\APEX\product\source', r'C:\APEX\product\tests'):
        for dp, _d, fns in os.walk(root):
            if os.sep + 'obj' in dp or os.sep + 'bin' in dp:
                continue
            for fn in fns:
                if not fn.endswith('.cs') or (dp == SRC and fn.startswith('FastLoopOrchestrator')):
                    continue
                clean = M.strip_noise(io.open(os.path.join(dp, fn), encoding='utf-8-sig',
                                              errors='replace').read())
                external |= {c for c in OUTSIDE_CALL.findall(clean) if c not in M.NOT_A_CALL}

    plan = []
    for r in maximal:
        root = r['root']
        mod = closures[root]
        blocked = mod & external
        if blocked:
            print('SKIP %-44s called from outside the orchestrator: %s'
                  % (root[:44], sorted(blocked)[:4]))
            continue
        plan.append(r)

    print('\nLIFTING %d modules as nested classes' % len(plan))
    print('(a module reaching back into the orchestrator more than %d times is NOT lifted -- see below)'
          % MAX_OWNER_DEPS)
    total = 0
    for r in plan:
        root = r['root']
        cls = root + 'Runtime'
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
        entries = set()
        for f in files:
            for n, st, s, e, b in per[f]:
                if n in mod:
                    for c in M.calls_in(b):
                        if c in static_of and c not in mod and not static_of[c]:
                            out_inst.add(c)
                else:
                    for c in M.calls_in(b):
                        if c in mod:
                            entries.add(c)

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
                sys.exit('ABORT: %s does not balance braces after cutting %s' % (f, root))
            edits[f] = new

        declared = sum(1 for f in files for n, st, s, e, b in per[f] if n in mod)
        if len(blocks) != declared:
            sys.exit('ABORT: %s -- %d declarations, %d cut' % (root, declared, len(blocks)))

        body = []
        for name, block in blocks:
            b = block
            for inst in out_inst:
                b = re.sub(r'(?<![\w\.])this\s*\.\s*' + re.escape(inst) + r'\s*\(',
                           'this.owner.' + inst + '(', b)
                b = re.sub(r'(?<![\w\.])' + re.escape(inst) + r'\s*\(', 'this.owner.' + inst + '(', b)
            b = re.sub(r'(?<![\w\.])this\s*\.\s*store(?![\w])', 'this.owner.store', b)
            # entry points must be nameable by the enclosing type
            for ent in entries:
                b = re.sub(r'(?m)^(\s+)private(\s+(?:static\s+)?[\w\.\<\>\[\],\s\?]+\s' + re.escape(ent) + r'\s*\()',
                           r'\1internal\2', b)
            b = '\n'.join(('    ' + ln) if ln.strip() else ln for ln in b.split('\n'))
            body.append(b)

        header = ('using System;\nusing System.Collections.Generic;\nusing System.Diagnostics;\n'
                  'using System.Globalization;\nusing System.IO;\nusing System.Linq;\n'
                  'using System.Text;\nusing System.Threading.Tasks;\nusing Apex.Contracts;\n'
                  'using Apex.Domains.DecisionKernel;\nusing Apex.Domains.ExchangeClient;\n'
                  'using Apex.Platform.Persistence;\nusing Apex.Platform.Secrets;\n\n'
                  'namespace Apex.Domains.ExecutionRuntime\n{\n'
                  '    public sealed partial class FastLoopOrchestrator\n    {\n'
                  '        /// <summary>\n'
                  '        /// %s: %d members, %d lines, %d entry point(s). Lifted out of the orchestrator\'s\n'
                  '        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on\n'
                  '        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so\n'
                  '        /// nothing it calls needed qualifying and nothing it names needed widening except the\n'
                  '        /// entry points -- an enclosing type cannot see a nested type\'s privates.\n'
                  '        ///\n'
                  '        /// Its dependency on the orchestrator is %d instance member(s), reached through the owner.\n'
                  '        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read\n'
                  '        /// everything private in its parent and nothing in the compiler stops it growing.\n'
                  '        /// </summary>\n'
                  '        internal sealed class %s\n        {\n'
                  '            private readonly FastLoopOrchestrator owner;\n\n'
                  '            internal %s(FastLoopOrchestrator owner)\n            {\n'
                  '                if (owner == null)\n                {\n'
                  '                    throw new ArgumentNullException("owner");\n                }\n\n'
                  '                this.owner = owner;\n            }\n\n'
                  % (cls, len(members), sum(lines_of[m] for m in members), len(entries),
                     len(out_inst), cls, cls))
        text = header + '\n\n'.join(body) + '\n        }\n    }\n}\n'
        if not balanced(text):
            sys.exit('ABORT: %s does not balance braces' % cls)

        if len(out_inst) > MAX_OWNER_DEPS:
            print('  SKIP %-40s %d owner deps (> %d) -- stateful orchestration, not a module'
                  % (root[:40], len(out_inst), MAX_OWNER_DEPS))
            continue

        print('  %-44s -> %-42s %5d lines  %d entries  %d owner deps'
              % (root[:44], cls[:42], text.count('\n') + 1, len(entries), len(out_inst)))
        total += len(blocks)

        if apply_it:
            def write(p, t):
                open(p, 'wb').write(t.replace('\r\n', '\n').replace('\n', '\r\n').encode('utf-8-sig'))
            for f, t in edits.items():
                write(os.path.join(SRC, f), t)
            write(os.path.join(SRC, cls + '.cs'), text)
            # hold the runtime and repoint its entry call sites
            fld = field_name(cls)
            orch = os.path.join(SRC, 'FastLoopOrchestrator.cs')
            t = io.open(orch, encoding='utf-8-sig', errors='replace').read()
            decl = '        private readonly %s %s;\n' % (cls, fld)
            if decl not in t:
                anchor = '        private readonly EdgeLibraryDecisionRuntime edgeLibraryRuntime;\n'
                t = t.replace(anchor, anchor + decl, 1)
                ctor = 'this.edgeLibraryRuntime = new EdgeLibraryDecisionRuntime(store);'
                t = t.replace(ctor, ctor + '\n            this.%s = new %s(this);' % (fld, cls), 1)
                write(orch, t)
            for f in files + ['FastLoopOrchestrator.cs']:
                p = os.path.join(SRC, f)
                if not os.path.exists(p):
                    continue
                t = io.open(p, encoding='utf-8-sig', errors='replace').read()
                before = t
                for ent in entries:
                    t = re.sub(r'this\.' + re.escape(ent) + r'\s*\(', 'this.' + fld + '.' + ent + '(', t)
                if t != before:
                    write(p, t)

    print('\n%s %d members across %d modules' % ('LIFTED' if apply_it else 'WOULD LIFT', total, len(plan)))
    if not apply_it:
        print('DRY RUN -- nothing written.')


if __name__ == '__main__':
    main()
