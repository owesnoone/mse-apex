"""Exploratory read on order flow. Deliberately does NOT log trials.

WHY NOT JUST RUN THE SEARCH. The microstructure sample is 25 symbols x 45 days -- about 135 eight-hour
periods per symbol, one market regime. Two things follow:

  * The multiple-testing bar is already 3.66 and rises with every trial. At ~135 rebalances the
    standard error is large enough that only an effect above roughly 90 bps per rebalance could
    clear it. Spending 100+ trials on a sample that cannot produce a passing result raises the bar
    for every future search and buys nothing.
  * Quarter decomposition is impossible on 45 days. That is the check that killed thr=4 this morning
    (70% of its result came from one quarter) and killed momentum's second incarnation before that.
    A "discovery" here could not be subjected to the test that matters most.

So this asks the cheaper question first: does order flow have ANY monotonic relationship with forward
returns? If yes, download more history and test properly. If no, stop and save both the download and
the trials. Exploration and testing are different activities and must not be billed to the same
budget.

Feature: aggressive-buy share over the 8h preceding each funding print.
    buy_notional / (buy_notional + sell_notional)
    isBuyerMaker=true means the AGGRESSOR was a seller -- inverting that inverts every conclusion.

Run:  python explore_orderflow.py
"""
from __future__ import annotations

import glob
import os
import statistics
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import APEX, Bench, Data, H8   # noqa: E402

MICRO = os.path.join(APEX, 'storage', 'micro_aggtrades_1m')
HOLD = 6            # 48h, the live hold
STOP = 1600.0


def load_micro():
    out = {}
    for f in glob.glob(os.path.join(MICRO, '*.csv')):
        sym = os.path.basename(f).replace('_1m.csv', '')
        rows = []
        with open(f, encoding='utf-8') as fh:
            for line in fh:
                p = line.strip().split(',')
                if len(p) < 5 or not p[0].isdigit():
                    continue
                try:
                    rows.append((int(p[0]), float(p[1]), float(p[2])))   # t, buy$, sell$
                except ValueError:
                    continue
        if rows:
            rows.sort()
            out[sym] = rows
    return out


def buy_share(rows, t_end, window_ms=H8):
    """Aggressive-buy share of notional over the window ending at t_end."""
    lo = t_end - window_ms
    b = s = 0.0
    for t, bn, sn in rows:
        if t < lo:
            continue
        if t >= t_end:
            break
        b += bn
        s += sn
    tot = b + s
    return (b / tot) if tot > 0 else None


def main():
    micro = load_micro()
    print('microstructure symbols: %d' % len(micro))
    data = Data()
    bench = Bench(data)

    usable = [s for s in micro if s in data.funding]
    print('of those, present in the funding universe: %d' % len(usable))
    if not usable:
        raise SystemExit('no overlap')

    span_lo = min(micro[s][0][0] for s in usable)
    span_hi = max(micro[s][-1][0] for s in usable)
    print('window: %.0f days' % ((span_hi - span_lo) / 86400000.0))

    pairs = []          # (buy_share, forward net bps)
    for sym in usable:
        rows = micro[sym]
        for t in data.times:
            if t < span_lo + H8 or t + HOLD * H8 > span_hi:
                continue
            bs = buy_share(rows, t)
            if bs is None:
                continue
            r = bench._trade(sym, t, 1, HOLD, STOP, True)     # LONG leg, sign handled below
            if r is None:
                continue
            pairs.append((bs, r[0]))

    print('observations: %d' % len(pairs))
    if len(pairs) < 200:
        print('too few to read anything. Stop here rather than squinting at noise.')
        return

    pairs.sort()
    n = len(pairs)
    print('\nforward 48h LONG return by aggressive-buy-share quintile:')
    print('%-8s %-16s %10s %10s' % ('quintile', 'buy-share range', 'n', 'mean bps'))
    means = []
    for q in range(5):
        lo, hi = q * n // 5, (q + 1) * n // 5
        chunk = pairs[lo:hi]
        m = statistics.mean(x[1] for x in chunk)
        means.append(m)
        print('%-8d %.3f - %.3f %10d %+10.1f'
              % (q + 1, chunk[0][0], chunk[-1][0], len(chunk), m))

    spread = means[-1] - means[0]
    monotonic = all(means[i] <= means[i + 1] for i in range(4)) or \
                all(means[i] >= means[i + 1] for i in range(4))
    print('\ntop-minus-bottom quintile: %+.1f bps' % spread)
    print('monotonic across quintiles: %s' % monotonic)

    print('\nVERDICT')
    if abs(spread) < 40:
        print('  Spread is smaller than the round trip it would cost to trade. Nothing here worth')
        print('  downloading more history for. This closes order flow at this horizon.')
    elif not monotonic:
        print('  A spread exists but is not monotonic, so it is more likely a tail artifact than a')
        print('  signal. Not worth trials without a mechanism that explains the shape.')
    else:
        print('  Monotonic and larger than cost. WORTH downloading 12+ months and testing properly.')
        print('  Do NOT act on this run: 45 days is one regime and cannot be quarter-decomposed,')
        print('  which is the check that has killed every previous candidate here.')


if __name__ == '__main__':
    main()
