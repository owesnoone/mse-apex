"""Is the positioning signal a NEW edge, or the live one wearing a different name?

The live edge takes the side that PAYS funding, which is fading a crowded trade. The positioning
features -- top-trader long/short ratio, crowd long/short ratio, open interest -- also measure
crowding. Three strong-looking candidates appeared at once, which is exactly what you would expect
if all four are one phenomenon observed four ways.

This matters more than significance. A second edge is worth having only if it is UNCORRELATED: that
is what raises portfolio Sharpe, and a higher Sharpe is what permits more size inside the same
drawdown budget. A correlated edge adds turnover, adds cost, adds another thing to monitor, and
permits nothing. It would also be the most flattering possible way to waste a month.

Three measurements, cheapest first:

  1. FEATURE  -- do the raw values move together across symbol-times?
  2. SIGNAL   -- when both fire, how often do they pick the same side?
  3. RETURN   -- do the two strategies' per-rebalance return streams correlate?

Only the third decides anything. The first two explain the third.

Run:  python correlate_signals.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import Bench, Capacity, Data, H8, MetricsData, funding_signal   # noqa: E402

HOLD = 6
STOP = 1600.0
FUNDING_THR = 2.0 / 10000.0      # live config: 2 bps


def pearson(a, b):
    if len(a) < 3:
        return float('nan')
    ma, mb = statistics.mean(a), statistics.mean(b)
    num = sum((x - ma) * (y - mb) for x, y in zip(a, b))
    da = math.sqrt(sum((x - ma) ** 2 for x in a))
    db = math.sqrt(sum((y - mb) ** 2 for y in b))
    return num / (da * db) if da > 0 and db > 0 else float('nan')


def positioning_signal(metrics, feature, hi_cut, lo_cut):
    """Crowded long -> SHORT it. Crowded short -> LONG it."""
    def sig(data, sym, t):
        v = metrics.value_at(sym, feature, t)
        if v is None:
            return 0
        if v >= hi_cut:
            return -1
        if v <= lo_cut:
            return 1
        return 0
    return sig


def basket_series(data, bench, universe, sig):
    """Per-rebalance neutral basket return, the same construction bench.run uses."""
    out = {}
    last_usable = data.times[-1] - HOLD * H8
    for t in data.times:
        if t > last_usable:
            break
        longs, shorts = [], []
        for sym in universe:
            s = sig(data, sym, t)
            if s == 0:
                continue
            r = bench._trade(sym, t, s, HOLD, STOP, True)
            if r is None:
                continue
            (longs if s > 0 else shorts).append(r[0])
        if longs and shorts:
            out[t] = 0.5 * statistics.mean(longs) + 0.5 * statistics.mean(shorts)
    return out


def main():
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    metrics = MetricsData()
    universe = [s for s in metrics.series if s in data.funding and cap.tier(s) == 'DEEP']
    print('DEEP symbols with metrics: %d\n' % len(universe))

    # Cut points: the quintile edges the exploration used.
    vals = []
    for sym in universe:
        ts, _ = metrics.series[sym]
        for t in data.times[::5]:
            v = metrics.value_at(sym, 'toptrader_ratio', t)
            if v is not None:
                vals.append(v)
    vals.sort()
    lo_cut = vals[len(vals) // 5]
    hi_cut = vals[4 * len(vals) // 5]
    print('toptrader_ratio quintile cuts: low <= %.4f, high >= %.4f' % (lo_cut, hi_cut))

    # ---- 1. FEATURE correlation ----------------------------------------------------------
    fa, fb = [], []
    for sym in universe:
        for t in data.times[::5]:
            f = data.funding[sym].get(t)
            v = metrics.value_at(sym, 'toptrader_ratio', t)
            if f and v is not None:
                fa.append(f[0])
                fb.append(v)
    print('\n1. FEATURE   corr(funding rate, toptrader ratio) = %+.3f   n=%d'
          % (pearson(fa, fb), len(fa)))

    # ---- 2. SIGNAL agreement -------------------------------------------------------------
    live = funding_signal(FUNDING_THR * 10000.0, invert=True)
    pos = positioning_signal(metrics, 'toptrader_ratio', hi_cut, lo_cut)
    both = same = 0
    for sym in universe:
        for t in data.times[::5]:
            a, b = live(data, sym, t), pos(data, sym, t)
            if a != 0 and b != 0:
                both += 1
                same += (a == b)
    print('2. SIGNAL    both fire on %d symbol-times; same side %.1f%%'
          % (both, same / both * 100 if both else 0))

    # ---- 3. RETURN correlation -- the one that decides ------------------------------------
    print('\n   building return series (this is the slow part)...')
    sa = basket_series(data, bench, universe, live)
    sb = basket_series(data, bench, universe, pos)
    shared = sorted(set(sa) & set(sb))
    ra = [sa[t] for t in shared]
    rb = [sb[t] for t in shared]
    r = pearson(ra, rb)
    print('\n3. RETURN    corr(live edge, positioning) = %+.3f over %d shared rebalances' % (r, len(shared)))
    print('   live edge   mean %+7.1f bps' % (statistics.mean(ra) if ra else 0))
    print('   positioning mean %+7.1f bps' % (statistics.mean(rb) if rb else 0))

    print('\nVERDICT')
    if abs(r) >= 0.6:
        print('  Correlation %+.2f. These are the same trade. Adding it raises no Sharpe and permits' % r)
        print('  no extra size. Do not build it.')
    elif abs(r) >= 0.3:
        print('  Correlation %+.2f. Partly the same trade. Diversification benefit is real but small;' % r)
        print('  the question becomes whether the extra cost and complexity earn it.')
    else:
        print('  Correlation %+.2f. Genuinely different. THIS is the case where a second edge raises' % r)
        print('  portfolio Sharpe and therefore permits more size inside the same drawdown budget.')
        print('  Worth spending trials on -- formal run through bench.run with the deflated bar next.')


if __name__ == '__main__':
    main()
