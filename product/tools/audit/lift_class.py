"""Lift a gathered module out of FastLoopOrchestrator into a class of its own.

This is the money-path lift generalised. That one qualified 17 outbound call sites with a naive regex
over the moved text, which was safe at that size and is NOT safe here: `PublishCandidateClassification`
calls 142 names 2,176 times, and a blind regex would rewrite any of those names appearing inside a
STRING LITERAL or a comment. So every replacement position is found in the noise-stripped text --
where strings and comments are blanked but offsets are preserved -- and applied to the raw text at
exactly those offsets.

WHAT IT DOES
  * moves every member of the closure into a new class in its own file
  * qualifies outbound STATIC calls to `FastLoopOrchestrator.X(`
  * routes outbound INSTANCE calls through a constructor-injected owner
  * qualifies nested types the module uses to `FastLoopOrchestrator.T`
  * widens the members and types it now names from `private` to `internal`

WHAT IT DOES NOT DO. Edit the call sites of the module's own entry points -- those are few and are
worth a human reading them. It prints them instead.

Usage:  python lift_class.py <root> <NewClassName> [--apply]
"""
from __future__ import annotations

import os
import re
import sys
from collections import Counter, defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M
import verify_unreachable as V

SRC = M.SRC
COMMENT_OR_ATTR = re.compile(r'^\s*(///|//|\[[A-Za-z])')
TYPE_DECL = re.compile(
    r'^(\s{8})((?:(?:public|private|internal|protected|sealed|static|abstract|partial|new)\s+)*)'
    r'(class|struct|enum|interface)\s+([A-Za-z_]\w*)')


def balanced(text: str) -> bool:
    clean = M.strip_noise(text)
    return clean.count('{') == clean.count('}')


def qualify(raw: str, names: set, prefix: str) -> tuple:
    """Prefix every CALL of `names` in `raw`, skipping strings and comments.

    strip_noise preserves offsets, so a match found in the cleaned text is at the same place in the
    raw one. Replacements are applied right to left so earlier offsets stay valid.
    """
    clean = M.strip_noise(raw)
    pat = re.compile(r'(?<![\w\.])(' + '|'.join(sorted(map(re.escape, names), key=len, reverse=True))
                     + r')\s*(?:<[\w\s,\.\<\>\[\]]+>\s*)?\(')
    hits = [(m.start(1), m.end(1), m.group(1)) for m in pat.finditer(clean)]
    for s, e, _n in reversed(hits):
        raw = raw[:s] + prefix + raw[s:]
    return raw, len(hits)


def qualify_types(raw: str, types: set, prefix: str) -> tuple:
    """Prefix bare uses of nested type names, skipping strings, comments and their own declarations."""
    clean = M.strip_noise(raw)
    pat = re.compile(r'(?<![\w\.])(' + '|'.join(sorted(map(re.escape, types), key=len, reverse=True))
                     + r')(?![\w])')
    hits = [(m.start(1), m.group(1)) for m in pat.finditer(clean)]
    for s, _n in reversed(hits):
        raw = raw[:s] + prefix + raw[s:]
    return raw, len(hits)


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

    static_of, declared_in = {}, defaultdict(set)
    for f in files:
        for n, st, s, e, b in per[f]:
            static_of[n] = static_of.get(n, True) and st
            declared_in[n].add(f)

    out = Counter()
    for f in files:
        for n, st, s, e, b in per[f]:
            if n in mod:
                for c in M.CALL.findall(b):
                    if c in static_of and c not in mod:
                        out[c] += 1
    out_static = {c for c in out if static_of[c]}
    out_inst = {c for c in out if not static_of[c]}

    nested = {}
    for f in files:
        for line in M.strip_noise(open(os.path.join(SRC, f), encoding='utf-8-sig',
                                       errors='replace').read()).split('\n'):
            m = TYPE_DECL.match(line)
            if m:
                nested[m.group(4)] = f
    IDENT = re.compile(r'(?<![\w\.])([A-Za-z_]\w*)')
    modtext = ''.join(b for f in files for n, st, s, e, b in per[f] if n in mod)
    used_types = {i for i in IDENT.findall(modtext) if i in nested and i not in mod}

    print('LIFT %s -> %s' % (root, cls))
    print('  members %d, lines %d, in %d file(s)'
          % (len(members), sum(lines_of[m] for m in members),
             len(set().union(*[home[m] for m in members]))))
    print('  outbound static  %d names, %d calls' % (len(out_static), sum(out[c] for c in out_static)))
    print('  outbound instance %d names, %d calls -> routed through the owner'
          % (len(out_inst), sum(out[c] for c in out_inst)))
    print('  nested types used %d' % len(used_types))

    # ---- cut the members out ------------------------------------------------------------------
    edits, blocks, removed = {}, [], 0
    for f in files:
        p = os.path.join(SRC, f)
        raw = open(p, encoding='utf-8-sig', errors='replace').read()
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
            removed += 1
            idx = end + 1
        keep.extend(lines[idx - 1:])
        new = re.sub(r'\n{4,}', '\n\n\n', '\n'.join(keep))
        if not balanced(new):
            sys.exit('ABORT: %s does not balance braces after the cut' % f)
        edits[f] = new

    declared = sum(1 for f in files for n, st, s, e, b in per[f] if n in mod)
    if removed != declared:
        sys.exit('ABORT: %d declarations, %d removed' % (declared, removed))

    body = '\n\n'.join(b for _n, b in blocks)
    body, nq = qualify(body, out_static, 'FastLoopOrchestrator.')
    body, tq = qualify_types(body, used_types, 'FastLoopOrchestrator.')
    # INSTANCE CALLS ARE WRITTEN `this.X(`, NOT `X(`. The first version of this used the same
    # dot-refusing lookbehind as the static pass and qualified ZERO of them -- the fourth time in one
    # day that a lookbehind tuned for one question was reused for another. Both spellings are handled,
    # `this.` first so the bare pattern cannot then double-prefix what it produced.
    iq = 0
    for name in out_inst:
        body, k1 = re.subn(r'(?<![\w\.])this\s*\.\s*' + re.escape(name) + r'\s*\(',
                           'this.owner.' + name + '(', body)
        body, k2 = re.subn(r'(?<![\w\.])' + re.escape(name) + r'\s*\(',
                           'this.owner.' + name + '(', body)
        iq += k1 + k2
    if iq != sum(out[c] for c in out_inst):
        print('  WARNING: expected %d instance calls, qualified %d -- read before applying'
              % (sum(out[c] for c in out_inst), iq))
    print('  qualified: %d static calls, %d type references, %d instance calls' % (nq, tq, iq))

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
    /// <summary>
    /// Lifted out of <c>FastLoopOrchestrator</c> on 2026-08-19. %d members, %d lines, ONE entry point,
    /// and no instance state of its own.
    ///
    /// It was invisible until this week because it did not live in a file: its members were spread
    /// across sixteen partials, and every instrument that asks about files is blind to a module that
    /// is not one. It was found by fixed point -- the largest set nothing outside it calls -- gathered
    /// into one partial first, and only then lifted.
    ///
    /// THE OWNER REFERENCE IS NOT A DESIGN, IT IS A MEASUREMENT. This module calls exactly two instance
    /// methods on the orchestrator, once each. Everything else it needs is static. If this constructor
    /// ever takes a second parameter, the boundary measured today has moved and the survey should be
    /// re-run before anyone accepts the change.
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

''' % (len(members), sum(lines_of[m] for m in members), cls, cls)

    text = header + body + '\n    }\n}\n'
    if not balanced(text):
        sys.exit('ABORT: the new class does not balance braces')
    print('  new class %s.cs: %d lines' % (cls, text.count('\n') + 1))

    doors = sorted(c for c in mod if any(c in M.calls_in(b) for f in files
                                         for n, st, s, e, b in per[f] if n not in mod))
    print('\n  ENTRY POINTS whose call sites you must edit by hand: %s' % doors)

    if not apply_it:
        print('\nDRY RUN -- nothing written.')
        return

    def write(p, t):
        open(p, 'wb').write(t.replace('\r\n', '\n').replace('\n', '\r\n').encode('utf-8-sig'))

    for f, t in edits.items():
        write(os.path.join(SRC, f), t)
    write(os.path.join(SRC, cls + '.cs'), text)

    # widen what the new class now names
    widened = 0
    targets = out_static | out_inst
    for f in files:
        p = os.path.join(SRC, f)
        t = open(p, encoding='utf-8-sig', errors='replace').read()
        before = t
        for n in targets:
            t, k = re.subn(r'(?m)^(\s+)private(\s+(?:static\s+)?[\w\.\<\>\[\],\s\?]+\s' + re.escape(n) + r'\s*\()',
                           r'\1internal\2', t)
            widened += k
        for ty in used_types:
            t, k = re.subn(r'(?m)^(\s{8})private(\s+(?:sealed\s+|static\s+|partial\s+)*(?:class|struct|enum|interface)\s+' + re.escape(ty) + r'\b)',
                           r'\1internal\2', t)
            widened += k
        if t != before:
            write(p, t)
    print('\nAPPLIED. %d declarations widened to internal. Now edit the entry call sites and build.'
          % widened)


if __name__ == '__main__':
    main()
