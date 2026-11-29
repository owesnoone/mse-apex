using System.Collections.Generic;

namespace Apex.Contracts
{
    // -----------------------------------------------------------------------
    // Top-level analytics bundle — all 11 cockpit outputs in one object.
    // Written into SYSTEM_STATE.json analytics_cockpit section on every Publish.
    // -----------------------------------------------------------------------
    public sealed class AnalyticsBundle
    {
        public OverviewCockpit Overview { get; set; }
        public DiscoveryCockpit Discovery { get; set; }
        public EdgeLifecycleCockpit EdgeLifecycle { get; set; }
        public ExecutionCockpit Execution { get; set; }
        public EconomicsCockpit Economics { get; set; }
        public EVRCockpit EVR { get; set; }
        public EVROwnerCourtCockpit EVROwnerCourt { get; set; }
        public BalanceCockpit Balance { get; set; }
        public DormantCourtCockpit DormantCourt { get; set; }
        public ThresholdTransparencyCockpit ThresholdTransparency { get; set; }
        public WhatMattersNowCockpit WhatMattersNow { get; set; }
        // Omega wave: 17 additional action cockpits (Phases 1-17)
        public OmegaBundle Omega { get; set; }
        // PostKill Recovery Master TZ: 18 cockpits (Phases 0-17)
        public PostKillBundle PostKill { get; set; }
        // Total Ideality Endgame: 17 cockpits (Phases 0-16)
        public TotalIdealityBundle TotalIdeality { get; set; }
        // Live Ascension Endgame: 16 cockpits (Phases 0-15)
        public LiveAscensionBundle LiveAscension { get; set; }
        // HTE Eradication / Exploit-Zone Ascension Wave: 17 cockpits (Phases 0-16)
        public HTEEradicationBundle HTEEradication { get; set; }
        // Omniscient Analytics / Expectation Precision / Edge-Discovery Domination Wave: 22 cockpits (Phases 0-21)
        public OmniscientAnalyticsBundle OmniscientAnalytics { get; set; }
        // Omniscient-to-Runtime Perfection / HTE Kill / Expectation Calibration Wave: 19 cockpits (Phases 0-18)
        public OmniRuntimePerfectionBundle OmniRuntimePerfection { get; set; }
        // Absolute Total Runtime Truth / Clean Repo / Fresh Analytics / Zero-Noise Telegram / Expectation Precision Wave: 20 cockpits (Phases 0-19)
        public TotalRuntimeTruthBundle TotalRuntimeTruth { get; set; }
        // Intelligence Ascension Wave: self-learning, trailing capture, invalidation-first, entry intelligence.
        public IntelligenceAscensionProof IntelligenceAscension { get; set; }
    }

    // -----------------------------------------------------------------------
    // 1. OVERVIEW COCKPIT — total machine summary
    // -----------------------------------------------------------------------
    public sealed class OverviewCockpit
    {
        public string MachineVerdict { get; set; }
        public string MonetizationMode { get; set; }
        public string OwnerSymbol { get; set; }
        public int ValidationPassed { get; set; }
        public int ValidationTotal { get; set; }
        public double ReplayExpectancy { get; set; }
        public double ReplayProfitFactor { get; set; }
        public int ReplayTradeCount { get; set; }
        public double LiveExpectancy { get; set; }
        public double LiveWinRate { get; set; }
        public int LiveTradeCount { get; set; }
        public double LiveTotalPnlUsdt { get; set; }
        public double CostBurdenTotal { get; set; }
        public string TopBlocker { get; set; }
        public string TopOpportunity { get; set; }
        public string OverviewVerdict { get; set; }
    }

    // -----------------------------------------------------------------------
    // 2. DISCOVERY COCKPIT — discovery pipeline state
    // -----------------------------------------------------------------------
    public sealed class DiscoveryCockpit
    {
        public DiscoveryCockpit()
        {
            this.CandidatesByTier = new Dictionary<string, int>();
        }

        public int TotalCandidates { get; set; }
        public int AliveCandidates { get; set; }
        public Dictionary<string, int> CandidatesByTier { get; set; }
        public string DiscoveryStrengthVerdict { get; set; }
        public string NarrowLoopVerdict { get; set; }
        public double NarrowLoopScore { get; set; }
        public double FalseAdmitRate { get; set; }
        public double ExplorationScore { get; set; }
        public int EVRGapCount { get; set; }
        public string DiscoveryVerdict { get; set; }
    }

    // -----------------------------------------------------------------------
    // 3. EDGE LIFECYCLE COCKPIT — owner edge health over time
    // -----------------------------------------------------------------------
    public sealed class EdgeLifecycleCockpit
    {
        public EdgeLifecycleCockpit()
        {
            this.CloseReasonBreakdown = new Dictionary<string, int>();
        }

        public string OwnerSymbol { get; set; }
        public int TotalLiveTrades { get; set; }
        public int PrimaryCloseLiveCount { get; set; }
        public int SecondaryCloseLiveCount { get; set; }
        public double BestCloseReasonExpectancy { get; set; }
        public double WorstCloseReasonExpectancy { get; set; }
        public string BestCloseReason { get; set; }
        public string WorstCloseReason { get; set; }
        public Dictionary<string, int> CloseReasonBreakdown { get; set; }
        public string EdgeHealthVerdict { get; set; }
        public double ClosesPerDay { get; set; }
        public double SpanHours { get; set; }
    }

    // -----------------------------------------------------------------------
    // 4. EXECUTION COCKPIT — execution decision quality
    // -----------------------------------------------------------------------
    public sealed class ExecutionCockpit
    {
        public ExecutionCockpit()
        {
            this.OpenDecisionBreakdown = new Dictionary<string, int>();
            this.CloseDecisionBreakdown = new Dictionary<string, int>();
        }

        public string SessionStatus { get; set; }
        public string MultiEdgeStatus { get; set; }
        public int CycleCount { get; set; }
        public int TradesWithQualityData { get; set; }
        public Dictionary<string, int> OpenDecisionBreakdown { get; set; }
        public Dictionary<string, int> CloseDecisionBreakdown { get; set; }
        public double OpenExactRate { get; set; }
        public double CloseExactRate { get; set; }
        public string ExecutionQualityVerdict { get; set; }
    }

    // -----------------------------------------------------------------------
    // 5. ECONOMICS COCKPIT — comprehensive P&L accounting
    // -----------------------------------------------------------------------
    public sealed class EconomicsCockpit
    {
        public EconomicsCockpit()
        {
            this.TopBlockers = new List<string>();
            this.TopOpportunities = new List<string>();
        }

        public double GrossExpectancy { get; set; }
        public double GrossProfitFactor { get; set; }
        public double GrossWinRate { get; set; }
        public double GrossTotalPnl { get; set; }
        public double NetExpectancy { get; set; }
        public double NetProfitFactor { get; set; }
        public double FullyLoadedExpectancy { get; set; }
        public double FullyLoadedTotalPnl { get; set; }
        public double CostStackTotal { get; set; }
        public double CostStackPerTrade { get; set; }
        public double FeeEstimate { get; set; }
        public double SpreadEstimate { get; set; }
        public int TradeCount { get; set; }
        public List<string> TopBlockers { get; set; }
        public List<string> TopOpportunities { get; set; }
        public string EconomicsVerdict { get; set; }
        public string PopulationId { get; set; }
        public int TotalLedgerCount { get; set; }
        public int ExcludedPreEraCount { get; set; }
        public string PopulationMethodologyNote { get; set; }
    }

    // -----------------------------------------------------------------------
    // 6. EVR COCKPIT — expectation vs reality gap analysis
    // -----------------------------------------------------------------------
    public sealed class EVRCockpit
    {
        public EVRCockpit()
        {
            this.GapClassBreakdown = new Dictionary<string, int>();
        }

        public int TotalEVRRecords { get; set; }
        public Dictionary<string, GapClassStat> GapClassBreakdown2 { get; set; }
        public Dictionary<string, int> GapClassBreakdown { get; set; }
        public int AccurateCount { get; set; }
        public int HoldBlindCount { get; set; }
        public int ExitBlindCount { get; set; }
        public int CostBlindCount { get; set; }
        public int ContextBlindCount { get; set; }
        public int TooPessimisticCount { get; set; }
        public int UnclassifiedCount { get; set; }
        public double AccurateRate { get; set; }
        public double HoldBlindRate { get; set; }
        public string DominantGapClass { get; set; }
        public string EVRVerdict { get; set; }
    }

    public sealed class GapClassStat
    {
        public int Count { get; set; }
        public double Rate { get; set; }
        public double TotalPnlImpact { get; set; }
    }

    // -----------------------------------------------------------------------
    // 7. EVR OWNER COURT — who owns each gap
    // -----------------------------------------------------------------------
    public sealed class EVROwnerCourtCockpit
    {
        public EVROwnerCourtCockpit()
        {
            this.OwnerBreakdown = new Dictionary<string, int>();
        }

        public int TotalRecords { get; set; }
        public Dictionary<string, int> OwnerBreakdown { get; set; }
        public int BadExitCount { get; set; }
        public int CostStackCount { get; set; }
        public int NoneCount { get; set; }
        public double BadExitRate { get; set; }
        public double CostStackRate { get; set; }
        public string DominantOwner { get; set; }
        public string CourtVerdict { get; set; }
        public string TopRemediationAction { get; set; }
    }

    // -----------------------------------------------------------------------
    // 8. BALANCE/ALLOCATOR COCKPIT — capital split efficiency
    // -----------------------------------------------------------------------
    public sealed class BalanceCockpit
    {
        public string PrimaryEdge { get; set; }
        public string SecondaryEdge { get; set; }
        public string CapitalSplit { get; set; }
        public string PrimaryStatus { get; set; }
        public string SecondaryStatus { get; set; }
        public double PrimaryRealizedPnl { get; set; }
        public double SecondaryRealizedPnl { get; set; }
        public double PrimaryExpectancy { get; set; }
        public double SecondaryExpectancy { get; set; }
        public double AllocatorEfficiency { get; set; }
        public string AllocatorVerdict { get; set; }
        public string SplitRecommendation { get; set; }
        public double SplitRegretUsdt { get; set; }
    }

    // -----------------------------------------------------------------------
    // 9. DORMANT SYMBOL COURT — universe gaps
    // -----------------------------------------------------------------------
    public sealed class DormantCourtCockpit
    {
        public DormantCourtCockpit()
        {
            this.ActiveSymbols = new List<string>();
            this.DormantCandidates = new List<string>();
        }

        public string OwnerSymbol { get; set; }
        public int UniverseSize { get; set; }
        public List<string> ActiveSymbols { get; set; }
        public List<string> DormantCandidates { get; set; }
        public int DormantCount { get; set; }
        public string DiscoveryGapVerdict { get; set; }
        public string NextDiscoveryAction { get; set; }
    }

    // -----------------------------------------------------------------------
    // 10. THRESHOLD TRANSPARENCY — policy gates and gaps
    // -----------------------------------------------------------------------
    public sealed class ThresholdTransparencyCockpit
    {
        public double ExpectancyPolicyFloor { get; set; }
        public double CurrentBlendedExpectancy { get; set; }
        public double EffectiveFloorExpectancy { get; set; }
        public string EffectiveFloorSource { get; set; }
        public double EffectiveFloorGap { get; set; }
        public double MonetizationGap { get; set; }
        public bool AbovePolicyFloor { get; set; }
        public double MaxDrawdownThreshold { get; set; }
        public double DrawdownThrottleThreshold { get; set; }
        public double CostResistanceBreakeven { get; set; }
        public double CurrentCostPerTrade { get; set; }
        public double TradesToRecoverPolicyGap { get; set; }
        public string ThresholdVerdict { get; set; }
        public string NextGateAction { get; set; }
        public string BlendedExpectancyNote { get; set; }
        public double LiveGrossExpectancy { get; set; }
        public int LiveGrossExpectancyCount { get; set; }
        public double LiveFullyLoadedExpectancy { get; set; }
        public int LiveFullyLoadedCount { get; set; }
        public string CleanRegimeId { get; set; }
        public string CleanRegimeStartedUtc { get; set; }
        public string CleanRegimeState { get; set; }
        public double CleanFullyLoadedExpectancy { get; set; }
        public int CleanFullyLoadedCount { get; set; }
        public double CleanGrossExpectancy { get; set; }
        public int CleanGrossExpectancyCount { get; set; }
        public double CleanPolicyFloorGap { get; set; }
        public bool CleanAbovePolicyFloor { get; set; }
    }

    // -----------------------------------------------------------------------
    // 11. WHAT MATTERS NOW — priority action list
    // -----------------------------------------------------------------------
    public sealed class WhatMattersNowCockpit
    {
        public WhatMattersNowCockpit()
        {
            this.Priorities = new List<PriorityAction>();
        }

        public List<PriorityAction> Priorities { get; set; }
        public string MachinePhase { get; set; }
        public string ImmediateAction { get; set; }
        public string WhatBlocksMainnet { get; set; }
    }

    public sealed class PriorityAction
    {
        public int Rank { get; set; }
        public string Issue { get; set; }
        public string Owner { get; set; }
        public string Action { get; set; }
        public string ImpactClass { get; set; }
    }
}
