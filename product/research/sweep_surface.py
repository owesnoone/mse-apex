"""Stages 1-3 on the corrected instrument: baseline the incumbent, price the universe choice,
re-sweep every axis.

The axis sweep in edge_has_no_tuning_headroom_left was run on the 80-symbol DEEP book with a dead
mark cache and neutrality enforced by dropping names. All three are now fixed, so "no headroom left"
is not a finding that carries over -- it has to be re-earned.

Discipline carried in deliberately:
  * judge on the ACCOUNT curve, never per-basket (overlapping holds inflate every per-basket t)
  * decompose by quarter -- a headline that survives every aggregate can still die here
  * every configuration tested is a LOOK AT THE DATA and is logged as a trial
  * the incumbent is run through the same screen, so its rejections can be trusted
"""
import sys, math, statistics
from collections import defaultdict
from datetime import datetime, timezone
sys.path.insert(0, r'C:\APEX\product\research')

from bench import Bench, Capacity, Data, tradeable_universe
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
cap = Capacity(d)
bar = Bench.current_bar() if hasattr(Bench, 'current_bar') else None
print(f'trials before this run: {Bench.trials_count()}   bar: {bar}', flush=True)


def acct_t(r):
    """t-stat on the ACCOUNT return series. The account curve is the clean one -- per-rebalance
    t-stats are inflated ~1.65x by overlapping holds."""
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
        q[f'{dt.year}Q{(dt.month - 1) // 3 + 1}'] *= (e / e0)
    return {k: (v - 1) * 100 for k, v in sorted(q.items())}


HDR = (f'{"configuration":<34}{"CAGR":>9}{"Sharpe":>8}{"maxDD":>8}{"worstMo":>9}'
       f'{"open":>6}{"acct t":>8}{"topQ%":>7}{"negQ":>6}{"postSpk":>9}')


def run(label, log_name, **kw):
    kwargs = dict(LIVE); kwargs.update(kw)
    r = P.simulate(data=d, **kwargs)
    if r is None:
        print(f'{label:<34}   (too few periods)', flush=True)
        return None
    q = quarters(r)
    vals = list(q.values())
    tot = sum(abs(v) for v in vals) or 1.0
    topq = abs(max(vals, key=abs)) / tot * 100
    negq = sum(1 for v in vals if v < 0)
    t = acct_t(r)
    ps = P.simulate(data=d, since_q='2025Q4', **kwargs)
    ps_cagr = ps['cagr'] if ps else float('nan')
    print(f'{label:<34}{r["cagr"]:>8.1f}%{r["sharpe"]:>8.2f}{r["max_dd"]:>7.1f}%{r["worst_month"]:>8.1f}%'
          f'{r["avg_open"]:>6.1f}{t:>8.2f}{topq:>7.1f}{negq:>4d}/{len(vals):<2d}{ps_cagr:>8.1f}%', flush=True)
    # Every configuration examined is a trial. Sidak grows logarithmically; there is nothing to gain
    # by not logging and a corrupted bar to lose.
    Bench.log_screen(log_name, n=len(r['rets']), mean_bps=r['cagr'], t_stat=(0.0 if t != t else t),
                     verdict='account-level sweep', note=label,
                     sharpe=r['sharpe'], max_dd=r['max_dd'], avg_open=r['avg_open'])
    return r


print('\n' + '=' * 110)
print('STAGE 2 -- THE INCUMBENT, re-measured on the corrected instrument')
print('=' * 110)
print(HDR); print('-' * len(HDR))
base = run('LIVE CONFIG (incumbent)', 'incumbent thr2/h6/s1600/16/6%/net20')

print('\n' + '=' * 110)
print('STAGE 1 -- THE UNIVERSE CHOICE. Live has no liquidity floor and no listing-age filter.')
print('=' * 110)
print(HDR); print('-' * len(HDR))
run('DEEP only (the validated one)', 'universe DEEP', tier='DEEP')
for floor in (5e6, 20e6, 50e6):
    uni = [s for s in tradeable_universe(d, cap, None) if cap.adv_usd.get(s, 0.0) >= floor]
    run(f'ADV floor >= ${floor/1e6:.0f}M  ({len(uni)} syms)', f'universe adv_floor_{int(floor/1e6)}M',
        universe_override=uni)
for min_prints in (90, 270):
    uni = [s for s in tradeable_universe(d, cap, None) if len(d.funding.get(s, {})) >= min_prints]
    days = min_prints // 3
    run(f'listing age >= {days}d  ({len(uni)} syms)', f'universe min_age_{days}d',
        universe_override=uni)

print('\n' + '=' * 110)
print('STAGE 3 -- EVERY AXIS RE-SWEPT. The old "no headroom" verdict was measured on the broken bench.')
print('=' * 110)
print(HDR); print('-' * len(HDR))
for v in (1.0, 3.0, 4.0):
    run(f'threshold {v} bps', f'axis thr={v}', thr=v)
for v in (3, 9, 12):
    run(f'hold {v * 8}h', f'axis hold={v}', hold=v)
for v in (12, 20, 24):
    run(f'slots {v}', f'axis slots={v}', max_concurrent=v)
for v in (800.0, 1200.0, 2400.0):
    run(f'stop {v:.0f} bps', f'axis stop={v}', stop=v)
for v in (10.0, 30.0, 50.0):
    run(f'net limit {v:.0f}%', f'axis net={v}', net_limit_pct=v)
for v in (4.0, 8.0):
    run(f'risk {v:.0f}%', f'axis risk={v}', risk_pct=v)

print(f'\ntrials after this run: {Bench.trials_count()}', flush=True)
