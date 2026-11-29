"""The neutrality axis on corrected data, and whether it survives at 24 slots.

WHY. measured-surface.md carries two unshipped candidates: slots 20-30, and a neutrality limit of 10%
instead of the live 20%. Slots got the full treatment on 2026-08-18 -- fine grid, Newey-West, the
empirical bar -- and came out clearing even the strict Sidak line. Neutrality never did. Its numbers
(CAGR 93.4%, Sharpe 1.47, t 2.45) were measured before the mark cache and universe corrections.

AND A QUESTION NOBODY ASKED. Both axes were swept ONE AT A TIME against the live config. That is only
valid if they do not interact, which is exactly the kind of assumption this project keeps finding to
be wrong. Neutrality is enforced by scaling the heavy side down; slots decide how many names carry
the exposure. A tighter neutrality limit with more slots is a different animal from either alone --
more names to balance across means less scaling needed to hit the same net.

So this is a 2D probe, not two 1D sweeps: {10, 15, 20, 30}% net limit x {16, 24} slots.

Account-level, Newey-West at lags=6, quarter decomposition on every cell. Every cell is a trial.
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
    """From the bench. Two local copies of this were deleted on 2026-08-18; do not add a third."""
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


print('bars: Sidak %.3f   empirical 3.38' % SIDAK)
print()
hdr = ('%-22s%9s%8s%8s%9s%7s%8s%6s   %s'
       % ('net limit x slots', 'CAGR', 'Sharpe', 'maxDD', 'worstMo', 'open', 't_NW', 'negQ', 'clears'))
print('=' * 96)
print(hdr)
print('-' * 96)

grid = {}
for slots in (16, 24):
    for net in (10.0, 15.0, 20.0, 30.0):
        r = P.simulate(data=d, **dict(LIVE, max_concurrent=slots, net_limit_pct=net))
        if r is None:
            print('%-22s   (too few periods)' % ('net %.0f%% x %d slots' % (net, slots)))
            continue
        qs = quarters(r)
        negq = sum(1 for x in qs if x < 0)
        t = nw_t(r['rets'])
        cl = []
        if t == t and t > EMPIRICAL:
            cl.append('EMP')
        if t == t and t > SIDAK:
            cl.append('SIDAK')
        label = 'net %.0f%%  x %d slots' % (net, slots)
        grid[(net, slots)] = (r['cagr'], r['sharpe'], r['max_dd'], t, negq, len(qs))
        star = ' <- LIVE' if (net == 20.0 and slots == 16) else ''
        print('%-22s%8.1f%%%8.2f%7.1f%%%8.1f%%%7.1f%8.2f%4d/%-2d   %s%s'
              % (label, r['cagr'], r['sharpe'], r['max_dd'], r['worst_month'], r['avg_open'],
                 t, negq, len(qs), '+'.join(cl) if cl else '-', star), flush=True)
        Bench.log_screen('neutrality %.0f x slots %d' % (net, slots), n=len(r['rets']),
                         mean_bps=r['cagr'], t_stat=(0.0 if t != t else t),
                         verdict='2D neutrality x slots probe', note=label,
                         sharpe=r['sharpe'], max_dd=r['max_dd'])

print()
print('=' * 96)
print('DO THE TWO AXES INTERACT?')
print('=' * 96)
base = grid.get((20.0, 16))
if base and all(k in grid for k in ((10.0, 16), (20.0, 24), (10.0, 24))):
    a = grid[(10.0, 16)][1] - base[1]      # neutrality alone
    b = grid[(20.0, 24)][1] - base[1]      # slots alone
    both = grid[(10.0, 24)][1] - base[1]   # both together
    print('  Sharpe change vs the live cell (net 20%% / 16 slots, Sharpe %.2f):' % base[1])
    print('    tighten neutrality to 10%% alone   %+.2f' % a)
    print('    raise slots to 24 alone           %+.2f' % b)
    print('    both together                     %+.2f' % both)
    print('    sum of the two singles            %+.2f' % (a + b))
    inter = both - (a + b)
    print()
    print('  INTERACTION %+.2f -- %s' % (inter,
          'they are roughly additive; sweeping one at a time was safe'
          if abs(inter) < 0.25 else
          'NOT additive. One-at-a-time sweeps do not compose here and each axis must be '
          "read at the other chosen value."))
else:
    print('  grid incomplete')
print()
print('trials after: %d' % Bench.trials_count())
