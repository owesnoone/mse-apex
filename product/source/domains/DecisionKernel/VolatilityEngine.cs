using System;
using System.Collections.Generic;

namespace Apex.Domains.DecisionKernel
{
    public sealed class VolatilityEngine
    {
        private static readonly VolatilityEngine instance = new VolatilityEngine();
        public static VolatilityEngine Instance
        {
            get { return instance; }
        }

        private readonly object stateLock = new object();
        private readonly Dictionary<string, SymbolVolatilityState> priceHistory = new Dictionary<string, SymbolVolatilityState>(StringComparer.OrdinalIgnoreCase);

        private VolatilityEngine() { }

        // priceHistory is a shared per-process cache keyed by symbol -- correct for live trading,
        // but under the calibration tournament's Parallel.ForEach, concurrent candidates simulating
        // the SAME symbol over the SAME replayed history race on the SAME SymbolVolatilityState,
        // letting one candidate's simulated price path pollute another's ATR/stdev reads mid-run.
        // Salting the key with the current thread id while APEX_BENCHMARK_RUNNING is set gives each
        // parallel tournament worker its own isolated state per symbol, live trading unaffected.
        private static string BenchmarkScopedKey(string symbol)
        {
            if (string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", StringComparison.OrdinalIgnoreCase))
            {
                return System.Threading.Thread.CurrentThread.ManagedThreadId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + symbol;
            }
            return symbol;
        }

        // See MarketRegimeDetector.ResetBenchmarkState -- thread-id salting alone isn't enough
        // because a pool thread can run multiple candidates in sequence within one Parallel.ForEach
        // stage. Must be called at the very start of every RunSimulation.
        public void ResetBenchmarkState()
        {
            if (!string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", StringComparison.OrdinalIgnoreCase))
                return;
            string prefix = System.Threading.Thread.CurrentThread.ManagedThreadId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":";
            lock (stateLock)
            {
                foreach (string k in new List<string>(priceHistory.Keys))
                {
                    if (k.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        priceHistory.Remove(k);
                    }
                }
            }
        }

        public void RecordPrice(string symbol, decimal price)
        {
            if (string.IsNullOrEmpty(symbol) || price <= 0m) return;
            DateTime now = DateTime.UtcNow;
            string key = BenchmarkScopedKey(symbol);

            SymbolVolatilityState state;
            lock (stateLock)
            {
                if (!priceHistory.TryGetValue(key, out state))
                {
                    state = new SymbolVolatilityState(symbol);
                    priceHistory[key] = state;
                }
            }

            lock (state)
            {
                state.RecordPrice(price, now);
            }
        }

        public decimal GetStandardDeviationBps(string symbol, decimal currentPrice)
        {
            if (string.IsNullOrEmpty(symbol) || currentPrice <= 0m) return 0m;
            DateTime now = DateTime.UtcNow;

            SymbolVolatilityState state;
            lock (stateLock)
            {
                priceHistory.TryGetValue(BenchmarkScopedKey(symbol), out state);
            }

            if (state != null)
            {
                lock (state)
                {
                    return state.GetStandardDeviationBps(currentPrice, now);
                }
            }
            return 0m;
        }

        public decimal GetAtrBps(string symbol, decimal currentPrice)
        {
            if (string.IsNullOrEmpty(symbol) || currentPrice <= 0m) return 0m;

            SymbolVolatilityState state;
            lock (stateLock)
            {
                priceHistory.TryGetValue(BenchmarkScopedKey(symbol), out state);
            }

            if (state != null)
            {
                lock (state)
                {
                    return state.GetAtrBps(currentPrice);
                }
            }
            return 0m;
        }

        /// <summary>
        /// PNL-OPT I3: 5-minute ATR for longer horizons (5m, 15m, 30m, 1h, 4h).
        /// </summary>
        public decimal GetAtrBps5Min(string symbol, decimal currentPrice)
        {
            if (string.IsNullOrEmpty(symbol) || currentPrice <= 0m) return 0m;

            SymbolVolatilityState state;
            lock (stateLock)
            {
                priceHistory.TryGetValue(BenchmarkScopedKey(symbol), out state);
            }

            if (state != null)
            {
                lock (state)
                {
                    return state.GetAtrBps5Min(currentPrice);
                }
            }
            return 0m;
        }

        public decimal GetAtrAcceleration(string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return 1.0m;

            SymbolVolatilityState state;
            lock (stateLock)
            {
                priceHistory.TryGetValue(BenchmarkScopedKey(symbol), out state);
            }

            if (state != null)
            {
                lock (state)
                {
                    return state.GetAtrAcceleration();
                }
            }
            return 1.0m;
        }

        /// <summary>
        /// Prefill ATR buffers from historical kline candles to eliminate cold-start zero volatility.
        /// Each candle provides open, high, low, close. Candles must be in chronological order.
        /// </summary>
        public void PrefillFromCandles(string symbol, decimal[] opens, decimal[] highs, decimal[] lows, decimal[] closes)
        {
            if (string.IsNullOrEmpty(symbol)) return;
            if (opens == null || highs == null || lows == null || closes == null) return;
            int count = opens.Length;
            if (count == 0) return;
            if (highs.Length < count) count = highs.Length;
            if (lows.Length < count) count = lows.Length;
            if (closes.Length < count) count = closes.Length;
            string key = BenchmarkScopedKey(symbol);

            SymbolVolatilityState state;
            lock (stateLock)
            {
                if (!priceHistory.TryGetValue(key, out state))
                {
                    state = new SymbolVolatilityState(symbol);
                    priceHistory[key] = state;
                }
            }

            lock (state)
            {
                state.PrefillFromCandles(opens, highs, lows, closes, count);
            }
        }

        private struct PriceRecord
        {
            public DateTime Timestamp;
            public decimal Price;
        }

        private sealed class SymbolVolatilityState
        {
            public readonly string Symbol;

            private readonly PriceRecord[] tickBuffer = new PriceRecord[300];
            private int tickHead = 0;
            private int tickCount = 0;

            private DateTime currentCandleMinute;
            private decimal currentOpen;
            private decimal currentHigh;
            private decimal currentLow;
            private decimal currentClose;
            private bool hasCandle = false;

            private decimal lastClose = 0m;

            private readonly decimal[] trBuffer = new decimal[14];
            private int trHead = 0;
            private int trCount = 0;

            // PNL-OPT I3: 5-minute candle ATR buffer
            private readonly decimal[] tr5Buffer = new decimal[14];
            private int tr5Head = 0;
            private int tr5Count = 0;
            private DateTime current5MinStart;
            private decimal current5Open;
            private decimal current5High;
            private decimal current5Low;
            private decimal current5Close;
            private decimal last5Close = 0m;
            private bool has5Candle = false;

            public SymbolVolatilityState(string symbol)
            {
                this.Symbol = symbol;
            }

            /// <summary>
            /// Seeds the 1-minute and 5-minute ATR TR buffers from historical kline candles.
            /// Assumes 1-minute candles for TR buffer and groups every 5 for TR5 buffer.
            /// </summary>
            public void PrefillFromCandles(decimal[] opens, decimal[] highs, decimal[] lows, decimal[] closes, int count)
            {
                if (count <= 0) return;

                // Seed 1-minute TR buffer
                decimal prevClose = 0m;
                for (int i = 0; i < count; i++)
                {
                    decimal high = highs[i];
                    decimal low = lows[i];
                    decimal close = closes[i];
                    if (high <= 0m || low <= 0m || close <= 0m) continue;

                    decimal tr = high - low;
                    if (prevClose > 0m)
                    {
                        decimal d1 = Math.Abs(high - prevClose);
                        decimal d2 = Math.Abs(low - prevClose);
                        tr = Math.Max(tr, Math.Max(d1, d2));
                    }

                    trBuffer[trHead] = tr;
                    trHead = (trHead + 1) % 14;
                    if (trCount < 14) trCount++;

                    prevClose = close;
                }

                // Seed 5-minute TR5 buffer by grouping candles in batches of 5
                decimal prev5Close = 0m;
                int batchSize = 5;
                for (int b = 0; b + batchSize - 1 < count; b += batchSize)
                {
                    decimal batchHigh = highs[b];
                    decimal batchLow = lows[b];
                    decimal batchClose = closes[b + batchSize - 1];
                    for (int j = 1; j < batchSize; j++)
                    {
                        if (highs[b + j] > batchHigh) batchHigh = highs[b + j];
                        if (lows[b + j] < batchLow) batchLow = lows[b + j];
                    }

                    decimal tr5 = batchHigh - batchLow;
                    if (prev5Close > 0m)
                    {
                        decimal d1 = Math.Abs(batchHigh - prev5Close);
                        decimal d2 = Math.Abs(batchLow - prev5Close);
                        tr5 = Math.Max(tr5, Math.Max(d1, d2));
                    }

                    tr5Buffer[tr5Head] = tr5;
                    tr5Head = (tr5Head + 1) % 14;
                    if (tr5Count < 14) tr5Count++;

                    prev5Close = batchClose;
                }

                // Set current candle state from last candle for continuity
                lastClose = closes[count - 1];
                hasCandle = true;
                currentOpen = opens[count - 1];
                currentHigh = highs[count - 1];
                currentLow = lows[count - 1];
                currentClose = closes[count - 1];
                currentCandleMinute = DateTime.UtcNow;

                // Set 5-minute state from last candle
                last5Close = closes[count - 1];
                has5Candle = true;
                current5Open = opens[count - 1];
                current5High = highs[count - 1];
                current5Low = lows[count - 1];
                current5Close = closes[count - 1];
                current5MinStart = DateTime.UtcNow;
            }

            public void RecordPrice(decimal price, DateTime now)
            {
                tickBuffer[tickHead] = new PriceRecord { Timestamp = now, Price = price };
                tickHead = (tickHead + 1) % 300;
                if (tickCount < 300) tickCount++;

                DateTime minuteStart = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc);
                if (!hasCandle)
                {
                    currentCandleMinute = minuteStart;
                    currentOpen = price;
                    currentHigh = price;
                    currentLow = price;
                    currentClose = price;
                    hasCandle = true;
                }
                else if (minuteStart > currentCandleMinute)
                {
                    decimal tr = currentHigh - currentLow;
                    if (lastClose > 0m)
                    {
                        decimal diff1 = Math.Abs(currentHigh - lastClose);
                        decimal diff2 = Math.Abs(currentLow - lastClose);
                        tr = Math.Max(tr, Math.Max(diff1, diff2));
                    }

                    trBuffer[trHead] = tr;
                    trHead = (trHead + 1) % 14;
                    if (trCount < 14) trCount++;

                    lastClose = currentClose;

                    currentCandleMinute = minuteStart;
                    currentOpen = price;
                    currentHigh = price;
                    currentLow = price;
                    currentClose = price;
                }
                else
                {
                    if (price > currentHigh) currentHigh = price;
                    if (price < currentLow) currentLow = price;
                    currentClose = price;
                }

                // PNL-OPT I3: 5-minute candle aggregation
                DateTime fiveMinStart = new DateTime(now.Year, now.Month, now.Day, now.Hour, (now.Minute / 5) * 5, 0, DateTimeKind.Utc);
                if (!has5Candle)
                {
                    current5MinStart = fiveMinStart;
                    current5Open = price;
                    current5High = price;
                    current5Low = price;
                    current5Close = price;
                    has5Candle = true;
                }
                else if (fiveMinStart > current5MinStart)
                {
                    decimal tr5 = current5High - current5Low;
                    if (last5Close > 0m)
                    {
                        decimal d1 = Math.Abs(current5High - last5Close);
                        decimal d2 = Math.Abs(current5Low - last5Close);
                        tr5 = Math.Max(tr5, Math.Max(d1, d2));
                    }
                    tr5Buffer[tr5Head] = tr5;
                    tr5Head = (tr5Head + 1) % 14;
                    if (tr5Count < 14) tr5Count++;
                    last5Close = current5Close;
                    current5MinStart = fiveMinStart;
                    current5Open = price;
                    current5High = price;
                    current5Low = price;
                    current5Close = price;
                }
                else
                {
                    if (price > current5High) current5High = price;
                    if (price < current5Low) current5Low = price;
                    current5Close = price;
                }
            }

            public decimal GetStandardDeviationBps(decimal currentPrice, DateTime now)
            {
                if (currentPrice <= 0m || tickCount < 5) return 0m;

                DateTime cutoff = now.AddMinutes(-5);
                decimal sum = 0m;
                int validCount = 0;

                for (int i = 0; i < tickCount; i++)
                {
                    int idx = (tickCount < 300) ? i : (tickHead + i) % 300;
                    if (tickBuffer[idx].Timestamp >= cutoff)
                    {
                        sum += tickBuffer[idx].Price;
                        validCount++;
                    }
                }

                if (validCount < 5) return 0m;

                decimal mean = sum / validCount;
                decimal sumSquares = 0m;

                for (int i = 0; i < tickCount; i++)
                {
                    int idx = (tickCount < 300) ? i : (tickHead + i) % 300;
                    if (tickBuffer[idx].Timestamp >= cutoff)
                    {
                        decimal diff = tickBuffer[idx].Price - mean;
                        sumSquares += diff * diff;
                    }
                }

                decimal variance = sumSquares / (validCount - 1);
                if (variance <= 0m) return 0m;

                double stdDev = Math.Sqrt((double)variance);
                decimal stdDevDec = (decimal)stdDev;

                decimal stdDevBps = (stdDevDec / currentPrice) * 10000m;
                return Math.Round(stdDevBps, 2);
            }

            public decimal GetAtrBps(decimal currentPrice)
            {
                if (currentPrice <= 0m || trCount < 1) return 0m;

                decimal sumTr = 0m;
                for (int i = 0; i < trCount; i++)
                {
                    sumTr += trBuffer[i];
                }

                decimal atr = sumTr / trCount;
                decimal atrBps = (atr / currentPrice) * 10000m;
                return Math.Round(atrBps, 2);
            }

            /// <summary>
            /// PNL-OPT I3: Returns 5-minute ATR in basis points.
            /// </summary>
            public decimal GetAtrBps5Min(decimal currentPrice)
            {
                if (currentPrice <= 0m || tr5Count < 1) return 0m;

                decimal sumTr = 0m;
                for (int i = 0; i < tr5Count; i++)
                {
                    sumTr += tr5Buffer[i];
                }

                decimal atr = sumTr / tr5Count;
                decimal atrBps = (atr / currentPrice) * 10000m;
                return Math.Round(atrBps, 2);
            }

            public decimal GetAtrAcceleration()
            {
                if (trCount < 5) return 1.0m;

                decimal sumTrLong = 0m;
                for (int i = 0; i < trCount; i++)
                {
                    sumTrLong += trBuffer[i];
                }
                decimal atrLong = sumTrLong / trCount;
                if (atrLong <= 0m) return 1.0m;

                decimal sumTrShort = 0m;
                int shortCount = Math.Min(3, trCount);
                for (int i = 0; i < shortCount; i++)
                {
                    int idx = (trHead - 1 - i + 14) % 14;
                    sumTrShort += trBuffer[idx];
                }
                decimal atrShort = sumTrShort / shortCount;

                return Math.Round(atrShort / atrLong, 2);
            }
        }
    }
}
