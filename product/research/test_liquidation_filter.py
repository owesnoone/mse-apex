"""Put the liquidation-imbalance filter through the checks that killed everything else this month.

THE CANDIDATE. Splitting the live edge's trades by the recent liquidation imbalance of their own
symbol produces a monotone ordering across all five buckets: -46.9, -44.1, +29.7, +44.7, +236.4 bps,
with the bottom two significantly negative (t = -2.85, -2.55). Dropping the worst bucket lifts the
mean from +44.0 to +66.7 bps and t from 2.83 to 3.51.

Monotone with a genuinely negative discarded tail is the first thing all month to reach this point.
It is also exactly the shape a regime effect produces, so it gets the full battery:

    1. QUARTER DECOMPOSITION of both the filtered and unfiltered series. The +236 bps top bucket is
       large enough to be one window, and thr=4 died on precisely this check after passing two others.
    2. ACCOUNT-LEVEL simulation. Per-trade means have flattered every candidate this project has
       looked at, because slots are the binding constraint and a filter that improves per-trade
       quality while starving the book of candidates can easily make the ACCOUNT worse.
    3. HOW MUCH IT DISCARDS. A filter removing 20% of trades to raise an average is only worth having
       if the account keeps compounding; that is not readable from a per-trade figure.
    4. IS/OOS split, because a threshold chosen on all the data is a threshold fitted to all the data.

STANDING CAVEAT, true regardless of the result: the liquidation cache is DORMANT. Collection stopped
2026-07-16, so the newest data is three weeks stale and nothing live can depend on it until the
collector is restarted. This decides whether restarting it is worth the effort -- nothing more.

Run:  python test_liquidation_filter.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bench as B                                                        # noqa: E402
from bench import (Bench, Capacity, CostModel, Data, H8, LiquidationData,  # noqa: E402
                   funding_signal, tradeable_universe)

STOP = 1600.0
HOLD = 6
LIVE_THR = 2.0
LOOKBACK_DAYS = 3


def quarter(ms):
    d = datetime.fromtimestamp(ms / 1000, timezone.utc)
    return '%dQ%d' % (d.year, (d.month - 1) // 3 + 1)


def tstat(v):
    if len(v) < 3:
        return float('nan')
    se = statistics.stdev(v) / math.sqrt(len(v))
    return statistics.mean(v) / se if se else float('nan')


def decompose(label, trades):
    """Per-quarter means of a trade list, and how concentrated the result is."""
    byq = defaultdict(list)
    for x in trades:
        byq[quarter(x['t'])].append(x['ret'])
    qm = {q: statistics.mean(v) for q, v in sorted(byq.items()) if len(v) >= 30}
    if not qm:
        return None
    m = statistics.mean([x['ret'] for x in trades])
    tot = sum(abs(v) for v in qm.values()) or 1.0
    top = max(qm.items(), key=lambda kv: abs(kv[1]))
    agree = sum(1 for v in qm.values() if (v > 0) == (m > 0))
    print('  %-22s mean %+7.1f  t %5.2f  n %6d   quarters %d/%d agree   top %s = %.0f%%'
          % (label, m, tstat([x['ret'] for x in trades]), len(trades),
             agree, len(qm), top[0], abs(top[1]) / tot * 100))
    print('     ' + '  '.join('%s %+.0f' % (q, v) for q, v in qm.items()))
    return {'mean': m, 't': tstat([x['ret'] for x in trades]), 'qm': qm,
            'agree': agree, 'quarters': len(qm), 'top_share': abs(top[1]) / tot * 100}


def main():
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    liq = LiquidationData()
    universe = tradeable_universe(data, cap, 'DEEP')
    sig = funding_signal(LIVE_THR, invert=True)

    # Every live-edge trade, tagged with its own symbol's liquidation imbalance at entry.
    trades = []
    for t in data.times:
        if t + HOLD * H8 > data.times[-1]:
            break
        for sym in universe:
            s = sig(data, sym, t)
            if s == 0:
                continue
            r = bench._trade(sym, t, s, HOLD, STOP, True)
            if r is None:
                continue
            imb = liq.imbalance(sym, t, LOOKBACK_DAYS)
            trades.append({'t': t, 'sym': sym, 'side': s, 'ret': r[0], 'imb': imb})

    tagged = [x for x in trades if x['imb'] is not None]
    print('live-edge trades %d, of which tagged with liquidation data %d (%.0f%%)\n'
          % (len(trades), len(tagged), 100.0 * len(tagged) / max(1, len(trades))))

    # Bucket boundaries from the tagged population, so "drop the bottom quintile" is a rule that can
    # be stated as a THRESHOLD -- a live system cannot rank against trades that have not happened yet.
    vals = sorted(x['imb'] for x in tagged)
    q20 = vals[len(vals) // 5]
    q40 = vals[2 * len(vals) // 5]
    print('bottom-quintile threshold: imbalance <= %+.3f     bottom-40%%: <= %+.3f\n' % (q20, q40))

    print('=' * 96)
    print('CHECK 1: quarter decomposition -- is the improvement an edge or one window?')
    print('=' * 96)
    base = decompose('ALL tagged trades', tagged)
    print()
    drop1 = decompose('drop bottom 20%', [x for x in tagged if x['imb'] > q20])
    print()
    drop2 = decompose('drop bottom 40%', [x for x in tagged if x['imb'] > q40])
    print()
    dropped = decompose('the DISCARDED 20%', [x for x in tagged if x['imb'] <= q20])

    print('\n' + '=' * 96)
    print('CHECK 2: IS/OOS -- does the threshold hold on data it was not chosen on?')
    print('=' * 96)
    tagged.sort(key=lambda x: x['t'])
    split = tagged[len(tagged) * 2 // 3]['t']
    for name, subset in [('IN-SAMPLE  (first 2/3)', [x for x in tagged if x['t'] < split]),
                         ('OUT-SAMPLE (last 1/3)', [x for x in tagged if x['t'] >= split])]:
        a = [x['ret'] for x in subset]
        k = [x['ret'] for x in subset if x['imb'] > q20]
        d = [x['ret'] for x in subset if x['imb'] <= q20]
        print('  %-24s all %+7.1f (t %5.2f, n %5d) | kept %+7.1f (t %5.2f, n %5d) | dropped %+7.1f (n %5d)'
              % (name, statistics.mean(a), tstat(a), len(a),
                 statistics.mean(k), tstat(k), len(k),
                 statistics.mean(d) if d else 0.0, len(d)))

    print('\n' + '=' * 96)
    print('CHECK 3: ACCOUNT level -- does the account compound better, or just the average?')
    print('=' * 96)
    import portfolio_sim as P

    def run(min_imb):
        """The live structure, refusing entries whose symbol is below the imbalance threshold.

        Coverage matters here and is deliberately NOT hidden: a symbol with no liquidation data is
        ADMITTED, because refusing it would confuse 'this trade looks bad' with 'we know nothing
        about this trade' and would quietly shrink the universe to the 289 symbols the dormant
        collector happened to cover.
        """
        base_sig = funding_signal(LIVE_THR, invert=True)

        def filtered(d, sym, t):
            s = base_sig(d, sym, t)
            if s == 0:
                return 0
            if min_imb is None:
                return s
            v = liq.imbalance(sym, t, LOOKBACK_DAYS)
            if v is None:
                return s
            return s if v > min_imb else 0

        return P.simulate(data=data, risk_pct=6.0, max_concurrent=12, start_equity=283.0,
                          signal_override=filtered) if 'signal_override' in \
            P.simulate.__code__.co_varnames else None

    acct = {}
    for lbl, thrv in [('unfiltered', None), ('drop bottom 20%', q20), ('drop bottom 40%', q40)]:
        r = run(thrv)
        acct[lbl] = r
        if r:
            print('  %-18s CAGR %+7.1f%%  Sharpe %5.2f  maxDD %5.1f%%  worst month %+6.1f%%'
                  % (lbl, r['cagr'], r['sharpe'], r['max_dd'], r['worst_month']))

    print('\n' + '=' * 96)
    print('VERDICT')
    print('=' * 96)
    reasons = []
    if drop1 and drop1['top_share'] >= 40:
        reasons.append('%.0f%% of the filtered result is one quarter (%s)'
                       % (drop1['top_share'], max(drop1['qm'].items(), key=lambda kv: abs(kv[1]))[0]))
    if drop1 and drop1['agree'] < drop1['quarters'] - 2:
        reasons.append('only %d of %d quarters agree in sign' % (drop1['agree'], drop1['quarters']))
    if dropped and dropped['mean'] >= 0:
        reasons.append('the discarded bucket has POSITIVE expectancy (%+.1f bps) -- filtering it out '
                       'throws away money to improve a statistic' % dropped['mean'])
    if reasons:
        for r in reasons:
            print('  REJECT: ' + r)
    else:
        print('  Survives quarter decomposition and the discarded-tail check.')
        print('  STILL NOT DEPLOYABLE: the liquidation collector stopped on 2026-07-16, so this')
        print('  filter has no data to act on today. Restarting collection is the prerequisite,')
        print('  and a formal run at the deflated bar (t >= %.2f, %d trials logged) is the'
              % (Bench.current_bar()[1], Bench.current_bar()[0]))
        print('  gate after that.')


if __name__ == '__main__':
    main()
