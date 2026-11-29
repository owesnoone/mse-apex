"""Audit the cross-venue perp spread with the checks its own engine does not apply.

cross_venue.py is a standalone engine: its own loaders, its own cost constant, no capacity filter,
no trials ledger. Its headline (+18.6 bps, t=12.62) is what a build of Bybit infrastructure would be
justified by, so it gets the three checks that have each independently killed a candidate here:

  1. COST SENSITIVITY. The engine assumes 4 maker fills at 2bps = 8bps round trip. You cannot maker
     both legs on both venues without legging risk -- the moment one leg fills and the other does
     not, the position is naked directional, which is the entire risk this structure exists to
     avoid. Realistic is taker on at least one leg per venue.
  2. CAPACITY TIER. An edge living only in symbols you cannot execute in is not an edge. This is
     what killed the momentum candidate's first incarnation.
  3. QUARTER CONCENTRATION. 79% of a result coming from one quarter is a regime, not an edge. That
     killed the momentum candidate's second incarnation.
"""
from __future__ import annotations

import statistics
from collections import defaultdict
from datetime import datetime, timezone

import cross_venue as CV
from bench import Capacity, Data


def trades_for(bybit, binance, syms, entry_z, exit_z, lookback, max_hold, cost, min_bars=120):
    out, per_q = [], defaultdict(list)
    for sym in syms:
        grid, spread = [], []
        for t in sorted(bybit[sym]):
            b = bybit[sym].get(t)
            a = binance[sym].get(t + 3 * CV.HOUR)
            if a and b and b > 0:
                grid.append(t)
                spread.append((a - b) / b * 10000.0)
        if len(spread) < min_bars:
            continue
        i = lookback
        while i < len(spread) - 1:
            w = spread[i - lookback:i]
            mu = statistics.mean(w)
            sd = statistics.stdev(w) if len(w) > 1 else 0.0
            if sd <= 0:
                i += 1
                continue
            z = (spread[i] - mu) / sd
            if abs(z) < entry_z:
                i += 1
                continue
            short_binance = z > 0
            s0 = spread[i]
            ex = None
            for j in range(i + 1, min(i + 1 + max_hold, len(spread))):
                zj = (spread[j] - mu) / sd
                if (short_binance and zj <= exit_z) or ((not short_binance) and zj >= -exit_z):
                    ex = j
                    break
            if ex is None:
                ex = min(i + max_hold, len(spread) - 1)
            pnl = (s0 - spread[ex]) if short_binance else (spread[ex] - s0)
            out.append(pnl - cost)
            dt = datetime.fromtimestamp(grid[i] / 1000, timezone.utc)
            per_q['%dQ%d' % (dt.year, (dt.month - 1) // 3 + 1)].append(pnl - cost)
            i = ex + 1
    return out, per_q


def stats(v):
    if len(v) < 2:
        return None
    m = statistics.mean(v)
    se = statistics.stdev(v) / (len(v) ** 0.5)
    return m, se, (m / se if se else float('nan')), len(v)


def main():
    bybit, binance = CV.load_bybit(), CV.load_binance()
    common = sorted(set(bybit) & set(binance))
    print('symbols on both venues: %d' % len(common))

    d = Data(load_klines=False)
    cap = Capacity(d)
    tiers = defaultdict(list)
    for s in common:
        tiers[cap.tier(s)].append(s)
    print('by capacity tier: ' + ', '.join('%s=%d' % (k, len(v)) for k, v in sorted(tiers.items())))

    # 1. COST SENSITIVITY -------------------------------------------------------------------
    # 4 fills per round trip (open both legs, close both legs).
    scenarios = [
        ('all maker      (engine default)', 4 * 2.0),
        ('taker one leg  (realistic)', 2 * 2.0 + 2 * 5.0),
        ('all taker      (pessimist)', 4 * 5.0),
        ('all taker + 3bps slip/leg', 4 * 5.0 + 4 * 3.0),
    ]
    print('\n=== 1. COST SENSITIVITY (entry z>2.0, all symbols) ===')
    print('%-34s %8s %9s %9s %8s' % ('cost model', 'costBps', 'mean', 't', 'n'))
    for label, c in scenarios:
        tr, _ = trades_for(bybit, binance, common, 2.0, 0.5, 30, 42, c)
        s = stats(tr)
        if s:
            print('%-34s %8.1f %+9.1f %+9.2f %8d' % (label, c, s[0], s[2], s[3]))

    # 2. CAPACITY TIER ----------------------------------------------------------------------
    print('\n=== 2. CAPACITY TIER (entry z>2.0, realistic cost 14bps) ===')
    print('%-12s %8s %9s %9s' % ('tier', 'n', 'mean', 't'))
    for tier in sorted(tiers):
        if not tiers[tier]:
            continue
        tr, _ = trades_for(bybit, binance, tiers[tier], 2.0, 0.5, 30, 42, 14.0)
        s = stats(tr)
        if s:
            print('%-12s %8d %+9.1f %+9.2f' % (tier, s[3], s[0], s[2]))

    # 3. QUARTER CONCENTRATION --------------------------------------------------------------
    print('\n=== 3. QUARTER CONCENTRATION (entry z>2.0, realistic cost, all symbols) ===')
    tr, per_q = trades_for(bybit, binance, common, 2.0, 0.5, 30, 42, 14.0)
    total = sum(tr)
    rows = []
    for q in sorted(per_q):
        v = per_q[q]
        rows.append((q, len(v), statistics.mean(v), sum(v), (sum(v) / total * 100.0) if total else 0.0))
    for q, n, m, s_, share in rows:
        print('  %-8s n=%-6d mean %+8.1f   share of total %+6.1f%%' % (q, n, m, share))
    if rows:
        top = max(rows, key=lambda r: r[4])
        print('  largest single quarter: %s at %.1f%% of total' % (top[0], top[4]))

    print('\nSignificance bar with %d prior trials: |t| > %.2f'
          % (__import__('bench').Bench.trials_count(), __import__('bench').Bench.deflated_threshold(
              __import__('bench').Bench.trials_count())))


if __name__ == '__main__':
    main()
