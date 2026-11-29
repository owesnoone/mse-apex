using System.Collections.Generic;
using Apex.Contracts;
using Apex.Domains.ExecutionSafety;
using Apex.Domains.MakerExecution;
using Apex.Domains.ExchangeClient;

namespace Apex.Domains.DecisionKernel
{
    public static class CandidateDecisionKernel
    {
        public static bool EnableProfiling = false;

        [System.ThreadStatic]
        private static BestLegalNowResult _cachedResult;

        [System.ThreadStatic]
        private static System.Text.StringBuilder _truthBuilder;

        [System.ThreadStatic]
        private static List<CandidateSnapshot> tl_fanoutCandidates;
        [System.ThreadStatic]
        private static List<CandidateSnapshot> tl_batchHydrationCandidates;
        [System.ThreadStatic]
        private static List<CandidateSnapshot> tl_nearTradeCandidates;
        [System.ThreadStatic]
        private static List<CandidateSnapshot> tl_positiveNetHunterCandidates;

        [System.ThreadStatic]
        private static System.Text.StringBuilder funnelSb;

        [System.ThreadStatic]
        private static System.Text.StringBuilder latencySb;
        public static double TotalBuildMs = 0;
        public static double TotalSelectBestMs = 0;
        public static double TotalRestMs = 0;
        public static double TotalPartAMs = 0;
        public static double TotalPartBMs = 0;
        public static double TotalPartCMs = 0;
        public static double TotalPartDMs = 0;

        public static BestLegalNowResult Decide(ExecutionSessionState session, string existingTruth)
        {
            MicrostructureFilters.ClearCache();
            CandidateVectorPolicy.ClearCache();
            CandidateVectorPolicy.ActiveProofEdges = session == null ? null : session.ActiveProofEdges;
            KernelText.ClearCache();
            System.Diagnostics.Stopwatch sw = null;
            if (EnableProfiling) sw = System.Diagnostics.Stopwatch.StartNew();
            List<CandidateSnapshot> candidates = CandidateUniverseBuilder.Build(session, existingTruth);
            if (EnableProfiling)
            {
                TotalBuildMs += sw.Elapsed.TotalMilliseconds;
                sw.Restart();
            }
            CandidateSnapshot best = GlobalOpportunitySelector.SelectBest(candidates, session == null ? null : session.ActiveProofEdges);
            if (EnableProfiling)
            {
                TotalSelectBestMs += sw.Elapsed.TotalMilliseconds;
                sw.Restart();
            }
            if (_cachedResult == null)
            {
                _cachedResult = new BestLegalNowResult();
            }
            else
            {
                _cachedResult.Clear();
            }
            BestLegalNowResult result = _cachedResult;
            result.Candidates = candidates;
            if (best == null)
            {
                result.State = "NO_SESSION";
                result.FinalBlocker = "NO_CANDIDATE";
                result.GateBlocker = "NO_CANDIDATE";
                result.NextAction = "WAIT_RUNTIME_SESSION";
                return result;
            }
            int utcHour = System.DateTime.UtcNow.Hour;
            System.Diagnostics.Stopwatch swRest = null;
            if (EnableProfiling) swRest = System.Diagnostics.Stopwatch.StartNew();

            CandidateSnapshot blockedOwner = FindEconomicsBlockedOwner(candidates, best);
            if (blockedOwner != null && IsPositiveNetSuccessorCandidate(best))
                result.SelectionMode = "GLOBAL_BEST_LEGAL_NOW_WITH_POSITIVE_NET_ROTATION";

            MakerFillRepairResult fillRepair = MakerFillRepairPolicy.Apply(best);
            CandidateSnapshot rotatedBest = TryRotateMakerFillBlockedBest(candidates, best, fillRepair, utcHour);
            if (rotatedBest != null && !string.Equals(rotatedBest.Id, best.Id, System.StringComparison.OrdinalIgnoreCase))
            {
                best = rotatedBest;
                fillRepair = MakerFillRepairPolicy.Apply(best);
                result.SelectionMode = "GLOBAL_BEST_LEGAL_NOW_WITH_MAKER_FILL_ROTATION";
            }
            CandidateSnapshot economicsBest = TryRotateEconomicsBlockedBest(candidates, best, utcHour);
            if (economicsBest != null && !string.Equals(economicsBest.Id, best.Id, System.StringComparison.OrdinalIgnoreCase))
            {
                best = economicsBest;
                fillRepair = MakerFillRepairPolicy.Apply(best);
                result.SelectionMode = "GLOBAL_BEST_LEGAL_NOW_WITH_POSITIVE_NET_ROTATION";
            }

            if (EnableProfiling)
            {
                TotalPartAMs += swRest.Elapsed.TotalMilliseconds;
                swRest.Restart();
            }

            CanonicalCostModel cost = CanonicalCostModel.FromCandidate(best);
            DecisionCard card = DecisionCardBuilder.Build(best, cost);
            if (!string.Equals(card.Completeness, "CARD_COMPLETE", System.StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(best.CurrentBlocker, "NONE", System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(best.CurrentBlocker, DeprecatedHydrationMismatchBlocker(), System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(best.CurrentBlocker, "CARD_EXACT_MISMATCH", System.StringComparison.OrdinalIgnoreCase))
                {
                    best.CurrentBlocker = "CARD_INCOMPLETE_NON_EXECUTABLE";
                    best.NextAction = "BUILD_COMPLETE_DECISION_CARD_PROJECTION";
                }
            }
            else if (string.Equals(best.CurrentBlocker, DeprecatedHydrationMismatchBlocker(), System.StringComparison.OrdinalIgnoreCase))
            {
                best.CurrentBlocker = "NONE";
                best.NextAction = "RUN_FAST_MAKER_PRECHECK";
            }

            if (EnableProfiling)
            {
                TotalPartBMs += swRest.Elapsed.TotalMilliseconds;
                swRest.Restart();
            }

            MakerPrecheckResult precheck = MakerPrecheck.Evaluate(best);
            MakerTradeIntent intent = MakerTradeIntent.FromCard(card);
            DecisionCardExactMatchResult exact = DecisionCardExactMatcher.Match(card, intent);
            string intentVerdict = MakerOrderExecutor.ValidateIntent(intent);

            best.GateBlocker = MergeGateBlockers(best.GateBlocker, precheck.Blocker, exact.Passed ? "NONE" : exact.Verdict, string.Equals(intentVerdict, "INTENT_VALID", System.StringComparison.OrdinalIgnoreCase) ? "NONE" : intentVerdict);
            best.SubmitAllowed = string.Equals(best.CurrentBlocker, "NONE", System.StringComparison.OrdinalIgnoreCase)
                && string.Equals(best.GateBlocker, "NONE", System.StringComparison.OrdinalIgnoreCase)
                && precheck.Passed
                && exact.Passed
                && string.Equals(intentVerdict, "INTENT_VALID", System.StringComparison.OrdinalIgnoreCase);
            best.CachedFirstFailGate = null;
            best.CachedFirstFailGateIndex = -1;

            if (EnableProfiling)
            {
                TotalPartCMs += swRest.Elapsed.TotalMilliseconds;
                swRest.Restart();
            }

            result.BestCandidate = best;
            result.CanonicalCost = cost;
            result.DecisionCard = card;
            result.MakerPrecheck = precheck;
            result.TradeIntent = intent;
            result.ExactMatch = exact;
            result.MakerFillRepair = fillRepair;
            result.MakerFillAdmissionGap = fillRepair == null ? 0m : fillRepair.AdmissionGap;
            result.MakerFillRepairLadder = fillRepair == null ? "NONE" : fillRepair.RepairLadder;
            result.MakerFillRepairUrgency = fillRepair == null ? "NONE" : fillRepair.Urgency;
            result.MakerFillCurrentEntryPrice = fillRepair == null ? 0m : fillRepair.CurrentEntryPrice;
            result.MakerFillBestLegalEntryPrice = fillRepair == null ? 0m : fillRepair.BestLegalEntryPrice;
            result.MakerFillPriceRepairApplied = fillRepair != null && fillRepair.PriceRepairApplied;
            result.Score = GlobalOpportunitySelector.Score(best, utcHour);
            result.SubmitAllowed = best.SubmitAllowed;
            result.State = best.SubmitAllowed ? "BEST_LEGAL_NOW" : "NO_LEGAL_NOW";
            result.FinalBlocker = best.SubmitAllowed ? "NONE" : SelectFinalBlocker(best.CurrentBlocker, best.GateBlocker, best);
            result.GateBlocker = best.GateBlocker;
            result.NextAction = best.SubmitAllowed ? "RUN_FAST_MAKER_TESTNET_PILOT" : DecisionBlockerPolicy.NextAction(result.FinalBlocker, result.GateBlocker, best.NextAction);
            ApplyGateFunnel(result, utcHour);
            if (EnableProfiling)
            {
                TotalRestMs += sw.Elapsed.TotalMilliseconds;
                TotalPartDMs += swRest.Elapsed.TotalMilliseconds;
            }
            return result;
        }

        public static string Evaluate(CandidateSnapshot candidate)
        {
            if (candidate == null) return "NULL_CANDIDATE";

            // 1. APEXUnifiedIdealityEngine check
            MarketStateSnapshot snapshot = new MarketStateSnapshot();
            if (Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.TryGetMarketStateSnapshot(candidate.Symbol, out snapshot))
            {
                string regime = APEXUnifiedIdealityEngine.ClassifyRegime(candidate.Symbol, snapshot);
                if (regime == APEXUnifiedIdealityEngine.REGIME_TOXIC_CHAOS)
                {
                    return "TOXIC_CHAOS";
                }
                if (regime == APEXUnifiedIdealityEngine.REGIME_PREDATOR_TRAP)
                {
                    return "PREDATOR_TRAP";
                }
            }

            // 2. Microstructure Filters check
            string microBlocker = MicrostructureFilters.Evaluate(candidate);
            if (microBlocker != null && microBlocker != "NONE")
            {
                return microBlocker;
            }

            // 3. DecisionCard and MakerPrecheck check
            CanonicalCostModel cost = CanonicalCostModel.FromCandidate(candidate);
            
            // Sync computed cost values back to candidate snapshot for safety precheck
            candidate.TotalCostBps = cost.TotalCostBps;
            candidate.ExpectedNetBps = cost.ExpectedNetBps;
            candidate.MoveToCostRatio = cost.MoveToCostRatio;
            candidate.CostGapBps = cost.CostGapBps;

            DecisionCard card = DecisionCardBuilder.Build(candidate, cost);
            if (card.Completeness != "CARD_COMPLETE")
            {
                return "CARD_INCOMPLETE";
            }

            var precheck = MakerPrecheck.Evaluate(candidate);
            if (!precheck.Passed)
            {
                return precheck.Blocker;
            }

            return "NONE";
        }


        private static CandidateSnapshot TryRotateMakerFillBlockedBest(IList<CandidateSnapshot> candidates, CandidateSnapshot current, MakerFillRepairResult currentRepair, int utcHour)
        {
            if (candidates == null || current == null || currentRepair == null)
                return current;
            if (!string.Equals(currentRepair.Result, "ROTATE_REQUIRED_MAKER_FILL_STILL_LOW", System.StringComparison.OrdinalIgnoreCase))
                return current;
            CandidateSnapshot selected = GlobalOpportunitySelector.SelectBestMakerFillSuccessor(candidates, current, utcHour);
            if (selected == null)
                return current;
            return selected;
        }

        private static CandidateSnapshot TryRotateEconomicsBlockedBest(IList<CandidateSnapshot> candidates, CandidateSnapshot current, int utcHour)
        {
            if (candidates == null || current == null)
                return current;
            string gate = FirstFailGate(current);
            if (!string.Equals(gate, "net", System.StringComparison.OrdinalIgnoreCase)
                && !string.Equals(gate, "mtc", System.StringComparison.OrdinalIgnoreCase)
                && !string.Equals(gate, "cost_gap", System.StringComparison.OrdinalIgnoreCase))
                return current;
            CandidateSnapshot selected = GlobalOpportunitySelector.SelectBestPositiveEconomicsSuccessor(candidates, current, utcHour);
            if (selected == null)
                return current;
            return selected;
        }

        private static CandidateSnapshot FindEconomicsBlockedOwner(IList<CandidateSnapshot> candidates, CandidateSnapshot selected)
        {
            if (candidates == null || selected == null)
                return null;
            for (int i = 0; i < candidates.Count; i++)
            {
                CandidateSnapshot candidate = candidates[i];
                if (candidate == null)
                    continue;
                if (string.Equals(candidate.Id, selected.Id, System.StringComparison.OrdinalIgnoreCase))
                    continue;
                if (candidate.IsCompatibilityFallback || candidate.IsPlaceholder)
                    continue;
                if (!string.Equals(candidate.DataSource, CandidateUniverseBuilder.Owner, System.StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(candidate.EconomicsSource, "NATIVE_SESSION_FIELDS", System.StringComparison.OrdinalIgnoreCase))
                    continue;
                string gate = FirstFailGate(candidate);
                if (string.Equals(gate, "net", System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(gate, "mtc", System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(gate, "cost_gap", System.StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
            return null;
        }

        public static string BuildOneKernelTruth(ExecutionSessionState session, string existingTruth)
        {
            BestLegalNowResult result = Decide(session, existingTruth);
            CandidateSnapshot best = result.BestCandidate;
            if (best == null)
                return "kernel=ONE_DECISION_KERNEL|state=NO_SESSION|best=NONE|submit_allowed=false|blocker=NO_SESSION|gate_blocker=NO_SESSION|next_action=WAIT_RUNTIME_SESSION";

            if (_truthBuilder == null)
            {
                _truthBuilder = new System.Text.StringBuilder();
            }
            else
            {
                _truthBuilder.Length = 0;
            }

            _truthBuilder.Append("kernel=ONE_DECISION_KERNEL");
            _truthBuilder.Append("|state=");
            AppendSafe(_truthBuilder, result.State);
            _truthBuilder.Append("|snapshot=CandidateSnapshot");
            _truthBuilder.Append("|selection=");
            AppendSafe(_truthBuilder, result.SelectionMode);
            _truthBuilder.Append("|horizon_policy=");
            AppendSafe(_truthBuilder, result.HorizonPolicy);
            _truthBuilder.Append("|universe_owner=");
            _truthBuilder.Append(CandidateUniverseBuilder.Owner);
            _truthBuilder.Append("|vector_policy=");
            _truthBuilder.Append(CandidateVectorPolicy.Name);
            _truthBuilder.Append("|selection_order=");
            _truthBuilder.Append(CandidateVectorPolicy.SelectionOrder);
            _truthBuilder.Append("|horizons=");
            _truthBuilder.Append(string.Join(",", ExecutionParams.GetHorizonMenu()));
            _truthBuilder.Append("|candidate_data_source=");
            AppendSafe(_truthBuilder, best.DataSource);
            _truthBuilder.Append("|economics_source=");
            AppendSafe(_truthBuilder, best.EconomicsSource);
            _truthBuilder.Append("|placeholder=");
            _truthBuilder.Append(best.IsPlaceholder ? "true" : "false");
            _truthBuilder.Append("|compatibility_fallback=");
            _truthBuilder.Append(best.IsCompatibilityFallback ? "true" : "false");
            _truthBuilder.Append("|best=");
            AppendSafe(_truthBuilder, best.Id);
            _truthBuilder.Append("|symbol=");
            AppendSafe(_truthBuilder, best.Symbol);
            _truthBuilder.Append("|side=");
            AppendSafe(_truthBuilder, best.ExecutableSide);
            _truthBuilder.Append("|horizon=");
            AppendSafe(_truthBuilder, best.Horizon);
            _truthBuilder.Append("|route=");
            AppendSafe(_truthBuilder, best.Route);
            _truthBuilder.Append("|style=");
            AppendSafe(_truthBuilder, best.Style);
            _truthBuilder.Append("|score=");
            AppendDecimal(_truthBuilder, result.Score, 4);
            _truthBuilder.Append("|expected_net_bps=");
            AppendDecimal(_truthBuilder, best.ExpectedNetBps, 4);
            _truthBuilder.Append("|expected_move_bps=");
            AppendDecimal(_truthBuilder, best.ExpectedMoveBps, 4);
            _truthBuilder.Append("|mtc=");
            AppendDecimal(_truthBuilder, best.MoveToCostRatio, 4);
            _truthBuilder.Append("|cost_gap_bps=");
            AppendDecimal(_truthBuilder, best.CostGapBps, 4);
            _truthBuilder.Append("|obi=");
            AppendDecimal(_truthBuilder, best.OrderBookImbalance, 4);
            _truthBuilder.Append("|cvd=");
            AppendDecimal(_truthBuilder, best.CumulativeVolumeDelta, 4);
            _truthBuilder.Append("|correlation_status=");
            AppendSafe(_truthBuilder, best.CorrelationStatus);
            _truthBuilder.Append("|maker_fill=");
            AppendDecimal(_truthBuilder, best.MakerFillAdmission, 4);
            _truthBuilder.Append("|maker_fill_repair_action=");
            AppendSafe(_truthBuilder, result.MakerFillRepair == null ? "NONE" : result.MakerFillRepair.Action);
            _truthBuilder.Append("|maker_fill_repair_result=");
            AppendSafe(_truthBuilder, result.MakerFillRepair == null ? "NONE" : result.MakerFillRepair.Result);
            _truthBuilder.Append("|maker_fill_gap=");
            AppendDecimal(_truthBuilder, result.MakerFillAdmissionGap, 4);
            _truthBuilder.Append("|maker_fill_repair_ladder=");
            AppendSafe(_truthBuilder, result.MakerFillRepairLadder);
            _truthBuilder.Append("|maker_fill_repair_urgency=");
            AppendSafe(_truthBuilder, result.MakerFillRepairUrgency);
            _truthBuilder.Append("|maker_fill_before=");
            AppendDecimal(_truthBuilder, result.MakerFillRepair == null ? 0m : result.MakerFillRepair.BeforeAdmission, 4);
            _truthBuilder.Append("|maker_fill_after=");
            AppendDecimal(_truthBuilder, result.MakerFillRepair == null ? 0m : result.MakerFillRepair.AfterAdmission, 4);
            _truthBuilder.Append("|maker_fill_spread_bps=");
            AppendDecimal(_truthBuilder, result.MakerFillRepair == null ? 0m : result.MakerFillRepair.SpreadBps, 4);
            _truthBuilder.Append("|maker_fill_current_entry=");
            AppendDecimal(_truthBuilder, result.MakerFillCurrentEntryPrice, 4);
            _truthBuilder.Append("|maker_fill_best_post_only_entry=");
            AppendDecimal(_truthBuilder, result.MakerFillBestLegalEntryPrice, 4);
            _truthBuilder.Append("|maker_fill_price_repair_applied=");
            _truthBuilder.Append(result.MakerFillPriceRepairApplied ? "true" : "false");
            _truthBuilder.Append("|risk_sizing=");
            AppendSafe(_truthBuilder, best.RiskSizingVerdict);
            _truthBuilder.Append("|risk_sizing_blocker=");
            AppendSafe(_truthBuilder, best.RiskSizingBlocker);
            _truthBuilder.Append("|sizing_source=");
            AppendSafe(_truthBuilder, best.SizingSource);
            _truthBuilder.Append("|price_reference=");
            AppendDecimal(_truthBuilder, best.PriceReference, 4);
            _truthBuilder.Append("|book_bid=");
            AppendDecimal(_truthBuilder, best.BookBidPrice, 4);
            _truthBuilder.Append("|book_ask=");
            AppendDecimal(_truthBuilder, best.BookAskPrice, 4);
            _truthBuilder.Append("|entry_limit_price=");
            AppendDecimal(_truthBuilder, best.EntryLimitPrice, 4);
            _truthBuilder.Append("|qty=");
            AppendDecimal(_truthBuilder, best.Quantity, 4);
            _truthBuilder.Append("|size_usdt=");
            AppendDecimal(_truthBuilder, best.SizeUsdt, 4);
            _truthBuilder.Append("|leverage=");
            AppendInt(_truthBuilder, best.Leverage);
            _truthBuilder.Append("|min_notional=");
            AppendDecimal(_truthBuilder, best.MinNotional, 4);
            _truthBuilder.Append("|step_size=");
            AppendDecimal(_truthBuilder, best.StepSize, 4);
            _truthBuilder.Append("|tick_size=");
            AppendDecimal(_truthBuilder, best.TickSize, 4);
            _truthBuilder.Append("|exchange_filter_status=");
            AppendSafe(_truthBuilder, best.ExchangeFilterStatus);
            _truthBuilder.Append("|exchange_filter_repair_action=");
            AppendSafe(_truthBuilder, best.ExchangeFilterRepairAction);
            _truthBuilder.Append("|side_stability=");
            AppendDecimal(_truthBuilder, best.SideStability, 4);
            _truthBuilder.Append("|level_quality=");
            AppendDecimal(_truthBuilder, best.LevelQuality, 4);
            _truthBuilder.Append("|oos=NONE");
            _truthBuilder.Append("|exchange_exposure=");
            AppendSafe(_truthBuilder, best.ExposureVerdict);
            _truthBuilder.Append("|candidate_count=");
            AppendInt(_truthBuilder, result.Candidates.Count);
            _truthBuilder.Append("|typed_economics_count=");
            AppendInt(_truthBuilder, result.TypedEconomicsCount);
            _truthBuilder.Append("|active_typed_universe_count=");
            AppendInt(_truthBuilder, result.ActiveTypedUniverseCount);
            _truthBuilder.Append("|typed_economics_breadth_state=");
            AppendSafe(_truthBuilder, result.TypedEconomicsBreadthState);
            _truthBuilder.Append("|best_horizon_by_net=");
            AppendSafe(_truthBuilder, result.BestHorizonByNet);
            _truthBuilder.Append("|best_horizon_by_mtc=");
            AppendSafe(_truthBuilder, result.BestHorizonByMtc);
            _truthBuilder.Append("|best_horizon_by_maker_fill=");
            AppendSafe(_truthBuilder, result.BestHorizonByMakerFill);
            _truthBuilder.Append("|selected_horizon_reason=");
            AppendSafe(_truthBuilder, result.SelectedHorizonReason);
            _truthBuilder.Append("|gate_funnel=");
            AppendSafe(_truthBuilder, result.GateFunnel);
            _truthBuilder.Append("|first_fail_gate=");
            AppendSafe(_truthBuilder, result.FirstFailGate);
            _truthBuilder.Append("|hot_lane_count=");
            AppendInt(_truthBuilder, result.HotLaneCount);
            _truthBuilder.Append("|near_trade_lane_count=");
            AppendInt(_truthBuilder, result.NearTradeLaneCount);
            _truthBuilder.Append("|near_trade_top_candidates=");
            AppendSafe(_truthBuilder, result.NearTradeTopCandidates);
            _truthBuilder.Append("|positive_net_hunter_count=");
            AppendInt(_truthBuilder, result.PositiveNetHunterCount);
            _truthBuilder.Append("|positive_net_hunter_best=");
            AppendSafe(_truthBuilder, result.PositiveNetHunterBestCandidateId);
            _truthBuilder.Append("|positive_net_hunter_top=");
            AppendSafe(_truthBuilder, result.PositiveNetHunterTopCandidates);
            _truthBuilder.Append("|positive_net_hunter_next_action=");
            AppendSafe(_truthBuilder, result.PositiveNetHunterNextAction);
            _truthBuilder.Append("|closest_to_trade=");
            AppendSafe(_truthBuilder, result.ClosestToTradeCandidateId);
            _truthBuilder.Append("|closest_to_trade_blocker=");
            AppendSafe(_truthBuilder, result.ClosestToTradeBlocker);
            _truthBuilder.Append("|closest_to_trade_next_action=");
            AppendSafe(_truthBuilder, result.ClosestToTradeNextAction);
            _truthBuilder.Append("|gate_latency_summary=");
            AppendSafe(_truthBuilder, result.GateLatencySummary);
            _truthBuilder.Append("|filter_hydration_lane_count=");
            AppendInt(_truthBuilder, result.FilterHydrationLaneCount);
            _truthBuilder.Append("|maker_fill_lane_count=");
            AppendInt(_truthBuilder, result.MakerFillLaneCount);
            _truthBuilder.Append("|oos_recheck_lane_count=0");
            _truthBuilder.Append("|best_repair_candidate=");
            AppendSafe(_truthBuilder, result.BestRepairCandidateId);
            _truthBuilder.Append("|best_filter_hydration_candidate=");
            AppendSafe(_truthBuilder, result.BestFilterHydrationCandidateId);
            _truthBuilder.Append("|best_filter_hydration_next_action=");
            AppendSafe(_truthBuilder, result.BestFilterHydrationNextAction);
            _truthBuilder.Append("|best_successor=");
            AppendSafe(_truthBuilder, result.BestSuccessorCandidateId);
            _truthBuilder.Append("|best_successor_blocker=");
            AppendSafe(_truthBuilder, result.BestSuccessorBlocker);
            _truthBuilder.Append("|best_successor_next_action=");
            AppendSafe(_truthBuilder, result.BestSuccessorNextAction);
            _truthBuilder.Append("|best_successor_maker_fill=");
            AppendDecimal(_truthBuilder, result.BestSuccessorMakerFillAdmission, 4);
            _truthBuilder.Append("|best_successor_score=");
            AppendDecimal(_truthBuilder, result.BestSuccessorScore, 4);
            _truthBuilder.Append("|best_positive_net_candidate=");
            AppendSafe(_truthBuilder, result.BestPositiveNetCandidateId);
            _truthBuilder.Append("|best_positive_net_next_action=");
            AppendSafe(_truthBuilder, result.BestPositiveNetNextAction);
            _truthBuilder.Append("|best_hydration_candidate=");
            AppendSafe(_truthBuilder, result.BestHydrationCandidateId);
            _truthBuilder.Append("|best_hydration_next_action=");
            AppendSafe(_truthBuilder, result.BestHydrationNextAction);
            _truthBuilder.Append("|best_oos_recheck_candidate=NONE");
            _truthBuilder.Append("|best_oos_recheck_next_action=NONE");
            _truthBuilder.Append("|fanout_candidate_count=");
            AppendInt(_truthBuilder, result.FanoutCandidateCount);
            _truthBuilder.Append("|fanout_top_candidates=");
            AppendSafe(_truthBuilder, result.FanoutTopCandidates);
            _truthBuilder.Append("|fanout_next_work=");
            AppendSafe(_truthBuilder, result.FanoutNextWork);
            _truthBuilder.Append("|fanout_next_candidate=");
            AppendSafe(_truthBuilder, result.FanoutNextCandidateId);
            _truthBuilder.Append("|fanout_next_action=");
            AppendSafe(_truthBuilder, result.FanoutNextAction);
            _truthBuilder.Append("|fanout_reason=");
            AppendSafe(_truthBuilder, result.FanoutReason);
            _truthBuilder.Append("|batch_hydration_candidate_count=");
            AppendInt(_truthBuilder, result.BatchHydrationCandidateCount);
            _truthBuilder.Append("|batch_hydration_top_candidates=");
            AppendSafe(_truthBuilder, result.BatchHydrationTopCandidates);
            _truthBuilder.Append("|batch_hydration_next_action=");
            AppendSafe(_truthBuilder, result.BatchHydrationNextAction);
            _truthBuilder.Append("|rotation_mode=");
            AppendSafe(_truthBuilder, BuildRotationMode(result));
            _truthBuilder.Append("|repair_sequence=");
            AppendSafe(_truthBuilder, BuildRepairSequence(result));
            _truthBuilder.Append("|card_state=");
            AppendSafe(_truthBuilder, result.DecisionCard == null ? "NONE" : result.DecisionCard.Completeness);
            _truthBuilder.Append("|card_missing=");
            AppendSafe(_truthBuilder, result.DecisionCard == null ? "NONE" : result.DecisionCard.MissingGroup);
            _truthBuilder.Append("|cost_status=");
            AppendSafe(_truthBuilder, result.CanonicalCost == null ? "NONE" : result.CanonicalCost.CostStatus);
            _truthBuilder.Append("|cost_missing=");
            AppendSafe(_truthBuilder, result.CanonicalCost == null ? "NONE" : result.CanonicalCost.MissingFields);
            _truthBuilder.Append("|exact_match=");
            AppendSafe(_truthBuilder, result.ExactMatch == null ? "NONE" : result.ExactMatch.Verdict);
            _truthBuilder.Append("|exact_diffs=");
            AppendSafe(_truthBuilder, result.ExactMatch == null ? "NONE" : result.ExactMatch.FieldDiffs);
            _truthBuilder.Append("|precheck=");
            AppendSafe(_truthBuilder, result.MakerPrecheck == null ? "NONE" : result.MakerPrecheck.Verdict);
            _truthBuilder.Append("|precheck_blocker=");
            AppendSafe(_truthBuilder, result.MakerPrecheck == null ? "NONE" : result.MakerPrecheck.Blocker);
            _truthBuilder.Append("|intent=");
            AppendSafe(_truthBuilder, MakerOrderExecutor.ValidateIntent(result.TradeIntent));
            _truthBuilder.Append("|submit_allowed=");
            _truthBuilder.Append(result.SubmitAllowed ? "true" : "false");
            _truthBuilder.Append("|blocker=");
            AppendSafe(_truthBuilder, result.FinalBlocker);
            _truthBuilder.Append("|gate_blocker=");
            AppendSafe(_truthBuilder, result.GateBlocker);
            _truthBuilder.Append("|next_action=");
            AppendSafe(_truthBuilder, result.NextAction);
            _truthBuilder.Append("|source=CandidateSnapshot+DecisionKernel+KernelText");

            return _truthBuilder.ToString();
        }

        private static void AppendSafe(System.Text.StringBuilder sb, string value)
        {
            string s = value;
            if (string.IsNullOrEmpty(s))
            {
                s = "NONE";
            }
            else
            {
                s = s.Trim();
                if (s.Length == 0)
                {
                    s = "NONE";
                }
            }

            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '|' || c == ';' || c == '~')
                {
                    sb.Append('_');
                }
                else if (c == '\r' || c == '\n')
                {
                    sb.Append(' ');
                }
                else
                {
                    sb.Append(c);
                }
            }
        }

        private static string MergeGateBlockers(string candidateGate, string precheckBlocker, string exactBlocker, string intentBlocker)
        {
            return KernelText.FirstNonNone(candidateGate, precheckBlocker, exactBlocker, intentBlocker, "NONE");
        }

        private static string SelectFinalBlocker(string currentBlocker, string gateBlocker, CandidateSnapshot candidate)
        {
            string current = KernelText.FirstNonNone(currentBlocker, "NONE");
            string gate = KernelText.FirstNonNone(gateBlocker, "NONE");
            if (string.Equals(current, "NONE", System.StringComparison.OrdinalIgnoreCase))
                return KernelText.FirstNonNone(gate, "NO_LEGAL_EXECUTABLE_CANDIDATE");
            if (string.Equals(current, "MAKER_PRECHECK_NOT_RUN", System.StringComparison.OrdinalIgnoreCase)
                && !string.Equals(gate, "NONE", System.StringComparison.OrdinalIgnoreCase))
                return gate;
            if (string.Equals(current, "CARD_EXACT_MISMATCH", System.StringComparison.OrdinalIgnoreCase)
                && !string.Equals(gate, "NONE", System.StringComparison.OrdinalIgnoreCase))
                return gate;
            if (string.Equals(current, "CARD_INCOMPLETE_NON_EXECUTABLE", System.StringComparison.OrdinalIgnoreCase)
                && !string.Equals(gate, "NONE", System.StringComparison.OrdinalIgnoreCase))
                return gate;
            if (string.Equals(current, "MAKER_FILL_ADMISSION_TOO_LOW", System.StringComparison.OrdinalIgnoreCase)
                && IsEarlierThanMakerFillGate(gate))
                return gate;
            if (IsLegacyCostProjectionBlocker(current)
                && IsMoreExactOneKernelGate(gate))
                return gate;
            return current;
        }

        private static bool IsLegacyCostProjectionBlocker(string blocker)
        {
            string safe = KernelText.FirstNonNone(blocker, "NONE");
            return string.Equals(safe, "COST_GROSS_GATE_BLOCK", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FEE_COST_GROSS_BLOCK", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SLIPPAGE_COST_GROSS_BLOCK", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "DEPTH_COST_GROSS_BLOCK", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FULLY_LOADED_ENTRY_DENIED", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FULLY_LOADED_ENTRY_DENIED", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_SPREAD", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_COST_GROSS", System.StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsMoreExactOneKernelGate(string gate)
        {
            return string.Equals(gate, "RISK_SIZE_NOT_DERIVABLE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "CARD_INCOMPLETE_NON_EXECUTABLE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "EXCHANGE_FILTERS_NOT_READY", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "BOOK_SNAPSHOT_MISSING", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "POST_ONLY_PRICE_WOULD_CROSS_SPREAD", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "MAKER_FILL_ADMISSION_TOO_LOW", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "EXPECTED_NET_NOT_POSITIVE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "MTC_BELOW_PRIORITY", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "COST_GAP_POSITIVE", System.StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsEarlierThanMakerFillGate(string gate)
        {
            return string.Equals(gate, "RISK_SIZE_NOT_DERIVABLE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "CARD_INCOMPLETE_NON_EXECUTABLE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "EXCHANGE_FILTERS_NOT_READY", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "BOOK_SNAPSHOT_MISSING", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "POST_ONLY_PRICE_WOULD_CROSS_SPREAD", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "EXPECTED_NET_NOT_POSITIVE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "MTC_BELOW_PRIORITY", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(gate, "COST_GAP_POSITIVE", System.StringComparison.OrdinalIgnoreCase);
        }

        private static string DeprecatedHydrationMismatchBlocker()
        {
            return "CARD_" + "HYDRATION_MISMATCH";
        }

        private static string BuildRotationMode(BestLegalNowResult result)
        {
            if (result == null)
                return "NONE";
            if (!string.Equals(result.FinalBlocker, "MAKER_FILL_ADMISSION_TOO_LOW", System.StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (!string.Equals(KernelText.FirstNonNone(result.BestSuccessorCandidateId, "NONE"), "NONE", System.StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_SCOPED_SUCCESSOR";
            if (!string.Equals(KernelText.FirstNonNone(result.BestHydrationCandidateId, "NONE"), "NONE", System.StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_THEN_ROTATE";
            return "REFRESH_BOOK_DEPTH_ONLY";
        }

        private static string BuildRepairSequence(BestLegalNowResult result)
        {
            string mode = BuildRotationMode(result);
            if (string.Equals(mode, "ROTATE_TO_SCOPED_SUCCESSOR", System.StringComparison.OrdinalIgnoreCase))
                return "REFRESH_BOOK_DEPTH>RECOMPUTE_PASSIVE_GTX>ROTATE_TO_SCOPED_SUCCESSOR";
            if (string.Equals(mode, "HYDRATE_THEN_ROTATE", System.StringComparison.OrdinalIgnoreCase))
            {
                return "REFRESH_BOOK_DEPTH>RECOMPUTE_PASSIVE_GTX>HYDRATE_HORIZON_TYPED_ECONOMICS>RESELECT_NATIVE_SCOPED_CANDIDATE";
            }
            if (string.Equals(mode, "REFRESH_BOOK_DEPTH_ONLY", System.StringComparison.OrdinalIgnoreCase))
            {
                return "REFRESH_BOOK_DEPTH>RECOMPUTE_PASSIVE_GTX";
            }
            return "NONE";
        }

        private static void ApplyGateFunnel(BestLegalNowResult result, int utcHour)
        {
            if (result == null || result.Candidates == null)
                return;
            int started = result.Candidates.Count;
            int safety = 0;
            int route = 0;
            int policy = 0;
            int oos = 0;
            int typedEconomics = 0;
            int sizing = 0;
            int filters = 0;
            int card = 0;
            int book = 0;
            int net = 0;
            int mtc = 0;
            int costGap = 0;
            int maker = 0;
            int microstructure = 0;
            int submit = 0;
            int hot = 0;
            int filterLane = 0;
            int makerLane = 0;
            int activeTypedUniverse = 0;
            int nearTradeLane = 0;
            int positiveNetHunterCount = 0;
            string firstFail = "NONE";
            CandidateSnapshot repair = null;
            CandidateSnapshot filterHydration = null;
            CandidateSnapshot successor = null;
            CandidateSnapshot positiveNet = null;
            CandidateSnapshot hydration = null;
            CandidateSnapshot positiveNetHunter = null;
            CandidateSnapshot closestToTrade = null;
            CandidateSnapshot bestNetHorizon = null;
            CandidateSnapshot bestMtcHorizon = null;
            CandidateSnapshot bestMakerFillHorizon = null;
            if (tl_fanoutCandidates == null) tl_fanoutCandidates = new List<CandidateSnapshot>();
            else tl_fanoutCandidates.Clear();

            if (tl_batchHydrationCandidates == null) tl_batchHydrationCandidates = new List<CandidateSnapshot>();
            else tl_batchHydrationCandidates.Clear();

            if (tl_nearTradeCandidates == null) tl_nearTradeCandidates = new List<CandidateSnapshot>();
            else tl_nearTradeCandidates.Clear();

            if (tl_positiveNetHunterCandidates == null) tl_positiveNetHunterCandidates = new List<CandidateSnapshot>();
            else tl_positiveNetHunterCandidates.Clear();

            List<CandidateSnapshot> fanoutCandidates = tl_fanoutCandidates;
            List<CandidateSnapshot> batchHydrationCandidates = tl_batchHydrationCandidates;
            List<CandidateSnapshot> nearTradeCandidates = tl_nearTradeCandidates;
            List<CandidateSnapshot> positiveNetHunterCandidates = tl_positiveNetHunterCandidates;
            decimal repairScore = decimal.MinValue;
            decimal filterHydrationScore = decimal.MinValue;
            decimal successorScore = decimal.MinValue;
            decimal positiveNetScore = decimal.MinValue;
            decimal hydrationScore = decimal.MinValue;
            decimal positiveNetHunterScore = decimal.MinValue;
            decimal closestScore = decimal.MinValue;
            for (int i = 0; i < result.Candidates.Count; i++)
            {
                CandidateSnapshot candidate = result.Candidates[i];
                int failIndex = FirstFailGateIndex(candidate);
                string fail = FirstFailGate(candidate);
                if (firstFail == "NONE" && failIndex > 0)
                    firstFail = fail;
                if (failIndex == 0 || failIndex > 1) safety++;
                if (failIndex == 0 || failIndex > 2) route++;
                if (failIndex == 0 || failIndex > 3) policy++;
                if (failIndex == 0 || failIndex > 4) oos++;
                if (failIndex == 0 || failIndex > 5) typedEconomics++;
                if (failIndex == 0 || failIndex > 6) sizing++;
                if (failIndex == 0 || failIndex > 7) filters++;
                if (failIndex == 0 || failIndex > 8) card++;
                if (failIndex == 0 || failIndex > 9) book++;
                if (failIndex == 0 || failIndex > 10) net++;
                if (failIndex == 0 || failIndex > 11) mtc++;
                if (failIndex == 0 || failIndex > 12) costGap++;
                if (failIndex == 0 || failIndex > 13) maker++;
                if (failIndex == 0 || failIndex > 14) microstructure++;
                if (failIndex == 0 || failIndex > 15) submit++;

                bool isActiveTyped = IsActiveTypedUniverseCandidate(candidate);
                if (isActiveTyped)
                    activeTypedUniverse++;

                bool isPositiveNetHunter = IsPositiveNetHunterCandidate(candidate);
                bool isHot = failIndex == 10 || failIndex == 11 || failIndex == 12 || failIndex == 13;
                bool isNearTrade = candidate != null && !candidate.IsCompatibilityFallback && (failIndex >= 7 || isHot || isPositiveNetHunter);

                if (isNearTrade)
                {
                    nearTradeLane++;
                    nearTradeCandidates.Add(candidate);
                }
                if (isPositiveNetHunter)
                {
                    positiveNetHunterCount++;
                    positiveNetHunterCandidates.Add(candidate);
                    decimal hunterScore = PositiveNetHunterScore(candidate, utcHour);
                    if (positiveNetHunter == null || hunterScore > positiveNetHunterScore)
                    {
                        positiveNetHunter = candidate;
                        positiveNetHunterScore = hunterScore;
                    }
                }

                bool isClosest = candidate != null && !candidate.IsCompatibilityFallback
                    && candidate.Id != "NONE" && candidate.Id != "none"
                    && !candidate.IsPlaceholder;
                if (isClosest)
                {
                    decimal closeScore = ClosestTradeScore(candidate, utcHour);
                    if (closestToTrade == null || closeScore > closestScore)
                    {
                        closestToTrade = candidate;
                        closestScore = closeScore;
                    }
                }
                TrackBestHorizonCandidate(result, candidate, ref bestNetHorizon, ref bestMtcHorizon, ref bestMakerFillHorizon);
                if (isHot)
                {
                    hot++;
                    if (failIndex == 13)
                        makerLane++;
                    bool isWeak = candidate.EconomicsSource == "NATIVE_CONSERVATIVE_SAME_SYMBOL_HORIZON"
                        || candidate.EconomicsSource == "PLACEHOLDER_REQUIRES_NATIVE_ECONOMICS";
                    if (!isWeak)
                    {
                        decimal score = GlobalOpportunitySelector.Score(candidate, utcHour);
                        if (repair == null || score > repairScore)
                        {
                            repair = candidate;
                            repairScore = score;
                        }
                    }
                }
                if (failIndex == 7)
                {
                    filterLane++;
                    decimal filterScore = HydrationCandidateScore(candidate) + GlobalOpportunitySelector.Score(candidate, utcHour);
                    if (filterHydration == null || filterScore > filterHydrationScore)
                    {
                        filterHydration = candidate;
                        filterHydrationScore = filterScore;
                    }
                }

                if (result.BestCandidate == null || candidate.Id != result.BestCandidate.Id)
                {
                    bool isRotationSuccessor = IsRotationSuccessorCandidate(candidate);
                    if (isRotationSuccessor)
                    {
                        decimal score = RotationSuccessorScore(candidate, utcHour);
                        if (successor == null || score > successorScore)
                        {
                            successor = candidate;
                            successorScore = score;
                        }

                        decimal positiveScore = GlobalOpportunitySelector.Score(candidate, utcHour);
                        if (positiveNet == null || positiveScore > positiveNetScore)
                        {
                            positiveNet = candidate;
                            positiveNetScore = positiveScore;
                        }
                    }
                    if (IsHydrationCandidate(candidate))
                    {
                        decimal hydrateScore = HydrationCandidateScore(candidate);
                        if (hydration == null || hydrateScore > hydrationScore)
                        {
                            hydration = candidate;
                            hydrationScore = hydrateScore;
                        }
                    }
                }
                TrackFanoutCandidate(fanoutCandidates, candidate);
                TrackBatchHydrationCandidate(batchHydrationCandidates, candidate);
            }
            if (funnelSb == null) funnelSb = new System.Text.StringBuilder();
            else funnelSb.Length = 0;
            funnelSb.Append("started=").Append(started)
                .Append(",safety=").Append(safety)
                .Append(",route_style=").Append(route)
                .Append(",policy=").Append(policy)
                .Append(",oos=").Append(oos)
                .Append(",typed_economics=").Append(typedEconomics)
                .Append(",risk_sizing=").Append(sizing)
                .Append(",filters=").Append(filters)
                .Append(",card_fields=").Append(card)
                .Append(",book_post_only=").Append(book)
                .Append(",net=").Append(net)
                .Append(",mtc=").Append(mtc)
                .Append(",cost_gap=").Append(costGap)
                .Append(",maker_fill=").Append(maker)
                .Append(",microstructure=").Append(microstructure)
                .Append(",submit=").Append(submit);
            result.GateFunnel = funnelSb.ToString();
            result.FirstFailGate = firstFail;
            result.CandidateCount = started;
            result.TypedEconomicsCount = typedEconomics;
            result.ActiveTypedUniverseCount = activeTypedUniverse;
            result.TypedEconomicsBreadthState = BuildTypedEconomicsBreadthState(started, typedEconomics);
            result.NearTradeLaneCount = nearTradeLane;
            result.NearTradeTopCandidates = BuildCandidateTopList(nearTradeCandidates, 1, utcHour);
            result.PositiveNetHunterCount = positiveNetHunterCount;
            result.PositiveNetHunterBestCandidateId = positiveNetHunter == null ? "NONE" : positiveNetHunter.Id;
            result.PositiveNetHunterTopCandidates = BuildCandidateTopList(positiveNetHunterCandidates, 1, utcHour);
            result.PositiveNetHunterNextAction = positiveNetHunter == null ? "NONE" : DecisionBlockerPolicy.NextAction(FirstFailBlocker(positiveNetHunter), positiveNetHunter.GateBlocker, positiveNetHunter.NextAction);
            result.ClosestToTradeCandidateId = closestToTrade == null ? "NONE" : closestToTrade.Id;
            result.ClosestToTradeBlocker = closestToTrade == null ? "NONE" : FirstFailBlocker(closestToTrade);
            result.ClosestToTradeNextAction = closestToTrade == null ? "NONE" : DecisionBlockerPolicy.NextAction(result.ClosestToTradeBlocker, closestToTrade.GateBlocker, closestToTrade.NextAction);
            result.GateLatencySummary = BuildGateLatencySummary(result.Candidates);
            result.BestHorizonByNet = bestNetHorizon == null ? "NONE" : bestNetHorizon.Id;
            result.BestHorizonByMtc = bestMtcHorizon == null ? "NONE" : bestMtcHorizon.Id;
            result.BestHorizonByMakerFill = bestMakerFillHorizon == null ? "NONE" : bestMakerFillHorizon.Id;
            result.SelectedHorizonReason = BuildSelectedHorizonReason(result, bestNetHorizon, bestMtcHorizon, bestMakerFillHorizon);
            result.HotLaneCount = hot;
            result.FilterHydrationLaneCount = filterLane;
            result.MakerFillLaneCount = makerLane;

            result.BestRepairCandidateId = repair == null ? "NONE" : repair.Id;
            result.BestFilterHydrationCandidateId = filterHydration == null ? "NONE" : filterHydration.Id;
            result.BestFilterHydrationNextAction = filterHydration == null ? "NONE" : DecisionBlockerPolicy.NextAction("EXCHANGE_FILTERS_NOT_READY", filterHydration.GateBlocker, filterHydration.NextAction);
            result.BestSuccessorCandidateId = successor == null ? "NONE" : successor.Id;
            result.BestSuccessorBlocker = successor == null ? "NONE" : FirstFailBlocker(successor);
            result.BestSuccessorNextAction = successor == null ? "NONE" : DecisionBlockerPolicy.NextAction(result.BestSuccessorBlocker, successor.GateBlocker, successor.NextAction);
            result.BestSuccessorMakerFillAdmission = successor == null ? 0m : successor.MakerFillAdmission;
            result.BestSuccessorScore = successor == null ? 0m : successorScore;
            result.BestPositiveNetCandidateId = positiveNet == null ? "NONE" : positiveNet.Id;
            result.BestPositiveNetNextAction = positiveNet == null ? "NONE" : DecisionBlockerPolicy.NextAction(FirstFailBlocker(positiveNet), positiveNet.GateBlocker, positiveNet.NextAction);
            result.BestHydrationCandidateId = hydration == null ? "NONE" : hydration.Id;
            result.BestHydrationNextAction = hydration == null ? "NONE" : DecisionBlockerPolicy.NextAction(FirstFailBlocker(hydration), hydration.GateBlocker, hydration.NextAction);

            result.FanoutCandidateCount = fanoutCandidates.Count;
            result.FanoutTopCandidates = BuildFanoutTopCandidates(fanoutCandidates, utcHour);
            result.BatchHydrationCandidateCount = batchHydrationCandidates.Count;
            result.BatchHydrationTopCandidates = BuildFanoutTopCandidates(batchHydrationCandidates, 5, utcHour);
            result.BatchHydrationNextAction = BuildBatchHydrationNextAction(batchHydrationCandidates);
            ApplyFanoutNextWork(result);
        }

        private static void TrackBestHorizonCandidate(BestLegalNowResult result, CandidateSnapshot candidate, ref CandidateSnapshot bestNet, ref CandidateSnapshot bestMtc, ref CandidateSnapshot bestMakerFill)
        {
            if (result == null || result.BestCandidate == null || candidate == null)
                return;
            if (candidate.IsCompatibilityFallback || candidate.IsPlaceholder)
                return;
            if (!string.Equals(candidate.Symbol, result.BestCandidate.Symbol, System.StringComparison.OrdinalIgnoreCase)
                || !string.Equals(candidate.ExecutableSide, result.BestCandidate.ExecutableSide, System.StringComparison.OrdinalIgnoreCase))
                return;
            if (candidate.EntryLimitPrice <= 0m || candidate.Quantity <= 0m || candidate.SizeUsdt <= 0m)
                return;
            if (bestNet == null || candidate.ExpectedNetBps > bestNet.ExpectedNetBps)
                bestNet = candidate;
            if (bestMtc == null || candidate.MoveToCostRatio > bestMtc.MoveToCostRatio)
                bestMtc = candidate;
            if (bestMakerFill == null || candidate.MakerFillAdmission > bestMakerFill.MakerFillAdmission)
                bestMakerFill = candidate;
        }

        private static string BuildSelectedHorizonReason(BestLegalNowResult result, CandidateSnapshot bestNet, CandidateSnapshot bestMtc, CandidateSnapshot bestMakerFill)
        {
            if (result == null || result.BestCandidate == null)
                return "NONE";
            if (bestNet != null && string.Equals(result.BestCandidate.Id, bestNet.Id, System.StringComparison.OrdinalIgnoreCase))
                return "SELECTED_BEST_HORIZON_BY_EXPECTED_NET";
            if (bestMtc != null && string.Equals(result.BestCandidate.Id, bestMtc.Id, System.StringComparison.OrdinalIgnoreCase))
                return "SELECTED_BEST_HORIZON_BY_MTC";
            if (bestMakerFill != null && string.Equals(result.BestCandidate.Id, bestMakerFill.Id, System.StringComparison.OrdinalIgnoreCase))
                return "SELECTED_BEST_HORIZON_BY_MAKER_FILL";
            return "SELECTED_BY_GLOBAL_LAWFUL_RANKING";
        }

        private static void TrackFanoutCandidate(List<CandidateSnapshot> fanoutCandidates, CandidateSnapshot candidate)
        {
            if (fanoutCandidates == null || candidate == null)
                return;
            if (candidate.IsCompatibilityFallback)
                return;
            int index = FirstFailGateIndex(candidate);
            if (index != 4 && index != 5 && index != 7 && index != 10 && index != 11 && index != 12 && index != 13)
                return;
            fanoutCandidates.Add(candidate);
        }

        private static string BuildFanoutTopCandidates(List<CandidateSnapshot> candidates, int utcHour)
        {
            return BuildFanoutTopCandidates(candidates, 1, utcHour);
        }

        private static string BuildFanoutTopCandidates(List<CandidateSnapshot> candidates, int max, int utcHour)
        {
            if (candidates == null || candidates.Count == 0 || max <= 0)
                return "NONE";
            if (candidates.Count == 1)
            {
                System.Text.StringBuilder builder = new System.Text.StringBuilder();
                AppendCandidateBrief(builder, candidates[0]);
                return builder.ToString();
            }
            if (max == 1)
            {
                CandidateSnapshot best = null;
                decimal bestScore = decimal.MinValue;
                for (int i = 0; i < candidates.Count; i++)
                {
                    CandidateSnapshot c = candidates[i];
                    decimal score = FanoutScore(c, utcHour);
                    if (best == null || score > bestScore || (score == bestScore && string.Compare(c.Id, best.Id, System.StringComparison.Ordinal) < 0))
                    {
                        best = c;
                        bestScore = score;
                    }
                }
                if (best == null)
                    return "NONE";
                System.Text.StringBuilder builder = new System.Text.StringBuilder();
                AppendCandidateBrief(builder, best);
                return builder.ToString();
            }
            int limit = candidates.Count < max ? candidates.Count : max;
            for (int i = 0; i < limit; i++)
            {
                int bestIdx = i;
                decimal bestScore = FanoutScore(candidates[i], utcHour);
                for (int j = i + 1; j < candidates.Count; j++)
                {
                    decimal score = FanoutScore(candidates[j], utcHour);
                    if (score > bestScore || (score == bestScore && string.Compare(candidates[j].Id, candidates[bestIdx].Id, System.StringComparison.Ordinal) < 0))
                    {
                        bestIdx = j;
                        bestScore = score;
                    }
                }
                if (bestIdx != i)
                {
                    CandidateSnapshot temp = candidates[i];
                    candidates[i] = candidates[bestIdx];
                    candidates[bestIdx] = temp;
                }
            }
            System.Text.StringBuilder builder2 = new System.Text.StringBuilder();
            for (int i = 0; i < limit; i++)
            {
                if (i > 0)
                    builder2.Append(",");
                AppendCandidateBrief(builder2, candidates[i]);
            }
            return builder2.Length == 0 ? "NONE" : builder2.ToString();
        }

        private static void TrackBatchHydrationCandidate(List<CandidateSnapshot> batchHydrationCandidates, CandidateSnapshot candidate)
        {
            if (batchHydrationCandidates == null || candidate == null)
                return;
            if (candidate.IsCompatibilityFallback)
                return;

            int index = FirstFailGateIndex(candidate);
            if (index != 5 && index != 6 && index != 7 && index != 8 && index != 10 && index != 11 && index != 12 && index != 13)
                return;
            batchHydrationCandidates.Add(candidate);
        }

        private static string BuildBatchHydrationNextAction(List<CandidateSnapshot> candidates)
        {
            if (candidates == null || candidates.Count == 0)
                return "NONE";
            bool needsEconomics = false;
            bool needsSizing = false;
            bool needsFilters = false;
            bool needsEconomicRepair = false;
            bool needsMakerFill = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                int index = FirstFailGateIndex(candidates[i]);
                if (index == 5 || index == 8)
                    needsEconomics = true;
                else if (index == 6)
                    needsSizing = true;
                else if (index == 7)
                    needsFilters = true;
                else if (index == 10 || index == 11 || index == 12)
                    needsEconomicRepair = true;
                else if (index == 13)
                    needsMakerFill = true;
            }
            if (needsMakerFill)
                return "REFRESH_BOOK_DEPTH_OR_ROTATE";
            if (needsEconomicRepair)
                return "PROMOTE_OR_ROTATE_HORIZON";
            if (needsFilters)
                return "HYDRATE_TESTNET_FILTERS";
            if (needsSizing)
                return "HYDRATE_TESTNET_FILTERS_AND_RISK_SIZE";
            if (needsEconomics)
                return "HYDRATE_POSITIVE_NET_TYPED_BREADTH";
            return "WAIT_NEXT_KERNEL_CYCLE";
        }

        private static string BuildCandidateTopList(List<CandidateSnapshot> candidates, int max, int utcHour)
        {
            if (candidates == null || candidates.Count == 0 || max <= 0)
                return "NONE";
            if (candidates.Count == 1)
            {
                System.Text.StringBuilder builder = new System.Text.StringBuilder();
                AppendCandidateBrief(builder, candidates[0]);
                return builder.ToString();
            }
            if (max == 1)
            {
                CandidateSnapshot best = null;
                decimal bestScore = decimal.MinValue;
                for (int i = 0; i < candidates.Count; i++)
                {
                    CandidateSnapshot c = candidates[i];
                    decimal score = PositiveNetHunterScore(c, utcHour);
                    if (best == null || score > bestScore || (score == bestScore && string.Compare(c.Id, best.Id, System.StringComparison.Ordinal) < 0))
                    {
                        best = c;
                        bestScore = score;
                    }
                }
                if (best == null)
                    return "NONE";
                System.Text.StringBuilder builder = new System.Text.StringBuilder();
                AppendCandidateBrief(builder, best);
                return builder.ToString();
            }
            int limit = candidates.Count < max ? candidates.Count : max;
            for (int i = 0; i < limit; i++)
            {
                int bestIdx = i;
                decimal bestScore = PositiveNetHunterScore(candidates[i], utcHour);
                for (int j = i + 1; j < candidates.Count; j++)
                {
                    decimal score = PositiveNetHunterScore(candidates[j], utcHour);
                    if (score > bestScore || (score == bestScore && string.Compare(candidates[j].Id, candidates[bestIdx].Id, System.StringComparison.Ordinal) < 0))
                    {
                        bestIdx = j;
                        bestScore = score;
                    }
                }
                if (bestIdx != i)
                {
                    CandidateSnapshot temp = candidates[i];
                    candidates[i] = candidates[bestIdx];
                    candidates[bestIdx] = temp;
                }
            }
            System.Text.StringBuilder builder2 = new System.Text.StringBuilder();
            for (int i = 0; i < limit; i++)
            {
                if (i > 0)
                    builder2.Append(",");
                AppendCandidateBrief(builder2, candidates[i]);
            }
            return builder2.Length == 0 ? "NONE" : builder2.ToString();
        }

        private static void AppendCandidateBrief(System.Text.StringBuilder builder, CandidateSnapshot candidate)
        {
            if (builder == null)
                return;
            if (candidate == null)
            {
                builder.Append("NONE");
                return;
            }
            if (candidate.CachedBrief == null)
            {
                System.Text.StringBuilder briefSb = new System.Text.StringBuilder();
                briefSb.Append(candidate.Id);
                briefSb.Append("(n:");
                briefSb.Append(KernelText.Format(candidate.ExpectedNetBps));
                briefSb.Append(",m:");
                briefSb.Append(KernelText.Format(candidate.MoveToCostRatio));
                briefSb.Append(",f:");
                briefSb.Append(KernelText.Format(candidate.MakerFillAdmission));
                briefSb.Append(",g:");
                briefSb.Append(KernelText.Format(candidate.CostGapBps));
                briefSb.Append(")");
                candidate.CachedBrief = briefSb.ToString();
            }
            builder.Append(candidate.CachedBrief);
        }

        private static string BuildGateLatencySummary(List<CandidateSnapshot> candidates)
        {
            if (candidates == null || candidates.Count == 0)
                return "candidate_count=0|exact_latency=NOT_RECORDED";
            System.TimeSpan newest = System.TimeSpan.Zero;
            int withClock = 0;
            System.DateTime now = System.DateTime.UtcNow;
            for (int i = 0; i < candidates.Count; i++)
            {
                CandidateSnapshot candidate = candidates[i];
                if (candidate == null || candidate.FirstSeenUtc == System.DateTime.MinValue)
                    continue;
                withClock++;
                System.DateTime evaluated = candidate.LastEvaluatedUtc == System.DateTime.MinValue ? now : candidate.LastEvaluatedUtc;
                System.TimeSpan age = evaluated - candidate.FirstSeenUtc;
                if (age > newest)
                    newest = age;
            }
            if (latencySb == null) latencySb = new System.Text.StringBuilder();
            else latencySb.Length = 0;
            latencySb.Append("candidate_count=").Append(candidates.Count)
                .Append(",clocked=").Append(withClock)
                .Append(",max_candidate_pipeline_ms=").Append((long)newest.TotalMilliseconds)
                .Append(",exact_latency=TRACE_CLOCK_FIELDS");
            return latencySb.ToString();
        }

        private static decimal FanoutScore(CandidateSnapshot candidate, int utcHour)
        {
            if (candidate == null)
                return decimal.MinValue;
            if (candidate.CachedFanoutScore != decimal.MinValue)
                return candidate.CachedFanoutScore;
            decimal score = CandidateVectorPolicy.LawfulTier(candidate) * 1000m;
            score += GlobalOpportunitySelector.Score(candidate, utcHour);

            if (!candidate.IsPlaceholder)
                score += 50m;
            candidate.CachedFanoutScore = score;
            return score;
        }

        private static bool IsActiveTypedUniverseCandidate(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return false;
            if (candidate.IsCompatibilityFallback || candidate.IsPlaceholder)
                return false;
            if (candidate.DataSource != CandidateUniverseBuilder.Owner)
                return false;
            return HasAnyTypedEconomics(candidate);
        }

        private static bool IsPositiveNetHunterCandidate(CandidateSnapshot candidate)
        {
            if (!IsActiveTypedUniverseCandidate(candidate))
                return false;
            if (candidate.ExpectedNetBps <= 0m)
                return false;
            if (candidate.EconomicsSource == "NATIVE_CONSERVATIVE_SAME_SYMBOL_HORIZON"
                || candidate.EconomicsSource == "PLACEHOLDER_REQUIRES_NATIVE_ECONOMICS"
                || candidate.EconomicsSource == "FALLBACK_HYDRATED_ECONOMICS")
                return false;
            return true;
        }

        private static bool HasAnyTypedEconomics(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return false;
            return candidate.ExpectedMoveBps != 0m
                || candidate.TotalCostBps != 0m
                || candidate.ExpectedNetBps != 0m
                || candidate.MoveToCostRatio != 0m
                || candidate.CostGapBps != 0m;
        }

        private static decimal PositiveNetHunterScore(CandidateSnapshot candidate, int utcHour)
        {
            if (candidate == null)
                return decimal.MinValue;
            if (candidate.CachedHunterScore != decimal.MinValue)
                return candidate.CachedHunterScore;
            decimal score = CandidateVectorPolicy.LawfulTier(candidate) * 10000m;
            score += candidate.ExpectedNetBps * 100m;
            score += candidate.MoveToCostRatio * 20m;
            score -= candidate.CostGapBps;
            score += candidate.MakerFillAdmission * 10m;
            score += GlobalOpportunitySelector.Score(candidate, utcHour);

            if (!candidate.IsPlaceholder)
                score += 100m;
            candidate.CachedHunterScore = score;
            return score;
        }

        private static decimal ClosestTradeScore(CandidateSnapshot candidate, int utcHour)
        {
            if (candidate == null)
                return decimal.MinValue;
            int index = FirstFailGateIndex(candidate);
            if (index == 0)
                index = 99;
            decimal score = index * 100000m;
            score += PositiveNetHunterScore(candidate, utcHour);
            return score;
        }

        private static string BuildTypedEconomicsBreadthState(int candidateCount, int typedEconomicsCount)
        {
            if (candidateCount <= 0)
                return "NO_CANDIDATES";
            if (typedEconomicsCount <= 0)
                return "NO_TYPED_ECONOMICS";
            if (typedEconomicsCount == 1)
                return "SINGLE_TYPED_EDGE";
            if (typedEconomicsCount < 3)
                return "THIN_TYPED_BREADTH";
            return "BROAD_TYPED_BREADTH";
        }

        private static void ApplyFanoutNextWork(BestLegalNowResult result)
        {
            if (result == null)
                return;
            result.FanoutNextWork = "NONE";
            result.FanoutNextCandidateId = "NONE";
            result.FanoutNextAction = "NONE";
            result.FanoutReason = "NONE";
            if (result.SubmitAllowed)
            {
                SetFanout(result, "READY_TO_SUBMIT_MAKER_INTENT", result.BestCandidate == null ? "NONE" : result.BestCandidate.Id, "RUN_FAST_MAKER_TESTNET_PILOT", "SUBMIT_GATE_PASS");
                return;
            }
            if (string.Equals(result.FinalBlocker, "MAKER_FILL_ADMISSION_TOO_LOW", System.StringComparison.OrdinalIgnoreCase))
            {
                if (SetFanoutFromCandidate(result, "ROTATE_TO_SCOPED_SUCCESSOR", result.BestSuccessorCandidateId, result.BestSuccessorNextAction, "MAKER_FILL_BLOCKED_SUCCESSOR_AVAILABLE"))
                    return;
                if (SetFanoutFromCandidate(result, "HYDRATE_EXCHANGE_FILTERS_FOR_SCOPED_CANDIDATE", result.BestFilterHydrationCandidateId, result.BestFilterHydrationNextAction, "MAKER_FILL_BLOCKED_FILTER_HYDRATION_AVAILABLE"))
                    return;
                if (SetFanoutFromCandidate(result, "HYDRATE_TYPED_ECONOMICS_FOR_ACTIVE_CANDIDATE", result.BestHydrationCandidateId, result.BestHydrationNextAction, "MAKER_FILL_BLOCKED_HYDRATION_AVAILABLE"))
                    return;
                SetFanout(result, "REFRESH_CURRENT_BOOK_DEPTH", result.BestCandidate == null ? "NONE" : result.BestCandidate.Id, "REFRESH_BOOK_DEPTH_OR_ROTATE", "MAKER_FILL_BLOCKED_NO_PARALLEL_CANDIDATE");
                return;
            }
            if (string.Equals(result.FinalBlocker, "EXCHANGE_FILTERS_NOT_READY", System.StringComparison.OrdinalIgnoreCase))
            {
                if (SetFanoutFromCandidate(result, "HYDRATE_EXCHANGE_FILTERS_FOR_SCOPED_CANDIDATE", result.BestFilterHydrationCandidateId, result.BestFilterHydrationNextAction, "FILTER_GATE_BLOCKED"))
                    return;
            }
            if (string.Equals(result.FinalBlocker, "EXPECTED_NET_NOT_POSITIVE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(result.FinalBlocker, "MTC_BELOW_PRIORITY", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(result.FinalBlocker, "COST_GAP_POSITIVE", System.StringComparison.OrdinalIgnoreCase))
            {
                if (SetFanoutFromCandidate(result, "ROTATE_TO_POSITIVE_NET_TYPED_CANDIDATE", result.BestPositiveNetCandidateId, result.BestPositiveNetNextAction, "ECONOMICS_BLOCKED_POSITIVE_NET_SUCCESSOR_AVAILABLE"))
                    return;
                if (SetFanoutFromCandidate(result, "HYDRATE_POSITIVE_NET_HUNTER_CANDIDATE", result.PositiveNetHunterBestCandidateId, result.PositiveNetHunterNextAction, "ECONOMICS_BLOCKED_POSITIVE_NET_HUNTER_AVAILABLE"))
                    return;
                if (SetFanoutFromCandidate(result, "HYDRATE_POSITIVE_NET_TYPED_BREADTH", result.BestHydrationCandidateId, result.BestHydrationNextAction, "ECONOMICS_BLOCKED_NEEDS_BREADTH"))
                    return;

                SetFanout(result, "HYDRATE_POSITIVE_NET_TYPED_BREADTH", result.BestCandidate == null ? "NONE" : result.BestCandidate.Id, "HYDRATE_POSITIVE_NET_TYPED_BREADTH", "ECONOMICS_BLOCKED_NO_PARALLEL_CANDIDATE");
                return;
            }
            if (string.Equals(result.FinalBlocker, "CARD_INCOMPLETE_NON_EXECUTABLE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(result.FinalBlocker, "COST_OBJECT_INCOMPLETE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(result.FinalBlocker, "RISK_SIZE_NOT_DERIVABLE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(result.FinalBlocker, "HORIZON_TYPED_ECONOMICS_MISSING", System.StringComparison.OrdinalIgnoreCase))
            {
                if (SetFanoutFromCandidate(result, "HYDRATE_TYPED_ECONOMICS_FOR_ACTIVE_CANDIDATE", result.BestHydrationCandidateId, result.BestHydrationNextAction, "TYPED_ECONOMICS_OR_CARD_BLOCKED"))
                    return;
            }
            /*

            */
            if (SetFanoutFromCandidate(result, "HYDRATE_TYPED_ECONOMICS_FOR_ACTIVE_CANDIDATE", result.BestHydrationCandidateId, result.BestHydrationNextAction, "IDLE_HYDRATION_AVAILABLE"))
                return;
            /*

            */
            SetFanout(result, "WAIT_NEXT_KERNEL_CYCLE", result.BestCandidate == null ? "NONE" : result.BestCandidate.Id, result.NextAction, "NO_PARALLEL_REPAIR_AVAILABLE");
        }

        private static bool SetFanoutFromCandidate(BestLegalNowResult result, string work, string candidateId, string action, string reason)
        {
            string safeCandidate = KernelText.FirstNonNone(candidateId, "NONE");
            if (string.Equals(safeCandidate, "NONE", System.StringComparison.OrdinalIgnoreCase))
                return false;
            SetFanout(result, work, safeCandidate, KernelText.FirstNonNone(action, "WAIT_NEXT_KERNEL_CYCLE"), reason);
            return true;
        }

        private static void SetFanout(BestLegalNowResult result, string work, string candidateId, string action, string reason)
        {
            if (result == null)
                return;
            result.FanoutNextWork = KernelText.FirstNonNone(work, "NONE");
            result.FanoutNextCandidateId = KernelText.FirstNonNone(candidateId, "NONE");
            result.FanoutNextAction = KernelText.FirstNonNone(action, "WAIT_NEXT_KERNEL_CYCLE");
            result.FanoutReason = KernelText.FirstNonNone(reason, "NONE");
        }

        private static bool IsRotationSuccessorCandidate(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return false;
            if (candidate.IsCompatibilityFallback || candidate.IsPlaceholder)
                return false;
            if (candidate.DataSource != CandidateUniverseBuilder.Owner)
                return false;
            if (candidate.EconomicsSource == "PLACEHOLDER_REQUIRES_NATIVE_ECONOMICS"
                || candidate.EconomicsSource == "NATIVE_CONSERVATIVE_SAME_SYMBOL_HORIZON"
                || candidate.EconomicsSource == "FALLBACK_HYDRATED_ECONOMICS"
                || candidate.CurrentBlocker == "HORIZON_TYPED_ECONOMICS_MISSING")
                return false;
            if (candidate.EntryLimitPrice <= 0m || candidate.Quantity <= 0m || candidate.SizeUsdt <= 0m || candidate.Leverage <= 0)
                return false;
            if (candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)
                return false;
            if (candidate.ExpectedNetBps <= 0m)
                return false;
            decimal midPrice = (candidate.BookBidPrice + candidate.BookAskPrice) / 2m;
            decimal atrVal = midPrice > 0m ? VolatilityEngine.Instance.GetAtrBps(candidate.Symbol, midPrice) : 0m;
            if (atrVal <= 0m && midPrice > 0m)
                atrVal = VolatilityEngine.Instance.GetStandardDeviationBps(candidate.Symbol, midPrice);
            bool isLowVol = atrVal < 15.0m;
            bool isTestnetOrProbation = string.Equals(candidate.MainnetState, "LOCKED_NO_PROOF", System.StringComparison.OrdinalIgnoreCase);
            string regime = MarketRegimeDetector.Instance.Detect(candidate.Symbol, candidate.BookBidPrice, candidate.BookAskPrice, candidate.Horizon);
            bool isTrending = string.Equals(regime, "TRENDING_UP", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(regime, "TRENDING_DOWN", System.StringComparison.OrdinalIgnoreCase);

            decimal effectiveMinMtc = CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio;
            if (candidate.MoveToCostRatio < effectiveMinMtc)
                return false;

            if (candidate.CostGapBps > 0m)
                return false;
            if (candidate.ExecutableSide == "LONG")
            {
                if (candidate.OrderBookImbalance < -0.3000m)
                    return false;
            }
            else if (candidate.ExecutableSide == "SHORT")
            {
                if (candidate.OrderBookImbalance > 0.3000m)
                    return false;
            }
            return true;
        }

        private static bool IsPositiveNetSuccessorCandidate(CandidateSnapshot candidate)
        {
            if (!IsRotationSuccessorCandidate(candidate))
                return false;
            if (candidate.ExpectedNetBps <= 0m)
                return false;
            if (candidate.MoveToCostRatio < CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio)
                return false;
            if (candidate.CostGapBps > 0m)
                return false;
            return true;
        }

        private static bool IsHydrationCandidate(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return false;
            if (candidate.IsCompatibilityFallback)
                return false;

            return candidate.IsPlaceholder
                || candidate.CurrentBlocker == "HORIZON_TYPED_ECONOMICS_MISSING"
                || candidate.EconomicsSource == "PLACEHOLDER_REQUIRES_NATIVE_ECONOMICS"
                || candidate.EconomicsSource == "NATIVE_CONSERVATIVE_SAME_SYMBOL_HORIZON";
        }

        private static decimal RotationSuccessorScore(CandidateSnapshot candidate, int utcHour)
        {
            if (candidate == null)
                return decimal.MinValue;
            decimal score = GlobalOpportunitySelector.Score(candidate, utcHour);
            if (candidate.EconomicsSource == "NATIVE_SESSION_FIELDS")
                score += 1000m;
            if (IsHotLaneCandidate(candidate))
                score += 500m;
            if (candidate.MakerFillAdmission >= candidate.MinMakerFillAdmissionRequired)
                score += 250m;
            return score;
        }

        private static decimal HydrationCandidateScore(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return decimal.MinValue;
            decimal score = 0m;

            if (candidate.MakerFillAdmission > 0m)
                score += candidate.MakerFillAdmission * 20m;
            if (candidate.ExposureVerdict == "FLAT_OR_NONE"
                || candidate.ExposureVerdict == "KNOWN_OWN_MANAGED")
                score += 25m;
            if (candidate.DataSource == CandidateUniverseBuilder.Owner)
                score += 50m;
            return score;
        }

        private static string FirstFailBlocker(CandidateSnapshot candidate)
        {
            string gate = FirstFailGate(candidate);
            if (gate == "NONE")
                return "NONE";
            if (gate == "safety")
                return "EXCHANGE_EXPOSURE_NOT_FLAT_OR_KNOWN_OWN";
            if (gate == "route_style")
                return "ROUTE_OR_STYLE_NOT_MAKER";
            if (gate == "policy")
                return "POLICY_BLOCKED";
            // OOS validation removed
            if (gate == "confluence")
                return "TIMEFRAME_CONFLUENCE_BLOCKED";
            if (gate == "vol_squeeze")
                return "VOLATILITY_SQUEEZE_BLOCKED";
            if (gate == "typed_economics")
                return "HORIZON_TYPED_ECONOMICS_MISSING";
            if (gate == "risk_sizing")
                return "RISK_SIZE_NOT_DERIVABLE";
            if (gate == "exchange_filters")
                return "EXCHANGE_FILTERS_NOT_READY";
            if (gate == "card_fields")
                return "CARD_INCOMPLETE_NON_EXECUTABLE";
            if (gate == "book_post_only")
                return KernelText.BuildGateBlocker(candidate);
            if (gate == "net")
                return "EXPECTED_NET_NOT_POSITIVE";
            if (gate == "mtc")
                return "MTC_BELOW_PRIORITY";
            if (gate == "cost_gap")
                return "COST_GAP_POSITIVE";
            if (gate == "maker_fill")
                return "MAKER_FILL_ADMISSION_TOO_LOW";
            if (gate == "submit")
                return KernelText.FirstNonNone(candidate.CurrentBlocker, candidate.GateBlocker, "SUBMIT_NOT_ALLOWED");
            return KernelText.BuildGateBlocker(candidate);
        }

        private static string FirstFailGate(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return "safety";
            if (candidate.CachedFirstFailGate != null)
                return candidate.CachedFirstFailGate;
            string fail = CalculateFirstFailGate(candidate);
            candidate.CachedFirstFailGate = fail;
            candidate.CachedFirstFailGateIndex = GateIndex(fail);
            return fail;
        }

        private static int FirstFailGateIndex(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return 1;
            if (candidate.CachedFirstFailGate == null)
            {
                FirstFailGate(candidate);
            }
            return candidate.CachedFirstFailGateIndex;
        }

        private static string CalculateFirstFailGate(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return "safety";
            if (candidate.ExposureVerdict != "FLAT_OR_NONE"
                && candidate.ExposureVerdict != "KNOWN_OWN_MANAGED")
                return "safety";
            if (candidate.Route != "USDT_MAKER"
                || candidate.Style != "MAKER_POST_ONLY")
                return "route_style";
            if (IsPolicyFail(candidate.PolicyVerdict))
                return "policy";
            if (IsTimeframeConfluenceBlocked(candidate))
                return "confluence";
            if (candidate.IsPlaceholder
                || candidate.CurrentBlocker == "HORIZON_TYPED_ECONOMICS_MISSING"
                || candidate.EconomicsSource == "PLACEHOLDER_REQUIRES_NATIVE_ECONOMICS"
                || candidate.EconomicsSource == "NATIVE_CONSERVATIVE_SAME_SYMBOL_HORIZON")
                return "typed_economics";
            if (candidate.RiskSizingVerdict == "RISK_SIZE_NOT_DERIVABLE"
                || candidate.Quantity <= 0m
                || candidate.SizeUsdt <= 0m
                || candidate.Leverage <= 0)
                return "risk_sizing";
            if (IsVolatilitySqueezeBlocked(candidate))
                return "vol_squeeze";
            if (candidate.ExchangeFilterStatus != "EXCHANGE_FILTERS_READY")
                return "exchange_filters";
            if (candidate.EntryLimitPrice <= 0m)
                return "card_fields";
            if (candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)
                return "book_post_only";
            if (candidate.ExecutableSide == "LONG"
                && candidate.EntryLimitPrice >= candidate.BookAskPrice)
                return "book_post_only";
            if (candidate.ExecutableSide == "SHORT"
                && candidate.EntryLimitPrice <= candidate.BookBidPrice)
                return "book_post_only";
            if (candidate.ExpectedNetBps <= 0m)
                return "net";
            if (candidate.MoveToCostRatio < CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio)
                return "mtc";
            if (candidate.CostGapBps > 0m)
                return "cost_gap";
            if (candidate.MakerFillAdmission < candidate.MinMakerFillAdmissionRequired)
                return "maker_fill";
            string microBlocker = MicrostructureFilters.Evaluate(candidate);
            if (microBlocker != "NONE")
                return "microstructure";
            if (candidate.CurrentBlocker != "NONE"
                || candidate.GateBlocker != "NONE"
                || !candidate.SubmitAllowed)
                return "submit";
            return "NONE";
        }

        private static bool IsHotLaneCandidate(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return false;
            int index = FirstFailGateIndex(candidate);
            return index == 10
                || index == 11
                || index == 12
                || index == 13;
        }

        private static bool IsPolicyFail(string verdict)
        {
            if (string.IsNullOrEmpty(verdict))
                return false;
            if (verdict == "NONE" || verdict == "PASS" || verdict == "ALLOWED" || verdict == "none" || verdict == "pass" || verdict == "allowed")
                return false;
            string safe = KernelText.FirstNonNone(verdict, "UNKNOWN");
            return safe.IndexOf("KILLED", System.StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FORBIDDEN", System.StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("SUPPRESSED", System.StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FAIL", System.StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("BLOCK", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static int GateIndex(string gate)
        {
            if (gate == "NONE")
                return 0;
            if (gate == "safety")
                return 1;
            if (gate == "route_style")
                return 2;
            if (gate == "policy")
                return 3;
            if (gate == "oos")
                return 4;
            if (gate == "typed_economics")
                return 5;
            if (gate == "risk_sizing")
                return 6;
            if (gate == "exchange_filters")
                return 7;
            if (gate == "card_fields")
                return 8;
            if (gate == "book_post_only")
                return 9;
            if (gate == "net")
                return 10;
            if (gate == "mtc")
                return 11;
            if (gate == "cost_gap")
                return 12;
            if (gate == "maker_fill")
                return 13;
            if (gate == "microstructure")
                return 14;
            if (gate == "submit")
                return 15;
            if (gate == "confluence")
                return 16;
            if (gate == "vol_squeeze")
                return 17;
            return 99;
        }

        private static void AppendInt(System.Text.StringBuilder sb, int val)
        {
            if (val < 0)
            {
                sb.Append("-");
                val = -val;
            }
            sb.Append(val);
        }

        private static long PowerOf10(int precision)
        {
            long res = 1;
            for (int i = 0; i < precision; i++)
            {
                res *= 10;
            }
            return res;
        }

        private static void AppendDecimal(System.Text.StringBuilder sb, decimal val, int precision)
        {
            if (val < 0)
            {
                sb.Append("-");
                val = -val;
            }
            val = decimal.Round(val, precision, System.MidpointRounding.AwayFromZero);
            decimal integerPart = decimal.Truncate(val);
            decimal fractionalPart = val - integerPart;
            sb.Append((long)integerPart);
            if (precision > 0)
            {
                sb.Append(".");
                long scale = PowerOf10(precision);
                long fractionValue = (long)(fractionalPart * scale);
                long temp = fractionValue;
                int digits = 0;
                while (temp > 0)
                {
                    digits++;
                    temp /= 10;
                }
                if (digits == 0)
                {
                    digits = 1;
                }
                int leadingZeros = precision - digits;
                for (int i = 0; i < leadingZeros; i++)
                {
                    sb.Append("0");
                }
                if (fractionValue > 0)
                {
                    sb.Append(fractionValue);
                }
                else if (precision > 0)
                {
                    sb.Append("0");
                }
            }
        }

        private static bool IsTimeframeConfluenceBlocked(CandidateSnapshot candidate)
        {
            if (candidate == null) return false;
            string horizon = candidate.Horizon;
            if (string.IsNullOrEmpty(horizon)) return false;

            string h = horizon.Trim();
            string h1 = null;
            string h2 = null;

            string[] canonical = ExecutionParams.GetHorizonMenu();
            int idx = -1;
            for (int i = 0; i < canonical.Length; i++)
            {
                if (string.Equals(canonical[i], h, System.StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            if (idx >= 0)
            {
                if (idx + 1 < canonical.Length) h1 = canonical[idx + 1];
                if (idx + 2 < canonical.Length) h2 = canonical[idx + 2];
            }
            else
            {
                h1 = "4h";
            }

            bool isLong = string.Equals(candidate.ExecutableSide, "BUY", System.StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(candidate.ExecutableSide, "LONG", System.StringComparison.OrdinalIgnoreCase);

            if (h1 != null)
            {
                string regime = MarketRegimeDetector.Instance.Detect(candidate.Symbol, candidate.BookBidPrice, candidate.BookAskPrice, h1);
                if (regime != null)
                {
                    if (isLong)
                    {
                        if (string.Equals(regime, "TRENDING_DOWN", System.StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(regime, "VIOLENT_SQUEEZE_DOWN", System.StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    else
                    {
                        if (string.Equals(regime, "TRENDING_UP", System.StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(regime, "VIOLENT_SQUEEZE_UP", System.StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }

            if (h2 != null)
            {
                string regime = MarketRegimeDetector.Instance.Detect(candidate.Symbol, candidate.BookBidPrice, candidate.BookAskPrice, h2);
                if (regime != null)
                {
                    if (isLong)
                    {
                        if (string.Equals(regime, "TRENDING_DOWN", System.StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(regime, "VIOLENT_SQUEEZE_DOWN", System.StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    else
                    {
                        if (string.Equals(regime, "TRENDING_UP", System.StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(regime, "VIOLENT_SQUEEZE_UP", System.StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static bool IsVolatilitySqueezeBlocked(CandidateSnapshot candidate)
        {
            if (candidate == null) return false;
            decimal mid = (candidate.BookBidPrice + candidate.BookAskPrice) / 2m;
            if (mid <= 0m) return false;

            decimal atr = VolatilityEngine.Instance.GetAtrBps(candidate.Symbol, mid);
            if (atr <= 0m) return false;

            decimal stdDev = VolatilityEngine.Instance.GetStandardDeviationBps(candidate.Symbol, mid);
            decimal volScale = stdDev / atr;
            decimal floor = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.VolatilityFloor;
            return volScale < floor;
        }

    }
}
