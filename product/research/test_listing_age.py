"""Listing age, WITHOUT look-ahead.

The sweep's first version filtered on `len(d.funding[sym]) >= 90` -- the symbol's TOTAL print count
in the cache today. That is a look-ahead: a symbol with 90 prints now did not have them in 2024, so
the filter quietly selects instruments that survived long enough to accumulate them, and then reports
the survivors' returns as if they had been tradeable all along. It produced +96.4% CAGR against the
incumbent's +81.5% with zero losing quarters, which is exactly the shape a survivorship artefact has.

This asks the only honest version of the question: at the moment of entry, had this symbol already
published N funding prints? Strictly backward-looking by construction -- bisect_left over the sorted
print times can never see past t0.
"""
import sys, bisect, math, statistics
from collections import defaultdict
from datetime import datetime, timezone
sys.path.insert(0, r'C:\APEX\product\research')

from bench import Bench, Data, funding_signal
import portfolio_sim as P

# THE LIVE CONFIGURATION IS READ, NOT RESTATED. `Bench.live_params()` opens the same
# edge_library.json the deployed system loads, so a config change propagates here by itself.
# This replaced a hand-copied literal that had to be maintained in nine files: shipping slots 24 on
# 2026-08-21 made eight of them lie, correcting all eight took a commit, and reverting to 16 the next
# day made six lie again in the opposite direction plus two that had been switched to simulate 24 as
# "live". Figures quoted in this file's own docstring were computed under whatever configuration was
# live when they were written and are statements about that configuration, not about today's.
LIVE = Bench.live_params()

# LAZY (2026-08-27). `verify_candidate.py signal ...` imports this file for its gate
# functions and must not pay for a Data load -- or, before the main-guard below existed,
# run every simulation in it as an import side effect.
d = None


def age_gated_signal(min_prints, thr=2.0, max_prints=None):
    """Trade a symbol only while its age-at-entry sits inside [min_prints, max_prints).

    THE UPPER BOUND WAS ADDED 2026-08-27 AND IT IS THE HALF THAT MATTERED. A minimum-age gate can
    only ever ask "does excluding the newest names help?". It cannot ask the question the extended
    history forced open: **is the edge ONLY in the new names?**

    That question arrived from `history_extension_report.py`. With the caches backfilled to 2020 the
    live configuration loses in 2020, 2021, 2022 and 2023 and wins in 2024, 2025 and 2026 -- and the
    turn coincides with the universe going 96 -> 747 symbols, so era and breadth are confounded. The
    confound breaks by holding the universe fixed: re-run the WINNING years on only the 96 names that
    already existed in 2021, and the result is +0.6% / -5.2% / -0.6% against +25.1% / +51.7% /
    +22.8%. Same years, same signal, same everything except which instruments are in the book.

    So it is not that the strategy needs many names. It is that it does not work on OLD names, in any
    era, including the ones it wins overall. This gate measures that inside a single era, where no
    regime difference can explain it.

    Ages are in funding PRINTS, not days, and the two stopped being interchangeable when Binance
    moved much of the universe from 8h to 4h and 1h funding: 90 prints is 30 days at three a day and
    less than four at twenty-four. Read every threshold below as "this much published history", which
    is the quantity the signal actually depends on, and not as an age in days.
    """
    base = funding_signal(thr, invert=True)

    def sig(data, sym, t):
        keys = data.funding_keys(sym)
        # prints strictly BEFORE t -- the history that existed when the decision was made
        n = bisect.bisect_left(keys, t)
        if n < min_prints:
            return 0
        if max_prints is not None and n >= max_prints:
            return 0
        return base(data, sym, t)

    sig.__name__ = (f'funding_thr{thr}_prints{min_prints}'
                    + (f'_to{max_prints}' if max_prints is not None else ''))
    return sig


def days_gated_signal(min_days, thr=2.0, max_days=None):
    """Same gate, measured in DAYS SINCE THE FIRST PRINT rather than in print count.

    WHY BOTH EXIST. The print-count gate above is honest and backward-looking, but a print is not a
    fixed amount of time any more: Binance runs 8h, 4h and 1h funding across the universe, so 270
    prints is 90 days on an 8h symbol and under 12 on a 1h one -- and short intervals cluster on
    exactly the newly-listed names this file is about. The print gate therefore labels a heterogeneous
    cohort with a single age, and the direction of its result survives that while the magnitude
    labels do not.

    Age here is `t - first_print`, which is the same backward-looking quantity: the first print
    cannot move, and nothing after t is read.
    """
    base = funding_signal(thr, invert=True)
    DAY = 86400000

    def sig(data, sym, t):
        keys = data.funding_keys(sym)
        if not keys:
            return 0
        age = (t - keys[0]) / DAY
        if age < min_days:
            return 0
        if max_days is not None and age >= max_days:
            return 0
        return base(data, sym, t)

    sig.__name__ = (f'funding_thr{thr}_days{min_days}'
                    + (f'_to{max_days}' if max_days is not None else ''))
    return sig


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


def acct_t(r):
    v = r['rets']
    sd = statistics.pstdev(v)
    return statistics.mean(v) / (sd / math.sqrt(len(v))) if sd > 0 else float('nan')


# THE WINDOW IS PINNED AND THE CAPITAL IS FLOOR-FREE, AND BOTH ARE LOAD-BEARING (2026-08-27).
#
# The caches were backfilled to 2020Q1 today, so a bare simulate() now runs seven years on one
# compounding path -- and the live configuration on a $290 account falls to $80.98 by 2021Q4, at
# which point a 5.31% position is $4.30, below the $5 exchange floor, and 83,208 entries are blocked.
# Every quarter from 2022Q1 on prints exactly +0.0%.
#
# That is not merely noisy, it would have INVENTED this file's answer. The young-only row barely
# trades in 2020-2021 (there are almost no young names then) so it survives the blowup, while the
# old-only row takes it in full. Comparing them over that window measures which row got to skip the
# bankruptcy, and it would have confirmed the hypothesis this file was written to test.
#
# So the split runs inside ONE era, 2024Q1 onward, where young and old names both exist in quantity
# and no regime difference can explain a gap between them; and on capital large enough that the
# minimum-notional floor is not silently reshaping either book.
if __name__ == '__main__':
    d = Data()
    # ---- LEVERAGE MODE: `python test_listing_age.py LEVER` ------------------------------------------
    #
    # The 30-90d band earns the incumbent's CAGR on 5.2 of 16 slots at 15.1% drawdown against 35.1%. The
    # obvious question is whether that headroom is real spare capacity or an accounting artefact of a book
    # only a third deployed -- so: deploy it, and watch the drawdown.
    #
    # IT CANNOT BE DEPLOYED BY SIZING ALONE, and establishing that is half the point of this mode.
    # `portfolio_sim` reproduces `SizePortfolio`: per-position = min(risk_pct, max_gross_pct /
    # max_concurrent). At 16 slots that is min(risk_pct, 85/16 = 5.31%), so raising risk_pct from 6 to 12
    # changes NOTHING -- the ceiling binds and both produce byte-identical results, which is precisely the
    # confusion recorded in `gross_ceiling_scales_not_refuses`.
    #
    # The only lever that moves size is the gross ceiling itself. So this is a LEVERAGE question wearing a
    # sizing question's clothes, and the rows say so by moving risk_pct and max_gross_pct together in
    # fixed proportion. 1.0x is live. Note that 160% gross was already run once as a leverage experiment
    # and REVERTED, so nothing here is a proposal -- it is a measurement of what the band's drawdown
    # advantage is actually worth.
    #
    # The null: drawdown scales roughly linearly with gross. If it does, 15.1% at 2.0x is ~30% and lands
    # exactly on the circuit breaker, meaning the headroom was never spare -- it was the price of entry.
    # The incumbent is levered alongside so the comparison is like-for-like at every rung.
    LEVERS = [(1.0, 6.0, 85.0), (1.5, 9.0, 127.5), (2.0, 12.0, 170.0), (2.5, 15.0, 212.5)]

    ONLY = sys.argv[1] if len(sys.argv) > 1 else None   # substring filter, so one band can be re-run alone
    SINCE = '2024Q1'
    BASE = dict(LIVE, since_q=SINCE, start_equity=100000.0)

    HDR = (f'{"configuration":<36}{"CAGR":>9}{"Sharpe":>8}{"maxDD":>8}{"worstMo":>9}'
           f'{"open":>6}{"acct t":>8}{"topQ%":>7}{"negQ":>6}{"postSpk":>9}')
    print(f'window {SINCE}+ , start equity $100,000 (floor-free)')
    print(HDR); print('-' * len(HDR), flush=True)

    for label, kw, name in [
        ('incumbent (no age gate)', {}, 'incumbent control'),
        ('age >= 30d, AS OF entry', {'signal_override': age_gated_signal(90)}, 'age_asof_30d'),
        ('age >= 90d, AS OF entry', {'signal_override': age_gated_signal(270)}, 'age_asof_90d'),
        ('age >= 180d, AS OF entry', {'signal_override': age_gated_signal(540)}, 'age_asof_180d'),
        # The complements. If the edge is a new-listing phenomenon, these two rows separate cleanly and
        # the incumbent's whole result sits in the first one.
        ('YOUNG ONLY  (< 270 prints)', {'signal_override': age_gated_signal(0, max_prints=270)},
         'age_young_only'),
        ('OLD ONLY    (>= 540 prints)', {'signal_override': age_gated_signal(540)}, 'age_old_only'),
        ('MIDDLE      (270-540)', {'signal_override': age_gated_signal(270, max_prints=540)},
         'age_middle_only'),
        # The same split in DAYS, because a print stopped being a fixed unit of time when much of the
        # universe moved off 8h funding -- and the short intervals cluster on the new listings.
        ('DAYS: first 7d only', {'signal_override': days_gated_signal(0, max_days=7)}, 'age_d0_7'),
        ('DAYS: first 30d only', {'signal_override': days_gated_signal(0, max_days=30)}, 'age_d0_30'),
        ('DAYS: first 90d only', {'signal_override': days_gated_signal(0, max_days=90)}, 'age_d0_90'),
        ('DAYS: after 90d only', {'signal_override': days_gated_signal(90)}, 'age_d90_plus'),
        # BANDS. The cumulative rows above cannot locate the effect: "first 90d" wins (+39.4%) while
        # "first 30d" LOSES (-9.6%) and "first 7d" loses harder (-10.2%), so the return is not in the
        # newest names at all -- it is somewhere between. And "age >= 30d" earns only 8.2% despite
        # containing the whole productive band, because with 16 slots ranked on |funding| the older names
        # crowd it out: that row holds 13.4 open positions against 9.6. Disjoint bands, so the cohorts
        # cannot borrow each other's slots.
        ('BAND: 30-60d', {'signal_override': days_gated_signal(30, max_days=60)}, 'age_band_30_60'),
        ('BAND: 60-90d', {'signal_override': days_gated_signal(60, max_days=90)}, 'age_band_60_90'),
        ('BAND: 30-90d', {'signal_override': days_gated_signal(30, max_days=90)}, 'age_band_30_90'),
        ('BAND: 90-180d', {'signal_override': days_gated_signal(90, max_days=180)}, 'age_band_90_180'),
    ] + [
        ('LEVER %.1fx band 30-90d' % mult,
         {'signal_override': days_gated_signal(30, max_days=90), 'risk_pct': rp,
          'max_gross_pct': mg},
         'age_band_30_90_lever%.1f' % mult)
        for mult, rp, mg in LEVERS
    ] + [
        ('LEVER %.1fx incumbent' % mult, {'risk_pct': rp, 'max_gross_pct': mg},
         'incumbent_lever%.1f' % mult)
        for mult, rp, mg in LEVERS
    ]:
        if ONLY and ONLY not in label:
            continue
        r = P.simulate(data=d, **dict(BASE, **kw))
        if r is None:
            print(f'{label:<36}   (too few periods)', flush=True)
            continue
        q = quarters(r); vals = list(q.values())
        tot = sum(abs(v) for v in vals) or 1.0
        ps = P.simulate(data=d, **dict(BASE, **kw, since_q='2025Q4'))
        t = acct_t(r)
        print(f'{label:<36}{r["cagr"]:>8.1f}%{r["sharpe"]:>8.2f}{r["max_dd"]:>7.1f}%{r["worst_month"]:>8.1f}%'
              f'{r["avg_open"]:>6.1f}{t:>8.2f}{abs(max(vals,key=abs))/tot*100:>7.1f}'
              f'{sum(1 for v in vals if v<0):>4d}/{len(vals):<2d}{(ps["cagr"] if ps else float("nan")):>8.1f}%',
              flush=True)
        Bench.log_screen(name, n=len(r['rets']), mean_bps=r['cagr'], t_stat=(0.0 if t != t else t),
                         verdict='account-level sweep', note=label + ' (no look-ahead)',
                         sharpe=r['sharpe'], max_dd=r['max_dd'], avg_open=r['avg_open'])
