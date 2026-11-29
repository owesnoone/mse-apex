"""Does any live parameter change once the exchange floor is real?

WHY THIS EXISTS. `portfolio_sim` was corrected on 2026-08-20: its min-notional guard tested `per_pos`,
the size BEFORE side-balancing, conviction weighting, the gross scale and the capacity ceiling, so
2,107 of 6,921 entries at the live configuration were sized BELOW the $5 exchange floor while
`blocked_min_notional` reported 0.

The floor is now applied to the size actually placed, and applied the way the LIVE path applies it --
by CLAMPING UP, not by refusing. An earlier version of this file said "the live path refuses those
outright (ExecutionIntent.cs:45)". That line exists, but the EdgeLibrary entry path never reaches it:
it raises the target to `lot.MinNotional` first and rounds to the lot step. The account proves it --
the smallest live position is ONGUSDT at $5.0046, 62 units at 0.08072. Everything published from the
refusal model (a fully-directional book 43.8% of the time, slots "arithmetically unavailable") is
withdrawn; see measured-surface.md.

The correction is still not neutral, so the re-run is still needed. Neutrality scales the HEAVY side
down, so the clamped entries ARE the heavy side, and raising them back to the floor leaves the book
more tilted the heavy way than the declared limit intends: 20% of gross declared, 34.6% modelled at
the live setting. A confirmation obtained on the old engine is not evidence about the new one,
whichever way it lands.

So: re-run the axes this project has already CONFIRMED, on the corrected engine, and report only
whether the live value still wins its own axis. This asks nothing new.

NO TRIALS ARE LOGGED, AND THAT IS A CLAIM WORTH DEFENDING. The ledger's bar exists to price
multiplicity -- how many distinct hypotheses were given a chance to look good. These are the same
hypotheses, already in the ledger, re-measured on a corrected instrument; re-testing one does not add
a fresh opportunity to get lucky, and logging them would raise the bar for every genuinely new
candidate as a penalty for fixing a bug. (See `trials_ledger_is_the_bar`,
`empirical_null_is_the_real_bar`.)

Run:  python resweep_after_floor_fix.py
"""
from __future__ import annotations

import math
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, 'C:/APEX/product/research')

from bench import Bench, Data
import portfolio_sim as P

# THE LIVE CONFIGURATION IS READ, NOT RESTATED. `Bench.live_params()` opens the same
# edge_library.json the deployed system loads, so a config change propagates here by itself.
# This replaced a hand-copied literal that had to be maintained in nine files: shipping slots 24 on
# 2026-08-21 made eight of them lie, correcting all eight took a commit, and reverting to 16 the next
# day made six lie again in the opposite direction plus two that had been switched to simulate 24 as
# "live". Figures quoted in this file's own docstring were computed under whatever configuration was
# live when they were written and are statements about that configuration, not about today's.
LIVE = Bench.live_params()

# Each axis: the parameter, the live value, and the alternatives already measured against it.
AXES = [
    ('thr',            2.0,    [1.0, 2.0, 3.0, 4.0]),
    ('hold',           6,      [3, 6, 9, 12]),
    ('stop',           1600.0, [800.0, 1200.0, 1600.0, 2400.0]),
    ('risk_pct',       6.0,    [4.0, 6.0, 8.0]),
    ('net_limit_pct',  20.0,   [10.0, 20.0, 30.0, 50.0]),
    ('max_concurrent', 16,     [16, 20, 24, 28]),
]


def acct_t(r):
    v = r['rets']
    if len(v) < 30:
        return float('nan')
    sd = statistics.pstdev(v)
    return statistics.mean(v) / (sd / math.sqrt(len(v))) if sd > 0 else float('nan')


def negative_quarters(r):
    q = defaultdict(lambda: 1.0)
    c = r['curve']
    for i in range(1, len(c)):
        t, e = c[i]
        _, e0 = c[i - 1]
        if e0 <= 0:
            continue
        dt = datetime.fromtimestamp(t / 1000, timezone.utc)
        q['%dQ%d' % (dt.year, (dt.month - 1) // 3 + 1)] *= (e / e0)
    vals = [(v - 1) for v in q.values()]
    return sum(1 for x in vals if x < 0), len(vals)


def main() -> int:
    d = Data()
    print('=' * 100)
    print('RE-SWEEP ON THE CORRECTED ENGINE -- exchange floor enforced on the size actually placed')
    print('=' * 100)
    overturned = []
    for name, live_value, values in AXES:
        print()
        print('--- %s (live = %s)' % (name, live_value))
        print('    %-10s %9s %8s %8s %8s %8s %10s' %
              (name, 'CAGR', 'Sharpe', 'maxDD', 'acct t', 'negQ', 'clamped'))
        rows = []
        for v in values:
            r = P.simulate(data=d, **dict(LIVE, **{name: v}))
            if r is None:
                print('    %-10s  (too few periods)' % v)
                continue
            neg, tot = negative_quarters(r)
            t = acct_t(r)
            rows.append((v, r['sharpe'], r['cagr'], t, neg))
            print('    %-10s %8.1f%% %8.2f %7.1f%% %8.2f %5d/%-2d %10d'
                  % (v, r['cagr'], r['sharpe'], r['max_dd'], t, neg, tot,
                     r['clamped_to_floor']), flush=True)
        if not rows:
            continue
        best = max(rows, key=lambda x: x[1])
        live_row = next((x for x in rows if x[0] == live_value), None)
        if live_row is None:
            print('    (live value not in the grid -- nothing to compare)')
        elif best[0] != live_value:
            margin = best[1] - live_row[1]
            overturned.append((name, live_value, best[0], margin))
            print('    -> %s=%s beats the live %s on Sharpe by %.2f' % (name, best[0], live_value, margin))
        else:
            print('    -> the live value still wins its own axis')

    print()
    print('=' * 100)
    if overturned:
        print('AXES WHERE THE LIVE VALUE NO LONGER WINS:')
        for name, live_value, better, margin in overturned:
            print('  %-16s live %-8s -> %-8s (+%.2f Sharpe)' % (name, live_value, better, margin))
        print()
        print('  A Sharpe ranking is NOT a decision. Every one of these needs quarter decomposition,')
        print('  a t_NW against the current bar, and -- at this account size -- a check that the')
        print('  minority side of the book stays above the $5 exchange floor, which is what closed')
        print('  the slot question. Ranking is where that work starts, not where it ends.')
    else:
        print('EVERY LIVE PARAMETER STILL WINS ITS OWN AXIS ON THE CORRECTED ENGINE.')
    print()
    print('trials unchanged: %d  (same hypotheses, corrected instrument -- see the module docstring)'
          % Bench.trials_count())
    return 0


if __name__ == '__main__':
    sys.exit(main())
