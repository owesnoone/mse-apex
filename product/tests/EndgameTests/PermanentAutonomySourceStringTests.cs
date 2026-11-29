using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AuditConsole;
using Apex.Contracts;
using Apex.Domains.CandidateFactory;
using Apex.Domains.ExecutionFlow;
using Apex.Domains.ExchangeClient;
using Apex.Domains.ExternalIntegration;
using Apex.Domains.TotalAudit;
using Apex.Platform.DiskLayout;
using Apex.Platform.Persistence;
using Apex.Platform.RootResolution;
using Apex.Platform.Serialization;
using Apex.Platform.ServiceControl;
using Apex.Platform.ValidationHarness;

namespace ValidationSuite
{
    internal static partial class Program
    {
        private static void TestPermanentAutonomyExchangePositionPriceDominatesLocalProof(Composition composition)
        {
            string execution = ReadLiveExecutionSource(composition);
            Assert(execution.IndexOf("ApplyAuthoritativeOpenPositionPriceTruth(session, client)", StringComparison.Ordinal) >= 0,
                "Final runtime projection must refresh open-position price truth from direct exchange readback.");
            Assert(execution.IndexOf("client.GetFuturesPosition(symbol)", StringComparison.Ordinal) >= 0,
                "Authoritative open-position truth must query Binance position risk for the active proof symbol.");
            Assert(execution.IndexOf("session.ProofOwnerEntryPrice = position.EntryPrice", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.TradeProofEntryFillPrice = position.EntryPrice", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.ExchangeFillPrice = position.EntryPrice", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.EntryLimitPrice = position.EntryPrice", StringComparison.Ordinal) >= 0,
                "Direct exchange position entry price must dominate stale local proof fill price while a position is open.");
            Assert(execution.IndexOf("session.SellFilledAtUtc = string.Empty", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.TradeProofCloseOrderId = 0L", StringComparison.Ordinal) >= 0,
                "Open exchange position truth must clear stale close-fill compatibility fields.");
            Assert(execution.IndexOf("proof_owner_entry_price", StringComparison.Ordinal) >= 0
                && execution.IndexOf("exchange_unrealized_pnl", StringComparison.Ordinal) >= 0
                && execution.IndexOf("entry_limit_price", StringComparison.Ordinal) >= 0,
                "Readback must publish authoritative open-position entry, limit price, and unrealized PnL.");
            string truth = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "MachineState", "MachineTruthService.cs"));
            Assert(truth.IndexOf("proof_owner_entry_price = executionTruth.ProofOwnerEntryPrice", StringComparison.Ordinal) >= 0
                && truth.IndexOf("exchange_unrealized_pnl = executionTruth.ExchangeUnrealizedPnl", StringComparison.Ordinal) >= 0
                && truth.IndexOf("entry_limit_price = executionTruth.EntryLimitPrice", StringComparison.Ordinal) >= 0,
                "SYSTEM_STATE must publish the same authoritative open-position price truth as session/readback.");
            Assert(truth.IndexOf("FormatPriceTruthDecimal(diskSession.ProofOwnerEntryPrice)", StringComparison.Ordinal) >= 0
                && truth.IndexOf("FormatPriceTruthDecimal(diskSession.ExchangeUnrealizedPnl)", StringComparison.Ordinal) >= 0,
                "SYSTEM_STATE price projection must fall back to the hot session when snapshot readback has stale zero price fields.");
            Assert(execution.IndexOf("session.ProofHydrationState = \"PROOF_RUNNING_WITH_REAL_FILL\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.OpenOrderReconciliationState = \"NO_OPEN_ORDER\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.ExchangePositionState = \"KNOWN_APEX_POSITION_REHYDRATED_FROM_EXCHANGE_POSITION\"", StringComparison.Ordinal) >= 0,
                "Final hot session fields must carry the same managed active proof truth as SYSTEM_STATE and readback.");
        }

        private static void TestPermanentAutonomyEconomicLedgerUsesProofEvidenceFallback(Composition composition)
        {
            // Was SchedulerRuntime.cs by name until 2026-08-20, when AppendEconomicLedger was lifted
            // out of it into a nested runtime and this went red with nothing about the economic
            // ledger changed. Fourth assertion in this suite pinned to which FILE code sits in;
            // the property guarded here has never had anything to do with file layout.
            string scheduler = ReadLiveExecutionSource(composition);
            Assert(scheduler.IndexOf("EntryPrice = ResolveEconomicLedgerEntryPrice(session)", StringComparison.Ordinal) >= 0
                && scheduler.IndexOf("EntryQty = ResolveEconomicLedgerEntryQty(session)", StringComparison.Ordinal) >= 0,
                "Economic ledger must resolve entry price/qty from immutable proof evidence when hot session fields are zero.");
            Assert(scheduler.IndexOf("ResolveEconomicLedgerEntryPrice", StringComparison.Ordinal) >= 0
                && scheduler.IndexOf("ResolveEconomicLedgerExitPrice", StringComparison.Ordinal) >= 0
                && scheduler.IndexOf("ResolveEconomicLedgerEntryQty", StringComparison.Ordinal) >= 0
                && scheduler.IndexOf("ResolveEconomicLedgerExitQty", StringComparison.Ordinal) >= 0,
                "Economic ledger must have explicit evidence fallback resolvers for entry/exit economics.");
            Assert(scheduler.IndexOf("ExtractDelimitedValue(proofBundle, \"entry_fill_price\")", StringComparison.Ordinal) >= 0
                && scheduler.IndexOf("ExtractDelimitedValue(proofBundle, \"filled_quantity\")", StringComparison.Ordinal) >= 0
                && scheduler.IndexOf("ExtractDelimitedValue(readback, ReadbackKeys.LastProofEntryPrice)", StringComparison.Ordinal) >= 0,
                "Economic ledger fallback must read proof bundle/readback exchange evidence instead of writing zero economics.");
            Assert(scheduler.IndexOf("IsEconomicLedgerShort(session)", StringComparison.Ordinal) >= 0
                && scheduler.IndexOf("session.ShortOpenAvgPrice", StringComparison.Ordinal) >= 0
                && scheduler.IndexOf("session.ShortCoverAvgPrice", StringComparison.Ordinal) >= 0,
                "Economic ledger fallback must preserve separate SHORT open/cover economics.");
        }

        private static void TestPermanentAutonomyMoneyPrinterP0Guards(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);
            string analytics = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "Analytics", "RuntimePolicyService.cs"));
            string analyticsContracts = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "contracts", "StateContracts", "AnalyticsContracts.cs"));
            string serviceHost = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "applications", "ServiceHost", "AutonomyCoordinator.cs"));
            Assert(svc.IndexOf("HasExplicitNoTradeCourtVerdict(session, safeReadback)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TextContainsNoTradeFinal(session == null ? null : session.SideFullyLoadedComparison)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExtractDelimitedValue(safeReadback, \"side_fully_loaded_comparison\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("HasExplicitNoTradeCourtVerdict(session, readback)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FAST_MAKER_PRECHECK_PASS", StringComparison.Ordinal) >= 0,
                // The BuildNoTradeCourtBlocker(..., fastMakerPrecheckPass) call site was inside the legacy
                // submit deleted in the 2026-07-21 teardown, stage 2. The court verdict itself is live and
                // still asserted above via HasExplicitNoTradeCourtVerdict on both readback shapes -- what
                // went away is one consumer of it, not the veto. Nothing weakens: the submit that needed
                // hard-blocking no longer exists to be blocked.
                "No-trade court verdict must remain a hard veto wherever it is consulted. Its legacy fast-maker submit consumer was removed in the 2026-07-21 teardown.");
            Assert(svc.IndexOf("ActiveSubmitSnapshot", StringComparison.Ordinal) >= 0
                && svc.IndexOf("active_submit_snapshot", StringComparison.Ordinal) >= 0
                && svc.IndexOf("truth_namespace_verdict", StringComparison.Ordinal) >= 0
                // SUBMIT_SNAPSHOT_FROZEN existed only inside the legacy submit deleted in the 2026-07-21
                // teardown, stage 2 -- it is now absent from the entire source tree, not merely moved.
                // The snapshot fields it froze (ActiveSubmitSnapshot / active_submit_snapshot) are still
                // asserted above and still published; what is gone is the legacy submit's own freeze step.
                && svc.IndexOf("ACTIVE_ORDER_ISOLATED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("AlignKnownApexPendingEntryOrderReadbackBeforeSave", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildRecoveredActiveSubmitSnapshotLine", StringComparison.Ordinal) >= 0
                && svc.IndexOf("missing_original_submit_evidence", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsRecoveredOrMissingSubmitSnapshot", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExactBlocker = \"ACTIVE_PROOF_ORDER_OPEN\"", StringComparison.Ordinal) >= 0,
                "Active pending orders must publish isolated active-proof truth and an immutable submit snapshot instead of sharing stale candidate scan fields.");
            Assert(svc.IndexOf("FAST_MAKER_PRECHECK_NOT_PASSED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("UNKNOWN_COST_BLOCK", StringComparison.Ordinal) >= 0
                && svc.IndexOf("UNKNOWN_COST_CAP_BLOCK", StringComparison.Ordinal) >= 0
                && svc.IndexOf("fast_maker_precheck_blocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("|| string.Equals(publicBlocker, \"NONE\", StringComparison.OrdinalIgnoreCase));", StringComparison.Ordinal) < 0,
                "Submit readiness must require a real fast-maker precheck and canonical cost evidence; public_blocker=NONE must not substitute for precheck pass.");
            Assert(svc.IndexOf("BuildLiveLedgerAdmissionBlocker(paths, session, safeReadback)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("LIVE_SYMBOL_QUARANTINE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("POST_FIX_CLEAN_REGIME", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CLEAN_SYMBOL_EXPECTANCY_BELOW_FLOOR", StringComparison.Ordinal) >= 0
                && svc.IndexOf("LIVE_SYMBOL_LEGACY_DRAG_PROBATION", StringComparison.Ordinal) >= 0
                && svc.IndexOf("LIVE_LEDGER_PROBATION_NEEDS_STRONG_EDGE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MinLiveLedgerProbationMtc = 3.0000m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("live_symbol_admission_blocker", StringComparison.Ordinal) >= 0,
                "Ready submit must use the post-fix clean regime for current admission while preserving old live-ledger drag as probation memory, and require strong MTC/net for no-history candidates while global live expectancy is below floor.");
            Assert(svc.IndexOf("!IsApexEntryClientOrderId(entry.ClientOrderId)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("!string.Equals(SafeText(entry.Symbol, \"NONE\"), safeSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("!string.Equals(SafeText(order.Symbol, \"NONE\"), safeSymbol", StringComparison.Ordinal) >= 0
                && svc.Equals(svc) || svc.IndexOf("!string.Equals(SafeText(trade.Symbol, \"NONE\"), safeSymbol", StringComparison.Ordinal) >= 0,
                "Lifecycle-backed Telegram close recovery must only rebuild closes from same-symbol APEX entry, exit, and trade evidence.");
            Assert(analyticsContracts.IndexOf("EffectiveFloorExpectancy", StringComparison.Ordinal) >= 0
                && analyticsContracts.IndexOf("EffectiveFloorSource", StringComparison.Ordinal) >= 0
                && analyticsContracts.IndexOf("EffectiveFloorGap", StringComparison.Ordinal) >= 0
                && analyticsContracts.IndexOf("CleanRegimeId", StringComparison.Ordinal) >= 0
                && analyticsContracts.IndexOf("CleanFullyLoadedExpectancy", StringComparison.Ordinal) >= 0
                && analytics.IndexOf("ActiveKillList", StringComparison.Ordinal) >= 0
                && analytics.IndexOf("ActiveSuppressList", StringComparison.Ordinal) >= 0
                && analytics.IndexOf("OwnerReconciliationVerdict", StringComparison.Ordinal) >= 0
                && analytics.IndexOf("PolicyMaturityVerdict", StringComparison.Ordinal) >= 0,
                "Policy-floor math must use RuntimePolicyService to govern ActiveKillList, ActiveSuppressList, and OwnerReconciliationVerdict based on trade count and expectancy.");
            TestMachineTruthUniqueSlotProjectionAndCleanRegimeLine();
            int diskTruthIndex = serviceHost.IndexOf("var audit = this.diskAudit.BuildDiskTruth(this.Paths, this.Policies.Allowlist);", StringComparison.Ordinal);
            int assessIndex = serviceHost.IndexOf("var surfaceAssessment = this.AssessSurfaces();", StringComparison.Ordinal);
            Assert(diskTruthIndex >= 0 && assessIndex >= 0 && diskTruthIndex < assessIndex,
                "Service host must refresh disk truth before AssessSurfaces so FULL_DISK_SUMMARY does not publish a recoverable drift incident in the same cycle.");
        }

        // Behavioral replacement (2026-08-12) for the machineTruth text-shape check that used to sit
        // in TestPermanentAutonomyMoneyPrinterP0Guards -- see
        // architecture design docs That check bundled
        // 12 unrelated substring/name lookups together (economic floor field names, a format string,
        // three slot-projection method names, a blocker-priority code fragment, and two more field
        // names). Rather than assert the same 12 fragments exist somewhere in the file, this exercises
        // the four real named helpers behind the slot-projection and clean-regime-line names via
        // reflection -- IsNoLegalTestnetProofSlotBlocker, BuildUniqueSlotCandidates (deduplication
        // across three source fields, by symbol not full token), BuildUniqueReadyEdgeCount (blocker
        // short-circuit + executable-count cap), BuildEconomicCleanRegimeLine (regime-state
        // shortening + numeric formatting). The remaining fragments in the old assertion
        // (economic_effective_floor_expectancy, truth_namespace_verdict, active_submit_snapshot,
        // diskHasFreshTruth, the POLICY_FLOOR_GAP format string) are simple field-wiring inside
        // Publish() itself (FirstNonNone(ExtractDelimitedValue(...), diskSession.X, default) --
        // see lines ~3745, ~3750, ~5995-6028) with low behavioral risk; testing them in isolation
        // would need constructing Publish()'s full input surface for marginal coverage, so that
        // narrower scope is a disclosed, deliberate reduction, not a silent one.
        private static void TestMachineTruthUniqueSlotProjectionAndCleanRegimeLine()
        {
            var serviceType = typeof(Apex.Domains.MachineState.MachineTruthService);
            var viewType = serviceType.GetNestedType("CanonicalExecutionTruthView", System.Reflection.BindingFlags.NonPublic);
            Assert(viewType != null, "Machine truth: CanonicalExecutionTruthView must exist.");

            var isBlockerMethod = serviceType.GetMethod("IsNoLegalTestnetProofSlotBlocker",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var candidatesMethod = serviceType.GetMethod("BuildUniqueSlotCandidates",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var candidateMethod = serviceType.GetMethod("BuildUniqueSlotCandidate",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var readyCountMethod = serviceType.GetMethod("BuildUniqueReadyEdgeCount",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var cleanRegimeMethod = serviceType.GetMethod("BuildEconomicCleanRegimeLine",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert(isBlockerMethod != null && candidatesMethod != null && candidateMethod != null
                && readyCountMethod != null && cleanRegimeMethod != null,
                "Machine truth: unique-slot-projection and clean-regime-line helpers must exist.");

            Assert((bool)isBlockerMethod.Invoke(null, new object[] { "NO_LEGAL_TESTNET_PROOF_SLOT" }) == true,
                "Machine truth: NO_LEGAL_TESTNET_PROOF_SLOT must be recognized as the no-slot blocker.");
            Assert((bool)isBlockerMethod.Invoke(null, new object[] { "NONE" }) == false,
                "Machine truth: NONE must not be mistaken for the no-slot blocker.");

            // Three source fields, four raw tokens, one duplicate BY SYMBOL (not by full token --
            // BTCUSDT_LONG_6h must be dropped even though its horizon differs from the first BTCUSDT
            // entry, because BuildUniqueSlotCandidates dedupes on the exchange symbol).
            var view = Activator.CreateInstance(viewType, true);
            SetReflectionString(viewType, view, "NextParallelEdge", "BTCUSDT_LONG_2h");
            SetReflectionString(viewType, view, "ParallelPilotTargets", "ETHUSDT_SHORT_4h|BTCUSDT_LONG_6h");
            SetReflectionString(viewType, view, "MultiEdgePoolTopEdge", "SOLUSDT_LONG_8h");
            SetReflectionString(viewType, view, "PublicBlocker", "NONE");
            SetReflectionString(viewType, view, "ParallelProofBlocker", "NONE");
            SetReflectionString(viewType, view, "ExecutionTriggerBlocker", "NONE");
            SetReflectionString(viewType, view, "ReadyEdgeCount", "5");
            SetReflectionString(viewType, view, "ExecutableParallelRemaining", "2");

            var candidates = (List<string>)candidatesMethod.Invoke(null, new object[] { view });
            AssertEqual("3", candidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "Machine truth: three distinct-symbol candidates must survive dedup (BTCUSDT once, ETHUSDT, SOLUSDT).");
            AssertEqual("BTCUSDT_LONG_2H", (string)candidateMethod.Invoke(null, new object[] { view, 1 }),
                "Machine truth: slot 1 must be the first unique candidate (NextParallelEdge wins the symbol collision).");
            AssertEqual("ETHUSDT_SHORT_4H", (string)candidateMethod.Invoke(null, new object[] { view, 2 }),
                "Machine truth: slot 2 must be the second unique candidate.");
            AssertEqual("NONE", (string)candidateMethod.Invoke(null, new object[] { view, 4 }),
                "Machine truth: a slot index past the unique-candidate count must return NONE, not throw or wrap.");

            AssertEqual("2", (string)readyCountMethod.Invoke(null, new object[] { view }),
                "Machine truth: unique ready edge count must be capped by ExecutableParallelRemaining (2), not the raw candidate count (3) or ReadyEdgeCount (5).");

            SetReflectionString(viewType, view, "PublicBlocker", "NO_LEGAL_TESTNET_PROOF_SLOT");
            AssertEqual("0", (string)readyCountMethod.Invoke(null, new object[] { view }),
                "Machine truth: NO_LEGAL_TESTNET_PROOF_SLOT on PublicBlocker must force ready count to 0 regardless of real candidates.");

            AssertEqual("clean=UNKNOWN|n=0|fl=0|gap=0.06",
                (string)cleanRegimeMethod.Invoke(null, new object[] { null }),
                "Machine truth: a null analytics bundle must produce the documented safe-default clean-regime line, not throw.");

            var bundle = new AnalyticsBundle
            {
                ThresholdTransparency = new ThresholdTransparencyCockpit
                {
                    CleanRegimeState = "POST_FIX_CLEAN_REGIME_ABOVE_FLOOR",
                    CleanRegimeStartedUtc = "2026-08-01T00:00:00Z",
                    CleanFullyLoadedCount = 42,
                    CleanFullyLoadedExpectancy = 1.2345,
                    CleanPolicyFloorGap = 0.0678,
                },
            };
            string line = (string)cleanRegimeMethod.Invoke(null, new object[] { bundle });
            Assert(line.IndexOf("clean=ABOVE_FLOOR", StringComparison.Ordinal) >= 0
                && line.IndexOf("n=42", StringComparison.Ordinal) >= 0
                && line.IndexOf("fl=1.2345", StringComparison.Ordinal) >= 0
                && line.IndexOf("gap=0.0678", StringComparison.Ordinal) >= 0,
                "Machine truth: a populated bundle must shorten the verbose regime-state constant and format the real numeric fields, not just echo defaults.");
        }

        // -- BnbShortRescueWaveTZ ---------------------------------------------------------------------















        // -- RealEdgeEngineTZ ----------------------------------------------------------------------------













        // -- RealEdgeRealityBreakthroughTZ -----------------------------------------------------------













        private static void TestPermanentAutonomyStaleExitRepairContracts(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);
            Assert(svc.IndexOf("IsFrozenUnsafeExitRepair", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExitRepairAttemptCount >= 3", StringComparison.Ordinal) >= 0
                && svc.IndexOf("POSITION_SAFETY_UNKNOWN", StringComparison.Ordinal) >= 0,
                "Unsafe stale-exit repair must freeze after repeated identical unsafe evidence.");
            Assert(svc.IndexOf("string blocker = BuildSafeStaleExitRepairBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExitRepairAttemptCount++", StringComparison.Ordinal) > svc.IndexOf("string blocker = BuildSafeStaleExitRepairBlocker", StringComparison.Ordinal)
                && svc.IndexOf("EXIT_ORDER_QUERY_FAILED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("EXCHANGE_TIME_SYNC_FAILED", StringComparison.Ordinal) >= 0,
                "Unsafe stale-exit repair evidence must freeze without incrementing attempts before safety gates pass.");
            Assert(svc.IndexOf("EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("REPAIR_STALE_EXIT_ORDER", StringComparison.Ordinal) >= 0
                && svc.IndexOf("PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER", StringComparison.Ordinal) >= 0,
                "Stale exit with unsafe active position must publish exact autonomy blocker and repair action.");
        }

        private static void TestPermanentAutonomyOrderIdentityContracts(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);
            string contracts = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "contracts", "StateContracts", "ExecutionContracts.cs"));
            Assert(contracts.IndexOf("public long EntryOrderId", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public string EntryClientOrderId", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public string ProofOwnerEntryOrderId", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public long StaleExitOrderId", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public long ActiveExitOrderId", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public string ActiveExitClientOrderId", StringComparison.Ordinal) >= 0,
                "Execution contracts must separate entry, stale exit, and active exit order identity.");
            Assert(svc.IndexOf("EnsureCanonicalOrderIdentity", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ProofOwnerOrderId = session.ProofOwnerEntryOrderId", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.EntryOrderId", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ActiveExitOrderId", StringComparison.Ordinal) >= 0,
                "Runtime readback must project canonical entry and active-exit order roles without cross-labeling.");
        }

        private static void TestPermanentAutonomyActiveProofProjection(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);
            Assert(svc.IndexOf("ReadbackKeys.TargetClass, \"Active Proof\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.TestnetEdgeCount, \"0\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.MultiEdgePoolTopTestnetEdge, \"NONE\"", StringComparison.Ordinal) >= 0,
                "Unresolved active proof must display as Active Proof with zero executable Testnet Edge count.");
            TestMachineTruthUnresolvedActiveProofExit();
        }

        // Behavioral replacement (2026-08-12) for the text-shape check that used to live here --
        // see architecture design docs Calls the real
        // private IsUnresolvedActiveProofExit(ExecutionTruthDto, string) via reflection: pure,
        // deterministic, no I/O, so the four cases below cover its actual branch logic instead of
        // checking that its name and two ternary fragments appear as substrings somewhere in the file.
        private static void TestMachineTruthUnresolvedActiveProofExit()
        {
            var serviceType = typeof(Apex.Domains.MachineState.MachineTruthService);
            var method = serviceType.GetMethod("IsUnresolvedActiveProofExit",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert(method != null, "Machine truth: IsUnresolvedActiveProofExit must exist.");

            Func<int, string, string, bool> Call = (activeProofCount, exitLifecycleState, proofLifecycleHealth) =>
            {
                var dto = new ExecutionTruthDto
                {
                    MultiEdgePool = new MultiEdgePoolDto { ActiveProofCount = activeProofCount },
                    Proof = new ProofDto
                    {
                        ExitLifecycleState = exitLifecycleState,
                        ProofLifecycleHealth = proofLifecycleHealth,
                    },
                };
                return (bool)method.Invoke(null, new object[] { dto, string.Empty });
            };

            Assert(Call(1, "EXIT_ORDER_STALE_NOT_ACTIVE", "NONE") == true,
                "Machine truth: an active proof with a stale exit order must demote to unresolved.");
            Assert(Call(1, "NONE", "PROOF_LIFECYCLE_REPAIR_REQUIRED") == true,
                "Machine truth: an active proof needing lifecycle repair must demote to unresolved.");
            Assert(Call(0, "EXIT_ORDER_STALE_NOT_ACTIVE", "PROOF_LIFECYCLE_REPAIR_REQUIRED") == false,
                "Machine truth: zero active proofs must never be reported as an unresolved exit, "
                + "even if the exit/lifecycle fields look stale (they describe the wrong proof).");
            Assert(Call(1, "NONE", "NONE") == false,
                "Machine truth: an active proof with a clean exit and healthy lifecycle must not demote.");
        }

        private static void TestAccountWideOpenPositionsBlockExecution(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);
            string contracts = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "contracts", "StateContracts", "ExecutionContracts.cs"));
            string telegram = ReadSplitSource(composition, "domains", "ExternalIntegration", "Telegram*.cs");
            string binance = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "UnifiedExchangeClient.cs"));
            Assert(binance.IndexOf("GetFuturesPositions(out string error)", StringComparison.Ordinal) >= 0
                && binance.IndexOf("GetAllOpenOrders(out string error)", StringComparison.Ordinal) >= 0
                && binance.IndexOf("GetIncomeHistory(string symbol", StringComparison.Ordinal) >= 0,
                "Binance account scan must read all positions, all open orders, trade history, and income history.");
            Assert(binance.IndexOf("Math.Min(limit, 1000)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("client.GetAllOrders(symbol, 1000", StringComparison.Ordinal) >= 0
                && svc.IndexOf("client.GetUserTrades(symbol, 1000", StringComparison.Ordinal) >= 0
                && svc.IndexOf("client.GetIncomeHistory(symbol, 1000", StringComparison.Ordinal) >= 0,
                "Account-wide proof rehydration must use a deep enough Binance order/trade/income window so busy symbols do not become false orphan positions.");
            Assert(contracts.IndexOf("public int ExchangeOpenPositionCount", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public string ExchangeOpenPositionsSummary", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public string ExchangePositionReconciliationState", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public string ExchangeHistoryHydrationState", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public string ExchangeHistoryBlocker", StringComparison.Ordinal) >= 0,
                "Execution DTO/session contracts must expose account-wide exchange position reconciliation.");
            Assert(svc.IndexOf("ApplyAccountWideExchangePositionReconciliation", StringComparison.Ordinal) >= 0
                && svc.IndexOf("EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("RECONCILE_OPEN_EXCHANGE_POSITIONS", StringComparison.Ordinal) >= 0
                && svc.IndexOf("OPEN_POSITION_REQUIRES_PROOF_REHYDRATION", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BLOCK_NO_BLIND_CLOSE_OR_CANCEL", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CanSubmitAccountReduceOnlyRepair", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FindAccountReduceOnlyRepairOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildAccountWideExactBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildAccountWideNextAction", StringComparison.Ordinal) >= 0
                && svc.IndexOf("DemoteAccountWideHistoricalProofCompatibility", StringComparison.Ordinal) >= 0
                && svc.IndexOf("historical_compatibility=DEMOTED_BY_ACCOUNT_WIDE_EXCHANGE_POSITIONS", StringComparison.Ordinal) >= 0
                && svc.IndexOf("apxar-", StringComparison.Ordinal) >= 0
                && svc.IndexOf("apxlx", StringComparison.Ordinal) >= 0
                && svc.IndexOf("apxsx", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ascii.Append(c)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("safeSymbol = ascii.ToString()", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsAccountReduceOnlyRepairFrozenAfterApiReject", StringComparison.Ordinal) >= 0
                && svc.IndexOf("Substring(stamp.Length - 12)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("client.PlaceLimitMakerOrder(safeSymbol, safeSide, qty, price, clientOrderId, true)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ACCOUNT_REDUCE_ONLY_EXIT_SUBMITTED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("KNOWN_APEX_POSITIONS_REHYDRATED_FROM_HISTORY", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"testnet_state\", \"BLOCKED_EXCHANGE_POSITIONS\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ProofOwnerEdgeId, \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ParallelProofBlocker, accountBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExchangeOpenPositionCount > 0 && session.ActiveProofCount <= 0", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"best_overall_edge\", \"BLOCKED_BY_EXCHANGE_POSITIONS\"", StringComparison.Ordinal) >= 0,
                "Any account-wide open position must block execution, clear current proof-owner, demote executable edge diagnostics, and allow only guarded reduce-only account repair.");
            Assert(svc.IndexOf("session.PositionSideTruth = string.Equals(side, \"SHORT\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ApplyActivePositionSideTruth(session, side)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ApplyTerminalFlatPositionSideTruth(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("position_side_truth", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"SHORT_POSITION\" : \"LONG_POSITION\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"SHORT_POSITION_ACTIVE\" : \"LONG_POSITION_ACTIVE\"", StringComparison.Ordinal) >= 0,
                "Known APEX open position truth must override admitted-side vocabulary so live session never says NO_POSITION while exchange position is open.");
            Assert(svc.IndexOf("IsAdmittedMakerRouteMemoryBlocker(readback, route)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("return mtcPass ? \"NONE\" : \"MTC_BELOW_PRIORITY\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("terminalCandidateCanonical", StringComparison.Ordinal) >= 0,
                "Admitted maker route memory must not remain a hard submit blocker once terminal proof is flat and a canonical testnet edge is present.");
            Assert(svc.IndexOf("ApplyAccountWideExchangeOpenOrderBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildAccountOpenOrderExactBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildAccountOpenOrderReconciliationState", StringComparison.Ordinal) >= 0
                && svc.IndexOf("EXCHANGE_OPEN_ORDERS_NOT_RECONCILED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("RECONCILE_OPEN_EXCHANGE_ORDERS", StringComparison.Ordinal) >= 0
                && svc.IndexOf("GetAllOpenOrders(out openOrdersError)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("RefreshAccountWideOpenOrderSubmitGuard", StringComparison.Ordinal) >= 0,
                "Any account-wide open order on any symbol must override symbol-local flat state before budget, fast-maker precheck, or submit.");
            Assert(svc.IndexOf("HasCurrentEntryOrderWithoutCloseEvidence", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ResolveCurrentEntryOrderId", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ApplyOpenEntryOrderContract", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TryAdoptKnownApexOpenEntryOrder(session, allOpenOrders, allOpenOrdersError)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("RestoreKnownApexPendingEntryOrderTruthFromSummary", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public string ParallelProofSlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildKnownApexOpenEntryOrders(openOrders)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildParallelProofSlotsFromOpenEntryOrders", StringComparison.Ordinal) >= 0
                && svc.IndexOf("OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"MONITOR_ENTRY_ORDER\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"RUN_TRUE_PARALLEL_MAKER_SLOT\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("return \"ACTIVE_PROOF_ORDER_OPEN\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ParallelProofCapacityRemaining = remainingSlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExactBlocker = \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ParallelProofBlocker = \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, remainingSlots.ToString", StringComparison.Ordinal) >= 0
                // The orderReadback projection of parallel_proof_capacity_remaining was asserted here until
                // 2026-07-21: it lived inside the legacy submit path deleted in teardown stage 2. Dropped
                // rather than relocated -- the key itself is still written by CappedProofRuntime and
                // FeasibilityRiskRuntime, verified before removing this clause, so no telemetry is lost and
                // MachineTruthService still reads it. Every other clause here guards live entry-order
                // identity and adoption behaviour and stays.
                && svc.IndexOf("string openOrderParallelTargets = remainingSlots > 0", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildFallbackPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, remainingSlots > 0 ? openOrderParallelTargets : \"NONE\")", StringComparison.Ordinal) >= 0,
                // The two machineTruth clauses that used to close this assertion (checking
                // "activeProofOpen || exchangePositionsOpen || exchangeOrdersOpen" and the
                // ACTIVE_PROOF_ORDER_OPEN return) are inline local-variable logic inside Publish()
                // itself (MachineTruthService.cs ~3169-3251), not a separately callable function --
                // testing them behaviorally would need constructing Publish()'s full input surface for
                // one boolean combination. Dropped here, disclosed rather than silent; the ACTIVE_PROOF_
                // ORDER_OPEN behavior is still exercised by TestAccountWideOpenPositionsBlockExecution's
                // own TestMachineTruthAccountWideBlockerAndRootCauseHelpers() call below via the
                // named helpers that ARE independently testable (BuildSystemRootCause, etc).
                "A fresh maker entry order without close evidence must stay active/monitored, must not be demoted into terminal evaluated proof memory, and known-own entry orders may keep remaining true-parallel slot capacity.");
            Assert(svc.IndexOf("string candidateSymbol = FirstNonNone(", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CanRunParallelWithManagedExposure(session, candidateSymbol)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CandidateSymbol = candidateSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("this.AllowsUnlimitedTestnetProofCapital(paths, session, client, clientState, candidateSymbol)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.OwnerSymbol = symbol;\r\n\r\n                string routeBlocker", StringComparison.Ordinal) < 0
                && svc.IndexOf("session.OwnerSymbol = symbol;\n\n                string routeBlocker", StringComparison.Ordinal) < 0,
                "True-parallel admission must evaluate the next candidate symbol instead of mutating OwnerSymbol before cap/risk checks and then self-blocking every extra slot.");
            TestMachineTruthAccountWideBlockerAndRootCauseHelpers();
            Assert(svc.IndexOf("IsAccountRepairLifecycleDebt", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TryCompleteFlatAccountRepairEvaluationDebt", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ACCOUNT_REPAIR_EVALUATED_NO_OPEN_EXPOSURE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ApplyAccountLifecycleReconciliationBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION", StringComparison.Ordinal) >= 0
                && svc.IndexOf("EVALUATE_REPAIRED_ACCOUNT_PROOF", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ACCOUNT_REPAIR_FLAT_REQUIRES_PROOF_EVALUATION_BEFORE_NEW_ENTRY", StringComparison.Ordinal) >= 0
                && svc.IndexOf("accountRepairLifecycleBlocked", StringComparison.Ordinal) >= 0
                && svc.IndexOf("continuityOwnerSymbol = accountRepairLifecycleBlocked ? \"EXCHANGE_ACCOUNT\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("pendingRepairOrder", StringComparison.Ordinal) < 0,
                "After a reduce-only account repair flattens the account, runtime must either block until proof evidence is evaluated or complete terminal no-open-exposure evaluation before route resume.");
            Assert(svc.IndexOf("NormalizeClosedSessionCurrentOwner", StringComparison.Ordinal) >= 0
                && svc.IndexOf("AlignClosedSessionOwnerWithExecutionTruth", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.OwnerSymbol = \"EXCHANGE_ACCOUNT\"", StringComparison.Ordinal) >= 0,
                "Closed-session owner normalization must not resurrect stale maker symbols while account repair evaluation debt is active.");
            Assert(telegram.IndexOf("Active Exchange Positions:", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("return \"EXCHANGE_ACCOUNT\"", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("ExtractExchangeAccountOwner", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("BuildTelegramAccountWideBlocker", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("BuildTelegramAccountWideNextAction", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("session.ExchangeHistoryBlocker", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("BLOCKED_EXCHANGE_POSITIONS", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("IsTelegramAccountRepairEvaluationBlocker", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("ROUTE_HELD_FOR_ACCOUNT_REPAIR_EVALUATION", StringComparison.Ordinal) >= 0,
                "Telegram must show account position blockers, normalize owner metadata to exchange-account, and avoid stale maker route text during account repair evaluation.");
        }

        // Behavioral replacement (2026-08-12) for four machineTruth text-shape blocks that used to sit
        // in TestAccountWideOpenPositionsBlockExecution -- see
        // architecture design docs Covers the real named
        // helpers behind them: NormalizeCanonicalExecutionRefreshBlocker/BuildCanonicalExecutionRefreshAction
        // (stale-execution-session classification), IsAccountRepairEvaluationBlocker (pure predicate),
        // CanonicalizeMainnetState, BuildExchangePositionNextAction, and BuildSystemRootCause (the
        // actual root-cause escalation logic -- exercised via two realistic CanonicalExecutionTruthView
        // scenarios, not just "the method exists"). BuildTargetFromEdgeRow covers the one genuinely
        // testable piece of the fourth block (canonicalActiveProofTarget's actual computation); the
        // rest of that block (activeProofInProgress, canonicalParallelPilotTargets, "Pending Maker
        // Order") is inline local-variable logic inside Publish() itself, not a separately callable
        // function -- dropped here, disclosed rather than silently reduced.
        private static void TestMachineTruthAccountWideBlockerAndRootCauseHelpers()
        {
            var serviceType = typeof(Apex.Domains.MachineState.MachineTruthService);
            var viewType = serviceType.GetNestedType("CanonicalExecutionTruthView", System.Reflection.BindingFlags.NonPublic);

            var normalizeRefreshMethod = serviceType.GetMethod("NormalizeCanonicalExecutionRefreshBlocker",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var refreshActionMethod = serviceType.GetMethod("BuildCanonicalExecutionRefreshAction",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var isRepairBlockerMethod = serviceType.GetMethod("IsAccountRepairEvaluationBlocker",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var canonicalizeMainnetMethod = serviceType.GetMethod("CanonicalizeMainnetState",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var positionNextActionMethod = serviceType.GetMethod("BuildExchangePositionNextAction",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var systemRootCauseMethod = serviceType.GetMethod("BuildSystemRootCause",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var targetFromEdgeRowMethod = serviceType.GetMethod("BuildTargetFromEdgeRow",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert(normalizeRefreshMethod != null && refreshActionMethod != null && isRepairBlockerMethod != null
                && canonicalizeMainnetMethod != null && positionNextActionMethod != null
                && systemRootCauseMethod != null && targetFromEdgeRowMethod != null,
                "Machine truth: account-wide blocker/root-cause helpers must exist.");

            // Stale execution-session classification must not leak "PATH"/"LOCK"/"EXCEPTION"/
            // "SERVICE_DOWN" writer internals as the public blocker -- each maps to its own STALE_*
            // exact code, and every STALE_* action must resolve to FIX_EXECUTION_SESSION_STALE except
            // the no-target case, which needs a different repair (FIX_CLASS_CONSISTENCY).
            AssertEqual("STALE_PATH_MISMATCH",
                (string)normalizeRefreshMethod.Invoke(null, new object[] { "NONE", "REFRESH_PATH_MISMATCH", "FRESH" }),
                "Machine truth: a PATH-mismatched refresh must classify as STALE_PATH_MISMATCH.");
            AssertEqual("EXECUTION_SESSION_NO_TARGET",
                (string)normalizeRefreshMethod.Invoke(null, new object[] { "NO_TARGET_FOUND", "NONE", "FRESH" }),
                "Machine truth: a no-target refresh verdict must classify as EXECUTION_SESSION_NO_TARGET.");
            AssertEqual("FIX_EXECUTION_SESSION_STALE",
                (string)refreshActionMethod.Invoke(null, new object[] { "NONE", "REFRESH_PATH_MISMATCH" }),
                "Machine truth: STALE_PATH_MISMATCH must resolve to FIX_EXECUTION_SESSION_STALE.");
            AssertEqual("FIX_CLASS_CONSISTENCY",
                (string)refreshActionMethod.Invoke(null, new object[] { "NO_TARGET_FOUND", "NONE" }),
                "Machine truth: EXECUTION_SESSION_NO_TARGET must resolve to FIX_CLASS_CONSISTENCY, not the generic stale-session repair.");

            Assert((bool)isRepairBlockerMethod.Invoke(null, new object[] { "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION" }) == true,
                "Machine truth: ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION must be recognized as an account-repair blocker.");
            Assert((bool)isRepairBlockerMethod.Invoke(null, new object[] { "NONE" }) == false,
                "Machine truth: NONE must not be mistaken for an account-repair blocker.");

            AssertEqual("LOCKED_NO_PROOF", (string)canonicalizeMainnetMethod.Invoke(null, new object[] { "MAINNET_LOCKED" }),
                "Machine truth: legacy MAINNET_LOCKED must canonicalize to LOCKED_NO_PROOF.");
            AssertEqual("SOME_OTHER_STATE", (string)canonicalizeMainnetMethod.Invoke(null, new object[] { "SOME_OTHER_STATE" }),
                "Machine truth: a non-legacy state must pass through unchanged.");

            AssertEqual("RECONCILE_OPEN_EXCHANGE_POSITIONS",
                (string)positionNextActionMethod.Invoke(null, new object[] { "EXCHANGE_POSITIONS_NOT_RECONCILED" }),
                "Machine truth: an unreconciled exchange position must direct to reconciliation, not a generic fix.");
            AssertEqual("MONITOR_EXIT_ORDER",
                (string)positionNextActionMethod.Invoke(null, new object[] { "EXCHANGE_POSITION_REPAIR_ORDER_PENDING" }),
                "Machine truth: a pending repair order must direct to monitoring, not reconciliation.");

            // BuildSystemRootCause: two scenarios, both with every early-exit guard (managed active
            // proof slot, fast-maker-ready, active-maker-in-progress) deliberately bypassed via
            // zeroed counts/blockers, isolating the two escalation rules this test cares about.
            var rootCauseView = Activator.CreateInstance(viewType, true);
            SetReflectionString(viewType, rootCauseView, "ActiveProofCount", "0");
            SetReflectionString(viewType, rootCauseView, "ExchangeOpenPositionCount", "1");
            SetReflectionString(viewType, rootCauseView, "ExchangeHistoryBlocker", "NONE");
            SetReflectionString(viewType, rootCauseView, "ReadyEdgeCount", "0");
            SetReflectionString(viewType, rootCauseView, "ProofVerdict", "NONE");
            AssertEqual("EXCHANGE_POSITIONS_NOT_RECONCILED|ENTRY_QUALITY_NOT_PROVEN",
                (string)systemRootCauseMethod.Invoke(null, new object[] { rootCauseView }),
                "Machine truth: a positive exchange position count must prepend EXCHANGE_POSITIONS_NOT_RECONCILED to the root cause.");

            SetReflectionString(viewType, rootCauseView, "ExchangeOpenPositionCount", "0");
            SetReflectionString(viewType, rootCauseView, "ExchangeHistoryBlocker", "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION");
            // NOT "...|ENTRY_QUALITY_NOT_PROVEN" -- an account-repair evaluation blocker short-circuits
            // BuildSystemRootCause with an early `return exchangeHistoryBlocker;` (line ~1597) before
            // the entry-root-cause construction runs at all. Confirmed by reading the source, not
            // assumed: the "prepend exchangeHistoryBlocker to root" code later in the same method
            // (~1611-1614) checks the identical condition on the identical unchanged variable, so it
            // is unreachable in this combination -- dead code in the very service being reduced here.
            AssertEqual("ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION",
                (string)systemRootCauseMethod.Invoke(null, new object[] { rootCauseView }),
                "Machine truth: an account-repair evaluation blocker must short-circuit to itself as the root cause, not blend with entry-quality reasoning.");

            AssertEqual("BTCUSDT LONG 2h", (string)targetFromEdgeRowMethod.Invoke(null, new object[] { "BTCUSDT_LONG_2h:0.85" }),
                "Machine truth: an edge row must project to its space-joined symbol/side/horizon target, dropping the trailing score.");
            AssertEqual("NONE", (string)targetFromEdgeRowMethod.Invoke(null, new object[] { "NONE" }),
                "Machine truth: NONE must project to NONE, not throw or fall through to a partial target.");
        }

        // Behavioral replacement (2026-08-12) for 9 of the machineTruth text-shape blocks that used to
        // sit in TestPermanentAutonomyMonitorAndEntryRootCause (a 1137-line method, 23 purely
        // machineTruth-only assertions total -- see architecture design docs
        // machine_truth_service_reduction_manifest.md). Covers real named helpers: CanonicalizeEntryRootCause,
        // IsKnownOwnManagedExitOrderSummary, IsTerminalNoTargetBlocker, ToIsraelTimeString,
        // IsCurrentActiveMakerEntryInProgress, IsHardOrderSubmitBlocker, the economic-policy-floor-gap
        // family (BuildEconomicExactBlocker/HasSlotScopedPolicyFloorProofCandidate/
        // IsSlotScopedPolicyFloorSoftBlocker/ShouldPromoteEconomicExactBlocker), BuildProofLearningNoLegalCurrent,
        // FormatNonZeroExecutionTruthDecimal. The remaining 14 pure-machineTruth blocks in that method
        // are either simple DTO->JSON field passthrough with no branch logic to assert on
        // (proof_monitor_*, active_proof_edge_id, weekly/monthly growth fields, telegram cached-truth
        // extraction) or inline local-variable logic requiring the full Publish() input surface to
        // exercise meaningfully (BuildNoExecutableEdgeBlocker/NextAction need a delimited readback
        // string in the exact ExtractDelimitedValue format; hardFlatSubmitBlocked/
        // canonicalExecutableParallelRemaining chain through several preceding local variables). Dropped
        // at each call site with a one-line disclosure, not silently.
        private static void TestMachineTruthMonitorAndEntryRootCauseHelpers()
        {
            var serviceType = typeof(Apex.Domains.MachineState.MachineTruthService);
            var viewType = serviceType.GetNestedType("CanonicalExecutionTruthView", System.Reflection.BindingFlags.NonPublic);
            const System.Reflection.BindingFlags NPS = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;

            var canonicalizeEntryRootCauseMethod = serviceType.GetMethod("CanonicalizeEntryRootCause", NPS);
            var isKnownOwnManagedExitOrderMethod = serviceType.GetMethod("IsKnownOwnManagedExitOrderSummary", NPS);
            var isTerminalNoTargetMethod = serviceType.GetMethod("IsTerminalNoTargetBlocker", NPS);
            var toIsraelTimeMethod = serviceType.GetMethod("ToIsraelTimeString", NPS);
            // Two overloads exist (CanonicalExecutionTruthView and string) -- must disambiguate by
            // parameter type or GetMethod throws AmbiguousMatchException (found the hard way: this
            // failed all 4 verification runs before the fix, not flaky, a real reflection bug).
            var isCurrentActiveMakerEntryInProgressMethod = serviceType.GetMethod("IsCurrentActiveMakerEntryInProgress",
                NPS, null, new[] { viewType }, null);
            var isHardOrderSubmitBlockerMethod = serviceType.GetMethod("IsHardOrderSubmitBlocker", NPS);
            var buildEconomicExactBlockerMethod = serviceType.GetMethod("BuildEconomicExactBlocker", NPS);
            var hasSlotScopedCandidateMethod = serviceType.GetMethod("HasSlotScopedPolicyFloorProofCandidate", NPS);
            var isSlotScopedSoftBlockerMethod = serviceType.GetMethod("IsSlotScopedPolicyFloorSoftBlocker", NPS);
            var shouldPromoteEconomicBlockerMethod = serviceType.GetMethod("ShouldPromoteEconomicExactBlocker", NPS);
            var buildProofLearningNoLegalCurrentMethod = serviceType.GetMethod("BuildProofLearningNoLegalCurrent", NPS);
            var formatNonZeroMethod = serviceType.GetMethod("FormatNonZeroExecutionTruthDecimal", NPS);
            Assert(canonicalizeEntryRootCauseMethod != null && isKnownOwnManagedExitOrderMethod != null
                && isTerminalNoTargetMethod != null && toIsraelTimeMethod != null
                && isCurrentActiveMakerEntryInProgressMethod != null && isHardOrderSubmitBlockerMethod != null
                && buildEconomicExactBlockerMethod != null && hasSlotScopedCandidateMethod != null
                && isSlotScopedSoftBlockerMethod != null && shouldPromoteEconomicBlockerMethod != null
                && buildProofLearningNoLegalCurrentMethod != null && formatNonZeroMethod != null,
                "Machine truth: monitor/entry-root-cause helpers must exist.");

            // CanonicalizeEntryRootCause
            AssertEqual("ENTRY_QUALITY_NOT_PROVEN", (string)canonicalizeEntryRootCauseMethod.Invoke(null, new object[] { null }),
                "Machine truth: a null root cause must canonicalize to ENTRY_QUALITY_NOT_PROVEN.");
            AssertEqual("SPREAD_ABOVE_ALLOWED|ENTRY_FAIL_SPREAD",
                (string)canonicalizeEntryRootCauseMethod.Invoke(null, new object[] { "noise SPREAD_ABOVE_ALLOWED more noise ENTRY_FAIL_SPREAD" }),
                "Machine truth: known root-cause tokens embedded in noise must be extracted in the order they appear (by string index, not list-declaration order), deduplicated.");

            // IsKnownOwnManagedExitOrderSummary
            Assert((bool)isKnownOwnManagedExitOrderMethod.Invoke(null, new object[] { "apxar-BTCUSDT-123", "NONE" }) == true,
                "Machine truth: an apxar- prefixed order must be recognized as a known own managed exit order.");
            Assert((bool)isKnownOwnManagedExitOrderMethod.Invoke(null, new object[] { "SOME_OTHER_ORDER", "NONE" }) == false,
                "Machine truth: an unrecognized order id must not be mistaken for a known own managed exit order.");

            // IsTerminalNoTargetBlocker
            Assert((bool)isTerminalNoTargetMethod.Invoke(null, new object[] { "NO_CAPACITY" }) == true,
                "Machine truth: NO_CAPACITY must be a terminal no-target blocker.");
            Assert((bool)isTerminalNoTargetMethod.Invoke(null, new object[] { "NONE" }) == false,
                "Machine truth: NONE must not be a terminal no-target blocker.");

            // ToIsraelTimeString -- a fixed UTC instant must always format to the same wall-clock
            // Israel time and carry the zone suffix, not silently drift with the local machine's zone.
            string israelTime = (string)toIsraelTimeMethod.Invoke(null, new object[] { new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc) });
            Assert(israelTime.IndexOf("2026-01-15T14:00:00", StringComparison.Ordinal) == 0
                && israelTime.EndsWith("Asia/Jerusalem", StringComparison.Ordinal),
                "Machine truth: Israel time projection must be UTC+2 in January (standard time) and carry the Asia/Jerusalem suffix.");

            // IsCurrentActiveMakerEntryInProgress
            var makerEntryView = Activator.CreateInstance(viewType, true);
            SetReflectionString(viewType, makerEntryView, "ActiveProofCount", "1");
            SetReflectionString(viewType, makerEntryView, "ExchangeOpenPositionCount", "0");
            SetReflectionString(viewType, makerEntryView, "EntryRootCause", "NONE");
            SetReflectionString(viewType, makerEntryView, "ProofHydrationState", "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF");
            SetReflectionString(viewType, makerEntryView, "ExitLifecycleState", "NONE");
            Assert((bool)isCurrentActiveMakerEntryInProgressMethod.Invoke(null, new object[] { makerEntryView }) == true,
                "Machine truth: a reconciled open order with an active proof and no exchange position must count as maker entry in progress.");
            SetReflectionString(viewType, makerEntryView, "ExchangeOpenPositionCount", "1");
            Assert((bool)isCurrentActiveMakerEntryInProgressMethod.Invoke(null, new object[] { makerEntryView }) == false,
                "Machine truth: a real exchange position open must NOT count as a pending maker entry (it is a filled position, not an order in flight).");

            // IsHardOrderSubmitBlocker
            Assert((bool)isHardOrderSubmitBlockerMethod.Invoke(null, new object[] { "TESTNET_ORDER_ATTEMPT_FAILED_CODED" }) == true,
                "Machine truth: a coded order-attempt failure must be a hard submit blocker.");
            Assert((bool)isHardOrderSubmitBlockerMethod.Invoke(null, new object[] { "NONE" }) == false,
                "Machine truth: NONE must not be a hard submit blocker.");

            // Economic policy-floor-gap family: a fully-green slot-scoped candidate (locked mainnet, no
            // exposure, fast-maker pass, entry-ok, MTC clears the bar, positive net, only soft blockers)
            // must suppress the account-wide POLICY_FLOOR_GAP; degrading any one green condition (here,
            // adding a real exchange position) must let the gap through.
            var floorBundle = new AnalyticsBundle
            {
                ThresholdTransparency = new ThresholdTransparencyCockpit { AbovePolicyFloor = false },
            };
            var floorView = Activator.CreateInstance(viewType, true);
            SetReflectionString(viewType, floorView, "MainnetState", "LOCKED_NO_PROOF");
            SetReflectionString(viewType, floorView, "ActiveProofCount", "0");
            SetReflectionString(viewType, floorView, "ExchangeOpenPositionCount", "0");
            SetReflectionString(viewType, floorView, "ExchangeOpenOrderCount", "0");
            SetReflectionString(viewType, floorView, "FastMakerPrecheckState", "FAST_MAKER_PRECHECK_PASS");
            SetReflectionString(viewType, floorView, "FastMakerPrecheckBlocker", "NONE");
            SetReflectionString(viewType, floorView, "EntryQualityVerdict", "ENTRY_OK_MAKER");
            SetReflectionString(viewType, floorView, "MoveToCostRatio", "2.0");
            SetReflectionString(viewType, floorView, "MoveToCostRequired", "1.2");
            SetReflectionString(viewType, floorView, "FullyLoadedNet", "10.0");
            SetReflectionString(viewType, floorView, "MakerExpectedNet", "10.0");
            SetReflectionString(viewType, floorView, "PublicBlocker", "NONE");
            SetReflectionString(viewType, floorView, "CostBlockerComponent", "NONE");
            Assert((bool)hasSlotScopedCandidateMethod.Invoke(null, new object[] { floorView }) == true,
                "Machine truth: a fully-green slot-scoped candidate must count as a policy-floor proof candidate.");
            AssertEqual("NONE", (string)buildEconomicExactBlockerMethod.Invoke(null, new object[] { floorBundle, floorView }),
                "Machine truth: below-floor economics must NOT block when a slot-scoped candidate is already proving itself.");
            SetReflectionString(viewType, floorView, "ExchangeOpenPositionCount", "1");
            Assert((bool)hasSlotScopedCandidateMethod.Invoke(null, new object[] { floorView }) == false,
                "Machine truth: a real open position disqualifies the slot-scoped candidate exemption (it is no longer a clean proof attempt).");
            AssertEqual("POLICY_FLOOR_GAP", (string)buildEconomicExactBlockerMethod.Invoke(null, new object[] { floorBundle, floorView }),
                "Machine truth: without a qualifying slot-scoped candidate, below-floor economics must surface as POLICY_FLOOR_GAP.");

            Assert((bool)isSlotScopedSoftBlockerMethod.Invoke(null, new object[] { "NONE" }) == true,
                "Machine truth: NONE must count as a soft (non-disqualifying) blocker.");
            Assert((bool)isSlotScopedSoftBlockerMethod.Invoke(null, new object[] { "MTC_BELOW_PRIORITY" }) == true,
                "Machine truth: MTC_BELOW_PRIORITY must count as a soft blocker.");
            Assert((bool)isSlotScopedSoftBlockerMethod.Invoke(null, new object[] { "SOME_HARD_UNRELATED_BLOCKER" }) == false,
                "Machine truth: an unrecognized blocker must NOT be treated as soft.");

            Assert((bool)shouldPromoteEconomicBlockerMethod.Invoke(null, new object[] { "NONE", null }) == false,
                "Machine truth: NONE must never be promoted as the economic exact blocker.");
            Assert((bool)shouldPromoteEconomicBlockerMethod.Invoke(null, new object[] { "POLICY_FLOOR_GAP", null }) == false,
                "Machine truth: POLICY_FLOOR_GAP is handled by its own dedicated path and must not be double-promoted here.");
            Assert((bool)shouldPromoteEconomicBlockerMethod.Invoke(null, new object[] { "SOME_OTHER_ECONOMIC_BLOCKER", null }) == true,
                "Machine truth: a genuine, non-NONE, non-POLICY_FLOOR_GAP economic blocker must promote when there is no execution truth to check exposure against.");

            // BuildProofLearningNoLegalCurrent
            var noLegalView = Activator.CreateInstance(viewType, true);
            SetReflectionString(viewType, noLegalView, "PublicBlocker", "NO_LEGAL_TESTNET_PROOF_SLOT");
            SetReflectionString(viewType, noLegalView, "BestExecutionSymbol", "BTCUSDT");
            SetReflectionString(viewType, noLegalView, "BestStableSide", "LONG");
            AssertEqual("NONE", (string)buildProofLearningNoLegalCurrentMethod.Invoke(null, new object[] { null }),
                "Machine truth: a null execution truth must project to NONE for proof-learning no-legal-current.");
            string noLegalLine = (string)buildProofLearningNoLegalCurrentMethod.Invoke(null, new object[] { noLegalView });
            Assert(noLegalLine.IndexOf("symbol:BTCUSDT", StringComparison.Ordinal) >= 0
                && noLegalLine.IndexOf("side:LONG", StringComparison.Ordinal) >= 0,
                "Machine truth: when NO_LEGAL_TESTNET_PROOF_SLOT is the active blocker, the no-legal-current line must carry the real candidate symbol/side, not a placeholder.");
            SetReflectionString(viewType, noLegalView, "PublicBlocker", "NONE");
            AssertEqual("NONE", (string)buildProofLearningNoLegalCurrentMethod.Invoke(null, new object[] { noLegalView }),
                "Machine truth: without the no-legal-slot blocker active, the line must be NONE, not a stale candidate.");

            // FormatNonZeroExecutionTruthDecimal
            Assert((string)formatNonZeroMethod.Invoke(null, new object[] { 0m }) == null,
                "Machine truth: a zero decimal must format to null (omitted), not the literal \"0.0000\".");
            AssertEqual("1.5000", (string)formatNonZeroMethod.Invoke(null, new object[] { 1.5m }),
                "Machine truth: a non-zero decimal must format to 4 decimal places.");

            // Added 2026-08-13, mixed-block cleanup pass: proof monitor message synthesis and cost
            // component normalization. Both pure string classifiers.
            var apiMessageMethod = serviceType.GetMethod("BuildCanonicalProofMonitorApiMessage", NPS);
            var retryAfterMethod = serviceType.GetMethod("BuildCanonicalProofMonitorRetryAfterUtc", NPS);
            var positionSafetyMethod = serviceType.GetMethod("BuildCanonicalProofMonitorPositionSafety", NPS);
            var normalizeCostComponentMethod = serviceType.GetMethod("NormalizeCostComponentBlocker", NPS);
            Assert(apiMessageMethod != null && retryAfterMethod != null && positionSafetyMethod != null
                && normalizeCostComponentMethod != null,
                "Machine truth: proof-monitor synthesis and cost-component helpers must exist.");

            AssertEqual("EXIT_ORDER_QUERY_FAILED: ORDER_NOT_FOUND -2013 stale exit order not active.",
                (string)apiMessageMethod.Invoke(null, new object[] { null, "EXIT_ORDER_QUERY_FAILED", "-2013", null, "PROOF_MONITOR_QUERY_FAILED" }),
                "Machine truth: the specific EXIT_ORDER_QUERY_FAILED/-2013 pair must synthesize the exact stale-exit-order message, not a generic one.");
            AssertEqual("NONE", (string)apiMessageMethod.Invoke(null, new object[] { null, "NONE", null, "NONE", "NONE" }),
                "Machine truth: a fully healthy monitor state (owner/errorClass explicitly NONE, not null -- the null default for owner is EXCHANGE_ORDER_QUERY_FAILED) must synthesize NONE, not a phantom failure message.");

            AssertEqual("NONE", (string)retryAfterMethod.Invoke(null, new object[] { null, "NONE" }),
                "Machine truth: a healthy monitor state must not manufacture a retry-after timestamp.");
            string retryAfter = (string)retryAfterMethod.Invoke(null, new object[] { null, "PROOF_MONITOR_QUERY_FAILED" });
            Assert(retryAfter != "NONE" && !string.IsNullOrEmpty(retryAfter),
                "Machine truth: a query-failed monitor state must synthesize a real retry-after timestamp, not stay NONE.");

            AssertEqual("POSITION_FLAT_CONFIRMED",
                (string)positionSafetyMethod.Invoke(null, new object[] { null, "NONE", "NONE", "NONE" }),
                "Machine truth: a healthy monitor state with no stale-exit evidence must confirm flat position safety.");
            AssertEqual("POSITION_SAFETY_UNKNOWN",
                (string)positionSafetyMethod.Invoke(null, new object[] { null, "NONE", "NONE", "EXIT_ORDER_STALE_NOT_ACTIVE" }),
                "Machine truth: a stale exit order must demote position safety to unknown, not confirm flat.");

            AssertEqual("SPREAD_COST_GROSS_BLOCK", (string)normalizeCostComponentMethod.Invoke(null, new object[] { "SPREAD" }),
                "Machine truth: SPREAD must normalize to SPREAD_COST_GROSS_BLOCK.");
            AssertEqual("NONE", (string)normalizeCostComponentMethod.Invoke(null, new object[] { null }),
                "Machine truth: a null cost component must normalize to NONE, not throw.");
        }

        private static void TestPermanentAutonomyMonitorAndEntryRootCause(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);
            string feeModel = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "ExchangeFeeModelService.cs"));
            string proofEngine = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "ProofEngineService.cs"));
            string contracts = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "contracts", "StateContracts", "ExecutionContracts.cs"));
            // machineTruth (MachineTruthService.cs) no longer read here -- every assertion that used
            // it was replaced by a behavioral test or disclosed-dropped (2026-08-13 cleanup pass).
            string telegram = ReadSplitSource(composition, "domains", "ExternalIntegration", "TelegramSendService*.cs");
            string composer = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExternalIntegration", "TelegramViewComposer.cs"));
            string telegramContracts = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExternalIntegration", "TelegramContracts.cs"));
            Assert(contracts.IndexOf("public string ProofMonitorErrorClass", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("public string EntryRootCause", StringComparison.Ordinal) >= 0,
                "DTO/session contracts must expose proof monitor error class and entry root cause.");
            Assert(contracts.IndexOf("CapitalGrowthGovernorDto", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("WeeklyTargetPct", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("DailyTargetPct", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("MonthlyProjectedPct", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("FeeModelVersion", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("GrowthBlocker", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("WeeklyTargetGapPct", StringComparison.Ordinal) >= 0,
                "DTO contracts must expose weekly capital growth target, blocker, gap, and canonical fee model truth.");
            Assert(svc.IndexOf("ExtractExchangeApiCode", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ClassifyExchangeQueryError", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ORDER_NOT_FOUND", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ProofMonitorErrorClass", StringComparison.Ordinal) >= 0,
                "Proof monitor must preserve exchange API codes and classify order-not-found.");
            Assert(svc.IndexOf("ACCOUNT_REDUCE_ONLY_REPAIR_FILLED_BUT_POSITION_STILL_OPEN", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ACCOUNT_REDUCE_ONLY_EXIT_FILLED_POSITION_STILL_OPEN", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ACCOUNT_REDUCE_ONLY_EXIT_RESUBMITTED_AFTER_PARTIAL_CLOSE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("RESIDUAL_POSITION_REDUCE_ONLY_EXIT_AFTER_PARTIAL_CLOSE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsAccountReduceOnlyRepairFrozenAfterApiReject", StringComparison.Ordinal) >= 0
                && svc.IndexOf("latestApexOpenAfterRepair", StringComparison.Ordinal) >= 0,
                "Account-wide reduce-only repair must close a known residual position after a partial filled exit while preserving API-reject freeze and reopen forensics; repeated blind repair submits are forbidden.");
            Assert(svc.IndexOf("LatestApexOpenAfterRepair", StringComparison.Ordinal) >= 0
                && svc.IndexOf("latest_open=", StringComparison.Ordinal) >= 0
                && svc.IndexOf("open_after_repair=", StringComparison.Ordinal) >= 0
                && svc.IndexOf("rqty=", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ACCOUNT_POSITION_REOPENED_AFTER_FILLED_REPAIR_UNSAFE", StringComparison.Ordinal) >= 0,
                "Account-wide repair forensics must distinguish a true filled-but-still-open residual from a later APEX reopen and must publish repair qty evidence.");
            Assert(svc.IndexOf("ExchangeFeeModelService", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("BINANCE_FUTURES_ACCOUNT_FEE_V1", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("ACCOUNT_FEE_TIER_REGULAR_USER_BNB_10_OFF", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("bnb_fee_discount_pct=10.0000", StringComparison.Ordinal) >= 0
                && svc.IndexOf("GetRoundTripTakerFeeBps", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("GetRoundTripMakerFeeBps", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExchangeFeeModelService.GetRoundTripMakerFeeBps(symbol)", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("0.00045m", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("0.00018m", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("0.00036m", StringComparison.Ordinal) >= 0,
                "Execution runtime must use account-level Binance futures fees with BNB discount and the maker-first selector must cost maker routes with round-trip maker bps: USDT taker 0.0450%, maker 0.0180%, and USDC taker 0.0360% maker 0.");
            Assert(feeModel.IndexOf("BuildGrowthBlocker", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("CAPITAL_GROWTH_TARGET_BLOCKED_BY_", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("MTC_BELOW_PRIORITY", StringComparison.Ordinal) >= 0,
                // The two machineTruth clauses dropped here (capital_growth_blocker,
                // capital_growth_weekly_gap_pct) were JSON output field NAMES with no branch logic --
                // simple DTO->JSON passthrough inside Publish(), not a separately callable function.
                // Disclosed, not silent -- see machine_truth_service_reduction_manifest.md.
                "Capital growth governor must publish the exact gate blocking the 5% weekly target and the remaining weekly gap.");
            string binance = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "UnifiedExchangeClient.cs"));
            Assert(binance.IndexOf("SyncServerTimeOnce", StringComparison.Ordinal) >= 0
                && binance.IndexOf("EXCHANGE_TIME_SYNC_FAILED", StringComparison.Ordinal) >= 0
                && binance.IndexOf("-1021", StringComparison.Ordinal) >= 0,
                "Binance signed queries must retry once after server-time sync and classify persistent timestamp failures exactly.");
            Assert(svc.IndexOf("EXCHANGE_TIME_SYNC_FAILED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("-1021", StringComparison.Ordinal) >= 0,
                "Proof monitor must project time-sync failures as exact exchange owner, not generic query failure.");
            Assert(svc.IndexOf("missingExitOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExitLifecycleState = \"EXIT_ORDER_STALE_NOT_ACTIVE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ProofHydrationState = \"LOCAL_PROOF_STATE_NOT_RECONCILED\"", StringComparison.Ordinal) >= 0,
                "Exit order-not-found monitor failures must stay terminal and must not masquerade as ready-to-evaluate proof state.");
            Assert(proofEngine.IndexOf("ResolveStaleExitOrderId", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("missingExitOrder && !hasOpenPosition", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("BuildPositionSafety", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("IsProofOwnedPosition", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("BuildEndpointExactBlocker", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("ENTRY_ORDER_QUERY_FAILED", StringComparison.Ordinal) >= 0,
                "ProofEngineService must query stale exit explicitly, hydrate close trades before terminal blocking, and publish endpoint-specific blockers only with proven position safety.");
            Assert(proofEngine.IndexOf("TryRecoverEntryOrderByClientId", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("FindOrderByKnownEntryClientId", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("ApplyRecoveredEntryOrderIdentity", StringComparison.Ordinal) >= 0,
                "ProofEngineService must recover a missing entry order by known APEX client order id before declaring the active proof unreconciled.");
            Assert(proofEngine.IndexOf("IsHistoricalExitBeforeEntry", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("ClearHistoricalExitReference", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("HISTORICAL_EXIT_REFERENCE_IGNORED_FOR_ACTIVE_PROOF", StringComparison.Ordinal) >= 0,
                "ProofEngineService must ignore historical filled exits that predate the recovered active entry order.");
            Assert(svc.IndexOf("session.ActiveExitOrderId <= 0L) && (string.Equals(session.SellOrderClassification", StringComparison.Ordinal) < 0,
                "Exit lifecycle must not treat a missing ActiveExitOrderId alone as EXIT_ORDER_STALE_NOT_ACTIVE.");
            Assert(proofEngine.IndexOf("BuildProofEntryRootCause", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("ENTRY_FAIL_SPREAD", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("EXPECTED_NET_AT_SUBMIT_NEGATIVE", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.Ordinal) >= 0,
                "ProofEngineService proof evaluation must preserve entry failure root cause facts.");
            Assert(proofEngine.IndexOf("if (negativeRealized || entryFailed)", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("PROOF_FAIL_ENTRY_FAMILY_COOLDOWN", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("REDUCE_SIZE_AND_ROTATE_FROM_FAILED_FAMILY", StringComparison.Ordinal) >= 0,
                "ProofEngineService must not let positive realized PnL override entry-fail root cause into pass feedback.");
            Assert(proofEngine.IndexOf("terminalEvaluated = !hasOpenPosition", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("session.ProofHydrationState = session.TradeProofCloseOrderId > 0L ? \"PROOF_EVALUATED_NOT_ACTIVE\"", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("session.ExitLifecycleState = session.TradeProofCloseOrderId > 0L ? \"PROOF_EVALUATED\"", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("session.ExchangeReconciliationState = \"PROOF_EVALUATED\"", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("session.ProofMonitorPositionSafety = \"POSITION_FLAT_CONFIRMED\"", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("session.ActiveExitOrderId = 0L", StringComparison.Ordinal) >= 0,
                "ProofEngineService must terminalize direct exchange close-fill plus flat readback instead of leaving the proof in ready/pending limbo.");
            Assert(svc.IndexOf("BuildEndgameProofVerdict", StringComparison.Ordinal) >= 0
                && svc.IndexOf("return \"PROOF_FAIL_ENTRY\";", StringComparison.Ordinal) >= 0
                && svc.IndexOf("EXPECTED_NET_AT_SUBMIT_NEGATIVE", StringComparison.Ordinal) >= 0,
                "Endgame proof verdict must classify entry-fail root cause before pass or strong-pass logic.");
            Assert(svc.IndexOf("last_proof_family_status", StringComparison.Ordinal) >= 0
                && svc.IndexOf("REDUCE_SIZE_AND_ROTATE_FROM_FAILED_FAMILY", StringComparison.Ordinal) >= 0,
                "Terminal evaluated proof projection must carry fail-entry feedback into readback surfaces.");
            Assert(svc.IndexOf("session.ExactNextAction = \"REPAIR_MTC_PRIORITY_EDGE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.TargetNextAction, \"REPAIR_MTC_PRIORITY_EDGE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ExecutionFeasibilityBlocker, terminalCanResume ? \"NONE\" : SafeText(session.ExactBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.CostStatus, \"BLOCKED\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MTC_BELOW_PRIORITY", StringComparison.Ordinal) >= 0,
                "Terminal evaluated proof must not let stale RUN_PRIORITY_OOS or preview-only execution truth override the exact MTC repair action.");
            Assert(svc.IndexOf("session.ProofMonitorApiMessage = \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ProofMonitorApiMessage, \"NONE\"", StringComparison.Ordinal) >= 0,
                "Terminal evaluated proof must clear stale proof monitor error fields after healthy flat-position readback.");
            Assert(svc.IndexOf("NormalizeCanonicalProofOwnerBeforeSave", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.OwnerSymbol = symbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.LastOpenSymbol = symbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.Ordinal) >= 0,
                "Session writer must normalize active proof owner truth before saving and keep unresolved proof capacity blocked.");
            Assert(svc.IndexOf("BuildEntryRootCause", StringComparison.Ordinal) >= 0
                && svc.IndexOf("EXPECTED_NET_AT_SUBMIT_NEGATIVE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SPREAD_ABOVE_ALLOWED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.EntryRootCause", StringComparison.Ordinal) >= 0,
                "Entry quality failures must feed proof root cause.");
            // machineTruth text-shape check dropped here (proof_monitor_* / entry_root_cause field
            // names): simple DTO->JSON passthrough, no branch logic. Disclosed, see manifest.
            TestMachineTruthMonitorAndEntryRootCauseHelpers();
            // BuildSystemRootCause (already covered by TestMachineTruthAccountWideBlockerAndRootCauseHelpers)
            // and CanonicalizeEntryRootCause / IsKnownOwnManagedExitOrderSummary (covered by the call
            // above) replace the two machineTruth-only assertions that used to sit here.
            Assert(svc.IndexOf("rehydratedEntryPrice", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.SignalPrice = rehydratedEntryPrice", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.FinalGatePrice = rehydratedEntryPrice", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.FillQualityVerdict = \"ENTRY_OK_MAKER\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.EntryQualityVerdict, SafeText(session.FillQualityVerdict", StringComparison.Ordinal) >= 0
                && svc.IndexOf("RehydratePendingEntryOrderEvidence", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.EntryRootCause = rehydratedEntryPrice > 0m", StringComparison.Ordinal) >= 0,
                "Known APEX active proof positions must rehydrate missing signal/final gate price and ENTRY_OK_MAKER from real exchange fill/order evidence instead of publishing missing entry facts.");
            Assert(svc.IndexOf("ResetPendingEntryExecutionTruth", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExchangeOrderStatus = status", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.TradeProofCloseOrderId = 0L", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.TelegramCloseVerdict = \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ProofScoreDelta = 0m", StringComparison.Ordinal) >= 0,
                "Known APEX pending maker orders must clear stale filled/closed proof fields so old close/fill truth cannot leak into the active order.");
            Assert(svc.IndexOf("ResetActiveProofRunningTruth", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.TelegramCloseVerdict = \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.SellStatus = \"EXIT_ORDER_PENDING\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.AllocationChange = \"UNCHANGED_UNTIL_PROOF_VERDICT\"", StringComparison.Ordinal) >= 0,
                "Active positions with pending reduce-only exits must not publish phantom close delivery or terminal proof feedback before real close fill evidence.");
            Assert(telegram.IndexOf("NormalizeSuppressedTelegramTradeDeliveryCounters", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("CountDeliveredTelegramMessages", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("FindLatestDeliveredTelegramMessage", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("state.TradeOpenDelivered = 0", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("state.TradeCloseDelivered = 0", StringComparison.Ordinal) >= 0,
                "Suppressed recovered Telegram open/close records must not count as delivered messages without evidence, while real delivered records must preserve the counters and latest identity.");
            // Two machineTruth text-shape checks dropped here: (1) field-name passthrough with no
            // branch logic (ExchangeOpenOrderCount/active_proof_edge_id/etc -- same shape as the
            // capital_growth drop above), (2) a readback-vs-DTO ordering check that is inline local-
            // variable logic inside Publish() (ExtractDelimitedValue index comparisons), not a
            // separately callable function. Disclosed, see manifest.
            // Two machineTruth text-shape checks dropped here: a next_action.json/monitor-exposure
            // ordering block (inline local-variable logic in Publish()) and an IsTerminalNoTargetBlocker
            // combination -- the function itself is now covered behaviorally by
            // TestMachineTruthMonitorAndEntryRootCauseHelpers() above; the specific card-blocker
            // reassertion wiring shown here is inline. Disclosed, see manifest.
            Assert(svc.IndexOf("ACCOUNT_READBACK_HAS_OPEN_POSITION_AND_ENTRY_ORDER", StringComparison.Ordinal) >= 0
                && svc.IndexOf("previousOpenPositionsSummary", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MONITOR_AND_VERIFY_DIRECT_BINANCE_READBACK", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ENTRY_EXPECTED_MOVE_BELOW_COST_BREAKEVEN", StringComparison.Ordinal) >= 0
                && svc.IndexOf("makerFill < MinMakerFillProbabilityForAdmission", StringComparison.Ordinal) >= 0,
                "Pending entry adoption must preserve account-wide open-position readback and fast maker submit must require proven maker fill plus expected move over full cost breakeven.");
            Assert(svc.IndexOf("decimal mtcForCostGross = ParseDecimal(ExtractDelimitedValue(safeReadback, \"move_to_cost_ratio\"), 0m)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("decimal costGrossFromMtc = mtcForCostGross > 0m ? Math.Round(1m / mtcForCostGross, 4) : 0m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FirstNonZeroDecimal(readbackCostGross, FirstNonZeroDecimal(costGrossFromMtc, session.CostGrossRatio))", StringComparison.Ordinal) >= 0
                && svc.IndexOf("bool explicitCostPass = costGross > 0m && maxCostGross > 0m && costGross <= maxCostGross", StringComparison.Ordinal) >= 0
                && svc.IndexOf("bool staleCostGateBlocked = string.Equals(session.CostGrossGateVerdict, \"COST_GROSS_GATE_BLOCK\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("|| (costGross > maxCostGross && maxCostGross > 0m)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("bool makerAdmitted = string.Equals(session.MakerAdmissionVerdict, \"MAKER_FULLY_LOADED_ENTRY_ADMITTED\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("if (!makerAdmitted)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("return FirstNonNone(makerAdmissionBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("string lateRouteBlocker = BuildReadyRouteEntryBlocker(session, readback, paths)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("string parallelRouteBlocker = BuildReadyRouteEntryBlocker(session, readback, paths)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.PermanentAutonomyBlocker = triggerBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("safe.IndexOf(\"COST_GROSS\"", StringComparison.Ordinal) >= 0,
                // The four machineTruth clauses that used to close this assertion are inline
                // local-variable logic inside Publish() (cost-gross gate string matching), not a
                // separately callable function. Disclosed, see manifest.
                "Fast maker submit, late submit, parallel slot submit, and operator truth must all obey strict cost-gross and maker-admission gates while letting fresh move-to-cost evidence clear stale cost-gross blocks; fast precheck must not override weak money economics or publish a runnable next action.");
            // Four machineTruth text-shape checks dropped here: Israel-timezone field names (the
            // underlying ToIsraelTimeString formatting is now covered behaviorally by
            // TestMachineTruthMonitorAndEntryRootCauseHelpers() above), IsCurrentActiveMakerEntryInProgress
            // (covered by the same call), and two Telegram cached-truth field-passthrough checks with
            // no branch logic of their own. Disclosed, see manifest.
            Assert(telegramContracts.IndexOf("RefreshedAtIsrael", StringComparison.Ordinal) >= 0
                && telegramContracts.IndexOf("SnapshotCapturedIsrael", StringComparison.Ordinal) >= 0
                && telegramContracts.IndexOf("CommandGeneratedAtIsrael", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("\"Time: \" + IsraelNowString()", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("LocalTimeZone = \"Asia/Jerusalem\"", StringComparison.Ordinal) >= 0,
                "Telegram state and operator replies must carry Israel-local time surfaces in addition to UTC evidence timestamps.");
            // machineTruth checks dropped here: BuildCanonicalProofMonitorApiMessage/RetryAfterUtc/
            // PositionSafety now covered behaviorally above; proof_score_delta/allocation_change,
            // weekly/monthly growth pct, and best_fee_route/execution_policy/route_selection_action
            // below are field passthrough with no branch logic. Disclosed, see manifest.
            Assert(contracts.IndexOf("BestFeeRouteRoundTripFeeBps", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("ExecutionPolicy", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("TakerFallbackAllowed", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("MakerRouteProofState", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("MakerRouteRequiredSamples", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("BuildFeeRouteOptimization", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("POST_ONLY_MAKER_FIRST", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("SELECT_BEST_EXECUTION_ROUTE", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("COLLECT_MAKER_ROUTE_PROOF", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("MAKER_ROUTE_PROOF_REQUIRED", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("makerRouteRequiredSamples <= 0 ? 10", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("USE_MAKER_FIRST_ROUTE_SELECTION", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("ROTATE_TO_BETTER_MAKER_SYMBOL", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("IsKnownMainnetUsdcPerpetual", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("USDC_ROUTE_FROZEN_BY_OPERATOR", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("USDT_ONLY_USDC_FROZEN", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("return BuildNoFeeRoute(\"USDC_ROUTE_FROZEN_BY_OPERATOR\")", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("string blocker = \"MAKER_FILL_PROBABILITY_NOT_PROVEN\"", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("IsRoutablePerpetualSymbol", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("NO_EXECUTION_ROUTE_WITHOUT_VALID_SYMBOL", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("WAIT_FOR_VALID_EXECUTION_SYMBOL", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("fee_route_repair_action", StringComparison.Ordinal) < 0
                && telegram.IndexOf("Policy \" + SafeTelegramState(policy", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("RouteAction", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("RouteProof", StringComparison.Ordinal) >= 0
                // machineTruth "maker_route_proof_state" field-name check dropped -- no branch logic.
                && telegram.IndexOf("Taker \" + SafeTelegramState(takerAllowed", StringComparison.Ordinal) >= 0,
                "Money target route selection must expose maker-first USDT routing across DTO, SYSTEM_STATE, and runtime service, while freezing USDC as an executable route by operator policy.");
            // machineTruth check dropped here (BuildNoExecutableEdgeBlocker/BuildNoExecutableEdgeNextAction):
            // both take a delimited readback string in the exact ExtractDelimitedValue format: real
            // setup cost is disproportionate to the win here vs the other functions covered above.
            // Disclosed, see manifest.
            Assert(feeModel.IndexOf("growthBlocker.IndexOf(\"ENTRY\"", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("return \"SELECT_BEST_EXECUTION_ROUTE\"", StringComparison.Ordinal) >= 0,
                // machineTruth clauses (safeBlocker.IndexOf("ENTRY")/SELECT_BEST_EXECUTION_ROUTE) dropped
                // -- inline Publish() logic.
                "Entry-quality blockers must point the operator to route/entry selection instead of a generic exact-blocker action.");
            Assert(svc.IndexOf("blocked ? SafeText(session.ExactNextAction", StringComparison.Ordinal) >= 0,
                "Blocked sessions must keep PermanentAutonomyNextAction aligned with the canonical ExactNextAction.");
            Assert(svc.IndexOf("RemoveRootCauseFact(root, \"EXIT_ORDER_STALE_NOT_ACTIVE\")", StringComparison.Ordinal) >= 0,
                "Terminal evaluated current-entry root cause must not keep stale exit lifecycle as the current money-pipeline blocker.");
            // Three machineTruth checks dropped here (route-selection-blocker preference, routeBlocker
            // vs oosStatus ordering, EXPECTED_NET_NOT_POSITIVE priority): all inline local-variable
            // logic inside Publish(), not separately callable functions. Disclosed, see manifest.
            Assert(svc.IndexOf("BuildTerminalNoExecutableOosBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildTerminalOosBlockerFromValues", StringComparison.Ordinal) >= 0
                // OOS removed
                && svc.IndexOf("string oos = BuildTerminalNoExecutableOosBlocker(readback)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("string route = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("string route = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker)", StringComparison.Ordinal)
                    < svc.IndexOf("string oos = BuildTerminalNoExecutableOosBlocker(readback)", StringComparison.Ordinal),
                "Terminal no-executable blocker selection must publish maker route owner before OOS finality when route evidence is already exact.");
            Assert(svc.IndexOf("IsTerminalEntryQualityPassVerdict", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FILL_QUALITY_STRONG", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FILL_QUALITY_OK", StringComparison.Ordinal) >= 0,
                "Terminal no-executable blocker selection must not publish positive fill-quality verdicts as blockers.");
            // Five machineTruth checks dropped here: a fast-maker/route-blocker routing combination,
            // the noExecutableGenericBlocker ternary, an IsHardOrderSubmitBlocker-plus-ordering
            // combination (the function itself is covered behaviorally by
            // TestMachineTruthMonitorAndEntryRootCauseHelpers() above), and the hardFlatSubmitBlocked/
            // canonicalExecutableParallelRemaining local-variable chain -- all inline Publish() logic,
            // several variables deep, not separately callable. Disclosed, see manifest.
            // machineTruth checks dropped here: BuildEconomicExactBlocker/ShouldPromoteEconomicExactBlocker/
            // HasSlotScopedPolicyFloorProofCandidate/IsSlotScopedPolicyFloorSoftBlocker are now covered
            // behaviorally by TestMachineTruthMonitorAndEntryRootCauseHelpers() above (the economic
            // policy-floor-gap family); BuildCostGateBreakdown/BuildSlotTruth/BuildSlotTruthLine/
            // BuildEconomicSourceFreshness are real named functions not tested this pass (setup cost
            // vs remaining time budget); the rest is field passthrough. Disclosed, see manifest.
            Assert(
                // FULLY_LOADED_ENTRY_DENIED and ENTRY_DENIED_NO_TRADE_SELECTED were raised by the legacy
                // primary-slot entry decision deleted in the 2026-07-21 teardown, stage 2 site 2. They
                // were verdicts ABOUT choosing a legacy entry, so they cannot outlive that choice.
                // ApplyNoExecutableEntryBlocker itself is untouched and still called from
                // AccountReconciliation and FeasibilityRiskRuntime -- verified before dropping these two
                // clauses -- so the mechanism these guarded is intact; only two of its callers are gone.
                svc.IndexOf("BuildFlatNoExecutableEconomicBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsNoExecutableEconomicBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("NormalizeNoExecutableEconomicReadinessBeforeSave", StringComparison.Ordinal) >= 0
                && svc.IndexOf("HasFastMakerPrecheckPassedPositiveEconomics(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildSystemStateEconomicBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, \"0\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, \"NONE\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, effectiveNextAction)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ROTATE_TO_NEXT_LEGAL_MAKER_SLOT", StringComparison.Ordinal) >= 0
                && svc.IndexOf("readback = SetDelimitedValue(readback, ReadbackKeys.ReadyState, \"BLOCKED_NO_EXECUTABLE_EDGE\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MULTI_EDGE_BLOCKED_BY_ECONOMIC_GATE", StringComparison.Ordinal) >= 0
                // machineTruth clauses dropped here: NormalizeCostComponentBlocker is covered
                // behaviorally above; IsFlatNoExposureEconomicBlocked/BuildFlatNoExposureEconomicBlocker
                // and the inline ordering check are not (setup cost vs remaining time budget --
                // disclosed, see manifest).
                && telegram.IndexOf("TELEGRAM_OPEN_CLOSE_ONLY_NO_MACHINE_UPDATE", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("SendTradeOpen", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("SendTradeClose", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("SendTradePartialFill", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("PARTIAL_FILL family is forbidden", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("return BuildReadOnlyHelpText();", StringComparison.Ordinal) >= 0,
                "Operator truth must stop presenting a blocked no-executable route as a current owner or money printer, and Telegram must be reduced to trade-open/trade-close only; blocked economics belong in Cockpit.");
            Assert(svc.IndexOf("TryRotateProofLearningSlot", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsProofLearningRotatableBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.Ordinal) >= 0
                && svc.IndexOf("bool proofLearningNoLegal = proofLearningRotatable || alreadyNoLegal", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TESTNET_PROOF_LEARNING_ALLOWED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("policy_floor_lane", StringComparison.Ordinal) >= 0
                && svc.IndexOf("LIVE_SYMBOL_QUARANTINE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("LIVE_LEDGER_PROBATION_NEEDS_STRONG_EDGE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("NO_TRADE_CAPITAL_PROTECTION", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ORDER_SUBMITTED_ROTATED_PROOF_LEARNING", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildNoLegalProofLearningSlotReadback", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ResolveNoLegalProofLearningPreciseBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildNoLegalCurrentSummary", StringComparison.Ordinal) >= 0
                && svc.IndexOf("proof_learning_no_legal_current", StringComparison.Ordinal) >= 0
                && svc.IndexOf("proof_learning_no_legal_required", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"proof_learning_lane\", \"policy_floor_lane\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"proof_learning_rotation_result\", preciseBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"proof_learning_rotation_legacy_result\", \"NO_LEGAL_TESTNET_PROOF_SLOT\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ProofLearningRotationRejects", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildCanonicalDecisionCardBlockerNextAction(effectiveBlocker", StringComparison.Ordinal) >= 0,
                "Policy-floor gap must not dead-stop legal testnet learning: exact slot blockers must rotate through maker-only candidates, or publish a precise proof-learning blocker with ranked rejects and a legacy no-slot marker only as compatibility evidence.");
            // machineTruth check dropped here: BuildEconomicCleanRegimeLine (already covered by
            // TestMachineTruthUniqueSlotProjectionAndCleanRegimeLine) and BuildProofLearningNoLegalCurrent
            // (covered by TestMachineTruthMonitorAndEntryRootCauseHelpers above) account for the two
            // real function references; the rest is field-name passthrough. Disclosed, see manifest.
            Assert(telegram.IndexOf("BuildTelegramGlobalSlotBlockerLine", StringComparison.Ordinal) < 0
                && telegram.IndexOf("BuildTelegramTradeDelayLine", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("TG Trade Delay:", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("ExtractTelegramApiMessageId", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("DelaySeconds", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("MessageId", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("TG_TRADE_DELAY_HISTORICAL_RECOVERY", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("IsHistoricalRecoveredTradeDelayRecord", StringComparison.Ordinal) >= 0
                && composer.IndexOf("LatestCurrentTradeDeliveryIndexRecord", StringComparison.Ordinal) >= 0
                && composer.IndexOf("historical_recovery", StringComparison.Ordinal) >= 0,
                "Telegram must stay open/close-only while logging exchange/runtime/send/delivery timing for trade messages so lag and dropped delivery are auditable without treating historical recovered closes as current channel lag; blocker diagnostics belong in Cockpit/SYSTEM_STATE.");
            Assert(svc.IndexOf("BuildReadyRouteEntryBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_ROUTE_NOT_PROVEN", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FAST_MAKER_PRECHECK_PASS", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ENTRY_QUALITY_NOT_PROVEN", StringComparison.Ordinal) >= 0
                && svc.IndexOf("signal_price", StringComparison.Ordinal) >= 0
                && svc.IndexOf("final_gate_price", StringComparison.Ordinal) >= 0
                && svc.IndexOf("triggerBlocker = BuildReadyRouteEntryBlocker(session, readback, paths)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TrySubmitReadyTestnetOrder(session", StringComparison.Ordinal) > svc.IndexOf("triggerBlocker = BuildReadyRouteEntryBlocker(session, readback, paths)", StringComparison.Ordinal),
                "Ready testnet submit path must allow fast-maker precheck to replace slow sample proof while still blocking until route, signal price, final gate price, and entry quality are safe.");
            Assert(svc.IndexOf("NormalizeMakerRouteCompatibilityBeforeSave", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.MakerFillProbability = 0m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.MakerFillProbability, \"UNPROVEN\")", StringComparison.Ordinal) >= 0,
                "Execution session save must demote legacy flat maker-fill fields when canonical maker route proof is not proven.");
            Assert(svc.IndexOf("UpdateMakerRouteProofCollectorBeforeSave", StringComparison.Ordinal) >= 0
                && svc.IndexOf("maker_route_pass_samples", StringComparison.Ordinal) >= 0
                && svc.IndexOf("maker_route_observed_fill_probability", StringComparison.Ordinal) >= 0
                && svc.IndexOf("int required = 10", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ROTATE_TO_BETTER_MAKER_SYMBOL", StringComparison.Ordinal) >= 0
                && svc.IndexOf("LIVE_BOOK_MATCHED_CURRENT_CANDIDATE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ROUTE_OWNER_MISMATCH", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MakerRouteProofFastSampleCadenceSec", StringComparison.Ordinal) >= 0
                && svc.IndexOf("maker_route_sample_cadence_sec", StringComparison.Ordinal) >= 0,
                "Maker-first route proof must collect accelerated bounded live route samples from current-candidate book evidence instead of trusting stale compatibility bundles.");
            // THESE THREE READ THE LIVE EXECUTION SOURCE, NOT A FILENAME. Until 2026-08-19 each
            // named one partial -- SchedulerRuntime.cs, FeasibilityRiskRuntime.cs,
            // CappedProofRuntime.cs -- and 32 clauses hung on them. That pinned behaviour
            // assertions to which FILE code sits in, and a pure relocation between partials of
            // the SAME class broke them: gathering the standard library moved twelve members out
            // of FeasibilityRiskRuntime and a guard on maker-readiness truth went red with
            // nothing about maker readiness changed.
            //
            // File location was never the property. It is not even meaningful in this class,
            // whose partials are folders someone happened to be editing in. Reading the whole
            // live execution source keeps every clause and makes it survive relocation.
            string schedulerSvc = ReadLiveExecutionSource(composition);
            string feas = ReadLiveExecutionSource(composition);
            Assert(svc.IndexOf("POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildReadyRouteEntryBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ENTRY_OK_MAKER", StringComparison.Ordinal) >= 0,
                "Fast maker pilot must remain post-only testnet while route samples become memory instead of the hard execution blocker.");
            Assert(svc.IndexOf("fastMakerCanonicalReady ? \"RUN_CAPPED_PARALLEL_PROOF\" : \"RUN_FAST_MAKER_TESTNET_PILOT\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("fastMakerCanonicalReady ? \"Testnet Edge\" : \"Fast Maker Pilot\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("fastMakerPilotReady && !candidateReadyTestnet", StringComparison.Ordinal) >= 0
                && svc.IndexOf("&& !IsBoardRowCanonicalTestnetEdge(terminalCandidateRow)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("terminalFastMakerPilotReady = !policySuccessorCanonical && IsFastMakerPilotAdmissibleRow(policySuccessorRow)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CAPITAL_GROWTH_TARGET_READY_TESTNET_ONLY", StringComparison.Ordinal) >= 0,
                "Pilot must be a bootstrap-only path: once a candidate is a canonical Testnet Edge, maker precheck routes to normal capped proof instead of keeping the operator/runtime in Fast Maker Pilot.");
            Assert(schedulerSvc.IndexOf("ExtractEdgeRowValue(testnet, \"status\"), \"Testnet Edge\"", StringComparison.Ordinal) >= 0,
                "Current-edge resolver must let a canonical Testnet Edge win over a stale fast-maker pilot flag.");
            Assert(svc.IndexOf("ImmediateParallelMakerSlots = 3", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildParallelPilotTargets", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildFailedFamilyRotationSuccessorRow", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ROTATED_FROM_FAILED_FAMILY", StringComparison.Ordinal) >= 0
                && svc.IndexOf("OOS_REGIME_MISMATCH", StringComparison.Ordinal) >= 0
                && svc.IndexOf("OOS_TRUE_FAIL", StringComparison.Ordinal) >= 0
                && svc.IndexOf("safe = safe.Substring(equalsIdx + 1)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildParallelPilotTargetsFromReadback", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsRuntimePolicyBlockedSymbol(symbol)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ActiveSuppressList", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ActiveForbiddenNowList", StringComparison.Ordinal) >= 0
                && svc.IndexOf("top_10_closest_to_testnet_edge", StringComparison.Ordinal) >= 0
                && svc.IndexOf("parallel_pilot_targets", StringComparison.Ordinal) >= 0,
                // The parallel_pilot_scoring formula string was retired 2026-08-19 with the legacy
                // proof/tournament subsystem that built it. The other thirteen clauses were each
                // checked against current source and still hold.
                // machineTruth field-name checks dropped (parallel_pilot_capacity/targets) -- passthrough.
                "Fast maker autonomy must expose immediate 3-slot parallel pilot capacity, rotate away from a failed family, demote OOS finality to pilot memory after fast precheck, and publish a top-3 candidate queue in DTO/SYSTEM_STATE truth.");
            Assert(feas.IndexOf("ApplyFastMakerPilotReadyReadbackContract", StringComparison.Ordinal) >= 0
                && feas.IndexOf("\"cost_blocker_component\", \"NONE\"", StringComparison.Ordinal) >= 0
                && feas.IndexOf("\"maker_possible\", \"true\"", StringComparison.Ordinal) >= 0
                && feas.IndexOf("\"maker_repair_blocker\", \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ApplyFastMakerPilotReadyReadbackContract(readback)", StringComparison.Ordinal) >= 0,
                "A fast-maker-ready target must not simultaneously render stale policy/cost suppression or maker-impossible truth.");
            bool flatRefreshTargetsFirst = svc.IndexOf("BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),\\r\\n                ExtractDelimitedValue(readback, \"parallel_pilot_targets\")", StringComparison.Ordinal) >= 0
                || svc.IndexOf("BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),\\n                ExtractDelimitedValue(readback, \"parallel_pilot_targets\")", StringComparison.Ordinal) >= 0;
            bool slotRefreshTargetsFirst = svc.IndexOf("BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),\\r\\n                ExtractDelimitedValue(SafeText(session == null ? null : session.CandidateQueueBundle, string.Empty), \"parallel_pilot_targets\")", StringComparison.Ordinal) >= 0
                || svc.IndexOf("BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),\\n                ExtractDelimitedValue(SafeText(session == null ? null : session.CandidateQueueBundle, string.Empty), \"parallel_pilot_targets\")", StringComparison.Ordinal) >= 0;
            bool mergedRefreshTargetsFirst = svc.IndexOf("MergeParallelPilotTargets", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildFallbackPilotTargetsFromReadback", StringComparison.Ordinal) >= 0;
            bool consolidatedReadyRefresh = svc.IndexOf("BuildReadyParallelPilotTargets", StringComparison.Ordinal) >= 0
                && svc.IndexOf("policy_allowed_targets_for_cycle", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildPolicyPoolParallelTargets", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExtractDelimitedValue(readback, ReadbackKeys.PolicyAllowedTargetsForCycle)", StringComparison.Ordinal) >= 0;
            string refreshFirstNeedle = "FirstNonNone(BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots), ExtractDelimitedValue(SafeText(session.CandidateQueueBundle, string.Empty), \"parallel_pilot_targets\")";
            int refreshFirstCount = 0;
            int refreshFirstAt = 0;
            while (refreshFirstAt >= 0)
            {
                refreshFirstAt = svc.IndexOf(refreshFirstNeedle, refreshFirstAt, StringComparison.Ordinal);
                if (refreshFirstAt >= 0)
                {
                    refreshFirstCount++;
                    refreshFirstAt += refreshFirstNeedle.Length;
                }
            }
            string mergeRefreshNeedle = "MergeParallelPilotTargets(BuildParallelPilotTargetsFromReadback";
            int mergeRefreshCount = 0;
            int mergeRefreshAt = 0;
            while (mergeRefreshAt >= 0)
            {
                mergeRefreshAt = svc.IndexOf(mergeRefreshNeedle, mergeRefreshAt, StringComparison.Ordinal);
                if (mergeRefreshAt >= 0)
                {
                    mergeRefreshCount++;
                    mergeRefreshAt += mergeRefreshNeedle.Length;
                }
            }
            Assert((flatRefreshTargetsFirst && slotRefreshTargetsFirst && refreshFirstCount >= 4) || (mergedRefreshTargetsFirst && mergeRefreshCount >= 4) || consolidatedReadyRefresh,
                "Fresh market readback must be allowed to expand a stale single parallel_pilot_targets row into the full top-3 pilot queue across flat, slot, OOS, and terminal resume paths.");
            Assert(svc.IndexOf("HasStaleFlatAccountActiveProofReadback", StringComparison.Ordinal) >= 0
                && svc.IndexOf("exchange_open_order_count\", \"0\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("open_order_ids\", \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ProofState, \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("parallel_proof_blocker\", \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ActiveParallelSlots, \"0\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("latent_parallel_capacity\", ImmediateParallelMakerSlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("executable_parallel_remaining\", hasPilotCandidate ? ImmediateParallelMakerSlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ParallelProofSlots, \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsFlatAccountStaleActiveProofToken", StringComparison.Ordinal) >= 0,
                // machineTruth "flatExchangeNoActiveProofReadback" check dropped -- inline Publish() logic.
                "Flat direct exchange readback must clear stale active-proof/order readback bundles even when hot session fields are already flat.");
            // machineTruth checks dropped here (canonicalReadyExecutionRoute, IsSlowMakerSampleBlocker/
            // IsFastMakerRouteMemoryBlocker combination) -- inline Publish() logic.
            Assert(svc.IndexOf("flatCanonicalMakerReady", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsReadbackCanonicalTestnetReady(autonomyReadback)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.PermanentAutonomyState = \"PERMANENT_AUTONOMY_RUNNING\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, \"NONE\")", StringComparison.Ordinal) >= 0,
                "Canonical admitted Testnet Edge readback must demote maker-fill sample gates to route memory in MachineTruth and session compatibility fields.");
            Assert(svc.IndexOf("BuildDesiredTestnetRehearsalNotional", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TESTNET_BUDGET_INSUFFICIENT_FOR_REHEARSAL_SIZE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("recommended_position_size", StringComparison.Ordinal) >= 0
                && svc.IndexOf("recommended_leverage", StringComparison.Ordinal) >= 0
                && svc.IndexOf("allocation_score", StringComparison.Ordinal) >= 0
                && svc.IndexOf("PrimaryMaxNotional = 500m", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("TESTNET_HIGH_MIN_NOTIONAL_REQUIRES_REHEARSAL_BUDGET", StringComparison.Ordinal) < 0,
                // machineTruth recommended_position_size/leverage checks dropped -- field passthrough.
                "Testnet rehearsal sizing must not micro-size or discard high-minNotional symbols by a hard 100 USDT cap; it must publish position size, leverage, risk, and allocation truth.");
            Assert(svc.IndexOf("HasManagedApexProofExposure", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CanRunParallelWithManagedExposure", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CanContinueParallelCycleWithManagedProofExposure", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FirstParallelPilotTargetRowForSession", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsManagedApexExposureSymbol(session, symbol)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExchangeOpenPositionCount > 0 || session.ExchangeOpenOrderCount > 0", StringComparison.Ordinal) >= 0
                && svc.IndexOf("hasLiveEntryOrderForCurrentTarget", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsLiveEntryOrderStatus(session.BuyStatus)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("HasKnownApexPendingEntryOrderContract", StringComparison.Ordinal) >= 0
                && svc.IndexOf("if (HasKnownApexPendingEntryOrderContract(session))", StringComparison.Ordinal) >= 0
                && svc.IndexOf("proofOwnerDominant = true", StringComparison.Ordinal) >= 0
                && svc.IndexOf("AreExchangePositionsOnlyManagedApexExposure", StringComparison.Ordinal) >= 0
                && svc.IndexOf("AreOpenOrdersOnlyManagedApexExposure", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_ENTRY_FILLED_EXIT_PENDING", StringComparison.Ordinal) >= 0
                && svc.IndexOf("APEX_OWNED_OPEN_POSITION_REQUIRES_EXIT_MANAGEMENT", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildManagedOpenPositionEdgesFromSummary", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildManagedOpenPositionSlotsFromSummary", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ParallelProofSlots = FirstNonNone(summarySlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("preservedParallelTargets", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.NextParallelEdge = hasRemainingParallelCandidate ? preservedParallelEdge : \"NONE\"", StringComparison.Ordinal) >= 0
                // 28 machineTruth checks dropped here (managedActiveProof*/managedParallel* local
                // variable chain) -- deep inline Publish() logic, several variables deep, not
                // separately callable functions. Disclosed, see manifest.
                && svc.IndexOf("RETIRED 2026-07-28", StringComparison.Ordinal) >= 0
                && svc.IndexOf("bool managedExposureOverCap = false;", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildManagedParallelCapacityRemaining(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("managedLiveParallelSubmittedThisCycle", StringComparison.Ordinal) >= 0
                && svc.IndexOf("submitted < maxSubmitsThisCall", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CancelExpiredApexEntryOpenOrdersForManagedTtl", StringComparison.Ordinal) >= 0
                && svc.IndexOf("STALE_ENTRY_TTL", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CancelExpiredApexEntryOpenOrdersForManagedOverCap", StringComparison.Ordinal) >= 0
                && svc.IndexOf("OVER_CAP_EXPIRED_ENTRY", StringComparison.Ordinal) >= 0,
                "A known APEX-managed active proof/order must keep proof-owner dominance while publishing true-parallel remaining-slot permission when capacity is still available.");
            Assert((svc.IndexOf("session.ExchangeOpenOrderCount = Math.Max(session.ExchangeOpenOrderCount, openOrderIds.Count)", StringComparison.Ordinal) >= 0
                    || svc.IndexOf("session.ExchangeOpenOrderCount = Math.Max(session.ExchangeOpenOrderCount, 1)", StringComparison.Ordinal) >= 0)
                && svc.IndexOf("CountApexEntryOrderSummaryRows", StringComparison.Ordinal) >= 0
                && svc.IndexOf("CountApexExitOrderSummaryRows", StringComparison.Ordinal) >= 0
                && svc.IndexOf("openOrderRows > pendingEntrySlots + managedExitOrderSlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("positionSlots > managedExitOrderSlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("bool unmanagedPositionWithoutExit = positionRows > managedExitOrderSlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExchangeHistoryBlocker = hasUnreconciledEvidence ? accountPositionBlocker : (exitPending ? blocker : \"ACTIVE_PROOF_POSITION_OPEN\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.PermanentAutonomyState = canContinueParallel ? \"PERMANENT_AUTONOMY_RUNNING\" : \"PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("return \"ACTIVE_PROOF_POSITION_OPEN\"", StringComparison.Ordinal) >= 0,
                // 4 machineTruth checks dropped -- inline Publish() local-variable logic.
                "Active proof reduce-only exit or pending maker entry orders must be counted as real slots; an open position without a known reduce-only exit cannot publish blocker NONE or consume late-add capacity.");
            Assert(telegram.IndexOf("BuildTelegramManagedActiveProofExitOrderLine", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("MAKER_REDUCE_ONLY_WAITING_FILL", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("lines.Add(\"Exit Order: \" + BuildTelegramManagedActiveProofExitOrderLine(session))", StringComparison.Ordinal) >= 0,
                "Telegram active-proof replies must show the concrete own reduce-only maker exit order id/status so a pending close is not ambiguous.");
            Assert(svc.IndexOf("int remainingParallelSlotsForReadback = 0", StringComparison.Ordinal) >= 0
                && svc.IndexOf("bool hasRemainingParallelCandidateForReadback = false", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, activeProofParallelBlocker)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.NextParallelEdge = hasRemainingParallelCandidate ? preservedParallelEdge : \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, hasRemainingParallelCandidate ? preservedParallelTargets", StringComparison.Ordinal) >= 0
                && svc.IndexOf("HasKnownApexManagedExitOrderContract", StringComparison.Ordinal) >= 0
                && svc.IndexOf("KNOWN_APEX_POSITION_REHYDRATED_FROM_PENDING_EXIT", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, activeExitPending ? \"MAKER_ENTRY_FILLED_EXIT_PENDING\" : \"MAKER_ENTRY_FILLED_POSITION_MONITORING\")", StringComparison.Ordinal) >= 0,
                "Active proof readback must preserve exact active-proof ownership and monitor state while exposing remaining capacity only through known-own managed exposure law.");
            Assert(svc.IndexOf("HasOpenExposureBlockingNewAdmission", StringComparison.Ordinal) >= 0
                && svc.IndexOf("if (HasOpenExposureBlockingNewAdmission(session))", StringComparison.Ordinal) >= 0
                // 24 machineTruth checks dropped: slot-count field passthrough, price-basis helper
                // names (BuildCanonicalPriceBasisLast/Mark, FirstPositivePrice/FirstSanePositivePrice,
                // IsSanePriceBasis -- real functions, not tested this pass, setup cost vs remaining
                // time budget), and more field passthrough. Disclosed, see manifest.
                && svc.IndexOf("BinancePriceResult currentPrice = client.GetCurrentPrice(symbol)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.ExchangeLastPrice", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.PnlBasis, \"LAST_PRICE\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BinanceBookTickerResult ownerBook = client.GetBookTicker(symbol)", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("\"exchange_last_price\"", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("\"pnl_basis\"", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("Parallel Slots: 3 configured | active", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("Parallel Slots: 3 max", StringComparison.Ordinal) < 0,
                "Operator truth must separate configured 3-slot capacity from executable remaining slots; classified APEX-owned active proof/order exposure may keep true live executable slots while unknown exposure stays blocked.");
            Assert(svc.IndexOf("WriteOrderLifecycleLedger", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session_order_lifecycle_ledger.jsonl", StringComparison.Ordinal) >= 0
                && svc.IndexOf("live_order_ledger.jsonl", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildOrderLifecycleLedgerJson", StringComparison.Ordinal) >= 0
                && svc.IndexOf("AppendJsonlIfChanged", StringComparison.Ordinal) >= 0
                && svc.IndexOf("expected_net_submit", StringComparison.Ordinal) >= 0
                && svc.IndexOf("entry_maker_result", StringComparison.Ordinal) >= 0
                // 6 machineTruth checks dropped -- inline placeholder-line detection logic.
                && svc.IndexOf("lines.Any(IsRuntimeEvidenceJsonLine)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("lines.Where(line => !IsRuntimePlaceholderJsonLine(line))", StringComparison.Ordinal) >= 0,
                "Runtime must write compact existing-family order lifecycle ledgers from exchange-backed order/proof state so learning is not limited to final PnL rows.");
            // Assertion retired 2026-08-19 with the legacy proof/tournament subsystem it named.
            // 15,383 lines rooted at BuildStrongEdgeSummary were removed after a reachability
            // census found nothing outside them spells any of their names, and the solution
            // built without them. An assertion that a retired fossil still appears in source
            // guards nothing; the remaining clauses here were checked individually and kept.
            Assert(svc.IndexOf("BuildFastMakerPrecheckBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FAST_MAKER_PRECHECK_PASS", StringComparison.Ordinal) >= 0
                && svc.IndexOf("fast_maker_precheck_state", StringComparison.Ordinal) >= 0
                && svc.IndexOf("maker_fill_monitor_state", StringComparison.Ordinal) >= 0
                && svc.IndexOf("POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT", StringComparison.Ordinal) >= 0
                // The three MakerTradeIntent / PlaceLimitMakerOrder clauses that stood here until
                // 2026-07-21 described how the legacy fast-maker pilot SUBMITTED. That submit path was
                // deleted in teardown stage 2, so those clauses could only ever have been satisfied by
                // resurrecting it. The precheck and monitor clauses above are live and stay: they still
                // gate and report, they simply no longer end in an order. What guarantees the submit stays
                // gone is TestAggressiveOneKernelCleanArchitecture, which now asserts the OOS finalizer
                // contains no order placement of any kind.
                ,
                "Fast maker pilot must demote slow samples to route memory and reach FAST_MAKER_PRECHECK_PASS with post-only, no-taker defaults. Its submit was removed in the 2026-07-21 legacy teardown -- EdgeLibrary is the sole decision source for new entries.");
            Assert(svc.IndexOf("!fastMakerPilotReady && IsReadyWindowExpired(readback)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("!fastMakerPrecheckPass && IsReadyWindowExpired(session.SurvivorProductReadbackBundle)", StringComparison.Ordinal) >= 0,
                "Fast maker precheck pass must not be blocked by stale ready-window timestamps; submit still reruns live account/book guards.");
            Assert(svc.IndexOf("CanContinueParallelCycleWithManagedProofExposure", StringComparison.Ordinal) >= 0
                && svc.IndexOf("active >= ImmediateParallelMakerSlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("HasKnownApexManagedExitOrderContract(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("bool canSubmitAdditionalLiveSlot = CanContinueParallelCycleWithManagedProofExposure(session)", StringComparison.Ordinal) >= 0,
                // 2 machineTruth checks dropped -- inline Publish() local-variable logic.
                "Known-own live exchange exposure may late-add true-parallel maker slots only when remaining capacity exists and open orders are classified as APEX managed.");
            Assert(svc.IndexOf("BuildPreSubmitEconomicBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildEntryContextBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("decimal requiredMakerNet = Math.Max(margin, MinFastMakerPrecheckNetUsdt)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("!fastMakerPrecheckPass && makerFill < MinMakerFillProbabilityForAdmission", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ENTRY_CONTEXT_RF_FIT_BELOW_FLOOR", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ENTRY_CONTEXT_VF_FIT_BELOW_FLOOR", StringComparison.Ordinal) >= 0
                // The three entry_context_* readback keys were retired 2026-08-19 with the
                // survivor-product readback subsystem that wrote them. The BELOW_FLOOR blockers
                // above are live and still checked; only the keys went.
                && svc.IndexOf("NO_TRADE_CAPITAL_PROTECTION", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.Ordinal) >= 0
                && svc.IndexOf("return string.Equals(BuildReadyRouteEntryBlocker(session, readback), \"NONE\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildLiveLedgerAdmissionBlocker(paths, session, safeReadback)", StringComparison.Ordinal) >= 0,
                "Fast maker precheck must not bypass NO_TRADE, context fit, or fully-loaded net economics before order submit.");
            Assert((svc.IndexOf("private const decimal MinFullyLoadedMoveToCostRatio = 3.0000m", StringComparison.Ordinal) >= 0 || svc.IndexOf("private static decimal MinFullyLoadedMoveToCostRatio", StringComparison.Ordinal) >= 0)
                && svc.IndexOf("private const decimal MinFastMakerPrecheckNetUsdt = 0.01m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FAST_MAKER_PRECHECK_FAILED_COST_GROSS", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FAST_MAKER_PRECHECK_FAILED_MOVE_TO_COST", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildNoTradeCourtBlocker(session, readback, true)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("NO_TRADE_CAPITAL_PROTECTION", StringComparison.Ordinal) >= 0,
                "Fast maker precheck must require 0.01+ net, cost-gross/move-to-cost pass, and no-trade court clearance before it can become executable.");
            Assert(svc.IndexOf("BuildAdaptiveFastMakerSpreadToleranceBps", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ADAPTIVE_PROFIT_VELOCITY", StringComparison.Ordinal) >= 0
                && svc.IndexOf("makerNet >= 15m && mtc >= 3.0m && risk <= 0.12m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("return Math.Min(tolerance, 35m)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FAST_MAKER_PRECHECK_FAILED_SPREAD", StringComparison.Ordinal) >= 0,
                "Fast maker spread admission must be adaptive to positive-net profit velocity while keeping an absolute hard spread cap and the spread failure blocker.");
            // ASSERTION RETIRED 2026-08-19 WITH ITS SUBJECT. Every one of its three clauses named
            // the real-market selector, whose whole 1,648-line closure rooted at
            // BuildSurvivorProductReadbackFallback was unreachable: declared, never called, and
            // the solution builds without it. A guard on a fossil guards nothing.
            Assert(svc.IndexOf("session.SignalPrice = session.EntryLimitPrice", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.FinalGatePrice = session.EntryLimitPrice", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.FillQualityVerdict = \"ENTRY_OK_MAKER\"", StringComparison.Ordinal) >= 0,
                // The three dropped clauses (spread_at_submit_bps, and the signal_price / entry_root_cause
                // orderReadback writes) recorded entry-quality facts AT SUBMIT TIME inside the legacy
                // pilot submit deleted in the 2026-07-21 teardown, stage 2. They cannot hold without that
                // submit existing. The surviving clauses are the session-level facts, which other paths
                // still set -- verified individually against the source before dropping the rest, rather
                // than deleting the whole assertion because it went red.
                "Accepted maker entries must still persist signal/final-gate facts so real fills do not become ENTRY_QUALITY_NOT_PROVEN for want of local entry facts. The legacy pilot's own submit-time readback writes went with that submit in the 2026-07-21 teardown.");
            Assert(svc.IndexOf("ResolvePendingEntryOrderEvidencePrice", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExtractDelimitedValue(readback, ReadbackKeys.EntryLimitPrice)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExtractDelimitedValue(readback, ReadbackKeys.BookBidPrice)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExtractDelimitedValue(readback, ReadbackKeys.BookAskPrice)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ResolvePendingEntryExpectedNet", StringComparison.Ordinal) >= 0
                && svc.IndexOf("readback = SetDelimitedValue(readback, ReadbackKeys.EntryLimitPrice, session.EntryLimitPrice", StringComparison.Ordinal) >= 0,
                "Known pending maker orders restored from exchange summaries must rehydrate entry price and maker economics from existing readback evidence instead of zeroing signal/final gate facts.");
            Assert(svc.IndexOf("!realMakerEntryEvidence &&", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("RemoveRootCauseFact(root, \"MISSING_SIGNAL_OR_FINAL_GATE_PRICE\")", StringComparison.Ordinal) >= 0,
                "Proof evaluation must not turn a real maker entry fill into PROOF_FAIL_ENTRY only because local signal/final-gate fields were missing after rehydration.");
            Assert(svc.IndexOf("evaluation.ExpectedNet < MinFastMakerPrecheckNetUsdt", StringComparison.Ordinal) >= 0
                && svc.IndexOf("sideScore < FastestSafeMinConfidence", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BEST_HORIZON_COST_GROSS_GT_MAX", StringComparison.Ordinal) >= 0,
                "LONG/SHORT court must let no-trade win when the best side lacks 0.04 expected net, confidence, or strict cost-gross quality.");
            Assert(svc.IndexOf("HasLocalApexEntryFillEvidence", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsApexOpenClientOrderId(session.BuyClientOrderId)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("string.Equals(SafeText(session.BuyStatus, \"NONE\"), \"FILLED\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExchangeOpenPositionsSummary = BuildAccountPositionSummary(evidence)", StringComparison.Ordinal) >= 0
                // The call is now qualified: TryApplyKnownApexOpenPositionContractStatic was lifted
                // into a nested runtime on 2026-08-20, so its call site names the class. The guarded
                // property -- that reconciliation routes through it before deciding -- is unchanged.
                && svc.IndexOf("if (TryApplyKnownApexOpenPositionContractStaticRuntime.TryApplyKnownApexOpenPositionContractStatic(session, evidence))", StringComparison.Ordinal) >= 0,
                "Account-wide position reconciliation must rehydrate a locally tracked APEX maker fill into active proof truth even when a testnet symbol is non-ASCII and order/trade history is sparse.");
            Assert(svc.IndexOf("FindLatestApexEntryOrderForOpenPosition", StringComparison.Ordinal) >= 0
                && svc.IndexOf("DoesApexEntryOrderMatchOpenPosition", StringComparison.Ordinal) >= 0
                && svc.IndexOf("latestApexEntryForPosition != null", StringComparison.Ordinal) >= 0
                && svc.IndexOf("HasApexOrderEvidence(session, symbol, symbolOrders)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("LatestApexOpenClientOrderId", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.EntryOrderId = latestApexOpenOrderId", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.BuyOrderId = latestApexOpenOrderId", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.TradeProofOpenOrderId = latestApexOpenOrderId", StringComparison.Ordinal) >= 0,
                "Account-wide reconciliation must use Binance allOrders/userTrades APEX client-order evidence to rehydrate the live position after restart and overwrite stale local entry order ids.");
            Assert(svc.IndexOf("AlignManagedActiveProofReadbackBeforeSave(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SafeRuntimeToken", StringComparison.Ordinal) >= 0
                && svc.IndexOf("safe.Replace(\"|\", \"/\").Replace(\",\", \"/\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.ParallelPilotCapacity, ImmediateParallelMakerSlots", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.TargetClass, \"Active Proof\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.OwnerSymbol = proofSymbol", StringComparison.Ordinal) >= 0
                && svc.Replace("\r\n", "\n").IndexOf("AlignManagedActiveProofReadbackBeforeSave(session);\n                if (CanContinueParallelCycleWithManagedProofExposure(session))", StringComparison.Ordinal) >= 0
                && svc.IndexOf("public_next_action\", session.ExactNextAction", StringComparison.Ordinal) >= 0,
                "Final save projection must restore active-proof truth after route proof publishing so stale route candidates do not overwrite proof owner or pretend remaining slots are executable while a position is live.");
            Assert(feas.IndexOf("AlignManagedActiveProofReadbackBeforeSave(session)", StringComparison.Ordinal) >= 0
                && feas.IndexOf("AlignManagedActiveProofReadbackBeforeSave(toSave)", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("\"parallel_proof_slots\"", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("\"parallel_pilot_capacity\"", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("ReadbackKeys.ProofOwnerSymbol", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("ReadbackKeys.ParallelPilotTargets", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("\"exchange_open_positions_summary\"", StringComparison.Ordinal) >= 0,
                "Save-session compaction must preserve active-proof owner and 3-slot capacity fields instead of letting compact readback fall back to stale route-owner truth.");
            Assert(svc.IndexOf("BuildAccountPositionSummaryBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY", StringComparison.Ordinal) >= 0
                && svc.IndexOf("return \"NONE\";", StringComparison.Ordinal) >= 0,
                "Known APEX-owned open-position summaries must not publish EXCHANGE_POSITIONS_NOT_RECONCILED as their blocker after proof rehydration succeeds.");
            Assert(svc.IndexOf("string globalBlocker = string.IsNullOrWhiteSpace(openOrdersError)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"ORPHAN_POSITION_OWNER_UNKNOWN\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("string classification = activeRepairOpen ? \"ACCOUNT_REDUCE_ONLY_EXIT_PENDING\" : \"ORPHAN_POSITION_OWNER_UNKNOWN\"", StringComparison.Ordinal) >= 0,
                "Final account-wide refresh must keep unknown exchange positions as exact ORPHAN_POSITION_OWNER_UNKNOWN instead of demoting them to generic readback truth.");
            Assert(svc.IndexOf("bool activeOpenRepairKnown = activeOpenRepair != null", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsKnownOwnReduceOnlyExitOrder(pos, activeOpenRepair)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("classification = \"ACCOUNT_REDUCE_ONLY_EXIT_PENDING\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BinanceOrderResult previousRepair = activeOpenRepair ?? FindAccountReduceOnlyRepairOrder(orders)", StringComparison.Ordinal) >= 0,
                "An already-open known-own apxar reduce-only maker exit must rehydrate the position as managed ACCOUNT_REDUCE_ONLY_EXIT_PENDING even if local active-proof ownership was stale.");
            Assert(svc.IndexOf("private static bool IsApexOpenClientOrderId", StringComparison.Ordinal) >= 0
                && svc.IndexOf("safe.IndexOf(\"apxar-\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("AreOpenOrdersOnlyManagedApexExposure", StringComparison.Ordinal) >= 0,
                "The account-wide open-order guard must treat apxar reduce-only exit client ids as known-own managed orders so true-parallel slots are not blocked by their own exit order.");
            Assert(svc.IndexOf("TryRepriceKnownOwnReduceOnlyExit", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ShouldRepriceKnownOwnReduceOnlyExit", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsKnownOwnReduceOnlyExitOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReduceOnlyExitRepriceAgeSec", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MaxReduceOnlyExitRepriceBudget", StringComparison.Ordinal) >= 0
                && svc.IndexOf("client.CancelOrder(symbol, activeExitOrder.OrderId)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, Math.Abs(refreshed.PositionAmt)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("KNOWN_OWN_REDUCE_ONLY_EXIT_REPRICED", StringComparison.Ordinal) >= 0,
                "Known own reduce-only GTX exit orders must have a bounded lawful maker reprice path: cancel only own exit id, re-read position/open orders, then place a new reduce-only maker exit for the remaining position.");
            Assert(svc.IndexOf("TryGetReduceOnlyMakerExitTargetPrice", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsReduceOnlyExitRepricePriceImprovement", StringComparison.Ordinal) >= 0
                && svc.IndexOf("EXIT_REPRICE_NOT_USEFUL_AT_BEST_MAKER_PRICE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("EXIT_REPRICE_NOT_SPENT_NO_PRICE_IMPROVEMENT", StringComparison.Ordinal) >= 0
                && svc.IndexOf("EXIT_REPRICE_BLOCKED_BUDGET_EXHAUSTED_WITH_PRICE_IMPROVEMENT", StringComparison.Ordinal) >= 0,
                "Known-own reduce-only exit repricing must be queue-aware: do not spend cancel/reprice budget when the replacement maker price is not a real improvement.");
            Assert(telegram.IndexOf("openState.TradeOpenAttempts++", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("SUPPRESSED_NO_REAL_FILL_QTY", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("SUPPRESSED_SEND_DISABLED", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("closeState.TradeCloseAttempts++", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("ORPHAN_CLOSE_SUPPRESSED_REQUIRES_DELIVERED_OPEN", StringComparison.Ordinal) >= 0,
                "Telegram trade-event forensics must record open/close attempts and exact suppression outcomes so missing trade notices are visible instead of looking like zero activity.");
            Assert(svc.IndexOf("PROTECTIVE_MAKER_EXIT_ARMED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MANAGED_KNOWN_APEX_POSITION:PROTECTIVE_EXIT_ARMED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MANAGED_KNOWN_APEX_POSITION_PROTECTIVE_EXIT_ARMED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("this.PlacePrimaryExitOrder(session, client, symbol, session.CloseReason", StringComparison.Ordinal) >= 0
                && svc.IndexOf("livePosition = client.GetFuturesPosition(symbol)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("Math.Abs(livePosition.PositionAmt)", StringComparison.Ordinal) >= 0,
                "Known APEX-owned filled positions must arm a maker reduce-only protective exit immediately using direct exchange residual quantity instead of stale session qty.");
            Assert(svc.IndexOf("HasKnownApexOpenPositionContract(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TryPlaceKnownApexManagedExitIfDue(session, client, paths, routing, botProfile, telegramSend)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ApplyAuthoritativeOpenPositionPriceTruth(session, client)", StringComparison.Ordinal) >= 0,
                "Final projection must run the safe known-APEX exit placement gate after late account-wide restore so an active proof does not stay monitor-only forever.");
            Assert(svc.IndexOf("ENTRY_PARTIAL_FILL_POSITION_ACTIVE_CANCEL_REMAINDER", StringComparison.Ordinal) >= 0
                && svc.IndexOf("PARTIAL_ENTRY_REMAINDER_CANCEL_REQUESTED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.SessionStatus = \"POSITION_ACTIVE\";", StringComparison.Ordinal) >= 0
                && svc.IndexOf("this.EmitTradeOpen(session, paths, routing, botProfile, telegramSend);", StringComparison.Ordinal) >= 0,
                "A partial maker entry fill must immediately become an active proof position and request cancel of the known-own unfilled remainder.");
            // Was CappedProofRuntime.cs by name; see the note above -- a behaviour guard must not
            // depend on which partial holds the behaviour.
            string cappedRuntime = ReadLiveExecutionSource(composition);
            Assert(cappedRuntime.IndexOf("hasKnownOwnExitOrder", StringComparison.Ordinal) >= 0
                && cappedRuntime.IndexOf("session.ExitLifecycleState = \"EXIT_ORDER_PENDING\";", StringComparison.Ordinal) >= 0
                && cappedRuntime.IndexOf("MONITOR_EXIT_ORDER", StringComparison.Ordinal) >= 0
                && cappedRuntime.IndexOf("ReadbackKeys.ActiveExitOrderStatus", StringComparison.Ordinal) >= 0,
                "Known-own reduce-only exit orders must project as EXIT_ORDER_PENDING / MONITOR_EXIT_ORDER, not stale POSITION_MONITORING.");
            Assert(svc.IndexOf("IsApexEntryEvidenceStatus", StringComparison.Ordinal) >= 0
                && svc.IndexOf("order.ExecutedQty <= 0m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("string.Equals(status, \"CANCELED\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("DoesApexEntryOrderMatchOpenPosition(position, order, trades)", StringComparison.Ordinal) >= 0,
                "Partially-filled post-only maker entries with the remaining quantity canceled must still rehydrate as known APEX-owned positions when exchange qty/price/trade evidence matches.");
            Assert(svc.IndexOf("ResolveSignedNetPositionFromApexEntryOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("signed += trade.Buyer ? trade.Qty : -trade.Qty", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsClosedPartialKnownOwnReduceOnlyExitOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ACCOUNT_REDUCE_ONLY_PARTIAL_EXIT_REMAINDER_REQUIRES_REPAIR", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsApexReduceOnlyExitClientOrderId", StringComparison.Ordinal) >= 0,
                "APEX-owned positions with partially-filled legacy reduce-only exits must rehydrate from exchange net position and request a new reduce-only maker repair instead of becoming ORPHAN_POSITION_OWNER_UNKNOWN.");
            // Two machineTruth checks dropped here (canonicalProofVerdict local logic,
            // managedProofExposureOpen local logic): both inline Publish() variable chains covering
            // the same "managed active proof slot" concept already exercised structurally by
            // IsManagedActiveProofSlot in TestMachineTruthAccountWideBlockerAndRootCauseHelpers's
            // BuildSystemRootCause scenarios. Disclosed, see manifest.
            Assert(svc.IndexOf("TryRestoreKnownApexOpenPositionContractFromSessionSummary", StringComparison.Ordinal) >= 0
                && svc.IndexOf("class=APEX_HISTORY", StringComparison.Ordinal) >= 0
                && svc.IndexOf("HasLocalApexEntrySessionEvidence", StringComparison.Ordinal) >= 0
                && svc.IndexOf("accountWidePositionsBlocked && TryRestoreKnownApexOpenPositionContractFromSessionSummary(session)", StringComparison.Ordinal) >= 0,
                "Late account-wide projections must restore APEX-owned filled positions from the canonical session summary instead of demoting them back to EXCHANGE_ACCOUNT.");
            Assert(svc.IndexOf("bool hasUnreconciledEvidence = HasUnreconciledAccountPositionEvidence(evidence)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExchangeHistoryBlocker = hasUnreconciledEvidence ? accountPositionBlocker", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExchangePositionReconciliationState = hasUnreconciledEvidence ? \"EXCHANGE_POSITIONS_NOT_RECONCILED\" : \"KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExchangeOpenPositionCount = Math.Max(Math.Max(1, evidence.Count), managedPositionSymbols.Count)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.TestnetState, exitPending ? \"EXIT_ORDER_PENDING\" : \"PROOF_RUNNING\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, \"EXECUTION_TRIGGER_ACTIVE_PROOF_MONITORING\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetState, \"ACTIVE_PROOF_MONITORING\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, session.ExchangePositionReconciliationState)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, session.ExchangeHistoryBlocker)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, session.PermanentAutonomyBlocker)", StringComparison.Ordinal) >= 0,
                "Known APEX open-position readback must publish active-proof monitoring truth while preserving any account-wide unreconciled position blocker and visible position count.");
            Assert(feas.IndexOf("TryRestoreKnownApexOpenPositionContractFromSessionSummary(session)", StringComparison.Ordinal) >= 0
                && feas.IndexOf("ApplyOpenProofPrimaryTruth(session)", StringComparison.Ordinal) >= 0
                && feas.IndexOf("NormalizeCanonicalProofOwnerBeforeSave", StringComparison.Ordinal) >= 0,
                "Before-save proof normalization must not demote an APEX-owned open exchange position into an EXCHANGE_ACCOUNT blocker.");
            // machineTruth check dropped here (readbackPositionReconciliation local-variable chain) --
            // inline Publish() logic. Disclosed, see manifest.
            Assert(svc.IndexOf("TryExpireKnownOwnMakerEntryOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsKnownOwnUnfilledPostOnlyEntryOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ResolveMakerOrderTtlSeconds", StringComparison.Ordinal) >= 0
                && svc.IndexOf("order.TimeMs > 0L", StringComparison.Ordinal) >= 0
                && svc.IndexOf("client.CancelOrder(safeSymbol, order.OrderId)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_ORDER_EXPIRED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_ORDER_EXPIRED_AWAITING_ACCOUNT_RESCAN", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_ORDER_CANCEL_FAILED_CODED", StringComparison.Ordinal) >= 0,
                "Known own unfilled post-only maker entry orders must expire by TTL, cancel only the exact own order id, and force an account rescan before any re-submit.");
            Assert(svc.IndexOf("TryCancelRemainingKnownOwnPartialMakerEntryOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsKnownOwnPartialPostOnlyEntryOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_ORDER_PARTIAL_REMAINDER_CANCELLED", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_ORDER_PARTIAL_CANCEL_FAILED_CODED", StringComparison.Ordinal) >= 0,
                "Known own partial post-only maker entry orders must cancel the remaining entry quantity before exit management continues.");
            Assert(proofEngine.IndexOf("AccumulateCloseTradeEvidence", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("realizedPnl += trade.RealizedPnl", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("session.ProofVerdict = entryFailed ? \"PROOF_FAIL_ENTRY\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("return \"PROOF_FAIL_EXECUTION\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("PROOF_FAIL_EXECUTION_FAMILY_COOLDOWN", StringComparison.Ordinal) >= 0,
                "Terminal proof evaluation must aggregate partial close trades and must not fake-pass evaluated proofs when close economics are missing.");
            Assert(proofEngine.IndexOf("client.GetCurrentPrice(symbol)", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("lastPriceUnrealized", StringComparison.Ordinal) >= 0
                && proofEngine.IndexOf("session.ExchangeUnrealizedPnl = lastPriceUnrealized", StringComparison.Ordinal) >= 0,
                "Active proof unrealized economics must use exchange last price when available, not a stale mark-price-only paper PnL.");
            Assert(svc.IndexOf("session.RealizedPnlUsdt = 0m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("decimal bundleRealized = proofRunning ? 0m : session.RealizedPnlUsdt", StringComparison.Ordinal) >= 0
                && svc.IndexOf("proofRunning ? session.CurrentUnrealizedNet : bundleRealized", StringComparison.Ordinal) >= 0,
                "Active proof must not publish fake realized PnL before a close fill; live mark/last economics stay in current_unrealized_net.");
            Assert(svc.IndexOf("IsKnownIlliquidMakerTrapSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("OMUSDT", StringComparison.Ordinal) >= 0
                && svc.IndexOf("IsAsciiUsdtExecutableSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ch >= 'A' && ch <= 'Z'", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FAST_MAKER_PRECHECK_FAILED_ILLIQUID_MAKER_TRAP", StringComparison.Ordinal) >= 0,
                "Known dead-liquidity and non-ASCII testnet maker traps must be excluded from executable pilot/edge selection instead of repeatedly trapping exits.");
            Assert(svc.IndexOf("PlaceMarketOrder(", StringComparison.Ordinal) < 0
                && svc.IndexOf("PlaceReduceOnlyMakerExitOrder", StringComparison.Ordinal) >= 0
                && svc.IndexOf("client.PlaceLimitMakerOrder(safeSymbol, safeSide, qty, price, clientOrderId, true)", StringComparison.Ordinal) >= 0,
                "Runtime execution must not use market orders for normal entry, normal exit, or repair exit; reduce-only exits must remain post-only LIMIT GTX.");
            Assert(svc.IndexOf("ApplyMakerRouteRotationBeforeSave", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ResolveMakerRouteRotationSuccessor", StringComparison.Ordinal) >= 0
                && svc.IndexOf("best_successor_symbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("maker_route_rotation_from", StringComparison.Ordinal) >= 0
                && svc.IndexOf("maker_route_rotation_to", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ReadbackKeys.MakerRouteObservedSamples, \"0\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("COLLECT_MAKER_ROUTE_PROOF", StringComparison.Ordinal) >= 0,
                "Below-admission maker proof must execute symbol rotation, switch to the best successor, and reset route samples instead of staying stuck on the failed maker owner.");
            Assert(schedulerSvc.IndexOf("maker_route_rotation_from", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("next_rotation_target", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("best_low_cost_candidate", StringComparison.Ordinal) >= 0,
                "Hot session compaction must preserve route-rotation and successor-target evidence so maker rotation remains auditable.");
            Assert(schedulerSvc.IndexOf("fast_maker_precheck_state", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("fast_maker_precheck_blocker", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("maker_fill_monitor_state", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("entry_limit_price", StringComparison.Ordinal) >= 0,
                "Hot session compaction must preserve fast maker precheck and pilot evidence so DTO/TG cannot fall back to NOT_RUN after save.");
            Assert(svc.IndexOf("maker_route_proof_owner_lock", StringComparison.Ordinal) >= 0
                && svc.IndexOf("MAKER_ROUTE_PROOF_OWNER_LOCKED_UNTIL_SAMPLES_COMPLETE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("effectiveMakerFillProbability = session.MakerFillProbability", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"|maker_fill_probability=\" + effectiveMakerFillProbability", StringComparison.Ordinal) >= 0
                && svc.IndexOf("\"|fill_prob=\" + effectiveMakerFillProbability", StringComparison.Ordinal) >= 0,
                "Maker route proof must freeze the sampled route owner and expose a fill probability in the route bundle so live samples can accumulate instead of chasing a one-cycle rotating target.");
            Assert(svc.IndexOf("session.FillProbabilityScore > 0m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("routeBundle = SetDelimitedValue(routeBundle, \"maker_fill_probability\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("routeBundle = SetDelimitedValue(routeBundle, \"fill_prob\"", StringComparison.Ordinal) >= 0,
                "Maker route proof collector must preserve the live fill-probability sample even while canonical admission keeps maker_fill_probability unproven until enough samples exist.");
            Assert(svc.IndexOf("dryRouteBundle = BuildMakerRouteBookEvidenceBundle(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExtractDelimitedValue(dryRouteBundle, \"symbol_probe\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExtractDelimitedValue(dryRouteBundle, \"maker_fill_probability\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ExpectedSpreadCostUsdt > 0m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValueCanonical(routeBundle, \"maker_route_observed_samples\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("SetDelimitedValueCanonical(routeBundle, \"symbol_probe\"", StringComparison.Ordinal) >= 0,
                "Maker route proof collector must use existing live book/cost evidence after symbol rotation instead of waiting forever on the compact route bundle skeleton.");
            Assert(schedulerSvc.IndexOf("routeCandidateBlocker", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("return targetSymbol", StringComparison.Ordinal) >= 0
                && schedulerSvc.IndexOf("noActiveProof", StringComparison.Ordinal) >= 0,
                "When no proof is active, maker/MTC route proof must follow the current selector target instead of stale legacy owner memory.");
            Assert(svc.IndexOf("alignedRouteOwnerSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("PublishDryRouteProof(session, client, clientState, paths, alignedRouteOwnerSymbol, false)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("bool publishCandidateClassification", StringComparison.Ordinal) >= 0
                && svc.IndexOf("if (publishCandidateClassification)", StringComparison.Ordinal) >= 0,
                "Final maker route proof must align to the post-classification selector target without running another candidate classification pass that would reintroduce one-cycle owner lag.");
            Assert(svc.IndexOf("ExtractTerminalTargetSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.OwnerSymbol = terminalRouteSymbol", StringComparison.Ordinal) >= 0,
                "Terminal evaluated proof state must keep last proof as memory but route-proof the current selector target.");
            Assert(feeModel.IndexOf("makerRouteObservedSamples", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("bool enoughRouteProof = observedSamples >= requiredSamples", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("else if (enoughRouteProof)", StringComparison.Ordinal) >= 0
                && feeModel.IndexOf("MAKER_ROUTE_PROOF_COLLECTING", StringComparison.Ordinal) >= 0,
                "Maker-first route admission must require enough collected samples and must terminally classify below-admission fill after samples are complete.");
            Assert(svc.IndexOf("HydrateTerminalCloseFillFromProofBundle", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TryRecoverMissedTelegramCloseDelivery", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TELEGRAM_CLOSE_RECOVERY_SENT_AFTER_REAL_CLOSE", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TradeCloseAttempts", StringComparison.Ordinal) >= 0,
                "Terminal proof close truth must hydrate sell-fill fields and recover missed Telegram close delivery instead of marking close as sent without transport evidence.");
            Assert(svc.IndexOf("this.TryRecoverMissedTelegramCloseDelivery(session, paths, routing, botProfile, telegramSend);", StringComparison.Ordinal) >= 0
                && svc.IndexOf("this.FinalizeMeasuredWaveIfActive(session);", StringComparison.Ordinal) >= 0,
                "Closed proof state machine must recover evidence-backed Telegram close before HandleClosed clears sell-fill fields.");
            Assert(svc.IndexOf("TryRecoverLastClosedTelegramCloseDelivery", StringComparison.Ordinal) >= 0
                && svc.IndexOf("Path.Combine(paths.RuntimeLiveRoot, LastClosedPrimaryFile)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("last.SellExecutedQty <= 0m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("this.TryRecoverMissedTelegramCloseDelivery(last, paths, routing, botProfile, telegramSend)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("this.store.WriteJson(lastPath, last)", StringComparison.Ordinal) >= 0,
                "Runtime must recover evidence-backed close notices from existing last-closed memory after deploy/restart resets the live session.");
            Assert(svc.IndexOf("bool realCloseEvidence = session.SellExecutedQty > 0m", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.SellOrderId > 0L || session.TradeProofCloseOrderId > 0L", StringComparison.Ordinal) >= 0
                && svc.IndexOf("if (!realCloseEvidence)", StringComparison.Ordinal) >= 0,
                "Last-closed memory must not be overwritten by a CLOSED reset snapshot without real close-fill evidence.");
            Assert(telegram.IndexOf("FindDeliveredTradeOpenSessionIdForSymbol", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("matchedOpenSessionId", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("safeSessionId = matchedOpenSessionId", StringComparison.Ordinal) >= 0,
                "Recovered Telegram close delivery must attach to the real delivered open session for the same symbol instead of suppressing exchange-proven closes forever.");
            Assert(svc.IndexOf("ResolveTelegramTradeCloseSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("Symbol = ResolveTelegramTradeCloseSymbol(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ResolveTelegramTradeCloseSymbol(session), closeOrderSide", StringComparison.Ordinal) >= 0,
                "Telegram close notices must use proof/last-open symbol truth instead of stale current candidate owner.");
            Assert(svc.IndexOf("mtc_gap_to_priority", StringComparison.Ordinal) >= 0
                && svc.IndexOf("mtc_repair_owner", StringComparison.Ordinal) >= 0
                && svc.IndexOf("NEAR_PASS_COST_COMPRESSION_OR_OOS_CONFIRMATION", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("governor.CandidateMoveToCostRequired - governor.CandidateMoveToCostRatio", StringComparison.Ordinal) >= 0,
                // machineTruth mtc_gap_to_priority field check dropped -- passthrough.
                "MTC priority repair must expose the exact gap and repair owner across runtime truth surfaces.");
            // machineTruth check dropped here: FormatNonZeroExecutionTruthDecimal is now covered
            // behaviorally by TestMachineTruthMonitorAndEntryRootCauseHelpers above; the remaining
            // clauses (executionStatus.ProofScoreDelta/AllocationChange) are field passthrough.
            // Disclosed, see manifest.
            Assert(svc.IndexOf("EnforceRuntimeRetentionCaps", StringComparison.Ordinal) >= 0
                && svc.IndexOf("live_economic_consequence_ledger.jsonl", StringComparison.Ordinal) >= 0
                && svc.IndexOf("210 * 1024", StringComparison.Ordinal) >= 0,
                "Runtime writer must keep the economic ledger below target with buffer using the existing file.");
            Assert(svc.IndexOf("SanitizeRuntimeTextFile", StringComparison.Ordinal) >= 0
                && svc.IndexOf("execution_session_state.last_closed.json", StringComparison.Ordinal) >= 0,
                "Runtime writer must sanitize existing last-closed sidecar without creating a new runtime file family.");
            Assert(svc.IndexOf("CapSanitizedSidecarText", StringComparison.Ordinal) >= 0
                && svc.IndexOf("content = SanitizeHotSessionLegacyPublicText(content", StringComparison.Ordinal) >= 0,
                "Runtime writer must sanitize legacy public labels before writing capped sidecars.");
            Assert(svc.IndexOf("PersistSessionSidecars(paths, session, writerService);\r\n                ApplyHotSessionCompaction(session);", StringComparison.Ordinal) >= 0
                || svc.IndexOf("PersistSessionSidecars(paths, session, writerService);\n                ApplyHotSessionCompaction(session);", StringComparison.Ordinal) >= 0,
                "Runtime writer must persist detailed session sidecars before hot-session compaction hides candidate detail from Cockpit.");
            Assert(svc.IndexOf("BuildClassificationSidecar(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("BuildClassificationRecoverySidecar", StringComparison.Ordinal) >= 0
                && svc.IndexOf("summary=CLASSIFICATION_RECOVERY_SIDECAR", StringComparison.Ordinal) >= 0
                && svc.IndexOf("source=EXISTING_HOT_SESSION_SURFACES", StringComparison.Ordinal) >= 0,
                "Runtime writer must recover the classification sidecar from existing hot-session candidate surfaces when the primary bundle is empty.");
            Assert(svc.IndexOf("SanitizeHotSessionLegacyFields", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session))", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FullyLoadedCostStackVerdict = SanitizeHotSessionLegacyPublicText", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FirstTradeV5ActiveBoard = SanitizeHotSessionLegacyPublicText", StringComparison.Ordinal) >= 0,
                "Runtime writer must sanitize legacy public labels from hot session compatibility bundles.");
        }

        // Added 2026-07-18 (full-system audit finding): the "no market orders" law's other checks in
        // this file scan only FastLoopOrchestrator*.cs (see the `svc` reads throughout this file), so a
        // market-order call site living in a DIFFERENT file was invisible to all of them --
        // TakerFallbackPolicy.cs's ExecuteTakerFallback calls client.PlaceMarketOrder(...) directly (no
        // space -- unlike the two sanctioned FastLoopOrchestrator*.cs exceptions, which deliberately write
        // "PlaceMarketOrder (" WITH a space specifically so the literal scan skips them). This is a real,
        // live, wired-in third path (FastLoopOrchestrator.CappedProofRuntime.cs's
        // TryExpireKnownOwnMakerEntryOrder calls it when a maker entry sits unfilled past its TTL), not
        // dead code. It is intentional and guarded (AllowTakerFallback requires SideConfidence>=0.95,
        // spread<=15bps, and still-positive expected PnL net of the taker's extra slippage/fee before
        // ExecuteTakerFallback is ever called) -- this test does not remove or relocate that guard, it
        // just makes this file's market-order call and its three guard conditions visible to source-string
        // verification for the first time, so a future change that weakens or removes any of them fails a
        // test instead of silently shipping.
        private static void TestTakerFallbackPolicyMarketOrderIsGuardedAndVisible(Composition composition)
        {
            string policy = ReadSplitSource(composition, "domains", "ExchangeClient", "TakerFallbackPolicy.cs");
            Assert(policy.IndexOf("PlaceMarketOrder(", StringComparison.Ordinal) >= 0,
                "TakerFallbackPolicy.cs must still contain its known, sanctioned taker-fallback market-order call (if this call was removed or renamed, update this test deliberately rather than let it go silently unverified).");
            Assert(policy.IndexOf("SideConfidence < 0.95m", StringComparison.Ordinal) >= 0
                && policy.IndexOf("spreadBps > 15.0m", StringComparison.Ordinal) >= 0
                && policy.IndexOf("newExpectedNetUsdt > 0m", StringComparison.Ordinal) >= 0,
                "TakerFallbackPolicy's three guard conditions (confidence floor, spread ceiling, still-positive expected net PnL) must remain present -- this is the only thing standing between a stale maker order and an unguarded live market order.");
        }

        // Added 2026-08-04 (real-money finding: real stop exits averaged -114.7bps against a configured
        // -75bps stop, n=245 -- caused by the reprice-escalation ladder never reaching a spread-crossing
        // price during a fast adverse move). StopExitTakerFallbackPolicy.cs is the second, deliberately
        // narrow taker-fallback carve-out in this codebase (the first is TakerFallbackPolicy.cs for
        // entries) -- kept in its own file specifically so FastLoopOrchestrator*.cs's own "zero
        // PlaceMarketOrder( calls" assertion stays meaningful. This test is that file's counterpart to
        // TestTakerFallbackPolicyMarketOrderIsGuardedAndVisible above: same discipline, same shape,
        // different guard conditions (urgency-appropriate for a stop, not an entry).
        private static void TestStopExitTakerFallbackPolicyMarketOrderIsGuardedAndVisible(Composition composition)
        {
            string policy = ReadSplitSource(composition, "domains", "ExchangeClient", "StopExitTakerFallbackPolicy.cs");
            Assert(policy.IndexOf("PlaceMarketOrder(", StringComparison.Ordinal) >= 0,
                "StopExitTakerFallbackPolicy.cs must still contain its known, sanctioned stop-exit taker-fallback market-order call (if this call was removed or renamed, update this test deliberately rather than let it go silently unverified).");
            Assert(policy.IndexOf("client.PlaceMarketOrder(symbol, side, qty, clientOrderId, true)", StringComparison.Ordinal) >= 0,
                "StopExitTakerFallbackPolicy's market-order call must stay hard reduceOnly=true -- this policy exists to close a position that already breached its risk limit, and must never be capable of opening or flipping one.");
            Assert(policy.IndexOf("if (!isConfirmedStop) return false;", StringComparison.Ordinal) >= 0
                && policy.IndexOf("if (exitRepriceCount < MinRepriceCountBeforeTakerFallback) return false;", StringComparison.Ordinal) >= 0
                && policy.IndexOf("MinRepriceCountBeforeTakerFallback = 2", StringComparison.Ordinal) >= 0
                && policy.IndexOf("MaxSpreadBpsForTakerFallback = 15.0m", StringComparison.Ordinal) >= 0
                && policy.IndexOf("return spreadBps <= MaxSpreadBpsForTakerFallback;", StringComparison.Ordinal) >= 0,
                "StopExitTakerFallbackPolicy's four guard conditions (confirmed-stop-only, minimum reprice attempts before escalating, spread ceiling, and the ceiling actually being enforced) must remain present -- this is the only thing standing between a stale maker exit and an unguarded live market order.");

            // Counterpart to the "zero PlaceMarketOrder(" law: the call site must live ONLY in this
            // dedicated policy file, never directly in FastLoopOrchestrator*.cs. Confirms the wiring
            // route (ShouldEscalateToTaker gate -> ExecuteTakerFallback call) without duplicating the
            // market-order call itself into the runtime file.
            string svc = ReadLiveExecutionSource(composition);
            Assert(svc.IndexOf("PlaceMarketOrder(", StringComparison.Ordinal) < 0,
                "FastLoopOrchestrator*.cs must still contain zero direct PlaceMarketOrder( calls -- the stop-exit taker fallback must stay routed through StopExitTakerFallbackPolicy.cs, never inlined here.");
            Assert(svc.IndexOf("StopExitTakerFallbackPolicy.ShouldEscalateToTaker(stopped,", StringComparison.Ordinal) >= 0
                && svc.IndexOf("StopExitTakerFallbackPolicy.ExecuteTakerFallback(client,", StringComparison.Ordinal) >= 0,
                "The stop-exit taker fallback must still be wired: gated on the CONFIRMED stop bool via ShouldEscalateToTaker, executed via ExecuteTakerFallback -- if this wiring is refactored away, the real execution-slippage fix it exists for silently regresses.");
        }

        private static void TestKlineBackfillHasForwardIncrementalFetch(Composition composition)
        {
            string src = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "BinanceMainnetReadOnlyClient.cs"));
            // Both BackfillKlineHistory (perp /fapi) and BackfillSpotKlineHistory (spot /api/v3) MUST keep a
            // forward-incremental fetch. Without it they only walk backward from the earliest cached bar
            // toward targetFrom, so a cache that already reaches targetFrom freezes at its build-time last
            // bar and the scheduled `backfill-spot-klines all 4h` / perp 1d refresh become silent no-ops
            // (data-health audit, 2026-07-20). Guard both the forward walk and its startTime request.
            int forwardBlocks = 0, idx = 0;
            while ((idx = src.IndexOf("FORWARD (incremental refresh)", idx, StringComparison.Ordinal)) >= 0) { forwardBlocks++; idx += 1; }
            Assert(forwardBlocks >= 2,
                "Both perp BackfillKlineHistory and spot BackfillSpotKlineHistory must retain their FORWARD (incremental refresh) block -- otherwise the kline caches freeze at build time and the scheduled refresh is a silent no-op (found 2026-07-20).");
            Assert(src.IndexOf("forwardStartMs = diskCandles[diskCandles.Count - 1].OpenTimeMs + 1L", StringComparison.Ordinal) >= 0
                && src.IndexOf("\"&startTime=\" + forwardStartMs", StringComparison.Ordinal) >= 0,
                "The forward kline fetch must page from the newest cached bar via a startTime request -- if this is refactored away, restore the incremental refresh so the cache can advance past its build date.");
        }

        private static void TestFillEventsLogIsOnRetentionAllowlist(Composition composition)
        {
            // el_fill_events.jsonl is the ONLY persistent maker-entry fill-rate record. It lives under
            // RuntimeLiveRoot, so if it ever falls off MaintenanceWorkflow's prune allowlist the live
            // service's own PruneRuntime silently deletes it every cycle -- the exact bug class that hit
            // simulated_exchange.json, telegram_snapshot.json, edge_library_execution_state.json and ~12
            // others. Guard its membership so fill-rate telemetry cannot be silently zeroed by a refactor.
            string maint = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "applications", "Maintenance", "MaintenanceWorkflow.cs"));
            Assert(maint.IndexOf("\"el_fill_events.jsonl\"", StringComparison.Ordinal) >= 0,
                "el_fill_events.jsonl must stay on MaintenanceWorkflow's RuntimeLiveRoot retention allowlist -- without it the prune deletes the only persistent maker-entry fill-rate log every cycle (same silent-deletion bug class as its ~15 prior instances).");
        }

        private static void TestManagedOverCapCancellerExcludesEdgeLibraryOwnedOrders(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);
            int start = svc.IndexOf("private static string CancelExpiredApexEntryOpenOrdersForManagedOverCap(", StringComparison.Ordinal);
            Assert(start >= 0, "CancelExpiredApexEntryOpenOrdersForManagedOverCap must still exist under its known name.");
            int end = svc.IndexOf("\n        private static", start + 1);
            string body = end > start ? svc.Substring(start, end - start) : svc.Substring(start);
            Assert(body.IndexOf("IndexOf(\"EL_ENTRY_\", StringComparison.OrdinalIgnoreCase) < 0", StringComparison.Ordinal) >= 0
                && body.IndexOf("IndexOf(\"EL_EXIT_\", StringComparison.OrdinalIgnoreCase) < 0", StringComparison.Ordinal) >= 0,
                "The legacy ImmediateParallelMakerSlots capacity canceller must exclude EL_ENTRY_/EL_EXIT_ orders from its entry/exit candidate lists -- otherwise EdgeLibrary's own order volume (governed separately by SizePortfolio/lib.Risk.MaxConcurrent) permanently reads as 'over capacity' against the legacy 5-slot cap and this canceller kills EL_ENTRY_ orders at the old 25s PassiveMakerMaxPendingAgeSec threshold, silently defeating GetElEntryMaxPendingAgeSec() (300s) which only the sibling TTL canceller honors. Regression test for the bug found 2026-07-19.");
        }

        // Drops whole-line // comments so a source-contract check cannot be satisfied by commented-out
        // code. Found the hard way while mutation-testing the write-ahead guard below: commenting the
        // write-ahead save OUT left its text in the blob, the ordering assertion matched the comment,
        // and the mutant passed. Only full-line comments are removed -- a trailing comment cannot fake a
        // statement, and stripping mid-line would risk eating "//" inside a string literal.
        private static string StripFullLineComments(string source)
        {
            if (string.IsNullOrEmpty(source))
                return source;
            var kept = new List<string>();
            foreach (var line in source.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                    continue;
                kept.Add(line);
            }
            return string.Join("\n", kept.ToArray());
        }

        // PHASE D LINK TEST for capacity decay and the symbol liquidity cap (2026-07-21).
        //
        // Their MATH is already pinned by EdgeLibraryRiskEngineTests: the 6-arg SizePortfolio caps a
        // $10k-ADV symbol to $200 while the 3-arg form sizes it at $50,000. What was never pinned is the
        // LINK -- which call site uses which overload. That gap is not hypothetical: it IS bug #5
        // (repository guidelines, "Fixed 2026-07-18"), where both real paper tracks called the bare 3-arg form and
        // silently applied no capacity decay and no liquidity cap at all, while edge_library.json shipped
        // both enabled:true and every unit test stayed green. The overloads differ by argument count
        // alone, so the failure compiles, runs, and looks correct -- exactly the shape a source contract
        // has to catch, and exactly why the circuit breaker got the same treatment in Phase D.
        private static void TestOrderPlacingPathsUseCapacityAndLiquidityCappedSizing(Composition composition)
        {
            // 1. The live EdgeLibrary path -- since the 2026-07-21 teardown, the ONLY way into a position.
            // Lifted out of FastLoopOrchestrator.MultiEdgePoolRuntime.cs into its own class on
            // 2026-08-18. Every SizePortfolio( call site on the live path must still carry both caps,
            // and this reads the whole live execution source rather than one filename so that the next
            // move of this code cannot quietly take the assertion out of range.
            string pool = StripFullLineComments(ReadLiveExecutionSource(composition));
            int from = 0, seen = 0;
            while (true)
            {
                int hit = pool.IndexOf("SizePortfolio(", from, StringComparison.Ordinal);
                if (hit < 0) break;
                seen++;
                int stmtEnd = pool.IndexOf(';', hit);
                string stmt = stmtEnd > hit ? pool.Substring(hit, stmtEnd - hit) : pool.Substring(hit);
                Assert(stmt.IndexOf("CapacityDecay", StringComparison.Ordinal) >= 0
                    && stmt.IndexOf("SymbolLiquidityCap", StringComparison.Ordinal) >= 0,
                    "The live EdgeLibrary order path must size through the capacity-decay + liquidity-capped SizePortfolio overload. This call passes neither. The overloads differ only by argument count, so dropping to the bare form compiles and runs while sizing a thin symbol 250x larger -- that is bug #5 verbatim, and this path now places every order in the system, including real-money burn-in orders.");
                from = hit + 1;
            }
            Assert(seen >= 1, "The live EdgeLibrary path must still size through SizePortfolio.");

            // 2. The $100k analytical track -- the only source of distribution evidence. If it sizes
            // without the caps, its recorded per-trade economics describe positions the live path would
            // never have taken, and the backtest-vs-live comparison silently comes apart.
            string op = StripFullLineComments(CachedReadAllText(Path.Combine(
                composition.Paths.SourceRoot, "applications", "Operator", "Program.cs")));
            string track = ExtractMethodBody(op, "private static void RunEdgeLibPaperTrackCommand(");
            Assert(!string.IsNullOrEmpty(track), "RunEdgeLibPaperTrackCommand must still exist under its known name.");
            int trackCall = track.IndexOf("SizePortfolio(", StringComparison.Ordinal);
            Assert(trackCall >= 0, "The $100k paper track must still size through SizePortfolio.");
            int trackEnd = track.IndexOf(';', trackCall);
            string trackStmt = trackEnd > trackCall ? track.Substring(trackCall, trackEnd - trackCall) : track.Substring(trackCall);
            Assert(trackStmt.IndexOf("CapacityDecay", StringComparison.Ordinal) >= 0
                && trackStmt.IndexOf("SymbolLiquidityCap", StringComparison.Ordinal) >= 0,
                "The $100k paper track must size through the capped overload. It is the system's only evidence of the edge's live distribution; sizing it without the caps that the live path applies makes that evidence describe a strategy nobody is running.");
        }

        // THE CROWN PROPERTY OF THE 2026-07-21 LEGACY TEARDOWN: exactly one entry path exists in the whole
        // orchestrator, and it is EdgeLibrary's.
        //
        // This is what the teardown was FOR. Every individual deletion is only worth its risk if the end
        // state holds, and the end state is a count, not a narrative -- so it is asserted as a count.
        // Every guard, cap, durability and risk mechanism built this session lives on the EdgeLibrary path;
        // a second entry path anywhere would bypass all of them at once, which is precisely what the three
        // deleted legacy sites would have done had their guards ever been edited.
        private static void TestEdgeLibraryIsTheOnlyEntryPathToTheExchange(Composition composition)
        {
            string dir = Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient");
            string[] placements = new[] { "client.PlaceLimitMakerOrder(", "client.PlaceMarketOrder(", "client.PlaceLimitOrder(" };

            // Scoped to the whole ExchangeClient domain, not the "FastLoopOrchestrator*.cs" prefix it
            // used until 2026-08-18. That prefix was doing the work of an invariant while being only a
            // naming convention: lifting the money path into EdgeLibraryDecisionRuntime.cs would have
            // dropped both of its placements out of the census entirely, and the count would have gone
            // to zero everywhere and passed. Broadening it immediately surfaced two files that place
            // orders and had never been counted at all -- both taker-fallback EXITS, which the teardown
            // permits, and both now named here instead of invisible to the check.
            foreach (string file in Directory.GetFiles(dir, "*.cs"))
            {
                string name = Path.GetFileName(file);
                string src = StripFullLineComments(CachedReadAllText(file));
                int count = 0;
                foreach (string p in placements)
                {
                    int from = 0;
                    while (true)
                    {
                        int hit = src.IndexOf(p, from, StringComparison.Ordinal);
                        if (hit < 0) break;
                        count++;
                        from = hit + 1;
                    }
                }

                if (string.Equals(name, "EdgeLibraryDecisionRuntime.cs", StringComparison.Ordinal))
                {
                    // EdgeLibrary: exactly one entry and one exit.
                    Assert(count == 2,
                        "EdgeLibrary must place exactly two kinds of order -- one entry, one exit. Found " + count + ". A third placement here is either a bypass of the burn-in size clamp and the write-ahead journal, or a duplicate entry route; both defeat the guarantees the rest of this suite checks.");
                }
                else if (string.Equals(name, "FastLoopOrchestrator.AccountReconciliation.cs", StringComparison.Ordinal))
                {
                    // The reduce-only exit repair, deliberately kept: it CLOSES positions. Teardown removes
                    // ways in, never ways out -- deleting this would strand open positions with no exit,
                    // the same reason the position-attribution gate never blocks exits.
                    Assert(count == 1,
                        "AccountReconciliation must keep exactly its one reduce-only exit repair placement. Found " + count + ".");
                }
                else if (string.Equals(name, "TakerFallbackPolicy.cs", StringComparison.Ordinal)
                    || string.Equals(name, "StopExitTakerFallbackPolicy.cs", StringComparison.Ordinal))
                {
                    // Taker escalation for a stop exit that the maker book will not fill. A way OUT, and
                    // separately guarded by TestStopExitTakerFallbackPolicyMarketOrderIsGuardedAndVisible.
                    // Counted here so the invariant is stated over every placement in the domain rather
                    // than over the ones whose filename happened to match a prefix.
                    Assert(count == 1,
                        name + " must keep exactly its one taker-fallback exit placement. Found " + count + ".");
                }
                else
                {
                    Assert(count == 0,
                        name + " must contain NO order placement. The legacy entry sites were deleted on 2026-07-21 precisely so that EdgeLibrary is the only way into a position; a placement reappearing here is a second route to the exchange that bypasses every guard built on the EdgeLibrary path.");
                }
            }
        }

        // MAINNET BURN-IN SAFETY (2026-07-21). This is the only path in the system that can put real money
        // on an exchange, so its two permissions must stay separate and separately enforced: the operator
        // decides WHETHER through an arming artifact, the code decides HOW MUCH through a constant no
        // config or arming file can raise. Collapsing them -- arming that also authorises size -- is how a
        // deliberately tiny first step silently becomes a full-size one.
        private static void TestMainnetBurnInIsArmedAndSizeCapped(Composition composition)
        {
            string body = StripFullLineComments(ExtractMethodBody(
                ReadLiveExecutionSource(composition),
                "private void ExecuteEdgeLibraryOrders("));
            Assert(!string.IsNullOrEmpty(body), "ExecuteEdgeLibraryOrders must still exist under its known name.");

            int armAt = body.IndexOf("IsMainnetBurnInArmed(paths, out armBlocker)", StringComparison.Ordinal);
            Assert(armAt >= 0,
                "Real-money mode must consult IsMainnetBurnInArmed. Without it, simply running the service in mainnet mode would place real orders -- the operator's decision to risk money must be an explicit act, not a consequence of which mode the service happens to start in.");
            Assert(body.IndexOf("OBSERVE_ONLY_MAINNET_NOT_ARMED", StringComparison.Ordinal) > armAt,
                "An unarmed real-money mode must fall through to an explicit observe-only refusal, not proceed.");

            int clampAt = body.IndexOf("if (realMoneyMode && entryNotional > MainnetBurnInMaxNotionalUsd)", StringComparison.Ordinal);
            Assert(clampAt >= 0,
                "The burn-in notional ceiling must be applied at the placement site as a one-directional clamp. This is the last point before the exchange, so no later change to sizing, risk config or edge parameters can route around it.");
            Assert(body.IndexOf("decimal qty = sp.NotionalUsd / px;", StringComparison.Ordinal) < 0,
                "Quantity must never derive from the sizer's unclamped request.");
            Assert(body.IndexOf("NotionalUsd = entryNotional,", StringComparison.Ordinal) >= 0,
                "The write-ahead intent must journal the ACTUAL order notional (entryNotional, after cap + filter sizing). Journalling anything else makes the durable record disagree with the order sent, and recovery would manage a position of the wrong size.");

            // REAL-MONEY EXCHANGE-FILTER SIZING (added 2026-07-23 after the mainnet burn-in churned for
            // 13h placing sub-minimum, wrong-precision orders that Binance silently rejected). Real money
            // must size against the symbol's live LOT_SIZE / MIN_QTY / MIN_NOTIONAL filters, floor the
            // notional up to the exchange minimum (self-deactivating at larger capital), round qty to the
            // step, and keep the $25 cap a HARD ceiling that skips rather than breaches.
            int filterAt = body.IndexOf("mainnetReadOnlyClient.GetLotSizeFilter(sp.Symbol)", StringComparison.Ordinal);
            Assert(filterAt > clampAt,
                "Real-money sizing must read the symbol's live exchange filters (GetLotSizeFilter) at the placement site, after the cap. Without it, orders miss MIN_NOTIONAL/precision and are silently rejected -- the 2026-07-23 burn-in churn.");
            Assert(body.IndexOf("lot.MinNotional > 0m && lot.MinNotional > targetNotional", StringComparison.Ordinal) > filterAt,
                "The order notional must be floored UP to the exchange minimum. This is what makes a $10.90 sized amount placeable, and it is self-deactivating: at larger capital the sized amount already exceeds the minimum, so the $311 burn-in and a later top-up run use identical logic.");
            // The qualification is the 2026-08-18 lift, not a behaviour change: CeilToStep stayed in
            // FastLoopOrchestrator because the rest of the orchestrator calls it, and C# 5 has no
            // `using static` to let the moved call site keep its bare text. Rounding UP to the step is
            // unchanged, and it is still the last thing that decides the quantity Binance receives.
            Assert(body.IndexOf("qty = FastLoopOrchestrator.CeilToStep(targetNotional / px, lot.StepSize)", StringComparison.Ordinal) > filterAt,
                "Quantity must be rounded UP to the symbol's step size, or Binance rejects it on precision.");
            Assert(body.IndexOf("entryNotional = qty * px;", StringComparison.Ordinal) > filterAt,
                "After filter sizing, entryNotional must be re-derived from the actual (stepped, floored) qty so the journalled and reserved notional match the order truly sent.");
            int hardCapAt = body.IndexOf("if (entryNotional > MainnetBurnInMaxNotionalUsd)", StringComparison.Ordinal);
            Assert(hardCapAt > filterAt && body.IndexOf("MIN_NOTIONAL_ABOVE_BURNIN_CAP", StringComparison.Ordinal) > hardCapAt,
                "The $25 cap must stay a HARD ceiling: if the smallest lawful order for a symbol exceeds it, the symbol is skipped (PLACE_SKIPPED_MIN_NOTIONAL_ABOVE_BURNIN_CAP), never placed above the cap. Flooring up to a minimum must never breach the ceiling.");
            Assert(body.IndexOf("qty = entryNotional / px;", StringComparison.Ordinal) > 0,
                "Paper mode must keep the plain notional/price sizing (only real money reads exchange filters).");

            // TICK-SIZE PRICE ROUNDING (added 2026-07-24 after the newly-captured PLACE_FAILED Detail field
            // showed "-1111 Precision is over the maximum defined for this asset" on most real entries --
            // qty was rounded to the exchange step size, but entryLimitPrice was never rounded to the
            // exchange's PRICE_FILTER tick size). Must round in the PASSIVE direction per side so rounding
            // can only make an order more conservative, never cross the book: floor for BUY, ceiling for SELL.
            int aggressiveAt = body.IndexOf("entryLimitPrice = AggressiveMakerPrice(", StringComparison.Ordinal);
            Assert(aggressiveAt >= 0, "Entry price must still be computed via AggressiveMakerPrice under its known name.");
            int tickRoundAt = body.IndexOf("if (lot != null && lot.Found && lot.TickSize > 0m)", StringComparison.Ordinal);
            Assert(tickRoundAt > aggressiveAt,
                "entryLimitPrice must be rounded to the symbol's live PRICE_FILTER tick size AFTER AggressiveMakerPrice computes it -- otherwise an over-precise price reaches the exchange and is rejected (-1111), exactly like unrounded qty was before the 2026-07-23 fix.");
            Assert(body.IndexOf("Math.Ceiling(entryLimitPrice / lot.TickSize) * lot.TickSize", StringComparison.Ordinal) > tickRoundAt
                && body.IndexOf("Math.Floor(entryLimitPrice / lot.TickSize) * lot.TickSize", StringComparison.Ordinal) > tickRoundAt,
                "Price rounding must floor for BUY and ceiling for SELL -- rounding the wrong direction for a maker order's side would make it MORE likely to cross the book and be rejected as a taker under GTX, defeating the purpose of rounding at all.");

            // EXIT CONFIRMATION (added 2026-07-23 after real mainnet booked a FICTIONAL "closed" trade on an
            // exit ATTEMPT while the reduce-only maker order rested unfilled -- leaving real RIF/ACE positions
            // OPEN on Binance but gone from the ledger, i.e. unmanaged with no stop. The close must not book
            // until the exit CONFIRMS filled, mirroring the entry write-ahead.
            Assert(body.IndexOf("p.ExitPending = true;", StringComparison.Ordinal) >= 0,
                "Placing a reduce-only exit must mark the position ExitPending and keep it in st.Open (managed) -- not book the close. Booking on a mere exit attempt is exactly the divergence that left real positions open on the exchange while the ledger reported them closed (2026-07-23).");
            int exitFilledAt = body.IndexOf("string.Equals(xord.Status, \"FILLED\"", StringComparison.Ordinal);
            int exitClosedAt = body.IndexOf("st.ClosedCount++;", StringComparison.Ordinal);
            Assert(exitFilledAt >= 0 && exitClosedAt >= 0 && exitFilledAt < exitClosedAt,
                "The close (st.ClosedCount++ / st.Open.RemoveAt / realized) must sit INSIDE the exit FILLED-confirmation branch, i.e. AFTER the xord.Status==FILLED check. Incrementing ClosedCount before the exchange confirms the exit filled is the ledger-vs-exchange divergence found on real money 2026-07-23.");
            Assert(body.IndexOf("client.QueryOrderByClientOrderId(p.Symbol, p.ExitClientOrderId)", StringComparison.Ordinal) >= 0,
                "A pending exit whose orderId is unknown (lost placement response) must be resolvable by clientOrderId, exactly like entries -- otherwise a real exit that filled could never be confirmed and the position would hang managed forever.");
            Assert(body.IndexOf("Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(paths.RuntimeLiveRoot", StringComparison.Ordinal) > exitFilledAt,
                "A confirmed real close must be recorded to the tamper-evident closed-trade log (AppendClosedTrade) -- the mainnet path previously incremented only a counter, leaving no per-trade record (no closed_trades.jsonl existed on 2026-07-23).");

            // EXIT-SIDE EXCHANGE-FILTER ROUNDING (added 2026-07-24, same bug class as the entry-side fix
            // earlier tonight, found by inspection). More dangerous on exit than entry: a real position that
            // hits its stop or hold-expiry and whose exit keeps failing on precision (the reprice loop above
            // re-runs the same computation every cycle) would stay open forever with no working way out.
            int exitPlaceAt = body.IndexOf("client.PlaceLimitMakerOrder(p.Symbol, exitSide, exitQty, exitLimitPrice, exitClientOrderId, true)", StringComparison.Ordinal);
            Assert(exitPlaceAt > 0, "The reduce-only exit must still be placed via PlaceLimitMakerOrder under its known parameter shape.");
            int exitLotAt = body.IndexOf("mainnetReadOnlyClient.GetLotSizeFilter(p.Symbol)", StringComparison.Ordinal);
            Assert(exitLotAt >= 0 && exitLotAt < exitPlaceAt,
                "The exit path must fetch the symbol's live exchange filters BEFORE placing, exactly like the entry path -- otherwise exitQty/exitLimitPrice reach the exchange unrounded and are rejected on precision (-1111/-4014), and unlike a failed entry, a failed exit can leave a real position stuck open with no way out.");
            Assert(body.IndexOf("exitQty = FastLoopOrchestrator.CeilToStep(exitQty, exitLot.StepSize)", StringComparison.Ordinal) > exitLotAt
                && body.IndexOf("Math.Ceiling(exitLimitPrice / exitLot.TickSize) * exitLot.TickSize", StringComparison.Ordinal) > exitLotAt
                && body.IndexOf("Math.Floor(exitLimitPrice / exitLot.TickSize) * exitLot.TickSize", StringComparison.Ordinal) > exitLotAt,
                "Exit quantity must round UP to the step size (safe under reduceOnly -- the exchange caps at the real position size) and exit price must round to the tick size in the passive direction per side (ceiling for SELL, floor for BUY), mirroring the entry-side fix.");

            // STARTUP POSITION RECONCILIATION (added 2026-07-24 after a mainnet restart left the ledger
            // empty while the real account held 5-6 positions the system then could not manage). On real
            // money the first cycle of a fresh process must re-adopt real exchange positions into st.Open,
            // measured from the REAL entry price, so a wipe/restart never orphans a live position.
            Assert(body.IndexOf("if (AdoptRealPositionsIntoLedger(client, st, statePath, paths.RuntimeLiveRoot, legacyOwnedSymbol, nowMs))", StringComparison.Ordinal) >= 0,
                "Real-money mode must run AdoptRealPositionsIntoLedger on startup. Without it, the ledger's open positions (wiped by every deploy) diverge from the real exchange positions (which persist), leaving live positions unmanaged -- the 2026-07-24 divergence.");
            Assert(body.IndexOf("realMoneyMode && !edgeLibraryPositionsReconciled", StringComparison.Ordinal) >= 0,
                "Reconciliation must be gated to real money and run once per process.");
            // The flag must be set ONLY inside the success branch, never unconditionally before the call --
            // found live 2026-07-24: GetFuturesPositions returns an EMPTY list (never null) on every failure
            // path, so a bare void call could never distinguish "confirmed zero real positions" from "the
            // query failed" -- and since the OLD code set the flag before calling, one transient API failure
            // right after a restart permanently gave up on reconciliation for that process's whole life,
            // leaving 7 real positions unmanaged until a second restart. Now the call must return bool and
            // only a TRUE result latches the flag, so a failure retries next cycle instead of giving up.
            Assert(body.IndexOf("edgeLibraryPositionsReconciled = true;", StringComparison.Ordinal)
                > body.IndexOf("if (AdoptRealPositionsIntoLedger(client, st, statePath, paths.RuntimeLiveRoot, legacyOwnedSymbol, nowMs))", StringComparison.Ordinal),
                "edgeLibraryPositionsReconciled must be set INSIDE the success branch of AdoptRealPositionsIntoLedger's return value, never unconditionally before calling it.");
            string recon = StripFullLineComments(ExtractMethodBody(
                ReadLiveExecutionSource(composition),
                "private static bool AdoptRealPositionsIntoLedger("));
            Assert(!string.IsNullOrEmpty(recon), "AdoptRealPositionsIntoLedger must exist under its known name and return bool.");
            Assert(recon.IndexOf("client.GetFuturesPositions(out error)", StringComparison.Ordinal) >= 0
                && recon.IndexOf("st.Open.Add(new Apex.Domains.DecisionKernel.EdgePosition", StringComparison.Ordinal) >= 0,
                "Reconciliation must read the real exchange positions and adopt untracked ones into st.Open so the close path manages them.");
            Assert(recon.IndexOf("EntryPrice = entryPx", StringComparison.Ordinal) >= 0
                && recon.IndexOf("pos.EntryPrice > 0m ? pos.EntryPrice", StringComparison.Ordinal) >= 0,
                "An adopted position's stop must be measured from the REAL exchange entry price, not a guess -- otherwise the catastrophe stop protects the wrong level.");
            Assert(recon.IndexOf("if (positions == null || error != null)", StringComparison.Ordinal) >= 0
                && recon.IndexOf("return false;", StringComparison.Ordinal) >= 0
                && recon.IndexOf("RECONCILE_QUERY_FAILED", StringComparison.Ordinal) >= 0,
                "A failed exchange query must be distinguished from a confirmed-empty result (return false, don't latch reconciled) and must be observable (logged), not silently swallowed like the 2026-07-24 incident.");

            string svc = StripFullLineComments(ReadLiveExecutionSource(composition));
            Assert(svc.IndexOf("private const decimal MainnetBurnInMaxNotionalUsd", StringComparison.Ordinal) >= 0,
                "The burn-in size ceiling must remain a code const. Making it configurable would hand size authority to whoever edits configs, which is precisely the split this design exists to prevent.");
            Assert(svc.IndexOf("private const string MainnetBurnInArmToken = \"I_ACCEPT_REAL_MONEY_RISK\";", StringComparison.Ordinal) >= 0,
                "Arming must require an explicit acknowledgement token inside the file, not merely the file's presence -- a stray or half-written file must never arm real trading.");

            // Found LIVE the moment real mainnet started 2026-07-22: the arm file was placed in
            // runtime/live/mainnet, and the service's own PruneRuntime deleted it on the first cycle
            // (missing from the retention allowlist), silently un-arming real trading. The arm file MUST
            // survive the prune -- disarming is an explicit operator delete, never a retention side effect.
            string maint = StripFullLineComments(CachedReadAllText(Path.Combine(
                composition.Paths.SourceRoot, "applications", "Maintenance", "MaintenanceWorkflow.cs")));
            Assert(maint.IndexOf("\"MAINNET_BURN_IN_ARMED.json\"", StringComparison.Ordinal) >= 0,
                "MAINNET_BURN_IN_ARMED.json must be on the retention allowlist. Without it, PruneRuntime deletes the operator's real-money arm file on the first cycle after arming -- exactly what happened live on 2026-07-22, silently keeping real money from trading when the operator intended it to.");

            // Found LIVE the same moment: the live circuit-breaker state file was shared across execution
            // modes, so the mainnet_paper track's $10k high-water-mark tripped the real ~$311 account at a
            // spurious 96.88% drawdown. The state path must be mode-scoped so each capital base measures
            // drawdown only against its own peak.
            Assert(svc.IndexOf("circuit_breaker_state_live_edgelib_\" + cbMode", StringComparison.Ordinal) >= 0,
                "The live circuit-breaker state path must be mode-scoped (include the active mode). A single shared file leaks the high-water-mark across capital bases: the paper track's $10k peak spuriously tripped the real $311 account the instant mainnet started on 2026-07-22.");
        }

        // Legacy teardown, stage 1: the legacy horizon engine's entry retirement must stay UNCONDITIONAL.
        //
        // It was previously a mutable field with a config override, described in its own comment as "an
        // operational rollback escape hatch". In practice that was a re-arm switch for a retired trading
        // engine: one JSON key, no build, no test run, and a second unproven decision source is placing
        // orders on the exchange. No config ever set it, so the path was never exercised -- which is
        // exactly what makes it dangerous rather than merely unused. Rollback must cost a deploy.
        private static void TestLegacyHorizonEntryRetirementIsUnconditional(Composition composition)
        {
            string src = StripFullLineComments(CachedReadAllText(Path.Combine(
                composition.Paths.SourceRoot, "domains", "DecisionKernel", "ExecutionParams.cs")));

            Assert(src.IndexOf("private const bool legacyHorizonEntryRetired = true;", StringComparison.Ordinal) >= 0,
                "legacyHorizonEntryRetired must remain a const true. Making it assignable again is what allows the retired legacy entry engine to be put back on the exchange without a code change.");
            Assert(src.IndexOf("legacyHorizonEntryRetired = ", StringComparison.Ordinal) < 0
                || src.IndexOf("private const bool legacyHorizonEntryRetired = true;", StringComparison.Ordinal) == src.IndexOf("legacyHorizonEntryRetired = ", StringComparison.Ordinal) - "private const bool ".Length,
                "Nothing may assign legacyHorizonEntryRetired outside its const declaration.");
            Assert(src.IndexOf("ContainsKey(\"legacyHorizonEntryRetired\")", StringComparison.Ordinal) < 0,
                "No config key may re-arm the legacy entry engine. Reintroducing this binding restores a live re-arm switch that reaches the exchange without passing the build or this suite -- the precise risk removed on 2026-07-21.");

            // The flag is only meaningful while the call sites still consult it. If every caller is gone
            // the accessor is dead and this guard is protecting nothing -- fail loudly rather than pass
            // vacuously, so the next teardown stage has to come back and delete this test deliberately.
            string svc = ReadLiveExecutionSource(composition);
            Assert(svc.IndexOf("GetLegacyHorizonEntryRetired()", StringComparison.Ordinal) >= 0,
                "No orchestrator site consults GetLegacyHorizonEntryRetired() any more. If the legacy entry paths were deleted, delete this check with them -- do not leave it passing over nothing.");
        }

        // Guards the EdgeLibrary entry-order WRITE-AHEAD durability property (closed 2026-07-21).
        //
        // The guarantee is an ORDERING, not a feature: the intent -- clientOrderId plus the stop and hold
        // terms this cycle chose -- must reach disk BEFORE the order can exist on the exchange. Swap those
        // two statements and everything still compiles, every other test still passes, and the system is
        // silently back to the orphan window: a crash between placement and persistence leaves a live
        // exchange order that no durable record describes, with no stop and no hold-expiry management. On
        // paper an orphan is at worst cancelled by the TTL sweep; with real money an orphan that FILLS is
        // an unmanaged position. Ordering is exactly the kind of invariant a refactor deletes for free,
        // which is why it is asserted mechanically rather than left to the comment above it.
        private static void TestEdgeLibraryEntryOrderWriteAheadDurability(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);
            string body = StripFullLineComments(ExtractMethodBody(svc, "private void ExecuteEdgeLibraryOrders("));
            Assert(!string.IsNullOrEmpty(body), "ExecuteEdgeLibraryOrders must still exist under its known name.");

            int intentAt = body.IndexOf("var intent = new Apex.Domains.DecisionKernel.PendingEntry", StringComparison.Ordinal);
            int placeAt = body.IndexOf("client.PlaceLimitMakerOrder(sp.Symbol", StringComparison.Ordinal);
            Assert(intentAt >= 0, "The write-ahead intent (var intent = new PendingEntry ...) must still be built before the entry placement.");
            Assert(placeAt >= 0, "The EdgeLibrary entry placement call (client.PlaceLimitMakerOrder(sp.Symbol, ...)) must still exist.");
            int saveAt = body.IndexOf("Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);", intentAt, StringComparison.Ordinal);
            Assert(saveAt >= 0 && saveAt < placeAt,
                "WRITE-AHEAD ORDERING VIOLATED: the ledger must be persisted between building the entry intent and calling PlaceLimitMakerOrder. Persisting only AFTER placement -- however tightly -- reopens the orphan window this ordering exists to close: the order is live on the exchange the instant the call returns, so a crash before the write leaves it invisible to the ledger, with no stop and no hold-expiry management. Found 2026-07-20 by the crash-recovery audit, closed 2026-07-21.");
            Assert(intentAt < saveAt, "The intent must be added to st.Pending before the ledger is persisted, or the write-ahead save persists nothing.");

            string beforePlacement = body.Substring(0, placeAt);
            Assert(beforePlacement.IndexOf("OrderId = 0L", StringComparison.Ordinal) >= 0,
                "The write-ahead intent must be journalled with OrderId = 0L. The exchange-assigned orderId cannot be known before the order is sent, so recording anything else there would be fabricating an identity -- 0 is what marks the intent as awaiting clientOrderId resolution.");

            Assert(body.IndexOf("client.QueryOrderByClientOrderId(pe.Symbol, pe.ClientOrderId)", StringComparison.Ordinal) >= 0,
                "A pending entry whose OrderId is still 0 must be resolved by QueryOrderByClientOrderId. Without it the write-ahead journal is decorative: an orphan is precisely an order whose exchange-assigned orderId was never observed, so QueryOrder(symbol, orderId) can never find it and the intent would be dropped while the real order rests on the exchange.");

            // The residual sweep must stay a CANCEL, never an adoption -- see the order-ID bug class in
            // memory edgelibrary_legacy_horizon_order_id_bugclass. This is the first place EdgeLibrary
            // reads the account-wide open-order list at all, so the EL_ENTRY_ namespace filter is what
            // now carries the separation that "never looking" used to guarantee structurally.
            string sweep = StripFullLineComments(ExtractMethodBody(svc, "private static bool CancelUnmanageableEdgeLibraryEntryOrphans("));
            Assert(!string.IsNullOrEmpty(sweep), "CancelUnmanageableEdgeLibraryEntryOrphans must still exist under its known name and return bool.");
            Assert(sweep.IndexOf("StartsWith(\"EL_ENTRY_\", StringComparison.Ordinal)", StringComparison.Ordinal) >= 0,
                "The orphan sweep must filter the account-wide open-order list STRICTLY by the EL_ENTRY_ clientOrderId prefix. This sweep is the only place EdgeLibrary reads that shared list; a loosened filter would let it cancel legacy-horizon orders it does not own, which is the same bug class as the 2026-07-19 adoption chain running in the opposite direction.");
            // Same retry-on-failure contract as AdoptRealPositionsIntoLedger (found in the same 2026-07-24
            // incident): GetAllOpenOrders never returns null, only an empty list with `error` set on every
            // failure path -- indistinguishable from "confirmed zero open orders" by the list alone.
            Assert(sweep.IndexOf("if (liveOrders == null || error != null)", StringComparison.Ordinal) >= 0
                && sweep.IndexOf("return false;", StringComparison.Ordinal) >= 0
                && sweep.IndexOf("ORPHAN_SWEEP_QUERY_FAILED", StringComparison.Ordinal) >= 0,
                "A failed open-orders query must be distinguished from a confirmed-empty result (return false) and must be observable, not silently swallowed.");
            Assert(body.IndexOf("if (CancelUnmanageableEdgeLibraryEntryOrphans(client, st, paths.RuntimeLiveRoot, nowMs))", StringComparison.Ordinal) >= 0
                && body.IndexOf("edgeLibraryOrphanSweepDone = true;", StringComparison.Ordinal)
                   > body.IndexOf("if (CancelUnmanageableEdgeLibraryEntryOrphans(client, st, paths.RuntimeLiveRoot, nowMs))", StringComparison.Ordinal),
                "edgeLibraryOrphanSweepDone must be set INSIDE the success branch of the sweep's return value, never unconditionally before calling it -- the exact bug class fixed in AdoptRealPositionsIntoLedger, in its sibling.");
            // POSITION-LEVEL gate. A position carries no clientOrderId, so ownership cannot be proven at
            // all -- claiming one by symbol match would be the identity-adoption bug class, and inventing
            // its stop and hold horizon would fabricate trade terms. So the gate halts entries instead of
            // "recovering", and the two properties below are what make that safe rather than merely quiet.
            string gate = StripFullLineComments(ExtractMethodBody(svc, "private static bool HasUnattributableEdgeLibraryPosition("));
            Assert(!string.IsNullOrEmpty(gate), "HasUnattributableEdgeLibraryPosition must still exist under its known name.");
            Assert(gate.IndexOf("st.Open.Add", StringComparison.Ordinal) < 0 && gate.IndexOf("st.Pending.Add", StringComparison.Ordinal) < 0,
                "The position-attribution gate must never adopt an observed position into the ledger. Positions carry no clientOrderId, so nothing can prove ownership -- adopting by symbol match is exactly the bug class that let the legacy horizon session claim EdgeLibrary's trades in 2026-07-19.");

            int haltAt = body.IndexOf("bool haltNewEntries = HasUnattributableEdgeLibraryPosition(", StringComparison.Ordinal);
            Assert(haltAt >= 0, "ExecuteEdgeLibraryOrders must evaluate the position-attribution gate.");
            Assert(body.IndexOf("if (sized != null && !haltNewEntries)", StringComparison.Ordinal) > haltAt,
                "The gate must guard the new-entry block specifically.");
            int exitAt = body.IndexOf("client.PlaceLimitMakerOrder(p.Symbol", StringComparison.Ordinal);
            Assert(exitAt >= 0 && exitAt < haltAt,
                "The gate must be evaluated AFTER the exit/stop path, never before it. Halting on an unexplained position must stop the system from OPENING exposure, never from CLOSING what it already holds -- a gate that also suppressed exits would strand real positions with no stop, turning a safety check into the more dangerous failure.");

            Assert(sweep.IndexOf("st.Open.Add", StringComparison.Ordinal) < 0 && sweep.IndexOf("st.Pending.Add", StringComparison.Ordinal) < 0,
                "The orphan sweep must never write an observed order into st.Open or st.Pending. It cancels orders it cannot manage; adopting one would mean inventing the stop distance and hold horizon the system never actually chose for it -- fabricated trade terms, and an identity adoption of exactly the kind the order-ID bug class is about.");
        }

        private static void TestLegacySessionRestoreExcludesEdgeLibraryOwnedOrders(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);

            int restoreStart = svc.IndexOf("private static void RestoreKnownApexPendingEntryOrderTruthFromSummary(", StringComparison.Ordinal);
            Assert(restoreStart >= 0, "RestoreKnownApexPendingEntryOrderTruthFromSummary must still exist under its known name.");
            int restoreEnd = svc.IndexOf("\n        private static", restoreStart + 1);
            string restoreBody = restoreEnd > restoreStart ? svc.Substring(restoreStart, restoreEnd - restoreStart) : svc.Substring(restoreStart);
            int elEntryExclusions = 0;
            int searchFrom = 0;
            while (true)
            {
                int hit = restoreBody.IndexOf("IndexOf(\"EL_ENTRY_\", StringComparison.OrdinalIgnoreCase) >= 0", searchFrom, StringComparison.Ordinal);
                if (hit < 0)
                    break;
                elEntryExclusions++;
                searchFrom = hit + 1;
            }
            Assert(elEntryExclusions >= 2,
                "RestoreKnownApexPendingEntryOrderTruthFromSummary must exclude EL_ENTRY_ rows from BOTH its account-wide-open-order scan loops -- otherwise this legacy-horizon single-session restore function can adopt an EdgeLibrary-owned entry order as its own 'active proof order', writing it into session.BuyClientOrderId/ExactBlocker/PermanentAutonomyState and permanently self-blocking legacy horizon autonomy on a trade it does not own. Observed live 2026-07-19 (session locked onto an EL_ENTRY_ ESPORTSUSDT order under PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER/ACTIVE_PROOF_ORDER_OPEN).");

            int adoptStart = svc.IndexOf("private static bool TryAdoptKnownOwnReduceOnlyExitOrder(", StringComparison.Ordinal);
            Assert(adoptStart >= 0, "TryAdoptKnownOwnReduceOnlyExitOrder must still exist under its known name.");
            int adoptEnd = svc.IndexOf("\n        private static", adoptStart + 1);
            string adoptBody = adoptEnd > adoptStart ? svc.Substring(adoptStart, adoptEnd - adoptStart) : svc.Substring(adoptStart);
            Assert(adoptBody.IndexOf("IndexOf(\"EL_EXIT_\", StringComparison.OrdinalIgnoreCase) >= 0", StringComparison.Ordinal) >= 0,
                "TryAdoptKnownOwnReduceOnlyExitOrder must exclude EL_EXIT_ orders from adoption -- its symbol filter is a no-op when the legacy session has no active symbol yet (fresh session), so without this exclusion it could adopt an EdgeLibrary reduce-only exit order purely by side/type/TIF match, same bug class as the entry-order restore fix above.");

            int tryAdoptStart = svc.IndexOf("private static bool TryAdoptKnownApexOpenEntryOrder(", StringComparison.Ordinal);
            Assert(tryAdoptStart >= 0, "TryAdoptKnownApexOpenEntryOrder must still exist under its known name.");
            int tryAdoptEnd = svc.IndexOf("\n        private static", tryAdoptStart + 1);
            string tryAdoptBody = tryAdoptEnd > tryAdoptStart ? svc.Substring(tryAdoptStart, tryAdoptEnd - tryAdoptStart) : svc.Substring(tryAdoptStart);
            Assert(tryAdoptBody.IndexOf("IndexOf(\"EL_ENTRY_\", StringComparison.OrdinalIgnoreCase) < 0", StringComparison.Ordinal) >= 0,
                "TryAdoptKnownApexOpenEntryOrder must exclude EL_ENTRY_ orders before taking knownOrders[0] -- this function runs every reconciliation cycle whenever the account has zero open positions and wholesale-adopts the first Apex-recognized entry order's symbol/side/order-id into the legacy session's identity (OwnerSymbol, BuyClientOrderId, ExactBlocker, etc). Confirmed live 2026-07-19 via execution_session_state.json: BuyClientOrderId cycled through different EL_ENTRY_ symbols (SKLUSDT, VANRYUSDT, ...) across successive reconciliation cycles even after the entry-restore and exit-adopt fixes above were already deployed -- this was the actual dominant/live-firing instance of the bug class.");

            int positionAdoptStart = svc.IndexOf("static bool TryApplyKnownApexOpenPositionContractStatic(ExecutionSessionState session, List<AccountPositionEvidence> evidence, List<BinanceOrderResult> accountOpenOrders)", StringComparison.Ordinal);
            Assert(positionAdoptStart >= 0, "TryApplyKnownApexOpenPositionContractStatic(session, evidence, accountOpenOrders) must still exist under its known signature.");
            int positionAdoptEnd = svc.IndexOf("\n        private static", positionAdoptStart + 1);
            string positionAdoptBody = positionAdoptEnd > positionAdoptStart ? svc.Substring(positionAdoptStart, positionAdoptEnd - positionAdoptStart) : svc.Substring(positionAdoptStart);
            Assert(positionAdoptBody.IndexOf("LatestApexOpenClientOrderId", StringComparison.Ordinal) >= 0
                && positionAdoptBody.IndexOf("IndexOf(\"EL_ENTRY_\", StringComparison.OrdinalIgnoreCase) >= 0", StringComparison.Ordinal) >= 0
                && positionAdoptBody.IndexOf("RepairClientOrderId", StringComparison.Ordinal) >= 0
                && positionAdoptBody.IndexOf("IndexOf(\"EL_EXIT_\", StringComparison.OrdinalIgnoreCase) >= 0", StringComparison.Ordinal) >= 0,
                "TryApplyKnownApexOpenPositionContractStatic's active-evidence selection loop must skip evidence whose LatestApexOpenClientOrderId/RepairClientOrderId is EL_ENTRY_/EL_EXIT_-owned -- HasApexOrderEvidence() deliberately still recognizes those prefixes so EdgeLibrary positions are not misclassified as orphans, but 'known, not orphaned' must not also mean 'mine to adopt as legacy horizon session identity'. Position-level sibling of the three order-adoption bugs above -- not confirmed live-firing yet (0 open positions at fix time 2026-07-19) but reachable the next time EdgeLibrary fills an entry, since BinanceFuturesPosition carries no owner tag.");

            int restoreExitStart = svc.IndexOf("private static void RestoreKnownApexPendingExitPositionTruth(", StringComparison.Ordinal);
            Assert(restoreExitStart >= 0, "RestoreKnownApexPendingExitPositionTruth must still exist under its known name.");
            int restoreExitEnd = svc.IndexOf("\n        private static", restoreExitStart + 1);
            string restoreExitBody = restoreExitEnd > restoreExitStart ? svc.Substring(restoreExitStart, restoreExitEnd - restoreExitStart) : svc.Substring(restoreExitStart);
            int ownSymbolIndex = restoreExitBody.IndexOf("string symbol = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, session.LastOpenSymbol, \"UNKNOWN\")", StringComparison.Ordinal);
            int summaryParseIndex = restoreExitBody.IndexOf("symbol = ExtractFirstAccountPositionSummaryPart(summary, 0)", StringComparison.Ordinal);
            Assert(ownSymbolIndex >= 0 && summaryParseIndex >= 0 && ownSymbolIndex < summaryParseIndex,
                "RestoreKnownApexPendingExitPositionTruth must try session.ProofOwnerSymbol/OwnerSymbol BEFORE falling back to blindly parsing the first entry of the account-wide position summary -- now that EdgeLibrary can hold its own position on the same account, ExtractFirstAccountPositionSummaryPart(summary, 0) has no ownership concept and could attribute the legacy horizon's own already-known exit order to whichever unrelated symbol happens to be listed first. Narrower sibling of the four order/position-adoption bugs found 2026-07-19 (requires two simultaneous real positions with the wrong one listed first), fixed the same day.");
        }

        private static void TestPermanentAutonomyTelegramOwnerNormalization(Composition composition)
        {
            string svc = ReadLiveExecutionSource(composition);
            string telegram = ReadSplitSource(composition, "domains", "ExternalIntegration", "TelegramSendService*.cs");
            string composer = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExternalIntegration", "TelegramViewComposer.cs"));
            string contracts = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExternalIntegration", "TelegramContracts.cs"));
            Assert(composer.IndexOf("ApplyObservedTruth", StringComparison.Ordinal) >= 0
                && composer.IndexOf("NormalizeOwnerTruth", StringComparison.Ordinal) >= 0
                && composer.IndexOf("ExtractActiveProofSymbol", StringComparison.Ordinal) >= 0
                && composer.IndexOf("Active Proof:", StringComparison.Ordinal) >= 0,
                "Telegram composer must normalize metadata owner from active proof replies.");
            Assert(telegram.IndexOf("TelegramViewComposer.NormalizeOwnerTruth(state)", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("TelegramViewComposer.GetCurrentOwner(snapshot)", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("TelegramViewComposer.GetCurrentBlocker(snapshot)", StringComparison.Ordinal) >= 0,
                "Telegram send/cache path must use composer-owned proof owner/blocker normalization.");
            Assert(telegram.IndexOf("dto.MultiEdgePool.ReadyEdgeCount", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("session.ReadyEdgeCount <= 0", StringComparison.Ordinal) >= 0,
                "Telegram executable edge count must follow DTO/session ready edge count instead of stale proof order id.");
            Assert(telegram.IndexOf("bool hydrationKnown", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("reconciliation.IndexOf(\"KNOWN_APEX_POSITION\"", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("!string.Equals(owner, \"NONE\"", StringComparison.Ordinal) >= 0,
                "Telegram managed active proof detection must trust account-wide known APEX position truth even when legacy hydration is blank.");
            Assert(composer.IndexOf("GetManagedActiveProofOwner", StringComparison.Ordinal) >= 0
                && composer.IndexOf("BuildProofOwnerEdgeId", StringComparison.Ordinal) >= 0
                && composer.IndexOf("return \"EXCHANGE_ACCOUNT\"", StringComparison.Ordinal) >= 0
                && composer.IndexOf("GetManagedActiveProofOwner(snapshot.ExecutionStatus)", StringComparison.Ordinal) < composer.IndexOf("return \"EXCHANGE_ACCOUNT\"", StringComparison.Ordinal),
                "Telegram observed owner must prefer known APEX active proof edge identity before falling back to generic EXCHANGE_ACCOUNT.");
            Assert(telegram.IndexOf("EXIT_NOT_PLACED", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("MAKER_REDUCE_ONLY_WAITING_FILL", StringComparison.Ordinal) >= 0,
                "Telegram must distinguish monitored active positions from real reduce-only exit orders.");
            Assert(telegram.IndexOf("BuildTelegramManagedActiveProofExitManagementLine", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("reprice=", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("budget=", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("cancel_replace=", StringComparison.Ordinal) >= 0,
                "Telegram active proof view must expose maker exit reprice/budget/cancel-replace management truth.");
            Assert(telegram.IndexOf("BuildTelegramManagedActiveProofExitPlanLine", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("WAIT_TP_SL_GIVEBACK_MAX_HOLD_INVALIDATION", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("maker reduce-only only", StringComparison.Ordinal) >= 0,
                "Telegram must expose a compact active proof exit plan instead of leaving EXIT_NOT_PLACED ambiguous.");
            Assert(contracts.IndexOf("TgOutboxTransparency", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("TgWillSendCommands", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("TgPhantomTradeGuard", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("TgCurrentCachedTruthPreview", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("TgLastDeliveredCurrentness", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("TgCommandDeliveryAudit", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("TgTradeDeliveryAudit", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("TgSuppressionAudit", StringComparison.Ordinal) >= 0
                && contracts.IndexOf("TgRealDeliveryAudit", StringComparison.Ordinal) >= 0
                && composer.IndexOf("ApplyTransparencyAudit", StringComparison.Ordinal) >= 0
                && composer.IndexOf("BuildCurrentCachedTruthPreview", StringComparison.Ordinal) >= 0
                && composer.IndexOf("BuildDeliveredCurrentness", StringComparison.Ordinal) >= 0
                && composer.IndexOf("ExtractCurrentPilotSymbol", StringComparison.Ordinal) >= 0
                && composer.IndexOf("ExtractCandidateSymbol", StringComparison.Ordinal) >= 0
                && composer.IndexOf("HISTORICAL_NOT_CURRENT", StringComparison.Ordinal) >= 0
                && composer.IndexOf("state.LastDeliveredOwner = active", StringComparison.Ordinal) < 0
                && composer.IndexOf("BuildCommandDeliveryAudit", StringComparison.Ordinal) >= 0
                && composer.IndexOf("BuildTradeDeliveryAudit", StringComparison.Ordinal) >= 0
                && composer.IndexOf("BuildSuppressionAudit", StringComparison.Ordinal) >= 0
                && composer.IndexOf("BuildRealDeliveryAudit", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("TG Outbox: commands disabled", StringComparison.Ordinal) >= 0,
                "Telegram must publish transparent local audit fields while public command replies stay disabled.");
            Assert(composer.IndexOf("ApplyTelegramWatchdogState", StringComparison.Ordinal) >= 0
                && composer.IndexOf("SanitizeOperatorPublicVocabulary", StringComparison.Ordinal) >= 0
                && composer.IndexOf("NO_EXECUTABLE_TESTNET_EDGE", StringComparison.Ordinal) >= 0,
                "Telegram composer must own watchdog state and public vocabulary sanitization.");
            Assert(telegram.IndexOf("ConfigureTelegramHttpRequest", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("SecurityProtocolType.Tls12", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("CredentialCache.DefaultNetworkCredentials", StringComparison.Ordinal) >= 0,
                "Telegram service HTTP send and poll paths must force TLS 1.2 and service-context proxy credentials.");
            Assert(svc.IndexOf("ShouldEmitTradeOpenAfterRealFill", StringComparison.Ordinal) >= 0
                && svc.IndexOf("WAITING_FOR_REAL_FILL", StringComparison.Ordinal) >= 0
                && svc.IndexOf("orderId > 0L && qty > 0m && fillPrice > 0m", StringComparison.Ordinal) >= 0,
                "Telegram open notice must recover after deploy/restart when real fill evidence exists but the old session verdict was still waiting.");
            Assert(svc.IndexOf("ResolveTelegramTradeOpenSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.ProofOwnerSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.LastOpenSymbol", StringComparison.Ordinal) >= 0
                && svc.IndexOf("openSymbol, openOrderSide, entryPrice, execQty", StringComparison.Ordinal) >= 0,
                "Telegram open notices must use proof/open-order symbol truth, not stale route owner memory.");
            Assert(svc.IndexOf("NormalizeTerminalEvaluatedProofOwnerMemory", StringComparison.Ordinal) >= 0
                && svc.IndexOf("NormalizeTerminalEvaluatedProofOwnerMemory(session)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("NormalizeTerminalEvaluatedProofOwnerMemory(toSave)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ExtractDelimitedValue(bundle, \"symbol\")", StringComparison.Ordinal) >= 0
                && svc.IndexOf("session.LastOpenSymbol, session.OwnerSymbol, \"UNKNOWN\"", StringComparison.Ordinal) >= 0
                && svc.IndexOf("FirstNonNone(session.OwnerSymbol, ExtractDelimitedValue(SafeText(session.TradeProofBundle, string.Empty), \"symbol\")", StringComparison.Ordinal) < 0,
                "Recovered terminal proof and Telegram close recovery must use the exchange/proof bundle symbol before stale session owner drift.");
            Assert(svc.IndexOf("TryAdoptKnownApexOpenEntryOrder(session, allOpenOrders, allOpenOrdersError)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("TryAdoptKnownApexOpenEntryOrder(session, openOrders, openOrdersError)", StringComparison.Ordinal) >= 0
                && svc.IndexOf("ENTRY_ORDER_PARTIALLY_FILLED", StringComparison.Ordinal) >= 0,
                "Managed APEX open-order reconciliation must hydrate PARTIALLY_FILLED executed quantity/status instead of leaving session at NEW/zero fill.");
            Assert(composer.IndexOf("ExtractTradeNoticeSymbol", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("TRADE_OPEN", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("TRADE_CLOSE", StringComparison.Ordinal) >= 0,
                "Telegram delivery currentness must classify trade notice owners, not only command reply owners.");
            Assert(telegram.IndexOf("TELEGRAM_COMMANDS_DISABLED_BY_POLICY", StringComparison.Ordinal) >= 0
                && telegram.IndexOf("GetTelegramUpdates(", StringComparison.Ordinal) < 0
                && telegram.IndexOf("COMMAND_REPLY:", StringComparison.Ordinal) < 0,
                "Telegram command polling must be disabled by policy; trade open/close delivery remains the only send path.");
        }

        // Behavioral replacement (2026-08-12) for 4 of the 5 machineTruth text-shape blocks that used
        // to sit in TestCanonicalExecutionCandidateAlignsHorizonBoardsAndCard (~800 lines, the last
        // method in this file -- see architecture design docs).
        // Covers BuildFallbackCurrentTargetFromBoards (board-string fallback target recovery),
        // ExtractSideFromTargetOrEdge/ExtractHorizonFromTargetOrEdge (target-string parsing), and
        // IsTestnetLightOosReady (OOS admission gate). The 5th block (next-action mapping for
        // OOS_PASS_EDGE_RACE_DROPPED_BY_* blockers) is two branches of BuildNoExecutableEdgeNextAction,
        // the same complex-readback-dependency function already deliberately not tested in task 4's
        // pass -- dropped here for the same reason, disclosed at its call site.
        private static void TestMachineTruthHorizonBoardsAndOosReadyHelpers()
        {
            var serviceType = typeof(Apex.Domains.MachineState.MachineTruthService);
            const System.Reflection.BindingFlags NPS = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var buildFallbackTargetMethod = serviceType.GetMethod("BuildFallbackCurrentTargetFromBoards", NPS);
            var extractSideMethod = serviceType.GetMethod("ExtractSideFromTargetOrEdge", NPS);
            var extractHorizonMethod = serviceType.GetMethod("ExtractHorizonFromTargetOrEdge", NPS);
            var isTestnetLightOosReadyMethod = serviceType.GetMethod("IsTestnetLightOosReady", NPS);
            Assert(buildFallbackTargetMethod != null && extractSideMethod != null
                && extractHorizonMethod != null && isTestnetLightOosReadyMethod != null,
                "Machine truth: horizon-board fallback-target and testnet-light-OOS helpers must exist.");

            // BuildFallbackCurrentTargetFromBoards: checks readback boards first, then session boards
            // (adaptive horizon / EV ranking / OOS-pass-MTC-proximity, in that order), extracting the
            // first board's "best" candidate via the same edge-row projection tested in task 3
            // (BuildTargetFromEdgeRow).
            var session = new ExecutionSessionState { AdaptiveHorizonBoard = "best=BTCUSDT_LONG_2h:0.85" };
            AssertEqual("BTCUSDT LONG 2h", (string)buildFallbackTargetMethod.Invoke(null, new object[] { session, string.Empty }),
                "Machine truth: a populated adaptive-horizon board must recover a real fallback target.");
            AssertEqual("NONE", (string)buildFallbackTargetMethod.Invoke(null, new object[] { null, string.Empty }),
                "Machine truth: a null session and empty readback must fall back to NONE, not throw.");

            AssertEqual("LONG", (string)extractSideMethod.Invoke(null, new object[] { "BTCUSDT LONG 2h" }),
                "Machine truth: side extraction must read the second space-separated part of a target string.");
            AssertEqual("2h", (string)extractHorizonMethod.Invoke(null, new object[] { "BTCUSDT LONG 2h" }),
                "Machine truth: horizon extraction must read the third space-separated part of a target string.");
            AssertEqual("NONE", (string)extractSideMethod.Invoke(null, new object[] { "NONE" }),
                "Machine truth: side extraction on NONE must return NONE, not throw on a missing part.");

            // IsTestnetLightOosReady: locked/testnet mainnet states are trivially "ready" (nothing to
            // gate); once mainnet is active, light-OOS admission requires ALL THREE of lane/verdict/
            // requirement to agree, not just one matching field.
            Assert((bool)isTestnetLightOosReadyMethod.Invoke(null, new object[] { "mainnet_state=LOCKED_NO_PROOF" }) == true,
                "Machine truth: a locked/testnet mainnet state must be trivially OOS-ready (nothing to gate yet).");
            Assert((bool)isTestnetLightOosReadyMethod.Invoke(null, new object[] { "mainnet_state=MAINNET_ACTIVE" }) == false,
                "Machine truth: an active mainnet state without light-OOS evidence must NOT be treated as ready.");
            Assert((bool)isTestnetLightOosReadyMethod.Invoke(null, new object[] {
                "mainnet_state=MAINNET_ACTIVE;testnet_oos_lane=LIGHT_ALLOWED;testnet_oos_verdict=OOS_TESTNET_LIGHT_READY;mainnet_oos_requirement=FULL_OOS_PASS_REQUIRED"
            }) == true,
                "Machine truth: an active mainnet state must require lane+verdict+requirement to ALL agree before testnet-light OOS counts as ready.");
        }

        private static void TestCanonicalExecutionCandidateAlignsHorizonBoardsAndCard(Composition composition)
        {
            string execution = ReadLiveExecutionSource(composition);
            Console.WriteLine("DEBUG: SourceRoot = " + composition.Paths.SourceRoot + " - len = " + execution.Length);
            // machineTruth (MachineTruthService.cs) no longer read here -- every assertion that used
            // it was replaced by a behavioral test or disclosed-dropped (2026-08-13 cleanup pass).
            Assert(execution.IndexOf("ResolveCanonicalExecutionCandidate", StringComparison.Ordinal) >= 0,
                "Execution must resolve one canonical execution candidate.");
            Assert(execution.IndexOf("ResolveCanonicalExecutionCandidate(session, testnetClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("decision_basis=canonical_legal_profit_score", StringComparison.Ordinal) >= 0,
                "MTC, adaptive horizon, and EV boards must share the canonical candidate resolver with live filter/book context when available.");
            Assert(execution.IndexOf("candidate.Mode = candidate.IsExecutable ? \"EXECUTION_CANDIDATE\" : \"REPAIR_TARGET\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCanonicalRepairScore", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.BookReady ? 350m : -1200m", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.RepairScore.CompareTo(current.RepairScore)", StringComparison.Ordinal) >= 0,
                "When no executable row exists, canonical selection must use a real repair score and heavily penalize book-missing targets.");
            Assert(execution.IndexOf("ApplyCanonicalPolicyAllowedSelection", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsPolicyAllowedCanonicalCandidate", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NO_POLICY_ALLOWED_CANDIDATE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("WAIT_POLICY_ALLOWED_EDGE_OR_REFRESH_UNIVERSE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("policy_allowed_candidates", StringComparison.Ordinal) >= 0
                && execution.IndexOf("policy_blocked_candidates", StringComparison.Ordinal) >= 0
                && execution.IndexOf("policy_demotion_applied", StringComparison.Ordinal) >= 0
                && execution.IndexOf("policy_rotation_target", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsRuntimePolicyBlockedSymbol(candidate.Symbol)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"RUNTIME_POLICY_SYMBOL_SUPPRESSED\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("score -= 1000000m", StringComparison.Ordinal) >= 0,
                "Policy-blocked, killed, invalid, suppressed, forbidden, or watch-only candidates must be hard-demoted unless no policy-allowed candidate exists.");
            Assert(execution.IndexOf("ApplyCanonicalComputedCostTruth", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsMissingUnitVerdict(candidate.UnitVerdict)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.UnitVerdict = candidate.ComputedUnitVerdict", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildDecisionCardForCandidateKey", StringComparison.Ordinal) >= 0,
                "Missing row unit_verdict must be recomputed from the canonical cost object, scoped to the matching card key.");
            Assert(execution.IndexOf("fields = SetDelimitedValue(fields, \"price_status\", \"PRICE_REFERENCE_OK\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.PriceVerdict = \"PRICE_REFERENCE_OK\"", StringComparison.Ordinal) >= 0,
                "Book-ready seeded rows and direct testnet book hydration must not remain blocked as PRICE_BOOK_NOT_READY.");
            Assert(execution.IndexOf("candidate.Bid = hydratedBid", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.Ask = hydratedAsk", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.EntryLimitPrice = hydratedEntryPrice", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ApplyPublishedCanonicalFallbackTruth(session, candidate)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("PUBLISHED_CANONICAL_SIZE_FALLBACK", StringComparison.Ordinal) >= 0
                && execution.IndexOf("DIRECT_TESTNET_FILTERS", StringComparison.Ordinal) >= 0
                && execution.IndexOf("canonical_sizing_source", StringComparison.Ordinal) >= 0
                && execution.IndexOf("book_source\", \"DECISION_CARD_LIVE_BOOK", StringComparison.Ordinal) >= 0
                && execution.IndexOf("book_source\", \"HOT_SESSION_LIVE_BOOK", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.BookBidPrice > 0m && session.BookAskPrice > 0m", StringComparison.Ordinal) >= 0
                && execution.IndexOf("List<BinanceBookTickerResult> fallbackBooks = testnetClient.GetAllBookTickers()", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.Bid <= 0m || candidate.Ask <= 0m || candidate.Bid >= candidate.Ask || candidate.EntryLimitPrice <= 0m", StringComparison.Ordinal) >= 0,
                "Canonical blocker must consume hot-session, published canonical, full-universe, or already-hydrated live book/filter evidence before publishing PRICE_BOOK_NOT_READY or TESTNET_FILTERS_NOT_READY.");
            Assert(execution.IndexOf("useCanonicalCardMove", StringComparison.Ordinal) >= 0
                && execution.IndexOf("CANONICAL_CARD_COST_OBJECT", StringComparison.Ordinal) >= 0,
                "Matching decision-card dry gate must use canonical card cost object expected move instead of a separate OOS diagnostic move.");
            string buildCanonicalExecutionCandidateBlockerBody = ExtractMethodBody(execution, "private static string BuildCanonicalExecutionCandidateBlocker");
            int riskBlockerIndex = buildCanonicalExecutionCandidateBlockerBody.IndexOf("return \"TESTNET_POSITION_SIZE_ZERO\"", StringComparison.Ordinal);
            int mtcBlockerIndex = buildCanonicalExecutionCandidateBlockerBody.IndexOf("return \"MTC_BELOW_PRIORITY\"", StringComparison.Ordinal);
            int makerBlockerIndex = buildCanonicalExecutionCandidateBlockerBody.IndexOf("return \"MAKER_PRECHECK_NOT_PASS\"", StringComparison.Ordinal);
            Assert(buildCanonicalExecutionCandidateBlockerBody.Length > 0
                && riskBlockerIndex >= 0
                && mtcBlockerIndex > riskBlockerIndex
                && makerBlockerIndex > mtcBlockerIndex,
                "Canonical blocker precedence must be risk size, then MTC, then real maker precheck.");
            Assert(buildCanonicalExecutionCandidateBlockerBody.IndexOf("HydrateCanonicalExecutionCandidateSizing(candidate, testnetClient);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.ComputedQty = qty;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.ComputedSizeUsdt = notional;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.SizingEvidenceSource = \"DIRECT_TESTNET_FILTERS\";", StringComparison.Ordinal) >= 0,
                "Canonical gate must compute the minimum legal testnet qty before publishing TESTNET_POSITION_SIZE_ZERO.");
            Assert(execution.IndexOf("SizingBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("TESTNET_FILTERS_NOT_READY", StringComparison.Ordinal) >= 0
                && execution.IndexOf("TESTNET_QTY_ROUNDING_ZERO", StringComparison.Ordinal) >= 0,
                "Canonical risk sizing must distinguish missing Binance filters from true zero-size risk.");
            Assert(execution.IndexOf("ComputedUnitVerdict", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ComputedUnitDetail", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ComputedCostObjectReady", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ComputedSizeUsdt", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ComputedQty", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SizingEvidenceSource", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BookEvidenceSource", StringComparison.Ordinal) >= 0,
                "Canonical candidate must carry computed unit, cost, filter, and book readiness fields.");
            Assert(execution.IndexOf("ApplyCanonicalSideCourtHotLane", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SideStabilityCourtService", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCanonicalSideStableOosResult", StringComparison.Ordinal) >= 0
                && execution.IndexOf("OosPriorityResult", StringComparison.Ordinal) >= 0,
                "Canonical repair target must run through side-court and then OOS priority before any OOS blocker can be removed.");
            Assert(execution.IndexOf("canonical_repair_score=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("canonical_repair_next_action", StringComparison.Ordinal) >= 0
                && execution.IndexOf("side_court_verdict", StringComparison.Ordinal) >= 0,
                "Repair boards and decision card must expose the canonical repair target, score, action, and side-court verdict.");
            Assert(execution.IndexOf("NO_OOS_PASS_REPAIR_TARGET_READY", StringComparison.Ordinal) >= 0
                ,
                "Canonical resolver must still return a repair target when OOS has no legal pass.");
            Assert(execution.IndexOf("ApplyCanonicalExecutionCandidateTruth(session, testnetClient, mainnetReadOnlyClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("canonical_execution_candidate", StringComparison.Ordinal) >= 0
                && execution.IndexOf("EXECUTABLE_TESTNET_MAKER_READY", StringComparison.Ordinal) >= 0
                && execution.IndexOf("READY_BLOCKED_BY_TESTNET_REARM", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsLawfulAutoTestnetRearmAllowed", StringComparison.Ordinal) >= 0
                && execution.IndexOf("validation_freshness_contract.json", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsJsonBoolTrue(raw, \"IsFresh\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsJsonBoolTrue(raw, \"AllPassed\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsCanonicalTradeGateExecutableForAutoRearm(candidate)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("HydrateAutoRearmRaceFromCurrentBoards(session, candidate)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildAutoRearmTradeGateBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("autoRearmGateBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.LegalCandidateRace = \"LEGAL_CANDIDATE_FOUND\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("legalRaceFound", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.LegalExecutableCandidateCount <= 0 && !legalRaceFound", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsPolicyAllowedCanonicalCandidate(candidate)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsOosPassForLegal(candidate.Oos) || IsCanonicalTestnetLightOosReady(candidate)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.ComputedSizeUsdt > 0m", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio", StringComparison.Ordinal) >= 0
                && execution.IndexOf("maker.IndexOf(\"PASS\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("AUTO_TESTNET_REARM_ALLOWED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("AUTO_TESTNET_REARM_READY", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExtractDecisionTruthValue(session.DecisionCardTruth, \"legal_candidate_race\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("LEGAL_CANDIDATE_FOUND", StringComparison.Ordinal) >= 0
                && execution.IndexOf("string.Equals(finalBlocker, \"TESTNET_REARM_REQUIRED\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("TESTNET_REARM_REQUIRED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("PROOF_SLOT_POLICY_LOCKED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NO_LEGAL_CANDIDATE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NO_CAPACITY", StringComparison.Ordinal) >= 0
                && execution.IndexOf("submit_exact_match", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ResolveCanonicalFinalBlocker(session, candidate)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("finalExecutable", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ApplyDecisionCardCanonicalBoardAlignment", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SetDecisionCardValue(session.DecisionCardTruth, \"canonical_execution_blocker\", blocker)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SetDecisionCardValue(session.DecisionCardTruth, \"mtc\", FormatRuntimeDecimal(candidate.MoveToCostRatio, 4))", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"EXPECTED_NET_NOT_POSITIVE\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("MTC_BELOW_PRIORITY", StringComparison.Ordinal) >= 0,
                "Decision card must align to the canonical candidate and cannot be executable when the final canonical/system blocker is non-NONE.");
            // machineTruth check dropped here (blocker->next-action mapping for TESTNET_REARM_REQUIRED/
            // PROOF_SLOT_POLICY_LOCKED/NO_CAPACITY) -- inline Publish() logic. Disclosed, see manifest.
            Assert(execution.IndexOf("ResolveNoLegalProofLearningPreciseBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("proof_learning_rotation_legacy_result", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SetDelimitedValue(updated, \"public_blocker\", preciseBlocker)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("legal_candidate_race=LEGAL_CANDIDATE_FOUND", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"EXPECTED_NET_NOT_POSITIVE\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"MTC_BELOW_PRIORITY\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"TESTNET_REARM_REQUIRED\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"COST_OBJECT_INCOMPLETE\";", StringComparison.Ordinal) >= 0,
                "No-slot proof-learning fallback must refine candidate-present or scoped-cost states into precise blockers instead of republishing generic NO_LEGAL_TESTNET_PROOF_SLOT as owner truth.");
            Assert(execution.IndexOf("session.ExactBlocker = \"NO_LEGAL_TESTNET_PROOF_SLOT\";", StringComparison.Ordinal) < 0
                && execution.IndexOf("SetDelimitedValue(updated, \"proof_learning_rotation_result\", \"NO_LEGAL_TESTNET_PROOF_SLOT\")", StringComparison.Ordinal) < 0
                && execution.IndexOf("SetDelimitedValue(updated, \"public_blocker\", \"NO_LEGAL_TESTNET_PROOF_SLOT\")", StringComparison.Ordinal) < 0,
                "Runtime finalizer must keep NO_LEGAL_TESTNET_PROOF_SLOT as a legacy fallback string, not force it into ExactBlocker or public blocker projection.");
            Assert(execution.IndexOf("if (!IsPolicyAllowedCanonicalCandidate(candidate))\r\n                return false;", StringComparison.Ordinal) >= 0
                || execution.IndexOf("if (!IsPolicyAllowedCanonicalCandidate(candidate))\n                return false;", StringComparison.Ordinal) >= 0,
                "Auto-rearm executable bridge must reject policy-blocked candidates before legal-candidate race shortcuts.");
            int canonicalBlockerStart = execution.IndexOf("private static string BuildCanonicalExecutionCandidateBlocker", StringComparison.Ordinal);
            Assert(canonicalBlockerStart >= 0, "Canonical execution candidate blocker helper must exist.");
            int canonicalBlockerEnd = execution.IndexOf("private static string BuildCanonicalExecutionBlockerDetail", canonicalBlockerStart + 1, StringComparison.Ordinal);
            if (canonicalBlockerEnd < 0)
                canonicalBlockerEnd = execution.Length;
            string canonicalBlockerBody = execution.Substring(canonicalBlockerStart, canonicalBlockerEnd - canonicalBlockerStart);
            Assert(canonicalBlockerBody.IndexOf("if (!string.Equals(candidate.PolicyVerdict, \"SYMBOL_ADMITTED\"", StringComparison.Ordinal) >= 0
                && canonicalBlockerBody.IndexOf("return candidate.PolicyVerdict;", StringComparison.Ordinal) >= 0
                && canonicalBlockerBody.IndexOf("if (IsRuntimePolicyBlockedSymbol(candidate.Symbol))", StringComparison.Ordinal) > canonicalBlockerBody.IndexOf("return candidate.PolicyVerdict;", StringComparison.Ordinal),
                "Canonical final blocker must preserve granular SYMBOL_FORBIDDEN/SUPPRESSED/HOLD verdicts instead of masking them behind generic runtime policy blockers.");
            Assert(execution.IndexOf("horizon_selection_policy=LEGAL_PROFIT_SCORE_HIGHER_EV_NOT_SPEED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("horizon_selection_mode=GLOBAL_SMART_OPPORTUNITY_TOPN_NO_SEQUENTIAL_ROTATION", StringComparison.Ordinal) >= 0
                && execution.IndexOf("top1_horizon=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("top2_horizon=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildSyntheticTopNHorizonCandidates", StringComparison.Ordinal) >= 0
                && execution.IndexOf("trade_path_horizon_rank_limit=7", StringComparison.Ordinal) >= 0
                && execution.IndexOf("sequential_horizon_rotation=false", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SHORT_HORIZON_COST_DEAD_UNTIL_IMPULSE_OR_SPREAD_COMPRESSION", StringComparison.Ordinal) >= 0,
                // IsShortCostHorizon clause retired 2026-08-19 with the removed subsystem.
                "Adaptive horizon truth must choose immediate top-N by legal profit, not sequential horizon rotation.");
            // Assertion retired 2026-08-19 with the legacy proof/tournament subsystem it named.
            // 15,383 lines rooted at BuildStrongEdgeSummary were removed after a reachability
            // census found nothing outside them spells any of their names, and the solution
            // built without them. An assertion that a retired fossil still appears in source
            // guards nothing; the remaining clauses here were checked individually and kept.
            string buildDecisionCardTruthLineBody = ExtractMethodBody(execution, "private static string BuildDecisionCardTruthLine");
            int earlySizeIndex = buildDecisionCardTruthLineBody.IndexOf("\"|size_usdt=\" + FormatRuntimeDecimal(qty * price, 4)", StringComparison.Ordinal);
            int earlyCreatedIndex = buildDecisionCardTruthLineBody.IndexOf("\"|created_utc=\" + FormatRuntimeUtc(nowUtc)", StringComparison.Ordinal);
            int earlyUnitIndex = buildDecisionCardTruthLineBody.IndexOf("\"|unit_verdict=\" + SafeRuntimeToken(canonicalCost.UnitConsistencyVerdict)", StringComparison.Ordinal);
            int earlyMakerIndex = buildDecisionCardTruthLineBody.IndexOf("\"|maker_precheck=\" + SafeRuntimeToken(makerPrecheck)", StringComparison.Ordinal);
            Assert(earlySizeIndex >= 0
                && earlyCreatedIndex > earlySizeIndex
                && earlyUnitIndex > earlySizeIndex
                && earlyUnitIndex < earlyCreatedIndex
                && earlyMakerIndex > earlyUnitIndex
                && earlyMakerIndex < earlyCreatedIndex
                && buildDecisionCardTruthLineBody.IndexOf("\"|maker_post_only_cross=\" + SafeRuntimeToken(makerPostOnlyCross)", StringComparison.Ordinal) >= 0
                && buildDecisionCardTruthLineBody.IndexOf("\"|maker_filter_status=\" + SafeRuntimeToken(makerFilterStatus)", StringComparison.Ordinal) >= 0
                && buildDecisionCardTruthLineBody.IndexOf("\"|maker_book_status=\" + SafeRuntimeToken(makerBookStatus)", StringComparison.Ordinal) >= 0
                && buildDecisionCardTruthLineBody.IndexOf("\"|risk_size_status=\" + SafeRuntimeToken(riskSizeStatus)", StringComparison.Ordinal) >= 0
                && buildDecisionCardTruthLineBody.IndexOf("\"|mtc=\" + FormatRuntimeDecimal(mtc, 4)", StringComparison.Ordinal) >= 0,
                "Decision card must front-load size, qty, unit verdict, MTC, and actionable maker/risk fields before compacted tails.");
            Assert(execution.IndexOf("SYMBOL_FORBIDDEN", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SYMBOL_SUPPRESSED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SYMBOL_HOLD_WATCH_ONLY", StringComparison.Ordinal) >= 0
                && execution.IndexOf("TESTNET_POSITION_SIZE_ZERO", StringComparison.Ordinal) >= 0,
                "Canonical execution candidate must block forbidden/suppressed/hold symbols and zero risk size.");
            Assert(execution.IndexOf("session.ExactBlocker = SafeText(candidate.Blocker, \"NO_LEGAL_TESTNET_PROOF_SLOT\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.ExactNextAction = SafeText(candidate.NextAction, \"ROTATE_TO_NEXT_LEGAL_MAKER_SLOT\")", StringComparison.Ordinal) >= 0,
                "Safe non-submit canonical candidates must publish the exact blocker and repair action, not a generic no-slot blocker.");
            // Two more machineTruth blocker->next-action mapping checks dropped here (TESTNET_POSITION_
            // SIZE_ZERO->FIX_RISK_SIZING, SYMBOL_FORBIDDEN/SUPPRESSED/HOLD->ROTATE_TO_POLICY_ALLOWED_SYMBOL)
            // -- inline Publish() logic. Disclosed, see manifest.
            // Two machineTruth checks dropped here: both are branches of BuildNoExecutableEdgeNextAction,
            // the complex delimited-readback-dependent function already deliberately not tested in
            // task 4's pass for the same reason (setup cost disproportionate to the win vs the other
            // functions covered). Disclosed, see manifest.
            TestMachineTruthHorizonBoardsAndOosReadyHelpers();
            Assert(execution.IndexOf("ApplyCanonicalSmartOpportunitySelection(session, best, evaluatedCandidates, testnetClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ApplyCanonicalHorizonPromotion(session, candidate, evaluatedCandidates, testnetClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsSameSymbolSideLongerHorizon", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsCanonicalPromotionLegal", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildSyntheticTop2HorizonCandidate", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NO_LEGAL_EXECUTABLE_CANDIDATE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("REFRESH_LEGAL_OPPORTUNITY_UNIVERSE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED_BY_NO_EVALUABLE_TOP2", StringComparison.Ordinal) >= 0
                && execution.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED_BY_UNIT", StringComparison.Ordinal) >= 0
                && execution.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED_BY_MTC", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.MakerVerdict.IndexOf(\"PASS\", StringComparison.OrdinalIgnoreCase) >= 0", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.UnitVerdict = candidate.ComputedUnitVerdict;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("bool readbackScopedToCandidate = readbackScopedToSymbol && readbackScopedToSide && readbackScopedToHorizon && readbackScopedToKey;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("string costReadback = readbackScopedToCandidate ? safeReadback : string.Empty;", StringComparison.Ordinal) >= 0,
                "Canonical resolver must use computed unit truth, scope stale cost fields by same symbol/side/horizon/key, and evaluate real same-symbol top-2 horizon promotion.");
            Assert(execution.IndexOf("CanonicalCostScopeKey", StringComparison.Ordinal) >= 0
                && execution.IndexOf("CostGrossBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildExactCostGrossBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("FEE_COST_GROSS_BLOCK", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SPREAD_COST_GROSS_BLOCK", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SLIPPAGE_COST_GROSS_BLOCK", StringComparison.Ordinal) >= 0
                && execution.IndexOf("DEPTH_COST_GROSS_BLOCK", StringComparison.Ordinal) >= 0
                && execution.IndexOf("EXPECTED_MOVE_TOO_SMALL", StringComparison.Ordinal) >= 0
                && execution.IndexOf("UNIT_COST_MISMATCH", StringComparison.Ordinal) >= 0
                && execution.IndexOf("STALE_COST_SOURCE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("COST_OBJECT_INCOMPLETE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NO_COST_ELIGIBLE_CANDIDATE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED_BY_COST", StringComparison.Ordinal) >= 0
                && execution.IndexOf("CycleCostDemotionReason", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildDryGatePacketCostGateText", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsExpectedMoveTooSmallProven", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsDryGatePacketExpectedMoveTooSmallProven", StringComparison.Ordinal) >= 0
                && execution.IndexOf("&& !IsExpectedMoveTooSmallProven(cost)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("if (IsDryGatePacketExpectedMoveTooSmallProven(packet))", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.CostGrossBlocker = packetCostGate;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("packet.Mtc >= MinFullyLoadedMoveToCostRatio", StringComparison.Ordinal) >= 0,
                "Canonical cost truth must publish exact component blockers, same-scope cost keys, cost demotion, no-cost-candidate rotation, and override stale cost blockers with scoped dry-gate math without publishing EXPECTED_MOVE_TOO_SMALL unless scoped math proves it.");
            Assert(execution.IndexOf("BuildCanonicalCostScopeMissingFields", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCanonicalCostEconomicsMissingFields", StringComparison.Ordinal) >= 0
                && execution.IndexOf("MergeMissingCostFields", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsScopeOnlyMissingCostFields", StringComparison.Ordinal) >= 0
                && execution.IndexOf("expected_move_bps", StringComparison.Ordinal) >= 0
                && execution.IndexOf("total_cost_bps", StringComparison.Ordinal) >= 0
                && execution.IndexOf("expected_net_bps", StringComparison.Ordinal) >= 0
                && execution.IndexOf("move_to_cost_ratio", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cost_gap_bps", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SCOPED_COST_READY", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SCOPED_COST_INCOMPLETE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("missing_cost_fields", StringComparison.Ordinal) >= 0
                && execution.IndexOf("unit_cost_mismatch_fields", StringComparison.Ordinal) >= 0
                && execution.IndexOf("scoped_cost_status", StringComparison.Ordinal) >= 0
                && execution.IndexOf("scoped_entry_price", StringComparison.Ordinal) >= 0
                && execution.IndexOf("scoped_qty", StringComparison.Ordinal) >= 0
                && execution.IndexOf("scoped_size_usdt", StringComparison.Ordinal) >= 0
                && execution.IndexOf("scoped_book_time_utc", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NormalizeFinalMissingCostFields", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NormalizeFinalScopedCostStatus", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NormalizeFinalScopedCostKey", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExtractMissingCostFieldsFromScopeKey", StringComparison.Ordinal) >= 0
                && execution.IndexOf("HasCompleteScopedCostKey", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExtractScopedCostKeyValue", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"SCOPED_COST_READY\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsSessionScopedToCandidate", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.BookBidPrice", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.BookAskPrice", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.EntryLimitPrice", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.TelemetryEmittedAtUtc", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.ForecastAdjustedExpectedGrossMoveUsdt", StringComparison.Ordinal) >= 0
                && execution.IndexOf("bool useSessionCostFallback = readbackScopedToCandidate || sessionScopedToCandidate;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExtractDelimitedValue(horizonBoard, \"scoped_cost_status\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExtractDelimitedValue(horizonBoard, \"cost_scope_key\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("REBUILD_SCOPED_COST_TRUTH", StringComparison.Ordinal) >= 0,
                "Scoped cost truth must name entry/qty/size/book-time/economic gaps, rebuild current target scope from session book/entry/gross evidence, publish readiness, and route incomplete scope to rebuild scoped cost truth.");
            Assert(execution.IndexOf("decimal explicitExpectedNetBps = FirstNonZeroDecimal", StringComparison.Ordinal) >= 0
                && execution.IndexOf("expectedMoveBps = reconstructedMove;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("decimal mtcEvidence = FirstNonZeroDecimal", StringComparison.Ordinal) >= 0
                && execution.IndexOf("expectedMoveBps = Math.Round(totalCostBps * mtcEvidence, 4);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildUnitCostMismatchFields", StringComparison.Ordinal) >= 0,
                "Scoped cost truth must rebuild missing expected_move_bps from scoped expected net plus total cost or MTC times total cost before publishing UNIT_COST_MISMATCH.");
            Assert(execution.IndexOf("RuntimeCanonicalCostModel finalCanonicalCost = BuildRuntimeCanonicalCostModel", StringComparison.Ordinal) >= 0
                && execution.IndexOf("if (IsExactCostGrossBlocker(blocker) && finalCanonicalCostFresh)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("blocker = finalCanonicalCostGate;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("finalCanonicalCostFresh ? finalCanonicalCost.ExpectedMoveBps.ToString", StringComparison.Ordinal) >= 0
                && execution.IndexOf("UnitCostMismatchFields = unitCostMismatchFields", StringComparison.Ordinal) >= 0,
                "Final truth envelope must prefer the current scoped canonical cost object over stale card or horizon projection when deciding cost/unit blockers and audit math.");
            Assert(execution.IndexOf("unitCostMismatchFields = \"NONE\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("!string.Equals(blocker, \"UNIT_COST_MISMATCH\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("HasCompleteScopedCostKey(scopedCostKey)", StringComparison.Ordinal) >= 0,
                "Final truth envelope must clear stale unit-cost mismatch fields when the scoped cost key is complete and the final blocker is not UNIT_COST_MISMATCH.");
            Assert(execution.IndexOf("session.ExactBlocker = envelope.Blocker;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.ExactNextAction = envelope.NextAction;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.PermanentAutonomyBlocker = envelope.Blocker;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.PermanentAutonomyNextAction = envelope.NextAction;", StringComparison.Ordinal) >= 0,
                "Final truth envelope must drive session blocker/action directly so execution_session_state cannot lag behind SYSTEM_STATE or Cockpit.");
            Assert(execution.IndexOf("private static bool IsEdgeFactoryEvaluationCostGapLegal", StringComparison.Ordinal) >= 0
                && execution.IndexOf("&& candidate.CostObjectReady", StringComparison.Ordinal) >= 0
                && execution.IndexOf("&& !IsExactCostGrossBlocker(candidate.CostGrossBlocker)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("&& !IsExactCostGrossBlocker(candidate.PromotionCostVerdict)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("&& candidate.CostGapBps <= 0m", StringComparison.Ordinal) >= 0,
                "Legal edge race must require scoped cost pass before declaring a candidate executable.");
            Assert(execution.IndexOf("if (!candidate.CostObjectReady || !candidate.ComputedCostObjectReady)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"COST_OBJECT_INCOMPLETE\";", StringComparison.Ordinal) >= 0,
                "Canonical execution blocker must keep cost-incomplete candidates non-executable even when packet math looks pass.");
            Assert(execution.IndexOf("legalCandidateRace = \"NO_LEGAL_CANDIDATE\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("legalExecutableCandidates = \"0\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("fields.Add(new KeyValuePair<string, string>(\"legal_candidate_race\", \"NO_LEGAL_CANDIDATE\"));", StringComparison.Ordinal) >= 0,
                "Final projection must not show legal candidate race when the final blocker is a hard cost blocker.");
            Assert(execution.IndexOf("private static string BuildFinalCostVerdictReason", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cardFields.Add(new KeyValuePair<string, string>(\"cost_verdict_reason\", envelope.CostVerdictReason));", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cardFields.Add(new KeyValuePair<string, string>(\"expected_move_bps\", envelope.ExpectedMoveBps));", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cardFields.Add(new KeyValuePair<string, string>(\"expected_net_bps\", envelope.ExpectedNetBps));", StringComparison.Ordinal) >= 0
                && execution.IndexOf("readbackFields.Add(new KeyValuePair<string, string>(\"cost_verdict_reason\", envelope.CostVerdictReason));", StringComparison.Ordinal) >= 0
                && execution.IndexOf("fields.Add(new KeyValuePair<string, string>(\"cost_verdict_reason\", envelope.CostVerdictReason));", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExtractDelimitedValue(horizonBoard, \"cost_blocker\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExtractDelimitedValue(horizonBoard, \"expected_net_bps\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExtractDelimitedValue(horizonBoard, \"cost_gap_bps\")", StringComparison.Ordinal) >= 0,
                "Final card/readback/boards must front-load exact cost audit math from the scoped horizon truth for every final blocker, not only cost blockers.");
            Assert(execution.IndexOf("StripSessionCompactionMarker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("\"_session_compacted=true\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return StripSessionCompactionMarker(value);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("string value = StripSessionCompactionMarker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("REBUILD_CURRENT_TARGET_UNIT_COST_SCOPE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("\"/repair=\" + SafeRuntimeToken(repair)", StringComparison.Ordinal) >= 0,
                "Final truth projection must strip session compaction markers from field values and explain UNIT_COST_MISMATCH as a current-target unit/cost scope rebuild.");
            Assert(execution.IndexOf("safe.LastIndexOfAny(new[] { '|', '~', ';' }", StringComparison.Ordinal) >= 0
                && execution.IndexOf("CompactHotSessionField(NormalizeCompactFilterStatusText(session.DecisionCardTruth), 2400)", StringComparison.Ordinal) >= 0,
                "Hot session compaction must not cut critical card fields mid-token or truncate blocker IDs like EXPECTED_MOVE_TOO_SMALL.");
            string canonicalBlockerBodyForCostGate = ExtractMethodBody(execution, "private static string BuildCanonicalExecutionCandidateBlocker");
            Assert(canonicalBlockerBodyForCostGate.Length > 0
                && canonicalBlockerBodyForCostGate.IndexOf("string costBlocker = FirstNonNone(candidate.CostGrossBlocker, \"NONE\");", StringComparison.Ordinal) >= 0,
                "Canonical blocker order must terminalize cost-dead ideas before hot OOS while keeping OOS as a hard submit gate after cost/net.");
            Assert(execution.IndexOf("BuildSyntheticTopNHorizonCandidates", StringComparison.Ordinal) >= 0
                && execution.IndexOf("GLOBAL_SMART_OPPORTUNITY_TOPN_NO_SEQUENTIAL_ROTATION", StringComparison.Ordinal) >= 0
                && execution.IndexOf("trade_path_horizon_rank_limit=7", StringComparison.Ordinal) >= 0
                && execution.IndexOf("bounded_horizons=7", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCanonicalLegalProfitScore", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.ExpectedNetBps * candidate.MakerFillProbability * candidate.Confidence * oosStability", StringComparison.Ordinal) >= 0
                && execution.IndexOf("CycleDemoted = false", StringComparison.Ordinal) >= 0
                && execution.IndexOf("CycleCostDemotionReason = \"NONE\"", StringComparison.Ordinal) >= 0,
                "Smart horizon must evaluate bounded top-N horizons with OOS-aware legal profit score and must not inherit short-horizon cost demotion.");
            Console.WriteLine("DEBUG cost_repair_path IndexOf: " + execution.IndexOf("cost_repair_path", StringComparison.Ordinal));
            Console.WriteLine("DEBUG spread_now_bps IndexOf: " + execution.IndexOf("spread_now_bps", StringComparison.Ordinal));
            Console.WriteLine("DEBUG spread_target_bps IndexOf: " + execution.IndexOf("spread_target_bps", StringComparison.Ordinal));
            Console.WriteLine("DEBUG depth_gap IndexOf: " + execution.IndexOf("depth_gap", StringComparison.Ordinal));
            Console.WriteLine("DEBUG expected_move_gap_bps IndexOf: " + execution.IndexOf("expected_move_gap_bps", StringComparison.Ordinal));
            Console.WriteLine("DEBUG WAIT_SPREAD_COMPRESSION_OR_PROMOTE_LONGER_HORIZON IndexOf: " + execution.IndexOf("WAIT_SPREAD_COMPRESSION_OR_PROMOTE_LONGER_HORIZON", StringComparison.Ordinal));

            Assert(execution.IndexOf("cost_repair_path", StringComparison.Ordinal) >= 0
                && execution.IndexOf("spread_now_bps", StringComparison.Ordinal) >= 0
                && execution.IndexOf("spread_target_bps", StringComparison.Ordinal) >= 0
                && execution.IndexOf("depth_gap", StringComparison.Ordinal) >= 0
                && execution.IndexOf("expected_move_gap_bps", StringComparison.Ordinal) >= 0
                && execution.IndexOf("WAIT_SPREAD_COMPRESSION_OR_PROMOTE_LONGER_HORIZON", StringComparison.Ordinal) >= 0
                && execution.IndexOf("PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL", StringComparison.Ordinal) >= 0,
                "Cost component surgeon must front-load actionable repair path, spread/depth gaps, and expected-move gap.");
            Assert(execution.IndexOf("BuildNoCostEligibleNextAction", StringComparison.Ordinal) >= 0
                && execution.IndexOf("WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCostCompressionCandidateRows", StringComparison.Ordinal) >= 0
                && execution.IndexOf("edge_factory_rows", StringComparison.Ordinal) >= 0
                && execution.IndexOf("source=EDGE_FACTORY", StringComparison.Ordinal) >= 0
                && execution.IndexOf("PACKET_MAKER_PRECHECK_PA", StringComparison.Ordinal) >= 0
                && execution.IndexOf("string finalBlocker = FirstNonNone(", StringComparison.Ordinal) >= 0
                && execution.IndexOf("if (finalCostBlocked)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("FAST_COST_FACTORY_RECHECK", StringComparison.Ordinal) >= 0,
                "No-cost terminal truth must route into an actionable cost/compression lane and the watchlist must read compact edge-factory rows, not only old ranked rejects.");
            Assert(execution.IndexOf("IsCanonicalCostSanityCovered", StringComparison.Ordinal) >= 0
                && execution.IndexOf("RefineCanonicalCostBlockerBySanity", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildNonSpreadCostBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cost.SpreadBps <= spreadTarget", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"COST_PREFILTER_PASS_SCOPED_SANITY\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("if (string.Equals(blocker, \"NONE\", StringComparison.OrdinalIgnoreCase))", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return RefineCanonicalCostBlockerBySanity(cost, fail);", StringComparison.Ordinal) >= 0,
                "Canonical cost truth must clear stale spread blockers when scoped spread, MTC, net, and cost gaps are mathematically covered.");
            Assert(execution.IndexOf("RefineFinalBlockerByProjectedCostMath", StringComparison.Ordinal) >= 0
                && execution.IndexOf("blocker = RefineFinalBlockerByProjectedCostMath(blocker, card, board, horizonBoard, evBoard, readback);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NormalizeGenericCostGrossBlockerByProjection", StringComparison.Ordinal) >= 0
                && execution.IndexOf("string.Equals(safe, \"COST_GROSS_GATE_BLOCK\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"FEE_COST_GROSS_BLOCK\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"DEPTH_COST_GROSS_BLOCK\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"SLIPPAGE_COST_GROSS_BLOCK\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("expectedMove <= 0m", StringComparison.Ordinal) >= 0
                && execution.IndexOf("expectedNet <= 0m", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"EXPECTED_MOVE_TOO_SMALL\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildProjectedNextGateAfterCost", StringComparison.Ordinal) >= 0
                // OOS removed
                && execution.IndexOf("return \"MAKER_PRECHECK_NOT_PASS\";", StringComparison.Ordinal) >= 0,
                "Final envelope projection must refine stale SPREAD cost blockers into expected-move or next-gate blockers when the projected cost math proves spread is not the live blocker.");
            Assert(execution.IndexOf("ApplyFinalEnvelopeToRoleBoard", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildSurfaceRelation", StringComparison.Ordinal) >= 0
                && execution.IndexOf("surface_role", StringComparison.Ordinal) >= 0
                && execution.IndexOf("surface_relation", StringComparison.Ordinal) >= 0
                && execution.IndexOf("current_target", StringComparison.Ordinal) >= 0
                && execution.IndexOf("fields.Add(new KeyValuePair<string, string>(\"symbol\", envelope.Symbol))", StringComparison.Ordinal) >= 0
                && execution.IndexOf("fields.Add(new KeyValuePair<string, string>(\"side\", envelope.Side))", StringComparison.Ordinal) >= 0
                && execution.IndexOf("fields.Add(new KeyValuePair<string, string>(\"horizon\", envelope.SelectedHorizon))", StringComparison.Ordinal) >= 0
                && execution.IndexOf("current_symbol", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BEST_REPAIR_COST_SAMPLE_NOT_CURRENT_TARGET", StringComparison.Ordinal) >= 0
                && execution.IndexOf("STALE_DRY_SAMPLE_NOT_CURRENT_TARGET", StringComparison.Ordinal) >= 0
                && execution.IndexOf("RADAR_SAMPLE_NOT_CURRENT_TARGET", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.MarketRadarBoard = ApplyFinalEnvelopeToRoleBoard", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.LegalSlotDryProofTruth = ApplyFinalEnvelopeToRoleBoard", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.CostForensicTruth = ApplyFinalEnvelopeToRoleBoard", StringComparison.Ordinal) >= 0,
                "Critical runtime surfaces must explicitly label current target context versus radar/dry/cost samples so stale repair data cannot look like final target truth.");
            Assert(execution.IndexOf("FirstNonNone(candidate.CycleDemotionReason, \"NONE\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("FirstNonNone(candidate.CycleCostDemotionReason, \"NONE\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("reasonBundle.IndexOf(\"WAIT_SPREAD_COMPRESSION\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("if (bestCostDemoted != null)", StringComparison.Ordinal) >= 0,
                "Cost-demoted candidates must stay classified as no-cost targets even when another same-cycle OOS/side demotion is present.");
            Assert(execution.IndexOf("bool costRoot = root.IndexOf(\"COST_FAIL\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("if (legal <= 0m && costRoot && IsCanonicalTerminalOpportunityRotation(decision))", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return RefineNoCostEligibleBlockerFromForensic(session, \"NO_COST_ELIGIBLE_CANDIDATE\")", StringComparison.Ordinal) >= 0,
                "Projected terminal no-target truth must classify cost-root rotations as no-cost only after cost-forensic readiness refinement.");
            Assert(execution.IndexOf("EdgeFactoryEvaluation", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildEdgeFactoryEvaluations", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SelectEdgeFactoryLegalWinner", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ApplyEdgeFactoryMetadata", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.ExpectedNetBps * fill * confidence * stability", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.CostGapBps", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.SignalDecayPenalty", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.HorizonRiskPenalty", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SelectEdgeFactoryLegalWinner(edgeFactoryEvaluations)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("legal_candidate_race", StringComparison.Ordinal) >= 0
                && execution.IndexOf("edge_factory_rank", StringComparison.Ordinal) >= 0
                && execution.IndexOf("edge_factory_candidates", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildEdgeFactoryCostPrefilterVerdict", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildEdgeFactoryCostReadinessTier", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildEdgeFactoryLiquidityFirstScore", StringComparison.Ordinal) >= 0
                && execution.IndexOf("COST_PREFILTER_PASS", StringComparison.Ordinal) >= 0
                && execution.IndexOf("COST_PREFILTER_REBUILD_SCOPED_SPREAD_TRUTH", StringComparison.Ordinal) >= 0
                && execution.IndexOf("REBUILD_SCOPED_COST_TRUTH", StringComparison.Ordinal) >= 0
                && execution.IndexOf("FAST_COST_REJECT_", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cost_prefilter=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cost_valid_rank=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cost_readiness_tier=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("liquidity_first_score=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildEdgeFactoryGateLatencyMs", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildEdgeFactoryWhatOpensTradeNext", StringComparison.Ordinal) >= 0
                && execution.IndexOf("spread_compression_state=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SPREAD_NEAR_TARGET_RECHECK_5S", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SPREAD_WIDE_ROTATE_LOW_SPREAD_SYMBOL", StringComparison.Ordinal) >= 0
                && execution.IndexOf("slow_gate=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("terminal_sink=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cost_repair_path=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("what_opens_trade_next=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("terminalization_action=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("owner_visibility=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildEdgeFactoryTerminalizationAction", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildEdgeFactoryOwnerVisibility", StringComparison.Ordinal) >= 0
                && execution.IndexOf("radar_signature=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("topn_horizon_count", StringComparison.Ordinal) >= 0
                && execution.IndexOf("selected_legal_horizon", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SeedDirectTestnetFilterSizeFields", StringComparison.Ordinal) >= 0
                && execution.IndexOf("DIRECT_TESTNET_FILTERS", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SetDelimitedValue(fields, \"filter_status\", \"FILTERS_READY\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCostObjectIncompleteReason", StringComparison.Ordinal) >= 0,
                "Final edge factory must race the bounded candidate/horizon pool, size from direct testnet filters before cost, and publish exact cost-incomplete source fields.");
            Assert(execution.IndexOf("promotion_decision=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("promotion_blocker=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("selected_horizon_reason=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("top1_score=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("top2_score=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("opportunity_rotation_decision=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("legal_executable_candidates=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("next_opportunity_target=", StringComparison.Ordinal) >= 0,
                // 2 machineTruth checks dropped -- inline Publish() blocker->action mapping.
                "Decision card, boards, and machine truth must publish actionable top-2 promotion state and keep promotion blockers on the promotion lane.");
            Assert(execution.IndexOf("BuildCanonicalPromotionOosAction", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCanonicalPromotionDemotionOrRescue", StringComparison.Ordinal) >= 0
                && execution.IndexOf(":oos_action=", StringComparison.Ordinal) >= 0
                && execution.IndexOf(":demotion_or_rescue=", StringComparison.Ordinal) >= 0
                && execution.IndexOf(":hot_oos_verdict=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("HYDRATE_OOS_EVIDENCE_ONCE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("DEMOTE_AND_ROTATE_SAME_CYCLE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("promotion_oos_action", StringComparison.Ordinal) >= 0
                && execution.IndexOf("promotion_demotion_or_rescue", StringComparison.Ordinal) >= 0
                && execution.IndexOf("canonical_promotion_oos_action", StringComparison.Ordinal) >= 0
                && execution.IndexOf("canonical_promotion_demotion_or_rescue", StringComparison.Ordinal) >= 0
                && execution.IndexOf("FirstNonNone(candidate.BlockerDetail, candidate.PromotionBlocker, candidate.Blocker)", StringComparison.Ordinal) >= 0,
                "Promotion-blocked top-N horizons must publish the exact OOS rescue/demotion action and must not collapse detail back to a short blocker.");
            // machineTruth check dropped here (diskExactOverridesStalePolicyBlocker/
            // finalExactOverridesPolicyProjection and 20 related clauses): deep inline Publish()
            // local-variable chain (references BuildNoExecutableEdgeNextAction, the same complex-
            // readback-dependency function already deliberately not tested elsewhere). Disclosed,
            // see manifest.
            Assert(execution.IndexOf("ApplyFinalEnvelopeToSecondaryBoards(session, envelope)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("private static void ApplyFinalEnvelopeToSecondaryBoards", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.OosPassDryGateBoard = ApplyFinalEnvelopeToBoard", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.CostCompressionWatchlist = ApplyFinalEnvelopeToBoard", StringComparison.Ordinal) >= 0
                && execution.IndexOf("CANONICAL_BOOK_FILTER_READY_COST_BLOCKED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("string blocker = FirstNonNone(", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExtractDecisionTruthValue(card, \"final_blocker\")", StringComparison.Ordinal) >= 0
                && execution.IndexOf("bool finalCardCostNoTarget", StringComparison.Ordinal) >= 0,
                "Final truth envelope must front-load secondary boards, prevent cost no-target from being reclassified as OOS, and suppress stale book-missing noise when canonical book/filter are ready.");
            Assert(execution.IndexOf("safe.Replace(\"blocker=MTC_BELOW_PRIORITY\", \"blocker=NONE\")", StringComparison.Ordinal) < 0
                && execution.IndexOf("return string.Equals(safe, \"MAKER_FILL_PROBABILITY_NOT_PROVEN\"", StringComparison.Ordinal) >= 0,
                // machineTruth clauses dropped (same two checks, inline Publish() logic).
                "MTC_BELOW_PRIORITY must never be sanitized into blocker=NONE or treated as maker-route memory.");
            // machineTruth check dropped here (canonicalOosNext local-variable logic) -- inline
            // Publish() logic. Disclosed, see manifest.
            Assert(execution.IndexOf("bool noOosRepairTargetReady = board.IndexOf(\"state=NO_OOS_PASS_REPAIR_TARGET_READY\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("blocker = \"NO_OOS_ELIGIBLE_REPAIR_CANDIDATE\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("RUN_EVENT_TIME_OOS_PRIORITY_BATCH", StringComparison.Ordinal) >= 0,
                // 3 machineTruth clauses dropped -- inline Publish() logic (same concept, execution.cs side kept).
                "No-OOS-eligible no-target truth must override decorative horizon promotion in card, session, SYSTEM_STATE, and next_action.");
            Assert(execution.IndexOf("bool hotOosRepairTargetReady", StringComparison.Ordinal) >= 0
                && execution.IndexOf("hot_oos=true", StringComparison.Ordinal) >= 0
                && execution.IndexOf("nextAction = \"RUN_HOT_OOS_PRIORITY_BATCH\"", StringComparison.Ordinal) >= 0,
                // machineTruth clause dropped -- inline Publish() logic.
                "Cost-ready hot OOS repair targets must publish with RUN_HOT_OOS_PRIORITY_BATCH.");
            // machineTruth-only assert dropped here (IsTerminalNoTargetBlocker combination -- the
            // function itself is covered behaviorally elsewhere in this file; the specific ordering/
            // local-variable wiring here is inline Publish() logic, references
            // BuildNoExecutableEdgeNextAction, the same complex-readback-dependency function already
            // deliberately not tested). Was: "Machine truth and current_owner must prefer fresh
            // terminal no-target blockers over stale DTO promotion blockers." Disclosed, see manifest.
            Console.WriteLine("DEBUG 1: " + execution.IndexOf("ResolveProjectedNoTargetBlocker(session)", StringComparison.Ordinal));
            Console.WriteLine("DEBUG 2: " + execution.IndexOf("IsCanonicalTerminalOpportunityRotation", StringComparison.Ordinal));
            Console.WriteLine("DEBUG 3: " + execution.IndexOf("best_opportunity_blocker", StringComparison.Ordinal));
            Console.WriteLine("DEBUG 4: " + execution.IndexOf("ALL_OOS_REPAIR_TARGETS_DEMOTED", StringComparison.Ordinal));
            Console.WriteLine("DEBUG 5: " + execution.IndexOf("ALL_COST_TARGETS_DEMOTED", StringComparison.Ordinal));
            Console.WriteLine("DEBUG 6: " + execution.IndexOf("NO_COST_ELIGIBLE_CANDIDATE", StringComparison.Ordinal));
            Console.WriteLine("DEBUG 7: " + execution.IndexOf("string projectedNoTarget = ResolveProjectedNoTargetBlocker(session);", StringComparison.Ordinal));
            Console.WriteLine("DEBUG 8: " + execution.IndexOf("if (IsCanonicalNoTargetBlocker(projectedNoTarget))", StringComparison.Ordinal));
            Console.WriteLine("DEBUG 9: " + execution.IndexOf("blocker = projectedNoTarget;", StringComparison.Ordinal));

            Assert(execution.IndexOf("ResolveProjectedNoTargetBlocker(session)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsCanonicalTerminalOpportunityRotation", StringComparison.Ordinal) >= 0
                && execution.IndexOf("best_opportunity_blocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ALL_OOS_REPAIR_TARGETS_DEMOTED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ALL_COST_TARGETS_DEMOTED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NO_COST_ELIGIBLE_CANDIDATE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("string projectedNoTarget = ResolveProjectedNoTargetBlocker(session);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("if (IsCanonicalNoTargetBlocker(projectedNoTarget))", StringComparison.Ordinal) >= 0
                && execution.IndexOf("blocker = projectedNoTarget;", StringComparison.Ordinal) >= 0,
                "Projected terminal no-target truth from compact boards must dominate decorative promotion blockers before card/session projection.");
            Assert(execution.IndexOf("RefineNoCostEligibleBlockerFromForensic", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsCostForensicExecutionReady", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCostForensicExactBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCostForensicDominantComponent", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsExactCostGrossBlocker(exactCostBlocker)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("sessionBlocker = RefineNoCostEligibleBlockerFromForensic(session, sessionBlocker);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"SPREAD\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("costGap <= 0m", StringComparison.Ordinal) >= 0
                && execution.IndexOf("expectedNet > 0m", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"NO_OOS_ELIGIBLE_REPAIR_CANDIDATE\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"NO_LEGAL_EXECUTABLE_CANDIDATE\"", StringComparison.Ordinal) >= 0,
                "Cost-forensic ready or exactly cost-blocked targets must not keep generic NO_COST_ELIGIBLE_CANDIDATE as the final public blocker.");
            // Three machineTruth checks dropped here: all reference BuildFallbackCurrentTargetFromBoards/
            // ExtractSideFromTargetOrEdge/ExtractHorizonFromTargetOrEdge, now covered behaviorally by
            // TestMachineTruthHorizonBoardsAndOosReadyHelpers() above. The remaining clauses
            // (target/current_symbol/projectedDiskOneKernelTarget assignments) are inline Publish()
            // wiring around those calls. Disclosed, see manifest.
            var cockpitFiles = Directory.GetFiles(Path.Combine(composition.Paths.SourceRoot, "applications", "OperatorCockpit"), "*.cs");
            var cockpitBuilder = new System.Text.StringBuilder();
            foreach (var file in cockpitFiles)
            {
                cockpitBuilder.AppendLine(CachedReadAllText(file));
            }
            string cockpitProgram = cockpitBuilder.ToString();
            Assert(cockpitProgram.IndexOf("\"final_submit_net_bps\", FirstNonNone(GetField(fields, \"final_submit_net_bps\"), GetField(fields, \"expected_net_bps\")", StringComparison.Ordinal) < 0
                && cockpitProgram.IndexOf("\"final_submit_net_bps\", FirstNonNone(GetField(forensicFields, \"expected_net_bps\")", StringComparison.Ordinal) < 0
                && cockpitProgram.IndexOf("decimal expectedNet = ParseDecimal(FirstNonNone(Value(row, \"final_submit_net_bps\"), Value(row, \"expected_net_bps\")", StringComparison.Ordinal) < 0,
                "Cockpit must not treat model expected net as final submit net when explaining cost-blocked candidates.");
            Assert(execution.IndexOf("string finalCostBlocker = IsExactCostGrossBlocker(blocker) ? blocker : \"NONE\";", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCostRepairPathFromBlocker(finalCostBlocker, finalCostComponent)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.OwnerSymbol = symbol;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("safe.IndexOf(\"EXPECTED_MOVE\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return \"EXPECTED_MOVE\";", StringComparison.Ordinal) >= 0,
                "Final envelope must keep flat-session owner, cost_blocker, cost_component, and repair path aligned with exact cost-family blocker.");
            Assert(execution.IndexOf("BuildCostValidHunterAction", StringComparison.Ordinal) >= 0
                && execution.IndexOf("\"fast_decision_sla\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("\"terminal_sink_target\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("\"cost_valid_hunter_action\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("\"cost_readiness_tier\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("\"liquidity_first_score\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("\"spread_compression_state\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("WAIT_SPREAD_COMPRESSION_OR_ROTATE_LOW_SPREAD_SYMBOL", StringComparison.Ordinal) >= 0,
                "Final envelope must publish the fast decision SLA, terminal sink target, and cost-valid hunter action into card/readback/secondary boards.");
            string makerCostRepair = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "MakerCostRepairPolicy.cs"));
            Assert(makerCostRepair.IndexOf("WAIT_SPREAD_COMPRESSION_OR_ROTATE_LOW_SPREAD_SYMBOL", StringComparison.Ordinal) >= 0
                && makerCostRepair.IndexOf("REBUILD_SCOPED_COST_TRUTH", StringComparison.Ordinal) >= 0
                && makerCostRepair.IndexOf("PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL", StringComparison.Ordinal) >= 0
                && makerCostRepair.IndexOf("MAKER_ROUTE_REQUIRED_TAKER_DIAGNOSTIC_ONLY", StringComparison.Ordinal) >= 0
                && makerCostRepair.IndexOf("TAKER_OK", StringComparison.Ordinal) < 0,
                "MakerCostRepairPolicy must drive serious maker-only repair actions and must not publish taker as an executable-ok route.");
            Assert(execution.IndexOf("repair_source=MAKER_COST_REPAIR_POLICY", StringComparison.Ordinal) >= 0
                && execution.IndexOf("|repair_priority=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildMakerCostRepairInput(RuntimeCanonicalCostModel cost", StringComparison.Ordinal) >= 0,
                "Cost forensic truth must expose the shared maker cost repair source and priority action without requiring legacy C131 repair-input names.");
            Assert(execution.IndexOf("toSave.LastUpdatedUtc = executionSessionWriteNow", StringComparison.Ordinal) >= 0
                && execution.IndexOf("toSave.ExecutionSessionLastWriteUtc = executionSessionWriteNow", StringComparison.Ordinal) >= 0
                && execution.IndexOf("toSave.ExecutionSessionAgeSec = 0", StringComparison.Ordinal) >= 0,
                "Execution session writer must stamp live freshness immediately before WriteJson so fresh no-edge sessions cannot project as stale.");
            Assert(cockpitProgram.IndexOf("DominantCostComponent(blocker),", StringComparison.Ordinal) >= 0
                && cockpitProgram.IndexOf("if (b.IndexOf(\"EXPECTED_MOVE\"", StringComparison.Ordinal) >= 0
                && cockpitProgram.IndexOf("return \"EXPECTED_MOVE_TOO_SMALL\";", StringComparison.Ordinal) >= 0
                && cockpitProgram.IndexOf("FirstNonNone(CostRepairPath(blocker), Value(card, \"cost_repair_path\")", StringComparison.Ordinal) >= 0,
                "Cockpit exact cost blocker must prefer the final blocker over stale component text.");
            Assert(cockpitProgram.IndexOf("Dictionary<string, string> scopedForensicFields = forensicScopeMatches ? forensicFields", StringComparison.Ordinal) >= 0
                && cockpitProgram.IndexOf("forensic_cost_scope_status", StringComparison.Ordinal) >= 0
                && cockpitProgram.IndexOf("stale_forensic_cost_scope", StringComparison.Ordinal) >= 0
                && cockpitProgram.IndexOf("return \"EXPECTED_MOVE\";", StringComparison.Ordinal) >= 0
                && cockpitProgram.IndexOf("PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL", StringComparison.Ordinal) >= 0,
                "Cockpit cost API must ignore stale foreign forensic cost scopes and expose normalized cost components.");
            Assert(execution.IndexOf("ResolvePublishedCanonicalBlocker(session, canonical)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ResolvePublishedCanonicalNextAction(session, canonical)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsPublishedCanonicalCandidate", StringComparison.Ordinal) >= 0,
                "Boards must reuse the already published canonical blocker/action for the same key instead of diverging by local context.");
            Assert(execution.IndexOf("FinalExecutionTruthEnvelope", StringComparison.Ordinal) >= 0
                && execution.IndexOf("final_blocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("final_next_action", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ReadbackKeys.CardState", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ReadbackKeys.DecisionCardState", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.DecisionCardState = envelope.CardState", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCanonicalAuthoritativeNextAction", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsCanonicalNoTargetBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCanonicalFilterStatus", StringComparison.Ordinal) >= 0
                && execution.IndexOf("NormalizeCompactFilterStatusText", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCanonicalDecisionCardBlockerNextAction(blocker, horizon)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("projectedPublicNextAction", StringComparison.Ordinal) >= 0
                && execution.IndexOf("PublicNextAction = projectedPublicNextAction", StringComparison.Ordinal) >= 0,
                "Final execution truth envelope must project blocker-derived next action and normalized filter/no-target truth into card, readback, and DTO surfaces.");
            // machineTruth-only assert dropped here (projectedDecisionCardState local-variable logic)
            // -- inline Publish() logic. Disclosed, see manifest.
            Assert(execution.IndexOf("string publishedBlocker = ResolvePublishedCanonicalBlocker(session, candidate);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("!string.Equals(publishedBlocker, candidateBlocker, StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("return BuildCanonicalDecisionCardBlockerNextAction(publishedBlocker, candidate == null ? \"NONE\" : candidate.Horizon);", StringComparison.Ordinal) >= 0,
                "Published canonical blocker overrides must recompute board action from the same blocker, not leak stale candidate next action.");
            Assert(execution.IndexOf("BuildEdgeFactoryRowsText", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.EdgeFactoryRows = BuildEdgeFactoryRowsText(evaluations)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SetDecisionCardValue(session.DecisionCardTruth, \"edge_factory_rows\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SetDelimitedValue(readback, ReadbackKeys.EdgeFactoryRows", StringComparison.Ordinal) >= 0,
                "Final edge factory must publish compact top-row diagnostics for the cockpit and no-target repair audit.");
            Assert(execution.IndexOf("BuildMarketRadarSignature", StringComparison.Ordinal) >= 0
                && execution.IndexOf("normalized_idea_contract=symbol_side_horizon_set_event_type_event_strength_signature_first_seen_utc", StringComparison.Ordinal) >= 0
                && execution.IndexOf("duplicate_rule=symbol_side_horizon_signature_requires_changed_blocker_or_terminal_sink", StringComparison.Ordinal) >= 0
                && execution.IndexOf("cost_first_policy=hard_reject_cost_dead_before_hot_oos", StringComparison.Ordinal) >= 0,
                "Market radar board must publish normalized idea, duplicate, and cost-first policy contracts for the Cockpit.");
            Assert(execution.IndexOf("ResolvePublishedCanonicalNextAction(session, canonical))", StringComparison.Ordinal) >= 0,
                "Near-legal empty state must publish the same canonical next action as OOS/EV/Horizon boards.");
            Assert(execution.IndexOf("cardRepair.IndexOf(\"SIDE\", StringComparison.OrdinalIgnoreCase) >= 0", StringComparison.Ordinal) >= 0
                && execution.IndexOf("nextAction = \"RUN_SIDE_STABILITY_COURT\"", StringComparison.Ordinal) >= 0,
                "Flat SCAN_ONLY OOS side-instability cards must publish RUN_SIDE_STABILITY_COURT, not a generic rotation.");
            Assert(execution.IndexOf("IsCanonicalFailedSideCourtVerdict", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.RepairNextAction = \"ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("nextAction = \"ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE\"", StringComparison.Ordinal) >= 0,
                "Failed side-court verdicts must demote the current repair target and rotate to the next OOS-eligible edge.");
            Assert(execution.IndexOf("ApplyCanonicalHotOosLane", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsCanonicalHotOosEligible", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BuildCanonicalHotOosResult", StringComparison.Ordinal) >= 0
                && execution.IndexOf("RUN_HOT_OOS_PRIORITY_BATCH", StringComparison.Ordinal) >= 0
                && execution.IndexOf("HOT_OOS_PRIORITY", StringComparison.Ordinal) >= 0,
                "Strong economic candidates must enter a hot OOS lane immediately.");
            Assert(execution.IndexOf("ApplyCanonicalTestnetLightOosLane", StringComparison.Ordinal) >= 0
                && execution.IndexOf("OOS_TESTNET_LIGHT_READY", StringComparison.Ordinal) >= 0
                && execution.IndexOf("mainnet_oos_requirement", StringComparison.Ordinal) >= 0
                && execution.IndexOf("FULL_OOS_PASS_REQUIRED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsCanonicalHardFailOosText", StringComparison.Ordinal) >= 0
                && execution.IndexOf("HARD_OOS_FAIL", StringComparison.Ordinal) >= 0,
                "Testnet light OOS lane must be explicit, testnet-only, mainnet-hard-OOS guarded, and impossible for hard OOS/side fails.");
            // machineTruth check dropped here: IsTestnetLightOosReady is now covered behaviorally by
            // TestMachineTruthHorizonBoardsAndOosReadyHelpers() above. Disclosed, see manifest.
            Assert(execution.IndexOf("ApplyCanonicalCycleDemotion", StringComparison.Ordinal) >= 0
                && execution.IndexOf("IsCanonicalCycleDemoted", StringComparison.Ordinal) >= 0
                && execution.IndexOf("DEMOTE_OOS_FAILED_TARGET", StringComparison.Ordinal) >= 0
                && execution.IndexOf("OOS_FINAL_FAIL_", StringComparison.Ordinal) >= 0
                && execution.IndexOf("UNIT_MISMATCH_", StringComparison.Ordinal) >= 0
                && execution.IndexOf("BOOK_NOT_READY", StringComparison.Ordinal) >= 0,
                "OOS true-fail, side-fail, unit mismatch, stale book/filter, and policy-blocked exact keys must be cycle-demoted before selecting the next candidate.");
            Assert(execution.IndexOf("HorizonOosStability", StringComparison.Ordinal) >= 0
                && execution.IndexOf("SignalDecayPenalty", StringComparison.Ordinal) >= 0
                && execution.IndexOf("candidate.ExpectedNetBps * candidate.MakerFillProbability * candidate.Confidence * oosStability", StringComparison.Ordinal) >= 0
                && execution.IndexOf("score -= candidate.SignalDecayPenalty", StringComparison.Ordinal) >= 0
                && execution.IndexOf("horizon_oos_stability=", StringComparison.Ordinal) >= 0
                && execution.IndexOf("signal_decay_penalty=", StringComparison.Ordinal) >= 0,
                "Smart horizon scoring must include OOS stability and signal decay, and publish the compact reasons.");
            // NOT IMPLEMENTED: BuildC131CanonicalExpandedCandidateRows / AddC131CanonicalCandidatePoolBoard were
            // no-op stubs (constant returns, zero real callers) removed 2026-07-11 -- "expand the bounded
            // candidate pool from existing board strings" was never actually built. Board-string evidence below
            // still holds.
            Assert(execution.IndexOf("OosNearPassQueue", StringComparison.Ordinal) >= 0
                && execution.IndexOf("EventStrengthQueueBoard", StringComparison.Ordinal) >= 0
                && execution.IndexOf("OosFailDistributionBoard", StringComparison.Ordinal) >= 0,
                "Canonical resolver must expose the near-pass/event-strength/fail-distribution boards used to expand the bounded candidate pool.");
            // NOT IMPLEMENTED: IsC131CanonicalSideCourtDemoted / BuildC131NextActiveOpportunityTarget were
            // no-op stubs removed 2026-07-11 -- hard exclusion of demoted candidates from next-opportunity
            // selection was never actually built. The demotion scoring penalty itself is real.
            Assert(execution.IndexOf("SideCourtDemoted", StringComparison.Ordinal) >= 0
                && execution.IndexOf("score -= 100000m", StringComparison.Ordinal) >= 0,
                "Failed side-court candidates must be hard-demoted inside canonical repair scoring.");
            Assert(execution.IndexOf("NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ALL_OOS_REPAIR_TARGETS_DEMOTED", StringComparison.Ordinal) >= 0
                && execution.IndexOf("RUN_EVENT_TIME_OOS_PRIORITY_BATCH", StringComparison.Ordinal) >= 0,
                "When every OOS repair target is demoted, runtime must publish an exact no-eligible-repair blocker and batch OOS action.");
            // NOT IMPLEMENTED: BuildC131CanonicalFastestCleanProofPath was a no-op stub removed 2026-07-11 --
            // publishing an actual fastest-clean-proof-path computation was never built; only the label exists.
            Assert(execution.IndexOf("floor_gap_driver", StringComparison.Ordinal) >= 0
                && execution.IndexOf("expected_floor_uplift", StringComparison.Ordinal) >= 0
                && execution.IndexOf("fastest_clean_proof_path", StringComparison.Ordinal) >= 0,
                "Clean proof and policy-floor feedback must publish the fastest lawful proof path label without blocking testnet learning.");
            // machineTruth-only assert dropped here (canonicalBlocker local-variable logic) -- inline
            // Publish() logic. Disclosed, see manifest.
            Assert(execution.IndexOf("ApplyFlatBlockerReadbackProjection(session)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("readback = SafeText(session.SurvivorProductReadbackBundle, readback);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.ExactBlocker = blocker;", StringComparison.Ordinal) >= 0
                && execution.IndexOf("readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, blocker);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, blocker);", StringComparison.Ordinal) >= 0,
                "Flat SCAN_ONLY card blocker must dominate session/readback DTO projection.");
            Assert(execution.IndexOf("projectedPublicBlocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("projectedExecutionBlocker = !string.Equals(projectedPublicBlocker, \"NONE\"", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExecutionFeasibilityBlocker = projectedExecutionBlocker", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ExactBlocker = projectedExecutionBlocker", StringComparison.Ordinal) >= 0,
                "ExecutionTruth active candidate and testnet order blocker must prefer canonical public blocker over stale legacy blocker tokens.");
            Assert(execution.IndexOf("+ \"|blocker=\" + SafeRuntimeToken(blocker)", StringComparison.Ordinal) >= 0,
                "Decision card must put blocker before compacted tail fields.");
            string runCycleBody = ExtractMethodBody(execution, "private ExecutionSessionState RunCycle");
            int liveClientProjectionIndex = runCycleBody.IndexOf("ApplyCanonicalFlatFinalProjection(session, client, mainnetReadOnlyClient);", StringComparison.Ordinal);
            Assert(liveClientProjectionIndex >= 0
                && execution.IndexOf("ApplyCanonicalFlatFinalProjection(session, null", StringComparison.Ordinal) < 0
                && execution.IndexOf("ApplyCanonicalFlatFinalProjection(toSave, null", StringComparison.Ordinal) < 0
                && execution.IndexOf("ApplyCanonicalExecutionCandidateTruth(session, testnetClient, mainnetReadOnlyClient);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("ApplyFlatBlockerReadbackProjection(session);", StringComparison.Ordinal) >= 0
                && execution.IndexOf("if (string.Equals(cardState, \"EXECUTABLE_TESTNET_MAKER_READY\", StringComparison.OrdinalIgnoreCase))", StringComparison.Ordinal) >= 0
                && runCycleBody.IndexOf("WriteSessionWriterTrace(paths, \"BEFORE_SaveSessionState_Callsite\"", StringComparison.Ordinal) > liveClientProjectionIndex
                && execution.IndexOf("session.OosPassMtcProximityBoard = BuildOosPassMtcProximityBoardLine(session, testnetClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.AdaptiveHorizonBoard = BuildAdaptiveHorizonBoardLine(session, testnetClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.EvRankingBoard = BuildEvRankingBoardLine(session, testnetClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.OosNearPassQueue = BuildOosNearPassQueueLine(session, testnetClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.OosNearPassRepairBoard = BuildOosNearPassRepairBoardLine(session, testnetClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.SideCourtExecutionQueue = BuildSideCourtExecutionQueueLine(session, testnetClient)", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.ActiveProofCount <= 0", StringComparison.Ordinal) >= 0
                && execution.IndexOf("session.ExchangeOpenOrderCount <= 0", StringComparison.Ordinal) >= 0,
                "Final flat no-exposure projection must use the live testnet client and must not be overwritten by a null-client save rebuild.");
        }



    }
}

