"""Is a candidate module genuinely unreachable, by every mechanism -- not just by the call graph?

WHY THIS IS SEPARATE FROM latent_modules.py. That instrument walks a call graph built from `Name(`
matches. Three ways to reach a method leave no `(` behind and are therefore invisible to it:

    Action a = SomeMethod;          delegate assignment
    Register(SomeMethod);           method group passed as an argument
    Invoke("SomeMethod")            reflection or a dispatch table keyed on a string

This project has already paid twice for acting on an incomplete reachability picture: deleting large
contract files by SAMPLING class usage broke the build (2026-08-11), and a call regex that ignored
`this.` reported 2,354 lines of live code as having zero callers (2026-08-19, four hours ago). So the
rule for anything that could lead to a deletion is a TEXTUAL census: count every occurrence of the
name anywhere in the product, and require that the only ones are its own declarations.

A name that appears exactly as many times as it is declared cannot be reached by any mechanism,
because every mechanism -- call, delegate, method group, `nameof`, reflection string -- has to spell
it somewhere.

Usage:  python verify_unreachable.py <root-name>
        reads latent_modules.json, takes that root's closure, censuses every member.
"""
from __future__ import annotations

import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M

SRC = M.SRC
ROOTS = (r'C:\APEX\product\source', r'C:\APEX\product\tests', r'C:\APEX\product\tools',
         r'C:\APEX\product\configuration', r'C:\APEX\ops')
TEXT_EXT = ('.cs', '.py', '.ps1', '.json', '.md', '.cmd', '.bat', '.vbs', '.js', '.html', '.csproj')


def closure_of(root: str) -> list:
    here = os.path.dirname(os.path.abspath(__file__))
    rows = json.load(open(os.path.join(here, 'latent_modules.json'), encoding='utf-8'))
    # latent_modules.json stores counts, not the member list, so recompute the same fixed point here
    # rather than trusting a second copy of it to stay in step.
    files = sorted(f for f in os.listdir(SRC)
                   if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))
    per = {f: M.parse_file(os.path.join(SRC, f)) for f in files}
    from collections import defaultdict
    calls_of, lines_of, home = defaultdict(set), {}, {}
    for f in files:
        for n, st, s, e, b in per[f]:
            calls_of[n] |= M.calls_in(b)
            lines_of[n] = lines_of.get(n, 0) + (e - s + 1)
            home.setdefault(n, set()).add(f)
    known = set(lines_of)
    for n in list(calls_of):
        calls_of[n] &= known
    callers = defaultdict(set)
    for n, cs in calls_of.items():
        for c in cs:
            callers[c].add(n)
    external = set()
    for r in ROOTS[:2]:
        for dp, _d, fns in os.walk(r):
            if os.sep + 'obj' in dp or os.sep + 'bin' in dp:
                continue
            for fn in fns:
                if fn.endswith('.cs') and not (dp == SRC and fn.startswith('FastLoopOrchestrator')):
                    external |= M.calls_in(M.strip_noise(
                        open(os.path.join(dp, fn), encoding='utf-8-sig', errors='replace').read()))
    external &= known

    if root not in known:
        sys.exit('no such member: ' + root)
    seen, stack = {root}, [root]
    while stack:
        x = stack.pop()
        for c in calls_of.get(x, ()):
            if c not in seen:
                seen.add(c)
                stack.append(c)
    mod = set(seen)
    while True:
        drop = {x for x in mod if x != root and (x in external or (callers.get(x, set()) - mod))}
        if not drop:
            break
        mod -= drop
    return sorted(mod), lines_of, home


def census(names: list, blanked: dict) -> tuple:
    """Count occurrences of each name in the product with the closure's OWN BODIES REMOVED.

    The first version of this counted every occurrence anywhere and reported all 755 members as
    referenced -- which is true and useless: a mutually-calling subsystem of course mentions itself.
    The question is whether anything OUTSIDE the closure names a member of it, by any mechanism. So
    the closure's own text is blanked out first, and what remains is everything that could reach in.

    `blanked` maps a partial's path to its text with the closure members' line ranges removed.
    """
    pats = {n: re.compile(r'(?<![\w])' + re.escape(n) + r'(?![\w])') for n in names}
    counts = {n: 0 for n in names}
    where = {n: set() for n in names}
    for root in ROOTS:
        if not os.path.isdir(root):
            continue
        for dp, _d, fns in os.walk(root):
            if os.sep + 'obj' in dp or os.sep + 'bin' in dp or '__pycache__' in dp:
                continue
            for fn in fns:
                if not fn.endswith(TEXT_EXT):
                    continue
                p = os.path.join(dp, fn)
                # the audit tool's own JSON output names every member; it is not a reference
                if os.path.basename(p) in ('latent_modules.json', 'money_path_closure.json',
                                           'money_path_liftability.json', 'money_path_module.json',
                                           'liftability_survey.json'):
                    continue
                if p in blanked:
                    text = blanked[p]
                else:
                    try:
                        text = open(p, encoding='utf-8-sig', errors='replace').read()
                    except Exception:
                        continue
                for n, pat in pats.items():
                    k = len(pat.findall(text))
                    if k:
                        counts[n] += k
                        where[n].add(os.path.relpath(p, r'C:\APEX'))
    return counts, where


def main() -> None:
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    root = sys.argv[1]
    members, lines_of, home = closure_of(root)
    print('=' * 92)
    print('REACHABILITY CENSUS for the closure rooted at %s' % root)
    print('  members %d   lines %d' % (len(members), sum(lines_of[m] for m in members)))
    print('=' * 92)

    # Blank out every closure member's own text, so what is left is exactly "the outside".
    memberset = set(members)
    files = sorted(f for f in os.listdir(SRC)
                   if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))
    blanked, blanked_lines = {}, 0
    for f in files:
        p = os.path.join(SRC, f)
        raw = open(p, encoding='utf-8-sig', errors='replace').read()
        lines = raw.split('\n')
        keep = [True] * len(lines)
        for n, st, s, e, b in M.parse_file(p):
            if n in memberset:
                for i in range(s - 1, min(e, len(lines))):
                    keep[i] = False
        blanked_lines += sum(1 for k in keep if not k)
        blanked[p] = '\n'.join(l for l, k in zip(lines, keep) if k)

    print('  blanked %d lines of the closure\'s own text; the census now sees only the outside'
          % blanked_lines)

    counts, where = census(members, blanked)
    referenced = [(m, counts[m], sorted(where[m])[:5]) for m in members if counts[m] > 0]

    print('\nMembers named ANYWHERE outside the closure -- call, delegate, method group, nameof,')
    print('reflection string, config, script or document: %d of %d' % (len(referenced), len(members)))
    for m, k, w in sorted(referenced, key=lambda r: -r[1])[:40]:
        print('  %-52s x%-4d %s' % (m[:52], k, ', '.join(x.split(os.sep)[-1] for x in w)))

    if not referenced:
        print('\n  NONE. Nothing outside this closure spells any of these %d names, by any mechanism.'
              % len(members))
        print('  %d lines are unreachable from every live entry point in the product.'
              % sum(lines_of[m] for m in members))
        print('\n  That is a claim worth one more check before anyone deletes: build the solution with')
        print('  the closure removed and run the full suite. The compiler is the only authority that')
        print('  cannot be fooled by a naming coincidence, and this project has broken its build once')
        print('  already by trusting a usage survey over it.')
    else:
        print('\n  NOT unreachable. Every line above is a reference the call graph did not model --')
        print('  read each one before concluding anything.')
    print('=' * 92)


if __name__ == '__main__':
    main()
