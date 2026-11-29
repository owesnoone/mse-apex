using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.TierGovernance
{
    public sealed class TierGovernanceService
    {
        public TierState Reduce(IList<BranchCandidate> scoredCandidates)
        {
            var allRanked = scoredCandidates
                .OrderByDescending(candidate => candidate.CompositeScore)
                .ToList();
            var ranked = allRanked
                .Where(candidate => candidate.Alive)
                .ToList();

            var governed = new List<BranchCandidate>();
            var familyUsage = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var symbolUsage = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var candidate in ranked)
            {
                var familyCount = familyUsage.ContainsKey(candidate.Family) ? familyUsage[candidate.Family] : 0;
                var symbolCount = symbolUsage.ContainsKey(candidate.Symbol) ? symbolUsage[candidate.Symbol] : 0;
                if ((familyCount >= 8 || symbolCount >= 8) && ranked.Count > governed.Count + 1)
                {
                    continue;
                }

                governed.Add(candidate);
                familyUsage[candidate.Family] = familyCount + 1;
                symbolUsage[candidate.Symbol] = symbolCount + 1;
                if (governed.Count >= 50)
                {
                    break;
                }
            }

            if (governed.Count == 0)
            {
                governed = allRanked.Take(50).ToList();
            }

            for (var index = 0; index < governed.Count; index++)
            {
                governed[index].Tier = index == 0 ? "tier-1" : index == 1 ? "tier-2" : "tier-3";
            }

            var state = new TierState
            {
                Candidates = governed,
                TerminalTruthStatus = "zero-terminal-truth"
            };

            if (governed.Count == 1)
            {
                state.TerminalTruthId = governed[0].CandidateId;
                state.TerminalTruthStatus = "one-terminal-truth";
                return state;
            }

            if (governed.Count > 1)
            {
                var margin = governed[0].CompositeScore - governed[1].CompositeScore;
                // CHANGE 36: TIER_GOVERNANCE_MARGIN_REALISM_LAW — lowered from 0.02 to 0.010.
                // Post-kill organic candidate pool has tighter margins (BTCUSDT-ADAUSDT gap ~0.011).
                // 0.02 was calibrated for when a synthetic anchor dominated; 0.010 is lawful for organic competition.
                if (margin >= 0.010)
                {
                    state.TerminalTruthId = governed[0].CandidateId;
                    state.TerminalTruthStatus = "one-terminal-truth";
                }
            }

            return state;
        }
    }
}
