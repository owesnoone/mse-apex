using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ValidationSuite
{
    // WHAT A NESTED CLASS GIVES UP, AND WHAT THIS BUYS BACK.
    //
    // Fourteen runtimes have been lifted out of FastLoopOrchestrator's member list. Thirteen are
    // NESTED, which is why each cost one widening instead of a hundred and fifty: a nested type
    // resolves names through its enclosing type, so nothing they call needed qualifying.
    //
    // The price is that the boundary is a convention, not a compiler rule. A nested class can still
    // read everything private in its parent, so a future edit can reach back for one more thing, and
    // then another, and the module quietly stops being one. Nothing would fail. Nothing would say so.
    //
    // So every boundary is pinned as a set of names. These lists are not documentation of what the
    // runtimes happen to use -- they are the statement that this is ALL they may use. EIGHT OF THE
    // FOURTEEN REACH BACK FOR NOTHING AT ALL: they were pure functions of their arguments the whole
    // time and the class held them out of habit.
    internal static partial class Program
    {
        private sealed class RuntimeBoundary
        {
            public RuntimeBoundary(string file, string prefix, string what, params string[] allowed)
            {
                this.File = file;
                this.Prefix = prefix;
                this.What = what;
                this.Allowed = allowed;
            }

            public string File { get; private set; }
            public string Prefix { get; private set; }
            public string What { get; private set; }
            public string[] Allowed { get; private set; }
        }

        // Measured 2026-08-20, immediately after each lift. The threshold for lifting at all was FOUR
        // owner dependencies: a module needing eleven is not a module, it is stateful orchestration
        // wearing a class name, and two candidates were measured and deliberately left inline.
        private static readonly RuntimeBoundary[] LiftedRuntimeBoundaries = new[]
        {
            // The money path. A sibling class, not nested -- it predates the nested recipe -- so it
            // names its parent explicitly. CeilToStep is not decoration: it sets the QUANTITY of real
            // entry and exit orders under realMoneyMode.
            new RuntimeBoundary("EdgeLibraryDecisionRuntime.cs", "FastLoopOrchestrator",
                "FastLoopOrchestrator", "CeilToStep", "SafeText"),

            new RuntimeBoundary("CandidateClassificationRuntime.cs", "this.owner",
                "its owning orchestrator", "ApplySharedEntryEvaluation", "SaveSessionState", "store"),
            new RuntimeBoundary("ApplyReadyButNotExecutingEndgameTruthRuntime.cs", "this.owner",
                "its owning orchestrator", "BuildAutoTestnetProofBudgetBundle",
                "BuildExactTestnetOrderBlockerForReady", "TrySubmitAdditionalParallelSlots",
                "TrySubmitReadyTestnetOrder"),
            new RuntimeBoundary("ApplyAccountWideExchangePositionReconciliationRuntime.cs", "this.owner",
                "its owning orchestrator", "ApplyAccountWideExchangeOpenOrderBlocker",
                "ApplyAccountWideExchangePositionBlocker"),
            new RuntimeBoundary("ReconcileExchangeOrderAndProofStateRuntime.cs", "this.owner",
                "its owning orchestrator", "EmitTradeOpen"),

            // Eight that reach back for nothing. An empty list is the strongest statement this file can
            // make about a runtime, and the easiest to break by accident.
            new RuntimeBoundary("AppendEconomicLedgerRuntime.cs", "this.owner", "its owning orchestrator"),
            new RuntimeBoundary("ApplyCriticalSurfacePrefixRuntime.cs", "this.owner", "its owning orchestrator"),
            new RuntimeBoundary("BuildExactCandidateBlockerRuntime.cs", "this.owner", "its owning orchestrator"),
            new RuntimeBoundary("BuildExecutionTruthDtoFromSessionRuntime.cs", "this.owner", "its owning orchestrator"),
            new RuntimeBoundary("BuildPreSubmitEconomicBlockerRuntime.cs", "this.owner", "its owning orchestrator"),
            new RuntimeBoundary("RefreshAccountWideExchangeTruthBeforeFinalProjectionRuntime.cs", "this.owner", "its owning orchestrator"),
            new RuntimeBoundary("ResolveCanonicalExecutionCandidateRuntime.cs", "this.owner", "its owning orchestrator"),
            new RuntimeBoundary("TryApplyKnownApexOpenPositionContractStaticRuntime.cs", "this.owner", "its owning orchestrator"),
            new RuntimeBoundary("UpdateMakerRouteProofCollectorBeforeSaveRuntime.cs", "this.owner", "its owning orchestrator"),
        };

        private static void AssertRuntimeBoundary(Composition composition, RuntimeBoundary b)
        {
            string path = Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", b.File);
            Assert(File.Exists(path), b.File + " must exist; the lifted runtime is where this boundary lives.");

            // Comments are stripped first. A doc comment naming the parent type is prose, not a
            // dependency, and counting it would make the guard fire on someone explaining the design.
            string src = StripFullLineComments(CachedReadAllText(path));

            var found = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(src, Regex.Escape(b.Prefix) + @"\.([A-Za-z_]\w*)"))
            {
                found.Add(m.Groups[1].Value);
            }

            var allowedSet = new SortedSet<string>(b.Allowed, StringComparer.Ordinal);
            var extra = found.Where(f => !allowedSet.Contains(f)).ToArray();
            var missing = allowedSet.Where(a => !found.Contains(a)).ToArray();

            Assert(extra.Length == 0,
                b.File + " reaches back into " + b.What + " for something new: " + string.Join(", ", extra)
                + ". That is the boundary moving. A nested runtime can read everything private in its parent, "
                + "so nothing in the compiler stops this -- which is exactly why the surface is pinned here. "
                + "If the new dependency is right, add it to the table in RuntimeBoundaryTests.cs and say why "
                + "in the commit; if it is not, the runtime should be given what it needs through its "
                + "constructor instead of reaching for it.");

            Assert(missing.Length == 0,
                b.File + " no longer uses " + string.Join(", ", missing) + ", so this pin is stale and is "
                + "now guarding a boundary wider than the real one. Shrink the list -- a dependency that "
                + "went away should be recorded as gone, not left as permission to bring it back.");
        }

        // The money path's own instance state, pinned separately because it is the number the whole
        // extraction turned on: ONE constructor parameter. A second would mean the seam measured on
        // 2026-08-18 has moved and the survey needs re-running before anyone accepts the change.
        private static void AssertMoneyPathHasOneDependency(Composition composition)
        {
            string path = Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient",
                "EdgeLibraryDecisionRuntime.cs");
            string src = StripFullLineComments(CachedReadAllText(path));

            var fields = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(src, @"this\.([a-z]\w*)"))
            {
                fields.Add(m.Groups[1].Value);
            }

            Assert(fields.Count == 1 && fields.Contains("store"),
                "EdgeLibraryDecisionRuntime must hold exactly one piece of state, the store. Found: "
                + (fields.Count == 0 ? "(none)" : string.Join(", ", fields))
                + ". One constructor parameter is what made this class liftable at all, and it is the "
                + "claim the extraction survey rests on -- if it has grown, re-run the survey before "
                + "trusting anything the plan says about the seam.");
        }

        // EVERY LIFTED RUNTIME MUST BE IN THE TABLE, AND THE SUITE CHECKS THAT TOO.
        //
        // This already earned its keep: written for six runtimes, it failed on the very next batch with
        // "There are 14 lifted runtimes on disk and 6 pinned above" and named the eight. A table that
        // must be remembered is a table that will be forgotten -- and forgotten in the silent direction,
        // because an unpinned runtime breaks nothing at all.
        private static void AssertEveryLiftedRuntimeIsPinned(Composition composition)
        {
            string dir = Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient");
            var onDisk = Directory.GetFiles(dir, "*Runtime.cs")
                .Select(Path.GetFileName)
                .Where(n => !n.StartsWith("FastLoopOrchestrator.", StringComparison.Ordinal))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var pinned = new SortedSet<string>(LiftedRuntimeBoundaries.Select(b => b.File),
                StringComparer.OrdinalIgnoreCase);
            var unpinned = onDisk.Where(n => !pinned.Contains(n)).ToArray();

            Assert(unpinned.Length == 0,
                "Lifted runtimes with no pinned boundary: " + string.Join(", ", unpinned)
                + ". A runtime that is lifted and not pinned is a boundary nobody is watching, and it "
                + "fails silently -- the class compiles, the suite is green, and the dependency grows "
                + "back unobserved. Add it to LiftedRuntimeBoundaries with its measured owner surface, "
                + "or say in the commit why it does not need one.");

            var stale = pinned.Where(p => !onDisk.Contains(p, StringComparer.OrdinalIgnoreCase)).ToArray();
            Assert(stale.Length == 0,
                "Pinned boundaries for runtimes that no longer exist: " + string.Join(", ", stale)
                + ". Remove them; a pin with no subject reads as coverage and is not.");
        }

        private static void TestRuntimeBoundaryTZBatch(Composition composition)
        {
            foreach (RuntimeBoundary b in LiftedRuntimeBoundaries)
            {
                AssertRuntimeBoundary(composition, b);
            }

            AssertMoneyPathHasOneDependency(composition);
            AssertEveryLiftedRuntimeIsPinned(composition);
        }
    }
}
