"""Cut 3b -- gather the money path's whole 117-method static closure into one partial file.

A relocation, not a rewrite: every method keeps its name, signature, accessibility and body
byte-for-byte, and NOT ONE CALL SITE IS EDITED. Moving a static method between partial files of the
same class changes no name resolution and no behaviour; that is what makes this cut free.

Why a partial and not a separate static class. The obvious form -- `internal static class
MoneyPathHelpers` plus `using static` -- was written, applied and reverted on 2026-08-18: the deploy
compiler is Framework 4.0 csc, which is C# 5, and `using static` arrived in C# 6. It failed with
`CS1041: Identifier expected; 'static' is a keyword` in 25 files. Under C# 5 a separate class costs
qualifying roughly 5,000 call sites, which is a different cut with a different risk, and it belongs
in its own deploy. This one gets the whole dependency surface into one file at zero call-site risk.

Run with --apply to write. Without it, it reports what it would do and touches nothing.

Two failure modes this guards against, both of which have bitten this project:
  * a mover that silently drops a member -- every member is counted in and counted out, and the brace
    balance of every edited file is checked before anything is written;
  * a mover that takes a method without its documentation -- the preceding contiguous comment and
    attribute block travels with it.
"""
import os, re, sys, json

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import money_path_closure as M

SRC = M.SRC
DEST = 'FastLoopOrchestrator.SharedHelpers.cs'
APPLY = '--apply' in sys.argv

HEADER = '''using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// The COMPLETE static dependency surface of the EdgeLibrary money path, in one file.
    ///
    /// Measured, not assumed. <c>product\\tools\\audit\\money_path_closure.py</c> takes everything
    /// <c>FastLoopOrchestrator.MultiEdgePoolRuntime.cs</c> calls outside itself and follows it to a
    /// fixed point: 117 methods, 1,367 lines, spread across eight partials, <b>every one static</b> and
    /// <b>none of them calling back into the money path</b>. A leaf module. The instrument asserts it
    /// can see before it reports -- 29 files, 2,200 method bodies, 2,101 distinct call names -- because
    /// the version of this survey that ran without those assertions returned a wrong answer on
    /// 2026-08-17 and an empty result reads exactly like a clean one.
    ///
    /// WHAT THIS IS NOT. It is not a "diagnostics" file. The original survey claimed these helpers were
    /// decorative -- "none of them makes a trading decision" -- and that was the load-bearing claim, and
    /// it was wrong. <c>CeilToStep</c> sets the QUANTITY of real entry and exit orders under
    /// <c>realMoneyMode</c>. Eleven others sit inside <c>if()</c> conditions. The claim described 19 of
    /// 29 and generalised over the ten it never looked at.
    ///
    /// WHY THE MOVE IS SAFE ANYWAY. All 117 are static and read only their arguments. Relocating a
    /// static method between partial files of the same class changes no name resolution, no call site
    /// and no behaviour. Not one caller was edited to make this compile -- that is the proof, not the
    /// convenience.
    ///
    /// WHY A PARTIAL AND NOT ITS OWN CLASS. That form was written and reverted the same day. The deploy
    /// compiler is Framework 4.0 csc -- C# 5 -- and <c>using static</c> is C# 6; it failed with CS1041
    /// in 25 files. Under C# 5, hoisting these into <c>MoneyPathHelpers</c> means qualifying ~5,000 call
    /// sites. That is a different cut with a different risk profile and it gets its own deploy.
    ///
    /// WHAT IT BUYS. "What does the money path need from outside itself" stops being a question you
    /// answer by searching eight files and becomes a file you open. That is the precondition for
    /// lifting <c>MultiEdgePoolRuntime</c> into a class of its own: the job is not carrying one
    /// <c>store</c> reference across, it is carrying these.
    ///
    /// Nothing here touches instance state. If a method in this file ever needs <c>this</c>, it does not
    /// belong in this file, and the money path's dependency surface has grown a limb worth arguing about.
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {
'''

FOOTER = '''    }
}
'''

COMMENT_OR_ATTR = re.compile(r'^\s*(///|//|\[[A-Za-z])')


def balanced(text):
    clean = M.strip_noise(text)
    return clean.count('{') == clean.count('}')


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    data = json.load(open(os.path.join(here, 'money_path_closure.json')))
    closure = set(data['closure'])
    if not closure:
        sys.exit('ABORT: empty closure. Run money_path_closure.py first.')

    files = sorted(f for f in os.listdir(SRC)
                   if f.startswith('FastLoopOrchestrator') and f.endswith('.cs'))

    moved_blocks = []
    edits = {}
    taken = set()

    for f in files:
        path = os.path.join(SRC, f)
        raw = open(path, encoding='utf-8-sig', errors='replace').read()
        wanted = [m for m in M.parse_file(path) if m[0] in closure]
        if not wanted:
            continue
        lines = raw.split('\n')
        cuts = []
        for name, st, s, e, body in wanted:
            top = s
            while top - 2 >= 0 and COMMENT_OR_ATTR.match(lines[top - 2]):
                top -= 1
            cuts.append((top, e, name))
        cuts.sort()
        prev_end = 0
        for top, end, name in cuts:
            if top <= prev_end:
                sys.exit('ABORT: overlapping spans in %s at %s (line %d)' % (f, name, top))
            prev_end = end
        keep, idx = [], 1
        for top, end, name in cuts:
            keep.extend(lines[idx - 1:top - 1])
            moved_blocks.append((name, f, '\n'.join(lines[top - 1:end])))
            taken.add(name)
            idx = end + 1
        keep.extend(lines[idx - 1:])
        new = re.sub(r'\n{4,}', '\n\n\n', '\n'.join(keep))
        edits[f] = new
        print('  %-56s -%3d members' % (f, len(cuts)))

    missing = closure - taken
    if missing:
        sys.exit('ABORT: %d closure members never found: %s' % (len(missing), sorted(missing)))
    print('\n  members gathered: %d of %d in the closure' % (len(moved_blocks), len(closure)))

    moved_blocks.sort(key=lambda b: (b[1], b[0]))
    parts, current = [], None
    for name, f, block in moved_blocks:
        if f != current:
            current = f
            origin = f.replace('FastLoopOrchestrator.', '').replace('.cs', '')
            bar = '-' * 96
            parts.append('        // %s' % bar)
            parts.append('        // from %s' % origin)
            parts.append('        // %s' % bar)
            parts.append('')
        parts.append(block)
        parts.append('')
    dest_text = HEADER + '\n'.join(parts) + FOOTER

    if not balanced(dest_text):
        sys.exit('ABORT: the gathered file does not balance braces.')
    for f, text in edits.items():
        if f == DEST and not balanced(text + FOOTER):
            continue
        if f != DEST and not balanced(text):
            sys.exit('ABORT: %s does not balance braces after the cut.' % f)
    print('  brace balance: destination ok, %d donors ok' % (len(edits) - 1))

    if not APPLY:
        print('\nDRY RUN -- nothing written. Re-run with --apply.')
        return

    # CRLF everywhere: this repository is CRLF, and rewriting 8 files as LF turns a 1,400-line
    # relocation into a 20,000-line diff nobody can review.
    def write(path, text):
        data = text.replace('\r\n', '\n').replace('\n', '\r\n').encode('utf-8-sig')
        open(path, 'wb').write(data)

    for f, text in edits.items():
        if f == DEST:
            continue
        write(os.path.join(SRC, f), text)
    write(os.path.join(SRC, DEST), dest_text)
    print('\nAPPLIED: %s rebuilt with %d members; %d donors trimmed'
          % (DEST, len(moved_blocks), len(edits) - 1))


if __name__ == '__main__':
    main()
