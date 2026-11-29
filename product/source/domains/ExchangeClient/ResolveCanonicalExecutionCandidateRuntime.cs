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
        /// ResolveCanonicalExecutionCandidateRuntime: 47 members, 1549 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 0 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class ResolveCanonicalExecutionCandidateRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal ResolveCanonicalExecutionCandidateRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            private static string BuildRuntimePolicyVerdict(string symbol)
            {
                string safeSymbol = SafeText(symbol, "UNKNOWN").Trim().ToUpperInvariant();
                if (!IsAsciiUsdtExecutableSymbol(safeSymbol))
                    return "SYMBOL_INVALID";
                if (IsKnownIlliquidMakerTrapSymbol(safeSymbol))
                    return "SYMBOL_KNOWN_ILLIQUID_TRAP";
                try
                {
                    string combined = Apex.Platform.RootResolution.ActiveModeResolver.ResolveRuntimeLiveRoot();
                    string path = System.IO.Path.Combine(combined, "runtime_policy_state.json");
                    if (!System.IO.File.Exists(path))
                        return "SYMBOL_ADMITTED";
                    string raw = System.IO.File.ReadAllText(path);
                    if (JsonArrayContains(raw, "ActiveKillList", safeSymbol))
                        return "SYMBOL_KILLED";
                    if (JsonArrayContains(raw, "ActiveSuppressList", safeSymbol))
                        return "SYMBOL_SUPPRESSED";
                    if (JsonArrayContains(raw, "ActiveForbiddenNowList", safeSymbol))
                        return "SYMBOL_FORBIDDEN";
                    if (JsonArrayContains(raw, "ActiveHoldList", safeSymbol))
                        return "SYMBOL_HOLD_WATCH_ONLY";
                    return "SYMBOL_ADMITTED";
                }
                catch
                {
                    return IsRuntimePolicyBlockedSymbol(safeSymbol) ? "RUNTIME_POLICY_SYMBOL_SUPPRESSED" : "SYMBOL_POLICY_UNKNOWN";
                }
            }

            private static void AddCanonicalCandidatePoolBoard(List<string> rows, HashSet<string> keys, string board, string source)
            {
                if (rows == null || keys == null || rows.Count >= 32 || string.IsNullOrWhiteSpace(board))
                    return;
                string key = FirstNonNone(
                    ExtractDelimitedValue(board, "top"),
                    ExtractDelimitedValue(board, "best"),
                    ExtractDelimitedValue(board, "current_target"),
                    "NONE");
                if (!IsCanonicalCandidatePoolKey(key) || keys.Contains(key))
                    return;
                string oos = FirstNonNone(ExtractDelimitedValue(board, "oos"), ExtractDelimitedValue(board, "root"), ExtractDelimitedValue(board, "blocker"), "OOS_NOT_VALIDATED");
                if (string.Equals(oos, "NO_OOS_PASS", StringComparison.OrdinalIgnoreCase)
                    || oos.IndexOf("NO_OOS_PASS", StringComparison.OrdinalIgnoreCase) >= 0)
                    oos = "OOS_NOT_VALIDATED";
                string next = FirstNonNone(ExtractDelimitedValue(board, "next_action"), ExtractDelimitedValue(board, "repair"), "RUN_PRIORITY_OOS");
                string row = "pool=" + key
                    + "|candidate_pool_source=" + SafeRuntimeToken(source)
                    + "|oos=" + SafeRuntimeToken(oos)
                    + "|root=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "root"), oos))
                    + "|repair_action=" + SafeRuntimeToken(next)
                    + "|unit_verdict=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "unit_verdict"), ExtractDelimitedValue(board, "computed_unit_verdict"), "UNKNOWN"))
                    + "|packet_price_status=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "price_status"), ExtractDelimitedValue(board, "book_status"), "UNKNOWN"))
                    + "|packet_maker_precheck=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "maker_precheck"), "UNKNOWN"))
                    + "|packet_mtc=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "mtc"), "0"))
                    + "|packet_expected_net_bps=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "expected_net_bps"), ExtractDelimitedValue(board, "net_bps"), "0"))
                    + "|packet_cost_gap_bps=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "cost_gap_bps"), "999999"))
                    + "|oos_near_pass_score=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "oos_near_pass_score"), "0"))
                    + "|pass_gap=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "pass_gap"), "999999"))
                    + "|side_gap=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "side_gap"), "0"))
                    + "|event_strength=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(board, "event_strength"), ExtractDelimitedValue(board, "strength"), "0"));
                keys.Add(key);
                rows.Add(row);
            }

            private static void AddCanonicalCandidatePoolRow(List<string> rows, HashSet<string> keys, string row)
            {
                if (rows == null || keys == null || string.IsNullOrWhiteSpace(row))
                    return;
                string body = row;
                int eq = body.IndexOf('=');
                if (eq >= 0)
                    body = body.Substring(eq + 1);
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                if (!IsCanonicalCandidatePoolKey(key) || keys.Contains(key))
                    return;
                keys.Add(key);
                rows.Add(row);
            }

            private static CanonicalExecutionCandidate ApplyCanonicalHorizonPromotion(ExecutionSessionState session, CanonicalExecutionCandidate current, List<CanonicalExecutionCandidate> evaluatedCandidates, UnifiedExchangeClient testnetClient)
            {
                if (current == null || !current.HasCandidate)
                    return current;
                current.Top1Score = current.LegalProfitScore;
                current.Top2Score = 0m;
                current.Top2Horizon = BuildNeighborHorizon(current.Horizon);
                current.PromotionDecision = "KEEP_SELECTED_HORIZON";
                current.PromotionBlocker = "NONE";
                current.SelectedHorizonReason = "CANONICAL_LEGAL_PROFIT_SCORE";
                if (string.Equals(current.Blocker, "NO_POLICY_ALLOWED_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                    return current;
                if (!ShouldAttemptCanonicalHorizonPromotion(current) || evaluatedCandidates == null)
                    return current;

                CanonicalExecutionCandidate bestLonger = null;
                CanonicalExecutionCandidate bestLegalLonger = null;
                for (int i = 0; i < evaluatedCandidates.Count; i++)
                {
                    CanonicalExecutionCandidate candidate = evaluatedCandidates[i];
                    if (!IsSameSymbolSideLongerHorizon(current, candidate))
                        continue;
                    if (bestLonger == null || IsCanonicalPromotionCandidateBetter(candidate, bestLonger))
                        bestLonger = candidate;
                    if (IsCanonicalPromotionLegal(candidate)
                        && candidate.LegalProfitScore > current.LegalProfitScore
                        && (bestLegalLonger == null || IsCanonicalPromotionCandidateBetter(candidate, bestLegalLonger)))
                        bestLegalLonger = candidate;
                }
                List<CanonicalExecutionCandidate> syntheticTopN = BuildSyntheticTopNHorizonCandidates(session, current, testnetClient);
                for (int i = 0; i < syntheticTopN.Count; i++)
                {
                    CanonicalExecutionCandidate synthetic = syntheticTopN[i];
                    if (synthetic == null || !synthetic.HasCandidate)
                        continue;
                    if (bestLonger == null || IsCanonicalPromotionCandidateBetter(synthetic, bestLonger))
                        bestLonger = synthetic;
                    if (IsCanonicalPromotionLegal(synthetic)
                        && synthetic.LegalProfitScore > current.LegalProfitScore
                        && (bestLegalLonger == null || IsCanonicalPromotionCandidateBetter(synthetic, bestLegalLonger)))
                        bestLegalLonger = synthetic;
                }

                if (bestLonger != null)
                {
                    current.Top2Horizon = bestLonger.Horizon;
                    current.Top2Score = bestLonger.LegalProfitScore;
                    current.BestTop2Mtc = bestLonger.MoveToCostRatio;
                }

                if (bestLegalLonger != null)
                {
                    bestLegalLonger.Top1Score = current.LegalProfitScore;
                    bestLegalLonger.Top2Score = bestLegalLonger.LegalProfitScore;
                    bestLegalLonger.Top2Horizon = bestLonger == null ? bestLegalLonger.Horizon : bestLonger.Horizon;
                    bestLegalLonger.BestTop2Mtc = bestLonger == null ? bestLegalLonger.MoveToCostRatio : bestLonger.MoveToCostRatio;
                    bestLegalLonger.PromotionDecision = "PROMOTED_LONGER_HORIZON";
                    bestLegalLonger.PromotionBlocker = "NONE";
                    bestLegalLonger.SelectedHorizonReason = "LONGER_HORIZON_LEGAL_PROFIT_SCORE";
                    return bestLegalLonger;
                }

                current.PromotionDecision = "PROMOTION_BLOCKED";
                current.PromotionBlocker = BuildCanonicalPromotionBlocker(bestLonger);
                current.SelectedHorizonReason = "KEEP_CURRENT_PROMOTION_BLOCKED";
                if (!string.Equals(current.PromotionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    current.Blocker = current.PromotionBlocker;
                    current.BlockerDetail = BuildCanonicalPromotionBlockerDetail(bestLonger, current.PromotionBlocker);
                    current.NextAction = "PROMOTE_OR_ROTATE_HORIZON";
                    current.IsExecutable = false;
                    current.Mode = "REPAIR_TARGET";
                }
                return current;
            }

            private static void ApplyCanonicalOpportunityMetadata(CanonicalExecutionCandidate candidate, int opportunityCount, int executableCount, string decision, string nextTarget, string bestBlocker, decimal bestMtc, decimal bestTop2Mtc)
            {
                if (candidate == null)
                    return;
                candidate.GlobalOpportunityCandidateCount = opportunityCount;
                candidate.LegalExecutableCandidateCount = executableCount;
                candidate.OpportunityRotationDecision = FirstNonNone(decision, "UNKNOWN");
                candidate.NextOpportunityTarget = FirstNonNone(nextTarget, "NONE");
                candidate.BestOpportunityBlocker = FirstNonNone(bestBlocker, candidate.Blocker, "NONE");
                candidate.BestOpportunityMtc = bestMtc;
                candidate.BestTop2Mtc = bestTop2Mtc;
                candidate.OosRotationRank = Math.Max(0, opportunityCount - executableCount);
            }

            private static CanonicalExecutionCandidate ApplyCanonicalPolicyAllowedSelection(CanonicalExecutionCandidate selected, List<CanonicalExecutionCandidate> evaluatedCandidates)
            {
                if (selected == null || !selected.HasCandidate || evaluatedCandidates == null || evaluatedCandidates.Count <= 0)
                    return selected;
                int allowed = 0;
                int blocked = 0;
                CanonicalExecutionCandidate bestAllowed = null;
                CanonicalExecutionCandidate bestBlocked = null;
                for (int i = 0; i < evaluatedCandidates.Count; i++)
                {
                    CanonicalExecutionCandidate candidate = evaluatedCandidates[i];
                    if (candidate == null || !candidate.HasCandidate)
                        continue;
                    bool policyAllowed = IsPolicyAllowedCanonicalCandidate(candidate);
                    if (policyAllowed)
                    {
                        allowed++;
                        if (bestAllowed == null || IsCanonicalExecutionCandidateBetter(candidate, bestAllowed))
                            bestAllowed = candidate;
                    }
                    else
                    {
                        blocked++;
                        if (bestBlocked == null || IsCanonicalExecutionCandidateBetter(candidate, bestBlocked))
                            bestBlocked = candidate;
                    }
                }
                CanonicalExecutionCandidate result = selected;
                bool demoted = false;
                if (allowed > 0 && !IsPolicyAllowedCanonicalCandidate(selected) && bestAllowed != null)
                {
                    result = bestAllowed;
                    demoted = true;
                }
                else if (allowed <= 0 && bestBlocked != null)
                {
                    result = bestBlocked;
                    result.IsExecutable = false;
                    result.Blocker = "NO_POLICY_ALLOWED_CANDIDATE";
                    result.BlockerDetail = "NO_POLICY_ALLOWED_CANDIDATE:top=" + SafeRuntimeToken(result.Key) + ":policy=" + SafeRuntimeToken(result.PolicyVerdict);
                    result.NextAction = "WAIT_POLICY_ALLOWED_EDGE_OR_REFRESH_UNIVERSE";
                    result.Mode = "REPAIR_TARGET";
                    result.Qty = 0m;
                    result.ComputedQty = 0m;
                    result.ComputedSizeUsdt = 0m;
                    demoted = true;
                }
                result.PolicyAllowedCandidateCount = allowed;
                result.PolicyBlockedCandidateCount = blocked;
                result.PolicyDemotionApplied = demoted;
                result.PolicyRotationTarget = BuildPolicyRotationTarget(bestAllowed, result);
                return result;
            }

            private static void ApplyCanonicalSideCourtHotLane(CanonicalExecutionCandidate candidate, string[] rankedRows)
            {
                if (candidate == null || rankedRows == null)
                    return;
                candidate.SideCourtVerdict = "SIDE_COURT_NOT_REQUIRED";
                bool needsCourt = string.Equals(candidate.Oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    || candidate.SideGap > 0m
                    || FirstNonNone(candidate.RepairNextAction, string.Empty).IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!needsCourt)
                    return;
                var inputs = new List<SideCourtInput>();
                SideCourtInput current = null;
                for (int i = 0; i < rankedRows.Length; i++)
                {
                    string row = SafeText(rankedRows[i], string.Empty);
                    int eq = row.IndexOf('=');
                    string body = eq >= 0 ? row.Substring(eq + 1) : row;
                    if (string.IsNullOrWhiteSpace(body))
                        continue;
                    SideCourtInput input = BuildCanonicalSideCourtInput(body);
                    if (input == null)
                        continue;
                    if (string.Equals(input.Symbol, candidate.Symbol, StringComparison.OrdinalIgnoreCase))
                        inputs.Add(input);
                    if (string.Equals(input.EdgeId, candidate.Key, StringComparison.OrdinalIgnoreCase))
                        current = input;
                }
                if (current == null)
                    current = BuildCanonicalSideCourtInput(candidate.Row);
                if (current == null)
                    return;
                try
                {
                    var service = new SideStabilityCourtService();
                    SideCourtResult court = service.Evaluate(current, inputs);
                    if (court == null)
                        return;
                    candidate.SideCourtVerdict = FirstNonNone(court.SideCourtVerdict, "SIDE_COURT_REQUIRED");
                    candidate.RepairNextAction = FirstNonNone(court.NextSideAction, candidate.RepairNextAction, "RUN_SIDE_STABILITY_COURT");
                    if (IsCanonicalFailedSideCourtVerdict(candidate.SideCourtVerdict))
                    {
                        candidate.RepairRoot = candidate.SideCourtVerdict;
                        candidate.SideCourtDemoted = true;
                        candidate.CycleDemoted = true;
                        candidate.SideCourtDemotionReason = "FAILED_SIDE_COURT_" + SafeRuntimeToken(candidate.SideCourtVerdict);
                        candidate.CycleDemotionReason = candidate.SideCourtDemotionReason;
                        candidate.RepairNextAction = "ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE";
                    }
                    if (IsCanonicalStableSideCourtVerdict(court.SideCourtVerdict))
                    {
                        OosPriorityResult oos = BuildCanonicalSideStableOosResult(candidate, court);
                        if (oos != null)
                        {
                            candidate.Oos = FirstNonNone(oos.OosStatus, candidate.Oos);
                            candidate.RepairRoot = FirstNonNone(oos.OosFinality, candidate.RepairRoot);
                            candidate.RepairNextAction = FirstNonNone(oos.NextAction, oos.NextOosAction, candidate.RepairNextAction);
                            candidate.DataReady = oos.DataReady;
                        }
                    }
                }
                catch
                {
                    candidate.SideCourtVerdict = "SIDE_COURT_EVALUATION_FAILED";
                    candidate.RepairNextAction = "RUN_SIDE_STABILITY_COURT";
                }
            }

            private static CanonicalExecutionCandidate ApplyCanonicalSmartOpportunitySelection(ExecutionSessionState session, CanonicalExecutionCandidate selected, List<CanonicalExecutionCandidate> evaluatedCandidates, UnifiedExchangeClient testnetClient)
            {
                if (selected == null || !selected.HasCandidate || evaluatedCandidates == null || evaluatedCandidates.Count <= 0)
                    return selected;
                if (string.Equals(selected.Blocker, "NO_POLICY_ALLOWED_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyCanonicalOpportunityMetadata(selected, evaluatedCandidates.Count, 0, "NO_POLICY_ALLOWED_CANDIDATE", "NONE", selected.Blocker, selected.MoveToCostRatio, 0m);
                    ApplyEdgeFactoryMetadata(selected, new List<EdgeFactoryEvaluation>(), "NO_POLICY_ALLOWED_CANDIDATE");
                    return selected;
                }

                var resolved = new List<CanonicalExecutionCandidate>();
                CanonicalExecutionCandidate bestExecutable = null;
                CanonicalExecutionCandidate bestOosPassRepair = null;
                CanonicalExecutionCandidate bestNoOosRepair = null;
                CanonicalExecutionCandidate bestSideCourtDemoted = null;
                CanonicalExecutionCandidate bestCostDemoted = null;
                int opportunityCount = 0;
                int executableCount = 0;
                int sideCourtDemotedCount = 0;
                int cycleDemotedCount = 0;
                decimal bestTop2Mtc = 0m;

                for (int i = 0; i < evaluatedCandidates.Count; i++)
                {
                    CanonicalExecutionCandidate candidate = evaluatedCandidates[i];
                    if (!IsPolicyAllowedCanonicalCandidate(candidate))
                        continue;
                    opportunityCount++;
                    CanonicalExecutionCandidate resolvedCandidate = ApplyCanonicalHorizonPromotion(session, candidate, evaluatedCandidates, testnetClient);
                    if (resolvedCandidate == null || !resolvedCandidate.HasCandidate)
                        continue;
                    resolvedCandidate.PolicyAllowedCandidateCount = selected.PolicyAllowedCandidateCount;
                    resolvedCandidate.PolicyBlockedCandidateCount = selected.PolicyBlockedCandidateCount;
                    resolvedCandidate.PolicyDemotionApplied = selected.PolicyDemotionApplied;
                    resolvedCandidate.PolicyRotationTarget = FirstNonNone(selected.PolicyRotationTarget, resolvedCandidate.Key);
                    resolved.Add(resolvedCandidate);
                    if (resolvedCandidate.BestTop2Mtc > 0m)
                        bestTop2Mtc = Math.Max(bestTop2Mtc, resolvedCandidate.BestTop2Mtc);
                    if (IsCanonicalCycleDemoted(resolvedCandidate))
                    {
                        cycleDemotedCount++;
                        if (IsCanonicalSideCourtDemoted(resolvedCandidate))
                            sideCourtDemotedCount++;
                        if (IsCanonicalCostDemoted(resolvedCandidate)
                            && (bestCostDemoted == null || IsCanonicalExecutionCandidateBetter(resolvedCandidate, bestCostDemoted)))
                            bestCostDemoted = resolvedCandidate;
                        if (bestSideCourtDemoted == null || IsCanonicalExecutionCandidateBetter(resolvedCandidate, bestSideCourtDemoted))
                            bestSideCourtDemoted = resolvedCandidate;
                        continue;
                    }

                    if (string.Equals(resolvedCandidate.Blocker, "NONE", StringComparison.OrdinalIgnoreCase) && resolvedCandidate.IsExecutable)
                    {
                        executableCount++;
                        if (bestExecutable == null || IsCanonicalOpportunityBetter(resolvedCandidate, bestExecutable))
                            bestExecutable = resolvedCandidate;
                        continue;
                    }

                    if (IsOosPassForLegal(resolvedCandidate.Oos))
                    {
                        if (bestOosPassRepair == null || IsCanonicalOpportunityBetter(resolvedCandidate, bestOosPassRepair))
                            bestOosPassRepair = resolvedCandidate;
                    }
                    else
                    {
                        if (bestNoOosRepair == null || IsCanonicalExecutionCandidateBetter(resolvedCandidate, bestNoOosRepair))
                            bestNoOosRepair = resolvedCandidate;
                    }
                }

                List<EdgeFactoryEvaluation> edgeFactoryEvaluations = BuildEdgeFactoryEvaluations(resolved);
                CanonicalExecutionCandidate edgeFactoryLegalWinner = SelectEdgeFactoryLegalWinner(edgeFactoryEvaluations);
                int edgeFactoryLegalCount = CountEdgeFactoryLegalCandidates(edgeFactoryEvaluations);
                if (edgeFactoryLegalCount > executableCount)
                    executableCount = edgeFactoryLegalCount;
                if (edgeFactoryLegalWinner != null
                    && (bestExecutable == null || IsCanonicalOpportunityBetter(edgeFactoryLegalWinner, bestExecutable)))
                    bestExecutable = edgeFactoryLegalWinner;

                if (bestExecutable != null)
                {
                    ApplyCanonicalOpportunityMetadata(bestExecutable, opportunityCount, executableCount, "SELECTED_LEGAL_EXECUTABLE_OPPORTUNITY", BuildNextOpportunityTarget(resolved, bestExecutable), "NONE", bestExecutable.MoveToCostRatio, bestTop2Mtc);
                    ApplyEdgeFactoryMetadata(bestExecutable, edgeFactoryEvaluations, "LEGAL_CANDIDATE_FOUND");
                    return bestExecutable;
                }

                if (bestOosPassRepair != null)
                {
                    string originalBlocker = FirstNonNone(bestOosPassRepair.Blocker, "NO_LEGAL_EXECUTABLE_CANDIDATE");
                    decimal originalMtc = bestOosPassRepair.MoveToCostRatio;
                    bestOosPassRepair.IsExecutable = false;
                    bestOosPassRepair.Mode = "REPAIR_TARGET";
                    bestOosPassRepair.Blocker = "NO_LEGAL_EXECUTABLE_CANDIDATE";
                    bestOosPassRepair.BlockerDetail = "NO_LEGAL_EXECUTABLE_CANDIDATE:best=" + SafeRuntimeToken(bestOosPassRepair.Key)
                        + ":best_blocker=" + SafeRuntimeToken(originalBlocker)
                        + ":best_mtc=" + FormatRuntimeDecimal(originalMtc, 4)
                        + ":best_top2_mtc=" + FormatRuntimeDecimal(bestTop2Mtc, 4);
                    bestOosPassRepair.NextAction = "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
                    bestOosPassRepair.PromotionDecision = FirstNonNone(bestOosPassRepair.PromotionDecision, "GLOBAL_OPPORTUNITY_NO_LEGAL_EXECUTABLE");
                    if (string.Equals(bestOosPassRepair.PromotionDecision, "KEEP_SELECTED_HORIZON", StringComparison.OrdinalIgnoreCase))
                        bestOosPassRepair.PromotionDecision = "GLOBAL_OPPORTUNITY_NO_LEGAL_EXECUTABLE";
                    ApplyCanonicalOpportunityMetadata(bestOosPassRepair, opportunityCount, executableCount, "NO_LEGAL_EXECUTABLE_CANDIDATE", BuildNextOpportunityTarget(resolved, bestOosPassRepair), originalBlocker, originalMtc, bestTop2Mtc);
                    ApplyEdgeFactoryMetadata(bestOosPassRepair, edgeFactoryEvaluations, "NO_LEGAL_CANDIDATE");
                    return bestOosPassRepair;
                }

                if (bestNoOosRepair != null)
                {
                    ApplyCanonicalOpportunityMetadata(bestNoOosRepair, opportunityCount, executableCount, "NO_OOS_PASS_REPAIR_TARGET", BuildNextActiveOpportunityTarget(resolved, bestNoOosRepair), FirstNonNone(bestNoOosRepair.Blocker, "OOS_NOT_VALIDATED"), bestNoOosRepair.MoveToCostRatio, bestTop2Mtc);
                    ApplyEdgeFactoryMetadata(bestNoOosRepair, edgeFactoryEvaluations, "NO_LEGAL_CANDIDATE");
                    return bestNoOosRepair;
                }

                if (bestCostDemoted != null && cycleDemotedCount > 0 && sideCourtDemotedCount <= 0)
                {
                    bestCostDemoted.IsExecutable = false;
                    bestCostDemoted.Mode = "REPAIR_TARGET";
                    bestCostDemoted.Blocker = "NO_COST_ELIGIBLE_CANDIDATE";
                    bestCostDemoted.BlockerDetail = "ALL_COST_TARGETS_DEMOTED:top_demoted=" + SafeRuntimeToken(bestCostDemoted.Key)
                        + ":cycle_cost_demote_reason=" + SafeRuntimeToken(FirstNonNone(bestCostDemoted.CycleCostDemotionReason, bestCostDemoted.CostGrossBlocker, "COST_OBJECT_INCOMPLETE"))
                        + ":cost_repair_path=" + SafeRuntimeToken(FirstNonNone(bestCostDemoted.CostRepairPath, "FIX_COST_FACTORY"))
                        + ":demoted_count=" + cycleDemotedCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string noCostNextAction = BuildNoCostEligibleNextAction(bestCostDemoted);
                    bestCostDemoted.NextAction = noCostNextAction;
                    bestCostDemoted.RepairNextAction = noCostNextAction;
                    bestCostDemoted.Qty = 0m;
                    bestCostDemoted.ComputedQty = 0m;
                    bestCostDemoted.ComputedSizeUsdt = 0m;
                    ApplyCanonicalOpportunityMetadata(bestCostDemoted, opportunityCount, executableCount, "ALL_COST_TARGETS_DEMOTED", "NONE", bestCostDemoted.Blocker, bestCostDemoted.MoveToCostRatio, bestTop2Mtc);
                    ApplyEdgeFactoryMetadata(bestCostDemoted, edgeFactoryEvaluations, "NO_LEGAL_CANDIDATE");
                    return bestCostDemoted;
                }

                if (bestSideCourtDemoted != null && cycleDemotedCount > 0)
                {
                    if (bestCostDemoted != null)
                    {
                        bestCostDemoted.IsExecutable = false;
                        bestCostDemoted.Mode = "REPAIR_TARGET";
                        bestCostDemoted.Blocker = "NO_COST_ELIGIBLE_CANDIDATE";
                        bestCostDemoted.BlockerDetail = "ALL_COST_TARGETS_DEMOTED:top_demoted=" + SafeRuntimeToken(bestCostDemoted.Key)
                            + ":cycle_cost_demote_reason=" + SafeRuntimeToken(FirstNonNone(bestCostDemoted.CycleCostDemotionReason, bestCostDemoted.CostGrossBlocker, "COST_OBJECT_INCOMPLETE"))
                            + ":demoted_count=" + cycleDemotedCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        string noCostNextAction = BuildNoCostEligibleNextAction(bestCostDemoted);
                        bestCostDemoted.NextAction = noCostNextAction;
                        bestCostDemoted.RepairNextAction = noCostNextAction;
                        bestCostDemoted.Qty = 0m;
                        bestCostDemoted.ComputedQty = 0m;
                        bestCostDemoted.ComputedSizeUsdt = 0m;
                        ApplyCanonicalOpportunityMetadata(bestCostDemoted, opportunityCount, executableCount, "ALL_COST_TARGETS_DEMOTED", "NONE", bestCostDemoted.Blocker, bestCostDemoted.MoveToCostRatio, bestTop2Mtc);
                        ApplyEdgeFactoryMetadata(bestCostDemoted, edgeFactoryEvaluations, "NO_LEGAL_CANDIDATE");
                        return bestCostDemoted;
                    }
                    bestSideCourtDemoted.IsExecutable = false;
                    bestSideCourtDemoted.Mode = "REPAIR_TARGET";
                    bestSideCourtDemoted.Blocker = "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE";
                    bestSideCourtDemoted.BlockerDetail = "ALL_OOS_REPAIR_TARGETS_DEMOTED:top_demoted=" + SafeRuntimeToken(bestSideCourtDemoted.Key)
                        + ":side_court_verdict=" + SafeRuntimeToken(bestSideCourtDemoted.SideCourtVerdict)
                        + ":cycle_demote_reason=" + SafeRuntimeToken(FirstNonNone(bestSideCourtDemoted.CycleDemotionReason, "NONE"))
                        + ":demoted_count=" + cycleDemotedCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    bestSideCourtDemoted.NextAction = "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
                    bestSideCourtDemoted.RepairNextAction = "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
                    bestSideCourtDemoted.Qty = 0m;
                    bestSideCourtDemoted.ComputedQty = 0m;
                    bestSideCourtDemoted.ComputedSizeUsdt = 0m;
                    ApplyCanonicalOpportunityMetadata(bestSideCourtDemoted, opportunityCount, executableCount, "ALL_OOS_REPAIR_TARGETS_DEMOTED", "NONE", bestSideCourtDemoted.Blocker, bestSideCourtDemoted.MoveToCostRatio, bestTop2Mtc);
                    ApplyEdgeFactoryMetadata(bestSideCourtDemoted, edgeFactoryEvaluations, "NO_LEGAL_CANDIDATE");
                    return bestSideCourtDemoted;
                }

                ApplyCanonicalOpportunityMetadata(selected, opportunityCount, executableCount, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", "NONE", FirstNonNone(selected.Blocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE"), selected.MoveToCostRatio, bestTop2Mtc);
                ApplyEdgeFactoryMetadata(selected, edgeFactoryEvaluations, "NO_LEGAL_CANDIDATE");
                return selected;
            }

            private static void ApplyPublishedCanonicalFallbackTruth(ExecutionSessionState session, CanonicalExecutionCandidate candidate)
            {
                if (session == null || candidate == null || !candidate.HasCandidate)
                    return;
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                string card = SafeText(session.DecisionCardTruth, string.Empty);
                string publishedKey = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.CanonicalExecutionKey),
                    ExtractDecisionTruthValue(card, "canonical_execution_candidate"),
                    "NONE");
                if (!string.Equals(publishedKey, candidate.Key, StringComparison.OrdinalIgnoreCase))
                    return;

                decimal publishedQty = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.CanonicalComputedQty),
                    ExtractDecisionTruthValue(card, "qty"),
                    "0"), 0m);
                decimal publishedSize = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.CanonicalComputedSizeUsdt),
                    ExtractDecisionTruthValue(card, "size_usdt"),
                    "0"), 0m);
                string publishedSizingSource = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.CanonicalSizingSource),
                    ExtractDecisionTruthValue(card, "filter_source"),
                    "NONE");
                if (publishedQty > 0m && publishedSize > 0m)
                {
                    candidate.Qty = publishedQty;
                    candidate.ComputedQty = publishedQty;
                    candidate.ComputedSizeUsdt = publishedSize;
                    candidate.SizingBlocker = "NONE";
                    candidate.SizingEvidenceSource = FirstNonNone(publishedSizingSource, "PUBLISHED_CANONICAL_SIZE_FALLBACK");
                }

                decimal publishedBid = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.BookBidPrice),
                    ExtractDecisionTruthValue(card, "bid"),
                    "0"), 0m);
                decimal publishedAsk = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.BookAskPrice),
                    ExtractDecisionTruthValue(card, "ask"),
                    "0"), 0m);
                decimal publishedEntry = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.EntryLimitPrice),
                    ExtractDecisionTruthValue(card, "entry_limit_price"),
                    "0"), 0m);
                decimal publishedReference = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.EntryReferencePrice),
                    ExtractDecisionTruthValue(card, "entry_reference_price"),
                    "0"), 0m);
                string publishedBookSource = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.CanonicalBookSource),
                    ExtractDecisionTruthValue(card, "book_source"),
                    ExtractDecisionTruthValue(card, "price_source"),
                    "PUBLISHED_CANONICAL_BOOK_FALLBACK");
                if (publishedBid > 0m && publishedAsk > 0m && publishedBid < publishedAsk)
                {
                    candidate.Bid = publishedBid;
                    candidate.Ask = publishedAsk;
                    if (publishedEntry > 0m)
                        candidate.EntryLimitPrice = publishedEntry;
                    if (publishedReference > 0m)
                        candidate.EntryReferencePrice = publishedReference;
                    if (candidate.EntryReferencePrice <= 0m)
                        candidate.EntryReferencePrice = string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? publishedBid : publishedAsk;
                    if (candidate.EntryLimitPrice <= 0m)
                        candidate.EntryLimitPrice = string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? publishedAsk : publishedBid;
                    candidate.PriceVerdict = "PRICE_REFERENCE_OK";
                    candidate.BookEvidenceSource = publishedBookSource;
                }
            }

            private static string[] BuildCanonicalExpandedCandidateRows(ExecutionSessionState session, string ranked)
            {
                var rows = new List<string>();
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] rankedRows = SafeText(ranked, string.Empty).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < rankedRows.Length && rows.Count < 24; i++)
                    AddCanonicalCandidatePoolRow(rows, keys, rankedRows[i]);
                AddCanonicalCandidatePoolBoard(rows, keys, session == null ? null : session.OosNearPassQueue, "OOS_NEAR_PASS_QUEUE");
                AddCanonicalCandidatePoolBoard(rows, keys, session == null ? null : session.OosNearPassRepairBoard, "OOS_NEAR_PASS_REPAIR");
                AddCanonicalCandidatePoolBoard(rows, keys, session == null ? null : session.SideCourtExecutionQueue, "SIDE_COURT_EXECUTION_QUEUE");
                AddCanonicalCandidatePoolBoard(rows, keys, session == null ? null : session.EventStrengthQueueBoard, "EVENT_STRENGTH_QUEUE");
                AddCanonicalCandidatePoolBoard(rows, keys, session == null ? null : session.OosFailDistributionBoard, "OOS_FAIL_DISTRIBUTION");
                AddCanonicalCandidatePoolBoard(rows, keys, session == null ? null : session.OosPassGapBoard, "OOS_PASS_GAP");
                AddCanonicalCandidatePoolBoard(rows, keys, session == null ? null : session.OosPassDryGateBoard, "OOS_PASS_DRY_GATE");
                AddCanonicalCandidatePoolBoard(rows, keys, session == null ? null : session.OosPassLowCostBoard, "OOS_PASS_LOW_COST");
                return rows.ToArray();
            }

            private static string BuildCanonicalPromotionBlocker(CanonicalExecutionCandidate top2)
            {
                if (top2 == null || !top2.HasCandidate)
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_NO_EVALUABLE_TOP2";
                if (!IsOosPassForLegal(top2.Oos) && !IsCanonicalTestnetLightOosReady(top2))
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_OOS";
                string unit = FirstNonNone(top2.ComputedUnitVerdict, top2.UnitVerdict, "UNKNOWN");
                if (!string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase))
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_UNIT";
                if (top2.PriceVerdict.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0 || !top2.BookReady)
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_PRICE_BOOK";
                if (top2.ComputedSizeUsdt <= 0m || top2.ComputedQty <= 0m)
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_RISK_SIZE";
                if (IsExactCostGrossBlocker(top2.CostGrossBlocker)
                    || IsExactCostGrossBlocker(top2.Blocker))
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_COST";
                if (top2.MoveToCostRatio < MinFullyLoadedMoveToCostRatio)
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_MTC";
                if (top2.ExpectedNetBps <= 0m)
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_NET";
                if (top2.MakerVerdict.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_MAKER";
                if (top2.LegalProfitScore <= 0m)
                    return "PROMOTE_LONGER_HORIZON_BLOCKED_BY_SCORE";
                return "NONE";
            }

            private static string BuildCanonicalPromotionBlockerDetail(CanonicalExecutionCandidate top2, string blocker)
            {
                if (top2 == null || !top2.HasCandidate)
                    return blocker;
                return blocker
                    + ":top2=" + SafeRuntimeToken(top2.Key)
                    + ":oos=" + SafeRuntimeToken(FirstNonNone(top2.Oos, "UNKNOWN"))
                    + ":oos_action=" + SafeRuntimeToken(BuildCanonicalPromotionOosAction(top2, blocker))
                    + ":demotion_or_rescue=" + SafeRuntimeToken(BuildCanonicalPromotionDemotionOrRescue(top2, blocker))
                    + ":hot_oos=" + top2.HotOosEligible.ToString().ToLowerInvariant()
                    + ":hot_oos_verdict=" + SafeRuntimeToken(FirstNonNone(top2.HotOosVerdict, "NONE"))
                    + ":testnet_oos_lane=" + SafeRuntimeToken(top2.TestnetLightOosEligible ? "LIGHT_ALLOWED" : "FULL_OOS_REQUIRED")
                    + ":testnet_oos_verdict=" + SafeRuntimeToken(FirstNonNone(top2.TestnetLightOosVerdict, "OOS_TESTNET_LIGHT_NOT_EVALUATED"))
                    + ":unit=" + SafeRuntimeToken(FirstNonNone(top2.ComputedUnitVerdict, top2.UnitVerdict, "UNKNOWN"))
                    + ":cost=" + SafeRuntimeToken(FirstNonNone(top2.CostGrossBlocker, "NONE"))
                    + ":component=" + SafeRuntimeToken(FirstNonNone(top2.CostDominantComponent, "UNKNOWN"))
                    + ":mtc=" + FormatRuntimeDecimal(top2.MoveToCostRatio, 4)
                    + ":net=" + FormatRuntimeDecimal(top2.ExpectedNetBps, 4)
                    + ":score=" + FormatRuntimeDecimal(top2.LegalProfitScore, 4);
            }

            private static decimal BuildCanonicalSampleCountMissing(string body)
            {
                string sample = FirstNonNone(ExtractDelimitedValue(body, "oos_samples"), "NONE");
                if (string.Equals(sample, "NONE", StringComparison.OrdinalIgnoreCase))
                    return 0m;
                int historical = BuildCanonicalSlashInt(sample, "h");
                int train = BuildCanonicalSlashInt(sample, "t");
                int validation = BuildCanonicalSlashInt(sample, "v");
                int oos = BuildCanonicalSlashInt(sample, "o");
                int recent = BuildCanonicalSlashInt(sample, "r");
                int regime = BuildCanonicalSlashInt(sample, "g");
                int missing = Math.Max(0, 30 - historical)
                    + Math.Max(0, 3 - validation)
                    + Math.Max(0, 8 - oos)
                    + Math.Max(0, 5 - recent)
                    + Math.Max(0, 3 - regime);
                if (historical <= 0 && train <= 0 && validation <= 0 && oos <= 0 && recent <= 0 && regime <= 0)
                    return 0m;
                return missing;
            }

            private static SideCourtInput BuildCanonicalSideCourtInput(string body)
            {
                if (string.IsNullOrWhiteSpace(body))
                    return null;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                string symbol;
                string side;
                string horizon;
                SplitRejectKey(key, out symbol, out side, out horizon);
                return new SideCourtInput
                {
                    EdgeId = key,
                    Symbol = symbol,
                    Side = NormalizeDecisionSide(side),
                    Horizon = NormalizeDecisionHorizon(horizon),
                    MoveToCostRatio = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m),
                    EdgeScore = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "edge_score"), ExtractDelimitedValue(body, "score"), "0"), 0m),
                    FullyLoadedNet = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m),
                    OosEdge = BuildCanonicalSlashDecimal(FirstNonNone(ExtractDelimitedValue(body, "oos_edge"), "NONE"), "oos"),
                    RecentEdge = BuildCanonicalSlashDecimal(FirstNonNone(ExtractDelimitedValue(body, "oos_edge"), "NONE"), "recent"),
                    RegimeEdge = BuildCanonicalSlashDecimal(FirstNonNone(ExtractDelimitedValue(body, "oos_edge"), "NONE"), "regime"),
                    CrossWindowConsistency = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "consistency"), ExtractDelimitedValue(body, "cross_window_consistency"), "0"), 0m),
                    OosPassMargin = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "pass_gap"), "0"), 0m) * -1m,
                    OosStatus = FirstNonNone(ExtractDelimitedValue(body, "oos"), "OOS_NOT_VALIDATED"),
                    SideStability = FirstNonNone(ExtractDelimitedValue(body, "side_stability"), "SIDE_UNSTABLE"),
                    CurrentBlocker = FirstNonNone(ExtractDelimitedValue(body, "blocker"), ExtractDelimitedValue(body, "oos"), "OOS_NOT_VALIDATED"),
                    ExecutionFeasible = ExtractDelimitedValue(body, "packet_maker_precheck").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0
                        || ExtractDelimitedValue(body, "maker").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0
                };
            }

            private static OosPriorityResult BuildCanonicalSideStableOosResult(CanonicalExecutionCandidate candidate, SideCourtResult court)
            {
                if (candidate == null)
                    return null;
                var res = new OosPriorityResult();
                res.OosStatus = "OOS_PASS";
                res.OosSubtype = "OOS_PASS";
                res.OosPassMargin = 1.0m;
                res.SideStability = "STABLE";
                res.Blocker = "NONE";
                return res;
            }

            private static decimal BuildCanonicalSlashDecimal(string bundle, string key)
            {
                if (string.IsNullOrWhiteSpace(bundle) || string.IsNullOrWhiteSpace(key))
                    return 0m;
                string needle = key + "=";
                string[] parts = bundle.Split(new[] { '/', '|', ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i].Trim();
                    if (part.StartsWith(needle, StringComparison.OrdinalIgnoreCase))
                        return ParseDecimal(part.Substring(needle.Length), 0m);
                }
                return 0m;
            }

            private static int BuildCanonicalSlashInt(string bundle, string key)
            {
                decimal value = BuildCanonicalSlashDecimal(bundle, key);
                if (value <= 0m)
                    return 0;
                return (int)Math.Round(value, 0);
            }

            private static string BuildNextActiveOpportunityTarget(List<CanonicalExecutionCandidate> candidates, CanonicalExecutionCandidate selected)
            {
                if (candidates == null || candidates.Count <= 0)
                    return "NONE";
                CanonicalExecutionCandidate next = null;
                for (int i = 0; i < candidates.Count; i++)
                {
                    CanonicalExecutionCandidate candidate = candidates[i];
                    if (candidate == null || !candidate.HasCandidate)
                        continue;
                    if (selected != null && string.Equals(candidate.Key, selected.Key, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (IsCanonicalCycleDemoted(candidate))
                        continue;
                    if (next == null || IsCanonicalOpportunityBetter(candidate, next))
                        next = candidate;
                }
                return next == null || !next.HasCandidate ? "NONE" : next.Key;
            }

            private static string BuildNextOpportunityTarget(List<CanonicalExecutionCandidate> candidates, CanonicalExecutionCandidate selected)
            {
                if (candidates == null || candidates.Count <= 0)
                    return "NONE";
                CanonicalExecutionCandidate next = null;
                for (int i = 0; i < candidates.Count; i++)
                {
                    CanonicalExecutionCandidate candidate = candidates[i];
                    if (candidate == null || !candidate.HasCandidate)
                        continue;
                    if (selected != null && string.Equals(candidate.Key, selected.Key, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (IsCanonicalCycleDemoted(candidate))
                        continue;
                    if (next == null || IsCanonicalOpportunityBetter(candidate, next))
                        next = candidate;
                }
                return next == null || !next.HasCandidate ? "NONE" : next.Key;
            }

            private static string BuildPolicyRotationTarget(CanonicalExecutionCandidate bestAllowed, CanonicalExecutionCandidate selected)
            {
                if (bestAllowed != null && bestAllowed.HasCandidate)
                    return bestAllowed.Key;
                if (selected != null && selected.HasCandidate && IsPolicyAllowedCanonicalCandidate(selected))
                    return selected.Key;
                return "NONE";
            }

            private static bool IsCanonicalCandidatePoolKey(string key)
            {
                string symbol;
                string side;
                string horizon;
                SplitRejectKey(FirstNonNone(key, "NONE"), out symbol, out side, out horizon);
                return IsAsciiUsdtExecutableSymbol(symbol)
                    && (string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                    && !string.Equals(NormalizeDecisionHorizon(horizon), "NONE", StringComparison.OrdinalIgnoreCase);
            }

            private static bool IsCanonicalCostDemoted(CanonicalExecutionCandidate candidate)
            {
                if (candidate == null || !candidate.HasCandidate)
                    return false;
                string reasonBundle = FirstNonNone(candidate.CycleDemotionReason, "NONE")
                    + "|" + FirstNonNone(candidate.CycleCostDemotionReason, "NONE")
                    + "|" + FirstNonNone(candidate.CostDominantComponent, "NONE")
                    + "|" + FirstNonNone(candidate.CostRepairPath, "NONE");
                return IsExactCostGrossBlocker(candidate.CostGrossBlocker)
                    || IsExactCostGrossBlocker(candidate.Blocker)
                    || reasonBundle.IndexOf("COST_FAIL_", StringComparison.OrdinalIgnoreCase) >= 0
                    || reasonBundle.IndexOf("EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase) >= 0
                    || reasonBundle.IndexOf("WAIT_SPREAD_COMPRESSION", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            private static bool IsCanonicalExecutionCandidateBetter(CanonicalExecutionCandidate candidate, CanonicalExecutionCandidate current)
            {
                if (candidate == null)
                    return false;
                if (current == null || !current.HasCandidate)
                    return true;
                if (candidate.IsExecutable != current.IsExecutable)
                    return candidate.IsExecutable;
                bool candidateOosPass = IsOosPassForLegal(candidate.Oos);
                bool currentOosPass = IsOosPassForLegal(current.Oos);
                if (!candidate.IsExecutable && candidateOosPass != currentOosPass)
                    return candidateOosPass;
                if (!candidate.IsExecutable && candidateOosPass && currentOosPass)
                {
                    int repairComparison = candidate.RepairScore.CompareTo(current.RepairScore);
                    if (repairComparison != 0)
                        return repairComparison > 0;
                }
                if (!candidate.IsExecutable && !candidateOosPass && !currentOosPass)
                {
                    int repairComparison = candidate.RepairScore.CompareTo(current.RepairScore);
                    if (repairComparison != 0)
                        return repairComparison > 0;
                }
                int comparison = candidate.LegalProfitScore.CompareTo(current.LegalProfitScore);
                if (comparison != 0)
                    return comparison > 0;
                comparison = candidate.ExpectedNetBpsPerHour.CompareTo(current.ExpectedNetBpsPerHour);
                if (comparison != 0)
                    return comparison > 0;
                comparison = candidate.MakerFillProbability.CompareTo(current.MakerFillProbability);
                if (comparison != 0)
                    return comparison > 0;
                comparison = current.CostGapBps.CompareTo(candidate.CostGapBps);
                if (comparison != 0)
                    return comparison > 0;
                return string.Compare(candidate.Key, current.Key, StringComparison.OrdinalIgnoreCase) < 0;
            }

            private static bool IsCanonicalOpportunityBetter(CanonicalExecutionCandidate candidate, CanonicalExecutionCandidate current)
            {
                if (candidate == null || !candidate.HasCandidate)
                    return false;
                if (current == null || !current.HasCandidate)
                    return true;
                if (candidate.IsExecutable != current.IsExecutable)
                    return candidate.IsExecutable;
                int comparison = candidate.LegalProfitScore.CompareTo(current.LegalProfitScore);
                if (comparison != 0)
                    return comparison > 0;
                comparison = candidate.MoveToCostRatio.CompareTo(current.MoveToCostRatio);
                if (comparison != 0)
                    return comparison > 0;
                comparison = candidate.ExpectedNetBpsPerHour.CompareTo(current.ExpectedNetBpsPerHour);
                if (comparison != 0)
                    return comparison > 0;
                comparison = candidate.MakerFillProbability.CompareTo(current.MakerFillProbability);
                if (comparison != 0)
                    return comparison > 0;
                comparison = current.CostGapBps.CompareTo(candidate.CostGapBps);
                if (comparison != 0)
                    return comparison > 0;
                return string.Compare(candidate.Key, current.Key, StringComparison.OrdinalIgnoreCase) < 0;
            }

            private static bool IsCanonicalPromotionLegal(CanonicalExecutionCandidate candidate)
            {
                if (candidate == null || !candidate.HasCandidate)
                    return false;
                return string.Equals(candidate.Blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && (IsOosPassForLegal(candidate.Oos) || IsCanonicalTestnetLightOosReady(candidate))
                    && string.Equals(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN"), "OK", StringComparison.OrdinalIgnoreCase)
                    && candidate.ComputedSizeUsdt > 0m
                    && candidate.ComputedQty > 0m
                    && candidate.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio
                    && candidate.ExpectedNetBps > 0m
                    && candidate.BookReady
                    && candidate.MakerVerdict.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            internal static CanonicalExecutionCandidate ResolveCanonicalExecutionCandidate(ExecutionSessionState session, UnifiedExchangeClient testnetClient)
            {
                return ResolveCanonicalExecutionCandidate(session, testnetClient, null);
            }

            internal static CanonicalExecutionCandidate ResolveCanonicalExecutionCandidate(ExecutionSessionState session, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                var best = new CanonicalExecutionCandidate
                {
                    HasCandidate = false,
                    IsExecutable = false,
                    Key = "NONE",
                    Row = "NONE",
                    Symbol = "NONE",
                    Side = "NO_TRADE",
                    Horizon = "NONE",
                    Route = "USDT_MAKER",
                    Oos = "UNKNOWN",
                    UnitVerdict = "UNKNOWN",
                    PriceVerdict = "UNKNOWN",
                    MakerVerdict = "UNKNOWN",
                    PolicyVerdict = "UNKNOWN",
                    SizingBlocker = "NONE",
                    SizingEvidenceSource = "NONE",
                    BookEvidenceSource = "NONE",
                    Blocker = "NO_LEGAL_TESTNET_PROOF_SLOT",
                    BlockerDetail = "NO_CANDIDATE",
                    NextAction = "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT",
                    Mode = "NONE",
                    RepairLane = "NONE",
                    RepairRoot = "NO_CANDIDATE",
                    RepairNextAction = "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT",
                    SideCourtVerdict = "SIDE_COURT_NOT_REQUIRED",
                    SideCourtDemotionReason = "NONE",
                    HotOosVerdict = "NONE",
                    TestnetLightOosVerdict = "OOS_TESTNET_LIGHT_NOT_EVALUATED",
                    TestnetLightOosBlocker = "NO_CANDIDATE",
                    CycleDemotionReason = "NONE",
                    FloorGapDriver = "UNKNOWN",
                    FastestCleanProofPath = "WAIT_FOR_CLEAN_TESTNET_PROOF",
                    Top2Horizon = "NONE",
                    PromotionDecision = "NO_CANDIDATE",
                    PromotionBlocker = "NO_CANDIDATE",
                    SelectedHorizonReason = "NO_CANDIDATE",
                    PolicyRotationTarget = "NONE",
                    OpportunityRotationDecision = "NO_CANDIDATE",
                    NextOpportunityTarget = "NONE",
                    BestOpportunityBlocker = "NO_CANDIDATE",
                    BookReady = false,
                    DataReady = false
                };
                string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
                string[] rows = BuildCanonicalExpandedCandidateRows(session, ranked);
                var evaluatedCandidates = new List<CanonicalExecutionCandidate>();
                for (int i = 0; i < rows.Length; i++)
                {
                    string row = SafeText(rows[i], string.Empty);
                    int eq = row.IndexOf('=');
                    string body = eq >= 0 ? row.Substring(eq + 1) : row;
                    string key = body;
                    int pipe = key.IndexOf('|');
                    if (pipe >= 0)
                        key = key.Substring(0, pipe);
                    string symbol;
                    string side;
                    string horizon;
                    SplitRejectKey(key, out symbol, out side, out horizon);
                    string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                    if (IsOosPassForLegal(oos))
                        best.OosPassCount++;
                    string root = FirstNonNone(ExtractDelimitedValue(body, "packet_root"), ExtractDelimitedValue(body, "root"), ExtractDelimitedValue(body, "final"), oos);
                    string repair = FirstNonNone(ExtractDelimitedValue(body, "repair_action"), ExtractDelimitedValue(body, "next_oos_action"), ExtractDelimitedValue(body, "next"), ExtractDelimitedValue(body, "cost_action"), BuildOosRepairAction(oos, root, ExtractDelimitedValue(body, "oos_missing"), "NONE"));
                    string lane = FirstNonNone(ExtractDelimitedValue(body, "speed_lane"), ExtractDelimitedValue(body, "lane"), "UNKNOWN");
                    string priceVerdict = FirstNonNone(ExtractDelimitedValue(body, "packet_price_status"), ExtractDelimitedValue(body, "price"), "UNKNOWN");
                    string makerVerdict = FirstNonNone(ExtractDelimitedValue(body, "packet_maker_precheck"), ExtractDelimitedValue(body, "maker"), "UNKNOWN");
                    string unitVerdict = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), "UNKNOWN");
                    decimal missingSamples = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "missing_samples"), "0"), 0m);
                    if (missingSamples <= 0m)
                        missingSamples = BuildCanonicalSampleCountMissing(body);

                    var candidate = new CanonicalExecutionCandidate
                    {
                        HasCandidate = true,
                        Key = key,
                        Row = body,
                        Symbol = SafeText(symbol, "NONE").Trim().ToUpperInvariant(),
                        Side = NormalizeDecisionSide(side),
                        Horizon = NormalizeDecisionHorizon(horizon),
                        Route = "USDT_MAKER",
                        Oos = oos,
                        UnitVerdict = unitVerdict,
                        PriceVerdict = priceVerdict,
                        MakerVerdict = makerVerdict,
                        SizingBlocker = "NONE",
                        SizingEvidenceSource = "NONE",
                        BookEvidenceSource = "NONE",
                        ExpectedMoveBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_selected_expected_move_bps"), ExtractDelimitedValue(body, "move_bps"), ExtractDelimitedValue(body, "expected_move_bps"), "0"), 0m),
                        ExpectedNetBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m),
                        MoveToCostRatio = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m),
                        CostGapBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m),
                        TargetCostBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_target_cost_bps"), ExtractDelimitedValue(body, "target_cost_bps"), "0"), 0m),
                        RequiredMoveBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_required_move_bps"), ExtractDelimitedValue(body, "required_move_bps"), "0"), 0m),
                        MakerFillProbability = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_maker_fill_probability"), ExtractDelimitedValue(body, "maker_fill_probability"), ExtractDelimitedValue(body, "fill_prob"), "1.0000"), 1m),
                        Confidence = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "confidence"), ExtractDelimitedValue(body, "packet_confidence"), "0.5000"), 0.5m),
                        RepairLane = lane,
                        RepairRoot = root,
                        RepairNextAction = repair,
                        Top2Horizon = "NONE",
                        PromotionDecision = "KEEP_SELECTED_HORIZON",
                        PromotionBlocker = "NONE",
                        SelectedHorizonReason = "CANONICAL_LEGAL_PROFIT_SCORE",
                        HotOosVerdict = "NONE",
                        TestnetLightOosVerdict = "OOS_TESTNET_LIGHT_NOT_EVALUATED",
                        TestnetLightOosBlocker = "NONE",
                        CycleDemotionReason = "NONE",
                        FloorGapDriver = "UNKNOWN",
                        FastestCleanProofPath = "WAIT_FOR_OOS_CONFIRMED_CLEAN_PROOF",
                        SideCourtDemotionReason = "NONE",
                        PolicyRotationTarget = "NONE",
                        NearPassScore = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "oos_near_pass_score"), "0"), 0m),
                        PassGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "pass_gap"), "999999"), 999999m),
                        MissingSamples = missingSamples,
                        SideGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "side_gap"), "0"), 0m),
                        RegimeGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "regime_gap"), "0"), 0m),
                        HorizonGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "horizon_gap"), "0"), 0m),
                        EventStrength = BuildCandidateEventStrength(body),
                        OosPassCount = best.OosPassCount
                    };
                    ApplyCanonicalComputedCostTruth(session, candidate, body, oos, testnetClient, mainnetReadOnlyClient);
                    ApplyPublishedCanonicalFallbackTruth(session, candidate);
                    if (testnetClient != null && candidate.EntryLimitPrice > 0m)
                        HydrateCanonicalExecutionCandidateSizing(candidate, testnetClient);
                    candidate.ExpectedNetBpsPerHour = BuildExpectedNetBpsPerHour(candidate.ExpectedNetBps, candidate.Horizon);
                    candidate.HorizonRiskPenalty = BuildHorizonRiskPenalty(candidate.Horizon, candidate.MoveToCostRatio);
                    candidate.PolicyVerdict = BuildRuntimePolicyVerdict(candidate.Symbol);
                    candidate.BookReady = BuildCanonicalBookReady(candidate);
                    candidate.DataReady = !string.Equals(candidate.Oos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase) && candidate.MissingSamples <= 0m;
                    candidate.HorizonOosStability = BuildCanonicalHorizonOosStability(candidate);
                    candidate.SignalDecayPenalty = BuildCanonicalSignalDecayPenalty(candidate);
                    candidate.FloorGapDriver = BuildCanonicalFloorGapDriver(candidate);
                    candidate.FastestCleanProofPath = BuildCanonicalFastestCleanProofPath(candidate);
                    candidate.LegalProfitScore = BuildCanonicalLegalProfitScore(candidate);
                    ApplyCanonicalHotOosLane(candidate);
                    ApplyCanonicalTestnetLightOosLane(candidate);
                    ApplyCanonicalCycleDemotion(candidate);
                    ApplyCanonicalSideCourtHotLane(candidate, rows);
                    ApplyCanonicalCycleDemotion(candidate);
                    candidate.FloorGapDriver = BuildCanonicalFloorGapDriver(candidate);
                    candidate.FastestCleanProofPath = BuildCanonicalFastestCleanProofPath(candidate);
                    candidate.Blocker = BuildCanonicalExecutionCandidateBlocker(candidate, testnetClient);
                    candidate.BlockerDetail = BuildCanonicalExecutionBlockerDetail(candidate);
                    candidate.NextAction = BuildCanonicalExecutionNextAction(candidate);
                    candidate.IsExecutable = string.Equals(candidate.Blocker, "NONE", StringComparison.OrdinalIgnoreCase);
                    if (candidate.IsExecutable)
                        HydrateCanonicalExecutionCandidateSizing(candidate, testnetClient);
                    if (candidate.IsExecutable && candidate.Qty <= 0m)
                    {
                        candidate.IsExecutable = false;
                        candidate.Blocker = "TESTNET_POSITION_SIZE_ZERO";
                        candidate.BlockerDetail = "RISK_SIZE_ZERO";
                        candidate.NextAction = "FIX_TESTNET_BUDGET";
                    }
                    candidate.Mode = candidate.IsExecutable ? "EXECUTION_CANDIDATE" : "REPAIR_TARGET";
                    if (string.IsNullOrWhiteSpace(candidate.RepairNextAction) || string.Equals(candidate.RepairNextAction, "NONE", StringComparison.OrdinalIgnoreCase))
                        candidate.RepairNextAction = candidate.NextAction;
                    candidate.RepairScore = BuildCanonicalRepairScore(candidate);
                    evaluatedCandidates.Add(candidate);

                    if (!best.HasCandidate || IsCanonicalExecutionCandidateBetter(candidate, best))
                        best = candidate;
                }
                best = ApplyCanonicalPolicyAllowedSelection(best, evaluatedCandidates);
                best = ApplyCanonicalSmartOpportunitySelection(session, best, evaluatedCandidates, testnetClient);
                return best;
            }

            private static bool ShouldAttemptCanonicalHorizonPromotion(CanonicalExecutionCandidate candidate)
            {
                if (candidate == null || !candidate.HasCandidate)
                    return false;
                if (!IsShortCostHorizon(candidate.Horizon))
                    return false;
                if (string.Equals(candidate.Blocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (string.Equals(candidate.Blocker, "UNIT_VERDICT_NOT_OK", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (IsExactCostGrossBlocker(candidate.Blocker)
                    || IsExactCostGrossBlocker(candidate.CostGrossBlocker))
                    return true;
                string unit = FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN");
                return !string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(unit, "UNKNOWN", StringComparison.OrdinalIgnoreCase);
            }

            private static string BuildNoCostEligibleNextAction(CanonicalExecutionCandidate candidate)
            {
                string blocker = SafeText(candidate == null ? null : candidate.CostGrossBlocker, string.Empty);
                string reason = SafeText(candidate == null ? null : candidate.CycleCostDemotionReason, string.Empty);
                string component = SafeText(candidate == null ? null : candidate.CostDominantComponent, string.Empty);
                string repair = SafeText(candidate == null ? null : candidate.CostRepairPath, string.Empty);
                string bundle = blocker + "|" + reason + "|" + component + "|" + repair;
                if (bundle.IndexOf("WAIT_SPREAD_COMPRESSION", StringComparison.OrdinalIgnoreCase) >= 0
                    || bundle.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
                return "FIX_COST_FACTORY";
            }

            private static void ApplyEdgeFactoryMetadata(CanonicalExecutionCandidate candidate, List<EdgeFactoryEvaluation> evaluations, string race)
            {
                if (candidate == null)
                    return;
                candidate.EdgeFactoryCandidates = evaluations == null ? 0 : evaluations.Count;
                candidate.EdgeFactoryRows = BuildEdgeFactoryRowsText(evaluations);
                candidate.LegalCandidateRace = FirstNonNone(race, "UNKNOWN");
                candidate.TopNHorizonCount = 7;
                candidate.SelectedLegalHorizon = candidate.IsExecutable && string.Equals(FirstNonNone(candidate.Blocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    ? FirstNonNone(candidate.Horizon, "NONE")
                    : "NONE";
                candidate.EdgeFactoryRank = 0;
                if (evaluations == null)
                    return;
                for (int i = 0; i < evaluations.Count; i++)
                {
                    EdgeFactoryEvaluation evaluation = evaluations[i];
                    if (evaluation == null)
                        continue;
                    if (string.Equals(evaluation.Key, candidate.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        candidate.EdgeFactoryRank = evaluation.Rank;
                        return;
                    }
                }
            }

            private static string BuildEdgeFactoryCostPrefilterVerdict(CanonicalExecutionCandidate candidate, EdgeFactoryEvaluation evaluation)
            {
                if (candidate == null)
                    return "COST_PREFILTER_REJECT_NULL_CANDIDATE";
                if (!IsPolicyAllowedCanonicalCandidate(candidate))
                    return "COST_PREFILTER_REJECT_POLICY";
                if (!candidate.BookReady && candidate.Bid <= 0m && candidate.Ask <= 0m)
                    return "COST_PREFILTER_WAIT_BOOK_FILTER";
                if (candidate.ComputedSizeUsdt <= 0m || candidate.ComputedQty <= 0m)
                    return "COST_PREFILTER_WAIT_RISK_SIZE";
                string blocker = FirstNonNone(candidate.CostGrossBlocker, evaluation == null ? null : evaluation.CostBlocker, candidate.Blocker, "NONE");
                bool numericCostPass = candidate.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio
                    && candidate.ExpectedNetBps > 0m
                    && candidate.CostGapBps <= 0m;
                if (string.Equals(blocker, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                    && candidate.SpreadTargetBps > 0m
                    && candidate.SpreadNowBps > 0m
                    && candidate.SpreadNowBps <= candidate.SpreadTargetBps)
                {
                    if (numericCostPass)
                        return "COST_PREFILTER_PASS_SCOPED_SANITY";
                    return "COST_PREFILTER_REBUILD_SCOPED_SPREAD_TRUTH";
                }
                if ((string.Equals(blocker, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                        || blocker.IndexOf("INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0)
                    && (candidate.BookReady || candidate.Bid > 0m || candidate.Ask > 0m)
                    && candidate.ComputedSizeUsdt > 0m
                    && candidate.ComputedQty > 0m)
                    return "REBUILD_SCOPED_COST_TRUTH";
                if ((string.Equals(blocker, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase)
                        || blocker.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                    && (candidate.BookReady || candidate.Bid > 0m || candidate.Ask > 0m))
                    return "REBUILD_SCOPED_COST_TRUTH";
                if (IsExactCostGrossBlocker(blocker))
                    return "FAST_COST_REJECT_" + CompactTruthToken(blocker, 40);
                if (blocker.IndexOf("INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "COST_PREFILTER_WAIT_INCOMPLETE";
                if (blocker.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "COST_PREFILTER_WAIT_STALE";
                if (candidate.ExpectedNetBps <= 0m)
                    return "COST_PREFILTER_REJECT_EXPECTED_NET_NOT_POSITIVE";
                if (candidate.MoveToCostRatio < MinFullyLoadedMoveToCostRatio)
                    return "COST_PREFILTER_REJECT_MTC_BELOW_PRIORITY";
                return "COST_PREFILTER_PASS";
            }

            private static int BuildEdgeFactoryCostReadinessTier(EdgeFactoryEvaluation evaluation)
            {
                if (evaluation == null)
                    return 0;
                if (IsEdgeFactoryLegalEvaluation(evaluation))
                    return 100;
                string prefilter = FirstNonNone(evaluation.CostPrefilterVerdict, "UNKNOWN");
                string spread = FirstNonNone(evaluation.SpreadCompressionState, "UNKNOWN");
                if (prefilter.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 80;
                if (spread.IndexOf("COMPRESSED_READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 75;
                if (spread.IndexOf("NEAR_TARGET", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 65;
                if (prefilter.IndexOf("REBUILD_SCOPED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 55;
                if (spread.IndexOf("WAIT_SPREAD_COMPRESSION", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 40;
                if (prefilter.IndexOf("FAST_COST_REJECT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 20;
                return 10;
            }

            private static EdgeFactoryEvaluation BuildEdgeFactoryEvaluation(CanonicalExecutionCandidate candidate)
            {
                var evaluation = new EdgeFactoryEvaluation();
                evaluation.Candidate = candidate;
                evaluation.Key = candidate == null ? "NONE" : FirstNonNone(candidate.Key, "NONE");
                evaluation.Symbol = candidate == null ? "NONE" : FirstNonNone(candidate.Symbol, "NONE");
                evaluation.Side = candidate == null ? "NONE" : FirstNonNone(candidate.Side, "NONE");
                evaluation.Horizon = candidate == null ? "NONE" : FirstNonNone(candidate.Horizon, "NONE");
                if (candidate == null)
                {
                    evaluation.FinalBlocker = "NO_LEGAL_CANDIDATE";
                    evaluation.NextAction = "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE";
                    evaluation.DemotionReason = "NULL_CANDIDATE";
                    return evaluation;
                }
                evaluation.PolicyVerdict = FirstNonNone(candidate.PolicyVerdict, "UNKNOWN");
                evaluation.OosVerdict = FirstNonNone(candidate.Oos, "UNKNOWN");
                evaluation.UnitVerdict = FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN");
                evaluation.BookStatus = BuildCanonicalBookStatus(candidate);
                evaluation.FilterStatus = BuildCanonicalFilterStatus(candidate);
                evaluation.SizeUsdt = candidate.ComputedSizeUsdt;
                evaluation.Qty = candidate.ComputedQty;
                evaluation.CostBlocker = FirstNonNone(candidate.CostGrossBlocker, "NONE");
                evaluation.CostComponent = FirstNonNone(candidate.CostDominantComponent, "UNKNOWN");
                evaluation.CostRepairPath = FirstNonNone(candidate.CostRepairPath, BuildCostRepairPathFromBlocker(evaluation.CostBlocker, evaluation.CostComponent));
                evaluation.Mtc = candidate.MoveToCostRatio;
                evaluation.ExpectedNetBps = candidate.ExpectedNetBps;
                evaluation.MakerPrecheck = FirstNonNone(candidate.MakerVerdict, "UNKNOWN");
                evaluation.FinalBlocker = FirstNonNone(candidate.Blocker, "NO_LEGAL_CANDIDATE");
                evaluation.NextAction = BuildCanonicalAuthoritativeNextAction(evaluation.FinalBlocker, FirstNonNone(candidate.NextAction, BuildCanonicalExecutionNextAction(candidate)), candidate.Horizon);
                evaluation.DemotionReason = FirstNonNone(candidate.CycleCostDemotionReason, candidate.CycleDemotionReason, candidate.SideCourtDemotionReason, "NONE");
                evaluation.Score = BuildEdgeFactoryScore(candidate);
                evaluation.CostPrefilterVerdict = BuildEdgeFactoryCostPrefilterVerdict(candidate, evaluation);
                evaluation.SpreadCompressionState = BuildEdgeFactorySpreadCompressionState(candidate, evaluation);
                evaluation.CostReadinessTier = BuildEdgeFactoryCostReadinessTier(evaluation);
                evaluation.LiquidityFirstScore = BuildEdgeFactoryLiquidityFirstScore(candidate, evaluation);
                evaluation.SlowGate = BuildEdgeFactorySlowGate(candidate, evaluation);
                evaluation.TerminalSink = BuildEdgeFactoryTerminalSink(evaluation);
                evaluation.GateLatencyMs = BuildEdgeFactoryGateLatencyMs(evaluation);
                evaluation.RadarSignature = BuildEdgeFactoryRadarSignature(evaluation);
                evaluation.WhatOpensTradeNext = BuildEdgeFactoryWhatOpensTradeNext(evaluation);
                return evaluation;
            }

            private static List<EdgeFactoryEvaluation> BuildEdgeFactoryEvaluations(List<CanonicalExecutionCandidate> candidates)
            {
                var evaluations = new List<EdgeFactoryEvaluation>();
                if (candidates == null || candidates.Count <= 0)
                    return evaluations;
                for (int i = 0; i < candidates.Count; i++)
                {
                    CanonicalExecutionCandidate candidate = candidates[i];
                    if (candidate == null || !candidate.HasCandidate)
                        continue;
                    evaluations.Add(BuildEdgeFactoryEvaluation(candidate));
                }
                evaluations.Sort(delegate(EdgeFactoryEvaluation left, EdgeFactoryEvaluation right)
                {
                    bool leftLegal = IsEdgeFactoryLegalEvaluation(left);
                    bool rightLegal = IsEdgeFactoryLegalEvaluation(right);
                    if (leftLegal != rightLegal)
                        return leftLegal ? -1 : 1;
                    int comparison = right.CostReadinessTier.CompareTo(left.CostReadinessTier);
                    if (comparison != 0)
                        return comparison;
                    comparison = right.LiquidityFirstScore.CompareTo(left.LiquidityFirstScore);
                    if (comparison != 0)
                        return comparison;
                    comparison = right.Score.CompareTo(left.Score);
                    if (comparison != 0)
                        return comparison;
                    comparison = right.Mtc.CompareTo(left.Mtc);
                    if (comparison != 0)
                        return comparison;
                    comparison = right.ExpectedNetBps.CompareTo(left.ExpectedNetBps);
                    if (comparison != 0)
                        return comparison;
                    comparison = right.SizeUsdt.CompareTo(left.SizeUsdt);
                    if (comparison != 0)
                        return comparison;
                    return string.Compare(left.Key, right.Key, StringComparison.OrdinalIgnoreCase);
                });
                for (int i = 0; i < evaluations.Count; i++)
                    evaluations[i].Rank = i + 1;
                int costValidRank = 0;
                for (int i = 0; i < evaluations.Count; i++)
                {
                    if (evaluations[i] == null)
                        continue;
                    if (FirstNonNone(evaluations[i].CostPrefilterVerdict, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        costValidRank++;
                        evaluations[i].CostValidRank = costValidRank;
                    }
                    else
                    {
                        evaluations[i].CostValidRank = 0;
                    }
                }
                return evaluations;
            }

            private static string BuildEdgeFactoryGateLatencyMs(EdgeFactoryEvaluation evaluation)
            {
                if (evaluation == null)
                    return "60000";
                string sink = FirstNonNone(evaluation.TerminalSink, "NO_TERMINAL_SINK");
                if (string.Equals(sink, "ORDER_READY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(sink, "HISTORY_CARD_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    return "60000";
                string gate = FirstNonNone(evaluation.SlowGate, "candidate").ToLowerInvariant();
                if (string.Equals(gate, "candidate", StringComparison.OrdinalIgnoreCase))
                    return "3000";
                if (string.Equals(gate, "policy", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(gate, "book_filter", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(gate, "size_qty", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(gate, "cost", StringComparison.OrdinalIgnoreCase))
                    return "10000";
                if (string.Equals(gate, "mtc", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(gate, "net", StringComparison.OrdinalIgnoreCase))
                    return "25000";
                if (string.Equals(gate, "oos", StringComparison.OrdinalIgnoreCase)
                    || gate.IndexOf("side", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "45000";
                return "60000";
            }

            private static decimal BuildEdgeFactoryLiquidityFirstScore(CanonicalExecutionCandidate candidate, EdgeFactoryEvaluation evaluation)
            {
                if (candidate == null)
                    return 0m;
                decimal score = 0m;
                decimal spreadNow = Math.Max(0m, candidate.SpreadNowBps);
                decimal spreadTarget = Math.Max(0m, candidate.SpreadTargetBps);
                if (spreadNow > 0m)
                    score += Math.Max(0m, MaxFullyLoadedEntrySpreadBps - Math.Min(MaxFullyLoadedEntrySpreadBps, spreadNow));
                if (spreadTarget > 0m && spreadNow > 0m)
                {
                    decimal ratio = spreadNow / spreadTarget;
                    if (ratio <= 1.0000m)
                        score += 20m;
                    else if (ratio <= 1.2500m)
                        score += 12m;
                    else if (ratio <= 2.0000m)
                        score += 4m;
                }
                if (candidate.CostGapBps <= 0m)
                    score += 20m;
                else
                    score -= Math.Min(20m, Math.Max(0m, candidate.CostGapBps));
                if (candidate.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio)
                    score += 12m;
                else if (candidate.MoveToCostRatio > 0m)
                    score += Math.Max(0m, candidate.MoveToCostRatio);
                if (candidate.ExpectedNetBps > 0m)
                    score += Math.Min(20m, candidate.ExpectedNetBps / 5m);
                if (IsMajorLiquidSymbol(candidate.Symbol))
                    score += 8m;
                if (candidate.Symbol != null && candidate.Symbol.IndexOf("1000", StringComparison.OrdinalIgnoreCase) >= 0)
                    score -= 15m;
                string prefilter = FirstNonNone(evaluation == null ? null : evaluation.CostPrefilterVerdict, "UNKNOWN");
                if (prefilter.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 15m;
                return Math.Round(score, 4);
            }

            private static string BuildEdgeFactoryOwnerVisibility(EdgeFactoryEvaluation evaluation)
            {
                if (evaluation == null)
                    return "ANALYTICS_ONLY";
                string sink = FirstNonNone(evaluation.TerminalSink, "NO_TERMINAL_SINK");
                if (string.Equals(sink, "ORDER_READY", StringComparison.OrdinalIgnoreCase))
                    return "OWNER_ACTIVE";
                if (string.Equals(sink, "NO_TERMINAL_SINK", StringComparison.OrdinalIgnoreCase))
                    return "OWNER_ACTIVE_UNDER_60S";
                return "ANALYTICS_ONLY";
            }

            private static string BuildEdgeFactoryRadarSignature(EdgeFactoryEvaluation evaluation)
            {
                if (evaluation == null)
                    return "NONE_NONE_NONE_NONE";
                string raw = FirstNonNone(evaluation.Symbol, "NONE")
                    + "_" + FirstNonNone(evaluation.Side, "NONE")
                    + "_" + FirstNonNone(evaluation.Horizon, "NONE")
                    + "_" + FirstNonNone(evaluation.FinalBlocker, evaluation.CostBlocker, "NONE");
                return CompactTruthToken(raw.Replace('|', '_').Replace(',', '_').Replace('=', '_').Replace('~', '_'), 72);
            }

            private static string BuildEdgeFactoryRowsText(List<EdgeFactoryEvaluation> evaluations)
            {
                if (evaluations == null || evaluations.Count <= 0)
                    return "NONE";
                List<string> rows = new List<string>();
                int limit = Math.Min(5, evaluations.Count);
                for (int i = 0; i < limit; i++)
                {
                    EdgeFactoryEvaluation evaluation = evaluations[i];
                    if (evaluation == null)
                        continue;
                    string row = "r" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.Key, "NONE"), 40))
                        + ",score=" + FormatRuntimeDecimal(evaluation.Score, 2)
                        + ",oos=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.OosVerdict, "UNKNOWN"), 28))
                        + ",unit=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.UnitVerdict, "UNKNOWN"), 24))
                        + ",book=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.BookStatus, "UNKNOWN"), 24))
                        + ",filter=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.FilterStatus, "UNKNOWN"), 28))
                        + ",mtc=" + FormatRuntimeDecimal(evaluation.Mtc, 2)
                        + ",net=" + FormatRuntimeDecimal(evaluation.ExpectedNetBps, 2)
                        + ",cost=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.CostBlocker, "NONE"), 28))
                        + ",cost_prefilter=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.CostPrefilterVerdict, "UNKNOWN"), 42))
                        + ",cost_repair_path=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.CostRepairPath, "NONE"), 42))
                        + ",cost_valid_rank=" + evaluation.CostValidRank.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",cost_readiness_tier=" + evaluation.CostReadinessTier.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",liquidity_first_score=" + FormatRuntimeDecimal(evaluation.LiquidityFirstScore, 4)
                        + ",spread_compression_state=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.SpreadCompressionState, "UNKNOWN"), 34))
                        + ",maker=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.MakerPrecheck, "UNKNOWN"), 24))
                        + ",blocker=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.FinalBlocker, "NONE"), 32))
                        + ",next=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.NextAction, "NONE"), 32))
                        + ",slow_gate=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.SlowGate, "NONE"), 24))
                        + ",terminal_sink=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.TerminalSink, "NO_TERMINAL_SINK"), 28))
                        + ",terminalization_action=" + SafeRuntimeToken(CompactTruthToken(BuildEdgeFactoryTerminalizationAction(evaluation), 38))
                        + ",what_opens_trade_next=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.WhatOpensTradeNext, "NONE"), 48))
                        + ",owner_visibility=" + SafeRuntimeToken(CompactTruthToken(BuildEdgeFactoryOwnerVisibility(evaluation), 24))
                        + ",gate_latency_ms=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.GateLatencyMs, "not_recorded"), 18))
                        + ",radar_signature=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(evaluation.RadarSignature, "NONE"), 48));
                    rows.Add(row);
                }
                if (rows.Count <= 0)
                    return "NONE";
                return CompactTruthToken(string.Join("~", rows.ToArray()), 900);
            }

            private static decimal BuildEdgeFactoryScore(CanonicalExecutionCandidate candidate)
            {
                if (candidate == null || !candidate.HasCandidate)
                    return decimal.MinValue;
                decimal baseScore = candidate.LegalProfitScore;
                if (baseScore == 0m)
                {
                    decimal fill = candidate.MakerFillProbability > 0m ? candidate.MakerFillProbability : 1m;
                    decimal confidence = candidate.Confidence > 0m ? candidate.Confidence : 1m;
                    decimal stability = candidate.HorizonOosStability > 0m ? candidate.HorizonOosStability : 1m;
                    baseScore = (candidate.ExpectedNetBps * fill * confidence * stability)
                        - Math.Max(0m, candidate.CostGapBps)
                        - Math.Max(0m, candidate.SignalDecayPenalty)
                        - Math.Max(0m, candidate.HorizonRiskPenalty);
                }
                if (string.Equals(candidate.Blocker, "NONE", StringComparison.OrdinalIgnoreCase) && candidate.IsExecutable)
                    baseScore += 1000000m;
                if (IsOosPassForLegal(candidate.Oos))
                    baseScore += 10000m;
                if (string.Equals(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN"), "OK", StringComparison.OrdinalIgnoreCase))
                    baseScore += 1500m;
                if (candidate.BookReady)
                    baseScore += 1000m;
                if (candidate.ComputedSizeUsdt > 0m && candidate.ComputedQty > 0m)
                    baseScore += 1000m;
                if (candidate.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio)
                    baseScore += 1000m;
                if (candidate.ExpectedNetBps > 0m)
                    baseScore += 1000m;
                if (FirstNonNone(candidate.MakerVerdict, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0)
                    baseScore += 1000m;
                if (IsCanonicalCycleDemoted(candidate))
                    baseScore -= 500000m;
                if (IsExactCostGrossBlocker(candidate.Blocker) || IsExactCostGrossBlocker(candidate.CostGrossBlocker))
                    baseScore -= 50000m;
                if (!IsPolicyAllowedCanonicalCandidate(candidate))
                    baseScore -= 1000000m;
                return Math.Round(baseScore, 4);
            }

            private static string BuildEdgeFactorySlowGate(CanonicalExecutionCandidate candidate, EdgeFactoryEvaluation evaluation)
            {
                if (candidate == null)
                    return "candidate";
                if (!IsPolicyAllowedCanonicalCandidate(candidate))
                    return "policy";
                if (!IsOosPassForLegal(candidate.Oos))
                    return "oos";
                if (!string.Equals(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN"), "OK", StringComparison.OrdinalIgnoreCase))
                    return "unit";
                if (!candidate.BookReady && candidate.Bid <= 0m && candidate.Ask <= 0m)
                    return "book_filter";
                if (candidate.ComputedSizeUsdt <= 0m || candidate.ComputedQty <= 0m)
                    return "size_qty";
                if (IsExactCostGrossBlocker(candidate.CostGrossBlocker) || IsExactCostGrossBlocker(candidate.Blocker))
                    return "cost";
                if (candidate.MoveToCostRatio < MinFullyLoadedMoveToCostRatio)
                    return "mtc";
                if (candidate.ExpectedNetBps <= 0m)
                    return "net";
                if (FirstNonNone(candidate.MakerVerdict, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                    return "maker_precheck";
                if (evaluation != null && !string.Equals(FirstNonNone(evaluation.FinalBlocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                    return "exact_card_match";
                return "NONE";
            }

            private static string BuildEdgeFactorySpreadCompressionState(CanonicalExecutionCandidate candidate, EdgeFactoryEvaluation evaluation)
            {
                if (candidate == null)
                    return "SPREAD_NOT_EVALUATED";
                string blocker = FirstNonNone(candidate.CostGrossBlocker, evaluation == null ? null : evaluation.CostBlocker, candidate.Blocker, "NONE");
                bool scopedPass = candidate.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio
                    && candidate.ExpectedNetBps > 0m
                    && candidate.CostGapBps <= 0m;
                if (candidate.SpreadTargetBps > 0m && candidate.SpreadNowBps > 0m)
                {
                    decimal ratio = candidate.SpreadNowBps / candidate.SpreadTargetBps;
                    if (ratio <= 1.0000m && scopedPass)
                        return "SPREAD_COMPRESSED_READY";
                    if (ratio <= 1.0000m)
                        return "SPREAD_COMPRESSED_REBUILD_SCOPED_COST";
                    if (ratio <= 1.2500m)
                        return "SPREAD_NEAR_TARGET_RECHECK_5S";
                    if (ratio <= 2.0000m)
                        return "WAIT_SPREAD_COMPRESSION";
                    if (blocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "SPREAD_WIDE_ROTATE_LOW_SPREAD_SYMBOL";
                }
                if (blocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (candidate.SpreadTargetBps > 0m && candidate.SpreadNowBps > 0m && candidate.SpreadNowBps <= candidate.SpreadTargetBps)
                        return "SPREAD_COMPRESSED_READY";
                    if (candidate.SpreadNowBps > 0m || candidate.SpreadTargetBps > 0m)
                        return "WAIT_SPREAD_COMPRESSION";
                    return "SPREAD_SCOPE_MISSING";
                }
                if (FirstNonNone(evaluation == null ? null : evaluation.CostPrefilterVerdict, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SPREAD_OK";
                return "NOT_SPREAD_BLOCKED";
            }

            private static string BuildEdgeFactoryTerminalSink(EdgeFactoryEvaluation evaluation)
            {
                if (evaluation == null)
                    return "NO_TERMINAL_SINK";
                if (IsEdgeFactoryLegalEvaluation(evaluation))
                    return "ORDER_READY";
                string blocker = FirstNonNone(evaluation.FinalBlocker, "NONE");
                if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(blocker, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(blocker, "IN_PROCESS", StringComparison.OrdinalIgnoreCase))
                    return "HISTORY_CARD_BLOCKED";
                return "NO_TERMINAL_SINK";
            }

            private static string BuildEdgeFactoryTerminalizationAction(EdgeFactoryEvaluation evaluation)
            {
                if (evaluation == null)
                    return "NO_EVALUATION";
                string sink = FirstNonNone(evaluation.TerminalSink, "NO_TERMINAL_SINK");
                if (string.Equals(sink, "ORDER_READY", StringComparison.OrdinalIgnoreCase))
                    return "RUN_FAST_MAKER_TESTNET_PILOT";
                if (string.Equals(sink, "HISTORY_CARD_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    return "WRITE_TERMINAL_BLOCKED_HISTORY";
                return "KEEP_ACTIVE_UNDER_60S_OR_DEMOTE";
            }

            private static string BuildEdgeFactoryWhatOpensTradeNext(EdgeFactoryEvaluation evaluation)
            {
                if (evaluation == null)
                    return "NO_EVALUATION";
                if (IsEdgeFactoryLegalEvaluation(evaluation))
                    return "RUN_FAST_MAKER_TESTNET_PILOT";
                string prefilter = FirstNonNone(evaluation.CostPrefilterVerdict, "UNKNOWN");
                string blocker = FirstNonNone(evaluation.FinalBlocker, evaluation.CostBlocker, "NONE");
                string repair = FirstNonNone(evaluation.CostRepairPath, "NONE");
                string spread = FirstNonNone(evaluation.SpreadCompressionState, "UNKNOWN");
                if (prefilter.IndexOf("REBUILD_SCOPED", StringComparison.OrdinalIgnoreCase) >= 0
                    || repair.IndexOf("REBUILD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "REBUILD_SCOPED_COST_AND_EXPECTED_NET_MODEL";
                if (prefilter.IndexOf("FAST_COST_REJECT", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (spread.IndexOf("COMPRESSION", StringComparison.OrdinalIgnoreCase) >= 0
                        || blocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "WAIT_SPREAD_COMPRESSION_OR_ROTATE_LOW_SPREAD_SYMBOL";
                    if (blocker.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
                    if (blocker.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "REQUIRE_LARGER_MOVE_OR_LONGER_HORIZON";
                    return "WRITE_TERMINAL_BLOCKED_HISTORY";
                }
                if (FirstNonNone(evaluation.OosVerdict, "UNKNOWN").IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0
                    && !IsOosPassForLegal(evaluation.OosVerdict))
                    return "RUN_HOT_OOS_PRIORITY_OR_TERMINAL_HISTORY";
                return BuildCanonicalAuthoritativeNextAction(blocker, FirstNonNone(evaluation.NextAction, "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE"), evaluation.Horizon);
            }

            private static int CountEdgeFactoryLegalCandidates(List<EdgeFactoryEvaluation> evaluations)
            {
                if (evaluations == null || evaluations.Count <= 0)
                    return 0;
                int count = 0;
                for (int i = 0; i < evaluations.Count; i++)
                {
                    if (IsEdgeFactoryLegalEvaluation(evaluations[i]))
                        count++;
                }
                return count;
            }

            private static bool IsEdgeFactoryLegalEvaluation(EdgeFactoryEvaluation evaluation)
            {
                if (evaluation == null || evaluation.Candidate == null)
                    return false;
                CanonicalExecutionCandidate candidate = evaluation.Candidate;
                return candidate.HasCandidate
                    && candidate.IsExecutable
                    && string.Equals(FirstNonNone(candidate.Blocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    && IsPolicyAllowedCanonicalCandidate(candidate)
                    && IsOosPassForLegal(candidate.Oos)
                    && string.Equals(FirstNonNone(candidate.ComputedUnitVerdict, candidate.UnitVerdict, "UNKNOWN"), "OK", StringComparison.OrdinalIgnoreCase)
                    && (candidate.BookReady || candidate.Bid > 0m || candidate.Ask > 0m)
                    && candidate.ComputedSizeUsdt > 0m
                    && candidate.ComputedQty > 0m
                    && candidate.CostObjectReady
                    && !IsExactCostGrossBlocker(candidate.CostGrossBlocker)
                    && !IsExactCostGrossBlocker(candidate.PromotionCostVerdict)
                    && candidate.CostGapBps <= 0m
                    && candidate.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio
                    && candidate.ExpectedNetBps > 0m
                    && FirstNonNone(candidate.MakerVerdict, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            private static CanonicalExecutionCandidate SelectEdgeFactoryLegalWinner(List<EdgeFactoryEvaluation> evaluations)
            {
                if (evaluations == null || evaluations.Count <= 0)
                    return null;
                for (int i = 0; i < evaluations.Count; i++)
                {
                    if (IsEdgeFactoryLegalEvaluation(evaluations[i]))
                        return evaluations[i].Candidate;
                }
                return null;
            }
        }
    }
}
