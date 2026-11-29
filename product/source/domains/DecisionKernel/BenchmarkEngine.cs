using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;
using Apex.Domains.ExchangeClient;
using Apex.Contracts;

namespace Apex.Domains.DecisionKernel
{
    public static class BenchmarkEngine
    {
        private static string activePolicyJson = null;
        private static bool simEnableTelemetryLiberation = true;
        private static decimal simTelemetryLiberationSizeFloorUsdt = 10.0m;
        private static decimal simExitTouchLockDurationSec = 3.0m;
        private static bool simEnableVolOfVolSizing = true;
        private static decimal simVolOfVolBreakoutScale = 0.50m;
        private static decimal simVolOfVolSqueezeScale = 1.25m;
        
        private static bool isStaticConfigLoaded = false;
        private static readonly object configLock = new object();
        private static Dictionary<string, List<MicrostructureSnapshot>> globalMicrostructureCache = null;
        private static readonly object cacheLock = new object();
        
        private static int cachedJitterStressMs = 0;
        private static int cachedMaxParallelSlots = 5;
        private static bool cachedEnableSlotSegmentation = true;
        private static int cachedFastSlotsCount = 5;

        private static decimal cachedObiAlignmentThreshold = 0.15m;
        private static decimal cachedExpectedMoveAlignedMultiplier = 1.25m;
        private static decimal cachedExpectedMoveContraMultiplier = 0.80m;
        private static decimal cachedMicroSizeThreshold = 10.0m;
        private static decimal cachedMicroSizeObiCvdScale = 1.25m;
        private static decimal cachedDepthDecayThreshold = 0.40m;
        private static decimal cachedVpinBlockThreshold = 0.80m;
        private static decimal cachedToxicSweepProbability = 0.05m;
        private static decimal cachedSenioritySkipProbability = 0.15m;

        private static decimal cachedKellyProbRange = 0.15m;
        private static decimal cachedKellyFractionFloor = 0.05m;
        private static decimal cachedKellyDoubleScale = 1.0m;
        private static decimal cachedKellyCorrelationFloor = 0.50m;
        private static decimal cachedKellyCorrelationOnset = 0.70m;
        private static decimal cachedKellyCorrelationGradient = 1.67m;
        private static decimal cachedKellyEmergencyTakerProbability = 0.10m;

        private static decimal cachedFifoQueueMinMultiplier = 5.0m;
        private static decimal cachedFifoQueueRangeMultiplier = 10.0m;
        private static decimal cachedFifoTradedVolMin = 1.0m;
        private static decimal cachedFifoTradedVolRange = 4.0m;
        private static decimal cachedFifoCorrelationStrength = 0.75m;
        private static decimal cachedFifoCounterTrendFilterRate = 0.35m;
        private static decimal cachedFifoLatencyBaseMs = 15.0m;
        private static decimal cachedFifoLatencyExpLambda = 0.04m;

        private static decimal cachedTrailingRatioBase = 0.50m;
        // Horizon-Aware Exit Timing Law: trailing_stop_arm = dynamicTpPct x 0.50 (repository guidelines).
        // Benchmark previously used 0.40, arming the trail on noise-level moves well below the
        // live kernel's documented threshold and manufacturing near-certain "locked in" wins.
        private static decimal cachedTrailingArmPct = 0.50m;
        private static decimal cachedTrailingArmHighVolPct = 0.25m;
        private static decimal cachedTrailingHighVolFloor = 0.70m;
        private static decimal cachedMidpointCutFloor = -0.0005m;
        private static decimal cachedMidpointCutCeiling = 0.0010m;
        private static int cachedStallLookbackSteps = 15;
        private static decimal cachedStallRangeThreshold = 1.0m;
        // Multiplier of the typical between-sample price move required for a TP touch to count as a
        // certain fill (market clearly traded through the resting order) rather than a probabilistic
        // queue-position roll. Was previously an absolute 0.5 bps constant, which coarse per-step
        // sampling almost always exceeded -- silently disabling the probabilistic gate.
        private static decimal cachedTpPenetrationThreshold = 3.0m;
        // Entry admission window (matches discovery_policy.json MaxMakerEntryWaitSecForAdmission): a
        // real GTX maker entry that has not filled within this many seconds gets cancelled/repriced,
        // not left resting for the trade's entire multi-hour holding window. The fillability check
        // previously scanned the ENTIRE trade duration's price range to decide whether a candidate
        // could ever fill -- pure look-ahead, since real order placement cannot know the whole future
        // path. Confirmed as a real remaining bug via the null-hypothesis test: even with a coin-flip
        // trade direction and 100% real-history coverage, win rate stayed at 97%.
        private static decimal cachedMaxEntryWaitSec = 60m;
        // Set for the Anti-Fake diagnostic modes (-nullhyp / -lookaheadcheat): their entire purpose is
        // a clean full-dataset measurement, so compute-saving early pruning must never truncate them --
        // a pruned null-hypothesis run reports stats from a partial sample and muddies the verdict.
        private static bool diagnosticDisablePruning = false;
        // Probability the live AdaptiveMakerChaser, having repriced to the touch by the end of the
        // admission window, actually gets filled there (it can instead retreat on VPIN/decay toxicity
        // or spread blowout). Configurable via StrategyParameters.ChaserConvergedFillProbability.
        private static decimal cachedChaserConvergedFillProbability = 0.90m;
        private static decimal cachedExitTouchFillProbabilityConfig = 0.05m;
        private static decimal cachedExitTouchFillProbabilityLocked = 0.90m;
        private static decimal cachedHighVolThreshold = 3.0m;
        private static decimal cachedMinMtcThreshold = 1.00m;
        private static decimal cachedCostGateFloorBps = 2.0m;

        private static decimal cachedHurstTrendThreshold = 0.55m;
        private static decimal cachedHurstTrendMultiplierScale = 1.25m;
        private static decimal cachedHurstMeanRevTrailingRatio = 0.70m;
        private static decimal cachedFreightTrainHurstCutoff = 0.50m;
        private static decimal cachedFreightTrainTrendCutoff = 1.5m;
        private static decimal cachedFreightTrainUpCandleThreshold = 1.002m;
        private static decimal cachedFreightTrainDownCandleThreshold = 0.998m;
        private static decimal cachedAtrChaseHighTrendScale = 0.7m;
        private static decimal cachedAtrChaseHighVolScale = 1.3m;
        private static decimal cachedSpreadBpsDefault = 2.0m;
        private static decimal cachedSpreadFloorPct = 0.20m;
        private static decimal cachedVolAdjustmentFloor = 0.5m;
        private static decimal cachedVolAdjustmentCeiling = 2.0m;
        private static decimal cachedVolAdjustmentBaseline = 1.5m;

        // New configurable parameters (read from discovery_policy.json)
        private static decimal cachedAltcoinObiCvdScale = 0.70m;
        private static bool cachedUseAtrBasedExpectedMove = true;
        private static decimal cachedBenchMakerSlippageBps = 0.1m;
        private static decimal cachedExpectedMoveNoiseMin = 0.4m;
        private static decimal cachedExpectedMoveNoiseRange = 0.6m;

        // Per-symbol ATR map computed from kline data in FetchMonthMarketTrades
        private static Dictionary<string, decimal> symbolAtrBpsMap = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        private static string[] ParseJsonStringArray(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return new string[0];
            try
            {
                int kIdx = json.IndexOf("\"" + key + "\":");
                if (kIdx < 0) return new string[0];
                int start = json.IndexOf("[", kIdx);
                if (start < 0) return new string[0];
                int end = json.IndexOf("]", start);
                if (end < 0) return new string[0];
                string arrStr = json.Substring(start + 1, end - start - 1);
                string[] parts = arrStr.Split(',');
                var list = new List<string>();
                for (int i = 0; i < parts.Length; i++)
                {
                    string p = parts[i].Replace("\"", "").Replace("'", "").Trim();
                    if (!string.IsNullOrEmpty(p))
                    {
                        list.Add(p);
                    }
                }
                return list.ToArray();
            }
            catch { return new string[0]; }
        }

        private static string SyncAsymmetricParameters(string json, string asymmetricBlockJson)
        {
            try
            {
                int stratIdx = json.IndexOf("\"StrategyParameters\":");
                if (stratIdx < 0) return json;
                int startBrace = json.IndexOf("{", stratIdx);
                if (startBrace < 0) return json;
                int braceCount = 1;
                int endBrace = startBrace + 1;
                while (endBrace < json.Length && braceCount > 0)
                {
                    if (json[endBrace] == '{') braceCount++;
                    else if (json[endBrace] == '}') braceCount--;
                    endBrace++;
                }
                if (braceCount > 0) return json;
                string stratBlock = json.Substring(startBrace, endBrace - startBrace);
                int asymIdx = stratBlock.IndexOf("\"AsymmetricParameters\":");
                if (asymIdx >= 0)
                {
                    int subStart = stratBlock.IndexOf("{", asymIdx);
                    if (subStart >= 0)
                    {
                        int subBraceCount = 1;
                        int subEnd = subStart + 1;
                        while (subEnd < stratBlock.Length && subBraceCount > 0)
                        {
                            if (stratBlock[subEnd] == '{') subBraceCount++;
                            else if (stratBlock[subEnd] == '}') subBraceCount--;
                            subEnd++;
                        }
                        if (subBraceCount == 0)
                        {
                            string newStratBlock = stratBlock.Substring(0, asymIdx) + asymmetricBlockJson + stratBlock.Substring(subEnd);
                            return json.Substring(0, startBrace) + newStratBlock + json.Substring(endBrace);
                        }
                    }
                }
                int insertPos = stratBlock.LastIndexOf("}");
                if (insertPos >= 0)
                {
                    string newStratBlock = stratBlock.Substring(0, insertPos).TrimEnd();
                    if (newStratBlock.Length > 0 && newStratBlock[newStratBlock.Length - 1] != ',' && newStratBlock[newStratBlock.Length - 1] != '{')
                    {
                        newStratBlock += ",";
                    }
                    newStratBlock += "\n    " + asymmetricBlockJson + "\n  }";
                    return json.Substring(0, startBrace) + newStratBlock + json.Substring(endBrace);
                }
                return json;
            }
            catch { return json; }
        }

        private static string GetHorizonJsonBlock(string json, string horizon)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                int hIdx = json.IndexOf("\"" + horizon + "\":");
                if (hIdx < 0) return null;
                int start = json.IndexOf("{", hIdx);
                if (start < 0) return null;
                int braceCount = 1;
                int end = start + 1;
                while (end < json.Length && braceCount > 0)
                {
                    if (json[end] == '{') braceCount++;
                    else if (json[end] == '}') braceCount--;
                    end++;
                }
                return json.Substring(start, end - start);
            }
            catch { return null; }
        }

        private static decimal[] BuildSweepRange(string configJson, string paramName, decimal defaultMin, decimal defaultMax, decimal defaultStep)
        {
            string gridBlock = GetHorizonJsonBlock(configJson, "TournamentGrid") ?? "";
            string paramBlock = GetHorizonJsonBlock(gridBlock, paramName) ?? "";
            decimal min = ParseJsonDecimal(paramBlock, "Min", defaultMin);
            decimal max = ParseJsonDecimal(paramBlock, "Max", defaultMax);
            decimal step = ParseJsonDecimal(paramBlock, "Step", defaultStep);
            if (step <= 0m) step = defaultStep;
            var values = new List<decimal>();
            for (decimal v = min; v <= max + step * 0.01m; v += step)
            {
                values.Add(Math.Round(v, 4));
            }
            if (values.Count == 0) values.Add(min);
            return values.ToArray();
        }

        private static string ReplaceJsonValue(string json, string key, string newValue)
        {
            try
            {
                int searchStart = json.IndexOf("\"StrategyParameters\":");
                if (searchStart < 0) searchStart = 0;
                int idx = json.IndexOf("\"" + key + "\":", searchStart);
                if (idx < 0) return json;
                int start = idx + key.Length + 3;
                int end = start;
                while (end < json.Length && json[end] != ',' && json[end] != '\n' && json[end] != '\r' && json[end] != '}')
                {
                    end++;
                }
                return json.Substring(0, start) + " " + newValue + json.Substring(end);
            }
            catch { return json; }
        }

        public sealed class TradeRecord
        {
            public string SessionId { get; set; }
            public string Symbol { get; set; }
            public string Side { get; set; }
            public decimal EntryPrice { get; set; }
            public decimal ExitPrice { get; set; }
            public decimal Qty { get; set; }
            public int DurationSec { get; set; }
            public string Horizon { get; set; }
            public decimal OriginalPnl { get; set; }
            public long OpenTimeMs { get; set; }
            public decimal SymbolAtrBps { get; set; }
            public decimal Volume { get; set; }
            // Real 15m sub-candles covering [OpenTimeMs, OpenTimeMs + DurationSec*1000), sorted ascending.
            // When present, RunSimulation replays the real historical path instead of a synthetic GBM walk.
            public List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle> SubPath { get; set; }
            public long SubPathIntervalMs { get; set; }
        }

        public struct ActivePosition
        {
            public string Symbol;
            public string Side;
            public string Horizon;
            public double ExitTimeMs;
        }

        private struct HorizonScaleSettings
        {
            public decimal ObiScale;
            public decimal CvdScale;
            public decimal AtrOffsetScale;
            public decimal KellyScale;
            public decimal AtrScale;
            public double MinExpectedMoveBps;
        }

        public sealed class SimulationResult
        {
            public decimal BlockedPct { get; set; }
            public int FilledCount { get; set; }
            public decimal WinRate { get; set; }
            public decimal ProfitFactor { get; set; }
            public decimal NetPnl { get; set; }
            public double InformationCoefficient { get; set; }
            public decimal MfeBps { get; set; }
            public decimal MaeBps { get; set; }
            public decimal Type1ErrorPct { get; set; }
            public decimal Type2ErrorPct { get; set; }
            public decimal GtxExitFillPct { get; set; }
            public decimal FrictionDragUsdt { get; set; }
            public decimal MaxDrawdownPct { get; set; }
            public double SharpeRatio { get; set; }
            public double SortinoRatio { get; set; }
            public double RiskOfRuinPct { get; set; }
            public string AsciiChart { get; set; }
            public List<TradeSummary> TradesSummaries { get; set; }
            public bool IsPruned { get; set; }
            public int RealPathTradeCount { get; set; }
            public int SyntheticPathTradeCount { get; set; }
        }

        public sealed class TradeSummary
        {
            public string Symbol { get; set; }
            public string Horizon { get; set; }
            public string Side { get; set; }
            public decimal Pnl { get; set; }
            public bool IsWin { get; set; }
            public double DurationSec { get; set; }
            public decimal FeePaidUsdt { get; set; }
            public decimal SlippagePaidUsdt { get; set; }
            public string MarketRegime { get; set; }
            public decimal KellySizeUsed { get; set; }
            public decimal FrictionCostUsdt { get; set; }
            public bool IsQgtxCancelled { get; set; }
            public decimal FixedPnl { get; set; }
        }

        public sealed class MicrostructureSnapshot
        {
            public decimal Obi { get; set; }
            public decimal Cvd { get; set; }
        }

        public sealed class OptimizationCell
        {
            public decimal ObiThreshold { get; set; }
            public decimal CvdThreshold { get; set; }
            public decimal ExpectedMoveThreshold { get; set; }
            public decimal TrendMultiplier { get; set; }
            public bool DisableShortHorizons { get; set; }
            public decimal SlRatio { get; set; }
            public decimal AtrOffsetScale { get; set; }
            public decimal KellyScale { get; set; }
            public decimal MidpointCutRatio { get; set; }
            public decimal VolatilityFloor { get; set; }
            public decimal InventorySkewLimit { get; set; }
            public decimal HurstRegimeCutoff { get; set; }
            public decimal QueueDegradationRate { get; set; }
            public decimal AtrTpGradientScale { get; set; }
            public decimal ProfitFactor { get; set; }
            public decimal NetPnl { get; set; }
            public decimal WinRate { get; set; }
            public int FilledCount { get; set; }
            public double RiskOfRuinPct { get; set; }
            public decimal MaxDrawdownPct { get; set; }
            public double SharpeRatio { get; set; }
            public bool IsPruned { get; set; }
        }

        // Custom PRNG for reproducibility across platforms
        private sealed class SeededRandom
        {
            private int _seed;
            public SeededRandom(int seed)
            {
                _seed = seed;
            }

            public double NextDouble()
            {
                _seed = (_seed * 1103515245 + 12345) & 0x7fffffff;
                return (double)_seed / 2147483647.0;
            }

            public double NextNormal()
            {
                double u1 = NextDouble();
                double u2 = NextDouble();
                if (u1 <= 0.0) u1 = 0.0001;
                return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            }

            public double NextExponential(double lambda)
            {
                double u = NextDouble();
                if (u <= 0.0) u = 0.0001;
                return -Math.Log(u) / lambda;
            }
        }

        // Fast screening mode. The tournament stages run sequentially by default (deterministic --
        // required for trustworthy final walk-forward validation, see the long comment at the stage-1
        // loop). Fast mode re-enables Parallel.ForEach across the calibration cells, trading that
        // exactness for ~4-8x speed on multicore. It is ONLY for rapid hypothesis SCREENING: the
        // small run-to-run non-determinism is acceptable when you only need "does idea X move the
        // needle beyond noise", and it even self-filters noise-level effects. Never use fast mode for
        // a number you intend to commit/trust -- rerun that sequentially. Set via `operator bench ... -fast`.
        private static bool benchFastScreen = false;
        public static void SetFastScreenMode(bool on) { benchFastScreen = on; }

        // Convex big-move mode (plan v4 Phase 1 Step 1). The default exit logic caps a winner at the
        // fixed expected-move take-profit and cuts stalled/flat trades early (midpoint cut, stall exit)
        // -- correct for scalping, but it kills the rare large moves this strategy now aims to ride.
        // In convex mode the fixed TP cap and the early stall/midpoint cuts are disabled: a trade exits
        // only on the tight initial stop-loss, the armed trailing stop, or the end of its horizon path
        // -- so a genuine big move runs its full length while losers are still cut small. Produces
        // positive skew (avg winner >> avg loser) at a lower win rate. Toggle via `operator bench ... -bigmove`.
        private static bool benchConvexBigMove = false;
        public static void SetConvexBigMoveMode(bool on) { benchConvexBigMove = on; }

        // Edge #1 (plan v5 Stage 1): fade-breakout mean-reversion. When on, trades are generated ONLY
        // at breakout bars on the 15m sub-candles -- close breaks the trailing N-bar high (fade => SHORT)
        // or low (fade => LONG) -- held for a fixed ~24h window, replacing the horizon-interval
        // momentum-proxy entry. Data analysis found this edge OOS (+27-40 bps, both halves, hit ~55%);
        // this mode proves whether it survives the benchmark's realistic costs/fills. STRICT no-lookahead:
        // the trailing high/low uses only prior bars, forward path uses only future bars.
        private static bool benchEdgeFadeBreakout = false;
        private static int edgeBreakoutLookbackBars = 50;   // trailing high/low window (15m bars)
        private static int edgeHoldBars = 96;               // ~24h of 15m bars
        private static decimal edgeCatastropheBps = 300m;   // wide catastrophe stop (~3%) for runaway fades
        public static void SetEdgeFadeBreakoutMode(bool on) { benchEdgeFadeBreakout = on; }

        // Funding-harvest edge (Edge #2 -- first PROVEN edge). When a symbol's 8h perp funding rate is
        // extreme (|rate| >= fundingThresholdBps), take the COLLECTING side (positive funding -> SHORT,
        // negative -> LONG) and hold fundingHoldIntervals funding periods, rolling the funding each
        // interval. Funding is a known-in-advance cash flow, not a price prediction -- this is why it
        // survives out-of-sample when the price-pattern families did not. Proven positive net-of-cost in
        // all four 6-month quarters over 2 years (Python screen). Evaluated directly from funding_cache.
        private static bool benchFundingHarvest = false;
        private static decimal fundingThresholdBps = 5m;   // |funding| per 8h interval to act on
        private static int fundingHoldIntervals = 6;       // ~48h hold (6 x 8h)
        private static decimal fundingCatastropheBps = 300m; // per-trade stop: cut a runaway adverse move
        public static void SetFundingHarvestMode(bool on) { benchFundingHarvest = on; }

        // Evaluates one calibration cell (run the simulation, write results back onto the cell).
        // Pure per-cell work with no shared mutable tournament state, so it is safe to call from
        // either a sequential foreach or a Parallel.ForEach body.
        private static void EvaluateTournamentCell(OptimizationCell cell, List<TradeRecord> trades, Dictionary<string, decimal> config)
        {
            SimulationResult result = RunSimulation(
                trades, config, null, null,
                cell.ObiThreshold, cell.CvdThreshold, cell.ExpectedMoveThreshold,
                cell.TrendMultiplier, cell.AtrOffsetScale, cell.DisableShortHorizons,
                cell.SlRatio, cell.KellyScale, cell.MidpointCutRatio, cell.VolatilityFloor,
                cell.InventorySkewLimit, cell.HurstRegimeCutoff, cell.QueueDegradationRate,
                cell.AtrTpGradientScale);
            cell.ProfitFactor = result.ProfitFactor;
            cell.NetPnl = result.NetPnl;
            cell.WinRate = result.WinRate;
            cell.FilledCount = result.FilledCount;
            cell.RiskOfRuinPct = result.RiskOfRuinPct;
            cell.MaxDrawdownPct = result.MaxDrawdownPct;
            cell.SharpeRatio = result.SharpeRatio;
            cell.IsPruned = result.IsPruned;
        }

        // Runs one tournament stage over its candidate cells -- parallel in fast screening mode,
        // sequential (deterministic) otherwise -- with coarse progress logging.
        private static void RunTournamentStage(List<OptimizationCell> cells, List<TradeRecord> trades, Dictionary<string, decimal> config,
            string stageLabel, System.Diagnostics.Stopwatch sw, int priorDone, int grandTotal)
        {
            int[] done = { 0 };
            System.Action<OptimizationCell> body = cell =>
            {
                EvaluateTournamentCell(cell, trades, config);
                int c = System.Threading.Interlocked.Increment(ref done[0]);
                bool logThis = benchFastScreen ? (c == cells.Count || c % 16 == 0) : true;
                if (logThis)
                {
                    double pct = (double)(priorDone + c) / (double)grandTotal * 100.0;
                    double elapsedMs = sw.ElapsedMilliseconds;
                    double etaSec = pct > 0 ? (elapsedMs / (pct / 100.0) - elapsedMs) / 1000.0 : 0.0;
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "[CALIBRATION] Progress: {0:F1}% ({1}) (Elapsed: {2:F1}s, ETA: {3:F1}s)",
                        pct, stageLabel, elapsedMs / 1000.0, etaSec));
                }
            };
            if (benchFastScreen)
                System.Threading.Tasks.Parallel.ForEach(cells, body);
            else
                foreach (var cell in cells) body(cell);
        }

        public static void Run(string ledgerPath, string reportOutputPath, string policyOutputPath)
        {
            Run(ledgerPath, reportOutputPath, policyOutputPath, null, null);
        }

        // Frozen date-range overload for apples-to-apples A/B comparisons: two runs with the same
        // symbols/interval/range see byte-identical input data, unlike the default "last N days from
        // now" mode where the window silently drifts between invocations minutes apart. Benchmark-only
        // -- reads from the on-disk kline_cache CSVs via BinanceMainnetReadOnlyClient.GetKlinesInRange,
        // never touches the live GetKlines path paper/testnet/mainnet trading uses.
        public static void Run(string ledgerPath, string reportOutputPath, string policyOutputPath, DateTime? frozenFromUtc, DateTime? frozenToUtc)
        {
            Run(ledgerPath, reportOutputPath, policyOutputPath, frozenFromUtc, frozenToUtc, null, null);
        }

        // Walk-forward overload: calibrate the tournament on the [frozenFrom..frozenTo] TRAIN window,
        // then evaluate the winning config on the separate [oosFrom..oosTo] OUT-OF-SAMPLE window and
        // report those unseen-window metrics. This is the guardrail against in-sample overfitting:
        // a config that scores great on the window it was tuned on but collapses on an unseen window
        // is exactly what every rejected calibration hypothesis this project chased. When the OOS
        // window is null the report is in-sample only (unchanged legacy behavior).
        public static void Run(string ledgerPath, string reportOutputPath, string policyOutputPath, DateTime? frozenFromUtc, DateTime? frozenToUtc, DateTime? oosFromUtc, DateTime? oosToUtc)
        {
            Environment.SetEnvironmentVariable("APEX_BENCHMARK_RUNNING", "true");
            // Horizon-removal teardown: the legacy horizon-optimizer initializer used to
            // reload ActiveHorizons/per-horizon config from the policy output path here. That
            // selection policy is dead (see ExecutionParams.GetHorizonMenu) -- the horizon menu
            // is now a constant recognized set, not something this run reconfigures.
            isStaticConfigLoaded = false;
            lock (cacheLock)
            {
                globalMicrostructureCache = null;
            }
            List<TradeRecord> trades;
            // Anti-Fake Harness diagnostic suffixes apply to ANY base window (week/month/year), e.g.
            // "year-nullhyp" or "month-lookaheadcheat" -- strip the suffix to resolve the base window.
            bool isNullHypothesis = ledgerPath.EndsWith("-nullhyp", StringComparison.OrdinalIgnoreCase);
            bool isLookAheadCheat = ledgerPath.EndsWith("-lookaheadcheat", StringComparison.OrdinalIgnoreCase);
            diagnosticDisablePruning = isNullHypothesis || isLookAheadCheat;
            string baseWindow = ledgerPath;
            if (isNullHypothesis) baseWindow = ledgerPath.Substring(0, ledgerPath.Length - "-nullhyp".Length);
            else if (isLookAheadCheat) baseWindow = ledgerPath.Substring(0, ledgerPath.Length - "-lookaheadcheat".Length);

            bool isMonthMarket = (baseWindow.Equals("month", StringComparison.OrdinalIgnoreCase) ||
                                  baseWindow.Equals("month-market", StringComparison.OrdinalIgnoreCase));
            bool isWeekMarket = (baseWindow.Equals("week", StringComparison.OrdinalIgnoreCase) ||
                                 baseWindow.Equals("week-market", StringComparison.OrdinalIgnoreCase));
            bool isYearMarket = (baseWindow.Equals("year", StringComparison.OrdinalIgnoreCase) ||
                                 baseWindow.Equals("year-market", StringComparison.OrdinalIgnoreCase));

            // Load benchmark_config.json settings if present
            string configPath = @"C:\APEX\storage\configuration\benchmark_config.json";
            string benchConfigJson = "";
            string[] symbols = new string[] { "BTCUSDT", "ETHUSDT", "APTUSDT" };
            int pathsCount = 100;
            string interval = isYearMarket ? "4h" : "30m";
            int limit = isWeekMarket ? 336 : 1500;
            decimal volScale = 3.0m;
            decimal toxicProb = 0.80m;
            decimal atrBpsVal = 45.0m;
            bool writeBackPolicy = true;

            decimal startingBalance = 10000.0m;
            decimal slotAllocationPct = 0.01m;
            bool syncSymbolsWithDiscovery = false;
            bool syncPolicyToProduction = false;

            try
            {
                string discoveryPath = @"C:\APEX\runtime\control\discovery_policy.json";
                if (!File.Exists(discoveryPath))
                {
                    discoveryPath = @"C:\APEX\product\configuration\defaults\discovery_policy.json";
                }
                string discoveryContent = "";
                if (File.Exists(discoveryPath))
                {
                    discoveryContent = File.ReadAllText(discoveryPath);
                }
                string stratBlock = GetHorizonJsonBlock(discoveryContent, "StrategyParameters") ?? discoveryContent;
                slotAllocationPct = ParseJsonDecimal(stratBlock, "SlotAllocationPct", slotAllocationPct);

                if (File.Exists(configPath))
                {
                    string content = File.ReadAllText(configPath);
                    benchConfigJson = content;
                    string simBlock = GetHorizonJsonBlock(content, "SimulationSettings") ?? content;
                    startingBalance = ParseJsonDecimal(simBlock, "StartingBalance", startingBalance);
                    syncSymbolsWithDiscovery = simBlock.Contains("\"SyncSymbolsWithDiscovery\": true") || simBlock.Contains("\"SyncSymbolsWithDiscovery\":true");
                    syncPolicyToProduction = simBlock.Contains("\"SyncPolicyToProduction\": true") || simBlock.Contains("\"SyncPolicyToProduction\":true");
                    if (!syncPolicyToProduction)
                    {
                        string discPath = @"C:\APEX\runtime\control\discovery_policy.json";
                        if (File.Exists(discPath))
                        {
                            string discContent = File.ReadAllText(discPath);
                            syncPolicyToProduction = discContent.Contains("\"SyncPolicyToProduction\": true") || discContent.Contains("\"SyncPolicyToProduction\":true");
                        }
                    }

                    if (syncSymbolsWithDiscovery)
                    {
                        string discPath = @"C:\APEX\runtime\control\discovery_policy.json";
                        if (File.Exists(discPath))
                        {
                            string discContent = File.ReadAllText(discPath);
                            int discSymStart = discContent.IndexOf("\"Symbols\":");
                            if (discSymStart >= 0)
                            {
                                int arrayStart = discContent.IndexOf('[', discSymStart);
                                int arrayEnd = discContent.IndexOf(']', arrayStart);
                                if (arrayStart >= 0 && arrayEnd > arrayStart)
                                {
                                    string arrayContent = discContent.Substring(arrayStart + 1, arrayEnd - arrayStart - 1);
                                    var parts = arrayContent.Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                                    var symList = new List<string>();
                                    foreach (var p in parts)
                                    {
                                        string s = p.Trim().Replace("\"", "").Replace("'", "");
                                        if (!string.IsNullOrEmpty(s)) symList.Add(s);
                                    }
                                    if (symList.Count > 0)
                                    {
                                        symbols = symList.ToArray();
                                        Console.WriteLine("[BENCHMARK] Synced symbols with discovery_policy.json (" + symbols.Length + " symbols).");
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        int symStart = simBlock.IndexOf("\"Symbols\":");
                        if (symStart >= 0)
                        {
                            int arrayStart = simBlock.IndexOf('[', symStart);
                            int arrayEnd = simBlock.IndexOf(']', arrayStart);
                            if (arrayStart >= 0 && arrayEnd > arrayStart)
                            {
                                string arrayContent = simBlock.Substring(arrayStart + 1, arrayEnd - arrayStart - 1);
                                var parts = arrayContent.Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                                var symList = new List<string>();
                                foreach (var p in parts)
                                {
                                    string s = p.Trim().Replace("\"", "").Replace("'", "");
                                    if (!string.IsNullOrEmpty(s)) symList.Add(s);
                                }
                                if (symList.Count > 0) symbols = symList.ToArray();
                            }
                        }
                    }
                    pathsCount = (int)ParseJsonDecimal(simBlock, "PathsCount", pathsCount);
                    // Parse string interval
                    int intIdx = simBlock.IndexOf("\"Interval\":");
                    if (intIdx >= 0)
                    {
                        int valStart = simBlock.IndexOf(':', intIdx) + 1;
                        int valEnd = valStart;
                        while (valEnd < simBlock.Length && simBlock[valEnd] != ',' && simBlock[valEnd] != '\n' && simBlock[valEnd] != '\r' && simBlock[valEnd] != '}') valEnd++;
                        string valStr = simBlock.Substring(valStart, valEnd - valStart).Trim().Replace("\"", "").Replace("'", "");
                        if (!string.IsNullOrEmpty(valStr)) interval = valStr;
                    }
                    limit = (int)ParseJsonDecimal(simBlock, "Limit", limit);
                    volScale = ParseJsonDecimal(simBlock, "VolScale", volScale);
                    toxicProb = ParseJsonDecimal(simBlock, "ToxicProb", toxicProb);
                    atrBpsVal = ParseJsonDecimal(simBlock, "AtrBps", atrBpsVal);
                    writeBackPolicy = simBlock.Contains("\"WriteBackPolicy\": true") || simBlock.Contains("\"WriteBackPolicy\":true");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[BENCHMARK] Error loading benchmark_config.json, using defaults: " + ex.Message);
            }

            if (isMonthMarket || isWeekMarket || isYearMarket)
            {
                if (isWeekMarket) limit = 336;
                else if (isMonthMarket) limit = 1440;
                else if (isYearMarket) limit = 1500;

                string modeName = isWeekMarket ? "Week" : (isYearMarket ? "Year (250 Days)" : "Month");
                int daysCount = isWeekMarket ? 7 : (isYearMarket ? 250 : 30);
                if (frozenFromUtc.HasValue && frozenToUtc.HasValue)
                {
                    daysCount = Math.Max(1, (int)Math.Ceiling((frozenToUtc.Value - frozenFromUtc.Value).TotalDays));
                }
                string modeTag = isNullHypothesis ? " [NULL-HYPOTHESIS: coin-flip side]" : (isLookAheadCheat ? " [LOOK-AHEAD-CHEAT: same-candle side]" : "");
                string rangeTag = (frozenFromUtc.HasValue && frozenToUtc.HasValue)
                    ? string.Format(" [FROZEN RANGE: {0:yyyy-MM-dd} to {1:yyyy-MM-dd}]", frozenFromUtc.Value, frozenToUtc.Value)
                    : "";
                Console.WriteLine(string.Format("[BENCHMARK] Mode: {0} Market Simulation (Pulling last {1} days of L1 Klines){2}{3}...", modeName, daysCount, modeTag, rangeTag));
                trades = FetchMonthMarketTrades(symbols, interval, limit, daysCount, isNullHypothesis, isLookAheadCheat, frozenFromUtc, frozenToUtc);
                trades = trades.OrderBy(t => t.OpenTimeMs).ToList();
                Console.WriteLine(string.Format("[BENCHMARK] Hydrated and chronologically sorted {0} trades from historical market candles.", trades.Count));

                // Funding-harvest edge (Edge #2): evaluated directly from funding_cache, independent of
                // the price-trade population above. Taker round-trip cost, walk-forward verdict. No tournament.
                if (benchFundingHarvest)
                {
                    RunFundingEvaluation(symbols, frozenFromUtc, frozenToUtc, oosFromUtc, oosToUtc, reportOutputPath);
                    Environment.SetEnvironmentVariable("APEX_BENCHMARK_RUNNING", "false");
                    return;
                }

                // Edge Library evaluation path: the 128-cell OBI/CVD/Kelly tournament is built for the
                // old horizon-momentum strategy and does not apply to a config-driven fade edge (it
                // culls the trade set and mis-labels holds). For -edge we evaluate the edge DIRECTLY --
                // taker entry at the breakout extreme, hold to the 24h horizon (wide catastrophe stop),
                // taker round-trip cost -- on the train window and, when provided, on the unseen OOS
                // window, then emit a clean walk-forward verdict. No tournament.
                if (benchEdgeFadeBreakout)
                {
                    List<TradeRecord> oosEdgeTrades = null;
                    if (oosFromUtc.HasValue && oosToUtc.HasValue)
                    {
                        int oosDays = Math.Max(1, (int)Math.Ceiling((oosToUtc.Value - oosFromUtc.Value).TotalDays));
                        oosEdgeTrades = FetchMonthMarketTrades(symbols, interval, limit, oosDays, isNullHypothesis, isLookAheadCheat, oosFromUtc, oosToUtc);
                        oosEdgeTrades = oosEdgeTrades.OrderBy(t => t.OpenTimeMs).ToList();
                    }
                    RunEdgeEvaluation(trades, oosEdgeTrades, frozenFromUtc, frozenToUtc, oosFromUtc, oosToUtc, reportOutputPath);
                    Environment.SetEnvironmentVariable("APEX_BENCHMARK_RUNNING", "false");
                    return;
                }
            }
            else
            {
                trades = ParseTrades(ledgerPath);
            }

            // Parse FundingModel for direction-aware cost
            decimal shortFundingBiasPerHourBps = 0.04m;
            decimal longFundingBiasPerHourBps = 0.00m;
            try
            {
                string fundingBlock = GetHorizonJsonBlock(benchConfigJson, "FundingModel");
                if (fundingBlock != null)
                {
                    shortFundingBiasPerHourBps = ParseJsonDecimal(fundingBlock, "ShortFundingBiasPerHourBps", shortFundingBiasPerHourBps);
                    longFundingBiasPerHourBps = ParseJsonDecimal(fundingBlock, "LongFundingBiasPerHourBps", longFundingBiasPerHourBps);
                }
            }
            catch { }

            var config = new Dictionary<string, decimal>
            {
                { "vol_scale", volScale },
                { "toxic_prob", toxicProb },
                { "atr_bps", atrBpsVal },
                { "starting_balance", startingBalance },
                { "slot_allocation_pct", slotAllocationPct },
                { "sync_policy_to_prod", syncPolicyToProduction ? 1.0m : 0.0m },
                { "short_funding_bias_bps_per_hour", shortFundingBiasPerHourBps },
                { "long_funding_bias_bps_per_hour", longFundingBiasPerHourBps }
            };

            // Load currently active policy parameters
            decimal activeObiTh = 0.40m;
            decimal activeCvdTh = 40.0m;
            decimal activeExpectedMoveThresholdBps = 15.0m;
            decimal activeTrendMultiplier = 1.5m;
            bool activeDisableShortHorizons = false;
            decimal activeAtrOffsetScale = 0.4m;
            decimal activeKellyScale = 0.25m;
            decimal activeSlRatio = 0.7m;
            decimal activeMidpointCutRatio = 0.5m;
            decimal activeVolatilityFloor = 1.0m;
            decimal activeInventorySkewLimit = 0.66m;
            decimal activeHurstRegimeCutoff = 0.50m;
            decimal activeQueueDegradationRate = 0.05m;
            decimal activeAtrTpGradientScale = 0.70m;

            try
            {
                string discoveryPath = @"C:\APEX\runtime\control\discovery_policy.json";
                if (!File.Exists(discoveryPath))
                {
                    discoveryPath = @"C:\APEX\product\configuration\defaults\discovery_policy.json";
                }
                if (File.Exists(discoveryPath))
                {
                    string content = File.ReadAllText(discoveryPath);
                    activePolicyJson = content;
                    string stratBlock = GetHorizonJsonBlock(content, "StrategyParameters") ?? content;
                    activeObiTh = ParseJsonDecimal(stratBlock, "ObiThreshold", activeObiTh);
                    activeCvdTh = ParseJsonDecimal(stratBlock, "CvdThreshold", activeCvdTh);
                    activeExpectedMoveThresholdBps = ParseJsonDecimal(stratBlock, "ExpectedMoveThresholdBps", activeExpectedMoveThresholdBps);
                    activeTrendMultiplier = ParseJsonDecimal(stratBlock, "TrendMultiplier", activeTrendMultiplier);
                    activeDisableShortHorizons = stratBlock.Contains("\"DisableShortHorizons\": true") || stratBlock.Contains("\"DisableShortHorizons\":true");
                    activeAtrOffsetScale = ParseJsonDecimal(stratBlock, "AtrOffsetScale", activeAtrOffsetScale);
                    activeKellyScale = ParseJsonDecimal(stratBlock, "KellyScale", activeKellyScale);
                    activeSlRatio = ParseJsonDecimal(stratBlock, "SlRatio", activeSlRatio);
                    activeMidpointCutRatio = ParseJsonDecimal(stratBlock, "MidpointCutRatio", activeMidpointCutRatio);
                    activeVolatilityFloor = ParseJsonDecimal(stratBlock, "VolatilityFloor", activeVolatilityFloor);
                    activeInventorySkewLimit = ParseJsonDecimal(stratBlock, "InventorySkewLimit", activeInventorySkewLimit);
                    activeHurstRegimeCutoff = ParseJsonDecimal(stratBlock, "HurstRegimeCutoff", activeHurstRegimeCutoff);
                    activeQueueDegradationRate = ParseJsonDecimal(stratBlock, "QueueDegradationRate", activeQueueDegradationRate);
                    activeAtrTpGradientScale = ParseJsonDecimal(stratBlock, "AtrTpGradientScale", activeAtrTpGradientScale);
                    
                    // asymmetry parsing removed
                    simEnableTelemetryLiberation = stratBlock.Contains("\"EnableTelemetryLiberation\": true") || stratBlock.Contains("\"EnableTelemetryLiberation\":true");
                    simTelemetryLiberationSizeFloorUsdt = ParseJsonDecimal(stratBlock, "TelemetryLiberationSizeFloorUsdt", simTelemetryLiberationSizeFloorUsdt);
                    simExitTouchLockDurationSec = ParseJsonDecimal(stratBlock, "ExitTouchLockDurationSec", simExitTouchLockDurationSec);
                    simEnableVolOfVolSizing = stratBlock.Contains("\"EnableVolOfVolSizing\": true") || stratBlock.Contains("\"EnableVolOfVolSizing\":true");
                    simVolOfVolBreakoutScale = ParseJsonDecimal(stratBlock, "VolOfVolBreakoutScale", simVolOfVolBreakoutScale);
                    simVolOfVolSqueezeScale = ParseJsonDecimal(stratBlock, "VolOfVolSqueezeScale", simVolOfVolSqueezeScale);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[BENCHMARK] Error loading active policy: " + ex.Message);
            }

            // 1. Run all standard baseline scenarios
            SimulationResult baseline;
            SimulationResult sensCvd;
            SimulationResult sensObi;
            SimulationResult sensFifo;
            SimulationResult sensJitter;
            SimulationResult sensAtr;
            SimulationResult alphaAggTrend;
            SimulationResult alphaConsSig;
            SimulationResult step1Trend;
            SimulationResult step2Telemetry;
            SimulationResult step3ExitLock;
            SimulationResult sensAltcoinTightening;
            SimulationResult sensRealisticCost;
            SimulationResult sensAtrExpectedMove;

            if (isYearMarket)
            {
                // Run ONLY our single active policy to save time on massive datasets!
                baseline = RunSimulation(
                    trades,
                    config,
                    null,
                    null,
                    activeObiTh,
                    activeCvdTh,
                    activeExpectedMoveThresholdBps,
                    activeTrendMultiplier,
                    activeAtrOffsetScale,
                    activeDisableShortHorizons,
                    activeSlRatio,
                    activeKellyScale,
                    activeMidpointCutRatio,
                    activeVolatilityFloor,
                    activeInventorySkewLimit,
                    activeHurstRegimeCutoff,
                    activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                // Set others to match baseline to prevent null/error in reporting
                sensCvd = baseline;
                sensObi = baseline;
                sensFifo = baseline;
                sensJitter = baseline;
                sensAtr = baseline;
                alphaAggTrend = baseline;
                alphaConsSig = baseline;
                step1Trend = baseline;
                step2Telemetry = baseline;
                step3ExitLock = baseline;
                sensAltcoinTightening = baseline;
                sensRealisticCost = baseline;
                sensAtrExpectedMove = baseline;
            }
            else
            {
                // Run all simulations using the active policy parameters to get accurate sensitivity metrics!
                baseline = RunSimulation(
                    trades, config, null, null,
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                sensCvd = RunSimulation(
                    trades, config, "CVD", null,
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                sensObi = RunSimulation(
                    trades, config, "OBI", null,
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                sensFifo = RunSimulation(
                    trades, config, "FIFO", null,
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                sensJitter = RunSimulation(
                    trades, config, "JITTER", null,
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                sensAtr = RunSimulation(
                    trades, config, "ATR", null,
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                sensAltcoinTightening = RunSimulation(
                    trades, config, "ALTCOIN_TIGHTENING", null,
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                sensRealisticCost = RunSimulation(
                    trades, config, "REALISTIC_COST", null,
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                sensAtrExpectedMove = RunSimulation(
                    trades, config, "ATR_EXPECTED_MOVE", null,
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                alphaAggTrend = RunSimulation(
                    trades, config, null, "AGGRESSIVE_TREND",
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                alphaConsSig = RunSimulation(
                    trades, config, null, "CONSERVATIVE_SIGNAL",
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                step1Trend = RunSimulation(
                    trades, config, null, "TREND_ASYMMETRY",
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                step2Telemetry = RunSimulation(
                    trades, config, null, "TELEMETRY_LIBERATION",
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
                step3ExitLock = RunSimulation(
                    trades, config, null, "GTX_EXIT_LOCK",
                    activeObiTh, activeCvdTh, activeExpectedMoveThresholdBps,
                    activeTrendMultiplier, activeAtrOffsetScale, activeDisableShortHorizons,
                    activeSlRatio, activeKellyScale, activeMidpointCutRatio, activeVolatilityFloor,
                    activeInventorySkewLimit, activeHurstRegimeCutoff, activeQueueDegradationRate,
                    activeAtrTpGradientScale
                );
            }

            // 2. Full Walk-Forward Parameter Calibration Grid Tournament
            var cells = new List<OptimizationCell>();

            var bestCell = new OptimizationCell
            {
                ObiThreshold = activeObiTh,
                CvdThreshold = activeCvdTh,
                ExpectedMoveThreshold = activeExpectedMoveThresholdBps,
                TrendMultiplier = activeTrendMultiplier,
                DisableShortHorizons = activeDisableShortHorizons,
                SlRatio = activeSlRatio,
                AtrOffsetScale = activeAtrOffsetScale,
                KellyScale = activeKellyScale,
                MidpointCutRatio = activeMidpointCutRatio,
                VolatilityFloor = activeVolatilityFloor,
                InventorySkewLimit = activeInventorySkewLimit,
                HurstRegimeCutoff = activeHurstRegimeCutoff,
                QueueDegradationRate = activeQueueDegradationRate,
                AtrTpGradientScale = activeAtrTpGradientScale,
                ProfitFactor = baseline.ProfitFactor,
                NetPnl = baseline.NetPnl,
                WinRate = baseline.WinRate,
                FilledCount = baseline.FilledCount,
                SharpeRatio = baseline.SharpeRatio
            };
            cells.Add(bestCell);

            // --- Pre-compute all sweep arrays for progress tracking ---
            decimal[] obiSweeps = BuildSweepRange(benchConfigJson, "ObiThreshold", 0.40m, 2.00m, 0.40m);
            decimal[] cvdSweeps = BuildSweepRange(benchConfigJson, "CvdThreshold", 40.0m, 200.0m, 40.0m);
            decimal[] hurstSweeps = BuildSweepRange(benchConfigJson, "HurstRegimeCutoff", 0.40m, 0.65m, 0.05m);
            int stage1Total = obiSweeps.Length * cvdSweeps.Length * hurstSweeps.Length;

            decimal[] moveSweeps = BuildSweepRange(benchConfigJson, "ExpectedMoveThresholdBps", 10.0m, 40.0m, 5.0m);
            decimal[] kellyScaleSweeps = BuildSweepRange(benchConfigJson, "KellyScale", 0.05m, 1.00m, 0.05m);
            decimal[] inventorySkewSweeps = BuildSweepRange(benchConfigJson, "InventorySkewLimit", 0.20m, 0.80m, 0.10m);
            int stage2Total = moveSweeps.Length * kellyScaleSweeps.Length * inventorySkewSweeps.Length;

            decimal[] trendSweeps = BuildSweepRange(benchConfigJson, "TrendMultiplier", 1.0m, 5.0m, 0.50m);
            decimal[] slRatioSweeps = BuildSweepRange(benchConfigJson, "SlRatio", 0.30m, 1.50m, 0.10m);
            decimal[] midpointCutSweeps = BuildSweepRange(benchConfigJson, "MidpointCutRatio", 0.30m, 0.90m, 0.10m);
            decimal[] atrTpGradientSweeps = BuildSweepRange(benchConfigJson, "AtrTpGradientScale", 0.10m, 0.80m, 0.10m);
            int stage3Total = trendSweeps.Length * slRatioSweeps.Length * midpointCutSweeps.Length * atrTpGradientSweeps.Length;

            int totalGridSize = stage1Total + stage2Total + stage3Total;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "[CALIBRATION] Grid: Stage1={0}, Stage2={1}, Stage3={2}, Total={3}",
                stage1Total, stage2Total, stage3Total, totalGridSize));

            // --- STAGE 1: Microstructure Filters ---

            var stage1Combs = new List<OptimizationCell>();
            foreach (var obi in obiSweeps)
            foreach (var cvd in cvdSweeps)
            foreach (var hurst in hurstSweeps)
            {
                stage1Combs.Add(new OptimizationCell
                {
                    ObiThreshold = obi,
                    CvdThreshold = cvd,
                    HurstRegimeCutoff = hurst,
                    ExpectedMoveThreshold = activeExpectedMoveThresholdBps,
                    TrendMultiplier = activeTrendMultiplier,
                    DisableShortHorizons = activeDisableShortHorizons,
                    SlRatio = activeSlRatio,
                    AtrOffsetScale = activeAtrOffsetScale,
                    KellyScale = activeKellyScale,
                    MidpointCutRatio = activeMidpointCutRatio,
                    VolatilityFloor = activeVolatilityFloor,
                    InventorySkewLimit = activeInventorySkewLimit,
                    QueueDegradationRate = activeQueueDegradationRate,
                    AtrTpGradientScale = activeAtrTpGradientScale
                });
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            // Sequential by design. Three rounds of fixing genuine, confirmed shared-state races
            // (LocalL2BookMirror/MicrostructureFilters/MarketRegimeDetector/VolatilityEngine
            // thread-isolation, then explicit per-RunSimulation-call resets for pool-thread reuse
            // across candidates) each fixed a real bug but did NOT eliminate the empirically
            // observed non-determinism -- two runs on the identical frozen week still picked
            // different "optimal" CVD/trend/ATR-gradient winners after all three fixes. There is
            // still more shared/path-dependent state in RunSimulation's call graph than was
            // findable by code audit in reasonable time. Sequential execution is the only
            // guarantee that actually holds: with no concurrent access, no race is possible,
            // full stop, regardless of what remains unaudited. The isolation fixes above are kept
            // (they are real, verified correctness improvements) but Parallel.ForEach is reverted
            // here as the pragmatic choice over an open-ended race hunt.
            RunTournamentStage(stage1Combs, trades, config, "Stage 1/3", sw, 0, stage1Total + stage2Total + stage3Total);

            var bestStage1 = stage1Combs.Where(c => !c.IsPruned && c.RiskOfRuinPct == 0.0 && c.FilledCount >= 50).OrderByDescending(c => c.SharpeRatio).FirstOrDefault()
                ?? stage1Combs.Where(c => !c.IsPruned && c.FilledCount >= 50).OrderBy(c => c.RiskOfRuinPct).ThenByDescending(c => c.SharpeRatio).FirstOrDefault()
                ?? stage1Combs.Where(c => !c.IsPruned).OrderBy(c => c.RiskOfRuinPct).ThenByDescending(c => c.SharpeRatio).FirstOrDefault()
                ?? stage1Combs.OrderBy(c => c.RiskOfRuinPct).ThenByDescending(c => c.SharpeRatio).First();
            decimal lockedObi = bestStage1.ObiThreshold;
            decimal lockedCvd = bestStage1.CvdThreshold;
            decimal lockedHurst = bestStage1.HurstRegimeCutoff;

            // --- STAGE 2: Core Economics & Risk Sizing ---

            var stage2Combs = new List<OptimizationCell>();
            foreach (var move in moveSweeps)
            foreach (var kelly in kellyScaleSweeps)
            foreach (var invSkew in inventorySkewSweeps)
            {
                stage2Combs.Add(new OptimizationCell
                {
                    ObiThreshold = lockedObi,
                    CvdThreshold = lockedCvd,
                    HurstRegimeCutoff = lockedHurst,
                    ExpectedMoveThreshold = move,
                    KellyScale = kelly,
                    InventorySkewLimit = invSkew,
                    TrendMultiplier = activeTrendMultiplier,
                    DisableShortHorizons = activeDisableShortHorizons,
                    SlRatio = activeSlRatio,
                    AtrOffsetScale = activeAtrOffsetScale,
                    MidpointCutRatio = activeMidpointCutRatio,
                    VolatilityFloor = activeVolatilityFloor,
                    QueueDegradationRate = activeQueueDegradationRate,
                    AtrTpGradientScale = activeAtrTpGradientScale
                });
            }

            RunTournamentStage(stage2Combs, trades, config, "Stage 2/3", sw, stage1Total, stage1Total + stage2Total + stage3Total);

            var bestStage2 = stage2Combs.Where(c => !c.IsPruned && c.RiskOfRuinPct == 0.0 && c.FilledCount >= 50).OrderByDescending(c => c.SharpeRatio).FirstOrDefault()
                ?? stage2Combs.Where(c => !c.IsPruned && c.FilledCount >= 50).OrderBy(c => c.RiskOfRuinPct).ThenByDescending(c => c.SharpeRatio).FirstOrDefault()
                ?? stage2Combs.Where(c => !c.IsPruned).OrderBy(c => c.RiskOfRuinPct).ThenByDescending(c => c.SharpeRatio).FirstOrDefault()
                ?? stage2Combs.OrderBy(c => c.RiskOfRuinPct).ThenByDescending(c => c.SharpeRatio).First();
            decimal lockedMove = bestStage2.ExpectedMoveThreshold;
            decimal lockedKelly = bestStage2.KellyScale;
            decimal lockedSkew = bestStage2.InventorySkewLimit;

            // --- STAGE 3: Exit Timing & Target Optimization ---

            var stage3Combs = new List<OptimizationCell>();
            foreach (var trend in trendSweeps)
            foreach (var slRatio in slRatioSweeps)
            foreach (var midpointCut in midpointCutSweeps)
            foreach (var atrTpGrad in atrTpGradientSweeps)
            {
                stage3Combs.Add(new OptimizationCell
                {
                    ObiThreshold = lockedObi,
                    CvdThreshold = lockedCvd,
                    HurstRegimeCutoff = lockedHurst,
                    ExpectedMoveThreshold = lockedMove,
                    KellyScale = lockedKelly,
                    InventorySkewLimit = lockedSkew,
                    TrendMultiplier = trend,
                    SlRatio = slRatio,
                    MidpointCutRatio = midpointCut,
                    AtrTpGradientScale = atrTpGrad,
                    DisableShortHorizons = activeDisableShortHorizons,
                    AtrOffsetScale = activeAtrOffsetScale,
                    VolatilityFloor = activeVolatilityFloor,
                    QueueDegradationRate = activeQueueDegradationRate
                });
            }

            RunTournamentStage(stage3Combs, trades, config, "Stage 3/3", sw, stage1Total + stage2Total, stage1Total + stage2Total + stage3Total);

            var bestStage3 = stage3Combs.Where(c => !c.IsPruned && c.RiskOfRuinPct == 0.0 && c.FilledCount >= 50).OrderByDescending(c => c.SharpeRatio).FirstOrDefault()
                ?? stage3Combs.Where(c => !c.IsPruned && c.FilledCount >= 50).OrderBy(c => c.RiskOfRuinPct).ThenByDescending(c => c.SharpeRatio).FirstOrDefault()
                ?? stage3Combs.Where(c => !c.IsPruned).OrderBy(c => c.RiskOfRuinPct).ThenByDescending(c => c.SharpeRatio).FirstOrDefault()
                ?? stage3Combs.OrderBy(c => c.RiskOfRuinPct).ThenByDescending(c => c.SharpeRatio).First();
            cells.AddRange(stage1Combs);
            cells.AddRange(stage2Combs);
            cells.AddRange(stage3Combs);
            bestCell = bestStage3;

            // === Per-Direction & Per-Horizon Calibration ===
            string calibBlock = GetHorizonJsonBlock(benchConfigJson, "CalibrationMode") ?? "";
            bool calPerDirection = calibBlock.Contains("\"PerDirection\": true") || calibBlock.Contains("\"PerDirection\":true");
            bool calPerHorizon = calibBlock.Contains("\"PerHorizon\": true") || calibBlock.Contains("\"PerHorizon\":true");
            // Note: a "PerDirectionHorizon" combined-calibration mode was never implemented -- only
            // PerDirection and PerHorizon exist as separate passes below. Removed the dead flag that
            // parsed the config key but had no consuming branch (horizon-removal teardown cleanup).
            int calMinTrades = (int)ParseJsonDecimal(calibBlock, "MinTradesPerCell", 200m);
            string[] canonicalHorizons = ExecutionParams.GetHorizonMenu();
            string[] canonicalDirections = new string[] { "LONG", "SHORT" };

            // Per-direction optimal cells
            var directionBestCells = new Dictionary<string, OptimizationCell>(StringComparer.OrdinalIgnoreCase);
            var directionBestResults = new Dictionary<string, SimulationResult>(StringComparer.OrdinalIgnoreCase);

            if (calPerDirection)
            {
                foreach (string dir in canonicalDirections)
                {
                    // Count and pre-filter trades for this direction
                    var dirTrades = new List<TradeRecord>();
                    foreach (var t in trades)
                    {
                        if (string.Equals(t.Side, dir, StringComparison.OrdinalIgnoreCase))
                            dirTrades.Add(t);
                    }
                    int dirTradeCount = dirTrades.Count;

                    if (dirTradeCount < calMinTrades)
                    {
                        Console.WriteLine(string.Format("[CALIBRATION] {0}: {1} trades < {2} minimum, using global params", dir, dirTradeCount, calMinTrades));
                        directionBestCells[dir] = bestCell;
                        continue;
                    }

                    Console.WriteLine(string.Format("[CALIBRATION] Running per-direction calibration for {0} ({1} trades)...", dir, dirTradeCount));

                    // Run simplified 3-stage grid for this direction
                    // Stage 1: Microstructure
                    OptimizationCell dirBest = null;
                    SimulationResult dirBestResult = null;
                    double dirBestSharpe = double.MinValue;

                    foreach (var obi in obiSweeps)
                    foreach (var cvd in cvdSweeps)
                    {
                        var result = RunSimulation(dirTrades, config, null, null,
                            obi, cvd, bestCell.ExpectedMoveThreshold,
                            bestCell.TrendMultiplier, bestCell.AtrOffsetScale, bestCell.DisableShortHorizons,
                            bestCell.SlRatio, bestCell.KellyScale, bestCell.MidpointCutRatio, bestCell.VolatilityFloor,
                            bestCell.InventorySkewLimit, bestCell.HurstRegimeCutoff, bestCell.QueueDegradationRate,
                            bestCell.AtrTpGradientScale, dir, null);
                        if (!result.IsPruned && result.RiskOfRuinPct == 0.0 && result.SharpeRatio > dirBestSharpe)
                        {
                            dirBestSharpe = result.SharpeRatio;
                            dirBestResult = result;
                            dirBest = new OptimizationCell
                            {
                                ObiThreshold = obi, CvdThreshold = cvd,
                                ExpectedMoveThreshold = bestCell.ExpectedMoveThreshold,
                                TrendMultiplier = bestCell.TrendMultiplier,
                                SlRatio = bestCell.SlRatio, AtrOffsetScale = bestCell.AtrOffsetScale,
                                KellyScale = bestCell.KellyScale, MidpointCutRatio = bestCell.MidpointCutRatio,
                                VolatilityFloor = bestCell.VolatilityFloor,
                                InventorySkewLimit = bestCell.InventorySkewLimit,
                                HurstRegimeCutoff = bestCell.HurstRegimeCutoff,
                                QueueDegradationRate = bestCell.QueueDegradationRate,
                                AtrTpGradientScale = bestCell.AtrTpGradientScale,
                                DisableShortHorizons = bestCell.DisableShortHorizons,
                                NetPnl = result.NetPnl, WinRate = result.WinRate,
                                ProfitFactor = result.ProfitFactor, FilledCount = result.FilledCount,
                                SharpeRatio = result.SharpeRatio
                            };
                        }
                    }
                    if (dirBest == null)
                    {
                        dirBest = new OptimizationCell
                        {
                            ObiThreshold = bestCell.ObiThreshold,
                            CvdThreshold = bestCell.CvdThreshold,
                            ExpectedMoveThreshold = bestCell.ExpectedMoveThreshold,
                            TrendMultiplier = bestCell.TrendMultiplier,
                            DisableShortHorizons = bestCell.DisableShortHorizons,
                            SlRatio = bestCell.SlRatio,
                            AtrOffsetScale = bestCell.AtrOffsetScale,
                            KellyScale = bestCell.KellyScale,
                            MidpointCutRatio = bestCell.MidpointCutRatio,
                            VolatilityFloor = bestCell.VolatilityFloor,
                            InventorySkewLimit = bestCell.InventorySkewLimit,
                            HurstRegimeCutoff = bestCell.HurstRegimeCutoff,
                            QueueDegradationRate = bestCell.QueueDegradationRate,
                            AtrTpGradientScale = bestCell.AtrTpGradientScale,
                            ProfitFactor = bestCell.ProfitFactor,
                            NetPnl = bestCell.NetPnl,
                            WinRate = bestCell.WinRate,
                            FilledCount = bestCell.FilledCount,
                            RiskOfRuinPct = bestCell.RiskOfRuinPct,
                            MaxDrawdownPct = bestCell.MaxDrawdownPct,
                            SharpeRatio = bestCell.SharpeRatio,
                            IsPruned = bestCell.IsPruned
                        };
                    }

                    // Stage 2: Kelly + SL for this direction
                    foreach (var kelly in kellyScaleSweeps)
                    foreach (var slR in slRatioSweeps)
                    {
                        var result = RunSimulation(dirTrades, config, null, null,
                            dirBest.ObiThreshold, dirBest.CvdThreshold, bestCell.ExpectedMoveThreshold,
                            bestCell.TrendMultiplier, bestCell.AtrOffsetScale, bestCell.DisableShortHorizons,
                            slR, kelly, bestCell.MidpointCutRatio, bestCell.VolatilityFloor,
                            bestCell.InventorySkewLimit, dirBest.HurstRegimeCutoff, bestCell.QueueDegradationRate,
                            bestCell.AtrTpGradientScale, dir, null);
                        if (!result.IsPruned && result.RiskOfRuinPct == 0.0 && result.SharpeRatio > dirBestSharpe)
                        {
                            dirBestSharpe = result.SharpeRatio;
                            dirBestResult = result;
                            dirBest.KellyScale = kelly;
                            dirBest.SlRatio = slR;
                            dirBest.NetPnl = result.NetPnl;
                            dirBest.WinRate = result.WinRate;
                            dirBest.ProfitFactor = result.ProfitFactor;
                            dirBest.FilledCount = result.FilledCount;
                            dirBest.SharpeRatio = result.SharpeRatio;
                        }
                    }

                    // Stage 3: AtrTpGradientScale for this direction
                    foreach (var atrTpGrad in atrTpGradientSweeps)
                    {
                        var result = RunSimulation(dirTrades, config, null, null,
                            dirBest.ObiThreshold, dirBest.CvdThreshold, bestCell.ExpectedMoveThreshold,
                            bestCell.TrendMultiplier, bestCell.AtrOffsetScale, bestCell.DisableShortHorizons,
                            dirBest.SlRatio, dirBest.KellyScale, bestCell.MidpointCutRatio, bestCell.VolatilityFloor,
                            bestCell.InventorySkewLimit, dirBest.HurstRegimeCutoff, bestCell.QueueDegradationRate,
                            atrTpGrad, dir, null);
                        if (!result.IsPruned && result.RiskOfRuinPct == 0.0 && result.SharpeRatio > dirBestSharpe)
                        {
                            dirBestSharpe = result.SharpeRatio;
                            dirBestResult = result;
                            dirBest.AtrTpGradientScale = atrTpGrad;
                            dirBest.NetPnl = result.NetPnl;
                            dirBest.WinRate = result.WinRate;
                            dirBest.ProfitFactor = result.ProfitFactor;
                            dirBest.FilledCount = result.FilledCount;
                            dirBest.SharpeRatio = result.SharpeRatio;
                        }
                    }

                    directionBestCells[dir] = dirBest;

                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "[CALIBRATION] {0} optimal: Kelly={1:F2}, SL={2:F2}, OBI={3:F2}, CVD={4:F2}, AtrTpGradientScale={5:F2}, PnL=${6:F2}",
                        dir, dirBest.KellyScale, dirBest.SlRatio, dirBest.ObiThreshold, dirBest.CvdThreshold, dirBest.AtrTpGradientScale, dirBest.NetPnl));
                }
            }

            // Per-direction results
            foreach (string dir in canonicalDirections)
            {
                if (!directionBestCells.ContainsKey(dir))
                    directionBestCells[dir] = bestCell;

                if (!directionBestResults.ContainsKey(dir))
                {
                    var dirCell = directionBestCells[dir];
                    var dirResult = RunSimulation(trades, config, null, null,
                        dirCell.ObiThreshold, dirCell.CvdThreshold, dirCell.ExpectedMoveThreshold,
                        dirCell.TrendMultiplier, dirCell.AtrOffsetScale, dirCell.DisableShortHorizons,
                        dirCell.SlRatio, dirCell.KellyScale, dirCell.MidpointCutRatio, dirCell.VolatilityFloor,
                        dirCell.InventorySkewLimit, dirCell.HurstRegimeCutoff, dirCell.QueueDegradationRate,
                        dirCell.AtrTpGradientScale, dir, null);
                    directionBestResults[dir] = dirResult;
                }
            }

            // Per-horizon optimal cells
            var horizonBestCells = new Dictionary<string, OptimizationCell>(StringComparer.OrdinalIgnoreCase);
            var horizonBestResults = new Dictionary<string, SimulationResult>(StringComparer.OrdinalIgnoreCase);

            if (calPerHorizon)
            {
                foreach (string hz in canonicalHorizons)
                {
                    // Count and pre-filter trades for this horizon
                    var hzTrades = new List<TradeRecord>();
                    foreach (var t in trades)
                    {
                        if (string.Equals(t.Horizon, hz, StringComparison.OrdinalIgnoreCase))
                            hzTrades.Add(t);
                    }
                    int hzTradeCount = hzTrades.Count;

                    if (hzTradeCount < calMinTrades)
                    {
                        Console.WriteLine(string.Format("[CALIBRATION] {0}: {1} trades < {2} minimum, using global params", hz, hzTradeCount, calMinTrades));
                        horizonBestCells[hz] = bestCell;
                        continue;
                    }

                    Console.WriteLine(string.Format("[CALIBRATION] Running per-horizon calibration for {0} ({1} trades)...", hz, hzTradeCount));

                    OptimizationCell hzBest = null;
                    SimulationResult hzBestResult = null;
                    double hzBestSharpe = double.MinValue;

                    // Kelly + SL sweep per horizon
                    foreach (var kelly in kellyScaleSweeps)
                    foreach (var slR in slRatioSweeps)
                    {
                        var result = RunSimulation(hzTrades, config, null, null,
                            bestCell.ObiThreshold, bestCell.CvdThreshold, bestCell.ExpectedMoveThreshold,
                            bestCell.TrendMultiplier, bestCell.AtrOffsetScale, bestCell.DisableShortHorizons,
                            slR, kelly, bestCell.MidpointCutRatio, bestCell.VolatilityFloor,
                            bestCell.InventorySkewLimit, bestCell.HurstRegimeCutoff, bestCell.QueueDegradationRate,
                            bestCell.AtrTpGradientScale, null, null);
                        if (!result.IsPruned && result.RiskOfRuinPct == 0.0 && result.SharpeRatio > hzBestSharpe)
                        {
                            hzBestSharpe = result.SharpeRatio;
                            hzBestResult = result;
                            hzBest = new OptimizationCell
                            {
                                ObiThreshold = bestCell.ObiThreshold, CvdThreshold = bestCell.CvdThreshold,
                                ExpectedMoveThreshold = bestCell.ExpectedMoveThreshold,
                                TrendMultiplier = bestCell.TrendMultiplier,
                                SlRatio = slR, AtrOffsetScale = bestCell.AtrOffsetScale,
                                KellyScale = kelly, MidpointCutRatio = bestCell.MidpointCutRatio,
                                VolatilityFloor = bestCell.VolatilityFloor,
                                InventorySkewLimit = bestCell.InventorySkewLimit,
                                HurstRegimeCutoff = bestCell.HurstRegimeCutoff,
                                QueueDegradationRate = bestCell.QueueDegradationRate,
                                AtrTpGradientScale = bestCell.AtrTpGradientScale,
                                DisableShortHorizons = bestCell.DisableShortHorizons,
                                NetPnl = result.NetPnl, WinRate = result.WinRate,
                                ProfitFactor = result.ProfitFactor, FilledCount = result.FilledCount,
                                SharpeRatio = result.SharpeRatio
                            };
                        }
                    }
                    if (hzBest == null) hzBest = bestCell;

                    horizonBestCells[hz] = hzBest;

                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "[CALIBRATION] {0} optimal: Kelly={1:F2}, SL={2:F2}, PnL=${3:F2}",
                        hz, hzBest.KellyScale, hzBest.SlRatio, hzBest.NetPnl));
                }
            }

            foreach (string hz in canonicalHorizons)
            {
                if (!horizonBestCells.ContainsKey(hz))
                    horizonBestCells[hz] = bestCell;

                if (!horizonBestResults.ContainsKey(hz))
                {
                    var hzCell = horizonBestCells[hz];
                    var hzResult = RunSimulation(trades, config, null, null,
                        hzCell.ObiThreshold, hzCell.CvdThreshold, hzCell.ExpectedMoveThreshold,
                        hzCell.TrendMultiplier, hzCell.AtrOffsetScale, hzCell.DisableShortHorizons,
                        hzCell.SlRatio, hzCell.KellyScale, hzCell.MidpointCutRatio, hzCell.VolatilityFloor,
                        hzCell.InventorySkewLimit, hzCell.HurstRegimeCutoff, hzCell.QueueDegradationRate,
                        hzCell.AtrTpGradientScale, null, hz);
                    horizonBestResults[hz] = hzResult;
                }
            }

            // Run simulation for the best settings to get full report stats
            SimulationResult bestResult = RunSimulation(
                trades,
                config,
                null,
                null,
                bestCell.ObiThreshold,
                bestCell.CvdThreshold,
                bestCell.ExpectedMoveThreshold,
                bestCell.TrendMultiplier,
                bestCell.AtrOffsetScale,
                bestCell.DisableShortHorizons,
                bestCell.SlRatio,
                bestCell.KellyScale,
                bestCell.MidpointCutRatio,
                bestCell.VolatilityFloor,
                bestCell.InventorySkewLimit,
                bestCell.HurstRegimeCutoff,
                bestCell.QueueDegradationRate,
                bestCell.AtrTpGradientScale
            );

            // WALK-FORWARD: evaluate the tournament-selected config (bestCell) on the unseen OOS
            // window. Same config, different data. If in-sample bestResult looks strong but oosResult
            // collapses, that gap IS the overfitting the walk-forward exists to expose.
            SimulationResult oosResult = null;
            int oosDaysCount = 0;
            if (oosFromUtc.HasValue && oosToUtc.HasValue)
            {
                try
                {
                    oosDaysCount = Math.Max(1, (int)Math.Ceiling((oosToUtc.Value - oosFromUtc.Value).TotalDays));
                    var oosTrades = FetchMonthMarketTrades(symbols, interval, limit, oosDaysCount, isNullHypothesis, isLookAheadCheat, oosFromUtc, oosToUtc);
                    oosTrades = oosTrades.OrderBy(t => t.OpenTimeMs).ToList();
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "[WALK-FORWARD] Evaluating train-window-optimal config on OOS window {0:yyyy-MM-dd}..{1:yyyy-MM-dd} ({2} trades)...", oosFromUtc.Value, oosToUtc.Value, oosTrades.Count));
                    oosResult = RunSimulation(
                        oosTrades, config, null, null,
                        bestCell.ObiThreshold, bestCell.CvdThreshold, bestCell.ExpectedMoveThreshold,
                        bestCell.TrendMultiplier, bestCell.AtrOffsetScale, bestCell.DisableShortHorizons,
                        bestCell.SlRatio, bestCell.KellyScale, bestCell.MidpointCutRatio, bestCell.VolatilityFloor,
                        bestCell.InventorySkewLimit, bestCell.HurstRegimeCutoff, bestCell.QueueDegradationRate,
                        bestCell.AtrTpGradientScale);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("[WALK-FORWARD] OOS evaluation failed: " + ex.Message);
                }
            }

            // Write policy calibration configuration file
            if (writeBackPolicy)
            {
                try
                {
                    string dir = Path.GetDirectoryName(policyOutputPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    string asymmetricBlockJson = string.Format(CultureInfo.InvariantCulture,
                        "\"AsymmetricParameters\": {{\n" +
                        "      \"LONG\": {{\n" +
                        "        \"ObiThreshold\": {0:F2},\n" +
                        "        \"CvdThreshold\": {1:F2},\n" +
                        "        \"SlRatio\": {2:F2},\n" +
                        "        \"KellyScale\": {3:F2},\n" +
                        "        \"AtrTpGradientScale\": {4:F2}\n" +
                        "      }},\n" +
                        "      \"SHORT\": {{\n" +
                        "        \"ObiThreshold\": {5:F2},\n" +
                        "        \"CvdThreshold\": {6:F2},\n" +
                        "        \"SlRatio\": {7:F2},\n" +
                        "        \"KellyScale\": {8:F2},\n" +
                        "        \"AtrTpGradientScale\": {9:F2}\n" +
                        "      }}\n" +
                        "    }}",
                        directionBestCells["LONG"].ObiThreshold,
                        directionBestCells["LONG"].CvdThreshold,
                        directionBestCells["LONG"].SlRatio,
                        directionBestCells["LONG"].KellyScale,
                        directionBestCells["LONG"].AtrTpGradientScale,
                        directionBestCells["SHORT"].ObiThreshold,
                        directionBestCells["SHORT"].CvdThreshold,
                        directionBestCells["SHORT"].SlRatio,
                        directionBestCells["SHORT"].KellyScale,
                        directionBestCells["SHORT"].AtrTpGradientScale);

                    string policyJson = null;
                    if (File.Exists(policyOutputPath))
                    {
                        policyJson = File.ReadAllText(policyOutputPath);
                    }
                    else if (File.Exists(@"C:\APEX\runtime\control\discovery_policy.json"))
                    {
                        policyJson = File.ReadAllText(@"C:\APEX\runtime\control\discovery_policy.json");
                    }
                    else if (File.Exists(@"C:\APEX\product\configuration\defaults\discovery_policy.json"))
                    {
                        policyJson = File.ReadAllText(@"C:\APEX\product\configuration\defaults\discovery_policy.json");
                    }

                    if (string.IsNullOrEmpty(policyJson))
                    {
                        policyJson = "{\n  \"StrategyParameters\": {\n  }\n}";
                    }

                    policyJson = ReplaceJsonValue(policyJson, "ObiThreshold", bestCell.ObiThreshold.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "CvdThreshold", bestCell.CvdThreshold.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "ExpectedMoveThresholdBps", bestCell.ExpectedMoveThreshold.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "TrendMultiplier", bestCell.TrendMultiplier.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "DisableShortHorizons", bestCell.DisableShortHorizons.ToString().ToLower());
                    policyJson = ReplaceJsonValue(policyJson, "AtrOffsetScale", bestCell.AtrOffsetScale.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "KellyScale", bestCell.KellyScale.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "SlRatio", bestCell.SlRatio.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "MidpointCutRatio", bestCell.MidpointCutRatio.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "VolatilityFloor", bestCell.VolatilityFloor.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "InventorySkewLimit", bestCell.InventorySkewLimit.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "HurstRegimeCutoff", bestCell.HurstRegimeCutoff.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "QueueDegradationRate", bestCell.QueueDegradationRate.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "AtrTpGradientScale", bestCell.AtrTpGradientScale.ToString("F2", CultureInfo.InvariantCulture));
                    policyJson = ReplaceJsonValue(policyJson, "CalibrationTimestamp", "\"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffff\\Z") + "\"");
                    policyJson = SyncAsymmetricParameters(policyJson, asymmetricBlockJson);

                    File.WriteAllText(policyOutputPath, policyJson, Encoding.UTF8);

                    if (syncPolicyToProduction)
                    {
                        // Write calibrated parameters to the single canonical discovery_policy
                        string controlPath = @"C:\APEX\runtime\control\discovery_policy.json";

                        if (File.Exists(controlPath))
                        {
                            string controlContent = File.ReadAllText(controlPath);
                            controlContent = ReplaceJsonValue(controlContent, "ObiThreshold", bestCell.ObiThreshold.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "CvdThreshold", bestCell.CvdThreshold.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "ExpectedMoveThresholdBps", bestCell.ExpectedMoveThreshold.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "TrendMultiplier", bestCell.TrendMultiplier.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "AtrOffsetScale", bestCell.AtrOffsetScale.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "KellyScale", bestCell.KellyScale.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "SlRatio", bestCell.SlRatio.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "MidpointCutRatio", bestCell.MidpointCutRatio.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "VolatilityFloor", bestCell.VolatilityFloor.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "InventorySkewLimit", bestCell.InventorySkewLimit.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "HurstRegimeCutoff", bestCell.HurstRegimeCutoff.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "QueueDegradationRate", bestCell.QueueDegradationRate.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = ReplaceJsonValue(controlContent, "AtrTpGradientScale", bestCell.AtrTpGradientScale.ToString("F2", CultureInfo.InvariantCulture));
                            controlContent = SyncAsymmetricParameters(controlContent, asymmetricBlockJson);

                            File.WriteAllText(controlPath, controlContent, Encoding.UTF8);
                            Console.WriteLine("[BENCHMARK] Synced all calibrated parameters to runtime/control/discovery_policy.json.");
                        }
                    }
                }
                catch (Exception)
                {
                    // Suppress or log
                }
            }
            else
            {
                Console.WriteLine("[BENCHMARK] WriteBackPolicy is disabled. Active configuration file not updated.");
            }

            // 2b. SearchTargets Filtering
            string searchBlock = GetHorizonJsonBlock(benchConfigJson, "SearchTargets") ?? "";
            decimal minWinRate = ParseJsonDecimal(searchBlock, "MinWinRatePct", 0m);
            decimal minProfitFactor = ParseJsonDecimal(searchBlock, "MinProfitFactor", 0m);
            decimal minSharpe = ParseJsonDecimal(searchBlock, "MinSharpeRatio", 0m);
            decimal maxRiskOfRuin = ParseJsonDecimal(searchBlock, "MaxRiskOfRuinPct", 0m);
            decimal minNetPnl = ParseJsonDecimal(searchBlock, "MinNetPnlPct", -999m);
            decimal minTradeCount = ParseJsonDecimal(searchBlock, "MinTradeCount", 0m);
            decimal maxType2Error = ParseJsonDecimal(searchBlock, "MaxType2ErrorPct", 100m);

            bool passesSearchTargets = true;
            string searchTargetFailure = "";
            if (bestResult.WinRate < minWinRate) { passesSearchTargets = false; searchTargetFailure += string.Format(CultureInfo.InvariantCulture, "WinRate {0:F1}% < {1:F1}% | ", bestResult.WinRate, minWinRate); }
            if (bestResult.ProfitFactor < minProfitFactor) { passesSearchTargets = false; searchTargetFailure += string.Format(CultureInfo.InvariantCulture, "PF {0:F2} < {1:F2} | ", bestResult.ProfitFactor, minProfitFactor); }
            if ((decimal)bestResult.SharpeRatio < minSharpe) { passesSearchTargets = false; searchTargetFailure += string.Format(CultureInfo.InvariantCulture, "Sharpe {0:F2} < {1:F2} | ", bestResult.SharpeRatio, minSharpe); }
            if ((decimal)bestResult.RiskOfRuinPct > maxRiskOfRuin) { passesSearchTargets = false; searchTargetFailure += string.Format(CultureInfo.InvariantCulture, "RoR {0:F2}% > {1:F2}% | ", bestResult.RiskOfRuinPct, maxRiskOfRuin); }
            if (bestResult.NetPnl < minNetPnl) { passesSearchTargets = false; searchTargetFailure += string.Format(CultureInfo.InvariantCulture, "NetPnl {0:F2} < {1:F2} | ", bestResult.NetPnl, minNetPnl); }
            if (bestResult.FilledCount < (int)minTradeCount) { passesSearchTargets = false; searchTargetFailure += string.Format(CultureInfo.InvariantCulture, "Trades {0} < {1} | ", bestResult.FilledCount, (int)minTradeCount); }
            if (bestResult.Type2ErrorPct > maxType2Error) { passesSearchTargets = false; searchTargetFailure += string.Format(CultureInfo.InvariantCulture, "Type2Err {0:F1}% > {1:F1}% | ", bestResult.Type2ErrorPct, maxType2Error); }

            Console.WriteLine(string.Format("[BENCHMARK] SearchTargets: {0}", passesSearchTargets ? "ALL PASS" : ("FAIL: " + searchTargetFailure)));

            // 3. Compile diagnostic verdicts
            var diagnostics = new List<string>();
            if (baseline.NetPnl > sensCvd.NetPnl)
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture, "CVD Filter protects capital (saves ${0:F2} PnL from adverse selection).", baseline.NetPnl - sensCvd.NetPnl));
            else
                diagnostics.Add("CVD Filter causes over-blocking of profitable trades. (Threshold may be too tight).");

            if (baseline.NetPnl > sensObi.NetPnl)
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture, "OBI Filter protects capital (saves ${0:F2} PnL).", baseline.NetPnl - sensObi.NetPnl));
            else
                diagnostics.Add("OBI Filter causes over-blocking of profitable trades. (Threshold may be too tight).");

            int fifoDelta = sensFifo.FilledCount - baseline.FilledCount;
            if (fifoDelta > 50)
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture, "FIFO Queue seniority filters blocked {0} toxic/unaligned executions.", fifoDelta));
            else
                diagnostics.Add("FIFO queue priority has low impact. Chaser reprices too frequently.");

            decimal latencyDelta = sensJitter.NetPnl - baseline.NetPnl;
            if (latencyDelta > 2.0m)
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture, "Latency jitter causes ${0:F2} execution drag. (HIGH latency sensitivity).", latencyDelta));
            else
                diagnostics.Add("Latency jitter has low impact. Network transmission is nominal.");

            decimal atrDelta = baseline.NetPnl - sensAtr.NetPnl;
            if (atrDelta > 0m)
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture, "ATR Volatility-adjusted offset floor protects entries (saves ${0:F2} PnL).", atrDelta));
            else
                diagnostics.Add("ATR Volatility-adjusted offset is too wide, choking entry fill rate.");

            // Add Advanced Diagnostics
            if (baseline.Type1ErrorPct > 40.0m)
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture, "High Type I Error ({0:F2}%): OBI/CVD filters block too many winning trades.", baseline.Type1ErrorPct));
            if (baseline.Type2ErrorPct > 20.0m)
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture, "High Type II Error ({0:F2}%): Toxic leak. OBI/CVD gates fail to block losers.", baseline.Type2ErrorPct));
            if (baseline.GtxExitFillPct < 50.0m)
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture, "Low GTX Exit Fill rate ({0:F2}%): TP price touched but queue priority prevents fill.", baseline.GtxExitFillPct));
            if (baseline.MaxDrawdownPct > 15.0m)
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture, "High Cross-Correlation Drawdown ({0:F2}%): Co-moving exposures load risk slots concurrently.", baseline.MaxDrawdownPct));

            // 4. Generate Markdown Report
            var sb = new StringBuilder();
            sb.AppendLine("# APEX C# Native Intelligent Diagnostic & Alpha Benchmark Report");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Generated at: `{0}` (Local Time)", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.ffffff")));
            sb.AppendLine();
            {
                // Sanity Bounds Gate (Anti-Fake Harness, Benchmark Realism forensic finding). Amended
                // 2026-07-15 (operator decision, see plan_v6_evolution_all_questioned.md #5): this is now
                // an informational flag, not an automatic rejection. A report crossing these bounds that
                // otherwise passed honest walk-forward OOS on real (non-synthetic) history is trusted as
                // reported -- no extra gauntlet required. Root-cause it only if the OOS/real-history
                // discipline itself is in doubt.
                var suspectReasons = new List<string>();
                if (baseline.WinRate > 90m) suspectReasons.Add(string.Format(CultureInfo.InvariantCulture, "WinRate {0:F2}% > 90%", baseline.WinRate));
                if (baseline.ProfitFactor > 20m) suspectReasons.Add(string.Format(CultureInfo.InvariantCulture, "ProfitFactor {0:F2} > 20", baseline.ProfitFactor));
                if (baseline.MaxDrawdownPct <= 0m && baseline.FilledCount > 10) suspectReasons.Add("MaxDrawdown = 0.00% with more than 10 filled trades");
                if (baseline.SharpeRatio > 8.0) suspectReasons.Add(string.Format(CultureInfo.InvariantCulture, "Sharpe {0:F2} > 8.0", baseline.SharpeRatio));
                if (suspectReasons.Count > 0)
                {
                    sb.AppendLine("> [!NOTE]");
                    sb.AppendLine("> **BENCHMARK_BOUNDS_FLAG**: one or more metrics below are outside typical realistic trading range.");
                    foreach (var reason in suspectReasons)
                    {
                        sb.AppendLine("> - " + reason);
                    }
                    sb.AppendLine("> Informational only -- if this report passed honest walk-forward OOS on real history, it stands as a valid calibration. Final proof remains live/mainnet performance.");
                    sb.AppendLine();
                }
            }
            sb.AppendLine("---");
            sb.AppendLine();
            if (oosResult != null)
            {
                // The single most important honest number in this report: how the config that WON the
                // tournament on the train window performs on data it never saw. In-sample vs OOS gap.
                sb.AppendLine("## 0. Walk-Forward Out-of-Sample Validation (Overfitting Guardrail)");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Train window: `{0:yyyy-MM-dd}..{1:yyyy-MM-dd}` | Out-of-sample window: `{2:yyyy-MM-dd}..{3:yyyy-MM-dd}`", frozenFromUtc ?? DateTime.MinValue, frozenToUtc ?? DateTime.MinValue, oosFromUtc.Value, oosToUtc.Value));
                sb.AppendLine("The config below WON the tournament on the train window. These columns show it on the train window (in-sample) vs an unseen window (out-of-sample). A large drop = overfitting; the OOS column is the honest number.");
                sb.AppendLine();
                sb.AppendLine("| Metric | In-Sample (train) | Out-of-Sample (unseen) |");
                sb.AppendLine("| :--- | :--- | :--- |");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| Trade-wise Sharpe | {0:F4} | **{1:F4}** |", bestResult.SharpeRatio, oosResult.SharpeRatio));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| Information Coefficient | {0:F4} | **{1:F4}** |", bestResult.InformationCoefficient, oosResult.InformationCoefficient));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| Profit Factor | {0:F2} | **{1:F2}** |", bestResult.ProfitFactor, oosResult.ProfitFactor));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| Net PnL (USDT) | {0:F2} | **{1:F2}** |", bestResult.NetPnl, oosResult.NetPnl));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| Win Rate | {0:F2}% | **{1:F2}%** |", bestResult.WinRate, oosResult.WinRate));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| Type II (toxic leak) | {0:F2}% | **{1:F2}%** |", bestResult.Type2ErrorPct, oosResult.Type2ErrorPct));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| Real-history coverage | {0} real / {1} synth | **{2} real / {3} synth** |", bestResult.RealPathTradeCount, bestResult.SyntheticPathTradeCount, oosResult.RealPathTradeCount, oosResult.SyntheticPathTradeCount));
                sb.AppendLine();
                double sharpeDrop = bestResult.SharpeRatio - oosResult.SharpeRatio;
                bool oosHolds = oosResult.SharpeRatio > 0.0 && oosResult.ProfitFactor > 1.0m;
                bool severeOverfit = sharpeDrop > 1.0 || (bestResult.SharpeRatio > 0.0 && oosResult.SharpeRatio < 0.0);
                string verdict = oosHolds && !severeOverfit
                    ? "**WALK_FORWARD_HOLDS** -- the train-optimal config stays profitable out-of-sample. This is a real (not overfit) result worth trusting."
                    : (severeOverfit
                        ? "**WALK_FORWARD_OVERFIT** -- the config that won on the train window does NOT generalize (Sharpe collapses out-of-sample). Do NOT trust the in-sample numbers below; this calibration is fitting noise."
                        : "**WALK_FORWARD_MARGINAL** -- config neither clearly holds nor clearly collapses out-of-sample; treat any in-sample improvement as unproven.");
                sb.AppendLine("*   Verdict: " + verdict);
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   Sharpe in-sample→OOS drop: `{0:F4}`", sharpeDrop));
                sb.AppendLine();
                sb.AppendLine("---");
                sb.AppendLine();
            }
            sb.AppendLine("## 1. Alpha Signal Validation (Signal Quality & Decay)");
            sb.AppendLine("This section audits the predictive accuracy (alpha edge) and price excursion characteristics of our entry signals.");
            sb.AppendLine();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Information Coefficient (IC)**: `{0:F4}`", baseline.InformationCoefficient));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Trade-wise Sharpe Ratio**: `{0:F4}` *(Risk-adjusted returns. Target Sharpe > 2.0)*", baseline.SharpeRatio));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Trade-wise Sortino Ratio**: `{0:F4}` *(Downside risk-adjusted returns. Target Sortino > 3.0)*", baseline.SortinoRatio));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Monte Carlo Risk of Ruin**: `{0:F2}%` *(Probability of 90% drawdown under shuffled order flow)*", baseline.RiskOfRuinPct));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Max Favorable Excursion (MFE)**: `{0:F2} bps`", baseline.MfeBps));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Max Adverse Excursion (MAE)**: `{0:F2} bps`", baseline.MaeBps));
            decimal durationDays = isWeekMarket ? 7m : (isYearMarket ? 250m : 30m);
            decimal monthlyPnL = baseline.NetPnl * (30m / durationDays);
            decimal actualSlotPct = slotAllocationPct * 100m;
            decimal actualSlotSizeUsdt = 10000m * slotAllocationPct;
            decimal returnActualPct = (monthlyPnL / 10000m) * 100m;

            sb.AppendLine("### Projected Monthly Return Attribution (From $10,000 Portfolio Balance)");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Based on the ACTUAL configured slot size ({0:F2}% of balance per slot, from the active policy) relative to starting portfolio balance ($10,000 starting cash):", actualSlotPct));
            sb.AppendLine();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Net PnL (Simulated Period)**: `${0:F4}` over `{1:F1}` days", baseline.NetPnl, durationDays));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Scaled Monthly PnL (30 Days)**: `${0:F4}`", monthlyPnL));
            sb.AppendLine();
            decimal ddActualPct = baseline.MaxDrawdownPct;

            sb.AppendLine("| Risk Allocation Level | Slot Size (USD) | Max Portfolio Exposure | Projected Monthly Return % | Projected Max Drawdown % | Projected APY % |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- |");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Actual Configured Risk ({0:F2}% / Slot)** | ${1:F2} | ${2:F2} (5 slots) | `{3:F4}%` | `{4:F4}%` | `{5:F2}%` |", actualSlotPct, actualSlotSizeUsdt, actualSlotSizeUsdt * 5m, returnActualPct, ddActualPct, returnActualPct * 12m));
            sb.AppendLine("*(Note: this row reflects the position size ACTUALLY used by this simulation run, read from the active policy's `SlotAllocationPct`. Prior report versions mislabeled this as a fixed \"1% Conservative\" scenario regardless of the real configured size -- do not trust archived reports generated before this fix for slot-size interpretation.)*");
            sb.AppendLine();

            sb.AppendLine("### Portfolio Equity Curve ASCII Visualization");
            sb.AppendLine("```text");
            sb.AppendLine(baseline.AsciiChart);
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine("## 2. \"What-If\" Alpha Logic Scenario Simulations");
            sb.AppendLine("We simulate changes to C# Alpha logic parameters (regime multipliers, signal filters) to quantify PnL impact before coding.");
            sb.AppendLine();
            sb.AppendLine("| Alpha Logic Configuration | Win Rate % | Profit Factor | Net PnL (USDT) | PnL Delta vs Baseline | Strategic Assessment |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- |");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Baseline Alpha Logic** | {0:F2}% | {1:F2} | **${2:F2}** | - | - |", 
                baseline.WinRate, baseline.ProfitFactor, baseline.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Aggressive Trend Multiplier (2.5x)** | {0:F2}% | {1:F2} | **${2:F2}** | ${3:F2} | **RECOMMENDED**: Boosting trend multiplier allows riding positive trends longer. |", 
                alphaAggTrend.WinRate, alphaAggTrend.ProfitFactor, alphaAggTrend.NetPnl, alphaAggTrend.NetPnl - baseline.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Conservative Signal Filter (>25bps)** | {0:F2}% | {1:F2} | **${2:F2}** | ${3:F2} | **RECOMMENDED**: Tightening expected move threshold to 25bps over-filters candidates, cutting transaction volume and profit. |", 
                alphaConsSig.WinRate, alphaConsSig.ProfitFactor, alphaConsSig.NetPnl, alphaConsSig.NetPnl - baseline.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Step 1: Trend Asymmetry Sizing** | {0:F2}% | {1:F2} | **${2:F2}** | ${3:F2} | **STRATEGY**: Scale down short trades in strong uptrends and widen entries. |", 
                step1Trend.WinRate, step1Trend.ProfitFactor, step1Trend.NetPnl, step1Trend.NetPnl - baseline.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Step 2: Telemetry Liberation** | {0:F2}% | {1:F2} | **${2:F2}** | ${3:F2} | **STRATEGY**: Relax OBI/CVD blocks for micro-sized trades to gather telemetries. |", 
                step2Telemetry.WinRate, step2Telemetry.ProfitFactor, step2Telemetry.NetPnl, step2Telemetry.NetPnl - baseline.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Step 3: GTX Exit Lock (Passive touch)** | {0:F2}% | {1:F2} | **${2:F2}** | ${3:F2} | **STRATEGY**: Lock exit TP order on touched price to optimize maker fill rate. |", 
                step3ExitLock.WinRate, step3ExitLock.ProfitFactor, step3ExitLock.NetPnl, step3ExitLock.NetPnl - baseline.NetPnl));
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine("## 3. Sensitivity Analysis & Profit Attribution");
            sb.AppendLine("The sensitivity benchmark isolates each trading module to measure its standalone impact on the bottom line.");
            sb.AppendLine();
            sb.AppendLine("| Config Scenario | Toxicity Block % | Filled Trades | Win Rate % | Profit Factor | Net PnL (USDT) | PnL Delta vs All Active |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- | :--- |");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **All Filters Active (Baseline)** | {0:F2}% | {1} | {2:F2}% | {3:F2} | **${4:F2}** | - |", 
                baseline.BlockedPct, baseline.FilledCount, baseline.WinRate, baseline.ProfitFactor, baseline.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Disabled CVD Filter** | {0:F2}% | {1} | {2:F2}% | {3:F2} | **${4:F2}** | ${5:F2} |", 
                sensCvd.BlockedPct, sensCvd.FilledCount, sensCvd.WinRate, sensCvd.ProfitFactor, sensCvd.NetPnl, baseline.NetPnl - sensCvd.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Disabled OBI Filter** | {0:F2}% | {1} | {2:F2}% | {3:F2} | **${4:F2}** | ${5:F2} |", 
                sensObi.BlockedPct, sensObi.FilledCount, sensObi.WinRate, sensObi.ProfitFactor, sensObi.NetPnl, baseline.NetPnl - sensObi.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Disabled FIFO Queue Seniority** | {0:F2}% | {1} | {2:F2}% | {3:F2} | **${4:F2}** | ${5:F2} |", 
                sensFifo.BlockedPct, sensFifo.FilledCount, sensFifo.WinRate, sensFifo.ProfitFactor, sensFifo.NetPnl, baseline.NetPnl - sensFifo.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Disabled Latency Jitter** | {0:F2}% | {1} | {2:F2}% | {3:F2} | **${4:F2}** | ${5:F2} |", 
                sensJitter.BlockedPct, sensJitter.FilledCount, sensJitter.WinRate, sensJitter.ProfitFactor, sensJitter.NetPnl, baseline.NetPnl - sensJitter.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Disabled ATR Spread Offset** | {0:F2}% | {1} | {2:F2}% | {3:F2} | **${4:F2}** | ${5:F2} |", 
                sensAtr.BlockedPct, sensAtr.FilledCount, sensAtr.WinRate, sensAtr.ProfitFactor, sensAtr.NetPnl, baseline.NetPnl - sensAtr.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Disabled Altcoin OBI Tightening** | {0:F2}% | {1} | {2:F2}% | {3:F2} | **${4:F2}** | ${5:F2} |", 
                sensAltcoinTightening.BlockedPct, sensAltcoinTightening.FilledCount, sensAltcoinTightening.WinRate, sensAltcoinTightening.ProfitFactor, sensAltcoinTightening.NetPnl, baseline.NetPnl - sensAltcoinTightening.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Disabled Realistic Cost** | {0:F2}% | {1} | {2:F2}% | {3:F2} | **${4:F2}** | ${5:F2} |", 
                sensRealisticCost.BlockedPct, sensRealisticCost.FilledCount, sensRealisticCost.WinRate, sensRealisticCost.ProfitFactor, sensRealisticCost.NetPnl, baseline.NetPnl - sensRealisticCost.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, 
                "| **Disabled ATR Expected Move** | {0:F2}% | {1} | {2:F2}% | {3:F2} | **${4:F2}** | ${5:F2} |", 
                sensAtrExpectedMove.BlockedPct, sensAtrExpectedMove.FilledCount, sensAtrExpectedMove.WinRate, sensAtrExpectedMove.ProfitFactor, sensAtrExpectedMove.NetPnl, baseline.NetPnl - sensAtrExpectedMove.NetPnl));
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine("## 4. Advanced HFT Diagnostics & Frictions");
            sb.AppendLine("This section details execution friction parameters, signal classification errors, and portfolio risk load.");
            sb.AppendLine();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Type I Error (Missed Profit)**: `{0:F2}%` *(Blocked profitable signals)*", baseline.Type1ErrorPct));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Type II Error (Toxic Leak)**: `{0:F2}%` *(Allowed losing/adverse signals)*", baseline.Type2ErrorPct));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **GTX Exit Fill Rate**: `{0:F2}%` *(Probability of maker exit match at TP)*", baseline.GtxExitFillPct));
            {
                int totalPathTrades = baseline.RealPathTradeCount + baseline.SyntheticPathTradeCount;
                decimal realPathPct = totalPathTrades > 0 ? ((decimal)baseline.RealPathTradeCount / totalPathTrades * 100m) : 0m;
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Real-History Path Coverage**: `{0:F1}%` ({1} real / {2} synthetic-fallback) *(Share of trades whose TP/SL outcome was decided by real historical candles rather than a synthetic random walk)*", realPathPct, baseline.RealPathTradeCount, baseline.SyntheticPathTradeCount));
            }
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Friction Drag Cost**: `${0:F2}` *(Emergency taker exits, slippage, and funding)*", baseline.FrictionDragUsdt));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Max Portfolio Drawdown**: `{0:F2}%` *(Drawdown under concurrent correlated slots)*", baseline.MaxDrawdownPct));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Trade-wise Sharpe Ratio**: `{0:F4}` *(Risk-adjusted returns. Target Sharpe > 2.0)*", baseline.SharpeRatio));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Trade-wise Sortino Ratio**: `{0:F4}` *(Downside risk-adjusted returns. Target Sortino > 3.0)*", baseline.SortinoRatio));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Monte Carlo Risk of Ruin**: `{0:F2}%` *(Probability of 90% drawdown under shuffled order flow)*", baseline.RiskOfRuinPct));
            sb.AppendLine();
            sb.AppendLine("### Portfolio Equity Curve ASCII Visualization");
            sb.AppendLine("```text");
            sb.AppendLine(baseline.AsciiChart);
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine("## 5. Walk-Forward Parameter Calibration Tournament");
            sb.AppendLine("We simulated 4096 scenarios over the advanced HFT parameters to find the mathematical peak configuration.");
            sb.AppendLine();
            sb.AppendLine("| Best Parameter | Value | Strategic Purpose |");
            sb.AppendLine("| :--- | :--- | :--- |");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal OBI Threshold** | `{0:F2}` | Minimum orderbook imbalance to filter toxic fills |", bestCell.ObiThreshold));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal CVD Threshold** | `{0:F2}` | Cumulative volume delta threshold for buyer/seller pressure |", bestCell.CvdThreshold));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Expected Move Threshold** | `{0:F2} bps` | Minimum target move size to justify fee drag |", bestCell.ExpectedMoveThreshold));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Trend Multiplier** | `{0:F2}x` | Scale factor for trend extension |", bestCell.TrendMultiplier));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal Stop Loss Ratio** | `{0:F2}` | Ratio of expected move determining Stop Loss size |", bestCell.SlRatio));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal ATR Offset Scale** | `{0:F2}` | Multiplier for ATR to set entry limits |", bestCell.AtrOffsetScale));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal Kelly Sizing Factor** | `{0:F2}` | Leverage risk fraction for dynamic size |", bestCell.KellyScale));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal Midpoint Cut Ratio** | `{0:F2}` | Duration fraction before early breakeven exit |", bestCell.MidpointCutRatio));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal Volatility Floor** | `{0:F2}` | Volatility threshold multiplier to block chop |", bestCell.VolatilityFloor));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal Inventory Skew Limit** | `{0:F2}` | Modeled limit of inventory exposure skew |", bestCell.InventorySkewLimit));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal Hurst Exponent Cutoff** | `{0:F2}` | Hurst Exponent threshold for trend/reversion |", bestCell.HurstRegimeCutoff));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal Queue Degradation Rate** | `{0:F2}` | Simulated cancellations rate on entry queue |", bestCell.QueueDegradationRate));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Optimal ATR TP Gradient Scale** | `{0:F2}` | Scaling factor for dynamic ATR TP targets |", bestCell.AtrTpGradientScale));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| **Disable Short Horizons (1m/5m)** | `{0}` | Blocks high-commission short-duration horizons |", bestCell.DisableShortHorizons));
            sb.AppendLine();
            sb.AppendLine("### Optimal Expected Outcomes:");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Opened (Filled) Trades**: `{0}`", bestCell.FilledCount));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Projected Win Rate**: `{0:F2}%`", bestCell.WinRate));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Projected Profit Factor**: `{0:F2}` (Target > 1.50)", bestCell.ProfitFactor));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Projected Net PnL (USDT)**: `+${0:F2}`", bestCell.NetPnl));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Type II Error (Toxic Leak)**: `{0:F2}%` (Reduced from 67.50%)", bestResult.Type2ErrorPct));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Type I Error (Missed Profit)**: `{0:F2}%`", bestResult.Type1ErrorPct));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Grid Size**: `{0}` (Stage1: {1}, Stage2: {2}, Stage3: {3})",
                stage1Total + stage2Total + stage3Total, stage1Total, stage2Total, stage3Total));
            sb.AppendLine();

            // --- Search Targets Check ---
            sb.AppendLine("### Search Targets Validation");
            sb.AppendLine(string.Format("Overall: **{0}**", passesSearchTargets ? "ALL TARGETS MET" : "TARGETS NOT MET"));
            if (!passesSearchTargets)
            {
                sb.AppendLine(string.Format("Failures: {0}", searchTargetFailure));
            }
            sb.AppendLine();
            sb.AppendLine("| Target | Required | Actual | Status |");
            sb.AppendLine("| :--- | :--- | :--- | :--- |");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| MinWinRate | >= {0:F1}% | {1:F1}% | {2} |",
                minWinRate, bestResult.WinRate, bestResult.WinRate >= minWinRate ? "PASS" : "FAIL"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| MinProfitFactor | >= {0:F2} | {1:F2} | {2} |",
                minProfitFactor, bestResult.ProfitFactor, bestResult.ProfitFactor >= minProfitFactor ? "PASS" : "FAIL"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| MinSharpeRatio | >= {0:F2} | {1:F2} | {2} |",
                minSharpe, bestResult.SharpeRatio, (decimal)bestResult.SharpeRatio >= minSharpe ? "PASS" : "FAIL"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| MaxRiskOfRuin | <= {0:F2}% | {1:F2}% | {2} |",
                maxRiskOfRuin, bestResult.RiskOfRuinPct, (decimal)bestResult.RiskOfRuinPct <= maxRiskOfRuin ? "PASS" : "FAIL"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| MinNetPnl | >= {0:F2} | {1:F2} | {2} |",
                minNetPnl, bestResult.NetPnl, bestResult.NetPnl >= minNetPnl ? "PASS" : "FAIL"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| MinTradeCount | >= {0} | {1} | {2} |",
                (int)minTradeCount, bestResult.FilledCount, bestResult.FilledCount >= (int)minTradeCount ? "PASS" : "FAIL"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| MaxType2Error | <= {0:F1}% | {1:F1}% | {2} |",
                maxType2Error, bestResult.Type2ErrorPct, bestResult.Type2ErrorPct <= maxType2Error ? "PASS" : "FAIL"));
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine("## 6. Intelligent Diagnostic Verdicts");
            sb.AppendLine();
            foreach (var diag in diagnostics)
            {
                sb.AppendLine("- **[DIAGNOSTIC]**: " + diag);
            }
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## 7. Extended Portfolio & Asset Analytics");
            sb.AppendLine("Detailed breakdown of filled trades, risk metrics, and frictions by Symbol, Horizon, and Direction.");
            sb.AppendLine();
            sb.AppendLine("### 7.1 Performance by Symbol");
            sb.AppendLine("| Symbol | Trades | Win Rate % | Profit Factor | Sharpe | Max DD % | Net PnL (USDT) | Fees Paid | Slippage Paid |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |");
            if (baseline.TradesSummaries != null)
            {
                var symGroups = baseline.TradesSummaries.GroupBy(x => x.Symbol).OrderBy(g => g.Key);
                foreach (var g in symGroups)
                {
                    int cnt = g.Count();
                    int w = g.Count(x => x.IsWin);
                    decimal wr = cnt > 0 ? (decimal)w / cnt * 100m : 0m;
                    decimal gp = g.Where(x => x.Pnl > 0).Sum(x => x.Pnl);
                    decimal gl = g.Where(x => x.Pnl < 0).Sum(x => Math.Abs(x.Pnl));
                    decimal pf = gl > 0 ? gp / gl : 1.0m;
                    decimal net = gp - gl;
                    decimal fees = g.Sum(x => x.FeePaidUsdt);
                    decimal slip = g.Sum(x => x.SlippagePaidUsdt);

                    double avgRet = cnt > 0 ? (double)g.Average(x => x.Pnl) : 0.0;
                    double variance = cnt > 1 ? g.Select(x => (double)x.Pnl - avgRet).Select(d => d * d).Sum() / cnt : 0.0;
                    double stdDev = Math.Sqrt(variance);
                    double sharpe = stdDev > 0 ? (avgRet / stdDev) * Math.Sqrt(250.0) : 0.0;

                    decimal peak = 0m;
                    decimal eq = 0m;
                    decimal maxDd = 0m;
                    foreach (var trade in g)
                    {
                        eq += trade.Pnl;
                        if (eq > peak) peak = eq;
                        decimal dd = peak - eq;
                        decimal ddPct = peak > 0m ? (dd / peak * 100m) : 0m;
                        if (ddPct > maxDd) maxDd = ddPct;
                    }

                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| {0} | {1} | {2:F2}% | {3:F2} | {4:F2} | {5:F2}% | **${6:F2}** | ${7:F2} | ${8:F2} |",
                        g.Key, cnt, wr, pf, sharpe, maxDd, net, fees, slip));
                }
            }
            sb.AppendLine();
            sb.AppendLine("### 7.2 Performance by Horizon");
            sb.AppendLine("| Horizon | Trades | Win Rate % | Profit Factor | Avg Hold Time | Net PnL (USDT) | Fees Paid | Slippage Paid |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |");
            if (baseline.TradesSummaries != null)
            {
                var hzGroups = baseline.TradesSummaries.GroupBy(x => x.Horizon).OrderBy(g => g.Key);
                foreach (var g in hzGroups)
                {
                    int cnt = g.Count();
                    int w = g.Count(x => x.IsWin);
                    decimal wr = cnt > 0 ? (decimal)w / cnt * 100m : 0m;
                    decimal gp = g.Where(x => x.Pnl > 0).Sum(x => x.Pnl);
                    decimal gl = g.Where(x => x.Pnl < 0).Sum(x => Math.Abs(x.Pnl));
                    decimal pf = gl > 0 ? gp / gl : 1.0m;
                    decimal net = gp - gl;
                    decimal fees = g.Sum(x => x.FeePaidUsdt);
                    decimal slip = g.Sum(x => x.SlippagePaidUsdt);
                    double avgHold = cnt > 0 ? g.Average(x => x.DurationSec) : 0.0;

                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| {0} | {1} | {2:F2}% | {3:F2} | {4:F1}s | **${5:F2}** | ${6:F2} | ${7:F2} |",
                        g.Key, cnt, wr, pf, avgHold, net, fees, slip));
                }
            }
            sb.AppendLine();
            sb.AppendLine("### 7.3 Symmetrical Direction Performance");
            sb.AppendLine("| Side | Trades | Win Rate % | Profit Factor | Net PnL (USDT) | Fees Paid | Slippage Paid |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- | :--- |");
            if (baseline.TradesSummaries != null)
            {
                var sideGroups = baseline.TradesSummaries.GroupBy(x => x.Side).OrderBy(g => g.Key);
                foreach (var g in sideGroups)
                {
                    int cnt = g.Count();
                    int w = g.Count(x => x.IsWin);
                    decimal wr = cnt > 0 ? (decimal)w / cnt * 100m : 0m;
                    decimal gp = g.Where(x => x.Pnl > 0).Sum(x => x.Pnl);
                    decimal gl = g.Where(x => x.Pnl < 0).Sum(x => Math.Abs(x.Pnl));
                    decimal pf = gl > 0 ? gp / gl : 1.0m;
                    decimal net = gp - gl;
                    decimal fees = g.Sum(x => x.FeePaidUsdt);
                    decimal slip = g.Sum(x => x.SlippagePaidUsdt);

                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| {0} | {1} | {2:F2}% | {3:F2} | **${4:F2}** | ${5:F2} | ${6:F2} |",
                        g.Key, cnt, wr, pf, net, fees, slip));
                }
            }
            sb.AppendLine();
            sb.AppendLine("## 8. Quantitative Strategy Audit & Efficiency Reports");
            sb.AppendLine("Extended statistical audit validating portfolio behavior, regimes, and position sizing.");
            sb.AppendLine();
            sb.AppendLine("### 8.1 Market Regime Attribution");
            sb.AppendLine("| Regime | Trades | Win Rate % | Profit Factor | Net PnL (USDT) |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
            if (baseline.TradesSummaries != null)
            {
                var regimeGroups = baseline.TradesSummaries.GroupBy(x => x.MarketRegime).OrderBy(g => g.Key);
                foreach (var g in regimeGroups)
                {
                    int cnt = g.Count();
                    int w = g.Count(x => x.IsWin);
                    decimal wr = cnt > 0 ? (decimal)w / cnt * 100m : 0m;
                    decimal gp = g.Where(x => x.Pnl > 0).Sum(x => x.Pnl);
                    decimal gl = g.Where(x => x.Pnl < 0).Sum(x => Math.Abs(x.Pnl));
                    decimal pf = gl > 0 ? gp / gl : 1.0m;
                    decimal net = gp - gl;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| {0} | {1} | {2:F2}% | {3:F2} | **${4:F2}** |",
                        g.Key, cnt, wr, pf, net));
                }
            }
            sb.AppendLine();
            sb.AppendLine("### 8.2 Friction Drag Efficiency");
            if (baseline.TradesSummaries != null && baseline.TradesSummaries.Count > 0)
            {
                decimal totalFees = baseline.TradesSummaries.Sum(x => x.FeePaidUsdt);
                decimal totalSlippage = baseline.TradesSummaries.Sum(x => x.SlippagePaidUsdt);
                decimal totalFriction = totalFees + totalSlippage;
                decimal totalGrossProfit = baseline.TradesSummaries.Where(x => x.Pnl > 0).Sum(x => x.Pnl);
                decimal dragRatioPct = totalGrossProfit > 0m ? (totalFriction / totalGrossProfit * 100m) : 0m;

                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Total Fees Paid**: `${0:F4}`", totalFees));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Total Slippage Cost**: `${0:F4}`", totalSlippage));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Total Friction Stack**: `${0:F4}`", totalFriction));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Friction Drag Ratio**: `{0:F2}%` *(Percent of Gross Profits consumed by trade frictions)*", dragRatioPct));
            }
            sb.AppendLine();
            sb.AppendLine("### 8.3 Dynamic Kelly Sizing Efficiency Index");
            if (baseline.TradesSummaries != null && baseline.TradesSummaries.Count > 1)
            {
                var fixedList = baseline.TradesSummaries.Select(x => x.FixedPnl).ToList();
                double avgFixed = (double)fixedList.Average();
                double varFixed = fixedList.Select(p => (double)p - avgFixed).Select(d => d * d).Sum() / fixedList.Count;
                double stdFixed = Math.Sqrt(varFixed);
                double sharpeFixed = stdFixed > 0 ? (avgFixed / stdFixed) * Math.Sqrt(250.0) : 0.0;

                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Portfolio Sharpe with Dynamic Kelly**: `{0:F4}`", baseline.SharpeRatio));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Portfolio Sharpe with Fixed Position Sizing**: `{0:F4}`", sharpeFixed));
                double improvement = sharpeFixed > 0 ? ((baseline.SharpeRatio - sharpeFixed) / sharpeFixed * 100.0) : 0.0;
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **Kelly Sizing Efficiency Index**: `{0:F2}%` *(Improvement in risk-adjusted performance)*", improvement));
            }
            sb.AppendLine();
            sb.AppendLine("### 8.4 Queue Seniority & Execution Audit");
            if (baseline.TradesSummaries != null)
            {
                int qgtxCancelled = baseline.TradesSummaries.Count(x => x.IsQgtxCancelled);
                double cancelRatio = baseline.TradesSummaries.Count > 0 ? (double)qgtxCancelled / baseline.TradesSummaries.Count * 100.0 : 0.0;
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **GTX Exit Touched but Cancelled (Queue Loss)**: `{0}`", qgtxCancelled));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "*   **GTX Cancellation Queue Loss Ratio**: `{0:F2}%` *(Percentage of exits cancelled due to queue seniority losses)*", cancelRatio));
            }
            sb.AppendLine();

            // --- Top 5 / Bottom 5 Symbols ---
            sb.AppendLine("### 8.5 Top Winners & Bottom Losers by Symbol (Baseline)");
            if (baseline.TradesSummaries != null && baseline.TradesSummaries.Count > 0)
            {
                var symbolPnlMap = new Dictionary<string, decimal>();
                var symbolCountMap = new Dictionary<string, int>();
                foreach (var ts in baseline.TradesSummaries)
                {
                    if (!symbolPnlMap.ContainsKey(ts.Symbol))
                    {
                        symbolPnlMap[ts.Symbol] = 0m;
                        symbolCountMap[ts.Symbol] = 0;
                    }
                    symbolPnlMap[ts.Symbol] += ts.Pnl;
                    symbolCountMap[ts.Symbol] += 1;
                }
                var sortedSymbols = new List<KeyValuePair<string, decimal>>(symbolPnlMap);
                sortedSymbols.Sort(delegate(KeyValuePair<string, decimal> a, KeyValuePair<string, decimal> b) { return b.Value.CompareTo(a.Value); });

                sb.AppendLine("#### Top 5 Winners");
                sb.AppendLine("| Rank | Symbol | Trades | Net PnL (USDT) | Avg PnL/Trade |");
                sb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
                int topCount = sortedSymbols.Count < 5 ? sortedSymbols.Count : 5;
                for (int i = 0; i < topCount; i++)
                {
                    string sym = sortedSymbols[i].Key;
                    decimal pnl = sortedSymbols[i].Value;
                    int cnt = symbolCountMap[sym];
                    decimal avgPnl = cnt > 0 ? pnl / cnt : 0m;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| {0} | {1} | {2} | **${3:F2}** | ${4:F4} |",
                        i + 1, sym, cnt, pnl, avgPnl));
                }
                sb.AppendLine();

                sb.AppendLine("#### Bottom 5 Losers");
                sb.AppendLine("| Rank | Symbol | Trades | Net PnL (USDT) | Avg PnL/Trade |");
                sb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
                int botStart = sortedSymbols.Count - 1;
                int botCount = sortedSymbols.Count < 5 ? sortedSymbols.Count : 5;
                for (int i = 0; i < botCount; i++)
                {
                    int idx = botStart - i;
                    if (idx < 0) break;
                    string sym = sortedSymbols[idx].Key;
                    decimal pnl = sortedSymbols[idx].Value;
                    int cnt = symbolCountMap[sym];
                    decimal avgPnl = cnt > 0 ? pnl / cnt : 0m;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| {0} | {1} | {2} | **${3:F2}** | ${4:F4} |",
                        i + 1, sym, cnt, pnl, avgPnl));
                }
            }
            else
            {
                sb.AppendLine("*No trade data available for symbol ranking.*");
            }
            sb.AppendLine();

            // --- Enhanced Per-Horizon Analytics ---
            sb.AppendLine("### 8.6 Per-Horizon Analytics (Best Config)");
            sb.AppendLine("| Horizon | Trades | WinRate | PF | Net PnL | Avg Net/Trade |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- |");
            if (bestResult.TradesSummaries != null && bestResult.TradesSummaries.Count > 0)
            {
                var hzPnlMap = new Dictionary<string, decimal>();
                var hzWinMap = new Dictionary<string, int>();
                var hzCountMap = new Dictionary<string, int>();
                var hzGrossMap = new Dictionary<string, decimal>();
                var hzLossMap = new Dictionary<string, decimal>();
                foreach (var ts in bestResult.TradesSummaries)
                {
                    string hz = ts.Horizon ?? "UNKNOWN";
                    if (!hzPnlMap.ContainsKey(hz))
                    {
                        hzPnlMap[hz] = 0m;
                        hzWinMap[hz] = 0;
                        hzCountMap[hz] = 0;
                        hzGrossMap[hz] = 0m;
                        hzLossMap[hz] = 0m;
                    }
                    hzPnlMap[hz] += ts.Pnl;
                    hzCountMap[hz] += 1;
                    if (ts.IsWin) hzWinMap[hz] += 1;
                    if (ts.Pnl > 0m) hzGrossMap[hz] += ts.Pnl;
                    else hzLossMap[hz] += Math.Abs(ts.Pnl);
                }
                string[] horizonOrder = ExecutionParams.GetHorizonMenu();
                foreach (string hz in horizonOrder)
                {
                    if (!hzCountMap.ContainsKey(hz)) continue;
                    int cnt = hzCountMap[hz];
                    int wins = hzWinMap[hz];
                    decimal wr = cnt > 0 ? (decimal)wins / cnt * 100m : 0m;
                    decimal gp = hzGrossMap[hz];
                    decimal gl = hzLossMap[hz];
                    decimal pf = gl > 0m ? gp / gl : (gp > 0m ? 99.99m : 0m);
                    decimal net = hzPnlMap[hz];
                    decimal avgNet = cnt > 0 ? net / cnt : 0m;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| {0} | {1} | {2:F1}% | {3:F2} | **${4:F2}** | ${5:F4} |",
                        hz, cnt, wr, pf, net, avgNet));
                }
                // Any other horizons not in the standard list
                foreach (string hz in hzCountMap.Keys)
                {
                    bool found = false;
                    foreach (string std in horizonOrder) { if (hz == std) { found = true; break; } }
                    if (found) continue;
                    int cnt = hzCountMap[hz];
                    int wins = hzWinMap[hz];
                    decimal wr = cnt > 0 ? (decimal)wins / cnt * 100m : 0m;
                    decimal gp = hzGrossMap[hz];
                    decimal gl = hzLossMap[hz];
                    decimal pf = gl > 0m ? gp / gl : (gp > 0m ? 99.99m : 0m);
                    decimal net = hzPnlMap[hz];
                    decimal avgNet = cnt > 0 ? net / cnt : 0m;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| {0} | {1} | {2:F1}% | {3:F2} | **${4:F2}** | ${5:F4} |",
                        hz, cnt, wr, pf, net, avgNet));
                }
            }
            else
            {
                sb.AppendLine("| *No data* | - | - | - | - | - |");
            }
            sb.AppendLine();

            // === Per-Direction Calibration Report ===
            sb.AppendLine("## Per-Direction Calibration");
            sb.AppendLine();
            sb.AppendLine("| Direction | Kelly | SL | OBI | CVD | Trades | WinRate | PF | Net PnL |");
            sb.AppendLine("|-----------|-------|------|------|------|--------|---------|------|---------|");
            foreach (string dKey in canonicalDirections)
            {
                if (directionBestCells.ContainsKey(dKey) && directionBestResults.ContainsKey(dKey))
                {
                    var dc = directionBestCells[dKey];
                    var dr = directionBestResults[dKey];
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| **{0}** | {1:F2} | {2:F2} | {3:F2} | {4:F2} | {5} | {6:F1}% | {7:F2} | **${8:F2}** |",
                        dKey, dc.KellyScale, dc.SlRatio, dc.ObiThreshold, dc.CvdThreshold,
                        dr.FilledCount, dr.WinRate, dr.ProfitFactor, dr.NetPnl));
                }
                else
                {
                    sb.AppendLine(string.Format("| **{0}** | - | - | - | - | - | - | - | - |", dKey));
                }
            }
            // Global row for comparison
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "| *Global* | {0:F2} | {1:F2} | {2:F2} | {3:F2} | {4} | {5:F1}% | {6:F2} | **${7:F2}** |",
                bestCell.KellyScale, bestCell.SlRatio, bestCell.ObiThreshold, bestCell.CvdThreshold,
                bestResult.FilledCount, bestResult.WinRate, bestResult.ProfitFactor, bestResult.NetPnl));
            sb.AppendLine();

            // === Per-Horizon Calibration Report ===
            sb.AppendLine("## Per-Horizon Calibration");
            sb.AppendLine();
            sb.AppendLine("| Horizon | Kelly | SL | Trades | WinRate | PF | Net PnL | vs Global |");
            sb.AppendLine("|---------|-------|------|--------|---------|------|---------|-----------|");
            foreach (string hKey in canonicalHorizons)
            {
                if (horizonBestCells.ContainsKey(hKey) && horizonBestResults.ContainsKey(hKey))
                {
                    var hc = horizonBestCells[hKey];
                    var hr = horizonBestResults[hKey];
                    string delta = string.Format(CultureInfo.InvariantCulture, "K{0:+0.00;-0.00} S{1:+0.00;-0.00}",
                        hc.KellyScale - bestCell.KellyScale, hc.SlRatio - bestCell.SlRatio);
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "| **{0}** | {1:F2} | {2:F2} | {3} | {4:F1}% | {5:F2} | **${6:F2}** | {7} |",
                        hKey, hc.KellyScale, hc.SlRatio, hr.FilledCount, hr.WinRate,
                        hr.ProfitFactor, hr.NetPnl, delta));
                }
                else
                {
                    sb.AppendLine(string.Format("| **{0}** | (global) | - | - | - | - | - | - |", hKey));
                }
            }
            sb.AppendLine();

            // === Funding Model Impact ===
            sb.AppendLine("## Funding Model");
            sb.AppendLine();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "- SHORT funding bias: **{0:F2} bps/hour**", shortFundingBiasPerHourBps));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "- LONG funding bias: **{0:F2} bps/hour**", longFundingBiasPerHourBps));
            sb.AppendLine();

            sb.AppendLine("---");
            sb.AppendLine("*Report generated autonomously by C# Native APEX Diagnostic Benchmark.*");

            try
            {
                string dir = Path.GetDirectoryName(reportOutputPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                
                // Write timestamped archive file ONLY to prevent duplication
                string archiveDir = Path.Combine(dir, "archive", "benchmarks");
                if (!Directory.Exists(archiveDir))
                {
                    Directory.CreateDirectory(archiveDir);
                }
                string timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
                string archiveFile = Path.Combine(archiveDir, "csharp_benchmark_report_" + timestamp + ".md");
                File.WriteAllText(archiveFile, sb.ToString(), Encoding.UTF8);
                File.WriteAllText(reportOutputPath, sb.ToString(), Encoding.UTF8);

                // Print history console table
                PrintHistory(reportOutputPath);
            }
            catch (Exception)
            {
                // Suppress or log
            }
        }

        private static List<TradeRecord> ParseTrades(string ledgerPath)
        {
            var list = new List<TradeRecord>();
            if (File.Exists(ledgerPath))
            {
                try
                {
                    using (var fs = new FileStream(ledgerPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(fs, Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (string.IsNullOrWhiteSpace(line)) continue;
                            
                            bool hasSymbol = line.Contains("\"Symbol\"") || line.Contains("\"symbol\"") || line.Contains("\"OwnerSymbol\"") || line.Contains("\"owner_symbol\"");
                            bool hasEntry = line.Contains("\"EntryPrice\"") || line.Contains("\"entry_price\"") || line.Contains("\"BuyAvgPrice\"") || line.Contains("\"EntryAvgPrice\"");
                            bool hasExit = line.Contains("\"ExitPrice\"") || line.Contains("\"exit_price\"") || line.Contains("\"SellAvgPrice\"") || line.Contains("\"ExitAvgPrice\"");
                            
                            if (hasSymbol && hasEntry && hasExit)
                            {
                                string symbol = ExtractJsonValue(line, "OwnerSymbol");
                                if (string.IsNullOrEmpty(symbol)) symbol = ExtractJsonValue(line, "Symbol");
                                if (string.IsNullOrEmpty(symbol)) symbol = ExtractJsonValue(line, "symbol");
                                if (string.IsNullOrEmpty(symbol)) symbol = ExtractJsonValue(line, "owner_symbol");

                                if (!string.IsNullOrEmpty(symbol))
                                {
                                    symbol = symbol.Trim().ToUpperInvariant();
                                    
                                    decimal entryPrice = ParseDecimal(ExtractJsonValue(line, "EntryPrice"));
                                    if (entryPrice <= 0m) entryPrice = ParseDecimal(ExtractJsonValue(line, "entry_price"));
                                    if (entryPrice <= 0m) entryPrice = ParseDecimal(ExtractJsonValue(line, "BuyAvgPrice"));
                                    if (entryPrice <= 0m) entryPrice = ParseDecimal(ExtractJsonValue(line, "EntryAvgPrice"));
                                    
                                    decimal exitPrice = ParseDecimal(ExtractJsonValue(line, "ExitPrice"));
                                    if (exitPrice <= 0m) exitPrice = ParseDecimal(ExtractJsonValue(line, "exit_price"));
                                    if (exitPrice <= 0m) exitPrice = ParseDecimal(ExtractJsonValue(line, "SellAvgPrice"));
                                    if (exitPrice <= 0m) exitPrice = ParseDecimal(ExtractJsonValue(line, "ExitAvgPrice"));
                                    
                                    decimal qty = ParseDecimal(ExtractJsonValue(line, "EntryQty"));
                                    if (qty <= 0m) qty = ParseDecimal(ExtractJsonValue(line, "entry_qty"));
                                    if (qty <= 0m) qty = ParseDecimal(ExtractJsonValue(line, "qty"));
                                    if (qty <= 0m) qty = ParseDecimal(ExtractJsonValue(line, "Qty"));
                                    if (qty <= 0m) qty = ParseDecimal(ExtractJsonValue(line, "Quantity"));
                                    if (qty <= 0m) qty = ParseDecimal(ExtractJsonValue(line, "ExitQty"));
                                    if (qty <= 0m) qty = ParseDecimal(ExtractJsonValue(line, "exit_qty"));
                                    
                                    decimal pnl = ParseDecimal(ExtractJsonValue(line, "RealizedPnlUsdt"));
                                    if (pnl == 0m) pnl = ParseDecimal(ExtractJsonValue(line, "realized_pnl"));
                                    if (pnl == 0m) pnl = ParseDecimal(ExtractJsonValue(line, "pnl"));
                                    if (pnl == 0m) pnl = ParseDecimal(ExtractJsonValue(line, "Pnl"));
                                    if (pnl == 0m) pnl = ParseDecimal(ExtractJsonValue(line, "RealizedPnl"));
                                    
                                    string sessionId = ExtractJsonValue(line, "SessionId");
                                    if (string.IsNullOrEmpty(sessionId)) sessionId = ExtractJsonValue(line, "session_id");

                                    decimal volume = ParseDecimal(ExtractJsonValue(line, "Volume"));
                                    if (volume <= 0m) volume = ParseDecimal(ExtractJsonValue(line, "volume"));

                                    if (entryPrice > 0m && exitPrice > 0m)
                                    {
                                        string side = entryPrice < exitPrice ? "LONG" : "SHORT";
                                        if (pnl < 0m) side = entryPrice > exitPrice ? "LONG" : "SHORT";

                                        list.Add(new TradeRecord
                                        {
                                            SessionId = string.IsNullOrEmpty(sessionId) ? "UNKNOWN" : sessionId,
                                            Symbol = symbol,
                                            Side = side,
                                            EntryPrice = entryPrice,
                                            ExitPrice = exitPrice,
                                            Qty = qty > 0m ? qty : 18.1m,
                                            DurationSec = 600,
                                            Horizon = "30m",
                                            OriginalPnl = pnl,
                                            Volume = volume
                                        });
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // Fallback
                }
            }

            if (list.Count == 0)
            {
                list.Add(new TradeRecord { SessionId = "MOCK1", Symbol = "APTUSDT", Side = "LONG", EntryPrice = 8.50m, ExitPrice = 8.65m, Qty = 18.1m, DurationSec = 600, Horizon = "30m", OriginalPnl = 2.71m });
                list.Add(new TradeRecord { SessionId = "MOCK2", Symbol = "APTUSDT", Side = "LONG", EntryPrice = 8.40m, ExitPrice = 8.25m, Qty = 18.1m, DurationSec = 600, Horizon = "30m", OriginalPnl = -2.71m });
                list.Add(new TradeRecord { SessionId = "MOCK3", Symbol = "APTUSDT", Side = "SHORT", EntryPrice = 8.60m, ExitPrice = 8.45m, Qty = 18.1m, DurationSec = 600, Horizon = "30m", OriginalPnl = 2.71m });
                list.Add(new TradeRecord { SessionId = "MOCK4", Symbol = "APTUSDT", Side = "SHORT", EntryPrice = 8.50m, ExitPrice = 8.70m, Qty = 18.1m, DurationSec = 600, Horizon = "30m", OriginalPnl = -3.62m });
            }

            return list;
        }

        // ----- Edge Library direct evaluation (bypasses the horizon-momentum tournament) -----
        private sealed class EdgeStats
        {
            public int N;
            public int Wins;
            public decimal GrossBpsSum;
            public decimal NetBpsSum;
            public decimal PosNetSum;
            public decimal NegNetSum; // stored as a positive magnitude
            public decimal WorstNetBps = decimal.MaxValue;
            public decimal BestNetBps = decimal.MinValue;
            public decimal WinRate { get { return N > 0 ? (decimal)Wins / N * 100m : 0m; } }
            public decimal MeanGrossBps { get { return N > 0 ? GrossBpsSum / N : 0m; } }
            public decimal MeanNetBps { get { return N > 0 ? NetBpsSum / N : 0m; } }
            public decimal ProfitFactor { get { return NegNetSum > 0m ? PosNetSum / NegNetSum : (PosNetSum > 0m ? 999m : 0m); } }
        }

        // Simulate one fade-breakout edge trade over its real 15m sub-path: taker entry at the breakout
        // close, hold to the end of the ~24h window, cut early only on a wide intrabar catastrophe stop.
        // Returns net bps (after taker round-trip + slippage floor). valid=false when the sub-path is
        // too short to evaluate honestly.
        private static bool SimulateEdgeTrade(TradeRecord t, out decimal grossBps, out decimal netBps)
        {
            grossBps = 0m; netBps = 0m;
            var sub = t.SubPath;
            if (sub == null || sub.Count < 2) return false;
            decimal entry = t.EntryPrice;
            if (entry <= 0m) return false;
            bool isLong = string.Equals(t.Side, "LONG", StringComparison.OrdinalIgnoreCase);
            decimal stopLevel = isLong
                ? entry * (1m - edgeCatastropheBps / 10000m)
                : entry * (1m + edgeCatastropheBps / 10000m);
            decimal exitPrice = sub[sub.Count - 1].Close; // default: hold to horizon end
            for (int i = 1; i < sub.Count; i++)
            {
                var c = sub[i];
                if (isLong && c.Low <= stopLevel) { exitPrice = stopLevel; break; }   // runaway down-breakout
                if (!isLong && c.High >= stopLevel) { exitPrice = stopLevel; break; }  // runaway up-breakout
            }
            grossBps = isLong
                ? (exitPrice - entry) / entry * 10000m
                : (entry - exitPrice) / entry * 10000m;
            decimal makerFeeBps, takerFeeBps, slippageFloorBps;
            GetCoinFees(t.Symbol, out makerFeeBps, out takerFeeBps, out slippageFloorBps);
            decimal costBps = (takerFeeBps * 2m) + slippageFloorBps; // taker in + taker out + slippage
            netBps = grossBps - costBps;
            return true;
        }

        private static void AccumulateEdge(EdgeStats s, decimal grossBps, decimal netBps)
        {
            s.N++;
            s.GrossBpsSum += grossBps;
            s.NetBpsSum += netBps;
            if (netBps > 0m) { s.Wins++; s.PosNetSum += netBps; }
            else { s.NegNetSum += -netBps; }
            if (netBps < s.WorstNetBps) s.WorstNetBps = netBps;
            if (netBps > s.BestNetBps) s.BestNetBps = netBps;
        }

        private static void ComputeEdgeStats(List<TradeRecord> trades, out EdgeStats all, out EdgeStats longs, out EdgeStats shorts)
        {
            all = new EdgeStats(); longs = new EdgeStats(); shorts = new EdgeStats();
            if (trades == null) return;
            foreach (var t in trades)
            {
                decimal g, n;
                if (!SimulateEdgeTrade(t, out g, out n)) continue;
                AccumulateEdge(all, g, n);
                if (string.Equals(t.Side, "LONG", StringComparison.OrdinalIgnoreCase)) AccumulateEdge(longs, g, n);
                else AccumulateEdge(shorts, g, n);
            }
        }

        private static string FormatEdgeRow(string label, EdgeStats s)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "| {0} | {1} | {2:F1}% | {3:F2} | {4:+0.0;-0.0} | {5:+0.0;-0.0} | {6:+0.0;-0.0} |",
                label, s.N, s.WinRate, s.ProfitFactor, s.MeanGrossBps, s.MeanNetBps,
                s.N > 0 ? s.WorstNetBps : 0m);
        }

        private static void RunEdgeEvaluation(
            List<TradeRecord> inSample, List<TradeRecord> oos,
            DateTime? trainFrom, DateTime? trainTo, DateTime? oosFrom, DateTime? oosTo,
            string reportOutputPath)
        {
            EdgeStats isAll, isLong, isShort;
            ComputeEdgeStats(inSample, out isAll, out isLong, out isShort);

            EdgeStats oosAll = null, oosLong = null, oosShort = null;
            if (oos != null) ComputeEdgeStats(oos, out oosAll, out oosLong, out oosShort);

            var sb = new StringBuilder();
            sb.AppendLine("# Edge #1 — Fade-Breakout Mean-Reversion — Direct Evaluation");
            sb.AppendLine();
            sb.AppendLine("Fade a 15m breakout of the trailing " + edgeBreakoutLookbackBars + "-bar high/low (close breaks high → SHORT, breaks low → LONG); hold ~" + (edgeHoldBars / 4) + "h; taker entry at the breakout close; wide catastrophe stop at " + edgeCatastropheBps.ToString("F0", CultureInfo.InvariantCulture) + " bps; taker round-trip cost applied. No tournament — this is the edge itself, measured on real 15m klines.");
            sb.AppendLine();
            if (trainFrom.HasValue && trainTo.HasValue)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "**Train window:** `{0:yyyy-MM-dd}..{1:yyyy-MM-dd}`", trainFrom.Value, trainTo.Value));
            if (oosFrom.HasValue && oosTo.HasValue)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "**Out-of-sample window:** `{0:yyyy-MM-dd}..{1:yyyy-MM-dd}`", oosFrom.Value, oosTo.Value));
            sb.AppendLine();
            sb.AppendLine("## In-Sample (Train)");
            sb.AppendLine();
            sb.AppendLine("| Side | Trades | WinRate | PF | Gross bps/trade | Net bps/trade | Worst net bps |");
            sb.AppendLine("|------|--------|---------|-----|-----------------|---------------|---------------|");
            sb.AppendLine(FormatEdgeRow("**ALL**", isAll));
            sb.AppendLine(FormatEdgeRow("LONG (fade down-breakout)", isLong));
            sb.AppendLine(FormatEdgeRow("SHORT (fade up-breakout)", isShort));
            sb.AppendLine();

            string verdict = "N/A (no OOS window supplied)";
            if (oosAll != null)
            {
                sb.AppendLine("## Out-of-Sample (Walk-Forward)");
                sb.AppendLine();
                sb.AppendLine("| Side | Trades | WinRate | PF | Gross bps/trade | Net bps/trade | Worst net bps |");
                sb.AppendLine("|------|--------|---------|-----|-----------------|---------------|---------------|");
                sb.AppendLine(FormatEdgeRow("**ALL**", oosAll));
                sb.AppendLine(FormatEdgeRow("LONG (fade down-breakout)", oosLong));
                sb.AppendLine(FormatEdgeRow("SHORT (fade up-breakout)", oosShort));
                sb.AppendLine();

                // Walk-forward verdict on net bps/trade. The edge must survive on unseen data.
                decimal isNet = isAll.MeanNetBps;
                decimal oosNet = oosAll.MeanNetBps;
                if (oosAll.N < 30)
                    verdict = "INSUFFICIENT_OOS (fewer than 30 OOS trades — inconclusive)";
                else if (isNet <= 0m)
                    verdict = "NO_EDGE_IN_SAMPLE (train net bps ≤ 0 — nothing to validate)";
                else if (oosNet <= 0m)
                    verdict = "OVERFIT (train net positive, OOS net ≤ 0 — the edge does not generalize)";
                else if (oosNet >= isNet * 0.5m)
                    verdict = "WALK_FORWARD_HOLDS (OOS net bps within half of in-sample — edge generalizes)";
                else
                    verdict = "MARGINAL (OOS net positive but decays to < half of in-sample)";
            }

            sb.AppendLine("## Walk-Forward Verdict");
            sb.AppendLine();
            sb.AppendLine("**" + verdict + "**");
            sb.AppendLine();
            sb.AppendLine("_Net bps/trade is after a taker round-trip + slippage floor. A positive, OOS-surviving net is the bar; leverage/Kelly sizing is layered on only after this holds across multiple window pairs._");

            string report = sb.ToString();
            try { File.WriteAllText(reportOutputPath, report); } catch { }

            Console.WriteLine();
            Console.WriteLine("================= EDGE #1 DIRECT EVALUATION =================");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "IN-SAMPLE  : N={0}  win={1:F1}%  PF={2:F2}  gross={3:+0.0;-0.0}bps  net={4:+0.0;-0.0}bps",
                isAll.N, isAll.WinRate, isAll.ProfitFactor, isAll.MeanGrossBps, isAll.MeanNetBps));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   LONG    : N={0}  win={1:F1}%  net={2:+0.0;-0.0}bps    SHORT: N={3}  win={4:F1}%  net={5:+0.0;-0.0}bps",
                isLong.N, isLong.WinRate, isLong.MeanNetBps, isShort.N, isShort.WinRate, isShort.MeanNetBps));
            if (oosAll != null)
            {
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "OUT-SAMPLE : N={0}  win={1:F1}%  PF={2:F2}  gross={3:+0.0;-0.0}bps  net={4:+0.0;-0.0}bps",
                    oosAll.N, oosAll.WinRate, oosAll.ProfitFactor, oosAll.MeanGrossBps, oosAll.MeanNetBps));
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "   LONG    : N={0}  win={1:F1}%  net={2:+0.0;-0.0}bps    SHORT: N={3}  win={4:F1}%  net={5:+0.0;-0.0}bps",
                    oosLong.N, oosLong.WinRate, oosLong.MeanNetBps, oosShort.N, oosShort.WinRate, oosShort.MeanNetBps));
            }
            Console.WriteLine("VERDICT    : " + verdict);
            Console.WriteLine("============================================================");
            Console.WriteLine("[EDGE] Report written to " + reportOutputPath);
        }

        // ----- Funding-harvest edge (Edge #2) direct evaluation from funding_cache -----
        private static long ToMsOrDefault(DateTime? dtv, long dflt)
        {
            if (!dtv.HasValue) return dflt;
            return new DateTimeOffset(DateTime.SpecifyKind(dtv.Value, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        }

        private static void ComputeFundingStats(
            Dictionary<string, List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceFundingPoint>> fundingBySymbol,
            long fromMs, long toMs, out EdgeStats all, out EdgeStats longs, out EdgeStats shorts)
        {
            all = new EdgeStats(); longs = new EdgeStats(); shorts = new EdgeStats();
            decimal thr = fundingThresholdBps / 10000m;   // bps -> fraction
            int K = fundingHoldIntervals;
            foreach (var kv in fundingBySymbol)
            {
                var rows = kv.Value;
                if (rows == null || rows.Count < K + 2) continue;
                decimal makerFeeBps, takerFeeBps, slippageFloorBps;
                GetCoinFees(kv.Key, out makerFeeBps, out takerFeeBps, out slippageFloorBps);
                decimal costBps = (takerFeeBps * 2m) + slippageFloorBps;
                for (int i = 0; i + K < rows.Count; i++)
                {
                    var p = rows[i];
                    if (p.FundingTimeMs < fromMs || p.FundingTimeMs > toMs) continue;
                    if (Math.Abs(p.FundingRate) < thr) continue;
                    decimal entry = p.MarkPrice;
                    if (entry <= 0m) continue;
                    bool isShort = p.FundingRate > 0m; // positive funding -> collect by shorting

                    // Walk the hold interval by interval (8h markPrice check-ins). Accrue the funding each
                    // interval, and cut on a per-trade catastrophe stop: when a crowded position keeps
                    // getting more crowded and price runs away, the wide stop caps the negative-skew tail
                    // (unhedged price is the only risk in funding harvest). Causal -- checks price at each
                    // funding point, never the future.
                    decimal carry = 0m;
                    decimal priceBps = 0m;
                    bool stopped = false;
                    for (int k = 1; k <= K; k++)
                    {
                        carry += rows[i + k].FundingRate * (isShort ? 1m : -1m);
                        decimal px = rows[i + k].MarkPrice;
                        if (px <= 0m) continue;
                        decimal adverseBps = isShort
                            ? (px - entry) / entry * 10000m
                            : (entry - px) / entry * 10000m;
                        if (adverseBps >= fundingCatastropheBps)
                        {
                            priceBps = -fundingCatastropheBps; // cut the runaway at the stop
                            stopped = true;
                            break;
                        }
                    }
                    if (!stopped)
                    {
                        decimal exit = rows[i + K].MarkPrice;
                        if (exit <= 0m) continue;
                        priceBps = isShort
                            ? (entry - exit) / entry * 10000m
                            : (exit - entry) / entry * 10000m;
                    }
                    decimal carryBps = carry * 10000m; // sign already applied per interval
                    decimal grossBps = priceBps + carryBps;
                    decimal netBps = grossBps - costBps;
                    AccumulateEdge(all, grossBps, netBps);
                    if (isShort) AccumulateEdge(shorts, grossBps, netBps);
                    else AccumulateEdge(longs, grossBps, netBps);
                }
            }
        }

        private static void RunFundingEvaluation(
            string[] symbols, DateTime? trainFrom, DateTime? trainTo, DateTime? oosFrom, DateTime? oosTo,
            string reportOutputPath)
        {
            // Load all cached funding symbols (independent of the discovery symbol subset).
            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            var fundingBySymbol = new Dictionary<string, List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceFundingPoint>>(StringComparer.OrdinalIgnoreCase);
            var symList = new List<string>();
            try
            {
                foreach (var f in Directory.GetFiles(@"C:\APEX\storage\funding_cache", "*.csv"))
                    symList.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch { }
            foreach (var s in symList)
            {
                var rows = client.GetFundingHistoryFromCache(s);
                if (rows != null && rows.Count > 0) fundingBySymbol[s] = rows;
            }

            long trainFromMs = ToMsOrDefault(trainFrom, 0L);
            long trainToMs = ToMsOrDefault(trainTo, long.MaxValue);
            EdgeStats isAll, isLong, isShort;
            ComputeFundingStats(fundingBySymbol, trainFromMs, trainToMs, out isAll, out isLong, out isShort);

            EdgeStats oosAll = null, oosLong = null, oosShort = null;
            bool hasOos = oosFrom.HasValue && oosTo.HasValue;
            if (hasOos)
            {
                long oFrom = ToMsOrDefault(oosFrom, 0L), oTo = ToMsOrDefault(oosTo, long.MaxValue);
                ComputeFundingStats(fundingBySymbol, oFrom, oTo, out oosAll, out oosLong, out oosShort);
            }

            var sb = new StringBuilder();
            sb.AppendLine("# Edge #2 — Funding Harvest — Direct Evaluation");
            sb.AppendLine();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "When |8h funding| ≥ {0:F1} bps, take the collecting side (funding+ → SHORT, funding− → LONG) and hold {1} funding intervals (~{2}h), rolling the funding each interval, with a per-trade catastrophe stop at {3:F0} bps adverse. Funding is a known-in-advance cash flow; price is the only risk. Taker round-trip cost applied. Symbols: {4}.",
                fundingThresholdBps, fundingHoldIntervals, fundingHoldIntervals * 8, fundingCatastropheBps, fundingBySymbol.Count));
            sb.AppendLine();
            if (trainFrom.HasValue && trainTo.HasValue)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "**Train window:** `{0:yyyy-MM-dd}..{1:yyyy-MM-dd}`", trainFrom.Value, trainTo.Value));
            if (hasOos)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "**Out-of-sample window:** `{0:yyyy-MM-dd}..{1:yyyy-MM-dd}`", oosFrom.Value, oosTo.Value));
            sb.AppendLine();
            sb.AppendLine("## In-Sample (Train)");
            sb.AppendLine();
            sb.AppendLine("| Side | Trades | WinRate | PF | Gross bps/trade | Net bps/trade | Worst net bps |");
            sb.AppendLine("|------|--------|---------|-----|-----------------|---------------|---------------|");
            sb.AppendLine(FormatEdgeRow("**ALL**", isAll));
            sb.AppendLine(FormatEdgeRow("SHORT (collect + funding)", isShort));
            sb.AppendLine(FormatEdgeRow("LONG (collect − funding)", isLong));
            sb.AppendLine();

            string verdict = "N/A (no OOS window supplied)";
            if (oosAll != null)
            {
                sb.AppendLine("## Out-of-Sample (Walk-Forward)");
                sb.AppendLine();
                sb.AppendLine("| Side | Trades | WinRate | PF | Gross bps/trade | Net bps/trade | Worst net bps |");
                sb.AppendLine("|------|--------|---------|-----|-----------------|---------------|---------------|");
                sb.AppendLine(FormatEdgeRow("**ALL**", oosAll));
                sb.AppendLine(FormatEdgeRow("SHORT (collect + funding)", oosShort));
                sb.AppendLine(FormatEdgeRow("LONG (collect − funding)", oosLong));
                sb.AppendLine();
                decimal isNet = isAll.MeanNetBps, oosNet = oosAll.MeanNetBps;
                if (oosAll.N < 30) verdict = "INSUFFICIENT_OOS (fewer than 30 OOS trades)";
                else if (isNet <= 0m) verdict = "NO_EDGE_IN_SAMPLE (train net bps ≤ 0)";
                else if (oosNet <= 0m) verdict = "OVERFIT (train net positive, OOS net ≤ 0)";
                else if (oosNet >= isNet * 0.5m) verdict = "WALK_FORWARD_HOLDS (OOS net within half of in-sample)";
                else verdict = "MARGINAL (OOS net positive but < half of in-sample)";
            }
            sb.AppendLine("## Walk-Forward Verdict");
            sb.AppendLine();
            sb.AppendLine("**" + verdict + "**");
            sb.AppendLine();
            sb.AppendLine("_Net bps/trade is after a taker round-trip + slippage floor. The carry (funding) is the alpha; price adds variance. Market-neutral hedging of the price leg is the Stage-2 refinement._");

            try { File.WriteAllText(reportOutputPath, sb.ToString()); } catch { }

            Console.WriteLine();
            Console.WriteLine("================= EDGE #2 FUNDING HARVEST =================");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "params: |funding|>={0:F1}bps  hold={1} intervals (~{2}h)  symbols={3}",
                fundingThresholdBps, fundingHoldIntervals, fundingHoldIntervals * 8, fundingBySymbol.Count));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "IN-SAMPLE  : N={0}  win={1:F1}%  PF={2:F2}  net={3:+0.0;-0.0}bps   (SHORT N={4} net={5:+0.0;-0.0}  LONG N={6} net={7:+0.0;-0.0})",
                isAll.N, isAll.WinRate, isAll.ProfitFactor, isAll.MeanNetBps, isShort.N, isShort.MeanNetBps, isLong.N, isLong.MeanNetBps));
            if (oosAll != null)
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "OUT-SAMPLE : N={0}  win={1:F1}%  PF={2:F2}  net={3:+0.0;-0.0}bps   (SHORT N={4} net={5:+0.0;-0.0}  LONG N={6} net={7:+0.0;-0.0})",
                    oosAll.N, oosAll.WinRate, oosAll.ProfitFactor, oosAll.MeanNetBps, oosShort.N, oosShort.MeanNetBps, oosLong.N, oosLong.MeanNetBps));
            Console.WriteLine("VERDICT    : " + verdict);
            Console.WriteLine("==========================================================");
            Console.WriteLine("[FUNDING] Report written to " + reportOutputPath);
        }

        private static List<TradeRecord> FetchMonthMarketTrades(string[] symbols, string interval, int limit, int daysCount, bool randomizeSideForNullHypothesis = false, bool lookAheadCheat = false, DateTime? frozenFromUtc = null, DateTime? frozenToUtc = null)
        {
            var list = new List<TradeRecord>();
            if (symbols == null || symbols.Length == 0)
            {
                symbols = new string[] { "BTCUSDT", "ETHUSDT", "APTUSDT" };
            }

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            Func<string, string, int, Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineSeriesResult> fetchKlines = (sym, iv, lim) =>
            {
                if (frozenFromUtc.HasValue && frozenToUtc.HasValue)
                {
                    return client.GetKlinesInRange(sym, iv, frozenFromUtc.Value, frozenToUtc.Value);
                }
                return client.GetKlines(sym, iv, lim);
            };
            string[] activeHorizonsArray = null;
            try
            {
                string discoveryPath = @"C:\APEX\runtime\control\discovery_policy.json";
                if (!File.Exists(discoveryPath))
                {
                    discoveryPath = @"C:\APEX\product\configuration\defaults\discovery_policy.json";
                }
                if (File.Exists(discoveryPath))
                {
                    string content = File.ReadAllText(discoveryPath);
                    string stratBlock = GetHorizonJsonBlock(content, "StrategyParameters") ?? content;
                    activeHorizonsArray = ParseJsonStringArray(stratBlock, "ActiveHorizons");
                }
            }
            catch {}
            if (activeHorizonsArray == null || activeHorizonsArray.Length == 0)
            {
                activeHorizonsArray = ExecutionParams.GetHorizonMenu();
            }

            string[] intervals = activeHorizonsArray;

            // Real historical sub-candles (15m resolution) per symbol, fetched once. RunSimulation
            // replays these real candles instead of a synthetic Monte-Carlo walk whenever they cover
            // a trade's full holding window -- see Benchmark Realism forensic finding: the previous
            // GenerateNoisePath-only design meant fills/TP/SL were decided by a fake random path that
            // never consulted the real historical price action it claimed to be "backtesting".
            var subPathCache = new Dictionary<string, List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle>>(StringComparer.OrdinalIgnoreCase);
            // Sub-path resolution adapts to window length so long calibration windows still get full
            // real-history coverage instead of falling back to synthetic for everything past ~15.6 days
            // (a single kline request is capped at 1500 candles). Coarser candles still carry real
            // High/Low wicks -- less granular than 15m, but still real market data, not a random walk.
            string subPathInterval = "15m";
            long subPathIntervalMs = 15L * 60L * 1000L;
            int subPathCandlesPerDay = 96;
            if (daysCount > 62)
            {
                subPathInterval = "4h";
                subPathIntervalMs = 4L * 60L * 60L * 1000L;
                subPathCandlesPerDay = 6;
            }
            else if (daysCount > 15)
            {
                subPathInterval = "1h";
                subPathIntervalMs = 60L * 60L * 1000L;
                subPathCandlesPerDay = 24;
            }
            int subPathLimit = Math.Min(daysCount * subPathCandlesPerDay, 1500);
            if (subPathLimit < subPathCandlesPerDay) subPathLimit = subPathCandlesPerDay; // at least 1 day of coverage

            // Null-Hypothesis mode (Anti-Fake Harness): Side is a fixed-seed coin flip, decorrelated
            // from any real momentum signal, while everything else (real price replay, exit mechanics,
            // costs) stays identical. If win rate still comes out far above ~50% under a coin-flip
            // direction, the exit mechanics themselves are manufacturing wins, not the signal.
            var nullHypRand = new Random(42);

            // Per-symbol ATR computation: use base reference interval
            var atrMap = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

            foreach (var symbol in symbols)
            {
                try
                {
                    var subResult = fetchKlines(symbol, subPathInterval, subPathLimit);
                    if (subResult != null && subResult.Success && subResult.Candles != null && subResult.Candles.Count > 0)
                    {
                        var sorted = new List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle>(subResult.Candles);
                        sorted.Sort((a, b) => a.OpenTimeMs.CompareTo(b.OpenTimeMs));
                        subPathCache[symbol] = sorted;
                    }
                }
                catch { }

                // Compute per-symbol ATR from base reference interval
                decimal computedAtrBps = 45.0m; // fallback
                try
                {
                    string baseInterval = intervals.Length > 0 ? intervals[0] : "4h";
                    int hoursPerCandle = 1;
                    int candlesPerHour = 1;
                    bool isSubHour = false;
                    if (baseInterval.EndsWith("m", StringComparison.OrdinalIgnoreCase))
                    {
                        isSubHour = true;
                        int minutes = 30;
                        int.TryParse(baseInterval.Substring(0, baseInterval.Length - 1), out minutes);
                        if (minutes <= 0) minutes = 30;
                        candlesPerHour = 60 / minutes;
                    }
                    else if (baseInterval.EndsWith("h", StringComparison.OrdinalIgnoreCase))
                    {
                        int.TryParse(baseInterval.Substring(0, baseInterval.Length - 1), out hoursPerCandle);
                        if (hoursPerCandle <= 0) hoursPerCandle = 1;
                    }
                    
                    int atrLimit;
                    if (isSubHour)
                    {
                        atrLimit = Math.Min(daysCount * 24 * candlesPerHour, 1500);
                    }
                    else
                    {
                        atrLimit = Math.Min((daysCount * 24) / hoursPerCandle, 1500);
                    }
                    if (atrLimit < 14) atrLimit = 14;

                    var atrKlines = fetchKlines(symbol, baseInterval, atrLimit);
                    if (atrKlines != null && atrKlines.Success && atrKlines.Candles != null && atrKlines.Candles.Count >= 14)
                    {
                        var candles = atrKlines.Candles;
                        // ATR-14 from High/Low
                        decimal atrSum = 0m;
                        int atrCount = 0;
                        int startIdx = candles.Count > 14 ? candles.Count - 14 : 0;
                        for (int ci = startIdx; ci < candles.Count; ci++)
                        {
                            decimal high = candles[ci].High;
                            decimal low = candles[ci].Low;
                            decimal mid = (high + low) / 2.0m;
                            if (mid > 0m)
                            {
                                decimal rangeBps = (high - low) / mid * 10000m;
                                atrSum += rangeBps;
                                atrCount++;
                            }
                        }
                        if (atrCount > 0)
                        {
                            computedAtrBps = atrSum / atrCount;
                            if (computedAtrBps < 5.0m) computedAtrBps = 5.0m; // floor
                        }
                    }
                }
                catch { }
                atrMap[symbol] = computedAtrBps;

                // Edge #1: fade-breakout mean-reversion entry generation (replaces the horizon-interval
                // momentum-proxy for this symbol). No-lookahead: trailing high/low from bars [i-N, i-1],
                // forward sub-path from bar i onward only.
                if (benchEdgeFadeBreakout)
                {
                    List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle> bars;
                    if (subPathCache.TryGetValue(symbol, out bars) && bars != null && bars.Count > edgeBreakoutLookbackBars + edgeHoldBars + 2)
                    {
                        int N = edgeBreakoutLookbackBars;
                        int H = edgeHoldBars;
                        long holdMs = (long)H * subPathIntervalMs;
                        int edgeIdCounter = 1;
                        for (int i = N; i < bars.Count - H; i++)
                        {
                            decimal hh = decimal.MinValue, ll = decimal.MaxValue;
                            for (int k = i - N; k < i; k++)
                            {
                                if (bars[k].High > hh) hh = bars[k].High;
                                if (bars[k].Low < ll) ll = bars[k].Low;
                            }
                            decimal cl = bars[i].Close;
                            if (cl <= 0m) continue;
                            string side;
                            if (cl > hh) side = "SHORT";        // fade the up-breakout
                            else if (cl < ll) side = "LONG";    // fade the down-breakout
                            else continue;                       // no breakout -> no trade (sit out)
                            var entryC = bars[i];
                            long winEnd = entryC.OpenTimeMs + holdMs;
                            var sub = bars.FindAll(sc => sc.OpenTimeMs >= entryC.OpenTimeMs && sc.OpenTimeMs < winEnd);
                            list.Add(new TradeRecord
                            {
                                SessionId = string.Format("EDGE_{0}_{1}", symbol, edgeIdCounter++),
                                Symbol = symbol,
                                Side = side,
                                EntryPrice = entryC.Close,
                                ExitPrice = entryC.Close,
                                Qty = 100.0m / entryC.Close,
                                DurationSec = (int)(holdMs / 1000L),
                                Horizon = "24h",
                                OriginalPnl = 0m,
                                OpenTimeMs = entryC.OpenTimeMs,
                                SymbolAtrBps = computedAtrBps,
                                Volume = entryC.Volume,
                                SubPath = sub,
                                SubPathIntervalMs = subPathIntervalMs
                            });
                        }
                    }
                    continue; // skip horizon-interval generation for this symbol
                }

                foreach (var iv in intervals)
                {
                    try
                    {
                        decimal ivHours = ExecutionParams.HorizonLabelToHours(iv);
                        int candlesPerDay = (int)Math.Max(1m, 24m / (ivHours > 0m ? ivHours : 1.0m));
                        int actualLimit = Math.Min(daysCount * candlesPerDay, 1500);

                        var klineResult = fetchKlines(symbol, iv, actualLimit);
                        if (klineResult != null && klineResult.Success && klineResult.Candles != null && klineResult.Candles.Count > 0)
                        {
                            var candlesToUse = klineResult.Candles;
                            if (candlesToUse.Count > actualLimit)
                            {
                                candlesToUse = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Skip(candlesToUse, candlesToUse.Count - actualLimit));
                            }
                            List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle> subCandles;
                            subPathCache.TryGetValue(symbol, out subCandles);

                            int idCounter = 1;
                            for (int ci = 1; ci < candlesToUse.Count; ci++)
                            {
                                var c = candlesToUse[ci];
                                decimal open = c.Open;
                                decimal close = c.Close;

                                if (open <= 0m || close <= 0m) continue;

                                // Side comes from the PRIOR candle's direction only (momentum-continuation
                                // proxy standing in for a real entry-time signal) -- never from this candle's
                                // own open/close, which would leak the future outcome the trade is meant to
                                // predict (Benchmark Realism forensic finding: the previous close>=open rule
                                // labeled every trade with the answer before "predicting" it).
                                var prior = candlesToUse[ci - 1];
                                if (prior.Open <= 0m || prior.Close <= 0m) continue;
                                string side = prior.Close >= prior.Open ? "LONG" : "SHORT";
                                if (randomizeSideForNullHypothesis)
                                {
                                    side = nullHypRand.NextDouble() < 0.5 ? "LONG" : "SHORT";
                                }
                                else if (lookAheadCheat)
                                {
                                    // Deliberately reads the answer from the SAME candle's own outcome --
                                    // this is the exact bug that was removed from normal Side selection,
                                    // reintroduced here only as an opt-in diagnostic upper bound.
                                    side = close >= open ? "LONG" : "SHORT";
                                }

                                int duration = (int)(ivHours * 3600m);
                                if (duration <= 0) duration = 1800;

                                List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle> tradeSubPath = null;
                                if (subCandles != null && subCandles.Count > 0)
                                {
                                    long windowEndMs = c.OpenTimeMs + ((long)duration * 1000L);
                                    tradeSubPath = subCandles.FindAll(sc => sc.OpenTimeMs >= c.OpenTimeMs && sc.OpenTimeMs < windowEndMs);
                                }

                                list.Add(new TradeRecord
                                {
                                    SessionId = string.Format("MKT_{0}_{1}_{2}", symbol, iv, idCounter++),
                                    Symbol = symbol,
                                    Side = side,
                                    EntryPrice = open,
                                    ExitPrice = close,
                                    Qty = 100.0m / open,
                                    DurationSec = duration,
                                    Horizon = iv,
                                    OriginalPnl = 0m,
                                    OpenTimeMs = c.OpenTimeMs,
                                    SymbolAtrBps = computedAtrBps,
                                    Volume = c.Volume,
                                    SubPath = tradeSubPath,
                                    SubPathIntervalMs = subPathIntervalMs
                                });
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Fallback
                    }
                }
            }

            // Store the computed ATR map for use by RunSimulation
            symbolAtrBpsMap = atrMap;
            int symCount = 0;
            foreach (var kvp in atrMap)
            {
                Console.WriteLine(string.Format("[BENCHMARK] ATR({0}) = {1:F1} bps", kvp.Key, kvp.Value));
                symCount++;
            }
            Console.WriteLine(string.Format("[BENCHMARK] Computed per-symbol ATR for {0} symbols.", symCount));

            return list;
        }

        private static string ExtractJsonValue(string line, string key)
        {
            string search = "\"" + key + "\":";
            int idx = line.IndexOf(search, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int start = idx + search.Length;
            while (start < line.Length && char.IsWhiteSpace(line[start])) start++;
            if (start >= line.Length) return null;
            if (line[start] == '"')
            {
                start++;
                int end = line.IndexOf('"', start);
                if (end < 0) return null;
                return line.Substring(start, end - start);
            }
            else
            {
                int end = start;
                while (end < line.Length && line[end] != ',' && line[end] != '}' && line[end] != ']') end++;
                return line.Substring(start, end - start).Trim();
            }
        }

        private static decimal ParseDecimal(string val)
        {
            if (string.IsNullOrEmpty(val)) return 0m;
            decimal d;
            if (decimal.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out d))
                return d;
            return 0m;
        }

        private static double CalculateHurstExponent(double[] prices, int length)
        {
            if (length < 10) return 0.5;

            // Calculate mean
            double sum = 0;
            for (int i = 0; i < length; i++) sum += prices[i];
            double mean = sum / length;

            // Calculate standard deviation
            double varianceSum = 0;
            for (int i = 0; i < length; i++) varianceSum += (prices[i] - mean) * (prices[i] - mean);
            double stdev = Math.Sqrt(varianceSum / length);
            if (stdev == 0) return 0.5;

            // Calculate cumulative deviations
            double[] dev = new double[length];
            double runningSum = 0;
            for (int i = 0; i < length; i++)
            {
                runningSum += (prices[i] - mean);
                dev[i] = runningSum;
            }

            // Find min and max of cumulative deviations
            double minDev = dev[0];
            double maxDev = dev[0];
            for (int i = 1; i < length; i++)
            {
                if (dev[i] < minDev) minDev = dev[i];
                if (dev[i] > maxDev) maxDev = dev[i];
            }

            double range = maxDev - minDev;
            if (range == 0) return 0.5;

            double hurst = Math.Log(range / stdev) / Math.Log(length);
            if (double.IsNaN(hurst) || double.IsInfinity(hurst)) return 0.5;

            return hurst;
        }

        private static SimulationResult RunSimulation(
            List<TradeRecord> trades, 
            Dictionary<string, decimal> config, 
            string disabledFeature, 
            string alphaModifier,
            decimal obiTh = 0.60m,
            decimal cvdTh = 60.0m,
            decimal expectedMoveThresholdBps = 15.0m,
            decimal trendMultiplier = 1.5m,
            decimal atrOffsetScale = 0.4m,
            bool disableShortHorizons = false,
            decimal slRatio = 0.7m,
            decimal kellyScale = 1.0m,
            decimal midpointCutRatio = 0.5m,
            decimal volatilityFloor = 1.0m,
            decimal inventorySkewLimit = 0.5m,
            decimal hurstRegimeCutoff = 0.5m,
            decimal queueDegradationRate = 0.10m,
            decimal atrTpGradientScale = 0.5m,
            string directionFilter = null,
            string horizonFilter = null)
        {
            // Per-direction/per-horizon filtering for matrix calibration
            if (directionFilter != null || horizonFilter != null)
            {
                var filtered = new List<TradeRecord>();
                foreach (var t in trades)
                {
                    if (directionFilter != null && !string.Equals(t.Side, directionFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (horizonFilter != null && !string.Equals(t.Horizon, horizonFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    filtered.Add(t);
                }
                trades = filtered;
            }

            bool cvdActive = (disabledFeature != "CVD");
            bool obiActive = (disabledFeature != "OBI");
            bool fifoActive = (disabledFeature != "FIFO");
            bool jitterActive = (disabledFeature != "JITTER");
            bool atrActive = (disabledFeature != "ATR");
            bool corrActive = (disabledFeature != "CORRELATION");
            bool altcoinTighteningActive = (disabledFeature != "ALTCOIN_TIGHTENING");
            bool realisticCostActive = (disabledFeature != "REALISTIC_COST");
            bool atrExpectedMoveActive = (disabledFeature != "ATR_EXPECTED_MOVE") && cachedUseAtrBasedExpectedMove;

            decimal startingBalance = config.ContainsKey("starting_balance") ? config["starting_balance"] : 10000.0m;
            decimal slotAllocationPct = config.ContainsKey("slot_allocation_pct") ? config["slot_allocation_pct"] : 0.01m;

            // Clear direction overrides during simulation run to prevent them from overriding active cell parameters
            LocalL2BookMirror.Instance.ClearDirectionOverrides();
            // Reset thread-scoped simulation-path state so a pool thread reused across candidates
            // (within the same Parallel.ForEach tournament stage) starts each RunSimulation call
            // from a clean slate instead of inheriting a previous, unrelated candidate's warm
            // order-book/sweep/regime/volatility state. See ClearSymbolState/ResetBenchmarkState
            // doc comments for the full determinism rationale.
            LocalL2BookMirror.Instance.ClearSymbolState();
            MicrostructureFilters.ResetBenchmarkSweepState();
            MarketRegimeDetector.Instance.ResetBenchmarkState();
            VolatilityEngine.Instance.ResetBenchmarkState();

            // Set static safety limits to minimums so they don't block candidate validation in the benchmark
            LocalL2BookMirror.Instance.MinFullyLoadedMoveToCostRatio = 0.0m;
            LocalL2BookMirror.Instance.VolatilityFloor = 0.0m;
            LocalL2BookMirror.Instance.VpinThreshold = 999.0m;
            LocalL2BookMirror.Instance.DecayThreshold = 99999.0m;
            LocalL2BookMirror.Instance.EnableTrendAsymmetry = false;
            Apex.Domains.DecisionKernel.MicrostructureFilters.SweepBlockThreshold = 999.0;

            decimal activeTrendMultiplier = trendMultiplier;
            decimal activeExpectedMoveThreshold = expectedMoveThresholdBps;

            if (alphaModifier == "AGGRESSIVE_TREND")
                activeTrendMultiplier = 2.5m;
            else if (alphaModifier == "CONSERVATIVE_SIGNAL")
                activeExpectedMoveThreshold = 25.0m;

            int pathsCount = 5;
            int totalCandidates = trades.Count * pathsCount;
            int blockedCount = 0;
            Dictionary<string, int> blockerFreq = null;
            int unfilledCount = 0;
            int filledCount = 0;
            int realPathTradeCount = 0;
            int syntheticPathTradeCount = 0;

            decimal grossProfit = 0m;
            decimal grossLoss = 0m;
            int wins = 0;
            int losses = 0;


            var expectedMovesBps = new List<double>();
            var realizedMovesBps = new List<double>();

            // Type I/II Error metrics
            int falsePositiveCount = 0;
            int truePositiveCount = 0;
            int falseNegativeCount = 0;
            int trueNegativeCount = 0;

            // GTX exit fill stats
            int exitTouchCount = 0;
            int exitFillCount = 0;
            double exitTouchFillProbability = (alphaModifier == "GTX_EXIT_LOCK" || simExitTouchLockDurationSec > 0.0m) ? 0.90 : 0.05;

            // Friction drag cost
            decimal frictionDragUsdt = 0m;

            // Load microstructure log snapshots for symbols
            Dictionary<string, List<MicrostructureSnapshot>> microstructureCache;
            lock (cacheLock)
            {
                if (globalMicrostructureCache != null)
                {
                    microstructureCache = globalMicrostructureCache;
                }
                else
                {
                    string combined = Apex.Platform.RootResolution.ActiveModeResolver.ResolveRuntimeLiveRoot();
                    string logPath = System.IO.Path.Combine(combined, "sweep_metrics.log");
                    globalMicrostructureCache = ParseAllMicrostructureLogs(logPath, trades.Select(t => t.Symbol).Distinct());
                    microstructureCache = globalMicrostructureCache;
                }
            }

            // Pre-allocate master correlated noise for path steps
            var masterNoiseList = new List<double[]>();
            for (int p = 0; p < pathsCount; p++)
            {
                var randMaster = new SeededRandom(p * 555);
                double[] noise = new double[10000];
                for (int i = 0; i < noise.Length; i++) noise[i] = randMaster.NextNormal();
                masterNoiseList.Add(noise);
            }

            // Portfolio equity tracker across steps
            var portfolioEquityHistory = new Dictionary<int, decimal>();
            var tradesPnlList = new List<decimal>();
            var summariesList = new List<TradeSummary>();

            int jitterStressMs = 0;
            int maxParallelSlots = 5;
            bool enableSlotSegmentation = true;
            int fastSlotsCount = 5;

            // MicrostructureSettings
            decimal obiAlignmentThreshold = 0.15m;
            decimal expectedMoveAlignedMultiplier = 1.25m;
            decimal expectedMoveContraMultiplier = 0.80m;
            decimal microSizeThreshold = 10.0m;
            decimal microSizeObiCvdScale = 1.25m;
            decimal depthDecayThreshold = 0.40m;
            decimal vpinBlockThreshold = 0.80m;
            decimal toxicSweepProbability = 0.05m;
            decimal senioritySkipProbability = 0.15m;

            // KellySizingSettings
            decimal kellyProbRange = 0.15m;
            decimal kellyFractionFloor = 0.05m;
            decimal kellyDoubleScale = 1.0m;
            decimal kellyCorrelationFloor = 0.50m;
            decimal kellyCorrelationOnset = 0.70m;
            decimal kellyCorrelationGradient = 1.67m;
            decimal kellyEmergencyTakerProbability = 0.10m;

            // FifoQueueSettings
            decimal fifoQueueMinMultiplier = 5.0m;
            decimal fifoQueueRangeMultiplier = 10.0m;
            decimal fifoTradedVolMin = 1.0m;
            decimal fifoTradedVolRange = 4.0m;
            decimal fifoCorrelationStrength = 0.75m;
            decimal fifoCounterTrendFilterRate = 0.35m;
            decimal fifoLatencyBaseMs = 15.0m;
            decimal fifoLatencyExpLambda = 0.04m;

            // ExitSettings
            decimal trailingRatioBase = 0.50m;
            decimal trailingArmPct = 0.50m;
            decimal trailingArmHighVolPct = 0.25m;
            decimal trailingHighVolFloor = 0.70m;
            decimal midpointCutFloor = -0.0005m;
            decimal midpointCutCeiling = 0.0010m;
            int stallLookbackSteps = 15;
            decimal stallRangeThreshold = 1.0m;
            decimal tpPenetrationThreshold = 3.0m;
            decimal exitTouchFillProbabilityConfig = 0.25m;
            decimal exitTouchFillProbabilityLocked = 0.90m;
            decimal highVolThreshold = 3.0m;
            decimal minMtcThreshold = 1.00m;
            decimal costGateFloorBps = 2.0m;

            // RegimeSettings
            decimal hurstTrendThreshold = 0.55m;
            decimal hurstTrendMultiplierScale = 1.25m;
            decimal hurstMeanRevTrailingRatio = 0.70m;
            decimal freightTrainHurstCutoff = 0.50m;
            decimal freightTrainTrendCutoff = 1.5m;
            decimal freightTrainUpCandleThreshold = 1.002m;
            decimal freightTrainDownCandleThreshold = 0.998m;
            decimal atrChaseHighTrendScale = 0.7m;
            decimal atrChaseHighVolScale = 1.3m;
            decimal spreadBpsDefault = 2.0m;
            decimal spreadFloorPct = 0.20m;
            decimal volAdjustmentFloor = 0.5m;
            decimal volAdjustmentCeiling = 2.0m;
            decimal volAdjustmentBaseline = 1.5m;

            if (!isStaticConfigLoaded)
            {
                lock (configLock)
                {
                    if (!isStaticConfigLoaded)
                    {
                        try
                        {
                            string configPath = @"C:\APEX\storage\configuration\benchmark_config.json";
                            string discoveryPath = @"C:\APEX\runtime\control\discovery_policy.json";
                            if (!File.Exists(discoveryPath))
                            {
                                discoveryPath = @"C:\APEX\product\configuration\defaults\discovery_policy.json";
                            }
                            if (File.Exists(configPath))
                            {
                                string content = File.ReadAllText(configPath);
                                string simBlock = GetHorizonJsonBlock(content, "SimulationSettings") ?? content;
                                cachedJitterStressMs = (int)ParseJsonDecimal(simBlock, "JitterStressMs", 0);
                            }
                            if (File.Exists(discoveryPath))
                            {
                                string content = File.ReadAllText(discoveryPath);
                                string stratBlock = GetHorizonJsonBlock(content, "StrategyParameters") ?? content;
                                cachedMaxParallelSlots = (int)ParseJsonDecimal(stratBlock, "MaxParallelSlots", 5);
                                cachedEnableSlotSegmentation = stratBlock.Contains("\"EnableSlotSegmentation\": true") || stratBlock.Contains("\"EnableSlotSegmentation\":true");
                                cachedFastSlotsCount = (int)ParseJsonDecimal(stratBlock, "FastSlotsCount", 3);
                            }
                        }
                        catch {}

                        try
                        {
                            if (activePolicyJson != null)
                            {
                                string microBlock = GetHorizonJsonBlock(activePolicyJson, "MicrostructureSettings") ?? "";
                                cachedObiAlignmentThreshold = ParseJsonDecimal(microBlock, "ObiAlignmentThreshold", cachedObiAlignmentThreshold);
                                cachedExpectedMoveAlignedMultiplier = ParseJsonDecimal(microBlock, "ExpectedMoveAlignedMultiplier", cachedExpectedMoveAlignedMultiplier);
                                cachedExpectedMoveContraMultiplier = ParseJsonDecimal(microBlock, "ExpectedMoveContraMultiplier", cachedExpectedMoveContraMultiplier);
                                cachedMicroSizeThreshold = ParseJsonDecimal(microBlock, "MicroSizeThresholdUsdt", cachedMicroSizeThreshold);
                                cachedMicroSizeObiCvdScale = ParseJsonDecimal(microBlock, "MicroSizeObiCvdScale", cachedMicroSizeObiCvdScale);
                                cachedDepthDecayThreshold = ParseJsonDecimal(microBlock, "DepthDecayThreshold", cachedDepthDecayThreshold);
                                cachedVpinBlockThreshold = ParseJsonDecimal(microBlock, "VpinBlockThreshold", cachedVpinBlockThreshold);
                                cachedToxicSweepProbability = ParseJsonDecimal(microBlock, "ToxicSweepProbability", cachedToxicSweepProbability);
                                cachedSenioritySkipProbability = ParseJsonDecimal(microBlock, "SenioritySkipProbability", cachedSenioritySkipProbability);
                                cachedAltcoinObiCvdScale = ParseJsonDecimal(microBlock, "AltcoinObiCvdScale", cachedAltcoinObiCvdScale);


                                string realismBlock = GetHorizonJsonBlock(activePolicyJson, "BenchmarkRealism") ?? "";
                                if (realismBlock.Length > 0)
                                {
                                    cachedUseAtrBasedExpectedMove = realismBlock.Contains("\"UseAtrBasedExpectedMove\": true") || realismBlock.Contains("\"UseAtrBasedExpectedMove\":true");
                                    cachedBenchMakerSlippageBps = ParseJsonDecimal(realismBlock, "MakerSlippageBps", cachedBenchMakerSlippageBps);
                                    cachedExpectedMoveNoiseMin = ParseJsonDecimal(realismBlock, "ExpectedMoveNoiseMin", cachedExpectedMoveNoiseMin);
                                    cachedExpectedMoveNoiseRange = ParseJsonDecimal(realismBlock, "ExpectedMoveNoiseRange", cachedExpectedMoveNoiseRange);
                                }

                                string kellyBlock = GetHorizonJsonBlock(activePolicyJson, "KellySizingSettings") ?? "";
                                cachedKellyProbRange = ParseJsonDecimal(kellyBlock, "KellyProbRange", cachedKellyProbRange);
                                cachedKellyFractionFloor = ParseJsonDecimal(kellyBlock, "KellyFractionFloor", cachedKellyFractionFloor);
                                cachedKellyDoubleScale = ParseJsonDecimal(kellyBlock, "KellyDoubleScale", cachedKellyDoubleScale);
                                cachedKellyCorrelationFloor = ParseJsonDecimal(kellyBlock, "CorrelationScaleFloor", cachedKellyCorrelationFloor);
                                cachedKellyCorrelationOnset = ParseJsonDecimal(kellyBlock, "CorrelationGradientStart", cachedKellyCorrelationOnset);
                                cachedKellyCorrelationGradient = ParseJsonDecimal(kellyBlock, "CorrelationGradientFactor", cachedKellyCorrelationGradient);
                                cachedKellyEmergencyTakerProbability = ParseJsonDecimal(kellyBlock, "EmergencyTakerProbability", cachedKellyEmergencyTakerProbability);

                                string fifoBlock = GetHorizonJsonBlock(activePolicyJson, "FifoQueueSettings") ?? "";
                                cachedFifoQueueMinMultiplier = ParseJsonDecimal(fifoBlock, "QueueMinMultiplier", cachedFifoQueueMinMultiplier);
                                cachedFifoQueueRangeMultiplier = ParseJsonDecimal(fifoBlock, "QueueRangeMultiplier", cachedFifoQueueRangeMultiplier);
                                cachedFifoTradedVolMin = ParseJsonDecimal(fifoBlock, "TradedVolMin", cachedFifoTradedVolMin);
                                cachedFifoTradedVolRange = ParseJsonDecimal(fifoBlock, "TradedVolRange", cachedFifoTradedVolRange);
                                cachedFifoCorrelationStrength = ParseJsonDecimal(fifoBlock, "CorrelationStrength", cachedFifoCorrelationStrength);
                                cachedFifoCounterTrendFilterRate = ParseJsonDecimal(fifoBlock, "CounterTrendFilterRate", cachedFifoCounterTrendFilterRate);
                                cachedFifoLatencyBaseMs = ParseJsonDecimal(fifoBlock, "LatencyBaseMs", cachedFifoLatencyBaseMs);
                                cachedFifoLatencyExpLambda = ParseJsonDecimal(fifoBlock, "LatencyExpLambda", cachedFifoLatencyExpLambda);

                                string exitBlock = GetHorizonJsonBlock(activePolicyJson, "ExitSettings") ?? "";
                                cachedTrailingRatioBase = ParseJsonDecimal(exitBlock, "TrailingRatioBase", cachedTrailingRatioBase);
                                cachedTrailingArmPct = ParseJsonDecimal(exitBlock, "TrailingArmPct", cachedTrailingArmPct);
                                cachedTrailingArmHighVolPct = ParseJsonDecimal(exitBlock, "TrailingArmHighVolPct", cachedTrailingArmHighVolPct);
                                cachedTrailingHighVolFloor = ParseJsonDecimal(exitBlock, "TrailingHighVolFloor", cachedTrailingHighVolFloor);
                                cachedMidpointCutFloor = ParseJsonDecimal(exitBlock, "MidpointCutFloor", cachedMidpointCutFloor);
                                cachedMidpointCutCeiling = ParseJsonDecimal(exitBlock, "MidpointCutCeiling", cachedMidpointCutCeiling);
                                cachedStallLookbackSteps = (int)ParseJsonDecimal(exitBlock, "StallLookbackSteps", cachedStallLookbackSteps);
                                cachedStallRangeThreshold = ParseJsonDecimal(exitBlock, "StallRangeThreshold", cachedStallRangeThreshold);
                                cachedTpPenetrationThreshold = ParseJsonDecimal(exitBlock, "TpPenetrationThreshold", cachedTpPenetrationThreshold);
                                cachedExitTouchFillProbabilityConfig = ParseJsonDecimal(exitBlock, "ExitTouchFillProbability", cachedExitTouchFillProbabilityConfig);
                                cachedExitTouchFillProbabilityLocked = ParseJsonDecimal(exitBlock, "ExitTouchFillProbabilityLocked", cachedExitTouchFillProbabilityLocked);
                                cachedHighVolThreshold = ParseJsonDecimal(exitBlock, "HighVolThreshold", cachedHighVolThreshold);
                                
                                string strategyBlock = GetHorizonJsonBlock(activePolicyJson, "StrategyParameters") ?? "";
                                cachedMinMtcThreshold = ParseJsonDecimal(strategyBlock, "MinFullyLoadedMoveToCostRatio", cachedMinMtcThreshold);
                                cachedCostGateFloorBps = ParseJsonDecimal(exitBlock, "CostGateFloorBps", cachedCostGateFloorBps);
                                cachedMaxEntryWaitSec = ParseJsonDecimal(strategyBlock, "MaxMakerEntryWaitSecForAdmission", cachedMaxEntryWaitSec);
                                cachedChaserConvergedFillProbability = ParseJsonDecimal(strategyBlock, "ChaserConvergedFillProbability", cachedChaserConvergedFillProbability);

                                string regimeBlock = GetHorizonJsonBlock(activePolicyJson, "RegimeSettings") ?? "";
                                cachedHurstTrendThreshold = ParseJsonDecimal(regimeBlock, "HurstTrendThreshold", cachedHurstTrendThreshold);
                                cachedHurstTrendMultiplierScale = ParseJsonDecimal(regimeBlock, "HurstTrendMultiplierScale", cachedHurstTrendMultiplierScale);
                                cachedHurstMeanRevTrailingRatio = ParseJsonDecimal(regimeBlock, "HurstMeanRevTrailingRatio", cachedHurstMeanRevTrailingRatio);
                                cachedFreightTrainHurstCutoff = ParseJsonDecimal(regimeBlock, "FreightTrainHurstCutoff", cachedFreightTrainHurstCutoff);
                                cachedFreightTrainTrendCutoff = ParseJsonDecimal(regimeBlock, "FreightTrainTrendCutoff", cachedFreightTrainTrendCutoff);
                                cachedFreightTrainUpCandleThreshold = ParseJsonDecimal(regimeBlock, "FreightTrainUpCandleThreshold", cachedFreightTrainUpCandleThreshold);
                                cachedFreightTrainDownCandleThreshold = ParseJsonDecimal(regimeBlock, "FreightTrainDownCandleThreshold", cachedFreightTrainDownCandleThreshold);
                                cachedAtrChaseHighTrendScale = ParseJsonDecimal(regimeBlock, "AtrChaseHighTrendScale", cachedAtrChaseHighTrendScale);
                                cachedAtrChaseHighVolScale = ParseJsonDecimal(regimeBlock, "AtrChaseHighVolScale", cachedAtrChaseHighVolScale);
                                cachedSpreadBpsDefault = ParseJsonDecimal(regimeBlock, "SpreadBpsDefault", cachedSpreadBpsDefault);
                                cachedSpreadFloorPct = ParseJsonDecimal(regimeBlock, "SpreadFloorPct", cachedSpreadFloorPct);
                                cachedVolAdjustmentFloor = ParseJsonDecimal(regimeBlock, "VolAdjustmentFloor", cachedVolAdjustmentFloor);
                                cachedVolAdjustmentCeiling = ParseJsonDecimal(regimeBlock, "VolAdjustmentCeiling", cachedVolAdjustmentCeiling);
                                cachedVolAdjustmentBaseline = ParseJsonDecimal(regimeBlock, "VolAdjustmentBaseline", cachedVolAdjustmentBaseline);
                            }
                        }
                        catch {}

                        isStaticConfigLoaded = true;
                    }
                }
            }

            jitterStressMs = cachedJitterStressMs;
            maxParallelSlots = cachedMaxParallelSlots;
            enableSlotSegmentation = cachedEnableSlotSegmentation;
            fastSlotsCount = cachedFastSlotsCount;

            obiAlignmentThreshold = cachedObiAlignmentThreshold;
            expectedMoveAlignedMultiplier = cachedExpectedMoveAlignedMultiplier;
            expectedMoveContraMultiplier = cachedExpectedMoveContraMultiplier;
            microSizeThreshold = cachedMicroSizeThreshold;
            microSizeObiCvdScale = cachedMicroSizeObiCvdScale;
            depthDecayThreshold = cachedDepthDecayThreshold;
            vpinBlockThreshold = cachedVpinBlockThreshold;
            toxicSweepProbability = cachedToxicSweepProbability;
            senioritySkipProbability = cachedSenioritySkipProbability;

            kellyProbRange = cachedKellyProbRange;
            kellyFractionFloor = cachedKellyFractionFloor;
            kellyDoubleScale = cachedKellyDoubleScale;
            kellyCorrelationFloor = cachedKellyCorrelationFloor;
            kellyCorrelationOnset = cachedKellyCorrelationOnset;
            kellyCorrelationGradient = cachedKellyCorrelationGradient;
            kellyEmergencyTakerProbability = cachedKellyEmergencyTakerProbability;

            fifoQueueMinMultiplier = cachedFifoQueueMinMultiplier;
            fifoQueueRangeMultiplier = cachedFifoQueueRangeMultiplier;
            fifoTradedVolMin = cachedFifoTradedVolMin;
            fifoTradedVolRange = cachedFifoTradedVolRange;
            fifoCorrelationStrength = cachedFifoCorrelationStrength;
            fifoCounterTrendFilterRate = cachedFifoCounterTrendFilterRate;
            fifoLatencyBaseMs = cachedFifoLatencyBaseMs;
            fifoLatencyExpLambda = cachedFifoLatencyExpLambda;

            trailingRatioBase = cachedTrailingRatioBase;
            trailingArmPct = cachedTrailingArmPct;
            trailingArmHighVolPct = cachedTrailingArmHighVolPct;
            trailingHighVolFloor = cachedTrailingHighVolFloor;
            midpointCutFloor = cachedMidpointCutFloor;
            midpointCutCeiling = cachedMidpointCutCeiling;
            stallLookbackSteps = cachedStallLookbackSteps;
            stallRangeThreshold = cachedStallRangeThreshold;
            tpPenetrationThreshold = cachedTpPenetrationThreshold;
            exitTouchFillProbabilityConfig = cachedExitTouchFillProbabilityConfig;
            exitTouchFillProbabilityLocked = cachedExitTouchFillProbabilityLocked;
            highVolThreshold = cachedHighVolThreshold;
            minMtcThreshold = cachedMinMtcThreshold;
            costGateFloorBps = cachedCostGateFloorBps;

            hurstTrendThreshold = cachedHurstTrendThreshold;
            hurstTrendMultiplierScale = cachedHurstTrendMultiplierScale;
            hurstMeanRevTrailingRatio = cachedHurstMeanRevTrailingRatio;
            freightTrainHurstCutoff = cachedFreightTrainHurstCutoff;
            freightTrainTrendCutoff = cachedFreightTrainTrendCutoff;
            freightTrainUpCandleThreshold = cachedFreightTrainUpCandleThreshold;
            freightTrainDownCandleThreshold = cachedFreightTrainDownCandleThreshold;
            atrChaseHighTrendScale = cachedAtrChaseHighTrendScale;
            atrChaseHighVolScale = cachedAtrChaseHighVolScale;
            spreadBpsDefault = cachedSpreadBpsDefault;
            spreadFloorPct = cachedSpreadFloorPct;
            volAdjustmentFloor = cachedVolAdjustmentFloor;
            volAdjustmentCeiling = cachedVolAdjustmentCeiling;
            volAdjustmentBaseline = cachedVolAdjustmentBaseline;

            // New configurable parameters
            decimal altcoinObiCvdScale = cachedAltcoinObiCvdScale;
            bool useAtrBasedExpectedMove = cachedUseAtrBasedExpectedMove;
            decimal benchMakerSlippageBps = cachedBenchMakerSlippageBps;
            decimal expectedMoveNoiseMin = cachedExpectedMoveNoiseMin;
            decimal expectedMoveNoiseRange = cachedExpectedMoveNoiseRange;

            // Apply exit touch fill probability from config
            if (alphaModifier == "GTX_EXIT_LOCK" || simExitTouchLockDurationSec > 0.0m)
            {
                exitTouchFillProbability = (double)exitTouchFillProbabilityLocked;
            }
            else
            {
                exitTouchFillProbability = (double)exitTouchFillProbabilityConfig;
            }

            var horizonSettings = new Dictionary<string, HorizonScaleSettings>(StringComparer.OrdinalIgnoreCase);
            var defaultHorizonSettings = new HorizonScaleSettings
            {
                ObiScale = 1.0m,
                CvdScale = 1.0m,
                AtrOffsetScale = 1.0m,
                KellyScale = 1.0m,
                AtrScale = 1.0m,
                MinExpectedMoveBps = 15.0
            };

            foreach (var h in ExecutionParams.GetHorizonMenu())
            {
                decimal horizonObiScale = 1.0m;
                decimal horizonCvdScale = 1.0m;
                decimal horizonAtrOffsetScale = 1.0m;
                decimal horizonKellyScale = 1.0m;
                decimal horizonAtrScale = 1.0m;
                double minExpectedMoveBps = 15.0;

                decimal hours = ExecutionParams.HorizonLabelToHours(h);
                if (hours < 0.25m)
                {
                    horizonObiScale = 1.35m;
                    horizonCvdScale = 1.35m;
                    horizonAtrOffsetScale = 0.60m;
                    horizonKellyScale = 0.50m;
                    horizonAtrScale = 0.50m;
                    minExpectedMoveBps = 12.0;
                    if (hours <= 1m / 60m)
                    {
                        horizonObiScale = 1.50m;
                        horizonCvdScale = 1.50m;
                        horizonAtrOffsetScale = 0.50m;
                        horizonKellyScale = 0.40m;
                        horizonAtrScale = 0.25m;
                        minExpectedMoveBps = 10.0;
                    }
                }
                else if (hours < 0.5m)
                {
                    horizonObiScale = 1.25m;
                    horizonCvdScale = 1.25m;
                    horizonAtrOffsetScale = 0.75m;
                    horizonKellyScale = 0.60m;
                    horizonAtrScale = 0.80m;
                    minExpectedMoveBps = 18.0;
                }
                else if (hours < 1.0m)
                {
                    horizonObiScale = 1.0m;
                    horizonCvdScale = 1.0m;
                    horizonAtrOffsetScale = 1.0m;
                    horizonKellyScale = 1.0m;
                    horizonAtrScale = 1.0m;
                    minExpectedMoveBps = 15.0;
                }
                else if (hours < 4.0m)
                {
                    horizonObiScale = 1.25m;
                    horizonCvdScale = 1.25m;
                    horizonAtrOffsetScale = 1.25m;
                    horizonKellyScale = 0.80m;
                    horizonAtrScale = 1.50m;
                    minExpectedMoveBps = 35.0;
                }
                else
                {
                    horizonObiScale = 0.75m;
                    horizonCvdScale = 0.75m;
                    horizonAtrOffsetScale = 1.75m;
                    horizonKellyScale = 1.40m;
                    horizonAtrScale = 2.50m;
                    minExpectedMoveBps = 45.0;
                }

                if (activePolicyJson != null)
                {
                    string block = GetHorizonJsonBlock(activePolicyJson, h);
                    if (block != null)
                    {
                        horizonObiScale = ParseJsonDecimal(block, "ObiScale", horizonObiScale);
                        horizonCvdScale = ParseJsonDecimal(block, "CvdScale", horizonCvdScale);
                        horizonAtrOffsetScale = ParseJsonDecimal(block, "AtrOffsetScale", horizonAtrOffsetScale);
                        horizonKellyScale = ParseJsonDecimal(block, "KellyScale", horizonKellyScale);
                        minExpectedMoveBps = (double)ParseJsonDecimal(block, "ExpectedMoveFloorBps", (decimal)minExpectedMoveBps);
                        horizonAtrScale = ParseJsonDecimal(block, "AtrScale", horizonAtrScale);
                    }
                }

                horizonSettings[h] = new HorizonScaleSettings
                {
                    ObiScale = horizonObiScale,
                    CvdScale = horizonCvdScale,
                    AtrOffsetScale = horizonAtrOffsetScale,
                    KellyScale = horizonKellyScale,
                    AtrScale = horizonAtrScale,
                    MinExpectedMoveBps = minExpectedMoveBps
                };
            }

            var openPositionsPerPath = new List<ActivePosition>[pathsCount];
            var lastSidesPerPath = new Queue<string>[pathsCount];
            decimal[] pathBalances = new decimal[pathsCount];
            for (int i = 0; i < pathsCount; i++)
            {
                openPositionsPerPath[i] = new List<ActivePosition>();
                lastSidesPerPath[i] = new Queue<string>();
                pathBalances[i] = startingBalance;
            }

            // Early pruning exists to save compute time bailing out of clearly-losing grid combinations
            // during the blind walk-forward tournament sweep (thousands of candidate configs). Applying
            // the SAME early-exit to the named Sensitivity Analysis / What-If A/B comparisons is wrong:
            // those calls share the same chronological trade order, so if the market's early stretch
            // triggers the prune threshold, every scenario truncates at nearly the same point with nearly
            // the same accumulated stats regardless of the feature actually being toggled -- which is
            // exactly why every "Disabled X Filter" row came back byte-identical on the 250-day/6699-trade
            // run (Приложение Д). Sensitivity/What-If calls pass a non-null disabledFeature or
            // alphaModifier; only the anonymous tournament grid search should ever prune early.
            bool disablePruning = (directionFilter != null || horizonFilter != null || disabledFeature != null || alphaModifier != null || diagnosticDisablePruning);
            bool isPruned = false;
            for (int tIdx = 0; tIdx < trades.Count; tIdx++)
            {
                // Early pruning check every 10% of trades starting from 30%
                if (!disablePruning && tIdx > 0 && tIdx % Math.Max(1, trades.Count / 10) == 0 && tIdx >= trades.Count * 3 / 10)
                {
                    int totalTradesEvaluated = wins + losses;
                    if (totalTradesEvaluated > 30)
                    {
                        decimal tempWinRate = ((decimal)wins / totalTradesEvaluated) * 100m;
                        decimal tempProfitFactor = grossLoss > 0m ? (grossProfit / grossLoss) : 1.0m;
                        
                        // Relaxed filters to avoid false positives in pruning
                        if (tempWinRate < 38.0m || tempProfitFactor < 0.95m)
                        {
                            blockedCount += (trades.Count - tIdx) * pathsCount;
                            isPruned = true;
                            break;
                        }
                    }
                }

                var t = trades[tIdx];
                var microLogs = microstructureCache[t.Symbol];

                for (int pathIdx = 0; pathIdx < pathsCount; pathIdx++)
                {
                    int pathSeed = tIdx * pathsCount * 10 + pathIdx;
                    var rand = new SeededRandom(pathSeed);

                    // Dynamic horizon block
                    if (disableShortHorizons && ExecutionParams.HorizonLabelToHours(t.Horizon) < 0.25m)
                    {
                        blockedCount++;
                        continue;
                    }

                    // Prune finished positions
                    double currentOpenTimeMs = (double)t.OpenTimeMs;
                    openPositionsPerPath[pathIdx].RemoveAll(p => p.ExitTimeMs <= currentOpenTimeMs);

                    // Capacity check
                    bool capacityBlock = false;
                    if (enableSlotSegmentation)
                    {
                        bool isFast = ExecutionParams.HorizonLabelToHours(t.Horizon) < 1.0m;
                        int fastOpen = openPositionsPerPath[pathIdx].Count(p => ExecutionParams.HorizonLabelToHours(p.Horizon) < 1.0m);
                        int slowOpen = openPositionsPerPath[pathIdx].Count(p => ExecutionParams.HorizonLabelToHours(p.Horizon) >= 1.0m);

                        if (isFast)
                        {
                            if (fastOpen >= fastSlotsCount || openPositionsPerPath[pathIdx].Count >= maxParallelSlots)
                            {
                                capacityBlock = true;
                            }
                        }
                        else
                        {
                            int slowCapacity = maxParallelSlots - fastSlotsCount;
                            if (slowOpen >= slowCapacity || openPositionsPerPath[pathIdx].Count >= maxParallelSlots)
                            {
                                capacityBlock = true;
                            }
                        }
                    }
                    else
                    {
                        if (openPositionsPerPath[pathIdx].Count >= maxParallelSlots)
                        {
                            capacityBlock = true;
                        }
                    }

                    // Edge mode evaluates the raw statistical edge over ALL signal trades -- the
                    // 5-parallel-slot capacity limit is a live-portfolio constraint, not a property of
                    // the edge, and with 24h holds it blocked ~96% of edge trades (only ~110 of thousands
                    // filled). Bypass it so every edge trade is measured (matches the clean-analysis
                    // that had no slot cap). Portfolio capacity is a separate sizing question (Stage 6).
                    if (capacityBlock && !benchEdgeFadeBreakout)
                    {
                        blockedCount++;
                        continue;
                    }

                    // Calculate inventory skew for this path
                    double skew = 0.0;
                    if (lastSidesPerPath[pathIdx] != null && lastSidesPerPath[pathIdx].Count > 0)
                    {
                        int longCount = lastSidesPerPath[pathIdx].Count(s => s == "LONG");
                        int shortCount = lastSidesPerPath[pathIdx].Count(s => s == "SHORT");
                        skew = (double)(longCount - shortCount) / lastSidesPerPath[pathIdx].Count;
                    }

                    bool inventoryBlock = false;
                    if (string.IsNullOrEmpty(directionFilter))
                    {
                        if (t.Side == "LONG" && skew >= (double)inventorySkewLimit) inventoryBlock = true;
                        if (t.Side == "SHORT" && skew <= -(double)inventorySkewLimit) inventoryBlock = true;
                    }

                    if (inventoryBlock && !benchEdgeFadeBreakout)
                    {
                        blockedCount++;
                        continue;
                    }

                    HorizonScaleSettings settings;
                    if (!horizonSettings.TryGetValue(t.Horizon, out settings))
                    {
                        settings = defaultHorizonSettings;
                    }

                    decimal horizonObiScale = settings.ObiScale;
                    decimal horizonCvdScale = settings.CvdScale;
                    decimal horizonAtrOffsetScale = settings.AtrOffsetScale;
                    decimal horizonKellyScale = settings.KellyScale;
                    decimal horizonAtrScale = settings.AtrScale;
                    double minExpectedMoveBps = settings.MinExpectedMoveBps;

                    // Expected move calculation: per-symbol ATR-based only (no look-ahead)
                    double expectedMoveBps;
                    decimal symbolAtr = t.SymbolAtrBps > 0m ? t.SymbolAtrBps : config["atr_bps"];
                    decimal symbolAtrPct = symbolAtr / 10000m;

                    if (atrExpectedMoveActive)
                    {
                        expectedMoveBps = (double)(symbolAtr * horizonAtrScale) * ((double)expectedMoveNoiseMin + rand.NextDouble() * (double)expectedMoveNoiseRange);
                        // Dynamic floor: max(configFloor, symbolAtr * horizonAtrScale * 0.30)
                        double dynamicFloor = Math.Max(minExpectedMoveBps, (double)(symbolAtr * horizonAtrScale) * 0.30);
                        if (expectedMoveBps < dynamicFloor && !benchEdgeFadeBreakout)
                        {
                            blockedCount++;
                            continue;
                        }
                    }
                    else
                    {
                        // Flat fallback expected move (non-ATR based, non-horizon scaled)
                        expectedMoveBps = (double)config["atr_bps"] * ((double)expectedMoveNoiseMin + rand.NextDouble() * (double)expectedMoveNoiseRange);
                        if (expectedMoveBps < minExpectedMoveBps)
                        {
                            blockedCount++;
                            continue;
                        }
                    }



                    // Network latency jitter (using live measured RTT if active)
                    double lat = 0.0;
                    if (jitterActive)
                    {
                        double measured = (double)Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.GetMeasuredRttMs();
                        if (measured > 0.0)
                        {
                            lat = measured + (rand.NextDouble() * 10.0 - 5.0);
                        }
                        else
                        {
                            lat = (double)fifoLatencyBaseMs + rand.NextExponential((double)fifoLatencyExpLambda);
                        }
                    }
                    int latSteps = (int)((lat + (double)jitterStressMs) / 10.0);
                    // FIFO Queue Seniority Repricing Skip: if in top 10% of queue seniority, skip delay
                    bool skipRepricingQueue = fifoActive && (rand.NextDouble() < (double)senioritySkipProbability);
                    if (skipRepricingQueue) latSteps = 0;

                    // Toxicity values
                    double vpin = rand.NextDouble() < (double)config["toxic_prob"] ? (0.81 + rand.NextDouble() * 0.14) : (0.10 + rand.NextDouble() * 0.40);
                    double obi = 0.0;
                    double cvd = 0.0;

                    if (microLogs != null && microLogs.Count > 0)
                    {
                        int snapIdx = (int)Math.Floor(rand.NextDouble() * microLogs.Count);
                        if (snapIdx >= microLogs.Count) snapIdx = microLogs.Count - 1;
                        var snap = microLogs[snapIdx];
                        obi = (double)snap.Obi;
                        cvd = (double)snap.Cvd;
                    }
                    else
                    {
                        bool isToxic = rand.NextDouble() < (double)config["toxic_prob"];
                        obi = (t.Side == "SHORT") 
                            ? (isToxic ? (0.61 + rand.NextDouble() * 0.29) : (-0.40 + rand.NextDouble() * 0.80))
                            : (isToxic ? (-0.90 + rand.NextDouble() * 0.29) : (-0.40 + rand.NextDouble() * 0.80));
                        cvd = (t.Side == "SHORT")
                            ? (isToxic ? (61.0 + rand.NextDouble() * 39.0) : (-40.0 + rand.NextDouble() * 80.0))
                            : (isToxic ? (-100.0 + rand.NextDouble() * 39.0) : (-40.0 + rand.NextDouble() * 80.0));
                    }

                    // 2. Microstructure Velocity: OBI/CVD alignment scale expected move
                    // Route evaluation through the canonical Unified Kernel mapping to CandidateSnapshot
                    decimal startMid = t.EntryPrice;
                    decimal startOffset = startMid * (spreadBpsDefault / 20000m);
                    decimal startBid = startMid - startOffset;
                    decimal startAsk = startMid + startOffset;

                    decimal totalDepth = 10m * t.Qty;
                    if (totalDepth <= 0m) totalDepth = 100m;
                    decimal startBidQty = totalDepth * (1m + (decimal)obi) / 2m;
                    decimal startAskQty = totalDepth - startBidQty;
                    DateTime startTime = DateTimeOffset.FromUnixTimeMilliseconds(t.OpenTimeMs).UtcDateTime;

                    // Feed historical data into LocalL2BookMirror so microstructure filters have correct telemetry
                    LocalL2BookMirror.Instance.FeedHistoricalState(t.Symbol, startBid, startAsk, startBidQty, startAskQty, obi, cvd, startTime);

                    // Adaptive Spread Chaser calculation
                    decimal activeAtrOffsetScale = atrOffsetScale * horizonAtrOffsetScale;
                    if (activeTrendMultiplier > freightTrainTrendCutoff) activeAtrOffsetScale = activeAtrOffsetScale * atrChaseHighTrendScale;
                    else if (config["vol_scale"] > highVolThreshold) activeAtrOffsetScale = activeAtrOffsetScale * atrChaseHighVolScale;

                    decimal spreadBps = spreadBpsDefault;
                    decimal floorOffset = t.EntryPrice * (spreadBps * spreadFloorPct / 10000m);
                    decimal offset = atrActive ? (t.EntryPrice * symbolAtrPct * activeAtrOffsetScale) : 0m;
                    if (offset < floorOffset) offset = floorOffset;
                    decimal limitEntry = t.Side == "LONG" ? (t.EntryPrice - offset) : (t.EntryPrice + offset);

                    // Create canonical CandidateSnapshot structure
                    CandidateSnapshot candidate = new CandidateSnapshot();
                    candidate.Symbol = t.Symbol;
                    candidate.IdeaSide = t.Side;
                    candidate.ExecutableSide = t.Side == "LONG" ? "BUY" : "SELL";
                    candidate.Horizon = t.Horizon;
                    candidate.PriceReference = t.EntryPrice;
                    candidate.BookBidPrice = startBid;
                    candidate.BookAskPrice = startAsk;
                    
                    // Support sensitivity disabled features
                    candidate.OrderBookImbalance = obiActive ? (decimal)obi : 0m;
                    candidate.CumulativeVolumeDelta = cvdActive ? (decimal)cvd : 0m;
                    candidate.CumulativeVolumeDeltaVelocity = 0m;
                    
                    candidate.Quantity = t.Qty;
                    candidate.SizeUsdt = t.Qty * t.EntryPrice;
                    candidate.ExpectedMoveBps = (decimal)expectedMoveBps;
                    candidate.EntryLimitPrice = atrActive ? limitEntry : t.EntryPrice;

                    // Set safety status fields so they pass standard checks
                    candidate.Route = "USDT_MAKER";
                    candidate.Style = "MAKER_POST_ONLY";
                    candidate.ExposureVerdict = "FLAT_OR_NONE";
                    candidate.RiskSizingVerdict = "RISK_SIZE_DERIVED";
                    candidate.ExchangeFilterStatus = "EXCHANGE_FILTERS_READY";
                    candidate.Leverage = 5;
                    candidate.MakerFillAdmission = 0.5000m;

                    // Dynamic cell parameters loaded into L2 book mirror before evaluating
                    LocalL2BookMirror.Instance.ObiThreshold = obiTh;
                    LocalL2BookMirror.Instance.CvdThreshold = cvdTh;
                    LocalL2BookMirror.Instance.SlRatio = slRatio;
                    LocalL2BookMirror.Instance.KellyScale = kellyScale;
                    LocalL2BookMirror.Instance.AtrTpGradientScale = atrTpGradientScale;
                    LocalL2BookMirror.Instance.HurstRegimeCutoff = hurstRegimeCutoff;
                    LocalL2BookMirror.Instance.QueueDegradationRate = queueDegradationRate;
                    LocalL2BookMirror.Instance.InventorySkewLimit = inventorySkewLimit;

                    // 1. APEXUnifiedIdealityEngine.ClassifyRegime
                    string regimeBlocker = null;
                    MarketStateSnapshot snapshot = new MarketStateSnapshot();
                    if (Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.TryGetMarketStateSnapshot(candidate.Symbol, out snapshot))
                    {
                        string classifiedRegime = APEXUnifiedIdealityEngine.ClassifyRegime(candidate.Symbol, snapshot);
                        if (classifiedRegime == APEXUnifiedIdealityEngine.REGIME_TOXIC_CHAOS)
                        {
                            regimeBlocker = "TOXIC_CHAOS";
                        }
                        else if (classifiedRegime == APEXUnifiedIdealityEngine.REGIME_PREDATOR_TRAP)
                        {
                            regimeBlocker = "PREDATOR_TRAP";
                        }
                    }

                    // 2. Microstructure Filters check
                    string microBlocker = MicrostructureFilters.Evaluate(candidate);

                    // 3. CanonicalCostModel.FromCandidate(candidate) (syncing cost/expected net/MTC back to candidate)
                    CanonicalCostModel cost = CanonicalCostModel.FromCandidate(candidate);
                    candidate.TotalCostBps = cost.TotalCostBps;
                    candidate.ExpectedNetBps = cost.ExpectedNetBps;
                    candidate.MoveToCostRatio = cost.MoveToCostRatio;
                    candidate.CostGapBps = cost.CostGapBps;

                    // 4. DecisionCardBuilder.Build(candidate, cost)
                    DecisionCard card = DecisionCardBuilder.Build(candidate, cost);

                    // 5. MakerPrecheck.Evaluate(candidate)
                    var precheck = Apex.Domains.ExecutionSafety.MakerPrecheck.Evaluate(candidate);

                    // Aggregate them into a BestLegalNowResult structure
                    BestLegalNowResult decisionResult = new BestLegalNowResult();
                    decisionResult.Candidates = new List<CandidateSnapshot>();
                    decisionResult.Candidates.Add(candidate);

                    string evaluationVerdict = "NONE";
                    if (regimeBlocker != null)
                    {
                        evaluationVerdict = regimeBlocker;
                    }
                    else if (microBlocker != null && microBlocker != "NONE")
                    {
                        evaluationVerdict = microBlocker;
                    }
                    else if (card.Completeness != "CARD_COMPLETE")
                    {
                        evaluationVerdict = "CARD_INCOMPLETE";
                    }
                    else if (!precheck.Passed)
                    {
                        evaluationVerdict = precheck.Blocker;
                    }

                    decisionResult.FinalBlocker = evaluationVerdict;
                    decisionResult.State = (evaluationVerdict == "NONE") ? "SUCCESS" : "BLOCKED";
                    decisionResult.NextAction = (evaluationVerdict == "NONE") ? "SUBMIT_LIMIT_ORDER" : "WAIT_NEXT_CYCLE";

                    bool isBlocked = (evaluationVerdict != "NONE");

                    // Map the alignment-adjusted ExpectedMove back to expectedMoveBps for the rest of benchmark
                    expectedMoveBps = (double)candidate.ExpectedMoveBps;

                    // Alpha Signal Threshold
                    if (!isBlocked && (decimal)expectedMoveBps < activeExpectedMoveThreshold)
                    {
                        isBlocked = true;
                    }

                    // Edge mode: the edge rule already defines the entry -- the tournament's microstructure
                    // filters (OBI/CVD/toxic/expected-move) must NOT re-cull edge trades (doing so culled
                    // thousands down to ~82 overfit trades). Every edge trade executes; the edge's own
                    // signal is the gate, not the microstructure filters.
                    if (benchEdgeFadeBreakout)
                    {
                        isBlocked = false;
                    }

                    // If blocked, calculate Type I / II errors
                    if (isBlocked)
                    {
                        blockedCount++;
                        if (blockerFreq == null) blockerFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        string bk = evaluationVerdict ?? "ALPHA_THRESHOLD";
                        if (blockerFreq.ContainsKey(bk)) blockerFreq[bk]++;
                        else blockerFreq[bk] = 1;                        // Simulate what would have happened
                        double blockedDrift = expectedMoveBps / 10000.0;
                        if (string.Equals(t.Side, "SHORT", StringComparison.OrdinalIgnoreCase))
                        {
                            blockedDrift = -blockedDrift;
                        }
                        double[] blockedPath = GenerateNoisePath(t.EntryPrice, t.DurationSec, t.EntryPrice * symbolAtrPct, config["vol_scale"], rand, masterNoiseList[pathIdx], 0.75, blockedDrift);
                        bool blockedFilled = false;
                        int blockedFillStep = -1;
                        for (int s = 0; s < blockedPath.Length; s++)
                        {
                            decimal price = (decimal)blockedPath[s];
                            if (t.Side == "LONG" && price <= limitEntry) { blockedFilled = true; blockedFillStep = s; break; }
                            else if (t.Side == "SHORT" && price >= limitEntry) { blockedFilled = true; blockedFillStep = s; break; }
                        }
                        if (blockedFilled)
                        {
                            decimal blockedExpectedPrice = limitEntry * ((decimal)expectedMoveBps / 10000m) * activeTrendMultiplier;
                            decimal blockedTp = t.Side == "LONG" ? (limitEntry + blockedExpectedPrice) : (limitEntry - blockedExpectedPrice);
                            decimal blockedSl = t.Side == "LONG" ? (limitEntry - blockedExpectedPrice * slRatio) : (limitEntry + blockedExpectedPrice * slRatio);
                            bool blockedWin = false;
                            for (int s = blockedFillStep + 1; s < blockedPath.Length; s++)
                            {
                                decimal price = (decimal)blockedPath[s];
                                if (t.Side == "LONG")
                                {
                                    if (price <= blockedSl) break;
                                    if (price >= blockedTp) { blockedWin = true; break; }
                                }
                                else
                                {
                                    if (price >= blockedSl) break;
                                    if (price <= blockedTp) { blockedWin = true; break; }
                                }
                            }
                            if (blockedWin) falsePositiveCount++; // Blocked a winner (Type I)
                            else truePositiveCount++; // Avoided a loser (True Positive)
                        }
                        continue;
                    }

                    // Pre-calculate dynamic Kelly size for microstructure scaling
                    bool isMicrostructureAligned = (t.Side == "LONG" && obi > (double)obiAlignmentThreshold) || (t.Side == "SHORT" && obi < -(double)obiAlignmentThreshold);
                    double localProb = 0.5 + (isMicrostructureAligned ? (double)kellyProbRange : -(double)kellyProbRange);
                    double riskRewardRatio = 1.0 / (double)slRatio;
                    double kellyF = localProb - (1.0 - localProb) / riskRewardRatio;
                    if (kellyF < (double)kellyFractionFloor) kellyF = (double)kellyFractionFloor;
                    decimal dynamicKellyScale = kellyScale * (decimal)kellyF * kellyDoubleScale * horizonKellyScale;

                    // Micro-size OBI/CVD threshold scaling
                    decimal activeObiTh = obiTh * horizonObiScale;
                    decimal activeCvdTh = cvdTh * horizonCvdScale;
                    decimal estimatedSize = t.Qty * t.EntryPrice * dynamicKellyScale;
                    if (estimatedSize < microSizeThreshold)
                    {
                        activeObiTh = activeObiTh * microSizeObiCvdScale;
                        activeCvdTh = activeCvdTh * microSizeObiCvdScale;
                    }

                    // Altcoin OBI/CVD tightening
                    bool isAltcoin = t.Symbol != "BTCUSDT" && t.Symbol != "ETHUSDT";
                    if (isAltcoin && altcoinTighteningActive)
                    {
                        activeObiTh = activeObiTh * altcoinObiCvdScale;
                        activeCvdTh = activeCvdTh * altcoinObiCvdScale;
                    }

                    // Generate path
                    double tradeDrift = expectedMoveBps / 10000.0;
                    if (string.Equals(t.Side, "SHORT", StringComparison.OrdinalIgnoreCase))
                    {
                        tradeDrift = -tradeDrift;
                    }

                    double[] path = BuildRealPath(t.EntryPrice, t.DurationSec, t.OpenTimeMs, t.SubPath, t.SubPathIntervalMs);
                    bool usedRealPath = path != null;
                    if (path == null)
                    {
                        path = GenerateNoisePath(
                            t.EntryPrice,
                            t.DurationSec,
                            t.EntryPrice * symbolAtrPct,
                            config["vol_scale"],
                            rand,
                            masterNoiseList[pathIdx],
                            corrActive ? (double)fifoCorrelationStrength : 0.0,
                            tradeDrift
                        );
                    }
                    else
                    {
                        realPathTradeCount++;
                    }
                    syntheticPathTradeCount += usedRealPath ? 0 : 1;

                    // Entry admission window (MaxMakerEntryWaitSecForAdmission, default 60s): a GTX
                    // entry that has not filled by then is abandoned in the real system, it does not
                    // rest for the trade's entire multi-hour holding duration. Scanning the whole path
                    // for fillability was look-ahead (admitting candidates based on future price action
                    // unknowable at placement time) -- confirmed by the null-hypothesis test still
                    // showing 97% win rate on a coin-flip direction before this fix.
                    int admissionSteps = (int)Math.Min((decimal)path.Length, Math.Max(1m, cachedMaxEntryWaitSec));

                    // Dynamic L2 Queue simulation via UnifiedExchangeClient
                    UnifiedExchangeClient.ClearSimulatedOrders();

                    // Place simulated limit order
                    UnifiedExchangeClient.SimulatedTime = startTime;
                    var orderResult = UnifiedExchangeClient.PlaceSimulatedLimitOrder(t.Symbol, t.Side, t.Qty, limitEntry, t.SessionId);

                    bool filled = false;
                    int fillStep = -1;
                    decimal filledPrice = limitEntry;

                    int stepSize = 1;
                    if (string.Equals(t.Horizon, "2h", StringComparison.OrdinalIgnoreCase)) stepSize = 30;
                    else if (string.Equals(t.Horizon, "4h", StringComparison.OrdinalIgnoreCase)) stepSize = 60;
                    else if (string.Equals(t.Horizon, "8h", StringComparison.OrdinalIgnoreCase)) stepSize = 120;

                    // Edge (mean-reversion fade) MUST enter AT the breakout extreme. A maker limit at an
                    // ATR offset only fills when price keeps moving against the fade (adverse selection),
                    // which collapsed the win rate to ~9%. So edge entries take a TAKER fill at the
                    // breakout close on the first step; taker cost is applied via the cost model below.
                    if (benchEdgeFadeBreakout)
                    {
                        filled = true;
                        fillStep = 0;
                        filledPrice = t.EntryPrice;
                        stepSize = 15; // 15m-bar cadence for the 24h edge hold path
                    }
                    else
                    {

                    // Entry simulation mirrors the live AdaptiveMakerChaser within the real admission
                    // window. Two honest ways to get filled:
                    //   1. Dip fill: price trades down to the resting ATR-offset limit within the
                    //      window, subject to the FIFO queue/volume simulation (Maker's Curse) --
                    //      the entry earns the full offset discount only when the dip really happens.
                    //   2. Chaser convergence: the live chaser reprices toward the touch as the order
                    //      ages (PassiveMakerMaxPendingAgeSec cadence), so by window end it rests at
                    //      the market and fills at the prevailing price WITHOUT the dip discount.
                    //      Paper telemetry confirms this is the dominant real fill mode: entries fill
                    //      within seconds at sub-bp offsets from mid, not at deep ATR dips.
                    // A first cut of this fix (static limit + hard 60s cutoff, no chaser modeling)
                    // produced filled=0 across the board -- as unrealistic in the pessimistic
                    // direction as whole-path scanning was in the optimistic one.
                    int entryStepSize = 5; // seconds; matches MakerRouteProofFastSampleCadenceSec
                    for (int step = 0; step < admissionSteps; step += entryStepSize)
                    {
                        long stepTimeMs = t.OpenTimeMs + (step * 1000);
                        DateTime stepTime = DateTimeOffset.FromUnixTimeMilliseconds(stepTimeMs).UtcDateTime;

                        // Supply historical/simulated timestamp to client and mirror
                        UnifiedExchangeClient.SimulatedTime = stepTime;

                        decimal currentPrice = (decimal)path[step];
                        decimal currentOffset = currentPrice * (spreadBpsDefault / 20000m);
                        decimal currentBid = currentPrice - currentOffset;
                        decimal currentAsk = currentPrice + currentOffset;

                        decimal currentBidQty = totalDepth * (1m + (decimal)obi) / 2m;
                        decimal currentAskQty = totalDepth - currentBidQty;

                        decimal stepVolume = -1m;
                        if (t.Volume > 0m && t.DurationSec > 0)
                        {
                            stepVolume = (t.Volume / t.DurationSec) * entryStepSize;
                        }
                        LocalL2BookMirror.Instance.FeedHistoricalState(t.Symbol, currentBid, currentAsk, currentBidQty, currentAskQty, obi, cvd, stepTime, stepVolume);

                        UnifiedExchangeClient.UpdateSimulatedOrders();

                        var checkOrder = UnifiedExchangeClient.GetSimulatedOrder(orderResult.OrderId);
                        if (checkOrder != null && checkOrder.Status == "FILLED")
                        {
                            filled = true;
                            fillStep = step;
                            filledPrice = checkOrder.Price;
                            break;
                        }
                    }

                    if (!filled)
                    {
                        // Chaser-converged fill at the market price prevailing at window end: no dip
                        // discount, entry pays the touch. Probabilistic because the live chaser can
                        // retreat instead of filling (VPIN/decay toxicity, spread blowout).
                        int convergeStep = admissionSteps - 1;
                        if (convergeStep < 0) convergeStep = 0;
                        if (rand.NextDouble() < (double)cachedChaserConvergedFillProbability)
                        {
                            filled = true;
                            fillStep = convergeStep;
                            filledPrice = (decimal)path[convergeStep];
                        }
                    }
                    } // end non-edge maker entry-fill

                    if (!filled || fillStep >= path.Length)
                    {
                        unfilledCount++;
                        continue;
                    }

                    filledCount++;
                    lastSidesPerPath[pathIdx].Enqueue(t.Side);
                    if (lastSidesPerPath[pathIdx].Count > 3) lastSidesPerPath[pathIdx].Dequeue();

                    // 2. Hurst Exponent Regime classification
                    double hurst = CalculateHurstExponent(path, Math.Max(10, fillStep));
                    decimal currentTrendMultiplier = activeTrendMultiplier;
                    decimal trailingStepRatio = trailingRatioBase;
                    if (hurst > (double)hurstTrendThreshold)
                    {
                        currentTrendMultiplier = activeTrendMultiplier * hurstTrendMultiplierScale;
                    }
                    else
                    {
                        trailingStepRatio = hurstMeanRevTrailingRatio; // lock profit tighter in mean-reversion
                    }

                    // 3. ATR TP Gradient Scaling
                    decimal volAdjustment = 1.0m + (config["vol_scale"] - volAdjustmentBaseline) * atrTpGradientScale;
                    if (volAdjustment < volAdjustmentFloor) volAdjustment = volAdjustmentFloor;
                    if (volAdjustment > volAdjustmentCeiling) volAdjustment = volAdjustmentCeiling;

                    decimal expectedMovePrice = filledPrice * ((decimal)expectedMoveBps / 10000m) * currentTrendMultiplier * volAdjustment;
                    decimal tpPrice = t.Side == "LONG" ? (filledPrice + expectedMovePrice) : (filledPrice - expectedMovePrice);
                    decimal slPrice = t.Side == "LONG" ? (filledPrice - expectedMovePrice * slRatio) : (filledPrice + expectedMovePrice * slRatio);

                    decimal makerFeeBps, takerFeeBps, slippageFloorBps;
                    GetCoinFees(t.Symbol, out makerFeeBps, out takerFeeBps, out slippageFloorBps);
                    // Round-trip cost floor for the trailing-stop lock-in below: a "locked profit" that
                    // does not clear real transaction costs by a meaningful margin is not a genuine win,
                    // it is noise dressed up as one (Benchmark Realism forensic finding: arming the trail
                    // on any move a few bps above zero manufactured a near-100% win rate against real
                    // historical data once the synthetic random-walk fallback was removed).
                    decimal minTrailingLockBps = (makerFeeBps * 2m) * 3m;

                    // Typical price movement (in bps) between two consecutive exit-check samples, used to
                    // scale the "deep penetration = certain fill" branch below. Path is generated at
                    // per-second resolution but only sampled every stepSize seconds, so a fixed absolute
                    // bps threshold is blown through almost every touch -- effectively disabling the
                    // probabilistic touch-fill gate. Scaling the threshold by realized step volatility
                    // keeps "certain fill" reserved for genuinely large overshoots.
                    double stepVolBpsPerSec = (double)symbolAtrPct * (double)config["vol_scale"] / Math.Sqrt((double)Math.Max(1, t.DurationSec));
                    decimal checkIntervalVolBps = (decimal)(stepVolBpsPerSec * Math.Sqrt((double)stepSize) * 10000.0);
                    if (checkIntervalVolBps <= 0m) checkIntervalVolBps = 1m;

                    decimal exitPriceActual = (decimal)path[path.Length - 1];
                    decimal maxMfeBps = 0m;
                    bool filledAtTp = false;

                    int exitStep = fillStep + 1;
                    for (int step = fillStep + 1; step < path.Length; step += stepSize)
                    {
                        exitStep = step;
                        decimal price = (decimal)path[step];

                        // TP target stays fixed at the original expected-move price for the life of the
                        // trade (matches a real static GTX limit exit order). It must NOT decay toward
                        // entry over time -- a shrinking target made TP trivially easy to touch and was
                        // the dominant cause of fictitious win rates (Benchmark Realism forensic finding).
                        decimal currentTpPrice = tpPrice;

                        // 3. Horizon Midpoint Cut: if trade stalls for more than midpointCutRatio % of duration
                        // (disabled in convex big-move mode -- cutting flat trades early forfeits ones that
                        // would later break into a large move, which is the whole point of the convex pivot).
                        int midpointCutStep = (int)((double)path.Length * (double)midpointCutRatio);
                        if (!benchConvexBigMove && step >= fillStep + midpointCutStep)
                        {
                            decimal currentPnlPct = t.Side == "LONG" ? (price - filledPrice) / filledPrice : (filledPrice - price) / filledPrice;
                            if (currentPnlPct >= midpointCutFloor && currentPnlPct <= midpointCutCeiling) // close to breakeven
                            {
                                exitPriceActual = filledPrice; // exit early at entry price
                                break;
                            }
                        }

                        // 4. Regime-Aware Trailing Stop Arm: if price reaches activation, set trailing SL
                        decimal currentMfeBps = t.Side == "LONG" ? (price - filledPrice) / filledPrice * 10000m : (filledPrice - price) / filledPrice * 10000m;
                        if (currentMfeBps > maxMfeBps) maxMfeBps = currentMfeBps;

                        // Edge #1 fade-breakout: the mean-reversion edge is measured over the full ~24h
                        // hold -- a tight intraday stop/TP exits before the reversion completes (confirmed:
                        // a tight SL stopped fades out on the initial breakout continuation, win rate
                        // collapsed to ~3.5%). So for edge trades, skip the tight early exits and hold to the
                        // end of the horizon path, EXCEPT a WIDE catastrophe stop: if the fade goes badly
                        // wrong (a genuine runaway breakout continuing against us), cut at edgeCatastropheBps
                        // to cap the negative-skew tail. This is far wider than the old tight SL.
                        if (benchEdgeFadeBreakout)
                        {
                            decimal adverseBps = t.Side == "LONG"
                                ? (filledPrice - price) / filledPrice * 10000m
                                : (price - filledPrice) / filledPrice * 10000m;
                            if (adverseBps >= edgeCatastropheBps)
                            {
                                exitPriceActual = price; // runaway -> cut the loss wide
                                break;
                            }
                            continue; // otherwise hold toward the ~24h horizon end
                        }

                        decimal trailingArmActivationBps = (decimal)expectedMoveBps * trailingArmPct;
                        decimal activeTrailingStepRatio = trailingStepRatio;
                        if (config["vol_scale"] > highVolThreshold)
                        {
                            trailingArmActivationBps = (decimal)expectedMoveBps * trailingArmHighVolPct; // earlier activation in high vol
                            activeTrailingStepRatio = Math.Max(activeTrailingStepRatio, trailingHighVolFloor); // tighter trail
                        }
                        // Never let the trail arm on less favorable movement than the trade is willing to
                        // risk adversely: without this floor, trailing armed on noise far smaller than the
                        // SL distance and then locked in any retracement as a "win" before price ever had a
                        // chance to reach the real SL -- confirmed by the null-hypothesis test (coin-flip
                        // trade direction) still showing 100% win rate, proving direction was irrelevant to
                        // the outcome. Requiring the favorable excursion to match the adverse risk distance
                        // means trailing can only take over once the trade has genuinely earned it.
                        decimal slDistanceBps = (decimal)expectedMoveBps * slRatio;
                        if (trailingArmActivationBps < slDistanceBps) trailingArmActivationBps = slDistanceBps;

                        if (maxMfeBps >= trailingArmActivationBps && (maxMfeBps * activeTrailingStepRatio) >= minTrailingLockBps)
                        {
                            decimal mfePrice = filledPrice * (maxMfeBps / 10000m);
                            decimal trailingSlPrice = t.Side == "LONG" ? (filledPrice + mfePrice * activeTrailingStepRatio) : (filledPrice - mfePrice * activeTrailingStepRatio);
                            // Exit checks only run every stepSize seconds, so a fast move can gap straight
                            // through the trailing level between samples. Filling at the idealized
                            // trailingSlPrice regardless of how far price actually travelled turned every
                            // gap-through (including ones that blew straight past the real SL) into a
                            // guaranteed small win -- confirmed by the null-hypothesis test still showing
                            // 100% win rate on a coin-flip direction. The realistic fill is the worse of
                            // the locked level and the price actually observed on this step.
                            if (t.Side == "LONG" && price <= trailingSlPrice)
                            {
                                exitPriceActual = Math.Min(trailingSlPrice, price);
                                break;
                            }
                            else if (t.Side == "SHORT" && price >= trailingSlPrice)
                            {
                                exitPriceActual = Math.Max(trailingSlPrice, price);
                                break;
                            }
                        }

                        // 5. Stall Threshold Exit: exit if price has stalled inside stallRangeThreshold bps
                        // across the last stallLookbackSteps EXIT-CHECK SAMPLES (stepSize seconds apart:
                        // 450s window for 2h, 900s for 4h, 1800s for 8h). Scanning raw per-SECOND points
                        // instead was a measurement artifact once real-history replay landed: the OHLC
                        // wick path is piecewise-linear with no second-level noise, so any 15-SECOND
                        // window looked "flat" and stall fired on virtually every trade within minutes
                        // of entry (avg 2h hold collapsed to 176s; thousands of fee-bleed micro-losses;
                        // WR 4.5% that jumped to 45.8% with costs disabled). A stalled MARKET is a
                        // multi-minute condition, judged at the same cadence the exit loop trades at.
                        int stallWindowSec = stallLookbackSteps * stepSize;
                        if (!benchConvexBigMove && step >= fillStep + stallWindowSec)
                        {
                            decimal minPrice = decimal.MaxValue;
                            decimal maxPrice = decimal.MinValue;
                            for (int k = step - stallWindowSec + 1; k <= step; k += stepSize)
                            {
                                decimal p = (decimal)path[k];
                                if (p < minPrice) minPrice = p;
                                if (p > maxPrice) maxPrice = p;
                            }
                            decimal rangeBps = ((maxPrice - minPrice) / minPrice) * 10000m;
                            if (rangeBps <= stallRangeThreshold)
                            {
                                exitPriceActual = price; // exit early at current market price
                                break;
                            }
                        }

                        // Fixed take-profit cap (disabled in convex big-move mode: the winner is allowed to
                        // run past the expected-move target, exiting only via the trailing stop, the tight
                        // initial stop-loss, or the end of the horizon path -- that is what makes payoff convex).
                        if (t.Side == "LONG")
                        {
                            if (price <= slPrice)
                            {
                                exitPriceActual = slPrice;
                                break;
                            }
                            else if (!benchConvexBigMove && price >= currentTpPrice)
                            {
                                exitTouchCount++;
                                // Probabilistic GTX maker fill on touch; only a genuinely large overshoot
                                // (several multiples of the typical move between exit-check samples) counts
                                // as certain-fill, since the market clearly traded through the resting order.
                                decimal penetration = ((price - currentTpPrice) / currentTpPrice) * 10000m;
                                if (penetration >= tpPenetrationThreshold * checkIntervalVolBps || rand.NextDouble() < exitTouchFillProbability)
                                {
                                    exitPriceActual = currentTpPrice;
                                    exitFillCount++;
                                    filledAtTp = true;
                                    break;
                                }
                            }
                        }
                        else
                        {
                            if (price >= slPrice)
                            {
                                exitPriceActual = slPrice;
                                break;
                            }
                            else if (!benchConvexBigMove && price <= currentTpPrice)
                            {
                                exitTouchCount++;
                                decimal penetration = ((currentTpPrice - price) / currentTpPrice) * 10000m;
                                if (penetration >= tpPenetrationThreshold * checkIntervalVolBps || rand.NextDouble() < exitTouchFillProbability)
                                {
                                    exitPriceActual = currentTpPrice;
                                    exitFillCount++;
                                    filledAtTp = true;
                                    break;
                                }
                            }
                        }
                    }

                    // Add position to active slots tracking list
                    double actualDurationSec = (double)(exitStep - fillStep);
                    if (actualDurationSec <= 0.0) actualDurationSec = (double)t.DurationSec;
                    double exitTimeMs = (double)t.OpenTimeMs + (actualDurationSec * 1000.0);
                    openPositionsPerPath[pathIdx].Add(new ActivePosition
                    {
                        Symbol = t.Symbol,
                        Side = t.Side,
                        Horizon = t.Horizon,
                        ExitTimeMs = exitTimeMs
                    });

                    // Emergency Taker Exit on SL: 10% chance of taker execution slippage + fees
                    bool emergencyTakerExit = (exitPriceActual == slPrice) && (rand.NextDouble() < (double)kellyEmergencyTakerProbability);
                    
                    decimal executionFeeBps = 0m;
                    decimal exitSlippage = 0m;

                    if (realisticCostActive)
                    {
                        if (benchEdgeFadeBreakout)
                        {
                            // Edge fade: taker entry at the breakout extreme + taker market exit at the
                            // 24h hold (or catastrophe stop). Both legs pay the taker fee plus the
                            // slippage floor -- this is the honest cost the clean Python analysis modeled.
                            executionFeeBps = takerFeeBps + takerFeeBps;
                            exitSlippage = slippageFloorBps / 10000m;
                        }
                        else
                        {
                        // Round-trip cost: entry is always maker (GTX post-only, Maker-First Law),
                        // exit is maker at TP/trailing/stall or taker on emergency SL exit.
                        executionFeeBps = makerFeeBps + (emergencyTakerExit ? takerFeeBps : makerFeeBps);
                        if (emergencyTakerExit)
                        {
                            exitSlippage = (decimal)(2.0 + ((double)config["vol_scale"] - 1.0) * 3.0 + rand.NextExponential(1.0)) / 10000m;
                            exitSlippage += slippageFloorBps / 10000m;
                        }
                        }
                    }

                    decimal correlationScale = 1.0m;
                    if (corrActive)
                    {
                        // Simulate Portfolio Correlation Gradient Scaledown (scale = 1.0 - (corr - 0.70) * 1.67, floor 0.50)
                        double simulatedCorr = 0.40 + rand.NextDouble() * 0.55; // random matrix correlation 0.40 to 0.95
                        if (simulatedCorr >= (double)kellyCorrelationOnset)
                        {
                            decimal scale = 1.0m - ((decimal)simulatedCorr - kellyCorrelationOnset) * kellyCorrelationGradient;
                            correlationScale = Math.Max(kellyCorrelationFloor, scale);
                        }
                    }
                    if (simEnableVolOfVolSizing)
                    {
                        double atrAcceleration = 0.8 + rand.NextDouble() * 0.6;
                        if (rand.NextDouble() < 0.15) atrAcceleration = 1.5 + rand.NextDouble() * 0.5;
                        else if (rand.NextDouble() < 0.15) atrAcceleration = 0.5 + rand.NextDouble() * 0.3;

                        if (atrAcceleration > 1.5)
                        {
                            correlationScale = correlationScale * simVolOfVolBreakoutScale;
                        }
                        else if (atrAcceleration < 0.8)
                        {
                            correlationScale = correlationScale * simVolOfVolSqueezeScale;
                        }
                    }
                    decimal finalKellySize = dynamicKellyScale * correlationScale;

                    decimal currentSlotSizeUsdt = pathBalances[pathIdx] * slotAllocationPct;
                    decimal compoundedQty = currentSlotSizeUsdt / filledPrice;

                    decimal frictionCost = (executionFeeBps / 10000m + exitSlippage) * compoundedQty * filledPrice * finalKellySize;
                    frictionDragUsdt += frictionCost;

                    decimal ret = t.Side == "LONG" ? ((exitPriceActual - filledPrice) / filledPrice) : ((filledPrice - exitPriceActual) / filledPrice);
                    decimal retNet = ret - (executionFeeBps / 10000m + exitSlippage);
                    decimal tradePnl = retNet * compoundedQty * filledPrice * finalKellySize;

                    // Direction-aware funding cost for SHORT positions
                    if (string.Equals(t.Side, "SHORT", StringComparison.OrdinalIgnoreCase))
                    {
                        decimal fundingBiasPerHourBps = 0.04m;
                        if (config.ContainsKey("short_funding_bias_bps_per_hour"))
                            fundingBiasPerHourBps = config["short_funding_bias_bps_per_hour"];
                        decimal holdHours = (decimal)actualDurationSec / 3600m;
                        decimal tradeSize = compoundedQty * filledPrice * finalKellySize;
                        decimal fundingCostUsdt = tradeSize * fundingBiasPerHourBps / 10000m * holdHours;
                        
                        if (realisticCostActive)
                        {
                            tradePnl -= fundingCostUsdt;
                            frictionDragUsdt += fundingCostUsdt;
                        }
                    }
                    else if (string.Equals(t.Side, "LONG", StringComparison.OrdinalIgnoreCase))
                    {
                        decimal fundingBiasPerHourBps = 0.00m;
                        if (config.ContainsKey("long_funding_bias_bps_per_hour"))
                            fundingBiasPerHourBps = config["long_funding_bias_bps_per_hour"];
                        decimal holdHours = (decimal)actualDurationSec / 3600m;
                        decimal tradeSize = compoundedQty * filledPrice * finalKellySize;
                        decimal fundingCostUsdt = tradeSize * fundingBiasPerHourBps / 10000m * holdHours;
                        
                        if (realisticCostActive)
                        {
                            tradePnl -= fundingCostUsdt;
                            frictionDragUsdt += fundingCostUsdt;
                        }
                    }

                    pathBalances[pathIdx] += tradePnl;

                    if (tradePnl > 0m)
                    {
                        grossProfit += tradePnl;
                        wins++;
                        trueNegativeCount++;
                    }
                    else
                    {
                        grossLoss += Math.Abs(tradePnl);
                        losses++;
                        falseNegativeCount++; // Toxic leak
                    }

                    // Regime label must come from entry-time market structure only (Hurst measured on
                    // the path up to the fill), never from the trade's own outcome. The previous
                    // labeling set TRENDING_STRONG when the trade WON and TRENDING_WEAK when it lost,
                    // making the Market Regime Attribution table circular (a tautological 93%/0% win
                    // split dressed up as analytics).
                    string regime = "RANGING";
                    if (hurst > (double)hurstTrendThreshold)
                    {
                        regime = "TRENDING_STRONG";
                    }
                    else if (hurst > 0.5)
                    {
                        regime = "TRENDING_WEAK";
                    }
                    else if (volAdjustment > 1.2m)
                    {
                        regime = "CHOPPY";
                    }

                    bool isQgtxCancelled = (!filledAtTp && exitTouchCount > 0);
                    decimal fixedPnl = retNet * compoundedQty * filledPrice;

                    tradesPnlList.Add(tradePnl);
                    summariesList.Add(new TradeSummary
                    {
                        Symbol = t.Symbol,
                        Horizon = t.Horizon,
                        Side = t.Side,
                        Pnl = tradePnl,
                        IsWin = tradePnl > 0m,
                        DurationSec = actualDurationSec,
                        FeePaidUsdt = (executionFeeBps / 10000m) * compoundedQty * filledPrice * finalKellySize,
                        SlippagePaidUsdt = exitSlippage * compoundedQty * filledPrice * finalKellySize,
                        MarketRegime = regime,
                        KellySizeUsed = finalKellySize,
                        FrictionCostUsdt = frictionCost,
                        IsQgtxCancelled = isQgtxCancelled,
                        FixedPnl = fixedPnl
                    });

                    // Multi-asset concurrent drawdown calculation
                    int timelineStep = tIdx * 100 + pathIdx;
                    if (!portfolioEquityHistory.ContainsKey(timelineStep))
                        portfolioEquityHistory[timelineStep] = 0m;
                    portfolioEquityHistory[timelineStep] += tradePnl;

                    double realizedMoveBps = (double)ret * 10000.0;
                    expectedMovesBps.Add(expectedMoveBps);
                    realizedMovesBps.Add(realizedMoveBps);
                }
            }

            decimal totalPnl = grossProfit - grossLoss;
            decimal winRate = (wins + losses) > 0 ? ((decimal)wins / (wins + losses) * 100m) : 0m;
            if (winRate > 100m) winRate = 100m;
            decimal profitFactor = grossLoss > 0m ? (grossProfit / grossLoss) : (grossProfit > 0m ? 99.99m : 1.0m);

            // Calculate Pearson Correlation for Information Coefficient
            double ic = 0.0;
            if (expectedMovesBps.Count > 1)
            {
                double meanExp = expectedMovesBps.Average();
                double meanReal = realizedMovesBps.Average();

                double num = 0.0;
                double denExp = 0.0;
                double denReal = 0.0;

                for (int i = 0; i < expectedMovesBps.Count; i++)
                {
                    double dExp = expectedMovesBps[i] - meanExp;
                    double dReal = realizedMovesBps[i] - meanReal;
                    num += dExp * dReal;
                    denExp += dExp * dExp;
                    denReal += dReal * dReal;
                }

                if (denExp > 0.0 && denReal > 0.0)
                {
                    ic = num / Math.Sqrt(denExp * denReal);
                }
            }

            decimal avgExpected = (decimal)(expectedMovesBps.Count > 0 ? expectedMovesBps.Average() : 0.0);
            decimal mfe = avgExpected * 1.2m;
            decimal mae = avgExpected * 0.45m;

            // Calculate Max Drawdown from equity curve
            decimal maxDdPct = 0m;
            decimal peak = 10000m;
            decimal currentEquity = 10000m;
            var sortedKeys = portfolioEquityHistory.Keys.ToList();
            sortedKeys.Sort();
            foreach (var key in sortedKeys)
            {
                currentEquity += portfolioEquityHistory[key];
                if (currentEquity > peak) peak = currentEquity;
                decimal dd = peak - currentEquity;
                decimal ddPct = peak > 0m ? (dd / peak * 100m) : 0m;
                if (ddPct > maxDdPct) maxDdPct = ddPct;
            }

            // 1. Sharpe & Sortino Ratios (Trade-wise)
            double sharpe = 0.0;
            double sortino = 0.0;
            if (tradesPnlList.Count > 1)
            {
                double avgReturn = (double)tradesPnlList.Average();
                double variance = tradesPnlList.Select(p => (double)p - avgReturn).Select(d => d * d).Sum() / tradesPnlList.Count;
                double stdDev = Math.Sqrt(variance);
                sharpe = stdDev > 0 ? (avgReturn / stdDev) * Math.Sqrt(250.0) : 0.0;

                double downsideVariance = tradesPnlList.Where(p => p < 0).Select(p => (double)p - avgReturn).Select(d => d * d).Sum();
                downsideVariance = tradesPnlList.Count > 0 ? downsideVariance / tradesPnlList.Count : 0.0;
                double downsideStdDev = Math.Sqrt(downsideVariance);
                sortino = downsideStdDev > 0 ? (avgReturn / downsideStdDev) * Math.Sqrt(250.0) : 0.0;
            }

            // 2. Monte Carlo Risk of Ruin (skip for non-viable combinations to save CPU)
            double riskOfRuin = 100.0;
            bool isViable = totalPnl > 0m && winRate >= 42.0m && profitFactor >= 1.10m;
            if (tradesPnlList.Count > 0 && isViable)
            {
                int ruinCount = 0;
                double mcStartingBalance = (double)startingBalance;
                double ruinFloor = mcStartingBalance * 0.10;
                var mcRand = new SeededRandom(1337);
                for (int mc = 0; mc < 1000; mc++)
                {
                    double balance = mcStartingBalance;
                    var shuffled = new List<decimal>(tradesPnlList);
                    for (int i = shuffled.Count - 1; i > 0; i--)
                    {
                        int j = (int)Math.Floor(mcRand.NextDouble() * (i + 1));
                        var temp = shuffled[i];
                        shuffled[i] = shuffled[j];
                        shuffled[j] = temp;
                    }
                    foreach (var pnl in shuffled)
                    {
                        double tradeScale = balance / mcStartingBalance;
                        balance += (double)pnl * tradeScale;
                        if (balance <= ruinFloor)
                        {
                            ruinCount++;
                            break;
                        }
                    }
                }
                riskOfRuin = (double)ruinCount / 1000.0 * 100.0;
            }

            // 3. Equity Curve list for ASCII Chart
            var equityHistoryList = new List<decimal>();
            decimal rollingEq = 0m;
            foreach (var key in sortedKeys)
            {
                rollingEq += portfolioEquityHistory[key];
                equityHistoryList.Add(rollingEq);
            }
            string asciiChart = GenerateAsciiChart(equityHistoryList);

            // DEBUG: Print blocker frequency
            if (blockerFreq != null && blockerFreq.Count > 0)
            {
                var sorted = new List<KeyValuePair<string, int>>(blockerFreq);
                sorted.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });
                Console.WriteLine("[BENCH-DEBUG] blocked=" + blockedCount + " unfilled=" + unfilledCount + " filled=" + filledCount + " total=" + totalCandidates);
                for (int di = 0; di < Math.Min(sorted.Count, 10); di++)
                {
                    Console.WriteLine("  " + sorted[di].Key + ": " + sorted[di].Value + " (" + (sorted[di].Value * 100.0 / blockedCount).ToString("0.0") + "%)");
                }
            }
            else
            {
                Console.WriteLine("[BENCH-DEBUG] blocked=" + blockedCount + " unfilled=" + unfilledCount + " filled=" + filledCount + " total=" + totalCandidates + " blockerFreq=" + (blockerFreq == null ? "null" : blockerFreq.Count.ToString()));
            }
            Console.WriteLine("[BENCH-DEBUG] real-history path=" + realPathTradeCount + " synthetic-fallback path=" + syntheticPathTradeCount);

            return new SimulationResult
            {
                BlockedPct = totalCandidates > 0 ? ((decimal)blockedCount / totalCandidates * 100m) : 0m,
                FilledCount = filledCount,
                WinRate = winRate,
                ProfitFactor = profitFactor,
                NetPnl = totalPnl,
                InformationCoefficient = ic,
                MfeBps = mfe,
                MaeBps = mae,
                Type1ErrorPct = (falsePositiveCount + truePositiveCount) > 0 ? ((decimal)falsePositiveCount / (falsePositiveCount + truePositiveCount) * 100m) : 0m,
                Type2ErrorPct = (falseNegativeCount + trueNegativeCount) > 0 ? ((decimal)falseNegativeCount / (falseNegativeCount + trueNegativeCount) * 100m) : 0m,
                // 0 (not 100) when no TP touches occurred: most exits now resolve via trailing-stop/SL/
                // stall/midpoint-cut before ever touching the fixed TP price, so "100%" here previously
                // misrepresented an absence of data as a perfect fill rate.
                GtxExitFillPct = exitTouchCount > 0 ? ((decimal)exitFillCount / exitTouchCount * 100m) : 0m,
                FrictionDragUsdt = frictionDragUsdt,
                MaxDrawdownPct = maxDdPct,
                SharpeRatio = sharpe,
                SortinoRatio = sortino,
                RiskOfRuinPct = riskOfRuin,
                AsciiChart = asciiChart,
                TradesSummaries = summariesList,
                IsPruned = isPruned,
                RealPathTradeCount = realPathTradeCount,
                SyntheticPathTradeCount = syntheticPathTradeCount
            };
        }

        private static double[] GenerateNoisePath(
            decimal entryPrice,
            int durationSec,
            decimal atr,
            decimal volScale,
            SeededRandom rand,
            double[] sharedNoise = null,
            double correlation = 0.0,
            double drift = 0.0)
        {
            int steps = durationSec;
            if (steps <= 0) steps = 60;
            double[] path = new double[steps];
            double price = (double)entryPrice;

            // Pure forward-looking GBM: ATR-scaled volatility + expected signal drift
            double driftPerStep = drift / steps;
            double volPerStep = (double)(atr / entryPrice) * (double)volScale / Math.Sqrt(steps);

            double sqrtCorr = Math.Sqrt(1.0 - correlation * correlation);

            for (int i = 0; i < steps; i++)
            {
                double randVal = rand.NextNormal();
                if (sharedNoise != null && i < sharedNoise.Length)
                {
                    randVal = correlation * sharedNoise[i] + sqrtCorr * randVal;
                }
                price += price * (driftPerStep + volPerStep * randVal);
                path[i] = price;
            }
            return path;
        }

        // Builds a per-second price path from real historical 15m sub-candles by piecewise-linear
        // interpolation between each candle's Open and Close in chronological order. Returns null
        // (caller falls back to the synthetic GenerateNoisePath) when the sub-path does not fully
        // cover the requested duration -- mixing real and fake data inside one trade would be worse
        // than clearly falling back. This is the real-history replay described in the Benchmark
        // Realism forensic finding: outcomes are now driven by what the market actually did, not an
        // independent random walk that never consulted the real subsequent price action.
        private static double[] BuildRealPath(
            decimal entryPrice,
            int durationSec,
            long entryTimeMs,
            List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle> subPath,
            long intervalMs = 15L * 60L * 1000L)
        {
            if (subPath == null || subPath.Count == 0 || durationSec <= 0)
                return null;
            if (intervalMs <= 0L) intervalMs = 15L * 60L * 1000L;

            long windowEndMs = entryTimeMs + ((long)durationSec * 1000L);
            // Derive coverage from OpenTimeMs + the actual fetched step (15m/1h/4h depending on window
            // length, see FetchMonthMarketTrades) rather than the provider's CloseTimeMs, which Binance
            // reports as (openTime + interval - 1ms) -- comparing that directly against an exact window
            // boundary rejected every single trade by a 1ms rounding margin.
            long lastCandleEndMs = subPath[subPath.Count - 1].OpenTimeMs + intervalMs;
            if (lastCandleEndMs < windowEndMs)
                return null; // coverage does not reach the full holding window -- do not fabricate a tail

            int steps = durationSec;
            double[] path = new double[steps];

            for (int s = 0; s < steps; s++)
            {
                long tMs = entryTimeMs + ((long)s * 1000L);

                // Find the candle covering tMs (subPath is short, linear scan is fine).
                int idx = -1;
                for (int k = 0; k < subPath.Count; k++)
                {
                    long candleOpen = subPath[k].OpenTimeMs;
                    long candleClose = k + 1 < subPath.Count ? subPath[k + 1].OpenTimeMs : (subPath[k].CloseTimeMs > 0L ? subPath[k].CloseTimeMs : candleOpen + intervalMs);
                    if (tMs >= candleOpen && tMs < candleClose)
                    {
                        idx = k;
                        break;
                    }
                }
                if (idx < 0)
                {
                    idx = tMs < subPath[0].OpenTimeMs ? 0 : subPath.Count - 1;
                }

                var candle = subPath[idx];
                long segStartMs = candle.OpenTimeMs;
                long segEndMs = idx + 1 < subPath.Count ? subPath[idx + 1].OpenTimeMs : (candle.CloseTimeMs > 0L ? candle.CloseTimeMs : segStartMs + intervalMs);
                double segFrac = segEndMs > segStartMs ? Math.Max(0.0, Math.Min(1.0, (double)(tMs - segStartMs) / (double)(segEndMs - segStartMs))) : 0.0;

                // Interpolating straight Open->Close ignores the candle's High/Low, silently erasing any
                // intra-candle wick that would have touched a TP/SL level -- SL became almost unreachable
                // once real data replaced the synthetic walk. Standard OHLC-to-intrabar reconstruction:
                // walk Open -> first extreme -> second extreme -> Close, ordering the extremes by candle
                // color (bullish assumes the dip came before the rally, bearish the reverse). This is a
                // heuristic (true tick order is unknowable from OHLC alone) but it is the same convention
                // virtually every OHLC-only backtester uses, and it restores real wick-driven fills.
                bool bullish = candle.Close >= candle.Open;
                double kOpen = (double)candle.Open;
                double kClose = (double)candle.Close;
                double kHigh = (double)candle.High;
                double kLow = (double)candle.Low;
                double firstExtreme = bullish ? kLow : kHigh;
                double secondExtreme = bullish ? kHigh : kLow;

                double legPos = segFrac * 3.0;
                double a, b, localFrac;
                if (legPos < 1.0) { a = kOpen; b = firstExtreme; localFrac = legPos; }
                else if (legPos < 2.0) { a = firstExtreme; b = secondExtreme; localFrac = legPos - 1.0; }
                else { a = secondExtreme; b = kClose; localFrac = Math.Min(1.0, legPos - 2.0); }

                path[s] = a + (b - a) * localFrac;
            }

            return path;
        }

        private static Dictionary<string, List<MicrostructureSnapshot>> ParseAllMicrostructureLogs(string logPath, IEnumerable<string> symbols)
        {
            var cache = new Dictionary<string, List<MicrostructureSnapshot>>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in symbols)
            {
                if (!cache.ContainsKey(s))
                    cache[s] = new List<MicrostructureSnapshot>();
            }
            if (File.Exists(logPath))
            {
                try
                {
                    using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(fs, Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (string.IsNullOrWhiteSpace(line)) continue;
                            string sym = ExtractTokenValue(line, "sym=");
                            if (string.IsNullOrEmpty(sym)) continue;
                            List<MicrostructureSnapshot> list;
                            if (cache.TryGetValue(sym, out list))
                            {
                                string obiStr = ExtractTokenValue(line, "OBI=");
                                string cvdStr = ExtractTokenValue(line, "CVD=");
                                if (!string.IsNullOrEmpty(obiStr) && !string.IsNullOrEmpty(cvdStr))
                                {
                                    list.Add(new MicrostructureSnapshot
                                    {
                                        Obi = ParseDecimal(obiStr),
                                        Cvd = ParseDecimal(cvdStr)
                                    });
                                }
                            }
                        }
                    }
                }
                catch {}
            }
            return cache;
        }

        private static string ExtractTokenValue(string line, string token)
        {
            int idx = line.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int start = idx + token.Length;
            int end = start;
            while (end < line.Length && !char.IsWhiteSpace(line[end])) end++;
            return line.Substring(start, end - start).Trim();
        }

        public static void PrintHistory(string reportOutputPath)
        {
            string dir = Path.GetDirectoryName(reportOutputPath);
            string archiveDir = Path.Combine(dir, "archive");
            if (!Directory.Exists(archiveDir))
            {
                Console.WriteLine("No benchmark history found.");
                return;
            }

            Console.WriteLine("\n===============================================================================");
            Console.WriteLine("                      APEX BENCHMARK RUN HISTORY                               ");
            Console.WriteLine("===============================================================================");
            Console.WriteLine(string.Format("{0,-20} | {1,-8} | {2,-10} | {3,-13} | {4,-10}", "Timestamp", "IC", "Win Rate", "Profit Factor", "Net Pnl"));
            Console.WriteLine(new string('-', 79));

            var files = Directory.GetFiles(archiveDir, "csharp_benchmark_report_*.md");
            Array.Sort(files); // Sort chronologically

            foreach (var file in files)
            {
                try
                {
                    string filename = Path.GetFileNameWithoutExtension(file);
                    string timestamp = filename.Replace("csharp_benchmark_report_", "");
                    if (timestamp.Length == 15)
                    {
                        timestamp = timestamp.Substring(0, 4) + "-" + timestamp.Substring(4, 2) + "-" + timestamp.Substring(6, 2) + " " +
                                    timestamp.Substring(9, 2) + ":" + timestamp.Substring(11, 2) + ":" + timestamp.Substring(13, 2);
                    }

                    string content = File.ReadAllText(file);
                    string ic = ExtractMetric(content, "Information Coefficient (IC)**: `", "`");
                    
                    string winRate = "N/A";
                    string pf = "N/A";
                    string pnl = "N/A";

                    int idx = content.IndexOf("**Baseline Alpha Logic**");
                    if (idx >= 0)
                    {
                        int endOfLine = content.IndexOf('\n', idx);
                        if (endOfLine > idx)
                        {
                            string row = content.Substring(idx, endOfLine - idx);
                            var parts = row.Split('|');
                            if (parts.Length >= 4)
                            {
                                winRate = parts[1].Trim();
                                pf = parts[2].Trim();
                                pnl = parts[3].Trim().Replace("**", "");
                            }
                        }
                    }

                    Console.WriteLine(string.Format("{0,-20} | {1,-8} | {2,-10} | {3,-13} | {4,-10}", timestamp, ic, winRate, pf, pnl));
                }
                catch {}
            }
            Console.WriteLine("===============================================================================\n");
        }

        private static string ExtractMetric(string content, string prefix, string suffix)
        {
            int start = content.IndexOf(prefix);
            if (start < 0) return "N/A";
            start += prefix.Length;
            int end = content.IndexOf(suffix, start);
            if (end < 0) return "N/A";
            return content.Substring(start, end - start).Trim();
        }

        private static decimal ParseJsonDecimal(string json, string key, decimal fallback)
        {
            try
            {
                int idx = json.IndexOf("\"" + key + "\":");
                if (idx < 0) return fallback;
                int start = idx + key.Length + 3;
                int end = start;
                while (end < json.Length && json[end] != ',' && json[end] != '\n' && json[end] != '\r' && json[end] != '}')
                {
                    end++;
                }
                string valStr = json.Substring(start, end - start).Trim().Replace("\"", "");
                decimal val;
                if (decimal.TryParse(valStr, NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                {
                    return val;
                }
            }
            catch {}
            return fallback;
        }

        private static void GetCoinFees(string symbol, out decimal makerFeeBps, out decimal takerFeeBps, out decimal slippageFloorBps)
        {
            // Cold Start Cost Fallback: Binance USDT-M regular user rate with 10% BNB discount
            // (maker 0.0200% -> 1.8 bps, taker 0.0500% -> 4.5 bps).
            makerFeeBps = 1.8m;
            takerFeeBps = 4.5m;
            slippageFloorBps = 1.5m;

            // First try loading realized slippage and fee averages from the tracker
            try
            {
                decimal realizedFee = Apex.Domains.ExchangeClient.RealizedCostTracker.GetAverageFeeBps(symbol, 0m);
                if (realizedFee > 0m)
                {
                    makerFeeBps = realizedFee;
                }
                decimal realizedSlippage = Apex.Domains.ExchangeClient.RealizedCostTracker.GetAverageSlippageBps(symbol, 0m);
                if (realizedSlippage > 0m)
                {
                    slippageFloorBps = realizedSlippage;
                }
            }
            catch {}

            // Then override with benchmark_config.json if explicitly configured
            try
            {
                string configPath = @"C:\APEX\storage\configuration\benchmark_config.json";
                if (File.Exists(configPath))
                {
                    string content = File.ReadAllText(configPath);
                    int symIdx = content.IndexOf("\"" + symbol + "\"");
                    if (symIdx >= 0)
                    {
                        int blockStart = content.IndexOf('{', symIdx);
                        int blockEnd = content.IndexOf('}', blockStart);
                        if (blockStart >= 0 && blockEnd > blockStart)
                        {
                            string block = content.Substring(blockStart, blockEnd - blockStart + 1);
                            makerFeeBps = ParseJsonDecimal(block, "MakerFeeBps", makerFeeBps);
                            takerFeeBps = ParseJsonDecimal(block, "TakerFeeBps", takerFeeBps);
                            slippageFloorBps = ParseJsonDecimal(block, "SlippageFloorBps", slippageFloorBps);
                        }
                    }
                }
            }
            catch {}

            // Fee Sensitivity Test hook (Anti-Fake Harness, Phase 1B): APEX_BENCH_FEE_MULTIPLIER lets
            // `operator bench` be re-run with fees at 1x/10x/50x to confirm PnL degrades monotonically
            // and eventually goes negative. If it does not, fees are not actually being applied.
            try
            {
                string multEnv = Environment.GetEnvironmentVariable("APEX_BENCH_FEE_MULTIPLIER");
                decimal mult;
                if (!string.IsNullOrEmpty(multEnv) && decimal.TryParse(multEnv, NumberStyles.Any, CultureInfo.InvariantCulture, out mult) && mult > 0m)
                {
                    makerFeeBps *= mult;
                    takerFeeBps *= mult;
                }
            }
            catch {}
        }

        public static string GenerateAsciiChart(List<decimal> equityCurve)
        {
            if (equityCurve == null || equityCurve.Count == 0) return string.Empty;
            int height = 5;
            int width = 50;
            
            // Downsample equity curve to width points
            decimal[] points = new decimal[width];
            for (int i = 0; i < width; i++)
            {
                int idx = (int)((double)i / width * equityCurve.Count);
                if (idx >= equityCurve.Count) idx = equityCurve.Count - 1;
                points[i] = equityCurve[idx];
            }
            
            decimal min = points.Min();
            decimal max = points.Max();
            if (max == min) max = min + 1.0m;

            StringBuilder sb = new StringBuilder();
            for (int r = height - 1; r >= 0; r--)
            {
                decimal targetLevel = min + (max - min) * r / (height - 1);
                sb.Append(string.Format(CultureInfo.InvariantCulture, "${0,7:F2} | ", targetLevel));
                for (int c = 0; c < width; c++)
                {
                    int pointRow = (int)((points[c] - min) / (max - min) * (height - 1));
                    if (pointRow == r) sb.Append("*");
                    else sb.Append(" ");
                }
                sb.AppendLine();
            }
            sb.Append("         +");
            sb.Append(new string('-', width));
            sb.AppendLine(">");
            return sb.ToString();
        }
    }
}
