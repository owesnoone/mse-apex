"""Ingest Binance Vision microstructure archives into compact hourly feature series.

WHY A SECOND SCRIPT
-------------------
`ops/refresh_vision_caches.py` keeps two existing caches current and appends rows in the layout
those caches already use. This one is a different job: it ingests datasets APEX has NEVER held, and
it does not store what it downloads.

WHY IT AGGREGATES AT INGEST
---------------------------
aggTrades is ~624,000 rows per symbol per day (BTCUSDT) and 4-8 MB compressed; bookDepth is ~34,500
rows per symbol per day. Stored raw, the tradeable universe over a year is tens of terabytes and
unreadable in practice. There is already a warning in this repo about exactly that failure mode:
storage/binance_oi_cache is 8.9 GB of 5-minute rows that every research script re-parsed for 272
seconds until it was downsampled at load, and it still costs 511 s to rebuild.

Every consumer queries these on an 8h funding grid via bisect. Sub-hourly resolution is invisible to
every question the bench can currently ask. So this downsamples to HOURLY at ingest and keeps only
derived features -- roughly 4,000 rows per symbol-year instead of 200 million.

WHAT IT DERIVES
---------------
bookDepth  ->  storage/book_depth_cache/{SYMBOL}_1h.csv
    ts_sec, depth_imb_1pct, depth_imb_5pct, bid_notional_1pct, ask_notional_1pct, total_notional_5pct
    Vision gives notional resting within N% of mid, per side (negative percentage = bid side).
    Imbalance is (bid - ask) / (bid + ask), so it is scale-free and sign-carrying: positive means
    more resting bid. total_notional is the market-impact quantity the capacity model in
    portfolio_sim currently refuses to estimate -- see the comment there.

aggTrades  ->  storage/agg_trade_cache/{SYMBOL}_1h.csv
    ts_sec, ofi, trade_count, buy_notional, sell_notional, mean_trade_usd, large_share
    is_buyer_maker=false means the BUYER lifted the offer, i.e. an aggressive buy. ofi is
    (aggressive buy - aggressive sell) / total, the standard order-flow imbalance. large_share is
    the notional fraction in trades above that hour's 90th percentile size.

Both are NEW SOURCES in the sense edge_engine means it: they are not recombinations of the hourly
price/funding/positioning aggregates that the 1396 logged trials already exhausted.

USAGE
-----
    python ops/ingest_microstructure.py --dataset depth  --days 365
    python ops/ingest_microstructure.py --dataset trades --days 180 --symbols 40
    python ops/ingest_microstructure.py --dataset depth --symbols 2 --days 3   # verification run
"""

import argparse
import csv
import datetime as dt
import io
import os
import statistics
import sys
import zipfile
from concurrent.futures import ThreadPoolExecutor, as_completed

import requests

APEX = r"C:\APEX"
BASE = "https://data.binance.vision/data/futures/um/daily"
HEADERS = {"User-Agent": "Mozilla/5.0"}
DEPTH_DIR = os.path.join(APEX, "storage", "book_depth_cache")
TRADE_DIR = os.path.join(APEX, "storage", "agg_trade_cache")

DEPTH_HEADER = ["ts_sec", "depth_imb_1pct", "depth_imb_5pct",
                "bid_notional_1pct", "ask_notional_1pct", "total_notional_5pct"]
TRADE_HEADER = ["ts_sec", "ofi", "trade_count", "buy_notional", "sell_notional",
                "mean_trade_usd", "large_share"]

HOUR = 3600


def _session():
    s = requests.Session()
    s.mount("https://", requests.adapters.HTTPAdapter(pool_connections=24, pool_maxsize=24))
    s.headers.update(HEADERS)
    return s


def _fetch(sess, url):
    """Archive lines, or None when Vision has no file for that symbol-day (normal, not an error)."""
    r = sess.get(url, timeout=120)
    if r.status_code == 404:
        return None
    r.raise_for_status()
    z = zipfile.ZipFile(io.BytesIO(r.content))
    return z.read(z.namelist()[0]).decode("utf-8").splitlines()


def _span(path):
    """(first_ts, last_ts) already on disk, or (None, None). One pass, both ends."""
    if not os.path.exists(path):
        return None, None
    # MIN and MAX by VALUE, never by position. A backward fill appends OLDER rows at the end of the
    # file, so "first line" and "last line" stop meaning "earliest" and "latest" the moment this
    # script extends a cache backwards -- and the next run would then resume from the wrong end.
    # The loader (bench.HourlyFeatureData) sorts on read for the same reason.
    lo = hi = None
    try:
        with open(path, encoding="utf-8-sig") as fh:
            for i, row in enumerate(csv.reader(fh)):
                if i == 0 or not row:
                    continue
                v = row[0].strip()
                if v and v[0].isdigit():
                    f = float(v)
                    lo = f if lo is None or f < lo else lo
                    hi = f if hi is None or f > hi else hi
    except OSError:
        return None, None
    return lo, hi


def _days(first_ts, last_ts, max_days):
    """Days missing on BOTH ends of what is on disk.

    Forward-only resumption was the first version and it was wrong in a way that hides: a symbol
    seeded by a short verification run (BTCUSDT and ETHUSDT, 3 days each) could never deepen, because
    resumption started the day AFTER the last row and the target start was never revisited. They sat
    at 72 rows against a median 8,736 while the run reported success and zero problems -- and they are
    the two most liquid symbols in the universe, so a search over that cache would have been quietly
    blind exactly where it should be sharpest.

    Days are whole here, so neither end can produce the partial-day duplicate that bit
    refresh_vision_caches.py: a day is either wholly present or wholly absent.
    """
    yesterday = dt.datetime.now(dt.timezone.utc).date() - dt.timedelta(days=1)
    target_start = yesterday - dt.timedelta(days=max_days - 1)
    if first_ts is None:
        out, d = [], target_start
        while d <= yesterday:
            out.append(d)
            d += dt.timedelta(days=1)
        return out

    have_first = dt.datetime.fromtimestamp(first_ts, dt.timezone.utc).date()
    have_last = dt.datetime.fromtimestamp(last_ts, dt.timezone.utc).date()
    out = []
    d = target_start                      # older than anything held -> extend BACKWARD
    while d < have_first:
        out.append(d)
        d += dt.timedelta(days=1)
    d = have_last + dt.timedelta(days=1)  # newer than anything held -> extend forward
    while d <= yesterday:
        out.append(d)
        d += dt.timedelta(days=1)
    return out


def _append(path, header, rows):
    if not rows:
        return 0
    new = not os.path.exists(path)
    with open(path, "a", encoding="utf-8", newline="") as fh:
        w = csv.writer(fh)
        if new:
            w.writerow(header)
        w.writerows(rows)
    return len(rows)


# ------------------------------------------------------------------- bookDepth

def ingest_depth_day(lines):
    """One day of `timestamp,percentage,depth,notional` -> hourly aggregates.

    percentage is the distance from mid in percent, negative on the bid side. Rows arrive as a
    snapshot per timestamp covering every level, so an hour holds many snapshots; averaging the
    per-snapshot notional keeps the number comparable across symbols and hours.
    """
    buckets = {}
    for line in lines[1:]:
        p = line.split(",")
        if len(p) != 4:
            continue
        try:
            ts = int(dt.datetime.strptime(p[0], "%Y-%m-%d %H:%M:%S")
                     .replace(tzinfo=dt.timezone.utc).timestamp())
            pct = float(p[1])
            notional = float(p[3])
        except ValueError:
            continue
        h = ts - (ts % HOUR)
        b = buckets.setdefault(h, {"b1": 0.0, "a1": 0.0, "b5": 0.0, "a5": 0.0, "n": set()})
        b["n"].add(ts)
        a = abs(pct)
        if a <= 1.0:
            if pct < 0:
                b["b1"] += notional
            else:
                b["a1"] += notional
        if a <= 5.0:
            if pct < 0:
                b["b5"] += notional
            else:
                b["a5"] += notional

    rows = []
    for h in sorted(buckets):
        b = buckets[h]
        snaps = max(1, len(b["n"]))
        b1, a1, b5, a5 = b["b1"] / snaps, b["a1"] / snaps, b["b5"] / snaps, b["a5"] / snaps
        d1, d5 = b1 + a1, b5 + a5
        rows.append([h,
                     round((b1 - a1) / d1, 6) if d1 > 0 else 0.0,
                     round((b5 - a5) / d5, 6) if d5 > 0 else 0.0,
                     round(b1, 2), round(a1, 2), round(d5, 2)])
    return rows


# ------------------------------------------------------------------- aggTrades

def ingest_trades_day(lines):
    """One day of aggTrades -> hourly order-flow features.

    is_buyer_maker=false means the buyer was the TAKER (lifted the offer) -> aggressive buy.
    """
    buckets = {}
    for line in lines[1:]:
        p = line.split(",")
        if len(p) < 7:
            continue
        try:
            px = float(p[1])
            qty = float(p[2])
            ts = int(p[5]) // 1000
        except ValueError:
            continue
        usd = px * qty
        h = ts - (ts % HOUR)
        b = buckets.setdefault(h, {"buy": 0.0, "sell": 0.0, "n": 0, "sizes": []})
        if p[6].strip().lower() == "false":
            b["buy"] += usd
        else:
            b["sell"] += usd
        b["n"] += 1
        b["sizes"].append(usd)

    rows = []
    for h in sorted(buckets):
        b = buckets[h]
        tot = b["buy"] + b["sell"]
        sizes = b["sizes"]
        if sizes:
            sizes.sort()
            cut = sizes[int(len(sizes) * 0.9)] if len(sizes) >= 10 else sizes[-1]
            large = sum(s for s in sizes if s >= cut)
        else:
            cut, large = 0.0, 0.0
        rows.append([h,
                     round((b["buy"] - b["sell"]) / tot, 6) if tot > 0 else 0.0,
                     b["n"], round(b["buy"], 2), round(b["sell"], 2),
                     round(statistics.mean(sizes), 2) if sizes else 0.0,
                     round(large / tot, 6) if tot > 0 else 0.0])
    return rows


# ----------------------------------------------------------------------- driver

DATASETS = {
    "depth":  ("bookDepth", DEPTH_DIR, DEPTH_HEADER, ingest_depth_day),
    "trades": ("aggTrades", TRADE_DIR, TRADE_HEADER, ingest_trades_day),
}


def worker(sess, kind, symbol, max_days):
    vision_name, directory, header, fn = DATASETS[kind]
    path = os.path.join(directory, symbol + "_1h.csv")
    first_ts, last_ts = _span(path)
    days = _days(first_ts, last_ts, max_days)
    if not days:
        return symbol, 0, 0, None
    rows, missing = [], 0
    for day in days:
        url = "%s/%s/%s/%s-%s-%s.zip" % (BASE, vision_name, symbol, symbol, vision_name, day.isoformat())
        try:
            lines = _fetch(sess, url)
        except Exception as exc:
            return symbol, len(rows), missing, "fetch failed on %s: %s" % (day, exc)
        if not lines or len(lines) < 2:
            missing += 1
            continue
        rows.extend(fn(lines))
    rows.sort(key=lambda r: r[0])
    return symbol, _append(path, header, rows), missing, None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dataset", choices=sorted(DATASETS), required=True)
    ap.add_argument("--days", type=int, default=365)
    ap.add_argument("--symbols", type=int, default=0, help="limit to the first N of the universe")
    ap.add_argument("--threads", type=int, default=12)
    args = ap.parse_args()

    sys.path.insert(0, os.path.join(APEX, "product", "research"))
    from bench import Data, Capacity, tradeable_universe
    d = Data()
    cap = Capacity(d)
    universe = sorted(tradeable_universe(d, cap, "DEEP"),
                      key=lambda s: -cap.adv_usd.get(s, 0.0))
    if args.symbols:
        universe = universe[:args.symbols]

    directory = DATASETS[args.dataset][1]
    os.makedirs(directory, exist_ok=True)
    print("%s: %d symbols x up to %d days" % (args.dataset, len(universe), args.days), flush=True)

    sess = _session()
    total, done, problems, missing_total = 0, 0, [], 0
    with ThreadPoolExecutor(max_workers=args.threads) as ex:
        futs = {ex.submit(worker, sess, args.dataset, s, args.days): s for s in universe}
        for fut in as_completed(futs):
            done += 1
            try:
                sym, n, miss, err = fut.result()
            except Exception as exc:
                problems.append("%s: %s" % (futs[fut], exc))
                continue
            total += n
            missing_total += miss
            if err:
                problems.append("%s: %s" % (sym, err))
            if done % 10 == 0:
                print("  %d/%d  +%d hourly rows" % (done, len(universe), total), flush=True)

    print("%s DONE: +%d hourly rows, %d symbol-days absent from Vision, %d problem(s)"
          % (args.dataset, total, missing_total, len(problems)), flush=True)
    for p in problems[:20]:
        print("   ! " + p, flush=True)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()
