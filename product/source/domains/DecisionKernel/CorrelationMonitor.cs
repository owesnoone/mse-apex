using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Apex.Domains.DecisionKernel
{
    // Live correlation monitor for CURRENTLY OPEN positions (plan v7 section 1.1 #2). Not a
    // backtest-time correlation assumption -- recomputes REAL pairwise price-return correlation each
    // cycle from whatever is actually held right now. Informational only: flags when too much of the
    // open gross notional sits in one correlated cluster (e.g. every alt quietly crashing together on a
    // BTC event); it never auto-closes anything -- a human decides what to do with a concentration flag.
    //
    // Practical proxy for the correlation input: rolling-window RETURN correlation on kline_cache CLOSE
    // prices, not the funding-rate history the edge actually trades on. Reasoning:
    //  1. kline_cache is the only structural price time series already present in the repo for every
    //     traded symbol. funding_cache exists too, but funding RATE is the entry SIGNAL, not the
    //     co-movement risk this monitor is trying to catch -- an alt basket can crash together on PRICE
    //     even while their funding rates are perfectly decorrelated, and that price co-movement is
    //     exactly the "silently concentrated into one correlation cluster" scenario plan v7 describes.
    //  2. 4h bars (default klineInterval) balance enough history depth (kline_cache holds ~2y at 4h)
    //     against regime sensitivity: a 60-bar 4h window is ~10 days -- long enough to be statistically
    //     meaningful, short enough to reflect the CURRENT regime rather than a 2-year average that would
    //     smear over a regime change.
    // This is a deliberately simple, honest proxy -- not a claim that price-return correlation IS
    // funding-harvest PnL correlation, just the best co-movement signal already available without
    // standing up a new data pipeline.
    public static class CorrelationMonitor
    {
        public sealed class OpenPosition
        {
            public string Symbol;
            public decimal NotionalUsd;
        }

        public sealed class Result
        {
            public bool DataSufficient;
            public string Reason;
            public decimal TotalGrossNotionalUsd;
            public decimal MaxClusterNotionalUsd;
            public decimal MaxClusterConcentrationPct;
            public List<string> MaxClusterSymbols = new List<string>();
            public bool Flagged;
        }

        // Loads the last `lookbackBars` close-to-close pct returns for each symbol from
        // storage/kline_cache/{symbol}_{interval}.csv (read-only; schema: openTime,closeTime,open,high,
        // low,close,volume). Falls back to "1h" if the configured interval isn't cached for a symbol --
        // observed in practice: kline_cache's 2h/4h/8h backfill only covers the curated
        // backtest-validated universe (~80-300 majors/tokenized-stocks), while the funding-harvest
        // paper-track also opens positions in newer/thinner alts that were only ever backfilled at 1h
        // (or not at all). Falling back keeps the monitor USEFUL on the actual live-traded universe
        // instead of reporting "insufficient data" whenever a thin symbol is held; a symbol with no
        // cache file at any tried interval is still honestly excluded (see Evaluate's DataSufficient).
        public static Dictionary<string, decimal[]> LoadReturns(string klineCacheDir, IEnumerable<string> symbols, string interval, int lookbackBars)
        {
            var outp = new Dictionary<string, decimal[]>(StringComparer.OrdinalIgnoreCase);
            if (symbols == null || lookbackBars <= 0) return outp;
            var intervalsToTry = string.Equals(interval, "1h", StringComparison.OrdinalIgnoreCase)
                ? new[] { interval }
                : new[] { interval, "1h" };
            foreach (var sym in symbols.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string path = null;
                foreach (var iv in intervalsToTry)
                {
                    string candidate = Path.Combine(klineCacheDir, sym.ToUpperInvariant() + "_" + iv + ".csv");
                    if (File.Exists(candidate)) { path = candidate; break; }
                }
                if (path == null) continue;
                var closes = new List<decimal>();
                try
                {
                    foreach (var line in File.ReadLines(path))
                    {
                        var parts = line.Split(',');
                        if (parts.Length < 6) continue;
                        decimal c;
                        if (decimal.TryParse(parts[5], NumberStyles.Any, CultureInfo.InvariantCulture, out c) && c > 0m)
                            closes.Add(c);
                    }
                }
                catch { continue; }
                if (closes.Count < lookbackBars + 1) continue;
                var window = closes.Skip(closes.Count - (lookbackBars + 1)).ToList();
                var rets = new decimal[lookbackBars];
                for (int i = 1; i < window.Count; i++)
                    rets[i - 1] = window[i - 1] != 0m ? (window[i] - window[i - 1]) / window[i - 1] : 0m;
                outp[sym] = rets;
            }
            return outp;
        }

        public static decimal PearsonCorrelation(decimal[] a, decimal[] b)
        {
            if (a == null || b == null || a.Length == 0 || a.Length != b.Length) return 0m;
            double n = a.Length;
            double ma = 0, mb = 0;
            for (int i = 0; i < a.Length; i++) { ma += (double)a[i]; mb += (double)b[i]; }
            ma /= n; mb /= n;
            double cov = 0, va = 0, vb = 0;
            for (int i = 0; i < a.Length; i++)
            {
                double da = (double)a[i] - ma, db = (double)b[i] - mb;
                cov += da * db; va += da * da; vb += db * db;
            }
            if (va <= 0 || vb <= 0) return 0m;
            double corr = cov / Math.Sqrt(va * vb);
            if (double.IsNaN(corr) || double.IsInfinity(corr)) return 0m;
            return (decimal)corr;
        }

        // Union-Find clustering: any two open symbols whose pairwise |corr| >= corrThreshold join the
        // same cluster (clusters can chain transitively -- A~B and B~C puts A,B,C in one cluster even if
        // A~C alone is below threshold, a standard and honest way to define "one correlated group").
        // Reports the largest cluster's share of total open gross notional; Flagged when that share is
        // >= concentrationWarnPct AND the cluster actually has more than one symbol in it (a single big
        // position is concentration risk of a different, already-covered kind -- MaxSingleNotionalPct --
        // not a correlation finding).
        public static Result Evaluate(List<OpenPosition> openPositions, Dictionary<string, decimal[]> returns, decimal corrThreshold, decimal concentrationWarnPct)
        {
            var result = new Result();
            if (openPositions == null || openPositions.Count == 0)
            {
                result.DataSufficient = true;
                result.Reason = "no open positions";
                return result;
            }
            result.TotalGrossNotionalUsd = openPositions.Sum(p => p.NotionalUsd);

            var symbols = openPositions.Select(p => p.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var withData = symbols.Where(s => returns != null && returns.ContainsKey(s)).ToList();
            if (withData.Count < 2)
            {
                result.DataSufficient = false;
                result.Reason = string.Format(CultureInfo.InvariantCulture,
                    "insufficient return history for correlation ({0}/{1} open symbols have a usable kline window)", withData.Count, symbols.Count);
                return result;
            }
            result.DataSufficient = true;

            int n = withData.Count;
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            Func<int, int> find = null;
            find = x => parent[x] == x ? x : (parent[x] = find(parent[x]));
            Action<int, int> union = (x, y) => { int rx = find(x), ry = find(y); if (rx != ry) parent[rx] = ry; };

            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (Math.Abs(PearsonCorrelation(returns[withData[i]], returns[withData[j]])) >= corrThreshold)
                        union(i, j);

            var notionalBySymbol = openPositions
                .GroupBy(p => p.Symbol, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Sum(p => p.NotionalUsd), StringComparer.OrdinalIgnoreCase);

            var clusterNotional = new Dictionary<int, decimal>();
            var clusterSymbols = new Dictionary<int, List<string>>();
            for (int i = 0; i < n; i++)
            {
                int root = find(i);
                decimal notional;
                notionalBySymbol.TryGetValue(withData[i], out notional);
                if (!clusterNotional.ContainsKey(root)) { clusterNotional[root] = 0m; clusterSymbols[root] = new List<string>(); }
                clusterNotional[root] += notional;
                clusterSymbols[root].Add(withData[i]);
            }

            int maxRoot = -1; decimal maxNotional = -1m;
            foreach (var kv in clusterNotional)
                if (kv.Value > maxNotional) { maxNotional = kv.Value; maxRoot = kv.Key; }

            result.MaxClusterNotionalUsd = maxRoot >= 0 ? clusterNotional[maxRoot] : 0m;
            result.MaxClusterSymbols = maxRoot >= 0 ? clusterSymbols[maxRoot] : new List<string>();
            result.MaxClusterConcentrationPct = result.TotalGrossNotionalUsd > 0m ? result.MaxClusterNotionalUsd / result.TotalGrossNotionalUsd * 100m : 0m;
            result.Flagged = result.MaxClusterSymbols.Count > 1 && result.MaxClusterConcentrationPct >= concentrationWarnPct;
            return result;
        }
    }
}
