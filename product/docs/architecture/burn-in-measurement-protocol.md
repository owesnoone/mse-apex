# Burn-in measurement protocol — pre-registered 2026-08-04

## Why this document exists

Between go-live (2026-07-23) and 2026-08-04 the execution layer was broken in ways that were
invisible: the legacy horizon reconciliation was adopting and closing EdgeLibrary positions
(see `legacy_horizon_steals_el_positions` memory), exits could fail silently with no telemetry, and
phantom ledger positions accumulated for up to 78 hours. The measurable consequence:

| | USD |
|---|---|
| Real account change since go-live (HWM 311.52 -> 282.91) | **-28.61** |
| Explained by trade-level records (`realized`) | -11.36 |
| **Never attributed to any trade** (absorbed into `capital0` on 2026-08-01) | **-22.88** |

So ~80% as much loss again as our own statistics showed was invisible to them. **Every per-trade
statistic gathered before 2026-08-04 is contaminated and must not be used to judge the edge.**

The accounting identity now holds (equity = capital0 + realized + unrealized, within the
unrealized-PnL tolerance), so the leak is closed. This document pre-registers what we will measure
from here, and what will count as success — **written before the data exists**, so the verdict
cannot be rationalised after the fact.

## Measurement window

- **Start:** 2026-08-04, first full cycle after the position-ownership fix deployed.
- **Minimum duration:** 14 days AND n >= 150 closed trades, whichever is later.
  *(SUPERSEDED 2026-08-20 by measurement -- n=150 reaches only t=1.20 at the observed spread.
  See "Known limitations" below for the measured rule. Left in place, not rewritten: this
  document's whole value is that it was written before the data existed.)*
- **Code freeze:** no changes to the trading path (entry sizing, exit logic, stop/threshold/cooldown
  parameters, order placement) during the window. Rationale: every deploy restarts both services and
  perturbs open positions; a window interrupted by parameter changes measures nothing. Telemetry-only
  and non-trading changes are permitted.
- **Breaking the freeze is allowed for exactly two reasons:** (a) circuit breaker trips (>=15%
  drawdown from HWM), (b) a new correctness defect of the same class as the ones above — money moving
  without a corresponding record. Anything else waits.

## Pre-registered success criteria

Judged on trades **entered after** the window start (not merely closed after it — a trade entered
under the old broken regime carries its contamination to its close).

| # | Metric | Pass | Ambiguous | Fail |
|---|---|---|---|---|
| 1 | Accounting integrity: unattributed loss per week | < $0.50 | $0.50-2 | > $2 |
| 2 | Win rate (hold-expiry share of closes) | >= 20% | 12-20% | < 12% |
<!-- CRITERION 2 IS PROVISIONAL -- see "Bench fidelity" below. Its 20% threshold was derived from the
     backtest's 27.7% hold-expiry share, and that number is now known to be inflated by a modelling
     artifact (stops sampled only every 8h). It MUST be re-derived from a corrected bench before this
     window's verdict is read, or a correctly-working system will be failed for missing a fantasy target. -->

| 3 | Net realized PnL over the window | > 0 | -$3 .. 0 | < -$3 |
| 4 | Mean net bps/trade | > 0 | -50 .. 0 | < -50 |
| 5 | Phantom positions formed | 0 | 1-2 | > 2 |
| 6 | Max `exitRepriceCount` on any position | <= 5 | 6-20 | > 20 |

Criteria 1, 5, 6 test **execution integrity** — whether today's fixes hold. Criteria 2, 3, 4 test
**the edge itself**, and are only meaningful if 1/5/6 pass. If execution integrity fails, the edge
verdict is void again and the window restarts.

## The specific hypothesis under test

The backtest (n=5636, 2y, real portfolio-constrained engine) reports **28.0% win rate** and
**+238.5 bps/trade**. Live to 2026-08-04 measured **7.3%** and negative. The hypothesis is that the
gap was caused by execution defects — principally the legacy horizon closing EdgeLibrary positions
before they could reach their 48h hold-expiry, which is precisely where this edge's wins come from
(hold-expiry averages +1041 bps in backtest; stops average -74 bps).

**This is a hypothesis, not a finding.** It is consistent with the evidence (the invisible $22.88,
the adopted `OwnerSymbol=KORUUSDT`, phantoms that could never close) but has never been tested. If
criterion 2 comes back near 28%, the hypothesis is supported. If it comes back near 7% with
execution integrity intact, the hypothesis is **refuted** and the edge does not survive real
execution at this account size — which is an equally valid, and far more useful, answer than another
ambiguous reading.

## What happens at the end of the window

- **All pass:** the edge is real under live execution. Proceed to the capital-scaling decision
  (operator's call), which itself is gated on capacity calibration — currently blocked on the
  absence of order-book depth history.
- **Execution criteria fail:** fix, restart the window. No edge verdict.
- **Edge criteria fail with execution intact:** the edge does not work at this size after real costs.
  Do not tune parameters to rescue it — that is curve-fitting to a failed live test. Either find a
  structurally different edge, or stop.

## Bench fidelity — the reference numbers are optimistic, and by how much is not yet known

Discovered 2026-08-04 while asking what would make reality converge on the bench. `SimulateEdgeLib`
evaluates the catastrophe stop **only at 8-hour funding-print boundaries** (`fm.TryGetValue(entryT +
k * H8)` in the resolve loop). It has no intra-interval price series, so a position that breaches its
stop at hour 1 and recovers by hour 8 is recorded as *surviving*. Measured against real fills:

| | |
|---|---|
| Real median time-to-stop | **1.69 h** |
| Real stops occurring **before** the bench's first check (8h) | **78.5%** |
| Real stops within the first hour | 38.6% |

The bench is therefore structurally blind to the majority of stop events that actually occur, which
inflates its hold-expiry share (27.7% vs 7.3% real) and everything derived from it — including the
Sharpe 10.79 / CAGR 1259% headline figures, and every stop-width and threshold decision ever taken
against them. This is a **modelling artifact, not a live defect**: no change to the trading system
can close it, because the shortfall is in the measuring instrument.

Ranked sources of bench-vs-reality divergence, largest first:

1. **8h stop sampling** (above). Fixable: `storage/kline_cache` holds OHLC down to 5m/15m, so
   intra-interval high/low can detect stop touches at 1h or finer — an 8-32x resolution gain.
2. **Zero stop slippage.** Bench realises exactly `-StopBps`; reality measured **-114.7 bps against a
   -75 bps stop** (n=245, ~40 bps gap). Already quantified, not yet built into the engine.
3. **Cost model.** Flat 11 bps regardless of close reason; reality now pays taker fees on
   stop-triggered exits (StopExitTakerFallbackPolicy) and maker elsewhere.
4. **100% entry fill.** Bench opens every routed decision; reality fills ~44% of attempts. Impact is
   limited because `funding_harvest_crypto` sits at its 20/20 concurrency cap either way.
5. **Sizing.** Bench sizes as a pure % of equity; reality is clamped by the $25 burn-in ceiling and
   floored by exchange MIN_NOTIONAL, which on a ~$280 account distorts the distribution materially.

Correcting (1) and (2) is expected to move the bench **down** toward reality rather than the reverse.
That is the point: an honest, lower reference is worth more than a flattering one, and every
parameter choice justified against the current numbers deserves re-checking afterwards.

## Known limitations of this protocol

- n=150 in 14 days gives wide confidence intervals; a marginal result will stay marginal. The
  bootstrap on backtest data suggests roughly +-45 bps standard error at that n.

  **MEASURED 2026-08-20, AND THE +-45 IS WRONG BY 2.2x.** At n=106 real trades the observed spread is
  **sd 1214 bps, SE 119**. The pre-registered stopping rule therefore does not stop anywhere useful:

  | n | SE | t on the observed +118.7 bps |
  |---|----|------|
  | 106 (today) | 119 | 1.00 |
  | **150 (the rule)** | **99** | **1.20** |
  | 419 | 59 | 2.00 |

  (The 419 is the circular figure -- see the stopping rule below. It is kept because the n=150 row is
  what matters here, and that row holds whichever mean is used.)

  So the rule as written retires the window at t=1.20 -- a number that neither confirms nor refuses
  the edge, reached on schedule, looking like a completed measurement. That is the worst of the three
  possible outcomes, because it is the one that gets mistaken for an answer.

  The +-45 has no script behind it anywhere in this repository; it is an assertion in a document. The
  obvious suspect -- that the bench understates dispersion, as it once understated book size by 12x --
  was checked and is **false**: on the same 105 trades the model's own spread is **sd 1288**, slightly
  WIDER than live. Model and account agree, and both say n=150 is not enough. Nothing is miscalibrated;
  the number was simply never computed.

  It is computed now, on every run, by `live_checkpoint.py` -- which prints sd, SE and the n implied
  for t=2.0 from both sides. A stopping rule belongs in a gate, not in prose.

- **THE WAIT IS ~20 MONTHS EVEN IN THE GOOD REGIME (measured 2026-08-21).** Days to t=2.0 on the
  account curve, from the MODEL's mean rather than the account's — so not circular — on the
  corrected engine:

  | period the mean is taken from | days to t=2.0 |
  |---|---|
  | full history (blends two eras) | 1,130 |
  | first half | 8,966 |
  | **second half — what the account is actually trading** | **602** |

  The account has been live 16 days, so the favourable regime still needs ~586 more. **The burn-in
  cannot conclude on this account**, and that is not a statement about patience: per-period variance
  is simply too large relative to the mean at this book size. Capital does not fix it either — the
  t-statistic is scale-invariant, so a bigger account proves nothing faster.

  The only lever is variance reduction through more concurrent names, and the corrected engine does
  show t_NW rising with slots (1.91 at 16, 2.16 at 24, 2.63 at 28). It buys drawdown to get it —
  23.5% → 29.2% → 31.4% — and none of those clears the bar either. So the honest position is that a
  decision to run this edge has to rest on the model, the mechanism and the live-vs-model agreement,
  and NOT on the account's own track record reaching significance. It will not.

- **The status is a script now, not a paragraph.** `product/research/burn_in_status.py` computes the
  account's own daily realized series — the statistic this protocol should always have been judged on,
  because overlapping holds inflate per-trade t-stats (1.65x, measured) while a position contributes
  once to the day it closes on. As of 2026-08-21:

  | | |
  |---|---|
  | closed trades | 119 |
  | window | 2026-08-06 .. 2026-08-21 (16 days) |
  | realized | **+$6.80 on $288.64 = +2.36%** |
  | daily mean / sd | +$0.425 / $3.55 |
  | **t on the daily series** | **0.48** |

  Neither confirmed nor refused, which is exactly what the arithmetic predicted and why the n>=150
  rule was never going to settle anything. The daily mean was +$0.943 on 2026-08-20 and +$0.425 a day
  later: at this spread the headline moves by half in a day, and any single reading of it is weather.

- **The honest stopping rule, and the first two answers were both circular.** Sizing the wait from
  the LIVE mean uses an unproven number to decide how long to wait before proving it. The live
  estimates -- ~419 trades / ~59 days per-trade, or ~44 days on the daily account series -- both rest
  on a 15-day mean whose own t is 1.17. A mean indistinguishable from zero cannot set a schedule.

  The non-circular estimate uses the model's long-run mean and spread over the full history, on the
  account curve, and it says something much worse (`time_to_proof.py`, 2026-08-20):

  | slots | CAGR | Sharpe | account t over FULL history | days to t=2.0 |
  |---|---|---|---|---|
  | **16 (live)** | 88.6% | 1.41 | **2.36** | **734** |
  | 20 | 148.0% | 1.88 | 3.15 | 413 |
  | 24 | 137.8% | 2.97 | 4.97 | 166 |
  | 28 | 126.7% | 2.64 | 4.43 | 209 |

  **The live configuration does not prove itself in any period anyone will wait through.** Two years
  of account data, and that is at the model's mean -- the live account's own 15 days ran 1.8x hotter
  than the model, which is why the naive read said 44 days. Waiting is not a strategy at 16 slots.

  This is the same fact `judge_candidates_against_the_incumbent` recorded from the other side: the
  incumbent scores t=3.15 against a 3.66 bar. It was never a near-miss on a technicality. The
  incumbent is a configuration whose evidence, over every day of history that exists, is thin.

  n_for_t2 is a scale, not a promise: it assumes the modelled mean survives, which is precisely the
  thing under test. It sizes a wait; it does not predict a verdict.
- The tokenized-stock sleeve runs at 2/10 concurrency and will contribute little; its own verdict
  needs a longer window than this one provides.
- `dated_futures_cash_and_carry` is hard-blocked from real execution (no spot leg exists) and is
  excluded from every criterion here.

## Window closed 2026-08-10 — operator decision, not statistical completion

Closed at **n=25** funding_momentum_neutral trades (17% of the n=150 target) and 6 of the 14
minimum days. Neither pre-registered stopping condition was met. This is an operator decision to
exit burn-in and resume normal operation, not a claim that the window finished what it set out to
measure — recorded here so nobody reads a completed table later and assumes otherwise.

**What actually happened in the window, for the record:**

Two freeze-relevant events occurred inside the window, both operator/correctness-driven, neither a
silent violation:
- 2026-08-07 18:18:52 — riskPerTradePct 3%→6%, circuitBreaker 15%→30% (operator instruction,
  confirmed deliberate 2026-08-10 — not one of the two pre-registered exceptions, but not hidden
  either). USD-denominated criteria only have a clean read after this point: n=8, net PnL -$4.97.
- 2026-08-10 — phantom-eviction reconciliation fix (correctness defect, IS one of the two allowed
  exceptions: money moved without a corresponding record). Audited all 8 phantom evictions against
  the exchange's own trade history: every one was a real close the reconciliation pass had booked
  at PnL=0 because it outran the exit-fill-confirmation write, 2 minutes to 4.8 hours late. Net
  $0.94 the ledger had as $0.00. See git commit `d32083e9`.

**Final read against the six criteria, honestly graded, small-n caveat first:** at n=25 the
standard error on mean bps/trade is roughly the n=150 bootstrap figure (+-45bps) scaled by
sqrt(150/25) ≈ +-110bps. The observed +27.85 bps/trade is well inside that noise band — this is
not a measurement of the edge, it is a measurement of six days.

| # | Metric | Observed (n=25 pooled since 08-04) | Verdict |
|---|---|---|---|
| 1 | Unattributed loss/week | ~$0.94 over 6 days ≈ $1.1/wk pre-fix; $0 structurally from 08-10 on | Ambiguous pre-fix, now addressed |
| 2 | Hold-expiry share | 18/25 = 72% | Pass, comfortably |
| 3 | Net realized PnL | -$0.46 (fmn only); +$1.13 all sources pooled | Ambiguous — essentially flat |
| 4 | Mean net bps/trade | +27.85 | Pass, but see noise band above |
| 5 | Phantom positions (real, unexplained) | **0** — all 8 evictions traced to real closes post-fix | Pass (criterion was measuring the wrong thing until 08-10) |
| 6 | Max exitRepriceCount | not exhaustively audited across all 100 trades in the window; no runaway reprice loop surfaced during investigation | Not fully checked — flagged, not cleared |

Nothing here contradicts the edge. Nothing here confirms it either. The honest summary is: no
execution-integrity red flag survived investigation, and the edge-level numbers are statistically
indistinguishable from zero at this sample size. `edge-registry.md`'s account-level backtest
figures (CAGR +17.0%, Sharpe 1.68) remain the only load-bearing evidence for the edge; this window
neither strengthens nor weakens that case, it just failed to gather enough data to speak.

**Going forward:** code freeze lifted. Normal deploy/iteration rules apply. `closed_trades.jsonl`
keeps accumulating and criteria 2-4 can still be recomputed at any n for a general health check —
they just no longer gate anything.
