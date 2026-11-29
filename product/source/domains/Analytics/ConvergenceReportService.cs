using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Apex.Domains.Analytics
{
    // Convergence Protocol v1 (architecture design docs): compares the KPI
    // vector directly measurable from paper-trading telemetry against the same KPIs printed by the
    // C# native benchmark report, on whatever window each source actually covers. Only KPIs that can
    // be computed honestly from the flat realized_slippage.json ledger are reported; anything that
    // would require fragile entry/exit trade-ID reconstruction is marked N/A rather than guessed.
    public static class ConvergenceReportService
    {
        public sealed class KpiRow
        {
            public string Name;
            public string BenchValue;
            public string PaperValue;
            public string DeltaText;
            public string ToleranceText;
            public string Verdict;
        }

        private sealed class PaperRecord
        {
            public string Symbol;
            public string Side;
            public decimal SlippageBps;
            public decimal FeesUsdt;
            public decimal HoldingTimeSeconds;
            public decimal ExpectedPrice;
            public decimal Quantity;
            public DateTime? TimestampUtc;
        }

        public static string Run(string realizedSlippagePath, string benchmarkReportPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# APEX Convergence Report");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Generated at: `{0}` (Local Time)", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")));
            sb.AppendLine();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Paper ledger: `{0}`", realizedSlippagePath));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Benchmark report: `{0}`", benchmarkReportPath));
            sb.AppendLine();

            var paperRecords = ParsePaperLedger(realizedSlippagePath);
            int entryCount = 0, exitCount = 0;
            decimal paperSlippageSum = 0m; int paperSlippageN = 0;
            decimal paperFeeUsdtSum = 0m; decimal paperNotionalSum = 0m;
            decimal paperHoldSum = 0m; int paperHoldN = 0;

            foreach (var r in paperRecords)
            {
                if (string.Equals(r.Side, "ENTRY", StringComparison.OrdinalIgnoreCase)) entryCount++;
                else if (string.Equals(r.Side, "EXIT", StringComparison.OrdinalIgnoreCase)) exitCount++;

                paperSlippageSum += r.SlippageBps; paperSlippageN++;
                paperFeeUsdtSum += r.FeesUsdt;
                paperNotionalSum += r.Quantity * r.ExpectedPrice;
                if (string.Equals(r.Side, "EXIT", StringComparison.OrdinalIgnoreCase) && r.HoldingTimeSeconds > 0m)
                {
                    paperHoldSum += r.HoldingTimeSeconds;
                    paperHoldN++;
                }
            }

            decimal paperAvgSlippageBps = paperSlippageN > 0 ? paperSlippageSum / paperSlippageN : 0m;
            decimal paperFeesBps = paperNotionalSum > 0m ? (paperFeeUsdtSum / paperNotionalSum) * 10000m : 0m;
            decimal paperAvgHoldSec = paperHoldN > 0 ? paperHoldSum / paperHoldN : 0m;
            int closedTrades = exitCount;

            string benchReportText = File.Exists(benchmarkReportPath) ? File.ReadAllText(benchmarkReportPath) : "";
            decimal benchWinRate = ExtractRegexDecimal(benchReportText, @"\*\*All Filters Active \(Baseline\)\*\*\s*\|\s*[\d.]+%\s*\|\s*\d+\s*\|\s*([\d.]+)%");
            int benchFilledCount = (int)ExtractRegexDecimal(benchReportText, @"\*\*All Filters Active \(Baseline\)\*\*\s*\|\s*[\d.]+%\s*\|\s*(\d+)\s*\|");
            decimal benchTotalFeesUsdt = ExtractRegexDecimal(benchReportText, @"\*\*Total Fees Paid\*\*:\s*`\$([\d.]+)`");
            decimal benchTotalSlippageUsdt = ExtractRegexDecimal(benchReportText, @"\*\*Total Slippage Cost\*\*:\s*`\$([\d.]+)`");
            bool benchSuspect = benchReportText.IndexOf("INVALID_BENCHMARK_SUSPECT", StringComparison.OrdinalIgnoreCase) >= 0;

            var rows = new List<KpiRow>();

            rows.Add(BuildRow("closed_trades (sample size)", benchFilledCount.ToString(CultureInfo.InvariantCulture), closedTrades.ToString(CultureInfo.InvariantCulture), null, "N/A (informational)"));
            rows.Add(BuildRow("win_rate_pct", benchWinRate.ToString("F2", CultureInfo.InvariantCulture) + "%", "N/A (needs entry/exit trade-ID pairing, not reconstructed here)", null, "10% rel"));
            rows.Add(BuildRowPct("slippage_bps", 0m, paperAvgSlippageBps, "0.1 bps abs", true));
            rows.Add(BuildRowPct("fees_bps", 0m, paperFeesBps, "0.1 bps abs", true));
            rows.Add(BuildRow("avg_hold_sec", "see per-horizon table in benchmark report", paperHoldN > 0 ? paperAvgHoldSec.ToString("F1", CultureInfo.InvariantCulture) + "s" : "N/A (no closed trades)", null, "10% rel per horizon"));
            rows.Add(BuildRow("total_fees_usdt (bench window)", "$" + benchTotalFeesUsdt.ToString("F4", CultureInfo.InvariantCulture), "$" + paperFeeUsdtSum.ToString("F4", CultureInfo.InvariantCulture), null, "informational -- windows not matched"));

            sb.AppendLine("## Sample Size Gate");
            // Convergence Protocol v1, section 2.2 (operator-approved 2026-07-10): a full-count gate of
            // >=50 trades OR a time-bound fast-track of >=24h elapsed with a minimum trade floor (so a
            // single lucky trade in 24h can't masquerade as proof). Whichever condition is met first.
            const int fullSampleCount = 50;
            const int fastTrackMinTrades = 10;
            const double fastTrackHours = 24.0;

            DateTime? earliestTs = null, latestTs = null;
            foreach (var r in paperRecords)
            {
                if (!r.TimestampUtc.HasValue) continue;
                if (earliestTs == null || r.TimestampUtc.Value < earliestTs.Value) earliestTs = r.TimestampUtc;
                if (latestTs == null || r.TimestampUtc.Value > latestTs.Value) latestTs = r.TimestampUtc;
            }
            double elapsedHours = (earliestTs.HasValue && latestTs.HasValue) ? (latestTs.Value - earliestTs.Value).TotalHours : 0.0;

            bool fullSampleMet = closedTrades >= fullSampleCount;
            bool fastTrackMet = elapsedHours >= fastTrackHours && closedTrades >= fastTrackMinTrades;

            if (!fullSampleMet && !fastTrackMet)
            {
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "**INSUFFICIENT_SAMPLE**: {0} closed paper trades over {1:F1}h elapsed. Need either >= {2} closed trades, OR >= {3}h elapsed with >= {4} closed trades (24h fast-track proof), before any verdict is meaningful.",
                    closedTrades, elapsedHours, fullSampleCount, fastTrackHours, fastTrackMinTrades));
            }
            else
            {
                string reason = fullSampleMet ? "full sample" : "24h fast-track";
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Sample size OK ({0}): {1} closed paper trades over {2:F1}h elapsed.", reason, closedTrades, elapsedHours));
            }
            sb.AppendLine();

            if (benchSuspect)
            {
                sb.AppendLine("> [!WARNING]");
                sb.AppendLine("> The benchmark report itself is stamped `INVALID_BENCHMARK_SUSPECT` -- comparing paper trading against it is not meaningful until the benchmark passes its own Sanity Bounds Gate.");
                sb.AppendLine();
            }

            sb.AppendLine("## KPI Vector");
            sb.AppendLine("| KPI | Benchmark | Paper (realized_slippage.json) | Tolerance | Note |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
            foreach (var row in rows)
            {
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| {0} | {1} | {2} | {3} | {4} |", row.Name, row.BenchValue, row.PaperValue, row.ToleranceText, row.DeltaText ?? ""));
            }
            sb.AppendLine();

            string overallVerdict = (!fullSampleMet && !fastTrackMet) ? "INSUFFICIENT_SAMPLE" : (benchSuspect ? "INVALID_BENCHMARK_SUSPECT" : "PARTIAL -- win_rate/pnl_per_hour need trade-ID pairing not yet implemented, see convergence_protocol.md v1 limitations");
            sb.AppendLine("## Verdict");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "`{0}`", overallVerdict));
            sb.AppendLine();
            sb.AppendLine("Entry records: " + entryCount + ", Exit records: " + exitCount + " (from " + paperRecords.Count + " total non-ping ledger lines).");

            return sb.ToString();
        }

        private static KpiRow BuildRow(string name, string bench, string paper, string delta, string tolerance)
        {
            return new KpiRow { Name = name, BenchValue = bench, PaperValue = paper, DeltaText = delta, ToleranceText = tolerance, Verdict = "N/A" };
        }

        private static KpiRow BuildRowPct(string name, decimal benchVal, decimal paperVal, string tolerance, bool benchUnavailable)
        {
            string benchText = benchUnavailable ? "N/A (not printed by benchmark report yet)" : benchVal.ToString("F2", CultureInfo.InvariantCulture);
            return new KpiRow { Name = name, BenchValue = benchText, PaperValue = paperVal.ToString("F2", CultureInfo.InvariantCulture), DeltaText = null, ToleranceText = tolerance, Verdict = "N/A" };
        }

        private static List<PaperRecord> ParsePaperLedger(string path)
        {
            var list = new List<PaperRecord>();
            if (!File.Exists(path)) return list;

            foreach (var line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (line.IndexOf("\"rest_ping\"", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                string side = ExtractJsonField(line, "Side");
                if (string.IsNullOrEmpty(side)) continue;

                var rec = new PaperRecord
                {
                    Symbol = ExtractJsonField(line, "Symbol"),
                    Side = side,
                    SlippageBps = ParseDec(ExtractJsonField(line, "SlippageBps")),
                    FeesUsdt = ParseDec(ExtractJsonField(line, "FeesUsdt")),
                    HoldingTimeSeconds = ParseDec(ExtractJsonField(line, "HoldingTimeSeconds")),
                    ExpectedPrice = ParseDec(ExtractJsonField(line, "ExpectedPrice")),
                    Quantity = ParseDec(ExtractJsonField(line, "Quantity"))
                };
                DateTime ts;
                if (DateTime.TryParse(ExtractJsonField(line, "Timestamp"), CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out ts))
                {
                    rec.TimestampUtc = ts;
                }
                list.Add(rec);
            }
            return list;
        }

        private static decimal ParseDec(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0m;
            decimal d;
            if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return d;
            return 0m;
        }

        private static string ExtractJsonField(string line, string key)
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
            int endIdx = start;
            while (endIdx < line.Length && line[endIdx] != ',' && line[endIdx] != '}' && line[endIdx] != ']') endIdx++;
            return line.Substring(start, endIdx - start).Trim();
        }

        private static decimal ExtractRegexDecimal(string text, string pattern)
        {
            if (string.IsNullOrEmpty(text)) return 0m;
            var m = Regex.Match(text, pattern);
            if (!m.Success || m.Groups.Count < 2) return 0m;
            decimal d;
            if (decimal.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return d;
            return 0m;
        }
    }
}
