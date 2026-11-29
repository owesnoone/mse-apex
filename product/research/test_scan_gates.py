"""Do the scan's two new gates actually refuse what they were built to refuse?

A gate that cannot be shown failing is not a gate. Both of these were added on 2026-08-27 in response
to a specific, measured defect, so both are checked against that defect rather than against a
hypothetical:

1. **A composite must contain every source it names.** `composite()` defaulted `need` to half the
   sources, so `depth_liq+funding+ofi+price` fired wherever any TWO were present. `depth_*` begins
   2026-04 and `ofi`/`flow_*` 2026-02, while `funding`/`price` run from 2023, so across ~90% of the
   history that four-source composite WAS `funding+price` under a four-source name. On the
   2026-08-27 scan the entire top of the promoted list had this shape, led by a apparently
   uncorrelated CAGR 88.5% / Sharpe 1.62.

2. **Fewer than MIN_QUARTERS quarters is not testable.** `top_share` and `agree` are the two checks
   that do the real work here and both are computed over quarters; on five of them a single quarter
   is 20% of the result by construction, so a concentration test rejecting above 40% cannot fire.

Run:  python product/research/test_scan_gates.py
"""
from __future__ import annotations

import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import edge_engine as E
from edge_engine import EdgeEngine

SHORT = ('depth_liq', 'ofi', 'flow_large', 'depth_imb', 'depth_imb5', 'flow_count')
LONG = ('funding', 'price', 'premium')


def coverage_of(eng, source_name, stride=37):
    """Fraction of the (symbol, time) grid on which this raw source has a value at all.

    SAMPLED, NOT EXHAUSTIVE, and the first version of this file was not -- it walked all ~7,000 grid
    times against all ~700 symbols for each of a dozen sources, about 59 million source lookups, and
    it was still running an hour later having printed nothing. A diagnostic that costs more than the
    thing it is checking does not get run, and a check that does not get run is not a check.

    A stride over the time axis is sound here because the quantity is a coverage RATIO and what it
    has to distinguish is 90%-of-history from 10%-of-history -- three orders of magnitude more than
    the sampling error. The stride is coprime with nothing in particular on purpose: 37 does not
    divide the 8h grid, the funding day or the quarter, so it cannot land on a periodic artefact.
    """
    src = eng.sources()[source_name]
    times = eng.data.times[::stride]
    seen = 0
    for t in times:
        for sym in eng.universe:
            if src(sym, t) is not None:
                seen += 1
    return seen / max(1, len(times) * len(eng.universe))


def main():
    eng = EdgeEngine()
    failures = []

    print('\n[1] RAW SOURCE COVERAGE -- which of these can span the history at all')
    cov = {}
    for name in LONG + SHORT:
        cov[name] = coverage_of(eng, name)
        print('    %-12s %6.1f%%' % (name, cov[name] * 100))
    if not (cov['funding'] > 3 * max(cov[s] for s in SHORT)):
        failures.append('the short-history sources are no longer short -- this test is measuring '
                        'nothing and its thresholds need revisiting, not silencing')

    print('\n[2] THE COMPOSITE THAT LED THE PROMOTED LIST MUST NOW BE REFUSED')
    combo = ('depth_liq', 'funding', 'ofi', 'price')
    sc = eng.composite(combo)
    res = eng.screen('+'.join(combo), sc, offset=0, min_cov=0.10)
    why = eng._refusals[-1][1] if (res is None and eng._refusals) else ''
    print('    depth_liq+funding+ofi+price -> %s'
          % ('refused: ' + why if res is None else
             'SCREENED n=%d t=%.2f quarters=%d  <-- STILL PASSING'
             % (res['n'], res['t'], res['quarters'])))
    if res is not None:
        failures.append('a four-source composite spanning two of its sources still screens')
    # REFUSED FOR THE RIGHT REASON, not merely refused. The cost floor and the coverage minimum
    # predate today and reject plenty on their own; if one of them is what stops this composite then
    # the gate under test never fired, and this check would pass with both gates reverted.
    elif not ('min_cov' in why or 'MIN_QUARTERS' in why or 'rebalances' in why):
        failures.append('the composite was refused by a PRE-EXISTING gate (%s), so neither gate added '
                        'today was exercised -- this check is passing vacuously' % why)

    print('\n[3] A COMPOSITE WHOSE SOURCES ALL SPAN THE HISTORY MUST STILL SCREEN')
    combo2 = ('funding', 'price')
    res2 = eng.screen('+'.join(combo2), eng.composite(combo2), offset=0, min_cov=0.10)
    why2 = eng._refusals[-1][1] if (res2 is None and eng._refusals) else ''
    print('    funding+price -> %s'
          % ('screened n=%d t=%.2f quarters=%d' % (res2['n'], res2['t'], res2['quarters'])
             if res2 is not None else 'refused: ' + why2))
    # A REFUSAL IS ONLY A TEST FAILURE IF ONE OF THE NEW GATES CAUSED IT. The pre-existing gates --
    # the cost floor and the coverage minimum -- are allowed to reject this pair and always were;
    # treating any refusal as a regression would make this test fail for the engine working.
    if res2 is None and ('MIN_QUARTERS' in why2 or 'min_cov' in why2):
        failures.append('funding+price refused by a gate added today (%s) -- it rejects a hypothesis '
                        'whose sources both span the history' % why2)
    elif res2 is not None and res2['quarters'] < E.MIN_QUARTERS:
        failures.append('funding+price screened with %d quarters, below MIN_QUARTERS=%d'
                        % (res2['quarters'], E.MIN_QUARTERS))

    print('\n[4] AN EXPLICIT min_present STILL OVERRIDES -- the gate is a default, not a wall')
    res3 = eng.screen('any2:' + '+'.join(combo), eng.composite(combo, min_present=2),
                      offset=0, min_cov=0.10)
    print('    depth_liq+funding+ofi+price with min_present=2 -> %s'
          % ('screened n=%d quarters=%d' % (res3['n'], res3['quarters']) if res3 is not None
             else 'refused'))

    print('\n[5] THE PROMOTION ROW CARRIES THE METRICS THAT KILL CANDIDATES HERE')
    baseline = eng.baseline_account()
    row = eng._promotion_row(res2 or {'name': 'funding+price', 't': 0.0, 'mean': 0.0},
                             eng.account_check(eng.composite(combo2), offset=0, baseline=baseline))
    for k in ('t_nw', 'max_dd', 'neg_q', 'n_q', 'top_q', 'cagr', 'sharpe', 'corr_vs_baseline'):
        print('    %-18s %s' % (k, row.get(k)))
    missing = [k for k in ('t_nw', 'max_dd', 'neg_q', 'top_q') if row.get(k) is None]
    if missing:
        failures.append('promotion row is missing %s -- the scan would hand a human CAGR and Sharpe, '
                        'the two metrics that ranked every rejected regime gate ABOVE the incumbent'
                        % ', '.join(missing))

    print('\n' + '=' * 80)
    if failures:
        for f in failures:
            print('FAIL  ' + f)
        return 1
    print('PASS  both gates refuse the measured defect and pass the testable case')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
