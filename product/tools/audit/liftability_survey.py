"""Which partials of FastLoopOrchestrator can actually be lifted, and in what order.

Step 5 of orchestrator-extraction-plan.md says "repeat outward, in descending order of size". Size is
the wrong key and this project has already paid for finding that out: MultiEdgePoolRuntime.cs was the
largest runtime at 5,275 lines, and 117 of its 163 members were called from other partials -- lifting
the file would have produced a class with 117 public entry points. The file was a folder, not a
boundary.

So rank by SEAM instead. For every partial, compute the fixed point: the largest set of its members
that nothing outside that set calls, given the file's own public entry points as permitted doors. A
partial with a small fixed point and many entry points is shared infrastructure and must not be
lifted; one with a large fixed point and few doors is a module waiting to be named.

Reports, for each partial:
  members / lines           how big it looks
  liftable members / lines  how big it actually is, once shared members are removed
  entry points              how many doors the lifted class would have to expose
  instance members          what would have to move to a constructor
  outbound names            what it would still call on the class it left

Run it before choosing the next cut, and again after, to see the surface move.
"""
import os, sys, json
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M

SRC = M.SRC


def main():
    files = M.partial_files()
    per = {f: M.parse_file(os.path.join(SRC, f)) for f in files}

    # THE ABSOLUTE FLOOR KILLED THIS INSTRUMENT AND NOBODY NOTICED FOR THREE DAYS.
    # It read `members < 1200 -> ABORT`, recalibrated on 2026-08-19 from 1500 with the honest note
    # that "a floor quietly edited to whatever passes today is not a check". The note was right and
    # the fix was not: the extraction then took the class to 837 members, and this survey has refused
    # to run on every invocation since -- because the work it exists to measure succeeded. The
    # scale-free form now lives once, in money_path_closure, and all four instruments share it.
    print('=' * 100)
    M.assert_visible(files, per, 'VISIBILITY CHECK')
    print('=' * 100)


    # Call sets are computed ONCE per member. The first version of this survey re-derived them inside
    # the fixed-point loop and took minutes; worse, slow instruments get run less often than fast ones,
    # which is how a measurement stops being taken at all.
    calls_of = {}
    home = defaultdict(set)
    for f in files:
        for n, st, s, e, b in per[f]:
            calls_of.setdefault(n, set()).update(M.calls_in(b))
            home[n].add(f)

    # everything outside the FastLoopOrchestrator partials, as one call set
    outside_calls = set()
    for root in (r'C:\APEX\product\source', r'C:\APEX\product\tests'):
        for dp, _d, fns in os.walk(root):
            if os.sep + 'obj' in dp or os.sep + 'bin' in dp:
                continue
            for fn in fns:
                if not fn.endswith('.cs') or (dp == SRC and fn.startswith('FastLoopOrchestrator')):
                    continue
                outside_calls |= M.calls_in(
                    M.strip_noise(open(os.path.join(dp, fn), encoding='utf-8-sig', errors='replace').read()))

    rows = []
    for f in files:
        members = {n: (st, s, e, b) for n, st, s, e, b in per[f]}
        if not members:
            continue
        lines = sum(e - s + 1 for _st, s, e, _b in members.values())

        # callers from anywhere that is not this file
        called_from_elsewhere = set()
        for g in files:
            if g == f:
                continue
            for n2, st2, s2, e2, b2 in per[g]:
                for c in M.calls_in(b2):
                    if c in members:
                        called_from_elsewhere.add(c)
        called_from_elsewhere |= {c for c in members if c in outside_calls}

        # FIXED POINT: the members nothing outside the surviving set calls. Entry points are NOT
        # protected -- an earlier version exempted them, which made every partial report itself as
        # fully liftable and the whole column meaningless. A door is a reason the set is smaller, not
        # a member that gets to stay.
        entries = set(called_from_elsewhere)
        mod = set(members) - entries
        while True:
            drop = set()
            for x in mod:
                for n2, cs in calls_of.items():
                    if n2 in mod:
                        continue
                    if x in cs:
                        drop.add(x)
                        break
            if not drop:
                break
            mod -= drop

        lift_lines = sum(members[n][2] - members[n][1] + 1 for n in mod)
        inst = [n for n in mod if not members[n][0]]
        outbound = set()
        for n in mod:
            for c in calls_of.get(n, ()):
                if c in calls_of and c not in mod:
                    outbound.add(c)

        rows.append((f, len(members), lines, len(mod), lift_lines,
                     len(entries & set(members)), len(inst), len(outbound)))

    rows.sort(key=lambda r: -r[4])
    print('\n%-46s %6s %6s %6s %6s %6s %5s %6s' %
          ('partial', 'memb', 'lines', 'lift', 'lines', 'doors', 'inst', 'out'))
    print('-' * 100)
    for f, m, ln, lm, ll, doors, inst, out in rows:
        print('%-46s %6d %6d %6d %6d %6d %5d %6d'
              % (f.replace('FastLoopOrchestrator.', '').replace('.cs', ''), m, ln, lm, ll, doors, inst, out))
    print('-' * 100)
    print('lift/lines = the fixed point: what nothing outside it calls.  doors = entry points a lifted')
    print('class must expose.  inst = members carrying class state.  out = names it would still call back.')
    print('\nA partial with many doors is shared infrastructure. Ranking by `lines` instead of `lift`')
    print('is what made MultiEdgePoolRuntime look like a 5,275-line module; it was 1,665.')

    json.dump([dict(zip(('file', 'members', 'lines', 'liftable', 'liftable_lines',
                         'entry_points', 'instance_members', 'outbound'), r)) for r in rows],
              open(os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                'liftability_survey.json'), 'w'), indent=1)


if __name__ == '__main__':
    main()
