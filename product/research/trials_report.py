"""What has already been tested, what the bar is today, and what the bar alone would have let through.

WHY THIS EXISTS. The trials ledger has 232 entries and was, until now, write-only: things were
appended to it and the only thing ever read back was the line count. That made it a counter, not a
record. Two failures follow directly, and both happened:

  RE-TESTING. "Have we tried this?" was answered from memory files and from reading old scripts. That
  is how the premium index came to be screened at the live 48h horizon -- discarding the 1h resolution
  that was its entire reason for being interesting -- and only re-tested properly afterwards.

  A BAR NOBODY LOOKED UP. Four scripts written on 2026-08-07 pasted `DEFLATED_BAR = 3.66` as a
  literal. It was correct the day it was typed, which is exactly what makes a hardcoded bar
  dangerous: indistinguishable from a live one until the ledger grows and it silently becomes too
  lenient.

THE MOST USEFUL VIEW IS THE LAST SECTION. It lists entries whose |t| clears TODAY's bar and which
were rejected anyway. On 2026-08-07 that is five of the day's own screens. Every one died on
something the t-stat cannot see: return correlation with the live edge (duplicate exposure), the cost
floor, or collapse at account level. The deflated bar is necessary and nowhere near sufficient, and
this section is the standing evidence for that.

Run:  python trials_report.py [--all]
"""
from __future__ import annotations

import json
import os
import sys
from collections import Counter, defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import Bench, TRIALS_LEDGER          # noqa: E402


def load():
    rows = []
    if not os.path.exists(TRIALS_LEDGER):
        return rows
    with open(TRIALS_LEDGER, encoding='utf-8') as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                rows.append(json.loads(line))
            except Exception:
                pass                            # a malformed line is skipped, never guessed at
    return rows


def main():
    show_all = '--all' in sys.argv
    rows = load()
    n, bar = Bench.current_bar()

    print('=' * 100)
    print('TRIALS LEDGER   %d entries   Sidak two-sided 5%% bar today: |t| >= %.3f' % (n, bar))
    print('=' * 100)
    if len(rows) != n:
        print('NOTE: %d parseable of %d lines -- the count that sets the bar uses LINES, so a'
              % (len(rows), n))
        print('      malformed entry still costs a trial. That is deliberate: a look you cannot read')
        print('      back is still a look you took.')

    kinds = Counter(r.get('kind', 'formal') for r in rows)
    print('\nby kind: %s' % dict(kinds))

    by_day = defaultdict(int)
    for r in rows:
        by_day[str(r.get('utc', ''))[:10]] += 1
    print('\nlooks per day (the shape of how hard we have been searching):')
    for d, c in sorted(by_day.items()):
        if d:
            print('   %s  %-4d %s' % (d, c, '#' * min(60, c)))

    # ---- how the bar has moved, and what that means for old approvals --------------------------
    print('\n' + '=' * 100)
    print('THE BAR OVER TIME -- an approval is only as good as the bar it cleared')
    print('=' * 100)
    running = 0
    marks = []
    for d in sorted(by_day):
        if not d:
            continue
        running += by_day[d]
        marks.append((d, running, Bench.deflated_threshold(running)))
    for d, cum, b in marks:
        print('   after %s : %4d trials -> bar %.3f' % (d, cum, b))
    print('\n   funding_momentum_neutral was approved at |t|>2.98 and measures t=3.15 on the')
    print('   corrected bench. It would NOT clear %.3f today. That does not retroactively' % bar)
    print('   invalidate it -- it is what multiple-testing accounting means -- but it is the')
    print('   honest status of the one live edge, and it should be said out loud.')

    # ---- duplicates: reported, deliberately NOT deleted ----------------------------------------
    print('\n' + '=' * 100)
    print('DUPLICATE ENTRIES -- the same experiment logged more than once')
    print('=' * 100)

    def sig_of(r):
        return (round(r.get('mean_bps') or 0, 6), round(r.get('t_stat') or 0, 6),
                r.get('n_trades'), r.get('n_rebalances'))

    formal = [r for r in rows if r.get('kind', 'formal') == 'formal']
    groups = defaultdict(list)
    for r in formal:
        groups[sig_of(r)].append(r)
    dups = {k: v for k, v in groups.items() if len(v) > 1}
    extra = sum(len(v) - 1 for v in dups.values())
    print('   %d formal entries, %d distinct experiments, %d duplicate lines'
          % (len(formal), len(groups), extra))
    for k, v in sorted(dups.items(), key=lambda kv: -len(kv[1]))[:5]:
        print('     x%d  mean %+8.1f  t %+6.2f  ->  %s'
              % (len(v), k[0], k[1], ' | '.join(sorted({r['name'] for r in v}))[:80]))
    if extra:
        honest = Bench.deflated_threshold(n - extra)
        print('\n   Deduplicated the bar would be %.3f instead of %.3f. Reported and NOT corrected by'
              % (honest, bar))
        print('   deleting lines: the error is %.3f and runs in the SAFE direction (too strict), and'
              % (bar - honest))
        print('   a ledger whose history gets edited to make a threshold friendlier stops being')
        print('   evidence. Fix it at the source -- log each experiment once -- not retroactively.')

    # ---- the section that actually matters ----------------------------------------------------
    print('\n' + '=' * 100)
    print('CLEARED THE BAR AND WAS REJECTED ANYWAY -- what a t-stat cannot see')
    print('=' * 100)
    # POSITIVE mean only. A large negative t on a losing configuration also "clears the bar" in
    # absolute value, and there are 100+ of those -- they are the sweep working, not a lesson. With a
    # stop in the way, inverting a losing signal does NOT hand you the winning one, so a negative
    # result is a dead end rather than a mirror-image edge. The instructive rows are the ones that
    # looked like money and were rejected for a reason the t-stat cannot express.
    numeric = [r for r in rows if isinstance(r.get('t_stat'), (int, float))]
    cleared_neg = [r for r in numeric
                   if abs(r['t_stat']) >= bar and (r.get('mean_bps') or 0) < 0]
    survivors = [r for r in numeric
                 if r['t_stat'] >= bar and (r.get('mean_bps') or 0) > 0]
    print('   (%d further entries clear the bar on a NEGATIVE mean -- losing configurations, not'
          % len(cleared_neg))
    print('    candidates. A stop makes signal inversion non-symmetric, so those are dead ends.)\n')
    if not survivors:
        print('   none')
    for r in sorted(survivors, key=lambda x: -abs(x['t_stat'])):
        name = r.get('name', '?')
        t = r['t_stat']
        m = r.get('mean_bps')
        note = r.get('note') or r.get('verdict') or ''
        if not note and r.get('kind', 'formal') == 'formal':
            # A formal entry carries no verdict field; its own numbers say why it was not adopted.
            lq, tq = r.get('losing_quarters'), r.get('total_quarters')
            bits = []
            if m is not None and m < 0:
                bits.append('mean is NEGATIVE (%.1f bps) -- a large |t| on a losing edge' % m)
            if lq is not None and tq:
                bits.append('%s/%s losing quarters' % (lq, tq))
            note = '; '.join(bits) or '(formal run; see ledger entry)'
        stop = (r.get('params') or {}).get('stop_bps')
        tag = ''
        if stop == 0 or stop == 0.0:
            # Worth flagging every time it appears. A no-stop run has an unbounded left tail and is
            # not a configuration this account can run -- the live edge carries a 1600 bps
            # catastrophe stop. These score HIGHER than the deployed config (t 4.27 vs 3.15) for the
            # obvious reason that a stop cuts winners as well as losers. That is the price of tail
            # protection, not an unnoticed better setting.
            tag = '   [stop=0 -- NOT DEPLOYABLE, no tail protection]'
        print('   %-46s t %+7.2f  mean %+8.1f%s' % (name[:46], t, m if m is not None else 0.0, tag))
        print('      -> %s' % note[:150])

    if not show_all:
        print('\n(%d entries total; --all to dump every name)' % len(rows))
        return
    print('\n' + '=' * 100)
    print('EVERY ENTRY')
    print('=' * 100)
    for r in rows:
        print('   %-10s %-58s t %+7.2f' % (r.get('kind', 'formal'), str(r.get('name'))[:58],
                                           r.get('t_stat') or 0.0))


if __name__ == '__main__':
    main()
