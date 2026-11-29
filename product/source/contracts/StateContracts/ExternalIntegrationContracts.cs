using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class BinanceSecretProfile
    {
        public string ApiKey { get; set; }
        public string ApiSecret { get; set; }
        public string BaseUrl { get; set; }
        public int RecvWindow { get; set; }
        public bool DryRun { get; set; }
        public int Leverage { get; set; }
        public string MarginMode { get; set; }
    }

    public sealed class TelegramBotProfile
    {
        public string BotToken { get; set; }
        public string ChatId { get; set; }
        public bool SendEnabled { get; set; }
        public bool CommandRepliesEnabled { get; set; }
        public int CommandPollLimit { get; set; }
        public int CommandMinIntervalSec { get; set; }
    }

    public sealed class RoutingProfile
    {
        public string BinanceProfile { get; set; }
        public string ExecutionMode { get; set; }
        public bool TelegramSendEnabled { get; set; }
    }

    public sealed class LocalOverridesProfile
    {
        public string BinanceProfile { get; set; }
        public string ExecutionMode { get; set; }
        public bool? TelegramSendEnabled { get; set; }
    }

    public sealed class SecretRootPack
    {
        public SecretRootPack()
        {
            this.ForbiddenLocations = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string CanonicalRoot { get; set; }
        public string EffectiveRoot { get; set; }
        public string EnvVarLaw { get; set; }
        public string RecommendedWorkspace { get; set; }
        public string WorkspaceIsolationRule { get; set; }
        public string WorkspaceBoundaryRisk { get; set; }
        public List<string> ForbiddenLocations { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class TemplateSeparationPack
    {
        public TemplateSeparationPack()
        {
            this.TemplateFiles = new List<string>();
            this.SchemaFiles = new List<string>();
            this.RealSecretFiles = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string PlaceholderLaw { get; set; }
        public string CommitSafetyLaw { get; set; }
        public string LeakagePreventionLaw { get; set; }
        public List<string> TemplateFiles { get; set; }
        public List<string> SchemaFiles { get; set; }
        public List<string> RealSecretFiles { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class BinanceSecretPack
    {
        public BinanceSecretPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public bool MainnetSecretPresent { get; set; }
        public bool MainnetProfileValid { get; set; }
        public bool TestnetSecretPresent { get; set; }
        public bool TestnetProfileValid { get; set; }
        public string LoadedProfile { get; set; }
        public string ExecutionMode { get; set; }
        public bool DryRun { get; set; }
        public bool MainnetReady { get; set; }
        public bool TestnetReady { get; set; }
        public string ExactBlocker { get; set; }
        public string ReadinessVerdict { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class TelegramSecretPack
    {
        public TelegramSecretPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public bool TokenPresent { get; set; }
        public bool ChatIdPresent { get; set; }
        public bool ProfileValid { get; set; }
        public bool SendEnabled { get; set; }
        public bool Ready { get; set; }
        public string ExactBlocker { get; set; }
        public string ReadinessVerdict { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class NoLeakPack
    {
        public NoLeakPack()
        {
            this.DetectedLeaks = new List<string>();
            this.LeakPathsKilled = new List<string>();
            this.MaskedSurfaces = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public bool ZeroLeakLawTrue { get; set; }
        public string SafeExceptionLaw { get; set; }
        public string SafeLoggingLaw { get; set; }
        public string ProofReportSafetyLaw { get; set; }
        public List<string> DetectedLeaks { get; set; }
        public List<string> LeakPathsKilled { get; set; }
        public List<string> MaskedSurfaces { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class UserInputSafetyPack
    {
        public UserInputSafetyPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string WhereToPaste { get; set; }
        public string HowToEdit { get; set; }
        public string SecretWorkspaceGuidance { get; set; }
        public string AclGuidance { get; set; }
        public string RotationPath { get; set; }
        public string RevocationPath { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ExternalReadinessPack
    {
        public ExternalReadinessPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public bool BinanceMainnetReady { get; set; }
        public bool BinanceTestnetReady { get; set; }
        public bool TelegramReady { get; set; }
        public string ExactBlocker { get; set; }
        public string SecretReadinessVerdict { get; set; }
        public string ExternalReadinessVerdict { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class FinalSecretTruthPack
    {
        public FinalSecretTruthPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public bool CanUseRealSecretsSafely { get; set; }
        public string LiveReadiness { get; set; }
        public string MachineVerdict { get; set; }
        public string ExactNextAction { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class BroadValidationPack
    {
        public BroadValidationPack()
        {
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string BuildResult { get; set; }
        public string TouchedTestsResult { get; set; }
        public string SecretRootSliceResult { get; set; }
        public string NoLeakSliceResult { get; set; }
        public string ExternalReadinessSliceResult { get; set; }
        public string BroadPassResult { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ExternalIntegrationTruthPack
    {
        public SecretRootPack SecretRootResult { get; set; }
        public TemplateSeparationPack TemplateValueResult { get; set; }
        public BinanceSecretPack BinanceResult { get; set; }
        public TelegramSecretPack TelegramResult { get; set; }
        public NoLeakPack NoLeakResult { get; set; }
        public UserInputSafetyPack UserInputSafetyResult { get; set; }
        public ExternalReadinessPack ExternalReadinessResult { get; set; }
        public FinalSecretTruthPack FinalTruthResult { get; set; }
        public BroadValidationPack BroadValidationResult { get; set; }
        public string CurrentLawfulState { get; set; }
        public string NextAction { get; set; }
        public string Verdict { get; set; }
        public string ReportPath { get; set; }
    }
}
