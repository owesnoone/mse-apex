using System.Collections.Generic;

namespace Apex.Domains.ExecutionRuntime
{
    // -------------------------------------------------------------------------
    // SUPPORTING CONTRACT (local to this namespace - not in Apex.Contracts
    // to avoid polluting the shared contract surface)
    // -------------------------------------------------------------------------

    internal sealed class PnlTruthRecord
    {
        public string SessionStatus { get; set; }
        public string OwnerSymbol { get; set; }
        public decimal BuyAvgPrice { get; set; }
        public decimal BuyExecutedQty { get; set; }
        public decimal BuyQuoteQty { get; set; }
        public decimal SellAvgPrice { get; set; }
        public decimal SellExecutedQty { get; set; }
        public decimal SellQuoteQty { get; set; }
        public decimal RealizedPnlUsdt { get; set; }
        public decimal RealizedPnlPct { get; set; }
        public string CloseReason { get; set; }
        public string LastUpdatedUtc { get; set; }
        public string WaveId { get; set; }
        public string SessionId { get; set; }
        public string Classification { get; set; }
        public string ExactNextAction { get; set; }
    }

    internal sealed class ExecutionDoctorStatus
    {
        public string SessionStatus { get; set; }
        public string ClientStatus { get; set; }
        public bool TestnetGuardPass { get; set; }
        public bool OwnerReady { get; set; }
        public bool CapitalAdmitted { get; set; }
        public List<string> ActiveIncidents { get; set; }
        public int IncidentCount { get; set; }
        public string ExactBlocker { get; set; }
        public string Classification { get; set; }
        public string LastCheckedUtc { get; set; }
    }

    public sealed class EconomicConsequenceEntry
    {
        public string SessionId { get; set; }
        public string ProofVerdict { get; set; }
        public string WaveId { get; set; }
        public string OwnerSymbol { get; set; }
        public decimal EntryPrice { get; set; }
        public decimal ExitPrice { get; set; }
        public decimal EntryQty { get; set; }
        public decimal ExitQty { get; set; }
        public decimal RealizedPnlUsdt { get; set; }
        public decimal RealizedPnlPct { get; set; }
        public string CloseReason { get; set; }
        public string ClosedAtUtc { get; set; }
        public string RecordedAtUtc { get; set; }
        // -- Sparse high-EV / expectation-vs-reality forensics --------------
        public double ExpectedMovePct { get; set; }
        public int ExpectedHoldTimeSec { get; set; }
        public double ActualMovePct { get; set; }
        public string ExpectationRealityGapClass { get; set; }
        public string CostResistanceClass { get; set; }
        public string UnderperformancePrimaryOwner { get; set; }
        public string OpenDecisionQuality { get; set; }
        public string CloseDecisionQuality { get; set; }
        public double EstimatedFullCostUsdt { get; set; }
        public double FullyLoadedPnlUsdt { get; set; }
        // INTELLIGENCE ASCENSION fields (mapped from session at close time):
        public double EntryRegimeFamilyFit { get; set; }
        public double EntryVolatilityFit { get; set; }
        public double EntryIntelligenceScore { get; set; }   // rfFit * vfFit at entry
        public decimal PeakFavorableUnrealizedPct { get; set; }  // max favorable % seen during hold
        // COGNITIVE OVERHAUL fields:
        public double EntryFragilityScore { get; set; }      // 1 - EIS; fragility at entry
        public string EntryWhyThis { get; set; }             // why this candidate was chosen
        public string OrderIntentVerdict { get; set; }
        public string RequestedExecutionStyle { get; set; }
        public string EffectiveExecutionStyle { get; set; }
        public string EntryOrderType { get; set; }
        public string EntryTimeInForce { get; set; }
        public bool EntryMakerAttempted { get; set; }
        public string EntryMakerResult { get; set; }
        public decimal SpreadSnapshotBps { get; set; }
        public decimal SlippageEstimateBps { get; set; }
        public int PartialFillCount { get; set; }
        public int CancelReplaceCount { get; set; }
        public int RepriceCount { get; set; }
        public string RepriceReason { get; set; }
        public decimal EstimatedExecutionCostUsdt { get; set; }
        public decimal RealizedExecutionCostUsdt { get; set; }
        public string ExactExecutionCostAttribution { get; set; }
        public string FillQualityVerdict { get; set; }
        public decimal ExpectedGrossMovePct { get; set; }
        public decimal ExpectedGrossMoveUsdt { get; set; }
        public decimal ExpectedFeeCostUsdt { get; set; }
        public decimal ExpectedSpreadCostUsdt { get; set; }
        public decimal ExpectedSlippageCostUsdt { get; set; }
        public decimal ExpectedRepriceDragUsdt { get; set; }
        public decimal ExpectedMakerMissCostUsdt { get; set; }
        public decimal ExpectedExitFamilyCostUsdt { get; set; }
        public decimal ExpectedFullyLoadedPnlUsdt { get; set; }
        public string FullyLoadedAdmissionVerdict { get; set; }
        public string MakerAdmissionVerdict { get; set; }
        public string MakerAdmissionBlocker { get; set; }
        public string MakerFillRealityVerdict { get; set; }
        public decimal MakerOnlyCostGross { get; set; }
        public decimal MakerFillProbability { get; set; }
        public decimal MakerWaitTimeRisk { get; set; }
        public int ExpectedEntryWaitSec { get; set; }
        public decimal LongMakerExpectedNetUsdt { get; set; }
        public string SurvivorLane { get; set; }
        public string MakerEligibilityVerdict { get; set; }
        public decimal FillProbabilityScore { get; set; }
        public string AdverseSelectionVerdict { get; set; }
        public string MakerVsTakerNoTradeVerdict { get; set; }
        public decimal LongScore { get; set; }
        public decimal ShortScore { get; set; }
        public decimal NoTradeScore { get; set; }
        public string FinalSideDecision { get; set; }
        public string OpenAction { get; set; }
        public string CloseAction { get; set; }
        public string PositionSideTruth { get; set; }
        public string DirectionalLifecycle { get; set; }
        public string OpenOrderSide { get; set; }
        public string CloseOrderSide { get; set; }
        public string SideParityVerdict { get; set; }
        public decimal LongExpectedFullyLoadedPnl { get; set; }
        public decimal ShortExpectedFullyLoadedPnl { get; set; }
        public decimal NoTradeProtectionValue { get; set; }
        public decimal LongRisk { get; set; }
        public decimal ShortRisk { get; set; }
        public decimal SideConfidence { get; set; }
        public decimal ShortOpenAvgPrice { get; set; }
        public decimal ShortCoverAvgPrice { get; set; }
        public decimal ShortOpenQuoteQty { get; set; }
        public decimal ShortCoverQuoteQty { get; set; }
        public decimal ShortTroughFavorableUnrealizedPct { get; set; }
        public decimal DirectionalFavorableUnrealizedPct { get; set; }
        public string SideFullyLoadedComparison { get; set; }
        public string SideSelectionVerdict { get; set; }
        public string ShortCounterfactualVerdict { get; set; }
        public string WhyHte { get; set; }
        public string WhyNotTrailing { get; set; }
        public string WhyNotInvalidation { get; set; }
        public string WhyNotDynamicExit { get; set; }
        public string WhyNotCaptureExit { get; set; }
        public string HteAlternativeVerdict { get; set; }
        public decimal HteRegretAfterClose { get; set; }
    }

    internal sealed class PortfolioExecutionState
    {
        public string PrimaryEdge { get; set; }
        public string PrimaryStatus { get; set; }
        public string SecondaryEdge { get; set; }
        public string SecondaryStatus { get; set; }
        public int ActiveEdgeCount { get; set; }
        public string MultiEdgeStatus { get; set; }
        public decimal PrimaryRealizedPnl { get; set; }
        public decimal SecondaryRealizedPnl { get; set; }
        public decimal PortfolioRealizedPnl { get; set; }
        public string CapitalSplit { get; set; }
        public string LastUpdatedUtc { get; set; }
    }

    public sealed class OosPriorityResult
    {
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
        public bool DataReady { get; set; }
        public int EstimatedCyclesToReady { get; set; }
        public string ExactMissingReason { get; set; }
        public string Blocker { get; set; }
        public string FailureReason { get; set; }
        public decimal LongOosScore { get; set; }
        public decimal ShortOosScore { get; set; }
        public string OosFinality { get; set; }
        public string NextOosAction { get; set; }
        public int HistoricalSampleCount { get; set; }
        public int OosSampleCount { get; set; }
        public string RequiredMoreDataIfLimited { get; set; }
        public int TrainSampleCount { get; set; }
        public int ValidationSampleCount { get; set; }
        public int RecentSampleCount { get; set; }
        public int RegimeSampleCount { get; set; }
        public string RescueVerdict { get; set; }
        public string FamilyCooldownStatus { get; set; }
        public string NextAction { get; set; }
    }

    public sealed class OosPriorityInput
    {
        public string EdgeId { get; set; }
        public string Symbol { get; set; }
        public string Side { get; set; }
        public string Horizon { get; set; }
        public decimal MoveToCostRatio { get; set; }
        public decimal EdgeScore { get; set; }
        public string CurrentBlocker { get; set; }
        public int HistoricalSampleCount { get; set; }
        public int TrainSampleCount { get; set; }
        public int ValidationSampleCount { get; set; }
        public int OosSampleCount { get; set; }
        public int RecentSampleCount { get; set; }
        public int RegimeSampleCount { get; set; }
        public decimal TrainEdge { get; set; }
        public decimal ValidationEdge { get; set; }
        public decimal OosEdge { get; set; }
        public decimal RecentEdge { get; set; }
        public decimal RegimeEdge { get; set; }
        public decimal CrossWindowConsistency { get; set; }
        public string OverfitRisk { get; set; }
        public string SideStability { get; set; }
        public bool DataReady { get; set; }
        public int EstimatedCyclesToReady { get; set; }
        public string ExactMissingReason { get; set; }
    }
}
