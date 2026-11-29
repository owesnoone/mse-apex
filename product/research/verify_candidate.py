"""Verify a slot-count candidate before it goes anywhere near a config.

> THIS SCREEN PASSED slots=24 ON 2026-08-21 AND THE CHANGE WAS REVERTED THE NEXT DAY. Not because a
> check here was missing -- because of what the run was given. `P.simulate` defaulted to a
> gross-ceiling model that REFUSES entries at the ceiling, where `SizePortfolio` SCALES them, and
> this file does not pass the scaling flag. Every number the screen then judged described a book the
> account cannot hold. On the corrected engine nothing clears the empirical bar 3.38, the incumbent
> included, and 24 loses to 16 on CAGR, drawdown and losing quarters. A gate is only as good as the
> semantics of the thing it measures, and that is not something any threshold in here can catch.
> `Bench.live_params()` now supplies the incumbent from the deployed config, so at least the baseline
> cannot drift. See measured-surface.md section 3 and commit c5408e76.

The margin below was 0.06, which is exactly the margin at which the checks decide the answer, so all
of them run, and the incumbent runs through the same ones -- a screen whose rejections cannot be
trusted is not a screen.

THE ONE THAT WORRIES ME: with 24 slots and 48h holds, more positions overlap, so account-period
returns may be autocorrelated. A naive t on dependent observations is inflated. The account curve was
measured clean (autocorr -0.014) at 16 slots; that does not transfer automatically to 24.
"""
import sys, math, statistics
from collections import defaultdict
from datetime import datetime, timezone
sys.path.insert(0, r'C:\APEX\product\research')

import bench as B
from bench import Bench, Data
import portfolio_sim as P

# THE AXIS IS AN ARGUMENT NOW, NOT A HARDCODED SWEEP (2026-08-27).
#
# This was `for slots in (16, 20, 24, 30)` and its docstring opened "verify the slots=24 candidate".
# It is the acceptance gate for ANY parameter -- the checkpoint at the bottom is what makes it one --
# and a gate named after a single dead candidate invites the next question to be answered somewhere
# else, without the checkpoint. Same failure as a source contract pinned to a filename.
#
#   python verify_candidate.py                    slots, the historical default
#   python verify_candidate.py hold 3 4 6 8 10    any axis simulate() accepts
AXIS = sys.argv[1] if len(sys.argv) > 1 else 'max_concurrent'

# THE SIGNAL IS AN AXIS TOO (2026-08-27), and it had to become one or the finding below had no route
# to a decision. Every candidate this gate has ever judged was a NUMBER simulate() accepts. The
# listing-age result is not: it is a filter on WHICH names may be entered, expressed as a
# signal_override. Without this mode the only options were to judge it somewhere else without the
# live checkpoint -- exactly the habit the axis-agnostic rewrite was meant to end -- or not to judge
# it at all.
#
#   python verify_candidate.py signal live age_30_90d age_0_90d
#
# `live` is the incumbent and is always included, because a screen whose rejections cannot be trusted
# is not a screen, and the incumbent has failed this gate's own bar before (t_NW 1.51 vs 3.38).
SIGNALS = {}
if AXIS == 'signal':
    import test_listing_age as AGE   # the gates, already proven backward-looking, not re-derived here
    SIGNALS = {
        'live':        None,
        'age_0_30d':   AGE.days_gated_signal(0, max_days=30),
        'age_0_90d':   AGE.days_gated_signal(0, max_days=90),
        'age_30_90d':  AGE.days_gated_signal(30, max_days=90),
        'age_30_180d': AGE.days_gated_signal(30, max_days=180),
        'age_90d_up':  AGE.days_gated_signal(90),
    }
    VALUES = sys.argv[2:] or ['live', 'age_30_90d']
    unknown = [v for v in VALUES if v not in SIGNALS]
    if unknown:
        raise SystemExit('unknown signal(s): %s. known: %s'
                         % (', '.join(unknown), ', '.join(sorted(SIGNALS))))
    if 'live' not in VALUES:
        VALUES = ['live'] + VALUES
else:
    _raw = sys.argv[2:] or ['16', '20', '24', '30']
    VALUES = [int(x) if '.' not in x else float(x) for x in _raw]

# Read from the deployed config, minus the axis under test. See Bench.live_params.
LIVE = Bench.live_params()

# THE WINDOW IS EXPLICIT NOW, AND IT HAS TO BE (2026-08-27, the day the caches were backfilled).
#
# This gate used to take whatever history happened to be on disk. That was safe while the caches
# began in 2023-10. They now begin in 2020Q1, and on the extended history the live configuration
# compounds a $290 account down to $80.98 by 2021Q4 -- below the point where 5.31% of equity clears
# the $5 exchange floor -- after which 83,208 entries are blocked and every quarter from 2022Q1 to
# 2026Q3 prints exactly +0.0%. A gate run that way judges every candidate through a bankruptcy it
# never recovers from, and 2024-2026 is never expressed at all.
#
# So the window is PINNED to 2023Q4, which is exactly the history this gate and measured-surface.md
# have always been computed on, so every published verdict stays comparable. The earlier five years
# now exist and are deliberately NOT included here -- they belong in an era comparison with fresh
# capital per era (`history_extension_report.py`), not in a single compounding path. Stating the
# exclusion is the point; a gate that silently changed its own sample would be worse than either.
SINCE_Q = '2023Q4'
LIVE['since_q'] = SINCE_Q

LIVE_VALUE = 'live' if AXIS == 'signal' else LIVE.pop(AXIS)
d = Data()
print('window pinned to %s+ (the caches now reach 2020Q1; see the comment above for why the earlier '
      'five years are excluded here)' % SINCE_Q, flush=True)
print('axis under test: %s   values %s   (live is %s)' % (AXIS, VALUES, LIVE_VALUE), flush=True)


def autocorr(v, lag):
    n = len(v) - lag
    if n < 30:
        return float('nan')
    m = statistics.mean(v)
    num = sum((v[i] - m) * (v[i + lag] - m) for i in range(n))
    den = sum((x - m) ** 2 for x in v)
    return num / den if den else float('nan')


def newey_west_t(v):
    """Newey-West with the usual 4(n/100)^(2/9) lag rule, so dependence across overlapping holds is
    charged to the standard error instead of being ignored."""
    n = len(v)
    m = statistics.mean(v)
    L = max(1, int(4 * (n / 100.0) ** (2.0 / 9.0)))
    g0 = sum((x - m) ** 2 for x in v) / n
    s = g0
    for l in range(1, L + 1):
        g = sum((v[i] - m) * (v[i - l] - m) for i in range(l, n)) / n
        s += 2 * (1 - l / (L + 1.0)) * g
    se = math.sqrt(max(s, 1e-18) / n)
    return m / se, L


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



bar_n, bar = Bench.current_bar()
print(f'trials {bar_n}, Sidak bar {bar:.3f}\n', flush=True)

runs = {}
for slots in VALUES:
    if AXIS == 'signal':
        kw = {} if SIGNALS[slots] is None else {'signal_override': SIGNALS[slots]}
        # A NAME FILTER SPENDS FEWER SLOTS, AND THAT IS NOT A FREE LUNCH. The 30-90d band fills about
        # 5.6 of 16 slots against the incumbent's 13.8, so its CAGR describes a book roughly a third
        # deployed. Read `open` in the row below before reading CAGR: a smaller book with the same
        # per-position size is a smaller BET, and comparing its return to a full one's flatters it.
        r = P.simulate(data=d, **dict(LIVE, **kw))
    else:
        r = P.simulate(data=d, **dict(LIVE, **{AXIS: slots}))
    # A STARVED RUN IS NOT A RESULT AND MUST NOT REACH A VERDICT. simulate() reports the moment the
    # account could no longer place any position; past it the curve is flat by construction and every
    # statistic below is computed over that flat line. Refuse loudly rather than grade it.
    if r.get('starved_from') is not None:
        raise SystemExit(
            'ABORT: %s=%s starved the account -- %d entries blocked by the $5 minimum notional, so '
            'everything after that point is a flat line, not a measurement. Re-run with a narrower '
            'window or a larger start_equity, and say which you chose and why.'
            % (AXIS, slots, r.get('blocked_min_notional', 0)))
    runs[slots] = r
    v = r['rets']
    naive = statistics.mean(v) / (statistics.pstdev(v) / math.sqrt(len(v)))
    nw, L = newey_west_t(v)
    a1, a2 = autocorr(v, 1), autocorr(v, 2)
    verdict = 'CLEARS' if abs(nw) >= bar else 'below bar'
    tag = f'{AXIS}={slots}' + ('  <-- LIVE' if slots == LIVE_VALUE else '')
    print(f'{tag:<22} CAGR {r["cagr"]:>7.1f}%  Sharpe {r["sharpe"]:>5.2f}  maxDD {r["max_dd"]:>5.1f}%  '
          f'open {r["avg_open"]:>4.1f}  t_naive {naive:>5.2f}  t_NW(L={L}) {nw:>5.2f}  '
          f'ac1 {a1:+.3f} ac2 {a2:+.3f}  -> {verdict}', flush=True)

print('\nQUARTERS -- a headline that survives every aggregate can still die here')
qs = {s: quarters(runs[s]) for s in runs}
keys = sorted(set().union(*[set(q) for q in qs.values()]))
print('quarter   ' + ''.join(f'{f"{AXIS}={s}":>12}' for s in runs))
for k in keys:
    print(f'{k:<10}' + ''.join(f'{qs[s].get(k, float("nan")):>11.1f}%' for s in runs))

# Per-position notional is grossCap/slots, so this block only means something on the slots axis.
# Printing it for `hold` would put a confident, irrelevant table under a real one.
if AXIS == 'max_concurrent':
    print('\nFEASIBILITY AT THE REAL ACCOUNT -- the exchange floor is $5 notional')
    for s in runs:
        per = 290.0 * 0.85 / s
        dd_to_floor = (1 - 5.0 / per) * 100
        print(f'  slots {s:>2}: ${per:>5.2f} per position at $290 equity; the $5 floor binds after a '
              f'{dd_to_floor:.0f}% drawdown  (blocked_min_notional={runs[s]["blocked_min_notional"]})')

# ---------------------------------------------------------------------------------------------------
# THE CHECKPOINT THAT MUST PASS BEFORE ANY OF THE ABOVE MEANS ANYTHING.
#
# Everything above is the MODEL's opinion of a config. That opinion is worth exactly as much as the
# model's agreement with the account, and until 2026-08-19 nothing forced anyone to check. Agreement
# had been measured once by hand on 2026-08-14, written into a document, and never made runnable --
# which is how a candidate gets accepted on the word of an instrument nobody has calibrated since.
#
# So the gate runs last and it runs always: the live account's own closed trades, priced by this same
# bench, compared trade for trade. If the model cannot see what the account did, or no longer agrees
# with it, the verdict above is a statement about a different world and this says so out loud.
# ---------------------------------------------------------------------------------------------------
import live_checkpoint

print()
_chk = live_checkpoint.run(verbose=True)
if _chk.get('verdict') != 'OK':
    print('\nCANDIDATE NOT ACCEPTABLE: the bench failed its live checkpoint. Nothing above is a')
    print('finding until the model reproduces the account again -- fix the model, do not re-baseline')
    print('to make this green.')
    raise SystemExit(1)
print('\nLive checkpoint passed: the bench still reproduces the account, so the verdicts above are')
print('statements about the world this account trades in.')
