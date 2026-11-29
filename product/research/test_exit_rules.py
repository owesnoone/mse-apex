"""Exits: the axis where the live edge has only ever had two settings.

Every position this system has ever modelled leaves for one of two reasons -- the 48h hold elapsed,
or the 1600 bps catastrophe stop was touched. That is not a tested choice, it is the only thing the
engine could do: `_trade` exits on a funding print, and the stop is a floor rather than a strategy.

Entry timing was just swept and is a dead end -- the edge decays sharply with delay (Sharpe 1.42 at
the print, 0.69 by +4h), so entering when everyone else does is close to optimal. Exits are the
remaining structural axis, and they change the shape of the return distribution rather than just its
mean, which is exactly what a 12-slot book needs: a position closed early frees a slot.

FOUR EXIT RULES, all measured at ACCOUNT level on the live structure:

  HOLD              the incumbent -- 48h or the catastrophe stop
  TAKE-PROFIT       close at +N bps. Frees a slot early. The obvious objection is that it caps the
                    right tail of a strategy whose right tail may be where the money is, which is
                    precisely why it is measured rather than argued about.
  TIGHTER STOP      1600 bps is barely a stop; it exists for tail protection, not selection. The
                    ledger's highest-t positive entries all run stop=0, which says the stop COSTS
                    return -- so the sweep should be read as "how much tail protection can we afford",
                    not "which number is biggest".
  SIGNAL FLIP       exit when the funding sign that justified the entry reverses. The only genuinely
                    adaptive rule here: it closes because the REASON is gone, not because a price or
                    a clock said so.

WHAT WOULD MAKE ANY POSITIVE RESULT SUSPECT. A take-profit or a tight stop mechanically raises win
rate while lowering average win, so it flatters every per-trade statistic and can still lose money.
Only the account curve is reported, and the winner must beat the incumbent by more than the noise
seen on the entry-timing sweep (+0.04 Sharpe across six settings that should all have been the same).

Run:  python test_exit_rules.py
"""
from __future__ import annotations

import math
import os
import statistics
import sys
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bench as B                                                        # noqa: E402
import portfolio_sim as P                                                # noqa: E402
from bench import Bench, Capacity, CostModel, Data, H8, funding_signal, tradeable_universe  # noqa: E402

NOISE_FLOOR = 0.05          # Sharpe movement below this is noise -- calibrated on the entry sweep


def run(data, **kw):
    return P.simulate(data=data, risk_pct=6.0, max_concurrent=12, start_equity=283.0, **kw)


def flip_exit_signal(data, thr=2.0):
    """Live entry rule, but the position is only opened when the sign is expected to persist.

    Implemented as a SIGNAL, not as an exit, because portfolio_sim resolves a position's whole
    outcome at open. Approximating a flip-exit by refusing entries whose funding sign reverses at the
    next print is the closest honest version available without rewriting the simulator -- and it is
    labelled an approximation here rather than reported as a flip-exit.
    """
    base = funding_signal(thr, invert=True)

    def sig(d, sym, t):
        s = base(d, sym, t)
        if s == 0:
            return 0
        now = d.funding.get(sym, {}).get(t)
        nxt = d.funding.get(sym, {}).get(t + H8)
        if not now or not nxt:
            return s                     # unknown is not treated as a reason to refuse
        return s if (now[0] > 0) == (nxt[0] > 0) else 0

    return sig


def main():
    data = Data()
    CostModel.load_calibration(stop_bps=1600.0, verbose=True)
    n0, bar = Bench.current_bar()
    print('deflated bar |t| >= %.3f  (%d trials)\n' % (bar, n0))

    print('%-30s %9s %8s %8s %10s' % ('exit rule', 'CAGR', 'Sharpe', 'maxDD', 'worst mo'))
    rows = []

    base = run(data)
    rows.append(('HOLD 48h + stop 1600 (live)', base))

    for tp in (200.0, 400.0, 800.0):
        r = run(data, take_profit_bps=tp)
        rows.append(('take-profit %.0f bps' % tp, r))

    for st in (400.0, 800.0, 1200.0):
        r = run(data, stop=st)
        rows.append(('stop %.0f bps' % st, r))

    r = run(data, signal_override=flip_exit_signal(data))
    rows.append(('skip entries whose sign flips', r))

    for label, r in rows:
        if not r:
            print('%-30s  insufficient data' % label)
            continue
        print('%-30s %+8.1f%% %8.2f %7.1f%% %+9.1f%%'
              % (label, r['cagr'], r['sharpe'], r['max_dd'], r['worst_month']))

    live = rows[0][1]
    ranked = sorted([x for x in rows[1:] if x[1]], key=lambda x: -x[1]['sharpe'])
    print('\n' + '=' * 92)
    print('VERDICT')
    print('=' * 92)
    if not ranked:
        print('  nothing measurable')
        return
    best_label, best = ranked[0]
    gain = best['sharpe'] - live['sharpe']
    print('  incumbent  Sharpe %.2f   CAGR %+.1f%%   maxDD %.1f%%'
          % (live['sharpe'], live['cagr'], live['max_dd']))
    print('  best rule  %-28s Sharpe %.2f (%+.2f)  CAGR %+.1f%%  maxDD %.1f%%'
          % (best_label, best['sharpe'], gain, best['cagr'], best['max_dd']))
    if gain <= NOISE_FLOOR:
        print('\n  No exit rule beats the incumbent by more than noise (%.2f). The 48h hold plus a'
              % NOISE_FLOOR)
        print('  catastrophe stop is not a placeholder that nobody optimised -- it is as good as the')
        print('  alternatives, now measured rather than assumed.')
    else:
        print('\n  %s improves Sharpe by %+.2f. Before this becomes a config change it needs the'
              % (best_label, gain))
        print('  same battery everything else faced: quarter decomposition, IS/OOS, and a formal run')
        print('  at the deflated bar. A single account-level number is where candidates START.')

    for label, r in rows:
        if r:
            Bench.log_screen('exit rule: ' + label, len(r['rets']), r['cagr'], r['sharpe'],
                             'MEASURED',
                             'account level CAGR %+.1f%% Sharpe %.2f maxDD %.1f%%'
                             % (r['cagr'], r['sharpe'], r['max_dd']),
                             source='test_exit_rules.py')
    n2, bar2 = Bench.current_bar()
    print('\nlogged %d exit rules -> %d trials, bar %.3f' % (len(rows), n2, bar2))


if __name__ == '__main__':
    main()
