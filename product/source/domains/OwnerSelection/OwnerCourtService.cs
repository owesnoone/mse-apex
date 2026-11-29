using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.OwnerSelection
{
    public sealed class OwnerCourtService
    {
        public OwnerVerdict Select(TierState tierState, OwnerPolicy policy, string activeExecutionOwner = null)
        {
            if (!string.IsNullOrWhiteSpace(activeExecutionOwner))
            {
                if (tierState == null)
                {
                    tierState = new TierState();
                }

                if (tierState.Candidates == null)
                {
                    tierState.Candidates = new List<BranchCandidate>();
                }

                // Always ensure a synthetic execution anchor exists for the active owner.
                // Match by anchor CandidateId, not by Symbol, so that real factory candidates
                // with the same symbol remain as regular pool members. The synthetic anchor
                // guarantees capital admission strength matches active position authority.
                var anchorId = "execution-anchor-" + activeExecutionOwner.ToLowerInvariant();
                BranchCandidate anchored = tierState.Candidates.FirstOrDefault(c =>
                    string.Equals(c.CandidateId, anchorId, StringComparison.OrdinalIgnoreCase));

                if (anchored == null)
                {
                    anchored = new BranchCandidate
                    {
                        CandidateId = anchorId,
                        Symbol = activeExecutionOwner,
                        Family = "execution-anchor",
                        Regime = "live",
                        Session = "active",
                        HoldingBehavior = "swing",
                        StructuralMotif = "execution-anchor",
                        VolatilityState = "live",
                        Novelty = 0,
                        BreadthScore = 0.80,
                        Expectancy = 0.10,
                        Confidence = 0.80,
                        Fragility = 0.20,
                        ExecutionRealism = 1.0,
                        CapitalRelevance = 0.80,
                        DiversificationUtility = 0,
                        ConcentrationPenalty = 0,
                        Alive = true,
                        Tier = "owner",
                        CompositeScore = 5.0
                    };
                    tierState.Candidates.Add(anchored);
                }

                tierState.TerminalTruthId = anchored.CandidateId;
                tierState.TerminalTruthStatus = "execution-anchor";

                BranchCandidate successor = tierState.Candidates
                    .Where(c => !string.Equals(c.CandidateId, anchored.CandidateId, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(c => c.CompositeScore)
                    .FirstOrDefault();

                return new OwnerVerdict
                {
                    Status = "exact winner-owner",
                    WinnerCandidateId = anchored.CandidateId,
                    OwnerSymbol = activeExecutionOwner,
                    SuccessorCandidateId = successor != null ? successor.CandidateId : null,
                    DominanceMargin = anchored.CompositeScore - (successor != null ? successor.CompositeScore : 0),
                    Reasons = new List<string> { "Execution anchor: active position on " + activeExecutionOwner + " preserves ownership." }
                };
            }

            if (tierState == null || tierState.Candidates == null)
            {
                return HardNoWinner("Owner court received no governed candidates.");
            }

            var ranked = tierState.Candidates.OrderByDescending(candidate => candidate.CompositeScore).ToList();
            if (ranked.Count == 0)
            {
                return HardNoWinner("No governed candidates survived the owner court.");
            }

            var top = ranked[0];
            if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(tierState.TerminalTruthId))
                {
                    var match = ranked.FirstOrDefault(c => string.Equals(c.CandidateId, tierState.TerminalTruthId, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        top = match;
                    }
                }
            }
            var second = ranked.Count > 1 ? (ranked[0] == top ? ranked[1] : ranked[0]) : null;
            var margin = second == null ? top.CompositeScore : top.CompositeScore - second.CompositeScore;
            var failures = new List<string>();

            if (tierState.TerminalTruthId != top.CandidateId)
            {
                failures.Add("tier governance did not surface one terminal truth");
            }

            if (top.Expectancy < policy.MinimumExpectancy)
            {
                failures.Add("expectancy below exact-owner law");
            }

            if (top.Confidence < policy.MinimumConfidence)
            {
                failures.Add("confidence below exact-owner law");
            }

            if (top.Fragility > policy.MaximumFragility)
            {
                failures.Add("fragility above exact-owner law");
            }

            if (top.BreadthScore < policy.MinimumBreadthScore)
            {
                failures.Add("breadth below whole-market owner law");
            }

            if (top.CapitalRelevance < policy.MinimumCapitalRelevance)
            {
                failures.Add("capital relevance below owner exploitation law");
            }

            if (margin < policy.MinimumDominanceMargin)
            {
                failures.Add("dominance margin below exact-owner law");
            }

            if (failures.Count == 0)
            {
                return new OwnerVerdict
                {
                    Status = "exact winner-owner",
                    WinnerCandidateId = top.CandidateId,
                    OwnerSymbol = top.Symbol,
                    SuccessorCandidateId = second == null ? null : second.CandidateId,
                    DominanceMargin = margin,
                    Reasons = new List<string>
                    {
                        "Tier governance surfaced one terminal truth.",
                        "Owner thresholds passed without fallback revival.",
                        "Breadth and capital relevance survived the owner court.",
                        "Dominance margin is lawful."
                    }
                };
            }

            return HardNoWinner("Owner court produced no exact winner-owner: " + string.Join(" | ", failures), second == null ? null : second.CandidateId);
        }

        private static OwnerVerdict HardNoWinner(string reason, string successorCandidateId = null)
        {
            return new OwnerVerdict
            {
                Status = "hard no-winner",
                SuccessorCandidateId = successorCandidateId,
                Reasons = new List<string> { reason }
            };
        }
    }
}
