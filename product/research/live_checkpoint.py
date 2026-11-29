"""Does the model still reproduce what the live account actually did?

THE QUESTION THIS ANSWERS, AND WHY IT IS A GATE AND NOT A REPORT. Every candidate config this project
accepts or rejects is judged by the bench. That judgement is worth exactly as much as the bench's
agreement with reality, and agreement was measured ONCE, by hand, on 2026-08-14 -- 84% of the same
trades' signs -- written into a document and never made runnable again. A number in a document decays;
a number a gate recomputes does not.

So: take the trades the live account really took, ask the model what it says about those same
(symbol, entry time, hold, stop, side) events, and compare. Not "is the candidate better" -- "is the
instrument that will judge the candidate still calibrated".

TWO CHOICES THAT MATTER.

  Costs are stripped from BOTH sides and re-applied from the SAME model. The live journal's realizedPnl
  double-counts slippage -- it books the real fill price and then subtracts a simulator-calibrated
  fees+slippage figure, the 11 bps constant found 2026-08-07. Comparing raw realizedPnl against a
  modelled return would measure that defect instead of the model's fidelity. Live is therefore rebuilt
  as price move + accrued carry, exactly the way the bench builds its own, and both are charged the
  same round trip.

  Coverage is a FAILURE, not a footnote. A bench blind to 28% of live entries was the 2026-08-14
  finding, and a silent skip is how it stayed invisible for months. Trades the model cannot price are
  counted and the gate fails on them.

Run:  python live_checkpoint.py [--json] [--rebaseline]
"""
from __future__ import annotations

import json
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bench as B
from bench import Bench, CostModel

APEX = B.APEX
JOURNAL = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'closed_trades.jsonl')
BASELINE = os.path.join(APEX, 'storage', 'research', 'live_checkpoint_baseline.json')
EDGE = 'funding_momentum_neutral'

# The model must price at least this share of live trades, or its opinion of a candidate is an opinion
# about a different population. Blindness was 28% before the funding backfill and 0% after; anything
# approaching the old number means a cache has regressed and nothing downstream is trustworthy.
MIN_COVERAGE = 0.90
# Ceiling on trades held out for being newer than the price data. Held out of the coverage
# denominator, NOT waved through -- past this share the compared set is systematically the OLDER
# trades, which is a selection rather than a lag.
#
# SET FROM THE RIGHT DENOMINATOR ON THE SECOND ATTEMPT. This first read 20%, derived from 12 of 511
# CLOSED TRADES (2.4%) -- but 511 is every close ever recorded and this gate judges the ~125 most
# recent attributed to the live edge, where trades closing in the last day or two are a far larger
# share. On that population the ordinary state measured 15 of 125, i.e. 12%, so a 20% ceiling was
# 1.7x headroom and would flap on any ordinary refresh slip. A gate that fails for the calendar
# teaches people to ignore it, which is the whole reason this bucket was split out.
MAX_TOO_RECENT = 0.30

# How far sign agreement may fall below the stored baseline before the gate refuses, in standard
# errors of the baseline rate. NOT a hardcoded pass mark -- the baseline is a measured file, and this
# is the width of the noise band around it. Four scripts once pasted a bar as a constant; the whole
# point of a stored baseline is that re-measuring is a deliberate act with a date on it.
TOLERANCE_SE = 2.0


def load_live(edge: str = EDGE) -> list[dict]:
    if not os.path.exists(JOURNAL):
        raise SystemExit('no live journal at ' + JOURNAL)
    rows = []
    for line in open(JOURNAL, encoding='utf-8'):
        line = line.strip()
        if not line:
            continue
        r = json.loads(line)
        # ALWAYS filter by edgeName. Most of this journal predates edge attribution and belongs to a
        # different era with a different stop; pooling eras is how a burn-in metric gets quoted several
        # times too large.
        if r.get('edgeName') == edge:
            rows.append(r)
    return rows


def live_gross_bps(r: dict):
    """Price move + accrued carry, in bps, before costs -- the same quantity the bench builds."""
    ep, xp = r.get('entryPrice'), r.get('exitPrice')
    if not ep or not xp or ep <= 0 or xp <= 0:
        return None
    is_short = str(r.get('side', '')).upper() == 'SHORT'
    price = ((ep - xp) if is_short else (xp - ep)) / ep * 10000.0
    return price + float(r.get('accruedCarryBps') or 0.0)


def compare(bench: Bench, rows: list[dict]) -> dict:
    priced, unpriced, too_recent = [], [], []
    for r in rows:
        sym = r.get('symbol')
        t0 = int(r.get('entryMs') or 0)
        hold_iv = int(r.get('holdIntervals') or 0)
        stop = float(r.get('stopBps') or 0.0)
        side = -1 if str(r.get('side', '')).upper() == 'SHORT' else 1
        lg = live_gross_bps(r)
        if not sym or t0 <= 0 or hold_iv <= 0 or lg is None:
            unpriced.append([r.get('symbol'), 'journal record incomplete'])
            continue
        out = bench._trade_hours(sym, t0, side, hold_iv * 8, stop)
        if out is None:
            # "CANNOT SEE" AND "NOTHING TO SEE YET" ARE DIFFERENT FAILURES (split 2026-08-22).
            # A trade that closed after the last bar in this symbol's price series is not evidence
            # the model is blind -- it is evidence the trade is newer than the data, which is the
            # ordinary state of the most recent closes and fixes itself on the next refresh. Counting
            # it against the blindness floor makes the gate flap red every time a batch closes near
            # the cache edge, and a gate that fails for the calendar teaches people to ignore it.
            #
            # This surfaced when Data.price_at stopped CLAMPING past the end of a series (same day).
            # Clamping had been pricing these windows off a frozen quote, so coverage read 98.4% with
            # about twelve points of it fabricated: the model was not seeing them either, it was
            # making them up. Measured at the split: 12 of 511 closed trades, every one exiting in
            # the last 36 hours, several only MINUTES past their final bar -- BICOUSDT's klines end
            # 17:00 against a 17:21 exit.
            #
            # They are still counted and still printed, under their own name and their own ceiling.
            # If this bucket ever stops being small, the caches really have fallen behind and
            # run_data_refresh.ps1's deliberate _1h drift is where to look -- that file says so.
            last = bench.data.stop_series(sym)[0]
            t_end = t0 + hold_iv * 8 * 3600 * 1000
            if last and t_end > last[-1]:
                too_recent.append([sym, 'closed %.1fh after the last bar' % ((t_end - last[-1]) / 3.6e6)])
            else:
                unpriced.append([sym, 'model cannot price this window'])
            continue
        model_net, model_reason = out
        live_reason = 'stop' if 'stop' in str(r.get('closeReason', '')) else 'hold-expiry'
        # STOP SLIPPAGE IS ALREADY IN THE LIVE PRICE, AND CHARGING IT AGAIN IS THIS GATE'S OWN
        # VERSION OF THE DEFECT IT WAS BUILT AGAINST (2026-08-20).
        #
        # The docstring above explains that costs are stripped from both sides and re-applied from the
        # same model, so that the ledger's slippage double-count cannot masquerade as model fidelity.
        # That reasoning holds for fees. It does not hold for stop slippage, because the two sides
        # represent it in different places: the MODEL books an exit at exactly -stop_bps and puts
        # slippage in its cost term, while the ACCOUNT books the fill it actually got, slippage
        # included, in the price. Applying `round_trip('stop')` to both then charges the live side for
        # something already inside its own number.
        #
        # Measured: live stop exits land 70.9 bps beyond the configured stop (n=17, t=-4.09), against
        # the 35 bps the cost model provisions. So the gate was subtracting 35 bps from 17 of 111
        # trades that had already paid it -- about 5 bps on the reported live mean, in the direction
        # that makes the account look worse than the model.
        #
        # The fix keeps the symmetry the docstring is really asking for: put slippage in the PRICE on
        # both sides, and charge only fees as cost. `_trade_hours` cannot be changed for this without
        # changing every historical bench number, so the adjustment is made here, where the two are
        # being compared.
        # Written out per leg rather than as round_trip() so the slippage term is visibly absent.
        # Verified surgical: for hold-expiry this is entry() + MAKER = 7.0, identical to
        # round_trip('hold'), so those 83 trades are untouched; only the 17 stops move, and by
        # exactly the 35 bps of slippage. Measured before and after -- model +73.5 -> +66.6 (22
        # model stops x 35/111 = 6.9) and live +42.8 -> +50.1 (23 live stops x 35/111 = 7.25).
        #
        # RETRACTED 2026-08-22. This block used to read: "CostModel.entry() is 5.0, the TAKER fee,
        # but the live edge enters with PlaceLimitMakerOrder -- the bench charges a taker entry for a
        # maker fill, ~3 bps per trade against itself." That is wrong, and it was published as a known
        # open defect. `entry()` returns MAKER_FEE_BPS + ENTRY_ADVERSE_SELECTION_BPS = 2.0 + 3.0, which
        # equals the 5.0 list taker fee by arithmetic coincidence and nothing else -- calibrating the
        # maker fee off list price breaks the equality and leaves the identity false. The bench has
        # charged a maker entry all along, and every consumer reaches it through round_trip().
        #
        # WHAT IS ACTUALLY OPEN is the other term: ENTRY_ADVERSE_SELECTION_BPS = 3.0 is the one
        # assumed number in the cost model, and this gate cannot see it -- the same entry cost is
        # applied to both sides below, so it cancels exactly. See the constant's own comment.
        live_cost = CostModel.entry() + CostModel.MAKER_FEE_BPS if live_reason != 'stop'             else CostModel.entry() + CostModel.TAKER_FEE_BPS
        model_adj = model_net - CostModel.STOP_SLIPPAGE_BPS if model_reason == 'stop' else model_net
        priced.append({
            'symbol': sym,
            'entry_ms': t0,
            'model_bps': model_adj,
            'live_bps': lg - live_cost,
            'model_reason': model_reason,
            'live_reason': live_reason,
        })

    n = len(priced)
    # Coverage is against what the data COULD show. Trades newer than the price series are held out
    # of the denominator and reported separately -- see the split above.
    total = n + len(unpriced)
    coverage = (n / total) if total else 0.0
    recent_share = len(too_recent) / float(total + len(too_recent)) if (total + len(too_recent)) else 0.0
    result = {
        'edge': EDGE,
        'n_priced': n,
        'n_live': total,
        'coverage': coverage,
        'unpriced_examples': unpriced[:10],
        'n_too_recent': len(too_recent),
        'too_recent_share': recent_share,
        'too_recent_examples': too_recent[:10],
    }
    if n == 0:
        result['verdict'] = 'BLIND'
        return result

    same_sign = sum(1 for p in priced if (p['model_bps'] >= 0) == (p['live_bps'] >= 0))
    same_reason = sum(1 for p in priced if p['model_reason'] == p['live_reason'])
    result.update({
        'sign_agreement': same_sign / n,
        'exit_reason_agreement': same_reason / n,
        'model_mean_bps': sum(p['model_bps'] for p in priced) / n,
        'live_mean_bps': sum(p['live_bps'] for p in priced) / n,
        'model_stop_rate': sum(1 for p in priced if p['model_reason'] == 'stop') / n,
        'live_stop_rate': sum(1 for p in priced if p['live_reason'] == 'stop') / n,
    })

    # DISPERSION, AND THE SAMPLE SIZE IT IMPLIES.
    #
    # The burn-in protocol pre-registered its stopping rule as "14 days AND n>=150", justified by a
    # bootstrap on BACKTEST data that put the standard error at +-45 bps/trade. Both series are in
    # hand right here, on the same trades, so the assumption is checkable instead of inherited -- and
    # it is the same instrument that once modelled a book a twelfth the live size.
    #
    # n_for_t2 is what n would have to be for the observed mean to reach t=2.0 at the observed spread.
    # It is a scale, not a promise: it assumes the mean survives, which is the very thing in question.
    # Reported for both sides because a model whose spread is half of live's will always promise proof
    # sooner than the account can deliver it.
    for tag in ('model', 'live'):
        xs = [p[tag + '_bps'] for p in priced]
        mean = sum(xs) / n
        sd = (sum((x - mean) ** 2 for x in xs) / (n - 1)) ** 0.5 if n > 1 else 0.0
        result[tag + '_sd_bps'] = sd
        result[tag + '_se_bps'] = sd / math.sqrt(n) if n else 0.0
        result[tag + '_n_for_t2'] = (2.0 * sd / mean) ** 2 if mean > 0 and sd > 0 else None
    return result


def judge(result: dict) -> dict:
    """Apply the gate. Reasons are accumulated so a caller sees every failure, not the first."""
    reasons = []
    if result.get('coverage', 0.0) < MIN_COVERAGE:
        reasons.append('MODEL_BLIND: prices only %.1f%% of live trades (floor %.0f%%). A bench that '
                       'cannot see what the account did cannot judge what it should do instead.'
                       % (100 * result.get('coverage', 0.0), 100 * MIN_COVERAGE))
    if result.get('too_recent_share', 0.0) > MAX_TOO_RECENT:
        reasons.append('DATA_BEHIND_ACCOUNT: %.1f%% of live trades closed after the last bar in '
                       'their own price series (ceiling %.0f%%). These are held out of coverage '
                       'because they are newer than the data, not invisible to the model -- but at '
                       'this share the caches have stopped keeping up. See the _1h drift note in '
                       'ops/run_data_refresh.ps1, which names exactly this symptom.'
                       % (100 * result.get('too_recent_share', 0.0), 100 * MAX_TOO_RECENT))

    base = None
    if os.path.exists(BASELINE):
        base = json.load(open(BASELINE, encoding='utf-8'))

    if base is None:
        reasons.append('NO_BASELINE: no stored agreement to compare against. Run with --rebaseline '
                       'once, deliberately, and read what it writes before trusting any candidate.')
    elif 'sign_agreement' in result:
        b_rate = float(base['sign_agreement'])
        b_n = max(1, int(base['n_priced']))
        se = math.sqrt(max(b_rate * (1.0 - b_rate), 1e-9) / b_n)
        floor = b_rate - TOLERANCE_SE * se
        result['baseline_sign_agreement'] = b_rate
        result['baseline_utc'] = base.get('measured_utc')
        result['agreement_floor'] = floor
        if result['sign_agreement'] < floor:
            reasons.append('MODEL_DRIFTED: sign agreement %.1f%% is below the %.1f%% floor implied by '
                           'the baseline %.1f%% (n=%d, %.1f SE). The bench no longer reproduces the '
                           'account; a candidate verdict from it describes a different world.'
                           % (100 * result['sign_agreement'], 100 * floor, 100 * b_rate, b_n,
                              TOLERANCE_SE))

    result['verdict'] = 'OK' if not reasons else 'FAIL'
    result['reasons'] = reasons
    return result


def run(verbose: bool = True) -> dict:
    """The callable a candidate script must pass through before it is allowed to say KEEP."""
    bench = Bench()
    rows = load_live()
    result = judge(compare(bench, rows))
    if verbose:
        report(result)
    return result


def report(r: dict) -> None:
    print('=' * 78)
    print('LIVE CHECKPOINT -- does the model reproduce the account?   edge=%s' % r.get('edge'))
    print('=' * 78)
    print('  live trades attributed to the edge   %d' % r.get('n_live', 0))
    print('  the model could price                %d  (%.1f%%, floor %.0f%%)'
          % (r.get('n_priced', 0), 100 * r.get('coverage', 0.0), 100 * MIN_COVERAGE))
    if r.get('n_too_recent'):
        print('  newer than the price data            %d  (%.1f%%, ceiling %.0f%%) -- held out, not blind'
              % (r['n_too_recent'], 100 * r.get('too_recent_share', 0.0), 100 * MAX_TOO_RECENT))
    if r.get('n_priced'):
        print('  same sign on the same trade          %.1f%%' % (100 * r['sign_agreement']))
        if 'baseline_sign_agreement' in r:
            print('    baseline %.1f%% (measured %s), floor %.1f%%'
                  % (100 * r['baseline_sign_agreement'], r.get('baseline_utc'),
                     100 * r['agreement_floor']))
        print('  same exit reason                     %.1f%%' % (100 * r['exit_reason_agreement']))
        print('  stop rate    model %.1f%%   live %.1f%%'
              % (100 * r['model_stop_rate'], 100 * r['live_stop_rate']))
        print('  mean bps     model %+.1f    live %+.1f'
              % (r['model_mean_bps'], r['live_mean_bps']))
        print('  sd bps       model %6.0f    live %6.0f   (SE %.0f / %.0f)'
              % (r['model_sd_bps'], r['live_sd_bps'], r['model_se_bps'], r['live_se_bps']))
        need = r.get('live_n_for_t2')
        if need:
            print('  n for t=2.0  model %s    live %6.0f trades'
                  % (('%6.0f' % r['model_n_for_t2']) if r.get('model_n_for_t2') else '     -',
                     need))
            print("               -- the protocol's n>=150 reaches t=%.2f at this spread"
                  % (r['live_mean_bps'] / (r['live_sd_bps'] / math.sqrt(150.0))))
    for u in r.get('unpriced_examples', []):
        print('  UNPRICED  %-14s %s' % (u[0], u[1]))
    print('-' * 78)
    print('  VERDICT  %s' % r.get('verdict'))
    for reason in r.get('reasons', []):
        print('    %s' % reason)
    print('=' * 78)


def main() -> int:
    bench = Bench()
    rows = load_live()
    result = compare(bench, rows)

    if '--rebaseline' in sys.argv:
        if result.get('n_priced', 0) == 0:
            raise SystemExit('refusing to baseline a measurement of nothing')
        from datetime import datetime, timezone
        payload = {
            'measured_utc': datetime.now(timezone.utc).isoformat(),
            'edge': result['edge'],
            'n_priced': result['n_priced'],
            'n_live': result['n_live'],
            'coverage': result['coverage'],
            'sign_agreement': result['sign_agreement'],
            'exit_reason_agreement': result['exit_reason_agreement'],
            # Recorded but NOT gated on. Live beating the model on the same trades is the documented
            # state, not a defect: the account fills as maker at prices the model does not model, and
            # 2026-08-14 measured the same direction. Storing it means the next reader can see whether
            # the gap moved, without a threshold nobody can justify pretending it is a pass mark.
            'model_mean_bps': result['model_mean_bps'],
            'live_mean_bps': result['live_mean_bps'],
            'model_stop_rate': result['model_stop_rate'],
            'live_stop_rate': result['live_stop_rate'],
            'note': 'Re-baselining is a deliberate act. It redefines what "the model still agrees '
                    'with reality" means, so do it when the model has been improved on purpose -- '
                    'never to make a failing gate go green.',
        }
        os.makedirs(os.path.dirname(BASELINE), exist_ok=True)
        json.dump(payload, open(BASELINE, 'w', encoding='utf-8'), indent=1)
        print('baseline written: %s' % BASELINE)

    result = judge(result)
    if '--json' in sys.argv:
        print(json.dumps(result, indent=1, default=str))
    else:
        report(result)
    return 0 if result.get('verdict') == 'OK' else 1


if __name__ == '__main__':
    sys.exit(main())
