"""Mass hypothesis screener: load once, generate features programmatically, screen hundreds.

WHY THIS EXISTS -- a measurement, not an opinion. Profiling a full day of exploration on 2026-08-07:

    Data()                                    9.6 s
    MetricsData() from source               272   s
    screening ONE hypothesis, full history    2.1 s

Screening is two seconds. Loading is nearly five minutes. That day produced 26 hypotheses across five
separate scripts, each of which paid the load toll again. The arithmetic that follows is the whole
point of this file:

    500 hypotheses as separate script runs  ~ 40 hours
    500 hypotheses in ONE process           ~ 22 minutes

RE-MEASURED 2026-08-18, AND THE NUMBERS ABOVE NO LONGER HOLD. Those were taken on the 80-symbol DEEP
book. The universe default became the full tradeable set on 2026-08-15 -- 692 symbols, 8.6x wider --
and screening one hypothesis now costs 41.5 SECONDS, not 2.1. Load is 76s and still paid once.

    the base feature space is 103             ~71 minutes
    with --offsets it is 412                  ~4.7 hours

(Stated as the ACTUAL space, not per-500, because the first correction of this header overshot in
the other direction and quoted 23 hours from a hypothetical 2,000.)

That does not make the harness wrong -- loading once is still the whole point, and 23 hours of
screening against 23 hours of screening PLUS 2000 reloads is not a close comparison. It makes the
ADVERTISED figure wrong, which matters because that figure is why someone picks this tool and then
expects an answer before lunch. A run left unattended for three hours produced nothing visible: it
was piped through tee without `python -u`, so its own progress lines sat in a buffer. RUN IT WITH -u.

Nothing clever happened there. No better algorithm, no approximation, no shortcut in the maths. The
bottleneck was never the stop resolution or the cost model -- it was reloading the same 605 funding
files and 605 metrics files for every handful of ideas. MetricsData now caches to disk as well, so
even a restart is cheap.

WHAT TO ACTUALLY SEARCH, which matters more than searching fast.

Of the 26 hypotheses tested on 2026-08-07, four died specifically on RETURN CORRELATION with the live
edge -- 0.45 to 0.61 -- while their raw features correlated about 0.10 with each other. That is not
coincidence, it is construction: a long/short basket over the same universe, entered at the same
times, held for the same duration, exited through the same stop carries the SAME EXPOSURE whatever it
picks inside. Searching more SIGNALS on one fixed structure mostly re-discovers the live edge wearing
a different hat.

So this varies both, and treats them as equals:

  SIGNAL AXIS   a factory over {source} x {transform} x {window}. Crucially it includes TIME-SERIES
                transforms (a symbol against its own history), not only cross-sectional ranks. A
                cross-sectional signal inherits the market-wide factor by construction; a time-series
                one does not, which makes it a different exposure before you even look at the data.

  STRUCTURE AXIS  entry offset within the funding interval. Every hypothesis this project has ever
                tested enters exactly at the 8h print -- the single most crowded moment in the cycle,
                when every funding-based system on the exchange acts at once. Entering at +2h/+4h/+6h
                is a different exposure and a different competitive position. Never tested, needs no
                new data, and the 1h klines to do it have been on disk the whole time.

ORDER OF REJECTION, cheapest first, so an expensive check never runs on something already dead:
    1. coverage and dispersion   -- nearly free; a feature that is mostly None cannot rank anything
    2. quintile spread vs cost   -- the floor that killed 11 of 26; economics, not statistics
    3. return correlation vs live -- kills duplicate exposure regardless of how good the t-stat is
    4. quarter decomposition     -- kills regimes wearing an edge's clothes
    5. account-level simulation  -- the only number that decides anything; run on survivors only

EVERY SCREEN IS LOGGED to the trials ledger. Rule 5 of the bench: every run is a trial. A screening
run that produces a t-stat you would act on is a trial whatever the file is called.

Run:  python hunt.py [--limit N] [--offsets] [--quick]
"""
from __future__ import annotations

import argparse
import math
import os
import statistics
import sys
import time
from collections import defaultdict
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import (Bench, Capacity, CostModel, Data, H8, HOUR, LiquidationData,   # noqa: E402
                   MetricsData, PremiumData, funding_signal, tradeable_universe)

HOLD = 6                 # 48h, the live horizon -- held fixed so exposure differences come from the
STOP = 1600.0            # feature and the entry offset, not from a horizon change
LIVE_THR = 2.0
N_Q = 5
MIN_SLICE = 20
MIN_COVERAGE = 0.25      # a feature present for under a quarter of the universe cannot rank it
DUP_CORR = 0.5


def quarter(ms):
    d = datetime.fromtimestamp(ms / 1000, timezone.utc)
    return '%dQ%d' % (d.year, (d.month - 1) // 3 + 1)


def tstat(v):
    if len(v) < 3:
        return float('nan')
    sd = statistics.stdev(v)
    return statistics.mean(v) / (sd / math.sqrt(len(v))) if sd > 0 else float('nan')


def pearson(a, b):
    if len(a) < 3:
        return float('nan')
    ma, mb = statistics.mean(a), statistics.mean(b)
    num = sum((x - ma) * (y - mb) for x, y in zip(a, b))
    da = math.sqrt(sum((x - ma) ** 2 for x in a))
    db = math.sqrt(sum((y - mb) ** 2 for y in b))
    return num / (da * db) if da > 0 and db > 0 else float('nan')


# =================================================================================================
# SOURCES -- each returns a raw scalar for (symbol, time) or None. Strictly backward-looking: every
# input is closed and published before t. Not a formality; a premium bar stamped t covers [t, t+1h),
# so reading it at t is reading an hour into the future.
# =================================================================================================
class Sources:
    def __init__(self, data, prem, metrics, liq, churn=None):
        self.d, self.prem, self.m, self.liq = data, prem, metrics, liq
        self.churn = churn
        self._m_idx = {}

    def funding(self, sym, t):
        f = self.d.funding.get(sym, {}).get(t)
        return f[0] * 10000.0 if f else None

    def premium(self, sym, t):
        w = self.prem.window(sym, t, 8)
        return statistics.mean(w) * 10000.0 if len(w) == 8 else None

    def _metric(self, sym, t, field):
        s = self.m.series.get(sym)
        if not s:
            return None
        times, cols = s
        col = cols.get(field)
        if not col:
            return None
        key = (sym, field)
        if key not in self._m_idx:
            self._m_idx[key] = (times, col)
        import bisect
        i = bisect.bisect_right(times, t) - 1      # last observation STRICTLY at or before t
        if i < 0 or i >= len(col):
            return None
        v = col[i]
        return None if v != v else v               # NaN check without importing math into the loop

    def oi(self, sym, t):
        return self._metric(sym, t, 'oi_value')

    def toptrader(self, sym, t):
        return self._metric(sym, t, 'toptrader_ratio')

    def crowd(self, sym, t):
        return self._metric(sym, t, 'crowd_ratio')

    def taker(self, sym, t):
        return self._metric(sym, t, 'taker_buy_sell')

    def price(self, sym, t):
        return self.d.price_at(sym, t)

    def liq_imb(self, sym, t):
        return self.liq.imbalance(sym, t, 3)

    # ---- positioning movement that 8h sampling cannot see (2026-08-23) --------------------------
    # MetricsData downsamples binance_oi_cache to the 8h grid, which is exactly right for a LEVEL
    # query and throws away the path. Measured before adding these: the native interval is 300s (the
    # loader's docstring says 900), and within-bucket OI range is 1.99x the 8h-to-8h step. Two thirds
    # of OI movement is invisible to every one of the ~3,681 positioning hypotheses already screened.
    # See oi_churn.py for what is computed and why both features are dimensionless.
    def oi_churn(self, sym, t):
        return self.churn.value(sym, 'oi_churn', t) if self.churn else None

    def oi_revert(self, sym, t):
        return self.churn.value(sym, 'oi_revert', t) if self.churn else None


# =================================================================================================
# TRANSFORMS -- how a raw source becomes a rankable feature. The distinction that matters is between
# CROSS-SECTIONAL and TIME-SERIES. A level is compared against other symbols at the same instant, so
# it inherits whatever is moving the whole market. A z-score against a symbol's own trailing history
# does not. Two features can look nearly identical in raw form and carry completely different
# exposure for exactly this reason -- which is what the 2026-08-07 screens found the hard way.
# =================================================================================================
def make_feature(src_fn, transform, window):
    def level(sym, t):
        return src_fn(sym, t)

    def change(sym, t):
        a, b = src_fn(sym, t), src_fn(sym, t - window * H8)
        return None if a is None or b is None else a - b

    def pct_change(sym, t):
        a, b = src_fn(sym, t), src_fn(sym, t - window * H8)
        if a is None or b is None or b == 0:
            return None
        return (a - b) / abs(b) * 100.0

    def zscore(sym, t):
        """TIME-SERIES: the symbol against its own recent past, not against its peers."""
        hist = []
        for i in range(1, window + 1):
            v = src_fn(sym, t - i * H8)
            if v is not None:
                hist.append(v)
        cur = src_fn(sym, t)
        if cur is None or len(hist) < max(3, window // 2):
            return None
        mu = statistics.mean(hist)
        sd = statistics.stdev(hist) if len(hist) > 1 else 0.0
        return (cur - mu) / sd if sd > 0 else None

    return {'level': level, 'change': change, 'pct_change': pct_change, 'zscore': zscore}[transform]


def build_feature_space(S, quick=False):
    """{name: fn}. Deliberately generated, not hand-written -- 26 hand-written functions is what a
    day produces, and hand-written features are also biased toward what the author already believes.
    """
    sources = [
        ('funding', S.funding), ('premium', S.premium), ('oi', S.oi),
        ('toptrader', S.toptrader), ('crowd', S.crowd), ('taker', S.taker), ('price', S.price),
    ]
    if not quick:
        sources.append(('liq_imb', S.liq_imb))
    if getattr(S, 'churn', None) is not None:
        sources.append(('oi_churn', S.oi_churn))
        sources.append(('oi_revert', S.oi_revert))
    feats = {}
    for sname, sfn in sources:
        for tname in ('level', 'change', 'pct_change', 'zscore'):
            windows = [0] if tname == 'level' else ([3, 9] if quick else [1, 3, 9, 21])
            for w in windows:
                if tname == 'level' and sname == 'price':
                    continue          # a raw price level ranks market cap, not anything tradeable
                name = sname if tname == 'level' else '%s_%s_%d' % (sname, tname, w)
                feats[name] = make_feature(sfn, tname, max(1, w))
    return feats


# =================================================================================================
def spread_series(data, bench, universe, feature, offset_h=0):
    """Quintile long/short spread per rebalance, at an optional entry OFFSET into the interval.

    offset_h is the structural axis. Everything this project has tested enters at the 8h funding
    print. That is when every funding-based system on the exchange acts, so it is the most crowded
    and most adversely-selected moment available. The signal is still read at the print (it is what
    is published then); only the ENTRY moves.
    """
    out = {}
    covered = 0
    slices = 0
    for t in data.times:
        if t + offset_h * HOUR + HOLD * H8 > data.times[-1]:
            break
        rows = []
        seen = 0
        for sym in universe:
            v = feature(sym, t)
            if v is None:
                continue
            seen += 1
            r = (bench._trade_hours(sym, t + offset_h * HOUR, 1, HOLD * 8, STOP) if offset_h
                 else bench._trade(sym, t, 1, HOLD, STOP, True))
            if r is None:
                continue
            rows.append((v, r[0]))
        covered += seen
        if len(rows) < MIN_SLICE:
            continue
        slices += 1
        rows.sort(key=lambda x: x[0])
        k = max(1, len(rows) // N_Q)
        out[t] = 0.5 * (statistics.mean([r for _, r in rows[-k:]])
                        - statistics.mean([r for _, r in rows[:k]]))
    return out, (covered / max(1, len(data.times) * len(universe))), slices


def decompose(series):
    v = list(series.values())
    if len(v) < 50:
        return None
    m = statistics.mean(v)
    byq = defaultdict(list)
    for t, x in series.items():
        byq[quarter(t)].append(x)
    qm = {q: statistics.mean(xs) for q, xs in byq.items() if len(xs) > 10}
    if not qm:
        return None
    tot = sum(abs(x) for x in qm.values()) or 1.0
    return {'n': len(v), 'mean': m, 't': tstat(v), 'quarters': len(qm),
            'agree': sum(1 for x in qm.values() if (x > 0) == (m > 0)),
            'top_share': max(abs(x) for x in qm.values()) / tot * 100}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--limit', type=int, default=0, help='screen only the first N features')
    ap.add_argument('--offsets', action='store_true', help='also sweep entry offsets 2h/4h/6h')
    ap.add_argument('--quick', action='store_true', help='smaller feature space')
    # SCREEN A SUBSET WITHOUT PAYING FOR THE WHOLE SPACE. Every screen is a trial and every trial
    # raises the Sidak bar for every other candidate, so re-running 103 already-logged features to
    # reach two new ones is not free -- it is a measurable tax on the next real result. --limit takes
    # the first N by sorted name, which cannot express "the new source only".
    ap.add_argument('--only', default='',
                    help='screen only features whose name contains any of these (comma-separated)')
    # THE HUNT SEARCHED 11% OF THE TRADEABLE UNIVERSE (fixed 2026-08-15).
    #
    # This harness hardcoded tradeable_universe(..., 'DEEP') -- 80 symbols. Live sets
    # symbolLiquidityCap.MinAdvUsd = 0 and routes off 742. So every "no second edge found" verdict
    # this file has produced was a search over one symbol in nine, and the ones it could not see are
    # the thin, young, violently-funded names where a funding-based signal has the most to work with.
    #
    # Same defect as portfolio_sim's tier default, found the same week, for the same reason: DEEP was
    # once a capacity argument and quietly became the universe. It is now a flag, and the default is
    # what the account actually trades.
    ap.add_argument('--tier', default='',
                    help="capacity tier to search; empty = the full tradeable universe live routes on "
                         "(default). Pass DEEP to reproduce pre-2026-08-15 hunts.")
    args = ap.parse_args()

    t_load = time.time()
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    prem = PremiumData()
    metrics = MetricsData()
    liq = LiquidationData()
    from oi_churn import OiChurn
    churn = OiChurn()
    CostModel.load_calibration(stop_bps=STOP, verbose=True)
    universe = tradeable_universe(data, cap, args.tier or None)
    S = Sources(data, prem, metrics, liq, churn)
    load_s = time.time() - t_load

    n_trials, bar = Bench.current_bar()
    floor = CostModel.round_trip('hold') * 1.5
    print('loaded in %.1fs   universe %d   metrics symbols %d' % (load_s, len(universe), len(metrics.series)))
    print('cost floor %.1f bps   deflated bar |t| >= %.3f  (%d trials logged)\n' % (floor, bar, n_trials))

    feats = build_feature_space(S, quick=args.quick)
    names = sorted(feats)
    if args.only:
        wanted = [w.strip() for w in args.only.split(',') if w.strip()]
        names = [n for n in names if any(w in n for w in wanted)]
    if args.limit:
        names = names[:args.limit]
    print('feature space: %d\n' % len(names))

    # Reference: the live edge's own basket. Anything correlating with this is not a second edge.
    print('building live-edge reference...')
    live = funding_signal(LIVE_THR, invert=True)
    ref = {}
    for t in data.times:
        if t + HOLD * H8 > data.times[-1]:
            break
        L, Sh = [], []
        for sym in universe:
            s = live(data, sym, t)
            if s == 0:
                continue
            r = bench._trade(sym, t, s, HOLD, STOP, True)
            if r is None:
                continue
            (L if s > 0 else Sh).append(r[0])
        if L and Sh:
            ref[t] = 0.5 * statistics.mean(L) + 0.5 * statistics.mean(Sh)
    rs = decompose(ref)
    print('  live edge  n=%d  mean %+.1f  t %+.2f\n' % (rs['n'], rs['mean'], rs['t']))

    offsets = [0, 2, 4, 6] if args.offsets else [0]
    results, rejected = [], defaultdict(int)
    t0 = time.time()
    done = 0
    total = len(names) * len(offsets)

    for off in offsets:
        for nm in names:
            done += 1
            label = nm if off == 0 else '%s @+%dh' % (nm, off)
            ser, cov, slices = spread_series(data, bench, universe, feats[nm], off)
            if cov < MIN_COVERAGE:
                rejected['coverage'] += 1
                continue
            st = decompose(ser)
            if not st:
                rejected['too few rebalances'] += 1
                continue
            if abs(st['mean']) < floor:
                rejected['below cost floor'] += 1
                continue
            shared = sorted(set(ser) & set(ref))
            c = pearson([ser[t] for t in shared], [ref[t] for t in shared]) if len(shared) > 20 else float('nan')
            st.update({'name': label, 'corr': c, 'coverage': cov})
            results.append(st)
            if done % 25 == 0:
                print('  ... %d/%d screened, %.0fs elapsed, %d survive the cost floor'
                      % (done, total, time.time() - t0, len(results)))

    elapsed = time.time() - t0
    print('\nscreened %d hypotheses in %.0fs (%.2fs each) -- load was %.0fs, paid once\n'
          % (total, elapsed, elapsed / max(1, total), load_s))
    print('rejected cheaply: %s' % dict(rejected))

    results.sort(key=lambda r: -abs(r['t']))
    print('\n%-34s %7s %10s %8s %9s %8s %8s' %
          ('feature', 'n', 'spread', 't', 'quarters', 'top q%', 'corr'))
    for r in results[:30]:
        print('%-34s %7d %+10.1f %8.2f %6d/%-3d %7.0f%% %+8.2f'
              % (r['name'][:34], r['n'], r['mean'], r['t'], r['agree'], r['quarters'],
                 r['top_share'], r['corr']))

    survivors = [r for r in results
                 if r['t'] >= bar and r['mean'] > 0 and abs(r['corr']) < DUP_CORR
                 and r['top_share'] < 40 and r['agree'] >= r['quarters'] - 2]
    print('\n' + '=' * 96)
    print('SURVIVORS of every cheap check (cost floor, deflated bar, duplicate exposure, quarters)')
    print('=' * 96)
    if not survivors:
        print('  none. %d hypotheses, zero survivors -- and that is a result, cheaply obtained.'
              % total)
        near = [r for r in results if r['t'] >= bar and r['mean'] > 0]
        if near:
            print('\n  closest misses (cleared the bar, died on something a t-stat cannot see):')
            for r in near[:8]:
                why = []
                if abs(r['corr']) >= DUP_CORR:
                    why.append('corr %+.2f with live edge -- duplicate exposure' % r['corr'])
                if r['top_share'] >= 40:
                    why.append('%.0f%% from one quarter' % r['top_share'])
                if r['agree'] < r['quarters'] - 2:
                    why.append('only %d/%d quarters agree' % (r['agree'], r['quarters']))
                print('    %-32s t %+.2f  %s' % (r['name'][:32], r['t'], '; '.join(why)))
    else:
        for r in survivors:
            print('  CANDIDATE %-30s spread %+.1f  t %+.2f  corr %+.2f  quarters %d/%d  top %.0f%%'
                  % (r['name'][:30], r['mean'], r['t'], r['corr'], r['agree'], r['quarters'],
                     r['top_share']))
        print('\n  These have earned an ACCOUNT-LEVEL run and then a formal one. Not a deploy.')

    # Rule 5: every run is a trial. Log the ones that produced a judgeable number.
    for r in results:
        verdict = 'CANDIDATE' if r in survivors else 'REJECT'
        note = ('corr %+.2f, %d/%d quarters, top %.0f%%'
                % (r['corr'], r['agree'], r['quarters'], r['top_share']))
        Bench.log_screen('hunt ' + r['name'], r['n'], r['mean'], r['t'], verdict, note,
                         source='hunt.py')
    n2, bar2 = Bench.current_bar()
    print('\nlogged %d screens -> %d trials, bar now %.3f (was %.3f)'
          % (len(results), n2, bar2, bar))


if __name__ == '__main__':
    main()
