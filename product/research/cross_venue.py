"""Cross-venue perp-perp spread: Binance vs Bybit, both legs futures.

Why this structure specifically: the perp-spot basis works (+42.8 bps/trade, t=+7.19 short-perp-only,
realistic fees) but its spot leg is UNLEVERAGED and consumes 100% of the capital behind it, so on a
small account the whole trade is capped by the spot side -- the futures leverage buys almost nothing.
Perp-vs-perp keeps the same convergence logic while both legs sit on leveraged futures, so the same
equity supports far more notional. That is the only reason to prefer it.

TWO SCHEMA TRAPS, both of the exact class that produced three fabricated results earlier today:
  * bybit rows are  timestamp, open, high, low, close, volume        -> close is index 4
  * binance rows are openTime, closeTime, open, high, low, close, vol -> close is index 5
  * bybit is 4h, binance cached at 1h; a 4h bar opening at t closes at t+4h, so the binance bar that
    closes WITH it is the one opening at t+3h. Matching open times instead leaves the two closes 3h
    apart, which on an alt is enough drift to swamp the spread entirely.
Both are validated by sanity-checking the spread distribution before any backtest is believed: a real
cross-venue perp spread is single-digit to low-tens of bps. Anything in the hundreds is an artifact.
"""
from __future__ import annotations

import bisect
import csv
import math
import os
import statistics
from collections import defaultdict
from datetime import datetime, timezone

APEX = r'C:\APEX'
BYBIT = os.path.join(APEX, 'storage', 'bybit_kline_cache')
BINANCE = os.path.join(APEX, 'storage', 'kline_cache')
FUNDING = os.path.join(APEX, 'storage', 'funding_cache')
BYBIT_FUNDING = os.path.join(APEX, 'storage', 'bybit_funding_cache')

BAR = 4 * 3600 * 1000
HOUR = 3600 * 1000
H8 = 8 * 3600 * 1000

# Both legs are futures. Binance VIP0 maker 2bps; Bybit maker 2bps. Four fills per round trip.
COST_BPS = 4 * 2.0


def load_bybit():
    out = {}
    for fn in os.listdir(BYBIT):
        if not fn.endswith('_4h.csv'):
            continue
        ts, cl = [], []
        for line in open(os.path.join(BYBIT, fn), encoding='utf-8-sig'):
            p = line.strip().split(',')
            if len(p) < 5 or not p[0].isdigit():
                continue
            try:
                ts.append(int(p[0])); cl.append(float(p[4]))   # bybit close = index 4
            except ValueError:
                continue
        if len(ts) > 100:
            out[fn[:-7]] = dict(zip(ts, cl))
    return out


def load_binance():
    out = {}
    for fn in os.listdir(BINANCE):
        if not fn.endswith('_1h.csv'):
            continue
        d = {}
        for line in open(os.path.join(BINANCE, fn), encoding='utf-8-sig'):
            p = line.strip().split(',')
            if len(p) < 6:
                continue
            try:
                d[int(p[0])] = float(p[5])                      # binance close = index 5
            except ValueError:
                continue
        if len(d) > 100:
            out[fn[:-7]] = d
    return out


def sanity(bybit, binance, n=8):
    syms = sorted(set(bybit) & set(binance))[:n]
    print('%-14s %6s %9s %8s %8s' % ('symbol', 'n', 'medSpread', 'sd', 'p95|s|'))
    for s in syms:
        vals = []
        for t in sorted(bybit[s])[-800:]:
            b = bybit[s].get(t)
            a = binance[s].get(t + 3 * HOUR)     # close-time alignment
            if a and b and b > 0:
                vals.append((a - b) / b * 10000.0)
        if len(vals) < 50:
            continue
        srt = sorted(abs(v) for v in vals)
        print('%-14s %6d %+9.2f %8.2f %8.2f'
              % (s, len(vals), statistics.median(vals), statistics.stdev(vals), srt[int(len(srt) * 0.95)]))


def run(entry_z=3.0, exit_z=0.5, lookback=30, max_hold=42, cost=COST_BPS, min_bars=120):
    bybit, binance = load_bybit(), load_binance()
    syms = sorted(set(bybit) & set(binance))
    trades, per_q = [], defaultdict(list)

    for sym in syms:
        grid, spread = [], []
        for t in sorted(bybit[sym]):
            b = bybit[sym].get(t)
            a = binance[sym].get(t + 3 * HOUR)
            if a and b and b > 0:
                grid.append(t); spread.append((a - b) / b * 10000.0)
        if len(spread) < min_bars:
            continue

        i = lookback
        while i < len(spread) - 1:
            w = spread[i - lookback:i]
            mu = statistics.mean(w)
            sd = statistics.stdev(w) if len(w) > 1 else 0.0
            if sd <= 0:
                i += 1
                continue
            z = (spread[i] - mu) / sd
            if abs(z) < entry_z:
                i += 1
                continue
            # spread = binance - bybit. z>0 -> binance rich -> short binance / long bybit.
            short_binance = z > 0
            s0 = spread[i]
            ex = None
            for j in range(i + 1, min(i + 1 + max_hold, len(spread))):
                zj = (spread[j] - mu) / sd
                if (short_binance and zj <= exit_z) or ((not short_binance) and zj >= -exit_z):
                    ex = j
                    break
            if ex is None:
                ex = min(i + max_hold, len(spread) - 1)
            s1 = spread[ex]
            pnl = (s0 - s1) if short_binance else (s1 - s0)
            trades.append(pnl - cost)
            dt = datetime.fromtimestamp(grid[i] / 1000, timezone.utc)
            per_q[f'{dt.year}Q{(dt.month - 1) // 3 + 1}'].append(pnl - cost)
            i = ex + 1

    if len(trades) < 3:
        return {'n': len(trades)}
    m = statistics.mean(trades)
    se = statistics.stdev(trades) / math.sqrt(len(trades))
    cut = int(len(trades) * 0.67)
    q = {k: statistics.mean(v) for k, v in sorted(per_q.items())}
    srt = sorted(trades)
    return {
        'n': len(trades), 'mean': m, 'se': se, 't': m / se if se else float('nan'),
        'is': statistics.mean(trades[:cut]), 'oos': statistics.mean(trades[cut:]),
        'quarters': q, 'losingQ': sum(1 for v in q.values() if v < 0), 'totalQ': len(q),
        'worst5': statistics.mean(srt[:max(1, len(srt) // 20)]),
        'win': 100.0 * sum(1 for x in trades if x > 0) / len(trades),
    }


if __name__ == '__main__':
    from pairs import _refuse_unless_acknowledged
    _refuse_unless_acknowledged(
        'cross_venue.py -- Binance vs Bybit perp-perp spread',
        'DEAD. 0.0 bps (t=0.03) in the DEEP tier at realistic cost; 6 of 10 quarters negative and '
        '92% of the result from two quarters. Do NOT build the Bybit leg.',
        'edge-registry.md :: DEAD; cross_venue_dead_capacity_and_regime, 2026-08-06')
    by, bn = load_bybit(), load_binance()
    print('=== SANITY: is the cross-venue spread real? (single-digit/low-tens bps expected) ===')
    sanity(by, bn)
    print()
    print('=== CROSS-VENUE PERP SPREAD (both legs futures, leverage-efficient) ===')
    print('%-24s %7s %9s %9s %9s %8s %7s %7s %9s'
          % ('params', 'n', 'mean', 'IS', 'OOS', 't', 'win%', 'lossQ', 'worst5%'))
    for ez in (2.0, 2.5, 3.0, 4.0):
        r = run(entry_z=ez)
        if r.get('n', 0) < 3:
            print('%-24s n=%d' % (f'z>{ez}', r.get('n', 0)))
            continue
        print('%-24s %7d %+9.1f %+9.1f %+9.1f %+8.2f %6.1f%% %5d/%d %+9.1f'
              % (f'entry z>{ez}, exit z<0.5', r['n'], r['mean'], r['is'], r['oos'],
                 r['t'], r['win'], r['losingQ'], r['totalQ'], r['worst5']))
