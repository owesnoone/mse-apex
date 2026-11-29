"""Do today's axis confirmations survive at 24 slots?

> MOOT AS A DECISION, KEPT AS A MEASUREMENT (2026-08-22). 24 slots shipped on 08-21 and was
> reverted on 08-22: the sizing model behind it REFUSED entries at the gross ceiling where
> SizePortfolio SCALES them, and corrected, 24 loses to 16. "24 slots is the change actually on
> the table" below is no longer true. The finding this file produced -- that the axes hold at a
> different slot count, so slots is a genuine one-parameter change -- is unaffected by which slot
> count is live, which is why it stays.

WHY THIS EXISTS. On 2026-08-18 the threshold, hold and stop axes were re-swept on corrected data and
all three confirmed the live values. Every one of those sweeps was run AT 16 SLOTS.

Hours later the neutrality x slots grid showed those two axes interact at -0.99 Sharpe: tightening
neutrality helps at 16 slots and hurts badly at 24. So "confirmed at 16 slots" is not the same
statement as "confirmed", and 24 slots is the change actually on the table.

This re-runs the three confirmed axes at 24 slots. Two outcomes, both worth having:
  * the same values win  -> the confirmations were about the axis, not the slot count, and the
                            24-slot change carries no hidden re-tuning with it.
  * different values win -> raising slots is not a one-line config change, and anyone who shipped it
                            alone would have been running a config tuned for a different slot count.

Account-level, Newey-West lags=6, quarter decomposition. Every cell is a trial.
"""
import sys, math, statistics
from collections import defaultdict
from datetime import datetime, timezone
sys.path.insert(0, 'C:/APEX/product/research')
from bench import Bench, Data
import portfolio_sim as P

BASE24 = dict(thr=2.0, hold=6, stop=1600.0, max_concurrent=24, risk_pct=6.0,
              net_limit_pct=20.0, max_gross_pct=85.0)
d = Data()
_n, SIDAK = Bench.current_bar()
EMPIRICAL = 3.38


def nw_t(v, lags=6):
    if len(v) < 30:
        return float('nan')
    return Bench._t(v, lags)[2]


def quarters(r):
    q = defaultdict(lambda: 1.0)
    c = r['curve']
    for i in range(1, len(c)):
        t, e = c[i]
        _, e0 = c[i - 1]
        if e0 > 0:
            dt = datetime.fromtimestamp(t / 1000, timezone.utc)
            q['%dQ%d' % (dt.year, (dt.month - 1) // 3 + 1)] *= (e / e0)
    return [(v - 1) * 100 for v in q.values()]


HDR = ('%-26s%9s%8s%8s%9s%8s%6s   %s'
       % ('configuration @ 24 slots', 'CAGR', 'Sharpe', 'maxDD', 'worstMo', 't_NW', 'negQ', 'clears'))


def run(label, log, live_value, **kw):
    r = P.simulate(data=d, **dict(BASE24, **kw))
    if r is None:
        print('%-26s   (too few periods)' % label, flush=True)
        return None
    qs = quarters(r)
    negq = sum(1 for x in qs if x < 0)
    t = nw_t(r['rets'])
    cl = []
    if t == t and t > EMPIRICAL:
        cl.append('EMP')
    if t == t and t > SIDAK:
        cl.append('SIDAK')
    star = '  <- live value' if live_value else ''
    print('%-26s%8.1f%%%8.2f%7.1f%%%8.1f%%%8.2f%4d/%-2d   %s%s'
          % (label, r['cagr'], r['sharpe'], r['max_dd'], r['worst_month'], t, negq, len(qs),
             '+'.join(cl) if cl else '-', star), flush=True)
    Bench.log_screen(log, n=len(r['rets']), mean_bps=r['cagr'], t_stat=(0.0 if t != t else t),
                     verdict='axis re-check at 24 slots', note=label,
                     sharpe=r['sharpe'], max_dd=r['max_dd'])
    return (r['sharpe'], r['max_dd'], negq, t, len(r['rets']))


for title, key, values, live in (
        ('THRESHOLD at 24 slots', 'thr', (1.0, 1.5, 2.0, 2.5, 3.0), 2.0),
        ('HOLD at 24 slots', 'hold', (4, 5, 6, 7, 8), 6),
        ('STOP WIDTH at 24 slots', 'stop', (800.0, 1200.0, 1600.0, 2400.0, 3200.0), 1600.0)):
    print()
    print('=' * 92)
    print(title)
    print('=' * 92)
    print(HDR)
    print('-' * 92)
    best = None
    live_sharpe = None
    n_obs = 0
    for v in values:
        if key == 'hold':
            label = 'hold %dh' % (v * 8)
        elif key == 'stop':
            label = 'stop %d bps' % v
        else:
            label = 'threshold %.1f bps' % v
        got = run(label, 'at24 %s=%s' % (key, v), v == live, **{key: v})
        if got and v == live:
            live_sharpe, n_obs = got[0], got[4]
        if got and (best is None or got[0] > best[1][0]):
            best = (v, got)
    if best and live_sharpe is not None:
        # RANKING ON A SINGLE METRIC WITH NO MARGIN IS THE DEFECT THIS PROJECT KEEPS FIXING.
        # The first version of this printed "DIFFERENT WINNER: 3200 (live is 1600)" on a Sharpe
        # difference of 0.01, while 3200 was worse on BOTH risk measures -- maxDD 27.1% against 20.7%
        # and 1 losing quarter against 0. 2*SE(Sharpe) on these series is about 0.06, so 0.01 is not a
        # winner, it is a tie printed as a verdict. Same correction as the blend rule in
        # test_hunt_candidates.py, made the same day for the same reason.
        se = math.sqrt((1.0 + (live_sharpe ** 2) / 2.0) / max(n_obs, 3))
        margin = 2.0 * se
        gap = best[1][0] - live_sharpe
        if best[0] == live or gap <= margin:
            mark = ('THE LIVE VALUE HOLDS' if best[0] == live else
                    'tie -- %s leads by %+.2f, inside the %.2f noise margin' % (best[0], gap, margin))
        else:
            mark = 'DIFFERENT WINNER: %s beats live by %+.2f (margin %.2f)' % (best[0], gap, margin)
        print('  best Sharpe on this axis at 24 slots: %s  ->  %s' % (best[0], mark))

print()
print('trials after: %d' % Bench.trials_count())
