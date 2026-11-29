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
        /// AppendEconomicLedgerRuntime: 7 members, 724 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 0 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class AppendEconomicLedgerRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal AppendEconomicLedgerRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            internal void AppendEconomicLedger(CanonicalPaths paths, ExecutionSessionState session)

            {

                try

                {

                    // Only write ledger entries for CLOSED sessions

                    if (session.SessionStatus != "CLOSED")

                    {

                        return;

                    }

                    if (IsRecoveredCloseSessionId(session.SessionId))

                    {

                        return;

                    }


                    // Check if we already wrote this session's close to the ledger

                    var ledgerPath = Path.Combine(paths.RuntimeLiveRoot, EconomicLedgerFile);

                    var existing = string.Empty;

                    if (File.Exists(ledgerPath))

                    {

                        existing = File.ReadAllText(ledgerPath);

                    }


                    if (string.IsNullOrWhiteSpace(session.SessionId) || existing.Contains(session.SessionId))
                    {
                        return;
                    }


                    var entry = new EconomicConsequenceEntry

                    {

                        SessionId = session.SessionId,

                        ProofVerdict = session.ProofVerdict,

                        WaveId = session.WaveId,

                        OwnerSymbol = ResolveImmutableLedgerOwnerSymbol(session),

                        EntryPrice = ResolveEconomicLedgerEntryPrice(session),

                        ExitPrice = ResolveEconomicLedgerExitPrice(session),

                        EntryQty = ResolveEconomicLedgerEntryQty(session),

                        ExitQty = ResolveEconomicLedgerExitQty(session),

                        RealizedPnlUsdt = session.RealizedPnlUsdt,

                        RealizedPnlPct = session.RealizedPnlPct,

                        CloseReason = session.CloseReason,

                        ClosedAtUtc = session.SessionClosedAtUtc,

                        RecordedAtUtc = DateTime.UtcNow.ToString("O"),

                        // INTELLIGENCE ASCENSION: entry quality context for self-learning

                        EntryRegimeFamilyFit = session.EntryRegimeFamilyFit,

                        EntryVolatilityFit = session.EntryVolatilityFit,

                        EntryIntelligenceScore = session.EntryIntelligenceScore,

                        PeakFavorableUnrealizedPct = session.PeakFavorableUnrealizedPct,

                        // COGNITIVE OVERHAUL: fragility + explanation captured at close

                        EntryFragilityScore = session.EntryFragilityScore,

                        EntryWhyThis = session.EntryWhyThis,

                        OrderIntentVerdict = session.OrderIntentVerdict,

                        RequestedExecutionStyle = session.RequestedExecutionStyle,

                        EffectiveExecutionStyle = session.EffectiveExecutionStyle,

                        EntryOrderType = session.EntryOrderType,

                        EntryTimeInForce = session.EntryTimeInForce,

                        EntryMakerAttempted = session.EntryMakerAttempted,

                        EntryMakerResult = session.EntryMakerResult,

                        SpreadSnapshotBps = session.SpreadSnapshotBps,

                        SlippageEstimateBps = session.SlippageEstimateBps,

                        PartialFillCount = session.PartialFillCount,

                        CancelReplaceCount = session.CancelReplaceCount,

                        RepriceCount = session.RepriceCount,

                        RepriceReason = session.RepriceReason,

                        EstimatedExecutionCostUsdt = session.EstimatedExecutionCostUsdt,

                        RealizedExecutionCostUsdt = session.RealizedExecutionCostUsdt,

                        ExactExecutionCostAttribution = session.ExactExecutionCostAttribution,

                        FillQualityVerdict = session.FillQualityVerdict,

                        ExpectedGrossMovePct = session.ExpectedGrossMovePct,

                        ExpectedGrossMoveUsdt = session.ExpectedGrossMoveUsdt,

                        ExpectedFeeCostUsdt = session.ExpectedFeeCostUsdt,

                        ExpectedSpreadCostUsdt = session.ExpectedSpreadCostUsdt,

                        ExpectedSlippageCostUsdt = session.ExpectedSlippageCostUsdt,

                        ExpectedRepriceDragUsdt = session.ExpectedRepriceDragUsdt,

                        ExpectedMakerMissCostUsdt = session.ExpectedMakerMissCostUsdt,

                        ExpectedExitFamilyCostUsdt = session.ExpectedExitFamilyCostUsdt,

                        ExpectedFullyLoadedPnlUsdt = session.ExpectedFullyLoadedPnlUsdt,

                        FullyLoadedAdmissionVerdict = session.FullyLoadedAdmissionVerdict,

                        MakerEligibilityVerdict = session.MakerEligibilityVerdict,

                        FillProbabilityScore = session.FillProbabilityScore,

                        AdverseSelectionVerdict = session.AdverseSelectionVerdict,

                        MakerVsTakerNoTradeVerdict = session.MakerVsTakerNoTradeVerdict,

                        LongScore = session.LongScore,

                        ShortScore = session.ShortScore,

                        NoTradeScore = session.NoTradeScore,

                        FinalSideDecision = session.FinalSideDecision,

                        OpenAction = session.OpenAction,

                        CloseAction = session.CloseAction,

                        PositionSideTruth = session.PositionSideTruth,

                        DirectionalLifecycle = session.DirectionalLifecycle,

                        OpenOrderSide = session.OpenOrderSide,

                        CloseOrderSide = session.CloseOrderSide,

                        SideParityVerdict = session.SideParityVerdict,

                        LongExpectedFullyLoadedPnl = session.LongExpectedFullyLoadedPnl,

                        ShortExpectedFullyLoadedPnl = session.ShortExpectedFullyLoadedPnl,

                        NoTradeProtectionValue = session.NoTradeProtectionValue,

                        LongRisk = session.LongRisk,

                        ShortRisk = session.ShortRisk,

                        SideConfidence = session.SideConfidence,

                        ShortOpenAvgPrice = session.ShortOpenAvgPrice,

                        ShortCoverAvgPrice = session.ShortCoverAvgPrice,

                        ShortOpenQuoteQty = session.ShortOpenQuoteQty,

                        ShortCoverQuoteQty = session.ShortCoverQuoteQty,

                        ShortTroughFavorableUnrealizedPct = session.ShortTroughFavorableUnrealizedPct,

                        DirectionalFavorableUnrealizedPct = session.DirectionalFavorableUnrealizedPct,

                        SideFullyLoadedComparison = session.SideFullyLoadedComparison,

                        SideSelectionVerdict = session.SideSelectionVerdict,

                        ShortCounterfactualVerdict = session.ShortCounterfactualVerdict,

                        WhyHte = session.WhyHte,

                        WhyNotTrailing = session.WhyNotTrailing,

                        WhyNotInvalidation = session.WhyNotInvalidation,

                        WhyNotDynamicExit = session.WhyNotDynamicExit,

                        WhyNotCaptureExit = session.WhyNotCaptureExit,

                        HteAlternativeVerdict = session.HteAlternativeVerdict

                        ,

                        HteRegretAfterClose = session.HteRegretAfterClose

                    };

                    EnrichLedgerEntryForensics(session, entry, isPrimary: true);


                    var json = BuildLedgerEntryJson(entry);

                    File.AppendAllText(ledgerPath, json + Environment.NewLine);


                    // Telemetry parity: write directly to live_trade_analytics.jsonl

                    try

                    {

                        var analyticsPath = Path.Combine(paths.RuntimeLiveRoot, "live_trade_analytics.jsonl");

                        var analyticsLine = BuildTradeAnalyticsJsonLine(session, entry);

                        if (!string.IsNullOrEmpty(analyticsLine))

                        {

                            File.AppendAllText(analyticsPath, analyticsLine + Environment.NewLine, new System.Text.UTF8Encoding(true));

                        }

                    }

                    catch { }

                }

                catch

                {

                    // Ledger write errors are non-fatal - runtime continues silently

                }

            }

            private static decimal ResolveEconomicLedgerEntryPrice(ExecutionSessionState session)

            {

                if (session == null)

                    return 0m;


                string proofBundle = SafeText(session.TradeProofBundle, string.Empty);

                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);

                if (IsEconomicLedgerShort(session))

                {

                    return FirstPositiveDecimal(

                        session.ShortOpenAvgPrice,

                        session.SellAvgPrice,

                        session.TradeProofEntryFillPrice,

                        session.ExchangeFillPrice,

                        session.EntryLimitPrice,

                        session.EntryReferencePrice,

                        ParseDecimal(ExtractDelimitedValue(proofBundle, "entry_fill_price"), 0m),

                        ParseDecimal(ExtractDelimitedValue(proofBundle, "entry_price"), 0m),

                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EntryFillPrice), 0m),

                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryPrice), 0m),

                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LastProofEntryPrice), 0m));

                }


                return FirstPositiveDecimal(

                    session.BuyAvgPrice,

                    session.TradeProofEntryFillPrice,

                    session.ExchangeFillPrice,

                    session.EntryLimitPrice,

                    session.EntryReferencePrice,

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "entry_fill_price"), 0m),

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "entry_price"), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EntryFillPrice), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryPrice), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LastProofEntryPrice), 0m));

            }

            private static decimal ResolveEconomicLedgerExitPrice(ExecutionSessionState session)

            {

                if (session == null)

                    return 0m;


                string proofBundle = SafeText(session.TradeProofBundle, string.Empty);

                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);

                if (IsEconomicLedgerShort(session))

                {

                    return FirstPositiveDecimal(

                        session.ShortCoverAvgPrice,

                        session.BuyAvgPrice,

                        ParseDecimal(ExtractDelimitedValue(proofBundle, "exit_fill_price"), 0m),

                        ParseDecimal(ExtractDelimitedValue(proofBundle, "close_fill_price"), 0m),

                        ParseDecimal(ExtractDelimitedValue(proofBundle, "exit_price"), 0m),

                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LastProofExitPrice), 0m),

                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExitFillPrice), 0m),

                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CloseFillPrice), 0m));

                }


                return FirstPositiveDecimal(

                    session.SellAvgPrice,

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "exit_fill_price"), 0m),

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "close_fill_price"), 0m),

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "exit_price"), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LastProofExitPrice), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExitFillPrice), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CloseFillPrice), 0m));

            }

            private static decimal ResolveEconomicLedgerEntryQty(ExecutionSessionState session)

            {

                if (session == null)

                    return 0m;


                string proofBundle = SafeText(session.TradeProofBundle, string.Empty);

                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);

                return FirstPositiveDecimal(

                    session.BuyExecutedQty,

                    session.ExchangeFilledQty,

                    session.TradeProofFilledQuantity,

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "filled_quantity"), 0m),

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "entry_quantity"), 0m),

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "qty"), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FilledQuantity), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EntryQuantity), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LastProofQuantity), 0m));

            }

            private static decimal ResolveEconomicLedgerExitQty(ExecutionSessionState session)

            {

                if (session == null)

                    return 0m;


                string proofBundle = SafeText(session.TradeProofBundle, string.Empty);

                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);

                return FirstPositiveDecimal(

                    session.SellExecutedQty,

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "close_quantity"), 0m),

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "exit_quantity"), 0m),

                    ParseDecimal(ExtractDelimitedValue(proofBundle, "close_filled_qty"), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CloseQuantity), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExitQuantity), 0m),

                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CloseFilledQty), 0m));

            }

            private static bool IsEconomicLedgerShort(ExecutionSessionState session)

            {

                if (session == null)

                    return false;


                return string.Equals(SafeText(session.FinalSideDecision, "NONE"), "SHORT", StringComparison.OrdinalIgnoreCase)

                    || string.Equals(SafeText(session.PositionSideTruth, "NONE"), "SHORT", StringComparison.OrdinalIgnoreCase)

                    || string.Equals(SafeText(session.OpenAction, "NONE"), "SELL_TO_OPEN", StringComparison.OrdinalIgnoreCase)

                    || string.Equals(SafeText(session.DirectionalLifecycle, "NONE"), "SELL_TO_OPEN", StringComparison.OrdinalIgnoreCase);

            }

            private static string BuildTradeAnalyticsJsonLine(ExecutionSessionState session, EconomicConsequenceEntry e)

            {

                if (session == null || e == null) return string.Empty;

                var inv = System.Globalization.CultureInfo.InvariantCulture;

                var proof = (session.ExecutionTruth != null) ? session.ExecutionTruth.Proof : null;


                decimal realized_net = proof != null ? proof.RealizedNet : 0m;

                decimal expected_net = proof != null ? proof.ExpectedNet : 0m;

                decimal realized_vs_expected_ratio = proof != null ? proof.RealizedVsExpectedRatio : 0m;

                decimal mfe = proof != null ? proof.Mfe : 0m;

                decimal mae = proof != null ? proof.Mae : 0m;

                decimal fees = proof != null ? proof.Fees : 0m;

                decimal spread = proof != null ? proof.Spread : 0m;

                decimal slippage = proof != null ? proof.Slippage : 0m;

                decimal proof_score = proof != null ? proof.ProofScore : 0m;

                decimal holding_seconds = proof != null ? proof.HoldingSeconds : 0m;

                decimal entry_quality = proof != null ? proof.EntryQuality : 0m;

                decimal exit_quality = proof != null ? proof.ExitQuality : 0m;

                string entry_quality_verdict = proof != null ? (proof.EntryQualityVerdict ?? "") : "";

                decimal signal_price = proof != null ? proof.SignalPrice : 0m;

                decimal final_gate_price = proof != null ? proof.FinalGatePrice : 0m;

                decimal fill_price = proof != null ? proof.FillPrice : 0m;

                decimal spread_at_submit_bps = proof != null ? proof.SpreadAtSubmitBps : 0m;


                double entrySec = 0.0;

                DateTime buyFilled;

                DateTime buyPlaced;

                if (DateTime.TryParse(session.BuyFilledAtUtc, out buyFilled) && DateTime.TryParse(session.BuyPlacedAtUtc, out buyPlaced))

                {

                    entrySec = Math.Max(0.0, (buyFilled - buyPlaced).TotalSeconds);

                }

                double exitSec = 0.0;

                DateTime sellFilled;

                DateTime sellPlaced;

                if (DateTime.TryParse(session.SellFilledAtUtc, out sellFilled) && DateTime.TryParse(session.SellPlacedAtUtc, out sellPlaced))

                {

                    exitSec = Math.Max(0.0, (sellFilled - sellPlaced).TotalSeconds);

                }


                return "{"

                    // Identity

                    + "\"session_id\":\"" + (e.SessionId ?? "") + "\""

                    + ",\"wave_id\":\"" + (e.WaveId ?? "") + "\""

                    + ",\"timestamp\":\"" + DateTime.UtcNow.ToString("O") + "\""

                    + ",\"symbol\":\"" + (e.OwnerSymbol ?? "") + "\""

                    + ",\"side\":\"" + (session.ProofOwnerSide ?? "") + "\""

                    + ",\"horizon\":\"" + (session.ProofOwnerHorizon ?? "") + "\""

                    + ",\"size_usdt\":" + (e.EntryPrice * e.EntryQty).ToString("F4", inv)

                    + ",\"entry_price\":" + e.EntryPrice.ToString(inv)

                    + ",\"exit_price\":" + e.ExitPrice.ToString(inv)

                    + ",\"entry_qty\":" + e.EntryQty.ToString(inv)

                    + ",\"exit_qty\":" + e.ExitQty.ToString(inv)

                    + ",\"realized_pnl_usdt\":" + e.RealizedPnlUsdt.ToString(inv)

                    + ",\"realized_pnl_pct\":" + e.RealizedPnlPct.ToString(inv)

                    + ",\"close_reason\":\"" + EscapeJson(e.CloseReason ?? "") + "\""

                    + ",\"closed_at_utc\":\"" + (e.ClosedAtUtc ?? "") + "\""

                    + ",\"recorded_at_utc\":\"" + (e.RecordedAtUtc ?? "") + "\""


                    // Forecast vs reality

                    + ",\"expected_move_pct\":" + e.ExpectedMovePct.ToString("F4", inv)

                    + ",\"expected_hold_time_sec\":" + e.ExpectedHoldTimeSec.ToString(inv)

                    + ",\"actual_move_pct\":" + e.ActualMovePct.ToString("F4", inv)

                    + ",\"fully_loaded_pnl_usdt\":" + e.FullyLoadedPnlUsdt.ToString("F4", inv)

                    + ",\"estimated_full_cost_usdt\":" + e.EstimatedFullCostUsdt.ToString("F4", inv)

                    + ",\"expectation_reality_gap_class\":\"" + EscapeJson(e.ExpectationRealityGapClass ?? "") + "\""

                    + ",\"cost_resistance_class\":\"" + EscapeJson(e.CostResistanceClass ?? "") + "\""

                    + ",\"underperformance_primary_owner\":\"" + EscapeJson(e.UnderperformancePrimaryOwner ?? "") + "\""

                    + ",\"open_decision_quality\":\"" + EscapeJson(e.OpenDecisionQuality ?? "") + "\""

                    + ",\"close_decision_quality\":\"" + EscapeJson(e.CloseDecisionQuality ?? "") + "\""


                    // Cognitive/Intelligence

                    + ",\"entry_regime_family_fit\":" + e.EntryRegimeFamilyFit.ToString("F4", inv)

                    + ",\"entry_volatility_fit\":" + e.EntryVolatilityFit.ToString("F4", inv)

                    + ",\"entry_intelligence\":" + e.EntryIntelligenceScore.ToString("F4", inv)

                    + ",\"peak_favorable_unrealized_pct\":" + e.PeakFavorableUnrealizedPct.ToString("F4", inv)

                    + ",\"entry_fragility\":" + e.EntryFragilityScore.ToString("F4", inv)

                    + ",\"entry_why_this\":\"" + EscapeJson(e.EntryWhyThis ?? "") + "\""

                    + ",\"order_intent_verdict\":\"" + EscapeJson(e.OrderIntentVerdict ?? "") + "\""

                    + ",\"requested_execution_style\":\"" + EscapeJson(e.RequestedExecutionStyle ?? "") + "\""

                    + ",\"effective_execution_style\":\"" + EscapeJson(e.EffectiveExecutionStyle ?? "") + "\""

                    + ",\"entry_order_type\":\"" + EscapeJson(e.EntryOrderType ?? "") + "\""

                    + ",\"entry_time_in_force\":\"" + EscapeJson(e.EntryTimeInForce ?? "") + "\""

                    + ",\"entry_maker_attempted\":" + (e.EntryMakerAttempted ? "true" : "false")

                    + ",\"entry_maker_result\":\"" + EscapeJson(e.EntryMakerResult ?? "") + "\""

                    + ",\"spread_snapshot_bps\":" + e.SpreadSnapshotBps.ToString("F4", inv)

                    + ",\"slippage_estimate_bps\":" + e.SlippageEstimateBps.ToString("F4", inv)

                    + ",\"partial_fill_count\":" + e.PartialFillCount.ToString(inv)

                    + ",\"cancel_replace_count\":" + e.CancelReplaceCount.ToString(inv)

                    + ",\"reprice_count\":" + e.RepriceCount.ToString(inv)

                    + ",\"reprice_reason\":\"" + EscapeJson(e.RepriceReason ?? "") + "\""

                    + ",\"estimated_execution_cost_usdt\":" + e.EstimatedExecutionCostUsdt.ToString("F4", inv)

                    + ",\"realized_execution_cost_usdt\":" + e.RealizedExecutionCostUsdt.ToString("F4", inv)

                    + ",\"exact_execution_cost_attribution\":\"" + EscapeJson(e.ExactExecutionCostAttribution ?? "") + "\""

                    + ",\"fill_quality_verdict\":\"" + EscapeJson(e.FillQualityVerdict ?? "") + "\""

                    + ",\"expected_gross_move_pct\":" + e.ExpectedGrossMovePct.ToString("F4", inv)

                    + ",\"expected_fully_loaded_pnl_usdt\":" + e.ExpectedFullyLoadedPnlUsdt.ToString("F4", inv)


                    // Telemetry

                    + ",\"session_status\":\"" + (session.SessionStatus ?? "") + "\""

                    + ",\"realized_net\":" + realized_net.ToString(inv)

                    + ",\"expected_net\":" + expected_net.ToString(inv)

                    + ",\"realized_vs_expected_ratio\":" + realized_vs_expected_ratio.ToString("F4", inv)

                    + ",\"mfe\":" + mfe.ToString("F4", inv)

                    + ",\"mae\":" + mae.ToString("F4", inv)

                    + ",\"fees\":" + fees.ToString("F4", inv)

                    + ",\"spread\":" + spread.ToString("F4", inv)

                    + ",\"slippage\":" + slippage.ToString("F4", inv)

                    + ",\"proof_verdict\":\"" + EscapeJson(e.ProofVerdict ?? "") + "\""

                    + ",\"proof_score\":" + proof_score.ToString("F4", inv)

                    + ",\"holding_seconds\":" + holding_seconds.ToString(inv)

                    + ",\"entry_quality\":" + entry_quality.ToString("F4", inv)

                    + ",\"exit_quality\":" + exit_quality.ToString("F4", inv)

                    + ",\"entry_quality_verdict\":\"" + EscapeJson(entry_quality_verdict) + "\""

                    + ",\"signal_price\":" + signal_price.ToString(inv)

                    + ",\"final_gate_price\":" + final_gate_price.ToString(inv)

                    + ",\"fill_price\":" + fill_price.ToString(inv)

                    + ",\"spread_at_submit_bps\":" + spread_at_submit_bps.ToString("F4", inv)

                    + ",\"market_regime\":\"" + EscapeJson(session.PredictiveMarketRegime ?? "") + "\""

                    + ",\"atr_bps\":" + session.PredictiveAtrBps.ToString(inv)

                    + ",\"obi\":" + session.EntryOrderBookImbalance.ToString("F4", inv)

                    + ",\"cvd\":" + session.EntryCumulativeVolumeDelta.ToString("F4", inv)

                    + ",\"correlation_status\":\"" + EscapeJson(session.EntryCorrelationStatus ?? "") + "\""

                    + ",\"entry_seconds_to_fill\":" + entrySec.ToString("F2", inv)

                    + ",\"exit_seconds_to_fill\":" + exitSec.ToString("F2", inv)

                    + ",\"queue_seniority_pct\":" + session.MakerQueueSeniorityPct.ToString("F2", inv)

                    + ",\"estimated_mainnet_queue_seniority_pct\":" + session.EstimatedMainnetQueueSeniorityPct.ToString("F2", inv)

                    + ",\"estimated_mainnet_slippage_bps\":" + session.EstimatedMainnetSlippageBps.ToString("F2", inv)

                    + ",\"chaser_iterations\":" + e.CancelReplaceCount.ToString(inv)

                    + "}";

            }
        }
    }
}
