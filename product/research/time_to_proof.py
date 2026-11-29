"""Which configuration PROVES ITSELF fastest -- a different question from which earns most.

WHY THIS EXISTS. The burn-in was pre-registered to stop at "14 days AND n>=150". Measured on the
106 real trades now in the journal, n=150 reaches t=1.20: the rule retires the window at a number
that neither confirms nor refuses the edge, on schedule, looking like a finished measurement. The
honest wait at the live configuration is ~419 trades / ~59 days, or ~44 days on the account-level
daily series (which is the sounder statistic anyway -- overlapping holds make per-trade t-stats
dependent).

RETRACTED 2026-08-22 -- THE PARAGRAPH THIS FILE WAS WRITTEN AROUND. It read: "`measured-surface.md`
records slots=24 as measured, strict-bar-clearing and better than the incumbent on CAGR, Sharpe,
drawdown and quarter consistency simultaneously", and concluded that a configuration can be worth
shipping for how fast it becomes KNOWABLE. Every input to that was computed on a gross-ceiling model
that REFUSES entries where `SizePortfolio` SCALES them. Corrected, 24 is worse than 16 on CAGR,
drawdown and losing quarters, and nothing clears the empirical bar. The ~166-days-at-24 against
~734-at-16 figure this file produced was quoted in `approved_values.json` as evidence that the
incumbent "cannot prove itself"; that argument is withdrawn with the sizing behind it.

The general question the file asks -- which configuration becomes knowable fastest -- is still a real
one and the machinery still answers it. What is retracted is the answer, and the numbers below the
fold that were computed to two decimal places on the wrong book. The burn-in has since been measured
directly: ~20 months to significance in the regime the account is actually trading (`cd9476ae`).

WHAT IS AND IS NOT CLAIMED. days_to_t2 = (2*sd/mean)^2 periods, converted to calendar time at the
simulated cadence. It is a SCALE, not a promise: it assumes the modelled mean survives contact with
the account, which is the entire thing under test. It sizes a wait. It does not predict a verdict.
Read it as "if this edge is what the model says, this is how long before the account can show it".

NO TRIALS ARE LOGGED. Every configuration here is already in the ledger from the slot sweeps; this
recomputes a derived statistic on them and searches no hypothesis space. Logging would raise the bar
for work that looked at nothing new. (See `trials_ledger_is_the_bar`.)

THE NUMBERS THIS FIRST PRODUCED ARE STALE, AND DELIBERATELY NOT DELETED. The 734/413/166/209-day
figures published on 2026-08-20 came from `portfolio_sim` BEFORE its min-notional guard was corrected
the same day -- the engine was placing 2,107 of 6,921 entries below the $5 exchange floor, which is
disproportionately the neutral side of the book. Re-run this to get current figures; treat any quoted
day-count without a date attached as belonging to the old engine. The one conclusion that survived
the correction unchanged is the shape: 16 slots is the slowest configuration to prove itself in every
cut measured, and the specific peak was never robust.

Run:  python time_to_proof.py
"""
import sys, math, statistics
sys.path.insert(0, 'C:/APEX/product/research')

from bench import Bench
import portfolio_sim as P
import bench as B
from bench import Data

# THE LIVE CONFIGURATION IS READ, NOT RESTATED. `Bench.live_params()` opens the same
# edge_library.json the deployed system loads, so a config change propagates here by itself.
# This replaced a hand-copied literal that had to be maintained in nine files: shipping slots 24 on
# 2026-08-21 made eight of them lie, correcting all eight took a commit, and reverting to 16 the next
# day made six lie again in the opposite direction plus two that had been switched to simulate 24 as
# "live". Figures quoted in this file's own docstring were computed under whatever configuration was
# live when they were written and are statements about that configuration, not about today's.
LIVE = Bench.live_params()
STEP_HOURS = 8.0   # the live rebalance cadence; one entry in r['rets'] is one step


def proof_periods(rets):
    """Periods needed for the observed mean to reach t=2.0 at the observed spread."""
    if len(rets) < 30:
        return None, None, None
    m = statistics.mean(rets)
    sd = statistics.pstdev(rets)
    if sd <= 0 or m <= 0:
        return m, sd, None
    return m, sd, (2.0 * sd / m) ** 2


def main():
    d = Data()
    print('=' * 96)
    print('TIME TO PROOF -- how long before the ACCOUNT can show what the model claims')
    print('=' * 96)
    hdr = ('%-8s%9s%9s%9s%11s%12s%12s' %
           ('slots', 'CAGR', 'Sharpe', 'open', 'per-step t', 'steps->t2', 'DAYS->t2'))
    print(hdr)
    print('-' * len(hdr))
    out = []
    for v in (16, 20, 24, 28):
        r = P.simulate(data=d, **dict(LIVE, max_concurrent=v))
        if r is None:
            print('%-8d  (too few periods)' % v, flush=True)
            continue
        m, sd, need = proof_periods(r['rets'])
        n = len(r['rets'])
        t = m / (sd / math.sqrt(n)) if sd else float('nan')
        days = need * STEP_HOURS / 24.0 if need else float('nan')
        out.append((v, r['cagr'], r['sharpe'], r['avg_open'], t, need, days))
        print('%-8d%8.1f%%%9.2f%9.1f%11.2f%12.0f%12.0f'
              % (v, r['cagr'], r['sharpe'], r['avg_open'], t,
                 need if need else float('nan'), days), flush=True)

    print()
    base = next((x for x in out if x[0] == 16), None)
    if base and base[6] == base[6]:
        print('READ IT AS A WAIT, NOT AS A RETURN')
        for v, cagr, sh, op, t, need, days in out:
            if v == 16:
                print('  %2d slots (live)  %5.0f days to t=2.0' % (v, days))
            else:
                print('  %2d slots         %5.0f days to t=2.0   (%+.0f days vs live, %+.0f%% CAGR)'
                      % (v, days, days - base[6], cagr - base[1]))
        print()
        print('  The live account is running the FIRST row. Everything below it is measured,')
        print('  unshipped, and would restart the clean measurement window on the day it ships.')
    print()
    print('trials unchanged: %d  (derived statistic on already-logged configs)' % Bench.trials_count())
    return 0


if __name__ == '__main__':
    sys.exit(main())
