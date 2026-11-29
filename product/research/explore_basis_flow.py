"""Screen the two untouched caches -- hourly premium index and daily liquidations -- for a SECOND edge.

WHY THESE TWO, AND WHY NOW. The Binance-futures-only space was declared exhausted on 2026-08-05, and
that verdict was correct for the data then in use: funding, klines, open interest, positioning. Two
caches were never read. They are the only unexplored inputs that need no new infrastructure.

WHAT IS ACTUALLY NEW IN THEM
    premium index   The funding rate IS a clamped, interest-adjusted MEAN of this series. The live
                    edge therefore trades a lossy 8h summary of a series we hold at 1h. The mean is
                    taken; the path, the intra-interval shape, and the CLAMP are all discarded. In a
                    clamped interval the funding print is censored data and the censoring is only
                    visible here.
    liquidations    Forced flow. Every other input describes positioning that chose to exist; this
                    describes positioning destroyed at a price its holder did not pick. Daily only,
                    and stale since 2026-07-16, so it can be a regime variable and nothing more.

ORDER OF OPERATIONS, which is the opposite of the intuitive one and has now earned itself four times:

    1. cross-sectional quintile sort           -- minutes, spends no trials, kills non-monotone junk
    2. quarter decomposition of the spread     -- kills regimes masquerading as edges (thr=4 died here
                                                  after passing two other checks; 70% of its result was
                                                  a single quarter)
    3. RETURN correlation against the live edge -- kills duplicates. Features correlating 0.10 have
                                                  produced returns correlating 0.62, because a
                                                  long/short basket over one universe at one horizon
                                                  through one stop carries the same exposure whatever
                                                  it picks inside.
    4. formal run at the deflated bar           -- expensive, spends a trial, only for survivors

A feature reaching step 4 has already survived the three checks that killed everything else this
month. Nothing here is a result; this decides what is worth spending a trial on.

Run:  python explore_basis_flow.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import (Bench, Capacity, CostModel, Data, H8, HOUR,        # noqa: E402
                   LiquidationData, PremiumData, funding_signal, tradeable_universe)

HOLD = 6                 # 48h, the live horizon
STOP = 1600.0            # the live stop
LIVE_THR = 2.0
N_QUINTILES = 5
MIN_PER_SLICE = 20       # symbols needed at a timestamp before a cross-sectional sort means anything
# NOT a constant. Bench.current_bar() reads the trials ledger and recomputes the Sidak bar,
# because the bar RISES as we look more -- that is the entire point of keeping a ledger. This
# was pasted here as `DEFLATED_BAR = 3.66` on 2026-08-07. The value was right on the day it
# was typed, which is precisely what makes a hardcoded bar dangerous: it is indistinguishable
# from a live one until the ledger grows and it silently becomes too lenient.
N_TRIALS, DEFLATED_BAR = Bench.current_bar()


def quarter(ms: int) -> str:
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


# ---------------------------------------------------------------------------------------------
# FEATURES. Each returns a float for (symbol, time) or None. All are strictly backward-looking:
# every input is closed and published before t. That is not a formality -- a premium-index bar
# stamped t covers [t, t+1h), so using it at t would be reading the future by an hour.
# ---------------------------------------------------------------------------------------------
def f_premium_accel(prem, data, sym, t):
    """Premium in the last 8h minus the 8h before it. The LEVEL is funding, which the live edge
    already trades; the CHANGE is a different quantity and a different exposure."""
    w = prem.window(sym, t, 16)
    if len(w) < 16:
        return None
    return (statistics.mean(w[8:]) - statistics.mean(w[:8])) * 10000.0


def f_premium_late(prem, data, sym, t):
    """Last 2h of premium minus the full 8h mean. The funding print at t summarises the whole
    interval; if the last hours ran hotter, the NEXT print is already leaning that way and the
    current print understates it. This is the anticipation the mean throws away."""
    w = prem.window(sym, t, 8)
    if len(w) < 8:
        return None
    return (statistics.mean(w[-2:]) - statistics.mean(w)) * 10000.0


def f_premium_vs_funding(prem, data, sym, t):
    """Realised mean premium over the interval minus the funding rate that printed at t.

    Where the clamp shows up. Binance caps the funding rate; when premium exceeds the cap the print
    stops tracking it and the excess exists in no other series. A large positive value means the
    market wanted to pay more than it was allowed to."""
    f = data.funding.get(sym, {}).get(t)
    if not f:
        return None
    w = prem.window(sym, t, 8)
    if len(w) < 8:
        return None
    return (statistics.mean(w) - f[0]) * 10000.0


def f_premium_vol(prem, data, sym, t):
    """Hourly premium volatility over 24h. Not directional -- a stress/disagreement measure, tested
    as a sortable feature to see whether it is priced at all."""
    w = prem.window(sym, t, 24)
    if len(w) < 24:
        return None
    return statistics.stdev(w) * 10000.0


def make_liq_imbalance(liq, days):
    def f(prem, data, sym, t):
        return liq.imbalance(sym, t, days)
    f.__doc__ = ('Forced flow direction over %dd. Positive = shorts were liquidated, i.e. forced '
                 'BUYING hit the book.' % days)
    return f


def make_liq_intensity(liq, days):
    def f(prem, data, sym, t):
        v = liq.intensity(sym, t, days, 30)
        return math.log(v) if v and v > 0 else None
    f.__doc__ = ('Liquidation volume over %dd against its own 30d baseline, logged. A stress regime '
                 'variable, scaled per symbol so it measures stress rather than market cap.' % days)
    return f


# ---------------------------------------------------------------------------------------------
def quintile_scan(data, bench, prem, universe, feature):
    """Cross-sectional sort at every 8h boundary; forward 48h net return per quintile.

    Returns per-quintile mean bps, plus the per-timestamp Q5-Q1 spread series so that the spread can
    be decomposed by quarter and correlated against the live edge. The spread IS a tradeable
    long/short portfolio, which is why it and not the quintile means is what gets judged.
    """
    q_returns = [[] for _ in range(N_QUINTILES)]
    spread_series = {}
    slices = 0
    for t in data.times:
        if t + HOLD * H8 > data.times[-1]:
            break
        rows = []
        for sym in universe:
            v = feature(prem, data, sym, t)
            if v is None:
                continue
            r = bench._trade(sym, t, 1, HOLD, STOP, True)     # long return; the sort supplies the side
            if r is None:
                continue
            rows.append((v, r[0]))
        if len(rows) < MIN_PER_SLICE:
            continue
        slices += 1
        rows.sort(key=lambda x: x[0])
        per = len(rows) // N_QUINTILES
        if per == 0:
            continue
        qm = []
        for i in range(N_QUINTILES):
            lo = i * per
            hi = (i + 1) * per if i < N_QUINTILES - 1 else len(rows)
            m = statistics.mean([r for _, r in rows[lo:hi]])
            q_returns[i].append(m)
            qm.append(m)
        # long the top quintile, short the bottom, equal notional -- neutral by construction
        spread_series[t] = 0.5 * (qm[-1] - qm[0])
    return q_returns, spread_series, slices


def summarise_spread(series):
    v = list(series.values())
    if len(v) < 50:
        return None
    m = statistics.mean(v)
    se = statistics.stdev(v) / math.sqrt(len(v)) if len(v) > 1 else 0.0
    byq = defaultdict(list)
    for t, x in series.items():
        byq[quarter(t)].append(x)
    qmeans = {q: statistics.mean(xs) for q, xs in byq.items() if len(xs) > 10}
    if not qmeans:
        return None
    tot = sum(abs(x) for x in qmeans.values()) or 1.0
    top = max(qmeans.items(), key=lambda kv: abs(kv[1]))
    agree = sum(1 for x in qmeans.values() if (x > 0) == (m > 0))
    return dict(n=len(v), mean=m, t=(m / se if se else float('nan')),
                quarters=len(qmeans), agree=agree, qmeans=qmeans,
                top_q=top[0], top_share=abs(top[1]) / tot * 100)


def monotonic(qm):
    """How ordered the quintiles are: Spearman of quintile index against quintile mean.

    A real cross-sectional signal orders the whole universe, not just its extremes. A big Q5-Q1
    spread with a scrambled middle is the signature of a tail effect or a handful of symbols, and it
    does not survive being traded."""
    means = [statistics.mean(x) for x in qm if x]
    if len(means) < N_QUINTILES:
        return float('nan'), means
    ranks = list(range(len(means)))
    order = sorted(ranks, key=lambda i: means[i])
    rank_of = {i: order.index(i) for i in ranks}
    return pearson(ranks, [rank_of[i] for i in ranks]), means


def main():
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    prem = PremiumData()
    liq = LiquidationData()
    universe = tradeable_universe(data, cap, 'DEEP')
    min_edge = CostModel.round_trip('hold') * 1.5

    print('DEEP universe %d   premium files %d   liquidation symbols %d'
          % (len(universe), len(os.listdir(r'C:\APEX\storage\premium_index_cache')), len(liq.series)))
    print('cost floor to clear: %.1f bps   deflated bar: t >= %.2f\n' % (min_edge, DEFLATED_BAR))

    features = [
        ('premium_accel', f_premium_accel),
        ('premium_late', f_premium_late),
        ('premium_vs_funding', f_premium_vs_funding),
        ('premium_vol', f_premium_vol),
        ('liq_imbalance_1d', make_liq_imbalance(liq, 1)),
        ('liq_imbalance_3d', make_liq_imbalance(liq, 3)),
        ('liq_intensity_1d', make_liq_intensity(liq, 1)),
    ]

    # Reference series for the duplicate check: the live edge's own neutral basket, same universe,
    # same horizon, same stop. Anything correlating with this is the live edge wearing a hat.
    print('building live-edge reference (thr %.0f, 48h)...' % LIVE_THR)
    live_sig = funding_signal(LIVE_THR, invert=True)
    ref = {}
    for t in data.times:
        if t + HOLD * H8 > data.times[-1]:
            break
        longs, shorts = [], []
        for sym in universe:
            s = live_sig(data, sym, t)
            if s == 0:
                continue
            r = bench._trade(sym, t, s, HOLD, STOP, True)
            if r is None:
                continue
            (longs if s > 0 else shorts).append(r[0])
        if longs and shorts:
            ref[t] = 0.5 * statistics.mean(longs) + 0.5 * statistics.mean(shorts)
    rs = summarise_spread(ref)
    print('  live edge  n=%d  mean %+.1f bps  t %+.2f\n' % (rs['n'], rs['mean'], rs['t']))

    print('%-20s %6s %10s %8s %7s %9s %8s %10s' %
          ('feature', 'n', 'spread bps', 't', 'mono', 'quarters', 'top q%', 'corr live'))
    results = []
    for name, fn in features:
        qm, spread, slices = quintile_scan(data, bench, prem, universe, fn)
        st = summarise_spread(spread)
        if not st:
            print('%-20s %6s  insufficient slices (%d)' % (name, '-', slices))
            continue
        mono, means = monotonic(qm)
        shared = sorted(set(spread) & set(ref))
        c = pearson([spread[t] for t in shared], [ref[t] for t in shared]) if len(shared) > 20 else float('nan')
        results.append((name, st, mono, means, c))
        print('%-20s %6d %+10.1f %8.2f %7.2f %6d/%-3d %7.0f%% %+10.2f'
              % (name, st['n'], st['mean'], st['t'], mono, st['agree'], st['quarters'],
                 st['top_share'], c))

    print('\n--- quintile detail (mean 48h net bps by quintile, low feature -> high) ---')
    for name, st, mono, means, c in results:
        print('%-20s %s' % (name, '  '.join('%+7.1f' % m for m in means)))

    # ---- verdict ------------------------------------------------------------------------------
    print('\n--- SURVIVORS ---')
    survivors = []
    for name, st, mono, means, c in results:
        why = []
        if abs(st['mean']) < min_edge:
            why.append('spread %.1f below cost floor %.1f' % (abs(st['mean']), min_edge))
        if abs(st['t']) < DEFLATED_BAR:
            why.append('t %.2f below deflated bar %.2f' % (abs(st['t']), DEFLATED_BAR))
        if st['top_share'] >= 40:
            why.append('%.0f%% of the result is %s alone' % (st['top_share'], st['top_q']))
        if st['agree'] < st['quarters'] - 2:
            why.append('only %d of %d quarters agree in sign' % (st['agree'], st['quarters']))
        if not (abs(c) < 0.5):
            why.append('returns correlate %+.2f with the live edge -- duplicate exposure' % c)
        if why:
            print('  REJECT %-20s %s' % (name, '; '.join(why)))
        else:
            survivors.append((name, st, mono, c))

    print()
    if not survivors:
        print('Nothing survives. That is a result and it cost no trials: the premium index and the')
        print('liquidation cache, screened at the live horizon over the DEEP universe, do not hold a')
        print('second edge at this construction. The exhaustion verdict of 2026-08-05 stands, now')
        print('with the last two unexplored inputs actually read rather than assumed.')
    else:
        for name, st, mono, c in survivors:
            print('CANDIDATE %-20s spread %+.1f bps  t %+.2f  mono %+.2f  corr %+.2f  '
                  'quarters %d/%d  top %s %.0f%%'
                  % (name, st['mean'], st['t'], mono, c, st['agree'], st['quarters'],
                     st['top_q'], st['top_share']))
        print('\nThese have earned a formal run at the deflated bar. Not before, and not instead of it.')


if __name__ == '__main__':
    main()
