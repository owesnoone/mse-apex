"""Does the live edge do better if it stops entering at the exact moment everyone else does?

THE ONE STRUCTURAL AXIS NEVER TESTED. Every hypothesis in the 280-entry trials ledger enters at the
8h funding print. Not by choice -- `_trade` exits and enters on funding prints, so the grid was the
engine's, not a decision. That instant is the single most crowded in the cycle: the rate is published
and every funding-based system on the exchange acts on it simultaneously.

It also could not have been tested until today. `_trade_hours` read its entry price from the funding
dict, which is keyed on print timestamps, so any off-grid entry returned None. A sweep run before
that fix reported "too few rebalances" for 285 of 412 hypotheses, which reads exactly like a negative
result and was in fact a test that never ran.

WHAT THIS ASKS, and why it is sharper than screening features at offsets. Not "is there a feature
that works at +4h" but "should the LIVE EDGE, unchanged in every other respect, enter later". That
question is directly actionable: it is one number in edge_library.json, not a new strategy.

The signal is still read at the print, because that is when it is published. Only the ENTRY moves.

TWO THINGS THAT WOULD MAKE A POSITIVE RESULT WRONG, checked below:

  The bench cannot see queue position, spread or depth. Entering into a thinner, less contested book
  should cost LESS than the model says, so a positive result here is if anything conservative -- but
  the reverse is also true: at +6h the book may simply be thinner in both directions, and the model
  charges the same maker fee either way. This measures price path, not execution quality.

  A monotone improvement with offset would be suspicious rather than encouraging: it would suggest
  the edge is really a slow drift the entry timing is sampling, not a reaction to the print. A
  PLATEAU is what a real effect looks like.

Run:  python test_entry_timing.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import portfolio_sim as P                                                # noqa: E402
from bench import Bench, CostModel                                       # noqa: E402
from bench import Data                                                   # noqa: E402

OFFSETS = [0, 1, 2, 3, 4, 6]


def quarter(ms):
    d = datetime.fromtimestamp(ms / 1000, timezone.utc)
    return '%dQ%d' % (d.year, (d.month - 1) // 3 + 1)


def main():
    data = Data()
    CostModel.load_calibration(stop_bps=1600.0, verbose=True)
    n_trials, bar = Bench.current_bar()
    print('deflated bar |t| >= %.3f  (%d trials)\n' % (bar, n_trials))

    print('LIVE EDGE, unchanged, entering N hours after the funding print')
    print('%-10s %9s %8s %8s %10s %14s' %
          ('entry', 'CAGR', 'Sharpe', 'maxDD', 'worst mo', 'months +'))
    rows = []
    for off in OFFSETS:
        r = P.simulate(data=data, risk_pct=6.0, max_concurrent=12, start_equity=283.0,
                       entry_offset_h=off)
        if not r:
            print('%-10s  insufficient data' % ('+%dh' % off))
            continue
        rows.append((off, r))
        print('%-10s %+8.1f%% %8.2f %7.1f%% %+9.1f%% %10d/%-3d'
              % ('+%dh' % off, r['cagr'], r['sharpe'], r['max_dd'], r['worst_month'],
                 r['total_months'] - r['losing_months'], r['total_months']))

    if len(rows) < 3:
        print('\nNot enough points to judge.')
        return

    base = dict(rows)[0]
    best = max(rows, key=lambda x: x[1]['sharpe'])
    print('\nbaseline (+0h): CAGR %+.1f%%  Sharpe %.2f' % (base['cagr'], base['sharpe']))
    print('best offset  (+%dh): CAGR %+.1f%%  Sharpe %.2f'
          % (best[0], best[1]['cagr'], best[1]['sharpe']))

    # ---- shape, not peak -----------------------------------------------------------------------
    # A single winning offset is a peak, and a peak found by sweeping six values is what sweeping six
    # values produces. What distinguishes a real effect is that its NEIGHBOURS are also good.
    print('\n' + '=' * 92)
    print('SHAPE OF THE CURVE -- a peak is a fitted parameter, a plateau is an effect')
    print('=' * 92)
    sharpes = [r['sharpe'] for _, r in rows]
    offs = [o for o, _ in rows]
    print('  ' + '  '.join('+%dh %.2f' % (o, s) for o, s in zip(offs, sharpes)))
    i = offs.index(best[0])
    neighbours = [sharpes[j] for j in (i - 1, i + 1) if 0 <= j < len(sharpes)]
    plateau = neighbours and min(neighbours) >= base['sharpe']
    monotone = all(sharpes[k] <= sharpes[k + 1] for k in range(len(sharpes) - 1))

    print('\n  neighbours of the best offset also beat baseline: %s' % ('YES' if plateau else 'NO'))
    print('  monotone in offset: %s' % ('YES' if monotone else 'no'))
    if monotone:
        print('    A monotone curve is a WARNING, not a win: it says the result grows with how long')
        print('    you wait, which is a drift being sampled rather than a reaction to the print.')

    gain = best[1]['sharpe'] - base['sharpe']
    print('\n' + '=' * 92)
    print('VERDICT')
    print('=' * 92)
    if gain <= 0.05:
        print('  Entry timing does not matter. Best offset improves Sharpe by %+.2f, which is noise.' % gain)
        print('  That is worth knowing: the crowding at the print is NOT costing this edge anything')
        print('  the bench can see, and the live entry time needs no change.')
    elif not plateau:
        print('  Best offset (+%dh) improves Sharpe by %+.2f but its NEIGHBOURS do not.' % (best[0], gain))
        print('  That is the shape of a fitted parameter, not an effect. Rejected.')
    else:
        print('  Entering +%dh after the print improves Sharpe %.2f -> %.2f, and the neighbouring'
              % (best[0], base['sharpe'], best[1]['sharpe']))
        print('  offsets hold up. This is a PLATEAU, which is what a real effect looks like.')
        print('  NOT a deploy yet: the bench models price path, not queue position or spread, so the')
        print('  execution side of this claim is untested. Next step is a formal run and then a')
        print('  live A/B, not a config edit.')

    for off, r in rows:
        Bench.log_screen('entry offset +%dh (live edge)' % off, len(r['rets']), r['cagr'],
                         r['sharpe'], 'MEASURED',
                         'account level: CAGR %+.1f%%, Sharpe %.2f, maxDD %.1f%%'
                         % (r['cagr'], r['sharpe'], r['max_dd']),
                         source='test_entry_timing.py')
    n2, bar2 = Bench.current_bar()
    print('\nlogged %d offsets -> %d trials, bar %.3f' % (len(rows), n2, bar2))


if __name__ == '__main__':
    main()
