"""The four hunt.py survivors, put through the check that has killed every candidate before them.

WHAT SURVIVED. Of 412 hypotheses screened, four cleared every cheap check -- cost floor, deflated
bar, quarter agreement, and a return correlation below 0.5 with the live edge:

    price_zscore_3      spread +41.8  t 7.18  corr +0.48
    oi_zscore_9         spread +36.1  t 6.64  corr +0.49
    price_pct_change_3  spread +40.0  t 6.23  corr +0.48
    price_change_1      spread +22.9  t 4.56  corr +0.33

READ THAT CORRELATION COLUMN BEFORE READING ANYTHING ELSE. Three of the four sit at 0.48-0.49 against
a cutoff of 0.50. A cluster pressed against a threshold is not four independent discoveries; it is
one exposure and an arbitrary line. The cutoff was chosen by me, not by the market, and nothing about
0.50 makes 0.49 a different edge and 0.51 the same one.

Three of the four are also the same idea wearing different arithmetic -- short-horizon price
momentum. `edge_hunt_15m_price_dead` in the project record says no simple price edge survived OOS net
of cost, though that was tested at 15m rather than at 48h holds, so this is not a repeat.

So the per-rebalance table is a reason to run this script, not a result. The account is the arbiter:

  1. ACCOUNT-LEVEL run on the live structure -- 12 slots, 48h holds, 6% risk, notional-neutral. Slots
     are the binding constraint, and a signal with a beautiful spread that cannot keep twelve slots
     full compounds nothing. premium_vs_funding had t=5.96 per rebalance and Sharpe 0.30 here.
  2. EQUITY-CURVE correlation with the live edge, which is the question the per-rebalance correlation
     only approximates.
  3. THE BLEND. Holding both must beat holding the better one alone. That is the only definition of
     "second edge" that means anything to an account with one pot of capital.

Run:  python test_hunt_candidates.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hunt                                                              # noqa: E402
import portfolio_sim as P                                                # noqa: E402
from bench import (Bench, Capacity, CostModel, Data, H8, LiquidationData,  # noqa: E402
                   MetricsData, PremiumData, funding_signal, tradeable_universe)

# RE-RUN 2026-08-18 on the corrected universe (692 symbols, not 80) and a live mark cache. The list
# below is the new hunt output, and the correlation column is the reason to look again rather than
# assume a repeat:
#
#     price_pct_change_1  spread +25.0  t 9.72  corr +0.08  quarters 12/12  top 13%
#     price_zscore_3      spread +16.9  t 7.67  corr +0.11  quarters 11/12  top 14%
#     price_change_1      spread +12.6  t 6.51  corr +0.07  quarters 10/12  top 18%
#     price_zscore_9      spread +15.1  t 6.33  corr +0.13  quarters 11/12  top 18%
#     price_pct_change_3  spread +13.1  t 5.09  corr +0.08  quarters 10/12  top 18%
#
# The 2026-08-11 run had these same families at corr 0.33-0.49, pressed against a 0.50 cutoff, and
# that cluster was correctly read as one exposure and an arbitrary line. At 0.07-0.13 that reading no
# longer applies -- the earlier estimate was made on 80 symbols with a dead mark cache, so it was
# measuring correlation on the wrong population. This is a different measurement, not a re-appeal.
#
# STILL TRUE, AND STILL THE ARBITER: all five are the same idea -- recent price movement -- wearing
# five arithmetics, and price_zscore_3 has already been through this. It came out REAL and NOT WORTH
# HOLDING: standalone Sharpe 0.92, and a 50/50 blend scored 1.46 against a zero-correlation benchmark
# of 1.45, which is variance arithmetic and not an edge. The account decides again.
#
# One cost caveat carried forward: the hunt screens with the FALLBACK stop slippage of 35.0 bps
# because calibration still refuses to emit (n=18 at the 1600 width, needs 30). The measured figure
# there is 110.91 bps. Spreads of +12 to +13 bps are the ones to distrust if that gate ever opens.
CANDIDATES = ['price_pct_change_1', 'price_zscore_3', 'price_change_1', 'price_zscore_9',
              'price_pct_change_3']
TOP_FRACTION = 0.2
STOP, HOLD, LIVE_THR = 1600.0, 6, 2.0


def pearson(a, b):
    if len(a) < 3:
        return float('nan')
    ma, mb = statistics.mean(a), statistics.mean(b)
    num = sum((x - ma) * (y - mb) for x, y in zip(a, b))
    da = math.sqrt(sum((x - ma) ** 2 for x in a))
    db = math.sqrt(sum((y - mb) ** 2 for y in b))
    return num / (da * db) if da > 0 and db > 0 else float('nan')


def cross_sectional_signal(feature, universe):
    """+1 for the top quintile, -1 for the bottom, 0 otherwise -- the construction hunt.py scored."""
    cache = {}

    def sig(data, sym, t):
        if t not in cache:
            rows = []
            for s in universe:
                v = feature(s, t)
                if v is not None:
                    rows.append((v, s))
            side = {}
            if len(rows) >= 20:
                rows.sort()
                k = max(1, int(len(rows) * TOP_FRACTION))
                for _, s in rows[-k:]:
                    side[s] = 1
                for _, s in rows[:k]:
                    side[s] = -1
            cache[t] = side
        return cache[t].get(sym, 0)

    return sig


def curve_returns(r):
    ts = [t for t, _ in r['curve']][1:]
    return dict(zip(ts, r['rets']))


def main():
    data = Data()
    cap = Capacity(data)
    prem = PremiumData()
    metrics = MetricsData()
    liq = LiquidationData()
    CostModel.load_calibration(stop_bps=STOP, verbose=True)
    # THE FULL UNIVERSE, NOT DEEP (fixed 2026-08-18). This read
    #     universe = tradeable_universe(data, cap, 'DEEP')
    # which is 96 symbols. The account routes on 692 -- symbolLiquidityCap.MinAdvUsd = 0 -- and the
    # candidates being tested were FOUND on 692. Judging them on 96 asks a different question and
    # answers it confidently: it is the same defect fixed in hunt.py on 2026-08-15 and in
    # portfolio_sim the same week, surviving here because nobody re-ran this file afterwards.
    #
    # DEEP was once a capacity argument and quietly became "the universe" in three separate places.
    # Any script that hardcodes it is measuring a book the account does not trade.
    universe = tradeable_universe(data, cap, None)
    if len(universe) < 400:
        raise SystemExit('universe is %d symbols -- expected the full tradeable set (~692). '
                         'Refusing to judge candidates on a population the account does not trade.'
                         % len(universe))
    S = hunt.Sources(data, prem, metrics, liq)
    feats = hunt.build_feature_space(S)
    print('universe %d   candidates %d\n' % (len(universe), len(CANDIDATES)))

    print('running the LIVE edge on the same structure...')
    live = P.simulate(data=data, risk_pct=6.0, max_concurrent=16, start_equity=290.0)
    lret = curve_returns(live)
    print('  LIVE   CAGR %+7.1f%%  Sharpe %5.2f  maxDD %5.1f%%\n'
          % (live['cagr'], live['sharpe'], live['max_dd']))

    print('%-22s %9s %8s %8s %9s %10s %10s %7s %7s %8s' %
          ('candidate', 'CAGR', 'Sharpe', 'maxDD', 'corr', 'blend', 'rho=0 exp', 'diff', '2*SE', 'verdict'))
    rows = []
    for name in CANDIDATES:
        if name not in feats:
            print('%-22s  feature not in the factory -- skipped' % name)
            continue
        sig = cross_sectional_signal(feats[name], universe)
        fn = feats[name]

        # The candidate must allocate its OWN slots. Without this the sides come from the candidate
        # and the twelve slots are still handed out by |funding| -- a hybrid of the two strategies
        # that belongs to neither, and which the first version of this script scored as a discovery.
        def strength(d, sym, t, _fn=fn):
            v = _fn(sym, t)
            return abs(v) if v is not None else 0.0

        r = P.simulate(data=data, risk_pct=6.0, max_concurrent=16, start_equity=290.0,
                       signal_override=sig, strength_override=strength)
        if not r:
            print('%-22s  insufficient data' % name)
            continue
        cret = curve_returns(r)
        ts = sorted(set(lret) & set(cret))
        corr = pearson([lret[t] for t in ts], [cret[t] for t in ts])
        blend = [0.5 * lret[t] + 0.5 * cret[t] for t in ts]
        sd = statistics.stdev(blend) if len(blend) > 1 else 0.0
        bsharpe = (statistics.mean(blend) / sd * math.sqrt(3 * 365)) if sd > 0 else 0.0
        # "Beats the live edge alone" is NOT a sufficient bar, and the first version of this script
        # used it. Mixing any weakly-correlated series into a portfolio raises Sharpe by arithmetic
        # -- variances add while means add linearly -- so a KEEP on `bsharpe > live` rewards noise.
        #
        # The honest comparison is against what ZERO-correlation diversification alone would produce
        # from these two Sharpes and vols:
        #
        #     S_blend(rho=0) = (mu1 + mu2) / sqrt(sd1^2 + sd2^2)
        #
        # A genuine second edge must reach that, not merely exceed the incumbent. price_zscore_3
        # scored 1.46 against 1.42 live-alone, which reads like a discovery and is not one: the
        # zero-correlation benchmark for it is materially higher, so the blend actually UNDER-performs
        # what mechanical diversification predicts. The sleeve is more volatile than the incumbent and
        # is diluting it, not adding to it.
        lsd = statistics.stdev([lret[t] for t in ts])
        csd = statistics.stdev([cret[t] for t in ts])
        lmu = statistics.mean([lret[t] for t in ts])
        cmu = statistics.mean([cret[t] for t in ts])
        denom = math.sqrt(lsd ** 2 + csd ** 2)
        expected = ((lmu + cmu) / denom * math.sqrt(3 * 365)) if denom > 0 else 0.0
        # A MARGIN, BECAUSE >= HAS NO DEFENCE AGAINST NOISE (added 2026-08-18).
        #
        # The line above read `bsharpe >= expected and bsharpe > live_sharpe`. The `expected` term is
        # right and was added for exactly the right reason. Without a margin it is still a coin flip:
        # on 2026-08-18 price_pct_change_1 scored 1.65 against an expectation of 1.63 and printed KEEP
        # on a difference of 0.02, and price_change_1 printed KEEP on 0.01.
        #
        # The estimation error on a Sharpe ratio is roughly
        #     SE(S) = sqrt((1 + S^2/2) / n)
        # which on these series (n ~ 1,800 rebalances, S ~ 1.4) is about 0.033. A 0.02 difference is
        # well inside one standard error. Requiring two makes the bar mean something, and it is
        # computed from the actual series length rather than typed in.
        n_obs = len(blend)
        se_sharpe = math.sqrt((1.0 + (bsharpe ** 2) / 2.0) / n_obs) if n_obs > 2 else float("inf")
        margin = 2.0 * se_sharpe
        verdict = ("KEEP" if (bsharpe - expected) > margin and bsharpe > live["sharpe"]
                   else "REJECT")
        rows.append((name, r, corr, bsharpe, verdict, expected))
        print('%-22s %+8.1f%% %8.2f %7.1f%% %+9.2f %10.2f %10.2f %+7.2f %7.2f %8s'
              % (name, r['cagr'], r['sharpe'], r['max_dd'], corr, bsharpe, expected,
                 bsharpe - expected, margin, verdict))

    print('\n' + '=' * 96)
    print('VERDICT')
    print('=' * 96)
    keep = [x for x in rows if x[4] == 'KEEP']
    if not keep:
        print('  None improves the account. The per-rebalance spreads were real and so were the')
        print('  t-stats; they simply do not survive the structure that actually holds the money.')
        print('  Live-edge Sharpe alone: %.2f. No 50/50 blend beat it.' % live['sharpe'])
    else:
        for name, r, corr, bsharpe, _, exp in keep:
            print('  %-22s blend %.2f vs live-alone %.2f, vs rho=0 benchmark %.2f, corr %+.2f'
                  % (name, bsharpe, live['sharpe'], exp, corr))
        print('\n  Earned a FORMAL run at the deflated bar. Still not a deploy: the formal run is')
        print('  what spends the trial, and nothing here has faced walk-forward or a bootstrap.')

    n, bar = Bench.current_bar()
    for name, r, corr, bsharpe, verdict, expected in rows:
        Bench.log_screen('account ' + name, len(r['rets']), r['cagr'], r['sharpe'], verdict,
                         'account-level: CAGR %+.1f%%, maxDD %.1f%%, equity corr %+.2f with live, '
                         'blend Sharpe %.2f vs live-alone %.2f'
                         % (r['cagr'], r['max_dd'], corr, bsharpe, live['sharpe']),
                         source='test_hunt_candidates.py')
    n2, bar2 = Bench.current_bar()
    print('\nlogged %d account-level screens -> %d trials, bar %.3f' % (len(rows), n2, bar2))


if __name__ == '__main__':
    main()
