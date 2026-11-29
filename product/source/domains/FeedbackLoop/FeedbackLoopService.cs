using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.FeedbackLoop
{
    public sealed class FeedbackLoopService
    {
        public FeedbackSnapshot Build(
            TierState tierState,
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            string portfolioPressure)
        {
            return Build(tierState, ownerVerdict, capitalVerdict, replayMetrics, portfolioPressure, null, null);
        }

        public FeedbackSnapshot Build(
            TierState tierState,
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            string portfolioPressure,
            IList<ExpectationRealityGap> expectationGaps,
            NarrowLoopState narrowLoop)
        {
            var feedback = new FeedbackSnapshot
            {
                ExpectancyDecayState = replayMetrics.Expectancy < 0.05 ? "decay-active" : "decay-stable",
                FailureMemoryState = ownerVerdict.Status == "hard no-winner"
                    ? "store-no-owner-memory"
                    : capitalVerdict.Status == "denied"
                        ? "store-capital-denial-memory"
                        : "stable-memory"
            };

            // Narrow-loop detection: if provided, propagate scores
            if (narrowLoop != null)
            {
                feedback.NarrowLoopScore = narrowLoop.NarrowLoopScore;
                feedback.ExplorationScore = narrowLoop.RealNewIdeaYield;
                feedback.NarrowLoopOwners.AddRange(narrowLoop.SuppressedOwners);
            }

            // Expectation gap analysis: extract top gap owners
            if (expectationGaps != null && expectationGaps.Count > 0)
            {
                var gapOwnerCounts = expectationGaps
                    .Where(g => !string.IsNullOrEmpty(g.PrimaryGapOwner) && g.PrimaryGapOwner != "NONE")
                    .GroupBy(g => g.PrimaryGapOwner, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(grp => grp.Count())
                    .Take(5)
                    .Select(grp => string.Format("{0} ({1} gaps)", grp.Key, grp.Count()))
                    .ToList();
                feedback.ExpectationGapOwners.AddRange(gapOwnerCounts);

                var falseAdmits = expectationGaps.Count(g => g.ActualNetPnl < -0.04);
                feedback.FalseAdmitRate = expectationGaps.Count == 0
                    ? 0
                    : Math.Round((double)falseAdmits / expectationGaps.Count, 4);

                // Identify false-admit owners: families that produce most negative gaps
                var falseAdmitFamilies = expectationGaps
                    .Where(g => g.ActualNetPnl < -0.04)
                    .GroupBy(g => g.GapClassification ?? "unknown", StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(grp => grp.Count())
                    .Take(3)
                    .Select(grp => grp.Key)
                    .ToList();
                feedback.FalseAdmitOwners.AddRange(falseAdmitFamilies);
            }

            // Discovery strength verdict
            var aliveCandidates = tierState.Candidates.Count(c => c.Alive);
            var totalCandidates = tierState.Candidates.Count;
            var premiumDensity = totalCandidates == 0 ? 0.0 : (double)aliveCandidates / totalCandidates;

            feedback.DiscoveryStrengthVerdict =
                premiumDensity >= 0.60 && replayMetrics.Expectancy >= 0.08 ? "DISCOVERY_STRONG" :
                premiumDensity >= 0.40 && replayMetrics.Expectancy >= 0.04 ? "DISCOVERY_MEDIUM" :
                "DISCOVERY_WEAK";

            feedback.Notes.Add(portfolioPressure);
            feedback.Notes.Add(totalCandidates == 0
                ? "No governed candidates survived the wave."
                : string.Format("{0}/{1} candidates alive (density={2:P0})", aliveCandidates, totalCandidates, premiumDensity));
            feedback.Notes.Add(ownerVerdict.Status == "exact winner-owner"
                ? "Exact owner surfaced."
                : "Hard no-winner remains active.");
            feedback.Notes.Add(string.Format("FalseAdmitRate={0:P1} NarrowLoopScore={1:F2} ExplorationScore={2:F2}",
                feedback.FalseAdmitRate, feedback.NarrowLoopScore, feedback.ExplorationScore));

            return feedback;
        }
    }
}
