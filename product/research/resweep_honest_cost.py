"""Do the live parameters still hold once stops cost what they actually cost?

WHY NOW. Every parameter on `measured-surface.md` was chosen with stop slippage modelled at 35.0 bps.
On 2026-08-23 it was measured for the first time at the live width: **109.6 bps, n=33**. On the
incumbent that is CAGR 53.1% -> 39.9% and t_NW 1.83 -> 1.51. A cost change of that size on exits
that end ~20% of trades is a mechanical reason an optimum could move, so the settled axes deserve
one re-check on the corrected instrument. This is a re-test triggered by a known instrument change,
not a fishing trip.

WHICH AXES ARE COHERENT, AND THE ONE THAT IS NOT.

`load_calibration` refuses a measurement taken at a different stop width -- correctly, because
slippage at a 75 bps stop and at a 1600 bps stop are different quantities. The account has only ever
traded 1600 (34 stop closes there, 1 at 150), so 1600 is the ONLY width with measured slippage.

  thr / hold / slots / risk / neutrality   stop width is unchanged along the axis, so 109.6 bps
                                           applies to every point equally. COHERENT.
  stop width                               only 1600 gets the measurement; every other point falls
                                           back to 35.0. The live setting would carry a ~75 bps
                                           handicap its neighbours do not, and the sweep would
                                           "discover" that a wider stop is better -- an artefact
                                           manufactured entirely by which point happens to have
                                           evidence. NOT SWEEPABLE, and it will not become sweepable
                                           by waiting: measuring slippage at another width requires
                                           TRADING at that width.

That asymmetry is worth stating loudly, because the naive sweep runs fine and produces a confident
table pointing the wrong way.

Logs no trial: this compares the incumbent against variants of itself at account level. It is not a
screen of the return data for a new hypothesis.
"""
from __future__ import annotations

import os
import sys
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import Bench, CostModel, Data  # noqa: E402
import portfolio_sim as P  # noqa: E402


def decompose(r):
    q = defaultdict(lambda: 1.0)
    c = r['curve']
    for i in range(1, len(c)):
        t, e = c[i]
        prev = c[i - 1][1]
        if prev > 0:
            d = datetime.fromtimestamp(t / 1000, timezone.utc)
            q['%dQ%d' % (d.year, (d.month - 1) // 3 + 1)] *= e / prev
    v = {k: x - 1.0 for k, x in q.items()}
    neg = sum(1 for x in v.values() if x < 0)
    tot = sum(abs(x) for x in v.values())
    top = (max(abs(x) for x in v.values()) / tot) if tot > 0 else float('nan')
    return neg, len(v), top


def row(label, r, live=False):
    neg, tot, top = decompose(r)
    t = Bench._t(r['rets'], 6)[2] if len(r['rets']) >= 30 else float('nan')
    return ('  %-18s %7.1f%% %7.2f %7.1f%% %7.2f   %d/%-3d %6.0f%% %6.1f%s'
            % (label, r['cagr'], r['sharpe'], r['max_dd'], t, neg, tot, top * 100,
               r.get('avg_open', float('nan')), '   <-- LIVE' if live else ''))


def sweep(d, cfg, axis, values):
    print()
    print('%s   (stop fixed at %.0f, so measured slippage applies to every point)'
          % (axis.upper(), cfg['stop']))
    print('  %-18s %8s %7s %8s %7s %7s %7s %6s'
          % ('value', 'CAGR', 'Sharpe', 'maxDD', 't_NW', 'negQ', 'topQ', 'open'))
    print('  ' + '-' * 82)
    for v in values:
        c = dict(cfg)
        c[axis] = v
        r = P.simulate(data=d, **c)
        if r is None:
            print('  %-18s simulation returned nothing' % v)
            continue
        print(row(str(v), r, live=(v == cfg[axis])))


def main():
    cfg = Bench.live_params()
    d = Data()
    CostModel.load_calibration(stop_bps=cfg['stop'], verbose=True)
    print('=' * 96)
    print('LIVE PARAMETERS RE-CHECKED ON THE HONEST COST')
    print('  live config (read from the deployed file): %s' % cfg)
    print('=' * 96)

    base = P.simulate(data=d, **cfg)
    print()
    print('  %-18s %8s %7s %8s %7s %7s %7s %6s'
          % ('', 'CAGR', 'Sharpe', 'maxDD', 't_NW', 'negQ', 'topQ', 'open'))
    print(row('INCUMBENT', base, live=True))

    sweep(d, cfg, 'thr', [1.0, 1.5, 2.0, 3.0, 4.0])
    sweep(d, cfg, 'hold', [3, 4, 6, 8, 10])
    sweep(d, cfg, 'max_concurrent', [12, 16, 20, 24, 28])

    print()
    print('STOP WIDTH IS DELIBERATELY NOT SWEPT. Slippage is measured only at 1600 (n=33); every')
    print('other width falls back to 35.0 bps, so the live setting would carry a ~75 bps handicap')
    print('its neighbours do not and the table would point at a wider stop for no reason but which')
    print('point has evidence. Measuring another width requires trading at it.')
    print('=' * 96)


if __name__ == '__main__':
    main()
