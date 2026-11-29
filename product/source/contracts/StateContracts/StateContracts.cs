using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class CanonicalPaths
    {
        public string CanonicalRoot { get; set; }
        public string ProductRoot { get; set; }
        public string SourceRoot { get; set; }
        public string TestsRoot { get; set; }
        public string ToolsRoot { get; set; }
        public string DocsRoot { get; set; }
        public string StaticContractsRoot { get; set; }
        public string ConfigurationRoot { get; set; }
        public string PublishRoot { get; set; }
        public string PublishCurrentRoot { get; set; }
        public string WorkspaceRoot { get; set; }
        public string RuntimeRoot { get; set; }
        public string RuntimeLiveRoot { get; set; }
        public string RuntimeControlRoot { get; set; }
        public string RuntimeLogsRoot { get; set; }
        public string RuntimeProofsRoot { get; set; }
        public string RuntimeReportsRoot { get; set; }
        public string RuntimeReplayRoot { get; set; }
        public string RuntimeDiscoveryRoot { get; set; }
        public string RuntimeExportsRoot { get; set; }
        public string RuntimeTmpRoot { get; set; }
        public string SecretsRoot { get; set; }
        public string ArchivesRoot { get; set; }
    }

    public sealed class SurfaceState
    {
        public SurfaceState()
        {
            this.Reasons = new List<string>();
        }

        public string Value { get; set; }
        public string Summary { get; set; }
        public List<string> Reasons { get; set; }
    }

    public sealed class MachineSnapshot
    {
        public MachineSnapshot()
        {
            this.Violations = new List<string>();
        }

        public SurfaceState LawfulState { get; set; }
        public SurfaceState NextAction { get; set; }
        public OwnerVerdict OwnerVerdict { get; set; }
        public TierState TierState { get; set; }
        public ServiceState ServiceState { get; set; }
        public FirewallState FirewallState { get; set; }
        public AuditSummary AuditSummary { get; set; }
        public CapitalVerdict CapitalVerdict { get; set; }
        public ReplayMetrics ReplayMetrics { get; set; }
        public FeedbackSnapshot Feedback { get; set; }
        public DominationStatus DominationStatus { get; set; }
        public RebuiltTrustStatus RebuiltTrustStatus { get; set; }
        public AutonomyStatus AutonomyStatus { get; set; }
        public ExternalIntegrationTruthPack ExternalIntegrationStatus { get; set; }
        public TotalSystemAuditPack TotalSystemAuditStatus { get; set; }
        public ExecutionSessionState ExecutionStatus { get; set; }
        public ExecutionSessionState SecondaryExecutionStatus { get; set; }
        public string MachineVerdict { get; set; }
        public List<string> Violations { get; set; }
        public bool IsStandby { get; set; }
    }

    public sealed class ValidationCaseResult
    {
        public string Category { get; set; }
        public string Name { get; set; }
        public bool Passed { get; set; }
        public string Details { get; set; }
    }

    public sealed class ValidationSummary
    {
        public ValidationSummary()
        {
            this.Cases = new List<ValidationCaseResult>();
        }

        public bool Passed { get; set; }
        public int PassedCount { get; set; }
        public int FailedCount { get; set; }
        public List<ValidationCaseResult> Cases { get; set; }
    }
}
