using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Collections.Concurrent;

namespace Apex.Domains.ExchangeClient
{
    public static class RealizedCostTracker
    {
        private static readonly object fileLock = new object();

        private static string FilePath
        {
            get
            {
                string combined = Apex.Platform.RootResolution.ActiveModeResolver.ResolveRuntimeLiveRoot();
                return Path.Combine(combined, "realized_slippage.json");
            }
        }

        private static string lastHydratedFilePath = null;

        private class SymbolCostAverages
        {
            public decimal AverageSlippageBps;
            public decimal AverageFeeBps;
            public double AverageHoldingTimeSec;
        }

        private static readonly ConcurrentDictionary<string, SymbolCostAverages> cache =
            new ConcurrentDictionary<string, SymbolCostAverages>(StringComparer.OrdinalIgnoreCase);
        private static bool isCacheHydrated = false;
        private static readonly object cacheLock = new object();

        private static void EnsureCacheHydrated()
        {
            string currentPath = FilePath;
            if (isCacheHydrated && string.Equals(lastHydratedFilePath, currentPath, StringComparison.OrdinalIgnoreCase)) return;
            lock (cacheLock)
            {
                if (isCacheHydrated && string.Equals(lastHydratedFilePath, currentPath, StringComparison.OrdinalIgnoreCase)) return;
                cache.Clear();
                try
                {
                    if (File.Exists(currentPath))
                    {
                        string[] lines = File.ReadAllLines(currentPath);
                        var grouped = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>>(StringComparer.OrdinalIgnoreCase);
                        var serializer = new JavaScriptSerializer();
                        foreach (string line in lines)
                        {
                            if (string.IsNullOrWhiteSpace(line)) continue;
                            try
                            {
                                var dict = serializer.Deserialize<System.Collections.Generic.Dictionary<string, object>>(line);
                                if (dict != null && dict.ContainsKey("Symbol"))
                                {
                                    string sym = Convert.ToString(dict["Symbol"]);
                                    System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>> list;
                                    if (!grouped.TryGetValue(sym, out list))
                                    {
                                        list = new System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>();
                                        grouped[sym] = list;
                                    }
                                    list.Add(dict);
                                }
                            }
                            catch { }
                        }

                        foreach (var kvp in grouped)
                        {
                            string symbol = kvp.Key;
                            var list = kvp.Value;

                            // Average Slippage (last 20)
                            decimal slipSum = 0m;
                            int slipCount = 0;
                            for (int i = list.Count - 1; i >= 0; i--)
                            {
                                var dict = list[i];
                                if (dict.ContainsKey("SlippageBps"))
                                {
                                    slipSum += Convert.ToDecimal(dict["SlippageBps"]);
                                    slipCount++;
                                    if (slipCount >= 20) break;
                                }
                            }
                            decimal avgSlippage = slipCount > 0 ? Math.Round(slipSum / slipCount, 2) : 0m;

                            // Average Fee (last 20)
                            decimal feeSum = 0m;
                            int feeCount = 0;
                            for (int i = list.Count - 1; i >= 0; i--)
                            {
                                var dict = list[i];
                                if (dict.ContainsKey("FeesUsdt") && dict.ContainsKey("Quantity") && dict.ContainsKey("ExpectedPrice"))
                                {
                                    decimal fees = Convert.ToDecimal(dict["FeesUsdt"]);
                                    decimal qty = Convert.ToDecimal(dict["Quantity"]);
                                    decimal price = Convert.ToDecimal(dict["ExpectedPrice"]);
                                    decimal notional = qty * price;
                                    if (notional > 0m)
                                    {
                                        feeSum += (fees / notional) * 10000m;
                                        feeCount++;
                                        if (feeCount >= 20) break;
                                    }
                                }
                            }
                            decimal avgFee = feeCount > 0 ? Math.Round(feeSum / feeCount, 4) : 0m;

                            // Average Holding Time (last 20 exit trades)
                            double holdSum = 0.0;
                            int holdCount = 0;
                            for (int i = list.Count - 1; i >= 0; i--)
                            {
                                var dict = list[i];
                                if (dict.ContainsKey("Side") && string.Equals(Convert.ToString(dict["Side"]), "EXIT", StringComparison.OrdinalIgnoreCase) && dict.ContainsKey("HoldingTimeSeconds"))
                                {
                                    double holdTime = Convert.ToDouble(dict["HoldingTimeSeconds"]);
                                    if (holdTime > 0.0)
                                    {
                                        holdSum += holdTime;
                                        holdCount++;
                                        if (holdCount >= 20) break;
                                    }
                                }
                            }
                            double avgHold = holdCount > 0 ? Math.Round(holdSum / holdCount, 2) : 0.0;

                            var averages = new SymbolCostAverages
                            {
                                AverageSlippageBps = avgSlippage,
                                AverageFeeBps = avgFee,
                                AverageHoldingTimeSec = avgHold
                            };
                            cache[symbol] = averages;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // SILENT-CATCH TRIAGE (2026-08-11). This error was already logged (not fully
                    // silent) -- the real bug was in the `finally` below: it used to set
                    // isCacheHydrated = true unconditionally, so a TRANSIENT read failure (file
                    // locked by a concurrent writer, one bad moment) permanently stuck every
                    // GetAverage*Bps caller on `defaultVal` for the rest of the process's life --
                    // the next 1000 calls would see isCacheHydrated already true and never retry,
                    // even after whatever blocked the read cleared up seconds later. Do not set the
                    // hydrated flag on this path; let the next caller try again.
                    try
                    {
                        string logDir = "C:\\APEX\\runtime\\logs";
                        if (!Directory.Exists(logDir)) Directory.CreateDirectory(logDir);
                        string logPath = Path.Combine(logDir, "realized_cost_errors.log");
                        File.AppendAllText(logPath, DateTime.UtcNow.ToString("O") + " HYDRATE_CACHE_ERROR: " + ex.ToString() + Environment.NewLine);
                    }
                    catch { }
                    return;
                }
                lastHydratedFilePath = currentPath;
                isCacheHydrated = true;
            }
        }

        private static void RebuildSymbolAverages(string symbol)
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                string[] lines = File.ReadAllLines(FilePath);
                var serializer = new JavaScriptSerializer();

                decimal slipSum = 0m;
                int slipCount = 0;
                decimal feeSum = 0m;
                int feeCount = 0;
                double holdSum = 0.0;
                int holdCount = 0;

                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string line = lines[i];
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        var dict = serializer.Deserialize<System.Collections.Generic.Dictionary<string, object>>(line);
                        if (dict != null && dict.ContainsKey("Symbol") && string.Equals(Convert.ToString(dict["Symbol"]), symbol, StringComparison.OrdinalIgnoreCase))
                        {
                            if (slipCount < 20 && dict.ContainsKey("SlippageBps"))
                            {
                                slipSum += Convert.ToDecimal(dict["SlippageBps"]);
                                slipCount++;
                            }
                            if (feeCount < 20 && dict.ContainsKey("FeesUsdt") && dict.ContainsKey("Quantity") && dict.ContainsKey("ExpectedPrice"))
                            {
                                decimal fees = Convert.ToDecimal(dict["FeesUsdt"]);
                                decimal qty = Convert.ToDecimal(dict["Quantity"]);
                                decimal price = Convert.ToDecimal(dict["ExpectedPrice"]);
                                decimal notional = qty * price;
                                if (notional > 0m)
                                {
                                    feeSum += (fees / notional) * 10000m;
                                    feeCount++;
                                }
                            }
                            if (holdCount < 20 && dict.ContainsKey("Side") && string.Equals(Convert.ToString(dict["Side"]), "EXIT", StringComparison.OrdinalIgnoreCase) && dict.ContainsKey("HoldingTimeSeconds"))
                            {
                                double holdTime = Convert.ToDouble(dict["HoldingTimeSeconds"]);
                                if (holdTime > 0.0)
                                {
                                    holdSum += holdTime;
                                    holdCount++;
                                }
                            }
                            if (slipCount >= 20 && feeCount >= 20 && holdCount >= 20) break;
                        }
                    }
                    catch { }
                }

                var averages = new SymbolCostAverages
                {
                    AverageSlippageBps = slipCount > 0 ? Math.Round(slipSum / slipCount, 2) : 0m,
                    AverageFeeBps = feeCount > 0 ? Math.Round(feeSum / feeCount, 4) : 0m,
                    AverageHoldingTimeSec = holdCount > 0 ? Math.Round(holdSum / holdCount, 2) : 0.0
                };
                cache[symbol] = averages;
            }
            catch { }
        }

        public static void RecordFill(string symbol, string side, decimal expectedPrice, decimal realizedPrice, decimal qty, decimal fees, double holdingTimeSec)
        {
            RecordFill(symbol, side, expectedPrice, realizedPrice, qty, fees, holdingTimeSec, null, null);
        }

        public static void RecordFill(string symbol, string side, decimal expectedPrice, decimal realizedPrice, decimal qty, decimal fees, double holdingTimeSec, string customTimestamp)
        {
            RecordFill(symbol, side, expectedPrice, realizedPrice, qty, fees, holdingTimeSec, customTimestamp, null);
        }

        public static void RecordFill(string symbol, string side, decimal expectedPrice, decimal realizedPrice, decimal qty, decimal fees, double holdingTimeSec, string customTimestamp, string executionSide)
        {
            if (string.IsNullOrEmpty(symbol) || qty <= 0m) return;
            if (string.Equals(Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Environment.GetEnvironmentVariable("APEX_MOCK_EXCHANGE"), "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Environment.GetEnvironmentVariable("APEX_MOCK_EXCHANGE"), "1", StringComparison.OrdinalIgnoreCase)) return;

            try
            {
                decimal refPrice = expectedPrice;
                if (refPrice < realizedPrice * 0.01m || refPrice > realizedPrice * 100m)
                {
                    refPrice = realizedPrice;
                }
                decimal slippage = Math.Abs(refPrice - realizedPrice);
                decimal slippageBps = refPrice > 0m ? (slippage / refPrice) * 10000m : 0m;

                decimal mainnetBid = 0m;
                decimal mainnetAsk = 0m;
                decimal mainnetMid = 0m;
                decimal estimatedMainnetSlippageBps = 0m;

                if (LocalL2BookMirror.Instance.TryGetBook(symbol, out mainnetBid, out mainnetAsk))
                {
                    if (mainnetBid > 0m && mainnetAsk > 0m)
                    {
                        mainnetMid = (mainnetBid + mainnetAsk) / 2m;
                        if (mainnetMid > 0m)
                        {
                            estimatedMainnetSlippageBps = Math.Round(Math.Abs(realizedPrice - mainnetMid) / mainnetMid * 10000m, 2);
                        }
                    }
                }

                var entry = new
                {
                    Symbol = symbol,
                    Side = side,
                    ExecutionSide = executionSide,
                    Timestamp = string.IsNullOrEmpty(customTimestamp) ? DateTime.UtcNow.ToString("O") : customTimestamp,
                    ExpectedPrice = expectedPrice,
                    RealizedPrice = realizedPrice,
                    SlippageBps = Math.Round(slippageBps, 2),
                    Quantity = qty,
                    FeesUsdt = fees,
                    HoldingTimeSeconds = Math.Round((decimal)holdingTimeSec, 2),
                    MainnetBidAtFill = mainnetBid,
                    MainnetAskAtFill = mainnetAsk,
                    MainnetMidAtFill = mainnetMid,
                    EstimatedMainnetSlippageBps = estimatedMainnetSlippageBps
                };

                var serializer = new JavaScriptSerializer();
                string jsonText = serializer.Serialize(entry);

                lock (fileLock)
                {
                    string dir = Path.GetDirectoryName(FilePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    File.AppendAllText(FilePath, jsonText + Environment.NewLine);
                }

                EnsureCacheHydrated();
                RebuildSymbolAverages(symbol);
            }
            catch (Exception ex)
            {
                try
                {
                    string logDir = "C:\\APEX\\runtime\\logs";
                    if (!Directory.Exists(logDir))
                    {
                        Directory.CreateDirectory(logDir);
                    }
                    string logPath = Path.Combine(logDir, "realized_cost_errors.log");
                    File.AppendAllText(logPath, DateTime.UtcNow.ToString("O") + " RECORD_FILL_ERROR: " + ex.ToString() + Environment.NewLine);
                }
                catch { }
            }
        }

        public static bool HasRecordedSlippage
        {
            get
            {
                try
                {
                    EnsureCacheHydrated();
                    if (cache.Count > 0) return true;
                    string path = FilePath;
                    if (File.Exists(path) && new FileInfo(path).Length > 0)
                    {
                        return true;
                    }
                }
                catch { }
                return false;
            }
        }

        public static decimal GetAverageSlippageBps(string symbol, decimal defaultVal)
        {
            if (string.IsNullOrEmpty(symbol)) return defaultVal;
            EnsureCacheHydrated();
            SymbolCostAverages averages;
            if (cache.TryGetValue(symbol, out averages))
            {
                return averages.AverageSlippageBps > 0m ? averages.AverageSlippageBps : defaultVal;
            }
            return defaultVal;
        }

        public static decimal GetAverageFeeBps(string symbol, decimal defaultVal)
        {
            if (string.IsNullOrEmpty(symbol)) return defaultVal;
            EnsureCacheHydrated();
            SymbolCostAverages averages;
            if (cache.TryGetValue(symbol, out averages))
            {
                return averages.AverageFeeBps > 0m ? averages.AverageFeeBps : defaultVal;
            }
            return defaultVal;
        }

        public static double GetAverageHoldingTimeSec(string symbol, double defaultVal)
        {
            if (string.IsNullOrEmpty(symbol)) return defaultVal;
            EnsureCacheHydrated();
            SymbolCostAverages averages;
            if (cache.TryGetValue(symbol, out averages))
            {
                return averages.AverageHoldingTimeSec > 0.0 ? averages.AverageHoldingTimeSec : defaultVal;
            }
            return defaultVal;
        }
    }
}
