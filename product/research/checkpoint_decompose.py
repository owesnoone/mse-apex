"""Where do the model and the account disagree on the SAME trade?

WHY THIS EXISTS, AND THE REASON EVAPORATED WHILE IT WAS BEING WRITTEN. It was built to explain
`live_checkpoint.py` reporting mean +60.0 bps model against +118.7 bps live on the same trades --
apparently a model pricing the same positions half as well as they turned out. Six more trades closed
during the session and the gate now reads **model +73.5, live +42.8**: the account has crossed from
double the model to below it, in hours, with no code change on either side.

Which is the finding, and it is the same one the burn-in arithmetic gives: per-trade SE is ~120 bps,
so a 76 bps swing in the mean is ordinary. **There was no gap to explain.** Anyone reaching for a
cause of a difference between two noisy means should compute the standard error first; this file
exists partly as the record of not doing that.

What survives is the decomposition itself, which measures components rather than a difference of
means, and one component is real: see "stop exits" below.

A total cannot be debugged. Each side of a trade is price move + accrued carry, so both are
decomposed and compared component by component. Four things can be true and they have different
consequences:

  * the CARRY differs -> a funding-accounting difference, and the funding cache is shared, so this
    would point at how many prints each side charges and over what window;
  * the PRICE differs on hold-expiry exits -> an entry/exit price-source difference, i.e. the model
    prices on klines where the account fills at a real price. That is slippage, and its SIGN matters:
    slippage against the account would make the model optimistic, not pessimistic;
  * the PRICE differs on STOP exits -> the model books exactly -stop_bps; the account books the
    actual fill. This is the known `bench_stop_sampling_artifact` shape, last measured in the 75 bps
    era at -114.7 against a -75 stop, and never re-measured at the live 1600;
  * the two disagree about WHETHER the trade stopped -> a different trade entirely, and averaging it
    into a component comparison would smear the other three.

The fourth is separated out first for that reason. Nothing here is a fix; it is the measurement that
says which of the four to go and look at.

MEASURED 2026-08-20 (n=111 priced, exit reason agreeing on 100):

    hold-expiry (83)   price  live -20.3 bps vs model, t=-1.11   -- noise
                       carry  live  +2.6 bps,           t=+0.79   -- noise
    stop        (17)   price  live -70.9 bps vs model, t=-4.09   -- REAL
                       carry  live  -4.0 bps,           t=-0.58   -- noise
    exit reason disagrees on 11 of 111 (9.9%), each worth about +-1400 bps

**Stop slippage is the one component that is not noise.** The model books exactly `-stop_bps`; the
account books the fill it actually got, and at the live 1600 bps stop that is 70.9 bps worse -- 4.4%
of the stop. It has never been measured at this stop width before; the only prior figure, -114.7
against a -75 stop, is from an era with a stop 21x tighter. At a 20% stop rate this is ~14 bps per
trade the model does not charge. n=17, so it is a measurement to act on carefully, not a constant to
paste.

The exit-reason disagreements dominate everything else and are structural, not pricing: 10% of trades
are a DIFFERENT trade in the model than on the account, each swinging over a thousand bps. That is
where the model's residual disagreement with reality lives.

Run:  python checkpoint_decompose.py
"""
from __future__ import annotations

import json
import math
import os
import statistics
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bench as B
from bench import Bench, CostModel, Data, HOUR, H8

APEX = B.APEX
JOURNAL = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'closed_trades.jsonl')
EDGE = 'funding_momentum_neutral'


def model_components(bench: Bench, sym: str, t0: int, side: int, hours: int, stop_bps: float):
    """The same arithmetic as Bench._trade_hours, but returning price and carry separately.

    Deliberately a re-derivation rather than a call: _trade_hours returns one number, and the whole
    question here is which half of it disagrees. The shapes are kept identical -- same entry-price
    fallback, same stop probe, same strictly-inside funding window -- so any divergence between this
    and the gate is a bug in this file, not a finding.
    """
    f0 = bench.data.funding.get(sym, {}).get(t0)
    entry_px = f0[1] if (f0 and f0[1] > 0) else bench.data.price_at(sym, t0)
    if entry_px is None or entry_px <= 0:
        return None
    t_end = t0 + hours * HOUR
    is_short = side < 0
    exit_px = bench.data.price_at(sym, t_end)
    if exit_px is None or exit_px <= 0:
        return None
    # Mirrors the guard added to Bench._trade_hours on 2026-08-27. This function exists to be shape-
    # identical to the gate, so an unmeasurable stop window has to be refused here for the same
    # reason: booking it as hold-expiry is not a comparison, it is the model scoring itself a
    # survivor on no data. It was this file's "model stopped, account HELD -- 5 of 158, +1497 bps
    # each" row that started the investigation, and the row was pointing the wrong way: the model is
    # not over-stopping, it is BLIND on 14 of 177 live trades and 5 of those really stopped.
    if stop_bps > 0 and bench.data.stop_coverage(sym, t0, t_end) == 'none':
        return None
    stop_ms = bench.data.stop_hit_ms(sym, t0, entry_px, is_short, stop_bps, t_end)

    carry = 0.0
    prints = bench.data.funding.get(sym, {})
    k = ((t0 // H8) + 1) * H8
    limit = stop_ms if stop_ms is not None else t_end
    while k < limit:
        f = prints.get(k)
        if f:
            carry += f[0] * (1.0 if is_short else -1.0) * 10000.0
        k += H8

    if stop_ms is not None:
        return {'price': -stop_bps, 'carry': carry, 'reason': 'stop', 'entry_px': entry_px}
    price = ((entry_px - exit_px) if is_short else (exit_px - entry_px)) / entry_px * 10000.0
    return {'price': price, 'carry': carry, 'reason': 'hold-expiry', 'entry_px': entry_px}


def live_components(r: dict):
    ep, xp = r.get('entryPrice'), r.get('exitPrice')
    if not ep or not xp or ep <= 0 or xp <= 0:
        return None
    is_short = str(r.get('side', '')).upper() == 'SHORT'
    price = ((ep - xp) if is_short else (xp - ep)) / ep * 10000.0
    reason = 'stop' if 'stop' in str(r.get('closeReason', '')) else 'hold-expiry'
    return {'price': price, 'carry': float(r.get('accruedCarryBps') or 0.0),
            'reason': reason, 'entry_px': float(ep)}


def summarise(name, deltas):
    if not deltas:
        print('  %-34s (none)' % name)
        return
    n = len(deltas)
    m = sum(deltas) / n
    sd = statistics.pstdev(deltas) if n > 1 else 0.0
    t = m / (sd / math.sqrt(n)) if sd > 0 else float('nan')
    s = sorted(deltas)
    print('  %-34s n=%3d  mean %+9.1f  median %+9.1f  t=%+6.2f' % (name, n, m, s[n // 2], t))


def main() -> int:
    rows = []
    for line in open(JOURNAL, encoding='utf-8'):
        line = line.strip()
        if not line:
            continue
        try:
            r = json.loads(line)
        except ValueError:
            continue
        if r.get('edgeName') == EDGE:
            rows.append(r)

    bench = Bench(Data())
    agree_hold, agree_stop, disagree = [], [], []
    for r in rows:
        sym, t0 = r.get('symbol'), int(r.get('entryMs') or 0)
        hold_iv = int(r.get('holdIntervals') or 0)
        stop = float(r.get('stopBps') or 0.0)
        side = -1 if str(r.get('side', '')).upper() == 'SHORT' else 1
        lv = live_components(r)
        if not sym or t0 <= 0 or hold_iv <= 0 or lv is None:
            continue
        md = model_components(bench, sym, t0, side, hold_iv * 8, stop)
        if md is None:
            continue
        pair = (md, lv, r)
        if md['reason'] != lv['reason']:
            disagree.append(pair)
        elif md['reason'] == 'stop':
            agree_stop.append(pair)
        else:
            agree_hold.append(pair)

    print('=' * 88)
    print('CHECKPOINT DECOMPOSITION -- model vs account, same trades, component by component')
    print('=' * 88)
    print('  priced %d   exit-reason agrees on %d (%d hold-expiry, %d stop), disagrees on %d'
          % (len(agree_hold) + len(agree_stop) + len(disagree),
             len(agree_hold) + len(agree_stop), len(agree_hold), len(agree_stop), len(disagree)))
    print()
    print('DELTAS (live minus model, bps). Positive = the account did better than the model said.')
    for label, group in (('hold-expiry, both agree', agree_hold),
                         ('stop, both agree', agree_stop)):
        print()
        print('%s' % label)
        summarise('price component', [lv['price'] - md['price'] for md, lv, _ in group])
        summarise('carry component', [lv['carry'] - md['carry'] for md, lv, _ in group])
        summarise('total gross', [(lv['price'] + lv['carry']) - (md['price'] + md['carry'])
                                  for md, lv, _ in group])
        summarise('entry price, bps apart',
                  [(lv['entry_px'] - md['entry_px']) / md['entry_px'] * 10000.0
                   for md, lv, _ in group if md['entry_px'] > 0])

    if disagree:
        print()
        print('EXIT-REASON DISAGREEMENTS -- a different trade, not a mispriced one')
        model_stopped = [(md, lv) for md, lv, _ in disagree if md['reason'] == 'stop']
        live_stopped = [(md, lv) for md, lv, _ in disagree if lv['reason'] == 'stop']
        summarise('model stopped, account held',
                  [(lv['price'] + lv['carry']) - (md['price'] + md['carry']) for md, lv in model_stopped])
        summarise('account stopped, model held',
                  [(lv['price'] + lv['carry']) - (md['price'] + md['carry']) for md, lv in live_stopped])
    return 0


if __name__ == '__main__':
    sys.exit(main())
