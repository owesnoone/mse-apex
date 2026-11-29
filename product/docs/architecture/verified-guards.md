# Verified guards — which tests have been proven able to fail

> A green test proves nothing on its own. It proves something only once someone has broken the
> behaviour it guards and watched it go red. Until then it is a test-shaped object.
>
> This project has paid for that distinction: 85 test cases were deleted on 2026-08-06 for asserting
> the SHAPE of source code rather than its behaviour — one of them "covered" the circuit-breaker gate
> by checking that two strings appeared within 200 characters of each other in a file.

**The standard.** A test guarding the money path is accepted only when its failure has been observed:
break the behaviour, rebuild with the deploy's own compiler, run, record the message. This page is
the register of guards that have passed that bar, with the exact mutation and the exact failure.

**How to add a row.** Mutate the production code (not the test), `MSBuild /t:Build`, run the category,
copy the real failure text, restore the source and confirm the file is byte-identical to git and the
suite is green again. Anything less and the row is a claim, not a record.

---

## Money path

| guard | mutation applied | observed failure | verified |
|---|---|---|---|
| **Neutrality by dollar-balance** — `EdgeLibrary.SizePortfolio`, DOLLAR-BALANCE block | `decimal shrink = 1m` (heavy side never scaled) | `Net NOTIONAL exposure must be within maxNetExposurePctOfGross. Got 66.67% (10000 long vs 2000 short)` | 2026-08-15 |
| **Gross exposure ceiling** — `EdgeLibrary.SizePortfolio` | `decimal scale = 1m` (ceiling never applied) | `Sum of all returned notionals must never exceed capitalUsd * MaxGrossExposurePct / 100 ($50,000). Got 100000` | 2026-08-15 |
| **Circuit-breaker peak survives a deleted latch** — `CircuitBreakerLatch.Load` | recovery from the peak journal disabled | `A DELETED latch must recover its true peak from the journal, not re-seed at today's equity. Got 293.81` — the live number itself | 2026-08-15 |
| **Config gate** — every live tunable has evidence | approved value changed 6 → 7 while the config held 6 | `funding_momentum_neutral.riskPerTradePct = 6 but approved_values.json records 7` | 2026-08-15 |
| **Breaker peak cannot fall** — `CircuitBreakerLatch.Evaluate` | `hwm = highWaterMarkSoFar` (the `Math.Max` against the stored peak removed) | `A falling equity must not lower the peak. Got 287.04` | 2026-08-16 |
| **Carry stops at the end of the hold** — `EdgeLedger.AccrueCarryTick` | `intervalsToAccrue = newIntervals` (the `Math.Min` against remaining hold removed) | `must accrue 200 bps and not 600 ... Got 600.000000` | 2026-08-16 |
| **Digest covers entry price** — `ClosedTradeDigestPayload` | `DecCanon(t.EntryPrice)` → the constant `"0"` | `Tampering with 'entryPrice' must break the chain. It did not` | 2026-08-16 |
| **Capacity decay by AUM** — `EdgeLibrary.ComputeCapacityScale` | soft cap multiplied by 1e6 so decay never engages | `AUM at the exact midpoint between soft/hard cap ... must scale to exactly 0.675. Got 1` | 2026-08-16 |
| **Per-symbol ADV ceiling** — `EdgeLibrary.SizePortfolio` | `if (advCap < notional)` → `if (false)` | `must cap notional at 2% of ADV = $200. Got 17500.00` | 2026-08-16 |
| **Symbol exclusion on the LIVE routing path** — `EdgeLibrary` funding route | `if (e.ExcludeSymbols…)` → `if (false)` | `Routed AAPLUSDT, which the exchange will not accept an order for` | 2026-08-16 |
| **Anti-whipsaw cooldown** — `EdgeLedger.IsInStopCooldown` | whole predicate → `return false` | `A symbol stopped 1h ago must be inside an 8h cooldown` | 2026-08-16 |
| **Book-level neutrality is measured** — `ExecuteEdgeLibraryOrders` book projection | `BookNeutralityBreached = false` (hardwired) | `BookNeutralityBreached must be true but the cycle wrote 'false'` on a seeded 3x$15-short / 1x$5-long book (gross 50.00, net −40.00, 80.00%) | 2026-08-20 |
| **A mark-price outage is not silent** — `ExecuteEdgeLibraryOrders` marks guard | the `state.Blocker = "NO_MARK_PRICES_EXIT_MANAGEMENT_SKIPPED"` line deleted | `A cycle that skipped exit management because the mark-price feed returned nothing must SAY so` — the mutated state reads `Blocker "NONE"`, `ExecutionMode "MAINNET_BURN_IN_REAL_MONEY"`, `ExecutionOpenCount 0`: a blind cycle indistinguishable from a quiet one | 2026-08-20 |
| **A funding outage must not stop exit management** — `EdgeLibraryDecisionRuntime.RunEdgeLibraryDecisionCycle` | `return;` inserted before `state.Blocker = fundingFetchFailure` (the pre-2026-07-28 behaviour restored) | `A funding-data outage stopped exit management. Mark prices ... were never requested ... State was: ... "ExecutionMode":null` | 2026-08-18 |
| **Disabling every edge must not stop exit management** — same method | `return;` inserted after the zero-enabled-edges branch | `Disabling every edge stopped the exit-management pass. Open positions would keep their entries and lose their stops ... "EnabledEdgeCount":0 ... "ExecutionMode":null` | 2026-08-18 |

Note the circuit-breaker rows: one mutation reproduced the exact figure observed on the live account
that morning — 293.81 against a seeded 311.52. A test whose failure prints the number from the real
incident is the strongest form of this evidence, because it shows the guard covers the thing that
actually happened rather than a plausible neighbour of it.

Run with `ops\mutation_check.ps1`, which does the whole ritual in one command: back up the bytes,
apply the mutation, build with the deploy's compiler, run the category, capture the real failure
text, restore, verify the hash, rebuild green. Doing it by hand takes six careful steps and gets
skipped exactly when it matters.

---

## FOUND NOT PROVEN, THEN FIXED — the harness earning its keep

Both guards below had a test named after them, both tests passed, and neither failed when the
behaviour it names was broken. Tests were written to close each gap and re-run through the same
mutation. Both now bite.

| guard | mutation applied | before | after the new test |
|---|---|---|---|
| **Carry accrual interval cap** — `EdgeLedger.AccrueCarryTick` | `intervalsToAccrue = newIntervals` (the `Math.Min` against remaining hold removed) | suite passed | **PROVEN** — `must accrue 200 bps and not 600 ... Got 600.000000` |
| **Digest covers entry price** — `ClosedTradeDigestPayload` | `DecCanon(t.EntryPrice)` replaced with the constant `"0"` | suite passed | **PROVEN** — `Tampering with 'entryPrice' must break the chain. It did not` |
| **Kelly takes a payoff ratio, not a profit factor** — `EdgeLibrary.SizePortfolio` | `w * (1m - 1m / pf)` reverted to `w - (1m - w) / pf` | `A configured Kelly that computes non-positive (PF=0.42 is a LOSING edge) must stake NOTHING ... Got $6000.00` | 2026-08-18 |
| **A refused Kelly stakes nothing, not the flat size** — `EdgeLibrary.SizePortfolio` | `pct = 0m` for a configured-but-non-positive Kelly reverted to `pct = dz.RiskPerTradePct` | same failure, `Got $6000.00` — the full 6% ceiling on an edge losing 58c on the dollar | 2026-08-18 |
| **Execution realism score counts every component** — `AutonomyCoordinator.ComputeExecutionRealismScore` | the `diversity` term dropped from the sum | `The PRODUCTION realism scorer must return 0.9 ... Got 0.8` | 2026-08-18 |

**What each one means, precisely.**

`TestCarryAccruesOneIntervalAtItsOwnRate` covers the RATE — that a tick arriving three intervals late
accrues one interval at its own rate rather than three at today's. It does not cover the CAP. Removing
the cap lets a position accrue carry beyond its own remaining hold, and nothing notices. The rate half
of that mechanism cost this project a 162 bps-per-trade error once already.

`TestClosedTradeHashChainDetectsTampering` proves the chain detects tampering with *a* field. It does
not prove the digest COVERS a given field. Drop the entry price from the digest and a forged entry
price becomes invisible to the chain — on a ledger whose entire purpose is to be tamper-evident.

Neither was a bug in production behaviour — the code was right both times. What was missing was any
proof of it, and that is exactly the gap a green suite hides. Both now have a test that fails when the
behaviour is broken, and both appear in the money-path table above.

The pattern worth carrying: **a test named after a mechanism does not necessarily cover the part of
that mechanism you care about.** One covered the rate and not the cap; the other covered tampering in
general and not any specific field. Neither omission is visible from the test's name, its assertions,
or its colour.

---

## Guards that already existed and were found sound

`TestSizePortfolioEnforcesPerEdgeMarketNeutrality` covers BOTH neutrality steps — dollar-balancing
that keeps every candidate, and dropping a basket whose side has no counterpart. It was written
against the failure it exists for: counting-based trimming, the first live implementation, which
collapsed 12 routed candidates into 2 positions on the first live cycle.

That is why Stage 3 of the roadmap turned out not to be "write more SizePortfolio tests". The paths
are covered. What was missing was proof that the coverage BITES.

---

## Not yet verified

**Every guard on a path that can place an order is now proven.** One entry remains, on a path that
cannot.

* `excludeSymbols` on `DecideCashAndCarry` — tested 2026-08-16 and NOT PROVEN, but that edge is
  disabled and deliberately unwired from real execution (no spot leg exists), so it is a gap in a
  path that cannot place an order. Worth closing when that edge is ever revived; not before.

Carry accrual, the hash chain, capacity decay, the ADV ceiling and live symbol exclusion have all
left this list. Every one was tested rather than assumed.

---

## The one that was a defect rather than a gap -- ROOT-CAUSED AND FIXED 2026-08-23

`PermanentAutonomyTZBatch` failed **intermittently** inside the deploy gate. Measured across five runs
of an identical setup (full suite, services stopped): hang at 0 CPU, death at 93s, death at 28.7s,
death at ~140s, pass at 54.8s. **Twice it halted a real deploy and left the account with no exit
management until an operator restarted by hand.** Trace points 14.11-14.15 were added on 2026-08-15 to
close the twenty-line blind spot it died in.

**The verdict was the speed of the machine it ran on.**

`TestAPEXEnhancements` ends by benchmarking the decision kernel over
`{ "BTCUSDT", "ETHUSDT", "ENAUSDT", "SOLUSDT", "XRPUSDT", "ADAUSDT", "DOGEUSDT" }`. Feeding book state
calls `FeedHistoricalState`, which **appends a trade** to the `LocalL2BookMirror` singleton, and that
singleton retains a full minute of them. The very next block then set `testSymbol = "BTCUSDT"` -- the
same symbol the benchmark had just churned -- recorded one trade of its own, and asserted:

```
GetTradesSince(t1.AddSeconds(-1)).Count == 1
```

Finish the benchmark inside that one second and its leftover trade is in the window: count 2, FAIL.
Take longer and it falls outside: count 1, PASS. Nothing about the code under test changed between
those two outcomes.

**Reproduced deterministically** by running the category alone -- less work in front of the benchmark,
so it always lands inside the second: `FAIL` on 3 of 3 runs, always
`Should record 1 simulated trade, but got 2`. That is why it looked random in the full suite and why
eight full-suite runs on 2026-08-23 all passed while the isolated run never did.

| defect | reproduction | fix | after |
|---|---|---|---|
| **A test whose result is decided by the runtime of the benchmark before it** -- `[PermanentAutonomyTZBatch]` | `ValidationSuite.exe --category PermanentAutonomyTZBatch` -- `FAIL` 3/3, `got 2` | `testSymbol` moved off the shared ticker to `ZZTESTONLYUSDT`, which nothing else writes | `PASS` 3/3 isolated, full suite `pass=36 fail=0` |

The subject of that block is `RecordSimulatedTrade` / `GetTradesSince`, not BTCUSDT, so a dedicated
symbol costs nothing and removes the cross-talk entirely. Widening the window or clearing the
singleton would both have left the next test that reaches for a real ticker exposed to the same trap.

> A flaky test inside a deploy gate is a defect whatever its cause -- it turns the gate into a coin
> toss, and this one cashed out twice against a live book. Worth noting how it was found: not by
> chasing the hang, but by running the category ALONE, where an intermittent failure became a
> deterministic one.

---

## Guards the extraction paid for

The two rows dated 2026-08-18 could not have been written the day before. Exercising the live
decision path meant starting the orchestrator — `PermanentAutonomyTZBatch`, 95 to 213 seconds
depending on the day, with a history of hanging. Both behaviours had a long comment and a real
incident behind them and **neither had a test**, which is what a path that expensive to exercise
does to its own coverage.

Since step 3 of `orchestrator-extraction-plan.md` the cycle is a class with one constructor
parameter, and since step 4 its two collaborators are narrow interfaces. It is now constructed in a
GUID temp directory, driven with fakes, and asked what it did: **`MoneyPathCycleTZ` runs in 124 ms.**

The trading fake throws on every placement method rather than returning a stub result. A test that
can reach an order placement and quietly succeed is worse than no test; this one cannot reach one
without failing.

## Re-proven 2026-08-19, because the cut touched the guarding test

The dead-code removal edited `EnhancementsTests.cs` and `PermanentAutonomySourceStringTests.cs`. The
rule in `orchestrator-extraction-plan.md` is to re-PROVE, not merely re-run, when a cut touches the
file a mutation targets **or the test itself**. Both guards living in those files were re-proven:

| guard | mutation applied | observed failure | re-verified |
|---|---|---|---|
| **Execution realism score counts every component** — `AutonomyCoordinator.ComputeExecutionRealismScore` | the `diversity` term dropped from the sum | `The PRODUCTION realism scorer must return 0.9 ... Got 0.8` | 2026-08-19 |
| **The live `SizePortfolio` call site passes both caps** — `EdgeLibraryDecisionRuntime` | `lib.CapacityDecay` and `lib.SymbolLiquidityCap` replaced with `null` | `The live EdgeLibrary order path must size through the capacity-decay + liquidity-capped SizePortfolio overload. This call passes neither.` | 2026-08-19 |

> The second guard's failure text says the overloads "differ only by argument count". They no longer
> do — `SizePortfolio` is one declaration with optional parameters, which is why the re-proving
> mutation had to pass `null` rather than drop arguments. The guard bites; the story in its message
> describes a shape the code has since lost.

## The boundary a compiler cannot enforce, 2026-08-20

`CandidateClassificationRuntime` is NESTED, which is why lifting it cost one widening instead of 154 —
a nested type resolves names through its parent, so 2,174 outbound static calls kept working untouched.
The price is that the boundary is a convention: a nested class can still read everything private in its
parent, and a future edit can reach back for one more thing, then another, with nothing failing and
nothing saying so.

So it is pinned as a number, and the pin was proven able to fail:

| guard | mutation applied | observed failure | verified |
|---|---|---|---|
| **A nested runtime cannot silently reach back into its owner** — `RuntimeBoundaryTZ` | `string boundaryProbe = this.owner.ToString();` added to the constructor | `CandidateClassificationRuntime.cs reaches back into its owning orchestrator for something new: ToString. That is the boundary moving.` | 2026-08-20 |

The pinned surfaces: three members for `CandidateClassificationRuntime` (`store`,
`SaveSessionState`, `ApplySharedEntryEvaluation`), two for the money path (`SafeText`, `CeilToStep`),
and exactly one field of instance state on `EdgeLibraryDecisionRuntime` — the number the whole
extraction turned on. Growing any of them is a decision that has to be made in
`RuntimeBoundaryTests.cs`, in a diff someone reads.

---

## An assertion that named the invariant and tested nothing, 2026-08-23

`TestExecPnlTruthNoCollision` ended with `Assert(true, "No collision")` directly beneath a comment
reading *"The key invariant: execution runtime does NOT write pnl_truth.json"*. The line naming the
invariant asserted a constant. The only real assertion in the method sat behind
`if (File.Exists(a) && File.Exists(b))`, so it also passed silently whenever either file was absent —
the normal state of a scratch validation root.

It was found by asking the question of the whole suite rather than waiting to trip over it:
`product/tools/audit/tests_that_cannot_fail.py` follows calls inside the test assembly to fixed point
and reports any registered case that reaches neither an assertion nor a throw. **All 36 cases reach
one** — there is no dead test — but the sweep also lists constant assertions, and this was the worst
of three.

The invariant is a statement about *who writes which file*, which no behaviour test can see from file
contents, so it is asserted against the source — read through `ReadLiveExecutionSource`, never a
filename, for the reason that helper exists at all.

| guard | mutation applied | observed failure | verified |
|---|---|---|---|
| **The live execution path never writes `pnl_truth.json`** — `[ExecutionRuntime] total batch check` | `// pnl_truth.json` appended as a COMMENT to `FastLoopOrchestrator.ProofExit.cs` — a source contract's mechanism is reading the source, so a comment is the honest probe | `pass=35 fail=1 · [ExecutionRuntime] ExecutionRuntime total batch check: FAIL` | 2026-08-23 |

Baseline `pass=36 fail=0` → mutated `pass=35 fail=1` → restored `pass=36 fail=0`, source byte-identical
to git. All four runs through `run_tests.ps1`, which stages to `build\staging`; `APEX-LIVE` and
`APEX-PROD` reported `Running` on every one and the account traded throughout.

**Left unproven on purpose, and recorded as such:** the two remaining `Assert(true, ...)` in
`MainnetSafetyTests` are `else` branches whose siblings carry the real assertion, and the four
`ExpectFailure` negatives prove *something* threw rather than *what* — weak rather than wrong. Neither
justifies editing the deploy gate on a hunch; both are in the sweep's output whenever it is re-run.

---

## Four guards that proved "something threw", 2026-08-23

`ExpectFailure` was `try { action(); } catch { return; }` followed by a throw. Every root-resolution
negative therefore passed on ANY exception — a `NullReferenceException`, a `DirectoryNotFoundException`
from the temp setup, anything at all. They proved that something went wrong, never that the guard did
its job. The quiet failure mode: if `Resolve` ever started throwing earlier for an unrelated reason,
the rejecting branch would stop executing and all four would stay green forever.

Every rejection in `RootResolver` throws `InvalidOperationException` with its own distinct sentence,
so the helper now requires the fragment and there is **no lenient overload** — a catch-all cannot be
reintroduced by accident. The coupling to message text is the accepted price and it is the cheap
direction: a reworded message produces a loud failure naming both strings, where the old form produced
a silent pass.

| guard | mutation applied | observed failure | verified |
|---|---|---|---|
| **Publish/current is rejected as the product root, and for that reason** — `[Path] publish root never becomes repo root` | `RootResolver.cs:75` message changed `"Publish root cannot become repo root."` → `"Rejected."` — the guard STILL fires and still throws `InvalidOperationException`, only the reason becomes unrecognisable | `pass=34 fail=2 · [Path] publish root never becomes repo root: FAIL` (plus `[PermanentAutonomyTZBatch]`, which pins the same sentence independently) | 2026-08-23 |

**This mutation is the point.** Under the old catch-all it would have PASSED: the guard threw, so the
test returned. The strengthening is exactly the difference between those two outcomes.

The other three call sites carry the same treatment and their fragments were confirmed against the
real messages on the first run — `requires APEX_PRODUCT_ROOT`, `Runtime root cannot become product
root`, `Secrets root cannot live under`. They are not separately mutation-proven; the helper they all
share is.

Baseline `pass=36 fail=0` → mutated `pass=34 fail=2` → restored `pass=36 fail=0`, `RootResolver.cs`
byte-identical to git. All runs through `run_tests.ps1`; `APEX-LIVE` and `APEX-PROD` reported
`Running` on every one.

> The harness prints the failing case name, not the exception text, so that is what this row records.
> The diagnostic the helper builds — expected fragment against the message actually thrown — is
> visible only when the suite is run directly.
