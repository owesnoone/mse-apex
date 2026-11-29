using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class AuditSubsystemEntry
    {
        public string Name { get; set; }
        public string Classification { get; set; }
        public string InternalState { get; set; }
        public string ExternalState { get; set; }
        public string GapResult { get; set; }
        public string Notes { get; set; }
    }

    public sealed class TotalAuditBaselinePack
    {
        public string Classification { get; set; }
        public string CurrentLawfulState { get; set; }
        public string CurrentNextAction { get; set; }
        public string CurrentMachineVerdict { get; set; }
        public string CurrentTrustVerdict { get; set; }
        public string CurrentMoneyVerdict { get; set; }
        public string CurrentSecretStatus { get; set; }
        public string CurrentPublishServiceRuntimeStatus { get; set; }
        public string CurrentMonetizationStatus { get; set; }
        public string CurrentOperatorAuditStatus { get; set; }
    }

    public sealed class RealityMapPack
    {
        public RealityMapPack()
        {
            this.Entries = new List<AuditSubsystemEntry>();
            this.TrulyRealNow = new List<string>();
            this.StructuralOnly = new List<string>();
            this.Blocked = new List<string>();
            this.Missing = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public List<AuditSubsystemEntry> Entries { get; set; }
        public List<string> TrulyRealNow { get; set; }
        public List<string> StructuralOnly { get; set; }
        public List<string> Blocked { get; set; }
        public List<string> Missing { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ExternalSecretRealityPack
    {
        public ExternalSecretRealityPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string BinanceStatus { get; set; }
        public string TelegramStatus { get; set; }
        public string SecretPresenceStatus { get; set; }
        public string StructuralReadinessStatus { get; set; }
        public string ActualReadinessStatus { get; set; }
        public string NextRequiredStep { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class DeploymentRuntimeTruthPack
    {
        public DeploymentRuntimeTruthPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string SourcePublishParityResult { get; set; }
        public string LiveBinaryParityResult { get; set; }
        public string PublishPipelineResult { get; set; }
        public string ServiceTruthResult { get; set; }
        public string PublishAnomalyClassification { get; set; }
        public string CandidateFolderIssueClassification { get; set; }
        public string AdminManualSeamClassification { get; set; }
        public string ExactRisk { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class MoneyTruthPack
    {
        public MoneyTruthPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string ExactOwnerId { get; set; }
        public string MonetizationMode { get; set; }
        public string MoneyEngineVerdict { get; set; }
        public string InternalMoneyEngineTruth { get; set; }
        public string ExternalTradabilityTruth { get; set; }
        public string ExchangeSecretBlocker { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class UserFacingTruthPack
    {
        public UserFacingTruthPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string TelegramTruthResult { get; set; }
        public string SummaryTruth { get; set; }
        public string VerdictTruth { get; set; }
        public string NextActionTruth { get; set; }
        public string DriftStatus { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ControlAuditTruthPack
    {
        public ControlAuditTruthPack()
        {
            this.HiddenManualFlows = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string ProofCompletenessResult { get; set; }
        public string ProofFreshnessResult { get; set; }
        public string AuditCompletenessResult { get; set; }
        public string OperatorCompletenessResult { get; set; }
        public List<string> HiddenManualFlows { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ResidualGapItem
    {
        public string Name { get; set; }
        public string Severity { get; set; }
        public string Boundary { get; set; }
        public string ClosureWave { get; set; }
        public string Notes { get; set; }
    }

    public sealed class ResidualGapPack
    {
        public ResidualGapPack()
        {
            this.Gaps = new List<ResidualGapItem>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public List<ResidualGapItem> Gaps { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class FinalTotalAuditPack
    {
        public FinalTotalAuditPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string TrulyRealNow { get; set; }
        public string ReadyAfterSecrets { get; set; }
        public string StillNotIdeal { get; set; }
        public string ExactNextAction { get; set; }
        public string TotalSystemAuditVerdict { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class TotalSystemAuditPack
    {
        public TotalAuditBaselinePack CurrentBaseline { get; set; }
        public RealityMapPack RealityMapResult { get; set; }
        public ExternalSecretRealityPack ExternalSecretRealityResult { get; set; }
        public DeploymentRuntimeTruthPack DeploymentRuntimeResult { get; set; }
        public MoneyTruthPack MoneyTruthResult { get; set; }
        public UserFacingTruthPack UserFacingResult { get; set; }
        public ControlAuditTruthPack ProofAuditOperatorResult { get; set; }
        public ResidualGapPack ResidualGapResult { get; set; }
        public FinalTotalAuditPack FinalTotalAuditResult { get; set; }
        public BroadValidationPack BroadValidationResult { get; set; }
        public string CurrentLawfulState { get; set; }
        public string NextAction { get; set; }
        public string Verdict { get; set; }
        public string ReportPath { get; set; }
    }
}
