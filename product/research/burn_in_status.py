"""Where does the burn-in actually stand, on the statistic it should be judged by?

WHY THIS EXISTS. The burn-in has been quoted three ways and none of them is the right one.

  * "n >= 150 closed trades" -- the pre-registered rule, which reaches t=1.20 at the observed spread.
    It retires the window at a number that neither confirms nor refuses the edge, on schedule, looking
    like a finished measurement.
  * mean bps per trade -- what live_checkpoint prints. Per-trade t-stats are inflated by overlapping
    holds: a position opened at rebalance k is still open at k+1..k+5, so the trades are not
    independent draws. `overlapping_holds_inflate_every_tstat` measured the inflation at 1.65x.
  * the model's account curve -- what time_to_proof.py sizes the wait from. That is the right SHAPE
    of statistic, but it is the model's account, not this one.

The statistic that is both correct and about the real account is the ACCOUNT's own daily return
series, and until now nothing computed it. Overlap does not inflate it -- every position, whenever it
opened, contributes to the day it closes on, once.

WHAT IT CANNOT DO. It cannot make a short window conclusive. days_to_t2 here is computed from the
account's OWN mean, and an unproven mean cannot set the schedule for proving itself -- that
circularity is exactly what made the first two estimates of this wait wrong. It is printed anyway,
next to the model's non-circular figure, because the GAP between them is informative: a live estimate
far below the model's is the account having a good fortnight, not the wait getting shorter.

Run:  python burn_in_status.py
"""
from __future__ import annotations

import collections
import datetime
import io
import json
import math
import os
import statistics
import sys

sys.path.insert(0, 'C:/APEX/product/research')

import bench as B

APEX = B.APEX
LIVE_DIR = os.path.join(APEX, 'runtime', 'live', 'mainnet')
JOURNAL = os.path.join(LIVE_DIR, 'closed_trades.jsonl')
LEDGER = os.path.join(LIVE_DIR, 'edge_library_execution_state.json')
EDGE = 'funding_momentum_neutral'

# The model's non-circular figure for the live configuration, from time_to_proof.py on the corrected
# engine. Quoted, not recomputed, so this script stays fast enough to run casually -- re-derive it by
# running that file if the engine changes again.
MODEL_DAYS_TO_T2 = 883


def load(edge: str = EDGE):
    rows = []
    for line in io.open(JOURNAL, encoding='utf-8', errors='replace'):
        line = line.strip()
        if not line:
            continue
        try:
            r = json.loads(line)
        except ValueError:
            continue
        if (r.get('edgeName') or r.get('EdgeName')) == edge:
            rows.append(r)
    return rows


def main() -> int:
    rows = load()
    if not rows:
        print('no trades attributed to ' + EDGE)
        return 1
    rows.sort(key=lambda r: r['exitMs'])

    equity0 = None
    if os.path.exists(LEDGER):
        st = json.load(io.open(LEDGER, encoding='utf-8-sig'))
        equity0 = float(st.get('capital0') or 0) or None

    # Realized USD per calendar day of EXIT. A position contributes once, to the day it closed on,
    # regardless of how many rebalances it spanned -- which is what makes this series free of the
    # overlap that inflates per-trade t-stats.
    by_day: dict = collections.OrderedDict()
    for r in rows:
        d = datetime.datetime.fromtimestamp(r['exitMs'] / 1000, datetime.timezone.utc).date()
        by_day[d] = by_day.get(d, 0.0) + float(r['realizedPnl'])
    days = sorted(by_day)
    # Days with no close are real zeros, not gaps: the book was open and returned nothing realized.
    span = (days[-1] - days[0]).days + 1
    series = []
    for i in range(span):
        d = days[0] + datetime.timedelta(days=i)
        series.append(by_day.get(d, 0.0))

    n = len(series)
    mean = statistics.mean(series)
    sd = statistics.pstdev(series) if n > 1 else 0.0
    se = sd / math.sqrt(n) if n else 0.0
    t = mean / se if se > 0 else float('nan')
    total = sum(series)

    print('=' * 78)
    print('BURN-IN STATUS -- the account\'s own daily series, edge=%s' % EDGE)
    print('=' * 78)
    print('  closed trades            %d' % len(rows))
    print('  window                   %s .. %s  (%d days)' % (days[0], days[-1], n))
    print('  realized                 %+.2f USD' % total)
    if equity0:
        print('  against capital0         %.2f  (%+.2f%%)' % (equity0, 100.0 * total / equity0))
    print()
    print('  daily mean               %+.4f USD' % mean)
    print('  daily sd                 %.4f' % sd)
    print('  t on the daily series    %.2f' % t)
    print()
    if mean > 0 and sd > 0:
        need = (2.0 * sd / mean) ** 2
        print('  days for t=2.0, from THIS mean      %.0f  (%.0f more)' % (need, max(0.0, need - n)))
    else:
        print('  days for t=2.0, from THIS mean      not defined (mean <= 0)')
    print('  days for t=2.0, from the MODEL      %d' % MODEL_DAYS_TO_T2)
    print()
    print('  The first figure is CIRCULAR -- it sizes the wait from a mean that is itself unproven,')
    print('  which is how this project got 44 days and 59 days wrong on 2026-08-20. Read the gap:')
    print('  a live estimate far below the model\'s means the account is having a good fortnight,')
    print('  not that the wait got shorter. The model figure is the one to plan against.')
    print()
    reason = collections.Counter(r['closeReason'] for r in rows)
    print('  close reasons: %s' % ', '.join('%s %d' % kv for kv in reason.most_common()))
    return 0


if __name__ == '__main__':
    sys.exit(main())
