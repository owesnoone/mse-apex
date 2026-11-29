"""Cross-sectional pairs on Binance perps -- long one, short another, both futures.

Why this structure for THIS account: it is the only market-neutral shape that needs nothing new.
Both legs are Binance USDT-M perps, so both are leveraged and no spot capital is tied up (which is
what makes the perp-spot basis useless on a small account) and no second venue is required (which is
what makes the cross-venue spread a multi-day build). Same mechanical risk cancellation, zero new
infrastructure.

Signal: two symbols whose log-price ratio has been stable diverges beyond `entry_z` of its own
rolling history -> short the rich one, long the cheap one, exit when the ratio reverts.

Pairs are selected on a TRAINING window and traded only on data AFTER it. Selecting pairs on the
same data you measure on is the single easiest way to manufacture a fake edge here -- with ~290
symbols there are ~42,000 possible pairs, so some will look co-integrated by pure chance.
"""
from __future__ import annotations

import math
import os
import statistics
from collections import defaultdict
from datetime import datetime, timezone

APEX = r'C:\APEX'
KD = os.path.join(APEX, 'storage', 'kline_cache')
HOUR = 3600 * 1000

# Both legs Binance perps: maker 2bps, 4 fills per round trip.
COST_BPS = 4 * 2.0


def load_closes(min_bars=2000):
    out = {}
    for fn in os.listdir(KD):
        if not fn.endswith('_1h.csv'):
            continue
        ts, cl = [], []
        for line in open(os.path.join(KD, fn), encoding='utf-8-sig'):
            p = line.strip().split(',')
            if len(p) < 6:
                continue
            try:
                t = int(p[0]); c = float(p[5])
            except ValueError:
                continue
            if c > 0:
                ts.append(t); cl.append(c)
        if len(ts) >= min_bars:
            out[fn[:-7]] = (ts, cl)
    return out


def aligned(a, b):
    """Common timestamps of two symbols, as parallel log-price lists."""
    ta, ca = a
    tb, cb = b
    mb = dict(zip(tb, cb))
    t, la, lb = [], [], []
    for tt, cc in zip(ta, ca):
        o = mb.get(tt)
        if o and o > 0 and cc > 0:
            t.append(tt); la.append(math.log(cc)); lb.append(math.log(o))
    return t, la, lb


def select_pairs(closes, train_bars=1500, top_n=40, min_overlap=1800):
    """Rank pairs by how tightly their log-ratio held together IN THE TRAINING WINDOW only."""
    syms = sorted(closes)
    scored = []
    for i in range(len(syms)):
        for j in range(i + 1, len(syms)):
            t, la, lb = aligned(closes[syms[i]], closes[syms[j]])
            if len(t) < min_overlap:
                continue
            r = [x - y for x, y in zip(la[:train_bars], lb[:train_bars])]
            if len(r) < train_bars // 2:
                continue
            sd = statistics.stdev(r)
            if sd <= 0:
                continue
            # stationarity proxy: how strongly the ratio pulls back toward its own mean.
            mu = statistics.mean(r)
            dev = [r[k] - mu for k in range(len(r))]
            num = sum(dev[k] * (dev[k + 1] - dev[k]) for k in range(len(dev) - 1))
            den = sum(d * d for d in dev)
            if den <= 0:
                continue
            pull = -num / den          # >0 means mean-reverting; larger is tighter
            if pull <= 0:
                continue
            scored.append((pull, syms[i], syms[j]))
    scored.sort(reverse=True)
    return scored[:top_n]


def run(closes, pairs, train_bars=1500, entry_z=2.0, exit_z=0.3, lookback=200,
        max_hold=96, cost=COST_BPS):
    trades, per_q = [], defaultdict(list)
    for _, s1, s2 in pairs:
        t, la, lb = aligned(closes[s1], closes[s2])
        ratio = [x - y for x, y in zip(la, lb)]
        i = max(train_bars, lookback)          # trade only AFTER the selection window
        while i < len(ratio) - 1:
            w = ratio[i - lookback:i]
            mu = statistics.mean(w)
            sd = statistics.stdev(w) if len(w) > 1 else 0.0
            if sd <= 0:
                i += 1
                continue
            z = (ratio[i] - mu) / sd
            if abs(z) < entry_z:
                i += 1
                continue
            short_first = z > 0            # s1 rich relative to s2
            r0 = ratio[i]
            ex = None
            for j in range(i + 1, min(i + 1 + max_hold, len(ratio))):
                zj = (ratio[j] - mu) / sd
                if (short_first and zj <= exit_z) or ((not short_first) and zj >= -exit_z):
                    ex = j
                    break
            if ex is None:
                ex = min(i + max_hold, len(ratio) - 1)
            move = (r0 - ratio[ex]) if short_first else (ratio[ex] - r0)
            trades.append(move * 10000.0 - cost)
            dt = datetime.fromtimestamp(t[i] / 1000, timezone.utc)
            per_q[f'{dt.year}Q{(dt.month - 1) // 3 + 1}'].append(move * 10000.0 - cost)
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


def _refuse_unless_acknowledged(name: str, verdict: str, evidence: str) -> None:
    """A closed hypothesis whose engine still runs is a trap, not an archive.

    This file carries its OWN data loading and its OWN simulation -- it never touches bench.py. So it
    did not receive any of the corrections of 2026-08-14/15: the price series chosen by coverage of
    the trade window, neutrality applied by SIZING instead of dropping names, the universe going from
    80 symbols to 742, or the counting of trades the model cannot price. Run it today and it answers
    by the rules of 2026-08-07, in the same confident format as a current result.

    Kept rather than deleted because the reasoning is worth reading and the verdict was expensive.
    Made to refuse rather than merely warn, because a warning scrolls past.
    """
    import sys as _sys
    if '--i-know-this-is-historical' in _sys.argv:
        return
    print('=' * 92)
    print('REFUSING TO RUN -- %s' % name)
    print('=' * 92)
    print('VERDICT: %s' % verdict)
    print('EVIDENCE: %s' % evidence)
    print()
    print('This script carries its own data loading and its own simulation. It does NOT use bench.py,')
    print('so it has none of the 2026-08-14/15 corrections -- coverage-based price series, neutrality')
    print('by sizing, the 742-symbol universe, unpriceable-trade counting. Its numbers would look')
    print('current and would not be.')
    print()
    print('Re-open the question properly: port the structure onto bench.py / portfolio_sim.py, where')
    print('every correction applies and every look is logged as a trial.')
    print('To run it anyway, as history: --i-know-this-is-historical')
    raise SystemExit(2)


if __name__ == '__main__':
    _refuse_unless_acknowledged(
        'pairs.py -- cross-sectional pairs on Binance perps',
        'DEAD. Pairs do not survive out of sample net of cost.',
        'measured-surface.md and edge-registry.md :: DEAD; binance_futures_only_space_exhausted')
    print('loading 1h closes ...')
    closes = load_closes()
    print(f'  symbols with >=2000 bars: {len(closes)}')
    print('selecting pairs on the TRAINING window only ...')
    pairs = select_pairs(closes)
    print(f'  selected {len(pairs)} pairs; strongest: '
          + ', '.join(f'{a}/{b}' for _, a, b in pairs[:5]))
    print()
    print('=== PAIRS (traded only on data AFTER the selection window) ===')
    print('%-22s %7s %9s %9s %9s %8s %7s %7s %9s'
          % ('params', 'n', 'mean', 'IS', 'OOS', 't', 'win%', 'lossQ', 'worst5%'))
    for ez in (1.5, 2.0, 2.5, 3.0):
        r = run(closes, pairs, entry_z=ez)
        if r.get('n', 0) < 3:
            print('%-22s n=%d' % (f'z>{ez}', r.get('n', 0)))
            continue
        print('%-22s %7d %+9.1f %+9.1f %+9.1f %+8.2f %6.1f%% %5d/%d %+9.1f'
              % (f'entry z>{ez}', r['n'], r['mean'], r['is'], r['oos'], r['t'],
                 r['win'], r['losingQ'], r['totalQ'], r['worst5']))
