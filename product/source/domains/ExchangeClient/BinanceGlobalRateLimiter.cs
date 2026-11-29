using System;
using System.IO;
using System.Net;
using System.Threading;

namespace Apex.Domains.ExchangeClient
{
    // Cross-PROCESS throttle for outbound Binance HTTP calls. Per-process caches
    // (premiumIndex, exchangeInfo, lotSize) only dedupe calls WITHIN one process --
    // they do nothing when two independent services (APEX-PROD + APEX-LIVE, each its
    // own process with its own in-memory state) poll Binance in parallel. That
    // inter-process duplication is what actually drove the repeated -1003 IP bans.
    //
    // This enforces a minimum wall-clock gap between ANY two Binance HTTP calls from
    // ANY process on the machine, using a named system Mutex (visible across process
    // boundaries) guarding a small shared timestamp file. It fails open on any error
    // (missing directory, locked file, mutex timeout) -- a rate-limiter bug must never
    // be able to stall or break live trading.
    internal static class BinanceGlobalRateLimiter
    {
        private const string MutexName = "Global\\APEX_Binance_Http_RateLimiter_v1";
        private static readonly string StateFilePath = @"C:\APEX\runtime\tmp\binance_rate_limiter.dat";

        // Conservative floor: caps the COMBINED call rate across every process on this
        // machine to ~6-7 req/s regardless of how many services or tools are running.
        // Binance USDT-M futures raw-request limit is far above this per IP; the goal
        // here is headroom against weight-heavy endpoints and any future process count,
        // not squeezing out maximum throughput.
        private const int MinIntervalMs = 150;
        private const int MutexWaitMs = 3000;

        // WEIGHT-AWARE BACKOFF (2026-07-30, added after a 4th real -1003 ban despite three prior
        // point-fixes -- premiumIndex de-dup, exchangeInfo/lotSize caching, then this file's own
        // flat 150ms cross-process gate). Each of those fixed one specific hot endpoint; a 4th ban
        // happening anyway is evidence the real gap is systemic: a flat inter-call gap caps request
        // RATE, never request WEIGHT, and Binance bans on weight (some endpoints cost far more than
        // others). Binance's own response already tells us exactly how close we are, every call, via
        // the X-MBX-USED-WEIGHT-1M header -- previously never read anywhere in this codebase. Reported
        // weight is shared cross-process the same way the timestamp gate already is (small file guarded
        // by the same named Mutex), so any process's most recent reading backs off every other process
        // too. Threshold is 80% of Binance USDT-M futures' documented 2400/min IP cap -- real headroom,
        // not a hair-trigger. Fails open exactly like the interval gate: a missing/stale/unparseable
        // reading disables the extra backoff, never blocks trading.
        private static readonly string WeightStateFilePath = @"C:\APEX\runtime\tmp\binance_used_weight.dat";
        private const int WeightCapPerMinute = 2400;
        private const double WeightBackoffThresholdFraction = 0.80;
        private const int WeightReadingMaxAgeMs = 8000;
        private const int WeightBackoffMs = 1500;

        // Called after any real Binance HTTP call (success or error-with-body) that carried the
        // X-MBX-USED-WEIGHT-1M header. Never throws -- telemetry must never break the trading path.
        public static void ReportUsedWeight(int usedWeight1m)
        {
            if (usedWeight1m < 0) return;
            try
            {
                string dir = Path.GetDirectoryName(WeightStateFilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(WeightStateFilePath, DateTime.UtcNow.Ticks + "|" + usedWeight1m);
            }
            catch
            {
                // Fail open -- a lost weight reading just disables this cycle's extra backoff.
            }
        }

        // Reads the X-MBX-USED-WEIGHT-1M header off a completed response. Returns -1 (meaning
        // "unknown") on anything missing or unparseable -- callers must treat that as "no signal",
        // never as "zero weight used".
        public static int TryParseUsedWeight(WebHeaderCollection headers)
        {
            try
            {
                if (headers == null) return -1;
                string raw = headers["X-MBX-USED-WEIGHT-1M"];
                if (string.IsNullOrEmpty(raw)) return -1;
                int parsed;
                return int.TryParse(raw, out parsed) ? parsed : -1;
            }
            catch
            {
                return -1;
            }
        }

        public static void Throttle()
        {
            Mutex mutex = null;
            bool acquired = false;
            try
            {
                mutex = new Mutex(false, MutexName);
                try
                {
                    acquired = mutex.WaitOne(MutexWaitMs);
                }
                catch (AbandonedMutexException)
                {
                    // The previous holder's THREAD terminated while owning this mutex without calling
                    // ReleaseMutex -- exactly what happens every deploy, when stop_publish_start.ps1
                    // force-stops APEX-LIVE/APEX-PROD mid-cycle. .NET still grants THIS waiter ownership
                    // despite throwing to warn about it (documented Mutex behavior). Found live 2026-07-30:
                    // the first deploy after this file was added left NO_FUNDING_DATA blocking the live
                    // loop for 26+ minutes post-restart -- if this exception fell into the generic catch
                    // below without setting acquired=true, the mutex would be treated as never-acquired,
                    // so the finally block below would never release it either, forcing every subsequent
                    // Throttle() call system-wide (from either service, forever) to eat the full
                    // MutexWaitMs on every single Binance HTTP call until the next abandonment recycles
                    // ownership -- a self-inflicted, permanent 3s-per-call tax, not a transient hiccup.
                    acquired = true;
                }
                if (!acquired) return;

                long lastCallTicks = 0;
                try
                {
                    if (File.Exists(StateFilePath))
                    {
                        string text = File.ReadAllText(StateFilePath);
                        long.TryParse(text, out lastCallTicks);
                    }
                }
                catch { }

                if (lastCallTicks > 0)
                {
                    double elapsedMs = (DateTime.UtcNow.Ticks - lastCallTicks) / 10000.0;
                    if (elapsedMs < MinIntervalMs)
                    {
                        int sleepMs = (int)(MinIntervalMs - elapsedMs);
                        if (sleepMs > 0 && sleepMs <= MinIntervalMs)
                        {
                            Thread.Sleep(sleepMs);
                        }
                    }
                }

                try
                {
                    if (File.Exists(WeightStateFilePath))
                    {
                        string[] parts = File.ReadAllText(WeightStateFilePath).Split('|');
                        long weightTicks;
                        int usedWeight;
                        if (parts.Length == 2
                            && long.TryParse(parts[0], out weightTicks)
                            && int.TryParse(parts[1], out usedWeight))
                        {
                            double weightAgeMs = (DateTime.UtcNow.Ticks - weightTicks) / 10000.0;
                            if (weightAgeMs >= 0 && weightAgeMs <= WeightReadingMaxAgeMs
                                && usedWeight >= WeightCapPerMinute * WeightBackoffThresholdFraction)
                            {
                                Thread.Sleep(WeightBackoffMs);
                            }
                        }
                    }
                }
                catch { /* fail open -- a bad reading just skips the extra backoff */ }

                try
                {
                    string dir = Path.GetDirectoryName(StateFilePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    File.WriteAllText(StateFilePath, DateTime.UtcNow.Ticks.ToString());
                }
                catch { }
            }
            catch
            {
                // Fail open -- never let the rate limiter itself block or break trading.
            }
            finally
            {
                if (acquired)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
                if (mutex != null)
                {
                    try { mutex.Dispose(); } catch { }
                }
            }
        }
    }
}
