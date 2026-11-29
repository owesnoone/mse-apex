# APEX Data Architecture — Binance Vision Historical Data Guide

**Document:** `product/docs/architecture/binance-vision-historical-data-guide.md`  
**Author:** APEX System Architecture Team  
**Date:** 2026-08-07  
**Status:** APPROVED & LIVE  

---

## 1. Overview & Source Identity

Binance provides an official, free, unthrottled historical data repository hosted on Amazon S3:

- **Web Portal:** [https://data.binance.vision](https://data.binance.vision)
- **Direct S3 Bucket API:** `https://s3-ap-northeast-1.amazonaws.com/data.binance.vision`
- **S3 Bucket Name:** `data.binance.vision` (Region: `ap-northeast-1`)

This repository contains complete, un-redacted historical trade, kline, open interest, liquidation, and sentiment metrics dating back to **September 2020** (6+ years of continuous historical data).

---

| `data/futures/um/monthly/fundingRate/{SYMBOL}/` | 8h CSV Archives (2019-present) | `storage/funding_cache/` | **Funding Harvest Edge**: Full historical funding rate timeline across all 605 perpetual symbols. |
| `data/futures/um/monthly/klines/{SYMBOL}/{INTERVAL}/` | 1m, 5m, 15m, 1h, 1d CSVs | `storage/kline_cache/` | **Price Action & ADV Liquidity**: Price candles used for backtesting hold periods and computing 30-day Average Daily Volume (ADV) caps. |
| `data/spot/monthly/klines/{SYMBOL}/{INTERVAL}/` | 1d, 4h CSVs | `storage/spot_kline_cache/` | **Spot-Futures Basis Extreme**: Spot historical price series for cross-market basis arbitrage backtesting. |

---

### B. Additional High-Value Datasets Available on Binance Vision (Future Edges)

The following datasets exist on `data.binance.vision` and can be ingested to build new candidate edges:

#### 1. `premiumIndexKlines` (`data/futures/um/monthly/premiumIndexKlines/{SYMBOL}/{INTERVAL}/`)
- **Description:** Real-time 1m, 5m, 1h, 1d candles of the **Spot vs Futures Basis Premium Index**.
- **Edge Value:** Allows backtesting **Spot-Futures Basis Extreme Edge** directly without needing separate Spot kline downloads, giving exact historical basis spreads at 1-minute resolution back to 2020.

#### 2. `markPriceKlines` (`data/futures/um/monthly/markPriceKlines/{SYMBOL}/{INTERVAL}/`)
- **Description:** 1-minute Mark Price candles used by Binance to calculate unrealized PnL, margin calls, and liquidations.
- **Edge Value:** Provides 100% accurate liquidation price validation for catastrophe stops and liquidation cascade detection.

#### 3. `bookTicker` & `bookDepth` (`data/futures/um/daily/bookTicker/{SYMBOL}/`, `bookDepth/`)
- **Description:** High-frequency 100ms snapshots of Best Bid/Ask prices and quantities, plus L2 orderbook depth.
- **Edge Value:** High-fidelity simulation of market impact, bid-ask spread friction, and orderbook imbalance (Order Flow Toxicity).

#### 4. `aggTrades` & `trades` (`data/futures/um/daily/aggTrades/{SYMBOL}/`)
- **Description:** Tick-by-tick aggregated executed trade stream with buyer/seller maker flags (`isBuyerMaker`) and microsecond timestamps.
- **Edge Value:** Microstructure analysis, institutional aggressive buying/selling detection, and volume-liquidation spike analysis.

---

## 3. URL Schema & Download Protocol

### URL Patterns:

1. **Daily Metrics (Open Interest, Long/Short Ratios):**
   ```text
   https://data.binance.vision/data/futures/um/daily/metrics/{SYMBOL}/{SYMBOL}-metrics-{YYYY-MM-DD}.zip
   ```
   *Example:* `https://data.binance.vision/data/futures/um/daily/metrics/BTCUSDT/BTCUSDT-metrics-2024-05-15.zip`

2. **Monthly Funding Rates:**
   ```text
   https://data.binance.vision/data/futures/um/monthly/fundingRate/{SYMBOL}/{SYMBOL}-fundingRate-{YYYY-MM}.zip
   ```
   *Example:* `https://data.binance.vision/data/futures/um/monthly/fundingRate/ETHUSDT/ETHUSDT-fundingRate-2024-01.zip`

3. **Monthly Klines:**
   ```text
   https://data.binance.vision/data/futures/um/monthly/klines/{SYMBOL}/{INTERVAL}/{SYMBOL}-{INTERVAL}-{YYYY-MM}.zip
   ```

4. **Monthly Premium Index Klines (Basis Spread):**
   ```text
   https://data.binance.vision/data/futures/um/monthly/premiumIndexKlines/{SYMBOL}/{INTERVAL}/{SYMBOL}-{INTERVAL}-{YYYY-MM}.zip
   ```

---

## 4. APEX Backfill Scripts & Execution

### Current (2026-08-13)

| Cache | Refreshed by | Notes |
|---|---|---|
| `storage/funding_cache` | `operator.exe backfill-funding` | signed C# path, via `ops/run_data_refresh.ps1` |
| `storage/spot_kline_cache` | `operator.exe backfill-spot-klines` | same |
| `storage/kline_cache` | `operator.exe backfill-klines` | same |
| `storage/binance_oi_cache` | `ops/refresh_vision_caches.py` | public Vision archive, no credentials |
| `storage/premium_index_cache` | `ops/refresh_vision_caches.py` | same |

```
python ops/refresh_vision_caches.py                # both, every symbol on disk
python ops/refresh_vision_caches.py --only premium
python ops/refresh_vision_caches.py --symbols 5    # verification run
```

### Backward extension — `ops/backfill_history.py` (2026-08-27)

Every writer above is **forward-only**: it resumes from the last row on disk. Nothing had ever
extended a cache *backward*, so every cache began on the day somebody first ran a download rather
than on the day the symbol listed. Measured by reading the first row of every file:

| cache | first usable row, before | symbols piled on that exact month |
|---|---|---|
| `funding_cache` | 2023-10 | 113 |
| `mark_price_cache` | 2023-10 | 100 |
| `kline_cache` | 2024-05 | 20 |
| `premium_index_cache` | 2020-09 | 27 — *the proof the data went back further* |

A pile of symbols on one month is a start-of-download date, not a listing date. Run 2026-08-27:

```
python ops/backfill_history.py                     # mark, then kline, then funding -- order matters
python ops/backfill_history.py --only funding      # funding prices itself off the mark bars
```

| | symbols extended | rows added |
|---|---|---|
| `markPriceKlines` | 156 of 739 | 2,796,643 |
| `klines` | 64 of 749 | ~1.4M |
| `fundingRate` | 203 of 739 | 428,355 |

History went from 12 quarters to **27** (2020Q1 → 2026Q3). Three things it is built around, each of
which would have produced a cache that grew and a universe that did not:

* **Three caches, three row layouts, and two are not Vision's.** `mark_price_cache` keeps Vision's
  raw 12-column kline row; `kline_cache` reorders it to `openTime,closeTime,open,high,low,close,vol`;
  `funding_cache` is `fundingTime,rate,markPrice`. `bench.Data` reads mark high/low from columns 2,3
  and kline high/low from columns 3,4, so writing one layout into the other file parses cleanly and
  returns the open price where the high belongs.
* **Vision's `fundingRate` archive has no price** — it is `calc_time, funding_interval_hours,
  last_funding_rate` — and `Data._load_funding` DROPS every row priced ≤ 0. So funding rows are
  joined to the mark bar for their own hour, and a row that cannot be priced is not written; 1,971
  were discarded on that rule and counted rather than silently emitted.
* **Month lists come from the S3 listing API**, not from walking backwards until N consecutive 404s.
  Blind walking cannot tell "symbol not listed yet" from "archive gap", so it stops on the first gap
  and silently truncates the history it was written to extend.

Re-running is cheap and idempotent — each symbol resumes from its own earliest row — so run it again
whenever a batch of symbols is added.

#### Spot, added 2026-08-28

The first pass extended the **futures** caches and left `spot_kline_cache` at 2023-10 — which quietly
capped the one measured-but-unbuilt structure this project has. Spot uses the same 7-column layout as
`kline_cache`, so it reuses the same shaper; only the URL segment (`data/spot/`) and the interval
differ, and both are arguments rather than a forked copy of the function.

| | symbols extended | rows added |
|---|---|---|
| spot klines 4h | 208 of 354 | 1,220,559 |
| spot klines 1d | 88 of 414 | 48,337 |

BTCUSDT 4h now spans **2017-08 → 2026-08**. What that buys, measured directly — the quarter each
symbol becomes *paired-tradeable*, i.e. holds both perp funding and spot bars:

| | before | after |
|---|---|---|
| paired coverage begins | 2023Q4 | **2020Q1** |
| paired symbols by end-2022 | ~0 | **95** |
| paired symbols today | 354 | 354 |

So the perp-spot basis question has **27 quarters of paired history instead of 11, with a ≥20-name
cross-section from 2020Q1**. That is the opposite of the listing-age axis, which only reaches 20
names in 2024 — basis has the statistical power that one lacks.

**It still cannot be measured today, and the reason is the instrument, not the data.**
`basis_trade.py` refuses to run and is right to: it carries its own loader and its own simulation, so
it has none of the 2026-08-14/15 corrections, and its numbers would look current without being it.
Re-opening the question means porting the two-leg structure onto `portfolio_sim`, which today models
single-leg perp positions only. That is a build, not a sweep.

The script is incremental — each symbol resumes from the last timestamp already on disk — and it
appends by **column name**, per file, because `binance_oi_cache` holds four incompatible layouts.

### Superseded — do not look for these

The two scripts this section used to name, `scratch/full_universe_backfill.py` and
`scratch/download_vision_fast.py`, **no longer exist**; `scratch/` was removed on 2026-08-11. So did
`download_oi_rest.py`, which hardcoded `end="2026-08-06"`.

They were one-shots with hardcoded dates and no schedule, and when they stopped being run by hand
nothing said so: `binance_oi_cache` sat 184 h stale and `premium_index_cache` 305 h, every file
frozen at the same instant, while their file mtimes kept looking recent. **Verify a cache by the
timestamp of its last ROW, never by mtime.**

---

## 5. Schema Normalization Standard

When downloading from `data.binance.vision`, raw ZIP CSV columns are automatically mapped into APEX domain contracts:

| Binance Vision Raw Column | APEX Normalized Column | Description |
|---|---|---|
| `create_time` | `timestamp_ms` | Timestamp in epoch milliseconds |
| `sum_open_interest` | `sumOpenInterest` | Total open contracts |
| `sum_open_interest_value` | `sumOpenInterestValue` | Total USD notionals of open contracts |
| `sum_toptrader_long_short_ratio` | `topTraderLongShortRatio_account` | Top trader long/short position ratio |
| `count_long_short_ratio` | `globalLongShortRatio_account` | Global account long/short ratio |
| `sum_taker_long_short_vol_ratio` | `takerBuySellVolRatio` | Aggressive Taker Buy vs Sell volume ratio |

---

*End of Documentation.*
