# Measured surface — what has already been tested, so it is not tested again

> **READ THIS BEFORE RUNNING ANY PARAMETER SWEEP.** Every configuration below has been measured on
> the corrected bench and logged to `storage/research/trials_ledger.jsonl`. Re-running one costs a
> trial, raises the bar for everything else, and buys a number that is already on this page.
>
> If a row here is missing the axis you care about, add it — do not start a private sweep whose
> results end up in a chat log and are lost. This file and the trials ledger are the two places
> research results live.

> ## ⚠ EVERY ACCOUNT-LEVEL NUMBER BELOW IS OPTIMISTIC — corrected 2026-08-27
>
> Stop slippage stopped being a guess. `calibrate_costs.py` had been waiting at n=24 of 30 usable
> stop closes **at the live 1600 bps width**; on 2026-08-23 it reached **n=33** and emitted:
>
> | | mean | median | p90 | sd |
> |---|---|---|---|---|
> | measured slippage @1600 | **+109.6 bps** | +73.6 | +243.5 | 227.1 |
> | previously modelled | 35.0 | | | |
>
> `round_trip('stop')` goes 45.0 → 119.6. On the incumbent, at account level:
>
> | | CAGR | Sharpe | maxDD | t_NW | losing quarters |
> |---|---|---|---|---|---|
> | as this page was written | 53.1% | 1.09 | 23.5% | 1.83 | 3/12 |
> | **honest cost** | **39.9%** | **0.90** | **25.6%** | **1.51** | **4/12** |
>
> **−13.2pp CAGR and −0.32 t_NW.** The incumbent's honest account-level t_NW is **1.51**, not 1.91
> or 1.86. Read every table below with that haircut in mind; they have not been re-run.
>
> This is the instrument becoming honest, not the edge decaying — `stop_slippage_pending_n24`
> forecast exactly this event, and forecast it too small.
>
> **Two things made it nearly invisible, both fixed:**
> * `Bench._trade`'s memo key did not include the cost model, and the cache lives on `data` rather
>   than on the Bench instance. Comparing 35 bps against 109.6 returned *identical* CAGR, Sharpe,
>   drawdown and t_NW to two decimals. **When a change that must move numbers moves none, suspect
>   the cache before believing the null.**
> * `portfolio_sim.simulate()` never called `load_calibration`, so whether a figure carried the
>   honest cost depended on which script produced it — `hunt.py` and `edge_engine` called it,
>   `churn_filter` and `slot_nw` did not. It is now called inside `simulate`, **keyed on the stop
>   width being simulated**: a sweep gets the measurement at 1600 and correctly falls back to 35.0
>   elsewhere, because slippage at a 75 bps stop and at a 1600 bps stop are different quantities.

> ### Re-checked on the honest cost, 2026-08-27 — NO PARAMETER CHANGE WARRANTED
>
> `resweep_honest_cost.py`, stop fixed at 1600 so the measured slippage applies to every point:
>
> | axis | best on return / Sharpe | maxDD | verdict |
> |---|---|---|---|
> | thr | **3.0** — CAGR 47.3%, Sharpe 1.01, t_NW 1.67 | **35.7%** | breaches the 30% circuit breaker |
> | slots | **12** — CAGR 53.9%, t_NW 1.76 | **33.3%** | breaches |
> | slots | **28** — Sharpe 1.14, t_NW 1.81 | **41.9%** | breaches badly |
> | hold | **8** — Sharpe 1.04, t_NW 1.75, negQ 3/12 | 24.0% | inside; the only real candidate |
> | **live (thr 2 / hold 6 / slots 16)** | 40.6% / 0.91 / t_NW 1.53 | **25.6%** | — |
>
> **The incumbent is the drawdown minimum on every axis except hold=8.** Everything that beats it on
> return buys that with drawdown past the automaton — so those backtest returns are not realisable,
> because the breaker halts entries before they are earned. The live config survives the 3× cost
> correction not by being the return maximum (it is not) but by being the only point inside the risk
> limit. That is a different reason than the one it was originally chosen for.
>
> hold=8 is better on Sharpe, drawdown, t_NW and losing quarters, worse on CAGR (35.5 vs 40.6) and
> markedly more concentrated (topQ 39% vs 27%). Nothing on any axis approaches the empirical bar of
> 3.38 — the highest t_NW anywhere in the sweep is 1.81. Consistent with the pre-correction finding
> that 56h/64h are a flat better-on-risk region rather than a peak.
>
> **The stop-width axis is NOT sweepable and will not become so.** Slippage is measured only at 1600
> (34 live stop closes there, 1 at 150). Every other width falls back to 35.0 bps, so the live
> setting would carry a ~75 bps handicap its neighbours do not and the table would point at a wider
> stop purely because that point has no evidence. Measuring another width requires trading at it.

> ### hold=8 through the full gate, 2026-08-27 — REJECTED, no change
>
> The only candidate that survived the honest-cost re-sweep, run through `verify_candidate.py` (now
> axis-agnostic) with the live checkpoint attached. Checkpoint PASSED — 99.4% coverage, 95.5% sign
> agreement against a 94.9% baseline — so the comparison is about the world this account trades in.
>
> | | CAGR | Sharpe | maxDD | t_NW | negQ |
> |---|---|---|---|---|---|
> | hold=4 | 30.6% | 0.96 | 29.2% | 1.58 | — |
> | **hold=6 (live)** | **40.6%** | 0.91 | 25.6% | 1.53 | 4/12 |
> | hold=8 | 35.5% | **1.04** | **24.0%** | **1.75** | **3/12** |
> | hold=10 | 36.6% | 0.93 | 29.0% | 1.57 | — |
>
> Better on Sharpe, drawdown, t_NW and losing quarters. **The quarter table shows why that is not a
> lift:** 2026Q2 −11.0% → +2.4% and 2024Q2 −4.7% → +2.8%, paid for by 2026Q3 +38.1% → **+11.5%** and
> 2025Q3 +25.6% → +15.4%. Two quarters bought with two quarters — the same shape that rejected the
> OI-churn gate four days earlier.
>
> **Nothing on the axis clears any bar**: highest t_NW is 1.75 against an empirical 3.38 and a Šidák
> 4.425. Consistent with the long-standing reading that 56–64h is a flat better-on-risk region rather
> than a peak. The hold axis is closed.

> ### The model-vs-account gap decomposed, 2026-08-27 — it is not uniform mispricing
>
> The checkpoint reads model −46.4 bps against the account's +18.7 on the same trades, a gap that was
> also ~67 bps *before* the cost correction. Decomposed component by component on 158 paired trades:
>
> | | n | live − model | t |
> |---|---|---|---|
> | hold-expiry (both agree) | 124 | **+2.3 bps** | +0.15 |
> | stop (both agree) | 28 | **−131.7 bps** | **−3.26** |
> | model stopped, account HELD | 5 | **+1497.3** | +6.17 |
> | account stopped, model held | 1 | −1459.3 | — |
>
> **On ordinary trades the model is right.** Price −2.1, carry +4.4, entry price 7.9 bps apart, none
> significant. There is no broad pricing error to chase.
>
> The aggregate gap is two opposing effects on small subsets:
>
> * **The model still books stop exits ~132 bps better than the account gets them**, even after
>   adopting the measured 109.6 bps slippage. Same phenomenon the calibration measures from the other
>   side (109.6 vs 133.7 on different populations, n=33 vs 28) — so the bench may still be ~20 bps
>   light on stops, which is inside the noise at this sample.
> * **The model stops out trades the account rode to expiry — 5 of 158, each worth ~+1,500 bps.**
>   That is ~+47 bps on the mean by itself, and it is the larger term. A false stop in the model is
>   not a mispriced trade, it is a different trade.
>
> **Suggestive, not established.** The 5-versus-1 asymmetry is six observations; under a fair split
> that is p ≈ 0.11. What is established is the magnitude and the mechanism's plausibility: the model
> detects stops on 1h MARK bar extremes, while the account needs the mark to reach the level *and* an
> order to fill. An intrabar wick that the account never traded through would produce exactly this.
> Worth measuring properly before anything is changed — and nothing has been.

> ### It has now been measured, 2026-08-27 — and it pointed the wrong way
>
> `product/research/false_stop_audit.py` took every disputed trade to **1-minute mark bars from
> data.binance.vision**, 60× the model's resolution and the same series the exchange evaluates the
> stop against. The wick hypothesis above is not what was happening.
>
> **The model never manufactured a stop. Zero of six disagreements were denied at 1m.** What it does
> instead is go BLIND, and score blindness as survival:
>
> | | n | what it is |
> |---|---|---|
> | model and account agree | 152 | 28 stop, 124 hold-expiry |
> | **model BLIND — no price series spans the trade** | **18 (10.2%)** | scored as hold-expiry survivors, on no data |
> | genuine disagreement | 6 | every one confirmed as a REAL breach at 1m |
>
> Of the 18 blind trades, **five really stopped** — ONTUSDT breached its 1600 bps stop for 408
> minutes, EDENUSDT 118, ONGUSDT 117, BMTUSDT 70. Every one was booked in the model's favour.
>
> **Root cause, one line.** `Data.stop_hit_ms` returns `None` for both *"never breached"* and *"no
> series covers this window"*, and its own docstring says callers must decide.
> `Bench._trade_uncached` decides — it refuses the trade, and has since 2026-08-14.
> **`Bench._trade_hours` did not.** The backtest calls `_trade`; the live gate
> (`live_checkpoint.compare`) calls `_trade_hours`. So the one comparison that judges the model
> against the real account was the only path running without the guard, and its blindness surfaced
> as agreement. Fixed 2026-08-27 in `_trade_hours` and mirrored in `checkpoint_decompose`.
>
> **What the fix moved, on the live gate:**
>
> | | before | after |
> |---|---|---|
> | model mean vs account, same trades | −46.4 vs +18.7 bps (**gap 65**) | −17.3 vs +14.0 (**gap 31**) |
> | sign agreement | 94.9% | **95.6%** |
> | exit-reason agreement | — | 96.2% |
> | held out as newer than the data | — | 18 (10.2%), under its own ceiling |
>
> **The residual six are fully accounted for:**
> * 3 are the pre-fix live mechanisms — TSTUSDT and HFTUSDT phantom evictions, RVNUSDT the −5022
>   post-only trap (a real 7-minute breach its own tracker recorded at 1813 against a 1600 stop).
>   All before the 2026-08-21 StopLatched deploy, and the audit re-confirms that fix holds:
>   **breach-without-stop is 3 of 121 before it and 0 of 56 after.**
> * 3 are **entry-price flips**, and this is the one genuinely new finding. ACEUSDT and MOVEUSDT
>   breach the stop measured from the *model's* entry and never touch it from the *account's actual
>   fill* — 0 breach minutes at 1m, their own trackers peaking at 1307 and 1565 against 1600.
>   GASUSDT is the same defect in reverse: no breach from the model's entry, a real 73-minute breach
>   from the fill, and the account stopped.
>
> **Entry-price sourcing is a noise term on an ordinary trade and a coin flip on one near its stop.**
> The model prices entry at the 8h funding print's mark; the account prices it where it filled. The
> decomposition measures that gap at 7.9 bps (t=−0.55) on hold-expiry trades — nothing. But the stop
> is a *threshold*, so on a trade sitting within single-digit bps of it the same nothing decides
> between −1600 bps and a full hold. **3 of 168 live trades (1.8%) flip on it, each worth ~1500 bps.**
> Nothing has been changed for this; it is a measurement, and the fix is not obvious — the model
> cannot know a fill price it did not get.
>
> **A claim made and withdrawn the same day, recorded because the method is the lesson.** The audit's
> first version scored each disputed trade at `max(breach_vs_model_entry, breach_vs_account_entry)`
> and concluded that "the account under-samples its own stop" — ACEUSDT breaching for 2 minutes
> against a live decision loop measured at a ~2–3.5 minute cadence (median 190s between fill
> resolutions) was a persuasive story, and the cadence figure is real. It was wrong. Taking a max
> over two entry bases compares one trade's stop against another trade's entry. Scored against the
> account's own fill, the number of breaches the account missed is **zero**.
>
> **Still open and unexplained by any of this:** stop exits price **−133.7 bps worse than the model
> (n=28, t=−3.26)** even after adopting the measured 109.6 bps slippage. The bench remains ~20 bps
> light on stops at this sample.

> ## ⚠ THE HISTORY IS 27 QUARTERS NOW, NOT 12 — and the incumbent loses in 15 of them
>
> The caches never began at each symbol's listing; they began on the day somebody first ran a
> download. `funding_cache` and `mark_price_cache` both piled ~100 symbols on **2023-10** and
> `kline_cache` 20 on **2024-05**, while `premium_index_cache` had reached **2020-09** the whole
> time — the proof, sitting on disk, that the data went back further. `ops/backfill_history.py`
> extended all three backward from data.binance.vision on 2026-08-27: 2020Q1 → 2026Q3.
>
> **Do not quote the full-history run. It is a bankrupt account, not a measurement.** At the live
> configuration on $290 the equity falls to **$80.98 by 2021Q4**, at which point 5.31% of it is $4.30
> against a $5 exchange floor, **83,208 entries are blocked**, and every quarter from 2022Q1 to
> 2026Q3 prints exactly **+0.0%**. Read naively that says the edge died in 2022. It says the simulator
> ran out of money in 2021. `portfolio_sim.simulate` now returns `starved_from` and prints a loud
> warning, because every caller that sweeps without a `since_q` is exposed to this.
>
> ### Era by era, each year on FRESH capital
>
> | year | symbols | $290 account (real) | $100k (floor-free) |
> |---|---|---|---|
> | 2020 | 63 | −39.0% (dd 40.0%) | **−34.5%** |
> | 2021 | 96 | −46.4% (dd 51.1%) | **−34.8%** |
> | 2022 | 115 | −22.1% (dd 25.4%) | **−9.7%** |
> | 2023 | 188 | −11.4% (dd 15.2%) | **−7.3%** |
> | 2024 | 314 | +3.7% (dd 16.2%) | **+25.1%** |
> | 2025 | 533 | +40.7% (dd 32.9%) | **+51.7%** |
> | 2026 | 747 | +32.3% (dd 27.6%) | **+22.8%** |
>
> **Four losing years, then three winning ones**, and the turn coincides with the universe going
> 96 → 747. Era and breadth are confounded there, so the table alone cannot say which one matters.
>
> ### The confound broken: it is not breadth, it is WHICH names
>
> Hold the universe fixed at the **96 symbols that already existed in 2021** and re-run the winning
> years on them:
>
> | year | full universe | the 2021 names only |
> |---|---|---|
> | 2024 | +25.1% | **+0.6%** |
> | 2025 | +51.7% | **−5.2%** |
> | 2026 | +22.8% | **−0.6%** |
>
> Same years, same signal, same everything but the instruments. **The edge does not exist on the old
> names in any era, including the ones it wins overall.** So the 2020–2023 losses are not a regime
> verdict on the signal — those years only *contain* old names.
>
> ### Where it does live: listing age (`test_listing_age.py`, 2024Q1+, floor-free)
>
> | configuration | CAGR | acct t | topQ | avg open |
> |---|---|---|---|---|
> | incumbent, no age gate | **44.1%** | 1.54 | 26.8% | 13.8 |
> | YOUNG only (<270 prints) | **41.3%** | 1.43 | **61.7%** | 9.6 |
> | MIDDLE (270–540) | 15.2% | 1.31 | 23.6% | 6.2 |
> | OLD only (≥540 prints) | 9.1% | 0.82 | 38.4% | 12.0 |
> | age ≥30d as of entry | 8.2% | 0.78 | 17.0% | 13.4 |
> | age ≥90d as of entry | 5.6% | 0.58 | 34.1% | 12.7 |
>
> **The young cohort alone reproduces 94% of the return (41.3 of 44.1) on 9.6 of 13.8 slots.**
>
> ### But "young" is not "new" — measured in DAYS, the newest names LOSE
>
> A print stopped being a fixed unit of time when much of the universe moved off 8h funding, and the
> short intervals cluster on exactly these new listings, so the print-count rows above label a
> heterogeneous cohort. Re-measured on days since first print, same window, same capital:
>
> | window | CAGR | acct t | topQ | avg open |
> |---|---|---|---|---|
> | first **7d** only | **−10.2%** | −1.68 | 24.7% | 1.0 |
> | first **30d** only | **−9.6%** | −0.49 | 23.1% | 4.6 |
> | first **90d** only | **+39.4%** | 1.39 | 61.5% | 9.6 |
> | after 90d only | +4.8% | 0.52 | 33.4% | 12.7 |
>
> **The first week loses and the first month loses; the first ninety days earn almost everything.**
> So the return is not in the newest listings — it sits in the band between, and the obvious reading
> ("brand-new perps are the edge") is contradicted by this project's own data.
>
> The two disjoint cohorts nearly reconstruct the whole: 39.4% + 4.8% against the incumbent's 44.1%.
>
> **And the cumulative rows hide a slot-competition effect.** `age ≥ 30d` contains the entire
> productive band and still earns only 8.2% — because with 16 slots ranked on `|funding|` the older
> names crowd the band out: that row holds **13.4** open positions against the first-90d row's
> **9.6**. Ranking by funding extremity does not preferentially select the cohort that pays.
>
> ### Disjoint bands — where it actually is
>
> | band | CAGR | Sharpe | maxDD | acct t | topQ | negQ | open |
> |---|---|---|---|---|---|---|---|
> | 30–60d | 8.2% | 0.56 | 18.7% | 0.91 | 17.5% | 3/11 | 2.7 |
> | 60–90d | 23.5% | 0.80 | 17.6% | 1.31 | **61.8%** | 4/11 | 2.0 |
> | **30–90d** | **31.8%** | **1.26** | **15.1%** | **2.05** | 34.8% | **1/11** | 5.6 |
> | 90–180d | 12.4% | 0.68 | 34.3% | 1.11 | 25.5% | 3/11 | 6.1 |
> | *incumbent, for comparison* | *44.1%* | *0.95* | *29.1%* | *1.54* | *26.8%* | *4/11* | *13.8* |
>
> **The 30–90d band beats the full incumbent on Sharpe, drawdown, `acct t` and losing quarters — on
> 5.6 slots instead of 13.8**, at 72% of the CAGR. And as with the young/old split, the combination is
> better diversified than its own parts: 34.8% topQ against the 60–90d component's 61.8%.
>
### Through the full gate, 2026-08-27 — BELOW THE BAR, and the drawdown is the finding

`verify_candidate.py signal live age_30_90d age_0_90d age_90d_up`, window pinned to **2023Q4+** (the
gate's own history, so these verdicts stay comparable to the hold=8 and slots rejections). **Live
checkpoint PASSED** — 158 of 159 priced, 95.6% sign agreement against a 94.9% baseline — so this is a
statement about the world the account trades in.

| signal | CAGR | Sharpe | maxDD | open | t_NW | verdict |
|---|---|---|---|---|---|---|
| **live (incumbent)** | 29.1% | 0.73 | **35.1%** | 13.5 | 1.25 | below bar |
| **age 30–90d** | 28.6% | **1.19** | **15.1%** | 5.2 | **2.08** | below bar |
| age 0–90d | 32.3% | 0.76 | 32.2% | 9.2 | 1.32 | below bar |
| age 90d+ | 2.6% | 0.22 | 43.7% | 12.4 | 0.36 | below bar |

**Nothing clears anything.** Highest t_NW anywhere is 2.08 against an empirical bar of 3.38 and a
Šidák bar of 4.431. By this project's own standing rule the 30–90d band is **not shippable**, and it
is recorded here as measured, not as a proposal.

**Two things in that table are worth carrying anyway.**

* **`age 90d+` earns 2.6%.** The names older than three months — the majority of the book, 12.4 of
  13.5 open positions — contribute essentially nothing. That is the new-listing finding stated from
  the other side, and it is the cleanest version of it.
* **The incumbent's own maxDD on this window is 35.1%, which breaches the 30% circuit breaker.**
  Section 3 already rejects candidates on exactly that ground: a configuration whose backtest requires
  riding through a drawdown the automaton halts at cannot earn that backtest. The 30–90d band sits at
  **15.1%**, less than half, at the same CAGR. So the comparison is not "less return for less risk" —
  it is the same return, inside the risk limit rather than outside it.

**Quarter table, where candidates die.** `age 0–90d` is a trap and the table is why: **+110.5% in
2025Q3** with 6 negative quarters. `age 30–90d` is the most evenly spread of the four (3 negative,
topQ 32%), though the incumbent's 26.8% topQ is still lower.

**What it is not.** One axis, and [[one_axis_sweeps_do_not_compose]] says it will not simply add to
anything else.

### The follow-up, measured 2026-08-28 — compare at equal DRAWDOWN, not equal leverage

The band fills 5.2 of 16 slots, so its book is a third deployed and its low drawdown could be nothing
more than that. **It cannot be deployed by sizing alone**, and establishing that is half the result:
`portfolio_sim` reproduces `SizePortfolio`, per-position `= min(risk_pct, max_gross_pct /
max_concurrent)`, so at 16 slots that is `min(risk_pct, 5.31%)` and raising `risk_pct` from 6 to 12
changes *nothing* — exactly the confusion in `gross_ceiling_scales_not_refuses`. The only lever is the
gross ceiling. So this is a leverage question wearing a sizing question's clothes, and `risk_pct` and
`max_gross_pct` move together below:

| leverage | band 30–90d CAGR / maxDD | incumbent CAGR / maxDD |
|---|---|---|
| **1.0× (live)** | 31.1% / **15.1%** | 44.1% / **29.1%** |
| 1.5× | 47.5% / 22.8% | 64.1% / 41.0% |
| 2.0× | 64.5% / **30.2%** | 82.1% / 51.2% |
| 2.5× | 80.9% / 37.5% | 97.8% / 59.9% |

**Leverage is exactly linear and Sharpe is invariant to it** — 1.23 for the band, 0.95 for the
incumbent, unchanged at every rung, as it must be when both mean and volatility scale together. So
`t_NW` does not move either: **2.01 against 1.54, at every leverage.** Leverage is a dial that trades
CAGR for drawdown along a fixed ratio; it cannot manufacture significance and did not.

**At the incumbent's own drawdown the band earns materially more.** Interpolating to 29.1% maxDD puts
the band at ~1.95× and **~63% CAGR against the incumbent's 44.1%** — roughly **+19 points of CAGR at
matched risk**. That is the honest form of the comparison, and Sharpe said it before leverage did.

**And the headroom is exactly one doubling.** The band at 2.0× lands on **30.2%** drawdown — the 30%
circuit breaker, to within a rounding. Spending all of the advantage puts the account back on the
automaton, so the drawdown room is real but it is not free capacity, it is the whole margin.

**Still not shippable.** `t_NW` 2.01 against an empirical bar of 3.38, and leverage cannot close that
gap because it does not touch `t`. Recorded as measured.

### At the account's REAL size the gap widens, and the reason is the $5 floor

Every row above is the floor-free $100k book. The caveat written here first — "at $290 the exchange
minimum binds and reshapes both, which is a separate question" — was **wrong in an interesting way**.
It reshapes one of them, severely, and it is the incumbent:

| | CAGR | Sharpe | maxDD | t_NW | floor clamps | clamped $ |
|---|---|---|---|---|---|---|
| incumbent, $100k | 39.5% | 0.90 | 29.1% | 1.54 | 0 | 0 |
| **incumbent, $290 (real)** | **29.1%** | **0.73** | **35.1%** | **1.25** | **3,149** | **$8,053** |
| band 30–90d, $100k | 27.1% | 1.15 | 15.1% | 1.99 | 0 | 0 |
| **band 30–90d, $290 (real)** | **28.0%** | **1.17** | **15.1%** | **2.04** | **291** | **$573** |

**The floor costs the incumbent 10.4 points of CAGR, 6 points of extra drawdown and 0.29 of `t_NW`.
It costs the band nothing** — its numbers are the same or marginally better at $290 than at $100k.

The mechanism is `exchange_floor_breaks_neutrality`: the live path **clamps up** to the $5 minimum
rather than refusing, so every position the basket-balancer shrinks below $5 comes back as unwanted
exposure. A 13.5-position book on $290 shrinks the lighter side constantly — **3,149 clamps, $8,053
of exposure nobody asked for**. A 5.2-position book barely has to shrink anything: **291 clamps,
$573**. An order of magnitude, and it is a direct consequence of holding fewer, larger positions.

So on the account that actually exists the comparison is **equal return, less than half the drawdown,
and `t_NW` 2.04 against 1.25**. Still below the 3.38 bar, still one axis, still not a config change —
but the case is no longer "a nice risk profile in a floor-free simulation".

---

## WHERE THE SEARCH GOES NEXT — the map, with priors that have been corrected once already

**The diagnosis first, because it explains 5,503 trials and one edge.** Every hypothesis in the
ledger has the same shape: rank ~700 perps cross-sectionally, long the top quintile and short the
bottom, hold 48h, exit on time or a catastrophe stop. `_trade_hours`' own docstring says why that is
fatal — *any* long/short basket over one universe, at the same times, for the same duration, through
the same stop carries the same exposure regardless of what it picks inside. **The search has been
varying the signal while holding the structure, the instrument and the horizon fixed.** A cleverer
signal on that construction is a duplicate by arithmetic, not by bad luck.

So the axes that can produce something new are the other three. Status as of 2026-08-29:

| direction | what it varies | status | cost |
|---|---|---|---|
| Listing as an EVENT | structure | **CLOSED, negative** — event table strong, account −19% | 1 day |
| Horizon above 80h | horizon | **CLOSED, negative** — no plateau, every peak is one quarter | hours |
| COIN-M inverse perps | instrument | **CLOSED, negative** — t −0.72 before costs | 2h probe |
| Spot second leg | structure | open — the highest ceiling, needs a build | weeks |
| Microstructure at 1–4h | horizon × data | open, lowest prior | expensive download |

### COIN-M probed 2026-08-29 — CLOSED, negative, for the cost of a download

49 perpetuals (not 273 — that is the kline count including dated futures), 48 months, the majors.
The live construction applied directly to them: threshold 2 bps, inverted, 48h hold, **no costs and
no stop**, so this is the most generous form of the question.

```
412 rebalances    mean -21.2 bps    t -0.72
15 quarters, 9 of them negative
```

**Negative before anything is charged.** The signal does not merely fail to pay for itself on inverse
contracts, it points the wrong way. No ingestion, no engine wiring, no trials spent representing a
market that turned out not to want representing.

**A prior corrected by measurement, recorded because the correction is the lesson.** The plan called
COIN-M *"a different market, 273 symbols, medium prior."* The S3 listing says 273 is the **kline**
count including dated futures; only **49 symbols have a perpetual funding archive**, 44 of them
starting 2022-07 with nothing new listed since 2024Q4 — and they are the majors (BTC, ETH, ADA, AVAX,
BCH, BNB, DOGE, DOT, AAVE, ATOM…). That collides with a number measured the same day: **on the 96
names that already existed in 2021 — the majors — the live edge earns +0.6% / −5.2% / −0.6% across
2024/2025/2026.** COIN-M is a subset of exactly the cohort the funding signal is measured dead on.

It still earns one cheap probe rather than an ingestion, because inverse contracts are genuinely a
different instrument: PnL is non-linear in price, funding is paid in the coin, and the participants
are miners and holders rather than USDT speculators. "Dead on the USDT majors" does not automatically
transfer — but the prior is low and now it is low **with a number attached** instead of a hope.

### The BAR and the number it is applied to are different quantities — found 2026-08-29

`null_bar.py` measures the best |t| this search finds on noise **at the basket level**: the quintile
spread per rebalance, Newey-West corrected. That is where **3.38** comes from.

`verify_candidate.py` judges an **account-level** `t_NW` against it. Those are not the same statistic.
The account series has already passed through costs, the slot cap, position sizing and the neutrality
rule, every one of which removes signal — the incumbent shows the gap plainly:

| | incumbent |
|---|---|
| basket, naive `t` | 3.16 |
| basket, Newey-West `t` | **1.91** |
| account `t_NW` | **1.25** |

So "1.25 against a bar of 3.38" compares a deflated number to an undeflated threshold, and **the
error runs in the strict direction**: noise pushed through the same costs and caps produces a smaller
best-`t` too, so the true account-level bar is lower than 3.38 by an amount **nobody had measured**.
A bar nobody has measured is not a standard, it is a habit.

`null_bar.py --account` now measures it: the account `t_NW` a **single random signal** produces
through the live book. That is the bar a **pre-registered** hypothesis faces — one specified in
advance from an economic reason and tested once, carrying no multiple-testing penalty because no
selection happened. A candidate found by sweeping is not entitled to it and still owes the
best-of-search bar.

#### Measured 2026-08-30/31 — three constructions, and the construction dominates the answer

The null was built three ways. **The spread between them is wider than the whole argument about
where the bar should sit**, which is the first result:

| construction | what it destroys | p95 | incumbent `t_NW` 1.25 |
|---|---|---|---|
| quintile | feature↔return link; book always full | **1.74** | p = 0.250 |
| **carry-matched** *(the honest one)* | selection on extremity; side stays the paying side | **2.34** | **p = 0.424** |
| live threshold, no carry correction | feature↔return link, threshold construction | 2.67 | p = 0.650 |

**Why the middle row is the honest one.** The incumbent is inverted — it takes the side that *pays*
funding, a systematic charge of roughly 21.6 bps a basket. In the third construction the side comes
from a *shuffled* rate while `_trade` accrues carry from the symbol's *real* rate, so the two are
uncorrelated and the permuted book's carry averages to nothing: **the null was handed for free the
exact cost the incumbent pays.** The carry-matched version instead randomises what the edge actually
claims — that *extremity* predicts continuation — by taking the paying side of a **random** name at
the same book size, so the systematic carry is borne by both sides of the comparison.

A residual bias remains and runs the same way: a random name carries an average rate, while the
incumbent selects extreme ones and therefore pays *more* carry than the null does. It cannot be
removed by randomising selection, because "chosen for extremity" and "pays more carry" are the same
property. The clean version preserves the selection and permutes the **price outcomes** between
positions, which `portfolio_sim` has no hook for — an engine change, not a parameter. **So 2.34 is
still an upper bound on the bar, and p = 0.424 still an upper bound on how bad the incumbent looks.**

One of 60 permutations **starved the $290 account** (equity × risk_pct under the $5 floor from
2025-11-03, 14,272 entries blocked) and is excluded from the bar and counted separately — its `t`
would have been computed partly over a flat line.

#### THE DEFINITIVE NULL, 2026-08-31 — and it overturns the three above

All three constructions above share one flaw, and it took building a fourth to see it: **they
randomise the SELECTION of names.** The incumbent does not select randomly — its selection is a
deterministic function of the data, because "this symbol's funding is extreme today" is a fact, not a
choice. Randomising it injects variance the strategy never faces, which widens the null and inflates
the bar.

The null hypothesis is *"extremity of funding does not predict price"*. Under it the same names are
still selected and the same carry is still paid; what becomes exchangeable is **which selected name
gets which price outcome**. So the correct permutation takes exactly the positions the real signal
opens and shuffles only the **price component** between them, each keeping its own carry:

| | preserved | destroyed |
|---|---|---|
| names traded — the genuinely extreme ones | ✓ | |
| side of every position, hence its own carry | ✓ | |
| distribution of price outcomes and the stop rate | ✓ | |
| book size, slot competition, sizing, neutrality, costs, the $5 floor | ✓ | |
| whether *this* extreme name's price moved as claimed | | ✗ |

It also leaves the slice mean untouched, so any market beta the book carries is preserved on both
sides — the test isolates the cross-sectional prediction, which is the only thing the edge claims.

```
200 permutations, 0 starved
median 0.46   p90 1.12   p95 1.28   p99 2.14   max 2.25
incumbent t_NW 1.225  ->  beaten by 11 of 200  ->  empirical p = 0.055
```

| null | p95 | incumbent p | why it was wrong |
|---|---|---|---|
| quintile | 1.74 | 0.250 | wrong construction; book always full |
| carry-matched | 2.34 | 0.424 | pays average-name carry, not extreme-name |
| live shuffle | 2.67 | 0.650 | pays no carry at all |
| **definitive** | **1.28** | **0.055** | — |

**The verdict is a boundary, and it should be quoted as one.** p = 0.055 with a 95% CI of roughly
[0.028, 0.096] — outside 5% as a point estimate, not comfortably inside noise either. And the
incumbent was *found by searching*, so strictly it owes a multiple-testing penalty on top of this;
p = 0.055 for a swept hypothesis is weaker evidence than the same number pre-registered.

**A number withdrawn the same day, recorded because the arithmetic is the lesson.** The first run
used 60 permutations and gave p = 0.033, which reads as "clears". At 60 draws the tail resolves in
steps of 1/60 and 2 hits is indistinguishable from 11-in-200. **Never quote a tail probability from a
permutation count that cannot resolve it** — if the answer matters near 0.05, 60 is not enough.

**This is coherent with every other instrument, which is the reassuring part.** Account `t_NW` 1.23,
a burn-in that cannot conclude on this account, `n >= 150` reaching only `t = 1.20`: all of them say
*borderline, needs more data*, and so does this. Nothing here contradicts anything else; the edge
sits exactly where 12 quarters and a 1,984 bps per-trade spread can place it.

#### What this replaces — the earlier reading was wrong

**The incumbent fails every version, including the friendliest.** At the quintile null's 1.74 it sits
at p = 0.25; at the honest 2.34, p = 0.42. Roughly four random signals in ten, through the same book,
beat the edge trading real money. With 59 permutations the CI on that p is about ±0.13 — anywhere in
0.29–0.55, and nowhere near 0.05.

So the question "can the bar be lowered so something passes" is answered: **lowering it would not
have helped, because the incumbent does not clear the low bar either.** The problem was never the
threshold, it is the evidence.

**What this does not say.** It does not say the strategy loses money — the backtest gives +28% CAGR
at $290 and the live account is −10.4% over five weeks, both comfortably inside the noise it
measures. It says the evidence that this is skill rather than luck is weaker than this project
believed.

**What follows.** The live burn-in matters *more*, not less: it is out-of-sample and carries no
multiple-testing penalty at all, which makes it the only source of evidence not capped by the
12-quarter history. And it explains the search: at $290 over 12 quarters the noise floor for this
construction is `t ≈ 2.3`, so clearing it needs either a much stronger effect or much more data —
and the incumbent never cleared it either.

**The standing rule this produced: measure the power before building the test.** It has now paid
three times in one day — it refused an 80-screen age-conditioned sweep that could not have passed,
it sized the COIN-M universe before a single download, and it is why both closures above cost hours
rather than weeks.

---

### The HORIZON axis, swept above 80h for the first time, 2026-08-29 — CLOSED, and the concentration column is why

Every hypothesis in the ledger holds 32–80 hours, not by choice but because the engine exited on
funding prints. `step_h`/`hold_h` removed that floor, so this is the first look above it. **Step is
scaled with hold (`step = hold/6`) so six baskets always overlap** — exactly the live structure —
and only the horizon varies. Window 2023Q4+, $290, stop 1600.

**The control passes**, which is what makes the rest readable: hold 48h on the hourly grid gives
27.3% / Sharpe 0.80 / 13.5 open / 17.4% stop rate against the funding grid's 28.3% / 0.72 / 13.5 /
17.3%.

| hold | CAGR | Sharpe | maxDD | t_NW | negQ | **topQ** | stop% |
|---|---|---|---|---|---|---|---|
| 48h *(live)* | 27.3% | 0.80 | 33.5% | 1.37 | 4/12 | 29.2% | 17.4% |
| 96h | 8.1% | 0.62 | 23.0% | 0.76 | 6/12 | 27.2% | 26.1% |
| 120h | 51.7% | 1.46 | 27.8% | 1.55 | 5/12 | **57.3%** | 29.1% |
| 144h | 16.4% | 0.87 | 40.2% | 0.85 | 7/12 | **41.0%** | 32.1% |
| 168h | 51.7% | 1.71 | 29.8% | 1.55 | 5/12 | **53.5%** | 33.4% |
| 192h | 3.0% | 0.48 | 27.2% | 0.41 | 7/12 | 18.0% | 36.8% |
| 240h | 52.6% | 1.36 | 30.2% | 1.04 | 4/12 | **73.3%** | 40.3% |
| 288h | 47.6% | 1.42 | 16.3% | 0.99 | 5/12 | **82.0%** | 42.6% |
| 336h | 15.5% | **2.19** | **20.3%** | 1.38 | **3/12** | 24.0% | 42.0% |
| **384h** | **79.3%** | 1.88 | 17.7% | 1.14 | 4/12 | **82.7%** | 46.6% |
| 480h | 25.0% | 1.68 | 28.2% | 0.92 | 6/12 | **57.2%** | 52.6% |
| 720h | −8.3% | −1.87 | 32.2% | −0.79 | 8/12 | 14.6% | 59.8% |

**384h is the best-looking result this project has ever produced — 79.3% CAGR, Sharpe 1.88, 17.7%
drawdown — and it takes 82.7% of its total absolute return from one quarter.** So do 288h (82.0%),
240h (73.3%), 120h (57.3%) and 168h (53.5%). The 168h quarter table says it in one line:
**2025Q4 +130%**, against 2024Q4 −17% and 2025Q1 −12%. A long hold occasionally catches one enormous
move and that quarter is the result.

**There is no plateau.** CAGR across 120→480h runs 51.7 / 16.4 / 51.7 / 3.0 / 52.6 / 47.6 / 15.5 /
79.3 / 25.0 — adjacent points differ by 3× to 17×. Criterion 5 fails outright: **every attractive
point has a bad neighbour.** 336h, the one row that passes concentration, is itself a spike sitting
between 288h (topQ 82.0%) and 384h (topQ 82.7%), and its CAGR is half the incumbent's.

**Stop rate rises monotonically with hold** — 17.4% → 59.8% — which is mechanical: a fixed 1600 bps
level has more time to be touched. So this axis is closed **at the only stop width that can be
honestly priced**. Widening the stop for a longer hold is the obvious objection and it cannot be
tested: slippage is measured only at 1600 (34 live closes), every other width falls back to the 35 bps
class default, and a sweep would point at whichever width has the least evidence. That is a real
boundary, not a dodge.

### The listing EVENT study, 2026-08-29 — the cross-section really does sort by age, and it is NOT tradeable

The cross-sectional frame has no power (see the cohort-width table below), so the question was asked
event-aligned instead: **n = 630 listings with ≥90d of history, usable from 2020**, against 20–36
names per rebalance from 2024. Forward return by age since listing, **de-meaned against the
cross-section at the same calendar instant** so the market move divides out:

| age | fwd 7d | fwd 14d | fwd 30d |
|---|---|---|---|
| 7–14d | +128 | +271 | **−232** |
| 14–30d | −56 | −148 | +11 |
| 30–60d | +17 | +89 | **+256** |
| 60–90d | +54 | +135 | **+295** |
| **90–180d** | **+82** | **+155** | **+340** |
| 180–365d | +37 | +74 | +173 |
| 365+d | −29 | −67 | **−140** |

**Survivorship: clean.** The share of windows that outrun a symbol's data is **0.1–0.3% and flat
across every bucket** — the one bias that could have manufactured this table is measured absent.

**Two things in it are not findings.** The de-meaning makes returns sum to zero across symbols at
each instant, so the 365+ bucket (55% of observations) is arithmetically forced to mirror everything
else — only the SPREAD is meaningful, never a bucket's sign. And a 30-day forward return sampled
daily overlaps its neighbour by 29/30, inflating the per-observation `t` by about √30 ≈ 5.5, so
`t = +9.8` is roughly 1.8 corrected.

**AT ACCOUNT LEVEL IT IS DEAD.** Traded as a cohort spread (score single-peaked in log age, centred
per instant), window 2023Q4+:

| cohort centre | CAGR | Sharpe | maxDD | t_NW | negQ | topQ | corr vs live |
|---|---|---|---|---|---|---|---|
| 60 days | −12.1% | −0.82 | 38.9% | −1.40 | 6/12 | 29.5% | −0.03 |
| **135 days** *(the centre the table pointed at)* | **−19.0%** | −0.78 | **51.2%** | −1.33 | **9/12** | 23.6% | −0.01 |
| 250 days | +7.6% | 0.50 | 27.0% | 0.85 | 3/12 | **42.4%** | +0.01 |

The bucket the event study liked most is the **worst** on the account, and the least-bad variant
breaches the 40% concentration threshold. **Closed. Do not re-run.**

**Why the two disagree, and it is not a defect in either.** The event study measures a de-meaned RAW
return over a fixed calendar window; the account slices the same drift into 48-hour holds behind a
1600 bps stop and pays costs on each. A cohort can drift up over 30 days and still lose money cut
that way, because the stop fires on the path rather than on the endpoint. That is criterion 6 doing
its job, and it is the third time in three days the same shape has appeared — `price+taker` screened
at `t` 7.09 and delivered account `t` −0.18.

**What survives:** the incumbent's return concentrating in young names is a fact about *where the
funding signal works*, not a signal in its own right. Age is a diagnostic. It is not an edge.

### DO NOT run an age-conditioned search — the arithmetic is measured and it cannot pass

The obvious next move is that no hypothesis in the 5,463-trial ledger has ever conditioned on listing
age: every one ranks the whole universe by a signal. So "which signal works *inside* the 30–90d
cohort" is a question never asked, and the machinery to ask it already exists.

**Measured before building it, and the measurement says don't.** How many symbols are actually in
each cohort at a rebalance (median, sampled every third day):

| year | 30–90d | 0–30d | 90d+ | rebalances with ≥20 in the 30–90d band |
|---|---|---|---|---|
| 2020 | 8 | 5 | 24 | 6.6% |
| 2021 | 6 | 2 | 78 | **0.0%** |
| 2022 | 4 | 2 | 102 | **0.0%** |
| 2023 | 7 | 5 | 134 | 6.6% |
| 2024 | 20 | 10 | 225 | 57.4% |
| 2025 | 36 | 18 | 367 | 100.0% |
| 2026 | 32 | 22 | 550 | 96.2% |

`MIN_SLICE` is 20 — below that a rebalance is not scored at all. **The cohort only becomes wide
enough to rank in 2024**, so an age-conditioned cross-sectional search has at most ~11 quarters and
really about 7 reliable ones, right at `MIN_QUARTERS = 6`.

That is the same wall as everything else, arriving from the other side: **`t` grows as √T, and
conditioning on age shrinks both T (2024 onward only) and the cross-section (20–36 names against
700).** A per-basket screen might reach 3.38 there; the account-level figure that decides anything is
inflated ~1.65× by overlapping holds, so it lands back around 2.0 — exactly where the band already
sits. A ~80-screen sweep would spend 80 trials, raise the Šidák bar for every other candidate, and be
**structurally unable to produce a pass**.

**So the axis where the edge lives is the axis with the least statistical power**, because the cohort
only became rankable when Binance's listing rate made it so. Nothing to run today. What changes it is
time, not cleverness: the cohort has been ≥20 names since 2024, so by roughly 2028 there would be
four-plus years of it.
>
> **This is diagnostic, not a candidate. Do NOT narrow the universe on age.** The first-90d row's
> `topQ` is **61.5%** — nearly two thirds of its total absolute return from a single quarter, against
> the 40% threshold that has rejected every regime gate this project has tested. The incumbent's
> 26.8% is far better diversified *than its own dominant component*, which means the older names are
> earning their slots as diversification rather than as return.
>
> **What this replaces.** `edge_is_two_eras` attributed the regime change to the universe widening
> 133 → 746. The width was real but it is not the mechanism; the mechanism is **composition** — the
> new names are the edge, and the universe widened because Binance listed more of them. That converts
> a vague "the edge got better" into a named, monitorable dependency: **this strategy is long
> Binance's perpetual listing rate.**
>
> Caveat on the units: a "print" stopped being a fixed amount of time when much of the universe moved
> off 8h funding, and the short intervals cluster on exactly these new listings, so 270 prints is 90
> days on an 8h symbol and under 12 on a 1h one. The direction survives that; the day labels above do
> not, and the days-based re-measurement is the row to read when it lands.

**Instrument version: 2026-08-14, after seven fixes.** Numbers measured before that date are not
comparable to these and are not carried forward — see
[measurement-integrity-2026-08-14.md](measurement-integrity-2026-08-14.md) for what each fix changed
and by how much. In brief, on the same day the bench went from modelling an 80-symbol universe with a
dead mark cache, a silently disabled stop and neutrality enforced by dropping names, to modelling the
582→742-symbol universe live actually trades. **The earlier verdict "no tuning headroom left" was
measured on that broken instrument and does not carry over.**

---

## How to read the columns

| column | meaning |
|---|---|
| CAGR / Sharpe / maxDD | account level, full history (2023Q4 → 2026Q3), never per-basket |
| worstMo | worst calendar month |
| open | average open positions, sampled BEFORE each rebalance's entries, so it under-reads by roughly one cycle's intake |
| t | on the account return series. `t_NW` is Newey-West corrected for overlapping holds |
| topQ | best quarter's share of total absolute return — **the concentration check that has killed more candidates here than any other** |
| negQ | negative quarters out of 12 |
| postSpk | CAGR from 2025Q4, i.e. excluding the 2025Q3 regime spike |

**The bar. Two instruments, two questions, and they disagree by a full point.**

* `Bench.current_bar()` -- Sidak over the trials ledger. 2026-08-18: 4,245 trials -> **4.38**. Never
  hardcode it. It assumes independent looks, so it is an upper bound, not the bar.
* `null_bar.py` -- the empirical 95th percentile of what this search finds on pure NOISE, measured by
  permutation. 2026-08-18, full universe: **3.38**. Best real result 5.31 (`price_zscore_3`), beaten
  by 0 of 200 permutations, empirical p = 0.000.

Judge candidates against the empirical bar and record which instrument was used. The gap between the
two is not noise -- it is the price of pretending dependent looks are independent, and it has already
cost this project one real candidate.

**Where the gap actually comes from, measured 2026-08-18 -- and it is NOT what it looks like.**
`scheduled_scan` contributes 3,400 of 4,372 trials (78%), with 1,375 distinct names but exactly ONE
distinct parameter set, re-testing the same hypotheses nightly on data one day longer, up to 8 times
each. That looks like the obvious culprit. Collapsing it barely moves the formula:

| how looks are counted | n | Sidak |
|---|---|---|
| every logged trial | 4,372 | 4.383 |
| distinct hypothesis names | 1,840 | 4.190 |
| distinct ideas (entry-offset variants collapsed) | 1,523 | 4.147 |
| **measured by permutation** | -- | **3.380** |

Sidak grows logarithmically, so cutting the count by a factor of three costs only 0.24 of a 1.0 gap.
**The duplicate logging is real and is not the main cause.** The other 0.76 is genuine dependence
between DIFFERENT hypotheses: a long/short basket over one universe, entered at the same times, held
the same duration and exited through the same stop carries the same exposure whatever it picks
inside. No formula over a trial count can see that; a permutation of the actual search can.

So do not "clean up" the ledger expecting the bar to fall. Log every look -- a screen is a trial --
and judge against the empirical bar.

### The nightly scan was manufacturing candidates, fixed 2026-08-27

The 2026-08-27 scan promoted **89 survivors out of 105 screens**. A sieve that passes 85% is not a
sieve, and the top of its list was an artefact:

| promoted | CAGR | Sharpe | corr vs incumbent |
|---|---|---|---|
| `depth_liq+funding+ofi+price` | 88.5% | 1.62 | 0.008 |
| `depth_imb+funding+ofi+price` | 88.8% | 1.60 | 0.008 |
| `funding+ofi+price` | 74.3% | 1.39 | 0.008 |

An apparently uncorrelated second edge with Sharpe 1.6 — assembled over a window where half its
inputs do not exist. `composite()` defaulted `min_present` to **half** the named sources and the
composite sweep called `screen(..., min_cov=0.10)`, so a four-source composite fired wherever any two
were present. Measured source coverage over the grid:

| | funding | price | premium | depth_* | ofi / flow_* |
|---|---|---|---|---|---|
| coverage | 29.9% | 30.6% | 27.9% | **1.6%** | **1.3%** |

A ~20× gap. Across the overwhelming majority of the history `depth_liq+funding+ofi+price` **was**
`funding+price` wearing a four-source label — precisely the trap recorded in
`short_history_source_fakes_a_composite`, reproduced 89 times a night.

Four changes, and `test_scan_gates.py` checks each against the actual defect rather than a
hypothetical — including that the composite is refused *by the new gate* and not by a pre-existing
one, which is the difference between a test and a test that passes vacuously:

* **`min_present` defaults to ALL named sources.** Short-history combinations now fail the coverage
  gate instead of passing under a longer-history alias. An explicit `min_present=2` still works — the
  default is a default, not a wall.
* **`MIN_QUARTERS = 6`.** `top_share` and `agree` are the two checks that do the real work and both
  are computed over quarters; on five quarters one quarter is 20% of the result by construction, so a
  concentration test rejecting above 40% *cannot fire*. Below six the honest answer is "not testable
  on this history", and returning nothing says so without spending a trial.
* **The promotion row carries `t_NW`, `max_dd`, `neg_q`, `top_q`.** It previously carried CAGR,
  Sharpe and correlation — the three metrics that ranked every one of the sixteen rejected regime
  gates ABOVE the incumbent.
* **`_matrix_cache_key` now includes the cost model, the mark/kline caches and a semantics tag.** It
  had none of them, the same shape as the `_trade` memo key fixed on 2026-08-23: a stop-slippage
  change of +74.6 bps would have moved no number at all.

**And `screen()` now says WHY it refused.** It had five `return None` paths behind one sentinel, so
"uneconomic", "not enough history" and "a gate added an hour ago is too tight" were
indistinguishable. That cost a wrong diagnosis the same day — the new test reported the MIN_QUARTERS
gate was eating real hypotheses, and the truth was that `funding+price` is refused by the
**pre-existing cost floor**: mean +7.6 bps against a floor of 10.5. Uneconomic, not untestable, and
nothing to do with either new gate. The same sentinel ambiguity as `stop_hit_ms`, found twice in one
day, in two different files.

**Every account-level run in `edge_engine` is now windowed to 2023Q4**, the same window
`verify_candidate.py` uses. Without it `baseline_account()` would have ranked every scan survivor
against a bankrupt $290 baseline on the extended history — silently, nightly.

**And so is every SCREEN, from 2026-08-29 — the two halves had been reading different histories.**
Windowing the account check on 2026-08-27 without windowing `screen()` left the cheap filter
computing its `t` over 2020Q1–2026Q3 while the decision it feeds ran over 2023Q4+. Three things break
on that, none of them loudly:

* **The empirical bar stops describing the search.** 3.38 was measured by permutation of the search
  *as it then ran*; change the sample and the null moves with it, so a candidate is judged against a
  number that no longer measures anything it did.
* **The screen gets looser in a meaningless direction.** `top_share < 40` and `agree >= quarters − 2`
  are both easier across 27 quarters than 11, so a long mediocre history passes checks calibrated for
  a short sharp one.
* **Prior trials stop being comparable.** 5,062 ledger entries were measured on 5–12 quarters; **15
  are on 25–27**, logged by the 2026-08-28 run before this was found. 0.3%, recorded rather than
  removed — the looks happened.

### What the fixed scan then reported, 2026-08-28 — and it is the whole point

The nightly job ran to completion on the new code (05:15 → 17:24, 12.1 h on the 27-quarter history):

| | before (08-27) | after (08-28) |
|---|---|---|
| screened | 105 | **18** |
| survivors | 89 (**85%**) | **3 (17%)** |

The three survivors clear the Šidák bar of 4.431 **on the cheap screen** and are dead on the account:

| candidate | screen `t` | account CAGR | account `t_NW` |
|---|---|---|---|
| `funding+price+taker` | 5.06 | 15.2% | 1.26 |
| `premium+price+taker` | 5.99 | **−2.3%** | −0.02 |
| `price+taker` | **7.09** | **−3.8%** | **−0.18** |

**A screen `t` of 7.09 corresponds to an account `t` of −0.18.** Not 1.65× inflation — a sign flip.
This is criterion 6 and `price_features_die_at_the_account` again, and it is now visible on the
promotion page instead of having to be rediscovered. The scan is honest, and what it honestly reports
is that there is nothing there: 18 screened, 3 past the cheap screen, **0 past the account**.

### The scan now refuses to run when it has nothing to test

Ten consecutive nights to 2026-08-28: **1,023 screens logged, 2 new hypotheses** — and those two were
new only because a gate changed the label set that day. The nine nights before produced **1,005
screens and zero**. `scheduled_scan` is **4,423 of 5,489 trials, 81% of the entire multiple-testing
budget**, and every duplicate raises the Šidák bar for every genuine candidate after it.

`_report_search_progress` had detected exactly this since 2026-08-22 and printed *"these runs cost
trials and buy no information"* — **after** `log_all`, into a log nobody reads, while the job went on
running. The alarm is now load-bearing: the scan compares the hypothesis space it would enumerate
against the previous run's and **exits before loading anything** when they are identical. `--force`
overrides.

This does not prune the ledger and does not touch the logging rule — `empirical_null_is_the_real_bar`
is explicit that deleting past looks to lower the bar is self-deception. Re-testing an identical
hypothesis on one more day of data is not a second independent look, so the honest way to stop paying
for it is to not take it.

**The first version of this guard was itself broken, in the defect class of the day.** It diffed the
labels the run would test against the names already *logged* — but a screen refused by the cost floor
or the coverage minimum is never logged, so ~639 perpetually-refused labels looked permanently new and
the guard could never fire. "Not in the ledger" conflates *never attempted* with *attempted and
refused*. The working version compares the **configuration** — sources × transforms × windows ×
offsets × composite sizes — because the space is a pure function of it. Verified both directions:
identical space skips, adding a source runs and names the dimension that changed. And because the
comparison needs only the source *names*, they moved to a `SOURCE_NAMES` constant that `sources()`
asserts against, so the guard costs two seconds instead of a thirteen-minute load.

---

## Baseline — the incumbent, re-measured

> ## ⚠ EVERY ACCOUNT-LEVEL NUMBER BELOW PREDATES 2026-08-21 AND WAS SIZED WRONG
>
> `portfolio_sim` enforced the gross ceiling by **refusing** entries. `EdgeLibrary.SizePortfolio`
> **scales** — `scale = grossCap / gross`, where `gross` sums the top `MaxConcurrent` routed
> candidates and open positions are not in it. The routed set is hundreds of symbols every cycle,
> so the scale is a constant: `grossCap / (riskPerTradePct × slots)`.
>
> The account settles it. At 16 slots that is 85/(6×16) = 0.885 → **5.31% of equity = $15.76**,
> against an observed big mode of $15.4–16.5. At 24 slots it is 3.54% = **$10.30**, against new
> entries that came in at $10.3–10.4 the hour the change shipped. The refusal model puts every
> position at 6.00% = $17.34 and matches neither. A second, independent confirmation: under the
> correct model `risk_pct` 6% and 8% produce **byte-identical** results, because both are capped at
> 5.31% — which is what this document already observed live and could not reproduce.
>
> **So every CAGR, Sharpe, drawdown and t below was computed with positions about 13% too large.**
> Re-swept 2026-08-21 under the correct model, at the live configuration:
>
> | axis | live value | still wins its axis? | live t_NW |
> |---|---|---|---|
> | hold | 48h | **yes** | 1.91 |
> | risk | 6% | yes (6% and 8% are identical) | 1.91 |
> | thr | 2 bps | no — 3.0 by +0.09 Sharpe | 1.91 |
> | stop | 1600 | no — 2400 by +0.08 Sharpe | 1.91 |
> | neutrality | 20% | no — 50% by +0.20 Sharpe | 1.91 |
>
> **None of the three challengers is actionable: every t_NW on every axis lands between 1.9 and
> 2.24, against an empirical bar of 3.38.** They are noise, and the honest headline is the one
> nobody wants: under the model that matches the live sizer, **the incumbent's own account-level
> evidence over full history is t_NW 1.91**, not the 3+ these tables imply. That is consistent with
> what was already recorded from the other side — the live edge failing its own screens — and it is
> now larger than recorded.
>
> Slots 24, shipped on 2026-08-21 and reverted the same day, is the worked example: under refusal
> it beat 16 on CAGR, Sharpe, drawdown and quarter consistency at once; under scaling it loses on
> three of the four.

`funding_momentum_neutral`: thr 2 bps / hold 48h / stop 1600 bps / **24 slots (raised from 16 on 2026-08-21)** / risk 6% / net 20% /
gross 85% / no liquidity floor.

| measured | CAGR | Sharpe | maxDD | open | topQ | negQ | unpriceable |
|---|---|---|---|---|---|---|---|
| 2026-08-14 (as swept) | 81.5% | 1.33 | 25.4% | 6.9 | 30.8% | 1/12 | 469 |
| **2026-08-15, full price coverage** | **84.8%** | **1.37** | **27.4%** | **7.4** | 33% | **0/12** | **151** |

t_naive 2.21 / t_NW **2.23** on the 08-14 measurement, against a bar of 4.278.

**Why it moved, and why the whole table below still stands.** 1h klines went from 414 of 748 symbols to
743 (1,036,962 candles backfilled), so the model stopped skipping trades it could not price: 469 → 151.
The 151 that remain are irreducible — coverage is per TRADE WINDOW, not per symbol, and a trade whose
48h has not finished inside the data cannot be priced by anything.

**This is the fourth time the incumbent's baseline moved in two days** (55.4% → 36.6% → 25.4% → 27.4%
on drawdown alone). Every move came from fixing the instrument, and every move was small after the
first. The sweep rows below were measured against the 08-14 baseline and compare configurations to
EACH OTHER on one instrument, which is the comparison that decides anything — so their rankings hold.
Absolute levels should be read as the 08-15 row.

**The incumbent does not clear the bar and never did.** That is its honest status, not a new finding —
it was approved at |t|>2.98 when 18 trials had been logged. Every candidate below is judged against
these numbers, because a screen whose rejections cannot be trusted is not a screen.

---

## 1. Universe — SETTLED. Do not narrow it.

Live sets `symbolLiquidityCap.MinAdvUsd = 0` and has no listing-age filter, so it routes off the whole
tradeable funding universe. That was never a decision; it is what reading the universe from the API
produces. Tested as if it were one:

| universe | CAGR | Sharpe | maxDD | open | t | topQ | negQ | postSpk |
|---|---|---|---|---|---|---|---|---|
| **FULL — what live trades** | **81.5%** | **1.33** | 25.4% | 6.9 | **2.21** | **30.8%** | **1/12** | 200.5% |
| DEEP only (the validated one) | 50.1% | 1.20 | **18.8%** | 4.3 | 2.01 | 36.4% | 3/12 | 90.1% |
| ADV ≥ $5M (292 syms) | 61.5% | 1.23 | 35.6% | 7.8 | 2.05 | 33.5% | 4/12 | 289.3% |
| ADV ≥ $20M (194 syms) | 79.5% | 1.24 | 30.5% | 6.6 | 2.06 | **61.8%** ⚠ | 5/12 | 112.5% |
| ADV ≥ $50M (80 syms) | 50.1% | 1.20 | 18.8% | 4.3 | 2.01 | 36.4% | 3/12 | 90.1% |

**No liquidity floor improves anything.** Each cuts return, raises drawdown and concentrates the
result. The $20M floor puts **61.8% of total absolute return in one quarter** — a regime, not an edge.
`ADV ≥ $50M` reproduces `DEEP` to the last digit, which is the definition of DEEP and a working
consistency check on the universe-override plumbing.

### Listing age — the look-ahead trap, recorded because it nearly shipped

A first version filtered on `len(d.funding[sym]) >= N`, the symbol's **total** print count today. That
selects instruments which survived long enough to accumulate them, then reports the survivors'
returns as if they had been tradeable all along.

| filter | INVALID (look-ahead) | HONEST (age as of entry) |
|---|---|---|
| age ≥ 30d | 80.7% CAGR | **18.5%** CAGR / Sharpe 0.88 / t 1.47 |
| age ≥ 90d | **96.4%** CAGR, Sharpe 1.47, 0/12 negative | **34.0%** CAGR / Sharpe 1.31 / t 2.19 / topQ 51.9% |
| age ≥ 180d | — | **9.7%** CAGR / Sharpe 0.54 / t 0.90 |

**A 78-point swing from look-ahead alone.** The honest answer inverts the conclusion: **filtering out
young listings cuts the edge by more than half.** Young listings are a return source this strategy
stands on, not a risk to be filtered out.

> This is NOT the same claim as the retracted "new listings carry the entire live result", which was
> a split on n=11 live trades over a cache gap. This is three years of data and a factor of four.

**Settled: the universe live trades is the right one. It has never been validated as the primary
universe, and that revalidation — not a narrowing — is the open work.**

---

## 2. Parameter axes — four of six confirm the incumbent

### Threshold — CONFIRMED at 2 bps

| thr | CAGR | Sharpe | maxDD | t | topQ | negQ |
|---|---|---|---|---|---|---|
| 1 bps | 59.0% | 1.08 | 38.9% | 1.79 | 27.0% | 3/12 |
| **2 bps (live)** | **81.5%** | **1.33** | **25.4%** | **2.21** | 30.8% | **1/12** |
| 3 bps | 51.5% | 1.03 | 25.4% | 1.71 | 31.7% | 3/12 |
| 4 bps | 80.6% | 1.32 | 33.4% | 2.21 | 35.7% | 4/12 |

thr=4 matches on return and loses on everything that matters: a third more drawdown, four negative
quarters, higher concentration. Consistent with the long-standing finding that thresholds above 2 draw
their result from the 2025Q3 spike.

### Hold — CONFIRMED at 48h, and it is a SPIKE

| hold | CAGR | Sharpe | maxDD | t | topQ | negQ |
|---|---|---|---|---|---|---|
| 24h | 35.6% | 1.03 | 36.6% | 1.72 | **53.3%** | 4/12 |
| **48h (live)** | **81.5%** | **1.33** | **25.4%** | **2.21** | **30.8%** | **1/12** |
| 72h | 50.4% | 1.12 | 37.0% | 1.88 | 52.4% | 4/12 |
| 96h | 49.7% | 1.04 | 24.1% | 1.73 | 34.6% | 3/12 |

Both neighbours put over half their result in one quarter. The hold surface is a spike, not a
plateau — which is a standing caution about 48h itself, not a licence to move off it.

### Stop — CONFIRMED at 1600 bps

| stop | CAGR | Sharpe | maxDD | t | topQ | negQ |
|---|---|---|---|---|---|---|
| 800 bps | 20.6% | 0.86 | 32.6% | 1.43 | 38.4% | 4/12 |
| 1200 bps | 35.6% | 1.24 | 35.9% | 2.07 | 38.0% | 4/12 |
| **1600 bps (live)** | **81.5%** | **1.33** | **25.4%** | **2.21** | 30.8% | **1/12** |
| 2400 bps | 79.0% | 1.30 | 24.4% | 2.17 | 31.1% | 3/12 |

Tightening is strongly negative. 2400 is a near-tie; 1600 keeps the edge on negative quarters.

### Risk — pure leverage, and 8% breaches the survivability line

| risk | CAGR | Sharpe | maxDD | worstMo | t |
|---|---|---|---|---|---|
| 4% | 47.5% | 1.24 | **17.2%** | −8.9% | 2.08 |
| **6% (live)** | **81.5%** | 1.33 | 25.4% | −13.0% | 2.21 |
| 8% | 147.4% | 1.58 | **39.8%** | −13.4% | 2.64 |

Sharpe barely moves — the signature of leverage rather than a different strategy. 8% lands on the
~40% drawdown where recovery mathematics stops being survivable. **Not a candidate.**

---

## 3. The two axes that DID move — candidates, neither shipped

### Slots — SHIPPED 24 AND REVERTED THE SAME DAY. Live is 16.

> #### CORRECTION 2026-08-22, and it inverts everything below this heading
>
> Everything in this section down to the 08-20 bimodality note was computed on a gross-ceiling model
> that **REFUSES** entries once the 85% ceiling is reached. `SizePortfolio` **SCALES** instead:
> `scale = grossCap / gross`, uniformly across the book. Those are different strategies — refusal
> leaves the strongest names at full size and drops the tail, scaling holds the whole book smaller —
> and the account settles which one it runs:
>
> | | model says | book shows |
> |---|---|---|
> | 16 slots, scaling | 85/(6×16) = 0.885 → 5.31% of equity = **$15.76** | big mode **$15.4–16.5** |
> | 24 slots, scaling | 85/(6×24) = 0.590 → 3.54% of equity = **$10.30** | new entries **$10.3–10.4** |
> | refusal | 6.00% of equity = **$17.34** | matches neither |
>
> Re-measured on the corrected engine, **the direction reverses**:
>
> | slots | CAGR | Sharpe | maxDD | t_NW | negQ |
> |---|---|---|---|---|---|
> | **16 (live)** | 56.8% | 1.14 | **23.5%** | 1.91 | **3/12** |
> | 20 | 41.0% | 0.97 | 31.6% | 1.62 | 4/12 |
> | 22 | — | — | — | 1.81 | — |
> | 24 | 47.2% | 1.34 | 29.2% | 2.16 | 5/12 |
> | 26 | — | — | — | 2.24 | — |
> | 28 | 56.4% | 1.67 | 31.4% | 2.63 | 4/12 |
>
> **Nothing clears the empirical bar 3.38 — not 24, not any slot count, and not the incumbent.**
> 24 is *worse* than 16 on CAGR, on drawdown and on negative quarters (5/12 against 3/12), winning
> only on Sharpe and on a t that does not clear. Under the refusal model 24 beat 16 on all four
> headlines at once. **That reversal is the finding**, and it is why 24 shipped on 2026-08-21 and was
> reverted on 2026-08-22 (`be069835` → `c5408e76`); `approved_values.json` carries the same reason.
>
> The t column is `slot_nw.py`, which recomputes on simulations already run and logs nothing. The
> four full rows are the revert commit's measurement. **No new trial was spent re-deriving this.**
>
> The 56.8% CAGR on the live row is a BLENDED figure across two regimes and should not be quoted on
> its own — see [`edge_is_two_eras`]. The comparison between rows is what this table is for.
>
> **What survives below:** the plateau geometry (22–28 really is broad, not a needle — that was a
> statement about grid spacing and it is still true), the $5-floor feasibility analysis, and the
> 08-20 bimodality correction. **What does not:** every verdict, every bar comparison, and both
> t_NW tables.


*Table below computed on the REFUSAL model — superseded, see the 2026-08-22 correction above.*

| slots | CAGR | Sharpe | maxDD | worstMo | open | t_naive | t_NW | topQ | negQ | postSpk |
|---|---|---|---|---|---|---|---|---|---|---|
| 12 | 71.8% | 1.26 | 29.2% | −11.8% | 3.0 | 2.11 | — | 36.3% | 4/12 | 228.7% |
| **16 (live)** | 81.5% | 1.33 | 25.4% | −13.0% | 6.9 | 2.21 | 2.23 | 30.8% | 1/12 | 200.5% |
| 20 | **127.7%** | 1.78 | **20.1%** | −13.3% | 11.0 | 2.98 | 2.89 | 37.4% | 1/12 | 591.2% |
| 24 | 109.1% | **2.60** | 21.0% | **−11.7%** | 12.6 | **4.34** | **4.22** | **30.5%** | **0/12** | 812.9% |
| 30 | 103.7% | 2.15 | 30.0% | — | 14.6 | 3.59 | 3.50 | — | — | — |

**Verdict: NOT SHIPPED — but only ONE of the two original reasons survives.**

1. ~~**It misses the bar.**~~ **RETRACTED 2026-08-18 by measurement.** The Sidak bar of 4.278 treats
   every logged trial as an independent look, which they are not -- near-duplicate features and
   neighbouring parameter values are the same look wearing different hats. `null_bar.py` measured the
   real bar by permutation on the full 692-symbol universe: destroy the feature-return link, re-run
   the ENTIRE search on the wreckage, record the best |t| it finds, 200 times.

   | median | p90 | **p95** | p99 | max of 200 |
   |---|---|---|---|---|
   | 2.47 | 3.15 | **3.38** | 4.02 | 4.96 |

   **The honest bar is 3.38, not 4.38.** slots=24 at t_NW 4.22 clears it, and clears p99 as well. The
   null was measured on the FEATURE search space (48 features); a sweep of 24 configurations of ONE
   construction is more dependent than that, so its own null would sit lower still. This is the
   conservative comparison, not a flattering one.

2. **24 is a spike, not a plateau** — Sharpe 1.78 -> **2.60** -> 2.15 across 20/24/30. Criterion 5 of
   the edge registry's bar exists for exactly this shape, and it is untouched by the bar correction:
   a peak that vanishes on either side of itself is a peak whether the threshold is 3.38 or 4.38.
   **This is now the only thing standing between 24 slots and production.**

### RESOLVED 2026-08-18 -- both objections are dead, and for independent reasons

`slot_plateau.py` measured the points the coarse grid skipped. A spike and a plateau are
indistinguishable at 4-wide spacing, so the word "spike" was a statement about the grid.

*Table below computed on the REFUSAL model — superseded, see the 2026-08-22 correction above.*

| slots | CAGR | Sharpe | maxDD | worstMo | plain t | **t_NW** | negQ |
|---|---|---|---|---|---|---|---|
| 14 | 57.1% | 1.07 | 23.0% | -8.1% | 1.80 | - | 3/12 |
| **16 (live)** | 87.0% | 1.39 | 27.4% | -13.2% | 2.33 | **2.32** | 0/12 |
| 18 | 93.6% | 1.45 | 25.0% | -10.2% | 2.43 | - | 2/12 |
| 20 | 143.6% | 1.85 | **19.8%** | -12.8% | 3.09 | **3.08** | 1/12 |
| 22 | 131.6% | 2.61 | 25.4% | -10.9% | 4.36 | **4.23** | 3/12 |
| **24** | 133.2% | **2.91** | 20.7% | -11.7% | 4.87 | **4.65** | **0/12** |
| 26 | **227.8%** | 2.30 | 29.0% | -11.6% | 3.85 | **3.84** | 1/12 |
| 28 | 122.5% | 2.59 | 33.7% | -12.0% | 4.34 | **4.20** | 2/12 |

**14-20 is a monotone ramp. 22-28 is a plateau** -- Sharpe 2.30 to 2.91, a spread of 23% of its own
mean, under the 25% line that separates a plateau from a needle. 24 has three high neighbours. It is
the top of a broad elevated region, not an isolated point, and the original 1.78 / 2.60 / 2.15 shape
was the 20/24/30 grid describing itself.

**24 slots clears the STRICT bar: t_NW 4.65 against Sidak 4.382.** It does not need the empirical-bar
correction at all. Two independent things moved since the 4.22 reading, and either alone would have
flipped the verdict:

* the bar was measured instead of assumed (4.38 -> 3.38 empirical), and
* the candidate's own t rose on refreshed caches (mark_price 605 -> 748 symbols, the `_1d` sets that
  had no writer at all until 2026-08-17).

The second is the one worth noticing: **the candidate did not get luckier, the instrument got
honest.** A configuration was rejected on data that was silently 12 days stale in places.

**t_NW, not plain t.** lags = 6, because a position opened at rebalance k is still open at k+1..k+5
(48h hold, 8h step) -- the overlap is the design, not a fitted parameter. The haircut is small here
(0.2-4.4%, ac1 within +/-0.016) because the ACCOUNT curve is clean; per-basket series are the ones
inflated ~1.65x.

**WHAT REMAINS IS AN OPERATOR DECISION, NOT A RESEARCH QUESTION.** At 6% risk, 24 slots request 144%
gross against the 85% ceiling, so the ceiling scales every position down: same total exposure, more
names. Per-position notional at $290 is $10.27 against the exchange's $5 floor, which binds after a
51% drawdown (68% at 16 slots). That is a forward risk at this account size, never a historical one --
`blocked_min_notional = 0` across the full history at every setting.

Ranked on risk inside the plateau: **24** (maxDD 20.7%, 0/12 losing quarters), 22 (25.4%, 3/12),
26 (29.0%, 1/12), 28 (33.7%, 2/12). If the choice is made on drawdown and quarter consistency rather
than on the Sharpe peak, it lands on 24 anyway -- which is the only reason to trust the peak at all.

**But the direction survives both objections.** The whole 20–30 band beats 16 on return, Sharpe and
drawdown simultaneously, on three independent points. What is untrustworthy is the choice of peak.

**The mechanism is understood and is not hidden leverage.** At 6% per position, 24 slots request 144%
gross against an 85% ceiling, so the ceiling scales every position down: the same total exposure
spread over more names. Confirmed against the data rather than assumed — `risk 4%` at 16 slots gives
the same per-position size with fewer names and returns 47.5% / Sharpe 1.24, half of what 24 slots
produce. The gain is **names, not position size**.

**Feasibility at the real $290 account** (exchange floor is $5 notional):

| slots | notional/position | $5 floor binds after |
|---|---|---|
| 16 (live) | $15.41 | 68% drawdown |
| 20 | $12.32 | 59% drawdown |
| 24 | $10.27 | 51% drawdown |
| 30 | $8.22 | 39% drawdown |

`blocked_min_notional = 0` at every setting over the full history, so the floor never binds
historically — it is a forward risk at this account size, not a modelled one.

#### CORRECTION 2026-08-20: that table used the MEAN, and the live book is bimodal

Measured against the actual open book (16/16 slots, equity $296.70, gross 68.9%):

```
6.0  6.1  6.1  6.2  9.8  14.8  14.8  15.4  15.5  15.5  15.5  15.5  15.5  15.6  15.6  16.5
```

Not a distribution around $15.41 — **two modes**. The four small positions are all SHORT, and that
is the neutrality-by-sizing mechanism working exactly as designed: it reaches the 20% net limit by
scaling the over-represented side down rather than refusing entries (net is −6.1% today). The small
mode is a permanent feature of a neutral book, not an artefact of one afternoon.

The floor binds on the small mode first, so the mean is the wrong statistic for it:

| slots | mean $ | drawdown to floor (mean) | p25 $ | **drawdown to floor (p25)** |
|---|---|---|---|---|
| 16 (live) | 12.78 | 61% | 9.80 | **49%** |
| 20 | 10.22 | 51% | 7.84 | **36%** |
| 24 | 8.52 | 41% | 6.53 | **23%** |
| 28 | 7.30 | 32% | 5.60 | **11%** |

And at today's equity, scaling the observed book to 24 slots puts **4 of 16 positions under $5 at
zero drawdown**. The original table's "51% drawdown" for 24 slots overstates the headroom by roughly
2x, because it modelled a book that does not exist.

#### 2026-08-20: three engine defects, and a conclusion I drew from them and then had to withdraw

Found by asking why the live book's per-position notional did not match the model's. All three were in
the published engine.

1. **The min-notional guard tested the wrong variable.** It checked `per_pos` — the size before
   side-balancing, conviction weighting, the gross scale and the capacity ceiling. The smallest ratio
   actually placed is 0.0060 of equity, a tenth of the 0.0600 tested, so 2,107 of 6,921 entries were
   sized below the $5 exchange floor while `blocked_min_notional` reported 0.
2. **The book counter sampled a subset of periods, before that period's own entries.** It ran only
   where candidates existed — 1,693 of 3,066 — so the reported 7.43 average against a live book of 16
   was partly a property of the counter. Time-weighted the same run holds 13.5. Part of the "book a
   twelfth the live size" gap was in the instrument reading the book.
3. **The gross ceiling was enforced by refusal where `SizePortfolio` scales.** The comment claimed
   "same skip-don't-scale semantics as the live SizePortfolio"; the live line is
   `scale = grossCap / gross`, uniform over every target.

**THE WITHDRAWAL, AND IT MATTERS MORE THAN THE FIXES.** Having found the floor untested, I made the
engine REFUSE sub-floor entries and published the consequences: the book fully directional 43.8% of
the time, a quarter of the positions unplaceable at 24 slots, slots "arithmetically unavailable at
$2 short", the 24-slot Sharpe collapsing 2.97 → 1.83. **All of that is withdrawn.** The live entry
path does not refuse — it clamps up:

```csharp
if (lot.MinNotional > 0m && lot.MinNotional > targetNotional)
    targetNotional = lot.MinNotional;
qty = CeilToStep(targetNotional / px, lot.StepSize);
```

`ExecutionIntent.cs:45` really does reject below-minimum orders, but the EdgeLibrary path never
presents one. The account settles it: the smallest live position is **ONGUSDT at $5.0046** — 62 units
at 0.08072, a $5.00 target rounded up to the lot step. A clamp, not a coincidence.

So refusal was itself a mismatch with the live sizer — the same shape as the gross-ceiling comment
this section corrects. One wrong model replaced by another is not progress, and it produced four
confident numbers about a system nobody is running.

**What the floor actually costs, on the corrected engine (clamp-up, live semantics):**

| slots | CAGR | Sharpe | avg open | maxDD | clamped to floor | book \|net\| mean |
|---|---|---|---|---|---|---|
| **16 (live)** | 77.3% | 1.29 | 13.5 | 27.3% | 2,567 | **34.6%** |
| 20 | 97.2% | 2.37 | 16.2 | 31.6% | 2,930 | 40.3% |
| 24 | 132.5% | 2.77 | 18.2 | 25.6% | 3,424 | 41.3% |
| 28 | 166.7% | 2.64 | 19.9 | 29.6% | 3,921 | 40.1% |

Not a cliff — a degradation. Neutrality scales the HEAVY side down, so the clamped positions are the
heavy side, and raising them back to the floor leaves the book more tilted the heavy way than the
limit intends. The declared limit is 20% of gross; the modelled book averages **34.6%** at the live
setting and rises with slots. **At this account size the neutrality mechanism cannot fully express
itself**, and that is a real cost of small capital rather than a reason not to raise slots.

`avg_open` also lands at 13.5 against the live 16 — the closest the model has come to the account.

**The slot direction survives everything above:** 16 is the lowest Sharpe and the slowest to prove
itself in every cut measured. The peak still is not robust (fastest-to-proof was 24/24/28/20 across
four earlier cuts), which is why the value stays at 16 pending an operator decision rather than moving
to whichever row is highest today.

This does not reverse the slot direction — every point in the 20–28 band still beats 16 on return,
Sharpe and drawdown simultaneously. It sharpens what the operator objection actually is: not "the
floor might bind after a bad year" but "**a quarter of the book stops opening immediately, and the
neutral side is the quarter that goes**". Whether the remaining names still reach 24 effective slots
is unmeasured; `portfolio_sim` reports `blocked_min_notional = 0` over history because history was
never run at $296.

The clean resolution is capital, not a parameter: every row above scales linearly with equity, so at
$600 the 24-slot p25 sits at $13.20 and the question disappears.

### The book runs at 30% net against a declared 20% limit — measured on the account, 2026-08-20

`MaxNetExposurePctOfGross` is enforced on the entry BASKET. Nothing constrains the BOOK six
overlapping baskets add up to, and until now the only live figure was a single spot reading of −32.6%
taken on 2026-08-15 — from which `portfolio_sim`'s `book_neutral` mode was left off by default.

`live_book_neutrality.py` reconstructs the book from the ledger's own open intervals: 46 eight-hourly
samples over 15.5 days, 112 closed positions plus the 15 open.

| | mean | median | outside the 20% limit | fully directional | avg open |
|---|---|---|---|---|---|
| **live** | **30.1%** | **23.4%** | **50.0%** | **0.0%** | 14.0 |
| model, basket-only (default) | 34.6% | 26.9% | 58.4% | 9.6% | 13.5 |
| model, `book_neutral=True` | 28.1% | 18.0% | 45.2% | 10.3% | 13.6 |

**The account sits between the two modes on every central statistic**, so this does not settle which
one models the sizer correctly, and the 2026-08-15 conclusion should stop being quoted as though it
had. The one statistic that discriminates goes against both: the account has never been fully
directional, where the models are 9.6–10.3% of the time over full history and 23.1% in book-neutral
mode on recent windows. At 23.1% the chance of seeing none in 46 samples is about 6e-6, so the account
refuses that configuration; at 9.6% it is ~1%, which is marginal.

**What is settled: the configured limit is not what the account achieves.** 20% declared, ~30% run,
outside it half the time.

**And the obvious response is measured to be wrong.** "The book breaches its limit, tighten it" fails
twice over. Tightening the BASKET limit makes the book breach MORE often, not less — 10% takes it to
72.4%, because the same drift is measured against a tighter line. And enforcing neutrality at the BOOK
level costs a third of the return: CAGR 48.0% / Sharpe 0.95 against 77.3% / 1.29 for the basket-level
enforcement the account actually runs.

So the drift is not free risk sitting there to be removed — on this model it is bound up with where
the return comes from. It is now reported every cycle in the decision state
(`BookNetPctOfGross`, `BookNeutralityBreached`), which is the right place for it: visible, and not
silently acted on. Constraining it is a trading-path decision with a measured price attached.

### Neutrality limit — monotone, tighter is better

| net limit | CAGR | Sharpe | maxDD | worstMo | t | topQ | negQ |
|---|---|---|---|---|---|---|---|
| **10%** | **93.4%** | **1.47** | **23.9%** | −12.6% | **2.45** | 32.5% | **0/12** |
| 20% (live) | 81.5% | 1.33 | 25.4% | −13.0% | 2.21 | 30.8% | 1/12 |
| 30% | 80.9% | 1.31 | 28.5% | −12.6% | 2.19 | 29.0% | 1/12 |
| 50% | 76.5% | 1.25 | 29.4% | −16.0% | 2.08 | 36.5% | 3/12 |

Monotone across four points — no spike. Better return, Sharpe, drawdown and zero negative quarters at
10%. **Below the bar (2.45), so not shipped**, but it is the cheaper of the two candidates in risk
terms: same gross, same names, only a stricter side balance.

---

## Quarter decomposition — slots, full history

Kept because a headline that survives every aggregate can still die here, and because these are the
rows anyone re-testing slots will want.

| quarter | 16 | 20 | 24 | 30 |
|---|---|---|---|---|
| 2023Q4 | 2.3% | 2.7% | 10.9% | 3.6% |
| 2024Q1 | 6.1% | 7.6% | 7.9% | 12.3% |
| 2024Q2 | 7.2% | 6.9% | 6.7% | 11.0% |
| 2024Q3 | 7.7% | 9.6% | 8.1% | 8.9% |
| 2024Q4 | 2.7% | −1.6% | 1.4% | 6.6% |
| 2025Q1 | 1.9% | 3.4% | 0.5% | −7.4% |
| 2025Q2 | 3.6% | 20.7% | 21.0% | −8.0% |
| 2025Q3 | 39.3% | 61.1% | 25.9% | 9.6% |
| 2025Q4 | 66.0% | 31.8% | 20.0% | 51.6% |
| 2026Q1 | 15.8% | 20.7% | 52.1% | 64.2% |
| 2026Q2 | −6.7% | 108.9% | 74.2% | 48.3% |
| 2026Q3 | 54.6% | 16.0% | 14.3% | 40.0% |

---

## Live vs model — settled, and the earlier alarm was a bad question

The model was compared against a 22-day live sample and appeared to disagree violently. It does not.
Resampling the model's own 22-day windows in the live era, 20,000 draws:

| 5% | 25% | median | 75% | 95% |
|---|---|---|---|---|
| −14.6% | −10.6% | +7.2% | +16.7% | +33.5% |

**37% of 22-day windows lose money; the live −7.4% sits at the 27th percentile.** Never judge a model
against a point estimate. The remaining honest comparisons:

* bench blindness to live entries: **0%** (was 28% before the funding cache was completed)
* signal agreement at the live entry instant: **83% same side, 0% opposite**
* same-trade agreement: **84% same sign**, and live's realised mean beats the model's on those trades
  * **Re-measured 2026-08-19 and now RUNNABLE, not a number in a document.** `live_checkpoint.py`
    prices every live closed trade through the same bench and compares trade for trade: **99 of
    100** priced, **94.9% same sign**, 92.9% same exit reason, stop rate 20.2% model vs 17.2%
    live. The magnitude gap is confirmed and large -- model +33.7 bps against live +152.3 on the
    SAME trades -- and is recorded rather than gated on, because the account fills as maker at
    prices the model does not model. Baseline frozen in
    `storage/research/live_checkpoint_baseline.json`.
  * It is now a **gate**: `verify_candidate.py` refuses to accept a candidate whose bench has
    gone blind (<90% coverage) or drifted more than 2 SE below that baseline. Both refusal
    branches were proven by mutation on the day they were written.
* modelled book 9.3 in the live era against 16 live — the counter samples before entries and the 85%
  gross ceiling binds near 14, so the residual is smaller than it reads, but it is **not closed**

---

## Kelly sizing inputs — measured 2026-08-16, NOT approved

Kelly-based sizing appeared on the live edge (`kellyWinRatePct 86.4`, `kellyProfitFactor 0.42`,
`kellyFractionMultiplier 0.25`), turning `riskPerTradePct` from the sizing target into a ceiling with
the actual notional derived from `f* = W − (1−W)/PF`. The config gate halts the deploy on all three
because none has a row in `approved_values.json`. These are the measurements that decision needs.

**`kellyWinRatePct = 86.4` is not a win rate.** On the corrected bench over 132,944 candidate trades:

| quantity | value |
|---|---|
| closes NOT by stop (hold-expiry) | **86.2%** |
| trades that are actually PROFITABLE | **48.9%** |
| profit factor | 0.988 |

86.2 against 86.4 — the configured figure is the hold-expiry rate, exactly as its own comment
describes. But surviving to hold-expiry and winning are different events: most survivors close
negative. Substituting the measured W and PF gives **f\* = −0.027** — Kelly declining the bet.

**Both of those are averages over every candidate, and live trades the top 16 by signal strength.**
That is the same trap as the per-trade mean (+58.73 vs −4.78 bps on identical data, differing only in
population). On the population that is actually traded — **67 real closed trades**:

| | live trades |
|---|---|
| win rate W | **56.7%** |
| profit factor | **1.324** |
| hold-expiry rate | 77.6% |
| **Kelly f\*** | **+0.240** → quarter-Kelly **+6.01%** |

**Quarter-Kelly on the real population lands on 6.01%, against the 6% chosen by parameter sweep.**
Two independent methods agreeing to the third decimal is a genuine argument for the deployed position
size — the strongest support it has.

The configured calibration gives 13.5% and stays harmless only because the ceiling clamps it. Remove
or raise the ceiling and it doubles position size on a substituted quantity.

**Not approved here.** Writing these into `approved_values.json` would bless a money-path change
authored elsewhere and unblock a deploy that activates Kelly sizing on real money. That is an
operator decision. The measurement is recorded so it can be made on evidence.

---

## What is still open

1. **Revalidate the wide universe as the primary one.** It is what live trades and it measures better
   than the validated DEEP set, but no formal validation was ever run against it.
2. **The book still does not match** — 9.3 modelled against 16 live.
3. **Nine symbols remain unpriceable** (six Korean tokenized equities and three CJK-tickered meme
   perps, all listed within days). Irreducible: a perp listed yesterday has no history. Counted by
   `blocked_unpriceable`.
4. **Neither candidate is shipped.** Both are operator decisions and both are real-money changes.

## What NOT to re-run

Threshold, hold, stop and risk are settled on this instrument — four axes, sixteen configurations,
all confirming the deployed values. Liquidity floors and listing-age filters are settled negative.
Re-running any of them spends a trial and raises the bar for the work that has not been done yet.

## Re-sweep of the dead-mark-cache era (2026-08-18)

`edge_has_no_tuning_headroom_left` swept every axis on 2026-08-13 and closed all of them. **1,378 of
the ledger's trials -- 32% -- were logged between 08-06 and 08-13**, and that era ended when the
`mark_price` cache was found dead. That cache is the series the catastrophe stop resolves against, so
those sweeps ran with stops that largely did not fire. Every conclusion from it is suspect by
provenance, not by disagreement.

Re-run on corrected data at account level with Newey-West (lags=6). **Three of the four axes are
confirmed. One is overturned.**

### Hold -- the "fragility" was the dead stop, not the edge

The 2026-08-13 sweep read hold=5 -> +15.6%, hold=6 -> +30.3%, hold=7 -> +4.9% and concluded: *"the
hold surface is a spike, not a plateau ... the incumbent may be sitting partly on luck ... it IS a
reason not to describe 48h as robust."*

| hold | CAGR | Sharpe | maxDD | worstMo | t_NW | negQ |
|---|---|---|---|---|---|---|
| 16h | 28.7% | 0.85 | 41.1% | -16.2% | 1.40 | 5/12 |
| 24h | 36.1% | 1.04 | 36.8% | -18.0% | 1.73 | 4/12 |
| 32h | 50.1% | 1.31 | 29.5% | -13.4% | 2.15 | 3/12 |
| 40h | 81.5% | 1.71 | 37.0% | -17.9% | 2.83 | 3/12 |
| **48h (live)** | 87.0% | 1.39 | 27.4% | -13.2% | 2.32 | **0/12** |
| 56h | **98.6%** | 1.71 | 23.5% | **-7.4%** | 2.88 | 3/12 |
| 64h | 76.8% | **1.78** | **15.3%** | -8.3% | **2.92** | 2/12 |
| 72h | 56.1% | 1.21 | 37.2% | -11.5% | 2.03 | 3/12 |
| 96h | 56.4% | 1.13 | 22.4% | -10.4% | 1.85 | 3/12 |

**Smooth, not a spike.** 40/48/56/64h read 81.5 / 87.0 / 98.6 / 76.8 -- no adjacent 2x swing anywhere.
The swings that prompted the fragility warning were a stop that did not resolve. **48h does not sit on
luck**, and the warning is withdrawn.

56h and 64h beat 48h on risk-adjusted measures (64h: Sharpe 1.78, maxDD 15.3%, the best on the axis).
**Nothing here is shippable** -- the best t_NW on the axis is 2.92 against an empirical bar of 3.38.
This is a flat region, not a better peak, and 48h is the only point on it with zero losing quarters.

### Stop width and threshold -- both confirmed

| stop | CAGR | Sharpe | maxDD | t_NW | negQ | | thr | CAGR | Sharpe | t_NW | negQ |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 800 | 28.6% | 1.08 | 33.0% | 1.73 | 4/12 | | 1.0 | 72.8% | 1.22 | 2.03 | 2/12 |
| 1200 | 37.4% | 1.34 | 35.9% | 2.12 | 3/12 | | 1.5 | 88.9% | 1.39 | 2.31 | 1/12 |
| **1600 (live)** | 87.0% | **1.39** | 27.4% | **2.32** | **0/12** | | **2.0 (live)** | 87.0% | **1.39** | **2.32** | **0/12** |
| 2000 | 75.7% | 1.27 | 27.3% | 2.13 | 1/12 | | 2.5 | 83.6% | 1.36 | 2.25 | 1/12 |
| 2400 | 77.9% | 1.28 | 24.4% | 2.14 | 3/12 | | 3.0 | 45.7% | 0.97 | 1.59 | 3/12 |
| 3200 | 88.1% | 1.39 | 28.3% | 2.29 | 2/12 | | | | | | |

Both incumbents survive on the corrected instrument. thr=3.0 collapses exactly as the regime-trap note
predicted, and no stop setting clears any bar -- the axis is genuinely flat and 1600 is its best point.

### The finding worth more than any single row

**Every live parameter is the unique zero-losing-quarter point on its own axis.** thr 2.0, stop 1600,
hold 48h -- each is the only value on its sweep with 0/12 losing quarters, and it is the incumbent in
all three cases. Slots is the exception that proves it: 16 has 0/12, and so does 24.

A configuration fitted to noise does not do that. Three independent axes agreeing on the same corner
is the strongest evidence this project has that the live config is a real optimum rather than a
survivor of selection.

### So the 2026-08-13 conclusion was 3/4 right, and its own caveat named the exception

That sweep ended with *"Do not propose raising slots again without first widening the signal"*, having
measured 20/24/30 slots as **identical** to the third significant figure (+30.3% / 1.58 at all three).
Identical readings at three points are not a measurement of the axis -- they are the axis not binding.
Candidate supply was the constraint, median ~5 qualifying per rebalance.

**The signal was then widened**: the funding cache went 92 -> 605 -> 748 symbols as three incompatible
on-disk formats were found and fixed. Today the same sweep shows average open positions of 7.4 at 16
slots and 12.6 at 24. The cap binds again, and the memory's own precondition has been met.

## Neutrality x slots, 2026-08-18 -- the two unshipped candidates do not compose

Both unshipped candidates in this document -- slots 20-30, and a neutrality limit of 10% instead of
the live 20% -- were swept ONE AT A TIME against the live configuration. That is only valid if the
axes do not interact. They interact strongly, and negatively.

| Sharpe | net 10% | net 15% | **net 20% (live)** | net 30% |
|---|---|---|---|---|
| **16 slots (live)** | 1.47 | 1.22 | **1.39** | 1.48 |
| **24 slots** | 1.99 | **2.92** | **2.90** | 2.23 |

    tighten neutrality to 10% alone   +0.08
    raise slots to 24 alone           +1.51
    both together                     +0.60
    sum of the two singles            +1.60
    INTERACTION                       -0.99

**Shipping both would have produced Sharpe 1.99 where 24 slots alone produces 2.90.** Two candidates
recorded in the same document, each measured correctly in isolation, and combining the winners
destroys most of the gain. Sweep one axis at a time to FIND a direction; never compose the results.

**"Neutrality limit -- monotone, tighter is better" is WITHDRAWN.** At 16 slots the axis is not
monotone and is not an axis: 10% -> 1.47, 15% -> **1.22**, 20% -> 1.39, 30% -> **1.48**. The best cell
is the LOOSEST limit, the worst sits between two better neighbours, and no point clears any bar
(t_NW 2.05-2.44 against an empirical 3.38). That is a flat surface read as a trend.

**At 24 slots it becomes a real axis with a plateau at 15-20%.** Both clear the STRICT Sidak bar --
t_NW 4.63 and 4.64 -- and both edges of the grid fall away (10% -> 1.99, 30% -> 2.23). The live value
of 20% is confirmed, at the slot count it would actually run at, and it is the best cell on drawdown
(20.7%) and the only one with zero losing quarters.

**So the live neutrality setting needs no change, and it needed this measurement to say so.** The
recorded candidate would have been an error precisely where it was about to be applied.

## Every axis re-checked AT 24 SLOTS -- the change carries no hidden re-tuning

The threshold, hold and stop confirmations earlier on 2026-08-18 were all measured at 16 slots. The
neutrality grid then showed axes CAN interact at -0.99 Sharpe, so "confirmed at 16 slots" is not the
same statement as "confirmed", and 24 slots is the change on the table.

Re-run at 24 slots:

| axis | live value | Sharpe | maxDD | negQ | t_NW | verdict |
|---|---|---|---|---|---|---|
| threshold | **2.0** | 2.90 | 20.7% | **0/12** | **4.64** | live wins; 3.0 collapses to 1.38 |
| hold | **48h** | 2.90 | 20.7% | **0/12** | **4.64** | live wins; 56h falls to 1.69 |
| stop | **1600** | 2.90 | 20.7% | **0/12** | **4.64** | live holds -- see below |

**The stop row needed the same correction the blend rule needed.** 3200 bps reads Sharpe 2.91 against
1600's 2.90 and the script called it "DIFFERENT WINNER". A 0.01 difference against a 2xSE margin of
0.06 is a tie printed as a verdict, and 3200 is worse on both risk measures -- maxDD 27.1% against
20.7%, and 1 losing quarter against 0. Ranking on a single metric with no margin is the defect this
project keeps re-fixing; the script now carries the margin.

**So raising slots to 24 is a ONE-PARAMETER change.** Threshold, hold and stop keep their live values,
neutrality keeps its live 20%, and at 24 slots the live configuration clears the STRICT Sidak bar on
every one of those axes (t_NW 4.64 against 4.383) with zero losing quarters. The only axis that
interacts at all is neutrality, and there the live value also holds.

---

## Sub-8h open interest — MEASURED DEAD 2026-08-23

`MetricsData` downsamples `binance_oi_cache` to the 8h grid at load. Correct for a LEVEL query, and
it means the **path** between two stamps has never been askable: all ~3,681 positioning trials in the
ledger are levels or differences of levels.

The axis was worth opening — measured before spending a trial:

| | |
|---|---|
| native sampling interval | **300s**, not the 900s the loader's docstring claimed (corrected) |
| discard at 8h | 95 of every 96 observations |
| within-bucket OI range vs the 8h step | **1.99x** — two thirds of OI movement invisible |
| OI depth today | 610 days median, 435 symbols over a year (was 2.5 months when `edge_sweep_2026_07_20` closed on it) |

**The answer is no.** `oi_churn` (how far OI travelled inside the window) and `oi_revert` (how much it
kept — a build that unwound and a build that held are the same number at 8h), cross-sectional, 48h
hold, full 699-symbol universe:

**26 hypotheses, ZERO survivors — 24 below the 10.5 bps cost floor, 2 on coverage.**

**AND AS A GATE ON THE INCUMBENT — also rejected, both directions**, tested 2026-08-23 because a
filter needs no directional spread of its own, only the ability to mark where someone else's signal
fails. Quintile cutoffs recomputed per rebalance; both directions declared before running.

| | CAGR | Sharpe | maxDD | t_NW | negQ | topQ |
|---|---|---|---|---|---|---|
| incumbent | 54.7% | 1.11 | 23.5% | 1.86 | 3 | 27% |
| exclude HIGH churn | 14.3% | 0.71 | 30.4% | 1.17 | 5 | 34% |
| exclude LOW churn | **60.7%** | **1.57** | 24.2% | **2.64** | 4 | **42%** |

`exclude_high` is worse on every axis. `exclude_low` beats the headline and **the quarter table says
why, and it is not an edge** — it does not refine the signal, it reshuffles which quarters win:
2025Q3 +30.7% → −8.3%, 2026Q3 +41.7% → +6.6%, paid back by 2026Q2 −7.1% → +49.0% and 2025Q4 +45.7%
→ +85.7%. Two quarters buy two quarters, concentration goes 27% → 42%, and t_NW 2.64 is still under
the empirical 3.38. Exactly the shape that ranked three of the sixteen earlier gates above the
incumbent on return-per-drawdown before the quarter table caught them.

Do not re-run this exact cut. `oi_churn.py` stays, so the next question about positioning PATH costs a
screen rather than a day. What is NOT tested and remains open: finer buckets than 8h, churn as a
FILTER on the live edge rather than a standalone cross-sectional signal, and any of this at a hold
other than 48h.

> **The first run of this said t = 28.10.** Sixteen features clearing every cheap check, 11/11
> quarters, correlation +0.03. It was look-ahead — buckets stored under their START timestamp, so the
> feature at t was built from t to t+8h. What caught it was not a check but a ratio: the live edge
> scores **t 3.37** on the same screen, and a positioning feature eight times the incumbent is a
> broken instrument. Keep that comparator in front of any candidate this file ever gains.

---

## Carry: a first-order defect raised, measured, and killed by the exchange — 2026-08-31

`Data._load_funding` writes every parsed row as `d[round(t / H8) * H8] = (rate, px)`, so two rows in
the same 8-hour bucket collapse to one. Counted against the cache that is **744,576 of 2,331,373 rows
discarded (31.9%)**, and over the last 90 days **49.2% of the total |rate| in the cache never reaches
the simulator**. 396 of 735 symbols carry about two rows per bucket, 26 carry three or more.

Read as prints that is first-order and it points one way. The incumbent is INVERTED — it takes the
side that PAYS — so a model blind to half the payments understates its own cost, on exactly the
short-cadence names that cluster on new listings, the cohort this file concludes the edge lives in.
Summed over **152,606 simulated entries** at the live threshold the missing charge came to **−30.6 bps
a trade** against a modelled mean near +50: enough to delete the edge and to explain
`edge_lives_in_new_listings` as an artefact.

**It is not a defect. `carry_reconcile.py`, 213 real closed trades, each measured three ways over its
own entry-to-exit window:**

| | mean carry | vs the ledger |
|---|---|---|
| **ledger — what Binance actually charged** | **−48.5 bps** | — |
| 8h-collapsed — what the model books | −43.0 bps | **−5.5 bps, t −2.60** |
| every cache row, summed | −117.5 bps | **+69.0 bps, t +7.03** |

**The raw sum is wrong by a factor of 2.4.** `storage/funding_cache` mixes the settled archive with
SNAPSHOTS of the running rate written by the collector at its own polling cadence. COTIUSDT settles
every 8 hours and has hourly rows whose values drift smoothly (−0.00143 → −0.00104 → −0.00066 inside
three hours); LABUSDT's 4-hourly rows sit pinned at the 0.005% base rate. There are **zero duplicate
timestamps in 2,325,164 rows**, so the extra rows are real observations — they are simply not
payments. `round(t / H8) * H8` keeps the last snapshot in each bucket, which is close to the settled
rate, and **the loader is accidentally right for a reason nothing in it states.**

**Two things survive, and they are why the file is kept.**

1. **The model is optimistic on carry by 5.5 bps a trade, t = −2.60 on n = 213**, roughly uniform
   across cadence (−4.1 at 8h, −6.6 at 4h) so it is general and not the cadence story it looked
   like. It is in **no** cost model — `calibrate_costs` measures stop slippage and fill rate, never
   carry — so it is additive to both, and it is larger than the 3 bps entry-adverse-selection
   constant the project already carries.
2. **The cache is a landmine for the next hypothesis.** Summing it row-wise is the obvious thing to
   do and inflates carry 2.4x. Anything reaching for funding outside `Data` is exposed. Any carry
   number not checked against `accruedCarryBps` is a claim about a cache, not about money.

**What caught it was the ledger, not a review.** The internal instruments agreed with each other:
`checkpoint_decompose` compares the same two quantities and reported carry differences of +2.6 and
−4.0 bps, noise, on its subsets. A hypothesis about the cache can only be settled by something
outside the cache — the third instance of `external_reconciliation_finds_what_internal_cannot`.

## A bar measured on one book does not transfer to another — 2026-08-31

`definitive_null.py` is the 2026-08-31 null, lifted out of a scratch directory into the repository
and generalised to any signal in the `verify_candidate` registry. The measurement that overturned
three published bars was not in the repository and therefore could not be pointed at a candidate.

It carries a `--diagnose` mode, and the reason is structural: the permutation's power comes from slot
competition and from notional weighting, so a signal whose candidate pool never exceeds its free
slots has a near-degenerate null and any p-value from it describes the construction rather than the
evidence. Ten permutations answer that for the price of ten, before paying for two hundred.

| | account `t_NW` | book | median pool | null over 10 perms |
|---|---|---|---|---|
| live (incumbent) | 1.16 | 13.5 | 15 | 0.10 – 1.95 |
| **age 30–90d** | **2.04** | **5.2** | **5** | **0.79 – 2.36** |

**Neither is degenerate, and the band's null sits materially HIGHER than the incumbent's.** A book of
5.2 positions is a third as diversified, so its account curve is noisier and a random signal reaches
a larger `t` through it. That is not a detail: the band's headline advantage — `t_NW` 2.04 against
1.25 — is measured against a null the incumbent does not share.

**So the published 1.28 is the incumbent's bar and nobody else's.** Reading "the band scores 2.04"
next to "the bar is 1.28" gives a pass that has not been earned; at ten permutations the band was
already beaten once, which is a point estimate near p = 0.10 rather than the p ≈ 0.02 the incumbent's
distribution would have implied. Ten draws cannot resolve a tail — that is this file's own lesson
from the 60-permutation p = 0.033 — so the 200-permutation run is what decides it. **Every candidate
gets its own null, on its own book.**

### The live account's own answer on the band, out of sample

The burn-in carries no multiple-testing penalty, so it is worth asking directly. 215 closed trades of
`funding_momentum_neutral`, split by age at entry using each symbol's first funding print:

| band | n | mean bps | win % | stop % |
|---|---|---|---|---|
| 0–30d | 32 | +121.2 | 56.2 | 6.2 |
| **30–90d** *(the candidate)* | **35** | **−110.9** | 48.6 | **11.4** |
| 90–180d | 5 | +495.5 | 80.0 | 0.0 |
| 180d+ | 143 | −13.3 | 50.3 | **25.2** |

**On return the live account does not support the band** — it is the worst of the four at −110.9 bps.
It does not refute it either: `t = −0.85` on n = 35 with a per-trade sd near 770 bps, which is the
same wall every live measurement on this account hits.

**The stop-rate split by age exists in BOTH instruments and they point OPPOSITE WAYS.** First
reading of this compared only the incumbent (17.35%) against the band (15.96%) and concluded the
model had no age split. Wrong question. Asked across the bands (`stop_rate_by_age.py`):

| | model stop % | model EV bps | live stop % | live n |
|---|---|---|---|---|
| age 0–30d | **24.88** | −52.7 | **6.2** | 32 |
| age 30–90d | 15.96 | **+77.0** | 11.4 | 35 |
| age 90d+ / 180d+ | **14.71** | −2.2 | **25.2** | 143 |
| incumbent, all | 17.35 | +28.9 | 19.7–20.9 | 201 |

**The model has a 10-point spread across age and it runs backwards.** It says the newest names stop
most and the oldest stop least; the account says the exact opposite. On the one band that is defined
identically in both — 0–30d — the gap is 24.88% against 6.2% on n = 32, which is **4.3 binomial SE**.
On the old end it is 2.9 SE. Both ends disagree significantly, on the single quantity that determines
the entire edge.

**Hypothesis, untested and named so it is not forgotten:** a perp listed days ago has almost no mark
history, and the first bars of one are chaotic — the raw mark cache's opening rows carry ranges like
open 1.00 / high 1.61 / low 1.00. If `stop_hit_ms` reads those, the model fires stops on the listing
event itself. That would inflate the modelled stop rate on exactly the young cohort, and it is the
same coverage-and-clamping class as the `price_at` defect fixed 2026-08-22. It also cuts against the
model's own claim that the edge lives in young names.

**And note what the model's own EV column says:** the band is its best slice at +77.0 bps and the
90d+ majority of the live book earns −2.2. The book is carrying two thirds of its positions for
nothing — but the band still fails its own null at p = 0.130, so this is a diagnosis, not a trade.

The band's modelled drawdown advantage — 15.1% against 35.1% — therefore does NOT come from stopping
less. It comes from where this file already put it: the $5 exchange floor, which clamps a
13.5-position book 3,149 times for $8,053 of unwanted exposure and a 5.2-position book 291 times for
$573.

## The verdict moves with the END DATE, and by more than the distance to its own bar — 2026-09-01

Re-running the incumbent through `definitive_null.py` gave `t_NW` **1.1583**, not the **1.2254** the
2026-08-31 null used to compute p = 0.055. The candidate it was being compared against, `age_30_90d`,
reproduced to the third decimal — so this was not a refactor. Dropping the last three rebalances,
one day of data, restores 1.2254 exactly.

**So the same configuration, over the same start, scored differently because one more day had
arrived.** Swept across thirty-one trading days of end-date, changing nothing else:

| | |
|---|---|
| `t_NW` range | **1.015 – 1.320** |
| spread | **0.305** |
| the published null p95 | **1.28** |
| end-dates on which the incumbent CLEARS p95 | **8 of 31** |

**On roughly a quarter of the days in the last month this edge clears its own bar, and on the rest it
does not.** Nothing about the strategy changes between those readings. p = 0.055 was never a verdict,
it was a verdict *as of 2026-08-28*, and the file that produced it kept no distribution — so
re-judging the same edge one day later required paying ninety minutes again. It now saves the null
samples to `storage/research/definitive_null_<signal>.json`.

**What this does NOT say.** It is not instability in the edge; it is the ordinary sampling noise of a
`t` computed over a 1,984 bps per-trade spread, seen for the first time because nobody had varied the
end date. It is the same wall as `burn_in_n150_reaches_t120` arriving from a third direction.

**What it does say, and it is a rule.** A candidate and the incumbent must be measured on the SAME
snapshot, and a bar and the number it judges must come from the same one. The doc's own comparison —
band 2.04 against incumbent 1.25 — mixes two dates; on today's data it is **2.040 against 1.158**.
Quote a boundary p with the date attached, or do not quote it.

**Checked and clean while looking:** the account return series is 78% exact zeros, because equity
moves only when positions close. That could have inflated every account `t` by padding the sample.
Measured on non-zero steps only, `t_NW` goes 1.158 → 1.124 for the incumbent and 2.040 → 2.159 for
the band — inside the daily wobble either way. Newey-West and the naive `t` also agree to three
decimals (1.1583 against 1.1574), which is `overlapping_holds_inflate_every_tstat` confirming itself:
the basket series is autocorrelated, the account series is not.

## The five false stops: the mechanism was named, measured, and it does not hold — 2026-09-01

`checkpoint: the 65 bps model-account gap is not mispricing, it is five false stops` recorded a
plausible mechanism and explicitly declined to act on it: the model detects stops on **1h MARK bar
extremes** while the account needs the mark to reach the level *and* an order to fill, so an intrabar
wick the account never traded through would produce exactly that shape. It asked for the measurement
before anything changed.

The measurement isolates the RULE from the entry. Each of the account's own 215 closed trades is
replayed through `stop_hit_ms`' rule on its own recorded entry price and side, over its own 48h
window, and classified by whether the mark's adverse EXTREME breached 1600 bps while no bar's adverse
CLOSE ever did — a stop that exists only on a wick:

| the model's rule says | the account did | n |
|---|---|---|
| sustained breach | **stop** | **35** |
| **wick only** | **stop** | **6** |
| wick only | held to expiry | **2** |
| no breach at all | held to expiry | 142 |
| no breach at all | **stop** | **1** |
| *(no breach)* | *phantom-position evicted* | *12* |
| *(sustained)* | *phantom-position evicted* | *2* |

**A wick on the 1h mark stops the live account too — six times out of eight.** Given the same entry,
the model's stop rule reproduces the account's own stop decision on **183 of 186 comparable trades,
98.4%**, and the three disagreements split in both directions.

**So the divergence the checkpoint found is not in the stop rule.** Whatever produces it lives in the
entry — the price, the timing, or which name got the slot — and not in reading bar extremes. The
mechanism was worth naming and is now worth dropping; the 5-versus-1 count that suggested it was six
observations at p ≈ 0.11, and this is the properly-powered version of the same question.

Separation is clean in the data that survives: trades the rule never flags carry a mean recorded
`maxAdverseBps` of **450** against a 1600 stop, and earn **+452.8 bps**; the ones it flags average
1,740–1,867 and lose 1,330–1,634.

## The 30–90d band is DEAD — measured against its own null, 2026-09-01

The last standing candidate. It reached this point with a genuinely attractive table: at the
account's real $290 it matched the incumbent's return on **less than half the drawdown**, 15.1%
against 35.1%, on 5.2 slots instead of 13.5, with `t_NW` **2.04 against 1.25** — and it held that
advantage on every one of 31 end-dates, never once negative. Everything about it said "better".

**200 permutations of the definitive null, built on the band's OWN book:**

```
null: median 1.47   p90 2.11   p95 2.23   p99 2.47   max 2.54   (200 perms, 0 starved)
age_30_90d t_NW 2.040  ->  beaten by 26 of 200  ->  empirical p = 0.130  (+-0.024, 1 SE)
```

**It does not even reach its own null's p90.** A random signal traded through a 5.2-position book
reaches a MEDIAN `t_NW` of 1.47, because that book is a third as diversified as the incumbent's and
its account curve is correspondingly noisier. The band's 2.04 is not evidence of prediction, it is
the ordinary noise of a small book.

| | account `t_NW` | its own null p95 | empirical p |
|---|---|---|---|
| incumbent | 1.23 *(as of 08-28)* | **1.28** | **0.055** |
| age 30–90d | **2.04** | **2.23** | **0.130** |

**The candidate that scored nearly twice the incumbent's `t` is WEAKER evidence than the incumbent**,
and by a factor of two and a half. And it is a swept candidate — six age bands were tried — so its
honest correction is Šidák over six: **p ≈ 0.57**. There is nothing here.

**This is the finding, and it is bigger than the band.** `t_NW` has been compared across candidates
throughout this file as though it were a common scale. It is not: it is a ratio whose denominator
depends on how many positions the book holds, so a strategy that trades fewer names manufactures a
larger `t` out of nothing. Every account-level comparison between configurations with different
`avg_open` — the slots sweep, the age bands, the regime gates, every universe cut — has been reading
partly that artefact. **A candidate is judged against its own null or it is not judged.**

`--diagnose` saw it coming for the price of ten permutations: the band's null spanned 0.79–2.36 where
the incumbent's spanned 0.10–1.95, and the write-up on 2026-08-31 said the comparison was against a
null the incumbent does not share. The full run turned that warning into a number.

**What survives of the age work.** Nothing tradeable, and that is now the third independent closure:
the cohort spread died at −19.0% CAGR, the age-conditioned search was refused on power before it was
built, and the band itself now fails its own null. `edge_lives_in_new_listings` stands as a
DIAGNOSTIC — the funding signal earns its money in recently-listed names — and every attempt to turn
that fact into a position has failed. Do not re-open it.

## What the measured carry gap costs the incumbent — 2026-09-01

`carry_reconcile.py` measured the model booking **−43.0 bps** of carry against the exchange's
**−48.5**, a 5.5 bps per-trade optimism at `t = −2.60` on n = 213, and established that it sits in no
cost model — `calibrate_costs` measures stop slippage and fill rate, never carry. Charged as what it
is, a per-trade cost (`entry()` is charged once per trade, so the constant goes there), window
2023Q4+, $290:

| carry correction | CAGR | Sharpe | maxDD | `t_NW` |
|---|---|---|---|---|
| none — every published number | 25.90% | 0.678 | 35.06% | **1.1583** |
| measured −1 SE (3.4 bps) | 22.83% | 0.626 | 36.57% | 1.0697 |
| **measured (5.5 bps)** | **21.01%** | **0.595** | **37.51%** | **1.0159** |
| measured +1 SE (7.6 bps) | 19.23% | 0.564 | 38.46% | 0.9628 |

**5.5 bps a trade costs 4.9 points of CAGR and 12% of `t`.** Against the published null (median 0.46,
p90 1.12, p95 1.28) a `t_NW` of 1.016 sits below p90, so the incumbent's p moves from **0.055 to
roughly 0.12–0.15** — the same direction the end-date sweep pointed, and for an independent reason.

**Form of the correction, stated because it constrains reuse.** A carry error should scale with
holding time, not sit flat per trade. It is applied flat here because the 213 trades it was measured
on are the same 48h hold the configuration runs — legitimate for THIS configuration and wrong for a
hold sweep. Anything varying `hold` must re-measure it rather than carry this constant across.

**NOT SHIPPED.** Making it permanent changes every account-level number in this file, exactly as the
stop-slippage calibration did on 2026-08-27, and that is an operator's call rather than a side effect
of measuring it. Recorded as measured, with the recommendation that it be adopted the same way stop
slippage was: from the file, keyed to the configuration it was measured at, and said out loud.

## THE WHOLE EDGE IS TWO POINTS OF STOP RATE — 2026-09-01

The live ledger, 201 attributable closes of `funding_momentum_neutral` (the 14 phantom evictions
excluded, they are a bookkeeping event and net +$9.55):

| outcome | n | mean | sd |
|---|---|---|---|
| hold-expiry | 159 | **+415.9 bps** | 886 |
| stop | 42 | **−1,727.2 bps** | 223 |

Expectancy is `(1−s)·415.9 + s·(−1727.2)`, so it is a straight line in the stop rate and nothing
else. **It crosses zero at s = 19.41%.**

| stop rate | source | expectancy |
|---|---|---|
| 9.96% | pre-registered band, low | +202.4 bps |
| **17.35%** | **what the model predicts at the live config** | **+44.1 bps** |
| **19.41%** | **break-even** | **0.0** |
| 19.60% | pre-registered band, high | −4.2 bps |
| **19.71 – 20.90%** | **what the account is doing** | **−4.2 to −31.9 bps** |

**The entire modelled edge is the difference between a 17.4% and a 19.4% stop rate.** One percentage
point of stop rate is worth **21.4 bps a trade**; the whole thing the backtest promises is 44.

**And the sample cannot see two points.** At n = 201 the standard error on the stop rate is **2.87
percentage points**, so the edge (2.1 points) is smaller than one standard error of the only quantity
that determines it. Resolving 2 points to half a point needs `s(1−s)/0.005² ≈ 6,400 trades` — about
**26 months** at the account's current ~8 closes a day.

**This is `burn_in_n150_reaches_t120` arriving from a fourth direction and landing on the same place**,
with a sharper mechanism than "the variance is large": the variance that matters is not the per-trade
spread of 1,984 bps, it is binomial noise on a single rate. The burn-in's ONE failing check — stop
rate outside its pre-registered band — is therefore not a side observation about risk. **It is the
edge, and it is currently reading on the wrong side of break-even by half a standard error.**

**What this does NOT say.** Not that the edge is dead: 20.90% against a break-even of 19.41% is 0.52
SE, which is nothing. It says the account is sitting on the line, and that every question worth
asking about this strategy is now a question about the stop rate — what moves it, and whether
anything in the tradeable space moves it by two points.

### The break-even rate is as uncertain as the rate itself — bootstrap, 20,000 resamples

Quoting `s = 19.41%` as if the line were known is the same error as quoting `p = 0.055` as if it were
a verdict. The break-even rate is `H/(H−S)`, and `H` carries a standard error of **±70 bps** on 159
observations, so the LINE moves nearly as much as the reading does:

| | median | 90% CI |
|---|---|---|
| break-even stop rate | 19.37% | **[14.90%, 23.58%]** |
| live expectancy per trade | **−33.0 bps** | **[−166.5, +105.9]** |
| resamples with positive expectancy | **34.6%** | — |

**The observed stop rate (20.90% ± 2.87) and the break-even rate (19.4%, CI 14.9–23.6) overlap almost
completely.** The account cannot tell which side of the line it is on, and neither can anything built
from these 201 trades. Two thirds of resamples are negative, which is a lean and not a finding.

**So the honest live statement is:** expectancy −33 bps a trade, 90% CI spanning ±136, on a modelled
+44. Everything is inside everything. That is the same wall as every other instrument in this file,
and this time it is stated in the units the strategy actually earns in.

### The incumbent's null re-run on today's snapshot — p = 0.065

```
null: median 0.43   p90 1.07   p95 1.26   p99 2.10   max 2.25   (200 perms, 0 starved)
live t_NW 1.158  ->  beaten by 13 of 200  ->  empirical p = 0.065  (+-0.017, 1 SE)
```

**The null is stable; the reading is not.** p95 moved 1.28 → 1.26 on a day of fresh data, while the
incumbent's own `t_NW` moved 1.2254 → 1.158 and its p moved **0.055 → 0.065**. Exactly what the
end-date sweep predicted. Quote the date with the p.

---

# THE DIAGNOSIS, AND THE FIRST AXIS THAT ANSWERS IT — 2026-09-01

## Why 5,542 trials produced one borderline edge, in one line of algebra

Every hypothesis in the ledger has been an attempt to find a bigger **mean**. Write out what a
`t`-statistic actually is for a strategy that holds `h` hours at a time over `N` hours of calendar:

```
annualised t  =  (sqrt(N) / sigma) * (mu - c/h)
```

`mu` is drift per hour, `sigma` the position's volatility per root-hour, `c` the round-trip cost.

* `N` is calendar time. It cannot be bought — that is `burn_in_n150_reaches_t120`.
* `c/h` shrinks with longer holds and is already small at 48h — that is why the hold sweeps found no
  plateau and why 4h holds lose (`short_hold_to_dodge_funding_is_dead`).
* `mu` is what 5,542 trials searched, and the search is arithmetically exhausted: every hypothesis
  ranks the same ~700 perps over the same universe at the same times through the same stop.

**`sigma` is the only multiplicative lever in the expression, and not one trial in the ledger has ever
pulled it.** The incumbent's per-trade sd is **1,984 bps** against a mean of ~44. Halving sigma is
worth exactly as much as doubling the edge, and it is far easier: it does not require predicting
anything.

**The way to pull sigma is to hold two instruments on the SAME underlying.** The price process
cancels; what is left is whatever mechanical difference exists between the two contracts. Two such
structures exist inside Binance futures, need no spot leg, no second venue and no data this repo does
not already hold — and **neither had ever been tested.** Zero of 5,542 trials mention the quote
currency.

## The quote-currency axis — REAL, small, and the first thing here with strong evidence

38 USDC perps sit in `storage/funding_cache` beside their USDT twins. Short the USDC perp, long the
USDT perp of the same coin: the price exposure nets to a residual with a measured **leg correlation
of 0.9973** and a 48h residual sd of **35.6 bps** — against the incumbent's 1,984.

| check | result |
|---|---|
| spread mean, exact-timestamp matched | **+0.098 bps a print, `t` = 27.4, n = 112,914** |
| coins clearing \|t\| > 3 individually | **30 of 38** |
| quarter decomposition | **9 of 11 positive**, top quarter 25.2% (threshold 40) |
| bucket-collapse artefact | ruled out — re-measured with no bucketing, mean unchanged |
| oversampled-cache artefact | ruled out — **all 38 pairs run clean 3/day or 6/day settlement grids** |
| in-sample selection | **caught and removed** — see below |

**The first version of this said Sharpe 2.49 and it was selection.** Ranking the coins by realised
carry and then measuring the same period is the oldest trap there is. Removed two ways:

| basket | net bps/yr | ann Sharpe | neg quarters |
|---|---|---|---|
| top 12 chosen in-sample *(the wrong number)* | +420 | *2.49* | 0/9 |
| **all 37, no selection at all** | **+212** | 0.67 | 1/9 |
| top 12 chosen on year 1, traded on year 2 | +166 | 0.61 | **0/5** |
| top 20 chosen on year 1, traded on year 2 | +130 | 0.76 | **0/5** |

**And the daily Sharpe is the wrong statistic here.** The carry alone runs **+167 bps/yr at Sharpe
7.22**; the residual contributes +53 bps/yr at Sharpe 0.16 and swamps it — but the residual is
**mean-reverting, not a random walk**: daily-change autocorrelation **−0.477**, and its sd over 60
days is **31.1 bps where a random walk would give 131.4**. Treating bounded oscillation as
accumulating risk understates the structure badly. Measured over NON-OVERLAPPING holds, all 37 pairs,
no selection, cost charged once per hold:

| hold | windows | mean bps | worst | annualised | ann Sharpe |
|---|---|---|---|---|---|
| 7d | 113 | −9.7 | −48.5 | −5.07% | −4.32 |
| 30d | 26 | +4.3 | −40.7 | +0.52% | 0.49 |
| 60d | 13 | +22.6 | −36.6 | +1.37% | 1.34 |
| 90d | 8 | +42.3 | −24.3 | +1.71% | 1.46 |
| **180d** | **4** | **+98.6** | **+56.8** | **+2.00%** | **2.80** |

**The 14 bps two-leg cost is the whole story at short holds and irrelevant at long ones.** At 180-day
holds every window is profitable and the worst is +56.8 bps. At 5x per leg that is **+5.0% a year on
margin with a worst window of +1.4%**.

**What it is NOT.** It is not big: +2% a year on notional. On the real $290 account that is **$15 a
year**. It is a capital-scaled yield product, not a trade — meaningful at $100k, meaningless here.
The sample is 2.2 years and **four** non-overlapping 180-day windows. The tail risk has a name: a
USDC depeg, which at 5x leverage is a margin event, and the USDC book is thinner than the USDT one so
the 14 bps cost assumption is optimistic at size.

## The other same-underlying structure — quarterly futures, CLOSED

Short the quarterly future, long the perp: a cash-and-carry that needs **no spot leg**, which is what
`cash_and_carry_no_spot_leg` recorded as blocked. Measured on all 48 contracts in
`quarterly_kline_cache`, annualised basis minus the funding the long perp leg pays:

```
BTCUSDT  net -1.33% annualised   t -5.1   53% of days positive   n=2,266
ETHUSDT  net -2.26% annualised   t -7.2   47% of days positive   n=2,265
```

**Efficiently priced, and negative.** The quarterly basis tracks perp funding almost exactly, which is
what arbitrage is supposed to produce. It turned positive from 2024Q3 (eight consecutive positive BTC
contracts averaging +2.1%) but that is a regime, and a regime is not an edge in this file. **Closed.**

## What this changes about how to search

1. **Screen on `sigma`, not on `mu`.** The question "what has a big mean" has been asked 5,542 times.
   "What has a small denominator" has been asked zero times, and it is the same lever, only cheaper.
2. **Two legs double the cost floor.** That is why hedged structures die: hedging divides signal and
   noise together while cost goes UP. It only pays when the hold is long enough to amortise — 7-day
   holds of the quote spread lose 5% a year, 180-day holds make 2%.
3. **Same-underlying beats cross-sectional.** A pair on one coin has a mechanical difference to
   collect; a long/short basket over 700 names has only a prediction, and predictions here are worth
   `t` ≈ 1.
4. **A mean-reverting residual is not risk that compounds.** Any structure whose noise oscillates in
   a band must be measured over holds, not daily. Doing it wrong cost this structure a factor of four
   in apparent Sharpe.

Six trials logged (`quote_axis_2026_09_01`); the ledger stands at 5,548.

## The sigma lever applied to the other three structures — 2026-09-01

Having found one, the method was pointed at everything else it fits. All three are rejected, and the
pattern in the rejections is worth more than any of them.

**TIMING THE QUOTE SPREAD — REJECTED.** Walk-forward, strictly backward-looking: rank the 37 coins by
trailing 30-day realised carry, hold the top K for the next H days, charge the 14 bps each rebalance.

| rule | annualised | vs holding everything |
|---|---|---|
| all 37, 180d holds | **+2.00%** | — |
| top 15 by trailing carry, 180d | +1.90% | worse |
| top 10, 180d | +1.81% | worse |
| top 5, 180d | +1.56% | worse |
| top 10, 30d holds | +0.78% | far worse — cost dominates |

**Trailing carry does not predict forward carry.** Selecting on it concentrates the book, adds
residual risk and subtracts return. The best implementation of this structure is the dumbest one:
**hold everything, equal weight, roll rarely.**

**CROSS-VENUE FUNDING HARVEST, BINANCE vs BYBIT — REAL AND ALREADY DEAD.** The same structure with
16x the universe: 537 pairs, **1,065,664** matched settlement prints, pooled **+0.066 bps a print at
`t` = 25.9**, 294 coins individually clearing |t| > 3. On the aggregate it looks stronger than the
quote spread. The quarter table says otherwise:

```
2023Q4 +0.300   2024Q4 +0.352   2025Q2 +0.176   2026Q1 +0.034
2024Q1 +0.151   2025Q1 +0.222   2025Q3 +0.087   2026Q2 -0.071
2024Q2 +0.159                   2025Q4 +0.114   2026Q3 -0.059
2024Q3 +0.083
```

**It decays monotonically and the last two quarters are negative.** This is what a competed arbitrage
looks like from the inside: real for years, compressed as capital arrived, now inverted. It also
confirms `cross_venue_dead_capacity_and_regime` from a completely different angle — that memory
closed the PRICE convergence version, this closes the FUNDING version, and both say do not build the
Bybit leg.

**BINANCE vs OKX — UNTESTABLE.** 200 pairs but only **two quarters** of overlapping history
(2026Q2–Q3), against this project's `MIN_QUARTERS = 6`. +0.031 bps at `t` = 3.73 and positive in
exactly the two quarters Bybit is negative, which is interesting and is not evidence. Re-ask in 2027.

### Why the small one survives and the big one did not

The cross-venue spread requires a second exchange account, capital split across two venues that
cannot net margin, transfer latency and venue risk. Every basis desk in crypto runs it, and the
quarter table shows exactly what that competition did to it.

The quote spread requires **none of that** — same exchange, same account, same margin pool, two
symbols. It is worth about 2% a year on notional, which is far below the threshold at which anyone
builds infrastructure. **It survives because it is too small to be worth competing away**, and its
own quarter table shows no decay: 2025Q4 +0.142, 2026Q1 +0.123, 2026Q2 +0.102, 2026Q3 +0.091 —
drifting gently down, still positive, nothing like the Bybit collapse.

**That was the first explanation and it is only half right. CORRECTED the same day** — see the
section below, which found the economic reason and it is not obscurity.

## What the quote spread actually IS — it sells depeg insurance, 2026-09-01

Two questions were left open when the structure was measured: what it can hold, and what the tail
looks like. Both are answerable from disk, and the second one reframes the trade.

**CAPACITY IS NOT A CONSTRAINT, by three orders of magnitude.** Median 90-day quote volume of the 38
USDC perps:

| | USDC ADV | USDT ADV | ratio |
|---|---|---|---|
| BTC | $2.18bn | $7.73bn | 0.28 |
| ETH | $1.38bn | $5.28bn | 0.26 |
| SOL | $145m | $1.10bn | 0.13 |
| **all 38** | **$3.92bn** | $16.57bn | 0.24 |

At this project's own 2%-of-ADV rule and the USDC leg binding, that is **$78m of one-leg notional**,
supporting an account of **$15m–52m** depending on leverage. Not one of the 38 pairs is too thin for
the $5 exchange minimum. The binding constraint on this structure is the operator's $290, and nothing
else.

**AND IT IS STRUCTURALLY SHORT THE USDC PEG. That is where the carry comes from.** Short the USDC
perp and long the USDT perp; if USDC falls to 0.96 USDT, a coin worth 100 USDT costs 104.2 USDC, the
USDC perp reprices UP, and the short leg loses 4.2% of notional. The trade is a bet the peg holds.

`storage/spot_kline_cache/USDCUSDT_1d.csv` carries **2,603 daily bars back to 2019-01** and prices it:

| date | intraday low vs parity | CLOSE vs parity |
|---|---|---|
| **2023-03-11 (SVB)** | **−1,180 bps** | **−408 bps** |
| 2023-03-12 | −677 bps | −152 bps |
| 2019-01-12 | −272 bps | −103 bps |
| 2021-12-04 | −8,000 bps | **−11 bps** — a thin-book wick, not a depeg |
| 2024-01-03 | −2,400 bps | **−5 bps** — same |

Reading the wicks as depegs would be the error; the closes are the event. **The worst sustained
dislocation in seven years is −4.1%, and it costs this trade about 4.2% of notional — roughly 10% of
margin at 5x, which is two years of the structure's entire return in one weekend.**

**So the 2% a year is a risk premium, not an inefficiency.** Shorts on the USDC perp demand
compensation for carrying peg risk, and that compensation is exactly what this collects. That is a
legitimate business and it is not a free lunch, and it must be sized as insurance rather than as
arbitrage — which means leverage is the dangerous dial, not the profitable one.

**The measurement window contains no stress whatsoever.** Since 2024-01, when the USDC perps began,
the peg's daily close sd is **5.7 bps**. Every number measured for this structure — +2.00% a year,
Sharpe 2.80, four of four positive 180-day windows — comes from 2.2 years in which the thing it is
short of never moved. **The backtest has never seen the event it is exposed to.**
