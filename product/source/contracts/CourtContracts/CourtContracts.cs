using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class DiscoverySlice
    {
        public int Rotation { get; set; }
        public string Symbol { get; set; }
        public string Family { get; set; }
        public string Regime { get; set; }
        public string Session { get; set; }
        public string HoldingBehavior { get; set; }
        public string StructuralMotif { get; set; }
        public string VolatilityState { get; set; }
    }

    public sealed class DiscoveryState
    {
        public DiscoveryState()
        {
            this.Universe = new List<DiscoverySlice>();
            this.CandidateQueue = new List<BranchCandidate>();
        }

        public List<DiscoverySlice> Universe { get; set; }
        public List<BranchCandidate> CandidateQueue { get; set; }
    }

    public sealed class BranchCandidate
    {
        public string CandidateId { get; set; }
        public string LineageKey { get; set; }
        public string Symbol { get; set; }
        public string Family { get; set; }
        public string Regime { get; set; }
        public string Session { get; set; }
        public string HoldingBehavior { get; set; }
        public string StructuralMotif { get; set; }
        public string VolatilityState { get; set; }
        public double Novelty { get; set; }
        public double BreadthScore { get; set; }
        public double Expectancy { get; set; }
        public double Confidence { get; set; }
        public double Fragility { get; set; }
        public double ExecutionRealism { get; set; }
        public double CapitalRelevance { get; set; }
        public double DiversificationUtility { get; set; }
        public double ConcentrationPenalty { get; set; }
        public bool Alive { get; set; }
        public string KillReason { get; set; }
        public string Tier { get; set; }
        public double CompositeScore { get; set; }

        // Expectation-at-entry fields — written at candidate admission, never ex-post
        public double RegimeFamilyFitScore { get; set; }
        public double MotifSessionFitScore { get; set; }
        public double VolatilityFamilyFitScore { get; set; }
        public double ExpectedFullyLoadedExpectancy { get; set; }
        public string ExpectedExitReason { get; set; }
        public string ExpectedContext { get; set; }
        public string ExpectedFailureModes { get; set; }
        public string ExpectedWhyThisTradeExists { get; set; }
        public string ExpectedWhyThisShouldWin { get; set; }
        public string ExpectancyGapOwner { get; set; }

        // Entry quality fields — Phase 1 Entry Architecture (17-field law)
        public double EntryMoveToCostRatio { get; set; }
        public double EntryQualityScore { get; set; }
        public double EntryAlternativeDeltaVsNextBest { get; set; }
        public bool EntryShouldTradeNow { get; set; }
        public string EntryExactOwnerIfRejected { get; set; }
        public double EntrySignalStrength { get; set; }          // (rfFit+msFit+vfFit)/3 — composite signal quality
        public double EntryInvalidationDistancePct { get; set; } // % move against entry that invalidates thesis
        public double EntryExpectedCaptureRatio { get; set; }    // expected fraction of target move captured
        public double EntryExpectedHoldTimeSec { get; set; }     // hold time budget derived from holding behavior
    }

    public sealed class TierState
    {
        public TierState()
        {
            this.Candidates = new List<BranchCandidate>();
        }

        public string TerminalTruthId { get; set; }
        public string TerminalTruthStatus { get; set; }
        public List<BranchCandidate> Candidates { get; set; }
    }

    public sealed class OwnerVerdict
    {
        public OwnerVerdict()
        {
            this.Reasons = new List<string>();
        }

        public string Status { get; set; }
        public string WinnerCandidateId { get; set; }
        public string OwnerSymbol { get; set; }
        public string SuccessorCandidateId { get; set; }
        public double DominanceMargin { get; set; }
        public List<string> Reasons { get; set; }
    }

    public sealed class CapitalVerdict
    {
        public CapitalVerdict()
        {
            this.Reasons = new List<string>();
        }

        public string Status { get; set; }
        public double ReadinessScore { get; set; }
        public List<string> Reasons { get; set; }
        public MultiEdgeCapitalSplit MultiEdgeCapitalSplit { get; set; }
    }

    public sealed class MultiEdgeCapitalSplit
    {
        public MultiEdgeCapitalSplit()
        {
            this.Constraints = new List<string>();
        }

        public string Verdict { get; set; }
        public bool Eligible { get; set; }
        public string PrimaryAllocation { get; set; }
        public string SecondaryAllocation { get; set; }
        public string SuccessorCandidateId { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ReplayMetrics
    {
        public int TradeCount { get; set; }
        public double Expectancy { get; set; }
        public double ProfitFactor { get; set; }
        public double MaxDrawdown { get; set; }
        public double RealismScore { get; set; }
    }

    public sealed class FeedbackSnapshot
    {
        public FeedbackSnapshot()
        {
            this.Notes = new List<string>();
            this.NarrowLoopOwners = new List<string>();
            this.FalseAdmitOwners = new List<string>();
            this.ExpectationGapOwners = new List<string>();
        }

        public string ExpectancyDecayState { get; set; }
        public string FailureMemoryState { get; set; }
        public double NarrowLoopScore { get; set; }
        public double ExplorationScore { get; set; }
        public double FalseAdmitRate { get; set; }
        public double FalseRejectEstimate { get; set; }
        public string DiscoveryStrengthVerdict { get; set; }
        public List<string> NarrowLoopOwners { get; set; }
        public List<string> FalseAdmitOwners { get; set; }
        public List<string> ExpectationGapOwners { get; set; }
        public List<string> Notes { get; set; }
    }

    public sealed class EdgeCluster
    {
        public EdgeCluster()
        {
            this.FailureModes = new List<string>();
        }

        public string ClusterId { get; set; }
        public string Family { get; set; }
        public string Motif { get; set; }
        public string Regime { get; set; }
        public string Session { get; set; }
        public double GrossExpectancy { get; set; }
        public double NetExpectancy { get; set; }
        public double FullyLoadedExpectancy { get; set; }
        public double Stability { get; set; }
        public double Scarcity { get; set; }
        public double CI95Contribution { get; set; }
        public double PortfolioUsefulness { get; set; }
        public double OverlapPenalty { get; set; }
        public string ClusterGrade { get; set; }
        public List<string> FailureModes { get; set; }
    }

    public sealed class ExpectationEntryRecord
    {
        public string CandidateId { get; set; }
        public string Symbol { get; set; }
        public string Family { get; set; }
        public string Motif { get; set; }
        public string Regime { get; set; }
        public string Session { get; set; }
        public double ExpectedGrossPnl { get; set; }
        public double ExpectedNetPnl { get; set; }
        public double ExpectedFullyLoadedPnl { get; set; }
        public double ExpectedCaptureRatio { get; set; }
        public double ExpectedMoveToCostRatio { get; set; }
        public double ExpectedConfidence { get; set; }
        public string ExpectedExitReason { get; set; }
        public string ExpectedContext { get; set; }
        public string ExpectedFailureModes { get; set; }
        public string ExpectedWhyThisTradeExists { get; set; }
        public string ExpectedWhyThisShouldWin { get; set; }
        public string EntryTimestamp { get; set; }
    }

    public sealed class ExpectationRealityGap
    {
        public string CandidateId { get; set; }
        public string Symbol { get; set; }
        public double ExpectedNetPnl { get; set; }
        public double ActualNetPnl { get; set; }
        public double GapNetPnl { get; set; }
        public double ExpectedCaptureRatio { get; set; }
        public double ActualCaptureRatio { get; set; }
        public string ExpectedExitReason { get; set; }
        public string ActualExitReason { get; set; }
        public string PrimaryGapOwner { get; set; }
        public string SecondaryGapOwner { get; set; }
        public string GapClassification { get; set; }
        public string FeedbackAction { get; set; }
    }

    public sealed class NarrowLoopState
    {
        public NarrowLoopState()
        {
            this.RecycledFamilies = new List<string>();
            this.RecycledMotifs = new List<string>();
            this.RecycledRegimes = new List<string>();
            this.SuppressedOwners = new List<string>();
        }

        public double NarrowLoopScore { get; set; }
        public double ExplorationStagnationScore { get; set; }
        public double RealNewIdeaYield { get; set; }
        public string NarrowLoopVerdict { get; set; }
        public List<string> RecycledFamilies { get; set; }
        public List<string> RecycledMotifs { get; set; }
        public List<string> RecycledRegimes { get; set; }
        public List<string> SuppressedOwners { get; set; }
    }

    public sealed class DiscoveryAnalytics
    {
        public DiscoveryAnalytics()
        {
            this.FamilyCoverage = new List<string>();
            this.MotifCoverage = new List<string>();
            this.RegimeCoverage = new List<string>();
            this.SessionCoverage = new List<string>();
            this.Blockers = new List<string>();
        }

        public int UniverseSize { get; set; }
        public int UniqueSymbols { get; set; }
        public int UniqueFamilies { get; set; }
        public int UniqueMotifs { get; set; }
        public int UniqueRegimes { get; set; }
        public int UniqueSessions { get; set; }
        public double PremiumDensity { get; set; }
        public double DiversityScore { get; set; }
        public string DiscoveryVerdict { get; set; }
        public List<string> FamilyCoverage { get; set; }
        public List<string> MotifCoverage { get; set; }
        public List<string> RegimeCoverage { get; set; }
        public List<string> SessionCoverage { get; set; }
        public List<string> Blockers { get; set; }
    }
}
