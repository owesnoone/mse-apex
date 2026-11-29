"""Re-derive the burn-in pass/fail criteria for funding_momentum_neutral from the CORRECTED bench.

WHY THIS EXISTS
---------------
The burn-in freeze (2026-08-04) pre-registered its criteria against SimulateEdgeLib, which samples the
catastrophe stop every 8h and is blind to 78.5% of real stops. Its 27.7% win rate and 72.3/27.7
stop/hold split are artifacts. Judging a correctly-working edge against those numbers fails it for
missing a fantasy -- the exact inverse of the error that put funding_harvest into production.

So the criteria are re-derived here from the same 1h-resolution engine the deploy decision was made
on, at the EXACT deployed configuration, and frozen to disk with a timestamp before the live sample
finishes accumulating. Pre-registration is the whole point: a threshold chosen after seeing the
result is not a test.

WHAT IS AND IS NOT TESTABLE AT n=150
------------------------------------
Deliberately NO criterion is set on CAGR, Sharpe or max drawdown. Over a ~3-week burn-in those are
dominated by noise -- an edge with a true Sharpe of 1.68 produces observed 3-week Sharpes ranging
from deeply negative to absurdly positive, so any threshold on them either passes everything or
fails everything. Criteria are set only on quantities whose sampling error at n=150 is small enough
to discriminate: close-reason rates, win rate, and mean bps/trade.

Run:  python acceptance_criteria.py
Writes: storage/research/acceptance_criteria.json  (frozen; refuses to silently overwrite)
"""
from __future__ import annotations

import json
import math
import os
import statistics
from collections import defaultdict
from datetime import datetime, timezone

import bench as B
from bench import Bench, Capacity, CostModel, Data, H8, funding_signal

OUT = os.path.join(B.APEX, 'storage', 'research', 'acceptance_criteria.json')

# The deployed configuration -- edge_library.json :: funding_momentum_neutral.
#
# TIER CORRECTED 2026-08-15, and the frozen file deliberately NOT re-derived. This said tier='DEEP'
# -- 80 symbols -- while live sets symbolLiquidityCap.MinAdvUsd = 0 and routes off 742. Fifth
# instance of the same defect that week: DEEP began as a CAPACITY argument and quietly became THE
# UNIVERSE, here, in portfolio_sim, in hunt.py, in null_bar.py and in the daily scan.
#
# WHY THE FROZEN CRITERIA STAY AS THEY ARE. Pre-registration is the entire value of this file: a
# threshold chosen after seeing the result is not a test. Re-deriving mid-burn-in would reset that
# clock and hand back a set of bands fitted with 53 live trades already visible. So the fix applies
# to any FUTURE derivation, and the existing freeze stands with its provenance recorded.
#
# That costs almost nothing, because the difference was measured before deciding. Re-derived on the
# traded universe the rate bands barely move:
#
#     stop rate   DEEP 15.17%  ->  FULL 13.95%
#     win rate    DEEP 48.42%  ->  FULL 48.96%
#     mean/trade  DEEP +58.73 bps  ->  FULL -4.78 bps
#
# The two criteria that can actually discriminate are insensitive to the universe. The mean moves
# enormously and does not matter, because it was already marked NOT_DISCRIMINATING -- per-trade sd is
# 1984 bps, so at any n reachable in a burn-in its band spans zero. Both figures are averages over
# EVERY candidate while live trades only the top 16 by signal strength, so neither is the right
# predictor for the live mean; that is a separate open problem, recorded in
# measurement-integrity-2026-08-14.md section 3d.
#
# max_concurrent is left at 12 for the same reason: it is what was deployed when the criteria were
# frozen. It moved to 16 on 2026-08-12, after.
LIVE = dict(threshold_bps=2.0, hold=6, stop_bps=1600.0, max_concurrent=12,
            net_limit_pct=20.0, tier=None, invert=True)

# Burn-in sample size the criteria are stated for.
N_TARGET = 150


def collect():
    """Per-trade outcomes at the deployed configuration, using the bench's own _trade (no new engine)."""
    d = Data()
    b = Bench(d)
    cap = Capacity(d)
    # tradeable_universe, not a raw tier comparison. The raw version also kept the tokenized-equity
    # perps the exchange refuses to let this account place (-4411), so the frozen criteria were
    # derived partly from trades that could not have existed. tier=None yields what live routes on.
    universe = B.tradeable_universe(d, cap, LIVE['tier'])
    sig = funding_signal(LIVE['threshold_bps'], invert=LIVE['invert'])

    nets: list[float] = []
    reasons: defaultdict[str, int] = defaultdict(int)
    per_side_nets = {'long': [], 'short': []}
    last_usable = d.times[-1] - LIVE['hold'] * H8

    for t0 in d.times:
        if t0 > last_usable:
            break
        for sym in universe:
            side = sig(d, sym, t0)
            if side == 0:
                continue
            r = b._trade(sym, t0, side, LIVE['hold'], LIVE['stop_bps'], True)
            if r is None:
                continue
            net, reason = r
            nets.append(net)
            reasons[reason] += 1
            per_side_nets['long' if side > 0 else 'short'].append(net)
    return nets, dict(reasons), per_side_nets


def band(p: float, n: int, z: float = 1.96) -> tuple[float, float]:
    """Normal-approximation band for an observed RATE around predicted p at sample size n."""
    se = math.sqrt(max(p * (1.0 - p), 1e-12) / n)
    return max(0.0, p - z * se), min(1.0, p + z * se)


def main() -> None:
    nets, reasons, per_side = collect()
    n = len(nets)
    if n < 100:
        raise SystemExit('too few simulated trades (%d) to derive criteria' % n)

    total = sum(reasons.values())
    stop_rate = reasons.get('stop', 0) / total
    hold_rate = reasons.get('hold-expiry', 0) / total
    win_rate = sum(1 for x in nets if x > 0) / n
    mean_bps = statistics.mean(nets)
    sd_bps = statistics.stdev(nets)
    se_at_target = sd_bps / math.sqrt(N_TARGET)

    stop_lo, stop_hi = band(stop_rate, N_TARGET)
    win_lo, win_hi = band(win_rate, N_TARGET)

    # Mean bps: the decision-relevant question is "is live materially WORSE than modelled", so the
    # binding criterion is one-sided. Two-sided band reported for context only.
    mean_lo_1s = mean_bps - 1.645 * se_at_target

    criteria = {
        'derived_utc': datetime.now(timezone.utc).isoformat(),
        'derived_from': 'product/research/bench.py :: Bench._trade (1h stop resolution)',
        'supersedes': 'burn_in_measurement_freeze_2026_08_04 criteria derived from SimulateEdgeLib '
                      '(8h stop sampling, blind to 78.5% of real stops)',
        'config': LIVE,
        'n_target': N_TARGET,
        'model': {
            'n_simulated_trades': n,
            'stop_rate': round(stop_rate, 4),
            'hold_expiry_rate': round(hold_rate, 4),
            'win_rate': round(win_rate, 4),
            'mean_bps_per_trade': round(mean_bps, 2),
            'sd_bps_per_trade': round(sd_bps, 2),
            'se_bps_at_n_target': round(se_at_target, 2),
            'close_reasons': reasons,
            'mean_bps_long': round(statistics.mean(per_side['long']), 2) if per_side['long'] else None,
            'mean_bps_short': round(statistics.mean(per_side['short']), 2) if per_side['short'] else None,
        },
        'criteria_at_n_target': {
            'stop_rate': {'predicted': round(stop_rate, 4),
                          'pass_band': [round(stop_lo, 4), round(stop_hi, 4)],
                          'rule': 'FAIL if observed stop rate falls outside the band -- above means the '
                                  'live stop triggers more often than 1h bars predict (mark-price vs '
                                  'last-price, or a real execution defect); below means positions are '
                                  'not being stopped when they should be.'},
            'win_rate': {'predicted': round(win_rate, 4),
                         'pass_band': [round(win_lo, 4), round(win_hi, 4)],
                         'rule': 'FAIL if outside the band.'},
            'mean_bps_per_trade': {'predicted': round(mean_bps, 2),
                                   'min_pass_one_sided_95': round(mean_lo_1s, 2),
                                   'rule': 'FAIL if the observed mean is below the one-sided bound. '
                                           'Beating the prediction is NOT a pass condition -- it is a '
                                           'reason to look for a measurement error.'},
        },
        'explicitly_not_tested': {
            'cagr': 'not measurable at n=150 / ~3 weeks -- sampling noise dominates',
            'sharpe': 'same; an edge with true Sharpe 1.68 produces 3-week observed values from '
                      'deeply negative to absurdly high',
            'max_drawdown': 'a single path says nothing about the distribution of paths',
        },
        'attribution_requirement': 'Only closed trades carrying edgeName == "funding_momentum_neutral" '
                                   'count. Legacy funding_harvest_crypto positions and the 2 positions '
                                   'still running the withdrawn holdIntervals=12 (96h) parameter must be '
                                   'excluded -- they are a different configuration.',
    }

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    if os.path.exists(OUT):
        prev = json.load(open(OUT, encoding='utf-8'))
        print('REFUSING to overwrite existing frozen criteria from %s' % prev.get('derived_utc'))
        print('Delete the file deliberately if a re-derivation is genuinely intended.')
        return
    with open(OUT, 'w', encoding='utf-8') as f:
        json.dump(criteria, f, indent=2)

    print('=== BURN-IN ACCEPTANCE CRITERIA (frozen) ===')
    print('config: thr=%s hold=%s stop=%s tier=%s invert=%s'
          % (LIVE['threshold_bps'], LIVE['hold'], LIVE['stop_bps'], LIVE['tier'], LIVE['invert']))
    print('model sample: n=%d trades' % n)
    print()
    print('  stop rate        %6.1f%%   pass band [%.1f%%, %.1f%%]' % (stop_rate * 100, stop_lo * 100, stop_hi * 100))
    print('  hold-expiry      %6.1f%%' % (hold_rate * 100))
    print('  win rate         %6.1f%%   pass band [%.1f%%, %.1f%%]' % (win_rate * 100, win_lo * 100, win_hi * 100))
    print('  mean bps/trade   %+6.1f    min pass (1-sided 95%%) %+.1f  [sd %.0f, se@%d %.1f]'
          % (mean_bps, mean_lo_1s, sd_bps, N_TARGET, se_at_target))
    print()
    print('written: %s' % OUT)


if __name__ == '__main__':
    main()
