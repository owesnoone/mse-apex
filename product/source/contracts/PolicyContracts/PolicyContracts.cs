using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class AllowlistPolicy
    {
        public AllowlistPolicy()
        {
            this.AllowedRoots = new List<string>();
            this.ForbiddenRootNames = new List<string>();
            this.SuspiciousTokens = new List<string>();
        }

        public List<string> AllowedRoots { get; set; }
        public List<string> ForbiddenRootNames { get; set; }
        public List<string> SuspiciousTokens { get; set; }
    }

    public sealed class LongRunPolicy
    {
        public string Mode { get; set; }
        public int LoopSeconds { get; set; }
        public bool OneShotCompleted { get; set; }
        public string OneShotCompletedSessionId { get; set; }
        public string OneShotCompletedAtUtc { get; set; }
        public bool ExplicitRearmArmed { get; set; }
        public string ExplicitRearmTokenId { get; set; }
        public string ExplicitRearmArmedAtUtc { get; set; }
        public string ExplicitRearmExpiresAtUtc { get; set; }
        public string ExplicitRearmMode { get; set; }
        public int ExplicitRearmWaveBudget { get; set; }
        public bool ExplicitRearmConsumed { get; set; }
        public string ExplicitRearmConsumedAtUtc { get; set; }
        public string ExplicitRearmConsumedSessionId { get; set; }
        public int StaleProofArchivedCount { get; set; }
        public string LastArchivedStaleProofSessionId { get; set; }
        public string LastArchivedStaleProofCompletedAtUtc { get; set; }
        public string LastArchivedStaleProofArchivedAtUtc { get; set; }
    }

    public sealed class RuntimePolicy
    {
        public bool ProductionMode { get; set; }
        public int MaxLogBytes { get; set; }
        public int MaxProofFiles { get; set; }
        public int MaxReportFiles { get; set; }
        public int MaxDiscoveryBranches { get; set; }
        public int TruthRefreshSeconds { get; set; }
        public int AuditRefreshSeconds { get; set; }
        public int RetentionRefreshSeconds { get; set; }
        public int StaleSurfaceSeconds { get; set; }
        public int SelfHealRetrySeconds { get; set; }
        public bool AutoRefreshTruth { get; set; }
        public bool AutoRunAudit { get; set; }
        public bool AutoRunRetention { get; set; }
        public bool AutoRestartOnRecoverableFailure { get; set; }
        public bool AutoVerifyPublish { get; set; }
        public decimal MinMakerFillAdmissionRequired { get; set; }
        public decimal MoneyPrinterPolicyFloor { get; set; }
        public decimal MinFullyLoadedMoveToCostRatio { get; set; }
    }

    public sealed class ServicePolicy
    {
        public ServicePolicy()
        {
            this.CanonicalStartOrder = new List<string>();
            this.CanonicalStopOrder = new List<string>();
        }

        public string ProductionServiceName { get; set; }
        public string LiveServiceName { get; set; }
        public bool WindowsServiceEnabled { get; set; }
        public bool RequirePublishedBinaryOnly { get; set; }
        public bool AllowInteractiveConsoleHost { get; set; }
        public string StateOwnership { get; set; }
        public List<string> CanonicalStartOrder { get; set; }
        public List<string> CanonicalStopOrder { get; set; }
    }

    public sealed class DiscoveryPolicy
    {
        public DiscoveryPolicy()
        {
            this.Symbols = new List<string>();
            this.Sessions = new List<string>();
            this.Regimes = new List<string>();
            this.Families = new List<string>();
            this.HoldingBehaviors = new List<string>();
            this.StructuralMotifs = new List<string>();
            this.VolatilityStates = new List<string>();
        }

        public int MarketRotationSize { get; set; }
        public int SymbolsPerSession { get; set; }
        public List<string> Symbols { get; set; }
        public List<string> Sessions { get; set; }
        public List<string> Regimes { get; set; }
        public List<string> Families { get; set; }
        public List<string> HoldingBehaviors { get; set; }
        public List<string> StructuralMotifs { get; set; }
        public List<string> VolatilityStates { get; set; }
        public bool SyncSymbolsWithBenchmark { get; set; }
        public bool SyncPolicyToProduction { get; set; }
    }

    public sealed class FactoryPolicy
    {
        public int FamilyBudget { get; set; }
        public int NoveltyQuota { get; set; }
        public int MaxBranchesPerFamily { get; set; }
        public int MaxBranchesPerSymbol { get; set; }
        public int SuccessorBuffer { get; set; }
    }

    public sealed class OwnerPolicy
    {
        public double MinimumExpectancy { get; set; }
        public double MinimumConfidence { get; set; }
        public double MaximumFragility { get; set; }
        public double MinimumDominanceMargin { get; set; }
        public double MinimumBreadthScore { get; set; }
        public double MinimumCapitalRelevance { get; set; }
    }

    public sealed class CapitalPolicy
    {
        public double MinimumReadinessScore { get; set; }
        public double MinimumEmpireReadinessScore { get; set; }
        public int MinimumAdmittedEdgeCount { get; set; }
        public double MaximumOwnerConcentration { get; set; }
        public bool BlockProxyProfit { get; set; }
    }

    public sealed class RetentionPolicy
    {
        public int MaxLogFilesPerChannel { get; set; }
        public int MaxProofFiles { get; set; }
        public int MaxReportFiles { get; set; }
        public int MaxReplaySnapshots { get; set; }
        public int MaxDiscoverySnapshots { get; set; }
        public int MaxTmpEntries { get; set; }
    }

    public sealed class UpdatePolicy
    {
        // Only field actually consulted at runtime -- see AutonomyCoordinator.cs:1308,1331-1332.
        public bool ExplicitApprovalRequired { get; set; }

        // NOTE (2026-07-18, sixth-round audit): the three fields below are loaded and normalized by
        // PolicyCatalog but never READ anywhere else in product/source (confirmed via exhaustive grep) --
        // toggling any of them in update_policy.json currently has ZERO effect. The behaviors their
        // names describe already happen UNCONDITIONALLY in code regardless of these flags:
        // PublishService.cs's VerifyHash runs unconditionally on every publish (VerifyHashesBeforeCutover
        // has no gate to bypass it); the reject/rollback mechanics in TrustConvergenceEvaluator.cs /
        // TrustFinalityEvaluator.cs are narration strings for the Telegram/trust status board, not gated
        // on RejectBadPublish/AllowRollback. Net effect is arguably SAFER than a real toggle (an operator
        // can't accidentally disable a safety check by editing this file) but the config is misleading
        // about what it controls. Left in place rather than deleted -- removing them risks breaking
        // anything that deserializes this shape by convention -- but do not assume editing these three
        // fields changes real behavior; it does not, as of this note.
        public bool VerifyHashesBeforeCutover { get; set; }
        public bool RejectBadPublish { get; set; }
        public bool AllowRollback { get; set; }
    }

    public sealed class PolicyBundle
    {
        public AllowlistPolicy Allowlist { get; set; }
        public LongRunPolicy LongRun { get; set; }
        public RuntimePolicy Runtime { get; set; }
        public ServicePolicy Service { get; set; }
        public DiscoveryPolicy Discovery { get; set; }
        public FactoryPolicy Factory { get; set; }
        public OwnerPolicy Owner { get; set; }
        public CapitalPolicy Capital { get; set; }
        public RetentionPolicy Retention { get; set; }
        public UpdatePolicy Update { get; set; }
    }
}
