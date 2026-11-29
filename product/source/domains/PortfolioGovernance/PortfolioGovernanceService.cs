using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.PortfolioGovernance
{
    public sealed class PortfolioGovernanceService
    {
        public static readonly PortfolioGovernanceService Instance = new PortfolioGovernanceService();

        private string cachedActiveSymbolsCsv = null;
        private string[] cachedActiveSymbols = null;
        private readonly object ActiveSymbolsCacheLock = new object();

        private string[] GetParsedActiveSymbols(string activeSymbolsCsv)
        {
            if (activeSymbolsCsv == null)
                return null;

            lock (ActiveSymbolsCacheLock)
            {
                if (string.Equals(activeSymbolsCsv, this.cachedActiveSymbolsCsv, System.StringComparison.Ordinal))
                {
                    return this.cachedActiveSymbols;
                }
            }

            string[] parts = activeSymbolsCsv.Split(new char[] { '|', ';', ',', '~', ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>();

            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (string.IsNullOrEmpty(part))
                    continue;
                string[] subParts = part.Split('_');
                string sym = subParts[0];
                if (!string.IsNullOrEmpty(sym) && !string.Equals(sym, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(sym);
                }
            }

            string[] result = list.ToArray();
            lock (ActiveSymbolsCacheLock)
            {
                this.cachedActiveSymbolsCsv = activeSymbolsCsv;
                this.cachedActiveSymbols = result;
            }
            return result;
        }

        private const int MaxFamilyConcentrationPct = 60;
        private const int MaxSymbolConcentrationPct = 40;

        /// <summary>
        /// Returns a compact human-readable pressure description (used in feedback/logs).
        /// </summary>
        public string DescribePressure(TierState tierState)
        {
            if (tierState == null || tierState.Candidates.Count == 0)
            {
                return "No portfolio pressure because the governed surface is empty.";
            }

            var dominantFamily = tierState.Candidates.GroupBy(candidate => candidate.Family)
                .OrderByDescending(group => group.Count())
                .First();

            return dominantFamily.Count() > 1
                ? "Portfolio pressure concentrated in family " + dominantFamily.Key + "."
                : "Portfolio pressure is diversified across governed families.";
        }

        /// <summary>
        /// Full governance assessment: detects concentration, breadth, multi-edge readiness.
        /// Returns rebalance recommendations without mutating state.
        /// </summary>
        public PortfolioGovernancePack Assess(TierState tierState)
        {
            var pack = new PortfolioGovernancePack();

            if (tierState == null || tierState.Candidates == null || tierState.Candidates.Count == 0)
            {
                pack.Classification = "PORTFOLIO_GOVERNANCE_EMPTY";
                pack.BreadthVerdict = "empty";
                pack.ConcentrationVerdict = "empty";
                pack.MultiEdgeReadiness = "not-ready-empty-tier";
                pack.Recommendations.Add("No governed candidates — run discovery and successor waves first.");
                return pack;
            }

            var total = tierState.Candidates.Count;
            pack.TotalCandidates = total;

            // Family concentration
            var byFamily = tierState.Candidates.GroupBy(c => c.Family ?? "unknown")
                .OrderByDescending(g => g.Count()).ToList();
            var topFamily = byFamily.First();
            var topFamilyPct = (int)Math.Round(100.0 * topFamily.Count() / total);
            pack.DominantFamily = topFamily.Key;
            pack.DominantFamilyPct = topFamilyPct;
            pack.UniqueFamilies = byFamily.Count;

            // Symbol concentration
            var bySymbol = tierState.Candidates.GroupBy(c => c.Symbol ?? "unknown")
                .OrderByDescending(g => g.Count()).ToList();
            var topSymbol = bySymbol.First();
            var topSymbolPct = (int)Math.Round(100.0 * topSymbol.Count() / total);
            pack.DominantSymbol = topSymbol.Key;
            pack.DominantSymbolPct = topSymbolPct;
            pack.UniqueSymbols = bySymbol.Count;

            // Concentration law
            if (topFamilyPct > MaxFamilyConcentrationPct)
            {
                pack.Constraints.Add("Family concentration too high: " + topFamily.Key + " = " + topFamilyPct + "% (max " + MaxFamilyConcentrationPct + "%).");
                pack.ConcentrationVerdict = "CONCENTRATED";
                pack.Recommendations.Add("Prune " + topFamily.Key + " family candidates to below " + MaxFamilyConcentrationPct + "%.");
            }
            else if (topSymbolPct > MaxSymbolConcentrationPct)
            {
                pack.Constraints.Add("Symbol concentration too high: " + topSymbol.Key + " = " + topSymbolPct + "% (max " + MaxSymbolConcentrationPct + "%).");
                pack.ConcentrationVerdict = "CONCENTRATED";
                pack.Recommendations.Add("Prune " + topSymbol.Key + " symbol candidates to below " + MaxSymbolConcentrationPct + "%.");
            }
            else
            {
                pack.ConcentrationVerdict = "DIVERSIFIED";
            }

            // Breadth assessment
            if (pack.UniqueFamilies >= 3 && pack.UniqueSymbols >= 4)
            {
                pack.BreadthVerdict = "BROAD";
            }
            else if (pack.UniqueFamilies >= 2 && pack.UniqueSymbols >= 2)
            {
                pack.BreadthVerdict = "ADEQUATE";
            }
            else
            {
                pack.BreadthVerdict = "NARROW";
                pack.Recommendations.Add("Expand discovery to include more families and symbols.");
            }

            // Multi-edge readiness
            var hasTerminalTruth = !string.IsNullOrWhiteSpace(tierState.TerminalTruthId);
            var hasSecondary = tierState.Candidates.Count >= 2 &&
                               tierState.Candidates.Skip(1).Any(c => c.CompositeScore > 0.4);

            if (hasTerminalTruth && hasSecondary && pack.ConcentrationVerdict == "DIVERSIFIED" && pack.BreadthVerdict != "NARROW")
            {
                pack.MultiEdgeReadiness = "MULTI_EDGE_READY";
            }
            else if (hasTerminalTruth && hasSecondary)
            {
                pack.MultiEdgeReadiness = "MULTI_EDGE_READY_WITH_CONSTRAINTS";
                if (!hasTerminalTruth)
                {
                    pack.Recommendations.Add("No terminal truth — run owner court to surface exact winner.");
                }
            }
            else
            {
                pack.MultiEdgeReadiness = "MULTI_EDGE_NOT_READY";
                pack.Recommendations.Add("Need at least 2 strong candidates with terminal truth for multi-edge.");
            }

            // Final classification
            if (pack.Constraints.Count == 0 && pack.MultiEdgeReadiness == "MULTI_EDGE_READY")
            {
                pack.Classification = "PORTFOLIO_GOVERNANCE_FULLY_MAXED";
            }
            else if (pack.Constraints.Count == 0)
            {
                pack.Classification = "PORTFOLIO_GOVERNANCE_MAXED_WITH_CONSTRAINTS";
            }
            else
            {
                pack.Classification = "PORTFOLIO_GOVERNANCE_STRONGER";
            }

            return pack;
        }

        public decimal CalculateCovarianceAdjustedSize(string symbol, string activeSymbolsCsv, decimal baseSize)
        {
            if (string.IsNullOrEmpty(activeSymbolsCsv) || string.Equals(activeSymbolsCsv, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                return baseSize;
            }

            string[] activeSymbols = GetParsedActiveSymbols(activeSymbolsCsv);
            if (activeSymbols == null || activeSymbols.Length == 0)
            {
                return baseSize;
            }

            double sumCorr = 0.0;
            int count = 0;
            for (int i = 0; i < activeSymbols.Length; i++)
            {
                string active = activeSymbols[i];
                if (string.Equals(active, symbol, StringComparison.OrdinalIgnoreCase))
                    continue;

                double corr = Apex.Domains.ExchangeClient.CorrelationCache.GetCachedCorrelation(symbol, active);
                sumCorr += corr;
                count++;
            }

            if (count == 0)
            {
                return baseSize;
            }

            double avgCorr = sumCorr / count;
            double multiplier = 1.0;
            if (avgCorr > 0.0)
            {
                multiplier = 1.0 / (1.0 + avgCorr * 1.5);
            }
            else if (avgCorr < 0.0)
            {
                multiplier = 1.0 + Math.Abs(avgCorr) * 0.2;
            }

            if (multiplier < 0.2) multiplier = 0.2;
            if (multiplier > 1.5) multiplier = 1.5;

            return baseSize * (decimal)multiplier;
        }
    }

    public sealed class PortfolioGovernancePack
    {
        public PortfolioGovernancePack()
        {
            this.Constraints = new List<string>();
            this.Recommendations = new List<string>();
        }

        public string Classification { get; set; }
        public string BreadthVerdict { get; set; }
        public string ConcentrationVerdict { get; set; }
        public string MultiEdgeReadiness { get; set; }
        public int TotalCandidates { get; set; }
        public int UniqueFamilies { get; set; }
        public int UniqueSymbols { get; set; }
        public string DominantFamily { get; set; }
        public int DominantFamilyPct { get; set; }
        public string DominantSymbol { get; set; }
        public int DominantSymbolPct { get; set; }
        public List<string> Constraints { get; set; }
        public List<string> Recommendations { get; set; }
    }
}
