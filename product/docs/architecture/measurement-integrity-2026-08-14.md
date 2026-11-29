# Measurement Integrity — what the instruments were wrong about, and how it was found

**Date:** 2026-08-14
**Status:** current; supersedes any account-level figure produced before it

This document exists because in one day three separate instruments were found to be describing
something other than the system being traded, and two of them had already changed real-money
behaviour. Each defect was internally consistent, produced plausible numbers, and was invisible to
every check that existed. The pattern matters more than the individual bugs.

---

## 1. The ledger double-counted slippage — FIXED AND DEPLOYED

`EdgeLibraryExecutionCostBps` was a flat `11m`, commented "matches edgelib-paper-track's cost
estimate". That figure is **fees plus slippage**, calibrated for the SIMULATOR, where the price leg
is the idealised stop width and slippage has nowhere else to land.

Since 2026-08-07 the live path books the **real exit fill price** (`EdgeLedger.RealizedUsdAtFill`),
so slippage is already inside the price. Subtracting an allowance for it again charged it twice on
every close. `RealizedUsd`'s own comment says the quiet part out loud: the bench "prices the
slippage separately in its own cost model".

Measured across 433 live closes: $4.00 charged on $3,639 of notional, and **15 genuinely profitable
trades booked as losses**. It also feeds `CompoundGrowthPolicy`, so the overstated cost understated
realized PnL and quietly undersized every subsequent Kelly-scaled entry.

**Fix:** derived from the account's own fee schedule instead of another constant — maker on entry
(post-only GTX is the runtime execution law), maker on exit, **taker on a stopped exit** because
`StopExitTakerFallbackPolicy` genuinely escalates there. 3.6 bps normally, 6.3 on a stop. A lapsed
BNB discount or VIP tier change now flows through instead of going stale.

---

## 2. The ledger mixes two strategy eras — KNOW THIS BEFORE QUOTING ANY STATISTIC

`runtime/live/mainnet/closed_trades.jsonl` holds 433 closes. **Only 52 belong to the live edge.**
The other 381 are the older `funding_harvest` regime, which ran a 75 bps stop against the live
edge's 1600.

Pooled, the file reports a **15.7% win rate**. Filtered to `edgeName == funding_momentum_neutral`
it is **51.1%**. Any per-trade statistic taken from this file without filtering by `edgeName` is
meaningless.

Two further facts from the same audit:

* **The burn-in cannot conclude when the protocol says it will.** It requires 14 days AND n>=150.
  The calendar gate passes 2026-08-18; the sample gate lands around **2026-09-01** at the observed
  5.65 closes/day.
* **Two paths opened real positions concurrently** from 2026-08-04 12:03 to 2026-08-06 00:37 — 46
  entries stopping at a median ~100 bps alongside the live edge's 1600. It ceased on its own and
  the live book is now 16/16 correctly attributed, but the burn-in's clean window starts 08-06.

---

## 3. The bench simulates a book a twelfth the size of the live one — PARTIALLY FIXED

This is the largest of the three and it invalidated most of a day's conclusions.

`portfolio_sim` enforced the 20% net-exposure limit by **rejecting** any entry that would tilt the
book. Funding extremes cluster on one side, so it dropped **13,260 qualifying candidates** and held
an average of **1.3 positions**. The live account holds **16 continuously**. The live sizer reaches
the same neutrality by **sizing**, not by refusing.

Attrition was ruled out before concluding: `exit_t` is always `t0 + hold_ms` and a stop is baked
into `net_bps`, never modelled as an early close.

**What it invalidated.** Every account-level CAGR, Sharpe and drawdown, including:

* the leverage sweep that produced "Sharpe is invariant at 1.63 from 6% to 25% risk, therefore this
  is pure leverage";
* the capacity ceiling analysis;
* the verdicts on book depth and order flow.

**Two real-money changes were argued from that sweep and shipped the same day**
(`riskPerTradePct` 6→10, `maxGrossExposurePct` 85→160), then reverted once the defect was found.

**After the fix** (neutrality by sizing: admitting `s` needs `|D + s| <= k(G + s)`, so
`s <= (kG - D)/(1 - k)`):

| risk | avg open | CAGR | per month | Sharpe | maxDD |
|---|---|---|---|---|---|
| 6% | 4.6 | +85.3% | +6.50% | 1.38 | 20.6% |
| 10% | 4.7 | +120.8% | +10.72% | 1.14 | 41.3% |
| 15% | 4.2 | +135.6% | +16.62% | 1.03 | 58.8% |

Two things change qualitatively. **Sharpe now degrades with leverage** (1.38 → 1.14 → 1.03), which
is what a correlated book should do — the invariance was the artefact. And the 10% setting models a
**41.3% drawdown against a 30% circuit breaker**.

**Still open:** 4.6 positions is not 16, and 6,179 entries are still refused. The model is closer to
the live system, not equal to it. **Treat every account-level figure as provisional until it is.**

---

## 3b. The remaining gap was the UNIVERSE — the bench modelled 80 symbols, live routes 582

Section 3 closed with "4.6 positions is not 16, and the model is closer to the live system, not equal
to it." The missing term was not sizing and not neutrality. It was **which symbols exist**.

`portfolio_sim` defaulted to `tier='DEEP'` — ADV ≥ $50M, **80 tradeable symbols**. The live config
sets `symbolLiquidityCap.MinAdvUsd = 0`: **no liquidity floor at all**. Live therefore routes off the
whole funding universe minus the tradfi names the exchange refuses — **582 symbols** in the cache, and
`FundingSymbolCount = 819` in the live decision state. That is why the bench found a median of 4
qualifying candidates per rebalance while live routes 16.

Measured at the live parameters (thr 2 / hold 6 / stop 1600 / 16 slots / risk 6% / net 20% / gross 85),
**after the stop-coverage defect in 3c below was also fixed** — the first numbers produced here were
taken before it and are kept in 3c, because how far they moved is the point:

| universe | CAGR | Sharpe | maxDD | worst month | avg open | return/DD |
|---|---|---|---|---|---|---|
| DEEP — 80 symbols, what the bench assumed | +43.4% | 1.09 | **20.3%** | −10.0% | 3.4 | 2.14 |
| FULL — 582 symbols, what live trades | +145.6% | 1.76 | **36.6%** | −13.1% | 6.5 | 3.98 |

**These are not the same strategy at two scales. The two account curves correlate 0.021** over 3,049
periods. Everything ever validated on the DEEP book — the slot-16 decision's 11.1% drawdown, the
leverage sweep's 18.0%, section 3's own corrected table — describes a book the account does not hold.

The wide universe is **more levered in both directions**: 36.6% modelled drawdown against DEEP's
20.3%, at the same 6% risk setting, against a 30% circuit breaker.

**Decomposition, run before believing any of it.** FULL takes +118.9% from 2025Q3 — 34.0% of its
total absolute return in one quarter, the known spike. So the standard check: drop it.

| universe / window | CAGR | Sharpe | maxDD | worst month | losing months |
|---|---|---|---|---|---|
| DEEP / full history | +43.4% | 1.09 | 20.3% | −10.0% | 15/35 |
| DEEP / post-spike (2025Q4→) | +84.1% | 1.52 | 19.9% | −10.0% | 5/11 |
| FULL / full history | +145.6% | 1.76 | 36.6% | −13.1% | 12/35 |
| FULL / post-spike (2025Q4→) | **+466.5%** | **3.28** | 14.8% | −4.0% | 2/11 |

It does **not** die on decomposition — it gets better, which is the opposite of the failure mode this
check usually catches. **That is not reassurance. It is the disagreement to take seriously:** the
model claims a +466% annualised, Sharpe 3.28 regime over exactly the window in which the real account
went **−7.4%** ($311.52 → $288.40 in 22 days). A model and an account cannot both be describing the
same strategy at that distance. The model still holds 6.5 positions against 16 and sees 582 symbols
against 819, so the burden is on the model.

**Nothing account-level here is decision-grade yet.** The only honest live measurement remains the
per-trade burn-in, n=49, whose checks pass.

**A second, subtler consequence — the burn-in's PASS bands.** `acceptance_criteria.py` derives the
frozen stop-rate and win-rate bands on the DEEP tier too. Re-derived on the live universe:

| | stop rate | win rate | mean/trade | simulated trades |
|---|---|---|---|---|
| DEEP raw tier (frozen criteria) | 15.17% | 48.42% | **+58.73 bps** | 18,413 |
| FULL tradeable (live) | 13.92% | 48.96% | **−5.45 bps** | 128,784 |
| live observed, n=49 | 19.15% | 53.19% | +54.0 bps | — |

The rate bands barely move, so **the burn-in's PASS verdicts survive** — they were never sensitive to
this. The mean does not survive: **+58.73 → −5.45 bps**. Both numbers are averages over *every*
candidate, and live trades only the top 16 by signal strength, which is why the account-level result
goes the other way. That is the honest reading: **the wide universe's average candidate is worthless —
slightly negative — and the account still wins on it because ranking, not the universe, is doing the
work.** It also means neither figure is the right predictor for the live mean, and the
`mean_bps_per_trade` criterion — already marked NOT_DISCRIMINATING for its variance — is comparing
live against a population it does not sample.

**Fixed:** `portfolio_sim.simulate` defaults re-synced to production — `tier` `'DEEP'→None`,
`max_concurrent` `12→16`, `risk_pct` `3.0→6.0`, `max_gross_pct` `160→85`. Three of those four had
drifted from a config the file's own docstring promises to mirror.

**Still open, and stated rather than buried:** 6.8 modelled positions is still not 16, and the funding
cache holds 605 symbols against live's 819. The universe was the largest remaining term. It was not
the last one.

---

## 3c. A dead cache turned the stop off — and nothing said so

`mark_price_cache` had been frozen for **331 hours** (last row 2026-07-31) while `kline_cache` stayed
current to the hour. That is a data-freshness problem on its own. What made it a *measurement* problem
is how the bench chose between the two series:

* `_trade`'s honesty guard asked `has_klines(sym)` — does the **last-price** cache hold this symbol.
* `stop_hit_ms` then evaluated the stop on the **mark** series wherever one existed at all.
* `stop_hit_ms` bailed out with `return None` when that series did not reach `t_end`.
* `None` means **"no stop"**, and the position was booked as surviving to hold-expiry.

So for every trade in the last two weeks, on all 602 symbols holding mark bars, the bench checked a
stop against bars that stopped in July, found no breach in a window it did not cover, and recorded a
full-hold winner. **A stale cache silently disabled the stop loss** — in the flattering direction, with
the substitution counter (`stop_source`) reporting `'mark'` for those trades because it too asked
which cache the symbol was *in* rather than which series *answered*.

Fixed by choosing the series against the trade's window: mark where it spans the trade, last-price as
the stated fallback, and `'none'` — unmeasurable, drop the trade — where neither does.

**How much it moved, measured rather than asserted.** These are the same runs, before and after:

| | before | after |
|---|---|---|
| DEEP, simulated trades | 18,669 | 18,413 |
| DEEP CAGR / maxDD | +39.9% / 20.3% | +43.4% / 20.3% |
| FULL, simulated trades | 77,080 | **128,784** |
| FULL mean per trade | +1.41 bps | **−5.45 bps** |
| FULL CAGR / Sharpe / maxDD | +64.5% / 1.50 / **55.4%** | +145.6% / 1.76 / **36.6%** |

The sample grew by 51,704 trades because the old guard dropped every symbol missing from the
last-price cache outright, including symbols that had mark bars all along — one defect hiding another.
The 55.4% drawdown quoted in the first version of section 3b was wrong; 36.6% replaces it.

**The uncomfortable part.** Section 3b's numbers were produced, written down, and superseded within
the same hour by a defect found immediately after. Three separate account-level tables for one edge in
one day, each internally consistent. The correct posture is not "the third one is right" — it is that
**account-level figures from this bench are not yet stable enough to decide anything**, and the
per-trade burn-in is what the risk settings should be argued from until they are.

---

## 3d. The burn-in is measuring two different strategies at once

With the mark cache refreshed, the bench's disagreement with the account got *worse*: **2026Q3 =
+62.4% modelled** against the real account's **−7.4%** over the same window, and post-spike FULL now
reads +712% CAGR at Sharpe 3.67 with one losing month in eleven. Numbers like that are a symptom,
not a result.

Survivorship was checked first and **cleared**: only 10 of the 582 bench symbols are no longer
listed, and removing them moves nothing (174.7% → 165.2% CAGR, 2026Q3 goes *up*). Not the cause.

Then the cheap check that should have come first — do the two even trade the same names? Every live
entry carries symbol, side and timestamp, and `funding_signal_asof` reads off-grid, so this is direct.
**65 live entries (49 closed + 16 open):**

| bench signal at the live entry instant | |
|---|---|
| same side | 37 (57%) |
| opposite side | **0** |
| no signal at that moment | 10 (15%) |
| **no funding history in the cache at all** | **18 (28%)** |

and **44 of 65 (68%) are outside the DEEP universe** the strategy was validated on.

The 28% is the finding. Those symbols — `FWDIUSDT`, `FLEXUSDT`, `BNCUSDT`, `BSPUSDT`, `BRKBUSDT`,
`DOSUSDT` — have **no cache file at all**, and they are absent from the 573-perp listing snapshot
taken 2026-08-07. They are **perps listed within the last week**. Live reads
`GetAllFundingRates` from the API and picks them up the moment they exist; the research substrate
cannot see them, and never could.

That is the real answer to the book-size puzzle this document has chased all day. Live routes 16
where the bench finds 4 because **live's candidate pool contains a class of symbol the bench has no
data for** — and new listings are exactly where funding extremes are largest, which is precisely what
a 2 bps funding-momentum threshold selects for.

**Split the live P&L on it and the burn-in stops being one measurement:**

| | n | mean | median | win | stops | total |
|---|---|---|---|---|---|---|
| new listings (no history) | 11 | **+444.0 bps** | +71.2 | 63.6% | 9.1% | **+$7.56** |
| symbols the bench can see | 38 | **−59.0 bps** | +5.1 | 50.0% | 23.7% | **−$4.96** |

**The entire positive result of the scored configuration lives in 11 trades on symbols nobody
validated, while the 38 trades in the tested universe are net negative.**

Do not read that as "new listings are the edge". n=11, three trades carry the group (+2555, +2290,
+1412 bps), the largest is 58% of it, and the one stop hit −1626. That is a capped-downside,
uncapped-upside payoff on the most volatile instruments on the exchange, measured eleven times. It
supports no conclusion in either direction.

What it does establish is narrower and more serious: **the burn-in's headline figures — +54 bps/trade,
53.1% win, "CONSISTENT / PASS" — are a blend of two populations that behave nothing alike.** The
frozen criteria were derived on one of them and 28% of the sample comes from a class that was never
in the derivation at all. The PASS verdicts are not wrong so much as **not about the thing they name**.

**Two follow-ups, and the first is not a research question.**

1. **Should live trade instruments listed days ago, with no history, at a 1600 bps stop?** Nothing
   ever decided that it should — it is a consequence of reading the universe live from the API with
   `MinAdvUsd = 0` and no listing-age filter. That is a real-money question for the operator.
2. Backfill funding history for the ~214 symbols live sees and the cache does not, so the bench can
   at least model the population it is being judged against.

---

## 3e. There was no divergence — the gate itself was wrong

Sections 3b–3d all chased one number: the bench modelling a strongly positive current quarter while
the real account was **−7.4%**. The gate set for "the bench can be trusted again" was that it must
reproduce **the sign of the live window**.

**That gate was not achievable by any honest model, and it should never have been set.** It asks a
long-run mean to match a 22-day sample of a fat-tailed strategy.

Resampling the model's own 22-day outcomes in the live era (20,000 windows):

| 5% | 25% | median | 75% | 95% |
|---|---|---|---|---|
| −14.6% | −10.6% | **+7.2%** | +16.7% | +33.5% |

**37% of 22-day windows in the model lose money, and the live −7.4% sits at the 27th percentile of
the model's own distribution.** Unremarkable. The account and the model do not disagree; a
point estimate was being compared against a mean.

**The correct gate is statistical**, and by it Stage 0 is met as far as n allows: the bench now sees
the universe live trades (blindness 28% → 0%), holds a comparable book (6.6 → 9.3 in the live era
against 16, sampled before entries and ceiling-bound near 14), agrees with live on 84% of the same
trades' signs, and places the live result inside its own distribution.

**What this also retracts.** Section 3d's split — priceable trades +155.5 bps, unpriceable −342 bps —
was read as evidence that missing price history marks thin, expensive instruments. Checking *why*
each trade was unpriceable removes that reading: five of six are trades whose 48h window simply ends
after the caches do (08-14/08-15 against data through 08-13 23:00) and one is a funding gap. The
unpriceable set is dominated by the **most recent** trades, which in this sample happen to contain
four stop-outs. **Recency, not thinness.** The skip-in-silence defect is real and worth counting; the
story attached to its magnitude was not.

Same for the new-listings split. With funding history backfilled, 28% of entries are no longer
invisible, and the claim that week-old listings "carry the entire positive result" was an artefact of
splitting on a cache gap that has since been filled.

**Three retractions in one document, all of the same shape:** a real defect was found, and a causal
story was attached to its magnitude before the mechanism behind each data point was checked. The
defects were all genuine. The stories were the error.

---

## 3f. The book tilt is real, is not a risk on this evidence, and the caveat matters more than the result

Live was observed at −49% net of gross, then −80% — a $133 net short on a $288 account, 46% of equity
in one direction on a strategy validated as market-neutral. The model says that is ordinary: mean
|net| 31.9%, **p95 = 100%**, outside the declared 20% limit 44.5% of the time. The strategy is neutral
at the ENTRY BASKET and has never been neutral as a book.

So the question is not whether it looks wrong. It is whether it costs anything. Splitting all 1,238
modelled periods by the tilt measured BEFORE that period's entries:

| book state | periods | mean period return | sd |
|---|---|---|---|
| within the limit (\|net\| ≤ 20%) | 687 | +0.0352% | 0.442 |
| heavily tilted (\|net\| ≥ 80%) | 128 | +0.0078% | **0.445** |

**Volatility is identical — a ratio of 1.01 — and the correlation between tilt and the magnitude of
the period's return is +0.030.** The gap in mean is 0.027pp against a standard error of 0.039pp on 128
samples, i.e. indistinguishable from noise.

The mechanism is unglamorous: sixteen positions of ~$10 with 1600 bps stops move on their own
idiosyncratic news, and the market-wide factor a directional book is supposed to import never gets
large enough to matter at that scale.

**THE CAVEAT IS THE POINT.** A directional book's risk is realised in a correlated crash, and three
years of history contain few of them. Absence of an effect in this sample is not evidence of absence
in the tail — it is evidence that the sample is the wrong place to look for it. What this measurement
licenses is "do not spend effort neutralising the book on these grounds"; what it does not license is
"the book carries no directional risk".

Taken with 3e above — where enforcing book-level neutrality made every metric worse AND raised the
tilt, because shrinking the offending side shrinks the denominator — the position is: leave it,
name it honestly, and stop calling `maxNetExposurePctOfGross` a book invariant.

---

## 4. Capacity: the ADV convention permits orders larger than the book

The 2%-of-ADV rule used by both the live sizer and the bench allows an order **larger than all
resting liquidity within 1% of mid on 57 of 79 symbols** (median 2.76x, up to 21.7x on thin names).
Measured against `book_depth_cache`, first-bind equity:

```
2% of ADV (the rule in use)          $16,847,335
100% of resting depth within 1%         $805,409
 25% of resting depth within 1%         $201,352
```

Both frames are correct for different legs: entries are post-only maker and therefore
participation-limited (~$16.8M), while a stop exit can escalate to taker and is impact-limited
(~$200k). Most trades close on a stop, so the tighter number governs. Capacity is **~700x** the live
account, not the ~59,000x an ADV-only reading gives.

---

## 5. Data substrate

Two caches had **no writer at all** — filled once by hand-run scripts since deleted, while the
architecture guide still pointed at them. Found by measuring content age, not mtime:
`binance_oi_cache` 184h stale, `premium_index_cache` 305h, **every file frozen at the same instant**.

> A cache whose files all stop in the same instant did not go stale gradually. Its writer died.
> That signature distinguishes the two cases faster than anything else.

Replaced by `ops/refresh_vision_caches.py` (incremental, no hardcoded dates, appends **by column
name** because `binance_oi_cache` holds four incompatible layouts across 605 files).

Two datasets never previously held were ingested and screened via `ops/ingest_microstructure.py`,
which downsamples to hourly **at ingest** — raw `aggTrades` is ~624k rows per symbol-day:

* **book depth** (627k hourly rows, 79 symbols, 1 year) — no signal. Adds −0.3% against the same
  composite without it.
* **order flow** (480k hourly rows, 40 symbols, 20 months) — no signal. Showed **+18.3%** in a
  180-day window and **−0.6%** once deepened to 730 days.

Both negatives are scoped: they say hourly microstructure does not predict the **48h** holding-period
return this edge trades. These are minutes-scale phenomena queried on an 8h grid.

---

## The pattern worth keeping

Every defect here was **internally consistent and described the wrong object**. None was caught by a
test, an alert, or a health surface — all of which stayed green throughout.

What caught them, every time, was comparing an instrument against something outside itself:

* the ledger against the **exchange**;
* the bench's book against the **live book**;
* the ADV convention against **measured depth**;
* a cache's freshness against its **own last row** rather than its file mtime;
* two composite variants against **each other**, which exposed that one source had no data.

And one rule earned three times in a single day: **a headline number that survives every aggregate
check can still die on decomposition.** Quarter decomposition killed the regime gates, book depth
and order flow after each had passed a t-stat, a correlation check and a return-per-drawdown
ranking.
