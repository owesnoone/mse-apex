using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        private static string BuildDecisionCardTruthLine(
            ExecutionSessionState session,
            string symbol,
            string side,
            string horizon,
            decimal qty,
            int leverage,
            string state,
            string blocker)
        {
            string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
            DateTime nowUtc = DateTime.UtcNow;
            string safeHorizon = NormalizeDecisionHorizon(horizon);
            string ideaSide = NormalizeDecisionSide(side);
            bool blocked = IsDecisionBlocked(state, blocker);
            int ttlSec = BuildDecisionCardTtlSeconds(safeHorizon);
            int horizonDueSec = BuildDecisionCardHorizonDueSeconds(safeHorizon);
            DateTime expiresUtc = nowUtc.AddSeconds(ttlSec);
            DateTime horizonDueUtc = nowUtc.AddSeconds(horizonDueSec);
            decimal price = session == null ? 0m : session.EntryLimitPrice;
            decimal bid = session == null ? 0m : session.BookBidPrice;
            decimal ask = session == null ? 0m : session.BookAskPrice;
            DecisionPriceSource priceSource = ResolveDecisionPriceSource(session, readback, ideaSide, price, bid, ask, nowUtc);
            bid = priceSource.Bid;
            ask = priceSource.Ask;
            price = priceSource.MakerReferencePrice;
            decimal entryReferencePrice = priceSource.EntryReferencePrice;
            string costSeedCard = "symbol=" + SafeRuntimeToken(symbol)
                + "|idea_side=" + SafeRuntimeToken(ideaSide)
                + "|side=" + SafeRuntimeToken(ideaSide)
                + "|horizon=" + SafeRuntimeToken(safeHorizon)
                + "|bid=" + bid.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                + "|ask=" + ask.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                + "|entry_reference_price=" + entryReferencePrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                + "|entry_limit_price=" + price.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                + "|qty=" + qty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture);
            RuntimeCanonicalCostModel canonicalCost = BuildRuntimeCanonicalCostModel(session, costSeedCard, string.Empty, readback, symbol + "_" + ideaSide + "_" + safeHorizon);
            decimal spreadBps = canonicalCost.SpreadBps;
            decimal expectedMoveBps = canonicalCost.ExpectedMoveBps;
            decimal feeBps = canonicalCost.FeeBps;
            decimal slippageBps = canonicalCost.SlippageBps;
            decimal totalCostBps = canonicalCost.TotalCostBps;
            decimal expectedNetBps = canonicalCost.ExpectedNetBps;
            decimal maxCostBps = canonicalCost.MaxCostBps;
            decimal costGross = canonicalCost.CostGross;
            decimal maxCostGross = canonicalCost.MaxCostGross;
            decimal mtc = canonicalCost.MoveToCostRatio;
            decimal fullyLoadedNet = blocked ? 0m : canonicalCost.FullyLoadedNet;
            decimal mtcGap = canonicalCost.MtcGap;
            decimal costGrossGap = canonicalCost.CostGrossGap;
            decimal netGap = blocked ? Math.Max(0m, MinFastMakerPrecheckNetUsdt - fullyLoadedNet) : canonicalCost.NetGap;
            string costFailReason = blocked && string.Equals(canonicalCost.CostFailReason, "NONE", StringComparison.OrdinalIgnoreCase)
                ? BuildCanonicalCostGateText(canonicalCost)
                : canonicalCost.CostFailReason;
            decimal confidence = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.Confidence),
                ExtractDelimitedValue(readback, ReadbackKeys.ConfidenceScore),
                session == null ? null : session.EdgeQuality10PassProbabilityHint.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
                "0.5000"), 0.50m);
            decimal uncertainty = BuildDecisionUncertaintyFromReadback(readback, session);
            string microVerdict = spreadBps > 0m && spreadBps <= 5m ? "MICROSTRUCTURE_PASS" : "MICROSTRUCTURE_SHADOW_ONLY";
            PriceScaleInfo scaleInfo = NormalizeSymbolPriceScale(symbol);
            string priceScaleVerdict = priceSource.Status.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0
                ? (string.Equals(scaleInfo.ScaleFamily, "THOUSAND_TOKEN_CONTRACT", StringComparison.OrdinalIgnoreCase) ? "PRICE_SCALE_OK_1000_CONTRACT_PENDING_OUTCOME" : "PRICE_SCALE_OK_PENDING_OUTCOME")
                : "PRICE_SCALE_PENDING_PRICE_DATA";
            string probability = BuildProbabilityBundle(ideaSide, confidence, uncertainty, fullyLoadedNet, mtc, microVerdict);
            string cardId = BuildDeterministicShortHash("decision|" + SafeText(symbol, "NONE") + "|" + ideaSide + "|" + safeHorizon + "|" + price.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) + "|" + qty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) + "|" + nowUtc.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture));
            bool executableSide = !blocked
                && (string.Equals(ideaSide, "LONG", StringComparison.OrdinalIgnoreCase) || string.Equals(ideaSide, "SHORT", StringComparison.OrdinalIgnoreCase));
            string finalDecision = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && executableSide
                ? ideaSide
                : "NO_TRADE";
            string executableSideText = executableSide ? ideaSide : "NONE";
            string decisionLabel = executableSide
                ? "EXECUTABLE_" + ideaSide + "_ALLOWED"
                : (string.Equals(ideaSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase) ? "NO_TRADE_SELECTED" : "IDEA_" + ideaSide + "_REJECTED");
            string blockedNetBasis = blocked ? "NOT_EXECUTABLE" : "CANONICAL_CANDIDATE_ECONOMICS";
            string completeness = BuildCardCompletenessVerdict(symbol, safeHorizon, entryReferencePrice, price);
            if (blocked && string.Equals(completeness, "CARD_COMPLETE", StringComparison.OrdinalIgnoreCase))
                completeness = "CARD_COMPLETE_SHADOW_ONLY";
            string reasonRoot = BuildReasonRoot(blocker, ideaSide, microVerdict);
            string reasonTree = BuildCanonicalReasonTree(reasonRoot, blocker);
            string makerPrecheck = string.Equals(blocker, "MAKER_PRECHECK_NOT_PASS", StringComparison.OrdinalIgnoreCase)
                ? "FAST_MAKER_PRECHECK_BLOCKED"
                : (blocked ? "FAST_MAKER_PRECHECK_NOT_EVALUATED_EARLIER_GATE" : "FAST_MAKER_PRECHECK_PASS");
            string makerPrecheckDetail = string.Equals(blocker, "MAKER_PRECHECK_NOT_PASS", StringComparison.OrdinalIgnoreCase)
                ? FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker), "MAKER_PRECHECK_NOT_PASS")
                : (blocked ? blocker : "NONE");
            string makerPostOnlyCross = BuildPacketEntryPriceQuality(new DryGatePacket { Side = ideaSide, Bid = bid, Ask = ask, EntryPrice = price });
            string makerFilterStatus = blocker.IndexOf("FILTER", StringComparison.OrdinalIgnoreCase) >= 0 ? blocker : (qty > 0m && price > 0m ? "FILTERS_READY_PROXY" : "FILTERS_WAIT_RISK_SIZE");
            string makerBookStatus = priceSource.Status.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0 ? "MAKER_BOOK_READY" : "MAKER_BOOK_NOT_READY";
            string riskSizeStatus = qty > 0m && price > 0m ? "RISK_SIZE_POSITIVE" : "RISK_SIZE_ZERO";
            return "id=" + cardId
                + "|state=" + SafeRuntimeToken(state)
                + "|blocker=" + SafeRuntimeToken(blocker)
                + "|canonical_execution_blocker=" + SafeRuntimeToken(blocker)
                + "|canonical_execution_next_action=NONE"
                + "|auto_rearm=NOT_EVALUATED"
                + "|auto_rearm_blocker=NONE"
                + "|proof_slot_status=NOT_EVALUATED"
                + "|slot_capacity=NOT_EVALUATED"
                + "|submit_exact_match=NOT_EVALUATED"
                + "|global_opportunity_candidates=0"
                + "|legal_executable_candidates=0"
                + "|opportunity_rotation_decision=NONE"
                + "|next_opportunity_target=NONE"
                + "|best_opportunity_blocker=NONE"
                + "|best_opportunity_mtc=0"
                + "|best_top2_mtc=0"
                + "|edge_factory_rank=0"
                + "|edge_factory_candidates=0"
                + "|legal_candidate_race=NOT_EVALUATED"
                + "|topn_horizon_count=7"
                + "|selected_legal_horizon=NONE"
                + "|symbol=" + SafeRuntimeToken(symbol)
                + "|raw_symbol=" + SafeRuntimeToken(scaleInfo.RawSymbol)
                + "|normalized_symbol=" + SafeRuntimeToken(scaleInfo.NormalizedSymbol)
                + "|contract_multiplier=" + scaleInfo.ContractMultiplier.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
                + "|idea_side=" + SafeRuntimeToken(ideaSide)
                + "|executable_side=" + SafeRuntimeToken(executableSideText)
                + "|side=" + SafeRuntimeToken(ideaSide)
                + "|horizon=" + SafeRuntimeToken(safeHorizon)
                + "|route=USDT_MAKER|style=MAKER_POST_ONLY"
                + "|size_usdt=" + FormatRuntimeDecimal(qty * price, 4)
                + "|qty=" + FormatRuntimeDecimal(qty, 8)
                + "|unit_verdict=" + SafeRuntimeToken(canonicalCost.UnitConsistencyVerdict)
                + "|unit_detail=" + SafeRuntimeToken(CompactTruthToken(canonicalCost.UnitMismatchDetail, 72))
                + "|expected_net_bps=" + FormatRuntimeDecimal(expectedNetBps, 4)
                + "|mtc=" + FormatRuntimeDecimal(mtc, 4)
                + "|maker_precheck=" + SafeRuntimeToken(makerPrecheck)
                + "|maker_precheck_detail=" + SafeRuntimeToken(makerPrecheckDetail)
                + "|maker_post_only_cross=" + SafeRuntimeToken(makerPostOnlyCross)
                + "|maker_filter_status=" + SafeRuntimeToken(makerFilterStatus)
                + "|maker_book_status=" + SafeRuntimeToken(makerBookStatus)
                + "|risk_size_status=" + SafeRuntimeToken(riskSizeStatus)
                + "|price_status=" + SafeRuntimeToken(priceSource.Status)
                + "|price_source=" + SafeRuntimeToken(priceSource.Source)
                + "|expected_move_bps=" + FormatRuntimeDecimal(expectedMoveBps, 4)
                + "|created_utc=" + FormatRuntimeUtc(nowUtc)
                + "|israel=" + BuildIsraelTimeText(nowUtc)
                + "|ttl_sec=" + ttlSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|expires_utc=" + FormatRuntimeUtc(expiresUtc)
                + "|horizon_due_utc=" + FormatRuntimeUtc(horizonDueUtc)
                + "|bid=" + FormatRuntimeDecimal(bid, 8)
                + "|ask=" + FormatRuntimeDecimal(ask, 8)
                + "|entry_reference_price=" + FormatRuntimeDecimal(entryReferencePrice, 8)
                + "|entry_limit_price=" + FormatRuntimeDecimal(price, 8)
                + "|price_source=" + SafeRuntimeToken(priceSource.Source)
                + "|price_source_utc=" + SafeRuntimeToken(priceSource.SourceUtc)
                + "|price_age_sec=" + SafeRuntimeToken(priceSource.AgeSec)
                + "|price_status=" + SafeRuntimeToken(priceSource.Status)
                + "|price_scale_verdict=" + SafeRuntimeToken(priceScaleVerdict)
                + "|price_fallback_reason=" + SafeRuntimeToken(priceSource.FallbackReason)
                + "|spread_bps=" + FormatRuntimeDecimal(spreadBps, 4)
                + "|fee_bps=" + FormatRuntimeDecimal(feeBps, 4)
                + "|spread_cost_bps=" + FormatRuntimeDecimal(spreadBps, 4)
                + "|slippage_bps=" + FormatRuntimeDecimal(slippageBps, 4)
                + "|depth_bps=" + FormatRuntimeDecimal(canonicalCost.DepthBps, 4)
                + "|fill_risk_bps=" + FormatRuntimeDecimal(canonicalCost.FillRiskBps, 4)
                + "|exit_cost_bps=" + FormatRuntimeDecimal(canonicalCost.ExitCostBps, 4)
                + "|total_cost_bps=" + FormatRuntimeDecimal(totalCostBps, 4)
                + "|expected_net_bps=" + FormatRuntimeDecimal(expectedNetBps, 4)
                + "|max_cost_bps=" + FormatRuntimeDecimal(maxCostBps, 4)
                + "|funding_estimate=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FundingEstimate), "0.0000"))
                + "|cost_gross=" + FormatRuntimeDecimal(costGross, 4)
                + "|max_cost_gross=" + FormatRuntimeDecimal(maxCostGross, 4)
                + "|move_to_cost_ratio=" + FormatRuntimeDecimal(mtc, 4)
                + "|fully_loaded_net=" + FormatRuntimeDecimal(fullyLoadedNet, 4)
                + "|mtc_gap=" + FormatRuntimeDecimal(mtcGap, 4)
                + "|cost_gross_gap=" + FormatRuntimeDecimal(costGrossGap, 4)
                + "|cost_gap_bps=" + FormatRuntimeDecimal(canonicalCost.CostGapBps, 4)
                + "|net_gap=" + FormatRuntimeDecimal(netGap, 4)
                + "|net_gap_bps=" + FormatRuntimeDecimal(canonicalCost.NetGapBps, 4)
                + "|cost_fail_reason=" + SafeRuntimeToken(costFailReason)
                + "|cost_basis=" + SafeRuntimeToken(canonicalCost.Basis)
                + "|cost_source=" + SafeRuntimeToken(canonicalCost.Source)
                + "|dominant_cost_component=" + SafeRuntimeToken(canonicalCost.DominantComponent)
                + "|cost_repair_path=" + SafeRuntimeToken(BuildCanonicalCostRepairPath(canonicalCost))
                + "|required_move_bps=" + FormatRuntimeDecimal(BuildRequiredMoveBpsForMtc(canonicalCost), 4)
                + "|spread_now_bps=" + FormatRuntimeDecimal(canonicalCost.SpreadBps, 4)
                + "|spread_target_bps=" + FormatRuntimeDecimal(BuildCanonicalSpreadTargetBps(canonicalCost), 4)
                + "|depth_gap=" + FormatRuntimeDecimal(BuildCanonicalDepthGapBps(canonicalCost), 4)
                + "|expected_move_gap_bps=" + FormatRuntimeDecimal(Math.Max(0m, BuildRequiredMoveBpsForMtc(canonicalCost) - canonicalCost.ExpectedMoveBps), 4)
                + "|cost_component_match=" + canonicalCost.ComponentMatch.ToString().ToLowerInvariant()
                + "|unit_verdict=" + SafeRuntimeToken(canonicalCost.UnitConsistencyVerdict)
                + "|unit_detail=" + SafeRuntimeToken(CompactTruthToken(canonicalCost.UnitMismatchDetail, 72))
                + "|blocked_net_basis=" + blockedNetBasis
                + "|" + probability
                + "|confidence=" + FormatRuntimeDecimal(confidence, 4)
                + "|uncertainty=" + FormatRuntimeDecimal(uncertainty, 4)
                + "|size_usdt=" + FormatRuntimeDecimal(qty * price, 4)
                + "|qty=" + FormatRuntimeDecimal(qty, 8)
                + "|recommended_leverage=" + leverage.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|max_leverage=5"
                + "|precheck_verdict=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "UNKNOWN"))
                + "|side_verdict=" + SafeRuntimeToken(FirstNonNone(session == null ? null : session.SideSelectionVerdict, "UNKNOWN"))
                + "|live_admission=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LiveSymbolAdmissionVerdict), "UNKNOWN"))
                + "|blocker=" + SafeRuntimeToken(blocker)
                + "|root_blocker=" + SafeRuntimeToken(reasonRoot)
                + "|top_blockers=" + SafeRuntimeToken(reasonRoot + "," + SafeRuntimeToken(blocker) + "," + microVerdict)
                + "|reason_tree=" + SafeRuntimeToken(reasonTree)
                + "|card_completeness=" + completeness
                + "|decision_label=" + decisionLabel
                + "|final_decision=" + SafeRuntimeToken(finalDecision);
        }


        private static string FindRankedRejectRowForCandidate(string rankedRejects, string symbol, string side, string horizon)
        {
            string safe = SafeText(rankedRejects, string.Empty);
            if (string.IsNullOrWhiteSpace(safe))
                return string.Empty;
            string key = SafeRuntimeToken(symbol) + "_" + SafeRuntimeToken(side).ToUpperInvariant() + "_" + BuildNormalizeCostHorizon(horizon);
            string symbolPrefix = SafeRuntimeToken(symbol) + "_";
            string[] rows = safe.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string symbolFallback = string.Empty;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string rowBody = eq >= 0 ? row.Substring(eq + 1) : row;
                string rowKey = rowBody;
                int pipe = rowKey.IndexOf('|');
                if (pipe >= 0)
                    rowKey = rowKey.Substring(0, pipe);
                if (string.Equals(rowKey, key, StringComparison.OrdinalIgnoreCase))
                    return rowBody;
                if (rowKey.StartsWith(symbolPrefix, StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(symbolFallback))
                    symbolFallback = rowBody;
            }
            return symbolFallback;
        }


        private static string BuildRiskSizingTruthLine(ExecutionSessionState session, UnifiedExchangeClient testnetClient)
        {
            string card = SafeText(session == null ? null : session.DecisionCardTruth, "NONE");
            string scan = SafeText(session == null ? null : session.CandidateScanTruth, "NONE");
            string symbol = FirstNonNone(
                ExtractDecisionTruthValue(card, "symbol"),
                ExtractDelimitedValue(scan, "symbol"),
                ExtractCandidateKeyPart(ExtractDelimitedValue(scan, "best"), 0),
                "NONE");
            decimal minNotional = ParseDecimal(FirstNonNone(
                ExtractDecisionTruthValue(card, "min_notional"),
                ExtractDelimitedValue(scan, "min_notional"),
                "0"), 0m);
            decimal stepSize = ParseDecimal(FirstNonNone(
                ExtractDecisionTruthValue(card, "step_size"),
                ExtractDelimitedValue(scan, "step_size"),
                "0"), 0m);
            decimal tickSize = ParseDecimal(FirstNonNone(
                ExtractDecisionTruthValue(card, "tick_size"),
                ExtractDelimitedValue(scan, "tick_size"),
                "0"), 0m);
            string filterSource = "CARD_OR_SCAN";
            if (testnetClient != null
                && !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && (minNotional <= 0m || stepSize <= 0m || tickSize <= 0m))
            {
                try
                {
                    BinanceFuturesSymbolInfo info = testnetClient.GetFuturesSymbolInfo(symbol);
                    if (info != null && info.Success && string.Equals(info.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
                    {
                        if (minNotional <= 0m && info.MinNotional > 0m)
                            minNotional = info.MinNotional;
                        if (stepSize <= 0m && info.StepSize > 0m)
                            stepSize = info.StepSize;
                        if (tickSize <= 0m && info.TickSize > 0m)
                            tickSize = info.TickSize;
                        filterSource = "DIRECT_TESTNET_SYMBOL_INFO";
                    }
                }
                catch
                {
                }
            }
            string exchangeFilterStatus = minNotional > 0m && stepSize > 0m && tickSize > 0m
                ? "EXCHANGE_FILTERS_READY"
                : "EXCHANGE_FILTERS_INCOMPLETE";
            return "state=RISK_SIZED_FROM_CARD"
                + "|symbol=" + SafeRuntimeToken(symbol)
                + "|size_usdt=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "size_usdt"), "0"))
                + "|qty=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "qty"), "0"))
                + "|leverage=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "recommended_leverage"), "1"))
                + "|max_leverage=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "max_leverage"), "5"))
                + "|min_notional=" + SafeRuntimeToken(minNotional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                + "|testnet_min_notional=" + SafeRuntimeToken(minNotional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                + "|step_size=" + SafeRuntimeToken(stepSize.ToString("F8", System.Globalization.CultureInfo.InvariantCulture))
                + "|tick_size=" + SafeRuntimeToken(tickSize.ToString("F8", System.Globalization.CultureInfo.InvariantCulture))
                + "|exchange_filter_status=" + SafeRuntimeToken(exchangeFilterStatus)
                + "|filter_source=" + SafeRuntimeToken(filterSource)
                + "|basis=risk_budget_volatility_stop_account_caps";
        }


        private static bool HasLedgerRecord(string[] lines, string recordType, string decisionId)
        {
            if (lines == null)
                return false;
            for (int i = lines.Length - 1; i >= 0 && i >= lines.Length - 260; i--)
            {
                string row = SafeText(lines[i], string.Empty);
                if (row.IndexOf("\"record_type\":\"" + recordType + "\"", StringComparison.OrdinalIgnoreCase) >= 0
                    && string.Equals(ExtractJsonStringValue(row, "decision_id"), decisionId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }


        private static string BuildActiveProofTruthLine(string edgeId, string symbol, string side, string horizon, string state, string orderId, string clientOrderId, string status)
        {
            return "edge=" + SafeRuntimeToken(edgeId)
                + "|symbol=" + SafeRuntimeToken(symbol)
                + "|side=" + SafeRuntimeToken(side)
                + "|horizon=" + SafeRuntimeToken(horizon)
                + "|state=" + SafeRuntimeToken(state)
                + "|order=" + SafeRuntimeToken(orderId)
                + "|client=" + SafeRuntimeToken(clientOrderId)
                + "|status=" + SafeRuntimeToken(status);
        }

        private static string BuildCandidateScanTruthLine(ExecutionSessionState session, string readback)
        {
            string safe = SafeText(readback, string.Empty);
            string top = FirstNonNone(
                ExtractDelimitedValue(safe, "multi_edge_pool_top_testnet_edge"),
                ExtractDelimitedValue(safe, "best_overall_edge"),
                ExtractDelimitedValue(safe, "target"),
                "NONE");
            string routeOwner = FirstNonNone(
                ExtractDelimitedValue(SafeText(session == null ? null : session.RouteProofBundle, string.Empty), "owner"),
                ExtractDelimitedValue(safe, "maker_route_owner"),
                ExtractDelimitedValue(safe, "symbol"),
                "NONE");
            string blocker = FirstNonNone(
                ExtractDelimitedValue(safe, "public_blocker"),
                ExtractDelimitedValue(safe, "execution_trigger_blocker"),
                session == null ? null : session.ExactBlocker,
                "NONE");
            return "top=" + SafeRuntimeToken(CompactTruthToken(top, 56))
                + "|route_owner=" + SafeRuntimeToken(routeOwner)
                + "|blocker=" + SafeRuntimeToken(blocker);
        }


        private static void ApplyOneKernelCandidateScanCardProjection(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string scan = SafeText(session.CandidateScanTruth, string.Empty);
            if (scan.IndexOf("kernel=ONE_DECISION_KERNEL", StringComparison.OrdinalIgnoreCase) < 0)
                return;
            string best = FirstNonNone(ExtractDelimitedValue(scan, "best"), "NONE");
            string symbol = FirstNonNone(ExtractDelimitedValue(scan, "symbol"), ExtractCandidateKeyPart(best, 0), "NONE");
            string side = FirstNonNone(ExtractDelimitedValue(scan, "side"), ExtractCandidateKeyPart(best, 1), "NO_TRADE");
            string horizon = FirstNonNone(ExtractDelimitedValue(scan, "horizon"), ExtractCandidateKeyPart(best, 2), "NONE");
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                return;

            string scanBlocker = ExtractDelimitedValue(scan, "blocker");
            string scanGateBlocker = ExtractDelimitedValue(scan, "gate_blocker");
            string blocker = "NONE";
            if (!string.Equals(scanBlocker, "NONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(scanBlocker, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
            {
                blocker = scanBlocker;
            }
            else if (!string.Equals(scanGateBlocker, "NONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(scanGateBlocker, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
            {
                blocker = scanGateBlocker;
            }
            else if (scan.IndexOf("blocker=", StringComparison.OrdinalIgnoreCase) < 0 && scan.IndexOf("gate_blocker=", StringComparison.OrdinalIgnoreCase) < 0)
            {
                blocker = FirstNonNone(session.ExactBlocker, "NONE");
            }
            string nextAction = FirstNonNone(ExtractDelimitedValue(scan, "next_action"), session.ExactNextAction, BuildCanonicalDecisionCardBlockerNextAction(blocker, horizon));
            bool submitAllowed = string.Equals(ExtractDelimitedValue(scan, "submit_allowed"), "true", StringComparison.OrdinalIgnoreCase);
            bool cardComplete = string.Equals(ExtractDelimitedValue(scan, "card_state"), "CARD_COMPLETE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ExtractDelimitedValue(scan, "card_completeness"), "CARD_COMPLETE", StringComparison.OrdinalIgnoreCase);
            string state = submitAllowed || cardComplete ? "EXECUTABLE_TESTNET_MAKER_READY" : FirstNonNone(ExtractDecisionTruthValue(session.DecisionCardTruth, "state"), session.DecisionCardState, "SCAN_ONLY");
            string card = SafeText(session.DecisionCardTruth, "NONE");
            card = SetDecisionCardValue(card, "symbol", symbol);
            card = SetDecisionCardValue(card, "idea_side", side);
            card = SetDecisionCardValue(card, "executable_side", submitAllowed || cardComplete ? side : "NONE");
            card = SetDecisionCardValue(card, "side", side);
            card = SetDecisionCardValue(card, "horizon", horizon);
            card = SetDecisionCardValue(card, "current_target", best);
            card = SetDecisionCardValue(card, "canonical_execution_candidate", best);
            card = SetDecisionCardValue(card, "state", state);
            card = SetDecisionCardValue(card, "final_blocker", blocker);
            card = SetDecisionCardValue(card, "blocker", blocker);
            card = SetDecisionCardValue(card, "canonical_execution_blocker", blocker);
            card = SetDecisionCardValue(card, "final_next_action", nextAction);
            card = SetDecisionCardValue(card, "canonical_execution_next_action", nextAction);
            card = SetDecisionCardValue(card, "route", "USDT_MAKER");
            card = SetDecisionCardValue(card, "style", "MAKER_POST_ONLY");
            card = SetDecisionCardValue(card, "entry_reference_price", FirstNonNone(ExtractDelimitedValue(scan, "price_reference"), ExtractDecisionTruthValue(card, "entry_reference_price"), "0"));
            card = SetDecisionCardValue(card, "entry_limit_price", FirstNonNone(ExtractDelimitedValue(scan, "entry_limit_price"), ExtractDecisionTruthValue(card, "entry_limit_price"), "0"));
            card = SetDecisionCardValue(card, "qty", FirstNonNone(ExtractDelimitedValue(scan, "qty"), ExtractDecisionTruthValue(card, "qty"), "0"));
            card = SetDecisionCardValue(card, "size_usdt", FirstNonNone(ExtractDelimitedValue(scan, "size_usdt"), ExtractDecisionTruthValue(card, "size_usdt"), "0"));
            card = SetDecisionCardValue(card, "leverage", FirstNonNone(ExtractDelimitedValue(scan, "leverage"), ExtractDecisionTruthValue(card, "leverage"), "1"));
            card = SetDecisionCardValue(card, "recommended_leverage", FirstNonNone(ExtractDelimitedValue(scan, "leverage"), ExtractDecisionTruthValue(card, "recommended_leverage"), "1"));
            card = SetDecisionCardValue(card, "min_notional", FirstNonNone(ExtractDelimitedValue(scan, "min_notional"), ExtractDecisionTruthValue(card, "min_notional"), "0"));
            card = SetDecisionCardValue(card, "testnet_min_notional", FirstNonNone(ExtractDelimitedValue(scan, "min_notional"), ExtractDecisionTruthValue(card, "testnet_min_notional"), "0"));
            card = SetDecisionCardValue(card, "step_size", FirstNonNone(ExtractDelimitedValue(scan, "step_size"), ExtractDecisionTruthValue(card, "step_size"), "0"));
            card = SetDecisionCardValue(card, "tick_size", FirstNonNone(ExtractDelimitedValue(scan, "tick_size"), ExtractDecisionTruthValue(card, "tick_size"), "0"));
            card = SetDecisionCardValue(card, "expected_net_bps", FirstNonNone(ExtractDelimitedValue(scan, "expected_net_bps"), ExtractDecisionTruthValue(card, "expected_net_bps"), "0"));
            card = SetDecisionCardValue(card, "mtc", FirstNonNone(ExtractDelimitedValue(scan, "mtc"), ExtractDecisionTruthValue(card, "mtc"), "0"));
            card = SetDecisionCardValue(card, "move_to_cost_ratio", FirstNonNone(ExtractDelimitedValue(scan, "mtc"), ExtractDecisionTruthValue(card, "move_to_cost_ratio"), "0"));
            card = SetDecisionCardValue(card, "cost_gap_bps", FirstNonNone(ExtractDelimitedValue(scan, "cost_gap_bps"), ExtractDecisionTruthValue(card, "cost_gap_bps"), "0"));
            card = SetDecisionCardValue(card, "maker_fill_probability", FirstNonNone(ExtractDelimitedValue(scan, "maker_fill"), ExtractDecisionTruthValue(card, "maker_fill_probability"), "0"));
            card = SetDecisionCardValue(card, "filter_status", FirstNonNone(ExtractDelimitedValue(scan, "exchange_filter_status"), ExtractDecisionTruthValue(card, "filter_status"), "UNKNOWN"));
            card = SetDecisionCardValue(card, "exchange_filter_status", FirstNonNone(ExtractDelimitedValue(scan, "exchange_filter_status"), ExtractDecisionTruthValue(card, "exchange_filter_status"), "UNKNOWN"));
            card = SetDecisionCardValue(card, "card_completeness", cardComplete ? "CARD_COMPLETE" : "CARD_INCOMPLETE_NON_EXECUTABLE");
            card = SetDecisionCardValue(card, "maker_precheck", FirstNonNone(ExtractDelimitedValue(scan, "precheck"), ExtractDecisionTruthValue(card, "maker_precheck"), "FAST_MAKER_PRECHECK_NOT_EVALUATED"));
            string scanPrecheckBlocker = ExtractDelimitedValue(scan, "precheck_blocker");
            string precheckDetail = string.Equals(scanPrecheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                ? "NONE"
                : FirstNonNone(scanPrecheckBlocker, ExtractDecisionTruthValue(card, "maker_precheck_detail"), blocker);
            card = SetDecisionCardValue(card, "maker_precheck_detail", precheckDetail);
            card = SetDecisionCardValue(card, "maker_precheck_action", nextAction);
            card = SetDecisionCardValue(card, "submit_unlock", submitAllowed ? "true" : "false");
            card = SetDecisionCardValue(card, "submit_exact_match", submitAllowed ? "PASS" : "PENDING_SUBMIT_GATE");
            session.DecisionCardTruth = card;
            session.DecisionCardState = state;
            session.ExactBlocker = blocker;
            session.ExactNextAction = nextAction;
            session.PermanentAutonomyBlocker = blocker;
            session.PermanentAutonomyNextAction = nextAction;

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, symbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.Side, side);
            readback = SetDelimitedValue(readback, ReadbackKeys.Horizon, horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.CurrentHorizon, horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, nextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.CanonicalExecutionNextAction, nextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.DecisionCardState, state);
            readback = SetDelimitedValue(readback, ReadbackKeys.CardState, state);
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryLimitPrice, FirstNonNone(ExtractDelimitedValue(scan, "entry_limit_price"), ExtractDecisionTruthValue(card, "entry_limit_price"), "0"));
            readback = SetDelimitedValue(readback, ReadbackKeys.Qty, FirstNonNone(ExtractDelimitedValue(scan, "qty"), ExtractDecisionTruthValue(card, "qty"), "0"));
            readback = SetDelimitedValue(readback, ReadbackKeys.SizeUsdt, FirstNonNone(ExtractDelimitedValue(scan, "size_usdt"), ExtractDecisionTruthValue(card, "size_usdt"), "0"));
            readback = SetDelimitedValue(readback, ReadbackKeys.MinNotional, FirstNonNone(ExtractDelimitedValue(scan, "min_notional"), ExtractDecisionTruthValue(card, "min_notional"), "0"));
            readback = SetDelimitedValue(readback, ReadbackKeys.StepSize, FirstNonNone(ExtractDelimitedValue(scan, "step_size"), ExtractDecisionTruthValue(card, "step_size"), "0"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TickSize, FirstNonNone(ExtractDelimitedValue(scan, "tick_size"), ExtractDecisionTruthValue(card, "tick_size"), "0"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeFilterStatus, FirstNonNone(ExtractDelimitedValue(scan, "exchange_filter_status"), ExtractDecisionTruthValue(card, "exchange_filter_status"), "UNKNOWN"));
            session.SurvivorProductReadbackBundle = readback;
        }

        private static decimal FirstPositive(params decimal[] values)
        {
            if (values == null)
                return 0m;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] > 0m)
                    return values[i];
            }
            return 0m;
        }

        private static string BuildNextParallelTruthLine(int remainingSlots, string nextParallelEdge, string parallelBlocker)
        {
            return "capacity=" + Math.Max(0, remainingSlots).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|next=" + SafeRuntimeToken(FirstNonNone(CompactTruthToken(nextParallelEdge, 56), "NONE"))
                + "|blocker=" + SafeRuntimeToken(FirstNonNone(parallelBlocker, "NONE"));
        }

        private static string BuildEconomicPolicyTruthLine(ExecutionSessionState session, string readback)
        {
            string safe = SafeText(readback, string.Empty);
            return "global=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(safe, "global_economic_blocker"), "MONEY_PRINTER_LOCKED_POLICY_FLOOR_GAP"))
                + "|clean=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(safe, "clean_regime_state"), "UNKNOWN"))
                + "|mainnet=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(safe, "mainnet_state"), "LOCKED_NO_PROOF"));
        }


    }
}
