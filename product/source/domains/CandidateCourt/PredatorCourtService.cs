using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.CandidateCourt
{
    public sealed class PredatorCourtService
    {
        // Regime-family fit matrix: regime -> family -> fit score [0..1]
        private static readonly Dictionary<string, Dictionary<string, double>> RegimeFamilyFit =
            new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
            {
                { "trend", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "breakout", 0.92 }, { "momentum", 0.88 }, { "trend-continuation", 0.86 },
                        { "volatility-expansion", 0.78 }, { "carry", 0.70 }, { "spread-normalization", 0.64 },
                        { "micro-structure", 0.62 }, { "liquidity-sweep", 0.58 }, { "mean-reversion", 0.38 },
                        { "range-compression", 0.36 }, { "reversal", 0.34 }
                    }
                },
                { "range", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "mean-reversion", 0.90 }, { "range-compression", 0.86 }, { "spread-normalization", 0.82 },
                        { "micro-structure", 0.80 }, { "carry", 0.68 }, { "reversal", 0.62 },
                        { "breakout", 0.40 }, { "momentum", 0.35 }, { "volatility-expansion", 0.34 },
                        { "trend-continuation", 0.32 }, { "liquidity-sweep", 0.54 }
                    }
                },
                { "shock", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "micro-structure", 0.82 }, { "liquidity-sweep", 0.80 }, { "volatility-expansion", 0.78 },
                        { "momentum", 0.75 }, { "breakout", 0.65 }, { "reversal", 0.52 },
                        { "spread-normalization", 0.46 }, { "mean-reversion", 0.30 }, { "carry", 0.20 },
                        { "range-compression", 0.18 }, { "trend-continuation", 0.58 }
                    }
                },
                { "reversal", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "reversal", 0.92 }, { "mean-reversion", 0.88 }, { "liquidity-sweep", 0.76 },
                        { "micro-structure", 0.72 }, { "spread-normalization", 0.66 }, { "breakout", 0.55 },
                        { "range-compression", 0.52 }, { "momentum", 0.42 }, { "carry", 0.38 },
                        { "volatility-expansion", 0.44 }, { "trend-continuation", 0.40 }
                    }
                }
            };

        // Motif-session fit matrix: motif -> session -> fit score [0..1]
        private static readonly Dictionary<string, Dictionary<string, double>> MotifSessionFit =
            new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
            {
                { "breakout-continuation", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    { { "us", 0.90 }, { "europe", 0.75 }, { "asia", 0.58 } }
                },
                { "reversion-reclaim", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    { { "asia", 0.88 }, { "europe", 0.70 }, { "us", 0.60 } }
                },
                { "carry-trend", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    { { "europe", 0.80 }, { "us", 0.72 }, { "asia", 0.62 } }
                },
                { "liquidity-sweep", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    { { "us", 0.88 }, { "europe", 0.78 }, { "asia", 0.55 } }
                },
                { "momentum-cascade", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    { { "us", 0.85 }, { "europe", 0.80 }, { "asia", 0.58 } }
                }
            };

        // Volatility-family fit matrix: volatility -> family -> fit score [0..1]
        private static readonly Dictionary<string, Dictionary<string, double>> VolatilityFamilyFit =
            new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
            {
                { "compressed", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    { { "range-compression", 0.92 }, { "mean-reversion", 0.88 }, { "spread-normalization", 0.84 },
                      { "carry", 0.78 }, { "micro-structure", 0.72 }, { "liquidity-sweep", 0.55 },
                      { "breakout", 0.42 }, { "momentum", 0.35 }, { "trend-continuation", 0.34 },
                      { "volatility-expansion", 0.32 }, { "reversal", 0.50 } }
                },
                { "expanding", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    { { "breakout", 0.90 }, { "momentum", 0.85 }, { "volatility-expansion", 0.84 },
                      { "trend-continuation", 0.80 }, { "liquidity-sweep", 0.72 }, { "micro-structure", 0.68 },
                      { "spread-normalization", 0.58 }, { "reversal", 0.54 }, { "mean-reversion", 0.48 },
                      { "carry", 0.40 }, { "range-compression", 0.36 } }
                },
                { "dislocated", new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    { { "liquidity-sweep", 0.84 }, { "micro-structure", 0.80 }, { "volatility-expansion", 0.76 },
                      { "momentum", 0.72 }, { "reversal", 0.62 }, { "breakout", 0.60 },
                      { "spread-normalization", 0.48 }, { "mean-reversion", 0.35 }, { "range-compression", 0.24 },
                      { "carry", 0.20 }, { "trend-continuation", 0.58 } }
                }
            };

        public List<BranchCandidate> Score(IList<BranchCandidate> candidates)
        {
            var scored = new List<BranchCandidate>();
            var symbolUsage = BuildUsage(candidates, c => c.Symbol);
            var familyUsage = BuildUsage(candidates, c => c.Family);
            var regimeUsage = BuildUsage(candidates, c => c.Regime);
            var sessionUsage = BuildUsage(candidates, c => c.Session);
            var holdingUsage = BuildUsage(candidates, c => c.HoldingBehavior);
            var motifUsage = BuildUsage(candidates, c => c.StructuralMotif);

            foreach (var candidate in candidates)
            {
                var rfFit = LookupFit(RegimeFamilyFit, candidate.Regime, candidate.Family);
                var msFit = LookupFit(MotifSessionFit, candidate.StructuralMotif, candidate.Session);
                var vfFit = LookupFit(VolatilityFamilyFit, candidate.VolatilityState, candidate.Family);

                var breadth = Math.Round((
                    Uniqueness(symbolUsage, candidate.Symbol) +
                    Uniqueness(familyUsage, candidate.Family) +
                    Uniqueness(regimeUsage, candidate.Regime) +
                    Uniqueness(sessionUsage, candidate.Session) +
                    Uniqueness(holdingUsage, candidate.HoldingBehavior) +
                    Uniqueness(motifUsage, candidate.StructuralMotif)) / 6.0, 4);

                var diversificationUtility = Math.Round((
                    Uniqueness(symbolUsage, candidate.Symbol) +
                    Uniqueness(familyUsage, candidate.Family) +
                    Uniqueness(motifUsage, candidate.StructuralMotif)) / 3.0, 4);

                var concentrationPenalty = Math.Round((
                    Penalty(symbolUsage, candidate.Symbol) +
                    Penalty(familyUsage, candidate.Family)) / 2.0, 4);

                var expectancy = Math.Round(
                    0.04 + rfFit * 0.05 + msFit * 0.03 + vfFit * 0.02 + candidate.Novelty * 0.02,
                    4);

                var fitConsistency = Math.Round((rfFit + msFit + vfFit) / 3.0, 4);
                var confidence = Math.Round(
                    0.45 + breadth * 0.20 + fitConsistency * 0.20 + diversificationUtility * 0.10,
                    4);

                var holdingRisk = string.Equals(candidate.HoldingBehavior, "scalp", StringComparison.OrdinalIgnoreCase) ? 0.08 :
                                  string.Equals(candidate.HoldingBehavior, "swing", StringComparison.OrdinalIgnoreCase) ? 0.18 : 0.12;
                var fragility = Math.Round(
                    0.10 + concentrationPenalty * 0.30 + (1.0 - rfFit) * 0.15 + (1.0 - vfFit) * 0.10 + holdingRisk,
                    4);

                var dislocationPenalty = string.Equals(candidate.VolatilityState, "dislocated", StringComparison.OrdinalIgnoreCase) ? 0.08 : 0.0;
                var realism = Math.Round(0.40 + msFit * 0.25 + breadth * 0.15 - dislocationPenalty, 4);
                realism = Math.Max(0.30, Math.Min(1.0, realism));

                var fullyLoadedExpectancy = Math.Round(expectancy - 0.04, 4);
                var normalizedExpectancy = expectancy >= 0.12 ? 1.0 : expectancy / 0.12;
                var capitalRelevance = Math.Round(
                    (normalizedExpectancy + confidence + realism + breadth + diversificationUtility + (1.0 - fragility)) / 6.0, 4);

                var alive = expectancy >= 0.060 &&
                    confidence >= 0.55 &&
                    fragility <= 0.52 &&
                    realism >= 0.50 &&
                    breadth >= 0.48 &&
                    capitalRelevance >= 0.55 &&
                    concentrationPenalty <= 0.45;

                var expectedExitReason = rfFit >= 0.75 ? "DYNAMIC_EXIT_SIGNAL" : "HOLD_TIME_ELAPSED";
                var expectedContext = string.Format("regime={0} family={1} motif={2} session={3} vol={4}",
                    candidate.Regime, candidate.Family, candidate.StructuralMotif, candidate.Session, candidate.VolatilityState);
                var failureModes = BuildFailureModes(rfFit, msFit, vfFit, fragility, concentrationPenalty);
                var whyExists = string.Format("{0}/{1} fit={2:F2} in {3} session",
                    candidate.Family, candidate.Regime, rfFit, candidate.Session);
                var whyShouldWin = rfFit >= 0.75 && msFit >= 0.70
                    ? "Strong structural fit - regime/family/motif alignment high"
                    : "Moderate fit - dependent on volatility cooperation";
                var gapOwner = rfFit < 0.50 ? "EXPECTATION_REGIME_BLIND"
                    : msFit < 0.50 ? "EXPECTATION_CONTEXT_BLIND"
                    : vfFit < 0.50 ? "EXPECTATION_FAMILY_BLIND"
                    : "NONE";

                candidate.RegimeFamilyFitScore = rfFit;
                candidate.MotifSessionFitScore = msFit;
                candidate.VolatilityFamilyFitScore = vfFit;
                candidate.Expectancy = expectancy;
                candidate.Confidence = confidence;
                candidate.Fragility = fragility;
                candidate.ExecutionRealism = realism;
                candidate.BreadthScore = breadth;
                candidate.CapitalRelevance = capitalRelevance;
                candidate.DiversificationUtility = diversificationUtility;
                candidate.ConcentrationPenalty = concentrationPenalty;
                candidate.ExpectedFullyLoadedExpectancy = fullyLoadedExpectancy;
                candidate.ExpectedExitReason = expectedExitReason;
                candidate.ExpectedContext = expectedContext;
                candidate.ExpectedFailureModes = failureModes;
                candidate.ExpectedWhyThisTradeExists = whyExists;
                candidate.ExpectedWhyThisShouldWin = whyShouldWin;
                candidate.ExpectancyGapOwner = gapOwner;
                candidate.Alive = alive;
                candidate.KillReason = alive ? string.Empty : KillReason(expectancy, confidence, fragility, realism, breadth, capitalRelevance, concentrationPenalty);
                candidate.Tier = alive ? "predator-pass" : "predator-fail";
                candidate.CompositeScore = Math.Round(
                    expectancy + confidence + realism + candidate.Novelty + breadth
                    + capitalRelevance + diversificationUtility - fragility - concentrationPenalty, 4);

                // Entry quality fields — Phase 1 Entry Architecture
                const double impliedCostProxy = 0.034;
                var entryMoveToCostRatio = Math.Round(expectancy / impliedCostProxy, 4);
                var entryQualityScore = Math.Round((rfFit + msFit + vfFit + (1.0 - fragility)) / 4.0, 4);
                var entryShouldTradeNow = alive && rfFit >= 0.55 && vfFit >= 0.50 && entryMoveToCostRatio >= 1.5;
                var entryOwnerIfRejected = !alive ? candidate.KillReason
                    : rfFit < 0.55 ? "ENTRY_REGIME_FIT_WEAK: rfFit=" + rfFit.ToString("F2")
                    : vfFit < 0.50 ? "ENTRY_VOL_FIT_WEAK: vfFit=" + vfFit.ToString("F2")
                    : entryMoveToCostRatio < 1.5 ? "ENTRY_MOVE_TO_COST_INSUFFICIENT: ratio=" + entryMoveToCostRatio.ToString("F2")
                    : string.Empty;
                candidate.EntryMoveToCostRatio = entryMoveToCostRatio;
                candidate.EntryQualityScore = entryQualityScore;
                candidate.EntryShouldTradeNow = entryShouldTradeNow;
                candidate.EntryExactOwnerIfRejected = entryOwnerIfRejected;

                // Entry completion fields — completing 17-field entry law
                candidate.EntrySignalStrength = Math.Round((rfFit + msFit + vfFit) / 3.0, 4);
                // Invalidation distance: how far price can move against entry before thesis is dead
                // Proxy: 50% of expected gross move in % terms (expectancy in USDT / ~50 USDT position * 100)
                candidate.EntryInvalidationDistancePct = Math.Max(0.10, Math.Round(expectancy * 2.0, 4));
                // Expected capture ratio: how much of the target move is realistically captured
                candidate.EntryExpectedCaptureRatio = Math.Round(Math.Min(1.0, Math.Max(0.0, (entryQualityScore + (1.0 - fragility)) / 2.0)), 4);
                // Expected hold time budget from holding behavior
                candidate.EntryExpectedHoldTimeSec = candidate.HoldingBehavior == "scalp" ? 120.0
                    : candidate.HoldingBehavior == "swing" ? 480.0
                    : 900.0;

                scored.Add(candidate);
            }

            // Post-loop: compute EntryAlternativeDeltaVsNextBest (gap to next-best CompositeScore)
            var sortedScores = scored.Select(c => c.CompositeScore).OrderByDescending(s => s).ToList();
            foreach (var c in scored)
            {
                var nextBest = sortedScores.FirstOrDefault(s => s < c.CompositeScore);
                c.EntryAlternativeDeltaVsNextBest = Math.Round(c.CompositeScore - nextBest, 4);
            }

            return scored;
        }

        private static double LookupFit(Dictionary<string, Dictionary<string, double>> matrix, string key1, string key2)
        {
            Dictionary<string, double> inner;
            double value;
            if (matrix.TryGetValue(key1 ?? string.Empty, out inner) &&
                inner.TryGetValue(key2 ?? string.Empty, out value))
            {
                return value;
            }
            return 0.55;
        }

        private static string BuildFailureModes(double rfFit, double msFit, double vfFit, double fragility, double concentrationPenalty)
        {
            var modes = new List<string>();
            if (rfFit < 0.50) modes.Add("regime-family-mismatch");
            if (msFit < 0.50) modes.Add("motif-session-mismatch");
            if (vfFit < 0.40) modes.Add("volatility-family-mismatch");
            if (fragility > 0.45) modes.Add("high-fragility");
            if (concentrationPenalty > 0.35) modes.Add("concentration-risk");
            return modes.Count == 0 ? "none-identified" : string.Join(", ", modes);
        }

        private static string KillReason(double expectancy, double confidence, double fragility, double realism, double breadth, double capitalRelevance, double concentrationPenalty)
        {
            if (expectancy < 0.060) return "fast-kill expectancy";
            if (confidence < 0.55) return "fast-kill confidence";
            if (fragility > 0.52) return "fast-kill fragility";
            if (breadth < 0.48) return "fast-kill local-maxima breadth";
            if (capitalRelevance < 0.55) return "fast-kill capital irrelevance";
            if (concentrationPenalty > 0.45) return "fast-kill concentration comfort";
            return realism < 0.50 ? "fast-kill execution-realism" : "fast-kill no-zombie law";
        }

        private static Dictionary<string, int> BuildUsage(IList<BranchCandidate> candidates, Func<BranchCandidate, string> selector)
        {
            return candidates
                .GroupBy(selector, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key ?? string.Empty, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        }

        private static double Uniqueness(Dictionary<string, int> usage, string key)
        {
            var count = GetCount(usage, key);
            if (count <= 1) return 1.0;
            if (count == 2) return 0.88;
            if (count == 3) return 0.72;
            return 0.50;
        }

        private static double Penalty(Dictionary<string, int> usage, string key)
        {
            var count = GetCount(usage, key);
            if (count <= 1) return 0.05;
            if (count == 2) return 0.15;
            if (count == 3) return 0.25;
            return 0.40;
        }

        private static int GetCount(Dictionary<string, int> usage, string key)
        {
            var normalized = key ?? string.Empty;
            return usage.ContainsKey(normalized) ? usage[normalized] : 0;
        }
    }
}
