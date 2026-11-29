"""Account-level test of premium_vs_funding -- the one candidate the screen wrongly rejected.

WHY THIS EXISTS. explore_basis_flow.py screened seven features and rejected all seven. One of the
rejections was wrong, and the way it was wrong is worth more than the candidate.

The screen judged candidates against ABSOLUTE thresholds: t >= 3.66 (the current deflated bar), fewer
than 40% of the result from any one quarter, and quarter signs agreeing on all but two. Then the same
screen was pointed at the LIVE EDGE, which fails all three:

                        spread bps      t     quarters agreeing   top quarter
    live edge             +164.7      3.15         8/12              54%  (2025Q3)
    premium_vs_funding     +31.7      5.96         7/10              22%  (2025Q4)

The live edge was approved at a bar of 2.98, when ~20 trials had been logged; the bar is 3.66 today
because more have been spent since. That does not retroactively invalidate it -- but it does mean the
deployed edge would not clear today's bar, and rejecting a candidate for failing a standard the
incumbent also fails is not rigour, it is an accident of which one was measured first.

On every robustness dimension premium_vs_funding is the BETTER of the two. It is smaller, and smaller
is the one thing it is.

WHAT THE FEATURE IS. Binance derives the funding rate from the premium index: an interest-adjusted,
CLAMPED average over the interval. This feature is the realised mean premium minus the rate that
actually printed. It is non-zero exactly where the derivation loses information -- the clamp, the
interest term, and the sampling. A large positive value means the market wanted to pay more to be
long than the mechanism was willing to print.

That is why it is not simply funding again, and the +0.45 return correlation says the same thing:
overlapping, not duplicate.

WHAT THIS SCRIPT DOES, in the order that has repeatedly proven to be the right one:
    1. account-level simulation on the LIVE structure -- 12 slots, 48h holds, notional-neutral,
       min-notional enforced. Per-rebalance figures have flattered every candidate this project has
       ever looked at, because they ignore that slots are the binding constraint.
    2. equity-curve correlation against the live edge, which is the question that decides whether
       this is a second edge or a second way to hold the first one
    3. full-history quarter decomposition, run LAST and on the thing actually traded

Run:  python explore_premium_clamp.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bench as B                                                      # noqa: E402
from bench import (Bench, Capacity, CostModel, Data, H8, PremiumData,   # noqa: E402
                   funding_signal, tradeable_universe)

HOLD = 6
STOP = 1600.0
TOP_FRACTION = 0.2          # top and bottom quintile, matching the screen that produced the candidate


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


def premium_vs_funding(prem, data, sym, t):
    """Realised mean premium over the interval minus the funding rate printed for it, in bps."""
    f = data.funding.get(sym, {}).get(t)
    if not f:
        return None
    w = prem.window(sym, t, 8)
    if len(w) < 8:
        return None
    return (statistics.mean(w) - f[0]) * 10000.0


def make_cross_sectional_signal(prem, universe):
    """+1 for the top quintile of the feature, -1 for the bottom, 0 otherwise.

    Cross-sectional and therefore RANK-based, unlike the live edge's absolute threshold. That matters
    for capacity: a rank signal always produces candidates, where an absolute threshold produces none
    in a quiet regime. It also means the book is neutral by construction rather than by a limit.
    """
    cache: dict[int, dict[str, int]] = {}

    def signal(data, sym, t):
        if t not in cache:
            rows = []
            for s in universe:
                v = premium_vs_funding(prem, data, s, t)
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

    return signal


def simulate(data, bench, cap, signal, risk_pct=6.0, max_concurrent=12, start_equity=283.0,
             net_limit_pct=20.0, min_notional=5.0, strength=None):
    """DELEGATES to portfolio_sim. The local copy below is dead and kept only as provenance.

    It was written as a deliberate copy because portfolio_sim ranked candidates by |funding| and this
    file must rank by its own feature -- ranking being the part under test, borrowing the incumbent's
    would have tested nothing. That reason was real and it EXPIRED on 2026-08-07, when
    `strength_override` was added to portfolio_sim for exactly this case.

    The copy then quietly became the liability the original comment was guarding against. It received
    none of the 2026-08-14/15 corrections -- the price series chosen by coverage of the trade window,
    neutrality applied by SIZING rather than by dropping names, the universe going from 80 symbols to
    742, the counting of trades the model cannot price -- so it would answer by the rules of early
    August in the same format as a current result.

    Two behaviours change by delegating, both toward the live system rather than away from it:
    max_concurrent 12 -> the deployed 16, and the universe from the 80-symbol DEEP tier to what the
    account actually trades. Anyone re-running this file gets numbers that are not comparable to the
    ones in its own git history, which is correct: the old ones described a book nobody held.
    """
    import portfolio_sim as _P
    return _P.simulate(
        data=data,
        thr=THR if 'THR' in globals() else 2.0,
        hold=HOLD,
        stop=STOP,
        max_concurrent=16,
        risk_pct=risk_pct,
        net_limit_pct=net_limit_pct,
        min_notional=min_notional,
        start_equity=start_equity,
        signal_override=signal,
        strength_override=strength,
    )


def _simulate_local_DEAD(data, bench, cap, signal, risk_pct=6.0, max_concurrent=12,
                         start_equity=283.0, net_limit_pct=20.0, min_notional=5.0, strength=None):
    """Superseded copy, retained as provenance only. Do not call: see simulate() above."""
    universe = tradeable_universe(data, cap, 'DEEP')
    equity = start_equity
    open_pos, curve = [], []
    peak = equity
    max_dd = 0.0
    blocked = 0

    for t0 in data.times:
        if t0 + HOLD * H8 > data.times[-1]:
            break
        still = []
        for p in open_pos:
            if p['exit_t'] <= t0:
                equity += p['notional'] * p['net_bps'] / 10000.0
            else:
                still.append(p)
        open_pos = still

        free = max_concurrent - len(open_pos)
        if free > 0:
            held = {p['symbol'] for p in open_pos}
            cands = []
            for sym in universe:
                if sym in held:
                    continue
                s = signal(data, sym, t0)
                if s == 0:
                    continue
                r = bench._trade(sym, t0, s, HOLD, STOP, True)
                if r is None:
                    continue
                rank = abs(strength(data, sym, t0)) if strength else 0.0
                cands.append((rank, sym, s, r[0]))
            cands.sort(reverse=True)
            longN = sum(p['notional'] for p in open_pos if p['side'] > 0)
            shortN = sum(p['notional'] for p in open_pos if p['side'] < 0)
            per_pos = equity * risk_pct / 100.0
            if per_pos < min_notional:
                blocked += free
                cands = []
            for _, sym, side, net_bps in cands[:free]:
                projL = longN + (per_pos if side > 0 else 0.0)
                projS = shortN + (per_pos if side < 0 else 0.0)
                gross = projL + projS
                if gross > 0 and abs(projL - projS) * 100.0 / gross > net_limit_pct and open_pos:
                    continue
                open_pos.append({'symbol': sym, 'side': side, 'entry_t': t0,
                                 'exit_t': t0 + HOLD * H8, 'notional': per_pos, 'net_bps': net_bps})
                if side > 0:
                    longN += per_pos
                else:
                    shortN += per_pos

        curve.append((t0, equity))
        peak = max(peak, equity)
        if peak > 0:
            max_dd = max(max_dd, (peak - equity) / peak * 100.0)

    if len(curve) < 10:
        return None
    eq = [e for _, e in curve]
    rets = [(eq[i] / eq[i - 1] - 1.0) for i in range(1, len(eq)) if eq[i - 1] > 0]
    years = (curve[-1][0] - curve[0][0]) / (365.25 * 86400000.0)
    cagr = ((eq[-1] / eq[0]) ** (1 / years) - 1) * 100 if years > 0 and eq[-1] > 0 else -100.0
    sd = statistics.stdev(rets) if len(rets) > 1 else 0.0
    sharpe = (statistics.mean(rets) / sd * math.sqrt(3 * 365)) if sd > 0 else 0.0

    byq = defaultdict(float)
    for (t, _), r in zip(curve[1:], rets):
        byq[quarter(t)] += r * 100
    return {'cagr': cagr, 'sharpe': sharpe, 'max_dd': max_dd, 'final': eq[-1], 'start': eq[0],
            'curve': curve, 'rets': rets, 'quarters': dict(byq), 'blocked': blocked}


def report(name, r):
    print('\n-- %s --' % name)
    print('   CAGR %+7.1f%%   Sharpe %5.2f   maxDD %5.1f%%   %.2f -> %.2f'
          % (r['cagr'], r['sharpe'], r['max_dd'], r['start'], r['final']))
    qs = sorted(r['quarters'].items())
    pos = sum(1 for _, v in qs if v > 0)
    tot = sum(abs(v) for _, v in qs) or 1.0
    top = max(qs, key=lambda kv: abs(kv[1]))
    print('   quarters positive %d/%d   largest %s = %.0f%% of total absolute move'
          % (pos, len(qs), top[0], abs(top[1]) / tot * 100))
    print('   ' + '  '.join('%s %+.0f%%' % (q, v) for q, v in qs))


def main():
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    prem = PremiumData()
    CostModel.load_calibration(stop_bps=STOP, verbose=True)
    universe = tradeable_universe(data, cap, 'DEEP')
    print('tradeable DEEP universe: %d symbols\n' % len(universe))

    live_sig = funding_signal(2.0, invert=True)

    def live_strength(d, sym, t):
        f = d.funding.get(sym, {}).get(t)
        return abs(f[0]) if f else 0.0

    cand_sig = make_cross_sectional_signal(prem, universe)

    def cand_strength(d, sym, t):
        v = premium_vs_funding(prem, d, sym, t)
        return abs(v) if v is not None else 0.0

    print('simulating the LIVE edge on the live structure...')
    live = simulate(data, bench, cap, live_sig, strength=live_strength)
    print('simulating premium_vs_funding on the SAME structure...')
    cand = simulate(data, bench, cap, cand_sig, strength=cand_strength)

    if not live or not cand:
        print('insufficient data')
        return

    report('LIVE  funding_momentum_neutral (thr 2 / 48h / stop 1600 / 12 slots / 6% risk)', live)
    report('CAND  premium_vs_funding (quintile long-short, same structure)', cand)

    # ---- the question that decides everything ---------------------------------------------------
    shared_t = {t for t, _ in live['curve']} & {t for t, _ in cand['curve']}
    lmap = dict(zip([t for t, _ in live['curve']][1:], live['rets']))
    cmap = dict(zip([t for t, _ in cand['curve']][1:], cand['rets']))
    ts = sorted(shared_t & set(lmap) & set(cmap))
    corr = pearson([lmap[t] for t in ts], [cmap[t] for t in ts])
    print('\n=== RETURN CORRELATION of the two ACCOUNT curves: %+.2f  (n=%d) ===' % (corr, len(ts)))

    # A 50/50 blend is the honest test of whether holding both beats holding the better one alone.
    blend = [0.5 * lmap[t] + 0.5 * cmap[t] for t in ts]
    bsd = statistics.stdev(blend) if len(blend) > 1 else 0.0
    bsharpe = (statistics.mean(blend) / bsd * math.sqrt(3 * 365)) if bsd > 0 else 0.0
    print('50/50 blend Sharpe %5.2f   vs live alone %5.2f   vs candidate alone %5.2f'
          % (bsharpe, live['sharpe'], cand['sharpe']))

    print('\n--- READ THIS BEFORE ACTING ---')
    if corr > 0.5:
        print('Account curves correlate %+.2f. Whatever the per-rebalance numbers said, at the level'
              % corr)
        print('that matters this is the same exposure. Not a second edge.')
    elif cand['sharpe'] < 0.5:
        print('Uncorrelated but not worth holding on its own terms.')
    else:
        print('Uncorrelated at account level AND standalone-viable. This is the first candidate all')
        print('month to reach the point where a formal run at the deflated bar is justified. It has')
        print('NOT yet been run at that bar, no trial has been spent, and nothing should be deployed')
        print('on the strength of this script.')


if __name__ == '__main__':
    main()
