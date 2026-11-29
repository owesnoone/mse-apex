"""THE DEFINITIVE ACCOUNT NULL -- permute the PRICE OUTCOME, keep everything else.

WHY A FOURTH NULL, AND WHY THIS ONE IS THE LAST. Three were built before it and each had the same
flaw in a smaller dose: they randomised the SIGNAL, and the incumbent's signal does two things at
once. It selects names for extreme funding, and by inverting it takes the side that PAYS that
funding -- a systematic charge of roughly 21.6 bps a basket. Shuffle the signal and both are
destroyed, so the permuted book stops bearing a cost the real one bears and the bar comes out too
high:

    quintile shuffle           p95 1.74    incumbent p = 0.250   (book always full; wrong construction)
    live-construction shuffle  p95 2.67    incumbent p = 0.650   (null pays no carry at all)
    carry-matched selection    p95 2.34    incumbent p = 0.424   (null pays AVERAGE-name carry)
    THIS ONE                   p95 1.28    incumbent p = 0.055

The third narrowed the gap by taking the paying side of a random name, but a random name carries an
average rate while the incumbent selects extreme ones -- so the null still paid less carry than the
strategy it judged. That residual cannot be removed by randomising selection, because "chosen for
extremity" and "pays more carry" are the same property.

THIS one removes it by never touching selection at all. For each rebalance it takes exactly the
positions the REAL signal opens, and permutes only the PRICE COMPONENT of their outcomes between
them, leaving each position its own carry:

    preserved   which names are traded -- the genuinely extreme ones
    preserved   the side of every position, hence the systematic carry it pays, symbol by symbol
    preserved   the distribution of price outcomes and the stop rate across the slice
    preserved   book size, slot competition, sizing, neutrality, costs, the $5 floor
    destroyed   whether THIS name's price moved the way the signal says it will -- and nothing else

That is the edge's claim stated as a permutation. A gap between this null and the real result is the
edge; no gap is not.

GENERALISED BEYOND THE INCUMBENT (2026-08-31, second pass). The first version hardcoded the live
signal, ran once, and lived in a scratch directory -- so the measurement that overturned three
published bars was not in the repository and could not be pointed at a candidate. Every standing
candidate had been judged against **3.38**, a bar `null_bar.py`'s own account-level section shows is
the wrong quantity: 3.38 is a BASKET-level best-of-search figure and `verify_candidate` applies it to
ACCOUNT-level `t_NW`, which has already been deflated by costs, the slot cap, sizing and neutrality.
Re-judging what is already measured against the right instrument spends no trial and asks nothing new
of the data.

WHAT THIS FILE WILL NOT DO, and the reason is the whole point of `--diagnose`. The permutation's
power comes from two places: slot competition (a different name wins the slot) and notional weighting
(the same outcomes land on differently-sized positions). A signal whose candidate pool never exceeds
its free slots and whose positions are all the same size has a NEAR-DEGENERATE null -- permuting
outcomes among positions that all get in at equal size barely moves the account curve, the null
distribution collapses onto the real value, and the p-value it prints is an artefact of the
construction rather than evidence about the world. `--diagnose` measures that collapse BEFORE the
expensive run and says so out loud. Measure the power before building the test.

Run:
    python definitive_null.py --diagnose                     # can this instrument speak at all?
    python definitive_null.py --signal live --perms 200      # reproduce the published p = 0.055
    python definitive_null.py --signal live age_30_90d --perms 200
"""
from __future__ import annotations

import argparse
import json
import os
import random
import statistics
import sys
import time
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

OUT_DIR = os.path.join(r'C:\APEX', 'storage', 'research')

from bench import Bench, CostModel, Data, funding_signal          # noqa: E402
import portfolio_sim as P                                          # noqa: E402


def build_signals():
    """The same registry `verify_candidate.py` exposes, and deliberately the same objects.

    A second definition of "the 30-90 day band" is a second chance for the two files to drift, and
    the whole value of running the null on a candidate is that it is the SAME candidate the gate
    judged.
    """
    import test_listing_age as AGE
    return {
        'live':        None,
        'age_0_30d':   AGE.days_gated_signal(0, max_days=30),
        'age_0_90d':   AGE.days_gated_signal(0, max_days=90),
        'age_30_90d':  AGE.days_gated_signal(30, max_days=90),
        'age_30_180d': AGE.days_gated_signal(30, max_days=180),
        'age_90d_up':  AGE.days_gated_signal(90),
    }


def components_by_slice(b, d, sig, hold, stop):
    """(price, carry, reason) for every position the real signal would open, computed ONCE.

    A permutation does not change any trade outcome -- the same names still resolve the same way,
    only the assignment changes. So this is the expensive half and it is paid once; each permutation
    is then a shuffle plus a re-simulation.
    """
    slices = {}
    for t in d.times:
        rows = []
        for sym in d.funding:
            s = sig(d, sym, t)
            if s == 0:
                continue
            comp = b.trade_components(sym, t, s, hold, stop, True)
            if comp is None:
                continue
            rows.append((sym, s, comp[0], comp[1], comp[2]))       # price, carry, reason
        # A slice with one position has nothing to permute WITH; including it would silently pin part
        # of the null to the real result.
        if len(rows) >= 2:
            slices[t] = rows
    return slices


def make_override(slices, rng):
    """One permutation: shuffle the (price, reason) pairs within each rebalance, keep carry in place.

    `reason` travels with the price because a stop is a property of the PATH, not of the name -- a
    permuted book that kept its own stop flags while taking another position's price would pay the
    stop cost on a trade that never stopped, and its stop rate would stop matching the real one.
    """
    table = {}
    for t, rows in slices.items():
        pr = [(price, reason) for _, _, price, _, reason in rows]
        rng.shuffle(pr)
        table[t] = {sym: (pr[i][0], carry, pr[i][1])
                    for i, (sym, _s, _price, carry, _reason) in enumerate(rows)}

    def override(sym, t0, side, hold, stop, _tb=table):
        row = _tb.get(t0)
        hit = row.get(sym) if row else None
        if hit is None:
            return None
        price, carry, reason = hit
        return Bench.combine(price, carry, reason)

    return override


def acct_t(rets, lag=6):
    se = Bench.newey_west_se(rets, lag)
    return abs(statistics.mean(rets) / se) if se > 0 else float('nan')


def run_one(name, sig, d, b, live, since, perms, seed_base=20260831, verbose=True):
    kw = dict(live)
    if sig is not None:
        kw['signal_override'] = sig

    real = P.simulate(data=d, since_q=since, **kw)
    real_t = acct_t(real['rets'])
    taken = [t for t in (real.get('taken') or []) if t.get('reason')]
    print('\n%s: CAGR %.1f%%  Sharpe %.2f  maxDD %.1f%%  t_NW %.3f  trades %d  open %.1f'
          % (name, real['cagr'], real['sharpe'], real['max_dd'], real_t, len(taken),
             real.get('avg_open', float('nan'))), flush=True)

    t0_ = time.time()
    # The incumbent has no override object, so its own signal is reconstructed from the LIVE
    # threshold rather than a literal -- a hardcoded 2.0 here would keep working and quietly stop
    # describing the deployed edge the day the threshold moves.
    slices = components_by_slice(b, d, sig or funding_signal(live['thr'], invert=True),
                                 live['hold'], live['stop'])
    n_pos = sum(len(v) for v in slices.values())
    pool = sorted(len(v) for v in slices.values())
    print('  selection: %d rebalances, %d priced positions, median pool %d, %.0fs'
          % (len(slices), n_pos, pool[len(pool) // 2] if pool else 0, time.time() - t0_), flush=True)

    out, starved = [], 0
    t_start = time.time()
    for p in range(perms):
        rng = random.Random(seed_base + p)
        r = P.simulate(data=d, since_q=since, trade_override=make_override(slices, rng), **kw)
        if not r or not r.get('rets'):
            continue
        # A permutation that drove equity under the $5 floor spends the rest of its life flat, so its
        # t would be computed partly over a straight line. Excluded and counted, never silently kept.
        if r.get('starved_from') is not None:
            starved += 1
            continue
        out.append(acct_t(r['rets']))
        if verbose and (p + 1) % 20 == 0:
            print('    ... %d/%d  %.0fs  usable %d  starved %d  max %.2f'
                  % (p + 1, perms, time.time() - t_start, len(out), starved,
                     max(out) if out else 0.0), flush=True)
    return real, real_t, out, starved


def report(name, real_t, out, starved):
    if len(out) < 10:
        print('  only %d usable permutations -- not enough to quote.' % len(out))
        return None
    out = sorted(out)
    spread = out[-1] - out[0]
    if spread < 1e-6:
        raise ValueError('degenerate null for %s: all %d permutations gave t_NW = %.4f'
                         % (name, len(out), out[0]))

    def pct(q):
        return out[min(len(out) - 1, int(len(out) * q))]

    beat = sum(1 for x in out if x >= real_t)
    p = beat / len(out)
    # THE DISTRIBUTION IS SAVED, NOT JUST ITS PERCENTILES (2026-09-01). The 2026-08-31 run reported
    # p = 0.055 and kept nothing, so when the incumbent's own t_NW moved from 1.2254 to 1.1583 on one
    # extra day of data there was no way to re-judge it except by paying ninety minutes again. A null
    # distribution is expensive to make and cheap to store, and the thing it judges moves daily.
    try:
        os.makedirs(OUT_DIR, exist_ok=True)
        with open(os.path.join(OUT_DIR, 'definitive_null_%s.json' % name), 'w') as fh:
            json.dump({'signal': name, 'real_t': real_t, 'p': p, 'perms': len(out),
                       'starved': starved, 'null_t': out,
                       'generated_utc': datetime.now(timezone.utc).isoformat()}, fh)
    except OSError as exc:
        print('  (could not save the null distribution: %s)' % exc)
    # THE CI IS PART OF THE ANSWER, not decoration. The first run of this null used 60 permutations
    # and printed p = 0.033, which reads as "clears" -- at 60 draws the tail resolves in steps of
    # 1/60 and two hits cannot be told apart from eleven-in-two-hundred. Never quote a tail
    # probability from a permutation count that cannot resolve it.
    se = (p * (1 - p) / len(out)) ** 0.5
    print('  null: median %.2f  p90 %.2f  p95 %.2f  p99 %.2f  max %.2f   (%d perms, %d starved)'
          % (pct(0.50), pct(0.90), pct(0.95), pct(0.99), out[-1], len(out), starved))
    print('  %s t_NW %.3f  beaten by %d of %d  ->  empirical p = %.3f  (+-%.3f, 1 SE)'
          % (name, real_t, beat, len(out), p, se))
    return {'p': p, 'p95': pct(0.95), 'median': pct(0.50), 'n': len(out), 'starved': starved,
            'real_t': real_t}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--signal', nargs='+', default=['live'],
                    help='one or more signals from the verify_candidate registry')
    ap.add_argument('--perms', type=int, default=200)
    ap.add_argument('--since-q', default='2023Q4',
                    help='window, matching verify_candidate.py and edge_engine')
    ap.add_argument('--diagnose', action='store_true',
                    help='10 permutations per signal, to ask whether the null can move at all '
                         'before paying for 200. A signal whose pool never exceeds its free slots '
                         'has nothing to permute and its p-value would be a construction artefact.')
    args = ap.parse_args()

    live = Bench.live_params()
    CostModel.load_calibration(stop_bps=live['stop'], verbose=False)
    t_load = time.time()
    d = Data()
    b = Bench(d)
    print('data loaded in %.0fs   window %s   config %s' % (time.time() - t_load, args.since_q, live),
          flush=True)

    signals = build_signals()
    unknown = [s for s in args.signal if s not in signals]
    if unknown:
        raise SystemExit('unknown signal(s): %s. known: %s'
                         % (', '.join(unknown), ', '.join(sorted(signals))))

    perms = 10 if args.diagnose else args.perms
    results = {}
    for name in args.signal:
        real, real_t, out, starved = run_one(name, signals[name], d, b, live, args.since_q, perms)
        if args.diagnose:
            if len(out) < 2:
                print('  DIAGNOSE: %d usable permutations -- the null cannot be built here.' % len(out))
                continue
            o = sorted(out)
            # The permutation has to move the account curve by MORE than the difference it is being
            # asked to detect, or it is measuring its own construction. Reported as a ratio so the
            # judgement is scale-free.
            print('  DIAGNOSE: null t over %d perms  min %.2f  max %.2f  spread %.2f  vs real %.3f'
                  % (len(o), o[0], o[-1], o[-1] - o[0], real_t))
            if o[-1] - o[0] < 0.25:
                print('  DIAGNOSE: NEAR-DEGENERATE. The permutation barely moves this book, so a '
                      'p-value from it would describe the construction, not the evidence.')
        else:
            results[name] = report(name, real_t, out, starved)

    if len(results) > 1:
        print('\n' + '=' * 92)
        print('%-14s %8s %8s %8s' % ('signal', 't_NW', 'null p95', 'p'))
        for k, v in results.items():
            if v:
                print('%-14s %8.3f %8.2f %8.3f' % (k, v['real_t'], v['p95'], v['p']))
        print('\nA candidate found by SEARCHING owes a multiple-testing penalty on top of its p; a '
              'pre-registered\none does not. The age bands were six, so their honest correction is '
              'Sidak over six, not over the\n5,503-trial ledger -- and not nothing either.')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
