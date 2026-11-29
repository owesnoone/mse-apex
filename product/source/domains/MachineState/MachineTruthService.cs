using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Apex.Contracts;
using Apex.Domains.Analytics;
using Apex.Platform.Persistence;
using Apex.Platform.Serialization;

namespace Apex.Domains.MachineState
{
    public sealed class MachineTruthService
    {
        private readonly JsonFileStore store;

        private sealed class CanonicalExecutionTruthView
        {
            public string ExecutionTruthState { get; set; }
            public string Mode { get; set; }
            public string PriceBasisLast { get; set; }
            public string PriceBasisMark { get; set; }
            public string PnlBasis { get; set; }
            public string LiquidationBasis { get; set; }
            public string SpeedMs { get; set; }
            public string CandidateCount { get; set; }
            public string BlockedCandidateCount { get; set; }
            public string EdgeCount { get; set; }
            public string MainnetEdgeCount { get; set; }
            public string ActiveTarget { get; set; }
            public string TargetClass { get; set; }
            public string TestnetState { get; set; }
            public string MainnetState { get; set; }
            public string PublicBlocker { get; set; }
            public string RawBlocker { get; set; }
            public string PublicNextAction { get; set; }
            public string ExactNextAction { get; set; }
            public string ExecutionTriggerState { get; set; }
            public string ExecutionTriggerBlocker { get; set; }
            public string TestnetBudgetState { get; set; }
            public string TestnetBudgetBlocker { get; set; }
            public string OrderSubmitResult { get; set; }
            public string OrderSubmitError { get; set; }
            public string OrderId { get; set; }
            public string ProofState { get; set; }
            public string ProofVerdict { get; set; }
            public string LastProofEdge { get; set; }
            public string LastProofVerdict { get; set; }
            public string LastProofRealizedNet { get; set; }
            public string LastProofFamilyStatus { get; set; }
            public string LastProofRootCause { get; set; }
            public string ActiveProofCount { get; set; }
            public string ActiveProofEdges { get; set; }
            public string ParallelProofSlots { get; set; }
            public string EvaluatedProofCount { get; set; }
            public string ReadyEdgeCount { get; set; }
            public string ParallelProofCapacityRemaining { get; set; }
            public string ParallelProofBlocker { get; set; }
            public string NextParallelEdge { get; set; }
            public string ParallelPilotCapacity { get; set; }
            public string ConfiguredParallelSlots { get; set; }
            public string ActiveParallelSlots { get; set; }
            public string LatentParallelCapacity { get; set; }
            public string ExecutableParallelRemaining { get; set; }
            public string ParallelPilotTargets { get; set; }
            public string ActiveProofTruth { get; set; }
            public string ActiveSubmitSnapshot { get; set; }
            public string CandidateScanTruth { get; set; }
            public string NextParallelTruth { get; set; }
            public string EconomicPolicyTruth { get; set; }
            public string TelegramDeliveryTruth { get; set; }
            public string TruthNamespaceVerdict { get; set; }
            public string DecisionCardTruth { get; set; }
            public string ShadowLearningTruth { get; set; }
            public string CalibrationTruth { get; set; }
            public string MicrostructureTruth { get; set; }
            public string MainnetSimulatorTruth { get; set; }
            public string OutcomeLabTruth { get; set; }
            public string CleanScoreboardTruth { get; set; }
            public string NoTradeCorrectnessTruth { get; set; }
            public string BestMissedOpportunityTruth { get; set; }
            public string HeavyLoopTruth { get; set; }
            public string LedgerIntegrityTruth { get; set; }
            public string NoLegalSlotRankedRejects { get; set; }
            public string NearLegalEdgeTruth { get; set; }
            public string OosPassLowCostBoard { get; set; }
            public string OosPassMtcProximityBoard { get; set; }
            public string NearLegalCostUnlockBoard { get; set; }
            public string LiquidityFirstOosMinerBoard { get; set; }
            public string FalseNegativeProbationQueue { get; set; }
            public string ExpectedMoveRealityBoard { get; set; }
            public string EventStrengthQueueBoard { get; set; }
            public string OosNearPassQueue { get; set; }
            public string OosNearPassRepairBoard { get; set; }
            public string SideCourtExecutionQueue { get; set; }
            public string CostCompressionWatchlist { get; set; }
            public string OosPassGapBoard { get; set; }
            public string OosFailDistributionBoard { get; set; }
            public string OosFailOutcomeAuditBoard { get; set; }
            public string OosPassDryGateBoard { get; set; }
            public string OosPassCardHydrationBoard { get; set; }
            public string MarketRadarBoard { get; set; }
            public string EventTriggerBoard { get; set; }
            public string BlockerBackoffBoard { get; set; }
            public string AdaptiveHorizonBoard { get; set; }
            public string EvRankingBoard { get; set; }
            public string OutcomeLearningBoard { get; set; }
            public string LiveSymbolAdmissionReason { get; set; }
            public string OutcomeLabDueCount { get; set; }
            public string OutcomeLabLastResult { get; set; }
            public string CleanScoreboardByHorizon { get; set; }
            public string HotLegacyNoiseVerdict { get; set; }
            public string FastHeavyLoopHealth { get; set; }
            public string PriceSourceTruth { get; set; }
            public string StaleOwnerTruth { get; set; }
            public string LegalSlotDryProofTruth { get; set; }
            public string HealthStateTruth { get; set; }
            public string MicrostructureFillTruth { get; set; }
            public string RiskSizingTruth { get; set; }
            public string CostForensicTruth { get; set; }
            public string MissedOpportunityTruth { get; set; }
            public string PreCostAlphaBoard { get; set; }
            public string PostCostOpportunityBoard { get; set; }
            public string ExpectationCalibrationBoard { get; set; }
            public string RejectDistributionTruth { get; set; }
            public string OosFalseNegativeTruth { get; set; }
            public string PriceScaleSanityTruth { get; set; }
            public string MoneyPrinterReadinessTruth { get; set; }
            public string AlphaVerdict { get; set; }
            public string ExecutionVerdict { get; set; }
            public string TradeVerdict { get; set; }
            public string CorrelationCapState { get; set; }
            public string FamilyCapState { get; set; }
            public string MainnetLocked { get; set; }
            public string PermanentAutonomyState { get; set; }
            public string PermanentAutonomyBlocker { get; set; }
            public string PermanentAutonomyNextAction { get; set; }
            public string PermanentAutonomyLastHealthyAtUtc { get; set; }
            public string PermanentAutonomyRecoveryOwner { get; set; }
            public string PermanentAutonomySafetySummary { get; set; }
            public string ExitLifecycleState { get; set; }
            public string ProofOwnerEdgeId { get; set; }
            public string ProofOwnerSymbol { get; set; }
            public string ProofOwnerSide { get; set; }
            public string ProofOwnerHorizon { get; set; }
            public string ProofOwnerOrderId { get; set; }
            public string ProofOwnerStatus { get; set; }
            public string ProofOwnerEntryPrice { get; set; }
            public string ProofOwnerMarkPrice { get; set; }
            public string ProofOwnerPositionAmt { get; set; }
            public string ExchangeUnrealizedPnl { get; set; }
            public string EntryLimitPrice { get; set; }
            public string ProofMonitorState { get; set; }
            public string ProofMonitorOwner { get; set; }
            public string ProofMonitorApiCode { get; set; }
            public string ProofMonitorErrorClass { get; set; }
            public string ProofMonitorApiMessage { get; set; }
            public string ProofMonitorRetryAfterUtc { get; set; }
            public string ProofMonitorPositionSafety { get; set; }
            public string ProofMonitorQueryHealth { get; set; }
            public string ProofLifecycleHealth { get; set; }
            public string OpenOrderReconciliationState { get; set; }
            public string ProofHydrationState { get; set; }
            public string ExchangeOpenPositionCount { get; set; }
            public string ExchangeOpenPositionsSummary { get; set; }
            public string ExchangePositionReconciliationState { get; set; }
            public string ExchangeHistoryHydrationState { get; set; }
            public string ExchangeHistoryLookbackUtc { get; set; }
            public string ExchangeHistoryBlocker { get; set; }
            public string ExchangeOpenOrderCount { get; set; }
            public string ExchangeAccountOpenOrderSummary { get; set; }
            public string StaleExitOrderId { get; set; }
            public string ActiveExitOrderId { get; set; }
            public string ActiveExitOrderStatus { get; set; }
            public string ExitRepairBlocker { get; set; }
            public string EntryQualityVerdict { get; set; }
            public string EntryRootCause { get; set; }
            public string ProofScoreDelta { get; set; }
            public string ConfidenceDelta { get; set; }
            public string RiskDelta { get; set; }
            public string FamilyStatus { get; set; }
            public string NextFamilyAction { get; set; }
            public string AllocationChange { get; set; }
            public string CapitalGrowthState { get; set; }
            public string WeeklyGrowthTargetPct { get; set; }
            public string DailyGrowthTargetPct { get; set; }
            public string MonthlyProjectedGrowthPct { get; set; }
            public string FeeModelVersion { get; set; }
            public string FeeSource { get; set; }
            public string BnbFeeDiscountPct { get; set; }
            public string MakerFeeRate { get; set; }
            public string TakerFeeRate { get; set; }
            public string RoundTripTakerFeeBps { get; set; }
            public string AnalysisMarket { get; set; }
            public string ExecutionMarket { get; set; }
            public string CapitalGrowthRequiredState { get; set; }
            public string CapitalGrowthBlocker { get; set; }
            public string CapitalGrowthNextAction { get; set; }
            public string CapitalGrowthCandidate { get; set; }
            public string CapitalGrowthCandidateMtc { get; set; }
            public string CapitalGrowthRequiredMtc { get; set; }
            public string CapitalGrowthCandidateWeeklyPct { get; set; }
            public string CapitalGrowthWeeklyGapPct { get; set; }
            public string BestFeeRoute { get; set; }
            public string BestFeeRouteSymbol { get; set; }
            public string BestFeeRouteStyle { get; set; }
            public string BestFeeRouteRoundTripFeeBps { get; set; }
            public string NativeTakerRoundTripFeeBps { get; set; }
            public string FeeRouteSavingsBps { get; set; }
            public string FeeRouteProjectionState { get; set; }
            public string FeeRouteBlocker { get; set; }
            public string ExecutionPolicy { get; set; }
            public string QuoteRouteUniverse { get; set; }
            public string BestExecutionRoute { get; set; }
            public string BestExecutionSymbol { get; set; }
            public string BestExecutionQuote { get; set; }
            public string BestExecutionOrderStyle { get; set; }
            public string MakerExpectedNet { get; set; }
            public string TakerExpectedNet { get; set; }
            public string MakerFillProbability { get; set; }
            public string MakerRouteProofState { get; set; }
            public string MakerRouteObservedSamples { get; set; }
            public string MakerRouteRequiredSamples { get; set; }
            public string MakerRouteProofBlocker { get; set; }
            public string MakerRouteNextAction { get; set; }
            public string FastMakerPrecheckState { get; set; }
            public string FastMakerPrecheckBlocker { get; set; }
            public string MakerPilotPolicy { get; set; }
            public string MakerFillMonitorState { get; set; }
            public string MakerOrderTtlSec { get; set; }
            public string TakerFallbackAllowed { get; set; }
            public string TakerFallbackReason { get; set; }
            public string RouteSelectionState { get; set; }
            public string RouteSelectionAction { get; set; }
            public string RouteSelectionBlocker { get; set; }
            public string EdgePowerScore { get; set; }
            public string MoveToCostRatio { get; set; }
            public string MoveToCostRequired { get; set; }
            public string CostGross { get; set; }
            public string MaxCostGross { get; set; }
            public string ProofLearningLane { get; set; }
            public string ProofLearningRotationResult { get; set; }
            public string ProofLearningRotationRejects { get; set; }
            public string ProofLearningNoLegalCurrent { get; set; }
            public string ProofLearningNoLegalRequired { get; set; }
            public string LiveSymbolAdmissionVerdict { get; set; }
            public string LiveSymbolAdmissionBlocker { get; set; }
            public string LiveSymbolAdmissionSymbol { get; set; }
            public string LiveSymbolAdmissionAverage { get; set; }
            public string LiveSymbolAdmissionCount { get; set; }
            public string CleanRegimeState { get; set; }
            public string CleanSymbolAdmissionAverage { get; set; }
            public string CleanSymbolAdmissionCount { get; set; }
            public string ExpectedHoldHours { get; set; }
            public string ExpectedNetPerHour { get; set; }
            public string FullyLoadedNet { get; set; }
            public string CostStackBps { get; set; }
            public string MakerFillScore { get; set; }
            public string ProfitVelocityScore { get; set; }
            public string EdgeSelectionModel { get; set; }
            public string MtcGapToPriority { get; set; }
            public string MtcRepairOwner { get; set; }
            public string ExpectedMoveBps { get; set; }
            public string TotalCostBps { get; set; }
            public string MtcTier { get; set; }
            public string ThinTradeVerdict { get; set; }
            public string CostBlockerComponent { get; set; }
            public string CostRepairAction { get; set; }
            public string MakerPossible { get; set; }
            public string MakerRepairAllowed { get; set; }
            public string MakerRepairBlocker { get; set; }
            public string MakerVsTakerVerdict { get; set; }
            public string CurrentHorizon { get; set; }
            public string MutatedHorizon { get; set; }
            public string CurrentMtc { get; set; }
            public string MutatedMtc { get; set; }
            public string HorizonMutationResult { get; set; }
            public string LowCostSymbolRank { get; set; }
            public string LiquidityRank { get; set; }
            public string SpreadRank { get; set; }
            public string SlippageRank { get; set; }
            public string Top10ByMtc { get; set; }
            public string Top10ByProfitVelocity { get; set; }
            public string Top10ByFullyLoadedNet { get; set; }
            public string Top10LowestCost { get; set; }
            public string Top10ClosestToEdge { get; set; }
            public string Top10LowestRisk { get; set; }
            public string Top10BestGrowth { get; set; }
            public string BestByHorizon { get; set; }
            public string BestBySide { get; set; }
            public string BestOverallEdge { get; set; }
            public string FullMarketSelectorState { get; set; }
            public string MarketCostDeadProof { get; set; }
            public string MultiEdgePoolState { get; set; }
            public string MultiEdgePoolCandidates { get; set; }
            public string MultiEdgePoolBest { get; set; }
            public string MultiEdgePoolTopCandidates { get; set; }
            public string MultiEdgePoolTopEdge { get; set; }
            public string MultiEdgePoolTopOosEligibleEdge { get; set; }
            public string MultiEdgePoolTopOosPassEdge { get; set; }
            public string MultiEdgePoolBestLong { get; set; }
            public string MultiEdgePoolBestShort { get; set; }
            public string MultiEdgePoolBlockedByOos { get; set; }
            public string MultiEdgePoolBlockedByCost { get; set; }
            public string MultiEdgePoolBlockedByExecution { get; set; }
            public string MultiEdgePoolBlockedByDecay { get; set; }
            public string MultiEdgePoolBlockedBySizing { get; set; }
            public string MultiEdgePoolCooldownFamilyCount { get; set; }
            public string MultiEdgePoolFailedFamilyCount { get; set; }
            public string MultiEdgePoolRotationTarget { get; set; }
            public string PriceFeedVerdict { get; set; }
            public string PriceFeedBlocker { get; set; }
            public string SizingVerdict { get; set; }
            public string SizingExactBlocker { get; set; }
            public string TradabilityStatus { get; set; }
            public string RiskScore { get; set; }
            public string ConfidenceScore { get; set; }
            public string ProofScore { get; set; }
            public string RecommendedPositionSize { get; set; }
            public string RecommendedPositionSizeUsd { get; set; }
            public string RecommendedPositionSizeRaw { get; set; }
            public string AllocationScore { get; set; }
            public string RecommendedLeverage { get; set; }
            public string SizeReason { get; set; }
            public string LeverageReason { get; set; }
            public string DynamicSchedulerState { get; set; }
            public string WorkersByLane { get; set; }
            public string NextResourceShift { get; set; }
            public string ExecutionFeasible { get; set; }
            public string ExecutionFeasibilityBlocker { get; set; }
            public string CombinedGatePassProbability { get; set; }
            public string OosSubtype { get; set; }
            public string OosStatus { get; set; }
            public string RequiredMoreDataIfLimited { get; set; }
            public string OosHistoricalSamples { get; set; }
            public string OosTrainSamples { get; set; }
            public string OosValidationSamples { get; set; }
            public string OosSamples { get; set; }
            public string OosRecentSamples { get; set; }
            public string OosRegimeSamples { get; set; }
            public string OosDataReady { get; set; }
            public string OosEtaCycles { get; set; }
            public string OosExactMissingReason { get; set; }
            public string OosFinality { get; set; }
            public string OosFailureReason { get; set; }
            public string OosFamilyCooldownStatus { get; set; }
            public string NextOosAction { get; set; }
            public string SideCourtVerdict { get; set; }
            public string LongOosScore { get; set; }
            public string ShortOosScore { get; set; }
            public string NoTradeScore { get; set; }
            public string LongStability { get; set; }
            public string ShortStability { get; set; }
            public string SideFlipCount { get; set; }
            public string SideConfidence { get; set; }
            public string BestStableSide { get; set; }
            public string BestStableHorizon { get; set; }
            public string SideInstabilityReason { get; set; }
            public string NextSideAction { get; set; }
            public string OosRescuePossible { get; set; }
            public string OosRescueAction { get; set; }
            public string OosRescueVerdict { get; set; }
            public string PriorityCandidate { get; set; }
            public string EliteCandidate { get; set; }
            public string BestDirectionalCandidate { get; set; }
            public string BestLongCandidate { get; set; }
            public string BestShortCandidate { get; set; }
            public string DirectionalRepairCourt { get; set; }
            public string BestRepairAction { get; set; }
            public string NextDirectionalTarget { get; set; }
            public long ExecutionSessionAgeSec { get; set; }
            public string ExecutionSessionWriterOwner { get; set; }
            public string ExecutionSessionWriterService { get; set; }
            public int ExecutionSessionWriterPid { get; set; }
            public string ExecutionSessionRefreshVerdict { get; set; }
            public string ExecutionSessionRefreshBlocker { get; set; }
            public string ExecutionSessionTraceLastMarker { get; set; }
            public string ExecutionSessionLastWriteUtc { get; set; }
        }

        private sealed class TelegramTruthView
        {
            public string tg_health_state { get; set; }
            public string tg_exact_owner { get; set; }
            public string tg_next_action { get; set; }
            public string tg_last_error { get; set; }
            public string LastObservedOwner { get; set; }
            public string LastDeliveredOwner { get; set; }
            public string TgCurrentCachedTruthPreview { get; set; }
            public string TgLastDeliveredCurrentness { get; set; }
            public string TelegramHealthState { get; set; }
            public string TelegramExactOwner { get; set; }
            public string TelegramNextAction { get; set; }
            public string TelegramLastError { get; set; }
        }

        public MachineTruthService(JsonFileStore store)
        {
            this.store = store;
        }

        public MachineSnapshot Publish(
            CanonicalPaths paths,
            SurfaceState lawfulState,
            SurfaceState nextAction,
            DiscoveryState discovery,
            IList<BranchCandidate> factoryCandidates,
            IList<BranchCandidate> courtCandidates,
            TierState tierState,
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            ServiceState serviceState,
            FirewallState firewallState,
            AuditSummary auditSummary,
            FeedbackSnapshot feedback,
            DominationStatus dominationStatus,
            RebuiltTrustStatus rebuiltTrustStatus,
            AutonomyStatus autonomyStatus,
            MonetizationStatus monetizationStatus,
            PublishResult publishResult,
            string healthReport)
        {
            var validationSummary = this.store.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "validation_summary.json"), new ValidationSummary());
            nextAction = AlignNextActionWith(paths, nextAction);
            var effectiveLawfulState = rebuiltTrustStatus != null && rebuiltTrustStatus.LiveMoneyPrinterFinality != null && !string.IsNullOrWhiteSpace(rebuiltTrustStatus.LiveMoneyPrinterFinality.LawfulState)
                ? new SurfaceState
                {
                    Value = rebuiltTrustStatus.LiveMoneyPrinterFinality.LawfulState,
                    Summary = rebuiltTrustStatus.LiveMoneyPrinterFinality.Summary
                }
                : lawfulState;
            if (dominationStatus != null)
            {
                dominationStatus.BroadValidationResult = validationSummary.Cases.Count == 0
                    ? dominationStatus.BroadValidationResult
                    : validationSummary.Passed
                        ? "Build and validation slices passed."
                        : "Build or validation slices reported failures.";
            }

            if (rebuiltTrustStatus != null)
            {
                rebuiltTrustStatus.BroadValidationResult = validationSummary.Cases.Count == 0
                    ? rebuiltTrustStatus.BroadValidationResult
                    : validationSummary.Passed
                        ? "Validation is green, but rebuilt completeness was audited beyond green."
                        : "Validation is not green, so rebuilt trust remains constrained.";
                if (rebuiltTrustStatus.PostDeletionTrust != null)
                {
                    rebuiltTrustStatus.PostDeletionTrust.CurrentLawfulState = effectiveLawfulState.Value;
                    if (ShouldAlignTrustNextAction(rebuiltTrustStatus.PostDeletionTrust.Verdict))
                    {
                        rebuiltTrustStatus.PostDeletionTrust.NextAction = nextAction.Value;
                    }
                }

                rebuiltTrustStatus.FinalClosure = BuildFinalClosure(rebuiltTrustStatus, effectiveLawfulState, nextAction);
                rebuiltTrustStatus.FinalCoherenceClassification = rebuiltTrustStatus.FinalClosure.Classification;
            }

            var machineVerdict = ComputeMachineVerdict(rebuiltTrustStatus, dominationStatus, ownerVerdict, capitalVerdict, firewallState, serviceState, auditSummary, autonomyStatus, publishResult);
            if (autonomyStatus != null)
            {
                autonomyStatus.MachineVerdict = machineVerdict;
                autonomyStatus.NextAction = nextAction == null ? autonomyStatus.NextAction : nextAction.Value;
            }

            var snapshot = new MachineSnapshot
            {
                LawfulState = effectiveLawfulState,
                NextAction = nextAction,
                OwnerVerdict = ownerVerdict,
                TierState = tierState,
                ServiceState = serviceState,
                FirewallState = firewallState,
                AuditSummary = auditSummary,
                CapitalVerdict = capitalVerdict,
                ReplayMetrics = replayMetrics,
                Feedback = feedback,
                DominationStatus = dominationStatus,
                RebuiltTrustStatus = rebuiltTrustStatus,
                AutonomyStatus = autonomyStatus,
                MachineVerdict = machineVerdict,
                Violations = firewallState.Violations.Concat(auditSummary.ForbiddenRoots).Distinct().ToList()
            };
            if (paths != null)
            {
                var dtoPrimaryExecutionTruth = BuildCanonicalExecutionTruth(paths, snapshot);
                ApplyDtoPrimaryLiveSurfaces(snapshot, autonomyStatus, dtoPrimaryExecutionTruth);
                nextAction = snapshot.NextAction;
                ownerVerdict = BuildDtoPrimaryOwnerVerdict(ownerVerdict, dtoPrimaryExecutionTruth);
                snapshot.OwnerVerdict = ownerVerdict;
                capitalVerdict = BuildDtoPrimaryCapitalVerdict(capitalVerdict, dtoPrimaryExecutionTruth);
                snapshot.CapitalVerdict = capitalVerdict;
                AlignAutonomyStatusWithDtoPrimary(autonomyStatus, dtoPrimaryExecutionTruth);
                var dtoAuthoritativeBlocker = DetermineDtoPrimaryExactBlocker(DetermineExactBlocker(snapshot, rebuiltTrustStatus, autonomyStatus, publishResult), dtoPrimaryExecutionTruth);
                var dtoDiskSession = ReadExecutionSessionStateFromDisk(Path.Combine(paths.RuntimeLiveRoot, "execution_session_state.json"));
                string dtoDiskOneKernelBlocker = BuildOneKernelPrimaryBlockerFromScan(dtoDiskSession == null ? null : dtoDiskSession.CandidateScanTruth);
                string dtoDiskOneKernelNextAction = BuildOneKernelPrimaryNextActionFromScan(dtoDiskSession == null ? null : dtoDiskSession.CandidateScanTruth);
                if (!string.Equals(dtoDiskOneKernelBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && IsOneKernelPrimaryBlockerSafe(dtoPrimaryExecutionTruth))
                    dtoAuthoritativeBlocker = dtoDiskOneKernelBlocker;
                var dtoAuthoritativeNext = DetermineAuthoritativeNextAction(
                    new SurfaceState { Value = FirstNonNone(dtoDiskOneKernelNextAction, snapshot.NextAction == null ? null : snapshot.NextAction.Value) },
                    dtoAuthoritativeBlocker,
                    dtoPrimaryExecutionTruth);
                snapshot.NextAction = new SurfaceState
                {
                    Value = dtoAuthoritativeNext,
                    Summary = "Authoritative DTO/current truth projected to next_action.json."
                };
                nextAction = snapshot.NextAction;
                if (autonomyStatus != null)
                    autonomyStatus.NextAction = dtoAuthoritativeNext;
            }


            var canonicalSystemState = BuildCanonicalSystemState(paths, snapshot, rebuiltTrustStatus, autonomyStatus, publishResult, validationSummary, ComputeAnalyticsBundle(paths, machineVerdict, validationSummary, feedback));
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_STATE.json"), canonicalSystemState);
            this.store.WriteTextAsync(Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_EVENTS.jsonl"), BuildCanonicalSystemEvents(paths, snapshot, rebuiltTrustStatus, autonomyStatus, publishResult));
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_INCIDENTS.json"), BuildCanonicalSystemIncidents(paths, snapshot, rebuiltTrustStatus, autonomyStatus, publishResult));
            this.store.WriteTextAsync(Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_REPORT.md"), BuildCanonicalSystemReport(paths, snapshot, rebuiltTrustStatus, autonomyStatus, publishResult, validationSummary, ComputeAnalyticsBundle(paths, machineVerdict, validationSummary, feedback)));
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "next_action.json"), nextAction);
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "current_owner.json"), ownerVerdict);
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "current_tier_state.json"), tierState);
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "service_state.json"), serviceState);
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "firewall_state.json"), firewallState);
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "machine_verdict.json"), new SurfaceState { Value = machineVerdict, Summary = effectiveLawfulState.Summary });
            if (dominationStatus != null)
            {
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "strategic_state.json"), dominationStatus.StrategicState);
            }
            if (rebuiltTrustStatus != null)
            {
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "post_deletion_trust_state.json"), rebuiltTrustStatus.PostDeletionTrust);
            }

            if (autonomyStatus != null)
            {
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeLiveRoot, "autonomy_status.json"), autonomyStatus);
            }

            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "service_root_firewall.json"), firewallState);
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owner_court_proof.json"), ownerVerdict);
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "successor_court_proof.json"), new SurfaceState { Value = ownerVerdict.SuccessorCandidateId ?? "none", Summary = "Current successor-court surface." });
            this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "capital_gate_proof.json"), capitalVerdict);
            if (dominationStatus != null)
            {
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "whole_market_domination_contract.json"), dominationStatus.WholeMarketDomination);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owner_surface_money_truth_contract.json"), dominationStatus.OwnerSurfaceMoney);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owner_exploitation_law_contract.json"), dominationStatus.OwnerExploitationLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owner_exploitation_contract.json"), dominationStatus.OwnerExploitation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "successor_factory_industrialization_contract.json"), dominationStatus.SuccessorFactoryIndustrialization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "successor_factory_contract.json"), dominationStatus.SuccessorFactory);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "second_owner_admission_court.json"), dominationStatus.SecondOwnerCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "multi_edge_capital_legality_contract.json"), dominationStatus.MultiEdgeCapital);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "capital_empire_state_machine.json"), dominationStatus.CapitalEmpireStateMachine);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "capital_empire_admission_contract.json"), dominationStatus.CapitalEmpire);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "multi_edge_legality_contract.json"), dominationStatus.MultiEdgeLegality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "capital_ascension_contract.json"), dominationStatus.CapitalAscension);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "permanent_single_owner_law_contract.json"), dominationStatus.HardSingleOwnerLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "final_strategic_capital_contract.json"), dominationStatus.FinalStrategicCapital);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "anti_zombie_continuity_contract.json"), dominationStatus.AntiZombie);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "anti_zombie_local_maxima_contract.json"), dominationStatus.FastKill);
            }
            if (rebuiltTrustStatus != null)
            {
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rebuilt_capability_inventory_contract.json"), rebuiltTrustStatus.CapabilityInventory);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "source_runtime_convergence_contract.json"), rebuiltTrustStatus.SourceRuntimeConvergence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "source_authority_contract.json"), rebuiltTrustStatus.SourceAuthority);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "source_publish_parity_contract.json"), rebuiltTrustStatus.SourcePublishParity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "live_binary_parity_contract.json"), rebuiltTrustStatus.LiveBinaryParity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "publish_pipeline_court.json"), rebuiltTrustStatus.PublishPipeline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "service_authored_capital_truth_contract.json"), rebuiltTrustStatus.ServiceAuthoredCapitalTruth);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "stale_overwrite_death_contract.json"), rebuiltTrustStatus.StaleOverwriteDeath);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "live_money_printer_finality_contract.json"), rebuiltTrustStatus.LiveMoneyPrinterFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "final_constraint_death_contract.json"), rebuiltTrustStatus.FinalConstraintDeath);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "validation_freshness_contract.json"), rebuiltTrustStatus.ValidationFreshness);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finality_coherence_contract.json"), rebuiltTrustStatus.FinalityCoherence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "steady_state_next_action_contract.json"), rebuiltTrustStatus.SteadyStateNextAction);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "hard_single_owner_forever_contract.json"), rebuiltTrustStatus.HardSingleOwnerForever);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "no_regression_finality_contract.json"), rebuiltTrustStatus.NoRegressionFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "forever_247_operation_contract.json"), rebuiltTrustStatus.ForeverOperation247);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "live_money_printer_final_seal_contract.json"), rebuiltTrustStatus.FinalitySeal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "telegram_truth_contract.json"), rebuiltTrustStatus.TelegramTruth);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "user_facing_coherence_contract.json"), rebuiltTrustStatus.UserFacingCoherence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "proof_supremacy_contract.json"), rebuiltTrustStatus.ProofSupremacy);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "forever_audit_contract.json"), rebuiltTrustStatus.ForeverAudit);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "anti_regression_contract.json"), rebuiltTrustStatus.AntiRegression);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "operator_dominion_contract.json"), rebuiltTrustStatus.OperatorDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "long_run_self_rule_contract.json"), rebuiltTrustStatus.LongRunSelfRule);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "total_system_contract.json"), rebuiltTrustStatus.TotalSystem);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "master_baseline_contract.json"), rebuiltTrustStatus.MasterBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "secret_vault_final_contract.json"), rebuiltTrustStatus.SecretVaultFinal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "binance_readiness_final_contract.json"), rebuiltTrustStatus.BinanceReadinessFinal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "telegram_readiness_final_contract.json"), rebuiltTrustStatus.TelegramReadinessFinal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "deployment_closure_final_contract.json"), rebuiltTrustStatus.DeploymentClosureFinal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "next_action_unity_contract.json"), rebuiltTrustStatus.NextActionUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owner_monetization_reality_contract.json"), rebuiltTrustStatus.OwnerMonetizationReality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "proof_audit_dominion_final_contract.json"), rebuiltTrustStatus.ProofAuditDominionFinal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "forever_law_final_contract.json"), rebuiltTrustStatus.ForeverLawFinal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "total_system_final_court_contract.json"), rebuiltTrustStatus.TotalSystemVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "master_final_baseline_contract.json"), rebuiltTrustStatus.MasterFinalBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "secret_vault_realization_contract.json"), rebuiltTrustStatus.SecretVaultRealization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "binance_testnet_contract.json"), rebuiltTrustStatus.BinanceTestnet);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "telegram_delivery_contract.json"), rebuiltTrustStatus.TelegramDelivery);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "deployment_body_contract.json"), rebuiltTrustStatus.DeploymentBody);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "routing_law_contract.json"), rebuiltTrustStatus.RoutingLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "testnet_execution_contract.json"), rebuiltTrustStatus.TestnetExecution);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "monetization_external_contract.json"), rebuiltTrustStatus.MonetizationExternal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "final_master_truth_contract.json"), rebuiltTrustStatus.FinalMasterTruth);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "execution_baseline_contract.json"), rebuiltTrustStatus.ExecutionBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scm_cutover_contract.json"), rebuiltTrustStatus.ScmCutover);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "live_body_convergence_contract.json"), rebuiltTrustStatus.LiveBodyConvergence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "service_topology_closure_contract.json"), rebuiltTrustStatus.ServiceTopologyClosure);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "binance_testnet_execution_contract.json"), rebuiltTrustStatus.BinanceTestnetExecution);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "telegram_delivery_real_contract.json"), rebuiltTrustStatus.TelegramDeliveryReal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "external_owner_monetization_contract.json"), rebuiltTrustStatus.ExternalOwnerMonetization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "total_system_ascension_contract.json"), rebuiltTrustStatus.TotalSystemAscension);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "final_end_to_end_contract.json"), rebuiltTrustStatus.FinalEndToEnd);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "execution_master_baseline_contract.json"), rebuiltTrustStatus.ExecutionMasterBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "external_secret_final_contract.json"), rebuiltTrustStatus.ExternalSecretFinal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "post_testnet_truth_contract.json"), rebuiltTrustStatus.PostTestnetTruth);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "portfolio_ascension_contract.json"), rebuiltTrustStatus.PortfolioAscension);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "second_owner_multi_edge_final_contract.json"), rebuiltTrustStatus.SecondOwnerMultiEdgeFinal);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "forever_law_max_contract.json"), rebuiltTrustStatus.ForeverLawMax);
                // omega_* (11 files) removed 2026-07-24, same audit pass as tenoten_/univasc_ below: zero
                // readers anywhere (product/source, product/tests) AND absent from the proofs-root prune
                // allowlist -- write-then-immediately-pruned churn.
                // tenoten_*/univasc_* (26 files) removed 2026-07-24: confirmed zero readers anywhere in the
                // codebase (product/source, product/tests, ops scripts) AND absent from
                // MaintenanceWorkflow.cs's proofs-root allowlist, so the retention sweep (Prune(), called
                // every autonomy cycle) deleted every one of these on the very next pass after this method
                // wrote them. Pure write-then-immediately-pruned churn with no reader ever seeing the
                // content -- removing the writes changes no observable behavior.
                // omegaclose_*/omegadom_* (32 files) removed 2026-07-24: same triage as tenoten_*/univasc_*
                // (see product/docs/audits/system-audit-2026-07-24.md Phase 4b) -- no phase-assertion test reads their content, only
                // ProofTests.cs.EnumerateRuntimeStateFiles (a generic snapshot/restore helper, existence-only)
                // touched them. That enumerator and the MaintenanceWorkflow.cs prune allowlist are updated in
                // the same commit to stop referencing them.
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_real_secret_finality_contract.json"), rebuiltTrustStatus.UniversalDomRealSecretFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_routing_finality_contract.json"), rebuiltTrustStatus.UniversalDomRoutingFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_live_convergence_contract.json"), rebuiltTrustStatus.UniversalDomLiveConvergence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_stable_testnet_loop_contract.json"), rebuiltTrustStatus.UniversalDomStableTestnetLoop);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_execution_quality_contract.json"), rebuiltTrustStatus.UniversalDomExecutionQuality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_owner_monetization_contract.json"), rebuiltTrustStatus.UniversalDomOwnerMonetization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_second_owner_contract.json"), rebuiltTrustStatus.UniversalDomSecondOwner);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_multi_edge_contract.json"), rebuiltTrustStatus.UniversalDomMultiEdge);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_telegram_analytics_contract.json"), rebuiltTrustStatus.UniversalDomTelegramAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_operator_dominion_contract.json"), rebuiltTrustStatus.UniversalDomOperatorDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_mainnet_ready_contract.json"), rebuiltTrustStatus.UniversalDomMainnetReady);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_forever_law_contract.json"), rebuiltTrustStatus.UniversalDomForeverLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_total_truth_unity_contract.json"), rebuiltTrustStatus.UniversalDomTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_total_court_contract.json"), rebuiltTrustStatus.UniversalDomVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "universaldom_final_omega_freeze_contract.json"), rebuiltTrustStatus.UniversalDomFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_baseline_contract.json"), rebuiltTrustStatus.FinalMasterBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_real_secret_finality_contract.json"), rebuiltTrustStatus.FinalMasterRealSecretFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_routing_finality_contract.json"), rebuiltTrustStatus.FinalMasterRoutingFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_live_convergence_contract.json"), rebuiltTrustStatus.FinalMasterLiveConvergence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_stable_testnet_loop_contract.json"), rebuiltTrustStatus.FinalMasterStableTestnetLoop);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_execution_quality_contract.json"), rebuiltTrustStatus.FinalMasterExecutionQuality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_owner_monetization_contract.json"), rebuiltTrustStatus.FinalMasterOwnerMonetization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_second_owner_contract.json"), rebuiltTrustStatus.FinalMasterSecondOwner);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_multi_edge_contract.json"), rebuiltTrustStatus.FinalMasterMultiEdge);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_telegram_analytics_contract.json"), rebuiltTrustStatus.FinalMasterTelegramAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_operator_dominion_contract.json"), rebuiltTrustStatus.FinalMasterOperatorDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_mainnet_ready_contract.json"), rebuiltTrustStatus.FinalMasterMainnetReady);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_forever_law_contract.json"), rebuiltTrustStatus.FinalMasterForeverLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_total_truth_unity_contract.json"), rebuiltTrustStatus.FinalMasterTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_total_court_contract.json"), rebuiltTrustStatus.FinalMasterVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalmaster_final_omega_freeze_contract.json"), rebuiltTrustStatus.FinalMasterFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_baseline_contract.json"), rebuiltTrustStatus.PracticalMasterBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_real_secret_finality_contract.json"), rebuiltTrustStatus.PracticalMasterRealSecretFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_routing_finality_contract.json"), rebuiltTrustStatus.PracticalMasterRoutingFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_live_convergence_contract.json"), rebuiltTrustStatus.PracticalMasterLiveConvergence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_stable_testnet_loop_contract.json"), rebuiltTrustStatus.PracticalMasterStableTestnetLoop);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_execution_quality_contract.json"), rebuiltTrustStatus.PracticalMasterExecutionQuality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_owner_monetization_contract.json"), rebuiltTrustStatus.PracticalMasterOwnerMonetization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_second_owner_contract.json"), rebuiltTrustStatus.PracticalMasterSecondOwner);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_multi_edge_contract.json"), rebuiltTrustStatus.PracticalMasterMultiEdge);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_telegram_analytics_contract.json"), rebuiltTrustStatus.PracticalMasterTelegramAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_operator_dominion_contract.json"), rebuiltTrustStatus.PracticalMasterOperatorDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_mainnet_ready_contract.json"), rebuiltTrustStatus.PracticalMasterMainnetReady);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_forever_law_contract.json"), rebuiltTrustStatus.PracticalMasterForeverLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_total_truth_unity_contract.json"), rebuiltTrustStatus.PracticalMasterTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_total_court_contract.json"), rebuiltTrustStatus.PracticalMasterVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "practicalmaster_final_omega_freeze_contract.json"), rebuiltTrustStatus.PracticalMasterFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_baseline_contract.json"), rebuiltTrustStatus.ExternalUnlockBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_real_secret_finality_contract.json"), rebuiltTrustStatus.ExternalUnlockRealSecretFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_routing_finality_contract.json"), rebuiltTrustStatus.ExternalUnlockRoutingFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_live_convergence_contract.json"), rebuiltTrustStatus.ExternalUnlockLiveConvergence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_stable_testnet_loop_contract.json"), rebuiltTrustStatus.ExternalUnlockStableTestnetLoop);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_execution_quality_contract.json"), rebuiltTrustStatus.ExternalUnlockExecutionQuality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_owner_monetization_contract.json"), rebuiltTrustStatus.ExternalUnlockOwnerMonetization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_second_owner_contract.json"), rebuiltTrustStatus.ExternalUnlockSecondOwner);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_multi_edge_contract.json"), rebuiltTrustStatus.ExternalUnlockMultiEdge);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_telegram_analytics_contract.json"), rebuiltTrustStatus.ExternalUnlockTelegramAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_operator_dominion_contract.json"), rebuiltTrustStatus.ExternalUnlockOperatorDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_mainnet_ready_contract.json"), rebuiltTrustStatus.ExternalUnlockMainnetReady);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_forever_law_contract.json"), rebuiltTrustStatus.ExternalUnlockForeverLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_total_truth_unity_contract.json"), rebuiltTrustStatus.ExternalUnlockTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_total_court_contract.json"), rebuiltTrustStatus.ExternalUnlockVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalunlock_final_omega_freeze_contract.json"), rebuiltTrustStatus.ExternalUnlockFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_baseline_contract.json"), rebuiltTrustStatus.LastGateMasterBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_real_secret_finality_contract.json"), rebuiltTrustStatus.LastGateMasterRealSecretFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_routing_finality_contract.json"), rebuiltTrustStatus.LastGateMasterRoutingFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_live_convergence_contract.json"), rebuiltTrustStatus.LastGateMasterLiveConvergence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_stable_testnet_loop_contract.json"), rebuiltTrustStatus.LastGateMasterStableTestnetLoop);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_execution_quality_contract.json"), rebuiltTrustStatus.LastGateMasterExecutionQuality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_owner_monetization_contract.json"), rebuiltTrustStatus.LastGateMasterOwnerMonetization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_second_owner_contract.json"), rebuiltTrustStatus.LastGateMasterSecondOwner);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_multi_edge_contract.json"), rebuiltTrustStatus.LastGateMasterMultiEdge);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_telegram_analytics_contract.json"), rebuiltTrustStatus.LastGateMasterTelegramAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_operator_dominion_contract.json"), rebuiltTrustStatus.LastGateMasterOperatorDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_mainnet_ready_contract.json"), rebuiltTrustStatus.LastGateMasterMainnetReady);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_forever_law_contract.json"), rebuiltTrustStatus.LastGateMasterForeverLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_total_truth_unity_contract.json"), rebuiltTrustStatus.LastGateMasterTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_total_court_contract.json"), rebuiltTrustStatus.LastGateMasterVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "lastgatemaster_final_omega_freeze_contract.json"), rebuiltTrustStatus.LastGateMasterFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_baseline_contract.json"), rebuiltTrustStatus.CourtMachineMasterBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_scm_ownership_contract.json"), rebuiltTrustStatus.CourtMachineMasterScmOwnership);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_service_topology_contract.json"), rebuiltTrustStatus.CourtMachineMasterServiceTopology);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_live_convergence_contract.json"), rebuiltTrustStatus.CourtMachineMasterLiveConvergence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_elevation_eradication_contract.json"), rebuiltTrustStatus.CourtMachineMasterElevationEradication);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_stable_testnet_loop_contract.json"), rebuiltTrustStatus.CourtMachineMasterStableTestnetLoop);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_real_secret_finality_contract.json"), rebuiltTrustStatus.CourtMachineMasterRealSecretFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_routing_finality_contract.json"), rebuiltTrustStatus.CourtMachineMasterRoutingFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_execution_quality_contract.json"), rebuiltTrustStatus.CourtMachineMasterExecutionQuality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_telegram_analytics_contract.json"), rebuiltTrustStatus.CourtMachineMasterTelegramAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_operator_dominion_contract.json"), rebuiltTrustStatus.CourtMachineMasterOperatorDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_mainnet_ready_contract.json"), rebuiltTrustStatus.CourtMachineMasterMainnetReady);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_forever_law_contract.json"), rebuiltTrustStatus.CourtMachineMasterForeverLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_total_truth_unity_contract.json"), rebuiltTrustStatus.CourtMachineMasterTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_second_owner_contract.json"), rebuiltTrustStatus.CourtMachineMasterSecondOwner);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_multi_edge_contract.json"), rebuiltTrustStatus.CourtMachineMasterMultiEdge);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_total_court_contract.json"), rebuiltTrustStatus.CourtMachineMasterVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "scmdominion_final_omega_freeze_contract.json"), rebuiltTrustStatus.CourtMachineMasterFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_baseline_contract.json"), rebuiltTrustStatus.ExternalAscensionBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_real_secret_finality_contract.json"), rebuiltTrustStatus.ExternalAscensionRealSecretFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_routing_finality_contract.json"), rebuiltTrustStatus.ExternalAscensionRoutingFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_execution_quality_contract.json"), rebuiltTrustStatus.ExternalAscensionExecutionQuality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_telegram_analytics_contract.json"), rebuiltTrustStatus.ExternalAscensionTelegramAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_operator_dominion_contract.json"), rebuiltTrustStatus.ExternalAscensionOperatorDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_second_owner_contract.json"), rebuiltTrustStatus.ExternalAscensionSecondOwner);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_multi_edge_capital_contract.json"), rebuiltTrustStatus.ExternalAscensionMultiEdgeCapital);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_mainnet_ready_contract.json"), rebuiltTrustStatus.ExternalAscensionMainnetReady);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_forever_law_contract.json"), rebuiltTrustStatus.ExternalAscensionForeverLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_total_truth_unity_contract.json"), rebuiltTrustStatus.ExternalAscensionTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_total_court_contract.json"), rebuiltTrustStatus.ExternalAscensionVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "externalascension_final_omega_freeze_contract.json"), rebuiltTrustStatus.ExternalAscensionFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_baseline_contract.json"), rebuiltTrustStatus.RealWorldAscensionBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_real_secret_finality_contract.json"), rebuiltTrustStatus.RealWorldAscensionRealSecretFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_routing_finality_contract.json"), rebuiltTrustStatus.RealWorldAscensionRoutingFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_execution_quality_contract.json"), rebuiltTrustStatus.RealWorldAscensionExecutionQuality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_telegram_analytics_contract.json"), rebuiltTrustStatus.RealWorldAscensionTelegramAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_operator_dominion_contract.json"), rebuiltTrustStatus.RealWorldAscensionOperatorDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_second_owner_contract.json"), rebuiltTrustStatus.RealWorldAscensionSecondOwner);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_multi_edge_capital_contract.json"), rebuiltTrustStatus.RealWorldAscensionMultiEdgeCapital);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_mainnet_ready_contract.json"), rebuiltTrustStatus.RealWorldAscensionMainnetReady);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_forever_law_contract.json"), rebuiltTrustStatus.RealWorldAscensionForeverLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_total_truth_unity_contract.json"), rebuiltTrustStatus.RealWorldAscensionTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_total_court_contract.json"), rebuiltTrustStatus.RealWorldAscensionVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "realworldascension_final_omega_freeze_contract.json"), rebuiltTrustStatus.RealWorldAscensionFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_total_baseline_contract.json"), rebuiltTrustStatus.CompletionCensusMasterBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_repository_shape_contract.json"), rebuiltTrustStatus.CompletionCensusMasterRepositoryShapeCensus);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_subsystem_contract.json"), rebuiltTrustStatus.CompletionCensusMasterSubsystemCensus);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_coin_symbol_contract.json"), rebuiltTrustStatus.CompletionCensusMasterCoinSymbolCensus);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_discovery_edge_contract.json"), rebuiltTrustStatus.CompletionCensusMasterDiscoveryEdgeCensus);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_external_reality_contract.json"), rebuiltTrustStatus.CompletionCensusMasterExternalRealityCensus);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_operator_experience_contract.json"), rebuiltTrustStatus.CompletionCensusMasterOperatorExperienceCensus);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_telegram_experience_contract.json"), rebuiltTrustStatus.CompletionCensusMasterTelegramExperienceCensus);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_court_law_contract.json"), rebuiltTrustStatus.CompletionCensusMasterCourtLawCensus);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_ideal_model_contract.json"), rebuiltTrustStatus.CompletionCensusMasterIdealModel);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_gap_map_contract.json"), rebuiltTrustStatus.CompletionCensusMasterGapMap);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_completion_action_contract.json"), rebuiltTrustStatus.CompletionCensusMasterCompletionAction);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_final_total_court_contract.json"), rebuiltTrustStatus.CompletionCensusMasterFinalTotalCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "groundtruthcensus_final_omega_freeze_contract.json"), rebuiltTrustStatus.CompletionCensusMasterFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalownerunlock_baseline_contract.json"), rebuiltTrustStatus.OwnerUnlockBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalownerunlock_real_secret_finality_contract.json"), rebuiltTrustStatus.OwnerUnlockRealSecretFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalownerunlock_real_routing_finality_contract.json"), rebuiltTrustStatus.OwnerUnlockRealRoutingFinality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "finalownerunlock_real_binance_execution_contract.json"), rebuiltTrustStatus.OwnerUnlockRealBinanceExecution);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_owner_material_state_contract.json"), rebuiltTrustStatus.OwnerActivationOwnerMaterialState);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_owner_material_validation_contract.json"), rebuiltTrustStatus.OwnerActivationOwnerMaterialValidation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_activation_ready_contract.json"), rebuiltTrustStatus.OwnerActivationActivationReady);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_real_binance_activation_contract.json"), rebuiltTrustStatus.OwnerActivationRealBinanceActivation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_real_telegram_activation_contract.json"), rebuiltTrustStatus.OwnerActivationRealTelegramActivation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_real_route_activation_contract.json"), rebuiltTrustStatus.OwnerActivationRealRouteActivation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_execution_quality_final_court_contract.json"), rebuiltTrustStatus.OwnerActivationExecutionQualityVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_second_owner_final_court_contract.json"), rebuiltTrustStatus.OwnerActivationSecondOwnerVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_multi_edge_final_court_contract.json"), rebuiltTrustStatus.OwnerActivationMultiEdgeVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_mainnet_ready_final_court_contract.json"), rebuiltTrustStatus.OwnerActivationMainnetReadyVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_total_truth_unity_final_court_contract.json"), rebuiltTrustStatus.OwnerActivationTotalTruthUnityVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_total_ten_out_of_ten_final_court_contract.json"), rebuiltTrustStatus.OwnerActivationTotalAllCriteriaVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owneractivation_final_omega_freeze_contract.json"), rebuiltTrustStatus.OwnerActivationFinalOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_baseline_refreeze_contract.json"), rebuiltTrustStatus.BurnInPromotionBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_live_activation_stability_contract.json"), rebuiltTrustStatus.BurnInPromotionLiveActivationStability);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_real_binance_burn_in_contract.json"), rebuiltTrustStatus.BurnInPromotionRealBinanceBurnIn);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_real_telegram_persistence_contract.json"), rebuiltTrustStatus.BurnInPromotionRealTelegramPersistence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_operator_live_dominion_contract.json"), rebuiltTrustStatus.BurnInPromotionOperatorLiveDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_execution_quality_final_court_contract.json"), rebuiltTrustStatus.BurnInPromotionExecutionQualityVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_second_owner_final_court_contract.json"), rebuiltTrustStatus.BurnInPromotionSecondOwnerVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_multi_edge_capital_final_court_contract.json"), rebuiltTrustStatus.BurnInPromotionMultiEdgeCapitalVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_mainnet_promotion_final_court_contract.json"), rebuiltTrustStatus.BurnInPromotionMainnetPromotionVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_forever_law_preservation_contract.json"), rebuiltTrustStatus.BurnInPromotionForeverLawPreservation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_total_truth_unity_final_court_contract.json"), rebuiltTrustStatus.BurnInPromotionTotalTruthUnityVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_total_ten_out_of_ten_final_court_contract.json"), rebuiltTrustStatus.BurnInPromotionTotalAllCriteriaVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "liveburnin_final_absolute_freeze_contract.json"), rebuiltTrustStatus.BurnInPromotionFinalAbsoluteFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_baseline_refreeze_contract.json"), rebuiltTrustStatus.First24HSovereignRunBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_orchestration_contract.json"), rebuiltTrustStatus.First24HSovereignRunOrchestration);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_binance_sovereign_stability_contract.json"), rebuiltTrustStatus.First24HSovereignRunBinanceSovereignStability);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_telegram_continuity_contract.json"), rebuiltTrustStatus.First24HSovereignRunTelegramContinuity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_operator_sovereign_dominion_contract.json"), rebuiltTrustStatus.First24HSovereignRunOperatorSovereignDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_execution_quality_sovereign_court_contract.json"), rebuiltTrustStatus.First24HSovereignRunExecutionQualitySovereignCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_second_owner_rejudgment_contract.json"), rebuiltTrustStatus.First24HSovereignRunSecondOwnerRecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_multi_edge_rejudgment_contract.json"), rebuiltTrustStatus.First24HSovereignRunMultiEdgeRecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_mainnet_promotion_rejudgment_contract.json"), rebuiltTrustStatus.First24HSovereignRunMainnetPromotionRecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_forever_law_preservation_contract.json"), rebuiltTrustStatus.First24HSovereignRunForeverLawPreservation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_total_truth_unity_final_court_contract.json"), rebuiltTrustStatus.First24HSovereignRunTotalTruthUnityVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_total_ten_out_of_ten_final_court_contract.json"), rebuiltTrustStatus.First24HSovereignRunTotalAllCriteriaVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sovereign24h_final_absolute_dominion_freeze_contract.json"), rebuiltTrustStatus.First24HSovereignRunFinalAbsoluteDominionFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_baseline_refreeze_contract.json"), rebuiltTrustStatus.SevenDayBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_orchestration_contract.json"), rebuiltTrustStatus.SevenDayOrchestration);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_binance_weekly_stability_contract.json"), rebuiltTrustStatus.SevenDayBinanceWeeklyStability);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_telegram_weekly_continuity_contract.json"), rebuiltTrustStatus.SevenDayTelegramWeeklyContinuity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_operator_weekly_dominion_contract.json"), rebuiltTrustStatus.SevenDayOperatorWeeklyDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_execution_quality_weekly_court_contract.json"), rebuiltTrustStatus.SevenDayExecutionQualityWeeklyCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_second_owner_weekly_rejudgment_contract.json"), rebuiltTrustStatus.SevenDaySecondOwnerWeeklyRecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_multi_edge_weekly_rejudgment_contract.json"), rebuiltTrustStatus.SevenDayMultiEdgeWeeklyRecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_mainnet_weekly_promotion_contract.json"), rebuiltTrustStatus.SevenDayMainnetWeeklyPromotion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_forever_law_preservation_contract.json"), rebuiltTrustStatus.SevenDayForeverLawPreservation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_total_truth_unity_weekly_court_contract.json"), rebuiltTrustStatus.SevenDayTotalTruthUnityWeeklyCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_total_ten_out_of_ten_final_court_contract.json"), rebuiltTrustStatus.SevenDayTotalAllCriteriaVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sevenday_final_weekly_absolute_dominion_freeze_contract.json"), rebuiltTrustStatus.SevenDayFinalWeeklyAbsoluteDominionFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_baseline_refreeze_contract.json"), rebuiltTrustStatus.ThirtyDayBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_orchestration_contract.json"), rebuiltTrustStatus.ThirtyDayOrchestration);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_binance_monthly_stability_contract.json"), rebuiltTrustStatus.ThirtyDayBinanceMonthlyStability);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_telegram_monthly_continuity_contract.json"), rebuiltTrustStatus.ThirtyDayTelegramMonthlyContinuity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_operator_monthly_dominion_contract.json"), rebuiltTrustStatus.ThirtyDayOperatorMonthlyDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_execution_quality_monthly_court_contract.json"), rebuiltTrustStatus.ThirtyDayExecutionQualityMonthlyCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_second_owner_monthly_rejudgment_contract.json"), rebuiltTrustStatus.ThirtyDaySecondOwnerMonthlyRecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_multi_edge_monthly_rejudgment_contract.json"), rebuiltTrustStatus.ThirtyDayMultiEdgeMonthlyRecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_fleet_governance_monthly_contract.json"), rebuiltTrustStatus.ThirtyDayFleetGovernanceMonthly);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_capital_scaling_monthly_contract.json"), rebuiltTrustStatus.ThirtyDayCapitalScalingMonthly);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_mainnet_monthly_promotion_contract.json"), rebuiltTrustStatus.ThirtyDayMainnetMonthlyPromotion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_forever_law_preservation_contract.json"), rebuiltTrustStatus.ThirtyDayForeverLawPreservation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_total_truth_unity_monthly_court_contract.json"), rebuiltTrustStatus.ThirtyDayTotalTruthUnityMonthlyCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_total_ten_out_of_ten_final_court_contract.json"), rebuiltTrustStatus.ThirtyDayTotalAllCriteriaVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "thirtyday_final_monthly_absolute_dominion_freeze_contract.json"), rebuiltTrustStatus.ThirtyDayFinalMonthlyAbsoluteDominionFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_baseline_refreeze_contract.json"), rebuiltTrustStatus.NinetyDayBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_orchestration_contract.json"), rebuiltTrustStatus.NinetyDayOrchestration);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_binance_quarterly_stability_contract.json"), rebuiltTrustStatus.NinetyDayBinanceQuarterlyStability);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_telegram_quarterly_continuity_contract.json"), rebuiltTrustStatus.NinetyDayTelegramQuarterlyContinuity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_operator_quarterly_dominion_contract.json"), rebuiltTrustStatus.NinetyDayOperatorQuarterlyDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_execution_quality_quarterly_court_contract.json"), rebuiltTrustStatus.NinetyDayExecutionQualityQuarterlyCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_second_owner_quarterly_rejudgment_contract.json"), rebuiltTrustStatus.NinetyDaySecondOwnerQuarterlyRecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_multi_edge_quarterly_rejudgment_contract.json"), rebuiltTrustStatus.NinetyDayMultiEdgeQuarterlyRecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_fleet_governance_quarterly_contract.json"), rebuiltTrustStatus.NinetyDayFleetGovernanceQuarterly);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_capital_scaling_quarterly_contract.json"), rebuiltTrustStatus.NinetyDayCapitalScalingQuarterly);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_self_governance_quarterly_contract.json"), rebuiltTrustStatus.NinetyDaySelfGovernanceQuarterly);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_mainnet_quarterly_promotion_contract.json"), rebuiltTrustStatus.NinetyDayMainnetQuarterlyPromotion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_forever_law_preservation_contract.json"), rebuiltTrustStatus.NinetyDayForeverLawPreservation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_total_truth_unity_quarterly_court_contract.json"), rebuiltTrustStatus.NinetyDayTotalTruthUnityQuarterlyCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_total_ten_out_of_ten_final_court_contract.json"), rebuiltTrustStatus.NinetyDayTotalAllCriteriaVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ninetyday_final_quarterly_absolute_dominion_freeze_contract.json"), rebuiltTrustStatus.NinetyDayFinalQuarterlyAbsoluteDominionFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_baseline_refreeze_contract.json"), rebuiltTrustStatus.RealityCorrectedBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_reality_overlay_full_max_contract.json"), rebuiltTrustStatus.RealityOverlayFullMax);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_owner_material_state_full_max_contract.json"), rebuiltTrustStatus.OwnerMaterialStateFullMax);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_owner_material_validation_full_max_contract.json"), rebuiltTrustStatus.OwnerMaterialValidationFullMax);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_real_24h_timer_run_orchestration_contract.json"), rebuiltTrustStatus.Real24HTimerRunOrchestrationFullMax);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_real_binance_execution_full_max_contract.json"), rebuiltTrustStatus.RealBinanceExecutionFullMax);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_real_telegram_live_full_max_contract.json"), rebuiltTrustStatus.RealTelegramLiveFullMax);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_heartbeat_timer_proof_full_max_contract.json"), rebuiltTrustStatus.HeartbeatTimerProofFullMax);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_interruption_resume_resilience_full_max_contract.json"), rebuiltTrustStatus.InterruptionResumeResilienceFullMax);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_real_first_24h_final_court_contract.json"), rebuiltTrustStatus.RealFirst24HVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_post_24h_ideal_gap_map_contract.json"), rebuiltTrustStatus.PostTwentyFourHIdealGapMap);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rc_final_reality_corrected_omega_freeze_contract.json"), rebuiltTrustStatus.FinalRealityCorrectedOmegaFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_baseline_refreeze_contract.json"), rebuiltTrustStatus.RuntimeLadderBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_owner_onboarding_absolute_contract.json"), rebuiltTrustStatus.RuntimeLadderOwnerOnboardingAbsolute);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_owner_material_validation_contract.json"), rebuiltTrustStatus.RuntimeLadderOwnerMaterialValidation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_one_button_ladder_entrypoint_contract.json"), rebuiltTrustStatus.RuntimeLadderOneButtonEntrypoint);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_real_24h_orchestration_contract.json"), rebuiltTrustStatus.RuntimeLadderReal24HOrchestration);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_real_7d_continuation_contract.json"), rebuiltTrustStatus.RuntimeLadderReal7DContinuation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_real_30d_continuation_contract.json"), rebuiltTrustStatus.RuntimeLadderReal30DContinuation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_real_90d_continuation_contract.json"), rebuiltTrustStatus.RuntimeLadderReal90DContinuation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_long_horizon_execution_dominion_contract.json"), rebuiltTrustStatus.RuntimeLadderLongHorizonExecutionDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_long_horizon_telegram_dominion_contract.json"), rebuiltTrustStatus.RuntimeLadderLongHorizonTelegramDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_long_horizon_portfolio_capital_selfgov_contract.json"), rebuiltTrustStatus.RuntimeLadderLongHorizonPortfolioCapitalSelfGov);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_absolute_ideal_final_court_contract.json"), rebuiltTrustStatus.RuntimeLadderAbsoluteIdealVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rl_final_absolute_ideal_freeze_contract.json"), rebuiltTrustStatus.RuntimeLadderFinalAbsoluteIdealFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_baseline_refreeze_contract.json"), rebuiltTrustStatus.OperatorZeroBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_owner_onboarding_absolute_contract.json"), rebuiltTrustStatus.OperatorZeroOwnerOnboardingAbsolute);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_owner_material_validation_contract.json"), rebuiltTrustStatus.OperatorZeroOwnerMaterialValidation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_one_button_ladder_entrypoint_contract.json"), rebuiltTrustStatus.OperatorZeroOneButtonEntrypoint);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_real_24h_orchestration_contract.json"), rebuiltTrustStatus.OperatorZeroReal24HOrchestration);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_real_7d_continuation_contract.json"), rebuiltTrustStatus.OperatorZeroReal7DContinuation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_real_30d_continuation_contract.json"), rebuiltTrustStatus.OperatorZeroReal30DContinuation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_real_90d_continuation_contract.json"), rebuiltTrustStatus.OperatorZeroReal90DContinuation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_long_horizon_execution_dominion_contract.json"), rebuiltTrustStatus.OperatorZeroLongHorizonExecutionDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_long_horizon_telegram_dominion_contract.json"), rebuiltTrustStatus.OperatorZeroLongHorizonTelegramDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_long_horizon_portfolio_capital_selfgov_contract.json"), rebuiltTrustStatus.OperatorZeroLongHorizonPortfolioCapitalSelfGov);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_absolute_ideal_final_court_contract.json"), rebuiltTrustStatus.OperatorZeroAbsoluteIdealVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ro_final_absolute_ideal_freeze_contract.json"), rebuiltTrustStatus.OperatorZeroFinalAbsoluteIdealFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_total_superwave_baseline_refreeze_contract.json"), rebuiltTrustStatus.SuperwaveBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_owner_onboarding_absolute_contract.json"), rebuiltTrustStatus.SuperwaveOwnerOnboardingAbsolute);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_owner_material_validation_contract.json"), rebuiltTrustStatus.SuperwaveOwnerMaterialValidation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_discovery_intelligence_dominion_contract.json"), rebuiltTrustStatus.SuperwaveDiscoveryIntelligenceDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_execution_quality_dominion_contract.json"), rebuiltTrustStatus.SuperwaveExecutionQualityDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_telegram_final_product_contract.json"), rebuiltTrustStatus.SuperwaveTelegramFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_operator_final_product_contract.json"), rebuiltTrustStatus.SuperwaveOperatorFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_second_owner_multi_edge_law_contract.json"), rebuiltTrustStatus.SuperwaveSecondOwnerMultiEdgeLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_fleet_governance_contract.json"), rebuiltTrustStatus.SuperwaveFleetGovernance);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_capital_scaling_contract.json"), rebuiltTrustStatus.SuperwaveCapitalScaling);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_self_governance_contract.json"), rebuiltTrustStatus.SuperwaveSelfGovernance);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_total_truth_unity_contract.json"), rebuiltTrustStatus.SuperwaveTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_absolute_ideal_final_court_contract.json"), rebuiltTrustStatus.SuperwaveAbsoluteIdealVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_final_absolute_ideal_freeze_contract.json"), rebuiltTrustStatus.SuperwaveFinalAbsoluteIdealFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_total_superwave_baseline_refreeze_contract.json"), rebuiltTrustStatus.SuperwaveBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_owner_onboarding_absolute_contract.json"), rebuiltTrustStatus.SuperwaveOwnerOnboardingAbsolute);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_owner_material_validation_contract.json"), rebuiltTrustStatus.SuperwaveOwnerMaterialValidation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_discovery_intelligence_dominion_contract.json"), rebuiltTrustStatus.SuperwaveDiscoveryIntelligenceDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_execution_quality_dominion_contract.json"), rebuiltTrustStatus.SuperwaveExecutionQualityDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_telegram_final_product_contract.json"), rebuiltTrustStatus.SuperwaveTelegramFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_operator_final_product_contract.json"), rebuiltTrustStatus.SuperwaveOperatorFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_second_owner_multi_edge_law_contract.json"), rebuiltTrustStatus.SuperwaveSecondOwnerMultiEdgeLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_fleet_governance_contract.json"), rebuiltTrustStatus.SuperwaveFleetGovernance);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_capital_scaling_contract.json"), rebuiltTrustStatus.SuperwaveCapitalScaling);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_self_governance_contract.json"), rebuiltTrustStatus.SuperwaveSelfGovernance);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_total_truth_unity_contract.json"), rebuiltTrustStatus.SuperwaveTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_absolute_ideal_final_court_contract.json"), rebuiltTrustStatus.SuperwaveAbsoluteIdealVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "sw_final_absolute_ideal_freeze_contract.json"), rebuiltTrustStatus.SuperwaveFinalAbsoluteIdealFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_total_war_baseline_refreeze_contract.json"), rebuiltTrustStatus.TotalWarBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_owner_onboarding_absolute_contract.json"), rebuiltTrustStatus.TotalWarOwnerOnboardingAbsolute);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_owner_material_validation_contract.json"), rebuiltTrustStatus.TotalWarOwnerMaterialValidation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_discovery_intelligence_dominion_contract.json"), rebuiltTrustStatus.TotalWarDiscoveryIntelligenceDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_execution_quality_dominion_contract.json"), rebuiltTrustStatus.TotalWarExecutionQualityDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_telegram_final_product_contract.json"), rebuiltTrustStatus.TotalWarTelegramFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_operator_final_product_contract.json"), rebuiltTrustStatus.TotalWarOperatorFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_second_owner_multi_edge_law_contract.json"), rebuiltTrustStatus.TotalWarSecondOwnerMultiEdgeLaw);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_fleet_governance_contract.json"), rebuiltTrustStatus.TotalWarFleetGovernance);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_capital_scaling_contract.json"), rebuiltTrustStatus.TotalWarCapitalScaling);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_self_governance_contract.json"), rebuiltTrustStatus.TotalWarSelfGovernance);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_total_truth_unity_contract.json"), rebuiltTrustStatus.TotalWarTotalTruthUnity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_absolute_ideal_final_court_contract.json"), rebuiltTrustStatus.TotalWarAbsoluteIdealVerdict);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "tw_final_absolute_ideal_freeze_contract.json"), rebuiltTrustStatus.TotalWarFinalAbsoluteIdealFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_total_ultra_baseline_refreeze_contract.json"), rebuiltTrustStatus.TransparencyBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_total_current_state_transparency_contract.json"), rebuiltTrustStatus.TransparencyTotalCurrentStateTransparency);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_decision_transparency_contract.json"), rebuiltTrustStatus.TransparencyDecisionTransparency);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_discovery_edge_analytics_contract.json"), rebuiltTrustStatus.TransparencyDiscoveryEdgeAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_execution_materialization_analytics_contract.json"), rebuiltTrustStatus.TransparencyExecutionMaterializationAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_economics_money_pnl_analytics_contract.json"), rebuiltTrustStatus.TransparencyEconomicsMoneyPnlAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_portfolio_analytics_contract.json"), rebuiltTrustStatus.TransparencyPortfolioAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_capital_analytics_contract.json"), rebuiltTrustStatus.TransparencyCapitalAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_self_governance_analytics_contract.json"), rebuiltTrustStatus.TransparencySelfGovernanceAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_runtime_ladder_time_continuity_analytics_contract.json"), rebuiltTrustStatus.TransparencyRuntimeLadderTimeContinuityAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_telegram_final_product_contract.json"), rebuiltTrustStatus.TransparencyTelegramFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_operator_final_product_contract.json"), rebuiltTrustStatus.TransparencyOperatorFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_total_truth_unity_supercourt_contract.json"), rebuiltTrustStatus.TransparencyTotalTruthUnitySupercourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_absolute_ideal_supercourt_contract.json"), rebuiltTrustStatus.TransparencyAbsoluteIdealSupercourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "ut_final_absolute_freeze_contract.json"), rebuiltTrustStatus.TransparencyFinalAbsoluteFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_baseline_refreeze_contract.json"), rebuiltTrustStatus.OmniscienceBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_total_current_state_transparency_contract.json"), rebuiltTrustStatus.OmniscienceTotalCurrentStateTransparency);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_decision_transparency_contract.json"), rebuiltTrustStatus.OmniscienceDecisionTransparency);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_discovery_edge_analytics_contract.json"), rebuiltTrustStatus.OmniscienceDiscoveryEdgeAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_execution_materialization_analytics_contract.json"), rebuiltTrustStatus.OmniscienceExecutionMaterializationAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_economics_money_pnl_analytics_contract.json"), rebuiltTrustStatus.OmniscienceEconomicsMoneyPnlAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_portfolio_analytics_contract.json"), rebuiltTrustStatus.OmnisciencePortfolioAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_capital_analytics_contract.json"), rebuiltTrustStatus.OmniscienceCapitalAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_self_governance_analytics_contract.json"), rebuiltTrustStatus.OmniscienceSelfGovernanceAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_runtime_ladder_continuity_analytics_contract.json"), rebuiltTrustStatus.OmniscienceRuntimeLadderContinuityAnalytics);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_telegram_final_product_contract.json"), rebuiltTrustStatus.OmniscienceTelegramFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_operator_final_product_contract.json"), rebuiltTrustStatus.OmniscienceOperatorFinalProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_total_truth_unity_supercourt_contract.json"), rebuiltTrustStatus.OmniscienceTotalTruthUnitySupercourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_absolute_ideal_supercourt_contract.json"), rebuiltTrustStatus.OmniscienceAbsoluteIdealSupercourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "op_final_absolute_freeze_contract.json"), rebuiltTrustStatus.OmniscienceFinalAbsoluteFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_baseline_refreeze_contract.json"), rebuiltTrustStatus.FullReadinessBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_total_current_state_transparency_contract.json"), rebuiltTrustStatus.FullReadinessTotalCurrentStateTransparency);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_decision_transparency_contract.json"), rebuiltTrustStatus.FullReadinessDecisionTransparency);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_discovery_edge_panopticon_contract.json"), rebuiltTrustStatus.FullReadinessDiscoveryEdgePanopticon);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_execution_materialization_panopticon_contract.json"), rebuiltTrustStatus.FullReadinessExecutionMaterializationPanopticon);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_economic_intelligence_contract.json"), rebuiltTrustStatus.FullReadinessEconomicIntelligence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_portfolio_intelligence_contract.json"), rebuiltTrustStatus.FullReadinessPortfolioIntelligence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_capital_intelligence_contract.json"), rebuiltTrustStatus.FullReadinessCapitalIntelligence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_self_governance_intelligence_contract.json"), rebuiltTrustStatus.FullReadinessSelfGovernanceIntelligence);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_runtime_ladder_continuity_panopticon_contract.json"), rebuiltTrustStatus.FullReadinessRuntimeLadderContinuityPanopticon);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_telegram_product_dominion_contract.json"), rebuiltTrustStatus.FullReadinessTelegramProductDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_operator_product_dominion_contract.json"), rebuiltTrustStatus.FullReadinessOperatorProductDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_total_truth_unity_supercourt_contract.json"), rebuiltTrustStatus.FullReadinessTotalTruthUnitySupercourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_absolute_ideal_supercourt_contract.json"), rebuiltTrustStatus.FullReadinessAbsoluteIdealSupercourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "gd_final_absolute_freeze_contract.json"), rebuiltTrustStatus.FullReadinessFinalAbsoluteFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "omr_baseline_refreeze_contract.json"), rebuiltTrustStatus.OwnerMaterialResolutionBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "omr_binance_testnet_validation_contract.json"), rebuiltTrustStatus.OwnerMaterialResolutionBinanceTestnetValidation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "omr_telegram_bot_validation_contract.json"), rebuiltTrustStatus.OwnerMaterialResolutionTelegramBotValidation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "omr_routing_validation_contract.json"), rebuiltTrustStatus.OwnerMaterialResolutionRoutingValidation);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "omr_owner_material_canonicalization_contract.json"), rebuiltTrustStatus.OwnerMaterialResolutionOwnerMaterialCanonicalization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "omr_owner_blocker_stack_contract.json"), rebuiltTrustStatus.OwnerMaterialResolutionOwnerBlockerStack);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "omr_ladder_owner_readiness_gate_contract.json"), rebuiltTrustStatus.OwnerMaterialResolutionLadderOwnerReadinessGate);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "omr_final_owner_resolution_freeze_contract.json"), rebuiltTrustStatus.OwnerMaterialResolutionFinalOwnerResolutionFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_baseline_refreeze_contract.json"), rebuiltTrustStatus.RealLaunchBaselineRefreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_owner_launch_transition_contract.json"), rebuiltTrustStatus.RealOwnerLaunchTransition);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_launch_doctor_contract.json"), rebuiltTrustStatus.RealLaunchDoctor);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_testnet_precheck_contract.json"), rebuiltTrustStatus.RealTestnetPrecheck);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_24h_ladder_state_machine_contract.json"), rebuiltTrustStatus.Real24hLadderStateMachine);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_live_heartbeat_dominion_contract.json"), rebuiltTrustStatus.LiveHeartbeatDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_live_execution_dominion_contract.json"), rebuiltTrustStatus.LiveExecutionDominion);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_live_economic_honesty_contract.json"), rebuiltTrustStatus.LiveEconomicHonesty);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_telegram_live_product_contract.json"), rebuiltTrustStatus.TelegramLiveProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_operator_live_product_contract.json"), rebuiltTrustStatus.OperatorLiveProduct);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_interruption_recovery_contract.json"), rebuiltTrustStatus.InterruptionRecovery);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_24h_live_dominion_court_contract.json"), rebuiltTrustStatus.Real24hLiveDominionCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_final_real24h_freeze_contract.json"), rebuiltTrustStatus.FinalReal24hFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "rltl_broad_validation_contract.json"), rebuiltTrustStatus.RltlBroadValidation);
                // fre_* (15 files) removed 2026-07-24: unlike tenoten_/univasc_/omega_ above, these WERE in
                // the proofs-root prune allowlist (protected from retention), but confirmed zero readers
                // anywhere (product/source, product/tests) -- protecting content nothing ever reads is
                // pointless disk churn, not a safety mechanism. The allowlist entries are left in place so
                // any already-written copies age out naturally rather than being force-deleted here.
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_baseline_refreeze_contract.json"), rebuiltTrustStatus.FirstRealMarketSessionBaseline);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_opportunity_system_contract.json"), rebuiltTrustStatus.SessionOpportunitySystem);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_order_lifecycle_contract.json"), rebuiltTrustStatus.SessionOrderLifecycle);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_execution_governor_contract.json"), rebuiltTrustStatus.SessionExecutionGovernor);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_economics_system_contract.json"), rebuiltTrustStatus.SessionEconomicsSystem);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_money_truth_contract.json"), rebuiltTrustStatus.SessionMoneyTruthSystem);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_telegram_operations_contract.json"), rebuiltTrustStatus.SessionTelegramOperations);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_operator_operations_contract.json"), rebuiltTrustStatus.SessionOperatorOperations);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_parity_contract.json"), rebuiltTrustStatus.SessionParity);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_interruption_recovery_contract.json"), rebuiltTrustStatus.SessionInterruptionRecovery);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_contradiction_system_contract.json"), rebuiltTrustStatus.SessionContradictionSystem);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_session_closeout_system_contract.json"), rebuiltTrustStatus.SessionCloseoutSystem);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_first_real_market_session_court_contract.json"), rebuiltTrustStatus.FirstRealMarketSessionCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_post_first_session_go_no_go_governor_contract.json"), rebuiltTrustStatus.PostFirstSessionGoNoGoGovernor);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "frms_final_first_real_session_freeze_contract.json"), rebuiltTrustStatus.FinalFirstRealSessionFreeze);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "missing_layer_court.json"), rebuiltTrustStatus.MissingLayerCourt);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "false_green_rejection_court.json"), rebuiltTrustStatus.FalseGreen);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "surface_completeness_court.json"), rebuiltTrustStatus.SurfaceCompleteness);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "contract_policy_completeness_court.json"), rebuiltTrustStatus.ContractPolicyCompleteness);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "test_completeness_court.json"), rebuiltTrustStatus.TestCompleteness);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "command_completeness_court.json"), rebuiltTrustStatus.CommandCompleteness);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "post_deletion_trust_pack.json"), rebuiltTrustStatus.PostDeletionTrust);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "final_rebuild_closure_pack.json"), rebuiltTrustStatus.FinalClosure);
            }

            this.store.WriteJson(Path.Combine(paths.RuntimeDiscoveryRoot, "universe.json"), discovery.Universe);
            this.store.WriteJson(Path.Combine(paths.RuntimeDiscoveryRoot, "branch_factory_state.json"), factoryCandidates);
            this.store.WriteJson(Path.Combine(paths.RuntimeDiscoveryRoot, "candidate_queue.json"), factoryCandidates);
            this.store.WriteJson(Path.Combine(paths.RuntimeDiscoveryRoot, "predator_court.json"), courtCandidates);
            this.store.WriteJson(Path.Combine(paths.RuntimeDiscoveryRoot, "tier_list.json"), tierState);
            this.store.WriteJson(Path.Combine(paths.RuntimeDiscoveryRoot, "successor_court.json"), new SurfaceState { Value = ownerVerdict.SuccessorCandidateId ?? "none", Summary = "Successor court result." });
            this.store.WriteJson(Path.Combine(paths.RuntimeDiscoveryRoot, "owner_or_no_owner_verdict.json"), ownerVerdict);

            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_acceptance.md"), BuildAcceptanceReport(machineVerdict, effectiveLawfulState, publishResult, auditSummary, dominationStatus, autonomyStatus));
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_discovery.md"), BuildDiscoveryReport(discovery, courtCandidates, tierState));
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_owner_court.md"), BuildOwnerReport(ownerVerdict));
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_capital.md"), BuildCapitalReport(capitalVerdict, replayMetrics));
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_health.md"), healthReport);
            if (dominationStatus != null)
            {
                this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_domination.md"), BuildDominationReport(dominationStatus, effectiveLawfulState, nextAction, machineVerdict, ownerVerdict, capitalVerdict, validationSummary));
            }
            if (rebuiltTrustStatus != null)
            {
                this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_rebuild_audit.md"), BuildRebuiltAuditReport(rebuiltTrustStatus, effectiveLawfulState, nextAction, ownerVerdict, capitalVerdict, validationSummary));
                this.WriteFreArtifacts(paths, rebuiltTrustStatus, validationSummary);
                this.WriteSessionArtifacts(paths, rebuiltTrustStatus, validationSummary);
            }

            this.store.WriteText(Path.Combine(paths.RuntimeExportsRoot, "MACHINE_STATUS.md"), BuildMachineStatus(snapshot));

            if (monetizationStatus != null)
            {
                this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "owner_monetization_state.json"), monetizationStatus.OwnerMonetization);
                this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "pnl_truth.json"), monetizationStatus.LivePnl);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owner_monetization_contract.json"), monetizationStatus.OwnerMonetization);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "live_pnl_contract.json"), monetizationStatus.LivePnl);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "execution_quality_contract.json"), monetizationStatus.ExecutionQuality);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "owner_decay_contract.json"), monetizationStatus.OwnerDecay);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "damage_containment_contract.json"), monetizationStatus.DamageContainment);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "exploitation_pacing_contract.json"), monetizationStatus.ExploitationPacing);
                this.store.WriteJsonAsync(Path.Combine(paths.RuntimeProofsRoot, "money_engine_contract.json"), monetizationStatus.MoneyEngine);
                this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_monetization.md"), BuildMonetizationReport(monetizationStatus));
            }

            return snapshot;
        }

        private SurfaceState AlignNextActionWith(CanonicalPaths paths, SurfaceState nextAction)
        {
            try
            {
                if (paths == null)
                    return nextAction;
                var session = this.store.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "execution_session_state.json"), new ExecutionSessionState());
                if (session == null)
                    return nextAction;
                string status = session.SessionStatus ?? string.Empty;
                if (!string.Equals(status, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(status, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(status, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(status, "CLOSED", StringComparison.OrdinalIgnoreCase))
                {
                    string targetNext = ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "target_next_action");
                    if (!string.IsNullOrWhiteSpace(targetNext)
                        && !string.Equals(targetNext, "NONE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(targetNext, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    {
                        var targetAligned = new SurfaceState
                        {
                            Value = targetNext,
                            Summary = " funnel target and  micro gate next action reconciled from execution session truth."
                        };
                        targetAligned.Reasons.Add("micro_target=" + ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "micro_target"));
                        targetAligned.Reasons.Add("blocker=" + ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "micro_target_blocker"));
                        targetAligned.Reasons.Add("micro=" + ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "micro_blocker"));
                        return targetAligned;
                    }
                }
                bool noSurvivor = string.Equals(session.SurvivorExistsVerdict, "NO_SYMBOL_SURVIVES_CURRENT_MARKET", StringComparison.OrdinalIgnoreCase);
                bool Locked = !string.IsNullOrWhiteSpace(session.SafeProofGateBundle)
                    && session.SafeProofGateBundle.IndexOf("budget=0", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!noSurvivor || !Locked)
                    return nextAction;
                string rescueIntent = !string.IsNullOrWhiteSpace(session.RescueCourtBundle)
                    && session.RescueCourtBundle.IndexOf("count=0", StringComparison.OrdinalIgnoreCase) < 0
                    ? "RESCUE_NEAR_SURVIVOR"
                    : "HOLD_NO_TRADE_CAPITAL_PROTECTION";
                var aligned = new SurfaceState
                {
                    Value = "HOLD_FOR_ONE_EXACT_OWNER_AND_LIVE_PARITY",
                    Summary = " has no survivor and  budget is zero; hold execution while rescue court continues. intent=" + rescueIntent
                };
                aligned.Reasons.Add("=" + (session.SurvivorExistsVerdict ?? "UNKNOWN"));
                aligned.Reasons.Add("=" + (session.SafeProofGateBundle ?? "UNKNOWN"));
                aligned.Reasons.Add("blocker=" + (session.RouteProofBlocker ?? "UNKNOWN"));
                return aligned;
            }
            catch
            {
                return nextAction;
            }
        }

        private static string ExtractDelimitedValue(string text, string key)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(key))
                return "NONE";
            var parts = text.Split(new[] { ';', '|', '~' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i] == null ? string.Empty : parts[i].Trim();
                int eq = part.IndexOf('=');
                int colon = part.IndexOf(':');
                if (colon > 0 && (eq <= 0 || colon < eq))
                    eq = colon;
                if (eq <= 0)
                    continue;
                string partKey = part.Substring(0, eq).Trim();
                if (string.Equals(partKey, key, StringComparison.OrdinalIgnoreCase))
                    return part.Substring(eq + 1).Trim();
            }
            return "NONE";
        }

        private static string BuildSessionPrimaryTruth(string diskValue, string readbackValue, string fallback)
        {
            string disk = FirstNonNone(diskValue, "NONE");
            if (!IsEmptyRuntimeTruthValue(disk))
                return disk;
            string readback = FirstNonNone(readbackValue, "NONE");
            if (!IsEmptyRuntimeTruthValue(readback))
                return readback;
            return FirstNonNone(fallback, "NONE");
        }

        private static bool IsEmptyRuntimeTruthValue(string value)
        {
            string safe = FirstNonNone(value, "NONE");
            return string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NULL", StringComparison.OrdinalIgnoreCase);
        }

        private static TimeZoneInfo GetIsraelTimeZone()
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Israel Standard Time");
            }
            catch
            {
                return TimeZoneInfo.Utc;
            }
        }

        private static string ToIsraelTimeString(DateTime utc)
        {
            var israel = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), GetIsraelTimeZone());
            return israel.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture) + " Asia/Jerusalem";
        }

        private static string IsraelNowString()
        {
            return ToIsraelTimeString(DateTime.UtcNow);
        }

        private static bool IsUnresolvedActiveProofExit(ExecutionTruthDto dto, string readback)
        {
            string activeCount = FirstNonNone(dto == null || dto.MultiEdgePool == null ? null : dto.MultiEdgePool.ActiveProofCount.ToString(System.Globalization.CultureInfo.InvariantCulture), ExtractDelimitedValue(readback, "active_proof_count"), "0");
            string exit = FirstNonNone(dto == null || dto.Proof == null ? null : dto.Proof.ExitLifecycleState, dto == null || dto.ActiveOrder == null ? null : dto.ActiveOrder.ExitLifecycleState, ExtractDelimitedValue(readback, "exit_lifecycle_state"), "NONE");
            string lifecycle = FirstNonNone(dto == null || dto.Proof == null ? null : dto.Proof.ProofLifecycleHealth, ExtractDelimitedValue(readback, "proof_lifecycle_health"), "NONE");
            return !string.Equals(activeCount, "0", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(exit, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(lifecycle, "PROOF_LIFECYCLE_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase));
        }

        private static string BuildTerminalLastProofEdge(ExecutionSessionState session, string readback)
        {
            if (session == null)
                return "NONE";
            string proofVerdict = FirstNonNone(ExtractDelimitedValue(readback, "proof_verdict"), ExtractDelimitedValue(session.TradeProofBundle, "proof_verdict"), "NONE");
            bool terminal = string.Equals(FirstNonNone(ExtractDelimitedValue(readback, "proof_state"), "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(ExtractDelimitedValue(readback, "proof_hydration_state"), session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase);
            if (!terminal || string.Equals(proofVerdict, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string symbol = FirstNonNone(ExtractDelimitedValue(session.TradeProofBundle, "symbol"), session.OwnerSymbol, "UNKNOWN");
            string side = FirstNonNone(ExtractDelimitedValue(session.TradeProofBundle, "side"), session.FinalSideDecision, "UNKNOWN");
            if (string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(session.EntryClientOrderId)
                && session.EntryClientOrderId.IndexOf("long", StringComparison.OrdinalIgnoreCase) >= 0)
                side = "LONG";
            string horizon = FirstNonNone(ExtractDelimitedValue(readback, "current_horizon"), ExtractDelimitedValue(readback, "horizon"), session.ProofOwnerHorizon, Apex.Domains.DecisionKernel.ExecutionParams.GetFallbackHorizonLabel());
            return symbol + "_" + side + "_" + horizon;
        }

        private static string BuildExecutionTruthDtoTarget(ExecutionTruthDto dto)
        {
            if (dto == null || dto.ActiveCandidate == null)
                return "NONE";
            string symbol = FirstNonNone(dto.ActiveCandidate.Symbol, "NONE");
            string side = FirstNonNone(dto.ActiveCandidate.Side, "NONE");
            string horizon = FirstNonNone(dto.ActiveCandidate.Horizon, "NONE");
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return symbol + " " + side + " " + horizon;
        }

        private static bool HasCanonicalExecutionTruthDto(ExecutionTruthDto dto)
        {
            if (dto == null)
                return false;
            if (!string.IsNullOrWhiteSpace(dto.PublicBlocker) && !string.Equals(dto.PublicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(dto.PublicNextAction) && !string.Equals(dto.PublicNextAction, "NONE", StringComparison.OrdinalIgnoreCase))
                return true;
            if (dto.ActiveCandidate != null && !string.Equals(FirstNonNone(dto.ActiveCandidate.Symbol, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return true;
            if (dto.NoEdgeExplainer != null && dto.NoEdgeExplainer.CandidateCount > 0)
                return true;
            return dto.ActiveOrder != null || dto.Proof != null || dto.MainnetState != null;
        }

        private static string BuildExecutionTruthDtoBlockedCount(ExecutionTruthDto dto)
        {
            if (dto == null || dto.NoEdgeExplainer == null)
                return null;
            int count = dto.NoEdgeExplainer.BlockedByCost
                + dto.NoEdgeExplainer.BlockedByOos
                + dto.NoEdgeExplainer.BlockedByDecay
                + dto.NoEdgeExplainer.BlockedByExecution
                + dto.NoEdgeExplainer.BlockedByThin
                + dto.NoEdgeExplainer.BlockedByDataLimited
                + dto.NoEdgeExplainer.BlockedBySide
                + dto.NoEdgeExplainer.BlockedByInvalidTarget
                + dto.NoEdgeExplainer.BlockedByLegacy;
            return count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string BuildExecutionTruthDtoEdgeCount(ExecutionTruthDto dto)
        {
            if (dto == null)
                return null;
            if (dto.MultiEdgePool != null)
                return dto.MultiEdgePool.EdgeCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (dto.ActiveCandidate == null)
                return null;
            return string.Equals(dto.ActiveCandidate.PublicClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase) ? "1" : "0";
        }

        private static string BuildExecutionTruthDtoMainnetEdgeCount(ExecutionTruthDto dto)
        {
            if (dto == null || dto.MainnetState == null)
                return null;
            return string.Equals(dto.MainnetState.State, "WAIT_OWNER_ARM", StringComparison.OrdinalIgnoreCase) ? "1" : "0";
        }

        private static string BuildExecutionTruthDtoMoveToCostRequired(ExecutionTruthDto dto)
        {
            if (dto == null || dto.ActiveCandidate == null || dto.ActiveCandidate.Cost == null)
                return null;
            return dto.ActiveCandidate.Cost.MoveToCostRequired.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string FormatExecutionTruthDecimal(decimal value)
        {
            return value.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string FormatExecutionTruthRate(decimal value)
        {
            return value.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string FormatPriceTruthDecimal(decimal value)
        {
            return value.ToString("F8", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string BuildCanonicalPriceBasisLast(string executionReadback, ExecutionSessionState diskSession)
        {
            decimal anchor = BuildCanonicalOwnerPriceAnchor(executionReadback, diskSession);
            string direct = FirstSanePositivePrice(anchor,
                ExtractDelimitedValue(executionReadback, "exchange_last_price"),
                ExtractDelimitedValue(executionReadback, "last_price"),
                ExtractDelimitedValue(executionReadback, "ticker_price"),
                ExtractDelimitedValue(executionReadback, "current_price"));
            if (!string.IsNullOrWhiteSpace(direct))
                return direct;
            if (diskSession != null)
            {
                if (diskSession.BookBidPrice > 0m && diskSession.BookAskPrice > 0m)
                {
                    decimal mid = (diskSession.BookBidPrice + diskSession.BookAskPrice) / 2m;
                    if (IsSanePriceBasis(mid, anchor))
                        return FormatPriceTruthDecimal(mid);
                }
                if (diskSession.EntryReferencePrice > 0m && IsSanePriceBasis(diskSession.EntryReferencePrice, anchor))
                    return FormatPriceTruthDecimal(diskSession.EntryReferencePrice);
                if (diskSession.ExchangeMarkPrice > 0m)
                    return FormatPriceTruthDecimal(diskSession.ExchangeMarkPrice);
                if (diskSession.ProofOwnerMarkPrice > 0m)
                    return FormatPriceTruthDecimal(diskSession.ProofOwnerMarkPrice);
            }
            if (anchor > 0m)
                return FormatPriceTruthDecimal(anchor);
            return "NOT_PUBLISHED";
        }

        private static decimal BuildCanonicalOwnerPriceAnchor(string executionReadback, ExecutionSessionState diskSession)
        {
            decimal direct = ParseExecutionTruthDecimal(FirstPositivePrice(
                ExtractDelimitedValue(executionReadback, "exchange_mark_price"),
                ExtractDelimitedValue(executionReadback, "proof_owner_mark_price"),
                ExtractDelimitedValue(executionReadback, "mark_price")), 0m);
            if (direct > 0m)
                return direct;
            if (diskSession != null)
            {
                if (diskSession.ExchangeMarkPrice > 0m)
                    return diskSession.ExchangeMarkPrice;
                if (diskSession.ProofOwnerMarkPrice > 0m)
                    return diskSession.ProofOwnerMarkPrice;
                if (diskSession.ProofOwnerEntryPrice > 0m)
                    return diskSession.ProofOwnerEntryPrice;
            }
            return 0m;
        }

        private static string FirstSanePositivePrice(decimal anchor, params string[] values)
        {
            if (values == null)
                return null;
            for (int i = 0; i < values.Length; i++)
            {
                decimal parsed = ParseExecutionTruthDecimal(values[i], 0m);
                if (parsed > 0m && IsSanePriceBasis(parsed, anchor))
                    return FormatPriceTruthDecimal(parsed);
            }
            return null;
        }

        private static bool IsSanePriceBasis(decimal candidate, decimal anchor)
        {
            if (candidate <= 0m)
                return false;
            if (anchor <= 0m)
                return true;
            decimal ratio = candidate / anchor;
            return ratio >= 0.50m && ratio <= 1.50m;
        }

        private static string BuildCanonicalPriceBasisMark(string executionReadback, ExecutionSessionState diskSession)
        {
            string direct = FirstPositivePrice(
                ExtractDelimitedValue(executionReadback, "exchange_mark_price"),
                ExtractDelimitedValue(executionReadback, "proof_owner_mark_price"),
                ExtractDelimitedValue(executionReadback, "mark_price"));
            if (!string.IsNullOrWhiteSpace(direct))
                return direct;
            if (diskSession != null)
            {
                if (diskSession.ExchangeMarkPrice > 0m)
                    return FormatPriceTruthDecimal(diskSession.ExchangeMarkPrice);
                if (diskSession.ProofOwnerMarkPrice > 0m)
                    return FormatPriceTruthDecimal(diskSession.ProofOwnerMarkPrice);
                if (diskSession.BookBidPrice > 0m && diskSession.BookAskPrice > 0m)
                    return FormatPriceTruthDecimal((diskSession.BookBidPrice + diskSession.BookAskPrice) / 2m);
                if (diskSession.EntryReferencePrice > 0m)
                    return FormatPriceTruthDecimal(diskSession.EntryReferencePrice);
            }
            return "0.00000000";
        }

        private static string FirstPositivePrice(params string[] values)
        {
            if (values == null)
                return null;
            for (int i = 0; i < values.Length; i++)
            {
                decimal parsed;
                if (!string.IsNullOrWhiteSpace(values[i])
                    && decimal.TryParse(values[i].Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsed)
                    && parsed > 0m)
                    return FormatPriceTruthDecimal(parsed);
            }
            return null;
        }

        private static string FormatNonZeroExecutionTruthDecimal(decimal value)
        {
            return value == 0m ? null : FormatExecutionTruthDecimal(value);
        }

        private static string FirstPositiveExecutionTruthDecimal(params string[] values)
        {
            if (values == null)
                return null;
            for (int i = 0; i < values.Length; i++)
            {
                decimal parsed;
                if (!string.IsNullOrWhiteSpace(values[i])
                    && decimal.TryParse(values[i].Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsed)
                    && parsed > 0m)
                    return FormatExecutionTruthDecimal(parsed);
            }
            return null;
        }

        private static string BuildCanonicalProofMonitorApiMessage(string message, string owner, string apiCode, string errorClass, string monitorState)
        {
            string safeState = string.IsNullOrWhiteSpace(monitorState) ? "NONE" : monitorState;
            string safeOwner = string.IsNullOrWhiteSpace(owner) ? "EXCHANGE_ORDER_QUERY_FAILED" : owner;
            string safeCode = string.IsNullOrWhiteSpace(apiCode) ? "NONE" : apiCode;
            string safeClass = string.IsNullOrWhiteSpace(errorClass) ? "EXCHANGE_QUERY_FAILED" : errorClass;
            if (!string.Equals(safeState, "PROOF_MONITOR_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                && string.Equals(safeOwner, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(safeCode, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(safeClass, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";

            string safeMessage = FirstNonNone(message, "NONE");
            if (!string.Equals(safeMessage, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safeMessage, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return safeMessage;

            if (string.Equals(safeOwner, "EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                && string.Equals(safeCode, "-2013", StringComparison.OrdinalIgnoreCase))
                return "EXIT_ORDER_QUERY_FAILED: ORDER_NOT_FOUND -2013 stale exit order not active.";
            if (!string.Equals(safeCode, "NONE", StringComparison.OrdinalIgnoreCase))
                return safeOwner + ": " + safeClass + " " + safeCode;
            return safeOwner + ": exchange readback failed for active proof monitor.";
        }

        private static string BuildCanonicalProofMonitorRetryAfterUtc(string retryAfterUtc, string monitorState)
        {
            string safe = FirstNonNone(retryAfterUtc, "NONE");
            if (!string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (string.Equals(FirstNonNone(monitorState, "NONE"), "PROOF_MONITOR_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                return DateTime.UtcNow.AddSeconds(30).ToString("O");
            return "NONE";
        }

        private static string BuildCanonicalProofMonitorPositionSafety(string positionSafety, string monitorState, string owner, string exitLifecycle)
        {
            string safe = FirstNonNone(positionSafety, "NONE");
            if (!string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (string.Equals(FirstNonNone(monitorState, "NONE"), "PROOF_MONITOR_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                return "POSITION_SAFETY_UNKNOWN";
            if (string.Equals(FirstNonNone(exitLifecycle, "NONE"), "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(owner, "NONE"), "EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                return "POSITION_SAFETY_UNKNOWN";
            return "POSITION_FLAT_CONFIRMED";
        }

        private static string FormatExecutionTruthInt(int value)
        {
            return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static int ParseExecutionTruthInt(string value, int fallback)
        {
            int parsed;
            if (int.TryParse(FirstNonNone(value, string.Empty), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return fallback;
        }

        private static string FormatNonNegativeExecutionTruthInt(int value)
        {
            return Math.Max(0, value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string MapLegacySelfRunStateToPermanent(string state)
        {
            if (string.IsNullOrWhiteSpace(state))
                return null;
            if (state.IndexOf("MIGRATED", StringComparison.OrdinalIgnoreCase) >= 0)
                return null;
            if (state.IndexOf("BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            if (state.IndexOf("RUNNING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PERMANENT_AUTONOMY_RUNNING";
            if (state.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0 || state.IndexOf("COMPLETE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PERMANENT_AUTONOMY_READY";
            return null;
        }

        private static string SanitizePermanentAutonomyNextAction(string nextAction, string fallback)
        {
            if (string.IsNullOrWhiteSpace(nextAction))
                return fallback;
            if (nextAction.IndexOf("24H", StringComparison.OrdinalIgnoreCase) >= 0 || nextAction.IndexOf("TIMER", StringComparison.OrdinalIgnoreCase) >= 0)
                return fallback;
            return nextAction;
        }

        private static string CanonicalizeEntryRootCause(string rootCause)
        {
            string value = FirstNonNone(rootCause, "NONE");
            if (string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_QUALITY_NOT_PROVEN";
            if (value.IndexOf("|", StringComparison.Ordinal) >= 0)
                return value;

            string[] known = new string[]
            {
                "ENTRY_FAIL_SPREAD",
                "ENTRY_QUALITY_FAIL_SPREAD",
                "FILL_QUALITY_BLOCKED_FULLY_LOADED_EDGE",
                "EXPECTED_NET_AT_SUBMIT_NEGATIVE",
                "MISSING_SIGNAL_OR_FINAL_GATE_PRICE",
                "SPREAD_ABOVE_ALLOWED",
                "EXIT_ORDER_STALE_NOT_ACTIVE",
                "ENTRY_QUALITY_NOT_PROVEN"
            };
            var found = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < known.Length; i++)
            {
                int idx = value.IndexOf(known[i], StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                    found.Add(new KeyValuePair<int, string>(idx, known[i]));
            }
            if (found.Count == 0)
                return value;
            found.Sort((a, b) => a.Key.CompareTo(b.Key));
            var parts = new List<string>();
            for (int i = 0; i < found.Count; i++)
            {
                if (!parts.Contains(found[i].Value))
                    parts.Add(found[i].Value);
            }
            return string.Join("|", parts.ToArray());
        }

        private static string CanonicalizeMainnetState(string state)
        {
            string value = FirstNonNone(state, "LOCKED_NO_PROOF");
            if (string.Equals(value, "LOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "MAINNET_LOCKED", StringComparison.OrdinalIgnoreCase))
                return "LOCKED_NO_PROOF";
            return value;
        }

        private static string BuildSystemRootCause(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "ENTRY_QUALITY_NOT_PROVEN";
            if (IsManagedActiveProofSlot(executionTruth))
                return BuildManagedActiveProofRootCause(executionTruth);
            string exchangeHistoryBlocker = FirstNonNone(executionTruth.ExchangeHistoryBlocker, "NONE");
            if (IsAccountRepairEvaluationBlocker(exchangeHistoryBlocker))
                return exchangeHistoryBlocker;
            if (IsCurrentFastMakerEntryReady(executionTruth) || IsCurrentActiveMakerEntryInProgress(executionTruth))
                return "NONE";
            string root = CanonicalizeEntryRootCause(executionTruth.EntryRootCause);
            if (string.Equals(root, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(executionTruth.ProofVerdict, "NONE"), "PROOF_FAIL_ENTRY", StringComparison.OrdinalIgnoreCase))
            {
                root = "ENTRY_FAIL_SPREAD|EXPECTED_NET_AT_SUBMIT_NEGATIVE|MISSING_SIGNAL_OR_FINAL_GATE_PRICE|SPREAD_ABOVE_ALLOWED";
            }
            if (HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                && root.IndexOf("EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase) < 0)
            {
                root = "EXCHANGE_POSITIONS_NOT_RECONCILED|" + root;
            }
            if (IsAccountRepairEvaluationBlocker(exchangeHistoryBlocker)
                && root.IndexOf(exchangeHistoryBlocker, StringComparison.OrdinalIgnoreCase) < 0)
            {
                root = exchangeHistoryBlocker + "|" + root;
            }
            if (HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                && !string.Equals(exchangeHistoryBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(exchangeHistoryBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                && root.IndexOf(exchangeHistoryBlocker, StringComparison.OrdinalIgnoreCase) < 0)
            {
                root = exchangeHistoryBlocker + "|" + root;
            }
            return root;
        }

        private static string BuildManagedActiveProofRootCause(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "ACTIVE_PROOF_POSITION_OPEN";
            string blocker = FirstNonNone(
                executionTruth.PublicBlocker,
                executionTruth.PermanentAutonomyBlocker,
                executionTruth.ParallelProofBlocker,
                executionTruth.ExchangeHistoryBlocker,
                "NONE");
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return NormalizeExecutionBlocker(blocker);
            if (string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase))
                return "ACTIVE_PROOF_EXIT_ORDER_PENDING";
            return "ACTIVE_PROOF_POSITION_OPEN";
        }

        private static string BuildCanonicalExecutionMode(string rawMode, bool activeProofInProgress, bool unresolvedActiveProofExit, bool fastMakerPilotReady, string targetClass, string testnetState, string publicBlocker)
        {
            if (activeProofInProgress || unresolvedActiveProofExit)
                return "ACTIVE_PROOF";
            if (string.Equals(FirstNonNone(targetClass, "NONE"), "Testnet Edge", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(testnetState, "NONE"), "READY", StringComparison.OrdinalIgnoreCase))
                return "NORMAL_MAKER_PROOF";
            if (fastMakerPilotReady || string.Equals(FirstNonNone(targetClass, "NONE"), "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase))
                return "FAST_MAKER_PILOT";
            if (!string.Equals(FirstNonNone(publicBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return "BLOCKED";
            return FirstNonNone(rawMode, "NONE");
        }

        private static string BuildAuthoritativeCurrentOwner(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "NONE";

            if (HasPositiveCount(executionTruth.ActiveProofCount))
                return FirstNonNone(executionTruth.ProofOwnerEdgeId, executionTruth.ActiveProofEdges, executionTruth.ActiveTarget, "NONE");

            string blocker = FirstNonNone(executionTruth.PublicBlocker, executionTruth.PermanentAutonomyBlocker, "NONE");
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !HasPositiveCount(executionTruth.ReadyEdgeCount)
                && !HasPositiveCount(executionTruth.ExecutableParallelRemaining))
                return "NONE";

            return FirstNonNone(executionTruth.ActiveTarget, executionTruth.MultiEdgePoolTopEdge, "NONE");
        }

        private static bool IsManagedActiveProofSlot(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return false;
            return HasPositiveCount(executionTruth.ActiveProofCount)
                && HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                && string.Equals(FirstNonNone(executionTruth.ProofHydrationState, "NONE"), "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase))
                && FirstNonNone(executionTruth.ExchangePositionReconciliationState, "NONE").IndexOf("KNOWN_APEX_POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                && (string.Equals(FirstNonNone(executionTruth.ProofMonitorPositionSafety, "NONE"), "POSITION_SAFETY_KNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.ProofMonitorPositionSafety, "NONE"), "POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase))
                && IsKnownOwnManagedOrderSummary(
                    executionTruth.ExchangeAccountOpenOrderSummary,
                    executionTruth.ExchangeHistoryHydrationState);
        }

        private static bool IsNoOpenOrderOrKnownOwnManagedExitOrder(string openOrderSummary, string historyHydrationState)
        {
            string safeOpenOrderSummary = FirstNonNone(openOrderSummary, "NONE");
            if (string.Equals(safeOpenOrderSummary, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase))
                return true;
            return IsKnownOwnManagedExitOrderSummary(safeOpenOrderSummary, historyHydrationState);
        }

        private static bool IsKnownOwnManagedExitOrderSummary(string openOrderSummary, string historyHydrationState)
        {
            string combined = FirstNonNone(openOrderSummary, "NONE") + "|" + FirstNonNone(historyHydrationState, "NONE");
            if (combined.IndexOf("REDUCE_ONLY", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return combined.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("apxlx-", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("apxsx-", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("apxrlx-", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("apxrsx-", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("apx2lx-", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("apx2sx-", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsKnownOwnManagedOrderSummary(string openOrderSummary, string historyHydrationState)
        {
            string combined = FirstNonNone(openOrderSummary, "NONE") + "|" + FirstNonNone(historyHydrationState, "NONE");
            return IsNoOpenOrderOrKnownOwnManagedExitOrder(openOrderSummary, historyHydrationState)
                || combined.IndexOf("apex-edge-", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static int CountKnownOwnManagedEntryOrders(string openOrderSummary)
        {
            string safe = FirstNonNone(openOrderSummary, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase))
                return 0;
            int count = 0;
            string[] parts = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.IndexOf("apex-edge-", StringComparison.OrdinalIgnoreCase) >= 0
                    && part.IndexOf("REDUCE_ONLY", StringComparison.OrdinalIgnoreCase) < 0)
                    count++;
            }
            if (count == 0 && safe.IndexOf("apex-edge-", StringComparison.OrdinalIgnoreCase) >= 0)
                count = 1;
            return count;
        }

        private static int CountKnownOwnManagedExitOrders(string openOrderSummary)
        {
            string safe = FirstNonNone(openOrderSummary, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase))
                return 0;
            int count = 0;
            string[] parts = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apxlx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apxsx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apxrlx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apxrsx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apx2lx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apx2sx", StringComparison.OrdinalIgnoreCase) >= 0)
                    count++;
            }
            if (count == 0
                && (safe.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("apxlx", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("apxsx", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("apxrlx", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("apxrsx", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("apx2lx", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("apx2sx", StringComparison.OrdinalIgnoreCase) >= 0))
                count = 1;
            return count;
        }

        private static string BuildManagedParallelMonitorNext(int knownPendingEntryOrderSlots, int knownManagedExitOrderSlots, int positionSlotCount)
        {
            bool hasEntry = knownPendingEntryOrderSlots > 0;
            bool hasExitOrPosition = knownManagedExitOrderSlots > 0 || positionSlotCount > 0;
            if (hasEntry && hasExitOrPosition)
                return "MONITOR_MANAGED_ORDERS";
            if (hasEntry)
                return "MONITOR_ENTRY_ORDERS";
            if (hasExitOrPosition)
                return "MONITOR_EXIT_ORDER";
            return "MONITOR_OPEN_POSITION";
        }

        private static bool IsCurrentFastMakerEntryReady(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return false;
            return string.Equals(FirstNonNone(executionTruth.EntryQualityVerdict, "NONE"), "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(executionTruth.FastMakerPrecheckState, "NONE"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(executionTruth.FastMakerPrecheckBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && HasPositiveCount(executionTruth.ReadyEdgeCount)
                && !HasPositiveCount(executionTruth.ActiveProofCount)
                && !HasPositiveCount(executionTruth.ExchangeOpenPositionCount);
        }

        private static bool IsCurrentActiveMakerEntryInProgress(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return false;
            if (!HasPositiveCount(executionTruth.ActiveProofCount) || HasPositiveCount(executionTruth.ExchangeOpenPositionCount))
                return false;
            string root = FirstNonNone(executionTruth.EntryRootCause, "NONE");
            if (root.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            string hydration = FirstNonNone(executionTruth.ProofHydrationState, "NONE");
            string exit = FirstNonNone(executionTruth.ExitLifecycleState, "NONE");
            return string.Equals(hydration, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsCurrentFastMakerEntryReady(string executionReadback, string readyCount)
        {
            return string.Equals(ExtractDelimitedValue(executionReadback, "entry_quality_verdict"), "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase)
                && string.Equals(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_state"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_blocker"), "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && HasPositiveCount(readyCount)
                && !HasPositiveCount(ExtractDelimitedValue(executionReadback, "active_proof_count"))
                && !HasPositiveCount(ExtractDelimitedValue(executionReadback, "exchange_open_position_count"));
        }

        private static string BuildCurrentEntryRootCause(string rootCause, string entryQualityVerdict, string executionReadback, string readyCount)
        {
            if (string.Equals(FirstNonNone(entryQualityVerdict, "NONE"), "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase)
                && (IsCurrentFastMakerEntryReady(executionReadback, readyCount) || HasPositiveCount(readyCount) || IsCurrentActiveMakerEntryInProgress(executionReadback)))
                return "NONE";
            return CanonicalizeEntryRootCause(rootCause);
        }

        private static bool IsCurrentActiveMakerEntryInProgress(string executionReadback)
        {
            if (!HasPositiveCount(ExtractDelimitedValue(executionReadback, "active_proof_count")))
                return false;
            string hydration = FirstNonNone(ExtractDelimitedValue(executionReadback, "proof_hydration_state"), "NONE");
            string exit = FirstNonNone(ExtractDelimitedValue(executionReadback, "exit_lifecycle_state"), "NONE");
            string root = FirstNonNone(ExtractDelimitedValue(executionReadback, "entry_root_cause"), "NONE");
            if (root.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return string.Equals(hydration, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(hydration, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildCurrentCapitalGrowthBlocker(string blocker, string executionReadback, string readyCount)
        {
            string safe = NormalizeFastMakerPilotBlocker(FirstNonNone(blocker, "NONE"), executionReadback);
            string publicBlocker = FirstNonNone(
                ExtractDelimitedValue(executionReadback, "public_blocker"),
                ExtractDelimitedValue(executionReadback, "raw_blocker"),
                ExtractDelimitedValue(executionReadback, "parallel_proof_blocker"),
                "NONE");
            if (string.Equals(publicBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                return "NO_LEGAL_TESTNET_PROOF_SLOT";
            bool generic = string.Equals(safe, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)
                || IsSlowMakerSampleBlocker(safe)
                || string.Equals(safe, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase);
            if (generic && (IsCurrentFastMakerEntryReady(executionReadback, readyCount) || HasPositiveCount(readyCount)))
                return "NONE";
            return safe;
        }

        private static bool IsSlowMakerSampleBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return string.Equals(safe, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsStaleFastMakerTopEdge(string edge)
        {
            string safe = FirstNonNone(edge, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return true;
            if (IsFastMakerPilotEdge(safe))
                return false;
            return safe.IndexOf("mtc=0", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("net=0", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string SanitizeFastMakerPilotTopEdge(string edge)
        {
            string safe = FirstNonNone(edge, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return safe;
            safe = safe.Replace("status=Candidate", "status=Fast Maker Pilot");
            safe = safe.Replace("blocker=MAKER_FILL_PROBABILITY_NOT_PROVEN", "blocker=NONE");
            safe = safe.Replace("blocker=ENTRY_QUALITY_NOT_PROVEN", "blocker=NONE");
            return safe;
        }

        private static bool IsFastMakerPilotEdge(string edge)
        {
            return FirstNonNone(edge, "NONE").IndexOf("status=Fast Maker Pilot", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string MarkFastMakerPilotEdge(string edge)
        {
            string safe = FirstNonNone(edge, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return safe;
            string[] parts = safe.Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= 0)
                return safe;
            bool found = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i] == null ? string.Empty : parts[i].Trim();
                if (part.StartsWith("status=", StringComparison.OrdinalIgnoreCase))
                {
                    parts[i] = "status=Fast Maker Pilot";
                    found = true;
                }
                else
                {
                    parts[i] = part;
                }
            }
            string marked = string.Join(":", parts);
            return found ? marked : marked + ":status=Fast Maker Pilot";
        }

        private static string BuildTargetFromEdgeRow(string edge)
        {
            string edgeId = BuildEdgeIdFromEdgeRow(edge);
            if (string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] parts = edgeId.Split('_');
            if (parts.Length >= 3)
                return parts[0] + " " + parts[1] + " " + parts[2];
            return edgeId.Replace("_", " ");
        }

        private static string BuildTargetFromOneKernelCandidateScanTruth(string scan)
        {
            string safe = FirstNonNone(scan, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (ExtractDelimitedValue(safe, "kernel").IndexOf("ONE_DECISION_KERNEL", StringComparison.OrdinalIgnoreCase) < 0)
                return "NONE";
            if (string.Equals(ExtractDelimitedValue(safe, "placeholder"), "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ExtractDelimitedValue(safe, "compatibility_fallback"), "true", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string target = BuildTargetFromEdgeRow(ExtractDelimitedValue(safe, "best"));
            if (!string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(ExtractSideFromTargetOrEdge(target), "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(ExtractHorizonFromTargetOrEdge(target), "NONE", StringComparison.OrdinalIgnoreCase))
                return target;
            string symbol = ExtractDelimitedValue(safe, "symbol");
            string side = ExtractDelimitedValue(safe, "side");
            string horizon = ExtractDelimitedValue(safe, "horizon");
            if (string.Equals(FirstNonNone(symbol, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(side, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(horizon, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return symbol + " " + side + " " + horizon;
        }

        private static string BuildFallbackCurrentTargetFromBoards(ExecutionSessionState session, string readback)
        {
            string[] boards = new[]
            {
                ExtractDelimitedValue(readback, "adaptive_horizon_board"),
                ExtractDelimitedValue(readback, "ev_ranking_board"),
                ExtractDelimitedValue(readback, "oos_pass_mtc_proximity_board"),
                session == null ? null : session.AdaptiveHorizonBoard,
                session == null ? null : session.EvRankingBoard,
                session == null ? null : session.OosPassMtcProximityBoard
            };
            for (int i = 0; i < boards.Length; i++)
            {
                string board = FirstNonNone(boards[i], "NONE");
                if (string.Equals(board, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                string candidate = FirstNonNone(
                    ExtractDelimitedValue(board, "best"),
                    ExtractDelimitedValue(board, "policy_rotation_target"),
                    ExtractDelimitedValue(board, "rotation_target"),
                    ExtractDelimitedValue(board, "next_opportunity_target"),
                    "NONE");
                string target = BuildTargetFromEdgeRow(candidate);
                if (!string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                    return target;
            }
            return "NONE";
        }

        private static bool IsMachineTruthRuntimePolicyBlockedSymbol(CanonicalPaths paths, string targetOrSymbol)
        {
            string symbol = ExtractSymbolFromTargetOrEdge(targetOrSymbol);
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            try
            {
                if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
                    return false;
                string path = Path.Combine(paths.RuntimeLiveRoot, "runtime_policy_state.json");
                if (!File.Exists(path))
                    return false;
                string raw = File.ReadAllText(path);
                return JsonArrayContainsSymbol(raw, "ActiveKillList", symbol)
                    || JsonArrayContainsSymbol(raw, "ActiveSuppressList", symbol)
                    || JsonArrayContainsSymbol(raw, "ActiveForbiddenNowList", symbol);
            }
            catch
            {
                return false;
            }
        }

        private static bool JsonArrayContainsSymbol(string raw, string key, string symbol)
        {
            string safeRaw = FirstNonNone(raw, string.Empty);
            string safeKey = FirstNonNone(key, string.Empty);
            string safeSymbol = FirstNonNone(symbol, "NONE").Trim().ToUpperInvariant();
            if (safeRaw.Length == 0 || safeKey.Length == 0 || string.Equals(safeSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            int keyIdx = safeRaw.IndexOf("\"" + safeKey + "\"", StringComparison.OrdinalIgnoreCase);
            if (keyIdx < 0)
                return false;
            int openIdx = safeRaw.IndexOf('[', keyIdx);
            if (openIdx < 0)
                return false;
            int closeIdx = safeRaw.IndexOf(']', openIdx);
            if (closeIdx <= openIdx)
                return false;
            string body = safeRaw.Substring(openIdx + 1, closeIdx - openIdx - 1);
            string[] parts = body.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i].Trim().Trim('"').Trim().ToUpperInvariant();
                if (string.Equals(item, safeSymbol, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string ExtractSymbolFromTargetOrEdge(string targetOrSymbol)
        {
            string safe = FirstNonNone(targetOrSymbol, "NONE").Trim();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int equalsIdx = safe.IndexOf('=');
            if (equalsIdx >= 0 && equalsIdx + 1 < safe.Length)
                safe = safe.Substring(equalsIdx + 1).Trim();
            int colonIdx = safe.IndexOf(':');
            if (colonIdx > 0)
                safe = safe.Substring(0, colonIdx).Trim();
            safe = safe.Replace('_', ' ').Trim();
            string[] parts = safe.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 ? parts[0].Trim().ToUpperInvariant() : "NONE";
        }

        private static string ExtractSideFromTargetOrEdge(string targetOrSymbol)
        {
            string[] parts = BuildTargetParts(targetOrSymbol);
            if (parts.Length > 1)
                return parts[1].Trim().ToUpperInvariant();
            return "NONE";
        }

        private static string ExtractHorizonFromTargetOrEdge(string targetOrSymbol)
        {
            string[] parts = BuildTargetParts(targetOrSymbol);
            if (parts.Length > 2)
                return parts[2].Trim();
            return "NONE";
        }

        private static string[] BuildTargetParts(string targetOrSymbol)
        {
            string safe = FirstNonNone(targetOrSymbol, "NONE").Trim();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return new string[0];
            int equalsIdx = safe.IndexOf('=');
            if (equalsIdx >= 0 && equalsIdx + 1 < safe.Length)
                safe = safe.Substring(equalsIdx + 1).Trim();
            int colonIdx = safe.IndexOf(':');
            if (colonIdx > 0)
                safe = safe.Substring(0, colonIdx).Trim();
            safe = safe.Replace('_', ' ').Trim();
            return safe.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static string BuildEdgeIdFromEdgeRow(string edge)
        {
            string safe = FirstNonNone(edge, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int split = safe.IndexOf(':');
            string edgeId = split > 0 ? safe.Substring(0, split) : safe;
            edgeId = edgeId.Trim();
            int equalsIdx = edgeId.IndexOf('=');
            if (equalsIdx >= 0 && equalsIdx + 1 < edgeId.Length)
                edgeId = edgeId.Substring(equalsIdx + 1).Trim();
            if (edgeId.Length == 0 || edgeId.IndexOf("=", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NONE";
            return edgeId;
        }

        private static string ExtractEdgeRowValue(string edge, string key)
        {
            string safe = FirstNonNone(edge, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(key))
                return "NONE";
            string needle = key + "=";
            string[] parts = safe.Split(new[] { ':', '|', ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i] == null ? string.Empty : parts[i].Trim();
                if (part.StartsWith(needle, StringComparison.OrdinalIgnoreCase))
                    return part.Substring(needle.Length).Trim();
            }
            return "NONE";
        }

        private static string BuildLastProofSymbol(string edgeId)
        {
            string safe = FirstNonNone(edgeId, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int split = safe.IndexOf('_');
            if (split <= 0)
                return safe;
            return safe.Substring(0, split);
        }

        private static string BuildExchangePositionNextAction(string blocker)
        {
            string safe = FirstNonNone(blocker, "EXCHANGE_POSITIONS_NOT_RECONCILED");
            if (string.Equals(safe, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_POSITION_REPAIR_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase))
                return "RECONCILE_OPEN_EXCHANGE_POSITIONS";
            if (string.Equals(safe, "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_EXIT_ORDER";
            return "FIX_EXACT_BLOCKER";
        }

        private static bool HasMonitorOnlyManagedExposure(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return false;
            string positionSummary = FirstNonNone(executionTruth.ExchangeOpenPositionsSummary, "NONE");
            string orderSummary = FirstNonNone(executionTruth.ExchangeAccountOpenOrderSummary, "NONE");
            return string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(executionTruth.OpenOrderReconciliationState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(executionTruth.OpenOrderReconciliationState, "NONE"), "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                || positionSummary.IndexOf("qty=UNKNOWN", StringComparison.OrdinalIgnoreCase) >= 0
                || positionSummary.IndexOf("EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase) >= 0
                || positionSummary.IndexOf("ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apex-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apxlx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apxsx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apxrlx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apxrsx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apx2lx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apx2sx-", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string BuildManagedExposureMonitorAction(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "MONITOR_MANAGED_ORDERS";
            string orderSummary = FirstNonNone(executionTruth.ExchangeAccountOpenOrderSummary, "NONE");
            if (string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(executionTruth.OpenOrderReconciliationState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || orderSummary.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apxlx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apxsx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apxrlx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apxrsx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apx2lx-", StringComparison.OrdinalIgnoreCase) >= 0
                || orderSummary.IndexOf("apx2sx-", StringComparison.OrdinalIgnoreCase) >= 0)
                return "MONITOR_EXIT_ORDER";
            if (string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || orderSummary.IndexOf("apex-", StringComparison.OrdinalIgnoreCase) >= 0)
                return "MONITOR_ENTRY_ORDER";
            if (HasPositiveCount(executionTruth.ExchangeOpenPositionCount))
                return "MONITOR_OPEN_POSITION";
            if (HasPositiveCount(executionTruth.ExchangeOpenOrderCount))
                return "MONITOR_MANAGED_ORDERS";
            return "MONITOR_OPEN_POSITION";
        }

        private static bool HasRuntimeReadbackExposure(CanonicalExecutionTruthView executionTruth)
        {
            return executionTruth != null
                && (HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                    || HasPositiveCount(executionTruth.ExchangeOpenOrderCount)
                    || HasPositiveCount(executionTruth.ActiveProofCount));
        }

        private static string BuildRuntimeReadbackConvergenceState(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "READBACK_MISSING";
            if (IsFlatNoExposureEconomicBlocked(executionTruth))
                return "READBACK_FLAT_ECONOMIC_BLOCKED_NO_EXPOSURE";
            if (!string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase))
                return "READBACK_STALE_BLOCKED";
            if (HasRuntimeReadbackExposure(executionTruth) && executionTruth.ExecutionSessionAgeSec > 180L)
                return "READBACK_CONVERGING_VERIFY_DIRECT_BINANCE";
            if (HasMonitorOnlyManagedExposure(executionTruth))
                return "READBACK_MONITOR_ONLY_EXPOSURE";
            if (HasRuntimeReadbackExposure(executionTruth))
                return "READBACK_LIVE_EXPOSURE_TRACKED";
            return "READBACK_FLAT_OR_NO_EXPOSURE";
        }

        private static string BuildRuntimeReadbackConvergenceAction(CanonicalExecutionTruthView executionTruth)
        {
            string state = BuildRuntimeReadbackConvergenceState(executionTruth);
            if (string.Equals(state, "READBACK_MISSING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state, "READBACK_STALE_BLOCKED", StringComparison.OrdinalIgnoreCase))
                return "BLOCK_EXECUTION_REFRESH_RUNTIME_TRUTH";
            if (string.Equals(state, "READBACK_FLAT_ECONOMIC_BLOCKED_NO_EXPOSURE", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXACT_BLOCKER";
            if (string.Equals(state, "READBACK_CONVERGING_VERIFY_DIRECT_BINANCE", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_AND_VERIFY_DIRECT_BINANCE_READBACK";
            if (string.Equals(state, "READBACK_MONITOR_ONLY_EXPOSURE", StringComparison.OrdinalIgnoreCase))
                return BuildManagedExposureMonitorAction(executionTruth);
            if (string.Equals(state, "READBACK_LIVE_EXPOSURE_TRACKED", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_OPEN_POSITION";
            return "READY_FOR_NORMAL_EVALUATION";
        }

        private static bool IsFlatNoExposureEconomicBlocked(CanonicalExecutionTruthView executionTruth)
        {
            string blocker = BuildFlatNoExposureEconomicBlocker(executionTruth);
            return !string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildFlatNoExposureEconomicBlocker(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "NONE";
            if (HasRuntimeReadbackExposure(executionTruth))
                return "NONE";
            if (HasPositiveCount(executionTruth.ReadyEdgeCount)
                || HasPositiveCount(executionTruth.ExecutableParallelRemaining)
                || HasPositiveCount(executionTruth.EdgeCount))
                return "NONE";

            string cardBlocker = NormalizeExecutionBlocker(FirstNonNone(
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "final_blocker"),
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "canonical_execution_blocker"),
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "blocker"),
                "NONE"));
            string[] blockers = new[]
            {
                cardBlocker,
                NormalizeCostComponentBlocker(executionTruth.CostBlockerComponent),
                executionTruth.PublicBlocker,
                executionTruth.PermanentAutonomyBlocker,
                executionTruth.ParallelProofBlocker,
                executionTruth.RawBlocker
            };
            for (int i = 0; i < blockers.Length; i++)
            {
                string blocker = NormalizeExecutionBlocker(FirstNonNone(blockers[i], "NONE"));
                if (IsNoExecutableEconomicBlocker(blocker))
                    return blocker;
            }
            return "NONE";
        }

        private static string NormalizeCostComponentBlocker(string component)
        {
            string safe = FirstNonNone(component, "NONE");
            if (string.Equals(safe, "SPREAD", StringComparison.OrdinalIgnoreCase))
                return "SPREAD_COST_GROSS_BLOCK";
            if (string.Equals(safe, "FEE", StringComparison.OrdinalIgnoreCase))
                return "FEE_COST_GROSS_BLOCK";
            if (string.Equals(safe, "SLIPPAGE", StringComparison.OrdinalIgnoreCase))
                return "SLIPPAGE_COST_GROSS_BLOCK";
            if (string.Equals(safe, "DEPTH", StringComparison.OrdinalIgnoreCase))
                return "DEPTH_COST_GROSS_BLOCK";
            if (string.Equals(safe, "EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase))
                return "EXPECTED_MOVE_TOO_SMALL";
            if (string.Equals(safe, "UNIT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "UNIT_COST_MISMATCH";
            if (string.Equals(safe, "INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return "COST_OBJECT_INCOMPLETE";
            return safe;
        }

        private static bool IsNoExecutableEconomicBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            return string.Equals(safe, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FEE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SLIPPAGE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "DEPTH_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("COST_GROSS", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("NO_TRADE_SELECTED", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsTerminalNoTargetBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            return string.Equals(safe, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("OOS_PASS_EDGE_RACE_DROPPED_BY_", StringComparison.OrdinalIgnoreCase) >= 0
                || IsNoExecutableEconomicBlocker(safe)
                || string.Equals(safe, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_EXECUTABLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_POLICY_ALLOWED_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_CAPACITY", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsExecutableDecisionCardProjection(string card)
        {
            string safe = FirstNonNone(card, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            string state = FirstNonNone(
                ExtractDelimitedValue(safe, "state"),
                ExtractDelimitedValue(safe, "card_state"),
                "NONE");
            string blocker = NormalizeExecutionBlocker(FirstNonNone(
                ExtractDelimitedValue(safe, "final_blocker"),
                ExtractDelimitedValue(safe, "canonical_execution_blocker"),
                ExtractDelimitedValue(safe, "blocker"),
                "NONE"));
            string route = FirstNonNone(ExtractDelimitedValue(safe, "route"), "NONE");
            string style = FirstNonNone(ExtractDelimitedValue(safe, "style"), "NONE");
            string side = FirstNonNone(
                ExtractDelimitedValue(safe, "executable_side"),
                ExtractDelimitedValue(safe, "side"),
                "NONE");
            string horizon = FirstNonNone(ExtractDelimitedValue(safe, "horizon"), "NONE");
            decimal entry = ParseExecutionTruthDecimal(FirstNonNone(
                ExtractDelimitedValue(safe, "entry_limit_price"),
                ExtractDelimitedValue(safe, "expected_card_entry_limit_price"),
                ExtractDelimitedValue(safe, "scoped_entry_price"),
                "0"), 0m);
            decimal qty = ParseExecutionTruthDecimal(FirstNonNone(
                ExtractDelimitedValue(safe, "qty"),
                ExtractDelimitedValue(safe, "expected_card_qty"),
                ExtractDelimitedValue(safe, "scoped_qty"),
                "0"), 0m);
            decimal size = ParseExecutionTruthDecimal(FirstNonNone(
                ExtractDelimitedValue(safe, "size_usdt"),
                ExtractDelimitedValue(safe, "expected_card_size_usdt"),
                ExtractDelimitedValue(safe, "scoped_size_usdt"),
                "0"), 0m);
            return string.Equals(state, "EXECUTABLE_TESTNET_MAKER_READY", StringComparison.OrdinalIgnoreCase)
                && string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(route, "USDT_MAKER", StringComparison.OrdinalIgnoreCase)
                && string.Equals(style, "MAKER_POST_ONLY", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase)
                && entry > 0m
                && qty > 0m
                && size > 0m;
        }

        private static string FirstTerminalNoTargetBlockerAfterProjection(params string[] blockers)
        {
            if (blockers == null)
                return "NONE";
            for (int i = 0; i < blockers.Length; i++)
            {
                string safe = NormalizeExecutionBlocker(FirstNonNone(blockers[i], "NONE"));
                if (IsTerminalNoTargetBlocker(safe))
                    return safe;
            }
            return "NONE";
        }

        private static bool TryReassertTerminalNoTargetBlockerAfterProjection(
            ref string publicBlocker,
            ref string publicNext,
            string canonicalCardBlockerForAction,
            string normalizedDiskExactBlocker,
            string normalizedDiskCardFinalBlocker,
            string normalizedReadbackPublicBlocker,
            bool truthFresh,
            bool exchangePositionsOpen,
            bool exchangeOrdersOpen,
            bool activeProofOpen,
            bool managedParallelExposure,
            ExecutionTruthDto executionTruthDto,
            string canonicalDecisionCardTruthForEconomics,
            string executionReadback)
        {
            if (!truthFresh
                || exchangePositionsOpen
                || exchangeOrdersOpen
                || activeProofOpen
                || managedParallelExposure)
                return false;

            string terminalBlocker = FirstTerminalNoTargetBlockerAfterProjection(
                canonicalCardBlockerForAction,
                normalizedDiskExactBlocker,
                normalizedDiskCardFinalBlocker,
                normalizedReadbackPublicBlocker,
                publicBlocker);
            if (string.Equals(terminalBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;

            publicBlocker = terminalBlocker;
            publicNext = BuildNoExecutableEdgeNextAction(
                terminalBlocker,
                executionTruthDto,
                canonicalDecisionCardTruthForEconomics + ";" + executionReadback);
            return true;
        }

        private static bool IsExactMakerPrecheckProjectionBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return false;
            return string.Equals(safe, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_POST_ONLY_PRICE_INVALID", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_SYMBOL_PRICE_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_BOOK_DEPTH_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_SPREAD_TOO_WIDE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_COST_NOT_COVERED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_SIDE_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_ROUTE_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("FAST_MAKER_PRECHECK_FAILED", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void ApplyDtoPrimaryLiveSurfaces(MachineSnapshot snapshot, AutonomyStatus autonomyStatus, CanonicalExecutionTruthView executionTruth)
        {
            if (snapshot == null || executionTruth == null || !string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase))
                return;

            string dtoPrimaryPublicBlocker = BuildDtoPrimaryPublicBlocker(executionTruth);
            string blocker = NormalizeExecutionBlocker(FirstNonNone(executionTruth.PermanentAutonomyBlocker, dtoPrimaryPublicBlocker, "NONE"));
            string next = FirstNonNone(executionTruth.PublicNextAction, executionTruth.PermanentAutonomyNextAction, "RUN_CAPPED_PARALLEL_PROOF");
            if (!string.Equals(FirstNonNone(dtoPrimaryPublicBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
            {
                blocker = NormalizeExecutionBlocker(dtoPrimaryPublicBlocker);
                next = FirstNonNone(executionTruth.PublicNextAction, next, "FIX_EXACT_BLOCKER");
            }
            string state = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                ? FirstNonNone(executionTruth.PermanentAutonomyState, executionTruth.ProofState, "PERMANENT_AUTONOMY_RUNNING")
                : "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            if (string.Equals(executionTruth.PublicBlocker, "FAILED_FAMILY_COOLDOWN_ACTIVE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(FirstNonNone(executionTruth.PublicNextAction, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                next = executionTruth.PublicNextAction;
            next = DetermineAuthoritativeNextAction(new SurfaceState { Value = next }, blocker, executionTruth);

            snapshot.LawfulState = new SurfaceState
            {
                Value = state,
                Summary = "DTO execution truth is primary for permanent autonomy."
            };
            snapshot.NextAction = new SurfaceState
            {
                Value = next,
                Summary = "DTO execution truth projected to next_action.json."
            };

            if (autonomyStatus != null)
            {
                autonomyStatus.CurrentLawfulState = state;
                autonomyStatus.CurrentBlocker = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase) ? null : blocker;
                autonomyStatus.NextAction = next;
                autonomyStatus.LastRefreshUtc = DateTime.UtcNow.ToString("O");
            }
        }

        private static OwnerVerdict BuildDtoPrimaryOwnerVerdict(OwnerVerdict current, CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null || !string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase))
                return current;

            string blocker = BuildDtoPrimaryPublicBlocker(executionTruth);
            string activeTarget = FirstNonNone(executionTruth.ActiveTarget, "NONE");
            string readyCount = FirstNonNone(executionTruth.ReadyEdgeCount, "0");
            bool blocked = !string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase);
            bool noExecutableOwner = blocked
                || string.Equals(activeTarget, "NONE", StringComparison.OrdinalIgnoreCase)
                || !HasPositiveCount(readyCount);

            var verdict = new OwnerVerdict
            {
                Status = noExecutableOwner ? "hard no-winner" : "exact winner-owner",
                WinnerCandidateId = noExecutableOwner ? "NONE" : activeTarget.Replace(" ", "_"),
                OwnerSymbol = noExecutableOwner ? "NONE" : BuildOwnerSymbolFromDtoTarget(activeTarget),
                SuccessorCandidateId = FirstNonNone(executionTruth.NextParallelEdge, "NONE"),
                DominanceMargin = current == null ? 0.0 : current.DominanceMargin
            };
            verdict.Reasons.Add("DTO execution truth is primary for current_owner.json.");
            verdict.Reasons.Add("public_blocker=" + blocker);
            verdict.Reasons.Add("public_next_action=" + DetermineAuthoritativeNextAction(new SurfaceState { Value = executionTruth.PublicNextAction }, blocker, executionTruth));
            verdict.Reasons.Add("authoritative_next_action=" + DetermineAuthoritativeNextAction(new SurfaceState { Value = executionTruth.PublicNextAction }, blocker, executionTruth));
            verdict.Reasons.Add("active_target=" + activeTarget);
            return verdict;
        }

        // Stage B (product/docs/history/plans/architecture-transition-2026-07-25.md): CapitalVerdict is a hardcoded
        // {Status="blocked"} constant everywhere it's constructed (AutonomyCoordinator.cs) since
        // LEGACY_CAPITAL_GATE_RETIRED -- EdgeLibrary is the sole live decision source for real
        // capital deployment. That constant told the truth (nothing legacy is gating capital
        // anymore) but couldn't distinguish "EdgeLibrary has nothing to do right now" from
        // "EdgeLibrary found something and it's proceeding" -- both showed as the same frozen
        // "blocked" string. Same additive pattern as BuildDtoPrimaryOwnerVerdict above: read the
        // real DTO-primary blocker instead of overriding the constant everywhere it's built.
        private static CapitalVerdict BuildDtoPrimaryCapitalVerdict(CapitalVerdict current, CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null || !string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase))
                return current;

            string blocker = BuildDtoPrimaryPublicBlocker(executionTruth);
            bool cleared = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase);
            var verdict = new CapitalVerdict
            {
                Status = cleared ? "cleared" : "blocked",
                ReadinessScore = current == null ? 0.0 : current.ReadinessScore,
                MultiEdgeCapitalSplit = current == null ? null : current.MultiEdgeCapitalSplit
            };
            verdict.Reasons.Add("DTO execution truth is primary for capital_gate_proof.json.");
            verdict.Reasons.Add("LEGACY_CAPITAL_GATE_RETIRED: EdgeLibrary is the sole live decision source for real capital deployment.");
            verdict.Reasons.Add("public_blocker=" + blocker);
            return verdict;
        }

        private static string BuildDtoPrimaryPublicBlocker(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "NONE";
            string blocker = NormalizeExecutionBlocker(FirstNonNone(executionTruth.PublicBlocker, "NONE"));
            string oneKernelBlocker = BuildOneKernelPrimaryBlocker(executionTruth);
            if (!string.Equals(oneKernelBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && IsOneKernelPrimaryBlockerSafe(executionTruth)
                && IsOneKernelGatePastOos(executionTruth))
                return oneKernelBlocker;
            return blocker;
        }

        private static void AlignAutonomyStatusWithDtoPrimary(AutonomyStatus autonomyStatus, CanonicalExecutionTruthView executionTruth)
        {
            if (autonomyStatus == null || executionTruth == null || !string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase))
                return;

            string blocker = NormalizeExecutionBlocker(FirstNonNone(BuildDtoPrimaryPublicBlocker(executionTruth), executionTruth.PermanentAutonomyBlocker, "NONE"));
            string next = DetermineAuthoritativeNextAction(
                new SurfaceState { Value = FirstNonNone(executionTruth.PublicNextAction, executionTruth.PermanentAutonomyNextAction, "FIX_EXACT_BLOCKER") },
                blocker,
                executionTruth);
            autonomyStatus.CurrentLawfulState = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                ? FirstNonNone(executionTruth.PermanentAutonomyState, "PERMANENT_AUTONOMY_RUNNING")
                : "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            autonomyStatus.CurrentBlocker = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase) ? null : blocker;
            autonomyStatus.NextAction = next;
            autonomyStatus.LastRefreshUtc = DateTime.UtcNow.ToString("O");
        }

        private static string BuildOwnerSymbolFromDtoTarget(string target)
        {
            string safe = FirstNonNone(target, "NONE").Trim();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int equals = safe.IndexOf('=');
            if (equals >= 0 && equals + 1 < safe.Length)
                safe = safe.Substring(equals + 1).Trim();
            int colon = safe.IndexOf(':');
            if (colon > 0)
                safe = safe.Substring(0, colon).Trim();
            string[] parts = safe.Split(new[] { ' ', '_' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0 ? "NONE" : parts[0].Trim().ToUpperInvariant();
        }

        private static CanonicalExecutionTruthView BuildCanonicalExecutionTruth(CanonicalPaths paths, MachineSnapshot snapshot)
        {
            var sessionPath = paths == null ? string.Empty : Path.Combine(paths.RuntimeLiveRoot, "execution_session_state.json");
            var executionStatus = snapshot == null ? null : snapshot.ExecutionStatus;
            var executionReadback = executionStatus == null ? string.Empty : (executionStatus.SurvivorProductReadbackBundle ?? string.Empty);
            var executionTruthDto = executionStatus == null ? null : executionStatus.ExecutionTruth;
            var diskSession = ReadExecutionSessionStateFromDisk(sessionPath);
            bool sessionExists = !string.IsNullOrWhiteSpace(sessionPath) && File.Exists(sessionPath);
            long ageSec = sessionExists ? BuildFileAgeSeconds(sessionPath) : 0L;
            string diskReadback = diskSession == null ? string.Empty : (diskSession.SurvivorProductReadbackBundle ?? string.Empty);
            string staleOwnerHint = FirstNonNone(
                ExtractDelimitedValue(executionReadback, "stale_owner_truth"),
                ExtractDelimitedValue(diskReadback, "stale_owner_truth"),
                diskSession == null ? null : diskSession.StaleOwnerTruth,
                "UNKNOWN");
            bool liveFreshHeavyAsync = IsLiveExecutionFreshWithAsyncHeavyLoop(staleOwnerHint);
            bool stale = sessionExists && ageSec > (liveFreshHeavyAsync ? 900L : 300L);
            bool diskHasFreshOneKernelTruth = sessionExists
                && !stale
                && HasOneKernelCandidateTruth(diskSession);
            bool diskHasFreshTruth = sessionExists
                && !stale
                && diskSession != null
                && (HasCanonicalExecutionTruthDto(diskSession.ExecutionTruth) || HasCanonicalExecutionTruth(diskReadback) || diskHasFreshOneKernelTruth);
            if (diskHasFreshTruth)
            {
                executionStatus = diskSession;
                executionTruthDto = diskSession.ExecutionTruth;
                executionReadback = diskReadback;
            }
            else if (!HasCanonicalExecutionTruthDto(executionTruthDto) && !HasCanonicalExecutionTruth(executionReadback))
            {
                if (diskSession != null)
                {
                    executionStatus = diskSession;
                    executionTruthDto = diskSession.ExecutionTruth;
                    executionReadback = diskSession.SurvivorProductReadbackBundle ?? string.Empty;
                }
            }

            bool hasTruth = HasCanonicalExecutionTruthDto(executionTruthDto) || HasCanonicalExecutionTruth(executionReadback) || HasOneKernelCandidateTruth(executionStatus);
            string rawVerdictReadback = ExtractDelimitedValue(executionReadback, "execution_session_refresh_verdict");
            string rawVerdictStatus = executionStatus == null ? null : executionStatus.ExecutionSessionRefreshVerdict;
            if (diskSession != null)
            {
                if (rawVerdictReadback != null && (rawVerdictReadback.IndexOf("PATH") >= 0 || rawVerdictReadback.IndexOf("LOCK") >= 0 || rawVerdictReadback.IndexOf("EXCEPTION") >= 0))
                    rawVerdictReadback = null;
                if (rawVerdictStatus != null && (rawVerdictStatus.IndexOf("PATH") >= 0 || rawVerdictStatus.IndexOf("LOCK") >= 0 || rawVerdictStatus.IndexOf("EXCEPTION") >= 0))
                    rawVerdictStatus = null;
            }
            string refreshVerdict = FirstNonNone(
                rawVerdictReadback,
                rawVerdictStatus,
                !sessionExists
                    ? "REFRESH_BLOCKED_BY_PATH_MISMATCH"
                    : stale
                        ? "REFRESH_BLOCKED_BY_SERVICE_DOWN"
                        : hasTruth ? "EXECUTION_SESSION_REFRESH_OK" : "REFRESH_BLOCKED_BY_NO_TARGET");

            string rawBlockerReadback = ExtractDelimitedValue(executionReadback, "execution_session_refresh_blocker");
            string rawBlockerStatus = executionStatus == null ? null : executionStatus.ExecutionSessionRefreshBlocker;
            if (diskSession != null)
            {
                if (rawBlockerReadback != null && (rawBlockerReadback.IndexOf("PATH") >= 0 || rawBlockerReadback.IndexOf("LOCK") >= 0 || rawBlockerReadback.IndexOf("EXCEPTION") >= 0))
                    rawBlockerReadback = null;
                if (rawBlockerStatus != null && (rawBlockerStatus.IndexOf("PATH") >= 0 || rawBlockerStatus.IndexOf("LOCK") >= 0 || rawBlockerStatus.IndexOf("EXCEPTION") >= 0))
                    rawBlockerStatus = null;
            }
            string refreshBlocker = FirstNonNone(
                rawBlockerReadback,
                rawBlockerStatus,
                !sessionExists
                    ? "EXECUTION_SESSION_PATH_MISMATCH"
                    : stale ? "EXECUTION_SESSION_STALE" : hasTruth ? "NONE" : "EXECUTION_SESSION_NO_CANONICAL_TARGET");
            string writerOwner = FirstNonNone(
                ExtractDelimitedValue(executionReadback, "execution_session_writer_owner"),
                executionStatus == null ? null : executionStatus.ExecutionSessionWriterOwner,
                sessionExists ? "FastLoopOrchestrator.RunCycle" : "NONE");
            string writerService = FirstNonNone(
                ExtractDelimitedValue(executionReadback, "execution_session_writer_service"),
                executionStatus == null ? null : executionStatus.ExecutionSessionWriterService,
                "UNKNOWN_SERVICE");
            int writerPid = executionStatus == null ? 0 : executionStatus.ExecutionSessionWriterPid;
            if (writerPid <= 0)
            {
                int parsedPid;
                if (int.TryParse(ExtractDelimitedValue(executionReadback, "execution_session_writer_pid"), out parsedPid))
                    writerPid = parsedPid;
            }
            string traceLastMarker = FirstNonNone(
                ExtractDelimitedValue(executionReadback, "execution_session_trace_last_marker"),
                executionStatus == null ? null : executionStatus.ExecutionSessionTraceLastMarker,
                ReadLastExecutionTraceMarker(paths),
                "NONE");
            string state = BuildCanonicalExecutionTruthState(sessionExists, stale, refreshVerdict, refreshBlocker, hasTruth, traceLastMarker);
            bool truthFresh = string.Equals(state, "FRESH", StringComparison.OrdinalIgnoreCase);
            string dtoPublicBlocker = executionTruthDto == null ? null : executionTruthDto.PublicBlocker;
            string readbackPublicBlocker = ExtractDelimitedValue(executionReadback, "public_blocker");
            string readbackPublicNextForOverride = ExtractDelimitedValue(executionReadback, "public_next_action");
            string diskCardCanonicalNext = diskSession == null
                ? "NONE"
                : ExtractDelimitedValue(diskSession.DecisionCardTruth, "canonical_execution_next_action");
            string diskCardFinalBlocker = diskSession == null
                ? "NONE"
                : NormalizeExecutionBlocker(ExtractDelimitedValue(diskSession.DecisionCardTruth, "final_blocker"));
            string diskExactBlocker = diskSession == null ? null : diskSession.ExactBlocker;
            bool readbackNoLegalProofSlot = string.Equals(NormalizeExecutionBlocker(readbackPublicBlocker), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(NormalizeExecutionBlocker(ExtractDelimitedValue(executionReadback, "parallel_proof_blocker")), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(NormalizeExecutionBlocker(executionStatus == null ? null : executionStatus.ExactBlocker), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase);
            bool readbackOverridesStalePolicyBlocker = truthFresh
                && string.Equals(NormalizeExecutionBlocker(dtoPublicBlocker), "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(readbackPublicBlocker)
                && !string.Equals(readbackPublicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(readbackPublicBlocker, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(readbackPublicBlocker, "SYMBOL_PROOF_ALREADY_OPEN", StringComparison.OrdinalIgnoreCase);
            bool diskExactOverridesStalePolicyBlocker = truthFresh
                && string.Equals(NormalizeExecutionBlocker(dtoPublicBlocker), "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(diskExactBlocker)
                && !string.Equals(NormalizeExecutionBlocker(diskExactBlocker), "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(NormalizeExecutionBlocker(diskExactBlocker), "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(NormalizeExecutionBlocker(diskExactBlocker), "SYMBOL_PROOF_ALREADY_OPEN", StringComparison.OrdinalIgnoreCase);
            string normalizedDiskExactBlocker = NormalizeExecutionBlocker(diskExactBlocker);
            string normalizedReadbackPublicBlocker = NormalizeExecutionBlocker(readbackPublicBlocker);
            string normalizedDiskCardFinalBlocker = NormalizeExecutionBlocker(diskCardFinalBlocker);
            string staleExactNoSubmitBlocker = IsTerminalNoTargetBlocker(normalizedDiskExactBlocker)
                ? normalizedDiskExactBlocker
                : IsTerminalNoTargetBlocker(normalizedDiskCardFinalBlocker)
                    ? normalizedDiskCardFinalBlocker
                    : "NONE";
            bool staleHasExactNoSubmitBlocker = !truthFresh
                && stale
                && !string.Equals(staleExactNoSubmitBlocker, "NONE", StringComparison.OrdinalIgnoreCase);
            bool diskExactTerminalNoTargetBlocker = truthFresh
                && IsTerminalNoTargetBlocker(normalizedDiskExactBlocker);
            bool readbackTerminalNoTargetBlocker = truthFresh
                && IsTerminalNoTargetBlocker(normalizedReadbackPublicBlocker);
            string publicBlocker = staleHasExactNoSubmitBlocker
                ? staleExactNoSubmitBlocker
                : !truthFresh
                ? NormalizeCanonicalExecutionRefreshBlocker(refreshVerdict, refreshBlocker, state)
                : (readbackNoLegalProofSlot ? "NO_LEGAL_TESTNET_PROOF_SLOT" : (diskExactTerminalNoTargetBlocker ? normalizedDiskExactBlocker : (readbackTerminalNoTargetBlocker ? normalizedReadbackPublicBlocker : (diskExactOverridesStalePolicyBlocker ? normalizedDiskExactBlocker : (readbackOverridesStalePolicyBlocker ? readbackPublicBlocker : FirstNonEmpty(
                    dtoPublicBlocker,
                    ExtractDelimitedValue(executionReadback, "public_blocker"),
                    NormalizeExecutionBlocker(executionStatus == null ? null : executionStatus.ExactBlocker),
                    sessionExists ? "EXECUTION_DIAGNOSTIC_INCOMPLETE" : "EXECUTION_SESSION_STALE"))))));
            string publicNext = staleHasExactNoSubmitBlocker
                ? BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, executionReadback)
                : !truthFresh
                ? BuildCanonicalExecutionRefreshAction(refreshVerdict, refreshBlocker)
                : (readbackNoLegalProofSlot ? FirstNonNone(readbackPublicNextForOverride, "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT") : (diskExactTerminalNoTargetBlocker || readbackTerminalNoTargetBlocker ? BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, executionReadback) : (diskExactOverridesStalePolicyBlocker ? BuildNoExecutableEdgeNextAction(diskExactBlocker, executionTruthDto, executionReadback) : (readbackOverridesStalePolicyBlocker ? FirstNonNone(readbackPublicNextForOverride, "FIX_EXACT_BLOCKER") : FirstNonNone(
                    diskCardCanonicalNext,
                    ExtractDelimitedValue(executionReadback, "canonical_execution_next_action"),
                    ExtractDelimitedValue(executionReadback, "public_next_action"),
                    ExtractDelimitedValue(executionReadback, "target_next_action"),
                    executionTruthDto == null ? null : executionTruthDto.PublicNextAction,
                    string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "RUN_TESTNET_TRADE" : "FIX_EXECUTION_SESSION_REFRESH")))));
            string readbackTargetClass = ExtractDelimitedValue(executionReadback, "target_class");
            string readbackPublicNext = ExtractDelimitedValue(executionReadback, "public_next_action");
            bool readbackFastMakerPilot = string.Equals(readbackTargetClass, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(readbackPublicNext, "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase);
            string exchangeOpenPositionCount = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.OpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ExtractDelimitedValue(executionReadback, "exchange_open_position_count"),
                "0");
            bool exchangePositionsOpen = HasPositiveCount(exchangeOpenPositionCount);
            string exchangeOpenOrderCount = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.OpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ExtractDelimitedValue(executionReadback, "exchange_open_order_count"),
                diskSession == null ? null : diskSession.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "0");
            bool exchangeOrdersOpen = HasPositiveCount(exchangeOpenOrderCount);
            bool flatAccountRepairEvaluationBlocked = false;
            if (truthFresh && exchangePositionsOpen)
            {
                string exchangeHistoryBlocker = FirstNonNone(
                    executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.HistoryBlocker,
                    ExtractDelimitedValue(executionReadback, "exchange_history_blocker"),
                    publicBlocker,
                    "EXCHANGE_POSITIONS_NOT_RECONCILED");
                if (string.Equals(exchangeHistoryBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    exchangeHistoryBlocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                publicBlocker = exchangeHistoryBlocker;
                publicNext = BuildExchangePositionNextAction(publicBlocker);
            }
            if (truthFresh && !exchangePositionsOpen)
            {
                string flatAccountHistoryBlocker = FirstNonNone(
                    executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.HistoryBlocker,
                    ExtractDelimitedValue(executionReadback, "exchange_history_blocker"),
                    "NONE");
                if (IsAccountRepairEvaluationBlocker(flatAccountHistoryBlocker))
                {
                    flatAccountRepairEvaluationBlocked = true;
                    publicBlocker = flatAccountHistoryBlocker;
                    publicNext = BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, executionReadback);
                }
            }
            string canonicalCostBlocker = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.CostBlockerComponent,
                ExtractDelimitedValue(executionReadback, "cost_blocker_component"),
                "NONE");
            string canonicalDecisionCardTruthForEconomics = BuildSessionPrimaryTruth(
                diskSession == null ? null : diskSession.DecisionCardTruth,
                ExtractDelimitedValue(executionReadback, "decision_card_truth"),
                "NONE");
            string canonicalLegalSlotDryProofForEconomics = BuildSessionPrimaryTruth(
                diskSession == null ? null : diskSession.LegalSlotDryProofTruth,
                ExtractDelimitedValue(executionReadback, "legal_slot_dry_proof_truth"),
                "NONE");
            string canonicalCardNextForAction = ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "canonical_execution_next_action");
            string diskExactNextForAction = FirstNonNone(diskSession == null ? null : diskSession.ExactNextAction, "NONE");
            string canonicalReadbackForAction = canonicalDecisionCardTruthForEconomics
                + ";exact_next_action=" + FirstNonNone(diskExactNextForAction, "NONE")
                + ";session_exact_next_action=" + FirstNonNone(diskExactNextForAction, "NONE")
                + ";" + executionReadback;
            string canonicalCardBlockerForAction = NormalizeExecutionBlocker(FirstNonNone(
                ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "final_blocker"),
                ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "canonical_execution_blocker"),
                ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "blocker"),
                "NONE"));
            string canonicalCardMakerDetailForAction = NormalizeExecutionBlocker(FirstNonNone(
                ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "maker_precheck_detail"),
                ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "fast_maker_precheck_blocker"),
                ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "maker_precheck"),
                "NONE"));
            bool canonicalCardExecutableForProjection = IsExecutableDecisionCardProjection(canonicalDecisionCardTruthForEconomics);
            bool executableDecisionCardFlatProjection = false;
            if (truthFresh
                && IsTerminalNoTargetBlocker(canonicalCardBlockerForAction)
                && !exchangePositionsOpen
                && !exchangeOrdersOpen)
            {
                publicBlocker = canonicalCardBlockerForAction;
                publicNext = BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, canonicalReadbackForAction);
            }
            if (truthFresh
                && !exchangePositionsOpen
                && !exchangeOrdersOpen
                && string.Equals(canonicalCardBlockerForAction, "MAKER_PRECHECK_NOT_PASS", StringComparison.OrdinalIgnoreCase)
                && IsExactMakerPrecheckProjectionBlocker(canonicalCardMakerDetailForAction))
            {
                publicBlocker = canonicalCardMakerDetailForAction;
                publicNext = BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, canonicalReadbackForAction);
            }
            if (truthFresh
                && !exchangePositionsOpen
                && !exchangeOrdersOpen
                && !executableDecisionCardFlatProjection
                && IsNoExecutableEconomicBlocker(normalizedDiskExactBlocker))
            {
                publicBlocker = normalizedDiskExactBlocker;
                publicNext = BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, canonicalReadbackForAction);
            }
            if (truthFresh
                && !exchangePositionsOpen
                && !exchangeOrdersOpen
                && !executableDecisionCardFlatProjection
                && IsNoExecutableEconomicBlocker(normalizedReadbackPublicBlocker))
            {
                publicBlocker = normalizedReadbackPublicBlocker;
                publicNext = BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, canonicalReadbackForAction);
            }
            if (truthFresh
                && !exchangePositionsOpen
                && !exchangeOrdersOpen
                && IsTerminalNoTargetBlocker(canonicalCardBlockerForAction))
            {
                publicBlocker = canonicalCardBlockerForAction;
                publicNext = BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, canonicalReadbackForAction);
            }
            if (truthFresh
                && !string.Equals(canonicalCardNextForAction, "NONE", StringComparison.OrdinalIgnoreCase)
                && publicBlocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                publicNext = canonicalCardNextForAction;
            bool noExchangeExposureForCardEconomics = !exchangePositionsOpen && !exchangeOrdersOpen;
            bool noLegalSlotForCardEconomics =
                string.Equals(publicBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(NormalizeExecutionBlocker(ExtractDelimitedValue(executionReadback, "parallel_proof_blocker")), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(NormalizeExecutionBlocker(executionStatus == null ? null : executionStatus.ExactBlocker), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase);
            bool useDecisionCardEconomics = truthFresh
                && noExchangeExposureForCardEconomics
                && noLegalSlotForCardEconomics
                && !string.Equals(canonicalDecisionCardTruthForEconomics, "NONE", StringComparison.OrdinalIgnoreCase);
            string canonicalCardMtc = ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "move_to_cost_ratio");
            string canonicalCardCostGross = ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "cost_gross");
            string canonicalCardMaxCostGross = ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "max_cost_gross");
            string canonicalCardFullyLoadedNet = ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "fully_loaded_net");
            string canonicalCardTotalCostBps = ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "total_cost_bps");
            string canonicalCardCostFailReason = FirstNonNone(
                ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "cost_fail_reason"),
                ExtractDelimitedValue(canonicalLegalSlotDryProofForEconomics, "cost_fail"),
                "NONE");
            string canonicalMoveToCostRatioForEconomics = FirstNonNone(
                useDecisionCardEconomics ? canonicalCardMtc : null,
                executionTruthDto == null || executionTruthDto.ActiveCandidate == null ? null : executionTruthDto.ActiveCandidate.MoveToCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
                ExtractDelimitedValue(executionReadback, "move_to_cost_ratio"),
                "0.0000");
            string canonicalMoveToCostRequiredForEconomics = FirstNonNone(
                useDecisionCardEconomics ? "3.0000" : null,
                BuildExecutionTruthDtoMoveToCostRequired(executionTruthDto),
                ExtractDelimitedValue(executionReadback, "move_to_cost_required"),
                "0.0000");
            string canonicalCostGrossForEconomics = FirstNonNone(
                useDecisionCardEconomics ? canonicalCardCostGross : null,
                ExtractDelimitedValue(executionReadback, "cost_gross"),
                ExtractDelimitedValue(executionReadback, "entry_cost_gross"),
                ExtractDelimitedValue(executionReadback, "size_cost_gross"),
                "0.0000");
            string canonicalMaxCostGrossForEconomics = FirstNonNone(
                useDecisionCardEconomics ? canonicalCardMaxCostGross : null,
                ExtractDelimitedValue(executionReadback, "max_cost_gross"),
                ExtractDelimitedValue(executionReadback, "cost_gross_cap"),
                "0.0000");
            string canonicalFullyLoadedNetForEconomics = FirstNonNone(
                useDecisionCardEconomics ? canonicalCardFullyLoadedNet : null,
                ExtractDelimitedValue(executionReadback, "fully_loaded_net"),
                ExtractDelimitedValue(executionReadback, "expected_net"),
                "0.0000");
            string canonicalCostStackForEconomics = FirstNonNone(
                useDecisionCardEconomics ? canonicalCardTotalCostBps : null,
                ExtractDelimitedValue(executionReadback, "cost_stack_bps"),
                ExtractDelimitedValue(executionReadback, "total_cost_bps"),
                "0.0000");
            if (useDecisionCardEconomics
                && string.Equals(canonicalCostBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(canonicalCardCostFailReason, "NONE", StringComparison.OrdinalIgnoreCase))
                canonicalCostBlocker = canonicalCardCostFailReason;
            if (string.Equals(canonicalCostBlocker, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
            {
                publicBlocker = "OOS_SIDE_INSTABILITY";
                publicNext = "RUN_SIDE_STABILITY_COURT";
            }
            string canonicalActiveProofCount = FirstNonNone(
                executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.ActiveProofCount),
                ExtractDelimitedValue(executionReadback, "active_proof_count"),
                "0");
            bool flatExchangeNoActiveProofReadback = truthFresh
                && !exchangePositionsOpen
                && !exchangeOrdersOpen
                && string.Equals(FirstNonNone(ExtractDelimitedValue(executionReadback, "active_proof_count"), "0"), "0", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(ExtractDelimitedValue(executionReadback, "proof_owner_edge_id"), "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(ExtractDelimitedValue(executionReadback, "active_proof_edges"), "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
            if (flatExchangeNoActiveProofReadback)
                canonicalActiveProofCount = "0";
            bool activeProofOpen = HasPositiveCount(canonicalActiveProofCount);
            string canonicalActiveProofEdgesRaw = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.ActiveProofEdges, ExtractDelimitedValue(executionReadback, "active_proof_edges"), "NONE");
            string canonicalProofOwnerEdgeRaw = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ProofOwnerEdgeId, executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofOwnerEdgeId, ExtractDelimitedValue(executionReadback, "proof_owner_edge_id"), "NONE");
            string canonicalActiveProofEdgeForTarget = FirstNonNone(canonicalProofOwnerEdgeRaw, canonicalActiveProofEdgesRaw, "NONE");
            int activeProofEdgeComma = canonicalActiveProofEdgeForTarget.IndexOf(',');
            if (activeProofEdgeComma > 0)
                canonicalActiveProofEdgeForTarget = canonicalActiveProofEdgeForTarget.Substring(0, activeProofEdgeComma);
            string canonicalActiveProofTarget = BuildTargetFromEdgeRow(canonicalActiveProofEdgeForTarget);
            string canonicalProofState = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofState, ExtractDelimitedValue(executionReadback, "proof_state"), "NONE");
            string canonicalProofHydration = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofHydrationState, executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ProofHydrationState, ExtractDelimitedValue(executionReadback, "proof_hydration_state"), "NONE");
            string canonicalExitLifecycle = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ExitLifecycleState, executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ExitLifecycleState, ExtractDelimitedValue(executionReadback, "exit_lifecycle_state"), "NONE");
            string canonicalProofVerdict = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofVerdict, ExtractDelimitedValue(executionReadback, "proof_verdict"), "NONE");
            if (string.Equals(canonicalProofState, "ORDER_OPEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(canonicalProofState, "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(canonicalProofHydration, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(canonicalProofHydration, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(canonicalExitLifecycle, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(canonicalExitLifecycle, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(canonicalExitLifecycle, "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase))
                canonicalProofVerdict = "PROOF_RUNNING";
            bool terminalEvaluatedProof = !activeProofOpen
                && (string.Equals(canonicalProofState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalProofHydration, "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase));
            bool activeProofInProgress = activeProofOpen && !terminalEvaluatedProof;
            string canonicalPositionSafety = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ProofMonitorPositionSafety,
                executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorPositionSafety,
                ExtractDelimitedValue(executionReadback, "proof_monitor_position_safety"),
                "NONE");
            string readbackPositionSafety = ExtractDelimitedValue(executionReadback, "proof_monitor_position_safety");
            string canonicalPositionReconciliation = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.PositionReconciliationState,
                ExtractDelimitedValue(executionReadback, "exchange_position_reconciliation_state"),
                "NONE");
            string readbackPositionReconciliation = ExtractDelimitedValue(executionReadback, "exchange_position_reconciliation_state");
            string canonicalHistoryHydration = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.HistoryHydrationState,
                ExtractDelimitedValue(executionReadback, "exchange_history_hydration_state"),
                "NONE");
            string readbackHistoryHydration = ExtractDelimitedValue(executionReadback, "exchange_history_hydration_state");
            string canonicalHistoryBlocker = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.HistoryBlocker,
                ExtractDelimitedValue(executionReadback, "exchange_history_blocker"),
                "NONE");
            string readbackHistoryBlocker = ExtractDelimitedValue(executionReadback, "exchange_history_blocker");
            string dtoOpenPositionSummary = executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.OpenPositionsSummary;
            string readbackOpenPositionSummary = ExtractDelimitedValue(executionReadback, "exchange_open_positions_summary");
            string diskOpenPositionSummary = diskSession == null ? null : diskSession.ExchangeOpenPositionsSummary;
            string canonicalOpenPositionSummary = PreferRicherCommaSummary(
                PreferRicherCommaSummary(dtoOpenPositionSummary, readbackOpenPositionSummary),
                diskOpenPositionSummary);
            int canonicalOpenPositionSummaryRows = CountCommaSummaryRows(canonicalOpenPositionSummary);
            if (canonicalOpenPositionSummaryRows > ParseExecutionTruthInt(exchangeOpenPositionCount, 0))
            {
                exchangeOpenPositionCount = FormatNonNegativeExecutionTruthInt(canonicalOpenPositionSummaryRows);
                exchangePositionsOpen = canonicalOpenPositionSummaryRows > 0;
            }
            string dtoOpenOrderSummary = executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.OpenOrderSummary;
            string readbackOpenOrderSummary = ExtractDelimitedValue(executionReadback, "exchange_account_open_order_summary");
            string diskOpenOrderSummary = diskSession == null ? null : diskSession.ExchangeAccountOpenOrderSummary;
            string canonicalOpenOrderSummary = PreferRicherOpenOrderSummary(
                PreferRicherOpenOrderSummary(dtoOpenOrderSummary, readbackOpenOrderSummary),
                diskOpenOrderSummary);
            int canonicalOpenOrderSummaryRows = CountOpenOrderSummaryRows(canonicalOpenOrderSummary);
            if (canonicalOpenOrderSummaryRows > ParseExecutionTruthInt(exchangeOpenOrderCount, 0))
            {
                exchangeOpenOrderCount = FormatNonNegativeExecutionTruthInt(canonicalOpenOrderSummaryRows);
                exchangeOrdersOpen = canonicalOpenOrderSummaryRows > 0;
            }
            canonicalOpenPositionSummary = EnrichPositionSummaryWithReduceOnlyExitOrders(canonicalOpenPositionSummary, canonicalOpenOrderSummary);
            canonicalOpenPositionSummaryRows = CountCommaSummaryRows(canonicalOpenPositionSummary);
            if (canonicalOpenPositionSummaryRows > ParseExecutionTruthInt(exchangeOpenPositionCount, 0))
            {
                exchangeOpenPositionCount = FormatNonNegativeExecutionTruthInt(canonicalOpenPositionSummaryRows);
                exchangePositionsOpen = canonicalOpenPositionSummaryRows > 0;
            }
            string managedActiveExitOrderId = FirstNonNone(
                executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ExtractDelimitedValue(executionReadback, "active_exit_order_id"),
                "0");
            bool readbackHasExitPendingOrder = string.Equals(canonicalExitLifecycle, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                && (HasPositiveCount(managedActiveExitOrderId)
                    || (!string.Equals(canonicalOpenOrderSummary, "NONE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(canonicalOpenOrderSummary, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)));
            if (activeProofOpen && exchangePositionsOpen)
            {
                if (!string.IsNullOrWhiteSpace(readbackPositionSafety)
                    && (string.Equals(readbackPositionSafety, "POSITION_SAFETY_KNOWN", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(readbackPositionSafety, "POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase)))
                    canonicalPositionSafety = readbackPositionSafety;
                if (!string.IsNullOrWhiteSpace(readbackPositionReconciliation)
                    && readbackPositionReconciliation.IndexOf("KNOWN_APEX_POSITION", StringComparison.OrdinalIgnoreCase) >= 0)
                    canonicalPositionReconciliation = readbackPositionReconciliation;
                if (!string.IsNullOrWhiteSpace(readbackHistoryHydration)
                    && (readbackHistoryHydration.IndexOf("KNOWN_APEX", StringComparison.OrdinalIgnoreCase) >= 0
                        || readbackHistoryHydration.IndexOf("REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase) >= 0))
                    canonicalHistoryHydration = readbackHistoryHydration;
                if (!string.IsNullOrWhiteSpace(readbackHistoryBlocker)
                    && string.Equals(readbackHistoryBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    canonicalHistoryBlocker = readbackHistoryBlocker;
            }
            bool managedProofExposureOpen = activeProofOpen
                || (exchangePositionsOpen
                    && string.Equals(canonicalProofHydration, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase));
            bool managedActiveProofSlot = managedProofExposureOpen
                && exchangePositionsOpen
                && string.Equals(canonicalProofHydration, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(canonicalExitLifecycle, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalExitLifecycle, "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase))
                && canonicalPositionReconciliation.IndexOf("KNOWN_APEX_POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                && (string.Equals(canonicalPositionSafety, "POSITION_SAFETY_KNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalPositionSafety, "POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase))
                && (string.Equals(canonicalOpenOrderSummary, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                    || canonicalOpenOrderSummary.IndexOf("REDUCE_ONLY", StringComparison.OrdinalIgnoreCase) >= 0
                    || canonicalOpenOrderSummary.IndexOf("apex-edge-", StringComparison.OrdinalIgnoreCase) >= 0
                    || canonicalHistoryHydration.IndexOf("REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase) >= 0
                    || readbackHasExitPendingOrder);
            string managedActiveProofBlocker = string.Equals(canonicalExitLifecycle, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                ? "ACTIVE_PROOF_EXIT_ORDER_PENDING"
                : "ACTIVE_PROOF_POSITION_OPEN";
            string managedActiveProofNext = string.Equals(canonicalExitLifecycle, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                ? "MONITOR_EXIT_ORDER"
                : "MONITOR_OPEN_POSITION";
            bool managedActiveProofExitPending = managedActiveProofSlot
                && string.Equals(canonicalExitLifecycle, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase);
            bool managedActiveProofHasOnlyOwnReduceOnlyExitOrder = managedActiveProofSlot
                && IsKnownOwnManagedExitOrderSummary(canonicalOpenOrderSummary, canonicalHistoryHydration);
            bool managedActiveEntryOrderSlot = activeProofOpen
                && exchangeOrdersOpen
                && !exchangePositionsOpen
                && string.Equals(canonicalExitLifecycle, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                && string.Equals(canonicalProofHydration, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                && canonicalOpenOrderSummary.IndexOf("apex-", StringComparison.OrdinalIgnoreCase) >= 0;
            string managedParallelCapacityRaw = FirstNonNone(
                ExtractDelimitedValue(executionReadback, "parallel_proof_capacity_remaining"),
                executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.ParallelProofCapacityRemaining),
                "0");
            bool managedActiveProofHardPause = false;
            bool managedParallelExposure = managedActiveProofSlot || managedActiveEntryOrderSlot;
            bool managedActiveProofCanContinueParallel = managedParallelExposure
                && HasPositiveCount(managedParallelCapacityRaw)
                && !managedActiveProofHardPause;
            string managedParallelExposureBlocker = managedActiveEntryOrderSlot
                ? "ACTIVE_PROOF_ORDER_OPEN"
                : managedActiveProofBlocker;
            string managedParallelExposureNext = managedActiveEntryOrderSlot
                ? "MONITOR_ENTRY_ORDERS"
                : managedActiveProofNext;
            bool unresolvedActiveProofExit = IsUnresolvedActiveProofExit(executionTruthDto, executionReadback)
                || flatAccountRepairEvaluationBlocked
                || (!managedParallelExposure && (activeProofInProgress || exchangePositionsOpen));
            executableDecisionCardFlatProjection = truthFresh
                && canonicalCardExecutableForProjection
                && !readbackNoLegalProofSlot
                && !unresolvedActiveProofExit
                && !activeProofOpen
                && !exchangePositionsOpen
                && !exchangeOrdersOpen;
            if (executableDecisionCardFlatProjection)
            {
                publicBlocker = "NONE";
                publicNext = "RUN_FAST_MAKER_TESTNET_PILOT";
            }
            if (managedParallelExposure && !managedActiveProofCanContinueParallel)
            {
                publicBlocker = managedParallelExposureBlocker;
                publicNext = managedParallelExposureNext;
            }
            if (managedActiveProofHardPause
                && (string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "EXCHANGE_ACCOUNT_NOT_FLAT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase)))
            {
                publicBlocker = managedActiveProofBlocker;
                publicNext = managedActiveProofNext;
            }
            if (managedActiveProofCanContinueParallel
                && (string.Equals(publicBlocker, "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "ACTIVE_PROOF_ORDER_OPEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "NO_POLICY_ALLOWED_SUCCESSOR", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "EXCHANGE_ACCOUNT_NOT_FLAT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicBlocker, "API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase)
                    || IsTrueParallelCandidateSoftBlocker(publicBlocker)
                    || IsTerminalProofStaleBlocker(publicBlocker)
                    || string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)))
            {
                publicBlocker = "NONE";
                publicNext = "RUN_TRUE_PARALLEL_MAKER_SLOT";
            }
            bool suppressProofOwner = exchangePositionsOpen && !activeProofOpen;
            if (truthFresh && terminalEvaluatedProof && IsTerminalProofStaleBlocker(publicBlocker))
            {
                publicBlocker = "NONE";
                publicNext = "FIX_EXACT_BLOCKER";
            }
            string canonicalParallelProofBlocker = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.ParallelProofBlocker, ExtractDelimitedValue(executionReadback, "parallel_proof_blocker"), "NONE");
            if (readbackNoLegalProofSlot)
                canonicalParallelProofBlocker = "NO_LEGAL_TESTNET_PROOF_SLOT";
            if (managedParallelExposure && !managedActiveProofCanContinueParallel)
                canonicalParallelProofBlocker = managedParallelExposureBlocker;
            if (managedActiveProofHardPause)
                canonicalParallelProofBlocker = managedActiveProofBlocker;
            if (managedActiveProofCanContinueParallel
                && (string.Equals(canonicalParallelProofBlocker, "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalParallelProofBlocker, "ACTIVE_PROOF_ORDER_OPEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalParallelProofBlocker, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalParallelProofBlocker, "NO_POLICY_ALLOWED_SUCCESSOR", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalParallelProofBlocker, "MAX_PARALLEL_PROOF_SLOTS_FILLED", StringComparison.OrdinalIgnoreCase)
                    || IsTrueParallelCandidateSoftBlocker(canonicalParallelProofBlocker)))
                canonicalParallelProofBlocker = "NONE";
            if (terminalEvaluatedProof && string.Equals(canonicalParallelProofBlocker, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase))
                canonicalParallelProofBlocker = "NONE";
            string canonicalEvaluatedProofCount = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.EvaluatedProofCount), ExtractDelimitedValue(executionReadback, "evaluated_proof_count"), "0");
            if (terminalEvaluatedProof && string.Equals(canonicalEvaluatedProofCount, "0", StringComparison.OrdinalIgnoreCase))
                canonicalEvaluatedProofCount = "1";
            string canonicalParallelCapacity = unresolvedActiveProofExit ? "0" : FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.ParallelProofCapacityRemaining), ExtractDelimitedValue(executionReadback, "parallel_proof_capacity_remaining"), "0");
            if (managedActiveProofCanContinueParallel)
                canonicalParallelCapacity = FirstNonNone(ExtractDelimitedValue(executionReadback, "parallel_proof_capacity_remaining"), executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.ParallelProofCapacityRemaining), (Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.MaxParallelSlots - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (managedActiveProofHardPause)
                canonicalParallelCapacity = "0";
            if ((activeProofOpen || exchangePositionsOpen || exchangeOrdersOpen) && !managedActiveProofCanContinueParallel)
                canonicalParallelCapacity = "0";
            string canonicalConfiguredParallelSlots = FirstNonNone(ExtractDelimitedValue(executionReadback, "parallel_pilot_capacity"), "3");
            string canonicalParallelPilotCapacity = canonicalConfiguredParallelSlots;
            if (terminalEvaluatedProof && !flatAccountRepairEvaluationBlocked && !exchangeOrdersOpen && string.Equals(canonicalParallelCapacity, "0", StringComparison.OrdinalIgnoreCase))
                canonicalParallelCapacity = "3";
            int configuredSlotsInt = Math.Max(0, ParseExecutionTruthInt(canonicalConfiguredParallelSlots, 3));
            int activeProofSlotsInt = Math.Max(0, ParseExecutionTruthInt(canonicalActiveProofCount, 0));
            int knownPendingEntryOrderSlots = CountKnownOwnManagedEntryOrders(canonicalOpenOrderSummary);
            int knownManagedExitOrderSlots = CountKnownOwnManagedExitOrders(canonicalOpenOrderSummary);
            if (knownPendingEntryOrderSlots <= 0 && managedActiveProofCanContinueParallel && exchangeOrdersOpen)
            {
                int openOrderCountInt = Math.Max(0, ParseExecutionTruthInt(exchangeOpenOrderCount, 0));
                int managedExitOrderCount = Math.Max(knownManagedExitOrderSlots, HasPositiveCount(managedActiveExitOrderId) ? 1 : 0);
                knownPendingEntryOrderSlots = Math.Max(0, openOrderCountInt - managedExitOrderCount);
            }
            int positionSlotCount = Math.Max(0, ParseExecutionTruthInt(exchangeOpenPositionCount, 0));
            int exchangeManagedSlotCount = Math.Max(positionSlotCount, knownManagedExitOrderSlots) + knownPendingEntryOrderSlots;
            int activeSlotsRaw = Math.Max(activeProofSlotsInt, exchangeManagedSlotCount);
            int activeSlotsInt = Math.Max(0, activeSlotsRaw);
            // RETIRED 2026-07-28: same legacy "parallel proof pilot" cap retired in
            // FastLoopOrchestrator.AccountReconciliation.cs (discovery_policy.json MaxParallelSlots,
            // default 5/parallel_pilot_capacity default 3) -- it was counting EdgeLibrary's own
            // funding_harvest_crypto positions (legitimately up to maxConcurrent=20+ for diversification)
            // as legacy proof-pilot slots and publishing a false MANAGED_EXPOSURE_OVER_CAP/
            // BLOCKED_ON_ONE_EXACT_OWNER to SYSTEM_REPORT.md/machine_verdict.json/telegram, even though
            // RunEdgeLibraryDecisionCycle is never gated by it. See edge-registry.md.
            bool managedExposureOverCap = false;
            if (activeSlotsInt > activeProofSlotsInt)
                canonicalActiveProofCount = FormatNonNegativeExecutionTruthInt(activeSlotsInt);
            if (managedExposureOverCap)
            {
                publicBlocker = "MANAGED_EXPOSURE_OVER_CAP";
                publicNext = BuildManagedParallelMonitorNext(knownPendingEntryOrderSlots, knownManagedExitOrderSlots, positionSlotCount);
                canonicalParallelProofBlocker = "MANAGED_EXPOSURE_OVER_CAP";
                canonicalParallelCapacity = "0";
            }
            if (configuredSlotsInt > 0 && activeSlotsInt >= configuredSlotsInt)
            {
                canonicalParallelCapacity = "0";
                if (string.Equals(publicNext, "RUN_TRUE_PARALLEL_MAKER_SLOT", StringComparison.OrdinalIgnoreCase))
                    publicNext = BuildManagedParallelMonitorNext(knownPendingEntryOrderSlots, knownManagedExitOrderSlots, positionSlotCount);
            }
            string canonicalActiveParallelSlots = FormatNonNegativeExecutionTruthInt(activeSlotsInt);
            string canonicalLatentParallelCapacity = FormatNonNegativeExecutionTruthInt(configuredSlotsInt - activeSlotsInt);
            string canonicalExecutableParallelRemaining = managedActiveProofHardPause || unresolvedActiveProofExit || ((activeProofOpen || exchangePositionsOpen || exchangeOrdersOpen) && !managedActiveProofCanContinueParallel)
                ? "0"
                : FormatNonNegativeExecutionTruthInt(Math.Min(ParseExecutionTruthInt(canonicalParallelCapacity, 0), Math.Max(0, configuredSlotsInt - activeSlotsInt)));
            if (readbackNoLegalProofSlot)
            {
                canonicalParallelCapacity = "0";
                canonicalExecutableParallelRemaining = "0";
            }
            if (configuredSlotsInt > 0 && activeSlotsInt >= configuredSlotsInt)
                canonicalExecutableParallelRemaining = "0";
            string canonicalParallelProofSlots = FirstNonNone(ExtractDelimitedValue(executionReadback, "parallel_proof_slots"), diskSession == null ? null : diskSession.ParallelProofSlots, "NONE");
            if (activeSlotsInt > 0 && string.Equals(canonicalParallelProofSlots, "NONE", StringComparison.OrdinalIgnoreCase))
                canonicalParallelProofSlots = BuildParallelProofSlotsFromExchangeSummaries(canonicalOpenPositionSummary, canonicalOpenOrderSummary, configuredSlotsInt);
            int slotSummaryRows = CountParallelProofSlotRows(canonicalParallelProofSlots);
            if (slotSummaryRows > activeSlotsInt)
            {
                activeSlotsInt = slotSummaryRows;
                canonicalActiveProofCount = FormatNonNegativeExecutionTruthInt(activeSlotsInt);
                canonicalActiveParallelSlots = FormatNonNegativeExecutionTruthInt(activeSlotsInt);
                canonicalLatentParallelCapacity = FormatNonNegativeExecutionTruthInt(configuredSlotsInt - activeSlotsInt);
                if (configuredSlotsInt > 0 && activeSlotsInt > configuredSlotsInt)
                {
                    publicBlocker = "MANAGED_EXPOSURE_OVER_CAP";
                    publicNext = BuildManagedParallelMonitorNext(knownPendingEntryOrderSlots, knownManagedExitOrderSlots, positionSlotCount);
                    canonicalParallelProofBlocker = "MANAGED_EXPOSURE_OVER_CAP";
                    canonicalParallelCapacity = "0";
                    canonicalExecutableParallelRemaining = "0";
                }
                if (configuredSlotsInt > 0 && activeSlotsInt >= configuredSlotsInt)
                {
                    canonicalParallelCapacity = "0";
                    canonicalExecutableParallelRemaining = "0";
                    if (string.Equals(publicNext, "RUN_TRUE_PARALLEL_MAKER_SLOT", StringComparison.OrdinalIgnoreCase))
                        publicNext = BuildManagedParallelMonitorNext(knownPendingEntryOrderSlots, knownManagedExitOrderSlots, positionSlotCount);
                }
                else
                {
                    canonicalExecutableParallelRemaining = managedActiveProofHardPause || unresolvedActiveProofExit || ((activeProofOpen || exchangePositionsOpen || exchangeOrdersOpen) && !managedActiveProofCanContinueParallel)
                        ? "0"
                        : FormatNonNegativeExecutionTruthInt(Math.Min(ParseExecutionTruthInt(canonicalParallelCapacity, 0), Math.Max(0, configuredSlotsInt - activeSlotsInt)));
                }
            }
            string canonicalLastProofEdge = FirstNonNone(executionTruthDto == null || executionTruthDto.LastProofEdge == null ? null : executionTruthDto.LastProofEdge.EdgeId, ExtractDelimitedValue(executionReadback, "last_proof_edge"), ExtractDelimitedValue(executionReadback, "last_proof_edge_id"), BuildTerminalLastProofEdge(executionStatus, executionReadback), "NONE");
            bool fastMakerPilotReady = truthFresh
                && !readbackNoLegalProofSlot
                && !unresolvedActiveProofExit
                && !activeProofOpen
                && !exchangePositionsOpen
                && !exchangeOrdersOpen
                && string.Equals(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_state"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_blocker"), "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
            bool executableDecisionCardPilotReady = executableDecisionCardFlatProjection;
            if (executableDecisionCardPilotReady)
                fastMakerPilotReady = true;
            string canonicalReadyEdgeCount = unresolvedActiveProofExit ? "0" : FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.ReadyEdgeCount), ExtractDelimitedValue(executionReadback, "ready_testnet_edge_count"), "0");
            if (readbackNoLegalProofSlot)
                canonicalReadyEdgeCount = "0";
            if (managedActiveProofCanContinueParallel)
                canonicalReadyEdgeCount = FormatNonNegativeExecutionTruthInt(Math.Min(ParseExecutionTruthInt(FirstNonNone(managedParallelCapacityRaw, ExtractDelimitedValue(executionReadback, "ready_testnet_edge_count"), "2"), 0), Math.Max(0, configuredSlotsInt - activeSlotsInt)));
            if (fastMakerPilotReady && !HasPositiveCount(canonicalReadyEdgeCount))
                canonicalReadyEdgeCount = "1";
            if (configuredSlotsInt > 0 && activeSlotsInt >= configuredSlotsInt)
                canonicalReadyEdgeCount = "0";
            string canonicalEdgeCount = unresolvedActiveProofExit ? "0" : FirstNonNone(BuildExecutionTruthDtoEdgeCount(executionTruthDto), ExtractDelimitedValue(executionReadback, "testnet_edge_count"), "NONE");
            if (readbackNoLegalProofSlot)
                canonicalEdgeCount = "0";
            if (managedActiveProofCanContinueParallel)
                canonicalEdgeCount = canonicalReadyEdgeCount;
            if (fastMakerPilotReady && !HasPositiveCount(canonicalEdgeCount))
                canonicalEdgeCount = "1";
            if (configuredSlotsInt > 0 && activeSlotsInt >= configuredSlotsInt)
                canonicalEdgeCount = "0";
            string canonicalTopEdge = unresolvedActiveProofExit ? "NONE" : FirstNonNone(readbackOverridesStalePolicyBlocker ? ExtractDelimitedValue(executionReadback, "multi_edge_pool_top_testnet_edge") : null, executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.TopEdge, ExtractDelimitedValue(executionReadback, "multi_edge_pool_top_testnet_edge"), "NONE");
            if (readbackNoLegalProofSlot)
                canonicalTopEdge = "NONE";
            string readbackTargetForFastPilot = ExtractDelimitedValue(executionReadback, "target");
            if (fastMakerPilotReady && !string.Equals(FirstNonNone(readbackTargetForFastPilot, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                canonicalTopEdge = readbackTargetForFastPilot.Replace(" ", "_");
            else if (fastMakerPilotReady && readbackOverridesStalePolicyBlocker)
                canonicalTopEdge = FirstNonNone(readbackTargetForFastPilot, canonicalTopEdge);
            if (fastMakerPilotReady && string.Equals(FirstNonNone(canonicalTopEdge, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                canonicalTopEdge = FirstNonNone(ExtractDelimitedValue(executionReadback, "target"), executionStatus == null ? null : executionStatus.OwnerSymbol, "NONE").Replace(" ", "_");
            if (executableDecisionCardPilotReady)
                canonicalTopEdge = FirstNonNone(
                    ExtractDelimitedValue(canonicalDecisionCardTruthForEconomics, "current_target"),
                    BuildExecutionTruthDtoTarget(executionTruthDto),
                    ExtractDelimitedValue(executionReadback, "target"),
                    canonicalTopEdge).Replace(" ", "_");
            if (fastMakerPilotReady
                && string.Equals(FirstNonNone(readbackTargetForFastPilot, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && IsStaleFastMakerTopEdge(canonicalTopEdge))
            {
                canonicalTopEdge = FirstNonNone(
                    ExtractDelimitedValue(executionReadback, "multi_edge_pool_top_oos_pass_edge"),
                    ExtractDelimitedValue(executionReadback, "multi_edge_pool_top_oos_eligible_edge"),
                    ExtractDelimitedValue(executionReadback, "best_overall_edge"),
                    canonicalTopEdge);
            }
            if (fastMakerPilotReady)
                canonicalTopEdge = SanitizeFastMakerPilotTopEdge(canonicalTopEdge);
            bool canonicalFastMakerPilotEdge = IsFastMakerPilotEdge(canonicalTopEdge)
                || (fastMakerPilotReady && readbackFastMakerPilot);
            string canonicalTopEdgeId = BuildEdgeIdFromEdgeRow(canonicalTopEdge);
            string projectedLastProofVerdict = FirstNonNone(executionTruthDto == null || executionTruthDto.LastProofEdge == null ? null : executionTruthDto.LastProofEdge.ProofVerdict, ExtractDelimitedValue(executionReadback, "last_proof_verdict"), "NONE");
            string projectedLastProofFamilyStatus = FirstNonNone(executionTruthDto == null || executionTruthDto.LastProofEdge == null ? null : executionTruthDto.LastProofEdge.FamilyStatus, ExtractDelimitedValue(executionReadback, "last_proof_family_status"), "NONE");
            string readbackCurrentBlocker = FirstNonNone(ExtractDelimitedValue(executionReadback, "public_blocker"), ExtractDelimitedValue(executionReadback, "raw_blocker"), "NONE");
            string hardSubmitBlocker = FirstNonNone(
                readbackNoLegalProofSlot ? "NO_LEGAL_TESTNET_PROOF_SLOT" : null,
                executionTruthDto == null || executionTruthDto.PermanentAutonomy == null ? null : executionTruthDto.PermanentAutonomy.Blocker,
                executableDecisionCardPilotReady ? "NONE" : NormalizeExecutionBlocker(executionStatus == null ? null : executionStatus.ExactBlocker),
                publicBlocker,
                executableDecisionCardPilotReady ? "NONE" : canonicalCostBlocker,
                executableDecisionCardPilotReady ? "NONE" : readbackCurrentBlocker,
                "NONE");
            if (fastMakerPilotReady && IsFastMakerRouteMemoryBlocker(hardSubmitBlocker))
                hardSubmitBlocker = "NONE";
            bool hardFlatSubmitBlocked = truthFresh
                && IsHardOrderSubmitBlocker(hardSubmitBlocker)
                && !managedParallelExposure
                && !activeProofOpen
                && !exchangePositionsOpen
                && !exchangeOrdersOpen;
            if (hardFlatSubmitBlocked)
            {
                publicBlocker = hardSubmitBlocker;
                publicNext = BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, executionReadback);
                canonicalReadyEdgeCount = "0";
                canonicalEdgeCount = "0";
                canonicalTopEdge = "NONE";
                canonicalFastMakerPilotEdge = false;
                canonicalParallelProofBlocker = hardSubmitBlocker;
                canonicalExecutableParallelRemaining = "0";
            }
            bool currentBlockerMoreExactThanFailedFamily = !string.Equals(readbackCurrentBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(readbackCurrentBlocker, "FAILED_FAMILY_COOLDOWN_ACTIVE", StringComparison.OrdinalIgnoreCase);
            bool failedFamilyReentryWithoutAdmission = string.Equals(canonicalTopEdgeId, canonicalLastProofEdge, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(canonicalTopEdgeId, "NONE", StringComparison.OrdinalIgnoreCase)
                && (projectedLastProofVerdict.IndexOf("PROOF_FAIL", StringComparison.OrdinalIgnoreCase) >= 0 || projectedLastProofFamilyStatus.IndexOf("PROOF_FAIL", StringComparison.OrdinalIgnoreCase) >= 0)
                && projectedLastProofFamilyStatus.IndexOf("COOLDOWN", StringComparison.OrdinalIgnoreCase) >= 0
                && !currentBlockerMoreExactThanFailedFamily
                && !string.Equals(FirstNonNone(ExtractDelimitedValue(executionReadback, "failed_family_readmission_state"), ExtractEdgeRowValue(canonicalTopEdge, "readmission"), "NONE"), "FAILED_FAMILY_READMISSION_APPROVED", StringComparison.OrdinalIgnoreCase);
            if (failedFamilyReentryWithoutAdmission)
            {
                canonicalReadyEdgeCount = "0";
                canonicalEdgeCount = "0";
                canonicalTopEdge = "NONE";
                canonicalFastMakerPilotEdge = false;
                canonicalParallelProofBlocker = "NO_POLICY_ALLOWED_SUCCESSOR";
                publicBlocker = "NO_POLICY_ALLOWED_SUCCESSOR";
                publicNext = "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
            }
            if (flatAccountRepairEvaluationBlocked)
            {
                canonicalReadyEdgeCount = "0";
                canonicalEdgeCount = "0";
                canonicalTopEdge = "NONE";
                canonicalFastMakerPilotEdge = false;
                canonicalParallelProofBlocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                publicBlocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                publicNext = "EVALUATE_REPAIRED_ACCOUNT_PROOF";
            }
            if (readbackOverridesStalePolicyBlocker && !HasPositiveCount(canonicalReadyEdgeCount))
                canonicalTopEdge = "NONE";
            string canonicalCurrentTarget = readbackOverridesStalePolicyBlocker
                ? FirstNonNone(BuildTargetFromEdgeRow(canonicalTopEdge), ExtractDelimitedValue(executionReadback, "target"), BuildExecutionTruthDtoTarget(executionTruthDto), executionStatus == null ? null : executionStatus.OwnerSymbol, "NONE")
                : FirstNonNone(BuildTargetFromEdgeRow(canonicalTopEdge), BuildExecutionTruthDtoTarget(executionTruthDto), ExtractDelimitedValue(executionReadback, "target"), executionStatus == null ? null : executionStatus.OwnerSymbol, "NONE");
            string oneKernelCurrentTarget = BuildTargetFromOneKernelCandidateScanTruth(FirstNonNone(diskSession == null ? null : diskSession.CandidateScanTruth, ExtractDelimitedValue(executionReadback, "candidate_scan_truth"), "NONE"));
            if (truthFresh
                && !activeProofOpen
                && !exchangePositionsOpen
                && !exchangeOrdersOpen
                && !string.Equals(oneKernelCurrentTarget, "NONE", StringComparison.OrdinalIgnoreCase))
                canonicalCurrentTarget = oneKernelCurrentTarget;
            if (truthFresh && string.Equals(FirstNonNone(canonicalCurrentTarget, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                canonicalCurrentTarget = FirstNonNone(ExtractDelimitedValue(executionReadback, "target"), diskSession == null ? null : diskSession.OwnerSymbol, "NONE");
            if (string.Equals(FirstNonNone(canonicalCurrentTarget, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ExtractSideFromTargetOrEdge(canonicalCurrentTarget), "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ExtractHorizonFromTargetOrEdge(canonicalCurrentTarget), "NONE", StringComparison.OrdinalIgnoreCase))
                canonicalCurrentTarget = FirstNonNone(BuildFallbackCurrentTargetFromBoards(diskSession, executionReadback), canonicalCurrentTarget, "NONE");
            if (activeProofInProgress && !string.Equals(FirstNonNone(canonicalActiveProofTarget, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                canonicalCurrentTarget = canonicalActiveProofTarget;
            if (failedFamilyReentryWithoutAdmission)
                canonicalCurrentTarget = "NONE";
            if (flatAccountRepairEvaluationBlocked)
                canonicalCurrentTarget = "ACCOUNT_REPAIR_RECONCILIATION";
            string canonicalCurrentMtc = FirstNonNone(ExtractEdgeRowValue(canonicalTopEdge, "mtc"), executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.CandidateMoveToCostRatio), ExtractDelimitedValue(executionReadback, "capital_growth_candidate_mtc"), "0.0000");
            if (canonicalFastMakerPilotEdge)
            {
                canonicalTopEdge = MarkFastMakerPilotEdge(canonicalTopEdge);
                canonicalEdgeCount = "0";
            }
            if (truthFresh && !HasPositiveCount(canonicalReadyEdgeCount) && !activeProofOpen && !exchangePositionsOpen)
            {
                string noExecutableBlocker = BuildNoExecutableEdgeBlocker(publicBlocker, canonicalCostBlocker, executionTruthDto, executionReadback);
                if (!string.Equals(noExecutableBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    publicBlocker = noExecutableBlocker;
                    publicNext = BuildNoExecutableEdgeNextAction(noExecutableBlocker, executionTruthDto, executionReadback);
                }
            }
            if (truthFresh
                && publicBlocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0
                && !string.Equals(canonicalCardNextForAction, "NONE", StringComparison.OrdinalIgnoreCase))
                publicNext = canonicalCardNextForAction;
            if (fastMakerPilotReady && !failedFamilyReentryWithoutAdmission)
            {
                publicBlocker = NormalizeFastMakerPilotBlocker(publicBlocker, executionReadback);
                publicNext = NormalizeFastMakerPilotNextAction(publicNext, executionReadback);
            }
            if (fastMakerPilotReady
                && readbackFastMakerPilot
                && !failedFamilyReentryWithoutAdmission
                && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                publicNext = "RUN_FAST_MAKER_TESTNET_PILOT";
            if (fastMakerPilotReady && !failedFamilyReentryWithoutAdmission && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                publicNext = canonicalFastMakerPilotEdge ? "RUN_FAST_MAKER_TESTNET_PILOT" : "RUN_CAPPED_PARALLEL_PROOF";
            if (readbackNoLegalProofSlot)
            {
                canonicalReadyEdgeCount = "0";
                canonicalEdgeCount = "0";
                canonicalTopEdge = "NONE";
                canonicalFastMakerPilotEdge = false;
                canonicalParallelProofBlocker = "NO_LEGAL_TESTNET_PROOF_SLOT";
                canonicalExecutableParallelRemaining = "0";
            }
            if (hardFlatSubmitBlocked)
            {
                publicBlocker = hardSubmitBlocker;
                publicNext = BuildNoExecutableEdgeNextAction(publicBlocker, executionTruthDto, executionReadback);
                canonicalReadyEdgeCount = "0";
                canonicalEdgeCount = "0";
                canonicalTopEdge = "NONE";
                canonicalFastMakerPilotEdge = false;
                canonicalParallelProofBlocker = hardSubmitBlocker;
                canonicalExecutableParallelRemaining = "0";
            }
            bool canonicalCurrentTargetPolicyBlocked = truthFresh
                && !exchangePositionsOpen
                && !activeProofOpen
                && !flatAccountRepairEvaluationBlocked
                && !IsNoExecutableEconomicBlocker(publicBlocker)
                && IsMachineTruthRuntimePolicyBlockedSymbol(paths, canonicalCurrentTarget);
            if (canonicalCurrentTargetPolicyBlocked)
            {
                canonicalReadyEdgeCount = "0";
                canonicalEdgeCount = "0";
                canonicalTopEdge = "NONE";
                canonicalFastMakerPilotEdge = false;
                canonicalParallelProofBlocker = "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                canonicalCurrentTarget = "NONE";
                publicBlocker = "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                publicNext = "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
            }
            string finalExactProjectionBlocker = NormalizeExecutionBlocker(FirstNonNone(
                executableDecisionCardPilotReady ? "NONE" : (executionStatus == null ? null : executionStatus.ExactBlocker),
                executableDecisionCardPilotReady ? "NONE" : diskExactBlocker,
                executableDecisionCardPilotReady ? "NONE" : ExtractDelimitedValue(executionReadback, "raw_blocker"),
                publicBlocker,
                "NONE"));
            bool finalExactOverridesPolicyProjection = truthFresh
                && string.Equals(NormalizeExecutionBlocker(publicBlocker), "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(finalExactProjectionBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(finalExactProjectionBlocker, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(finalExactProjectionBlocker, "SYMBOL_PROOF_ALREADY_OPEN", StringComparison.OrdinalIgnoreCase);
            if (finalExactOverridesPolicyProjection)
            {
                canonicalCurrentTargetPolicyBlocked = false;
                publicBlocker = finalExactProjectionBlocker;
                publicNext = BuildNoExecutableEdgeNextAction(finalExactProjectionBlocker, executionTruthDto, executionReadback);
                if (string.Equals(canonicalParallelProofBlocker, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase))
                    canonicalParallelProofBlocker = finalExactProjectionBlocker;
            }

            string canonicalTargetClass = exchangePositionsOpen && !managedActiveProofSlot
                ? "Exchange Position"
                : (flatAccountRepairEvaluationBlocked ? "Account Repair Evaluation" : (canonicalCurrentTargetPolicyBlocked ? "Blocked Candidate" : (unresolvedActiveProofExit ? "Active Proof" : FirstNonNone(readbackFastMakerPilot ? "Fast Maker Pilot" : null, executionTruthDto == null || executionTruthDto.ActiveCandidate == null ? null : executionTruthDto.ActiveCandidate.PublicClass, readbackTargetClass, "NONE"))));
            if (canonicalFastMakerPilotEdge)
                canonicalTargetClass = "Fast Maker Pilot";
            else if (fastMakerPilotReady && !failedFamilyReentryWithoutAdmission)
                canonicalTargetClass = "Testnet Edge";
            if (activeProofInProgress)
                canonicalTargetClass = string.Equals(canonicalExitLifecycle, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase) ? "Pending Maker Order" : "Active Proof";
            if (failedFamilyReentryWithoutAdmission)
                canonicalTargetClass = "Blocked Candidate";
            if (truthFresh
                && !HasPositiveCount(canonicalReadyEdgeCount)
                && string.Equals(canonicalTargetClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase))
                canonicalTargetClass = "Candidate";
            string canonicalTestnetState = exchangePositionsOpen && !managedActiveProofSlot
                ? "BLOCKED_EXCHANGE_POSITIONS"
                : (canonicalCurrentTargetPolicyBlocked ? "NO_EXECUTABLE_TESTNET_EDGE" : (unresolvedActiveProofExit ? "NO_EXECUTABLE_TESTNET_EDGE" : FirstNonNone(ExtractDelimitedValue(executionReadback, "testnet_state"), !truthFresh ? "NONE" : "NONE")));
            if (canonicalFastMakerPilotEdge)
                canonicalTestnetState = "FAST_MAKER_PILOT_READY";
            else if (fastMakerPilotReady && !failedFamilyReentryWithoutAdmission)
                canonicalTestnetState = "READY";
            if (activeProofInProgress)
                canonicalTestnetState = FirstNonNone(ExtractDelimitedValue(executionReadback, "testnet_state"), "ORDER_OPEN");
            if (managedActiveProofSlot
                && (canonicalTestnetState.IndexOf("BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0
                    || string.Equals(canonicalTestnetState, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalTestnetState, "NONE", StringComparison.OrdinalIgnoreCase)))
                canonicalTestnetState = string.Equals(canonicalExitLifecycle, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase) ? "EXIT_ORDER_PENDING" : "PROOF_RUNNING";
            if (truthFresh
                && !HasPositiveCount(canonicalReadyEdgeCount)
                && string.Equals(canonicalTestnetState, "READY", StringComparison.OrdinalIgnoreCase))
                canonicalTestnetState = "NO_EXECUTABLE_TESTNET_EDGE";

            publicNext = NormalizeCanonicalExecutionNextAction(
                publicBlocker,
                publicNext,
                canonicalEdgeCount,
                canonicalTargetClass);
            bool canonicalReadyExecutionRoute = truthFresh
                && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !activeProofOpen
                && !exchangePositionsOpen
                && !exchangeOrdersOpen
                && (HasPositiveCount(canonicalReadyEdgeCount)
                    || string.Equals(publicNext, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalTargetClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalTestnetState, "READY", StringComparison.OrdinalIgnoreCase));
            if (canonicalReadyExecutionRoute && IsSlowMakerSampleBlocker(canonicalParallelProofBlocker))
                canonicalParallelProofBlocker = "NONE";
            if (managedParallelExposure && !managedActiveProofCanContinueParallel)
            {
                publicBlocker = managedParallelExposureBlocker;
                publicNext = managedParallelExposureNext;
            }
            if (managedActiveProofHardPause
                && (string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(publicNext, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)))
            {
                publicBlocker = managedActiveProofBlocker;
                publicNext = managedActiveProofNext;
            }
            bool terminalNoTargetReasserted = false;
            if (!executableDecisionCardPilotReady)
            {
                terminalNoTargetReasserted = TryReassertTerminalNoTargetBlockerAfterProjection(
                    ref publicBlocker,
                    ref publicNext,
                    canonicalCardBlockerForAction,
                    normalizedDiskExactBlocker,
                    normalizedDiskCardFinalBlocker,
                    normalizedReadbackPublicBlocker,
                    truthFresh,
                    exchangePositionsOpen,
                    exchangeOrdersOpen,
                    activeProofOpen,
                    managedParallelExposure,
                    executionTruthDto,
                    canonicalDecisionCardTruthForEconomics,
                    executionReadback);
            }
            if (terminalNoTargetReasserted)
            {
                canonicalReadyEdgeCount = "0";
                canonicalEdgeCount = "0";
                canonicalTopEdge = "NONE";
                canonicalFastMakerPilotEdge = false;
                canonicalParallelProofBlocker = publicBlocker;
                canonicalExecutableParallelRemaining = "0";
                canonicalTestnetState = "NO_EXECUTABLE_TESTNET_EDGE";
            }
            string canonicalRawBlocker = !truthFresh
                ? publicBlocker
                : BuildCanonicalExecutionRawBlocker(publicBlocker, canonicalCostBlocker, ExtractDelimitedValue(executionReadback, "raw_blocker"));
            string exposedRefreshVerdict = !truthFresh ? state : refreshVerdict;
            string exposedRefreshBlocker = !truthFresh ? publicBlocker : refreshBlocker;
            string canonicalExecutionTriggerState = !truthFresh ? publicBlocker : FirstNonNone(ExtractDelimitedValue(executionReadback, "execution_trigger_state"), "NONE");
            string canonicalExecutionTriggerBlocker = !truthFresh ? publicBlocker : FirstNonNone(ExtractDelimitedValue(executionReadback, "execution_trigger_blocker"), refreshBlocker);
            string canonicalTestnetBudgetState = FirstNonNone(ExtractDelimitedValue(executionReadback, "testnet_budget_state"), !truthFresh ? publicBlocker : "NONE");
            string canonicalTestnetBudgetBlocker = !truthFresh ? publicBlocker : FirstNonNone(ExtractDelimitedValue(executionReadback, "testnet_budget_blocker"), refreshBlocker);
            string canonicalMakerFillMonitorState = FirstNonNone(ExtractDelimitedValue(executionReadback, "maker_fill_monitor_state"), "MAKER_ORDER_NOT_SUBMITTED");
            string canonicalFastMakerPrecheckState = FirstNonNone(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_state"), "FAST_MAKER_PRECHECK_NOT_RUN");
            string canonicalFastMakerPrecheckBlocker = readbackOverridesStalePolicyBlocker && string.Equals(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_blocker"), "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase) ? publicBlocker : FirstNonNone(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_blocker"), "NONE");
            if (managedActiveProofHardPause || (managedParallelExposure && !managedActiveProofCanContinueParallel))
            {
                canonicalFastMakerPrecheckState = "FAST_MAKER_PRECHECK_PAUSED_ACTIVE_PROOF";
                canonicalFastMakerPrecheckBlocker = managedParallelExposureBlocker;
                canonicalMakerFillMonitorState = managedActiveEntryOrderSlot
                    ? "MAKER_ORDER_ACCEPTED"
                    : (string.Equals(canonicalExitLifecycle, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                        ? "MAKER_ENTRY_FILLED_EXIT_PENDING"
                        : "MAKER_ENTRY_FILLED_POSITION_MONITORING");
            }
            if (managedActiveProofCanContinueParallel && IsTrueParallelCandidateSoftBlocker(canonicalFastMakerPrecheckBlocker))
            {
                canonicalFastMakerPrecheckState = "FAST_MAKER_PRECHECK_PARALLEL_SCAN";
                canonicalFastMakerPrecheckBlocker = "NONE";
            }
            if (truthFresh && !string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                canonicalExecutionTriggerState = "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER";
                canonicalExecutionTriggerBlocker = publicBlocker;
                canonicalTestnetBudgetState = "ENDGAME_BLOCKED_BY_EXACT_OWNER";
                canonicalTestnetBudgetBlocker = string.Equals(publicBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                    ? "EXCHANGE_ACCOUNT_NOT_FLAT"
                    : publicBlocker;
                if (!managedParallelExposure)
                    canonicalMakerFillMonitorState = "MAKER_ORDER_NOT_SUBMITTED";
            }
            if (managedActiveProofCanContinueParallel && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                canonicalExecutionTriggerState = "EXECUTION_TRIGGER_ACTIVE_PROOF_MONITORING";
                canonicalExecutionTriggerBlocker = "NONE";
                canonicalTestnetBudgetState = "ACTIVE_PROOF_MONITORING";
                canonicalTestnetBudgetBlocker = "NONE";
                if (managedActiveEntryOrderSlot)
                    canonicalMakerFillMonitorState = FirstNonNone(ExtractDelimitedValue(executionReadback, "maker_fill_monitor_state"), "MAKER_ORDER_ACCEPTED");
                else
                    canonicalMakerFillMonitorState = string.Equals(canonicalExitLifecycle, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                        ? "MAKER_ENTRY_FILLED_EXIT_PENDING"
                        : "MAKER_ENTRY_FILLED_POSITION_MONITORING";
            }
            string canonicalMainnetState = CanonicalizeMainnetState(FirstNonNone(executionTruthDto == null || executionTruthDto.MainnetState == null ? null : executionTruthDto.MainnetState.State, ExtractDelimitedValue(executionReadback, "mainnet_state"), "LOCKED_NO_PROOF"));
            string canonicalMainnetLocked = (string.Equals(canonicalMainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(canonicalMainnetState, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(canonicalMainnetState, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(canonicalMainnetState, "FORBIDDEN", StringComparison.OrdinalIgnoreCase)) ? "true" : "false";
            string canonicalPermanentAutonomyState = FirstNonNone(executionTruthDto == null || executionTruthDto.PermanentAutonomy == null ? null : executionTruthDto.PermanentAutonomy.State, ExtractDelimitedValue(executionReadback, "permanent_autonomy_state"), MapLegacySelfRunStateToPermanent(executionTruthDto == null || executionTruthDto.SelfRun24h == null ? null : executionTruthDto.SelfRun24h.State), MapLegacySelfRunStateToPermanent(ExtractDelimitedValue(executionReadback, "self_run_24h_state")), "PERMANENT_AUTONOMY_READY");
            string canonicalPermanentAutonomyBlocker = FirstNonNone(executionTruthDto == null || executionTruthDto.PermanentAutonomy == null ? null : executionTruthDto.PermanentAutonomy.Blocker, ExtractDelimitedValue(executionReadback, "permanent_autonomy_blocker"), executionTruthDto == null || executionTruthDto.SelfRun24h == null ? null : executionTruthDto.SelfRun24h.Blocker, ExtractDelimitedValue(executionReadback, "self_run_24h_blocker"), "NONE");
            string canonicalPermanentAutonomyNext = SanitizePermanentAutonomyNextAction(FirstNonNone(executionTruthDto == null || executionTruthDto.PermanentAutonomy == null ? null : executionTruthDto.PermanentAutonomy.NextAction, ExtractDelimitedValue(executionReadback, "permanent_autonomy_next_action"), executionTruthDto == null || executionTruthDto.SelfRun24h == null ? null : executionTruthDto.SelfRun24h.NextAction, ExtractDelimitedValue(executionReadback, "self_run_24h_next_action"), publicNext), publicNext);
            if (readbackNoLegalProofSlot)
            {
                canonicalPermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
                canonicalPermanentAutonomyBlocker = "NO_LEGAL_TESTNET_PROOF_SLOT";
                canonicalPermanentAutonomyNext = "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
            }
            if (canonicalReadyExecutionRoute && IsFastMakerRouteMemoryBlocker(canonicalPermanentAutonomyBlocker))
            {
                canonicalPermanentAutonomyState = "PERMANENT_AUTONOMY_RUNNING";
                canonicalPermanentAutonomyBlocker = "NONE";
                canonicalPermanentAutonomyNext = FirstNonNone(publicNext, "RUN_CAPPED_PARALLEL_PROOF");
            }
            if ((managedActiveProofHardPause || (managedParallelExposure && !managedActiveProofCanContinueParallel))
                && (string.Equals(canonicalPermanentAutonomyBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalPermanentAutonomyBlocker, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalPermanentAutonomyBlocker, "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalPermanentAutonomyBlocker, "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalPermanentAutonomyBlocker, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalPermanentAutonomyBlocker, "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(canonicalPermanentAutonomyBlocker, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase)))
            {
                canonicalPermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
                canonicalPermanentAutonomyBlocker = managedParallelExposureBlocker;
                canonicalPermanentAutonomyNext = managedParallelExposureNext;
            }
            if (managedActiveProofCanContinueParallel && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                canonicalPermanentAutonomyState = "PERMANENT_AUTONOMY_RUNNING";
                canonicalPermanentAutonomyBlocker = "NONE";
                canonicalPermanentAutonomyNext = FirstNonNone(publicNext, "RUN_TRUE_PARALLEL_MAKER_SLOT");
            }
            string canonicalNextParallelEdge = FirstNonNone(
                executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.NextParallelEdge,
                ExtractDelimitedValue(executionReadback, "next_parallel_edge"),
                "NONE");
            if (managedActiveProofCanContinueParallel && string.Equals(canonicalNextParallelEdge, "NONE", StringComparison.OrdinalIgnoreCase))
                canonicalNextParallelEdge = FirstNonNone(
                    ExtractDelimitedValue(executionReadback, "next_parallel_edge"),
                    ExtractDelimitedValue(executionReadback, "multi_edge_pool_top_testnet_edge"),
                    ExtractDelimitedValue(executionReadback, "parallel_pilot_targets"),
                    ExtractDelimitedValue(executionReadback, "multi_edge_pool_top_oos_eligible_edge"),
                    ExtractDelimitedValue(executionReadback, "best_overall_edge"),
                    "NONE");
            string canonicalParallelPilotTargets = activeProofInProgress
                ? (managedActiveProofCanContinueParallel
                    ? FirstNonNone(canonicalNextParallelEdge, ExtractDelimitedValue(executionReadback, "parallel_pilot_targets"), canonicalTopEdge, canonicalActiveProofEdgeForTarget)
                    : "NONE")
                : FirstNonNone(ExtractDelimitedValue(executionReadback, "parallel_pilot_targets"), canonicalNextParallelEdge, canonicalTopEdge, "NONE");
            if (readbackNoLegalProofSlot)
                canonicalParallelPilotTargets = "NONE";

            return new CanonicalExecutionTruthView
            {
                ExecutionTruthState = state,
                Mode = BuildCanonicalExecutionMode(
                    ExtractDelimitedValue(executionReadback, "current_autonomy_mode"),
                    activeProofInProgress,
                    unresolvedActiveProofExit,
                    fastMakerPilotReady,
                    canonicalTargetClass,
                    canonicalTestnetState,
                    publicBlocker),
                PriceBasisLast = BuildCanonicalPriceBasisLast(executionReadback, diskSession),
                PriceBasisMark = BuildCanonicalPriceBasisMark(executionReadback, diskSession),
                PnlBasis = "LAST_PRICE_WHEN_AVAILABLE_MARK_PRICE_FALLBACK",
                LiquidationBasis = "MARK_PRICE",
                SpeedMs = FirstNonNone(ExtractDiscoveryFactoryValue(executionStatus == null ? null : executionStatus.CandidateClassificationBundle, "probe_ms_p95"), "NONE"),
                CandidateCount = FirstNonNone(executionTruthDto == null || executionTruthDto.NoEdgeExplainer == null ? null : executionTruthDto.NoEdgeExplainer.CandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture), ExtractDelimitedValue(executionReadback, "candidate_count"), "NONE"),
                BlockedCandidateCount = FirstNonNone(BuildExecutionTruthDtoBlockedCount(executionTruthDto), ExtractDelimitedValue(executionReadback, "blocked_candidate_count"), "NONE"),
                EdgeCount = canonicalEdgeCount,
                MainnetEdgeCount = FirstNonNone(BuildExecutionTruthDtoMainnetEdgeCount(executionTruthDto), ExtractDelimitedValue(executionReadback, "mainnet_edge_count"), "NONE"),
                ActiveTarget = exchangePositionsOpen && !activeProofOpen ? "EXCHANGE_POSITIONS_OPEN" : canonicalCurrentTarget,
                TargetClass = canonicalTargetClass,
                TestnetState = canonicalTestnetState,
                MainnetState = canonicalMainnetState,
                PublicBlocker = publicBlocker,
                RawBlocker = canonicalRawBlocker,
                PublicNextAction = publicNext,
                ExactNextAction = FirstNonNone(diskSession == null ? null : diskSession.ExactNextAction, ExtractDelimitedValue(executionReadback, "exact_next_action"), publicNext, "NONE"),
                ExecutionTriggerState = canonicalExecutionTriggerState,
                ExecutionTriggerBlocker = canonicalExecutionTriggerBlocker,
                TestnetBudgetState = canonicalTestnetBudgetState,
                TestnetBudgetBlocker = canonicalTestnetBudgetBlocker,
                OrderSubmitResult = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.OrderSubmitResult, ExtractDelimitedValue(executionReadback, "order_submit_result"), !truthFresh ? "BLOCKED_NO_SUBMIT" : "NONE"),
                OrderSubmitError = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ApiRejectCode, ExtractDelimitedValue(executionReadback, "order_submit_error"), ExtractDelimitedValue(executionReadback, "api_error_if_any"), "NONE"),
                OrderId = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.OrderId, ExtractDelimitedValue(executionReadback, "order_id"), "NONE"),
                ProofState = canonicalProofState,
                ProofVerdict = canonicalProofVerdict,
                LastProofEdge = canonicalLastProofEdge,
                LastProofVerdict = FirstNonNone(executionTruthDto == null || executionTruthDto.LastProofEdge == null ? null : executionTruthDto.LastProofEdge.ProofVerdict, ExtractDelimitedValue(executionReadback, "last_proof_verdict"), "NONE"),
                LastProofRealizedNet = FirstNonNone(executionTruthDto == null || executionTruthDto.LastProofEdge == null ? null : FormatExecutionTruthDecimal(executionTruthDto.LastProofEdge.RealizedNet), ExtractDelimitedValue(executionReadback, "last_proof_realized_net"), "0.0000"),
                LastProofFamilyStatus = FirstNonNone(executionTruthDto == null || executionTruthDto.LastProofEdge == null ? null : executionTruthDto.LastProofEdge.FamilyStatus, ExtractDelimitedValue(executionReadback, "last_proof_family_status"), "NONE"),
                LastProofRootCause = CanonicalizeEntryRootCause(FirstNonNone(ExtractDelimitedValue(executionReadback, "last_proof_root_cause"), ExtractDelimitedValue(executionReadback, "entry_root_cause"), "ENTRY_QUALITY_NOT_PROVEN")),
                ActiveProofCount = suppressProofOwner ? "0" : canonicalActiveProofCount,
                ActiveProofEdges = terminalEvaluatedProof ? "NONE" : canonicalActiveProofEdgesRaw,
                ParallelProofSlots = terminalEvaluatedProof ? "NONE" : canonicalParallelProofSlots,
                EvaluatedProofCount = canonicalEvaluatedProofCount,
                ReadyEdgeCount = canonicalReadyEdgeCount,
                ParallelProofCapacityRemaining = canonicalParallelCapacity,
                ParallelProofBlocker = canonicalParallelProofBlocker,
                NextParallelEdge = canonicalNextParallelEdge,
                ParallelPilotCapacity = canonicalParallelPilotCapacity,
                ConfiguredParallelSlots = canonicalConfiguredParallelSlots,
                ActiveParallelSlots = canonicalActiveParallelSlots,
                LatentParallelCapacity = canonicalLatentParallelCapacity,
                ExecutableParallelRemaining = canonicalExecutableParallelRemaining,
                ParallelPilotTargets = canonicalParallelPilotTargets,
                ActiveProofTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "active_proof_truth"), diskSession == null ? null : diskSession.ActiveProofTruth, "NONE"),
                ActiveSubmitSnapshot = FirstNonNone(ExtractDelimitedValue(executionReadback, "active_submit_snapshot"), diskSession == null ? null : diskSession.ActiveSubmitSnapshot, "NONE"),
                CandidateScanTruth = FirstNonNone(diskSession == null ? null : diskSession.CandidateScanTruth, ExtractDelimitedValue(executionReadback, "candidate_scan_truth"), "NONE"),
                NextParallelTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "next_parallel_truth"), diskSession == null ? null : diskSession.NextParallelTruth, "NONE"),
                EconomicPolicyTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "economic_policy_truth"), diskSession == null ? null : diskSession.EconomicPolicyTruth, "NONE"),
                TelegramDeliveryTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "telegram_delivery_truth"), diskSession == null ? null : diskSession.TelegramDeliveryTruth, "NONE"),
                TruthNamespaceVerdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "truth_namespace_verdict"), diskSession == null ? null : diskSession.TruthNamespaceVerdict, "UNKNOWN"),
                DecisionCardTruth = BuildSessionPrimaryTruth(diskSession == null ? null : diskSession.DecisionCardTruth, ExtractDelimitedValue(executionReadback, "decision_card_truth"), "NONE"),
                ShadowLearningTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "shadow_learning_truth"), diskSession == null ? null : diskSession.ShadowLearningTruth, "NONE"),
                CalibrationTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "calibration_truth"), diskSession == null ? null : diskSession.CalibrationTruth, "NONE"),
                MicrostructureTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "microstructure_truth"), diskSession == null ? null : diskSession.MicrostructureTruth, "NONE"),
                MainnetSimulatorTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "mainnet_simulator_truth"), diskSession == null ? null : diskSession.MainnetSimulatorTruth, "NONE"),
                OutcomeLabTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "outcome_lab_truth"), diskSession == null ? null : diskSession.OutcomeLabTruth, "NONE"),
                CleanScoreboardTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "clean_scoreboard_truth"), diskSession == null ? null : diskSession.CleanScoreboardTruth, "NONE"),
                NoTradeCorrectnessTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "no_trade_correctness_truth"), diskSession == null ? null : diskSession.NoTradeCorrectnessTruth, "NONE"),
                BestMissedOpportunityTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "best_missed_opportunity_truth"), diskSession == null ? null : diskSession.BestMissedOpportunityTruth, "NONE"),
                HeavyLoopTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "heavy_loop_truth"), diskSession == null ? null : diskSession.HeavyLoopTruth, "NONE"),
                LedgerIntegrityTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "ledger_integrity_truth"), diskSession == null ? null : diskSession.LedgerIntegrityTruth, "UNKNOWN"),
                NoLegalSlotRankedRejects = FirstNonNone(ExtractDelimitedValue(executionReadback, "no_legal_slot_ranked_rejects"), diskSession == null ? null : diskSession.NoLegalSlotRankedRejects, "NONE"),
                NearLegalEdgeTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "near_legal_edge_truth"), diskSession == null ? null : diskSession.NearLegalEdgeTruth, "NONE"),
                OosPassLowCostBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_pass_low_cost_board"), diskSession == null ? null : diskSession.OosPassLowCostBoard, "NONE"),
                OosPassMtcProximityBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_pass_mtc_proximity_board"), diskSession == null ? null : diskSession.OosPassMtcProximityBoard, "NONE"),
                NearLegalCostUnlockBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "near_legal_cost_unlock_board"), diskSession == null ? null : diskSession.NearLegalCostUnlockBoard, "NONE"),
                LiquidityFirstOosMinerBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "liquidity_first_oos_miner_board"), diskSession == null ? null : diskSession.LiquidityFirstOosMinerBoard, "NONE"),
                FalseNegativeProbationQueue = FirstNonNone(ExtractDelimitedValue(executionReadback, "false_negative_probation_queue"), diskSession == null ? null : diskSession.FalseNegativeProbationQueue, "NONE"),
                ExpectedMoveRealityBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "expected_move_reality_board"), diskSession == null ? null : diskSession.ExpectedMoveRealityBoard, "NONE"),
                EventStrengthQueueBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "event_strength_queue_board"), diskSession == null ? null : diskSession.EventStrengthQueueBoard, "NONE"),
                OosNearPassQueue = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_near_pass_queue"), diskSession == null ? null : diskSession.OosNearPassQueue, "NONE"),
                OosNearPassRepairBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_near_pass_repair_board"), diskSession == null ? null : diskSession.OosNearPassRepairBoard, "NONE"),
                SideCourtExecutionQueue = FirstNonNone(ExtractDelimitedValue(executionReadback, "side_court_execution_queue"), diskSession == null ? null : diskSession.SideCourtExecutionQueue, "NONE"),
                CostCompressionWatchlist = FirstNonNone(ExtractDelimitedValue(executionReadback, "cost_compression_watchlist"), diskSession == null ? null : diskSession.CostCompressionWatchlist, "NONE"),
                OosPassGapBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_pass_gap_board"), diskSession == null ? null : diskSession.OosPassGapBoard, "NONE"),
                OosFailDistributionBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_fail_distribution_board"), diskSession == null ? null : diskSession.OosFailDistributionBoard, "NONE"),
                OosFailOutcomeAuditBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_fail_outcome_audit_board"), diskSession == null ? null : diskSession.OosFailOutcomeAuditBoard, "NONE"),
                OosPassDryGateBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_pass_dry_gate_board"), diskSession == null ? null : diskSession.OosPassDryGateBoard, "NONE"),
                OosPassCardHydrationBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_pass_card_hydration_board"), diskSession == null ? null : diskSession.OosPassCardHydrationBoard, "NONE"),
                MarketRadarBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "market_radar_board"), diskSession == null ? null : diskSession.MarketRadarBoard, "UNKNOWN"),
                EventTriggerBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "event_trigger_board"), diskSession == null ? null : diskSession.EventTriggerBoard, "UNKNOWN"),
                BlockerBackoffBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "blocker_backoff_board"), diskSession == null ? null : diskSession.BlockerBackoffBoard, "UNKNOWN"),
                AdaptiveHorizonBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "adaptive_horizon_board"), diskSession == null ? null : diskSession.AdaptiveHorizonBoard, "UNKNOWN"),
                EvRankingBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "ev_ranking_board"), diskSession == null ? null : diskSession.EvRankingBoard, "UNKNOWN"),
                OutcomeLearningBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "outcome_learning_board"), diskSession == null ? null : diskSession.OutcomeLearningBoard, "UNKNOWN"),
                LiveSymbolAdmissionReason = FirstNonNone(ExtractDelimitedValue(executionReadback, "live_symbol_admission_reason"), diskSession == null ? null : diskSession.LiveSymbolAdmissionReason, "UNKNOWN"),
                OutcomeLabDueCount = FirstNonNone(ExtractDelimitedValue(executionReadback, "outcome_lab_due_count"), diskSession == null ? null : diskSession.OutcomeLabDueCount, "0"),
                OutcomeLabLastResult = FirstNonNone(ExtractDelimitedValue(executionReadback, "outcome_lab_last_result"), diskSession == null ? null : diskSession.OutcomeLabLastResult, "NONE"),
                CleanScoreboardByHorizon = FirstNonNone(ExtractDelimitedValue(executionReadback, "clean_scoreboard_by_horizon"), diskSession == null ? null : diskSession.CleanScoreboardByHorizon, "NONE"),
                HotLegacyNoiseVerdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "hot_legacy_noise_verdict"), diskSession == null ? null : diskSession.HotLegacyNoiseVerdict, "UNKNOWN"),
                FastHeavyLoopHealth = FirstNonNone(ExtractDelimitedValue(executionReadback, "fast_heavy_loop_health"), diskSession == null ? null : diskSession.FastHeavyLoopHealth, "UNKNOWN"),
                PriceSourceTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "price_source_truth"), diskSession == null ? null : diskSession.PriceSourceTruth, "UNKNOWN"),
                StaleOwnerTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "stale_owner_truth"), diskSession == null ? null : diskSession.StaleOwnerTruth, "UNKNOWN"),
                LegalSlotDryProofTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "legal_slot_dry_proof_truth"), diskSession == null ? null : diskSession.LegalSlotDryProofTruth, "UNKNOWN"),
                HealthStateTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "health_state_truth"), diskSession == null ? null : diskSession.HealthStateTruth, "UNKNOWN"),
                MicrostructureFillTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "microstructure_fill_truth"), diskSession == null ? null : diskSession.MicrostructureFillTruth, "UNKNOWN"),
                RiskSizingTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "risk_sizing_truth"), diskSession == null ? null : diskSession.RiskSizingTruth, "UNKNOWN"),
                CostForensicTruth = BuildSessionPrimaryTruth(diskSession == null ? null : diskSession.CostForensicTruth, ExtractDelimitedValue(executionReadback, "cost_forensic_truth"), "UNKNOWN"),
                MissedOpportunityTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "missed_opportunity_truth"), diskSession == null ? null : diskSession.MissedOpportunityTruth, "UNKNOWN"),
                PreCostAlphaBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "pre_cost_alpha_board"), diskSession == null ? null : diskSession.PreCostAlphaBoard, "UNKNOWN"),
                PostCostOpportunityBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "post_cost_opportunity_board"), diskSession == null ? null : diskSession.PostCostOpportunityBoard, "UNKNOWN"),
                ExpectationCalibrationBoard = FirstNonNone(ExtractDelimitedValue(executionReadback, "expectation_calibration_board"), diskSession == null ? null : diskSession.ExpectationCalibrationBoard, "UNKNOWN"),
                RejectDistributionTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "reject_distribution_truth"), diskSession == null ? null : diskSession.RejectDistributionTruth, "UNKNOWN"),
                OosFalseNegativeTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_false_negative_truth"), diskSession == null ? null : diskSession.OosFalseNegativeTruth, "UNKNOWN"),
                PriceScaleSanityTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "price_scale_sanity_truth"), diskSession == null ? null : diskSession.PriceScaleSanityTruth, "UNKNOWN"),
                MoneyPrinterReadinessTruth = FirstNonNone(ExtractDelimitedValue(executionReadback, "money_printer_readiness_truth"), diskSession == null ? null : diskSession.MoneyPrinterReadinessTruth, "UNKNOWN"),
                AlphaVerdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "alpha_verdict"), BuildDecisionCardFallbackAlphaVerdict(diskSession)),
                ExecutionVerdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "execution_verdict"), BuildDecisionCardFallbackExecutionVerdict(diskSession)),
                TradeVerdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "trade_verdict"), BuildDecisionCardFallbackTradeVerdict(diskSession)),
                CorrelationCapState = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.CorrelationCapState, ExtractDelimitedValue(executionReadback, "correlation_cap_state"), "NOT_EVALUATED"),
                FamilyCapState = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.FamilyCapState, ExtractDelimitedValue(executionReadback, "family_cap_state"), "NOT_EVALUATED"),
                MainnetLocked = canonicalMainnetLocked,
                PermanentAutonomyState = canonicalPermanentAutonomyState,
                PermanentAutonomyBlocker = canonicalPermanentAutonomyBlocker,
                PermanentAutonomyNextAction = canonicalPermanentAutonomyNext,
                PermanentAutonomyLastHealthyAtUtc = FirstNonNone(executionTruthDto == null || executionTruthDto.PermanentAutonomy == null ? null : executionTruthDto.PermanentAutonomy.LastHealthyAtUtc, ExtractDelimitedValue(executionReadback, "permanent_autonomy_last_healthy_at_utc"), executionTruthDto == null || executionTruthDto.SelfRun24h == null ? null : executionTruthDto.SelfRun24h.LastHealthyAtUtc, ExtractDelimitedValue(executionReadback, "self_run_24h_last_healthy_at_utc"), "NONE"),
                PermanentAutonomyRecoveryOwner = FirstNonNone(executionTruthDto == null || executionTruthDto.PermanentAutonomy == null ? null : executionTruthDto.PermanentAutonomy.RecoveryOwner, ExtractDelimitedValue(executionReadback, "permanent_autonomy_recovery_owner"), "NONE"),
                PermanentAutonomySafetySummary = FirstNonNone(executionTruthDto == null || executionTruthDto.PermanentAutonomy == null ? null : executionTruthDto.PermanentAutonomy.SafetySummary, ExtractDelimitedValue(executionReadback, "permanent_autonomy_safety_summary"), "NONE"),
                ExitLifecycleState = canonicalExitLifecycle,
                ProofOwnerEdgeId = suppressProofOwner ? "NONE" : canonicalProofOwnerEdgeRaw,
                ProofOwnerSymbol = suppressProofOwner ? "NONE" : FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ProofOwnerSymbol, executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofOwnerSymbol, ExtractDelimitedValue(executionReadback, "proof_owner_symbol"), "NONE"),
                ProofOwnerSide = suppressProofOwner ? "NONE" : FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ProofOwnerSide, executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofOwnerSide, ExtractDelimitedValue(executionReadback, "proof_owner_side"), "NONE"),
                ProofOwnerHorizon = suppressProofOwner ? "NONE" : FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ProofOwnerHorizon, executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofOwnerHorizon, ExtractDelimitedValue(executionReadback, "proof_owner_horizon"), "NONE"),
                ProofOwnerOrderId = suppressProofOwner ? "NONE" : FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ProofOwnerOrderId, executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofOwnerOrderId, ExtractDelimitedValue(executionReadback, "proof_owner_order_id"), "NONE"),
                ProofOwnerStatus = suppressProofOwner ? "NONE" : FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ProofOwnerStatus, executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofOwnerStatus, ExtractDelimitedValue(executionReadback, "proof_owner_status"), "NONE"),
                ProofOwnerEntryPrice = suppressProofOwner ? "0.00000000" : FirstNonNone(ExtractDelimitedValue(executionReadback, "proof_owner_entry_price"), diskSession == null ? null : FormatPriceTruthDecimal(diskSession.ProofOwnerEntryPrice), "0.00000000"),
                ProofOwnerMarkPrice = suppressProofOwner ? "0.00000000" : FirstNonNone(ExtractDelimitedValue(executionReadback, "proof_owner_mark_price"), diskSession == null ? null : FormatPriceTruthDecimal(diskSession.ProofOwnerMarkPrice), "0.00000000"),
                ProofOwnerPositionAmt = suppressProofOwner ? "0.00000000" : FirstNonNone(ExtractDelimitedValue(executionReadback, "exchange_position_amt"), diskSession == null ? null : FormatPriceTruthDecimal(diskSession.ProofOwnerPositionAmt), "0.00000000"),
                ExchangeUnrealizedPnl = suppressProofOwner ? "0.00000000" : FirstNonNone(ExtractDelimitedValue(executionReadback, "exchange_unrealized_pnl"), diskSession == null ? null : FormatPriceTruthDecimal(diskSession.ExchangeUnrealizedPnl), "0.00000000"),
                EntryLimitPrice = suppressProofOwner ? "0.00000000" : FirstNonNone(ExtractDelimitedValue(executionReadback, "entry_limit_price"), ExtractDelimitedValue(executionReadback, "proof_owner_entry_price"), diskSession == null ? null : FormatPriceTruthDecimal(diskSession.EntryLimitPrice), diskSession == null ? null : FormatPriceTruthDecimal(diskSession.ProofOwnerEntryPrice), "0.00000000"),
                ProofMonitorState = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorState, ExtractDelimitedValue(executionReadback, "proof_monitor_state"), "NONE"),
                ProofMonitorOwner = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorOwner, ExtractDelimitedValue(executionReadback, "proof_monitor_owner"), "NONE"),
                ProofMonitorApiCode = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorApiCode, ExtractDelimitedValue(executionReadback, "proof_monitor_api_code"), "NONE"),
                ProofMonitorErrorClass = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorErrorClass, ExtractDelimitedValue(executionReadback, "proof_monitor_error_class"), "NONE"),
                ProofMonitorApiMessage = BuildCanonicalProofMonitorApiMessage(
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorApiMessage, ExtractDelimitedValue(executionReadback, "proof_monitor_api_message"), "NONE"),
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorOwner, ExtractDelimitedValue(executionReadback, "proof_monitor_owner"), "NONE"),
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorApiCode, ExtractDelimitedValue(executionReadback, "proof_monitor_api_code"), "NONE"),
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorErrorClass, ExtractDelimitedValue(executionReadback, "proof_monitor_error_class"), "NONE"),
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorState, ExtractDelimitedValue(executionReadback, "proof_monitor_state"), "NONE")),
                ProofMonitorRetryAfterUtc = BuildCanonicalProofMonitorRetryAfterUtc(
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorRetryAfterUtc, ExtractDelimitedValue(executionReadback, "proof_monitor_retry_after_utc"), "NONE"),
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorState, ExtractDelimitedValue(executionReadback, "proof_monitor_state"), "NONE")),
                ProofMonitorPositionSafety = BuildCanonicalProofMonitorPositionSafety(
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorPositionSafety, ExtractDelimitedValue(executionReadback, "proof_monitor_position_safety"), "NONE"),
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorState, ExtractDelimitedValue(executionReadback, "proof_monitor_state"), "NONE"),
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorOwner, ExtractDelimitedValue(executionReadback, "proof_monitor_owner"), "NONE"),
                    FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ExitLifecycleState, executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.ExitLifecycleState, ExtractDelimitedValue(executionReadback, "exit_lifecycle_state"), "NONE")),
                ProofMonitorQueryHealth = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofMonitorQueryHealth, ExtractDelimitedValue(executionReadback, "proof_monitor_query_health"), "NONE"),
                ProofLifecycleHealth = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ProofLifecycleHealth, ExtractDelimitedValue(executionReadback, "proof_lifecycle_health"), "NONE"),
                OpenOrderReconciliationState = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.OpenOrderReconciliationState, executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.OpenOrderReconciliationState, ExtractDelimitedValue(executionReadback, "open_order_reconciliation_state"), "NO_OPEN_ORDER"),
                ProofHydrationState = canonicalProofHydration,
                ExchangeOpenPositionCount = exchangeOpenPositionCount,
                ExchangeOpenPositionsSummary = canonicalOpenPositionSummary,
                ExchangePositionReconciliationState = canonicalPositionReconciliation,
                ExchangeHistoryHydrationState = canonicalHistoryHydration,
                ExchangeHistoryLookbackUtc = FirstNonNone(executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.HistoryLookbackUtc, ExtractDelimitedValue(executionReadback, "exchange_history_lookback_utc"), "NONE"),
                ExchangeHistoryBlocker = canonicalHistoryBlocker,
                ExchangeOpenOrderCount = exchangeOpenOrderCount,
                ExchangeAccountOpenOrderSummary = canonicalOpenOrderSummary,
                StaleExitOrderId = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.StaleExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture), ExtractDelimitedValue(executionReadback, "stale_exit_order_id"), "0"),
                ActiveExitOrderId = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture), ExtractDelimitedValue(executionReadback, "active_exit_order_id"), "0"),
                ActiveExitOrderStatus = managedActiveProofExitPending && HasPositiveCount(managedActiveExitOrderId)
                    ? FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ActiveExitOrderStatus, ExtractDelimitedValue(executionReadback, "active_exit_order_status"), "EXIT_ORDER_PENDING")
                    : FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ActiveExitOrderStatus, ExtractDelimitedValue(executionReadback, "active_exit_order_status"), "NONE"),
                ExitRepairBlocker = FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.ExitRepairBlocker, ExtractDelimitedValue(executionReadback, "exit_repair_blocker"), "NONE"),
                EntryQualityVerdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "entry_quality_verdict"), executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.EntryQualityVerdict, executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.EntryQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"),
                EntryRootCause = BuildCurrentEntryRootCause(FirstNonNone(executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.EntryRootCause, executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.EntryRootCause, ExtractDelimitedValue(executionReadback, "entry_root_cause"), "ENTRY_QUALITY_NOT_PROVEN"), FirstNonNone(ExtractDelimitedValue(executionReadback, "entry_quality_verdict"), executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.EntryQualityVerdict, executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.EntryQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"), executionReadback, canonicalReadyEdgeCount),
                ProofScoreDelta = FirstNonNone(FormatNonZeroExecutionTruthDecimal(executionStatus == null ? 0m : executionStatus.ProofScoreDelta), ExtractDelimitedValue(executionReadback, "proof_score_delta"), "0.0000"),
                ConfidenceDelta = FirstNonNone(FormatNonZeroExecutionTruthDecimal(executionStatus == null ? 0m : executionStatus.ConfidenceDelta), ExtractDelimitedValue(executionReadback, "confidence_delta"), "0.0000"),
                RiskDelta = FirstNonNone(FormatNonZeroExecutionTruthDecimal(executionStatus == null ? 0m : executionStatus.RiskDelta), ExtractDelimitedValue(executionReadback, "risk_delta"), "0.0000"),
                FamilyStatus = FirstNonNone(executionStatus == null ? null : executionStatus.FamilyStatus, ExtractDelimitedValue(executionReadback, "family_status"), ExtractDelimitedValue(executionReadback, "last_proof_family_status"), "NONE"),
                NextFamilyAction = FirstNonNone(executionStatus == null ? null : executionStatus.NextFamilyAction, ExtractDelimitedValue(executionReadback, "next_family_action"), "NONE"),
                AllocationChange = FirstNonNone(executionStatus == null ? null : executionStatus.AllocationChange, ExtractDelimitedValue(executionReadback, "allocation_change"), ExtractDelimitedValue(executionReadback, "last_proof_allocation_change"), "NONE"),
                CapitalGrowthState = NormalizeFastMakerPilotState(FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.State, ExtractDelimitedValue(executionReadback, "capital_growth_state"), "CAPITAL_GROWTH_TARGET_BLOCKED_BY_GATES"), executionReadback),
                WeeklyGrowthTargetPct = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.WeeklyTargetPct), ExtractDelimitedValue(executionReadback, "weekly_growth_target_pct"), "5.0000"),
                DailyGrowthTargetPct = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.DailyTargetPct), ExtractDelimitedValue(executionReadback, "daily_growth_target_pct"), "0.6975"),
                MonthlyProjectedGrowthPct = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.MonthlyProjectedPct), ExtractDelimitedValue(executionReadback, "monthly_projected_growth_pct"), "23.5650"),
                FeeModelVersion = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.FeeModelVersion, executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.FeeModelVersion, ExtractDelimitedValue(executionReadback, "fee_model_version"), "BINANCE_FUTURES_ACCOUNT_FEE_V1"),
                FeeSource = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.FeeSource, executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.FeeSource, ExtractDelimitedValue(executionReadback, "fee_source"), "ACCOUNT_FEE_TIER_REGULAR_USER_BNB_10_OFF"),
                BnbFeeDiscountPct = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.BnbFeeDiscountPct), ExtractDelimitedValue(executionReadback, "bnb_fee_discount_pct"), "10.0000"),
                MakerFeeRate = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthRate(executionTruthDto.ActiveCandidate.Cost.MakerFeeRate), ExtractDelimitedValue(executionReadback, "maker_fee_rate"), "0.000180"),
                TakerFeeRate = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthRate(executionTruthDto.ActiveCandidate.Cost.TakerFeeRate), ExtractDelimitedValue(executionReadback, "taker_fee_rate"), "0.000450"),
                RoundTripTakerFeeBps = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.Cost.RoundTripTakerFeeBps), ExtractDelimitedValue(executionReadback, "round_trip_taker_fee_bps"), "9.0000"),
                AnalysisMarket = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.AnalysisMarket, ExtractDelimitedValue(executionReadback, "analysis_market"), "MAINNET_PUBLIC_DATA"),
                ExecutionMarket = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.ExecutionMarket, ExtractDelimitedValue(executionReadback, "execution_market"), "TESTNET_ONLY_MAINNET_LOCKED"),
                CapitalGrowthRequiredState = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.RequiredState, ExtractDelimitedValue(executionReadback, "capital_growth_required_state"), "PROVE_EDGE_AFTER_MAINNET_FEES_BEFORE_ANY_SCALE"),
                CapitalGrowthBlocker = BuildCurrentCapitalGrowthBlocker(FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.GrowthBlocker, ExtractDelimitedValue(executionReadback, "capital_growth_blocker"), "NONE"), executionReadback, canonicalReadyEdgeCount),
                CapitalGrowthNextAction = BuildCapitalGrowthNextAction(
                    canonicalReadyEdgeCount,
                    BuildCurrentCapitalGrowthBlocker(FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.GrowthBlocker, ExtractDelimitedValue(executionReadback, "capital_growth_blocker"), "NONE"), executionReadback, canonicalReadyEdgeCount),
                    NormalizeFastMakerPilotNextAction(FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.GrowthNextAction, ExtractDelimitedValue(executionReadback, "capital_growth_next_action"), "FIX_EXACT_BLOCKER"), executionReadback)),
                CapitalGrowthCandidate = canonicalCurrentTarget,
                CapitalGrowthCandidateMtc = canonicalCurrentMtc,
                CapitalGrowthRequiredMtc = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.CandidateMoveToCostRequired), ExtractDelimitedValue(executionReadback, "capital_growth_required_mtc"), "0.0000"),
                CapitalGrowthCandidateWeeklyPct = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.CandidateWeeklyGrowthPct), ExtractDelimitedValue(executionReadback, "capital_growth_candidate_weekly_pct"), "0.0000"),
                CapitalGrowthWeeklyGapPct = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.WeeklyTargetGapPct), ExtractDelimitedValue(executionReadback, "capital_growth_weekly_gap_pct"), "5.0000"),
                BestFeeRoute = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.BestFeeRoute, ExtractDelimitedValue(executionReadback, "best_fee_route"), "NONE"),
                BestFeeRouteSymbol = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.BestFeeRouteSymbol, ExtractDelimitedValue(executionReadback, "best_fee_route_symbol"), "NONE"),
                BestFeeRouteStyle = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.BestFeeRouteStyle, ExtractDelimitedValue(executionReadback, "best_fee_route_style"), "NONE"),
                BestFeeRouteRoundTripFeeBps = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.BestFeeRouteRoundTripFeeBps), ExtractDelimitedValue(executionReadback, "best_fee_route_round_trip_fee_bps"), "0.0000"),
                NativeTakerRoundTripFeeBps = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.NativeTakerRoundTripFeeBps), ExtractDelimitedValue(executionReadback, "native_taker_round_trip_fee_bps"), "0.0000"),
                FeeRouteSavingsBps = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.FeeRouteSavingsBps), ExtractDelimitedValue(executionReadback, "fee_route_savings_bps"), "0.0000"),
                FeeRouteProjectionState = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.FeeRouteProjectionState, ExtractDelimitedValue(executionReadback, "fee_route_projection_state"), "NONE"),
                FeeRouteBlocker = NormalizeFastMakerPilotBlocker(FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.FeeRouteBlocker, ExtractDelimitedValue(executionReadback, "fee_route_blocker"), "NONE"), executionReadback),
                ExecutionPolicy = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.ExecutionPolicy, ExtractDelimitedValue(executionReadback, "execution_policy"), "POST_ONLY_MAKER_FIRST"),
                QuoteRouteUniverse = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.QuoteRouteUniverse, ExtractDelimitedValue(executionReadback, "quote_route_universe"), "USDT,USDC"),
                BestExecutionRoute = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.BestExecutionRoute, ExtractDelimitedValue(executionReadback, "best_execution_route"), "NONE"),
                BestExecutionSymbol = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.BestExecutionSymbol, ExtractDelimitedValue(executionReadback, "best_execution_symbol"), "NONE"),
                BestExecutionQuote = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.BestExecutionQuote, ExtractDelimitedValue(executionReadback, "best_execution_quote"), "NONE"),
                BestExecutionOrderStyle = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.BestExecutionOrderStyle, ExtractDelimitedValue(executionReadback, "best_execution_order_style"), "NONE"),
                MakerExpectedNet = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.MakerExpectedNet), ExtractDelimitedValue(executionReadback, "maker_expected_net"), "0.0000"),
                TakerExpectedNet = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : FormatExecutionTruthDecimal(executionTruthDto.CapitalGrowthGovernor.TakerExpectedNet), ExtractDelimitedValue(executionReadback, "taker_expected_net"), "0.0000"),
                MakerFillProbability = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.MakerFillProbability, ExtractDelimitedValue(executionReadback, "maker_fill_probability"), "UNPROVEN"),
                MakerRouteProofState = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.MakerRouteProofState, ExtractDelimitedValue(executionReadback, "maker_route_proof_state"), "MAKER_ROUTE_PROOF_REQUIRED"),
                MakerRouteObservedSamples = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.MakerRouteObservedSamples.ToString(System.Globalization.CultureInfo.InvariantCulture), ExtractDelimitedValue(executionReadback, "maker_route_observed_samples"), "0"),
                MakerRouteRequiredSamples = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.MakerRouteRequiredSamples.ToString(System.Globalization.CultureInfo.InvariantCulture), ExtractDelimitedValue(executionReadback, "maker_route_required_samples"), "10"),
                MakerRouteProofBlocker = NormalizeFastMakerPilotBlocker(FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.MakerRouteProofBlocker, ExtractDelimitedValue(executionReadback, "maker_route_proof_blocker"), "MAKER_FILL_PROBABILITY_NOT_PROVEN"), executionReadback),
                MakerRouteNextAction = NormalizeFastMakerPilotNextAction(FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.MakerRouteNextAction, ExtractDelimitedValue(executionReadback, "maker_route_next_action"), "COLLECT_MAKER_ROUTE_PROOF"), executionReadback),
                FastMakerPrecheckState = canonicalFastMakerPrecheckState,
                FastMakerPrecheckBlocker = canonicalFastMakerPrecheckBlocker,
                MakerPilotPolicy = FirstNonNone(ExtractDelimitedValue(executionReadback, "maker_pilot_policy"), "POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT"),
                MakerFillMonitorState = canonicalMakerFillMonitorState,
                MakerOrderTtlSec = FirstNonNone(ExtractDelimitedValue(executionReadback, "maker_order_ttl_sec"), "180"),
                TakerFallbackAllowed = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.TakerFallbackAllowed, ExtractDelimitedValue(executionReadback, "taker_fallback_allowed"), "FALSE"),
                TakerFallbackReason = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.TakerFallbackReason, ExtractDelimitedValue(executionReadback, "taker_fallback_reason"), "TAKER_REQUIRES_POSITIVE_NET_AND_URGENCY_PROOF"),
                RouteSelectionState = FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.RouteSelectionState, ExtractDelimitedValue(executionReadback, "route_selection_state"), "NONE"),
                RouteSelectionAction = NormalizeFastMakerPilotNextAction(FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.RouteSelectionAction, ExtractDelimitedValue(executionReadback, "route_selection_action"), "NONE"), executionReadback),
                RouteSelectionBlocker = NormalizeFastMakerPilotBlocker(FirstNonNone(executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.RouteSelectionBlocker, ExtractDelimitedValue(executionReadback, "route_selection_blocker"), "NONE"), executionReadback),
                EdgePowerScore = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null ? null : executionTruthDto.ActiveCandidate.EdgePowerScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture), ExtractDelimitedValue(executionReadback, "edge_power_score"), "0.0000"),
                MoveToCostRatio = canonicalMoveToCostRatioForEconomics,
                CostGross = canonicalCostGrossForEconomics,
                MaxCostGross = canonicalMaxCostGrossForEconomics,
                ProofLearningLane = FirstNonNone(ExtractDelimitedValue(executionReadback, "proof_learning_lane"), "TESTNET_PROOF_LEARNING_WAITING_FOR_SLOT"),
                ProofLearningRotationResult = FirstNonNone(ExtractDelimitedValue(executionReadback, "proof_learning_rotation_result"), "NONE"),
                ProofLearningRotationRejects = FirstNonNone(ExtractDelimitedValue(executionReadback, "proof_learning_rotation_rejects"), "NONE"),
                ProofLearningNoLegalCurrent = FirstNonNone(ExtractDelimitedValue(executionReadback, "proof_learning_no_legal_current"), "NONE"),
                ProofLearningNoLegalRequired = FirstNonNone(ExtractDelimitedValue(executionReadback, "proof_learning_no_legal_required"), "net>=0.06,mtc>=3,maker,live_pass,no_trade_wins"),
                LiveSymbolAdmissionVerdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "live_symbol_admission_verdict"), "UNKNOWN"),
                LiveSymbolAdmissionBlocker = FirstNonNone(ExtractDelimitedValue(executionReadback, "live_symbol_admission_blocker"), "NONE"),
                LiveSymbolAdmissionSymbol = FirstNonNone(ExtractDelimitedValue(executionReadback, "live_symbol_admission_symbol"), ExtractDelimitedValue(executionReadback, "symbol"), "NONE"),
                LiveSymbolAdmissionAverage = FirstNonNone(ExtractDelimitedValue(executionReadback, "live_symbol_admission_avg"), "0.0000"),
                LiveSymbolAdmissionCount = FirstNonNone(ExtractDelimitedValue(executionReadback, "live_symbol_admission_count"), "0"),
                CleanRegimeState = FirstNonNone(ExtractDelimitedValue(executionReadback, "clean_regime_state"), "UNKNOWN"),
                CleanSymbolAdmissionAverage = FirstNonNone(ExtractDelimitedValue(executionReadback, "clean_symbol_admission_avg_fl"), "0.0000"),
                CleanSymbolAdmissionCount = FirstNonNone(ExtractDelimitedValue(executionReadback, "clean_symbol_admission_count"), "0"),
                ExpectedHoldHours = FirstNonNone(ExtractDelimitedValue(executionReadback, "expected_hold_hours"), "0.0000"),
                ExpectedNetPerHour = FirstNonNone(ExtractDelimitedValue(executionReadback, "expected_net_per_hour"), "0.0000"),
                FullyLoadedNet = canonicalFullyLoadedNetForEconomics,
                CostStackBps = canonicalCostStackForEconomics,
                MakerFillScore = FirstNonNone(ExtractDelimitedValue(executionReadback, "maker_fill_score"), ExtractDelimitedValue(executionReadback, "maker_fill_probability"), "0.0000"),
                ProfitVelocityScore = FirstNonNone(ExtractDelimitedValue(executionReadback, "profit_velocity_score"), "0.000000"),
                EdgeSelectionModel = FirstNonNone(ExtractDelimitedValue(executionReadback, "edge_selection_model"), "PROFIT_VELOCITY"),
                MoveToCostRequired = canonicalMoveToCostRequiredForEconomics,
                MtcGapToPriority = BuildMtcGapToPriority(
                    canonicalMoveToCostRatioForEconomics,
                    canonicalMoveToCostRequiredForEconomics,
                    ExtractDelimitedValue(executionReadback, "mtc_gap_to_priority")),
                MtcRepairOwner = BuildMtcRepairOwner(
                    canonicalMoveToCostRatioForEconomics,
                    canonicalMoveToCostRequiredForEconomics,
                    ExtractDelimitedValue(executionReadback, "mtc_repair_owner")),
                ExpectedMoveBps = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.Cost.ExpectedMoveBps), ExtractDelimitedValue(executionReadback, "expected_move_bps"), "0.0000"),
                TotalCostBps = FirstNonNone(useDecisionCardEconomics ? canonicalCardTotalCostBps : null, executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.Cost.TotalCostBps), ExtractDelimitedValue(executionReadback, "total_cost_bps"), "0.0000"),
                MtcTier = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.MtcTier, ExtractDelimitedValue(executionReadback, "mtc_tier"), "NONE"),
                ThinTradeVerdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "thin_trade_verdict"), "NONE"),
                CostBlockerComponent = canonicalCostBlocker,
                CostRepairAction = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.CostRepairAction, ExtractDelimitedValue(executionReadback, "cost_repair_action"), "NONE"),
                MakerPossible = NormalizeFastMakerPilotMakerPossible(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.MakerPossible.ToString().ToLowerInvariant(), ExtractDelimitedValue(executionReadback, "maker_possible"), "false"), executionReadback),
                MakerRepairAllowed = NormalizeFastMakerPilotMakerRepairAllowed(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.MakerRepairAllowed.ToString().ToLowerInvariant(), ExtractDelimitedValue(executionReadback, "maker_repair_allowed"), "false"), executionReadback),
                MakerRepairBlocker = NormalizeFastMakerPilotMakerRepairBlocker(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.MakerRepairBlocker, ExtractDelimitedValue(executionReadback, "maker_repair_blocker"), "NONE"), executionReadback),
                MakerVsTakerVerdict = NormalizeFastMakerPilotMakerVsTakerVerdict(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.MakerVsTakerVerdict, ExtractDelimitedValue(executionReadback, "maker_vs_taker_verdict"), "NONE"), executionReadback),
                CurrentHorizon = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.CurrentHorizon, ExtractDelimitedValue(executionReadback, "current_horizon"), "NONE"),
                MutatedHorizon = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.MutatedHorizon, ExtractDelimitedValue(executionReadback, "mutated_horizon"), "NONE"),
                CurrentMtc = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.Cost.CurrentMtc), ExtractDelimitedValue(executionReadback, "current_mtc"), "0.0000"),
                MutatedMtc = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.Cost.MutatedMtc), ExtractDelimitedValue(executionReadback, "mutated_mtc"), "0.0000"),
                HorizonMutationResult = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.HorizonMutationResult, ExtractDelimitedValue(executionReadback, "horizon_mutation_result"), "NONE"),
                LowCostSymbolRank = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Cost.LowCostSymbolRank), ExtractDelimitedValue(executionReadback, "low_cost_symbol_rank"), "0"),
                LiquidityRank = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Cost.LiquidityRank), ExtractDelimitedValue(executionReadback, "liquidity_rank"), "0"),
                SpreadRank = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Cost.SpreadRank), ExtractDelimitedValue(executionReadback, "spread_rank"), "0"),
                SlippageRank = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Cost.SlippageRank), ExtractDelimitedValue(executionReadback, "slippage_rank"), "0"),
                Top10ByMtc = CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.Top10ByMtc, ExtractDelimitedValue(executionReadback, "top_10_by_mtc"), "NONE"), 1, 140),
                Top10ByProfitVelocity = CompactExecutionTruthBoard(FirstNonNone(ExtractDelimitedValue(executionReadback, "top_10_by_profit_velocity"), "NONE"), 1, 140),
                Top10ByFullyLoadedNet = CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.Top10ByFullyLoadedNet, ExtractDelimitedValue(executionReadback, "top_10_by_fully_loaded_net"), "NONE"), 1, 140),
                Top10LowestCost = CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.Top10LowestCost, ExtractDelimitedValue(executionReadback, "top_10_lowest_cost"), "NONE"), 1, 140),
                Top10ClosestToEdge = CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.Top10ClosestToEdge, ExtractDelimitedValue(executionReadback, "top_10_closest_to_testnet_edge"), "NONE"), 1, 140),
                Top10LowestRisk = CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.Top10LowestRisk, ExtractDelimitedValue(executionReadback, "top_10_lowest_risk"), "NONE"), 1, 140),
                Top10BestGrowth = CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.Top10BestGrowth, ExtractDelimitedValue(executionReadback, "top_10_best_growth"), "NONE"), 1, 140),
                BestByHorizon = CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.BestByHorizon, ExtractDelimitedValue(executionReadback, "best_by_horizon"), "NONE"), 1, 140),
                BestBySide = CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.BestBySide, ExtractDelimitedValue(executionReadback, "best_by_side"), "NONE"), 1, 140),
                BestOverallEdge = exchangePositionsOpen ? "BLOCKED_BY_EXCHANGE_POSITIONS" : CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.BestOverallEdge, ExtractDelimitedValue(executionReadback, "best_overall_edge"), "NONE"), 1, 140),
                FullMarketSelectorState = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.FullMarketSelectorState, ExtractDelimitedValue(executionReadback, "full_market_selector_state"), "NONE"),
                MarketCostDeadProof = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.MarketCostDeadProof, ExtractDelimitedValue(executionReadback, "market_cost_dead_proof"), "NONE"),
                MultiEdgePoolState = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.State, ExtractDelimitedValue(executionReadback, "multi_edge_pool_state"), "NONE"),
                MultiEdgePoolCandidates = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.CandidateCount), "0"),
                MultiEdgePoolBest = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.BestEdgeId, "NONE"),
                MultiEdgePoolTopCandidates = CompactExecutionTruthBoard(FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.TopCandidates, "NONE"), 1, 140),
                MultiEdgePoolTopEdge = canonicalTopEdge,
                MultiEdgePoolTopOosEligibleEdge = exchangePositionsOpen ? "BLOCKED_BY_EXCHANGE_POSITIONS" : FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.TopOosEligibleEdge, ExtractDelimitedValue(executionReadback, "multi_edge_pool_top_oos_eligible_edge"), "NONE"),
                MultiEdgePoolTopOosPassEdge = exchangePositionsOpen ? "BLOCKED_BY_EXCHANGE_POSITIONS" : FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.TopOosPassEdge, ExtractDelimitedValue(executionReadback, "multi_edge_pool_top_oos_pass_edge"), "NONE"),
                MultiEdgePoolBestLong = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.BestLong, ExtractDelimitedValue(executionReadback, "multi_edge_pool_best_long"), "NONE"),
                MultiEdgePoolBestShort = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.BestShort, ExtractDelimitedValue(executionReadback, "multi_edge_pool_best_short"), "NONE"),
                MultiEdgePoolBlockedByOos = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.BlockedByOosCount), ExtractDelimitedValue(executionReadback, "multi_edge_pool_blocked_by_oos_count"), "0"),
                MultiEdgePoolBlockedByCost = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.BlockedByCostCount), ExtractDelimitedValue(executionReadback, "multi_edge_pool_blocked_by_cost_count"), "0"),
                MultiEdgePoolBlockedByExecution = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.BlockedByExecutionCount), ExtractDelimitedValue(executionReadback, "multi_edge_pool_blocked_by_execution_count"), "0"),
                MultiEdgePoolBlockedByDecay = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.BlockedByDecayCount), ExtractDelimitedValue(executionReadback, "multi_edge_pool_blocked_by_decay_count"), "0"),
                MultiEdgePoolBlockedBySizing = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.BlockedBySizingCount), ExtractDelimitedValue(executionReadback, "multi_edge_pool_blocked_by_sizing_count"), "0"),
                MultiEdgePoolCooldownFamilyCount = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.CooldownFamilyCount), ExtractDelimitedValue(executionReadback, "multi_edge_pool_cooldown_family_count"), "0"),
                MultiEdgePoolFailedFamilyCount = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : FormatExecutionTruthInt(executionTruthDto.MultiEdgePool.FailedFamilyCount), ExtractDelimitedValue(executionReadback, "multi_edge_pool_failed_family_count"), "0"),
                MultiEdgePoolRotationTarget = FirstNonNone(executionTruthDto == null || executionTruthDto.MultiEdgePool == null ? null : executionTruthDto.MultiEdgePool.RotationTarget, ExtractDelimitedValue(executionReadback, "multi_edge_pool_rotation_target"), "NONE"),
                PriceFeedVerdict = FirstNonNone(executionTruthDto == null || executionTruthDto.PriceFeed == null ? null : executionTruthDto.PriceFeed.Verdict, ExtractDelimitedValue(executionReadback, "price_feed_verdict"), "NONE"),
                PriceFeedBlocker = FirstNonNone(executionTruthDto == null || executionTruthDto.PriceFeed == null ? null : executionTruthDto.PriceFeed.ExactBlocker, ExtractDelimitedValue(executionReadback, "price_feed_blocker"), "NONE"),
                SizingVerdict = FirstNonNone(executionTruthDto == null || executionTruthDto.Sizing == null ? null : executionTruthDto.Sizing.Verdict, ExtractDelimitedValue(executionReadback, "sizing_verdict"), "NONE"),
                SizingExactBlocker = FirstNonNone(executionTruthDto == null || executionTruthDto.Sizing == null ? null : executionTruthDto.Sizing.ExactBlocker, ExtractDelimitedValue(executionReadback, "sizing_exact_blocker"), "NONE"),
                TradabilityStatus = FirstNonNone(executionTruthDto == null || executionTruthDto.Sizing == null ? null : executionTruthDto.Sizing.TradabilityStatus, ExtractDelimitedValue(executionReadback, "tradability_status"), "NONE"),
                RiskScore = FirstNonNone(executionTruthDto == null || executionTruthDto.Risk == null ? null : FormatExecutionTruthDecimal(executionTruthDto.Risk.RiskScore), ExtractDelimitedValue(executionReadback, "risk_score"), "0.0000"),
                ConfidenceScore = FirstNonNone(executionTruthDto == null || executionTruthDto.Risk == null ? null : FormatExecutionTruthDecimal(executionTruthDto.Risk.ConfidenceScore), ExtractDelimitedValue(executionReadback, "confidence_score"), "0.0000"),
                ProofScore = FirstNonNone(executionTruthDto == null || executionTruthDto.Risk == null ? null : FormatExecutionTruthDecimal(executionTruthDto.Risk.ProofScore), ExtractDelimitedValue(executionReadback, "proof_score"), "0.0000"),
                RecommendedPositionSize = FirstNonNone(
                    executionTruthDto == null || executionTruthDto.Leverage == null ? null : FormatNonZeroExecutionTruthDecimal(executionTruthDto.Leverage.RecommendedPositionSize),
                    FirstPositiveExecutionTruthDecimal(
                        ExtractDelimitedValue(executionReadback, "recommended_position_size"),
                        ExtractDelimitedValue(executionReadback, "size_usdt"),
                        ExtractDelimitedValue(executionReadback, "expected_card_size_usdt"),
                        ExtractDelimitedValue(diskSession == null ? null : diskSession.RiskSizingTruth, "size_usdt"),
                        ExtractDelimitedValue(diskSession == null ? null : diskSession.DecisionCardTruth, "size_usdt"),
                        ExtractDelimitedValue(diskSession == null ? null : diskSession.CandidateScanTruth, "size_usdt")),
                    "0.0000"),
                RecommendedPositionSizeUsd = FirstNonNone(
                    executionTruthDto == null || executionTruthDto.Leverage == null ? null : FormatNonZeroExecutionTruthDecimal(executionTruthDto.Leverage.RecommendedPositionSizeUsd),
                    FirstPositiveExecutionTruthDecimal(
                        ExtractDelimitedValue(executionReadback, "recommended_position_size_usd"),
                        ExtractDelimitedValue(executionReadback, "recommended_position_size_usd_val")),
                    "0.0000"),
                RecommendedPositionSizeRaw = FirstNonNone(
                    executionTruthDto == null || executionTruthDto.Leverage == null ? null : FormatNonZeroExecutionTruthDecimal(executionTruthDto.Leverage.RecommendedPositionSizeRaw),
                    FirstPositiveExecutionTruthDecimal(
                        ExtractDelimitedValue(executionReadback, "recommended_position_size_raw"),
                        ExtractDelimitedValue(executionReadback, "recommended_position_size_raw_val")),
                    "0.0000"),
                AllocationScore = FirstNonNone(
                    executionTruthDto == null || executionTruthDto.Leverage == null ? null : FormatNonZeroExecutionTruthDecimal(executionTruthDto.Leverage.AllocationScore),
                    FirstPositiveExecutionTruthDecimal(
                        ExtractDelimitedValue(executionReadback, "allocation_score"),
                        ExtractDelimitedValue(executionReadback, "allocation_score_val")),
                    "0.0000"),
                RecommendedLeverage = FirstNonNone(
                    executionTruthDto == null || executionTruthDto.Leverage == null ? null : FormatNonZeroExecutionTruthDecimal(executionTruthDto.Leverage.RecommendedLeverage),
                    FirstPositiveExecutionTruthDecimal(
                        ExtractDelimitedValue(executionReadback, "recommended_leverage"),
                        ExtractDelimitedValue(diskSession == null ? null : diskSession.RiskSizingTruth, "leverage"),
                        ExtractDelimitedValue(diskSession == null ? null : diskSession.DecisionCardTruth, "recommended_leverage"),
                        ExtractDelimitedValue(diskSession == null ? null : diskSession.CandidateScanTruth, "leverage")),
                    "0.0000"),
                SizeReason = FirstNonNone(executionTruthDto == null || executionTruthDto.Leverage == null ? null : executionTruthDto.Leverage.SizeReason, ExtractDelimitedValue(executionReadback, "size_reason"), "NONE"),
                LeverageReason = FirstNonNone(executionTruthDto == null || executionTruthDto.Leverage == null ? null : executionTruthDto.Leverage.LeverageReason, ExtractDelimitedValue(executionReadback, "leverage_reason"), "NONE"),
                DynamicSchedulerState = FirstNonNone(executionTruthDto == null || executionTruthDto.Scheduler == null ? null : executionTruthDto.Scheduler.State, ExtractDelimitedValue(executionReadback, "dynamic_scheduler_state"), "NONE"),
                WorkersByLane = FirstNonNone(executionTruthDto == null || executionTruthDto.Scheduler == null ? null : executionTruthDto.Scheduler.WorkersByLane, ExtractDelimitedValue(executionReadback, "workers_by_lane"), "NONE"),
                NextResourceShift = FirstNonNone(executionTruthDto == null || executionTruthDto.Scheduler == null ? null : executionTruthDto.Scheduler.NextResourceShift, ExtractDelimitedValue(executionReadback, "next_resource_shift"), "NONE"),
                ExecutionFeasible = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null ? null : executionTruthDto.ActiveCandidate.ExecutionFeasible.ToString().ToLowerInvariant(), ExtractDelimitedValue(executionReadback, "execution_feasible"), "false"),
                ExecutionFeasibilityBlocker = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null ? null : executionTruthDto.ActiveCandidate.ExecutionFeasibilityBlocker, ExtractDelimitedValue(executionReadback, "execution_feasibility_blocker"), !truthFresh ? publicBlocker : refreshBlocker),
                CombinedGatePassProbability = FirstNonNone(ExtractDelimitedValue(executionReadback, "combined_gate_pass_probability"), "0.0000"),
                OosStatus = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.OosStatus, ExtractDelimitedValue(executionReadback, "oos_status"), "NONE"),
                OosSubtype = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.OosSubtype, ExtractDelimitedValue(executionReadback, "oos_subtype"), "NONE"),
                RequiredMoreDataIfLimited = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.RequiredMoreDataIfLimited, ExtractDelimitedValue(executionReadback, "required_more_data_if_limited"), "NONE"),
                OosHistoricalSamples = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Oos.HistoricalSamples), ExtractDelimitedValue(executionReadback, "oos_historical_samples"), "0"),
                OosTrainSamples = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Oos.TrainSamples), ExtractDelimitedValue(executionReadback, "oos_train_samples"), "0"),
                OosValidationSamples = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Oos.ValidationSamples), ExtractDelimitedValue(executionReadback, "oos_validation_samples"), "0"),
                OosSamples = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Oos.OosSamples), ExtractDelimitedValue(executionReadback, "oos_samples"), "0"),
                OosRecentSamples = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Oos.RecentSamples), ExtractDelimitedValue(executionReadback, "oos_recent_samples"), "0"),
                OosRegimeSamples = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Oos.RegimeSamples), ExtractDelimitedValue(executionReadback, "oos_regime_samples"), "0"),
                OosDataReady = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.DataReady.ToString().ToLowerInvariant(), ExtractDelimitedValue(executionReadback, "oos_data_ready"), "false"),
                OosEtaCycles = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.Oos.EstimatedCyclesToReady), ExtractDelimitedValue(executionReadback, "oos_eta_cycles"), "0"),
                OosExactMissingReason = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.ExactMissingReason, ExtractDelimitedValue(executionReadback, "oos_exact_missing_reason"), "NONE"),
                OosFinality = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.OosFinality, ExtractDelimitedValue(executionReadback, "oos_finality"), "NOT_FINAL"),
                OosFailureReason = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.FailureReason, ExtractDelimitedValue(executionReadback, "oos_failure_reason"), "NONE"),
                OosFamilyCooldownStatus = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.FamilyCooldownStatus, ExtractDelimitedValue(executionReadback, "oos_family_cooldown_status"), "NONE"),
                NextOosAction = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.NextOosAction, ExtractDelimitedValue(executionReadback, "next_oos_action"), "RUN_PRIORITY_OOS"),
                SideCourtVerdict = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : executionTruthDto.ActiveCandidate.SideCourt.SideCourtVerdict, ExtractDelimitedValue(executionReadback, "side_court_verdict"), "SIDE_COURT_NOT_REQUIRED"),
                LongOosScore = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.SideCourt.LongOosScore), ExtractDelimitedValue(executionReadback, "long_oos_score"), "0.0000"),
                ShortOosScore = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.SideCourt.ShortOosScore), ExtractDelimitedValue(executionReadback, "short_oos_score"), "0.0000"),
                NoTradeScore = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.SideCourt.NoTradeScore), ExtractDelimitedValue(executionReadback, "no_trade_score"), "0.0000"),
                LongStability = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.SideCourt.LongStability), ExtractDelimitedValue(executionReadback, "long_stability"), "0.0000"),
                ShortStability = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.SideCourt.ShortStability), ExtractDelimitedValue(executionReadback, "short_stability"), "0.0000"),
                SideFlipCount = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : FormatExecutionTruthInt(executionTruthDto.ActiveCandidate.SideCourt.SideFlipCount), ExtractDelimitedValue(executionReadback, "side_flip_count"), "0"),
                SideConfidence = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : FormatExecutionTruthDecimal(executionTruthDto.ActiveCandidate.SideCourt.SideConfidence), ExtractDelimitedValue(executionReadback, "side_confidence"), "0.0000"),
                BestStableSide = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : executionTruthDto.ActiveCandidate.SideCourt.BestStableSide, ExtractDelimitedValue(executionReadback, "best_stable_side"), "NONE"),
                BestStableHorizon = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : executionTruthDto.ActiveCandidate.SideCourt.BestStableHorizon, ExtractDelimitedValue(executionReadback, "best_stable_horizon"), "NONE"),
                SideInstabilityReason = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : executionTruthDto.ActiveCandidate.SideCourt.SideInstabilityReason, ExtractDelimitedValue(executionReadback, "side_instability_reason"), "NONE"),
                NextSideAction = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.SideCourt == null ? null : executionTruthDto.ActiveCandidate.SideCourt.NextSideAction, ExtractDelimitedValue(executionReadback, "next_side_action"), "NONE"),
                OosRescuePossible = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_rescue_possible"), ExtractDelimitedValue(executionReadback, "oos_can_rescue"), "false"),
                OosRescueAction = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_rescue_action"), ExtractDelimitedValue(executionReadback, "oos_repair_action"), "NONE"),
                OosRescueVerdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "oos_rescue_verdict"), "NONE"),
                PriorityCandidate = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.PriorityCandidate.ToString().ToLowerInvariant(), ExtractDelimitedValue(executionReadback, "priority_candidate"), "false"),
                EliteCandidate = FirstNonNone(executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null ? null : executionTruthDto.ActiveCandidate.Cost.EliteCandidate.ToString().ToLowerInvariant(), ExtractDelimitedValue(executionReadback, "elite_candidate"), "false"),
                BestDirectionalCandidate = FirstNonNone(executionTruthDto == null || executionTruthDto.NoEdgeExplainer == null ? null : executionTruthDto.NoEdgeExplainer.BestDirectionalCandidate, ExtractDelimitedValue(executionReadback, "best_directional_candidate"), "NONE"),
                BestLongCandidate = FirstNonNone(executionTruthDto == null || executionTruthDto.NoEdgeExplainer == null ? null : executionTruthDto.NoEdgeExplainer.BestLongCandidate, ExtractDelimitedValue(executionReadback, "best_long_candidate"), "NONE"),
                BestShortCandidate = FirstNonNone(executionTruthDto == null || executionTruthDto.NoEdgeExplainer == null ? null : executionTruthDto.NoEdgeExplainer.BestShortCandidate, ExtractDelimitedValue(executionReadback, "best_short_candidate"), "NONE"),
                DirectionalRepairCourt = FirstNonNone(executionTruthDto == null || executionTruthDto.NoEdgeExplainer == null ? null : executionTruthDto.NoEdgeExplainer.DirectionalRepairCourt, ExtractDelimitedValue(executionReadback, "directional_repair_court"), "NONE"),
                BestRepairAction = FirstNonNone(executionTruthDto == null || executionTruthDto.NoEdgeExplainer == null ? null : executionTruthDto.NoEdgeExplainer.BestRepairAction, ExtractDelimitedValue(executionReadback, "best_repair_action"), "NONE"),
                NextDirectionalTarget = FirstNonNone(executionTruthDto == null || executionTruthDto.NoEdgeExplainer == null ? null : executionTruthDto.NoEdgeExplainer.NextRotationTarget, ExtractDelimitedValue(executionReadback, "next_directional_target"), "NONE"),
                ExecutionSessionAgeSec = ageSec,
                ExecutionSessionWriterOwner = writerOwner,
                ExecutionSessionWriterService = writerService,
                ExecutionSessionWriterPid = writerPid,
                ExecutionSessionRefreshVerdict = exposedRefreshVerdict,
                ExecutionSessionRefreshBlocker = exposedRefreshBlocker,
                ExecutionSessionTraceLastMarker = traceLastMarker,
                ExecutionSessionLastWriteUtc = sessionExists ? File.GetLastWriteTimeUtc(sessionPath).ToString("O") : "NONE"
            };
        }

        private static string executionTruthFromBundle(CanonicalPaths paths, MachineSnapshot snapshot, string key)
        {
            var sessionPath = paths == null ? string.Empty : Path.Combine(paths.RuntimeLiveRoot, "execution_session_state.json");
            var executionStatus = snapshot == null ? null : snapshot.ExecutionStatus;
            var executionReadback = executionStatus == null ? string.Empty : (executionStatus.SurvivorProductReadbackBundle ?? string.Empty);
            if (!HasCanonicalExecutionTruth(executionReadback))
            {
                var diskSession = ReadExecutionSessionStateFromDisk(sessionPath);
                if (diskSession != null)
                    executionReadback = diskSession.SurvivorProductReadbackBundle ?? string.Empty;
            }
            return ExtractDelimitedValue(executionReadback, key);
        }

        private static ExecutionSessionState ReadExecutionSessionStateFromDisk(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;
            try
            {
                return new SafeJson().Deserialize<ExecutionSessionState>(File.ReadAllText(path));
            }
            catch
            {
                return null;
            }
        }

        private static TelegramTruthView BuildTelegramTruth(CanonicalPaths paths)
        {
            var truth = new TelegramTruthView
            {
                TelegramHealthState = "TG_UNKNOWN",
                TelegramExactOwner = "NONE",
                TelegramNextAction = "NONE",
                TelegramLastError = "NONE",
                LastObservedOwner = "NONE",
                LastDeliveredOwner = "NONE"
            };

            if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
                return truth;

            var path = Path.Combine(paths.RuntimeLiveRoot, "telegram_send_state.json");
            if (!File.Exists(path))
                return truth;

            try
            {
                var state = new SafeJson().Deserialize<TelegramTruthView>(File.ReadAllText(path));
                if (state == null)
                    return truth;

                truth.TelegramHealthState = FirstNonNone(state.tg_health_state, state.TelegramHealthState, "TG_UNKNOWN");
                truth.TelegramExactOwner = FirstNonNone(
                    state.tg_exact_owner,
                    state.TelegramExactOwner,
                    ExtractDelimitedValue(state.TgCurrentCachedTruthPreview, "current_cached_owner"),
                    state.LastObservedOwner,
                    "NONE");
                truth.TelegramNextAction = FirstNonNone(
                    state.tg_next_action,
                    state.TelegramNextAction,
                    ExtractDelimitedValue(state.TgCurrentCachedTruthPreview, "next"),
                    "NONE");
                truth.TelegramLastError = FirstNonEmpty(state.tg_last_error, state.TelegramLastError, "NONE");
                truth.LastObservedOwner = FirstNonNone(state.LastObservedOwner, "NONE");
                truth.LastDeliveredOwner = FirstNonNone(state.LastDeliveredOwner, "NONE");
                truth.TgLastDeliveredCurrentness = FirstNonEmpty(state.TgLastDeliveredCurrentness, BuildTelegramDeliveredCurrentness(truth.TelegramExactOwner, truth.LastDeliveredOwner));
                return truth;
            }
            catch
            {
                truth.TelegramHealthState = "TG_STATE_READ_FAILED";
                truth.TelegramExactOwner = "TG_STATE_READ_FAILED";
                truth.TelegramNextAction = "FIX_TG_SEND_LOOP";
                return truth;
            }
        }

        private static bool HasCanonicalExecutionTruth(string readback)
        {
            return !string.IsNullOrWhiteSpace(readback)
                && (!string.Equals(ExtractDelimitedValue(readback, "execution_trigger_state"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(ExtractDelimitedValue(readback, "testnet_edge_count"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(ExtractDelimitedValue(readback, "target"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(ExtractDelimitedValue(readback, "public_next_action"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(ExtractDelimitedValue(readback, "testnet_budget_state"), "NONE", StringComparison.OrdinalIgnoreCase));
        }

        private static bool HasOneKernelCandidateTruth(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            string scan = FirstNonNone(session.CandidateScanTruth, "NONE");
            if (string.Equals(scan, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            return scan.IndexOf("kernel=ONE_DECISION_KERNEL", StringComparison.OrdinalIgnoreCase) >= 0
                && scan.IndexOf("best=", StringComparison.OrdinalIgnoreCase) >= 0
                && scan.IndexOf("gate_funnel=", StringComparison.OrdinalIgnoreCase) >= 0
                && scan.IndexOf("blocker=", StringComparison.OrdinalIgnoreCase) >= 0
                && scan.IndexOf("next_action=", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string BuildCanonicalExecutionTruthState(bool sessionExists, bool stale, string refreshVerdict, string refreshBlocker, bool hasTruth, string traceLastMarker)
        {
            string verdict = SafeTruthValue(refreshVerdict, "NONE");
            string blocker = SafeTruthValue(refreshBlocker, "NONE");
            string marker = SafeTruthValue(traceLastMarker, "NONE");
            if (!sessionExists)
                return "REFRESH_BLOCKED_BY_PATH_MISMATCH";
            if (verdict.IndexOf("PATH", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("PATH", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REFRESH_BLOCKED_BY_PATH_MISMATCH";
            if (verdict.IndexOf("LOCK", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("LOCK", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REFRESH_BLOCKED_BY_LOCK";
            if (verdict.IndexOf("EXCEPTION", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("EXCEPTION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REFRESH_BLOCKED_BY_EXCEPTION";
            if (!hasTruth && (verdict.IndexOf("NO_TARGET", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("NO_TARGET", StringComparison.OrdinalIgnoreCase) >= 0))
                return "REFRESH_BLOCKED_BY_NO_TARGET";
            if (verdict.IndexOf("SERVICE_DOWN", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("SERVICE_DOWN", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REFRESH_BLOCKED_BY_SERVICE_DOWN";
            if (stale)
                return string.Equals(marker, "NONE", StringComparison.OrdinalIgnoreCase) ? "STALE_WRITER_NOT_CALLED" : "STALE_FILE_NOT_UPDATED";
            if (!hasTruth)
                return "REFRESH_BLOCKED_BY_NO_TARGET";
            return "FRESH";
        }

        private static string NormalizeCanonicalExecutionRefreshBlocker(string refreshVerdict, string refreshBlocker, string executionTruthState)
        {
            string blocker = SafeTruthValue(refreshBlocker, "NONE");
            string verdict = SafeTruthValue(refreshVerdict, "NONE");
            string state = SafeTruthValue(executionTruthState, "NONE");
            if (state.IndexOf("STALE_", StringComparison.OrdinalIgnoreCase) >= 0)
                return state;
            if (blocker.IndexOf("PATH", StringComparison.OrdinalIgnoreCase) >= 0 || verdict.IndexOf("PATH", StringComparison.OrdinalIgnoreCase) >= 0)
                return "STALE_PATH_MISMATCH";
            if (blocker.IndexOf("LOCK", StringComparison.OrdinalIgnoreCase) >= 0 || verdict.IndexOf("LOCK", StringComparison.OrdinalIgnoreCase) >= 0)
                return "STALE_FILE_LOCKED";
            if (blocker.IndexOf("EXCEPTION", StringComparison.OrdinalIgnoreCase) >= 0 || verdict.IndexOf("EXCEPTION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "STALE_WRITE_EXCEPTION";
            if (blocker.IndexOf("SERVICE_DOWN", StringComparison.OrdinalIgnoreCase) >= 0 || verdict.IndexOf("SERVICE_DOWN", StringComparison.OrdinalIgnoreCase) >= 0)
                return "STALE_WRITER_NOT_CALLED";
            if (blocker.IndexOf("NO_TARGET", StringComparison.OrdinalIgnoreCase) >= 0 || verdict.IndexOf("NO_TARGET", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXECUTION_SESSION_NO_TARGET";
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase) && string.Equals(verdict, "NONE", StringComparison.OrdinalIgnoreCase))
                return "STALE_FILE_NOT_UPDATED";
            return blocker;
        }

        private static bool IsLiveExecutionFreshWithAsyncHeavyLoop(string staleOwnerTruth)
        {
            string truth = FirstNonNone(staleOwnerTruth, "UNKNOWN");
            if (truth.IndexOf("LIVE_EXECUTION_FRESH_HEAVY_ASYNC", StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            if (truth.IndexOf("next_repair=FIX", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (truth.IndexOf("LIVE_EXECUTION_STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return true;
        }

        private static string BuildCanonicalExecutionRefreshAction(string refreshVerdict, string refreshBlocker)
        {
            string blocker = NormalizeCanonicalExecutionRefreshBlocker(refreshVerdict, refreshBlocker, "NONE");
            if (string.Equals(blocker, "STALE_PATH_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXECUTION_SESSION_STALE";
            if (string.Equals(blocker, "STALE_FILE_LOCKED", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXECUTION_SESSION_STALE";
            if (string.Equals(blocker, "STALE_WRITE_EXCEPTION", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXECUTION_SESSION_STALE";
            if (string.Equals(blocker, "STALE_WRITER_NOT_CALLED", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXECUTION_SESSION_STALE";
            if (string.Equals(blocker, "STALE_FILE_NOT_UPDATED", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXECUTION_SESSION_STALE";
            if (string.Equals(blocker, "EXECUTION_SESSION_NO_TARGET", StringComparison.OrdinalIgnoreCase))
                return "FIX_CLASS_CONSISTENCY";
            return "FIX_EXECUTION_SESSION_STALE";
        }

        private static string NormalizeCanonicalExecutionNextAction(string publicBlocker, string publicNext, string testnetEdgeCount, string targetClass)
        {
            string blocker = NormalizeExecutionBlocker(publicBlocker);
            string next = string.IsNullOrWhiteSpace(publicNext) ? "FIX_EXECUTION_SESSION_REFRESH" : publicNext.Trim();
            int testnetCount;
            if (!int.TryParse(string.IsNullOrWhiteSpace(testnetEdgeCount) ? "0" : testnetEdgeCount.Trim(), out testnetCount))
                testnetCount = 0;
            bool tradeNext = string.Equals(next, "RUN_TESTNET_TRADE", StringComparison.OrdinalIgnoreCase);
            bool cappedNext = string.Equals(next, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase);
            if (!tradeNext && !cappedNext)
                return next;
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase) && testnetCount > 0)
                return next;
            if (string.Equals(blocker, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
            if (string.Equals(blocker, "OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase))
                return "RUN_HOT_OOS_PRIORITY_BATCH";
            if (string.Equals(blocker, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                return "WAIT_FOR_OOS_DATA";
            if (string.Equals(blocker, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                return "RUN_SIDE_STABILITY_COURT";
            if (blocker.IndexOf("OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE";
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXACT_BLOCKER";
            return "RUN_PRIORITY_OOS";
        }

        private static string BuildNoExecutableEdgeBlocker(string publicBlocker, string costBlockerComponent, ExecutionTruthDto executionTruthDto, string executionReadback)
        {
            string exchangeHistoryBlocker = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ExchangeAccountTruth == null ? null : executionTruthDto.ExchangeAccountTruth.HistoryBlocker,
                ExtractDelimitedValue(executionReadback, "exchange_history_blocker"),
                "NONE");
            if (IsAccountRepairEvaluationBlocker(exchangeHistoryBlocker))
                return exchangeHistoryBlocker;

            string blocker = NormalizeExecutionBlocker(FirstNonNone(publicBlocker, "NONE"));
            string fastMakerPrecheckState = FirstNonNone(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_state"), "NONE");
            string fastMakerPrecheckBlocker = FirstNonNone(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_blocker"), "NONE");
            bool fastMakerPrecheckBlocked = string.Equals(fastMakerPrecheckState, "FAST_MAKER_PRECHECK_BLOCKED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(fastMakerPrecheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase);
            bool slowMakerSampleBlocker = string.Equals(blocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase);
            if (fastMakerPrecheckBlocked && slowMakerSampleBlocker)
                blocker = fastMakerPrecheckBlocker;
            else if (string.Equals(fastMakerPrecheckState, "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase) && slowMakerSampleBlocker)
                blocker = "NONE";
            bool mtcPass = IsMtcPassForExecutionReadback(executionTruthDto, executionReadback);
            if (mtcPass && string.Equals(blocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                blocker = "NONE";
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !IsNonBlockingPromotionVerdict(blocker))
                return blocker;

            string costBlocker = FirstNonNone(costBlockerComponent, ExtractDelimitedValue(executionReadback, "cost_blocker_component"), "NONE");
            if (mtcPass && string.Equals(costBlocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                costBlocker = "NONE";
            if (!string.Equals(costBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return costBlocker;

            string routeBlocker = FirstNonNone(
                executionTruthDto == null || executionTruthDto.CapitalGrowthGovernor == null ? null : executionTruthDto.CapitalGrowthGovernor.RouteSelectionBlocker,
                ExtractDelimitedValue(executionReadback, "route_selection_blocker"),
                "NONE");
            bool slowRouteSampleBlocker = string.Equals(routeBlocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(routeBlocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase);
            if (fastMakerPrecheckBlocked && slowRouteSampleBlocker)
                routeBlocker = fastMakerPrecheckBlocker;
            else if (string.Equals(fastMakerPrecheckState, "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase) && slowRouteSampleBlocker)
                routeBlocker = "NONE";
            if (!string.Equals(routeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return routeBlocker;

            string executionFeasible = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ActiveCandidate == null ? null : executionTruthDto.ActiveCandidate.ExecutionFeasible.ToString().ToLowerInvariant(),
                ExtractDelimitedValue(executionReadback, "execution_feasible"),
                "false");
            string executionBlocker = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ActiveCandidate == null ? null : executionTruthDto.ActiveCandidate.ExecutionFeasibilityBlocker,
                ExtractDelimitedValue(executionReadback, "execution_feasibility_blocker"),
                "NONE");
            if (!string.Equals(executionFeasible, "true", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(executionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return executionBlocker;
                return "EXECUTION_GATES_NOT_READY";
            }

            string oosStatus = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.OosStatus,
                ExtractDelimitedValue(executionReadback, "oos_status"),
                "NONE");
            string oosFinality = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.OosFinality,
                ExtractDelimitedValue(executionReadback, "oos_finality"),
                "NOT_FINAL");
            bool testnetLightOosReady = IsTestnetLightOosReady(executionReadback);
            if ((!IsFinalOosPass(oosStatus) || !IsFinalOosFinality(oosFinality)) && !testnetLightOosReady)
            {
                if (!string.Equals(oosStatus, "NONE", StringComparison.OrdinalIgnoreCase))
                    return oosStatus;
                return "OOS_NOT_VALIDATED";
            }

            string entryQuality = FirstNonNone(
                executionTruthDto == null || executionTruthDto.ActiveOrder == null ? null : executionTruthDto.ActiveOrder.EntryQualityVerdict,
                executionTruthDto == null || executionTruthDto.Proof == null ? null : executionTruthDto.Proof.EntryQualityVerdict,
                ExtractDelimitedValue(executionReadback, "entry_quality_verdict"),
                "ENTRY_QUALITY_NOT_PROVEN");
            if (!string.Equals(entryQuality, "ENTRY_OK_TAKER", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(entryQuality, "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase))
                return entryQuality;

            return "NO_EXECUTABLE_TESTNET_EDGE";
        }

        private static bool IsMtcPassForExecutionReadback(ExecutionTruthDto executionTruthDto, string executionReadback)
        {
            decimal mtc = executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null
                ? ParseExecutionTruthDecimal(ExtractDelimitedValue(executionReadback, "move_to_cost_ratio"), 0m)
                : executionTruthDto.ActiveCandidate.Cost.MoveToCostRatio;
            decimal required = executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Cost == null
                ? ParseExecutionTruthDecimal(ExtractDelimitedValue(executionReadback, "move_to_cost_required"), 3.0000m)
                : executionTruthDto.ActiveCandidate.Cost.MoveToCostRequired;
            if (required <= 0m)
                required = 3.0000m;
            decimal gap = ParseExecutionTruthDecimal(ExtractDelimitedValue(executionReadback, "mtc_gap_to_priority"), Math.Max(0m, required - mtc));
            return mtc >= required || gap <= 0m;
        }

        private static bool IsNonBlockingPromotionVerdict(string blocker)
        {
            return string.Equals(blocker, "OOS_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "OOS_RESCUED_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "PROMOTE_TESTNET_EDGE_IF_GATES_PASS", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFinalOosPass(string oosStatus)
        {
            return string.Equals(oosStatus, "OOS_RESCUED_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(oosStatus, "OOS_PASS", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFinalOosFinality(string oosFinality)
        {
            return string.Equals(oosFinality, "FINAL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(oosFinality, "PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(oosFinality, "FINAL_PASS", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTestnetLightOosReady(string executionReadback)
        {
            string mainnet = FirstNonNone(ExtractDelimitedValue(executionReadback, "mainnet_state"), "LOCKED_NO_PROOF");
            bool isTestnet = string.Equals(mainnet, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnet, "LOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnet, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnet, "FORBIDDEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnet, "NONE", StringComparison.OrdinalIgnoreCase);
            if (isTestnet)
                return true;

            string lane = FirstNonNone(ExtractDelimitedValue(executionReadback, "testnet_oos_lane"), "FULL_OOS_REQUIRED");
            string verdict = FirstNonNone(ExtractDelimitedValue(executionReadback, "testnet_oos_verdict"), "NONE");
            string requirement = FirstNonNone(ExtractDelimitedValue(executionReadback, "mainnet_oos_requirement"), "FULL_OOS_PASS_REQUIRED");
            return string.Equals(lane, "LIGHT_ALLOWED", StringComparison.OrdinalIgnoreCase)
                && string.Equals(verdict, "OOS_TESTNET_LIGHT_READY", StringComparison.OrdinalIgnoreCase)
                && string.Equals(requirement, "FULL_OOS_PASS_REQUIRED", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildNoExecutableEdgeNextAction(string blocker, ExecutionTruthDto executionTruthDto, string executionReadback)
        {
            string safeBlocker = FirstNonNone(blocker, "NO_EXECUTABLE_TESTNET_EDGE");
            if (IsAccountRepairEvaluationBlocker(safeBlocker))
                return "EVALUATE_REPAIRED_ACCOUNT_PROOF";
            if (string.Equals(safeBlocker, "FAILED_FAMILY_COOLDOWN_ACTIVE", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
            if (string.Equals(safeBlocker, "NO_POLICY_ALLOWED_SUCCESSOR", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
            if (string.Equals(safeBlocker, "NO_POLICY_ALLOWED_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "WAIT_POLICY_ALLOWED_EDGE_OR_REFRESH_UNIVERSE";
            if (string.Equals(safeBlocker, "NO_LEGAL_EXECUTABLE_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
            if (string.Equals(safeBlocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            if (string.Equals(safeBlocker, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase))
            {
                string safeReadback = FirstNonNone(executionReadback, string.Empty);
                if (safeReadback.IndexOf("WAIT_SPREAD_COMPRESSION", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeReadback.IndexOf("dominant_cost_component=SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeReadback.IndexOf("dominant_cost_component:SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            }
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", StringComparison.OrdinalIgnoreCase))
            {
                string exactCostNext = FirstNonNone(
                    ExtractDelimitedValue(executionReadback, "oos_pass_cost_drop_action"),
                    ExtractDelimitedValue(executionReadback, "cost_valid_hunter_action"),
                    ExtractDelimitedValue(executionReadback, "canonical_execution_next_action"),
                    ExtractDelimitedValue(executionReadback, "target_next_action"),
                    ExtractDelimitedValue(executionReadback, "exact_next_action"),
                    ExtractDelimitedValue(executionReadback, "session_exact_next_action"),
                    "NONE");
                if (!string.Equals(exactCostNext, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(exactCostNext, "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON", StringComparison.OrdinalIgnoreCase))
                    return exactCostNext;
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            }
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_BOOK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_SIZE", StringComparison.OrdinalIgnoreCase))
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_MTC", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_LONGER_HORIZON";
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_NET", StringComparison.OrdinalIgnoreCase))
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_CARD", StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_EXACT_DECISION_CARD";
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_MAKER", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_PRECHECK";
            if (string.Equals(safeBlocker, "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_EXECUTABLE_CARD_FROM_CANONICAL_COST";
            if (string.Equals(safeBlocker, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_SCOPED_COST_TRUTH";
            if (string.Equals(safeBlocker, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase))
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            if (string.Equals(safeBlocker, "EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
            if (string.Equals(safeBlocker, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "FEE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "SLIPPAGE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "DEPTH_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase))
                return "FIX_COST_FACTORY";
            if (string.Equals(safeBlocker, "TESTNET_REARM_REQUIRED", StringComparison.OrdinalIgnoreCase))
                return "VERIFY_TESTNET_REARM_PRECONDITIONS";
            if (string.Equals(safeBlocker, "PROOF_SLOT_POLICY_LOCKED", StringComparison.OrdinalIgnoreCase))
                return "WAIT_PROOF_SLOT_POLICY_CLEAR";
            if (string.Equals(safeBlocker, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
            if (string.Equals(safeBlocker, "NO_CAPACITY", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_MANAGED_ORDERS";
            if (string.Equals(safeBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
            if (string.Equals(safeBlocker, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
            if (string.Equals(safeBlocker, "SYMBOL_FORBIDDEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "SYMBOL_HOLD_WATCH_ONLY", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
            if (string.Equals(safeBlocker, "TESTNET_POSITION_SIZE_ZERO", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "RISK_SIZE_ZERO", StringComparison.OrdinalIgnoreCase))
                return "FIX_RISK_SIZING";
            if (safeBlocker.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROMOTE_OR_ROTATE_HORIZON";
            if (safeBlocker.IndexOf("FILTER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (string.Equals(safeBlocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_LONGER_HORIZON";
            if (safeBlocker.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REPAIR_MTC_PRIORITY_EDGE";
            if (string.Equals(safeBlocker, "OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase))
                return "FINALIZE_OOS_NEAR_PASS";
            if (safeBlocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string canonicalOosNext = FirstNonNone(
                    ExtractDelimitedValue(executionReadback, "canonical_execution_next_action"),
                    ExtractDelimitedValue(executionReadback, "target_next_action"),
                    ExtractDelimitedValue(executionReadback, "permanent_autonomy_next_action"),
                    "NONE");
                if (!string.Equals(canonicalOosNext, "NONE", StringComparison.OrdinalIgnoreCase))
                    return canonicalOosNext;
                string nextOos = FirstNonNone(
                    executionTruthDto == null || executionTruthDto.ActiveCandidate == null || executionTruthDto.ActiveCandidate.Oos == null ? null : executionTruthDto.ActiveCandidate.Oos.NextOosAction,
                    ExtractDelimitedValue(executionReadback, "next_oos_action"),
                    "RUN_HOT_OOS_PRIORITY_BATCH");
                return nextOos;
            }
            if (string.Equals(safeBlocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_BETTER_MAKER_SYMBOL";
            if (string.Equals(safeBlocker, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_EXACT_DECISION_CARD";
            if (string.Equals(safeBlocker, "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_EXECUTABLE_CARD_FROM_CANONICAL_COST";
            if (string.Equals(safeBlocker, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_PRECHECK";
            if (string.Equals(safeBlocker, "MAKER_POST_ONLY_PRICE_INVALID", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "MAKER_SYMBOL_PRICE_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "MAKER_BOOK_DEPTH_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "MAKER_SPREAD_TOO_WIDE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "MAKER_ROUTE_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (string.Equals(safeBlocker, "MAKER_EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "MAKER_COST_NOT_COVERED", StringComparison.OrdinalIgnoreCase))
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            if (string.Equals(safeBlocker, "MAKER_SIDE_NOT_READY", StringComparison.OrdinalIgnoreCase))
                return "RUN_SIDE_STABILITY_COURT";
            if (string.Equals(safeBlocker, "MAKER_PRECHECK_NOT_PASS", StringComparison.OrdinalIgnoreCase)
                || safeBlocker.IndexOf("MAKER_PRECHECK", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string canonicalMakerNext = FirstNonNone(
                    ExtractDelimitedValue(executionReadback, "canonical_execution_next_action"),
                    ExtractDelimitedValue(executionReadback, "final_next_action"),
                    ExtractDelimitedValue(executionReadback, "maker_precheck_action"),
                    "NONE");
                if (!string.Equals(canonicalMakerNext, "NONE", StringComparison.OrdinalIgnoreCase))
                    return canonicalMakerNext;
                return "RUN_FAST_MAKER_PRECHECK";
            }
            if (safeBlocker.IndexOf("ENTRY", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("SIGNAL", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("EXPECTED_NET", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("FAST_MAKER_PRECHECK", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("MAKER_FILL", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("ROUTE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (safeBlocker.IndexOf("EXECUTION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FIX_EXACT_BLOCKER";
            return "FIX_EXACT_BLOCKER";
        }

        private static string ReadLastExecutionTraceMarker(CanonicalPaths paths)
        {
            if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
                return "NONE";
            string path = Path.Combine(paths.RuntimeLiveRoot, "execution_session_writer_trace.jsonl");
            if (!File.Exists(path))
                return "NONE";
            try
            {
                string lastLine = File.ReadLines(path).LastOrDefault();
                if (string.IsNullOrWhiteSpace(lastLine))
                    return "NONE";
                return ExtractJsonStringValue(lastLine, "marker");
            }
            catch
            {
                return "TRACE_READ_FAILED";
            }
        }

        private static string ExtractJsonStringValue(string json, string key)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(key))
                return "NONE";
            string token = "\"" + key + "\"";
            int keyIndex = json.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (keyIndex < 0)
                return "NONE";
            int colon = json.IndexOf(':', keyIndex + token.Length);
            if (colon < 0)
                return "NONE";
            int start = json.IndexOf('"', colon + 1);
            if (start < 0)
                return "NONE";
            int i = start + 1;
            bool escaped = false;
            while (i < json.Length)
            {
                char c = json[i];
                if (c == '"' && !escaped)
                    return JsonUnescape(json.Substring(start + 1, i - start - 1));
                escaped = c == '\\' && !escaped;
                if (c != '\\')
                    escaped = false;
                i++;
            }
            return "NONE";
        }

        private static string JsonUnescape(string value)
        {
            if (value == null)
                return "NONE";
            return value.Replace("\\n", "\n").Replace("\\r", "\r").Replace("\\\"", "\"").Replace("\\\\", "\\");
        }

        private static long BuildFileAgeSeconds(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return 0L;
            return Math.Max(0L, (long)Math.Round((DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalSeconds, MidpointRounding.AwayFromZero));
        }

        private static string FirstNonNone(params string[] values)
        {
            for (var i = 0; i < values.Length; i++)
            {
                var value = values[i];
                if (!string.IsNullOrWhiteSpace(value) && !string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                    return value;
            }
            return "NONE";
        }

        private static string BuildTelegramDeliveredCurrentness(string currentOwner, string deliveredOwner)
        {
            string current = FirstNonNone(currentOwner, "NONE");
            string delivered = FirstNonNone(deliveredOwner, "NONE");
            if (string.Equals(delivered, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NO_DELIVERED_OWNER";
            if (string.Equals(current, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NO_CURRENT_OWNER_DELIVERED_HISTORICAL";
            if (string.Equals(current, delivered, StringComparison.OrdinalIgnoreCase))
                return "DELIVERED_OWNER_MATCHES_CURRENT";
            return "LAST_DELIVERED_HISTORICAL_NOT_CURRENT:delivered=" + delivered + ",current=" + current;
        }

        private static string PreferRicherOpenOrderSummary(string primary, string fallback)
        {
            string safePrimary = FirstNonNone(primary, "NONE");
            string safeFallback = FirstNonNone(fallback, "NONE");
            if (CountOpenOrderSummaryRows(safeFallback) > CountOpenOrderSummaryRows(safePrimary))
                return safeFallback;
            return FirstNonNone(safePrimary, safeFallback, "NONE");
        }

        private static string PreferRicherCommaSummary(string primary, string fallback)
        {
            string safePrimary = FirstNonNone(primary, "NONE");
            string safeFallback = FirstNonNone(fallback, "NONE");
            if (CountCommaSummaryRows(safeFallback) > CountCommaSummaryRows(safePrimary))
                return safeFallback;
            return FirstNonNone(safePrimary, safeFallback, "NONE");
        }

        private static int CountCommaSummaryRows(string summary)
        {
            string safe = FirstNonNone(summary, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return 0;
            string[] rows = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            int count = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(rows[i]))
                    count++;
            }
            return count;
        }

        private static int CountOpenOrderSummaryRows(string summary)
        {
            string safe = FirstNonNone(summary, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return 0;
            string[] rows = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            int count = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = rows[i];
                if (!string.IsNullOrWhiteSpace(row))
                    count++;
            }
            return count;
        }

        private static string EnrichPositionSummaryWithReduceOnlyExitOrders(string positionSummary, string openOrderSummary)
        {
            string safePositions = FirstNonNone(positionSummary, "NONE");
            string safeOrders = FirstNonNone(openOrderSummary, "NONE");
            if (string.Equals(safeOrders, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeOrders, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase))
                return safePositions;

            var rows = new List<string>();
            var symbols = new List<string>();
            if (!string.Equals(safePositions, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string[] positionRows = safePositions.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < positionRows.Length; i++)
                {
                    string row = positionRows[i].Trim();
                    if (string.IsNullOrWhiteSpace(row))
                        continue;
                    rows.Add(row);
                    string[] tokens = row.Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length > 0)
                    {
                        string symbol = tokens[0].Trim().ToUpperInvariant();
                        if (!symbols.Contains(symbol))
                            symbols.Add(symbol);
                    }
                }
            }

            string[] orderRows = safeOrders.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < orderRows.Length; i++)
            {
                string row = orderRows[i].Trim();
                if (string.IsNullOrWhiteSpace(row))
                    continue;
                string[] tokens = row.Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 5)
                    continue;
                string symbol = tokens[0].Trim().ToUpperInvariant();
                string orderId = tokens[1].Trim();
                string sideToken = tokens[2].Trim().ToUpperInvariant();
                string clientOrderId = tokens[4].Trim();
                if (!IsKnownOwnExitClientOrderId(clientOrderId) || symbols.Contains(symbol))
                    continue;
                string positionSide = string.Equals(sideToken, "BUY", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                rows.Add(symbol + ":" + positionSide + ":qty=UNKNOWN:orders=1:trades=0:income=0:class=APEX_REDUCE_ONLY_EXIT_ORDER_IMPLIES_POSITION:repair=" + orderId + ":status=EXIT_ORDER_PENDING:blocker=ACTIVE_PROOF_EXIT_ORDER_PENDING");
                symbols.Add(symbol);
            }

            return rows.Count == 0 ? "NONE" : string.Join(",", rows.ToArray());
        }

        private static string BuildParallelProofSlotsFromExchangeSummaries(string positionSummary, string openOrderSummary, int configuredSlots)
        {
            int slotLimit = configuredSlots <= 0 ? 3 : configuredSlots;
            var slots = new List<string>();
            var positionSymbols = new List<string>();
            string safePositions = FirstNonNone(positionSummary, "NONE");
            if (!string.Equals(safePositions, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string[] positionRows = safePositions.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < positionRows.Length && slots.Count < slotLimit; i++)
                {
                    string row = positionRows[i];
                    if (string.IsNullOrWhiteSpace(row))
                        continue;
                    string[] tokens = row.Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length <= 0)
                        continue;
                    string symbol = tokens[0].Trim().ToUpperInvariant();
                    if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase) || positionSymbols.Contains(symbol))
                        continue;
                    string side = tokens.Length > 1 && string.Equals(tokens[1], "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                    string repairOrderId = ExtractColonSummaryField(tokens, "repair", "NONE");
                    string repairStatus = ExtractColonSummaryField(tokens, "status", "NONE");
                    bool repairPending = !string.Equals(repairOrderId, "NONE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(repairOrderId, "0", StringComparison.OrdinalIgnoreCase)
                        && IsLiveOrderStatusText(repairStatus);
                    positionSymbols.Add(symbol);
                    slots.Add("slot" + (slots.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":" + symbol + "_" + side + "_LIVE"
                        + ":" + (repairPending ? "EXIT_ORDER_PENDING" : "POSITION_ACTIVE")
                        + ":source=exchange_position"
                        + (repairPending ? ":order=" + repairOrderId + ":status=" + repairStatus : ""));
                }
            }

            string safeOrders = FirstNonNone(openOrderSummary, "NONE");
            if (!string.Equals(safeOrders, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safeOrders, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase))
            {
                string[] orderRows = safeOrders.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < orderRows.Length && slots.Count < slotLimit; i++)
                {
                    string row = orderRows[i];
                    if (string.IsNullOrWhiteSpace(row))
                        continue;
                    string[] tokens = row.Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length < 5)
                        continue;
                    string symbol = tokens[0].Trim().ToUpperInvariant();
                    string orderId = tokens[1].Trim();
                    string sideToken = tokens[2].Trim().ToUpperInvariant();
                    string status = tokens[3].Trim().ToUpperInvariant();
                    string clientOrderId = tokens[4].Trim();
                    bool exitOrder = IsKnownOwnExitClientOrderId(clientOrderId);
                    if (exitOrder && positionSymbols.Contains(symbol))
                        continue;
                    string edgeSide = exitOrder
                        ? (string.Equals(sideToken, "BUY", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG")
                        : (string.Equals(sideToken, "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG");
                    string slotState = exitOrder ? "EXIT_ORDER_PENDING" : "ENTRY_PENDING";
                    slots.Add("slot" + (slots.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":" + symbol + "_" + edgeSide + "_LIVE"
                        + ":" + slotState
                        + ":order=" + orderId
                        + ":status=" + status);
                }
            }

            return slots.Count == 0 ? "NONE" : string.Join("|", slots.ToArray());
        }

        private static string ExtractColonSummaryField(string[] tokens, string key, string fallback)
        {
            if (tokens == null || string.IsNullOrWhiteSpace(key))
                return fallback;
            string prefix = key + "=";
            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i] == null ? string.Empty : tokens[i].Trim();
                if (token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return token.Substring(prefix.Length);
            }
            return fallback;
        }

        private static bool IsLiveOrderStatusText(string status)
        {
            string safe = FirstNonNone(status, "NONE").Trim().ToUpperInvariant();
            return string.Equals(safe, "NEW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "PARTIALLY_FILLED", StringComparison.OrdinalIgnoreCase);
        }

        private static int CountParallelProofSlotRows(string slots)
        {
            string safe = FirstNonNone(slots, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return 0;
            string[] rows = safe.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
            int count = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].Trim().StartsWith("slot", StringComparison.OrdinalIgnoreCase))
                    count++;
            }
            return count;
        }

        private static bool IsKnownOwnExitClientOrderId(string clientOrderId)
        {
            string safe = FirstNonNone(clientOrderId, "NONE");
            return safe.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxlx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxsx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxrlx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxrsx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apx2lx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apx2sx", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string FirstNonEmpty(params string[] values)
        {
            for (var i = 0; i < values.Length; i++)
            {
                var value = values[i];
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            }
            return "NONE";
        }

        private static bool HasPositiveCount(string value)
        {
            int parsed;
            return !string.IsNullOrWhiteSpace(value)
                && int.TryParse(value.Trim(), out parsed)
                && parsed > 0;
        }

        private static string BuildMtcGapToPriority(string currentMtc, string requiredMtc, string explicitGap)
        {
            if (!string.IsNullOrWhiteSpace(explicitGap) && !string.Equals(explicitGap, "NONE", StringComparison.OrdinalIgnoreCase))
                return explicitGap.Trim();
            decimal current = ParseExecutionTruthDecimal(currentMtc, 0m);
            decimal required = ParseExecutionTruthDecimal(requiredMtc, 0m);
            decimal gap = Math.Max(0m, required - current);
            return gap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string BuildMtcRepairOwner(string currentMtc, string requiredMtc, string explicitOwner)
        {
            if (!string.IsNullOrWhiteSpace(explicitOwner) && !string.Equals(explicitOwner, "NONE", StringComparison.OrdinalIgnoreCase))
                return explicitOwner.Trim();
            decimal current = ParseExecutionTruthDecimal(currentMtc, 0m);
            decimal required = ParseExecutionTruthDecimal(requiredMtc, 0m);
            if (required <= 0m || current >= required)
                return "NONE";
            if (current >= 2.9000m)
                return "NEAR_PASS_COST_COMPRESSION_OR_OOS_CONFIRMATION";
            return "LOW_COST_SCAN";
        }

        private static string BuildCapitalGrowthNextAction(string readyEdgeCount, string growthBlocker, string growthNextAction)
        {
            string next = FirstNonNone(growthNextAction, "FIX_EXACT_BLOCKER");
            if (!HasPositiveCount(readyEdgeCount)
                && (string.Equals(next, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "RUN_TESTNET_TRADE", StringComparison.OrdinalIgnoreCase)))
            {
                string blocker = FirstNonNone(growthBlocker, "NO_EXECUTABLE_TESTNET_EDGE");
                if (blocker.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "REPAIR_MTC_PRIORITY_EDGE";
                return "FIX_EXACT_BLOCKER";
            }
            if (string.Equals(FirstNonNone(growthBlocker, "NONE"), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
            return next;
        }

        private static bool IsFastMakerPilotReady(string executionReadback)
        {
            string publicBlocker = FirstNonNone(ExtractDelimitedValue(executionReadback, "public_blocker"), ExtractDelimitedValue(executionReadback, "raw_blocker"), "NONE");
            if (!string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !IsFastMakerRouteMemoryBlocker(publicBlocker))
                return false;
            string readyCount = FirstNonNone(
                ExtractDelimitedValue(executionReadback, "ready_testnet_edge_count"),
                ExtractDelimitedValue(executionReadback, "testnet_edge_count"),
                ExtractDelimitedValue(executionReadback, "multi_edge_pool_testnet_edges"),
                "0");
            bool normalMakerProofReady = HasPositiveCount(readyCount)
                && (string.Equals(ExtractDelimitedValue(executionReadback, "testnet_state"), "READY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(executionReadback, "target_class"), "Testnet Edge", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(executionReadback, "public_next_action"), "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(executionReadback, "current_next_action"), "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(executionReadback, "oos_status"), "OOS_PASS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(executionReadback, "oos_finality"), "PASS", StringComparison.OrdinalIgnoreCase));
            if (normalMakerProofReady)
                return false;
            return string.Equals(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_state"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(ExtractDelimitedValue(executionReadback, "fast_maker_precheck_blocker"), "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAccountRepairEvaluationBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return string.Equals(safe, "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACCOUNT_POSITION_REOPENED_AFTER_FILLED_REPAIR_UNSAFE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFastMakerRouteMemoryBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return string.Equals(safe, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTrueParallelCandidateSoftBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return safe.IndexOf("FAST_MAKER_PRECHECK_FAILED_SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FAST_MAKER_PRECHECK_FAILED_DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MAKER_FILL_PROBABILITY", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string NormalizeFastMakerPilotBlocker(string blocker, string executionReadback)
        {
            if (IsFastMakerPilotReady(executionReadback) && IsFastMakerRouteMemoryBlocker(blocker))
                return "NONE";
            return FirstNonNone(blocker, "NONE");
        }

        private static string NormalizeFastMakerPilotNextAction(string nextAction, string executionReadback)
        {
            if (IsFastMakerPilotReady(executionReadback))
            {
                string next = FirstNonNone(nextAction, "NONE");
                if (string.Equals(next, "COLLECT_MAKER_ROUTE_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "SELECT_BEST_EXECUTION_ROUTE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "RUN_PRIORITY_OOS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "RUN_HOT_OOS_PRIORITY_BATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "FIX_EXACT_BLOCKER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "RUN_FAST_MAKER_TESTNET_PILOT";
            }
            return FirstNonNone(nextAction, "FIX_EXACT_BLOCKER");
        }

        private static string NormalizeFastMakerPilotState(string state, string executionReadback)
        {
            string publicBlocker = FirstNonNone(
                ExtractDelimitedValue(executionReadback, "public_blocker"),
                ExtractDelimitedValue(executionReadback, "raw_blocker"),
                ExtractDelimitedValue(executionReadback, "parallel_proof_blocker"),
                "NONE");
            string readyCount = FirstNonNone(
                ExtractDelimitedValue(executionReadback, "ready_testnet_edge_count"),
                ExtractDelimitedValue(executionReadback, "testnet_edge_count"),
                ExtractDelimitedValue(executionReadback, "multi_edge_pool_testnet_edges"),
                "0");
            string safeState = FirstNonNone(state, "NONE");
            if (string.Equals(publicBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                return "CAPITAL_GROWTH_TARGET_BLOCKED_BY_NO_EXECUTABLE_TESTNET_EDGE";
            if (!HasPositiveCount(readyCount)
                && (string.Equals(safeState, "CAPITAL_GROWTH_TARGET_READY_TESTNET_ONLY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeState, "CAPITAL_GROWTH_FAST_MAKER_PILOT_READY", StringComparison.OrdinalIgnoreCase)))
                return "CAPITAL_GROWTH_TARGET_BLOCKED_BY_NO_EXECUTABLE_TESTNET_EDGE";
            if (IsFastMakerPilotReady(executionReadback))
            {
                if (safeState.IndexOf("MAKER_FILL_PROBABILITY", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeState.IndexOf("BLOCKED_BY_MAKER", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeState.IndexOf("TARGET_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "CAPITAL_GROWTH_FAST_MAKER_PILOT_READY";
            }
            return safeState;
        }

        private static string NormalizeFastMakerPilotMakerPossible(string makerPossible, string executionReadback)
        {
            if (IsFastMakerPilotReady(executionReadback))
                return "true";
            return FirstNonNone(makerPossible, "false");
        }

        private static string NormalizeFastMakerPilotMakerRepairAllowed(string repairAllowed, string executionReadback)
        {
            if (IsFastMakerPilotReady(executionReadback))
                return "true";
            return FirstNonNone(repairAllowed, "false");
        }

        private static string NormalizeFastMakerPilotMakerRepairBlocker(string blocker, string executionReadback)
        {
            if (IsFastMakerPilotReady(executionReadback) && string.Equals(FirstNonNone(blocker, "NONE"), "MAKER_NOT_POSSIBLE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return FirstNonNone(blocker, "NONE");
        }

        private static string NormalizeFastMakerPilotMakerVsTakerVerdict(string verdict, string executionReadback)
        {
            if (IsFastMakerPilotReady(executionReadback))
                return "MAKER_FIRST_POST_ONLY_READY";
            return FirstNonNone(verdict, "NONE");
        }

        private static string CompactExecutionTruthBoard(string board, int maxRows, int maxChars)
        {
            string safe = FirstNonNone(board, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SIDECAR_COMPACTED", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (maxRows <= 0)
                maxRows = 1;
            if (maxChars <= 0)
                maxChars = 480;
            string[] rows = safe.Split('/');
            if (rows.Length <= maxRows && safe.Length <= maxChars)
                return safe;
            var kept = new List<string>();
            for (int i = 0; i < rows.Length && kept.Count < maxRows; i++)
            {
                string row = (rows[i] ?? string.Empty).Trim();
                if (row.Length > 0)
                    kept.Add(row);
            }
            string compact = kept.Count == 0 ? safe : string.Join("/", kept.ToArray());
            if (compact.Length > maxChars)
                compact = compact.Substring(0, maxChars);
            return compact + "/SIDECAR_COMPACTED:rows=" + rows.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static decimal ParseExecutionTruthDecimal(string value, decimal fallback)
        {
            decimal parsed;
            if (!string.IsNullOrWhiteSpace(value)
                && decimal.TryParse(value.Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return fallback;
        }

        private static string NormalizeExecutionBlocker(string blocker)
        {
            if (string.IsNullOrWhiteSpace(blocker))
                return "NONE";
            if (blocker.IndexOf("UNKNOWN_OWNER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
            if (blocker.IndexOf("SESSION_DENIED_EXACT", StringComparison.OrdinalIgnoreCase) >= 0 && blocker.IndexOf("winner-owner", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
            return blocker;
        }

        private static string BuildCanonicalExecutionRawBlocker(string publicBlocker, string costBlockerComponent, string rawBlocker)
        {
            string component = FirstNonNone(costBlockerComponent, "NONE");
            string publicValue = FirstNonEmpty(publicBlocker, "NONE");
            if (string.Equals(publicValue, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(component, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string raw = FirstNonEmpty(rawBlocker, publicValue, "NONE");
            if (component.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return component;
            if ((string.Equals(raw, "COST_TOO_HIGH", StringComparison.OrdinalIgnoreCase) || string.Equals(raw, "NO_TESTNET_EDGE_READY", StringComparison.OrdinalIgnoreCase))
                && component.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return component;
            return raw;
        }

        private static string SafeTruthValue(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private static string ExtractDiscoveryFactoryValue(string text, string key)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(key))
                return "NONE";

            var records = text.Split(new[] { " || " }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < records.Length; i++)
            {
                var record = records[i];
                if (record.IndexOf("summary=DISCOVERY_FACTORY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return ExtractLooseDelimitedValue(record, key);
            }

            return ExtractLooseDelimitedValue(text, key);
        }

        private static string ExtractLooseDelimitedValue(string text, string key)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(key))
                return "NONE";

            var separators = new[] { '|', ';' };
            var parts = text.Split(separators, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i].Trim();
                if (part.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                    return part.Substring(key.Length + 1).Trim();
            }

            return "NONE";
        }

        private static string ComputeMachineVerdict(RebuiltTrustStatus rebuiltTrustStatus, DominationStatus dominationStatus, OwnerVerdict ownerVerdict, CapitalVerdict capitalVerdict, FirewallState firewallState, ServiceState serviceState, AuditSummary auditSummary, AutonomyStatus autonomyStatus, PublishResult publishResult)
        {
            rebuiltTrustStatus = rebuiltTrustStatus ?? new RebuiltTrustStatus();
            if (rebuiltTrustStatus != null && rebuiltTrustStatus.LiveMoneyPrinterFinality != null && !string.IsNullOrWhiteSpace(rebuiltTrustStatus.LiveMoneyPrinterFinality.MachineVerdict))
            {
                return rebuiltTrustStatus.LiveMoneyPrinterFinality.MachineVerdict;
            }

            if (rebuiltTrustStatus != null && rebuiltTrustStatus.PostDeletionTrust != null && !string.IsNullOrWhiteSpace(rebuiltTrustStatus.PostDeletionTrust.Verdict))
            {
                return rebuiltTrustStatus.PostDeletionTrust.Verdict;
            }

            if (dominationStatus != null && dominationStatus.StrategicState != null && !string.IsNullOrWhiteSpace(dominationStatus.StrategicState.Verdict))
            {
                return dominationStatus.StrategicState.Verdict;
            }

            var publishReady = publishResult != null && publishResult.Success;
            var lawfulFoundation = publishReady && firewallState.Pass && serviceState.FirewallPass && auditSummary.ForbiddenRoots.Count == 0;

            if (ownerVerdict != null && ownerVerdict.Status == "exact winner-owner" && capitalVerdict != null && capitalVerdict.Status != "admitted")
            {
                return "BLOCKED_ON_ONE_EXACT_OWNER";
            }

            if (!lawfulFoundation)
            {
                return "HARD_NO_WINNER_WITH_STRONGER_MACHINE";
            }

            if (autonomyStatus != null && string.Equals(autonomyStatus.FinalClassification, "FINAL_AUTONOMY_REBUILD_FULLY_MAXED", StringComparison.OrdinalIgnoreCase))
            {
                return "EXACT_OWNER_EXPLOITATION_ACTIVE";
            }

            if (autonomyStatus != null &&
                (string.Equals(autonomyStatus.FinalClassification, "FINAL_AUTONOMY_REBUILD_MAXED_WITH_CONSTRAINTS", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(autonomyStatus.FinalClassification, "FINAL_AUTONOMY_REBUILD_STRONGER", StringComparison.OrdinalIgnoreCase)))
            {
                return "HARD_NO_WINNER_WITH_STRONGER_MACHINE";
            }

            return "HARD_NO_WINNER_WITH_STRONGER_MACHINE";
        }

        private static string BuildAcceptanceReport(string machineVerdict, SurfaceState lawfulState, PublishResult publishResult, AuditSummary auditSummary, DominationStatus dominationStatus, AutonomyStatus autonomyStatus)
        {
            return string.Join(Environment.NewLine, new[]
            {
                "# Current Acceptance",
                string.Empty,
                "- Machine verdict: " + machineVerdict,
                "- Lawful state: " + lawfulState.Value,
                "- Publish ready: " + (publishResult != null && publishResult.Success),
                "- Forbidden roots: " + auditSummary.ForbiddenRoots.Count,
                "- Strategic class: " + (dominationStatus == null || dominationStatus.StrategicState == null ? "n/a" : dominationStatus.StrategicState.CurrentStrategicClass),
                "- Final autonomy classification: " + (autonomyStatus == null ? "n/a" : autonomyStatus.FinalClassification)
            });
        }

        private static string BuildDiscoveryReport(DiscoveryState discovery, IList<BranchCandidate> courtCandidates, TierState tierState)
        {
            return string.Join(Environment.NewLine, new[]
            {
                "# Current Discovery",
                string.Empty,
                "- Universe slices: " + discovery.Universe.Count,
                "- Holding behaviors: " + discovery.Universe.Select(slice => slice.HoldingBehavior).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                "- Structural motifs: " + discovery.Universe.Select(slice => slice.StructuralMotif).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                "- Courted branches: " + courtCandidates.Count,
                "- Governed branches: " + tierState.Candidates.Count,
                "- Terminal truth: " + (tierState.TerminalTruthId ?? "none")
            });
        }

        private static string BuildOwnerReport(OwnerVerdict ownerVerdict)
        {
            return string.Join(Environment.NewLine, new[]
            {
                "# Current Owner Court",
                string.Empty,
                "- Status: " + ownerVerdict.Status,
                "- Winner: " + (ownerVerdict.WinnerCandidateId ?? "none"),
                "- Successor: " + (ownerVerdict.SuccessorCandidateId ?? "none"),
                "- Reasons: " + string.Join(" | ", ownerVerdict.Reasons)
            });
        }

        private static string BuildCapitalReport(CapitalVerdict capitalVerdict, ReplayMetrics replayMetrics)
        {
            return string.Join(Environment.NewLine, new[]
            {
                "# Current Capital",
                string.Empty,
                "- Status: " + capitalVerdict.Status,
                "- Readiness score: " + capitalVerdict.ReadinessScore.ToString("0.0000"),
                "- Replay expectancy: " + replayMetrics.Expectancy.ToString("0.0000"),
                "- Replay profit factor: " + replayMetrics.ProfitFactor.ToString("0.0000")
            });
        }

        private static string BuildMachineStatus(MachineSnapshot snapshot)
        {
            return string.Join(Environment.NewLine, new[]
            {
                "# Machine Status",
                string.Empty,
                "- Current lawful state: " + snapshot.LawfulState.Value,
                "- Next action: " + snapshot.NextAction.Value,
                "- Owner verdict: " + snapshot.OwnerVerdict.Status,
                "- Service state: " + snapshot.ServiceState.Summary,
                "- Firewall state: " + snapshot.FirewallState.Summary,
                "- Strategic class: " + (snapshot.DominationStatus == null || snapshot.DominationStatus.StrategicState == null ? "n/a" : snapshot.DominationStatus.StrategicState.CurrentStrategicClass),
                "- Rebuilt trust verdict: " + (snapshot.RebuiltTrustStatus == null || snapshot.RebuiltTrustStatus.PostDeletionTrust == null ? "n/a" : snapshot.RebuiltTrustStatus.PostDeletionTrust.Verdict),
                "- Autonomy classification: " + (snapshot.AutonomyStatus == null ? "n/a" : snapshot.AutonomyStatus.FinalClassification),
                "- Canonical product files: " + snapshot.AuditSummary.CanonicalProductFileCount,
                "- Full-disk owned files: " + snapshot.AuditSummary.FullDiskOwnedFileCount,
                "- Machine verdict: " + snapshot.MachineVerdict
            });
        }

        private void WriteFreArtifacts(CanonicalPaths paths, RebuiltTrustStatus rebuiltTrustStatus, ValidationSummary validationSummary)
        {
            if (rebuiltTrustStatus == null || rebuiltTrustStatus.FirstRealExecutionBaselineRefreeze == null)
            {
                return;
            }

            this.WriteJsonLinesPreservingRuntimeEvidence(Path.Combine(paths.RuntimeLiveRoot, "live_opportunity_ledger.jsonl"), BuildJsonLines(BuildLiveOpportunityEntries(rebuiltTrustStatus.LiveOpportunityLedger)));
            this.WriteJsonLinesPreservingRuntimeEvidence(Path.Combine(paths.RuntimeLiveRoot, "live_order_ledger.jsonl"), BuildJsonLines(BuildLiveOrderEntries(rebuiltTrustStatus.LiveOrderLedger)));
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "live_execution_doctor_status.json"), rebuiltTrustStatus.LiveExecutionDoctor);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "live_execution_doctor_status.md"), BuildFreExecutionDoctorReport(rebuiltTrustStatus.LiveExecutionDoctor));
            this.WriteJsonLinesPreservingRuntimeEvidence(Path.Combine(paths.RuntimeLiveRoot, "live_economic_consequence_ledger.jsonl"), BuildJsonLines(BuildLiveEconomicConsequenceEntries(rebuiltTrustStatus.LiveEconomicConsequence)));
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "live_money_truth_state.json"), rebuiltTrustStatus.LiveMoneyTruth);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "live_money_truth_state.md"), BuildFreMoneyTruthReport(rebuiltTrustStatus.LiveMoneyTruth));
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "telegram_live_operations_state.json"), rebuiltTrustStatus.TelegramLiveOperations);
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "operator_live_operations_state.json"), rebuiltTrustStatus.OperatorLiveOperations);
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "live_telegram_parity_state.json"), rebuiltTrustStatus.TelegramOperatorParity);
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "live_operator_parity_state.json"), rebuiltTrustStatus.TelegramOperatorParity);
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "live_contradiction_state.json"), rebuiltTrustStatus.LiveContradictionSystem);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "live_contradiction_state.md"), BuildFreContradictionReport(rebuiltTrustStatus.LiveContradictionSystem));
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "first_live_day_operating_court.json"), rebuiltTrustStatus.FirstRealLiveDayCourt);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "first_live_day_operating_court.md"), BuildFreCourtReport(rebuiltTrustStatus.FirstRealLiveDayCourt));
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "first_live_day_freeze.json"), rebuiltTrustStatus.FinalFirstLiveDayFreeze);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_first_live_day_operating.md"), BuildFreOperatingReport(rebuiltTrustStatus, validationSummary));
        }

        private void WriteSessionArtifacts(CanonicalPaths paths, RebuiltTrustStatus rebuiltTrustStatus, ValidationSummary validationSummary)
        {
            if (rebuiltTrustStatus == null || rebuiltTrustStatus.FirstRealMarketSessionBaseline == null)
            {
                return;
            }

            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "first_market_session_state.json"), rebuiltTrustStatus.FirstRealMarketSessionBaseline);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "first_market_session_state.md"), BuildSessionBaselineReport(rebuiltTrustStatus.FirstRealMarketSessionBaseline));
            this.WriteJsonLinesPreservingRuntimeEvidence(Path.Combine(paths.RuntimeLiveRoot, "session_opportunity_ledger.jsonl"), BuildJsonLines(BuildSessionOpportunityEntries(rebuiltTrustStatus.SessionOpportunitySystem)));
            this.WriteJsonLinesPreservingRuntimeEvidence(Path.Combine(paths.RuntimeLiveRoot, "session_order_lifecycle_ledger.jsonl"), BuildJsonLines(BuildSessionOrderLifecycleEntries(rebuiltTrustStatus.SessionOrderLifecycle)));
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "session_execution_governor_status.json"), rebuiltTrustStatus.SessionExecutionGovernor);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "session_execution_governor_status.md"), BuildSessionExecutionGovernorReport(rebuiltTrustStatus.SessionExecutionGovernor));
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "session_economics_cockpit.json"), rebuiltTrustStatus.SessionEconomicsSystem);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "session_economics_cockpit.md"), BuildSessionEconomicsReport(rebuiltTrustStatus.SessionEconomicsSystem));
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "session_money_truth_state.json"), rebuiltTrustStatus.SessionMoneyTruthSystem);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "session_money_truth_state.md"), BuildSessionMoneyTruthReport(rebuiltTrustStatus.SessionMoneyTruthSystem));
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "session_telegram_operations_state.json"), rebuiltTrustStatus.SessionTelegramOperations);
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "session_operator_operations_state.json"), rebuiltTrustStatus.SessionOperatorOperations);
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "session_telegram_parity.json"), rebuiltTrustStatus.SessionParity);
            this.WriteLiveFacingJson(Path.Combine(paths.RuntimeLiveRoot, "session_operator_parity.json"), rebuiltTrustStatus.SessionParity);
            this.store.WriteText(Path.Combine(paths.RuntimeLiveRoot, "session_interruption_recovery_ledger.jsonl"), BuildJsonLines(BuildSessionInterruptionEntries(rebuiltTrustStatus.SessionInterruptionRecovery)));
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "session_contradiction_state.json"), rebuiltTrustStatus.SessionContradictionSystem);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "session_contradiction_state.md"), BuildSessionContradictionReport(rebuiltTrustStatus.SessionContradictionSystem));
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "session_closeout_report.json"), rebuiltTrustStatus.SessionCloseoutSystem);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "session_closeout_report.md"), BuildSessionCloseoutReport(rebuiltTrustStatus.SessionCloseoutSystem));
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "first_real_market_session_court.json"), rebuiltTrustStatus.FirstRealMarketSessionCourt);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "first_real_market_session_court.md"), BuildSessionCourtReport(rebuiltTrustStatus.FirstRealMarketSessionCourt));
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "post_first_session_go_no_go.json"), rebuiltTrustStatus.PostFirstSessionGoNoGoGovernor);
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "final_first_real_session_freeze.json"), rebuiltTrustStatus.FinalFirstRealSessionFreeze);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_first_real_market_session.md"), BuildFirstRealMarketSessionReport(rebuiltTrustStatus, validationSummary));
        }

        private void WriteJsonLinesPreservingRuntimeEvidence(string path, string generatedJsonLines)
        {
            var existing = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            var existingHasEvidence = HasJsonLineEvidence(existing);
            var generatedHasEvidence = HasJsonLineEvidence(generatedJsonLines);
            var generatedPlaceholderOnly = HasRuntimePlaceholderJsonLine(generatedJsonLines) && !generatedHasEvidence;

            if (existingHasEvidence && !generatedHasEvidence)
            {
                this.store.WriteText(path, CapJsonLinesForRuntimeEvidence(path, existing));
                return;
            }

            if (generatedPlaceholderOnly)
            {
                this.store.WriteText(path, string.Empty);
                return;
            }

            this.store.WriteText(path, CapJsonLinesForRuntimeEvidence(path, generatedJsonLines ?? string.Empty));
        }

        private static string CapJsonLinesForRuntimeEvidence(string path, string jsonLines)
        {
            if (string.IsNullOrWhiteSpace(jsonLines))
                return string.Empty;

            int maxBytes = 256 * 1024;
            int maxLines = 250;
            string fileName = Path.GetFileName(path) ?? string.Empty;
            if (string.Equals(fileName, "live_economic_consequence_ledger.jsonl", StringComparison.OrdinalIgnoreCase))
            {
                maxBytes = 210 * 1024;
                maxLines = 140;
            }

            string normalizedJsonLines = NormalizeRuntimeJsonlText(jsonLines);
            var lines = normalizedJsonLines.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).ToList();
            bool hasRealEvidenceLine = false;
            for (int i = 0; i < lines.Count; i++)
            {
                if (IsRuntimeEvidenceJsonLine(lines[i]))
                {
                    hasRealEvidenceLine = true;
                    break;
                }
            }
            if (hasRealEvidenceLine)
                lines = lines.Where(line => !IsRuntimePlaceholderJsonLine(line)).ToList();
            if (lines.Count <= maxLines && Encoding.UTF8.GetByteCount(normalizedJsonLines) <= maxBytes)
                return EnsureRuntimeJsonlTrailingNewline(string.Join(Environment.NewLine, lines));

            var capped = new List<string>();
            string firstEvidence = lines.FirstOrDefault(line => line.TrimStart().StartsWith("{", StringComparison.Ordinal));
            if (!string.IsNullOrWhiteSpace(firstEvidence))
                capped.Add(firstEvidence);
            int start = Math.Max(0, lines.Count - Math.Max(1, maxLines - capped.Count));
            for (int i = start; i < lines.Count; i++)
            {
                if (!string.Equals(lines[i], firstEvidence, StringComparison.Ordinal))
                    capped.Add(lines[i]);
            }

            while (capped.Count > 1 && Encoding.UTF8.GetByteCount(string.Join(Environment.NewLine, capped)) > maxBytes)
                capped.RemoveAt(1);

            return EnsureRuntimeJsonlTrailingNewline(string.Join(Environment.NewLine, capped));
        }

        private static string EnsureRuntimeJsonlTrailingNewline(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            if (text.EndsWith("\n", StringComparison.Ordinal) || text.EndsWith("\r", StringComparison.Ordinal))
                return text;
            return text + Environment.NewLine;
        }

        private static string NormalizeRuntimeJsonlText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;
            var normalized = new List<string>();
            var rawLines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rawLines.Length; i++)
            {
                AddNormalizedRuntimeJsonlLine(normalized, rawLines[i]);
            }
            return string.Join(Environment.NewLine, normalized);
        }

        private static void AddNormalizedRuntimeJsonlLine(List<string> normalized, string line)
        {
            if (normalized == null || string.IsNullOrWhiteSpace(line))
                return;
            string safe = line.Trim();
            if (safe.IndexOf("}{", StringComparison.Ordinal) < 0)
            {
                normalized.Add(safe);
                return;
            }
            int depth = 0;
            int start = 0;
            bool inString = false;
            bool escaped = false;
            bool split = false;
            for (int i = 0; i < safe.Length; i++)
            {
                char ch = safe[i];
                if (inString)
                {
                    if (ch == '"' && !escaped)
                        inString = false;
                    escaped = ch == '\\' && !escaped;
                    if (ch != '\\')
                        escaped = false;
                    continue;
                }
                if (ch == '"')
                {
                    inString = true;
                    escaped = false;
                    continue;
                }
                if (ch == '{')
                    depth++;
                else if (ch == '}')
                {
                    depth--;
                    if (depth == 0 && i + 1 < safe.Length && safe[i + 1] == '{')
                    {
                        normalized.Add(safe.Substring(start, i - start + 1).Trim());
                        start = i + 1;
                        split = true;
                    }
                }
            }
            if (split && start < safe.Length)
                normalized.Add(safe.Substring(start).Trim());
            else if (!split)
                normalized.Add(safe);
        }

        private static bool IsRuntimePlaceholderJsonLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return false;
            string trimmed = line.Trim();
            if (!trimmed.StartsWith("{", StringComparison.Ordinal))
                return false;
            return trimmed.IndexOf("runtime-populated", StringComparison.OrdinalIgnoreCase) >= 0
                || trimmed.IndexOf("RUNTIME_POPULATED", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsRuntimeEvidenceJsonLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return false;
            string trimmed = line.Trim();
            if (!trimmed.StartsWith("{", StringComparison.Ordinal))
                return false;
            if (IsRuntimePlaceholderJsonLine(trimmed))
                return false;
            return (trimmed.IndexOf("\"order_state\":\"ENTRY_ORDER:", StringComparison.OrdinalIgnoreCase) >= 0
                    || trimmed.IndexOf("\"order_state\":\"EXIT_ORDER:", StringComparison.OrdinalIgnoreCase) >= 0)
                || (trimmed.IndexOf("\"entry_order_id\":\"", StringComparison.OrdinalIgnoreCase) >= 0
                    && trimmed.IndexOf("\"entry_order_id\":\"0\"", StringComparison.OrdinalIgnoreCase) < 0)
                || (trimmed.IndexOf("\"exit_order_id\":\"", StringComparison.OrdinalIgnoreCase) >= 0
                    && trimmed.IndexOf("\"exit_order_id\":\"0\"", StringComparison.OrdinalIgnoreCase) < 0);
        }

        private static bool HasJsonLineEvidence(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("{", StringComparison.Ordinal))
                {
                    if ((trimmed.IndexOf("\"order_state\":\"ENTRY_ORDER:", StringComparison.OrdinalIgnoreCase) >= 0
                            || trimmed.IndexOf("\"order_state\":\"EXIT_ORDER:", StringComparison.OrdinalIgnoreCase) >= 0)
                        || (trimmed.IndexOf("\"entry_order_id\":\"", StringComparison.OrdinalIgnoreCase) >= 0
                            && trimmed.IndexOf("\"entry_order_id\":\"0\"", StringComparison.OrdinalIgnoreCase) < 0)
                        || (trimmed.IndexOf("\"exit_order_id\":\"", StringComparison.OrdinalIgnoreCase) >= 0
                            && trimmed.IndexOf("\"exit_order_id\":\"0\"", StringComparison.OrdinalIgnoreCase) < 0))
                    {
                        return true;
                    }
                    if (trimmed.IndexOf("runtime-populated", StringComparison.OrdinalIgnoreCase) >= 0
                        || trimmed.IndexOf("RUNTIME_POPULATED", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }
                    return true;
                }
            }

            return false;
        }

        private static bool HasRuntimePlaceholderJsonLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                if (IsRuntimePlaceholderJsonLine(line))
                    return true;
            }

            return false;
        }

        private static IEnumerable<object> BuildSessionOpportunityEntries(SessionOpportunitySystemPack pack)
        {
            if (pack == null || !string.Equals(pack.SessionState, "SESSION_OPEN", StringComparison.OrdinalIgnoreCase))
            {
                return Enumerable.Empty<object>();
            }

            return new object[]
            {
                new
                {
                    session_id = "runtime-populated",
                    opportunity_id = "runtime-populated",
                    detected_at_utc = "RUNTIME_POPULATED",
                    symbol = "RUNTIME_POPULATED",
                    family = "RUNTIME_POPULATED",
                    edge = "RUNTIME_POPULATED",
                    route = "RUNTIME_POPULATED",
                    confidence = "RUNTIME_POPULATED",
                    market_context = "RUNTIME_POPULATED",
                    admission_verdict = "RUNTIME_POPULATED",
                    denial_verdict = string.Empty,
                    why_admitted = "RUNTIME_POPULATED",
                    why_denied = string.Empty,
                    economic_score = "RUNTIME_POPULATED",
                    expiry_outcome = "RUNTIME_POPULATED",
                    produced_order_intent = "RUNTIME_POPULATED",
                    died_without_order_intent = "RUNTIME_POPULATED"
                }
            };
        }

        private static IEnumerable<object> BuildSessionOrderLifecycleEntries(SessionOrderLifecyclePack pack)
        {
            if (pack == null || string.Equals(pack.FirstOrderLifecycleOutcome, "ORDER_NOT_ATTEMPTED", StringComparison.OrdinalIgnoreCase))
            {
                return Enumerable.Empty<object>();
            }

            return new object[]
            {
                new
                {
                    session_id = "runtime-populated",
                    order_event_id = "runtime-populated",
                    opportunity_id = "runtime-populated",
                    order_intent_id = "runtime-populated",
                    created_at_utc = "RUNTIME_POPULATED",
                    attempted_at_utc = "RUNTIME_POPULATED",
                    symbol = "RUNTIME_POPULATED",
                    side = "RUNTIME_POPULATED",
                    quantity = "RUNTIME_POPULATED",
                    route = "RUNTIME_POPULATED",
                    order_type = "RUNTIME_POPULATED",
                    price_context = "RUNTIME_POPULATED",
                    exchange_response = pack.FirstOrderLifecycleOutcome,
                    reject_code = "RUNTIME_POPULATED",
                    reject_text = "RUNTIME_POPULATED",
                    latency = "RUNTIME_POPULATED",
                    timeout_flag = "RUNTIME_POPULATED",
                    cancel_flag = "RUNTIME_POPULATED",
                    partial_fill_quantity = "RUNTIME_POPULATED",
                    cumulative_fill_quantity = "RUNTIME_POPULATED",
                    full_fill_flag = "RUNTIME_POPULATED",
                    session_close_relation = "RUNTIME_POPULATED"
                }
            };
        }

        private static IEnumerable<object> BuildSessionInterruptionEntries(SessionInterruptionRecoveryPack pack)
        {
            if (pack == null || string.Equals(pack.InterruptionCount, "0", StringComparison.OrdinalIgnoreCase))
            {
                return Enumerable.Empty<object>();
            }

            return new object[]
            {
                new
                {
                    session_id = "runtime-populated",
                    interruption_id = "runtime-populated",
                    timestamp = "RUNTIME_POPULATED",
                    last_good_opportunity_state = "RUNTIME_POPULATED",
                    last_good_order_state = "RUNTIME_POPULATED",
                    last_good_money_truth = "RUNTIME_POPULATED",
                    last_good_telegram_state = "RUNTIME_POPULATED",
                    last_good_operator_state = "RUNTIME_POPULATED",
                    exact_interruption_reason = pack.LastInterruptionReason,
                    exact_continuity_preserved = pack.ContinuityPreserved,
                    exact_continuity_lost = pack.ContinuityLost,
                    same_lineage_resume_legality = pack.SameLineageLegality,
                    new_lineage_requirement = pack.NewLineageRequirement,
                    session_certification_effect = pack.CertificationEffect
                }
            };
        }

        private static IEnumerable<object> BuildLiveOpportunityEntries(LiveOpportunityLedgerPack pack)
        {
            if (pack == null || !string.Equals(pack.OpportunitiesSeenCount, "RUNTIME_POPULATED", StringComparison.OrdinalIgnoreCase))
            {
                return Enumerable.Empty<object>();
            }

            return new object[]
            {
                new
                {
                    opportunity_id = "runtime-populated",
                    detected_at_utc = pack.FirstOpportunityDetectedAt,
                    symbol = "RUNTIME_POPULATED",
                    family = "RUNTIME_POPULATED",
                    edge = "RUNTIME_POPULATED",
                    route = "RUNTIME_POPULATED",
                    confidence = "RUNTIME_POPULATED",
                    admission_verdict = pack.FirstOpportunityOutcome,
                    denial_verdict = string.Empty,
                    reason = "RUNTIME_POPULATED",
                    execution_eligibility = "RUNTIME_POPULATED",
                    resulting_order_intent = "RUNTIME_POPULATED",
                    economic_score = "RUNTIME_POPULATED",
                    opportunity_expiry_outcome = "RUNTIME_POPULATED"
                }
            };
        }

        private static IEnumerable<object> BuildLiveOrderEntries(LiveOrderLedgerPack pack)
        {
            if (pack == null || !string.Equals(pack.OrdersAttemptedCount, "RUNTIME_POPULATED", StringComparison.OrdinalIgnoreCase))
            {
                return Enumerable.Empty<object>();
            }

            return new object[]
            {
                new
                {
                    order_event_id = "runtime-populated",
                    opportunity_id = "runtime-populated",
                    order_intent_id = "runtime-populated",
                    attempted_at_utc = "RUNTIME_POPULATED",
                    symbol = "RUNTIME_POPULATED",
                    side = "RUNTIME_POPULATED",
                    route = "RUNTIME_POPULATED",
                    order_type = "RUNTIME_POPULATED",
                    price_context = "RUNTIME_POPULATED",
                    quantity_context = "RUNTIME_POPULATED",
                    exchange_result = pack.FirstOrderOutcome,
                    reject_code = string.Empty,
                    reject_message = string.Empty,
                    latency = "RUNTIME_POPULATED",
                    partial_fill_quantity = "RUNTIME_POPULATED",
                    final_fill_quantity = "RUNTIME_POPULATED",
                    cancel_reason = string.Empty,
                    timeout_reason = string.Empty,
                    retry_chain = string.Empty
                }
            };
        }

        private static IEnumerable<object> BuildLiveEconomicConsequenceEntries(LiveEconomicConsequencePack pack)
        {
            if (pack == null || string.IsNullOrWhiteSpace(pack.LiveEconomicConsequenceVerdict))
            {
                return Enumerable.Empty<object>();
            }

            if (string.Equals(pack.RealMoneyImpact, "NO_REAL_MONEY_IMPACT_YET_NO_FILL_NO_POSITION", StringComparison.OrdinalIgnoreCase))
            {
                return Enumerable.Empty<object>();
            }

            return new object[]
            {
                new
                {
                    event_id = "runtime-populated",
                    event_family = "RUNTIME_POPULATED",
                    structural_money_impact = pack.StructuralMoneyImpact,
                    real_money_impact = pack.RealMoneyImpact,
                    fee_burden = pack.FeeBurden,
                    slippage_burden = "RUNTIME_POPULATED",
                    opportunity_cost = pack.OpportunityCost,
                    continuation_impact = "RUNTIME_POPULATED",
                    realized_money_truth_changed = pack.RealizedMoneyTruthChanged,
                    structural_only_money_truth = pack.NoFakeEconomicConsequence
                }
            };
        }

        private static object BuildCanonicalSystemState(CanonicalPaths paths, MachineSnapshot snapshot, RebuiltTrustStatus rebuiltTrustStatus, AutonomyStatus autonomyStatus, PublishResult publishResult, ValidationSummary validationSummary, AnalyticsBundle analyticsBundle)
        {
            var lawfulState = snapshot == null ? new SurfaceState() : (snapshot.LawfulState ?? new SurfaceState());
            var nextAction = snapshot == null ? new SurfaceState() : (snapshot.NextAction ?? new SurfaceState());
            var exactBlocker = DetermineExactBlocker(snapshot, rebuiltTrustStatus, autonomyStatus, publishResult);
            var routePath = ResolveRoutingMaterialPath(paths);
            var executionTruth = BuildCanonicalExecutionTruth(paths, snapshot);
            var telegramTruth = BuildTelegramTruth(paths);
            var systemStateDiskSession = paths == null ? null : ReadExecutionSessionStateFromDisk(Path.Combine(paths.RuntimeLiveRoot, "execution_session_state.json"));
            exactBlocker = DetermineDtoPrimaryExactBlocker(exactBlocker, executionTruth);
            string diskOneKernelBlocker = BuildOneKernelPrimaryBlockerFromScan(systemStateDiskSession == null ? null : systemStateDiskSession.CandidateScanTruth);
            string diskOneKernelNextAction = BuildOneKernelPrimaryNextActionFromScan(systemStateDiskSession == null ? null : systemStateDiskSession.CandidateScanTruth);
            if (!string.Equals(diskOneKernelBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && IsOneKernelPrimaryBlockerSafe(executionTruth))
                exactBlocker = diskOneKernelBlocker;
            string economicExactBlocker = BuildEconomicExactBlocker(analyticsBundle, executionTruth);
            bool policyFloorGap = string.Equals(economicExactBlocker, "POLICY_FLOOR_GAP", StringComparison.OrdinalIgnoreCase);
            if (ShouldPromoteEconomicExactBlocker(economicExactBlocker, executionTruth))
            {
                exactBlocker = economicExactBlocker;
                if (!policyFloorGap)
                    ApplyEconomicExactBlocker(executionTruth, economicExactBlocker);
            }
            var authoritativeLawfulState = DetermineAuthoritativeLawfulState(lawfulState, exactBlocker, executionTruth);
            var authoritativeNextAction = DetermineAuthoritativeNextAction(
                new SurfaceState { Value = FirstNonNone(diskOneKernelNextAction, nextAction == null ? null : nextAction.Value) },
                exactBlocker,
                executionTruth);
            var authoritativeCurrentOwner = BuildAuthoritativeCurrentOwner(executionTruth);
            string projectedTarget = FirstNonNone(executionTruth.ActiveTarget, "NONE");
            string projectedSymbol = ExtractSymbolFromTargetOrEdge(projectedTarget);
            string projectedSide = ExtractSideFromTargetOrEdge(projectedTarget);
            string projectedHorizon = ExtractHorizonFromTargetOrEdge(projectedTarget);
            string projectedOneKernelTarget = BuildTargetFromOneKernelCandidateScanTruth(executionTruth.CandidateScanTruth);
            string projectedDiskOneKernelTarget = BuildTargetFromOneKernelCandidateScanTruth(systemStateDiskSession == null ? null : systemStateDiskSession.CandidateScanTruth);
            if (!string.Equals(projectedDiskOneKernelTarget, "NONE", StringComparison.OrdinalIgnoreCase))
                projectedOneKernelTarget = projectedDiskOneKernelTarget;
            if (!HasPositiveCount(executionTruth.ActiveProofCount)
                && string.Equals(FirstNonNone(executionTruth.ActiveProofEdges, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(projectedOneKernelTarget, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                projectedTarget = projectedOneKernelTarget;
                projectedSymbol = ExtractSymbolFromTargetOrEdge(projectedTarget);
                projectedSide = ExtractSideFromTargetOrEdge(projectedTarget);
                projectedHorizon = ExtractHorizonFromTargetOrEdge(projectedTarget);
            }
            if (string.Equals(projectedTarget, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(projectedSide, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(projectedHorizon, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string recoveredTarget = BuildFallbackCurrentTargetFromBoards(systemStateDiskSession, string.Empty);
                if (!string.Equals(recoveredTarget, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    projectedTarget = recoveredTarget;
                    projectedSymbol = ExtractSymbolFromTargetOrEdge(projectedTarget);
                    projectedSide = ExtractSideFromTargetOrEdge(projectedTarget);
                    projectedHorizon = ExtractHorizonFromTargetOrEdge(projectedTarget);
                }
            }
            string projectedDecisionCardState = FirstNonNone(
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "decision_card_state"),
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "card_state"),
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "state"),
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "final_decision"),
                "SCAN_ONLY");

            bool isPaperMode = false;
            if (paths != null)
            {
                string activeMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(paths.SecretsRoot);
                if (string.Equals(activeMode, "mainnet_paper", StringComparison.OrdinalIgnoreCase))
                {
                    isPaperMode = true;
                }
            }

            if (isPaperMode && projectedDecisionCardState != null)
            {
                projectedDecisionCardState = projectedDecisionCardState.Replace("TESTNET", "PAPER");
            }

            string finalDecisionCardTruth = CompactTruthToken(executionTruth.DecisionCardTruth);
            string finalCandidateScanTruth = CompactTruthToken(executionTruth.CandidateScanTruth);
            if (isPaperMode)
            {
                if (finalDecisionCardTruth != null) finalDecisionCardTruth = finalDecisionCardTruth.Replace("TESTNET", "PAPER");
                if (finalCandidateScanTruth != null) finalCandidateScanTruth = finalCandidateScanTruth.Replace("TESTNET", "PAPER");
            }

            double missedAlpha = 0.0;
            double avoidedLoss = 0.0;
            int missedTradeCount = 0;
            double totalDrag = 0.0;
            int shadowActiveCount = 0;

            if (paths != null && !string.IsNullOrEmpty(paths.RuntimeProofsRoot))
            {
                string aesaPath = Path.Combine(paths.RuntimeProofsRoot, "total_strengthening_analytics.json");
                if (File.Exists(aesaPath))
                {
                    try
                    {
                        string content = File.ReadAllText(aesaPath);
                        if (!string.IsNullOrEmpty(content))
                        {
                            var dict = new SafeJson().Deserialize<Dictionary<string, object>>(content);
                            if (dict != null)
                            {
                                object val;
                                if (dict.TryGetValue("EstimatedMissedAlphaUsdt", out val) && val != null)
                                {
                                    double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out missedAlpha);
                                }
                                if (dict.TryGetValue("EstimatedAvoidedLossUsdt", out val) && val != null)
                                {
                                    double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out avoidedLoss);
                                }
                                if (dict.TryGetValue("MissedTradeCount", out val) && val != null)
                                {
                                    int.TryParse(val.ToString(), out missedTradeCount);
                                }
                                if (dict.TryGetValue("TotalExecutionDragUsdt", out val) && val != null)
                                {
                                    double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out totalDrag);
                                }
                                if (dict.TryGetValue("ShadowActiveCount", out val) && val != null)
                                {
                                    int.TryParse(val.ToString(), out shadowActiveCount);
                                }
                            }
                        }
                    }
                    catch
                    {
                        // ignored
                    }
                }
            }

            return new
            {
                aesa_missed_alpha_usdt = missedAlpha,
                aesa_avoided_loss_usdt = avoidedLoss,
                aesa_missed_trade_count = missedTradeCount,
                aesa_total_execution_drag_usdt = totalDrag,
                aesa_shadow_active_count = shadowActiveCount,
                Value = authoritativeLawfulState,
                Summary = lawfulState.Summary,
                local_time_zone = "Asia/Jerusalem",
                current_lawful_state = authoritativeLawfulState,
                current_blocker = exactBlocker,
                current_next_action = authoritativeNextAction,
                final_blocker = exactBlocker,
                final_next_action = authoritativeNextAction,
                mainnet_state = FirstNonNone(executionTruth.MainnetState, "LOCKED_NO_PROOF"),
                mainnet_locked = FirstNonNone(executionTruth.MainnetLocked, "true"),
                target = projectedTarget,
                current_target = projectedTarget,
                symbol = projectedSymbol,
                current_symbol = projectedSymbol,
                side = projectedSide,
                current_side = projectedSide,
                horizon = projectedHorizon,
                current_horizon = projectedHorizon,
                current_owner = authoritativeCurrentOwner,
                money_printing_state = BuildMoneyPrintingState(analyticsBundle, exactBlocker, executionTruth),
                economic_policy_floor = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.ExpectancyPolicyFloor : 0.0,
                economic_replay_expectancy_basis = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.CurrentBlendedExpectancy : 0.0,
                economic_effective_floor_expectancy = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.EffectiveFloorExpectancy : 0.0,
                economic_effective_floor_source = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.EffectiveFloorSource : "NONE",
                economic_effective_floor_gap = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.EffectiveFloorGap : 0.0,
                economic_policy_floor_gap = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.MonetizationGap : 0.0,
                economic_live_fully_loaded_expectancy = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.LiveFullyLoadedExpectancy : 0.0,
                economic_live_fully_loaded_count = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.LiveFullyLoadedCount : 0,
                economic_live_gross_expectancy = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.LiveGrossExpectancy : 0.0,
                economic_live_gross_count = analyticsBundle != null && analyticsBundle.ThresholdTransparency != null ? analyticsBundle.ThresholdTransparency.LiveGrossExpectancyCount : 0,
                economic_clean_regime = BuildEconomicCleanRegimeLine(analyticsBundle),
                economic_expectancy_source = "floor=effective;replay=ro;live=all;clean=learn",
                economic_replay_source_updated_utc = BuildEconomicReplaySourceUpdatedUtc(paths),
                economic_live_ledger_updated_utc = BuildEconomicLiveLedgerUpdatedUtc(paths),
                economic_source_freshness = BuildEconomicSourceFreshness(paths),
                global_blocker = policyFloorGap ? "MONEY_PRINTER_LOCKED_POLICY_FLOOR_GAP" : exactBlocker,
                global_economic_blocker = economicExactBlocker,
                slot_blocker = FirstNonNone(executionTruth.PublicBlocker, executionTruth.ExecutionTriggerBlocker, executionTruth.TestnetBudgetBlocker, executionTruth.ParallelProofBlocker, "NONE"),
                proof_learning_lane = executionTruth.ProofLearningLane,
                proof_learning_rotation_result = executionTruth.ProofLearningRotationResult,
                proof_learning_rotation_rejects = executionTruth.ProofLearningRotationRejects,
                proof_learning_no_legal_current = FirstNonNone(executionTruth.ProofLearningNoLegalCurrent, BuildProofLearningNoLegalCurrent(executionTruth)),
                proof_learning_no_legal_required = executionTruth.ProofLearningNoLegalRequired,
                live_symbol_admission_verdict = executionTruth.LiveSymbolAdmissionVerdict,
                live_symbol_admission_blocker = executionTruth.LiveSymbolAdmissionBlocker,
                live_symbol_admission_symbol = executionTruth.LiveSymbolAdmissionSymbol,
                live_symbol_admission_avg = executionTruth.LiveSymbolAdmissionAverage,
                live_symbol_admission_count = executionTruth.LiveSymbolAdmissionCount,
                cost_gate_breakdown = BuildCostGateBreakdown(executionTruth),
                slot_truth = BuildSlotTruth(executionTruth, exactBlocker),
                slot_1_truth = BuildSlotTruthLine(executionTruth, exactBlocker, 1),
                slot_2_truth = BuildSlotTruthLine(executionTruth, exactBlocker, 2),
                slot_3_truth = BuildSlotTruthLine(executionTruth, exactBlocker, 3),
                truth_namespace_verdict = executionTruth.TruthNamespaceVerdict,
                active_proof_truth = CompactTruthToken(executionTruth.ActiveProofTruth),
                active_submit_snapshot = CompactTruthToken(executionTruth.ActiveSubmitSnapshot),
                candidate_scan_truth = finalCandidateScanTruth,
                next_parallel_truth = CompactTruthToken(executionTruth.NextParallelTruth),
                decision_card_state = projectedDecisionCardState,
                card_state = projectedDecisionCardState,
                decision_card_truth = finalDecisionCardTruth,
                shadow_learning_truth = CompactTruthToken(executionTruth.ShadowLearningTruth),
                calibration_truth = CompactTruthToken(executionTruth.CalibrationTruth),
                microstructure_truth = CompactTruthToken(executionTruth.MicrostructureTruth),
                mainnet_simulator_truth = CompactTruthToken(executionTruth.MainnetSimulatorTruth),
                outcome_lab_truth = CompactTruthToken(executionTruth.OutcomeLabTruth),
                clean_scoreboard_truth = CompactTruthToken(executionTruth.CleanScoreboardTruth),
                no_trade_correctness_truth = CompactTruthToken(executionTruth.NoTradeCorrectnessTruth),
                best_missed_opportunity_truth = CompactTruthToken(executionTruth.BestMissedOpportunityTruth),
                heavy_loop_truth = CompactTruthToken(executionTruth.HeavyLoopTruth),
                ledger_integrity_truth = CompactTruthToken(executionTruth.LedgerIntegrityTruth),
                no_legal_slot_ranked_rejects = CompactTruthToken(executionTruth.NoLegalSlotRankedRejects),
                near_legal_edge_truth = CompactTruthToken(executionTruth.NearLegalEdgeTruth),
                oos_pass_low_cost_board = CompactTruthToken(executionTruth.OosPassLowCostBoard),
                oos_pass_mtc_proximity_board = CompactTruthToken(executionTruth.OosPassMtcProximityBoard),
                near_legal_cost_unlock_board = CompactTruthToken(executionTruth.NearLegalCostUnlockBoard),
                liquidity_first_oos_miner_board = CompactTruthToken(executionTruth.LiquidityFirstOosMinerBoard),
                false_negative_probation_queue = CompactTruthToken(executionTruth.FalseNegativeProbationQueue),
                expected_move_reality_board = CompactTruthToken(executionTruth.ExpectedMoveRealityBoard),
                event_strength_queue_board = CompactTruthToken(executionTruth.EventStrengthQueueBoard),
                oos_near_pass_queue = CompactTruthToken(executionTruth.OosNearPassQueue),
                oos_near_pass_repair_board = CompactTruthToken(executionTruth.OosNearPassRepairBoard),
                side_court_execution_queue = CompactTruthToken(executionTruth.SideCourtExecutionQueue),
                cost_compression_watchlist = CompactTruthToken(executionTruth.CostCompressionWatchlist),
                oos_pass_gap_board = CompactTruthToken(executionTruth.OosPassGapBoard),
                oos_fail_distribution_board = CompactTruthToken(executionTruth.OosFailDistributionBoard),
                oos_fail_outcome_audit_board = CompactTruthToken(executionTruth.OosFailOutcomeAuditBoard),
                oos_pass_dry_gate_board = CompactTruthToken(executionTruth.OosPassDryGateBoard),
                oos_pass_card_hydration_board = CompactTruthToken(executionTruth.OosPassCardHydrationBoard),
                market_radar_board = CompactTruthToken(executionTruth.MarketRadarBoard),
                event_trigger_board = CompactTruthToken(executionTruth.EventTriggerBoard),
                blocker_backoff_board = CompactTruthToken(executionTruth.BlockerBackoffBoard),
                adaptive_horizon_board = CompactTruthToken(executionTruth.AdaptiveHorizonBoard),
                ev_ranking_board = CompactTruthToken(executionTruth.EvRankingBoard),
                outcome_learning_board = CompactTruthToken(executionTruth.OutcomeLearningBoard),
                live_symbol_admission_reason = CompactTruthToken(executionTruth.LiveSymbolAdmissionReason),
                outcome_lab_due_count = executionTruth.OutcomeLabDueCount,
                outcome_lab_last_result = CompactTruthToken(executionTruth.OutcomeLabLastResult),
                clean_scoreboard_by_horizon = CompactTruthToken(executionTruth.CleanScoreboardByHorizon),
                hot_legacy_noise_verdict = CompactTruthToken(executionTruth.HotLegacyNoiseVerdict),
                fast_heavy_loop_health = CompactTruthToken(executionTruth.FastHeavyLoopHealth),
                price_source_truth = CompactTruthToken(executionTruth.PriceSourceTruth),
                stale_owner_truth = CompactTruthToken(executionTruth.StaleOwnerTruth),
                legal_slot_dry_proof_truth = CompactTruthToken(executionTruth.LegalSlotDryProofTruth),
                health_state_truth = CompactTruthToken(executionTruth.HealthStateTruth),
                microstructure_fill_truth = CompactTruthToken(executionTruth.MicrostructureFillTruth),
                risk_sizing_truth = CompactTruthToken(executionTruth.RiskSizingTruth),
                cost_forensic_truth = CompactTruthToken(executionTruth.CostForensicTruth),
                missed_opportunity_truth = CompactTruthToken(executionTruth.MissedOpportunityTruth),
                pre_cost_alpha_board = CompactTruthToken(executionTruth.PreCostAlphaBoard),
                post_cost_opportunity_board = CompactTruthToken(executionTruth.PostCostOpportunityBoard),
                expectation_calibration_board = CompactTruthToken(executionTruth.ExpectationCalibrationBoard),
                reject_distribution_truth = CompactTruthToken(executionTruth.RejectDistributionTruth),
                oos_false_negative_truth = CompactTruthToken(executionTruth.OosFalseNegativeTruth),
                price_scale_sanity_truth = CompactTruthToken(executionTruth.PriceScaleSanityTruth),
                money_printer_readiness_truth = CompactTruthToken(executionTruth.MoneyPrinterReadinessTruth),
                alpha_verdict = executionTruth.AlphaVerdict,
                execution_verdict = executionTruth.ExecutionVerdict,
                trade_verdict = executionTruth.TradeVerdict,
                telegram_delivery_truth = CompactTruthToken("health=" + telegramTruth.TelegramHealthState + "|current=" + telegramTruth.TgLastDeliveredCurrentness),
                mode = executionTruth.Mode,
                execution_truth_state = executionTruth.ExecutionTruthState,
                runtime_readback_convergence_state = BuildRuntimeReadbackConvergenceState(executionTruth),
                runtime_readback_convergence_action = BuildRuntimeReadbackConvergenceAction(executionTruth),
                runtime_readback_age_sec = executionTruth.ExecutionSessionAgeSec,
                mainnet_edge_state = executionTruth.MainnetState,
                proof_owner_edge_id = executionTruth.ProofOwnerEdgeId,
                proof_owner_symbol = executionTruth.ProofOwnerSymbol,
                proof_owner_side = executionTruth.ProofOwnerSide,
                proof_owner_horizon = executionTruth.ProofOwnerHorizon,
                proof_owner_entry_price = executionTruth.ProofOwnerEntryPrice,
                proof_owner_mark_price = executionTruth.ProofOwnerMarkPrice,
                price_basis_last = executionTruth.PriceBasisLast,
                price_basis_mark = executionTruth.PriceBasisMark,
                pnl_basis = executionTruth.PnlBasis,
                liquidation_basis = executionTruth.LiquidationBasis,
                proof_owner_position_amt = executionTruth.ProofOwnerPositionAmt,
                exchange_unrealized_pnl = executionTruth.ExchangeUnrealizedPnl,
                entry_limit_price = executionTruth.EntryLimitPrice,
                active_proof_count = executionTruth.ActiveProofCount,
                active_proof_edge_id = executionTruth.ActiveProofEdges,
                active_proof_edges = executionTruth.ActiveProofEdges,
                parallel_proof_slots = executionTruth.ParallelProofSlots,
                evaluated_proof_count = executionTruth.EvaluatedProofCount,
                proof_state = executionTruth.ProofState,
                proof_verdict = executionTruth.ProofVerdict,
                last_proof_edge = executionTruth.LastProofEdge,
                last_proof_edge_id = executionTruth.LastProofEdge,
                last_proof_symbol = BuildLastProofSymbol(executionTruth.LastProofEdge),
                last_proof_verdict = executionTruth.LastProofVerdict,
                last_proof_family_status = executionTruth.LastProofFamilyStatus,
                last_proof_root_cause = executionTruth.LastProofRootCause,
                ready_testnet_edge_count = BuildUniqueReadyEdgeCount(executionTruth),
                parallel_proof_capacity_remaining = executionTruth.ParallelProofCapacityRemaining,
                parallel_pilot_capacity = executionTruth.ParallelPilotCapacity,
                configured_parallel_slots = executionTruth.ConfiguredParallelSlots,
                active_parallel_slots = executionTruth.ActiveParallelSlots,
                active_slots = executionTruth.ActiveParallelSlots,
                latent_parallel_capacity = executionTruth.LatentParallelCapacity,
                latent_slots = executionTruth.LatentParallelCapacity,
                executable_parallel_remaining = executionTruth.ExecutableParallelRemaining,
                executable_slots = executionTruth.ExecutableParallelRemaining,
                parallel_pilot_targets = executionTruth.ParallelPilotTargets,
                multi_edge_pool_top_testnet_edge = executionTruth.MultiEdgePoolTopEdge,
                exit_lifecycle_state = executionTruth.ExitLifecycleState,
                stale_exit_order_id = executionTruth.StaleExitOrderId,
                active_exit_order_id = executionTruth.ActiveExitOrderId,
                active_exit_order_status = executionTruth.ActiveExitOrderStatus,
                open_order_reconciliation_state = executionTruth.OpenOrderReconciliationState,
                proof_hydration_state = executionTruth.ProofHydrationState,
                exchange_open_position_count = executionTruth.ExchangeOpenPositionCount,
                exchange_open_positions_summary = executionTruth.ExchangeOpenPositionsSummary,
                exchange_position_reconciliation_state = executionTruth.ExchangePositionReconciliationState,
                exchange_history_hydration_state = executionTruth.ExchangeHistoryHydrationState,
                exchange_history_lookback_utc = executionTruth.ExchangeHistoryLookbackUtc,
                exchange_history_blocker = executionTruth.ExchangeHistoryBlocker,
                exchange_open_order_count = executionTruth.ExchangeOpenOrderCount,
                exchange_open_orders_summary = executionTruth.ExchangeAccountOpenOrderSummary,
                exchange_account_open_order_summary = executionTruth.ExchangeAccountOpenOrderSummary,
                proof_monitor_state = executionTruth.ProofMonitorState,
                proof_monitor_owner = executionTruth.ProofMonitorOwner,
                proof_monitor_api_code = executionTruth.ProofMonitorApiCode,
                proof_monitor_error_class = executionTruth.ProofMonitorErrorClass,
                proof_monitor_api_message = executionTruth.ProofMonitorApiMessage,
                proof_monitor_retry_after_utc = executionTruth.ProofMonitorRetryAfterUtc,
                proof_monitor_position_safety = executionTruth.ProofMonitorPositionSafety,
                parallel_proof_blocker = executionTruth.ParallelProofBlocker,
                entry_quality_verdict = executionTruth.EntryQualityVerdict,
                entry_root_cause = executionTruth.EntryRootCause,
                root_cause = BuildSystemRootCause(executionTruth),
                capital_growth_state = executionTruth.CapitalGrowthState,
                weekly_growth_target_pct = executionTruth.WeeklyGrowthTargetPct,
                daily_growth_target_pct = executionTruth.DailyGrowthTargetPct,
                monthly_projected_growth_pct = executionTruth.MonthlyProjectedGrowthPct,
                fee_model_version = executionTruth.FeeModelVersion,
                fee_source = executionTruth.FeeSource,
                bnb_fee_discount_pct = executionTruth.BnbFeeDiscountPct,
                maker_fee_rate = executionTruth.MakerFeeRate,
                taker_fee_rate = executionTruth.TakerFeeRate,
                round_trip_taker_fee_bps = executionTruth.RoundTripTakerFeeBps,
                analysis_market = executionTruth.AnalysisMarket,
                execution_market = executionTruth.ExecutionMarket,
                capital_growth_required_state = executionTruth.CapitalGrowthRequiredState,
                capital_growth_blocker = executionTruth.CapitalGrowthBlocker,
                capital_growth_next_action = executionTruth.CapitalGrowthNextAction,
                capital_growth_candidate = executionTruth.CapitalGrowthCandidate,
                capital_growth_candidate_mtc = executionTruth.CapitalGrowthCandidateMtc,
                capital_growth_required_mtc = executionTruth.CapitalGrowthRequiredMtc,
                capital_growth_candidate_weekly_pct = executionTruth.CapitalGrowthCandidateWeeklyPct,
                capital_growth_weekly_gap_pct = executionTruth.CapitalGrowthWeeklyGapPct,
                risk_score = executionTruth.RiskScore,
                confidence_score = executionTruth.ConfidenceScore,
                proof_score = executionTruth.ProofScore,
                recommended_position_size = executionTruth.RecommendedPositionSize,
                recommended_position_size_usd = executionTruth.RecommendedPositionSizeUsd,
                recommended_position_size_raw = executionTruth.RecommendedPositionSizeRaw,
                allocation_score = executionTruth.AllocationScore,
                recommended_leverage = executionTruth.RecommendedLeverage,
                size_reason = executionTruth.SizeReason,
                leverage_reason = executionTruth.LeverageReason,
                best_fee_route = executionTruth.BestFeeRoute,
                best_fee_route_symbol = executionTruth.BestFeeRouteSymbol,
                best_fee_route_style = executionTruth.BestFeeRouteStyle,
                best_fee_route_round_trip_fee_bps = executionTruth.BestFeeRouteRoundTripFeeBps,
                native_taker_round_trip_fee_bps = executionTruth.NativeTakerRoundTripFeeBps,
                fee_route_savings_bps = executionTruth.FeeRouteSavingsBps,
                fee_route_projection_state = executionTruth.FeeRouteProjectionState,
                fee_route_blocker = executionTruth.FeeRouteBlocker,
                execution_policy = executionTruth.ExecutionPolicy,
                quote_route_universe = executionTruth.QuoteRouteUniverse,
                best_execution_route = executionTruth.BestExecutionRoute,
                best_execution_symbol = executionTruth.BestExecutionSymbol,
                best_execution_quote = executionTruth.BestExecutionQuote,
                best_execution_order_style = executionTruth.BestExecutionOrderStyle,
                maker_expected_net = executionTruth.MakerExpectedNet,
                taker_expected_net = executionTruth.TakerExpectedNet,
                maker_fill_probability = executionTruth.MakerFillProbability,
                maker_route_proof_state = executionTruth.MakerRouteProofState,
                maker_route_observed_samples = executionTruth.MakerRouteObservedSamples,
                maker_route_required_samples = executionTruth.MakerRouteRequiredSamples,
                maker_route_proof_blocker = executionTruth.MakerRouteProofBlocker,
                maker_route_next_action = executionTruth.MakerRouteNextAction,
                fast_maker_precheck_state = executionTruth.FastMakerPrecheckState,
                fast_maker_precheck_blocker = executionTruth.FastMakerPrecheckBlocker,
                maker_pilot_policy = executionTruth.MakerPilotPolicy,
                maker_fill_monitor_state = executionTruth.MakerFillMonitorState,
                maker_order_ttl_sec = executionTruth.MakerOrderTtlSec,
                taker_fallback_allowed = executionTruth.TakerFallbackAllowed,
                taker_fallback_reason = executionTruth.TakerFallbackReason,
                route_selection_state = executionTruth.RouteSelectionState,
                route_selection_action = executionTruth.RouteSelectionAction,
                route_selection_next_action = executionTruth.RouteSelectionAction,
                route_selection_blocker = executionTruth.RouteSelectionBlocker,
                edge_selection_model = executionTruth.EdgeSelectionModel,
                profit_velocity_score = executionTruth.ProfitVelocityScore,
                expected_net_per_hour = executionTruth.ExpectedNetPerHour,
                fully_loaded_net = executionTruth.FullyLoadedNet,
                cost_gross = executionTruth.CostGross,
                max_cost_gross = executionTruth.MaxCostGross,
                move_to_cost_ratio = executionTruth.MoveToCostRatio,
                move_to_cost_required = executionTruth.MoveToCostRequired,
                cost_stack_bps = executionTruth.CostStackBps,
                maker_fill_score = executionTruth.MakerFillScore,
                expected_hold_hours = executionTruth.ExpectedHoldHours,
                mtc_gap_to_priority = executionTruth.MtcGapToPriority,
                mtc_repair_owner = executionTruth.MtcRepairOwner,
                telegram_health_state = telegramTruth.TelegramHealthState,
                telegram_exact_owner = telegramTruth.TelegramExactOwner,
                telegram_next_action = string.Equals(exactBlocker, "MANAGED_EXPOSURE_OVER_CAP", StringComparison.OrdinalIgnoreCase) ? "MONITOR_MANAGED_ORDERS" : telegramTruth.TelegramNextAction,
                telegram_last_error = telegramTruth.TelegramLastError,
                telegram_last_observed_owner = telegramTruth.LastObservedOwner,
                telegram_last_delivered_owner = telegramTruth.LastDeliveredOwner,
                telegram_last_delivered_owner_currentness = telegramTruth.TgLastDeliveredCurrentness,
                proof_score_delta = executionTruth.ProofScoreDelta,
                confidence_delta = executionTruth.ConfidenceDelta,
                risk_delta = executionTruth.RiskDelta,
                family_status = executionTruth.FamilyStatus,
                next_family_action = executionTruth.NextFamilyAction,
                allocation_change = executionTruth.AllocationChange,
                // BLOCKER-TRUTH LAW: exact_blocker covers execution/deployment blockers only.
                // exact_blocker_scope documents this explicitly so operators cannot confuse absence with "no economic blocker".
                exact_blocker = exactBlocker,
                exact_blocker_scope = "EXEC_ONLY;econ_separate",
                exact_economic_blocker = string.Equals(economicExactBlocker, "POLICY_FLOOR_GAP", StringComparison.OrdinalIgnoreCase)
                    ? string.Format("POLICY_FLOOR_GAP:eff={0:F4}/{2:F4};gap={3:F4};src={1};replay={4:F4};fl={5:F4}n{6};gross={7:F4}n{8}",
                        analyticsBundle.ThresholdTransparency.EffectiveFloorExpectancy,
                        analyticsBundle.ThresholdTransparency.EffectiveFloorSource,
                        analyticsBundle.ThresholdTransparency.ExpectancyPolicyFloor,
                        analyticsBundle.ThresholdTransparency.EffectiveFloorGap,
                        analyticsBundle.ThresholdTransparency.CurrentBlendedExpectancy,
                        analyticsBundle.ThresholdTransparency.LiveFullyLoadedExpectancy,
                        analyticsBundle.ThresholdTransparency.LiveFullyLoadedCount,
                        analyticsBundle.ThresholdTransparency.LiveGrossExpectancy,
                        analyticsBundle.ThresholdTransparency.LiveGrossExpectancyCount)
                    : string.Empty,
                machine_verdict = snapshot == null ? null : snapshot.MachineVerdict,
                rebuilt_truth_verdict = rebuiltTrustStatus == null || rebuiltTrustStatus.FinalClosure == null ? null : rebuiltTrustStatus.FinalClosure.FinalTrustVerdict,
                session_verdict = rebuiltTrustStatus == null || rebuiltTrustStatus.FirstRealMarketSessionCourt == null ? null : rebuiltTrustStatus.FirstRealMarketSessionCourt.CourtOutcome,
                session_go_no_go = string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase) ? executionTruth.PermanentAutonomyState : (rebuiltTrustStatus == null || rebuiltTrustStatus.PostFirstSessionGoNoGoGovernor == null ? null : rebuiltTrustStatus.PostFirstSessionGoNoGoGovernor.GoNoGoVerdict),
                external_owner_truth = new
                {
                    secrets_root = paths == null ? null : paths.SecretsRoot,
                    binance_testnet_present = HasBinanceTestnetSecrets(paths),
                    telegram_present = HasTelegramSecrets(paths),
                    routing_present = !string.IsNullOrWhiteSpace(routePath),
                    routing_path = routePath ?? "UNRESOLVED"
                },
                runtime_truth = new
                {
                    service_summary = snapshot == null || snapshot.ServiceState == null ? null : snapshot.ServiceState.Summary,
                    service_blocker = snapshot == null || snapshot.ServiceState == null ? null : snapshot.ServiceState.CurrentBlocker,
                    firewall_pass = snapshot != null && snapshot.FirewallState != null && snapshot.FirewallState.Pass,
                    firewall_violations = snapshot == null || snapshot.FirewallState == null ? new string[0] : snapshot.FirewallState.Violations.ToArray(),
                    active_violations = snapshot == null ? new string[0] : snapshot.Violations.ToArray()
                },
                deployment_truth = new
                {
                    publish_success = publishResult != null && publishResult.Success,
                    publish_blocker = publishResult == null ? null : publishResult.ExactBlocker,
                    live_payload_locked = publishResult != null && publishResult.LivePayloadLocked
                },
                autonomy_truth = new
                {
                    final_classification = autonomyStatus == null ? null : autonomyStatus.FinalClassification,
                    current_lawful_state = autonomyStatus == null ? null : autonomyStatus.CurrentLawfulState,
                    current_blocker = autonomyStatus == null ? null : autonomyStatus.CurrentBlocker
                },
                validation_truth = new
                {
                    passed = validationSummary == null ? 0 : validationSummary.PassedCount,
                    failed = validationSummary == null ? 0 : validationSummary.FailedCount,
                    total = validationSummary == null ? 0 : validationSummary.Cases.Count
                },
                execution_truth = new
                {
                    compacted = true,
                    execution_truth_state = executionTruth.ExecutionTruthState,
                    mode = executionTruth.Mode,
                    services = snapshot == null || snapshot.ServiceState == null ? 0 : snapshot.ServiceState.RunningServices,
                    speed_ms = executionTruth.SpeedMs,
                    candidate_count = executionTruth.CandidateCount,
                    blocked_candidate_count = executionTruth.BlockedCandidateCount,
                    testnet_edge_count = executionTruth.EdgeCount,
                    mainnet_edge_count = executionTruth.MainnetEdgeCount,
                    mainnet_state = executionTruth.MainnetState,
                    mainnet_locked = executionTruth.MainnetLocked,
                    public_blocker = executionTruth.PublicBlocker,
                    raw_blocker = executionTruth.RawBlocker,
                    exact_blocker = exactBlocker,
                    current_blocker = exactBlocker,
                    current_owner = authoritativeCurrentOwner,
                    current_next_action = authoritativeNextAction,
                    public_next_action = executionTruth.PublicNextAction,
                    order_submit_result = executionTruth.OrderSubmitResult,
                    order_submit_error = executionTruth.OrderSubmitError,
                    proof_state = executionTruth.ProofState,
                    proof_verdict = executionTruth.ProofVerdict,
                    active_proof_count = executionTruth.ActiveProofCount,
                    active_proof_edge_id = executionTruth.ActiveProofEdges,
                    active_proof_edges = executionTruth.ActiveProofEdges,
                    proof_owner_edge_id = executionTruth.ProofOwnerEdgeId,
                    proof_owner_symbol = executionTruth.ProofOwnerSymbol,
                    proof_owner_side = executionTruth.ProofOwnerSide,
                    proof_owner_horizon = executionTruth.ProofOwnerHorizon,
                    proof_owner_order_id = executionTruth.ProofOwnerOrderId,
                    proof_owner_status = executionTruth.ProofOwnerStatus,
                    exit_lifecycle_state = executionTruth.ExitLifecycleState,
                    exchange_open_position_count = executionTruth.ExchangeOpenPositionCount,
                    exchange_open_order_count = executionTruth.ExchangeOpenOrderCount,
                    exchange_open_orders_summary = executionTruth.ExchangeAccountOpenOrderSummary,
                    exchange_account_open_order_summary = executionTruth.ExchangeAccountOpenOrderSummary,
                    open_order_reconciliation_state = executionTruth.OpenOrderReconciliationState,
                    active_exit_order_id = executionTruth.ActiveExitOrderId,
                    active_exit_order_status = executionTruth.ActiveExitOrderStatus,
                    ready_testnet_edge_count = BuildUniqueReadyEdgeCount(executionTruth),
                    parallel_proof_capacity_remaining = executionTruth.ParallelProofCapacityRemaining,
                    parallel_proof_blocker = executionTruth.ParallelProofBlocker,
                    configured_parallel_slots = executionTruth.ConfiguredParallelSlots,
                    active_parallel_slots = executionTruth.ActiveParallelSlots,
                    latent_parallel_capacity = executionTruth.LatentParallelCapacity,
                    executable_parallel_remaining = executionTruth.ExecutableParallelRemaining,
                    best_execution_symbol = executionTruth.BestExecutionSymbol,
                    best_stable_side = executionTruth.BestStableSide,
                    best_stable_horizon = executionTruth.BestStableHorizon,
                    fast_maker_precheck_state = executionTruth.FastMakerPrecheckState,
                    fast_maker_precheck_blocker = executionTruth.FastMakerPrecheckBlocker,
                    maker_fill_probability = executionTruth.MakerFillProbability,
                    fully_loaded_net = executionTruth.FullyLoadedNet,
                    cost_gross = executionTruth.CostGross,
                    max_cost_gross = executionTruth.MaxCostGross,
                    move_to_cost_ratio = executionTruth.MoveToCostRatio,
                    move_to_cost_required = executionTruth.MoveToCostRequired,
                    cost_blocker_component = executionTruth.CostBlockerComponent,
                    oos_status = executionTruth.OosStatus,
                    oos_finality = executionTruth.OosFinality,
                    side_court_verdict = executionTruth.SideCourtVerdict,
                    decision_card_state = projectedDecisionCardState,
                    card_state = projectedDecisionCardState,
                    compatibility_surfaces = "TOP_LEVEL_ONLY",
                    compatibility_surface_count = BuildCompatibilitySurfaceCount(executionTruth),
                    outcome_lab_due_count = executionTruth.OutcomeLabDueCount,
                    outcome_lab_last_result = CompactTruthToken(executionTruth.OutcomeLabLastResult),
                    fast_heavy_loop_health = CompactTruthToken(executionTruth.FastHeavyLoopHealth),
                    execution_session_age_sec = executionTruth.ExecutionSessionAgeSec,
                    execution_session_writer_pid = executionTruth.ExecutionSessionWriterPid,
                    execution_session_refresh_verdict = executionTruth.ExecutionSessionRefreshVerdict,
                    execution_session_refresh_blocker = executionTruth.ExecutionSessionRefreshBlocker,
                    execution_session_last_write_utc = executionTruth.ExecutionSessionLastWriteUtc
                },
                analytics_cockpit = BuildCompactAnalyticsCockpit(analyticsBundle),
                refreshed_at_utc = DateTime.UtcNow.ToString("O"),
                refreshed_at_israel = IsraelNowString()
            };
        }

        private static string BuildEconomicExactBlocker(AnalyticsBundle analyticsBundle, CanonicalExecutionTruthView executionTruth)
        {
            if (analyticsBundle == null
                || analyticsBundle.ThresholdTransparency == null
                || analyticsBundle.ThresholdTransparency.AbovePolicyFloor)
                return "NONE";
            if (HasSlotScopedPolicyFloorProofCandidate(executionTruth))
                return "NONE";
            return "POLICY_FLOOR_GAP";
        }

        private static bool HasSlotScopedPolicyFloorProofCandidate(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return false;
            string mainnet = FirstNonNone(executionTruth.MainnetState, "LOCKED_NO_PROOF");
            if (!string.Equals(mainnet, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mainnet, "LOCKED", StringComparison.OrdinalIgnoreCase))
                return false;
            if (HasPositiveCount(executionTruth.ActiveProofCount)
                || HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                || HasPositiveCount(executionTruth.ExchangeOpenOrderCount))
                return false;
            if (!string.Equals(FirstNonNone(executionTruth.FastMakerPrecheckState, "NONE"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(FirstNonNone(executionTruth.FastMakerPrecheckBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(FirstNonNone(executionTruth.EntryQualityVerdict, "NONE"), "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase))
                return false;
            decimal mtc = ParseExecutionTruthDecimal(FirstNonNone(executionTruth.MoveToCostRatio, executionTruth.CurrentMtc, "0"), 0m);
            decimal required = ParseExecutionTruthDecimal(FirstNonNone(executionTruth.MoveToCostRequired, executionTruth.CapitalGrowthRequiredMtc, "1.2000"), 1.2m);
            if (required <= 0m)
                required = 1.2m;
            decimal fullyLoadedNet = ParseExecutionTruthDecimal(FirstNonNone(executionTruth.FullyLoadedNet, "0"), 0m);
            decimal makerNet = ParseExecutionTruthDecimal(FirstNonNone(executionTruth.MakerExpectedNet, "0"), 0m);
            if (mtc < required || Math.Max(fullyLoadedNet, makerNet) <= 0m)
                return false;
            if (!IsSlotScopedPolicyFloorSoftBlocker(FirstNonNone(executionTruth.PublicBlocker, executionTruth.RawBlocker, executionTruth.ParallelProofBlocker, "NONE")))
                return false;
            if (!IsSlotScopedPolicyFloorSoftBlocker(FirstNonNone(executionTruth.CostBlockerComponent, "NONE")))
                return false;
            return true;
        }

        private static bool IsSlotScopedPolicyFloorSoftBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return true;
            return string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_ROUTE_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "LEAD_LAG_SWEEP_BLOCKED", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("MAKER_FILL", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool ShouldPromoteEconomicExactBlocker(string economicExactBlocker, CanonicalExecutionTruthView executionTruth)
        {
            if (string.Equals(FirstNonNone(economicExactBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(FirstNonNone(economicExactBlocker, "NONE"), "POLICY_FLOOR_GAP", StringComparison.OrdinalIgnoreCase))
                return false;
            if (executionTruth == null)
                return true;
            return !HasPositiveCount(executionTruth.ActiveProofCount)
                && !HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                && !HasPositiveCount(executionTruth.ExchangeOpenOrderCount);
        }

        private static void ApplyEconomicExactBlocker(CanonicalExecutionTruthView executionTruth, string economicExactBlocker)
        {
            if (executionTruth == null)
                return;
            string blocker = FirstNonNone(economicExactBlocker, "POLICY_FLOOR_GAP");
            executionTruth.ReadyEdgeCount = "0";
            executionTruth.EdgeCount = "0";
            executionTruth.ExecutableParallelRemaining = "0";
            executionTruth.MultiEdgePoolTopEdge = "NONE";
            executionTruth.TargetClass = "Candidate";
            executionTruth.TestnetState = "NO_EXECUTABLE_TESTNET_EDGE";
            executionTruth.PublicBlocker = blocker;
            executionTruth.PublicNextAction = "FIX_EXACT_BLOCKER";
            executionTruth.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            executionTruth.PermanentAutonomyBlocker = blocker;
            executionTruth.PermanentAutonomyNextAction = "FIX_EXACT_BLOCKER";
        }

        private static string BuildMoneyPrintingState(AnalyticsBundle analyticsBundle, string exactBlocker, CanonicalExecutionTruthView executionTruth)
        {
            string blocker = FirstNonNone(exactBlocker, "NONE");
            if (analyticsBundle != null
                && analyticsBundle.ThresholdTransparency != null
                && !analyticsBundle.ThresholdTransparency.AbovePolicyFloor)
            {
                if (HasSlotScopedPolicyFloorProofCandidate(executionTruth))
                    return "TESTNET_SLOT_PROOF_ALLOWED_POLICY_FLOOR_BELOW";
                return "NOT_PRINTING_POLICY_FLOOR_GAP";
            }
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NOT_PRINTING_BLOCKED_BY_" + blocker;
            return "PRINTING_ELIGIBLE_PENDING_LIVE_PROOF";
        }

        private static string BuildEconomicReplaySourceUpdatedUtc(CanonicalPaths paths)
        {
            if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeProofsRoot))
                return "NONE";
            string livePnl = Path.Combine(paths.RuntimeProofsRoot, "live_pnl_contract.json");
            string ownerMonetization = Path.Combine(paths.RuntimeProofsRoot, "owner_monetization_contract.json");
            string livePnlUpdated = BuildFileUpdatedUtc(livePnl);
            if (!string.Equals(livePnlUpdated, "NONE", StringComparison.OrdinalIgnoreCase))
                return livePnlUpdated;
            return BuildFileUpdatedUtc(ownerMonetization);
        }

        private static string BuildEconomicLiveLedgerUpdatedUtc(CanonicalPaths paths)
        {
            if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
                return "NONE";
            return BuildFileUpdatedUtc(Path.Combine(paths.RuntimeLiveRoot, "live_economic_consequence_ledger.jsonl"));
        }

        private static string BuildEconomicCleanRegimeLine(AnalyticsBundle analyticsBundle)
        {
            if (analyticsBundle == null || analyticsBundle.ThresholdTransparency == null)
                return "clean=UNKNOWN|n=0|fl=0|gap=0.06";
            var t = analyticsBundle.ThresholdTransparency;
            return "clean=" + ShortCleanRegimeState(FirstNonNone(t.CleanRegimeState, "UNKNOWN"))
                + "|start=" + ShortUtc(FirstNonNone(t.CleanRegimeStartedUtc, "NONE"))
                + "|n=" + t.CleanFullyLoadedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|fl=" + t.CleanFullyLoadedExpectancy.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|gap=" + t.CleanPolicyFloorGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|learn";
        }

        private static string ShortCleanRegimeState(string state)
        {
            if (string.Equals(state, "POST_FIX_CLEAN_REGIME_COLLECTING", StringComparison.OrdinalIgnoreCase))
                return "COLLECTING";
            if (string.Equals(state, "POST_FIX_CLEAN_REGIME_ABOVE_FLOOR", StringComparison.OrdinalIgnoreCase))
                return "ABOVE_FLOOR";
            if (string.Equals(state, "POST_FIX_CLEAN_REGIME_BELOW_FLOOR", StringComparison.OrdinalIgnoreCase))
                return "BELOW_FLOOR";
            if (string.Equals(state, "POST_FIX_CLEAN_REGIME_MARKER_MISSING", StringComparison.OrdinalIgnoreCase))
                return "MARKER_MISSING";
            return CompactTruthToken(state);
        }

        private static string BuildEconomicSourceFreshness(CanonicalPaths paths)
        {
            string replay = BuildEconomicReplaySourceUpdatedUtc(paths);
            string live = BuildEconomicLiveLedgerUpdatedUtc(paths);
            string state = !string.Equals(replay, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(live, "NONE", StringComparison.OrdinalIgnoreCase)
                ? "REPLAY_AND_LIVE_SEEN"
                : (!string.Equals(replay, "NONE", StringComparison.OrdinalIgnoreCase) ? "REPLAY_ONLY_SEEN" : "ECONOMIC_SOURCE_MISSING");
            return "state=" + state + "|replay=" + ShortUtc(replay) + "|live=" + ShortUtc(live);
        }

        private static string BuildFileUpdatedUtc(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return "NONE";
                return File.GetLastWriteTimeUtc(path).ToString("O");
            }
            catch
            {
                return "NONE";
            }
        }

        private static string ShortUtc(string value)
        {
            string safe = FirstNonNone(value, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return safe.Length > 19 ? safe.Substring(0, 19) + "Z" : safe;
        }

        private static string BuildCostGateBreakdown(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "mtc=NONE|need=NONE|net=NONE|block=NO_EXECUTION_TRUTH";
            string canonicalBlocker = FirstNonNone(executionTruth.PublicBlocker, executionTruth.ExecutionFeasibilityBlocker, "NONE");
            string costBlocker = FirstNonNone(executionTruth.CostBlockerComponent, "NONE");
            string blocker = !string.Equals(canonicalBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                ? canonicalBlocker
                : costBlocker;
            string mtc = FirstNonNone(executionTruth.MoveToCostRatio, executionTruth.CurrentMtc, "NONE");
            string need = FirstNonNone(executionTruth.MoveToCostRequired, "NONE");
            string net = FirstNonNone(executionTruth.FullyLoadedNet, executionTruth.MakerExpectedNet, "NONE");
            string cost = FirstNonNone(executionTruth.CostStackBps, executionTruth.TotalCostBps, "NONE");
            return "mtc=" + CompactTruthToken(mtc) + "/" + CompactTruthToken(need)
                + "|net=" + CompactTruthToken(net)
                + "|cost=" + CompactTruthToken(cost)
                + "|block=" + CompactTruthToken(blocker);
        }

        private static string BuildProofLearningNoLegalCurrent(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "NONE";
            if (!string.Equals(FirstNonNone(executionTruth.ProofLearningRotationResult, "NONE"), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(FirstNonNone(executionTruth.PublicBlocker, "NONE"), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(FirstNonNone(executionTruth.PermanentAutonomyBlocker, "NONE"), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return "symbol:" + CompactTruthToken(FirstNonNone(executionTruth.BestExecutionSymbol, executionTruth.LiveSymbolAdmissionSymbol, executionTruth.ProofOwnerSymbol, "NONE"))
                + ",side:" + CompactTruthToken(FirstNonNone(executionTruth.BestStableSide, executionTruth.ProofOwnerSide, "NONE"))
                + ",blocker:" + CompactTruthToken(FirstNonNone(executionTruth.PublicBlocker, executionTruth.ExecutionTriggerBlocker, "NONE"))
                + ",net:" + CompactTruthToken(FirstNonNone(executionTruth.FullyLoadedNet, executionTruth.MakerExpectedNet, "NONE"))
                + ",mtc:" + CompactTruthToken(FirstNonNone(executionTruth.MoveToCostRatio, "NONE")) + "/" + CompactTruthToken(FirstNonNone(executionTruth.MoveToCostRequired, "3.0000"))
                + ",live:" + CompactTruthToken(FirstNonNone(executionTruth.LiveSymbolAdmissionVerdict, "UNKNOWN")) + "/" + CompactTruthToken(FirstNonNone(executionTruth.LiveSymbolAdmissionBlocker, "NONE"));
        }

        private static string BuildSlotTruth(CanonicalExecutionTruthView executionTruth, string exactBlocker)
        {
            if (executionTruth == null)
                return "cfg=3|active=0|latent=0|exec=0|block=NO_EXECUTION_TRUTH";
            return "cfg=" + CompactTruthToken(FirstNonNone(executionTruth.ConfiguredParallelSlots, "3"))
                + "|active=" + CompactTruthToken(FirstNonNone(executionTruth.ActiveParallelSlots, executionTruth.ActiveProofCount, "0"))
                + "|latent=" + CompactTruthToken(FirstNonNone(executionTruth.LatentParallelCapacity, "0"))
                + "|exec=" + CompactTruthToken(FirstNonNone(executionTruth.ExecutableParallelRemaining, "0"))
                + "|block=" + CompactTruthToken(FirstNonNone(exactBlocker, executionTruth.ParallelProofBlocker, executionTruth.PublicBlocker, "NONE"));
        }

        private static string BuildSlotTruthLine(CanonicalExecutionTruthView executionTruth, string exactBlocker, int slot)
        {
            if (executionTruth == null)
                return "S" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture) + "=NO_TRUTH";
            int configured = Math.Max(1, ParseExecutionTruthInt(executionTruth.ConfiguredParallelSlots, 3));
            int active = Math.Max(0, ParseExecutionTruthInt(FirstNonNone(executionTruth.ActiveParallelSlots, executionTruth.ActiveProofCount, "0"), 0));
            int executable = Math.Max(0, ParseExecutionTruthInt(executionTruth.ExecutableParallelRemaining, 0));
            string label = "S" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (slot > configured)
                return label + "=DISABLED";
            if (slot <= active)
                return label + "=ACTIVE|" + CompactTruthToken(FirstNonNone(executionTruth.ProofOwnerEdgeId, executionTruth.ActiveProofEdges, "PROOF"));
            if (slot <= active + executable)
            {
                string candidate = BuildUniqueSlotCandidate(executionTruth, slot - active);
                if (string.Equals(candidate, "NONE", StringComparison.OrdinalIgnoreCase))
                    return label + "=BLOCKED|" + CompactTruthToken(FirstNonNone(exactBlocker, executionTruth.ParallelProofBlocker, executionTruth.PublicBlocker, "NO_UNIQUE_SLOT"));
                return label + "=READY|" + CompactTruthToken(candidate);
            }
            return label + "=BLOCKED|" + CompactTruthToken(FirstNonNone(exactBlocker, executionTruth.ParallelProofBlocker, executionTruth.PublicBlocker, "NONE"));
        }

        private static string BuildUniqueSlotCandidate(CanonicalExecutionTruthView executionTruth, int latentIndex)
        {
            if (executionTruth == null || latentIndex <= 0)
                return "NONE";
            var candidates = BuildUniqueSlotCandidates(executionTruth);
            if (latentIndex > candidates.Count)
                return "NONE";
            return candidates[latentIndex - 1];
        }

        private static string BuildUniqueReadyEdgeCount(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "0";
            if (IsNoLegalTestnetProofSlotBlocker(executionTruth.PublicBlocker)
                || IsNoLegalTestnetProofSlotBlocker(executionTruth.ParallelProofBlocker)
                || IsNoLegalTestnetProofSlotBlocker(executionTruth.ExecutionTriggerBlocker))
                return "0";
            var candidates = BuildUniqueSlotCandidates(executionTruth);
            int rawReady = Math.Max(0, ParseExecutionTruthInt(executionTruth.ReadyEdgeCount, 0));
            int executable = Math.Max(0, ParseExecutionTruthInt(executionTruth.ExecutableParallelRemaining, rawReady));
            int cap = executable > 0 ? executable : rawReady;
            int uniqueReady = cap > 0 ? Math.Min(candidates.Count, cap) : candidates.Count;
            return uniqueReady.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool IsNoLegalTestnetProofSlotBlocker(string blocker)
        {
            return string.Equals(FirstNonNone(blocker, "NONE"), "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase);
        }

        private static List<string> BuildUniqueSlotCandidates(CanonicalExecutionTruthView executionTruth)
        {
            var candidates = new List<string>();
            if (executionTruth == null)
                return candidates;
            AddUniqueSlotCandidates(candidates, executionTruth.NextParallelEdge);
            AddUniqueSlotCandidates(candidates, executionTruth.ParallelPilotTargets);
            AddUniqueSlotCandidates(candidates, executionTruth.MultiEdgePoolTopEdge);
            return candidates;
        }

        private static void AddUniqueSlotCandidates(List<string> candidates, string value)
        {
            if (candidates == null)
                return;
            string safe = FirstNonNone(value, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return;
            string[] rows = safe.Split(new[] { '|', '/', ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rows.Length; i++)
            {
                string candidate = ExtractSlotCandidateToken(rows[i]);
                if (string.Equals(candidate, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                string symbol = ExtractSlotCandidateSymbol(candidate);
                bool duplicate = false;
                for (int j = 0; j < candidates.Count; j++)
                {
                    if (string.Equals(candidates[j], candidate, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(ExtractSlotCandidateSymbol(candidates[j]), symbol, StringComparison.OrdinalIgnoreCase))
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (!duplicate)
                    candidates.Add(candidate);
            }
        }

        private static string ExtractSlotCandidateToken(string row)
        {
            string safe = FirstNonNone(row, "NONE").Trim();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int equalsIdx = safe.IndexOf('=');
            int colonIdx = safe.IndexOf(':');
            if (equalsIdx >= 0 && equalsIdx + 1 < safe.Length && (colonIdx < 0 || equalsIdx < colonIdx))
                safe = safe.Substring(equalsIdx + 1);
            colonIdx = safe.IndexOf(':');
            if (colonIdx > 0)
                safe = safe.Substring(0, colonIdx);
            safe = safe.Replace(' ', '_').Trim();
            int usdtIdx = safe.IndexOf("USDT_", StringComparison.OrdinalIgnoreCase);
            if (usdtIdx < 0)
                return "NONE";
            int sideIdx = safe.IndexOf("_LONG_", StringComparison.OrdinalIgnoreCase);
            bool shortSide = false;
            if (sideIdx < 0)
            {
                sideIdx = safe.IndexOf("_SHORT_", StringComparison.OrdinalIgnoreCase);
                shortSide = sideIdx >= 0;
            }
            if (sideIdx < 0)
                return "NONE";
            int end = sideIdx + (shortSide ? 7 : 6);
            while (end < safe.Length)
            {
                char ch = safe[end];
                bool digit = ch >= '0' && ch <= '9';
                bool horizon = ch == 'm' || ch == 'M' || ch == 'h' || ch == 'H';
                if (!digit && !horizon)
                    break;
                end++;
            }
            return safe.Substring(0, end).ToUpperInvariant();
        }

        private static string ExtractSlotCandidateSymbol(string candidate)
        {
            string safe = FirstNonNone(candidate, "NONE").Trim().ToUpperInvariant();
            int idx = safe.IndexOf("_");
            if (idx <= 0)
                return safe;
            return safe.Substring(0, idx);
        }

        private static string BuildCompactTruthField(string source, string key, string label)
        {
            string value = FirstNonNone(ExtractDelimitedValue(source, key), "NONE");
            if (string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return label + "=" + value;
        }

        private static string JoinCompactTruthFields(params string[] parts)
        {
            var clean = new List<string>();
            if (parts != null)
            {
                for (int i = 0; i < parts.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(parts[i]))
                        clean.Add(parts[i]);
                }
            }
            return clean.Count == 0 ? "NONE" : string.Join("|", clean.ToArray());
        }

        private static string CompactPriceSourceTruthToken(string safe)
        {
            return JoinCompactTruthFields(
                BuildCompactTruthField(safe, "state", "state"),
                BuildCompactTruthField(safe, "source", "src"),
                BuildCompactTruthField(safe, "price", "p"),
                BuildCompactTruthField(safe, "age_sec", "age"),
                BuildCompactTruthField(safe, "fallback", "fb"));
        }

        private static string CompactStaleOwnerTruthToken(string safe)
        {
            return JoinCompactTruthFields(
                BuildCompactTruthField(safe, "owner", "owner"),
                BuildCompactTruthField(safe, "writer_pid", "pid"),
                BuildCompactTruthField(safe, "cycle", "cycle"),
                BuildCompactTruthField(safe, "age_sec", "age"),
                BuildCompactTruthField(safe, "next_repair", "repair"));
        }

        private static string CompactNoLegalRejectTruthToken(string safe)
        {
            string rank = FirstNonNone(ExtractDelimitedValue(safe, "rank1"), ExtractDelimitedValue(safe, "r1"), "NONE");
            return JoinCompactTruthFields(
                "r1=" + rank,
                BuildCompactTruthField(safe, "oos", "oos"),
                BuildCompactTruthField(safe, "live", "live"),
                BuildCompactTruthField(safe, "health", "health"),
                BuildCompactTruthField(safe, "cost", "cost"),
                BuildCompactTruthField(safe, "maker", "maker"),
                BuildCompactTruthField(safe, "price", "price"),
                BuildCompactTruthField(safe, "final", "final"),
                BuildCompactTruthField(safe, "unlock", "unlock"));
        }

        private static string CompactTruthToken(string value)
        {
            string safe = FirstNonNone(value, "NONE").Replace(";", "|").Replace("\r", " ").Replace("\n", " ").Trim();
            if (safe.IndexOf("state=PRICE_REFERENCE_", StringComparison.OrdinalIgnoreCase) >= 0
                && safe.IndexOf("source=", StringComparison.OrdinalIgnoreCase) >= 0)
                safe = CompactPriceSourceTruthToken(safe);
            else if (safe.IndexOf("owner=LIVE_EXECUTION_", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("owner=HEAVY_LOOP_", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("owner=TELEMETRY_", StringComparison.OrdinalIgnoreCase) >= 0)
                safe = CompactStaleOwnerTruthToken(safe);
            else if (safe.StartsWith("rank1=", StringComparison.OrdinalIgnoreCase)
                || safe.StartsWith("r1=", StringComparison.OrdinalIgnoreCase))
                safe = CompactNoLegalRejectTruthToken(safe);
            int max = BuildCompactTruthTokenLimit(safe);
            if (safe.Length > max)
                return safe.Substring(0, max);
            return safe;
        }

        private static int BuildCompatibilitySurfaceCount(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return 0;
            int count = 0;
            if (HasCompatibilitySurface(executionTruth.DecisionCardTruth)) count++;
            if (HasCompatibilitySurface(executionTruth.NoLegalSlotRankedRejects)) count++;
            if (HasCompatibilitySurface(executionTruth.NearLegalEdgeTruth)) count++;
            if (HasCompatibilitySurface(executionTruth.OosPassLowCostBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.OosPassMtcProximityBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.NearLegalCostUnlockBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.LiquidityFirstOosMinerBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.FalseNegativeProbationQueue)) count++;
            if (HasCompatibilitySurface(executionTruth.ExpectedMoveRealityBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.EventStrengthQueueBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.OosNearPassQueue)) count++;
            if (HasCompatibilitySurface(executionTruth.OosNearPassRepairBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.SideCourtExecutionQueue)) count++;
            if (HasCompatibilitySurface(executionTruth.CostCompressionWatchlist)) count++;
            if (HasCompatibilitySurface(executionTruth.OosPassGapBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.OosFailDistributionBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.OosFailOutcomeAuditBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.OosPassDryGateBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.OosPassCardHydrationBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.MarketRadarBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.EventTriggerBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.BlockerBackoffBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.AdaptiveHorizonBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.EvRankingBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.OutcomeLearningBoard)) count++;
            if (HasCompatibilitySurface(executionTruth.PriceSourceTruth)) count++;
            if (HasCompatibilitySurface(executionTruth.StaleOwnerTruth)) count++;
            if (HasCompatibilitySurface(executionTruth.LegalSlotDryProofTruth)) count++;
            if (HasCompatibilitySurface(executionTruth.HealthStateTruth)) count++;
            if (HasCompatibilitySurface(executionTruth.MicrostructureFillTruth)) count++;
            if (HasCompatibilitySurface(executionTruth.RiskSizingTruth)) count++;
            if (HasCompatibilitySurface(executionTruth.LedgerIntegrityTruth)) count++;
            if (HasCompatibilitySurface(executionTruth.MoneyPrinterReadinessTruth)) count++;
            return count;
        }

        private static bool HasCompatibilitySurface(string value)
        {
            string safe = FirstNonNone(value, "NONE");
            return !string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase);
        }

        private static int BuildCompactTruthTokenLimit(string value)
        {
            string safe = FirstNonNone(value, "NONE");
            if (safe.StartsWith("id:", StringComparison.OrdinalIgnoreCase)
                || safe.StartsWith("id=", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("idea_side:", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("executable_side:", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("card_completeness:", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("kernel=", StringComparison.OrdinalIgnoreCase) >= 0)
                return 4096;
            if (safe.StartsWith("r1=", StringComparison.OrdinalIgnoreCase))
                return 160;
            if (safe.IndexOf("final_blocker=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("final_blocker:", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("final_next_action=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("final_next_action:", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("canonical_execution_blocker=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("canonical_execution_blocker:", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("canonical_execution_next_action=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("canonical_execution_next_action:", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("current_target=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("current_target:", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("surface_relation=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("state=PROBATION", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("state=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("health_state", StringComparison.OrdinalIgnoreCase) >= 0)
                return 240;
            return 56;
        }

        private static string BuildDecisionCardFallbackAlphaVerdict(ExecutionSessionState session)
        {
            string card = FirstNonNone(session == null ? null : session.DecisionCardTruth, "NONE");
            if (string.Equals(card, "NONE", StringComparison.OrdinalIgnoreCase))
                return "ALPHA_WAIT_SHADOW";
            if (card.IndexOf("final_decision=NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ALPHA_BLOCKED_NO_TRADE";
            return "ALPHA_DECISION_CARD_PRESENT";
        }

        private static string BuildDecisionCardFallbackExecutionVerdict(ExecutionSessionState session)
        {
            string card = FirstNonNone(session == null ? null : session.DecisionCardTruth, "NONE");
            if (string.Equals(card, "NONE", StringComparison.OrdinalIgnoreCase))
                return "EXECUTION_WAIT_MAKER_EVIDENCE";
            if (card.IndexOf("NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXECUTION_BLOCKED_NO_LEGAL_SLOT";
            if (card.IndexOf("final_decision=NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXECUTION_BLOCKED_NO_TRADE";
            return "EXECUTION_DECISION_CARD_PRESENT";
        }

        private static string BuildDecisionCardFallbackTradeVerdict(ExecutionSessionState session)
        {
            string card = FirstNonNone(session == null ? null : session.DecisionCardTruth, "NONE");
            if (string.Equals(card, "NONE", StringComparison.OrdinalIgnoreCase))
                return "TRADE_BLOCKED_WAIT_DECISION_CARD";
            if (card.IndexOf("final_decision=NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TRADE_BLOCKED_NO_TRADE_CAPITAL_PROTECTION";
            if (card.IndexOf("NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TRADE_BLOCKED_NO_LEGAL_SLOT";
            return "TRADE_WAIT_STRICT_SUBMIT_GATE";
        }

        private static object BuildCompactAnalyticsCockpit(AnalyticsBundle bundle)
        {
            if (bundle == null)
                return new { compacted = true, available = false };
            return new
            {
                compacted = true,
                available = true,
                overview = bundle.Overview == null ? null : new
                {
                    machine_verdict = bundle.Overview.MachineVerdict,
                    owner_symbol = bundle.Overview.OwnerSymbol,
                    live_expectancy = bundle.Overview.LiveExpectancy,
                    live_win_rate = bundle.Overview.LiveWinRate,
                    live_trade_count = bundle.Overview.LiveTradeCount,
                    live_total_pnl_usdt = bundle.Overview.LiveTotalPnlUsdt,
                    top_blocker = CompactTruthToken(bundle.Overview.TopBlocker),
                    top_opportunity = CompactTruthToken(bundle.Overview.TopOpportunity),
                    verdict = bundle.Overview.OverviewVerdict
                },
                economics = bundle.Economics == null ? null : new
                {
                    gross_expectancy = bundle.Economics.GrossExpectancy,
                    net_expectancy = bundle.Economics.NetExpectancy,
                    fully_loaded_expectancy = bundle.Economics.FullyLoadedExpectancy,
                    fully_loaded_total_pnl = bundle.Economics.FullyLoadedTotalPnl,
                    cost_stack_per_trade = bundle.Economics.CostStackPerTrade,
                    trade_count = bundle.Economics.TradeCount,
                    top_blockers = bundle.Economics.TopBlockers == null ? new string[0] : bundle.Economics.TopBlockers.Take(2).Select(CompactTruthToken).ToArray(),
                    top_opportunities = bundle.Economics.TopOpportunities == null ? new string[0] : bundle.Economics.TopOpportunities.Take(2).Select(CompactTruthToken).ToArray(),
                    verdict = bundle.Economics.EconomicsVerdict
                },
                evr = bundle.EVR == null ? null : new
                {
                    total_records = bundle.EVR.TotalEVRRecords,
                    accurate_count = bundle.EVR.AccurateCount,
                    hold_blind_count = bundle.EVR.HoldBlindCount,
                    exit_blind_count = bundle.EVR.ExitBlindCount,
                    cost_blind_count = bundle.EVR.CostBlindCount,
                    dominant_gap_class = bundle.EVR.DominantGapClass,
                    verdict = bundle.EVR.EVRVerdict
                },
                threshold = bundle.ThresholdTransparency == null ? null : new
                {
                    floor = bundle.ThresholdTransparency.ExpectancyPolicyFloor,
                    blended_expectancy = bundle.ThresholdTransparency.CurrentBlendedExpectancy,
                    effective_floor_expectancy = bundle.ThresholdTransparency.EffectiveFloorExpectancy,
                    effective_floor_source = bundle.ThresholdTransparency.EffectiveFloorSource,
                    effective_floor_gap = bundle.ThresholdTransparency.EffectiveFloorGap,
                    gap = bundle.ThresholdTransparency.MonetizationGap,
                    above_floor = bundle.ThresholdTransparency.AbovePolicyFloor,
                    live_gross_expectancy = bundle.ThresholdTransparency.LiveGrossExpectancy,
                    live_gross_count = bundle.ThresholdTransparency.LiveGrossExpectancyCount,
                    verdict = bundle.ThresholdTransparency.ThresholdVerdict,
                    next_gate_action = bundle.ThresholdTransparency.NextGateAction
                },
                what_matters_now = bundle.WhatMattersNow == null ? null : new
                {
                    phase = CompactTruthToken(bundle.WhatMattersNow.MachinePhase),
                    immediate_action = CompactTruthToken(bundle.WhatMattersNow.ImmediateAction),
                    blocks_mainnet = CompactTruthToken(bundle.WhatMattersNow.WhatBlocksMainnet),
                    priorities = bundle.WhatMattersNow.Priorities == null ? new object[0] : bundle.WhatMattersNow.Priorities.Take(3).Select(p => new
                    {
                        rank = p.Rank,
                        issue = CompactTruthToken(p.Issue),
                        owner = CompactTruthToken(p.Owner),
                        action = CompactTruthToken(p.Action),
                        impact = CompactTruthToken(p.ImpactClass)
                    }).ToArray()
                }
            };
        }

        private string BuildCanonicalSystemEvents(CanonicalPaths paths, MachineSnapshot snapshot, RebuiltTrustStatus rebuiltTrustStatus, AutonomyStatus autonomyStatus, PublishResult publishResult)
        {
            var eventPath = Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_EVENTS.jsonl");
            var existing = this.store.ReadText(eventPath, string.Empty);
            var lines = string.IsNullOrWhiteSpace(existing)
                ? new List<string>()
                : existing.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var json = new SafeJson();
            var now = DateTime.UtcNow.ToString("O");
            var exactBlocker = DetermineExactBlocker(snapshot, rebuiltTrustStatus, autonomyStatus, publishResult);
            var executionTruth = BuildCanonicalExecutionTruth(paths, snapshot);
            exactBlocker = DetermineDtoPrimaryExactBlocker(exactBlocker, executionTruth);
            var lawfulState = DetermineAuthoritativeLawfulState(snapshot == null ? null : snapshot.LawfulState, exactBlocker, executionTruth);
            var nextAction = DetermineAuthoritativeNextAction(snapshot == null ? null : snapshot.NextAction, exactBlocker, executionTruth);

            if (!lines.Any(line =>
                    line.IndexOf("\"event_type\":\"OMEGA_ENDGAME_REALITY_FREEZE_STARTED\"", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("\"event_type\":\"OMEGA_ENDGAME_STARTED\"", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                lines.Add(json.Serialize(new
                {
                    event_id = "omega-endgame-reality-freeze-started",
                    occurred_at_utc = now,
                    event_type = "OMEGA_ENDGAME_REALITY_FREEZE_STARTED",
                    lawful_state = lawfulState,
                    next_action = nextAction,
                    exact_blocker = exactBlocker
                }));
            }

            // HIDDEN_DRIFT_LAW: Only append SYSTEM_TRUTH_REFRESHED when state
            // actually changes. Unconditional appends cause 10,000+ noise events
            // per session, making forensic audit impossible.
            var lastRefresh = lines.LastOrDefault(line =>
                line.IndexOf("\"event_type\":\"SYSTEM_TRUTH_REFRESHED\"", StringComparison.OrdinalIgnoreCase) >= 0);
            var currentVerdict = snapshot == null ? string.Empty : (snapshot.MachineVerdict ?? string.Empty);
            bool stateChanged = lastRefresh == null
                || lastRefresh.IndexOf("\"lawful_state\":\"" + lawfulState + "\"", StringComparison.OrdinalIgnoreCase) < 0
                || lastRefresh.IndexOf("\"next_action\":\"" + nextAction + "\"", StringComparison.OrdinalIgnoreCase) < 0
                || lastRefresh.IndexOf("\"machine_verdict\":\"" + currentVerdict + "\"", StringComparison.OrdinalIgnoreCase) < 0
                || lastRefresh.IndexOf("\"exact_blocker\":\"" + exactBlocker + "\"", StringComparison.OrdinalIgnoreCase) < 0;

            if (stateChanged)
            {
                lines.Add(json.Serialize(new
                {
                    event_id = "system-truth-refresh-" + DateTime.UtcNow.Ticks.ToString(),
                    occurred_at_utc = now,
                    event_type = "SYSTEM_TRUTH_REFRESHED",
                    lawful_state = lawfulState,
                    next_action = nextAction,
                    machine_verdict = snapshot == null ? null : snapshot.MachineVerdict,
                    exact_blocker = exactBlocker
                }));
            }

            return string.Join(Environment.NewLine, CapCanonicalSystemEventLines(lines));
        }

        private static IList<string> CapCanonicalSystemEventLines(IList<string> lines)
        {
            if (lines == null)
                return new List<string>();

            if (lines.Count <= 450 && Encoding.UTF8.GetByteCount(string.Join(Environment.NewLine, lines)) <= 190 * 1024)
                return lines ?? new List<string>();

            var capped = new List<string>();
            string omega = lines.FirstOrDefault(line =>
                line.IndexOf("\"event_type\":\"OMEGA_ENDGAME_REALITY_FREEZE_STARTED\"", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("\"event_type\":\"OMEGA_ENDGAME_STARTED\"", StringComparison.OrdinalIgnoreCase) >= 0);
            if (!string.IsNullOrWhiteSpace(omega))
                capped.Add(omega);
            int start = Math.Max(0, lines.Count - 449);
            for (int i = start; i < lines.Count; i++)
            {
                if (!string.Equals(lines[i], omega, StringComparison.Ordinal))
                    capped.Add(lines[i]);
            }
            while (capped.Count > 1 && Encoding.UTF8.GetByteCount(string.Join(Environment.NewLine, capped)) > 190 * 1024)
                capped.RemoveAt(1);
            return capped;
        }

        private static object BuildCanonicalSystemIncidents(CanonicalPaths paths, MachineSnapshot snapshot, RebuiltTrustStatus rebuiltTrustStatus, AutonomyStatus autonomyStatus, PublishResult publishResult)
        {
            var incidents = new List<object>();
            var exactBlocker = DetermineExactBlocker(snapshot, rebuiltTrustStatus, autonomyStatus, publishResult);
            var executionTruth = BuildCanonicalExecutionTruth(paths, snapshot);
            exactBlocker = DetermineDtoPrimaryExactBlocker(exactBlocker, executionTruth);

            if (!string.IsNullOrWhiteSpace(exactBlocker)
                && !string.Equals(exactBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !IsExpectedPermanentAutonomyExecutionBlocker(exactBlocker, executionTruth)
                && !IsLawfulFlatNoTradeExecutionBlocker(exactBlocker, executionTruth))
            {
                incidents.Add(new
                {
                    incident_id = "primary-blocker",
                    severity = "blocking",
                    classification = "EXACT_BLOCKER",
                    exact_blocker = exactBlocker,
                    source = "machine-truth"
                });
            }

            if (publishResult != null && !publishResult.Success)
            {
                incidents.Add(new
                {
                    incident_id = "publish-current-drift",
                    severity = "high",
                    classification = "DEPLOYMENT_DRIFT",
                    exact_blocker = publishResult.ExactBlocker ?? "publish/current constrained",
                    source = "publish-pipeline"
                });
            }

            if (snapshot != null && snapshot.ServiceState != null && !string.IsNullOrWhiteSpace(snapshot.ServiceState.CurrentBlocker))
            {
                incidents.Add(new
                {
                    incident_id = "service-runtime-constraint",
                    severity = "high",
                    classification = "SERVICE_CONSTRAINT",
                    exact_blocker = snapshot.ServiceState.CurrentBlocker,
                    source = "service-state"
                });
            }

            if (snapshot != null && snapshot.FirewallState != null && !snapshot.FirewallState.Pass)
            {
                incidents.Add(new
                {
                    incident_id = "firewall-truth-constraint",
                    severity = "high",
                    classification = "FORBIDDEN_ROOT_OR_FIREWALL",
                    exact_blocker = snapshot.FirewallState.Violations.FirstOrDefault() ?? "firewall constrained",
                    source = "firewall-state"
                });
            }

            return new
            {
                active_incidents = incidents,
                incident_count = incidents.Count,
                refreshed_at_utc = DateTime.UtcNow.ToString("O"),
                refreshed_at_israel = IsraelNowString(),
                local_time_zone = "Asia/Jerusalem"
            };
        }

        private static bool IsLawfulFlatNoTradeExecutionBlocker(string exactBlocker, CanonicalExecutionTruthView executionTruth)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(exactBlocker, "NONE"));
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase) || executionTruth == null)
                return false;
            string mainnet = FirstNonNone(executionTruth.MainnetState, "LOCKED_NO_PROOF");
            if (!string.Equals(mainnet, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mainnet, "LOCKED", StringComparison.OrdinalIgnoreCase))
                return false;
            if (HasPositiveCount(executionTruth.ActiveProofCount)
                || HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                || HasPositiveCount(executionTruth.ExchangeOpenOrderCount))
                return false;
            if (IsOperationalExecutionIncidentBlocker(safe))
                return false;
            return IsTerminalNoTargetBlocker(safe)
                || IsNoExecutableEconomicBlocker(safe)
                || IsExactMakerPrecheckProjectionBlocker(safe)
                || string.Equals(safe, "MAKER_FILL_ADMISSION_TOO_LOW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "CARD_INCOMPLETE_NON_EXECUTABLE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "BOOK_SNAPSHOT_MISSING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "PRICE_REFERENCE_MISSING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_FILTERS_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "RISK_SIZE_NOT_DERIVABLE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "POST_ONLY_PRICE_WOULD_CROSS_SPREAD", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "HORIZON_TYPED_ECONOMICS_MISSING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_PRECHECK_NOT_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_KILLED_ATR_TOO_LOW_FOR_SPREAD", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsOperationalExecutionIncidentBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            return safe.IndexOf("UNKNOWN", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("UNMANAGED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ORPHAN", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("RECONCILIATION", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("STALE_EXIT", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("API_REJECT", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ORDER_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ORDER_PLACEMENT_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ORDER_ATTEMPT_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("LEVERAGE_CONFIG_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MARGIN_CONFIG_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(safe, "TESTNET_CLIENT_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_ORDERS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildCanonicalSystemReport(CanonicalPaths paths, MachineSnapshot snapshot, RebuiltTrustStatus rebuiltTrustStatus, AutonomyStatus autonomyStatus, PublishResult publishResult, ValidationSummary validationSummary, AnalyticsBundle analyticsBundle)
        {
            var lawfulState = snapshot == null ? new SurfaceState() : (snapshot.LawfulState ?? new SurfaceState());
            var nextAction = snapshot == null ? new SurfaceState() : (snapshot.NextAction ?? new SurfaceState());
            var exactBlocker = DetermineExactBlocker(snapshot, rebuiltTrustStatus, autonomyStatus, publishResult);
            var executionTruth = BuildCanonicalExecutionTruth(paths, snapshot);
            exactBlocker = DetermineDtoPrimaryExactBlocker(exactBlocker, executionTruth);
            var authoritativeLawfulState = DetermineAuthoritativeLawfulState(lawfulState, exactBlocker, executionTruth);
            var authoritativeNextAction = DetermineAuthoritativeNextAction(nextAction, exactBlocker, executionTruth);
            var routePath = ResolveRoutingMaterialPath(paths) ?? "UNRESOLVED";
            var sessionCourt = rebuiltTrustStatus == null || rebuiltTrustStatus.FirstRealMarketSessionCourt == null
                ? "UNKNOWN"
                : (rebuiltTrustStatus.FirstRealMarketSessionCourt.CourtOutcome ?? "UNKNOWN");

            double missedAlpha = 0.0;
            double avoidedLoss = 0.0;
            int missedTradeCount = 0;
            double totalDrag = 0.0;
            int shadowActiveCount = 0;

            if (paths != null && !string.IsNullOrEmpty(paths.RuntimeProofsRoot))
            {
                string aesaPath = Path.Combine(paths.RuntimeProofsRoot, "total_strengthening_analytics.json");
                if (File.Exists(aesaPath))
                {
                    try
                    {
                        string content = File.ReadAllText(aesaPath);
                        if (!string.IsNullOrEmpty(content))
                        {
                            var dict = new SafeJson().Deserialize<Dictionary<string, object>>(content);
                            if (dict != null)
                            {
                                object val;
                                if (dict.TryGetValue("EstimatedMissedAlphaUsdt", out val) && val != null)
                                {
                                    double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out missedAlpha);
                                }
                                if (dict.TryGetValue("EstimatedAvoidedLossUsdt", out val) && val != null)
                                {
                                    double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out avoidedLoss);
                                }
                                if (dict.TryGetValue("MissedTradeCount", out val) && val != null)
                                {
                                    int.TryParse(val.ToString(), out missedTradeCount);
                                }
                                if (dict.TryGetValue("TotalExecutionDragUsdt", out val) && val != null)
                                {
                                    double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out totalDrag);
                                }
                                if (dict.TryGetValue("ShadowActiveCount", out val) && val != null)
                                {
                                    int.TryParse(val.ToString(), out shadowActiveCount);
                                }
                            }
                        }
                    }
                    catch
                    {
                        // ignored
                    }
                }
            }

            return string.Join(Environment.NewLine, new[]
            {
                "# SYSTEM REPORT",
                string.Empty,
                "## Status",
                "- Mode: " + executionTruth.Mode,
                "- Services: " + (snapshot == null || snapshot.ServiceState == null ? "0" : snapshot.ServiceState.RunningServices.ToString()),
                "- Speed ms: " + executionTruth.SpeedMs,
                string.Empty,
                "## Target",
                "- Active target: " + executionTruth.ActiveTarget,
                "- Target class: " + executionTruth.TargetClass,
                string.Empty,
                "## Edges",
                "- Candidate count: " + executionTruth.CandidateCount,
                "- Blocked candidate count: " + executionTruth.BlockedCandidateCount,
                "- Testnet Edge: " + executionTruth.EdgeCount + " | " + executionTruth.TestnetState,
                "- Mainnet Edge: " + executionTruth.MainnetEdgeCount + " | " + executionTruth.MainnetState,
                string.Empty,
                "## Execution",
                "- Truth state: " + executionTruth.ExecutionTruthState,
                "- Permanent autonomy: " + executionTruth.PermanentAutonomyState + " | blocker " + executionTruth.PermanentAutonomyBlocker + " | next " + executionTruth.PermanentAutonomyNextAction,
                "- Public blocker: " + executionTruth.PublicBlocker,
                "- Raw blocker: " + executionTruth.RawBlocker,
                "- Public next action: " + executionTruth.PublicNextAction,
                "- Runtime readback convergence: " + BuildRuntimeReadbackConvergenceState(executionTruth) + " | action " + BuildRuntimeReadbackConvergenceAction(executionTruth) + " | age_sec " + executionTruth.ExecutionSessionAgeSec.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "- Execution trigger: " + executionTruth.ExecutionTriggerState + " | blocker " + executionTruth.ExecutionTriggerBlocker,
                "- Order submit result: " + executionTruth.OrderSubmitResult + " | order_id " + executionTruth.OrderId,
                "- Execution session age sec: " + executionTruth.ExecutionSessionAgeSec.ToString() + " | writer " + executionTruth.ExecutionSessionWriterOwner + " | refresh " + executionTruth.ExecutionSessionRefreshVerdict + " | blocker " + executionTruth.ExecutionSessionRefreshBlocker,
                string.Empty,
                "## Budget",
                "- Testnet budget state: " + executionTruth.TestnetBudgetState,
                "- Testnet budget blocker: " + executionTruth.TestnetBudgetBlocker,
                "- Testnet budget amount: " + executionTruthFromBundle(paths, snapshot, "testnet_budget_amount"),
                "- Testnet order notional: " + executionTruthFromBundle(paths, snapshot, "testnet_order_notional") + " | min_notional " + executionTruthFromBundle(paths, snapshot, "testnet_min_notional"),
                "- Testnet qty: " + executionTruthFromBundle(paths, snapshot, "testnet_qty") + " | precision " + executionTruthFromBundle(paths, snapshot, "testnet_qty_precision"),
                string.Empty,
                "## Proof",
                "- Proof state: " + executionTruth.ProofState,
                "- Proof verdict: " + executionTruthFromBundle(paths, snapshot, "proof_verdict"),
                "- Proof owner: " + executionTruth.ProofOwnerEdgeId + " | " + executionTruth.ProofOwnerSymbol + " " + executionTruth.ProofOwnerSide + " " + executionTruth.ProofOwnerHorizon,
                "- Exit lifecycle: " + executionTruth.ExitLifecycleState + " | monitor " + executionTruth.ProofMonitorState + " owner " + executionTruth.ProofMonitorOwner,
                "- Proof health: query " + executionTruth.ProofMonitorQueryHealth + " | lifecycle " + executionTruth.ProofLifecycleHealth + " | repair blocker " + executionTruth.ExitRepairBlocker,
                string.Empty,
                "## Mainnet",
                "- Mainnet state: " + executionTruth.MainnetState,
                "- Mainnet locked: " + executionTruth.MainnetLocked,
                string.Empty,
                "## Next",
                "- Exact next action: " + (authoritativeNextAction ?? "none"),
                string.Empty,
                "## Current Truth",
                "- Lawful state: " + (authoritativeLawfulState ?? "none"),
                "- Next action: " + (authoritativeNextAction ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(exactBlocker) ? "none" : exactBlocker),
                "- Machine verdict: " + (snapshot == null ? "none" : snapshot.MachineVerdict),
                string.Empty,
                "## External Slice",
                "- Secrets root: " + (paths == null ? "none" : paths.SecretsRoot),
                "- Binance testnet present: " + (HasBinanceTestnetSecrets(paths) ? "true" : "false"),
                "- Telegram present: " + (HasTelegramSecrets(paths) ? "true" : "false"),
                "- Routing present: " + (!string.IsNullOrWhiteSpace(routePath) && !string.Equals(routePath, "UNRESOLVED", StringComparison.OrdinalIgnoreCase) ? "true" : "false"),
                "- Routing path: " + routePath,
                string.Empty,
                "## Session Slice",
                "- Session verdict: " + sessionCourt,
                "- Session go/no-go: " + (string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase) ? executionTruth.PermanentAutonomyState : (rebuiltTrustStatus == null || rebuiltTrustStatus.PostFirstSessionGoNoGoGovernor == null ? "UNKNOWN" : (rebuiltTrustStatus.PostFirstSessionGoNoGoGovernor.GoNoGoVerdict ?? "UNKNOWN"))),
                string.Empty,
                "## Runtime Slice",
                "- Service summary: " + (snapshot == null || snapshot.ServiceState == null ? "none" : snapshot.ServiceState.Summary),
                "- Service blocker: " + (snapshot == null || snapshot.ServiceState == null || string.IsNullOrWhiteSpace(snapshot.ServiceState.CurrentBlocker) ? "none" : snapshot.ServiceState.CurrentBlocker),
                "- Publish blocker: " + (publishResult == null || string.IsNullOrWhiteSpace(publishResult.ExactBlocker) ? "none" : publishResult.ExactBlocker),
                "- Firewall pass: " + (snapshot != null && snapshot.FirewallState != null && snapshot.FirewallState.Pass ? "true" : "false"),
                string.Empty,
                "## Validation Slice",
                "- Validation summary: passed=" + (validationSummary == null ? 0 : validationSummary.PassedCount) + ", failed=" + (validationSummary == null ? 0 : validationSummary.FailedCount) + ", total=" + (validationSummary == null ? 0 : validationSummary.Cases.Count),
                "- Refreshed at UTC: " + DateTime.UtcNow.ToString("O"),
                "- Refreshed at Israel: " + IsraelNowString(),
                string.Empty,
                "## Autonomous Edge Strengthening Analytics (AESA)",
                "- Missed Alpha: $" + missedAlpha.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
                "- Avoided Loss: $" + avoidedLoss.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
                "- Missed Trades: " + missedTradeCount.ToString(),
                "- Active Shadow Positions: " + shadowActiveCount.ToString(),
                "- Total Execution Drag: $" + totalDrag.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
                string.Empty,
                BuildAnalyticsCockpitReport(analyticsBundle)
            });
        }


        private static bool IsExpectedPermanentAutonomyExecutionBlocker(string exactBlocker, CanonicalExecutionTruthView executionTruth)
        {
            if (string.IsNullOrWhiteSpace(exactBlocker) || executionTruth == null)
                return false;
            if (string.IsNullOrWhiteSpace(executionTruth.PermanentAutonomyState)
                || executionTruth.PermanentAutonomyState.IndexOf("PERMANENT_AUTONOMY_", StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            if (HasMonitorOnlyManagedExposure(executionTruth)
                && (string.Equals(exactBlocker, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(exactBlocker, "ACTIVE_PROOF_ORDER_OPEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(exactBlocker, "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase)))
                return true;
            if (IsFlatNoExposureSoftEconomicBlocker(exactBlocker, executionTruth))
                return true;
            return string.Equals(exactBlocker, executionTruth.PermanentAutonomyBlocker, StringComparison.OrdinalIgnoreCase)
                || string.Equals(exactBlocker, executionTruth.PublicBlocker, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFlatNoExposureSoftEconomicBlocker(string exactBlocker, CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null || !IsSlotScopedPolicyFloorSoftBlocker(exactBlocker))
                return false;
            string mainnet = FirstNonNone(executionTruth.MainnetState, "LOCKED_NO_PROOF");
            if (!string.Equals(mainnet, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mainnet, "LOCKED", StringComparison.OrdinalIgnoreCase))
                return false;
            if (HasPositiveCount(executionTruth.ActiveProofCount)
                || HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                || HasPositiveCount(executionTruth.ExchangeOpenOrderCount))
                return false;
            return true;
        }

        private static string DetermineExactBlocker(MachineSnapshot snapshot, RebuiltTrustStatus rebuiltTrustStatus, AutonomyStatus autonomyStatus, PublishResult publishResult)
        {
            var deploymentBlocker = DetermineDeploymentCutoverBlocker(snapshot, autonomyStatus, publishResult);
            if (!string.IsNullOrWhiteSpace(deploymentBlocker))
            {
                return deploymentBlocker;
            }

            var frmsBlocker = rebuiltTrustStatus == null || rebuiltTrustStatus.FinalFirstRealSessionFreeze == null
                ? null
                : rebuiltTrustStatus.FinalFirstRealSessionFreeze.ExactBlocker;
            if (!string.IsNullOrWhiteSpace(frmsBlocker) && !IsPlaceholderRuntimeBlocker(frmsBlocker))
            {
                return frmsBlocker;
            }

            var freBlocker = rebuiltTrustStatus == null || rebuiltTrustStatus.FinalFirstLiveDayFreeze == null
                ? null
                : rebuiltTrustStatus.FinalFirstLiveDayFreeze.ExactBlocker;
            if (!string.IsNullOrWhiteSpace(freBlocker) && !IsPlaceholderRuntimeBlocker(freBlocker))
            {
                return freBlocker;
            }

            if (autonomyStatus != null && !string.IsNullOrWhiteSpace(autonomyStatus.CurrentBlocker))
            {
                return autonomyStatus.CurrentBlocker;
            }

            if (snapshot != null && snapshot.ServiceState != null && !string.IsNullOrWhiteSpace(snapshot.ServiceState.CurrentBlocker))
            {
                return snapshot.ServiceState.CurrentBlocker;
            }

            if (publishResult != null && !string.IsNullOrWhiteSpace(publishResult.ExactBlocker))
            {
                return publishResult.ExactBlocker;
            }

            if (snapshot != null && snapshot.FirewallState != null && snapshot.FirewallState.Violations.Count > 0)
            {
                return snapshot.FirewallState.Violations[0];
            }

            if (snapshot != null && snapshot.AuditSummary != null && snapshot.AuditSummary.ForbiddenRoots.Count > 0)
            {
                return snapshot.AuditSummary.ForbiddenRoots[0];
            }

            return string.Empty;
        }

        private static string DetermineDtoPrimaryExactBlocker(string existingBlocker, CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return existingBlocker;
            if (!string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase))
            {
                string flatEconomicBlocker = BuildFlatNoExposureEconomicBlocker(executionTruth);
                if (!string.Equals(flatEconomicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return flatEconomicBlocker;
                string staleBlocker = FirstNonNone(executionTruth.PublicBlocker, executionTruth.RawBlocker, executionTruth.ExecutionTruthState, "STALE_FILE_NOT_UPDATED");
                if (!string.Equals(staleBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return NormalizeExecutionBlocker(staleBlocker);
                return NormalizeCanonicalExecutionRefreshBlocker(executionTruth.ExecutionSessionRefreshVerdict, executionTruth.ExecutionSessionRefreshBlocker, executionTruth.ExecutionTruthState);
            }
            string oneKernelBlocker = BuildOneKernelPrimaryBlocker(executionTruth);
            if ((string.Equals(NormalizeExecutionBlocker(FirstNonNone(existingBlocker, "NONE")), "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(NormalizeExecutionBlocker(FirstNonNone(executionTruth.PublicBlocker, "NONE")), "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(NormalizeExecutionBlocker(FirstNonNone(executionTruth.PermanentAutonomyBlocker, "NONE")), "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase))
                && !string.Equals(oneKernelBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return oneKernelBlocker;
            string normalizedExistingBlocker = NormalizeExecutionBlocker(FirstNonNone(existingBlocker, executionTruth.PublicBlocker, executionTruth.PermanentAutonomyBlocker, "NONE"));
            if (!string.Equals(oneKernelBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && IsOneKernelPrimaryBlockerSafe(executionTruth)
                && IsGenericPrecheckOrCardBlocker(normalizedExistingBlocker))
                return oneKernelBlocker;
            if (!string.Equals(oneKernelBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && IsOneKernelPrimaryBlockerSafe(executionTruth)
                && IsLegacyCostRaceBlocker(normalizedExistingBlocker))
                return oneKernelBlocker;
            if (!string.Equals(oneKernelBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && IsOneKernelPrimaryBlockerSafe(executionTruth)
                && IsOneKernelGatePastOos(executionTruth)
                && IsLateOneKernelGateBlocker(oneKernelBlocker)
                && IsLegacyCostProjectionBlocker(normalizedExistingBlocker))
                return oneKernelBlocker;
            if (!string.Equals(oneKernelBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(oneKernelBlocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                && IsOneKernelPrimaryBlockerSafe(executionTruth)
                && (string.Equals(normalizedExistingBlocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalizedExistingBlocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                && IsOneKernelGatePastOos(executionTruth))
                return oneKernelBlocker;
            bool managedActiveProofSlot = IsManagedActiveProofSlot(executionTruth);
            bool managedActiveEntryOrderSlot = IsCurrentActiveMakerEntryInProgress(executionTruth);
            bool managedParallelCanContinue = (managedActiveProofSlot || managedActiveEntryOrderSlot)
                && HasPositiveCount(executionTruth.ParallelProofCapacityRemaining)
                && string.Equals(FirstNonNone(executionTruth.ParallelProofBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
            if (managedParallelCanContinue)
                return "NONE";
            if (HasMonitorOnlyManagedExposure(executionTruth))
            {
                string monitorAction = BuildManagedExposureMonitorAction(executionTruth);
                if (string.Equals(monitorAction, "MONITOR_EXIT_ORDER", StringComparison.OrdinalIgnoreCase))
                    return "ACTIVE_PROOF_EXIT_ORDER_PENDING";
                if (string.Equals(monitorAction, "MONITOR_ENTRY_ORDER", StringComparison.OrdinalIgnoreCase))
                    return "ACTIVE_PROOF_ORDER_OPEN";
                return "ACTIVE_PROOF_POSITION_OPEN";
            }
            if (string.Equals(FirstNonNone(executionTruth.ParallelProofBlocker, "NONE"), "MANAGED_EXPOSURE_OVER_CAP", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(executionTruth.PublicBlocker, "NONE"), "MANAGED_EXPOSURE_OVER_CAP", StringComparison.OrdinalIgnoreCase))
                return "MANAGED_EXPOSURE_OVER_CAP";
            if (HasPositiveCount(executionTruth.ActiveProofCount)
                && string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                && (HasPositiveCount(executionTruth.ExchangeOpenOrderCount) || HasPositiveCount(executionTruth.OrderId)))
                return "ACTIVE_PROOF_ORDER_OPEN";
            if (managedActiveProofSlot
                && string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                && (HasPositiveCount(executionTruth.ActiveExitOrderId) || HasPositiveCount(executionTruth.ExchangeOpenOrderCount)))
                return "ACTIVE_PROOF_EXIT_ORDER_PENDING";
            if (managedActiveProofSlot
                && (string.Equals(FirstNonNone(executionTruth.ExchangeHistoryBlocker, "NONE"), "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.ExchangeHistoryBlocker, "NONE"), "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.ExchangeHistoryBlocker, "NONE"), "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.PublicBlocker, "NONE"), "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.PermanentAutonomyBlocker, "NONE"), "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.PermanentAutonomyBlocker, "NONE"), "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.PermanentAutonomyBlocker, "NONE"), "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.PermanentAutonomyBlocker, "NONE"), "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)))
                return string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    ? "ACTIVE_PROOF_EXIT_ORDER_PENDING"
                    : "ACTIVE_PROOF_POSITION_OPEN";
            if (IsAccountRepairEvaluationBlocker(executionTruth.ExchangeHistoryBlocker))
                return executionTruth.ExchangeHistoryBlocker;
            if (HasPositiveCount(executionTruth.ExchangeOpenPositionCount))
            {
                string accountPositionBlocker = FirstNonNone(
                    executionTruth.ExchangeHistoryBlocker,
                    executionTruth.PublicBlocker,
                    executionTruth.PermanentAutonomyBlocker,
                    "EXCHANGE_POSITIONS_NOT_RECONCILED");
                if (string.Equals(accountPositionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    accountPositionBlocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                return accountPositionBlocker;
            }
            string cardFinalBlocker = NormalizeExecutionBlocker(FirstNonNone(
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "final_blocker"),
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "canonical_execution_blocker"),
                ExtractDelimitedValue(executionTruth.DecisionCardTruth, "blocker"),
                "NONE"));
            if (IsTerminalNoTargetBlocker(cardFinalBlocker)
                && !HasPositiveCount(executionTruth.ReadyEdgeCount)
                && !HasPositiveCount(executionTruth.ActiveProofCount)
                && !HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                && !HasPositiveCount(executionTruth.ExchangeOpenOrderCount))
                return cardFinalBlocker;
            string blocker = NormalizeExecutionBlocker(FirstNonNone(executionTruth.PermanentAutonomyBlocker, executionTruth.PublicBlocker, "NONE"));
            bool terminalEvaluatedProof = !HasPositiveCount(executionTruth.ActiveProofCount)
                && (string.Equals(FirstNonNone(executionTruth.ProofState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(FirstNonNone(executionTruth.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase));
            if (terminalEvaluatedProof && IsTerminalProofStaleBlocker(blocker))
                blocker = "NONE";
            bool fastMakerPrecheckBlocked = string.Equals(FirstNonNone(executionTruth.FastMakerPrecheckState, "NONE"), "FAST_MAKER_PRECHECK_BLOCKED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(FirstNonNone(executionTruth.FastMakerPrecheckBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
            bool slowMakerSampleBlocker = string.Equals(blocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase);
            if (fastMakerPrecheckBlocked && slowMakerSampleBlocker)
                return executionTruth.FastMakerPrecheckBlocker;
            if (string.Equals(FirstNonNone(executionTruth.FastMakerPrecheckState, "NONE"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase) && slowMakerSampleBlocker)
                blocker = "NONE";
            if (string.Equals(FirstNonNone(executionTruth.FastMakerPrecheckState, "NONE"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && HasPositiveCount(executionTruth.ReadyEdgeCount)
                && !HasPositiveCount(executionTruth.ActiveProofCount)
                && !HasPositiveCount(executionTruth.ExchangeOpenPositionCount))
            {
                if (IsHardOrderSubmitBlocker(blocker))
                    return blocker;
                return "NONE";
            }
            bool noExecutableGenericBlocker = string.Equals(blocker, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "NO_EXECUTABLE_EDGE", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase) || noExecutableGenericBlocker)
            {
                if (!HasPositiveCount(executionTruth.ReadyEdgeCount)
                    && !HasPositiveCount(executionTruth.ActiveProofCount)
                    && !HasPositiveCount(executionTruth.ExchangeOpenPositionCount))
                {
                    string gateBlocker = BuildNoExecutableEdgeBlocker(
                        executionTruth.PublicBlocker,
                        executionTruth.CostBlockerComponent,
                        null,
                        BuildExecutionTruthReadbackForNoExecutableGuard(executionTruth));
                    if (!string.Equals(gateBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                        return gateBlocker;
                }
                return noExecutableGenericBlocker ? "NO_EXECUTABLE_TESTNET_EDGE" : "NONE";
            }
            return blocker;
        }

        private static string BuildOneKernelPrimaryBlocker(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "NONE";
            string scan = FirstNonNone(executionTruth.CandidateScanTruth, "NONE");
            return BuildOneKernelPrimaryBlockerFromScan(scan);
        }

        private static string BuildOneKernelPrimaryBlockerFromScan(string scan)
        {
            scan = FirstNonNone(scan, "NONE");
            if (scan.IndexOf("kernel=ONE_DECISION_KERNEL", StringComparison.OrdinalIgnoreCase) < 0)
                return "NONE";
            string scanBlocker = NormalizeExecutionBlocker(FirstNonNone(ExtractDelimitedValue(scan, "blocker"), "NONE"));
            string gateBlocker = NormalizeExecutionBlocker(FirstNonNone(ExtractDelimitedValue(scan, "gate_blocker"), "NONE"));
            string blocker = IsOneKernelFailGatePastOos(FirstNonNone(ExtractDelimitedValue(scan, "first_fail_gate"), "NONE"))
                && !string.Equals(gateBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(gateBlocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                ? gateBlocker
                : NormalizeExecutionBlocker(FirstNonNone(scanBlocker, gateBlocker, "NONE"));
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase))
            {
                blocker = gateBlocker;
            }
            if (string.Equals(blocker, "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return blocker;
        }

        private static bool IsOneKernelGatePastOos(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return false;
            string scan = FirstNonNone(executionTruth.CandidateScanTruth, "NONE");
            if (scan.IndexOf("kernel=ONE_DECISION_KERNEL", StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            string firstFailGate = FirstNonNone(ExtractDelimitedValue(scan, "first_fail_gate"), "NONE");
            return IsOneKernelFailGatePastOos(firstFailGate);
        }

        private static bool IsOneKernelFailGatePastOos(string firstFailGate)
        {
            firstFailGate = FirstNonNone(firstFailGate, "NONE");
            if (string.Equals(firstFailGate, "typed_economics", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "risk_sizing", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "exchange_filters", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "card_fields", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "book_post_only", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "net", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "mtc", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "cost_gap", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "maker_fill", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "submit", StringComparison.OrdinalIgnoreCase)
                || string.Equals(firstFailGate, "NONE", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        private static string BuildOneKernelPrimaryNextAction(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return "NONE";
            if (!string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string scan = FirstNonNone(executionTruth.CandidateScanTruth, "NONE");
            return BuildOneKernelPrimaryNextActionFromScan(scan);
        }

        private static string BuildOneKernelPrimaryNextActionFromScan(string scan)
        {
            scan = FirstNonNone(scan, "NONE");
            if (scan.IndexOf("kernel=ONE_DECISION_KERNEL", StringComparison.OrdinalIgnoreCase) < 0)
                return "NONE";
            string next = FirstNonNone(ExtractDelimitedValue(scan, "next_action"), "NONE");
            next = NormalizeOneKernelPublicNextAction(next);
            if (string.Equals(next, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(next, "FIX_EXACT_BLOCKER", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return next;
        }

        private static string NormalizeOneKernelPublicNextAction(string nextAction)
        {
            string safe = FirstNonNone(nextAction, "NONE");
            if (string.Equals(safe, "SELECT_BEST_GLOBAL_HORIZON_OR_ROTATE", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_OR_ROTATE_HORIZON";
            if (string.Equals(safe, "HYDRATE_PRICE_REFERENCE", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_PRECHECK";
            return safe;
        }

        private static bool ShouldPromoteSuppliedOneKernelNextAction(string blocker, string nextAction)
        {
            string safeBlocker = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            string safeNext = NormalizeOneKernelPublicNextAction(FirstNonNone(nextAction, "NONE"));
            if (string.Equals(safeNext, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeNext, "FIX_EXACT_BLOCKER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeNext, "PROMOTE_OR_ROTATE_HORIZON", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(safeBlocker, "EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(safeNext, "HYDRATE_POSITIVE_NET_TYPED_BREADTH", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(safeBlocker, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                && safeNext.IndexOf("HYDRATE", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (string.Equals(safeBlocker, "CARD_INCOMPLETE_NON_EXECUTABLE", StringComparison.OrdinalIgnoreCase)
                && safeNext.IndexOf("BUILD_COMPLETE_DECISION_CARD", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (string.Equals(safeBlocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                && safeNext.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return false;
        }

        private static bool IsOneKernelPrimaryNextActionSafe(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return false;
            if (HasPositiveCount(executionTruth.ActiveProofCount))
                return false;
            if (HasPositiveCount(executionTruth.ExchangeOpenPositionCount))
                return false;
            if (HasPositiveCount(executionTruth.ExchangeOpenOrderCount))
                return false;
            return true;
        }

        private static bool IsOneKernelPrimaryBlockerSafe(CanonicalExecutionTruthView executionTruth)
        {
            return IsOneKernelPrimaryNextActionSafe(executionTruth);
        }

        private static bool IsGenericPrecheckOrCardBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            return string.Equals(safe, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "DECISION_CARD_MISSING_OR_STALE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLegacyCostRaceBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            return string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_MTC", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_SPREAD", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLegacyCostProjectionBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            return string.Equals(safe, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FEE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SLIPPAGE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "DEPTH_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_SPREAD", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_COST_GROSS", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLateOneKernelGateBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            return string.Equals(safe, "RISK_SIZE_NOT_DERIVABLE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_FILTERS_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "CARD_INCOMPLETE_NON_EXECUTABLE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "BOOK_SNAPSHOT_MISSING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "POST_ONLY_PRICE_WOULD_CROSS_SPREAD", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_GAP_POSITIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_ADMISSION_TOO_LOW", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsHardOrderSubmitBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            return string.Equals(safe, "TESTNET_ORDER_ATTEMPT_FAILED_CODED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ORDER_PLACEMENT_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_ORDER_REJECTED_CODED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FUTURES_LEVERAGE_CONFIG_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TESTNET_CLIENT_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TESTNET_ROUTE_DISABLED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TESTNET_ROUTE_DISABLED_NO_EDGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TESTNET_PRECISION_BLOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TESTNET_RISK_BUDGET_LOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_POST_ONLY_PRICE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FEE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SLIPPAGE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "DEPTH_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("COST_GROSS", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MAKER_FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("OWNER_MONETIZATION_THROTTLED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ORDER_PLACEMENT_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ORDER_ATTEMPT_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ORDER_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("API_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("LEVERAGE_CONFIG_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MARGIN_CONFIG_FAILED", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsTerminalProofStaleBlocker(string blocker)
        {
            string safe = NormalizeExecutionBlocker(FirstNonNone(blocker, "NONE"));
            return string.Equals(safe, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ENTRY_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SYMBOL_PROOF_ALREADY_OPEN", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildExecutionTruthReadbackForNoExecutableGuard(CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth == null)
                return string.Empty;
            return "execution_feasible=" + FirstNonNone(executionTruth.ExecutionFeasible, "false")
                + ";execution_feasibility_blocker=" + FirstNonNone(executionTruth.ExecutionFeasibilityBlocker, "NONE")
                + ";oos_status=" + FirstNonNone(executionTruth.OosStatus, "NONE")
                + ";oos_finality=" + FirstNonNone(executionTruth.OosFinality, "NOT_FINAL")
                + ";entry_quality_verdict=" + FirstNonNone(executionTruth.EntryQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN")
                + ";route_selection_blocker=" + FirstNonNone(executionTruth.RouteSelectionBlocker, "NONE")
                + ";route_selection_action=" + FirstNonNone(executionTruth.RouteSelectionAction, "NONE")
                + ";exact_next_action=" + FirstNonNone(executionTruth.ExactNextAction, "NONE")
                + ";session_exact_next_action=" + FirstNonNone(executionTruth.ExactNextAction, "NONE")
                + ";public_next_action=" + FirstNonNone(executionTruth.PublicNextAction, "NONE")
                + ";maker_route_proof_state=" + FirstNonNone(executionTruth.MakerRouteProofState, "MAKER_ROUTE_PROOF_REQUIRED")
                + ";maker_route_proof_blocker=" + FirstNonNone(executionTruth.MakerRouteProofBlocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN")
                + ";maker_route_next_action=" + FirstNonNone(executionTruth.MakerRouteNextAction, "COLLECT_MAKER_ROUTE_PROOF")
                + ";fast_maker_precheck_state=" + FirstNonNone(executionTruth.FastMakerPrecheckState, "FAST_MAKER_PRECHECK_NOT_RUN")
                + ";fast_maker_precheck_blocker=" + FirstNonNone(executionTruth.FastMakerPrecheckBlocker, "NONE")
                + ";maker_pilot_policy=" + FirstNonNone(executionTruth.MakerPilotPolicy, "POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT")
                + ";maker_fill_monitor_state=" + FirstNonNone(executionTruth.MakerFillMonitorState, "MAKER_ORDER_NOT_SUBMITTED")
                + ";maker_order_ttl_sec=" + FirstNonNone(executionTruth.MakerOrderTtlSec, "180")
                + ";";
        }

        private static string DetermineAuthoritativeLawfulState(SurfaceState lawfulState, string exactBlocker)
        {
            return DetermineAuthoritativeLawfulState(lawfulState, exactBlocker, null);
        }

        private static string DetermineAuthoritativeLawfulState(SurfaceState lawfulState, string exactBlocker, CanonicalExecutionTruthView executionTruth)
        {
            if (executionTruth != null
                && !string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(exactBlocker)
                && !string.Equals(exactBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";

            if (executionTruth != null
                && string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(executionTruth.PermanentAutonomyState)
                && !string.Equals(executionTruth.PermanentAutonomyState, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(exactBlocker) && !string.Equals(exactBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    if (executionTruth.PermanentAutonomyState.IndexOf("BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0
                        || executionTruth.PermanentAutonomyState.IndexOf("RECOVERING", StringComparison.OrdinalIgnoreCase) >= 0)
                        return executionTruth.PermanentAutonomyState;
                    return "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
                }
                if (!HasPositiveCount(executionTruth.ReadyEdgeCount)
                    && !HasPositiveCount(executionTruth.ActiveProofCount)
                    && !HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                    && string.Equals(executionTruth.PermanentAutonomyState, "PERMANENT_AUTONOMY_READY", StringComparison.OrdinalIgnoreCase))
                    return "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
                if (string.Equals(FirstNonNone(executionTruth.FastMakerPrecheckState, "NONE"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                    && HasPositiveCount(executionTruth.ReadyEdgeCount)
                    && !HasPositiveCount(executionTruth.ActiveProofCount)
                    && !HasPositiveCount(executionTruth.ExchangeOpenPositionCount))
                    return "PERMANENT_AUTONOMY_RUNNING";
                return executionTruth.PermanentAutonomyState;
            }

            if (lawfulState != null
                && !string.IsNullOrWhiteSpace(lawfulState.Value)
                && lawfulState.Value.IndexOf("PERMANENT_AUTONOMY_", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return lawfulState.Value;
            }

            if (!string.IsNullOrWhiteSpace(exactBlocker))
            {
                return "BLOCKED_ON_ONE_EXACT_OWNER";
            }

            return lawfulState == null || string.IsNullOrWhiteSpace(lawfulState.Value)
                ? "OWNER_RESOLVED"
                : lawfulState.Value;
        }

        private static string DetermineAuthoritativeNextAction(SurfaceState nextAction, string exactBlocker)
        {
            return DetermineAuthoritativeNextAction(nextAction, exactBlocker, null);
        }

        private static string DetermineAuthoritativeNextAction(SurfaceState nextAction, string exactBlocker, CanonicalExecutionTruthView executionTruth)
        {
            string safeExactBlocker = FirstNonNone(exactBlocker, "NONE");
            if (string.Equals(safeExactBlocker, "MANAGED_EXPOSURE_OVER_CAP", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_MANAGED_ORDERS";
            if (string.Equals(safeExactBlocker, "ACCOUNT_READBACK_HAS_OPEN_POSITION_AND_ENTRY_ORDER", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_AND_VERIFY_DIRECT_BINANCE_READBACK";
            if (string.Equals(safeExactBlocker, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeExactBlocker, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_EXIT_ORDER";
            if (string.Equals(safeExactBlocker, "ACTIVE_PROOF_ORDER_OPEN", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_ENTRY_ORDER";
            if (string.Equals(safeExactBlocker, "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_OPEN_POSITION";
            if (string.Equals(safeExactBlocker, "TESTNET_REARM_REQUIRED", StringComparison.OrdinalIgnoreCase))
                return "VERIFY_TESTNET_REARM_PRECONDITIONS";
            if (string.Equals(safeExactBlocker, "PROOF_SLOT_POLICY_LOCKED", StringComparison.OrdinalIgnoreCase))
                return "WAIT_PROOF_SLOT_POLICY_CLEAR";
            if (string.Equals(safeExactBlocker, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
            if (string.Equals(safeExactBlocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            if (string.Equals(safeExactBlocker, "NO_CAPACITY", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_MANAGED_ORDERS";
            if (string.Equals(safeExactBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
            if (safeExactBlocker.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROMOTE_OR_ROTATE_HORIZON";
            if (string.Equals(safeExactBlocker, "MAKER_FILL_ADMISSION_TOO_LOW", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_BOOK_DEPTH_OR_ROTATE";
            string suppliedOneKernelNextAction = NormalizeOneKernelPublicNextAction(FirstNonNone(nextAction == null ? null : nextAction.Value, "NONE"));
            if (ShouldPromoteSuppliedOneKernelNextAction(safeExactBlocker, suppliedOneKernelNextAction)
                && IsOneKernelPrimaryNextActionSafe(executionTruth))
                return suppliedOneKernelNextAction;
            string oneKernelNextAction = BuildOneKernelPrimaryNextAction(executionTruth);
            if (!string.Equals(oneKernelNextAction, "NONE", StringComparison.OrdinalIgnoreCase)
                && IsOneKernelPrimaryNextActionSafe(executionTruth))
                return oneKernelNextAction;
            if (safeExactBlocker.IndexOf("OOS_PASS_EDGE_RACE_DROPPED_BY_", StringComparison.OrdinalIgnoreCase) >= 0)
                return BuildNoExecutableEdgeNextAction(safeExactBlocker, null, BuildExecutionTruthReadbackForNoExecutableGuard(executionTruth));
            if (IsNoExecutableEconomicBlocker(safeExactBlocker))
                return BuildNoExecutableEdgeNextAction(safeExactBlocker, null, BuildExecutionTruthReadbackForNoExecutableGuard(executionTruth));
            if (safeExactBlocker.IndexOf("COST_GROSS", StringComparison.OrdinalIgnoreCase) >= 0
                || safeExactBlocker.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safeExactBlocker.IndexOf("FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase) >= 0
                || safeExactBlocker.IndexOf("MAKER_FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase) >= 0
                || safeExactBlocker.IndexOf("POLICY_FLOOR", StringComparison.OrdinalIgnoreCase) >= 0
                || safeExactBlocker.IndexOf("OWNER_MONETIZATION_THROTTLED", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(safeExactBlocker, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXACT_BLOCKER";

            if (executionTruth != null
                && !string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase))
                return BuildCanonicalExecutionRefreshAction(executionTruth.ExecutionSessionRefreshVerdict, executionTruth.ExecutionSessionRefreshBlocker);

            if (executionTruth != null
                && string.Equals(executionTruth.ExecutionTruthState, "FRESH", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(executionTruth.PublicNextAction)
                && !string.Equals(executionTruth.PublicNextAction, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                if (HasMonitorOnlyManagedExposure(executionTruth))
                    return BuildManagedExposureMonitorAction(executionTruth);

                bool activeProofOwnsExchangeExposure = HasPositiveCount(executionTruth.ActiveProofCount)
                    || !string.Equals(FirstNonNone(executionTruth.ProofOwnerEdgeId, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
                bool monitorOwnExchangeExposure = string.Equals(executionTruth.PublicNextAction, "MONITOR_EXIT_ORDER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(executionTruth.PublicNextAction, "MONITOR_OPEN_POSITION", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(executionTruth.PublicNextAction, "MONITOR_ENTRY_ORDER", StringComparison.OrdinalIgnoreCase);
                bool managedExposureCanAddSlot = monitorOwnExchangeExposure
                    && activeProofOwnsExchangeExposure
                    && HasPositiveCount(executionTruth.ExchangeOpenPositionCount)
                    && HasPositiveCount(executionTruth.ParallelProofCapacityRemaining)
                    && string.Equals(FirstNonNone(executionTruth.ParallelProofBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(FirstNonNone(exactBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
                if (managedExposureCanAddSlot)
                    return "RUN_TRUE_PARALLEL_MAKER_SLOT";
                if (monitorOwnExchangeExposure && activeProofOwnsExchangeExposure)
                    return executionTruth.PublicNextAction;
                if (HasPositiveCount(executionTruth.ExchangeOpenPositionCount) && !activeProofOwnsExchangeExposure)
                    return "RECONCILE_OPEN_EXCHANGE_POSITIONS";
                if (string.Equals(executionTruth.PublicNextAction, "RUN_TRUE_PARALLEL_MAKER_SLOT", StringComparison.OrdinalIgnoreCase)
                    && HasPositiveCount(executionTruth.ExchangeOpenPositionCount))
                {
                    if (activeProofOwnsExchangeExposure)
                    {
                        string monitorAction = FirstNonNone(executionTruth.NextFamilyAction, "MONITOR_OPEN_POSITION");
                        if (string.Equals(monitorAction, "RUN_TRUE_PARALLEL_MAKER_SLOT", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(monitorAction, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(monitorAction, "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase))
                            monitorAction = string.Equals(FirstNonNone(executionTruth.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                                ? "MONITOR_EXIT_ORDER"
                                : "MONITOR_OPEN_POSITION";
                        return monitorAction;
                    }
                    return "RECONCILE_OPEN_EXCHANGE_POSITIONS";
                }
                bool executableNext = string.Equals(executionTruth.PublicNextAction, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(executionTruth.PublicNextAction, "RUN_TESTNET_TRADE", StringComparison.OrdinalIgnoreCase);
                if (executableNext
                    && !HasPositiveCount(executionTruth.ReadyEdgeCount)
                    && HasPositiveCount(executionTruth.ActiveProofCount)
                    && HasPositiveCount(executionTruth.ParallelProofCapacityRemaining)
                    && string.Equals(FirstNonNone(executionTruth.ParallelProofBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                    return executionTruth.PublicNextAction;
                if (executableNext && !HasPositiveCount(executionTruth.ReadyEdgeCount))
                    return BuildNoExecutableEdgeNextAction(FirstNonNone(exactBlocker, executionTruth.PublicBlocker, executionTruth.CostBlockerComponent, "NO_EXECUTABLE_TESTNET_EDGE"), null, string.Empty);
                return executionTruth.PublicNextAction;
            }

            if (string.IsNullOrWhiteSpace(exactBlocker))
            {
                return nextAction == null || string.IsNullOrWhiteSpace(nextAction.Value)
                    ? "RUN_CAPPED_PARALLEL_PROOF"
                    : nextAction.Value;
            }

            if (exactBlocker.IndexOf("SECRET", StringComparison.OrdinalIgnoreCase) >= 0 ||
                exactBlocker.IndexOf("BINANCE_TESTNET", StringComparison.OrdinalIgnoreCase) >= 0 ||
                exactBlocker.IndexOf("TELEGRAM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                exactBlocker.IndexOf("ROUTE", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "FIX_OWNER_OR_ROUTE_EXACT_BLOCKER";
            }

            if (IsPlaceholderRuntimeBlocker(exactBlocker))
            {
                return "RUN_CAPPED_PARALLEL_PROOF";
            }

            return "PAUSE_AND_FIX_EXACT_BLOCKER";
        }

        private static string DetermineDeploymentCutoverBlocker(MachineSnapshot snapshot, AutonomyStatus autonomyStatus, PublishResult publishResult)
        {
            var publishDrift = publishResult != null && (!publishResult.Success || !string.IsNullOrWhiteSpace(publishResult.ExactBlocker))
                ? publishResult.ExactBlocker ?? "publish/current differs from the latest Release payload."
                : snapshot != null && snapshot.ServiceState != null &&
                  snapshot.ServiceState.CurrentBlocker != null &&
                  snapshot.ServiceState.CurrentBlocker.IndexOf("publish/current", StringComparison.OrdinalIgnoreCase) >= 0
                    ? snapshot.ServiceState.CurrentBlocker
                    : autonomyStatus != null &&
                      autonomyStatus.CurrentBlocker != null &&
                      autonomyStatus.CurrentBlocker.IndexOf("publish/current", StringComparison.OrdinalIgnoreCase) >= 0
                        ? autonomyStatus.CurrentBlocker
                        : null;

            if (string.IsNullOrWhiteSpace(publishDrift))
            {
                return null;
            }

            var scmDenied = autonomyStatus != null &&
                autonomyStatus.ScmPrivilege != null &&
                (!autonomyStatus.ScmPrivilege.AdministratorToken ||
                 (autonomyStatus.ScmPrivilege.TerminalBlocker ?? string.Empty).IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 autonomyStatus.ManualDependencies.Any(item => item.IndexOf("SCM", StringComparison.OrdinalIgnoreCase) >= 0));

            return scmDenied
                ? "SCM_ELEVATION_REQUIRED_FOR_PUBLISH_CURRENT_CUTOVER"
                : publishDrift;
        }

        private static bool IsPlaceholderRuntimeBlocker(string blocker)
        {
            return string.IsNullOrWhiteSpace(blocker) ||
                   string.Equals(blocker, "REAL_RUNTIME_NOT_YET_STARTED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasBinanceTestnetSecrets(CanonicalPaths paths)
        {
            return paths != null && File.Exists(Path.Combine(paths.SecretsRoot ?? string.Empty, "binance", "testnet.json"));
        }

        private static bool HasTelegramSecrets(CanonicalPaths paths)
        {
            if (paths == null)
            {
                return false;
            }

            return File.Exists(Path.Combine(paths.SecretsRoot ?? string.Empty, "telegram", "bot.json")) ||
                   File.Exists(Path.Combine(paths.SecretsRoot ?? string.Empty, "infra", "telegram.json"));
        }

        private static string ResolveRoutingMaterialPath(CanonicalPaths paths)
        {
            if (paths == null)
            {
                return null;
            }

            var candidates = new[]
            {
                Path.Combine(paths.SecretsRoot ?? string.Empty, "routing", "routing.profiles.json"),
                Path.Combine(paths.SecretsRoot ?? string.Empty, "routing", "profiles.json"),
                Path.Combine(paths.SecretsRoot ?? string.Empty, "market", "mainnet_route.json")
            };

            return candidates.FirstOrDefault(File.Exists);
        }

        private static string BuildJsonLines<T>(IEnumerable<T> entries)
        {
            var materialized = entries == null ? new List<T>() : entries.ToList();
            if (materialized.Count == 0)
            {
                return string.Empty;
            }

            var json = new SafeJson();
            return string.Join(Environment.NewLine, materialized.Select(json.Serialize));
        }

        private void WriteLiveFacingJson(string path, object value)
        {
            var json = new SafeJson().Serialize(value);
            this.store.WriteText(path, SanitizePermanentAutonomyLiveVocabulary(json));
        }

        private static string SanitizePermanentAutonomyLiveVocabulary(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text ?? string.Empty;

            return text
                .Replace("REAL_24H_RUN_IN_PROGRESS", "PERMANENT_AUTONOMY_RUNNING")
                .Replace("REAL_24H_PENDING", "PERMANENT_AUTONOMY_READY")
                .Replace("REAL_24H_RUN_INTERRUPTED", "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER")
                .Replace("REAL_24H_RUN_COMPLETE_BUT_SUBIDEAL", "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER")
                .Replace("REAL_24H_RUN_COMPLETE", "PERMANENT_AUTONOMY_READY")
                .Replace("CONTINUE_REAL_24H_TESTNET_TIMER_RUN", "RUN_CAPPED_PARALLEL_PROOF")
                .Replace("EXECUTE_REAL_" + "24H_TESTNET_" + "TIMER_RUN", "RUN_CAPPED_PARALLEL_PROOF")
                .Replace("GO_CONTINUE_24H", "RUN_CAPPED_PARALLEL_PROOF")
                .Replace("real-24h-not-yet-started", "permanent-autonomy-structural-truth")
                .Replace("REAL_24H", "PERMANENT_AUTONOMY")
                .Replace("TIMER", "AUTONOMY")
                .Replace("timer", "autonomy");
        }

        private static string BuildFreExecutionDoctorReport(LiveExecutionDoctorPack pack)
        {
            pack = pack ?? new LiveExecutionDoctorPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## LIVE EXECUTION DOCTOR RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Execution ready state: " + (pack.ExecutionReadyState ?? "none"),
                "- Exchange path healthy: " + (pack.ExchangePathHealthy ?? "none"),
                "- Route healthy: " + (pack.RouteHealthy ?? "none"),
                "- Symbol eligible: " + (pack.SymbolEligible ?? "none"),
                "- Governance allowing: " + (pack.GovernanceAllowing ?? "none"),
                "- Capital allowing: " + (pack.CapitalAllowing ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(pack.ExactBlocker) ? "none" : pack.ExactBlocker),
                "- Verdict: " + (pack.LiveExecutionDoctorVerdict ?? "none")
            });
        }

        private static string BuildFreMoneyTruthReport(LiveMoneyTruthPack pack)
        {
            pack = pack ?? new LiveMoneyTruthPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## LIVE MONEY TRUTH RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Money truth state: " + (pack.MoneyTruthState ?? "none"),
                "- No fill no fake realized pnl: " + (pack.NoFillNoFakeRealizedPnl ?? "none"),
                "- Partial fill partial truth only: " + (pack.PartialFillPartialTruthOnly ?? "none"),
                "- No auto certified pnl jump: " + (pack.NoAutoCertifiedPnlJump ?? "none"),
                "- Lower trust until evidence: " + (pack.RealMoneyTruthLowerTrustUntilEvidence ?? "none"),
                "- Verdict: " + (pack.LiveMoneyTruthVerdict ?? "none")
            });
        }

        private static string BuildFreContradictionReport(LiveContradictionSystemPack pack)
        {
            pack = pack ?? new LiveContradictionSystemPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## LIVE CONTRADICTION SYSTEM RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Contradiction state: " + (pack.ContradictionState ?? "none"),
                "- Operator vs runtime: " + (pack.OperatorVsRuntimeContradiction ?? "none"),
                "- Telegram vs machine: " + (pack.TelegramVsMachineContradiction ?? "none"),
                "- Money truth vs order truth: " + (pack.MoneyTruthVsOrderTruthContradiction ?? "none"),
                "- Ladder vs heartbeat: " + (pack.LadderVsHeartbeatContradiction ?? "none"),
                "- Blocking final court: " + (pack.ContradictionBlockingVerdict ?? "none"),
                "- Verdict: " + (pack.LiveContradictionSystemVerdict ?? "none")
            });
        }

        private static string BuildFreCourtReport(FirstRealLiveDayCourtPack pack)
        {
            pack = pack ?? new FirstRealLiveDayCourtPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## FIRST REAL LIVE DAY OPERATING SYSTEM COURT RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Court verdict: " + (pack.CourtVerdict ?? "none"),
                "- Owner resolution truth: " + (pack.OwnerResolutionTruth ?? "none"),
                "- Launch doctor truth: " + (pack.LaunchDoctorTruth ?? "none"),
                "- Live opportunity truth: " + (pack.LiveOpportunityTruth ?? "none"),
                "- Live order truth: " + (pack.LiveOrderTruth ?? "none"),
                "- Execution doctor truth: " + (pack.ExecutionDoctorTruth ?? "none"),
                "- Live economics truth: " + (pack.LiveEconomicsTruth ?? "none"),
                "- Money truth law compliance: " + (pack.MoneyTruthLawCompliance ?? "none"),
                "- Telegram operator parity state: " + (pack.TelegramOperatorParityState ?? "none"),
                "- Interruption recovery truth: " + (pack.InterruptionRecoveryTruth ?? "none"),
                "- Contradiction system truth: " + (pack.ContradictionSystemTruth ?? "none"),
                "- Runtime continuity: " + (pack.RuntimeContinuity ?? "none"),
                "- Wall-clock integrity: " + (pack.WallClockIntegrity ?? "none"),
                "- Verdict string: " + (pack.FirstRealLiveDayCourtVerdictString ?? "none")
            });
        }

        private static string BuildFreOperatingReport(RebuiltTrustStatus rebuiltTrustStatus, ValidationSummary validationSummary)
        {
            rebuiltTrustStatus = rebuiltTrustStatus ?? new RebuiltTrustStatus();
            var baseline = rebuiltTrustStatus.FirstRealExecutionBaselineRefreeze ?? new FirstRealExecutionBaselineRefreezePack();
            var opportunities = rebuiltTrustStatus.LiveOpportunityLedger ?? new LiveOpportunityLedgerPack();
            var orders = rebuiltTrustStatus.LiveOrderLedger ?? new LiveOrderLedgerPack();
            var doctor = rebuiltTrustStatus.LiveExecutionDoctor ?? new LiveExecutionDoctorPack();
            var economics = rebuiltTrustStatus.LiveEconomicConsequence ?? new LiveEconomicConsequencePack();
            var moneyTruth = rebuiltTrustStatus.LiveMoneyTruth ?? new LiveMoneyTruthPack();
            var telegramOps = rebuiltTrustStatus.TelegramLiveOperations ?? new TelegramLiveOperationsPack();
            var operatorOps = rebuiltTrustStatus.OperatorLiveOperations ?? new OperatorLiveOperationsPack();
            var parity = rebuiltTrustStatus.TelegramOperatorParity ?? new TelegramOperatorParityPack();
            var interruption = rebuiltTrustStatus.InterruptionRecoveryOs ?? new InterruptionRecoveryOsPack();
            var contradiction = rebuiltTrustStatus.LiveContradictionSystem ?? new LiveContradictionSystemPack();
            var court = rebuiltTrustStatus.FirstRealLiveDayCourt ?? new FirstRealLiveDayCourtPack();
            var freeze = rebuiltTrustStatus.FinalFirstLiveDayFreeze ?? new FinalFirstLiveDayFreezePack();
            var broad = rebuiltTrustStatus.FreBroadValidation ?? new FreBroadValidationPack();

            return string.Join(Environment.NewLine, new[]
            {
                "## CURRENT BASELINE",
                "- Classification: " + (baseline.Classification ?? "none"),
                "- Prior lawful state: " + (baseline.PriorLawfulState ?? "none"),
                "- Prior next action: " + (baseline.PriorNextAction ?? "none"),
                "- Live OS ready state: " + (baseline.LiveOsReadyState ?? "none"),
                "- Verdict: " + (baseline.FirstRealExecutionBaselineRefreezeVerdict ?? "none"),
                string.Empty,
                "## LIVE OPPORTUNITY LEDGER RESULT",
                "- Classification: " + (opportunities.Classification ?? "none"),
                "- Opportunities seen / denied / admitted / to-order: " + (opportunities.OpportunitiesSeenCount ?? "none") + " / " + (opportunities.OpportunitiesDeniedCount ?? "none") + " / " + (opportunities.OpportunitiesAdmittedCount ?? "none") + " / " + (opportunities.OpportunitiesTurnedToOrderCount ?? "none"),
                "- No-opportunity state: " + (opportunities.NoOpportunityState ?? "none"),
                "- First opportunity detected at: " + (opportunities.FirstOpportunityDetectedAt ?? "none"),
                "- First opportunity outcome: " + (opportunities.FirstOpportunityOutcome ?? "none"),
                "- Proof refs: runtime/proofs/fre_live_opportunity_ledger_contract.json | runtime/live/live_opportunity_ledger.jsonl",
                "- Next-action consequence: " + (string.Equals(opportunities.NoOpportunityState, "NO_LIVE_OPPORTUNITY_RUNTIME_NOT_STARTED", StringComparison.OrdinalIgnoreCase) ? "await first lawful runtime opportunity" : "continue execution path"),
                string.Empty,
                "## LIVE ORDER LEDGER RESULT",
                "- Classification: " + (orders.Classification ?? "none"),
                "- Orders attempted / rejected / timeout / canceled / partial / full: " + (orders.OrdersAttemptedCount ?? "none") + " / " + (orders.OrdersRejectedCount ?? "none") + " / " + (orders.OrdersTimeoutCount ?? "none") + " / " + (orders.OrdersCanceledCount ?? "none") + " / " + (orders.OrdersPartialFillCount ?? "none") + " / " + (orders.OrdersFullFillCount ?? "none"),
                "- First order outcome: " + (orders.FirstOrderOutcome ?? "none"),
                "- No fake order activity: " + (orders.NoFakeOrderActivity ?? "none"),
                "- Proof refs: runtime/proofs/fre_live_order_ledger_contract.json | runtime/live/live_order_ledger.jsonl",
                "- Next-action consequence: " + (string.Equals(orders.OrdersAttemptedCount, "0", StringComparison.OrdinalIgnoreCase) ? "no order path has executed yet" : "inspect exchange result lineage"),
                string.Empty,
                "## LIVE EXECUTION DOCTOR RESULT",
                "- Classification: " + (doctor.Classification ?? "none"),
                "- Execution ready state: " + (doctor.ExecutionReadyState ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(doctor.ExactBlocker) ? "none" : doctor.ExactBlocker),
                "- Exchange / route / symbol / governance / capital: " + (doctor.ExchangePathHealthy ?? "none") + " / " + (doctor.RouteHealthy ?? "none") + " / " + (doctor.SymbolEligible ?? "none") + " / " + (doctor.GovernanceAllowing ?? "none") + " / " + (doctor.CapitalAllowing ?? "none"),
                "- Proof refs: runtime/proofs/fre_live_execution_doctor_contract.json | runtime/live/live_execution_doctor_status.json",
                "- Next-action consequence: " + (doctor.ExecutionReadyState ?? "none"),
                string.Empty,
                "## LIVE ECONOMIC CONSEQUENCE RESULT",
                "- Classification: " + (economics.Classification ?? "none"),
                "- Structural / real money impact: " + (economics.StructuralMoneyImpact ?? "none") + " / " + (economics.RealMoneyImpact ?? "none"),
                "- Fee burden / opportunity cost: " + (economics.FeeBurden ?? "none") + " / " + (economics.OpportunityCost ?? "none"),
                "- Realized money truth changed: " + (economics.RealizedMoneyTruthChanged ?? "none"),
                "- Proof refs: runtime/proofs/fre_live_economic_consequence_contract.json | runtime/live/live_economic_consequence_ledger.jsonl",
                "- Next-action consequence: maintain structural-only economics until lawful runtime evidence appears",
                string.Empty,
                "## LIVE MONEY TRUTH RESULT",
                "- Classification: " + (moneyTruth.Classification ?? "none"),
                "- Money truth state: " + (moneyTruth.MoneyTruthState ?? "none"),
                "- No fill no fake realized pnl: " + (moneyTruth.NoFillNoFakeRealizedPnl ?? "none"),
                "- Partial fill partial truth only: " + (moneyTruth.PartialFillPartialTruthOnly ?? "none"),
                "- No auto certified pnl jump: " + (moneyTruth.NoAutoCertifiedPnlJump ?? "none"),
                "- Proof refs: runtime/proofs/fre_live_money_truth_contract.json | runtime/live/live_money_truth_state.json",
                "- Next-action consequence: keep real money truth below certified trust until evidence chain exists",
                string.Empty,
                "## TELEGRAM LIVE OPERATIONS RESULT",
                "- Classification: " + (telegramOps.Classification ?? "none"),
                "- Startup / first opportunity / first order / first reject / first interruption: " + (telegramOps.StartupState ?? "none") + " / " + (telegramOps.FirstOpportunityPublished ?? "none") + " / " + (telegramOps.FirstOrderPublished ?? "none") + " / " + (telegramOps.FirstRejectPublished ?? "none") + " / " + (telegramOps.FirstInterruptionPublished ?? "none"),
                "- Compact surface: " + (telegramOps.CompactSurface ?? "none"),
                "- Deep surface: " + (telegramOps.DeepSurface ?? "none"),
                "- Proof refs: runtime/proofs/fre_telegram_live_operations_contract.json | runtime/live/telegram_live_operations_state.json",
                "- Next-action consequence: mirror the first real event without fake success conversion",
                string.Empty,
                "## OPERATOR LIVE OPERATIONS RESULT",
                "- Classification: " + (operatorOps.Classification ?? "none"),
                "- Live state / blocker / order / economics posture: " + (operatorOps.LiveStateMirrored ?? "none") + " / " + (operatorOps.BlockerMirrored ?? "none") + " / " + (operatorOps.OrderEventMirrored ?? "none") + " / " + (operatorOps.EconomicsPostureMirrored ?? "none"),
                "- Compact surface: " + (operatorOps.CompactSurface ?? "none"),
                "- Deep surface: " + (operatorOps.DeepSurface ?? "none"),
                "- Proof refs: runtime/proofs/fre_operator_live_operations_contract.json | runtime/live/operator_live_operations_state.json",
                "- Next-action consequence: operator can reconstruct the day without raw logs",
                string.Empty,
                "## TELEGRAM / OPERATOR PARITY RESULT",
                "- Classification: " + (parity.Classification ?? "none"),
                "- Parity state: " + (parity.ParityState ?? "none"),
                "- Machine / operator / telegram / proof: " + (parity.MachineTruthRecorded ?? "none") + " / " + (parity.OperatorTruthShowed ?? "none") + " / " + (parity.TelegramTruthShowed ?? "none") + " / " + (parity.ProofTruthStored ?? "none"),
                "- Exact parity verdict: " + (parity.ParityVerdictExact ?? "none"),
                "- Proof refs: runtime/proofs/fre_telegram_operator_parity_contract.json | runtime/live/live_telegram_parity_state.json | runtime/live/live_operator_parity_state.json",
                "- Next-action consequence: preserve full parity before admitting final court",
                string.Empty,
                "## INTERRUPTION / RECOVERY OPERATING SYSTEM RESULT",
                "- Classification: " + (interruption.Classification ?? "none"),
                "- Interruption count: " + (interruption.InterruptionCount ?? "none"),
                "- Last interruption reason: " + (interruption.LastInterruptionReason ?? "none"),
                "- Recovery / same-lineage / new-lineage: " + (interruption.RecoveryState ?? "none") + " / " + (interruption.SameLineageAllowed ?? "none") + " / " + (interruption.NewLineageRequired ?? "none"),
                "- Evidence preserved / lost: " + (interruption.EvidenceContinuityPreserved ?? "none") + " / " + (interruption.EvidenceContinuityLost ?? "none"),
                "- Proof refs: runtime/proofs/fre_interruption_recovery_os_contract.json",
                "- Next-action consequence: interrupted days may not be silently marked complete",
                string.Empty,
                "## LIVE CONTRADICTION SYSTEM RESULT",
                "- Classification: " + (contradiction.Classification ?? "none"),
                "- Contradiction state: " + (contradiction.ContradictionState ?? "none"),
                "- Operator/runtime | telegram/machine | money/order | ladder/heartbeat: " + (contradiction.OperatorVsRuntimeContradiction ?? "none") + " / " + (contradiction.TelegramVsMachineContradiction ?? "none") + " / " + (contradiction.MoneyTruthVsOrderTruthContradiction ?? "none") + " / " + (contradiction.LadderVsHeartbeatContradiction ?? "none"),
                "- Blocking final court: " + (contradiction.ContradictionBlockingVerdict ?? "none"),
                "- Proof refs: runtime/proofs/fre_live_contradiction_system_contract.json | runtime/live/live_contradiction_state.json",
                "- Next-action consequence: contradiction must block final court, not be cosmetically ignored",
                string.Empty,
                "## FIRST REAL LIVE DAY OPERATING SYSTEM COURT RESULT",
                "- Classification: " + (court.Classification ?? "none"),
                "- Court verdict: " + (court.CourtVerdict ?? "none"),
                "- Runtime continuity / wall-clock integrity: " + (court.RuntimeContinuity ?? "none") + " / " + (court.WallClockIntegrity ?? "none"),
                "- Verdict string: " + (court.FirstRealLiveDayCourtVerdictString ?? "none"),
                "- Proof refs: runtime/proofs/fre_first_live_day_court_contract.json | runtime/live/first_live_day_operating_court.json",
                "- Next-action consequence: " + (court.CourtVerdict ?? "none"),
                string.Empty,
                "## FINAL FIRST-LIVE-DAY FREEZE RESULT",
                "- Classification: " + (freeze.Classification ?? "none"),
                "- Lawful state: " + (freeze.LawfulState ?? "none"),
                "- Next action: " + (freeze.NextAction ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(freeze.ExactBlocker) ? "none" : freeze.ExactBlocker),
                "- Real elapsed evidence: " + (freeze.RealElapsedEvidence ?? "none"),
                "- Proof refs: runtime/proofs/fre_final_first_live_day_freeze_contract.json | runtime/live/first_live_day_freeze.json",
                "- Next-action consequence: final live state remains bounded by exact lawful evidence",
                string.Empty,
                "## BROAD VALIDATION RESULT",
                "- Classification: " + (broad.Classification ?? "none"),
                "- All packs present / classifications / verdicts: " + (broad.AllPacksPresent ?? "none") + " / " + (broad.AllClassificationsNonEmpty ?? "none") + " / " + (broad.AllVerdictsNonEmpty ?? "none"),
                "- No fake order / fill / day completion: " + (broad.NoFakeOrderActivity ?? "none") + " / " + (broad.NoFakeFillActivity ?? "none") + " / " + (broad.NoFakeDayCompletion ?? "none"),
                "- Total truth unity: " + (broad.TotalTruthUnity ?? "none"),
                "- Validation summary: " + FormatValidationSummary(validationSummary),
                string.Empty,
                "## CURRENT LAWFUL STATE",
                "- Value: " + (freeze.LawfulState ?? "none"),
                "- Summary: " + (freeze.FinalFirstLiveDayFreezeVerdict ?? "none"),
                string.Empty,
                "## NEXT ACTION",
                "- Value: " + (freeze.NextAction ?? "none"),
                string.Empty,
                "## VERDICT",
                "- Value: " + (court.FirstRealLiveDayCourtVerdictString ?? freeze.FinalFirstLiveDayFreezeVerdict ?? "none")
            });
        }

        private static string BuildSessionBaselineReport(FirstRealMarketSessionBaselinePack pack)
        {
            pack = pack ?? new FirstRealMarketSessionBaselinePack();
            return string.Join(Environment.NewLine, new[]
            {
                "## CURRENT BASELINE",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Prior lawful state: " + (pack.PriorLawfulState ?? "none"),
                "- Prior next action: " + (pack.PriorNextAction ?? "none"),
                "- Session frontier state: " + (pack.SessionFrontierState ?? "none"),
                "- Exact blocker: " + (pack.ExactBlocker ?? "none"),
                "- Proof refs: " + (pack.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (pack.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (pack.NextActionConsequence ?? "none"),
                "- Verdict: " + (pack.FirstRealMarketSessionBaselineVerdict ?? "none")
            });
        }

        private static string BuildSessionExecutionGovernorReport(SessionExecutionGovernorPack pack)
        {
            pack = pack ?? new SessionExecutionGovernorPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## SESSION EXECUTION GOVERNOR RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Governor state: " + (pack.GovernorState ?? "none"),
                "- Opportunity / reject / exchange / route / fill: " + (pack.OpportunityQuality ?? "none") + " / " + (pack.RejectDensity ?? "none") + " / " + (pack.ExchangeDegradation ?? "none") + " / " + (pack.RouteDegradation ?? "none") + " / " + (pack.FillQuality ?? "none"),
                "- Contradiction / parity / continuity / money / governance: " + (pack.ContradictionSeverity ?? "none") + " / " + (pack.ParitySeverity ?? "none") + " / " + (pack.ContinuityIntegrity ?? "none") + " / " + (pack.MoneyTruthIntegrity ?? "none") + " / " + (pack.GovernanceIntegrity ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(pack.ExactBlocker) ? "none" : pack.ExactBlocker),
                "- Proof refs: " + (pack.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (pack.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (pack.NextActionConsequence ?? "none"),
                "- Verdict: " + (pack.SessionExecutionGovernorVerdict ?? "none")
            });
        }

        private static string BuildSessionEconomicsReport(SessionEconomicsSystemPack pack)
        {
            pack = pack ?? new SessionEconomicsSystemPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## SESSION ECONOMICS SYSTEM RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Session economics state: " + (pack.SessionEconomicsState ?? "none"),
                "- Opportunity / reject / timeout / cancel cost: " + (pack.OpportunityCost ?? "none") + " / " + (pack.RejectCost ?? "none") + " / " + (pack.TimeoutCost ?? "none") + " / " + (pack.CancelCost ?? "none"),
                "- Partial / full / no-fill economics: " + (pack.PartialFillEconomics ?? "none") + " / " + (pack.FullFillEconomics ?? "none") + " / " + (pack.NoFillEconomics ?? "none"),
                "- Fee / slippage / realized / unrealized: " + (pack.FeeBurden ?? "none") + " / " + (pack.SlippageBurden ?? "none") + " / " + (pack.RealizedPnl ?? "none") + " / " + (pack.UnrealizedPnl ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(pack.ExactBlocker) ? "none" : pack.ExactBlocker),
                "- Proof refs: " + (pack.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (pack.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (pack.NextActionConsequence ?? "none"),
                "- Verdict: " + (pack.SessionEconomicsSystemVerdict ?? "none")
            });
        }

        private static string BuildSessionMoneyTruthReport(SessionMoneyTruthPack pack)
        {
            pack = pack ?? new SessionMoneyTruthPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## SESSION MONEY TRUTH RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Session money truth state: " + (pack.SessionMoneyTruthState ?? "none"),
                "- No fake realized pnl: " + (pack.NoFakeRealizedPnl ?? "none"),
                "- Partial-only truth: " + (pack.PartialOnlyTruth ?? "none"),
                "- No auto-certify: " + (pack.NoAutoCertify ?? "none"),
                "- Certification state: " + (pack.CertificationState ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(pack.ExactBlocker) ? "none" : pack.ExactBlocker),
                "- Proof refs: " + (pack.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (pack.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (pack.NextActionConsequence ?? "none"),
                "- Verdict: " + (pack.SessionMoneyTruthVerdict ?? "none")
            });
        }

        private static string BuildSessionContradictionReport(SessionContradictionSystemPack pack)
        {
            pack = pack ?? new SessionContradictionSystemPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## SESSION CONTRADICTION SYSTEM RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Contradiction state: " + (pack.ContradictionState ?? "none"),
                "- Operator/ledger | Telegram/money | money/fill-chain | complete/continuity | certified/parity | governor/runtime: " + (pack.OperatorVsLedgerContradiction ?? "none") + " / " + (pack.TelegramVsMoneyTruthContradiction ?? "none") + " / " + (pack.MoneyTruthVsFillChainContradiction ?? "none") + " / " + (pack.SessionCompleteVsContinuityContradiction ?? "none") + " / " + (pack.SessionCertifiedVsParityContradiction ?? "none") + " / " + (pack.GovernorVsRuntimeContradiction ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(pack.ExactBlocker) ? "none" : pack.ExactBlocker),
                "- Proof refs: " + (pack.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (pack.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (pack.NextActionConsequence ?? "none"),
                "- Verdict: " + (pack.SessionContradictionSystemVerdict ?? "none")
            });
        }

        private static string BuildSessionCloseoutReport(SessionCloseoutSystemPack pack)
        {
            pack = pack ?? new SessionCloseoutSystemPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## SESSION CLOSEOUT SYSTEM RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Session / opportunity / order / execution summary: " + (pack.SessionSummary ?? "none") + " / " + (pack.OpportunitySummary ?? "none") + " / " + (pack.OrderSummary ?? "none") + " / " + (pack.ExecutionSummary ?? "none"),
                "- Economics / money / parity / contradiction / continuity: " + (pack.EconomicsSummary ?? "none") + " / " + (pack.MoneyTruthSummary ?? "none") + " / " + (pack.ParitySummary ?? "none") + " / " + (pack.ContradictionSummary ?? "none") + " / " + (pack.ContinuitySummary ?? "none"),
                "- Go/no-go recommendation: " + (pack.GoNoGoRecommendation ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(pack.ExactBlocker) ? "none" : pack.ExactBlocker),
                "- Proof refs: " + (pack.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (pack.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (pack.NextActionConsequence ?? "none"),
                "- Verdict: " + (pack.SessionCloseoutSystemVerdict ?? "none")
            });
        }

        private static string BuildSessionCourtReport(FirstRealMarketSessionCourtPack pack)
        {
            pack = pack ?? new FirstRealMarketSessionCourtPack();
            return string.Join(Environment.NewLine, new[]
            {
                "## FIRST REAL MARKET SESSION COURT RESULT",
                "- Classification: " + (pack.Classification ?? "none"),
                "- Session opened / opportunity / order / economics / money truth: " + (pack.SessionOpenedTruth ?? "none") + " / " + (pack.OpportunityTruth ?? "none") + " / " + (pack.OrderTruth ?? "none") + " / " + (pack.EconomicsTruth ?? "none") + " / " + (pack.MoneyTruthLaw ?? "none"),
                "- Parity / continuity / contradiction / closeout / operator usability: " + (pack.ParityTruth ?? "none") + " / " + (pack.ContinuityTruth ?? "none") + " / " + (pack.ContradictionTruth ?? "none") + " / " + (pack.CloseoutTruth ?? "none") + " / " + (pack.OperatorUsabilityTruth ?? "none"),
                "- Court outcome: " + (pack.CourtOutcome ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(pack.ExactBlocker) ? "none" : pack.ExactBlocker),
                "- Proof refs: " + (pack.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (pack.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (pack.NextActionConsequence ?? "none"),
                "- Verdict: " + (pack.FirstRealMarketSessionCourtVerdict ?? "none")
            });
        }

        private static string BuildFirstRealMarketSessionReport(RebuiltTrustStatus rebuiltTrustStatus, ValidationSummary validationSummary)
        {
            rebuiltTrustStatus = rebuiltTrustStatus ?? new RebuiltTrustStatus();
            var baseline = rebuiltTrustStatus.FirstRealMarketSessionBaseline ?? new FirstRealMarketSessionBaselinePack();
            var opportunities = rebuiltTrustStatus.SessionOpportunitySystem ?? new SessionOpportunitySystemPack();
            var lifecycle = rebuiltTrustStatus.SessionOrderLifecycle ?? new SessionOrderLifecyclePack();
            var governor = rebuiltTrustStatus.SessionExecutionGovernor ?? new SessionExecutionGovernorPack();
            var economics = rebuiltTrustStatus.SessionEconomicsSystem ?? new SessionEconomicsSystemPack();
            var moneyTruth = rebuiltTrustStatus.SessionMoneyTruthSystem ?? new SessionMoneyTruthPack();
            var telegram = rebuiltTrustStatus.SessionTelegramOperations ?? new SessionTelegramOperationsPack();
            var operatorOps = rebuiltTrustStatus.SessionOperatorOperations ?? new SessionOperatorOperationsPack();
            var parity = rebuiltTrustStatus.SessionParity ?? new SessionParityPack();
            var recovery = rebuiltTrustStatus.SessionInterruptionRecovery ?? new SessionInterruptionRecoveryPack();
            var contradiction = rebuiltTrustStatus.SessionContradictionSystem ?? new SessionContradictionSystemPack();
            var closeout = rebuiltTrustStatus.SessionCloseoutSystem ?? new SessionCloseoutSystemPack();
            var court = rebuiltTrustStatus.FirstRealMarketSessionCourt ?? new FirstRealMarketSessionCourtPack();
            var goNoGo = rebuiltTrustStatus.PostFirstSessionGoNoGoGovernor ?? new PostFirstSessionGoNoGoGovernorPack();
            var freeze = rebuiltTrustStatus.FinalFirstRealSessionFreeze ?? new FinalFirstRealSessionFreezePack();

            return string.Join(Environment.NewLine, new[]
            {
                "## CURRENT BASELINE",
                "- Classification: " + (baseline.Classification ?? "none"),
                "- Prior lawful state: " + (baseline.PriorLawfulState ?? "none"),
                "- Prior next action: " + (baseline.PriorNextAction ?? "none"),
                "- Session frontier state: " + (baseline.SessionFrontierState ?? "none"),
                "- Exact blocker: " + (baseline.ExactBlocker ?? "none"),
                "- Proof refs: " + (baseline.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (baseline.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (baseline.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION OPPORTUNITY SYSTEM RESULT",
                "- Classification: " + (opportunities.Classification ?? "none"),
                "- Session state: " + (opportunities.SessionState ?? "none"),
                "- First / best opportunity state: " + (opportunities.FirstOpportunityState ?? "none") + " / " + (opportunities.BestOpportunityState ?? "none"),
                "- Denied / admitted counts: " + (opportunities.DeniedOpportunityCount ?? "none") + " / " + (opportunities.AdmittedOpportunityCount ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(opportunities.ExactBlocker) ? "none" : opportunities.ExactBlocker),
                "- Proof refs: " + (opportunities.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (opportunities.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (opportunities.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION ORDER LIFECYCLE RESULT",
                "- Classification: " + (lifecycle.Classification ?? "none"),
                "- Session order state: " + (lifecycle.SessionOrderState ?? "none"),
                "- First lifecycle outcome: " + (lifecycle.FirstOrderLifecycleOutcome ?? "none"),
                "- Reject / timeout / cancel / partial / full: " + (lifecycle.RejectCount ?? "none") + " / " + (lifecycle.TimeoutCount ?? "none") + " / " + (lifecycle.CancelCount ?? "none") + " / " + (lifecycle.PartialFillCount ?? "none") + " / " + (lifecycle.FullFillCount ?? "none"),
                "- No fake order law: " + (lifecycle.NoFakeOrderLaw ?? "none"),
                "- Proof refs: " + (lifecycle.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (lifecycle.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (lifecycle.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION EXECUTION GOVERNOR RESULT",
                "- Classification: " + (governor.Classification ?? "none"),
                "- Governor state: " + (governor.GovernorState ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(governor.ExactBlocker) ? "none" : governor.ExactBlocker),
                "- Proof refs: " + (governor.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (governor.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (governor.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION ECONOMICS SYSTEM RESULT",
                "- Classification: " + (economics.Classification ?? "none"),
                "- Session economics state: " + (economics.SessionEconomicsState ?? "none"),
                "- Opportunity / reject / no-fill / full-fill economics: " + (economics.OpportunityCost ?? "none") + " / " + (economics.RejectCost ?? "none") + " / " + (economics.NoFillEconomics ?? "none") + " / " + (economics.FullFillEconomics ?? "none"),
                "- Proof refs: " + (economics.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (economics.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (economics.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION MONEY TRUTH RESULT",
                "- Classification: " + (moneyTruth.Classification ?? "none"),
                "- Session money truth state: " + (moneyTruth.SessionMoneyTruthState ?? "none"),
                "- Certification state: " + (moneyTruth.CertificationState ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(moneyTruth.ExactBlocker) ? "none" : moneyTruth.ExactBlocker),
                "- Proof refs: " + (moneyTruth.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (moneyTruth.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (moneyTruth.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION TELEGRAM OPERATIONS RESULT",
                "- Classification: " + (telegram.Classification ?? "none"),
                "- Session open / first opportunity / first order / first reject / closeout: " + (telegram.SessionOpenPublished ?? "none") + " / " + (telegram.FirstOpportunityPublished ?? "none") + " / " + (telegram.FirstOrderPublished ?? "none") + " / " + (telegram.FirstRejectPublished ?? "none") + " / " + (telegram.SessionCloseoutPublished ?? "none"),
                "- Compact surface: " + (telegram.CompactSurface ?? "none"),
                "- Deep surface: " + (telegram.DeepSurface ?? "none"),
                "- Proof refs: " + (telegram.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (telegram.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (telegram.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION OPERATOR OPERATIONS RESULT",
                "- Classification: " + (operatorOps.Classification ?? "none"),
                "- Session / blocker / lifecycle / economics / money mirrored: " + (operatorOps.SessionStateMirrored ?? "none") + " / " + (operatorOps.BlockerMirrored ?? "none") + " / " + (operatorOps.LifecycleMirrored ?? "none") + " / " + (operatorOps.EconomicsMirrored ?? "none") + " / " + (operatorOps.MoneyTruthMirrored ?? "none"),
                "- Compact surface: " + (operatorOps.CompactSurface ?? "none"),
                "- Deep surface: " + (operatorOps.DeepSurface ?? "none"),
                "- Proof refs: " + (operatorOps.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (operatorOps.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (operatorOps.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION PARITY RESULT",
                "- Classification: " + (parity.Classification ?? "none"),
                "- Parity state: " + (parity.ParityState ?? "none"),
                "- Machine / proof / operator / telegram: " + (parity.MachineTruthRecorded ?? "none") + " / " + (parity.ProofTruthStored ?? "none") + " / " + (parity.OperatorTruthShowed ?? "none") + " / " + (parity.TelegramTruthShowed ?? "none"),
                "- Certification effect: " + (parity.CertificationEffect ?? "none"),
                "- Proof refs: " + (parity.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (parity.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (parity.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION INTERRUPTION / RECOVERY RESULT",
                "- Classification: " + (recovery.Classification ?? "none"),
                "- Interruption count: " + (recovery.InterruptionCount ?? "none"),
                "- Last interruption reason: " + (recovery.LastInterruptionReason ?? "none"),
                "- Same-lineage / new-lineage: " + (recovery.SameLineageLegality ?? "none") + " / " + (recovery.NewLineageRequirement ?? "none"),
                "- Continuity preserved / lost: " + (recovery.ContinuityPreserved ?? "none") + " / " + (recovery.ContinuityLost ?? "none"),
                "- Proof refs: " + (recovery.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (recovery.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (recovery.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION CONTRADICTION SYSTEM RESULT",
                "- Classification: " + (contradiction.Classification ?? "none"),
                "- Contradiction state: " + (contradiction.ContradictionState ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(contradiction.ExactBlocker) ? "none" : contradiction.ExactBlocker),
                "- Proof refs: " + (contradiction.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (contradiction.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (contradiction.NextActionConsequence ?? "none"),
                string.Empty,
                "## SESSION CLOSEOUT SYSTEM RESULT",
                "- Classification: " + (closeout.Classification ?? "none"),
                "- Go/no-go recommendation: " + (closeout.GoNoGoRecommendation ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(closeout.ExactBlocker) ? "none" : closeout.ExactBlocker),
                "- Proof refs: " + (closeout.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (closeout.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (closeout.NextActionConsequence ?? "none"),
                string.Empty,
                "## FIRST REAL MARKET SESSION COURT RESULT",
                "- Classification: " + (court.Classification ?? "none"),
                "- Court outcome: " + (court.CourtOutcome ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(court.ExactBlocker) ? "none" : court.ExactBlocker),
                "- Proof refs: " + (court.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (court.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (court.NextActionConsequence ?? "none"),
                string.Empty,
                "## POST-FIRST-SESSION GO / NO-GO GOVERNOR RESULT",
                "- Classification: " + (goNoGo.Classification ?? "none"),
                "- Go/no-go verdict: " + (goNoGo.GoNoGoVerdict ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(goNoGo.ExactBlocker) ? "none" : goNoGo.ExactBlocker),
                "- Proof refs: " + (goNoGo.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (goNoGo.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (goNoGo.NextActionConsequence ?? "none"),
                string.Empty,
                "## FINAL FIRST REAL SESSION FREEZE RESULT",
                "- Classification: " + (freeze.Classification ?? "none"),
                "- Lawful state: " + (freeze.LawfulState ?? "none"),
                "- Next action: " + (freeze.NextAction ?? "none"),
                "- Exact blocker: " + (string.IsNullOrWhiteSpace(freeze.ExactBlocker) ? "none" : freeze.ExactBlocker),
                "- Session certification state: " + (freeze.SessionCertificationState ?? "none"),
                "- Proof refs: " + (freeze.ProofRefs ?? "none"),
                "- Files/classes/surfaces: " + (freeze.FilesAndSurfaces ?? "none"),
                "- Next-action consequence: " + (freeze.NextActionConsequence ?? "none"),
                string.Empty,
                "## CURRENT LAWFUL STATE",
                "- Value: " + (freeze.LawfulState ?? "none"),
                "- Summary: " + (freeze.FinalFirstRealSessionFreezeVerdict ?? "none"),
                string.Empty,
                "## NEXT ACTION",
                "- Value: " + (freeze.NextAction ?? "none"),
                "- Summary: " + (goNoGo.PostFirstSessionGoNoGoVerdict ?? freeze.NextActionConsequence ?? "none"),
                string.Empty,
                "## VERDICT",
                "- Value: " + (court.FirstRealMarketSessionCourtVerdict ?? freeze.FinalFirstRealSessionFreezeVerdict ?? "none")
            });
        }

        private static string BuildMonetizationReport(MonetizationStatus monetizationStatus)
        {
            if (monetizationStatus == null)
            {
                return "# Current Monetization" + Environment.NewLine + string.Empty + Environment.NewLine + "- Status: NO_MONETIZATION_STATUS_AVAILABLE";
            }

            var om = monetizationStatus.OwnerMonetization ?? new OwnerMonetizationPack();
            var pnl = monetizationStatus.LivePnl ?? new LivePnlPack();
            var eq = monetizationStatus.ExecutionQuality ?? new ExecutionQualityPack();
            var od = monetizationStatus.OwnerDecay ?? new OwnerDecayPack();
            var dc = monetizationStatus.DamageContainment ?? new DamageContainmentPack();
            var ep = monetizationStatus.ExploitationPacing ?? new ExploitationPacingPack();
            var me = monetizationStatus.MoneyEngine ?? new MoneyEnginePack();

            return string.Join(Environment.NewLine, new[]
            {
                "# Current Monetization",
                string.Empty,
                "## OWNER MONETIZATION STATE",
                "- Classification: " + om.Classification,
                "- Mode: " + om.MonetizationMode,
                "- Mode reason: " + (om.ModeReason ?? "none"),
                "- Owner present: " + om.OwnerPresent,
                "- Capital admitted: " + om.CapitalAdmitted,
                "- Exploit active: " + om.ExploitActive,
                "- Hold active: " + om.HoldActive,
                "- Throttle active: " + om.ThrottleActive,
                "- Deny active: " + om.DenyActive,
                "- Freeze/resume state: " + (om.FreezeResumeState ?? "none"),
                "- Constraints: " + (om.Constraints.Count == 0 ? "none" : string.Join(" | ", om.Constraints)),
                string.Empty,
                "## LIVE PNL TRUTH",
                "- Classification: " + pnl.Classification,
                "- PnL truth verdict: " + (pnl.PnlTruthVerdict ?? "none"),
                "- Realized PnL: " + pnl.RealizedPnl.ToString("0.0000"),
                "- Session PnL: " + pnl.SessionPnl.ToString("0.0000"),
                "- Day PnL: " + pnl.DayPnl.ToString("0.0000"),
                "- Rolling PnL: " + pnl.RollingPnl.ToString("0.0000"),
                "- Exposure-adjusted PnL: " + pnl.ExposureAdjustedPnl.ToString("0.0000"),
                "- Expectancy basis: " + pnl.ExpectancyBasis.ToString("0.0000"),
                "- Profit factor basis: " + pnl.ProfitFactorBasis.ToString("0.0000"),
                "- Trade count basis: " + pnl.TradeCountBasis,
                "- Live trades active: " + pnl.LiveTradesActive,
                "- PnL positive: " + pnl.PnlPositive,
                "- Constraints: " + (pnl.Constraints.Count == 0 ? "none" : string.Join(" | ", pnl.Constraints)),
                string.Empty,
                "## EXECUTION QUALITY",
                "- Classification: " + eq.Classification,
                "- Execution quality verdict: " + (eq.ExecutionQualityVerdict ?? "none"),
                "- Fill quality score: " + eq.FillQualityScore.ToString("0.0000"),
                "- Slippage basis: " + eq.SlippageBasis.ToString("0.0000"),
                "- Realism score: " + eq.RealismScore.ToString("0.0000"),
                "- Route health: " + (eq.RouteHealthVerdict ?? "none"),
                "- Execution supporting monetization: " + eq.ExecutionSupportingMonetization,
                "- Constraints: " + (eq.Constraints.Count == 0 ? "none" : string.Join(" | ", eq.Constraints)),
                string.Empty,
                "## OWNER DECAY DETECTION",
                "- Classification: " + od.Classification,
                "- Decay verdict: " + (od.DecayVerdict ?? "none"),
                "- Expectancy drift: " + od.ExpectancyDrift.ToString("0.0000"),
                "- Confidence drift: " + od.ConfidenceDrift.ToString("0.0000"),
                "- Fragility drift: " + od.FragilityDrift.ToString("0.0000"),
                "- Owner decaying: " + od.OwnerDecaying,
                "- Decay action: " + (od.DecayAction ?? "none"),
                "- Constraints: " + (od.Constraints.Count == 0 ? "none" : string.Join(" | ", od.Constraints)),
                string.Empty,
                "## DAMAGE CONTAINMENT",
                "- Classification: " + dc.Classification,
                "- Drawdown state: " + (dc.DrawdownState ?? "none"),
                "- Local drawdown: " + dc.LocalDrawdown.ToString("0.0000"),
                "- Rolling drawdown: " + dc.RollingDrawdown.ToString("0.0000"),
                "- Throttle triggered: " + dc.ThrottleTriggered,
                "- Deny triggered: " + dc.DenyTriggered,
                "- Stop law active: " + dc.StopLawActive,
                "- Recovery condition met: " + dc.RecoveryConditionMet,
                "- Damage containment verdict: " + (dc.DamageContainmentVerdict ?? "none"),
                "- Constraints: " + (dc.Constraints.Count == 0 ? "none" : string.Join(" | ", dc.Constraints)),
                string.Empty,
                "## EXPLOITATION PACING",
                "- Classification: " + ep.Classification,
                "- Pacing mode: " + (ep.PacingMode ?? "none"),
                "- Pacing verdict: " + (ep.PacingVerdict ?? "none"),
                "- Effective pacing multiplier: " + ep.EffectivePacingMultiplier.ToString("0.0000"),
                "- Aggression cap: " + ep.AggressionCap.ToString("0.0000"),
                "- Pacing correct: " + ep.PacingCorrect,
                "- Constraints: " + (ep.Constraints.Count == 0 ? "none" : string.Join(" | ", ep.Constraints)),
                string.Empty,
                "## MONEY ENGINE VERDICT",
                "- Classification: " + me.Classification,
                "- Money engine verdict: " + (me.MoneyEngineVerdict ?? "none"),
                "- Lawful state: " + (me.LawfulState ?? "none"),
                "- Next action: " + (me.NextAction ?? "none"),
                "- Monetization mode: " + (me.MonetizationMode ?? "none"),
                "- Truly printing: " + me.TrulyPrinting,
                "- Owner healthy: " + me.OwnerHealthy,
                "- Execution healthy: " + me.ExecutionHealthy,
                "- Damage controlled: " + me.DamageControlled,
                "- Summary: " + (me.Summary ?? "none"),
                "- Constraints: " + (me.Constraints.Count == 0 ? "none" : string.Join(" | ", me.Constraints)),
                string.Empty,
                "## FINAL MONETIZATION VERDICT",
                "- Final classification: " + monetizationStatus.FinalClassification,
                "- Monetization mode: " + monetizationStatus.MonetizationMode,
                "- Machine verdict: " + monetizationStatus.MachineVerdict,
                "- Next action: " + monetizationStatus.NextAction,
                "- Lawful state: " + monetizationStatus.LawfulState,
                "- Last refresh UTC: " + monetizationStatus.LastRefreshUtc
            });
        }

        private static string BuildRebuiltAuditReport(RebuiltTrustStatus rebuiltTrustStatus, SurfaceState lawfulState, SurfaceState nextAction, OwnerVerdict ownerVerdict, CapitalVerdict capitalVerdict, ValidationSummary validationSummary)
        {
            rebuiltTrustStatus = rebuiltTrustStatus ?? new RebuiltTrustStatus();
            var liveMoneyPrinter = rebuiltTrustStatus.LiveMoneyPrinterFinality ?? new LiveMoneyPrinterFinalityPack();
            var executionBaseline = rebuiltTrustStatus.ExecutionBaseline ?? new ExecutionBaselinePack();
            var scmCutover = rebuiltTrustStatus.ScmCutover ?? new ScmCutoverPack();
            var liveBodyConvergence = rebuiltTrustStatus.LiveBodyConvergence ?? new LiveBodyConvergencePack();
            var binanceTestnetExecution = rebuiltTrustStatus.BinanceTestnetExecution ?? new BinanceTestnetExecutionPack();
            var telegramDeliveryReal = rebuiltTrustStatus.TelegramDeliveryReal ?? new TelegramDeliveryRealPack();
            var externalOwnerMonetization = rebuiltTrustStatus.ExternalOwnerMonetization ?? new ExternalOwnerMonetizationPack();
            var totalSystemAscension = rebuiltTrustStatus.TotalSystemAscension ?? new TotalSystemAscensionPack();
            var finalEndToEnd = rebuiltTrustStatus.FinalEndToEnd ?? new FinalEndToEndPack();
            var finalMasterTruth = rebuiltTrustStatus.FinalMasterTruth ?? new FinalMasterTruthPack();

            var totalSystem = rebuiltTrustStatus.TotalSystem ?? new TotalSystemPack();
            var postDeletionTrust = rebuiltTrustStatus.PostDeletionTrust;
            var externalSecretFinal = rebuiltTrustStatus.ExternalSecretFinal ?? new ExternalSecretFinalPack();
            var postTestnetTruth = rebuiltTrustStatus.PostTestnetTruth ?? new PostTestnetTruthPack();
            var portfolioAscension = rebuiltTrustStatus.PortfolioAscension ?? new PortfolioAscensionPack();
            var secondOwnerMultiEdgeFinal = rebuiltTrustStatus.SecondOwnerMultiEdgeFinal ?? new SecondOwnerMultiEdgeFinalPack();
            var foreverLawMax = rebuiltTrustStatus.ForeverLawMax ?? new ForeverLawMaxPack();

            var effectiveLawfulState = !string.IsNullOrWhiteSpace(finalEndToEnd.LawfulState) && !string.Equals(finalEndToEnd.LawfulState, "none", StringComparison.OrdinalIgnoreCase) ? finalEndToEnd.LawfulState
                : !string.IsNullOrWhiteSpace(finalMasterTruth.LawfulState) && !string.Equals(finalMasterTruth.LawfulState, "none", StringComparison.OrdinalIgnoreCase) ? finalMasterTruth.LawfulState
                : !string.IsNullOrWhiteSpace(totalSystem.LawfulState) ? totalSystem.LawfulState
                : !string.IsNullOrWhiteSpace(liveMoneyPrinter.LawfulState) ? liveMoneyPrinter.LawfulState
                : lawfulState.Value;
            var effectiveNextAction = !string.IsNullOrWhiteSpace(finalEndToEnd.NextAction) && !string.Equals(finalEndToEnd.NextAction, "none", StringComparison.OrdinalIgnoreCase) ? finalEndToEnd.NextAction
                : !string.IsNullOrWhiteSpace(finalMasterTruth.NextAction) && !string.Equals(finalMasterTruth.NextAction, "none", StringComparison.OrdinalIgnoreCase) ? finalMasterTruth.NextAction
                : !string.IsNullOrWhiteSpace(totalSystem.NextAction) ? totalSystem.NextAction
                : !string.IsNullOrWhiteSpace(liveMoneyPrinter.NextAction) ? liveMoneyPrinter.NextAction
                : nextAction.Value;
            var effectiveVerdict = !string.IsNullOrWhiteSpace(finalEndToEnd.Verdict) && !string.Equals(finalEndToEnd.Verdict, "none", StringComparison.OrdinalIgnoreCase) ? finalEndToEnd.Verdict
                : !string.IsNullOrWhiteSpace(finalMasterTruth.Verdict) && !string.Equals(finalMasterTruth.Verdict, "none", StringComparison.OrdinalIgnoreCase) ? finalMasterTruth.Verdict
                : !string.IsNullOrWhiteSpace(totalSystem.TotalVerdict) ? totalSystem.TotalVerdict
                : !string.IsNullOrWhiteSpace(liveMoneyPrinter.TwentyFourSevenVerdict) ? liveMoneyPrinter.TwentyFourSevenVerdict
                : postDeletionTrust == null ? "none" : postDeletionTrust.Verdict;

            return string.Join(Environment.NewLine, new[]
            {
                "## CURRENT BASELINE",
                "- Classification: " + rebuiltTrustStatus.ExecutionBaselineClassification,
                "- Current lawful state: " + (executionBaseline.LawfulState ?? lawfulState.Value),
                "- Current machine verdict: " + (executionBaseline.MachineVerdict ?? "none"),
                "- Current next action: " + (executionBaseline.NextAction ?? nextAction.Value),
                "- Service topology state: " + (executionBaseline.ServiceTopologyState ?? "none"),
                "- Publish/live state: " + (executionBaseline.PublishLiveState ?? "none"),
                "- Binance readiness: " + (executionBaseline.BinanceReadiness ?? "none"),
                "- Telegram readiness: " + (executionBaseline.TelegramReadiness ?? "none"),
                "- Owner monetization state: " + (executionBaseline.OwnerMonetizationState ?? "none"),
                "- Failing seam inventory: " + JoinOrNone(executionBaseline.FailingSeamInventory),
                string.Empty,
                "## EXTERNAL SECRET RESULT",
                "- Classification: " + rebuiltTrustStatus.ExternalSecretFinalClassification,
                "- External vault path: " + (externalSecretFinal.ExternalVaultPath ?? "none"),
                "- Secret presence map: " + JoinOrNone(externalSecretFinal.SecretPresenceMap),
                "- Schema validity: " + (externalSecretFinal.SchemaValidity ?? "none"),
                "- No-leak proof: " + (externalSecretFinal.NoLeakProof ?? "none"),
                "- Workspace safety proof: " + (externalSecretFinal.WorkspaceSafetyProof ?? "none"),
                "- Env var law: " + (externalSecretFinal.EnvVarLaw ?? "none"),
                "- Template/value separation: " + (externalSecretFinal.TemplateValueSeparation ?? "none"),
                "- Real secret populated: " + externalSecretFinal.RealSecretPopulated,
                "- Verdict: " + (externalSecretFinal.Verdict ?? "none"),
                "- Exact blocker: " + (externalSecretFinal.ExactBlocker ?? "none"),
                string.Empty,
                "## SCM CUTOVER RESULT",
                "- Classification: " + rebuiltTrustStatus.ScmCutoverClassification,
                "- Elevation path: " + (scmCutover.ElevationPath ?? "none"),
                "- Stop sequence: " + (scmCutover.StopSequence ?? "none"),
                "- Start sequence: " + (scmCutover.StartSequence ?? "none"),
                "- Service names: " + JoinOrNone(scmCutover.ServiceNames),
                "- Proof status: " + (scmCutover.ProofStatus ?? "none"),
                "- No stale process survival: " + scmCutover.NoStaleProcessSurvival,
                "- Cutover verdict: " + (scmCutover.CutoverVerdict ?? "none"),
                "- Exact blocker: " + (scmCutover.ExactBlocker ?? "none"),
                "- Constraints: " + JoinOrNone(scmCutover.Constraints),
                string.Empty,
                "## LIVE BODY RESULT",
                "- Classification: " + rebuiltTrustStatus.LiveBodyConvergenceClassification,
                "- Source release identity: " + (liveBodyConvergence.SourceReleaseIdentity ?? "none"),
                "- Publish/current identity: " + (liveBodyConvergence.PublishCurrentIdentity ?? "none"),
                "- Live payload identity: " + (liveBodyConvergence.LivePayloadIdentity ?? "none"),
                "- Convergence proof: " + (liveBodyConvergence.ConvergenceProof ?? "none"),
                "- Post-cutover body proof: " + (liveBodyConvergence.PostCutoverBodyProof ?? "none"),
                "- Convergence verdict: " + (liveBodyConvergence.ConvergenceVerdict ?? "none"),
                string.Empty,
                "## BINANCE TESTNET RESULT",
                "- Classification: " + rebuiltTrustStatus.BinanceTestnetExecutionClassification,
                "- Credential status: " + (binanceTestnetExecution.CredentialStatus ?? "none"),
                "- Routing status: " + (binanceTestnetExecution.RoutingStatus ?? "none"),
                "- Connectivity result: " + (binanceTestnetExecution.ConnectivityResult ?? "none"),
                "- First execution result: " + (binanceTestnetExecution.FirstExecutionResult ?? "none"),
                "- Response capture: " + (binanceTestnetExecution.ResponseCapture ?? "none"),
                "- Proof capture: " + (binanceTestnetExecution.ProofCapture ?? "none"),
                "- Execution verdict: " + (binanceTestnetExecution.ExecutionVerdict ?? "none"),
                "- Exact blocker: " + (binanceTestnetExecution.ExactBlocker ?? "none"),
                string.Empty,
                "## TELEGRAM RESULT",
                "- Classification: " + rebuiltTrustStatus.TelegramDeliveryRealClassification,
                "- Bot file status: " + (telegramDeliveryReal.BotFileStatus ?? "none"),
                "- Schema status: " + (telegramDeliveryReal.SchemaStatus ?? "none"),
                "- Token status: " + (telegramDeliveryReal.TokenStatus ?? "none"),
                "- Chat-id status: " + (telegramDeliveryReal.ChatIdStatus ?? "none"),
                "- Send enabled: " + (telegramDeliveryReal.SendEnabled ?? "none"),
                "- Delivery proof: " + (telegramDeliveryReal.DeliveryProof ?? "none"),
                "- No-leak formatting: " + (telegramDeliveryReal.NoLeakFormatting ?? "none"),
                "- Delivery verdict: " + (telegramDeliveryReal.DeliveryVerdict ?? "none"),
                "- Exact blocker: " + (telegramDeliveryReal.ExactBlocker ?? "none"),
                string.Empty,
                "## EXTERNAL OWNER MONETIZATION RESULT",
                "- Classification: " + rebuiltTrustStatus.ExternalOwnerMonetizationClassification,
                "- Exact owner: " + (externalOwnerMonetization.ExactOwner ?? "none"),
                "- Monetization mode: " + (externalOwnerMonetization.MonetizationMode ?? "none"),
                "- External tradability status: " + (externalOwnerMonetization.ExternalTradabilityStatus ?? "none"),
                "- External trade proof: " + (externalOwnerMonetization.ExternalTradeProof ?? "none"),
                "- External PnL initialized: " + externalOwnerMonetization.ExternalPnLInitialized,
                "- Damage containment status: " + (externalOwnerMonetization.DamageContainmentStatus ?? "none"),
                "- Pacing status: " + (externalOwnerMonetization.PacingStatus ?? "none"),
                "- Monetization verdict: " + (externalOwnerMonetization.MonetizationVerdict ?? "none"),
                "- Exact blocker: " + (externalOwnerMonetization.ExactBlocker ?? "none"),
                string.Empty,
                "## POST-TESTNET TRUTH RESULT",
                "- Classification: " + rebuiltTrustStatus.PostTestnetTruthClassification,
                "- Machine verdict: " + (postTestnetTruth.MachineVerdict ?? "none"),
                "- Next action: " + (postTestnetTruth.NextAction ?? "none"),
                "- Monetization truth: " + (postTestnetTruth.MonetizationTruth ?? "none"),
                "- External readiness truth: " + (postTestnetTruth.ExternalReadinessTruth ?? "none"),
                "- Audit truth: " + (postTestnetTruth.AuditTruth ?? "none"),
                "- User-facing coherence: " + (postTestnetTruth.UserFacingCoherence ?? "none"),
                "- All surfaces agree: " + postTestnetTruth.AllSurfacesAgree,
                "- Authoritative action: " + (postTestnetTruth.AuthoritativeAction ?? "none"),
                "- Authoritative verdict: " + (postTestnetTruth.AuthoritativeVerdict ?? "none"),
                string.Empty,
                "## PORTFOLIO ASCENSION RESULT",
                "- Classification: " + rebuiltTrustStatus.PortfolioAscensionClassification,
                "- Concentration state: " + (portfolioAscension.ConcentrationState ?? "none"),
                "- Diversification state: " + (portfolioAscension.DiversificationState ?? "none"),
                "- Edge independence: " + (portfolioAscension.EdgeIndependence ?? "none"),
                "- Capital allocation law: " + (portfolioAscension.CapitalAllocationLaw ?? "none"),
                "- Owner coexistence law: " + (portfolioAscension.OwnerCoexistenceLaw ?? "none"),
                "- Ready for second owner: " + portfolioAscension.ReadyForSecondOwner,
                "- Portfolio law: " + (portfolioAscension.PortfolioLaw ?? "none"),
                "- Verdict: " + (portfolioAscension.Verdict ?? "none"),
                "- Exact blocker: " + (portfolioAscension.ExactBlocker ?? "none"),
                string.Empty,
                "## SECOND-OWNER / MULTI-EDGE RESULT",
                "- Classification: " + rebuiltTrustStatus.SecondOwnerMultiEdgeFinalClassification,
                "- Successor shortlist: " + JoinOrNone(secondOwnerMultiEdgeFinal.SuccessorShortlist),
                "- Second owner admitted: " + secondOwnerMultiEdgeFinal.SecondOwnerAdmitted,
                "- Multi-edge legal: " + secondOwnerMultiEdgeFinal.MultiEdgeLegal,
                "- Fake empire rejected: " + secondOwnerMultiEdgeFinal.FakeEmpireRejected,
                "- Portfolio utility law: " + (secondOwnerMultiEdgeFinal.PortfolioUtilityLaw ?? "none"),
                "- Exact blocker: " + (secondOwnerMultiEdgeFinal.ExactBlocker ?? "none"),
                "- Verdict: " + (secondOwnerMultiEdgeFinal.Verdict ?? "none"),
                string.Empty,
                "## FOREVER-LAW RESULT",
                "- Classification: " + rebuiltTrustStatus.ForeverLawMaxClassification,
                "- Stale regressions rejected: " + JoinOrNone(foreverLawMax.StaleRegressions),
                "- Stale rejected: " + foreverLawMax.StaleRejected,
                "- Stale service rejected: " + foreverLawMax.StaleServiceRejected,
                "- Stale external readiness rejected: " + foreverLawMax.StaleExternalReadinessRejected,
                "- Stale next action rejected: " + foreverLawMax.StaleNextActionRejected,
                "- Stale summary rejected: " + foreverLawMax.StaleSummaryRejected,
                "- Verdict: " + (foreverLawMax.Verdict ?? "none"),
                string.Empty,
                "## FINAL TRUTH RESULT",
                "- Final end-to-end classification: " + rebuiltTrustStatus.FinalEndToEndClassification,
                "- Final end-to-end fully maxed count: " + finalEndToEnd.FullyMaxedCount + " / " + finalEndToEnd.TotalPhases,
                "- Final end-to-end verdict: " + (finalEndToEnd.Verdict ?? "none"),
                "- Final master truth classification: " + rebuiltTrustStatus.FinalMasterTruthClassification,
                "- Live money-printer classification: " + rebuiltTrustStatus.LiveMoneyPrinterClassification,
                string.Empty,
                "## BROAD VALIDATION RESULT",
                "- Result: " + rebuiltTrustStatus.BroadValidationResult,
                "- Validation summary: " + FormatValidationSummary(validationSummary),
                string.Empty,
                "## CURRENT LAWFUL STATE",
                "- Value: " + effectiveLawfulState,
                "- Summary: " + (finalEndToEnd.Verdict ?? finalMasterTruth.Verdict ?? totalSystem.SealSummary ?? liveMoneyPrinter.Summary ?? lawfulState.Summary),
                string.Empty,
                "## NEXT ACTION",
                "- Value: " + effectiveNextAction,
                "- Summary: " + BuildTrustNextActionSummary(effectiveNextAction, nextAction),
                string.Empty,
                "## VERDICT",
                "- Value: " + effectiveVerdict
            });
        }



        private static FinalRebuildClosurePack BuildFinalClosure(RebuiltTrustStatus rebuiltTrustStatus, SurfaceState lawfulState, SurfaceState nextAction)
        {
            rebuiltTrustStatus = rebuiltTrustStatus ?? new RebuiltTrustStatus();
            var pack = rebuiltTrustStatus.FinalClosure ?? new FinalRebuildClosurePack();
            var trust = rebuiltTrustStatus.PostDeletionTrust ?? new PostDeletionTrustPack();
            var liveMoneyPrinter = rebuiltTrustStatus.LiveMoneyPrinterFinality ?? new LiveMoneyPrinterFinalityPack();
            pack.LawfulState = lawfulState == null ? null : lawfulState.Value;
            pack.NextAction = !string.IsNullOrWhiteSpace(liveMoneyPrinter.NextAction)
                ? liveMoneyPrinter.NextAction
                : string.IsNullOrWhiteSpace(trust.NextAction)
                    ? nextAction == null ? null : nextAction.Value
                    : trust.NextAction;
            pack.FinalTrustVerdict = trust.Verdict;
            pack.BusinessState = trust.BusinessState;
            pack.SourcePublishConvergenceResult = rebuiltTrustStatus.SourcePublishParityClassification;
            pack.LiveBinaryConvergenceResult = rebuiltTrustStatus.LiveBinaryParityClassification;
            pack.PublishPipelineResult = rebuiltTrustStatus.PublishPipelineClassification;
            pack.CommandCompletenessResult = rebuiltTrustStatus.CommandCompletenessClassification;
            pack.AgreementSurfaces.Clear();
            pack.Constraints.Clear();

            if (IsSourcePublishParityClosed(rebuiltTrustStatus.SourcePublishParity))
            {
                pack.AgreementSurfaces.Add("source-release == canonical publish/current");
            }
            else
            {
                pack.Constraints.Add("source-release and canonical publish/current still drift");
            }

            if (IsLiveBinaryParityClosed(rebuiltTrustStatus.LiveBinaryParity))
            {
                pack.AgreementSurfaces.Add("live services == canonical publish/current");
            }
            else
            {
                pack.Constraints.Add("live services do not fully converge to canonical publish/current");
            }

            if (IsPublishPipelineClosed(rebuiltTrustStatus.PublishPipeline))
            {
                pack.AgreementSurfaces.Add("publish pipeline obeys staged no-partial-cutover law");
            }
            else
            {
                pack.Constraints.Add("publish pipeline closure is still constrained");
            }

            if (rebuiltTrustStatus.CommandCompleteness != null && rebuiltTrustStatus.CommandCompleteness.MissingCommands.Count == 0)
            {
                pack.AgreementSurfaces.Add("adult control-plane command set is complete");
            }
            else
            {
                pack.Constraints.Add("adult control-plane command set is still incomplete");
            }

            if (nextAction != null && string.Equals(pack.NextAction, nextAction.Value, StringComparison.OrdinalIgnoreCase))
            {
                pack.AgreementSurfaces.Add("machine next action == one-body live next action");
            }
            else
            {
                pack.Constraints.Add("machine next action and one-body live next action do not yet align");
            }

            pack.SurfacesAgree = pack.Constraints.Count == 0;
            if (pack.SurfacesAgree)
            {
                pack.Classification = "FINAL_COHERENCE_FULLY_MAXED";
            }
            else if (pack.AgreementSurfaces.Count >= 3)
            {
                pack.Classification = "FINAL_COHERENCE_STRONGER";
            }
            else
            {
                pack.Classification = "FINAL_COHERENCE_BLOCKED_BY_ONE_EXACT_OWNER";
            }

            return pack;
        }

        private static string BuildDominationReport(DominationStatus dominationStatus, SurfaceState lawfulState, SurfaceState nextAction, string machineVerdict, OwnerVerdict ownerVerdict, CapitalVerdict capitalVerdict, ValidationSummary validationSummary)
        {
            dominationStatus = dominationStatus ?? new DominationStatus();
            ownerVerdict = ownerVerdict ?? new OwnerVerdict();
            var ownerSurfaceMoney = dominationStatus.OwnerSurfaceMoney ?? new OwnerSurfaceMoneyPack();
            var successorFactory = dominationStatus.SuccessorFactoryIndustrialization ?? new SuccessorFactoryIndustrializationPack();
            var secondOwnerCourt = dominationStatus.SecondOwnerCourt ?? new SecondOwnerCourtPack();
            secondOwnerCourt.Candidates = secondOwnerCourt.Candidates ?? new List<Apex.Contracts.SecondOwnerCandidateVerdict>();
            secondOwnerCourt.AdmittedCandidates = secondOwnerCourt.AdmittedCandidates ?? new List<string>();
            secondOwnerCourt.KeptCandidates = secondOwnerCourt.KeptCandidates ?? new List<string>();
            secondOwnerCourt.KilledCandidates = secondOwnerCourt.KilledCandidates ?? new List<string>();
            var multiEdgeLegality = dominationStatus.MultiEdgeLegality ?? new MultiEdgeLegalityContract();
            var hardSingleOwner = dominationStatus.HardSingleOwnerLaw ?? new PermanentSingleOwnerLawPack();
            var finalStrategicCapital = dominationStatus.FinalStrategicCapital ?? new FinalStrategicCapitalPack();
            var antiZombie = dominationStatus.AntiZombie ?? new AntiZombieContinuityPack();
            var capitalStateMachine = dominationStatus.CapitalEmpireStateMachine ?? new CapitalEmpireStateMachinePack();
            var strategicState = dominationStatus.StrategicState;
            var capitalNextAction = strategicState == null || string.IsNullOrWhiteSpace(strategicState.NextAction)
                ? finalStrategicCapital.NextAction
                : strategicState.NextAction;
            var capitalLawfulState = strategicState == null || string.IsNullOrWhiteSpace(strategicState.LawfulState)
                ? finalStrategicCapital.LawfulState
                : strategicState.LawfulState;
            var capitalClassVerdict = strategicState == null || string.IsNullOrWhiteSpace(strategicState.Verdict)
                ? finalStrategicCapital.FinalCapitalVerdict
                : strategicState.Verdict;
            return string.Join(Environment.NewLine, new[]
            {
                "## CURRENT BASELINE",
                "- Classification: " + dominationStatus.BaselineClassification,
                "- Exact owner status: " + ownerVerdict.Status,
                "- Current exact owner: " + (string.IsNullOrWhiteSpace(ownerSurfaceMoney.ExactOwnerIdentity) ? "none" : ownerSurfaceMoney.ExactOwnerIdentity + " / " + ownerSurfaceMoney.OwnerSymbol),
                "- Current second-owner posture: " + (secondOwnerCourt.FinalSecondOwnerResult ?? secondOwnerCourt.Decision ?? "none"),
                "- Current multi-edge posture: " + (multiEdgeLegality.FinalDecision ?? multiEdgeLegality.LegalityStatus ?? "none"),
                "- Current factory maturity posture: " + successorFactory.MaturityVerdict,
                "- Current capital class: " + (dominationStatus.StrategicState == null ? "none" : dominationStatus.StrategicState.CurrentStrategicClass),
                string.Empty,
                "## SECOND-OWNER RESULT",
                "- Classification: " + dominationStatus.SecondOwnerClassification,
                "- Final second-owner result: " + (secondOwnerCourt.FinalSecondOwnerResult ?? "none"),
                "- Candidate shortlist: " + JoinOrNone(secondOwnerCourt.Candidates.Select(candidate => candidate.CandidateId + ":" + candidate.Verdict)),
                "- Admitted / kept / killed: " + secondOwnerCourt.AdmittedCandidates.Count + " / " + secondOwnerCourt.KeptCandidates.Count + " / " + secondOwnerCourt.KilledCandidates.Count,
                "- Primary candidate metrics: expectancy=" + secondOwnerCourt.CandidateExpectancy.ToString("0.000") + ", confidence=" + secondOwnerCourt.CandidateConfidence.ToString("0.000") + ", fragility=" + secondOwnerCourt.CandidateFragility.ToString("0.000") + ", realism=" + secondOwnerCourt.CandidateExecutionRealism.ToString("0.000") + ", capital relevance=" + secondOwnerCourt.CandidateCapitalRelevance.ToString("0.000") + ", diversification=" + secondOwnerCourt.CandidateDiversificationUtility.ToString("0.000") + ", breadth=" + secondOwnerCourt.CandidateBreadth.ToString("0.000"),
                "- Separation / concentration / diversification gain: " + secondOwnerCourt.SeparationFromCurrentOwner.ToString("0.000") + " / " + secondOwnerCourt.ConcentrationImpact.ToString("0.000") + " / " + secondOwnerCourt.DiversificationGain.ToString("0.000"),
                "- Reason map: " + JoinOrNone(secondOwnerCourt.ReasonMap),
                "- Blocking reasons: " + JoinOrNone(secondOwnerCourt.BlockingReasons),
                string.Empty,
                "## SUCCESSOR FACTORY RESULT",
                "- Classification: " + dominationStatus.SuccessorFactoryClassification,
                "- Cadence: " + successorFactory.SuccessorCadence,
                "- Family budget / novelty quota / buffer: " + successorFactory.FamilyBudget + " / " + successorFactory.NoveltyQuota + " / " + successorFactory.SuccessorBuffer,
                "- Behind-owner continuity: " + successorFactory.BehindOwnerGeneration,
                "- Capital awareness / anti-family / anti-zombie: " + successorFactory.CapitalAwarenessLaw + " / " + successorFactory.AntiFamilyComfortPressure + " / " + successorFactory.AntiZombiePressure,
                "- Remaining lawful successors: " + JoinOrNone(successorFactory.RemainingLawfulSuccessors),
                "- Maturity verdict: " + successorFactory.MaturityVerdict,
                "- Constraints: " + JoinOrNone(successorFactory.Constraints),
                string.Empty,
                "## ANTI-ZOMBIE RESULT",
                "- Classification: " + dominationStatus.AntiZombieClassification,
                "- Exact successors died: " + JoinOrNone(antiZombie.ActivePurges),
                "- Exact successors remain: " + JoinOrNone(antiZombie.RemainingLawfulSuccessors),
                "- Why they remain: " + JoinOrNone(antiZombie.RemainingLawfulReasons),
                "- Clone denial / queue purge / loser lineage: " + JoinOrNone(antiZombie.CloneDenial) + " / " + JoinOrNone(antiZombie.QueuePurge) + " / " + JoinOrNone(antiZombie.LoserLineagePenalty),
                string.Empty,
                "## MULTI-EDGE LEGALITY RESULT",
                "- Classification: " + dominationStatus.MultiEdgeLegalityClassification,
                "- Admitted-edge count: " + multiEdgeLegality.AdmittedEdgeCount,
                "- Ambiguity status: " + (multiEdgeLegality.AmbiguityStatus ?? "none"),
                "- Legality status: " + (multiEdgeLegality.LegalityStatus ?? "none"),
                "- Concentration / diversification / correlation: " + multiEdgeLegality.ConcentrationAnalysis + " / " + multiEdgeLegality.DiversificationAnalysis + " / " + multiEdgeLegality.CorrelationAnalysis,
                "- Empire readiness verdict: " + (multiEdgeLegality.EmpireReadinessVerdict ?? "none"),
                "- Reason map: " + JoinOrNone(multiEdgeLegality.ReasonMap),
                "- Constraints: " + JoinOrNone(multiEdgeLegality.Constraints),
                string.Empty,
                "## HARD SINGLE-OWNER RESULT",
                "- Classification: " + dominationStatus.HardSingleOwnerClassification,
                "- Permanent single-owner verdict: " + (hardSingleOwner.PermanentSingleOwnerVerdict ?? "none"),
                "- Current owner remains exact: " + (string.IsNullOrWhiteSpace(hardSingleOwner.CurrentOwnerId) ? "none" : hardSingleOwner.CurrentOwnerId + " / " + hardSingleOwner.CurrentOwnerSymbol),
                "- Exact-owner stability law: " + (hardSingleOwner.ExactOwnerStabilityLaw ?? "none"),
                "- Why this is not failure: " + (hardSingleOwner.NotFailureLaw ?? "none"),
                "- Fake empire rejection: " + (hardSingleOwner.FakeEmpireRejectionLaw ?? "none"),
                "- Successor pressure compatibility: " + (hardSingleOwner.SuccessorPressureCompatibility ?? "none"),
                "- Predatory continuity: " + (hardSingleOwner.PredatoryContinuity ?? "none"),
                "- Why exact: " + JoinOrNone(hardSingleOwner.WhyExact),
                "- Predatory pressure: " + JoinOrNone(hardSingleOwner.PredatoryPressure),
                "- Constraints: " + JoinOrNone(hardSingleOwner.Constraints),
                string.Empty,
                "## FINAL CAPITAL CLASS RESULT",
                "- Classification: " + dominationStatus.FinalStrategicCapitalClassification,
                "- Capital-class state machine: " + (capitalStateMachine == null ? "none" : (capitalStateMachine.CurrentState ?? "none") + " -> " + (capitalStateMachine.NextStateCandidate ?? "none")),
                "- Lawful state: " + finalStrategicCapital.LawfulState,
                "- Next action: " + finalStrategicCapital.NextAction,
                "- Final capital verdict: " + finalStrategicCapital.FinalCapitalVerdict,
                "- Why exact: " + JoinOrNone(finalStrategicCapital.WhyExact),
                "- Constraints: " + JoinOrNone(finalStrategicCapital.Constraints),
                string.Empty,
                "## FINAL TRUTH RESULT",
                "- Classification: " + dominationStatus.FinalTruthClassification,
                "- Live capital state: " + (strategicState == null ? "none" : strategicState.CurrentStrategicClass),
                "- Exact frontier remains: " + (string.Equals(capitalNextAction, "HOLD_FOR_ONE_EXACT_OWNER", StringComparison.OrdinalIgnoreCase) ? "none" : capitalNextAction),
                "- Capital verdict: " + capitalClassVerdict,
                string.Empty,
                "## BROAD VALIDATION RESULT",
                "- Result: " + dominationStatus.BroadValidationResult,
                "- Validation summary: " + FormatValidationSummary(validationSummary),
                string.Empty,
                "## CURRENT LAWFUL STATE",
                "- Value: " + capitalLawfulState,
                "- Summary: " + finalStrategicCapital.Summary,
                string.Empty,
                "## NEXT ACTION",
                "- Value: " + capitalNextAction,
                "- Summary: " + BuildDominationNextActionSummary(capitalNextAction, finalStrategicCapital.Summary),
                string.Empty,
                "## VERDICT",
                "- Value: " + capitalClassVerdict
            });
        }

        private static string JoinOrNone(IEnumerable<string> values)
        {
            var materialized = values == null ? new List<string>() : values.Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
            return materialized.Count == 0 ? "none" : string.Join(" | ", materialized);
        }

        private static string FormatValidationSummary(ValidationSummary validationSummary)
        {
            if (validationSummary == null || validationSummary.Cases.Count == 0)
            {
                return "no validation summary published yet";
            }

            return string.Format("passed={0}, failed={1}, total={2}", validationSummary.PassedCount, validationSummary.FailedCount, validationSummary.Cases.Count);
        }

        private static string BuildDominationNextActionSummary(string nextActionValue, string finalSummary)
        {
            if (string.Equals(nextActionValue, "HOLD_FOR_ONE_EXACT_OWNER", StringComparison.OrdinalIgnoreCase))
            {
                return finalSummary;
            }

            if (string.Equals(nextActionValue, "EXECUTE_ONE_EXACT_SECOND_OWNER_COURT_WAVE", StringComparison.OrdinalIgnoreCase))
            {
                return "One exact second-owner court wave remains before permanent single-owner law can freeze or break.";
            }

            if (string.Equals(nextActionValue, "EXECUTE_ONE_EXACT_MULTI_EDGE_LAW_WAVE", StringComparison.OrdinalIgnoreCase))
            {
                return "One exact multi-edge legality wave remains before capital can ascend beyond dual-owner truth.";
            }

            if (string.Equals(nextActionValue, "EXECUTE_ONE_EXACT_CAPITAL_ASCENSION_WAVE", StringComparison.OrdinalIgnoreCase))
            {
                return "One exact capital ascension wave remains before the final capital class can freeze.";
            }

            return finalSummary;
        }

        private static bool IsSourcePublishParityClosed(SourcePublishParityPack pack)
        {
            return pack != null && string.Equals(pack.Classification, "SOURCE_PUBLISH_PARITY_FULLY_MAXED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLiveBinaryParityClosed(LiveBinaryParityPack pack)
        {
            return pack != null && string.Equals(pack.Classification, "LIVE_BINARY_PARITY_FULLY_MAXED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPublishPipelineClosed(PublishPipelinePack pack)
        {
            return pack != null && string.Equals(pack.Classification, "PUBLISH_PIPELINE_FULLY_MAXED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ShouldAlignTrustNextAction(string verdict)
        {
            return string.Equals(verdict, "REBUILT_MACHINE_TRUSTED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(verdict, "REBUILT_MACHINE_TRUSTED_WITH_CONSTRAINTS", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildTrustNextActionSummary(string trustNextAction, SurfaceState machineNextAction)
        {
            if (machineNextAction != null && string.Equals(trustNextAction, machineNextAction.Value, StringComparison.OrdinalIgnoreCase))
            {
                return machineNextAction.Summary;
            }

            if (string.Equals(trustNextAction, "EXECUTE_ONE_EXACT_REBUILD_CLOSURE_WAVE", StringComparison.OrdinalIgnoreCase))
            {
                return "One exact rebuild-closure wave is still required before full trust can be granted.";
            }

            if (string.Equals(trustNextAction, "EXECUTE_ONE_EXACT_LIVE_CONVERGENCE_WAVE", StringComparison.OrdinalIgnoreCase))
            {
                return "One exact live-convergence wave is still required before source, publish/current, and running services become one machine body.";
            }

            if (string.Equals(trustNextAction, "HOLD_FOR_ONE_EXACT_OWNER_AND_LIVE_PARITY", StringComparison.OrdinalIgnoreCase))
            {
                return "Final capital truth is frozen, and the remaining lawful hold is to preserve owner truth while live parity closes completely.";
            }

            if (string.Equals(trustNextAction, "EXECUTE_ONE_EXACT_OWNER_SURFACE_MONEY_WAVE", StringComparison.OrdinalIgnoreCase))
            {
                return "The rebuilt machine is strong, but the remaining blocker is still exact owner-surface money truth.";
            }

            if (string.Equals(trustNextAction, "HOLD_FOR_ONE_EXACT_OWNER", StringComparison.OrdinalIgnoreCase))
            {
                return "No stronger lawful move exists until one exact owner path becomes active again.";
            }

            return machineNextAction == null ? "Rebuilt trust selected the current lawful next action." : machineNextAction.Summary;
        }

        private static AnalyticsBundle ComputeAnalyticsBundle(
            CanonicalPaths paths,
            string machineVerdict,
            ValidationSummary validationSummary,
            FeedbackSnapshot feedback)
        {
            try
            {
                return null;
            }
            catch
            {
                return null;
            }
        }

        private static string BuildAnalyticsCockpitReport(AnalyticsBundle bundle)
        {
            if (bundle == null) return "## Analytics Cockpit\n- Analytics unavailable.";
            var lines = new List<string>();
            lines.Add("## Analytics Cockpit");
            lines.Add(string.Empty);

            // Overview
            if (bundle.Overview != null)
            {
                lines.Add("### Overview");
                lines.Add("- Machine: " + bundle.Overview.MachineVerdict);
                lines.Add("- Owner: " + bundle.Overview.OwnerSymbol + " | Mode: " + bundle.Overview.MonetizationMode);
                lines.Add(string.Format("- Replay exp={0:F4} PF={1:F4} n={2}", bundle.Overview.ReplayExpectancy, bundle.Overview.ReplayProfitFactor, bundle.Overview.ReplayTradeCount));
                lines.Add(string.Format("- Live exp={0:F4} WR={1:F4} n={2} PnL={3:F4}", bundle.Overview.LiveExpectancy, bundle.Overview.LiveWinRate, bundle.Overview.LiveTradeCount, bundle.Overview.LiveTotalPnlUsdt));
                lines.Add("- Cost burden: " + bundle.Overview.CostBurdenTotal.ToString("F4"));
                lines.Add("- Top blocker: " + bundle.Overview.TopBlocker);
                lines.Add("- Verdict: " + bundle.Overview.OverviewVerdict);
                lines.Add(string.Empty);
            }

            // Economics
            if (bundle.Economics != null)
            {
                lines.Add("### Economics");
                lines.Add(string.Format("- Gross exp={0:F4} PF={1:F4} WR={2:F4}", bundle.Economics.GrossExpectancy, bundle.Economics.GrossProfitFactor, bundle.Economics.GrossWinRate));
                lines.Add(string.Format("- Net exp={0:F4} | Fully-loaded exp={1:F4}", bundle.Economics.NetExpectancy, bundle.Economics.FullyLoadedExpectancy));
                lines.Add(string.Format("- Cost stack: total={0:F4} per-trade={1:F4}", bundle.Economics.CostStackTotal, bundle.Economics.CostStackPerTrade));
                foreach (var b in bundle.Economics.TopBlockers) lines.Add("- BLOCKER: " + b);
                foreach (var o in bundle.Economics.TopOpportunities) lines.Add("- OPP: " + o);
                lines.Add("- Verdict: " + bundle.Economics.EconomicsVerdict);
                lines.Add(string.Empty);
            }

            // EVR
            if (bundle.EVR != null)
            {
                lines.Add("### Expectation vs Reality");
                lines.Add(string.Format("- Total EVR records: {0}", bundle.EVR.TotalEVRRecords));
                lines.Add(string.Format("- Accurate={0} HoldBlind={1} ContextBlind={2} ExitBlind={3} CostBlind={4} Unclassified={5}",
                    bundle.EVR.AccurateCount, bundle.EVR.HoldBlindCount, bundle.EVR.ContextBlindCount, bundle.EVR.ExitBlindCount, bundle.EVR.CostBlindCount, bundle.EVR.UnclassifiedCount));
                lines.Add(string.Format("- AccurateRate={0:P1} | Dominant gap: {1}", bundle.EVR.AccurateRate, bundle.EVR.DominantGapClass));
                lines.Add("- Verdict: " + bundle.EVR.EVRVerdict);
                lines.Add(string.Empty);
            }

            // EVR Owner Court
            if (bundle.EVROwnerCourt != null)
            {
                lines.Add("### EVR Owner Court");
                lines.Add(string.Format("- BadExit={0} ({1:P1}) | CostStack={2} ({3:P1}) | None={4}",
                    bundle.EVROwnerCourt.BadExitCount, bundle.EVROwnerCourt.BadExitRate,
                    bundle.EVROwnerCourt.CostStackCount, bundle.EVROwnerCourt.CostStackRate,
                    bundle.EVROwnerCourt.NoneCount));
                lines.Add("- Dominant owner: " + bundle.EVROwnerCourt.DominantOwner);
                lines.Add("- Remediation: " + bundle.EVROwnerCourt.TopRemediationAction);
                lines.Add("- Verdict: " + bundle.EVROwnerCourt.CourtVerdict);
                lines.Add(string.Empty);
            }

            // Execution
            if (bundle.Execution != null)
            {
                lines.Add("### Execution");
                lines.Add("- Session: " + bundle.Execution.SessionStatus + " | CycleCount: " + bundle.Execution.CycleCount);
                lines.Add(string.Format("- OpenExactRate={0:P1} CloseExactRate={1:P1}", bundle.Execution.OpenExactRate, bundle.Execution.CloseExactRate));
                lines.Add("- Verdict: " + bundle.Execution.ExecutionQualityVerdict);
                lines.Add(string.Empty);
            }

            // Balance
            if (bundle.Balance != null)
            {
                lines.Add("### Balance / Allocator");
                lines.Add("- Primary: " + bundle.Balance.PrimaryEdge + " | Secondary: " + bundle.Balance.SecondaryEdge);
                lines.Add("- Split: " + bundle.Balance.CapitalSplit + " | Allocator: " + bundle.Balance.AllocatorVerdict);
                lines.Add("- Recommendation: " + bundle.Balance.SplitRecommendation);
                lines.Add(string.Empty);
            }

            // Threshold Transparency
            if (bundle.ThresholdTransparency != null)
            {
                lines.Add("### Threshold Transparency");
                lines.Add(string.Format("- Policy floor: {0:F4} | Current blended: {1:F4} | Gap: {2:F4}",
                    bundle.ThresholdTransparency.ExpectancyPolicyFloor,
                    bundle.ThresholdTransparency.CurrentBlendedExpectancy,
                    bundle.ThresholdTransparency.MonetizationGap));
                lines.Add("- Above floor: " + (bundle.ThresholdTransparency.AbovePolicyFloor ? "YES" : "NO"));
                lines.Add("- Next gate: " + bundle.ThresholdTransparency.NextGateAction);
                lines.Add("- Verdict: " + bundle.ThresholdTransparency.ThresholdVerdict);
                lines.Add(string.Empty);
            }

            // What Matters Now
            if (bundle.WhatMattersNow != null)
            {
                lines.Add("### What Matters Now");
                lines.Add("- Phase: " + bundle.WhatMattersNow.MachinePhase);
                lines.Add("- Immediate action: " + bundle.WhatMattersNow.ImmediateAction);
                lines.Add("- Mainnet blocker: " + bundle.WhatMattersNow.WhatBlocksMainnet);
                int pi = 1;
                foreach (var p in bundle.WhatMattersNow.Priorities)
                {
                    lines.Add(string.Format("- P{0} [{1}]: {2} => {3}", pi++, p.ImpactClass, p.Issue, p.Action));
                }
                lines.Add(string.Empty);
            }

            // Omega Wave sections
            if (bundle.Omega != null)
            {
                lines.Add("## Omega Analytics");
                lines.Add(string.Empty);

                var o = bundle.Omega;

                // Action Surfaces (compact causal truth)
                if (o.ActionSurfaces != null)
                {
                    lines.Add("### Action Surfaces");
                    lines.Add("- Lawful state: " + o.ActionSurfaces.ExactLawfulState);
                    lines.Add("- Next action: " + o.ActionSurfaces.ExactNextAction);
                    lines.Add("- Top blocker: " + o.ActionSurfaces.TopBlocker);
                    lines.Add("- Top money leak: " + o.ActionSurfaces.TopMoneyLeak);
                    lines.Add("- Top missed profit: " + o.ActionSurfaces.TopMissedProfit);
                    lines.Add("- Top EVR owner: " + o.ActionSurfaces.TopEVROwner);
                    lines.Add("- Top exit destroyer: " + o.ActionSurfaces.TopExitQualityDestroyer);
                    lines.Add("- Top hold-blind owner: " + o.ActionSurfaces.TopHoldBlindOwner);
                    lines.Add("- Strengthen now: " + o.ActionSurfaces.ExactWhatToStrengthenNow);
                    lines.Add("- Verdict: " + o.ActionSurfaces.ActionSurfacesVerdict);
                    lines.Add(string.Empty);
                }

                // Monetization Blocker Court
                if (o.MonetizationBlockerCourt != null)
                {
                    lines.Add("### Monetization Blocker Court");
                    lines.Add("- Verdict: " + o.MonetizationBlockerCourt.CourtVerdict);
                    lines.Add("- Primary blocker: " + o.MonetizationBlockerCourt.PrimaryBlocker);
                    foreach (var b in o.MonetizationBlockerCourt.Blockers)
                    {
                        lines.Add(string.Format("- [{0}] {1}: EV_damage={2:F4} recurrence={3}", b.Urgency, b.Name, b.EVDamage, b.Recurrence));
                        lines.Add("  Fix: " + b.ExactFixPath);
                    }
                    lines.Add(string.Empty);
                }

                // Policy Floor Gap Decomposition
                if (o.PolicyFloorGap != null)
                {
                    lines.Add("### Policy Floor Gap Decomposition");
                    lines.Add(string.Format("- Total gap: {0:F4} | Leading: {1}", o.PolicyFloorGap.TotalGap, o.PolicyFloorGap.LeadingComponent));
                    lines.Add("- Verdict: " + o.PolicyFloorGap.DecompVerdict);
                    foreach (var c in o.PolicyFloorGap.Components)
                    {
                        lines.Add(string.Format("- {0}: gap_contribution={1:F4} ev_gain_if_fixed={2:F4} owner={3}", c.Name, c.GapContribution, c.EVGainIfFixed, c.ExactOwner));
                    }
                    lines.Add(string.Empty);
                }

                // Exit Surgery
                if (o.ExitSurgery != null)
                {
                    lines.Add("### Exit Surgery");
                    lines.Add(string.Format("- CloseExact={0:P1} CloseTooLate={1:P1} CloseWrongReason={2:P1}", o.ExitSurgery.CloseExactRate, o.ExitSurgery.CloseTooLateRate, o.ExitSurgery.CloseWrongReasonRate));
                    lines.Add("- Top kill: " + o.ExitSurgery.TopKillTarget);
                    lines.Add("- Verdict: " + o.ExitSurgery.ExitSurgeryVerdict);
                    foreach (var e in o.ExitSurgery.ExitOwners)
                    {
                        lines.Add(string.Format("- {0}: count={1} rate={2:P1} ev_damage={3:F4}", e.ExitClass, e.Count, e.Rate, e.EVDamage));
                        lines.Add("  Fix: " + e.ExactFixPath);
                    }
                    lines.Add(string.Empty);
                }

                // Hold Surgery
                if (o.HoldSurgery != null)
                {
                    lines.Add("### Hold Surgery");
                    lines.Add(string.Format("- HoldBlindCount={0} rate={1:P1} avg_expected={2:F4}% avg_actual={3:F4}%",
                        o.HoldSurgery.HoldBlindCount, o.HoldSurgery.HoldBlindRate, o.HoldSurgery.AvgExpectedMovePct, o.HoldSurgery.AvgActualMovePct));
                    lines.Add("- Verdict: " + o.HoldSurgery.HoldSurgeryVerdict);
                    foreach (var h in o.HoldSurgery.HoldOwners)
                    {
                        lines.Add(string.Format("- {0}: count={1} rate={2:P1} ev_damage={3:F4}", h.HoldClass, h.Count, h.Rate, h.EVDamage));
                        lines.Add("  Fix: " + h.ExactFixPath);
                    }
                    lines.Add(string.Empty);
                }

                // Exploit Grade Uplift
                if (o.ExploitGradeUplift != null)
                {
                    lines.Add("### Exploit Grade Uplift Engine");
                    lines.Add(string.Format("- Current exp={0:F4} required_uplift={1:F4} total_available={2:F4}",
                        o.ExploitGradeUplift.CurrentExpectancy, o.ExploitGradeUplift.RequiredUplift, o.ExploitGradeUplift.TotalUpliftAvailable));
                    lines.Add("- Verdict: " + o.ExploitGradeUplift.UpliftEngineVerdict);
                    lines.Add("- Minimal clean bundle:");
                    foreach (var a in o.ExploitGradeUplift.MinimalCleanBundle)
                    {
                        lines.Add(string.Format("  [{0}] {1}: +{2:F4} exp", a.ImpactClass, a.ActionName, a.ExpectancyGain));
                    }
                    lines.Add(string.Empty);
                }

                // Runtime Eradication
                if (o.RuntimeEradication != null)
                {
                    lines.Add("### Runtime Eradication");
                    lines.Add("- Summary: " + o.RuntimeEradication.EradicationVerdictSummary);
                    foreach (var k in o.RuntimeEradication.KillNowOwners)
                    {
                        lines.Add(string.Format("- KILL_NOW: {0} ev_damage_if_kept={1:F4}", k.Owner, k.EVDamageIfKept));
                        lines.Add("  Path: " + k.ExactKillPath);
                    }
                    foreach (var s in o.RuntimeEradication.SuppressHardOwners)
                    {
                        lines.Add(string.Format("- SUPPRESS_HARD: {0} ev_damage_if_kept={1:F4}", s.Owner, s.EVDamageIfKept));
                        lines.Add("  Path: " + s.ExactKillPath);
                    }
                    foreach (var r in o.RuntimeEradication.RestrictByContextOwners)
                    {
                        lines.Add(string.Format("- RESTRICT_BY_CONTEXT: {0}", r.Owner));
                        lines.Add("  Path: " + r.ExactKillPath);
                    }
                    foreach (var p in o.RuntimeEradication.ProvenNotMaterialOwners)
                    {
                        lines.Add(string.Format("- PROVEN_NOT_MATERIAL: {0}", p.Owner));
                    }
                    lines.Add(string.Empty);
                }

                // Monetization Reconquest
                if (o.MonetizationReconquest != null)
                {
                    lines.Add("### Monetization Reconquest");
                    lines.Add(string.Format("- CI95: [{0:F4}, {1:F4}] | blended={2:F4} | gap={3:F4}",
                        o.MonetizationReconquest.CurrentCI95Low, o.MonetizationReconquest.CurrentCI95High,
                        o.MonetizationReconquest.CurrentBlendedExpectancy, o.MonetizationReconquest.PolicyFloorGap));
                    foreach (var b in o.MonetizationReconquest.BlockerBundle) lines.Add("- BLOCKER: " + b);
                    lines.Add("- Post-fix path: " + o.MonetizationReconquest.PostFixPathToFloor);
                    lines.Add("- Verdict: " + o.MonetizationReconquest.MonetizationVerdict);
                    lines.Add(string.Empty);
                }

                // Demo Lawful State
                if (o.DemoLawfulState != null)
                {
                    lines.Add("### Demo Lawful State Court");
                    lines.Add(string.Format("- Blockers visible: {0} | Reduced: {1} | FloorPath: {2} | ExitPath: {3}",
                        o.DemoLawfulState.BlockerOwnersVisible, o.DemoLawfulState.BlockerOwnersReduced,
                        o.DemoLawfulState.PolicyFloorCrossPathExact, o.DemoLawfulState.ExitQualityPathExact));
                    lines.Add("- Verdict: " + o.DemoLawfulState.DemoVerdict);
                    lines.Add(string.Empty);
                }

                // Mainnet Switch Dry
                if (o.MainnetSwitchDry != null)
                {
                    lines.Add("### Mainnet Switch Dry Court");
                    lines.Add(string.Format("- PolicyFloorCrossed={0} CI95LowPositive={1} ExitQualityPassed={2} HoldTruthClosed={3}",
                        o.MainnetSwitchDry.PolicyFloorCrossed, o.MainnetSwitchDry.CI95LowPositive,
                        o.MainnetSwitchDry.ExitQualityStrong, o.MainnetSwitchDry.HoldTruthClosed));
                    foreach (var bl in o.MainnetSwitchDry.ExactBlockers) lines.Add("- BLOCKER: " + bl);
                    lines.Add("- Verdict: " + o.MainnetSwitchDry.SwitchVerdict);
                    lines.Add(string.Empty);
                }

                // Anti-Regression Wall
                if (o.AntiRegression != null)
                {
                    lines.Add("### Anti-Regression Wall");
                    lines.Add(string.Format("- EVR={0} Exit={1} Hold={2} Policy={3} Telegram={4} Switch={5} NoNewArtifacts={6}",
                        o.AntiRegression.EVRFieldsStrong, o.AntiRegression.ExitQualityVisible,
                        o.AntiRegression.HoldBlindVisible, o.AntiRegression.PolicyFloorTransparent,
                        o.AntiRegression.TelegramUtilityLawCompliant, o.AntiRegression.SwitchDryLawCompliant,
                        o.AntiRegression.NoNewArtifactFamilies));
                    lines.Add("- Verdict: " + o.AntiRegression.AntiRegressionVerdict);
                    lines.Add(string.Empty);
                }
            }

            return string.Join(Environment.NewLine, lines);
        }
    }
}
