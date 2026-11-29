"""Two angles the first screen structurally could not test.

WHAT THE FIRST SCREEN GOT WRONG, and it is worth naming precisely. explore_basis_flow.py tested the
premium index at the LIVE 48h horizon. But the premium index's entire advantage over funding is that
it exists at 1h while funding exists at 8h -- so testing it at 48h throws away the only thing it has
and then reports that it has nothing. That is checking the wrong quantity, not finding a negative.

ANGLE 1: SHORT HORIZONS. Premium features at 1h, 4h and 8h holds. The honest arithmetic is brutal
and is the point: a round trip costs ~10.5 bps, which must be earned back within the hold. At 1h
that is a very high bar and most things will die on it. Anything surviving is interesting precisely
because it survived that.

ANGLE 2: LIQUIDATIONS AS A FILTER, NOT A SIGNAL. Daily liquidation data cannot trigger an 8h entry
-- it is one number read three times per day. It CAN describe the regime an entry happens in. So
rather than asking "does forced flow predict returns", ask "does the live edge behave differently
when forced flow is extreme". A filter improving an existing edge is worth more than a weak second
edge, because it needs no new execution path.

FILTERS ARE A MULTIPLE-TESTING TRAP and this one is guarded deliberately. Splitting an edge's
returns by any variable and keeping the better half will always produce an improvement -- that is
what sorting does. Three guards:
  * the split must be MONOTONE across regime buckets, not just better in the cherry-picked one
  * the improvement must survive quarter decomposition, since a filter can be a regime in disguise
  * the DISCARDED half must be genuinely bad, not merely less good; throwing away positive-expectancy
    trades to raise an average is how a filter destroys money while improving a statistic

Run:  python explore_premium_short_and_filter.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import (Bench, Capacity, CostModel, Data, H8, HOUR,          # noqa: E402
                   LiquidationData, PremiumData, funding_signal, tradeable_universe)

SHORT_HORIZONS = [1, 4, 8]
STOP = 1600.0
LIVE_THR = 2.0
LIVE_HOLD = 6
# NOT a constant. Bench.current_bar() reads the trials ledger and recomputes the Sidak bar,
# because the bar RISES as we look more -- that is the entire point of keeping a ledger. This
# was pasted here as `DEFLATED_BAR = 3.66` on 2026-08-07. The value was right on the day it
# was typed, which is precisely what makes a hardcoded bar dangerous: it is indistinguishable
# from a live one until the ledger grows and it silently becomes too lenient.
N_TRIALS, DEFLATED_BAR = Bench.current_bar()


def quarter(ms):
    d = datetime.fromtimestamp(ms / 1000, timezone.utc)
    return '%dQ%d' % (d.year, (d.month - 1) // 3 + 1)


def tstat(v):
    if len(v) < 3:
        return float('nan')
    se = statistics.stdev(v) / math.sqrt(len(v))
    return statistics.mean(v) / se if se else float('nan')


# ---------------------------------------------------------------------------------------------
def angle_one_short_horizons(data, bench, prem, universe):
    print('=' * 92)
    print('ANGLE 1: premium features at SHORT horizons -- where the 1h resolution actually lives')
    print('=' * 92)
    print('%-24s %5s %7s %10s %8s %9s %8s' %
          ('feature @ horizon', 'hrs', 'n', 'spread bps', 't', 'quarters', 'top q%'))

    feats = {
        'premium_accel': lambda s, t: _accel(prem, s, t),
        'premium_late': lambda s, t: _late(prem, s, t),
        'premium_vs_funding': lambda s, t: _vsfund(prem, data, s, t),
    }
    any_survivor = False
    for name, fn in feats.items():
        for hrs in SHORT_HORIZONS:
            cost = CostModel.round_trip('hold')
            spread = {}
            for t in data.times:
                if t + hrs * HOUR > data.times[-1]:
                    break
                rows = []
                for sym in universe:
                    v = fn(sym, t)
                    if v is None:
                        continue
                    r = bench._trade_hours(sym, t, 1, hrs, STOP)
                    if r is None:
                        continue
                    rows.append((v, r[0]))
                if len(rows) < 20:
                    continue
                rows.sort(key=lambda x: x[0])
                k = max(1, len(rows) // 5)
                top = statistics.mean([r for _, r in rows[-k:]])
                bot = statistics.mean([r for _, r in rows[:k]])
                spread[t] = 0.5 * (top - bot)
            v = list(spread.values())
            if len(v) < 50:
                print('%-24s %5d %7s  insufficient' % (name, hrs, '-'))
                continue
            m, tv = statistics.mean(v), tstat(v)
            byq = defaultdict(list)
            for t, x in spread.items():
                byq[quarter(t)].append(x)
            qm = {q: statistics.mean(xs) for q, xs in byq.items() if len(xs) > 10}
            tot = sum(abs(x) for x in qm.values()) or 1.0
            top_share = max(abs(x) for x in qm.values()) / tot * 100
            agree = sum(1 for x in qm.values() if (x > 0) == (m > 0))
            flag = ''
            if m >= cost * 1.5 and abs(tv) >= DEFLATED_BAR and top_share < 40 and agree >= len(qm) - 2:
                flag = '   <<< SURVIVOR'
                any_survivor = True
            print('%-24s %5d %7d %+10.1f %8.2f %6d/%-3d %7.0f%%%s'
                  % (name, hrs, len(v), m, tv, agree, len(qm), top_share, flag))
    if not any_survivor:
        print('\nNothing survives at 1h/4h/8h either. The cost floor is the binding constraint: a')
        print('round trip is %.1f bps and these spreads do not clear %.1f. The premium index is not'
              % (CostModel.round_trip('hold'), CostModel.round_trip('hold') * 1.5))
        print('a tradeable signal on its own at ANY horizon we can reach -- now tested rather than')
        print('assumed, at the resolution that was its whole reason for being interesting.')


def _accel(prem, sym, t):
    w = prem.window(sym, t, 16)
    return (statistics.mean(w[8:]) - statistics.mean(w[:8])) * 10000.0 if len(w) == 16 else None


def _late(prem, sym, t):
    w = prem.window(sym, t, 8)
    return (statistics.mean(w[-2:]) - statistics.mean(w)) * 10000.0 if len(w) == 8 else None


def _vsfund(prem, data, sym, t):
    f = data.funding.get(sym, {}).get(t)
    if not f:
        return None
    w = prem.window(sym, t, 8)
    return (statistics.mean(w) - f[0]) * 10000.0 if len(w) == 8 else None


# ---------------------------------------------------------------------------------------------
def angle_two_liquidation_filter(data, bench, liq, universe):
    print('\n' + '=' * 92)
    print('ANGLE 2: does the LIVE edge behave differently by liquidation regime?')
    print('=' * 92)

    sig = funding_signal(LIVE_THR, invert=True)
    # Every live-edge trade, tagged with the liquidation state of its own symbol at entry.
    tagged = []
    for t in data.times:
        if t + LIVE_HOLD * H8 > data.times[-1]:
            break
        for sym in universe:
            s = sig(data, sym, t)
            if s == 0:
                continue
            r = bench._trade(sym, t, s, LIVE_HOLD, STOP, True)
            if r is None:
                continue
            inten = liq.intensity(sym, t, 1, 30)
            imb = liq.imbalance(sym, t, 3)
            tagged.append({'t': t, 'sym': sym, 'side': s, 'ret': r[0],
                           'intensity': inten, 'imbalance': imb})

    print('live-edge trades with liquidation data: %d of %d'
          % (sum(1 for x in tagged if x['intensity'] is not None), len(tagged)))

    for field, label in [('intensity', 'liquidation intensity (own 30d baseline)'),
                         ('imbalance', 'liquidation imbalance (short-liq minus long-liq)')]:
        rows = [x for x in tagged if x[field] is not None]
        if len(rows) < 200:
            print('\n%s: only %d tagged trades, not enough to split' % (label, len(rows)))
            continue
        rows.sort(key=lambda x: x[field])
        n = len(rows)
        print('\n-- split by %s, n=%d --' % (label, n))
        print('   %-8s %8s %10s %8s %10s' % ('bucket', 'n', 'mean bps', 't', 'field range'))
        buckets = []
        for i in range(5):
            lo, hi = i * n // 5, (i + 1) * n // 5
            chunk = rows[lo:hi]
            v = [x['ret'] for x in chunk]
            buckets.append(statistics.mean(v))
            print('   Q%-7d %8d %+10.1f %8.2f %10s'
                  % (i + 1, len(chunk), statistics.mean(v), tstat(v),
                     '%.2f..%.2f' % (chunk[0][field], chunk[-1][field])))

        # A filter is only real if the ordering is monotone AND the half it discards is genuinely bad.
        mono = all(buckets[i] <= buckets[i + 1] for i in range(4)) or \
               all(buckets[i] >= buckets[i + 1] for i in range(4))
        worst_i = min(range(5), key=lambda i: buckets[i])
        keep = [x['ret'] for i, x in enumerate(rows)
                if not (worst_i * n // 5 <= i < (worst_i + 1) * n // 5)]
        allv = [x['ret'] for x in rows]
        print('   monotone across buckets: %s' % ('YES' if mono else 'NO'))
        print('   dropping the worst bucket (Q%d): mean %+.1f -> %+.1f bps  (t %.2f -> %.2f)'
              % (worst_i + 1, statistics.mean(allv), statistics.mean(keep),
                 tstat(allv), tstat(keep)))
        if not mono:
            print('   VERDICT: not a filter. Without monotonicity the "good" bucket is a coincidence')
            print('   of where the cut landed, and any improvement is what sorting always produces.')
        elif buckets[worst_i] >= 0:
            print('   VERDICT: not a filter. Even the worst bucket has positive expectancy, so this')
            print('   would discard money-making trades to raise an average.')
        else:
            print('   VERDICT: CANDIDATE FILTER -- monotone, and the discarded bucket is genuinely')
            print('   negative. Needs quarter decomposition and a formal run before it goes near live.')


def main():
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    prem = PremiumData()
    liq = LiquidationData()
    CostModel.load_calibration(stop_bps=STOP, verbose=True)
    universe = tradeable_universe(data, cap, 'DEEP')
    print('tradeable DEEP universe %d   round trip %.1f bps\n'
          % (len(universe), CostModel.round_trip('hold')))

    angle_one_short_horizons(data, bench, prem, universe)
    angle_two_liquidation_filter(data, bench, liq, universe)


if __name__ == '__main__':
    main()
