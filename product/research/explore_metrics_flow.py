"""Order-flow and positioning exploration on storage/binance_oi_cache. Logs no trials.

WHY NOT THE aggTrades DOWNLOAD. I built download_microstructure.py to compute aggressive-buy share
from tick data. Measured cost of finishing it: 3.7 MB/day/symbol compressed, so 400 days x 25 symbols
is ~37 GB downloaded and ~296 GB parsed, to produce 99 MB of minute bars -- a 374:1 ratio -- for ONE
feature over 25 symbols and 45 days.

Binance already publishes the same thing, aggregated, in the daily `metrics` archive that this repo
was already downloading into binance_oi_cache:

    timestamp_ms(SECONDS), symbol, sumOpenInterest, sumOpenInterestValue,
    count_toptrader_long_short_ratio, topTraderLongShortRatio_account,
    globalLongShortRatio_account, takerBuySellVolRatio

takerBuySellVolRatio IS the aggressive buy/sell balance. Alongside it sit three features the tick
download would never have produced: how the top traders are positioned, how the crowd is positioned,
and open interest. At 5-minute granularity, 100 usable symbols, ~948 days.

So the expensive path was the wrong path, and the right data was already on disk. The tick download
is stopped.

WHAT THIS MAKES POSSIBLE that 45 days of aggTrades did not: quarter-by-quarter decomposition. That is
the check that killed thr=4 this morning (70% of its result from one quarter) and momentum's second
incarnation before that. A candidate that cannot face it is not worth a trial.

NOTE: the timestamp column is in SECONDS, not milliseconds. Reading it as ms puts every row in 1970.

Run:  python explore_metrics_flow.py
"""
from __future__ import annotations

import bisect
import glob
import os
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import APEX, Bench, Capacity, Data, H8, MetricsData   # noqa: E402

METRICS = os.path.join(APEX, 'storage', 'binance_oi_cache')
HOLD = 6
STOP = 1600.0

COLUMNS = {
    'oi_value': 3,
    'toptrader_ratio': 5,
    'crowd_ratio': 6,
    'taker_buy_sell': 7,
}


def quarter(ms):
    d = datetime.fromtimestamp(ms / 1000, timezone.utc)
    return '%dQ%d' % (d.year, (d.month - 1) // 3 + 1)


def explore(feature, metrics, data, bench, universe):
    pairs = []
    for sym in universe:
        ts, _cols = metrics.series[sym]
        lo, hi = ts[0], ts[-1]
        for t in data.times:
            if t < lo or t + HOLD * H8 > hi:
                continue
            v = metrics.value_at(sym, feature, t)
            if v is None:
                continue
            r = bench._trade(sym, t, 1, HOLD, STOP, True)     # LONG leg
            if r is None:
                continue
            pairs.append((v, r[0], t))
    if len(pairs) < 500:
        return None

    pairs.sort(key=lambda x: x[0])
    n = len(pairs)
    means, ranges = [], []
    for q in range(5):
        chunk = pairs[q * n // 5:(q + 1) * n // 5]
        means.append(statistics.mean(x[1] for x in chunk))
        ranges.append((chunk[0][0], chunk[-1][0]))
    spread = means[-1] - means[0]
    monotonic = all(means[i] <= means[i + 1] for i in range(4)) or \
                all(means[i] >= means[i + 1] for i in range(4))

    # Quarter decomposition of the TOP-MINUS-BOTTOM spread: the check 45 days could not support.
    byq = defaultdict(lambda: [[], []])
    lo_cut = pairs[n // 5 - 1][0]
    hi_cut = pairs[4 * n // 5][0]
    for v, ret, t in pairs:
        if v <= lo_cut:
            byq[quarter(t)][0].append(ret)
        elif v >= hi_cut:
            byq[quarter(t)][1].append(ret)
    qspreads = {}
    for q, (loR, hiR) in sorted(byq.items()):
        if len(loR) > 20 and len(hiR) > 20:
            qspreads[q] = statistics.mean(hiR) - statistics.mean(loR)

    return dict(n=n, means=means, ranges=ranges, spread=spread, monotonic=monotonic,
                qspreads=qspreads)


def main():
    metrics = MetricsData()
    print('metrics: %d of %d files loaded, %d dropped'
          % (len(metrics.series), metrics.files_seen, len(metrics.dropped)))
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    universe = [s for s in metrics.series if s in data.funding and cap.tier(s) == 'DEEP']
    print('of those in the DEEP tradeable tier: %d\n' % len(universe))
    if len(universe) < 10:
        raise SystemExit('too few overlapping symbols')

    for feature in ('toptrader_ratio', 'crowd_ratio', 'taker_buy_sell', 'oi_value'):
        r = explore(feature, metrics, data, bench, universe)
        if r is None:
            print('%-18s insufficient observations' % feature)
            continue
        print('%s  (n=%d)' % (feature.upper(), r['n']))
        for i, (m, (a, b)) in enumerate(zip(r['means'], r['ranges']), 1):
            print('   Q%d  %12.4f - %-12.4f  %+9.1f bps' % (i, a, b, m))
        print('   top-minus-bottom %+.1f bps   monotonic %s' % (r['spread'], r['monotonic']))
        if r['qspreads']:
            qs = r['qspreads']
            same = sum(1 for v in qs.values() if (v > 0) == (r['spread'] > 0))
            tot = sum(abs(v) for v in qs.values())
            top = max(qs.items(), key=lambda kv: abs(kv[1]))
            print('   quarters: %d/%d agree in sign | largest %s contributes %.0f%% of |total|'
                  % (same, len(qs), top[0], abs(top[1]) / tot * 100 if tot else 0))
            print('   ' + '  '.join('%s %+.0f' % (k, v) for k, v in sorted(qs.items())))
        print()


if __name__ == '__main__':
    main()
