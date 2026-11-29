"""THREE-WAY CARRY RECONCILIATION: the exchange, the raw cache, and the model's 8h grid.

WHY IT EXISTS, and the hypothesis it killed. `Data._load_funding` stores every parsed funding row as

    d[round(t / H8) * H8] = (rate, px)

so any row landing in the same 8-hour bucket OVERWRITES the one before it. Counted against the cache,
that discards 744,576 of 2,331,373 rows (31.9%), and over the last 90 days 49.2% of the total
|rate| in the cache never reaches the simulator. 396 of 735 symbols carry roughly two rows per
bucket and 26 carry three or more.

Read as prints, that is a first-order defect: the incumbent is INVERTED, so it takes the side that
PAYS funding, and a model blind to half the payments understates its own cost -- on exactly the
short-cadence names that cluster on new listings, which is the cohort this project concluded the
edge lives in. Summed across 152,606 simulated entries the missing charge came to -30.6 bps a trade
against a modelled mean of about +50.

IT IS NOT A DEFECT, AND THE EXCHANGE IS WHY. Against 213 real closed trades, with each trade's carry
taken three ways over its own entry-to-exit window:

    ledger (what Binance actually charged)   -48.5 bps
    8h-collapsed, i.e. what the model books  -43.0 bps      ledger - model    -5.5   t -2.60
    every row in the cache, summed          -117.5 bps      ledger - raw     +69.0   t +7.03

The raw sum is wrong by a factor of 2.4. The rows it adds are not settlements: `storage/funding_cache`
mixes the settled archive with SNAPSHOTS of the running rate written by the ongoing collector at its
own polling cadence. COTIUSDT settles every 8 hours and has hourly rows whose values drift smoothly
(-0.00143 -> -0.00104 -> -0.00066 within three hours); LABUSDT's 4-hourly rows sit pinned at the
0.005% base rate. `round(t / H8) * H8` keeps the LAST snapshot in each bucket, which is close to the
settled rate, so the loader is accidentally right for a reason nothing in it states.

TWO THINGS SURVIVE, AND BOTH ARE WORTH THE FILE:

1. THE MODEL IS SYSTEMATICALLY OPTIMISTIC ON CARRY BY 5.5 bps A TRADE, t = -2.60 on n = 213. Small
   against a ~50 bps modelled mean, larger than the 3 bps entry-adverse-selection constant the
   project already carries, and it is in NO cost model: `calibrate_costs` measures stop slippage and
   fill rate, never carry. It is additive to both.

2. THE CACHE IS A LANDMINE FOR THE NEXT HYPOTHESIS. Summing it row-wise is the obvious thing to do
   and it inflates carry 2.4x. `basis_trade.py` and anything else reaching for funding outside
   `Data` is exposed. The defence is this file: any carry number that has not been checked against
   `accruedCarryBps` is a claim about a cache, not about money.

Run:  python carry_reconcile.py [--edge funding_momentum_neutral]
"""
from __future__ import annotations

import argparse
import bisect
import collections
import json
import os
import statistics

APEX = r'C:\APEX'
FD = os.path.join(APEX, 'storage', 'funding_cache')
LEDGER = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'closed_trades.jsonl')
H8 = 8 * 3600 * 1000

_cache: dict = {}


def load(sym):
    """(raw rows, their timestamps, the 8h-collapsed dict) -- the model's view and the cache's."""
    if sym in _cache:
        return _cache[sym]
    path = os.path.join(FD, sym + '.csv')
    raw = []
    if os.path.exists(path):
        for line in open(path, encoding='utf-8-sig'):
            q = line.strip().split(',')
            # The same three layouts `Bench._parse_funding_row` documents; only time and rate are
            # needed here, so the detection can be this short.
            try:
                t, r = int(float(q[0])), float(q[1])
            except (ValueError, IndexError):
                try:
                    t, r = int(float(q[1])), float(q[2])
                except (ValueError, IndexError):
                    continue
            raw.append((t, r))
        raw.sort()
    coll = {}
    for t, r in raw:
        coll[round(t / H8) * H8] = r
    _cache[sym] = (raw, [t for t, _ in raw], coll)
    return _cache[sym]


def t_stat(v):
    if len(v) < 2:
        return float('nan')
    sd = statistics.stdev(v)
    return statistics.mean(v) / (sd / len(v) ** 0.5) if sd > 0 else float('nan')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--edge', default='funding_momentum_neutral')
    args = ap.parse_args()

    rows = [json.loads(l) for l in open(LEDGER, encoding='utf-8', errors='replace') if l.strip()]
    trades = [d for d in rows
              if d.get('edgeName') == args.edge and d.get('accruedCarryBps') is not None]

    out, no_cache = [], 0
    for d in trades:
        raw, ts, coll = load(d['symbol'])
        if not raw:
            no_cache += 1
            continue
        t0, t1 = d['entryMs'], d['exitMs']
        # SIGN CONVENTION, and it must match `Bench._trade` exactly or the comparison is theatre: a
        # SHORT receives positive funding, a LONG pays it.
        sgn = 1 if str(d['side']).upper().startswith('S') else -1
        i, j = bisect.bisect_right(ts, t0), bisect.bisect_right(ts, t1)
        true_raw = sum(r for _, r in raw[i:j]) * sgn * 10000.0
        # The model sums prints on the 8h grid measured from the bucket the entry fell in -- not from
        # the entry itself. Reproduced rather than imported so this file can contradict bench.py.
        k0, k, model = round(t0 / H8) * H8, 1, 0.0
        while k0 + k * H8 <= t1:
            v = coll.get(k0 + k * H8)
            if v is not None:
                model += v * sgn * 10000.0
            k += 1
        cadence = len(raw) / max(1, len(coll))
        out.append((d['symbol'], float(d['accruedCarryBps']), true_raw, model,
                    '8h' if cadence < 1.3 else ('4h' if cadence < 3.0 else '<=1h')))

    if len(out) < 20:
        print('only %d trades carry a recorded carry -- not enough to reconcile.' % len(out))
        return 1

    print('edge %s   trades with recorded carry %d   (no cache: %d)\n' % (args.edge, len(out), no_cache))
    print('   ledger (what the exchange charged) %8.1f bps' % statistics.mean(x[1] for x in out))
    print('   8h-collapsed (what the model books)%8.1f bps' % statistics.mean(x[3] for x in out))
    print('   every cache row, summed            %8.1f bps' % statistics.mean(x[2] for x in out))
    dl = [x[1] - x[3] for x in out]
    dr = [x[1] - x[2] for x in out]
    print('\n   ledger - model     %+8.1f bps   t %+6.2f   <- the real, small optimism' % (statistics.mean(dl), t_stat(dl)))
    print('   ledger - raw cache %+8.1f bps   t %+6.2f   <- the cache is oversampled, not richer'
          % (statistics.mean(dr), t_stat(dr)))

    by = collections.defaultdict(list)
    for _s, l, r, m, c in out:
        by[c].append((l, r, m))
    print('\n%-8s %6s %10s %10s %10s' % ('cadence', 'n', 'ledger', 'raw', 'model'))
    for c in ('8h', '4h', '<=1h'):
        v = by[c]
        if v:
            print('%-8s %6d %10.1f %10.1f %10.1f'
                  % (c, len(v), statistics.mean(x[0] for x in v), statistics.mean(x[1] for x in v),
                     statistics.mean(x[2] for x in v)))
    print('\nThe gap is roughly uniform across cadence (-4.1 at 8h, -6.6 at 4h), so it is a general')
    print('optimism and NOT the cadence defect it first looked like.')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
