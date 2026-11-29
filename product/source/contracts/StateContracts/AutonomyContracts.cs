using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class LiveServiceTopologyPack
    {
        public LiveServiceTopologyPack()
        {
            this.ServiceNames = new List<string>();
            this.StartOrder = new List<string>();
            this.StopOrder = new List<string>();
            this.InstalledServices = new List<string>();
            this.RunningServices = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string CanonicalBinaryRoot { get; set; }
        public string CanonicalRuntimeRoot { get; set; }
        public string StateOwnership { get; set; }
        public List<string> ServiceNames { get; set; }
        public List<string> StartOrder { get; set; }
        public List<string> StopOrder { get; set; }
        public List<string> InstalledServices { get; set; }
        public List<string> RunningServices { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ZeroTouchOperationPack
    {
        public ZeroTouchOperationPack()
        {
            this.AutonomousOperations = new List<string>();
            this.ExplicitApprovalOperations = new List<string>();
            this.BlockedStates = new List<string>();
            this.SelfHealStates = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public List<string> AutonomousOperations { get; set; }
        public List<string> ExplicitApprovalOperations { get; set; }
        public List<string> BlockedStates { get; set; }
        public List<string> SelfHealStates { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class SelfHealPack
    {
        public SelfHealPack()
        {
            this.RecoverableFailures = new List<string>();
            this.BlockingFailures = new List<string>();
            this.RecoveryActions = new List<string>();
            this.PublishedStates = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string LastRecoveryAction { get; set; }
        public List<string> RecoverableFailures { get; set; }
        public List<string> BlockingFailures { get; set; }
        public List<string> RecoveryActions { get; set; }
        public List<string> PublishedStates { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class SelfTruthPack
    {
        public SelfTruthPack()
        {
            this.Surfaces = new List<string>();
            this.Triggers = new List<string>();
            this.StaleRules = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public int TruthRefreshSeconds { get; set; }
        public int StaleSurfaceSeconds { get; set; }
        public List<string> Surfaces { get; set; }
        public List<string> Triggers { get; set; }
        public List<string> StaleRules { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class RetentionPack
    {
        public RetentionPack()
        {
            this.CurrentFiles = new List<string>();
            this.RotatingFiles = new List<string>();
            this.AutoDeletedFiles = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string OverflowBehavior { get; set; }
        public List<string> CurrentFiles { get; set; }
        public List<string> RotatingFiles { get; set; }
        public List<string> AutoDeletedFiles { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class LiveUpdatePack
    {
        public LiveUpdatePack()
        {
            this.CutoverSteps = new List<string>();
            this.RejectionRules = new List<string>();
            this.RollbackRules = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public bool ExplicitApprovalRequired { get; set; }
        public List<string> CutoverSteps { get; set; }
        public List<string> RejectionRules { get; set; }
        public List<string> RollbackRules { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ControlPlanePack
    {
        public ControlPlanePack()
        {
            this.LauncherOwns = new List<string>();
            this.OperatorOwns = new List<string>();
            this.ServiceHostOwns = new List<string>();
            this.DoctorOwns = new List<string>();
            this.MaintenanceOwns = new List<string>();
            this.AuditConsoleOwns = new List<string>();
            this.ForbiddenOverlaps = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public List<string> LauncherOwns { get; set; }
        public List<string> OperatorOwns { get; set; }
        public List<string> ServiceHostOwns { get; set; }
        public List<string> DoctorOwns { get; set; }
        public List<string> MaintenanceOwns { get; set; }
        public List<string> AuditConsoleOwns { get; set; }
        public List<string> ForbiddenOverlaps { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class ScmPrivilegePack
    {
        public ScmPrivilegePack()
        {
            this.ManagerRightsGranted = new List<string>();
            this.ManagerRightsDenied = new List<string>();
            this.AttemptedActions = new List<string>();
            this.SuccessfulActions = new List<string>();
            this.DeniedActions = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string CurrentPrincipal { get; set; }
        public string IntegrityLevel { get; set; }
        public bool AdministratorToken { get; set; }
        public bool RunAsAvailable { get; set; }
        public string RequiredPrincipal { get; set; }
        public string ElevationPath { get; set; }
        public List<string> ManagerRightsGranted { get; set; }
        public List<string> ManagerRightsDenied { get; set; }
        public List<string> AttemptedActions { get; set; }
        public List<string> SuccessfulActions { get; set; }
        public List<string> DeniedActions { get; set; }
        public string TerminalBlocker { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class CanonicalServicePack
    {
        public CanonicalServicePack()
        {
            this.ServiceNames = new List<string>();
            this.ExecutablePaths = new List<string>();
            this.StartupTypes = new List<string>();
            this.ServiceAccounts = new List<string>();
            this.InstallOrder = new List<string>();
            this.RestartOrder = new List<string>();
            this.UninstallOrder = new List<string>();
            this.InstalledServices = new List<string>();
            this.RunningServices = new List<string>();
            this.TopologyFacts = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public List<string> ServiceNames { get; set; }
        public List<string> ExecutablePaths { get; set; }
        public List<string> StartupTypes { get; set; }
        public List<string> ServiceAccounts { get; set; }
        public List<string> InstallOrder { get; set; }
        public List<string> RestartOrder { get; set; }
        public List<string> UninstallOrder { get; set; }
        public List<string> InstalledServices { get; set; }
        public List<string> RunningServices { get; set; }
        public List<string> TopologyFacts { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class AutonomyStatus
    {
        public AutonomyStatus()
        {
            this.AutomationGaps = new List<string>();
            this.ManualDependencies = new List<string>();
        }

        public string BaselineClassification { get; set; }
        public string FinalClassification { get; set; }
        public string CurrentLawfulState { get; set; }
        public string NextAction { get; set; }
        public string MachineVerdict { get; set; }
        public string CurrentBlocker { get; set; }
        public string LastRefreshUtc { get; set; }
        public bool ZeroTouchReady { get; set; }
        public bool SelfHealActive { get; set; }
        public bool SelfTruthActive { get; set; }
        public bool RetentionAutonomous { get; set; }
        public List<string> AutomationGaps { get; set; }
        public List<string> ManualDependencies { get; set; }
        public ScmPrivilegePack ScmPrivilege { get; set; }
        public CanonicalServicePack CanonicalService { get; set; }
        public LiveServiceTopologyPack LiveTopology { get; set; }
        public ZeroTouchOperationPack ZeroTouch { get; set; }
        public SelfHealPack SelfHeal { get; set; }
        public SelfTruthPack SelfTruth { get; set; }
        public RetentionPack Retention { get; set; }
        public LiveUpdatePack LiveUpdate { get; set; }
        public ControlPlanePack ControlPlane { get; set; }
    }
}
