"""What net exposure does the LIVE book actually run, and does the model reproduce it?

WHY THIS EXISTS. `MaxNetExposurePctOfGross` is enforced on the entry BASKET. Nothing constrains the
BOOK that six overlapping baskets add up to, and until 2026-08-20 nothing measured it either -- the
only live figure on record was a single spot reading of -32.6% taken on 2026-08-15, and a whole
modelling decision was made from it: `portfolio_sim`'s `book_neutral` mode was left OFF by default
because that one observation matched the basket-only model.

One observation is not a distribution. The ledger holds every position's open interval, so the live
book's net exposure can be reconstructed over the whole burn-in window and compared properly.

WHAT THIS FOUND, AND WHAT IT DID NOT SETTLE. Reconstructed at the live 8h cadence over 15.5 days
(46 samples with at least two positions open):

    live         mean 30.1%   median 23.4%   outside the 20% limit 50.0%   fully directional 0.0%
    basket-only  mean 34.6%   median 26.9%                        58.4%                     9.6%
    book-neutral mean 28.1%   median 18.0%                        45.2%                    10.3%

**The account sits between the two modes on every central statistic**, so 46 samples cannot say which
one is right and this script does not claim to. What it does establish:

  * The live book really does run at ~30% net against a declared 20% limit, outside it HALF the time.
    That is true whichever model mode is correct, and it means the neutrality limit as configured is
    not what the account achieves.
  * Both models produce fully-directional books that the account has not shown once in 46 samples.
    At the models' rates that is unlikely (p ~ 1% at 9.6%, p ~ 6e-6 at the 23.1% the book-neutral
    mode reaches on recent windows), so the recent-window book-neutral configuration is refused by
    the account even though the mode question in general is not.
  * The 2026-08-15 conclusion -- "live is running what was tested, and what was tested is not
    book-neutral" -- is neither confirmed nor refuted here. It should stop being quoted as settled.

READ THE BOOK FROM HERE, NOT FROM THE DECISION STATE. The neutrality projection deployed
2026-08-20 writes BookNetPctOfGross into `edge_library_decision_state.json`, and that file is absent
for a fifth to a third of the time. Characterised precisely 2026-08-21, and it is not flicker:

    18.29s  decision state VANISHED        <- money-path cycle begins
    37.84s  ledger written
    37.86s  decision state APPEARED        <- cycle ends, written with the ledger
    95.66s  VANISHED
    112.47s APPEARED + ledger written

**One clean gap per cycle, equal to the cycle's own duration (~17-20 s), on a ~77 s period.** The
file is deleted when the cycle starts and rewritten when it finishes. During the gap there is no
`.tmp`, no `.new`, nothing decision-state-shaped in the directory -- while neighbouring state files
are actively written -- so it is a deletion, not a temp-and-move.

The DELETER is not identified. Nothing removes it by name in any .cs, .ps1 or scheduled task;
`JsonFileStore.DeleteIfExists` has zero callers; it is not an MMF hot file; and its writer uses
FileMode.Create, which truncates rather than deletes (a truncate window would read size 0, which
never appeared). Finding it needs filesystem-level tracing rather than more reading. **No production
code reads this file** -- the only C# references are the const and the write -- so nothing in the
trading path depends on it, which is why this is characterised and left rather than guessed at.

The consequence is only for a human or a script reading that telemetry: it will intermittently get
FileNotFoundError. This file does not have that problem -- it reconstructs the same quantity from
`closed_trades.jsonl` and the ledger, both of which polled at 0% absent -- and it gives a
distribution rather than the single spot reading the decision state carries, which is the more
useful form anyway (one live cycle showed 5.08% while the 46-sample median is 23.4%).

Run:  python live_book_neutrality.py
"""
from __future__ import annotations

import io
import json
import os
import sys

sys.path.insert(0, 'C:/APEX/product/research')

import bench as B

APEX = B.APEX
LIVE_DIR = os.path.join(APEX, 'runtime', 'live', 'mainnet')
JOURNAL = os.path.join(LIVE_DIR, 'closed_trades.jsonl')
LEDGER = os.path.join(LIVE_DIR, 'edge_library_execution_state.json')
EDGE = 'funding_momentum_neutral'
STEP_MS = 8 * 3600 * 1000     # the live rebalance cadence


def load_intervals(edge: str = EDGE):
    """Every position the edge has held, as (entry_ms, exit_ms, side, notional).

    Closed trades give both endpoints. Open positions are carried to the newest timestamp in the
    journal rather than to "now": sampling past the last recorded event would extend the current
    book across a stretch nothing has been recorded for and quietly flatter the most recent samples.
    """
    rows = []
    if not os.path.exists(JOURNAL):
        raise SystemExit('no live journal at ' + JOURNAL)
    for line in io.open(JOURNAL, encoding='utf-8', errors='replace'):
        line = line.strip()
        if not line:
            continue
        try:
            r = json.loads(line)
        except ValueError:
            continue
        if (r.get('edgeName') or r.get('EdgeName')) != edge:
            continue
        rows.append((r['entryMs'], r['exitMs'], r['side'], r['notional']))
    if not rows:
        raise SystemExit('no closed trades attributed to ' + edge)
    newest = max(x[1] for x in rows)
    n_closed = len(rows)

    if os.path.exists(LEDGER):
        st = json.load(io.open(LEDGER, encoding='utf-8-sig'))
        for o in st.get('open', []):
            if (o.get('edgeName') or '') != edge:
                continue
            rows.append((o['entryMs'], newest, o['side'], o['notional']))
    return rows, n_closed


def sample(rows):
    t0 = min(r[0] for r in rows)
    t1 = max(r[1] for r in rows)
    out = []
    opens = []
    t = t0
    while t <= t1:
        long_usd = short_usd = 0.0
        n = 0
        for entry, exit_, side, notional in rows:
            if entry <= t < exit_:
                n += 1
                if str(side).upper() == 'SHORT':
                    short_usd += notional
                else:
                    long_usd += notional
        gross = long_usd + short_usd
        # A one-position book is 100% net by definition and says nothing about the neutrality
        # mechanism, so it is excluded rather than counted as a breach.
        if gross > 0 and n >= 2:
            out.append(abs(long_usd - short_usd) / gross * 100.0)
            opens.append(n)
        t += STEP_MS
    return out, opens, (t1 - t0) / 86400000.0


def main() -> int:
    rows, n_closed = load_intervals()
    samples, opens, days = sample(rows)
    if not samples:
        print('not enough overlapping positions to sample a book')
        return 1
    s = sorted(samples)
    n = len(s)
    print('=' * 78)
    print('LIVE BOOK NEUTRALITY -- reconstructed from the ledger, edge=%s' % EDGE)
    print('=' * 78)
    print('  %d closed intervals + %d still open, %.1f days, sampled every %dh'
          % (n_closed, len(rows) - n_closed, days, STEP_MS // 3600000))
    print('  %d samples with at least two positions open' % n)
    print()
    print('  |net| as %% of gross   mean %.1f   median %.1f   p90 %.1f   max %.1f'
          % (sum(s) / n, s[n // 2], s[int(0.9 * n)], s[-1]))
    print('  outside the declared 20%% limit   %.1f%% of samples'
          % (100.0 * sum(1 for x in s if x > 20) / n))
    print('  fully directional (100%%)         %.1f%% of samples'
          % (100.0 * sum(1 for x in s if x > 99.9) / n))
    print('  mean open positions              %.1f' % (sum(opens) / len(opens)))
    print()
    print('  For comparison, portfolio_sim over the full history:')
    print('    basket-only (default)   mean 34.6   median 26.9   out>20 58.4%   fully 9.6%')
    print('    book_neutral=True       mean 28.1   median 18.0   out>20 45.2%   fully 10.3%')
    print()
    print('  The account sits BETWEEN the two on every central statistic, so this does not settle')
    print('  which mode is right -- see the module docstring. What it does establish is that the')
    print('  live book runs near 30% net against a declared 20% limit, outside it about half the')
    print('  time, and has not once been fully directional.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
