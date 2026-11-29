"""Re-sweep the axes that the dead-mark-cache era declared closed.

WHY. edge_has_no_tuning_headroom_left (2026-08-13) swept every axis and concluded there was nothing
left: "slots saturate exactly at 16", "the hold surface is a spike, not a plateau", "wider stops lose
on return-per-drawdown". 1,378 of the ledger's trials -- 32% -- were logged in that era, and it ended
on 2026-08-14 when the mark_price cache was found dead. That cache is the series the catastrophe stop
resolves against, so those sweeps were run with stops that largely did not fire.

One of that sweep's conclusions is ALREADY disproven. slot_plateau.py measured 14-28 in twos on the
corrected data: every point from 18 to 28 beats 16 on Sharpe, and 24 reaches t_NW 4.65 against a
Sidak bar of 4.38. "Slots saturate at 16" was an artefact of a 4-wide grid and a dead stop.

The hold claim has the SAME SHAPE -- "a spike, not a plateau" -- and was produced by the same sweep
on the same broken instrument, on a grid of 3/6/9/12 intervals. That is the claim this measures, on
the same fine spacing that dissolved the slot spike.

Judged on the ACCOUNT curve with Newey-West at lags=6 (a position opened at rebalance k is still open
through k+5 at a 48h hold on an 8h step). Every configuration is logged as a trial.
"""
import sys, math, statistics
from collections import defaultdict
from datetime import datetime, timezone
sys.path.insert(0, 'C:/APEX/product/research')
from bench import Bench, Data
import portfolio_sim as P

# THE LIVE CONFIGURATION IS READ, NOT RESTATED. `Bench.live_params()` opens the same
# edge_library.json the deployed system loads, so a config change propagates here by itself.
# This replaced a hand-copied literal that had to be maintained in nine files: shipping slots 24 on
# 2026-08-21 made eight of them lie, correcting all eight took a commit, and reverting to 16 the next
# day made six lie again in the opposite direction plus two that had been switched to simulate 24 as
# "live". Figures quoted in this file's own docstring were computed under whatever configuration was
# live when they were written and are statements about that configuration, not about today's.
LIVE = Bench.live_params()
d = Data()
_n, SIDAK = Bench.current_bar()
EMPIRICAL = 3.38


def nw_t(v, lags=6):
    """Newey-West t on the account curve, from the BENCH -- not a local copy.

    An earlier version of this file carried its own Bartlett-weighted implementation. It agreed with
    Bench.newey_west_se to the digit, which is exactly why it was worth deleting: a second copy that
    agrees today is a second copy that can drift tomorrow, and the whole point of having one bench is
    that a number means the same thing wherever it is quoted.

    lags=6 because a position opened at rebalance k is still open through k+5 (48h hold, 8h step).
    The overlap is the design, not a fitted parameter.
    """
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


HDR = ('%-24s%9s%8s%8s%9s%8s%7s%6s   %s'
       % ('configuration', 'CAGR', 'Sharpe', 'maxDD', 'worstMo', 't_NW', 'topQ%', 'negQ', 'clears'))


def run(label, log, **kw):
    r = P.simulate(data=d, **dict(LIVE, **kw))
    if r is None:
        print('%-24s   (too few periods)' % label, flush=True)
        return None
    qs = quarters(r)
    tot = sum(abs(x) for x in qs) or 1.0
    topq = abs(max(qs, key=abs)) / tot * 100
    negq = sum(1 for x in qs if x < 0)
    t = nw_t(r['rets'])
    cl = []
    if t == t and t > EMPIRICAL:
        cl.append('EMP')
    if t == t and t > SIDAK:
        cl.append('SIDAK')
    print('%-24s%8.1f%%%8.2f%7.1f%%%8.1f%%%8.2f%7.1f%4d/%-2d   %s'
          % (label, r['cagr'], r['sharpe'], r['max_dd'], r['worst_month'], t, topq, negq, len(qs),
             '+'.join(cl) if cl else '-'), flush=True)
    Bench.log_screen(log, n=len(r['rets']), mean_bps=r['cagr'], t_stat=(0.0 if t != t else t),
                     verdict='dead-mark-cache era re-sweep', note=label,
                     sharpe=r['sharpe'], max_dd=r['max_dd'])
    return r


print('bars: Sidak %.3f   empirical 3.38' % SIDAK)
print()
print('=' * 96)
print('THE HOLD SURFACE -- "a spike, not a plateau" was measured on 3/6/9/12 with a dead stop')
print('=' * 96)
print(HDR)
print('-' * 96)
for h in (2, 3, 4, 5, 6, 7, 8, 9, 12):
    run('hold %dh (%d intervals)' % (h * 8, h), 'resweep hold=%d' % h, hold=h)

print()
print('=' * 96)
print('STOP WIDTH -- "wider stops lose on return-per-drawdown", measured while stops barely fired')
print('=' * 96)
print(HDR)
print('-' * 96)
for s in (800.0, 1200.0, 1600.0, 2000.0, 2400.0, 3200.0):
    run('stop %d bps' % s, 'resweep stop=%d' % s, stop=s)

print()
print('=' * 96)
print('THRESHOLD -- thr>2 is the known 2025Q3-spike trap; included so the trap stays visible')
print('=' * 96)
print(HDR)
print('-' * 96)
for v in (1.0, 1.5, 2.0, 2.5, 3.0):
    run('threshold %.1f bps' % v, 'resweep thr=%.1f' % v, thr=v)

print()
print('trials after: %d' % Bench.trials_count())
