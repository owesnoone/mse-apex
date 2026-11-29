"""What would splitting RunCycle actually cost? Measure the phases before proposing a redesign.

WHY THIS EXISTS. `orchestrator-extraction-plan.md` closed on 2026-08-22 with the extraction finished
-- 78,144 lines down to 38,006, and both instruments agreeing there is nothing left to LIFT. The last
remaining root is `RunCycle`, and the plan's verdict is that it "is the live orchestration itself:
one caller because it is the entry point... Lifting it would move the class rather than split it."

That verdict is correct and it is not a price. Every cut this project actually made was preceded by a
survey that said what the cut costs; the one time a lift was attempted without one it was reverted
after six rounds of chasing assertions. So before anyone proposes redesigning the control flow of the
function that places real orders, this asks the only question that decides whether a redesign has a
shape at all:

    IS RunCycle ONE THING, OR SEVERAL PHASES GLUED TOGETHER BY SHARED STATE?

If its phases each touch their own slice of state, the redesign has natural seams and a price. If
every phase touches the same fields, it is genuinely one procedure and the honest answer is "do not",
which is worth establishing just as firmly.

WHAT IS MEASURED, at the level a redesign would actually operate on -- statements in RunCycle's own
body, not the call closure:

  * the body is segmented into PHASES at its own top-level control-flow boundaries
  * for each phase: how many local variables it introduces, and how many it reads from earlier phases
  * the CARRY between adjacent phases -- variables written before and read after
  * which phases touch `session`, the object the whole cycle mutates

Carry is the number that matters. Two phases with a carry of one or two are separable; a phase that
reads fifteen earlier locals is welded in place.

REPORTS, DOES NOT RECOMMEND. This is a survey, exactly like `liftability_survey` and
`module_profile`. It says what a seam would cost, never that cutting is worth it.
"""
from __future__ import annotations

import io
import os
import re
import sys
from collections import OrderedDict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from money_path_closure import SRC, strip_noise  # noqa: E402

TARGET_FILE = 'FastLoopOrchestrator.cs'
TARGET = 'RunCycle'

# A local declaration: `var x =`, `Type x =`, `Type<T> x =`. Deliberately loose on the type.
DECL = re.compile(r'^\s+(?:var|[A-Z][\w\.\<\>\[\],\?]*)\s+(?P<name>[a-z_]\w*)\s*=', re.M)
IDENT = re.compile(r'(?<![\w\.])([a-z_]\w*)')
NOISE = {'if', 'else', 'for', 'foreach', 'while', 'switch', 'case', 'return', 'new', 'var', 'true',
         'false', 'null', 'this', 'base', 'try', 'catch', 'finally', 'throw', 'break', 'continue',
         'using', 'out', 'ref', 'is', 'as', 'in', 'do', 'default', 'string', 'int', 'long', 'bool',
         'decimal', 'double', 'float', 'object', 'void', 'byte', 'char', 'get', 'set', 'value'}


def method_body(text: str, name: str):
    """The brace-matched body of `name`, or None."""
    m = re.search(r'^\s+(?:private|public|internal|protected)[^\n(]*\s' + re.escape(name) + r'\s*\(',
                  text, re.M)
    if not m:
        return None
    b = text.find('{', m.end())
    if b < 0:
        return None
    depth, i, n = 0, b, len(text)
    while i < n:
        if text[i] == '{':
            depth += 1
        elif text[i] == '}':
            depth -= 1
            if depth == 0:
                return text[b + 1:i]
        i += 1
    return None


def split_phases(body: str):
    """Segment at TOP-LEVEL statement boundaries -- depth-0 blocks and the runs of plain statements
    between them. That is the granularity a redesign would move: you extract an if/try/foreach block
    or a run of sequential calls, never half of one."""
    phases, cur, depth, start = [], [], 0, 0
    lines = body.split('\n')
    for i, ln in enumerate(lines):
        opens, closes = ln.count('{'), ln.count('}')
        if depth == 0 and cur and re.match(r'\s*(if|try|foreach|for|while|switch|lock)\b', ln):
            phases.append((start, i, '\n'.join(cur)))
            cur, start = [], i
        cur.append(ln)
        depth += opens - closes
        if depth == 0 and closes and cur and len(cur) > 3:
            phases.append((start, i, '\n'.join(cur)))
            cur, start = [], i + 1
    if cur:
        phases.append((start, len(lines), '\n'.join(cur)))
    return [p for p in phases if p[2].strip()]


def main():
    path = os.path.join(SRC, TARGET_FILE)
    raw = io.open(path, encoding='utf-8-sig', errors='replace').read()
    clean = strip_noise(raw)
    body = method_body(clean, TARGET)

    print('=' * 100)
    if body is None:
        print('ABORT: %s not found in %s -- renamed, or moved.' % (TARGET, TARGET_FILE))
        sys.exit(2)
    nlines = body.count('\n') + 1
    phases = split_phases(body)
    # Scale-free visibility check, same rule as the other instruments: a body this size that
    # segments into one phase means the segmenter is blind, not that the function is atomic.
    print('VISIBILITY CHECK   %s body %d lines   phases %d (must be > 3)' % (TARGET, nlines, len(phases)))
    if nlines < 50 or len(phases) < 4:
        sys.exit('ABORT: the segmenter is not seeing the control flow.')
    print('=' * 100)

    declared = OrderedDict()          # local name -> phase index that introduces it
    per_phase = []
    for idx, (a, b, text) in enumerate(phases):
        mine = {m.group('name') for m in DECL.finditer(text)}
        used = {t for t in IDENT.findall(text) if t not in NOISE}
        per_phase.append({'lines': text.count('\n') + 1, 'declares': mine, 'uses': used,
                          'session': 'session' in used, 'start': a, 'end': b})
        for nm in mine:
            declared.setdefault(nm, idx)

    print()
    print('%-6s %6s %8s %10s %9s  %s' % ('phase', 'lines', 'declares', 'reads-back', 'session', 'from phases'))
    print('-' * 100)
    total_back = 0
    for idx, p in enumerate(per_phase):
        back = {n: declared[n] for n in p['uses']
                if n in declared and declared[n] < idx and n not in p['declares']}
        total_back += len(back)
        srcs = sorted(set(back.values()))
        print('%-6d %6d %8d %10d %9s  %s'
              % (idx, p['lines'], len(p['declares']), len(back), 'yes' if p['session'] else '-',
                 ','.join(str(x) for x in srcs[:8]) + ('...' if len(srcs) > 8 else '')))

    print()
    print('CARRY -- locals written in one phase and read in a later one')
    print('  total read-backs across all phases : %d' % total_back)
    print('  mean per phase                     : %.1f' % (total_back / max(1, len(per_phase))))
    touch = sum(1 for p in per_phase if p['session'])
    print('  phases mutating `session`          : %d of %d' % (touch, len(per_phase)))

    hot = sorted(((len([1 for i2, p2 in enumerate(per_phase)
                        if n in p2['uses'] and i2 > declared[n]]), n) for n in declared), reverse=True)
    print()
    print('  the locals that weld the phases together (read in the most later phases):')
    for cnt, nm in hot[:12]:
        if cnt:
            print('    %-34s read in %2d later phases' % (nm, cnt))

    print()
    print('READ THIS AS A PRICE, NOT A PLAN. A phase reading back one or two locals is separable; one')
    print('reading back a dozen is welded. `session` is the object the whole cycle mutates, so every')
    print('phase touching it shares one mutable state and a split has to decide who owns it.')
    print('=' * 100)


if __name__ == '__main__':
    main()
