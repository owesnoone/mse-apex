# Extracting the money path from FastLoopOrchestrator

> **Measured 2026-08-17, before touching anything.** You do not start cutting a 78,144-line class by
> opening an editor. This is the survey that says where the seam is, how wide it is, and what the
> first cut costs — so that when a cut breaks something, it is obvious which cut did it.

## Why this is the last lever

`FastLoopOrchestrator` is one class across 25 partial files, **78,144 lines — 42% of the entire C#
codebase**. Splitting it into partials made the files readable and left the class exactly as large:
one state space, one namespace of 2,175 method names, no boundary anywhere.

Every other axis of the architecture survey scores 7–9. This one scores 2, and it is the only reason
the whole survey caps at 6.6.

## The seam, and it is cleaner than expected

The live money path enters through **one call**, in `FastLoopOrchestrator.cs`:

```csharp
this.RunEdgeLibraryDecisionCycle(paths, client, mainnetReadOnlyClient, session,
                                 routing, botProfile, telegramSend);
```

Seven explicit parameters. Not shared mutable state, not a field read halfway down — an ordinary
call with an ordinary signature. Everything before and after it in that method is the legacy
proof/monitor pipeline.

### How much class state the money path actually touches

`FastLoopOrchestrator.MultiEdgePoolRuntime.cs` is 5,275 lines and 179 methods. Its references to
instance state, counted exhaustively:

| reference | occurrences |
|---|---|
| `this.store` | 1 |
| everything else | **0** |

One dependency. The money path is already a standalone module wearing a partial-class costume.

### How much it calls across the partial boundary

29 calls into methods defined in seven other partials. Every one is a `Build*` helper:

| partial | methods called | examples |
|---|---|---|
| FeasibilityRiskRuntime | 6 | `BuildDepthTrend`, `BuildSpreadTrend`, `ExtractBundleDecimal` |
| StrongEdgeSummary | 6 | `BuildHorizonHours`, `BuildRecentOosExpectancy` |
| CoreRuntime | 5 | `BuildEdgeQualityScoreV4`, `BuildConfidenceRecoveryPossible` |
| CappedProofRuntime | 4 | `BuildCanonicalDecaySubtype`, `BuildPassesLawfulDecay` |
| TruthProjectorRuntime | 4 | `BuildIfFalseWhy`, `BuildTrainOosDelta` |
| OosFinalizerRuntime | 3 | `BuildMoveToCostRatio`, `CeilToStep` |
| FastLoopOrchestrator.cs | 1 | `BuildDeterministicShortHash` |

### CORRECTION 2026-08-18: the claim below was wrong, and it was the load-bearing one

This section used to read: *"None of them makes a trading decision. Return types are 10 `decimal`,
6 `string`, 3 `bool`, and every call site feeds a diagnostic string."* Ten plus six plus three is
nineteen. The survey found twenty-nine and described nineteen of them, and the ten it did not look at
are where the interesting ones were.

Re-surveyed by classifying every call site by what it does with the RESULT:

| what the result becomes | methods |
|---|---|
| **an order parameter** | `CeilToStep` -- `qty = CeilToStep(targetNotional / px, lot.StepSize)`, under `realMoneyMode`, on **both** the entry and the exit path |
| **a branch** (11) | `IsKnownIlliquidMakerTrapSymbol`, `BuildPassesLawfulOos`, `BuildPassesLawfulDecay`, `BuildMoveToCostRatio` / `BuildMoveToCostRequired`, `BuildRecentOosExpectancy`, `BuildRollingOosExpectancy`, `BuildRecentOosSlope`, `BuildTrainOosDelta`, `BuildConfidenceRecoveryPossible`, `BuildDecayRecoveryPossible`, `BuildWalkForwardRecoveryPossible` |
| a diagnostic string | the rest |

The old survey also counted 29 **methods** and reported it as 29 **calls**. The real call count is
about 190: `ExtractBundleDecimal` alone is called 73 times, `SafeText` 33, `ExtractBundleValue` 29.

**So the seam is wider than this document claimed.** The class-STATE dependency really is one
(`this.store`, verified again). The CODE dependency is ~190 calls across 29 methods, one of which
decides how large a real order is.

### What makes the cut safe anyway: all 29 are `static`

Checked exhaustively -- 29 static, 0 instance. They read their arguments and nothing else. That is
what makes the first cut free: moving a static method between partial files of the SAME class changes
no name resolution, no call site, and no behaviour. It is a physical relocation, and the point of it
is that the money path's true dependency surface becomes visible in one file instead of inferred
across seven.

It also re-sizes step 3 honestly. Lifting `MultiEdgePoolRuntime` into its own class does not mean
carrying one `store` reference across -- it means these 29 statics have to become a shared utility
first, or the new class does not compile. That is a real step, and it was invisible while the survey
said the helpers were decorative.

> The instrument used for the correction asserts it can see before it reports: 28 files, 2,165 method
> names, 178 in the target, 366 distinct call names. The version of this survey that produced the
> wrong answer did not, and an empty result read like a clean one.

## The plan

**Step 1 — record what the money path does when it fails.** Done 2026-08-17. The call above was
wrapped in `catch { }` with no counter, no log and no trace: a cycle throwing on every pass, placing
nothing and routing nothing, was indistinguishable from one that ran and found no candidates. Now
counted and appended to `edge_library_cycle_failures.log`. Swallowing is right — a broken EdgeLibrary
must not take down the loop that manages open positions — but swallowing *silently* is the ninth
instance of this codebase's permissive-default class, in its most expensive location.

**Step 2 — move the 29 static helpers into one `SharedHelpers` partial. DONE 2026-08-18** (`cb3cfe9f`): 317 lines relocated, **zero call sites edited**, Framework MSBuild exit 0, full ValidationSuite exit 0 with every batch PASS. That nothing outside the seven source files needed touching is the proof the helpers were stateless. Re-scoped the same day: the
original wording said "the 29 *diagnostic* helpers ... no decision affected", and eleven of them are
branches and one sets order quantity. The cut itself is unchanged and still free — all 29 are static,
and relocating a static method between partial files of the same class changes nothing — but what it
proves is different. It does not prove the money path only calls decoration. It makes the ~190-call
dependency surface visible in one file, which is the precondition for step 3 rather than a claim
about safety.

Acceptance: byte-identical behaviour, the solution builds under Framework MSBuild (not `dotnet
build` — it accepts C# 7+ syntax the real deploy rejects), and all eleven mutation-proven guards stay
green.

> **What step 2 handed to step 3.** `FastLoopOrchestrator.SharedHelpers.cs` is now the complete list
> of what the money path needs from outside itself: 29 static methods, ~190 calls. Step 3 cannot just
> move `MultiEdgePoolRuntime` — it has to decide, for each of those 29, whether it becomes a public
> static utility, moves with the runtime, or stays behind. That decision is now a finite list in one
> file rather than a search across seven.

### Step 3 was four times bigger than this plan said, and now it is not

**Measured 2026-08-18 by transitive closure, not by sampling.** The plan assumed the money path's
dependency was the 29 helpers gathered in step 2. It is not. Those 29 call 26 further methods, which
call more:

| | |
|---|---|
| seed | 29 methods |
| **full closure** | **115 methods, 1,341 lines** |
| max call depth | 7 |
| instance methods in it | **0 — every one static** |
| spread across | 9 of 29 partials |

**And 15 of the 115 were defined inside `MultiEdgePoolRuntime` itself — a cycle.** The helpers called
into the money path while the money path called the helpers. While that held, "lift
`MultiEdgePoolRuntime` into its own class" was not a large job, it was an impossible one: whatever it
moved into would have had to depend on it right back.

**The cycle is now broken.** Those 15 — 222 lines, all static, ten of them a single
`BuildRow*Verdict` family rendering a diagnostic row — moved to `SharedHelpers`. Re-measured after the
move: **zero closure members remain in `MultiEdgePoolRuntime`.** The closure is a leaf module of 115
static methods that the money path calls and which call nothing back.

That is what step 3 actually needs, and it is now a finite, measured list rather than an assumption.

> Measured by exhaustive closure with an instrument that asserts it can see first (2,087 method bodies
> parsed). Sampling a large file's class usage broke the build once on this project already; the
> standing rule is exhaustive closure, never a sample.

### Step 3b — the whole closure is now one file. DONE 2026-08-18

117 methods, 1,367 lines, gathered from eight partials into
`FastLoopOrchestrator.SharedHelpers.cs`. **Zero call sites edited**, Framework MSBuild exit 0,
full ValidationSuite exit 0 with zero failures — the same result as the baseline taken immediately
before the cut. Guards: all eleven live in `DecisionKernel`; this cut moved code only between
partials of `FastLoopOrchestrator` in `ExchangeClient`, so by the re-prove rule above a green suite
is sufficient and re-proving would be ceremony.

**`MoneyPathHelpers` as a separate static class was written, applied, and reverted the same day.**
The obvious form — `internal static class MoneyPathHelpers` plus `using static` in the 25 calling
files — failed to compile with `CS1041: Identifier expected; 'static' is a keyword`. The deploy
compiler is Framework 4.0 csc, which is **C# 5**; `using static` is C# 6. This is the same constraint
the playbook already records as "no `?.`, no `$"..."`", and it had not been carried into this plan.

That reprices the separate-class step honestly: under C# 5 there is no import that lets an unqualified
call site keep its text, so hoisting these 117 out of the class means **qualifying roughly 5,000 call
sites**. That is a different cut with a different risk profile, and it does not have to happen before
step 3 — a partial is enough to make the dependency surface a file you open rather than a search you
run.

> The instrument is committed, not just its output: `product	oolsudit\money_path_closure.py`
> (transitive closure, asserts it can see before it reports) and `extract_money_path_helpers.py`
> (counts every member in and out, checks brace balance before writing anything). Re-run the first
> after any cut to see the surface move.

### Step 3 — DONE 2026-08-18, and the file was never the seam

`EdgeLibraryDecisionRuntime` exists. 2,061 lines, one entry point, one constructor parameter.
Framework MSBuild exit 0, full ValidationSuite exit 0. `FastLoopOrchestrator` is 78,144 → **76,362**.

**The plan said: lift `MultiEdgePoolRuntime.cs`, 5,275 lines, one instance dependency. Measured, that
would have been the wrong cut.** 117 of that file's 163 members are called from OTHER partials. Lifting
the file produces a class with 117 public entry points — the same god object under a new name. The
file was never a boundary; it was a folder.

The seam is the **fixed point**: the largest set of members nothing outside it calls, given one
permitted entry. Computed exhaustively:

| | |
|---|---|
| members in the file | 163 |
| **the true module** | **11 members, 1,665 lines** |
| its instance methods | 2 — `RunEdgeLibraryDecisionCycle`, `ExecuteEdgeLibraryOrders` |
| entry points it must expose | **1** |
| calls it makes back to the class it left | **2 names, 17 sites** (`SafeText`, `CeilToStep`) |
| constructor parameters | **1** — `store` |

Everything else in that file was shared infrastructure filed next to the money path. It stayed.

**The one instance dependency is real, and it was verified twice.** `this.` is optional in C#, so a
grep for `this\.store` cannot see a bare field read and a count of 1 proves nothing on its own. Both
measurements had to agree: one `this.` reference in the file, and **zero** bare identifiers in any
member body resolving to an instance field of the old class.

**One coupling was found and moved rather than papered over.** `IsEdgeLibraryOwnedSymbol` has a caller
in `AccountReconciliation`, so the fixed point excludes it — but it shares mutable static state with
`PublishEdgeLibraryOwnedSymbols`, which moves. Splitting a writer from its reader across a new class
boundary is how shared state becomes invisible. Both moved; the one call site was edited.

The compiler found what the survey did not: two nested types and one multi-line static field, each
revealed one build at a time. The field-detection regex required a `;` on the declaration line and a
`HashSet<string>` initialised on the next line escaped it. Exhaustive means exhaustive about the
*form* of a declaration too.

### The tripwire fired, and it was worse than the plan expected

The plan predicted `PermanentAutonomySourceStringTests` would trip. It did — and the reason was
bigger than one file read. **Twenty assertions spelled "the live execution path" as the glob
`FastLoopOrchestrator*.cs`.** A naming convention was doing the work of an invariant. When the money
path moved outside that prefix, those twenty stopped seeing the code they exist to guard. Two failed
loudly, which is the only reason this was caught rather than becoming eighteen tests that assert
nothing while reporting PASS.

Converted, not reverted, exactly as the plan required:

* `ReadLiveExecutionSource(composition)` replaces the glob at all 19 call sites. A source contract must
  name the property it guards, not the filename that happened to hold it.
* **The order-placement census now scans the whole `ExchangeClient` domain, not the prefix.** Had it
  kept the glob, both of the money path's placements would have dropped out of the census, every count
  would have gone to zero, and it would have PASSED. Broadening it immediately surfaced two files that
  place orders and had **never been counted at all** — `TakerFallbackPolicy.cs` and
  `StopExitTakerFallbackPolicy.cs`, both taker-fallback EXITS, which the teardown permits and which are
  separately guarded. They are now named in the census instead of invisible to it.
* The `SizePortfolio` overload contract — the one that catches bug #5 — follows the money path and now
  reads the live execution source rather than one filename, so the next move cannot take it out of range.
* Two assertions pinned the exact text `qty = CeilToStep(...)`. The lift qualified that call, so the
  literals were repinned with a note saying why. The behaviour is unchanged; the text is not.

### Step 4 — DONE 2026-08-18. The cycle runs in a test in 124 ms.

`MoneyPathCycleTZ` constructs `EdgeLibraryDecisionRuntime` in a temp directory, drives it with fakes,
and asks what it did. No services, no sockets, and no way for an order to reach an exchange — the
trading fake **throws** on every placement method rather than returning a stub, because a test that
can reach a placement and quietly succeed is worse than no test.

**The seam that made it possible.** Step 3 gave the cycle one constructor parameter; it still could
not be driven, because its second gate is `mainnetReadOnlyClient == null` and the only thing that
satisfied it was a sealed class that opens sockets. Two narrow interfaces — `IMarketDataSource` (6
methods) and `ITradingGateway` (10) — measured from what the money path actually calls, with no
property or field of either read anywhere in the cycle.

> **The survey undercounted, and the compiler caught it.** The collaborator surface was measured as
> direct `client.X(` calls inside the money path's own file: nine methods, no market order. It missed
> `PlaceMarketOrder`, which the money path reaches INDIRECTLY —
> `StopExitTakerFallbackPolicy.ExecuteTakerFallback(client, ...)`. A stop exit the maker book will not
> fill escalates to a taker market order through that helper. Same blindness the order-placement
> census had until this week: counting where the text appears rather than what the path can reach.
> Once the parameters are interface-typed the compiler settles it exhaustively — anything reachable
> and undeclared is a build error, which is a stronger guarantee than any regex.

**Two guards proven that could not have been written the day before** (`verified-guards.md`): a
funding outage must not stop exit management (incident 2026-07-28 — a Binance -1003 rate-limit ban
left 21 real positions with no stop-loss for hours), and disabling every edge must not stop it either.
Both had a long comment and a real incident behind them and **neither had a test** — which is what a
path costing 95–213 seconds to exercise does to its own coverage.

**Found on the way: the suite could crash before running a single test.** `CaptureRuntimeSnapshot`
read the LIVE runtime directory with `File.ReadAllBytes`, whose default `FileShare.Read` loses to a
service mid-write — an unhandled `IOException` on the live discovery universe file took down the whole
deploy gate. And the obvious patch would have been worse than the crash: `null` in that snapshot means
FILE WAS ABSENT, and restore DELETES those, so a try/catch returning null would have silently deleted
live runtime state on a transient sharing violation. Now shared-read with a retry, plus a third
`Unreadable` state that restore leaves strictly alone.

### Step 5 — measured 2026-08-18, and it does not work as written

**"Repeat outward for the remaining runtimes, in descending order of size, one per deploy" is not
executable.** There is no next runtime with a seam. `liftability_survey.py` computes, for every
partial, the fixed point of members nothing outside calls, and the answer is that the rest of the
class is a mesh, not a stack of modules:

| partial | lines | private core | doors | outbound |
|---|---|---|---|---|
| OosFinalizerRuntime | 7,057 | **0** | 176 | — |
| FeasibilityRiskRuntime | 7,632 | 306 | 113 | 8 |
| CoreRuntime | 5,190 | 53 | 204 | 13 |
| CappedProofRuntime | 3,869 | **0** | 138 | — |
| TruthProjectorRuntime | 2,681 | 96 | 129 | 8 |
| SchedulerRuntime | 6,940 | 1,319 | 49 | 24 |
| StrongEdgeSummary | 3,870 | 1,690 | 23 | **345** |

Lifting `FeasibilityRiskRuntime` would produce a class with **113 public entry points**. Lifting
`OosFinalizerRuntime` would produce one with 176 and no private core at all. `StrongEdgeSummary` has
the largest private core left and makes 345 calls back out — it is a consumer of the orchestrator, not
a module inside it.

**The money path was the exception, not the template.** It had one door, one constructor parameter and
a 1,665-line private core because the 2026-07-21 legacy teardown had already made EdgeLibrary the only
way into a position. Nothing else in this class has had that done to it.

So the next move is not another lift. It is the cheap operation this project has now done twice with
zero call-site edits and zero behaviour change: **relocate members between partials until a seam
exists, then lift.** Grouping by concept rather than by current filename is what turns a 113-door
partial into a module with a door; it is reversible, it is compiler-checked, and each step is worth a
deploy on its own only if it changes what the survey reports.

Re-run `liftability_survey.py` after each regrouping. The column that matters is `doors`, and the goal
of a regrouping is to make it fall.

> **The instrument was wrong first, and the correction is the point.** The survey's original call
> regex excluded any identifier preceded by `.`, which is right for `client.GetX(` and catastrophically
> wrong for `this.X(` — the way every instance method in this codebase is called. It reported
> `CandidateClassification` (2,354 lines) as having ZERO callers, which read exactly like a dead-code
> find. `PublishCandidateClassification` is called four times, all four written `this.`. Fixed, and the
> corrected numbers are the ones above. What it did NOT corrupt: the 117-method closure is
> static-to-static throughout, and step 3's cut was verified by the compiler, which does not share the
> blindness.

## The 15,383 lines that nothing could reach

**Measured and removed 2026-08-19.** `FastLoopOrchestrator` went **76,362 → 60,196 lines** without a
single behaviour changing, because none of what left could be reached.

### How it was found, after the per-file question failed

`liftability_survey.py` asked "which partial is a module" and answered "none": `OosFinalizerRuntime`
has a private core of zero across 7,057 lines, `CoreRuntime` has 204 doors. That is the right answer to
the wrong question — a partial is a folder, and this class was split into folders by whoever was
editing at the time.

`latent_modules.py` asks the file-blind question instead. For every member, treat it as a hypothetical
module root and compute its private closure: everything reachable from it that nothing outside the set
calls. Three roots dominate, and they are disjoint by construction:

| root | members | lines | callers | spread |
|---|---|---|---|---|
| `RunCycle` | 428 | 19,913 | 1 | 21 partials |
| **`BuildStrongEdgeSummary`** | **755** | **15,383** | **0** | 8 partials |
| `PublishCandidateClassification` | 267 | 9,718 | 2 | 15 partials |

`RunCycle` has one caller: it is the live system. `BuildStrongEdgeSummary` has **none** — it is
declared once and named nowhere else in the tree.

### What it was

The residue of the legacy proof/tournament/court pipeline: `BuildTopEvaluationBoard`,
`BuildLadderStage`, `BuildTournamentCandidate`, `BuildPassesMicroEdgeCourt`, `BuildEdgePowerScore`.
The 2026-07-21 teardown removed the legacy **entry paths** and left the **evaluation machinery**
standing. It has been computing a summary nobody reads ever since.

### Why the census was rebuilt before it was believed

The first version counted every occurrence of each member name anywhere and reported **755 of 755 as
referenced** — true and useless, because a mutually-calling subsystem of course mentions itself. The
question is whether anything OUTSIDE the closure names a member of it. Rebuilt to blank the closure's
own 15,383 lines first and search everything that remains:

**750 of 755 have no mention anywhere outside — no call, delegate, method group, `nameof`, reflection
string, config, script or document. The five that do are named only by tests.**

* `BuildNoLoopFamilyResetAndExpansion` — reached by **reflection**, `GetMethod` on a string, from
  `EnhancementsTests`. That is what made it invisible: a reflection call leaves no reference a call
  graph can see, so it looked live to every automated check while being reachable from nothing but its
  own test. A test that keeps a subsystem alive solely by testing it is not coverage; it is the last
  caller.
* Four more named only inside `svc.IndexOf("…")` source-string assertions — assertions that a fossil
  still appears in the source.

### The compiler settled it, not the census

The closure was removed and the solution built with the deploy's own Framework MSBuild: **exit 0**.
Nothing referenced it. That is proof; the census was evidence. This project broke its build once by
trusting a usage survey over the compiler (2026-08-11), and the standing rule since is
exhaustive-then-compile.

### The test surgery was clause-level, because a conjunction is not a unit

Blast radius, measured rather than discovered by re-running: **8 asserted needles and 4 reflection
lines**, in four sites. Of the fourteen clauses in the fast-maker assertion, exactly **one** named
removed code — dropping the whole `Assert` would have silently retired thirteen live guards. Two
clauses were dropped individually; two assertions whose every clause was dead were retired whole; the
reflection test was retired with the code it was the last caller of.

### Guards re-proven, not merely re-run

The removal touched two test files that hold mutation-proven guards, and the register's rule is to
**re-prove** when a cut touches the guarding test itself. Both were re-proven the same hour:

* execution realism score counts every component → `Got 0.8`
* the live `SizePortfolio` call site passes `CapacityDecay` and `SymbolLiquidityCap` → bug #5 verbatim

> One thing that message now overstates: `SizePortfolio` has a **single** declaration with optional
> parameters, not two overloads differing by argument count. The guard still bites — the mutation that
> proves it passes `null` for both configs — but the "overloads differ only by argument count" story in
> its failure text describes a shape the code no longer has.

---

## What is left, measured 2026-08-19 after the removals

`FastLoopOrchestrator` is **58,173 lines**, down from 78,144 at the start of the day. Of what remains,
`latent_modules.py` finds these — ranked by private closure, ignoring which file anything sits in:

| root | members | lines | doors | spread | instance |
|---|---|---|---|---|---|
| `RunCycle` | 436 | 20,136 | 1 | 21 partials | 38 |
| **`PublishCandidateClassification`** | **283** | **10,072** | **1** | **16 partials** | **0 fields** |
| `SaveSessionState` | 47 | 2,656 | 4 | 3 | 4 |
| `ApplyAccelerationRepairTruth` | 64 | 2,582 | 1 | 7 | 0 |
| `ApplyCriticalSurfacePrefix` | 39 | 1,879 | 2 | 3 | 0 |
| `ResolveCanonicalExecutionCandidate` | 47 | 1,549 | 8 | 4 | 0 |

**There is no dead code left.** Every zero-caller root has been removed and verified; these all have
live callers.

`RunCycle` is not a module to lift — it is the live orchestration itself, one caller because it is the
entry point.

### `PublishCandidateClassification` was the next cut — DONE, and it is now `CandidateClassificationRuntime.cs`

**One door.** `PublishCandidateClassification`, called twice — once from `StrongEdgeSummary`, once from
`FastLoopOrchestrator.cs`. **Zero instance fields referenced**, so unlike the money path it needs no
constructor parameter at all; its four instance methods touch no class state.

It is scattered across sixteen partials, the four largest holding 2,358 / 1,880 / 1,458 / 1,238 lines.
That scattering is the whole reason it was invisible: nothing named it, and no per-file survey could
see it, because it does not live in a file.

**The cost is its outbound surface: 142 distinct names, 2,176 call sites** — `ExtractBundleValue` 349
times, `SafeRuntimeToken` 262, `FirstNonNone` 220. Under C# 5 there is no `using static`, so lifting it
into a separate class means qualifying all 2,176.

So the order is the one that has now worked three times: **gather first, lift later.**

1. **Relocate the 283 members into one partial.** Zero call-site edits, zero behaviour change, one
   deploy. The class does not shrink — the gain is that a 10,072-line module stops being a thing you
   discover with an instrument and becomes a file you open. That is exactly what step 3b bought for
   the money path, and it was the precondition for step 3.
2. **Then decide the outbound 142.** Either they become a shared utility every partial qualifies
   against, or the module carries the ones only it uses. That is a separate measurement and a separate
   deploy, and it should not be guessed at now.

> Instruments: `latent_modules.py` ranks candidates, `module_profile.py` profiles one before anyone
> moves a line of it. The second exists because a count of doors hides whether they are one coherent
> entry or a scattered API, and this project has twice mistaken the second for the first.

---

## The price of lifting a module into a sibling class, measured 2026-08-19 and then reverted

`CandidateClassificationRuntime` was built end to end — 283 members, 10,072 lines, one entry point, one
constructor parameter — and it **compiled and linked**. It was reverted anyway, because the price it
charges is not the one this plan assumed, and paying it is an architectural decision rather than a
mechanical step.

### What it actually costs

| | |
|---|---|
| outbound static calls qualified | 2,174 |
| nested type references qualified | 321 |
| instance calls routed through an owner | 2 |
| **declarations that must lose `private`** | **154** |

The last row is the whole story. C# 5 has no `using static`, and a sibling class cannot see another
type's private members, so **every helper, constant, property and nested type the lifted module touches
has to be widened to `internal`** — 140 methods, 52 fields and constants, 14 properties, 13 nested
types. That is not a side effect of the extraction; under C# 5 it *is* the extraction.

### Why that is a decision and not a detail

**The suite guards some of those `private` keywords on purpose.** It asserts
`private const bool legacyHorizonEntryRetired = true;` precisely so the retired legacy entry engine
cannot be made assignable again without a code change. Relaxing that needle to survive the widening
would retire the guard along with the keyword.

Three further families break, each needing a judgement rather than a rewrite:

* **`ExtractMethodBody` anchors** spell the signature they look for, `private static string
  BuildDecisionCardTruthLine`. Widening the method makes the anchor miss, the extracted body comes back
  empty, and every ordering assertion inside it silently reads `-1`.
* **Six assertions use `"\n        private static"` as a method-body DELIMITER** — they find where a
  method ends by looking for the next `private static`. Widening any neighbour moves that boundary.
* **Order assertions across the concatenated source** (`IndexOf(A) < IndexOf(B)`) depend on file
  concatenation order, and a lift appends a new file at the end.

### The cheaper alternative, and what it gives up

A **nested** class can read the enclosing type's private members. Nesting
`CandidateClassificationRuntime` inside `FastLoopOrchestrator` costs **zero widenings**, zero nested-type
qualification, and leaves every assertion intact — while still creating a real type whose 283 members
leave the orchestrator's own member list.

What it gives up is the boundary itself: a nested class can still see everything private in its parent,
so nothing stops the dependency growing back. It is a real split of the TYPE and a weak split of the
DESIGN.

### What is banked either way

The gather is committed and deployed: the module is one file, named, and measured — one door, no
instance fields, 142 outbound names. That was the expensive discovery. **Choosing between a widened
sibling and a nested class is now a five-minute decision on top of it, not a week of archaeology.**

> Reverted rather than pushed through. The lift went green on the compiler and then spent six rounds
> chasing assertions that were right to complain; absorbing that silently would have shipped 154 lost
> `private` keywords as if they were free.

---

## CLOSED 2026-08-22 — measured, not declared

`FastLoopOrchestrator` is **38,006 lines / 837 members / 37 partials**, from 78,144 / 2,188 / 25 when
this plan opened. **There is nothing left to lift**, and that is a measurement rather than a decision
to stop.

Both instruments agree, and they ask different questions:

**File-blind (`latent_modules.py`).** Every remaining root with a private closure over 250 lines has
`spread == 1` except `RunCycle`. Spread 1 means the module is already gathered into its own file, so
relocation — the cheap operation that carried this whole plan — buys nothing. There is no scattered
module left to discover.

| root | members | lines | callers | spread | instance |
|---|---|---|---|---|---|
| `RunCycle` | 50 | 3,860 | 1 | **11** | 19 |
| `AdvanceSessionStateMachine` | 10 | 1,070 | 1 | 1 | 6 |
| `HandlePositionActive` | 7 | 926 | 1 | 1 | 3 |
| `RunSecondaryEdgeCycle` | 8 | 892 | 1 | 1 | 6 |
| `AdvanceSecondaryStateMachine` | 4 | 504 | 1 | 1 | 4 |

**Per-file (`liftability_survey.py`).** The four largest partials have fixed points that are a
fraction of their size, behind door counts that make a lifted class meaningless:

| partial | lines | liftable lines | doors |
|---|---|---|---|
| SchedulerRuntime | 5,228 | 1,259 | 37 |
| FeasibilityRiskRuntime | 4,106 | 306 | 59 |
| AccountReconciliation | 4,512 | 23 | 70 |
| OosFinalizerRuntime | 3,267 | **0** | 44 |
| Primitives | 1,451 | **0** | 110 |

`RunCycle` is the one root still scattered across eleven partials, and it is the live orchestration
itself: one caller because it is the entry point, 19 instance fields, 8 doors, 143 outbound names
across 997 call sites. Lifting it would move the class rather than split it.

**The money path is finished.** Its closure was 116 methods / 1,361 lines against a 151-member target
when this plan started; it is now **5 methods / 49 lines** against 6 members, spread over two
partials, every one static. `PublishCandidateClassification`, named above as "the next cut", no
longer exists in the orchestrator — `module_profile.py` answers "no such member".

**What the remaining 38,006 lines are.** 380 of 837 members are called from outside
`FastLoopOrchestrator` entirely — 45% of the class is public API to the rest of the product, not
internals awaiting a boundary. The rest is `RunCycle` and shared infrastructure with 37 to 110 doors
each. A class of that shape is not a class hiding modules; it is the orchestration plus its surface.

### Which leaves one open decision, unchanged and still not free

Nesting versus sibling for anything further, measured 2026-08-19 and recorded above: a **nested**
class costs zero widenings; a **sibling** costs 154 declarations losing `private`, several of which
the suite guards on purpose. Nothing on the list above is worth paying either price for, so the
decision stays parked rather than resolved. It becomes live again only if `RunCycle` is ever split,
and splitting `RunCycle` is a redesign of the control flow, not a refactor.

### The instruments almost did not survive to say this

Two of the four aborted on every invocation for three days — `money_path_closure` and
`liftability_survey` carried an absolute member floor of 1,200, and the extraction took the class to
837. They failed precisely because the work they measure succeeded. Worse, `money_path_closure.json`
is read by tools that MOVE CODE, and the stale copy on disk described a 116-method closure that no
longer existed. Fixed 2026-08-22 (`7286d83f`) with one scale-free check shared by all four, proved by
mutation. **A plan that ends "measured, nothing left" is worth exactly as much as the instrument that
measured it**, and this one had to be repaired before its own conclusion could be trusted.

---

## The price of the RunCycle redesign, measured 2026-08-27

The close-out above says `RunCycle` "is the live orchestration itself... lifting it would move the
class rather than split it". That is correct and it is not a price. Every cut this project actually
made was preceded by a survey saying what it costs; the one lift attempted without one was reverted
after six rounds. `runcycle_phases.py` asks the only question that decides whether a redesign has a
shape: **is RunCycle one thing, or several phases glued by shared state?**

**502 lines, 63 top-level phases, and the phases are barely coupled to each other.**

| | |
|---|---|
| total read-backs (locals written in one phase, read later) | **108** |
| mean per phase | **1.7** |
| phases mutating `session` | **54 of 63** |

Only six locals cross phases at all:

| local | read in N later phases |
|---|---|
| `session` | **53** |
| `client` | 17 |
| `capitalAdmitted` | 9 |
| `clientState` | 8 |
| `executionOwnerSymbol` | 7 |
| `ownerReady` | 6 |

Everything else is ≤ 4, and the dependency graph is shallow rather than chained — phases read back
from 0, 11, 14, 25 and 27, not from their immediate predecessor.

**So the diagnosis is not "atomic procedure".** It is a sequence of largely independent steps that
all mutate ONE shared object. That is a named shape with a bounded transformation: a cycle-context
carrying those six fields, with each phase becoming a method that takes it. The cross-phase state
surface is six fields, not sixty-three.

**What this does NOT establish.** That the transformation is safe — only that the state surface is
small enough to reason about. Two constraints fall straight out of the measurement:

* **Order is load-bearing.** 54 phases mutate `session`, so they cannot be reordered or parallelised;
  a split must preserve sequence exactly.
* **It is still the money path.** The rules below apply unchanged: one cut per deploy, full suite each
  time, and the account stays live throughout.

This is a survey. It says what a seam would cost. It does not say the cut is worth making — that is
an operator decision, and the honest summary for it is: *smaller than "redesign the control flow"
implies, larger than any single previous cut, and on the one function that places real orders.*

---

## The rules this work runs under

* **One cut per deploy, with the full validation suite each time.** The entire value of this work is
  that a failure can be attributed to a specific cut. Batching two cuts destroys that and saves
  nothing.
* **The account stays live throughout.** Every deploy is a ~4 minute window in which open positions
  have no exit management — twice on 2026-08-15 that window was accidental and had to be closed by
  hand. Deploy deliberately, verify, and check the book afterwards.
* **Nothing moves without the guard register.** Eleven money-path guards are mutation-proven
  (`verified-guards.md`); each cut must leave every one of them green, and `ops\mutation_check.ps1`
  makes re-proving them one command each.

  **When to RE-PROVE rather than just run them** (sharpened 2026-08-18, after step 1 of this plan):
  re-run the mutation when the cut touches the file the mutation targets, or the test itself.
  Otherwise a green suite is sufficient and re-proving is ceremony. All eleven guards live in
  `EdgeLibrary`, `EdgeLedger` and `CircuitBreakerLatch` — every one in `DecisionKernel`. Step 2 moved
  code only inside `FastLoopOrchestrator`'s partials, a different assembly, so it could not have
  changed any guard's ability to fail: neither the guarded production code nor the guarding test was
  touched.

  This distinction is the whole point of `verified-guards.md`. A project that re-proves eleven guards
  after every unrelated edit is performing the ritual the register was written to replace, and will
  stop doing it exactly when a cut finally does land on a guarded file.
* **No cut while another agent holds the repository.** A source file mapped by a second toolchain
  cannot be written, and on 2026-08-16 a probe for that condition emptied `EdgeLibrary.cs`.

## The tripwire step 3 will hit, and what the right response is

`PermanentAutonomySourceStringTests.cs` reads **`FastLoopOrchestrator.MultiEdgePoolRuntime.cs` as
text** and asserts things about it. Step 3a moved 15 methods out of that file and the suite stayed
green — that was luck, not safety. Moving 5,275 lines will trip it.

**When it does, convert the assertion; do not revert the move.** A failing source-string test after a
correct refactor looks exactly like a broken refactor, and the cheap response — put the code back —
loses the work and keeps the coupling.

**Two of these assertions are load-bearing and must survive in some form:**

* **Every `SizePortfolio(` call site must pass `CapacityDecay` and `SymbolLiquidityCap`.** The
  overloads differ by argument count alone, so dropping to the bare form compiles, runs, and sizes a
  thin symbol 250x larger. That is bug #5 verbatim (2026-07-18), which shipped with
  `edge_library.json` saying `enabled:true` and every unit test green. Which overload a call site
  binds to is a static fact; a behaviour test cannot easily see it.
* **The order-placement census** — exactly two placements in `MultiEdgePoolRuntime` (one entry, one
  exit), exactly one in `AccountReconciliation` (the reduce-only exit repair), zero everywhere else.
  This is the invariant that EdgeLibrary is the only way into a position.

**A caution about the measurement, because it nearly became a wrong conclusion here.** A regex over
that file classifies 246 of its 381 assertions (64.6%) as "asserts a pattern is PRESENT in source",
the shape this project deleted 85 tests for on 2026-08-06. That number splits by FORM, not by VALUE:
both assertions above land in it and both are exactly the kind a behaviour test cannot replace. Treat
246 as an upper bound on candidates for review, never as a count of dead weight — and read each one
before touching it. Two files in the previous pruning were misnamed; judge by content.

## What this does NOT claim

That the extraction is easy. 5,275 lines move at step 3, and the 20 remaining runtimes are 60,000
lines of code nobody has surveyed at this depth. What is established is narrower and worth exactly
what it says: **the money path has one instance dependency and no decision-carrying calls across the
boundary, so the first cut is small, testable, and reversible.**
