using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.EdgeDiscovery
{
    /// <summary>
    /// Detects narrow-loop recycling patterns in the discovery pipeline.
    /// Suppresses stale loops and forces exploration toward new structures.
    /// </summary>
    public sealed class NarrowLoopService
    {
        // A family/motif/regime is "recycled" if it appears in >=60% of waves without producing a winner
        private const double RecycleThreshold = 0.60;
        private const double StagnationThreshold = 0.30;

        public NarrowLoopState Analyze(
            IList<BranchCandidate> currentCandidates,
            IList<BranchCandidate> historicalWinners,
            int wavesWithoutNewFamily)
        {
            var state = new NarrowLoopState();

            if (currentCandidates == null || currentCandidates.Count == 0)
            {
                state.NarrowLoopScore = 1.0;
                state.ExplorationStagnationScore = 1.0;
                state.RealNewIdeaYield = 0.0;
                state.NarrowLoopVerdict = "NARROW_LOOP_ABSOLUTE";
                state.SuppressedOwners.Add("no-candidates-in-queue");
                return state;
            }

            var currentFamilies = currentCandidates
                .GroupBy(c => c.Family, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var currentMotifs = currentCandidates
                .GroupBy(c => c.StructuralMotif, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var currentRegimes = currentCandidates
                .GroupBy(c => c.Regime, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var total = currentCandidates.Count;

            // Detect recycled families: family takes > RecycleThreshold of queue
            foreach (var kvp in currentFamilies)
            {
                var fraction = (double)kvp.Value / total;
                if (fraction >= RecycleThreshold)
                {
                    state.RecycledFamilies.Add(string.Format("{0} ({1:P0})", kvp.Key, fraction));
                    state.SuppressedOwners.Add(string.Format("family-recycle:{0}", kvp.Key));
                }
            }

            // Detect recycled motifs
            foreach (var kvp in currentMotifs)
            {
                var fraction = (double)kvp.Value / total;
                if (fraction >= RecycleThreshold)
                {
                    state.RecycledMotifs.Add(string.Format("{0} ({1:P0})", kvp.Key, fraction));
                    state.SuppressedOwners.Add(string.Format("motif-recycle:{0}", kvp.Key));
                }
            }

            // Detect recycled regimes
            foreach (var kvp in currentRegimes)
            {
                var fraction = (double)kvp.Value / total;
                if (fraction >= RecycleThreshold)
                {
                    state.RecycledRegimes.Add(string.Format("{0} ({1:P0})", kvp.Key, fraction));
                    state.SuppressedOwners.Add(string.Format("regime-recycle:{0}", kvp.Key));
                }
            }

            // Narrow-loop score: fraction of recycled families + motifs + regimes
            var recycleRatio = (double)state.SuppressedOwners.Count /
                Math.Max(1, currentFamilies.Count + currentMotifs.Count + currentRegimes.Count);
            state.NarrowLoopScore = Math.Round(Math.Min(1.0, recycleRatio), 4);

            // Exploration stagnation: how long since a new family appeared as winner
            var stagnationPenalty = Math.Min(1.0, wavesWithoutNewFamily * 0.1);
            state.ExplorationStagnationScore = Math.Round(stagnationPenalty, 4);

            // Real new idea yield: fraction of current candidates NOT in historical winners' families
            var winnerFamilies = new HashSet<string>(
                (historicalWinners ?? new List<BranchCandidate>()).Select(c => c.Family),
                StringComparer.OrdinalIgnoreCase);
            var newFamilyCandidates = currentCandidates.Count(c => !winnerFamilies.Contains(c.Family));
            state.RealNewIdeaYield = Math.Round((double)newFamilyCandidates / Math.Max(1, total), 4);

            // Verdict
            state.NarrowLoopVerdict =
                state.NarrowLoopScore >= 0.70 ? "NARROW_LOOP_ABSOLUTE" :
                state.NarrowLoopScore >= 0.50 ? "NARROW_LOOP_STRONG" :
                state.ExplorationStagnationScore >= StagnationThreshold ? "NARROW_LOOP_USEFUL" :
                "NARROW_LOOP_WEAK";

            return state;
        }
    }
}
