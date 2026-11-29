"""Daily integrity check on the historical caches. Exits non-zero when something is wrong.

THE CHECK THAT MATTERS. On 2026-08-06 storage/funding_cache held three incompatible layouts and the
bench loader silently kept 92 of 605 symbols -- no error, no warning, no missing-data line anywhere.
Every research number for an unknown period was computed on 15% of the universe and looked entirely
normal. It was found only because merging two modules forced a re-run of a known result and the
result disagreed.

So the headline check here is not "are the files well formed". It is LOADER vs DISK: how many symbols
does the code that consumes this data actually end up with, against how many files are sitting there.
A cache can be perfectly formed and still be invisible to its reader.

The rest -- uniform shape, ascending timestamps, no duplicate timestamps, plausible depth -- catches
the cheaper failures before they reach that stage.

Usage:
    python validate_data_caches.py            # human output, exit 1 on FAIL
    python validate_data_caches.py --json     # machine output
"""
from __future__ import annotations

import glob
import json
import os
import statistics
import sys
from collections import Counter
from datetime import datetime, timezone

APEX = r'C:\APEX'
REPORT = os.path.join(APEX, 'storage', 'research', 'data_cache_validation.json')

# name, glob, timestamp column, expected epoch unit, sample cap (None = all)
CACHES = [
    ('funding_cache', '*.csv', 0, 'ms', None),
    ('bybit_funding_cache', '*.csv', 0, 'ms', None),
    ('okx_funding_cache', '*.csv', 0, 'ms', None),
    ('kline_cache', '*_1h.csv', 0, 'ms', 250),
    ('spot_kline_cache', '*.csv', 0, 'ms', 250),
    ('bybit_kline_cache', '*_4h.csv', 0, 'ms', 250),
    ('mark_price_cache', '*_1h.csv', 0, 'ms', 250),
]

MS_LO, MS_HI = 1_000_000_000_000, 4_000_000_000_000


def check_cache(name, pattern, ts_col, unit, cap):
    d = os.path.join(APEX, 'storage', name)
    files = sorted(glob.glob(os.path.join(d, pattern)))
    res = {'name': name, 'files': len(files), 'problems': [], 'status': 'PASS'}
    if not files:
        res['status'] = 'ABSENT'
        return res

    sample = files if cap is None else files[:cap]
    shapes, depths, rows_per_file = Counter(), [], []
    empty = unordered = duped = bad_ts = 0

    for f in sample:
        times, ncols = [], Counter()
        with open(f, encoding='utf-8-sig') as fh:
            for line in fh:
                p = line.rstrip('\n').split(',')
                if len(p) <= ts_col:
                    continue
                try:
                    t = int(float(p[ts_col]))
                except ValueError:
                    ncols['nonnumeric:%d' % len(p)] += 1
                    continue
                times.append(t)
                ncols['numeric:%d' % len(p)] += 1
        if not times:
            empty += 1
            continue
        rows_per_file.append(len(times))
        shapes[ncols.most_common(1)[0][0]] += 1
        if times != sorted(times):
            unordered += 1
        if len(set(times)) != len(times):
            duped += 1
        if unit == 'ms' and not (MS_LO <= min(times) <= MS_HI):
            bad_ts += 1
        depths.append((max(times) - min(times)) / 86400000.0)

    res['sampled'] = len(sample)
    res['shapes'] = dict(shapes)
    res['empty_files'] = empty
    res['median_rows'] = int(statistics.median(rows_per_file)) if rows_per_file else 0
    res['median_depth_days'] = int(statistics.median(depths)) if depths else 0

    if empty:
        res['problems'].append('%d empty files' % empty)
    if unordered:
        res['problems'].append('%d files not ascending by timestamp' % unordered)
    if duped:
        res['problems'].append('%d files with duplicate timestamps' % duped)
    if bad_ts:
        res['problems'].append('%d files whose timestamps are outside the plausible ms range '
                               '(seconds instead of milliseconds?)' % bad_ts)
    if len(shapes) > 1:
        res['problems'].append('MIXED LAYOUTS: %s -- a consumer written for one shape will silently '
                               'drop the others' % dict(shapes))
    if res['problems']:
        res['status'] = 'FAIL'
    return res


def check_loader_vs_disk():
    """The check that would have caught the 513: what the CONSUMER gets, not what is on disk."""
    sys.path.insert(0, os.path.join(APEX, 'product', 'research'))
    out = {'name': 'loader_vs_disk', 'problems': [], 'status': 'PASS'}
    try:
        from bench import Data, FUNDING_DIR   # noqa: E402
        d = Data(load_klines=True)
        on_disk = len([f for f in os.listdir(FUNDING_DIR) if f.endswith('.csv')])
        loaded = len(d.funding)
        out.update({
            'funding_files_on_disk': on_disk,
            'funding_symbols_loaded': loaded,
            'dropped': on_disk - loaded,
            'dropped_pct': round((on_disk - loaded) / on_disk * 100, 1) if on_disk else 0,
            'symbols_with_last_price_klines': len(d.kl_ts),
            'symbols_with_mark_price_klines': len(d.mk_ts),
        })
        if on_disk and (on_disk - loaded) > 0.05 * on_disk:
            out['problems'].append(
                'loader keeps %d of %d funding symbols (%.1f%% dropped). This is the failure that '
                'silently shrank the universe to 92 and made every result answer a different '
                'question.' % (loaded, on_disk, out['dropped_pct']))
        if d.kl_ts and not d.mk_ts:
            out['problems'].append('no mark-price bars loaded: stop detection is entirely on '
                                   'last price, which is not the series the exchange stops on')
    except Exception as exc:
        out['problems'].append('loader raised: %s: %s' % (type(exc).__name__, exc))
    if out['problems']:
        out['status'] = 'FAIL'
    return out


def main():
    as_json = '--json' in sys.argv
    results = [check_cache(*c) for c in CACHES]
    results.append(check_loader_vs_disk())

    failed = [r for r in results if r['status'] == 'FAIL']
    report = {
        'generated_utc': datetime.now(timezone.utc).isoformat(),
        'overall': 'FAIL' if failed else 'PASS',
        'failing': [r['name'] for r in failed],
        'caches': results,
    }
    os.makedirs(os.path.dirname(REPORT), exist_ok=True)
    with open(REPORT, 'w', encoding='utf-8') as f:
        json.dump(report, f, indent=2)

    if as_json:
        print(json.dumps(report, indent=2))
        return 1 if failed else 0

    print('=== DATA CACHE VALIDATION ===  overall %s' % report['overall'])
    for r in results:
        if r['name'] == 'loader_vs_disk':
            continue
        print('\n%-22s %-6s files=%-5s median rows=%-7s depth=%sd'
              % (r['name'], r['status'], r.get('files', 0), r.get('median_rows', 0),
                 r.get('median_depth_days', 0)))
        for p in r['problems']:
            print('    ! ' + p)

    lv = results[-1]
    print('\n%-22s %s' % ('LOADER vs DISK', lv['status']))
    if 'funding_symbols_loaded' in lv:
        print('    funding: %d of %d files load (%s%% dropped)'
              % (lv['funding_symbols_loaded'], lv['funding_files_on_disk'], lv['dropped_pct']))
        print('    klines: %d last-price, %d mark-price'
              % (lv['symbols_with_last_price_klines'], lv['symbols_with_mark_price_klines']))
    for p in lv['problems']:
        print('    ! ' + p)

    print('\nreport: %s' % REPORT)
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
