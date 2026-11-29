"""Download 1h markPriceKlines from Binance Vision.

WHY. The live catastrophe stop triggers on MARK price. The bench detects stop touches on the
high/low of ordinary klines, which are LAST price. Those are different series, so every stop rate,
every win rate and every per-trade figure the bench has ever produced carries an unmeasured bias
from that substitution -- known in direction, unknown in size, and until now treated as
unmodellable.

It is not unmodellable, it is a download. Binance publishes the exact series the exchange uses:

    data/futures/um/monthly/markPriceKlines/{SYMBOL}/{INTERVAL}/{SYMBOL}-{INTERVAL}-{YYYY-MM}.zip

Scoped to the symbols that matter rather than all 605: the live edge trades the DEEP capacity tier
only, so that is what gets fetched first. Widening later is a parameter, not a rewrite.

Output matches the existing kline_cache layout so the bench can read it with the same code:
    storage/mark_price_cache/{SYMBOL}_1h.csv
    openTime,openMs,open,high,low,close,volume   (Binance kline column order preserved)

INCREMENTAL SINCE 2026-08-14, and the reason is worth keeping. This script used to skip any symbol
whose file already existed, so re-running it was a no-op and the cache could only ever be as fresh as
the day it was first filled. It froze on 2026-07-31 and sat 331 hours stale while `kline_cache` stayed
current -- which silently disabled the bench's stop loss, because the bench preferred the mark series
wherever one existed and read "no bars in this window" as "no stop". See
product/docs/architecture/measurement-integrity-2026-08-14.md section 3c.

Two changes make it a refresher rather than a one-shot:

  * it reads each file's last openTime and fetches only what comes after it;
  * it fetches DAILY archives as well as monthly ones. Binance publishes a month's archive only
    after that month ends, so a monthly-only downloader is structurally incapable of covering the
    current month -- it can never be fresher than the first of the month, whatever the schedule.

Usage:
    python download_mark_price_klines.py                 # DEEP tier, bring up to date
    python download_mark_price_klines.py --limit 20      # first 20 symbols (smoke test)
    python download_mark_price_klines.py --all           # every symbol with funding data
    python download_mark_price_klines.py --all --refresh-only   # only files already on disk
"""
from __future__ import annotations

import argparse
import io
import os
import sys
import time
import zipfile
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timedelta, timezone
from urllib.parse import quote
from urllib.request import urlopen
from urllib.error import HTTPError, URLError

APEX = r'C:\APEX'
OUT_DIR = os.path.join(APEX, 'storage', 'mark_price_cache')
BASE = 'https://data.binance.vision/data/futures/um/monthly/markPriceKlines'
DAILY_BASE = 'https://data.binance.vision/data/futures/um/daily/markPriceKlines'
INTERVAL = '1h'
START = (2023, 10)          # matches the funding cache depth; earlier months mostly 404


def months(from_ym, to_ym):
    y, m = from_ym
    while (y, m) <= to_ym:
        yield y, m
        m += 1
        if m > 12:
            y, m = y + 1, 1


def fetch(symbol, y, m, d=None, retries=2):
    """One archive. `d` selects a DAILY archive; without it, the monthly one.

    The daily path exists because the monthly archive for the current month is not published until
    the month is over. A refresher built on monthly archives alone cannot be fresher than the 1st.
    """
    # PERCENT-ENCODE THE SYMBOL. Binance lists perps whose tickers contain CJK characters
    # ('龙虾USDT', '币安人生USDT', '我踏马来了USDT' were live on 2026-08-14). urllib encodes a URL as
    # ASCII, so an unquoted one raises UnicodeEncodeError -- which killed the whole pooled run at
    # symbol 736 of 742 after all the work was done, and printed no summary.
    q = quote(symbol, safe='')
    if d is None:
        url = '%s/%s/%s/%s-%s-%04d-%02d.zip' % (BASE, q, INTERVAL, q, INTERVAL, y, m)
    else:
        url = '%s/%s/%s/%s-%s-%04d-%02d-%02d.zip' % (DAILY_BASE, q, INTERVAL, q, INTERVAL, y, m, d)
    for attempt in range(retries + 1):
        try:
            with urlopen(url, timeout=60) as r:
                blob = r.read()
            with zipfile.ZipFile(io.BytesIO(blob)) as z:
                name = z.namelist()[0]
                return z.read(name).decode('utf-8', 'replace')
        except HTTPError as e:
            if e.code == 404:
                return None          # month genuinely absent (pre-listing) -- not an error
            if attempt == retries:
                return None
        except (URLError, zipfile.BadZipFile, OSError):
            if attempt == retries:
                return None
        time.sleep(1.5 * (attempt + 1))
    return None


def deep_tier_symbols():
    sys.path.insert(0, os.path.join(APEX, 'product', 'research'))
    from bench import Capacity, Data           # noqa: E402
    d = Data(load_klines=False)
    cap = Capacity(d)
    return sorted(s for s in d.funding if cap.tier(s) == 'DEEP')


def all_symbols():
    sys.path.insert(0, os.path.join(APEX, 'product', 'research'))
    from bench import Data                     # noqa: E402
    return sorted(Data(load_klines=False).funding)


def last_open_ms(path):
    """MAXIMUM openTime already stored, or None. Freshness is read from CONTENT, never from mtime --
    a file rewritten by a run that fetched nothing has a current mtime and stale data.

    MAX, NOT THE LAST LINE (fixed 2026-08-17). Taking the last line assumes the file is already in
    order, which is precisely the assumption that fails once anything has appended out of sequence:
    the resume point then reads EARLIER than the true end, the run re-fetches days it already has,
    appends them, and the disorder grows with every pass. Observed on all 739 files -- a full day of
    08-15 sitting after 08-15 23:00, then the same shape again for 08-16.

    The trigger was two overlapping runs (a manual catch-up and the 04:40 scheduled refresh), and a
    reader that assumed order made a transient race permanent."""
    if not os.path.exists(path) or os.path.getsize(path) == 0:
        return None
    best = None
    with open(path, encoding='utf-8-sig') as f:
        for line in f:
            p = line.split(',', 1)
            if p and p[0].strip().isdigit():
                v = int(p[0])
                if best is None or v > best:
                    best = v
    return best


def merge_write(path, new_rows):
    """Rewrite the file as the deduped, sorted union of what is there and what arrived.

    APPEND WAS THE BUG. Appending is only correct if the writer is the sole writer and the file is
    already ordered -- two assumptions that cost 739 corrupted files. A read-merge-rewrite is
    idempotent under concurrency and self-healing on a file that is already out of order, which
    matters because bench.py bisects these series and a bisect over unsorted data silently returns
    the wrong window rather than failing.

    Written to a temp file and moved into place, so a crash mid-write cannot leave a half-file where
    a whole one was."""
    seen = {}
    if os.path.exists(path):
        with open(path, encoding='utf-8-sig') as f:
            for line in f:
                line = line.rstrip('\n')
                p = line.split(',', 1)
                if p and p[0].strip().isdigit():
                    seen[int(p[0])] = line
    for line in new_rows:
        p = line.split(',', 1)
        if p and p[0].strip().isdigit():
            seen[int(p[0])] = line
    tmp = path + '.tmp'
    with open(tmp, 'w', encoding='utf-8', newline='') as f:
        f.write('\n'.join(seen[k] for k in sorted(seen)) + '\n')
    os.replace(tmp, path)
    return len(seen)


def days(from_date, to_date):
    d = from_date
    one = timedelta(days=1)
    while d <= to_date:
        yield d
        d += one


def rows_from(text):
    out = []
    for line in text.splitlines():
        p = line.split(',')
        if len(p) < 6 or not p[0].strip().isdigit():
            continue                # header rows appear in newer archives
        out.append(line)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--limit', type=int, default=0)
    ap.add_argument('--all', action='store_true')
    ap.add_argument('--refresh-only', action='store_true',
                    help='only symbols already on disk -- catch up without widening the universe')
    ap.add_argument('--delay', type=float, default=0.05,
                    help='seconds between archive requests. This is a static file host, not the '
                         'signed REST API, but the box also runs the live trader.')
    ap.add_argument('--workers', type=int, default=8,
                    help='parallel symbols. The work is network wait; each symbol owns its own file.')
    args = ap.parse_args()

    os.makedirs(OUT_DIR, exist_ok=True)
    symbols = all_symbols() if args.all else deep_tier_symbols()
    if args.refresh_only:
        symbols = [s for s in symbols
                   if os.path.exists(os.path.join(OUT_DIR, '%s_1h.csv' % s))]
    if args.limit:
        symbols = symbols[:args.limit]

    now = datetime.now(timezone.utc)
    # Yesterday: today's daily archive does not exist until the day closes.
    last_day = (now - timedelta(days=1)).date()
    # Monthly archives are published only after the month ends, so the newest usable one is the
    # month before this one. Everything after it has to come from dailies.
    last_full_month = (now.year, now.month - 1) if now.month > 1 else (now.year - 1, 12)
    print('symbols: %d   monthly through %s   daily through %s   -> %s'
          % (len(symbols), last_full_month, last_day, OUT_DIR))

    # CONCURRENCY, because the sequential version is not schedulable. Bringing 602 symbols up to date
    # costs one monthly archive plus ~14 daily ones each -- about 9,000 requests -- and measured
    # sequentially that ran at 52s per symbol, i.e. roughly nine hours. A nightly refresh that takes
    # nine hours is not a nightly refresh. The work is pure network wait against a static file host,
    # so a small thread pool collapses it; each symbol owns its own file, so there is nothing shared
    # to race on. Deliberately modest: this box also runs the live trader.
    def work(item):
        idx, sym = item
        try:
            return refresh_symbol(idx, sym, len(symbols), last_full_month, last_day, args.delay)
        except Exception as ex:
            # ONE BAD SYMBOL MUST NOT KILL THE RUN. pool.map propagates the first exception and
            # discards everything after it, so a single unencodable ticker at position 736 of 742
            # threw away the summary for all 741 others after the work was already done.
            return 'failed', '  [%3d/%d] %-16s FAILED: %s: %s' % (
                idx, len(symbols), ascii(sym), type(ex).__name__, ex)

    created = updated = current = empty = failed = 0
    with ThreadPoolExecutor(max_workers=args.workers) as pool:
        for outcome, line in pool.map(work, enumerate(symbols, 1)):
            if line:
                print(line, flush=True)
            if outcome == 'created':
                created += 1
            elif outcome == 'updated':
                updated += 1
            elif outcome == 'current':
                current += 1
            elif outcome == 'failed':
                failed += 1
            else:
                empty += 1

    print('\ncreated %d, updated %d, already current %d, no data %d, FAILED %d, out: %s'
          % (created, updated, current, empty, failed, OUT_DIR))


def refresh_symbol(idx, sym, total, last_full_month, last_day, delay):
    """Bring one symbol up to date. Returns (outcome, log_line). Runs on a pool thread."""
    path = os.path.join(OUT_DIR, '%s_1h.csv' % sym)
    have = last_open_ms(path)

    if have is None:
        first_month = START
        first_day = None                      # decided after the monthlies land
    else:
        after = datetime.fromtimestamp(have / 1000, timezone.utc)
        # Re-fetch the month the file ends in: its archive may have been partial when taken.
        first_month = (after.year, after.month)
        first_day = after.date()

    new_rows = []
    for y, m in months(first_month, last_full_month):
        text = fetch(sym, y, m)
        if delay:
            time.sleep(delay)
        if text:
            new_rows.extend(rows_from(text))

    day_start = first_day
    if day_start is None:
        first_of_month = datetime(last_full_month[0], last_full_month[1], 1, tzinfo=timezone.utc)
        # step to the first day of the following month
        day_start = (first_of_month.replace(day=28) + timedelta(days=7)).replace(day=1).date()
    for day in days(day_start, last_day):
        text = fetch(sym, day.year, day.month, day.day)
        if delay:
            time.sleep(delay)
        if text:
            new_rows.extend(rows_from(text))

    if have is not None:
        new_rows = [l for l in new_rows if int(l.split(',', 1)[0]) > have]

    if not new_rows:
        if have is None:
            return 'empty', '  [%3d/%d] %-16s no data' % (idx, total, sym)
        return 'current', None

    # Dedupe on openTime: monthly and daily archives overlap at the boundary, and re-fetching the
    # file's final month is deliberate.
    seen = {}
    for line in new_rows:
        seen[int(line.split(',', 1)[0])] = line
    merged = [seen[k] for k in sorted(seen)]

    total_rows = merge_write(path, merged)
    newest = datetime.fromtimestamp(max(seen) / 1000, timezone.utc)
    if have is None:
        return 'created', '  [%3d/%d] %-16s created %d rows' % (idx, total, sym, total_rows)
    return 'updated', '  [%3d/%d] %-16s +%d new -> %s (%d rows)' % (
        idx, total, sym, len(merged), newest.strftime('%Y-%m-%d %H:%M'), total_rows)


if __name__ == '__main__':
    main()
