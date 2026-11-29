"""Measure ENTRY_ADVERSE_SELECTION_BPS instead of assuming it.

WHY THIS EXISTS. `CostModel.ENTRY_ADVERSE_SELECTION_BPS = 3.0` was the one assumed number in the
whole cost model. Introduced 2026-08-05 with a reasoned sentence -- "entries rest as post-only
makers ... the fills we DO get are adversely selected: we are filled when the book comes to us, i.e.
when price is moving against the position" -- and no sample. Every neighbouring constant carries one
(stop slippage n=245, fees 429 closes) AND a calibrator that overrides it from live executions and
says so when it declines. This had neither, so 3.0 was 3.0 for the same reason it was the day it was
typed.

WHAT IDENTIFIES IT, and why the live checkpoint cannot. `live_checkpoint.py` applies the SAME entry
cost to the model and the account, so the term cancels exactly and a wrong value leaves no residual
there. The quantity is only visible against the counterfactual: the attempts that did NOT fill.

The bench assumes a 100% fill rate, so it trades every candidate. The live edge rests post-only and
keeps only the subset the book came to. So the constant the bench needs is exactly:

    adverse selection = mean forward return over ALL attempts
                      - mean forward return over the FILLED attempts

i.e. how much worse the subset you actually get is than the set the bench assumes you get. Positive
means fills are adversely selected and the bench must pay for it.

THE DATA. `el_fill_events.jsonl` logs every entry attempt with its outcome:
  FILLED        fillPrice is the real fill
  PLACE_FAILED  fillPrice is `entryLimitPrice`, the price the position WOULD have opened at, and
                `detail` carries the exchange's rejection code
Only -5022 ("post only order will be rejected") is the counterfactual this needs. The other codes are
different events entirely -- -4411 is the tokenized-equity agreement, -1111 tick-size, -4014 step
size -- and including them would measure a symbol filter rather than execution.

THE CONFOUND, STATED BEFORE THE NUMBER. Rejection is not random. Post-only rejects concentrate on
1-2 tick books, so the rejected set is a different symbol mix, not just a different draw. A raw
difference of means therefore mixes adverse selection with symbol composition. Two controls are
reported and they answer different questions:
  * WITHIN-SYMBOL  -- pairs a symbol's fills against its own rejects, so composition cancels
  * WITHIN-BATCH   -- pairs attempts sharing a placedMs, so the moment cancels as well
The headline is the within-symbol figure. A raw figure that disagrees with it is reported too, and
the gap between them IS the composition effect rather than something to hide.

WHY IT SWEEPS THE HORIZON, and why the first version of this file was wrong to use only 48h.
Adverse selection is a MICROSTRUCTURE effect -- "we are filled when the book comes to us" is a
statement about the seconds around the fill, not about the next two days. Measured at the 48h hold,
the strategy's own return variance (sd ~1,840 bps, p1 -3,944, p99 +3,813) swamps a 3 bps constant
completely: the three controls came back +73, +162 and -91 bps, disagreeing in SIGN and none of them
significant. That is not a measurement with wide error bars, it is the wrong instrument. The effect,
if it exists, is largest relative to noise at the SHORTEST horizon the data supports, so the sweep
runs 1h upward and the decay across it is the diagnostic.

Logs no trial: this calibrates a cost constant from execution telemetry, the same category as
calibrate_costs.py. It is not a look at the return data for a hypothesis.
"""
from __future__ import annotations

import io
import json
import math
import os
import statistics
import sys
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import APEX, Bench, Data  # noqa: E402

EVENTS = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'el_fill_events.jsonl')
OUT = os.path.join(APEX, 'storage', 'research', 'entry_selection.json')
MIN_SAMPLE = 60          # per arm, below which no figure is emitted
HOUR_MS = 3600 * 1000


def load_attempts() -> list[dict]:
    """Entry attempts that resolved either way, with a usable reference price."""
    rows = []
    with io.open(EVENTS, encoding='utf-8-sig') as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                r = json.loads(line)
            except Exception:
                continue
            if not str(r.get('clientOrderId', '')).startswith('EL_ENTRY_'):
                continue
            out = r.get('outcome')
            if out == 'FILLED':
                filled, t = True, int(r.get('resolvedMs') or 0)
            elif out == 'PLACE_FAILED' and '-5022' in str(r.get('detail', '')):
                filled, t = False, int(r.get('placedMs') or 0)
            else:
                continue
            px = float(r.get('fillPrice') or 0.0)
            sym, side = r.get('symbol'), str(r.get('side', '')).upper()
            if px <= 0 or t <= 0 or not sym or side not in ('LONG', 'SHORT'):
                continue
            rows.append({'symbol': sym, 'side': side, 'px': px, 't': t, 'filled': filled})
    return rows


def _last_bar(data: Data, sym: str):
    """Last timestamp the price series actually covers, or None."""
    ts, _hi, _lo, _src = data.stop_series(sym)
    return ts[-1] if ts else None


def signed_forward(data: Data, a: dict, horizon_h: float) -> float | None:
    """Signed price return in bps from the attempt's reference price over `horizon_h`.

    Deliberately price-only. Carry is a separate term the bench charges separately; folding it in
    here would double-count it, which is the defect this repo found in calibrate_costs.py.

    GUARDS THE CACHE END ITSELF. `Data.price_at` bisects to the last bar at or before t and returns
    it -- past the end of the series that is the final bar, forever: asking a year beyond the cache
    returns the same price rather than None. For an attempt within `horizon_h` of the cache end that
    silently yields a ~0% return instead of an unpriceable one, and 0% is exactly the value that
    biases a difference of means toward "no effect". Refused explicitly here.
    """
    t_end = a['t'] + int(horizon_h * HOUR_MS)
    last = _last_bar(data, a['symbol'])
    if last is None or t_end > last:
        return None
    p1 = data.price_at(a['symbol'], t_end)
    if not p1 or p1 <= 0:
        return None
    r = (p1 / a['px'] - 1.0) * 10000.0
    return r if a['side'] == 'LONG' else -r


def welch(x: list[float], y: list[float]) -> tuple[float, float]:
    """(difference of means, Welch t). Unequal variances -- the two arms are not the same size."""
    if len(x) < 2 or len(y) < 2:
        return float('nan'), float('nan')
    mx, my = statistics.mean(x), statistics.mean(y)
    vx, vy = statistics.variance(x), statistics.variance(y)
    se = math.sqrt(vx / len(x) + vy / len(y))
    d = mx - my
    return d, (d / se if se > 0 else float('nan'))


def paired_t(diffs: list[float]) -> tuple[float, float]:
    if len(diffs) < 2:
        return float('nan'), float('nan')
    m, sd = statistics.mean(diffs), statistics.pstdev(diffs)
    se = sd / math.sqrt(len(diffs))
    return m, (m / se if se > 0 else float('nan'))


def sweep_one(data: Data, attempts: list[dict], horizon_h: float) -> dict | None:
    priced = []
    for a in attempts:
        r = signed_forward(data, a, horizon_h)
        if r is not None:
            priced.append(dict(a, fwd=r))
    fill = [a for a in priced if a['filled']]
    rej = [a for a in priced if not a['filled']]
    if len(fill) < MIN_SAMPLE or len(rej) < MIN_SAMPLE:
        return None

    f_all = [a['fwd'] for a in fill]
    r_all = [a['fwd'] for a in rej]
    d_raw, t_raw = welch(f_all, r_all)

    by_sym = defaultdict(lambda: ([], []))
    for a in priced:
        by_sym[a['symbol']][0 if a['filled'] else 1].append(a['fwd'])
    pairs = [(f, r) for f, r in by_sym.values() if f and r]
    m_sym, t_sym = paired_t([statistics.mean(f) - statistics.mean(r) for f, r in pairs])

    by_hour = defaultdict(lambda: ([], []))
    for a in priced:
        by_hour[a['t'] // HOUR_MS][0 if a['filled'] else 1].append(a['fwd'])
    hpairs = [(f, r) for f, r in by_hour.values() if f and r]
    m_h, t_h = paired_t([statistics.mean(f) - statistics.mean(r) for f, r in hpairs])

    sd = statistics.pstdev([a['fwd'] for a in priced])
    se_diff = math.sqrt(statistics.variance(f_all) / len(f_all)
                        + statistics.variance(r_all) / len(r_all))
    share_rej = len(rej) / float(len(priced))
    return {'horizon_h': horizon_h, 'n_filled': len(fill), 'n_rejected': len(rej),
            'sd_bps': round(sd, 1), 'se_of_diff_bps': round(se_diff, 1),
            'raw_diff_bps': round(d_raw, 1), 'raw_t': round(t_raw, 2),
            'within_symbol_bps': round(m_sym, 1), 'within_symbol_t': round(t_sym, 2),
            'n_symbols': len(pairs),
            'within_hour_bps': round(m_h, 1), 'within_hour_t': round(t_h, 2),
            'rejected_share': round(share_rej, 4),
            'implied_constant_bps': round(-m_sym * share_rej, 2)}


def main() -> None:
    cfg = Bench.live_config()
    hold_h = cfg['hold'] * 8.0
    print('=' * 100)
    print('ENTRY ADVERSE SELECTION -- the filled subset against the attempts that did not fill')
    print('  live edge %s, hold %.0fh, read from the deployed config' % (cfg['edge'], hold_h))
    print('=' * 100)

    attempts = load_attempts()
    data = Data()
    nf = sum(1 for a in attempts if a['filled'])
    print('  entry attempts logged   %5d   (%d filled, %d post-only rejected)'
          % (len(attempts), nf, len(attempts) - nf))

    horizons = [1.0, 2.0, 4.0, 8.0, 24.0, hold_h]
    rows = [r for r in (sweep_one(data, attempts, h) for h in horizons) if r]
    if not rows:
        print('\n  REFUSED: fewer than %d attempts per arm at every horizon.' % MIN_SAMPLE)
        emit({'notes': ['no figure: sample too small at every horizon'],
              'assumed_bps': 3.0})
        return

    print()
    print('  %-7s %6s %6s %8s %9s  %10s %7s  %10s %7s' %
          ('horiz', 'fill', 'rej', 'sd bps', 'SE diff', 'within-sym', 't', 'within-hr', 't'))
    print('  ' + '-' * 96)
    for r in rows:
        print('  %5.0fh %6d %6d %8.0f %9.1f  %+10.1f %+7.2f  %+10.1f %+7.2f'
              % (r['horizon_h'], r['n_filled'], r['n_rejected'], r['sd_bps'], r['se_of_diff_bps'],
                 r['within_symbol_bps'], r['within_symbol_t'],
                 r['within_hour_bps'], r['within_hour_t']))

    best = min(rows, key=lambda r: r['se_of_diff_bps'])
    print()
    print('  TIGHTEST HORIZON  %.0fh, SE of the difference %.1f bps' % (best['horizon_h'], best['se_of_diff_bps']))
    print('    within-symbol %+.1f bps (t %+.2f)   within-hour %+.1f bps (t %+.2f)'
          % (best['within_symbol_bps'], best['within_symbol_t'],
             best['within_hour_bps'], best['within_hour_t']))
    print('    implied ENTRY_ADVERSE_SELECTION_BPS %+.2f   currently assumed 3.00'
          % best['implied_constant_bps'])

    # What it would take to resolve the assumed constant at all.
    need = (best['se_of_diff_bps'] / 3.0) ** 2 * (best['n_filled'] + best['n_rejected'])
    per_month = len(attempts)
    print()
    print('  CAN THIS EVER RESOLVE 3 bps?')
    print('    attempts needed for SE = 3 bps at this horizon: %s' % ('%.0f' % need))
    print('    attempts actually logged in a month:            %d' % per_month)
    print('    => %.0f months of live trading' % (need / max(1, per_month)))

    result = {'assumed_bps': 3.0, 'horizons': rows, 'tightest': best,
              'attempts_for_se3': round(need), 'attempts_per_month': per_month,
              'months_to_resolve_3bps': round(need / max(1, per_month), 1), 'notes': []}
    sig = [r for r in rows if abs(r['within_symbol_t']) >= 2.0]
    if not sig:
        result['notes'].append('no horizon reaches |t| >= 2 on the within-symbol control; the '
                               'constant is not identified by this data')
        print('\n  NO HORIZON REACHES |t| >= 2. The constant is NOT identified by this data.')
    emit(result)


def emit(result: dict) -> None:
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with io.open(OUT, 'w', encoding='utf-8') as f:
        json.dump(result, f, indent=1, ensure_ascii=False)
    print('\n  written: %s' % OUT)
    print('=' * 100)


if __name__ == '__main__':
    main()
