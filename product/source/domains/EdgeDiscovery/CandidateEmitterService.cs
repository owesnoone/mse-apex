using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.EdgeDiscovery
{
    /// <summary>
    /// Converts high-value edge cluster output into governed candidate intent artifacts.
    /// Only STRONG, PREDATORY, and DOMINATION clusters emit candidates.
    /// Each emitted candidate carries full expectation-at-entry truth.
    /// No direct live claims, no bypass of replay/proof/governance.
    /// </summary>
    public sealed class CandidateEmitterService
    {
        private static readonly HashSet<string> EmittableGrades = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "STRONG_CLUSTER", "PREDATORY_CLUSTER", "DOMINATION_CLUSTER"
        };

        public IList<ExpectationEntryRecord> Emit(IList<EdgeCluster> clusters, DateTime utcNow)
        {
            var records = new List<ExpectationEntryRecord>();

            foreach (var cluster in clusters.Where(c => EmittableGrades.Contains(c.ClusterGrade)))
            {
                var expectedExitReason = cluster.Stability >= 0.70
                    ? "DYNAMIC_EXIT_SIGNAL"
                    : "HOLD_TIME_ELAPSED";

                var expectedContext = string.Format(
                    "family={0} motif={1} regime={2} session={3}",
                    cluster.Family, cluster.Motif, cluster.Regime, cluster.Session);

                var failureModes = cluster.FailureModes.Count > 0 && cluster.FailureModes[0] != "none-identified"
                    ? string.Join(", ", cluster.FailureModes)
                    : "none-identified";

                var whyExists = string.Format(
                    "{0}/{1} cluster — fully-loaded-exp={2:F4} stability={3:F2}",
                    cluster.Family, cluster.Regime,
                    cluster.FullyLoadedExpectancy, cluster.Stability);

                var whyShouldWin = cluster.ClusterGrade == "DOMINATION_CLUSTER"
                    ? "Domination-grade: high stability, strong CI95 contribution, low overlap"
                    : cluster.ClusterGrade == "PREDATORY_CLUSTER"
                        ? "Predatory-grade: strong structural fit, viable fully-loaded expectancy"
                        : "Strong-grade: passes all economic gates with margin";

                // Estimated capture ratio based on stability and session fit
                var expectedCaptureRatio = Math.Round(0.45 + cluster.Stability * 0.30, 4);

                // Move/cost ratio proxy: fully-loaded / round-trip cost
                var moveToCostRatio = Math.Round(cluster.FullyLoadedExpectancy / 0.04, 2);

                records.Add(new ExpectationEntryRecord
                {
                    CandidateId = cluster.ClusterId,
                    Symbol = "DISCOVERY_ONLY_NON_EXECUTABLE",
                    Family = cluster.Family,
                    Motif = cluster.Motif,
                    Regime = cluster.Regime,
                    Session = cluster.Session,
                    ExpectedGrossPnl = cluster.GrossExpectancy,
                    ExpectedNetPnl = cluster.NetExpectancy,
                    ExpectedFullyLoadedPnl = cluster.FullyLoadedExpectancy,
                    ExpectedCaptureRatio = expectedCaptureRatio,
                    ExpectedMoveToCostRatio = moveToCostRatio,
                    ExpectedConfidence = Math.Round(0.55 + cluster.Stability * 0.30, 4),
                    ExpectedExitReason = expectedExitReason,
                    ExpectedContext = expectedContext + " executable=false source=discovery_only",
                    ExpectedFailureModes = failureModes,
                    ExpectedWhyThisTradeExists = whyExists,
                    ExpectedWhyThisShouldWin = whyShouldWin + " | DISCOVERY_ONLY_NON_EXECUTABLE",
                    EntryTimestamp = utcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
                });
            }

            return records;
        }
    }
}
