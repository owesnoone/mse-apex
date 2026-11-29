# Status code glossary

The live execution state machine communicates almost entirely through terse `ALL_CAPS_STATUS_STRINGS` -- hundreds of them, no central definition. This file only lists codes actually traced to their source and meaning during real debugging sessions. Add to it as you go; do not guess-fill entries from the name alone, verify against the code first.

## Exit / close reasons

Set at the `PlacePrimaryExitOrder(...)` call sites in `FastLoopOrchestrator.cs` (grep that literal string to find all of them):

| Code | Meaning |
|---|---|
| `HOLD_TIME_ELAPSED` | Position held past its horizon-scaled minimum hold time; normal timeout exit. |
| `INVALIDATION_EXIT` | "Invalidation-First Law" -- entry signal quality was borderline (`EntryRegimeFamilyFit`/`EntryVolatilityFit` near 0.55/0.50) and price hasn't moved favorably; exits early rather than waiting the full horizon. Deliberate, analytics-justified, not a bug. |
| `TRAILING_STOP_EXIT` | Trailing stop armed and triggered. |
| `DYNAMIC_EXIT_SIGNAL` | Take-profit-only early exit while position is at profit (`unrealizedPct >= tp3Pct`). |
| `TP1_SPLIT_EXIT` / `TP2_SPLIT_EXIT` | Partial take-profit ladder exits. |
| `PRIMARY_MIDPOINT_CUT` | "Primary Midpoint Cut Law" -- flat/losing position cut around the 3-minute mark; same rationale family as `INVALIDATION_EXIT` (cited: holding losers generates time-decay losses, not mean reversion). |
| `EMERGENCY_TAKER_EXIT` | Forced taker-side exit, bypassing maker-only preference (used when something requires an immediate fill). |
| `EXCHANGE_POSITION_CLOSED` | **Generic fallback**, not a real reason -- means no more specific reason was captured/preserved by the time this field was read. If you see only this, the actual cause is one of the codes above and got stomped; check the fix pattern noted in `execution-and-config-map.md`. |
| `ACCOUNT_POSITION_REPAIR_EXIT` | Set at the reduce-only "account repair" exit placement in `ApplyAccountWideExchangePositionReconciliation` (`FastLoopOrchestrator.AccountReconciliation.cs`, `CanSubmitAccountReduceOnlyRepair` call sites), not at a `PlacePrimaryExitOrder(...)` call site. Fires when the account-wide exchange reconciliation finds an Apex-owned open position with no tracked exit order and no open orders at all -- normally a genuine orphan/rehydration scenario (e.g. after a restart) needing an immediate protective close. Added 2026-07-12 alongside a fix for the bug where this same code path was firing on *every* freshly-filled position (zero open orders is also the normal state during the intended hold window before any real exit condition triggers) -- see `IsFreshEntryStillWithinProtectiveHoldWindow` guard added next to it, which now defers this path while the position is provably still within its hold window and only allows it through for genuine stale/orphan cases or once the hold time has actually elapsed. |

## Family / cooldown states

| Code | Meaning |
|---|---|
| `PROOF_FAIL_ENTRY` / `PROOF_FAIL_EXIT` | Post-hoc classification of a completed trade for statistical/cooldown bookkeeping -- `PROOF_FAIL_EXIT` just means the trade's realized PnL was negative (`ProofEngineService.cs:685`). Not a live control-flow failure signal; the order did execute. |
| `REDUCE_SIZE_AND_ROTATE_FROM_FAILED_FAMILY` | Risk-management action after a family (symbol+side+horizon combo) accumulates failed proofs; reduces future sizing and rotates capital to a different candidate. |
| `PROOF_FAIL_ENTRY_FAMILY_COOLDOWN` | The symbol/side/horizon family is in cooldown after a failed entry proof. |

## Sizing / config

| Code | Meaning |
|---|---|
| `SlotAllocationPct` (config key) | The real per-slot position size as a fraction of balance, in `discovery_policy.json` → `StrategyParameters`. Combined with `MaxParallelSlots` gives max notional exposure. Not the same as the benchmark report's old "1%/10%/20%" labels, which were decorative until 2026-07-11. |
| `KellyDoubleScale` (config key) | Multiplier applied on top of the computed Kelly fraction in the benchmark's sizing formula. Defaults to 1.0 (as of 2026-07-11 fix) -- previously defaulted to 2.0 unconditionally, silently doubling every `KellyScale` value tested. |

## Runtime health

| Code | Meaning |
|---|---|
| `LOCKED_NO_PROOF` (`mainnet_state`) | Mainnet trading is blocked pending explicit owner-driven proof/arming. Expected/correct state unless mainnet has been deliberately unlocked. |
| `PERMANENT_AUTONOMY_RUNNING` / `PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER` | Whether the autonomous decision loop is actively cycling or paused pending an owner action. |
| `EXECUTABLE_PAPER_MAKER_READY` | Paper/testnet decision card is ready to submit a maker order. |
| `INSUFFICIENT_SAMPLE` (`operator converge`) | Convergence report sample-size gate: needs ≥50 closed paper trades, or ≥24h elapsed with ≥10 closed trades, before a bench-vs-paper verdict is meaningful. |

## Auto-rearm gate (traced 2026-07-12, `FastLoopOrchestrator.AutoRearm.cs`)

`IsLawfulAutoTestnetRearmAllowed` checks these in order; the first one that fails sets both `blocker` and `slotStatus`:

| Code | Meaning |
|---|---|
| `NO_LEGAL_CANDIDATE` | Canonical trade gate isn't executable for auto-rearm (fails `IsCanonicalTradeGateExecutableForAutoRearm`). |
| `PROOF_SLOT_POLICY_LOCKED` | Generic "not allowed yet" blocker reused across several distinct sub-reasons (route not USDT_MAKER, account not flat/unresolved-proof-free, mainnet not locked-no-proof, incidents not zero) -- check `slotStatus` (`AUTO_REARM_BLOCKED_ROUTE`/`_EXPOSURE`/`_MAINNET`/`_INCIDENTS`) for the actual cause, `blocker` alone is not specific enough. |
| `VALIDATION_NOT_FRESH` | `validation_freshness_contract.json` doesn't report both `IsFresh` and `AllPassed` true. |
| `NO_CAPACITY` | `ParallelProofCapacityRemaining` is zero (all `ImmediateParallelMakerSlots` in use). |
| `AUTO_TESTNET_REARM_ALLOWED` / `AUTO_TESTNET_REARM_READY` | Success states -- all gates passed. |

## Maker-fill admission (traced 2026-07-12, `OneKernelArchitectureTests.cs` / `FastLoopOrchestrator.CostAndDryGateModel.cs`)

| Code | Meaning |
|---|---|
| `MAKER_FILL_ADMISSION_TOO_LOW` | Maker-fill probability model rejects the candidate as unlikely to fill at maker price. |
| `REFRESH_BOOK_DEPTH_OR_ROTATE` | Next-action paired with the above -- refresh the order-book depth read, or rotate to a different candidate/slot. |
