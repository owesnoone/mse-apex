using System;
using System.IO;
using System.Threading;
using Apex.Platform.Logging;

namespace ServiceHost
{
    public sealed class LiveServiceHost
    {
        private readonly AutonomyCoordinator coordinator;
        private readonly BoundedLogService logService;
        private volatile bool running;

        public LiveServiceHost(AutonomyCoordinator coordinator, BoundedLogService logService)
        {
            this.coordinator = coordinator;
            this.logService = logService;
        }

        private string GetLogFile(string serviceName)
        {
            if (serviceName != null)
            {
                string lower = serviceName.ToLowerInvariant();
                if (lower.IndexOf("live") >= 0) return "live.log";
                if (lower.IndexOf("prod") >= 0) return "prod.log";
            }
            return "current.log";
        }

        private string GetErrorFile(string serviceName)
        {
            if (serviceName != null)
            {
                string lower = serviceName.ToLowerInvariant();
                if (lower.IndexOf("live") >= 0) return "live-error.log";
                if (lower.IndexOf("prod") >= 0) return "prod-error.log";
            }
            return "error.log";
        }

        public void RunInteractive(string serviceName)
        {
            this.running = true;
            this.PreloadKlines();
            var snapshot = this.coordinator.ExecuteCycle(serviceName, "interactive-service-host", true);
            this.logService.WriteCurrent(Path.Combine(this.coordinator.Paths.RuntimeLogsRoot, "services"), this.GetLogFile(serviceName), serviceName + " interactive autonomy cycle refreshed machine truth.", this.coordinator.Policies.Runtime);
            Console.WriteLine(snapshot.MachineVerdict);
            this.running = false;
        }

        public void RunBlocking(string serviceName, Func<bool> stopRequested)
        {
            this.running = true;
            this.PreloadKlines();
            Thread telegramPollThread = null;
            if (string.Equals(serviceName, "APEX-LIVE", StringComparison.OrdinalIgnoreCase))
            {
                telegramPollThread = new Thread(() => this.RunTelegramCommandPollLoop(serviceName, stopRequested));
                telegramPollThread.IsBackground = true;
                telegramPollThread.Start();
            }

            Thread cockpitWatchdogThread = new Thread(() => this.RunCockpitWatchdogLoop(serviceName, stopRequested));
            cockpitWatchdogThread.IsBackground = true;
            cockpitWatchdogThread.Start();

            Thread cacheHydrationThread = new Thread(() => this.RunCacheHydrationLoop(stopRequested));
            cacheHydrationThread.IsBackground = true;
            cacheHydrationThread.Start();

            Thread telemetryCaptureThread = new Thread(() => this.RunTelemetryCaptureLoop(stopRequested));
            telemetryCaptureThread.IsBackground = true;
            telemetryCaptureThread.Start();

            bool lastStandbyState = false;
            while (this.running && !stopRequested())
            {
                var snapshot = this.coordinator.ExecuteCycle(serviceName, "windows-service-host", true);
                bool isStandby = snapshot.IsStandby;

                if (isStandby)
                {
                    if (!lastStandbyState)
                    {
                        this.logService.WriteCurrent(Path.Combine(this.coordinator.Paths.RuntimeLogsRoot, "services"), this.GetLogFile(serviceName), serviceName + " entered standby mode (waiting for lock).", this.coordinator.Policies.Runtime);
                        lastStandbyState = true;
                    }
                }
                else
                {
                    if (lastStandbyState)
                    {
                        this.logService.WriteCurrent(Path.Combine(this.coordinator.Paths.RuntimeLogsRoot, "services"), this.GetLogFile(serviceName), serviceName + " exited standby mode.", this.coordinator.Policies.Runtime);
                        lastStandbyState = false;
                    }
                    this.logService.WriteCurrent(Path.Combine(this.coordinator.Paths.RuntimeLogsRoot, "services"), this.GetLogFile(serviceName), serviceName + " autonomy cycle verdict: " + snapshot.MachineVerdict + ".", this.coordinator.Policies.Runtime);
                }

                var refreshSeconds = this.coordinator.Policies.Runtime == null ? 30 : this.coordinator.Policies.Runtime.TruthRefreshSeconds;
                refreshSeconds = Math.Max(1, refreshSeconds);
                if (isStandby)
                {
                    refreshSeconds = string.Equals(serviceName, "APEX-LIVE", StringComparison.OrdinalIgnoreCase) ? 5 : 30;
                }
                for (var remaining = refreshSeconds; remaining > 0 && this.running && !stopRequested(); remaining--)
                {
                    Thread.Sleep(1000);
                }
            }

            this.logService.WriteCurrent(Path.Combine(this.coordinator.Paths.RuntimeLogsRoot, "services"), this.GetLogFile(serviceName), serviceName + " service host stopped.", this.coordinator.Policies.Runtime);
        }

        private void RunTelemetryCaptureLoop(Func<bool> stopRequested)
        {
            for (int i = 0; i < 20 && this.running && !stopRequested(); i++)
            {
                Thread.Sleep(1000);
            }

            while (this.running && !stopRequested())
            {
                try
                {
                    string captureRoot = Path.Combine(this.coordinator.Paths.RuntimeLiveRoot, "telemetry_capture");
                    Apex.Domains.ExchangeClient.TelemetryCaptureService.CaptureSnapshot(captureRoot);
                }
                catch
                {
                }

                for (int i = 0; i < 30 && this.running && !stopRequested(); i++)
                {
                    Thread.Sleep(1000);
                }
            }
        }

        private void RunTelegramCommandPollLoop(string serviceName, Func<bool> stopRequested)
        {
            while (this.running && !stopRequested())
            {
                try
                {
                    this.coordinator.PollTelegramReadOnlyCommands();
                }
                catch
                {
                }

                Thread.Sleep(1000);
            }
        }

        private void RunCockpitWatchdogLoop(string serviceName, Func<bool> stopRequested)
        {
            while (this.running && !stopRequested())
            {
                try
                {
                    this.EnsureCockpitRunning();
                }
                catch (Exception ex)
                {
                    this.logService.WriteError(Path.Combine(this.coordinator.Paths.RuntimeLogsRoot, "services"), this.GetErrorFile(serviceName), "Cockpit watchdog failure: " + ex.Message, this.coordinator.Policies.Runtime);
                }

                for (var i = 0; i < 10 && this.running && !stopRequested(); i++)
                {
                    Thread.Sleep(1000);
                }
            }
        }

        private void EnsureCockpitRunning()
        {
            if (!Environment.UserInteractive)
            {
                return;
            }
            var processes = System.Diagnostics.Process.GetProcessesByName("OperatorCockpit");
            if (processes.Length > 0)
            {
                return;
            }

            var sourceRoot = this.coordinator.Paths.SourceRoot;
            if (string.IsNullOrEmpty(sourceRoot))
            {
                return;
            }

            var cockpitDir = Path.Combine(sourceRoot, "applications", "OperatorCockpit", "bin", "Release");
            var exePath = Path.Combine(cockpitDir, "OperatorCockpit.exe");

            if (File.Exists(exePath))
            {
                var startInfo = new System.Diagnostics.ProcessStartInfo();
                startInfo.FileName = exePath;
                startInfo.WorkingDirectory = cockpitDir;
                startInfo.Arguments = "--port 8765";
                startInfo.UseShellExecute = false;
                startInfo.CreateNoWindow = true;

                System.Diagnostics.Process.Start(startInfo);
            }
        }

        private void PreloadKlines()
        {
            System.Threading.Tasks.Task.Factory.StartNew(() =>
            {
                try
                {
                    string[] symbols = new[] { "BTCUSDT", "ETHUSDT", "JTOUSDT", "SOLUSDT", "BCHUSDT", "SCRTUSDT" };
                    var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
                    foreach (var symbol in symbols)
                    {
                        try { client.GetKlines(symbol, "5m", 1500); } catch { }
                        try { client.GetKlines(symbol, "15m", 1500); } catch { }
                        try { client.GetKlines(symbol, "30m", 1500); } catch { }
                    }
                }
                catch { }
            }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
        }

        private void RunCacheHydrationLoop(Func<bool> stopRequested)
        {
            for (int i = 0; i < 30 && this.running && !stopRequested(); i++)
            {
                Thread.Sleep(1000);
            }

            while (this.running && !stopRequested())
            {
                try
                {
                    System.Collections.Generic.List<string> symbolsList = new System.Collections.Generic.List<string> { "BTCUSDT", "ETHUSDT", "SOLUSDT", "BNBUSDT", "BCHUSDT", "SCRTUSDT", "JTOUSDT" };
                    if (this.coordinator.Policies != null &&
                        this.coordinator.Policies.Discovery != null &&
                        this.coordinator.Policies.Discovery.Symbols != null &&
                        this.coordinator.Policies.Discovery.Symbols.Count > 0)
                    {
                        symbolsList = new System.Collections.Generic.List<string>(this.coordinator.Policies.Discovery.Symbols);
                    }

                    string[] intervals = Apex.Domains.DecisionKernel.ExecutionParams.GetHorizonMenu();
                    var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();

                    foreach (var symbol in symbolsList)
                    {
                        if (!this.running || stopRequested()) break;
                        foreach (var interval in intervals)
                        {
                            if (!this.running || stopRequested()) break;
                            try
                            {
                                client.GetKlines(symbol, interval, 1500);
                            }
                            catch { }
                            Thread.Sleep(100);
                        }
                    }
                }
                catch { }

                for (int i = 0; i < 900 && this.running && !stopRequested(); i++)
                {
                    Thread.Sleep(1000);
                }
            }
        }

        public void Stop(string serviceName)
        {
            this.running = false;
            this.logService.WriteCurrent(Path.Combine(this.coordinator.Paths.RuntimeLogsRoot, "services"), this.GetLogFile(serviceName), serviceName + " stop requested.", this.coordinator.Policies.Runtime);
        }
    }
}
