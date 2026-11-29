"""Download Binance Vision microstructure archives: aggTrades and bookTicker.

WHY THIS DATA. Every hypothesis this project has tested came from ONE feature family -- the funding
rate. The trials ledger says so plainly: 26 trials, all `funding(thr=3.0)`, one hold length. Every
structure built on funding and price has now been measured, and the pattern is consistent: real
statistical regularities exist and nearly all of them are smaller than the ~15 bps round trip it
costs to take them. Cross-venue is the cleanest example -- t=32.91 gross, -0.4 bps net.

Microstructure is the one space where the inefficiency is routinely LARGER than that threshold:
order-flow imbalance, aggressive-side pressure, liquidation cascades, spread dynamics. It is
published free on the same S3 bucket and has never been touched here.

    data/futures/um/daily/aggTrades/{SYMBOL}/{SYMBOL}-aggTrades-{YYYY-MM-DD}.zip
    data/futures/um/daily/bookTicker/{SYMBOL}/{SYMBOL}-bookTicker-{YYYY-MM-DD}.zip

SIZE IS THE CONSTRAINT, so this is deliberately narrow by default. aggTrades for one liquid symbol
is tens of MB per DAY. Downloading 605 symbols x 3 years would be terabytes and pointless: a
hypothesis that needs every symbol and every day is not one this account can trade anyway. Default
is the top DEEP-tier symbols over a recent window, which is enough to establish whether a signal
exists at all. Widening after something is found is cheap; widening first is not.

aggTrades columns:  aggTradeId, price, quantity, firstTradeId, lastTradeId, timestamp, isBuyerMaker
bookTicker columns: update_id, best_bid_price, best_bid_qty, best_ask_price, best_ask_qty,
                    transaction_time, event_time

Both are reduced to 1-MINUTE BARS on write, not stored raw. Raw tick data would be hundreds of GB
and the bench works on bars; keeping the reduction here means the expensive step happens once.

Usage:
    python download_microstructure.py                      # 20 symbols, 30 days, aggTrades
    python download_microstructure.py --symbols 40 --days 60
    python download_microstructure.py --kind bookTicker
"""
from __future__ import annotations

import argparse
import io
import os
import sys
import time
import zipfile
from collections import defaultdict
from datetime import datetime, timedelta, timezone
from urllib.error import HTTPError, URLError
from urllib.request import urlopen

APEX = r'C:\APEX'
BASE = 'https://data.binance.vision/data/futures/um/daily'
OUT_ROOT = os.path.join(APEX, 'storage')
MINUTE = 60_000


def fetch(kind, symbol, day):
    url = '%s/%s/%s/%s-%s-%s.zip' % (BASE, kind, symbol, symbol, kind, day)
    for attempt in range(3):
        try:
            with urlopen(url, timeout=120) as r:
                blob = r.read()
            with zipfile.ZipFile(io.BytesIO(blob)) as z:
                return z.read(z.namelist()[0]).decode('utf-8', 'replace')
        except HTTPError as e:
            if e.code == 404:
                return None
            if attempt == 2:
                return None
        except (URLError, zipfile.BadZipFile, OSError):
            if attempt == 2:
                return None
        time.sleep(2 * (attempt + 1))
    return None


def reduce_aggtrades(text, bars):
    """Per minute: buy volume, sell volume, trade count, vwap-ish close.

    isBuyerMaker=true means the BUYER was the maker, so the aggressor was a SELLER. Getting that
    backwards inverts every order-flow signal built on it, silently and plausibly -- exactly the
    class of column-semantics error that has already cost this project three fabricated results.
    """
    for line in text.splitlines():
        p = line.split(',')
        if len(p) < 7 or not p[0].strip().lstrip('-').isdigit():
            continue
        try:
            price = float(p[1]); qty = float(p[2]); ts = int(float(p[5]))
            buyer_is_maker = p[6].strip().lower() in ('true', '1')
        except ValueError:
            continue
        b = bars[ts // MINUTE * MINUTE]
        if buyer_is_maker:
            b[1] += qty * price          # aggressive SELL notional
        else:
            b[0] += qty * price          # aggressive BUY notional
        b[2] += 1
        b[3] = price


def reduce_bookticker(text, bars):
    """Per minute: mean spread in bps, and mean top-of-book size imbalance."""
    acc = defaultdict(lambda: [0.0, 0.0, 0])
    for line in text.splitlines():
        p = line.split(',')
        if len(p) < 6 or not p[0].strip().lstrip('-').isdigit():
            continue
        try:
            bid = float(p[1]); bidq = float(p[2]); ask = float(p[3]); askq = float(p[4])
            ts = int(float(p[5]))
        except ValueError:
            continue
        if bid <= 0 or ask <= 0:
            continue
        mid = (bid + ask) / 2.0
        a = acc[ts // MINUTE * MINUTE]
        a[0] += (ask - bid) / mid * 10000.0
        a[1] += (bidq - askq) / (bidq + askq) if (bidq + askq) > 0 else 0.0
        a[2] += 1
    for t, (sp, imb, n) in acc.items():
        if n:
            bars[t] = [sp / n, imb / n, n, 0.0]


def deep_symbols(limit):
    sys.path.insert(0, os.path.join(APEX, 'product', 'research'))
    from bench import Capacity, Data      # noqa: E402
    d = Data(load_klines=False)
    cap = Capacity(d)
    deep = [s for s in d.funding if cap.tier(s) == 'DEEP']
    # Most liquid first: Capacity ranks on ADV, so take the strongest names it knows.
    deep.sort(key=lambda s: -(cap.adv.get(s, 0) if hasattr(cap, 'adv') else 0))
    return deep[:limit]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--kind', default='aggTrades', choices=['aggTrades', 'bookTicker'])
    ap.add_argument('--symbols', type=int, default=20)
    ap.add_argument('--days', type=int, default=30)
    # Without this, a re-run asking for MORE history silently skips every symbol that already has a
    # shorter file and reports success. That happened on the first attempt to extend 45 days to 400.
    ap.add_argument('--force', action='store_true',
                    help='re-download even if a file exists (needed when widening the window)')
    args = ap.parse_args()

    out_dir = os.path.join(OUT_ROOT, 'micro_%s_1m' % args.kind.lower())
    os.makedirs(out_dir, exist_ok=True)
    symbols = deep_symbols(args.symbols)
    end = datetime.now(timezone.utc).date() - timedelta(days=2)   # today's archive is not published
    days = [(end - timedelta(days=i)).strftime('%Y-%m-%d') for i in range(args.days)]

    print('%s: %d symbols x %d days -> %s' % (args.kind, len(symbols), len(days), out_dir))
    for idx, sym in enumerate(symbols, 1):
        path = os.path.join(out_dir, '%s_1m.csv' % sym)
        if os.path.exists(path) and os.path.getsize(path) > 0 and not args.force:
            print('  [%2d/%d] %-14s already present (use --force to widen the window)'
                  % (idx, len(symbols), sym))
            continue
        bars = defaultdict(lambda: [0.0, 0.0, 0, 0.0])
        got = 0
        for day in days:
            text = fetch(args.kind, sym, day)
            if not text:
                continue
            got += 1
            if args.kind == 'aggTrades':
                reduce_aggtrades(text, bars)
            else:
                reduce_bookticker(text, bars)
        if not bars:
            print('  [%2d/%d] %-14s no data' % (idx, len(symbols), sym))
            continue
        with open(path, 'w', encoding='utf-8', newline='') as f:
            for t in sorted(bars):
                v = bars[t]
                f.write('%d,%.6f,%.6f,%d,%.8f\n' % (t, v[0], v[1], v[2], v[3]))
        print('  [%2d/%d] %-14s %d days, %d minute-bars' % (idx, len(symbols), sym, got, len(bars)))

    print('\ndone -> %s' % out_dir)


if __name__ == '__main__':
    main()
