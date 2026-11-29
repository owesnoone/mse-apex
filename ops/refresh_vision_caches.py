"""Incremental refresh of the two research caches nothing else writes.

WHY THIS EXISTS
---------------
storage/binance_oi_cache and storage/premium_index_cache had NO writer at all.
They were filled once by hand-run scripts (download_oi_rest.py, with a hardcoded
end="2026-08-06", and scratch/download_vision_fast.py) and those scripts are gone --
scratch/ was removed in the 2026-08-11 demolition and download_oi_rest.py is deleted
in the working tree. The architecture guide still points at both.

Measured 2026-08-13 by CONTENT, not mtime (mtime lies -- see the memory note
"scheduled_refresh_can_silently_vanish"):

    funding_cache        median content age    8.2 h   <- alive, refreshed by ops/run_data_refresh.ps1
    binance_oi_cache     median content age  184.3 h   <- frozen, min == median: every file stopped at once
    premium_index_cache  median content age  305.2 h   <- frozen, min == max: all 570 files stopped in one instant

A cache whose files all stop at the same instant did not go stale gradually. Its
writer died. This script is the replacement, and unlike its predecessors it is
INCREMENTAL and takes no hardcoded dates: each symbol resumes from the last
timestamp already on disk.

THE TRAP THIS SCRIPT IS BUILT AROUND
------------------------------------
storage/binance_oi_cache holds FOUR incompatible column layouts across its 605
files (278 / 195 / 100 / 32). This is the same defect class that cost the funding
cache 513 of 605 symbols silently, because a parser assumed one layout inside a
bare except. The bench survives it only by parsing OI by column NAME.

So this script never appends by position. For every file it re-reads that file's
OWN header and emits values in that file's OWN column order, mapping from the
Vision raw names. A file whose header cannot be mapped is SKIPPED and reported --
never written to on a guess.

SOURCE
------
data.binance.vision -- Binance's own free, unthrottled, public S3 archive. No
credentials are involved, which is why this lives in Python rather than behind the
signed C# operator path.

    OI      data/futures/um/daily/metrics/{SYM}/{SYM}-metrics-{YYYY-MM-DD}.zip
    premium data/futures/um/daily/premiumIndexKlines/{SYM}/1h/{SYM}-1h-{YYYY-MM-DD}.zip

USAGE
-----
    python ops/refresh_vision_caches.py                 # both datasets, every symbol on disk
    python ops/refresh_vision_caches.py --only oi       # one dataset
    python ops/refresh_vision_caches.py --symbols 5     # first N symbols, for verification
    python ops/refresh_vision_caches.py --max-days 30   # cap the per-symbol catch-up
"""

import argparse
import csv
import datetime as dt
import io
import os
import sys
import zipfile
from concurrent.futures import ThreadPoolExecutor, as_completed

import requests

APEX = r"C:\APEX"
OI_DIR = os.path.join(APEX, "storage", "binance_oi_cache")
PREMIUM_DIR = os.path.join(APEX, "storage", "premium_index_cache")
BASE = "https://data.binance.vision/data/futures/um/daily"
HEADERS = {"User-Agent": "Mozilla/5.0"}

# Vision's raw metrics column -> the normalised name used inside binance_oi_cache.
# Straight from the architecture guide's "Schema Normalization Standard" table.
OI_RENAME = {
    "create_time": "timestamp_ms",
    "symbol": "symbol",
    "sum_open_interest": "sumOpenInterest",
    "sum_open_interest_value": "sumOpenInterestValue",
    "sum_toptrader_long_short_ratio": "topTraderLongShortRatio_position",
    "count_toptrader_long_short_ratio": "topTraderLongShortRatio_account",
    "count_long_short_ratio": "globalLongShortRatio_account",
    "sum_taker_long_short_vol_ratio": "takerBuySellVolRatio",
}


def _session():
    s = requests.Session()
    a = requests.adapters.HTTPAdapter(pool_connections=32, pool_maxsize=32)
    s.mount("https://", a)
    s.headers.update(HEADERS)
    return s


def _fetch_zip_csv(sess, url):
    """Return the archive's CSV lines, or None if Vision has no file for that day.

    404 is the normal, expected answer for a day a symbol did not trade, or for
    today before the archive lands -- it is not an error and must not abort a run.
    """
    r = sess.get(url, timeout=30)
    if r.status_code == 404:
        return None
    r.raise_for_status()
    z = zipfile.ZipFile(io.BytesIO(r.content))
    return z.read(z.namelist()[0]).decode("utf-8").splitlines()


def _last_ts_seconds(path, ts_index, skip_header):
    """Last timestamp in a cache file, in SECONDS.

    binance_oi_cache stores epoch SECONDS under a column literally named
    timestamp_ms, while premium_index_cache stores real milliseconds. Both appear
    in the wild, so normalise per row exactly the way bench.py does rather than
    trusting the column name.
    """
    last = None
    try:
        with open(path, encoding="utf-8-sig") as fh:
            for i, row in enumerate(csv.reader(fh)):
                if skip_header and i == 0:
                    continue
                if not row or len(row) <= ts_index:
                    continue
                v = row[ts_index].strip()
                if not v or not v[0].isdigit():
                    continue
                try:
                    f = float(v)
                except ValueError:
                    continue
                if f > 1e11:      # milliseconds
                    f /= 1000.0
                last = f
    except OSError:
        return None
    return last


def _days_to_fetch(last_ts_sec, max_days):
    """Whole UTC days from the day after the last row through yesterday.

    Today is deliberately excluded: Vision publishes a day's archive after that
    day closes, so asking for today returns 404 every time and only wastes calls.
    """
    yesterday = dt.datetime.now(dt.timezone.utc).date() - dt.timedelta(days=1)
    if last_ts_sec is None:
        start = yesterday - dt.timedelta(days=max_days - 1)
    else:
        start = dt.datetime.fromtimestamp(last_ts_sec, dt.timezone.utc).date()
    days = []
    d = start
    while d <= yesterday and len(days) < max_days:
        days.append(d)
        d += dt.timedelta(days=1)
    return days


# ---------------------------------------------------------------- open interest

def refresh_oi_symbol(sess, symbol, path, max_days):
    with open(path, encoding="utf-8-sig") as fh:
        header = fh.readline().rstrip("\r\n")
    cols = [c.strip() for c in header.split(",")]
    if "timestamp_ms" not in cols:
        return symbol, 0, "header has no timestamp_ms -- skipped, not guessed"
    ts_index = cols.index("timestamp_ms")

    last = _last_ts_seconds(path, ts_index, skip_header=True)
    days = _days_to_fetch(last, max_days)
    if not days:
        return symbol, 0, None

    seen = set()
    if last is not None:
        seen.add(int(last))

    out = []
    for day in days:
        url = "%s/metrics/%s/%s-metrics-%s.zip" % (BASE, symbol, symbol, day.isoformat())
        try:
            lines = _fetch_zip_csv(sess, url)
        except Exception as exc:
            return symbol, len(out), "fetch failed on %s: %s" % (day, exc)
        if not lines or len(lines) < 2:
            continue
        raw_cols = [c.strip() for c in lines[0].split(",")]
        for line in lines[1:]:
            parts = line.split(",")
            if len(parts) != len(raw_cols):
                continue
            raw = dict(zip(raw_cols, parts))
            # create_time is a UTC datetime string, not an epoch -- convert once here.
            try:
                ts = int(dt.datetime.strptime(raw["create_time"], "%Y-%m-%d %H:%M:%S")
                         .replace(tzinfo=dt.timezone.utc).timestamp())
            except (KeyError, ValueError):
                continue
            # STRICTLY after the last row already on disk. The day window starts on the
            # last row's own day (a day is usually only partly present), so without this
            # every refresh re-appends that day's earlier rows -- caught on the first
            # verification run as 23 duplicates per premium file that had none before.
            if last is not None and ts <= last:
                continue
            if ts in seen:
                continue
            seen.add(ts)
            mapped = {}
            for rk, rv in raw.items():
                nk = OI_RENAME.get(rk)
                if nk:
                    mapped[nk] = rv
            mapped["timestamp_ms"] = str(ts)
            mapped["symbol"] = symbol
            # Emit in THIS file's column order. A column this file has but Vision
            # does not supply (e.g. CMCCirculatingSupply) stays empty, which is
            # exactly how the existing rows carry it.
            out.append([mapped.get(c, "") for c in cols])

    if not out:
        return symbol, 0, None
    out.sort(key=lambda r: int(r[ts_index]))
    with open(path, "a", encoding="utf-8", newline="") as fh:
        csv.writer(fh).writerows(out)
    return symbol, len(out), None


# --------------------------------------------------------------------- premium

def refresh_premium_symbol(sess, symbol, path, max_days):
    """premium_index_cache is HEADERLESS 12-column kline rows, appended positionally.

    Unlike the OI cache this layout is uniform, and the Vision archive's own column
    order already matches it, so the raw rows go in untouched.
    """
    last = _last_ts_seconds(path, 0, skip_header=False)
    days = _days_to_fetch(last, max_days)
    if not days:
        return symbol, 0, None

    seen = set()
    if last is not None:
        seen.add(int(last * 1000))

    out = []
    for day in days:
        url = "%s/premiumIndexKlines/%s/1h/%s-1h-%s.zip" % (BASE, symbol, symbol, day.isoformat())
        try:
            lines = _fetch_zip_csv(sess, url)
        except Exception as exc:
            return symbol, len(out), "fetch failed on %s: %s" % (day, exc)
        if not lines:
            continue
        for line in lines:
            parts = line.split(",")
            if len(parts) != 12 or not parts[0].strip() or not parts[0].strip()[0].isdigit():
                continue  # skips the archive's own header row too
            ts = int(float(parts[0]))
            if last is not None and ts <= int(last * 1000):
                continue  # see the matching guard in refresh_oi_symbol
            if ts in seen:
                continue
            seen.add(ts)
            out.append(parts)

    if not out:
        return symbol, 0, None
    out.sort(key=lambda r: int(float(r[0])))
    with open(path, "a", encoding="utf-8", newline="") as fh:
        csv.writer(fh).writerows(out)
    return symbol, len(out), None


# ------------------------------------------------------------------------ main

def run(dataset, directory, worker, limit, max_days, threads):
    files = sorted(f for f in os.listdir(directory) if f.endswith(".csv"))
    if limit:
        files = files[:limit]
    print("%s: %d file(s)" % (dataset, len(files)), flush=True)

    sess = _session()
    total_rows = 0
    touched = 0
    problems = []
    done = 0
    with ThreadPoolExecutor(max_workers=threads) as ex:
        futs = {}
        for f in files:
            symbol = f.rsplit("_", 1)[0]
            futs[ex.submit(worker, sess, symbol, os.path.join(directory, f), max_days)] = symbol
        for fut in as_completed(futs):
            done += 1
            try:
                symbol, n, err = fut.result()
            except Exception as exc:
                problems.append("%s: %s" % (futs[fut], exc))
                continue
            total_rows += n
            if n:
                touched += 1
            if err:
                problems.append("%s: %s" % (symbol, err))
            if done % 50 == 0:
                print("  %d/%d  +%d rows" % (done, len(files), total_rows), flush=True)

    print("%s DONE: +%d rows across %d file(s); %d problem(s)"
          % (dataset, total_rows, touched, len(problems)), flush=True)
    for p in problems[:20]:
        print("   ! " + p, flush=True)
    return total_rows, problems


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", choices=["oi", "premium"], help="refresh just one dataset")
    ap.add_argument("--symbols", type=int, default=0, help="limit to the first N files (verification runs)")
    ap.add_argument("--max-days", type=int, default=45, help="cap the per-symbol catch-up window")
    ap.add_argument("--threads", type=int, default=16)
    args = ap.parse_args()

    jobs = []
    if args.only in (None, "oi"):
        jobs.append(("binance_oi_cache", OI_DIR, refresh_oi_symbol))
    if args.only in (None, "premium"):
        jobs.append(("premium_index_cache", PREMIUM_DIR, refresh_premium_symbol))

    for name, directory, worker in jobs:
        if not os.path.isdir(directory):
            print("%s: directory missing -- nothing to refresh" % name)
            continue
        run(name, directory, worker, args.symbols, args.max_days, args.threads)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()
