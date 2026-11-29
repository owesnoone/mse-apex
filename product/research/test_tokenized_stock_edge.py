"""Is there an edge on the tokenized-equity perps -- and is it worth signing the agreement for?

THE QUESTION IS NOT THE USUAL ONE. These 56 symbols were excluded from live routing on 2026-08-07
because the exchange rejects every order to them (-4411, TradFi-Perps agreement not signed). So this
is not "should we enable a sleeve", it is "is there enough here to justify the operator signing an
agreement they have not signed". That is their decision; this only supplies the number.

WHAT WAS CLAIMED BEFORE, and why it does not count. edge_library.json's funding_harvest_tokenized_stock
carries "tokenized-stock 140.2bps/trade n=390" from a 2026-08-01 sweep. That figure came off
SimulateEdgeLib, which checks stops every 8h and is blind to 78.5% of real stops (real median time to
stop is 1.69h). Every per-trade number it produced is inflated by an unmeasured amount. The sleeve has
never been measured on the corrected 1h-resolution bench. That is the gap this closes.

TWO STRUCTURAL FACTS THAT BOUND WHAT CAN BE CONCLUDED, stated first because they do not go away
however good the numbers look:

  HISTORY IS TOO SHORT FOR THE CHECK THAT MATTERS. Median history is 125 days, the deepest symbol has
  191, and only 7 of 23 reach 180. That is under two quarters. Quarter decomposition -- the check that
  killed thr=4 (70% of its result from 2025Q3) and the liquidation filter -- CANNOT BE RUN here. So no
  result from this script can clear the bar those candidates were held to. A positive number means
  "worth re-testing in a year", never "deploy it".

  THE UNDERLYING IS CLOSED MOST OF THE TIME. A stock perp trades 24/7 against an underlying that
  trades roughly 6.5 hours on weekdays. Funding therefore prices an exposure that cannot be hedged for
  most of its life, and gaps at the open are carried by the perp alone. That is a genuinely different
  mechanism from crypto -- which is the strongest reason to look, and also the reason a short sample
  is especially untrustworthy: one earnings season is most of this history.

Run:  python test_tokenized_stock_edge.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bench as B                                                       # noqa: E402
import portfolio_sim as P                                               # noqa: E402
from bench import (Bench, Capacity, CostModel, Data, H8,                # noqa: E402
                   UNTRADEABLE_TRADFI, funding_signal, tradeable_universe)

STOP = 1600.0
HOLD = 6
THRESHOLDS = [1.0, 2.0, 3.0, 5.0]


def month(ms):
    d = datetime.fromtimestamp(ms / 1000, timezone.utc)
    return '%d-%02d' % (d.year, d.month)


def tstat(v):
    if len(v) < 3:
        return float('nan')
    se = statistics.stdev(v) / math.sqrt(len(v))
    return statistics.mean(v) / se if se else float('nan')


def basket(data, bench, universe, thr):
    """Neutral long/short basket per rebalance, exactly the live construction."""
    sig = funding_signal(thr, invert=True)
    out = {}
    trades = []
    for t in data.times:
        if t + HOLD * H8 > data.times[-1]:
            break
        longs, shorts = [], []
        for sym in universe:
            s = sig(data, sym, t)
            if s == 0:
                continue
            r = bench._trade(sym, t, s, HOLD, STOP, True)
            if r is None:
                continue
            trades.append({'t': t, 'sym': sym, 'ret': r[0]})
            (longs if s > 0 else shorts).append(r[0])
        if longs and shorts:
            out[t] = 0.5 * statistics.mean(longs) + 0.5 * statistics.mean(shorts)
    return out, trades


def main():
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    CostModel.load_calibration(stop_bps=STOP, verbose=True)

    stock = [s for s in data.funding if s in UNTRADEABLE_TRADFI]
    stock_deep = [s for s in stock if cap.tier(s) == 'DEEP']
    crypto_deep = tradeable_universe(data, cap, 'DEEP')

    span = {}
    for s in stock:
        ts = sorted(data.funding[s])
        span[s] = (ts[-1] - ts[0]) / 86400000.0
    print('tokenized-equity symbols with funding: %d (DEEP %d)' % (len(stock), len(stock_deep)))
    print('history: median %.0f days, max %.0f, only %d reach 180'
          % (statistics.median(span.values()), max(span.values()),
             sum(1 for v in span.values() if v >= 180)))
    print('crypto DEEP comparison universe: %d symbols\n' % len(crypto_deep))

    # ---- per-rebalance, both universes, same construction -------------------------------------
    print('=' * 96)
    print('PER-REBALANCE neutral basket, corrected bench (1h stop resolution, MARK price)')
    print('=' * 96)
    print('%-28s %8s %11s %8s %10s' % ('universe @ threshold', 'n', 'mean bps', 't', 'months +'))

    best = None
    for label, uni in [('tokenized DEEP', stock_deep), ('tokenized ALL', stock)]:
        for thr in THRESHOLDS:
            series, trades = basket(data, bench, uni, thr)
            v = list(series.values())
            if len(v) < 30:
                print('%-28s %8d  too few rebalances' % ('%s thr=%.0f' % (label, thr), len(v)))
                continue
            bym = defaultdict(list)
            for t, x in series.items():
                bym[month(t)].append(x)
            mm = {m: statistics.mean(xs) for m, xs in bym.items() if len(xs) >= 5}
            pos = sum(1 for x in mm.values() if x > 0)
            m, tv = statistics.mean(v), tstat(v)
            print('%-28s %8d %+11.1f %8.2f %7d/%-3d'
                  % ('%s thr=%.0f' % (label, thr), len(v), m, tv, pos, len(mm)))
            if best is None or tv > best[1]:
                best = (('%s thr=%.0f' % (label, thr)), tv, m, uni, thr, mm)

    # crypto reference on the identical construction
    series, _ = basket(data, bench, crypto_deep, 2.0)
    v = list(series.values())
    print('%-28s %8d %+11.1f %8.2f %7s' % ('LIVE crypto DEEP thr=2', len(v),
                                           statistics.mean(v), tstat(v), '--'))

    if best is None:
        print('\nNothing measurable. Stop here.')
        return

    print('\nbest tokenized configuration: %s  (t %.2f, mean %+.1f bps)' % (best[0], best[1], best[2]))
    print('per-month means:')
    print('  ' + '  '.join('%s %+.0f' % (m, x) for m, x in sorted(best[5].items())))

    # ---- account level, the only figure that decides anything ---------------------------------
    print('\n' + '=' * 96)
    print('ACCOUNT LEVEL on the live structure (12 slots, 48h holds, 6% risk, neutral 20%)')
    print('=' * 96)

    # universe_override, NOT a filtered data.funding. The first version of this filtered the funding
    # dict and left portfolio_sim to build its own universe -- which calls tradeable_universe(), which
    # removes exactly these symbols. The result was an empty universe, zero trades, and a tidy row of
    # 0.0%% that looked like a measurement. The giveaway was "35/35 months positive": an equity curve
    # that never moves has no losing months. Numbers this clean are usually an empty loop.
    uni_set = sorted(set(best[3]))
    r_stock = P.simulate(data=data, thr=best[4], risk_pct=6.0, max_concurrent=12,
                         start_equity=283.0, tier=None, universe_override=uni_set)
    r_crypto = P.simulate(data=data, risk_pct=6.0, max_concurrent=12, start_equity=283.0)

    for lbl, r in [('tokenized equity', r_stock), ('LIVE crypto', r_crypto)]:
        if not r:
            print('  %-18s insufficient data for an account simulation' % lbl)
            continue
        print('  %-18s CAGR %+8.1f%%  Sharpe %5.2f  maxDD %5.1f%%  worst month %+6.1f%%  %d/%d months +'
              % (lbl, r['cagr'], r['sharpe'], r['max_dd'], r['worst_month'],
                 r['total_months'] - r['losing_months'], r['total_months']))

    print('\n' + '=' * 96)
    print('VERDICT')
    print('=' * 96)
    if not r_stock:
        print('  Not enough history to simulate an account at all. That IS the answer for now.')
        return
    print('  Whatever the numbers above say, two things are true and neither is a number:')
    print('   1. %d symbols over ~%.0f days cannot be quarter-decomposed, so this cannot clear the'
          % (len(uni_set), statistics.median(span.values())))
    print('      bar that killed thr=4 and the liquidation filter. It is a reason to LOOK AGAIN in a')
    print('      year, never a reason to deploy.')
    print('   2. Trading it at all requires the operator to sign the TradFi-Perps agreement. That is')
    print('      their decision, and this script exists only to say whether it is worth their time.')


if __name__ == '__main__':
    main()
