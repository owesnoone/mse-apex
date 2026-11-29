"""Run every edge this project has ever claimed through the corrected bench, with full statistics.

Output feeds edge-registry.md. Every number here is produced by the same engine under the same
assumptions, which is the point -- the previous registry mixed figures from an 8h-sampled engine,
one-off python scripts, and hand analysis, so entries were not comparable with each other.
"""
from __future__ import annotations

import json
import os
import statistics
from datetime import datetime, timezone

from bench import APEX, Bench, Capacity, CostModel, Data, SpotData, basis_carry, by_capacity_tier, funding_signal, walk_forward

OUT = os.path.join(APEX, 'storage', 'research', 'edge_evaluation.json')


def line(r, label):
    return (f"  {label:<26} n={r['n_rebalances']:>5}  mean {r['mean_bps']:+8.1f}  "
            f"IS {r['is_mean']:+7.1f}  OOS {r['oos_mean']:+7.1f}  t {r['t_stat']:+6.2f}  "
            f"lossQ {r['losing_quarters']}/{r['total_quarters']}  worst5% {r['worst_5pct_mean']:+8.1f}")


def main():
    print('loading ...')
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    tiers = {}
    for s in data.funding:
        tiers.setdefault(cap.tier(s), []).append(s)
    print(f"  symbols {len(data.funding)}  1h-klines {len(data.kl_ts)}  prints {len(data.times)}")
    print('  capacity tiers: ' + ', '.join(f'{k}={len(v)}' for k, v in sorted(tiers.items())))
    print()

    results = {}

    # ---- 1. funding_harvest as live-configured (collect side, directional) ----
    print('=' * 100)
    print('EDGE 1: funding_harvest -- COLLECT funding, directional (THE LIVE STRATEGY)')
    print('=' * 100)
    sig = funding_signal(3.0, invert=False)
    r = bench.run('funding_harvest live', sig, neutral=False, stop_bps=0.0, require_klines=False)
    print(line(r, 'all symbols'))
    results['funding_harvest_directional'] = r
    for tier, tr in by_capacity_tier(bench, cap, 'fh', sig, neutral=False, stop_bps=0.0,
                                     require_klines=False).items():
        if tr['n_rebalances'] > 20:
            print(line(tr, f'tier {tier}'))
    print()

    # ---- 2. funding_harvest, market-neutral basket ----
    print('=' * 100)
    print('EDGE 2: funding_harvest -- COLLECT funding, MARKET-NEUTRAL basket (futures only)')
    print('=' * 100)
    r = bench.run('funding_harvest neutral', sig, neutral=True, stop_bps=0.0, require_klines=False)
    print(line(r, 'all symbols'))
    results['funding_harvest_neutral'] = r
    print()

    # ---- 3. momentum inversion, directional ----
    print('=' * 100)
    print('EDGE 3: momentum -- PAY funding, ride the crowd, directional')
    print('=' * 100)
    msig = funding_signal(3.0, invert=True)
    r = bench.run('momentum directional', msig, neutral=False, stop_bps=0.0, require_klines=False)
    print(line(r, 'all symbols'))
    results['momentum_directional'] = r
    print()

    # ---- 4. momentum, market-neutral -- the candidate that looked real ----
    print('=' * 100)
    print('EDGE 4: momentum -- PAY funding, MARKET-NEUTRAL basket')
    print('=' * 100)
    r = bench.run('momentum neutral', msig, neutral=True, stop_bps=0.0, require_klines=False)
    print(line(r, 'all symbols'))
    results['momentum_neutral'] = r
    mt = by_capacity_tier(bench, cap, 'mom', msig, neutral=True, stop_bps=0.0, require_klines=False)
    for tier, tr in mt.items():
        if tr['n_rebalances'] > 20:
            print(line(tr, f'tier {tier}'))
    results['momentum_neutral_by_tier'] = {k: {kk: vv for kk, vv in v.items() if kk != 'quarters'}
                                           for k, v in mt.items()}
    wf = walk_forward(bench, 'momentum neutral wf', msig, neutral=True, stop_bps=0.0,
                      require_klines=False)
    print(f"  walk-forward: {wf['positive']}/{wf['total']} blocks positive, "
          f"worst block {wf['worst_fold']:+.1f} bps")
    results['momentum_neutral_walkforward'] = wf
    print()

    # ---- 5. threshold robustness on the momentum candidate ----
    print('=' * 100)
    print('EDGE 4b: momentum neutral -- threshold robustness (an edge must not live on one value)')
    print('=' * 100)
    thr_res = {}
    for thr in (1.0, 3.0, 5.0, 8.0, 15.0):
        rr = bench.run(f'momentum neutral thr={thr}', funding_signal(thr, invert=True),
                       neutral=True, stop_bps=0.0, require_klines=False, log_trial=False)
        print(line(rr, f'threshold {thr}bps'))
        thr_res[thr] = {k: v for k, v in rr.items() if k != 'quarters'}
    results['momentum_neutral_thresholds'] = thr_res
    print()

    # ---- 6. perp-spot basis carry (market-neutral by construction, needs a spot leg) ----
    print('=' * 100)
    print('EDGE 5: perp-spot BASIS CARRY -- hedged, price cancels by construction')
    print('=' * 100)
    spot = SpotData(list(data.funding.keys()))
    print(f'  spot symbols available: {len(spot.close)}')
    b = basis_carry(data, spot, hold=6, threshold_bps=3.0)
    if b.get('n', 0) > 2:
        print(f"  {'perp-spot basis':<26} n={b['n']:>5}  mean {b['mean_bps']:+8.1f}  "
              f"IS {b['is_mean']:+7.1f}  OOS {b['oos_mean']:+7.1f}  t {b['t_stat']:+6.2f}  "
              f"lossQ {b['losing_quarters']}/{b['total_quarters']}  worst5% {b['worst_5pct']:+8.1f}")
    results['perp_spot_basis'] = b
    print()

    n_trials = Bench.trials_count()
    print('=' * 100)
    print(f'TRIALS LOGGED: {n_trials}   ->   multiple-testing bar |t| > {Bench.deflated_threshold(n_trials):.2f}')
    print('=' * 100)

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, 'w', encoding='utf-8') as f:
        json.dump({'utc': datetime.now(timezone.utc).isoformat(),
                   'trials': n_trials,
                   'bar': Bench.deflated_threshold(n_trials),
                   'cost_model': {'maker': CostModel.MAKER_FEE_BPS, 'taker': CostModel.TAKER_FEE_BPS,
                                  'stop_slippage': CostModel.STOP_SLIPPAGE_BPS,
                                  'entry_adverse': CostModel.ENTRY_ADVERSE_SELECTION_BPS},
                   'results': {k: ({kk: vv for kk, vv in v.items() if kk != 'quarters'}
                                   if isinstance(v, dict) else v)
                               for k, v in results.items()}}, f, indent=2, default=str)
    print(f'written: {OUT}')


if __name__ == '__main__':
    main()
