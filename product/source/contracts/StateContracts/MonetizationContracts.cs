using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class OwnerMonetizationPack
    {
        public OwnerMonetizationPack()
        {
            this.ModeTransitions = new List<string>();
            this.ExploitReasons = new List<string>();
            this.HoldReasons = new List<string>();
            this.ThrottleReasons = new List<string>();
            this.DenyReasons = new List<string>();
            this.PersistenceRules = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string ExactOwnerId { get; set; }
        public string OwnerSymbol { get; set; }
        public string MonetizationMode { get; set; }
        public string ModeReason { get; set; }
        public string FreezeResumeState { get; set; }
        public bool OwnerPresent { get; set; }
        public bool CapitalAdmitted { get; set; }
        public bool ExploitActive { get; set; }
        public bool HoldActive { get; set; }
        public bool ThrottleActive { get; set; }
        public bool DenyActive { get; set; }
        public List<string> ModeTransitions { get; set; }
        public List<string> ExploitReasons { get; set; }
        public List<string> HoldReasons { get; set; }
        public List<string> ThrottleReasons { get; set; }
        public List<string> DenyReasons { get; set; }
        public List<string> PersistenceRules { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class LivePnlPack
    {
        public LivePnlPack()
        {
            this.PnlComponents = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string PnlTruthVerdict { get; set; }
        public string OwnerBoundId { get; set; }
        public double RealizedPnl { get; set; }
        public double SessionPnl { get; set; }
        public double DayPnl { get; set; }
        public double RollingPnl { get; set; }
        public double ExposureAdjustedPnl { get; set; }
        public double ExpectancyBasis { get; set; }
        public double ProfitFactorBasis { get; set; }
        public int TradeCountBasis { get; set; }
        public bool LiveTradesActive { get; set; }
        public bool PnlPositive { get; set; }
        public string PnlFreshnessVerdict { get; set; }
        public string PnlAuthorPath { get; set; }
        public List<string> PnlComponents { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ExecutionQualityPack
    {
        public ExecutionQualityPack()
        {
            this.QualitySignals = new List<string>();
            this.DegradationSignals = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string ExecutionQualityVerdict { get; set; }
        public double FillQualityScore { get; set; }
        public double SlippageBasis { get; set; }
        public double RejectionRateBasis { get; set; }
        public double LatencyBasis { get; set; }
        public double RouteHealthScore { get; set; }
        public double RealismScore { get; set; }
        public bool ExecutionSupportingMonetization { get; set; }
        public string RouteHealthVerdict { get; set; }
        public List<string> QualitySignals { get; set; }
        public List<string> DegradationSignals { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class OwnerDecayPack
    {
        public OwnerDecayPack()
        {
            this.DecaySignals = new List<string>();
            this.ActionTaken = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string DecayVerdict { get; set; }
        public double ExpectancyDrift { get; set; }
        public double ConfidenceDrift { get; set; }
        public double FragilityDrift { get; set; }
        public double LiveVsReplayGap { get; set; }
        public bool ExpectancyDecaying { get; set; }
        public bool FragilityRising { get; set; }
        public bool ConfidenceCollapsing { get; set; }
        public bool RegimeMismatch { get; set; }
        public bool ExecutionQualityCollapse { get; set; }
        public bool OwnerDecaying { get; set; }
        public string DecayAction { get; set; }
        public List<string> DecaySignals { get; set; }
        public List<string> ActionTaken { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class DamageContainmentPack
    {
        public DamageContainmentPack()
        {
            this.ThrottleTriggers = new List<string>();
            this.DenyTriggers = new List<string>();
            this.StopConditions = new List<string>();
            this.RecoveryConditions = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string DrawdownState { get; set; }
        public double LocalDrawdown { get; set; }
        public double RollingDrawdown { get; set; }
        public double MaxDrawdownBasis { get; set; }
        public double ExploitationDamageScore { get; set; }
        public bool ThrottleTriggered { get; set; }
        public bool DenyTriggered { get; set; }
        public bool StopLawActive { get; set; }
        public bool RecoveryConditionMet { get; set; }
        public string DamageContainmentVerdict { get; set; }
        public List<string> ThrottleTriggers { get; set; }
        public List<string> DenyTriggers { get; set; }
        public List<string> StopConditions { get; set; }
        public List<string> RecoveryConditions { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ExploitationPacingPack
    {
        public ExploitationPacingPack()
        {
            this.PacingReasons = new List<string>();
            this.PacingChangeConditions = new List<string>();
            this.AggressionCaps = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string PacingMode { get; set; }
        public string PacingVerdict { get; set; }
        public double ConfidencePacingFactor { get; set; }
        public double DamagePacingFactor { get; set; }
        public double LiquidityPacingFactor { get; set; }
        public double OpportunityPacingFactor { get; set; }
        public double EffectivePacingMultiplier { get; set; }
        public double AggressionCap { get; set; }
        public bool PacingCorrect { get; set; }
        public List<string> PacingReasons { get; set; }
        public List<string> PacingChangeConditions { get; set; }
        public List<string> AggressionCaps { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class MoneyEnginePack
    {
        public MoneyEnginePack()
        {
            this.AgreementSurfaces = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string MoneyEngineVerdict { get; set; }
        public string LawfulState { get; set; }
        public string NextAction { get; set; }
        public string MachineVerdict { get; set; }
        public string OwnerMonetizationVerdict { get; set; }
        public string FinalProfitEngineClass { get; set; }
        public string MonetizationMode { get; set; }
        public bool TrulyPrinting { get; set; }
        public bool ExploitLive { get; set; }
        public bool HoldLive { get; set; }
        public bool ThrottleLive { get; set; }
        public bool DenyLive { get; set; }
        public bool OwnerHealthy { get; set; }
        public bool ExecutionHealthy { get; set; }
        public bool DamageControlled { get; set; }
        public string Summary { get; set; }
        public List<string> AgreementSurfaces { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class MonetizationStatus
    {
        public string FinalClassification { get; set; }
        public string MonetizationMode { get; set; }
        public string MachineVerdict { get; set; }
        public string NextAction { get; set; }
        public string LawfulState { get; set; }
        public string LastRefreshUtc { get; set; }
        public OwnerMonetizationPack OwnerMonetization { get; set; }
        public LivePnlPack LivePnl { get; set; }
        public ExecutionQualityPack ExecutionQuality { get; set; }
        public OwnerDecayPack OwnerDecay { get; set; }
        public DamageContainmentPack DamageContainment { get; set; }
        public ExploitationPacingPack ExploitationPacing { get; set; }
        public MoneyEnginePack MoneyEngine { get; set; }
    }

    public sealed class LiveLedgerMetrics
    {
        public LiveLedgerMetrics()
        {
            this.PerSymbolEdges = new List<EdgeStrengthEntry>();
            this.CloseReasonDistribution = new List<string>();
            this.PerCloseReasonMetrics = new List<CloseReasonMetrics>();
            this.PerSessionMetrics = new List<SessionMetrics>();
            this.PostSurgeryPerSessionMetrics = new List<SessionMetrics>();
        }

        public int TradeCount { get; set; }
        public double TotalPnlUsdt { get; set; }
        public double DailyPnlUsdt { get; set; }
        public double Expectancy { get; set; }
        public double ProfitFactor { get; set; }
        public double WinRate { get; set; }
        public int PrimaryCloses { get; set; }
        public int SecondaryCloses { get; set; }
        public List<EdgeStrengthEntry> PerSymbolEdges { get; set; }
        public List<string> CloseReasonDistribution { get; set; }
        public string StrongestSymbol { get; set; }
        public string WeakestSymbol { get; set; }
        public double BestSymbolExpectancy { get; set; }
        public double WorstSymbolExpectancy { get; set; }
        public string BestCloseReason { get; set; }
        public string WorstCloseReason { get; set; }
        public double BestCloseReasonExpectancy { get; set; }
        public double WorstCloseReasonExpectancy { get; set; }
        public double ClosesPerDay { get; set; }
        public double PrimaryClosesPerDay { get; set; }
        public double SecondaryClosesPerDay { get; set; }
        public double SpanHours { get; set; }
        public int PostSurgeryTradeCount { get; set; }
        public double PostSurgeryExpectancy { get; set; }
        public double PostSurgeryProfitFactor { get; set; }
        public double PostSurgeryWinRate { get; set; }
        public int LegacyTradeCount { get; set; }
        public double LegacyExpectancy { get; set; }
        public double LegacyProfitFactor { get; set; }
        public string FutureEconomicsVerdict { get; set; }

        // Allocator intelligence — per-lane economics
        public double PrimaryExpectancy { get; set; }
        public double PrimaryProfitFactor { get; set; }
        public double PrimaryWinRate { get; set; }
        public double PrimaryTotalPnlUsdt { get; set; }
        public double SecondaryExpectancy { get; set; }
        public double SecondaryProfitFactor { get; set; }
        public double SecondaryWinRate { get; set; }
        public double SecondaryTotalPnlUsdt { get; set; }
        public double PrimaryContributionShare { get; set; }
        public double SecondaryContributionShare { get; set; }
        public double CapitalEfficiency { get; set; }
        public string AllocatorVerdict { get; set; }

        // Per-close-reason full metrics
        public List<CloseReasonMetrics> PerCloseReasonMetrics { get; set; }

        // Post-surgery close-reason and symbol analytics
        public string PostSurgeryBestSymbol { get; set; }
        public string PostSurgeryWorstSymbol { get; set; }
        public string PostSurgeryBestCloseReason { get; set; }
        public string PostSurgeryWorstCloseReason { get; set; }
        public double PostSurgeryDensity { get; set; }

        // Session-window analytics (Asia 0-8 UTC, Europe 8-16 UTC, US 16-24 UTC)
        public string BestSession { get; set; }
        public string WorstSession { get; set; }
        public List<SessionMetrics> PerSessionMetrics { get; set; }

        // Rolling-window analytics (last N trades for trend detection)
        public double Last5Expectancy { get; set; }
        public double Last5ProfitFactor { get; set; }
        public double Last5WinRate { get; set; }
        public double Last10Expectancy { get; set; }
        public double Last10ProfitFactor { get; set; }
        public double Last10WinRate { get; set; }
        public string TrendDirection { get; set; }

        // Post-surgery per-session detail metrics
        public List<SessionMetrics> PostSurgeryPerSessionMetrics { get; set; }
        public string PostSurgeryBestSession { get; set; }
        public string PostSurgeryWorstSession { get; set; }
    }

    public sealed class SessionMetrics
    {
        public string Session { get; set; }
        public int Closes { get; set; }
        public double TotalPnlUsdt { get; set; }
        public double Expectancy { get; set; }
        public double WinRate { get; set; }
        public double ProfitFactor { get; set; }
    }

    public sealed class CloseReasonMetrics
    {
        public string CloseReason { get; set; }
        public int Closes { get; set; }
        public double TotalPnlUsdt { get; set; }
        public double Expectancy { get; set; }
        public double WinRate { get; set; }
        public double ProfitFactor { get; set; }
    }

    public sealed class EdgeStrengthEntry
    {
        public string Symbol { get; set; }
        public int Closes { get; set; }
        public double TotalPnlUsdt { get; set; }
        public double Expectancy { get; set; }
        public double WinRate { get; set; }
        public double ProfitFactor { get; set; }
        public string EdgeClass { get; set; }
    }

    // ═══════════════════════════════════════════════════════════════
    // BRUTAL ECONOMIC ANALYTICS — Total Economic X-Ray Engine
    // Every dollar of gain/loss attributed to a cause. No fabrication.
    // ═══════════════════════════════════════════════════════════════

    public sealed class BrutalEconomicAnalytics
    {
        public BrutalEconomicAnalytics()
        {
            this.PerTradeForensics = new List<TradeForensicEntry>();
            this.CrossDimensional = new List<CrossDimensionalCell>();
            this.AllocatorSimulations = new List<AllocatorSimulationEntry>();
            this.RollingMomentum = new List<RollingMomentumEntry>();
            this.UnavailableMetrics = new List<string>();
        }

        public string AnalyticsTimestamp { get; set; }
        public string AnalyticsVersion { get; set; }

        // Layer A: Three-Tier Economics (Gross / Net-of-Fees / Fully-Loaded)
        public ThreeTierEconomics GrossEconomics { get; set; }
        public ThreeTierEconomics NetEconomics { get; set; }
        public ThreeTierEconomics FullyLoadedEconomics { get; set; }
        public double TotalEstimatedFeesUsdt { get; set; }
        public double TotalEstimatedSpreadCostUsdt { get; set; }
        public double FeeDragPct { get; set; }

        // Layer B: Per-Trade Forensics
        public List<TradeForensicEntry> PerTradeForensics { get; set; }

        // Layer C: Trade Economics Summary
        public double PayoffRatioGross { get; set; }
        public double PayoffRatioNet { get; set; }
        public double AvgWinGrossUsdt { get; set; }
        public double AvgLossGrossUsdt { get; set; }
        public double AvgWinNetUsdt { get; set; }
        public double AvgLossNetUsdt { get; set; }
        public double LargestWinUsdt { get; set; }
        public double LargestLossUsdt { get; set; }
        public double MedianGrossPnlUsdt { get; set; }
        public double MedianNetPnlUsdt { get; set; }

        // Layer D: Cross-Dimensional Heatmap
        public List<CrossDimensionalCell> CrossDimensional { get; set; }

        // Layer E: Streak and Drawdown
        public int CurrentStreak { get; set; }
        public int MaxWinStreak { get; set; }
        public int MaxLossStreak { get; set; }
        public double MaxDrawdownUsdt { get; set; }
        public double MaxDrawdownPct { get; set; }
        public double CurrentDrawdownUsdt { get; set; }
        public int TradesSincePeak { get; set; }

        // Layer F: Hold Time Proxy
        public double AvgSessionDurationMin { get; set; }
        public double AvgWinnerDurationMin { get; set; }
        public double AvgLoserDurationMin { get; set; }

        // Layer G: Allocator Simulations
        public List<AllocatorSimulationEntry> AllocatorSimulations { get; set; }

        // Layer H: Rolling Momentum Windows
        public List<RollingMomentumEntry> RollingMomentum { get; set; }

        // Layer I: Post-Surgery Three-Tier
        public ThreeTierEconomics PostSurgeryGross { get; set; }
        public ThreeTierEconomics PostSurgeryNet { get; set; }
        public ThreeTierEconomics PostSurgeryFullyLoaded { get; set; }

        // Layer J: Data Honesty
        public List<string> UnavailableMetrics { get; set; }
        public string DataHonestyVerdict { get; set; }
    }

    public sealed class ThreeTierEconomics
    {
        public string Tier { get; set; }
        public int TradeCount { get; set; }
        public double TotalPnlUsdt { get; set; }
        public double Expectancy { get; set; }
        public double ProfitFactor { get; set; }
        public double WinRate { get; set; }
        public int WinCount { get; set; }
        public int LossCount { get; set; }
        public double SumWinsUsdt { get; set; }
        public double SumLossesUsdt { get; set; }
    }

    public sealed class TradeForensicEntry
    {
        public int TradeNumber { get; set; }
        public string Symbol { get; set; }
        public string Lane { get; set; }
        public string CloseReason { get; set; }
        public string Session { get; set; }
        public double EntryPrice { get; set; }
        public double ExitPrice { get; set; }
        public double Qty { get; set; }
        public double NotionalUsdt { get; set; }
        public double GrossPnlUsdt { get; set; }
        public double EstimatedFeeUsdt { get; set; }
        public double EstimatedSpreadCostUsdt { get; set; }
        public double NetPnlUsdt { get; set; }
        public double FullyLoadedPnlUsdt { get; set; }
        public double GrossPnlPct { get; set; }
        public double NetPnlPct { get; set; }
        public double FeeDragOnThisTradeUsdt { get; set; }
        public double SessionDurationMin { get; set; }
        public double CumulativeGrossPnlUsdt { get; set; }
        public double CumulativeNetPnlUsdt { get; set; }
        public string ClosedAtUtc { get; set; }
        public bool IsPostSurgery { get; set; }
        public double ExecutionDrag { get; set; }
    }

    public sealed class CrossDimensionalCell
    {
        public string Dimension { get; set; }
        public string Key1 { get; set; }
        public string Key2 { get; set; }
        public int Closes { get; set; }
        public double GrossExpectancy { get; set; }
        public double NetExpectancy { get; set; }
        public double GrossPnlUsdt { get; set; }
        public double NetPnlUsdt { get; set; }
        public double WinRate { get; set; }
        public double ProfitFactor { get; set; }
    }

    public sealed class AllocatorSimulationEntry
    {
        public string SplitLabel { get; set; }
        public double PrimaryWeight { get; set; }
        public double SecondaryWeight { get; set; }
        public double SimulatedGrossExpectancy { get; set; }
        public double SimulatedNetExpectancy { get; set; }
        public double SimulatedGrossTotalPnlUsdt { get; set; }
        public double SimulatedNetTotalPnlUsdt { get; set; }
        public string Verdict { get; set; }
    }

    public sealed class RollingMomentumEntry
    {
        public string Window { get; set; }
        public int TradeCount { get; set; }
        public double GrossExpectancy { get; set; }
        public double NetExpectancy { get; set; }
        public double GrossProfitFactor { get; set; }
        public double NetProfitFactor { get; set; }
        public double WinRate { get; set; }
        public string Momentum { get; set; }
    }

    // ═══════════════════════════════════════════════════════════════
    // TOTAL STRENGTHENING ANALYTICS — Master Economic Cockpit
    // ═══════════════════════════════════════════════════════════════

    public sealed class TotalStrengtheningAnalytics
    {
        public TotalStrengtheningAnalytics()
        {
            this.WeaknessMap = new List<WeaknessEntry>();
            this.PerSymbolScoreboard = new List<SymbolScorecard>();
            this.CostStackBySymbol = new List<CostBurdenEntry>();
            this.CostStackByLane = new List<CostBurdenEntry>();
            this.CostStackBySession = new List<CostBurdenEntry>();
            this.CostStackByCloseReason = new List<CostBurdenEntry>();
            this.LaneEconomics = new List<LaneEconomicsEntry>();
            this.AllocatorSimulations = new List<AllocatorSimulationEntry>();
            this.LeverageSimulations = new List<LeverageSimulationEntry>();
            this.ContextScoreboard = new List<ContextScoreEntry>();
            this.CostStackByOrderStyle = new List<CostBurdenEntry>();
            this.CostStackByContext = new List<CostBurdenEntry>();
            this.UnifiedEdgePoolSnapshot = new List<UnifiedEdgeEntry>();
            this.UnifiedEdgeExecutionPriorityTop = new List<string>();
            this.TopBlockers = new List<string>();
            this.TopOpportunities = new List<string>();
        }

        public string Timestamp { get; set; }
        public string Version { get; set; }

        // Phase 0 — Baseline
        public string MachineVerdict { get; set; }
        public int ValidationPass { get; set; }
        public int ValidationFail { get; set; }
        public string AllocatorVerdict { get; set; }
        public string MonetizationMode { get; set; }
        public string TrendDirection { get; set; }
        public string CurrentSplit { get; set; }
        public int TotalTrades { get; set; }
        public int PostSurgeryTrades { get; set; }

        // Phase 1 — Weakness Map
        public List<WeaknessEntry> WeaknessMap { get; set; }
        public string WeaknessMapVerdict { get; set; }

        // Phase 2 — Discovery
        public int DiscoveryUniverseSize { get; set; }
        public int DiscoveryFamilyCount { get; set; }
        public int DiscoveryRegimeCount { get; set; }
        public int DiscoverySessionCount { get; set; }
        public int DiscoveryMotifCount { get; set; }
        public string DiscoveryVerdict { get; set; }

        // Phase 3 — Family Map
        public int FamiliesExplored { get; set; }
        public int FamiliesViable { get; set; }
        public double FamilyContributionShare { get; set; }
        public string FamilyDragOwner { get; set; }
        public string FamilyMapVerdict { get; set; }

        // Phase 4 — Execution Quality
        public double FillRate { get; set; }
        public double AvgFillLatencyMs { get; set; }
        public double AvgCloseLatencyMs { get; set; }
        public double ExecutionQualityScore { get; set; }
        public string ExecutionDragOwner { get; set; }
        public string ExecutionVerdict { get; set; }

        // Phase 4B — Execution Style (Maker/Taker)
        public double MakerCaptureRate { get; set; }
        public double TakerCaptureRate { get; set; }
        public double MakerSavingsUsdt { get; set; }
        public double MakerMissedAlphaCostUsdt { get; set; }
        public double TakerFeeBurdenUsdt { get; set; }
        public string BestExecutionStyle { get; set; }
        public string ExecutionStyleBlockerOwner { get; set; }
        public string ExecutionStyleVerdict { get; set; }

        // Phase 4C — BNB Fee-Drag Reduction
        public double EstimatedBnbSavingsUsdt { get; set; }
        public double BnbReserveFloorUsdt { get; set; }
        public double BnbExhaustionRiskPct { get; set; }
        public string BnbFeeModeBlockerOwner { get; set; }
        public string BnbFeeModeVerdict { get; set; }

        // Phase 5 — Cost Stack
        public double DirectCostTotalUsdt { get; set; }
        public double IndirectCostTotalUsdt { get; set; }
        public double CostBurdenPct { get; set; }
        public string LargestCostOwner { get; set; }
        public List<CostBurdenEntry> CostStackBySymbol { get; set; }
        public List<CostBurdenEntry> CostStackByLane { get; set; }
        public List<CostBurdenEntry> CostStackBySession { get; set; }
        public List<CostBurdenEntry> CostStackByCloseReason { get; set; }
        public List<CostBurdenEntry> CostStackByOrderStyle { get; set; }
        public List<CostBurdenEntry> CostStackByContext { get; set; }
        public double OpportunityCostUsdt { get; set; }
        public double ChurnCostUsdt { get; set; }
        public string CostStackVerdict { get; set; }

        // Phase 6 — Trade Economics
        public string TradeEconomicsGrossVerdict { get; set; }
        public string TradeEconomicsNetVerdict { get; set; }
        public string TradeEconomicsBlockerOwner { get; set; }
        public double MedianPnlUsdt { get; set; }
        public double LargestWinUsdt { get; set; }
        public double LargestLossUsdt { get; set; }
        public double AvgWinUsdt { get; set; }
        public double AvgLossUsdt { get; set; }
        public double TradeQualityScore { get; set; }
        public string TradeEconomicsVerdict { get; set; }

        // Phase 7 — Edge Economics
        public List<SymbolScorecard> PerSymbolScoreboard { get; set; }
        public string EdgeEconomicsVerdict { get; set; }

        // Phase 7B — Kill/Promote
        public string KillPromoteVerdict { get; set; }

        // Phase 8 — Context Routing
        public List<ContextScoreEntry> ContextScoreboard { get; set; }
        public string BestContext { get; set; }
        public string WorstContext { get; set; }
        public string ContextRoutingVerdict { get; set; }

        // Phase 9 — Lane/Portfolio
        public List<LaneEconomicsEntry> LaneEconomics { get; set; }
        public double PortfolioSynergyScore { get; set; }
        public double DeadCapitalRatio { get; set; }
        public string LaneVerdict { get; set; }

        // Phase 10 — Allocator Intelligence
        public List<AllocatorSimulationEntry> AllocatorSimulations { get; set; }
        public string BestSimulatedSplit { get; set; }
        public double SplitRegretUsdt { get; set; }
        public double AllocatorConfidenceScore { get; set; }
        public string AllocatorBlockerOwner { get; set; }
        public string AllocatorIntelligenceVerdict { get; set; }

        // Phase 11 — Split Reform
        public string SplitCurrentLabel { get; set; }
        public string SplitBestLabel { get; set; }
        public double SplitRegretPnlUsdt { get; set; }
        public double SplitRegretDrawdownUsdt { get; set; }
        public double SplitConfidence { get; set; }
        public string SplitReformBlockerOwner { get; set; }
        public string SplitReformVerdict { get; set; }

        // Phase 11C — Unified Edge Migration (dual-write, no execution cutover yet)
        public List<UnifiedEdgeEntry> UnifiedEdgePoolSnapshot { get; set; }
        public int UnifiedEdgePoolCount { get; set; }
        public int UnifiedEdgeActiveCount { get; set; }
        public int UnifiedEdgeSuppressCount { get; set; }
        public int UnifiedEdgeKillCount { get; set; }
        public int UnifiedEdgeShadowCount { get; set; }
        public string UnifiedEdgePoolVerdict { get; set; }
        public string UnifiedEdgeAllocatorMode { get; set; }
        public string UnifiedEdgeExecutionPrioritySource { get; set; }
        public List<string> UnifiedEdgeExecutionPriorityTop { get; set; }
        public string UnifiedEdgeExecutionPriorityVerdict { get; set; }
        public string UnifiedEdgeMigrationVerdict { get; set; }

        // Phase 12 — Leverage Analytics
        public List<LeverageSimulationEntry> LeverageSimulations { get; set; }
        public string LeverageVerdict { get; set; }

        // Phase 12 — Monetization Strength
        public double ExploitConfidence { get; set; }
        public double ExploitFragility { get; set; }
        public double ExploitDecay { get; set; }
        public double CurrentEconomicMomentum { get; set; }
        public string MonetizationBlockerOwner { get; set; }
        public string MonetizationStrengthVerdict { get; set; }

        // Phase 14 — Discovery/Factory/Court
        public int BranchesExplored { get; set; }
        public int BranchesAdmitted { get; set; }
        public int BranchesDenied { get; set; }
        public int ZombieBranchCount { get; set; }
        public double ChallengerBirthRate { get; set; }
        public double ChallengerDeathRate { get; set; }
        public double ChallengerPromotionRate { get; set; }
        public double DiscoveryNoiseRatio { get; set; }
        public double DiscoveryDeadWeightRatio { get; set; }
        public string UpstreamBlockerOwner { get; set; }
        public string DiscoveryFactoryCourtVerdict { get; set; }

        // Phase 15 — Missed Opportunity
        public int MissedTradeCount { get; set; }
        public int DeniedTradesPositiveMove { get; set; }
        public int DeniedTradesNegativeMove { get; set; }
        public double EstimatedMissedAlphaUsdt { get; set; }
        public double EstimatedAvoidedLossUsdt { get; set; }
        public string MissedOpportunityBlockerOwner { get; set; }
        public string MissedOpportunityVerdict { get; set; }
        public double TotalExecutionDragUsdt { get; set; }
        public int ShadowActiveCount { get; set; }

        // Phase 15 — Truth Unity
        public string TruthUnityVerdict { get; set; }

        // Phase 16 — Dashboards
        public List<string> TopBlockers { get; set; }
        public List<string> TopOpportunities { get; set; }

        // Phase 18/19 — Gates
        public string Gate24hVerdict { get; set; }
        public string Gate7dVerdict { get; set; }

        // Final
        public string CurrentLawfulState { get; set; }
        public string NextAction { get; set; }
        public string FinalVerdict { get; set; }

        // ═══ ASCENSION PHASES ═══

        // Ascension Phase 1 — Analytics Thickness
        public string AnalyticsThicknessVerdict { get; set; }
        public string ThinnestMetricOwner { get; set; }
        public int ConfidenceThicknessTradeCount { get; set; }
        public double ConfidenceThicknessScore { get; set; }
        public bool ThinnessBlocksAdmission { get; set; }
        public bool ThinnessBlocksLaneActivation { get; set; }
        public bool ThinnessBlocksCapitalNearReady { get; set; }

        // Ascension Phase 2 — CI95-First Confidence Law
        public double CI95LowExpectancy { get; set; }
        public double CI95HighExpectancy { get; set; }
        public string CI95LowOwnerVerdict { get; set; }
        public string CI95LowBlockerOwner { get; set; }
        public string CI95CrossingRequired { get; set; }

        // Ascension Phase 3 — Execution Realism
        public double ExecutionRealismScore { get; set; }
        public string ExecutionRealismVerdict { get; set; }
        public string ExecutionRealismBlockerOwner { get; set; }
        public string ExecutionRealismDeficiency { get; set; }

        // Ascension Phase 4 — Live Adjudication
        public string LiveAdjudicationVerdict { get; set; }
        public string AdjudicationBlockerDecomposition { get; set; }
        public string AdjudicationRetryConsequence { get; set; }
        public string AdjudicationProveOrReplaceConsequence { get; set; }

        // Ascension Phase 5 — Same-Candidate Retry
        public string SameCandidateRetryVerdict { get; set; }
        public bool RetryEligible { get; set; }
        public int RetryCount { get; set; }
        public int RetryLimit { get; set; }
        public string RetryConfidenceEvidence { get; set; }
        public string RetryRealismEvidence { get; set; }
        public string RetryDenialReason { get; set; }

        // Ascension Phase 6 — Prove-or-Replace
        public string ProveOrReplaceVerdict { get; set; }
        public bool HardModeTriggered { get; set; }
        public string SurvivalEvidence { get; set; }
        public string ReplacementEvidence { get; set; }

        // Ascension Phase 7 — Second-Owner Admission
        public string SecondOwnerCourtVerdict { get; set; }
        public string SecondOwnerDenialFamilyPack { get; set; }
        public bool SecondOwnerConfidenceBlocking { get; set; }
        public bool SecondOwnerRealismBlocking { get; set; }
        public bool SecondOwnerNearerThanBaseline { get; set; }

        // Ascension Phase 8 — Second-Lane Activation
        public string SecondLaneVerdict { get; set; }
        public string SecondLaneDenialReason { get; set; }
        public bool SecondLaneDensityBlocking { get; set; }
        public bool SecondLaneMonetizationBlocking { get; set; }

        // Ascension Phase 9 — Trust-or-Failure Capital
        public string TrustOrFailureCapitalVerdict { get; set; }
        public string CapitalGapOwner { get; set; }
        public string StrongerRunRequired { get; set; }
        public double CapitalGapScore { get; set; }

        // Ascension Phase 10 — Monetization Ascension
        public string MonetizationAscensionVerdict { get; set; }

        // Ascension Phase 11 — Near-Ready Confidence Gate
        public string NearReadyConfidenceGateVerdict { get; set; }
        public string Readiness24hVerdict { get; set; }
        public string Readiness7dVerdict { get; set; }

        // Ascension Phase 12 — Maturity Gate
        public string MaturityGateVerdict { get; set; }
        public int MaturityGateStrongCount { get; set; }

        // Ascension Phase 13 — Preservation
        public string PreservationVerdict { get; set; }

        // Ascension Final
        public string AscensionFinalState { get; set; }
        public string AscensionNextAction { get; set; }

        // ═══ SUPREME PHASES — TOTAL PREDATORY ASCENSION ═══

        // Supreme Phase 0 — Baseline Refreeze
        public string SupremeBaselineVerdict { get; set; }

        // Supreme Phase 1 — Gross Edge Restoration Court
        public double SupremeGrossExpectancy { get; set; }
        public double SupremeNetExpectancy { get; set; }
        public double SupremeFullyLoadedExpectancy { get; set; }
        public double SupremeHitRate { get; set; }
        public double SupremePayoffRatio { get; set; }
        public double SupremeAvgWinUsdt { get; set; }
        public double SupremeAvgLossUsdt { get; set; }
        public double SupremePostSurgeryGrossEdge { get; set; }
        public double SupremeRolling5Edge { get; set; }
        public double SupremeRolling10Edge { get; set; }
        public double SupremeRolling20Edge { get; set; }
        public string SupremeEdgeRegimeClass { get; set; }
        public string SupremeGrossEdgeBlockerOwner { get; set; }
        public string SupremeGrossEdgeCourtVerdict { get; set; }

        // Supreme Phase 2 — Cost/Execution Domination
        public double SupremeTotalCostDragUsdt { get; set; }
        public double SupremeStrategyWeaknessShare { get; set; }
        public double SupremeCostDragShare { get; set; }
        public string SupremeWorstExecutionSurface { get; set; }
        public string SupremeCostExecutionVerdict { get; set; }

        // Supreme Phase 3 — Predatory Execution Scaling
        public string SupremePredatorySafeSurfaces { get; set; }
        public string SupremePredatoryForbiddenSurfaces { get; set; }
        public string SupremePredatoryScalingVerdict { get; set; }

        // Supreme Phase 5 — CI95 Crossing Exact
        public double SupremeCI95Gap { get; set; }
        public string SupremeCI95ExactBlockerOwner { get; set; }
        public string SupremeCI95Verdict { get; set; }

        // Supreme Phase 6 — Retry Rejudication
        public string SupremeRetryVerdict { get; set; }

        // Supreme Phase 7 — Prove-or-Replace Max
        public string SupremeProveOrReplaceVerdict { get; set; }

        // Supreme Phase 8 — Second-Owner Breakthrough
        public string SupremeSecondOwnerVerdict { get; set; }
        public string SupremeSecondOwnerPassCondition { get; set; }

        // Supreme Phase 9 — Second-Lane Breakthrough
        public string SupremeSecondLaneVerdict { get; set; }

        // Supreme Phase 10 — Monetization
        public string SupremeMonetizationVerdict { get; set; }
        public double SupremeExploitConfidence { get; set; }
        public double SupremeExploitFragility { get; set; }

        // Supreme Phase 11 — Capital
        public string SupremeCapitalVerdict { get; set; }
        public double SupremeCapitalGapScore { get; set; }

        // Supreme Phase 12 — 24h/7d
        public string SupremeReadiness24hVerdict { get; set; }
        public string SupremeReadiness7dVerdict { get; set; }

        // Supreme Phase 13 — Maturity
        public string SupremeMaturityVerdict { get; set; }
        public int SupremeMaturityStrongCount { get; set; }

        // Supreme Phase 14 — Preservation
        public string SupremePreservationVerdict { get; set; }

        // Supreme Final
        public string SupremeFinalState { get; set; }
        public string SupremeNextAction { get; set; }

        // ═══ IDEAL ALL-SURFACES DOMINATION OMEGA PROPERTIES ═══

        // Phase 0 — Ideal Baseline
        public string IdealBaselineVerdict { get; set; }
        public string IdealBaselineClassification { get; set; }

        // Phase 1 — Blocker Sovereignty
        public string IdealBlockerSovereigntyVerdict { get; set; }
        public string IdealGrossEdgeBlockerOwner { get; set; }
        public string IdealNetEdgeBlockerOwner { get; set; }
        public string IdealFullyLoadedEdgeBlockerOwner { get; set; }
        public string IdealCI95BlockerOwner { get; set; }
        public string IdealSecondOwnerBlockerOwner { get; set; }
        public string IdealSecondLaneBlockerOwner { get; set; }
        public string IdealMonetizationBlockerOwner { get; set; }
        public string Ideal24hBlockerOwner { get; set; }
        public string Ideal7dBlockerOwner { get; set; }
        public string IdealWeakestSymbolOwner { get; set; }
        public string IdealWeakestSessionOwner { get; set; }
        public string IdealWeakestCloseReasonOwner { get; set; }
        public string IdealWorstExecutionCostSurface { get; set; }
        public string IdealWorstCaptureLossOwner { get; set; }
        public string IdealWorstConfidenceThicknessOwner { get; set; }

        // Phase 2 — Gross Edge
        public string IdealEdgeRegimeClass { get; set; }
        public string IdealGrossEdgeVerdict { get; set; }
        public double IdealRolling3Edge { get; set; }
        public string IdealGrossEdgeBySymbol { get; set; }
        public string IdealKillList { get; set; }
        public string IdealScaleList { get; set; }

        // Phase 3 — Execution / Cost
        public double IdealFeeBurdenUsdt { get; set; }
        public double IdealSpreadBurdenUsdt { get; set; }
        public double IdealCaptureRatio { get; set; }
        public double IdealCostDragPct { get; set; }
        public string IdealExecutionCostVerdict { get; set; }

        // Phase 4 — Predatory Scaling
        public string IdealScalingVerdict { get; set; }
        public string IdealSafeSurfaces { get; set; }
        public string IdealForbiddenSurfaces { get; set; }
        public string IdealScaleRulesText { get; set; }

        // Phase 5 — Analytics Thickness
        public string IdealAnalyticsThicknessVerdict { get; set; }
        public int IdealEvidenceRequired { get; set; }

        // Phase 6 — CI95
        public double IdealCI95Low { get; set; }
        public double IdealCI95High { get; set; }
        public double IdealCI95Gap { get; set; }
        public string IdealCI95Verdict { get; set; }
        public string IdealCI95BlockerExact { get; set; }

        // Phase 7 — Retry
        public string IdealRetryVerdict { get; set; }

        // Phase 8 — Prove or Replace
        public string IdealProveOrReplaceVerdict { get; set; }
        public string IdealKillCandidates { get; set; }

        // Phase 9 — Second Owner
        public string IdealSecondOwnerVerdict { get; set; }
        public string IdealSecondOwnerPassCondition { get; set; }

        // Phase 10 — Second Lane
        public string IdealSecondLaneVerdict { get; set; }

        // Phase 11 — Monetization
        public string IdealMonetizationVerdict { get; set; }
        public double IdealExploitConfidence { get; set; }

        // Phase 12 — Capital
        public string IdealCapitalVerdict { get; set; }
        public double IdealCapitalGapScore { get; set; }

        // Phase 13 — 24H / 7D
        public string IdealReadiness24hVerdict { get; set; }
        public string IdealReadiness7dVerdict { get; set; }

        // Phase 14 — Maturity
        public string IdealMaturityVerdict { get; set; }
        public int IdealMaturityStrongCount { get; set; }

        // Phase 15 — Preservation
        public string IdealPreservationVerdict { get; set; }

        // Final
        public string IdealFinalState { get; set; }
        public string IdealNextAction { get; set; }

        // ═══ TOTAL IDEAL EVERYTHING OMEGA — PHASES 0..16 ═══
        // Phase 0 — Total Baseline Refreeze
        public string TotalIdealBaselineVerdict { get; set; }
        public string TotalIdealBaselineClassification { get; set; }

        // Phase 1 — Total Blocker Map Sovereignty (20 exact owners)
        public string TotalBlockerMapVerdict { get; set; }
        public string TotalGrossEdgeBlockerOwner2 { get; set; }
        public string TotalNetEdgeBlockerOwner2 { get; set; }
        public string TotalFullyLoadedEdgeBlockerOwner2 { get; set; }
        public string TotalCI95BlockerOwner2 { get; set; }
        public string TotalRetryBlockerOwner { get; set; }
        public string TotalSecondOwnerBlockerOwner2 { get; set; }
        public string TotalSecondLaneBlockerOwner2 { get; set; }
        public string TotalMonetizationBlockerOwner2 { get; set; }
        public string TotalCapitalBlockerOwner2 { get; set; }
        public string Total24hBlockerOwner2 { get; set; }
        public string Total7dBlockerOwner2 { get; set; }
        public string TotalWorstSymbolOwner2 { get; set; }
        public string TotalWorstSessionOwner2 { get; set; }
        public string TotalWorstCloseReasonOwner2 { get; set; }
        public string TotalWorstLaneOwner { get; set; }
        public string TotalWorstExecutionCostOwner2 { get; set; }
        public string TotalWorstCaptureLossOwner2 { get; set; }
        public string TotalWorstDiscoveryOwner { get; set; }
        public string TotalWorstFactoryOwner { get; set; }
        public string TotalWorstCourtOwner { get; set; }

        // Phase 2 — Analytics Empire Ascension
        public double TotalAnalyticsDecisionPowerScore { get; set; }
        public double TotalAnalyticsStabilityScore { get; set; }
        public double TotalAnalyticsRoutingScore { get; set; }
        public double TotalAnalyticsEdgeScore { get; set; }
        public double TotalAnalyticsCapitalScore { get; set; }
        public string TotalAnalyticsRemainingThinOwner { get; set; }
        public string TotalAnalyticsVerdict { get; set; }

        // Phase 3 — Edge Quality Domination
        public string TotalEdgeClassXrp { get; set; }
        public string TotalEdgeClassNear { get; set; }
        public string TotalEdgeClassLink { get; set; }
        public string TotalEdgeClassAda { get; set; }
        public string TotalEdgeQualityVerdict { get; set; }

        // Phase 4 — Discovery / Factory / Court Quality
        public double TotalDiscoveryQualityScore { get; set; }
        public double TotalDiscoveryNoiseRatio2 { get; set; }
        public double TotalFactoryDeadWeightRatio2 { get; set; }
        public double TotalCourtPrecisionRatio { get; set; }
        public string TotalDiscoveryFactoryCourtVerdict2 { get; set; }

        // Phase 5 — Execution / Cost / Capture Domination
        public double TotalFeeBurdenUsdt2 { get; set; }
        public double TotalSpreadBurdenUsdt2 { get; set; }
        public double TotalCostDragPct2 { get; set; }
        public double TotalCaptureRatioPct { get; set; }
        public double TotalStrategyWeaknessPct { get; set; }
        public double TotalExecutionLeakagePct { get; set; }
        public string TotalFullyLoadedLeakageOwner { get; set; }
        public string TotalExecutionDominationVerdict { get; set; }

        // Phase 6 — Kill-Promote Law
        public string TotalKillListFull { get; set; }
        public string TotalSuppressListFull { get; set; }
        public string TotalScaleListFull { get; set; }
        public string TotalKillPromoteVerdict { get; set; }

        // Phase 7 — Predatory Execution Scaling Max
        public double TotalPredatoryScalingCI95Expected { get; set; }
        public double TotalPredatoryScalingEdgeExpected { get; set; }
        public string TotalPredatoryScalingVerdict2 { get; set; }

        // Phase 8 — CI95 Crossing Law Max
        public double TotalCI95GapToRetry { get; set; }
        public double TotalCI95GapToSecondOwner { get; set; }
        public double TotalCI95GapToMonetization { get; set; }
        public double TotalCI95GapTo24hStrong { get; set; }
        public int TotalCI95StrongerRunsNeeded { get; set; }
        public string TotalCI95Verdict2 { get; set; }

        // Phase 9 — Retry / Prove-or-Replace Max
        public string TotalRetryVerdict2 { get; set; }
        public string TotalProveOrReplaceDominationVerdict { get; set; }

        // Phase 10 — Second-Owner Breakthrough
        public string TotalSecondOwnerVerdict2 { get; set; }
        public string TotalSecondOwnerPassCondition2 { get; set; }

        // Phase 11 — Second-Lane Breakthrough
        public string TotalSecondLaneVerdict2 { get; set; }

        // Phase 12 — Capital / Allocator Ascension
        public string TotalCapitalVerdict2 { get; set; }
        public double TotalCapitalGapScore2 { get; set; }
        public string TotalAllocatorVerdict { get; set; }

        // Phase 13 — Monetization Ascension
        public string TotalMonetizationVerdict2 { get; set; }
        public double TotalMonetizationExploitConfidence2 { get; set; }
        public double TotalMonetizationFragility2 { get; set; }

        // Phase 14 — 24H / 7D Readiness Ascension
        public string TotalReadiness24hVerdict2 { get; set; }
        public string TotalReadiness7dVerdict2 { get; set; }
        public string TotalReadiness24hBlocker { get; set; }
        public string TotalReadiness7dBlocker { get; set; }

        // Phase 15 — Ideal Maturity Gate Max
        public int TotalMaturityStrongCount2 { get; set; }
        public string TotalMaturityVerdict2 { get; set; }

        // Phase 16 — Preservation
        public string TotalPreservationVerdict2 { get; set; }

        // Final
        public string TotalFinalState { get; set; }
        public string TotalNextAction { get; set; }

        // ═══ HARD IDEAL EVERYWHERE OMEGA — PHASES 0..16 ═══

        // Phase 0 — Hard Baseline Refreeze
        public string HardIdealBaselineVerdict { get; set; }
        public string HardIdealBaselineClassification { get; set; }

        // Phase 1 — Hard Blocker Sovereignty Court (23 exact owners)
        public string HardBlockerSovereigntyVerdict { get; set; }
        public string HardGrossEdgeBlockerOwner { get; set; }
        public string HardNetEdgeBlockerOwner { get; set; }
        public string HardFullyLoadedEdgeBlockerOwner { get; set; }
        public string HardCI95BlockerOwner { get; set; }
        public string HardRetryBlockerOwner { get; set; }
        public string HardProveOrReplaceBlockerOwner { get; set; }
        public string HardSecondOwnerBlockerOwner { get; set; }
        public string HardSecondLaneBlockerOwner { get; set; }
        public string HardCapitalBlockerOwner { get; set; }
        public string HardMonetizationBlockerOwner { get; set; }
        public string Hard24hBlockerOwner { get; set; }
        public string Hard7dBlockerOwner { get; set; }
        public string HardWorstSymbolOwner { get; set; }
        public string HardWorstSessionOwner { get; set; }
        public string HardWorstCloseReasonOwner { get; set; }
        public string HardWorstLaneOwner { get; set; }
        public string HardWorstExecutionCostOwner { get; set; }
        public string HardWorstCaptureLossOwner { get; set; }
        public string HardWorstUpstreamQualityOwner { get; set; }
        public string HardWorstDiscoveryOwner { get; set; }
        public string HardWorstFactoryOwner { get; set; }
        public string HardWorstCourtOwner { get; set; }

        // Phase 2 — Analytics Imperial Hardening
        public double HardAnalyticsDecisionPowerScore { get; set; }
        public double HardAnalyticsStabilityScore { get; set; }
        public double HardAnalyticsEdgeScore { get; set; }
        public double HardAnalyticsRoutingScore { get; set; }
        public double HardAnalyticsCapitalScore { get; set; }
        public string HardAnalyticsEvidenceGapOwner { get; set; }
        public string HardAnalyticsVerdict { get; set; }

        // Phase 3 — Edge Quality Domination
        public string HardEdgeClassXrp { get; set; }
        public string HardEdgeClassNear { get; set; }
        public string HardEdgeClassLink { get; set; }
        public string HardEdgeClassAda { get; set; }
        public string HardEdgeQualityVerdict { get; set; }
        public string HardBestEdgeSurface { get; set; }
        public string HardWorstEdgeSurface { get; set; }
        public string HardEdgeKillList { get; set; }
        public string HardEdgeScaleList { get; set; }

        // Phase 4 — Discovery / Factory / Court
        public double HardDiscoveryQualityScore { get; set; }
        public double HardDiscoveryNoiseRatio { get; set; }
        public double HardFactoryDeadWeightRatio { get; set; }
        public double HardCourtPrecisionRatio { get; set; }
        public string HardDiscoveryFactoryCourtVerdict { get; set; }

        // Phase 5 — Execution / Cost / Capture
        public double HardCostDragPct { get; set; }
        public double HardCaptureRatioPct { get; set; }
        public double HardExecutionLeakagePct { get; set; }
        public double HardStrategyWeaknessPct { get; set; }
        public string HardFullyLoadedLeakageOwner { get; set; }
        public string HardExecutionDominationVerdict { get; set; }

        // Phase 6 — Kill / Promote Law
        public string HardKillListFull { get; set; }
        public string HardSuppressListFull { get; set; }
        public string HardScaleListFull { get; set; }
        public double HardKillEVGain { get; set; }
        public string HardKillPromoteVerdict { get; set; }

        // Phase 7 — Predatory Execution Scaling
        public double HardPredatoryScalingCI95Expected { get; set; }
        public double HardPredatoryScalingEdgeExpected { get; set; }
        public string HardPredatoryScalingVerdict { get; set; }

        // Phase 8 — CI95 Crossing Max
        public double HardCI95Low { get; set; }
        public double HardCI95High { get; set; }
        public double HardCI95GapToRetry { get; set; }
        public double HardCI95GapToSecondOwner { get; set; }
        public double HardCI95GapToMonetization { get; set; }
        public double HardCI95GapTo24hEarned { get; set; }
        public double HardCI95GapTo7dReady { get; set; }
        public int HardCI95StrongerRunsNeeded { get; set; }
        public string HardCI95Verdict { get; set; }

        // Phase 9 — Retry / Prove-or-Replace
        public string HardRetryVerdict { get; set; }
        public string HardProveOrReplaceVerdict { get; set; }

        // Phase 10 — Second-Owner Breakthrough
        public string HardSecondOwnerVerdict { get; set; }
        public string HardSecondOwnerPassCondition { get; set; }

        // Phase 11 — Second-Lane Breakthrough
        public string HardSecondLaneVerdict { get; set; }

        // Phase 12 — Capital / Allocator Ascension
        public string HardCapitalVerdict { get; set; }
        public double HardCapitalGapScore { get; set; }
        public string HardAllocatorVerdict { get; set; }

        // Phase 13 — Monetization Ascension
        public string HardMonetizationVerdict { get; set; }
        public double HardMonetizationExploitConfidence { get; set; }
        public double HardMonetizationFragility { get; set; }

        // Phase 14 — 24h / 7d Readiness Ascension
        public string HardReadiness24hVerdict { get; set; }
        public string HardReadiness7dVerdict { get; set; }
        public string HardReadiness24hBlocker { get; set; }
        public string HardReadiness7dBlocker { get; set; }

        // Phase 15 — Ideal Maturity Gate Max
        public int HardMaturityStrongCount { get; set; }
        public string HardMaturityVerdict { get; set; }

        // Phase 16 — Canonical Preservation
        public string HardPreservationVerdict { get; set; }

        // Final
        public string HardFinalState { get; set; }
        public string HardNextAction { get; set; }

        // ═══ SUPER TOTAL DOMINATION OMEGA — PHASES 0..17 ═══
        // Phase 0 — Super Baseline Refreeze
        public string SuperBaselineVerdict { get; set; }
        public string SuperBaselineClassification { get; set; }

        // Phase 1 — Total Blocker Map Sovereignty (24 exact owners)
        public string SuperBlockerSovereigntyVerdict { get; set; }
        public string SuperGrossEdgeBlockerOwner { get; set; }
        public string SuperNetEdgeBlockerOwner { get; set; }
        public string SuperFullyLoadedEdgeBlockerOwner { get; set; }
        public string SuperCI95BlockerOwner { get; set; }
        public string SuperRetryBlockerOwner { get; set; }
        public string SuperProveOrReplaceBlockerOwner { get; set; }
        public string SuperSecondOwnerBlockerOwner { get; set; }
        public string SuperSecondLaneBlockerOwner { get; set; }
        public string SuperCapitalBlockerOwner { get; set; }
        public string SuperMonetizationBlockerOwner { get; set; }
        public string Super24hBlockerOwner { get; set; }
        public string Super7dBlockerOwner { get; set; }
        public string SuperWorstSymbolOwner { get; set; }
        public string SuperWorstSessionOwner { get; set; }
        public string SuperWorstCloseReasonOwner { get; set; }
        public string SuperWorstLaneOwner { get; set; }
        public string SuperWorstExecutionCostOwner { get; set; }
        public string SuperWorstCaptureLossOwner { get; set; }
        public string SuperWorstUpstreamQualityOwner { get; set; }
        public string SuperWorstDiscoveryOwner { get; set; }
        public string SuperWorstFactoryOwner { get; set; }
        public string SuperWorstCourtOwner { get; set; }
        public string SuperWorstTradeMemoryOwner { get; set; }

        // Phase 2 — Analytics Empire Supremacy
        public double SuperAnalyticsDecisionPowerScore { get; set; }
        public double SuperAnalyticsStabilityScore { get; set; }
        public double SuperAnalyticsEdgeScore { get; set; }
        public double SuperAnalyticsRoutingScore { get; set; }
        public double SuperAnalyticsCapitalScore { get; set; }
        public double SuperAnalyticsLearningScore { get; set; }
        public string SuperAnalyticsEvidenceGapOwner { get; set; }
        public string SuperAnalyticsVerdict { get; set; }

        // Phase 3 — Trade Memory / Error Labeling Engine
        public string SuperTradeMemoryVerdict { get; set; }
        public string SuperTopErrorClass { get; set; }
        public string SuperTopEvLossClass { get; set; }
        public string SuperTopImprovementClass { get; set; }
        public int SuperTradeMemoryErrorCount { get; set; }
        public string SuperTradeMemoryLearningSurface { get; set; }
        public string SuperTradeMemoryPolicyImplication { get; set; }

        // Phase 4 — Edge Quality Domination
        public string SuperEdgeClassXrp { get; set; }
        public string SuperEdgeClassNear { get; set; }
        public string SuperEdgeClassLink { get; set; }
        public string SuperEdgeClassAda { get; set; }
        public string SuperEdgeQualityVerdict { get; set; }
        public string SuperBestEdgeSurface { get; set; }
        public string SuperWorstEdgeSurface { get; set; }
        public string SuperEdgeKillList { get; set; }
        public string SuperEdgeScaleList { get; set; }

        // Phase 5 — Discovery / Factory / Court Domination
        public double SuperDiscoveryQualityScore { get; set; }
        public double SuperDiscoveryNoiseRatio { get; set; }
        public double SuperFactoryDeadWeightRatio { get; set; }
        public double SuperCourtPrecisionRatio { get; set; }
        public string SuperDiscoveryFactoryCourtVerdict { get; set; }
        public double SuperFalseAdmitEstimate { get; set; }
        public double SuperFalseRejectEstimate { get; set; }

        // Phase 6 — Execution / Cost / Capture Domination
        public double SuperCostDragPct { get; set; }
        public double SuperCaptureRatioPct { get; set; }
        public double SuperExecutionLeakagePct { get; set; }
        public double SuperStrategyWeaknessPct { get; set; }
        public string SuperFullyLoadedLeakageOwner { get; set; }
        public string SuperExecutionDominationVerdict { get; set; }
        public double SuperCostToAlphaRatio { get; set; }
        public double SuperCaptureToOpportunityRatio { get; set; }
        public double SuperTakerDamagePct { get; set; }

        // Phase 7 — Kill / Promote Law
        public string SuperKillListFull { get; set; }
        public string SuperSuppressListFull { get; set; }
        public string SuperScaleListFull { get; set; }
        public string SuperPredatoryScaleList { get; set; }
        public string SuperForbiddenList { get; set; }
        public double SuperKillEVGain { get; set; }
        public string SuperKillPromoteVerdict { get; set; }

        // Phase 8 — Predatory Execution Scaling Max
        public double SuperPredatoryScalingCI95Expected { get; set; }
        public double SuperPredatoryScalingEdgeExpected { get; set; }
        public double SuperPredatoryScalingNetExpected { get; set; }
        public string SuperPredatoryScalingVerdict { get; set; }

        // Phase 9 — CI95 Crossing Max
        public double SuperCI95Low { get; set; }
        public double SuperCI95High { get; set; }
        public double SuperCI95GapToRetry { get; set; }
        public double SuperCI95GapToSecondOwner { get; set; }
        public double SuperCI95GapToMonetization { get; set; }
        public double SuperCI95GapTo24hEarned { get; set; }
        public double SuperCI95GapTo7dReady { get; set; }
        public int SuperCI95StrongerRunsNeeded { get; set; }
        public string SuperCI95Verdict { get; set; }

        // Phase 10 — Retry / Prove-or-Replace Hard Max
        public string SuperRetryVerdict { get; set; }
        public string SuperRetryDenialOwner { get; set; }
        public string SuperProveOrReplaceVerdict { get; set; }
        public string SuperProveOrReplaceTrigger { get; set; }

        // Phase 11 — Second-Owner Breakthrough
        public string SuperSecondOwnerVerdict { get; set; }
        public string SuperSecondOwnerPassCondition { get; set; }
        public double SuperSecondOwnerConfGap { get; set; }

        // Phase 12 — Second-Lane Breakthrough
        public string SuperSecondLaneVerdict { get; set; }
        public string SuperSecondLaneActivationBlocker { get; set; }

        // Phase 13 — Capital / Allocator Ascension
        public string SuperCapitalVerdict { get; set; }
        public double SuperCapitalGapScore { get; set; }
        public string SuperAllocatorVerdict { get; set; }
        public double SuperCapitalCIContribution { get; set; }

        // Phase 14 — Monetization Ascension
        public string SuperMonetizationVerdict { get; set; }
        public double SuperMonetizationExploitConfidence { get; set; }
        public double SuperMonetizationFragility { get; set; }
        public double SuperMonetizationRolling3 { get; set; }

        // Phase 15 — 24H / 7D Readiness Ascension
        public string SuperReadiness24hVerdict { get; set; }
        public string SuperReadiness7dVerdict { get; set; }
        public string SuperReadiness24hBlocker { get; set; }
        public string SuperReadiness7dBlocker { get; set; }
        public string SuperReadiness24hRequirement { get; set; }

        // Phase 16 — Ideal Maturity Gate Max
        public int SuperMaturityStrongCount { get; set; }
        public string SuperMaturityVerdict { get; set; }
        public string SuperMaturityGapOwner { get; set; }

        // Phase 17 — Canonical Preservation Law
        public string SuperPreservationVerdict { get; set; }
        public string SuperPreservationRuntimeCheck { get; set; }

        // Super Final
        public string SuperFinalState { get; set; }
        public string SuperNextAction { get; set; }

        // ════════════════════════════════════════════════════════════════════════════
        // APEX SUPER FINAL ECONOMIC PERFECTION — PHASES 0..17
        // ════════════════════════════════════════════════════════════════════════════

        // Phase 0 — Baseline Freeze
        public string ApexBaselineVerdict { get; set; }
        public string ApexBaselineClassification { get; set; }

        // Phase 1 — Blocker Sovereignty (24 exact owners)
        public string ApexBlockerSovereigntyVerdict { get; set; }
        public string ApexGrossEdgeBlockerOwner { get; set; }
        public string ApexNetEdgeBlockerOwner { get; set; }
        public string ApexFullyLoadedEdgeBlockerOwner { get; set; }
        public string ApexCI95BlockerOwner { get; set; }
        public string ApexRetryBlockerOwner { get; set; }
        public string ApexProveOrReplaceBlockerOwner { get; set; }
        public string ApexSecondOwnerBlockerOwner { get; set; }
        public string ApexSecondLaneBlockerOwner { get; set; }
        public string ApexCapitalBlockerOwner { get; set; }
        public string ApexMonetizationBlockerOwner { get; set; }
        public string Apex24hBlockerOwner { get; set; }
        public string Apex7dBlockerOwner { get; set; }
        public string ApexWeakestSymbolOwner { get; set; }
        public string ApexWeakestSessionOwner { get; set; }
        public string ApexWeakestCloseReasonOwner { get; set; }
        public string ApexWeakestLaneOwner { get; set; }
        public string ApexWorstExecutionSurfaceOwner { get; set; }
        public string ApexWorstCostLeakOwner { get; set; }
        public string ApexWorstCaptureLeakOwner { get; set; }
        public string ApexWorstDiscoveryOwner { get; set; }
        public string ApexWorstFactoryOwner { get; set; }
        public string ApexWorstCourtOwner { get; set; }
        public string ApexWorstLearningErrorOwner { get; set; }
        public string ApexWorstDilutionOwner { get; set; }

        // Phase 2 — Analytics Empire Supremacy
        public double ApexAnalyticsDecisionPowerScore { get; set; }
        public double ApexAnalyticsStabilityScore { get; set; }
        public double ApexAnalyticsEdgeScore { get; set; }
        public double ApexAnalyticsRoutingScore { get; set; }
        public double ApexAnalyticsCapitalScore { get; set; }
        public double ApexAnalyticsLearningScore { get; set; }
        public string ApexAnalyticsEvidenceGapOwner { get; set; }
        public string ApexAnalyticsVerdict { get; set; }

        // Phase 3 — Trade Memory / Learning Engine
        public string ApexTradeMemoryVerdict { get; set; }
        public string ApexTopErrorClass { get; set; }
        public string ApexTopEvLossClass { get; set; }
        public string ApexTopImprovementClass { get; set; }
        public int ApexTradeMemoryErrorCount { get; set; }
        public string ApexTradeMemoryLearningSurface { get; set; }
        public string ApexTradeMemoryPolicyImplication { get; set; }

        // Phase 4 — Edge Quality Domination
        public string ApexEdgeClassXrp { get; set; }
        public string ApexEdgeClassNear { get; set; }
        public string ApexEdgeClassLink { get; set; }
        public string ApexEdgeClassAda { get; set; }
        public string ApexEdgeQualityVerdict { get; set; }
        public string ApexBestEdgeSurface { get; set; }
        public string ApexWorstEdgeSurface { get; set; }
        public string ApexEdgeKillList { get; set; }
        public string ApexEdgeScaleList { get; set; }

        // Phase 5 — Discovery / Factory / Court Domination
        public double ApexDiscoveryQualityScore { get; set; }
        public double ApexDiscoveryNoiseRatio { get; set; }
        public double ApexFactoryDeadWeightRatio { get; set; }
        public double ApexCourtPrecisionRatio { get; set; }
        public string ApexDiscoveryFactoryCourtVerdict { get; set; }
        public double ApexFalseAdmitEstimate { get; set; }
        public double ApexFalseRejectEstimate { get; set; }

        // Phase 6 — Execution / Cost / Capture Domination
        public double ApexCostDragPct { get; set; }
        public double ApexCaptureRatioPct { get; set; }
        public double ApexExecutionLeakagePct { get; set; }
        public double ApexStrategyWeaknessPct { get; set; }
        public string ApexFullyLoadedLeakageOwner { get; set; }
        public string ApexExecutionDominationVerdict { get; set; }
        public double ApexCostToAlphaRatio { get; set; }
        public double ApexCaptureToOpportunityRatio { get; set; }
        public double ApexTakerDamagePct { get; set; }

        // Phase 7 — Kill / Promote Law
        public string ApexKillListFull { get; set; }
        public string ApexSuppressListFull { get; set; }
        public string ApexScaleListFull { get; set; }
        public string ApexPredatoryScaleList { get; set; }
        public string ApexForbiddenList { get; set; }
        public double ApexKillEVGain { get; set; }
        public string ApexKillPromoteVerdict { get; set; }

        // Phase 8 — Predatory Execution Scaling
        public double ApexPredatoryScalingCI95Expected { get; set; }
        public double ApexPredatoryScalingEdgeExpected { get; set; }
        public double ApexPredatoryScalingNetExpected { get; set; }
        public string ApexPredatoryScalingVerdict { get; set; }

        // Phase 9 — CI95 Crossing
        public double ApexCI95Low { get; set; }
        public double ApexCI95High { get; set; }
        public double ApexCI95GapToRetry { get; set; }
        public double ApexCI95GapToSecondOwner { get; set; }
        public double ApexCI95GapToMonetization { get; set; }
        public double ApexCI95GapTo24hEarned { get; set; }
        public double ApexCI95GapTo7dReady { get; set; }
        public int ApexCI95StrongerRunsNeeded { get; set; }
        public string ApexCI95Verdict { get; set; }

        // Phase 10 — Retry / Prove-or-Replace
        public string ApexRetryVerdict { get; set; }
        public string ApexRetryDenialOwner { get; set; }
        public string ApexProveOrReplaceVerdict { get; set; }
        public string ApexProveOrReplaceTrigger { get; set; }

        // Phase 11 — Second Owner
        public string ApexSecondOwnerVerdict { get; set; }
        public string ApexSecondOwnerPassCondition { get; set; }
        public double ApexSecondOwnerConfGap { get; set; }

        // Phase 12 — Second Lane
        public string ApexSecondLaneVerdict { get; set; }
        public string ApexSecondLaneActivationBlocker { get; set; }

        // Phase 13 — Capital / Allocator
        public string ApexCapitalVerdict { get; set; }
        public double ApexCapitalGapScore { get; set; }
        public string ApexAllocatorVerdict { get; set; }
        public double ApexCapitalCIContribution { get; set; }

        // Phase 14 — Monetization Ascension
        public string ApexMonetizationVerdict { get; set; }
        public double ApexMonetizationExploitConfidence { get; set; }
        public double ApexMonetizationFragility { get; set; }
        public double ApexMonetizationRolling3 { get; set; }

        // Phase 15 — 24h / 7d Readiness
        public string ApexReadiness24hVerdict { get; set; }
        public string ApexReadiness7dVerdict { get; set; }
        public string ApexReadiness24hBlocker { get; set; }
        public string ApexReadiness7dBlocker { get; set; }
        public string ApexReadiness24hRequirement { get; set; }

        // Phase 16 — Maturity Gate
        public int ApexMaturityStrongCount { get; set; }
        public string ApexMaturityVerdict { get; set; }
        public string ApexMaturityGapOwner { get; set; }

        // Phase 17 — Preservation
        public string ApexPreservationVerdict { get; set; }
        public string ApexPreservationRuntimeCheck { get; set; }

        // Apex Final
        public string ApexFinalState { get; set; }
        public string ApexNextAction { get; set; }

        // Omega Maximum — Phase 0: Baseline
        public string OmegaBaselineVerdict { get; set; }
        public string OmegaBaselineClassification { get; set; }

        // Omega — Phase 1: Blocker Sovereignty (25 owners)
        public string OmegaGrossEdgeBlockerOwner { get; set; }
        public string OmegaNetEdgeBlockerOwner { get; set; }
        public string OmegaFullyLoadedEdgeBlockerOwner { get; set; }
        public string OmegaCI95BlockerOwner { get; set; }
        public string OmegaRetryBlockerOwner { get; set; }
        public string OmegaProveOrReplaceBlockerOwner { get; set; }
        public string OmegaSecondOwnerBlockerOwner { get; set; }
        public string OmegaSecondLaneBlockerOwner { get; set; }
        public string OmegaCapitalBlockerOwner { get; set; }
        public string OmegaMonetizationBlockerOwner { get; set; }
        public string Omega24hBlockerOwner { get; set; }
        public string Omega7dBlockerOwner { get; set; }
        public string Omega30dBlockerOwner { get; set; }
        public string OmegaWeakestSymbolOwner { get; set; }
        public string OmegaWeakestSessionOwner { get; set; }
        public string OmegaWeakestCloseReasonOwner { get; set; }
        public string OmegaWeakestLaneOwner { get; set; }
        public string OmegaWorstExecutionSurfaceOwner { get; set; }
        public string OmegaWorstCostLeakOwner { get; set; }
        public string OmegaWorstCaptureLeakOwner { get; set; }
        public string OmegaWorstDiscoveryOwner { get; set; }
        public string OmegaWorstFactoryOwner { get; set; }
        public string OmegaWorstCourtOwner { get; set; }
        public string OmegaWorstLearningErrorOwner { get; set; }
        public string OmegaWorstDilutionOwner { get; set; }
        public string OmegaWorstAllocatorOwner { get; set; }
        public string OmegaBlockerSovereigntyVerdict { get; set; }

        // Omega — Phase 2: Trade Memory
        public string OmegaTradeMemoryVerdict { get; set; }
        public string OmegaTopErrorClass { get; set; }
        public string OmegaTopEvLossClass { get; set; }
        public string OmegaTopImprovementClass { get; set; }
        public int OmegaTradeMemoryErrorCount { get; set; }
        public string OmegaTradeMemoryLearningSurface { get; set; }
        public string OmegaTradeMemoryPolicyImplication { get; set; }

        // Omega — Phase 3: Analytics
        public double OmegaAnalyticsDecisionPowerScore { get; set; }
        public double OmegaAnalyticsStabilityScore { get; set; }
        public double OmegaAnalyticsEdgeScore { get; set; }
        public double OmegaAnalyticsRoutingScore { get; set; }
        public double OmegaAnalyticsCapitalScore { get; set; }
        public double OmegaAnalyticsLearningScore { get; set; }
        public double OmegaAnalyticsOwnerScore { get; set; }
        public double OmegaAnalyticsLongRunScore { get; set; }
        public string OmegaAnalyticsEvidenceGapOwner { get; set; }
        public string OmegaAnalyticsVerdict { get; set; }

        // Omega — Phase 4: Edge Quality
        public string OmegaEdgeClassXrp { get; set; }
        public string OmegaEdgeClassNear { get; set; }
        public string OmegaEdgeClassLink { get; set; }
        public string OmegaEdgeClassAda { get; set; }
        public string OmegaEdgeQualityVerdict { get; set; }
        public string OmegaBestEdgeSurface { get; set; }
        public string OmegaWorstEdgeSurface { get; set; }
        public string OmegaEdgeKillList { get; set; }
        public string OmegaEdgeScaleList { get; set; }

        // Omega — Phase 5: Discovery/Factory/Court
        public double OmegaDiscoveryQualityScore { get; set; }
        public double OmegaDiscoveryNoiseRatio { get; set; }
        public double OmegaFactoryDeadWeightRatio { get; set; }
        public double OmegaCourtPrecisionRatio { get; set; }
        public double OmegaFalseAdmitEstimate { get; set; }
        public double OmegaFalseRejectEstimate { get; set; }
        public string OmegaDiscoveryFactoryCourtVerdict { get; set; }

        // Omega — Phase 6: Execution/Cost/Capture
        public double OmegaCostDragPct { get; set; }
        public double OmegaCaptureRatioPct { get; set; }
        public double OmegaExecutionLeakagePct { get; set; }
        public double OmegaStrategyWeaknessPct { get; set; }
        public string OmegaFullyLoadedLeakageOwner { get; set; }
        public double OmegaCostToAlphaRatio { get; set; }
        public double OmegaCaptureToOpportunityRatio { get; set; }
        public double OmegaTakerDamagePct { get; set; }
        public string OmegaExecutionDominationVerdict { get; set; }

        // Omega — Phase 7: Kill/Promote
        public string OmegaKillListFull { get; set; }
        public string OmegaSuppressListFull { get; set; }
        public string OmegaScaleListFull { get; set; }
        public string OmegaPredatoryScaleList { get; set; }
        public string OmegaForbiddenList { get; set; }
        public double OmegaKillEVGain { get; set; }
        public string OmegaKillPromoteVerdict { get; set; }

        // Omega — Phase 8: Predatory Scaling
        public double OmegaPredatoryScalingCI95Expected { get; set; }
        public double OmegaPredatoryScalingEdgeExpected { get; set; }
        public double OmegaPredatoryScalingNetExpected { get; set; }
        public string OmegaPredatoryScalingVerdict { get; set; }

        // Omega — Phase 9: CI95 Crossing
        public double OmegaCI95Low { get; set; }
        public double OmegaCI95High { get; set; }
        public double OmegaCI95GapToRetry { get; set; }
        public double OmegaCI95GapToSecondOwner { get; set; }
        public double OmegaCI95GapToMonetization { get; set; }
        public double OmegaCI95GapTo24hEarned { get; set; }
        public double OmegaCI95GapTo7dReady { get; set; }
        public double OmegaCI95GapTo30dPosture { get; set; }
        public int OmegaCI95StrongerRunsNeeded { get; set; }
        public string OmegaCI95Verdict { get; set; }

        // Omega — Phase 10: Retry/ProveOrReplace
        public string OmegaRetryVerdict { get; set; }
        public string OmegaRetryDenialOwner { get; set; }
        public string OmegaProveOrReplaceVerdict { get; set; }
        public string OmegaProveOrReplaceTrigger { get; set; }

        // Omega — Phase 11: Second Owner
        public string OmegaSecondOwnerVerdict { get; set; }
        public string OmegaSecondOwnerPassCondition { get; set; }
        public double OmegaSecondOwnerConfGap { get; set; }

        // Omega — Phase 12: Second Lane
        public string OmegaSecondLaneVerdict { get; set; }
        public string OmegaSecondLaneActivationBlocker { get; set; }

        // Omega — Phase 13: Capital
        public string OmegaCapitalVerdict { get; set; }
        public double OmegaCapitalGapScore { get; set; }
        public string OmegaAllocatorVerdict { get; set; }
        public double OmegaCapitalCIContribution { get; set; }

        // Omega — Phase 14: Monetization
        public string OmegaMonetizationVerdict { get; set; }
        public double OmegaMonetizationExploitConfidence { get; set; }
        public double OmegaMonetizationFragility { get; set; }
        public double OmegaMonetizationRolling3 { get; set; }

        // Omega — Phase 15: 7d/30d Readiness
        public string OmegaReadiness24hVerdict { get; set; }
        public string OmegaReadiness7dVerdict { get; set; }
        public string OmegaReadiness30dVerdict { get; set; }
        public string OmegaReadiness24hBlocker { get; set; }
        public string OmegaReadiness7dBlocker { get; set; }
        public string OmegaReadiness30dBlocker { get; set; }

        // Omega — Phase 16: Maturity
        public int OmegaMaturityStrongCount { get; set; }
        public string OmegaMaturityVerdict { get; set; }
        public string OmegaMaturityGapOwner { get; set; }

        // Omega — Phase 17: Preservation
        public string OmegaPreservationVerdict { get; set; }
        public string OmegaPreservationRuntimeCheck { get; set; }

        // Omega Final
        public string OmegaFinalState { get; set; }
        public string OmegaNextAction { get; set; }

        // Master Endgame Mainnet — Phase 0: Baseline
        public string MasterBaselineVerdict { get; set; }
        public string MasterBaselineClassification { get; set; }

        // Master — Phase 1: Blocker Sovereignty
        public string MasterMainnetBlockerOwner { get; set; }
        public string MasterMicroMainnetBlockerOwner { get; set; }
        public string MasterSmallCapBlockerOwner { get; set; }
        public string Master7dBlockerOwner { get; set; }
        public string Master30dBlockerOwner { get; set; }
        public string MasterBlockerSovereigntyVerdict { get; set; }

        // Master — Phase 2: Trade Memory
        public string MasterTradeMemoryVerdict { get; set; }
        public string MasterTopErrorClass { get; set; }
        public string MasterPolicyImplication { get; set; }

        // Master — Phase 3: Analytics
        public string MasterAnalyticsVerdict { get; set; }
        public double MasterAnalyticsDecisionPowerScore { get; set; }
        public double MasterAnalyticsOwnerScore { get; set; }
        public double MasterAnalyticsMainnetScore { get; set; }
        public string MasterAnalyticsEvidenceGapOwner { get; set; }

        // Master — Phase 4: Edge Quality
        public string MasterEdgeQualityVerdict { get; set; }
        public string MasterBestEdgeSurface { get; set; }
        public string MasterWorstEdgeSurface { get; set; }

        // Master — Phase 5: DFC
        public string MasterDfcVerdict { get; set; }
        public double MasterCourtPrecisionRatio { get; set; }
        public double MasterFalseAdmitEstimate { get; set; }

        // Master — Phase 6: Execution/Cost
        public string MasterExecutionDominationVerdict { get; set; }
        public double MasterCostDragPct { get; set; }
        public double MasterCaptureRatioPct { get; set; }
        public double MasterExecutionLeakagePct { get; set; }

        // Master — Phase 7: Kill/Promote
        public string MasterKillPromoteVerdict { get; set; }
        public string MasterKillList { get; set; }
        public string MasterScaleList { get; set; }
        public double MasterKillEVGain { get; set; }

        // Master — Phase 8: Predatory Scaling
        public string MasterPredatoryScalingVerdict { get; set; }
        public double MasterPredatoryScalingEdgeExpected { get; set; }

        // Master — Phase 9: CI95
        public string MasterCI95Verdict { get; set; }
        public double MasterCI95Low { get; set; }
        public double MasterCI95High { get; set; }
        public double MasterCI95GapToSecondOwnerClean { get; set; }
        public double MasterCI95GapToMainnet { get; set; }
        public int MasterCI95StrongerRunsNeeded { get; set; }

        // Master — Phase 10: Retry/ProveOrReplace
        public string MasterRetryVerdict { get; set; }
        public string MasterProveOrReplaceVerdict { get; set; }
        public string MasterProveOrReplaceMode { get; set; }

        // Master — Phase 11: Second Owner
        public string MasterSecondOwnerVerdict { get; set; }
        public string MasterSecondOwnerPassCondition { get; set; }
        public double MasterSecondOwnerConfGap { get; set; }

        // Master — Phase 12: Second Lane
        public string MasterSecondLaneVerdict { get; set; }
        public string MasterSecondLaneActivationBlocker { get; set; }

        // Master — Phase 13: Capital
        public string MasterCapitalVerdict { get; set; }
        public double MasterCapitalGapScore { get; set; }
        public string MasterAllocatorVerdict { get; set; }

        // Master — Phase 14: Monetization
        public string MasterMonetizationVerdict { get; set; }
        public double MasterMonetizationExploitConfidence { get; set; }
        public double MasterMonetizationFragility { get; set; }

        // Master — Phase 15: Mainnet Connectivity
        public string MasterMainnetConnectivityVerdict { get; set; }
        public bool MasterMainnetSecretsExist { get; set; }
        public bool MasterMainnetSeparateFromTestnet { get; set; }
        public bool MasterMainnetWithdrawalsDisabled { get; set; }
        public string MasterMainnetSecretsBlocker { get; set; }
        public string MasterMainnetReadinessBlocker { get; set; }

        // Master — Phase 16: Micro-Mainnet
        public string MasterMicroMainnetVerdict { get; set; }
        public string MasterMicroMainnetBlocker { get; set; }
        public bool MasterMicroMainnetCapitalSafe { get; set; }
        public bool MasterMicroMainnetIsolated { get; set; }

        // Master — Phase 17: Small-Cap
        public string MasterSmallCapVerdict { get; set; }
        public string MasterSmallCapBlocker { get; set; }
        public bool MasterSmallCapRequiresMicroPass { get; set; }

        // Master — Phase 18: Dynamic Risk/Leverage
        public string MasterDynamicRiskVerdict { get; set; }
        public string MasterLeverageVerdict { get; set; }
        public double MasterLeverageAnalyticsScore { get; set; }
        public double MasterDrawdownAmplificationRisk { get; set; }
        public string MasterLeverageBlocker { get; set; }

        // Master — Phase 19: 7D/30D
        public string MasterReadiness7dVerdict { get; set; }
        public string MasterReadiness30dVerdict { get; set; }
        public string MasterReadiness7dBlocker { get; set; }
        public string MasterReadiness30dBlocker { get; set; }

        // Master — Phase 20: Maturity
        public int MasterMaturityStrongCount { get; set; }
        public string MasterMaturityVerdict { get; set; }
        public string MasterMaturityGapOwner { get; set; }

        // Master — Phase 21: Preservation
        public string MasterPreservationVerdict { get; set; }
        public string MasterRuntimeLawCheck { get; set; }

        // Master Final
        public string MasterFinalState { get; set; }
        public string MasterNextAction { get; set; }

        // NoGimmicks Phase 0 — Baseline Freeze
        public string NoGimmicksBaselineVerdict { get; set; }
        public string NoGimmicksCurrentLawfulState { get; set; }
        public string NoGimmicksCurrentMachineVerdict { get; set; }
        public double NoGimmicksCurrentCI95Low { get; set; }
        public double NoGimmicksCurrentCI95High { get; set; }
        public double NoGimmicksCurrentCostBurdenPct { get; set; }
        public double NoGimmicksCurrentExploitConfidence { get; set; }
        public string NoGimmicksCurrentStrongestEdge { get; set; }
        public string NoGimmicksCurrentWeakestDrag { get; set; }
        public string NoGimmicksCurrentLargestCostOwner { get; set; }
        public string NoGimmicksCurrentRealMoneyBlocker { get; set; }
        public string NoGimmicksCurrentLeverageBlocker { get; set; }
        // NoGimmicks Phase 1 — Trade Forensics
        public string NoGimmicksTopEVLosingError { get; set; }
        public string NoGimmicksTopRepeatedFailureOwner { get; set; }
        public string NoGimmicksTopOperatorImprovement { get; set; }
        public string NoGimmicksTopSymbolErrorOwner { get; set; }
        public string NoGimmicksTopSessionErrorOwner { get; set; }
        public string NoGimmicksTopCloseReasonErrorOwner { get; set; }
        public string NoGimmicksTopLaneErrorOwner { get; set; }
        public string NoGimmicksTradeForensicsVerdict { get; set; }
        // NoGimmicks Phase 2 — Operator Diagnostics
        public string NoGimmicksTopMoneyLeak { get; set; }
        public string NoGimmicksTopMissedOpportunity { get; set; }
        public string NoGimmicksTopToxicContext { get; set; }
        public string NoGimmicksTopWeakEdge { get; set; }
        public string NoGimmicksTopCostSink { get; set; }
        public string NoGimmicksTopCaptureFailure { get; set; }
        public string NoGimmicksOperatorDiagnosticsVerdict { get; set; }
        // NoGimmicks Phase 3 — Balance-Truth Capital
        public double NoGimmicksBalanceTruthCapitalScore { get; set; }
        public string NoGimmicksCapitalEngineBlocker { get; set; }
        public string NoGimmicksBalanceTruthEngineVerdict { get; set; }
        // NoGimmicks Phase 4 — Edge Quality
        public string NoGimmicksEdgeKillList { get; set; }
        public string NoGimmicksEdgeSuppressList { get; set; }
        public string NoGimmicksEdgeScaleList { get; set; }
        public string NoGimmicksEdgePredatoryScaleList { get; set; }
        public string NoGimmicksEdgeBookVerdict { get; set; }
        // NoGimmicks Phase 5 — DFC
        public double NoGimmicksDiscoveryQualityScore { get; set; }
        public double NoGimmicksDiscoveryNoiseRatio { get; set; }
        public double NoGimmicksCourtPrecisionRatio { get; set; }
        public double NoGimmicksFalseAdmitEstimate { get; set; }
        public double NoGimmicksFalseRejectEstimate { get; set; }
        public string NoGimmicksDFCVerdict { get; set; }
        // NoGimmicks Phase 6 — Execution / Cost / Capture
        public double NoGimmicksFeeBurdenPct { get; set; }
        public double NoGimmicksCaptureRatioPct { get; set; }
        public double NoGimmicksExecutionLeakagePct { get; set; }
        public double NoGimmicksCostToAlphaRatio { get; set; }
        public string NoGimmicksTopLeakSurface { get; set; }
        public string NoGimmicksExecutionCostVerdict { get; set; }
        // NoGimmicks Phase 7 — Kill / Promote
        public string NoGimmicksFullKillList { get; set; }
        public string NoGimmicksFullSuppressList { get; set; }
        public string NoGimmicksFullScaleList { get; set; }
        public string NoGimmicksFullPredatoryScaleList { get; set; }
        public string NoGimmicksKillPromoteVerdict { get; set; }
        // NoGimmicks Phase 8 — CI95 / Confidence
        public double NoGimmicksCI95Low { get; set; }
        public double NoGimmicksCI95High { get; set; }
        public double NoGimmicksGapToRealMoneyThreshold { get; set; }
        public double NoGimmicksGapToLeverageThreshold { get; set; }
        public int NoGimmicksStrongerRunsNeeded { get; set; }
        public string NoGimmicksExactCI95BlockerOwner { get; set; }
        public string NoGimmicksCI95Verdict { get; set; }
        // NoGimmicks Phase 9 — Retry / Prove-or-Replace
        public string NoGimmicksRetryDenialReason { get; set; }
        public string NoGimmicksSurvivalEvidence { get; set; }
        public string NoGimmicksRetryVerdict { get; set; }
        public string NoGimmicksProveOrReplaceVerdict { get; set; }
        // NoGimmicks Phase 10 — Real-Money Readiness
        public string NoGimmicksRealMoneyBlockerOwner { get; set; }
        public string NoGimmicksRealMoneyReadinessVerdict { get; set; }
        // NoGimmicks Phase 11 — Mainnet Execution
        public string NoGimmicksMainnetSecretsBlocker { get; set; }
        public string NoGimmicksMainnetExecutionVerdict { get; set; }
        // NoGimmicks Phase 12 — Real-Money Engine
        public string NoGimmicksRealMoneyEngineBlocker { get; set; }
        public string NoGimmicksRealMoneyEngineVerdict { get; set; }
        // NoGimmicks Phase 13 — Dynamic Risk / Leverage
        public double NoGimmicksDrawdownAmplificationRisk { get; set; }
        public double NoGimmicksLeverageCounterfactualBenefit { get; set; }
        public string NoGimmicksDynamicRiskVerdict { get; set; }
        public string NoGimmicksLeverageVerdict { get; set; }
        // NoGimmicks Phase 14 — Truth Unity
        public string NoGimmicksTopMoneyLeakSurface { get; set; }
        public string NoGimmicksExactCurrentBlocker { get; set; }
        public string NoGimmicksTruthUnityVerdict { get; set; }
        // NoGimmicks Phase 15 — 30D
        public string NoGimmicks30dMissingEvidence { get; set; }
        public string NoGimmicks30dBlockerOwner { get; set; }
        public string NoGimmicks30dVerdict { get; set; }
        // NoGimmicks Phase 16 — Maturity
        public int NoGimmicksMaturityStrongCount { get; set; }
        public string NoGimmicksMaturityGapOwner { get; set; }
        public string NoGimmicksMaturityVerdict { get; set; }
        // NoGimmicks Phase 17 — Preservation
        public string NoGimmicksPreservationVerdict { get; set; }
        public string NoGimmicksRuntimeLawCheck { get; set; }
        // NoGimmicks Final
        public string NoGimmicksFinalState { get; set; }
        public string NoGimmicksNextAction { get; set; }

        // ═══════════════════════════════════════════════════════════════════════════════
        // TOTAL TRANSPARENCY / PROFIT FORENSICS LAYER (TT*)
        // Layered on top of NoGimmicks — no duplication; TT verdicts classify transparency
        // grade, balance-truth law, and real-money opening court at the absolute tier.
        // ═══════════════════════════════════════════════════════════════════════════════
        // TT Phase 0 — Baseline
        public string TTBaselineVerdict { get; set; }
        public string TTTopMoneyLeak { get; set; }
        public string TTTopMissedProfitSource { get; set; }
        public string TTExactRealMoneyBlocker { get; set; }
        public string TTExactLeverageBlocker { get; set; }
        // TT Phase 1 — Trade Forensics grade
        public string TTTradeForensicsVerdict { get; set; }
        // TT Phase 2 — Operator Diagnostics grade
        public string TTOperatorDiagnosticsVerdict { get; set; }
        // TT Phase 3 — Economic Blocker Map
        public string TTEconomicBlockerMapVerdict { get; set; }
        // TT Phase 4 — Balance-Truth Engine
        public string TTBalanceTruthEngineVerdict { get; set; }
        // TT Phase 5 — Analytics grade
        public string TTAnalyticsVerdict { get; set; }
        // TT Phase 6 — Edge Book
        public string TTEdgeBookVerdict { get; set; }
        // TT Phase 7 — Discovery/Factory/Court
        public string TTDiscoveryFactoryCourtVerdict { get; set; }
        // TT Phase 8 — Execution/Cost/Capture Drag
        public string TTExecutionCostDragVerdict { get; set; }
        // TT Phase 9 — Kill/Promote
        public string TTKillPromoteVerdict { get; set; }
        // TT Phase 10 — CI95
        public string TTCI95Verdict { get; set; }
        // TT Phase 11 — Retry / Prove-or-Replace
        public string TTRetryProveOrReplaceVerdict { get; set; }
        // TT Phase 12 — Real-Money Readiness court
        public string TTRealMoneyReadinessVerdict { get; set; }
        // TT Phase 13 — Mainnet Execution
        public string TTMainnetExecutionVerdict { get; set; }
        // TT Phase 14 — Real-Money Engine
        public string TTRealMoneyEngineVerdict { get; set; }
        // TT Phase 15 — Dynamic Risk / Leverage
        public string TTDynamicRiskVerdict { get; set; }
        public string TTLeverageVerdict { get; set; }
        // TT Phase 16 — Truth Unity
        public string TTTruthUnityVerdict { get; set; }
        // TT Phase 17 — Mainnet Open Gate
        public string TTMainnetOpenVerdict { get; set; }
        // TT Phase 18 — 30d Posture
        public string TT30dVerdict { get; set; }
        // TT Phase 19 — Maturity Gate
        public string TTMaturityVerdict { get; set; }
        public int TTMaturityStrongCount { get; set; }
        // TT Phase 20 — Preservation
        public string TTPreservationVerdict { get; set; }
        // TT Final
        public string TTFinalState { get; set; }
        public string TTNextAction { get; set; }

        // ═══ FINAL EDGE / CI95 / REAL-MONEY OPEN WAVE (FE) ═══
        // FE Phase 0 — Baseline Freeze
        public string FEBaselineVerdict { get; set; }
        // FE Phase 1 — Lost-Profit Anatomy Court
        public string FELostProfitAnatomyVerdict { get; set; }
        public string FELostProfitPrimaryOwner { get; set; }
        public string FELostProfitSecondaryOwner { get; set; }
        public double FELostProfitUsd { get; set; }
        public double FELostProfitPctOfGross { get; set; }
        // FE Phase 2 — What-To-Strengthen-Now Engine
        public string FEWhatToStrengthenNowVerdict { get; set; }
        public string FETopStrengthItem { get; set; }
        public string FETopKillItem { get; set; }
        // FE Phase 3 — Operator Diagnostics Absolute
        public string FEOperatorDiagnosticsVerdict { get; set; }
        // FE Phase 4 — Edge Book Domination
        public string FEEdgeBookVerdict { get; set; }
        public string FEEdgeKillList { get; set; }
        public string FEEdgeScaleList { get; set; }
        // FE Phase 5 — Discovery / Factory / Court
        public string FEDiscoveryFactoryCourtVerdict { get; set; }
        // FE Phase 6 — Execution / Cost / Capture
        public string FEExecutionCostDragVerdict { get; set; }
        public double FECaptureRatioPct { get; set; }
        // FE Phase 7 — Kill / Promote
        public string FEKillPromoteVerdict { get; set; }
        // FE Phase 8 — CI95 Crossing
        public string FECI95Verdict { get; set; }
        public string FECI95ExactBlockerOwner { get; set; }
        // FE Phase 9 — Retry / Prove-or-Replace
        public string FERetryProveOrReplaceVerdict { get; set; }
        // FE Phase 10 — Real-Money Readiness Court
        public string FERealMoneyReadinessVerdict { get; set; }
        public string FERealMoneyReadinessBlocker { get; set; }
        // FE Phase 11 — Mainnet Execution Proof
        public string FEMainnetExecutionVerdict { get; set; }
        // FE Phase 12 — Real-Money Engine Proof
        public string FERealMoneyEngineVerdict { get; set; }
        // FE Phase 13 — Dynamic Risk / Leverage Max
        public string FEDynamicRiskVerdict { get; set; }
        public string FELeverageVerdict { get; set; }
        // FE Phase 14 — Truth Unity Absolute
        public string FETruthUnityVerdict { get; set; }
        // FE Phase 15 — Mainnet Open Gate
        public string FEMainnetOpenVerdict { get; set; }
        // FE Phase 16 — 30D Posture
        public string FE30dVerdict { get; set; }
        // FE Phase 17 — Maturity Gate
        public string FEMaturityVerdict { get; set; }
        public int FEMaturityStrongCount { get; set; }
        // FE Phase 18 — Preservation
        public string FEPreservationVerdict { get; set; }
        // FE Final
        public string FEFinalState { get; set; }
        public string FENextAction { get; set; }

        // ═══ SPARSE PREDATORY HIGH-EV WAVE — NEW PHASES ═══
        // Phase 0 — Sparse Baseline Freeze
        public string FESparseBaselineVerdict { get; set; }
        public string FESparseBaselineEvent { get; set; }
        // Phase 1 — Exact Kill List Court
        public string FEExactKillListVerdict { get; set; }
        public string FEExactKillList { get; set; }
        public string FEDragFamiliesKilled { get; set; }
        public int FEDragFamiliesKilledCount { get; set; }
        public double FEKillListExpectedEvGain { get; set; }
        // Phase 2 — Sparse High-EV Law
        public string FESparseHighEvVerdict { get; set; }
        public int FESparseHighEvRejectedCount { get; set; }
        public double FESparseHighEvExpectedGain { get; set; }
        public double FESparseHighEvCostReduction { get; set; }
        // Phase 3 — Expectation-vs-Reality Engine
        public string FEExpectationVsRealityVerdict { get; set; }
        public string FETopExpectationGap { get; set; }
        public double FETopExpectationGapEvDamage { get; set; }
        // Phase 4 — Open / Close / Hold Anatomy
        public string FEOpenCloseHoldAnatomyVerdict { get; set; }
        public string FETopWeakCloseFamily { get; set; }
        public double FECloseDecisionEvDamage { get; set; }
        // Phase 5 — Underperformance Anatomy
        public string FEUnderperformanceAnatomyVerdict { get; set; }
        public string FETopUnderperformancePrimaryOwner { get; set; }
        public double FEUnderperformanceTotalUsd { get; set; }
        public double FEMissedProfitTotalUsd { get; set; }
        // Phase 6 — Cost-Resistance Engine
        public string FECostResistanceVerdict { get; set; }
        public string FECostKilledFamilies { get; set; }
        public double FECostKilledEvGain { get; set; }
        public double FECostResistanceScore { get; set; }

        // ── TOTAL ENDGAME OMEGA MASTER TZ WAVE ────────────────────────────

        // Phase 0 — Total Endgame Baseline Freeze
        public string FETotalEndgameWaveEvent { get; set; }
        public string FETotalEndgameBaselineClassification { get; set; }
        public double FEBaselineGrossExpectancy { get; set; }
        public double FEBaselineNetExpectancy { get; set; }
        public double FEBaselineCostBurden { get; set; }
        public string FEBaselineTopMoneyLeak { get; set; }
        public string FEBaselineStrongestEdgeSurface { get; set; }
        public string FEBaselineWeakestDragSurface { get; set; }
        public string FEBaselineRealMoneyBlocker { get; set; }
        public string FEBaselineTradeFrequencyState { get; set; }

        // Phase 7 — Lost-Profit Anatomy (enhanced)
        public string FELostProfitFixPriority { get; set; }
        public double FELostProfitEvGainIfFixed { get; set; }
        public double FELostProfitPctOfNet { get; set; }

        // Phase 8 — Edge Book Domination (enhanced)
        public string FEEdgeBookTopPredatory { get; set; }
        public string FEEdgeBookTopDrag { get; set; }
        public double FEEdgeBookPredatoryEvGain { get; set; }
        public double FEEdgeBookDragEvDamage { get; set; }

        // Phase 9 — Discovery / Factory / Court (enhanced)
        public double FEDiscoveryQualityScore { get; set; }
        public double FEDiscoveryNoiseRatio { get; set; }
        public string FEDiscoveryTopContributor { get; set; }
        public double FECourtPrecisionRatio { get; set; }

        // Phase 10 — Execution / Cost / Capture (enhanced)
        public string FETopCostSink { get; set; }
        public double FECaptureLeak { get; set; }
        public string FEExecutionTopLeakSource { get; set; }
        public double FEExecutionRegretRatio { get; set; }

        // Phase 11 — What-to-Strengthen-Now Absolute (enhanced)
        public string FETop3StrengthItems { get; set; }
        public string FETop3KillItems { get; set; }
        public string FETop3ScaleItems { get; set; }
        public string FETop3EvGainFixes { get; set; }

        // Phase 12 — CI95 Crossing Wave (enhanced)
        public double FECI95Low { get; set; }
        public double FECI95High { get; set; }
        public double FECI95GapToRealMoney { get; set; }
        public double FECI95RunsNeeded { get; set; }
        public string FECI95CounterfactualBundle { get; set; }

        // ── TOTAL MONEY-LOSS ERADICATION / REAL-MONEY ASCENSION MASTER TZ ─

        // Phase 0 — Final Loss Baseline Freeze
        public string FEMoneyLossWaveEvent { get; set; }
        public string FEMoneyLossBaselineClassification { get; set; }
        public double FEBaselineFullyLoadedExpectancy { get; set; }
        public string FEBaselineTopMissedProfitSource { get; set; }
        public string FEBaselineExactCI95Blocker { get; set; }
        public int    FEBaselineCostKilledFamilyCount { get; set; }
        public double FEBaselineUnderperformanceTotalUsd { get; set; }
        public double FEBaselineMissedProfitTotalUsd { get; set; }

        // Phase 1 — Exact Money-Loss Owner Map
        public string FEMoneyLossOwnerMapVerdict { get; set; }
        public string FEMoneyLossTopOwner { get; set; }
        public double FEMoneyLossTopOwnerUsd { get; set; }
        public string FEMoneyLossSecondOwner { get; set; }
        public double FEMoneyLossFromWeakEdgeUsd { get; set; }
        public double FEMoneyLossFromCostStackUsd { get; set; }
        public double FEMoneyLossFromBadExitUsd { get; set; }

        // Phase 3 — Sparse Premium High-EV Trade Law (enhanced)
        public double FESparseHighEvMinEdgeThreshold { get; set; }
        public double FESparseHighEvMinMoveToCostRatio { get; set; }

        // Phase 4 — Expectation-vs-Reality Engine (enhanced)
        public string FEExpectationRealityGapBundle { get; set; }

        // Phase 5 — Open/Close/Hold Anatomy (enhanced)
        public double FEOpenCloseHoldEvDamageTotal { get; set; }

        // Phase 6 — Underperformance / Missed-Profit (enhanced)
        public string FEUnderperformanceBetterAlternative { get; set; }

        // Phase 7 — Cost-Resistance Engine (enhanced)
        public string FECostResistanceTopCostKilledFamily { get; set; }
        public double FECostResistanceEvGainFromKill { get; set; }

        // Phase 8 — Edge-Book Domination (enhanced)
        public string FEEdgeDominationList { get; set; }

        // Phase 9 — Discovery / Factory / Court (enhanced)
        public double FEDiscoveryFactoryDeadWeightRatio { get; set; }

        // Phase 12 — CI95 Crossing Wave (enhanced)
        public double FECI95GapToLeverageThreshold { get; set; }
        public string FECI95ExactBlockerChildren { get; set; }

        // Phase 13 — Retry / Prove-or-Replace (enhanced)
        public int    FERetryEligibilityCount { get; set; }

        // ── TOTAL PROFIT DOMINATION / EDGE-QUALITY / CI95 MASTER TZ ──────

        // Phase 0 — Final Master Baseline Freeze
        public string FEProfitDominationWaveEvent { get; set; }
        public string FEProfitBaselineClassification { get; set; }
        public string FEBaselineAllVerdictsBundle { get; set; }
        public string FEBaselineExactBlockerBundle { get; set; }

        // Phase 1 — Money-Loss Owner Map to Policy Court
        public string FEMoneyLossOwnerPolicyVerdict { get; set; }
        public string FEMoneyLossOwnerPolicyEnforcementBundle { get; set; }

        // Phase 2 — Exact Kill List Enforcement
        public string FEKillListEnforcedVerdict { get; set; }
        public string FEKillListEnforcedFamilies { get; set; }
        public int    FEKillListEnforcedCount { get; set; }

        // Phase 3 — Sparse Premium High-EV Law (enforced)
        public double FESparseHighEvMinConfidenceThreshold { get; set; }
        public double FESparseHighEvMinPayoffRatio { get; set; }
        public int    FESparseHighEvRejectedFamilyCount { get; set; }

        // Phase 4 — Expectation-vs-Reality (imperialize)
        public string FEExpectationRealityTopGapOwner { get; set; }
        public double FEExpectationRealityTopGapEvDamage { get; set; }
        public string FEExpectationRealityTopCostGap { get; set; }

        // Phase 5 — Open/Close/Hold Anatomy (imperialize)
        public string FEOpenCloseHoldTopWeakCloseReason { get; set; }
        public double FEOpenCloseHoldCloseEvDamage { get; set; }
        public double FEOpenCloseHoldHoldEvDamage { get; set; }

        // Phase 6 — Underperformance / Missed-Profit (imperialize)
        public string FEUnderperformanceTopOwner { get; set; }
        public double FEUnderperformanceEvGainFromFix { get; set; }
        public double FECI95GainFromUnderperformanceFix { get; set; }

        // Phase 7 — Cost-Resistance (imperialize)
        public string FECostResistanceClassifiedBundle { get; set; }
        public double FECostResistanceCostBurdenPct { get; set; }

        // Phase 8 — Edge-Book (domination wave)
        public string FEEdgeBookKillList { get; set; }
        public string FEEdgeBookScaleList { get; set; }
        public int    FEEdgeBookDragCount { get; set; }
        public int    FEEdgeBookPredatoryCount { get; set; }

        // Phase 9 — Discovery / Factory / Court (premium-selective)
        public string FEDiscoveryPremiumSelectiveVerdict { get; set; }
        public double FEDiscoveryFalseAdmitEstimate { get; set; }

        // Phase 10 — Execution / Cost / Capture (annihilation)
        public string FEExecutionLeakBundle { get; set; }
        public double FEExecutionProfitLostFromWeakEdge { get; set; }
        public double FEExecutionProfitLostFromHighCost { get; set; }

        // Phase 11 — WTS-Now (absolute top-20)
        public string FEWTSAbsoluteTopStrengthBundle { get; set; }
        public string FEWTSAbsoluteTopKillBundle { get; set; }
        public string FEWTSAbsoluteTopEvGainBundle { get; set; }

        // Phase 12 — CI95 Crossing (crossing attempt)
        public string FECI95CrossingAttemptBundle { get; set; }
        public double FECI95CounterfactualIfKillFixed { get; set; }
        public double FECI95CounterfactualIfCostFixed { get; set; }
        public double FECI95CounterfactualIfCombinedFixed { get; set; }

        // ── ABSOLUTE ONE-BUNDLE REAL-MONEY CROSS / TOTAL EDGE-QUALITY / TOTAL LOSS-ERADICATION MASTER TZ ──

        // Phase 0 — Profit-Domination Baseline Freeze
        public string FEOneBundleWaveEvent { get; set; }
        public string FEOneBundleBaselineClassification { get; set; }

        // Phase 1 — Exact Live-Cross Bundle Court
        public string FELiveCrossBundleVerdict { get; set; }
        public double FELiveCrossBundleKillOnlyCI95Uplift { get; set; }
        public double FELiveCrossBundleCostOnlyCI95Uplift { get; set; }
        public double FELiveCrossBundleCombinedMinimalCI95Uplift { get; set; }
        public string FELiveCrossBundleCombinedMinimalOwnerSet { get; set; }

        // Phase 2 — Money-Loss Owner Policy Absolute Enforcement
        public string FEMoneyLossOwnerPolicyAbsoluteBundle { get; set; }

        // Phase 3 — Exact Kill List Absolute Enforcement
        public string FEKillListAbsoluteEnforcedBundle { get; set; }
        public int    FEKillListHardKillCount { get; set; }

        // Phase 4 — Sparse Premium High-EV Law Absolute Enforcement
        public string FESparseHighEvAbsoluteBundle { get; set; }
        public int    FESparseHighEvForbiddenFamilyCount { get; set; }

        // Phase 5 — Expectation-vs-Reality Imperial Closure
        public string FEExpectationRealityImperialBundle { get; set; }

        // Phase 6 — Open / Close / Hold Imperial Closure
        public string FEOpenCloseHoldImperialBundle { get; set; }

        // Phase 7 — Underperformance / Missed-Profit Imperial Closure
        public string FEUnderperformanceImperialBundle { get; set; }

        // Phase 8 — Cost-Resistance Imperial Closure
        public string FECostResistanceImperialBundle { get; set; }

        // Phase 9 — Edge-Book Strong Upgrade
        public string FEEdgeBookUpgradeBundle { get; set; }

        // Phase 10 — Discovery / Factory / Court Premium Domination
        public string FEDiscoveryPremiumDominationBundle { get; set; }

        // Phase 11 — Execution / Cost / Capture Material Reduction
        public string FEExecutionDragMateriallyReducedBundle { get; set; }
        public double FEExecutionLeakTotalUsd { get; set; }

        // Phase 12 — WTS-Now Absolute
        public string FEWTSNowAbsoluteBundle { get; set; }

        // Phase 13 — CI95 Live Cross (enforced)
        public string FECI95LiveCrossVerdict { get; set; }
        public double FECI95EnforcedCI95HighAfterCombined { get; set; }
        public double FECI95EnforcedCI95LowAfterCombined { get; set; }

        // Phase 14 — Retry / Prove-or-Replace Hard Max
        public string FERetryHardMaxBundle { get; set; }

        // Phase 15 — Real-Money Readiness Closure Court
        public string FERealMoneyClosureVerdict { get; set; }
        public string FERealMoneyClosureBlocker { get; set; }

        // Phase 16 — Mainnet Execution Proof
        public string FEMainnetExecutionProofBundle { get; set; }

        // Phase 17 — Real-Money Engine Proof
        public string FERealMoneyEngineProofBundle { get; set; }

        // Phase 18 — Dynamic Risk / Leverage Max
        public string FEDynamicRiskMaxBundle { get; set; }

        // Phase 19 — Truth Unity Absolute
        public string FETruthUnityAbsoluteBundle { get; set; }

        // Phase 20 — Mainnet Open Gate
        public string FEMainnetOpenGateBundle { get; set; }

        // Phase 21 — 30D Posture
        public string FE30dPostureBundle { get; set; }

        // Phase 22 — Ideal Maturity Gate
        public int    FEIdealMaturityGateCount { get; set; }
        public string FEIdealMaturityGateBundle { get; set; }

        // Phase 23 — Preservation Law
        public string FEPreservationLawBundle { get; set; }

        // Phase 0 — Post-OneBundle Baseline Freeze (DemoPerfectionMasterTZ)
        public string FEDemoPerfectionWaveEvent { get; set; }
        public string FEDemoBaselineClassification { get; set; }
        // Phase 1 — Mainnet Freeze Enforcement
        public string FEDemoMainnetFreezeVerdict { get; set; }
        public string FEDemoMainnetFreezeBundle { get; set; }
        // Phase 2 — Demo Perfection Score Model
        public double FEDemoPerfectionScore { get; set; }
        public string FEDemoPerfectionScoreVerdict { get; set; }
        public string FEDemoWeakestPillar { get; set; }
        public string FEDemoStrongestPillar { get; set; }
        // Phase 3 — Total Money-Loss Owner Map
        public string FEDemoMoneyLossOwnerMapVerdict { get; set; }
        public string FEDemoTopLossOwner { get; set; }
        public double FEDemoTopLossOwnerEvDamage { get; set; }
        // Phase 4 — Trade Forensics Engine
        public string FEDemoTradeForensicsVerdict { get; set; }
        public int    FEDemoForensicsPremiumValidCount { get; set; }
        // Phase 5 — Operator Profit Diagnostics
        public string FEDemoOperatorDiagnosticsVerdict { get; set; }
        public string FEDemoTopMoneyLeakBundle { get; set; }
        // Phase 6 — Expectation-vs-Reality Absolute
        public string FEDemoExpectationRealityVerdict { get; set; }
        public string FEDemoTopExpectationGapOwner { get; set; }
        // Phase 7 — Open/Close/Hold Anatomy Absolute
        public string FEDemoOpenCloseHoldVerdict { get; set; }
        public string FEDemoOpenCloseHoldBundle { get; set; }
        // Phase 8 — Underperformance / Missed-Profit Absolute
        public string FEDemoUnderperformanceVerdict { get; set; }
        public double FEDemoTotalUnderperformanceUsd { get; set; }
        // Phase 9 — Cost-Resistance Absolute
        public string FEDemoCostResistanceVerdict { get; set; }
        public string FEDemoCostResistanceBundle { get; set; }
        // Phase 10 — Exact Kill List Runtime Enforcement
        public string FEDemoKillListVerdict { get; set; }
        public int    FEDemoKillNowCount { get; set; }
        public string FEDemoKillListEnforcementBundle { get; set; }
        // Phase 11 — Sparse Premium Law Runtime Enforcement
        public string FEDemoSparsePremiumVerdict { get; set; }
        public double FEDemoMinFullyLoadedEdgeThreshold { get; set; }
        public string FEDemoSparsePremiumBundle { get; set; }
        // Phase 12 — Edge-Book Domination Wave
        public string FEDemoEdgeBookVerdict { get; set; }
        public int    FEDemoDominationGradeEdgeCount { get; set; }
        public string FEDemoEdgeBookDominationBundle { get; set; }
        // Phase 13 — Discovery / Factory / Court Premium-Selective
        public string FEDemoDiscoveryCourtVerdict { get; set; }
        // Phase 14 — Execution / Cost / Capture Material Reduction
        public string FEDemoExecutionDragVerdict { get; set; }
        public double FEDemoTotalExecutionLeakUsd { get; set; }
        // Phase 15 — Full Positive Confidence Wave
        public string FEDemoCI95LowVerdict { get; set; }
        public double FEDemoCI95LowGapToZero { get; set; }
        // Phase 16 — Balance-Truth Capital Engine Absolute
        public string FEDemoBalanceTruthVerdict { get; set; }
        public string FEDemoBalanceTruthBundle { get; set; }
        // Phase 17 — Dynamic Risk Analytics Max / Leverage Frozen
        public string FEDemoDynamicRiskVerdict { get; set; }
        public string FEDemoDynamicRiskBundle { get; set; }
        // Phase 18 — Truth Unity Absolute
        public string FEDemoTruthUnityVerdict { get; set; }
        public string FEDemoTruthUnityBundle { get; set; }
        // Phase 19 — Anti-Regression Wall Absolute
        public string FEDemoAntiRegressionVerdict { get; set; }
        public int    FEDemoAntiRegressionNewTestCount { get; set; }
        public string FEDemoAntiRegressionBundle { get; set; }
        // Phase 20 — Ideal Demo Lawful State Court
        public string FEDemoLawfulStateVerdict { get; set; }
        public string FEDemoNextAction { get; set; }
        // Phase 21 — 30D Posture for Demo Only
        public string FEDemo30DVerdict { get; set; }
        public string FEDemo30DBlockerOwner { get; set; }
        // Phase 22 — Ideal Maturity Gate
        public string FEDemoMaturityGateVerdict { get; set; }
        public int    FEDemoMaturityGateCount { get; set; }
        public string FEDemoMaturityGateBundle { get; set; }
        // Phase 23 — Canonical Publication / Preservation Law
        public string FEDemoPreservationVerdict { get; set; }
        public string FEDemoPreservationBundle { get; set; }

        // Phase 0 — Demo-Perfection Baseline Freeze (UniverseDominationMasterTZ)
        public string FEUnivDomWaveEvent { get; set; }
        public string FEUnivDomBaselineClassification { get; set; }
        // Phase 1 — Symbol Universe Score Model
        public string FEUnivSymbolUniverseVerdict { get; set; }
        public int    FEUnivSymbolTotalCount { get; set; }
        public int    FEUnivSymbolStrongCount { get; set; }
        public int    FEUnivSymbolPredatoryCount { get; set; }
        public int    FEUnivSymbolDominationCount { get; set; }
        public int    FEUnivSymbolDragCount { get; set; }
        public string FEUnivTopSymbol { get; set; }
        // Phase 2 — Edge Universe Score Model
        public string FEUnivEdgeUniverseVerdict { get; set; }
        public int    FEUnivEdgeTotalCount { get; set; }
        public int    FEUnivEdgeStrongCount { get; set; }
        public int    FEUnivEdgePredatoryCount { get; set; }
        public int    FEUnivEdgeDominationCount { get; set; }
        public int    FEUnivEdgeDragCount { get; set; }
        // Phase 3 — Family / Motif / Regime Expansion Engine
        public string FEUnivFamilyMotifRegimeVerdict { get; set; }
        public int    FEUnivFamilyCount { get; set; }
        public int    FEUnivMotifCount { get; set; }
        public int    FEUnivRegimeCount { get; set; }
        // Phase 4 — Premium Discovery Breadth Law
        public string FEUnivPremiumDiscoveryVerdict { get; set; }
        public double FEUnivDiscoveryBreadthScore { get; set; }
        public double FEUnivBreadthWithoutDecayScore { get; set; }
        // Phase 5 — Correlation / Overlap / Cluster Law
        public string FEUnivCorrelationLawVerdict { get; set; }
        public string FEUnivCorrelationBundle { get; set; }
        // Phase 6 — Cross-Symbol Allocator / Portfolio Intelligence
        public string FEUnivPortfolioIntelligenceVerdict { get; set; }
        public int    FEUnivBestTradeSetSize { get; set; }
        public double FEUnivBestTradeSetEvTotal { get; set; }
        // Phase 7 — Coin Coverage Diagnostics
        public string FEUnivCoinCoverageVerdict { get; set; }
        public int    FEUnivCoveredSymbolCount { get; set; }
        public int    FEUnivStrongSymbolCount { get; set; }
        // Phase 8 — Edge Coverage Diagnostics
        public string FEUnivEdgeCoverageVerdict { get; set; }
        public int    FEUnivActiveEdgeCount { get; set; }
        public int    FEUnivStrongEdgeCount { get; set; }
        // Phase 9 — Where-to-Expand-Next Engine
        public string FEUnivWhereToExpandVerdict { get; set; }
        public string FEUnivTopExpandTarget { get; set; }
        public string FEUnivTopExpandBundle { get; set; }
        // Phase 10 — Symbol Universe Runtime Expansion
        public string FEUnivSymbolExpansionVerdict { get; set; }
        public int    FEUnivSymbolsAdmittedCount { get; set; }
        public int    FEUnivSymbolsKilledCount { get; set; }
        public string FEUnivSymbolExpansionBundle { get; set; }
        // Phase 11 — Edge Universe Runtime Expansion
        public string FEUnivEdgeExpansionVerdict { get; set; }
        public int    FEUnivEdgesAdmittedCount { get; set; }
        public int    FEUnivEdgesKilledCount { get; set; }
        public string FEUnivEdgeExpansionBundle { get; set; }
        // Phase 12 — Sparse Premium Law Across Wider Universe
        public string FEUnivSparseWideLawVerdict { get; set; }
        public string FEUnivSparseWideLawBundle { get; set; }
        // Phase 13 — Edge-Book Domination Wave
        public string FEUnivEdgeBookVerdict { get; set; }
        public string FEUnivEdgeBookBundle { get; set; }
        // Phase 14 — Discovery / Factory / Court Universe Domination
        public string FEUnivDiscoveryUniverseVerdict { get; set; }
        // Phase 15 — Execution / Cost / Capture Across Wider Universe
        public string FEUnivExecutionWideVerdict { get; set; }
        public double FEUnivWideExecutionLeakUsd { get; set; }
        // Phase 16 — Full Positive Confidence Wave
        public string FEUnivCI95LowVerdict { get; set; }
        public double FEUnivCI95LowGapToZero { get; set; }
        // Phase 17 — Balance-Truth Portfolio Engine Absolute
        public string FEUnivBalanceTruthPortfolioVerdict { get; set; }
        public string FEUnivBalanceTruthPortfolioBundle { get; set; }
        // Phase 18 — Dynamic Risk Analytics Max / Leverage Still Frozen
        public string FEUnivDynamicRiskVerdict { get; set; }
        // Phase 19 — Operator + Autonomy Truth Absolute
        public string FEUnivTruthAbsoluteVerdict { get; set; }
        public string FEUnivTruthAbsoluteBundle { get; set; }
        // Phase 20 — Anti-Regression Wall for Wider Universe
        public string FEUnivWideAntiRegressionVerdict { get; set; }
        public int    FEUnivWideAntiRegressionNewTestCount { get; set; }
        // Phase 21 — Ideal Demo Lawful State Court
        public string FEUnivDemoLawfulStateVerdict { get; set; }
        public string FEUnivDemoNextAction { get; set; }
        // Phase 22 — Demo 30D Universe Posture
        public string FEUnivDemo30DVerdict { get; set; }
        // Phase 23 — Ideal Maturity Gate
        public string FEUnivMaturityGateVerdict { get; set; }
        public int    FEUnivMaturityGateCount { get; set; }
        public string FEUnivMaturityGateBundle { get; set; }
        // Phase 24 — Canonical Publication / Preservation Law
        public string FEUnivPreservationVerdict { get; set; }
        public string FEUnivPreservationBundle { get; set; }

        // Phase 0 — Universe Baseline Freeze (TotalProfitMaxMasterTZ)
        public string FETpmWaveEvent { get; set; }
        public string FETpmBaselineClassification { get; set; }
        // Phase 1 — Telegram Full Audit Court
        public string FETpmTelegramAuditVerdict { get; set; }
        public int    FETpmTelegramFamiliesCovered { get; set; }
        public string FETpmTelegramAuditBundle { get; set; }
        // Phase 2 — Telegram Profit-Causality Engine
        public string FETpmTelegramCausalityVerdict { get; set; }
        public string FETpmTopMoneyLeakNow { get; set; }
        public string FETpmTopMissedProfitOwner { get; set; }
        // Phase 3 — Total Profit-Limiter Map
        public string FETpmProfitLimiterMapVerdict { get; set; }
        public string FETpmTopLimiterOwner { get; set; }
        public double FETpmTopLimiterEvDamage { get; set; }
        public string FETpmProfitLimiterBundle { get; set; }
        // Phase 4 — Discovery Speed Diagnostics
        public string FETpmDiscoverySpeedVerdict { get; set; }
        public double FETpmDiscoveryBreadthScore { get; set; }
        public double FETpmDiscoveryFalseAdmitRate { get; set; }
        // Phase 5 — Premium Symbol-Universe Expansion
        public string FETpmSymbolExpansionVerdict { get; set; }
        public int    FETpmSymbolTotalCount { get; set; }
        public int    FETpmSymbolProfitContributors { get; set; }
        // Phase 6 — Premium Edge-Universe Expansion
        public string FETpmEdgeExpansionVerdict { get; set; }
        public int    FETpmEdgeTotalCount { get; set; }
        public int    FETpmEdgeProfitContributors { get; set; }
        // Phase 7 — Family / Motif / Regime Diversity Engine
        public string FETpmDiversityEngineVerdict { get; set; }
        public int    FETpmDiversityFamilyCount { get; set; }
        public int    FETpmDiversityMotifCount { get; set; }
        public int    FETpmDiversityRegimeCount { get; set; }
        // Phase 8 — Faster Premium Candidate Pipeline
        public string FETpmCandidatePipelineVerdict { get; set; }
        public double FETpmCandidatePipelineScore { get; set; }
        // Phase 9 — Candidate-Queue Quality Analytics
        public string FETpmCandidateQueueVerdict { get; set; }
        public int    FETpmCandidateQueuePremiumCount { get; set; }
        public double FETpmCandidateQueueEvDensity { get; set; }
        // Phase 10 — Portfolio Intelligence Across Wider Universe
        public string FETpmPortfolioVerdict { get; set; }
        public int    FETpmPortfolioBestSetSize { get; set; }
        public double FETpmPortfolioProfitTotal { get; set; }
        // Phase 11 — What Increases Profit Most Now Engine
        public string FETpmProfitGainEngineVerdict { get; set; }
        public string FETpmTopProfitGainOwner { get; set; }
        public double FETpmTopProfitGainEvGain { get; set; }
        // Phase 12 — What Reduces Profit Most Now Engine
        public string FETpmProfitLossEngineVerdict { get; set; }
        public string FETpmTopProfitDestroyerOwner { get; set; }
        public double FETpmTopProfitDestroyerEvDamage { get; set; }
        // Phase 13 — Sparse Premium Law Across Faster Wider Universe
        public string FETpmSparseFastWideVerdict { get; set; }
        public string FETpmSparseFastWideBundle { get; set; }
        // Phase 14 — Edge-Book Domination Wave
        public string FETpmEdgeBookVerdict { get; set; }
        public string FETpmEdgeBookBundle { get; set; }
        // Phase 15 — Discovery / Factory / Court Total Profit Domination
        public string FETpmDiscoveryTotalVerdict { get; set; }
        // Phase 16 — Execution / Cost / Capture Total Profit Reduction
        public string FETpmExecutionTotalVerdict { get; set; }
        public double FETpmExecutionTotalLeakUsd { get; set; }
        // Phase 17 — Full Positive Confidence Wave
        public string FETpmCI95LowVerdict { get; set; }
        public double FETpmCI95LowGapToZero { get; set; }
        // Phase 18 — Balance-Truth Portfolio Engine Absolute
        public string FETpmBalancePortfolioVerdict { get; set; }
        public string FETpmBalancePortfolioBundle { get; set; }
        // Phase 19 — Dynamic Risk Analytics Max / Leverage Still Frozen
        public string FETpmDynamicRiskVerdict { get; set; }
        // Phase 20 — Operator + Autonomy Truth Absolute
        public string FETpmTruthTotalVerdict { get; set; }
        public string FETpmTruthTotalBundle { get; set; }
        // Phase 21 — Wide Anti-Regression Wall
        public string FETpmWideWallVerdict { get; set; }
        public int    FETpmWideWallNewTestCount { get; set; }
        // Phase 22 — Ideal Demo Lawful State Court
        public string FETpmDemoLawfulStateVerdict { get; set; }
        public string FETpmDemoNextAction { get; set; }
        // Phase 23 — Demo 30D Total-Profit Posture
        public string FETpmDemo30DVerdict { get; set; }
        // Phase 24 — Ideal Maturity Gate
        public string FETpmMaturityGateVerdict { get; set; }
        public int    FETpmMaturityGateCount { get; set; }
        public string FETpmMaturityGateBundle { get; set; }
        // Phase 25 — Canonical Publication / Preservation Law
        public string FETpmPreservationVerdict { get; set; }
        public string FETpmPreservationBundle { get; set; }
        // Phase 0 — Total-Profit Baseline Freeze (BalanceTruthOmegaMasterTZ)
        public string FEBtoWaveEvent { get; set; }
        public string FEBtoBaselineClassification { get; set; }
        // Phase 1 — Absolute Balance-Truth Engine
        public string FEBtoBalanceTruthVerdict { get; set; }
        public double FEBtoSafeDeployableCapital { get; set; }
        public double FEBtoLawfulMaxExposure { get; set; }
        public string FEBtoBalanceTruthBundle { get; set; }
        // Phase 2 — Total Profit-Limiter Map Absolute
        public string FEBtoProfitLimiterMapVerdict { get; set; }
        public string FEBtoProfitLimiterTopOwner { get; set; }
        public double FEBtoProfitLimiterTopEvDamage { get; set; }
        public string FEBtoProfitLimiterBundle { get; set; }
        // Phase 3 — What Increases Profit Most Now Absolute
        public string FEBtoProfitGainVerdict { get; set; }
        public string FEBtoProfitGainTopOwner { get; set; }
        public double FEBtoProfitGainTopEvGain { get; set; }
        // Phase 4 — What Reduces Profit Most Now Absolute
        public string FEBtoProfitLossVerdict { get; set; }
        public string FEBtoProfitLossTopOwner { get; set; }
        public double FEBtoProfitLossTopEvDamage { get; set; }
        // Phase 5 — Faster Premium Discovery Engine
        public string FEBtoDiscoverySpeedVerdict { get; set; }
        public double FEBtoDiscoveryBreadthScore { get; set; }
        public double FEBtoDiscoveryFalseAdmitRate { get; set; }
        // Phase 6 — Wider Premium Symbol Universe
        public string FEBtoSymbolUniverseVerdict { get; set; }
        public int    FEBtoSymbolTotalCount { get; set; }
        public int    FEBtoSymbolPredatoryCount { get; set; }
        public string FEBtoSymbolBundle { get; set; }
        // Phase 7 — Wider Premium Edge Universe
        public string FEBtoEdgeUniverseVerdict { get; set; }
        public int    FEBtoEdgeTotalCount { get; set; }
        public int    FEBtoEdgePredatoryCount { get; set; }
        // Phase 8 — Deeper Family / Motif / Regime Engine
        public string FEBtoDiversityVerdict { get; set; }
        public int    FEBtoDiversityFamilyCount { get; set; }
        public int    FEBtoDiversityMotifCount { get; set; }
        public int    FEBtoDiversityRegimeCount { get; set; }
        // Phase 9 — Correlation / Overlap / Cluster Law Absolute
        public string FEBtoCorrelationVerdict { get; set; }
        public string FEBtoCorrelationBundle { get; set; }
        // Phase 10 — Portfolio Intelligence Absolute
        public string FEBtoPortfolioVerdict { get; set; }
        public int    FEBtoPortfolioBestSetSize { get; set; }
        public double FEBtoPortfolioEvTotal { get; set; }
        public string FEBtoPortfolioBundle { get; set; }
        // Phase 11 — Dynamic Sizing Analytics Max
        public string FEBtoDynamicSizingVerdict { get; set; }
        public string FEBtoDynamicSizingBundle { get; set; }
        // Phase 12 — Sparse Premium Law Across Dynamic Wide Machine
        public string FEBtoSparseDynamicVerdict { get; set; }
        public string FEBtoSparseDynamicBundle { get; set; }
        // Phase 13 — Edge-Book Domination Wave
        public string FEBtoEdgeBookVerdict { get; set; }
        public string FEBtoEdgeBookBundle { get; set; }
        // Phase 14 — Discovery / Factory / Court Total Domination
        public string FEBtoDiscoveryTotalVerdict { get; set; }
        // Phase 15 — Execution / Cost / Capture Total Improvement
        public string FEBtoExecutionTotalVerdict { get; set; }
        public double FEBtoExecutionLeakUsd { get; set; }
        // Phase 16 — Telegram / Operator / Autonomy Absolute
        public string FEBtoTruthTotalVerdict { get; set; }
        public string FEBtoTruthTopLeak { get; set; }
        public string FEBtoTruthTopMissedProfit { get; set; }
        // Phase 17 — Full Positive Confidence Wave
        public string FEBtoCI95LowVerdict { get; set; }
        public double FEBtoCI95LowGapToZero { get; set; }
        // Phase 18 — Mainnet Preparation Court
        public string FEBtoMainnetPrepVerdict { get; set; }
        public string FEBtoMainnetPrepBundle { get; set; }
        // Phase 19 — Mainnet Switch Forbidden Court
        public string FEBtoMainnetSwitchForbiddenVerdict { get; set; }
        public string FEBtoMainnetSwitchForbiddenBundle { get; set; }
        // Phase 20 — Mainnet Switch Allowed Court (Dry Only)
        public string FEBtoMainnetSwitchAllowedVerdict { get; set; }
        public string FEBtoMainnetSwitchAllowedBundle { get; set; }
        // Phase 21 — Wide Anti-Regression Wall
        public string FEBtoWideWallVerdict { get; set; }
        public int    FEBtoWideWallNewTestCount { get; set; }
        // Phase 22 — Ideal Demo Lawful State Court
        public string FEBtoDemoLawfulStateVerdict { get; set; }
        public string FEBtoDemoNextAction { get; set; }
        // Phase 23 — Demo 30D Total-Profit Posture
        public string FEBtoDemo30DVerdict { get; set; }
        // Phase 24 — Ideal Maturity Gate
        public string FEBtoMaturityGateVerdict { get; set; }
        public int    FEBtoMaturityGateCount { get; set; }
        public string FEBtoMaturityGateBundle { get; set; }
        // Phase 25 — Canonical Publication / Preservation Law
        public string FEBtoPreservationVerdict { get; set; }
        public string FEBtoPreservationBundle { get; set; }

        // ═══════════════════════════════════════════════════════════════════
        // CHANGE 116 — MAXIMAL ANALYTICS UPGRADE WAVE (shadow-only)
        // ═══════════════════════════════════════════════════════════════════

        // A: Unified Allocator Shadow Recommendation
        // Top-N unified edge entries with normalized recommended weights;
        // verdict on whether shadow recommendation matches or diverges from
        // the current legacy execution lane split.
        public string UnifiedAllocatorShadowTop1 { get; set; }
        public string UnifiedAllocatorShadowTop2 { get; set; }
        public string UnifiedAllocatorShadowTop3 { get; set; }
        public double UnifiedAllocatorShadowTop1Weight { get; set; }
        public double UnifiedAllocatorShadowTop2Weight { get; set; }
        public double UnifiedAllocatorShadowTop3Weight { get; set; }
        public double UnifiedAllocatorShadowTop1Confidence { get; set; }
        public string UnifiedAllocatorShadowVsLegacyVerdict { get; set; }
        public string UnifiedAllocatorShadowRecommendationVerdict { get; set; }

        // B: Execution Intelligence Shadow Expansion
        // Fill-quality composite, maker/taker policy recommendation,
        // slippage readiness verdict, execution cost attribution by close reason.
        public double ExecutionFillQualityScore { get; set; }
        public string ExecutionMakerTakerRecommendation { get; set; }
        public string ExecutionSlippageReadinessVerdict { get; set; }
        public string ExecutionCostAttributionByCloseReason { get; set; }
        public string ExecutionIntelligenceExpansionVerdict { get; set; }

        // C: Entry/Exit/Capture Owner Map
        // Maps top 3 profit leakage surfaces to their exact code owners
        // and remediation paths. Derived from cost/context evidence.
        public string CaptureLeakOwner1 { get; set; }
        public string CaptureLeakOwner2 { get; set; }
        public string CaptureLeakOwner3 { get; set; }
        public string CaptureLeakFixPath1 { get; set; }
        public string CaptureLeakFixPath2 { get; set; }
        public string CaptureLeakFixPath3 { get; set; }
        public string EntryExitCaptureOwnerMapVerdict { get; set; }

        // D: Long/Short Foundation Readiness
        // Directional evidence counters and readiness verdict.
        // Explicit instrumentation blocker published when side field is absent.
        public int ObservedLongCloseCount { get; set; }
        public int ObservedShortCloseCount { get; set; }
        public bool LongOnlyModeActive { get; set; }
        public string ShortFoundationReadiness { get; set; }
        public string DirectionalBiasVerdict { get; set; }
        public string LongShortFoundationBlocker { get; set; }

        // E: Discovery Growth Blockers
        // Blocker map for discovery throughput bottlenecks:
        // conversion rate, throughput indicators, scaling verdict.
        public string DiscoveryBlockerMap1 { get; set; }
        public string DiscoveryBlockerMap2 { get; set; }
        public string DiscoveryBlockerMap3 { get; set; }
        public double DiscoveryAdmissionConversionRate { get; set; }
        public double DiscoveryZombieRatio { get; set; }
        public int DiscoveryLiveAdmittedCount { get; set; }
        public string DiscoveryGrowthScalingVerdict { get; set; }

        // F: Repo Hygiene Telemetry
        // Root clutter counts, runtime temp/obsolete artifact counts,
        // hygiene verdict and action hints.
        public int RepoRuntimeLiveFileCount { get; set; }
        public int RepoRuntimeProofFileCount { get; set; }
        public int RepoRuntimeTmpFileCount { get; set; }
        public int RepoRootLooseFileCount { get; set; }
        public string RepoHygieneVerdict { get; set; }
        public string RepoHygieneActionHint { get; set; }

        // G: Decision Trace Coverage
        // Fraction of WeaknessMap entries that have concrete (non-UNAVAILABLE) evidence.
        // Guides which metrics remain structurally blind.
        public double DecisionTraceCoverageScore { get; set; }
        public string DecisionTraceGapOwner { get; set; }
        public string DecisionTraceVerdict { get; set; }

        // CHANGE 117 — CUTOVER PREP / EXECUTION / LEAK / DIRECTION / CLEAN MODE
        // A: Unified edge cutover prep
        public string UnifiedAllocatorShadowTop4 { get; set; }
        public string UnifiedAllocatorShadowTop5 { get; set; }
        public double UnifiedAllocatorShadowTop4Weight { get; set; }
        public double UnifiedAllocatorShadowTop5Weight { get; set; }
        public string UnifiedAllocatorShadowTopNBundle { get; set; }
        public string UnifiedAllocatorLegacyDeltaBundle { get; set; }
        public double UnifiedAllocatorShadowLegacyConcentrationDelta { get; set; }
        public string UnifiedAllocatorCutoverReadinessVerdict { get; set; }
        public string UnifiedAllocatorCanaryPathVerdict { get; set; }

        // B: Execution intelligence max upgrade
        public string ExecutionPassiveAggressiveVerdict { get; set; }
        public string ExecutionSpreadDepthVerdict { get; set; }
        public string ExecutionPartialFillVerdict { get; set; }
        public string ExecutionCancelReplaceVerdict { get; set; }
        public double ExecutionCostDragRecoveredIfFixed { get; set; }
        public string ExecutionCostAttributionBundle { get; set; }
        public string ExecutionSlippageInstrumentationVerdict { get; set; }

        // C: Money leak eradication
        public string MoneyLeakTop1Owner { get; set; }
        public string MoneyLeakTop1FixPath { get; set; }
        public double MoneyLeakTop1ExpectedUpsideUsdt { get; set; }
        public string MoneyLeakTop2Owner { get; set; }
        public string MoneyLeakTop2FixPath { get; set; }
        public double MoneyLeakTop2ExpectedUpsideUsdt { get; set; }
        public string MoneyLeakTop3Owner { get; set; }
        public string MoneyLeakTop3FixPath { get; set; }
        public double MoneyLeakTop3ExpectedUpsideUsdt { get; set; }
        public string MoneyLeakEradicationVerdict { get; set; }

        // D: Long + short foundation next step
        public string DirectionWhyLong { get; set; }
        public string DirectionWhyShort { get; set; }
        public string DirectionWhyNotLong { get; set; }
        public string DirectionWhyNotShort { get; set; }
        public string DirectionChosenSide { get; set; }
        public string DirectionBlockedSide { get; set; }
        public string LongShortParityVerdict { get; set; }
        public string ShortTgTruthVerdict { get; set; }

        // E: Discovery throughput / trade-count growth
        public int DiscoveryCandidateQueueDepth { get; set; }
        public int DiscoveryCourtCandidateCount { get; set; }
        public double DiscoveryProbationToLiveConversionRate { get; set; }
        public string DiscoveryProofSpeedVerdict { get; set; }
        public string DiscoveryTradeCountBlocker { get; set; }
        public string DiscoveryThroughputVerdict { get; set; }

        // F: Max clean repo mode
        public int RepoArchivedRootArtifactCount { get; set; }
        public string RepoAutoPruneVerdict { get; set; }
        public string RepoHygieneTierVerdict { get; set; }
        public string RepoCleanupPolicyVerdict { get; set; }

        // A: second edge canonical truth reconciliation
        public string SecondEdgeCanonicalSymbol { get; set; }
        public string SecondEdgeCanonicalSymbolStatus { get; set; }
        public string SecondEdgeCanonicalTruthVerdict { get; set; }
        public string SecondEdgeCanonicalTruthBlocker { get; set; }
        public string SecondEdgeOwnerTruthAlignmentVerdict { get; set; }

        // B: allocator canary prep max
        public string UnifiedAllocatorTopNExactWeightsBundle { get; set; }
        public string UnifiedAllocatorLegacyVsUnifiedDeltaExactBundle { get; set; }
        public string UnifiedAllocatorConcentrationImpactVerdict { get; set; }
        public string UnifiedAllocatorCutoverGateBlockerMap { get; set; }

        // C: execution intelligence max
        public string ExecutionMakerTakerPolicyVerdict { get; set; }
        public string ExecutionExpectedVsRealizedCostVerdict { get; set; }
        public string ExecutionFillQualityVerdict { get; set; }

        // D: required money leak families
        public string MoneyLeakRequiredCoverageVerdict { get; set; }
        public string MoneyLeakRequiredFamiliesBundle { get; set; }

        // E: long+short shadow transparency
        public string DirectionSideEvidenceSource { get; set; }
        public string DirectionShadowParityVerdict { get; set; }
        public string ShortBlockerOwner { get; set; }
        public string ShortUnblockPath { get; set; }

        // F: discovery survival and lawful trade count
        public double DiscoveryEdgeSurvivalRate { get; set; }
        public string DiscoveryEdgeSurvivalVerdict { get; set; }
        public string DiscoveryTopBlockerOwner { get; set; }

        // G: max clean repo strict mode
        public int RepoObsoleteArtifactCount { get; set; }
        public string RepoZeroClutterVerdict { get; set; }
        public string SecondEdgeGateOwner { get; set; }
        public string AllocatorNextCanaryStepVerdict { get; set; }
        public string AllocatorRankedExactBundle { get; set; }
        public string ExecutionCostCompletenessVerdict { get; set; }
        public string ExecutionRepriceBurdenVerdict { get; set; }
        public string MoneyLeakResolvedContradictionVerdict { get; set; }
        public string DiscoveryBlockerOwnerMap { get; set; }
        public string RepoDuplicateTruthVerdict { get; set; }
        public string OneShotGuardVerdict { get; set; }
        public string ExecutionOrderRouteVerdict { get; set; }
        public string ExecutionBookTickerVerdict { get; set; }
        public string ExecutionFillQualityBundle { get; set; }
        public string PostWaveDeltaRequirementVerdict { get; set; }
        public string FullyLoadedProfitGateVerdict { get; set; }
        public string HteLastResortDiagnosticVerdict { get; set; }
        public string ExecutionCostGateVerdict { get; set; }
        public string AllocatorAdjustedScoreBundle { get; set; }
        public string DiscoveryFullyLoadedFilterVerdict { get; set; }
        public string LongShortTruthVerdict { get; set; }
        public string NoTradeForensicTimelineBundle { get; set; }
        public int NoTradeForensicCandidateCount { get; set; }
        public int NoTradeForensicDeniedEntryCount { get; set; }
        public string NoTradeForensicTopBlockers { get; set; }
        public string NoTradeForensicSymbolsAffected { get; set; }
        public string NoTradeRootCauseRanking { get; set; }
        public string NoTradeForensicVerdict { get; set; }
        public string RuntimeHealthVerdict { get; set; }
        public string FullyLoadedAdmissionBundle { get; set; }
        public string HteCaptureRegretBundle { get; set; }
        public string ExecutionMakerDecisionBundle { get; set; }
        public string DiscoveryEdgeQualityBundle { get; set; }
        public string AllocatorSecondEdgeTruthBundle { get; set; }
        public string SideScoreBundle { get; set; }
        public string FullGoalAuditBundle { get; set; }
        public string EndgameMoneyCoreVerdict { get; set; }
        public string CaptureFirstVerdict { get; set; }
        public string MakerEngineVerdict { get; set; }
        public string DiscoveryPredatorVerdict { get; set; }
        public string AllocatorSecondEdgeVerdict { get; set; }
        public string SideEngineVerdict { get; set; }
        public string RuntimeOperatorVerdict { get; set; }
        public string GoalAuditBundle { get; set; }
        public string SideArchitectureVerdict { get; set; }
        public string SideDecisionBundle { get; set; }
        public string ShortExecutionParityBundle { get; set; }
        public string ShortPnlLedgerBundle { get; set; }
        public string TelegramSideTruthBundle { get; set; }
        public string MakerSideParityBundle { get; set; }
        public string HteCaptureSideParityBundle { get; set; }
        public string DiscoverySideRouteBundle { get; set; }
        public string AllocatorSymbolSideBundle { get; set; }
        public string LongShortNoTradeAuditBundle { get; set; }
        public string ShadowSideProofBundle { get; set; }
        public string RouteRejectionBundle { get; set; }
        public string AllocatorIndependentRouteBundle { get; set; }
        public string ParityRiskBundle { get; set; }
        public string SafeRearmGateVerdict { get; set; }
        public string AllowedActionBundle { get; set; }
        public string MeasuredWaveReadinessBundle { get; set; }
        public string ExplicitOperatorArmBundle { get; set; }
        public string SafeRearmDenyReasonMap { get; set; }
        public string MeasuredWaveDeltaBundle { get; set; }
        public string MeasuredWavePassVerdict { get; set; }
        public string ProfitSurgeryRootCauseBundle { get; set; }
        public string ForecastCalibrationBundle { get; set; }
        public string CostDragGateBundle { get; set; }
        public string CaptureProfitPreservationBundle { get; set; }
        public string NextWavePolicyBundle { get; set; }
        public string DryRouteProofBundle { get; set; }
        public string OosRouteValidity { get; set; }
        public string RouteSurvivalVerdict { get; set; }
        public string CandidateClassificationBundle { get; set; }
        public string TopSuccessorCandidateBundle { get; set; }
        public string SurvivorExistsVerdict { get; set; }
        public string OwnerWeaknessProofBundle { get; set; }
        public string RescueCourtBundle { get; set; }
        public string ExitEvaluationProofBundle { get; set; }
        public string SafeProofPolicyBundle { get; set; }
    }

    public sealed class WeaknessEntry
    {
        public string WeaknessName { get; set; }
        public string CurrentValue { get; set; }
        public string TargetValue { get; set; }
        public string ExactOwner { get; set; }
        public string ExactFixPath { get; set; }
        public string EvidenceSource { get; set; }
        public string PromotionCondition { get; set; }
    }

    public sealed class SymbolScorecard
    {
        public string Symbol { get; set; }
        public string Lane { get; set; }
        public int Closes { get; set; }
        public double GrossExpectancy { get; set; }
        public double NetExpectancy { get; set; }
        public double FullyLoadedExpectancy { get; set; }
        public double GrossProfitFactor { get; set; }
        public double NetProfitFactor { get; set; }
        public double WinRate { get; set; }
        public double GrossTotalPnlUsdt { get; set; }
        public double NetTotalPnlUsdt { get; set; }
        public double EstimatedFeesUsdt { get; set; }
        public double CapitalEfficiency { get; set; }
        public string EdgeClass { get; set; }
    }

    public sealed class CostBurdenEntry
    {
        public string Dimension { get; set; }
        public string Key { get; set; }
        public int Closes { get; set; }
        public double TotalFeesUsdt { get; set; }
        public double TotalSpreadUsdt { get; set; }
        public double TotalCostUsdt { get; set; }
        public double CostPerTradeUsdt { get; set; }
        public double CostAsPctOfNotional { get; set; }
        public double GrossPnlUsdt { get; set; }
        public double NetPnlUsdt { get; set; }
        public double CostAsShareOfGross { get; set; }
    }

    public sealed class LaneEconomicsEntry
    {
        public string Lane { get; set; }
        public int Closes { get; set; }
        public double GrossExpectancy { get; set; }
        public double NetExpectancy { get; set; }
        public double FullyLoadedExpectancy { get; set; }
        public double GrossProfitFactor { get; set; }
        public double NetProfitFactor { get; set; }
        public double WinRate { get; set; }
        public double GrossTotalPnlUsdt { get; set; }
        public double NetTotalPnlUsdt { get; set; }
        public double ContributionShare { get; set; }
        public double CapitalEfficiency { get; set; }
        public double EstimatedFeesUsdt { get; set; }
        public double MarginalBenefitUsdt { get; set; }
    }

    public sealed class LeverageSimulationEntry
    {
        public string Label { get; set; }
        public double Multiplier { get; set; }
        public double SimulatedGrossExpectancy { get; set; }
        public double SimulatedNetExpectancy { get; set; }
        public double SimulatedNetPnlUsdt { get; set; }
        public double SimulatedMaxDrawdownUsdt { get; set; }
        public double ReturnOnRiskUnit { get; set; }
        public string Verdict { get; set; }
    }

    public sealed class ContextScoreEntry
    {
        public string Context { get; set; }
        public int Closes { get; set; }
        public double GrossExpectancy { get; set; }
        public double NetExpectancy { get; set; }
        public double GrossPnlUsdt { get; set; }
        public double NetPnlUsdt { get; set; }
        public double WinRate { get; set; }
        public double ProfitFactor { get; set; }
        public double CostBurdenUsdt { get; set; }
        public string Verdict { get; set; }
    }
}
