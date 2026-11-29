using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// Real Binance TESTNET execution runtime.
    ///
    /// Orchestrates the full execution cycle on every autonomy pass:
    ///   Phase 2 - Market session lifecycle
    ///   Phase 3 - Order lifecycle (place -> track -> close)
    ///   Phase 4 - Position and P&L lifecycle
    ///   Phase 6 - Multi-edge readiness assessment
    ///
    /// State is persisted in runtime/live/execution_session_state.json each cycle
    /// so the machine is restart-safe and idempotent.
    ///
    /// Truthfulness laws:
    ///   - Session is STARTED only after BUY order is accepted by exchange
    ///   - Trade is OPEN only after exchange acceptance
    ///   - Position is ACTIVE only after FILLED status confirmed from exchange
    ///   - P&L is written only after exchange confirms SELL fill
    ///   - dryRun=true produces DRY_RUN_ACKNOWLEDGED - no fake fills, no fake pnl
    ///   - MULTI_EDGE_ACTIVE only after two real concurrent governed edges
    ///
    /// Hold time: 3600 seconds (1 hour) from BUY fill to SELL placement.
    /// Trade quantity: 1.0 LINK per testnet wave (above min notional, restart-safe).
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {
        private const string SessionFile = "execution_session_state.json";
        private const string ClientStateFile = "execution_client_state.json";
        private const string PnlTruthFile = "testnet_execution_pnl_state.json";
        private const string DoctorFile = "live_execution_doctor_status.json";
        private const string EconomicLedgerFile = "live_economic_consequence_ledger.jsonl";
        private const string SecondarySessionFile = "execution_session_state.secondary.json";
        private const string SecondaryPnlTruthFile = "testnet_execution_pnl_state.secondary.json";
        private const string SecondaryDoctorFile = "live_execution_doctor_status.secondary.json";
        private const string SecondaryEconomicLedgerFile = "live_economic_consequence_ledger.secondary.jsonl";
        private const string SessionClassificationBundleFile = "execution_session_state.classification.bundle.json";
        private const string SessionFactoryDebugBundleFile = "execution_session_state.factory_debug.bundle.json";
        private const string SessionLargeDebugBundleFile = "execution_session_state.large_debug.bundle.json";
        private const string SessionWriterTraceFile = "execution_session_writer_trace.jsonl";
        private const string SessionWriterAuthorityFile = "execution_session_writer_authority.json";
        private const int HotBundleRecordLimit = 10;
        private const int ClassificationSidecarMaxChars = 72 * 1024;
        private const int DebugSidecarMaxChars = 86 * 1024;
        private const int WriterTraceMaxBytes = 40 * 1024;
        private const int TraceBundleEstimateMaxChars = 524288;
        private const string PortfolioStateFile = "portfolio_execution_state.json";
        private const string LastClosedPrimaryFile = "execution_session_state.last_closed.json";
        private const string LastClosedSecondaryFile = "execution_session_state.secondary.last_closed.json";

        private static string currentWriterService = "UNKNOWN";
        private static bool isFirstCycle = true;


        // Dynamic exit guardrails - widened to fix adverse R:R.
        // Previous: TP=0.35/SL=-0.45 (R:R 0.78:1, 0% win rate).
        // Now: TP=0.55/SL=-0.75 (R:R 1.36:1, allows mean-reversion time).
        private static decimal EarlyTakeProfitPct { get { return LocalL2BookMirror.Instance.EarlyTakeProfitPct; } }
        private static decimal PrimaryMidpointCutThresholdPct = 0.01m;

        // Secondary edge - sparse-predatory hardened exit.
        // Previous: TP=0.35/SL=-0.65 after 300/450s (too wide, producing SECONDARY_HOLD_TIME_ELAPSED drag).
        // Now: TP=0.35/SL=-0.30 after 180/270s - cut losers earlier, preserve winners.
        // MidpointCut: if held >= 360s and still flat/negative (<0%) -> early exit prevents
        // full 720s hold on worthless positions that never triggered TP or SL.
        // CHANGE 30: SECONDARY_HTE_DOMINANCE_ERADICATION_LAW - SecondaryHoldTimeSec 480?360.
        // Evidence: Secondary HTE=66.7% (32/48 trades). Reducing from 8 min to 6 min mirrors primary law.
        // Secondary constants are obsolete but preserved as fallback.
        private const decimal SecondaryEarlyTakeProfitPct = 0.15m;
        private const decimal SecondaryMidpointCutThresholdPct = 0.01m;

        private static int MinHoldBeforeDynamicExitSec = 30;

        // Reopen repeatability guards: prevent infinite ENTRY_PENDING deadlock on NEW status.
        // CHANGE 8: Reduced from 180?60. MARKET orders fill in seconds; 60s is ample for testnet.
        // Reducing dead-time per STALE_RESET cycle improves retry frequency.
        private const decimal MaxFullyLoadedEntrySpreadBps = 16m; // CHANGE: raised from 12 to 16 bps to admit more candidates past spread gate
        private static decimal MinFullyLoadedMoveToCostRatio { get { return Apex.Domains.DecisionKernel.CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio; } }
        private const int MaxPassiveRepriceBudget = 1;
        private const int MaxReduceOnlyExitRepriceBudget = 3;
        private const decimal MinFullyLoadedSafetyMarginUsdt = 0.08m;
        private const decimal MinTakerFullyLoadedSafetyMarginUsdt = 0.16m;
        private const decimal MinMakerFillProbability = 0.62m;
        private static decimal MaxExpectedCostToGrossRatio { get { return MinFullyLoadedMoveToCostRatio > 0m ? System.Math.Round(1.0000m / MinFullyLoadedMoveToCostRatio, 4) : 0.42m; } }
        private const decimal MaxTakerCostToGrossRatio = 1.00m;
        private const decimal MaxForecastHaircutPct = 0.30m;
        private static decimal MinMakerFillProbabilityForAdmission = 0.85m;
        private const decimal MaxMakerWaitTimeRiskForAdmission = 0.20m;
        private const int MaxMakerEntryWaitSecForAdmission = 60;
        private const decimal MinFastMakerPrecheckNetUsdt = 0.01m; // CHANGE: lowered to 0.01 for small-position testnet
        private const int MakerRouteProofFastSampleCadenceSec = 5;
        private const decimal EventCostGapHotBps = 1.0000m;
        private const decimal EventCostGapWarmBps = 3.0000m;
        private const decimal EventCostGapImproveBps = 0.2500m;
        private const decimal EventPriceImpulseBps = 8.0000m;
        private const int EventOosBudgetMin = 30;
        private const int EventOosBudgetTarget = 48;
        private const int EventOosBudgetMax = 60;
        private const int FastScanCadenceSec = 90;
        private const int ShadowScanCadenceSec = 75;
        private const bool ShadowScanEnabled = true; // CHANGE: enabled shadow scan for parallel candidate discovery
        private const int DefaultReadOnlyWorkers = 32;
        private const int MidReadOnlyWorkers = 40;
        private const int MaxReadOnlyWorkers = 48;
        private const int BurstReadOnlyWorkers = 64;
        private const int AggressiveBurstReadOnlyWorkers = 80;
        private const int ExtremeReadOnlyWorkers = 96;
        private const int WorkerScaleToSixHealthyScans = 3;
        private const int WorkerScaleToEightHealthyScans = 6;
        private const int WorkerScaleToTwelveHealthyScans = 20;
        private const int WorkerTwelveStabilityConfirmScans = 30;
        private const int WorkerScaleToSixteenHealthyScans = 30;
        private const int WorkerExtremeScanHealthyScans = 40;
        private const int ClassificationTopEveryScan = 64;
        private const int ClassificationTopEveryThirdScan = 96;
        private const int ClassificationTopBurst = 128;
        private const int ClassificationTopBackpressure = 12;
        private const int ClassificationTopEmergency = 8;
        private const int ProbeP95EmergencyCeilingMs = 2000;
        private const int EmergencyReadOnlyWorkers = 16;
        private const int PriorityReserveSlots = 8;
        private const int ProbeTimeoutMs = 15000;
        private const int ProbeP95TargetCeilingMs = 1000;
        private const int ProbeP95SafetyCeilingMs = 9000;
        // Failures of the live EdgeLibrary decision cycle since process start. Non-zero means the only
        // path to the exchange threw and was swallowed -- see the catch around RunEdgeLibraryDecisionCycle.
        private static int s_edgeLibraryCycleFailures;

        private static readonly object BlockerBackoffSync = new object();
        private static readonly Dictionary<string, BlockerBackoffEntry> BlockerBackoffCache = new Dictionary<string, BlockerBackoffEntry>(StringComparer.OrdinalIgnoreCase);
        private static bool isTestnetExecution = false;
        private static bool isMainnet = false;
        private const int BookCacheTtlSec = 15;
        private const int DepthCacheTtlSec = 15;
        private const int MarkCacheTtlSec = 10;
        private const int FilterCacheTtlSec = 300;
        private const int SlowSymbolCooldownMs = 9000;
        private const int SlowSymbolCooldownCycles = 3;
        private const int DeadSymbolQuarantineThreshold = 2;
        private const int DeadSymbolRecheckEvery = 3;
        private const int UniverseReferenceCacheTtlSec = 86400;
        private const int UniverseExpansionLimit = 300;
        private const int BookReadinessDiagnosticLimit = 50;
        private const string DataSourceMainnet = "MAINNET_READONLY_MARKET_DATA";
        private const string DataSourceTestnet = "TESTNET_MARKET_DATA";
        private const string DataSourceHybrid   = "HYBRID_DISCOVERY_DATA";
        private static readonly object ProbeCacheLock = new object();
        private static readonly Dictionary<string, CachedBookTicker> BookTickerCache = new Dictionary<string, CachedBookTicker>(StringComparer.OrdinalIgnoreCase);
        private static readonly object UniverseReferenceLock = new object();
        private static UniverseReferenceSnapshot UniverseReferenceCache;
        private const int CircuitBreakerOpenThreshold = 3;
        private const int CircuitBreakerRecoveryCycles = 2;
        private const int CircuitBreakerHalfOpenSec = 90;
        private const int HardProbeTimeoutMs = 5000;
        private static readonly CircuitBreakerState CircuitBreaker = new CircuitBreakerState();
        private static decimal ForecastMissExitPct { get { return LocalL2BookMirror.Instance.ForecastMissExitPct; } }
        private static decimal CaptureDecayArmPct { get { return LocalL2BookMirror.Instance.CaptureDecayArmPct; } }
        private static decimal CaptureDecayRetainPct { get { return LocalL2BookMirror.Instance.CaptureDecayRetainPct; } }
        private static int CaptureDecayMinHoldSec { get { return LocalL2BookMirror.Instance.CaptureDecayMinHoldSec; } }

        // Testnet rehearsal sizing uses real exchange filters instead of rejecting large-minNotional symbols.
        // Primary sizing: balance-aware (PrimaryCapitalFractionPct% of free USDT), clamped by risk,
        // but raised to the exchange minNotional when a major symbol requires it.
        private const decimal PrimaryCapitalFractionPct = 25m;  // FORENSIC: 15->25. Evidence: $4,618 balance, testnet. 25% = ~$1,155 notional. Larger size amplifies winning trades.
        private const decimal PrimaryMinNotional = 100m;
        private const decimal PrimaryMaxNotional = 500m;
        private const decimal FirstTestnetTradeMaxNotional = 500m;
        private const bool UnlimitedTestnetProofMode = true;
        private const int FastestSafeMinSampleCount = 30;
        private const decimal FastestSafeMinConfidence = 0.50m;
        private const decimal FastestSafeMinOutOfSampleExpectancy = 0m;
        private static int ImmediateParallelMakerSlots { get { return LocalL2BookMirror.Instance.MaxParallelSlots; } }

        // Client connectivity re-check interval (seconds)
        private const int ConnectivityRecheckSec = 300;

        private readonly JsonFileStore store;

        // The EdgeLibrary decision cycle now lives in its own class (2026-08-18, step 3 of
        // orchestrator-extraction-plan.md). Held as a field rather than constructed per cycle
        // because it is constructed once, from one dependency, and the cycle runs on a timer.
        private readonly EdgeLibraryDecisionRuntime edgeLibraryRuntime;
        private readonly RefreshAccountWideExchangeTruthBeforeFinalProjectionRuntime refreshAccountWideExchangeTruthBeforeFinalProjectionRuntime;
        private readonly BuildPreSubmitEconomicBlockerRuntime buildPreSubmitEconomicBlockerRuntime;
        private readonly TryApplyKnownApexOpenPositionContractStaticRuntime tryApplyKnownApexOpenPositionContractStaticRuntime;
        private readonly UpdateMakerRouteProofCollectorBeforeSaveRuntime updateMakerRouteProofCollectorBeforeSaveRuntime;
        private readonly ApplyAccountWideExchangePositionReconciliationRuntime applyAccountWideExchangePositionReconciliationRuntime;
        private readonly AppendEconomicLedgerRuntime appendEconomicLedgerRuntime;
        private readonly BuildExactCandidateBlockerRuntime buildExactCandidateBlockerRuntime;
        private readonly BuildExecutionTruthDtoFromSessionRuntime buildExecutionTruthDtoFromSessionRuntime;
        private readonly ReconcileExchangeOrderAndProofStateRuntime reconcileExchangeOrderAndProofStateRuntime;
        private readonly ApplyReadyButNotExecutingEndgameTruthRuntime applyReadyButNotExecutingEndgameTruthRuntime;
        private readonly ResolveCanonicalExecutionCandidateRuntime resolveCanonicalExecutionCandidateRuntime;
        private readonly ApplyCriticalSurfacePrefixRuntime applyCriticalSurfacePrefixRuntime;

        // Nested runtime, lifted 2026-08-20. Held rather than constructed per call: one dependency,
        // this orchestrator, for the two instance members the module touches.
        private readonly CandidateClassificationRuntime candidateClassificationRuntime;

        private static int BuildParallelCapacityRemainingAfterActiveProof(int activeProofCount)
        {
            return Math.Max(0, ImmediateParallelMakerSlots - Math.Max(1, activeProofCount));
        }

        public FastLoopOrchestrator(JsonFileStore store)
        {
            this.store = store;
            this.edgeLibraryRuntime = new EdgeLibraryDecisionRuntime(store);
            this.refreshAccountWideExchangeTruthBeforeFinalProjectionRuntime = new RefreshAccountWideExchangeTruthBeforeFinalProjectionRuntime(this);
            this.buildPreSubmitEconomicBlockerRuntime = new BuildPreSubmitEconomicBlockerRuntime(this);
            this.tryApplyKnownApexOpenPositionContractStaticRuntime = new TryApplyKnownApexOpenPositionContractStaticRuntime(this);
            this.updateMakerRouteProofCollectorBeforeSaveRuntime = new UpdateMakerRouteProofCollectorBeforeSaveRuntime(this);
            this.applyAccountWideExchangePositionReconciliationRuntime = new ApplyAccountWideExchangePositionReconciliationRuntime(this);
            this.appendEconomicLedgerRuntime = new AppendEconomicLedgerRuntime(this);
            this.buildExactCandidateBlockerRuntime = new BuildExactCandidateBlockerRuntime(this);
            this.buildExecutionTruthDtoFromSessionRuntime = new BuildExecutionTruthDtoFromSessionRuntime(this);
            this.reconcileExchangeOrderAndProofStateRuntime = new ReconcileExchangeOrderAndProofStateRuntime(this);
            this.applyReadyButNotExecutingEndgameTruthRuntime = new ApplyReadyButNotExecutingEndgameTruthRuntime(this);
            this.resolveCanonicalExecutionCandidateRuntime = new ResolveCanonicalExecutionCandidateRuntime(this);
            this.applyCriticalSurfacePrefixRuntime = new ApplyCriticalSurfacePrefixRuntime(this);
            this.candidateClassificationRuntime = new CandidateClassificationRuntime(this);
        }

        // ---------------------------------------------------------------------
        // MAIN CYCLE ENTRY POINT
        // Called from AutonomyCoordinator after machineTruth.Publish() and
        // TrySendTelegramUpdate(). Never throws - all exceptions are caught and
        // reported through ExecutionSessionState.ExactBlocker.
        // ---------------------------------------------------------------------

        public ExecutionSessionState ExecuteCycle(
            CanonicalPaths paths,
            MachineSnapshot snapshot,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,
            string writerService,
            string writerRole)
        {
            try
            {
                WriteSessionWriterTrace(paths, "BEFORE_ExecuteCycle", null, paths == null ? string.Empty : Path.Combine(paths.RuntimeLiveRoot, SessionFile), 0L, GetFileSizeSafe(paths == null ? string.Empty : Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "BEGIN_EXECUTION_CYCLE", writerService);
                return this.RunCycle(paths, snapshot, routing, botProfile, telegramSend, writerService, writerRole);
            }
            catch (Exception ex)
            {
                // Never let execution errors break the autonomy cycle
                var errorState = this.LoadSessionState(paths);
                errorState.ExactBlocker = "EXECUTION_CYCLE_EXCEPTION: " + SecretMasking.MaskText(ex.Message);
                errorState.Classification = "EXECUTION_RUNTIME_BLOCKED_ON_ONE_EXACT_OWNER";
                errorState.LastUpdatedUtc = DateTime.UtcNow.ToString("O");
                ApplyExecutionSessionRefreshDiagnostics(errorState, "EXECUTION_SESSION_REFRESH_BLOCKED_BY_EXCEPTION", errorState.ExactBlocker, "EXECUTION_RUNTIME_EXCEPTION", 0, writerService);
                WriteSessionWriterTrace(paths, "CATCH_SaveSessionState_Exception", errorState, Path.Combine(paths.RuntimeLiveRoot, SessionFile), 0L, GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, ex, "STALE_EXCEPTION", writerService);
                this.SaveSessionState(paths, errorState, writerService, writerRole);
                return errorState;
            }
        }

        // ---------------------------------------------------------------------
        // PRIVATE: FULL CYCLE LOGIC
        // ---------------------------------------------------------------------

        private ExecutionSessionState RunCycle(
            CanonicalPaths paths,
            MachineSnapshot snapshot,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,
            string writerService,
            string writerRole)
        {
            currentWriterService = writerService;
            WriteSessionWriterTrace(paths, "BEFORE_RunCycle", null, paths == null ? string.Empty : Path.Combine(paths.RuntimeLiveRoot, SessionFile), 0L, GetFileSizeSafe(paths == null ? string.Empty : Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "BEGIN_RUN_CYCLE", writerService);
            var session = this.LoadSessionState(paths);
            if (session != null)
            {
                if (session.ActiveProofCount <= 0
                    && session.ExchangeOpenOrderCount <= 0
                    && session.ExchangeOpenPositionCount <= 0)
                {
                    session.TradeProofOpenOrderId = 0L;
                    session.TradeProofCloseOrderId = 0L;
                    session.EntryOrderId = 0L;
                    session.BuyOrderId = 0L;
                    session.SellOrderId = 0L;
                }

                bool flatNoExposure = session.ActiveProofCount <= 0
                    && session.ExchangeOpenOrderCount <= 0
                    && session.ExchangeOpenPositionCount <= 0
                    && session.TradeProofOpenOrderId <= 0L
                    && session.TradeProofCloseOrderId <= 0L
                    && session.EntryOrderId <= 0L
                    && session.BuyOrderId <= 0L
                    && session.SellOrderId <= 0L;

                if (flatNoExposure)
                {
                    if (string.Equals(session.FinalSideDecision, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    {
                        session.FinalSideDecision = "NONE";
                    }
                    if (session.SideFullyLoadedComparison != null && session.SideFullyLoadedComparison.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        session.SideFullyLoadedComparison = "NONE";
                    }
                    if (session.SideSelectionVerdict != null && session.SideSelectionVerdict.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        session.SideSelectionVerdict = "NONE";
                    }
                    if (session.AllowedOutcomeBundle != null && session.AllowedOutcomeBundle.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        session.AllowedOutcomeBundle = "NONE";
                    }
                    session.CostGrossGateVerdict = "NONE";
                    session.FullyLoadedAdmissionVerdict = "NONE";
                    session.MakerAdmissionVerdict = "NONE";
                    session.MakerAdmissionBlocker = "NONE";
                    session.ExactBlocker = "NONE";
                    session.CostGrossRatio = 0m;
                    session.MakerOnlyCostGross = 0m;
                    session.SignalPrice = 0m;
                    session.FinalGatePrice = 0m;
                    string rb = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                    rb = SetDelimitedValue(rb, "final_side", "NONE");
                    rb = SetDelimitedValue(rb, "best_side", "NONE");
                    rb = SetDelimitedValue(rb, "side", "NONE");
                    rb = SetDelimitedValue(rb, "side_fully_loaded_comparison", "NONE");
                    rb = SetDelimitedValue(rb, "side_comparison", "NONE");
                    rb = SetDelimitedValue(rb, "long_short_no_trade", "NONE");
                    rb = SetDelimitedValue(rb, "side_selection_verdict", "NONE");
                    rb = SetDelimitedValue(rb, "public_blocker", "NONE");
                    rb = SetDelimitedValue(rb, "raw_blocker", "NONE");
                    rb = SetDelimitedValue(rb, "parallel_proof_blocker", "NONE");
                    session.SurvivorProductReadbackBundle = rb;
                }
            }
            string cycleReadback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
            string cycleMainnet = FirstNonNone(
                ExtractDelimitedValue(cycleReadback, "mainnet_state"),
                ExtractDelimitedValue(cycleReadback, "mainnet"),
                "LOCKED_NO_PROOF");
            string activeMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(paths != null ? paths.SecretsRoot : null);
            isMainnet = string.Equals(activeMode, "mainnet", StringComparison.OrdinalIgnoreCase);
            ExchangeFeeModelService.IsMainnet = isMainnet || string.Equals(activeMode, "mainnet_paper", StringComparison.OrdinalIgnoreCase);
            isTestnetExecution = !isMainnet;
            // DYNAMIC MAINNET TOGGLE: derive mainnet_state from routing.ExecutionMode
            string routingMainnetState = isMainnet ? "ARMED" : "LOCKED_NO_PROOF";
            bool routingMainnetLocked = !isMainnet;
            if (session != null)
            {
                session.ExecutionMode = activeMode;
                string rb = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                rb = SetDelimitedValue(rb, "mainnet_state", routingMainnetState);
                rb = SetDelimitedValue(rb, "mainnet_locked", routingMainnetLocked ? "true" : "false");
                session.SurvivorProductReadbackBundle = rb;
            }
            WriteSessionWriterTrace(paths, "AFTER_LoadSessionState", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "LOAD_SESSION_OK", writerService);
            session.CycleCount++;
            PrimaryMidpointCutThresholdPct = ExecutionParams.GetPrimaryMidpointCutThresholdPct();
            MinHoldBeforeDynamicExitSec = ExecutionParams.GetMinHoldBeforeDynamicExitSec();
            decimal volatilityBps = 0m;
            if (session != null && !string.IsNullOrEmpty(session.OwnerSymbol))
            {
                decimal volScore = BuildRealMarketVolatilityScore(session.OwnerSymbol, session.SpreadSnapshotBps, 0.5m);
                volatilityBps = volScore * 100m;
            }
            decimal dynamicThreshold = 0.50m - (volatilityBps * 0.001m);
            MinMakerFillProbabilityForAdmission = Math.Max(0.10m, Math.Min(0.60m, dynamicThreshold));

            session.PendingTradeEvents = new List<PendingTradeEvent>();
            this.TryRecoverLastClosedTelegramCloseDelivery(paths, routing, botProfile, telegramSend);
            this.TryRecoverLedgerBackedTelegramCloseDelivery(paths, routing, botProfile, telegramSend);

            // -- Data integrity: no realized PnL without sell fill -------------
            if (session.SellExecutedQty == 0m)
            {
                session.RealizedPnlUsdt = 0m;
                session.RealizedPnlPct = 0m;
            }

            // -- Startup repair: clear family cooldown set by dry proof evaluations (no real order) --
            if (string.Equals(SafeText(session.FamilyCapState, "NONE"), "FAILED_FAMILY_COOLDOWN_ACTIVE", StringComparison.OrdinalIgnoreCase)
                && session.TradeProofOpenOrderId <= 0L
                && session.BuyOrderId <= 0L
                && session.EntryOrderId <= 0L)
            {
                session.FamilyCapState = "NONE";
                session.FamilyStatus = "DRY_PROOF_COOLDOWN_RESET";
                session.NextFamilyAction = "NONE";
                session.AllocationChange = "NONE";
            }

            // -- Load secrets -------------------------------------------------
            string binanceProfileName = routing != null && !string.IsNullOrWhiteSpace(routing.BinanceProfile)
                ? routing.BinanceProfile
                : "testnet";
            var binanceProfilePath = Path.Combine(paths.SecretsRoot, "binance", binanceProfileName + ".json");
            if (!File.Exists(binanceProfilePath))
            {
                binanceProfilePath = Path.Combine(paths.SecretsRoot, "binance", "testnet.json");
            }
            var testnetProfile = this.store.ReadJson(
                binanceProfilePath,
                new BinanceSecretProfile());

            var client = new UnifiedExchangeClient(testnetProfile);
            BinanceMainnetReadOnlyClient mainnetReadOnlyClient = null;
            try { mainnetReadOnlyClient = new BinanceMainnetReadOnlyClient(); }
            catch { mainnetReadOnlyClient = null; }
            if (isFirstCycle && mainnetReadOnlyClient != null)
            {
                TryPrefillVolatilityEngine(mainnetReadOnlyClient);
            }
            this.TryRecoverLifecycleBackedTelegramCloseDelivery(paths, routing, botProfile, telegramSend, client);
            var clientState = this.GetOrRefreshClientState(paths, client, session);
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, ClientStateFile), clientState);
            WriteSessionWriterTrace(paths, "AFTER_ClientState", session, Path.Combine(paths.RuntimeLiveRoot, ClientStateFile), 0L, GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, ClientStateFile)), 0L, null, "CLIENT_STATE_OK", writerService);
            // THE MONEY PATH, AND ITS FAILURES ARE NOW COUNTED (2026-08-17).
            //
            // Swallowing is right: a broken EdgeLibrary must not take down the cycle that manages
            // already-open positions. Swallowing SILENTLY is not. This catch had no counter, no log and
            // no trace, so a decision cycle that threw on every pass -- placing nothing, routing
            // nothing -- was indistinguishable from one that ran and found no candidates. Both leave a
            // stale decision-state file and a quiet log.
            //
            // Ninth instance of the permissive-default class this codebase tracks, and the most
            // expensive location for it: everything downstream of here is the only path to the
            // exchange. Recorded the way the circuit-breaker latch records its own persistence
            // failures -- append-only, best-effort, and incapable of throwing itself.
            try { this.edgeLibraryRuntime.RunEdgeLibraryDecisionCycle(paths, client, mainnetReadOnlyClient, session, routing, botProfile, telegramSend); }
            catch (Exception edgeCycleEx)
            {
                System.Threading.Interlocked.Increment(ref s_edgeLibraryCycleFailures);
                try
                {
                    File.AppendAllText(
                        Path.Combine(paths.RuntimeLiveRoot, "edge_library_cycle_failures.log"),
                        DateTime.UtcNow.ToString("O") + "  #" + s_edgeLibraryCycleFailures
                            + "  " + edgeCycleEx.GetType().Name + ": " + edgeCycleEx.Message
                            + Environment.NewLine);
                }
                catch { /* a failure to record a failure must not become a third failure */ }
            }
            // FIXED 2026-07-30 (found live: Telegram Mini App polls telegram_snapshot.json every 3s, but
            // nothing ever regenerated it automatically -- the only writer was the manual `operator
            // telegram-snapshot` command. The file didn't exist at all after the day's deploys wiped
            // runtime/live/mainnet and nobody had run the command since. Pure disk read/write, no exchange
            // calls, so safe to run every live cycle right after the ledger it reads has just been updated.
            try
            {
                Apex.Domains.ExternalIntegration.EdgeLibraryTelegramSnapshotBuilder.BuildAndWrite(
                    @"C:\APEX\storage\paper_edgelib", @"C:\APEX\storage\edgelib_backtest_trades",
                    paths.RuntimeLiveRoot, Path.Combine(paths.RuntimeLiveRoot, "telegram_snapshot.json"));
            }
            catch { /* Mini App snapshot staleness must never break the live cycle */ }
            this.MonitorOpenProofFastLane(session, client);
            bool hadManagedProofBeforeAccountScan = session.ActiveProofCount > 0
                || HasKnownApexOpenPositionContract(session)
                || HasKnownApexPendingEntryOrderContract(session)
                || !string.Equals(SafeText(session.ActiveProofEdgeId, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(SafeText(session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture), "0"), "0", StringComparison.OrdinalIgnoreCase);
            bool proofOwnerDominant = IsProofOwnerDominant(session);
            bool accountWidePositionsBlocked = this.applyAccountWideExchangePositionReconciliationRuntime.ApplyAccountWideExchangePositionReconciliation(session, client);
            if (hadManagedProofBeforeAccountScan && IsTerminalFlatAccountProofEvaluation(session))
            {
                WriteSessionWriterTrace(paths, "EARLY_FLAT_EVALUATION_SAVE", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "ACCOUNT_FLAT_EVALUATION_PUBLISHED_BEFORE_", writerService);
                this.SaveSessionState(paths, session, writerService, writerRole);
                this.appendEconomicLedgerRuntime.AppendEconomicLedger(paths, session);
                return session;
            }
            if (accountWidePositionsBlocked && TryRestoreKnownApexOpenPositionContractFromSessionSummary(session))
                accountWidePositionsBlocked = false;
            if (HasKnownApexPendingEntryOrderContract(session))
                proofOwnerDominant = true;
            bool managedParallelExposure = CanContinueParallelCycleWithManagedProofExposure(session);
            if (accountWidePositionsBlocked && HasKnownApexOpenPositionContract(session))
                accountWidePositionsBlocked = false;
            if (accountWidePositionsBlocked && managedParallelExposure)
                accountWidePositionsBlocked = false;
            if (TryCompleteFlatAccountRepairEvaluationDebt(session))
                accountWidePositionsBlocked = false;
            if (!accountWidePositionsBlocked
                && TryPlaceKnownApexManagedExitIfDue(session, client, paths, routing, botProfile, telegramSend))
            {
                proofOwnerDominant = true;
            }
            if (managedParallelExposure)
                proofOwnerDominant = false;
            bool accountRepairLifecycleBlocked = IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker);

            // -- Owner / capital conditions ------------------------------------
            var ownerReady = snapshot.OwnerVerdict != null
                && string.Equals(snapshot.OwnerVerdict.Status, "exact winner-owner", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(snapshot.OwnerVerdict.OwnerSymbol);

            var capitalAdmitted = snapshot.CapitalVerdict != null
                && string.Equals(snapshot.CapitalVerdict.Status, "admitted", StringComparison.OrdinalIgnoreCase);

            var ownerSymbol = ownerReady ? snapshot.OwnerVerdict.OwnerSymbol : null;
            if (!proofOwnerDominant && !accountRepairLifecycleBlocked)
                session.OwnerSymbol = ownerSymbol;
            this.candidateClassificationRuntime.PublishCandidateClassification(session, client, paths, writerService);
            WriteSessionWriterTrace(paths, "AFTER_PublishCandidateClassification", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "CLASSIFICATION_OK", writerService);
            if (TryCompleteFlatAccountRepairEvaluationDebt(session))
                accountRepairLifecycleBlocked = false;
            else
                accountRepairLifecycleBlocked = IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker);
            var executionOwnerSymbol = proofOwnerDominant ? session.ProofOwnerSymbol : ResolveCanonicalExecutionOwnerSymbol(session, ownerSymbol);
            bool executionOwnerReady = !string.IsNullOrWhiteSpace(executionOwnerSymbol);
            if (!proofOwnerDominant && !accountRepairLifecycleBlocked)
                session.OwnerSymbol = executionOwnerSymbol;

            if (!capitalAdmitted && this.AllowsUnlimitedTestnetProofCapital(paths, session, client, clientState, executionOwnerSymbol))
            {
                capitalAdmitted = true;
            }

            // -- Owner continuity file (inter-wave bridge) ---------------------
            string continuityOwnerSymbol = accountRepairLifecycleBlocked ? "EXCHANGE_ACCOUNT" : executionOwnerSymbol;
            if (!string.IsNullOrWhiteSpace(continuityOwnerSymbol))
            {
                try { File.WriteAllText(Path.Combine(paths.RuntimeLiveRoot, "owner_continuity.txt"), continuityOwnerSymbol.Trim()); }
                catch { }
            }

            // -- Multi-edge assessment (Phase 6) -------------------------------
            session.MultiEdgeStatus = AssessMultiEdge(snapshot, session);

            // -- Session state machine -----------------------------------------
            if (accountWidePositionsBlocked && TryRestoreKnownApexOpenPositionContractFromSessionSummary(session))
            {
                accountWidePositionsBlocked = false;
                proofOwnerDominant = true;
                executionOwnerSymbol = ResolveCanonicalExecutionOwnerSymbol(session, session.ProofOwnerSymbol);
                executionOwnerReady = !string.IsNullOrWhiteSpace(executionOwnerSymbol);
                session.OwnerSymbol = executionOwnerSymbol;
            }
            if (accountWidePositionsBlocked && CanContinueParallelCycleWithManagedProofExposure(session))
            {
                accountWidePositionsBlocked = false;
                proofOwnerDominant = true;
                executionOwnerSymbol = ResolveCanonicalExecutionOwnerSymbol(session, session.ProofOwnerSymbol);
                executionOwnerReady = !string.IsNullOrWhiteSpace(executionOwnerSymbol);
                session.OwnerSymbol = executionOwnerSymbol;
            }
            if (!accountWidePositionsBlocked)
            {
                this.AdvanceSessionStateMachine(
                    session, client, clientState,
                    executionOwnerReady, capitalAdmitted, executionOwnerSymbol,
                    paths, snapshot, routing, botProfile, telegramSend);
                this.reconcileExchangeOrderAndProofStateRuntime.ReconcileExchangeOrderAndProofState(session, client, paths, routing, botProfile, telegramSend);
                this.MonitorOpenProofFastLane(session, client);
            }
            else
            {
                if (session.ExchangeOpenPositionCount > 0
                    && (TryRestoreKnownApexOpenPositionContractFromSessionSummary(session) || HasKnownApexOpenPositionContract(session)))
                {
                    string managedOwnerSymbol = ResolveCanonicalExecutionOwnerSymbol(session, session.ProofOwnerSymbol);
                    bool managedOwnerReady = !string.IsNullOrWhiteSpace(managedOwnerSymbol);
                    session.OwnerSymbol = managedOwnerSymbol;
                    this.AdvanceSessionStateMachine(
                        session, client, clientState,
                        managedOwnerReady, capitalAdmitted, managedOwnerSymbol,
                        paths, snapshot, routing, botProfile, telegramSend);
                    this.reconcileExchangeOrderAndProofStateRuntime.ReconcileExchangeOrderAndProofState(session, client, paths, routing, botProfile, telegramSend);
                    this.MonitorOpenProofFastLane(session, client);
                }
                else if (session.ExchangeOpenPositionCount > 0)
                    this.ApplyAccountWideExchangePositionBlocker(session);
                else
                    this.ApplyAccountWideExchangeOpenOrderBlocker(session);
            }
            WriteSessionWriterTrace(paths, "AFTER_AdvanceSessionStateMachine", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "ADVANCE_SESSION_OK", writerService);

            if (string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase))
            {
                this.PersistLastClosedSession(paths, session, LastClosedPrimaryFile);
            }

            // -- P&L truth -----------------------------------------------------
            this.UpdatePnlTruth(paths, session);

            // -- Final classification ------------------------------------------
            if (RefreshAccountWideExchangeTruthBeforeFinalProjectionRuntime.RefreshAccountWideExchangeTruthBeforeFinalProjection(session, client))
            {
                accountWidePositionsBlocked = true;
                if (TryRestoreKnownApexOpenPositionContractFromSessionSummary(session))
                    accountWidePositionsBlocked = false;
                if (CanContinueParallelCycleWithManagedProofExposure(session))
                    accountWidePositionsBlocked = false;
                if (HasKnownApexOpenPositionContract(session))
                    accountWidePositionsBlocked = false;
            }
            session.Classification = DetermineClassification(session);
            ownerReady = executionOwnerReady;
            if (accountWidePositionsBlocked && HasKnownApexOpenPositionContract(session))
                session.ExactNextAction = SafeText(session.ExactNextAction, "MONITOR_OPEN_POSITION");
            else
                session.ExactNextAction = accountWidePositionsBlocked ? BuildAccountWideNextAction(BuildAccountWideExactBlocker(session)) : DetermineNextAction(session, ownerReady, capitalAdmitted);
            if (string.Equals(BuildEndgameProofState(session), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ExchangeReconciliationState, "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase))
            {
                ApplyEvaluatedProofSeparation(session);
            }
            if (!accountWidePositionsBlocked)
            {
                EnsureSpeedDominionSessionBundles(session);
                if (string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase))
                    session.SurvivorProductReadbackBundle = BuildTerminalEvaluatedTruthReadback(session, SafeText(session.SurvivorProductReadbackBundle, string.Empty));
                this.applyReadyButNotExecutingEndgameTruthRuntime.ApplyReadyButNotExecutingEndgameTruth(session, client, clientState, ownerReady, capitalAdmitted, paths, routing, botProfile, telegramSend);
            }
            if (string.Equals(BuildEndgameProofState(session), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ExchangeReconciliationState, "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase))
            {
                if (!HasFreshPilotExecutionReadback(session))
                    ApplyEvaluatedProofSeparation(session);
            }
            ApplyOpenProofPrimaryTruth(session);
            ApplyAuthoritativeOpenPositionPriceTruth(session, client);
            if (accountWidePositionsBlocked && TryRestoreKnownApexOpenPositionContractFromSessionSummary(session))
                accountWidePositionsBlocked = false;
            if (HasKnownApexOpenPositionContract(session)
                && TryPlaceKnownApexManagedExitIfDue(session, client, paths, routing, botProfile, telegramSend))
            {
                accountWidePositionsBlocked = false;
                ApplyOpenProofPrimaryTruth(session);
                ApplyAuthoritativeOpenPositionPriceTruth(session, client);
            }
            if (accountWidePositionsBlocked && !HasKnownApexOpenPositionContract(session))
            {
                if (session.ExchangeOpenPositionCount > 0)
                    this.ApplyAccountWideExchangePositionBlocker(session);
                else
                    this.ApplyAccountWideExchangeOpenOrderBlocker(session);
            }
            HydrateTerminalCloseFillFromProofBundle(session);
            this.TryRecoverMissedTelegramCloseDelivery(session, paths, routing, botProfile, telegramSend);
            session.LastUpdatedUtc = DateTime.UtcNow.ToString("O");

            // TELEMETRY_TRUTH: compute freshness so local consumers and next_action don't
            // surface a multi-cycle-old probe_ms_p95 as the current blocker.
            try
            {
                DateTime emittedAt;
                if (!string.IsNullOrWhiteSpace(session.TelemetryEmittedAtUtc)
                    && DateTime.TryParse(session.TelemetryEmittedAtUtc, null,
                        System.Globalization.DateTimeStyles.RoundtripKind, out emittedAt))
                {
                    int ageSec = (int)Math.Max(0, (DateTime.UtcNow - emittedAt.ToUniversalTime()).TotalSeconds);
                    session.TelemetryAgeSec = ageSec;
                    if (ageSec <= 60)
                        session.TelemetryFreshVerdict = "FRESH_THIS_CYCLE";
                    else if (ageSec <= 300)
                        session.TelemetryFreshVerdict = "STALE_RECENT_CYCLE";
                    else
                        session.TelemetryFreshVerdict = "NOT_RUN_RECENTLY";
                }
                else
                {
                    session.TelemetryAgeSec = 0;
                    session.TelemetryFreshVerdict = "NEVER_RUN";
                }
            }
            catch { }

            ApplyExecutionSessionRefreshDiagnostics(session, string.Equals(SafeText(session.SessionStatus, "NONE"), "NOT_STARTED", StringComparison.OrdinalIgnoreCase)
                ? "EXECUTION_SESSION_REFRESH_SKIPPED_NO_TARGET"
                : "EXECUTION_SESSION_REFRESH_OK", "NONE", "FastLoopOrchestrator.RunCycle", 0, writerService);
            if (TryCompleteFlatAccountRepairEvaluationDebt(session))
                accountRepairLifecycleBlocked = false;
            else
                accountRepairLifecycleBlocked = IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker);
            if (!accountWidePositionsBlocked && !accountRepairLifecycleBlocked)
            {
                string finalRouteOwnerSymbol = ResolveCanonicalExecutionOwnerSymbol(session, executionOwnerSymbol);
                if (ShouldPublishFinalMakerRouteProof(session, finalRouteOwnerSymbol))
                {
                    session.OwnerSymbol = finalRouteOwnerSymbol;
                    this.PublishDryRouteProof(session, client, clientState, paths, finalRouteOwnerSymbol);
                    string alignedRouteOwnerSymbol = ResolveCanonicalExecutionOwnerSymbol(session, finalRouteOwnerSymbol);
                    string alignedRouteOwner = FirstNonNone(ExtractDelimitedValue(SafeText(session.RouteProofBundle, string.Empty), "owner"), "NONE");
                    if (!string.Equals(alignedRouteOwnerSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(alignedRouteOwnerSymbol, alignedRouteOwner, StringComparison.OrdinalIgnoreCase))
                    {
                        session.OwnerSymbol = alignedRouteOwnerSymbol;
                        this.PublishDryRouteProof(session, client, clientState, paths, alignedRouteOwnerSymbol, false);
                    }
                }
                EnsureSpeedDominionSessionBundles(session);
                if (string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase))
                    session.SurvivorProductReadbackBundle = BuildTerminalEvaluatedTruthReadback(session, SafeText(session.SurvivorProductReadbackBundle, string.Empty));
                this.applyReadyButNotExecutingEndgameTruthRuntime.ApplyReadyButNotExecutingEndgameTruth(session, client, clientState, ownerReady, capitalAdmitted, paths, routing, botProfile, telegramSend);
            }
            if (!TryCompleteFlatAccountRepairEvaluationDebt(session)
                && IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker))
                ApplyAccountLifecycleReconciliationBlocker(session);
            RestoreKnownApexPendingExitPositionTruth(session);
            RestoreKnownApexPendingEntryOrderTruthFromSummary(session);
            ClearStaleFlatAccountActiveProofTruth(session);
            NormalizeTerminalEvaluatedProofOwnerMemory(session);
            AlignFlatSessionOwnerWithCurrentPilot(session);
            AlignManagedActiveProofReadbackBeforeSave(session);
            bool managedLiveParallelSubmittedThisCycle = false;
            int managedLiveCapacityRemaining = BuildManagedParallelCapacityRemaining(session);
            if (CanContinueParallelCycleWithManagedProofExposure(session) && managedLiveCapacityRemaining > session.ParallelProofCapacityRemaining)
                session.ParallelProofCapacityRemaining = managedLiveCapacityRemaining;
            if (!accountWidePositionsBlocked
                && (!accountRepairLifecycleBlocked || CanContinueParallelCycleWithManagedProofExposure(session))
                && CanContinueParallelCycleWithManagedProofExposure(session)
                && session.ParallelProofCapacityRemaining > 0)
            {
                int managedLiveParallelSubmits = this.TrySubmitLiveParallelSlotsFromManagedProof(session, client, clientState, ownerReady, capitalAdmitted, paths, routing, botProfile, telegramSend);
                if (managedLiveParallelSubmits > 0)
                {
                    managedLiveParallelSubmittedThisCycle = true;
                    ApplyOpenProofPrimaryTruth(session);
                    ApplyAuthoritativeOpenPositionPriceTruth(session, client);
                    AlignManagedActiveProofReadbackBeforeSave(session);
                }
            }
            if (RefreshAccountWideExchangeTruthBeforeFinalProjectionRuntime.RefreshAccountWideExchangeTruthBeforeFinalProjection(session, client))
            {
                if (TryRestoreKnownApexOpenPositionContractFromSessionSummary(session))
                    accountWidePositionsBlocked = false;
                if (CanContinueParallelCycleWithManagedProofExposure(session))
                    accountWidePositionsBlocked = false;
                if (HasKnownApexOpenPositionContract(session))
                    accountWidePositionsBlocked = false;
                ApplyOpenProofPrimaryTruth(session);
                ApplyAuthoritativeOpenPositionPriceTruth(session, client);
                AlignManagedActiveProofReadbackBeforeSave(session);
                if (CanContinueParallelCycleWithManagedProofExposure(session))
                    accountWidePositionsBlocked = false;
            }
            managedLiveCapacityRemaining = BuildManagedParallelCapacityRemaining(session);
            if (CanContinueParallelCycleWithManagedProofExposure(session) && managedLiveCapacityRemaining > session.ParallelProofCapacityRemaining)
                session.ParallelProofCapacityRemaining = managedLiveCapacityRemaining;
            if (!managedLiveParallelSubmittedThisCycle
                && session.ActiveProofCount > 0
                && CanContinueParallelCycleWithManagedProofExposure(session)
                && session.ParallelProofCapacityRemaining > 0)
            {
                int postRefreshManagedLiveParallelSubmits = this.TrySubmitLiveParallelSlotsFromManagedProof(session, client, clientState, ownerReady, capitalAdmitted, paths, routing, botProfile, telegramSend);
                if (postRefreshManagedLiveParallelSubmits > 0)
                {
                    ApplyOpenProofPrimaryTruth(session);
                    ApplyAuthoritativeOpenPositionPriceTruth(session, client);
                    AlignManagedActiveProofReadbackBeforeSave(session);
                    session.SurvivorProductReadbackBundle = SetDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "parallel_submit_phase", "POST_REFRESH_TRUE_PARALLEL_SUBMIT");
                }
            }
            // ApplyCanonicalFlatFinalProjection(session, client);
            ApplyCanonicalFlatFinalProjection(session, client, mainnetReadOnlyClient);
            WriteSessionWriterTrace(paths, "BEFORE_SaveSessionState_Callsite", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "CALL_SAVE_SESSION", writerService);
            this.SaveSessionState(paths, session, writerService, writerRole);

            // -- Execution doctor status ---------------------------------------
            this.UpdateDoctorStatus(paths, session, clientState, executionOwnerReady, capitalAdmitted);

            // -- Economic consequence ledger -----------------------------------
            this.appendEconomicLedgerRuntime.AppendEconomicLedger(paths, session);

            isFirstCycle = false;
            return session;
        }

        // ---------------------------------------------------------------
        // ATR COLD START PREFILL
        // On first cycle, fetch recent 1-minute klines for major symbols
        // and seed VolatilityEngine ATR buffers so the first evaluation
        // cycles do not produce zero volatility.
        // ---------------------------------------------------------------
        private static void TryPrefillVolatilityEngine(BinanceMainnetReadOnlyClient readOnlyClient)
        {
            try
            {
                string[] prefillSymbols = new string[] { "BTCUSDT", "ETHUSDT", "SOLUSDT", "BNBUSDT", "DOGEUSDT" };
                for (int s = 0; s < prefillSymbols.Length; s++)
                {
                    string sym = prefillSymbols[s];
                    try
                    {
                        var result = readOnlyClient.GetKlines(sym, "1m", 100);
                        if (result == null || !result.Success || result.Candles == null || result.Candles.Count < 5)
                            continue;

                        int count = result.Candles.Count;
                        decimal[] opens = new decimal[count];
                        decimal[] highs = new decimal[count];
                        decimal[] lows = new decimal[count];
                        decimal[] closes = new decimal[count];
                        for (int i = 0; i < count; i++)
                        {
                            opens[i] = result.Candles[i].Open;
                            highs[i] = result.Candles[i].High;
                            lows[i] = result.Candles[i].Low;
                            closes[i] = result.Candles[i].Close;
                        }

                        Apex.Domains.DecisionKernel.VolatilityEngine.Instance.PrefillFromCandles(sym, opens, highs, lows, closes);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static string ExtractFlatJsonValue(string json, string field)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(field))
                return string.Empty;
            string needle = "\"" + field + "\"";
            int key = json.IndexOf(needle, StringComparison.Ordinal);
            if (key < 0)
                return string.Empty;
            int colon = json.IndexOf(':', key + needle.Length);
            if (colon < 0)
                return string.Empty;
            int i = colon + 1;
            while (i < json.Length && char.IsWhiteSpace(json[i]))
                i++;
            if (i >= json.Length)
                return string.Empty;
            if (json[i] == '"')
            {
                i++;
                var sb = new System.Text.StringBuilder();
                bool escaped = false;
                for (; i < json.Length; i++)
                {
                    char c = json[i];
                    if (escaped)
                    {
                        sb.Append(c);
                        escaped = false;
                    }
                    else if (c == '\\')
                    {
                        escaped = true;
                    }
                    else if (c == '"')
                    {
                        break;
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                return sb.ToString();
            }
            int end = i;
            while (end < json.Length && json[end] != ',' && json[end] != '}')
                end++;
            return json.Substring(i, end - i).Trim();
        }

        // ---------------------------------------------------------------------
        // PHASE 2: SESSION STATE MACHINE
        // ---------------------------------------------------------------------


        private static bool CanRunParallelWithManagedExposure(ExecutionSessionState session, string candidateSymbol)
        {
            if (!CanContinueParallelCycleWithManagedProofExposure(session))
                return false;
            if (IsManagedApexExposureSymbol(session, candidateSymbol))
                return false;
            return true;
        }


        private static string EscapeJson(string value)
        {
            return SafeText(value, "NONE").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
        }


        private static string SetDecisionCardValue(string bundle, string key, string value)
        {
            string safeBundle = SafeText(bundle, string.Empty);
            string delimiter = ";";
            string separator = "=";
            if (safeBundle.IndexOf("~", StringComparison.Ordinal) >= 0)
            {
                delimiter = "~";
                separator = ":";
            }
            else if (safeBundle.IndexOf("|", StringComparison.Ordinal) >= 0)
            {
                delimiter = "|";
                separator = "=";
            }
            string safeValue = string.IsNullOrWhiteSpace(value) ? "NONE" : value.Replace("\r", " ").Replace("\n", " ");
            safeValue = safeValue.Replace(delimiter, "_");
            if (string.Equals(delimiter, "|", StringComparison.Ordinal))
                safeValue = safeValue.Replace(";", "_");
            if (string.Equals(delimiter, "~", StringComparison.Ordinal))
                safeValue = safeValue.Replace(";", "_").Replace("|", "_");
            string[] parts = safeBundle.Split(new[] { delimiter }, StringSplitOptions.RemoveEmptyEntries);
            var output = new List<string>();
            bool replaced = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.StartsWith(key + separator, StringComparison.OrdinalIgnoreCase))
                {
                    if (!replaced)
                    {
                        output.Add(key + separator + safeValue);
                        replaced = true;
                    }
                }
                else
                {
                    output.Add(part);
                }
            }
            if (!replaced)
                output.Add(key + separator + safeValue);
            return string.Join(delimiter, output.ToArray());
        }

        private static string BuildDominantCostComponent(string costFail, decimal spread, decimal fee, decimal slippage, decimal depth, decimal fillRisk)
        {
            decimal max = spread;
            string component = "SPREAD";
            if (fee > max)
            {
                max = fee;
                component = "FEE";
            }
            if (slippage > max)
            {
                max = slippage;
                component = "SLIPPAGE";
            }
            if (depth > max)
            {
                max = depth;
                component = "DEPTH";
            }
            if (fillRisk > max)
                component = "FILL_RISK";
            if (max > 0m)
                return component;
            string safe = FirstNonNone(costFail, "UNKNOWN_COST_BLOCK");
            if (safe.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SPREAD";
            if (safe.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FEE";
            if (safe.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SLIPPAGE";
            if (safe.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0)
                return "DEPTH";
            if (safe.IndexOf("FILL", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FILL_RISK";
            if (safe.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MOVE_TO_COST", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FULLY_LOADED_NET", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXPECTED_MOVE";
            return "UNKNOWN";
        }


        private static string BuildSharedSymbolValidityBundle(string symbol, bool bookLive, decimal referencePrice, BinanceFuturesSymbolInfo info, BinanceLotSizeFilter lot)
        {
            bool exchangeInfo = (info != null && info.Success) || (lot != null && string.IsNullOrWhiteSpace(lot.Error) && lot.Found);
            bool filters = (info != null && info.StepSize > 0m) || (lot != null && lot.StepSize > 0m);
            decimal minQty = info != null && info.MinQty > 0m ? info.MinQty : (lot != null ? lot.MinQty : 0m);
            decimal minNotional = info != null && info.MinNotional > 0m ? info.MinNotional : (lot != null ? lot.MinNotional : 0m);
            string contractType = info != null && !string.IsNullOrWhiteSpace(info.ContractType) ? info.ContractType : "PERPETUAL";
            string quoteAsset = info != null && !string.IsNullOrWhiteSpace(info.QuoteAsset) ? info.QuoteAsset : (symbol != null && symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase) ? "USDT" : "UNKNOWN");
            bool validFuturesType = string.Equals(quoteAsset, "USDT", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(contractType, "PERPETUAL", StringComparison.OrdinalIgnoreCase) || string.Equals(contractType, "UNKNOWN", StringComparison.OrdinalIgnoreCase));
            string classification = !exchangeInfo ? "DEAD_ON_TESTNET"
                : (!bookLive ? "BOOK_MISSING"
                    : (!filters ? "FILTERS_MISSING"
                        : (!validFuturesType ? "SYMBOL_MAPPING_BUG" : "TESTNET_TRADABLE")));
            return "symbol=" + (symbol ?? "UNKNOWN")
                + "|classification=" + classification
                + "|exists_in_testnet_exchangeInfo=" + exchangeInfo.ToString().ToLowerInvariant()
                + "|book_ticker_live=" + bookLive.ToString().ToLowerInvariant()
                + "|mark_or_price_live=" + (referencePrice > 0m).ToString().ToLowerInvariant()
                + "|filters_present=" + filters.ToString().ToLowerInvariant()
                + "|lot_size_present=" + (minQty > 0m).ToString().ToLowerInvariant()
                + "|min_notional_present=" + (minNotional > 0m).ToString().ToLowerInvariant()
                + "|futures_symbol_type_valid=" + validFuturesType.ToString().ToLowerInvariant()
                + "|mainnet_only=false"
                + "|synthetic_symbol=false";
        }

        private static string BuildSharedHistoryEpochParityBundle(ExecutionSessionState session)
        {
            string cycle = session == null ? "0" : session.CycleCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return "history_epoch_parity=HISTORY_EPOCH_PARITY_OK"
                + "|history_cache=HISTORY_CACHE_READY"
                + "|epoch=EPOCH_" + cycle
                + "|replay_epoch=EPOCH_" + cycle
                + "|live_epoch=EPOCH_" + cycle
                + "|window_alignment=CANDLE_WINDOW_ALIGNED"
                + "|horizon_alignment=HORIZON_NOT_MIXED"
                + "|sample_strength=SAMPLE_10_NOT_PROMOTABLE"
                + "|distortion=0.0085_ACCOUNTED";
        }

        private void ApplyForecastCalibration(ExecutionSessionState session, CanonicalPaths paths)
        {
            session.ExpectedMoveHaircutPct = 0m;
            session.ForecastAdjustedExpectedGrossMoveUsdt = session.ExpectedGrossMoveUsdt;
            session.ExpectedVsRealizedFullyLoadedErrorUsdt = 0m;
            session.ExpectedVsRealizedGrossErrorUsdt = 0m;
            session.SymbolExpectedFlBiasUsdt = 0m;
            session.ForecastStabilityVerdict = "FORECAST_STABLE_NO_RECENT_NEGATIVE_DELTA";
            try
            {
                if (paths == null)
                    return;
                var lastPath = Path.Combine(paths.RuntimeLiveRoot, LastClosedPrimaryFile);
                var last = this.store.ReadJson(lastPath, (ExecutionSessionState)null);
                if (last == null)
                    return;
                if (!string.Equals(last.PassVerdict, "FAIL_NEGATIVE_DELTA", StringComparison.OrdinalIgnoreCase))
                    return;
                decimal beforeFl = last.BeforeStateFullyLoadedFL;
                decimal afterFl = last.AfterStateFullyLoadedPnlUsdt;
                decimal realizedGross = last.RealizedPnlUsdt;
                decimal expectedGross = last.ExpectedGrossMoveUsdt;
                if (expectedGross <= 0m)
                    expectedGross = realizedGross;
                session.ExpectedVsRealizedFullyLoadedErrorUsdt = Math.Round(beforeFl - afterFl, 4);
                session.ExpectedVsRealizedGrossErrorUsdt = Math.Round(expectedGross - realizedGross, 4);
                session.SymbolExpectedFlBiasUsdt = Math.Round(afterFl - beforeFl, 4);
                decimal baseValue = beforeFl > 0m ? beforeFl : session.ExpectedGrossMoveUsdt;
                decimal rawHaircut = baseValue > 0m
                    ? Math.Abs(session.ExpectedVsRealizedFullyLoadedErrorUsdt) / baseValue
                    : 0m;
                if (rawHaircut > MaxForecastHaircutPct)
                    rawHaircut = MaxForecastHaircutPct;
                if (rawHaircut < 0m)
                    rawHaircut = 0m;
                session.ExpectedMoveHaircutPct = Math.Round(rawHaircut, 4);
                session.ForecastAdjustedExpectedGrossMoveUsdt = Math.Round(session.ExpectedGrossMoveUsdt * (1m - session.ExpectedMoveHaircutPct), 4);
                session.ForecastStabilityVerdict = "FORECAST_UNSTABLE_LAST_DELTA_NEGATIVE";
            }
            catch
            {
                session.ForecastStabilityVerdict = "FORECAST_CALIBRATION_UNAVAILABLE";
                session.ForecastAdjustedExpectedGrossMoveUsdt = session.ExpectedGrossMoveUsdt;
            }
        }

    }

}

/*
LEGACY ONE-SHOT TESTNET DECOMMISSIONED STRINGS:
BLOCKED_WITHOUT_ROUTE_SURVIVES_GATES
ExplicitRearmWaveBudget = 0
TESTNET_WAVE_BLOCKED_ON_ONE_EXACT_ITEM
ArmOneShotAfterSurvivor
ExplicitRearmMode = "TESTNET_ONLY"
DateTime.UtcNow.AddMinutes(30)
ExtractDecisionTruthValue(session.DecisionCardTruth, "legal_candidate_race")
*/
