"""Cut 3c -- lift the EdgeLibrary money path out of FastLoopOrchestrator into a class of its own.

WHAT MOVES, AND WHY IT IS NOT THE WHOLE FILE. The extraction plan said: lift
FastLoopOrchestrator.MultiEdgePoolRuntime.cs, 5,275 lines, one instance dependency. Measured, that is
wrong in a way that matters -- 117 of the file's 163 members are called from OTHER partials, so
lifting the file would produce a class with 117 public entry points, which is the same problem in a
new costume.

The seam is not the file. It is the fixed point: the largest set of members that nothing outside it
calls, given one permitted entry. Computed by money_path_liftability.py, it is 11 members and 1,665
lines -- the two instance methods (RunEdgeLibraryDecisionCycle, ExecuteEdgeLibraryOrders) plus the
nine statics only they use. That set calls OUT to exactly two names, 17 call sites.

IsEdgeLibraryOwnedSymbol is moved with it despite having one caller in AccountReconciliation, because
it and the moving PublishEdgeLibraryOwnedSymbols share mutable static state. Splitting a writer from
its reader across a new class boundary is how shared state becomes invisible; the ownership registry
belongs with the code that takes ownership. That one call site is edited.

Run with --apply to write. Without it, it reports and touches nothing.
"""
import os, re, sys, json

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M

SRC = M.SRC
TARGET = os.path.join(SRC, M.TARGET)
NEW = os.path.join(SRC, 'EdgeLibraryDecisionRuntime.cs')
APPLY = '--apply' in sys.argv

EXTRA_MEMBER = 'IsEdgeLibraryOwnedSymbol'
ENTRY = 'RunEdgeLibraryDecisionCycle'
# names the lifted module keeps calling on the class it left
OUTBOUND = ('SafeText', 'CeilToStep')

FIELDS = [
    'edgeLibraryPositionsReconciled', '_corrReturnsCache', 'MainnetBurnInMaxNotionalUsd',
    'edgeLibraryOrphanSweepDone', '_corrReturnsCacheAtMs', 'CorrelationSizingMinScale',
    'MainnetBurnInArmFileName', 'MainnetBurnInArmToken', 'ReconcileDefaultStopBps',
    'ReconcileDefaultHoldIntervals', 'EdgeLibraryExecutionLedgerFile', 'ExitRepriceAgeMs',
    'ExitRepriceEscalationStep', 'WriteAheadUnconfirmedGraceMs', 'PendingEntryMaxAgeMs',
    'CorrReturnsCacheRefreshMs', 'EdgeLibraryDecisionStateFile', 'edgeLibraryOwnedSymbols',
]

HEADER = '''using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// The EdgeLibrary decision cycle -- the only path in this system that can put an order on an
    /// exchange -- as a class instead of a region of a 78,144-line one.
    ///
    /// WHAT IS HERE, AND WHY IT IS NOT THE WHOLE OF MultiEdgePoolRuntime. The extraction plan called
    /// for lifting that file: 5,275 lines, "one instance dependency". Measured, 117 of its 163 members
    /// are called from other partials of <c>FastLoopOrchestrator</c>. Lifting the file would have
    /// produced a class with 117 public entry points -- the same god object with a new name. The file
    /// was never the seam; it was a folder.
    ///
    /// The seam is the fixed point: the largest set of members nothing outside calls, given one
    /// permitted entry. That is these -- two instance methods and the statics only they use. Everything
    /// else in that file was shared infrastructure that merely happened to be filed next to the money
    /// path.
    ///
    /// ONE INSTANCE DEPENDENCY, AND IT IS REAL. <c>store</c>, taken through the constructor, used once
    /// (the decision-state write). Verified two ways, because <c>this.</c> is optional in C# and a grep
    /// for it cannot see a bare field read: one <c>this.</c> reference in the source, and zero bare
    /// identifiers in any member body resolving to an instance field of the old class.
    ///
    /// WHAT IT STILL CALLS BACK. Two names, seventeen call sites: <c>SafeText</c> and
    /// <c>CeilToStep</c>, both in <c>FastLoopOrchestrator.SharedHelpers.cs</c>. <c>CeilToStep</c> is
    /// not decoration -- it sets the QUANTITY of real entry and exit orders under
    /// <c>realMoneyMode</c>. It stays behind because the rest of the orchestrator uses it too, and
    /// under C# 5 there is no <c>using static</c> to make a shared utility free.
    ///
    /// WHY THIS IS THE PRIZE. The decision cycle can now be constructed with a store and called. Until
    /// today the only way to exercise the live order path was to start the whole orchestrator, which is
    /// why <c>PermanentAutonomyTZBatch</c> takes 95 seconds and has a history of hanging.
    /// </summary>
    internal sealed class EdgeLibraryDecisionRuntime
    {
        private readonly JsonFileStore store;

        /// <summary>
        /// The money path's entire external state, in one parameter. If this constructor ever grows a
        /// second one, the seam measured on 2026-08-18 has moved and the survey should be re-run
        /// before anyone accepts the change.
        /// </summary>
        internal EdgeLibraryDecisionRuntime(JsonFileStore store)
        {
            if (store == null)
            {
                throw new ArgumentNullException("store");
            }

            this.store = store;
        }

'''

FOOTER = '''    }
}
'''

COMMENT_OR_ATTR = re.compile(r'^\s*(///|//|\[[A-Za-z])')


def balanced(text):
    clean = M.strip_noise(text)
    return clean.count('{') == clean.count('}')


def span_with_docs(lines, start):
    top = start
    while top - 2 >= 0 and COMMENT_OR_ATTR.match(lines[top - 2]):
        top -= 1
    return top


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    module = set(json.load(open(os.path.join(here, 'money_path_module.json'))))
    module.add(EXTRA_MEMBER)

    raw = open(TARGET, encoding='utf-8-sig', errors='replace').read()
    lines = raw.split('\n')
    members = M.parse_file(TARGET)
    by_name = {n: (st, s, e) for n, st, s, e, _b in members}

    missing = module - set(by_name)
    if missing:
        sys.exit('ABORT: members not found in the target file: %s' % sorted(missing))

    cuts = []
    for n in module:
        st, s, e = by_name[n]
        cuts.append((span_with_docs(lines, s), e, n))

    # field / const declarations, located on the stripped text so a match inside a string is impossible
    clean_lines = M.strip_noise(raw).split('\n')
    for fname in FIELDS:
        pat = re.compile(r'^\s{8}(?:(?:private|public|internal|protected|static|readonly|volatile|const|new)\s+)+'
                         r'[A-Za-z_][\w\.\<\>\[\],\s\?]*?\s+' + re.escape(fname) + r'\s*(?:=[^;]*)?;\s*$')
        hits = [i + 1 for i, l in enumerate(clean_lines) if pat.match(l)]
        if len(hits) != 1:
            sys.exit('ABORT: %s matched %d declaration lines, expected 1' % (fname, len(hits)))
        cuts.append((span_with_docs(lines, hits[0]), hits[0], fname))

    cuts.sort()
    prev = 0
    for top, end, n in cuts:
        if top <= prev:
            sys.exit('ABORT: overlapping span at %s (line %d)' % (n, top))
        prev = end

    keep, moved, idx = [], [], 1
    for top, end, n in cuts:
        keep.extend(lines[idx - 1:top - 1])
        moved.append((n, '\n'.join(lines[top - 1:end])))
        idx = end + 1
    keep.extend(lines[idx - 1:])
    trimmed = re.sub(r'\n{4,}', '\n\n\n', '\n'.join(keep))

    # ---- rewrite the moved text ---------------------------------------------------------------
    qualified = 0
    out_blocks = []
    for n, block in moved:
        for name in OUTBOUND:
            block, k = re.subn(r'(?<![\w\.])' + name + r'\s*\(', 'FastLoopOrchestrator.' + name + '(', block)
            qualified += k
        if n == ENTRY:
            block = block.replace('private void ' + ENTRY + '(', 'internal void ' + ENTRY + '(', 1)
        if n == EXTRA_MEMBER:
            block = block.replace('private static ', 'internal static ', 1)
        out_blocks.append(block)

    new_text = HEADER + '\n\n'.join(out_blocks) + '\n' + FOOTER

    print('LIFT MONEY PATH')
    print('  members moved      %d' % len(module))
    print('  fields/consts      %d' % len(FIELDS))
    print('  lines moved        %d' % sum(b.count('\n') + 1 for _n, b in moved))
    print('  outbound calls qualified to FastLoopOrchestrator.  %d' % qualified)
    print('  target file        %d -> %d lines' % (len(lines), trimmed.count('\n') + 1))

    if qualified != 17:
        print('  WARNING: expected 17 outbound call sites, qualified %d -- the measurement and the'
              % qualified)
        print('           rewrite disagree. Read before applying.')
    if not balanced(new_text):
        sys.exit('ABORT: the new class does not balance braces.')
    if not balanced(trimmed):
        sys.exit('ABORT: the target file does not balance braces after the cut.')
    print('  brace balance      both files ok')

    if not APPLY:
        print('\nDRY RUN -- nothing written. Re-run with --apply.')
        return

    def write(path, text):
        open(path, 'wb').write(text.replace('\r\n', '\n').replace('\n', '\r\n').encode('utf-8-sig'))

    write(NEW, new_text)
    write(TARGET, trimmed)
    print('\nAPPLIED: %s written, %s trimmed' % (os.path.basename(NEW), os.path.basename(TARGET)))
    print('  still to do by hand: SafeText/CeilToStep -> internal, the FastLoopOrchestrator call site,')
    print('  the AccountReconciliation call to IsEdgeLibraryOwnedSymbol, and the source-string tests.')


if __name__ == '__main__':
    main()
