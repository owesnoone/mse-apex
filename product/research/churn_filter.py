"""Does open-interest PATH say where the live edge fails? Two pre-registered gates, account level.

CONTEXT. `oi_churn` is dead as a standalone cross-sectional signal — 26 hypotheses, zero survivors,
24 of them below the cost floor (2026-08-23, measured-surface.md). That does not settle the filter
question, and the distinction is real: a standalone signal needs directional spread of its own, a
filter needs only to identify where SOMEONE ELSE's signal stops working. A feature can have no
predictive spread and still mark unreliable ground.

WHY IT IS WORTH ONE MORE LOOK. `regime_gates_on_incumbent_rejected` records sixteen gates tried on
the live edge, all rejected — and one of them was OI-HIGH. But that gate read the OI *level* at the
8h stamp. The *path* inside the window could not be computed at all until `oi_churn.py`, so this is a
different quantity on an axis that was previously unreachable, not a re-run.

BOTH DIRECTIONS ARE DECLARED BEFORE RUNNING, and both are reported whatever comes back. Each is
defensible a priori, which is exactly why picking the winner afterwards would be fishing:

  H1  EXCLUDE HIGH churn — positioning being built and unwound inside the window is unstable ground,
      so the funding signal read at the print is less likely to survive the hold.
  H2  EXCLUDE LOW churn  — a symbol whose OI does not move is stale or illiquid, and the funding
      print may be a stub rather than real crowding.

Cutoffs are cross-sectional quintiles recomputed at every rebalance, so the gate adapts to the
regime rather than pinning an absolute churn level — the mistake `guard_pinned_to_absolute_scale`
catalogues.

HOW IT IS JUDGED, and the bar is deliberately not "beats baseline on one headline":

  * ACCOUNT LEVEL, via portfolio_sim's signal_override. A filter's per-trade improvement says
    nothing: one that raises average quality while starving a 16-slot book leaves slots empty, and
    empty slots compound nothing. That comment is already in portfolio_sim and it is why this hook
    exists.
  * QUARTER DECOMPOSITION. Three of the sixteen rejected gates showed big CAGR and were carried
    49-58% by ONE quarter; return-per-drawdown ranked them ABOVE the incumbent and only the quarter
    table saw the trap.
  * Must not cost drawdown or add losing quarters to buy return.

Logs no trial by itself — it is an account-level comparison of the incumbent against two variants of
itself, not a screen of the return data for a new hypothesis. If either arm is taken further it gets
logged then.
"""
from __future__ import annotations

import os
import statistics
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import Bench, Data, funding_signal  # noqa: E402
from oi_churn import OiChurn  # noqa: E402
import portfolio_sim as P  # noqa: E402

QUINTILE = 0.20


def quarters(res):
    """{quarter: return} from the equity curve, plus the losing count and top-quarter share."""
    q = defaultdict(lambda: 1.0)
    c = res['curve']
    for i in range(1, len(c)):
        t, e = c[i]
        prev = c[i - 1][1]
        if prev > 0:
            key = '%dQ%d' % (datetime.fromtimestamp(t / 1000, timezone.utc).year,
                             (datetime.fromtimestamp(t / 1000, timezone.utc).month - 1) // 3 + 1)
            q[key] *= (e / prev)
    rets = {k: v - 1.0 for k, v in q.items()}
    neg = sum(1 for v in rets.values() if v < 0)
    tot = sum(abs(v) for v in rets.values())
    top = (max(abs(v) for v in rets.values()) / tot) if tot > 0 else float('nan')
    return rets, neg, top


def nw_t(res):
    v = res['rets']
    return Bench._t(v, 6)[2] if len(v) >= 30 else float('nan')


def churn_gate(base_sig, churn, universe, mode):
    """Wrap the live signal: zero it when the symbol's churn falls in the excluded quintile.

    The cutoff is recomputed per rebalance from the symbols that actually have a signal, so the gate
    is relative to what was on offer that day rather than to an absolute level.
    """
    cache = {}

    def sig(data, sym, t):
        s = base_sig(data, sym, t)
        if s == 0:
            return 0
        cut = cache.get(t)
        if cut is None:
            vals = []
            for other in universe:
                if base_sig(data, other, t) == 0:
                    continue
                v = churn.value(other, 'oi_churn', t)
                if v is not None:
                    vals.append(v)
            if len(vals) < 10:
                cache[t] = (None, None)
                return s
            vals.sort()
            cut = (vals[int(QUINTILE * len(vals))], vals[int((1 - QUINTILE) * len(vals))])
            cache[t] = cut
        lo, hi = cut
        if lo is None:
            return s
        v = churn.value(sym, 'oi_churn', t)
        if v is None:
            return s                      # unknown churn is not evidence -- do not gate on absence
        if mode == 'exclude_high' and v >= hi:
            return 0
        if mode == 'exclude_low' and v <= lo:
            return 0
        return s

    return sig


def row(label, r):
    if r is None:
        return '%-22s  simulation returned nothing' % label
    _q, neg, top = quarters(r)
    return ('%-22s  CAGR %7.1f%%  Sharpe %5.2f  maxDD %5.1f%%  t_NW %5.2f  negQ %2d  topQ %4.0f%%  open %4.1f'
            % (label, r['cagr'],
               r['sharpe'], r['max_dd'], nw_t(r), neg, top * 100, r.get('avg_open', float('nan'))))


def main():
    cfg = Bench.live_params()
    print('=' * 118)
    print('OI CHURN AS A GATE ON THE LIVE EDGE -- account level, both directions pre-registered')
    print('  live config read from the deployed file: %s' % cfg)
    print('=' * 118)

    d = Data()
    churn = OiChurn()
    print('churn symbols: %d' % len(churn.series))

    base = P.simulate(data=d, **cfg)
    print()
    print(row('INCUMBENT', base))

    arms = {}
    from bench import Capacity, tradeable_universe
    uni = tradeable_universe(d, Capacity(d), None)
    for mode in ('exclude_high', 'exclude_low'):
        sig = churn_gate(funding_signal(cfg['thr'], invert=True), churn, uni, mode)
        r = P.simulate(data=d, signal_override=sig, **cfg)
        print(row(mode, r))
        arms[mode] = r

    # THE QUARTER TABLE, NOT ITS SUMMARY. topQ collapses twelve numbers into one and three of the
    # sixteen gates already rejected passed every summary and died here.
    print()
    print('%-10s %10s %10s %10s' % ('quarter', 'incumbent', 'excl_high', 'excl_low'))
    qb, _n, _t = quarters(base)
    qh = quarters(arms['exclude_high'])[0] if 'exclude_high' in arms else {}
    ql = quarters(arms['exclude_low'])[0] if 'exclude_low' in arms else {}
    for k in sorted(set(qb) | set(ql)):
        print('%-10s %9.1f%% %9.1f%% %9.1f%%'
              % (k, qb.get(k, float('nan')) * 100, qh.get(k, float('nan')) * 100,
                 ql.get(k, float('nan')) * 100))

    print()
    print('A gate is only interesting if it beats the incumbent on the headline AND does not buy that')
    print('with drawdown or an extra losing quarter, AND is not carried by one quarter. Three of the')
    print('sixteen gates already rejected looked good on return-per-drawdown and died on topQ.')
    print('=' * 118)


if __name__ == '__main__':
    main()
