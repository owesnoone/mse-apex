"""Where are the modules inside FastLoopOrchestrator, ignoring which file anything happens to be in?

`liftability_survey.py` asks the per-file question and got a discouraging answer: the partials are not
modules. OosFinalizerRuntime has a private core of ZERO across 7,057 lines; CoreRuntime has 204 doors.
That is the right answer to the wrong question. A partial is a folder, and this class was split into
folders by whoever was editing at the time.

This asks the file-blind question instead. For EVERY member, treat it as a hypothetical module root and
compute its PRIVATE CLOSURE: everything reachable from it that nothing outside that set calls. If a root
has a large private closure, then a module already exists in this code -- it is simply scattered, and
the cheap relocation this project has now done three times with zero call-site edits would gather it.

WHAT A GOOD RESULT LOOKS LIKE. Large `private` (worth moving), small `leak` (few callers to re-point),
and `spread` > 1 (currently scattered, so relocation is what creates the module rather than renaming a
file). A root whose closure is large and already lives in one file is not a finding -- that is the
per-file survey's job and it already ran.

This is a MAP, not a mandate. It says where a seam could be cut, never that cutting is worth it; a
module of diagnostic string builders is real and still not worth a deploy.
"""
from __future__ import annotations

import io
import os
import re
import sys
import json
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M

SRC = M.SRC
MIN_PRIVATE_LINES = 250       # below this a "module" is not worth a deploy window
MAX_REPORT = 30


def main() -> None:
    files = M.partial_files()
    per = {f: M.parse_file(os.path.join(SRC, f)) for f in files}

    lines_of, home_of, is_static = {}, {}, {}
    calls_of = defaultdict(set)
    for f in files:
        for n, st, s, e, b in per[f]:
            lines_of[n] = lines_of.get(n, 0) + (e - s + 1)
            home_of.setdefault(n, set()).add(f)
            is_static[n] = is_static.get(n, True) and st
            calls_of[n] |= M.calls_in(b)

    known = set(lines_of)
    for n in list(calls_of):
        calls_of[n] &= known

    # This instrument invented the scale-free check on 2026-08-19, after three recalibrations of an
    # absolute member floor, and it was the only one of the four to survive the extraction because of
    # it. Its two siblings kept the floor, dropped below it when the class shrank to 837 members, and
    # died silently on every invocation for three days. The check now lives once, in
    # money_path_closure, and all four call it -- fixing a check in one file and leaving the broken
    # copy in three is exactly how that happened.
    print('=' * 96)
    M.assert_visible(files, per, 'VISIBILITY CHECK')
    print('=' * 96)


    callers_of = defaultdict(set)
    for n, cs in calls_of.items():
        for c in cs:
            callers_of[c].add(n)

    # ANYTHING THE REST OF THE PRODUCT CALLS IS A PERMANENT DOOR AND CAN NEVER BE PRIVATE.
    #
    # This deliberately does NOT use M.calls_in. That regex refuses any identifier preceded by a dot,
    # which is right for building a SAME-CLASS call graph (`client.GetX(` is a call on another type)
    # and wrong here, because an outside caller reaches a member of this class exactly one way: through
    # a reference. `this.executionRuntime.ExecuteSecondaryEdge(...)` in AutonomyCoordinator is a real
    # call, and the same-class regex threw it away -- this survey reported ExecuteSecondaryEdge as
    # having ZERO callers, which reads as a dead-code find and is not one.
    #
    # Third instance of one mistake: a lookbehind tuned for one question reused for a different one.
    # For "does anything outside name this member", the receiver is irrelevant -- match the name before
    # a paren whatever precedes it, and accept false positives, because a false POSITIVE here costs a
    # missed cleanup and a false NEGATIVE costs deleted live code.
    OUTSIDE_CALL = re.compile(r'([A-Za-z_]\w*)\s*(?:<[\w\s,\.\<\>\[\]]+>\s*)?\(')
    external = set()
    for root in (r'C:\APEX\product\source', r'C:\APEX\product\tests'):
        for dp, _d, fns in os.walk(root):
            if os.sep + 'obj' in dp or os.sep + 'bin' in dp:
                continue
            for fn in fns:
                if not fn.endswith('.cs') or (dp == SRC and fn.startswith('FastLoopOrchestrator')):
                    continue
                clean = M.strip_noise(open(os.path.join(dp, fn), encoding='utf-8-sig',
                                           errors='replace').read())
                external |= {c for c in OUTSIDE_CALL.findall(clean) if c not in M.NOT_A_CALL}
    external &= known
    print('members the rest of the product calls directly: %d (never private)' % len(external))

    def reach(seed: str) -> set:
        seen, stack = {seed}, [seed]
        while stack:
            x = stack.pop()
            for c in calls_of.get(x, ()):
                if c not in seen:
                    seen.add(c)
                    stack.append(c)
        return seen

    rows = []
    for seed in known:
        if seed in external:
            continue                      # a public door cannot be the inside of a module
        r = reach(seed)
        if sum(lines_of[x] for x in r) < MIN_PRIVATE_LINES:
            continue                      # too small to be worth a window, skip the fixed point
        mod = set(r)
        while True:
            drop = {x for x in mod
                    if x != seed and (x in external or (callers_of.get(x, set()) - mod))}
            if not drop:
                break
            mod -= drop
        priv_lines = sum(lines_of[x] for x in mod)
        if priv_lines < MIN_PRIVATE_LINES or len(mod) < 3:
            continue
        leak = len(callers_of.get(seed, set()) - mod)
        spread = set()
        for x in mod:
            spread |= home_of[x]
        inst = sum(1 for x in mod if not is_static[x])
        rows.append({'root': seed, 'members': len(mod), 'lines': priv_lines,
                     'callers_of_root': leak, 'spread': len(spread),
                     'instance_members': inst,
                     'files': sorted(f.replace('FastLoopOrchestrator.', '').replace('.cs', '')
                                     for f in spread)})

    # keep only maximal roots: a root whose module is a subset of a bigger one is the same finding
    rows.sort(key=lambda r: -r['lines'])
    print('\nLATENT MODULES  (private closure >= %d lines, ignoring which file anything is in)'
          % MIN_PRIVATE_LINES)
    print('%-48s %6s %7s %7s %7s %6s' % ('root', 'memb', 'lines', 'callers', 'spread', 'inst'))
    print('-' * 96)
    for r in rows[:MAX_REPORT]:
        print('%-48s %6d %7d %7d %7d %6d'
              % (r['root'][:48], r['members'], r['lines'], r['callers_of_root'],
                 r['spread'], r['instance_members']))
        if r['spread'] > 1:
            print('%-48s        across: %s' % ('', ', '.join(r['files'])[:70]))
    print('-' * 96)
    print('callers = how many call sites would have to be re-pointed to lift this root.')
    print('spread  = how many partials it currently lives in. spread > 1 is the case relocation fixes;')
    print('          spread == 1 is already the per-file survey\'s answer and is not news.')

    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'latent_modules.json')
    json.dump(rows, open(out, 'w'), indent=1)
    print('\nwritten: %s  (%d roots)' % (out, len(rows)))


if __name__ == '__main__':
    main()
