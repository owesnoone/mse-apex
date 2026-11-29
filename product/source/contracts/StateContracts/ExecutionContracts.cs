using System;
using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class ExecutionTruthDto
    {
        public string TruthState { get; set; }
        public string PublicBlocker { get; set; }
        public string PublicNextAction { get; set; }
        public EdgeCandidateDto ActiveCandidate { get; set; }
        public NoEdgeExplainerDto NoEdgeExplainer { get; set; }
        public OrderDto ActiveOrder { get; set; }
        public ProofDto Proof { get; set; }
        public MainnetStateDto MainnetState { get; set; }
        public PriceFeedDto PriceFeed { get; set; }
        public SizingDto Sizing { get; set; }
        public RiskDto Risk { get; set; }
        public LeverageDto Leverage { get; set; }
        public SchedulerStateDto Scheduler { get; set; }
        public CleanupStatusDto CleanupStatus { get; set; }
        public MultiEdgePoolDto MultiEdgePool { get; set; }
        public LastProofEdgeDto LastProofEdge { get; set; }
        public ExchangeAccountTruthDto ExchangeAccountTruth { get; set; }
        public MainnetAutonomyPolicyDto MainnetAutonomyPolicy { get; set; }
        public PermanentAutonomyDto PermanentAutonomy { get; set; }
        public CapitalGrowthGovernorDto CapitalGrowthGovernor { get; set; }
        public SelfRun24hDto SelfRun24h { get; set; }
    }

    public sealed class CapitalGrowthGovernorDto
    {
        public string State { get; set; }
        public decimal WeeklyTargetPct { get; set; }
        public decimal DailyTargetPct { get; set; }
        public decimal MonthlyProjectedPct { get; set; }
        public string FeeModelVersion { get; set; }
        public string FeeSource { get; set; }
        public decimal BnbFeeDiscountPct { get; set; }
        public string AnalysisMarket { get; set; }
        public string ExecutionMarket { get; set; }
        public string CurrentBlocker { get; set; }
        public string NextAction { get; set; }
        public string RequiredState { get; set; }
        public string MainnetSwitchVerdict { get; set; }
        public string GrowthBlocker { get; set; }
        public string GrowthNextAction { get; set; }
        public string Candidate { get; set; }
        public decimal CandidateMoveToCostRatio { get; set; }
        public decimal CandidateMoveToCostRequired { get; set; }
        public decimal CandidateWeeklyGrowthPct { get; set; }
        public decimal WeeklyTargetGapPct { get; set; }
        public string BestFeeRoute { get; set; }
        public string BestFeeRouteSymbol { get; set; }
        public string BestFeeRouteStyle { get; set; }
        public decimal BestFeeRouteRoundTripFeeBps { get; set; }
        public decimal NativeTakerRoundTripFeeBps { get; set; }
        public decimal FeeRouteSavingsBps { get; set; }
        public string FeeRouteProjectionState { get; set; }
        public string FeeRouteBlocker { get; set; }
        public string ExecutionPolicy { get; set; }
        public string QuoteRouteUniverse { get; set; }
        public string BestExecutionRoute { get; set; }
        public string BestExecutionSymbol { get; set; }
        public string BestExecutionQuote { get; set; }
        public string BestExecutionOrderStyle { get; set; }
        public decimal MakerExpectedNet { get; set; }
        public decimal TakerExpectedNet { get; set; }
        public string MakerFillProbability { get; set; }
        public string MakerRouteProofState { get; set; }
        public int MakerRouteObservedSamples { get; set; }
        public int MakerRouteRequiredSamples { get; set; }
        public string MakerRouteProofBlocker { get; set; }
        public string MakerRouteNextAction { get; set; }
        public string TakerFallbackAllowed { get; set; }
        public string TakerFallbackReason { get; set; }
        public string RouteSelectionState { get; set; }
        public string RouteSelectionAction { get; set; }
        public string RouteSelectionBlocker { get; set; }
    }

    public sealed class ExchangeAccountTruthDto
    {
        public int OpenPositionCount { get; set; }
        public string OpenPositionsSummary { get; set; }
        public string PositionReconciliationState { get; set; }
        public string HistoryHydrationState { get; set; }
        public string HistoryLookbackUtc { get; set; }
        public string HistoryBlocker { get; set; }
        public string OpenOrderSummary { get; set; }
        public int OpenOrderCount { get; set; }
    }

    public sealed class PermanentAutonomyDto
    {
        public string State { get; set; }
        public string Blocker { get; set; }
        public string NextAction { get; set; }
        public string LastHealthyAtUtc { get; set; }
        public string RecoveryOwner { get; set; }
        public string SafetySummary { get; set; }
    }

    public sealed class SelfRun24hDto
    {
        public string State { get; set; }
        public string Blocker { get; set; }
        public string NextAction { get; set; }
        public string StartedAtUtc { get; set; }
        public string LastHealthyAtUtc { get; set; }
    }

    public sealed class MultiEdgePoolDto
    {
        public string State { get; set; }
        public int CandidateCount { get; set; }

        public string BestEdgeId { get; set; }
        public string BestEdgeSummary { get; set; }
        public string TopCandidates { get; set; }

        public string TopOosEligibleEdge { get; set; }
        public string TopOosPassEdge { get; set; }
        public string BestLong { get; set; }
        public string BestShort { get; set; }
        public int BlockedByOosCount { get; set; }
        public int BlockedByCostCount { get; set; }
        public int BlockedByExecutionCount { get; set; }
        public int BlockedByDecayCount { get; set; }
        public int BlockedBySizingCount { get; set; }
        public int CooldownFamilyCount { get; set; }
        public int FailedFamilyCount { get; set; }
        public string RotationTarget { get; set; }
        public string DeduplicationVerdict { get; set; }
        public string DiversityVerdict { get; set; }
        public string ExactBlocker { get; set; }
        public string NextAction { get; set; }
        public int ActiveProofCount { get; set; }
        public string ActiveProofEdges { get; set; }
        public string ParallelProofSlots { get; set; }
        public int EvaluatedProofCount { get; set; }
        public int ReadyEdgeCount { get; set; }
        public int EdgeCount { get; set; }
        public string TopEdge { get; set; }

        public int ParallelProofCapacityRemaining { get; set; }
        public string ParallelProofBlocker { get; set; }
        public string NextParallelEdge { get; set; }
        public string CorrelationCapState { get; set; }
        public string FamilyCapState { get; set; }
        public List<EdgeDto> Edges { get; set; }
    }

    public sealed class LastProofEdgeDto
    {
        public string EdgeId { get; set; }
        public string Symbol { get; set; }
        public string Side { get; set; }
        public string Horizon { get; set; }
        public string OrderId { get; set; }
        public string CloseOrderId { get; set; }
        public string ProofVerdict { get; set; }
        public decimal RealizedNet { get; set; }
        public decimal RealizedVsExpected { get; set; }
        public decimal ProofScoreDelta { get; set; }
        public decimal ConfidenceDelta { get; set; }
        public decimal RiskDelta { get; set; }
        public string FamilyStatus { get; set; }
        public string NextFamilyAction { get; set; }
        public string AllocationChange { get; set; }
    }

    public sealed class EdgeDto
    {
        public string EdgeId { get; set; }
        public string Symbol { get; set; }
        public string Side { get; set; }
        public string Horizon { get; set; }
        public string Status { get; set; }
        public string FamilyKey { get; set; }
        public decimal EdgeScore { get; set; }
        public decimal RiskScore { get; set; }
        public decimal ConfidenceScore { get; set; }
        public decimal ProofScore { get; set; }
        public decimal MoveToCostRatio { get; set; }
        public decimal FullyLoadedNet { get; set; }
        public decimal ExpectedDailyGrowth { get; set; }
        public decimal ExpectedWeeklyGrowth { get; set; }
        public decimal ExpectedMonthlyGrowth { get; set; }
        public decimal RecommendedPositionSize { get; set; }
        public decimal RecommendedPositionSizeUsd { get; set; }
        public decimal RecommendedPositionSizeRaw { get; set; }
        public decimal AllocationScore { get; set; }
        public decimal MaxAllowedPositionSize { get; set; }
        public decimal RecommendedLeverage { get; set; }
        public decimal MaxAllowedLeverage { get; set; }
        public decimal LiquidationBuffer { get; set; }
        public decimal StopDistance { get; set; }
        public decimal ExpectedGrowthContribution { get; set; }
        public string ScalePermission { get; set; }
        public string PauseReason { get; set; }
        public bool ExecutionFeasible { get; set; }
        public OosDiagnosticsDto Oos { get; set; }
        public SideCourtDto SideCourt { get; set; }
        public string Blocker { get; set; }
        public string NextAction { get; set; }
        public bool Stale { get; set; }
        public bool Cooldown { get; set; }
    }

    public sealed class EdgeCandidateDto
    {
        public string Symbol { get; set; }
        public string Side { get; set; }
        public string Horizon { get; set; }
        public string PublicClass { get; set; }
        public decimal EdgePowerScore { get; set; }
        public decimal MoveToCostRatio { get; set; }
        public decimal FullyLoadedNet { get; set; }
        public bool ExecutionFeasible { get; set; }
        public string ExecutionFeasibilityBlocker { get; set; }
        public CostDiagnosticsDto Cost { get; set; }
        public OosDiagnosticsDto Oos { get; set; }
        public SideCourtDto SideCourt { get; set; }
    }

    public sealed class SideCourtDto
    {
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
    }

    public sealed class NoEdgeExplainerDto
    {
        public int CandidateCount { get; set; }
        public int BlockedByCost { get; set; }
        public int BlockedByOos { get; set; }
        public int BlockedByDecay { get; set; }
        public int BlockedByExecution { get; set; }
        public int BlockedByThin { get; set; }
        public int BlockedByDataLimited { get; set; }
        public int BlockedBySide { get; set; }
        public int BlockedByInvalidTarget { get; set; }
        public int BlockedByLegacy { get; set; }
        public string BestNearPassCandidate { get; set; }
        public string BestDirectionalCandidate { get; set; }
        public string BestLongCandidate { get; set; }
        public string BestShortCandidate { get; set; }
        public string DirectionalRepairCourt { get; set; }
        public string BestLowCostCandidate { get; set; }
        public string BestRepairAction { get; set; }
        public string NextRotationTarget { get; set; }
    }

    public sealed class CostDiagnosticsDto
    {
        public string FeeModelVersion { get; set; }
        public string FeeSource { get; set; }
        public decimal MakerFeeRate { get; set; }
        public decimal TakerFeeRate { get; set; }
        public decimal RoundTripTakerFeeBps { get; set; }
        public decimal FeeBps { get; set; }
        public decimal SpreadBps { get; set; }
        public decimal SlippageBps { get; set; }
        public decimal FundingBps { get; set; }
        public decimal TotalCostBps { get; set; }
        public decimal ExpectedMoveBps { get; set; }
        public decimal MoveToCostRatio { get; set; }
        public decimal MoveToCostRequired { get; set; }
        public decimal MoveToCostMargin { get; set; }
        public decimal CostPassMargin { get; set; }
        public string MtcTier { get; set; }
        public bool PriorityCandidate { get; set; }
        public bool EliteCandidate { get; set; }
        public string CostBlockerComponent { get; set; }
        public string CostRepairAction { get; set; }
        public bool MakerPossible { get; set; }
        public decimal MakerExpectedNet { get; set; }
        public decimal TakerExpectedNet { get; set; }
        public decimal MakerFillProbability { get; set; }
        public decimal MakerWaitRisk { get; set; }
        public string MakerVsTakerVerdict { get; set; }
        public bool MakerRepairAllowed { get; set; }
        public string MakerRepairBlocker { get; set; }
        public string CurrentHorizon { get; set; }
        public string MutatedHorizon { get; set; }
        public decimal CurrentMtc { get; set; }
        public decimal MutatedMtc { get; set; }
        public string HorizonMutationResult { get; set; }
        public int LowCostSymbolRank { get; set; }
        public int LiquidityRank { get; set; }
        public int SpreadRank { get; set; }
        public int SlippageRank { get; set; }
        public decimal DepthScore { get; set; }
        public decimal VolatilityScore { get; set; }
        public string BestOverallHorizon { get; set; }
        public string BestHorizonReason { get; set; }
        public string Best15m { get; set; }
        public string Best30m { get; set; }
        public string Best1h { get; set; }
        public string Best4h { get; set; }
        public string Best12h { get; set; }
        public string Best24h { get; set; }
        public string Best48h { get; set; }
        public string ExpectedMoveByHorizon { get; set; }
        public string CostByHorizon { get; set; }
        public string MtcByHorizon { get; set; }
        public string MarketCostDeadProof { get; set; }
        public string Top10ByMtc { get; set; }
        public string Top10ByFullyLoadedNet { get; set; }
        public string Top10LowestCost { get; set; }
        public string Top10ClosestToEdge { get; set; }
        public string Top10LowestRisk { get; set; }
        public string Top10BestGrowth { get; set; }
        public string BestByHorizon { get; set; }
        public string BestBySide { get; set; }
        public string BestOverallEdge { get; set; }
        public string FullMarketSelectorState { get; set; }
    }

    public sealed class OosDiagnosticsDto
    {
        public string OosStatus { get; set; }
        public string OosSubtype { get; set; }
        public decimal TrainEdge { get; set; }
        public decimal ValidationEdge { get; set; }
        public decimal OosEdge { get; set; }
        public decimal RecentEdge { get; set; }
        public decimal RegimeEdge { get; set; }
        public decimal WindowStabilityScore { get; set; }
        public decimal CrossWindowConsistency { get; set; }
        public decimal OosPassMargin { get; set; }
        public string OverfitRisk { get; set; }
        public string SideStability { get; set; }
        public string RequiredMoreDataIfLimited { get; set; }
        public int HistoricalSamples { get; set; }
        public int TrainSamples { get; set; }
        public int ValidationSamples { get; set; }
        public int OosSamples { get; set; }
        public int RecentSamples { get; set; }
        public int RegimeSamples { get; set; }
        public bool DataReady { get; set; }
        public int EstimatedCyclesToReady { get; set; }
        public string ExactMissingReason { get; set; }
        public string OosFinality { get; set; }
        public string RescueVerdict { get; set; }
        public string FailureReason { get; set; }
        public string FamilyCooldownStatus { get; set; }
        public string NextOosAction { get; set; }
    }

    public sealed class OrderDto
    {
        public string OrderSubmitResult { get; set; }
        public string OrderId { get; set; }
        public long EntryOrderId { get; set; }
        public string EntryClientOrderId { get; set; }
        public string ProofOwnerEntryOrderId { get; set; }
        public string Route { get; set; }
        public string CandidateSymbol { get; set; }
        public string CandidateSide { get; set; }
        public string CandidateHorizon { get; set; }
        public string Symbol { get; set; }
        public string Side { get; set; }
        public string RouteState { get; set; }
        public string AttemptState { get; set; }
        public string ApiRejectCode { get; set; }
        public decimal Quantity { get; set; }
        public decimal Notional { get; set; }
        public decimal MinNotional { get; set; }
        public string SubmitTimeUtc { get; set; }
        public string ExactBlocker { get; set; }
        public string ExchangeOrderStatus { get; set; }
        public decimal ExchangeFillPrice { get; set; }
        public decimal ExchangeFilledQty { get; set; }
        public decimal ExchangeCommission { get; set; }
        public decimal ExchangePositionAmt { get; set; }
        public decimal ExchangeEntryPrice { get; set; }
        public decimal ExchangeMarkPrice { get; set; }
        public string EntryQualityVerdict { get; set; }
        public string ReconciliationState { get; set; }
        public string ActiveProofEdgeId { get; set; }
        public string ExitLifecycleState { get; set; }
        public string ProofOwnerEdgeId { get; set; }
        public string ProofOwnerSymbol { get; set; }
        public string ProofOwnerSide { get; set; }
        public string ProofOwnerHorizon { get; set; }
        public string ProofOwnerOrderId { get; set; }
        public decimal ProofOwnerPositionAmt { get; set; }
        public decimal ProofOwnerEntryPrice { get; set; }
        public decimal ProofOwnerMarkPrice { get; set; }
        public string ProofOwnerStatus { get; set; }
        public string PromotionOosVerdict { get; set; }
        public decimal SignalPrice { get; set; }
        public decimal FinalGatePrice { get; set; }
        public decimal FillPrice { get; set; }
        public decimal SpreadAtSubmitBps { get; set; }
        public decimal MaxAllowedSpreadBps { get; set; }
        public decimal EntryDriftBps { get; set; }
        public decimal ExpectedNetAtPromotion { get; set; }
        public decimal ExpectedNetAtSubmit { get; set; }
        public decimal CurrentUnrealizedNet { get; set; }
        public decimal RealizedVsExpected { get; set; }
        public string ProofMonitorState { get; set; }
        public string ProofMonitorOwner { get; set; }
        public string ProofMonitorApiCode { get; set; }
        public string ProofMonitorErrorClass { get; set; }
        public string ProofMonitorApiMessage { get; set; }
        public string ProofMonitorLastSuccessUtc { get; set; }
        public int ProofMonitorLastSuccessAgeSec { get; set; }
        public string ProofMonitorRetryAfterUtc { get; set; }
        public string ProofMonitorPositionSafety { get; set; }
        public string SellOrderClassification { get; set; }
        public string ProofHealthState { get; set; }
        public string ProofMonitorQueryHealth { get; set; }
        public string ProofLifecycleHealth { get; set; }
        public long StaleExitOrderId { get; set; }
        public long ActiveExitOrderId { get; set; }
        public string ActiveExitClientOrderId { get; set; }
        public string ActiveExitOrderStatus { get; set; }
        public int ExitRepairAttemptCount { get; set; }
        public string ExitRepairLastAttemptUtc { get; set; }
        public string ExitRepairBlocker { get; set; }
        public string ExitEligibilityState { get; set; }
        public int OpenProofOrderCount { get; set; }
        public string ExchangeQueryError { get; set; }
        public string EntryRootCause { get; set; }
        public int ExchangeOpenOrderCount { get; set; }
        public string OpenOrderIds { get; set; }
        public string OpenOrderReconciliationState { get; set; }
        public string OrphanOrderAction { get; set; }
        public string ExchangePositionState { get; set; }
        public string ProofHydrationState { get; set; }
        public int ExchangeOpenPositionCount { get; set; }
        public string ExchangeOpenPositionsSummary { get; set; }
        public string ExchangePositionReconciliationState { get; set; }
        public string ExchangeHistoryHydrationState { get; set; }
        public string ExchangeHistoryLookbackUtc { get; set; }
        public string ExchangeHistoryBlocker { get; set; }
        public string ExchangeAccountOpenOrderSummary { get; set; }
        public decimal ProofScoreDelta { get; set; }
        public decimal ConfidenceDelta { get; set; }
        public decimal RiskDelta { get; set; }
        public string FamilyStatus { get; set; }
        public string NextFamilyAction { get; set; }
        public string AllocationChange { get; set; }
    }

    public sealed class ProofDto
    {
        public string ProofState { get; set; }
        public decimal ExpectedNet { get; set; }
        public decimal RealizedNet { get; set; }
        public decimal Fees { get; set; }
        public decimal Spread { get; set; }
        public decimal Slippage { get; set; }
        public decimal Mfe { get; set; }
        public decimal Mae { get; set; }
        public decimal EntryQuality { get; set; }
        public decimal ExitQuality { get; set; }
        public decimal ProofScore { get; set; }
        public string CloseReason { get; set; }
        public decimal RealizedVsExpectedRatio { get; set; }
        public string ProofVerdict { get; set; }
        public string FamilyFeedback { get; set; }
        public string ExchangeOrderStatus { get; set; }
        public decimal ExchangeFillPrice { get; set; }
        public decimal ExchangeFilledQty { get; set; }
        public decimal ExchangeCommission { get; set; }
        public decimal ExchangePositionAmt { get; set; }
        public decimal ExchangeEntryPrice { get; set; }
        public decimal ExchangeMarkPrice { get; set; }
        public string EntryQualityVerdict { get; set; }
        public string ReconciliationState { get; set; }
        public decimal HoldingSeconds { get; set; }
        public string ActiveProofEdgeId { get; set; }
        public string ExitLifecycleState { get; set; }
        public string ProofOwnerEdgeId { get; set; }
        public string ProofOwnerSymbol { get; set; }
        public string ProofOwnerSide { get; set; }
        public string ProofOwnerHorizon { get; set; }
        public string ProofOwnerOrderId { get; set; }
        public long EntryOrderId { get; set; }
        public string EntryClientOrderId { get; set; }
        public string ProofOwnerEntryOrderId { get; set; }
        public decimal ProofOwnerPositionAmt { get; set; }
        public decimal ProofOwnerEntryPrice { get; set; }
        public decimal ProofOwnerMarkPrice { get; set; }
        public string ProofOwnerStatus { get; set; }
        public string PromotionOosVerdict { get; set; }
        public decimal SignalPrice { get; set; }
        public decimal FinalGatePrice { get; set; }
        public decimal FillPrice { get; set; }
        public decimal SpreadAtSubmitBps { get; set; }
        public decimal MaxAllowedSpreadBps { get; set; }
        public decimal EntryDriftBps { get; set; }
        public decimal ExpectedNetAtPromotion { get; set; }
        public decimal ExpectedNetAtSubmit { get; set; }
        public decimal CurrentUnrealizedNet { get; set; }
        public decimal RealizedVsExpected { get; set; }
        public string ProofMonitorState { get; set; }
        public string ProofMonitorOwner { get; set; }
        public string ProofMonitorApiCode { get; set; }
        public string ProofMonitorErrorClass { get; set; }
        public string ProofMonitorApiMessage { get; set; }
        public string ProofMonitorLastSuccessUtc { get; set; }
        public int ProofMonitorLastSuccessAgeSec { get; set; }
        public string ProofMonitorRetryAfterUtc { get; set; }
        public string ProofMonitorPositionSafety { get; set; }
        public string SellOrderClassification { get; set; }
        public string ProofHealthState { get; set; }
        public string ProofMonitorQueryHealth { get; set; }
        public string ProofLifecycleHealth { get; set; }
        public long StaleExitOrderId { get; set; }
        public long ActiveExitOrderId { get; set; }
        public string ActiveExitClientOrderId { get; set; }
        public string ActiveExitOrderStatus { get; set; }
        public int ExitRepairAttemptCount { get; set; }
        public string ExitRepairLastAttemptUtc { get; set; }
        public string ExitRepairBlocker { get; set; }
        public string ExitEligibilityState { get; set; }
        public int OpenProofOrderCount { get; set; }
        public string ExchangeQueryError { get; set; }
        public string EntryRootCause { get; set; }
        public int ExchangeOpenOrderCount { get; set; }
        public string OpenOrderIds { get; set; }
        public string OpenOrderReconciliationState { get; set; }
        public string OrphanOrderAction { get; set; }
        public string ExchangePositionState { get; set; }
        public string ProofHydrationState { get; set; }
        public int ExchangeOpenPositionCount { get; set; }
        public string ExchangeOpenPositionsSummary { get; set; }
        public string ExchangePositionReconciliationState { get; set; }
        public string ExchangeHistoryHydrationState { get; set; }
        public string ExchangeHistoryLookbackUtc { get; set; }
        public string ExchangeHistoryBlocker { get; set; }
        public string ExchangeAccountOpenOrderSummary { get; set; }
        public decimal ProofScoreDelta { get; set; }
        public decimal ConfidenceDelta { get; set; }
        public decimal RiskDelta { get; set; }
        public string FamilyStatus { get; set; }
        public string NextFamilyAction { get; set; }
        public string AllocationChange { get; set; }
    }

    public sealed class MainnetStateDto
    {
        public string State { get; set; }
        public string Target { get; set; }
        public bool ProofPassed { get; set; }
        public bool OwnerArmed { get; set; }
        public string ExactBlocker { get; set; }
    }

    public sealed class MainnetAutonomyPolicyDto
    {
        public string State { get; set; }
        public MainnetRiskCapsDto RiskCaps { get; set; }
        public MainnetProofThresholdDto ProofThreshold { get; set; }
        public string ExactBlocker { get; set; }
        public string NextAction { get; set; }
    }

    public sealed class MainnetRiskCapsDto
    {
        public decimal MaxPositionNotional { get; set; }
        public decimal MaxDailyLoss { get; set; }
        public decimal MaxCorrelationExposure { get; set; }
        public decimal MinLiquidationBuffer { get; set; }
        public bool KillSwitchRequired { get; set; }
        public bool AutoPauseRequired { get; set; }
    }

    public sealed class MainnetProofThresholdDto
    {
        public int RequiredProofPasses { get; set; }
        public decimal MinRealizedVsExpectedRatio { get; set; }
        public decimal MaxRiskScore { get; set; }
        public decimal MinConfidenceScore { get; set; }
        public string RequiredCostState { get; set; }
        public string RequiredOosState { get; set; }
    }

    public sealed class PriceFeedDto
    {
        public string Verdict { get; set; }
        public decimal TickerPrice { get; set; }
        public decimal MarkPrice { get; set; }
        public string ExchangeInfoStatus { get; set; }
        public string Endpoint { get; set; }
        public string PermissionStatus { get; set; }
        public int CacheAgeSec { get; set; }
        public string ExactBlocker { get; set; }
    }

    public sealed class SizingDto
    {
        public string Verdict { get; set; }
        public string Symbol { get; set; }
        public string Side { get; set; }
        public decimal TickSize { get; set; }
        public decimal StepSize { get; set; }
        public decimal MinNotional { get; set; }
        public decimal BalanceAvailable { get; set; }
        public string PositionRiskStatus { get; set; }
        public string TradabilityStatus { get; set; }
        public string ExactBlocker { get; set; }
    }

    public sealed class RiskDto
    {
        public decimal EdgeScore { get; set; }
        public decimal RiskScore { get; set; }
        public decimal ConfidenceScore { get; set; }
        public decimal ProofScore { get; set; }
        public decimal ExecutionRisk { get; set; }
        public decimal LiquidityScore { get; set; }
        public decimal SlippageRisk { get; set; }
        public decimal VolatilityRisk { get; set; }
        public decimal CostDragScore { get; set; }
        public string RiskReason { get; set; }
    }

    public sealed class LeverageDto
    {
        public decimal RecommendedPositionSize { get; set; }
        public decimal RecommendedPositionSizeUsd { get; set; }
        public decimal RecommendedPositionSizeRaw { get; set; }
        public decimal AllocationScore { get; set; }
        public decimal MaxAllowedPositionSize { get; set; }
        public decimal RecommendedLeverage { get; set; }
        public decimal MaxAllowedLeverage { get; set; }
        public decimal LiquidationBuffer { get; set; }
        public decimal StopDistance { get; set; }
        public string SizeReason { get; set; }
        public string LeverageReason { get; set; }
    }

    public sealed class SchedulerStateDto
    {
        public string State { get; set; }
        public int WorkersTotal { get; set; }
        public int WorkersActive { get; set; }
        public string WorkersByLane { get; set; }
        public string SlowestLane { get; set; }
        public int RateLimitHits { get; set; }
        public string NextResourceShift { get; set; }
    }

    public sealed class CleanupStatusDto
    {
        public string PublicVocabularyState { get; set; }
        public string DtoReadbackState { get; set; }
        public string RestrictionClassificationState { get; set; }
        public string LegacyRecheckState { get; set; }
    }

    // ────────────────────────────────────────────────────────────────────────────
    // EXECUTION SESSION STATE
    // Canonical truth for one execution session wave.
    // Written to runtime/live/execution_session_state.json each cycle.
    // ────────────────────────────────────────────────────────────────────────────

    public sealed class ExecutionSessionState
    {
        public ExecutionSessionState()
        {
            this.PendingTradeEvents = new List<PendingTradeEvent>();
        }

        // Identity
        public string WaveId { get; set; }
        public string SessionId { get; set; }
        public string EdgeId { get; set; }

        // Session status:
        public bool EmergencyTakerApproved { get; set; }
        // NOT_STARTED | ENTRY_PENDING | POSITION_ACTIVE | EXIT_PENDING | CLOSED
        // | DENIED | DRY_RUN_ACKNOWLEDGED | BLOCKED_ON_ONE_EXACT_OWNER
        public string SessionStatus { get; set; }

        // Owner context
        public string OwnerSymbol { get; set; }

        // Timing
        public string SessionStartedAtUtc { get; set; }
        public string SessionClosedAtUtc { get; set; }

        // Exact blocker (if any)
        public string ExactBlocker { get; set; }

        // ── Buy leg (entry) ──────────────────────────────────────────────────
        public long BuyOrderId { get; set; }
        public string BuyClientOrderId { get; set; }
        public long EntryOrderId { get; set; }
        public string EntryClientOrderId { get; set; }
        public string ProofOwnerEntryOrderId { get; set; }
        public string BuyStatus { get; set; }
        public decimal BuyExecutedQty { get; set; }
        public decimal BuyAvgPrice { get; set; }
        public decimal BuyQuoteQty { get; set; }       // USDT spent
        public string BuyPlacedAtUtc { get; set; }
        public string BuyFilledAtUtc { get; set; }

        // ── Sell leg (exit) ──────────────────────────────────────────────────
        public long SellOrderId { get; set; }
        public string SellClientOrderId { get; set; }
        public string ActiveExitClientOrderId { get; set; }
        public string SellStatus { get; set; }
        public decimal SellExecutedQty { get; set; }
        public decimal SellAvgPrice { get; set; }
        public decimal SellQuoteQty { get; set; }      // USDT received
        public string SellPlacedAtUtc { get; set; }
        public string SellFilledAtUtc { get; set; }

        // ── Economics ────────────────────────────────────────────────────────
        public decimal RealizedPnlUsdt { get; set; }
        public decimal RealizedPnlPct { get; set; }
        public string CloseReason { get; set; }

        // ── Entry context (for invalidation-first hold law) ────────────────
        public double EntryRegimeFamilyFit { get; set; }   // rfFit at entry: <0.60 = weak regime context
        public double EntryVolatilityFit { get; set; }     // vfFit at entry: <0.50 = weak volatility context

        // ── Trailing capture intelligence (INTELLIGENCE ASCENSION) ────────
        // Peak favorable unrealized % during hold — used by trailing stop law.
        // Updated every hold cycle. Reset to 0 on wave close.
        public decimal PeakFavorableUnrealizedPct { get; set; }
        public decimal PredictiveTrailingRetainRatio { get; set; }
        public bool Tp1Fired { get; set; }
        public bool Tp2Fired { get; set; }
        public decimal Tp1Pct { get; set; }
        public decimal Tp2Pct { get; set; }
        public decimal Tp3Pct { get; set; }


        // ── Entry intelligence score (INTELLIGENCE ASCENSION) ─────────────
        // Combined entry context quality: rfFit * vfFit * move-to-cost ratio.
        // <0.30 = weak entry (sparse high-EV law: suppress), >=0.60 = strong.
        public double EntryIntelligenceScore { get; set; }

        // ── Entry fragility + explanation (COGNITIVE OVERHAUL) ────────────────
        // Fragility: 1 - EntryIntelligenceScore; 0=robust entry, 1=very fragile.
        public double EntryFragilityScore { get; set; }
        // WhyThis: human-readable explanation why this candidate was chosen at entry.
        public string EntryWhyThis { get; set; }

        // ── Cycle bookkeeping ────────────────────────────────────────────────
        public int CycleCount { get; set; }

        // ── Multi-edge ───────────────────────────────────────────────────────
        public string MultiEdgeStatus { get; set; }    // MULTI_EDGE_PREPARED_ONLY | MULTI_EDGE_READY | MULTI_EDGE_ACTIVE

        // ── CHANGE 104: Entry forensics fields ────────────────────────────────
        // Structured side direction chain for analytics and audit.
        public string WhyLong { get; set; }            // WHY_LONG explanation (LONG_ONLY_SYSTEM or future SHORT rationale)
        public string WhyShort { get; set; }           // WHY_SHORT shadow explanation when short thesis exists
        public string WhyNotLong { get; set; }         // WHY_NOT_LONG shadow blocker
        public string WhyNotShort { get; set; }        // WHY_NOT_SHORT shadow blocker
        public string SideDecisionChain { get; set; }  // STRATEGY=LONG|EXEC=BUY|TG=LONG|REASON=...
        public string RequestedTradeDirection { get; set; } // LONG | SHORT | NONE
        public string BlockedTradeDirection { get; set; }   // SHORT | LONG | NONE
        public string DirectionParityVerdict { get; set; }  // LONG_ONLY_CONFIRMED | SHADOW_SHORT_SCHEMA_READY | DIRECTION_PARITY_GAPPED
        public string FinalSideDecision { get; set; }        // LONG | SHORT | NO_TRADE
        public string OpenAction { get; set; }               // BUY_TO_OPEN | SELL_TO_OPEN | NONE
        public string CloseAction { get; set; }              // SELL_TO_CLOSE | BUY_TO_COVER | NONE
        public string PositionSideTruth { get; set; }        // LONG_POSITION | SHORT_POSITION | NO_POSITION
        public string DirectionalLifecycle { get; set; }     // LONG_CANDIDATE | SHORT_CANDIDATE | ... | SHORT_CLOSED
        public string OpenOrderSide { get; set; }            // BUY | SELL | NONE
        public string CloseOrderSide { get; set; }           // SELL | BUY | NONE
        public string SideParityVerdict { get; set; }        // SIDE_PARITY_OK | SIDE_PARITY_BLOCKED
        public decimal LongExpectedFullyLoadedPnl { get; set; }
        public decimal ShortExpectedFullyLoadedPnl { get; set; }
        public decimal NoTradeProtectionValue { get; set; }
        public decimal LongRisk { get; set; }
        public decimal ShortRisk { get; set; }
        public decimal SideConfidence { get; set; }
        public string EntryEisClass { get; set; }      // STRONG (>=0.60) | MODERATE (0.40-0.59) | WEAK (<0.40)
        public decimal EntryRfFitSnapshot { get; set; } // exact rfFit value at time of entry decision
        public decimal EntryVfFitSnapshot { get; set; } // exact vfFit value at time of entry decision

        // ── CHANGE 117: Execution microstructure / cost truth ─────────────────
        public string OrderIntentVerdict { get; set; }      // PASSIVE_PREFERRED | AGGRESSIVE_REQUIRED | LONG_ONLY_RUNTIME_FALLBACK
        public string RequestedExecutionStyle { get; set; } // PASSIVE | AGGRESSIVE | UNKNOWN
        public string EffectiveExecutionStyle { get; set; } // PASSIVE | AGGRESSIVE | UNKNOWN
        public decimal SpreadSnapshotBps { get; set; }      // best-effort spread snapshot in bps
        public decimal EntryReferencePrice { get; set; }     // reference mark/last price captured before entry order placement
        public string DepthReadinessVerdict { get; set; }   // DEPTH_NOT_INSTRUMENTED | DEPTH_READY
        public decimal SlippageEstimateBps { get; set; }    // estimated or measured slippage in bps
        public int PartialFillCount { get; set; }           // number of observed partial-fill transitions
        public decimal PartialFillExecutedQty { get; set; } // cumulative qty executed via partial fills
        public int CancelReplaceCount { get; set; }         // cancel+replace count for current session
        public int RepriceCount { get; set; }               // reprice decision count for current session
        public string RepriceReason { get; set; }           // exact reprice reason
        public decimal EstimatedExecutionCostUsdt { get; set; } // spread + fee + slippage estimate
        public decimal RealizedExecutionCostUsdt { get; set; }  // realized execution cost estimate
        public string ExactExecutionCostAttribution { get; set; } // exact cost breakdown bundle
        public string EntryOrderType { get; set; }        // MARKET | LIMIT | UNKNOWN
        public string EntryTimeInForce { get; set; }      // GTX | GTC | IOC | UNKNOWN
        public bool EntryMakerAttempted { get; set; }     // true when passive maker path was attempted
        public string EntryMakerResult { get; set; }      // ACCEPTED | FALLBACK_MARKET | REJECTED | NOT_ATTEMPTED
        public decimal BookBidPrice { get; set; }         // best bid from bookTicker
        public decimal BookAskPrice { get; set; }         // best ask from bookTicker
        public decimal EntryLimitPrice { get; set; }      // passive entry price when LIMIT/GTX is used
        public string FillQualityVerdict { get; set; }    // FILL_QUALITY_STRONG | USEFUL | WEAK | PENDING
        public decimal ShortOpenAvgPrice { get; set; }
        public decimal ShortCoverAvgPrice { get; set; }
        public decimal ShortOpenQuoteQty { get; set; }
        public decimal ShortCoverQuoteQty { get; set; }
        public decimal ShortTroughFavorableUnrealizedPct { get; set; }
        public decimal DirectionalFavorableUnrealizedPct { get; set; }
        public decimal ExpectedGrossMovePct { get; set; }
        public decimal ExpectedGrossMoveUsdt { get; set; }
        public decimal ExpectedFeeCostUsdt { get; set; }
        public decimal ExpectedSpreadCostUsdt { get; set; }
        public decimal ExpectedSlippageCostUsdt { get; set; }
        public decimal ExpectedRepriceDragUsdt { get; set; }
        public decimal ExpectedMakerMissCostUsdt { get; set; }
        public decimal ExpectedExitFamilyCostUsdt { get; set; }
        public decimal ExpectedFullyLoadedPnlUsdt { get; set; }
        public decimal FullyLoadedSafetyMarginUsdt { get; set; }

        public decimal AvailableBalanceUsdt { get; set; }
        public decimal MoveCostRatio { get; set; }
        public decimal SymbolSpreadToleranceBps { get; set; }
        public string FullyLoadedAdmissionVerdict { get; set; }
        public string MakerAdmissionVerdict { get; set; }
        public string MakerAdmissionBlocker { get; set; }
        public string MakerFillRealityVerdict { get; set; }
        public decimal MakerOnlyCostGross { get; set; }
        public decimal MakerFillProbability { get; set; }
        public decimal MakerWaitTimeRisk { get; set; }
        public double MakerQueueSeniorityPct { get; set; }
        public double EstimatedMainnetQueueSeniorityPct { get; set; }
        public decimal EstimatedMainnetSlippageBps { get; set; }
        public decimal MainnetInitialQueueQty { get; set; }
        public int ExpectedEntryWaitSec { get; set; }
        public decimal LongMakerExpectedNetUsdt { get; set; }
        public string SurvivorLane { get; set; }
        public string MakerEligibilityVerdict { get; set; }
        public decimal FillProbabilityScore { get; set; }
        public string AdverseSelectionVerdict { get; set; }
        public string MakerVsTakerNoTradeVerdict { get; set; }
        public string FullyLoadedCostStackVerdict { get; set; }
        public string RepriceBudgetVerdict { get; set; }
        public string TakerFallbackVerdict { get; set; }
        public decimal LongScore { get; set; }
        public decimal ShortScore { get; set; }
        public decimal NoTradeScore { get; set; }
        public string SideFullyLoadedComparison { get; set; }
        public string SideSelectionVerdict { get; set; }
        public string ShortCounterfactualVerdict { get; set; }
        public string ShadowMode { get; set; }
        public string ShadowFinalSide { get; set; }
        public string ShadowSideComparison { get; set; }
        public string ShadowRouteBundle { get; set; }
        public string ShadowRejectionBundle { get; set; }
        public string SafeRearmVerdict { get; set; }
        public string SafeRearmBlocker { get; set; }
        public string AllowedActionBundle { get; set; }

        // ── CHANGE PHASE_1:  Explicit Safe Re-Arm Protocol ( Integration) ──

        public bool ArmIntentConsumed { get; set; }           // true after arm intent is consumed by exactly one wave
        public string ArmIntentConsumedAtUtc { get; set; }    // timestamp when arm was consumed
        public string DenyReason_ClientState { get; set; }    // specific: "missing" | "disconnected" | "none"
        public string DenyReason_TestnetGuard { get; set; }   // specific: "guard_failed" | "dry_run_active" | "none"
        public string DenyReason_ActivePosition { get; set; } // specific: "long_position_open" | "short_position_open" | "none"
        public string DenyReason_PdbInPublish { get; set; }   // specific: "pdb_count=N" | "none"
        public string DenyReason_PublishInventory { get; set; } // specific: "unavailable" | "none"
        public string DenyReasonMap { get; set; }             // aggregated: "client_state:missing|testnet_guard:none|active_pos:none|pdb:none|publish:none"
        public string AllowedActionReason { get; set; }       // "all_gates_clear_testnet_only" | "blocker_exists"

        // ── CHANGE PHASE_2: One Exact Measured Wave Contract ( Measured Deltas) ──
        // Freeze before-state at arm time, run exactly one outcome path, freeze after-state, compute deltas.
        public string MeasuredWaveStartedAtUtc { get; set; }  // timestamp when wave measurement started (armed)
        public string MeasuredWaveClosedAtUtc { get; set; }   // timestamp when wave measurement ended (closed)
        public decimal BeforeStateExpectancy { get; set; }    // fully-loaded expectancy snapshot at arm time
        public decimal BeforeStateCostStackUsdt { get; set; } // cost stack burden at arm time
        public decimal BeforeStateFullyLoadedFL { get; set; } // before fully-loaded economics
        public string BeforeStateVerdict { get; set; }        // "FROZEN_BEFORE_STATE" when captured
        public decimal AfterStateRealizedPnlUsdt { get; set; } // actual closed PnL from wave
        public decimal AfterStateFullyLoadedPnlUsdt { get; set; } // actual after-cost PnL
        public string AfterStateVerdict { get; set; }         // "FROZEN_AFTER_STATE|closed_reason=HOLD_TIME_ELAPSED"
        public decimal DeltaExpectancyUsdt { get; set; }      // realized - expected per trade
        public decimal DeltaCostStackUsdt { get; set; }       // actual cost - expected cost
        public decimal DeltaFullyLoadedUsdt { get; set; }     // after-state FL - before-state FL
        public string WaveOutcomePath { get; set; }           // "LONG_TESTNET" | "SHORT_TESTNET" | "NO_TRADE"
        public string PassVerdict { get; set; }               // "PASS_IMPROVED_ECONOMICS" | "PASS_NO_TRADE_CAPITAL_PROTECTION" | "FAIL_NEGATIVE_DELTA"
        public string MeasuredWaveBlocker { get; set; }       // if FAIL, exact reason for non-pass
        public decimal ExpectedVsRealizedFullyLoadedErrorUsdt { get; set; }
        public decimal ExpectedVsRealizedGrossErrorUsdt { get; set; }
        public decimal ExpectedMoveHaircutPct { get; set; }
        public decimal ForecastAdjustedExpectedGrossMoveUsdt { get; set; }
        public decimal SymbolExpectedFlBiasUsdt { get; set; }
        public string ForecastStabilityVerdict { get; set; }
        public decimal CostGrossRatio { get; set; }
        public decimal MaxAllowedCostGrossRatio { get; set; }
        public string CostGrossGateVerdict { get; set; }
        public string ExpectedMoveStallVerdict { get; set; }
        public string WhyNotForecastExit { get; set; }
        public string ProfitSurgeryRootCauseVerdict { get; set; }
        public string ProfitSurgeryBundle { get; set; }
        public string DryRouteProofVerdict { get; set; }
        public string SymbolProbeVerdict { get; set; }
        public string OosRouteValidity { get; set; }
        public string RouteSurvivalVerdict { get; set; }
        public string RouteProofBundle { get; set; }
        public string RouteProofBlocker { get; set; }
        public string AllowedOutcomeBundle { get; set; }
        public string ActiveProofTruth { get; set; }
        public string ActiveSubmitSnapshot { get; set; }
        public string CandidateScanTruth { get; set; }
        public string NextParallelTruth { get; set; }
        public string EconomicPolicyTruth { get; set; }
        public string TelegramDeliveryTruth { get; set; }
        public string TruthNamespaceVerdict { get; set; }
        public string DecisionCardState { get; set; }
        public string ExecutionMode { get; set; }
        public string DecisionCardTruth { get; set; }
        public string ShadowLearningTruth { get; set; }
        public string CalibrationTruth { get; set; }
        public string MicrostructureTruth { get; set; }
        public decimal MicrostructureObi { get; set; }
        public decimal MicrostructureCvd { get; set; }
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
        public string CandidateClassificationBundle { get; set; }
        public string TopSuccessorCandidateBundle { get; set; }
        public string SurvivorExistsVerdict { get; set; }
        public string OwnerWeaknessProofBundle { get; set; }
        public string RescueCourtBundle { get; set; }
        public string ExitEvaluationProofBundle { get; set; }
        // ── EDGE_QUALITY_10_ASCENSION wave: EQ V5 / EQ10 (diagnostic only; never grants permission).
        // Populated per cycle from BuildEdgeQuality10* helpers. Banishes DIAG_UNSCORED /
        // UNMEASURED / HOLD_DIAGNOSTIC as terminal states for any TradeSetup row.
        public decimal EdgeQualityScoreV5 { get; set; }
        public decimal EdgeQuality10Score { get; set; }
        public string EdgeQuality10Grade { get; set; }
        public string EdgeQuality10WeakestGate { get; set; }
        public string EdgeQuality10ExactNextAction { get; set; }
        public bool EdgeQuality10RescuePossible { get; set; }
        public string EdgeQuality10KillReason { get; set; }
        public decimal EdgeQuality10PassProbabilityHint { get; set; }
        public string EdgeQuality10Components { get; set; }
        // ── EDGE_QUALITY_10_ASCENSION wave: gate vector + FirstTrade V5 + ladder
        public string GateVector { get; set; }                       // oos/wf/conf/side/cost/decay/symbol/entry/capital gaps
        public int GateVectorPassingCount { get; set; }              // 0..9
        public int FirstTradeV5Count { get; set; }                   // candidates passing V5 filter
        public int FirstTradeV5ActiveCount { get; set; }
        public int FirstTradeV5RejectedCount { get; set; }
        public int FirstTradeV5KilledCount { get; set; }
        public string FirstTradeV5FirstActive { get; set; }
        public string FirstTradeV5FirstRejected { get; set; }
        public string FirstTradeV5InvalidRowReason { get; set; }
        public string FirstTradeV5BoardIntegrityVerdict { get; set; }
        public string FirstTradeV5ActiveBoard { get; set; }
        public string FirstTradeV5RescueBoard { get; set; }
        public string FirstTradeV5RejectedBoard { get; set; }
        public string FirstTradeV5KilledBoard { get; set; }
        public bool ScoreVerdictConflict { get; set; }
        public string ScoreVerdictConflictReason { get; set; }
        public string GateAwareFactoryBundle { get; set; }
        public string IntelligenceScoreBundle { get; set; }
        public string SmartRescueV2Bundle { get; set; }
        public string AutonomousRotationBundle { get; set; }
        public string SpeedEngineBundle { get; set; }
        public string AutonomousDecisionState { get; set; }
        public string OosWfIntelligenceBundle { get; set; }
        public string DecayIntelligenceBundle { get; set; }
        public string AutonomyLevel { get; set; }
        public string AutonomyBlocker { get; set; }
        public string AutonomyNextAction { get; set; }
        public bool ManualInterventionRequired { get; set; }
        public string ManualInterventionReason { get; set; }
        public string CurrentAutonomousLoopState { get; set; }
        public string ReadyEdgeFactoryBundle { get; set; }
        public string ReadyEdgePoolBundle { get; set; }
        public string SurvivorEdgePoolBundle { get; set; }
        public string ExploitableEdgePoolBundle { get; set; }
        public string PortfolioEdgePoolBundle { get; set; }
        public string AutonomousCandidateGovernorBundle { get; set; }
        public string WeakestGateSolverBundle { get; set; }
        public string AntiStuckPolicyBundle { get; set; }
        public string FullMarketExploitationRouterBundle { get; set; }
        public string TestnetAutopilotBundle { get; set; }
        public string PostTradeProofAutopilotBundle { get; set; }
        public string LearningAutopilotBundle { get; set; }
        public string CapitalRouterBundle { get; set; }
        public string SelfHealingOpsBundle { get; set; }
        public string AutonomyReadbackBundle { get; set; }
        public string WorkerControlBundle { get; set; }
        public string LagRadarBundle { get; set; }
        public string CandidateQueueBundle { get; set; }
        public string FullAutonomyProofRunBundle { get; set; }
        public string WorkerLayerBundle { get; set; }
        public string CourtSpeedBundle { get; set; }
        public string QueueShardingBundle { get; set; }
        public string CacheSafetyBundle { get; set; }
        public string FatalGateStopBundle { get; set; }
        public string BatchProcessingBundle { get; set; }
        public string LagRadarV2Bundle { get; set; }
        public string ProofRunSpeedMetricsBundle { get; set; }
        public string CostReductionBundle { get; set; }
        public string GateAuditBundle { get; set; }
        public string ReadyBreakthroughBundle { get; set; }
        public string NoReadyRootCauseSolverBundle { get; set; }
        public string QualityFirstCandidateFactoryV2Bundle { get; set; }
        public string FullMarketLongShortExpansionBundle { get; set; }
        public string OosWfStabilityBuilderBundle { get; set; }
        public string ConfidenceBuilderV2Bundle { get; set; }
        public string DecayRecoveryEngineV2Bundle { get; set; }
        public string CostSurvivalBuilderBundle { get; set; }
        public string RealReadyEdgeBreakthroughAutopilotBundle { get; set; }
        public string ReadyEdgePoolHardeningBundle { get; set; }
        public string FullMarketStrongEdgeFactoryV3Bundle { get; set; }
        public string MarketEdgeTournamentBundle { get; set; }
        public string GateNecessityAuditEngineBundle { get; set; }
        public string ConfidenceFinalBreakthroughEngineBundle { get; set; }
        public string OosWfFinalBreakthroughEngineBundle { get; set; }
        public string SideFinalBreakthroughEngineBundle { get; set; }
        public string ReadyEdgeCreationLawV2Bundle { get; set; }
        public string NoMusorAutonomyLawBundle { get; set; }
        public string PortfolioReadyEdgeSeederBundle { get; set; }
        public string ParallelEdgeLaneEngineBundle { get; set; }
        public string FullMarketStrongEdgeFactoryV4Bundle { get; set; }
        public string MarketEdgeTournamentV2Bundle { get; set; }
        public string ConfidenceFinalBreakthroughV2Bundle { get; set; }
        public string OosWfFinalBreakthroughV2Bundle { get; set; }
        public string SideFinalBreakthroughV2Bundle { get; set; }
        public string DecayFinalBreakthroughV2Bundle { get; set; }
        public string GateNecessityAuditV2Bundle { get; set; }
        public string MultiReadyEdgePoolEngineBundle { get; set; }
        public string NoMusorAutonomyV2Bundle { get; set; }
        public string PortfolioReadyEdgeSeederV2Bundle { get; set; }
        public string RealMultiLaneEdgeCreationEngineBundle { get; set; }
        public string MarketBreadthExpansionEngineBundle { get; set; }
        public string ConfidenceBreakthroughEngineV3Bundle { get; set; }
        public string OosDecayJointRepairEngineBundle { get; set; }
        public string ConfidenceTournamentBundle { get; set; }
        public string ReadyEdgePromotionEngineBundle { get; set; }
        public string MaxResultMetricWallBundle { get; set; }
        public string AntiSingleCandidateStuckLawBundle { get; set; }
        // ── MASTER TZ: V2/V3/V4 engine bundles ───────────────────────────────────
        public string RealMultiLaneEdgeCreationEngineV2Bundle { get; set; }
        public string MarketBreadthExpansionEngineV2Bundle { get; set; }
        public string ConfidenceBreakthroughEngineV4Bundle { get; set; }
        public string ConfidenceTournamentV2Bundle { get; set; }
        public string OosDecayJointRepairEngineV3Bundle { get; set; }
        public string GateNecessityCalibrationAuditV3Bundle { get; set; }
        public string ReadyEdgePromotionEngineV3Bundle { get; set; }
        public string AntiSingleCandidateStuckLawV2Bundle { get; set; }
        public string MaxResultMetricWallV2Bundle { get; set; }
        // ── MASTER TZ: EDGE REALITY BREAKTHROUGH bundles ─────────────────────────
        public string SpeedBreakthroughV4Bundle { get; set; }
        public string RealUniqueMultilaneEngineV3Bundle { get; set; }
        public string MarketBreadthExpansionV4Bundle { get; set; }
        public string GateShadowAuditV1Bundle { get; set; }
        public string EdgeRealityRepairEngineV2Bundle { get; set; }
        public string ReadyPoolCreationEngineV3Bundle { get; set; }
        public string EdgeLadderTruthV2Bundle { get; set; }
        public string AntiStuckAntiMusorV3Bundle { get; set; }
        public string MaxResultWallV3Bundle { get; set; }
        public string SpeedDominionV5Bundle { get; set; }
        public string MarketBreadthDominionV5Bundle { get; set; }
        public string RealUniqueMultilaneDominionV4Bundle { get; set; }
        public string GateShadowAuditDominionV2Bundle { get; set; }
        public string EdgeRealityCalibrationDominionBundle { get; set; }
        public string ReadyPoolDominionV4Bundle { get; set; }
        public string EdgeLadderProductTruthV3Bundle { get; set; }
        public string AntiStuckAntiMusorDominionV4Bundle { get; set; }
        public string MaxResultWallDominionV4Bundle { get; set; }
        public string AggregateSpeedDominionBundle { get; set; }
        public string RealMultilaneEdgeFactoryBundle { get; set; }
        public string FullMarketBreadthEngineBundle { get; set; }
        public string FinalEdgeSolverBundle { get; set; }
        public string GateShadowCalibrationEngineBundle { get; set; }
        public string ReadyQualityPoolEngineBundle { get; set; }
        public string AntiStuckAntiMusorEngineBundle { get; set; }
        public string IdealEdgeFactoryMetricWallBundle { get; set; }
        public string TelegramProductReadbackBundle { get; set; }
        public string TrueParallelExecutionEngineBundle { get; set; }
        public string TrueParallelPipelineRewriteEngineBundle { get; set; }
        public string AggregateSpeedDominionV2Bundle { get; set; }
        public string RealMultilaneReadyFactoryBundle { get; set; }
        public string FinalEdgeSolverV2Bundle { get; set; }
        public string StrictReadyPoolCreationEngineBundle { get; set; }
        public string GateShadowCalibrationEngineV2Bundle { get; set; }
        public string AntiStuckAntiMusorExecutionEngineBundle { get; set; }
        public string IdealFactoryMetricWallV2Bundle { get; set; }
        public string ProductTelegramReadbackV2Bundle { get; set; }
        // ── MASTER TZ: RUNTIME+PARALLEL+EDGE SOLVER ENDGAME bundles ─────────────
        public string RuntimeFreshnessAuthorityEngineBundle { get; set; }
        public string LagEmergencyFixEngineBundle { get; set; }
        public string TrueParallelPipelineRewriteEngineV3Bundle { get; set; }
        public string RealMultilaneExpansionEngineBundle { get; set; }
        public string FinalEdgeSolverV3Bundle { get; set; }
        public string CleanReadyPoolEngineBundle { get; set; }
        public string ReadbackCleanupEngineBundle { get; set; }
        // MASTER TZ: SURVIVOR EDGE FACTORY ENDGAME bundles
        public string MarketFamilyExpansionDominionBundle { get; set; }
        public string RealMultilaneFactoryDominionBundle { get; set; }
        public string StrongCandidateFactoryBundle { get; set; }
        public string FinalEdgeSolverDominionBundle { get; set; }
        public string ReadyPoolConveyorBundle { get; set; }
        public string SurvivorConveyorBundle { get; set; }
        public string ConveyorSpeedFinalBundle { get; set; }
        public string EdgeFactoryAntiRegressionLawBundle { get; set; }
        public string SurvivorProductReadbackBundle { get; set; }
        public ExecutionTruthDto ExecutionTruth { get; set; }
        public string FirstTradeV5EmptyReason { get; set; }          // top filter + rejection counts + closest
        public string FirstTradeV5ClosestRejectedCandidate { get; set; }
        public decimal FirstTradeV5ClosestRejectedGap { get; set; }
        public string FirstTradeV5ClosestRescueAction { get; set; }
        public bool FirstTradeV5CanBeSurvivorNow { get; set; }
        public string LadderStage { get; set; }                      // WATCH_RESCUE..SURVIVOR
        public string LadderGapToNextStage { get; set; }
        public string LadderRescueAction { get; set; }
        public string LadderDistribution { get; set; }
        public int LadderSurvivorCount { get; set; }
        public int LadderReadyCount { get; set; }
        public int LadderNearPassCount { get; set; }
        public int LadderStrongNearSurvivorCount { get; set; }
        public int LadderWatchRescueCount { get; set; }
        public string CandidateSurgeryTable { get; set; }     // Phase 6: per-candidate kill/rescue table
        public string RescueEffectDelta { get; set; }
        public string ClosestRejectedCandidate { get; set; }
        public string ClosestRejectedSide { get; set; }
        public decimal ClosestRejectedGapBefore { get; set; }
        public decimal ClosestRejectedGapAfter { get; set; }
        public string ClosestRejectedRescueAction { get; set; }
        public string ClosestRejectedRescueDelta { get; set; }
        public string ClosestRejectedVerdict { get; set; }
        public string ClosestRejectedRotationReason { get; set; }
        public string NextClosestCandidate { get; set; }
        public int CandidatesDemotedCount { get; set; }
        public int CandidatesKilledCount { get; set; }
        public int CandidatesPromotedCount { get; set; }
        public string CakeusdtLongCourt { get; set; }
        public string CakeusdtShortCourt { get; set; }
        public string CakeusdtBothSidesSurgery { get; set; }
        public string CakeusdtRescueDelta { get; set; }
        public string BnbusdtLongCourt { get; set; }
        public string BnbusdtShortCourt { get; set; }
        public string BnbusdtBothSidesSurgery { get; set; }
        public string BnbusdtRescueDelta { get; set; }
        public string BnbusdtFirstTradePromotionVerdict { get; set; }
        public string BnbusdtShortDeepCourt { get; set; }
        public string BnbusdtShortGateVectorBefore { get; set; }
        public string BnbusdtShortGateVectorAfter { get; set; }
        public string BnbusdtShortRescueDelta { get; set; }
        public string BnbusdtShortPromotionVerdict { get; set; }
        public string BnbusdtShortOosWfRescueResult { get; set; }
        public string EthusdtFullCourt { get; set; }
        public string EthusdtFirstTradeBlocker { get; set; }
        public string EthusdtRescueDelta { get; set; }
        public string EthusdtFullCourtVerdict { get; set; }
        public string EdgeQualityPlusComponents { get; set; }
        public string SafeProofReadinessVerdict { get; set; }
        public string SafeProofGateBundle { get; set; }
        public string NextMeasuredOutcomePolicy { get; set; }
        public string CurrentEpochOneShotStatus { get; set; }
        public string ProofEpochDayUtc { get; set; }
        public int StaleProofArchivedCount { get; set; }
        public string TelemetryEmittedAtUtc { get; set; }
        public string TelemetryCycleId { get; set; }
        public string TelemetryFreshVerdict { get; set; }
        public int TelemetryAgeSec { get; set; }
        public string EntryParityVerdict { get; set; }
        public string EntryParityRootCause { get; set; }
        public string ReplayLiveEntryParityBundle { get; set; }
        public string SymbolValidityBundle { get; set; }
        public string HistoryEpochParityBundle { get; set; }
        public long TradeProofOpenOrderId { get; set; }
        public long TradeProofCloseOrderId { get; set; }
        public decimal TradeProofEntryFillPrice { get; set; }
        public decimal TradeProofFilledQuantity { get; set; }
        public decimal TradeProofFeeUsdt { get; set; }
        public decimal TradeProofSpreadBps { get; set; }
        public decimal TradeProofSlippageBps { get; set; }
        public decimal TradeProofExpectedFullyLoadedPnlUsdt { get; set; }
        public string TradeProofLedgerRef { get; set; }
        public string TelegramOpenVerdict { get; set; }
        public string TelegramCloseVerdict { get; set; }
        public string PostClosePositionVerdict { get; set; }
        public string PostCloseOrderVerdict { get; set; }
        public string TradeProofBundle { get; set; }
        public string ExchangeReconciliationState { get; set; }
        public string ExchangeOrderStatus { get; set; }
        public decimal ExchangeFillPrice { get; set; }
        public decimal ExchangeFilledQty { get; set; }
        public decimal ExchangeCommission { get; set; }
        public decimal ExchangePositionAmt { get; set; }
        public decimal ExchangeEntryPrice { get; set; }
        public decimal ExchangeMarkPrice { get; set; }
        public decimal ExchangeUnrealizedPnl { get; set; }
        public int ExchangeLeverage { get; set; }
        public string ActiveProofEdgeId { get; set; }
        public string ProofOwnerSymbol { get; set; }
        public string ProofOwnerSide { get; set; }
        public string ProofOwnerHorizon { get; set; }
        public string Horizon
        {
            get { return ProofOwnerHorizon; }
            set { ProofOwnerHorizon = value; }
        }
        public string PromotionOosVerdict { get; set; }
        public decimal SignalPrice { get; set; }
        public decimal FinalGatePrice { get; set; }
        public decimal EntryDriftBps { get; set; }
        public decimal EntryOrderBookImbalance { get; set; }
        public decimal EntryCumulativeVolumeDelta { get; set; }
        public string EntryCorrelationStatus { get; set; }
        public decimal ExpectedNetAtPromotion { get; set; }
        public decimal ExpectedNetAtSubmit { get; set; }
        public decimal CurrentUnrealizedNet { get; set; }
        public decimal RealizedVsExpected { get; set; }
        public decimal Mfe { get; set; }
        public decimal Mae { get; set; }
        public decimal HoldingSeconds { get; set; }
        public string ExitLifecycleState { get; set; }
        public string ProofOwnerEdgeId { get; set; }
        public string ProofOwnerOrderId { get; set; }
        public decimal ProofOwnerPositionAmt { get; set; }
        public decimal ProofOwnerEntryPrice { get; set; }
        public decimal ProofOwnerMarkPrice { get; set; }
        public string ProofOwnerStatus { get; set; }
        public string ProofMonitorState { get; set; }
        public string ProofMonitorOwner { get; set; }
        public string ProofMonitorApiCode { get; set; }
        public string ProofMonitorErrorClass { get; set; }
        public string ProofMonitorApiMessage { get; set; }
        public string ProofMonitorLastSuccessUtc { get; set; }
        public int ProofMonitorLastSuccessAgeSec { get; set; }
        public string ProofMonitorRetryAfterUtc { get; set; }
        public string ProofMonitorPositionSafety { get; set; }
        public string SellOrderClassification { get; set; }
        public string ProofHealthState { get; set; }
        public string ProofMonitorQueryHealth { get; set; }
        public string ProofLifecycleHealth { get; set; }
        public long StaleExitOrderId { get; set; }
        public long ActiveExitOrderId { get; set; }
        public string ActiveExitOrderStatus { get; set; }
        public int ExitRepairAttemptCount { get; set; }
        public string ExitRepairLastAttemptUtc { get; set; }
        public string ExitRepairBlocker { get; set; }
        public string ExitEligibilityState { get; set; }
        public int OpenProofOrderCount { get; set; }
        public string ExchangeQueryError { get; set; }
        public string EntryRootCause { get; set; }
        public int ExchangeOpenOrderCount { get; set; }
        public string OpenOrderIds { get; set; }
        public string OpenOrderReconciliationState { get; set; }
        public string OrphanOrderAction { get; set; }
        public string ExchangePositionState { get; set; }
        public string ProofHydrationState { get; set; }
        public int ExchangeOpenPositionCount { get; set; }
        public string ExchangeOpenPositionsSummary { get; set; }
        public string ExchangePositionReconciliationState { get; set; }
        public string ExchangeHistoryHydrationState { get; set; }
        public string ExchangeHistoryLookbackUtc { get; set; }
        public string ExchangeHistoryBlocker { get; set; }
        public string ExchangeAccountOpenOrderSummary { get; set; }
        public string ProofVerdict { get; set; }
        public decimal ProofScoreDelta { get; set; }
        public decimal ConfidenceDelta { get; set; }
        public decimal RiskDelta { get; set; }
        public string FamilyStatus { get; set; }
        public string NextFamilyAction { get; set; }
        public string AllocationChange { get; set; }
        public int ActiveProofCount { get; set; }
        public string ActiveProofEdges { get; set; }
        public string ParallelProofSlots { get; set; }
        public int EvaluatedProofCount { get; set; }
        public int ReadyEdgeCount { get; set; }

        public int ParallelProofCapacityRemaining { get; set; }
        public string ParallelProofBlocker { get; set; }
        public string NextParallelEdge { get; set; }
        public string CorrelationCapState { get; set; }
        public string FamilyCapState { get; set; }
        public string SelfRun24hState { get; set; }
        public string SelfRun24hBlocker { get; set; }
        public string SelfRun24hNextAction { get; set; }
        public string SelfRun24hStartedAtUtc { get; set; }
        public string SelfRun24hLastHealthyAtUtc { get; set; }
        public string PermanentAutonomyState { get; set; }
        public string PermanentAutonomyBlocker { get; set; }
        public string PermanentAutonomyNextAction { get; set; }
        public string PermanentAutonomyLastHealthyAtUtc { get; set; }
        public string PermanentAutonomyRecoveryOwner { get; set; }
        public string PermanentAutonomySafetySummary { get; set; }

        // ── CHANGE 105: Exit battle log fields ────────────────────────────────
        // Human-readable summary of all exit families evaluated at close.
        public string TrailingStopArmStatus { get; set; }  // updated every cycle: "NOT_ARMED: peak=0.03% < 0.05% min" | "ARMED: peak=X%, stop=Y%"
        public string ExitFamilySummary { get; set; }      // at close: "TRAILING:NOT_ARMED|INV_WEAK:NO|INV_STR:NO|MID:NO|HTE:FIRED"
        public decimal CaptureEfficiency { get; set; }     // realized PnL / peak favorable PnL (0 if peak=0)
        public string WhyHte { get; set; }
        public string WhyNotTrailing { get; set; }
        public string WhyNotInvalidation { get; set; }
        public string WhyNotDynamicExit { get; set; }
        public string WhyNotCaptureExit { get; set; }
        public string HteAlternativeVerdict { get; set; }
        public decimal HteRegretAfterClose { get; set; }
        public string CaptureDecayVerdict { get; set; }
        public string MicroTrailingVerdict { get; set; }
        public decimal CaptureGivebackPct { get; set; }

        // ── CHANGE 107: TG open/close identity validation ─────────────────────
        public string LastOpenSymbol { get; set; }     // symbol stored at EmitTradeOpen; validated at EmitTradeClose

        // ── CHANGE 108: Trailing stop diagnostics ─────────────────────────────
        public decimal TrailingStopArmPct { get; set; }   // arm threshold % (0.05%)
        public decimal TrailingStopFirePct { get; set; }  // fire threshold % of peak (75%)
        public bool TrailingStopArmed { get; set; }       // has peak exceeded arm threshold this session?
        public int TrailingStopCyclesArmed { get; set; }  // cycles elapsed since armed (0 if never)
        public decimal TrailingStopLastPeakPct { get; set; } // peak favorable at last cycle update

        // ── Predictive Exit Kernel fields ─────────────────────────────────────
        // Per-trade computed exit parameters (static fallback card; target/stop/max-hold now come
        // from the edge's own execution calibration, not per-trade dynamic prediction).
        // Replaces fixed constants with structure-based, ATR-calibrated values.
        public string PredictiveMarketRegime { get; set; }         // TRENDING_UP | TRENDING_DOWN | RANGING | CHOPPY | UNKNOWN
        public decimal PredictiveTargetPrice { get; set; }         // structure-based target price
        public decimal PredictiveInvalidationPrice { get; set; }   // structure-based stop price
        public decimal PredictiveTargetDistanceBps { get; set; }   // distance to target in bps
        public decimal PredictiveInvalidationDistanceBps { get; set; } // distance to stop in bps
        public decimal PredictiveRiskRewardRatio { get; set; }     // R:R ratio computed from levels
        public int PredictiveMaxHoldSec { get; set; }              // ATR-velocity + regime-adjusted max hold
        public int PredictiveTimeToTargetSec { get; set; }         // ATR-velocity estimated time to target
        public int PredictiveStallCheckSec { get; set; }           // 66% of time-to-target
        public decimal PredictiveStallThresholdBps { get; set; }   // 33% of target distance
        public decimal PredictiveTrailingArmBps { get; set; }      // 50% of target distance
        public decimal PredictiveDynamicTpPct { get; set; }        // per-trade computed TP %
        public decimal PredictiveDynamicSlPct { get; set; }        // per-trade computed SL % (negative)
        public decimal PredictiveAtrBps { get; set; }              // ATR at entry
        public string PredictiveQuality { get; set; }              // HIGH | MEDIUM | LOW | FALLBACK
        public string PredictiveExitSource { get; set; }           // STATIC_EDGE_EXIT_CARD | FALLBACK_CONSTANTS

        // ── Classification ───────────────────────────────────────────────────
        public string Classification { get; set; }
        public string ExactNextAction { get; set; }
        public string LastUpdatedUtc { get; set; }
        public string ExecutionSessionWriterState { get; set; }
        public string ExecutionSessionLastWriteUtc { get; set; }
        public int ExecutionSessionAgeSec { get; set; }
        public string ExecutionSessionWriterOwner { get; set; }
        public string ExecutionSessionWriterService { get; set; }
        public int ExecutionSessionWriterPid { get; set; }
        public string ExecutionSessionRefreshVerdict { get; set; }
        public string ExecutionSessionRefreshBlocker { get; set; }
        public string ExecutionSessionTraceLastMarker { get; set; }

        // ── Pending Telegram events (dispatched this cycle, then cleared) ────
        public List<PendingTradeEvent> PendingTradeEvents { get; set; }
    }

    // ────────────────────────────────────────────────────────────────────────────
    // PENDING TRADE EVENT
    // Generated during execution cycle, dispatched to Telegram, then cleared.
    // ────────────────────────────────────────────────────────────────────────────

    public sealed class PendingTradeEvent
    {
        // TRADE_OPEN | TRADE_PARTIAL_FILL | TRADE_CLOSE | TRADE_CANCEL | INCIDENT
        public string EventType { get; set; }
        public string Symbol { get; set; }
        public string Side { get; set; }
        public decimal EntryPrice { get; set; }
        public decimal ExitPrice { get; set; }
        public decimal ExecutedQty { get; set; }
        public decimal RemainingQty { get; set; }
        public decimal RealizedPnlUsdt { get; set; }
        public decimal RealizedPnlPct { get; set; }
        public string CloseReason { get; set; }
        public string SessionId { get; set; }
        public string IncidentType { get; set; }
        public string IncidentEffect { get; set; }
        public string IncidentNextAction { get; set; }

        // ── Observer perfection fields (lifecycle pairing + operator clarity) ──
        public decimal Notional { get; set; }           // USDT deployed at entry
        public string OpenedAtUtc { get; set; }         // When position was opened
        public string HoldDurationStr { get; set; }     // Human-readable hold time
        public double EntryIntelligenceScore { get; set; }  // EIS at entry
        public double EntryFragilityScore { get; set; }     // 1 - EIS
        public string EntryWhyThis { get; set; }        // Runtime explanation from entry
        public decimal PeakFavorablePct { get; set; }   // Peak unrealized gain during hold
        public string CloseQualityVerdict { get; set; } // OPTIMAL | OPTIMAL_ENOUGH | SUBOPTIMAL
        public string BetterCloseFamily { get; set; }   // TRAILING_STOP | INVALIDATION | NONE
        public string RuntimeMode { get; set; }         // TESTNET | LIVE

        // ── CHANGE 104: Entry forensics (on event for Telegram + replay analytics) ──
        public string WhyLong { get; set; }            // WHY_LONG explanation
        public string WhyShort { get; set; }           // WHY_SHORT explanation
        public string WhyNotLong { get; set; }         // WHY_NOT_LONG blocker
        public string WhyNotShort { get; set; }        // WHY_NOT_SHORT blocker
        public string SideDecisionChain { get; set; }  // STRATEGY=LONG|EXEC=BUY|TG=LONG|REASON=...
        public string RequestedTradeDirection { get; set; } // LONG | SHORT | NONE
        public string FinalSideDecision { get; set; } // LONG | SHORT | NO_TRADE
        public string OpenAction { get; set; } // BUY_TO_OPEN | SELL_TO_OPEN | NONE
        public string CloseAction { get; set; } // SELL_TO_CLOSE | BUY_TO_COVER | NONE
        public string PositionSideTruth { get; set; } // LONG_POSITION | SHORT_POSITION | NO_POSITION
        public string OpenOrderSide { get; set; } // BUY | SELL | NONE
        public string CloseOrderSide { get; set; } // SELL | BUY | NONE
        public string SideParityVerdict { get; set; }
        public string EntryEisClass { get; set; }      // STRONG | MODERATE | WEAK
        public decimal EntryRfFitSnapshot { get; set; } // rfFit at entry
        public decimal EntryVfFitSnapshot { get; set; } // vfFit at entry

        // ── CHANGE 105: Exit battle log (on TRADE_CLOSE event) ────────────────
        public string TrailingStopArmStatus { get; set; }  // trailing arm status at close
        public string ExitFamilySummary { get; set; }      // all 5 families evaluated: result summary
        public decimal CaptureEfficiency { get; set; }     // realized / peak (0 if peak=0)
    }

    // ────────────────────────────────────────────────────────────────────────────
    // EXECUTION CLIENT STATE
    // Health of the Binance testnet API client.
    // ────────────────────────────────────────────────────────────────────────────

    public sealed class ExecutionClientState
    {
        // CONFIGURED | NOT_CONFIGURED | AUTH_FAILURE | TRANSPORT_FAILURE
        // | TESTNET_GUARD_FAIL | DRY_RUN_ACKNOWLEDGED
        public string ClientStatus { get; set; }
        public bool Connected { get; set; }
        public bool TestnetGuardPass { get; set; }
        public bool DryRun { get; set; }
        public string ExactBlocker { get; set; }
        public string Classification { get; set; }
        public string LastCheckedUtc { get; set; }
    }

    // ────────────────────────────────────────────────────────────────────────────
    // BINANCE API RESPONSE TYPES
    // These are internal to the exchange client but surfaced for proof writing.
    // ────────────────────────────────────────────────────────────────────────────

    public sealed class BinanceOrderResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }

        // AUTH_FAILURE | TRANSPORT_FAILURE | EXCHANGE_REJECTION
        // | SYMBOL_NORMALIZATION_FAILURE | RATE_LIMIT | DRY_RUN | ORDER_ACCEPTED
        // | ORDER_FILLED | ORDER_CANCELED
        public string ErrorClass { get; set; }

        public long OrderId { get; set; }
        public string ClientOrderId { get; set; }
        public string Symbol { get; set; }
        public string Side { get; set; }

        // NEW | PARTIALLY_FILLED | FILLED | CANCELED | REJECTED | EXPIRED | UNKNOWN
        public string Status { get; set; }

        public decimal OrigQty { get; set; }
        public decimal ExecutedQty { get; set; }
        public decimal Price { get; set; }
        public decimal CummulativeQuoteQty { get; set; }
        public string Type { get; set; }
        public string TimeInForce { get; set; }
        public long TimeMs { get; set; }
        public long UpdateTimeMs { get; set; }

        public DateTime CreatedUtc { get; set; }
        public decimal VolumeAhead { get; set; }
        public DateTime LastQueueUpdateUtc { get; set; }
    }

    public sealed class BinanceUserTradeResult
    {
        public bool Success { get; set; }
        public string Symbol { get; set; }
        public long Id { get; set; }
        public long OrderId { get; set; }
        public decimal Price { get; set; }
        public decimal Qty { get; set; }
        public decimal QuoteQty { get; set; }
        public decimal RealizedPnl { get; set; }
        public decimal Commission { get; set; }
        public string CommissionAsset { get; set; }
        public long TimeMs { get; set; }
        public bool Buyer { get; set; }
        public bool Maker { get; set; }
    }

    public sealed class BinanceIncomeResult
    {
        public bool Success { get; set; }
        public string Symbol { get; set; }
        public string IncomeType { get; set; }
        public decimal Income { get; set; }
        public string Asset { get; set; }
        public long TimeMs { get; set; }
        public long TranId { get; set; }
    }

    public sealed class BinancePriceResult
    {
        public bool Success { get; set; }
        public string Symbol { get; set; }
        public decimal Price { get; set; }
        public string Error { get; set; }
    }

    public sealed class BinanceBookTickerResult
    {
        public bool Success { get; set; }
        public string Symbol { get; set; }
        public decimal BidPrice { get; set; }
        public decimal AskPrice { get; set; }
        public string Error { get; set; }
    }

    public sealed class BinanceConnectivityResult
    {
        public bool Connected { get; set; }
        public bool TestnetGuardPass { get; set; }
        public string Error { get; set; }
        public long ServerTimeMs { get; set; }
    }

    public sealed class BinanceLotSizeFilter
    {
        public bool Found { get; set; }
        public decimal MinQty { get; set; }
        public decimal MaxQty { get; set; }
        public decimal StepSize { get; set; }
        public decimal TickSize { get; set; }
        public decimal MinNotional { get; set; }
        public string Error { get; set; }
    }

    public sealed class BinanceFuturesSymbolInfo
    {
        public bool Success { get; set; }
        public string Symbol { get; set; }
        public string BaseAsset { get; set; }
        public string QuoteAsset { get; set; }
        public string Status { get; set; }
        public string ContractType { get; set; }
        public decimal MinQty { get; set; }
        public decimal MaxQty { get; set; }
        public decimal StepSize { get; set; }
        public decimal TickSize { get; set; }
        public decimal MinNotional { get; set; }
        public string Error { get; set; }
        // Populated only for dated (CURRENT_QUARTER/NEXT_QUARTER) contracts via
        // BinanceMainnetReadOnlyClient.GetActiveQuarterlyContracts -- exchangeInfo's own settlement
        // timestamp (epoch ms, UTC) for the cash-and-carry edge. Zero/unused for perpetuals.
        public long DeliveryDateMs { get; set; }
    }

    public sealed class BinanceAccountBalance
    {
        public string Asset { get; set; }
        public decimal Free { get; set; }
        public decimal Locked { get; set; }
        public decimal UnrealizedPnl { get; set; }
        public decimal MarginBalance { get; set; }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // FUTURES-SPECIFIC RESULT TYPES
    // ─────────────────────────────────────────────────────────────────────────

    public sealed class BinanceFuturesConfigResult
    {
        public bool Success { get; set; }
        public string Symbol { get; set; }
        public int Leverage { get; set; }
        public string Note { get; set; }
        public string Error { get; set; }
    }

    public sealed class BinanceFuturesPosition
    {
        public string Symbol { get; set; }
        public decimal PositionAmt { get; set; }
        public decimal EntryPrice { get; set; }
        public decimal UnrealizedProfit { get; set; }
        public decimal MarkPrice { get; set; }
        public decimal LiquidationPrice { get; set; }
        public int Leverage { get; set; }
        public bool HasOpenPosition { get; set; }
        public string Error { get; set; }
    }

    public sealed class BinanceCommissionRateResult
    {
        public bool Success { get; set; }
        public string Symbol { get; set; }
        public decimal MakerCommissionRate { get; set; }
        public decimal TakerCommissionRate { get; set; }
        public string Error { get; set; }
    }
}
