"""Classify every registered validation test by WHAT IT ACTUALLY CHECKS.

85 tests were deleted on 2026-08-06 for asserting that the trust layer had produced non-empty
strings -- that the code RAN, not that anything it claims is true. The one named "canonical publish
converges to source authority" hashed no binary and opened no payload.

The obvious follow-up question is how many of the SURVIVING tests have the same shape. If a material
number do, then "89/89 green" means less than it appears and every gate built on it is weaker than
believed. This answers that by reading the test bodies rather than trusting the count.

Three classes:
  SOURCE_TEXT   greps .cs source and asserts on string patterns. Breaks on a rename, passes on a
                logic change that keeps the strings. Tests the shape of the code, not its behaviour.
  ARTIFACT_ONLY reads a JSON/MD artifact and only asserts it is non-empty / has rows. Confirms a
                writer ran. Says nothing about correctness.
  BEHAVIOURAL   constructs inputs, calls the code under test, asserts on what it returns or writes.
"""
import os
import re
from collections import defaultdict
from pathlib import Path

TESTS = Path(__file__).resolve().parents[2] / "tests" / "EndgameTests"

RUNCASE = re.compile(r'RunCase\(\s*"([^"]+)"\s*,\s*"([^"]+)"\s*,\s*\(\)\s*=>\s*([A-Za-z0-9_]+)\s*\(')
DEF = re.compile(r'^\s*private static (?:void|bool|string|int|double|decimal|long)\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(')

SOURCE_READ = re.compile(r'CachedReadAllText|ReadSplitSource|Paths\.SourceRoot|ReadAllText\([^)]*SourceRoot', re.I)
STRING_ASSERT = re.compile(r'\.IndexOf\(|\.Contains\(|Regex\.|StartsWith\(|EndsWith\(')
ARTIFACT_READ = re.compile(r'Store\.ReadJson|ReadAllText\([^)]*Runtime')
WEAK_ASSERT = re.compile(r'IsNullOrWhiteSpace|IsNullOrEmpty|\.Count\s*>\s*0|\.Count\s*>=\s*1|!= null')
CALLS_DOMAIN = re.compile(r'Apex\.Domains\.[A-Za-z.]+\.[A-Za-z]+\(|new Apex\.Domains\.')


def load():
    src = {}
    for name in os.listdir(TESTS):
        if name.endswith('.cs'):
            src[name] = open(os.path.join(TESTS, name), encoding='latin-1').read()
    return src


def method_body(all_src, method):
    for name, text in all_src.items():
        lines = text.split('\n')
        for i, l in enumerate(lines):
            m = DEF.match(l)
            if m and m.group(1) == method:
                depth, seen, out = 0, False, []
                for j in range(i, min(len(lines), i + 600)):
                    out.append(lines[j])
                    depth += lines[j].count('{') - lines[j].count('}')
                    if '{' in lines[j]:
                        seen = True
                    if seen and depth <= 0:
                        return name, '\n'.join(out)
                return name, '\n'.join(out)
    return None, ''


def expand(all_src, method, depth=0, seen=None):
    """Body of a test plus the bodies of the private helpers it calls (batch tests fan out)."""
    if seen is None:
        seen = set()
    if method in seen or depth > 3:
        return ''
    seen.add(method)
    _f, body = method_body(all_src, method)
    total = body
    for callee in set(re.findall(r'\b(Test[A-Za-z0-9_]+)\s*\(', body)):
        if callee != method:
            total += '\n' + expand(all_src, callee, depth + 1, seen)
    return total


def classify(body):
    src_text = bool(SOURCE_READ.search(body)) and bool(STRING_ASSERT.search(body))
    behavioural = bool(CALLS_DOMAIN.search(body))
    artifact = bool(ARTIFACT_READ.search(body))
    weak = bool(WEAK_ASSERT.search(body))
    if behavioural:
        return 'BEHAVIOURAL'
    if src_text:
        return 'SOURCE_TEXT'
    if artifact and weak:
        return 'ARTIFACT_ONLY'
    if artifact:
        return 'ARTIFACT_CHECKED'
    return 'UNCLEAR'


def main():
    all_src = load()
    prog = all_src.get('Program.cs', '')
    cases = RUNCASE.findall(prog)
    print('registered test cases: %d\n' % len(cases))

    buckets = defaultdict(list)
    for cat, desc, method in cases:
        body = expand(all_src, method)
        buckets[classify(body)].append((cat, desc, method, len(body)))

    order = ['BEHAVIOURAL', 'ARTIFACT_CHECKED', 'ARTIFACT_ONLY', 'SOURCE_TEXT', 'UNCLEAR']
    for k in order:
        v = buckets.get(k, [])
        print('%-17s %3d' % (k, len(v)))
    print()
    for k in ('SOURCE_TEXT', 'ARTIFACT_ONLY', 'UNCLEAR'):
        v = buckets.get(k, [])
        if not v:
            continue
        print('--- %s (%d) ---' % (k, len(v)))
        for cat, desc, method, size in sorted(v, key=lambda x: -x[3])[:40]:
            print('  [%s] %s  ->  %s (%d chars)' % (cat, desc[:58], method, size))
        print()


if __name__ == '__main__':
    main()
