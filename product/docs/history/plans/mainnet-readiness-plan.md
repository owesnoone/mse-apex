# APEX — Ideal Mainnet (no paper)

Status as of 2026-07-24. Paper is retired as a *goal*; it survives only as the deploy-publish vehicle
(the ValidationSuite deploy gate can't pass during a cold mainnet publish — see §5). The product is real money.

---

## 1. What "ideal mainnet" means

A single edge (`funding_harvest`) trading a real Binance USDT-M account, where the **ledger can never
silently diverge from the exchange** — across a crash, a deploy, or a restart — and every real close is
recorded to a tamper-evident log. No second entry path. No paper artifacts leaking into real sizing.

## 2. The three divergence classes and their fixes (all landed)

| # | Divergence | Cause | Fix | Commit |
|---|-----------|-------|-----|--------|
| A | Entry placed, response lost → orphan order | placement ack dropped | write-ahead journal + `QueryOrderByClientOrderId` recovery; `CancelUnmanageableEdgeLibraryEntryOrphans` cancels (never adopts) stray orders | earlier |
| B | Ledger says "closed" but position still open | close booked on exit *attempt*, not fill | exit-confirmation: `ExitPending` until `QueryOrder`=FILLED, then book at real fill + `AppendClosedTrade` | ebc211ef |
| C | Ledger empty but 5-6 real positions open | deploy wipes `runtime/live`; positions persist on exchange | **startup reconciliation** `AdoptRealPositionsIntoLedger` — adopt untracked real positions at REAL entry price, stop=150bps, hold=6 | 0c4fbf40 |

Safe to auto-adopt (C) only because EL is the **sole entry path** on mainnet — every real position is EL's own,
so there is no other owner to mis-attribute from. Stop is protective immediately (measured off the real entry
price). Hold restarts at adoption, so it only ever holds *longer*, never cuts short.

## 3. Guardrails (already live)

- **Position-attribution gate** `UNATTRIBUTABLE_POSITION` — halts NEW entries whenever the exchange holds a
  position the ledger can't attribute. Post-reconciliation this should stay clear; if it fires, reconciliation
  missed something → investigate before arming more.
- **Circuit breaker, mode-scoped** — `circuit_breaker_state_live_edgelib_mainnet.json` baselines to the real
  account, not the paper $10k HWM. Load-bearing under correlated closes (see `funding_harvest_correlation_confirmed`).
- **Size cap** — `MainnetBurnInMaxNotionalUsd = 25` per position; min-notional floor + step rounding from live
  exchange filters (`GetLotSizeFilter`/`CeilToStep`).
- **Tamper-evident trade log** — hash-chained `AppendClosedTrade` (SHA256, genesis sentinel, `DecCanon`
  round-trip stability), verifiable by `VerifyClosedTradeChain`.
- **Arm gate** — real trading requires `MAINNET_BURN_IN_ARMED.json` carrying `I_ACCEPT_REAL_MONEY_RISK`.
  Survives deploy + prune. **Operator-only** to create.

## 4. What is proven vs what we are still measuring

- PROVEN: edge is real (funding_harvest positive all 4 quarters, 2yr); real fills spread across symbols
  (ACE, RIF, KOMA…) unlike the paper single-symbol artifact — the edge is capturable on real books.
- MEASURING (Phase F, real money is the clean instrument): real fill rate, real stop rate vs backtest,
  real net PnL after fees/funding across a full correlated cohort.

## 5. Operating procedure (canonical)

- **Deploy (build → live binary):** `schtasks /run /tn "APEX-Deploy"` — runs `stop_publish_start.ps1`,
  publishes in `mainnet_paper` (gate passes), preserves `el_fill_events.jsonl` + `MAINNET_BURN_IN_ARMED.json`.
  Confirm by binary mtime, then 40s settle + `Verify-APEXRuntime.ps1` (expect `fail_count=0`, 2 benign WARN).
- **Go-live / mode flip:** `ops/set_mode.ps1 mainnet` (UAC-free; ActiveModeResolver caches mode → restart applies it).
- **Never:** `run_as_admin.vbs`, `deploy_to_publish.ps1` — see `canonical_deploy`.

## 6. Operator-only actions (I will not perform these)

1. Creating/renewing the arm file (real-money trade initiation).
2. Flipping routing to `mainnet` to *begin* trading.
3. Manually flattening real positions.

The code now lets the system *manage* whatever real positions exist; deciding to *start*, *stop*, or
*liquidate* real money stays with the operator.

## 7. Remaining known limits

- **Universe depth** — auxiliary data (OI 2.5mo, spot 8mo) still bounds any *new* edge; re-test as data deepens
  (`edge_sweep_2026_07_20`). Does not affect funding_harvest.
- **`capital0=10000`** in `edge_library_execution_state.json` is a stale cosmetic default; real sizing uses real
  equity. Harmless but confusing — clean up opportunistically.
