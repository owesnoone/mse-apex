using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Apex.Contracts;
using Apex.Platform.Persistence;

namespace Apex.Domains.ReplayEvaluation
{
    public sealed class ReplayEvaluationService
    {
        private readonly JsonFileStore store;

        public ReplayEvaluationService(JsonFileStore store)
        {
            this.store = store;
        }

        public ReplayMetrics Evaluate(CanonicalPaths paths, BranchCandidate winningCandidate)
        {
            var currentRoot = Path.Combine(paths.RuntimeReplayRoot, "current");
            var tradesPath = Path.Combine(currentRoot, "trades.csv");
            var equityPath = Path.Combine(currentRoot, "equity.csv");
            var baselinePath = Path.Combine(paths.RuntimeReplayRoot, "baseline", "golden_reference.json");

            Directory.CreateDirectory(currentRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(baselinePath));

            if (!File.Exists(tradesPath) || !File.Exists(equityPath))
            {
                SeedReplayFiles(tradesPath, equityPath, winningCandidate);
            }

            if (!File.Exists(baselinePath))
            {
                this.store.WriteJson(baselinePath, new SurfaceState { Value = "baseline-ready", Summary = "Golden reference baseline created." });
            }

            var tradePnls = File.ReadAllLines(tradesPath)
                .Skip(1)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line.Split(','))
                .Select(columns => double.Parse(columns[1], CultureInfo.InvariantCulture))
                .ToList();

            var equitySeries = File.ReadAllLines(equityPath)
                .Skip(1)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line.Split(','))
                .Select(columns => double.Parse(columns[1], CultureInfo.InvariantCulture))
                .ToList();

            var positive = tradePnls.Where(value => value > 0).Sum();
            var negative = Math.Abs(tradePnls.Where(value => value < 0).Sum());
            var profitFactor = negative == 0 ? positive : positive / negative;
            var peak = 1.0;
            var maxDrawdown = 0.0;
            foreach (var point in equitySeries)
            {
                peak = Math.Max(peak, point);
                maxDrawdown = Math.Max(maxDrawdown, peak == 0 ? 0 : (peak - point) / peak);
            }

            var metrics = new ReplayMetrics
            {
                TradeCount = tradePnls.Count,
                Expectancy = tradePnls.Count == 0 ? winningCandidate == null ? 0 : winningCandidate.Expectancy : tradePnls.Average(),
                ProfitFactor = Math.Round(profitFactor, 4),
                MaxDrawdown = Math.Round(maxDrawdown, 4),
                RealismScore = Math.Round(winningCandidate == null ? tradePnls.Count == 0 ? 0 : 0.50 : winningCandidate.ExecutionRealism, 4)
            };

            this.store.WriteJson(Path.Combine(currentRoot, "metrics.json"), metrics);
            this.store.WriteText(Path.Combine(currentRoot, "summary.md"), BuildSummary(metrics));
            return metrics;
        }

        private static void SeedReplayFiles(string tradesPath, string equityPath, BranchCandidate winningCandidate)
        {
            var tradeLines = new List<string> { "trade_id,pnl" };
            var equityLines = new List<string> { "step,equity" };

            if (winningCandidate != null)
            {
                tradeLines.Add("1," + winningCandidate.Expectancy.ToString(CultureInfo.InvariantCulture));
                tradeLines.Add("2," + (winningCandidate.Expectancy * 0.75).ToString(CultureInfo.InvariantCulture));
                tradeLines.Add("3," + (-winningCandidate.Fragility * 0.20).ToString(CultureInfo.InvariantCulture));
                equityLines.Add("0,1.00");
                equityLines.Add("1," + (1.00 + winningCandidate.Expectancy).ToString(CultureInfo.InvariantCulture));
                equityLines.Add("2," + (1.00 + winningCandidate.Expectancy + (winningCandidate.Expectancy * 0.75)).ToString(CultureInfo.InvariantCulture));
                equityLines.Add("3," + (1.00 + winningCandidate.Expectancy + (winningCandidate.Expectancy * 0.55)).ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                equityLines.Add("0,1.00");
            }

            File.WriteAllLines(tradesPath, tradeLines, Encoding.UTF8);
            File.WriteAllLines(equityPath, equityLines, Encoding.UTF8);
        }

        private static string BuildSummary(ReplayMetrics metrics)
        {
            return string.Join(Environment.NewLine, new[]
            {
                "# Replay Summary",
                string.Empty,
                "- Trade count: " + metrics.TradeCount,
                "- Expectancy: " + metrics.Expectancy.ToString("0.0000", CultureInfo.InvariantCulture),
                "- Profit factor: " + metrics.ProfitFactor.ToString("0.0000", CultureInfo.InvariantCulture),
                "- Max drawdown: " + metrics.MaxDrawdown.ToString("0.0000", CultureInfo.InvariantCulture),
                "- Realism score: " + metrics.RealismScore.ToString("0.0000", CultureInfo.InvariantCulture)
            });
        }
    }
}
