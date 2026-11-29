using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Apex.Contracts;
using Apex.Platform.DiskLayout;

namespace Apex.Platform.ServiceControl
{
    public sealed class ServiceLawService
    {
        private static readonly Dictionary<string, ServiceRuntimeInfo> _cachedServiceInfo = new Dictionary<string, ServiceRuntimeInfo>();

        private readonly CanonicalLayoutService layoutService;

        public ServiceLawService(CanonicalLayoutService layoutService)
        {
            this.layoutService = layoutService;
        }

        public List<ServiceIdentity> BuildCanonicalIdentities(CanonicalPaths paths, ServicePolicy policy)
        {
            var apexBinary = Path.Combine(paths.PublishCurrentRoot, "APEX.exe");
            var identities = new List<ServiceIdentity>
            {
                new ServiceIdentity { Name = policy.ProductionServiceName, BinaryPath = apexBinary, Arguments = "--service-name " + policy.ProductionServiceName },
                new ServiceIdentity { Name = policy.LiveServiceName, BinaryPath = apexBinary, Arguments = "--service-name " + policy.LiveServiceName }
            };

            return this.OrderIdentities(identities, policy.CanonicalStartOrder);
        }

        public LiveServiceTopologyPack BuildTopologyPack(CanonicalPaths paths, ServicePolicy policy)
        {
            var identities = this.BuildCanonicalIdentities(paths, policy);
            var pack = new LiveServiceTopologyPack
            {
                CanonicalBinaryRoot = identities.Count == 0 ? string.Empty : identities[0].BinaryPath,
                CanonicalRuntimeRoot = paths.RuntimeRoot,
                StateOwnership = policy.StateOwnership
            };

            pack.ServiceNames.AddRange(identities.Select(identity => identity.Name));
            pack.StartOrder.AddRange(policy.CanonicalStartOrder.Count == 0 ? identities.Select(identity => identity.Name) : policy.CanonicalStartOrder);
            pack.StopOrder.AddRange(policy.CanonicalStopOrder.Count == 0 ? identities.Select(identity => identity.Name).Reverse() : policy.CanonicalStopOrder);

            foreach (var identity in identities)
            {
                var serviceInfo = this.QueryService(identity.Name);
                if (serviceInfo.Exists)
                {
                    pack.InstalledServices.Add(identity.Name);
                }

                if (serviceInfo.Running)
                {
                    pack.RunningServices.Add(identity.Name);
                }

                if (serviceInfo.Exists && !string.IsNullOrWhiteSpace(serviceInfo.BinaryPath) && !string.Equals(NormalizeBinarySpecification(serviceInfo.BinaryPath), NormalizeBinarySpecification(string.Format("\"{0}\" {1}", identity.BinaryPath, identity.Arguments)), StringComparison.OrdinalIgnoreCase))
                {
                    pack.Constraints.Add(identity.Name + " bound to drifted binary path.");
                }
            }

            if (pack.InstalledServices.Count == identities.Count && pack.Constraints.Count == 0)
            {
                pack.Classification = pack.RunningServices.Count == identities.Count ? "CANONICAL_SERVICE_INSTALL_FULLY_MAXED" : "CANONICAL_SERVICE_INSTALL_MAXED_WITH_CONSTRAINTS";
                if (pack.RunningServices.Count != identities.Count)
                {
                    pack.Constraints.Add("Canonical services are installed but not both running.");
                }
            }
            else if (pack.Constraints.Count == 0)
            {
                pack.Classification = "CANONICAL_SERVICE_INSTALL_MAXED_WITH_CONSTRAINTS";
                pack.Constraints.Add("Canonical services are not installed in SCM.");
            }
            else
            {
                pack.Classification = "CANONICAL_SERVICE_INSTALL_STRONGER";
            }

            return pack;
        }

        public CanonicalServicePack BuildCanonicalServicePack(CanonicalPaths paths, ServicePolicy policy)
        {
            var identities = this.BuildCanonicalIdentities(paths, policy);
            var topology = this.BuildTopologyPack(paths, policy);
            var pack = new CanonicalServicePack
            {
                Classification = topology.Classification
            };

            pack.ServiceNames.AddRange(identities.Select(identity => identity.Name));
            pack.ExecutablePaths.AddRange(identities.Select(identity => identity.BinaryPath));
            pack.InstallOrder.AddRange(policy.CanonicalStartOrder.Count == 0 ? identities.Select(identity => identity.Name) : policy.CanonicalStartOrder);
            pack.RestartOrder.AddRange(policy.CanonicalStartOrder.Count == 0 ? identities.Select(identity => identity.Name) : policy.CanonicalStartOrder);
            pack.UninstallOrder.AddRange(policy.CanonicalStopOrder.Count == 0 ? identities.Select(identity => identity.Name).Reverse() : policy.CanonicalStopOrder);
            pack.InstalledServices.AddRange(topology.InstalledServices);
            pack.RunningServices.AddRange(topology.RunningServices);
            pack.TopologyFacts.Add("state ownership=" + topology.StateOwnership);
            pack.TopologyFacts.Add("canonical runtime root=" + topology.CanonicalRuntimeRoot);

            foreach (var identity in identities)
            {
                var info = this.QueryService(identity.Name);
                pack.StartupTypes.Add(identity.Name + "=" + (string.IsNullOrWhiteSpace(info.StartType) ? "unknown" : info.StartType));
                pack.ServiceAccounts.Add(identity.Name + "=" + (string.IsNullOrWhiteSpace(info.ServiceAccount) ? "unknown" : info.ServiceAccount));
                pack.TopologyFacts.Add(identity.Name + " binary=" + (string.IsNullOrWhiteSpace(info.BinaryPath) ? "missing" : info.BinaryPath));
            }

            foreach (var constraint in topology.Constraints)
            {
                pack.Constraints.Add(constraint);
            }

            return pack;
        }

        public ScmPrivilegePack BuildScmPrivilegePack(CanonicalPaths paths, ServicePolicy policy)
        {
            var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            var probes = ProbeScmManagerRights();
            var pack = new ScmPrivilegePack
            {
                CurrentPrincipal = identity.Name,
                IntegrityLevel = GetIntegrityLevel(identity),
                AdministratorToken = principal.IsInRole(WindowsBuiltInRole.Administrator),
                RunAsAvailable = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell\\v1.0\\powershell.exe")) || File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell\\v1.0", "powershell.exe")),
                RequiredPrincipal = "Elevated BUILTIN\\Administrators token with SCM create/start/stop/delete rights.",
                ElevationPath = "PowerShell Start-Process -Verb RunAs <command>"
            };

            foreach (var probe in probes)
            {
                var formatted = probe.Name + "=" + (probe.Success ? "granted" : "denied") + " (0x" + probe.AccessMask.ToString("X") + ", win32=" + probe.ErrorCode + ")";
                if (probe.Success)
                {
                    pack.ManagerRightsGranted.Add(formatted);
                }
                else
                {
                    pack.ManagerRightsDenied.Add(formatted);
                }
            }

            var createGranted = probes.Any(probe => string.Equals(probe.Name, "CREATE_SERVICE", StringComparison.OrdinalIgnoreCase) && probe.Success);
            var allAccessGranted = probes.Any(probe => string.Equals(probe.Name, "ALL_ACCESS", StringComparison.OrdinalIgnoreCase) && probe.Success);
            if (createGranted && allAccessGranted)
            {
                pack.Classification = "SCM_PRIVILEGE_CONQUEST_FULLY_MAXED";
            }
            else if (pack.AdministratorToken || pack.RunAsAvailable)
            {
                pack.Classification = "SCM_PRIVILEGE_CONQUEST_MAXED_WITH_CONSTRAINTS";
                pack.TerminalBlocker = pack.ManagerRightsDenied.FirstOrDefault();
            }
            else
            {
                pack.Classification = "SCM_PRIVILEGE_CONQUEST_STRONGER";
                pack.TerminalBlocker = pack.ManagerRightsDenied.FirstOrDefault();
            }

            if (!createGranted)
            {
                pack.DeniedActions.Add("install/create-service");
                pack.Constraints.Add("SCM create-service right is denied for the current token.");
            }

            if (!probes.Any(probe => string.Equals(probe.Name, "CONNECT", StringComparison.OrdinalIgnoreCase) && probe.Success))
            {
                pack.DeniedActions.Add("open-service-control-manager");
                pack.Constraints.Add("SCM connect right is denied for the current token.");
            }

            return pack;
        }

        public Tuple<ServiceState, FirewallState> RunFirewall(CanonicalPaths paths, AllowlistPolicy allowlist, ServicePolicy policy)
        {
            var identities = this.BuildCanonicalIdentities(paths, policy);
            var topologyPack = this.BuildTopologyPack(paths, policy);
            var serviceState = new ServiceState { Identities = identities };
            var firewallState = new FirewallState
            {
                ExecutablePath = identities.First().BinaryPath,
                LastRefreshUtc = DateTime.UtcNow.ToString("O")
            };

            serviceState.HostMode = "service-native";
            serviceState.ActiveHost = identities.First().Name;
            serviceState.CanonicalBinaryRoot = identities.First().BinaryPath;
            serviceState.CanonicalRuntimeRoot = paths.RuntimeRoot;
            serviceState.LastRefreshUtc = DateTime.UtcNow.ToString("O");
            // Startup convergence retry: APEX-PROD may start before APEX-LIVE and write
            // service_state.json showing RunningServices=1. Retry with short delays to
            // give the second service time to register in SCM before we commit the count.
            // If the retry succeeds, use the latest pack (fresher constraints).
            var bestRunningCount = topologyPack.RunningServices.Count;
            if (bestRunningCount < identities.Count && Environment.GetEnvironmentVariable("APEX_VALIDATION") != "1")
            {
                for (var retry = 0; retry < 3 && bestRunningCount < identities.Count; retry++)
                {
                    Thread.Sleep(2000);
                    var retryPack = this.BuildTopologyPack(paths, policy);
                    if (retryPack.RunningServices.Count > bestRunningCount)
                    {
                        bestRunningCount = retryPack.RunningServices.Count;
                        topologyPack = retryPack; // use fresher constraints
                    }
                }
            }

            serviceState.InstalledServices = topologyPack.InstalledServices.Count;
            serviceState.RunningServices = bestRunningCount;
            serviceState.ZeroTouchReady = topologyPack.InstalledServices.Count == identities.Count && bestRunningCount == identities.Count;

            // Orphan detection: count actual APEX.exe processes and compare against expected.
            // If extra processes exist (e.g. from a failed deploy or Start-Process fallback),
            // emit a violation so the operator can investigate and clean up.
            bool isServiceHost = !Environment.UserInteractive;
            var apexProcesses = isServiceHost ? new System.Diagnostics.Process[0] : System.Diagnostics.Process.GetProcessesByName("APEX");
            try
            {
                var apexProcessCount = apexProcesses.Length;
                if (apexProcessCount > identities.Count)
                {
                    serviceState.Violations.Add(string.Format(
                        "ORPHAN_PROCESSES_DETECTED: {0} APEX.exe found, {1} expected",
                        apexProcessCount, identities.Count));
                }
            }
            finally
            {
                foreach (var p in apexProcesses) p.Dispose();
            }

            serviceState.SelfHealActive = true;
            serviceState.SelfTruthActive = true;

            if (string.Equals(policy.ProductionServiceName, policy.LiveServiceName, StringComparison.OrdinalIgnoreCase))
            {
                serviceState.Violations.Add("Service identity canon collapsed into duplicate names.");
            }

            if (identities.Any(identity => !this.layoutService.IsAllowlistedPath(identity.BinaryPath, allowlist)))
            {
                serviceState.Violations.Add("Service executable path escaped the allowlist.");
            }

            if (identities.Select(identity => identity.BinaryPath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 1)
            {
                serviceState.Violations.Add("Split live topology detected.");
            }

            if (!File.Exists(identities.First().BinaryPath))
            {
                serviceState.Violations.Add("Canonical launcher binary is missing from publish/current.");
            }

            if (policy.RequirePublishedBinaryOnly && identities.Any(identity => identity.BinaryPath.IndexOf("\\publish\\current\\", StringComparison.OrdinalIgnoreCase) < 0))
            {
                serviceState.Violations.Add("Service topology drifted away from the canonical publish/current root.");
            }

            foreach (var constraint in topologyPack.Constraints)
            {
                serviceState.Violations.Add(constraint);
            }

            var forbiddenRoots = this.layoutService.EnumerateForbiddenRoots(paths, allowlist);
            if (forbiddenRoots.Count > 0)
            {
                serviceState.Violations.Add("Forbidden roots detected: " + string.Join(", ", forbiddenRoots));
            }

            serviceState.FirewallPass = serviceState.Violations.Count == 0;
            serviceState.Summary = serviceState.FirewallPass ? "canonical service firewall PASS" : "canonical service firewall FAIL";

            firewallState.Pass = serviceState.FirewallPass;
            firewallState.Summary = serviceState.Summary;
            firewallState.Violations = serviceState.Violations.ToList();
            firewallState.LastRefreshUtc = DateTime.UtcNow.ToString("O");

            return Tuple.Create(serviceState, firewallState);
        }

        public OperationReport InstallServices(CanonicalPaths paths, ServicePolicy policy, bool execute)
        {
            return this.RunServiceCommand(paths, policy, execute, "install");
        }

        public OperationReport StartServices(CanonicalPaths paths, ServicePolicy policy, bool execute)
        {
            return this.RunServiceCommand(paths, policy, execute, "start");
        }

        public OperationReport StopServices(CanonicalPaths paths, ServicePolicy policy, bool execute)
        {
            return this.RunServiceCommand(paths, policy, execute, "stop");
        }

        public OperationReport UninstallServices(CanonicalPaths paths, ServicePolicy policy, bool execute)
        {
            return this.RunServiceCommand(paths, policy, execute, "uninstall");
        }

        private OperationReport RunServiceCommand(CanonicalPaths paths, ServicePolicy policy, bool execute, string verb)
        {
            var report = new OperationReport
            {
                Success = true,
                Summary = execute ? "service command executed" : "service command planned"
            };

            var identities = string.Equals(verb, "stop", StringComparison.OrdinalIgnoreCase) || string.Equals(verb, "uninstall", StringComparison.OrdinalIgnoreCase)
                ? this.OrderIdentities(this.BuildCanonicalIdentities(paths, policy), policy.CanonicalStopOrder)
                : this.OrderIdentities(this.BuildCanonicalIdentities(paths, policy), policy.CanonicalStartOrder);

            foreach (var identity in identities)
            {
                foreach (var command in this.BuildScCommands(identity, verb))
                {
                    report.Steps.Add(command);

                    if (!execute)
                    {
                        continue;
                    }

                    var result = RunCommand("sc.exe", command);
                    if (result.ExitCode != 0 && !IsBenignServiceState(verb, command, result.Output))
                    {
                        report.Success = false;
                        report.Violations.Add(string.Format("{0} {1} failed: {2}", verb, identity.Name, result.Output));
                    }
                }
            }

            if (execute)
            {
                var topology = this.BuildTopologyPack(paths, policy);
                if (string.Equals(verb, "install", StringComparison.OrdinalIgnoreCase) && topology.InstalledServices.Count < identities.Count)
                {
                    report.Success = false;
                    report.Violations.Add("Canonical services are not installed in SCM after install execution.");
                }

                if (string.Equals(verb, "start", StringComparison.OrdinalIgnoreCase) && topology.RunningServices.Count < identities.Count)
                {
                    report.Success = false;
                    report.Violations.Add("Canonical services are not both running in SCM after start execution.");
                }
            }

            if (!report.Success)
            {
                report.Summary = execute ? "service command failed" : "service command plan has blockers";
            }

            return report;
        }

        private IEnumerable<string> BuildScCommands(ServiceIdentity identity, string verb)
        {
            var serviceInfo = this.QueryService(identity.Name);
            if (string.Equals(verb, "install", StringComparison.OrdinalIgnoreCase))
            {
                if (serviceInfo.Exists)
                {
                    return new[] { string.Format("config {0} binPath= \"\\\"{1}\\\" {2}\" start= auto", identity.Name, identity.BinaryPath, identity.Arguments) };
                }

                return new[] { string.Format("create {0} binPath= \"\\\"{1}\\\" {2}\" start= auto", identity.Name, identity.BinaryPath, identity.Arguments) };
            }

            if (string.Equals(verb, "uninstall", StringComparison.OrdinalIgnoreCase))
            {
                return serviceInfo.Exists
                    ? new[] { string.Format("stop {0}", identity.Name), string.Format("delete {0}", identity.Name) }
                    : new[] { string.Format("query {0}", identity.Name) };
            }

            return new[] { string.Format("{0} {1}", verb, identity.Name) };
        }

        private List<ServiceIdentity> OrderIdentities(List<ServiceIdentity> identities, List<string> order)
        {
            if (order == null || order.Count == 0)
            {
                return identities;
            }

            var weights = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < order.Count; index++)
            {
                weights[order[index]] = index;
            }

            return identities.OrderBy(identity => weights.ContainsKey(identity.Name) ? weights[identity.Name] : int.MaxValue).ToList();
        }

        private static ProcessResult RunCommand(string fileName, string arguments)
        {
            Console.WriteLine("[DEBUG-RunCommand] Starting: " + fileName + " " + arguments);
            var startInfo = new ProcessStartInfo(fileName, arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };

            using (var process = Process.Start(startInfo))
            {
                Console.WriteLine("[DEBUG-RunCommand] Process started. Reading output...");
                string output = process.StandardOutput.ReadToEnd();
                Console.WriteLine("[DEBUG-RunCommand] StdOut read finished. Reading error...");
                string error = process.StandardError.ReadToEnd();
                Console.WriteLine("[DEBUG-RunCommand] StdErr read finished. Waiting for exit...");
                process.WaitForExit();
                Console.WriteLine("[DEBUG-RunCommand] Process exited. Code: " + process.ExitCode);
                return new ProcessResult
                {
                    ExitCode = process.ExitCode,
                    Output = output + error
                };
            }
        }

        private ServiceRuntimeInfo QueryService(string serviceName)
        {
            if (Environment.GetEnvironmentVariable("APEX_VALIDATION") == "1")
            {
                lock (_cachedServiceInfo)
                {
                    if (_cachedServiceInfo.ContainsKey(serviceName))
                    {
                        return _cachedServiceInfo[serviceName];
                    }
                }
            }

            var info = new ServiceRuntimeInfo { Name = serviceName };
            var queryResult = RunCommand("sc.exe", string.Format("query {0}", serviceName));
            info.Exists = queryResult.ExitCode == 0 && queryResult.Output.IndexOf("FAILED 1060", StringComparison.OrdinalIgnoreCase) < 0;
            info.Running = info.Exists && queryResult.Output.IndexOf("RUNNING", StringComparison.OrdinalIgnoreCase) >= 0;

            if (!info.Exists)
            {
                if (Environment.GetEnvironmentVariable("APEX_VALIDATION") == "1")
                {
                    lock (_cachedServiceInfo)
                    {
                        _cachedServiceInfo[serviceName] = info;
                    }
                }
                return info;
            }

            var configResult = RunCommand("sc.exe", string.Format("qc {0}", serviceName));
            if (configResult.ExitCode == 0)
            {
                foreach (var line in configResult.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.IndexOf("BINARY_PATH_NAME", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var parts = line.Split(new[] { ':' }, 2);
                        if (parts.Length == 2)
                        {
                            info.BinaryPath = parts[1].Trim();
                        }
                    }

                    if (line.IndexOf("START_TYPE", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        info.StartType = line.Trim();
                    }

                    if (line.IndexOf("SERVICE_START_NAME", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var parts = line.Split(new[] { ':' }, 2);
                        if (parts.Length == 2)
                        {
                            info.ServiceAccount = parts[1].Trim();
                        }
                    }
                }
            }

            if (Environment.GetEnvironmentVariable("APEX_VALIDATION") == "1")
            {
                lock (_cachedServiceInfo)
                {
                    _cachedServiceInfo[serviceName] = info;
                }
            }

            return info;
        }

        private static string NormalizeBinarySpecification(string specification)
        {
            return string.IsNullOrWhiteSpace(specification)
                ? string.Empty
                : string.Join(" ", specification.Replace("\"", string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private static bool IsBenignServiceState(string verb, string command, string output)
        {
            var normalizedOutput = output ?? string.Empty;
            var normalizedCommand = command ?? string.Empty;

            if (string.Equals(verb, "start", StringComparison.OrdinalIgnoreCase) && normalizedOutput.IndexOf("FAILED 1056", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (string.Equals(verb, "stop", StringComparison.OrdinalIgnoreCase) && normalizedOutput.IndexOf("FAILED 1062", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (string.Equals(verb, "uninstall", StringComparison.OrdinalIgnoreCase) &&
                normalizedCommand.StartsWith("stop ", StringComparison.OrdinalIgnoreCase) &&
                normalizedOutput.IndexOf("FAILED 1062", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (string.Equals(verb, "uninstall", StringComparison.OrdinalIgnoreCase) &&
                normalizedCommand.StartsWith("delete ", StringComparison.OrdinalIgnoreCase) &&
                normalizedOutput.IndexOf("FAILED 1060", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        private static string GetIntegrityLevel(WindowsIdentity identity)
        {
            foreach (var group in identity.Groups)
            {
                var value = group.Value;
                if (string.Equals(value, "S-1-16-12288", StringComparison.OrdinalIgnoreCase))
                {
                    return "High";
                }

                if (string.Equals(value, "S-1-16-8192", StringComparison.OrdinalIgnoreCase))
                {
                    return "Medium";
                }

                if (string.Equals(value, "S-1-16-16384", StringComparison.OrdinalIgnoreCase))
                {
                    return "System";
                }
            }

            return "Unknown";
        }

        private static List<ScmRightProbe> ProbeScmManagerRights()
        {
            var rights = new Dictionary<string, uint>
            {
                { "CONNECT", 0x0001 },
                { "CREATE_SERVICE", 0x0002 },
                { "ENUMERATE", 0x0004 },
                { "LOCK", 0x0008 },
                { "QUERY_LOCK", 0x0010 },
                { "MODIFY_BOOT", 0x0020 },
                { "ALL_ACCESS", 0xF003F }
            };

            var probes = new List<ScmRightProbe>();
            foreach (var right in rights)
            {
                var handle = NativeMethods.OpenSCManager(null, null, right.Value);
                var errorCode = Marshal.GetLastWin32Error();
                probes.Add(new ScmRightProbe
                {
                    Name = right.Key,
                    AccessMask = right.Value,
                    Success = handle != IntPtr.Zero,
                    ErrorCode = errorCode
                });

                if (handle != IntPtr.Zero)
                {
                    NativeMethods.CloseServiceHandle(handle);
                }
            }

            return probes;
        }

        private sealed class ProcessResult
        {
            public int ExitCode { get; set; }
            public string Output { get; set; }
        }

        private sealed class ServiceRuntimeInfo
        {
            public string Name { get; set; }
            public bool Exists { get; set; }
            public bool Running { get; set; }
            public string BinaryPath { get; set; }
            public string StartType { get; set; }
            public string ServiceAccount { get; set; }
        }

        private sealed class ScmRightProbe
        {
            public string Name { get; set; }
            public uint AccessMask { get; set; }
            public bool Success { get; set; }
            public int ErrorCode { get; set; }
        }

        private static class NativeMethods
        {
            [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            public static extern IntPtr OpenSCManager(string machineName, string databaseName, uint desiredAccess);

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool CloseServiceHandle(IntPtr handle);
        }
    }
}
