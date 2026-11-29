"""Perp-spot BASIS trade -- entered on a WIDE basis, exited on convergence.

This is NOT the hypothesis tested on 2026-08-04 and found negative (-11.1 bps). That one held a
hedged pair for a fixed 48h regardless of what the basis was doing, which is a carry trade wearing a
hedge, not a basis trade. The actual basis trade is a convergence trade:

    enter  when |perp - spot| is unusually WIDE
    exit   when it converges (or on a time stop)

The price term cancels between the legs by construction, so what remains is the basis move plus
funding carry minus two-leg costs. Unlike the funding signal -- worth ~3.6 bps per print against
11 bps of round-trip cost -- a wide basis can be worth tens or hundreds of bps, which is the whole
reason this is worth testing after everything else failed on the cost floor.

Basis is measured in bps: (perp - spot) / spot * 10000.
Entry threshold is expressed as a rolling z-score so it adapts per symbol instead of assuming one
absolute width fits BTC and a microcap alike.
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
FD = os.path.join(APEX, 'storage', 'funding_cache')
SD = os.path.join(APEX, 'storage', 'spot_kline_cache')
KD = os.path.join(APEX, 'storage', 'kline_cache')

BAR = 4 * 3600 * 1000     # spot cache granularity
H8 = 8 * 3600 * 1000
# Two legs, each opened and closed as a maker: 4 x 2bps. Deliberately NOT optimistic -- if anything
# this understates, since one leg is spot (different fee schedule) and legging risk is unmodelled.
COST_BPS = 16.0


def load_spot():
    out = {}
    for fn in os.listdir(SD):
        if not fn.endswith('_4h.csv'):
            continue
        sym = fn[:-7]
        ts, cl = [], []
        for line in open(os.path.join(SD, fn), encoding='utf-8-sig'):
            p = line.strip().split(',')
            if len(p) < 6:
                continue
            try:
                # index 5 is CLOSE. Was index 4 (LOW) until 2026-08-05 -- comparing spot LOW against
                # perp CLOSE put a systematic +76..+154 bps bias into every basis figure, since low is
                # always <= close. Both legs must read the same field or the "spread" is an artifact.
                ts.append(int(p[0])); cl.append(float(p[5]))
            except ValueError:
                continue
        if len(ts) > 100:
            out[sym] = (ts, cl)
    return out


def load_perp():
    """Perp close from 1h klines, resampled onto the 4h spot grid."""
    out = {}
    for fn in os.listdir(KD):
        if not fn.endswith('_1h.csv'):
            continue
        sym = fn[:-7]
        ts, cl = [], []
        for line in open(os.path.join(KD, fn), encoding='utf-8-sig'):
            p = line.strip().split(',')
            if len(p) < 6:
                continue
            try:
                ts.append(int(p[0])); cl.append(float(p[5]))
            except ValueError:
                continue
        if len(ts) > 100:
            out[sym] = (ts, cl)
    return out


def load_funding():
    # Uses the shared row parser rather than its own (2026-08-06). The previous version read columns
    # 0 and 1 unconditionally inside a bare `except ValueError: continue` -- the identical bug that
    # made bench.py silently drop 513 of 605 funding symbols. storage/funding_cache holds three
    # incompatible layouts, so this engine's basis result (+42.8 bps, t=7.19) was computed on a
    # crippled universe too. A hypothesis must not bring its own loader; that is the whole reason
    # bench exists.
    from bench import Data as _Data
    out = {}
    for fn in os.listdir(FD):
        if not fn.endswith('.csv'):
            continue
        d = {}
        for row in csv.reader(open(os.path.join(FD, fn), encoding='utf-8-sig')):
            parsed = _Data._parse_funding_row(row)
            if parsed is None:
                continue
            t, rate, _px = parsed
            d[round(t / H8) * H8] = rate
        if d:
            out[fn[:-4]] = d
    return out


def at(series, t, tol=BAR):
    """Price at t, allowing a stale bar up to `tol` old. Fine for a single price; NOT fine for a
    spread between two venues -- see at_exact."""
    ts, cl = series
    i = bisect.bisect_right(ts, t) - 1
    return cl[i] if 0 <= i < len(cl) and (t - ts[i]) <= tol else None


def at_exact(series, t):
    """Price from the bar that opens EXACTLY at t, else None.

    Load-bearing for basis. The first version of this file used at() with a 4h tolerance on both
    legs, so a perp bar could be compared against a spot bar up to 4h older. On a volatile alt that
    is easily 100+ bps of pure price drift, and the resulting 'basis' had median +82..+202 bps with
    sd 100-350 -- against a real Binance perp-spot basis of single-digit to low-tens of bps. The
    convergence backtest on that series returned a 100% win rate with a POSITIVE worst-5% tail, which
    is the tell: it was measuring timestamp misalignment reverting to itself, not a tradeable spread.
    """
    ts, cl = series
    i = bisect.bisect_left(ts, t)
    return cl[i] if i < len(ts) and ts[i] == t else None


def run(entry_z=2.0, exit_z=0.5, lookback=30, max_hold_bars=42, cost=COST_BPS, verbose=True):
    """max_hold_bars=42 -> 7 days at 4h. Time stop so a never-converging basis cannot be held forever."""
    spot, perp, fund = load_spot(), load_perp(), load_funding()
    syms = sorted(set(spot) & set(perp) & set(fund))
    if verbose:
        print(f'symbols with perp+spot+funding: {len(syms)}')

    trades = []
    per_q = defaultdict(list)

    for sym in syms:
        sts, _ = spot[sym]
        # basis series on the spot grid
        grid, basis = [], []
        for t in sts:
            # CLOSE-TIME alignment, not open-time. A 4h spot bar opening at t closes at t+4h, while a
            # 1h perp bar opening at t closes at t+1h -- matching open times leaves the two closes 3h
            # apart, which on a volatile alt is enough drift to swamp the real spread. The perp bar
            # opening at t+3h is the one that closes together with the spot bar.
            # Effect of getting this right, on the same symbols: median basis went from +82..+202 bps
            # (sd 100-350) to -7..-12 bps (sd 12-26), i.e. from an artifact to a plausible spread.
            sp = at_exact(spot[sym], t)
            pp = at_exact(perp[sym], t + 3 * 3600 * 1000)
            if sp and pp and sp > 0:
                grid.append(t)
                basis.append((pp - sp) / sp * 10000.0)
        if len(basis) < lookback + 10:
            continue

        i = lookback
        while i < len(basis) - 1:
            window = basis[i - lookback:i]
            mu = statistics.mean(window)
            sd = statistics.stdev(window) if len(window) > 1 else 0.0
            if sd <= 0:
                i += 1
                continue
            z = (basis[i] - mu) / sd
            if abs(z) < entry_z:
                i += 1
                continue

            # Wide basis: perp rich (z>0) -> short perp / long spot, and vice versa.
            short_perp = z > 0
            t0, b0 = grid[i], basis[i]
            exit_idx = None
            for j in range(i + 1, min(i + 1 + max_hold_bars, len(basis))):
                zj = (basis[j] - mu) / sd
                if (short_perp and zj <= exit_z) or ((not short_perp) and zj >= -exit_z):
                    exit_idx = j
                    break
            if exit_idx is None:
                exit_idx = min(i + max_hold_bars, len(basis) - 1)

            t1, b1 = grid[exit_idx], basis[exit_idx]
            # Convergence pnl: a short-perp position gains when the basis falls.
            basis_pnl = (b0 - b1) if short_perp else (b1 - b0)
            # Funding accrued while the pair was held (short perp collects positive funding).
            carry = 0.0
            for tk in range(((t0 // H8) + 1) * H8, t1 + 1, H8):
                r = fund[sym].get(tk)
                if r is not None:
                    carry += r * (1 if short_perp else -1) * 10000.0
            net = basis_pnl + carry - cost
            trades.append(net)
            d = datetime.fromtimestamp(t0 / 1000, timezone.utc)
            per_q[f'{d.year}Q{(d.month - 1) // 3 + 1}'].append(net)
            i = exit_idx + 1   # non-overlapping by construction

    if len(trades) < 3:
        return {'n': len(trades)}
    m = statistics.mean(trades)
    sd = statistics.stdev(trades)
    se = sd / math.sqrt(len(trades))
    cut = int(len(trades) * 0.67)
    q = {k: statistics.mean(v) for k, v in sorted(per_q.items())}
    srt = sorted(trades)
    return {
        'n': len(trades), 'mean': m, 'se': se, 't': m / se if se else float('nan'),
        'is': statistics.mean(trades[:cut]), 'oos': statistics.mean(trades[cut:]),
        'quarters': q, 'losingQ': sum(1 for v in q.values() if v < 0), 'totalQ': len(q),
        'worst5': statistics.mean(srt[:max(1, len(srt) // 20)]),
        'winrate': 100.0 * sum(1 for x in trades if x > 0) / len(trades),
    }


if __name__ == '__main__':
    from pairs import _refuse_unless_acknowledged
    _refuse_unless_acknowledged(
        'basis_trade.py -- perp-spot basis convergence',
        'CAPITAL-GATED, not dead. Re-measured on the full universe at +16.2 bps (t=4.77), not the '
        '+42.8 (t=7.19) this file was written against. Real, but too small for an unleveraged spot '
        'leg at $290 -- the spot side consumes 100% of the capital behind it.',
        'basis_carry_downgraded_2026_08_06; cash_and_carry_no_spot_leg -- no spot infrastructure exists')
    print('=== PERP-SPOT BASIS CONVERGENCE TRADE ===')
    print('%-28s %6s %9s %9s %9s %7s %7s %8s %10s'
          % ('params', 'n', 'mean', 'IS', 'OOS', 't', 'win%', 'lossQ', 'worst5%'))
    for ez, xz in [(2.0, 0.5), (2.0, 0.0), (2.5, 0.5), (3.0, 0.5), (1.5, 0.5)]:
        r = run(entry_z=ez, exit_z=xz, verbose=False)
        if r.get('n', 0) < 3:
            print('%-28s n=%d (too few)' % (f'z>{ez} exit z<{xz}', r.get('n', 0)))
            continue
        print('%-28s %6d %+9.1f %+9.1f %+9.1f %+7.2f %6.1f%% %5d/%d %+10.1f'
              % (f'entry z>{ez}, exit z<{xz}', r['n'], r['mean'], r['is'], r['oos'],
                 r['t'], r['winrate'], r['losingQ'], r['totalQ'], r['worst5']))
