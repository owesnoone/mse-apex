using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {


        private static string BuildBnbEthCourtSummary(string strongEdgeSummary)
        {
            string bnbLong = ExtractBundleValue(strongEdgeSummary, "BNBUSDT_LONG_COURT");
            string bnbShort = ExtractBundleValue(strongEdgeSummary, "BNBUSDT_SHORT_COURT");
            string bnbSurgery = ExtractBundleValue(strongEdgeSummary, "BNBUSDT_BOTH_SIDES_SURGERY");
            string bnbDelta = ExtractBundleValue(strongEdgeSummary, "BNBUSDT_RESCUE_DELTA");
            string bnbPromotion = ExtractBundleValue(strongEdgeSummary, "BNBUSDT_FIRSTTRADE_PROMOTION_VERDICT");
            string ethCourt = ExtractBundleValue(strongEdgeSummary, "ETHUSDT_FULL_COURT");
            string ethBlocker = ExtractBundleValue(strongEdgeSummary, "ETHUSDT_FIRSTTRADE_BLOCKER");
            string ethDelta = ExtractBundleValue(strongEdgeSummary, "ETHUSDT_RESCUE_DELTA");
            string ethVerdict = ExtractBundleValue(strongEdgeSummary, "ETHUSDT_FULL_COURT_VERDICT");
            return "BNBUSDT_LONG_COURT=" + SafeSummaryValue(bnbLong, "candidate=NONE")
                + "|BNBUSDT_SHORT_COURT=" + SafeSummaryValue(bnbShort, "candidate=NONE")
                + "|BNBUSDT_BOTH_SIDES_SURGERY=" + SafeSummaryValue(bnbSurgery, "candidate=NONE")
                + "|BNBUSDT_RESCUE_DELTA=" + SafeSummaryValue(bnbDelta, "candidate=NONE")
                + "|BNBUSDT_FIRSTTRADE_PROMOTION_VERDICT=" + SafeSummaryValue(bnbPromotion, "BNB_BOTH_SIDES_WEAK")
                + "|ETHUSDT_FULL_COURT=" + SafeSummaryValue(ethCourt, "candidate=NONE")
                + "|ETHUSDT_FIRSTTRADE_BLOCKER=" + SafeSummaryValue(ethBlocker, "NO_ETH_COURT")
                + "|ETHUSDT_RESCUE_DELTA=" + SafeSummaryValue(ethDelta, "candidate=NONE")
                + "|ETHUSDT_FULL_COURT_VERDICT=" + SafeSummaryValue(ethVerdict, "ETH_DEMOTE_NO_IMPROVEMENT");
        }

        private static string SafeSummaryValue(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return fallback;
            return value;
        }


        private void PublishDryRouteProof(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            ExecutionClientState clientState,
            CanonicalPaths paths,
            string ownerSymbol)
        {
            this.PublishDryRouteProof(session, client, clientState, paths, ownerSymbol, true);
        }

        private void PublishDryRouteProof(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            ExecutionClientState clientState,
            CanonicalPaths paths,
            string ownerSymbol,
            bool publishCandidateClassification)
        {
            try
            {
                session.DryRouteProofVerdict = "DRY_ROUTE_PROOF_NO_ORDER";
                session.SafeProofReadinessVerdict = "WAITING_FOR_EXPLICIT_OPERATOR_ARM";
                session.SafeProofGateBundle = "one_shot=COMPLETED|budget=0|auto_repeat=false|mainnet=FORBIDDEN|short_mainnet=FORBIDDEN";
                session.NextMeasuredOutcomePolicy = "allowed=LONG_TESTNET_IF_SURVIVES,SHORT_TESTNET_IF_SURVIVES,NO_TRADE_IF_BLOCKS";

                session.OwnerSymbol = string.IsNullOrWhiteSpace(ownerSymbol) ? session.OwnerSymbol : ownerSymbol;
                if (string.IsNullOrWhiteSpace(session.OwnerSymbol))
                {
                    session.OwnerSymbol = "UNKNOWN";
                    session.RouteSurvivalVerdict = "ROUTE_BLOCKED_BOTH_SIDES_WEAK";
                    session.OosRouteValidity = session.RouteSurvivalVerdict;
                    session.RouteProofBlocker = "OWNER_UNAVAILABLE";
                    session.AllowedOutcomeBundle = "allowed=NO_TRADE_CAPITAL_PROTECTION|reason=OWNER_UNAVAILABLE";
                    session.RouteProofBundle = "owner=UNKNOWN|route=NO_TRADE|blocker=OWNER_UNAVAILABLE|order=NONE|rearm=false";
                    return;
                }

                var entryCtx = this.LoadWinningCandidateContext(paths, session.OwnerSymbol);
                session.EntryRegimeFamilyFit = entryCtx.Item1;
                session.EntryVolatilityFit = entryCtx.Item2;
                session.EntryIntelligenceScore = entryCtx.Item1 * entryCtx.Item2;
                session.EntryFragilityScore = Math.Max(0.0, 1.0 - session.EntryIntelligenceScore);
                session.EntryEisClass = session.EntryIntelligenceScore < 0.30 ? "WEAK" : (session.EntryIntelligenceScore < 0.60 ? "MODERATE" : "STRONG");
                session.EntryRfFitSnapshot = (decimal)entryCtx.Item1;
                session.EntryVfFitSnapshot = (decimal)entryCtx.Item2;
                session.EntryWhyThis = "rfFit=" + entryCtx.Item1.ToString("F2") + ",vfFit=" + entryCtx.Item2.ToString("F2") + ",EIS=" + session.EntryIntelligenceScore.ToString("F2") + ",class=" + session.EntryEisClass;

                string contextAdmissionBlocker = BuildEntryContextAdmissionBlocker(session.EntryRegimeFamilyFit, session.EntryVolatilityFit);
                if (!string.Equals(contextAdmissionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    session.RouteSurvivalVerdict = "ROUTE_BLOCKED_WEAK_CONTEXT";
                    session.OosRouteValidity = session.RouteSurvivalVerdict;
                    session.RouteProofBlocker = contextAdmissionBlocker;
                    session.AllowedOutcomeBundle = "allowed=NO_TRADE_CAPITAL_PROTECTION|reason=ENTRY_CONTEXT_NOT_STRONG_ENOUGH";
                    session.FillQualityVerdict = "ENTRY_QUALITY_NOT_PROVEN";
                    session.EntryRootCause = contextAdmissionBlocker + "|ENTRY_QUALITY_NOT_PROVEN";
                    session.RouteProofBundle = "owner=" + session.OwnerSymbol
                        + "|route=NO_TRADE|blocker=" + contextAdmissionBlocker
                        + "|rf_fit=" + session.EntryRegimeFamilyFit.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "|vf_fit=" + session.EntryVolatilityFit.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "|entry_context=WEAK_CONTEXT_BLOCKED"
                        + "|order=NONE|rearm=false";
                    if (publishCandidateClassification)
                        this.candidateClassificationRuntime.PublishCandidateClassification(session, client, paths);
                    return;
                }
                session.WhyLong = "LONG_AVAILABLE_WHEN_FULLY_LOADED_EDGE_SURVIVES_GATES";
                session.WhyShort = "SHORT_AVAILABLE_WHEN_FULLY_LOADED_EDGE_SURVIVES_GATES";
                session.WhyNotLong = "WAITING_FOR_ROUTE_SURVIVAL_PROOF";
                session.WhyNotShort = "WAITING_FOR_ROUTE_SURVIVAL_PROOF";
                session.RequestedExecutionStyle = string.Equals(session.EntryEisClass, "WEAK", StringComparison.Ordinal)
                    ? "PASSIVE"
                    : "AGGRESSIVE";
                session.EffectiveExecutionStyle = session.RequestedExecutionStyle;
                session.ExpectedGrossMovePct = session.EntryIntelligenceScore >= 0.80
                    ? 0.40m
                    : (session.EntryIntelligenceScore >= 0.40 ? 0.30m : 0.25m);

                var bookTicker = client != null ? client.GetBookTicker(session.OwnerSymbol) : null;
                if (bookTicker != null && bookTicker.Success && bookTicker.BidPrice > 0m && bookTicker.AskPrice > 0m)
                {
                    session.BookBidPrice = bookTicker.BidPrice;
                    session.BookAskPrice = bookTicker.AskPrice;
                    session.EntryReferencePrice = session.BookAskPrice;
                    session.SpreadSnapshotBps = Math.Round((bookTicker.AskPrice - bookTicker.BidPrice) / bookTicker.BidPrice * 10000m, 4);
                    session.DepthReadinessVerdict = "DEPTH_READY_BOOK_TICKER_";
                    session.SymbolProbeVerdict = "TESTNET_BOOK_TICKER_LIVE";
                }
                else
                {
                    // Book ticker unavailable; try current price then mark price fallback.
                    var referencePrice = client != null ? client.GetCurrentPrice(session.OwnerSymbol) : null;
                    if (referencePrice != null && referencePrice.Success && referencePrice.Price > 0m)
                    {
                        session.EntryReferencePrice = referencePrice.Price;
                    }
                    else if (client != null)
                    {
                        var markPrice = client.GetMarkPrice(session.OwnerSymbol);
                        if (markPrice != null && markPrice.Success && markPrice.Price > 0m)
                            session.EntryReferencePrice = markPrice.Price;
                    }

                    if (session.EntryReferencePrice <= 0m)
                    {
                        // All price sources returned 0; symbol is dead on testnet.
                        // Emit explicit TESTNET_SYMBOL_UNAVAILABLE instead of SIZING_UNAVAILABLE.
                        session.SymbolProbeVerdict = "TESTNET_SYMBOL_UNAVAILABLE";
                        session.RouteSurvivalVerdict = "ROUTE_BLOCKED_TESTNET_SYMBOL_DEAD";
                        session.OosRouteValidity = session.RouteSurvivalVerdict;
                        session.RouteProofBlocker = "OWNER_SYMBOL_DEAD_ON_TESTNET";
                        session.AllowedOutcomeBundle = "allowed=NO_TRADE_CAPITAL_PROTECTION|reason=OWNER_SYMBOL_DEAD_ON_TESTNET";
                        session.RouteProofBundle = "owner=" + session.OwnerSymbol + "|route=NO_TRADE|blocker=OWNER_SYMBOL_DEAD_ON_TESTNET|symbol_probe=TESTNET_SYMBOL_UNAVAILABLE|order=NONE|rearm=false";
                        if (publishCandidateClassification)
                            this.candidateClassificationRuntime.PublishCandidateClassification(session, client, paths);
                        return;
                    }

                    session.SymbolProbeVerdict = "TESTNET_MARK_PRICE_ONLY";
                    session.SpreadSnapshotBps = session.SpreadSnapshotBps > 0m ? session.SpreadSnapshotBps : 5m;
                    session.DepthReadinessVerdict = "DEPTH_PROXY_MARK_PRICE_";
                }

                session.SlippageEstimateBps = session.SlippageEstimateBps > 0m ? session.SlippageEstimateBps : 2m;
                decimal dryQty = ComputeDynamicPrimaryTradeQty(client, session.OwnerSymbol, paths);
                if (dryQty <= 0m && session.EntryReferencePrice > 0m)
                    dryQty = Math.Round(250m / session.EntryReferencePrice, 4);
                if (dryQty <= 0m)
                {
                    // Probe exchange info to distinguish dead symbol from connectivity failure.
                    // -1121 = "Invalid symbol." from Binance (symbol not in exchange info).
                    var lotProbe = client != null ? client.GetLotSizeFilter(session.OwnerSymbol) : null;
                    bool symbolDead = lotProbe != null && !string.IsNullOrWhiteSpace(lotProbe.Error)
                        && lotProbe.Error.Contains("-1121");
                    var sizingBlocker = symbolDead ? "OWNER_SYMBOL_DEAD_ON_TESTNET" : "SIZING_UNAVAILABLE";
                    if (symbolDead)
                        session.SymbolProbeVerdict = "TESTNET_SYMBOL_UNAVAILABLE";
                    session.RouteSurvivalVerdict = "ROUTE_BLOCKED_BOTH_SIDES_WEAK";
                    session.OosRouteValidity = session.RouteSurvivalVerdict;
                    session.RouteProofBlocker = sizingBlocker;
                    session.AllowedOutcomeBundle = "allowed=NO_TRADE_CAPITAL_PROTECTION|reason=" + sizingBlocker;
                    session.RouteProofBundle = "owner=" + session.OwnerSymbol
                        + "|route=NO_TRADE|blocker=" + sizingBlocker
                        + "|symbol_probe=" + (session.SymbolProbeVerdict ?? "UNKNOWN")
                        + "|order=NONE|rearm=false";
                    if (publishCandidateClassification)
                        this.candidateClassificationRuntime.PublishCandidateClassification(session, client, paths);
                    return;
                }

                if (!this.ApplySharedEntryEvaluation(session, client, paths, session.OwnerSymbol, dryQty, bookTicker, "DEPTH_READY_BOOK_TICKER_", "DRY_ROUTE", null))
                {
                    session.RouteSurvivalVerdict = "ENTRY_PARITY_BLOCKED";
                    session.OosRouteValidity = session.RouteSurvivalVerdict;
                    session.RouteProofBlocker = "ENTRY_PARITY_BLOCKED:" + (session.EntryParityRootCause ?? "UNKNOWN");
                    session.AllowedOutcomeBundle = "allowed=NO_TRADE_CAPITAL_PROTECTION|reason=ENTRY_PARITY_BLOCKED";
                    session.RouteProofBundle = "owner=" + session.OwnerSymbol
                        + "|route=NO_TRADE|blocker=" + (session.RouteProofBlocker ?? "ENTRY_PARITY_BLOCKED")
                        + "|entry_parity=" + (session.EntryParityVerdict ?? "ENTRY_PARITY_BLOCKED")
                        + "|entry_root_cause=" + (session.EntryParityRootCause ?? "UNKNOWN")
                        + "|symbol_validity=" + (session.SymbolValidityBundle ?? "UNKNOWN")
                        + "|order=NONE|rearm=false";
                    if (publishCandidateClassification)
                        this.candidateClassificationRuntime.PublishCandidateClassification(session, client, paths);
                    return;
                }

                string finalSide = string.IsNullOrWhiteSpace(session.FinalSideDecision) ? "NO_TRADE" : session.FinalSideDecision;
                string route = string.Equals(finalSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                    ? session.OwnerSymbol + "_NO_TRADE"
                    : session.OwnerSymbol + "_" + finalSide;
                bool admitted = string.Equals(session.FullyLoadedAdmissionVerdict, "FULLY_LOADED_ENTRY_ADMITTED", StringComparison.OrdinalIgnoreCase);
                bool costBlocked = string.Equals(session.CostGrossGateVerdict, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase);
                bool noTrade = string.Equals(finalSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase);
                bool makerRouteAdmitted = string.Equals(session.MakerAdmissionVerdict, "MAKER_FULLY_LOADED_ENTRY_ADMITTED", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(session.MakerFillRealityVerdict, "MAKER_FILL_REALISTIC", StringComparison.OrdinalIgnoreCase)
                    && session.LongMakerExpectedNetUsdt > session.FullyLoadedSafetyMarginUsdt;
                session.SurvivorLane = admitted ? "TAKER" : (makerRouteAdmitted && !noTrade ? "MAKER" : "NONE");

                if (noTrade)
                {
                    session.RouteSurvivalVerdict = "ROUTE_BLOCKED_BOTH_SIDES_WEAK";
                    session.OosRouteValidity = session.RouteSurvivalVerdict;
                    session.RouteProofBlocker = "BOTH_SIDES_WEAK_AFTER_FULL_COST_STACK";
                    session.AllowedOutcomeBundle = "allowed=NO_TRADE_CAPITAL_PROTECTION|reason=BOTH_SIDES_WEAK";
                }
                else if (costBlocked)
                {
                    session.RouteSurvivalVerdict = "ROUTE_BLOCKED_COST_GROSS";
                    session.OosRouteValidity = session.RouteSurvivalVerdict;
                    session.RouteProofBlocker = "COST_GROSS_GATE_BLOCK";
                    session.AllowedOutcomeBundle = "allowed=NO_TRADE_CAPITAL_PROTECTION|reason=COST_GROSS_GATE_BLOCK";
                }
                else if (!admitted)
                {
                    session.RouteSurvivalVerdict = "ROUTE_BLOCKED_FORECAST_HAIRCUT";
                    session.OosRouteValidity = session.RouteSurvivalVerdict;
                    session.RouteProofBlocker = "POST_HAIRCUT_FULLY_LOADED_MARGIN_FAIL";
                    session.AllowedOutcomeBundle = "allowed=NO_TRADE_CAPITAL_PROTECTION|reason=FORECAST_HAIRCUT_OR_MARGIN_FAIL";
                }
                else
                {
                    session.RouteSurvivalVerdict = "ROUTE_SURVIVES_GATES";
                    session.OosRouteValidity = session.RouteSurvivalVerdict;
                    session.RouteProofBlocker = "NONE";
                    session.AllowedOutcomeBundle = string.Equals(finalSide, "SHORT", StringComparison.OrdinalIgnoreCase)
                        ? "allowed=SHORT_TESTNET|reason=SHORT_SURVIVED_GATES"
                        : "allowed=LONG_TESTNET|reason=LONG_SURVIVED_GATES";
                }


                decimal effectiveMakerFillProbability = session.MakerFillProbability;
                if (effectiveMakerFillProbability <= 0m && session.FillProbabilityScore > 0m)
                    effectiveMakerFillProbability = Math.Max(0m, Math.Min(1m, session.FillProbabilityScore));

                session.RouteProofBundle = "owner=" + session.OwnerSymbol
                    + "|route=" + route
                    + "|maker_route_proof_owner_lock=MAKER_ROUTE_PROOF_OWNER_LOCKED_UNTIL_SAMPLES_COMPLETE"
                    + "|long_fl=" + session.LongExpectedFullyLoadedPnl.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|short_fl=" + session.ShortExpectedFullyLoadedPnl.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|no_trade=" + session.NoTradeProtectionValue.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|forecast=" + (session.ForecastStabilityVerdict ?? "UNKNOWN")
                    + "|haircut=" + session.ExpectedMoveHaircutPct.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|adjusted_gross=" + session.ForecastAdjustedExpectedGrossMoveUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|expected_fl=" + session.ExpectedFullyLoadedPnlUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|margin=" + session.FullyLoadedSafetyMarginUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|cost_gross=" + session.CostGrossRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|maker_only_cost_gross=" + session.MakerOnlyCostGross.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|maker_admission=" + (session.MakerAdmissionVerdict ?? "UNKNOWN")
                    + "|maker_admission_blocker=" + (session.MakerAdmissionBlocker ?? "UNKNOWN")
                    + "|maker_fill_reality=" + (session.MakerFillRealityVerdict ?? "UNKNOWN")
                    + "|maker_fill_probability=" + effectiveMakerFillProbability.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|fill_prob=" + effectiveMakerFillProbability.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|long_maker_net=" + session.LongMakerExpectedNetUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|survivor_lane=" + (session.SurvivorLane ?? "NONE")
                    + "|max_cost_gross=" + session.MaxAllowedCostGrossRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|symbol_probe=" + (session.SymbolProbeVerdict ?? "UNKNOWN")
                    + "|entry_parity=" + (session.EntryParityVerdict ?? "ENTRY_PARITY_BLOCKED")
                    + "|entry_root_cause=" + (session.EntryParityRootCause ?? "UNKNOWN")
                    + "|replay_live_entry_parity=" + (session.ReplayLiveEntryParityBundle ?? "UNKNOWN")
                    + "|symbol_validity=" + (session.SymbolValidityBundle ?? "UNKNOWN")
                    + "|history_epoch_parity=" + (session.HistoryEpochParityBundle ?? "UNKNOWN")
                    + "|spread_bps=" + session.SpreadSnapshotBps.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|spread_tolerance=" + session.SymbolSpreadToleranceBps.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
                    + "|spread_delta=" + (session.SpreadSnapshotBps - session.SymbolSpreadToleranceBps).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|gate=" + (session.CostGrossGateVerdict ?? "UNKNOWN")
                    + "|admission=" + (session.FullyLoadedAdmissionVerdict ?? "UNKNOWN")
                    + "|maker_taker=" + (session.TakerFallbackVerdict ?? "UNKNOWN")
                    + "|survival=" + (session.RouteSurvivalVerdict ?? "UNKNOWN")
                    + "|blocker=" + (session.RouteProofBlocker ?? "UNKNOWN")
                    + "|allowed=" + (session.AllowedOutcomeBundle ?? "UNKNOWN")
                    + "|order=NONE|rearm=" + (string.Equals(session.RouteSurvivalVerdict, "ROUTE_SURVIVES_GATES", StringComparison.OrdinalIgnoreCase) ? "true" : "false");
                if (publishCandidateClassification)
                    this.candidateClassificationRuntime.PublishCandidateClassification(session, client, paths);
            }
            catch
            {
                session.DryRouteProofVerdict = "DRY_ROUTE_PROOF_FAILED_SAFE_NO_ORDER";
                session.RouteSurvivalVerdict = "ROUTE_BLOCKED_BOTH_SIDES_WEAK";
                session.OosRouteValidity = session.RouteSurvivalVerdict;
                session.RouteProofBlocker = "DRY_ROUTE_PROOF_EXCEPTION";
                session.AllowedOutcomeBundle = "allowed=NO_TRADE_CAPITAL_PROTECTION|reason=EXCEPTION";
                session.RouteProofBundle = "owner=" + (session.OwnerSymbol ?? "UNKNOWN") + "|route=NO_TRADE|blocker=DRY_ROUTE_PROOF_EXCEPTION|order=NONE|rearm=false";
            }
        }


        private static bool IsExpectancyPass(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            return evaluation.TrainExpectancy > 0m
                && evaluation.OutOfSampleExpectancy >= FastestSafeMinOutOfSampleExpectancy
                && evaluation.HistoricalSampleCount >= FastestSafeMinSampleCount
                && evaluation.OosSampleCount > 0;
        }


    }
}
