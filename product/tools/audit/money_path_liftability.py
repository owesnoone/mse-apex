"""Can MultiEdgePoolRuntime be lifted out of FastLoopOrchestrator, and what would break?

Two questions the extraction plan answers by assertion and this answers by measurement:

  1. WHO ELSE CALLS IN. If only one method of the money path is called from outside it, the lift is a
     class with one public entry point. If twenty are, it is a class with twenty, and the seam is not
     where the plan says it is.

  2. IS THE INSTANCE DEPENDENCY REALLY ONE. The plan counts `this.store` and finds one occurrence.
     C# does not require `this.` -- a bare `store.WriteJson(...)` is the same reference and a grep for
     `this\\.` cannot see it. So this resolves every bare identifier in the money path against the
     class's actual instance fields.

A wrong answer to either is the kind that compiles.
"""
import os, re, sys, json
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M

SRC = M.SRC
TARGET = M.TARGET

FIELD = re.compile(
    r'^\s{4,}(?P<mods>(?:(?:private|public|internal|protected|static|readonly|volatile|const|new)\s+)+)'
    r'(?P<type>[A-Za-z_][\w\.\<\>\[\],\s\?]*?)\s+'
    r'(?P<name>[A-Za-z_]\w*)\s*(?:=[^;]*)?;\s*$'
)
IDENT = re.compile(r'(?<![\w\.])([A-Za-z_]\w*)')


def main():
    files = sorted(f for f in os.listdir(SRC)
                   if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))
    per_file = {f: M.parse_file(os.path.join(SRC, f)) for f in files}
    target_members = {n: (st, s, e) for n, st, s, e, _b in per_file[TARGET]}

    # ---- instance fields of the class, from every partial ------------------------------------
    inst_fields, static_fields = {}, {}
    for f in files:
        raw = M.strip_noise(open(os.path.join(SRC, f), encoding='utf-8-sig', errors='replace').read())
        # only lines at class-member indentation that are NOT inside a method body: approximate by
        # requiring exactly 8 spaces of indent, the class-member level in this codebase
        for line in raw.split('\n'):
            if not line.startswith('        ') or line.startswith('         '):
                continue
            m = FIELD.match(line)
            if not m:
                continue
            mods = m.group('mods')
            name = m.group('name')
            if name in M.NOT_A_CALL:
                continue
            if 'static' in mods or 'const' in mods:
                static_fields[name] = f
            else:
                inst_fields[name] = f

    print('CLASS FIELDS  instance=%d  static/const=%d' % (len(inst_fields), len(static_fields)))

    # ---- 1. who calls into the money path ----------------------------------------------------
    inbound = defaultdict(lambda: defaultdict(int))
    for f in files:
        if f == TARGET:
            continue
        raw = M.strip_noise(open(os.path.join(SRC, f), encoding='utf-8-sig', errors='replace').read())
        for c in M.CALL.findall(raw):
            if c in target_members:
                inbound[c][f] += 1
    # and from the rest of the product
    outside = defaultdict(lambda: defaultdict(int))
    for root in (r'C:\APEX\product\source', r'C:\APEX\product\tests'):
        for dp, _d, fns in os.walk(root):
            if os.sep + 'obj' in dp or os.sep + 'bin' in dp:
                continue
            for fn in fns:
                if not fn.endswith('.cs') or (dp == SRC and fn.startswith('FastLoopOrchestrator')):
                    continue
                raw = M.strip_noise(open(os.path.join(dp, fn), encoding='utf-8-sig',
                                         errors='replace').read())
                for c in M.CALL.findall(raw):
                    if c in target_members:
                        outside[c][os.path.relpath(os.path.join(dp, fn), r'C:\APEX')] += 1

    print('\n1. INBOUND CALLS -- money-path members called from outside %s' % TARGET)
    if not inbound and not outside:
        print('   none. The money path has no public surface at all, which cannot be right.')
    for c in sorted(set(inbound) | set(outside)):
        srcs = dict(inbound.get(c, {}))
        srcs.update(outside.get(c, {}))
        total = sum(srcs.values())
        print('   %-46s %3d calls from %s' % (c, total, ', '.join(sorted(srcs))))
    print('   => entry points the lifted class must expose: %d' % len(set(inbound) | set(outside)))

    # ---- 2. instance state the money path actually touches -----------------------------------
    hits = defaultdict(int)
    where = defaultdict(list)
    for name, st, s, e, body in per_file[TARGET]:
        # a static member cannot touch instance state at all; check anyway, the compiler agrees
        for ident in IDENT.findall(body):
            if ident in inst_fields:
                hits[ident] += 1
                if len(where[ident]) < 4:
                    where[ident].append(name)
    raw_target = M.strip_noise(open(os.path.join(SRC, TARGET), encoding='utf-8-sig',
                                    errors='replace').read())
    this_refs = len(re.findall(r'\bthis\s*\.', raw_target))

    print('\n2. INSTANCE STATE the money path touches')
    print('   `this.` references in the file: %d' % this_refs)
    if not hits:
        print('   NO instance field referenced by any name. That would make the lift free -- and it')
        print('   disagrees with the `this.store` the plan records, so treat it as a parser failure.')
    for name, n in sorted(hits.items(), key=lambda kv: -kv[1]):
        print('   %-28s %4d refs  declared in %-44s e.g. %s'
              % (name, n, inst_fields[name].replace('FastLoopOrchestrator.', ''), ', '.join(where[name])))
    print('   => constructor parameters the lifted class needs: %d' % len(hits))

    # ---- 3. how many members are instance vs static ------------------------------------------
    inst_methods = [n for n, (st, s, e) in target_members.items() if not st]
    print('\n3. MONEY PATH MEMBERS  total=%d  instance=%d  static=%d'
          % (len(target_members), len(inst_methods), len(target_members) - len(inst_methods)))
    print('   instance methods (these carry the class dependency): %s'
          % (', '.join(sorted(inst_methods)) if inst_methods else 'none'))

    json.dump({'entry_points': sorted(set(inbound) | set(outside)),
               'instance_fields_used': {k: v for k, v in hits.items()},
               'instance_methods': sorted(inst_methods),
               'target_members': sorted(target_members)},
              open(os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                'money_path_liftability.json'), 'w'), indent=1)


if __name__ == '__main__':
    main()
