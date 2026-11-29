"""Newey-West t on the plateau points. No new look at the data.

The fine grid printed a PLAIN account t. The measured surface quotes t_NW, and the two are not
interchangeable -- overlapping 48h holds on an 8h step autocorrelate the return series, and an
uncorrected t is the one that flatters. This recomputes the corrected statistic on the SAME
simulations the grid already ran, so it is a different statistic on an existing look, not a new
trial. Nothing is logged to the ledger.
"""
import sys, math, statistics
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
_n, sidak = Bench.current_bar()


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

def ac1(v):
    n = len(v); m = statistics.mean(v)
    e = [x - m for x in v]
    d0 = sum(x * x for x in e)
    return (sum(e[i] * e[i - 1] for i in range(1, n)) / d0) if d0 > 0 else float('nan')


print('bars today:  Sidak %.3f   empirical (200 perms) 3.38' % sidak)
print()
print('%-8s%10s%10s%9s%9s   %s' % ('slots', 'plain t', 'NW t', 'haircut', 'ac1', 'clears'))
print('-' * 62)
for v in (16, 20, 22, 24, 26, 28):
    r = P.simulate(data=d, **dict(LIVE, max_concurrent=v))
    if r is None:
        continue
    rets = r['rets']
    plain = Bench._t(rets, 0)[2]
    nw = nw_t(rets)
    cut = (1 - nw / plain) * 100 if plain else float('nan')
    clears = []
    if nw > 3.38:
        clears.append('EMPIRICAL')
    if nw > sidak:
        clears.append('SIDAK')
    print('%-8d%10.2f%10.2f%8.1f%%%9.3f   %s'
          % (v, plain, nw, cut, ac1(rets), ' + '.join(clears) if clears else 'neither'))
print()
print('lags=6 because a position opened at rebalance k is still open at k+1..k+5 (48h hold, 8h step).')
print('The correction is the honest one for THIS design, not a knob.')
