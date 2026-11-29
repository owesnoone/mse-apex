using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExchangeClient
{
    public struct MarketStateSnapshot
    {
        public decimal DepthDecay;
        public decimal VPIN;
        public decimal CVDVelocity;
        public decimal LiquidationVelocity;
        public decimal ATRVolatility;
        public decimal PortfolioCovariance;
    }

    public sealed class LocalL2BookMirror
    {
        private static readonly bool IsMockExchange =
            string.Equals(Environment.GetEnvironmentVariable("APEX_MOCK_EXCHANGE"), "true", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Environment.GetEnvironmentVariable("APEX_MOCK_EXCHANGE"), "1", StringComparison.OrdinalIgnoreCase);

        private static string GetLivePath(string fileName)
        {
            string combined = Apex.Platform.RootResolution.ActiveModeResolver.ResolveRuntimeLiveRoot();
            if (!Directory.Exists(combined))
            {
                try { Directory.CreateDirectory(combined); } catch { }
            }
            return Path.Combine(combined, fileName);
        }

        private static readonly LocalL2BookMirror instance = new LocalL2BookMirror();
        private static readonly object instanceLock = new object();
        private static volatile bool instanceStarted = false;
        public static LocalL2BookMirror Instance
        {
            get
            {
                if (!instanceStarted)
                {
                    lock (instanceLock)
                    {
                        if (!instance.started)
                        {
                            instance.Start();
                        }
                        instanceStarted = true;
                    }
                }
                return instance;
            }
        }

        private readonly object stateLock = new object();

        [ThreadStatic]
        private static Dictionary<string, SymbolState> symbolsThreadLocal;
        private readonly Dictionary<string, SymbolState> sharedSymbols = new Dictionary<string, SymbolState>(StringComparer.OrdinalIgnoreCase);

        private Dictionary<string, SymbolState> Symbols
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    if (symbolsThreadLocal == null)
                    {
                        symbolsThreadLocal = new Dictionary<string, SymbolState>(StringComparer.OrdinalIgnoreCase);
                    }
                    return symbolsThreadLocal;
                }
                return sharedSymbols;
            }
        }

        private readonly List<string> activeSymbols = new List<string>();
        private readonly List<Thread> socketThreads = new List<Thread>();
        private CancellationTokenSource cts;
        private bool started = false;

        [ThreadStatic]
        private static decimal? obiThresholdThreadLocal;
        private decimal obiThresholdField = 0.60m;
        public decimal ObiThreshold
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return obiThresholdThreadLocal ?? obiThresholdField;
                }
                return obiThresholdField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    obiThresholdThreadLocal = value;
                }
                else
                {
                    obiThresholdField = value;
                }
            }
        }

        [ThreadStatic]
        private static decimal? cvdThresholdThreadLocal;
        private decimal cvdThresholdField = 60.0m;
        public decimal CvdThreshold
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return cvdThresholdThreadLocal ?? cvdThresholdField;
                }
                return cvdThresholdField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    cvdThresholdThreadLocal = value;
                }
                else
                {
                    cvdThresholdField = value;
                }
            }
        }

        [ThreadStatic]
        private static decimal? vpinThresholdThreadLocal;
        private decimal vpinThresholdField = 0.80m;
        public decimal VpinThreshold
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return vpinThresholdThreadLocal ?? vpinThresholdField;
                }
                return vpinThresholdField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    vpinThresholdThreadLocal = value;
                }
                else
                {
                    vpinThresholdField = value;
                }
            }
        }

        [ThreadStatic]
        private static decimal? decayThresholdThreadLocal;
        private decimal decayThresholdField = 100.0m;
        public decimal DecayThreshold
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return decayThresholdThreadLocal ?? decayThresholdField;
                }
                return decayThresholdField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    decayThresholdThreadLocal = value;
                }
                else
                {
                    decayThresholdField = value;
                }
            }
        }

        public int MaxParallelSlots = 5;

        [ThreadStatic]
        private static decimal? volatilityFloorThreadLocal;
        private decimal volatilityFloorField = 1.0m;
        public decimal VolatilityFloor
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return volatilityFloorThreadLocal ?? volatilityFloorField;
                }
                return volatilityFloorField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    volatilityFloorThreadLocal = value;
                }
                else
                {
                    volatilityFloorField = value;
                }
            }
        }

        [ThreadStatic]
        private static decimal? inventorySkewLimitThreadLocal;
        private decimal inventorySkewLimitField = 0.66m;
        public decimal InventorySkewLimit
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return inventorySkewLimitThreadLocal ?? inventorySkewLimitField;
                }
                return inventorySkewLimitField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    inventorySkewLimitThreadLocal = value;
                }
                else
                {
                    inventorySkewLimitField = value;
                }
            }
        }

        [ThreadStatic]
        private static decimal? hurstRegimeCutoffThreadLocal;
        private decimal hurstRegimeCutoffField = 0.50m;
        public decimal HurstRegimeCutoff
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return hurstRegimeCutoffThreadLocal ?? hurstRegimeCutoffField;
                }
                return hurstRegimeCutoffField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    hurstRegimeCutoffThreadLocal = value;
                }
                else
                {
                    hurstRegimeCutoffField = value;
                }
            }
        }

        [ThreadStatic]
        private static decimal? queueDegradationRateThreadLocal;
        private decimal queueDegradationRateField = 0.15m;
        public decimal QueueDegradationRate
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return queueDegradationRateThreadLocal ?? queueDegradationRateField;
                }
                return queueDegradationRateField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    queueDegradationRateThreadLocal = value;
                }
                else
                {
                    queueDegradationRateField = value;
                }
            }
        }

        [ThreadStatic]
        private static decimal? atrTpGradientScaleThreadLocal;
        private decimal atrTpGradientScaleField = 0.70m;
        public decimal AtrTpGradientScale
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return atrTpGradientScaleThreadLocal ?? atrTpGradientScaleField;
                }
                return atrTpGradientScaleField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    atrTpGradientScaleThreadLocal = value;
                }
                else
                {
                    atrTpGradientScaleField = value;
                }
            }
        }

        [ThreadStatic]
        private static bool? enableTrendAsymmetryThreadLocal;
        private bool enableTrendAsymmetryField = true;
        public bool EnableTrendAsymmetry
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return enableTrendAsymmetryThreadLocal ?? enableTrendAsymmetryField;
                }
                return enableTrendAsymmetryField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    enableTrendAsymmetryThreadLocal = value;
                }
                else
                {
                    enableTrendAsymmetryField = value;
                }
            }
        }

        public decimal TrendAsymmetryKellyScale = 0.15m;
        public decimal TrendAsymmetryAtrOffsetMultiplier = 2.0m;
        public bool EnableTelemetryLiberation = true;
        public decimal TelemetryLiberationSizeFloorUsdt = 10.0m;
        public decimal ExitTouchLockDurationSec = 3.0m;
        public bool EnableVolOfVolSizing = true;
        public decimal VolOfVolBreakoutScale = 0.50m;
        public decimal VolOfVolSqueezeScale = 1.25m;
        public decimal AltcoinObiCvdScale = 0.70m;

        [ThreadStatic]
        private static decimal? slRatioThreadLocal;
        private decimal slRatioField = 1.50m;
        public decimal SlRatio
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return slRatioThreadLocal ?? slRatioField;
                }
                return slRatioField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    slRatioThreadLocal = value;
                }
                else
                {
                    slRatioField = value;
                }
            }
        }

        [ThreadStatic]
        private static decimal? kellyScaleThreadLocal;
        private decimal kellyScaleField = 1.0m;
        public decimal KellyScale
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return kellyScaleThreadLocal ?? kellyScaleField;
                }
                return kellyScaleField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    kellyScaleThreadLocal = value;
                }
                else
                {
                    kellyScaleField = value;
                }
            }
        }

        [ThreadStatic]
        private static Dictionary<string, Dictionary<string, decimal>> directionOverridesThreadLocal;
        private readonly Dictionary<string, Dictionary<string, decimal>> sharedDirectionOverrides = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);

        private Dictionary<string, Dictionary<string, decimal>> directionOverridesMap
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    if (directionOverridesThreadLocal == null)
                    {
                        directionOverridesThreadLocal = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);
                    }
                    return directionOverridesThreadLocal;
                }
                return sharedDirectionOverrides;
            }
        }

        [ThreadStatic]
        private static decimal? minFullyLoadedMoveToCostRatioThreadLocal;
        private decimal minFullyLoadedMoveToCostRatioField = 1.00m;
        public decimal MinFullyLoadedMoveToCostRatio
        {
            get
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    return minFullyLoadedMoveToCostRatioThreadLocal ?? minFullyLoadedMoveToCostRatioField;
                }
                return minFullyLoadedMoveToCostRatioField;
            }
            set
            {
                if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    minFullyLoadedMoveToCostRatioThreadLocal = value;
                }
                else
                {
                    minFullyLoadedMoveToCostRatioField = value;
                }
            }
        }
        public decimal CorrelationGradientStart = 0.70m;
        public decimal CorrelationGradientFactor = 1.67m;
        public decimal CorrelationScaleFloor = 0.50m;
        // Exit guardrail parameters (moved from FastLoopOrchestrator hardcoded constants)
        public decimal EarlyTakeProfitPct = 0.10m;
        public decimal ForecastMissExitPct = 0.70m;
        public decimal CaptureDecayArmPct = 0.015m;
        public decimal CaptureDecayRetainPct = 0.85m;
        public int CaptureDecayMinHoldSec = 45;
        public decimal MeasuredRttMs;
        public decimal SimulatedRttMs;
        private long lastRttLogMs = 0;
        private FileSystemWatcher configWatcher;

        // NOTE (2026-07-18, sixth-round audit): discovery_policy.json's StrategyParameters block has
        // four fields this live loader deliberately does NOT read -- EnableSlotSegmentation,
        // SlotAllocationPct, FastSlotsCount, DisableShortHorizons. They sit alongside genuinely-wired
        // siblings (MaxParallelSlots, EnableTrendAsymmetry, etc. below) so their absence here is easy to
        // miss. They are read ONLY by BenchmarkEngine.cs (the offline `operator bench` tournament tool),
        // never by this live config loader or anything downstream of it (CandidateUniverseBuilder.cs,
        // MicrostructureFilters.cs). Currently benign -- runtime/control/discovery_policy.json's
        // live-effective copy has all four at their default no-op values -- but an operator editing this
        // file expecting a LIVE effect from slot segmentation or disabling short horizons would be
        // silently ignored. Left unwired deliberately (wiring the live scanning path to these would be
        // real feature work, not a one-line fix) -- documented here so this doesn't get re-flagged as a
        // silent bug without this context.
        private void LoadThresholds()
        {
            try
            {
                string configPath = "C:\\APEX\\runtime\\control\\discovery_policy.json";
                if (!File.Exists(configPath))
                {
                    configPath = "C:\\APEX\\product\\configuration\\defaults\\discovery_policy.json";
                }
                if (File.Exists(configPath))
                {
                    string configText = File.ReadAllText(configPath);
                    var serializer = new JavaScriptSerializer();
                    serializer.MaxJsonLength = int.MaxValue;
                    var config = serializer.Deserialize<Dictionary<string, object>>(configText);
                    if (config != null)
                    {
                        var target = config;
                        if (config.ContainsKey("StrategyParameters"))
                        {
                            var nested = config["StrategyParameters"] as Dictionary<string, object>;
                            if (nested != null)
                            {
                                target = nested;
                            }
                        }
                        lock (stateLock)
                        {
                            if (target.ContainsKey("ObiThreshold"))
                            {
                                ObiThreshold = Convert.ToDecimal(target["ObiThreshold"]);
                            }
                            if (target.ContainsKey("CvdThreshold"))
                            {
                                CvdThreshold = Convert.ToDecimal(target["CvdThreshold"]);
                            }
                            if (target.ContainsKey("VpinThreshold"))
                                VpinThreshold = Convert.ToDecimal(target["VpinThreshold"]);
                            if (target.ContainsKey("DecayThreshold"))
                                DecayThreshold = Convert.ToDecimal(target["DecayThreshold"]);
                            if (target.ContainsKey("MaxParallelSlots"))
                                MaxParallelSlots = Convert.ToInt32(target["MaxParallelSlots"]);
                            else
                                MaxParallelSlots = 5;
                            if (target.ContainsKey("SimulatedRttMs"))
                            {
                                SimulatedRttMs = Convert.ToDecimal(target["SimulatedRttMs"]);
                            }
                            if (target.ContainsKey("VolatilityFloor"))
                            {
                                VolatilityFloor = Convert.ToDecimal(target["VolatilityFloor"]);
                            }
                            if (target.ContainsKey("InventorySkewLimit"))
                            {
                                InventorySkewLimit = Convert.ToDecimal(target["InventorySkewLimit"]);
                            }
                            if (target.ContainsKey("HurstRegimeCutoff"))
                            {
                                HurstRegimeCutoff = Convert.ToDecimal(target["HurstRegimeCutoff"]);
                            }
                             if (target.ContainsKey("QueueDegradationRate"))
                             {
                                 QueueDegradationRate = Convert.ToDecimal(target["QueueDegradationRate"]);
                             }
                             if (target.ContainsKey("SlRatio"))
                             {
                                 SlRatio = Convert.ToDecimal(target["SlRatio"]);
                             }
                             if (target.ContainsKey("KellyScale"))
                             {
                                 KellyScale = Convert.ToDecimal(target["KellyScale"]);
                             }
                            if (target.ContainsKey("AtrTpGradientScale"))
                            {
                                AtrTpGradientScale = Convert.ToDecimal(target["AtrTpGradientScale"]);
                            }
                            if (target.ContainsKey("SweepBlockThreshold"))
                            {
                                Apex.Domains.DecisionKernel.MicrostructureFilters.SweepBlockThreshold = Convert.ToDouble(target["SweepBlockThreshold"]);
                            }
                            if (target.ContainsKey("SweepDecayHalfLifeSec"))
                            {
                                Apex.Domains.DecisionKernel.MicrostructureFilters.SweepDecayHalfLifeSec = Convert.ToDouble(target["SweepDecayHalfLifeSec"]);
                            }
                            if (target.ContainsKey("EnableTrendAsymmetry"))
                            {
                                EnableTrendAsymmetry = Convert.ToBoolean(target["EnableTrendAsymmetry"]);
                            }
                            if (target.ContainsKey("TrendAsymmetryKellyScale"))
                            {
                                TrendAsymmetryKellyScale = Convert.ToDecimal(target["TrendAsymmetryKellyScale"]);
                            }
                            if (target.ContainsKey("TrendAsymmetryAtrOffsetMultiplier"))
                            {
                                TrendAsymmetryAtrOffsetMultiplier = Convert.ToDecimal(target["TrendAsymmetryAtrOffsetMultiplier"]);
                            }
                            if (target.ContainsKey("EnableTelemetryLiberation"))
                            {
                                EnableTelemetryLiberation = Convert.ToBoolean(target["EnableTelemetryLiberation"]);
                            }
                            if (target.ContainsKey("TelemetryLiberationSizeFloorUsdt"))
                            {
                                TelemetryLiberationSizeFloorUsdt = Convert.ToDecimal(target["TelemetryLiberationSizeFloorUsdt"]);
                            }
                            if (target.ContainsKey("ExitTouchLockDurationSec"))
                            {
                                ExitTouchLockDurationSec = Convert.ToDecimal(target["ExitTouchLockDurationSec"]);
                            }
                            if (target.ContainsKey("EnableVolOfVolSizing"))
                            {
                                EnableVolOfVolSizing = Convert.ToBoolean(target["EnableVolOfVolSizing"]);
                            }
                            if (target.ContainsKey("MinFullyLoadedMoveToCostRatio"))
                            {
                                MinFullyLoadedMoveToCostRatio = Convert.ToDecimal(target["MinFullyLoadedMoveToCostRatio"]);
                            }
                            if (target.ContainsKey("VolOfVolBreakoutScale"))
                            {
                                VolOfVolBreakoutScale = Convert.ToDecimal(target["VolOfVolBreakoutScale"]);
                            }
                            if (target.ContainsKey("VolOfVolSqueezeScale"))
                            {
                                VolOfVolSqueezeScale = Convert.ToDecimal(target["VolOfVolSqueezeScale"]);
                            }
                            if (target.ContainsKey("EarlyTakeProfitPct"))
                            {
                                EarlyTakeProfitPct = Convert.ToDecimal(target["EarlyTakeProfitPct"]);
                            }
                            if (target.ContainsKey("ForecastMissExitPct"))
                            {
                                ForecastMissExitPct = Convert.ToDecimal(target["ForecastMissExitPct"]);
                            }
                            if (target.ContainsKey("CaptureDecayArmPct"))
                            {
                                CaptureDecayArmPct = Convert.ToDecimal(target["CaptureDecayArmPct"]);
                            }
                            if (target.ContainsKey("CaptureDecayRetainPct"))
                            {
                                CaptureDecayRetainPct = Convert.ToDecimal(target["CaptureDecayRetainPct"]);
                            }
                            if (target.ContainsKey("CaptureDecayMinHoldSec"))
                            {
                                CaptureDecayMinHoldSec = Convert.ToInt32(target["CaptureDecayMinHoldSec"]);
                            }

                            // Load KellySizingSettings
                            if (target.ContainsKey("KellySizingSettings"))
                            {
                                var kellySettings = target["KellySizingSettings"] as Dictionary<string, object>;
                                if (kellySettings != null)
                                {
                                    if (kellySettings.ContainsKey("CorrelationGradientStart"))
                                        CorrelationGradientStart = Convert.ToDecimal(kellySettings["CorrelationGradientStart"]);
                                    if (kellySettings.ContainsKey("CorrelationGradientFactor"))
                                        CorrelationGradientFactor = Convert.ToDecimal(kellySettings["CorrelationGradientFactor"]);
                                    if (kellySettings.ContainsKey("CorrelationScaleFloor"))
                                        CorrelationScaleFloor = Convert.ToDecimal(kellySettings["CorrelationScaleFloor"]);
                                }
                            }

                            // Load per-horizon ExpectedMoveFloorBps into CandidateVectorPolicy
                            if (target.ContainsKey("Horizons"))
                            {
                                var horizons = target["Horizons"] as Dictionary<string, object>;
                                if (horizons != null)
                                {
                                    string[] hzns = ExecutionParams.GetHorizonMenu();
                                    for (int hi = 0; hi < hzns.Length; hi++)
                                    {
                                        if (horizons.ContainsKey(hzns[hi]))
                                        {
                                            var hBlock = horizons[hzns[hi]] as Dictionary<string, object>;
                                            if (hBlock != null && hBlock.ContainsKey("ExpectedMoveFloorBps"))
                                            {
                                                Apex.Domains.DecisionKernel.CandidateVectorPolicy.SetExpectedMoveFloor(hzns[hi], Convert.ToDecimal(hBlock["ExpectedMoveFloorBps"]));
                                            }
                                        }
                                    }
                                }
                            }

                            // Load MicrostructureSettings
                            if (target.ContainsKey("MicrostructureSettings"))
                            {
                                var microSettings = target["MicrostructureSettings"] as Dictionary<string, object>;
                                if (microSettings != null && microSettings.ContainsKey("AltcoinObiCvdScale"))
                                {
                                    AltcoinObiCvdScale = Convert.ToDecimal(microSettings["AltcoinObiCvdScale"]);
                                }
                            }

                            if (target.ContainsKey("AsymmetricParameters"))
                            {
                                var dirDict = target["AsymmetricParameters"] as Dictionary<string, object>;
                                if (dirDict != null)
                                {
                                    directionOverridesMap.Clear();
                                    foreach (var kvp in dirDict)
                                    {
                                        var sideBlock = kvp.Value as Dictionary<string, object>;
                                        if (sideBlock != null)
                                        {
                                            var sideOverrides = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                                            foreach (var inner in sideBlock)
                                            {
                                                sideOverrides[inner.Key] = Convert.ToDecimal(inner.Value);
                                            }
                                            directionOverridesMap[NormalizeSide(kvp.Key)] = sideOverrides;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Catch locks/concurrency issues during file write
            }
        }

        private string NormalizeSide(string side)
        {
            if (string.IsNullOrEmpty(side)) return "NONE";
            if (string.Equals(side, "BUY", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase))
                return "LONG";
            if (string.Equals(side, "SELL", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                return "SHORT";
            return side.ToUpperInvariant();
        }

        public void ClearDirectionOverrides()
        {
            lock (stateLock)
            {
                directionOverridesMap.Clear();
            }
        }

        // Symbols already resolves to a per-thread dictionary while APEX_BENCHMARK_RUNNING is set
        // (see the Symbols property above), but that isolation is per-THREAD, not per-candidate --
        // a pool thread that simulates candidate A and then candidate B within the same
        // Parallel.ForEach stage still finds A's leftover order-book/OBI/CVD state under its own
        // thread-local dictionary and would silently reuse it for B. Must be called at the very
        // start of every RunSimulation, alongside ClearDirectionOverrides. Guarded to only ever
        // touch the benchmark-mode thread-local dictionary, never the live shared one.
        public void ClearSymbolState()
        {
            if (!string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", System.StringComparison.OrdinalIgnoreCase))
                return;
            lock (stateLock)
            {
                Symbols.Clear();
            }
        }

        public void SetDirectionOverride(string side, string key, decimal value)
        {
            lock (stateLock)
            {
                string normSide = NormalizeSide(side);
                Dictionary<string, decimal> overrides;
                if (!directionOverridesMap.TryGetValue(normSide, out overrides))
                {
                    overrides = new Dictionary<string, decimal>(System.StringComparer.OrdinalIgnoreCase);
                    directionOverridesMap[normSide] = overrides;
                }
                overrides[key] = value;
            }
        }

        public decimal GetObiThreshold(string side)
        {
            lock (stateLock)
            {
                string normSide = NormalizeSide(side);
                Dictionary<string, decimal> overrides;
                decimal val;
                if (directionOverridesMap.TryGetValue(normSide, out overrides) && overrides.TryGetValue("ObiThreshold", out val))
                    return val;
                return ObiThreshold;
            }
        }

        public decimal GetCvdThreshold(string side)
        {
            lock (stateLock)
            {
                string normSide = NormalizeSide(side);
                Dictionary<string, decimal> overrides;
                decimal val;
                if (directionOverridesMap.TryGetValue(normSide, out overrides) && overrides.TryGetValue("CvdThreshold", out val))
                    return val;
                return CvdThreshold;
            }
        }

        public decimal GetSlRatio(string side, decimal defaultVal)
        {
            lock (stateLock)
            {
                string normSide = NormalizeSide(side);
                Dictionary<string, decimal> overrides;
                decimal val;
                if (directionOverridesMap.TryGetValue(normSide, out overrides) && overrides.TryGetValue("SlRatio", out val))
                    return val;
                return defaultVal;
            }
        }

        public decimal GetKellyScale(string side, decimal defaultVal)
        {
            lock (stateLock)
            {
                string normSide = NormalizeSide(side);
                Dictionary<string, decimal> overrides;
                decimal val;
                if (directionOverridesMap.TryGetValue(normSide, out overrides) && overrides.TryGetValue("KellyScale", out val))
                    return val;
                return defaultVal;
            }
        }

        public decimal GetAtrTpGradientScale(string side)
        {
            lock (stateLock)
            {
                string normSide = NormalizeSide(side);
                Dictionary<string, decimal> overrides;
                decimal val;
                if (directionOverridesMap.TryGetValue(normSide, out overrides) && overrides.TryGetValue("AtrTpGradientScale", out val))
                    return val;
                return AtrTpGradientScale;
            }
        }

        public decimal GetMeasuredRttMs()
        {
            lock (stateLock)
            {
                return MeasuredRttMs;
            }
        }

        public decimal GetSimulatedRttMs()
        {
            lock (stateLock)
            {
                return SimulatedRttMs;
            }
        }

        private LocalL2BookMirror()
        {
            try
            {
                string configDir = "C:\\APEX\\runtime\\control";
                if (!Directory.Exists(configDir))
                {
                    configDir = "C:\\APEX\\product\\configuration\\defaults";
                }
                string configPath = Path.Combine(configDir, "discovery_policy.json");
                if (!File.Exists(configPath))
                {
                    configDir = "C:\\APEX\\product\\configuration\\defaults";
                    configPath = Path.Combine(configDir, "discovery_policy.json");
                }

                LoadThresholds();

                if (File.Exists(configPath))
                {
                    string configText = File.ReadAllText(configPath);
                    var serializer = new JavaScriptSerializer();
                    serializer.MaxJsonLength = int.MaxValue;
                    var config = serializer.Deserialize<Dictionary<string, object>>(configText);
                    if (config != null && config.ContainsKey("Symbols"))
                    {
                        var SymbolsList = config["Symbols"] as ArrayList;
                        if (SymbolsList != null)
                        {
                            foreach (var symObj in SymbolsList)
                            {
                                string sym = Convert.ToString(symObj).Trim().ToUpperInvariant();
                                if (!string.IsNullOrEmpty(sym))
                                {
                                    activeSymbols.Add(sym);
                                    Symbols[sym] = new SymbolState(sym);
                                }
                            }
                        }
                    }
                }

                if (Directory.Exists(configDir))
                {
                    configWatcher = new FileSystemWatcher(configDir, "discovery_policy.json");
                    configWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
                    configWatcher.Changed += (s, e) => {
                        Thread.Sleep(100);
                        LoadThresholds();
                    };
                    configWatcher.EnableRaisingEvents = true;
                }
            }
            catch (Exception)
            {
                // Fallback list if configuration fails to load
                string[] fallback = new string[] { "BTCUSDT", "ETHUSDT", "SOLUSDT", "XRPUSDT" };
                foreach (string sym in fallback)
                {
                    activeSymbols.Add(sym);
                    Symbols[sym] = new SymbolState(sym);
                }
            }
        }

        public void Start()
        {
            lock (stateLock)
            {
                try
                {
                    System.IO.File.WriteAllText(GetLivePath("ws_started.log"), "Started at " + DateTime.UtcNow + " IsMockExchange=" + IsMockExchange);
                }
                catch { }
                if (started) return;
                started = true;

                try
                {
                    System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;
                }
                catch { }

                try
                {
                    System.Net.ServicePointManager.UseNagleAlgorithm = false;
                    System.Net.ServicePointManager.Expect100Continue = false;
                    System.Net.ServicePointManager.DefaultConnectionLimit = 512;
                }
                catch { }

                if (IsMockExchange)
                {
                    return;
                }

                cts = new CancellationTokenSource();

                int groupSize = 10;
                for (int i = 0; i < activeSymbols.Count; i += groupSize)
                {
                    List<string> group = new List<string>();
                    for (int j = i; j < i + groupSize && j < activeSymbols.Count; j++)
                    {
                        group.Add(activeSymbols[j]);
                    }

                    if (group.Count > 0)
                    {
                        Thread thread = new Thread(new ParameterizedThreadStart(SocketLoop));
                        thread.IsBackground = true;
                        thread.Name = "APEX-L2Mirror-WS" + (i / groupSize + 1);
                        try { thread.Priority = System.Threading.ThreadPriority.Highest; } catch { }
                        socketThreads.Add(thread);
                        thread.Start(group);
                    }
                }

                Thread liqThread = new Thread(new ThreadStart(LiquidationSocketLoop));
                liqThread.IsBackground = true;
                liqThread.Name = "APEX-L2Mirror-WS-Liquidation";
                try { liqThread.Priority = System.Threading.ThreadPriority.AboveNormal; } catch { }
                socketThreads.Add(liqThread);
                liqThread.Start();
            }
        }

        public void Stop()
        {
            lock (stateLock)
            {
                if (!started) return;
                started = false;
                if (cts != null)
                {
                    cts.Cancel();
                    cts.Dispose();
                    cts = null;
                }
                socketThreads.Clear();
            }
        }

        public bool TryGetBook(string symbol, out decimal bid, out decimal ask)
        {
            bid = 0m;
            ask = 0m;
            if (string.IsNullOrEmpty(symbol)) return false;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    if (IsMockExchange)
                    {
                        state = new SymbolState(symbol);
                        Symbols[symbol] = state;
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            lock (state.Lock)
            {
                bid = state.BestBid;
                ask = state.BestAsk;
                if (bid <= 0m || ask <= 0m)
                {
                    if (IsMockExchange)
                    {
                        if (symbol.IndexOf("BNB", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            bid = 578.40m;
                            ask = 578.60m;
                        }
                        else if (symbol.IndexOf("BTC", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            bid = 60000.00m;
                            ask = 60001.00m;
                        }
                        else
                        {
                            bid = 1.0000m;
                            ask = 1.0002m;
                        }
                        return true;
                    }
                }
                return bid > 0m && ask > 0m;
            }
        }

        public decimal GetDepthAtPrice(string symbol, string side, decimal price)
        {
            if (string.IsNullOrEmpty(symbol)) return 0m;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state)) return 0m;
            }
            lock (state.Lock)
            {
                if (string.Equals(side, "BUY", StringComparison.OrdinalIgnoreCase))
                {
                    for (int i = 0; i < state.BidPrices.Length; i++)
                    {
                        if (state.BidPrices[i] == price)
                        {
                            return state.BidQtys[i];
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < state.AskPrices.Length; i++)
                    {
                        if (state.AskPrices[i] == price)
                        {
                            return state.AskQtys[i];
                        }
                    }
                }
            }
            return 0m;
        }

        public struct SimpleTrade
        {
            public DateTime Timestamp;
            public decimal Price;
            public decimal Quantity;
        }

        public List<SimpleTrade> GetTradesSince(string symbol, DateTime sinceUtc)
        {
            var results = new List<SimpleTrade>();
            if (string.IsNullOrEmpty(symbol)) return results;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state)) return results;
            }
            lock (state.Lock)
            {
                for (int i = 0; i < state.RecentTrades.Count; i++)
                {
                    var t = state.RecentTrades[i];
                    if (t.Timestamp > sinceUtc)
                    {
                        SimpleTrade st = new SimpleTrade();
                        st.Timestamp = t.Timestamp;
                        st.Price = t.Price;
                        st.Quantity = t.Quantity;
                        results.Add(st);
                    }
                }
            }
            return results;
        }

        public void RecordTrade(string symbol, decimal price, decimal quantity, DateTime timestamp)
        {
            RecordSimulatedTrade(symbol, price, quantity, timestamp);
        }

        public void RecordSimulatedTrade(string symbol, decimal price, decimal quantity, DateTime timestamp)
        {
            if (string.IsNullOrEmpty(symbol)) return;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    state = new SymbolState(symbol);
                    Symbols[symbol] = state;
                }
            }
            lock (state.Lock)
            {
                TradeEvent trade = new TradeEvent();
                trade.Timestamp = timestamp;
                trade.Price = price;
                trade.Quantity = quantity;
                trade.IsBuyerMaker = false;
                state.RecentTrades.Add(trade);

                var cutoff = timestamp.AddMinutes(-1);
                for (int i = state.RecentTrades.Count - 1; i >= 0; i--)
                {
                    if (state.RecentTrades[i].Timestamp < cutoff)
                    {
                        state.RecentTrades.RemoveAt(i);
                    }
                }
            }
        }

        public void FeedHistoricalState(string symbol, decimal bid, decimal ask, decimal bidQty, decimal askQty, double obi, double cvd, DateTime timestamp, decimal tradeVolume = -1m)
        {
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    state = new SymbolState(symbol);
                    Symbols[symbol] = state;
                }
            }
            lock (state.Lock)
            {
                state.BestBid = bid;
                state.BestAsk = ask;
                state.BidQty = bidQty;
                state.AskQty = askQty;
                state.OBI = (decimal)obi;
                state.CVD = (decimal)cvd;
                
                state.BidPrices[0] = bid;
                state.BidQtys[0] = bidQty;
                state.AskPrices[0] = ask;
                state.AskQtys[0] = askQty;

                for (int i = 1; i < 20; i++)
                {
                    state.BidPrices[i] = 0m;
                    state.BidQtys[i] = 0m;
                    state.AskPrices[i] = 0m;
                    state.AskQtys[i] = 0m;
                }

                decimal mid = (bid + ask) / 2m;
                if (mid > 0m)
                {
                    TradeEvent trade = new TradeEvent();
                    trade.Timestamp = timestamp;
                    trade.Quantity = tradeVolume >= 0m ? tradeVolume : (bidQty + askQty) / 2m;
                    trade.Price = mid;
                    trade.IsBuyerMaker = (obi < 0);
                    state.LastTradeUtc = timestamp;
                    state.RecentTrades.Add(trade);

                    var cutoff = timestamp.AddMinutes(-1);
                    for (int i = state.RecentTrades.Count - 1; i >= 0; i--)
                    {
                        if (state.RecentTrades[i].Timestamp < cutoff)
                        {
                            state.RecentTrades.RemoveAt(i);
                        }
                    }

                    Apex.Domains.DecisionKernel.MicrostructureFilters.UpdateBtcEthSweeps(symbol, state.OBI, state.CVD);
                    Apex.Domains.DecisionKernel.VolatilityEngine.Instance.RecordPrice(symbol, mid);
                    Apex.Domains.DecisionKernel.PortfolioCorrelationEngine.Instance.UpdatePrice(symbol, mid);
                    Apex.Domains.DecisionKernel.MarketRegimeDetector.Instance.RecordPrice(symbol, mid);
                }
            }
        }

        public bool TryGetMarketStateSnapshot(string symbol, out MarketStateSnapshot snap)
        {
            snap = new MarketStateSnapshot();
            if (string.IsNullOrEmpty(symbol)) return false;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state)) return false;
            }
            lock (state.Lock)
            {
                snap.VPIN = state.VPIN;
                snap.DepthDecay = state.DepthDecay;
                snap.CVDVelocity = state.CVDVelocity;
                snap.LiquidationVelocity = 0m;
                snap.ATRVolatility = 0m;
                snap.PortfolioCovariance = 0m;
                return true;
            }
        }


        public List<Apex.Contracts.BinanceBookTickerResult> GetAllBookTickers()
        {
            var results = new List<Apex.Contracts.BinanceBookTickerResult>();
            lock (stateLock)
            {
                foreach (var kvp in Symbols)
                {
                    string symbol = kvp.Key;
                    SymbolState state = kvp.Value;
                    decimal bid = 0m;
                    decimal ask = 0m;
                    lock (state.Lock)
                    {
                        bid = state.BestBid;
                        ask = state.BestAsk;
                    }
                    if (bid <= 0m || ask <= 0m)
                    {
                        if (IsMockExchange)
                        {
                            if (symbol.IndexOf("BNB", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                bid = 578.40m;
                                ask = 578.60m;
                            }
                            else if (symbol.IndexOf("BTC", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                bid = 60000.00m;
                                ask = 60001.00m;
                            }
                            else
                            {
                                bid = 1.00m;
                                ask = 1.01m;
                            }
                        }
                    }
                    var ticker = new Apex.Contracts.BinanceBookTickerResult();
                    ticker.Success = bid > 0m && ask > 0m;
                    ticker.Symbol = symbol;
                    ticker.BidPrice = bid;
                    ticker.AskPrice = ask;
                    results.Add(ticker);
                }
            }
            return results;
        }

        public bool TryGetMicrostructure(string symbol, out decimal obi, out decimal cvd)
        {
            obi = 0m;
            cvd = 0m;
            if (string.IsNullOrEmpty(symbol)) return false;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    if (IsMockExchange)
                    {
                        state = new SymbolState(symbol);
                        Symbols[symbol] = state;
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            lock (state.Lock)
            {
                obi = state.OBI;
                cvd = state.CVD;
                if (obi == 0m && cvd == 0m)
                {
                    if (IsMockExchange)
                    {
                        obi = 0.10m;
                        cvd = 10.0m;
                    }
                }
                return true;
            }
        }

        public bool TryGetMicrostructure(string symbol, out decimal obi, out decimal cvd, out decimal cvdVelocity)
        {
            obi = 0m;
            cvd = 0m;
            cvdVelocity = 0m;
            if (string.IsNullOrEmpty(symbol)) return false;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    if (IsMockExchange)
                    {
                        state = new SymbolState(symbol);
                        Symbols[symbol] = state;
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            lock (state.Lock)
            {
                obi = state.OBI;
                cvd = state.CVD;
                cvdVelocity = state.CVDVelocity;
                if (obi == 0m && cvd == 0m)
                {
                    if (IsMockExchange)
                    {
                        obi = 0.10m;
                        cvd = 10.0m;
                        cvdVelocity = 0m;
                    }
                }
                return true;
            }
        }

        public bool TryGetVpinAndDecay(string symbol, out decimal vpin, out decimal decay)
        {
            vpin = 0m;
            decay = 0m;
            if (string.IsNullOrEmpty(symbol)) return false;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    if (IsMockExchange)
                    {
                        state = new SymbolState(symbol);
                        Symbols[symbol] = state;
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            lock (state.Lock)
            {
                vpin = state.VPIN;
                decay = state.DepthDecay;
                if (vpin == 0m && decay == 0m && IsMockExchange)
                {
                    vpin = 0.15m;
                    decay = 5.0m;
                }
                return true;
            }
        }

        public void GetDynamicVpinAndDecayThresholds(string symbol, out decimal vpinThreshold, out decimal decayThreshold)
        {
            var stack = new System.Diagnostics.StackTrace();
            if (stack.FrameCount > 100)
            {
                Console.WriteLine("RECURSION DETECTED! Stack trace:");
                Console.WriteLine(Environment.StackTrace);
                throw new InvalidOperationException("Recursion detected in GetDynamicVpinAndDecayThresholds");
            }
            decimal baseVpin = 0.80m;
            decimal baseDecay = 100.0m;
            decimal midPrice = 0m;
            decimal atr = 0m;

            lock (stateLock)
            {
                baseVpin = VpinThreshold;
                baseDecay = DecayThreshold;

                SymbolState state;
                if (!string.IsNullOrEmpty(symbol) && Symbols.TryGetValue(symbol, out state))
                {
                    lock (state.Lock)
                    {
                        decimal bid = state.BestBid;
                        decimal ask = state.BestAsk;
                        if (bid <= 0m || ask <= 0m)
                        {
                            if (IsMockExchange)
                            {
                                if (symbol.IndexOf("BNB", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    bid = 578.40m;
                                    ask = 578.60m;
                                }
                                else if (symbol.IndexOf("BTC", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    bid = 60000.00m;
                                    ask = 60001.00m;
                                }
                                else
                                {
                                    bid = 1.00m;
                                    ask = 1.01m;
                                }
                            }
                        }
                        midPrice = (bid + ask) / 2m;
                    }
                }
            }

            if (baseVpin <= 0m)
            {
                baseVpin = 0.70m;
            }
            if (baseDecay <= 0m)
            {
                baseDecay = 0.40m;
            }

            if (midPrice > 0m)
            {
                atr = Apex.Domains.DecisionKernel.VolatilityEngine.Instance.GetAtrBps(symbol, midPrice);
            }

            if (atr > 20.0m)
            {
                vpinThreshold = baseVpin * 1.20m;
            }
            else if (atr < 5.0m)
            {
                vpinThreshold = baseVpin * 0.80m;
            }
            else
            {
                vpinThreshold = baseVpin;
            }

            decimal decayScale = 1.0m;
            if (midPrice > 0m)
            {
                decayScale = 60000.0m / midPrice;
                if (decayScale < 0.1m)
                {
                    decayScale = 0.1m;
                }
                else if (decayScale > 1000m)
                {
                    decayScale = 1000m;
                }
            }
            decayThreshold = baseDecay * decayScale;
        }

        public MarketStateSnapshot GetMarketStateSnapshot(string symbol)
        {
            MarketStateSnapshot snap = new MarketStateSnapshot();
            if (string.IsNullOrEmpty(symbol)) return snap;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    if (IsMockExchange)
                    {
                        state = new SymbolState(symbol);
                        Symbols[symbol] = state;
                    }
                    else
                    {
                        return snap;
                    }
                }
            }

            lock (state.Lock)
            {
                snap.DepthDecay = state.DepthDecay;
                snap.VPIN = state.VPIN;
                snap.CVDVelocity = state.CVDVelocity;

                decimal liqVel = 0m;
                DateTime cutoff = DateTime.UtcNow.AddSeconds(-60);
                for (int i = state.RecentLiquidations.Count - 1; i >= 0; i--)
                {
                    if (state.RecentLiquidations[i].Timestamp < cutoff)
                    {
                        state.RecentLiquidations.RemoveAt(i);
                    }
                }
                for (int i = 0; i < state.RecentLiquidations.Count; i++)
                {
                    liqVel += state.RecentLiquidations[i].Quantity;
                }
                snap.LiquidationVelocity = liqVel;

                decimal bid = state.BestBid;
                decimal ask = state.BestAsk;
                if (bid <= 0m || ask <= 0m)
                {
                    if (IsMockExchange)
                    {
                        if (symbol.IndexOf("BNB", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            bid = 578.40m;
                            ask = 578.60m;
                        }
                        else if (symbol.IndexOf("BTC", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            bid = 60000.00m;
                            ask = 60001.00m;
                        }
                        else
                        {
                            bid = 1.00m;
                            ask = 1.01m;
                        }
                    }
                }

                decimal mid = (bid + ask) / 2m;
                if (mid > 0m)
                {
                    snap.ATRVolatility = Apex.Domains.DecisionKernel.VolatilityEngine.Instance.GetAtrBps(symbol, mid);
                }
                else
                {
                    snap.ATRVolatility = 0m;
                }

                snap.PortfolioCovariance = Apex.Domains.DecisionKernel.PortfolioCorrelationEngine.Instance.CalculateCovariance(symbol, "BTCUSDT");
            }

            return snap;
        }

        public void InjectMockVpin(string symbol, decimal vpin)
        {
            if (string.IsNullOrEmpty(symbol)) return;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    state = new SymbolState(symbol);
                    Symbols[symbol] = state;
                }
            }
            lock (state.Lock)
            {
                state.VPIN = vpin;
            }
        }

        public void InjectMockDecay(string symbol, decimal decay)
        {
            if (string.IsNullOrEmpty(symbol)) return;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    state = new SymbolState(symbol);
                    Symbols[symbol] = state;
                }
            }
            lock (state.Lock)
            {
                state.DepthDecay = decay;
            }
        }

        public void InjectMockLiquidation(string symbol, string side, decimal quantity, decimal price)
        {
            if (string.IsNullOrEmpty(symbol)) return;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    state = new SymbolState(symbol);
                    Symbols[symbol] = state;
                }
            }
            lock (state.Lock)
            {
                ProcessLiquidationEvent(state, side, quantity, price);
            }
        }

        private string GetLiquidationStreamUrl()
        {
            string mode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(null);
            if (string.Equals(mode, "testnet", StringComparison.OrdinalIgnoreCase))
            {
                return "wss://stream.binancefuture.com/ws/!forceOrder@arr";
            }
            return "wss://fstream.binance.com/ws/!forceOrder@arr";
        }

        private void LiquidationSocketLoop()
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;
            }
            catch { }

            string url = GetLiquidationStreamUrl();
            int backoffMs = 1000;

            while (true)
            {
                CancellationToken token;
                lock (stateLock)
                {
                    if (!started || cts == null) break;
                    token = cts.Token;
                }

                if (token.IsCancellationRequested) break;

                ClientWebSocket ws = null;
                try
                {
                    ws = new ClientWebSocket();
                    try { ws.Options.Proxy = null; } catch { }
                    try { ws.Options.SetBuffer(65536, 65536); } catch { }
                    try { ws.Options.KeepAliveInterval = System.TimeSpan.FromSeconds(30); } catch { }
                    ws.ConnectAsync(new Uri(url), token).Wait(token);
                    backoffMs = 1000;

                    byte[] buffer = new byte[65536];
                    MemoryStream stream = new MemoryStream();

                    while (ws.State == WebSocketState.Open)
                    {
                        if (token.IsCancellationRequested) break;

                        var result = ws.ReceiveAsync(new ArraySegment<byte>(buffer), token).Result;
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            ws.CloseAsync(WebSocketCloseStatus.NormalClosure, string.Empty, token).Wait(token);
                            break;
                        }

                        stream.Write(buffer, 0, result.Count);
                        if (result.EndOfMessage)
                        {
                            string rawJson = Encoding.UTF8.GetString(stream.ToArray());
                            stream.SetLength(0);

                            ParseLiquidationMessage(rawJson);
                        }
                    }
                }
                catch (Exception ex)
                {
                    try
                    {
                        File.AppendAllText(GetLivePath("ws_errors.log"), "[" + DateTime.UtcNow.ToString("o") + "] Liquidation WebSocket error: " + ex.ToString() + Environment.NewLine);
                    }
                    catch { }
                }
                finally
                {
                    if (ws != null)
                    {
                        try { ws.Dispose(); } catch { }
                    }
                }

                // Wait before reconnecting
                try
                {
                    Thread.Sleep(backoffMs);
                    backoffMs = Math.Min(30000, backoffMs * 2);
                }
                catch (Exception)
                {
                    break;
                }
            }
        }

        private void ParseLiquidationMessage(string json)
        {
            try
            {
                if (json.IndexOf("\"forceOrder\"", StringComparison.Ordinal) < 0) return;

                string symbol = ExtractSymbolForLiquidation(json);
                if (string.IsNullOrEmpty(symbol)) return;

                SymbolState state;
                lock (stateLock)
                {
                    if (!Symbols.TryGetValue(symbol, out state)) return;
                }

                string side = MatchFieldString(json, "S", "SELL") || MatchFieldString(json, "S", "sell") || MatchFieldString(json, "S", "SHORT") || MatchFieldString(json, "S", "short") ? "SELL" : "BUY";
                decimal qty = ParseFieldDecimal(json, "q");
                decimal price = ParseFieldDecimal(json, "p");

                lock (state.Lock)
                {
                    ProcessLiquidationEvent(state, side, qty, price);
                }
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(GetLivePath("ws_errors.log"), "[" + DateTime.UtcNow.ToString("o") + "] ParseLiquidationMessage error: " + ex.ToString() + Environment.NewLine);
                }
                catch { }
            }
        }

        private static bool MatchFieldString(string json, string key, string value)
        {
            int keyIdx = json.IndexOf("\"" + key + "\":");
            if (keyIdx < 0) return false;
            int start = json.IndexOf("\"", keyIdx + key.Length + 2) + 1;
            int end = json.IndexOf("\"", start);
            if (start > 0 && end > start)
            {
                int len = end - start;
                if (len != value.Length) return false;
                for (int i = 0; i < len; i++)
                {
                    if (json[start + i] != value[i]) return false;
                }
                return true;
            }
            return false;
        }

        private string ExtractSymbolForLiquidation(string json)
        {
            int sIdx = json.IndexOf("\"s\":");
            if (sIdx < 0) return null;
            int start = json.IndexOf("\"", sIdx + 4) + 1;
            int end = json.IndexOf("\"", start);
            if (start > 0 && end > start)
            {
                int len = end - start;
                lock (stateLock)
                {
                    foreach (var kvp in Symbols)
                    {
                        string sym = kvp.Key;
                        if (sym.Length == len)
                        {
                            bool match = true;
                            for (int i = 0; i < len; i++)
                            {
                                if (char.ToUpperInvariant(json[start + i]) != sym[i])
                                {
                                    match = false;
                                    break;
                                }
                            }
                            if (match) return sym;
                        }
                    }
                }
            }
            return null;
        }

        private void ProcessLiquidationEvent(SymbolState state, string side, decimal quantity, decimal price)
        {
            bool isBuyerMaker = string.Equals(side, "SELL", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase);
            TradeEvent trade = new TradeEvent();
            trade.Timestamp = DateTime.UtcNow;
            trade.Quantity = quantity;
            trade.Price = price;
            trade.IsBuyerMaker = isBuyerMaker;

            state.LastTradeUtc = DateTime.UtcNow;
            state.RecentTrades.Add(trade);

            // Prune trades older than 1 minute (Zero-GC)
            var cutoff = DateTime.UtcNow.AddMinutes(-1);
            for (int i = state.RecentTrades.Count - 1; i >= 0; i--)
            {
                if (state.RecentTrades[i].Timestamp < cutoff)
                {
                    state.RecentTrades.RemoveAt(i);
                }
            }

            state.RecentLiquidations.Add(trade);
            var cutoffLiq = DateTime.UtcNow.AddSeconds(-60);
            for (int i = state.RecentLiquidations.Count - 1; i >= 0; i--)
            {
                if (state.RecentLiquidations[i].Timestamp < cutoffLiq)
                {
                    state.RecentLiquidations.RemoveAt(i);
                }
            }

            try
            {
                string jsonl = "{\"symbol\":\"" + state.Symbol + "\",\"side\":\"" + side + "\",\"price\":" + price.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"quantity\":" + quantity.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"timestamp\":\"" + DateTime.UtcNow.ToString("o") + "\"}" + Environment.NewLine;
                File.AppendAllText(GetLivePath("forced_liquidations.jsonl"), jsonl);
            }
            catch {}

            RecalculateVpin(state);
        }

        private void RecalculateVpin(SymbolState state)
        {
            var cutoff30s = DateTime.UtcNow.AddSeconds(-30);
            decimal buyerVol30s = 0m;
            decimal sellerVol30s = 0m;

            for (int i = 0; i < state.RecentTrades.Count; i++)
            {
                var t = state.RecentTrades[i];
                if (t.Timestamp >= cutoff30s)
                {
                    if (t.IsBuyerMaker) sellerVol30s += t.Quantity;
                    else buyerVol30s += t.Quantity;
                }
            }

            decimal totalVol = buyerVol30s + sellerVol30s;
            if (totalVol > 0m)
            {
                state.VPIN = Math.Abs(buyerVol30s - sellerVol30s) / totalVol;
            }
            else
            {
                state.VPIN = 0m;
            }
        }

        public bool TryGetBookQty(string symbol, out decimal bidQty, out decimal askQty)
        {
            bidQty = 0m;
            askQty = 0m;
            if (string.IsNullOrEmpty(symbol)) return false;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    if (IsMockExchange)
                    {
                        bidQty = 100.0m;
                        askQty = 100.0m;
                        return true;
                    }
                    return false;
                }
            }
            lock (state.Lock)
            {
                bidQty = state.BidQty;
                askQty = state.AskQty;
                if (bidQty <= 0m && askQty <= 0m && IsMockExchange)
                {
                    bidQty = 100.0m;
                    askQty = 100.0m;
                }
                return true;
            }
        }

        public decimal GetTradedVolumeAtPrice(string symbol, decimal price, int ageSec)
        {
            if (string.IsNullOrEmpty(symbol) || price <= 0m || ageSec <= 0) return 0m;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state)) return 0m;
            }

            var cutoff = DateTime.UtcNow.AddSeconds(-ageSec);
            decimal volume = 0m;

            lock (state.Lock)
            {
                for (int i = 0; i < state.RecentTrades.Count; i++)
                {
                    var t = state.RecentTrades[i];
                    if (t.Timestamp >= cutoff && Math.Abs(t.Price - price) < 0.000001m)
                    {
                        volume += t.Quantity;
                    }
                }
            }

            return volume;
        }

        private string GetStreamUrlPrefix()
        {
            string mode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(null);
            if (string.Equals(mode, "testnet", StringComparison.OrdinalIgnoreCase))
            {
                return "wss://stream.binancefuture.com/stream?streams=";
            }
            return "wss://fstream.binance.com/stream?streams=";
        }

        private void SocketLoop(object param)
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;
            }
            catch { }

            var symGroup = param as List<string>;
            if (symGroup == null || symGroup.Count == 0) return;

            // Build stream URL
            var sb = new StringBuilder(this.GetStreamUrlPrefix());
            for (int i = 0; i < symGroup.Count; i++)
            {
                string symLower = symGroup[i].ToLowerInvariant();
                sb.Append(symLower).Append("@depth20@100ms/");
                sb.Append(symLower).Append("@aggTrade");
                if (i < symGroup.Count - 1)
                {
                    sb.Append("/");
                }
            }

            string url = sb.ToString();
            int backoffMs = 1000;

            while (true)
            {
                CancellationToken token;
                lock (stateLock)
                {
                    if (!started || cts == null) break;
                    token = cts.Token;
                }

                if (token.IsCancellationRequested) break;

                ClientWebSocket ws = null;
                try
                {
                    ws = new ClientWebSocket();
                    try { ws.Options.Proxy = null; } catch { }
                    try { ws.Options.SetBuffer(65536, 65536); } catch { }
                    try { ws.Options.KeepAliveInterval = System.TimeSpan.FromSeconds(30); } catch { }
                    ws.ConnectAsync(new Uri(url), token).Wait(token);
                    backoffMs = 1000;

                    var buffer = new byte[65536];
                    var stream = new MemoryStream();

                    while (ws.State == WebSocketState.Open)
                    {
                        if (token.IsCancellationRequested) break;

                        var result = ws.ReceiveAsync(new ArraySegment<byte>(buffer), token).Result;
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            ws.CloseAsync(WebSocketCloseStatus.NormalClosure, string.Empty, token).Wait(token);
                            break;
                        }

                        stream.Write(buffer, 0, result.Count);
                        if (result.EndOfMessage)
                        {
                            string rawJson = Encoding.UTF8.GetString(stream.ToArray());
                            stream.SetLength(0);

                            ParseStreamMessage(rawJson);
                        }
                    }
                }
                catch (Exception ex)
                {
                    try
                    {
                        File.AppendAllText(GetLivePath("ws_errors.log"), "[" + DateTime.UtcNow.ToString("o") + "] WebSocket error: " + ex.ToString() + Environment.NewLine);
                    }
                    catch { }
                }
                finally
                {
                    if (ws != null)
                    {
                        try { ws.Dispose(); } catch { }
                    }
                }

                // Wait before reconnecting
                try
                {
                    Thread.Sleep(backoffMs);
                    backoffMs = Math.Min(30000, backoffMs * 2);
                }
                catch (Exception)
                {
                    break;
                }
            }
        }

        private static string ExtractString(string json, string key)
        {
            int keyIdx = json.IndexOf("\"" + key + "\":");
            if (keyIdx < 0) return null;
            int start = json.IndexOf("\"", keyIdx + key.Length + 2) + 1;
            int end = json.IndexOf("\"", start);
            if (start > 0 && end > start) return json.Substring(start, end - start);
            return null;
        }

        private static void ParseBook20(string json, string key, decimal[] prices, decimal[] qtys, out decimal bestPrice, out decimal totalQty)
        {
            bestPrice = 0m; totalQty = 0m;
            for (int i = 0; i < 20; i++)
            {
                prices[i] = 0m;
                qtys[i] = 0m;
            }
            int keyIdx = json.IndexOf("\"" + key + "\":[");
            if (keyIdx < 0) return;

            int outerBracketIdx = json.IndexOf("[", keyIdx + key.Length + 2);
            if (outerBracketIdx < 0) return;

            int arrayEndIdx = -1;
            int bracketCount = 1;
            for (int k = outerBracketIdx + 1; k < json.Length; k++)
            {
                if (json[k] == '[') bracketCount++;
                else if (json[k] == ']')
                {
                    bracketCount--;
                    if (bracketCount == 0)
                    {
                        arrayEndIdx = k;
                        break;
                    }
                }
            }
            if (arrayEndIdx < 0) return;

            int searchIdx = outerBracketIdx + 1;

            for (int i = 0; i < 20; i++)
            {
                int start = json.IndexOf("[", searchIdx);
                if (start < 0 || start > arrayEndIdx) break;
                int end = json.IndexOf("]", start);
                if (end < 0 || end > arrayEndIdx) break;

                int pStart = json.IndexOf("\"", start) + 1;
                int pEnd = json.IndexOf("\"", pStart);
                decimal p = 0m;
                if (pStart > 0 && pEnd > pStart && pEnd < end)
                {
                    p = ParseDecimalDirect(json, pStart, pEnd);
                }

                int qStart = json.IndexOf("\"", pEnd + 1) + 1;
                int qEnd = json.IndexOf("\"", qStart);
                decimal q = 0m;
                if (qStart > 0 && qEnd > qStart && qEnd < end)
                {
                    q = ParseDecimalDirect(json, qStart, qEnd);
                }

                prices[i] = p;
                qtys[i] = q;

                if (i == 0) bestPrice = p;
                totalQty += q;
                searchIdx = end + 1;
            }
        }

        [ThreadStatic]
        private static char[] tl_charBuffer;

        [ThreadStatic]
        private static string[] tl_symbolCacheKeys;

        [ThreadStatic]
        private static string[] tl_symbolCacheValues;

        [ThreadStatic]
        private static int tl_symbolCacheCount;

        private static string GetCachedSymbol(char[] buffer, int len)
        {
            if (tl_symbolCacheKeys == null)
            {
                tl_symbolCacheKeys = new string[128];
                tl_symbolCacheValues = new string[128];
                tl_symbolCacheCount = 0;
            }

            for (int i = 0; i < tl_symbolCacheCount; i++)
            {
                string key = tl_symbolCacheKeys[i];
                if (key.Length == len)
                {
                    bool match = true;
                    for (int j = 0; j < len; j++)
                    {
                        if (key[j] != buffer[j])
                        {
                            match = false;
                            break;
                        }
                    }
                    if (match)
                    {
                        return tl_symbolCacheValues[i];
                    }
                }
            }

            string newSym = new string(buffer, 0, len);
            string upperSym = newSym.Trim().ToUpperInvariant();
            if (tl_symbolCacheCount < 128)
            {
                tl_symbolCacheKeys[tl_symbolCacheCount] = newSym;
                tl_symbolCacheValues[tl_symbolCacheCount] = upperSym;
                tl_symbolCacheCount++;
            }
            return upperSym;
        }

        private static string ExtractSymbolDirect(string jsonText)
        {
            int sIdx = jsonText.IndexOf("\"s\":");
            if (sIdx < 0) return null;
            int start = jsonText.IndexOf("\"", sIdx + 4) + 1;
            int end = jsonText.IndexOf("\"", start);
            if (start > 0 && end > start)
            {
                int len = end - start;
                if (tl_charBuffer == null || tl_charBuffer.Length < len)
                {
                    tl_charBuffer = new char[Math.Max(64, len)];
                }
                for (int i = 0; i < len; i++)
                {
                    tl_charBuffer[i] = jsonText[start + i];
                }
                return GetCachedSymbol(tl_charBuffer, len);
            }
            return null;
        }

        private static decimal ParseDecimalDirect(string json, int start, int end)
        {
            if (start >= end) return 0m;

            bool negative = false;
            int i = start;
            while (i < end && char.IsWhiteSpace(json[i])) i++;
            if (i < end && json[i] == '-')
            {
                negative = true;
                i++;
            }
            else if (i < end && json[i] == '+')
            {
                i++;
            }

            long intPart = 0;
            decimal fracPart = 0m;
            bool hasDec = false;
            decimal divisor = 10m;

            while (i < end)
            {
                char c = json[i];
                if (c == '.')
                {
                    hasDec = true;
                }
                else if (c >= '0' && c <= '9')
                {
                    int digit = c - '0';
                    if (!hasDec)
                    {
                        intPart = intPart * 10 + digit;
                    }
                    else
                    {
                        fracPart += (decimal)digit / divisor;
                        divisor *= 10m;
                    }
                }
                else if (c == 'e' || c == 'E')
                {
                    string fallbackStr = json.Substring(start, end - start);
                    return decimal.Parse(fallbackStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture);
                }
                i++;
            }

            decimal val = (decimal)intPart + fracPart;
            return negative ? -val : val;
        }

        private static decimal ParseFieldDecimal(string json, string key)
        {
            int keyIdx = json.IndexOf("\"" + key + "\":");
            if (keyIdx < 0) return 0m;
            int start = json.IndexOf("\"", keyIdx + key.Length + 2) + 1;
            int end = json.IndexOf("\"", start);
            if (start > 0 && end > start)
            {
                return ParseDecimalDirect(json, start, end);
            }
            return 0m;
        }

        private void ParseStreamMessage(string jsonText)
        {
            try
            {
                int eIdx = jsonText.IndexOf("\"E\":");
                if (eIdx >= 0)
                {
                    int start = eIdx + 4;
                    while (start < jsonText.Length && (jsonText[start] == ' ' || jsonText[start] == '\t' || jsonText[start] == '\r' || jsonText[start] == '\n'))
                    {
                        start++;
                    }
                    long eventTimeMs = 0;
                    bool parsed = false;
                    while (start < jsonText.Length && char.IsDigit(jsonText[start]))
                    {
                        eventTimeMs = eventTimeMs * 10 + (jsonText[start] - '0');
                        start++;
                        parsed = true;
                    }
                    if (parsed && eventTimeMs > 0)
                    {
                        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        long latency = nowMs - eventTimeMs;
                        decimal rtt = (decimal)(latency * 2);
                        if (rtt < 0m) rtt = 0m;
                        bool shouldLog = false;
                        lock (stateLock)
                        {
                            MeasuredRttMs = rtt;
                            if (MeasuredRttMs > 300m || SimulatedRttMs > 300m)
                            {
                                if (nowMs - lastRttLogMs >= 10000)
                                {
                                    lastRttLogMs = nowMs;
                                    shouldLog = true;
                                }
                            }
                        }
                        if (shouldLog)
                        {
                            try
                            {
                                File.AppendAllText(GetLivePath("ws_errors.log"), "[" + DateTime.UtcNow.ToString("o") + "] WebSocket RTT threshold exceeded. Measured: " + MeasuredRttMs + " ms, Simulated: " + SimulatedRttMs + " ms" + Environment.NewLine);
                            }
                            catch { }
                        }
                    }
                }

                int streamIdx = jsonText.IndexOf("\"stream\":");
                if (streamIdx < 0) return;

                int depth20Idx = jsonText.IndexOf("@depth20", streamIdx, StringComparison.OrdinalIgnoreCase);
                int aggTradeIdx = jsonText.IndexOf("@aggTrade", streamIdx, StringComparison.OrdinalIgnoreCase);

                bool isDepth = (depth20Idx >= 0 && depth20Idx - streamIdx < 100);
                bool isTrade = (aggTradeIdx >= 0 && aggTradeIdx - streamIdx < 100);

                if (isDepth)
                {
                    string symbol = ExtractSymbolDirect(jsonText);
                    if (string.IsNullOrEmpty(symbol)) return;

                    SymbolState state;
                    lock (stateLock)
                    {
                        if (!Symbols.TryGetValue(symbol, out state)) return;
                    }

                    decimal bestBid = 0m;
                    decimal bestAsk = 0m;
                    decimal bidQty = 0m;
                    decimal askQty = 0m;

                    lock (state.Lock)
                    {
                        Array.Copy(state.BidPrices, state.PrevBidPrices, 20);
                        Array.Copy(state.BidQtys, state.PrevBidQtys, 20);
                        Array.Copy(state.AskPrices, state.PrevAskPrices, 20);
                        Array.Copy(state.AskQtys, state.PrevAskQtys, 20);

                        ParseBook20(jsonText, "b", state.BidPrices, state.BidQtys, out bestBid, out bidQty);
                        ParseBook20(jsonText, "a", state.AskPrices, state.AskQtys, out bestAsk, out askQty);

                        decimal minDiff = decimal.MaxValue;
                        for (int i = 0; i < 19; i++)
                        {
                            if (state.BidPrices[i] > 0m && state.BidPrices[i + 1] > 0m)
                            {
                                decimal diff = state.BidPrices[i] - state.BidPrices[i + 1];
                                if (diff > 0m && diff < minDiff) minDiff = diff;
                            }
                            if (state.AskPrices[i] > 0m && state.AskPrices[i + 1] > 0m)
                            {
                                decimal diff = state.AskPrices[i + 1] - state.AskPrices[i];
                                if (diff > 0m && diff < minDiff) minDiff = diff;
                            }
                        }
                        if (minDiff != decimal.MaxValue && minDiff > 0m)
                        {
                            state.TickSize = minDiff;
                        }

                        decimal rawDecay = 0m;
                        if (bestBid > 0m && bestAsk > 0m)
                        {
                            for (int i = 0; i < 10; i++)
                            {
                                decimal prevPrice = state.PrevBidPrices[i];
                                decimal prevQty = state.PrevBidQtys[i];
                                if (prevPrice <= 0m || prevQty <= 0m) continue;

                                int foundIdx = -1;
                                for (int j = 0; j < 20; j++)
                                {
                                    if (state.BidPrices[j] == prevPrice)
                                    {
                                        foundIdx = j;
                                        break;
                                    }
                                }

                                decimal cancelQty = 0m;
                                if (foundIdx < 0)
                                {
                                    cancelQty = prevQty;
                                }
                                else
                                {
                                    decimal newQty = state.BidQtys[foundIdx];
                                    if (newQty < prevQty)
                                    {
                                        cancelQty = prevQty - newQty;
                                    }
                                }

                                if (cancelQty > 0m)
                                {
                                    decimal priceTicks = Math.Abs(prevPrice - bestBid) / state.TickSize;
                                    if (priceTicks < 1.0m) priceTicks = 1.0m;
                                    rawDecay += cancelQty / priceTicks;
                                }
                            }

                            for (int i = 0; i < 10; i++)
                            {
                                decimal prevPrice = state.PrevAskPrices[i];
                                decimal prevQty = state.PrevAskQtys[i];
                                if (prevPrice <= 0m || prevQty <= 0m) continue;

                                int foundIdx = -1;
                                for (int j = 0; j < 20; j++)
                                {
                                    if (state.AskPrices[j] == prevPrice)
                                    {
                                        foundIdx = j;
                                        break;
                                    }
                                }

                                decimal cancelQty = 0m;
                                if (foundIdx < 0)
                                {
                                    cancelQty = prevQty;
                                }
                                else
                                {
                                    decimal newQty = state.AskQtys[foundIdx];
                                    if (newQty < prevQty)
                                    {
                                        cancelQty = prevQty - newQty;
                                    }
                                }

                                if (cancelQty > 0m)
                                {
                                    decimal priceTicks = Math.Abs(prevPrice - bestAsk) / state.TickSize;
                                    if (priceTicks < 1.0m) priceTicks = 1.0m;
                                    rawDecay += cancelQty / priceTicks;
                                }
                            }

                            state.DepthDecay = state.DepthDecay == 0m ? rawDecay : (state.DepthDecay * 0.9m) + (rawDecay * 0.1m);
                        }

                        decimal syntheticSellerVol = 0m;
                        for (int i = 0; i < 5; i++)
                        {
                            decimal prevPrice = state.PrevBidPrices[i];
                            decimal prevQty = state.PrevBidQtys[i];
                            if (prevPrice <= 0m) continue;
                            int newIdx = -1;
                            for (int j = 0; j < 5; j++)
                            {
                                if (state.BidPrices[j] == prevPrice)
                                {
                                    newIdx = j;
                                    break;
                                }
                            }
                            if (newIdx < 0)
                            {
                                syntheticSellerVol += prevQty;
                            }
                            else
                            {
                                decimal diff = prevQty - state.BidQtys[newIdx];
                                if (diff > 0m)
                                {
                                    syntheticSellerVol += diff;
                                }
                            }
                        }

                        decimal syntheticBuyerVol = 0m;
                        for (int i = 0; i < 5; i++)
                        {
                            decimal prevPrice = state.PrevAskPrices[i];
                            decimal prevQty = state.PrevAskQtys[i];
                            if (prevPrice <= 0m) continue;
                            int newIdx = -1;
                            for (int j = 0; j < 5; j++)
                            {
                                if (state.AskPrices[j] == prevPrice)
                                {
                                    newIdx = j;
                                    break;
                                }
                            }
                            if (newIdx < 0)
                            {
                                syntheticBuyerVol += prevQty;
                            }
                            else
                            {
                                decimal diff = prevQty - state.AskQtys[newIdx];
                                if (diff > 0m)
                                {
                                    syntheticBuyerVol += diff;
                                }
                            }
                        }

                        decimal bid5 = 0m;
                        decimal ask5 = 0m;
                        decimal bid10 = 0m;
                        decimal ask10 = 0m;
                        decimal bid20 = 0m;
                        decimal ask20 = 0m;

                        for (int i = 0; i < 20; i++)
                        {
                            decimal weight = 1m / (i + 1m);
                            decimal bQty = state.BidQtys[i] * weight;
                            decimal aQty = state.AskQtys[i] * weight;

                            if (i < 5)
                            {
                                bid5 += bQty;
                                ask5 += aQty;
                            }
                            if (i < 10)
                            {
                                bid10 += bQty;
                                ask10 += aQty;
                            }
                            bid20 += bQty;
                            ask20 += aQty;
                        }

                        decimal obi5 = 0m;
                        if (bid5 + ask5 > 0m)
                        {
                            obi5 = (bid5 - ask5) / (bid5 + ask5);
                        }

                        decimal obi10 = 0m;
                        if (bid10 + ask10 > 0m)
                        {
                            obi10 = (bid10 - ask10) / (bid10 + ask10);
                        }

                        decimal obi20 = 0m;
                        if (bid20 + ask20 > 0m)
                        {
                            obi20 = (bid20 - ask20) / (bid20 + ask20);
                        }

                        decimal blendedObi = (obi5 + obi10 + obi20) / 3m;

                        if (bestBid > 0m) state.BestBid = bestBid;
                        if (bestAsk > 0m) state.BestAsk = bestAsk;
                        state.BidQty = bidQty;
                        state.AskQty = askQty;
                        state.OBI = Math.Round(blendedObi, 4);

                        // Prune trades older than 1 minute (Zero-GC)
                        var cutoff1m = DateTime.UtcNow.AddMinutes(-1);
                        for (int i = state.RecentTrades.Count - 1; i >= 0; i--)
                        {
                            if (state.RecentTrades[i].Timestamp < cutoff1m)
                            {
                                state.RecentTrades.RemoveAt(i);
                            }
                        }

                        bool isTradeStreamInactive = state.RecentTrades.Count == 0 || (DateTime.UtcNow - state.LastTradeUtc).TotalSeconds > 5.0;
                        if (isTradeStreamInactive)
                        {
                            decimal instCvd = 0m;
                            if (syntheticBuyerVol + syntheticSellerVol > 0m)
                            {
                                instCvd = 100m * (syntheticBuyerVol - syntheticSellerVol) / (syntheticBuyerVol + syntheticSellerVol);
                            }
                            state.CVD = Math.Round((state.CVD * 0.9m) + (instCvd * 0.1m), 2);
                            if (state.CVD > 80m) state.CVD = 80m; else if (state.CVD < -80m) state.CVD = -80m;
                            state.CVDShort = state.CVD;
                            state.CVDVelocity = 0m;
                            state.VPIN = 0m;
                        }
                        else
                        {
                            var cutoff30s = DateTime.UtcNow.AddSeconds(-30);
                            var cutoff5s = DateTime.UtcNow.AddSeconds(-5);
                            decimal buyerVol30s = 0m;
                            decimal sellerVol30s = 0m;
                            decimal buyerVol5s = 0m;
                            decimal sellerVol5s = 0m;

                            for (int i = 0; i < state.RecentTrades.Count; i++)
                            {
                                var t = state.RecentTrades[i];
                                if (t.Timestamp >= cutoff30s)
                                {
                                    if (t.IsBuyerMaker) sellerVol30s += t.Quantity;
                                    else buyerVol30s += t.Quantity;
                                }
                                if (t.Timestamp >= cutoff5s)
                                {
                                    if (t.IsBuyerMaker) sellerVol5s += t.Quantity;
                                    else buyerVol5s += t.Quantity;
                                }
                            }

                            decimal cvd30s = 0m;
                            if (buyerVol30s + sellerVol30s > 0m)
                            {
                                cvd30s = 100m * (buyerVol30s - sellerVol30s) / (buyerVol30s + sellerVol30s);
                            }
                            decimal cvd5s = 0m;
                            if (buyerVol5s + sellerVol5s > 0m)
                            {
                                cvd5s = 100m * (buyerVol5s - sellerVol5s) / (buyerVol5s + sellerVol5s);
                            }

                            state.CVD = Math.Round(cvd30s, 2);
                            state.CVDShort = Math.Round(cvd5s, 2);
                            state.CVDVelocity = state.CVDShort - state.CVD;

                            decimal totalVol = buyerVol30s + sellerVol30s;
                            state.VPIN = totalVol > 0m ? Math.Abs(buyerVol30s - sellerVol30s) / totalVol : 0m;
                        }

                        Apex.Domains.DecisionKernel.MicrostructureFilters.UpdateBtcEthSweeps(symbol, state.OBI, state.CVD);
                    }

                    if (bestBid > 0m && bestAsk > 0m)
                    {
                        decimal mid = (bestBid + bestAsk) / 2m;
                        Apex.Domains.DecisionKernel.VolatilityEngine.Instance.RecordPrice(symbol, mid);
                        Apex.Domains.DecisionKernel.PortfolioCorrelationEngine.Instance.UpdatePrice(symbol, mid);
                        Apex.Domains.DecisionKernel.MarketRegimeDetector.Instance.RecordPrice(symbol, mid);
                    }
                }
                else if (isTrade)
                {
                    string symbol = ExtractSymbolDirect(jsonText);
                    if (string.IsNullOrEmpty(symbol)) return;

                    SymbolState state;
                    lock (stateLock)
                    {
                        if (!Symbols.TryGetValue(symbol, out state)) return;
                    }

                    decimal qty = ParseFieldDecimal(jsonText, "q");
                    decimal price = ParseFieldDecimal(jsonText, "p");

                    bool isBuyerMaker = false;
                    int mIdx = jsonText.IndexOf("\"m\":");
                    if (mIdx > 0)
                    {
                        int start = mIdx + 4;
                        while (start < jsonText.Length && (jsonText[start] == ' ' || jsonText[start] == '\t')) start++;
                        if (start + 4 <= jsonText.Length && jsonText[start] == 't' && jsonText[start + 1] == 'r' && jsonText[start + 2] == 'u' && jsonText[start + 3] == 'e') isBuyerMaker = true;
                    }

                    var trade = new TradeEvent
                    {
                        Timestamp = DateTime.UtcNow,
                        Quantity = qty,
                        Price = price,
                        IsBuyerMaker = isBuyerMaker
                    };

                    lock (state.Lock)
                    {
                        state.LastTradeUtc = DateTime.UtcNow;
                        state.RecentTrades.Add(trade);

                        // Prune trades older than 1 minute (Zero-GC)
                        var cutoff = DateTime.UtcNow.AddMinutes(-1);
                        for (int i = state.RecentTrades.Count - 1; i >= 0; i--)
                        {
                            if (state.RecentTrades[i].Timestamp < cutoff)
                            {
                                state.RecentTrades.RemoveAt(i);
                            }
                        }

                        decimal buyerVol30s = 0m;
                        decimal sellerVol30s = 0m;
                        decimal buyerVol5s = 0m;
                        decimal sellerVol5s = 0m;

                        DateTime utcNow = DateTime.UtcNow;
                        DateTime cutoff30s = utcNow.AddSeconds(-30);
                        DateTime cutoff5s = utcNow.AddSeconds(-5);

                        for (int i = 0; i < state.RecentTrades.Count; i++)
                        {
                            var t = state.RecentTrades[i];
                            if (t.Timestamp >= cutoff30s)
                            {
                                if (t.IsBuyerMaker) sellerVol30s += t.Quantity;
                                else buyerVol30s += t.Quantity;
                            }
                            if (t.Timestamp >= cutoff5s)
                            {
                                if (t.IsBuyerMaker) sellerVol5s += t.Quantity;
                                else buyerVol5s += t.Quantity;
                            }
                        }

                        decimal cvd30s = 0m;
                        if (buyerVol30s + sellerVol30s > 0m)
                        {
                            cvd30s = 100m * (buyerVol30s - sellerVol30s) / (buyerVol30s + sellerVol30s);
                        }

                        decimal cvd5s = 0m;
                        if (buyerVol5s + sellerVol5s > 0m)
                        {
                            cvd5s = 100m * (buyerVol5s - sellerVol5s) / (buyerVol5s + sellerVol5s);
                        }

                        state.CVD = Math.Round(cvd30s, 2);
                        state.CVDShort = Math.Round(cvd5s, 2);
                        state.CVDVelocity = state.CVDShort - state.CVD;

                        decimal totalVol = buyerVol30s + sellerVol30s;
                        state.VPIN = totalVol > 0m ? Math.Abs(buyerVol30s - sellerVol30s) / totalVol : 0m;

                        Apex.Domains.DecisionKernel.MicrostructureFilters.UpdateBtcEthSweeps(symbol, state.OBI, state.CVD);
                    }
                }
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(GetLivePath("ws_errors.log"), "[" + DateTime.UtcNow.ToString("o") + "] ParseStreamMessage error: " + ex.ToString() + Environment.NewLine);
                }
                catch { }
            }
        }

        public decimal GetVolumeAhead(string symbol, string side, decimal targetPrice)
        {
            if (string.IsNullOrEmpty(symbol)) return 0m;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state)) return 0m;
            }

            decimal vol = 0m;
            string uSide = side.ToUpperInvariant();
            lock (state.Lock)
            {
                if (uSide == "BUY" || uSide == "LONG")
                {
                    for (int i = 0; i < 20; i++)
                    {
                        if (state.BidPrices[i] > targetPrice)
                        {
                            vol += state.BidQtys[i];
                        }
                    }
                }
                else if (uSide == "SELL" || uSide == "SHORT")
                {
                    for (int i = 0; i < 20; i++)
                    {
                        if (state.AskPrices[i] > 0m && state.AskPrices[i] < targetPrice)
                        {
                            vol += state.AskQtys[i];
                        }
                    }
                }
            }
            return vol;
        }

        public void SetMockBookLevels(string symbol, decimal[] bids, decimal[] bidQtys, decimal[] asks, decimal[] askQtys)
        {
            if (string.IsNullOrEmpty(symbol)) return;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state))
                {
                    state = new SymbolState(symbol);
                    Symbols[symbol] = state;
                }
            }

            lock (state.Lock)
            {
                for (int i = 0; i < 5; i++)
                {
                    state.BidPrices[i] = (bids != null && bids.Length > i) ? bids[i] : 0m;
                    state.BidQtys[i] = (bidQtys != null && bidQtys.Length > i) ? bidQtys[i] : 0m;
                    state.AskPrices[i] = (asks != null && asks.Length > i) ? asks[i] : 0m;
                    state.AskQtys[i] = (askQtys != null && askQtys.Length > i) ? askQtys[i] : 0m;
                }
                if (bids != null && bids.Length > 0) state.BestBid = bids[0];
                if (asks != null && asks.Length > 0) state.BestAsk = asks[0];
            }
        }
        public decimal GetRollingQueueDepth(string symbol, decimal price)
        {
            if (string.IsNullOrEmpty(symbol)) return 0m;
            SymbolState state;
            lock (stateLock)
            {
                if (!Symbols.TryGetValue(symbol, out state)) return 0m;
            }

            lock (state.Lock)
            {
                for (int i = 0; i < 20; i++)
                {
                    if (state.BidPrices[i] == price)
                    {
                        return state.BidQtys[i];
                    }
                }
                for (int i = 0; i < 20; i++)
                {
                    if (state.AskPrices[i] == price)
                    {
                        return state.AskQtys[i];
                    }
                }
            }
            return 0m;
        }

        public bool IsMirrored(string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return false;
            lock (stateLock)
            {
                return Symbols.ContainsKey(symbol);
            }
        }

        private class SymbolState
        {
            public readonly string Symbol;
            public readonly object Lock = new object();
            public decimal BestBid;
            public decimal BestAsk;
            public decimal BidQty;
            public decimal AskQty;
            public decimal OBI;
            public decimal CVD;
            public decimal CVDShort;
            public decimal CVDVelocity;
            public readonly List<TradeEvent> RecentTrades = new List<TradeEvent>();
            public readonly List<TradeEvent> RecentLiquidations = new List<TradeEvent>();
            public readonly decimal[] BidPrices = new decimal[20];
            public readonly decimal[] BidQtys = new decimal[20];
            public readonly decimal[] AskPrices = new decimal[20];
            public readonly decimal[] AskQtys = new decimal[20];

            public readonly decimal[] PrevBidPrices = new decimal[20];
            public readonly decimal[] PrevBidQtys = new decimal[20];
            public readonly decimal[] PrevAskPrices = new decimal[20];
            public readonly decimal[] PrevAskQtys = new decimal[20];
            public DateTime LastTradeUtc = DateTime.UtcNow;

            public decimal VPIN;
            public decimal DepthDecay;
            public decimal TickSize = 0.0001m;

            public SymbolState(string symbol)
            {
                this.Symbol = symbol;
            }
        }

        private struct TradeEvent
        {
            public DateTime Timestamp;
            public decimal Quantity;
            public decimal Price;
            public bool IsBuyerMaker;
        }
    }
}
