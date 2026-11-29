"""Transitive dependency closure of the EdgeLibrary money path.

Sampling a large file's class usage broke this project's build once (2026-08-11). The standing rule
is exhaustive closure, never a sample -- so this walks every partial of FastLoopOrchestrator, parses
every method body by brace matching, and follows calls to fixed point.

IT ASSERTS IT CAN SEE BEFORE IT REPORTS. A parser that silently matches nothing returns an empty
closure, and an empty result reads exactly like a clean one. The version of the survey that produced
the wrong answer on 2026-08-17 did not have these assertions.
"""
import io, os, re, sys, json
from collections import defaultdict

SRC = r'C:\APEX\product\source\domains\ExchangeClient'
TARGET = 'FastLoopOrchestrator.MultiEdgePoolRuntime.cs'

# A member declaration line: modifiers, return type, name, open paren. Deliberately loose on the
# return type (generics, arrays, qualified names) and strict on the modifier prefix, because every
# member of these partials carries one.
DECL = re.compile(
    r'^\s{4,}(?P<mods>(?:(?:private|public|internal|protected|static|sealed|override|virtual|async|new|partial|extern|unsafe|readonly)\s+)+)'
    r'(?P<ret>[A-Za-z_][\w\.\<\>\[\],\s\?]*?)\s+'
    r'(?P<name>[A-Za-z_]\w*)\s*'
    r'(?P<generic><[\w\s,\.\<\>\[\]]+>)?\s*'
    r'\('
)
# Declaration keywords that are not calls. Kept small on purpose: over-excluding hides real edges.
NOT_A_CALL = {
    'if', 'while', 'for', 'foreach', 'switch', 'catch', 'lock', 'using', 'return', 'new', 'sizeof',
    'typeof', 'nameof', 'fixed', 'checked', 'unchecked', 'await', 'throw', 'base', 'this', 'do',
    'else', 'get', 'set',
}

# `this.` IS NOT A RECEIVER, IT IS THE SAME CLASS. Corrected 2026-08-18 after this regex reported
# FastLoopOrchestrator.CandidateClassification.cs as having ZERO callers -- 2,354 lines that looked
# dead. They are not: PublishCandidateClassification is called four times, every one of them written
# `this.PublishCandidateClassification(...)`, and the negative lookbehind on `.` threw all four away.
#
# The lookbehind is right for `client.GetX(` and `Type.Helper(`, which are calls on OTHER types and do
# not belong in a same-class call graph. It is wrong for `this.`, which is how every instance method in
# this codebase is called. So allow that one prefix explicitly and keep excluding the rest.
#
# What this corrected, and what it did not: the 117-method closure is entirely static-to-static and is
# unaffected; the step-3 fixed point was verified by the compiler, which does not share this blindness.
# What it DID corrupt is any count of "who calls into this partial" -- every such number produced
# before this fix understates by however many callers used `this.`.
CALL = re.compile(r'(?<![\w\.])(?:this\s*\.\s*)?([A-Za-z_]\w*)\s*(?:<[\w\s,\.\<\>\[\]]+>\s*)?\(')


def strip_noise(text):
    """Blank out strings, chars and comments so a method name inside a literal is not read as a call.
    Length is preserved for line arithmetic wherever it is cheap to do so."""
    out, i, n = [], 0, len(text)
    while i < n:
        c = text[i]
        if c == '@' and i + 1 < n and text[i + 1] == '"':
            j = i + 2
            while j < n:
                if text[j] == '"':
                    if j + 1 < n and text[j + 1] == '"':
                        j += 2
                        continue
                    break
                j += 1
            seg = text[i:j + 1]
            out.append(''.join(ch if ch == '\n' else ' ' for ch in seg))
            i = j + 1
            continue
        if c == '"':
            j = i + 1
            while j < n and text[j] != '"':
                j += 2 if text[j] == '\\' else 1
            out.append(' ' * (min(j, n - 1) - i + 1))
            i = j + 1
            continue
        if c == "'":
            j = i + 1
            while j < n and text[j] != "'":
                j += 2 if text[j] == '\\' else 1
            out.append(' ' * (min(j, n - 1) - i + 1))
            i = j + 1
            continue
        if c == '/' and i + 1 < n and text[i + 1] == '/':
            j = text.find('\n', i)
            j = n if j < 0 else j
            out.append(' ' * (j - i))
            i = j
            continue
        if c == '/' and i + 1 < n and text[i + 1] == '*':
            j = text.find('*/', i)
            j = n if j < 0 else j + 2
            seg = text[i:j]
            out.append(''.join(ch if ch == '\n' else ' ' for ch in seg))
            i = j
            continue
        out.append(c)
        i += 1
    return ''.join(out)


def parse_file(path):
    """Return [(name, is_static, start_line, end_line, body)] for every member with a brace body."""
    raw = open(path, encoding='utf-8-sig', errors='replace').read()
    clean = strip_noise(raw)
    lines = clean.split('\n')
    offs, acc = [], 0
    for ln in lines:
        offs.append(acc)
        acc += len(ln) + 1
    members = []
    for idx, line in enumerate(lines):
        m = DECL.match(line)
        if not m:
            continue
        name = m.group('name')
        if name in NOT_A_CALL:
            continue
        start = offs[idx] + m.end() - 1
        depth, j = 0, start
        while j < len(clean):
            if clean[j] == '(':
                depth += 1
            elif clean[j] == ')':
                depth -= 1
                if depth == 0:
                    break
            j += 1
        k = j + 1
        while k < len(clean) and clean[k] in ' \t\r\n':
            k += 1
        if k >= len(clean) or clean[k] != '{':
            continue  # expression-bodied, abstract, or a declaration this model does not cover
        d, e = 0, k
        while e < len(clean):
            if clean[e] == '{':
                d += 1
            elif clean[e] == '}':
                d -= 1
                if d == 0:
                    break
            e += 1
        members.append((name, 'static' in m.group('mods'), idx + 1, clean[:e].count('\n') + 1,
                        clean[k:e + 1]))
    return members


def calls_in(body):
    return {c for c in CALL.findall(body) if c not in NOT_A_CALL}


# A member declaration line, used ONLY by the visibility check below to answer "does this file
# contain anything method-shaped?". Deliberately blunter than DECL: the question is whether the file
# has declarations at all, not which of them parse.
METHODISH = re.compile(r'^\s{8}(?:private|public|internal|protected)[\w\s\.\<\>\[\],\?]*\(')


def partial_files():
    """Every partial of FastLoopOrchestrator, in a stable order. One definition, four instruments."""
    return sorted(f for f in os.listdir(SRC)
                  if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))


def assert_visible(files, per_file, label='VISIBILITY CHECK'):
    """Prove the parser can see the code, WITHOUT an absolute member count.

    THE ABSOLUTE FLOOR WAS THE WRONG CHECK, AND IT KILLED TWO INSTRUMENTS BEFORE ANYONE LOOKED.
    It began at 1,500 members, was recalibrated to 1,200 on 2026-08-19 with the reason attached, and
    then the extraction took the class from 2,188 members to 837. Both `money_path_closure` and
    `liftability_survey` have refused to run ever since -- not because the parser went blind, but
    because the work they measure SUCCEEDED. An instrument that fails exactly when its subject
    improves is not a check, it is a countdown; and a threshold edited down to whatever passes today
    has stopped being a check either way. `latent_modules` was given the scale-free form on
    2026-08-19 and survived; its two siblings were not, and died silently. Same shape as the runtime
    gate that spent two months warning about a deleted binary.

    The failure this exists to catch is a parser matching NOTHING, and that needs no absolute count.
    What a blind parser looks like is a file full of method declarations yielding zero members. That
    check has no number to re-tune, and it gets STRICTER as the class shrinks rather than weaker,
    because every remaining file must still parse.

    The discriminator is not file SIZE -- ReadbackKeys.cs and SupportingContracts.cs are substantial
    and legitimately hold a nested constants class and a pile of properties, not one method. It is
    whether the file contains anything method-SHAPED.
    """
    empty = []
    for f in files:
        if per_file.get(f):
            continue
        raw = io.open(os.path.join(SRC, f), encoding='utf-8-sig', errors='replace').read()
        if any(METHODISH.match(ln) for ln in strip_noise(raw).split('\n')):
            empty.append(f)
    total = sum(len(v) for v in per_file.values())
    print('%s   partials %d   members %d   parsed-empty-despite-content %d (must be 0)'
          % (label, len(files), total, len(empty)))
    if not files or empty:
        if empty:
            print('  files with method declarations that parsed to zero members: %s' % empty)
        sys.exit('ABORT: the parser is not seeing the code. An empty closure reads as a clean one.')


def main():
    files = partial_files()
    defined = defaultdict(list)
    is_static = {}
    bodies = defaultdict(list)
    per_file = {}
    for f in files:
        ms = parse_file(os.path.join(SRC, f))
        per_file[f] = ms
        for name, st, s, e, body in ms:
            defined[name].append(f)
            # False wins: one instance overload taints the name for relocation purposes.
            is_static[name] = is_static.get(name, True) and st
            bodies[name].append(body)

    all_call_names = set()
    for name in bodies:
        for b in bodies[name]:
            all_call_names |= calls_in(b)

    # ---- the instrument proves it can see, before it reports anything ------------------------
    print('=' * 78)
    assert_visible(files, per_file, 'VISIBILITY CHECK -- reports only if the parser can see')
    # One check that IS bound to a specific name, and should be: this survey walks a NAMED file, so if
    # that file stopped existing the closure it reports is the closure of nothing. Unlike a member
    # count this does not drift as the class shrinks -- it is false only if the target was renamed or
    # lifted away, which is exactly when the report would be meaningless.
    if TARGET not in per_file:
        sys.exit('ABORT: target %s is not among the partials -- renamed, or lifted away?' % TARGET)
    print('  target %-44s %5d members   %d distinct call names'
          % (TARGET, len(per_file[TARGET]), len(all_call_names)))
    print('=' * 78)


    target_names = {n for n, *_ in per_file[TARGET]}
    seed = set()
    for name, st, s, e, body in per_file[TARGET]:
        seed |= calls_in(body)
    seed = {c for c in seed if c in defined and c not in target_names}

    closure, frontier = set(seed), set(seed)
    while frontier:
        nxt = set()
        for name in frontier:
            for b in bodies[name]:
                for c in calls_in(b):
                    if c in defined and c not in closure and c not in target_names:
                        nxt.add(c)
        closure |= nxt
        frontier = nxt

    cycle = {c for c in closure if TARGET in defined[c]}
    instance = sorted(c for c in closure if not is_static[c])
    by_file = defaultdict(list)
    for c in closure:
        for f in defined[c]:
            by_file[f].append(c)

    # Call VOLUME, not method count. The 2026-08-17 survey reported 29 methods as "29 calls".
    volume = defaultdict(int)
    for name, st, s, e, body in per_file[TARGET]:
        for c in CALL.findall(body):
            if c in closure:
                volume[c] += 1

    lines_moved = 0
    for f, ms in per_file.items():
        if f == TARGET:
            continue
        for name, st, s, e, body in ms:
            if name in closure:
                lines_moved += (e - s + 1)

    print('\nMONEY PATH CLOSURE  (seed = everything %s calls outside itself)' % TARGET)
    print('  seed methods              %d' % len(seed))
    print('  FULL CLOSURE              %d methods, %d lines' % (len(closure), lines_moved))
    print('  instance methods in it    %d %s' % (len(instance), instance if instance else '-- every one static'))
    print('  members still in target   %d %s' % (len(cycle), sorted(cycle) if cycle else '-- no cycle'))
    print('  spread across             %d of %d partials' % (len(by_file), len(files)))
    print('  call VOLUME from target   %d' % sum(volume.values()))
    print('\n  by partial:')
    for f in sorted(by_file, key=lambda x: -len(by_file[x])):
        print('    %-56s %3d' % (f, len(by_file[f])))
    print('\n  hottest 10 by call volume:')
    for c, v in sorted(volume.items(), key=lambda kv: -kv[1])[:10]:
        print('    %-44s %4d calls   %s' % (c, v, defined[c][0].replace('FastLoopOrchestrator.', '')))

    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'money_path_closure.json')
    json.dump({'closure': sorted(closure), 'by_file': {k: sorted(v) for k, v in by_file.items()},
               'instance': instance, 'cycle': sorted(cycle), 'lines': lines_moved,
               'target_members': sorted(target_names)}, open(out, 'w'), indent=1)
    print('\n  written: %s' % out)


if __name__ == '__main__':
    main()
