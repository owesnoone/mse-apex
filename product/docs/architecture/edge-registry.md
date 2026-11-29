# Edge registry — rebuilt 2026-08-05 on the corrected bench

> Every prior version of this file carried figures from `Operator/Program.cs :: SimulateEdgeLib`,
> which evaluates the catastrophe stop **only at 8-hour funding prints**. Real median time-to-stop is
> **1.69 h**, so that engine was blind to **78.5%** of stop events and systematically manufactured
> winners. Its headline numbers (Sharpe 10.74, CAGR 1259%, +238.5 bps/trade) were artifacts and have
> been deleted rather than carried forward.
>
> All figures below come from `product/research/` (`bench.py`, `bench2.py`, `portfolio_sim.py`,
> `basis_trade.py`, `cross_venue.py`, `pairs.py`): stop checked on **1h** bar high/low, costs
> calibrated from **our own 2,221 real fill events**, portfolio-level, with IS/OOS, quarter
> stability, bootstrap, capacity decomposition and a trials counter.

## The bar

**18 trials logged → significance bar is |t| > 2.98**, not 1.96. A candidate must clear all six:

| # | Test | Why it exists |
|---|---|---|
| 1 | `\|t\|` above the multiple-testing bar | 20 hypotheses at p<0.05 yields one "discovery" by chance |
| 2 | OOS same sign and size as IS | Single-split survival by luck is common |
| 3 | Walk-forward majority positive | One block carrying five flat ones is a regime |
| 4 | Edge present in **tradeable** capacity tiers | An edge you cannot execute is not an edge |
| 5 | Parameter plateau, not a spike | A single good cell is a fit |
| 6 | **Account-level** result, not per-trade | Live structure ≠ independent baskets — see below |

Criterion 6 was added the day the momentum edge nearly shipped on a per-basket figure of +248.1 bps
whose account-level equivalent was **−0.8% CAGR**.

## Cost model (measured, not assumed)

| Component | bps | Source |
|---|---|---|
| Maker fee | 2.0 | Binance USDT-M VIP0 |
| Taker fee | 5.0 | Binance USDT-M VIP0 |
| Stop slippage | 35.0 | Real stops realise −114.7 bps against a −75 bps stop (n=245) |
| Entry adverse selection | 3.0 | Post-only fills arrive when the book comes to us |
| Spot leg (if used) | 10.0/side | Binance spot fees are 5× futures — a basis round trip is ~24 bps, not 16 |

---

## LIVE

### `funding_momentum_neutral` ✅ trading since 2026-08-05

Take the side that **pays** funding rather than collects it. Extreme funding predicts *continuation*,
so the collect side loses by fading a real trend.

| Account-level metric | Value |
|---|---|
| CAGR | **+17.0%** |
| Sharpe | **1.68** |
| Max drawdown | 7.1% |
| Losing months | 8 of 26 |
| Worst month | −3.8% |
| Post-spike check (2025Q4+) | +18.2%, Sharpe 1.58, 3/11 losing months |

Parameters: threshold 2 bps · hold 48 h · stop 1600 bps · 12 slots · net exposure ≤20% · DEEP tier.

**Hold is 48h, not 96h.** Per-*basket* return rises with hold length (96h beat 72h beat 48h) but
per-*unit-time* return peaks far earlier, because with slots capped a long hold means sitting in
stale positions instead of taking fresh signals. Cutting 96h→48h moved the account from −0.8% CAGR
to +17.0%, Sharpe −0.06 → 1.68. 48h is an interior optimum (40h +8.3% | 48h +17.0% | 56h +10.2% |
64h +2.4%).

**Threshold is 2, not 4.** Higher thresholds look far better on full history and collapse out of
sample: thr2 +17.0%/+18.2% (full/post) · thr2.5 +34.7%/+12.5% · thr3 +44.1%/+14.6% · thr4
+47.5%/+22.1%. Everything above 2 draws most of its return from the 2025Q3 regime quarter. thr=2 is
the only level where both windows agree, and it carries the best Sharpe and fewest losing months.

**Neutrality is load-bearing, not decorative**: directional at identical parameters is +153.3 bps
post-spike versus +248.1 neutral. Enforced on **notional**, not position count — counting-based
trimming collapsed 12 live candidates into 2 on the first live cycle, destroying the within-side
diversification the backtest measured.

**Near-miss worth remembering**: this edge was first rejected because 2025Q3 contributes 79% of the
*sum of quarterly means*. That framing was wrong — quarterly means are dominated by the outlier's
magnitude, not by whether an edge exists underneath. Re-testing the per-rebalance distribution with
2025Q3 excluded entirely gives +119.5 bps (t=+3.08); 2026 alone gives +135.1 (t=+2.63).

---

## CANDIDATES (proven on the bench, not deployed)

### Cross-venue perp spread — Binance ↔ Bybit

Both legs futures, so both leveraged and no spot capital is tied up.

| Cost assumption | mean | t | Losing quarters |
|---|---|---|---|
| Maker both legs (8 bps) | +24.6 | 16.68 | 0/10 |
| **Taker one leg (14 bps, realistic)** | **+18.6** | **12.62** | 1/10 |
| Taker both (20 bps) | +12.6 | 8.55 | 6/10 |

By tier at 14 bps: MID **+21.9** (81.4% win, 0/10 losing) · DEEP +12.8 (50.1% win, 6/10) · THIN +19.3.

Sanity-checked before being believed: spread median −9…+9 bps, sd 4–22 — a plausible cross-venue
spread. **Blocked on**: Bybit account, second-exchange integration, cross-venue legging risk.
Not worth building at current account size; revisit when capital justifies it.

### Perp–spot basis convergence

+42.8 bps, t=+7.19 (short-perp-only, realistic 24 bps costs), 1/10 losing quarters, tail −25 bps.

**Structurally unusable on a small account**: the spot leg is unleveraged and consumes 100% of the
capital behind it, so futures leverage buys almost nothing (the same finding recorded for
`dated_futures_cash_and_carry`: capital multiplier only ~1.05–1.5×).

---

## DEAD

| Edge | Result | Killed by |
|---|---|---|
| `funding_harvest` directional (was LIVE) | **−60.0** (t=−3.77) | 7/9 losing quarters. Original proof came from the 8h-sampled engine |
| `funding_harvest` market-neutral | **−99.0** (t=−4.60) | Neutrality made it *worse* — both legs lost independently |
| Funding carry, any hold 8h–96h | −19.9 … −114.9 | Linear −12 bps drift per 8h from entry; no profitable window |
| Funding carry, minimal exposure (±1h round the print) | −17.8 (t=−7.5, n=29,071) | Collects 3.6 bps, pays 11 bps round trip — negative before price moves |
| Momentum **directional** | +46.0 (t=+2.89) | Below the 2.98 multiple-testing bar |
| Momentum, all symbols | +85.0 | Entire effect in the untradeable tier (UNKNOWN +224.7 vs DEEP t=1.12) |
| **Pairs / cross-sectional on Binance perps** | +34.3 … −39.1, all t<0.8 | IS/OOS sign flips at every threshold; tail −4,776 to −7,523 bps |
| Liquidity floor on `funding_harvest` | every level negative | Justified on ADV data covering only 205/298 symbols; reversed after backfill |
| Cross-exchange **funding** agreement (Binance-Bybit) | t=1.19 | Not significant, IS/OOS unstable |
| OKX funding-sign-agreement filter on `funding_momentum_neutral` | CAGR +16.0%→+13.6%, Sharpe 1.69→1.48 | Sign agreement itself is real (88.3%, r=0.752, n=5328 at the live 2bps threshold — much stronger than the dead Binance-Bybit number above), but only 9.3% of live signal-firings have OKX coverage at all, and filtering on it makes the account curve worse, not better (curve correlation r=0.926 vs unfiltered — barely a different bet). Real agreement, useless filter. 2026-08-10, `okx_filter_account_test.py`, trials_ledger. |
| `spot_futures_basis_extreme` | OOS −12.0 | Walk-forward failure |
| `open_interest_surge_squeeze` | −39.8 (n=27) | No sample |
| Liquidation cascade / retail ratio fade | −9.3…−23.3 / −6.0 | Below the inversion threshold (loss < 2× cost) |
| `dated_futures_cash_and_carry` | never honestly tested | No spot leg exists; prior proof from the superseded engine |

### On pairs specifically

Pairs were selected on a **training window only** and traded strictly on later data — without that,
280 symbols give ~39,000 candidate pairs and some look cointegrated by pure chance. Result: not
significant at any threshold, IS/OOS sign flips, and catastrophic tails (worst 5% loses 48–75%).
Mechanism: when two alts diverge there is usually a *reason* (listing, unlock, news) and convergence
never comes. Noted but not pursued: the top-ranked pair was PAXGUSDT/XAUUSDT — both track gold, which
is economically sensible, but one pair is not a strategy and chasing it after seeing the ranking
would be data snooping.

---

## Three checks that have each independently killed a candidate

1. **Capacity tier** — killed momentum's first incarnation (edge lived only where it could not trade)
2. **Account-level structure** — killed momentum's 96h configuration (+248 bps/basket → −0.8% CAGR)
3. **Field completeness before decomposing** — killed the liquidity floor (deployed and reverted in 4 minutes)

## Four data bugs found the same day, each producing plausible numbers with no error

| Bug | Effect |
|---|---|
| Spot `low` column read as `close` | Systematic +76…+154 bps bias in every basis figure |
| 4h tolerance when comparing two venues' prices | Measured price drift, not spread |
| Open-time alignment instead of close-time | 4h spot bar and 1h perp bar close 3h apart |
| Neutrality trimmed by count, not notional | 12 live candidates collapsed to 2 |

The tell in every case was a result that was *too good*: 100% win rate with a positive worst-5% tail.
A backtest that never loses is a bug, not an edge.

## Where the PARAMETER results live

This file registers **edges**. The measured surface of each edge's parameters — universe, threshold,
hold, stop, slots, neutrality, risk, with every value already tested and its numbers — lives in
[measured-surface.md](measured-surface.md). **Check it before running any sweep.** A re-run costs a
trial and raises the bar for everything else, in exchange for a number already on that page.

## Provenance

Engines: `product/research/{bench,bench2,portfolio_sim,basis_trade,cross_venue,pairs}.py`.
Raw output: `storage/research/edge_evaluation.json`. Trials ledger:
`storage/research/trials_ledger.jsonl`.
