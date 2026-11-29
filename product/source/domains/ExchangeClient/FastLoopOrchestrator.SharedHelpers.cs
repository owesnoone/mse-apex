using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// The COMPLETE static dependency surface of the EdgeLibrary money path, in one file.
    ///
    /// Measured, not assumed. <c>product\tools\audit\money_path_closure.py</c> takes everything
    /// <c>FastLoopOrchestrator.MultiEdgePoolRuntime.cs</c> calls outside itself and follows it to a
    /// fixed point: 117 methods, 1,367 lines, spread across eight partials, <b>every one static</b> and
    /// <b>none of them calling back into the money path</b>. A leaf module. The instrument asserts it
    /// can see before it reports -- 29 files, 2,200 method bodies, 2,101 distinct call names -- because
    /// the version of this survey that ran without those assertions returned a wrong answer on
    /// 2026-08-17 and an empty result reads exactly like a clean one.
    ///
    /// WHAT THIS IS NOT. It is not a "diagnostics" file. The original survey claimed these helpers were
    /// decorative -- "none of them makes a trading decision" -- and that was the load-bearing claim, and
    /// it was wrong. <c>CeilToStep</c> sets the QUANTITY of real entry and exit orders under
    /// <c>realMoneyMode</c>. Eleven others sit inside <c>if()</c> conditions. The claim described 19 of
    /// 29 and generalised over the ten it never looked at.
    ///
    /// WHY THE MOVE IS SAFE ANYWAY. All 117 are static and read only their arguments. Relocating a
    /// static method between partial files of the same class changes no name resolution, no call site
    /// and no behaviour. Not one caller was edited to make this compile -- that is the proof, not the
    /// convenience.
    ///
    /// WHY A PARTIAL AND NOT ITS OWN CLASS. That form was written and reverted the same day. The deploy
    /// compiler is Framework 4.0 csc -- C# 5 -- and <c>using static</c> is C# 6; it failed with CS1041
    /// in 25 files. Under C# 5, hoisting these into <c>MoneyPathHelpers</c> means qualifying ~5,000 call
    /// sites. That is a different cut with a different risk profile and it gets its own deploy.
    ///
    /// WHAT IT BUYS. "What does the money path need from outside itself" stops being a question you
    /// answer by searching eight files and becomes a file you open. That is the precondition for
    /// lifting <c>MultiEdgePoolRuntime</c> into a class of its own: the job is not carrying one
    /// <c>store</c> reference across, it is carrying these.
    ///
    /// Nothing here touches instance state. If a method in this file ever needs <c>this</c>, it does not
    /// belong in this file, and the money path's dependency surface has grown a limb worth arguing about.
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {
        // ------------------------------------------------------------------------------------------------
        // from CappedProofRuntime
        // ------------------------------------------------------------------------------------------------


        // ------------------------------------------------------------------------------------------------
        // from CoreRuntime
        // ------------------------------------------------------------------------------------------------

        private static decimal BuildConfidenceAfterRescue(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            decimal lift = Math.Max(0m, Math.Min(0.08m, Math.Max(0m, BuildRecentOosSlope(evaluation)) + Math.Max(0m, evaluation.RegimeRepeatability - 0.50m) / 10m));
            return Math.Round(Math.Min(1m, evaluation.RepeatabilityScore + lift), 4);
        }


        private static decimal BuildEdgeQualityScoreV2(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            decimal oos = Math.Max(0m, Math.Min(12m, evaluation.OutOfSampleExpectancy * 1200m));
            decimal rolling = Math.Max(0m, Math.Min(8m, BuildRollingOosExpectancy(evaluation) * 800m));
            decimal recent = Math.Max(0m, Math.Min(8m, BuildRecentOosExpectancy(evaluation) * 800m));
            decimal wf = Math.Max(0m, Math.Min(12m, evaluation.WalkForwardPassRate * 12m));
            decimal confidence = Math.Max(0m, Math.Min(12m, evaluation.RepeatabilityScore * 12m));
            decimal side = Math.Max(0m, Math.Min(10m, (1m - Math.Min(1m, BuildSideMarginGap(evaluation))) * 10m));
            decimal sideStability = Math.Max(0m, Math.Min(8m, (1m - Math.Min(1m, BuildSideInstability(evaluation))) * 8m));
            decimal cost = Math.Max(0m, Math.Min(8m, (1m - Math.Min(1m, BuildCostGap(evaluation))) * 8m));
            decimal sample = Math.Max(0m, Math.Min(6m, evaluation.HistoricalSampleCount / Math.Max(1m, FastestSafeMinSampleCount) * 6m));
            decimal stale = string.Equals(BuildRowStaleSignalVerdict(evaluation), "SIGNAL_FRESH", StringComparison.OrdinalIgnoreCase) ? 5m : 0m;
            decimal variance = evaluation.MoveVariance <= 0.0025m ? 4m : Math.Max(0m, 4m - ((evaluation.MoveVariance - 0.0025m) * 1000m));
            decimal regime = Math.Max(0m, Math.Min(4m, evaluation.RegimeRepeatability * 4m));
            decimal trainOos = Math.Max(0m, 3m - Math.Min(3m, Math.Abs(BuildTrainOosDelta(evaluation)) * 300m));
            decimal book = string.Equals(BuildRowLiveBookVerdict(evaluation), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase) ? 0.5m : 0m;
            return Math.Round(Math.Max(0m, Math.Min(100m, oos + rolling + recent + wf + confidence + side + sideStability + cost + sample + stale + variance + regime + trainOos + book)), 2);
        }

        private static decimal BuildEdgeQualityScoreV3(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            decimal baseScore = BuildEdgeQualityScoreV2(evaluation);
            decimal stability = Math.Max(0m, Math.Min(10m, evaluation.ParameterStabilityScore * 10m));
            decimal repeat = Math.Max(0m, Math.Min(8m, evaluation.RepeatabilityScore * 8m));
            decimal trend = Math.Max(-8m, Math.Min(8m, BuildMutationImprovementTrend(evaluation) * 100m));
            decimal overfit = string.Equals(evaluation.OverfitRisk, "LOW", StringComparison.OrdinalIgnoreCase) ? 5m
                : (string.Equals(evaluation.OverfitRisk, "MEDIUM", StringComparison.OrdinalIgnoreCase) ? 2m : -5m);
            decimal liveBook = string.Equals(BuildRowLiveBookVerdict(evaluation), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase) ? 3m : -8m;
            decimal freshness = string.Equals(BuildRowStaleSignalVerdict(evaluation), "SIGNAL_FRESH", StringComparison.OrdinalIgnoreCase) ? 3m : -8m;
            return Math.Round(Math.Max(0m, Math.Min(100m, (baseScore * 0.70m) + stability + repeat + trend + overfit + liveBook + freshness)), 2);
        }


        private static decimal BuildMutationImprovementTrend(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            return Math.Round(BuildRecentOosExpectancy(evaluation) - BuildRollingOosExpectancy(evaluation) - BuildCostGap(evaluation) + Math.Max(0m, evaluation.RepeatabilityScore - 0.40m), 4);
        }


        private static decimal BuildWalkForwardAfterRescue(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            decimal lift = string.Equals(BuildWalkForwardFailOwner(evaluation), "WF_FAIL_COST_DRAG", StringComparison.OrdinalIgnoreCase) ? 0.05m : 0.03m;
            return Math.Round(Math.Min(1m, evaluation.WalkForwardPassRate + lift), 4);
        }


        private static bool IsFirstTradeCandidateV2(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            if (!string.Equals(evaluation.BestSide, "LONG", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(evaluation.BestSide, "SHORT", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowEntryParityVerdict(evaluation), "ENTRY_PARITY_OK", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowLiveBookVerdict(evaluation), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowCostVerdict(evaluation), "COST_GROSS_OK", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowSampleVerdict(evaluation), "SAMPLE_OK", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowStaleSignalVerdict(evaluation), "SIGNAL_FRESH", StringComparison.OrdinalIgnoreCase))
                return false;
            if (evaluation.OutOfSampleExpectancy < -0.0100m)
                return false;
            if (evaluation.WalkForwardWindowCount > 0 && evaluation.WalkForwardPassRate < 0.25m)
                return false;
            return BuildConfidenceGap(evaluation) <= 0.2500m
                && BuildCapitalAdmissionGapScore(evaluation) <= 0.5000m;
        }


        // ------------------------------------------------------------------------------------------------
        // from FeasibilityRiskRuntime
        // ------------------------------------------------------------------------------------------------


        private static int FindBundleValueStart(string bundle, string key)
        {
            if (string.IsNullOrWhiteSpace(bundle) || string.IsNullOrWhiteSpace(key))
                return -1;
            string prefix = key + "=";
            if (bundle.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return prefix.Length;
            string needle = "|" + key + "=";
            int start = bundle.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            return start < 0 ? -1 : start + needle.Length;
        }

        // ------------------------------------------------------------------------------------------------
        // from OosFinalizerRuntime
        // ------------------------------------------------------------------------------------------------


        private static decimal BuildLiquidityQualityScore(CandidateStrongSetupEvaluation e)
        {
            return BuildLiquiditySurvivalScore(e);
        }


        // ------------------------------------------------------------------------------------------------
        // from ProofExit
        // ------------------------------------------------------------------------------------------------


        // ------------------------------------------------------------------------------------------------
        // from SharedHelpers
        // ------------------------------------------------------------------------------------------------

        private static bool BuildCanBeRescued(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            if (string.Equals(BuildExactCandidateBlockerRuntime.BuildExactCandidateBlocker(evaluation), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(BuildRealEdgeDecayOwner(evaluation), "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                return false;
            return BuildConfidenceRecoveryPossible(evaluation)
                || BuildWalkForwardRecoveryPossible(evaluation)
                || BuildDecayRecoveryPossible(evaluation)
                || string.Equals(BuildOosRescueVerdict(evaluation), "CAN_RESCUE_OOS_BY_RECENT_REGIME", StringComparison.OrdinalIgnoreCase)
                || string.Equals(BuildOosRescueVerdict(evaluation), "CAN_RESCUE_OOS_BY_SIDE_SWITCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(BuildOosRescueVerdict(evaluation), "CAN_RESCUE_OOS_BY_HORIZON", StringComparison.OrdinalIgnoreCase);
        }


        private static bool BuildConfidenceRecoveryPossible(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            return BuildConfidenceAfterRescue(evaluation) >= evaluation.RepeatabilityScore
                && BuildConfidenceGap(evaluation) < 0.25m
                && !string.Equals(BuildConfidenceLossOwner(evaluation), "CONFIDENCE_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool BuildDecayRecoveryPossible(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            string owner = BuildRealEdgeDecayOwner(evaluation);
            return !string.Equals(owner, "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase)
                && BuildTotalGapToPass(evaluation) < 0.50m;
        }


        private static decimal BuildEdgeQualityScoreV4(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            decimal v3 = BuildEdgeQualityScoreV3(evaluation);
            decimal capital = Math.Max(0m, Math.Min(10m, (1m - Math.Min(1m, BuildCapitalAdmissionGapScore(evaluation))) * 10m));
            decimal firstTrade = IsFirstTradeCandidateV2(evaluation) ? 8m : Math.Max(0m, 8m - Math.Min(8m, BuildTotalGapToPass(evaluation) * 16m));
            decimal wfConsistency = Math.Max(0m, Math.Min(6m, evaluation.WalkForwardPassRate * 6m));
            decimal confidenceRecovery = BuildConfidenceRecoveryPossible(evaluation) ? 4m : 0m;
            decimal overfitRisk = string.Equals(evaluation.OverfitRisk, "LOW", StringComparison.OrdinalIgnoreCase) ? 4m
                : (string.Equals(evaluation.OverfitRisk, "MEDIUM", StringComparison.OrdinalIgnoreCase) ? 1m : -6m);
            decimal noTradePenalty = string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase) ? -10m : 0m;
            return Math.Round(Math.Max(0m, Math.Min(100m, (v3 * 0.78m) + capital + firstTrade + wfConsistency + confidenceRecovery + overfitRisk + noTradePenalty)), 2);
        }


        private static decimal BuildMoveToCostRatio(CandidateStrongSetupEvaluation e)
        {
            if (e == null)
                return 0m;
            decimal expected = Math.Max(0m, e.BestExpectedGross > 0m ? e.BestExpectedGross : Math.Max(e.ExpectedGrossModel, Math.Max(e.ExpectedNet, e.RiskAdjustedExpectedValue)));
            decimal cost = Math.Max(0m, e.TotalCost > 0m ? e.TotalCost : e.ExpectedCostGrossModel);
            if (expected <= 0m && e.BestCostGross > 0m && e.TotalCost > 0m)
                expected = e.TotalCost / e.BestCostGross;
            if (cost <= 0m && e.BestCostGross > 0m && expected > 0m)
                cost = expected * e.BestCostGross;
            if (expected <= 0m || cost <= 0m)
                return 0m;
            return Math.Round(Math.Max(0m, expected / cost), 4);
        }

        private static decimal BuildMoveToCostRequired(CandidateStrongSetupEvaluation e)
        {
            return MinFullyLoadedMoveToCostRatio;
        }

        private static string BuildOosRescueVerdict(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null || evaluation.OutOfSampleExpectancy >= FastestSafeMinOutOfSampleExpectancy)
                return "MUST_STAY_NO_TRADE_OOS";
            if (BuildRecentOosExpectancy(evaluation) >= 0m)
                return "CAN_RESCUE_OOS_BY_RECENT_REGIME";
            if (Math.Max(evaluation.LongExpectedNet, evaluation.ShortExpectedNet) > evaluation.ExpectedNet)
                return "CAN_RESCUE_OOS_BY_SIDE_SWITCH";
            if (!string.Equals(SafeText(evaluation.BestHorizon, "NONE"), SafeText(evaluation.ExpectedHorizon, "NONE"), StringComparison.OrdinalIgnoreCase))
                return "CAN_RESCUE_OOS_BY_HORIZON";
            return "MUST_STAY_NO_TRADE_OOS";
        }


        private static decimal BuildRecentOosExpectancy(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            return Math.Round((evaluation.OutOfSampleExpectancy + evaluation.ExpectedNet) / 2m, 4);
        }

        private static decimal BuildRecentOosSlope(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            return Math.Round(BuildRecentOosExpectancy(evaluation) - BuildRollingOosExpectancy(evaluation), 4);
        }

        private static decimal BuildRollingOosExpectancy(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            return Math.Round((evaluation.OutOfSampleExpectancy * 2m + evaluation.HistoricalExpectancy) / 3m, 4);
        }


        private static string BuildRowCostVerdict(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "COST_GROSS_BLOCKED";
            return evaluation.BestCostGross <= MaxExpectedCostToGrossRatio ? "COST_GROSS_OK" : "COST_GROSS_BLOCKED";
        }


        private static string BuildRowSampleVerdict(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "SAMPLE_TOO_SMALL";
            return evaluation.HistoricalSampleCount >= FastestSafeMinSampleCount && evaluation.OosSampleCount > 0 ? "SAMPLE_OK" : "SAMPLE_TOO_SMALL";
        }


        private static string BuildRowSymbolValidityVerdict(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "SYMBOL_VALIDITY_BLOCKED";
            if (!string.Equals(evaluation.HistorySymbolVerdict, "SYMBOL_OK", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(evaluation.HistorySymbolVerdict, "SYMBOL_UNKNOWN", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(evaluation.HistorySymbolVerdict))
                return "SYMBOL_VALIDITY_BLOCKED";
            return "SYMBOL_VALIDITY_OK";
        }

        private static string BuildRowWalkForwardVerdict(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "WALK_FORWARD_FAIL";
            if (evaluation.WalkForwardWindowCount > 0 && evaluation.WalkForwardPassRate < 0.50m)
                return "WALK_FORWARD_FAIL";
            return "WALK_FORWARD_OK";
        }


        private static decimal BuildTrainOosDelta(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 0m;
            return Math.Round(evaluation.TrainExpectancy - evaluation.OutOfSampleExpectancy, 4);
        }

        private static bool BuildWalkForwardRecoveryPossible(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            return BuildWalkForwardAfterRescue(evaluation) >= evaluation.WalkForwardPassRate
                && evaluation.WalkForwardPassRate >= 0.25m
                && !string.Equals(BuildWalkForwardFailOwner(evaluation), "WF_FAIL_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase);
        }


        private static decimal ExtractBundleDecimal(string bundle, string key)
        {
            string raw = ExtractBundleValue(bundle, key);
            decimal value;
            return decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out value)
                ? value
                : 0m;
        }

        private static int ExtractBundleInt(string bundle, string key)
        {
            if (string.IsNullOrWhiteSpace(bundle) || string.IsNullOrWhiteSpace(key))
                return 0;
            int start = FindBundleValueStart(bundle, key);
            if (start < 0)
                return 0;
            int end = bundle.IndexOf('|', start);
            string raw = end >= 0 ? bundle.Substring(start, end - start) : bundle.Substring(start);
            int value;
            return int.TryParse(raw, out value) ? value : 0;
        }


        // ------------------------------------------------------------------------------------------------
        // from StrongEdgeSummary
        // ------------------------------------------------------------------------------------------------

        private static decimal BuildConfidenceGap(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return FastestSafeMinConfidence;
            return Math.Max(0m, FastestSafeMinConfidence - evaluation.RepeatabilityScore);
        }


        private static decimal BuildGapToScore(CandidateStrongSetupEvaluation evaluation)
        {
            return BuildTotalGapToPass(evaluation);
        }

        private static decimal BuildSideMarginGap(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 999m;
            if (!string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase) && evaluation.ExpectedNet > 0m)
                return 0m;
            return Math.Max(0m, 0.0001m - Math.Max(evaluation.ExpectedNet, Math.Max(evaluation.LongExpectedNet, evaluation.ShortExpectedNet)));
        }

        // ------------------------------------------------------------------------------------------------
        // from TruthProjectorRuntime
        // ------------------------------------------------------------------------------------------------


        private static decimal BuildCapitalAdmissionGapScore(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 999m;
            return BuildGapToScore(evaluation);
        }

        private static string BuildConfidenceLossOwner(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "CONFIDENCE_LOW_SAMPLE";
            if (evaluation.HistoricalSampleCount < FastestSafeMinSampleCount)
                return "CONFIDENCE_LOW_SAMPLE";
            if (evaluation.MoveVariance > 0.0025m)
                return "CONFIDENCE_HIGH_VARIANCE";
            if (BuildSideInstability(evaluation) > 0.60m)
                return "CONFIDENCE_SIDE_INSTABILITY";
            if (BuildRecentOosSlope(evaluation) < 0m)
                return "CONFIDENCE_OOS_WEAK";
            if (!string.Equals(SafeText(evaluation.HorizonDiff, "MATCH"), "MATCH", StringComparison.OrdinalIgnoreCase))
                return "CONFIDENCE_HORIZON_INSTABILITY";
            if (!string.Equals(BuildRowWalkForwardVerdict(evaluation), "WALK_FORWARD_OK", StringComparison.OrdinalIgnoreCase))
                return "CONFIDENCE_WF_WEAK";
            if (!string.Equals(BuildRowStaleSignalVerdict(evaluation), "SIGNAL_FRESH", StringComparison.OrdinalIgnoreCase))
                return "CONFIDENCE_SIGNAL_NOISE";
            return "CONFIDENCE_TRUE_NO_EDGE";
        }


        private static decimal BuildLiquiditySurvivalScore(CandidateStrongSetupEvaluation e)
        {
            if (e == null)
                return 0m;
            decimal score = e.CostSurvivalProbability - Math.Max(0m, e.SizeDepthRisk) - Math.Max(0m, e.SizeSlippageDelta);
            return Math.Round(Math.Min(1m, Math.Max(0m, score)), 4);
        }


        private static decimal BuildSideInstability(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 1m;
            decimal denominator = Math.Max(0.0001m, Math.Max(Math.Abs(evaluation.LongExpectedNet), Math.Abs(evaluation.ShortExpectedNet)));
            return Math.Round(1m - Math.Min(1m, Math.Abs(evaluation.LongExpectedNet - evaluation.ShortExpectedNet) / denominator), 4);
        }


        private static string BuildWalkForwardFailOwner(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "WF_FAIL_TRUE_NO_EDGE";
            if (string.Equals(BuildRowWalkForwardVerdict(evaluation), "WALK_FORWARD_OK", StringComparison.OrdinalIgnoreCase))
                return "WF_OK";
            if (!string.Equals(SafeText(evaluation.HorizonDiff, "MATCH"), "MATCH", StringComparison.OrdinalIgnoreCase))
                return "WF_FAIL_HORIZON_INSTABILITY";
            if (BuildSideInstability(evaluation) > 0.60m || string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                return "WF_FAIL_SIDE_INSTABILITY";
            if (evaluation.MoveVariance > 0.0025m)
                return "WF_FAIL_HIGH_VARIANCE";
            if (evaluation.BestCostGross > MaxExpectedCostToGrossRatio)
                return "WF_FAIL_COST_DRAG";
            if (BuildRecentOosExpectancy(evaluation) >= 0m && evaluation.OutOfSampleExpectancy < 0m)
                return "WF_FAIL_OLD_REGIME";
            if (BuildRecentOosSlope(evaluation) < 0m)
                return "WF_FAIL_RECENT_REGIME";
            return "WF_FAIL_TRUE_NO_EDGE";
        }


    }
}
