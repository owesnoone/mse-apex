"""Vary the HOLDING PERIOD -- the one axis never tested -- and correlate what survives.

THE ARGUMENT. All 206 trials in the ledger hold for 32, 48 or 64 hours. Not by choice: the engine
exited on a funding print, so 8h was the floor. Today the positioning candidate died with returns
correlating 0.62 against the live edge while its raw features correlated 0.10 and its signals
disagreed 73% of the time. The lesson generalises: a long/short basket over the same universe, at
the same times, for the same duration, through the same stop carries the SAME EXPOSURE whatever it
picks inside. Another signal on that construction is close to guaranteed to be a duplicate.

So this varies exposure rather than cleverness. Horizon is the only axis that changes it, has never
been moved, costs nothing and needs no new data.

Order of checks, which is the opposite of the intuitive one and earned itself three times today:

    1. quintile monotonicity + quarter decomposition   -- minutes, no trials
    2. RETURN correlation with the live edge           -- minutes, kills duplicates
    3. formal run with the deflated bar                -- expensive, spends trials

Short horizons should mostly die on cost: 15 bps round trip has to be earned back in an hour rather
than over two days. That is the honest arithmetic, and anything surviving it is interesting for that
reason alone.

Run:  python explore_horizons.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import (Bench, Capacity, CostModel, Data, H8, HOUR,     # noqa: E402
                   MetricsData, funding_signal)

HORIZONS = [1, 4, 8, 24, 48]
STOP = 1600.0
LIVE_THR = 2.0
MIN_EDGE = CostModel.round_trip('hold') * 1.5


def quarter(ms):
    d = datetime.fromtimestamp(ms / 1000, timezone.utc)
    return '%dQ%d' % (d.year, (d.month - 1) // 3 + 1)


def pearson(a, b):
    if len(a) < 3:
        return float('nan')
    ma, mb = statistics.mean(a), statistics.mean(b)
    num = sum((x - ma) * (y - mb) for x, y in zip(a, b))
    da = math.sqrt(sum((x - ma) ** 2 for x in a))
    db = math.sqrt(sum((y - mb) ** 2 for y in b))
    return num / (da * db) if da > 0 and db > 0 else float('nan')


def basket_series(data, bench, universe, sig, hours):
    """Per-rebalance neutral basket return at a given holding period."""
    out = {}
    last = data.times[-1] - hours * HOUR
    for t in data.times:
        if t > last:
            break
        longs, shorts = [], []
        for sym in universe:
            s = sig(data, sym, t)
            if s == 0:
                continue
            r = bench._trade_hours(sym, t, s, hours, STOP)
            if r is None:
                continue
            (longs if s > 0 else shorts).append(r[0])
        if longs and shorts:
            out[t] = 0.5 * statistics.mean(longs) + 0.5 * statistics.mean(shorts)
    return out


def summarise(name, series):
    v = list(series.values())
    if len(v) < 50:
        return None
    m = statistics.mean(v)
    se = statistics.stdev(v) / math.sqrt(len(v))
    byq = defaultdict(list)
    for t, x in series.items():
        byq[quarter(t)].append(x)
    qmeans = {q: statistics.mean(xs) for q, xs in byq.items() if len(xs) > 10}
    tot = sum(abs(x) for x in qmeans.values()) or 1.0
    top = max(qmeans.items(), key=lambda kv: abs(kv[1]))
    agree = sum(1 for x in qmeans.values() if (x > 0) == (m > 0))
    return dict(name=name, n=len(v), mean=m, t=m / se if se else float('nan'),
                quarters=len(qmeans), agree=agree,
                top_share=abs(top[1]) / tot * 100, top_q=top[0])


def main():
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    metrics = MetricsData()
    universe = [s for s in data.funding if cap.tier(s) == 'DEEP']
    print('DEEP universe: %d symbols   min edge to clear cost: %.1f bps\n' % (len(universe), MIN_EDGE))

    live = funding_signal(LIVE_THR, invert=True)

    # Reference: the live edge at its own horizon, for correlation.
    print('building the live-edge reference series (48h)...')
    ref = basket_series(data, bench, universe, live, 48)
    rs = summarise('live 48h', ref)
    print('  live edge  n=%d  mean %+.1f bps  t %+.2f\n' % (rs['n'], rs['mean'], rs['t']))

    print('%-26s %6s %9s %8s %9s %8s %9s' %
          ('hypothesis', 'n', 'mean bps', 't', 'quarters', 'top q%', 'corr live'))

    rows = []
    for hours in HORIZONS:
        s = basket_series(data, bench, universe, live, hours)
        st = summarise('funding %dh' % hours, s)
        if not st:
            continue
        shared = sorted(set(s) & set(ref))
        c = pearson([s[t] for t in shared], [ref[t] for t in shared]) if len(shared) > 20 else float('nan')
        rows.append((st, c))
        print('%-26s %6d %+9.1f %8.2f %6d/%-3d %7.0f%% %+9.2f'
              % (st['name'], st['n'], st['mean'], st['t'], st['agree'], st['quarters'],
                 st['top_share'], c))

    print('\nWHAT TO LOOK FOR: a row with mean above %.1f bps, quarters mostly agreeing, no quarter'
          % MIN_EDGE)
    print('above ~40%% of the total, AND |corr| below 0.5. Anything correlated is the live edge again.')

    good = [(st, c) for st, c in rows
            if st['mean'] >= MIN_EDGE and abs(c) < 0.5 and st['top_share'] < 40
            and st['agree'] >= st['quarters'] - 2]
    print()
    if not good:
        print('Nothing qualifies. Varying the horizon on this signal does not produce a different')
        print('exposure worth having -- which is itself worth knowing, and cost no trials.')
    else:
        for st, c in good:
            print('CANDIDATE  %-20s mean %+.1f  t %+.2f  corr %+.2f  quarters %d/%d  top %s %.0f%%'
                  % (st['name'], st['mean'], st['t'], c, st['agree'], st['quarters'],
                     st['top_q'], st['top_share']))
        print('\nThese have earned a formal run with the deflated bar. Not before.')


if __name__ == '__main__':
    main()
