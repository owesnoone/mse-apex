using System;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using AuditConsole;
using Apex.Contracts;
using Apex.Domains.CapitalGovernance;
using Apex.Domains.ExecutionFlow;
using Apex.Domains.FeedbackLoop;
using Apex.Domains.MachineState;
using Apex.Domains.OwnerSelection;
using Apex.Domains.PortfolioGovernance;
using Apex.Domains.ReplayEvaluation;
using Apex.Domains.SafetyGovernance;
using Apex.Platform.DiskLayout;
using Apex.Platform.Logging;
using Apex.Platform.Persistence;
using Apex.Platform.RootResolution;
using Apex.Platform.RuntimePolicies;
using Apex.Platform.Serialization;
using Apex.Platform.ServiceControl;
using Doctor;
using ServiceHost;

namespace APEX
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            var logger = new BoundedLogService();

            try
            {
                var serviceName = ReadServiceName(args);
                var identity = serviceName ?? "APEX-LAUNCHER";
                var mutexName = @"Global\APEX_SINGLETON_" + identity;

                Mutex singletonMutex;
                bool createdNew;
                try
                {
                    var security = new MutexSecurity();
                    security.AddAccessRule(new MutexAccessRule(
                        new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                        MutexRights.Synchronize | MutexRights.Modify,
                        AccessControlType.Allow));
                    singletonMutex = new Mutex(true, mutexName, out createdNew, security);
                }
                catch (UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("APEX singleton violation: " + identity + " is already running (held by another session).");
                    return 1;
                }

                using (singletonMutex)
                {
                    if (!createdNew)
                    {
                        Console.Error.WriteLine("APEX singleton violation: " + identity + " is already running.");
                        return 1;
                    }

                    var launchDirectory = AppDomain.CurrentDomain.BaseDirectory;
                    var productionMode = launchDirectory.IndexOf("\\publish\\current", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!string.IsNullOrWhiteSpace(serviceName))
                    {
                        return RunService(serviceName, launchDirectory, productionMode, logger, args);
                    }

                    using (var coordinator = new AutonomyCoordinator(launchDirectory, productionMode))
                    {
                        logger.WriteCurrent(Path.Combine(coordinator.Paths.RuntimeLogsRoot, "launcher"), "Launcher bootstrap started.", coordinator.Policies.Runtime);

                        bool runLoop = false;
                        bool enforceLock = false;
                        if (args != null)
                        {
                            for (int i = 0; i < args.Length; i++)
                            {
                                if (string.Equals(args[i], "--loop", StringComparison.OrdinalIgnoreCase))
                                {
                                    runLoop = true;
                                }
                                if (string.Equals(args[i], "--force-active", StringComparison.OrdinalIgnoreCase))
                                {
                                    enforceLock = true;
                                }
                            }
                        }

                        if (runLoop)
                        {
                            Console.WriteLine("APEX Launcher loop started (enforceLock=" + enforceLock + "). Press Ctrl+C to exit.");
                            while (true)
                            {
                                var snapshot = coordinator.ExecuteCycle("APEX-LAUNCHER", "launcher-bootstrap", enforceLock);
                                Console.WriteLine("[" + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + " UTC] Verdict: " + snapshot.MachineVerdict);
                                Thread.Sleep(5000);
                            }
                        }
                        else
                        {
                            var snapshot = coordinator.ExecuteCycle("APEX-LAUNCHER", "launcher-bootstrap", enforceLock);
                            Console.WriteLine(snapshot.MachineVerdict);
                            return 0;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.WriteError(Path.Combine(@"C:\APEX\runtime\logs\launcher"), ex.ToString(), new RuntimePolicy { MaxLogBytes = 262144 });
                Console.Error.WriteLine(ex);
                return 1;
            }
        }

        private static string ReadServiceName(string[] args)
        {
            for (var index = 0; index < args.Length - 1; index++)
            {
                if (string.Equals(args[index], "--service-name", StringComparison.OrdinalIgnoreCase))
                {
                    return args[index + 1];
                }
            }

            return null;
        }

        private static int RunService(string serviceName, string launchDirectory, bool productionMode, BoundedLogService logger, string[] args)
        {
            if (Environment.UserInteractive)
            {
                using (var coordinator = new AutonomyCoordinator(launchDirectory, productionMode))
                {
                    logger.WriteCurrent(Path.Combine(coordinator.Paths.RuntimeLogsRoot, "launcher"), "Launcher interactive service bootstrap started.", coordinator.Policies.Runtime);
                    var host = new LiveServiceHost(coordinator, logger);
                    if (args != null && (args.Contains("--console") || args.Contains("--blocking")))
                    {
                        Console.WriteLine("Starting " + serviceName + " in blocking console mode...");
                        host.RunBlocking(serviceName, () => false);
                    }
                    else
                    {
                        host.RunInteractive(serviceName);
                    }
                    return 0;
                }
            }

            ServiceBase.Run(new ServiceBase[] { new ApexWindowsService(serviceName, launchDirectory, productionMode, logger) });
            return 0;
        }

        private sealed class ApexWindowsService : ServiceBase
        {
            private readonly string serviceName;
            private readonly string launchDirectory;
            private readonly bool productionMode;
            private readonly BoundedLogService logger;
            private LiveServiceHost host;
            private bool stopRequested;

            public ApexWindowsService(string serviceName, string launchDirectory, bool productionMode, BoundedLogService logger)
            {
                this.serviceName = serviceName;
                this.launchDirectory = launchDirectory;
                this.productionMode = productionMode;
                this.logger = logger;
                this.ServiceName = serviceName;
            }

            protected override void OnStart(string[] args)
            {
                System.Threading.ThreadPool.QueueUserWorkItem(_ => this.RunServiceWorker());
            }

            protected override void OnStop()
            {
                this.stopRequested = true;
                var currentHost = this.host;
                if (currentHost != null)
                {
                    currentHost.Stop(this.serviceName);
                }
            }

            private void RunServiceWorker()
            {
                try
                {
                    using (var coordinator = new AutonomyCoordinator(this.launchDirectory, this.productionMode))
                    {
                        this.logger.WriteCurrent(Path.Combine(coordinator.Paths.RuntimeLogsRoot, "launcher"), this.serviceName + " service bootstrap accepted by SCM.", coordinator.Policies.Runtime);
                        var currentHost = new LiveServiceHost(coordinator, this.logger);
                        this.host = currentHost;
                        currentHost.RunBlocking(this.serviceName, () => this.stopRequested);
                    }
                }
                catch (Exception ex)
                {
                    this.logger.WriteError(Path.Combine(@"C:\APEX\runtime\logs\services"), this.serviceName + " service worker failed: " + ex, new RuntimePolicy { MaxLogBytes = 262144 });
                    throw;
                }
            }
        }
    }
}
