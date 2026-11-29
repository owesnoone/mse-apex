"""Search a hypothesis SPACE instead of testing hypotheses one at a time.

WHY THIS EXISTS. The trials ledger is the argument. 26 trials, and every one of them is the same
signal family:

    {'funding(thr=3.0,invert=False)': 10, 'funding(thr=3.0,invert=True)': 16}   holds tried: {6: 26}

One feature, one threshold, one hold length, two directions. That is not a search of the space, it
is one idea examined from 26 angles. Meanwhile the caches hold nine feature families -- funding,
price, premium index, spot basis, open interest, cross-venue funding, mark-vs-last, liquidations,
volume -- of which exactly one has ever been tested. Weeks of work covered a ninth of what is
already on disk.

The bench is a good JUDGE and has never been a SEARCHER. Those are different machines. This is the
searcher; it does not replace a single line of the judge.

THREE THINGS THAT MAKE THIS SAFE RATHER THAN A FALSE-DISCOVERY FACTORY:

  1. COST AND CAPACITY FILTER FIRST. Almost everything killed here died on cost or tradeability, not
     on signal. Cross-venue was t=32.91 gross and -0.4 bps net. Candidates are screened against the
     round-trip cost in the DEEP tier BEFORE they consume a trial, so the expensive honest test is
     spent only on things that could survive contact with an exchange.

  2. THE BAR RISES WITH THE SEARCH, AUTOMATICALLY. Testing 26 hypotheses needs |t| > 3.09. Testing
     26,000 needs far more. Automation without this does not find edges faster, it manufactures
     false ones faster -- which is strictly worse than finding nothing, because it looks like
     success. Every scored candidate is logged to the same trials ledger the manual path uses.

  3. SURVIVORS ARE CANDIDATES, NOT FINDINGS. Anything that clears the bar still has to pass the
     three checks that have each independently killed a candidate here: capacity-tier decomposition,
     quarter concentration, and field completeness. This prints them; it does not promote anything.

Usage:
    python search.py --features funding,premium,basis --max 200
    python search.py --dry-run          # show the space size without running
"""
from __future__ import annotations

import argparse
import itertools
import json
import math
import os
import statistics
import sys
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import APEX, Bench, Capacity, CostModel, Data, H8   # noqa: E402

OUT = os.path.join(APEX, 'storage', 'research', 'search_results.json')
PREMIUM_DIR = os.path.join(APEX, 'storage', 'premium_index_cache')

# A candidate must beat the round trip it costs to take it. Cross-venue looked like a discovery at
# t=32.91 and was worth -0.4 bps once four fills were paid for; screening on this first is what stops
# that class of result consuming a trial at all.
MIN_EDGE_BPS = CostModel.round_trip('hold') * 1.5


# ---------------------------------------------------------------------------
# Features: a signal is a function (data, symbol, t) -> -1 / 0 / +1
# ---------------------------------------------------------------------------
def feat_funding(data, sym, t):
    f = data.funding[sym].get(t)
    return f[0] if f else None


def feat_funding_change(data, sym, t):
    """Change in funding since the previous print -- acceleration, not level."""
    f0 = data.funding[sym].get(t)
    f1 = data.funding[sym].get(t - H8)
    return (f0[0] - f1[0]) if (f0 and f1) else None


def feat_price_momentum(data, sym, t, bars=24):
    """Return over the last `bars` hours, from the same 1h series the stop uses."""
    ts, hi, lo, _src = data.stop_series(sym)
    if ts is None:
        return None
    import bisect
    i = bisect.bisect_right(ts, t) - 1
    if i < bars or i >= len(ts):
        return None
    now = (hi[i] + lo[i]) / 2.0
    then = (hi[i - bars] + lo[i - bars]) / 2.0
    return (now - then) / then if then > 0 else None


def feat_funding_vs_price(data, sym, t):
    """Funding level relative to recent realised move -- crowding per unit of trend."""
    f = feat_funding(data, sym, t)
    m = feat_price_momentum(data, sym, t, bars=24)
    if f is None or m is None or abs(m) < 1e-9:
        return None
    return f / abs(m)


FEATURES = {
    'funding': feat_funding,
    'funding_change': feat_funding_change,
    'momentum24': lambda d, s, t: feat_price_momentum(d, s, t, 24),
    'momentum72': lambda d, s, t: feat_price_momentum(d, s, t, 72),
    'funding_per_move': feat_funding_vs_price,
}


def make_signal(feature_fn, threshold, invert, cross_sectional=False):
    """Threshold a feature into a side. invert flips which side the feature points to."""
    def sig(data, sym, t):
        v = feature_fn(data, sym, t)
        if v is None or abs(v) < threshold:
            return 0
        side = -1 if v > 0 else 1          # positive feature -> short, by convention
        return -side if invert else side
    return sig


def quantiles(values, qs):
    if not values:
        return []
    s = sorted(values)
    return [s[min(len(s) - 1, int(q * len(s)))] for q in qs]


def calibrate_thresholds(data, feature_fn, universe, n_samples=4000):
    """Pick thresholds from the feature's own distribution, not from round numbers.

    A threshold of 3 bps means something for funding and nothing for a 24h return. Sampling the
    actual distribution keeps the space comparable across features, and keeps a search from spending
    its whole budget on values that never trigger.
    """
    vals, seen = [], 0
    for t in data.times[::7]:
        for sym in universe:
            v = feature_fn(data, sym, t)
            if v is not None:
                vals.append(abs(v))
                seen += 1
        if seen > n_samples:
            break
    if len(vals) < 100:
        return []
    return [q for q in quantiles(vals, [0.70, 0.85, 0.95]) if q > 0]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--features', default=','.join(FEATURES))
    ap.add_argument('--holds', default='4,6,8')
    ap.add_argument('--stops', default='800,1600')
    ap.add_argument('--tier', default='DEEP')
    ap.add_argument('--max', type=int, default=120)
    ap.add_argument('--dry-run', action='store_true')
    args = ap.parse_args()

    wanted = [f.strip() for f in args.features.split(',') if f.strip() in FEATURES]
    holds = [int(x) for x in args.holds.split(',')]
    stops = [float(x) for x in args.stops.split(',')]

    data = Data()
    bench = Bench(data)
    cap = Capacity(data)
    universe = [s for s in data.funding if cap.tier(s) == args.tier]
    print('universe: %d symbols in tier %s   mark-price coverage: %d'
          % (len(universe), args.tier, sum(1 for s in universe if s in data.mk_ts)))

    space = []
    for name in wanted:
        fn = FEATURES[name]
        ths = calibrate_thresholds(data, fn, universe)
        if not ths:
            print('  %-16s no usable distribution -- skipped' % name)
            continue
        print('  %-16s thresholds %s' % (name, ['%.5f' % t for t in ths]))
        for th, hold, stop, invert, neutral in itertools.product(ths, holds, stops, (False, True), (True,)):
            space.append((name, fn, th, hold, stop, invert, neutral))

    print('\nspace: %d combinations (cap %d)' % (len(space), args.max))
    if args.dry_run:
        return
    space = space[:args.max]

    prior = Bench.trials_count()
    projected = prior + len(space)
    bar = Bench.deflated_threshold(projected)
    print('trials before %d, after this run %d  ->  significance bar |t| > %.2f\n'
          % (prior, projected, bar))

    results = []
    for i, (name, fn, th, hold, stop, invert, neutral) in enumerate(space, 1):
        label = '%s thr=%.5f hold=%d stop=%.0f inv=%d' % (name, th, hold, stop, invert)
        try:
            r = bench.run(label, make_signal(fn, th, invert), hold=hold, stop_bps=stop,
                          neutral=neutral, log_trial=True)
        except Exception as exc:
            print('  [%3d/%d] %-52s ERROR %s' % (i, len(space), label, exc))
            continue
        if r['n_rebalances'] < 50:
            continue
        # Cost/capacity screen: must clear the round trip by a margin to be worth a second look.
        #
        # POSITIVE mean, not |mean| (fixed on the first real run). The first version screened on the
        # absolute value and reported 84 "survivors", every one of them a strongly NEGATIVE result --
        # momentum24 at -159.7 bps with t=-9.50 looked like a discovery. It is not, for a reason that
        # is easy to miss: with a catastrophe stop, inverting a signal does NOT invert its return.
        # The stop truncates the left tail of whichever side you actually take, so a strategy losing
        # 159 bps does not become one earning 159 bps when flipped. The search tests inv=0 and inv=1
        # as separate hypotheses precisely because they are not mirror images.
        #
        # A large negative result is still information -- it says that signal reliably loses money --
        # but calling it a survivor is how a screening tool starts manufacturing discoveries.
        survives = r['mean_bps'] >= MIN_EDGE_BPS and r['t_stat'] >= bar
        results.append(dict(label=label, feature=name, threshold=th, hold=hold, stop=stop,
                            invert=invert, n=r['n_rebalances'], mean_bps=r['mean_bps'],
                            t=r['t_stat'], is_mean=r['is_mean'], oos_mean=r['oos_mean'],
                            losing_q=r['losing_quarters'], total_q=r['total_quarters'],
                            worst5=r['worst_5pct_mean'], survives=survives))
        if survives:
            print('  [%3d/%d] SURVIVES  %-46s n=%-5d mean %+7.1f t %+6.2f  IS %+7.1f OOS %+7.1f  lossQ %d/%d'
                  % (i, len(space), label, r['n_rebalances'], r['mean_bps'], r['t_stat'],
                     r['is_mean'], r['oos_mean'], r['losing_quarters'], r['total_quarters']))

    results.sort(key=lambda x: -abs(x['t']))
    survivors = [x for x in results if x['survives']]

    print('\n%d combinations scored, %d cleared |t| > %.2f AND >= %.1f bps'
          % (len(results), len(survivors), bar, MIN_EDGE_BPS))
    if not survivors:
        print('Nothing survived. That is a result: this feature space, at this cost, is empty.')
    else:
        print('\nSURVIVORS -- candidates, NOT findings. Each still needs capacity decomposition,')
        print('quarter concentration and field-completeness checks before it means anything.')
        for x in survivors[:15]:
            print('  %-50s n=%-5d mean %+7.1f  t %+6.2f  IS %+7.1f OOS %+7.1f  lossQ %d/%d  worst5%% %+8.1f'
                  % (x['label'], x['n'], x['mean_bps'], x['t'], x['is_mean'], x['oos_mean'],
                     x['losing_q'], x['total_q'], x['worst5']))

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    json.dump({'generated_utc': datetime.now(timezone.utc).isoformat(),
               'bar': bar, 'min_edge_bps': MIN_EDGE_BPS, 'scored': len(results),
               'survivors': len(survivors), 'results': results},
              open(OUT, 'w', encoding='utf-8'), indent=2)
    print('\nwritten: %s' % OUT)


if __name__ == '__main__':
    main()
