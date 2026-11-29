"""What did three extra years of history buy, and what did they say about the incumbent?

WHY
---
Until 2026-08-27 every number this project ever produced was measured on a window starting 2023-10 --
not because the data begins there, but because that is when somebody first ran a download. The caches
were extended backward to each symbol's listing month from data.binance.vision (see
`ops/backfill_history.py`). This script measures what changed.

TWO QUESTIONS, AND THEY ARE NOT THE SAME ONE
--------------------------------------------
1. **Did the incumbent survive on data it has never seen?** 2022 is a bear market, and no
   configuration in the trials ledger has ever been evaluated through one. A strategy that earns in
   a rising market and loses in a falling one is a beta position with extra steps, and twelve
   quarters of 2023-2026 cannot tell the difference.

2. **Did the sample get big enough to matter statistically?** t grows as sqrt(T), so more quarters
   raise every t-stat mechanically -- that is arithmetic, not evidence. What is NOT mechanical is
   whether the extra quarters AGREE. If the older window is flat or negative, a longer sample lowers
   the mean while raising n, and the t can move either way.

THE TRAP THIS SCRIPT IS BUILT AROUND
------------------------------------
The extended universe is not the same universe. In 2020 Binance listed a few dozen perpetuals; today
it lists 700+. `funding_momentum_neutral` is a CROSS-SECTIONAL bet -- it ranks the universe and takes
the tails -- so on 40 symbols it is a different strategy than on 700, in the same way that
`edge_is_two_eras` already measured for the 133 -> 746 expansion.

So the comparison prints the symbol count per quarter alongside the return. A quarter traded on 30
names is reported, never silently averaged into a headline. A reader who takes the blended CAGR off
this page without looking at that column has learned nothing.

Run:  python product/research/history_extension_report.py
"""
from __future__ import annotations

import os
import statistics
import sys
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from bench import Bench, CostModel, Data
from portfolio_sim import simulate

# The live configuration, so this measures the thing the account is actually running.
LIVE = dict(thr=2.0, hold=6, stop=1600.0, max_concurrent=16, risk_pct=6.0,
            net_limit_pct=20.0, tier=None)

# The first quarter the caches held before the backfill. Everything before it is new evidence.
OLD_START = '2023Q4'


def nw_t(rets):
    if len(rets) < 30:
        return float('nan')
    se = Bench.newey_west_se(rets, 6)
    return statistics.mean(rets) / se if se > 0 else float('nan')


def stop_rate(r):
    """Share of the trades the model actually TOOK that ended on the stop.

    Over the whole candidate pool this is a different number, and the difference is not small: the
    same data and the same day produced +58.73 bps over the pool and -4.78 over the taken book. The
    burn-in compares against the account, and the account only holds what it entered.
    """
    tk = [t for t in (r.get('taken') or []) if t.get('reason')]
    if not tk:
        return float('nan'), 0
    return sum(1 for t in tk if t['reason'] == 'stop') / len(tk), len(tk)


def line(label, r):
    if not r:
        print('  %-22s (no result)' % label)
        return
    qs = r.get('quarters') or {}
    tot = sum(abs(v) for v in qs.values()) or 1.0
    top = max((abs(v) for v in qs.values()), default=0.0) / tot * 100.0
    neg = sum(1 for v in qs.values() if v < 0)
    sr, ntk = stop_rate(r)
    print('  %-22s CAGR %7.1f%%  Sharpe %5.2f  maxDD %5.1f%%  t_NW %5.2f  negQ %2d/%-2d  topQ %4.1f%%'
          % (label, r['cagr'], r['sharpe'], r['max_dd'], nw_t(r.get('rets') or []),
             neg, len(qs), top))
    print('  %-22s stop rate %5.1f%% over %d trades TAKEN at this configuration'
          % ('', sr * 100, ntk))


def universe_by_quarter(data):
    """How many symbols have a usable funding print in each quarter.

    The cross-sectional width IS the strategy on a ranked long/short book, so it belongs next to
    every return this script prints rather than in a separate note nobody reads.
    """
    import datetime as dt
    per = defaultdict(set)
    for sym, prints in data.funding.items():
        for t in prints:
            d = dt.datetime.fromtimestamp(t / 1000, dt.timezone.utc)
            per['%dQ%d' % (d.year, (d.month - 1) // 3 + 1)].add(sym)
    return {q: len(s) for q, s in sorted(per.items())}


def main():
    CostModel.load_calibration(stop_bps=LIVE['stop'], verbose=True)
    data = Data()
    print('=' * 104)
    print('HISTORY EXTENSION -- the incumbent on the window it was measured on, and on the one it was not')
    print('=' * 104)

    width = universe_by_quarter(data)
    print('\nUNIVERSE WIDTH BY QUARTER (symbols with a usable funding print)')
    row = []
    for q, n in width.items():
        row.append('%s:%d' % (q, n))
    for i in range(0, len(row), 8):
        print('  ' + '  '.join(row[i:i + 8]))

    print('\nACCOUNT-LEVEL, live configuration (thr 2 / hold 6 / stop 1600 / 16 slots / neutral 20%)')
    full = simulate(data=data, **LIVE)
    old = simulate(data=data, since_q=OLD_START, **LIVE)
    line('full history', full)
    line('from %s (as before)' % OLD_START, old)
    print('\n  THE FULL-HISTORY ROW IS NOT A MEASUREMENT OF THE EDGE AND MUST NOT BE QUOTED AS ONE.')
    print('  One compounding path over seven years on a $290 account bankrupts itself in 2021, and a')
    print('  bankrupt account cannot measure anything after that: at $80.98 a 5.31%% position is $4.30,')
    print('  below the $5 exchange floor, so entries are blocked and every later quarter prints')
    print('  exactly +0.0%%. That is a dead simulator, not a dead edge. Read the era table instead.')

    # ERA BY ERA, EACH ON ITS OWN CAPITAL. Two start sizes on purpose: $290 is the real account and
    # carries the exchange's $5 floor, which at this equity distorts sizing and neutrality both
    # (see the memory note exchange_floor_breaks_neutrality). $100k is floor-free, so the pair
    # separates "the strategy loses here" from "this account is too small to express it here".
    print('\nERA BY ERA -- each year priced on FRESH capital, so no year inherits another\'s balance')
    print('  %-6s %7s | %28s | %28s' % ('year', 'symbols', 'account $290 (the real one)',
                                        'account $100k (floor-free)'))
    years = sorted({int(q[:4]) for q in width})
    for y in years:
        w = max((width.get('%dQ%d' % (y, i), 0) for i in range(1, 5)), default=0)
        cells = []
        for eq in (290.0, 100000.0):
            r = simulate(data=data, since_q='%dQ1' % y, until_q='%dQ1' % (y + 1),
                         start_equity=eq, **LIVE)
            if not r or not r.get('taken'):
                cells.append('%28s' % 'no trades')
                continue
            ret = (r['final'] / r['start'] - 1.0) * 100.0
            sr, ntk = stop_rate(r)
            cells.append('%+8.1f%%  dd %5.1f%%  n=%5d' % (ret, r['max_dd'], ntk))
        print('  %-6d %7d | %28s | %28s' % (y, w, cells[0], cells[1]))
    print('\n  A year traded on 24-90 names is not the strategy this account runs on 747. This edge')
    print('  ranks a cross-section and takes the tails; at 24 symbols a quintile is four names a side.')
    print('  Treat the early years as a REGIME test that the construction barely exists in, not as')
    print('  extra sample -- and note which column moves when the floor is removed.')

    # ---- THE DISCRIMINATOR -----------------------------------------------------------------------
    # The era table has two readings and they demand opposite actions:
    #
    #   A. the edge NEEDS BREADTH. It ranks a cross-section and takes the tails, so on 96 names a
    #      quintile is 19 a side and on 747 it is 149. The losing years would then be the
    #      CONSTRUCTION failing for want of names, not the signal failing.
    #   B. the edge is a REGIME ARTEFACT of 2024-2026, and 2020-2023 is its real out-of-sample,
    #      which it fails outright.
    #
    # Nothing in the era table separates them, because era and breadth move together there -- which
    # is exactly the confound that has to be broken rather than argued about. So: hold the universe
    # fixed at the names that existed in 2021 and re-run the WINNING years on them. If the edge still
    # earns on 96 names in 2025, breadth was never the issue and reading B stands. If it collapses,
    # reading A stands and the early losses say nothing about the signal.
    print('\nBREADTH OR REGIME? -- the winning years re-run on the NARROW 2021 universe')
    early = sorted({sym for sym, prints in data.funding.items()
                    if any(t < 1640995200000 for t in prints)})   # any print before 2022-01-01
    print('  universe held fixed at %d symbols that already existed in 2021' % len(early))
    print('  %-6s | %26s | %26s' % ('year', 'full universe of that year', 'the 2021 names only'))
    for y in (2024, 2025, 2026):
        cells = []
        for uni in (None, early):
            r = simulate(data=data, since_q='%dQ1' % y, until_q='%dQ1' % (y + 1),
                         start_equity=100000.0, universe_override=uni, **LIVE)
            if not r or not r.get('taken'):
                cells.append('%26s' % 'no trades')
                continue
            cells.append('%+8.1f%%  dd %5.1f%%  n=%5d'
                         % ((r['final'] / r['start'] - 1.0) * 100.0, r['max_dd'], len(r['taken'])))
        print('  %-6d | %26s | %26s' % (y, cells[0], cells[1]))

    # The burn-in's only failing check, asked of the model at the configuration the account runs.
    print('\nSTOP RATE -- the burn-in check currently reading FAIL_HIGH')
    print('  frozen criteria predict     14.78%%  (derived 2026-08-07 at 12 slots, tier DEEP)')
    print('  the account has delivered   20.24%%  (n=168)')
    for label, r in (('model, full history', full), ('model, from %s' % OLD_START, old)):
        sr, ntk = stop_rate(r) if r else (float('nan'), 0)
        print('  %-27s %5.1f%%  (16 slots, no liquidity floor, honest stop slippage, n=%d)'
              % (label, sr * 100, ntk))
    print('  The frozen bands are NOT re-derived -- pre-registration is the whole point of a burn-in,')
    print('  and refitting them to the sample they judge would destroy it. This line exists so that a')
    print('  DIVERGENCE can be attributed: if the model at the live configuration predicts what the')
    print('  account delivers, the failure is the frozen config, not the account.')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
