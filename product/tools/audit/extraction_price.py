"""If every gathered module were lifted into its own class, what would it cost in total?

THE QUESTION THIS SETTLES. Lifting ONE module cost 154 declarations their `private`. Asked per module,
that price looks prohibitive and gets re-discovered every time. But the widened set is mostly the
class's standard library, and a helper widened for the first module is already widened for the ninth.
So the honest number is not 154 x N -- it is the UNION, and the marginal cost of the second module
onwards is what decides whether this campaign is affordable.

Reports, for each gathered module and for all of them together:
    widened   declarations that must lose `private` so a sibling class can name them
    marginal  how many of those are not already widened by an earlier module
    calls     outbound call sites to qualify, which is diff size rather than design cost

A module whose marginal cost is near zero is nearly free once the first one is paid for.
"""
from __future__ import annotations

import io
import json
import os
import re
import sys
from collections import Counter, defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M
import verify_unreachable as V

SRC = M.SRC


def main() -> None:
    here = os.path.dirname(os.path.abspath(__file__))
    rows = json.load(open(os.path.join(here, 'latent_modules.json'), encoding='utf-8'))
    files = sorted(f for f in os.listdir(SRC)
                   if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))
    per = {f: M.parse_file(os.path.join(SRC, f)) for f in files}

    # everything nameable in the class: members, fields/consts/properties, nested types
    kind, private_of = {}, {}
    for f in files:
        for n, st, s, e, b in per[f]:
            kind[n] = 'member'
    DECL = re.compile(r'^\s{8}(?P<mods>(?:(?:private|public|internal|protected|static|readonly|volatile|const|new|sealed|abstract|partial|virtual|override)\s+)+)'
                      r'(?P<rest>.*)$')
    NAMED = re.compile(r'(?:class|struct|enum|interface)\s+([A-Za-z_]\w*)|([A-Za-z_]\w*)\s*(?:=|;|\{|\()')
    for f in files:
        for line in M.strip_noise(io.open(os.path.join(SRC, f), encoding='utf-8-sig',
                                          errors='replace').read()).split('\n'):
            m = DECL.match(line)
            if not m:
                continue
            nm = NAMED.search(m.group('rest'))
            if not nm:
                continue
            name = nm.group(1) or nm.group(2)
            if not name:
                continue
            kind.setdefault(name, 'decl')
            private_of[name] = 'private' in m.group('mods')

    todo = [r for r in rows if r['root'] != 'RunCycle' and r['lines'] >= 800]
    todo.sort(key=lambda r: -r['lines'])

    IDENT = re.compile(r'(?<![\w\.])([A-Za-z_]\w*)')
    seen_widened = set()
    print('%-44s %7s %8s %9s %9s' % ('module', 'lines', 'calls', 'widened', 'marginal'))
    print('-' * 84)
    total_calls = 0
    for r in todo:
        root = r['root']
        members, lines_of, home = V.closure_of(root)
        mod = set(members)
        text = ''.join(b for f in files for n, st, s, e, b in per[f] if n in mod)
        # what the module names that lives outside it and is currently private
        needs = {i for i in IDENT.findall(text)
                 if i in kind and i not in mod and private_of.get(i, False)}
        calls = sum(1 for c in M.CALL.findall(text) if c in kind and c not in mod)
        marginal = needs - seen_widened
        seen_widened |= needs
        total_calls += calls
        print('%-44s %7d %8d %9d %9d'
              % (root[:44], sum(lines_of[m] for m in members), calls, len(needs), len(marginal)))
    print('-' * 84)
    print('%-44s %7s %8d %9d' % ('ALL MODULES, union', '', total_calls, len(seen_widened)))
    print()
    print('The union is what a full extraction actually costs in lost `private`. The per-module')
    print('`widened` column is what it looks like when the question is asked one module at a time,')
    print('and the gap between them is the argument for asking it once.')


if __name__ == '__main__':
    main()
