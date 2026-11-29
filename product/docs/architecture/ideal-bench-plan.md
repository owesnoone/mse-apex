# Ideal bench — plan, 2026-08-11

> **One Bench File Law**: `product/research/edge_engine.py` is the only file research code for
> edge-hunting lives in. Extend it; don't start a new script. See `repository guidelines` § "The One Bench File
> Law" and this file's own §"Status" for why — three overlapping scripts got written in one evening
> before this rule existed.

## Why this exists

Tonight's full search (`hunt.py --offsets`, 412 hypotheses) took **50 minutes**, almost entirely
spent recomputing the same trade outcome hundreds of times. `bench._trade(sym, t, side=1, HOLD,
STOP, True)` only depends on `(sym, t)` — `side` is hard-coded to `1` in every screener that exists —
but the code is organized around FEATURES, so every one of 412 hypotheses reran the same kline
stop-scan on the same `(sym, t)` grid from scratch. That is not a maths problem, it is an
architecture problem, the same class hunt.py itself fixed once already (data loading: 272s → cached).

## The five properties of an ideal bench (from the "проще и коротко" conversation)

1. **Knows every data source already** — funding, OI, positioning, liquidations, price, Deribit,
   macro — no per-script manual wiring.
2. **Computes the trade outcome once, not once per hypothesis.**
3. **Searches combinations, not just single signals** — pairs, N-way composites, not one hand-written
   script per idea.
4. **Cannot fool itself** — deflated significance bar, duplicate-exposure correlation vs the live
   edge, quarter concentration, all automatic, all logged.
5. **Judges on the account, not the trade** — a candidate that clears every cheap check still owes an
   account-level `portfolio_sim` run before it means anything.
6. **Writes its own trials ledger entry** — no hand-crafted JSON per finding.
7. **Runs itself periodically** — a standing search, not a one-off script invocation, so "is there
   anything new" is a question answered on a schedule, not only when someone remembers to ask.

## Status — SUPERSEDED, consolidated into `edge_engine.py`

`hunt.py`, `interaction_hunt.py` and `fast_hunt.py` were three successive, increasingly fast
attempts at the same thing tonight. Rather than leave three overlapping scripts, the working parts
were consolidated into one module, `product/research/edge_engine.py`, which is now the ideal-bench
entry point. Verified end-to-end against known values (see smoke test below), not assumed.

| # | Property | Status |
|---|---|---|
| 1 | All sources wired | `EdgeEngine.sources()` — funding/premium/OI/positioning/taker/liquidation/price. Deribit/macro collectors running since earlier tonight but too little history to wire in yet. |
| 2 | Compute once | **DONE, verified.** `return_matrix(offset)`: 1.4-1.5s per offset (was ~700s/offset inside hunt.py's per-hypothesis loop). Source-level cache (`_raw`) added on top — `fast_hunt.py` only cached the trade side, not the feature side; this engine caches both. |
| 3 | Combinations | Architecturally free: `screen(name, score_fn, offset)` takes ANY function of `(sym, t)` — a single feature, a hand-built composite, a pairwise AND-filter — same code path, no special-casing per combination type. |
| 4 | Can't fool itself | `screen()` always returns coverage, deflated-bar comparison, duplicate-exposure correlation, and quarter concentration together — a result cannot be reported without all four. |
| 5 | Account-level judged | **DONE, verified, and the 2026-08-07 signal/strength mismatch bug cannot recur** — `account_check()` builds `signal_override` and `strength_override` from the same quintile ranks in one closure, structurally paired, not two functions a caller could pass inconsistently. Fixed a real bug found tonight in the ad-hoc version (`price_zscore_3` crashed on unpacking; root cause was the two-function pattern, not this specific feature). |
| 6 | Self-logging | `log_all(source_tag)` — one call, every screen this session becomes a trial. |
| 7 | Runs itself | **DONE, 2026-08-12.** `EdgeEngine.scan()` — sweeps every wired source × transform × window × offset, screens every equal-weight composite (sizes 2-4), account-checks every cheap-screen survivor against the baseline, logs to trials_ledger, writes `storage/research/last_scan.json`. `python edge_engine.py --scan` is the CLI entry point. Scheduled: `APEX-EdgeScan` (Windows Task Scheduler, daily 05:15, same hidden-launch pattern as `APEX-MacroCollector`/`APEX-DeribitCollector` via `ops/run_edge_scan.ps1` + `run_hidden.vbs`). Read-only research, never touches `runtime/live`. |

### Smoke test (2026-08-11, this session)
`price_pct_change_21 @+4h` re-screened via `edge_engine.py`: t=7.4429 (hunt.py reported 7.44),
spread +44.19bps (hunt.py: +44.2) — bit-for-bit consistent with the slower engine it replaces.
Account-level: CAGR +5.7%, Sharpe 0.67, corr vs baseline -0.014 — matches the earlier hand-rolled
verification exactly. Full load + matrix + screen + account-check for one candidate: **31.3s**
end-to-end, no manual script needed per candidate going forward.

### All 4 of tonight's hunt.py survivors, account-level (baseline: CAGR +15.8%, Sharpe 1.67)
| Candidate | Screen t | Account CAGR | Account Sharpe | Corr vs live |
|---|---|---|---|---|
| price_pct_change_21 @+4h | 7.44 | +5.7% | 0.67 | -0.014 |
| price_zscore_3 | 6.36 | +8.9% | 0.93 | +0.008 |
| price_pct_change_3 | 5.92 | +15.7% | 0.79 | +0.013 |
| price_change_1 | 4.23 | +1.6% | 0.42 | -0.019 |

None approaches the live edge's account-level Sharpe despite decent per-trade t-stats — the same
lesson as the 248bps/basket momentum candidate that was -0.8% CAGR on the account. **Real, but not
a second edge.** Not a false-positive of the cheap screen (the underlying spread and t-stat are
genuine, low correlation confirms they're not just the live edge in a different hat) — just too
weak once diversification/slot competition/costs apply at the account level. None recommended.

## Property 7 — why still deferred
A standing scheduled search is a new always-on process touching the research pipeline. Same
reasoning as the `AutonomyCoordinator` surgery earlier this session: this deserves a dedicated pass
with a clear head, not an addition at the tail of an already very long one. `EdgeEngine` is built so
that wiring it later is small (one script: instantiate, loop over the feature space, call
`screen()`/`account_check()`/`log_all()`, exit) — the hard part (correctness + speed) is done.

## Provenance
`product/research/edge_engine.py` (current). `hunt.py`/`interaction_hunt.py`/`fast_hunt.py` kept as
historical/reference, superseded for new work. Trials: `storage/research/trials_ledger.jsonl`.
