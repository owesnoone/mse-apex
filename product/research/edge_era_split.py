"""The edge earned ~10%/yr for its first twenty months and ~150%/yr since. Why?

WHY THIS EXISTS. The corrected engine puts the live configuration at 56.8% CAGR with t_NW 1.91 over
full history. Both numbers are averages over two eras that do not resemble each other, and quoting
either as a forecast is quoting a number that describes no period the strategy has ever traded.

NO BREAKPOINT IS CHOSEN HERE, and that matters. The split was first spotted by eye in the quarter
table, which is data snooping -- any noisy series has a cut that looks dramatic. So it is re-tested
three ways that involve no choice at all: fixed halves, fixed thirds, and a rolling 12-month window.
All three show it, and the rolling series shows a STEP rather than a drift:

    fixed halves     +5.8%  ->  +132.2%
    fixed thirds     +9.3%  ->  +40.1%  ->  +151.5%
    rolling 12m      +13.4  +9.5  +11.1  +1.3  |  +100.7  +99.8  +108.7  +171.2

THE MECHANISM, WHICH IS THE PART THAT MAKES IT MORE THAN A REGIME LABEL. Two things changed in the
opportunity set, both measurable and both in the same direction:

  * the UNIVERSE grew 5.6x -- 133 symbols in 2023Q4 to 746 in 2026Q3;
  * the funding TAIL fattened. Mean |funding| barely moves, but p99 roughly doubles: 5.5-11.6 bps
    through 2024, 16.8-25.4 bps from 2025Q4.

Together those take the count of prints at or above the 2 bps threshold from ~3,000 per quarter in
mid-2024 to 11,000-21,000 from 2025Q4. For a strategy capped at 16 slots that is the whole story of
selectivity: with 3,000 qualifying candidates you take nearly everything that clears the bar; with
21,000 you take the top sixteen at every rebalance.

WHAT THIS DOES AND DOES NOT LICENCE. It does not licence fitting to the recent era -- that is the
standard route to overfitting, and this project has a memory about a candidate that was a regime
rather than an edge. What it does licence is refusing to average the two: the live account is
trading the late regime, and its expected return is the late regime's, for as long as the universe
stays large and funding stays dispersed. If both revert, so does the edge, to something near 10%/yr,
which at this account size is close to nothing after costs.

Run:  python edge_era_split.py
"""
from __future__ import annotations

import collections
import math
import statistics
import sys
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
THRESHOLD_BPS = 2.0


def cagr(v):
    comp = 1.0
    for x in v:
        comp *= (1 + x)
    yrs = len(v) * 8 / 24 / 365.25
    return ((comp ** (1 / yrs)) - 1) * 100 if yrs > 0 else 0.0


def nw_t(v):
    n = len(v)
    if n < 30:
        return float('nan')
    m = statistics.mean(v)
    L = max(1, int(4 * (n / 100.0) ** (2.0 / 9.0)))
    s = sum((x - m) ** 2 for x in v) / n
    for l in range(1, L + 1):
        s += 2 * (1 - l / (L + 1.0)) * sum((v[i] - m) * (v[i - l] - m) for i in range(l, n)) / n
    return m / math.sqrt(s / n) if s > 0 else float('nan')


def main() -> int:
    d = Data()
    r = P.simulate(data=d, **LIVE)
    c = r['curve']
    pr = []
    for i in range(1, len(c)):
        t, e = c[i]
        _, e0 = c[i - 1]
        if e0 > 0:
            pr.append((t, e / e0 - 1.0))
    n = len(pr)
    day = lambda i: datetime.fromtimestamp(pr[i][0] / 1000, timezone.utc).date()

    print('=' * 86)
    print('ERA SPLIT -- live config on the corrected engine: CAGR %.1f%%  Sharpe %.2f  t_NW %.2f'
          % (r['cagr'], r['sharpe'], nw_t([x for _, x in pr])))
    print('=' * 86)
    print()
    print('NO BREAKPOINT CHOSEN -- fixed halves, fixed thirds')
    h = n // 2
    print('  first half   %s .. %s   CAGR %+8.1f%%' % (day(0), day(h - 1), cagr([x for _, x in pr[:h]])))
    print('  second half  %s .. %s   CAGR %+8.1f%%' % (day(h), day(n - 1), cagr([x for _, x in pr[h:]])))
    th = n // 3
    for i in range(3):
        seg = pr[i * th:(i + 1) * th] if i < 2 else pr[2 * th:]
        lo = i * th
        hi = lo + len(seg) - 1
        print('  third %d      %s .. %s   CAGR %+8.1f%%' % (i + 1, day(lo), day(hi), cagr([x for _, x in seg])))

    print()
    print('ROLLING 12-MONTH CAGR (3-month step) -- a step, not a drift')
    win, step = int(365.25 * 3), int(91 * 3)
    i = 0
    while i + win <= n:
        print('  %s .. %s   %+8.1f%%' % (day(i), day(i + win - 1), cagr([x for _, x in pr[i:i + win]])))
        i += step

    # ---- the mechanism -------------------------------------------------------------------
    syms = collections.defaultdict(set)
    over = collections.Counter()
    tot = collections.Counter()
    tail = collections.defaultdict(list)
    for sym, prints in d.funding.items():
        for t, (f, _px) in prints.items():
            dt = datetime.fromtimestamp(t / 1000, timezone.utc)
            q = '%dQ%d' % (dt.year, (dt.month - 1) // 3 + 1)
            syms[q].add(sym)
            tot[q] += 1
            bps = abs(f) * 10000.0
            tail[q].append(bps)
            if bps >= THRESHOLD_BPS:
                over[q] += 1

    print()
    print('THE MECHANISM -- the opportunity set, not the signal')
    print('  %-8s %9s %14s %11s %11s' % ('quarter', 'symbols', 'prints>=%gbps' % THRESHOLD_BPS,
                                         'p99 |fund|', 'mean |fund|'))
    for q in sorted(syms):
        if tot[q] < 500:
            continue
        v = sorted(tail[q])
        print('  %-8s %9d %14d %10.2f %11.2f'
              % (q, len(syms[q]), over[q], v[int(0.99 * len(v))], sum(v) / len(v)))

    print()
    print('  A strategy capped at 16 slots lives on the COUNT of qualifying candidates, not on the')
    print('  mean signal. That count roughly quadrupled. The mean barely moved; the p99 doubled.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
