using System;

using System.Collections.Generic;



namespace Apex.Domains.DecisionKernel

{

    public sealed class MarketRegimeDetector

    {

        // -------------------------------------------------------------------

        //  Regime constants

        // -------------------------------------------------------------------

        public const string RegimeTrendingUp = "TRENDING_UP";

        public const string RegimeTrendingDown = "TRENDING_DOWN";

        public const string RegimeViolentSqueezeUp = "VIOLENT_SQUEEZE_UP";

        public const string RegimeViolentSqueezeDown = "VIOLENT_SQUEEZE_DOWN";

        public const string RegimeRanging = "RANGING";

        public const string RegimeChoppy = "CHOPPY";

        public const string RegimeUnknown = "UNKNOWN";



        // -------------------------------------------------------------------

        //  Singleton

        // -------------------------------------------------------------------

        private static readonly MarketRegimeDetector instance = new MarketRegimeDetector();

        public static MarketRegimeDetector Instance { get { return instance; } }



        // -------------------------------------------------------------------

        //  Per-symbol state dictionary

        // -------------------------------------------------------------------

        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SymbolRegimeState> symbolStates =

            new System.Collections.Concurrent.ConcurrentDictionary<string, SymbolRegimeState>(StringComparer.OrdinalIgnoreCase);



        private MarketRegimeDetector() { }

        // symbolStates is a shared per-process cache keyed by symbol -- correct for live trading
        // (one real market per symbol, all workers should see the same regime history), but under
        // the calibration tournament's Parallel.ForEach, concurrent candidates simulating the SAME
        // symbol over the SAME replayed history race on the SAME SymbolRegimeState object, letting
        // one candidate's simulated price path pollute another's regime detection mid-run. Salting
        // the key with the current thread id while APEX_BENCHMARK_RUNNING is set gives each parallel
        // tournament worker its own isolated state per symbol without touching the live-trading path.
        private static string BenchmarkScopedKey(string symbol)
        {
            if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", StringComparison.OrdinalIgnoreCase))
            {
                return System.Threading.Thread.CurrentThread.ManagedThreadId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + symbol;
            }
            return symbol;
        }

        // Thread-id salting isolates candidates on DIFFERENT threads, but a pool thread that runs
        // candidate A and then candidate B within the same Parallel.ForEach stage still finds A's
        // entries under its own thread-id prefix and would reuse them for B unless explicitly
        // cleared -- must be called at the very start of every RunSimulation.
        public void ResetBenchmarkState()
        {
            if (!string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", StringComparison.OrdinalIgnoreCase))
                return;
            string prefix = System.Threading.Thread.CurrentThread.ManagedThreadId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":";
            foreach (string k in new List<string>(symbolStates.Keys))
            {
                if (k.StartsWith(prefix, StringComparison.Ordinal))
                {
                    SymbolRegimeState removed;
                    symbolStates.TryRemove(k, out removed);
                }
            }
            lock (_spreadLock)
            {
                foreach (string k in new List<string>(_averageSpreads.Keys))
                {
                    if (k.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        _averageSpreads.Remove(k);
                        _spreadCounts.Remove(k);
                    }
                }
            }
        }



        // -------------------------------------------------------------------

        //  RecordPrice — called externally each tick

        // -------------------------------------------------------------------

        public void RecordPrice(string symbol, decimal mid)

        {

            if (string.IsNullOrEmpty(symbol) || mid <= 0m) return;

            DateTime now = DateTime.UtcNow;

            string key = BenchmarkScopedKey(symbol);

            SymbolRegimeState state;

            if (!symbolStates.TryGetValue(key, out state))

            {

                state = new SymbolRegimeState();

                symbolStates.TryAdd(key, state);

                state = symbolStates[key]; // Ensure we use the exact one in the dictionary

            }



            state.Record(mid, now);

        }



        // -------------------------------------------------------------------

        //  Detect — main public method

        // -------------------------------------------------------------------

        public string Detect(string symbol, decimal currentBid, decimal currentAsk, string horizon = null)

        {

            if (string.IsNullOrEmpty(symbol)) return RegimeUnknown;

            if (currentBid <= 0m || currentAsk <= 0m) return RegimeUnknown;



            decimal mid = (currentBid + currentAsk) * 0.5m;

            if (mid <= 0m) return RegimeUnknown;



            decimal atrBps = VolatilityEngine.Instance.GetAtrBps(symbol, mid);
            if (atrBps <= 0m)
            {
                atrBps = VolatilityEngine.Instance.GetStandardDeviationBps(symbol, mid);
            }



            SymbolRegimeState state;

            if (!symbolStates.TryGetValue(BenchmarkScopedKey(symbol), out state))

            {

                return RegimeUnknown;

            }



            int rangeWindow = 60;

            int directionalWindow = 20;

            if (horizon != null)

            {

                if (string.Equals(horizon, "1m", StringComparison.OrdinalIgnoreCase))

                {

                    rangeWindow = 20;

                    directionalWindow = 8;

                }

                else if (string.Equals(horizon, "5m", StringComparison.OrdinalIgnoreCase))

                {

                    rangeWindow = 30;

                    directionalWindow = 12;

                }

                else if (string.Equals(horizon, "15m", StringComparison.OrdinalIgnoreCase))

                {

                    rangeWindow = 40;

                    directionalWindow = 16;

                }

                else if (string.Equals(horizon, "30m", StringComparison.OrdinalIgnoreCase))

                {

                    rangeWindow = 50;

                    directionalWindow = 18;

                }

            }

            decimal currentSpreadBps = mid > 0m ? ((currentAsk - currentBid) / mid) * 10000m : 0m;
            decimal histAvgSpread = UpdateAndGetHistoricalAverageSpread(symbol, currentSpreadBps);

            if (atrBps > 15.0m || (histAvgSpread > 0m && currentSpreadBps > 3m * histAvgSpread))
            {
                rangeWindow = 20;
                directionalWindow = 8;
            }



            int recordCount;

            decimal rangeBps;

            decimal directionalRatio;

            int netDirection; // +1 up, -1 down, 0 neutral



            while (true)

            {

                int seq1 = state.WriteSequence;

                if (seq1 % 2 != 0)

                {

                    continue;

                }



                recordCount = state.Count;

                if (recordCount < 10)

                {

                    int seq2 = state.WriteSequence;

                    if (seq1 == seq2)

                    {

                        return RegimeUnknown;

                    }

                    continue;

                }



                rangeBps = state.ComputeRangeBps(rangeWindow);

                int sameDirectionCount;

                int totalMoves;

                state.ComputeDirectionalConsistency(directionalWindow, out sameDirectionCount, out totalMoves, out netDirection);



                int seq2Final = state.WriteSequence;

                if (seq1 == seq2Final)

                {

                    if (totalMoves < 1)

                    {

                        return RegimeUnknown;

                    }

                    directionalRatio = (decimal)sameDirectionCount / (decimal)totalMoves;

                    break;

                }

            }



            // Decision matrix



            // PNL-OPT SQUEEZE: Detect fat-tail breakouts (> 2.5x normal ATR and highly directional)

            if (rangeBps > atrBps * 2.5m && directionalRatio > 0.80m && atrBps > 10m)

            {

                return netDirection >= 0 ? RegimeViolentSqueezeUp : RegimeViolentSqueezeDown;

            }



            if (atrBps > 10m && directionalRatio > 0.65m)

            {

                return netDirection >= 0 ? RegimeTrendingUp : RegimeTrendingDown;

            }



            if (atrBps < 10m && rangeBps < 20m)

            {

                return RegimeRanging;

            }



            if (atrBps > 20m && directionalRatio < 0.40m)

            {

                return RegimeChoppy;

            }



            // Default safe

            return RegimeUnknown; // PNL-OPT F4: neutral default avoids artificially tightening TP

        }

        public double GetHurstExponent(string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return 0.5;
            SymbolRegimeState state;
            if (!symbolStates.TryGetValue(BenchmarkScopedKey(symbol), out state))
            {
                return 0.5;
            }
            lock (state.SyncRoot)
            {
                return state.CalculateHurstExponent();
            }
        }

        // -------------------------------------------------------------------

        //  GetRegimeHoldMultiplier

        // -------------------------------------------------------------------

        public decimal GetRegimeHoldMultiplier(string regime)

        {

            if (string.IsNullOrEmpty(regime)) return 1.0m;



            if (string.Equals(regime, RegimeViolentSqueezeUp, StringComparison.OrdinalIgnoreCase)

                || string.Equals(regime, RegimeViolentSqueezeDown, StringComparison.OrdinalIgnoreCase))

            {

                return 2.5m; // Squeezes run long

            }



            if (string.Equals(regime, RegimeTrendingUp, StringComparison.OrdinalIgnoreCase)

                || string.Equals(regime, RegimeTrendingDown, StringComparison.OrdinalIgnoreCase))

            {

                return 1.5m;

            }



            if (string.Equals(regime, RegimeRanging, StringComparison.OrdinalIgnoreCase))

            {

                return 0.8m;

            }



            if (string.Equals(regime, RegimeChoppy, StringComparison.OrdinalIgnoreCase))

            {

                return 0.6m;

            }



            return 1.0m;

        }



        // -------------------------------------------------------------------

        //  GetRegimeTpMultiplier

        // -------------------------------------------------------------------

        public decimal GetRegimeTpMultiplier(string regime)

        {

            if (string.IsNullOrEmpty(regime)) return 1.0m;



            if (string.Equals(regime, RegimeViolentSqueezeUp, StringComparison.OrdinalIgnoreCase)

                || string.Equals(regime, RegimeViolentSqueezeDown, StringComparison.OrdinalIgnoreCase))

            {

                return 2.5m; // Squeezes go far

            }



            if (string.Equals(regime, RegimeTrendingUp, StringComparison.OrdinalIgnoreCase)

                || string.Equals(regime, RegimeTrendingDown, StringComparison.OrdinalIgnoreCase))

            {

                return 1.5m;

            }



            if (string.Equals(regime, RegimeRanging, StringComparison.OrdinalIgnoreCase))

            {

                return 0.7m;

            }



            if (string.Equals(regime, RegimeChoppy, StringComparison.OrdinalIgnoreCase))

            {

                return 0.5m;

            }



            return 1.0m;

        }



        // ===================================================================

        //  Internal ring buffer struct + state holder

        // ===================================================================



        private struct PriceSnapshot

        {

            public DateTime Timestamp;

            public decimal Mid;

        }



        private sealed class SymbolRegimeState

        {

            public readonly object SyncRoot = new object();



            private volatile int writeSequence = 0;

            public int WriteSequence { get { return writeSequence; } }



            private const int BufferSize = 60;

            private const int DirectionalWindow = 20;



            private readonly PriceSnapshot[] buffer = new PriceSnapshot[BufferSize];

            private int head = 0;  // next write position

            private int count = 0;



            public int Count { get { return count; } }



            public void Record(decimal mid, DateTime now)

            {

                System.Threading.Interlocked.Increment(ref writeSequence);

                buffer[head] = new PriceSnapshot { Timestamp = now, Mid = mid };

                head = (head + 1) % BufferSize;

                if (count < BufferSize) count++;

                System.Threading.Interlocked.Increment(ref writeSequence);

            }



            /// <summary>

            /// (max - min) / mid * 10000 over all stored records.

            /// </summary>

            public decimal ComputeRangeBps(int rangeWindow)

            {

                int windowSize = Math.Min(rangeWindow, count);

                if (windowSize < 2) return 0m;



                decimal min = decimal.MaxValue;

                decimal max = decimal.MinValue;



                int windowStart = (head - windowSize + BufferSize) % BufferSize;

                for (int i = 0; i < windowSize; i++)

                {

                    int idx = (windowStart + i) % BufferSize;

                    decimal p = buffer[idx].Mid;

                    if (p < min) min = p;

                    if (p > max) max = p;

                }



                decimal latestMid = buffer[(head - 1 + BufferSize) % BufferSize].Mid;

                if (latestMid <= 0m) return 0m;



                decimal rangeBps = ((max - min) / latestMid) * 10000m;

                return Math.Round(rangeBps, 2);

            }



            /// <summary>

            /// Over the last DirectionalWindow records, count the longest

            /// streak direction and compute sameDirectionCount / totalMoves.

            /// netDirection: +1 if net change positive, -1 if negative, 0 if flat.

            /// </summary>

            public void ComputeDirectionalConsistency(

                int directionalWindow,

                out int sameDirectionCount,

                out int totalMoves,

                out int netDirection)

            {

                sameDirectionCount = 0;

                totalMoves = 0;

                netDirection = 0;



                int windowSize = Math.Min(directionalWindow, count);

                if (windowSize < 2)

                {

                    return;

                }



                // Read the most recent windowSize records in chronological order

                int windowStart = (head - windowSize + BufferSize) % BufferSize;



                int upMoves = 0;

                int downMoves = 0;



                for (int i = 0; i < windowSize - 1; i++)

                {

                    int curIdx = (windowStart + i) % BufferSize;

                    int nextIdx = (windowStart + i + 1) % BufferSize;

                    decimal diff = buffer[nextIdx].Mid - buffer[curIdx].Mid;



                    if (diff > 0m)

                    {

                        upMoves++;

                    }

                    else if (diff < 0m)

                    {

                        downMoves++;

                    }

                    // diff == 0 counts as neither

                }



                totalMoves = upMoves + downMoves;

                if (totalMoves < 1) return;



                // sameDirectionCount = whichever direction had more moves

                if (upMoves >= downMoves)

                {

                    sameDirectionCount = upMoves;

                    netDirection = 1;

                }

                else

                {

                    sameDirectionCount = downMoves;

                    netDirection = -1;

                }



                // Verify net direction from first to last price

                decimal first = buffer[windowStart].Mid;

                decimal last = buffer[(windowStart + windowSize - 1) % BufferSize].Mid;

                if (last > first)

                {

                    netDirection = 1;

                }

                else if (last < first)

                {

                    netDirection = -1;

                }

                else

                {

                    netDirection = 0;

                }

            }



            private int GetOldestIndex()

            {

                if (count < BufferSize) return 0;

                return head; // ring has wrapped — head points to oldest

            }

            public double CalculateHurstExponent()
            {
                if (count < 10) return 0.5;

                double[] prices = new double[count];
                int windowStart = (head - count + BufferSize) % BufferSize;
                for (int i = 0; i < count; i++)
                {
                    int idx = (windowStart + i) % BufferSize;
                    prices[i] = (double)buffer[idx].Mid;
                }

                double sum = 0;
                for (int i = 0; i < count; i++) sum += prices[i];
                double mean = sum / count;

                double varSum = 0;
                for (int i = 0; i < count; i++) varSum += (prices[i] - mean) * (prices[i] - mean);
                double stdev = Math.Sqrt(varSum / count);
                if (stdev == 0) return 0.5;

                double[] dev = new double[count];
                double runningSum = 0;
                for (int i = 0; i < count; i++)
                {
                    runningSum += (prices[i] - mean);
                    dev[i] = runningSum;
                }

                double minDev = dev[0];
                double maxDev = dev[0];
                for (int i = 1; i < count; i++)
                {
                    if (dev[i] < minDev) minDev = dev[i];
                    if (dev[i] > maxDev) maxDev = dev[i];
                }

                double range = maxDev - minDev;
                if (range == 0) return 0.5;

                double hurst = Math.Log(range / stdev) / Math.Log(count);
                if (double.IsNaN(hurst) || double.IsInfinity(hurst)) return 0.5;

                return hurst;
            }

        }

        private static readonly object _spreadLock = new object();
        private static readonly Dictionary<string, decimal> _averageSpreads = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> _spreadCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private static decimal UpdateAndGetHistoricalAverageSpread(string symbol, decimal currentSpreadBps)
        {
            if (string.IsNullOrEmpty(symbol) || currentSpreadBps < 0m)
                return 0m;

            string key = BenchmarkScopedKey(symbol);
            lock (_spreadLock)
            {
                decimal avg;
                if (!_averageSpreads.TryGetValue(key, out avg))
                {
                    avg = currentSpreadBps;
                    _averageSpreads[key] = avg;
                    _spreadCounts[key] = 1;
                    return avg;
                }

                int count = _spreadCounts[key];
                if (count < 100)
                {
                    count++;
                    _spreadCounts[key] = count;
                    avg = avg + (currentSpreadBps - avg) / (decimal)count;
                }
                else
                {
                    avg = avg * 0.99m + currentSpreadBps * 0.01m;
                }

                _averageSpreads[key] = avg;
                return avg;
            }
        }

    }

}
