using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.EdgeDiscovery
{
    /// <summary>
    /// Ranks discovered edge clusters by real economic quality:
    /// gross/net/fully-loaded expectancy, stability, CI95 contribution, portfolio usefulness.
    /// Only clusters with positive fully-loaded expectancy pass as viable.
    /// </summary>
    public sealed class EdgeClusterRankingService
    {
        // Round-trip cost estimate (maker+taker testnet proxy)
        private const double RoundTripCostPct = 0.04;

        // Minimum fully-loaded expectancy for a cluster to be VIABLE or above
        private const double MinFullyLoadedForViable = 0.02;

        public IList<EdgeCluster> Rank(IList<BranchCandidate> aliveCandidates)
        {
            if (aliveCandidates == null || aliveCandidates.Count == 0)
            {
                return new List<EdgeCluster>();
            }

            // Group alive candidates into clusters by family+motif+regime
            var groups = aliveCandidates
                .GroupBy(c => string.Join("|", c.Family, c.StructuralMotif, c.Regime),
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

            var clusters = new List<EdgeCluster>();
            var totalAlive = aliveCandidates.Count;

            foreach (var group in groups)
            {
                var members = group.ToList();
                var avgGrossExpectancy = members.Average(c => c.Expectancy);
                var avgNetExpectancy = avgGrossExpectancy - RoundTripCostPct;
                var avgFullyLoadedExpectancy = avgNetExpectancy - (avgGrossExpectancy * 0.05); // slippage est.
                var avgFragility = members.Average(c => c.Fragility);
                var avgBreadth = members.Average(c => c.BreadthScore);
                var avgRfFit = members.Average(c => c.RegimeFamilyFitScore);
                var avgMsFit = members.Average(c => c.MotifSessionFitScore);

                // Stability: inverse of average fragility, boosted by fit scores
                var stability = Math.Round((1.0 - avgFragility) * 0.6 + avgRfFit * 0.2 + avgMsFit * 0.2, 4);

                // Scarcity: proportion of total alive candidates this cluster represents (inverted — smaller = scarcer)
                var scarcity = Math.Round(1.0 - ((double)members.Count / Math.Max(1, totalAlive)), 4);

                // CI95 contribution proxy: stability × fully-loaded expectancy × member count weight
                var ci95Contribution = Math.Round(stability * Math.Max(0, avgFullyLoadedExpectancy) * (1.0 + scarcity * 0.5), 4);

                // Portfolio usefulness: diversity contribution — how unique is this cluster vs others
                var sessionDiversity = members.Select(c => c.Session).Distinct(StringComparer.OrdinalIgnoreCase).Count() / 3.0;
                var portfolioUsefulness = Math.Round((avgBreadth + sessionDiversity + scarcity) / 3.0, 4);

                // Overlap penalty: more than 3 members in same family/regime = concentration risk
                var overlapPenalty = Math.Round(Math.Max(0, (members.Count - 2) * 0.08), 4);

                // Cluster grade
                var grade = ClassifyCluster(avgFullyLoadedExpectancy, stability, portfolioUsefulness, overlapPenalty);

                // Failure modes
                var failureModes = new List<string>();
                if (avgRfFit < 0.50) failureModes.Add("regime-family-mismatch");
                if (avgMsFit < 0.55) failureModes.Add("motif-session-mismatch");
                if (avgFragility > 0.45) failureModes.Add("fragility-elevated");
                if (overlapPenalty > 0.20) failureModes.Add("concentration-overlap");
                if (avgFullyLoadedExpectancy < 0) failureModes.Add("cost-killed-fully-loaded");

                var parts = group.Key.Split('|');
                clusters.Add(new EdgeCluster
                {
                    ClusterId = "cluster-" + group.Key.Replace("|", "-").Replace(" ", "-").ToLowerInvariant(),
                    Family = parts.Length > 0 ? parts[0] : string.Empty,
                    Motif = parts.Length > 1 ? parts[1] : string.Empty,
                    Regime = parts.Length > 2 ? parts[2] : string.Empty,
                    Session = members.Select(c => c.Session).GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
                        .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? string.Empty,
                    GrossExpectancy = Math.Round(avgGrossExpectancy, 4),
                    NetExpectancy = Math.Round(avgNetExpectancy, 4),
                    FullyLoadedExpectancy = Math.Round(avgFullyLoadedExpectancy, 4),
                    Stability = stability,
                    Scarcity = scarcity,
                    CI95Contribution = ci95Contribution,
                    PortfolioUsefulness = portfolioUsefulness,
                    OverlapPenalty = overlapPenalty,
                    ClusterGrade = grade,
                    FailureModes = failureModes.Count == 0 ? new List<string> { "none-identified" } : failureModes
                });
            }

            // Sort: DOMINATION first, then PREDATORY, then STRONG, then VIABLE, then rest
            return clusters.OrderByDescending(c => ClusterGradeOrder(c.ClusterGrade))
                .ThenByDescending(c => c.FullyLoadedExpectancy)
                .ToList();
        }

        private static string ClassifyCluster(double fullyLoaded, double stability, double portfolioUsefulness, double overlapPenalty)
        {
            if (fullyLoaded < 0) return "FORBIDDEN_CLUSTER";
            if (fullyLoaded < MinFullyLoadedForViable) return "FRAGILE_CLUSTER";
            if (overlapPenalty > 0.30) return "DRAG_CLUSTER";

            var score = fullyLoaded * 3.0 + stability * 2.0 + portfolioUsefulness;
            if (score >= 0.60) return "DOMINATION_CLUSTER";
            if (score >= 0.45) return "PREDATORY_CLUSTER";
            if (score >= 0.30) return "STRONG_CLUSTER";
            return "VIABLE_CLUSTER";
        }

        private static int ClusterGradeOrder(string grade)
        {
            switch (grade)
            {
                case "DOMINATION_CLUSTER": return 6;
                case "PREDATORY_CLUSTER": return 5;
                case "STRONG_CLUSTER": return 4;
                case "VIABLE_CLUSTER": return 3;
                case "DRAG_CLUSTER": return 2;
                case "FRAGILE_CLUSTER": return 1;
                default: return 0;
            }
        }
    }
}
