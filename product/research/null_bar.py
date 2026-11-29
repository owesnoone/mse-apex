"""The empirical null: what does the BEST result look like when there is nothing to find?

WHY THE ANALYTIC BAR CANNOT ANSWER THIS. Sidak deflates for n INDEPENDENT trials. Our trials are
nothing like independent -- 412 features screened on one construction, with mutual return
correlations of 0.33 to 0.75. So the quoted bar of 3.76 is too strict in one direction, while the
overlapping-hold inflation makes every t too high in the other, and neither error has a closed form.
Reporting a range (Bench.honest_verdict) was an admission that the question was unanswered.

This answers it by measurement. Destroy the only thing that could make a feature predictive -- its
association with forward returns -- then run the ENTIRE search on the wreckage and record the best
t it finds. Repeat. The resulting distribution is what "best of this search space, on this data,
with these dependencies" looks like when the answer is known to be nothing.

A real result must beat that distribution, not a formula.

THE PERMUTATION, and why this one. At each rebalance the feature values are shuffled ACROSS SYMBOLS.
That preserves everything except the answer:

    preserved   the marginal distribution of feature values
    preserved   the marginal distribution of forward returns, including its fat left tail
    preserved   cross-sectional dispersion at every timestamp
    preserved   the time structure and therefore the 5/6 overlap between consecutive baskets
    preserved   which symbols were tradeable when
    destroyed   the symbol-level link between feature and return -- and only that

Shuffling returns through time instead would have destroyed the overlap, which is exactly the
dependence the null has to reproduce.

WHY IT IS CHEAP. A permutation does not change any trade outcome -- the same positions still resolve
the same way. Only the assignment changes. So the forward returns and feature values are computed
ONCE into a matrix, and each permutation is a shuffle plus a quintile mean: milliseconds, not the
2.1 seconds a re-simulation costs. That is the difference between this being a nice idea and being
something that runs.

Run:  python null_bar.py [--perms 200] [--quick]
"""
from __future__ import annotations

import argparse
import math
import os
import random
import statistics
import sys
import time
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hunt                                                              # noqa: E402
from bench import (Bench, Capacity, CostModel, Data, H8, LiquidationData,   # noqa: E402
                   MetricsData, PremiumData, tradeable_universe)

HOLD, STOP, N_Q, MIN_SLICE = 6, 1600.0, 5, 20


def spread_from(vals, rets, k):
    """Quintile long/short spread given aligned feature values and returns."""
    order = sorted(range(len(vals)), key=lambda i: vals[i])
    top = statistics.mean([rets[i] for i in order[-k:]])
    bot = statistics.mean([rets[i] for i in order[:k]])
    return 0.5 * (top - bot)


def series_t(series, lag):
    if len(series) < 50:
        return float('nan')
    m, se, t = Bench._t(series, lag)
    return t



# ---- THE ACCOUNT-LEVEL NULL (2026-08-29) ---------------------------------------------------------
#
# THE BAR AND THE THING IT IS APPLIED TO ARE DIFFERENT QUANTITIES, AND NOBODY HAD MEASURED THE ONE
# ACTUALLY IN USE.
#
# Everything above measures the best |t| this search finds on noise **at the basket level** -- the
# quintile spread per rebalance, Newey-West corrected. That is where 3.38 comes from. But
# `verify_candidate.py` judges an **account-level** t_NW against it, and the two are not the same
# statistic: the account series has passed through costs, the slot cap, position sizing and the
# neutrality rule, every one of which removes signal. The incumbent shows the gap plainly -- basket
# NW t 1.91, account t_NW 1.25 -- and it has been quoted as "1.25 against a bar of 3.38", which
# compares a deflated number to an undeflated threshold.
#
# The direction of that error is STRICT: noise pushed through the same costs and caps produces a
# smaller best-t too, so the true account-level bar is lower than 3.38 by an unknown amount. Unknown
# is the problem. A bar nobody has measured is not a standard, it is a habit.
#
# WHAT THIS MODE MEASURES, AND WHAT IT DOES NOT. Running the best-of-search null at account level
# would need |features| x |perms| portfolio simulations -- hundreds of thousands, impossible. So this
# measures the null for **one pre-specified hypothesis**: what account t_NW does a single random
# signal produce, traded through the live construction? That is exactly the bar a PRE-REGISTERED
# candidate should face -- one specified in advance from an economic reason and tested once, which
# carries no multiple-testing penalty because no selection happened. Basis carry is that shape;
# anything found by sweeping is not, and still owes the best-of-search bar.
#
# The permuted signal donates its value distribution from a REAL feature, so the magnitude semantics
# stay realistic -- `portfolio_sim` allocates slots by abs(strength), and a null built from uniform
# noise would fill the book differently than any real candidate does. That detail cost an entire
# afternoon earlier today when a score whose best values sat near zero produced an empty book and a
# tidy-looking rejection.
def run_account_null(data, universe, feats, names, perms, since_q, seed=20260829):
    import random as _random
    from portfolio_sim import simulate as _simulate

    # THE DONOR IS CHOSEN BY MEASURED COVERAGE, NOT BY NAME (fixed 2026-08-29, after it was not).
    #
    # The first version read `'funding_level' if 'funding_level' in names else names[0]`. There is no
    # feature called `funding_level` -- it is `funding` -- so the guess missed, the fallback took
    # `names[0]`, and alphabetically that is `crowd`: the long/short account ratio out of the metrics
    # cache, the sparsest source there is. Too few symbols carried a value at each rebalance, the
    # book never filled, every permutation produced an account curve of zeros, and the run reported
    # `median 0.00  p90 0.00  p95 0.00` across sixty permutations as though it were a distribution.
    #
    # Guessing an identifier is the entire bug. Coverage is measurable in one strided pass and cannot
    # be wrong about itself, so it is measured.
    best, fn, donor = -1.0, None, None
    for nm in names:
        f = feats[nm]
        hit = sum(1 for t in data.times[::37] for s in universe[::7] if f(s, t) is not None)
        tot = len(data.times[::37]) * len(universe[::7])
        cov = hit / max(1, tot)
        if cov > best:
            best, fn, donor = cov, f, nm
    print('account null: donor feature %r (coverage %.1f%%), %d permutations, window %s+'
          % (donor, best * 100, perms, since_q), flush=True)
    if best < 0.10:
        raise SystemExit('no feature covers even 10%% of the grid (best %r at %.1f%%) -- a null built '
                         'on it would measure an empty book, not noise.' % (donor, best * 100))

    # Precompute the donor's values once per rebalance; each permutation reshuffles the SAME values
    # across symbols, which preserves the value distribution and destroys only the association.
    cols = {}
    for t in data.times:
        col = [(s, fn(s, t)) for s in universe]
        col = [(s, v) for s, v in col if v is not None]
        if len(col) >= MIN_SLICE:
            cols[t] = col

    out = []
    starved = 0
    t_start = time.time()
    for p in range(perms):
        rng = _random.Random(seed + p)
        assign = {}
        for t, col in cols.items():
            vals = [v for _, v in col]
            rng.shuffle(vals)
            ranked = sorted(zip(vals, [s for s, _ in col]))
            k = max(1, len(ranked) // N_Q)
            top = {s for _, s in ranked[-k:]}
            bot = {s for _, s in ranked[:k]}
            assign[t] = (top, bot, dict(zip([s for s, _ in col], vals)))

        def sig(d, sym, t0, _a=assign):
            a = _a.get(t0)
            if not a:
                return 0
            return 1 if sym in a[0] else (-1 if sym in a[1] else 0)

        def strength(d, sym, t0, _a=assign):
            a = _a.get(t0)
            return abs(a[2].get(sym, 0.0)) if a else 0.0

        r = _simulate(data=data, signal_override=sig, strength_override=strength,
                      since_q=since_q, **Bench.live_params())
        if not r or not r.get('rets'):
            continue
        # A PERMUTATION THAT WENT BROKE IS NOT A DRAW FROM THIS NULL.
        #
        # On $290 a random book can starve: equity x risk_pct falls under the $5 exchange minimum and
        # nothing can be entered again, so the rest of the curve is flat by construction. Its t_NW is
        # then computed partly over a line with no variance, which is neither the strategy's noise
        # nor a comparable number. Excluded and COUNTED -- if many starve, that is a fact about how
        # fragile this account size is, and it belongs in the report rather than inside the bar.
        if r.get('starved_from') is not None:
            starved += 1
            continue
        v = r['rets']
        se = Bench.newey_west_se(v, 6)
        if se > 0:
            out.append(abs(statistics.mean(v) / se))
        if (p + 1) % 10 == 0:
            print('  ... %d/%d, %.0fs, usable %d, starved %d, max so far %.2f'
                  % (p + 1, perms, time.time() - t_start, len(out), starved,
                     max(out) if out else 0.0), flush=True)
    if starved:
        print('  %d of %d permutations STARVED the $290 account and were excluded from the bar.'
              % (starved, perms), flush=True)
    return sorted(out)


def run_account_null_live(data, universe, perms, since_q, thr_bps=2.0, seed=20260830):
    """The account null built on THE INCUMBENT'S OWN CONSTRUCTION, not on quintiles.

    WHY A SECOND ONE. The quintile null measured 2026-08-29 put the incumbent's account t_NW of 1.25
    at the 75th percentile of noise (p = 0.25) -- an uncomfortable number about live money, and one
    that could not be trusted, because the null and the thing it judged were not built the same way.
    A quintile construction ALWAYS fills the book: top fifth long, bottom fifth short, every
    rebalance. The incumbent uses a THRESHOLD -- |funding| >= 2 bps, side inverted -- so on a quiet
    day it takes almost nothing and on an extreme day it takes a great deal. Those are different
    exposures with different variance, and comparing a t from one against a distribution from the
    other is the same category error this whole exercise exists to fix.

    So this permutes the funding RATES across symbols at each print and then applies
    `funding_signal(thr, invert=True)`'s exact rule to the shuffled values:

        preserved   the marginal distribution of funding rates, hence how many names clear the
                    threshold at each print and how the book fills through time
        preserved   the forward-return series and its overlap
        preserved   the ranking semantics -- strength is the SHUFFLED |rate|, because
                    portfolio_sim allocates slots by abs(strength) and leaving the real magnitudes
                    in place would let the null keep the very information it is meant to destroy
        destroyed   the association between a symbol's funding and its own forward return

    That last preserved item is not a detail. Ranking by the true |funding| while signing by a
    shuffled one would measure a half-permuted strategy and understate the null.
    """
    import random as _random
    from portfolio_sim import simulate as _simulate

    print('account null (LIVE construction: |funding| >= %.1f bps, inverted), %d permutations, '
          'window %s+' % (thr_bps, perms, since_q), flush=True)

    # The real rates, per print, for the symbols the account could actually trade.
    rates = {}
    uni = set(universe)
    for t in data.times:
        col = []
        for sym in uni:
            f = data.funding.get(sym, {}).get(t)
            if f:
                col.append((sym, f[0] * 10000.0))
        if len(col) >= MIN_SLICE:
            rates[t] = col
    if not rates:
        raise SystemExit('no funding prints over the tradeable universe -- nothing to permute.')
    live_names = sum(1 for _, c in rates.items() for s, r in c if abs(r) >= thr_bps)
    print('  %d prints, %d symbol-prints clearing the threshold on the REAL data'
          % (len(rates), live_names), flush=True)

    out = []
    starved = 0
    t_start = time.time()
    for p in range(perms):
        rng = _random.Random(seed + p)
        shuffled = {}
        for t, col in rates.items():
            vals = [r for _, r in col]
            rng.shuffle(vals)
            shuffled[t] = dict(zip([s for s, _ in col], vals))

        def sig(d, sym, t0, _sh=shuffled):
            row = _sh.get(t0)
            if not row:
                return 0
            r = row.get(sym)
            if r is None or abs(r) < thr_bps:
                return 0
            short_side = r > 0
            short_side = not short_side          # invert=True, as live
            return -1 if short_side else +1

        def strength(d, sym, t0, _sh=shuffled):
            row = _sh.get(t0)
            return abs(row.get(sym, 0.0)) if row else 0.0

        r = _simulate(data=data, signal_override=sig, strength_override=strength,
                      since_q=since_q, **Bench.live_params())
        if not r or not r.get('rets'):
            continue
        # A PERMUTATION THAT WENT BROKE IS NOT A DRAW FROM THIS NULL.
        #
        # On $290 a random book can starve: equity x risk_pct falls under the $5 exchange minimum and
        # nothing can be entered again, so the rest of the curve is flat by construction. Its t_NW is
        # then computed partly over a line with no variance, which is neither the strategy's noise
        # nor a comparable number. Excluded and COUNTED -- if many starve, that is a fact about how
        # fragile this account size is, and it belongs in the report rather than inside the bar.
        if r.get('starved_from') is not None:
            starved += 1
            continue
        v = r['rets']
        se = Bench.newey_west_se(v, 6)
        if se > 0:
            out.append(abs(statistics.mean(v) / se))
        if (p + 1) % 10 == 0:
            print('  ... %d/%d, %.0fs, usable %d, starved %d, max so far %.2f'
                  % (p + 1, perms, time.time() - t_start, len(out), starved,
                     max(out) if out else 0.0), flush=True)
    if starved:
        print('  %d of %d permutations STARVED the $290 account and were excluded from the bar.'
              % (starved, perms), flush=True)
    return sorted(out)


def run_account_null_carry(data, universe, perms, since_q, thr_bps=2.0, seed=20260830):
    """The account null that PAYS THE SAME CARRY the incumbent pays.

    WHY A THIRD ONE, AND WHY THE SECOND WAS BIASED. The live-construction null (2026-08-30) put the
    incumbent's account t_NW of 1.25 at p = 0.65 -- two thirds of random signals beating the edge
    that trades real money. Before publishing that, the null was checked against the strategy it
    judges, and it does not bear the same cost.

    The incumbent is INVERTED: it takes the side that PAYS funding. That is a systematic charge --
    carry runs about 21.6 bps a basket for the collecting side, so the paying side gives up roughly
    that on every position, every time. In the previous null the SIDE came from a shuffled rate while
    `_trade` accrues carry from the symbol's REAL rate, so the two were uncorrelated and the permuted
    book's carry averaged to nothing. The null was handed, for free, the exact cost the incumbent
    pays -- which inflates the bar and makes the incumbent look worse than it is.

    WHAT THIS ONE DESTROYS, AND IT IS THE ACTUAL CLAIM. The incumbent asserts that **extremity of
    funding predicts continuation**. So extremity is what gets randomised, and nothing else:

        preserved   the side rule -- each position still takes the PAYING side of its OWN real rate,
                    so the book bears the same systematic carry the live strategy bears
        preserved   the number of positions opened at each print, matched to what the real threshold
                    would have selected, so book size and timing are unchanged
        preserved   the magnitude distribution used for slot allocation, shuffled among the picks so
                    `abs(strength)` ranks on a realistic spread without re-encoding extremity
        preserved   the forward-return series and its overlap
        destroyed   the selection of WHICH symbols to trade -- random names instead of extreme ones

    That is the honest null for this edge: "take the paying side of a random name" against "take the
    paying side of an extreme one". A difference between them is the edge; no difference is not.
    """
    import random as _random
    from portfolio_sim import simulate as _simulate

    print('account null (CARRY-MATCHED: paying side of a RANDOM name, same book size), '
          '%d permutations, window %s+' % (perms, since_q), flush=True)

    uni = set(universe)
    prints_at = {}      # t -> [(sym, real_rate_bps)] for everything with a print
    n_select = {}       # t -> how many the REAL threshold would have taken
    for t in data.times:
        col = []
        for sym in uni:
            f = data.funding.get(sym, {}).get(t)
            if f:
                col.append((sym, f[0] * 10000.0))
        if len(col) < MIN_SLICE:
            continue
        k = sum(1 for _, r in col if abs(r) >= thr_bps)
        if k >= 2:
            prints_at[t] = col
            n_select[t] = k
    if not prints_at:
        raise SystemExit('no prints with at least two names clearing the threshold.')
    print('  %d prints, real selection averages %.1f names'
          % (len(prints_at), sum(n_select.values()) / len(n_select)), flush=True)

    out = []
    starved = 0
    t_start = time.time()
    for p in range(perms):
        rng = _random.Random(seed + p)
        chosen = {}
        for t, col in prints_at.items():
            k = min(n_select[t], len(col))
            picks = rng.sample(col, k)
            # Magnitudes for slot ranking: the real spread, shuffled among the picks so extremity
            # cannot leak back in through the allocator.
            mags = [abs(r) for _, r in picks]
            rng.shuffle(mags)
            chosen[t] = {sym: (rate, mag) for (sym, rate), mag in zip(picks, mags)}

        def sig(d, sym, t0, _c=chosen):
            row = _c.get(t0)
            if not row:
                return 0
            hit = row.get(sym)
            if hit is None:
                return 0
            rate = hit[0]
            short_side = rate > 0
            short_side = not short_side          # invert=True, exactly as live
            return -1 if short_side else +1

        def strength(d, sym, t0, _c=chosen):
            row = _c.get(t0)
            hit = row.get(sym) if row else None
            return hit[1] if hit else 0.0

        r = _simulate(data=data, signal_override=sig, strength_override=strength,
                      since_q=since_q, **Bench.live_params())
        if not r or not r.get('rets'):
            continue
        # A PERMUTATION THAT WENT BROKE IS NOT A DRAW FROM THIS NULL.
        #
        # On $290 a random book can starve: equity x risk_pct falls under the $5 exchange minimum and
        # nothing can be entered again, so the rest of the curve is flat by construction. Its t_NW is
        # then computed partly over a line with no variance, which is neither the strategy's noise
        # nor a comparable number. Excluded and COUNTED -- if many starve, that is a fact about how
        # fragile this account size is, and it belongs in the report rather than inside the bar.
        if r.get('starved_from') is not None:
            starved += 1
            continue
        v = r['rets']
        se = Bench.newey_west_se(v, 6)
        if se > 0:
            out.append(abs(statistics.mean(v) / se))
        if (p + 1) % 10 == 0:
            print('  ... %d/%d, %.0fs, usable %d, starved %d, max so far %.2f'
                  % (p + 1, perms, time.time() - t_start, len(out), starved,
                     max(out) if out else 0.0), flush=True)
    if starved:
        print('  %d of %d permutations STARVED the $290 account and were excluded from the bar.'
              % (starved, perms), flush=True)
    return sorted(out)


def report_account_null(nulls, marks):
    if len(nulls) < 10:
        print('\nACCOUNT NULL: only %d usable permutations -- not enough to quote.' % len(nulls))
        return
    # A DEGENERATE DISTRIBUTION IS NOT A BAR, AND THE FIRST RUN PRINTED ONE AS IF IT WERE.
    #
    # Sixty permutations returned account t_NW of exactly 0.00 -- a book that never filled, because
    # the donor feature had almost no coverage. Reported straight, that reads as "noise cannot
    # produce any t at all", which would make every candidate on the page look significant. It is the
    # same shape `account_check` was taught to raise on earlier the same day, arriving through a path
    # that does not call it. A null with no spread is measuring nothing.
    if nulls[-1] - nulls[0] < 1e-6:
        raise ValueError(
            'ACCOUNT NULL IS DEGENERATE: all %d permutations produced t_NW = %.4f. A random signal '
            'through a working book cannot do that, so the book was almost certainly empty. Check '
            'the donor feature coverage before believing any bar computed from this.'
            % (len(nulls), nulls[0]))

    def pct(p):
        return nulls[min(len(nulls) - 1, int(len(nulls) * p))]
    print('\n' + '=' * 96)
    print('THE ACCOUNT-LEVEL NULL -- account t_NW of a SINGLE random signal through the live book')
    print('=' * 96)
    print('  permutations %d' % len(nulls))
    print('  median %.2f   p90 %.2f   p95 %.2f   p99 %.2f   max %.2f'
          % (pct(0.50), pct(0.90), pct(0.95), pct(0.99), nulls[-1]))
    print('\n  This is the bar for a PRE-REGISTERED hypothesis -- one specified in advance and tested')
    print('  once. A candidate found by SWEEPING still owes the best-of-search bar and is not')
    print('  entitled to this one.')
    print('\n  where the numbers this project actually quotes fall in that distribution:')
    for label, val in marks:
        above = sum(1 for x in nulls if x >= val)
        print('    %-34s t=%.2f   beaten by %d of %d noise runs   empirical p = %.3f'
              % (label, val, above, len(nulls), above / len(nulls)))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--perms', type=int, default=200)
    ap.add_argument('--quick', action='store_true')
    # The null has to be measured on the SAME universe the search runs on, or it answers a different
    # question than the one being asked. This file hardcoded DEEP -- 80 symbols -- while live routes
    # off 742 and hunt.py now searches all of them. See the same fix in hunt.py, 2026-08-15.
    ap.add_argument('--tier', default='',
                    help='capacity tier; empty = the full tradeable universe (default, matches hunt.py)')
    ap.add_argument('--account', action='store_true',
                    help='measure the ACCOUNT-level null instead of the basket-level one: what '
                         'account t_NW a single random signal produces through the live book. This '
                         'is the bar a PRE-REGISTERED hypothesis faces; a swept candidate still owes '
                         'the best-of-search bar this file measures by default.')
    ap.add_argument('--since-q', default='2023Q4',
                    help='window for --account, matching verify_candidate.py and edge_engine')
    ap.add_argument('--construction', choices=('carry', 'live', 'quintile'), default='carry',
                    help="how --account builds its random book. 'live' permutes funding rates and "
                         "applies the incumbent's own threshold+invert rule, which is the only "
                         "construction a live t_NW may honestly be compared against. 'quintile' "
                         "reproduces the 2026-08-29 measurement, which always fills the book and "
                         "therefore judges a threshold strategy against a different exposure.")
    args = ap.parse_args()

    t_load = time.time()
    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    S = hunt.Sources(data, PremiumData(), MetricsData(), LiquidationData())
    CostModel.load_calibration(stop_bps=STOP, verbose=False)
    universe = tradeable_universe(data, cap, args.tier or None)
    feats = hunt.build_feature_space(S, quick=args.quick)
    names = sorted(feats)
    lag = Bench.overlap_lag(HOLD)
    print('universe %d   features %d   loaded in %.0fs\n' % (len(universe), len(names),
                                                             time.time() - t_load))

    # DISPATCH BEFORE THE MATRIX (moved 2026-08-29). The account null needs only the donor
    # feature, not the full (feature x rebalance) matrix -- building it first spent twenty
    # minutes computing something that mode never reads.
    if args.account:
        if args.construction == 'carry':
            nulls = run_account_null_carry(data, universe, args.perms, args.since_q)
        elif args.construction == 'live':
            nulls = run_account_null_live(data, universe, args.perms, args.since_q)
        else:
            nulls = run_account_null(data, universe, feats, names, args.perms, args.since_q)
        report_account_null(nulls, [
            ('incumbent, account t_NW', 1.25),
            ('incumbent, basket NW t', 1.91),
            ('age band 30-90d, account t_NW', 2.04),
            ('the basket-level empirical bar', 3.38),
        ])
        return 0

    # ---- ONE pass over the data: forward returns and every feature value ------------------------
    print('building the matrix (returns once, features once)...')
    t0 = time.time()
    slices = []          # (t, [ret per symbol], {feature: [value per symbol]})
    for t in data.times:
        if t + HOLD * H8 > data.times[-1]:
            break
        syms, rets = [], []
        for sym in universe:
            r = bench._trade(sym, t, 1, HOLD, STOP, True)
            if r is None:
                continue
            syms.append(sym)
            rets.append(r[0])
        if len(syms) < MIN_SLICE:
            continue
        fv = {}
        for nm in names:
            fn = feats[nm]
            col = [fn(s, t) for s in syms]
            if sum(1 for x in col if x is not None) >= MIN_SLICE:
                fv[nm] = col
        if fv:
            slices.append((t, rets, fv))
    print('  %d rebalances, %.0fs\n' % (len(slices), time.time() - t0))

    # ---- the REAL search ------------------------------------------------------------------------
    def run_search(shuffle_rng=None):
        """Best |t| over all features. With an rng, feature values are permuted across symbols."""
        per_feature = {nm: [] for nm in names}
        for t, rets, fv in slices:
            for nm, col in fv.items():
                idx = [i for i, x in enumerate(col) if x is not None]
                if len(idx) < MIN_SLICE:
                    continue
                vals = [col[i] for i in idx]
                rr = [rets[i] for i in idx]
                if shuffle_rng is not None:
                    # Shuffle the FEATURE, not the returns: the return series keeps its own time
                    # structure and its overlap, which is the dependence the null must reproduce.
                    shuffle_rng.shuffle(vals)
                k = max(1, len(idx) // N_Q)
                per_feature[nm].append(spread_from(vals, rr, k))
        best, best_nm = 0.0, None
        for nm, ser in per_feature.items():
            t = series_t(ser, lag)
            if t == t and abs(t) > abs(best):
                best, best_nm = t, nm
        return best, best_nm, per_feature

    print('running the REAL search...')
    real_best, real_nm, real_per = run_search()
    print('  best feature: %s   t = %+.2f  (Newey-West, lag %d)\n' % (real_nm, real_best, lag))

    # ---- the NULL ------------------------------------------------------------------------------
    print('running %d permutations of the SAME search...' % args.perms)
    rng = random.Random(20260808)
    nulls = []
    t0 = time.time()
    for i in range(args.perms):
        b, _, _ = run_search(rng)
        nulls.append(abs(b))
        if (i + 1) % 25 == 0:
            print('  ... %d/%d, %.0fs elapsed, null max-|t| so far %.2f'
                  % (i + 1, args.perms, time.time() - t0, max(nulls)))
    nulls.sort()

    def pct(p):
        return nulls[min(len(nulls) - 1, int(len(nulls) * p))]

    n_trials, sidak = Bench.current_bar()
    print('\n' + '=' * 96)
    print('THE EMPIRICAL BAR -- distribution of the BEST |t| the search finds on pure noise')
    print('=' * 96)
    print('  median %.2f   p90 %.2f   p95 %.2f   p99 %.2f   max %.2f'
          % (pct(0.50), pct(0.90), pct(0.95), pct(0.99), nulls[-1]))
    print('\n  Sidak bar currently quoted        %.2f   (%d trials, treated as independent)'
          % (sidak, n_trials))
    print('  EMPIRICAL 95%% bar, this space     %.2f' % pct(0.95))
    print('  real best result                  %.2f   (%s)' % (abs(real_best), real_nm))

    beat = sum(1 for x in nulls if x >= abs(real_best))
    p_emp = beat / len(nulls)
    print('\n  permutations whose BEST beat our best: %d of %d  ->  empirical p = %.3f'
          % (beat, len(nulls), p_emp))

    print('\n' + '=' * 96)
    print('VERDICT')
    print('=' * 96)
    if p_emp > 0.05:
        print('  Our best result is INSIDE the noise distribution (p = %.3f). A search of this shape'
              % p_emp)
        print('  over this data produces a result at least this good %.0f%% of the time when there is'
              % (p_emp * 100))
        print('  nothing there at all. Nothing found today survives this.')
    else:
        print('  Our best result sits outside the noise distribution (p = %.3f).' % p_emp)
        print('  That is the first honest significance statement this project has produced -- it')
        print('  accounts for trial dependence, feature-space size and return overlap at once,')
        print('  none of which a formula can see.')

    if pct(0.95) > sidak:
        print('\n  NOTE: the empirical bar (%.2f) is HIGHER than the Sidak bar (%.2f). The analytic'
              % (pct(0.95), sidak))
        print('  correction has been too LENIENT, not too strict -- the feature space is expressive')
        print('  enough that its best-of-N distribution beats what independence would predict.')
    else:
        print('\n  NOTE: the empirical bar (%.2f) is BELOW the Sidak bar (%.2f), which is what trial'
              % (pct(0.95), sidak))
        print('  dependence predicts: near-duplicate features are not independent looks.')

    Bench.log_screen('EMPIRICAL NULL (%d perms, %d features)' % (args.perms, len(names)),
                     len(slices), 0.0, abs(real_best), 'CALIBRATION',
                     'empirical 95%% bar %.2f vs Sidak %.2f; real best %s t=%.2f; p=%.3f'
                     % (pct(0.95), sidak, real_nm, abs(real_best), p_emp),
                     source='null_bar.py')
    print('\nlogged as a calibration run.')


if __name__ == '__main__':
    main()
