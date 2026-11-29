"""Extend the research caches BACKWARD to each symbol's listing month.

WHY THIS EXISTS
---------------
Every cache this project researches on starts on the day somebody first ran a download, not on the
day the symbol listed. Measured 2026-08-27 by reading the first row of every file:

    funding_cache        first usable row 2023-10   (113 symbols pile on that exact month)
    mark_price_cache     2023-10                    (100 symbols pile on it)
    kline_cache          2024-05                    ( 20 symbols)
    premium_index_cache  2020-09                    <- the proof the data goes back further

Those piles are start-of-download dates, not listing dates. `premium_index_cache` reaching 2020-09
proves data.binance.vision serves the same symbols years earlier, and a direct probe confirms
fundingRate / klines / markPriceKlines monthly archives exist from 2020-01 for BTCUSDT.

The consequence is not cosmetic. The account-level significance bar is an empirical 3.38 and the
incumbent scores t_NW 1.51 on ~12 quarters. t grows as sqrt(T). Doubling the sample is the cheapest
multiplier available anywhere in this system, and it is the ONLY way to see what any of these
hypotheses do in a bear market -- 2022 is absent from every number this project has ever produced.

WHAT IT DOES NOT DO
-------------------
It does not touch any row already on disk. It only PREPENDS months strictly earlier than the
earliest month a file already holds, then rewrites the file atomically. A symbol whose file already
starts at its listing month is a no-op.

THE TRAP IT IS BUILT AROUND
---------------------------
The three caches use three DIFFERENT row layouts, and two of them are not the layout Vision serves:

    mark_price_cache   openTime,open,high,low,close,vol,closeTime,...   (raw Vision kline, 12 cols)
    kline_cache        openTime,closeTime,open,high,low,close,volume    (7 cols, REORDERED)
    funding_cache      fundingTime,rate,markPrice                       (3 cols)

`bench.Data` reads mark high/low from columns 2,3 and kline high/low from columns 3,4. Writing one
layout into the other file produces a cache that parses without error and returns the open price
where the high belongs. Every writer below emits the target file's OWN layout, never Vision's.

And funding is worse: Vision's fundingRate archive is `calc_time,funding_interval_hours,
last_funding_rate` -- there is NO mark price in it, while `bench.Data._load_funding` DROPS every row
whose price is <= 0. A naive backfill would append thousands of rows that the loader silently
discards, i.e. it would look like it worked and change nothing. So funding rows are joined against
the mark bars for the same hour and a row that cannot be priced is not written at all, and is
counted and reported.

SPOT, added 2026-08-28
----------------------
The first run extended the FUTURES caches and left `spot_kline_cache` where it was, at 2023-10. That
quietly capped the one measured-but-unbuilt structure this project has: perp-spot basis carry,
+16.2 bps at t=4.77, recorded as "capital-gated, not a research question" -- it was ALSO
history-gated, for no reason, since Vision serves spot klines from 2017. BTCUSDT 4h goes 2023-10 ->
2017-08, 13,398 rows added.

Spot uses the SAME 7-column layout as `kline_cache`, so it reuses `shape_kline`; what differs is the
URL segment (`data/spot/` rather than `data/futures/um/`) and the interval, and both are arguments
rather than a forked copy of the function.

USAGE
-----
    python ops/backfill_history.py --only mark          # run FIRST, funding depends on it
    python ops/backfill_history.py --only kline
    python ops/backfill_history.py --only funding       # run AFTER mark
    python ops/backfill_history.py --only spot4h --only spot1d
    python ops/backfill_history.py --symbols 5          # verification run on 5 symbols
    python ops/backfill_history.py                      # every job, in dependency order
"""

import argparse
import csv
import datetime as dt
import io
import os
import re
import time
import zipfile
from concurrent.futures import ThreadPoolExecutor, as_completed

import sys

import requests

APEX = r"C:\APEX"
FUNDING_DIR = os.path.join(APEX, "storage", "funding_cache")
MARK_DIR = os.path.join(APEX, "storage", "mark_price_cache")
KLINE_DIR = os.path.join(APEX, "storage", "kline_cache")

MONTHLY = "https://data.binance.vision/data/futures/um/monthly"
LISTING = "https://s3-ap-northeast-1.amazonaws.com/data.binance.vision"
HEADERS = {"User-Agent": "Mozilla/5.0"}
H1 = 3600000

_session = None


def session():
    global _session
    if _session is None:
        s = requests.Session()
        s.headers.update(HEADERS)
        a = requests.adapters.HTTPAdapter(pool_connections=64, pool_maxsize=64, max_retries=3)
        s.mount("https://", a)
        _session = s
    return _session


# ---- Vision access -------------------------------------------------------------------------------

def months_available(prefix):
    """Every YYYY-MM this dataset has for this symbol, from the S3 listing.

    One request instead of blind-walking backwards until N consecutive 404s. Blind walking is what
    the deleted one-shot scripts did and it cannot distinguish 'symbol not listed yet' from 'archive
    gap', so it stops early on a gap and silently truncates the history it was written to extend.
    """
    r = session().get(LISTING, params={"delimiter": "/", "prefix": prefix}, timeout=60)
    if r.status_code != 200:
        return []
    out = set()
    for key in re.findall(r"<Key>([^<]+)</Key>", r.text):
        if key.endswith(".CHECKSUM"):
            continue
        m = re.search(r"-(\d{4}-\d{2})\.zip$", key)
        if m:
            out.add(m.group(1))
    return sorted(out)


def fetch_rows(url):
    r = session().get(url, timeout=120)
    if r.status_code != 200:
        return None
    try:
        z = zipfile.ZipFile(io.BytesIO(r.content))
    except zipfile.BadZipFile:
        return None
    name = z.namelist()[0]
    text = z.read(name).decode("utf-8", errors="ignore")
    rows = []
    for line in text.splitlines():
        if not line or line[0].isalpha():          # Vision ships a header on newer archives only
            continue
        rows.append(line.split(","))
    return rows


# ---- per-cache row shaping -----------------------------------------------------------------------

def _first_ts(path, col=0):
    """Earliest timestamp in a cache file. Reads the whole file: these are appended-to caches and
    nothing guarantees the first line is the earliest."""
    best = None
    try:
        with open(path, encoding="utf-8-sig") as f:
            for line in f:
                p = line.strip().split(",")
                if len(p) <= col:
                    continue
                try:
                    t = int(float(p[col]))
                except ValueError:
                    continue
                if t < 1000000000000:              # seconds, not ms -- some caches mix units
                    t *= 1000
                if best is None or t < best:
                    best = t
    except FileNotFoundError:
        return None
    return best


def _month_of(ts_ms):
    return dt.datetime.fromtimestamp(ts_ms / 1000, dt.timezone.utc).strftime("%Y-%m")


def _prepend(path, new_lines):
    """Write new_lines before whatever is already in the file, atomically, dropping any timestamp the
    file already holds. Never truncates in place -- a crash mid-write leaves the original intact."""
    if not new_lines:
        return 0
    existing_first = _first_ts(path)
    keep = []
    seen = set()
    for parts in new_lines:
        t = int(float(parts[0]))
        if existing_first is not None and t >= existing_first:
            continue
        if t in seen:
            continue
        seen.add(t)
        keep.append(parts)
    if not keep:
        return 0
    keep.sort(key=lambda p: int(float(p[0])))
    tmp = path + ".backfill.tmp"
    with open(tmp, "w", encoding="utf-8", newline="") as out:
        for parts in keep:
            out.write(",".join(parts) + "\n")
        if os.path.exists(path):
            with open(path, encoding="utf-8-sig") as f:
                for line in f:
                    if line.strip():
                        out.write(line if line.endswith("\n") else line + "\n")
    os.replace(tmp, path)
    return len(keep)


def shape_mark(rows):
    """mark_price_cache keeps Vision's raw 12-column kline layout verbatim."""
    out = []
    for p in rows:
        if len(p) < 6:
            continue
        try:
            int(float(p[0]))
            float(p[2])
            float(p[3])
        except ValueError:
            continue
        out.append(p[:12] if len(p) >= 12 else p)
    return out


def shape_kline(rows):
    """kline_cache is openTime,closeTime,open,high,low,close,volume -- Vision's columns REORDERED."""
    out = []
    for p in rows:
        if len(p) < 7:
            continue
        try:
            t = int(float(p[0]))
            ct = int(float(p[6]))
            o, h, l, c, v = p[1], p[2], p[3], p[4], p[5]
            float(h)
            float(l)
        except (ValueError, IndexError):
            continue
        out.append([str(t), str(ct), o, h, l, c, v])
    return out


# ---- the three jobs ------------------------------------------------------------------------------

def backfill_klines(sym, dataset, cache_dir, shaper, stop_month, segment="futures/um",
                    interval="1h"):
    """Extend one symbol's kline-shaped cache backward.

    `segment` and `interval` are arguments rather than constants because the spot cache needed the
    same operation against `data/spot/monthly/klines/{SYM}/{4h,1d}/`, and the alternative was a second
    copy of this function that would drift from it. Spot uses the SAME 7-column layout as
    `kline_cache`, so it also reuses `shape_kline` -- what differs is the URL and the file suffix,
    which is exactly what an argument is for.
    """
    path = os.path.join(cache_dir, "%s_%s.csv" % (sym, interval))
    first = _first_ts(path)
    have_month = _month_of(first) if first else "9999-99"
    base = "https://data.binance.vision/data/%s/monthly" % segment
    prefix = "data/%s/monthly/%s/%s/%s/" % (segment, dataset, sym, interval)
    months = [m for m in months_available(prefix) if m < have_month and m >= stop_month]
    if not months:
        return sym, 0, have_month, None
    added = []
    for m in months:
        rows = fetch_rows("%s/%s/%s/%s/%s-%s-%s.zip"
                          % (base, dataset, sym, interval, sym, interval, m))
        if rows:
            added.extend(shaper(rows))
    n = _prepend(path, added)
    return sym, n, have_month, months[0] if n else None


def _mark_index(sym):
    """hour -> close, from mark_price_cache, for pricing funding rows."""
    path = os.path.join(MARK_DIR, sym + "_1h.csv")
    idx = {}
    try:
        with open(path, encoding="utf-8-sig") as f:
            for line in f:
                p = line.strip().split(",")
                if len(p) < 5:
                    continue
                try:
                    idx[int(float(p[0])) // H1] = float(p[4])
                except ValueError:
                    continue
    except FileNotFoundError:
        pass
    return idx


def backfill_funding(sym, stop_month):
    """Vision's fundingRate has no price; bench.Data drops any funding row priced <= 0. So every
    backfilled row is priced from the mark bar covering its hour, and a row with no mark bar is NOT
    written -- writing it would produce a file that grew and a universe that did not."""
    path = os.path.join(FUNDING_DIR, sym + ".csv")
    first = None
    try:
        with open(path, encoding="utf-8-sig") as f:
            for row in csv.reader(f):
                if len(row) >= 8 and not row[0].strip():
                    row = row[3:]
                if not row:
                    continue
                head = row[0].strip()
                try:
                    if head and not head[0].isdigit():
                        t, px = int(float(row[1])), float(row[3])
                    else:
                        t, px = int(float(row[0])), float(row[2])
                except (ValueError, IndexError):
                    continue
                if px > 0 and (first is None or t < first):
                    first = t
    except FileNotFoundError:
        return sym, 0, "9999-99", None, 0
    have_month = _month_of(first) if first else "9999-99"
    prefix = "data/futures/um/monthly/fundingRate/%s/" % sym
    months = [m for m in months_available(prefix) if m < have_month and m >= stop_month]
    if not months:
        return sym, 0, have_month, None, 0
    mark = _mark_index(sym)
    added = []
    unpriced = 0
    for m in months:
        rows = fetch_rows("%s/fundingRate/%s/%s-fundingRate-%s.zip" % (MONTHLY, sym, sym, m))
        if not rows:
            continue
        for p in rows:
            if len(p) < 3:
                continue
            try:
                t = int(float(p[0]))
                rate = float(p[-1])
            except ValueError:
                continue
            px = mark.get(t // H1)
            if px is None or px <= 0:
                unpriced += 1
                continue
            added.append([str(t), "%.8f" % rate, "%.8f" % px])
    n = _prepend(path, added)
    return sym, n, have_month, months[0] if n else None, unpriced


# ---- driver --------------------------------------------------------------------------------------

SPOT_DIR = os.path.join(APEX, "storage", "spot_kline_cache")

JOBS = {
    "mark":    ("markPriceKlines", MARK_DIR, "_1h.csv"),
    "kline":   ("klines", KLINE_DIR, "_1h.csv"),
    "funding": (None, FUNDING_DIR, ".csv"),
    # SPOT, added 2026-08-28. The 2026-08-27 backfill extended the FUTURES caches to 2020Q1 and left
    # spot where it was, which quietly capped the one measured-but-unbuilt structure this project
    # has: perp-spot basis carry, +16.2 bps at t=4.77, recorded as "capital-gated, not a research
    # question". It is now also history-gated for no reason -- Vision serves spot klines back to
    # 2018. Two intervals live in this cache and both are extended.
    "spot4h":  ("klines", SPOT_DIR, "_4h.csv"),
    "spot1d":  ("klines", SPOT_DIR, "_1d.csv"),
}
SPOT_JOBS = {"spot4h": "4h", "spot1d": "1d"}


def symbols_for(job, limit=None):
    _, d, suffix = JOBS[job]
    names = sorted(fn[: -len(suffix)] for fn in os.listdir(d) if fn.endswith(suffix))
    if job == "funding":
        # A funding row can only be priced where a mark bar exists, so the funding universe is the
        # symbols mark actually covers. Anything else would run 60 requests to write nothing.
        have_mark = set(fn[:-7] for fn in os.listdir(MARK_DIR) if fn.endswith("_1h.csv"))
        names = [s for s in names if s in have_mark]
    return names[:limit] if limit else names


def run(job, limit, workers, stop_month):
    syms = symbols_for(job, limit)
    print("== %s: %d symbols, stop-month %s" % (job, len(syms), stop_month), flush=True)
    t0 = time.time()
    total_rows = 0
    extended = 0
    unpriced_total = 0
    done = 0
    with ThreadPoolExecutor(max_workers=workers) as ex:
        if job == "funding":
            futs = dict((ex.submit(backfill_funding, s, stop_month), s) for s in syms)
        else:
            dataset, cache_dir, _ = JOBS[job]
            shaper = shape_mark if job == "mark" else shape_kline
            segment = "spot" if job in SPOT_JOBS else "futures/um"
            interval = SPOT_JOBS.get(job, "1h")
            futs = dict((ex.submit(backfill_klines, s, dataset, cache_dir, shaper, stop_month,
                                   segment, interval), s)
                        for s in syms)
        for fut in as_completed(futs):
            sym = futs[fut]
            done += 1
            try:
                res = fut.result()
            except Exception as exc:
                print("  %-18s FAILED %s" % (sym, exc), flush=True)
                continue
            if job == "funding":
                s, n, had, newest, unpriced = res
                unpriced_total += unpriced
            else:
                s, n, had, newest = res
            total_rows += n
            if n:
                extended += 1
                print("  %-18s +%-8d %s -> %s" % (s, n, had, newest), flush=True)
            if done % 100 == 0:
                print("  ... %d/%d, %d rows so far, %.0fs" % (done, len(syms), total_rows,
                                                              time.time() - t0), flush=True)
    print("== %s DONE: %d/%d symbols extended, %d rows, %.0fs"
          % (job, extended, len(syms), total_rows, time.time() - t0), flush=True)
    if job == "funding":
        print("   funding rows discarded for having no mark bar to price them: %d" % unpriced_total,
              flush=True)
    return extended, total_rows


def main():
    # Redirected to a file, Windows gives stdout the cp1252 codepage, and one Binance symbol whose
    # name is not encodable there killed the whole run mid-job with a UnicodeEncodeError -- after
    # 'mark' had finished, so the log ended on a traceback and 'funding' never started at all. A
    # download job must not be able to die of its own progress message.
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", choices=list(JOBS), action="append")
    ap.add_argument("--symbols", type=int, default=None)
    ap.add_argument("--workers", type=int, default=12)
    ap.add_argument("--stop-month", default="2019-01")
    a = ap.parse_args()
    jobs = a.only or ["mark", "kline", "funding", "spot4h", "spot1d"]
    # order matters: funding prices itself off the mark bars, so mark must precede it.
    for job in jobs:
        run(job, a.symbols, a.workers, a.stop_month)


if __name__ == "__main__":
    main()
