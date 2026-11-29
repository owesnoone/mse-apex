using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class ServiceIdentity
    {
        public string Name { get; set; }
        public string BinaryPath { get; set; }
        public string Arguments { get; set; }
    }

    public sealed class ServiceState
    {
        public ServiceState()
        {
            this.Identities = new List<ServiceIdentity>();
            this.Violations = new List<string>();
        }

        public bool FirewallPass { get; set; }
        public string Summary { get; set; }
        public string HostMode { get; set; }
        public string ActiveHost { get; set; }
        public string CanonicalBinaryRoot { get; set; }
        public string CanonicalRuntimeRoot { get; set; }
        public string LastRefreshUtc { get; set; }
        public int InstalledServices { get; set; }
        public int RunningServices { get; set; }
        public bool ZeroTouchReady { get; set; }
        public bool SelfHealActive { get; set; }
        public bool SelfTruthActive { get; set; }
        public string CurrentBlocker { get; set; }
        public List<ServiceIdentity> Identities { get; set; }
        public List<string> Violations { get; set; }
    }

    public sealed class FirewallState
    {
        public FirewallState()
        {
            this.Violations = new List<string>();
        }

        public bool Pass { get; set; }
        public string ExecutablePath { get; set; }
        public string Summary { get; set; }
        public string LastRefreshUtc { get; set; }
        public List<string> Violations { get; set; }
    }

    public sealed class OperationReport
    {
        public OperationReport()
        {
            this.Steps = new List<string>();
            this.Violations = new List<string>();
        }

        public bool Success { get; set; }
        public string Summary { get; set; }
        public List<string> Steps { get; set; }
        public List<string> Violations { get; set; }
    }
}
