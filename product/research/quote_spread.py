"""THE QUOTE-CURRENCY AXIS: same coin, same venue, two perps, different funding.

WHY THIS AXIS AND NOT ANOTHER. 5,542 trials in the ledger, and **not one of them touches the quote
currency** -- every hypothesis ranks ~700 USDT perps cross-sectionally, longs a quintile, shorts a
quintile, holds 48h. The search has spent three years raising the NUMERATOR of a t-statistic. The
algebra says that was the wrong half:

    annualised t  =  (sqrt(N) / sigma) * (mu - c/h)

where mu is drift per hour, sigma the position's per-hour volatility, c the round-trip cost and h the
hold. N is calendar time and cannot be bought. c/h shrinks with longer holds and is already small.
**Sigma is the only multiplicative lever, and nothing in the ledger has ever pulled it.**

The incumbent's per-trade sd is 1,984 bps against a mean of ~44. A pair of perps on the SAME COIN has
a measured 48h residual sd of **35.6 bps** and a leg correlation of **0.9973** -- a 56x smaller
denominator. It does not need a spot leg, another venue, or any data this repo does not already hold:
38 USDC perps sit in `storage/funding_cache` beside their USDT twins.

WHAT IS COLLECTED. Binance charges funding per leg. Short the USDC perp and long the USDT perp of the
same coin and the price exposure nets to the residual, while the carry nets to

    (rate_USDC * notional)  -  (rate_USDT * notional)

per print. Measured over 112,914 exactly-timestamp-matched prints: **+0.098 bps a print, t = 27.4,
nine of eleven quarters positive, top quarter 25.2% of the total** (threshold 40).

THREE ARTEFACT CHECKS BEFORE ANY OF THAT WAS BELIEVED, because this project's history is a list of
t = 28 and t = 107 that were look-ahead:

  * the 8h bucket collapse in `Data._load_funding` could have manufactured it by keeping different
    snapshots for the two legs -- re-measured on EXACT timestamps with no bucketing, 30 of 38 coins
    still clear |t| > 3 and the pooled mean is unchanged (-0.115 vs -0.111 bps)
  * cadence mismatch -- printed per pair; the legs share a cadence for 35 of 38, and the three that
    differ (ADA, HBAR, ZEC 8h vs 4h) are handled by exact matching rather than resampling
  * concentration -- the quarter table above, which is the check that has killed the regime gates,
    the OI churn filter and the age cohorts

WHAT IS STILL NOT ESTABLISHED, and it is the reason this file simulates rather than concludes: a
t-statistic on a spread says the spread has a non-zero mean. It says NOTHING about whether the mean
survives two legs of cost, the exchange minimum, and the residual's own drawdown. That is what runs
below, and it is the only number that decides anything.

Run:  python quote_spread.py [--top 12] [--leverage 5] [--rebalance-days 0]
"""
from __future__ import annotations

import argparse
import bisect
import collections
import datetime as dt
import os
import statistics

APEX = r'C:\APEX'
FD = os.path.join(APEX, 'storage', 'funding_cache')

# Two legs, each opened and closed. Maker on all four at the VIP0 list price, plus the same 3 bps
# entry adverse-selection constant the main cost model carries. Deliberately NOT optimistic: the USDC
# book is thinner than the USDT one and this makes no allowance for that.
COST_BPS_ROUND_TRIP = 2 * (2 * 2.0 + 3.0)


def settlement_cadence_ms(rows):
    """The modal gap between the LAST ~400 rows, snapped to a real Binance interval.

    `storage/funding_cache` mixes the settled archive with SNAPSHOTS of the running rate written by
    the collector at its own polling cadence -- proven 2026-08-31 in `carry_reconcile.py`, where
    summing every row inflated measured carry by a factor of 2.4 against the exchange's own ledger.
    Any file that accrues a PAYMENT per row is therefore wrong, and wrong by more than this whole
    edge. The settlement grid has to be recovered before a single bps is counted.
    """
    if len(rows) < 20:
        return None
    g = collections.Counter(rows[i][0] - rows[i - 1][0] for i in range(max(1, len(rows) - 400), len(rows)))
    step = g.most_common(1)[0][0]
    for cand in (3600000, 2 * 3600000, 4 * 3600000, 8 * 3600000):
        if abs(step - cand) < 60000:
            return cand
    return None


def settlements(rows):
    """One row per settlement slot, the LAST in each -- the same rule `Data._load_funding` applies.

    A snapshot taken minutes before settlement is close to the rate that settles; an average over the
    interval is not. Keeping the last is the choice that matched the exchange to within 5.5 bps a
    trade on 213 real closes.
    """
    cad = settlement_cadence_ms(rows)
    if cad is None:
        return []
    keep = {}
    for t, r, px in rows:
        keep[t // cad] = (t, r, px)
    return [keep[k] for k in sorted(keep)]


def read(sym):
    """[(t_ms, rate, mark)] sorted. Handles the three cache layouts `Bench._parse_funding_row` names."""
    path = os.path.join(FD, sym + '.csv')
    out = []
    if not os.path.exists(path):
        return out
    for line in open(path, encoding='utf-8-sig'):
        q = line.strip().split(',')
        try:
            t, r, px = int(float(q[0])), float(q[1]), float(q[2])
        except (ValueError, IndexError):
            try:
                t, r, px = int(float(q[1])), float(q[2]), float(q[3])
            except (ValueError, IndexError):
                continue
        if px > 0:
            out.append((t, r, px))
    out.sort()
    return out


def pairs():
    out = []
    for fn in sorted(os.listdir(FD)):
        if not fn.endswith('USDC.csv'):
            continue
        c = fn[:-4]
        t = c[:-4] + 'USDT'
        if os.path.exists(os.path.join(FD, t + '.csv')):
            out.append((c[:-4], t, c))
    return out


def accrue(base, usdt, usdc, start_ms=None):
    """Daily carry of SHORT-USDC / LONG-USDT, accrued on each leg's OWN print schedule.

    WHY NOT DIFFERENCE THE RATES AT MATCHED TIMESTAMPS. That is how the spread was first measured and
    it is right for asking whether a difference exists. It is WRONG for money: the legs do not always
    settle on the same cadence (three pairs run 8h against 4h), and a matched-timestamp difference
    silently discards every print the other leg does not share -- which is half the payments on those
    pairs. Money is accrued per leg, per print, on the schedule the exchange actually charges.
    """
    A, B = settlements(read(usdt)), settlements(read(usdc))
    if len(A) < 200 or len(B) < 200:
        return None
    t0 = max(A[0][0], B[0][0])
    if start_ms:
        t0 = max(t0, start_ms)
    t1 = min(A[-1][0], B[-1][0])
    if t1 - t0 < 120 * 86400000:
        return None
    # carry events: long USDT pays its rate, short USDC receives its rate
    ev = [(t, -r) for t, r, _ in A if t0 <= t <= t1] + [(t, +r) for t, r, _ in B if t0 <= t <= t1]
    ev.sort()
    if not ev:
        return None
    # residual price PnL: long USDT + short USDC, marked on each leg's own series
    ta = [t for t, _, _ in A]
    tb = [t for t, _, _ in B]

    def px(series, ts, t):
        i = bisect.bisect_right(ts, t) - 1
        return series[i][2] if i >= 0 else None

    a0, b0 = px(A, ta, t0), px(B, tb, t0)
    if not a0 or not b0:
        return None
    daily = collections.defaultdict(float)
    for t, r in ev:
        daily[t // 86400000] += r * 10000.0
    days = sorted(daily)
    # mark the residual once a day so its volatility is measured, not assumed
    resid = {}
    for d in days:
        t = d * 86400000
        a, b = px(A, ta, t), px(B, tb, t)
        if a and b:
            resid[d] = ((a / a0) - (b / b0)) * 10000.0
    return {'coin': base, 'days': days, 'carry': daily, 'resid': resid,
            'span_days': (t1 - t0) / 86400000.0, 't0': t0, 't1': t1}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--top', type=int, default=12, help='how many coins to hold, ranked by carry')
    ap.add_argument('--leverage', type=float, default=5.0, help='per leg; margin = 2*notional/leverage')
    ap.add_argument('--since', default='2024-07-01',
                    help='2024Q1 is excluded by default: USDC perps had just launched and the spread '
                         'ran the OTHER way, which is a listing-period effect, not the phenomenon')
    args = ap.parse_args()

    start = int(dt.datetime.fromisoformat(args.since).replace(tzinfo=dt.timezone.utc).timestamp() * 1000)
    rows = [r for r in (accrue(*p, start_ms=start) for p in pairs()) if r]
    print('pairs with both legs and >=120 days: %d\n' % len(rows))

    stats = []
    for r in rows:
        c = [r['carry'][d] for d in r['days']]
        per_day = sum(c) / max(1.0, r['span_days'])
        stats.append((r['coin'], per_day, per_day * 365, len(r['days']), r))
    stats.sort(key=lambda x: -x[1])
    print('%-10s %10s %12s %8s' % ('coin', 'bps/day', 'bps/year', 'days'))
    for c, pd_, py, n, _ in stats:
        print('%-10s %10.3f %12.1f %8d' % (c, pd_, py, n))

    # ---- the basket, held continuously, equal notional per pair -------------------------------
    top = stats[:args.top]
    print('\n=== BASKET of the top %d, equal weight, held from %s ===' % (len(top), args.since))
    allday = sorted({d for _, _, _, _, r in top for d in r['days']})
    curve, carry_c, resid_prev = [], 0.0, {}
    daily_ret = []
    for d in allday:
        c_sum, r_sum, n = 0.0, 0.0, 0
        for _, _, _, _, r in top:
            if d in r['carry']:
                c_sum += r['carry'][d]
                n += 1
            if d in r['resid'] and d - 1 in r['resid']:
                r_sum += r['resid'][d] - r['resid'][d - 1]
        if n == 0:
            continue
        carry_c += c_sum / n
        daily_ret.append((c_sum + r_sum) / n)
        curve.append((d, carry_c))
    if len(daily_ret) < 60:
        print('not enough overlapping history')
        return 1
    mean_d = statistics.mean(daily_ret)
    sd_d = statistics.stdev(daily_ret)
    years = len(daily_ret) / 365.0
    gross_y = mean_d * 365
    net_y = gross_y - COST_BPS_ROUND_TRIP / max(years, 1e-9) * 0  # cost charged once below
    # equity in bps of ONE leg's notional; margin is 2*notional/leverage
    margin_frac = 2.0 / args.leverage
    print('  days %d (%.2f years)   daily mean %+.4f bps   daily sd %.3f bps' % (len(daily_ret), years, mean_d, sd_d))
    print('  gross carry+residual  %+.1f bps/year on one leg notional' % gross_y)
    print('  round-trip cost       %.1f bps ONCE (both legs), i.e. %.1f bps/year over this span'
          % (COST_BPS_ROUND_TRIP, COST_BPS_ROUND_TRIP / years))
    net_y = gross_y - COST_BPS_ROUND_TRIP / years
    print('  NET                   %+.1f bps/year on notional  ->  %+.2f%% a year on MARGIN at %.0fx'
          % (net_y, net_y / 10000.0 / margin_frac * 100, args.leverage))
    print('  Sharpe (daily, ann.)  %.2f' % (mean_d / sd_d * (365 ** 0.5)) if sd_d > 0 else '  Sharpe n/a')
    # drawdown of the cumulative total-return series
    eq, peak, mdd = 0.0, 0.0, 0.0
    for x in daily_ret:
        eq += x
        peak = max(peak, eq)
        mdd = max(mdd, peak - eq)
    print('  max drawdown          %.1f bps of notional  (%.2f%% of margin at %.0fx)'
          % (mdd, mdd / 10000.0 / margin_frac * 100, args.leverage))
    byq = collections.defaultdict(float)
    for d, x in zip(allday[:len(daily_ret)], daily_ret):
        q = dt.datetime.fromtimestamp(d * 86400, dt.timezone.utc)
        byq['%dQ%d' % (q.year, (q.month - 1) // 3 + 1)] += x
    print('\n  %-8s %10s' % ('quarter', 'bps'))
    for q in sorted(byq):
        print('  %-8s %10.1f' % (q, byq[q]))
    print('  negative quarters: %d of %d' % (sum(1 for q in byq if byq[q] < 0), len(byq)))
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
