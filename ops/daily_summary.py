"""One screen that answers the three questions worth asking every morning.

WHY THIS EXISTS. The answers were already being produced -- by the data-cache validator, by
live_vs_bench, by the trials ledger -- into three separate logs in three formats, none of which says
anything about the other two. Nobody reads three logs daily. So the questions that matter went
unasked for days at a time:

    Is the data under the research honest?      caches were 331h stale and nothing said so
    Does live still agree with the model?       the reconciliation compared 23 days to 7 and
                                                called the difference drift
    Is the trials budget being spent on us?     3,105 of 4,039 trials searched a universe the
                                                account does not trade

Every one of those was found by someone going and looking, weeks late. This makes not-looking the
expensive option.

DESIGN RULE: no aggregate that hides a per-item failure. A cache set is only as fresh as its stalest
member, and "average freshness" is exactly the number that let one dead cache hide behind 600 live
ones. Freshness is measured by CONTENT -- the newest row in the file -- never by mtime, because a
file rewritten by a run that fetched nothing has a current mtime and stale data.

Run:  python ops/daily_summary.py       (wired into run_data_refresh.ps1)
Writes: storage/research/daily_summary.txt
"""
from __future__ import annotations

import glob
import json
import math
import os
import statistics
import sys
from datetime import datetime, timezone

APEX = r'C:\APEX'
OUT = os.path.join(APEX, 'storage', 'research', 'daily_summary.txt')

# (directory, glob, how to read the newest timestamp, unit) -- each cache carries its own row shape,
# which is exactly why a single generic reader would silently mis-read one of them.
# A CACHE CANNOT BE FRESHER THAN ITS SOURCE PUBLISHES (added 2026-08-18).
#
# The last column used to be a flat "STALE if median > 30h" for every row. On 2026-08-18 that called
# mark_price_cache and premium_index_cache STALE at 35.4h while both were at their source's maximum:
# they are built from data.binance.vision DAILY ARCHIVES, and yesterday's archive is published a day
# late -- checked directly, the 08-17 file did not exist at 11:00 UTC on 08-18. Their newest possible
# row was 08-16 23:00, exactly what they held.
#
# Half a working day went into that false alarm, including 90 minutes watching a downloader that was
# correctly doing nothing. A column that screams when everything is fine is a column people stop
# reading, which is the same design rule this file already states about delisted symbols -- applied
# there and forgotten here.
#
# So each cache declares the cadence of the source BEHIND it, and the flag compares against that:
#   REST/API-fed  -> should be hours old; 30h means something is broken
#   daily archive -> cannot beat ~48h; 60h means two publications were missed
CACHES = [
    ('funding_cache',      '*.csv',    'col0', 'ms', 30.0,  'REST'),
    ('mark_price_cache',   '*_1h.csv', 'col0', 'ms', 60.0,  'daily archive'),
    ('kline_cache',        '*_1h.csv', 'col0', 'ms', 30.0,  'live loop + backfill'),
    ('spot_kline_cache',   '*.csv',    'col0', 'ms', 30.0,  'backfill'),
    # SOURCE CORRECTED 2026-08-22, and the limit with it. Labelled 'REST' at 30h, but
    # ops/refresh_vision_caches.py pulls it from BASE = data.binance.vision/.../daily -- the
    # same public daily archive as premium_index_cache, which sits here at 60h. The 08-18 pass
    # that raised mark_price_cache and premium_index_cache off the flat 30h missed this one,
    # its own sibling from the same script. It has been reading STALE at 33h ever since while
    # sitting at its source's maximum -- the exact false positive that pass existed to remove.
    # Caught only because the freshness verdict below was about to make the nightly refresh
    # report STALE_AFTER_REFRESH on it, every night, forever.
    ('binance_oi_cache',   '*.csv',    'any',  's',  60.0,  'daily archive'),
    ('premium_index_cache', '*.csv',   'col0', 'ms', 60.0,  'daily archive'),
]

# WHICH CACHES run_data_refresh.ps1 ACTUALLY OWNS. Staleness in one of these is that job failing at
# the thing it exists to do; staleness in an unowned one is a known gap it deliberately declines to
# close. Collapsing the two is what let the refresh write "OK -- all refresh steps executed" on a
# night its own audit printed STALE (found 2026-08-22).
#
# kline_cache is UNOWNED on purpose: there is no scheduled `backfill-klines all 1h`, the _1h files
# are maintained by the live loop for its own symbols, and run_data_refresh.ps1 explains at length
# why adding 745 symbols of hourly backfill to a nightly job on a box placing real orders is not
# worth it. Reporting it is right. Failing the refresh for it would cry wolf every night, which is
# how a check earns being ignored.
REFRESH_OWNS = {'funding_cache', 'mark_price_cache', 'spot_kline_cache',
                'binance_oi_cache', 'premium_index_cache'}
CACHE_VERDICT = os.path.join(APEX, 'runtime', 'logs', 'cache_freshness.json')

def _live_slots():
    """maxConcurrent of the one enabled edge, read from the file the live system loads."""
    lib = json.load(open(os.path.join(APEX, 'product', 'configuration', 'defaults',
                                      'edge_library.json'), encoding='utf-8-sig'))
    live = [e for e in (lib.get('edges') or []) if e.get('enabled')]
    return int(live[0]['maxConcurrent']) if len(live) == 1 else None


lines = []


def say(s=''):
    lines.append(s)
    print(s)


def newest_ts(path, mode, unit):
    """Newest timestamp in a file, by CONTENT. Returns epoch seconds or None."""
    best = None
    try:
        with open(path, encoding='utf-8-sig') as f:
            for line in f:
                parts = line.split(',')
                cand = None
                if mode == 'col0':
                    a = parts[0].strip()
                    if a.isdigit():
                        cand = int(a)
                else:
                    for p in parts[:3]:
                        p = p.strip()
                        if p.isdigit() and len(p) >= 9:
                            cand = int(p)
                            break
                if cand is None:
                    continue
                if unit == 'ms':
                    cand //= 1000
                if best is None or cand > best:
                    best = cand
    except Exception:
        return None
    return best


def section(title):
    say()
    say('=' * 78)
    say(title)
    say('=' * 78)


now = datetime.now(timezone.utc)
say('APEX DAILY SUMMARY   %s UTC' % now.strftime('%Y-%m-%d %H:%M'))

# ---- 1. IS THE DATA HONEST? ---------------------------------------------------------------------
section('1. DATA -- freshness measured by CONTENT, reported by the STALEST member')
worst_overall = 0.0
cache_rows = []
for d, pat, mode, unit, limit_h, source in CACHES:
    files = glob.glob(os.path.join(APEX, 'storage', d, pat))
    if not files:
        say('  %-22s NO FILES' % d)
        worst_overall = max(worst_overall, 9999)
        continue
    ages = []
    for p in files:
        t = newest_ts(p, mode, unit)
        if t:
            ages.append((now.timestamp() - t) / 3600.0)
    if not ages:
        say('  %-22s %d files, NONE readable' % (d, len(files)))
        continue
    ages.sort()
    median = ages[len(ages) // 2]
    # DELISTED SYMBOLS ARE NOT STALE DATA. The first version of this reported the plain maximum, which
    # read 17,579h for every cache -- two years, because some symbol stopped trading in 2024 and its
    # last row is legitimately from then. A column that screams on every line is a column people stop
    # reading, so dead files are counted separately and the "worst live" figure excludes them.
    DEAD_H = 30 * 24.0
    live_ages = [a for a in ages if a < DEAD_H]
    dead = len(ages) - len(live_ages)
    worst_live = live_ages[-1] if live_ages else float('nan')
    stale = median >= limit_h
    owned = d in REFRESH_OWNS
    flag = '  OK' if not stale else (' STALE' if owned else 'STALE*')
    worst_overall = max(worst_overall, median)
    say('  %-22s %4d files   median %6.1fh   worst live %6.1fh   delisted %3d %s  (%s, limit %.0fh)'
        % (d, len(files), median, worst_live, dead, flag, source, limit_h))
    cache_rows.append({'cache': d, 'files': len(files), 'median_h': round(median, 1),
                       'worst_live_h': None if worst_live != worst_live else round(worst_live, 1),
                       'delisted': dead, 'limit_h': limit_h, 'stale': bool(stale),
                       'refresh_owns': owned})

# THE VERDICT LEAVES THIS PAGE IN A FORM A JOB CAN READ. A printed STALE that only a human sees is
# how run_data_refresh.ps1 came to write "OK" on a night this very section said otherwise.
_owned_stale = [r["cache"] for r in cache_rows if r["stale"] and r["refresh_owns"]]
_unowned_stale = [r["cache"] for r in cache_rows if r["stale"] and not r["refresh_owns"]]
if _unowned_stale:
    say("  STALE* = stale but NOT owned by the nightly refresh: %s." % ", ".join(_unowned_stale))
    say("    See the coverage note in ops/run_data_refresh.ps1 -- reported, deliberately not chased.")
try:
    with open(CACHE_VERDICT, "w", encoding="utf-8") as _f:
        json.dump({"utc": now.isoformat(), "caches": cache_rows,
                   "owned_stale": _owned_stale, "unowned_stale": _unowned_stale,
                   "verdict": "STALE_AFTER_REFRESH" if _owned_stale else "FRESH"}, _f, indent=1)
    say("  freshness verdict: %s%s"
        % ("STALE_AFTER_REFRESH -- " + ", ".join(_owned_stale) if _owned_stale else "FRESH",
           "" if _owned_stale else " (every cache this refresh owns is inside its limit)"))
except Exception as _e:
    say("  could not write the freshness verdict: %s" % _e)

# ---- 2. DOES LIVE AGREE WITH THE MODEL? ---------------------------------------------------------
section('2. LIVE vs MODEL -- the burn-in, and what its bands were derived on')
try:
    r = json.load(open(os.path.join(APEX, 'storage', 'research', 'live_vs_bench_report.json'),
                       encoding='utf-8'))
    smp = r.get('sample', {})
    say('  generated %s   criteria frozen %s'
        % (r.get('generated_utc', '?')[:16], (r.get('criteria_frozen_utc') or '?')[:10]))
    say('  scored %s of %s target      overall: %s'
        % (smp.get('scored_trades', '?'), smp.get('n_target', '?'), r.get('overall', '?')))
    for k, c in (r.get('checks') or {}).items():
        if 'verdict' in c:
            band = c.get('band_at_n')
            say('    %-22s obs %-8s pred %-8s %s'
                % (k, round(c.get('observed', 0), 4), round(c.get('predicted', 0), 4), c['verdict']))
            # THE ATTRIBUTION LINE (added 2026-08-28). stop_rate has read FAIL_HIGH against a band
            # frozen at 12 slots on tier DEEP while the account has run 16 slots with no liquidity
            # floor since 2026-08-12. A check that is permanently red and cannot be attributed stops
            # being read, and a check nobody reads has stopped gating -- the same failure recorded for
            # the deploy verifier's "known harmless WARN". So the model's expectation AT THE LIVE
            # CONFIGURATION is printed beside the verdict. It does not change the verdict.
            m = c.get('model_at_live_config')
            if isinstance(m, dict):
                if m.get('available'):
                    say('    %-22s model at the LIVE config predicts %.4f (n=%d, %s+) -- '
                        'attribution only, the frozen band above is unchanged'
                        % ('', m['stop_rate'], m['n'], m.get('since_q', '?')))
                else:
                    say('    %-22s model-at-live-config unavailable: %s'
                        % ('', m.get('why', 'unknown')))
    prov = r.get('criteria_provenance')
    if prov:
        say('  PROVENANCE: bands derived on tier=%s while live routes with %s'
            % (prov.get('derived_on_tier'), prov.get('live_routes_on')))
    # WHAT THE VERDICT ABOVE IS ACTUALLY COMPARING (added 2026-08-23).
    #
    # The frozen criteria are a pre-registration and MUST NOT be moved because a result disappoints
    # -- their entire value is being timestamped and immutable, and this file does not touch them.
    # But a reader has to know what they describe, because two things have changed underneath them
    # and both push the comparison the same way:
    #
    #   1. THE CONFIG. They were derived at max_concurrent=12 on 2026-08-07. The account moved to 16
    #      on 2026-08-12 by explicit operator decision. More concurrent names is more stop exposure,
    #      so a stop_rate reading FAIL_HIGH against a 12-slot band is partly measuring the slot change.
    #   2. THE ENGINE. Derived from Bench._trade before the min-notional floor correction (08-20),
    #      before gross-ceiling scaling became the default (08-22), and before Data.price_at stopped
    #      clamping past the end of a cache (08-22). Every account-level number from that engine has
    #      since moved.
    #
    # And the target the bands aim at was itself retired by measurement: n>=150 reaches only t=1.20,
    # and the account needs ~602 days to reach t=2.0 even in the favourable regime. So a PASS here
    # would not have established anything either -- the verdict is informative about neither outcome.
    #
    # Printed rather than fixed, deliberately. Re-deriving criteria whenever the configuration moves
    # means never failing them, which is worse than a stale band; and silently leaving a DIVERGENCE
    # that fires forever is how a check teaches people to skip it.
    # The report's provenance block does not carry the config -- the frozen file does. Read it there
    # rather than inferring, so this line is never a guess about what the bands describe.
    try:
        _crit = json.load(open(os.path.join(APEX, 'storage', 'research', 'acceptance_criteria.json'),
                               encoding='utf-8-sig'))
        cfg = _crit.get('config') or {}
    except Exception:
        cfg = {}
    frozen_slots = cfg.get('max_concurrent')
    try:
        live_slots = _live_slots()
    except Exception:
        live_slots = None
    if frozen_slots and live_slots and int(frozen_slots) != int(live_slots):
        say('    READ THE VERDICT WITH THIS: bands are for max_concurrent=%s, live runs %s'
            % (frozen_slots, live_slots))
        say('    (frozen 2026-08-07; slots changed 2026-08-12) and the engine behind them predates')
        say('    the floor, gross-ceiling and price_at corrections. Immutable on purpose -- but a')
        say('    DIVERGENCE here is partly the config moving, and n>=150 only ever reached t=1.20.')
    cb = r.get('circuit_breaker') or {}
    if cb.get('available'):
        say('  breaker: peak %.2f, equity %.2f, drawdown %.1f%%, halts entries at %.2f'
            % (cb.get('high_water_mark_usd', 0), cb.get('current_equity_usd', 0),
               cb.get('drawdown_pct', 0), cb.get('halts_new_entries_at_usd', 0)))
except Exception as e:
    say('  live_vs_bench_report.json unreadable: %s' % e)

# ---- 3. IS THE TRIALS BUDGET BEING SPENT ON US? -------------------------------------------------
section('3. TRIALS -- what the significance bar is being spent on')
try:
    rows = [json.loads(l) for l in
            open(os.path.join(APEX, 'storage', 'research', 'trials_ledger.jsonl'), encoding='utf-8')
            if l.strip()]
    n = len(rows)
    bar = abs(statistics.NormalDist().inv_cdf(1 - (1 - (1 - 0.05) ** (1.0 / n)) / 2))
    say('  %d trials logged   Sidak bar |t| >= %.3f' % (n, bar))
    by_src = {}
    for x in rows:
        by_src[x.get('source', '(none)')] = by_src.get(x.get('source', '(none)'), 0) + 1
    for k, v in sorted(by_src.items(), key=lambda kv: -kv[1])[:5]:
        say('    %-28s %5d  (%4.1f%% of the budget)' % (k, v, v / n * 100))
    # The universe a trial searched is recorded since 2026-08-15. Trials that do not carry it are
    # from before that and cannot be audited -- say so rather than assuming they were fine.
    # IS THE BUDGET BUYING ANYTHING? (2026-08-22) The section above says what the bar is being spent
    # ON; this says whether the spending is buying a look nobody has taken. The scan is bounded and
    # deterministic, so it re-runs the same names until a new DATA SOURCE appears -- and from
    # 2026-08-16 to 08-21 it produced SIX consecutive nights of zero new hypotheses, 576 trials, and
    # nothing anywhere said so. Zero new is the normal state between data arrivals; a run of them is
    # the signal, so this reports the streak rather than the night.
    seen, nights = set(), {}
    for x in sorted(rows, key=lambda r: str(r.get('utc') or '')):
        night = str(x.get('utc') or '')[:10]
        nights.setdefault(night, [0, 0])
        nights[night][0] += 1
        if x.get('name') not in seen:
            nights[night][1] += 1
            seen.add(x.get('name'))
    idle = 0
    for night in sorted(nights, reverse=True):
        if nights[night][1] == 0:
            idle += 1
        else:
            break
    say('  distinct hypotheses behind those trials: %d of %d' % (len(seen), n))
    if idle:
        # ACROSS ALL SOURCES on purpose, and this will read LOWER than the scan's own figure --
        # the scan reports its own streak (6 nights on 2026-08-22) while a manual run on any night
        # resets this one. Both are right for their question: the scan asks "am I still searching",
        # this page asks "did the project take any new look at all".
        say('  NIGHTS WITH NO NEW HYPOTHESIS (any source): %d in a row -- the wired space is'
            % idle)
        say('    enumerated; a new hypothesis needs a new DATA SOURCE, not another night.')
    else:
        last = sorted(nights)[-1] if nights else None
        if last:
            say('  newest looks: %d of %d trials on %s were hypotheses never logged before'
                % (nights[last][1], nights[last][0], last))

    with_tier = [x for x in rows if x.get('tier')]
    say('  trials recording their search universe: %d of %d' % (len(with_tier), n))
    if with_tier:
        tiers = {}
        for x in with_tier:
            tiers[x['tier']] = tiers.get(x['tier'], 0) + 1
        say('    ' + ', '.join('%s=%d' % kv for kv in sorted(tiers.items())))
except Exception as e:
    say('  trials_ledger.jsonl unreadable: %s' % e)

# ---- 4. THE ACCOUNT ------------------------------------------------------------------------------
section('4. ACCOUNT -- the book as it stands')
try:
    st = json.load(open(os.path.join(APEX, 'runtime', 'live', 'mainnet',
                                     'edge_library_execution_state.json'), encoding='utf-8-sig'))
    o = st.get('open', [])
    eq = st.get('capital0', 0.0)
    L = sum(x['notional'] for x in o if x.get('side') == 'LONG')
    S = sum(x['notional'] for x in o if x.get('side') == 'SHORT')
    g = L + S
    net_pct = ((L - S) / g * 100 if g else 0)
    say('  equity %.2f   open %d   gross %.1f%% of equity   net %+.1f%% of gross'
        % (eq, len(o), (g / eq * 100 if eq else 0), net_pct))
    # WHERE THE LIVE PnL ACTUALLY LIVES, because the obvious file says the opposite (noted
    # 2026-08-22 after losing ten minutes to it). runtime/live/mainnet/pnl_truth.json reads
    # Classification=LIVE_PNL_BLOCKED, PnlTruthVerdict=NO_OWNER_PNL_BLOCKED, LiveTradesActive=false
    # and every PnL field zero -- while the book above holds real money. It is not describing this
    # account. It is written by OwnerMonetizationService, whose authorPath is
    # runtime/replay/current/metrics.json: the dormant legacy owner/replay pipeline, which says
    # "blocked" because no owner is bound, which is its permanent state. Its only readers are a
    # maintenance file list, MachineTruthService's own report line, and OperatorCockpit's state
    # exporter -- and the cockpit has had no binary since 2026-06-22. Nothing gates trading on it.
    #
    # Said here rather than fixed in C#: the file is harmless, and a scary-looking artifact of a dead
    # subsystem costs exactly one reader's afternoon each time, which is what this page is for. Same
    # lesson as the two months of "Starting OperatorCockpit..." that started nothing.
    say('  realized %.2f   (pnl_truth.json is the DORMANT legacy owner/replay subsystem --'
        % st.get('realized', 0.0))
    say('    LIVE_PNL_BLOCKED there is its permanent state, not a statement about this account)')
    # WHY THIS LINE EXISTS. The config declares maxNetExposurePctOfGross = 20 and the book routinely
    # reads far outside it -- 2026-08-18 it sat at -82.7%, fifteen shorts against one long. That looks
    # exactly like a broken constraint and it is not one: neutrality is enforced when a BASKET is
    # sized, and with a 48h hold on an 8h step the account carries about six overlapping baskets that
    # exit asymmetrically. Nothing constrains the aggregate, deliberately -- portfolio_sim measured
    # book-level neutrality (book_neutral) and it was worse on every axis AND raised the tilt.
    #
    # The model measured the resulting drift: |net| averages 28.8% of gross, sits outside the declared
    # limit 35.7% of the time, and reaches 100%. So the number to print is not the breach, it is WHERE
    # IN THAT DISTRIBUTION the book is standing. Without it a reader spends twenty minutes rediscovering
    # that a designed behaviour is not a bug -- which is what happened the morning this line was added.
    MODEL_MEAN_TILT, MODEL_BREACH_RATE = 28.8, 35.7
    a = abs(net_pct)
    if a <= 20.0:
        where = 'inside the 20%% basket limit'
    elif a >= 95.0:
        where = 'fully directional -- the extreme the model reaches, not beyond it'
    else:
        where = 'past the 20%% basket limit, which the model does %.0f%% of the time' % MODEL_BREACH_RATE
    say('  book tilt %.1f%% vs model mean %.1f%% -- %s' % (a, MODEL_MEAN_TILT, where))
    say('    (basket neutrality is enforced at sizing; book-level drift is measured and deliberate)')
    say('  closed %d   ledger append failures %d'
        % (st.get('closedCount', 0), st.get('closedTradeAppendFailures', 0)))
    # max(0, ...) because the cycle writes continuously and can be a few seconds ahead of the moment
    # this page started rendering. "-0.8 minutes ago" is not a clock problem worth alarming about,
    # but it is the kind of nonsense that makes a reader distrust the numbers beside it.
    upd = st.get('lastUpdateMs', 0) / 1000
    say('  decision cycle last wrote %.1f minutes ago' % max(0.0, (now.timestamp() - upd) / 60))
except Exception as e:
    say('  execution state unreadable: %s' % e)

# ---- VERDICT -------------------------------------------------------------------------------------
section('WHAT WOULD MAKE TOMORROW WORSE THAN TODAY')
say('  Anything on this page that changed for a reason nobody wrote down.')
say('  Data stale, bands derived elsewhere, budget spent on a universe we do not trade --')
say('  each was found weeks late by someone going to look. This page is the looking.')

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, 'w', encoding='utf-8') as f:
    f.write('\n'.join(lines) + '\n')
print('\nwritten: %s' % OUT)
