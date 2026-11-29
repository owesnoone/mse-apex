"""Check the carry a position actually accrued against what the funding history says it should have.

WHY THIS ONE. Carry is the load-bearing claim of the whole edge: +21.6 bps per 48h hold, se 2.0,
t~10.8, positive on 83% of trades. Everything else about funding_momentum_neutral is price noise
around that number. It is the most statistically confident figure in the project -- and until
2026-08-07 no closed trade recorded the carry it received, so it had never been reconciled against a
single real funding payment. The most trusted number was the least verified.

Two independent quantities per trade:

  RECORDED   AccruedCarryBps, tracked tick by tick from LIVE funding rates as the position was held
             (EdgeLedger.AccrueCarryTick) and now written into closed_trades.jsonl.
  EXPECTED   recomputed here from storage/funding_cache over the same [entry, exit] window, using
             the same sign convention: a SHORT collects positive funding, a LONG pays it.

They come from different sources -- one from the live loop's own polling, one from Binance's
published history -- so a disagreement means one of them is wrong, and that is the whole point.
A single source can only ever confirm itself.

Run:  python reconcile_funding.py
"""
from __future__ import annotations

import json
import os
import statistics
import sys
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import Data, H8   # noqa: E402

APEX = r'C:\APEX'
JOURNAL = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'closed_trades.jsonl')
OUT = os.path.join(APEX, 'storage', 'research', 'funding_reconciliation.json')


def expected_carry_bps(funding, symbol, entry_ms, exit_ms, is_short):
    """Carry from the published funding history over the holding window.

    Funding is charged at each 8h print STRICTLY INSIDE the window: a print at the entry instant is
    not paid by a position opened at that instant, and one at the exit instant is not received by a
    position already closed. Getting that boundary wrong is worth a whole interval on a 48h hold --
    a sixth of the total -- which is larger than the effect being measured.
    """
    d = funding.get(symbol)
    if not d:
        return None, 0
    total, n = 0.0, 0
    t = (int(entry_ms) // H8 + 1) * H8
    while t < int(exit_ms):
        f = d.get(t)
        if f is not None:
            total += f[0] * (1.0 if is_short else -1.0) * 10000.0
            n += 1
        t += H8
    return total, n


def main():
    if not os.path.exists(JOURNAL):
        raise SystemExit('no journal at ' + JOURNAL)
    rows = []
    with open(JOURNAL, encoding='utf-8-sig') as f:
        for line in f:
            line = line.strip()
            if line:
                try:
                    rows.append(json.loads(line))
                except Exception:
                    pass

    with_field = [r for r in rows if r.get('accruedCarryBps') not in (None, 0)]
    print('closed trades: %d   carrying a recorded accruedCarryBps: %d' % (len(rows), len(with_field)))

    data = Data(load_klines=False)
    diffs, pairs, missing = [], [], 0
    for r in with_field:
        recorded = float(r['accruedCarryBps'])
        exp, n_prints = expected_carry_bps(data.funding, r['symbol'], r['entryMs'], r['exitMs'],
                                           str(r.get('side', '')).upper() == 'SHORT')
        if exp is None or n_prints == 0:
            missing += 1
            continue
        diffs.append(recorded - exp)
        pairs.append((r['symbol'], recorded, exp, n_prints))

    result = {
        'generated_utc': datetime.now(timezone.utc).isoformat(),
        'closed_trades': len(rows),
        'with_recorded_carry': len(with_field),
        'reconciled': len(diffs),
        'skipped_no_funding_history': missing,
    }

    if len(diffs) < 5:
        result['status'] = 'INSUFFICIENT_SAMPLE'
        result['note'] = ('accruedCarryBps starts being written 2026-08-07; every trade closed '
                          'before that carries 0 and cannot be reconciled. This becomes meaningful '
                          'as new trades close.')
        print('\nSTATUS: INSUFFICIENT_SAMPLE -- %d reconcilable trades, need 5.' % len(diffs))
        print(result['note'])
    else:
        result['status'] = 'SCORED'
        result['mean_diff_bps'] = round(statistics.mean(diffs), 3)
        result['median_diff_bps'] = round(statistics.median(diffs), 3)
        result['max_abs_diff_bps'] = round(max(abs(x) for x in diffs), 3)
        result['sd_diff_bps'] = round(statistics.stdev(diffs), 3) if len(diffs) > 1 else None
        print('\nrecorded minus expected, in bps:')
        print('  mean %+.3f   median %+.3f   max|diff| %.3f'
              % (result['mean_diff_bps'], result['median_diff_bps'], result['max_abs_diff_bps']))
        worst = sorted(pairs, key=lambda x: -abs(x[1] - x[2]))[:5]
        print('\nlargest disagreements:')
        for sym, rec, exp, n in worst:
            print('  %-14s recorded %+8.2f  expected %+8.2f  diff %+7.2f  (%d prints)'
                  % (sym, rec, exp, rec - exp, n))

    # OPEN positions already carry accruedCarryBps, so the METHOD can be validated today instead of
    # waiting for the first closes. This is the difference between a tool that works and a tool that
    # merely compiles: the machinery is exercised against real numbers now, and if the sign
    # convention or the interval boundary were wrong it would show here rather than in a month.
    state_path = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'edge_library_execution_state.json')
    if os.path.exists(state_path):
        st = json.load(open(state_path, encoding='utf-8-sig'))
        now_ms = int(datetime.now(timezone.utc).timestamp() * 1000)
        odiffs, orows = [], []
        for p in st.get('open', []):
            rec = float(p.get('accruedCarryBps') or 0)
            through = int(p.get('carryUpdatedThroughMs') or 0)
            if rec == 0 or through <= 0:
                continue
            # Compare over the window the live loop says it has accounted for, not to "now".
            exp, n = expected_carry_bps(data.funding, p['symbol'], p['entryMs'],
                                        min(through, now_ms),
                                        str(p.get('side', '')).upper() == 'SHORT')
            if exp is None or n == 0:
                continue
            odiffs.append(rec - exp)
            orows.append((p['symbol'], p.get('side'), rec, exp, n))
        result['open_positions_checked'] = len(odiffs)
        if odiffs:
            result['open_mean_diff_bps'] = round(statistics.mean(odiffs), 3)
            result['open_max_abs_diff_bps'] = round(max(abs(x) for x in odiffs), 3)
            print('\nMETHOD CHECK on %d OPEN positions (recorded vs funding history):' % len(odiffs))
            print('  mean diff %+.3f bps   max|diff| %.3f bps'
                  % (result['open_mean_diff_bps'], result['open_max_abs_diff_bps']))
            for sym, side, rec, exp, n in sorted(orows, key=lambda x: -abs(x[2] - x[3]))[:6]:
                print('  %-14s %-5s recorded %+8.2f  expected %+8.2f  diff %+7.2f  (%d prints)'
                      % (sym, side, rec, exp, rec - exp, n))
        else:
            print('\nMETHOD CHECK: no open position carries accrued carry yet.')

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, 'w', encoding='utf-8') as f:
        json.dump(result, f, indent=2)
    print('\nwritten: %s' % OUT)


if __name__ == '__main__':
    main()
