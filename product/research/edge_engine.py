"""The ideal bench, consolidated. One engine, not five scripts (hunt.py, interaction_hunt.py,
fast_hunt.py, and whatever ad-hoc account-level check gets written per candidate).

RULE (see repository guidelines "The One Bench File Law"): research code for edge-hunting lives HERE and only
here. Extend this file. Do not start a new script for the next idea -- hunt.py -> interaction_hunt.py
-> fast_hunt.py -> this file, four overlapping scripts in one evening, is exactly the mistake this
rule exists to stop happening again. The same discipline applies repo-wide, not just to research:
before creating a new file, check whether an existing one should be extended instead.

WHAT THIS FIXES, from tonight's own mistakes, in order:
  1. hunt.py recomputed the same trade outcome (sym, t) hundreds of times because the loop is
     organized around features, not around the (sym, t) grid the trade result actually depends on.
     -> return_matrix(): built ONCE per entry offset, 3.1s instead of ~2924s, PROVEN tonight.
  2. fast_hunt.py fixed (1) but left raw SOURCE values (funding/OI/premium/...) uncached, so the
     feature layer was still slow. -> source_cache(): every raw source value read once, reused by
     every transform/window/composite built on top of it.
  3. A candidate that clears the cheap battery still needs portfolio_sim before it means anything --
     and signal_override needs a MATCHING strength_override or slot allocation silently reverts to
     the incumbent's ranking (found 2026-08-07, nearly repeated tonight in the ad-hoc verify script).
     -> account_check() builds both from the same quintile construction, always paired, no exceptions.
  4. Every prior engine logs its own trials by hand at the end. -> log_all() is one call.

NOT built tonight, by design (see product/docs/architecture/ideal-bench-plan.md): a standing
scheduled search (property 7). This is the engine that a scheduler would call; wiring the scheduler
itself is a separate, deliberately deferred step.
"""
from __future__ import annotations

import bisect
import itertools
import io
import json
import os
import pickle
import statistics
import time
from typing import Callable, Optional

from bench import (AGG_TRADE_DIR, APEX, BOOK_DEPTH_DIR, Bench, Capacity, CostModel, Data,
                    FUNDING_DIR, H8, HOUR, HourlyFeatureData, KLINE_DIR, LiquidationData,
                    MARK_DIR, MetricsData, PremiumData, TRIALS_LEDGER, funding_signal,
                    tradeable_universe)
from portfolio_sim import simulate as portfolio_simulate

HOLD = 6
STOP = 1600.0
LIVE_THR = 2.0
N_Q = 5
MIN_SLICE = 20
MIN_COVERAGE = 0.25
# A feature covering fewer quarters than this is not screened at all -- see the gate in screen().
# The two decomposition checks that do the real work (top_share, agree) are both computed over
# quarters and are structurally unable to fail on a short window.
MIN_QUARTERS = 6
# EVERY ACCOUNT-LEVEL RUN IN THIS FILE IS WINDOWED, AND IT HAD TO BECOME SO ON 2026-08-27.
#
# The caches were backfilled from 2023-10 to 2020Q1 that day. `portfolio_sim.simulate` defaults to
# $290 and ALL of history, and on the extended history the live configuration compounds $290 down to
# $80.98 by 2021Q4 -- below the point where 5.31% of equity clears the $5 exchange floor -- after
# which 83,208 entries are blocked and every quarter from 2022Q1 to 2026Q3 prints exactly +0.0%.
#
# That would not have thrown. `baseline_account()` and `account_check()` would have returned a tidy
# CAGR, Sharpe and correlation computed over a flat line, and the nightly scan would have ranked
# every survivor against a bankrupt baseline -- silently, nightly, for as long as nobody re-read it.
#
# Pinned to the same 2023Q4 as `verify_candidate.py`, so a scan promotion and a gate verdict describe
# the same history. The earlier five years belong in an era comparison with fresh capital per era
# (`history_extension_report.py`), never in one compounding path.
ACCOUNT_SINCE_Q = '2023Q4'
DUP_CORR = 0.5
OFFSETS = (0, 2, 4, 6)
MATRIX_CACHE = os.path.join(APEX, 'storage', 'research', 'return_matrix_cache.pkl')


def _tstat(v):
    if len(v) < 3:
        return float('nan')
    sd = statistics.stdev(v)
    return statistics.mean(v) / (sd / len(v) ** 0.5) if sd > 0 else float('nan')


def _pearson(a, b):
    if len(a) < 3:
        return float('nan')
    ma, mb = statistics.mean(a), statistics.mean(b)
    num = sum((x - ma) * (y - mb) for x, y in zip(a, b))
    da = sum((x - ma) ** 2 for x in a) ** 0.5
    db = sum((y - mb) ** 2 for y in b) ** 0.5
    return num / (da * db) if da > 0 and db > 0 else float('nan')


def _quarter(ms):
    import datetime
    d = datetime.datetime.fromtimestamp(ms / 1000, datetime.timezone.utc)
    return '%dQ%d' % (d.year, (d.month - 1) // 3 + 1)


def _decompose(series: dict):
    v = list(series.values())
    if len(v) < 50:
        return None
    from collections import defaultdict
    byq = defaultdict(list)
    for t, x in series.items():
        byq[_quarter(t)].append(x)
    qm = {q: statistics.mean(xs) for q, xs in byq.items() if len(xs) > 10}
    if not qm:
        return None
    m = statistics.mean(v)
    tot = sum(abs(x) for x in qm.values()) or 1.0
    return {'n': len(v), 'mean': m, 't': _tstat(v), 'quarters': len(qm),
            'agree': sum(1 for x in qm.values() if (x > 0) == (m > 0)),
            'top_share': max(abs(x) for x in qm.values()) / tot * 100}


class EdgeEngine:
    """Load once, screen anything, judge on the account, log everything. This is the object a
    scheduled job would hold across runs (property 7's future entry point)."""

    # THE SCHEDULED SCAN WAS SEARCHING 80 SYMBOLS OF 742 (fixed 2026-08-15).
    #
    # `tier` was hardcoded to 'DEEP' here, so APEX-EdgeScan -- which runs every day and logs every
    # screen as a trial -- has been hunting across 11% of the tradeable universe. Live sets
    # symbolLiquidityCap.MinAdvUsd = 0 and routes off all of it.
    #
    # The cost is not just a missed edge. Measured 2026-08-15: 3,105 of 4,039 logged trials came from
    # this job. Sidak on 4,039 gives a bar of 4.365; without them it would be 4.034. So a daily task
    # has raised the significance threshold by 0.33 for every real candidate, buying information about
    # a universe the account does not trade. Today's slots=24 candidate missed the bar by 0.06.
    #
    # Trials are not struck retroactively -- the looks happened and the budget was honestly spent. But
    # the default is now what the account trades, and the universe is recorded on every trial so this
    # cannot happen again unnoticed.
    def __init__(self, quiet: bool = False, tier: str | None = None):
        t0 = time.time()
        self.data = Data()
        self.bench = Bench(self.data)
        self.cap = Capacity(self.data)
        self.prem = PremiumData()
        self.metrics = MetricsData()
        self.liq = LiquidationData()
        # Microstructure, new 2026-08-13. Empty directories are legitimate and simply yield sources
        # that return None everywhere, which make_feature already treats as "no evidence".
        self.depth = HourlyFeatureData(BOOK_DEPTH_DIR)
        self.flow = HourlyFeatureData(AGG_TRADE_DIR)
        CostModel.load_calibration(stop_bps=STOP, verbose=False)
        self.tier = tier
        self.universe = tradeable_universe(self.data, self.cap, tier)
        self._R = {}            # offset -> {sym: {t: net_bps}}
        self._src_cache = {}    # (source_name, sym) -> {t: value}   -- fixes fast_hunt.py's gap
        self._feat_cache = {}   # (source_name, transform, window, sym) -> {t: value} -- shares a
                                 # transform (e.g. funding.zscore(9)) across every composite that uses it
        self._ref = None
        self._results = []      # every screen() result this session, for log_all()
        self._refusals = []     # (name, reason) for every screen that produced nothing -- see _refuse
        self._scan_times = None  # the windowed rebalance grid every screen runs on -- see scan_times
        if not quiet:
            print('EdgeEngine loaded in %.1fs   universe %d symbols' % (time.time() - t0, len(self.universe)))

    # ---- SOURCES, cached per (source, sym) so every transform/window built on the same source
    # reads each raw value once no matter how many features are derived from it. -------------------
    def _raw(self, source_name: str, source_fn, sym: str, t: int):
        key = (source_name, sym)
        d = self._src_cache.get(key)
        if d is None:
            d = {}
            self._src_cache[key] = d
        if t in d:
            return d[t]
        v = source_fn(sym, t)
        d[t] = v
        return v

    def _funding_raw(self, sym, t):
        f = self.data.funding.get(sym, {}).get(t)
        return f[0] * 10000.0 if f is not None else None

    # THE SOURCE NAMES, AVAILABLE WITHOUT LOADING ANYTHING (2026-08-29).
    #
    # `sources()` builds closures over loaded caches, so asking "which sources are wired" used to
    # require constructing the whole engine -- 13 minutes on the 27-quarter history. The skip guard
    # below needs exactly that list and nothing else, so it lives here and `sources()` asserts
    # against it. A source added to one and not the other fails loudly on the next run rather than
    # silently shrinking the search space, which is the failure mode that hid a DEEP-only scan for
    # weeks.
    SOURCE_NAMES = ('funding', 'premium', 'oi', 'toptrader', 'crowd', 'taker', 'price', 'liq_imb',
                    'depth_imb', 'depth_imb5', 'depth_liq', 'ofi', 'flow_large', 'flow_count')

    def sources(self):
        built = self._sources()
        if tuple(sorted(built)) != tuple(sorted(self.SOURCE_NAMES)):
            raise RuntimeError(
                'SOURCE_NAMES is out of step with sources(): only in the constant %s; only in the '
                'dict %s. The skip guard enumerates the search space from the constant, so a drift '
                'here silently changes what the scan believes it has already tested.'
                % (sorted(set(self.SOURCE_NAMES) - set(built)),
                   sorted(set(built) - set(self.SOURCE_NAMES))))
        return built

    def _sources(self):
        return {
            'funding': lambda sym, t: self._raw('funding', self._funding_raw, sym, t),
            'premium': lambda sym, t: self._raw('premium', self._premium_raw, sym, t),
            'oi': lambda sym, t: self._raw('oi', lambda s, t2: self._metric(s, t2, 'oi_value'), sym, t),
            'toptrader': lambda sym, t: self._raw('toptrader', lambda s, t2: self._metric(s, t2, 'toptrader_ratio'), sym, t),
            'crowd': lambda sym, t: self._raw('crowd', lambda s, t2: self._metric(s, t2, 'crowd_ratio'), sym, t),
            'taker': lambda sym, t: self._raw('taker', lambda s, t2: self._metric(s, t2, 'taker_buy_sell'), sym, t),
            'price': lambda sym, t: self._raw('price', self.data.price_at, sym, t),
            'liq_imb': lambda sym, t: self._raw('liq_imb', lambda s, t2: self.liq.imbalance(s, t2, 3), sym, t),
            # ---- microstructure (2026-08-13) ----------------------------------------------------
            # Resting liquidity and order flow. Unlike every source above, these are not hourly
            # summaries of price/funding/positioning -- see HourlyFeatureData for why that matters
            # when the significance bar has already been raised by 1396 trials on the old data.
            'depth_imb': lambda sym, t: self._raw('depth_imb', lambda s, t2: self.depth.value(s, 'depth_imb_1pct', t2), sym, t),
            'depth_imb5': lambda sym, t: self._raw('depth_imb5', lambda s, t2: self.depth.value(s, 'depth_imb_5pct', t2), sym, t),
            'depth_liq': lambda sym, t: self._raw('depth_liq', lambda s, t2: self.depth.value(s, 'total_notional_5pct', t2), sym, t),
            'ofi': lambda sym, t: self._raw('ofi', lambda s, t2: self.flow.value(s, 'ofi', t2), sym, t),
            'flow_large': lambda sym, t: self._raw('flow_large', lambda s, t2: self.flow.value(s, 'large_share', t2), sym, t),
            'flow_count': lambda sym, t: self._raw('flow_count', lambda s, t2: self.flow.value(s, 'trade_count', t2), sym, t),
        }

    def _premium_raw(self, sym, t):
        w = self.prem.window(sym, t, 8)
        return statistics.mean(w) * 10000.0 if len(w) == 8 else None

    _metric_idx = {}

    def _metric(self, sym, t, field):
        s = self.metrics.series.get(sym)
        if not s:
            return None
        times, cols = s
        col = cols.get(field)
        if not col:
            return None
        key = (sym, field)
        idx = self._metric_idx.setdefault(key, (times, col))
        i = bisect.bisect_right(idx[0], t) - 1
        if i < 0 or i >= len(idx[1]):
            return None
        v = idx[1][i]
        return None if v != v else v

    # ---- TRANSFORMS -------------------------------------------------------------------------------
    def make_feature(self, src_fn, transform: str, window: int, source_name: Optional[str] = None):
        """source_name is optional and purely a cache key: pass it when the same (source, transform,
        window) triple will be evaluated by more than one caller in a single run (composites are
        exactly this -- 'funding.zscore(9)' is shared by every combo that includes 'funding') so the
        transform is computed once per (sym, t) instead of once per combo. Found the hard way
        2026-08-12: composite screening without this ran 60+ min at ~100% CPU with zero output before
        being killed -- the source-level cache (_raw) covered raw values, nothing covered the transform
        layer built on top, so a zscore(9) shared by ~28 of 154 combos was recomputed from scratch by
        every one of them."""
        def change(sym, t):
            a, b = src_fn(sym, t), src_fn(sym, t - window * H8)
            return None if a is None or b is None else a - b

        def pct_change(sym, t):
            a, b = src_fn(sym, t), src_fn(sym, t - window * H8)
            if a is None or b is None or b == 0:
                return None
            return (a - b) / abs(b) * 100.0

        def zscore(sym, t):
            hist = [v for i in range(1, window + 1) if (v := src_fn(sym, t - i * H8)) is not None]
            cur = src_fn(sym, t)
            if cur is None or len(hist) < max(3, window // 2):
                return None
            mu = statistics.mean(hist)
            sd = statistics.stdev(hist) if len(hist) > 1 else 0.0
            return (cur - mu) / sd if sd > 0 else None

        raw_fn = {'level': (lambda sym, t: src_fn(sym, t)), 'change': change,
                  'pct_change': pct_change, 'zscore': zscore}[transform]
        if source_name is None:
            return raw_fn
        cache_key_prefix = (source_name, transform, window)
        return lambda sym, t: self._feature_cached(cache_key_prefix, raw_fn, sym, t)

    def _feature_cached(self, key_prefix, raw_fn, sym, t):
        key = key_prefix + (sym,)
        d = self._feat_cache.get(key)
        if d is None:
            d = {}
            self._feat_cache[key] = d
        if t in d:
            return d[t]
        v = raw_fn(sym, t)
        d[t] = v
        return v

    # ---- RETURN MATRIX, the 940x-on-tonight's-numbers win, now also disk-cached across runs --------
    def _matrix_cache_key(self):
        """Same discipline as bench.py's MetricsData: file count + newest mtime of the data this
        matrix depends on, plus every config number that changes the computed values. An unreadable
        or stale cache is simply not used, never guessed at -- see MetricsData's own comment on why
        (a truncated cache that half-loads is worse than no cache).

        THREE INPUTS WERE MISSING FROM IT (2026-08-27), and they are the same three that made
        `Bench._trade`'s memo key wrong on 2026-08-23:

        * **The cost model.** Every cell here is `net - CostModel.round_trip(...)`. When stop slippage
          went 35.0 -> 109.6 bps, this cache would have kept serving the old matrix, and the symptom
          is the one already recorded: a change that must move numbers moves none.
        * **mark_price_cache and kline_cache.** They decide `stop_coverage`, which since today decides
          whether a trade is priced at all. A kline refresh with no funding write left the key
          identical and the matrix stale.
        * **The semantics tag.** `_trade_hours` used to book an uncoverable window as a hold-expiry
          survivor and now refuses it. Every cell computed under the old rule is a different quantity,
          and no mtime anywhere records that the CODE changed. Bump the tag whenever the arithmetic
          behind a cell moves.
        """
        try:
            names = [f for f in os.listdir(FUNDING_DIR) if f.endswith('.csv')]
            newest = max((os.path.getmtime(os.path.join(FUNDING_DIR, f)) for f in names), default=0.0)
        except OSError:
            return None

        def fingerprint(d):
            try:
                fs = os.listdir(d)
                return (len(fs), round(max((os.path.getmtime(os.path.join(d, f)) for f in fs),
                                           default=0.0), 3))
            except OSError:
                return (0, 0.0)

        cost = (CostModel.STOP_SLIPPAGE_BPS, CostModel.MAKER_FEE_BPS, CostModel.TAKER_FEE_BPS,
                CostModel.ENTRY_ADVERSE_SELECTION_BPS)
        return (self.MATRIX_SEMANTICS, len(names), round(newest, 3), HOLD, STOP,
                fingerprint(MARK_DIR), fingerprint(KLINE_DIR), cost, tuple(sorted(self.universe)))

    # Bumped whenever the arithmetic behind a matrix cell changes. 2 = _trade_hours refuses windows
    # no price series spans, instead of booking them as hold-expiry survivors (2026-08-27).
    MATRIX_SEMANTICS = 2

    def _load_matrix_cache(self):
        key = self._matrix_cache_key()
        if key is None or not os.path.exists(MATRIX_CACHE):
            return None
        try:
            with open(MATRIX_CACHE, 'rb') as f:
                blob = pickle.load(f)
        except Exception:
            return None
        if blob.get('key') != key:
            return None
        return blob.get('R', {})

    def _save_matrix_cache(self):
        key = self._matrix_cache_key()
        if key is None:
            return
        try:
            os.makedirs(os.path.dirname(MATRIX_CACHE), exist_ok=True)
            tmp = MATRIX_CACHE + '.tmp'
            with open(tmp, 'wb') as f:
                pickle.dump({'key': key, 'R': self._R}, f, protocol=pickle.HIGHEST_PROTOCOL)
            os.replace(tmp, MATRIX_CACHE)   # atomic -- a crash mid-write never leaves a half-file
        except Exception:
            pass   # a failed cache save must never break the run that computed the real data

    def return_matrix(self, offset: int):
        if offset in self._R:
            return self._R[offset]
        if not self._R:   # first request this process -- try the disk cache for ALL offsets at once
            cached = self._load_matrix_cache()
            if cached:
                self._R.update(cached)
                if offset in self._R:
                    print('  return matrix @+%dh: loaded from disk cache (%d symbols)'
                          % (offset, len(self._R[offset])))
                    return self._R[offset]
        t0 = time.time()
        Roff = {}
        n = 0
        for sym in self.universe:
            Rsym = {}
            for t in self.data.times:
                if t + offset * HOUR + HOLD * H8 > self.data.times[-1]:
                    break
                r = (self.bench._trade_hours(sym, t + offset * HOUR, 1, HOLD * 8, STOP) if offset
                     else self.bench._trade(sym, t, 1, HOLD, STOP, True))
                if r is not None:
                    Rsym[t] = r[0]
                    n += 1
            Roff[sym] = Rsym
        self._R[offset] = Roff
        print('  return matrix @+%dh: %d symbol-times, %.1fs' % (offset, n, time.time() - t0))
        self._save_matrix_cache()
        return Roff

    def live_reference(self):
        if self._ref is not None:
            return self._ref
        live = funding_signal(LIVE_THR, invert=True)
        ref = {}
        for t in self.data.times:
            if t + HOLD * H8 > self.data.times[-1]:
                break
            L, Sh = [], []
            for sym in self.universe:
                s = live(self.data, sym, t)
                if s == 0:
                    continue
                r = self.bench._trade(sym, t, s, HOLD, STOP, True)
                if r is None:
                    continue
                (L if s > 0 else Sh).append(r[0])
            if L and Sh:
                ref[t] = 0.5 * (sum(L) / len(L)) + 0.5 * (sum(Sh) / len(Sh))
        self._ref = ref
        return ref

    # ---- SCREEN, via the matrix only -- no bench call in this path ever ---------------------------
    def _refuse(self, name, reason):
        """Record WHY a screen produced nothing, and return the same None it always did.

        `screen()` had five separate `return None` paths and one sentinel for all of them, so
        "uneconomic", "not enough history" and "the gate I added an hour ago is too tight" were
        indistinguishable to every caller -- exactly the ambiguity that let `stop_hit_ms` mean both
        "no breach" and "no data" until it was found in the live gate this morning. It cost a wrong
        diagnosis the same day: `test_scan_gates.py` reported the new MIN_QUARTERS gate had started
        eating real hypotheses, and nothing in the output could say whether that was true.

        Refusals are NOT trials -- a hypothesis that could not be scored was never looked at, and
        logging it would raise the Sidak bar for the ones that were.
        """
        self._refusals.append((name, reason))
        return None

    def screen(self, name: str, score_fn, offset: int = 0, min_cov: float = MIN_COVERAGE):
        R = self.return_matrix(offset)
        ref = self.live_reference()
        n_trials, bar = Bench.current_bar()
        floor = CostModel.round_trip('hold') * 1.5

        out, covered = {}, 0
        for t in self.scan_times():
            rows = []
            seen = 0
            for sym in self.universe:
                v = score_fn(sym, t)
                if v is None:
                    continue
                seen += 1
                r = R.get(sym, {}).get(t)
                if r is None:
                    continue
                rows.append((v, r))
            covered += seen
            if len(rows) < MIN_SLICE:
                continue
            rows.sort(key=lambda x: x[0])
            k = max(1, len(rows) // N_Q)
            out[t] = 0.5 * (sum(r for _, r in rows[-k:]) / k - sum(r for _, r in rows[:k]) / k)
        cov = covered / max(1, len(self.scan_times()) * len(self.universe))
        if cov < min_cov:
            return self._refuse(name, 'coverage %.3f < min_cov %.3f' % (cov, min_cov))
        st = _decompose(out)
        if not st:
            return self._refuse(name, 'too few scored rebalances (%d, need 50 with >=%d names each)'
                                % (len(out), MIN_SLICE))
        if abs(st['mean']) < floor:
            return self._refuse(name, 'mean %+.1f bps inside the cost floor %.1f -- uneconomic, not '
                                      'untestable' % (st['mean'], floor))
        # QUARTER COUNT IS A PRECONDITION, NOT A COLUMN (2026-08-27). `top_share` and `agree` are the
        # two checks that have killed more candidates here than anything else, and both are computed
        # over `quarters`. On five quarters they cannot do their job: one quarter is 20% of the
        # result by construction, so a concentration test that rejects above 40% cannot fire, and
        # "agree >= quarters - 2" lets a third of the sample disagree. A short-history source then
        # buys its way past both checks by being short.
        #
        # Six is the number the standing rule already uses -- `short_history_source_fakes_a_composite`
        # says never quote a matched delta from under ~6 quarters. Below it the honest answer is not
        # a weaker verdict, it is "not testable on this history yet", and returning None says so
        # without spending a trial and raising the bar for everything that IS testable.
        if st['quarters'] < MIN_QUARTERS:
            return self._refuse(name, 'only %d scored quarters, below MIN_QUARTERS=%d'
                                % (st['quarters'], MIN_QUARTERS))
        shared = sorted(set(out) & set(ref))
        c = _pearson([out[t] for t in shared], [ref[t] for t in shared]) if len(shared) > 20 else float('nan')
        st.update({'name': name, 'corr': c, 'coverage': cov, 'offset': offset,
                   'survives': (st['t'] >= bar and st['mean'] > 0 and abs(c) < DUP_CORR
                                and st['top_share'] < 40 and st['agree'] >= st['quarters'] - 2)})
        self._results.append(st)
        return st

    # ---- COMPOSITES, first-class -- no hand-rolled score_fn needed per combination -----------------
    def composite(self, source_names, transform: str = 'zscore', window: int = 9,
                  min_present: Optional[int] = None):
        """Equal-weight sum of z-scores across the named sources. Equal weight, not fitted, is the
        deliberate choice (see repository guidelines/ideal-bench-plan.md): on ~11-12 independent quarters an
        optimized weighting overfits before it helps. Returns a score_fn ready for screen()/
        account_check() -- the composite sweep in tonight's fast_hunt.py needed a hand-written
        closure per combination; this makes it one call."""
        src = self.sources()
        feats = {n: self.make_feature(src[n], transform, window, source_name=n) for n in source_names}
        # A COMPOSITE MUST MEAN WHAT ITS NAME SAYS (2026-08-27). This defaulted to half the sources,
        # so `depth_liq+funding+ofi+price` fired on any TWO of them -- and `depth_*` begins 2026-04,
        # `ofi`/`flow_*` 2026-02, while `funding`/`price` run from 2023. Over ~90% of the history the
        # four-source composite was `funding+price` wearing a four-source label, and the composite
        # sweep called screen() with min_cov=0.10, which that alone satisfies.
        #
        # It is not a hypothetical. On the 2026-08-27 scan the entire top of the promoted list was
        # this shape: depth_liq+funding+ofi+price at CAGR 88.5% / Sharpe 1.62 / corr 0.008 against
        # the incumbent -- an apparently uncorrelated second edge, assembled out of a window where
        # two of its four inputs do not exist. `short_history_source_fakes_a_composite` recorded this
        # exact trap once; the nightly scan was reproducing it 89 times a night.
        #
        # Requiring every source present makes the short-history combinations fail the coverage gate
        # instead of passing it under a longer-history alias. That is the honest answer: a composite
        # of sources that overlap for five months cannot be judged over twelve quarters.
        need = min_present if min_present is not None else len(source_names)

        def score(sym, t):
            vals = [f(sym, t) for f in feats.values()]
            vals = [v for v in vals if v is not None]
            return sum(vals) if len(vals) >= need else None
        return score

    def screen_all_composites(self, source_names, sizes=None, offset: int = 0):
        """Every equal-weight subset of source_names, size 2..len(source_names), through screen().
        Returns the list of results (also already appended to self._results / log_all())."""
        sizes = sizes or range(2, len(source_names) + 1)
        out = []
        for r in sizes:
            for combo in itertools.combinations(source_names, r):
                label = '+'.join(combo) if offset == 0 else '%s @+%dh' % ('+'.join(combo), offset)
                sc = self.composite(combo)
                res = self.screen(label, sc, offset=offset, min_cov=0.10)
                if res:
                    out.append(res)
        return out

    # ---- PERP-SPOT BASIS: THE ONE STRUCTURE LEFT, MEASURED BEFORE IT IS BUILT --------------------
    BASIS_BAR_MS = 4 * 3600 * 1000        # spot klines are 4h; the basis grid is theirs
    BASIS_COST_BPS = 24.0                 # two legs, both round trips: 2x2 maker on the perp plus
                                          # 2x10 on spot, whose fees are ~5x the futures schedule.
                                          # Deliberately not optimistic -- legging risk is unmodelled.

    def basis_screen(self, z_window=30, z_thr=2.0, hold_h=48, min_names=8, log=True,
                     entry_lag_bars=1):
        """Does a WIDE perp-spot basis predict convergence? Measured without building a two-leg book.

        WHY THIS CAN BE ANSWERED WITHOUT THE BUILD. Stage 4 of the search plan is the spot leg, and it
        was costed at weeks because `portfolio_sim` models single-leg perp positions only. But a basis
        trade is market-neutral BY CONSTRUCTION: long one leg, short the other, and the price of the
        underlying cancels between them. What remains is the basis move, plus the funding carried on
        the perp leg, minus two round trips. All three are computable from series already on disk, so
        the question of whether there is a signal here does not require the simulator -- only the
        decision to trade it would.

        That ordering is the standing rule and it has now paid four times: it refused an 80-screen
        age-conditioned sweep that could not have passed, sized COIN-M from the S3 listing before a
        download, and closed two axes in hours. Building a two-leg simulator to discover there is
        nothing to trade would be the most expensive way this project has ever answered a question.

        THE CONSTRUCTION.
            basis(t)  = (perp_mark - spot_close) / spot_close, in bps
            z(t)      = basis against its own trailing mean/sd over `z_window` bars, per symbol, so
                        the threshold adapts instead of assuming one width fits BTC and a microcap
            entry     = |z| >= z_thr, positioned for convergence: short the rich leg, long the cheap
            exit      = after `hold_h`
            return    = -sign(z) * (basis(t+H) - basis(t))  +  carry  -  BASIS_COST_BPS

        The carry term is not a detail, it is half the trade. z > 0 means the perp is rich, so the
        position is SHORT PERP -- which COLLECTS funding whenever the rate is positive, the classic
        cash-and-carry. z < 0 is long perp and pays it. That is why the sign follows sign(z).

        WHAT IS STRICTLY BACKWARD-LOOKING. The z-score uses only bars STRICTLY BEFORE t, and the exit
        is read at t + hold_h. Nothing in the entry decision can see the outcome.

        THE TRAP THIS INHERITS. `SpotData` reads column 5 (CLOSE). It read column 4 (LOW) until
        2026-08-05, which compared a spot LOW against a perp CLOSE and injected a systematic
        +76..+154 bps into every basis figure -- the -11.1 bps result of 2026-08-04 is void for that
        reason. Any future reader changing that index should expect a basis that looks tradeable and
        is not.

        Reports per-rebalance statistics and the quarter decomposition. Decides nothing: a positive
        result here earns an account-level construction, never a position.
        """
        from bench import SpotData
        spot = SpotData(sorted(self.universe))
        syms = [s for s in self.universe if s in spot.close]
        if not syms:
            raise SystemExit('no symbol has both a perp series and 4h spot -- nothing to measure.')

        bar = self.BASIS_BAR_MS
        t_lo = min(self.data.times[0], min(min(v) for v in spot.close.values()))
        t_hi = self.data.times[-1]
        grid = list(range(int(t_lo // bar * bar), int(t_hi), bar))

        # BOTH LEGS ARE READ AS OF t, WHICH TOOK ONE WRONG ANSWER TO GET RIGHT (fixed 2026-08-31).
        #
        # Spot bars are KEYED BY OPEN TIME and HOLD THE CLOSE PRICE, so `spot.close[sym][t]` is the
        # price at t + 4h. The first version compared that against the perp at t and called the
        # difference a basis. It was not a basis, it was four hours of the asset's own return: the
        # distribution came out with p10/p90 at -210/+217 bps and tails to +28,823, where a real
        # perp-spot basis lives in single-digit bps -- the median was a sane -3, which is exactly how
        # a misalignment hides, since it is symmetric and only the SPREAD explodes.
        #
        # And the spread was the whole result. The z-score was computed on a series peeking four
        # hours ahead, so the screen returned mean +374 bps at t = +138 across 27/27 quarters. That
        # is not an edge, it is the same look-ahead that produced oi_churn's t = 28, and the standing
        # lesson from it is written as "label the bucket by its END".
        #
        # So each leg is taken from the bar that CLOSED at or before t: spot from the bar opening at
        # t - 4h, the perp from the bar opening at t - 1h. The perp value is still a bar MID rather
        # than a close (`Data` keeps highs and lows, not closes), which leaves an intra-hour mismatch
        # -- symmetric, unbiased, and it widens the basis slightly. It does not look forward.
        BAR = bar
        series = {}
        for sym in syms:
            row = {}
            for t in grid:
                sp = spot.price_at(sym, t - BAR)
                if not sp or sp <= 0:
                    continue
                pp = self.data.price_at(sym, t - HOUR)
                if not pp or pp <= 0:
                    continue
                row[t] = (pp - sp) / sp * 10000.0
            if len(row) >= z_window + 10:
                series[sym] = row
        print('basis: %d symbols carry both legs, %d 4h bars on the grid' % (len(series), len(grid)),
              flush=True)

        hold_bars = max(1, hold_h * 3600000 // bar)
        per_slice = {}
        for t in grid:
            rows = []
            for sym, row in series.items():
                hist = [row[t - k * bar] for k in range(z_window, 0, -1) if (t - k * bar) in row]
                if len(hist) < z_window or t not in row:
                    continue
                mu = statistics.mean(hist)
                sd = statistics.pstdev(hist)
                if sd <= 0:
                    continue
                z = (row[t] - mu) / sd
                if abs(z) < z_thr:
                    continue
                # ENTRY LAG, AND IT IS THE WHOLE TEST (added 2026-08-31).
                #
                # With entry_lag_bars=0 this screen returned mean +88.7 bps at t = +108 across 27/27
                # quarters -- and returned the SAME +88.7 at a 24h, 48h and 96h hold. A convergence
                # trade's profit must depend on how long it is held; one that does not is not
                # measuring convergence, it is measuring something already fixed at entry.
                #
                # What is fixed at entry is the measurement error. The perp leg is a bar MID over
                # [t-1h, t) and the spot leg is a close AT t, so `basis(t)` carries an hour of timing
                # noise between them. Selecting |z| >= thr selects large realisations of that noise,
                # and noise reverts instantly and completely by definition -- so the screen harvests
                # its own imprecision and reports it as an edge, uniformly, in every quarter. topQ of
                # 6% should have been the giveaway: real results here are never that evenly spread.
                #
                # Entering one bar AFTER the signal removes the ability to trade on a price that
                # exists only in the measurement. It is the standard defence for any mean-reversion
                # study on a noisily-observed spread, and the difference between lag 0 and lag 1 is
                # the size of the illusion.
                t_in = t + entry_lag_bars * bar
                if t_in not in row:
                    continue
                t_end = t_in + hold_bars * bar
                if t_end not in row:
                    continue
                side = -1.0 if z > 0 else 1.0          # -1 = short the perp, the rich leg
                move = -(row[t_end] - row[t_in]) * (1.0 if z > 0 else -1.0)
                # Funding carried on the perp leg over the hold, at the prints strictly inside it.
                carry, k = 0.0, ((t_in // H8) + 1) * H8
                prints = self.data.funding.get(sym, {})
                while k < t_end:
                    f = prints.get(k)
                    if f:
                        carry += f[0] * (1.0 if z > 0 else -1.0) * 10000.0
                    k += H8
                rows.append(move + carry - self.BASIS_COST_BPS)
            if len(rows) >= min_names:
                per_slice[t] = statistics.mean(rows)

        st = _decompose(per_slice)
        if not st:
            print('basis: too few scored rebalances (%d) to decompose.' % len(per_slice))
            return None
        st['name'] = 'basis_z%.1f_hold%dh_win%d_lag%d' % (z_thr, hold_h, z_window,
                                                          entry_lag_bars)
        print('\nBASIS CONVERGENCE  %s' % st['name'])
        print('  rebalances %d   mean %+.1f bps   t %+.2f   quarters %d   agree %d   topQ %.0f%%'
              % (st['n'], st['mean'], st['t'], st['quarters'], st['agree'], st['top_share']))
        print('  (per-rebalance t, inflated by overlapping holds; costs charged at %.0f bps a round '
              'trip)' % self.BASIS_COST_BPS)
        if log:
            # `_decompose` does not set `survives` -- that flag is added by `screen()`, which this
            # path does not go through. Judge on the components it DOES return rather than inventing
            # a key: a mean above the cost floor, quarters agreeing, and concentration under 40.
            survives = (st['mean'] > 0 and st['top_share'] < 40
                        and st['agree'] >= st['quarters'] - 2)
            Bench.log_screen(st['name'], st['n'], st['mean'], st['t'],
                             'CANDIDATE' if survives else 'REJECT',
                             'basis convergence, %d/%d quarters, top %.0f%%'
                             % (st['agree'], st['quarters'], st['top_share']),
                             source='basis_screen_2026_08_31',
                             tier=self.tier or 'FULL', universe_n=len(series))
        return st

    # ---- LISTING AS AN EVENT, NOT AS A FILTER -----------------------------------------------------
    DAY_MS = 86400000
    EVENT_HORIZONS_D = (1, 3, 7, 14, 30)
    EVENT_BUCKETS_D = ((0, 3), (3, 7), (7, 14), (14, 30), (30, 60), (60, 90),
                       (90, 180), (180, 365), (365, 10000))

    def listing_event_study(self, min_names=20, step_d=1):
        """What systematically happens to a perp in the days after it lists?

        WHY THIS FRAME AND NOT THE OTHER ONE. The listing-age result was found cross-sectionally --
        rank the universe, keep only names aged 30-90 days -- and in that frame it has no statistical
        power and never will: the 30-90d cohort holds a median of 4-8 names before 2024 and 20-36
        after, against a MIN_SLICE of 20, so the cohort only becomes rankable in 2024. That was
        measured, and it is why an age-conditioned SEARCH was refused rather than run.

        Aligning on the EVENT instead of on the calendar changes the sample, not the wording:

            cross-sectional   20-36 names per rebalance, usable from 2024
            event-aligned     630 listings with >=90d of history, usable from 2020

        That is a different statistic, not a restatement of the same one.

        THREE TRAPS, AND EACH IS HANDLED RATHER THAN NOTED.

        1. **Market beta.** Listings cluster in bull markets -- 220 in 2025 and 225 in 2026 against 19
           in 2022 -- so the raw average post-listing path measures WHEN coins get listed, not what
           happens after they list. Every return here is DE-MEANED against the cross-section at the
           SAME CALENDAR INSTANT, so the market move divides out by construction and what remains is
           relative. A slice with fewer than `min_names` live symbols cannot support a cross-sectional
           mean and is dropped rather than de-meaned against noise.

        2. **Survivorship.** Requiring 90 days of history in order to study 90 days selects the coins
           that survived, and the ones that did not are the disasters. So nothing is filtered on total
           history: a symbol contributes observations for exactly as long as it has data. Where a
           forward window runs past the end of a symbol's series the return is UNMEASURABLE, not
           zero, and the missing rate is reported per bucket -- if it climbs with age, the late
           buckets are quietly selecting survivors and the table says so instead of hiding it.

        3. **It might just be the edge already trading.** The incumbent is a funding-extreme signal
           and new listings run extreme funding, so a post-listing effect could be the same exposure
           wearing a different label. That is what `account_check`'s correlation against the live
           baseline is for, and nothing here means anything until it has been through it.

        Returns {(bucket, horizon): stats}. Reports; changes nothing.
        """
        d = self.data
        first_print = {}
        for sym in d.funding:
            keys = d.funding_keys(sym)
            if keys:
                first_print[sym] = keys[0]

        # A calendar grid at `step_d` resolution, spanning the whole extended history -- deliberately
        # NOT the funding grid. The question is about days since listing, and pinning it to 8h prints
        # would inherit the very time-grid constraint the horizon axis exists to escape.
        t_lo, t_hi = d.times[0], d.times[-1]
        grid = list(range(t_lo, t_hi, step_d * self.DAY_MS))
        H = {h: h * self.DAY_MS for h in self.EVENT_HORIZONS_D}

        raw = {h: {} for h in self.EVENT_HORIZONS_D}       # t -> [(sym, ret_bps, age_d)]
        missing = {h: {} for h in self.EVENT_HORIZONS_D}   # t -> [age_d] the window outruns the data
        for sym in first_print:
            f0 = first_print[sym]
            for t in grid:
                if t < f0:
                    continue
                p0 = d.price_at(sym, t)
                if p0 is None or p0 <= 0:
                    continue
                age_d = (t - f0) / self.DAY_MS
                for h, hms in H.items():
                    p1 = d.price_at(sym, t + hms)
                    if p1 is None or p1 <= 0:
                        missing[h].setdefault(t, []).append(age_d)
                        continue
                    raw[h].setdefault(t, []).append((sym, (p1 - p0) / p0 * 10000.0, age_d))

        out = {}
        for h in self.EVENT_HORIZONS_D:
            per_bucket = {b: [] for b in self.EVENT_BUCKETS_D}
            miss_bucket = {b: [0, 0] for b in self.EVENT_BUCKETS_D}   # [unmeasurable, total]
            for t, rows in raw[h].items():
                if len(rows) < min_names:
                    continue
                mkt = statistics.mean(r for _, r, _ in rows)
                for _, r, age in rows:
                    for b in self.EVENT_BUCKETS_D:
                        if b[0] <= age < b[1]:
                            per_bucket[b].append(r - mkt)
                            miss_bucket[b][1] += 1
                            break
                for age in missing[h].get(t, []):
                    for b in self.EVENT_BUCKETS_D:
                        if b[0] <= age < b[1]:
                            miss_bucket[b][0] += 1
                            miss_bucket[b][1] += 1
                            break
            for b, v in per_bucket.items():
                if len(v) < 30:
                    continue
                m = statistics.mean(v)
                sd = statistics.pstdev(v)
                miss, tot = miss_bucket[b]
                out[(b, h)] = {'n': len(v), 'mean_bps': m,
                               't': m / (sd / len(v) ** 0.5) if sd > 0 else float('nan'),
                               'missing_pct': 100.0 * miss / max(1, tot)}
        return out

    @staticmethod
    def report_event_study(res):
        print('')
        print('LISTING EVENT STUDY -- forward return by AGE SINCE LISTING, de-meaned against the')
        print('cross-section at the same calendar instant, so the market move is divided out.')
        print('')
        print('READ THE t COLUMN AS A RANKING, NOT AS A VERDICT. These observations overlap heavily')
        print('-- one symbol contributes a 30-day forward return every day -- so the per-observation')
        print('t is inflated by construction and clears no bar. It orders the buckets; only')
        print('account_check() decides anything.')
        print('')
        hs = sorted({h for _, h in res})
        buckets = sorted({b for b, _ in res})
        label = lambda b: ('%d-%dd' % b) if b[1] < 10000 else ('%d+d' % b[0])
        print('%-12s' % 'age' + ''.join('%17s' % ('fwd %dd' % h) for h in hs))
        for b in buckets:
            row = '%-12s' % label(b)
            for h in hs:
                st = res.get((b, h))
                row += '%17s' % ('--' if not st else '%+8.0f t%+5.1f' % (st['mean_bps'], st['t']))
            print(row)
        if not hs:
            return
        print('')
        print('SAMPLE AND SURVIVORSHIP at the longest horizon (fwd %dd):' % hs[-1])
        for b in buckets:
            st = res.get((b, hs[-1]))
            if st:
                print('   %-8s n=%8d   unmeasurable, series ends inside the window: %5.1f%%'
                      % (label(b), st['n'], st['missing_pct']))
        print('')
        print('An unmeasurable rate that RISES with age means the late buckets are selecting')
        print('survivors, and their returns are optimistic by however much that is.')

    # ---- ACCOUNT-LEVEL CHECK, signal+strength ALWAYS paired ---------------------------------------
    def account_check(self, score_fn, offset: int = 0, baseline=None):
        """Quintile long-top/short-bottom construction, matching screen()'s own methodology exactly
        -- the account-level number must test the SAME bet the cheap screen scored, not a
        reinterpretation of it (that mismatch is what silently passed two false candidates once)."""
        cache = {}

        def ranks(t0):
            if t0 in cache:
                return cache[t0]
            vals = sorted((score_fn(sym, t0), sym) for sym in self.universe if score_fn(sym, t0) is not None)
            if len(vals) < 20:
                cache[t0] = (set(), set(), {})
                return cache[t0]
            k = max(1, len(vals) // 5)
            bottom = {sym for _, sym in vals[:k]}
            top = {sym for _, sym in vals[-k:]}
            val = {sym: v for v, sym in vals}
            cache[t0] = (bottom, top, val)
            return cache[t0]

        def sig(d, sym, t0):
            bottom, top, _ = ranks(t0)
            return 1 if sym in top else (-1 if sym in bottom else 0)

        def strength(d, sym, t0):
            return ranks(t0)[2].get(sym, 0.0)

        r = portfolio_simulate(data=self.data, signal_override=sig, strength_override=strength,
                                entry_offset_h=offset, since_q=ACCOUNT_SINCE_Q)
        # A BOOK THAT NEVER FILLED IS NOT A RESULT (2026-08-29).
        #
        # `portfolio_sim` ranks candidates for its slots by **abs(strength)**, which is an unwritten
        # contract on the score function: magnitude must mean CONVICTION. The incumbent's funding
        # signal satisfies it by accident -- extreme funding is a large absolute number. A score
        # shaped like `-|log(age) - log(centre)|` does the opposite: its best names sit near zero and
        # its worst near 2.7, so the slots fill with the short side only, the neutral basket needs
        # both sides and skips, and the account holds 0.5 positions for three years.
        #
        # That produced CAGR -0.7%, Sharpe -0.56 and twelve quarters of +0.0% -- numbers that look
        # like a clean rejection of the hypothesis and are a report on an empty account. Exactly the
        # shape of the 2026-08-07 bug this method was written to prevent, arriving through the
        # STRENGTH scale rather than through a missing override.
        #
        # So the emptiness is raised rather than returned. A caller that wants the number anyway can
        # read `r`; what it cannot do is mistake this for a measurement.
        if r and r.get('avg_open', 0.0) < 1.0:
            raise ValueError(
                'account_check produced an EMPTY BOOK (avg_open %.2f of %d slots). portfolio_sim '
                'ranks slots by abs(strength), so a score whose best values are near zero ranks its '
                'own picks last and the neutral basket skips for want of a second side. Rescale the '
                'score so magnitude means conviction -- signed and centred, large positive for the '
                'long side and large negative for the short.'
                % (r.get('avg_open', 0.0), r.get('max_open', 0) or 0))
        if baseline and r and baseline.get('rets') and r.get('rets'):
            n = min(len(baseline['rets']), len(r['rets']))
            if n > 5:
                try:
                    r['corr_vs_baseline'] = statistics.correlation(baseline['rets'][:n], r['rets'][:n])
                except Exception:
                    r['corr_vs_baseline'] = float('nan')
        return r

    def baseline_account(self):
        return portfolio_simulate(data=self.data, since_q=ACCOUNT_SINCE_Q)

    # ---- LOGGING ------------------------------------------------------------------------------------
    def log_all(self, source_tag: str):
        for r in self._results:
            verdict = 'CANDIDATE' if r['survives'] else 'REJECT'
            note = 'corr %+.2f, %d/%d quarters, top %.0f%%, offset %dh' % (
                r['corr'], r['agree'], r['quarters'], r['top_share'], r['offset'])
            # THE UNIVERSE GOES ON THE TRIAL. Without it, "3,105 trials searched 80 symbols while the
            # account traded 742" is a thing you can only discover by reading the source a year later.
            # With it, the ledger answers what each look was actually looking at.
            Bench.log_screen(r['name'], r['n'], r['mean'], r['t'], verdict, note, source=source_tag,
                             tier=self.tier or 'FULL', universe_n=len(self.universe))
        n2, bar2 = Bench.current_bar()
        print('logged %d screens -> %d trials, bar now %.3f' % (len(self._results), n2, bar2))
        self._report_search_progress(source_tag)

    # ---- IS THE SEARCH STILL SEARCHING? ---------------------------------------------------------
    IDLE_NIGHTS_BEFORE_ALARM = 3

    def _report_search_progress(self, source_tag: str) -> dict:
        """Say how many of tonight's screens were hypotheses this ledger has never seen.

        WHY (2026-08-22). The scan is bounded and deterministic by design -- it enumerates the wired
        source space exhaustively -- so it re-runs the same names every night, and the space only
        grows when a new DATA SOURCE appears. That is correct, and the duplicate logging is a
        decision this project already took and wrote down: Sidak grows logarithmically, deduping the
        entire ledger moves the bar only 4.398 -> 4.193, so there is nothing to gain by not logging.

        What was missing is the other half. Measured on this ledger: the six nights from 2026-08-16
        to 08-21 produced ZERO new hypotheses -- 576 trials, not one of them a look this project had
        not already taken. The search had stopped searching and no line anywhere said so. A job whose
        success criterion is "I ran" cannot report that the thing it exists to do is no longer
        happening -- the same defect as a refresh writing OK while its own audit prints STALE, and a
        runtime gate that could only ever be yellow.

        This REPORTS, it does not gate. Zero new is the expected state between data arrivals and must
        not fail anything; it becomes information only when it persists, which is why the alarm
        counts consecutive nights instead of firing on the first.
        """
        try:
            seen, nights = set(), {}
            with io.open(TRIALS_LEDGER, encoding='utf-8-sig') as f:
                for line in f:
                    line = line.strip()
                    if not line:
                        continue
                    try:
                        r = json.loads(line)
                    except Exception:
                        continue
                    if r.get('source') != source_tag:
                        continue
                    night = str(r.get('utc') or '')[:10]
                    nights.setdefault(night, [0, 0])
                    nights[night][0] += 1
                    if r.get('name') not in seen:
                        nights[night][1] += 1
                        seen.add(r.get('name'))
        except Exception as exc:
            print('search progress not computed: %s' % exc)
            return {}

        if not nights:
            return {}
        idle = 0
        for night in sorted(nights, reverse=True):
            if nights[night][1] == 0:
                idle += 1
            else:
                break
        tonight = sorted(nights)[-1]
        total, new = nights[tonight]
        print('search progress: %d of %d screens tonight are hypotheses never logged before'
              % (new, total))
        if idle >= self.IDLE_NIGHTS_BEFORE_ALARM:
            print('  SEARCH IDLE: %d consecutive nights with zero new hypotheses. The wired space is '
                  'enumerated and exhausted -- these runs cost trials and buy no information. A new '
                  'hypothesis needs a new DATA SOURCE, not another night.' % idle)
        return {'nights_idle': idle, 'new_tonight': new, 'screens_tonight': total}

    def survivors(self):
        return [r for r in self._results if r['survives']]

    # ---- STANDING SCAN, property 7 -----------------------------------------------------------------
    # This is the "runs itself" entry point promised in ideal-bench-plan.md: sweep the wired source
    # space, screen every single-source feature and every equal-weight composite, account-check any
    # cheap-screen survivor, log everything, and write a compact summary a human (or a scheduled task)
    # can read without re-running anything. Bounded, deterministic, no new file -- see the One Bench
    # File Law docstring at the top of this module.
    TRANSFORMS = ('level', 'change', 'pct_change', 'zscore')
    WINDOWS = (3, 6, 9)

    def scan_times(self):
        """The rebalance grid every SCREEN is computed on -- windowed to match the account check.

        THE TWO HALVES OF THIS ENGINE WERE MEASURING DIFFERENT SAMPLES (fixed 2026-08-29). The
        2026-08-27 backfill took `data.times` from 12 quarters to 27, so `screen()` silently started
        computing its t-stat over 2020Q1-2026Q3 while `account_check()` -- windowed the same day to
        avoid a bankrupt $290 baseline -- kept judging over 2023Q4+. A cheap filter and the decision
        it feeds were reading different histories.

        Three things break when that happens, and none of them throws:

        * **The empirical bar stops describing this search.** 3.38 was measured by permutation of the
          search as it then ran. Change the sample the search runs on and the null changes with it,
          so the number a candidate is judged against is no longer a measurement of anything it did.
        * **The screen gets looser in a direction that means nothing.** `top_share < 40` and
          `agree >= quarters - 2` are both easier to satisfy across 27 quarters than 11, so a feature
          with a long mediocre history passes checks calibrated for a short sharp one.
        * **Prior trials stop being comparable.** 5,062 of the ledger's entries were measured on 5-12
          quarters; 15 are now on 25-27, logged by the 2026-08-28 run before this was found. That is
          0.3% and is recorded rather than removed -- the looks happened.

        The window is 2023Q4, the same constant `account_check` and `verify_candidate.py` use. The
        earlier five years are not discarded, they belong to era work with fresh capital per era
        (`history_extension_report.py`), which is a different question asked deliberately.
        """
        if self._scan_times is None:
            self._scan_times = [t for t in self.data.times if _quarter(t) >= ACCOUNT_SINCE_Q]
        return self._scan_times

    @classmethod
    def search_space_signature(cls, names, composite_sizes):
        """A fingerprint of the hypothesis space this scan would enumerate.

        The space is a pure function of the CONFIGURATION -- which sources are wired, and the
        transform/window/offset/composite-size grid over them. It does not depend on the data, so the
        question "would tonight test anything this configuration has not already tested?" is
        answerable from this alone, and answerable before anything is loaded.
        """
        return {'sources': sorted(names), 'transforms': sorted(cls.TRANSFORMS),
                'windows': sorted(cls.WINDOWS), 'offsets': sorted(OFFSETS),
                'composite_sizes': sorted(composite_sizes)}

    @classmethod
    def _nothing_new_to_test(cls, names, composite_sizes, source_tag):
        """(skip, reason). True when this run would enumerate exactly the space the last one did.

        THE ALARM WAS DECORATIVE AND IS NOW LOAD-BEARING (2026-08-29). `_report_search_progress`
        already detected this condition and printed "these runs cost trials and buy no information"
        -- but it ran AFTER `log_all`, into a log nobody reads, and the job went on running. Measured
        over the ten nights to 2026-08-28: **1,023 screens logged, 2 new hypotheses**, and the two
        were new only because a gate changed the label set that day. The nine nights before produced
        1,005 screens and ZERO.

        The cost is not idle CPU, though it is twelve hours of it on a box running real-money
        trading. `scheduled_scan` is 4,423 of 5,489 trials -- 81% of the entire multiple-testing
        budget -- and every duplicate raises the Sidak bar for every genuine candidate after it.

        This does NOT prune the ledger and does not touch the logging rule.
        `empirical_null_is_the_real_bar` is explicit that a screen IS a trial and that deleting past
        looks to lower the bar is self-deception. Re-testing an identical hypothesis on one more day
        of data is not a second independent look, and the honest way to stop paying for it is to NOT
        TAKE IT -- so the scan exits before screening rather than screening and then hiding it.

        COMPARED AGAINST THE CONFIGURATION, NOT AGAINST THE LEDGER, and the first version of this
        guard got that wrong in a way worth recording. It diffed the labels this run WOULD test
        against the names already logged -- but a screen refused by the cost floor or the coverage
        minimum is never logged, so several hundred perpetually-refused labels looked permanently
        new and the guard could never fire. "Not in the ledger" conflates "never attempted" with
        "attempted and refused", which is the same two-meanings-one-sentinel defect this file spent
        the day removing from `stop_hit_ms` and `screen`.

        A new data source changes `sources` and the scan runs again by itself -- exactly the trigger
        the alarm text already named. `--force` overrides for a deliberate re-run.
        """
        sig = cls.search_space_signature(names, composite_sizes)
        try:
            with io.open(os.path.join(APEX, 'storage', 'research', 'last_scan.json'),
                         encoding='utf-8') as f:
                prev = json.load(f)
        except (OSError, ValueError):
            return False, 'no readable record of a previous run -- scanning rather than assuming'
        if prev.get('skipped'):
            prev_sig = prev.get('search_space')
        else:
            prev_sig = prev.get('search_space')
        if not prev_sig:
            return False, 'the previous run recorded no search space -- scanning rather than assuming'
        if prev_sig != sig:
            changed = [k for k in sig if prev_sig.get(k) != sig[k]]
            return False, 'the search space CHANGED (%s) -- there are new hypotheses' % ', '.join(changed)
        return True, ('the search space is identical to the last run (%d sources, %d transforms, '
                      '%d windows, %d offsets). A new hypothesis needs a new DATA SOURCE, not '
                      'another night.' % (len(sig['sources']), len(sig['transforms']),
                                          len(sig['windows']), len(sig['offsets'])))

    def scan(self, source_tag: str = 'scheduled_scan', composite_sizes=(2, 3, 4), only=None,
             force: bool = False):
        t0 = time.time()
        src = self.sources()
        names = sorted(src)
        # `only` scopes the scan to a subset. Needed because a source whose cache has not been
        # ingested yet returns None everywhere: screening it logs zero-coverage TRIALS, and every
        # logged trial raises the deflated bar for everything after it (Bench.current_bar). Burning
        # bar on features that had no data is the one cost of a wide scan that buys nothing.
        if only:
            wanted = set(only)
            missing = wanted - set(names)
            if missing:
                raise SystemExit('unknown source(s): %s' % ', '.join(sorted(missing)))
            names = [n for n in names if n in wanted]
        self._last_composite_sizes = composite_sizes
        skip, why = (False, 'forced') if force else self._nothing_new_to_test(
            names, composite_sizes, source_tag)
        print('search space: %s' % why)
        if skip:
            print('SCAN SKIPPED -- screening nothing and logging nothing. Re-run with --force to '
                  'override, or wire a new source.')
            return {'utc': time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()), 'skipped': True,
                    'why': why, 'n_sources': len(names),
                    'search_space': self.search_space_signature(names, composite_sizes)}

        for off in OFFSETS:                      # warm matrix + source caches once, shared by everything below
            self.return_matrix(off)

        score_fns = {}   # result name -> score_fn, kept so a cheap-screen survivor can be account-checked
                          # without re-deriving the function from its printed label
        for name in names:
            for transform in self.TRANSFORMS:
                for window in self.WINDOWS:
                    if transform == 'level' and window != self.WINDOWS[0]:
                        continue           # 'level' ignores window -- don't screen the same feature 3x
                    fn = self.make_feature(src[name], transform, window, source_name=name)
                    for off in OFFSETS:
                        label = '%s.%s(%d)' % (name, transform, window)
                        if off:
                            label += ' @+%dh' % off
                        res = self.screen(label, fn, offset=off)
                        if res is not None:
                            score_fns[label] = (fn, off)

        for r, sc in self._composite_score_fns(names, composite_sizes):
            score_fns[r] = (sc, 0)

        baseline = self.baseline_account()
        promoted = []
        for r in self.survivors():
            fn, off = score_fns.get(r['name'], (None, 0))
            if fn is None:
                continue   # should not happen -- every logged result came from a fn recorded above
            ac = self.account_check(fn, offset=off, baseline=baseline)
            promoted.append(self._promotion_row(r, ac))

        return self._finish_scan(source_tag, names, promoted, time.time() - t0)

    @staticmethod
    def _promotion_row(screen_result, ac):
        """What a human is handed about a survivor -- and it is deliberately not CAGR/Sharpe/corr.

        THOSE THREE ARE THE METRICS THIS PROJECT'S OWN HISTORY SAYS ARE MISLEADING HERE. The sixteen
        regime gates rejected on 2026-08-11 all beat the incumbent on return-per-drawdown; only the
        quarter decomposition saw that they took half their result from a single quarter. thr=4
        passed two checks and died on the third for the same reason. Yet the scan promoted rows
        carrying exactly the metrics that cannot see it, so every survivor arrived looking plausible.

        `t_NW` is Newey-West: baskets overlap by five sixths and the naive t is inflated ~1.65x.
        `top_q` is the share of total absolute return from the best quarter -- the single check that
        has killed more candidates here than any other. `neg_q` and `max_dd` say whether the return
        is reachable at all: a configuration that breaches the 30% circuit breaker cannot earn its
        backtest, because the automaton halts entries first.
        """
        row = {'name': screen_result['name'], 'screen_t': screen_result['t'],
               'screen_mean_bps': screen_result['mean'],
               'screen_quarters': screen_result.get('quarters'),
               'screen_top_share': screen_result.get('top_share')}
        if not ac:
            row.update(dict.fromkeys(
                ('cagr', 'sharpe', 'max_dd', 't_nw', 'neg_q', 'n_q', 'top_q', 'corr_vs_baseline')))
            return row
        rets = ac.get('rets') or []
        qs = ac.get('quarters') or {}
        tot = sum(abs(v) for v in qs.values()) or 1.0
        row.update({
            'cagr': ac.get('cagr'),
            'sharpe': ac.get('sharpe'),
            'max_dd': ac.get('max_dd'),
            't_nw': (statistics.mean(rets) / Bench.newey_west_se(rets, 6)
                     if len(rets) >= 30 and Bench.newey_west_se(rets, 6) > 0 else None),
            'neg_q': sum(1 for v in qs.values() if v < 0),
            'n_q': len(qs),
            'top_q': max((abs(v) for v in qs.values()), default=0.0) / tot * 100.0,
            'corr_vs_baseline': ac.get('corr_vs_baseline'),
        })
        return row

    def _composite_score_fns(self, names, sizes):
        """Same enumeration screen_all_composites() does, but yields (label, score_fn) pairs so scan()
        can re-run the survivors at the account level -- screen_all_composites() itself only returns
        the screen() stats, not the function that produced them."""
        for r in sizes:
            for combo in itertools.combinations(names, r):
                label = '+'.join(combo)
                sc = self.composite(combo)
                res = self.screen(label, sc, offset=0, min_cov=0.10)
                if res is not None:
                    yield label, sc

    def _finish_scan(self, source_tag, names, promoted, elapsed):
        n2, bar2 = Bench.current_bar()
        survivors = self.survivors()
        report = {
            'utc': time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()),
            # What the NEXT run compares against to decide whether it has anything to do. Written on
            # every completed scan, including a skipped one, so the record never goes stale.
            'search_space': self.search_space_signature(names, self._last_composite_sizes),
            'elapsed_s': round(elapsed, 1),
            'n_sources': len(names),
            'n_screened': len(self._results),
            'n_survivors': len(survivors),
            'promoted': promoted,   # account-level check for every cheap-screen survivor
            'bar': round(bar2, 3),
            'n_trials_total': n2,
        }
        self.log_all(source_tag)
        try:
            import json
            path = os.path.join(APEX, 'storage', 'research', 'last_scan.json')
            os.makedirs(os.path.dirname(path), exist_ok=True)
            tmp = path + '.tmp'
            with open(tmp, 'w') as f:
                json.dump(report, f, indent=2)
            os.replace(tmp, path)
        except Exception:
            pass   # the report is a convenience surface; a failure here must not lose the logged trials
        print('scan done: %d screened, %d survive the cheap battery, bar %.3f, %.1fs total'
              % (len(self._results), len(survivors), bar2, elapsed))
        if promoted:
            print('cheap-screen survivors, account-checked (still need real judgement -- see '
                  'ideal-bench-plan.md property 5: a candidate can post a genuine t-stat and low '
                  'correlation and still be worthless once diversification/slot competition/costs '
                  'apply at the account level, as 4 of 4 real survivors did on 2026-08-11):')
            for p in promoted:
                cagr = '%+.1f%%' % p['cagr'] if p['cagr'] is not None else 'n/a'
                sharpe = '%.2f' % p['sharpe'] if p['sharpe'] is not None else 'n/a'
                corr = '%+.2f' % p['corr_vs_baseline'] if p['corr_vs_baseline'] is not None else 'n/a'
                print('  %-40s screen_t=%.2f  account CAGR=%s Sharpe=%s corr=%s'
                      % (p['name'], p['screen_t'], cagr, sharpe, corr))
        return report


    # ---- REGIME GATES on the INCUMBENT, not another standalone candidate ---------------------------
    # Every search so far hunted an edge that stands on its own, and 1396 trials later the best
    # independent candidate reached account Sharpe 0.93 against the live edge's 1.67. This asks a
    # different question with the same data: does the LIVE edge behave differently depending on the
    # state of some other source, so that declining to trade in the bad state raises the account?
    #
    # Not a composite. A composite blends signals into one score and changes WHICH symbols are picked;
    # a gate keeps the incumbent's picks exactly and only decides WHETHER to be in the market. Those
    # fail differently, which is the point of trying it.
    #
    # Judged at ACCOUNT level against the incumbent, per judge_candidates_against_the_incumbent --
    # a gate that raises per-trade quality while starving a 16-slot book of candidates is a loss.
    def screen_regime_gates(self, source_tag='regime_gates'):
        from bench import funding_signal
        live = funding_signal(LIVE_THR, invert=True)
        src = self.sources()
        base = self.baseline_account()
        print('incumbent: CAGR %+.1f%%  Sharpe %.2f  maxDD %.1f%%'
              % (base['cagr'], base['sharpe'], base['max_dd']))
        print('(a gate must beat this on the ACCOUNT, not on per-trade quality)')
        print()

        rows = []
        for name in sorted(src):
            f = self.make_feature(src[name], 'zscore', 6, source_name=name)
            for direction in ('high', 'low'):
                def gated(d, sym, t, _f=f, _dir=direction):
                    s = live(d, sym, t)
                    if s == 0:
                        return 0
                    v = _f(sym, t)
                    if v is None:
                        return 0            # no evidence -> stand aside, the honest default
                    if _dir == 'high' and v < 0:
                        return 0
                    if _dir == 'low' and v > 0:
                        return 0
                    return s
                r = portfolio_simulate(data=self.data, signal_override=gated,
                                       since_q=ACCOUNT_SINCE_Q)
                if not r:
                    continue
                lift = r['sharpe'] - base['sharpe']
                rows.append((lift, name, direction, r))
                print('  %-12s %-5s  CAGR %+7.1f%%  Sharpe %5.2f  maxDD %5.1f%%  dSharpe %+5.2f'
                      % (name, direction, r['cagr'], r['sharpe'], r['max_dd'], lift))

        rows.sort(reverse=True, key=lambda x: x[0])
        print()
        if rows and rows[0][0] > 0:
            lift, name, direction, r = rows[0]
            print('best gate: %s %s  dSharpe %+.2f  (CAGR %+.1f%% vs %+.1f%%)'
                  % (name, direction, lift, r['cagr'], base['cagr']))
            print('NOT a keep on this alone -- needs quarter decomposition and the deflated bar.')
        else:
            print('no gate beats the incumbent: every regime filter cost more in missed trades than')
            print('it saved in avoided ones. The edge does not have a bad regime worth sitting out.')
        return rows


if __name__ == '__main__':
    import argparse
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--gates', action='store_true',
                     help='test regime gates on the INCUMBENT (does sitting out some state help?)')
    ap.add_argument('--scan', action='store_true',
                     help='property 7: sweep every wired source, screen + account-check survivors, '
                          'log to trials_ledger, write storage/research/last_scan.json. '
                          'This is what a scheduled task calls.')
    ap.add_argument('--source-tag', default='scheduled_scan')
    ap.add_argument('--force', action='store_true',
                     help='run --scan even when every hypothesis it would test is already in the '
                          'ledger. Without this the scan exits early: measured over the ten nights '
                          'to 2026-08-28 it logged 1,023 screens for 2 new hypotheses, and every '
                          'duplicate raises the Sidak bar for every genuine candidate after it.')
    ap.add_argument('--tier', default='',
                    help='capacity tier to search; empty = the full tradeable universe live routes on '
                         '(default). Pass DEEP to reproduce pre-2026-08-15 scans.')
    ap.add_argument('--only', default=None,
                     help='comma-separated source subset for --scan (e.g. depth_imb,depth_liq,funding). '
                          'Use it to keep a not-yet-ingested source out of the scan: an empty cache '
                          'screens as zero coverage and still spends deflation bar.')
    args = ap.parse_args()
    if args.scan:
        # THE GUARD RUNS BEFORE THE ENGINE IS BUILT, and that is the point of it being a classmethod.
        # Constructing EdgeEngine loads the whole 27-quarter dataset -- 13 minutes -- and on a night
        # with nothing new to test that is 13 minutes spent to discover there was nothing to do.
        only = [x.strip() for x in args.only.split(',')] if args.only else None
        names = sorted(only) if only else sorted(EdgeEngine.SOURCE_NAMES)
        skip, why = (False, 'forced') if args.force else EdgeEngine._nothing_new_to_test(
            names, (2, 3, 4), args.source_tag)
        print('search space: %s' % why)
        if skip:
            print('SCAN SKIPPED -- nothing loaded, nothing screened, nothing logged. Re-run with '
                  '--force to override, or wire a new source.')
            raise SystemExit(0)
        eng = EdgeEngine(tier=args.tier or None)
        eng.scan(source_tag=args.source_tag, force=True, only=only)
    elif args.gates:
        eng = EdgeEngine(tier=args.tier or None)
        eng.screen_regime_gates(source_tag=args.source_tag)
    else:
        ap.print_help()
