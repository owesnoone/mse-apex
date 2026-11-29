using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.EdgeDiscovery
{
    /// <summary>
    /// Compares ex-ante entry expectations to actual trade outcomes.
    /// Classifies each gap by type (COST_BLIND, CONTEXT_BLIND, HOLD_BLIND, EXIT_BLIND, etc.)
    /// and identifies the primary owner of each divergence.
    /// Written at trade close, never at entry.
    /// </summary>
    public sealed class ExpectationVsRealityService
    {
        private const double CostBurden = 0.04; // round-trip cost proxy

        public ExpectationRealityGap Analyze(
            ExpectationEntryRecord entry,
            double actualGrossPnl,
            double actualNetPnl,
            string actualExitReason)
        {
            if (entry == null)
            {
                return null;
            }

            var actualFullyLoadedPnl = actualNetPnl - CostBurden;
            var gapNet = Math.Round(actualNetPnl - entry.ExpectedNetPnl, 4);
            var actualCapture = entry.ExpectedGrossPnl == 0
                ? 0
                : Math.Round(actualGrossPnl / entry.ExpectedGrossPnl, 4);

            // Classify the gap type
            var classification = ClassifyGap(entry, actualNetPnl, actualExitReason, gapNet);

            // Map to primary owner
            var primaryOwner = MapPrimaryOwner(classification, entry, actualExitReason);

            // Determine secondary owner
            var secondaryOwner = MapSecondaryOwner(classification, entry);

            // Feedback action
            var feedbackAction = BuildFeedbackAction(classification, primaryOwner, entry);

            return new ExpectationRealityGap
            {
                CandidateId = entry.CandidateId,
                Symbol = entry.Symbol,
                ExpectedNetPnl = entry.ExpectedNetPnl,
                ActualNetPnl = actualNetPnl,
                GapNetPnl = gapNet,
                ExpectedCaptureRatio = entry.ExpectedCaptureRatio,
                ActualCaptureRatio = actualCapture,
                ExpectedExitReason = entry.ExpectedExitReason,
                ActualExitReason = actualExitReason ?? string.Empty,
                PrimaryGapOwner = primaryOwner,
                SecondaryGapOwner = secondaryOwner,
                GapClassification = classification,
                FeedbackAction = feedbackAction
            };
        }

        public IList<ExpectationRealityGap> AnalyzeBatch(
            IList<ExpectationEntryRecord> entries,
            IDictionary<string, double[]> actualsByKey)
        {
            var gaps = new List<ExpectationRealityGap>();
            foreach (var entry in entries)
            {
                double[] actuals;
                if (actualsByKey.TryGetValue(entry.CandidateId, out actuals) && actuals.Length >= 2)
                {
                    var exitReason = actuals.Length >= 3 ? string.Empty : string.Empty;
                    var gap = Analyze(entry, actuals[0], actuals[1], exitReason);
                    if (gap != null) gaps.Add(gap);
                }
            }
            return gaps;
        }

        private static string ClassifyGap(
            ExpectationEntryRecord entry, double actualNet, string actualExit, double gapNet)
        {
            if (Math.Abs(gapNet) <= 0.01) return "EXPECTATION_ACCURATE";

            // Cost blindness: expected positive but actual net negative primarily due to costs
            if (entry.ExpectedNetPnl > 0 && actualNet < 0 && actualNet > -0.06)
            {
                return "EXPECTATION_COST_BLIND";
            }

            // Exit blindness: expected DES signal but got hold-time elapsed
            var exitStr = actualExit ?? string.Empty;
            if (string.Equals(entry.ExpectedExitReason, "DYNAMIC_EXIT_SIGNAL", StringComparison.OrdinalIgnoreCase) &&
                exitStr.IndexOf("HOLD_TIME", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "EXPECTATION_EXIT_BLIND";
            }

            // Hold blindness: actual loss much larger than expected — held too long
            if (actualNet < entry.ExpectedNetPnl - 0.15)
            {
                return "EXPECTATION_HOLD_BLIND";
            }

            // Context blindness: expected positive net but actual deeply negative
            if (entry.ExpectedNetPnl > 0 && actualNet < -0.10)
            {
                return "EXPECTATION_CONTEXT_BLIND";
            }

            // Too optimistic (smaller loss than expected = pessimistic, larger = optimistic gap)
            if (gapNet < -0.05) return "EXPECTATION_TOO_OPTIMISTIC";
            if (gapNet > 0.05) return "EXPECTATION_TOO_PESSIMISTIC";

            return "EXPECTATION_TOO_OPTIMISTIC";
        }

        private static string MapPrimaryOwner(string classification, ExpectationEntryRecord entry, string actualExit)
        {
            switch (classification)
            {
                case "EXPECTATION_COST_BLIND": return "EXPECTATION_COST_BLIND";
                case "EXPECTATION_EXIT_BLIND": return "EXPECTATION_EXIT_BLIND";
                case "EXPECTATION_HOLD_BLIND": return "EXPECTATION_HOLD_BLIND";
                case "EXPECTATION_CONTEXT_BLIND": return "EXPECTATION_CONTEXT_BLIND";
                case "EXPECTATION_ACCURATE": return "NONE";
                default:
                    // Determine from entry context
                    if (!string.IsNullOrEmpty(entry.ExpectedFailureModes) &&
                        entry.ExpectedFailureModes.Contains("regime-family-mismatch"))
                        return "EXPECTATION_REGIME_BLIND";
                    if (!string.IsNullOrEmpty(entry.ExpectedFailureModes) &&
                        entry.ExpectedFailureModes.Contains("motif-session-mismatch"))
                        return "EXPECTATION_CONTEXT_BLIND";
                    return "EXPECTATION_FAMILY_BLIND";
            }
        }

        private static string MapSecondaryOwner(string classification, ExpectationEntryRecord entry)
        {
            if (classification == "EXPECTATION_ACCURATE" || classification == "NONE") return "NONE";
            if (!string.IsNullOrEmpty(entry.ExpectedFailureModes) &&
                entry.ExpectedFailureModes.Contains("volatility-family-mismatch"))
                return "EXPECTATION_FAMILY_BLIND";
            if (!string.IsNullOrEmpty(entry.ExpectedFailureModes) &&
                entry.ExpectedFailureModes.Contains("high-fragility"))
                return "EXPECTATION_EXECUTION_BLIND";
            return "NONE";
        }

        private static string BuildFeedbackAction(string classification, string primaryOwner, ExpectationEntryRecord entry)
        {
            switch (primaryOwner)
            {
                case "EXPECTATION_COST_BLIND":
                    return string.Format("SUPPRESS family={0} in cost-fragile regime={1}", entry.Family, entry.Regime);
                case "EXPECTATION_EXIT_BLIND":
                    return string.Format("RESTRICT family={0} motif={1} — exit signal unreliable in this context", entry.Family, entry.Motif);
                case "EXPECTATION_HOLD_BLIND":
                    return string.Format("KILL family={0} in regime={1} — hold-blind loss pattern", entry.Family, entry.Regime);
                case "EXPECTATION_CONTEXT_BLIND":
                    return string.Format("SUPPRESS family={0} session={1} — context-blind deep loss", entry.Family, entry.Session);
                case "EXPECTATION_REGIME_BLIND":
                    return string.Format("DEMOTE regime-fit score for family={0} regime={1}", entry.Family, entry.Regime);
                default:
                    return string.Format("MONITOR family={0} motif={1} — gap={2}", entry.Family, entry.Motif, classification);
            }
        }
    }
}
