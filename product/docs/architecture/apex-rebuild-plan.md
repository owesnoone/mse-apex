# APEX rebuild plan — 2026-08-04

## Where we actually stand

Three facts established 2026-08-04, all measured, none assumed:

1. **The reference bench is dishonest.** `SimulateEdgeLib` samples the catastrophe stop only every 8h;
   the real median time-to-stop is 1.69h, so it is blind to **78.5%** of stop events. Every number
   derived from it — Sharpe 10.74, CAGR 1259%, +238.5 bps/trade, and every stop/threshold decision
   justified against them — is inflated.
2. **The live edge is disproven as built.** Replayed at 1h resolution, directional funding harvest is
   negative at **every** stop width (-23 to -96 bps/trade). The corrected model (92.0% stop / 8.0%
   survive) matches live reality (88.5% / 7.3%), which is what makes the correction credible.
3. **But the carry signal is real.** +21.6 bps per 48h hold, se 2.0, t≈10.8, positive on 83% of
   trades. It is drowned by unhedged price noise ~5x its size. **Market-neutral is the only structure
   that can harvest it.**

Also measured: **$22.88** of real account loss was never attributed to any trade before 2026-08-04
(legacy horizon closing EdgeLibrary positions unrecorded). That leak is now closed.

**Therefore this is not a tuning exercise. The instrument, the edge list, and the execution model all
have to be rebuilt, in that order.** Tuning parameters against a broken bench is how we got here.

---

## Phase 0 — Stop compounding the error (days)

- **Decision required from the operator: halt new directional entries.** Every new
  `funding_harvest` position is opened on a measured-negative expectation. Existing positions run
  to their natural exit. This is a trading decision, not an engineering one.
- Keep services, telemetry, ledger, and reconciliation running — we still want the fill data.
- Freeze parameter tuning on the directional edge permanently. There is nothing to tune; it is
  negative across the whole range.

**Gate to Phase 1:** operator decision recorded.

---

## Phase 1 — Build an honest instrument (the long pole)

Nothing downstream is trustworthy until this is done. Ordered by dependency.

### 1.1 Calibrate the execution simulator from our own fills
We hold **2,221 real fill events** (`el_fill_events.jsonl`) plus 300+ closed trades with real entry
and exit prices. Almost nobody backtesting this market has their own execution record. Extract:
- maker fill probability vs distance-from-touch, per spread regime
- real slippage distribution by close reason (already known: stops realise **-114.7 bps** against a
  -75 bps stop, a ~40 bps gap)
- post-only rejection rate vs book state (measured 53-58%, structural on 1-tick spreads)
- entry latency distribution (measured: mean 84.9s to fill)

Output: a cost/fill model grounded in our own execution, not an assumption.

### 1.2 Backfill 1h klines across the full universe
Current coverage: **46% of symbols, ~67 days median**. Needed: full funding universe, full depth.
Without this the corrected engine can only be validated on a subsample. This is infrastructure work,
not analysis, and it blocks everything.

### 1.3 Rebuild the engine at 1h resolution
- Intra-bar stop detection from high/low (the single biggest fidelity fix)
- Funding, fees split maker/taker by close reason, borrow where applicable
- Fill model from 1.1 rather than "assume filled"
- **Conservative-by-construction rule: any unmodelled effect must move results DOWN.** The 8h
  sampling violated this — coarseness manufactured winners.

### 1.4 Re-derive every reference number
Rewrite `edge-registry.md` with honest figures. Expect large downward revisions. Update the
regression guard constants. Explicitly mark which historical decisions were made on inflated numbers
(stop 150→75, threshold 5→3, trailing-MFE removal, both post-stop-cooldown verdicts).

### 1.5 Trials ledger with multiple-testing correction
We have been testing hypotheses one at a time and judging each at p<0.05. After 20 tests, one looks
significant by chance — exactly the cross-exchange pattern (alive at n=1308, dead on IS/OOS). Track
every hypothesis ever tested and apply a Deflated Sharpe Ratio / White's Reality Check adjustment.
Cheap to build, and it is the difference between research and self-deception.

### 1.6 Strategy abstraction
Express a hypothesis as `data source → signal → target portfolio → execution` in config, not as a new
bespoke script. Today `SimulateEdgeLib` can only represent one edge shape, so every other hypothesis
gets its own one-off code with its own bugs. Until this exists we cannot search a hypothesis space at
all, only test hand-picked guesses.

**Gate to Phase 2:** corrected engine reproduces live reality within tolerance on a held-out period.
If the bench cannot predict our own live results, it is not ready to judge new edges.

---

## Phase 2 — Re-validate what we think we know

### 2.1 Hedged funding harvest — highest priority, data is ready
Short perp + long spot cancels the price term and leaves the carry. `spot_kline_cache` holds
**133 symbols × ~1005 days**, every one overlapping the funding universe. This directly tests whether
the real +21.6 bps carry survives once its dominant risk is removed. (Note: previously believed to be
~8 months of data; it has since deepened to 33 months.)

### 2.2 Cash-and-carry re-test at honest resolution
Already proven (IS +166 / OOS +207 bps, t=5.63) but on the old engine. Re-run corrected. Structurally
this is the same market-neutral shape as 2.1 and shares its execution requirement.

### 2.3 Re-open verdicts that the broken engine produced
Some rejections may be artifacts: post-stop cooldown (rejected, then reversed, then adopted),
trailing-MFE (removed), signal decay, funding velocity. Re-judge on the corrected engine — with the
trials ledger counting these as new tests.

**Gate to Phase 3:** at least one structure survives the full six-point proof bar on the corrected
engine, with multiple-testing correction applied.

---

## Phase 3 — Systematic edge search

**Hard filter, derived from measurement:** directional alt positions carry ~100+ bps of noise per
48h. Any signal worth less than that is undetectable no matter how much data is collected. So the
search space is not "what predicts price" but **"what risk can be cancelled"**:

| Structure | Data status |
|---|---|
| Perp–spot basis | `spot_kline_cache` 133 syms × 1005d — **ready** |
| Calendar / dated futures | `quarterly_kline_cache` BTC+ETH only — hard universe ceiling |
| Cross-venue price dislocation | `bybit_kline_cache` 281 syms — untested |
| Cross-venue funding | tested 2026-08-03, **dead** (t=1.19, IS/OOS unstable) |
| Pairs / cross-sectional neutral | derivable from existing klines |
| Options-implied vs realised | `deribit_options_cache` 15 rows — too thin, needs collection |

Everything here needs two-leg execution, which is the Phase 4 dependency. That barrier is also a
moat: it filters out competitors who only trade one leg.

---

## Phase 4 — Execution infrastructure (the real build)

**Spot leg does not exist anywhere in this codebase.** Every market-neutral structure above is
unexecutable without it. Required:
- Binance spot account, keys, balance and fee model
- Two-leg order placement with leg-risk management (what happens when one leg fills and the other
  does not — this is the main new failure mode, and it is a genuine risk of ending up naked)
- Ledger extended to two-leg positions with combined PnL attribution
- Reconciliation extended so the same "phantom position" class of bug cannot recur across two venues
- Borrow/margin cost modelling for the spot side

This is the largest single work item in the plan and it gates all realistic returns.

---

## Phase 5 — Risk, sizing, leverage

**Principle: leverage is safe in proportion to the risk you have cancelled, and only that.**

- Directional alt position: residual risk ~100+ bps per hold → **leverage 1x or less, or don't trade
  it at all**. This is what the current system does wrong.
- Market-neutral basis position: residual risk is basis noise, an order of magnitude smaller →
  meaningful leverage is defensible, and is where the return actually comes from.
- Sizing: fractional-Kelly on the *measured* edge distribution, not the bench's, and capped well
  below full Kelly given parameter uncertainty.
- Keep and extend what already works: circuit breaker (15% drawdown), per-edge and portfolio
  concurrency caps, correlation-aware sizing, gross-exposure gate on real equity, anti-whipsaw
  cooldown, capacity decay and per-symbol ADV cap.
- Add: leg-risk limits, per-venue exposure limits, funding-rate regime kill-switch.

**Honest expectation setting.** A well-executed market-neutral carry book earns on the order of
**tens of percent annually unlevered**, scaling with leverage and capital — not 1259% CAGR. That
number was an artifact. Anyone promising the artifact number is selling something. The real levers,
in order of impact: (1) getting the structure right (hedged, not directional), (2) capital, (3)
leverage on genuinely-neutralised risk, (4) execution quality.

---

## Phase 6 — Relaunch live

Staged, with pre-registered criteria at each gate (see `burn-in-measurement-protocol.md` for the
pattern — criteria written before the data exists):
1. Paper on the corrected engine — does live paper match bench prediction?
2. Minimum real size — does real execution match paper?
3. Scale in steps, each gated on the previous step's measured result, never on a forecast.

**No step is passed on a point estimate alone.** Every gate needs n, an interval, and a
pre-registered threshold.

---

## Phase 7 — Continuous operation

- **Live↔bench divergence monitor.** Continuously compare realised fills and PnL against what the
  bench predicted; auto-recalibrate cost/slippage; alert on divergence beyond threshold. This is the
  control that would have caught the 8h artifact in days instead of three weeks.
- Periodic re-validation of every live edge on fresh data.
- Capacity monitoring as size grows.
- Every parameter change re-enters the trials ledger.

---

## What we will deliberately NOT try to be

Fastest (Windows box on REST polling), largest, or best-funded on data (order-book depth history
cannot be bought here). Competing on those loses. The defensible position is **honest
medium-frequency relative-value research with an execution simulator calibrated on our own fills** —
a combination that is rare precisely because it is unglamorous and requires admitting when an edge
does not work.

## Sequencing summary

```
Phase 0  halt directional entries            [operator decision]
Phase 1  honest instrument                    [blocks everything]
   1.1 calibrate sim from own fills           [data ready]
   1.2 1h backfill full universe              [infrastructure]
   1.3 rebuild engine at 1h                   [depends 1.1, 1.2]
   1.4 re-derive all references               [depends 1.3]
   1.5 trials ledger                          [independent, cheap]
   1.6 strategy abstraction                   [enables Phase 3]
Phase 2  re-validate known
   2.1 hedged funding harvest                 [data ready — highest value]
   2.2 cash-and-carry corrected
   2.3 re-open broken-engine verdicts
Phase 3  systematic relative-value search     [depends 1.6]
Phase 4  spot leg + two-leg execution         [largest build, gates returns]
Phase 5  risk / sizing / leverage             [depends 2, 4]
Phase 6  staged relaunch                      [gated, pre-registered]
Phase 7  continuous live↔bench loop
```

**Cheapest high-value starting points, in order:** 1.1 (own-fill calibration — data already sits on
disk), 2.1 (hedged carry test — data already sits on disk), 1.5 (trials ledger — small, prevents the
next self-deception). All three can begin immediately and none depends on the 1h backfill.
