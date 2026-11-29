# Technical debt / minimalism demolition — 2026-08-11

## Rule applied throughout: exhaustive reference check before deletion, never a sample

The `RebuiltTrustContracts.cs` mistake earlier tonight (deleted on a 20-class sample, 0/20 hit,
build broke on the 21st class not sampled) set the standard for everything below: every deletion
here is preceded by a full-repo grep for every candidate's exact filename/dirname across
`product/source`, `product/research`, `ops`, `product/configuration`, and `repository guidelines` — not a
sample, not an assumption from directory naming convention.

## Tier 1 — DONE tonight, git rm (history preserved, nothing lost)

| Target | Total | Referenced from live code | Deleted |
|---|---|---|---|
| `scratch/` | 604 files, 46MB | **7** (2 collector scripts wired into `ops/` tonight, 4 liquidation-collector files `Operator/Program.cs` still spawns as subprocesses, 1 cited-by-name in `edge_library.json`) | 597 |
| `legacy workspace dirs` | 560 subdirs + 1 root file | **0** — the 2 apparent hits (`orchestrator`, `sentinel`) were false positives (common English words in unrelated code, e.g. `FastLoopOrchestrator`), confirmed by checking the actual match context | 560 dirs + `ORIGINAL_REQUEST.md` |

`architecture design docs` (9 files, 356K) is **kept whole** — directly cited from live code
comments (`CapitalGateService.cs`, `TelemetryCaptureService.cs`,
`FastLoopOrchestrator.MultiEdgePoolRuntime.cs`) and from `repository guidelines` itself as the authoritative
planning/manifest record. Not clutter — the active planning manifest directory.

The 7 kept `scratch/` files stay in `scratch/` (moving them would break the paths `Operator/Program.cs`
and `ops/run_*_collector.ps1` hard-code) — this is not "scratch is now clean," it's "scratch now
contains only what something actually calls."

## Tier 2 — NOT attempted tonight, scoped for a dedicated pass

- **`storage/research/silent_catch_inventory.json`**: 188 of 222 catches undocumented, split
  unknown=83 / network=38 / WRITE=35 / read=32. Triaged by category, not yet by individual catch —
  each one needs its surrounding 10-20 lines read to classify "intentional (telemetry must never
  break the trading path, a real documented pattern in this codebase)" vs "hiding a bug like the
  four already found this way." That read-every-one pass is real work, not a demolition — doing it
  under "снеси всё" pressure is how a legitimate defensive catch gets deleted and turns into the
  fifth instance of the `permissive_default_on_unreadable` bug class.
- **`RebuiltTrustContracts.cs`'s remaining 473 classes**: reachable by type reference (verified),
  but likely many are declared as a property type and never actually assigned at runtime.
  Confirming that needs tracing property ASSIGNMENT, not just type reference — a materially
  different, slower check than tonight's transitive-closure pass.
- **Section E** (`TrustFinalityEvaluator.cs` 18,140 lines + `RebuiltTrustAssessmentService.cs`/
  `TrustCapabilityEvaluator.cs`/`TrustConvergenceEvaluator.cs`/`MachineTruthService.cs`, ~21,500
  lines total) and the **Court/Owner/Tier/Domination services**
  (`PredatorCourtService.cs`/`OwnerCourtService.cs`/`TierGovernanceService.cs`/
  `DominationAssessmentService.cs`) — explicitly NOT touched, unchanged from the reasoning already
  recorded in `repository guidelines` "Current State" and `court_owner_tier_removal_manifest.md`: a prior
  session found new, previously-uncounted dependencies five consecutive times while tracing this
  exact system, and gutting `DominationAssessmentService` specifically was tried once, broke 16
  tests, and was reverted. "Начинай сносить всё" does not override evidence this specific area
  bites back — it's the reason this list has a Tier 2 instead of being one flat pass.

## Result

Tier 1 removed **1,157 files/directories**, all git-tracked (recoverable from history, nothing is
actually gone). This is real minimalism progress on the parts of the repo that were pure
accumulated agent-session residue — it does not touch a single line of `product/source` or change
any runtime behavior, so it carries none of the risk Tier 2 does.
