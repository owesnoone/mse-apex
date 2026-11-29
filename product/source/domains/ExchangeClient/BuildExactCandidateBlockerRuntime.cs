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
    public sealed partial class FastLoopOrchestrator
    {
        /// <summary>
        /// BuildExactCandidateBlockerRuntime: 61 members, 757 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 0 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class BuildExactCandidateBlockerRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal BuildExactCandidateBlockerRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            private static bool BuildIsPriorityCandidate(CandidateStrongSetupEvaluation evaluation)
            {
                return evaluation != null
                    && !IsFirstTradeKilledCandidateV5(evaluation)
                    && BuildHasDirectionalTradeSide(evaluation)
                    && BuildMoveToCostRatio(evaluation) >= 3.0m
                    && BuildCombinedGatePassProbability(evaluation) >= 0.85m
                    && BuildExecutionFeasible(evaluation)
                    && BuildCostGap(evaluation) <= 0m
                    && BuildMoveToCostRatio(evaluation) >= 3.0m
                    && Math.Max(0m, evaluation.ExpectedNet) > 0m;
            }

            private static string BuildPriorityOosRescueVerdict(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "OOS_PRIORITY_RESCUE_NO_CANDIDATE";
                string subtype = BuildCanonicalOosSubtype(evaluation);
                if (string.Equals(subtype, "OOS_PASS", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PRIORITY_RESCUE_NOT_REQUIRED";
                if (!BuildIsPriorityCandidate(evaluation))
                    return "OOS_PRIORITY_RESCUE_NOT_PRIORITY";
                if (string.Equals(subtype, "OOS_SAMPLE_TOO_SMALL", StringComparison.OrdinalIgnoreCase) || string.Equals(subtype, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PRIORITY_RESCUE_WAIT_MORE_DATA";
                if (string.Equals(subtype, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PRIORITY_RESCUE_KILL_OVERFIT";
                if (string.Equals(subtype, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PRIORITY_RESCUE_HORIZON_MUTATION";
                if (string.Equals(subtype, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PRIORITY_RESCUE_SIDE_COURT";
                if (string.Equals(subtype, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PRIORITY_RESCUE_REGIME_RETEST";
                string finalVerdict = BuildOosWfFinalVerdict(evaluation);
                if (string.Equals(finalVerdict, "OOS_WF_READY_PROMOTE", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PRIORITY_RESCUE_PASS";
                if (string.Equals(finalVerdict, "OOS_WF_NEAR_READY_PROMOTE", StringComparison.OrdinalIgnoreCase) || string.Equals(finalVerdict, "OOS_WF_IMPROVED_HOLD", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PRIORITY_RESCUE_RETEST";
                if (string.Equals(subtype, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase) || string.Equals(subtype, "OOS_RECENCY_FAIL", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PRIORITY_RESCUE_TRUE_FAIL";
                return "OOS_PRIORITY_RESCUE_RETEST";
            }

            private static decimal BuildCostAfterMaker(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 999m;
                return Math.Round(Math.Max(0m, evaluation.BestCostGross - Math.Min(0.0200m, evaluation.BestCostGross * 0.08m)), 4);
            }

            private static decimal BuildDecayGap(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 1m;
                string owner = BuildRealEdgeDecayOwner(evaluation);
                if (string.Equals(owner, "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return 1m;
                if (string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase))
                    return 0m;
                return BuildDecayRecoveryPossible(evaluation) ? 0.25m : 0.75m;
            }

            private static string BuildEdgeQuality10ExactNextAction(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "HOLD_CAPITAL_PROTECTION";
                string grade = BuildEdgeQuality10Grade(evaluation);
                string weakest = BuildEdgeQuality10WeakestGate(evaluation);
                if (string.Equals(grade, "0_KILL", StringComparison.OrdinalIgnoreCase))
                    return "KILL_TRUE_NO_EDGE";
                if (string.Equals(grade, "10_GATE_READY", StringComparison.OrdinalIgnoreCase))
                    return "PREPARE_ONE_SHOT";
                if (string.Equals(grade, "9_STRONG_NEAR_", StringComparison.OrdinalIgnoreCase))
                    return "SEARCH_SURVIVOR";
                if (weakest.IndexOf("CONFIDENCE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "RESCUE_CONFIDENCE";
                if (weakest.IndexOf("DECAY", StringComparison.OrdinalIgnoreCase) >= 0 || weakest.IndexOf("REAL_EDGE_DECAY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return BuildDecayRescueImprovesGap(evaluation) ? "RESCUE_DECAY" : "DEMOTE_NO_DECAY_IMPROVEMENT";
                if (weakest.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "RESCUE_SIDE";
                if (weakest.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0 || weakest.IndexOf("DECAY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "FIX_OOS_DECAY_EXACT_OWNER";
                if (weakest.IndexOf("MAINNET", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "HOLD_MAINNET_FORBIDDEN";
                return "CONTINUE_EDGE_SEARCH_WITH_EXACT_EMPTY_REASON";
            }

            private static string BuildEdgeQuality10Grade(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "0_KILL";
                string blocker = BuildExactCandidateBlocker(evaluation);
                decimal score = BuildEdgeQuality10Score(evaluation);
                decimal gap = BuildTotalGapToPass(evaluation);
                bool noTrade = string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase);
                bool trueNoEdge = string.Equals(BuildRealEdgeDecayOwner(evaluation), "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase);
                if (trueNoEdge)
                    return "0_KILL";
                if (!noTrade && string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase) && score >= 9.0m)
                    return "10_GATE_READY";
                if (score >= 8.0m && gap <= 0.05m)
                    return "9_STRONG_NEAR_";
                if (score >= 6.5m && gap <= 0.25m)
                    return "8_WATCH_RESCUE";
                if (score >= 5.0m)
                    return "7_DIAGNOSTIC_ONLY";
                if (score >= 3.5m)
                    return "6_WEAK";
                return "5_TRASH";
            }

            private static string BuildEdgeQuality10KillReason(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "NO_CANDIDATE";
                if (BuildEdgeQuality10RescuePossible(evaluation))
                    return "NONE";
                string decay = BuildRealEdgeDecayOwner(evaluation);
                if (string.Equals(decay, "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_TRUE_NO_EDGE";
                string blocker = BuildExactCandidateBlocker(evaluation);
                if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "UNRESCUABLE:" + blocker;
                return "NONE";
            }

            private static bool BuildEdgeQuality10RescuePossible(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return false;
                if (string.Equals(BuildRealEdgeDecayOwner(evaluation), "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return false;
                return BuildCanBeRescued(evaluation);
            }

            private static decimal BuildEdgeQuality10Score(CandidateStrongSetupEvaluation evaluation)
            {
                decimal v5 = BuildEdgeQualityScoreV5(evaluation);
                return Math.Round(Math.Max(0m, Math.Min(10m, v5 / 10m)), 2);
            }

            private static string BuildEdgeQuality10WeakestGate(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "NO_CANDIDATE";
                string blocker = BuildExactCandidateBlocker(evaluation);
                if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return blocker;
                string capital = BuildCapitalAdmissionExactBlocker(evaluation);
                if (!string.Equals(capital, "CAPITAL_ADMISSION_OK", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_ADMISSION:" + capital;
                return "NONE";
            }

            // -- EDGE_QUALITY_10_ASCENSION wave: V5 / EQ10 (diagnostic only; cannot create survivor) -----
            // V5 extends V4 with explicit decay-resistance, repeatability, and rescue-potential terms.
            // EQ10 is a 0..10 grade derived from V5 + gate vector proximity. EQ10 ranks candidates by
            // their proximity to a full  pass - but only the actual  gate set can promote a
            // survivor. Threshold-lowering is forbidden.
            private static decimal BuildEdgeQualityScoreV5(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 0m;
                decimal v4 = BuildEdgeQualityScoreV4(evaluation);
                decimal recentSlope = BuildRecentOosSlope(evaluation);
                decimal rollingSlope = BuildRollingOosSlope(evaluation);
                decimal decayResistance = Math.Max(-6m, Math.Min(6m, (recentSlope + rollingSlope) * 30m));
                decimal repeatability = Math.Max(0m, Math.Min(4m, evaluation.RegimeRepeatability * 4m));
                decimal rescuePotential = BuildCanBeRescued(evaluation) ? 3m : 0m;
                decimal survivorProximity = Math.Max(-6m, Math.Min(6m, (1m - Math.Min(1m, BuildTotalGapToPass(evaluation) * 4m)) * 6m));
                decimal sideStability = string.Equals(BuildSideStabilityVerdict(evaluation), "BOTH_SIDES_WEAK", StringComparison.OrdinalIgnoreCase) ? -4m : 2m;
                decimal trueNoEdgePenalty = string.Equals(BuildRealEdgeDecayOwner(evaluation), "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase) ? -12m : 0m;
                return Math.Round(Math.Max(0m, Math.Min(100m, v4 + decayResistance + repeatability + rescuePotential + survivorProximity + sideStability + trueNoEdgePenalty)), 2);
            }

            private static decimal BuildEntryGap(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 1m;
                return string.Equals(BuildRowEntryParityVerdict(evaluation), "ENTRY_PARITY_OK", StringComparison.OrdinalIgnoreCase) ? 0m : 0.50m;
            }

            private static decimal BuildExpectedRescueDelta(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 0m;
                return Math.Round(Math.Max(0m, BuildTotalGapToPass(evaluation) - BuildGapAfterBestRescue(evaluation)), 4);
            }

            private static bool BuildHasDirectionalTradeSide(CandidateStrongSetupEvaluation evaluation)
            {
                return evaluation != null
                    && (string.Equals(evaluation.BestSide, "LONG", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(evaluation.BestSide, "SHORT", StringComparison.OrdinalIgnoreCase));
            }

            // -- EDGE_QUALITY_10_ASCENSION wave: gate-first compiler (Phase 3) -------------
            // Every candidate carries an explicit GateVector: 9 measured gaps that quantify
            // exactly how far each candidate is from passing the corresponding  gate.
            // Gates: oos, wf, confidence, side, cost, decay, symbol, entry, capital.
            // No gate is lowered. A gap of 0 means the gate passes for that row.
            private static decimal BuildOosGap(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 999m;
                return Math.Max(0m, FastestSafeMinOutOfSampleExpectancy - evaluation.OutOfSampleExpectancy);
            }

            private static string BuildSideStabilityVerdict(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "SIDE_STABILITY_BLOCKED";
                if (!string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                    && BuildSideMarginGap(evaluation) <= 0m)
                    return evaluation.BestSide + "_READY_FOR_";
                if (BuildSideMarginGap(evaluation) <= 0.0500m)
                    return "SIDE_SWITCH_RESCUE_POSSIBLE";
                return "BOTH_SIDES_WEAK";
            }

            private static decimal BuildSymbolGap(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 1m;
                string verdict = BuildSymbolTradeabilityVerdict(evaluation);
                if (string.Equals(verdict, "SYMBOL_TRADEABLE_TESTNET", StringComparison.OrdinalIgnoreCase))
                    return 0m;
                if (string.Equals(verdict, "SYMBOL_TRADEABLE_BUT_LOW_QUALITY", StringComparison.OrdinalIgnoreCase))
                    return 0.10m;
                return 1m;
            }

            private static decimal BuildWfGap(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 0.50m;
                return evaluation.WalkForwardWindowCount > 0 ? Math.Max(0m, 0.50m - evaluation.WalkForwardPassRate) : 0.50m;
            }

            private static bool IsFirstTradeKilledCandidateV5(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return false;
                string grade = BuildEdgeQuality10Grade(evaluation);
                string action = BuildEdgeQuality10ExactNextAction(evaluation);
                string killReason = BuildEdgeQuality10KillReason(evaluation);
                return string.Equals(grade, "0_KILL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(action, "KILL_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(killReason, "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(BuildRealEdgeDecayOwner(evaluation), "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(BuildDecayKillVerdictV4(evaluation), "KILL_DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(BuildConfidenceRescueMutationV3(evaluation), "KILL_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase);
            }

            private static decimal BuildCombinedGatePassProbability(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return 0m;
                decimal combined = (BuildOosPassProbability(e) * 0.22m)
                    + (BuildCostPassProbability(e) * 0.18m)
                    + (BuildDecayPassProbability(e) * 0.10m)
                    + (BuildSidePassProbability(e) * 0.13m)
                    + (BuildLiquidityPassProbability(e) * 0.10m)
                    + (BuildExecutionPassProbability(e) * 0.17m)
                    + (BuildProofPassProbability(e) * 0.10m);
                return Math.Round(Math.Max(0m, Math.Min(1m, combined)), 4);
            }

            private static decimal BuildCostPassProbability(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return 0m;
                decimal gapProbability = BuildGateProbabilityFromGap(BuildCostGap(e));
                decimal mtcProbability = Math.Max(0m, Math.Min(1m, BuildMoveToCostRatio(e) / Math.Max(1m, BuildMoveToCostRequired(e) + 0.30m)));
                return Math.Round((gapProbability * 0.40m) + (mtcProbability * 0.60m), 4);
            }

            private static decimal BuildDecayPassProbability(CandidateStrongSetupEvaluation e)
            {
                if (e == null || string.Equals(BuildRealEdgeDecayOwner(e), "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return 0m;
                return BuildGateProbabilityFromGap(BuildDecayGap(e));
            }

            private static decimal BuildExecutionFeasibilityScore(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return 0m;
                decimal score = 0m;
                if (BuildHasDirectionalTradeSide(e))
                    score += 0.15m;
                if (BuildSymbolGap(e) <= 0m)
                    score += 0.20m;
                if (BuildEntryGap(e) <= 0m)
                    score += 0.15m;
                if (Math.Max(0m, e.ExpectedNet) > 0m)
                    score += 0.15m;
                if (BuildMoveToCostRatio(e) >= BuildMoveToCostRequired(e))
                    score += 0.20m;
                if (string.Equals(BuildRowStaleSignalVerdict(e), "SIGNAL_FRESH", StringComparison.OrdinalIgnoreCase))
                    score += 0.15m;
                return Math.Round(Math.Max(0m, Math.Min(1m, score)), 4);
            }

            private static decimal BuildExecutionPassProbability(CandidateStrongSetupEvaluation e)
            {
                return BuildExecutionFeasibilityScore(e);
            }

            private static decimal BuildGateProbabilityFromGap(decimal gap)
            {
                return Math.Round(Math.Max(0m, Math.Min(1m, 1m - Math.Min(1m, gap))), 4);
            }

            private static decimal BuildLiquidityPassProbability(CandidateStrongSetupEvaluation e)
            {
                return BuildLiquidityQualityScore(e);
            }

            private static string BuildOosClassDominion(CandidateStrongSetupEvaluation e)
            {
                string cls = BuildOosWfExactFailureClass(e);
                if (string.Equals(cls, "OLD_REGIME_POLLUTION", StringComparison.OrdinalIgnoreCase))
                    return "OOS_OLD_REGIME_POLLUTION";
                if (string.Equals(cls, "WINDOW_CONFLICT", StringComparison.OrdinalIgnoreCase))
                    return "OOS_WINDOW_CONFLICT";
                if (string.Equals(cls, "HORIZON_ISSUE", StringComparison.OrdinalIgnoreCase))
                    return "OOS_HORIZON_MISMATCH";
                if (BuildOosGap(e) <= 0m)
                    return "OOS_RECENT_REGIME_OK";
                return BuildExpectedRescueDelta(e) > 0m ? "OOS_RECOVERABLE" : "OOS_TRUE_NO_EDGE";
            }

            private static decimal BuildOosPassProbability(CandidateStrongSetupEvaluation e)
            {
                return e == null ? 0m : BuildGateProbabilityFromGap(Math.Max(BuildOosGap(e), BuildWfGap(e)));
            }

            private static decimal BuildProofPassProbability(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return 0m;
                decimal gateCore = (BuildOosPassProbability(e) * 0.25m)
                    + (BuildCostPassProbability(e) * 0.20m)
                    + (BuildDecayPassProbability(e) * 0.15m)
                    + (BuildSidePassProbability(e) * 0.15m)
                    + (BuildExecutionPassProbability(e) * 0.25m);
                decimal proof = (gateCore * 0.70m) + (BuildProofSpeedScore(e) * 0.20m) + (BuildLiquidityPassProbability(e) * 0.10m);
                if (BuildMoveToCostRatio(e) < BuildMoveToCostRequired(e))
                    proof *= 0.50m;
                return Math.Round(Math.Max(0m, Math.Min(1m, proof)), 4);
            }

            private static decimal BuildProofSpeedScore(CandidateStrongSetupEvaluation e)
            {
                string horizon = SafeText(e == null ? null : e.BestHorizon, ExecutionParams.GetFallbackHorizonLabel());
                decimal hours = ExecutionParams.HorizonLabelToHours(horizon);
                if (hours <= 0.25m)
                    return 1.00m;
                if (hours <= 0.5m)
                    return 0.95m;
                if (hours <= 1.0m)
                    return 0.90m;
                if (hours <= 4.0m)
                    return 0.75m;
                if (hours <= 12.0m)
                    return 0.60m;
                if (hours <= 24.0m)
                    return 0.50m;
                return 0.40m;
            }

            private static decimal BuildSideConfidenceScore(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return 0m;
                return Math.Round(Math.Max(0m, Math.Min(1m, Math.Max(e.RepeatabilityScore, BuildSideStrengthScore(e)))), 4);
            }

            private static decimal BuildSidePassProbability(CandidateStrongSetupEvaluation e)
            {
                if (e == null || !BuildHasDirectionalTradeSide(e))
                    return 0m;
                return Math.Round((BuildGateProbabilityFromGap(BuildSideMarginGap(e)) * 0.50m) + (BuildSideConfidenceScore(e) * 0.50m), 4);
            }

            private static string BuildDecaySubtypeForReadyCourt(CandidateStrongSetupEvaluation evaluation)
            {
                string subtype = BuildRealEdgeDecayOwner(evaluation);
                if (string.Equals(subtype, "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_TRUE_EDGE_DEATH";
                if (string.Equals(subtype, "DECAY_LOW_SAMPLE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(subtype, "DECAY_NOT_ENOUGH_REPEATABILITY", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_DATA_INSUFFICIENT";
                if (string.Equals(subtype, "DECAY_TRAIN_OOS_DIVERGENCE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(subtype, "DECAY_OOS_WINDOW_CONFLICT", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_OOS_WINDOW_CONFLICT";
                if (string.Equals(subtype, "DECAY_RECENT_REGIME_SHIFT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(subtype, "DECAY_SIGNAL_TOO_OLD", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_RECENT_REGIME_ONLY";
                if (string.Equals(subtype, "DECAY_HORIZON_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_HORIZON_MISMATCH";
                if (string.Equals(subtype, "DECAY_COST_DRAG", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_COST_DRIVEN";
                if (string.Equals(subtype, "NONE", StringComparison.OrdinalIgnoreCase)
                    && BuildDecayGap(evaluation) <= 0m)
                    return "DECAY_FALSE_POSITIVE";
                return subtype;
            }

            private static string BuildExpandedDataClass(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "DATA_INSUFFICIENT";
                if (evaluation.OosSampleCount < 1)
                    return "DATA_INSUFFICIENT";
                if (evaluation.WalkForwardWindowCount < 1)
                    return "DATA_INSUFFICIENT";
                return "DATA_SUFFICIENT";
            }

            private static string BuildExpandedOosClass(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "OOS_FAIL_DATA_LIMITED";
                if (string.Equals(BuildExpandedDataClass(evaluation), "DATA_INSUFFICIENT", StringComparison.OrdinalIgnoreCase))
                    return "OOS_FAIL_DATA_LIMITED";
                if (string.Equals(BuildOosClassDominion(evaluation), "OOS_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return "OOS_FAIL_TRUE_NO_EDGE";
                if (BuildOosGap(evaluation) <= 0m)
                    return "OOS_PASS";
                if (BuildOosGap(evaluation) <= 0.0100m && BuildRecentOosExpectancy(evaluation) >= FastestSafeMinOutOfSampleExpectancy)
                    return "OOS_NEAR_PASS";
                if (string.Equals(BuildFalsePositiveRisk(evaluation), "HIGH", StringComparison.OrdinalIgnoreCase))
                    return "OOS_FAIL_OVERFIT";
                if (BuildRecentOosExpectancy(evaluation) >= FastestSafeMinOutOfSampleExpectancy && evaluation.OutOfSampleExpectancy < FastestSafeMinOutOfSampleExpectancy)
                    return "OOS_FAIL_REGIME_MISMATCH";
                return "OOS_FAIL_TRUE_NO_EDGE";
            }

            private static string BuildOosFailClassForReadyCourt(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "OOS_FAIL_DATA_LIMITED";
                if (BuildOosGap(evaluation) <= 0m)
                    return "OOS_PASS";
                string klass = BuildExpandedOosClass(evaluation);
                if (string.Equals(klass, "OOS_FAIL_OVERFIT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(klass, "OOS_FAIL_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(klass, "OOS_FAIL_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(klass, "OOS_FAIL_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return klass;
                if (BuildOosGap(evaluation) <= 0.0500m)
                    return "OOS_NEAR_PASS";
                if (string.Equals(SafeText(evaluation.OverfitRisk, "LOW"), "HIGH", StringComparison.OrdinalIgnoreCase))
                    return "OOS_FAIL_OVERFIT";
                return "OOS_FAIL_REGIME_MISMATCH";
            }

            private static string BuildCanonicalDecaySubtype(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "DECAY_DATA_LIMITED";
                if (BuildDecayGap(evaluation) <= 0m)
                    return "DECAY_PASS";
                string subtype = BuildDecaySubtypeForReadyCourt(evaluation);
                if (string.Equals(subtype, "DECAY_FALSE_POSITIVE", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_FALSE_POSITIVE";
                if (string.Equals(subtype, "DECAY_TRUE_EDGE_DEATH", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_TRUE_DEATH";
                if (string.Equals(subtype, "DECAY_COST_DRIVEN", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_COST_DRIVEN";
                if (string.Equals(subtype, "DECAY_DATA_INSUFFICIENT", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_DATA_LIMITED";
                if (string.Equals(subtype, "DECAY_RECENT_REGIME_ONLY", StringComparison.OrdinalIgnoreCase) || string.Equals(subtype, "DECAY_OOS_WINDOW_CONFLICT", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_REGIME_DEPENDENT";
                if (string.Equals(subtype, "DECAY_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_HORIZON_MISMATCH";
                if (string.Equals(subtype, "DECAY_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "DECAY_SIDE_INSTABILITY";
                if (BuildDecayGap(evaluation) <= 0.0500m)
                    return "DECAY_HIGH_VARIANCE";
                return "DECAY_TRUE_DEATH";
            }

            private static string BuildCanonicalOosSubtype(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "OOS_DATA_LIMITED";
                if (evaluation.HistoricalSampleCount < FastestSafeMinSampleCount || evaluation.OosSampleCount <= 0)
                    return "OOS_SAMPLE_TOO_SMALL";
                if (!BuildHasDirectionalTradeSide(evaluation))
                    return "OOS_SIDE_INSTABILITY";
                if (BuildOosGap(evaluation) <= 0m && BuildWfGap(evaluation) <= 0m)
                    return "OOS_PASS";
                if (string.Equals(evaluation.OverfitRisk, "HIGH", StringComparison.OrdinalIgnoreCase))
                    return "OOS_OVERFIT_FAIL";
                string klass = BuildOosFailClassForReadyCourt(evaluation);
                if (string.Equals(klass, "OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase))
                    return "OOS_NEAR_PASS";
                if (string.Equals(klass, "OOS_FAIL_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                    return "OOS_DATA_LIMITED";
                if (string.Equals(klass, "OOS_FAIL_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return "OOS_TRUE_FAIL";
                if (string.Equals(klass, "OOS_FAIL_OVERFIT", StringComparison.OrdinalIgnoreCase))
                    return "OOS_OVERFIT_FAIL";
                if (string.Equals(klass, "OOS_FAIL_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return "OOS_REGIME_MISMATCH";
                if (BuildSideInstability(evaluation) > 0m)
                    return "OOS_SIDE_INSTABILITY";
                if (string.IsNullOrWhiteSpace(evaluation.BestHorizon) || string.Equals(evaluation.BestHorizon, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "OOS_HORIZON_MISMATCH";
                if (string.Equals(BuildWindowConflict(evaluation), "WINDOW_CONFLICT", StringComparison.OrdinalIgnoreCase))
                    return "OOS_REGIME_MISMATCH";
                if (BuildRecentOosExpectancy(evaluation) <= 0m)
                    return "OOS_RECENCY_FAIL";
                if (BuildRecentOosExpectancy(evaluation) >= FastestSafeMinOutOfSampleExpectancy && evaluation.OutOfSampleExpectancy < FastestSafeMinOutOfSampleExpectancy)
                    return "OOS_TOO_STRICT";
                if (BuildOosGap(evaluation) <= 0.0200m || string.Equals(BuildOosWfFinalVerdict(evaluation), "OOS_WF_NEAR_READY_PROMOTE", StringComparison.OrdinalIgnoreCase))
                    return "OOS_NEAR_PASS";
                return "OOS_TRUE_FAIL";
            }

            internal static string BuildExactCandidateBlocker(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "OOS_BLOCKED";
                if (evaluation.IsEvaluatingBlocker)
                    return "NONE";

                try
                {
                    evaluation.IsEvaluatingBlocker = true;
                    if (!string.Equals(BuildRowSymbolValidityVerdict(evaluation), "SYMBOL_VALIDITY_OK", StringComparison.OrdinalIgnoreCase))
                        return "SYMBOL_VALIDITY_BLOCKED";
                    if (!string.Equals(BuildRowLiveBookVerdict(evaluation), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase))
                        return "LIVE_BOOK_BLOCKED";
                    if (!string.Equals(BuildRowEntryParityVerdict(evaluation), "ENTRY_PARITY_OK", StringComparison.OrdinalIgnoreCase))
                        return "ENTRY_PARITY_BLOCKED";
                    if (!string.Equals(BuildRowHistoryEpochVerdict(evaluation), "HISTORY_EPOCH_OK", StringComparison.OrdinalIgnoreCase))
                        return "HISTORY_EPOCH_BLOCKED";
                    if (BuildMoveToCostRatio(evaluation) < BuildMoveToCostRequired(evaluation))
                        return "THIN_TRADE_REJECTED";
                    if (!string.Equals(BuildRowCostVerdict(evaluation), "COST_GROSS_OK", StringComparison.OrdinalIgnoreCase))
                        return "COST_DRAG_TOO_HIGH";
                    if (!string.Equals(BuildRowSampleVerdict(evaluation), "SAMPLE_OK", StringComparison.OrdinalIgnoreCase))
                        return "SAMPLE_TOO_SMALL";
                    if (!BuildPassesLawfulOos(evaluation))
                        return BuildCanonicalOosSubtype(evaluation);
                    if (!string.Equals(BuildRowWalkForwardVerdict(evaluation), "WALK_FORWARD_OK", StringComparison.OrdinalIgnoreCase))
                        return "WALK_FORWARD_FAIL";
                    if (!string.Equals(BuildRowConfidenceVerdict(evaluation), "CONFIDENCE_OK", StringComparison.OrdinalIgnoreCase))
                        return "CONFIDENCE_TOO_LOW";
                    if (!string.Equals(BuildRowSideMarginVerdict(evaluation), "SIDE_MARGIN_OK", StringComparison.OrdinalIgnoreCase))
                        return "SIDE_MARGIN_BLOCKED";
                    if (!BuildPassesLawfulDecay(evaluation))
                        return BuildCanonicalDecaySubtype(evaluation);
                    if (!string.Equals(BuildRowStaleSignalVerdict(evaluation), "SIGNAL_FRESH", StringComparison.OrdinalIgnoreCase))
                        return "STALE_SIGNAL";
                    return "NONE";
                }
                finally
                {
                    evaluation.IsEvaluatingBlocker = false;
                }
            }

            private static bool BuildPassesLawfulDecay(CandidateStrongSetupEvaluation evaluation)
            {
                return evaluation != null && string.Equals(BuildCanonicalDecaySubtype(evaluation), "DECAY_PASS", StringComparison.OrdinalIgnoreCase);
            }

            private static bool BuildPassesLawfulOos(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return false;
                string subtype = BuildCanonicalOosSubtype(evaluation);
                return string.Equals(subtype, "OOS_PASS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(BuildPriorityOosRescueVerdict(evaluation), "OOS_PRIORITY_RESCUE_PASS", StringComparison.OrdinalIgnoreCase);
            }

            private static string BuildRowConfidenceVerdict(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "CONFIDENCE_TOO_LOW";
                return evaluation.RepeatabilityScore >= FastestSafeMinConfidence ? "CONFIDENCE_OK" : "CONFIDENCE_TOO_LOW";
            }

            private static string BuildRowHistoryEpochVerdict(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "HISTORY_EPOCH_BLOCKED";
                if (string.Equals(evaluation.HistoryCacheVerdict, "HISTORY_CACHE_STALE", StringComparison.OrdinalIgnoreCase)
                    || evaluation.HistoryStaleCandleCount > 0)
                    return "HISTORY_EPOCH_BLOCKED";
                if (string.Equals(evaluation.ExpectationReplayMismatchReason, "TIME_ALIGNMENT_ERROR", StringComparison.OrdinalIgnoreCase)
                    || (!string.Equals(SafeText(evaluation.HorizonDiff, "MATCH"), "MATCH", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(SafeText(evaluation.HorizonDiff, "MATCH"), "NONE", StringComparison.OrdinalIgnoreCase)))
                    return "HISTORY_EPOCH_BLOCKED";
                return "HISTORY_EPOCH_OK";
            }

            private static string BuildRowSideMarginVerdict(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "SIDE_MARGIN_BLOCKED";
                decimal sideScore = Math.Max(evaluation.BestSideScore, evaluation.StrongEdgeScore);
                if (string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                    || evaluation.ExpectedNet < MinFastMakerPrecheckNetUsdt
                    || sideScore < FastestSafeMinConfidence)
                    return "SIDE_MARGIN_BLOCKED";
                return "SIDE_MARGIN_OK";
            }

            private static string BuildCapitalAdmissionExactBlocker(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "CAPITAL_BLOCKED_NO_SURVIVOR";
                string blocker = BuildExactCandidateBlocker(evaluation);
                if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_ADMISSION_OK";
                if (string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_NO_LONG_SHORT_SIDE";
                if (string.Equals(blocker, "REAL_EDGE_DECAY", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_REAL_EDGE_DECAY";
                if (string.Equals(blocker, "WALK_FORWARD_FAIL", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_WALK_FORWARD_FAIL";
                if (string.Equals(blocker, "CONFIDENCE_TOO_LOW", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_CONFIDENCE_TOO_LOW";
                if (string.Equals(blocker, "SIDE_MARGIN_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_SIDE_MARGIN";
                if (string.Equals(blocker, "STALE_SIGNAL_BLOCKED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "STALE_SIGNAL", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_STALE_SIGNAL";
                if (string.Equals(blocker, "COST_DRAG_TOO_HIGH", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_COST_DRAG";
                if (string.Equals(BuildRowWalkForwardVerdict(evaluation), "WALK_FORWARD_FAIL", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_WALK_FORWARD_FAIL";
                if (string.Equals(BuildRowConfidenceVerdict(evaluation), "CONFIDENCE_TOO_LOW", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_CONFIDENCE_TOO_LOW";
                if (string.Equals(BuildRowSideMarginVerdict(evaluation), "SIDE_MARGIN_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_SIDE_MARGIN";
                if (string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    return "CAPITAL_BLOCKED_NO_LONG_SHORT_SIDE";
                return "CAPITAL_BLOCKED_EXPECTANCY_NOT_PROVEN";
            }

            // -- EDGE_QUALITY_10_ASCENSION wave: Phase 6 â€” Confidence rescue V3 ------------
            // Maps each candidate's confidence_owner to the best matching mutation. Threshold
            // is never lowered; if no mutation pulls the candidate above the threshold, the
            // rescue verdict is RESCUE_NO_EFFECT or RESCUE_OVERFIT_RISK_TOO_HIGH.
            private static string BuildConfidenceRescueMutationV3(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "NO_CANDIDATE";
                string owner = BuildConfidenceLossOwner(evaluation);
                if (string.Equals(owner, "TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return "KILL_TRUE_NO_EDGE";
                if (string.Equals(owner, "LOW_SAMPLE", StringComparison.OrdinalIgnoreCase))
                    return "MUTATE_REQUIRE_MORE_SAMPLES";
                if (string.Equals(owner, "HIGH_VARIANCE", StringComparison.OrdinalIgnoreCase))
                    return "MUTATE_VOLATILITY_FILTER";
                if (string.Equals(owner, "SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "MUTATE_SIDE_SWITCH";
                if (string.Equals(owner, "HORIZON_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "MUTATE_HORIZON_SWITCH";
                if (string.Equals(owner, "OOS_WEAK", StringComparison.OrdinalIgnoreCase))
                    return "MUTATE_RECENT_REGIME_ONLY";
                if (string.Equals(owner, "WF_WEAK", StringComparison.OrdinalIgnoreCase))
                    return "MUTATE_NOISY_WINDOW_REMOVAL";
                if (string.Equals(owner, "SIGNAL_NOISE", StringComparison.OrdinalIgnoreCase))
                    return "MUTATE_STRICTER_ENTRY";
                return BuildConfidenceRecoveryPossible(evaluation) ? "MUTATE_REPEATABILITY_FILTER" : "NO_VIABLE_MUTATION";
            }

            private static string BuildDecayKillVerdictV4(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return "NO_CANDIDATE";
                string owner = BuildRealEdgeDecayOwner(evaluation);
                if (string.Equals(owner, "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return "KILL_DECAY_TRUE_NO_EDGE";
                if (BuildGapAfterBestRescue(evaluation) >= BuildTotalGapToPass(evaluation))
                    return "DEMOTE_NO_DECAY_IMPROVEMENT";
                if (BuildDecayRecoveryPossible(evaluation))
                    return "RESCUABLE";
                return "DEMOTE_UNRECOVERABLE";
            }

            private static bool BuildDecayRescueImprovesGap(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return false;
                if (string.Equals(BuildRealEdgeDecayOwner(evaluation), "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                    return false;
                return BuildGapAfterBestRescue(evaluation) < BuildTotalGapToPass(evaluation);
            }

            private static bool BuildExecutionFeasible(CandidateStrongSetupEvaluation e)
            {
                return e != null
                    && BuildHasDirectionalTradeSide(e)
                    && BuildSymbolGap(e) <= 0m
                    && BuildEntryGap(e) <= 0m
                    && string.Equals(BuildRowStaleSignalVerdict(e), "SIGNAL_FRESH", StringComparison.OrdinalIgnoreCase)
                    && Math.Max(0m, e.ExpectedNet) > 0m
                    && BuildMoveToCostRatio(e) >= BuildMoveToCostRequired(e);
            }

            private static string BuildFalsePositiveRisk(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return "UNKNOWN";
                if (e.HistoricalFalsePositiveRate >= 0.50m || string.Equals(e.OverfitRisk, "HIGH", StringComparison.OrdinalIgnoreCase))
                    return "HIGH";
                if (e.HistoricalFalsePositiveRate >= 0.25m || string.Equals(e.OverfitRisk, "MEDIUM", StringComparison.OrdinalIgnoreCase))
                    return "MEDIUM";
                return "LOW";
            }

            private static decimal BuildGapAfterBestRescue(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 999m;
                decimal before = BuildTotalGapToPass(evaluation);
                decimal confImprovement = Math.Max(0m, BuildConfidenceGap(evaluation) - Math.Max(0m, FastestSafeMinConfidence - BuildConfidenceAfterRescue(evaluation)));
                decimal wfBefore = evaluation.WalkForwardWindowCount > 0 ? Math.Max(0m, 0.50m - evaluation.WalkForwardPassRate) : 0.50m;
                decimal wfAfter = Math.Max(0m, 0.50m - BuildWalkForwardAfterRescue(evaluation));
                decimal wfImprovement = Math.Max(0m, wfBefore - wfAfter);
                decimal oosImprovement = Math.Max(0m, Math.Max(0m, FastestSafeMinOutOfSampleExpectancy - evaluation.OutOfSampleExpectancy)
                    - Math.Max(0m, FastestSafeMinOutOfSampleExpectancy - Math.Max(evaluation.OutOfSampleExpectancy, Math.Max(BuildRollingOosExpectancy(evaluation), BuildRecentOosExpectancy(evaluation)))));
                decimal sideImprovement = BuildSideRescueImprovement(evaluation);
                decimal costImprovement = Math.Max(0m, BuildCostGap(evaluation) - Math.Max(0m, BuildCostAfterMaker(evaluation) - MaxExpectedCostToGrossRatio));
                decimal bestImprovement = Math.Max(confImprovement, Math.Max(wfImprovement, Math.Max(oosImprovement, Math.Max(sideImprovement, costImprovement))));
                return Math.Round(Math.Max(0m, before - bestImprovement), 4);
            }

            private static string BuildHorizonMismatch(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return "NONE";
                return !string.Equals(SafeText(e.BestHorizon, "UNKNOWN"), SafeText(e.ExpectedHorizon, SafeText(e.BestHorizon, "UNKNOWN")), StringComparison.OrdinalIgnoreCase) ? "HORIZON_MISMATCH" : "NONE";
            }

            private static string BuildOldRegimePollution(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return "NONE";
                return e.HistoricalExpectancy <= 0m && BuildRecentOosExpectancy(e) > e.OutOfSampleExpectancy ? "OLD_REGIME_POLLUTION_DETECTED" : "NONE";
            }

            private static decimal BuildOosAfterFinalMutation(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return 0m;
                return Math.Round(e.OutOfSampleExpectancy + Math.Min(BuildExpectedRescueDelta(e), Math.Max(0m, BuildOosGap(e))), 4);
            }

            private static string BuildOosWfExactFailureClass(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return "TRUE_NO_EDGE";
                if (string.Equals(BuildOldRegimePollution(e), "OLD_REGIME_POLLUTION_DETECTED", StringComparison.OrdinalIgnoreCase))
                    return "OLD_REGIME_POLLUTION";
                if (BuildRecentOosExpectancy(e) <= 0m)
                    return "RECENT_REGIME_ISSUE";
                if (string.Equals(BuildWindowConflict(e), "WINDOW_CONFLICT", StringComparison.OrdinalIgnoreCase))
                    return "WINDOW_CONFLICT";
                if (string.Equals(BuildSideStabilityVerdict(e), "SIDE_SWITCH_RESCUE_POSSIBLE", StringComparison.OrdinalIgnoreCase))
                    return "SIDE_INSTABILITY";
                if (string.Equals(BuildHorizonMismatch(e), "HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return "HORIZON_ISSUE";
                return "ENTRY_EXIT_VARIANCE";
            }

            private static string BuildOosWfFinalVerdict(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return "OOS_WF_TRUE_NO_EDGE_KILL";
                if (string.Equals(e.OverfitRisk, "HIGH", StringComparison.OrdinalIgnoreCase))
                    return "OOS_WF_OVERFIT_KILL";
                if (BuildExpectedRescueDelta(e) <= 0m)
                    return BuildRecentOosExpectancy(e) <= 0m ? "OOS_WF_TRUE_NO_EDGE_KILL" : "OOS_WF_NO_DELTA_DEMOTE";
                if (BuildOosAfterFinalMutation(e) > 0m && BuildWfAfterFinalMutation(e) >= 0.50m && BuildGapAfterBestRescue(e) <= 0.05m)
                    return "OOS_WF_READY_PROMOTE";
                if (BuildOosAfterFinalMutation(e) > e.OutOfSampleExpectancy || BuildWfAfterFinalMutation(e) > e.WalkForwardPassRate)
                    return BuildGapAfterBestRescue(e) <= 0.15m ? "OOS_WF_NEAR_READY_PROMOTE" : "OOS_WF_IMPROVED_HOLD";
                return "OOS_WF_NEEDS_NEW_REGIME";
            }

            private static decimal BuildRollingOosSlope(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 0m;
                return Math.Round(BuildRollingOosExpectancy(evaluation) - evaluation.TrainExpectancy, 4);
            }

            private static decimal BuildSideRescueImprovement(CandidateStrongSetupEvaluation evaluation)
            {
                if (evaluation == null)
                    return 0m;
                decimal currentGap = BuildSideMarginGap(evaluation);
                decimal longGap = Math.Max(0m, 0.0001m - evaluation.LongExpectedNet);
                decimal shortGap = Math.Max(0m, 0.0001m - evaluation.ShortExpectedNet);
                decimal bestSideGap = Math.Min(longGap, shortGap);
                return Math.Max(0m, currentGap - bestSideGap);
            }

            private static decimal BuildSideStrengthScore(CandidateStrongSetupEvaluation e)
            {
                if (e == null || !BuildHasDirectionalTradeSide(e))
                    return 0m;
                decimal best = string.Equals(e.BestSide, "LONG", StringComparison.OrdinalIgnoreCase) ? e.LongExpectedNet : e.ShortExpectedNet;
                decimal other = string.Equals(e.BestSide, "LONG", StringComparison.OrdinalIgnoreCase) ? e.ShortExpectedNet : e.LongExpectedNet;
                return Math.Round(Math.Min(1m, Math.Max(0m, best - other)), 4);
            }

            private static decimal BuildWfAfterFinalMutation(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return 0m;
                return Math.Round(Math.Min(1m, e.WalkForwardPassRate + Math.Min(BuildExpectedRescueDelta(e), Math.Max(0m, BuildWfGap(e)))), 4);
            }

            private static string BuildWindowConflict(CandidateStrongSetupEvaluation e)
            {
                if (e == null)
                    return "NONE";
                return e.WalkForwardWindowCount > 0 && e.WalkForwardPassRate < 0.50m && e.OutOfSampleExpectancy > 0m ? "WINDOW_CONFLICT" : "NONE";
            }
        }
    }
}
