"""Who else calls the money-path closure, and which files a cut would have to touch.

The closure is 117 statics. Moving them out of FastLoopOrchestrator into a named utility only stays
a free relocation if every call site keeps binding to the same method. This lists the call sites so
that claim is measured rather than assumed.
"""
import os, json, sys
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M

data = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                   'money_path_closure.json')))
closure = set(data['closure'])

SRCROOT = r'C:\APEX\product\source'
TESTROOT = r'C:\APEX\product\tests'

# Every .cs file in the product, not just the ExchangeClient partials -- a static that another
# DOMAIN calls cannot simply be moved behind `using static`.
callers = defaultdict(lambda: defaultdict(int))
for root in (SRCROOT, TESTROOT):
    for dirpath, _dirs, fnames in os.walk(root):
        if os.sep + 'obj' in dirpath or os.sep + 'bin' in dirpath:
            continue
        for fn in fnames:
            if not fn.endswith('.cs'):
                continue
            p = os.path.join(dirpath, fn)
            clean = M.strip_noise(open(p, encoding='utf-8-sig', errors='replace').read())
            for c in M.CALL.findall(clean):
                if c in closure:
                    callers[os.path.relpath(p, r'C:\APEX')][c] += 1

# a definition site is not a call site; subtract the declarations we know about
defined_in = {}
for f, names in data['by_file'].items():
    for n in names:
        defined_in.setdefault(n, []).append(f)

print('FILES THAT CALL A CLOSURE MEMBER')
print('%-78s %6s %6s' % ('file', 'names', 'calls'))
inside, outside = [], []
for f in sorted(callers, key=lambda x: -sum(callers[x].values())):
    names, total = len(callers[f]), sum(callers[f].values())
    row = '%-78s %6d %6d' % (f, names, total)
    if 'ExchangeClient' + os.sep + 'FastLoopOrchestrator' in f:
        inside.append(row)
    else:
        outside.append((f, names, total))
    print(row)

print('\nPARTIALS OF FastLoopOrchestrator that call the closure: %d' % len(inside))
print('FILES OUTSIDE THOSE PARTIALS that call the closure: %d' % len(outside))
for f, n, t in outside:
    print('   %-74s %3d names %4d calls' % (f, n, t))
    print('      ' + ', '.join(sorted(callers[f])[:12]))

# names defined in more than one file = overloads split across partials; those must move together
multi = {n: v for n, v in defined_in.items() if len(v) > 1}
print('\nCLOSURE NAMES DEFINED IN MORE THAN ONE PARTIAL (overloads that must move together): %d' % len(multi))
for n, v in sorted(multi.items()):
    print('   %-44s %s' % (n, [x.replace('FastLoopOrchestrator.', '') for x in v]))
