"""Derive the bench cost model from our OWN executions instead of leaving it as frozen constants.

The constants in CostModel were measured once, over 2026-07-23..08-04, and then stopped tracking
reality. They are load-bearing: stop slippage alone is 35 bps of a 1600 bps stop in the current
config, and it is the single largest modelled cost. A number that was measured once and is quoted
forever is indistinguishable from a number that was guessed, and this repo has already paid for that
confusion once.

What is measurable from what we actually hold:

  STOP SLIPPAGE   closed_trades.jsonl now records stopBps per trade (2026-08-06), so realised-minus-
                  configured is a direct subtraction. For older records the configured stop is
                  recovered from edgeName, and records where neither is known are EXCLUDED rather
                  than assumed.
  FILL RATE       el_fill_events.jsonl records every resolved entry attempt with its outcome. The
                  bench assumes 100% fill; this says what fraction actually fills.

Writes storage/research/cost_calibration.json. Refuses to emit a figure it does not have the sample
to support -- a calibration that quietly falls back to a guess is worse than no calibration.

Run:  python calibrate_costs.py
"""
from __future__ import annotations

import json
import os
import statistics
import sys
from collections import Counter, defaultdict
from datetime import datetime, timezone

APEX = r'C:\APEX'
JOURNAL = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'closed_trades.jsonl')
FILLS = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'el_fill_events.jsonl')
OUT = os.path.join(APEX, 'storage', 'research', 'cost_calibration.json')

# Configured stop by edge, for records written before stopBps existed in the journal.
KNOWN_STOP_BY_EDGE = {
    'funding_harvest_crypto': 75.0,
    'funding_harvest_tokenized_stock': 75.0,
    'funding_momentum_neutral': 1600.0,
}

MIN_SAMPLE = 30

# The stop width the bench models and the live edge runs. The calibration that matters is the one
# measured at THIS width; figures from other widths are reported for context but never adopted.
LIVE_STOP_BPS = 1600.0


def read_jsonl(path):
    out = []
    if not os.path.exists(path):
        return out
    with open(path, encoding='utf-8-sig') as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                out.append(json.loads(line))
            except Exception:
                pass
    return out


def configured_stop(row):
    s = float(row.get('stopBps') or 0)
    if s > 0:
        return s, 'recorded'
    e = row.get('edgeName') or ''
    if e in KNOWN_STOP_BY_EDGE:
        return KNOWN_STOP_BY_EDGE[e], 'inferred_from_edge'
    return None, 'unknown'


def main():
    trades = read_jsonl(JOURNAL)
    fills = read_jsonl(FILLS)

    # ---- stop slippage -----------------------------------------------------------------------
    # GROUPED BY CONFIGURED STOP WIDTH, and that is not tidiness. Slippage at a 75 bps stop and at a
    # 1600 bps stop are different quantities, not one quantity sampled twice: a 75 bps stop is
    # triggered by book noise on a thin symbol and exits into a spread, while a 1600 bps stop is
    # triggered by a real directional move and exits into a book that has already left. Pooling them
    # produces a mean describing neither, weighted by whichever era happened to trade more -- and
    # since the 75 bps era holds n=245 against a handful at 1600, the pooled figure would essentially
    # BE the old number wearing a fresh timestamp.
    by_stop = defaultdict(list)
    sources = Counter()
    excluded = 0
    for r in trades:
        if r.get('closeReason') != 'stop':
            continue
        notional = float(r.get('notional') or 0)
        if notional <= 0:
            excluded += 1
            continue
        stop, src = configured_stop(r)
        if stop is None:
            excluded += 1
            sources['unknown'] += 1
            continue
        # SLIPPAGE IS A PRICE QUANTITY, AND realizedPnl IS NOT (fixed 2026-08-20).
        #
        # This read `-realised - stop` off realizedPnl, which is price move MINUS carry MINUS fees.
        # So everything the position paid in funding over its hold, and everything it paid the
        # exchange, was being attributed to stop slippage -- and STOP_SLIPPAGE_BPS is added to a
        # bench cost that already charges carry and fees separately. The emitted number would have
        # double-counted both.
        #
        # Decomposed on the 23 stop closes at the live 1600 width, and it reconciles exactly:
        #
        #     -realised - stop            +172.86
        #       price beyond the stop     +126.54   <- the only part that is slippage
        #       carry paid                 +38.18   <- the bench charges this itself
        #       fees                        +8.14   <- and these
        #
        # 46.3 bps per stop, 27% of the figure, belonged to other line items. This path has never
        # fired -- the sample threshold has never been met -- so nothing downstream was ever wrong.
        # It would have been wrong the first time it fired, which is the more uncomfortable version.
        #
        # Now measured off the fills: how far past the configured stop the exit PRICE actually
        # landed, and nothing else.
        entry_px = float(r.get('entryPrice') or 0)
        exit_px = float(r.get('exitPrice') or 0)
        if entry_px <= 0 or exit_px <= 0:
            excluded += 1
            continue
        move = (exit_px - entry_px) / entry_px * 10000.0
        if str(r.get('side', '')).upper() == 'SHORT':
            move = -move
        by_stop[stop].append(-move - stop)
        sources[src] += 1

    # The figure the bench should adopt is the one measured at the stop width the bench models.
    slips = by_stop.get(LIVE_STOP_BPS, [])

    # ---- fill rate ---------------------------------------------------------------------------
    entry_events = [e for e in fills if 'EL_ENTRY' in str(e.get('clientOrderId', ''))]
    outcomes = Counter(e.get('outcome') for e in entry_events)
    resolved = sum(v for k, v in outcomes.items()
                   if k in ('FILLED', 'CANCELED', 'EXPIRED', 'REJECTED', 'PLACE_FAILED'))
    filled = outcomes.get('FILLED', 0)
    fill_rate = (filled / resolved) if resolved else None

    # THE LIFETIME FILL RATE DESCRIBES A SYSTEM THAT NO LONGER EXISTS (fixed 2026-08-18).
    #
    # This file refuses, in detail and with a written justification, to pool stop slippage measured at
    # 75 bps with slippage measured at 1600 bps -- "different quantities, and pooling would let the
    # large old sample impersonate a current measurement". It then pooled every fill-rate era without
    # a word.
    #
    # The eras are not comparable. 951 of 1,732 lifetime placement failures are -4411, the tokenized-
    # equity perps that rejected EVERY order until they were excluded on 2026-08-07; another 205 are
    # precision and tick-size bugs fixed the same week. All of them stop dead on 2026-07-29. Measured:
    #
    #     lifetime          2371 resolved   23.0% filled
    #     since 08-01        710 resolved   52.1%
    #     since 08-08        128 resolved   70.3%   <- after the exclusions
    #     since 08-13         72 resolved   75.0%
    #
    # and since 08-08 EVERY remaining failure is -5022: a post-only order that would have crossed the
    # book. That is the maker strategy declining to pay the spread, not a defect -- a refused maker
    # entry simply does not open.
    #
    # This number is described below as "the ceiling on how much of a modelled edge is reachable", so
    # publishing 23% understates the reachable edge by a factor of three. Both are emitted, and the
    # CURRENT one is the one to use.
    FILL_ERA_START_MS = 1786147200000   # 2026-08-08T00:00:00Z -- the day after the -4411 exclusion
    era_events = [e for e in entry_events
                  if int(e.get("placedMs") or e.get("resolvedMs") or 0) >= FILL_ERA_START_MS]
    era_outcomes = Counter(e.get("outcome") for e in era_events)
    era_resolved = sum(v for k, v in era_outcomes.items()
                       if k in ("FILLED", "CANCELED", "EXPIRED", "REJECTED", "PLACE_FAILED"))
    era_filled = era_outcomes.get("FILLED", 0)
    era_rate = (era_filled / era_resolved) if era_resolved else None
    # A FILTER THAT FILTERS NOTHING MUST NOT PASS QUIETLY. The first version of this used an epoch
    # constant one year early, so every event cleared it and the "current era" printed the lifetime
    # figure to the decimal -- indistinguishable from the eras genuinely agreeing. Caught only because
    # the two numbers were identical, which is luck, not a check.
    if era_resolved and era_resolved >= resolved:
        raise SystemExit(
            "era filter selected %d of %d resolved attempts -- it excluded nothing, so "
            "FILL_ERA_START_MS is wrong or the events carry no usable timestamp"
            % (era_resolved, resolved))

    result = {
        'generated_utc': datetime.now(timezone.utc).isoformat(),
        'source_counts': {'closed_trades': len(trades), 'fill_events': len(fills)},
        'stop_slippage': None,
        'fill_rate': None,
        'notes': [],
    }

    # Every width is reported, so the reader can see WHY the live width was or was not adopted and
    # what the other eras looked like. Only the live width is ever emitted as `stop_slippage`.
    # MEDIAN ALONGSIDE MEAN, because this distribution is not symmetric and the bench takes ONE
    # number. At the live width the mean is roughly twice the median -- a handful of exits into a
    # book that had already gone carry the average. The mean is the right choice for an expected-value
    # model and is what gets emitted; the median is reported so that nobody meets the gap for the
    # first time while wondering why the bench got so much more expensive overnight.
    result['stop_slippage_by_width'] = {
        str(int(w)): {'n': len(v), 'mean_bps': round(statistics.mean(v), 2),
                      'median_bps': round(statistics.median(v), 2)}
        for w, v in sorted(by_stop.items()) if v
    }

    if len(slips) >= MIN_SAMPLE:
        slips_sorted = sorted(slips)
        result['stop_slippage'] = {
            'n': len(slips),
            'measured_at_stop_bps': LIVE_STOP_BPS,
            'mean_bps': round(statistics.mean(slips), 2),
            'median_bps': round(statistics.median(slips), 2),
            'p90_bps': round(slips_sorted[int(len(slips_sorted) * 0.9)], 2),
            'sd_bps': round(statistics.stdev(slips), 2) if len(slips) > 1 else None,
            'attribution': dict(sources),
            'excluded_unknown_config': excluded,
            'meaning': 'bps WORSE than the configured stop. Positive = the stop realised worse than '
                       'its configured level.',
        }
    else:
        result['notes'].append(
            'stop slippage NOT emitted: only %d usable stop closes AT THE LIVE %.0f bps WIDTH, need '
            '%d. Stops at other widths exist (%s) and are deliberately NOT pooled in: slippage at a '
            '75 bps stop and at a 1600 bps stop are different quantities, and pooling would let the '
            'large old sample impersonate a current measurement. Excluded %d records whose '
            'configured stop is unknown -- those are not assumed, they are dropped.'
            % (len(slips), LIVE_STOP_BPS, MIN_SAMPLE,
               result['stop_slippage_by_width'] or 'none', excluded))

    if resolved >= MIN_SAMPLE:
        result['fill_rate'] = {
            'resolved_entry_attempts': resolved,
            'filled': filled,
            'fill_rate': round(fill_rate, 4),
            'lifetime_warning': 'POOLS INCOMPATIBLE ERAS -- 951 of the failures are -4411 tokenized-'
                                'equity rejections that ended on 2026-07-29 when those symbols were '
                                'excluded. Use current_era_fill_rate.',
            'current_era_fill_rate': (round(era_rate, 4) if era_rate is not None else None),
            'current_era_since_utc': '2026-08-08T00:00:00Z',
            'current_era_resolved': era_resolved,
            'current_era_filled': era_filled,
            'current_era_outcomes': dict(era_outcomes),
            'outcomes': dict(outcomes),
            'meaning': 'The bench assumes every signalled entry is taken. This is the fraction that '
                       'actually resolves as FILLED, so it is the ceiling on how much of a modelled '
                       'edge is reachable.',
        }
    else:
        result['notes'].append('fill rate NOT emitted: only %d resolved entry attempts' % resolved)

    # ---- entry price quality -------------------------------------------------------------------
    # Baseline for any future change to elEntryAggressionPct. Resting deeper is defensible ONLY
    # because slots are saturated -- reconstructed concurrency sits at or above the 12-slot cap in
    # 99% of transitions, so a lower fill rate costs API calls rather than signals.
    #
    # READ THIS NUMBER CAREFULLY. It compares the recorded entry price against the funding-print mark
    # at the nearest 8h boundary, and entries happen AFTER that print, so price drift between print
    # and fill is mixed in. It is NOT the same quantity as the bench's ENTRY_ADVERSE_SELECTION_BPS,
    # which is adverse selection against the FORWARD return. Confusing the two would "disprove" a
    # cost model with a number that does not measure it.
    try:
        sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
        from bench import Data, H8            # noqa: E402
        fdata = Data(load_klines=False)
        deltas = []
        for r in trades:
            f = fdata.funding.get(r['symbol'])
            if not f:
                continue
            v = f.get(round(r['entryMs'] / H8) * H8)
            ep = float(r.get('entryPrice') or 0)
            if not v or v[1] <= 0 or ep <= 0:
                continue
            side = 1 if str(r.get('side', '')).upper() == 'LONG' else -1
            d = (ep - v[1]) / v[1] * 10000.0 * side
            if abs(d) < 500:                  # drop obvious data errors, not tails
                deltas.append(d)
        if len(deltas) >= MIN_SAMPLE:
            result['entry_price_vs_print_mark'] = {
                'n': len(deltas),
                'mean_bps': round(statistics.mean(deltas), 2),
                'median_bps': round(statistics.median(deltas), 2),
                'meaning': 'positive = filled WORSE than the print mark. Contaminated by price drift '
                           'between the print and the fill; not comparable to the bench cost model.',
            }
    except Exception as exc:
        result['notes'].append('entry price quality not computed: %s' % exc)

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, 'w', encoding='utf-8') as f:
        json.dump(result, f, indent=2)

    print('=== COST CALIBRATION from live executions ===')
    print('closed trades: %d   fill events: %d' % (len(trades), len(fills)))
    ss = result['stop_slippage']
    if ss:
        print('\nstop slippage (bps worse than configured stop), n=%d' % ss['n'])
        print('  mean %+.1f   median %+.1f   p90 %+.1f   sd %.1f'
              % (ss['mean_bps'], ss['median_bps'], ss['p90_bps'], ss['sd_bps'] or 0))
        print('  config source: %s   excluded (unknown config): %d'
              % (ss['attribution'], ss['excluded_unknown_config']))
        print('  bench currently models: %.1f bps' % 35.0)
    fr = result['fill_rate']
    if fr:
        print('\nentry fill rate: %.1f%%  (%d filled of %d resolved)'
              % (fr['fill_rate'] * 100, fr['filled'], fr['resolved_entry_attempts']))
        if fr.get('current_era_fill_rate') is not None:
            print('  CURRENT ERA (since %s): %.1f%%  (%d of %d) -- use this one; the lifetime figure'
                  % (fr['current_era_since_utc'][:10], fr['current_era_fill_rate'] * 100,
                     fr['current_era_filled'], fr['current_era_resolved']))
            print('  pools the -4411 tokenized-equity era that ended 2026-07-29.')
        print('  outcomes: %s' % fr['outcomes'])
        print('  bench currently assumes: 100%')
    for n in result['notes']:
        print('\nNOTE: ' + n)
    print('\nwritten: %s' % OUT)


if __name__ == '__main__':
    main()
