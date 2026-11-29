using System.Collections.Generic;

namespace Apex.Domains.ExchangeClient
{
    // CORRELATION_CACHE_LAW:
    // The fast loop must never call GetKlines synchronously during candidate selection.
    // This cache pre-warms Pearson correlations in background threads.
    // Callers receive the last-known cached value (0.0 = unknown / treat as uncorrelated).
    // Cache TTL is 30 minutes. Only one background refresh runs per pair at a time.
    internal static class CorrelationCache
    {
        private struct CachedCorrelation
        {
            public double Value;
            public System.DateTime ComputedAtUtc;
        }

        private static readonly object CacheLock = new object();

        private static readonly Dictionary<string, CachedCorrelation> Cache =
            new Dictionary<string, CachedCorrelation>(System.StringComparer.OrdinalIgnoreCase);

        private static readonly System.Collections.Generic.HashSet<string> Pending =
            new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

        private const double CacheTtlSeconds = 1800.0;

        // Returns the cached correlation, or 0.0 if unknown (never blocks).
        // Schedules a background refresh if the value is missing or stale.
        public static double GetCachedCorrelation(string symbol1, string symbol2)
        {
            if (string.IsNullOrWhiteSpace(symbol1) || string.IsNullOrWhiteSpace(symbol2))
                return 0.0;
            if (string.Equals(symbol1, symbol2, System.StringComparison.OrdinalIgnoreCase))
                return 1.0;

            string key = BuildKey(symbol1, symbol2);
            CachedCorrelation cached;
            bool found = false;
            bool stale = false;

            lock (CacheLock)
            {
                if (Cache.TryGetValue(key, out cached))
                {
                    found = true;
                    stale = (System.DateTime.UtcNow - cached.ComputedAtUtc).TotalSeconds > CacheTtlSeconds;
                }
            }

            if (!found || stale)
            {
                ScheduleRefresh(symbol1, symbol2, key);
            }

            return found ? cached.Value : 0.0;
        }

        private static void ScheduleRefresh(string symbol1, string symbol2, string key)
        {
            bool alreadyPending;
            lock (CacheLock)
            {
                alreadyPending = Pending.Contains(key);
                if (!alreadyPending)
                    Pending.Add(key);
            }

            if (alreadyPending)
                return;

            // Capture for closure (no $"..." -- C# 4.0 safe)
            string sym1 = symbol1;
            string sym2 = symbol2;
            string cacheKey = key;

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                double computed = 0.0;
                try
                {
                    computed = ComputePearsonFromKlines(sym1, sym2);
                }
                catch { computed = 0.0; }
                finally
                {
                    lock (CacheLock)
                    {
                        Cache[cacheKey] = new CachedCorrelation
                        {
                            Value = computed,
                            ComputedAtUtc = System.DateTime.UtcNow
                        };
                        Pending.Remove(cacheKey);
                    }
                }
            });
        }

        private static double ComputePearsonFromKlines(string symbol1, string symbol2)
        {
            try
            {
                var client = new BinanceMainnetReadOnlyClient();
                var res1 = client.GetKlines(symbol1, "1h", 30);
                var res2 = client.GetKlines(symbol2, "1h", 30);

                if (res1 == null || !res1.Success || res1.Candles == null || res1.Candles.Count < 10)
                    return 0.0;
                if (res2 == null || !res2.Success || res2.Candles == null || res2.Candles.Count < 10)
                    return 0.0;

                var returns1 = new Dictionary<long, double>();
                for (int i = 0; i < res1.Candles.Count; i++)
                {
                    var c = res1.Candles[i];
                    if (c != null && c.Open > 0m)
                        returns1[c.OpenTimeMs] = (double)((c.Close - c.Open) / c.Open);
                }

                var xList = new List<double>();
                var yList = new List<double>();
                for (int i = 0; i < res2.Candles.Count; i++)
                {
                    var c = res2.Candles[i];
                    if (c != null && c.Open > 0m && returns1.ContainsKey(c.OpenTimeMs))
                    {
                        xList.Add(returns1[c.OpenTimeMs]);
                        yList.Add((double)((c.Close - c.Open) / c.Open));
                    }
                }

                if (xList.Count < 10)
                    return 0.0;

                double sumX = 0.0;
                double sumY = 0.0;
                for (int i = 0; i < xList.Count; i++)
                {
                    sumX += xList[i];
                    sumY += yList[i];
                }
                double meanX = sumX / xList.Count;
                double meanY = sumY / yList.Count;

                double sumDiffProduct = 0.0;
                double sumDiffX2 = 0.0;
                double sumDiffY2 = 0.0;
                for (int i = 0; i < xList.Count; i++)
                {
                    double dx = xList[i] - meanX;
                    double dy = yList[i] - meanY;
                    sumDiffProduct += dx * dy;
                    sumDiffX2 += dx * dx;
                    sumDiffY2 += dy * dy;
                }

                double denom = System.Math.Sqrt(sumDiffX2 * sumDiffY2);
                if (denom <= 0.0)
                    return 0.0;

                return sumDiffProduct / denom;
            }
            catch
            {
                return 0.0;
            }
        }

        // Canonical key: always alphabetically sorted so BTCUSDT-ETHUSDT == ETHUSDT-BTCUSDT
        private static string BuildKey(string sym1, string sym2)
        {
            string a = sym1.Trim().ToUpperInvariant();
            string b = sym2.Trim().ToUpperInvariant();
            return string.Compare(a, b, System.StringComparison.Ordinal) <= 0
                ? a + "|" + b
                : b + "|" + a;
        }
    }
}
