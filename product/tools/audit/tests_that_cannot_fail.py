"""Which registered test cases cannot fail, and which assert something tautological.

WHY. This project has already shipped two tests that could not fail: the Kelly pair recomputed the
expected value with the SAME expression they were testing, so the assertion compared a formula to
itself and blessed a staking rule that put the full 6% ceiling on an edge with PF=0.42. That was
found by hand. Nothing has ever asked the question across the whole suite.

It is the same class as everything found on 2026-08-22 -- a check whose success criterion is its own
execution rather than the property it exists to guarantee -- so it gets the same treatment: ask the
question exhaustively instead of waiting to trip over the next instance.

WHAT IT CHECKS, cheapest first:

  CANNOT FAIL             following calls inside the test assembly to fixed point, the case reaches
                          neither an Assert* helper NOR a `throw`. Nothing in it can report a
                          failure. This is the hard finding.
  CATCH-ALL NEGATIVE      the case can only fail through a helper that wraps the subject in
                          `try { ... } catch { return; }` and throws when NO exception arrives.
                          It proves "something went wrong", not "the guard rejected it" -- so it
                          stays green if the subject starts throwing for an unrelated reason and
                          the guarding branch never executes again. Weaker than it looks, and worth
                          reading; not automatically wrong.
  CONSTANT ASSERTION      Assert(true, ...) or Assert(1 == 1, ...) -- passes by construction.
  SELF-COMPARISON         AssertEqual(x, x) with a syntactically identical pair of arguments.

THE FIRST VERSION OF THIS TOOL REPORTED FOUR FALSE FINDINGS, and the reason is worth keeping: it
counted only names beginning with `Assert`, so the four Path cases that fail through `ExpectFailure`
-- which throws when the action does NOT fail -- came back as "no assertion reachable". A detector
whose vocabulary is narrower than the codebase's manufactures findings, which is the same sin as a
threshold that no longer matches its source. Read the helpers before trusting the count.

WHAT IT DOES NOT CLAIM. Reaching an Assert is not the same as being able to fail -- an assertion can
still be vacuous in ways no parser sees. This narrows 1,700+ assertions to the handful worth reading,
which is the whole ambition. Mutation testing is the real answer and ops/mutation_check.ps1 is where
that lives for the eleven money-path guards.
"""
from __future__ import annotations

import io
import os
import re
import sys
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
# THE PARSER IS IMPORTED, NOT REIMPLEMENTED -- and the first version of this file reimplemented it,
# which is precisely the mistake it took a day of finding elsewhere. The hand-rolled copy did not know
# about C# verbatim strings (@"..." escapes an embedded quote by doubling it, not with a backslash) or
# char literals, so it desynchronised partway through MoneyPathCycleTests.cs and silently ATE THE TAIL
# OF THE FILE: TestMoneyPathCycleTZBatch and its neighbour vanished from the cleaned text and came back
# as "entry method not found". money_path_closure.strip_noise handles both cases, preserves length so
# line numbers stay true, and is already exercised by four other instruments.
#
# Worth recording that the established parser was NOT at fault -- checked before assuming, because the
# orchestrator "nothing left to lift" conclusion rests on it.
from money_path_closure import strip_noise  # noqa: E402

TESTS = r'C:\APEX\product\tests\EndgameTests'
PROGRAM = 'Program.cs'

# A registered case: cases.Add(RunCase("Category", "what it proves", () => Method(args)));
CASE = re.compile(r'RunCase\(\s*"(?P<cat>[^"]*)"\s*,\s*"(?P<name>[^"]*)"\s*,\s*\(\)\s*=>\s*(?P<call>[A-Za-z_]\w*)')
DECL = re.compile(
    r'^\s{4,}(?:(?:private|public|internal|protected|static|async|override|virtual|new|sealed)\s+)+'
    r'[A-Za-z_][\w\.\<\>\[\],\s\?]*?\s+(?P<name>[A-Za-z_]\w*)\s*\(', re.M)
CALL = re.compile(r'(?<![\w\.])([A-Za-z_]\w*)\s*\(')
ASSERTS = ('Assert(', 'AssertEqual(', 'AssertStateNumber(', 'AssertStateFlag(',
           'AssertRuntimeBoundary(', 'AssertMoneyPathHasOneDependency(',
           'AssertEveryLiftedRuntimeIsPinned(', 'AssertHeadingsInOrder(', 'AssertThrows(')
NOT_A_CALL = {'if', 'while', 'for', 'foreach', 'switch', 'catch', 'lock', 'using', 'return', 'new',
              'sizeof', 'typeof', 'nameof', 'await', 'throw', 'base', 'this', 'do', 'else', 'get',
              'set', 'var', 'fixed', 'checked'}


def parse_methods(path: str) -> dict:
    """name -> body, by brace matching. Same technique as the orchestrator audit tools."""
    raw = io.open(path, encoding='utf-8-sig', errors='replace').read()
    clean = strip_noise(raw)
    out = {}
    for m in DECL.finditer(clean):
        b = clean.find('{', m.end())
        if b < 0:
            continue
        depth, i, n = 0, b, len(clean)
        while i < n:
            if clean[i] == '{':
                depth += 1
            elif clean[i] == '}':
                depth -= 1
                if depth == 0:
                    break
            i += 1
        if depth == 0:
            out[m.group('name')] = clean[b:i + 1]
    return out


def main() -> None:
    files = sorted(f for f in os.listdir(TESTS)
                   if f.endswith('.cs') and 'obj' not in f and 'AssemblyAttributes' not in f)
    bodies = {}
    for f in files:
        for name, body in parse_methods(os.path.join(TESTS, f)).items():
            bodies.setdefault(name, []).append((f, body))

    # THE INSTRUMENT PROVES IT CAN SEE FIRST -- scale-free, same rule as the audit tools: a file with
    # method-shaped declarations that yields nothing means the parser is blind, and a blind parser
    # reports every test as assertion-free, which reads exactly like a catastrophic finding.
    blind = []
    for f in files:
        if not parse_methods(os.path.join(TESTS, f)):
            raw = io.open(os.path.join(TESTS, f), encoding='utf-8-sig', errors='replace').read()
            if DECL.search(strip_noise(raw)):
                blind.append(f)
    print('=' * 96)
    print('VISIBILITY CHECK   files %d   methods %d   parsed-empty-despite-content %d (must be 0)'
          % (len(files), len(bodies), len(blind)))
    if blind or not bodies:
        print('  blind on: %s' % blind)
        sys.exit('ABORT: the parser is not seeing the tests.')
    print('=' * 96)

    def asserts_in(body: str) -> int:
        return sum(body.count(a) for a in ASSERTS)

    def calls_in(body: str) -> set:
        return {c for c in CALL.findall(body) if c not in NOT_A_CALL}

    def throws_in(body: str) -> int:
        return body.count('throw new') + body.count('throw;')

    def is_catch_all_negative(body: str) -> bool:
        """try { ... } catch { return; } ... throw -- passes on ANY exception from the subject."""
        return ('catch' in body and 'throw' in body
                and re.search(r'catch\s*\{[^}]*return\s*;?[^}]*\}', body) is not None)

    def reach(root: str):
        """(can_fail, only_via_catch_all) over the call closure inside the test assembly."""
        seen, frontier = {root}, [root]
        hard, catchall = False, False
        while frontier:
            nxt = []
            for name in frontier:
                for _f, body in bodies.get(name, []):
                    if asserts_in(body):
                        hard = True
                    if throws_in(body):
                        if is_catch_all_negative(body):
                            catchall = True
                        else:
                            hard = True
                    for c in calls_in(body):
                        if c in bodies and c not in seen:
                            seen.add(c)
                            nxt.append(c)
            frontier = nxt
        return (hard or catchall), (catchall and not hard)

    prog = io.open(os.path.join(TESTS, PROGRAM), encoding='utf-8-sig', errors='replace').read()
    cases = [(m.group('cat'), m.group('name'), m.group('call')) for m in CASE.finditer(prog)]
    print('registered cases: %d' % len(cases))

    reached = {f: reach(f) for _c, _n, f in cases if f in bodies}
    unreachable = [(c, n, f) for c, n, f in cases if f in bodies and not reached[f][0]]
    weak = [(c, n, f) for c, n, f in cases if f in bodies and reached[f][1]]
    missing = [(c, n, f) for c, n, f in cases if f not in bodies]

    print()
    print('CASES THAT CANNOT FAIL  (no Assert and no throw anywhere in the closure)')
    if unreachable:
        for c, n, f in unreachable:
            print('  %-12s %-58s %s' % (c, n[:58], f))
    else:
        print('  none')

    print()
    print('CASES THAT FAIL ONLY THROUGH A CATCH-ALL NEGATIVE  (prove "something threw", not what)')
    if weak:
        for c, n, f in weak:
            print('  %-12s %-58s %s' % (c, n[:58], f))
    else:
        print('  none')
    if missing:
        print()
        print('CASES WHOSE ENTRY METHOD WAS NOT FOUND (parser gap, not a finding)')
        for c, n, f in missing:
            print('  %-12s %-58s %s' % (c, n[:58], f))

    # ---- constant and self-comparing assertions ------------------------------------------------
    const, selfcmp = [], []
    CONST = re.compile(r'Assert\(\s*(true|1\s*==\s*1|!false)\s*[,)]')
    EQ = re.compile(r'AssertEqual\(\s*([^,]{1,80}?)\s*,\s*([^,]{1,80}?)\s*,')
    for f in files:
        raw = strip_noise(io.open(os.path.join(TESTS, f), encoding='utf-8-sig',
                                  errors='replace').read())
        for i, line in enumerate(raw.split('\n'), 1):
            if CONST.search(line):
                const.append((f, i, line.strip()[:90]))
        for m in EQ.finditer(raw):
            a, b = m.group(1).strip(), m.group(2).strip()
            if a == b and a not in ('""',):
                selfcmp.append((f, a[:60]))
    print()
    print('CONSTANT ASSERTIONS  (pass by construction)')
    for f, i, ln in const[:20]:
        print('  %-38s :%-5d %s' % (f, i, ln))
    if not const:
        print('  none')
    print()
    print('SELF-COMPARING AssertEqual(x, x)')
    for f, a in selfcmp[:20]:
        print('  %-38s %s' % (f, a))
    if not selfcmp:
        print('  none')
    print('=' * 96)


if __name__ == '__main__':
    main()
