"""Modelled stop rate and expectancy by listing-age band.

The live ledger says the whole edge is a 2-point difference in stop rate: hold-expiry pays +415.9 bps,
a stop costs -1727.2, so expectancy is a straight line in `s` crossing zero at 19.41%. That makes
"what moves the stop rate" the only question left with money attached, and listing age is the first
axis to ask because the account's own trades split 11.4% (30-90d) against 25.2% (180d+).
"""
import statistics
import sys
sys.path.insert(0, r'C:\APEX\product\research')
from bench import Bench, CostModel, Data
import portfolio_sim as P
import test_listing_age as AGE

live = Bench.live_params()
CostModel.load_calibration(stop_bps=live['stop'], verbose=False)
d = Data()
sigs = [('live', None),
        ('age_0_30d',  AGE.days_gated_signal(0, max_days=30)),
        ('age_30_90d', AGE.days_gated_signal(30, max_days=90)),
        ('age_90d_up', AGE.days_gated_signal(90))]
print('%-12s %6s %8s %10s %10s %10s' % ('signal', 'n', 'stop%', 'hold bps', 'stop bps', 'EV bps'), flush=True)
for name, s in sigs:
    kw = {} if s is None else {'signal_override': s}
    r = P.simulate(data=d, since_q='2023Q4', **dict(live, **kw))
    tk = [t for t in (r.get('taken') or []) if t.get('reason')]
    h = [t['net_bps'] for t in tk if t['reason'] == 'hold-expiry']
    st = [t['net_bps'] for t in tk if t['reason'] == 'stop']
    n = len(tk); sr = len(st) / n
    H, S = statistics.mean(h), statistics.mean(st)
    print('%-12s %6d %8.2f %10.1f %10.1f %10.1f' % (name, n, 100 * sr, H, S, (1 - sr) * H + sr * S), flush=True)
