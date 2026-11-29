"""Is 24 slots a spike, or did a coarse grid sample a plateau badly?

WHY THIS EXISTS. The slot sweep tested 12/16/20/24/30 and read Sharpe 1.26 / 1.33 / 1.78 / 2.60 /
2.15. On that grid 24 looks like a spike, and "a peak that vanishes on either side of itself" is the
one objection that survived the 2026-08-18 bar correction -- it was the ONLY thing left standing
between 24 slots and production.

But a spike and a plateau are indistinguishable at 4-wide spacing. If the true surface is flat from
18 to 28 with ordinary sampling noise on top, the coarse grid produces exactly the picture above and
the word "spike" is a description of the grid, not of the edge.

This resolves it the only way it can be resolved: measure the points in between. Two outcomes, both
decisive.

  * The neighbours of 24 are poor and 24 stands alone  -> the spike is real, do not ship.
  * The whole 18-28 band is high and flat              -> the peak was a sampling artefact, and the
                                                          choice among them is arbitrary, so pick on
                                                          drawdown and feasibility, not on Sharpe.

DISCIPLINE. Account-level t only (per-basket is inflated ~1.65x by overlapping holds). Every
configuration is logged as a trial -- looking costs something and it is not made cheaper by hiding.
Quarter decomposition on every row, because a headline that survives every aggregate can still die
there.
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
_n, _sidak = Bench.current_bar()
print('trials before: %d   Sidak bar: %.3f   EMPIRICAL bar (null_bar.py, 200 perms): 3.38'
      % (_n, _sidak), flush=True)


def acct_t(r):
    v = r['rets']
    if len(v) < 30:
        return float('nan')
    sd = statistics.pstdev(v)
    return statistics.mean(v) / (sd / math.sqrt(len(v))) if sd > 0 else float('nan')


def quarters(r):
    q = defaultdict(lambda: 1.0)
    c = r['curve']
    for i in range(1, len(c)):
        t, e = c[i]
        _, e0 = c[i - 1]
        if e0 <= 0:
            continue
        dt = datetime.fromtimestamp(t / 1000, timezone.utc)
        q['%dQ%d' % (dt.year, (dt.month - 1) // 3 + 1)] *= (e / e0)
    return {k: (v - 1) * 100 for k, v in sorted(q.items())}


HDR = ('%-14s%9s%8s%8s%9s%7s%8s%7s%6s' %
       ('slots', 'CAGR', 'Sharpe', 'maxDD', 'worstMo', 'open', 'acct t', 'topQ%', 'negQ'))
print()
print('=' * 92)
print('FINE SLOT GRID -- every point between the coarse ones')
print('=' * 92)
print(HDR)
print('-' * len(HDR))

rows = []
for v in (14, 16, 18, 20, 22, 24, 26, 28):
    r = P.simulate(data=d, **dict(LIVE, max_concurrent=v))
    if r is None:
        print('%-14d   (too few periods)' % v, flush=True)
        continue
    q = quarters(r)
    vals = list(q.values())
    tot = sum(abs(x) for x in vals) or 1.0
    topq = abs(max(vals, key=abs)) / tot * 100
    negq = sum(1 for x in vals if x < 0)
    t = acct_t(r)
    rows.append((v, r['cagr'], r['sharpe'], r['max_dd'], t, topq, negq, len(vals)))
    print('%-14d%8.1f%%%8.2f%7.1f%%%8.1f%%%7.1f%8.2f%7.1f%4d/%-2d'
          % (v, r['cagr'], r['sharpe'], r['max_dd'], r['worst_month'], r['avg_open'],
             t, topq, negq, len(vals)), flush=True)
    Bench.log_screen('slots fine grid %d' % v, n=len(r['rets']), mean_bps=r['cagr'],
                     t_stat=(0.0 if t != t else t), verdict='plateau probe',
                     note='slot plateau test', sharpe=r['sharpe'], max_dd=r['max_dd'])

print()
print('=' * 92)
print('VERDICT')
print('=' * 92)
band = [x for x in rows if 18 <= x[0] <= 28]
if not band:
    print('  no band measured')
else:
    sh = [x[2] for x in band]
    peak = max(band, key=lambda x: x[2])
    spread = (max(sh) - min(sh)) / (statistics.mean(sh) or 1.0) * 100
    print('  band 18-28: Sharpe %.2f - %.2f (spread %.0f%% of mean), peak at %d slots'
          % (min(sh), max(sh), spread, peak[0]))
    base = [x for x in rows if x[0] == 16]
    if base:
        print('  incumbent 16 slots: Sharpe %.2f, CAGR %.1f%%' % (base[0][2], base[0][1]))
        if min(sh) > base[0][2]:
            print('  EVERY point in the band beats the incumbent -> the direction is not a spike,')
            print('  whatever the peak does. Choose within the band on drawdown and feasibility.')
        else:
            print('  parts of the band do NOT beat the incumbent -> the coarse grid was flattering.')
    if spread < 25:
        print('  Sharpe varies less than 25%% across the band -> PLATEAU. "24 is a spike" was a')
        print('  statement about a 4-wide grid, not about the edge.')
    else:
        print('  Sharpe varies more than 25%% across the band -> the peak is real and narrow.')
print()
print('trials after: %d' % Bench.trials_count())
