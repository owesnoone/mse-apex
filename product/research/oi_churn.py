"""Open-interest movement that 8-hourly sampling cannot see.

WHY THIS EXISTS. `MetricsData` downsamples `binance_oi_cache` to the 8h funding grid at load, keeping
the last observation in each bucket. Its docstring argues that this "loses nothing rather than
approximating", and for a LEVEL query that is exactly right — a bisect to the last observation at or
before t returns the same number either way. It ends by saying: *"If a future hypothesis genuinely
needs 5-minute positioning, pass resolution_ms=HOUR (or less) and it will be there."*

Nothing ever did. All ~3,681 positioning hypotheses in the trials ledger were screened on 8h samples,
and every one of them asks about a LEVEL or a difference of levels. The shape of the path between two
stamps has never been a question this project could pose.

TWO MEASUREMENTS BEFORE WRITING ANY FEATURE, because an axis that cannot contain signal is not worth
a trial:

  * The native interval is **300 seconds**, not the 900 the loader's docstring states. The discard is
    95 of every 96 observations, not 31 of 32. (Measured across a 40-symbol sample, 2026-08-23.)
  * Within-8h-bucket OI range is **1.99x** the 8h-to-8h step the bench can see. Two thirds of OI
    movement happens inside a bucket and is invisible.

So the axis is not empty. That is a licence to spend ONE trial, not evidence of an edge.

WHAT IS COMPUTED. Per symbol per 8h bucket, from the raw 5-minute rows:

  oi_churn   (max - min) / mean over the bucket — how far OI travelled inside the window
  oi_revert  |last - first| / (max - min)       — how much of that travel it kept, 0..1.
                                                   Low means OI surged and came back; a build that
                                                   unwound is a different event from a build that
                                                   held, and at 8h they are the same number.

Both are DIMENSIONLESS, deliberately: a raw OI value ranks market cap, which is the trap the price
level already fell into in `build_feature_space`.

THE FIRST VERSION OF THIS FILE HAD LOOK-AHEAD, and it is recorded here rather than quietly fixed
because the shape of the mistake is the useful part.

Each bucket was stored under its START timestamp, `k * H8`. Every other source in this bench is read
with `bisect_right(times, t) - 1` -- the last observation at or before t -- and for a series of
OBSERVATION timestamps that is correct. For a series of BUCKET STARTS it is not: the bucket labelled
16:00 holds the OI path from 16:00 to 00:00, so a query at 16:00 returned a feature built from the
following eight hours, and the trade was then entered at 16:00.

The screen reported `oi_churn_pct_change_1` at **t = 28.10**, spread +57.2 bps, 11 of 11 quarters,
correlation +0.03 with the live edge. Every one of the sixteen features "survived every cheap check".
The live edge itself scores t 3.37 on the same screen. **A candidate eight times the incumbent is a
broken instrument, not a discovery** -- the same rule that caught a mean forward return of -202 bps
against a ledger reading -10.5 the day before.

Fixed by labelling each bucket with its END, `(k + 1) * H8`, so a bisect at t returns only buckets
that had finished by t. The cache key carries a version so the poisoned cache cannot be served.

Parsed by header name, never by position — `binance_oi_cache` holds four incompatible layouts with
differing column order, column count AND epoch unit, and positional parsing has already cost this
project two caches.
"""
from __future__ import annotations

import csv
import glob
import io
import os
import pickle
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bench import APEX, H8, METRICS_DIR  # noqa: E402

CACHE = os.path.join(APEX, 'storage', 'research', 'oi_churn_cache.pkl')
MIN_PER_BUCKET = 8           # of a possible 96; below this the bucket is too sparse to describe a path
MIN_BUCKETS = 200            # a symbol with less history than this cannot support a screen


def _dir_key():
    names = sorted(os.path.basename(p) for p in glob.glob(os.path.join(METRICS_DIR, '*.csv')))
    newest = max((os.path.getmtime(os.path.join(METRICS_DIR, n)) for n in names), default=0.0)
    return (len(names), round(newest, 3), MIN_PER_BUCKET, MIN_BUCKETS, 3)


class OiChurn:
    """{symbol: (bucket_END_ms_sorted, {'oi_churn': [...], 'oi_revert': [...]})}

    END, not start. A label that disagrees with the data behind it is what caused the look-ahead.
    """

    def __init__(self, use_cache: bool = True):
        self.series: dict = {}
        self.files_seen = 0
        if use_cache and self._load():
            return
        self._build()
        if use_cache:
            self._save()

    # -- cache, keyed on the directory so a refresh rebuilds rather than silently serving stale ----
    def _load(self) -> bool:
        if not os.path.exists(CACHE):
            return False
        try:
            with open(CACHE, 'rb') as f:
                blob = pickle.load(f)
            if blob.get('key') != _dir_key():
                return False
            self.series = blob['series']
            self.files_seen = blob.get('files_seen', 0)
            return True
        except Exception:
            return False

    def _save(self) -> None:
        try:
            os.makedirs(os.path.dirname(CACHE), exist_ok=True)
            with open(CACHE, 'wb') as f:
                pickle.dump({'key': _dir_key(), 'series': self.series,
                             'files_seen': self.files_seen}, f, protocol=2)
        except Exception:
            pass

    def _build(self) -> None:
        for path in sorted(glob.glob(os.path.join(METRICS_DIR, '*.csv'))):
            sym = os.path.basename(path).split('_')[0]
            self.files_seen += 1
            try:
                buckets = self._read(path)
            except Exception:
                continue
            if len(buckets) < MIN_BUCKETS:
                continue
            keys = sorted(buckets)
            churn, revert = [], []
            for k in keys:
                lo, hi, first, last, n = buckets[k]
                mean = (hi + lo) / 2.0
                span = hi - lo
                churn.append(span / mean if mean > 0 else 0.0)
                revert.append(abs(last - first) / span if span > 0 else 0.0)
            # LABELLED BY BUCKET END, NOT START -- and the first version got this wrong in the
            # direction that manufactures an edge. See the LOOK-AHEAD note in the module docstring.
            self.series[sym] = ([(k + 1) * H8 for k in keys],
                                {'oi_churn': churn, 'oi_revert': revert})

    @staticmethod
    def _read(path: str) -> dict:
        with io.open(path, encoding='utf-8-sig', errors='replace') as f:
            rd = csv.reader(f)
            hdr = next(rd, None)
            if not hdr:
                return {}
            low = [h.strip().lower() for h in hdr]
            if 'sumopeninterestvalue' not in low:
                return {}
            vi = low.index('sumopeninterestvalue')
            ti = next((i for i, h in enumerate(low)
                       if 'timestamp' in h or h in ('create_time', 'time')), None)
            if ti is None:
                return {}
            buckets: dict = {}
            for r in rd:
                if len(r) <= vi or len(r) <= ti:
                    continue
                try:
                    t = float(r[ti])
                    v = float(r[vi])
                except ValueError:
                    continue
                if v <= 0:
                    continue
                # Four layouts, two epoch units. Normalise to ms.
                if t > 1e12:
                    pass
                elif t > 1e9:
                    t *= 1000.0
                else:
                    continue
                k = int(t // H8)
                b = buckets.get(k)
                if b is None:
                    buckets[k] = [v, v, v, v, 1]
                else:
                    if v < b[0]:
                        b[0] = v
                    if v > b[1]:
                        b[1] = v
                    b[3] = v
                    b[4] += 1
        return {k: tuple(b) for k, b in buckets.items() if b[4] >= MIN_PER_BUCKET}

    # -- query, matching how every other source is read: last observation at or before t ------------
    def value(self, sym: str, field: str, t: int):
        s = self.series.get(sym)
        if not s:
            return None
        times, cols = s
        col = cols.get(field)
        if not col:
            return None
        import bisect
        i = bisect.bisect_right(times, t) - 1
        if i < 0 or i >= len(col):
            return None
        return col[i]


if __name__ == '__main__':
    import statistics
    c = OiChurn()
    print('files seen %d   symbols with usable buckets %d' % (c.files_seen, len(c.series)))
    if c.series:
        n = [len(v[0]) for v in c.series.values()]
        n.sort()
        print('buckets per symbol   p10 %d  median %d  max %d' % (n[len(n) // 10], statistics.median(n), n[-1]))
        ch = [x for v in c.series.values() for x in v[1]['oi_churn'][:200]]
        rv = [x for v in c.series.values() for x in v[1]['oi_revert'][:200]]
        print('oi_churn   median %.4f  p90 %.4f' % (statistics.median(ch), sorted(ch)[int(.9 * len(ch))]))
        print('oi_revert  median %.4f  p90 %.4f' % (statistics.median(rv), sorted(rv)[int(.9 * len(rv))]))
