# Execution & Config Map

Written after a session spent debugging config drift and early paper-trade exits. Captures what actually costs time to (re)discover, not a full API reference.

## Config files and read order

Three files hold overlapping strategy config. Only one is authoritative for live/paper trading:

| File | Role | Read by |
|---|---|---|
| `runtime/control/discovery_policy.json` | **Live authoritative config.** What paper/testnet/mainnet actually trade on right now. | `FastLoopOrchestrator`, `BenchmarkEngine` (baseline), live services |
| `product/configuration/defaults/discovery_policy.json` | Fallback if control file missing. Also the git-tracked "committed" copy. | Same code, only if `runtime/control/...` doesn't exist |
| `storage/configuration/benchmark_config.json` | Benchmark-only settings (`SimulationSettings`, `TournamentGrid` range definitions). Holds no calibrated point-values -- those live solely in `discovery_policy.json`. | `BenchmarkEngine` only |

**Duplicate-key trap**: `discovery_policy.json` has a top-level `ObiThreshold`/`CvdThreshold` pair (unused legacy field, removed 2026-07-11) *and* the real one nested under `StrategyParameters`. Any naive text-scan or regex-based editor of this file will find the wrong one first. Proper JSON deserializers (`Dictionary<string,object>` + explicit `["StrategyParameters"]` navigation) are unaffected -- only tools that grep/regex the raw text need to scope past the `StrategyParameters` boundary.

**Real sizing lever**: `StrategyParameters.SlotAllocationPct` × `MaxParallelSlots` (both in `discovery_policy.json`) is the actual position-sizing control. It is not "1%/10%/20%" -- the benchmark report used to hardcode that label regardless of the real configured value (fixed 2026-07-11).

**No online self-tuning**: `OnlineCalibrationService`, which used to nudge `ObiThreshold`/`CvdThreshold` live based on the last ~50 ledger lines, was removed entirely (2026-07-11) -- it was operating on a duplicate-inflated, non-strict-inequality-biased win-rate sample and silently drifting the config away from anything that had been benchmark-validated. If you want online adaptation again, it needs a real minimum-sample gate and dedup-safe counting first.

**Fixed dangerous dormant write-back (2026-07-11)**: `BenchmarkEngine`'s `SyncPolicyToProduction` path used to also write calibrated scalar values into `benchmark_config.json` via a naive "find key, replace up to next comma/brace" string editor (`ReplaceJsonValue`). Since `TournamentGrid.ObiThreshold` etc. are objects (`{Min,Max,Step}`, not scalars), the next comma it would hit is *inside* that nested object -- writing a corrupt, invalid `TournamentGrid` block. The flag defaults to `false` and was never set anywhere, so this never fired in practice, but it was a landmine. Removed; `runtime/control/discovery_policy.json` is now the sole write target for calibrated parameters.

## Benchmark date windowing

`bench month/week/year` defaults to "last N days from now" -- the window silently shifts between runs more than a couple minutes apart, making two sequential runs of the *same config* produce different numbers. Added 2026-07-11: `-from=YYYY-MM-DD -to=YYYY-MM-DD` flags for a frozen, reproducible range. Implemented via `BinanceMainnetReadOnlyClient.GetKlinesInRange()`, which reads straight from the `kline_cache/*.csv` files -- it does not touch the live `GetKlines()` path that paper/testnet/mainnet trading uses.

## FastLoopOrchestrator -- the live execution core

`product/source/domains/ExchangeClient/FastLoopOrchestrator*.cs`, ~75,000 lines total across partial-class files:

| File | ~Lines | Concern |
|---|---|---|
| `FastLoopOrchestrator.cs` | 35,000 | Core decision loop, entry/exit order placement, session lifecycle |
| `FastLoopOrchestrator.SchedulerRuntime.cs` | 8,200 | Timing/cadence |
| `FastLoopOrchestrator.FeasibilityRiskRuntime.cs` | 7,400 | Risk gates |
| `FastLoopOrchestrator.OosFinalizerRuntime.cs` | 6,600 | Out-of-sample finalization |
| `FastLoopOrchestrator.CoreRuntime.cs` | 5,900 | Core loop plumbing |
| `FastLoopOrchestrator.CappedProofRuntime.cs` | 4,200 | Proof capping |
| `FastLoopOrchestrator.ProofExit.cs` | 3,300 | Exit proof logic |
| `FastLoopOrchestrator.MultiEdgePoolRuntime.cs` | 3,300 | Multi-edge pool |
| `FastLoopOrchestrator.TruthProjectorRuntime.cs` | 3,300 | State projection |
| `FastLoopOrchestrator.C131Wrappers.cs` | 58 | Fully cleaned (2026-07-11) -- see below |

### Session state is one flat object with hundreds of fields

`ExecutionSessionState` (the `session` object threaded through all of the above) accumulates state as flat fields and, for many "board"/audit fields, as pipe-delimited strings crammed into a single string value (e.g. `AdaptiveHorizonBoard = "final_blocker=X|next_action=Y|score=Z|..."` with 50+ key=value pairs). Debugging a specific trade means reading dozens of these strings and knowing the substring format ahead of time -- there is no structured, queryable per-trade trace. If you're hunting for "why did this trade exit," search for the `PlacePrimaryExitOrder(...)` call sites in `FastLoopOrchestrator.cs` (grep for `this.PlacePrimaryExitOrder(` -- each call site names its own exit reason: `HOLD_TIME_ELAPSED`, `INVALIDATION_EXIT`, `TRAILING_STOP_EXIT`, `DYNAMIC_EXIT_SIGNAL`, `TP1_SPLIT_EXIT`, `TP2_SPLIT_EXIT`, `PRIMARY_MIDPOINT_CUT`, `EMERGENCY_TAKER_EXIT`) rather than trying to reconstruct it from `session.CloseReason`, which frequently gets stomped by a generic `EXCHANGE_POSITION_CLOSED` fallback several stages later (several instances of this pattern found and fixed 2026-07-11; more may exist -- the fix pattern is "only assign the generic fallback if the field is currently empty/NONE").

### Known deliberate (non-bug) early-exit behavior

`FastLoopOrchestrator.cs` around line 25924 implements an "INVALIDATION-FIRST LAW": positions entered on borderline signal quality (`EntryRegimeFamilyFit`/`EntryVolatilityFit` near the 0.55/0.50 threshold) get closed early if price hasn't moved favorably, rather than waiting out the full horizon -- justified in-code by cited analytics (`HTEAvgLoss=-0.58 USDT, HTELossRate=72.8%`, i.e. holding flat/losing borderline entries for the full horizon loses more than cutting early). A `PRIMARY_MIDPOINT_CUT_LAW` does something similar around the 3-minute mark. If a trade closes in minutes instead of hours, check these two before assuming a bug.

### `C131Wrappers.cs` -- cleaned (2026-07-11), historical note

Used to hold ~1,330 lines of `C131`-prefixed wrapper methods violating the forbidden versioned-prefix naming rule (`repository guidelines`: "versioned or numeric prefixes... strictly forbidden"). All ~235 `PermanentAutonomySourceStringTests.cs` references were updated to the renamed/real targets across several staged, `ValidationSuite`-verified passes. Along the way this surfaced and fixed two pre-existing infinite-recursion bugs (`BuildC131BnbShortOosWfRescueLadderStageAfter`, the old 2-arg `ApplyCanonicalExecutionCandidateTruth`) and one "reversed wrapper" (`ResolveC131CanonicalExecutionCandidate` held the real implementation; `ResolveCanonicalExecutionCandidate` was the thin wrapper). Zero `C131`-prefixed identifiers remain in `product/source/`. The file now holds 2 real, honestly-named methods (`CapSanitizedSidecarText`, `IsEdgeFactoryEvaluationCostGapLegal`).

**Still open**: `PermanentAutonomySourceStringTests.cs` itself still checks source-code text rather than behavior (~415 `C131`-style string-scan assertions total, now pointed at correct identifiers but structurally unchanged). Rewriting it to check behavior is a separate, much larger project -- needed before `FastLoopOrchestrator.cs` (35,000 lines) can safely be split by domain responsibility. Also ~130 `C131`-tainted field names remain, but inside pipe-delimited diagnostic "board" strings, not method names -- a different, larger cleanup (see "hundreds of fields" section below).

## Where to look first

| Question | Look here |
|---|---|
| "What config is actually live right now?" | `runtime/control/discovery_policy.json`, `StrategyParameters` block only |
| "Why did this trade close when it did?" | grep `PlacePrimaryExitOrder(` call sites in `FastLoopOrchestrator.cs`, not `session.CloseReason` alone |
| "Is X% slot sizing real or a report label?" | `discovery_policy.json` → `StrategyParameters.SlotAllocationPct` × `MaxParallelSlots` -- benchmark report now reflects the real configured value (fixed 2026-07-11) |
| "Why do two bench runs of the same config disagree?" | Was a frozen `-from=/-to=` range used? If not, the window silently drifted between runs. |
| "Can I rename/delete this oddly-named file?" | grep for its exact identifiers across `product/tests/` first -- `PermanentAutonomySourceStringTests.cs` checks source text, not behavior |
