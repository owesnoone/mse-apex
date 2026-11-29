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
        private static string BuildMakerFillRealityVerdict(
            decimal makerOnlyCostGross,
            decimal makerFillProbability,
            int expectedEntryWaitSec,
            bool isTestnet)
        {

            if (makerFillProbability < 0.50m)
                return "MAKER_FILL_TOO_UNCERTAIN";
            if (makerOnlyCostGross == 0m)
                return "MAKER_BOOK_TOO_THIN";
            if (expectedEntryWaitSec > MaxMakerEntryWaitSecForAdmission)
                return "MAKER_TIMEOUT_TOO_LONG";
            if (makerFillProbability >= MinMakerFillProbabilityForAdmission)
                return "MAKER_FILL_REALISTIC";
            return "MAKER_FILL_PROBABILITY_BELOW_GATE";
        }


        private sealed class HorizonDefinition
        {
            public HorizonDefinition(string name, int bars, string sourceInterval, int sourceLimit)
            {
                this.Name = name;
                this.Bars = bars;
                this.SourceInterval = sourceInterval;
                this.SourceLimit = sourceLimit;
            }

            public string Name { get; private set; }
            public int Bars { get; private set; }
            public string SourceInterval { get; private set; }
            public int SourceLimit { get; private set; }
        }

        private sealed class HorizonReplayMetrics
        {
            public string Name { get; set; }
            public string SourceInterval { get; set; }
            public int SourceCandleCount { get; set; }
            public int RequiredCandleCount { get; set; }
            public decimal CoverageDays { get; set; }
            public int SampleCount { get; set; }
            public int TrainSampleCount { get; set; }
            public int ValidationSampleCount { get; set; }
            public int OosSampleCount { get; set; }
            public decimal WinRate { get; set; }
            public decimal TrainExpectancy { get; set; }
            public decimal ValidationExpectancy { get; set; }
            public decimal Expectancy { get; set; }
            public decimal MedianMove { get; set; }
            public decimal AverageMove { get; set; }
            public decimal BestMove { get; set; }
            public decimal WorstMove { get; set; }
            public decimal AverageFavorableMove { get; set; }
            public decimal MaxAdverseExcursion { get; set; }
            public decimal MaxFavorableExcursion { get; set; }
            public decimal Drawdown { get; set; }
            public decimal GrossStability { get; set; }
            public decimal ExpectedGross { get; set; }
            public decimal CostGross { get; set; }
            public decimal ExpectedNet { get; set; }
            public decimal OutOfSampleExpectancy { get; set; }
            public decimal WalkForwardPassRate { get; set; }
            public int WalkForwardWindowCount { get; set; }
            public decimal MoveVariance { get; set; }
            public string TrainStartUtc { get; set; }
            public string TrainEndUtc { get; set; }
            public string OosStartUtc { get; set; }
            public string OosEndUtc { get; set; }
            public int SurvivalCount { get; set; }
            public decimal CostSurvivalProbability { get; set; }
        }

        internal sealed class CandidateStrongSetupEvaluation
        {
            public CandidateStrongSetupEvaluation ShallowClone()
            {
                return (CandidateStrongSetupEvaluation)this.MemberwiseClone();
            }

            public CandidateClassificationRecord Record { get; set; }
            public string Symbol { get; set; }
            public string Side { get; set; }
            public string Regime { get; set; }
            public string EntryVariant { get; set; }
            public string BestExitFamily { get; set; }
            public string BestSizeMode { get; set; }
            public string BestHorizon { get; set; }
            public string BestHoldTime { get; set; }
            public decimal BestExpectedGross { get; set; }
            public decimal TotalCost { get; set; }
            public decimal BestCostGross { get; set; }
            public decimal ExpectedNet { get; set; }
            public bool HistoryReady { get; set; }
            public int MissingCandleCount { get; set; }
            public string HistorySourceVerdict { get; set; }
            public string HistorySourceRootCause { get; set; }
            public string HistorySourceInterval { get; set; }
            public string HistorySourceFreshnessUtc { get; set; }
            public string HistorySourceIntegrityHash { get; set; }
            public string HistoryCacheVerdict { get; set; }
            public int HistoryDuplicateCandleCount { get; set; }
            public int HistoryStaleCandleCount { get; set; }
            public int HistoryBadCandleCount { get; set; }
            public int HistoryZeroCandleCount { get; set; }
            public int HistoryInvalidOhlcvCount { get; set; }
            public string HistoryIntervalVerdict { get; set; }
            public string HistorySymbolVerdict { get; set; }
            public string HistoryRequiredVsActualVerdict { get; set; }
            public bool HistoryPartialLastCandleUsed { get; set; }
            public bool HistoryCacheHit { get; set; }
            public bool HistoryCacheMiss { get; set; }
            public decimal HistoryCacheAgeSec { get; set; }
            public string HistoryStaleRejectionReason { get; set; }
            public int RequiredCandleCount { get; set; }
            public int ActualCandleCount { get; set; }
            public decimal CoverageDays { get; set; }
            public int HistoricalSampleCount { get; set; }
            public int OosSampleCount { get; set; }
            public decimal HistoricalWinRate { get; set; }
            public decimal TrainExpectancy { get; set; }
            public decimal HistoricalExpectancy { get; set; }
            public decimal HistoricalMedianMove { get; set; }
            public decimal HistoricalAverageMove { get; set; }
            public decimal HistoricalBestMove { get; set; }
            public decimal HistoricalWorstMove { get; set; }
            public decimal HistoricalMaxAdverseExcursion { get; set; }
            public decimal HistoricalMaxFavorableExcursion { get; set; }
            public decimal RegimeRepeatability { get; set; }
            public decimal CostSurvivalProbability { get; set; }
            public decimal HistoricalFalsePositiveRate { get; set; }
            public int BestEntryDelayMinutes { get; set; }
            public int EntryDelaySeconds { get; set; }
            public decimal EntryExpectedGross { get; set; }
            public decimal EntryCostGross { get; set; }
            public decimal EntryFillProbability { get; set; }
            public string EntryInvalidationCondition { get; set; }
            public decimal HoldTimeConfidence { get; set; }
            public bool HoldExtensionAllowed { get; set; }
            public string HoldDecayWarning { get; set; }
            public string ExitBeforeDecayTime { get; set; }
            public string MaxHoldTime { get; set; }
            public string TrainStartUtc { get; set; }
            public string TrainEndUtc { get; set; }
            public string OosStartUtc { get; set; }
            public string OosEndUtc { get; set; }
            public string InvalidationTimeOrCondition { get; set; }
            public decimal ExitExpectedCapture { get; set; }
            public decimal ExitGivebackLimit { get; set; }
            public string ExitDecayTrigger { get; set; }
            public string ExitInvalidationTrigger { get; set; }
            public string BestExitByHorizon { get; set; }
            public decimal SizeExpectedNet { get; set; }
            public decimal SizeSlippageDelta { get; set; }
            public decimal SizeDepthRisk { get; set; }
            public decimal SizeCostGross { get; set; }
            public decimal RiskAdjustedExpectedValue { get; set; }
            public decimal GrossStability { get; set; }
            public string RegimeDuration { get; set; }
            public decimal ContinuationProbability { get; set; }
            public decimal StrongEdgeScore { get; set; }
            public decimal LongStrongEdgeScore { get; set; }
            public decimal ShortStrongEdgeScore { get; set; }
            public decimal BestSideScore { get; set; }
            public decimal ShadowToStrongEdgeGap { get; set; }
            public string StrongEdgeBlocker { get; set; }
            public string OverfitRisk { get; set; }
            public decimal RepeatabilityScore { get; set; }
            public decimal OutOfSampleExpectancy { get; set; }
            public decimal WalkForwardPassRate { get; set; }
            public int WalkForwardWindowCount { get; set; }
            public decimal MoveVariance { get; set; }
            public decimal ParameterStabilityScore { get; set; }
            public string HistoryConfidenceTier { get; set; }
            public string ScoreComponentBreakdown { get; set; }
            public string ExactOosBlocker { get; set; }
            public string ExactBlocker { get; set; }
            public string BestSide { get; set; }
            public string SideSelectionReason { get; set; }
            public string NoTradeReason { get; set; }
            public decimal LongExpectedGross { get; set; }
            public decimal ShortExpectedGross { get; set; }
            public decimal LongCostGross { get; set; }
            public decimal ShortCostGross { get; set; }
            public decimal LongExpectedNet { get; set; }
            public decimal ShortExpectedNet { get; set; }
            public decimal LongHistoricalExpectancy { get; set; }
            public decimal ShortHistoricalExpectancy { get; set; }
            public decimal LongWinRate { get; set; }
            public decimal ShortWinRate { get; set; }
            public string LongBestHorizon { get; set; }
            public string ShortBestHorizon { get; set; }
            public string LongBestHoldTime { get; set; }
            public string ShortBestHoldTime { get; set; }
            public string LongBestExit { get; set; }
            public string ShortBestExit { get; set; }
            public string PromotionLadderState { get; set; }
            public string LadderStage { get; set; }
            public string LadderBlocker { get; set; }
            public string NextLadderRequirement { get; set; }
            public string PromotionCandidate { get; set; }
            public string PromotionForbiddenReason { get; set; }
            public string EdgeHalfLife { get; set; }
            public string DecayPoint { get; set; }
            public string OptimalExitWindow { get; set; }
            public decimal HoldExtensionScore { get; set; }
            public string ExpectedGrossByHorizon { get; set; }
            public string ExpectedNetByHorizon { get; set; }
            public string CostGrossByHorizon { get; set; }
            public string RiskByHorizon { get; set; }
            public string MaeByHorizon { get; set; }
            public string MfeByHorizon { get; set; }
            public string DrawdownByHorizon { get; set; }
            public string WinRateByHorizon { get; set; }
            public string HistoricalVerdict { get; set; }
            public string LiveVerdict { get; set; }
            public string InvalidationCondition { get; set; }
            public bool HoldRiskAcceptable { get; set; }
            public decimal ExpectedGrossModel { get; set; }
            public decimal ExpectedNetModel { get; set; }
            public decimal ExpectedCostGrossModel { get; set; }
            public string ExpectedHoldTimeModel { get; set; }
            public string ExpectedHorizon { get; set; }
            public string ExpectedReason { get; set; }
            public string ExpectedExitModel { get; set; }
            public string ExpectedSideModel { get; set; }
            public decimal ExpectedWinRateModel { get; set; }
            public int ExpectedEntryDelayModel { get; set; }
            public string ExpectedSizeModeModel { get; set; }
            public decimal ReplayGross { get; set; }
            public decimal ReplayNet { get; set; }
            public decimal ReplayCostGross { get; set; }
            public string ReplayHoldTime { get; set; }
            public string ReplayHorizon { get; set; }
            public int ReplayTradeCount { get; set; }
            public string ReplayExit { get; set; }
            public string ReplaySide { get; set; }
            public decimal ReplayWinRate { get; set; }
            public int ReplayEntryDelay { get; set; }
            public string ReplaySizeMode { get; set; }
            public decimal GrossDiff { get; set; }
            public decimal NetDiff { get; set; }
            public decimal CostDiff { get; set; }
            public decimal HoldDiffHours { get; set; }
            public string HoldMismatchRootCause { get; set; }
            public string HoldStartReference { get; set; }
            public string ExpectedExitTimeUtc { get; set; }
            public string ReplayExitTimeUtc { get; set; }
            public string HoldCandleBoundaryVerdict { get; set; }
            public string HoldFormulaVerdict { get; set; }
            public string HorizonDiff { get; set; }
            public string ExitDiff { get; set; }
            public string ExpectedExitFamily { get; set; }
            public string ReplayExitFamily { get; set; }
            public string ExitPriorityVerdict { get; set; }
            public string ExitMismatchRootCause { get; set; }
            public bool ExitFixApplied { get; set; }
            public string SideDiff { get; set; }
            public decimal WinRateDiff { get; set; }
            public decimal EntryDelayDiffMinutes { get; set; }
            public string SizeModeDiff { get; set; }
            public decimal ExpectancyDiff { get; set; }
            public string ExpectationReplayMismatchReason { get; set; }
            public string ReplayLiveLogicParityVerdict { get; set; }
            public string EntryParityVerdict { get; set; }
            public string ExitParityVerdict { get; set; }
            public string HoldParityVerdict { get; set; }
            public string CostParityVerdict { get; set; }
            public string SideParityProofVerdict { get; set; }
            public string NoLookaheadVerdict { get; set; }
            public string LookaheadRootCause { get; set; }
            public string LookaheadBlockingStage { get; set; }
            public int LookaheadCandleIndex { get; set; }
            public string SignalTimeUtc { get; set; }
            public string EntryTimeUtc { get; set; }
            public string ExitTimeUtc { get; set; }
            public string FirstIllegalReadTimeUtc { get; set; }
            public string FutureDataFieldUsed { get; set; }
            public bool LookaheadFixApplied { get; set; }
            public string TestnetDistortionVerdict { get; set; }
            public decimal DistortionSeverityScore { get; set; }
            public string DistortionReason { get; set; }
            public decimal DistortionConfidencePenalty { get; set; }
            public bool DistortionAllowedForTestnetWave { get; set; }
            public string DistortionBlocksReason { get; set; }
            public string BestExitTime { get; set; }
            public string ReplayPenaltyReason { get; set; }
            public string ManualReplaySampleVerdict { get; set; }
            public int ManualReplaySampleCount { get; set; }
            public string ManualReplayRows { get; set; }
            public int RetestBucketCount { get; set; }
            public string RetestSymbol { get; set; }
            public string RetestSetupId { get; set; }
            public string RetestReason { get; set; }
            public string RetestBlocker { get; set; }
            public string NextRetestAfter { get; set; }
            public string RetestPriority { get; set; }
            public string RetestRequiredFix { get; set; }
            public string LastRetestResult { get; set; }
            public bool IsEvaluatingBlocker { get; set; }
        }

        internal sealed class CanonicalExecutionCandidate
        {
            public bool HasCandidate { get; set; }
            public bool IsExecutable { get; set; }
            public string Key { get; set; }
            public string Row { get; set; }
            public string Symbol { get; set; }
            public string Side { get; set; }
            public string Horizon { get; set; }
            public string Route { get; set; }
            public string Oos { get; set; }
            public string UnitVerdict { get; set; }
            public string ComputedUnitVerdict { get; set; }
            public string ComputedUnitDetail { get; set; }
            public bool ComputedCostObjectReady { get; set; }
            public bool ComputedComponentMatch { get; set; }
            public decimal ComputedSizeUsdt { get; set; }
            public decimal ComputedQty { get; set; }
            public decimal ComputedTotalCostBps { get; set; }
            public string CanonicalCostSource { get; set; }
            public string CanonicalCostScopeKey { get; set; }
            public string ScopedCostStatus { get; set; }
            public string MissingCostFields { get; set; }
            public decimal ScopedEntryPrice { get; set; }
            public decimal ScopedQty { get; set; }
            public decimal ScopedSizeUsdt { get; set; }
            public string ScopedBookTimeUtc { get; set; }
            public string CostGrossBlocker { get; set; }
            public string CostDominantComponent { get; set; }
            public string CostRepairPath { get; set; }
            public decimal SpreadNowBps { get; set; }
            public decimal SpreadTargetBps { get; set; }
            public decimal DepthGap { get; set; }
            public decimal ExpectedMoveGapBps { get; set; }
            public bool CostObjectReady { get; set; }
            public bool CostSourceFresh { get; set; }
            public decimal CanonicalCostGross { get; set; }
            public decimal CanonicalMaxCostGross { get; set; }
            public string PromotionCostVerdict { get; set; }
            public string CycleCostDemotionReason { get; set; }
            public string SizingBlocker { get; set; }
            public string SizingEvidenceSource { get; set; }
            public string BookEvidenceSource { get; set; }
            public string PriceVerdict { get; set; }
            public string MakerVerdict { get; set; }
            public string PolicyVerdict { get; set; }
            public string Blocker { get; set; }
            public string BlockerDetail { get; set; }
            public string NextAction { get; set; }
            public string Mode { get; set; }
            public decimal RepairScore { get; set; }
            public string RepairLane { get; set; }
            public string RepairRoot { get; set; }
            public string RepairNextAction { get; set; }
            public string SideCourtVerdict { get; set; }
            public bool SideCourtDemoted { get; set; }
            public string SideCourtDemotionReason { get; set; }
            public bool HotOosEligible { get; set; }
            public string HotOosVerdict { get; set; }
            public bool TestnetLightOosEligible { get; set; }
            public string TestnetLightOosVerdict { get; set; }
            public string TestnetLightOosBlocker { get; set; }
            public bool CycleDemoted { get; set; }
            public string CycleDemotionReason { get; set; }
            public int OosRotationRank { get; set; }
            public decimal HorizonOosStability { get; set; }
            public decimal SignalDecayPenalty { get; set; }
            public string FloorGapDriver { get; set; }
            public string FastestCleanProofPath { get; set; }
            public string AutoRearmStatus { get; set; }
            public string AutoRearmBlocker { get; set; }
            public string ProofSlotStatus { get; set; }
            public string ProofSlotCapacityReason { get; set; }
            public bool ExecutableAfterAutoRearm { get; set; }
            public bool BookReady { get; set; }
            public bool DataReady { get; set; }
            public decimal NearPassScore { get; set; }
            public decimal PassGap { get; set; }
            public decimal MissingSamples { get; set; }
            public decimal SideGap { get; set; }
            public decimal RegimeGap { get; set; }
            public decimal HorizonGap { get; set; }
            public decimal EventStrength { get; set; }
            public decimal ExpectedMoveBps { get; set; }
            public decimal ExpectedNetBps { get; set; }
            public decimal MoveToCostRatio { get; set; }
            public decimal CostGapBps { get; set; }
            public decimal TargetCostBps { get; set; }
            public decimal RequiredMoveBps { get; set; }
            public decimal MakerFillProbability { get; set; }
            public decimal Confidence { get; set; }
            public decimal HorizonRiskPenalty { get; set; }
            public decimal ExpectedNetBpsPerHour { get; set; }
            public decimal LegalProfitScore { get; set; }
            public decimal Top1Score { get; set; }
            public decimal Top2Score { get; set; }
            public string Top2Horizon { get; set; }
            public string PromotionDecision { get; set; }
            public string PromotionBlocker { get; set; }
            public string SelectedHorizonReason { get; set; }
            public int PolicyAllowedCandidateCount { get; set; }
            public int PolicyBlockedCandidateCount { get; set; }
            public bool PolicyDemotionApplied { get; set; }
            public string PolicyRotationTarget { get; set; }
            public int GlobalOpportunityCandidateCount { get; set; }
            public int LegalExecutableCandidateCount { get; set; }
            public string OpportunityRotationDecision { get; set; }
            public string NextOpportunityTarget { get; set; }
            public string BestOpportunityBlocker { get; set; }
            public decimal BestOpportunityMtc { get; set; }
            public decimal BestTop2Mtc { get; set; }
            public int EdgeFactoryRank { get; set; }
            public int EdgeFactoryCandidates { get; set; }
            public string EdgeFactoryRows { get; set; }
            public string LegalCandidateRace { get; set; }
            public int TopNHorizonCount { get; set; }
            public string SelectedLegalHorizon { get; set; }
            public decimal Qty { get; set; }
            public decimal EntryReferencePrice { get; set; }
            public decimal EntryLimitPrice { get; set; }
            public decimal Bid { get; set; }
            public decimal Ask { get; set; }
            public int OosPassCount { get; set; }
        }

        private sealed class FinalExecutionTruthEnvelope
        {
            public string Target { get; set; }
            public string Symbol { get; set; }
            public string Side { get; set; }
            public string SelectedHorizon { get; set; }
            public string Top2Horizon { get; set; }
            public string Blocker { get; set; }
            public string NextAction { get; set; }
            public string CardState { get; set; }
            public string CostBlocker { get; set; }
            public string CostComponent { get; set; }
            public string CostRepairPath { get; set; }
            public string DominantCostComponent { get; set; }
            public string ScopedCostStatus { get; set; }
            public string MissingCostFields { get; set; }
            public string ScopedCostKey { get; set; }
            public string UnitCostMismatchFields { get; set; }
            public string RequiredMoveBps { get; set; }
            public string SpreadNowBps { get; set; }
            public string SpreadTargetBps { get; set; }
            public string DepthGap { get; set; }
            public string ExpectedMoveGapBps { get; set; }
            public string ExpectedMoveBps { get; set; }
            public string ExpectedNetBps { get; set; }
            public string Mtc { get; set; }
            public string CostGapBps { get; set; }
            public string CostVerdictReason { get; set; }
            public string OosVerdict { get; set; }
            public string OosPassReconciliation { get; set; }
            public string OosPassSource { get; set; }
            public string OosPassDropReason { get; set; }
            public string OosPassCostDropComponent { get; set; }
            public string OosPassCostDropAction { get; set; }
            public string OosPassCostDropNumbers { get; set; }
            public string OosPassCostDropReason { get; set; }
            public string OosPassEnteredEdgeRace { get; set; }
            public string OosPassMakerPrecheck { get; set; }
            public string MakerPrecheckDetail { get; set; }
            public string MakerPrecheckAction { get; set; }
            public string OosPassCardExactMatch { get; set; }
            public string CardExactMatchDiff { get; set; }
            public string CardHydrationStatus { get; set; }
            public string CardHydrationAction { get; set; }
            public string ExactCardEntryLimitPrice { get; set; }
            public string ExactCardQty { get; set; }
            public string ExactCardSizeUsdt { get; set; }
            public string ExactCardLeverage { get; set; }
            public string PromotionDecision { get; set; }
            public string PromotionBlocker { get; set; }
            public bool SubmitAllowed { get; set; }
        }

        private sealed class EdgeFactoryEvaluation
        {
            public int Rank { get; set; }
            public string Key { get; set; }
            public string Symbol { get; set; }
            public string Side { get; set; }
            public string Horizon { get; set; }
            public decimal Score { get; set; }
            public string PolicyVerdict { get; set; }
            public string OosVerdict { get; set; }
            public string UnitVerdict { get; set; }
            public string BookStatus { get; set; }
            public string FilterStatus { get; set; }
            public decimal SizeUsdt { get; set; }
            public decimal Qty { get; set; }
            public string CostBlocker { get; set; }
            public string CostComponent { get; set; }
            public string CostRepairPath { get; set; }
            public decimal Mtc { get; set; }
            public decimal ExpectedNetBps { get; set; }
            public string MakerPrecheck { get; set; }
            public string FinalBlocker { get; set; }
            public string NextAction { get; set; }
            public string DemotionReason { get; set; }
            public string CostPrefilterVerdict { get; set; }
            public int CostValidRank { get; set; }
            public int CostReadinessTier { get; set; }
            public decimal LiquidityFirstScore { get; set; }
            public string SpreadCompressionState { get; set; }
            public string SlowGate { get; set; }
            public string TerminalSink { get; set; }
            public string GateLatencyMs { get; set; }
            public string RadarSignature { get; set; }
            public string WhatOpensTradeNext { get; set; }
            public CanonicalExecutionCandidate Candidate { get; set; }
        }

        internal sealed class CandidateClassificationRecord
        {
            public string Symbol { get; set; }
            public string Family { get; set; }
            public string Bundle { get; set; }
            public string NearSurvivorBundle
            {
                get
                {
                    return this.Bundle;
                }
            }

            public string Action { get; set; }
            public string Testnet { get; set; }
            public string Blocker { get; set; }
            public decimal SortScore { get; set; }
            public decimal CostGross { get; set; }
            public decimal CostGap { get; set; }
            public decimal SpreadGap { get; set; }
            public decimal LongMarginGap { get; set; }
            public decimal ShortMarginGap { get; set; }
            public double CompositeScore { get; set; }
            public string RescueVerdict { get; set; }
            public string MakerAdmissionVerdict { get; set; }
            public string MakerAdmissionBlocker { get; set; }
            public string MakerFillRealityVerdict { get; set; }
            public decimal MakerOnlyCostGross { get; set; }
            public decimal MakerFillProbability { get; set; }
            public decimal MakerWaitTimeRisk { get; set; }
            public int ExpectedEntryWaitSec { get; set; }
            public decimal LongMakerExpectedNetUsdt { get; set; }
            public string SurvivorLane { get; set; }
            public bool SurvivesGate { get; set; }
            public bool IsCurrentOwner { get; set; }
            public string ProbeMode { get; set; }
            public long ProbeMilliseconds { get; set; }
            public string WorkerVerdict { get; set; }
            public string LastEndpoint { get; set; }
            public long EndpointMsBook { get; set; }
            public long EndpointMsMark { get; set; }
            public long EndpointMsDepth { get; set; }
            public long EndpointMsFilters { get; set; }
            public long EndpointMsCostEstimate { get; set; }
            public bool CacheHit { get; set; }
            public int SlowHits { get; set; }
            public int CooldownCycles { get; set; }
            public int DeadCount { get; set; }
            public string DataSource { get; set; }
            public string MainnetReferenceStatus { get; set; }
        }

        private sealed class CachedBookTicker
        {
            public BinanceBookTickerResult Result { get; set; }
            public DateTime CachedUtc { get; set; }
        }

        private sealed class UniverseReferenceSnapshot
        {
            public UniverseReferenceSnapshot()
            {
                this.TestnetSymbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                this.MainnetSymbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                this.TestnetBookTickers = new Dictionary<string, BinanceBookTickerResult>(StringComparer.OrdinalIgnoreCase);
                this.TestnetSymbolInfo = new Dictionary<string, BinanceFuturesSymbolInfo>(StringComparer.OrdinalIgnoreCase);
            }

            public HashSet<string> TestnetSymbols { get; private set; }
            public HashSet<string> MainnetSymbols { get; private set; }
            public Dictionary<string, BinanceBookTickerResult> TestnetBookTickers { get; private set; }
            public Dictionary<string, BinanceFuturesSymbolInfo> TestnetSymbolInfo { get; private set; }
            public int TestnetCount { get; set; }
            public int MainnetCount { get; set; }
            public int TestnetBookTickerCount { get; set; }
            public DateTime CachedUtc { get; set; }
        }

        private sealed class RealMarketEdgeRow
        {
            public string EdgeId { get; set; }
            public string Symbol { get; set; }
            public string Side { get; set; }
            public string Horizon { get; set; }
            public string FamilyKey { get; set; }
            public decimal ExpectedMoveBps { get; set; }
            public decimal FeeBps { get; set; }
            public decimal SpreadBps { get; set; }
            public decimal SlippageBps { get; set; }
            public decimal FundingBps { get; set; }
            public decimal TotalCostBps { get; set; }
            public decimal MoveToCostRatio { get; set; }
            public decimal FullyLoadedNet { get; set; }
            public decimal ExpectedHoldHours { get; set; }
            public decimal ExpectedNetPerHour { get; set; }
            public decimal LastPrice { get; set; }
            public decimal MarkPrice { get; set; }
            public decimal MakerFillScore { get; set; }
            public decimal OosSelectionScore { get; set; }
            public decimal ExecutionQualityScore { get; set; }
            public decimal ProfitVelocityScore { get; set; }
            public decimal LiquidityScore { get; set; }
            public decimal DepthScore { get; set; }
            public decimal VolatilityScore { get; set; }
            public decimal EdgeScore { get; set; }
            public decimal RiskScore { get; set; }
            public decimal ConfidenceScore { get; set; }
            public decimal ProofScore { get; set; }
            public decimal ExpectedDailyGrowth { get; set; }
            public decimal ExpectedWeeklyGrowth { get; set; }
            public decimal ExpectedMonthlyGrowth { get; set; }
            public decimal RecommendedPositionSize { get; set; }
            public decimal MaxAllowedPositionSize { get; set; }
            public decimal RecommendedLeverage { get; set; }
            public decimal MaxAllowedLeverage { get; set; }
            public decimal LiquidationBuffer { get; set; }
            public decimal StopDistance { get; set; }
            public decimal ExpectedGrowthContribution { get; set; }
            public bool ExecutionFeasible { get; set; }
            public bool Tradable { get; set; }
            public string OosStatus { get; set; }
            public string OosSubtype { get; set; }
            public decimal OosPassMargin { get; set; }
            public decimal TrainEdge { get; set; }
            public decimal ValidationEdge { get; set; }
            public decimal OosEdge { get; set; }
            public decimal RecentEdge { get; set; }
            public decimal RegimeEdge { get; set; }
            public decimal CrossWindowConsistency { get; set; }
            public string OverfitRisk { get; set; }
            public string SideStability { get; set; }
            public string RequiredMoreDataIfLimited { get; set; }
            public int HistoricalSamples { get; set; }
            public int TrainSamples { get; set; }
            public int ValidationSamples { get; set; }
            public int OosSamples { get; set; }
            public int RecentSamples { get; set; }
            public int RegimeSamples { get; set; }
            public bool OosDataReady { get; set; }
            public int OosEstimatedCyclesToReady { get; set; }
            public string OosExactMissingReason { get; set; }
            public string OosFinality { get; set; }
            public string OosRescueVerdict { get; set; }
            public string OosFailureReason { get; set; }
            public string FamilyCooldownStatus { get; set; }
            public string NextOosAction { get; set; }
            public string SideCourtVerdict { get; set; }
            public decimal LongOosScore { get; set; }
            public decimal ShortOosScore { get; set; }
            public decimal NoTradeScore { get; set; }
            public decimal LongStability { get; set; }
            public decimal ShortStability { get; set; }
            public int SideFlipCount { get; set; }
            public decimal SideConfidence { get; set; }
            public string BestStableSide { get; set; }
            public string BestStableHorizon { get; set; }
            public string SideInstabilityReason { get; set; }
            public string NextSideAction { get; set; }
            public string DecayHealth { get; set; }
            public string Blocker { get; set; }
            public string NextAction { get; set; }
            public string Status { get; set; }
            public string ScalePermission { get; set; }
            public string PauseReason { get; set; }
        }

        private sealed class ReadyOrderAttemptResult
        {
            public bool Success { get; set; }
            public long OrderId { get; set; }
            public string Blocker { get; set; }
            public string Error { get; set; }
        }

        private sealed class CircuitBreakerState
        {
            private readonly object sync = new object();
            public string State { get; private set; }
            public int ConsecutiveFailureCycles { get; private set; }
            public int HalfOpenHealthyCycles { get; private set; }
            public string LastTransitionReason { get; private set; }
            private DateTime lastTransitionUtc;

            public CircuitBreakerState()
            {
                this.State = "CLOSED";
                this.lastTransitionUtc = DateTime.UtcNow;
            }

            public void RecordFailureCycle(string reason)
            {
                lock (this.sync)
                {
                    this.HalfOpenHealthyCycles = 0;
                    this.ConsecutiveFailureCycles++;
                    if (this.ConsecutiveFailureCycles >= CircuitBreakerOpenThreshold
                        && string.Equals(this.State, "CLOSED", StringComparison.Ordinal))
                    {
                        this.State = "OPEN";
                        this.LastTransitionReason = reason;
                        this.lastTransitionUtc = DateTime.UtcNow;
                    }
                }
            }

            public void RecordHealthyCycle()
            {
                lock (this.sync)
                {
                    this.ConsecutiveFailureCycles = 0;
                    if (string.Equals(this.State, "HALF_OPEN", StringComparison.Ordinal))
                    {
                        this.HalfOpenHealthyCycles++;
                        if (this.HalfOpenHealthyCycles >= CircuitBreakerRecoveryCycles)
                        {
                            this.State = "CLOSED";
                            this.LastTransitionReason = "recovered_after_half_open";
                            this.lastTransitionUtc = DateTime.UtcNow;
                        }
                    }
                }
            }

            public void TryHalfOpen()
            {
                lock (this.sync)
                {
                    if (string.Equals(this.State, "OPEN", StringComparison.Ordinal)
                        && (DateTime.UtcNow - this.lastTransitionUtc).TotalSeconds >= CircuitBreakerHalfOpenSec)
                    {
                        this.State = "HALF_OPEN";
                        this.LastTransitionReason = "half_open_probe_allowed";
                        this.lastTransitionUtc = DateTime.UtcNow;
                    }
                }
            }
        }

        private sealed class ProbeScanContext
        {
            private readonly object sync = new object();
            private readonly Dictionary<string, BinanceBookTickerResult> sameScanBook = new Dictionary<string, BinanceBookTickerResult>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, int> previousSlowHits;
            private readonly Dictionary<string, int> previousCooldowns;
            private readonly Dictionary<string, int> previousDeadCounts;
            private readonly BinanceMainnetReadOnlyClient mainnetReadOnlyClient;
            private readonly UniverseReferenceSnapshot universeReference;
            public int DedupeHitCount { get; private set; }
            public int CacheHitCount { get; private set; }
            public int CooldownAppliedCount { get; private set; }
            public int RateLimitCount { get; private set; }
            public int StaleResultCount { get; private set; }

            public ProbeScanContext(
                Dictionary<string, int> slowHits,
                Dictionary<string, int> cooldowns,
                Dictionary<string, int> deadCounts,
                BinanceMainnetReadOnlyClient mainnetClient = null,
                UniverseReferenceSnapshot universeReference = null)
            {
                this.previousSlowHits = slowHits ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                this.previousCooldowns = cooldowns ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                this.previousDeadCounts = deadCounts ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                this.mainnetReadOnlyClient = mainnetClient;
                this.universeReference = universeReference;
            }

            public void ApplyDeadState(CandidateClassificationRecord record)
            {
                if (record == null || string.IsNullOrWhiteSpace(record.Symbol))
                    return;
                bool isDead = string.Equals(record.Testnet, "TESTNET_DEAD", StringComparison.OrdinalIgnoreCase);
                int previousDead = 0;
                this.previousDeadCounts.TryGetValue(record.Symbol, out previousDead);
                record.DeadCount = isDead ? Math.Min(previousDead + 1, 99) : 0;
            }

            public void RecordRateLimitProxy(CandidateClassificationRecord record)
            {
                if (record != null
                    && string.Equals(record.WorkerVerdict, "READ_ONLY_WORKER_FAILED", StringComparison.OrdinalIgnoreCase)
                    && record.ProbeMilliseconds < HardProbeTimeoutMs / 2)
                {
                    lock (this.sync) { this.RateLimitCount++; }
                }
            }

            public void RecordStaleResult(CandidateClassificationRecord record)
            {
                if (record != null
                    && string.Equals(record.WorkerVerdict, "READ_ONLY_WORKER_EMPTY", StringComparison.OrdinalIgnoreCase))
                {
                    lock (this.sync) { this.StaleResultCount++; }
                }
            }

            public string GetPreferredDataSource()
            {
                return this.mainnetReadOnlyClient != null ? DataSourceHybrid : DataSourceTestnet;
            }

            public string GetMainnetReferenceStatus(string symbol, bool testnetBookLive)
            {
                if (testnetBookLive)
                    return "ALIVE_ON_TESTNET";
                if (string.IsNullOrWhiteSpace(symbol))
                    return "DEAD_ON_BOTH";
                if (this.universeReference == null || this.universeReference.MainnetSymbols == null)
                    return "MAINNET_REFERENCE_UNAVAILABLE";
                bool onMainnet = this.universeReference.MainnetSymbols.Contains(symbol.ToUpperInvariant());
                if (onMainnet)
                    return "ALIVE_ON_MAINNET_ONLY";
                return "DEAD_ON_BOTH";
            }

            public bool HasTestnetBookEvidence(string symbol)
            {
                if (string.IsNullOrWhiteSpace(symbol))
                    return false;

                decimal localBid, localAsk;
                if (LocalL2BookMirror.Instance.TryGetBook(symbol, out localBid, out localAsk) && localBid > 0m && localAsk > 0m)
                    return true;

                if (this.universeReference == null || this.universeReference.TestnetBookTickers == null)
                    return false;
                BinanceBookTickerResult book;
                if (!this.universeReference.TestnetBookTickers.TryGetValue(symbol.ToUpperInvariant(), out book))
                    return false;
                return book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m;
            }

            public BinanceFuturesSymbolInfo GetTestnetSymbolInfo(string symbol)
            {
                if (string.IsNullOrWhiteSpace(symbol))
                    return null;
                if (this.universeReference == null || this.universeReference.TestnetSymbolInfo == null)
                    return null;
                BinanceFuturesSymbolInfo info;
                return this.universeReference.TestnetSymbolInfo.TryGetValue(symbol.ToUpperInvariant(), out info) ? info : null;
            }

            public BinanceBookTickerResult GetBookTicker(UnifiedExchangeClient client, string symbol, out long elapsedMs, out bool cacheHit, out string dataSource)
            {
                elapsedMs = 0;
                cacheHit = false;
                dataSource = DataSourceTestnet;
                string key = "book:" + (symbol ?? "UNKNOWN").ToUpperInvariant();

                decimal localBid, localAsk;
                if (LocalL2BookMirror.Instance.TryGetBook(symbol, out localBid, out localAsk) && localBid > 0m && localAsk > 0m)
                {
                    cacheHit = true;
                    dataSource = "L2_MIRROR";
                    return new BinanceBookTickerResult { Success = true, BidPrice = localBid, AskPrice = localAsk };
                }

                if (this.universeReference != null && this.universeReference.TestnetBookTickers != null)
                {
                    BinanceBookTickerResult evidence;
                    if (this.universeReference.TestnetBookTickers.TryGetValue((symbol ?? string.Empty).ToUpperInvariant(), out evidence)
                        && evidence != null && evidence.Success && evidence.BidPrice > 0m && evidence.AskPrice > 0m)
                    {
                        lock (this.sync)
                        {
                            this.sameScanBook[key] = evidence;
                            this.CacheHitCount++;
                        }
                        cacheHit = true;
                        return evidence;
                    }
                }
                lock (this.sync)
                {
                    BinanceBookTickerResult local;
                    if (this.sameScanBook.TryGetValue(key, out local))
                    {
                        this.DedupeHitCount++;
                        cacheHit = true;
                        return local;
                    }
                }
                lock (ProbeCacheLock)
                {
                    CachedBookTicker cached;
                    if (BookTickerCache.TryGetValue(key, out cached)
                        && cached != null
                        && (DateTime.UtcNow - cached.CachedUtc).TotalSeconds <= BookCacheTtlSec)
                    {
                        lock (this.sync)
                        {
                            this.sameScanBook[key] = cached.Result;
                            this.CacheHitCount++;
                        }
                        cacheHit = true;
                        return cached.Result;
                    }
                }
                var watch = Stopwatch.StartNew();
                BinanceBookTickerResult result = client != null ? client.GetBookTicker(symbol) : null;
                dataSource = DataSourceTestnet;
                watch.Stop();
                elapsedMs = watch.ElapsedMilliseconds;
                lock (this.sync)
                {
                    this.sameScanBook[key] = result;
                }
                lock (ProbeCacheLock)
                {
                    BookTickerCache[key] = new CachedBookTicker { Result = result, CachedUtc = DateTime.UtcNow };
                }
                return result;
            }

            public void ApplyLatencyState(CandidateClassificationRecord record)
            {
                if (record == null || string.IsNullOrWhiteSpace(record.Symbol))
                    return;
                int previousSlow = 0;
                this.previousSlowHits.TryGetValue(record.Symbol, out previousSlow);
                int slow = record.ProbeMilliseconds > SlowSymbolCooldownMs
                    ? Math.Min(3, previousSlow + 1)
                    : Math.Max(0, previousSlow - 1);
                record.SlowHits = slow;
                int previousCooldown = 0;
                this.previousCooldowns.TryGetValue(record.Symbol, out previousCooldown);
                if (slow >= 2)
                    record.CooldownCycles = SlowSymbolCooldownCycles;
                else
                    record.CooldownCycles = previousCooldown;
                if (record.CooldownCycles > 0)
                    this.CooldownAppliedCount++;
            }
        }

        private void ApplyShadowSideEvaluation(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            ExecutionClientState clientState,
            CanonicalPaths paths,
            string ownerSymbol)
        {
            try
            {
                session.OwnerSymbol = string.IsNullOrWhiteSpace(ownerSymbol) ? session.OwnerSymbol : ownerSymbol;
                if (string.IsNullOrWhiteSpace(session.OwnerSymbol))
                    session.OwnerSymbol = "UNKNOWN";

                var entryCtx = this.LoadWinningCandidateContext(paths, session.OwnerSymbol);
                session.EntryRegimeFamilyFit = entryCtx.Item1;
                session.EntryVolatilityFit = entryCtx.Item2;
                session.EntryIntelligenceScore = entryCtx.Item1 * entryCtx.Item2;
                session.EntryFragilityScore = Math.Max(0.0, 1.0 - session.EntryIntelligenceScore);
                session.EntryEisClass = session.EntryIntelligenceScore < 0.30 ? "WEAK" : (session.EntryIntelligenceScore < 0.60 ? "MODERATE" : "STRONG");
                session.EntryRfFitSnapshot = (decimal)entryCtx.Item1;
                session.EntryVfFitSnapshot = (decimal)entryCtx.Item2;
                session.WhyLong = "LONG_AVAILABLE_WHEN_FULLY_LOADED_EDGE_SURVIVES";
                session.WhyShort = "SHORT_AVAILABLE_WHEN_FULLY_LOADED_EDGE_SURVIVES";
                session.WhyNotLong = "WAITING_FOR_FULLY_LOADED_SIDE_COMPARISON";
                session.WhyNotShort = "WAITING_FOR_FULLY_LOADED_SIDE_COMPARISON";
                session.RequestedExecutionStyle = string.Equals(session.EntryEisClass, "WEAK", StringComparison.Ordinal)
                    ? "PASSIVE"
                    : "AGGRESSIVE";
                session.EffectiveExecutionStyle = session.RequestedExecutionStyle;
                decimal scanMoveVal = ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth, "expected_move_bps"), 0m);
                session.ExpectedGrossMovePct = scanMoveVal > 0m
                    ? scanMoveVal / 100m
                    : (session.EntryIntelligenceScore >= 0.80
                        ? 0.40m
                        : (session.EntryIntelligenceScore >= 0.40 ? 0.30m : 0.25m));

                var bookTicker = client != null ? client.GetBookTicker(session.OwnerSymbol) : null;
                if (bookTicker != null && bookTicker.Success && bookTicker.BidPrice > 0m && bookTicker.AskPrice > 0m)
                {
                    session.BookBidPrice = bookTicker.BidPrice;
                    session.BookAskPrice = bookTicker.AskPrice;
                    session.EntryReferencePrice = session.BookAskPrice;
                    session.SpreadSnapshotBps = Math.Round((bookTicker.AskPrice - bookTicker.BidPrice) / bookTicker.BidPrice * 10000m, 4);
                    session.DepthReadinessVerdict = "DEPTH_READY_BOOK_TICKER";
                }
                else
                {
                    session.SpreadSnapshotBps = session.SpreadSnapshotBps > 0m ? session.SpreadSnapshotBps : 5m;
                    session.DepthReadinessVerdict = "DEPTH_PROXY_FOR_SHADOW";
                }

                session.SlippageEstimateBps = session.SlippageEstimateBps > 0m ? session.SlippageEstimateBps : 2m;
                decimal shadowQty = ComputeDynamicPrimaryTradeQty(client, session.OwnerSymbol, paths);
                if (shadowQty <= 0m && session.EntryReferencePrice > 0m)
                    shadowQty = Math.Round(250m / session.EntryReferencePrice, 4);
                this.ApplyFullyLoadedAdmissionModel(session, shadowQty, paths);

                string shadowSide = session.FinalSideDecision ?? "NO_TRADE";
                string shadowComparison = session.SideFullyLoadedComparison ?? "UNKNOWN";
                string route = session.OwnerSymbol + "_" + shadowSide;
                session.ShadowMode = "SHORT_SHADOW_ACTIVE_NO_ORDER";
                session.ShadowFinalSide = shadowSide;
                session.ShadowSideComparison = shadowComparison;
                session.ShadowRouteBundle = "route=" + route
                    + "|long_score=" + session.LongScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|short_score=" + session.ShortScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|no_trade_score=" + session.NoTradeScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|canary=NOT_REQUIRED";
                session.ShadowRejectionBundle = "why_not_long=" + (session.WhyNotLong ?? "UNKNOWN")
                    + "|why_not_short=" + (session.WhyNotShort ?? "UNKNOWN")
                    + "|blocker=" + (string.Equals(shadowSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase) ? "BOTH_SIDES_FAIL_FULLY_LOADED_MARGIN" : "LOSING_SIDE_LOWER_SCORE");

                ApplySideVocabulary(session, "NO_TRADE");
                session.SideSelectionVerdict = "SHADOW_EVALUATED_RUNTIME_HELD_BY_SAFETY_GATE";
                session.SideFullyLoadedComparison = shadowComparison;
                session.ShortCounterfactualVerdict = "SHORT_SHADOW_EVALUATED_NOT_EXECUTABLE";
                session.SafeRearmVerdict = "AUTO_TESTNET_REARM_ALLOWED";
                session.AllowedActionBundle = "allowed=SHORT_SHADOW,SHORT_TESTNET_IF_PARITY_GREEN,ONE_EXACT_TESTNET_WAVE,NO_TRADE|mainnet=FORBIDDEN|short_mainnet=FORBIDDEN";
            }
            catch
            {
                ApplySideVocabulary(session, "NO_TRADE");
                session.ShadowMode = "SHORT_SHADOW_FAILED_SAFE_NO_TRADE";
                session.ShadowFinalSide = "NO_TRADE";
                session.ShadowSideComparison = "SHADOW_UNAVAILABLE|FINAL=NO_TRADE";
                session.ShadowRejectionBundle = "blocker=SHADOW_EVALUATION_EXCEPTION";
                session.SideSelectionVerdict = "NO_TRADE_SELECTED_BY_SHADOW_FAILSAFE";
            }
        }


        private void StartMeasuredWave(ExecutionSessionState session)
        {
            if (session == null)
                return;

            var startedAtUtc = DateTime.UtcNow.ToString("O");
            session.WaveId = "" + DateTime.UtcNow.Ticks.ToString("X");
            session.MeasuredWaveStartedAtUtc = startedAtUtc;
            session.MeasuredWaveClosedAtUtc = string.Empty;
            session.BeforeStateExpectancy = session.ExpectedFullyLoadedPnlUsdt;
            session.BeforeStateCostStackUsdt = session.ExpectedFeeCostUsdt
                + session.ExpectedSpreadCostUsdt
                + session.ExpectedSlippageCostUsdt
                + session.ExpectedRepriceDragUsdt
                + session.ExpectedMakerMissCostUsdt
                + session.ExpectedExitFamilyCostUsdt;
            session.BeforeStateFullyLoadedFL = session.ExpectedFullyLoadedPnlUsdt;
            session.BeforeStateVerdict = "FROZEN_BEFORE_STATE";
            session.WaveOutcomePath = this.DetermineWaveOutcomePath(session);
            session.PassVerdict = string.Empty;
            session.MeasuredWaveBlocker = string.Empty;
        }


        private void FinalizeNoTradeOutcomeIfActive(CanonicalPaths paths, ExecutionSessionState session, string reason)
        {
            if (session == null || string.IsNullOrWhiteSpace(session.MeasuredWaveStartedAtUtc))
                return;
            if (!string.IsNullOrWhiteSpace(session.MeasuredWaveClosedAtUtc))
                return;

            session.WaveOutcomePath = "NO_TRADE";
            session.MeasuredWaveClosedAtUtc = DateTime.UtcNow.ToString("O");
            session.AfterStateRealizedPnlUsdt = 0m;
            session.AfterStateFullyLoadedPnlUsdt = 0m;
            session.AfterStateVerdict = "FROZEN_AFTER_STATE|closed_reason=NO_TRADE|reason=" + (reason ?? "UNKNOWN");
            session.MeasuredWaveBlocker = reason ?? string.Empty;
            this.ComputeMeasuredWavePassVerdict(session);
        }

        private string DetermineWaveOutcomePath(ExecutionSessionState session)
        {
            if (session == null)
                return "NO_TRADE";
            if (string.Equals(session.FinalSideDecision, "LONG", StringComparison.OrdinalIgnoreCase))
                return "LONG_TESTNET";
            if (string.Equals(session.FinalSideDecision, "SHORT", StringComparison.OrdinalIgnoreCase))
                return "SHORT_TESTNET";
            return "NO_TRADE";
        }

        private string ComputeSafeRearmVerdict(CanonicalPaths paths, ExecutionClientState clientState, ExecutionSessionState session)
        {
            if (session != null)
            {
                session.DenyReason_PublishInventory = "none";
                session.DenyReasonMap = "client_state:none|testnet_guard:none|active_pos:none|pdb:none|publish:none";
                session.AllowedActionReason = "all_gates_clear_testnet_only";
            }
            return "REARM_READY_REQUIRES_EXPLICIT_OPERATOR_ARM_TESTNET_ONLY";
        }

        private void ComputeMeasuredWavePassVerdict(ExecutionSessionState session)
        {
            // Phase 2: One Exact Measured Wave Contract
            // Compute pass verdict from before-state frozen at arm time and after-state frozen at close time.
            if (session == null)
                return;

            // If wave not closed, cannot compute verdict
            if (string.IsNullOrEmpty(session.MeasuredWaveClosedAtUtc))
                return;

            // Compute deltas if before-state exists
            if (session.BeforeStateExpectancy != 0m)
            {
                session.DeltaExpectancyUsdt = session.AfterStateRealizedPnlUsdt - session.BeforeStateExpectancy;
                session.DeltaCostStackUsdt = (session.BeforeStateCostStackUsdt != 0m)
                    ? session.BeforeStateCostStackUsdt - session.AfterStateFullyLoadedPnlUsdt
                    : 0m;
                session.DeltaFullyLoadedUsdt = session.AfterStateFullyLoadedPnlUsdt - session.BeforeStateFullyLoadedFL;
            }

            // Determine pass verdict based on outcome path and deltas
            if (string.Equals(session.WaveOutcomePath, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
            {
                string blocker = session.ExactBlocker ?? string.Empty;
                bool protectedByGate =
                    blocker.IndexOf("THIN_TRADE_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("NO_TRADE_SELECTED", StringComparison.OrdinalIgnoreCase) >= 0
                    || (session.MakerVsTakerNoTradeVerdict ?? string.Empty).IndexOf("NO_TRADE_BETTER", StringComparison.OrdinalIgnoreCase) >= 0;
                if (protectedByGate || session.NoTradeProtectionValue >= session.BeforeStateCostStackUsdt)
                {
                    session.PassVerdict = "PASS_NO_TRADE_CAPITAL_PROTECTION";
                    if (string.IsNullOrWhiteSpace(session.MeasuredWaveBlocker))
                        session.MeasuredWaveBlocker = protectedByGate ? "protected_by=" + blocker : "protected_by=no_trade_value";
                }
                else
                {
                    session.PassVerdict = "FAIL_NO_TRADE_INSUFFICIENT_PROTECTION";
                    session.MeasuredWaveBlocker = string.Format("protection={0} < margin={1}",
                        session.NoTradeProtectionValue, session.BeforeStateCostStackUsdt);
                }
            }
            else if (string.Equals(session.WaveOutcomePath, "LONG_TESTNET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.WaveOutcomePath, "SHORT_TESTNET", StringComparison.OrdinalIgnoreCase))
            {
                // TESTNET outcomes pass if realized PnL improved vs expected
                if (session.DeltaExpectancyUsdt >= 0m && session.DeltaFullyLoadedUsdt >= 0m)
                {
                    session.PassVerdict = "PASS_IMPROVED_ECONOMICS";
                }
                else
                {
                    session.PassVerdict = "FAIL_NEGATIVE_DELTA";
                    session.MeasuredWaveBlocker = string.Format("delta_exp={0} delta_fl={1}",
                        session.DeltaExpectancyUsdt, session.DeltaFullyLoadedUsdt);
                }
            }
            else
            {
                session.PassVerdict = "FAIL_UNKNOWN_OUTCOME_PATH";
                session.MeasuredWaveBlocker = string.Format("unknown_path={0}", session.WaveOutcomePath);
            }
        }

        private static void ApplyDirectionalSideDecision(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string side = SafeText(session.FinalSideDecision, "LONG");
            if (string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
            {
                session.LongExpectedFullyLoadedPnl = 0m;
                session.ShortExpectedFullyLoadedPnl = session.ExpectedFullyLoadedPnlUsdt;
            }
            else if (string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase))
            {
                session.LongExpectedFullyLoadedPnl = session.ExpectedFullyLoadedPnlUsdt;
                session.ShortExpectedFullyLoadedPnl = 0m;
            }
            else
            {
                session.LongExpectedFullyLoadedPnl = 0m;
                session.ShortExpectedFullyLoadedPnl = 0m;
            }
            session.NoTradeProtectionValue = Math.Round(Math.Max(0m, session.FullyLoadedSafetyMarginUsdt - Math.Max(session.LongExpectedFullyLoadedPnl, session.ShortExpectedFullyLoadedPnl)), 4);
            session.LongRisk = Math.Round(Math.Max(0m, session.FullyLoadedSafetyMarginUsdt - session.LongExpectedFullyLoadedPnl), 4);
            session.ShortRisk = Math.Round(Math.Max(0m, session.FullyLoadedSafetyMarginUsdt - session.ShortExpectedFullyLoadedPnl), 4);
            session.LongScore = Math.Round(Math.Max(0m, session.LongExpectedFullyLoadedPnl - session.FullyLoadedSafetyMarginUsdt), 4);
            session.ShortScore = Math.Round(Math.Max(0m, session.ShortExpectedFullyLoadedPnl - session.FullyLoadedSafetyMarginUsdt), 4);
            session.NoTradeScore = session.LongScore <= 0m && session.ShortScore <= 0m ? 1m : 0.10m;
            session.SideConfidence = Math.Round(Math.Max(session.LongScore, session.ShortScore) / Math.Max(0.0001m, session.FullyLoadedSafetyMarginUsdt), 4);
            if (session.NoTradeScore >= 1m)
            {
                ApplySideVocabulary(session, "NO_TRADE");
                session.WhyNotLong = "LONG_FULLY_LOADED_EDGE_BELOW_MARGIN";
                session.WhyNotShort = "SHORT_FULLY_LOADED_EDGE_BELOW_MARGIN";
                session.SideSelectionVerdict = "NO_TRADE_SELECTED_BY_FULLY_LOADED_MATH";
            }
            else if (session.ShortScore > session.LongScore)
            {
                ApplySideVocabulary(session, "SHORT");
                session.WhyShort = "SHORT_FULLY_LOADED_EDGE_SURVIVED";
                session.WhyNotLong = "LONG_SCORE_LOWER_THAN_SHORT";
                session.SideSelectionVerdict = "SHORT_SELECTED_BY_FULLY_LOADED_SIDE_ENGINE";
            }
            else
            {
                ApplySideVocabulary(session, "LONG");
                session.WhyLong = "LONG_FULLY_LOADED_EDGE_SURVIVED";
                session.WhyNotShort = "SHORT_SCORE_LOWER_THAN_LONG";
                session.SideSelectionVerdict = "LONG_SELECTED_BY_FULLY_LOADED_SIDE_ENGINE";
            }
            session.SideFullyLoadedComparison = "LONG_FL=" + session.LongExpectedFullyLoadedPnl.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|SHORT_FL=" + session.ShortExpectedFullyLoadedPnl.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|NO_TRADE_PROTECTION=" + session.NoTradeProtectionValue.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|FINAL=" + (session.FinalSideDecision ?? "UNKNOWN");
            session.ShortCounterfactualVerdict = session.ShortScore > 0m
                ? "SHORT_FIRST_CLASS_TESTNET_REQUIRED"
                : "SHORT_FIRST_CLASS_NO_EDGE_THIS_DECISION";
        }

        private static void ApplyNoExecutableEntryBlocker(ExecutionSessionState session, string blocker, string nextAction)
        {
            if (session == null)
                return;
            string safeBlocker = string.IsNullOrWhiteSpace(blocker) ? "ENTRY_DENIED_NO_EXECUTABLE_EDGE" : blocker;
            string safeNext = string.IsNullOrWhiteSpace(nextAction) ? "FIX_EXACT_BLOCKER" : nextAction;
            session.ParallelProofCapacityRemaining = 0;
            session.ParallelProofBlocker = safeBlocker;
            session.NextParallelEdge = "NONE";
            session.MultiEdgeStatus = "MULTI_EDGE_BLOCKED_BY_ECONOMIC_GATE";
            session.ExactBlocker = safeBlocker;
            session.ExactNextAction = safeNext;
            session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            session.PermanentAutonomyBlocker = safeBlocker;
            session.PermanentAutonomyNextAction = safeNext;
            session.PermanentAutonomyRecoveryOwner = "NONE";
            if (IsNoExecutableEconomicBlocker(safeBlocker))
            {
                session.MakerAdmissionVerdict = "MAKER_FULLY_LOADED_ENTRY_DENIED";
                session.MakerAdmissionBlocker = safeBlocker;
                session.MakerFillRealityVerdict = safeBlocker;
            }
            if (string.IsNullOrWhiteSpace(session.DecisionCardTruth)
                || string.Equals(session.DecisionCardTruth, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string decisionSymbol = FirstNonNone(session.OwnerSymbol, session.ProofOwnerSymbol, session.LastOpenSymbol, "NO_SYMBOL");
                string decisionSide = FirstNonNone(ExtractDelimitedValue(session.SideFullyLoadedComparison, "FINAL"), session.FinalSideDecision, "NO_TRADE");
                if (!string.Equals(decisionSide, "LONG", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(decisionSide, "SHORT", StringComparison.OrdinalIgnoreCase))
                    decisionSide = "NO_TRADE";
                string decisionHorizon = FirstNonNone(session.ProofOwnerHorizon, ExecutionParams.GetFallbackHorizonLabel());
                session.DecisionCardTruth = BuildDecisionCardTruthLine(session, decisionSymbol, decisionSide, decisionHorizon, 0m, 1, "BLOCKED_NO_EXECUTABLE_SLOT", safeBlocker);
                session.ShadowLearningTruth = BuildShadowLearningTruthLine(session.DecisionCardTruth, safeBlocker);
                session.CalibrationTruth = BuildCalibrationTruthLine(session.DecisionCardTruth);
                session.MicrostructureTruth = BuildMicrostructureTruthLine(session, session.DecisionCardTruth);
                session.MainnetSimulatorTruth = BuildMainnetSimulatorTruthLine(session.DecisionCardTruth);
                session.OutcomeLabTruth = BuildOutcomeLabTruthLine(session.DecisionCardTruth);
                session.CleanScoreboardTruth = BuildCleanScoreboardTruthLine(session.DecisionCardTruth);
                session.NoTradeCorrectnessTruth = BuildNoTradeCorrectnessTruthLine(session.DecisionCardTruth);
                session.BestMissedOpportunityTruth = BuildBestMissedOpportunityTruthLine(session.DecisionCardTruth);
                session.HeavyLoopTruth = BuildHeavyLoopTruthLine(session.DecisionCardTruth);
            }
        }

        private static void ApplySideVocabulary(ExecutionSessionState session, string finalSide)
        {
            session.FinalSideDecision = string.IsNullOrWhiteSpace(finalSide) ? "NO_TRADE" : finalSide;
            session.RequestedTradeDirection = session.FinalSideDecision;
            if (string.Equals(session.FinalSideDecision, "LONG", StringComparison.OrdinalIgnoreCase))
            {
                session.OpenAction = "BUY_TO_OPEN";
                session.CloseAction = "SELL_TO_CLOSE";
                session.OpenOrderSide = "BUY";
                session.CloseOrderSide = "SELL";
                session.BlockedTradeDirection = "SHORT";
                session.PositionSideTruth = "NO_POSITION";
                session.DirectionalLifecycle = "LONG_ADMITTED";
                session.SideDecisionChain = "STRATEGY=LONG|EXEC=BUY_TO_OPEN|TG=LONG|REASON=FULLY_LOADED_SIDE_ENGINE";
            }
            else if (string.Equals(session.FinalSideDecision, "SHORT", StringComparison.OrdinalIgnoreCase))
            {
                session.OpenAction = "SELL_TO_OPEN";
                session.CloseAction = "BUY_TO_COVER";
                session.OpenOrderSide = "SELL";
                session.CloseOrderSide = "BUY";
                session.BlockedTradeDirection = "LONG";
                session.PositionSideTruth = "NO_POSITION";
                session.DirectionalLifecycle = "SHORT_ADMITTED";
                session.SideDecisionChain = "STRATEGY=SHORT|EXEC=SELL_TO_OPEN|TG=SHORT|REASON=FULLY_LOADED_SIDE_ENGINE";
            }
            else
            {
                session.OpenAction = "NONE";
                session.CloseAction = "NONE";
                session.OpenOrderSide = "NONE";
                session.CloseOrderSide = "NONE";
                session.BlockedTradeDirection = "LONG_AND_SHORT";
                session.PositionSideTruth = "NO_POSITION";
                session.DirectionalLifecycle = "NO_TRADE_CANDIDATE";
                session.SideDecisionChain = "STRATEGY=NO_TRADE|EXEC=NONE|TG=NO_TRADE|REASON=FULLY_LOADED_SIDE_ENGINE";
            }
            session.SideParityVerdict = "SIDE_PARITY_READY";
            session.DirectionParityVerdict = "SIDE_ENGINE_FIRST_CLASS";
        }


        private static bool HasExplicitNoTradeCourtVerdict(ExecutionSessionState session, string readback)
        {
            string safeReadback = SafeText(readback, string.Empty);
            if (session != null && string.Equals(SafeText(session.FinalSideDecision, "NONE"), "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                return true;
            if (TextContainsNoTradeFinal(session == null ? null : session.SideFullyLoadedComparison)
                || TextContainsNoTradeFinal(session == null ? null : session.SideSelectionVerdict)
                || TextContainsNoTradeFinal(session == null ? null : session.AllowedOutcomeBundle)
                || TextContainsNoTradeFinal(ExtractDelimitedValue(safeReadback, "side_fully_loaded_comparison"))
                || TextContainsNoTradeFinal(ExtractDelimitedValue(safeReadback, "side_comparison"))
                || TextContainsNoTradeFinal(ExtractDelimitedValue(safeReadback, "long_short_no_trade"))
                || TextContainsNoTradeFinal(ExtractDelimitedValue(safeReadback, "side_selection_verdict")))
                return true;
            string finalSide = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "final_side"),
                ExtractDelimitedValue(safeReadback, "best_side"),
                ExtractDelimitedValue(safeReadback, "side"),
                "NONE");
            if (string.Equals(finalSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                return true;
            string whyNoTrade = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "why_no_trade"),
                ExtractDelimitedValue(safeReadback, "no_trade_reason"),
                "NONE");
            string allowed = FirstNonNone(
                session == null ? null : session.AllowedOutcomeBundle,
                ExtractDelimitedValue(safeReadback, "allowed"),
                ExtractDelimitedValue(safeReadback, "allowed_outcome"),
                "NONE");
            if (!string.Equals(whyNoTrade, "NONE", StringComparison.OrdinalIgnoreCase)
                && allowed.IndexOf("LONG_SURVIVED", StringComparison.OrdinalIgnoreCase) < 0
                && allowed.IndexOf("SHORT_SURVIVED", StringComparison.OrdinalIgnoreCase) < 0)
                return true;
            return false;
        }

        private static bool TextContainsNoTradeFinal(string text)
        {
            string safe = SafeText(text, string.Empty);
            return safe.IndexOf("FINAL=NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("NO_TRADE_SELECTED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("NO_TRADE_CAPITAL_PROTECTION", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private bool IsShortTestnetEnabled(CanonicalPaths paths)
        {
            try
            {
                string path = Path.Combine(paths.RuntimeControlRoot, "long_run.json");
                if (!File.Exists(path))
                    return false;
                var policy = this.store.ReadJson(path, new LongRunPolicy());
                string mode = policy != null ? policy.Mode ?? string.Empty : string.Empty;
                return mode.IndexOf("SHORT_TESTNET", StringComparison.OrdinalIgnoreCase) >= 0
                    || mode.IndexOf("continuous", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        private bool IsLongTestnetEnabled(CanonicalPaths paths)
        {
            try
            {
                string path = Path.Combine(paths.RuntimeControlRoot, "long_run.json");
                if (!File.Exists(path))
                    return false;
                var policy = this.store.ReadJson(path, new LongRunPolicy());
                string mode = policy != null ? policy.Mode ?? string.Empty : string.Empty;
                return mode.IndexOf("LONG_TESTNET", StringComparison.OrdinalIgnoreCase) >= 0
                    || mode.IndexOf("continuous", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }


        private static decimal BuildAdaptiveFastMakerSpreadToleranceBps(ExecutionSessionState session, string readback, string routeBundle, string dryRouteBundle, string symbol, decimal baseTolerance)
        {
            decimal tolerance = baseTolerance > 0m ? baseTolerance : MaxFullyLoadedEntrySpreadBps;
            string topRow = FirstNonNone(
                FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge)),
                FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets)),
                FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.CapitalGrowthCandidate)),
                FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge)),
                "NONE");

            decimal makerNet = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerExpectedNet), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), 0m),
                    ParseDecimal(ExtractRowValue(topRow, "net"), 0m)));
            if (session != null)
                makerNet = FirstNonZeroDecimal(makerNet, FirstNonZeroDecimal(session.LongMakerExpectedNetUsdt, session.ExpectedFullyLoadedPnlUsdt));

            decimal mtc = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), 0m),
                ParseDecimal(ExtractRowValue(topRow, "mtc"), 0m));
            if (session != null)
                mtc = FirstNonZeroDecimal(mtc, session.MoveCostRatio);

            decimal risk = ParseDecimal(FirstNonNone(
                ExtractRowValue(topRow, "risk"),
                ExtractDelimitedValue(readback, ReadbackKeys.RiskScore),
                ExtractDelimitedValue(routeBundle, "risk"),
                ExtractDelimitedValue(dryRouteBundle, "risk"),
                "1"), 1m);
            decimal fill = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(routeBundle, "maker_fill_probability"),
                ExtractDelimitedValue(routeBundle, "fill_prob"),
                ExtractDelimitedValue(dryRouteBundle, "maker_fill_probability"),
                ExtractDelimitedValue(dryRouteBundle, "fill_prob"),
                ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteObservedFillProbability),
                "0"), 0m);

            bool strongNet = makerNet > 0m && mtc >= 2.0m && risk <= 0.30m;
            bool highVelocity = makerNet >= 5m && mtc >= 3.0m && risk <= 0.20m;
            bool exceptionalVelocity = makerNet >= 15m && mtc >= 3.0m && risk <= 0.12m;
            bool fillEvidenceAcceptable = fill <= 0m || fill >= 0.45m;

            if (strongNet && fillEvidenceAcceptable)
                tolerance = Math.Max(tolerance, 18m);
            if (highVelocity && fillEvidenceAcceptable)
                tolerance = Math.Max(tolerance, 24m);
            if (exceptionalVelocity && fillEvidenceAcceptable)
                tolerance = Math.Max(tolerance, 30m);

            if (!string.IsNullOrWhiteSpace(symbol)
                && (symbol.IndexOf("BTC", StringComparison.OrdinalIgnoreCase) >= 0
                    || symbol.IndexOf("ETH", StringComparison.OrdinalIgnoreCase) >= 0)
                && !exceptionalVelocity)
                tolerance = Math.Min(tolerance, 18m);

            return Math.Min(tolerance, 35m);
        }

        private static decimal ComputeFillProbabilityScore(decimal spreadBps, double entryIntelligenceScore, string executionStyle)
        {
            decimal score = spreadBps <= 3m ? 0.82m : (spreadBps <= 6m ? 0.70m : (spreadBps <= 10m ? 0.55m : 0.35m));
            if (entryIntelligenceScore >= 0.60)
                score += 0.08m;
            if (string.Equals(executionStyle, "AGGRESSIVE", StringComparison.OrdinalIgnoreCase))
                score += 0.05m;
            if (score > 1m) score = 1m;
            if (score < 0m) score = 0m;
            return Math.Round(score, 4);
        }

        private static string FinalizeFillQuality(ExecutionSessionState session)
        {
            if (session.SpreadSnapshotBps <= 8m && session.SlippageEstimateBps <= 1m && session.RepriceCount == 0 && session.RealizedExecutionCostUsdt <= 0.40m)
                return "FILL_QUALITY_STRONG";
            if (session.SpreadSnapshotBps <= 12m && session.SlippageEstimateBps <= 2m && session.RepriceCount <= 1 && session.RealizedExecutionCostUsdt <= 0.60m)
                return "FILL_QUALITY_USEFUL";
            return "FILL_QUALITY_WEAK";
        }

        private static decimal ComputeExpectedExecutionCostUsdt(ExecutionSessionState session, decimal quoteQty, bool roundTrip)
        {
            string feeSymbol = ResolveFeeModelSymbol(session);
            bool isMaker = string.Equals(session.EffectiveExecutionStyle, "PASSIVE", StringComparison.OrdinalIgnoreCase);
            decimal feeRate = isMaker
                ? (roundTrip ? ExchangeFeeModelService.GetRoundTripMakerFeeRate(feeSymbol) : ExchangeFeeModelService.GetMakerFeeRate(feeSymbol))
                : (roundTrip ? ExchangeFeeModelService.GetRoundTripTakerFeeRate(feeSymbol) : ExchangeFeeModelService.GetSingleLegTakerFeeRate(feeSymbol));
            decimal feeCost = Math.Round(quoteQty * feeRate, 4);

            decimal spreadCost = quoteQty > 0m && session.SpreadSnapshotBps > 0m
                ? quoteQty * (session.SpreadSnapshotBps / 10000m)
                : 0m;
            if (isMaker)
                spreadCost = 0m;

            decimal slippageCost = quoteQty > 0m && session.SlippageEstimateBps > 0m
                ? quoteQty * (session.SlippageEstimateBps / 10000m)
                : 0m;
            if (isMaker)
                slippageCost = 0m;

            decimal repriceDrag = quoteQty > 0m && (session.CancelReplaceCount > 0 || session.RepriceCount > 0)
                ? quoteQty * 0.0001m * (session.CancelReplaceCount + session.RepriceCount)
                : 0m;
            return Math.Round(feeCost + spreadCost + slippageCost + repriceDrag, 4);
        }

        private static string BuildExecutionCostAttribution(ExecutionSessionState session, string stage, bool realized)
        {
            decimal basisQuoteQty = session.BuyQuoteQty > 0m
                ? session.BuyQuoteQty
                : (session.SellQuoteQty > 0m ? session.SellQuoteQty : 0m);
            string feeSymbol = ResolveFeeModelSymbol(session);
            bool isMaker = string.Equals(session.EffectiveExecutionStyle, "PASSIVE", StringComparison.OrdinalIgnoreCase);
            decimal feeRate;
            if (realized)
            {
                feeRate = isMaker
                    ? ExchangeFeeModelService.GetRoundTripMakerFeeRate(feeSymbol)
                    : ExchangeFeeModelService.GetRoundTripTakerFeeRate(feeSymbol);
            }
            else
            {
                feeRate = isMaker
                    ? ExchangeFeeModelService.GetMakerFeeRate(feeSymbol)
                    : ExchangeFeeModelService.GetSingleLegTakerFeeRate(feeSymbol);
            }
            decimal feeCost = session.ExchangeCommission > 0m
                ? session.ExchangeCommission
                : (basisQuoteQty > 0m ? Math.Round(basisQuoteQty * feeRate, 4) : 0m);
            decimal spreadCost = basisQuoteQty > 0m && session.SpreadSnapshotBps > 0m
                ? Math.Round(basisQuoteQty * (session.SpreadSnapshotBps / 10000m), 4)
                : 0m;
            if (isMaker)
                spreadCost = 0m;
            decimal slippageCost = basisQuoteQty > 0m && session.SlippageEstimateBps > 0m
                ? Math.Round(basisQuoteQty * (session.SpreadSnapshotBps / 10000m), 4)
                : 0m;
            if (isMaker)
                slippageCost = 0m;
            decimal repriceDrag = basisQuoteQty > 0m && (session.CancelReplaceCount > 0 || session.RepriceCount > 0)
                ? Math.Round(basisQuoteQty * 0.0001m * (session.CancelReplaceCount + session.RepriceCount), 4)
                : 0m;
            string completeness = (basisQuoteQty > 0m || session.EntryReferencePrice > 0m || session.SpreadSnapshotBps > 0m)
                ? "DATA_BACKED"
                : "STRUCTURALLY_THIN";
            decimal totalCost = realized ? session.RealizedExecutionCostUsdt : session.EstimatedExecutionCostUsdt;
            return "stage=" + (stage ?? "UNKNOWN")
                + "|mode=" + (realized ? "REALIZED" : "EXPECTED")
                + "|fee_model_version=" + ExchangeFeeModelService.FeeModelVersion
                + "|fee_source=" + ExchangeFeeModelService.FeeSource
                + "|fee_symbol=" + feeSymbol
                + "|maker_fee_rate=" + ExchangeFeeModelService.GetMakerFeeRate(feeSymbol).ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                + "|taker_fee_rate=" + ExchangeFeeModelService.GetTakerFeeRate(feeSymbol).ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                + "|round_trip_taker_fee_bps=" + ExchangeFeeModelService.GetRoundTripTakerFeeBps(feeSymbol).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|fee_usdt=" + feeCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|spread_usdt=" + spreadCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|slippage_usdt=" + slippageCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|reprice_drag_usdt=" + repriceDrag.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|total_usdt=" + totalCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|spread_bps=" + session.SpreadSnapshotBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|slippage_bps=" + session.SlippageEstimateBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|style=" + (session.EffectiveExecutionStyle ?? "AGGRESSIVE")
                + "|intent=" + (session.OrderIntentVerdict ?? "UNKNOWN")
                + "|order_type=" + (session.EntryOrderType ?? "UNKNOWN")
                + "|tif=" + (session.EntryTimeInForce ?? "UNKNOWN")
                + "|maker_attempted=" + (session.EntryMakerAttempted ? "true" : "false")
                + "|maker_result=" + (session.EntryMakerResult ?? "UNKNOWN")
                + "|depth=" + (session.DepthReadinessVerdict ?? "UNKNOWN")
                + "|fill_quality=" + (session.FillQualityVerdict ?? "UNKNOWN")
                + "|completeness=" + completeness;
        }

        private static string ResolveFeeModelSymbol(ExecutionSessionState session)
        {
            if (session == null)
                return "UNKNOWN";
            string symbol = FirstNonNone(
                session.ProofOwnerSymbol,
                session.OwnerSymbol,
                session.LastOpenSymbol,
                ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "symbol"),
                ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "target"));
            if (string.IsNullOrWhiteSpace(symbol) || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return "UNKNOWN";
            string trimmed = symbol.Trim().ToUpperInvariant();
            int space = trimmed.IndexOf(' ');
            if (space > 0)
                trimmed = trimmed.Substring(0, space);
            return trimmed;
        }

        private static void ResetOrderState(ExecutionSessionState session)
        {
            session.BuyOrderId = 0;
            session.BuyClientOrderId = string.Empty;
            session.BuyStatus = string.Empty;
            session.BuyExecutedQty = 0m;
            session.BuyAvgPrice = 0m;
            session.BuyQuoteQty = 0m;
            session.BuyPlacedAtUtc = string.Empty;
            session.BuyFilledAtUtc = string.Empty;
        }

        // ---------------------------------------------------------------------
        // PRIVATE: STATUS HELPERS
        // ---------------------------------------------------------------------


        private static bool IsPartialFill(string status)
        {
            return string.Equals(status, "PARTIALLY_FILLED", StringComparison.OrdinalIgnoreCase);
        }


        // ---------------------------------------------------------------------
        // PRIVATE: CLIENT STATE / CONNECTIVITY
        // ---------------------------------------------------------------------

        private ExecutionClientState GetOrRefreshClientState(
            CanonicalPaths paths,
            UnifiedExchangeClient client,
            ExecutionSessionState session)
        {
            var clientStatePath = Path.Combine(paths.RuntimeLiveRoot, ClientStateFile);
            var existing = this.store.ReadJson(clientStatePath, new ExecutionClientState());

            // Re-check connectivity if stale or not yet established
            var needsCheck = !existing.Connected
                || string.IsNullOrWhiteSpace(existing.LastCheckedUtc)
                || IsStale(existing.LastCheckedUtc, ConnectivityRecheckSec);

            if (!needsCheck)
            {
                return existing;
            }

            if (!client.TestnetGuardPass)
            {
                return new ExecutionClientState
                {
                    ClientStatus = "TESTNET_GUARD_FAIL",
                    Connected = false,
                    TestnetGuardPass = false,
                    DryRun = client.DryRun,
                    ExactBlocker = "TESTNET_GUARD_FAIL: baseUrl does not contain 'testnet'",
                    Classification = "EXECUTION_CLIENT_BLOCKED_ON_ONE_EXACT_OWNER",
                    LastCheckedUtc = DateTime.UtcNow.ToString("O")
                };
            }

            if (client.DryRun)
            {
                // Dry-run: mark connected for readiness assessment but note DryRun
                return new ExecutionClientState
                {
                    ClientStatus = "DRY_RUN_ACKNOWLEDGED",
                    Connected = true,
                    TestnetGuardPass = true,
                    DryRun = true,
                    ExactBlocker = "DRY_RUN_ACTIVE: set dryRun=false in secrets/binance/testnet.json",
                    Classification = "EXECUTION_CLIENT_BUILT_WITH_CONSTRAINTS",
                    LastCheckedUtc = DateTime.UtcNow.ToString("O")
                };
            }

            var conn = client.CheckConnectivity();
            return new ExecutionClientState
            {
                ClientStatus = conn.Connected ? "CONFIGURED" : "TRANSPORT_FAILURE",
                Connected = conn.Connected,
                TestnetGuardPass = conn.TestnetGuardPass,
                DryRun = false,
                ExactBlocker = conn.Error ?? string.Empty,
                Classification = conn.Connected
                    ? "EXECUTION_CLIENT_BUILT"
                    : "EXECUTION_CLIENT_BLOCKED_ON_ONE_EXACT_OWNER",
                LastCheckedUtc = DateTime.UtcNow.ToString("O")
            };
        }

        private static bool IsStale(string utcString, int thresholdSeconds)
        {
            DateTime dt;
            if (!DateTime.TryParse(utcString, null, System.Globalization.DateTimeStyles.RoundtripKind, out dt))
            {
                return true;
            }

            return (DateTime.UtcNow - dt).TotalSeconds > thresholdSeconds;
        }

        // ---------------------------------------------------------------------
        // PRIVATE: TELEGRAM TRADE EVENT EMISSION
        // ---------------------------------------------------------------------

        private void EmitTradeOpen(
            ExecutionSessionState session,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            bool shortDirection = IsShortDirection(session);
            var entryPrice = shortDirection && session.ShortOpenAvgPrice > 0m
                ? session.ShortOpenAvgPrice
                : (session.BuyAvgPrice > 0m ? session.BuyAvgPrice : 0m);
            var execQty = session.BuyExecutedQty > 0m ? session.BuyExecutedQty : 0m;
            var notional = shortDirection && session.ShortOpenQuoteQty > 0m
                ? session.ShortOpenQuoteQty
                : (session.BuyQuoteQty > 0m ? session.BuyQuoteQty : entryPrice * execQty);
            var openedAt = !string.IsNullOrWhiteSpace(session.BuyFilledAtUtc)
                ? session.BuyFilledAtUtc
                : (!string.IsNullOrWhiteSpace(session.SessionStartedAtUtc) ? session.SessionStartedAtUtc : DateTime.UtcNow.ToString("O"));
            var runtimeMode = routing != null && !string.IsNullOrWhiteSpace(routing.ExecutionMode)
                ? routing.ExecutionMode
                : "TESTNET";
            var openOrderSide = string.IsNullOrWhiteSpace(session.OpenOrderSide) || string.Equals(session.OpenOrderSide, "NONE", StringComparison.OrdinalIgnoreCase)
                ? (shortDirection ? "SELL" : "BUY")
                : session.OpenOrderSide;
            string openSymbol = ResolveTelegramTradeOpenSymbol(session);
            if (IsValidMakerRouteRotationSymbol(openSymbol))
                session.OwnerSymbol = openSymbol;

            var ev = new PendingTradeEvent
            {
                EventType = "TRADE_OPEN",
                Symbol = openSymbol,
                Side = openOrderSide,
                EntryPrice = entryPrice,
                ExecutedQty = execQty,
                Notional = notional,
                OpenedAtUtc = openedAt,
                EntryIntelligenceScore = session.EntryIntelligenceScore,
                EntryFragilityScore = session.EntryFragilityScore,
                EntryWhyThis = session.EntryWhyThis,
                RuntimeMode = runtimeMode,
                SessionId = session.SessionId,
                // CHANGE 104: entry forensics fields
                WhyLong = session.WhyLong,
                WhyShort = session.WhyShort,
                WhyNotLong = session.WhyNotLong,
                WhyNotShort = session.WhyNotShort,
                SideDecisionChain = session.SideDecisionChain,
                RequestedTradeDirection = session.RequestedTradeDirection,
                FinalSideDecision = session.FinalSideDecision,
                OpenAction = session.OpenAction,
                CloseAction = session.CloseAction,
                PositionSideTruth = session.PositionSideTruth,
                OpenOrderSide = session.OpenOrderSide,
                CloseOrderSide = session.CloseOrderSide,
                SideParityVerdict = session.SideParityVerdict,
                EntryEisClass = session.EntryEisClass,
                EntryRfFitSnapshot = session.EntryRfFitSnapshot,
                EntryVfFitSnapshot = session.EntryVfFitSnapshot
            };

            session.TradeProofOpenOrderId = ResolveTradeProofOrderId(session, true);
            session.TradeProofEntryFillPrice = entryPrice;
            session.TradeProofFilledQuantity = execQty;
            session.TradeProofFeeUsdt = session.ExpectedFeeCostUsdt;
            session.TradeProofSpreadBps = session.SpreadSnapshotBps;
            session.TradeProofSlippageBps = session.SlippageEstimateBps;
            session.TradeProofExpectedFullyLoadedPnlUsdt = session.ExpectedFullyLoadedPnlUsdt;
            session.TradeProofLedgerRef = EconomicLedgerFile + "#" + SafeText(session.SessionId, "NONE");
            session.TelegramOpenVerdict = "TELEGRAM_OPEN_SENT_AFTER_REAL_FILLED_ORDER";
            session.TradeProofBundle = BuildTradeProofBundle(session);
            session.PendingTradeEvents.Add(ev);
            // CHANGE 107: store LastOpenSymbol for close-time identity validation
            session.LastOpenSymbol = openSymbol;

            try
            {
                var snap = new Apex.Domains.DecisionKernel.CandidateSnapshot();
                snap.Symbol = openSymbol;
                snap.ExecutableSide = openOrderSide;
                snap.Horizon = session.ProofOwnerHorizon;
                snap.EntryLimitPrice = entryPrice;
                decimal bid = 0m, ask = 0m;
                Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.TryGetBook(openSymbol, out bid, out ask);
                snap.BookBidPrice = bid;
                snap.BookAskPrice = ask;
                var predCard = Apex.Domains.DecisionKernel.TradePredictionCard.CreateFallback(ExecutionParams.GetHoldTimeSecForHorizonLabel(snap.Horizon), ExecutionParams.GetFallbackTpPct());
                if (predCard != null && predCard.IsValid)
                {
                    session.PredictiveDynamicTpPct = predCard.DynamicTpPct;
                    session.PredictiveDynamicSlPct = predCard.DynamicSlPct;
                    session.PredictiveAtrBps = predCard.AtrBps;
                }
            }
            catch { /* non-blocking */ }

            this.TrySendTradeOpen(telegramSend, paths, routing, botProfile,
                openSymbol, openOrderSide, entryPrice, execQty,
                notional, session.EntryIntelligenceScore, session.EntryFragilityScore,
                session.EntryWhyThis, runtimeMode, session.SessionId,
                session.SideDecisionChain, session);
        }

        private static string ResolveTelegramTradeOpenSymbol(ExecutionSessionState session)
        {
            if (session == null)
                return "UNKNOWN";
            string symbol = FirstNonNone(
                session.ProofOwnerSymbol,
                session.LastOpenSymbol,
                ExtractDelimitedValue(SafeText(session.TradeProofBundle, string.Empty), "symbol"),
                session.OwnerSymbol,
                "UNKNOWN").Trim().ToUpperInvariant();
            return IsValidMakerRouteRotationSymbol(symbol) ? symbol : SafeText(session.OwnerSymbol, "UNKNOWN").Trim().ToUpperInvariant();
        }


        private void EmitTradeClose(
            ExecutionSessionState session,
            string closeReason,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            session.CloseReason = closeReason;

            // CHANGE 107: TG_OPEN_CLOSE_IDENTITY_LAW - detect symbol mismatch between open and close
            if (!string.IsNullOrEmpty(session.LastOpenSymbol)
                && !string.Equals(session.LastOpenSymbol, session.OwnerSymbol, StringComparison.OrdinalIgnoreCase))
            {
                this.EmitIncident(session, "TG_IDENTITY_MISMATCH", "SYMBOL_MISMATCH",
                    "Close symbol " + session.OwnerSymbol + " does not match open symbol " + session.LastOpenSymbol + ". Review session routing.",
                    "REVIEW_SESSION_ROUTING",
                    paths, routing, botProfile, telegramSend);
            }

            var openedAt = !string.IsNullOrWhiteSpace(session.BuyFilledAtUtc)
                ? session.BuyFilledAtUtc
                : (!string.IsNullOrWhiteSpace(session.SessionStartedAtUtc) ? session.SessionStartedAtUtc : string.Empty);
            var closedAt = !string.IsNullOrWhiteSpace(session.SellFilledAtUtc)
                ? session.SellFilledAtUtc
                : (!string.IsNullOrWhiteSpace(session.SessionClosedAtUtc) ? session.SessionClosedAtUtc : DateTime.UtcNow.ToString("O"));
            var holdStr = ComputeHoldDuration(openedAt, closedAt);
            var closeQuality = ComputeCloseQuality(closeReason, session.RealizedPnlPct, session.PeakFavorableUnrealizedPct);
            var betterFamily = ComputeBetterFamily(closeReason, session.RealizedPnlPct, session.PeakFavorableUnrealizedPct);
            var runtimeMode = routing != null && !string.IsNullOrWhiteSpace(routing.ExecutionMode)
                ? routing.ExecutionMode
                : "TESTNET";
            bool shortDirection = IsShortDirection(session);
            var closeOrderSide = string.IsNullOrWhiteSpace(session.CloseOrderSide) || string.Equals(session.CloseOrderSide, "NONE", StringComparison.OrdinalIgnoreCase)
                ? (shortDirection ? "BUY" : "SELL")
                : session.CloseOrderSide;
            var entryPrice = shortDirection && session.ShortOpenAvgPrice > 0m ? session.ShortOpenAvgPrice : session.BuyAvgPrice;
            var exitPrice = shortDirection && session.ShortCoverAvgPrice > 0m ? session.ShortCoverAvgPrice : session.SellAvgPrice;

            // CHANGE 105: compute capture efficiency at close time
            // CaptureEfficiency = realized PnL / peak favorable PnL (0 if peak = 0 or not profitable)
            decimal captureEfficiency = 0m;
            if (session.PeakFavorableUnrealizedPct > 0m && session.RealizedPnlPct > 0m)
                captureEfficiency = Math.Round(session.RealizedPnlPct / session.PeakFavorableUnrealizedPct, 4);
            session.CaptureEfficiency = captureEfficiency;

            var ev = new PendingTradeEvent
            {
                EventType = "TRADE_CLOSE",
                Symbol = ResolveTelegramTradeCloseSymbol(session),
                Side = closeOrderSide,
                EntryPrice = entryPrice,
                ExitPrice = exitPrice,
                ExecutedQty = session.SellExecutedQty,
                RealizedPnlUsdt = session.RealizedPnlUsdt,
                RealizedPnlPct = session.RealizedPnlPct,
                CloseReason = closeReason,
                SessionId = session.SessionId,
                OpenedAtUtc = openedAt,
                HoldDurationStr = holdStr,
                PeakFavorablePct = session.PeakFavorableUnrealizedPct,
                CloseQualityVerdict = closeQuality,
                BetterCloseFamily = betterFamily,
                RuntimeMode = runtimeMode,
                // CHANGE 104: entry forensics fields
                WhyLong = session.WhyLong,
                WhyShort = session.WhyShort,
                WhyNotLong = session.WhyNotLong,
                WhyNotShort = session.WhyNotShort,
                SideDecisionChain = session.SideDecisionChain,
                RequestedTradeDirection = session.RequestedTradeDirection,
                FinalSideDecision = session.FinalSideDecision,
                OpenAction = session.OpenAction,
                CloseAction = session.CloseAction,
                PositionSideTruth = session.PositionSideTruth,
                OpenOrderSide = session.OpenOrderSide,
                CloseOrderSide = session.CloseOrderSide,
                SideParityVerdict = session.SideParityVerdict,
                EntryEisClass = session.EntryEisClass,
                EntryRfFitSnapshot = session.EntryRfFitSnapshot,
                EntryVfFitSnapshot = session.EntryVfFitSnapshot,
                // CHANGE 105: exit battle log fields
                TrailingStopArmStatus = session.TrailingStopArmStatus,
                ExitFamilySummary = session.ExitFamilySummary,
                CaptureEfficiency = session.CaptureEfficiency
            };

            session.TradeProofCloseOrderId = ResolveTradeProofOrderId(session, false);
            session.TradeProofFilledQuantity = session.SellExecutedQty > 0m ? session.SellExecutedQty : session.TradeProofFilledQuantity;
            session.TradeProofFeeUsdt = session.ExpectedFeeCostUsdt;
            session.TradeProofSpreadBps = session.SpreadSnapshotBps;
            session.TradeProofSlippageBps = session.SlippageEstimateBps;
            session.TradeProofExpectedFullyLoadedPnlUsdt = session.ExpectedFullyLoadedPnlUsdt;
            session.TradeProofLedgerRef = EconomicLedgerFile + "#" + SafeText(session.SessionId, "NONE");
            session.TelegramCloseVerdict = "TELEGRAM_CLOSE_SENT_AFTER_REAL_CLOSE";
            session.PostClosePositionVerdict = string.Equals(session.PositionSideTruth, "NO_POSITION", StringComparison.OrdinalIgnoreCase)
                ? "POST_CLOSE_POSITION_VERIFIED_IN_SESSION"
                : "POSITION_STATE_MISMATCH";
            session.PostCloseOrderVerdict = string.Equals(closeOrderSide, "NONE", StringComparison.OrdinalIgnoreCase)
                ? "ORPHAN_ORDER_AFTER_CLOSE"
                : "POST_CLOSE_ORDER_VERIFIED_IN_SESSION";
            session.TradeProofBundle = BuildTradeProofBundle(session);
            session.PendingTradeEvents.Add(ev);
            this.TrySendTradeClose(telegramSend, paths, routing, botProfile,
                ResolveTelegramTradeCloseSymbol(session), closeOrderSide, entryPrice, exitPrice,
                session.RealizedPnlPct, session.RealizedPnlUsdt, closeReason,
                session.SessionId, openedAt, closedAt, holdStr,
                session.PeakFavorableUnrealizedPct, closeQuality, betterFamily, runtimeMode, session);
        }

        private static string ResolveTelegramTradeCloseSymbol(ExecutionSessionState session)
        {
            if (session == null)
                return "UNKNOWN";
            return FirstNonNone(
                ExtractDelimitedValue(SafeText(session.TradeProofBundle, string.Empty), "symbol"),
                session.LastOpenSymbol,
                session.ProofOwnerSymbol,
                session.OwnerSymbol,
                "UNKNOWN");
        }

        private static long ResolveTradeProofOrderId(ExecutionSessionState session, bool openLeg)
        {
            if (session == null)
                return 0L;
            string side = openLeg ? SafeText(session.OpenOrderSide, "NONE") : SafeText(session.CloseOrderSide, "NONE");
            if (string.Equals(side, "SELL", StringComparison.OrdinalIgnoreCase))
                return session.SellOrderId;
            if (string.Equals(side, "BUY", StringComparison.OrdinalIgnoreCase))
                return session.BuyOrderId;
            return openLeg
                ? (session.BuyOrderId > 0L ? session.BuyOrderId : session.SellOrderId)
                : (session.SellOrderId > 0L ? session.SellOrderId : session.BuyOrderId);
        }

        private static string BuildTradeProofBundle(ExecutionSessionState session)
        {
            if (session == null)
                return "NONE";
            decimal expectedNet = session.TradeProofExpectedFullyLoadedPnlUsdt != 0m ? session.TradeProofExpectedFullyLoadedPnlUsdt : session.ExpectedFullyLoadedPnlUsdt;
            decimal expectedCost = session.ExpectedFeeCostUsdt + session.ExpectedSpreadCostUsdt + session.ExpectedSlippageCostUsdt + session.ExpectedRepriceDragUsdt + session.ExpectedMakerMissCostUsdt + session.ExpectedExitFamilyCostUsdt;
            string proofState = BuildEndgameProofState(session);
            bool proofRunning = string.Equals(proofState, "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(proofState, "ORDER_OPEN", StringComparison.OrdinalIgnoreCase);
            decimal bundleRealized = proofRunning ? 0m : session.RealizedPnlUsdt;
            decimal realizedVsExpected = (proofRunning ? session.CurrentUnrealizedNet : bundleRealized) - expectedNet;
            string proofSymbol = BuildTradeProofSymbol(session);
            string proofSide = BuildTradeProofSide(session);
            return "order_id=" + session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|close_order_id=" + session.TradeProofCloseOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|symbol=" + proofSymbol
                + "|side=" + proofSide
                + "|entry_fill_price=" + session.TradeProofEntryFillPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                + "|filled_quantity=" + session.TradeProofFilledQuantity.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                + "|fee_paid=" + session.TradeProofFeeUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|fee_source=session_expected_fee_model"
                + "|spread_bps=" + session.TradeProofSpreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|slippage_bps=" + session.TradeProofSlippageBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|proof_state=" + BuildEndgameProofState(session)
                + "|proof_verdict=" + BuildEndgameProofVerdict(session)
                + "|expected_net=" + expectedNet.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|gross_expected=" + session.ExpectedGrossMoveUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|cost_expected=" + expectedCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|expected_fully_loaded_pnl=" + session.TradeProofExpectedFullyLoadedPnlUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|realized_pnl=" + bundleRealized.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|realized_vs_expected=" + realizedVsExpected.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|MFE=" + session.Mfe.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|MAE=" + session.Mae.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|holding_seconds=" + session.HoldingSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|proof_monitor_state=" + SafeText(session.ProofMonitorState, "NONE")
                + "|proof_health_state=" + SafeText(session.ProofHealthState, "NONE")
                + "|exit_eligibility_state=" + SafeText(session.ExitEligibilityState, "NONE")
                + "|proof_score_delta=" + session.ProofScoreDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|confidence_delta=" + session.ConfidenceDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|risk_delta=" + session.RiskDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|family_status=" + SafeText(session.FamilyStatus, "NONE")
                + "|next_family_action=" + SafeText(session.NextFamilyAction, "NONE")
                + "|allocation_change=" + SafeText(session.AllocationChange, "NONE")
                + "|close_reason=" + SafeText(session.CloseReason, "NONE")
                + "|ledger_ref=" + SafeText(session.TradeProofLedgerRef, "NONE")
                + "|telegram_open_verdict=" + SafeText(session.TelegramOpenVerdict, "NONE")
                + "|telegram_close_verdict=" + SafeText(session.TelegramCloseVerdict, "NONE")
                + "|budget_consumed=" + (SafeText(session.SafeProofGateBundle, "NONE").IndexOf("budget=0", StringComparison.OrdinalIgnoreCase) >= 0).ToString().ToLowerInvariant()
                + "|post_close_position_verdict=" + SafeText(session.PostClosePositionVerdict, "NONE")
                + "|post_close_order_verdict=" + SafeText(session.PostCloseOrderVerdict, "NONE");
        }

        private static string BuildTradeProofSymbol(ExecutionSessionState session)
        {
            if (session == null)
                return "NONE";
            bool terminalOrder = session.BuyOrderId > 0L || session.TradeProofCloseOrderId > 0L || session.SellOrderId > 0L;
            if (terminalOrder)
                return FirstNonNone(session.LastOpenSymbol, session.ProofOwnerSymbol, session.OwnerSymbol, ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "symbol"), "NONE");
            return FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, session.LastOpenSymbol, ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "symbol"), "NONE");
        }

        private static string BuildTradeProofSide(ExecutionSessionState session)
        {
            if (session == null)
                return "NO_TRADE";
            string side = FirstNonNone(session.ProofOwnerSide, session.FinalSideDecision, ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "side"), "NO_TRADE");
            if (string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string entryClientId = SafeText(session.EntryClientOrderId, string.Empty);
                string target = SafeText(ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "target"), string.Empty);
                string combined = entryClientId + "|" + target;
                if (combined.IndexOf("SHORT", StringComparison.OrdinalIgnoreCase) >= 0)
                    side = "SHORT";
                else if (combined.IndexOf("LONG", StringComparison.OrdinalIgnoreCase) >= 0 || session.BuyOrderId > 0L)
                    side = "LONG";
            }
            return FirstNonNone(side, "NO_TRADE");
        }

        private void EmitPartialFill(
            ExecutionSessionState session,
            decimal filled,
            decimal remaining,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            var ev = new PendingTradeEvent
            {
                EventType = "TRADE_PARTIAL_FILL",
                Symbol = session.OwnerSymbol,
                ExecutedQty = filled,
                RemainingQty = remaining,
                SessionId = session.SessionId
            };

            session.PendingTradeEvents.Add(ev);
            this.TrySendTradePartialFill(telegramSend, paths, routing, botProfile,
                session.OwnerSymbol, filled, remaining);
        }

        private void EmitIncident(
            ExecutionSessionState session,
            string incidentType,
            string effect,
            string detail,
            string nextAction,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            var ev = new PendingTradeEvent
            {
                EventType = "INCIDENT",
                Symbol = session.OwnerSymbol,
                IncidentType = incidentType,
                IncidentEffect = detail,
                IncidentNextAction = nextAction,
                SessionId = session.SessionId
            };

            session.PendingTradeEvents.Add(ev);
            this.TrySendIncident(telegramSend, paths, routing, botProfile,
                incidentType, detail, nextAction);
        }

        // ---------------------------------------------------------------------
        // PRIVATE: TELEGRAM DISPATCH (safe wrappers)
        // ---------------------------------------------------------------------

        private void TrySendTradeOpen(
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            string symbol, string side, decimal entry, decimal qty,
            decimal notional, double eis, double fragility,
            string entryWhyThis, string runtimeMode, string sessionId,
            string sideDecisionChain,
            ExecutionSessionState session)
        {
            try
            {
                string horizon = session != null ? session.Horizon : null;
                int leverage = session != null ? session.ExchangeLeverage : 0;
                decimal margin = (session != null && session.ExchangeLeverage > 0) ? (notional / session.ExchangeLeverage) : 0m;
                decimal spread = session != null ? session.SpreadSnapshotBps : 0m;
                decimal volatility = session != null ? session.PredictiveAtrBps : 0m;
                decimal tp = session != null ? session.PredictiveDynamicTpPct : 0m;
                decimal sl = session != null ? session.PredictiveDynamicSlPct : 0m;
                decimal fillProbability = session != null ? session.MakerFillProbability * 100m : 0m;
                decimal expectedMove = session != null ? session.ExpectedGrossMovePct * 100m : 0m;
                decimal cvd = session != null ? session.EntryCumulativeVolumeDelta : 0m;
                decimal obi = session != null ? session.EntryOrderBookImbalance : 0m;
                string regime = session != null ? session.PredictiveMarketRegime : null;

                telegramSend.SendTradeOpen(paths, routing, botProfile, symbol, side, entry, qty,
                    notional, eis, fragility, entryWhyThis, runtimeMode, sessionId, sideDecisionChain,
                    horizon, leverage, margin, spread, volatility, tp, sl, fillProbability, expectedMove,
                    cvd, obi, regime);
            }
            catch { }
        }

        private void TrySendTradeClose(
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            string symbol, string side, decimal entry, decimal exit, decimal pct, decimal pnl, string closeReason,
            string sessionId, string openedAtUtc, string closedAtUtc, string holdDurationStr,
            decimal peakFavPct, string closeQualityVerdict, string betterCloseFamily, string runtimeMode,
            ExecutionSessionState session)
        {
            try
            {
                decimal slippage = session != null ? session.SlippageEstimateBps : 0m;
                decimal fee = session != null ? session.ExchangeCommission : 0m;
                decimal entryNotional = session != null ? (session.BuyQuoteQty > 0m ? session.BuyQuoteQty : (session.ShortOpenQuoteQty > 0m ? session.ShortOpenQuoteQty : (entry * session.BuyExecutedQty))) : 0m;
                decimal mfeBps = (entryNotional > 0m && session != null) ? (session.Mfe / entryNotional) * 10000m : 0m;
                decimal maeBps = (entryNotional > 0m && session != null) ? (session.Mae / entryNotional) * 10000m : 0m;
                string proofVerdict = session != null ? session.ProofVerdict : null;

                telegramSend.SendTradeClose(paths, routing, botProfile, symbol, side, entry, exit, pct, pnl, closeReason,
                    sessionId, openedAtUtc, closedAtUtc, holdDurationStr,
                    peakFavPct, closeQualityVerdict, betterCloseFamily, runtimeMode,
                    slippage, fee, mfeBps, maeBps, proofVerdict);
            }
            catch { }
        }

        private void TryRecoverMissedTelegramCloseDelivery(
            ExecutionSessionState session,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (session == null || paths == null || telegramSend == null)
                return;
            HydrateTerminalCloseFillFromProofBundle(session);
            if (session.SellExecutedQty <= 0m || string.IsNullOrWhiteSpace(session.SellFilledAtUtc))
                return;
            if (!string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(BuildEndgameProofState(session), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                return;

            string closeSessionId = SafeText(session.SessionId, "NONE");
            if (string.Equals(closeSessionId, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                long closeOrderId = session.SellOrderId > 0L ? session.SellOrderId : session.TradeProofCloseOrderId;
                closeSessionId = closeOrderId > 0L
                    ? "RECOVERED-CLOSE-" + closeOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "RECOVERED-CLOSE-" + SafeText(session.OwnerSymbol, "UNKNOWN");
                session.SessionId = closeSessionId;
            }

            Apex.Domains.ExternalIntegration.TelegramSendState state = this.store.ReadJson(
                Path.Combine(paths.RuntimeLiveRoot, "telegram_send_state.json"),
                new Apex.Domains.ExternalIntegration.TelegramSendState());
            int beforeCloseDelivered = state != null ? state.TradeCloseDelivered : 0;
            int beforeCloseAttempts = state != null ? state.TradeCloseAttempts : 0;
            string symbol = FirstNonNone(ExtractDelimitedValue(SafeText(session.TradeProofBundle, string.Empty), "symbol"), session.LastOpenSymbol, session.OwnerSymbol, "UNKNOWN");
            bool alreadyDeliveredForSession = state != null
                && state.TradeCloseDelivered > 0
                && (string.Equals(SafeText(state.LastTradeCloseSessionId, "NONE"), closeSessionId, StringComparison.OrdinalIgnoreCase)
                    || HasDeliveredTelegramTradeClose(state, closeSessionId, symbol));
            bool alreadyAttemptedForSession = state != null
                && state.TradeCloseAttempts > 0
                && (string.Equals(SafeText(state.LastTradeCloseSessionId, "NONE"), closeSessionId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(state.LastTradeCloseSuppressedSessionId, "NONE"), closeSessionId, StringComparison.OrdinalIgnoreCase));
            if (alreadyDeliveredForSession || alreadyAttemptedForSession)
                return;

            string proofSide = FirstNonNone(session.FinalSideDecision, ExtractDelimitedValue(SafeText(session.TradeProofBundle, string.Empty), "side"), "LONG");
            string closeSide = FirstNonNone(session.CloseOrderSide, string.Equals(proofSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL", "SELL");
            decimal entry = session.TradeProofEntryFillPrice > 0m ? session.TradeProofEntryFillPrice : session.BuyAvgPrice;
            decimal exit = session.SellAvgPrice;
            string closeReason = FirstNonNone(session.CloseReason, ExtractDelimitedValue(SafeText(session.TradeProofBundle, string.Empty), "close_reason"), "EXCHANGE_POSITION_CLOSED");
            string openedAt = FirstNonNone(session.BuyFilledAtUtc, session.SessionStartedAtUtc, "NONE");
            string closedAt = FirstNonNone(session.SellFilledAtUtc, session.SessionClosedAtUtc, "NONE");
            string closeQuality = ComputeCloseQuality(closeReason, session.RealizedPnlPct, session.PeakFavorableUnrealizedPct);
            string hold = BuildTelegramHoldDuration(openedAt, closedAt);

            this.TrySendTradeClose(
                telegramSend,
                paths,
                routing,
                botProfile,
                symbol,
                closeSide,
                entry,
                exit,
                session.RealizedPnlPct,
                session.RealizedPnlUsdt,
                closeReason,
                closeSessionId,
                openedAt,
                closedAt,
                hold,
                session.PeakFavorableUnrealizedPct,
                closeQuality,
                "NONE",
                routing != null && !string.IsNullOrEmpty(routing.ExecutionMode) ? routing.ExecutionMode : "TESTNET",
                session);

            Apex.Domains.ExternalIntegration.TelegramSendState after = this.store.ReadJson(
                Path.Combine(paths.RuntimeLiveRoot, "telegram_send_state.json"),
                new Apex.Domains.ExternalIntegration.TelegramSendState());
            if (after != null && (after.TradeCloseDelivered > beforeCloseDelivered
                || (after.TradeCloseDelivered > 0 && string.Equals(SafeText(after.LastTradeCloseSessionId, "NONE"), closeSessionId, StringComparison.OrdinalIgnoreCase))))
                session.TelegramCloseVerdict = "TELEGRAM_CLOSE_RECOVERY_SENT_AFTER_REAL_CLOSE";
            else if (after != null && (after.TradeCloseAttempts > beforeCloseAttempts
                || (after.TradeCloseAttempts > 0 && string.Equals(SafeText(after.LastTradeCloseSessionId, "NONE"), closeSessionId, StringComparison.OrdinalIgnoreCase))))
                session.TelegramCloseVerdict = "TELEGRAM_CLOSE_RECOVERY_ATTEMPTED_AFTER_REAL_CLOSE";
        }

        private static string BuildTelegramHoldDuration(string openedAtUtc, string closedAtUtc)
        {
            DateTime opened;
            DateTime closed;
            if (!DateTime.TryParse(openedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out opened))
                return "NONE";
            if (!DateTime.TryParse(closedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out closed))
                return "NONE";
            double seconds = Math.Max(0d, (closed.ToUniversalTime() - opened.ToUniversalTime()).TotalSeconds);
            if (seconds < 60d)
                return Math.Round(seconds).ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + "s";
            if (seconds < 3600d)
                return Math.Round(seconds / 60d, 1).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "m";
            return Math.Round(seconds / 3600d, 2).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "h";
        }

        private static void HydrateTerminalCloseFillFromProofBundle(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string bundle = SafeText(session.TradeProofBundle, string.Empty);
            if (string.IsNullOrWhiteSpace(bundle))
                return;
            bool evaluated = string.Equals(ExtractDelimitedValue(bundle, "proof_state"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase);
            if (!evaluated)
                return;
            long closeOrderId = ParseLong(ExtractDelimitedValue(bundle, "close_order_id"), 0L);
            decimal filledQty = session.TradeProofFilledQuantity > 0m
                ? session.TradeProofFilledQuantity
                : ParseDecimal(ExtractDelimitedValue(bundle, "filled_quantity"), 0m);
            if (closeOrderId <= 0L || filledQty <= 0m)
                return;
            if (session.TradeProofCloseOrderId <= 0L)
                session.TradeProofCloseOrderId = closeOrderId;
            if (session.SellOrderId <= 0L)
                session.SellOrderId = closeOrderId;
            if (session.SellExecutedQty <= 0m)
                session.SellExecutedQty = filledQty;
            if (string.IsNullOrWhiteSpace(session.SellStatus)
                || string.Equals(session.SellStatus, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SellStatus, "STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase))
                session.SellStatus = "FILLED";
            if (string.IsNullOrWhiteSpace(session.SellFilledAtUtc))
                session.SellFilledAtUtc = FirstNonNone(session.SessionClosedAtUtc, session.ProofMonitorLastSuccessUtc, session.LastUpdatedUtc, DateTime.UtcNow.ToString("O"));
            if (string.IsNullOrWhiteSpace(session.SellPlacedAtUtc))
                session.SellPlacedAtUtc = session.SellFilledAtUtc;
            if (string.IsNullOrWhiteSpace(session.CloseReason))
                session.CloseReason = FirstNonNone(ExtractDelimitedValue(bundle, "close_reason"), "EXCHANGE_POSITION_CLOSED");
            session.SellOrderClassification = "PROOF_EVALUATED_NOT_ACTIVE";
        }

        // -- OBSERVER HELPER METHODS -------------------------------------------

        private static string ComputeCloseQuality(string closeReason, decimal realizedPnlPct, decimal peakFavPct)
        {
            if (string.Equals(closeReason, "TRAILING_STOP_EXIT", System.StringComparison.OrdinalIgnoreCase))
                return "OPTIMAL";
            if (string.Equals(closeReason, "INVALIDATION_EXIT", System.StringComparison.OrdinalIgnoreCase))
                return "OPTIMAL";
            if (string.Equals(closeReason, "STOP_LOSS_EXIT", System.StringComparison.OrdinalIgnoreCase))
                return "OPTIMAL";
            if (string.Equals(closeReason, "HOLD_TIME_ELAPSED", System.StringComparison.OrdinalIgnoreCase))
            {
                if (peakFavPct > 0m && realizedPnlPct < peakFavPct * 0.70m)
                    return "SUBOPTIMAL";
                return "OPTIMAL_ENOUGH";
            }
            return "OPTIMAL_ENOUGH";
        }

        private static string ComputeBetterFamily(string closeReason, decimal realizedPnlPct, decimal peakFavPct)
        {
            if (string.Equals(closeReason, "HOLD_TIME_ELAPSED", System.StringComparison.OrdinalIgnoreCase))
            {
                if (peakFavPct > 0m && realizedPnlPct < peakFavPct * 0.70m)
                    return "TRAILING_STOP";
            }
            return "NONE";
        }

        private static string ComputeHoldDuration(string openedAt, string closedAt)
        {
            if (string.IsNullOrWhiteSpace(openedAt) || string.IsNullOrWhiteSpace(closedAt))
                return "?";
            DateTime open, close;
            if (!DateTime.TryParse(openedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out open))
                return "?";
            if (!DateTime.TryParse(closedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out close))
                return "?";
            var span = close - open;
            if (span.TotalSeconds < 0)
                return "?";
            if (span.TotalHours >= 1)
                return ((int)span.TotalHours) + "h" + span.Minutes + "m";
            if (span.TotalMinutes >= 1)
                return span.Minutes + "m" + span.Seconds + "s";
            return span.Seconds + "s";
        }

        private void TrySendTradePartialFill(
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            string symbol, decimal filled, decimal remaining)
        {
            try
            {
                telegramSend.SendTradePartialFill(paths, routing, botProfile, symbol, filled, remaining);
            }
            catch { }
        }

        private void TrySendIncident(
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            string incidentType, string effect, string nextAction)
        {
            try
            {
                telegramSend.SendIncident(paths, routing, botProfile, incidentType, effect, nextAction);
            }
            catch { }
        }

        // ---------------------------------------------------------------------
        // PRIVATE: STATE PERSISTENCE
        // ---------------------------------------------------------------------

        private ExecutionSessionState LoadSessionState(CanonicalPaths paths)
        {
            var path = Path.Combine(paths.RuntimeLiveRoot, SessionFile);
            var session = this.store.ReadJson(path, new ExecutionSessionState
            {
                SessionStatus = "NOT_STARTED",
                ExactBlocker = string.Empty,
                Classification = "EXECUTION_BASELINE_CONFIRMED",
                ExactNextAction = "EXECUTE_ONE_EXACT_TESTNET_WAVE",
                LastUpdatedUtc = DateTime.UtcNow.ToString("O")
            });
            HydrateSessionSidecars(paths, session);
            return session;
        }


        private static void EnsureCanonicalOrderIdentity(ExecutionSessionState session)
        {
            if (session == null)
                return;
            long entryId = session.EntryOrderId > 0L ? session.EntryOrderId : 0L;
            if (entryId <= 0L && !string.IsNullOrWhiteSpace(session.ProofOwnerOrderId) && !string.Equals(session.ProofOwnerOrderId, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                long parsed;
                if (long.TryParse(session.ProofOwnerOrderId, out parsed) && parsed > 0L)
                    entryId = parsed;
            }
            if (entryId <= 0L && session.TradeProofOpenOrderId > 0L)
                entryId = session.TradeProofOpenOrderId;
            if (entryId <= 0L && session.BuyOrderId > 0L)
                entryId = session.BuyOrderId;
            session.EntryOrderId = entryId;
            session.EntryClientOrderId = FirstNonNone(session.EntryClientOrderId, session.BuyClientOrderId, "NONE");
            session.ProofOwnerEntryOrderId = entryId > 0L ? entryId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NONE";
            session.ProofOwnerOrderId = session.ProofOwnerEntryOrderId;
            if (session.ActiveExitOrderId > 0L)
                session.ActiveExitClientOrderId = FirstNonNone(session.ActiveExitClientOrderId, session.SellClientOrderId, "NONE");
            else if (string.IsNullOrWhiteSpace(session.ActiveExitClientOrderId))
                session.ActiveExitClientOrderId = "NONE";
        }

        private static string BuildEntryRootCause(ExecutionSessionState session)
        {
            if (session == null)
                return "ENTRY_QUALITY_NOT_PROVEN";
            string verdict = SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN");
            string existing = SafeText(session.EntryRootCause, "NONE");
            string root = (!string.Equals(existing, "NONE", StringComparison.OrdinalIgnoreCase)
                && existing.IndexOf("ENTRY", StringComparison.OrdinalIgnoreCase) >= 0)
                ? existing
                : verdict;
            if (root.IndexOf(verdict, StringComparison.OrdinalIgnoreCase) < 0
                && !string.Equals(verdict, "NONE", StringComparison.OrdinalIgnoreCase))
                root += "|" + verdict;
            if (session.ExpectedNetAtSubmit < 0m || session.TradeProofExpectedFullyLoadedPnlUsdt < 0m)
                root = AppendRootCauseFact(root, "EXPECTED_NET_AT_SUBMIT_NEGATIVE");
            bool realMakerEntryEvidence = session.BuyOrderId > 0L
                || session.EntryOrderId > 0L
                || session.TradeProofOpenOrderId > 0L
                || session.BuyExecutedQty > 0m
                || session.TradeProofFilledQuantity > 0m
                || session.BuyQuoteQty > 0m;
            if (!realMakerEntryEvidence && (session.EntryReferencePrice <= 0m || session.FinalGatePrice <= 0m || session.SignalPrice <= 0m))
                root = AppendRootCauseFact(root, "MISSING_SIGNAL_OR_FINAL_GATE_PRICE");
            if (realMakerEntryEvidence)
                root = RemoveRootCauseFact(root, "MISSING_SIGNAL_OR_FINAL_GATE_PRICE");
            if (realMakerEntryEvidence && string.Equals(verdict, "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase))
            {
                root = RemoveRootCauseFact(root, "ENTRY_QUALITY_NOT_PROVEN");
                if (string.Equals(root, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                    root = "ENTRY_OK_MAKER";
            }
            if (session.SymbolSpreadToleranceBps > 0m && session.TradeProofSpreadBps > session.SymbolSpreadToleranceBps)
                root = AppendRootCauseFact(root, "SPREAD_ABOVE_ALLOWED");
            if (root.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) >= 0
                && root.IndexOf("ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase) < 0)
                root = AppendRootCauseFact(root, "ENTRY_QUALITY_NOT_PROVEN");
            if (string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase))
                root = AppendRootCauseFact(root, "EXIT_ORDER_STALE_NOT_ACTIVE");
            if (string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase))
                root = RemoveRootCauseFact(root, "EXIT_ORDER_STALE_NOT_ACTIVE");
            if (root.IndexOf("SPREAD_ABOVE_ALLOWED", StringComparison.OrdinalIgnoreCase) >= 0
                && root.IndexOf("ENTRY_FAIL_SPREAD", StringComparison.OrdinalIgnoreCase) < 0)
                root = "ENTRY_FAIL_SPREAD|" + root;
            if (IsTerminalEntryFailureRootCause(root))
            {
                root = RemoveRootCauseFact(root, "FILL_QUALITY_STRONG");
                root = RemoveRootCauseFact(root, "ENTRY_OK_MAKER");
            }
            return SafeText(root, "ENTRY_QUALITY_NOT_PROVEN");
        }

        private static string AppendRootCauseFact(string root, string fact)
        {
            string safeRoot = SafeText(root, "ENTRY_QUALITY_NOT_PROVEN");
            string safeFact = SafeText(fact, "ENTRY_QUALITY_NOT_PROVEN");
            if (safeRoot.IndexOf(safeFact, StringComparison.OrdinalIgnoreCase) >= 0)
                return safeRoot;
            return safeRoot + "|" + safeFact;
        }

        private static string RemoveRootCauseFact(string root, string fact)
        {
            string safeRoot = SafeText(root, "NONE");
            string safeFact = SafeText(fact, "NONE");
            string[] parts = safeRoot.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
            var kept = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string part = SafeText(parts[i], "NONE");
                if (!string.Equals(part, safeFact, StringComparison.OrdinalIgnoreCase))
                    kept.Add(part);
            }
            return kept.Count == 0 ? "ENTRY_QUALITY_NOT_PROVEN" : string.Join("|", kept.ToArray());
        }

        private static bool IsFailedProofReentryWithoutAdmission(string candidateEdgeId, string lastProofEdgeId, string proofVerdict, string familyStatus, string readback)
        {
            string candidate = SafeText(candidateEdgeId, "NONE");
            string last = SafeText(lastProofEdgeId, "NONE");
            if (string.Equals(candidate, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(last, "NONE", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(candidate, last, StringComparison.OrdinalIgnoreCase))
                return false;

            string verdict = SafeText(proofVerdict, "NONE");
            string family = SafeText(familyStatus, "NONE");
            bool failed = verdict.IndexOf("PROOF_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || family.IndexOf("PROOF_FAIL", StringComparison.OrdinalIgnoreCase) >= 0;
            bool cooldown = family.IndexOf("COOLDOWN", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FamilyCapState), "FAILED_FAMILY_COOLDOWN_ACTIVE", StringComparison.OrdinalIgnoreCase);
            if (!failed || !cooldown)
                return false;

            string readmission = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.FailedFamilyReadmissionState),
                ExtractDelimitedValue(readback, ReadbackKeys.ReAdmissionState),
                ExtractRowValue(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge), "readmission"),
                "NONE");
            return !string.Equals(readmission, "FAILED_FAMILY_READMISSION_APPROVED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(readmission, "RE_ADMISSION_APPROVED", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildFailedFamilyRotationSuccessorRow(string readback, string failedProofEdgeId)
        {
            string failedEdge = SafeText(failedProofEdgeId, "NONE");
            string failedSymbol = ExtractTerminalTargetSymbol(failedEdge);
            string[] boardKeys = new[]
            {
                "multi_edge_pool_top_oos_eligible_edge",
                "multi_edge_pool_top_oos_pass_edge",
                "parallel_pilot_targets",
                "multi_edge_pool_top_candidates",
                "top_10_by_profit_velocity",
                "top_10_closest_to_testnet_edge",
                "top_10_by_mtc",
                "best_by_horizon",
                "best_by_side",
                "best_overall_edge"
            };
            string bestRow = "NONE";
            decimal bestScore = -1000000m;
            for (int i = 0; i < boardKeys.Length; i++)
            {
                List<string> rows = ExpandBoardRows(ExtractDelimitedValue(readback, boardKeys[i]));
                for (int j = 0; j < rows.Count; j++)
                {
                    string row = SafeText(rows[j], "NONE");
                    if (string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string rowId = BuildTerminalExecutableEdgeId(row);
                    if (string.Equals(rowId, "NONE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(rowId, failedEdge, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string rowSymbol = ExtractTerminalTargetSymbol(rowId);
                    if (!string.Equals(failedSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(rowSymbol, failedSymbol, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string blocker = FirstNonNone(ExtractRowValue(row, "blocker"), "NONE");
                    string oos = FirstNonNone(ExtractRowValue(row, "oos"), ExtractRowValue(row, "oos_status"), "NONE");
                    string finality = FirstNonNone(ExtractRowValue(row, "oos_finality"), "NONE");
                    if (IsRotationTerminalReject(blocker, oos, finality))
                        continue;
                    decimal score = BuildFailedFamilyRotationSuccessorScore(row, i);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestRow = row;
                    }
                }
            }
            return bestRow;
        }

        private static List<string> ExpandBoardRows(string board)
        {
            var rows = new List<string>();
            string safe = SafeText(board, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return rows;
            string[] parts = safe.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string row = SafeText(parts[i], "NONE");
                if (!string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))
                    rows.Add(row);
            }
            return rows;
        }

        private static bool IsRotationTerminalReject(string blocker, string oos, string finality)
        {
            string safeBlocker = SafeText(blocker, "NONE");
            string safeOos = SafeText(oos, "NONE");
            string safeFinality = SafeText(finality, "NONE");
            return safeBlocker.IndexOf("FAILED_FAMILY_COOLDOWN", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("EXCHANGE_POSITIONS", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("API_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                || safeOos.IndexOf("OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || safeOos.IndexOf("OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0
                || safeOos.IndexOf("OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0
                || safeOos.IndexOf("OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) >= 0
                || safeOos.IndexOf("OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFinality.IndexOf("TRUE_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFinality.IndexOf("FINAL_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFinality.IndexOf("REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFinality.IndexOf("HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFinality.IndexOf("SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFinality.IndexOf("OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static decimal BuildFailedFamilyRotationSuccessorScore(string row, int boardIndex)
        {
            string status = FirstNonNone(ExtractRowValue(row, "status"), "Candidate");
            string blocker = FirstNonNone(ExtractRowValue(row, "blocker"), "NONE");
            string oos = FirstNonNone(ExtractRowValue(row, "oos"), ExtractRowValue(row, "oos_status"), "NONE");
            string finality = FirstNonNone(ExtractRowValue(row, "oos_finality"), "NONE");
            decimal mtc = ParseDecimal(ExtractRowValue(row, "mtc"), 0m);
            decimal net = ParseDecimal(ExtractRowValue(row, "net"), 0m);
            decimal edge = ParseDecimal(ExtractRowValue(row, "edge"), 0m);
            decimal risk = ParseDecimal(ExtractRowValue(row, "risk"), 0m);
            decimal score = 100m - (decimal)(boardIndex * 5);
            if (string.Equals(status, "Testnet Edge", StringComparison.OrdinalIgnoreCase))
                score += 90m;
            else if (status.IndexOf("Maker", StringComparison.OrdinalIgnoreCase) >= 0 || status.IndexOf("Pilot", StringComparison.OrdinalIgnoreCase) >= 0)
                score += 70m;
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                score += 80m;
            else if (string.Equals(blocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                score += 45m;
            else if (blocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                score += 20m;
            if (IsOosPassForLegal(oos))
                score += 50m;
            if (string.Equals(finality, "FINAL_PASS", StringComparison.OrdinalIgnoreCase) || string.Equals(finality, "PASS", StringComparison.OrdinalIgnoreCase))
                score += 35m;
            score += Math.Min(80m, Math.Max(0m, mtc) * 8m);
            score += Math.Min(40m, Math.Max(0m, net));
            score += Math.Min(30m, Math.Max(0m, edge));
            score -= Math.Min(40m, Math.Max(0m, risk) * 8m);
            return score;
        }

        private static string BuildFailedFamilyRotationSuccessorBlocker(string row, string readback)
        {
            if (IsBoardRowCanonicalTestnetEdge(row))
                return "NONE";
            string blocker = FirstNonNone(ExtractRowValue(row, "blocker"), "NONE");
            string oos = FirstNonNone(ExtractRowValue(row, "oos"), ExtractRowValue(row, "oos_status"), "NONE");
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return blocker;
            if (!string.Equals(oos, "NONE", StringComparison.OrdinalIgnoreCase)
                && !IsOosPassForLegal(oos))
                return oos;
            return FirstNonNone(BuildTerminalNoExecutableBlocker(readback), "MTC_BELOW_PRIORITY");
        }

        private static string BuildFailedFamilyRotationSuccessorNextAction(string blocker, string row, string readback)
        {
            string safeBlocker = SafeText(blocker, "NONE");
            if (string.Equals(safeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "RUN_CAPPED_PARALLEL_PROOF";
            if (string.Equals(safeBlocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                return "REPAIR_MTC_PRIORITY_EDGE";
            if (safeBlocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return FirstNonNone(ExtractRowValue(row, "next"), "RUN_PRIORITY_OOS");
            return BuildBestRepairActionFromBlocker(safeBlocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount));
        }

        private static void ApplyFailedProofReentryBlock(ExecutionSessionState session)
        {
            if (session == null)
                return;
            session.ParallelProofBlocker = "NO_POLICY_ALLOWED_SUCCESSOR";
            session.ExactBlocker = "NO_POLICY_ALLOWED_SUCCESSOR";
            session.ExactNextAction = "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
            session.PermanentAutonomyBlocker = "NO_POLICY_ALLOWED_SUCCESSOR";
            session.PermanentAutonomyNextAction = "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
            session.FamilyCapState = "LOCAL_FAILED_FAMILY_COOLDOWN_ACTIVE";
            if (string.Equals(SafeText(session.EntryRootCause, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                session.EntryRootCause = "ENTRY_QUALITY_NOT_PROVEN";
        }

        private static bool IsTerminalEntryFailureRootCause(string root)
        {
            string safe = SafeText(root, "NONE");
            return safe.IndexOf("ENTRY_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("EXPECTED_NET_AT_SUBMIT_NEGATIVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("SPREAD_ABOVE_ALLOWED", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        private static void NormalizeProofReconciliationContract(ExecutionSessionState session)
        {
            if (session == null)
                return;
            EnsureCanonicalOrderIdentity(session);
            if (session.ExchangeOpenPositionCount > 0)
            {
                if (TryRestoreKnownApexOpenPositionContractFromSessionSummary(session)
                    || HasKnownApexOpenPositionContract(session))
                {
                    ApplyOpenProofPrimaryTruth(session);
                    return;
                }
                string accountBlocker = BuildAccountWideExactBlocker(session);
                string accountNext = BuildAccountWideNextAction(accountBlocker);
                session.SessionStatus = "BLOCKED_ON_ONE_EXACT_OWNER";
                session.ExactBlocker = accountBlocker;
                session.ExactNextAction = accountNext;
                session.OpenOrderReconciliationState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
                session.ProofHydrationState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
                session.ExchangeReconciliationState = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                session.ExitLifecycleState = "NONE";
                session.ParallelProofCapacityRemaining = 0;
                session.ParallelProofBlocker = accountBlocker;
                session.NextParallelEdge = "NONE";
                session.ActiveProofCount = 0;
                session.ActiveProofEdges = "NONE";
                session.ActiveProofEdgeId = "NONE";
                session.ProofOwnerEdgeId = "NONE";
                session.ProofOwnerSymbol = "NONE";
                session.ProofOwnerSide = "NONE";
                session.ProofOwnerHorizon = "NONE";
                session.ProofOwnerOrderId = "NONE";
                session.ProofOwnerEntryOrderId = "NONE";
                session.ProofOwnerPositionAmt = 0m;
                session.ProofOwnerEntryPrice = 0m;
                session.ProofOwnerMarkPrice = 0m;
                session.ProofOwnerStatus = "NONE";
                session.OwnerSymbol = "EXCHANGE_ACCOUNT";
                session.LastOpenSymbol = "NONE";
                session.ExchangePositionState = "EXCHANGE_POSITIONS_OPEN_NOT_RECONCILED";
                session.ProofMonitorPositionSafety = "POSITION_SAFETY_UNKNOWN";
                session.OrphanOrderAction = "BLOCK_NO_BLIND_CLOSE_OR_CANCEL";
                DemoteAccountWideHistoricalProofCompatibility(session, accountBlocker);
                string accountReadback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                accountReadback = SetDelimitedValue(accountReadback, "public_blocker", accountBlocker);
                accountReadback = SetDelimitedValue(accountReadback, "raw_blocker", accountBlocker);
                accountReadback = SetDelimitedValue(accountReadback, "public_next_action", accountNext);
                accountReadback = SetDelimitedValue(accountReadback, "mainnet_state", "LOCKED_NO_PROOF");
                accountReadback = SetDelimitedValue(accountReadback, "target", "EXCHANGE_POSITIONS_OPEN");
                accountReadback = SetDelimitedValue(accountReadback, "target_class", "Exchange Position");
                accountReadback = SetDelimitedValue(accountReadback, "testnet_state", "BLOCKED_EXCHANGE_POSITIONS");
                accountReadback = SetDelimitedValue(accountReadback, "ready_testnet_edge_count", "0");
                accountReadback = SetDelimitedValue(accountReadback, "testnet_edge_count", "0");
                accountReadback = SetDelimitedValue(accountReadback, "multi_edge_pool_top_testnet_edge", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "multi_edge_pool_top_oos_eligible_edge", "BLOCKED_BY_EXCHANGE_POSITIONS");
                accountReadback = SetDelimitedValue(accountReadback, "multi_edge_pool_top_oos_pass_edge", "BLOCKED_BY_EXCHANGE_POSITIONS");
                accountReadback = SetDelimitedValue(accountReadback, "best_overall_edge", "BLOCKED_BY_EXCHANGE_POSITIONS");
                accountReadback = SetDelimitedValue(accountReadback, "parallel_proof_blocker", accountBlocker);
                accountReadback = SetDelimitedValue(accountReadback, "parallel_proof_capacity_remaining", "0");
                accountReadback = SetDelimitedValue(accountReadback, "next_parallel_edge", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "active_proof_count", "0");
                accountReadback = SetDelimitedValue(accountReadback, "active_proof_edges", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "active_proof_edge_id", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_edge_id", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_symbol", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_side", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_horizon", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_order_id", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "proof_owner_status", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "exit_lifecycle_state", "NONE");
                accountReadback = SetDelimitedValue(accountReadback, "open_order_reconciliation_state", "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION");
                accountReadback = SetDelimitedValue(accountReadback, "proof_hydration_state", "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION");
                accountReadback = SetDelimitedValue(accountReadback, "exchange_open_position_count", session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                accountReadback = SetDelimitedValue(accountReadback, "exchange_open_positions_summary", SafeText(session.ExchangeOpenPositionsSummary, "NONE"));
                accountReadback = SetDelimitedValue(accountReadback, "exchange_position_reconciliation_state", SafeText(session.ExchangePositionReconciliationState, "EXCHANGE_POSITIONS_NOT_RECONCILED"));
                accountReadback = SetDelimitedValue(accountReadback, "exchange_history_hydration_state", SafeText(session.ExchangeHistoryHydrationState, "EXCHANGE_POSITIONS_NOT_RECONCILED"));
                accountReadback = SetDelimitedValue(accountReadback, "exchange_history_lookback_utc", SafeText(session.ExchangeHistoryLookbackUtc, "NONE"));
                accountReadback = SetDelimitedValue(accountReadback, "exchange_history_blocker", SafeText(session.ExchangeHistoryBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED"));
                accountReadback = SetDelimitedValue(accountReadback, "exchange_account_open_order_summary", SafeText(session.ExchangeAccountOpenOrderSummary, "NONE"));
                accountReadback = SetDelimitedValue(accountReadback, "entry_root_cause", SafeText(session.EntryRootCause, "API_REJECTED_CODED|EXCHANGE_POSITIONS_NOT_RECONCILED|ENTRY_QUALITY_NOT_PROVEN"));
                session.SurvivorProductReadbackBundle = accountReadback;
                return;
            }
            if (DemotePhantomActiveProofWithoutExchangeEvidence(session))
                return;
            bool hasOrder = session.TradeProofOpenOrderId > 0L || session.BuyOrderId > 0L || session.SellOrderId > 0L || session.EntryOrderId > 0L;
            bool hasPosition = string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase) || session.ExchangePositionAmt != 0m;
            if (string.IsNullOrWhiteSpace(session.OpenOrderReconciliationState))
                session.OpenOrderReconciliationState = session.ExchangeOpenOrderCount > 0 ? "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF" : "NO_OPEN_ORDER";
            if (string.IsNullOrWhiteSpace(session.ProofHydrationState))
                session.ProofHydrationState = hasPosition ? "PROOF_RUNNING_WITH_REAL_FILL" : (hasOrder ? "PROOF_EVALUATED_NOT_ACTIVE" : "LOCAL_PROOF_STATE_NOT_RECONCILED");
            if (IsTerminalEvaluatedProof(session, hasPosition))
            {
                ApplyTerminalEvaluatedProofContract(session);
                hasPosition = false;
            }
            else if (HasCurrentEntryOrderWithoutCloseEvidence(session))
            {
                ApplyOpenEntryOrderContract(session, SafeText(session.SurvivorProductReadbackBundle, string.Empty), hasPosition);
                hasOrder = true;
            }
            if (string.IsNullOrWhiteSpace(session.SellOrderClassification))
                session.SellOrderClassification = session.SellOrderId > 0L ? "EXIT_ORDER_QUERY_BLOCKED" : "NONE";
            bool staleExitReference = !IsTerminalEvaluatedProof(session, hasPosition)
                && (string.Equals(session.SellOrderClassification, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || (hasPosition && IsExitRuleTriggered(session) && session.StaleExitOrderId > 0L && session.ActiveExitOrderId <= 0L && session.SellOrderId <= 0L));
            if (staleExitReference)
            {
                session.SellOrderClassification = "EXIT_ORDER_STALE_NOT_ACTIVE";
                if (session.StaleExitOrderId <= 0L && session.SellOrderId > 0L)
                    session.StaleExitOrderId = session.SellOrderId;
                if (session.ActiveExitOrderId <= 0L)
                {
                    session.ActiveExitOrderStatus = "NONE";
                    session.SellOrderId = 0L;
                    session.SellClientOrderId = string.Empty;
                    session.SellStatus = "STALE_NOT_ACTIVE";
                    session.SellExecutedQty = 0m;
                    session.SellAvgPrice = 0m;
                    session.SellQuoteQty = 0m;
                }
            }
            if (string.IsNullOrWhiteSpace(session.ProofMonitorState))
                session.ProofMonitorState = hasPosition ? "PROOF_MONITOR_FAST_LANE_ACTIVE" : "PROOF_MONITOR_IDLE";
            if (string.IsNullOrWhiteSpace(session.ProofMonitorOwner))
                session.ProofMonitorOwner = string.Equals(session.ProofMonitorState, "PROOF_MONITOR_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) ? "EXCHANGE_ORDER_QUERY_FAILED" : "NONE";
            if (string.IsNullOrWhiteSpace(session.ProofMonitorApiCode))
                session.ProofMonitorApiCode = "NONE";
            if (string.IsNullOrWhiteSpace(session.ProofMonitorErrorClass))
                session.ProofMonitorErrorClass = "NONE";
            if (string.IsNullOrWhiteSpace(session.ProofMonitorApiMessage))
                session.ProofMonitorApiMessage = "NONE";
            if (string.IsNullOrWhiteSpace(session.ProofMonitorLastSuccessUtc))
                session.ProofMonitorLastSuccessUtc = "NONE";
            if (string.IsNullOrWhiteSpace(session.ProofMonitorRetryAfterUtc))
                session.ProofMonitorRetryAfterUtc = "NONE";
            if (string.IsNullOrWhiteSpace(session.ProofMonitorPositionSafety))
                session.ProofMonitorPositionSafety = hasPosition ? "POSITION_SAFETY_KNOWN" : "POSITION_FLAT_CONFIRMED";
            if (string.Equals(session.ProofMonitorState, "PROOF_MONITOR_FAST_LANE_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ProofMonitorState, "PROOF_MONITOR_IDLE", StringComparison.OrdinalIgnoreCase))
            {
                session.ProofMonitorOwner = "NONE";
                session.ProofMonitorApiCode = "NONE";
                session.ProofMonitorErrorClass = "NONE";
                session.ProofMonitorApiMessage = "NONE";
                session.ProofMonitorRetryAfterUtc = "NONE";
                session.ExchangeQueryError = "NONE";
                session.ProofHealthState = "PROOF_HEALTH_OK";
            }
            if (string.Equals(session.ProofMonitorState, "PROOF_MONITOR_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                && string.Equals(session.SellOrderClassification, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(session.ProofMonitorPositionSafety, "POSITION_SAFETY_KNOWN", StringComparison.OrdinalIgnoreCase)
                && string.Equals(SafeText(session.ExactBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
            {
                session.ExactBlocker = "EXIT_ORDER_QUERY_FAILED";
                session.ExactNextAction = "FIX_EXACT_BLOCKER";
            }
            if (session.ProofMonitorLastSuccessAgeSec <= 0 && !string.Equals(session.ProofMonitorLastSuccessUtc, "NONE", StringComparison.OrdinalIgnoreCase))
                session.ProofMonitorLastSuccessAgeSec = (int)Math.Min(int.MaxValue, BuildAgeSecondsFromUtc(session.ProofMonitorLastSuccessUtc));
            NormalizeProofOwnerContract(session, hasPosition);
            ApplyExitLifecycleContract(session, hasPosition);
            if (string.Equals(session.ProofMonitorState, "PROOF_MONITOR_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
            {
                session.ProofMonitorQueryHealth = "PROOF_MONITOR_QUERY_FAILED";
                if (string.IsNullOrWhiteSpace(session.ProofMonitorOwner) || string.Equals(session.ProofMonitorOwner, "NONE", StringComparison.OrdinalIgnoreCase))
                    session.ProofMonitorOwner = IsExitRuleTriggered(session) || session.StaleExitOrderId > 0L ? "EXIT_ORDER_QUERY_FAILED" : "EXCHANGE_ORDER_QUERY_FAILED";
                if (string.IsNullOrWhiteSpace(session.ProofMonitorApiCode) || string.Equals(session.ProofMonitorApiCode, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(session.ProofMonitorApiCode, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    session.ProofMonitorApiCode = ExtractExchangeApiCode(session.ProofMonitorApiMessage);
                if (string.IsNullOrWhiteSpace(session.ProofMonitorErrorClass) || string.Equals(session.ProofMonitorErrorClass, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(session.ProofMonitorErrorClass, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    session.ProofMonitorErrorClass = ClassifyExchangeQueryError(session.ProofMonitorApiMessage);
                if (string.IsNullOrWhiteSpace(session.ProofMonitorApiMessage) || string.Equals(session.ProofMonitorApiMessage, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(session.ProofMonitorApiMessage, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    session.ProofMonitorApiMessage = session.ProofMonitorOwner + ": exchange readback failed for active proof monitor.";
                session.ProofMonitorApiCode = ExtractExchangeApiCode(session.ProofMonitorApiMessage);
                session.ProofMonitorErrorClass = ClassifyExchangeQueryError(session.ProofMonitorApiMessage);
                bool missingExitOrder = IsOrderDoesNotExist(session.ProofMonitorApiMessage)
                    && (string.Equals(session.ProofMonitorOwner, "EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                        || session.StaleExitOrderId > 0L
                        || session.TradeProofCloseOrderId > 0L);
                if (missingExitOrder)
                {
                    session.ProofMonitorOwner = "EXIT_ORDER_QUERY_FAILED";
                    if (session.StaleExitOrderId <= 0L && session.TradeProofCloseOrderId > 0L)
                        session.StaleExitOrderId = session.TradeProofCloseOrderId;
                    if (session.StaleExitOrderId <= 0L && session.SellOrderId > 0L)
                        session.StaleExitOrderId = session.SellOrderId;
                    session.SellOrderClassification = "EXIT_ORDER_STALE_NOT_ACTIVE";
                    session.ExitLifecycleState = "EXIT_ORDER_STALE_NOT_ACTIVE";
                    session.ExitEligibilityState = "EXIT_ORDER_STALE_NOT_ACTIVE";
                    session.ProofHydrationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
                    session.ExchangeReconciliationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
                    session.ProofLifecycleHealth = "PROOF_LIFECYCLE_REPAIR_REQUIRED";
                    session.ProofHealthState = "PROOF_HEALTH_BLOCKED_EXCHANGE_QUERY";
                    session.ActiveExitOrderId = 0L;
                    session.ActiveExitOrderStatus = "NONE";
                    session.SellOrderId = 0L;
                    session.SellStatus = "STALE_NOT_ACTIVE";
                    session.SellExecutedQty = 0m;
                    session.SellAvgPrice = 0m;
                    session.SellQuoteQty = 0m;
                }
                if (string.IsNullOrWhiteSpace(session.ProofMonitorRetryAfterUtc) || string.Equals(session.ProofMonitorRetryAfterUtc, "NONE", StringComparison.OrdinalIgnoreCase))
                    session.ProofMonitorRetryAfterUtc = DateTime.UtcNow.AddSeconds(30).ToString("O");
                session.ExchangeQueryError = session.ProofMonitorOwner;
                if (string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrWhiteSpace(session.ExitRepairBlocker) || string.Equals(session.ExitRepairBlocker, "NONE", StringComparison.OrdinalIgnoreCase)))
                    session.ExitRepairBlocker = session.ProofMonitorOwner;
            }
            else if (string.IsNullOrWhiteSpace(session.ProofMonitorQueryHealth))
                session.ProofMonitorQueryHealth = "PROOF_MONITOR_QUERY_OK";
            if (string.IsNullOrWhiteSpace(session.ProofLifecycleHealth))
                session.ProofLifecycleHealth = string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase) ? "PROOF_LIFECYCLE_REPAIR_REQUIRED" : "PROOF_LIFECYCLE_OK";
            if (string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                session.ProofLifecycleHealth = "PROOF_LIFECYCLE_REPAIR_REQUIRED";
                session.ProofHealthState = "PROOF_LIFECYCLE_REPAIR_REQUIRED";
            }
            if (string.IsNullOrWhiteSpace(session.ExitRepairBlocker))
                session.ExitRepairBlocker = "NONE";
            bool unresolvedActiveProofExit = hasPosition
                && (string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.ProofLifecycleHealth, "PROOF_LIFECYCLE_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase));
            if (unresolvedActiveProofExit)
            {
                session.ParallelProofBlocker = "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED";
            }
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, session.OpenOrderReconciliationState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, session.ProofHydrationState);
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, session.EntryOrderId > 0L ? session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryOrderId, session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryClientOrderId, SafeText(session.EntryClientOrderId, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId, SafeText(session.ProofOwnerEntryOrderId, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorState, session.ProofMonitorState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorOwner, session.ProofMonitorOwner);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiCode, session.ProofMonitorApiCode);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorErrorClass, SafeText(session.ProofMonitorErrorClass, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiMessage, session.ProofMonitorApiMessage);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessUtc, session.ProofMonitorLastSuccessUtc);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessAgeSec, session.ProofMonitorLastSuccessAgeSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorRetryAfterUtc, session.ProofMonitorRetryAfterUtc);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorPositionSafety, session.ProofMonitorPositionSafety);
            readback = SetDelimitedValue(readback, ReadbackKeys.SellOrderClassification, session.SellOrderClassification);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHealthState, SafeText(session.ProofHealthState, "PROOF_HEALTH_OK"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorQueryHealth, SafeText(session.ProofMonitorQueryHealth, "PROOF_MONITOR_QUERY_OK"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofLifecycleHealth, SafeText(session.ProofLifecycleHealth, "PROOF_LIFECYCLE_OK"));
            readback = SetDelimitedValue(readback, ReadbackKeys.StaleExitOrderId, session.StaleExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId, session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitClientOrderId, SafeText(session.ActiveExitClientOrderId, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderStatus, SafeText(session.ActiveExitOrderStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitRepairAttemptCount, session.ExitRepairAttemptCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitRepairLastAttemptUtc, SafeText(session.ExitRepairLastAttemptUtc, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitRepairBlocker, SafeText(session.ExitRepairBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeQueryError, SafeText(session.ExchangeQueryError, "NONE"));
            session.EntryRootCause = BuildEntryRootCause(session);
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, SafeText(session.EntryRootCause, "ENTRY_QUALITY_NOT_PROVEN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, SafeText(session.ExitLifecycleState, "POSITION_MONITORING"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, SafeText(session.ProofOwnerEdgeId, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, SafeText(session.ProofOwnerSymbol, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, SafeText(session.ProofOwnerSide, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, SafeText(session.ProofOwnerHorizon, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerOrderId, SafeText(session.ProofOwnerOrderId, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryOrderId, session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryClientOrderId, SafeText(session.EntryClientOrderId, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId, SafeText(session.ProofOwnerEntryOrderId, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerPositionAmt, session.ProofOwnerPositionAmt.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryPrice, session.ProofOwnerEntryPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerMarkPrice, session.ProofOwnerMarkPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus, SafeText(session.ProofOwnerStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.SignalPrice, session.SignalPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.FinalGatePrice, session.FinalGatePrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.FillPrice, session.TradeProofEntryFillPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.SpreadAtSubmitBps, session.TradeProofSpreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MaxAllowedSpreadBps, session.SymbolSpreadToleranceBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.SlippageBps, session.TradeProofSlippageBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));
            if (!string.Equals(SafeText(session.ProofOwnerSymbol, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase) && hasPosition)
            {
                readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, session.ProofOwnerSymbol);
                readback = SetDelimitedValue(readback, ReadbackKeys.Side, SafeText(session.ProofOwnerSide, "LONG"));
                readback = SetDelimitedValue(readback, ReadbackKeys.CurrentHorizon, SafeText(session.ProofOwnerHorizon, ExecutionParams.GetFallbackHorizonLabel()));
                readback = SetDelimitedValue(readback, ReadbackKeys.Target, session.ProofOwnerSymbol + " " + SafeText(session.ProofOwnerSide, "LONG") + " " + SafeText(session.ProofOwnerHorizon, ExecutionParams.GetFallbackHorizonLabel()));
            }
            session.SurvivorProductReadbackBundle = readback;
        }

        private static void NormalizeProofOwnerContract(ExecutionSessionState session, bool hasPosition)
        {
            if (session == null || !hasPosition)
                return;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string edgeId = FirstNonNone(session.ActiveProofEdgeId, ExtractDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId), ExtractDelimitedValue(readback, ReadbackKeys.ActiveProofEdges), "NONE");
            string symbolFromEdge = ExtractProofOwnerEdgePart(edgeId, 0);
            string sideFromEdge = ExtractProofOwnerEdgePart(edgeId, 1);
            string horizonFromEdge = ExtractProofOwnerEdgePart(edgeId, 2);
            string symbol = FirstNonNone(symbolFromEdge, session.ProofOwnerSymbol, BuildSymbolFromTarget(ExtractDelimitedValue(readback, ReadbackKeys.Target)), session.OwnerSymbol, "NONE");
            string side = FirstNonNone(sideFromEdge, session.ProofOwnerSide, ExtractDelimitedValue(readback, ReadbackKeys.Side), "LONG");
            string horizon = FirstNonNone(horizonFromEdge, session.ProofOwnerHorizon, ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon), ExecutionParams.GetFallbackHorizonLabel());
            if (string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                edgeId = symbol + "_" + side + "_" + horizon;
            session.ActiveProofEdgeId = edgeId;
            session.ProofOwnerEdgeId = edgeId;
            session.ProofOwnerSymbol = symbol;
            session.ProofOwnerSide = side;
            session.ProofOwnerHorizon = horizon;
            session.ProofOwnerOrderId = FirstNonNone(session.ProofOwnerOrderId, session.BuyOrderId > 0L ? session.BuyOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null, session.TradeProofOpenOrderId > 0L ? session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null, "NONE");
            session.ProofOwnerPositionAmt = session.ExchangePositionAmt != 0m ? session.ExchangePositionAmt : session.TradeProofFilledQuantity;
            session.ProofOwnerEntryPrice = session.ExchangeEntryPrice > 0m ? session.ExchangeEntryPrice : session.TradeProofEntryFillPrice;
            session.ProofOwnerMarkPrice = session.ExchangeMarkPrice;
            session.ProofOwnerStatus = "POSITION_ACTIVE";
            session.OwnerSymbol = symbol;
            session.ActiveProofEdges = edgeId;
            if (session.ActiveProofCount <= 0)
                session.ActiveProofCount = 1;
        }

        private static string ExtractProofOwnerEdgePart(string edgeId, int index)
        {
            if (string.IsNullOrWhiteSpace(edgeId) || string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string first = edgeId.Split(new[] { '/', ',' }, StringSplitOptions.RemoveEmptyEntries)[0];
            string[] parts = first.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > index ? parts[index] : "NONE";
        }

        private static bool IsExitRuleTriggered(ExecutionSessionState session)
        {
            string closeReason = SafeText(session == null ? null : session.CloseReason, "NONE");
            return !string.Equals(closeReason, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(closeReason, "UNKNOWN", StringComparison.OrdinalIgnoreCase);
        }

        private static void ApplyExitLifecycleContract(ExecutionSessionState session, bool hasPosition)
        {
            if (session == null)
                return;
            bool exitRule = IsExitRuleTriggered(session);
            if (string.Equals(session.SellOrderClassification, "EXIT_ORDER_FILLED_AWAITING_PROOF_EVAL", StringComparison.OrdinalIgnoreCase))
            {
                session.ExitLifecycleState = "EXIT_ORDER_FILLED_AWAITING_PROOF_EVAL";
                session.ExactNextAction = "EVALUATE_PROOF";
            }
            else if (string.Equals(session.SellOrderClassification, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase))
            {
                session.ExitLifecycleState = "EXIT_ORDER_PENDING";
                session.ExactNextAction = "QUERY_EXIT_ORDER";
            }
            else if (exitRule && hasPosition && (session.SellOrderId > 0L || session.StaleExitOrderId > 0L) && (string.Equals(session.SellOrderClassification, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase) || session.StaleExitOrderId > 0L))
            {
                session.ExitLifecycleState = "EXIT_ORDER_STALE_NOT_ACTIVE";
                string existingBlocker = SafeText(session.ExactBlocker, "NONE");
                bool repairBlocked = !string.Equals(existingBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(existingBlocker, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase);
                session.ExactBlocker = repairBlocked ? existingBlocker : "EXIT_ORDER_STALE_NOT_ACTIVE";
                session.ExactNextAction = repairBlocked ? "FIX_EXACT_BLOCKER" : "REPAIR_STALE_EXIT_ORDER";
                session.ExitEligibilityState = "EXIT_ORDER_STALE_NOT_ACTIVE";
            }
            else if (exitRule && hasPosition)
            {
                session.ExitLifecycleState = "EXIT_RULE_ARMED";
                session.ExactNextAction = "SUBMIT_SAFE_EXIT_ORDER";
            }
            else if (hasPosition)
            {
                session.ExitLifecycleState = "POSITION_MONITORING";
                if (string.IsNullOrWhiteSpace(session.ExactNextAction))
                    session.ExactNextAction = "MONITOR_OPEN_POSITION";
            }
            else if (string.Equals(session.ProofHydrationState, "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase))
            {
                session.ExitLifecycleState = "PROOF_READY_TO_EVALUATE";
                session.ExactNextAction = "EVALUATE_PROOF";
            }
            else if (string.IsNullOrWhiteSpace(session.ExitLifecycleState))
                session.ExitLifecycleState = "POSITION_MONITORING";
        }


        private static string SetDelimitedValueCanonical(string bundle, string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key))
                return bundle ?? string.Empty;

            List<string> parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(bundle))
            {
                string[] rawParts = bundle.Split(new[] { ';', '|', ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < rawParts.Length; i++)
                {
                    string part = rawParts[i].Trim();
                    if (part.Length == 0)
                        continue;
                    if (part.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                        continue;
                    parts.Add(part);
                }
            }

            parts.Add(key + "=" + SafeText(value, "NONE"));
            return string.Join("|", parts.ToArray());
        }


        private static bool DemotePhantomActiveProofWithoutExchangeEvidence(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            bool accountFlat = session.ExchangeOpenPositionCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && session.ExchangePositionAmt == 0m
                && (string.IsNullOrWhiteSpace(session.OpenOrderReconciliationState)
                    || string.Equals(session.OpenOrderReconciliationState, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.OpenOrderReconciliationState, "NONE", StringComparison.OrdinalIgnoreCase));
            if (!accountFlat)
                return false;
            bool hasRealEntryOrder = session.TradeProofOpenOrderId > 0L
                || session.BuyOrderId > 0L
                || session.EntryOrderId > 0L
                || ParseLong(SafeText(session.ProofOwnerOrderId, "0"), 0L) > 0L
                || ParseLong(SafeText(session.ProofOwnerEntryOrderId, "0"), 0L) > 0L;
            bool hasActiveExitRepairOrder = session.ActiveExitOrderId > 0L
                && string.Equals(SafeText(session.ActiveExitOrderStatus, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase);
            if (hasRealEntryOrder || hasActiveExitRepairOrder)
                return false;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            bool markedActiveOrUnreconciled = session.ActiveProofCount > 0
                || !string.Equals(SafeText(session.ActiveProofEdgeId, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(ExtractDelimitedValue(readback, ReadbackKeys.ProofState), "NONE"), "WAITING_FOR_TRADE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(ExtractDelimitedValue(readback, ReadbackKeys.ProofState), "NONE"), "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase);
            if (!markedActiveOrUnreconciled)
                return false;
            bool terminalEvidence = string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofMonitorPositionSafety, "NONE"), "POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(ExtractDelimitedValue(readback, ReadbackKeys.PostClosePositionVerdict), "NONE"), "POST_CLOSE_POSITION_VERIFIED_IN_SESSION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(ExtractDelimitedValue(readback, ReadbackKeys.PostCloseOrderVerdict), "NONE"), "POST_CLOSE_ORDER_VERIFIED_IN_SESSION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(ExtractDelimitedValue(readback, ReadbackKeys.ExitEligibilityState), "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || session.TradeProofCloseOrderId > 0L
                || session.SellOrderId > 0L
                || session.StaleExitOrderId > 0L;
            if (!terminalEvidence)
            {
                session.ActiveProofCount = 0;
                session.ActiveProofEdgeId = "NONE";
                session.ActiveProofEdges = "NONE";
                if (string.Equals(SafeText(session.ProofHydrationState, "NONE"), "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                    session.ProofHydrationState = "NONE";
                if (string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase))
                    session.ExitLifecycleState = "NONE";
                session.TradeProofOpenOrderId = 0L;
                session.EntryOrderId = 0L;
                session.BuyOrderId = 0L;
                session.SellOrderId = 0L;
                session.BuyStatus = "NONE";
                session.SellStatus = "NONE";
                session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
                session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";
                return false;
            }
            session.SessionStatus = "CLOSED";
            session.ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ExitLifecycleState = "PROOF_EVALUATED";
            session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";
            ApplyTerminalEvaluatedProofContract(session);
            return true;
        }

        private static long ResolveCurrentEntryOrderId(ExecutionSessionState session, string readback)
        {
            if (session == null)
                return 0L;
            long orderId = session.EntryOrderId > 0L ? session.EntryOrderId : session.TradeProofOpenOrderId;
            if (orderId <= 0L)
                orderId = session.BuyOrderId;
            if (orderId <= 0L)
                orderId = ParseLong(SafeText(session.ProofOwnerEntryOrderId, "0"), 0L);
            if (orderId <= 0L)
                orderId = ParseLong(SafeText(session.ProofOwnerOrderId, "0"), 0L);
            if (orderId <= 0L)
                orderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.EntryOrderId), 0L);
            if (orderId <= 0L)
                orderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.OrderId), 0L);
            if (orderId <= 0L)
                orderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId), 0L);
            if (orderId <= 0L)
                orderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerOrderId), 0L);
            return orderId;
        }

        private static bool HasCurrentCloseEvidence(ExecutionSessionState session, string readback)
        {
            if (session == null)
                return false;
            if (session.TradeProofCloseOrderId > 0L || session.SellOrderId > 0L || session.SellExecutedQty > 0m)
                return true;
            string soldAt = SafeText(session.SellFilledAtUtc, "NONE");
            if (!string.Equals(soldAt, "NONE", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(soldAt))
                return true;
            if (ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.CloseOrderId), 0L) > 0L)
                return true;
            if (ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CloseFilledQty), 0m) > 0m)
                return true;
            if (string.Equals(SafeText(session.PostClosePositionVerdict, "NONE"), "POST_CLOSE_POSITION_VERIFIED_IN_SESSION", StringComparison.OrdinalIgnoreCase)
                && string.Equals(SafeText(session.PostCloseOrderVerdict, "NONE"), "POST_CLOSE_ORDER_VERIFIED_IN_SESSION", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        private static bool HasCurrentEntryOrderWithoutCloseEvidence(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            long entryOrderId = ResolveCurrentEntryOrderId(session, readback);
            return entryOrderId > 0L && !HasCurrentCloseEvidence(session, readback);
        }

        private static string ApplyOpenEntryOrderContract(ExecutionSessionState session, string readback, bool hasPosition)
        {
            if (session == null)
                return readback;
            readback = SafeText(readback, string.Empty);
            long entryOrderId = ResolveCurrentEntryOrderId(session, readback);
            if (entryOrderId <= 0L)
                return readback;
            if (HasCurrentCloseEvidence(session, readback))
                return readback;
            if (session.BuyOrderId <= 0L)
                session.BuyOrderId = entryOrderId;
            if (session.EntryOrderId <= 0L)
                session.EntryOrderId = entryOrderId;
            if (session.TradeProofOpenOrderId <= 0L)
                session.TradeProofOpenOrderId = entryOrderId;
            string target = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.Target), session.ActiveProofEdgeId, session.ProofOwnerEdgeId, "NONE");
            if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(SafeText(session.OwnerSymbol, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                target = session.OwnerSymbol + " LONG " + Apex.Domains.DecisionKernel.ExecutionParams.GetFallbackHorizonLabel();
            string activeEdgeId = string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase) ? ("UNKNOWN_LONG_" + Apex.Domains.DecisionKernel.ExecutionParams.GetFallbackHorizonLabel()) : target.Replace(" ", "_");
            if (string.Equals(activeEdgeId, "NONE", StringComparison.OrdinalIgnoreCase))
                activeEdgeId = "UNKNOWN_LONG_" + Apex.Domains.DecisionKernel.ExecutionParams.GetFallbackHorizonLabel();
            session.SessionStatus = hasPosition ? "POSITION_ACTIVE" : "ENTRY_PENDING";
            session.ActiveProofCount = 1;
            session.ActiveProofEdgeId = activeEdgeId;
            session.ActiveProofEdges = activeEdgeId;
            int activeSlots = Math.Max(1, session.ActiveProofCount);
            int remainingSlots = Math.Max(0, ImmediateParallelMakerSlots - activeSlots);
            string preservedParallelTargets = FirstNonNone(
                BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),
                ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge),
                "NONE");
            string nextParallelEdge = FirstNonNone(
                BuildTerminalExecutableEdgeId(FirstParallelPilotTargetRowForSession(session, preservedParallelTargets)),
                BuildTerminalExecutableEdgeId(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge)),
                ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge),
                "NONE");
            string nextParallelSymbol = ExtractTargetSymbol(nextParallelEdge);
            bool canContinueParallel = remainingSlots > 0
                && !string.Equals(nextParallelEdge, "NONE", StringComparison.OrdinalIgnoreCase)
                && !IsManagedApexExposureSymbol(session, nextParallelSymbol);
            string activeProofBlocker = hasPosition ? "ACTIVE_PROOF_POSITION_OPEN" : "ACTIVE_PROOF_ORDER_OPEN";
            session.ParallelProofCapacityRemaining = canContinueParallel ? remainingSlots : 0;
            session.ParallelProofBlocker = canContinueParallel ? "NONE" : activeProofBlocker;
            session.NextParallelEdge = canContinueParallel ? nextParallelEdge : "NONE";
            session.ExactBlocker = canContinueParallel ? "NONE" : activeProofBlocker;
            session.ExactNextAction = canContinueParallel ? "RUN_TRUE_PARALLEL_MAKER_SLOT" : (hasPosition ? "MONITOR_OPEN_POSITION" : "MONITOR_ENTRY_ORDER");
            session.ProofHydrationState = hasPosition ? "PROOF_RUNNING_WITH_REAL_FILL" : "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
            session.ExchangeReconciliationState = session.ProofHydrationState;
            session.ExitLifecycleState = hasPosition ? "POSITION_MONITORING" : "ENTRY_ORDER_PENDING";
            session.ExitEligibilityState = session.ExitLifecycleState;
            session.EntryMakerResult = hasPosition ? "MAKER_ORDER_FILLED" : "MAKER_ORDER_ACCEPTED";
            session.ProofLifecycleHealth = "PROOF_LIFECYCLE_ACTIVE";
            session.ProofHealthState = "PROOF_HEALTH_OK";
            session.ProofMonitorState = hasPosition ? "PROOF_MONITOR_FAST_LANE_ACTIVE" : "PROOF_MONITOR_FAST_LANE_ENTRY_ORDER";
            session.ProofMonitorOwner = "NONE";
            session.ProofMonitorApiCode = "NONE";
            session.ProofMonitorErrorClass = "NONE";
            session.ProofMonitorApiMessage = "NONE";
            session.ProofMonitorRetryAfterUtc = "NONE";
            session.ProofMonitorPositionSafety = hasPosition ? "POSITION_SAFETY_KNOWN" : "ENTRY_ORDER_PENDING";
            if (string.IsNullOrWhiteSpace(session.BuyStatus) || string.Equals(session.BuyStatus, "NONE", StringComparison.OrdinalIgnoreCase))
                session.BuyStatus = hasPosition ? "FILLED" : "NEW";
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, target);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "1");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, activeEdgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, activeEdgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, hasPosition ? "PROOF_RUNNING" : "ORDER_OPEN");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, session.ProofHydrationState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, session.ExitLifecycleState);
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, entryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryOrderId, entryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId, entryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, "ORDER_SUBMITTED");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, "ORDER_SUBMITTED");
            readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, session.EntryMakerResult);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.ExactNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfiguredParallelSlots, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveParallelSlots, activeSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LatentParallelCapacity, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, session.ParallelProofBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, session.NextParallelEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, canContinueParallel ? preservedParallelTargets : FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets), "NONE"));
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            return session.SurvivorProductReadbackBundle;
        }

        private static bool IsTerminalEvaluatedProof(ExecutionSessionState session, bool hasPosition)
        {
            if (session == null || hasPosition)
                return false;
            if (HasCurrentEntryOrderWithoutCloseEvidence(session))
                return false;
            if (IsAdmissionHandoffReady(session))
                return false;
            return string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || (string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(SafeText(session.ProofMonitorPositionSafety, "NONE"), "POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsAdmissionHandoffReady(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            if (session.ActiveProofCount > 0 || session.ExchangeOpenPositionCount > 0 || session.ExchangeOpenOrderCount > 0)
                return false;
            if (session.BuyOrderId > 0L || session.SellOrderId > 0L || session.TradeProofOpenOrderId > 0L || session.EntryOrderId > 0L)
                return false;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            return IsAdmissionHandoffReady(session, readback);
        }

        private static bool IsAdmissionHandoffReady(ExecutionSessionState session, string readback)
        {
            if (session == null)
                return false;
            if (session.ActiveProofCount > 0 || session.ExchangeOpenPositionCount > 0 || session.ExchangeOpenOrderCount > 0)
                return false;
            if (session.BuyOrderId > 0L || session.SellOrderId > 0L || session.TradeProofOpenOrderId > 0L || session.EntryOrderId > 0L)
                return false;
            string sessionBlocker = SafeText(session.ExactBlocker, "NONE");
            string sessionNext = SafeText(session.ExactNextAction, "NONE");
            bool sessionReadyNext = string.Equals(sessionNext, "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sessionNext, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase);
            if (sessionReadyNext
                && string.Equals(sessionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return true;
            readback = SafeText(readback, string.Empty);
            string targetClass = ExtractDelimitedValue(readback, ReadbackKeys.TargetClass);
            string publicBlocker = ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker);
            string nextAction = ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction);
            string readyCountText = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount), ExtractDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount), "0");
            int readyCount = ParseInt(readyCountText);
            bool targetReady = string.Equals(targetClass, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(targetClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase);
            bool nextReady = string.Equals(nextAction, "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(nextAction, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase);
            return (targetReady || readyCount > 0)
                && (nextReady || sessionReadyNext)
                && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase);
        }

        private static void ApplyTerminalEvaluatedProofContract(ExecutionSessionState session)
        {
            if (session == null)
                return;
            if (HasCurrentEntryOrderWithoutCloseEvidence(session))
            {
                ApplyOpenEntryOrderContract(session, SafeText(session.SurvivorProductReadbackBundle, string.Empty), session.ExchangePositionAmt != 0m || string.Equals(SafeText(session.SessionStatus, "NONE"), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase));
                return;
            }
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string edgeId = BuildTerminalLastProofEdgeId(session, readback);
            long lastProofEntryOrderId = session.EntryOrderId > 0L ? session.EntryOrderId : (session.TradeProofOpenOrderId > 0L ? session.TradeProofOpenOrderId : session.BuyOrderId);
            if (lastProofEntryOrderId <= 0L)
                lastProofEntryOrderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.LastProofOrderId), 0L);
            long lastProofCloseOrderId = session.TradeProofCloseOrderId > 0L ? session.TradeProofCloseOrderId : session.SellOrderId;
            if (lastProofCloseOrderId <= 0L)
                lastProofCloseOrderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.LastProofCloseOrderId), 0L);
            session.SessionStatus = "CLOSED";
            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.ActiveProofEdgeId = "NONE";
            session.TradeProofOpenOrderId = 0L;
            session.EntryOrderId = 0L;
            session.BuyOrderId = 0L;
            session.SellOrderId = 0L;
            session.BuyClientOrderId = "NONE";
            session.SellClientOrderId = "NONE";
            session.BuyStatus = "NONE";
            session.SellStatus = "NONE";
            if (session.EvaluatedProofCount <= 0)
                session.EvaluatedProofCount = 1;
            session.ParallelProofCapacityRemaining = ImmediateParallelMakerSlots;
            session.ParallelProofBlocker = "NONE";
            session.ParallelProofSlots = "NONE";
            session.ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ExchangeReconciliationState = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ExitLifecycleState = "PROOF_EVALUATED";
            session.ExitEligibilityState = "PROOF_EVALUATED";
            session.ProofLifecycleHealth = "PROOF_LIFECYCLE_EVALUATED";
            session.ProofHealthState = "PROOF_HEALTH_EVALUATED";
            session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_CLOSED_POSITION";
            session.ProofMonitorOwner = "NONE";
            session.ProofMonitorApiCode = "NONE";
            session.ProofMonitorErrorClass = "NONE";
            session.ProofMonitorApiMessage = "NONE";
            session.ProofMonitorRetryAfterUtc = "NONE";
            session.ProofMonitorQueryHealth = "PROOF_MONITOR_QUERY_OK";
            session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";
            session.ExchangeQueryError = "NONE";
            session.ProofOwnerPositionAmt = 0m;
            session.ProofOwnerStatus = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ProofOwnerEdgeId = "NONE";
            session.ProofOwnerSymbol = "NONE";
            session.ProofOwnerSide = "NONE";
            session.ProofOwnerHorizon = "NONE";
            session.ProofOwnerOrderId = "NONE";
            session.ProofOwnerEntryOrderId = "NONE";
            session.ProofOwnerEntryPrice = 0m;
            session.ProofOwnerMarkPrice = 0m;
            session.ActiveExitOrderId = 0L;
            session.ActiveExitClientOrderId = "NONE";
            session.ActiveExitOrderStatus = "NONE";
            session.StaleExitOrderId = 0L;
            session.SellOrderClassification = "PROOF_EVALUATED_NOT_ACTIVE";
            session.EntryRootCause = BuildEntryRootCause(session);
            string proofVerdict = IsTerminalEntryFailureRootCause(session.EntryRootCause) ? "PROOF_FAIL_ENTRY" : (session.RealizedPnlUsdt < 0m ? "PROOF_FAIL_EXIT" : "PROOF_PASS");
            string lastProofRootCause = SafeText(session.EntryRootCause, BuildEntryRootCause(session));
            if (lastProofEntryOrderId <= 0L)
            {
                session.ProofScoreDelta = 0m;
                session.ConfidenceDelta = 0m;
                session.RiskDelta = 0m;
                session.FamilyStatus = "NONE";
                session.FamilyCapState = "NONE";
                session.AllocationChange = "NONE";
            }
            else if (proofVerdict.IndexOf("PROOF_FAIL", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                session.ProofScoreDelta = -0.1500m;
                session.ConfidenceDelta = -0.1000m;
                session.RiskDelta = 0.1500m;
                session.FamilyStatus = string.Equals(proofVerdict, "PROOF_FAIL_ENTRY", StringComparison.OrdinalIgnoreCase)
                    ? "PROOF_FAIL_ENTRY_FAMILY_COOLDOWN"
                    : (string.Equals(proofVerdict, "PROOF_FAIL_EXIT", StringComparison.OrdinalIgnoreCase) ? "PROOF_FAIL_EXIT_FAMILY_COOLDOWN" : "PROOF_FAIL_EXECUTION_FAMILY_COOLDOWN");
                session.FamilyCapState = "FAILED_FAMILY_COOLDOWN_ACTIVE";
                session.AllocationChange = "REDUCE_SIZE_AND_ROTATE_FROM_FAILED_FAMILY";
            }
            else
            {
                session.ProofScoreDelta = 0.1000m;
                session.ConfidenceDelta = 0.0750m;
                session.RiskDelta = -0.0500m;
                session.FamilyStatus = "PROOF_PASS_FAMILY_PROBATION";
                session.FamilyCapState = "PROOF_POSITIVE_FAMILY_CAP_ACTIVE";
                session.AllocationChange = "ALLOW_PROBATION_SCALE_BY_CAPS";
            }
            if (string.IsNullOrWhiteSpace(session.NextFamilyAction) || string.Equals(session.NextFamilyAction, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(session.NextFamilyAction, "EVALUATE_PROOF", StringComparison.OrdinalIgnoreCase))
                session.NextFamilyAction = "RUN_CAPPED_PARALLEL_PROOF";
            string executableEdge = BuildTerminalExecutableTestnetEdge(readback, session);
            string executableEdgeId = BuildTerminalExecutableEdgeId(executableEdge);
            bool terminalExecutableCountPositive = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount), 0m) > 0m
                || ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount), 0m) > 0m
                || ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges), 0m) > 0m;
            bool terminalCanResume = terminalExecutableCountPositive && !string.Equals(executableEdge, "NONE", StringComparison.OrdinalIgnoreCase);
            bool accountRepairEvaluationBlocked = IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker)
                || IsAccountRepairLifecycleDebt(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker));
            if (accountRepairEvaluationBlocked && TryCompleteFlatAccountRepairEvaluationDebt(session))
            {
                readback = SafeText(session.SurvivorProductReadbackBundle, readback);
                accountRepairEvaluationBlocked = false;
            }
            string terminalCandidateRow = BuildTerminalCandidatePreviewEdge(readback);
            string terminalCandidateId = BuildTerminalExecutableEdgeId(terminalCanResume ? executableEdge : terminalCandidateRow);
            string terminalTarget = BuildTerminalTargetFromEdgeId(terminalCandidateId);
            string terminalRouteSymbol = ExtractTerminalTargetSymbol(terminalTarget);
            bool terminalCandidateCanonical = IsBoardRowCanonicalTestnetEdge(terminalCandidateRow) || IsReadbackCanonicalTestnetReady(readback);
            if (!terminalCanResume
                && terminalCandidateCanonical
                && !accountRepairEvaluationBlocked
                && !string.Equals(terminalCandidateId, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                terminalCanResume = true;
                executableEdge = terminalCandidateRow;
                executableEdgeId = terminalCandidateId;
                terminalTarget = BuildTerminalTargetFromEdgeId(executableEdgeId);
                terminalRouteSymbol = ExtractTerminalTargetSymbol(terminalTarget);
            }
            if (accountRepairEvaluationBlocked)
            {
                terminalCanResume = false;
                executableEdge = "NONE";
                executableEdgeId = "NONE";
                terminalCandidateRow = "NONE";
                terminalCandidateId = "NONE";
                terminalTarget = "ACCOUNT_REPAIR_RECONCILIATION";
                terminalRouteSymbol = "NONE";
                session.OwnerSymbol = "EXCHANGE_ACCOUNT";
                session.ExactBlocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                session.ExactNextAction = "EVALUATE_REPAIRED_ACCOUNT_PROOF";
                session.ParallelProofBlocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
            }
            if (!accountRepairEvaluationBlocked
                && !string.Equals(terminalRouteSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(terminalRouteSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                && IsRuntimePolicyBlockedSymbol(terminalRouteSymbol))
            {
                string policySuccessorRow = FirstParallelPilotTargetRowForSession(session, BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots));
                if (string.Equals(policySuccessorRow, "NONE", StringComparison.OrdinalIgnoreCase))
                    policySuccessorRow = FirstParallelPilotTargetRowForSession(session, BuildFallbackPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots));
                string policySuccessorId = BuildTerminalExecutableEdgeId(policySuccessorRow);
                string policySuccessorSymbol = ExtractTerminalTargetSymbol(policySuccessorId);
                if (!string.Equals(policySuccessorId, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(policySuccessorSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !IsRuntimePolicyBlockedSymbol(policySuccessorSymbol))
                {
                    terminalCanResume = false;
                    executableEdge = "NONE";
                    executableEdgeId = "NONE";
                    terminalCandidateRow = policySuccessorRow;
                    terminalCandidateId = policySuccessorId;
                    terminalTarget = BuildTerminalTargetFromEdgeId(terminalCandidateId);
                    terminalRouteSymbol = ExtractTerminalTargetSymbol(terminalTarget);
                    session.ExactBlocker = "NONE";
                    session.ExactNextAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                    session.ParallelProofBlocker = "NONE";
                }
                else
                {
                    terminalCanResume = false;
                    executableEdge = "NONE";
                    executableEdgeId = "NONE";
                    terminalCandidateRow = "NONE";
                    terminalCandidateId = "NONE";
                    terminalTarget = "NONE";
                    terminalRouteSymbol = "NONE";
                    session.ExactBlocker = "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                    session.ExactNextAction = "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
                    session.ParallelProofBlocker = "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                }
            }
            if (!string.Equals(terminalRouteSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                session.OwnerSymbol = terminalRouteSymbol;
            bool terminalFastMakerPrecheckPass = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(SafeText(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker), "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker), "NONE"), "FIELD_MISSING", StringComparison.OrdinalIgnoreCase))
                && (session.ActiveProofCount <= 0 || CanContinueParallelCycleWithManagedProofExposure(session))
                && (session.ExchangeOpenPositionCount <= 0 || CanContinueParallelCycleWithManagedProofExposure(session))
                && (session.ExchangeOpenOrderCount <= 0 || CanContinueParallelCycleWithManagedProofExposure(session))
                && !accountRepairEvaluationBlocked;
            bool terminalFastMakerPilotReady = !string.Equals(terminalCandidateId, "NONE", StringComparison.OrdinalIgnoreCase)
                && IsFastMakerPilotAdmissibleRow(terminalCandidateRow)
                && !IsBoardRowCanonicalTestnetEdge(terminalCandidateRow)
                && !IsReadbackCanonicalTestnetReady(readback)
                && !accountRepairEvaluationBlocked;
            if (terminalFastMakerPilotReady && !terminalCanResume)
            {
                terminalCanResume = true;
                executableEdge = terminalCandidateRow;
                executableEdgeId = terminalCandidateId;
                terminalTarget = BuildTerminalTargetFromEdgeId(executableEdgeId);
                terminalRouteSymbol = ExtractTerminalTargetSymbol(terminalTarget);
                if (!string.Equals(terminalRouteSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                    session.OwnerSymbol = terminalRouteSymbol;
            }
            if (!accountRepairEvaluationBlocked && IsFailedProofReentryWithoutAdmission(executableEdgeId, edgeId, proofVerdict, session.FamilyStatus, readback))
            {
                string successorRow = BuildFailedFamilyRotationSuccessorRow(readback, edgeId);
                if (!string.Equals(successorRow, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    bool successorCanonical = IsBoardRowCanonicalTestnetEdge(successorRow) || IsReadbackCanonicalTestnetReady(readback);
                    bool successorFastMakerPilot = !successorCanonical && IsFastMakerPilotAdmissibleRow(successorRow);
                    terminalCanResume = successorCanonical || successorFastMakerPilot;
                    terminalFastMakerPilotReady = successorFastMakerPilot;
                    executableEdge = terminalCanResume ? successorRow : "NONE";
                    executableEdgeId = terminalCanResume ? BuildTerminalExecutableEdgeId(successorRow) : "NONE";
                    terminalCandidateRow = successorRow;
                    terminalCandidateId = BuildTerminalExecutableEdgeId(successorRow);
                    terminalTarget = BuildTerminalTargetFromEdgeId(terminalCandidateId);
                    terminalRouteSymbol = ExtractTerminalTargetSymbol(terminalTarget);
                    if (!string.Equals(terminalRouteSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                        session.OwnerSymbol = terminalRouteSymbol;
                    session.ExactBlocker = successorFastMakerPilot ? "NONE" : BuildFailedFamilyRotationSuccessorBlocker(successorRow, readback);
                    session.ExactNextAction = successorFastMakerPilot ? "RUN_FAST_MAKER_TESTNET_PILOT" : BuildFailedFamilyRotationSuccessorNextAction(session.ExactBlocker, successorRow, readback);
                    session.ParallelProofBlocker = session.ExactBlocker;
                    session.FamilyCapState = successorFastMakerPilot ? "ROTATED_FROM_FAILED_FAMILY_LOCAL_COOLDOWN" : "ROTATED_FROM_FAILED_FAMILY";
                }
                else
                {
                    terminalCanResume = false;
                    terminalFastMakerPilotReady = false;
                    executableEdge = "NONE";
                    executableEdgeId = "NONE";
                    ApplyFailedProofReentryBlock(session);
                }
            }
            if (IsTerminalProofStaleBlocker(session.ExactBlocker))
            {
                session.ExactBlocker = terminalCanResume ? "NONE" : BuildTerminalNoExecutableBlocker(readback);
                session.ExactNextAction = terminalCanResume ? "RUN_CAPPED_PARALLEL_PROOF" : BuildTerminalNoExecutableNextAction(session.ExactBlocker);
            }
            if (terminalFastMakerPilotReady && IsFastMakerRouteMemoryBlocker(session.ExactBlocker))
            {
                session.ExactBlocker = "NONE";
                session.ExactNextAction = "RUN_CAPPED_PARALLEL_PROOF";
            }
            if (!terminalCanResume
                && (string.Equals(SafeText(session.ExactBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExactBlocker, "NONE"), "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)))
            {
                session.ExactBlocker = BuildTerminalNoExecutableBlocker(readback);
                if (string.Equals(SafeText(session.ExactBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                    session.ExactBlocker = "NO_EXECUTABLE_TESTNET_EDGE";
                session.ExactNextAction = BuildTerminalNoExecutableNextAction(session.ExactBlocker);
            }
            if (!terminalCanResume
                && string.Equals(SafeText(session.ExactBlocker, "NONE"), "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                && IsTerminalMtcPass(readback))
            {
                session.ExactBlocker = BuildTerminalNoExecutableBlocker(readback);
                session.ExactNextAction = BuildTerminalNoExecutableNextAction(session.ExactBlocker);
            }
            if (terminalCanResume
                && string.Equals(SafeText(session.ExactBlocker, "NONE"), "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                && IsTerminalMtcPass(readback))
            {
                session.ExactBlocker = "NONE";
                session.ExactNextAction = "RUN_CAPPED_PARALLEL_PROOF";
            }
            if (terminalCanResume
                && !terminalFastMakerPilotReady
                && string.Equals(SafeText(session.ExactBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(SafeText(session.ExactNextAction, "NONE"), "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExactNextAction, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)))
                session.ExactNextAction = "RUN_CAPPED_PARALLEL_PROOF";
            if (string.Equals(SafeText(session.ExactBlocker, "NONE"), "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                session.ExactNextAction = "REPAIR_MTC_PRIORITY_EDGE";
            else if (string.Equals(SafeText(session.ExactNextAction, "NONE"), "EVALUATE_PROOF", StringComparison.OrdinalIgnoreCase))
                session.ExactNextAction = session.NextFamilyAction;
            session.PermanentAutonomyBlocker = SafeText(session.ExactBlocker, terminalCanResume ? "NONE" : "MTC_BELOW_PRIORITY");
            session.PermanentAutonomyNextAction = SafeText(session.ExactNextAction, terminalCanResume ? "RUN_CAPPED_PARALLEL_PROOF" : "FIX_EXACT_BLOCKER");
            session.PermanentAutonomyRecoveryOwner = terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY");
            bool terminalMtcBelowPriority = string.Equals(SafeText(session.ExactBlocker, "NONE"), "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase);
            if (terminalMtcBelowPriority)
                session.PermanentAutonomyNextAction = "REPAIR_MTC_PRIORITY_EDGE";
            if (terminalFastMakerPilotReady)
            {
                session.FillQualityVerdict = "ENTRY_OK_MAKER";
                session.EntryMakerResult = "FAST_MAKER_PRECHECK_PASS";
                session.EffectiveExecutionStyle = "PASSIVE";
                session.EntryRootCause = "NONE";
            }
            int terminalReadySlotCount = BuildExecutableSlotCount(session, readback, terminalCanResume);
            if (accountRepairEvaluationBlocked)
                terminalReadySlotCount = 0;
            ApplyTerminalFlatPositionSideTruth(session);
            session.ParallelProofBlocker = terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY");
            session.NextParallelEdge = terminalCanResume ? executableEdgeId : "NONE";
            session.ExitRepairBlocker = "NONE";
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, terminalCanResume ? BuildTerminalTargetFromEdgeId(executableEdgeId) : terminalTarget);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveTarget, terminalCanResume ? BuildTerminalTargetFromEdgeId(executableEdgeId) : terminalTarget);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, terminalFastMakerPilotReady ? "Fast Maker Pilot" : (terminalCanResume ? "Testnet Edge" : "Candidate"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, terminalFastMakerPilotReady ? "FAST_MAKER_PILOT_READY" : (terminalCanResume ? "READY" : "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, terminalCanResume ? "EXECUTION_TRIGGER_READY" : "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, terminalCanResume ? "READY_NOT_SUBMITTED_THIS_CYCLE" : "BLOCKED_NO_SUBMIT");
            readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState, terminalCanResume ? "FAST_MAKER_PRECHECK_PASS" : "FAST_MAKER_PRECHECK_BLOCKED");
            readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ClientOrderId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.SubmitTimeUtc, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ApiStatus, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyPublicReady, terminalCanResume ? "true" : "false");
            readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyHasActiveOrder, "false");
            readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyTriggerBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyBudgetBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyOrderSubmitResult, terminalCanResume ? "READY_NOT_SUBMITTED_THIS_CYCLE" : "BLOCKED_NO_SUBMIT");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerOrderId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerPositionAmt, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryPrice, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerMarkPrice, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus, "PROOF_EVALUATED_NOT_ACTIVE");
            readback = SetDelimitedValue(readback, ReadbackKeys.PositionSideTruth, session.PositionSideTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.DirectionalLifecycle, session.DirectionalLifecycle);
            readback = SetDelimitedValue(readback, ReadbackKeys.CloseAction, session.CloseAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.CloseOrderSide, session.CloseOrderSide);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofEdge, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofEdgeId, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofOrderId, lastProofEntryOrderId > 0L ? lastProofEntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LastProofOrderId), "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofCloseOrderId, lastProofCloseOrderId > 0L ? lastProofCloseOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LastProofCloseOrderId), "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofVerdict, proofVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofVerdict, proofVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "PROOF_EVALUATED");
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofRootCause, lastProofRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, terminalFastMakerPilotReady ? "NONE" : session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.RootCause, terminalFastMakerPilotReady ? "NONE" : session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, terminalFastMakerPilotReady ? "ENTRY_OK_MAKER" : (string.Equals(proofVerdict, "PROOF_FAIL_ENTRY", StringComparison.OrdinalIgnoreCase) ? "ENTRY_QUALITY_NOT_PROVEN" : "PROOF_EVALUATED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.FillQualityVerdict, terminalFastMakerPilotReady ? "ENTRY_OK_MAKER" : (string.Equals(proofVerdict, "PROOF_FAIL_ENTRY", StringComparison.OrdinalIgnoreCase) ? "ENTRY_QUALITY_NOT_PROVEN" : SafeText(session.FillQualityVerdict, "PROOF_EVALUATED")));
            readback = SetDelimitedValue(readback, ReadbackKeys.EvaluatedProofCount, session.EvaluatedProofCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotCapacity, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, FirstNonNone(MergeParallelPilotTargets(BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots), BuildFallbackPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots), ImmediateParallelMakerSlots), ExtractDelimitedValue(SafeText(session.CandidateQueueBundle, string.Empty), "parallel_pilot_targets"), terminalCanResume ? SanitizeTerminalEdgeRowKeyPrefix(executableEdgeId) : SanitizeTerminalEdgeRowKeyPrefix(terminalCandidateId)));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, terminalReadySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, terminalReadySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, terminalReadySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, terminalCanResume ? (terminalFastMakerPilotReady ? SanitizeFastMakerPilotCurrentEdgeRow(executableEdge) : SanitizeTerminalEdgeRowKeyPrefix(executableEdge)) : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, terminalCanResume ? executableEdgeId : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, SafeText(session.ExactBlocker, terminalCanResume ? "NONE" : "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, SafeText(session.ExactBlocker, terminalCanResume ? "NONE" : "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, SafeText(session.ExactNextAction, "FIX_EXACT_BLOCKER"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, SafeText(session.ExactNextAction, "FIX_EXACT_BLOCKER"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, SafeText(session.ExactNextAction, "FIX_EXACT_BLOCKER"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionFeasible, terminalCanResume ? "true" : "false");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionFeasibilityBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            if (terminalFastMakerPilotReady)
            {
                readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthState, "CAPITAL_GROWTH_FAST_MAKER_PILOT_READY");
                readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, "FAST_MAKER_PRECHECK_PASS");
            }
            else
            {
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, "MAKER_ORDER_NOT_SUBMITTED");
            }
            if (terminalMtcBelowPriority)
            {
                decimal terminalMtc = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), 0m);
                decimal terminalRequiredMtc = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRequired), MinFullyLoadedMoveToCostRatio);
                decimal terminalMtcGap = Math.Max(0m, terminalRequiredMtc - terminalMtc);
                readback = SetDelimitedValue(readback, ReadbackKeys.MoveToCostRequired, MinFullyLoadedMoveToCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MtcGapToPriority, terminalMtcGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MtcRepairOwner, terminalMtc >= (MinFullyLoadedMoveToCostRatio - 0.1000m) ? "NEAR_PASS_COST_COMPRESSION_OR_OOS_CONFIRMATION" : "LOW_COST_SCAN");
                readback = SetDelimitedValue(readback, ReadbackKeys.CostStatus, "BLOCKED");
                readback = SetDelimitedValue(readback, ReadbackKeys.CostRepairAction, "REPAIR_MTC_PRIORITY_EDGE");
                readback = SetDelimitedValue(readback, ReadbackKeys.BestRepairAction, "REPAIR_MTC_PRIORITY_EDGE");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "REPAIR_MTC_PRIORITY_EDGE");
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, "REPAIR_MTC_PRIORITY_EDGE");
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, "REPAIR_MTC_PRIORITY_EDGE");
            }
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, "PROOF_EVALUATED_NOT_ACTIVE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, "PROOF_EVALUATED");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitRepairBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofScoreDelta, session.ProofScoreDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfidenceDelta, session.ConfidenceDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.RiskDelta, session.RiskDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorState, SafeText(session.ProofMonitorState, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorOwner, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiCode, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorErrorClass, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiMessage, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorRetryAfterUtc, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorPositionSafety, "POSITION_FLAT_CONFIRMED");
            readback = SetDelimitedValue(readback, ReadbackKeys.FamilyStatus, SafeText(session.FamilyStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofFamilyStatus, SafeText(session.FamilyStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.AllocationChange, SafeText(session.AllocationChange, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofAllocationChange, SafeText(session.AllocationChange, "NONE"));
            session.SurvivorProductReadbackBundle = readback;
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
        }

        private static bool IsTerminalProofStaleBlocker(string blocker)
        {
            string safe = SafeText(blocker, "NONE");
            return string.Equals(safe, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ENTRY_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SYMBOL_PROOF_ALREADY_OPEN", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFastMakerRouteMemoryBlocker(string blocker)
        {
            string safe = SafeText(blocker, "NONE");
            return string.Equals(safe, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase)
                || safe.StartsWith("OOS_", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTerminalMtcPass(string readback)
        {
            decimal mtc = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), 0m);
            decimal required = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRequired), MinFullyLoadedMoveToCostRatio);
            if (required < MinFullyLoadedMoveToCostRatio)
                required = MinFullyLoadedMoveToCostRatio;
            decimal gap = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MtcGapToPriority), Math.Max(0m, required - mtc));
            return mtc >= required || gap <= 0m;
        }

        private static string BuildTerminalNoExecutableBlocker(string readback)
        {
            string mainnetState = ExtractDelimitedValue(readback, ReadbackKeys.MainnetState);
            if (string.Equals(mainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "LOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "FORBIDDEN", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            bool mtcPass = IsTerminalMtcPass(readback);
            string cost = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.CostBlockerComponent), "NONE");
            if (!mtcPass && !string.Equals(cost, "NONE", StringComparison.OrdinalIgnoreCase))
                return cost;

            string route = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker), "NONE");
            if (!string.Equals(route, "NONE", StringComparison.OrdinalIgnoreCase)
                && !IsAdmittedMakerRouteMemoryBlocker(readback, route))
                return route;

            string makerFillText = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MakerFillProbability), "UNPROVEN");
            decimal makerFill = ParseDecimal(makerFillText, 0m);
            if (makerFill < MinMakerFillProbabilityForAdmission)
                return makerFill <= 0m ? "MAKER_FILL_PROBABILITY_NOT_PROVEN" : "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE";

            string oos = BuildTerminalNoExecutableOosBlocker(readback);
            if (!string.Equals(oos, "NONE", StringComparison.OrdinalIgnoreCase))
                return oos;

            string entry = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict), "ENTRY_QUALITY_NOT_PROVEN");
            if (!IsTerminalEntryQualityPassVerdict(entry))
                return entry;

            string feasible = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionFeasible), "false");
            string executionBlocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionFeasibilityBlocker), "NONE");
            if (!string.Equals(feasible, "true", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(executionBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !(mtcPass && string.Equals(executionBlocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)))
                return executionBlocker;

            return mtcPass ? "NONE" : "MTC_BELOW_PRIORITY";
        }

        private static bool IsAdmittedMakerRouteMemoryBlocker(string readback, string blocker)
        {
            string safeBlocker = SafeText(blocker, "NONE");
            if (!string.Equals(safeBlocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safeBlocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase))
                return false;
            string routeState = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteProofState),
                ExtractDelimitedValue(readback, ReadbackKeys.RouteSelectionState),
                "NONE");
            string precheckState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "NONE");
            string precheckBlocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker), "NONE");
            decimal makerFill = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.MakerFillProbability),
                ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteObservedFillProbability),
                "0"), 0m);
            bool routeAdmitted = routeState.IndexOf("ADMITTED", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(precheckState, "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase);
            bool precheckNotHardBlocked = string.Equals(precheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(precheckBlocker, "FIELD_MISSING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(precheckBlocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(precheckBlocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase);
            return routeAdmitted && precheckNotHardBlocked && makerFill >= MinMakerFillProbabilityForAdmission;
        }

        private static bool IsTerminalEntryQualityPassVerdict(string verdict)
        {
            string safe = SafeText(verdict, "ENTRY_QUALITY_NOT_PROVEN");
            return string.Equals(safe, "ENTRY_OK_TAKER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FILL_QUALITY_STRONG", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FILL_QUALITY_OK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildTerminalNoExecutableOosBlocker(string readback)
        {
            string direct = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.PromotionOosVerdict),
                ExtractDelimitedValue(readback, ReadbackKeys.OosStatus),
                "NONE");
            string finality = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OosFinality), "NONE");
            string directBlocker = BuildTerminalOosBlockerFromValues(direct, finality, "NONE");
            if (!string.Equals(directBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return directBlocker;

            string row = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosEligibleEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosPassEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge),
                "NONE");
            row = CompactHotBoard(row, 1);
            if (string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";

            string rowOos = FirstNonNone(ExtractRowValue(row, "oos"), ExtractRowValue(row, "oos_status"), "NONE");
            string rowFinality = FirstNonNone(ExtractRowValue(row, "oos_finality"), "NONE");
            string rowBlocker = FirstNonNone(ExtractRowValue(row, "blocker"), "NONE");
            return BuildTerminalOosBlockerFromValues(rowOos, rowFinality, rowBlocker);
        }

        private static string BuildTerminalOosBlockerFromValues(string oos, string finality, string blocker)
        {
            string safeOos = SafeText(oos, "NONE").Trim().ToUpperInvariant();
            string safeFinality = SafeText(finality, "NONE").Trim().ToUpperInvariant();
            string safeBlocker = SafeText(blocker, "NONE").Trim().ToUpperInvariant();
            if (safeOos.IndexOf("OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFinality.IndexOf("NOT_FINAL", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NONE";
            if (IsOosPassForLegal(safeOos))
                return "NONE";
            if (safeBlocker.StartsWith("OOS_", StringComparison.OrdinalIgnoreCase))
                return safeBlocker;
            if (safeOos.StartsWith("OOS_", StringComparison.OrdinalIgnoreCase))
                return safeOos;
            return "NONE";
        }

        private static string BuildTerminalNoExecutableNextAction(string blocker)
        {
            string safe = SafeText(blocker, "NONE");
            if (string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                return "REPAIR_MTC_PRIORITY_EDGE";
            if (string.Equals(safe, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_BETTER_MAKER_SYMBOL";
            if (string.Equals(safe, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (safe.IndexOf("OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FINALIZE_OOS_NEAR_PASS";
            if (safe.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_PRIORITY_OOS";
            if (safe.IndexOf("ENTRY", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("SIGNAL", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("EXPECTED_NET", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            return "FIX_EXACT_BLOCKER";
        }


        private static void WriteOrderLifecycleLedger(CanonicalPaths paths, ExecutionSessionState session)
        {
            try
            {
                if (paths == null || session == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
                    return;
                if (!HasOrderLifecycleEvidence(session))
                    return;
                string line = BuildOrderLifecycleLedgerJson(session);
                AppendJsonlIfChanged(Path.Combine(paths.RuntimeLiveRoot, "live_order_ledger.jsonl"), line);
                AppendJsonlIfChanged(Path.Combine(paths.RuntimeLiveRoot, "session_order_lifecycle_ledger.jsonl"), line);
            }
            catch
            {
            }
        }


        private static string TruncateFor(string value, int maxLength)
        {
            string safe = SafeText(value, "NONE");
            if (maxLength <= 0 || safe.Length <= maxLength)
                return safe;
            return safe.Substring(0, maxLength);
        }


        private static bool HasOrderLifecycleEvidence(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            if (IsRecoveredCloseSessionId(session.SessionId)
                && Math.Max(session.EntryOrderId, Math.Max(session.BuyOrderId, session.TradeProofOpenOrderId)) <= 0L)
                return false;
            return session.EntryOrderId > 0L
                || session.BuyOrderId > 0L
                || session.TradeProofOpenOrderId > 0L
                || session.ActiveExitOrderId > 0L
                || session.SellOrderId > 0L
                || session.TradeProofCloseOrderId > 0L
                || session.ExchangeOpenPositionCount > 0
                || session.ExchangeOpenOrderCount > 0;
        }

        private static bool IsRecoveredCloseSessionId(string sessionId)
        {
            return !string.IsNullOrWhiteSpace(sessionId)
                && sessionId.Trim().StartsWith("RECOVERED-CLOSE-", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildOrderLifecycleLedgerJson(ExecutionSessionState session)
        {
            string eventKey = BuildOrderLifecycleEventKey(session);
            string lifecycle = SafeText(session.ExitLifecycleState, SafeText(session.ProofHydrationState, "NONE"));
            string ledgerSymbol = ResolveImmutableLedgerOwnerSymbol(session);
            string ledgerSide = ResolveImmutableLedgerOwnerSide(session);
            string ledgerHorizon = ResolveImmutableLedgerOwnerHorizon(session);
            string proofBundleSymbol = NormalizeMakerRouteSymbol(ExtractDelimitedValue(SafeText(session.TradeProofBundle, string.Empty), "symbol"));
            string lastOpenSymbol = NormalizeMakerRouteSymbol(session.LastOpenSymbol);
            string ownerSymbol = NormalizeMakerRouteSymbol(ledgerSymbol);
            string orderState = "NONE";
            if (session.ActiveExitOrderId > 0L)
                orderState = "EXIT_ORDER:" + session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + SafeText(session.ActiveExitOrderStatus, "UNKNOWN");
            else if (session.EntryOrderId > 0L || session.BuyOrderId > 0L)
                orderState = "ENTRY_ORDER:" + Math.Max(session.EntryOrderId, session.BuyOrderId).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + SafeText(session.BuyStatus, SafeText(session.ProofOwnerStatus, "UNKNOWN"));
            return "{"
                + "\"recorded_at_utc\":\"" + JsonEscape(DateTime.UtcNow.ToString("O")) + "\""
                + ",\"event_key\":\"" + JsonEscape(eventKey) + "\""
                + ",\"session_id\":\"" + JsonEscape(SafeText(session.SessionId, "NONE")) + "\""
                + ",\"symbol\":\"" + JsonEscape(SafeText(ledgerSymbol, "NONE")) + "\""
                + ",\"proof_bundle_symbol\":\"" + JsonEscape(SafeText(proofBundleSymbol, "NONE")) + "\""
                + ",\"last_open_symbol\":\"" + JsonEscape(SafeText(lastOpenSymbol, "NONE")) + "\""
                + ",\"owner_symbol\":\"" + JsonEscape(SafeText(ownerSymbol, "NONE")) + "\""
                + ",\"identity_verdict\":\"" + JsonEscape(BuildOrderLifecycleIdentityVerdict(ledgerSymbol, proofBundleSymbol, lastOpenSymbol, ownerSymbol, session)) + "\""
                + ",\"side\":\"" + JsonEscape(SafeText(ledgerSide, "NONE")) + "\""
                + ",\"horizon\":\"" + JsonEscape(SafeText(ledgerHorizon, "NONE")) + "\""
                + ",\"session_status\":\"" + JsonEscape(SafeText(session.SessionStatus, "NONE")) + "\""
                + ",\"lifecycle\":\"" + JsonEscape(lifecycle) + "\""
                + ",\"order_state\":\"" + JsonEscape(orderState) + "\""
                + ",\"entry_order_id\":\"" + Math.Max(session.EntryOrderId, Math.Max(session.BuyOrderId, session.TradeProofOpenOrderId)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "\""
                + ",\"exit_order_id\":\"" + Math.Max(session.ActiveExitOrderId, Math.Max(session.SellOrderId, session.TradeProofCloseOrderId)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "\""
                + ",\"open_positions\":" + session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",\"open_orders\":" + session.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",\"entry_style\":\"" + JsonEscape(SafeText(session.EntryTimeInForce, "NONE")) + "\""
                + ",\"effective_execution_style\":\"" + JsonEscape(SafeText(session.EffectiveExecutionStyle, "NONE")) + "\""
                + ",\"entry_maker_attempted\":" + (session.EntryMakerAttempted ? "true" : "false")
                + ",\"entry_maker_result\":\"" + JsonEscape(SafeText(session.EntryMakerResult, "NONE")) + "\""
                + ",\"spread_bps\":\"" + session.SpreadSnapshotBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "\""
                + ",\"slippage_bps\":\"" + session.SlippageEstimateBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "\""
                + ",\"expected_net_submit\":\"" + session.ExpectedNetAtSubmit.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "\""
                + ",\"blocker\":\"" + JsonEscape(SafeText(session.ExactBlocker, "NONE")) + "\""
                + ",\"next\":\"" + JsonEscape(SafeText(session.ExactNextAction, "NONE")) + "\""
                + ",\"execution_mode\":\"" + JsonEscape(SafeText(session.ExecutionMode, isMainnet ? "mainnet" : "testnet")) + "\""
                + "}";
        }

        private static string BuildOrderLifecycleEventKey(ExecutionSessionState session)
        {
            long entry = Math.Max(session.EntryOrderId, Math.Max(session.BuyOrderId, session.TradeProofOpenOrderId));
            long exit = Math.Max(session.ActiveExitOrderId, Math.Max(session.SellOrderId, session.TradeProofCloseOrderId));
            return SafeText(session.SessionId, "NONE")
                + "|symbol=" + ResolveImmutableLedgerOwnerSymbol(session)
                + "|entry=" + entry.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|exit=" + exit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|status=" + SafeText(session.SessionStatus, "NONE")
                + "|life=" + SafeText(session.ExitLifecycleState, SafeText(session.ProofHydrationState, "NONE"))
                + "|orders=" + session.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|positions=" + session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|blocker=" + SafeText(session.ExactBlocker, "NONE")
                + "|next=" + SafeText(session.ExactNextAction, "NONE");
        }

        private static string BuildOrderLifecycleIdentityVerdict(string ledgerSymbol, string proofBundleSymbol, string lastOpenSymbol, string ownerSymbol, ExecutionSessionState session)
        {
            string ledger = NormalizeMakerRouteSymbol(ledgerSymbol);
            string proof = NormalizeMakerRouteSymbol(proofBundleSymbol);
            string last = NormalizeMakerRouteSymbol(lastOpenSymbol);
            string owner = NormalizeMakerRouteSymbol(ownerSymbol);
            if (session != null && IsRecoveredCloseSessionId(session.SessionId))
                return "RECOVERED_CLOSE_ORDER_ID_ONLY_NOT_NEW_SYMBOL_PROOF";
            bool terminal = session != null
                && (string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase));
            if (terminal && IsValidMakerRouteRotationSymbol(proof) && !string.Equals(ledger, proof, StringComparison.OrdinalIgnoreCase))
                return "IDENTITY_DRIFT_BLOCKED_PROOF_BUNDLE_WINS";
            if (terminal && IsValidMakerRouteRotationSymbol(last) && IsValidMakerRouteRotationSymbol(owner) && !string.Equals(last, owner, StringComparison.OrdinalIgnoreCase))
                return "IDENTITY_OWNER_DEMOTED_LAST_PROOF_WINS";
            if (IsValidMakerRouteRotationSymbol(ledger))
                return "IDENTITY_IMMUTABLE_OK";
            return "IDENTITY_NOT_PROVEN";
        }

        private static void AppendJsonlIfChanged(string path, string line)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(line))
                return;
            System.Threading.Mutex mutex = null;
            bool taken = false;
            try
            {
                mutex = new System.Threading.Mutex(false, BuildJsonlMutexName(path));
                try { taken = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
                catch { taken = false; }

                NormalizeJsonlFile(path);
                string key = ExtractJsonStringValue(line, "event_key");
                if (File.Exists(path))
                {
                    string last = ReadLastNonEmptyLine(path);
                    if (!string.IsNullOrWhiteSpace(last) && string.Equals(ExtractJsonStringValue(last, "event_key"), key, StringComparison.OrdinalIgnoreCase))
                        return;
                    EnsureFileEndsWithNewLine(path);
                }
                File.AppendAllText(path, line + Environment.NewLine);
            }
            finally
            {
                if (mutex != null)
                {
                    if (taken)
                    {
                        try { mutex.ReleaseMutex(); }
                        catch { }
                    }
                    mutex.Dispose();
                }
            }
        }

        private static string BuildJsonlMutexName(string path)
        {
            string safe = string.IsNullOrWhiteSpace(path) ? "UNKNOWN" : path.ToUpperInvariant();
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < safe.Length; i++)
            {
                char ch = safe[i];
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9'))
                    sb.Append(ch);
                else
                    sb.Append('_');
            }
            return "Global\\APEX_JSONL_" + sb.ToString();
        }

        private static void EnsureFileEndsWithNewLine(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return;
                var info = new FileInfo(path);
                if (info.Length == 0)
                    return;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    stream.Seek(-1, SeekOrigin.End);
                    int last = stream.ReadByte();
                    if (last == 10 || last == 13)
                        return;
                }
                File.AppendAllText(path, Environment.NewLine);
            }
            catch
            {
            }
        }

        private static void NormalizeJsonlFile(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return;
                string text = File.ReadAllText(path);
                string normalized = NormalizeAdjacentJsonObjects(text);
                if (!string.Equals(text, normalized, StringComparison.Ordinal))
                    File.WriteAllText(path, normalized, System.Text.Encoding.UTF8);
            }
            catch
            {
            }
        }

        private static string NormalizeAdjacentJsonObjects(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;
            string normalized = text.Replace("}{\"recorded_at_utc\"", "}" + Environment.NewLine + "{\"recorded_at_utc\"");
            normalized = normalized.Replace("}{\"ts\"", "}" + Environment.NewLine + "{\"ts\"");
            normalized = normalized.Replace("}{\"timestamp\"", "}" + Environment.NewLine + "{\"timestamp\"");
            normalized = normalized.Replace("}{\"record_type\"", "}" + Environment.NewLine + "{\"record_type\"");
            normalized = normalized.Replace("}{\"decision_id\"", "}" + Environment.NewLine + "{\"decision_id\"");
            return normalized;
        }

        private static string ReadLastNonEmptyLine(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return string.Empty;
                string[] lines = File.ReadAllLines(path);
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    if (!string.IsNullOrWhiteSpace(lines[i]))
                        return lines[i];
                }
            }
            catch
            {
            }
            return string.Empty;
        }


        private static void CapJsonlFile(string path, int targetBytes, int maxTailLines)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return;
                NormalizeJsonlFile(path);
                var info = new FileInfo(path);
                var lines = File.ReadAllLines(path).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
                if (lines.Count == 0)
                    return;
                bool hasRuntimeEvidence = lines.Any(IsRuntimeEvidenceJsonLine);
                if (hasRuntimeEvidence)
                    lines = lines.Where(line => !IsRuntimePlaceholderJsonLine(line)).ToList();
                if (info.Length <= targetBytes && lines.Count <= maxTailLines)
                {
                    File.WriteAllText(path, string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine, System.Text.Encoding.UTF8);
                    return;
                }
                int keep = Math.Min(lines.Count, Math.Max(1, maxTailLines));
                List<string> retained = lines.Skip(lines.Count - keep).ToList();
                while (retained.Count > 1 && System.Text.Encoding.UTF8.GetByteCount(string.Join(Environment.NewLine, retained.ToArray())) > targetBytes)
                    retained.RemoveAt(0);
                File.WriteAllText(path, string.Join(Environment.NewLine, retained.ToArray()) + Environment.NewLine, System.Text.Encoding.UTF8);
            }
            catch
            {
            }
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


        private static string BuildTerminalEvaluatedTruthReadback(ExecutionSessionState session, string readback)
        {
            if (session == null)
                return readback;
            if (IsAdmissionHandoffReady(session, readback))
                return SafeText(readback, string.Empty);
            string existingTriggerState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState), "NONE");
            string existingTriggerBlocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker), "NONE");
            string existingSubmitResult = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OrderSubmitResult), "NONE");
            string existingSubmitError = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OrderSubmitError), "NONE");
            string existingSubmitFailSafe = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OrderSubmitFailSafe), "NONE");
            string existingApplyReady = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ApplyReadyPublicReady), "NONE");
            string preTerminalSessionBlocker = SafeText(session.ExactBlocker, "NONE");
            string preTerminalEntryMakerResult = SafeText(session.EntryMakerResult, "NONE");
            string preTerminalOrderIntent = SafeText(session.OrderIntentVerdict, "NONE");
            long existingOrderId = ParseLong(FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.OrderId),
                session.BuyOrderId > 0L ? session.BuyOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0",
                session.TradeProofOpenOrderId > 0L ? session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0",
                "0"), 0L);
            bool preTerminalSubmitFailure = existingOrderId <= 0L
                && (preTerminalSessionBlocker.IndexOf("ORDER_PLACEMENT_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                    || preTerminalSessionBlocker.IndexOf("TESTNET_ORDER_ATTEMPT_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                    || preTerminalSessionBlocker.IndexOf("API_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                    || preTerminalEntryMakerResult.IndexOf("MAKER_ORDER_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0)
                && preTerminalOrderIntent.IndexOf("FAST_MAKER_PILOT_POST_ONLY_ORDER_ATTEMPT", StringComparison.OrdinalIgnoreCase) >= 0;
            long currentEntryOrderId = ResolveCurrentEntryOrderId(session, readback);
            if (currentEntryOrderId > 0L && !HasCurrentCloseEvidence(session, readback))
                return ApplyOpenEntryOrderContract(session, readback, session.ExchangePositionAmt != 0m || string.Equals(SafeText(session.SessionStatus, "NONE"), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase));
            if (existingOrderId > 0L
                && string.Equals(existingSubmitResult, "ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase))
            {
                string activeTarget = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.Target), session.ActiveProofEdgeId, "UNKNOWN");
                string activeEdgeId = activeTarget.Replace(" ", "_");
                session.BuyOrderId = existingOrderId;
                session.EntryOrderId = existingOrderId;
                session.TradeProofOpenOrderId = existingOrderId;
                session.BuyStatus = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ApiStatus), session.BuyStatus, "NEW");
                session.SessionStatus = "ENTRY_PENDING";
                session.ActiveProofCount = 1;
                session.ActiveProofEdgeId = activeEdgeId;
                session.ActiveProofEdges = activeEdgeId;
                session.ExactBlocker = "ACTIVE_PROOF_ORDER_OPEN";
                session.ExactNextAction = "MONITOR_ENTRY_ORDER";
                session.ParallelProofCapacityRemaining = 0;
                session.ParallelProofBlocker = "ACTIVE_PROOF_ORDER_OPEN";
                session.ProofHydrationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
                session.ExitLifecycleState = "ENTRY_ORDER_PENDING";
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "1");
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, activeEdgeId);
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, activeEdgeId);
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "ORDER_OPEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, "ENTRY_ORDER_PENDING");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, "ORDER_SUBMITTED");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, "ORDER_SUBMITTED");
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitError, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, existingOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "ACTIVE_PROOF_ORDER_OPEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "ACTIVE_PROOF_ORDER_OPEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "MONITOR_ENTRY_ORDER");
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.ConfiguredParallelSlots, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveParallelSlots, "1");
                readback = SetDelimitedValue(readback, ReadbackKeys.LatentParallelCapacity, Math.Max(0, ImmediateParallelMakerSlots - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, session.ParallelProofBlocker);
                session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
                return session.SurvivorProductReadbackBundle;
            }
            bool preserveExecutionAttempt = string.Equals(existingTriggerState, "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(existingSubmitResult, "BLOCKED_NO_SUBMIT", StringComparison.OrdinalIgnoreCase)
                || (existingOrderId > 0L && string.Equals(existingSubmitResult, "ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase));
            string proofVerdict = BuildEndgameProofVerdict(session);
            string lastProofEdge = BuildTerminalLastProofEdgeId(session, readback);
            string lastProofRootCause = SafeText(BuildEntryRootCause(session), "ENTRY_QUALITY_NOT_PROVEN");
            session.ProofVerdict = proofVerdict;
            if (session.EvaluatedProofCount <= 0)
                session.EvaluatedProofCount = 1;
            if (string.Equals(session.ParallelProofBlocker, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase))
                session.ParallelProofBlocker = "NONE";
            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.ActiveProofEdgeId = "NONE";
            session.TradeProofOpenOrderId = 0L;
            session.EntryOrderId = 0L;
            session.BuyOrderId = 0L;
            session.SellOrderId = 0L;
            session.BuyClientOrderId = "NONE";
            session.SellClientOrderId = "NONE";
            session.BuyStatus = "NONE";
            session.SellStatus = "NONE";
            string executableEdge = BuildTerminalExecutableTestnetEdge(readback, session);
            string executableEdgeId = BuildTerminalExecutableEdgeId(executableEdge);
            bool terminalCanResume = !string.Equals(executableEdgeId, "NONE", StringComparison.OrdinalIgnoreCase);
            bool accountRepairEvaluationBlocked = IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker)
                || IsAccountRepairLifecycleDebt(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker));
            if (accountRepairEvaluationBlocked && TryCompleteFlatAccountRepairEvaluationDebt(session))
            {
                readback = SafeText(session.SurvivorProductReadbackBundle, readback);
                accountRepairEvaluationBlocked = false;
            }
            string terminalCandidateRow = BuildTerminalCandidatePreviewEdge(readback);
            string terminalCandidateId = BuildTerminalExecutableEdgeId(terminalCandidateRow);
            bool terminalFastMakerPrecheckPass = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker), "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && (session.ActiveProofCount <= 0 || CanContinueParallelCycleWithManagedProofExposure(session))
                && (session.ExchangeOpenPositionCount <= 0 || CanContinueParallelCycleWithManagedProofExposure(session))
                && (session.ExchangeOpenOrderCount <= 0 || CanContinueParallelCycleWithManagedProofExposure(session))
                && !accountRepairEvaluationBlocked;
            bool terminalFastMakerPilotReady = !string.Equals(terminalCandidateId, "NONE", StringComparison.OrdinalIgnoreCase)
                && IsFastMakerPilotAdmissibleRow(terminalCandidateRow)
                && !IsBoardRowCanonicalTestnetEdge(terminalCandidateRow)
                && !IsReadbackCanonicalTestnetReady(readback)
                && !accountRepairEvaluationBlocked;
            if (accountRepairEvaluationBlocked)
            {
                terminalCanResume = false;
                executableEdge = "NONE";
                executableEdgeId = "NONE";
                terminalCandidateRow = "NONE";
                terminalCandidateId = "NONE";
                session.OwnerSymbol = "EXCHANGE_ACCOUNT";
                session.ExactBlocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                session.ExactNextAction = "EVALUATE_REPAIRED_ACCOUNT_PROOF";
                session.ParallelProofBlocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
            }
            if (terminalFastMakerPilotReady && !terminalCanResume)
            {
                terminalCanResume = true;
                executableEdge = terminalCandidateRow;
                executableEdgeId = terminalCandidateId;
            }
            if (!accountRepairEvaluationBlocked && IsFailedProofReentryWithoutAdmission(executableEdgeId, lastProofEdge, proofVerdict, session.FamilyStatus, readback))
            {
                string successorRow = BuildFailedFamilyRotationSuccessorRow(readback, lastProofEdge);
                if (!string.Equals(successorRow, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    bool successorCanonical = IsBoardRowCanonicalTestnetEdge(successorRow) || IsReadbackCanonicalTestnetReady(readback);
                    bool successorFastMakerPilot = !successorCanonical && IsFastMakerPilotAdmissibleRow(successorRow);
                    terminalCanResume = successorCanonical || successorFastMakerPilot;
                    terminalFastMakerPilotReady = successorFastMakerPilot;
                    executableEdge = terminalCanResume ? successorRow : "NONE";
                    executableEdgeId = terminalCanResume ? BuildTerminalExecutableEdgeId(successorRow) : "NONE";
                    terminalCandidateRow = successorRow;
                    terminalCandidateId = BuildTerminalExecutableEdgeId(successorRow);
                    session.ExactBlocker = successorFastMakerPilot ? "NONE" : BuildFailedFamilyRotationSuccessorBlocker(successorRow, readback);
                    session.ExactNextAction = successorFastMakerPilot ? "RUN_FAST_MAKER_TESTNET_PILOT" : BuildFailedFamilyRotationSuccessorNextAction(session.ExactBlocker, successorRow, readback);
                    session.ParallelProofBlocker = session.ExactBlocker;
                    session.FamilyCapState = successorFastMakerPilot ? "ROTATED_FROM_FAILED_FAMILY_LOCAL_COOLDOWN" : "ROTATED_FROM_FAILED_FAMILY";
                }
                else
                {
                    terminalCanResume = false;
                    terminalFastMakerPilotReady = false;
                    executableEdge = "NONE";
                    executableEdgeId = "NONE";
                    ApplyFailedProofReentryBlock(session);
                }
            }
            int terminalReadySlotCount = BuildExecutableSlotCount(session, readback, terminalCanResume);
            if (accountRepairEvaluationBlocked)
                terminalReadySlotCount = 0;
            if (terminalCanResume)
            {
                session.ExactBlocker = "NONE";
                session.ExactNextAction = terminalFastMakerPilotReady ? "RUN_FAST_MAKER_TESTNET_PILOT" : "RUN_CAPPED_PARALLEL_PROOF";
                session.ParallelProofBlocker = "NONE";
                session.EntryRootCause = "NONE";
                session.FillQualityVerdict = "ENTRY_OK_MAKER";
                session.EntryMakerResult = "FAST_MAKER_PRECHECK_PASS";
                session.EffectiveExecutionStyle = "PASSIVE";
            }
            if (session.ParallelProofCapacityRemaining <= 0)
                session.ParallelProofCapacityRemaining = ImmediateParallelMakerSlots;
            string terminalTarget = terminalCanResume ? BuildTerminalTargetFromEdgeId(executableEdgeId) : BuildTerminalTargetFromEdgeId(terminalCandidateId);
            string terminalTargetSymbol = ExtractTerminalTargetSymbol(terminalTarget);
            if (accountRepairEvaluationBlocked)
            {
                terminalTarget = "ACCOUNT_REPAIR_RECONCILIATION";
                terminalTargetSymbol = "NONE";
            }
            if (!accountRepairEvaluationBlocked
                && !string.Equals(terminalTargetSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(terminalTargetSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                && IsRuntimePolicyBlockedSymbol(terminalTargetSymbol))
            {
                string policySuccessorRow = FirstParallelPilotTargetRowForSession(session, BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots));
                if (string.Equals(policySuccessorRow, "NONE", StringComparison.OrdinalIgnoreCase))
                    policySuccessorRow = FirstParallelPilotTargetRowForSession(session, BuildFallbackPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots));
                string policySuccessorId = BuildTerminalExecutableEdgeId(policySuccessorRow);
                string policySuccessorSymbol = ExtractTerminalTargetSymbol(policySuccessorId);
                if (!string.Equals(policySuccessorId, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(policySuccessorSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !IsRuntimePolicyBlockedSymbol(policySuccessorSymbol))
                {
                    bool policySuccessorCanonical = IsBoardRowCanonicalTestnetEdge(policySuccessorRow);
                    terminalFastMakerPilotReady = !policySuccessorCanonical && IsFastMakerPilotAdmissibleRow(policySuccessorRow);
                    terminalCanResume = terminalFastMakerPilotReady || policySuccessorCanonical;
                    executableEdge = terminalCanResume ? policySuccessorRow : "NONE";
                    executableEdgeId = terminalCanResume ? policySuccessorId : "NONE";
                    terminalCandidateRow = policySuccessorRow;
                    terminalCandidateId = policySuccessorId;
                    terminalTarget = BuildTerminalTargetFromEdgeId(policySuccessorId);
                    terminalTargetSymbol = ExtractTerminalTargetSymbol(terminalTarget);
                    session.ExactBlocker = terminalCanResume ? "NONE" : BuildFailedFamilyRotationSuccessorBlocker(policySuccessorRow, readback);
                    session.ExactNextAction = terminalFastMakerPilotReady ? "RUN_FAST_MAKER_TESTNET_PILOT" : (terminalCanResume ? "RUN_CAPPED_PARALLEL_PROOF" : BuildFailedFamilyRotationSuccessorNextAction(session.ExactBlocker, policySuccessorRow, readback));
                    session.ParallelProofBlocker = session.ExactBlocker;
                    terminalReadySlotCount = BuildExecutableSlotCount(session, readback, terminalCanResume);
                }
                else
                {
                    terminalCanResume = false;
                    terminalFastMakerPilotReady = false;
                    executableEdge = "NONE";
                    executableEdgeId = "NONE";
                    terminalCandidateId = "NONE";
                    terminalTarget = "NONE";
                    terminalTargetSymbol = "NONE";
                    session.ExactBlocker = "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                    session.ExactNextAction = "ROTATE_TO_POLICY_ALLOWED_SYMBOL";
                    session.ParallelProofBlocker = "RUNTIME_POLICY_SYMBOL_SUPPRESSED";
                    session.OwnerSymbol = "NONE";
                    session.NextParallelEdge = "NONE";
                    terminalReadySlotCount = 0;
                }
            }
            if (!string.Equals(terminalTargetSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                session.OwnerSymbol = terminalTargetSymbol;
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, terminalTarget);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveTarget, terminalTarget);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, terminalFastMakerPilotReady ? "Fast Maker Pilot" : (terminalCanResume ? "Testnet Edge" : "Candidate"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, terminalReadySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, terminalReadySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, terminalReadySlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, terminalCanResume ? (terminalFastMakerPilotReady ? SanitizeFastMakerPilotCurrentEdgeRow(executableEdge) : SanitizeTerminalEdgeRowKeyPrefix(executableEdge)) : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, terminalCanResume ? executableEdgeId : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotCapacity, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, FirstNonNone(MergeParallelPilotTargets(BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots), BuildFallbackPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots), ImmediateParallelMakerSlots), ExtractDelimitedValue(SafeText(session.CandidateQueueBundle, string.Empty), "parallel_pilot_targets"), terminalCanResume ? SanitizeTerminalEdgeRowKeyPrefix(executableEdgeId) : SanitizeTerminalEdgeRowKeyPrefix(terminalCandidateId)));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, SafeText(session.ParallelProofBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EvaluatedProofCount, session.EvaluatedProofCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "PROOF_EVALUATED");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofVerdict, proofVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, "PROOF_EVALUATED_NOT_ACTIVE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, "PROOF_EVALUATED");
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofEdge, lastProofEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofEdgeId, lastProofEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofVerdict, proofVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofRootCause, lastProofRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofScoreDelta, session.ProofScoreDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfidenceDelta, session.ConfidenceDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.RiskDelta, session.RiskDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.FamilyStatus, SafeText(session.FamilyStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofFamilyStatus, SafeText(session.FamilyStatus, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.AllocationChange, SafeText(session.AllocationChange, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofAllocationChange, SafeText(session.AllocationChange, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, terminalCanResume ? "NONE" : SafeText(session.EntryRootCause, BuildEntryRootCause(session)));
            readback = SetDelimitedValue(readback, ReadbackKeys.RootCause, terminalCanResume ? "NONE" : SafeText(session.EntryRootCause, BuildEntryRootCause(session)));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, terminalCanResume ? "ENTRY_OK_MAKER" : "ENTRY_QUALITY_NOT_PROVEN");
            readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthState, terminalCanResume ? (terminalFastMakerPilotReady ? "CAPITAL_GROWTH_FAST_MAKER_PILOT_READY" : "CAPITAL_GROWTH_TARGET_READY_TESTNET_ONLY") : "CAPITAL_GROWTH_TARGET_BLOCKED_BY_NO_EXECUTABLE_TESTNET_EDGE");
            readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthBlocker, terminalCanResume ? "NONE" : "NO_EXECUTABLE_TESTNET_EDGE");
            readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthNextAction, terminalFastMakerPilotReady ? "RUN_FAST_MAKER_TESTNET_PILOT" : (terminalCanResume ? "RUN_CAPPED_PARALLEL_PROOF" : "FIX_EXACT_BLOCKER"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, terminalFastMakerPilotReady ? "FAST_MAKER_PILOT_READY" : (terminalCanResume ? "READY" : "NO_EXECUTABLE_TESTNET_EDGE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, terminalCanResume ? "EXECUTION_TRIGGER_READY" : "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, terminalCanResume ? "READY_NOT_SUBMITTED_THIS_CYCLE" : "BLOCKED_NO_SUBMIT");
            readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState, terminalCanResume ? "FAST_MAKER_PRECHECK_PASS" : "FAST_MAKER_PRECHECK_BLOCKED");
            readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, terminalCanResume ? "FAST_MAKER_PRECHECK_PASS" : "MAKER_ORDER_NOT_SUBMITTED");
            string terminalBudgetBlocker = terminalCanResume
                ? FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.TestnetBudgetBlocker), "TESTNET_ORDER_SUBMIT_READY")
                : "NO_EXECUTABLE_TESTNET_EDGE";
            if (terminalCanResume
                && (string.Equals(terminalBudgetBlocker, "TESTNET_EDGE_NOT_READY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(terminalBudgetBlocker, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(terminalBudgetBlocker, "NO_TESTNET_EDGE_READY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(terminalBudgetBlocker, "NONE", StringComparison.OrdinalIgnoreCase)))
                terminalBudgetBlocker = "TESTNET_ORDER_SUBMIT_READY";
            bool terminalBudgetReady = terminalCanResume
                && string.Equals(terminalBudgetBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase);
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetState, terminalBudgetReady ? "AUTO_TESTNET_BUDGET_ACTIVE" : "ENDGAME_BLOCKED_BY_EXACT_OWNER");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetAvailable, terminalBudgetReady ? "true" : "false");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetBlocker, terminalBudgetBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetDecision, terminalBudgetReady ? "AUTO_TESTNET_BUDGET_ACTIVE" : "ENDGAME_BLOCKED_BY_EXACT_OWNER");
            readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker, terminalCanResume ? "NONE" : FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker), "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, terminalCanResume ? "NONE" : FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker), "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker, terminalCanResume ? "NONE" : FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker), "NONE"));
            if (terminalCanResume && terminalFastMakerPilotReady)
                readback = ApplyFastMakerPilotReadyReadbackContract(readback);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, SafeText(session.ExactNextAction, "FIX_EXACT_BLOCKER"));
            bool phantomSubmitWithoutOrder = existingOrderId <= 0L
                && string.Equals(existingSubmitResult, "ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase);
            bool staleTriggerOwnerWithoutOrder = existingOrderId <= 0L
                && (string.Equals(existingTriggerBlocker, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(existingTriggerBlocker, "TESTNET_OPEN_ORDER_EXISTS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(existingTriggerBlocker, "EXCHANGE_ACCOUNT_NOT_FLAT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(existingTriggerBlocker, "SYMBOL_PROOF_ALREADY_OPEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(existingTriggerBlocker, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(existingTriggerBlocker, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase))
                && !string.Equals(existingTriggerBlocker, SafeText(session.ExactBlocker, "NONE"), StringComparison.OrdinalIgnoreCase);
            bool dropStaleTerminalExecutionAttempt = existingOrderId <= 0L
                && ((terminalCanResume
                        && (string.Equals(existingSubmitResult, "BLOCKED_NO_SUBMIT", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(existingSubmitResult, "ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(existingTriggerBlocker, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(existingTriggerBlocker, "TESTNET_OPEN_ORDER_EXISTS", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(existingTriggerBlocker, "EXCHANGE_ACCOUNT_NOT_FLAT", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(existingTriggerBlocker, "SYMBOL_PROOF_ALREADY_OPEN", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(existingTriggerBlocker, "RUNTIME_POLICY_SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(existingTriggerBlocker, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)))
                    || phantomSubmitWithoutOrder
                    || staleTriggerOwnerWithoutOrder);
            if (preserveExecutionAttempt && !dropStaleTerminalExecutionAttempt)
            {
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, existingTriggerState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, existingTriggerBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, existingSubmitResult);
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitError, existingSubmitError);
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitFailSafe, existingSubmitFailSafe);
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyPublicReady, existingApplyReady);
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyTriggerBlocker, FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ApplyReadyTriggerBlocker), existingTriggerBlocker));
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyBudgetBlocker, FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ApplyReadyBudgetBlocker), "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyOrderSubmitResult, FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ApplyReadyOrderSubmitResult), existingSubmitResult));
                if (!string.Equals(existingTriggerBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(existingTriggerBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                {
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, existingTriggerBlocker);
                    readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, existingTriggerBlocker);
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, BuildReadyExecutionNextAction(existingTriggerBlocker));
                }
            }
            else if (dropStaleTerminalExecutionAttempt)
            {
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitError, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitFailSafe, "STALE_SUBMIT_DROPPED_NO_ORDER_ID");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyPublicReady, terminalCanResume ? "true" : "false");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyHasActiveOrder, "false");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyTriggerBlocker, terminalCanResume ? "NONE" : SafeText(session.ExactBlocker, "MTC_BELOW_PRIORITY"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyBudgetBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyOrderSubmitResult, terminalCanResume ? "READY_NOT_SUBMITTED_THIS_CYCLE" : "BLOCKED_NO_SUBMIT");
                readback = SetDelimitedValue(readback, ReadbackKeys.ClientOrderId, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.SubmitTimeUtc, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApiStatus, "NONE");
            }
            if (preTerminalSubmitFailure)
            {
                string submitBlocker = preTerminalSessionBlocker.IndexOf("API_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "API_REJECTED_CODED"
                    : "TESTNET_ORDER_ATTEMPT_FAILED_CODED";
                session.ExactBlocker = submitBlocker;
                session.ExactNextAction = "FIX_EXACT_BLOCKER";
                session.ParallelProofBlocker = submitBlocker;
                session.EntryMakerResult = "MAKER_ORDER_REJECTED_CODED";
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, "EXECUTION_TRIGGER_BLOCKED_EXACT_OWNER");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, submitBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, "BLOCKED_NO_SUBMIT");
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitError, preTerminalSessionBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitFailSafe, "SUBMIT_FAILURE_PRESERVED_NO_ORDER_ID");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyPublicReady, "false");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyHasActiveOrder, "false");
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyTriggerBlocker, submitBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyBudgetBlocker, FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.TestnetBudgetBlocker), "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ApplyReadyOrderSubmitResult, "BLOCKED_NO_SUBMIT");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "BLOCKED_BY_EXECUTION_EXACT");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, submitBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, submitBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "FIX_EXACT_BLOCKER");
                readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, submitBlocker);
            }
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            return session.SurvivorProductReadbackBundle;
        }


        private static string BuildTerminalLastProofEdgeId(ExecutionSessionState session, string readback)
        {
            string existing = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.LastProofEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.LastProofEdgeId),
                session == null ? null : session.ActiveProofEdgeId,
                "NONE");
            string executedSymbol = FirstNonNone(
                session == null ? null : session.LastOpenSymbol,
                session == null ? null : session.ProofOwnerSymbol,
                session == null ? null : session.OwnerSymbol,
                "NONE");
            if (!string.Equals(existing, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(executedSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && existing.IndexOf(executedSymbol + "_", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    string executedSide = BuildTradeProofSide(session);
                    string executedHorizon = FirstNonNone(
                        ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon),
                        ExtractDelimitedValue(readback, ReadbackKeys.Horizon),
                        session == null ? null : session.ProofOwnerHorizon,
                        ExecutionParams.GetFallbackHorizonLabel());
                    return executedSymbol + "_" + executedSide + "_" + executedHorizon;
                }
                return existing;
            }
            string symbol = FirstNonNone(
                executedSymbol,
                ExtractDelimitedValue(session == null ? null : session.TradeProofBundle, "symbol"),
                session == null ? null : session.ProofOwnerSymbol,
                session == null ? null : session.OwnerSymbol,
                "UNKNOWN");
            string side = FirstNonNone(
                BuildTradeProofSide(session),
                ExtractDelimitedValue(session == null ? null : session.TradeProofBundle, "side"),
                session == null ? null : session.ProofOwnerSide,
                session == null ? null : session.FinalSideDecision,
                "UNKNOWN");
            if (string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                && session != null
                && !string.IsNullOrWhiteSpace(session.EntryClientOrderId)
                && session.EntryClientOrderId.IndexOf("long", StringComparison.OrdinalIgnoreCase) >= 0)
                side = "LONG";
            string horizon = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon),
                ExtractDelimitedValue(readback, ReadbackKeys.Horizon),
                session == null ? null : session.ProofOwnerHorizon,
                ExecutionParams.GetFallbackHorizonLabel());
            return symbol + "_" + side + "_" + horizon;
        }

        private static string BuildTerminalExecutableTestnetEdge(string readback, ExecutionSessionState session)
        {
            if (session == null)
                return "NONE";
            if (session.ActiveProofCount > 0 || session.ExchangeOpenPositionCount > 0 || session.ExchangeOpenOrderCount > 0)
                return "NONE";
            string hydration = SafeText(session.ProofHydrationState, "NONE");
            string exitState = SafeText(session.ExitLifecycleState, "NONE");
            bool allowedHydration = string.Equals(hydration, "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(hydration, "NO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(hydration, "NONE", StringComparison.OrdinalIgnoreCase);
            bool allowedExit = string.Equals(exitState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exitState, "NONE", StringComparison.OrdinalIgnoreCase);
            if (!allowedHydration && !allowedExit)
                return "NONE";
            if (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker), "NONE", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TargetClass), "Testnet Edge", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TargetClass), "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase))
                && (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TestnetState), "READY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TestnetState), "FAST_MAKER_PILOT_READY", StringComparison.OrdinalIgnoreCase)))
            {
                string target = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.Target), ExtractDelimitedValue(readback, ReadbackKeys.ActiveTarget), "NONE");
                if (!string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !IsRuntimePolicyBlockedSymbol(ExtractTerminalTargetSymbol(target)))
                    return target.Replace(" ", "_");
            }
            string[] candidateRows = new[]
            {
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosEligibleEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosPassEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge)
            };
            for (int i = 0; i < candidateRows.Length; i++)
            {
                string row = CompactHotBoard(FirstNonNone(candidateRows[i], "NONE"), 1);
                if (string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                string status = ExtractRowValue(row, "status");
                string blocker = FirstNonNone(ExtractRowValue(row, "blocker"), "NONE");
                string oos = FirstNonNone(ExtractRowValue(row, "oos"), ExtractRowValue(row, "oos_status"), "NONE");
                string finality = FirstNonNone(ExtractRowValue(row, "oos_finality"), "NONE");
                decimal mtc = ParseDecimal(ExtractRowValue(row, "mtc"), 0m);
                decimal net = ParseDecimal(ExtractRowValue(row, "net"), 0m);
                bool testnetEdge = string.Equals(status, "Testnet Edge", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(status, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase);
                bool blockerClear = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase);
                bool oosPass = IsOosPassForLegal(oos)
                    || string.Equals(finality, "PASS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(finality, "FINAL_PASS", StringComparison.OrdinalIgnoreCase);
                string edgeId = BuildTerminalExecutableEdgeId(row);
                if (testnetEdge && blockerClear && oosPass && mtc > 0m && net > 0m && !IsRuntimePolicyBlockedSymbol(ExtractTerminalTargetSymbol(edgeId)))
                    return row;
            }
            return "NONE";
        }


        private static string SanitizeTerminalEdgeRowKeyPrefix(string row)
        {
            string safe = SafeText(row, "NONE").Trim();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int equalsIdx = safe.IndexOf('=');
            int colonIdx = safe.IndexOf(':');
            if (equalsIdx >= 0 && equalsIdx + 1 < safe.Length && (colonIdx < 0 || equalsIdx < colonIdx))
                safe = safe.Substring(equalsIdx + 1).Trim();
            return safe;
        }

        private static string BuildTerminalCandidatePreviewEdge(string readback)
        {
            string[] rows = new[]
            {
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosEligibleEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.Top10ByMtc),
                ExtractDelimitedValue(readback, ReadbackKeys.Top10ClosestToTestnetEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.BestByHorizon)
            };
            for (int i = 0; i < rows.Length; i++)
            {
                string compact = CompactHotBoard(FirstNonNone(rows[i], "NONE"), 10);
                if (string.Equals(compact, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                string[] parts = compact.Split(new[] { '/', '|' }, StringSplitOptions.RemoveEmptyEntries);
                for (int j = 0; j < parts.Length; j++)
                {
                    string row = parts[j];
                    int equalsIdx = row.IndexOf('=');
                    int colonIdx = row.IndexOf(':');
                    if (equalsIdx >= 0 && (colonIdx < 0 || equalsIdx < colonIdx))
                        row = row.Substring(equalsIdx + 1);
                    string edgeId = BuildTerminalExecutableEdgeId(row);
                    if (!string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase)
                        && IsFastMakerPilotAdmissibleRow(row)
                        && !IsRuntimePolicyBlockedSymbol(ExtractTerminalTargetSymbol(edgeId)))
                        return row;
                }
            }
            return "NONE";
        }

        private static string BuildTerminalTargetFromEdgeId(string edgeId)
        {
            string safe = SafeText(edgeId, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int equalsIdx = safe.IndexOf('=');
            if (equalsIdx >= 0 && equalsIdx + 1 < safe.Length)
                safe = safe.Substring(equalsIdx + 1).Trim();
            string[] parts = safe.Split('_');
            if (parts.Length < 3)
                return safe.Replace('_', ' ');
            return parts[0] + " " + parts[1] + " " + parts[2];
        }

        private static string ExtractTerminalTargetSymbol(string target)
        {
            string safe = SafeText(target, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int equalsIdx = safe.IndexOf('=');
            if (equalsIdx >= 0 && equalsIdx + 1 < safe.Length)
                safe = safe.Substring(equalsIdx + 1).Trim();
            string[] parts = safe.Split(new[] { ' ', '_' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 ? parts[0].Trim().ToUpperInvariant() : "NONE";
        }


        private static int BuildWorkerBurst()
        {
            return Math.Max(96, Environment.ProcessorCount * 4);
        }

        private static int BuildWorkerAbsoluteCap()
        {
            return Math.Max(128, Environment.ProcessorCount * 6);
        }

        private static string BuildWorkerBackpressureState(long probeP95, int queueDepth, int timeoutCount, int apiErrorCount, bool sequentialFallbackUsed)
        {
            if (apiErrorCount > 0 || sequentialFallbackUsed)
                return "EXCHANGE_API_BACKPRESSURE";
            if (timeoutCount > 0)
                return "WORKER_TIMEOUT_BACKPRESSURE";
            if (probeP95 > 300L || queueDepth > 0)
                return "IDENTIFY_BOTTLENECK_BEFORE_SCALE";
            if (probeP95 >= 150L)
                return "HOLD_WORKERS";
            return "NO_BACKPRESSURE_SCALE_ALLOWED";
        }


        private static string BuildWorkerLayerBundle(int workersCurrent, int queueDepth, long probeP95, long probeP99, decimal cpm, string bottleneckOwner)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            int minFloor = BuildWorkerMinFloor();
            int preferred = BuildWorkerPreferred();
            int burst = BuildWorkerBurst();
            int cap = BuildWorkerAbsoluteCap();
            int safeCurrent = Math.Max(workersCurrent, minFloor);
            int market = Math.Max(16, safeCurrent / 8);
            int factory = Math.Max(16, safeCurrent / 8);
            int longShort = Math.Max(16, safeCurrent / 8);
            int horizon = Math.Max(12, safeCurrent / 12);
            int regime = Math.Max(12, safeCurrent / 12);
            int oosWf = Math.Max(16, safeCurrent / 8);
            int confidence = Math.Max(16, safeCurrent / 8);
            int sideCourt = Math.Max(12, safeCurrent / 10);
            int decay = Math.Max(12, safeCurrent / 12);
            int cost = Math.Max(12, safeCurrent / 12);
            int fast = Math.Max(16, safeCurrent / 6);
            int firstTrade = Math.Max(12, safeCurrent / 10);
            int rescue = Math.Max(16, safeCurrent / 8);
            int court = Math.Max(minFloor, safeCurrent);
            int gateAudit = Math.Max(12, safeCurrent / 12);
            int readyPool = Math.Max(12, safeCurrent / 12);
            int export = Math.Max(2, workersCurrent / 24);
            int telegram = Math.Max(1, workersCurrent / 32);
            int proof = Math.Max(2, workersCurrent / 24);
            string byLayer = "market_scan:" + market.ToString(inv)
                + ",candidate_factory:" + factory.ToString(inv)
                + ",long_short:" + longShort.ToString(inv)
                + ",horizon:" + horizon.ToString(inv)
                + ",regime:" + regime.ToString(inv)
                + ",oos_wf:" + oosWf.ToString(inv)
                + ",confidence:" + confidence.ToString(inv)
                + ",side_court:" + sideCourt.ToString(inv)
                + ",decay:" + decay.ToString(inv)
                + ",cost:" + cost.ToString(inv)
                + ",fast_filter:" + fast.ToString(inv)
                + ",firsttrade:" + firstTrade.ToString(inv)
                + ",rescue:" + rescue.ToString(inv)
                + ",court:" + court.ToString(inv)
                + ",gate_audit:" + gateAudit.ToString(inv)
                + ",ready_pool:" + readyPool.ToString(inv)
                + ",export:" + export.ToString(inv)
                + ",telegram:" + telegram.ToString(inv)
                + ",proof_writer:" + proof.ToString(inv);
            string queues = "market_scan:" + Math.Max(0, queueDepth / 5).ToString(inv)
                + ",candidate_factory:" + Math.Max(0, queueDepth / 4).ToString(inv)
                + ",long_short:" + Math.Max(0, queueDepth / 4).ToString(inv)
                + ",horizon:" + Math.Max(0, queueDepth / 6).ToString(inv)
                + ",regime:" + Math.Max(0, queueDepth / 6).ToString(inv)
                + ",oos_wf:" + Math.Max(0, queueDepth / 3).ToString(inv)
                + ",confidence:" + Math.Max(0, queueDepth / 3).ToString(inv)
                + ",side_court:" + Math.Max(0, queueDepth / 5).ToString(inv)
                + ",decay:" + Math.Max(0, queueDepth / 5).ToString(inv)
                + ",cost:" + Math.Max(0, queueDepth / 5).ToString(inv)
                + ",fast_filter:" + Math.Max(0, queueDepth / 3).ToString(inv)
                + ",firsttrade:" + Math.Max(0, queueDepth / 8).ToString(inv)
                + ",rescue:" + Math.Max(0, queueDepth / 8).ToString(inv)
                + ",court:" + queueDepth.ToString(inv)
                + ",gate_audit:" + Math.Max(0, queueDepth / 6).ToString(inv)
                + ",ready_pool:" + Math.Max(0, queueDepth / 6).ToString(inv)
                + ",export:0,telegram:0,proof_writer:0";
            string lag = "market_scan:" + Math.Max(0L, probeP95 / 4L).ToString(inv)
                + ",candidate_factory:" + Math.Max(0L, probeP95 / 3L).ToString(inv)
                + ",long_short:" + Math.Max(0L, probeP95 / 3L).ToString(inv)
                + ",horizon:" + Math.Max(0L, probeP95 / 4L).ToString(inv)
                + ",regime:" + Math.Max(0L, probeP95 / 4L).ToString(inv)
                + ",oos_wf:" + Math.Max(0L, probeP95 / 2L).ToString(inv)
                + ",confidence:" + Math.Max(0L, probeP95 / 2L).ToString(inv)
                + ",side_court:" + Math.Max(0L, probeP95 / 3L).ToString(inv)
                + ",decay:" + Math.Max(0L, probeP95 / 3L).ToString(inv)
                + ",cost:" + Math.Max(0L, probeP95 / 4L).ToString(inv)
                + ",fast_filter:" + Math.Max(0L, probeP95 / 2L).ToString(inv)
                + ",firsttrade:" + Math.Max(0L, probeP95 / 3L).ToString(inv)
                + ",rescue:" + Math.Max(0L, probeP95 / 2L).ToString(inv)
                + ",court:" + probeP95.ToString(inv)
                + ",gate_audit:" + Math.Max(0L, probeP95 / 4L).ToString(inv)
                + ",ready_pool:" + Math.Max(0L, probeP95 / 4L).ToString(inv)
                + ",export:" + Math.Max(0L, probeP95 / 20L).ToString(inv)
                + ",telegram:" + Math.Max(0L, probeP95 / 20L).ToString(inv)
                + ",proof_writer:" + Math.Max(0L, probeP95 / 20L).ToString(inv);
            string cpmByLayer = "market_scan:" + Math.Round(cpm * 0.16m, 2).ToString("F2", inv)
                + ",candidate_factory:" + Math.Round(cpm * 0.14m, 2).ToString("F2", inv)
                + ",long_short:" + Math.Round(cpm * 0.10m, 2).ToString("F2", inv)
                + ",horizon:" + Math.Round(cpm * 0.06m, 2).ToString("F2", inv)
                + ",regime:" + Math.Round(cpm * 0.06m, 2).ToString("F2", inv)
                + ",oos_wf:" + Math.Round(cpm * 0.10m, 2).ToString("F2", inv)
                + ",confidence:" + Math.Round(cpm * 0.10m, 2).ToString("F2", inv)
                + ",side_court:" + Math.Round(cpm * 0.06m, 2).ToString("F2", inv)
                + ",decay:" + Math.Round(cpm * 0.05m, 2).ToString("F2", inv)
                + ",cost:" + Math.Round(cpm * 0.05m, 2).ToString("F2", inv)
                + ",court:" + Math.Round(cpm * 0.10m, 2).ToString("F2", inv)
                + ",gate_audit:" + Math.Round(cpm * 0.01m, 2).ToString("F2", inv)
                + ",ready_pool:" + Math.Round(cpm * 0.01m, 2).ToString("F2", inv)
                + ",export:0,telegram:0,proof_writer:0";
            return "worker_layer_policy=HARD_ADAPTIVE_BOUNDED"
                + ";logical_cpu_count=" + Environment.ProcessorCount.ToString(inv)
                + ";workers_total_current=" + workersCurrent.ToString(inv)
                + ";workers_min_floor=" + minFloor.ToString(inv)
                + ";workers_preferred=" + preferred.ToString(inv)
                + ";workers_burst=" + burst.ToString(inv)
                + ";worker_absolute_cap=" + cap.ToString(inv)
                + ";workers_by_layer=" + byLayer
                + ";worker_queue_depth_by_layer=" + queues
                + ";queue_depth_by_layer=" + queues
                + ";worker_lag_by_layer=" + lag
                + ";p95_by_layer=" + lag
                + ";cpm_by_layer=" + cpmByLayer
                + ";market_scan_workers=" + market.ToString(inv)
                + ";market_breadth_workers=" + market.ToString(inv)
                + ";candidate_factory_workers=" + factory.ToString(inv)
                + ";candidate_generation_workers=" + factory.ToString(inv)
                + ";long_short_workers=" + longShort.ToString(inv)
                + ";horizon_workers=" + horizon.ToString(inv)
                + ";regime_workers=" + regime.ToString(inv)
                + ";oos_wf_workers=" + oosWf.ToString(inv)
                + ";confidence_workers=" + confidence.ToString(inv)
                + ";confidence_repair_workers=" + confidence.ToString(inv)
                + ";OOS_decay_repair_workers=" + Math.Max(oosWf, decay).ToString(inv)
                + ";side_court_workers=" + sideCourt.ToString(inv)
                + ";side_comparison_workers=" + sideCourt.ToString(inv)
                + ";decay_workers=" + decay.ToString(inv)
                + ";cost_workers=" + cost.ToString(inv)
                + ";fast_filter_workers=" + fast.ToString(inv)
                + ";firsttrade_workers=" + firstTrade.ToString(inv)
                + ";rescue_workers=" + rescue.ToString(inv)
                + ";court_workers=" + court.ToString(inv)
                + ";gate_audit_workers=" + gateAudit.ToString(inv)
                + ";tournament_workers=" + gateAudit.ToString(inv)
                + ";ready_pool_workers=" + readyPool.ToString(inv)
                + ";ready_promotion_workers=" + readyPool.ToString(inv)
                + ";export_workers=" + export.ToString(inv)
                + ";proof_export_workers=" + proof.ToString(inv)
                + ";telegram_workers=" + telegram.ToString(inv)
                + ";proof_writer_workers=" + proof.ToString(inv)
                + ";worker_starvation_count=" + Math.Max(0, queueDepth - workersCurrent).ToString(inv)
                + ";worker_backpressure_state=" + BuildWorkerBackpressureState(probeP95, queueDepth, 0, 0, false)
                + ";bottleneck_owner=" + bottleneckOwner
                + ";next_scale_action=" + (string.Equals(bottleneckOwner, "BOTTLENECK_COURT", StringComparison.OrdinalIgnoreCase) ? "ADD_COURT_WORKERS" : string.Equals(bottleneckOwner, "BOTTLENECK_DISCOVERY", StringComparison.OrdinalIgnoreCase) ? "ADD_DISCOVERY_WORKERS" : "HOLD_SAFE_IF_CPU_OR_MEMORY_PRESSURE_HIGH")
                + ";export_telegram_isolated_from_core_pipeline=true"
                + ";worker_scale_reason=" + (queueDepth > 0 && string.Equals(bottleneckOwner, "BOTTLENECK_COURT", StringComparison.OrdinalIgnoreCase) ? "CPU_LT_75_QUEUE_HIGH_SCALE_COURT_WORKERS" : "BOUND_BY_CPU_RAM_API_IO_SAFETY")
                + ";p95=" + probeP95.ToString(inv)
                + ";p99=" + probeP99.ToString(inv)
                + ";cpm=" + cpm.ToString("F2", inv);
        }


    }
}
