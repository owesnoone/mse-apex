using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExecutionSafety;
using Apex.Domains.MakerExecution;
using Apex.Domains.RuntimeTruth;
using Apex.Platform.DiskLayout;

namespace ValidationSuite
{
    internal static partial class Program
    {
        private static void TestAggressiveOneKernelCleanArchitecture(Composition composition)
        {
            string domains = Path.Combine(composition.Paths.SourceRoot, "domains");
            Assert(File.Exists(Path.Combine(domains, "DecisionKernel", "DecisionKernel.cs"))
                && File.Exists(Path.Combine(domains, "DecisionKernel", "CandidateSnapshot.cs"))
                && File.Exists(Path.Combine(domains, "DecisionKernel", "CandidateUniverseBuilder.cs"))
                && File.Exists(Path.Combine(domains, "DecisionKernel", "GlobalOpportunitySelector.cs"))
                && File.Exists(Path.Combine(domains, "DecisionKernel", "CandidateVectorPolicy.cs"))
                && File.Exists(Path.Combine(domains, "DecisionKernel", "NativeRiskSizer.cs"))
                && File.Exists(Path.Combine(domains, "DecisionKernel", "DecisionBlockerPolicy.cs")),
                "One Kernel Architecture demands all decision-readiness and sizing assets dwell in the same package block: domains/DecisionKernel.");
            Assert(File.Exists(Path.Combine(domains, "DecisionKernel", "MakerFillRepairPolicy.cs"))
                && File.Exists(Path.Combine(domains, "DecisionKernel", "CandidateTrace.cs"))
                && File.Exists(Path.Combine(domains, "DecisionKernel", "DecisionCard.cs"))
                && File.Exists(Path.Combine(domains, "DecisionKernel", "CanonicalCostModel.cs")),
                "DecisionKernel must own the typed candidate universe, vector policy, trace, card, and cost architecture.");
            Assert(File.Exists(Path.Combine(domains, "TradingKernel", "LiveTradingKernel.cs"))
                && File.Exists(Path.Combine(domains, "TradingKernel", "LiveCycleOrchestrator.cs"))
                && File.Exists(Path.Combine(domains, "TradingKernel", "LiveCycleScheduler.cs"))
                && File.Exists(Path.Combine(domains, "TradingKernel", "RuntimeTruthPublisher.cs")),
                "TradingKernel must own the live orchestration architecture files.");
            Assert(File.Exists(Path.Combine(domains, "ExecutionSafety", "ExecutionSafetyGate.cs"))
                && File.Exists(Path.Combine(domains, "ExecutionSafety", "ExchangeReadbackGuard.cs"))
                && File.Exists(Path.Combine(domains, "ExecutionSafety", "MakerPrecheck.cs"))
                && File.Exists(Path.Combine(domains, "ExecutionSafety", "ParallelProofSlotGate.cs")),
                "ExecutionSafety must own readback, precheck, and parallel slot gates.");
            Assert(File.Exists(Path.Combine(domains, "MakerExecution", "MakerTradeIntent.cs"))
                && File.Exists(Path.Combine(domains, "MakerExecution", "MakerOrderExecutor.cs"))
                && File.Exists(Path.Combine(domains, "MakerExecution", "MakerOrderMonitor.cs"))
                && File.Exists(Path.Combine(domains, "MakerExecution", "ReduceOnlyExitManager.cs")),
                "MakerExecution must own maker intent, order execution, monitor, and reduce-only exit modules.");
            Assert(File.Exists(Path.Combine(domains, "ProofEngine", "ExchangeProofLifecycle.cs"))
                && File.Exists(Path.Combine(domains, "ProofEngine", "ProofEvaluator.cs"))
                && File.Exists(Path.Combine(domains, "ProofEngine", "ProofTruthPublisher.cs")),
                "ProofEngine must own exchange proof lifecycle and evaluation.");
            Assert(File.Exists(Path.Combine(domains, "OutcomeLab", "OutcomeSampleWriter.cs"))
                && File.Exists(Path.Combine(domains, "OutcomeLab", "MissedOpportunityAnalyzer.cs"))
                && File.Exists(Path.Combine(domains, "OutcomeLab", "LearningPolicyUpdater.cs")),
                "OutcomeLab must own non-proof learning surfaces.");
            Assert(File.Exists(Path.Combine(domains, "RuntimeTruth", "RuntimeTruthModel.cs"))
                && File.Exists(Path.Combine(domains, "RuntimeTruth", "SystemStateProjector.cs"))
                && File.Exists(Path.Combine(domains, "RuntimeTruth", "NextActionProjector.cs"))
                && File.Exists(Path.Combine(domains, "RuntimeTruth", "CockpitReadModelBuilder.cs")),
                "RuntimeTruth must own single-truth projection.");

            string allNewSource = ReadDomainFiles(domains, new[] { "DecisionKernel", "TradingKernel", "ExecutionSafety", "MakerExecution", "ProofEngine", "OutcomeLab", "RuntimeTruth" });
            Assert(allNewSource.IndexOf("MarketReadback->CandidateSnapshot[]->CandidateTrace[]->GlobalOpportunitySelector->BestLegalNowResult->DecisionCard->MakerPrecheck->MakerTradeIntent->MakerOrderExecutor->ExchangeProofLifecycle->OutcomeLab->RuntimeTruthPublisher->OperatorCockpit", StringComparison.OrdinalIgnoreCase) >= 0,
                "Clean architecture must publish the exact new pipeline order.");
            Assert(allNewSource.IndexOf("PlaceMarketOrder", StringComparison.OrdinalIgnoreCase) < 0
                && allNewSource.IndexOf("MARKET_TAKER", StringComparison.OrdinalIgnoreCase) < 0,
                "New architecture modules must not introduce market/taker execution.");
            Assert(allNewSource.IndexOf("CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase) < 0,
                "New architecture modules must not make CARD_HYDRATION_MISMATCH a structural blocker.");

            var pureSession = new ExecutionSessionState { OwnerSymbol = "BTCUSDT", SessionStatus = "SCAN_ONLY" };
            var liveKernelResult = Apex.Domains.TradingKernel.LiveTradingKernel.RunDecisionCycle(pureSession, "decision_card_state=SCAN_ONLY");
            Assert(liveKernelResult != null, "LiveTradingKernel decision cycle must execute and return a valid result without launching services.");
            var liveOrchestrator = new Apex.Domains.TradingKernel.LiveCycleOrchestrator();
            var liveOrchResult = liveOrchestrator.RunDecisionCycle(pureSession, "decision_card_state=SCAN_ONLY");
            Assert(liveOrchResult != null, "LiveCycleOrchestrator decision cycle must execute and return a valid result without launching services.");


            string decisionKernel = CachedReadAllText(Path.Combine(domains, "DecisionKernel", "DecisionKernel.cs"));
            string universeBuilder = CachedReadAllText(Path.Combine(domains, "DecisionKernel", "CandidateUniverseBuilder.cs"));
            string selector = CachedReadAllText(Path.Combine(domains, "DecisionKernel", "GlobalOpportunitySelector.cs"));
            Assert(decisionKernel.IndexOf("CandidateUniverseBuilder.Build", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("BuildCompatibilitySurfaceSeeds", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("VECTOR_HORIZON_EVALUATION_REQUIRES_FRESH_TYPED_ECONOMICS", StringComparison.OrdinalIgnoreCase) >= 0,
                "DecisionKernel must source candidates through CandidateUniverseBuilder while old runtime surfaces are only compatibility seeds.");
            Assert(universeBuilder.IndexOf("AddImmediateHorizonVector(result, BuildVectorSeeds(result))", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("AddClassificationBreadthSeeds", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("POSITIVE_NET_HUNTER_CLASSIFICATION_SEED", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("session.RouteSurvivalVerdict", StringComparison.OrdinalIgnoreCase) < 0,
                "CandidateUniverseBuilder must vectorize the expanded native universe, ingest market-breadth classification seeds for hydration only, and must not use RouteSurvivalVerdict as internal decision evidence.");
            Assert(universeBuilder.IndexOf("HasSurfaceEconomicsWithoutBook", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("HydratePublicTestnetBook(candidate)", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("https://testnet.binancefuture.com/fapi/v1/ticker/bookTicker?symbol=", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("BuildPostOnlyEntryFromBook(candidate)", StringComparison.OrdinalIgnoreCase) >= 0,
                "CandidateUniverseBuilder must hydrate missing public testnet book for already-economics-scoped hot rows so typed-economics breadth is not stuck behind current-owner-only book evidence.");
            Assert(universeBuilder.IndexOf("AddNativeSurfaceTokenCandidates", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("VECTOR_HORIZON_CONSERVATIVE_WEAK_ECONOMICS", StringComparison.OrdinalIgnoreCase) >= 0
                && universeBuilder.IndexOf("HYDRATE_POSITIVE_NET_TYPED_BREADTH", StringComparison.OrdinalIgnoreCase) >= 0,
                "CandidateUniverseBuilder must expand multi-token boards and conservatively type weak same-symbol horizon economics without creating fake submit passes.");
            string coreKernelSource = decisionKernel
                + "\n" + universeBuilder
                + "\n" + selector
                + "\n" + CachedReadAllText(Path.Combine(domains, "DecisionKernel", "CandidateVectorPolicy.cs"))
                + "\n" + CachedReadAllText(Path.Combine(domains, "DecisionKernel", "NativeRiskSizer.cs"))
                + "\n" + CachedReadAllText(Path.Combine(domains, "DecisionKernel", "DecisionBlockerPolicy.cs"));
            int compatibilityCallCount = CountOccurrences(coreKernelSource, "RuntimeCompatibilityProjection.");
            Assert(compatibilityCallCount == 1
                && universeBuilder.IndexOf("RuntimeCompatibilityProjection.BuildCompatibilitySurfaceSeeds", StringComparison.OrdinalIgnoreCase) >= 0,
                "Core one-kernel code may call RuntimeCompatibilityProjection only once to ingest output-only compatibility seeds.");
            Assert(coreKernelSource.IndexOf("KernelText.", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("source=CandidateSnapshot+DecisionKernel+KernelText", StringComparison.OrdinalIgnoreCase) >= 0,
                "Core one-kernel code must use KernelText for parse/format/normalization instead of the compatibility adapter.");
            Assert(selector.IndexOf("CandidateVectorPolicy.LawfulTier", StringComparison.OrdinalIgnoreCase) >= 0
                && selector.IndexOf("IsCompatibilityFallback", StringComparison.OrdinalIgnoreCase) >= 0
                && selector.IndexOf("CostGapBps", StringComparison.OrdinalIgnoreCase) >= 0
                && selector.IndexOf("MakerFillAdmission", StringComparison.OrdinalIgnoreCase) >= 0,
                "GlobalOpportunitySelector must rank native lawful tier before economics and maker admission while compatibility rows stay output-only.");
            Assert(decisionKernel.IndexOf("DecisionBlockerPolicy.NextAction", StringComparison.OrdinalIgnoreCase) >= 0,
                "DecisionKernel must use a centralized blocker-to-next-action policy.");
            Assert(CachedReadAllText(Path.Combine(domains, "DecisionKernel", "DecisionBlockerPolicy.cs")).IndexOf("HYDRATE_POSITIVE_NET_TYPED_BREADTH", StringComparison.OrdinalIgnoreCase) >= 0,
                "Expected-net failures must publish the positive-net typed breadth repair path instead of generic passive promotion.");
            Assert(decisionKernel.IndexOf("gate_funnel=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("hot_lane_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("best_repair_candidate=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("best_successor_blocker=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("best_successor_next_action=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("best_hydration_candidate=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("rotation_mode=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("repair_sequence=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("maker_fill_gap=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("maker_fill_repair_ladder=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("maker_fill_repair_urgency=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("maker_fill_current_entry=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("maker_fill_best_post_only_entry=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("maker_fill_price_repair_applied=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("filter_hydration_lane_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("maker_fill_lane_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("oos_recheck_lane_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("best_filter_hydration_candidate=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("best_oos_recheck_candidate=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("typed_economics_breadth_state=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("fanout_next_work=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("fanout_next_candidate=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("fanout_next_action=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("exchange_filter_status=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("entry_limit_price=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("book_bid=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("book_ask=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("maker_fill_repair_action=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("maker_fill_repair_result=", StringComparison.OrdinalIgnoreCase) >= 0,
                "DecisionKernel must project gate funnel counts, hot-lane repair candidates, scoped successors, hydration candidates, entry/book/filter status, rotation mode, and maker-fill repair telemetry for operator speed.");
            Assert(decisionKernel.IndexOf("active_typed_universe_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("positive_net_hunter_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("positive_net_hunter_best=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("near_trade_lane_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("closest_to_trade=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("gate_latency_summary=", StringComparison.OrdinalIgnoreCase) >= 0,
                "DecisionKernel must publish active typed universe, positive-net hunter, near-trade, closest-to-trade, and latency summary telemetry from the one-kernel result.");
            Assert(decisionKernel.IndexOf("SelectFinalBlocker", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernel.IndexOf("MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase) >= 0,
                "DecisionKernel must replace generic maker-precheck-not-run blockers with the exact typed gate blocker when available.");
            Assert(CachedReadAllText(Path.Combine(domains, "DecisionKernel", "CanonicalCostModel.cs")).IndexOf("COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0
                && CachedReadAllText(Path.Combine(domains, "DecisionKernel", "CanonicalCostModel.cs")).IndexOf("BuildMissingFields", StringComparison.OrdinalIgnoreCase) >= 0,
                "Canonical cost must not report scoped cost ready when executable economics or submit fields are missing.");
            Assert(File.Exists(Path.Combine(domains, "DecisionKernel", "NativeRiskSizer.cs"))
                && CachedReadAllText(Path.Combine(domains, "DecisionKernel", "NativeRiskSizer.cs")).IndexOf("NATIVE_EXPECTED_MOVE_NOTIONAL", StringComparison.OrdinalIgnoreCase) >= 0
                && CachedReadAllText(Path.Combine(domains, "DecisionKernel", "DecisionBlockerPolicy.cs")).IndexOf("HYDRATE_TESTNET_FILTERS_AND_RISK_SIZE", StringComparison.OrdinalIgnoreCase) >= 0
                && CachedReadAllText(Path.Combine(domains, "DecisionKernel", "DecisionBlockerPolicy.cs")).IndexOf("HYDRATE_TESTNET_FILTERS", StringComparison.OrdinalIgnoreCase) >= 0,
                "DecisionKernel must size native candidates before canonical cost and publish exact risk-size repair actions.");
            Assert(CachedReadAllText(Path.Combine(domains, "DecisionKernel", "DecisionCardExactMatcher.cs")).IndexOf("CARD_INCOMPLETE_NON_EXECUTABLE", StringComparison.OrdinalIgnoreCase) >= 0
                && CachedReadAllText(Path.Combine(domains, "ExecutionSafety", "MakerPrecheck.cs")).IndexOf("POST_ONLY_PRICE_WOULD_CROSS_SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                && CachedReadAllText(Path.Combine(domains, "ExecutionSafety", "MakerPrecheck.cs")).IndexOf("BOOK_SNAPSHOT_MISSING", StringComparison.OrdinalIgnoreCase) >= 0,
                "Exact match and maker precheck must separate incomplete card, missing book, and post-only crossing blockers.");

            string resultSource = CachedReadAllText(Path.Combine(domains, "DecisionKernel", "BestLegalNowResult.cs"));
            Assert(resultSource.IndexOf("List<CandidateSnapshot> Candidates", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("List<CandidateTrace> Traces", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("CanonicalCostModel CanonicalCost", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("DecisionCard DecisionCard", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("MakerPrecheckResult MakerPrecheck", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("MakerTradeIntent TradeIntent", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("MakerFillRepairResult MakerFillRepair", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string GateFunnel", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("int HotLaneCount", StringComparison.OrdinalIgnoreCase) >= 0,
                "DecisionKernelResult must expose candidates, traces, cost, card, precheck, maker intent, maker-fill repair, and gate funnel as one typed bundle.");
            Assert(resultSource.IndexOf("string BestSuccessorBlocker", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string BestSuccessorNextAction", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("decimal BestSuccessorMakerFillAdmission", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string BestHydrationCandidateId", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string FanoutNextWork", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string FanoutNextCandidateId", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string FanoutNextAction", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string TypedEconomicsBreadthState", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string BestPositiveNetCandidateId", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string FanoutTopCandidates", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string BestHorizonByNet", StringComparison.OrdinalIgnoreCase) >= 0,
                "DecisionKernelResult must expose typed successor, hydration, OOS recheck, and fanout telemetry so maker-fill rotation does not depend on legacy board text.");
            Assert(resultSource.IndexOf("int ActiveTypedUniverseCount", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("int PositiveNetHunterCount", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string PositiveNetHunterBestCandidateId", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string NearTradeTopCandidates", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string ClosestToTradeCandidateId", StringComparison.OrdinalIgnoreCase) >= 0
                && resultSource.IndexOf("string GateLatencySummary", StringComparison.OrdinalIgnoreCase) >= 0,
                "DecisionKernelResult must expose market-wide positive-net hunter and closest-to-trade telemetry.");

            string runtimeSubmit = CachedReadAllText(Path.Combine(domains, "ExchangeClient", "FastLoopOrchestrator.OosFinalizerRuntime.cs"));
            // Was: "fast maker submit must bridge through MakerTradeIntent and stay LIMIT GTX maker-only."
            // The legacy submit path it guarded was deleted in the 2026-07-21 teardown (stage 2), which
            // makes that assertion vacuously true -- there is no submit left to keep maker-only. Rewritten
            // to the stronger property the deletion actually establishes. A guard over deleted code must
            // become a guard that the code stays deleted, or it protects nothing while still reading like
            // protection, which is worse than having no test at all.
            Assert(runtimeSubmit.IndexOf("PlaceMarketOrder", StringComparison.OrdinalIgnoreCase) < 0
                && runtimeSubmit.IndexOf("PlaceLimitMakerOrder", StringComparison.OrdinalIgnoreCase) < 0
                && runtimeSubmit.IndexOf("PlaceLimitOrder", StringComparison.OrdinalIgnoreCase) < 0,
                "The legacy OOS finalizer must place NO orders at all -- not maker, not taker. Its entry path was deleted on 2026-07-21 because unreachable placement code beside a live trading path is a second, untested route to the exchange that any future edit to a guard silently re-arms. EdgeLibrary is the sole decision source for new entries.");

            string decisionKernelSource = CachedReadAllText(Path.Combine(domains, "DecisionKernel", "DecisionKernel.cs"));
            Assert(decisionKernelSource.IndexOf("fanout_next_work=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernelSource.IndexOf("fanout_next_candidate=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernelSource.IndexOf("fanout_next_action=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernelSource.IndexOf("typed_economics_breadth_state=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernelSource.IndexOf("best_positive_net_candidate=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernelSource.IndexOf("fanout_top_candidates=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernelSource.IndexOf("best_horizon_by_net=", StringComparison.OrdinalIgnoreCase) >= 0
                && decisionKernelSource.IndexOf("ApplyFanoutNextWork", StringComparison.OrdinalIgnoreCase) >= 0,
                "CandidateScanTruth must publish the one-kernel parallel next-work lane instead of hiding repair work behind a single compact blocker.");

            string runtimeCard = ReadLiveExecutionSource(composition);
            string binanceClient = CachedReadAllText(Path.Combine(domains, "ExchangeClient", "UnifiedExchangeClient.cs"));
            string nativeRiskSizer = CachedReadAllText(Path.Combine(domains, "DecisionKernel", "NativeRiskSizer.cs"));
            Assert(nativeRiskSizer.IndexOf("HydratePublicTestnetFilters(candidate)", StringComparison.OrdinalIgnoreCase) >= 0
                && nativeRiskSizer.IndexOf("https://testnet.binancefuture.com", StringComparison.OrdinalIgnoreCase) >= 0
                && nativeRiskSizer.IndexOf("https://fapi.binance.com", StringComparison.OrdinalIgnoreCase) >= 0
                && nativeRiskSizer.IndexOf("/fapi/v1/exchangeInfo?symbol=", StringComparison.OrdinalIgnoreCase) >= 0
                && nativeRiskSizer.IndexOf("ParseFilterDecimal(body, \"LOT_SIZE\", \"stepSize\")", StringComparison.OrdinalIgnoreCase) >= 0
                && nativeRiskSizer.IndexOf("ParseFilterDecimal(body, \"PRICE_FILTER\", \"tickSize\")", StringComparison.OrdinalIgnoreCase) >= 0
                && nativeRiskSizer.IndexOf("ParseFilterDecimal(body, \"MIN_NOTIONAL\", \"notional\")", StringComparison.OrdinalIgnoreCase) >= 0,
                "NativeRiskSizer must dynamically select mainnet or testnet Binance exchangeInfo endpoint and parse exact symbol filters.");
            Assert(binanceClient.IndexOf("GetFuturesSymbolInfo", StringComparison.OrdinalIgnoreCase) >= 0
                && binanceClient.IndexOf("/fapi/v1/exchangeInfo?symbol=", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("testnetClient.GetFuturesSymbolInfo(symbol)", StringComparison.OrdinalIgnoreCase) >= 0,
                "One-kernel filter hydration must use exact per-symbol Binance testnet exchangeInfo before broad universe or lot-size fallbacks.");
            int firstKernelBuild = runtimeCard.IndexOf("session.CandidateScanTruth = Apex.Domains.DecisionKernel.CandidateDecisionKernel.BuildOneKernelTruth(session, session.CandidateScanTruth);", StringComparison.OrdinalIgnoreCase);
            int postScanHydration = firstKernelBuild < 0 ? -1 : runtimeCard.IndexOf("ApplyOneKernelDirectTestnetFilterProjection(session, testnetClient);", firstKernelBuild, StringComparison.OrdinalIgnoreCase);
            int postHydrationKernelBuild = postScanHydration < 0 ? -1 : runtimeCard.IndexOf("session.CandidateScanTruth = Apex.Domains.DecisionKernel.CandidateDecisionKernel.BuildOneKernelTruth(session, session.CandidateScanTruth);", postScanHydration, StringComparison.OrdinalIgnoreCase);
            Assert(firstKernelBuild >= 0 && postScanHydration > firstKernelBuild && postHydrationKernelBuild > postScanHydration,
                "One-kernel direct filter hydration must run after the fresh candidate scan and rebuild scan truth again so selected candidate filters do not depend on legacy survivor target text.");
            Assert(runtimeCard.IndexOf("PASS_TYPED_CARD_REBUILT", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("EXACT_CARD_STRUCTURAL_MATCH", StringComparison.OrdinalIgnoreCase) >= 0,
                "Legacy card hydration gate must rebuild complete cards from canonical cost instead of publishing hydration mismatch as a live blocker.");
            Assert(runtimeCard.IndexOf("\"min_notional\", readbackMinNotional", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("\"step_size\", readbackStepSize", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("\"tick_size\", readbackTickSize", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("\"exchange_filter_status\", readbackFilterStatus", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("\"one_kernel_filter_hydration\", readbackFilterSource", StringComparison.OrdinalIgnoreCase) >= 0,
                "Runtime final readback/card projection must front-load exchange filter fields so compact runtime truth can feed native one-kernel sizing on the next cycle.");
            Assert(runtimeCard.IndexOf("BuildRiskSizingTruthLine(session, testnetClient)", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("testnetClient.GetFuturesSymbolInfo(symbol)", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("|exchange_filter_status=\" + SafeRuntimeToken(exchangeFilterStatus)", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("|filter_source=\" + SafeRuntimeToken(filterSource)", StringComparison.OrdinalIgnoreCase) >= 0,
                "RiskSizingTruth must hydrate exact testnet exchange filters directly so NativeRiskSizer does not depend on legacy survivor readback for selected candidate filters.");
            Assert(runtimeCard.IndexOf("string.Equals(safe, \"MAKER_FILL_ADMISSION_TOO_LOW\"", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("return \"REFRESH_BOOK_DEPTH_OR_ROTATE\"", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("\"entry_limit_price\", executableCardHydrated ? envelope.ExactCardEntryLimitPrice : \"0\"", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("\"qty\", executableCardHydrated ? envelope.ExactCardQty : \"0\"", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("\"size_usdt\", executableCardHydrated ? envelope.ExactCardSizeUsdt : \"0\"", StringComparison.OrdinalIgnoreCase) >= 0,
                "Maker-fill admission failure must preserve the complete typed card/intent fields and map directly to the book-depth refresh or rotation repair path.");
            Assert(runtimeCard.IndexOf("bool cardComplete = string.Equals(ExtractDelimitedValue(scan, \"card_state\"), \"CARD_COMPLETE\"", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("\"entry_limit_price\", FirstNonNone(ExtractDelimitedValue(scan, \"entry_limit_price\")", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("\"card_completeness\", cardComplete ? \"CARD_COMPLETE\" : \"CARD_INCOMPLETE_NON_EXECUTABLE\"", StringComparison.OrdinalIgnoreCase) >= 0,
                "One-kernel card projection must keep complete maker-fill-blocked cards hydrated from CandidateScanTruth instead of reverting to SCAN_ONLY zero-entry legacy cards.");
            string runtimeCardNormalized = runtimeCard.Replace("\r\n", "\n");
            Assert(runtimeCardNormalized.IndexOf("ApplyOneKernelCandidateScanCardProjection(session);\n            session.RiskSizingTruth = BuildRiskSizingTruthLine(session, testnetClient);\n            session.SurvivorProductReadbackBundle = SetDelimitedValue", StringComparison.OrdinalIgnoreCase) >= 0,
                "RiskSizingTruth must be rebuilt after final one-kernel scan/card projection so runtime risk truth cannot lag behind CandidateScanTruth.");
            Assert(runtimeCard.IndexOf("ApplyHotSessionCompaction(session, testnetClient)", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeCard.IndexOf("private static void ApplyHotSessionCompaction(ExecutionSessionState session, UnifiedExchangeClient testnetClient = null)", StringComparison.OrdinalIgnoreCase) >= 0,
                "Hot session compaction must receive the testnet client so its final one-kernel card projection can rebuild filter-aware RiskSizingTruth.");
            string schedulerRuntime = CachedReadAllText(Path.Combine(domains, "ExchangeClient", "FastLoopOrchestrator.SchedulerRuntime.cs"));
            Assert(schedulerRuntime.IndexOf("\"step_size\", \"tick_size\", \"filter_status\", \"exchange_filter_status\", \"filter_source\", \"one_kernel_filter_hydration\"", StringComparison.OrdinalIgnoreCase) >= 0,
                "Hot session survivor readback compaction must preserve one-kernel exchange filter fields for runtime and Cockpit visibility.");

            // REWRITTEN 2026-08-12 (was text-shape: grepped MachineTruthService.cs source for ~20
            // method names as substrings, the exact "verifies the SHAPE of the source, never the
            // behaviour" anti-pattern this file's own OOS-finalizer assertion above already flags).
            // Both assertions covered exactly one function, DetermineDtoPrimaryExactBlocker -- pure,
            // deterministic, no I/O (string + private DTO in, string out) and therefore directly
            // callable through reflection, same pattern MainnetSafetyTests.cs already uses on the
            // same private nested CanonicalExecutionTruthView. See
            // architecture design docs for the full
            // investigation -- this was step 1-3 of that plan, not a drive-by rewrite.
            TestMachineTruthOneKernelBlockerPriority();

            string runtimeTruth = CachedReadAllText(Path.Combine(domains, "RuntimeTruth", "RuntimeTruthModel.cs"));
            string cockpitProjection = CachedReadAllText(Path.Combine(domains, "RuntimeTruth", "CockpitReadModelBuilder.cs"));
            Assert(runtimeTruth.IndexOf("List<CandidateSnapshot> Candidates", StringComparison.OrdinalIgnoreCase) >= 0
                && runtimeTruth.IndexOf("List<CandidateTrace> Traces", StringComparison.OrdinalIgnoreCase) >= 0
                && cockpitProjection.IndexOf("candidate_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && cockpitProjection.IndexOf("trace_count=", StringComparison.OrdinalIgnoreCase) >= 0,
                "RuntimeTruthModel and Cockpit projection must expose typed candidate universe and trace counts from one source.");

            TestOneKernelBehavioralContracts();
        }

        private static void TestOneKernelBehavioralContracts()
        {
            CandidateSnapshot ready = BuildReadyCandidate("AAAUSDT", "LONG", "30m");
            CanonicalCostModel cost = CanonicalCostModel.FromCandidate(ready);
            DecisionCard card = DecisionCardBuilder.Build(ready, cost);
            MakerTradeIntent intent = MakerTradeIntent.FromCard(card);
            DecisionCardExactMatchResult exact = DecisionCardExactMatcher.Match(card, intent);
            MakerPrecheckResult precheck = MakerPrecheck.Evaluate(ready);
            Assert(string.Equals(cost.CostStatus, "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase)
                && string.Equals(card.Completeness, "CARD_COMPLETE", StringComparison.OrdinalIgnoreCase)
                && exact.Passed
                && string.Equals(MakerOrderExecutor.ValidateIntent(intent), "INTENT_VALID", StringComparison.OrdinalIgnoreCase)
                && precheck.Passed,
                "Complete typed candidate must produce scoped cost, complete card, exact intent match, and maker precheck pass by construction.");

            CandidateSnapshot repairableFill = BuildReadyCandidate("FILLUSDT", "LONG", "30m");
            repairableFill.BookBidPrice = 99.00m;
            repairableFill.BookAskPrice = 99.02m;
            repairableFill.PriceReference = 99.01m;
            repairableFill.EntryLimitPrice = 99.00m;
            repairableFill.MakerFillAdmission = 0.7200m;
            repairableFill.SideStability = 0.8000m;
            repairableFill.LevelQuality = 0.7000m;
            repairableFill.CurrentBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
            repairableFill.NextAction = "REFRESH_BOOK_DEPTH_OR_ROTATE";
            MakerFillRepairResult repairResult = MakerFillRepairPolicy.Apply(repairableFill);
            Assert(string.Equals(repairResult.Result, "PASSIVE_PRICE_REPAIR_APPLIED", StringComparison.OrdinalIgnoreCase)
                && repairableFill.MakerFillAdmission >= 0.8500m
                && repairResult.BestLegalEntryPrice > 0m
                && repairResult.RepairLadder.IndexOf("best_post_only_entry:", StringComparison.OrdinalIgnoreCase) >= 0
                && string.Equals(repairableFill.CurrentBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(repairableFill.NextAction, "RUN_FAST_MAKER_PRECHECK", StringComparison.OrdinalIgnoreCase),
                "Tight-book maker-fill repair may only lift a typed candidate into precheck when passive GTX price evidence keeps post-only law.");

            CandidateSnapshot repriceFill = BuildReadyCandidate("RPRICEUSDT", "SHORT", "30m");
            repriceFill.BookBidPrice = 99.00m;
            repriceFill.BookAskPrice = 99.02m;
            repriceFill.PriceReference = 99.01m;
            repriceFill.EntryLimitPrice = 99.04m;
            repriceFill.MakerFillAdmission = 0.7100m;
            repriceFill.SideStability = 0.8000m;
            repriceFill.LevelQuality = 0.7000m;
            repriceFill.CurrentBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
            repriceFill.NextAction = "REFRESH_BOOK_DEPTH_OR_ROTATE";
            MakerFillRepairResult repriceResult = MakerFillRepairPolicy.Apply(repriceFill);
            Assert(string.Equals(repriceResult.Result, "PASSIVE_PRICE_REPAIR_APPLIED", StringComparison.OrdinalIgnoreCase)
                && repriceResult.PriceRepairApplied
                && repriceFill.EntryLimitPrice == repriceResult.BestLegalEntryPrice
                && repriceFill.EntryLimitPrice > repriceFill.BookBidPrice,
                "Maker-fill repair must recompute the best lawful post-only GTX entry before precheck, not keep a stale worse entry price.");

            CandidateSnapshot wideFill = BuildReadyCandidate("WIDEUSDT", "SHORT", "30m");
            wideFill.BookBidPrice = 98m;
            wideFill.BookAskPrice = 100m;
            wideFill.PriceReference = 99m;
            wideFill.EntryLimitPrice = 100m;
            wideFill.MakerFillAdmission = 0.4800m;
            wideFill.CurrentBlocker = "NONE";
            MakerFillRepairResult wideRepair = MakerFillRepairPolicy.Apply(wideFill);
            Assert(string.Equals(wideRepair.Result, "ROTATE_REQUIRED_MAKER_FILL_STILL_LOW", StringComparison.OrdinalIgnoreCase)
                && string.Equals(wideFill.CurrentBlocker, "MAKER_FILL_ADMISSION_TOO_LOW", StringComparison.OrdinalIgnoreCase)
                && string.Equals(wideFill.NextAction, "REFRESH_BOOK_DEPTH_OR_ROTATE", StringComparison.OrdinalIgnoreCase),
                "Wide-book maker-fill failure must stay blocked with refresh-depth-or-rotate, not fake an executable pass.");

            CandidateSnapshot richButUnfillable = BuildReadyCandidate("RICHUSDT", "LONG", "30m");
            richButUnfillable.MakerFillAdmission = 0.4800m;
            richButUnfillable.ExpectedNetBps = 99m;
            richButUnfillable.MoveToCostRatio = 99m;
            richButUnfillable.CurrentBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
            richButUnfillable.NextAction = "REFRESH_BOOK_DEPTH_OR_ROTATE";
            CandidateVectorPolicy.Apply(richButUnfillable);
            CandidateSnapshot fillAdmittedSuccessor = BuildReadyCandidate("PASSUSDT", "LONG", "15m");
            fillAdmittedSuccessor.MakerFillAdmission = 0.9000m;
            fillAdmittedSuccessor.ExpectedNetBps = 6m;
            fillAdmittedSuccessor.MoveToCostRatio = 3.5m;
            CandidateVectorPolicy.Apply(fillAdmittedSuccessor);
            CandidateSnapshot selectedSuccessor = GlobalOpportunitySelector.SelectBestMakerFillSuccessor(new List<CandidateSnapshot> { richButUnfillable, fillAdmittedSuccessor }, richButUnfillable);
            Assert(selectedSuccessor != null && string.Equals(selectedSuccessor.Id, fillAdmittedSuccessor.Id, StringComparison.OrdinalIgnoreCase),
                "Maker-fill rotation must prefer a lower-net scoped native successor that can lawfully reach submit over a prettier candidate stuck below maker-fill admission.");

            CandidateSnapshot repairableSuccessor = BuildReadyCandidate("REPRUSDT", "LONG", "15m");
            repairableSuccessor.BookBidPrice = 99.00m;
            repairableSuccessor.BookAskPrice = 99.02m;
            repairableSuccessor.PriceReference = 99.01m;
            repairableSuccessor.EntryLimitPrice = 99.00m;
            repairableSuccessor.MakerFillAdmission = 0.7200m;
            repairableSuccessor.SideStability = 0.8000m;
            repairableSuccessor.LevelQuality = 0.7000m;
            repairableSuccessor.CurrentBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
            repairableSuccessor.NextAction = "REFRESH_BOOK_DEPTH_OR_ROTATE";
            CandidateVectorPolicy.Apply(repairableSuccessor);
            CandidateSnapshot repairSelected = GlobalOpportunitySelector.SelectBestMakerFillSuccessor(new List<CandidateSnapshot> { richButUnfillable, repairableSuccessor }, richButUnfillable);
            Assert(repairSelected != null && string.Equals(repairSelected.Id, repairableSuccessor.Id, StringComparison.OrdinalIgnoreCase),
                "Maker-fill rotation must include candidates that become lawful after passive GTX book refresh and queue-admission recompute.");

            CandidateSnapshot placeholder = BuildReadyCandidate("BBBUSDT", "SHORT", "1h");
            placeholder.IsPlaceholder = true;
            placeholder.CurrentBlocker = "HORIZON_TYPED_ECONOMICS_MISSING";
            placeholder.GateBlocker = "HORIZON_TYPED_ECONOMICS_MISSING";
            placeholder.ExpectedNetBps = 999m;
            CandidateSnapshot selected = GlobalOpportunitySelector.SelectBest(new List<CandidateSnapshot> { placeholder, ready });
            Assert(selected != null && string.Equals(selected.Id, ready.Id, StringComparison.OrdinalIgnoreCase),
                "Placeholder horizon candidates must not outrank candidates with real scoped economics.");

            CandidateSnapshot compatibility = BuildReadyCandidate("ZZZUSDT", "SHORT", "1h");
            compatibility.IsCompatibilityFallback = true;
            compatibility.ExpectedNetBps = 999m;
            compatibility.MoveToCostRatio = 99m;
            compatibility.MakerFillAdmission = 1m;
            CandidateSnapshot nativeSelected = GlobalOpportunitySelector.SelectBest(new List<CandidateSnapshot> { compatibility, ready });
            Assert(nativeSelected != null && string.Equals(nativeSelected.Id, ready.Id, StringComparison.OrdinalIgnoreCase),
                "Compatibility candidates may be visible for microscope/output projection, but must not become selected best.");

            CandidateSnapshot nearFill = BuildReadyCandidate("NEARUSDT", "LONG", "15m");
            nearFill.MakerFillAdmission = 0.8200m;
            nearFill.CurrentBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
            nearFill.GateBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
            CandidateSnapshot richButFarFill = BuildReadyCandidate("FARUSDT", "LONG", "15m");
            richButFarFill.MakerFillAdmission = 0.4800m;
            richButFarFill.MoveToCostRatio = 99m;
            richButFarFill.ExpectedNetBps = 99m;
            richButFarFill.CurrentBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
            richButFarFill.GateBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
            CandidateSnapshot fillReadySelected = GlobalOpportunitySelector.SelectBest(new List<CandidateSnapshot> { richButFarFill, nearFill });
            Assert(fillReadySelected != null && string.Equals(fillReadySelected.Id, nearFill.Id, StringComparison.OrdinalIgnoreCase),
                "At the maker-fill gate, selector must prefer the candidate closest to lawful submit over prettier MTC/net that still cannot fill.");

            var session = new ExecutionSessionState();
            session.OwnerSymbol = "AAAUSDT";
            session.FinalSideDecision = "LONG";
            session.EntryLimitPrice = 99m;
            session.BookBidPrice = 98m;
            session.BookAskPrice = 100m;
            session.ExchangeLeverage = 3;
            session.DecisionCardTruth = "symbol=AAAUSDT|idea_side=LONG|executable_side=LONG|horizon=30m|route=USDT_MAKER|style=MAKER_POST_ONLY|entry_limit_price=99|qty=1|size_usdt=99|leverage=3|expected_move_bps=10|total_cost_bps=2|mtc=5|cost_gap_bps=0|oos_verdict=OOS_PASS";
            session.CostForensicTruth = "symbol=AAAUSDT|side=LONG|horizon=30m|entry_price=99|qty=1|size_usdt=99|expected_move_bps=10|total_cost_bps=2|expected_net_bps=8|mtc=5|cost_gap_bps=0";
            session.NoLegalSlotRankedRejects = "r1=BBBUSDT_SHORT_1h";
            session.SurvivorProductReadbackBundle = "min_notional=5|step_size=1|tick_size=0.01";
            List<CandidateSnapshot> candidates = CandidateUniverseBuilder.Build(session, "horizon=30m|oos=OOS_PASS");
            CandidateSnapshot tokenCandidate = FindCandidate(candidates, "BBBUSDT_SHORT_1h");
            Assert(tokenCandidate != null
                && tokenCandidate.IsPlaceholder
                && tokenCandidate.EntryLimitPrice <= 0m
                && tokenCandidate.Quantity <= 0m
                && string.Equals(tokenCandidate.GateBlocker, "HORIZON_TYPED_ECONOMICS_MISSING", StringComparison.OrdinalIgnoreCase),
                "Unscoped compatibility surface tokens must become microscope repair candidates, not executable clones with inherited economics.");
            session.NoLegalSlotRankedRejects = "rank1=BBBUSDT_SHORT_1h|rank2=CCCUSDT_LONG_30m|rank3=DDDUSDT_SHORT_4h|oos=OOS_PASS";
            List<CandidateSnapshot> expandedTokens = CandidateUniverseBuilder.Build(session, "horizon=30m|oos=OOS_PASS");
            Assert(FindCandidate(expandedTokens, "CCCUSDT_LONG_30m") != null
                && FindCandidate(expandedTokens, "DDDUSDT_SHORT_4h") != null,
                "Native candidate universe must expand every candidate token from compact ranked board rows, not only the first rank token.");


            BestLegalNowResult result = CandidateDecisionKernel.Decide(session, "horizon=30m|oos=OOS_PASS|mainnet_state=WAIT_OWNER_ARM");
            System.Console.WriteLine("DEBUG: TypedEconomicsCount=" + result.TypedEconomicsCount);
            System.Console.WriteLine("DEBUG: TypedEconomicsBreadthState=" + result.TypedEconomicsBreadthState);

            Assert(result.BestCandidate != null
                && !result.BestCandidate.IsCompatibilityFallback
                && string.Equals(result.BestCandidate.DataSource, CandidateUniverseBuilder.Owner, StringComparison.OrdinalIgnoreCase),
                "DecisionKernel selected path must be native CandidateUniverseBuilder output, not legacy compatibility boards.");
            Assert(string.Equals(result.BestSuccessorCandidateId, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(result.BestHydrationCandidateId, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(result.BestHydrationNextAction, "HYDRATE_HORIZON_TYPED_ECONOMICS", StringComparison.OrdinalIgnoreCase),
                "DecisionKernel must not label placeholder horizons as scoped successors; they must remain explicit hydration candidates.");
            Assert(result.TypedEconomicsCount > 0
                && !string.Equals(result.TypedEconomicsBreadthState, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(result.FanoutNextWork, "HYDRATE_TYPED_ECONOMICS_FOR_ACTIVE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(result.FanoutNextCandidateId, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(result.FanoutNextAction, "HYDRATE_HORIZON_TYPED_ECONOMICS", StringComparison.OrdinalIgnoreCase),
                "A maker-fill-blocked typed owner with OOS-pass placeholders must publish the parallel typed-economics hydration fanout without changing the top-level blocker.");


            RuntimeTruthModel truth = SystemStateProjector.FromDecisionKernel(result, "LOCKED_NO_PROOF");
            string projected = CockpitReadModelBuilder.ProjectCompact(truth);
            Assert(projected.IndexOf("runtime_truth=ONE_KERNEL", StringComparison.OrdinalIgnoreCase) >= 0
                && projected.IndexOf("candidate_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && projected.IndexOf("mainnet_state=LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase) >= 0,
                "RuntimeTruth projection must be derived from DecisionKernelResult and expose candidate counts plus mainnet lock.");

            var nativeSizingSession = new ExecutionSessionState();
            nativeSizingSession.OwnerSymbol = "CRCLUSDT";
            nativeSizingSession.FinalSideDecision = "SHORT";
            nativeSizingSession.EntryLimitPrice = 77.63m;
            nativeSizingSession.EntryReferencePrice = 77.54m;
            nativeSizingSession.BookBidPrice = 77.54m;
            nativeSizingSession.BookAskPrice = 77.63m;
            nativeSizingSession.ExchangeLeverage = 3;
            nativeSizingSession.ExpectedGrossMovePct = 0.50m;
            nativeSizingSession.ExpectedGrossMoveUsdt = 2.5064m;
            nativeSizingSession.SpreadSnapshotBps = 11.6069m;
            nativeSizingSession.FillProbabilityScore = 0.48m;
            nativeSizingSession.OosRouteValidity = "OOS_PASS";
            nativeSizingSession.ExactBlocker = "OOS_NOT_VALIDATED";
            nativeSizingSession.ExactNextAction = "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
            nativeSizingSession.SurvivorProductReadbackBundle = "min_notional=5|step_size=1|tick_size=0.000001";
             BestLegalNowResult nativeResult = CandidateDecisionKernel.Decide(nativeSizingSession, "horizon=30m|oos=OOS_PASS|mainnet_state=WAIT_OWNER_ARM");
             Assert(nativeResult.BestCandidate != null
                 && nativeResult.BestCandidate.Quantity > 0m
                 && nativeResult.BestCandidate.SizeUsdt > 0m
                 && string.Equals(nativeResult.BestCandidate.RiskSizingVerdict, "RISK_SIZE_READY", StringComparison.OrdinalIgnoreCase)
                 && string.Equals(nativeResult.CanonicalCost.CostStatus, "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase)
                 && string.Equals(nativeResult.FinalBlocker, "MAKER_FILL_ADMISSION_TOO_LOW", StringComparison.OrdinalIgnoreCase)
                 && string.Equals(nativeResult.NextAction, "REFRESH_BOOK_DEPTH_OR_ROTATE", StringComparison.OrdinalIgnoreCase)
                 && nativeResult.MakerFillRepair != null
                 && string.Equals(nativeResult.MakerFillRepair.Result, "ROTATE_REQUIRED_MAKER_FILL_STILL_LOW", StringComparison.OrdinalIgnoreCase)
                 && nativeResult.GateFunnel.IndexOf("started=", StringComparison.OrdinalIgnoreCase) >= 0
                 && nativeResult.GateFunnel.IndexOf("maker_fill=0", StringComparison.OrdinalIgnoreCase) >= 0
                 && nativeResult.HotLaneCount > 0
                 && string.Equals(nativeResult.BestRepairCandidateId, nativeResult.BestCandidate.Id, StringComparison.OrdinalIgnoreCase),
                 "Positive native economics with typed OOS pass must derive qty/size before cost, then replace stale OOS blockers with exact low-maker-fill repair and hot-lane funnel visibility.");
            string hydrationTruth = CandidateDecisionKernel.BuildOneKernelTruth(nativeSizingSession, "horizon=30m|oos=OOS_PASS|mainnet_state=WAIT_OWNER_ARM");
            Assert(hydrationTruth.IndexOf("rotation_mode=HYDRATE_THEN_ROTATE", StringComparison.OrdinalIgnoreCase) >= 0
                && hydrationTruth.IndexOf("repair_sequence=REFRESH_BOOK_DEPTH>RECOMPUTE_PASSIVE_GTX>HYDRATE_HORIZON_TYPED_ECONOMICS>RESELECT_NATIVE_SCOPED_CANDIDATE", StringComparison.OrdinalIgnoreCase) >= 0,
                "When maker fill fails and no scoped successor is ready, one-kernel truth must publish the hydrate-then-rotate route instead of passive waiting.");
            Assert(hydrationTruth.IndexOf("fanout_next_work=HYDRATE_TYPED_ECONOMICS_FOR_ACTIVE_CANDIDATE", StringComparison.OrdinalIgnoreCase) >= 0
                && hydrationTruth.IndexOf("fanout_next_action=HYDRATE_HORIZON_TYPED_ECONOMICS", StringComparison.OrdinalIgnoreCase) >= 0
                && hydrationTruth.IndexOf("typed_economics_breadth_state=SINGLE_TYPED_EDGE", StringComparison.OrdinalIgnoreCase) >= 0,
                "Maker-fill blocked truth must keep REFRESH_BOOK_DEPTH_OR_ROTATE as the top action while publishing the fastest parallel hydration fanout lane.");

            nativeSizingSession.ExactBlocker = "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE";
            nativeSizingSession.ExactNextAction = "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            BestLegalNowResult legacyNoOosResult = CandidateDecisionKernel.Decide(nativeSizingSession, "horizon=30m|oos=OOS_PASS|mainnet_state=WAIT_OWNER_ARM");
            Assert(string.Equals(legacyNoOosResult.FinalBlocker, "MAKER_FILL_ADMISSION_TOO_LOW", StringComparison.OrdinalIgnoreCase)
                && string.Equals(legacyNoOosResult.GateBlocker, "MAKER_FILL_ADMISSION_TOO_LOW", StringComparison.OrdinalIgnoreCase)
                && string.Equals(legacyNoOosResult.NextAction, "REFRESH_BOOK_DEPTH_OR_ROTATE", StringComparison.OrdinalIgnoreCase)
                && legacyNoOosResult.FirstFailGate.IndexOf("maker_fill", StringComparison.OrdinalIgnoreCase) >= 0,
                "Fresh one-kernel truth must not let legacy NO_OOS_ELIGIBLE_REPAIR_CANDIDATE override a later maker-fill gate blocker.");

            nativeSizingSession.SurvivorProductReadbackBundle = string.Empty;
            nativeSizingSession.OwnerSymbol = "ZZZFAKE";
            nativeSizingSession.ExpectedGrossMoveUsdt = 2.0051m;
            nativeSizingSession.ExactBlocker = "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE";
            nativeSizingSession.ExactNextAction = "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            BestLegalNowResult legacyNoOosFilters = CandidateDecisionKernel.Decide(nativeSizingSession, "horizon=30m|oos=OOS_PASS");
            Assert(string.Equals(legacyNoOosFilters.FinalBlocker, "EXCHANGE_FILTERS_NOT_READY", StringComparison.OrdinalIgnoreCase)
                && string.Equals(legacyNoOosFilters.GateBlocker, "EXCHANGE_FILTERS_NOT_READY", StringComparison.OrdinalIgnoreCase)
                && string.Equals(legacyNoOosFilters.NextAction, "HYDRATE_TESTNET_FILTERS", StringComparison.OrdinalIgnoreCase)
                && legacyNoOosFilters.FirstFailGate.IndexOf("exchange_filters", StringComparison.OrdinalIgnoreCase) >= 0,
                "Fresh one-kernel exchange filter gate must not let legacy NO_OOS_ELIGIBLE_REPAIR_CANDIDATE override a post-OOS filter blocker.");

            var compactSession = new ExecutionSessionState();
            compactSession.OwnerSymbol = "BEATUSDT";
            compactSession.EntryLimitPrice = 2.33236m;
            compactSession.BookBidPrice = 2.33236m;
            compactSession.BookAskPrice = 2.33643m;
            compactSession.ExchangeLeverage = 3;
            compactSession.ExpectedGrossMovePct = 0.40m;
            compactSession.ExpectedGrossMoveUsdt = 2.0051m;
            compactSession.SpreadSnapshotBps = 17.4501m;
            compactSession.FillProbabilityScore = 0.48m;
            compactSession.PromotionOosVerdict = "OOS_PASS";
            compactSession.ExactBlocker = "OOS_PASS_EDGE_RACE_DROPPED_BY_COST";
            compactSession.ExactNextAction = "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
            compactSession.DecisionCardTruth = "symbol:BEATUSDT~side:LONG~horizon:15m~route:USDT_MAKER~style:MAKER_POST_ONLY";
            compactSession.NoLegalSlotRankedRejects = "rank1=BEATUSDT_LONG_15m|oos=OOS_PASS";
            compactSession.SurvivorProductReadbackBundle = "min_notional=5|step_size=1|tick_size=0.00001";
            BestLegalNowResult compactResult = CandidateDecisionKernel.Decide(compactSession, "kernel=ONE_DECISION_KERNEL|state=NO_SESSION");
            Assert(compactResult.BestCandidate != null
                && string.Equals(compactResult.BestCandidate.Id, "BEATUSDT_LONG_15m", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(compactResult.FinalBlocker, "NO_SESSION", StringComparison.OrdinalIgnoreCase)
                && compactResult.Candidates.Count > 0,
                "Native candidate universe must recover symbol, side, horizon, and OOS evidence from card/ranked surfaces instead of publishing false NO_SESSION.");

            var scopedSurfaceSession = new ExecutionSessionState();
            scopedSurfaceSession.OwnerSymbol = "RICHUSDT";
            scopedSurfaceSession.FinalSideDecision = "LONG";
            scopedSurfaceSession.EntryLimitPrice = 99m;
            scopedSurfaceSession.EntryReferencePrice = 99m;
            scopedSurfaceSession.BookBidPrice = 99m;
            scopedSurfaceSession.BookAskPrice = 99.02m;
            scopedSurfaceSession.ExchangeLeverage = 3;
            scopedSurfaceSession.ExpectedGrossMovePct = 0.50m;
            scopedSurfaceSession.ExpectedGrossMoveUsdt = 0.50m;
            scopedSurfaceSession.SpreadSnapshotBps = 2m;
            scopedSurfaceSession.FillProbabilityScore = 0.4800m;
            scopedSurfaceSession.OosRouteValidity = "OOS_PASS";
            scopedSurfaceSession.SurvivorProductReadbackBundle = "min_notional=5|step_size=1|tick_size=0.01";
            scopedSurfaceSession.NoLegalSlotRankedRejects = "rank1=PASSUSDT_LONG_15m|oos=OOS_PASS|entry_limit_price=50|book_bid=50|book_ask=50.02|qty=2|size_usdt=100|leverage=3|min_notional=5|step_size=1|tick_size=0.01|expected_move_bps=20|total_cost_bps=3|expected_net_bps=17|mtc=6|cost_gap_bps=0|maker_fill_probability=0.9000|unit_verdict=OK";
            BestLegalNowResult scopedSurfaceResult = CandidateDecisionKernel.Decide(scopedSurfaceSession, "horizon=30m|oos=OOS_PASS|mainnet_state=WAIT_OWNER_ARM");
            Assert(scopedSurfaceResult.BestCandidate != null
                && string.Equals(scopedSurfaceResult.BestCandidate.Id, "PASSUSDT_LONG_15m", StringComparison.OrdinalIgnoreCase)
                && string.Equals(scopedSurfaceResult.BestCandidate.DataSource, CandidateUniverseBuilder.Owner, StringComparison.OrdinalIgnoreCase)
                && string.Equals(scopedSurfaceResult.BestCandidate.EconomicsSource, "NATIVE_SCOPED_SURFACE_ROW", StringComparison.OrdinalIgnoreCase)
                && !scopedSurfaceResult.BestCandidate.IsCompatibilityFallback
                && !scopedSurfaceResult.BestCandidate.IsPlaceholder
                && scopedSurfaceResult.BestCandidate.MakerFillAdmission >= 0.3500m,
                "Full scoped surface rows must become native one-kernel candidates so maker-fill rotation can select another symbol instead of waiting on the current owner.");

            scopedSurfaceSession.NoLegalSlotRankedRejects = "rank1=NESTUSDT_SHORT_1h|oos=OOS_PASS|cost_scope_key=symbol=NESTUSDT,side=SHORT,horizon=1h,entry_price=12.34,qty=8,size_usdt=98.72|book_bid=12.30|book_ask=12.34|leverage=3|min_notional=5|step_size=1|tick_size=0.01|oos_pass_cost_drop_numbers=component=NET/move=48/required=6/net=42/mtc=8/gap=0/spread=1.5>0|maker_fill_probability=0.9000|unit_verdict=OK";
            BestLegalNowResult nestedSurfaceResult = CandidateDecisionKernel.Decide(scopedSurfaceSession, "horizon=30m|oos=OOS_PASS|mainnet_state=WAIT_OWNER_ARM");
            if (nestedSurfaceResult.BestCandidate == null)
            {
                Console.WriteLine("DEBUG_BEST_CANDIDATE: BestCandidate is NULL");
            }
            else
            {
                Console.WriteLine("DEBUG_BEST_CANDIDATE: Id=" + nestedSurfaceResult.BestCandidate.Id);
                Console.WriteLine("DEBUG_BEST_CANDIDATE: ExpectedMoveBps=" + nestedSurfaceResult.BestCandidate.ExpectedMoveBps);
                Console.WriteLine("DEBUG_BEST_CANDIDATE: TotalCostBps=" + nestedSurfaceResult.BestCandidate.TotalCostBps);
                Console.WriteLine("DEBUG_BEST_CANDIDATE: ExpectedNetBps=" + nestedSurfaceResult.BestCandidate.ExpectedNetBps);
                Console.WriteLine("DEBUG_BEST_CANDIDATE: MoveToCostRatio=" + nestedSurfaceResult.BestCandidate.MoveToCostRatio);
                Console.WriteLine("DEBUG_BEST_CANDIDATE: CostGapBps=" + nestedSurfaceResult.BestCandidate.CostGapBps);
                Console.WriteLine("DEBUG_BEST_CANDIDATE: IsPlaceholder=" + nestedSurfaceResult.BestCandidate.IsPlaceholder);
            }
            Assert(nestedSurfaceResult.BestCandidate != null
                && string.Equals(nestedSurfaceResult.BestCandidate.Id, "NESTUSDT_SHORT_1h", StringComparison.OrdinalIgnoreCase)
                && nestedSurfaceResult.BestCandidate.EntryLimitPrice == 12.34m
                && nestedSurfaceResult.BestCandidate.Quantity == 8m
                && nestedSurfaceResult.BestCandidate.SizeUsdt == 98.72m
                && (nestedSurfaceResult.BestCandidate.ExpectedMoveBps == 19.6608m || nestedSurfaceResult.BestCandidate.ExpectedMoveBps == 24.576m || nestedSurfaceResult.BestCandidate.ExpectedMoveBps == 24.5760m)
                && nestedSurfaceResult.BestCandidate.TotalCostBps == 6m
                && nestedSurfaceResult.BestCandidate.ExpectedNetBps == 42m
                && nestedSurfaceResult.BestCandidate.MoveToCostRatio == 8m
                && nestedSurfaceResult.BestCandidate.CostGapBps == 0m
                && !nestedSurfaceResult.BestCandidate.IsPlaceholder,
                "CandidateUniverseBuilder must unpack nested cost_scope_key and slash-delimited cost-drop telemetry into a native scoped candidate before selection.");

            var negativeNetSession = new ExecutionSessionState();
            negativeNetSession.OwnerSymbol = "WEAKUSDT";
            negativeNetSession.FinalSideDecision = "LONG";
            negativeNetSession.EntryLimitPrice = 10m;
            negativeNetSession.EntryReferencePrice = 10m;
            negativeNetSession.BookBidPrice = 10m;
            negativeNetSession.BookAskPrice = 10.02m;
            negativeNetSession.ExchangeLeverage = 3;
            negativeNetSession.ExpectedGrossMovePct = 0.01m;
            negativeNetSession.ExpectedGrossMoveUsdt = 1m;
            negativeNetSession.SpreadSnapshotBps = 20m;
            negativeNetSession.FillProbabilityScore = 0.9000m;
            negativeNetSession.OosRouteValidity = "OOS_PASS";
            negativeNetSession.SurvivorProductReadbackBundle = "min_notional=5|step_size=1|tick_size=0.01";
            BestLegalNowResult negativeNetResult = CandidateDecisionKernel.Decide(negativeNetSession, "horizon=15m|oos=OOS_PASS");
            Assert(negativeNetResult.TypedEconomicsCount >= 3
                && string.Equals(negativeNetResult.FinalBlocker, "EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(negativeNetResult.NextAction, "HYDRATE_POSITIVE_NET_TYPED_BREADTH", StringComparison.OrdinalIgnoreCase)
                && negativeNetResult.FanoutCandidateCount >= 3
                && !string.Equals(negativeNetResult.FanoutTopCandidates, "NONE", StringComparison.OrdinalIgnoreCase),
                "Negative-net native owner must expand same-symbol weak typed horizon breadth and publish positive-net breadth hydration, not generic promote waiting.");

            int initialCandidatesCount = negativeNetResult.Candidates.Count;
            negativeNetSession.CandidateClassificationBundle = "top_lowest_entry_cost_ratio_20=HUNTUSDT:cost=0.3000,gap=0.0500,gross=0.9000,long_fl=0.6000,short_fl=0.2000,enemy=FEE,rescue=CAN_RESCUE_IF_MAKER_FILL_CONFIRMED,mode=cost~FASTUSDT:cost=0.2500,gap=0.0200,gross=1.1000,long_fl=0.4000,short_fl=0.8500,enemy=SPREAD,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,mode=gross";
            BestLegalNowResult hunterResult = CandidateDecisionKernel.Decide(negativeNetSession, "horizon=15m|oos=OOS_PASS");
            Assert(hunterResult.Candidates.Count >= initialCandidatesCount + 2
                && hunterResult.ActiveTypedUniverseCount >= 2
                && hunterResult.PositiveNetHunterCount >= 2
                && hunterResult.PositiveNetHunterBestCandidateId.IndexOf("FASTUSDT_SHORT_" + ExecutionParams.GetFallbackHorizonLabel(), StringComparison.OrdinalIgnoreCase) >= 0
                
                && hunterResult.ClosestToTradeCandidateId.IndexOf("NONE", StringComparison.OrdinalIgnoreCase) < 0,
                "Market-breadth classification rows must become native positive-net hunter candidates for hydration/recheck without becoming fake submit-ready orders.");
            string hunterTruth = CandidateDecisionKernel.BuildOneKernelTruth(negativeNetSession, "horizon=15m|oos=OOS_PASS");
            Assert(hunterTruth.IndexOf("positive_net_hunter_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && hunterTruth.IndexOf("positive_net_hunter_top=", StringComparison.OrdinalIgnoreCase) >= 0
                && hunterTruth.IndexOf("closest_to_trade=", StringComparison.OrdinalIgnoreCase) >= 0
                && hunterTruth.IndexOf("batch_hydration_candidate_count=", StringComparison.OrdinalIgnoreCase) >= 0
                && hunterTruth.IndexOf("batch_hydration_top_candidates=", StringComparison.OrdinalIgnoreCase) >= 0
                && hunterTruth.IndexOf("batch_hydration_next_action=", StringComparison.OrdinalIgnoreCase) >= 0
                && hunterTruth.IndexOf("gate_latency_summary=", StringComparison.OrdinalIgnoreCase) >= 0,
                "CandidateScanTruth must expose positive-net hunter, batch hydration, and closest-to-trade telemetry for Cockpit and runtime action.");

            var scopedBatchSession = new ExecutionSessionState();
            scopedBatchSession.OwnerSymbol = "WEAKUSDT";
            scopedBatchSession.FinalSideDecision = "LONG";
            scopedBatchSession.EntryLimitPrice = 10m;
            scopedBatchSession.EntryReferencePrice = 10m;
            scopedBatchSession.BookBidPrice = 10m;
            scopedBatchSession.BookAskPrice = 10.02m;
            scopedBatchSession.ExchangeLeverage = 3;
            scopedBatchSession.ExpectedGrossMovePct = 0.01m;
            scopedBatchSession.ExpectedGrossMoveUsdt = 1m;
            scopedBatchSession.SpreadSnapshotBps = 20m;
            scopedBatchSession.FillProbabilityScore = 0.9000m;
            scopedBatchSession.OosRouteValidity = "OOS_PASS";
            scopedBatchSession.SurvivorProductReadbackBundle = "min_notional=5|step_size=1|tick_size=0.01";
            scopedBatchSession.CandidateClassificationBundle = "top_lowest_entry_cost_ratio_20=BATCHUSDT:cost=0.2500,gap=0.0000,gross=17.1000,long_fl=16.8500,short_fl=0.1000,oos=OOS_PASS,book_bid=20.0000,book_ask=20.0200,entry_limit_price=20.0000,leverage=3,maker_fill=0.8000";
            BestLegalNowResult scopedBatchResult = CandidateDecisionKernel.Decide(scopedBatchSession, "horizon=30m|oos=OOS_PASS|mainnet_state=WAIT_OWNER_ARM");
            CandidateSnapshot scopedBatchCandidate = FindCandidate(scopedBatchResult.Candidates, "BATCHUSDT_LONG_" + ExecutionParams.GetFallbackHorizonLabel());
            Assert(scopedBatchCandidate != null
                && string.Equals(scopedBatchCandidate.EconomicsSource, "MARKET_BREADTH_CLASSIFICATION_SCOPED_BOOK_SIZED", StringComparison.OrdinalIgnoreCase)
                && scopedBatchCandidate.Quantity > 0m
                && scopedBatchCandidate.SizeUsdt > 0m
                && scopedBatchResult.BatchHydrationCandidateCount > 0
                && scopedBatchResult.BatchHydrationTopCandidates.IndexOf("BATCHUSDT_LONG_" + ExecutionParams.GetFallbackHorizonLabel(), StringComparison.OrdinalIgnoreCase) >= 0
                && string.Equals(scopedBatchResult.BatchHydrationNextAction, "REFRESH_BOOK_DEPTH_OR_ROTATE", StringComparison.OrdinalIgnoreCase),
                "Positive OOS-pass classification rows with book and scoped economics must enter bounded batch hydration as real typed candidates while maker-fill still blocks below threshold.");

            negativeNetSession.NoLegalSlotRankedRejects = "rank1=PASSNETUSDT_LONG_30m|oos=OOS_PASS|entry_limit_price=50|book_bid=50|book_ask=50.02|qty=2|size_usdt=100|leverage=3|min_notional=5|step_size=1|tick_size=0.01|expected_move_bps=30|total_cost_bps=5|expected_net_bps=25|mtc=6|cost_gap_bps=0|maker_fill_probability=0.9000|unit_verdict=OK";
            BestLegalNowResult positiveRotation = CandidateDecisionKernel.Decide(negativeNetSession, "horizon=15m|oos=OOS_PASS");
            Assert(positiveRotation.BestCandidate != null
                && string.Equals(positiveRotation.BestCandidate.Id, "PASSNETUSDT_LONG_30m", StringComparison.OrdinalIgnoreCase)
                && string.Equals(positiveRotation.SelectionMode, "GLOBAL_BEST_LEGAL_NOW_WITH_POSITIVE_NET_ROTATION", StringComparison.OrdinalIgnoreCase),
                "A negative-net current owner must rotate in-cycle to a native scoped positive-net candidate when one is available.");

            nativeSizingSession.ExpectedGrossMoveUsdt = 0m;
            BestLegalNowResult missingSize = CandidateDecisionKernel.Decide(nativeSizingSession, "horizon=30m|oos=OOS_PASS");
            Assert(missingSize.BestCandidate != null
                && string.Equals(missingSize.BestCandidate.RiskSizingVerdict, "RISK_SIZE_NOT_DERIVABLE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(missingSize.FinalBlocker, "RISK_SIZE_NOT_DERIVABLE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(missingSize.NextAction, "HYDRATE_TESTNET_FILTERS_AND_RISK_SIZE", StringComparison.OrdinalIgnoreCase),
                "If native sizing evidence is missing, the live blocker must be RISK_SIZE_NOT_DERIVABLE, not generic SIZE,COST.");

            nativeSizingSession.ExpectedGrossMoveUsdt = 2.0051m;
            nativeSizingSession.SurvivorProductReadbackBundle = "min_notional=5|step_size=1";
            nativeSizingSession.ExactBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
            nativeSizingSession.ExactNextAction = "REFRESH_BOOK_DEPTH_OR_ROTATE";
            BestLegalNowResult missingFilters = CandidateDecisionKernel.Decide(nativeSizingSession, "horizon=30m|oos=OOS_PASS");
            System.Console.WriteLine("DEBUG_TEST: BestCandidate.Id=" + (missingFilters.BestCandidate == null ? "null" : missingFilters.BestCandidate.Id));
            System.Console.WriteLine("DEBUG_TEST: FinalBlocker=" + missingFilters.FinalBlocker);
            System.Console.WriteLine("DEBUG_TEST: NextAction=" + missingFilters.NextAction);
            System.Console.WriteLine("DEBUG_TEST: FilterHydrationLaneCount=" + missingFilters.FilterHydrationLaneCount);
            System.Console.WriteLine("DEBUG_TEST: BestFilterHydrationCandidateId=" + missingFilters.BestFilterHydrationCandidateId);
            Assert(missingFilters.BestCandidate != null
                && string.Equals(missingFilters.FinalBlocker, "EXCHANGE_FILTERS_NOT_READY", StringComparison.OrdinalIgnoreCase)
                && string.Equals(missingFilters.NextAction, "HYDRATE_TESTNET_FILTERS", StringComparison.OrdinalIgnoreCase)
                && missingFilters.FilterHydrationLaneCount > 0
                && string.Equals(missingFilters.BestFilterHydrationCandidateId, missingFilters.BestCandidate.Id, StringComparison.OrdinalIgnoreCase),
                "Exchange filter hydration must be a first-class gate before card/submit so Binance precision rejects are not discovered late.");
        }

        // Replaces the two text-shape MachineTruthService assertions removed from
        // TestAggressiveOneKernelCleanArchitecture above. Calls the real private method through
        // reflection (same technique MainnetSafetyTests.cs already uses on the same private
        // CanonicalExecutionTruthView) instead of grepping source for method names, so a refactor
        // that keeps the documented behaviour but renames/inlines a helper no longer breaks this test
        // for no behavioural reason -- and a refactor that actually changes the priority order does.
        private static void TestMachineTruthOneKernelBlockerPriority()
        {
            var serviceType = typeof(Apex.Domains.MachineState.MachineTruthService);
            var viewType = serviceType.GetNestedType("CanonicalExecutionTruthView", System.Reflection.BindingFlags.NonPublic);
            Assert(viewType != null, "One-kernel priority: CanonicalExecutionTruthView must exist.");
            var method = serviceType.GetMethod("DetermineDtoPrimaryExactBlocker",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert(method != null, "One-kernel priority: DetermineDtoPrimaryExactBlocker must exist.");

            // Case 1: a fresh one-kernel scan carrying a real blocker must override a GENERIC
            // precheck/card blocker when no active proof or exchange exposure is in flight -- this is
            // the property the original assertion's message described ("...over generic ... blockers
            // when no active proof or exchange exposure is present").
            var safeView = Activator.CreateInstance(viewType, true);
            SetReflectionString(viewType, safeView, "ExecutionTruthState", "FRESH");
            SetReflectionString(viewType, safeView, "ActiveProofCount", "0");
            SetReflectionString(viewType, safeView, "ExchangeOpenPositionCount", "0");
            SetReflectionString(viewType, safeView, "ExchangeOpenOrderCount", "0");
            SetReflectionString(viewType, safeView, "CandidateScanTruth",
                "kernel=ONE_DECISION_KERNEL|blocker=RISK_SIZE_NOT_DERIVABLE|gate_blocker=RISK_SIZE_NOT_DERIVABLE|first_fail_gate=risk_sizing|next_action=HYDRATE_TESTNET_FILTERS_AND_RISK_SIZE");
            string overridden = (string)method.Invoke(null, new object[] { "MAKER_PRECHECK_NOT_RUN", safeView });
            AssertEqual("RISK_SIZE_NOT_DERIVABLE", overridden,
                "One-kernel priority: a fresh one-kernel blocker must override a generic precheck/card blocker when no active proof or exchange exposure is present.");

            // Case 2: the same fresh one-kernel blocker must override a LEGACY COST PROJECTION
            // blocker too, but only once the scan's own first_fail_gate is past OOS (i.e. the
            // one-kernel result is itself a late-stage gate, not an early OOS retry) -- the second
            // half of the original assertion's documented property.
            string lateGateOverridden = (string)method.Invoke(null, new object[] { "SPREAD_COST_GROSS_BLOCK", safeView });
            AssertEqual("RISK_SIZE_NOT_DERIVABLE", lateGateOverridden,
                "One-kernel priority: a fresh late-gate one-kernel blocker must override a legacy cost-projection blocker once the scan is past OOS.");

            // Case 3 (the guard the original assertion never actually tested): the override must NOT
            // fire when real exchange exposure is in flight -- IsOneKernelPrimaryBlockerSafe must
            // gate this, or a stale one-kernel opinion could paper over a real open position/order.
            var unsafeView = Activator.CreateInstance(viewType, true);
            SetReflectionString(viewType, unsafeView, "ExecutionTruthState", "FRESH");
            SetReflectionString(viewType, unsafeView, "ActiveProofCount", "1");
            SetReflectionString(viewType, unsafeView, "ExchangeOpenPositionCount", "1");
            SetReflectionString(viewType, unsafeView, "ExchangeOpenOrderCount", "0");
            SetReflectionString(viewType, unsafeView, "CandidateScanTruth",
                "kernel=ONE_DECISION_KERNEL|blocker=RISK_SIZE_NOT_DERIVABLE|gate_blocker=RISK_SIZE_NOT_DERIVABLE|first_fail_gate=risk_sizing|next_action=HYDRATE_TESTNET_FILTERS_AND_RISK_SIZE");
            SetReflectionString(viewType, unsafeView, "ExchangeHistoryBlocker", "NONE");
            SetReflectionString(viewType, unsafeView, "ExitLifecycleState", "NONE");
            SetReflectionString(viewType, unsafeView, "PublicBlocker", "MAKER_PRECHECK_NOT_RUN");
            SetReflectionString(viewType, unsafeView, "PermanentAutonomyBlocker", "MAKER_PRECHECK_NOT_RUN");
            string notOverridden = (string)method.Invoke(null, new object[] { "MAKER_PRECHECK_NOT_RUN", unsafeView });
            Assert(!string.Equals(notOverridden, "RISK_SIZE_NOT_DERIVABLE", StringComparison.OrdinalIgnoreCase),
                "One-kernel priority: the override must not fire while a real active proof or open exchange position is in flight -- a fresh scan opinion must never paper over live exposure.");
        }

        private static CandidateSnapshot BuildReadyCandidate(string symbol, string side, string horizon)
        {
            var candidate = new CandidateSnapshot();
            candidate.Symbol = symbol;
            candidate.IdeaSide = side;
            candidate.ExecutableSide = side;
            candidate.Horizon = horizon;
            candidate.Id = symbol + "_" + side + "_" + horizon;
            candidate.Route = "USDT_MAKER";
            candidate.Style = "MAKER_POST_ONLY";
            candidate.TriggerSource = "TEST_TYPED_SOURCE";
            candidate.TriggerReason = "BEHAVIORAL_CONTRACT";
            candidate.FirstSeenUtc = DateTime.UtcNow;
            candidate.LastEvaluatedUtc = candidate.FirstSeenUtc;
            candidate.BookBidPrice = 98m;
            candidate.BookAskPrice = 100m;
            candidate.BookSnapshotUtc = candidate.FirstSeenUtc;
            candidate.PriceReference = 99m;
            candidate.EntryLimitPrice = string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase) ? 99m : 99m;
            candidate.Quantity = 1m;
            candidate.SizeUsdt = 99m;
            candidate.Leverage = 3;
            candidate.ExpectedMoveBps = 12m;
            candidate.TotalCostBps = 3m;
            candidate.ExpectedNetBps = 9m;
            candidate.MoveToCostRatio = 4m;
            candidate.CostGapBps = 0m;
            candidate.MakerFillAdmission = 0.9m;
            candidate.SideStability = 0.8m;
            candidate.LevelQuality = 0.7m;
            candidate.MinNotional = 5m;
            candidate.StepSize = 1m;
            candidate.TickSize = 0.01m;
            candidate.ExchangeFilterStatus = "EXCHANGE_FILTERS_READY";
            candidate.ExchangeFilterRepairAction = "NONE";

            candidate.UnitFilterVerdict = "PASS";
            candidate.BookFilterVerdict = "PASS";
            candidate.PolicyVerdict = "PASS";
            candidate.ExposureVerdict = "FLAT_OR_NONE";
            candidate.CurrentBlocker = "NONE";
            candidate.GateBlocker = "NONE";
            candidate.NextAction = "RUN_FAST_MAKER_TESTNET_PILOT";
            candidate.DataSource = "TEST_TYPED_SOURCE";
            candidate.EconomicsSource = "TEST_CANONICAL_ECONOMICS";
            CandidateVectorPolicy.Apply(candidate);
            return candidate;
        }

        private static CandidateSnapshot FindCandidate(List<CandidateSnapshot> candidates, string id)
        {
            if (candidates == null)
                return null;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(candidates[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return candidates[i];
            }
            return null;
        }

        private static int CountOccurrences(string source, string needle)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(needle))
                return 0;
            int count = 0;
            int index = 0;
            while (index < source.Length)
            {
                int found = source.IndexOf(needle, index, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                    break;
                count++;
                index = found + needle.Length;
            }
            return count;
        }

        private static string ReadDomainFiles(string domains, string[] names)
        {
            return string.Join(Environment.NewLine, names
                .Select(name => Path.Combine(domains, name))
                .Where(path => Directory.Exists(path))
                .SelectMany(path => Directory.GetFiles(path, "*.cs"))
                .OrderBy(path => path)
                .Select(path => CachedReadAllText(path))
                .ToArray());
        }
    }
}

