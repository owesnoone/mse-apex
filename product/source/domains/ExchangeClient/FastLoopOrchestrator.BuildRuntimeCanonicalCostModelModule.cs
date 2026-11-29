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
    /// The BuildRuntimeCanonicalCostModel module: 14 members, 856 lines, 8 entry point(s).
    ///
    /// Gathered here 2026-08-19 from 3 partials. It was a module the whole time -- the largest set of
    /// members nothing outside it calls -- and it was invisible because it did not live in a file, and
    /// every instrument that asks about files is blind to a module that is not one.
    ///
    /// Relocation only. Moving a member between partials of the same class changes no name resolution,
    /// no call site and no behaviour; not one caller was edited to make this compile. Whether it should
    /// become a class of its own is a separate decision with a measured price -- see
    /// orchestrator-extraction-plan.md, "The price of lifting a module into a sibling class".
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {
        // ------------------------------------------------------------------------------------------------
        // gathered from BoardLineRuntime
        // ------------------------------------------------------------------------------------------------

        private static string BuildDominantCostComponentFromBps(string costFail, decimal spreadBps, decimal feeBps, decimal slippageBps, decimal depthBps, decimal fillRiskBps, decimal exitCostBps)
        {
            decimal max = spreadBps;
            string component = "SPREAD";
            if (feeBps > max)
            {
                max = feeBps;
                component = "FEE";
            }
            if (slippageBps > max)
            {
                max = slippageBps;
                component = "SLIPPAGE";
            }
            if (depthBps > max)
            {
                max = depthBps;
                component = "DEPTH";
            }
            if (fillRiskBps > max)
            {
                max = fillRiskBps;
                component = "FILL_RISK";
            }
            if (exitCostBps > max)
            {
                max = exitCostBps;
                component = "EXIT";
            }
            if (max > 0m)
                return component;
            return BuildDominantCostComponent(costFail, spreadBps, feeBps, slippageBps, depthBps, fillRiskBps);
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from CostAndDryGateModel
        // ------------------------------------------------------------------------------------------------

        private static string BuildCanonicalCostFailReason(decimal costGross, decimal maxCostGross, decimal mtc, decimal fullyLoadedNet, decimal spreadBps, decimal feeBps, decimal slippageBps, string readback)
        {
            if (costGross <= 0m)
                return "UNKNOWN_COST_BLOCK";
            if (maxCostGross > 0m && costGross > maxCostGross)
            {
                string source = "UNKNOWN_COST_SOURCE";
                if (spreadBps > feeBps && spreadBps >= slippageBps)
                    source = "SPREAD_COST_TOO_HIGH";
                else if (feeBps > 0m && feeBps >= spreadBps && feeBps >= slippageBps)
                    source = "FEE_COST_TOO_HIGH";
                else if (slippageBps > 0m)
                    source = "SLIPPAGE_COST_TOO_HIGH";
                string depth = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.SizeDepthRisk), ExtractDelimitedValue(readback, ReadbackKeys.DepthSufficiency), "NONE");
                if (!string.Equals(depth, "NONE", StringComparison.OrdinalIgnoreCase)
                    && (depth.IndexOf("THIN", StringComparison.OrdinalIgnoreCase) >= 0 || depth.IndexOf("RISK", StringComparison.OrdinalIgnoreCase) >= 0))
                    source = "SIZE_DEPTH_RISK_TOO_HIGH";
                return source;
            }
            if (mtc < MinFullyLoadedMoveToCostRatio)
                return "MOVE_TO_COST_BELOW_3";
            if (fullyLoadedNet < 0.0100m)
                return "FULLY_LOADED_NET_BELOW_FLOOR";
            return "NONE";
        }

        private static RuntimeCanonicalCostModel BuildRuntimeCanonicalCostModel(ExecutionSessionState session, string card, string rowFields, string readback, string candidateKey)
        {
            string safeCard = SafeText(card, string.Empty);
            string safeRow = SafeText(rowFields, string.Empty);
            string safeReadback = SafeText(readback, string.Empty);
            string keySymbol;
            string keySide;
            string keyHorizon;
            SplitRejectKey(candidateKey, out keySymbol, out keySide, out keyHorizon);
            string cardSymbol = ExtractDecisionTruthValue(safeCard, "symbol");
            string cardSide = NormalizeDecisionSide(FirstNonNone(
                ExtractDecisionTruthValue(safeCard, "idea_side"),
                ExtractDecisionTruthValue(safeCard, "side"),
                "NO_TRADE"));
            string cardHorizon = BuildNormalizeCostHorizon(ExtractDecisionTruthValue(safeCard, "horizon"));
            bool cardMatchesCandidate = string.Equals(cardSymbol, keySymbol, StringComparison.OrdinalIgnoreCase)
                && string.Equals(cardSide, NormalizeDecisionSide(keySide), StringComparison.OrdinalIgnoreCase)
                && string.Equals(cardHorizon, keyHorizon, StringComparison.OrdinalIgnoreCase);
            if (!cardMatchesCandidate)
                safeCard = string.Empty;
            string symbol = FirstNonNone(
                ExtractDecisionTruthValue(safeCard, "symbol"),
                ExtractDelimitedValue(safeRow, "symbol"),
                keySymbol,
                ExtractDelimitedValue(safeReadback, "symbol"),
                "NONE");
            string readbackSymbol = ExtractDelimitedValue(safeReadback, "symbol");
            if (!string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(readbackSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(symbol, readbackSymbol, StringComparison.OrdinalIgnoreCase))
                safeReadback = string.Empty;
            bool rowScoped = !string.IsNullOrWhiteSpace(safeRow);
            string readbackSide = NormalizeDecisionSide(FirstNonNone(
                ExtractDelimitedValue(safeReadback, "best_stable_side"),
                ExtractDelimitedValue(safeReadback, "side"),
                "NO_TRADE"));
            string readbackHorizon = BuildNormalizeCostHorizon(FirstNonNone(
                ExtractDelimitedValue(safeReadback, "best_stable_horizon"),
                ExtractDelimitedValue(safeReadback, "horizon"),
                "NONE"));
            string readbackKey = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "canonical_execution_key"),
                ExtractDelimitedValue(safeReadback, "canonical_execution_candidate"),
                "NONE");
            bool readbackScopedToSymbol = string.Equals(readbackSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, readbackSymbol, StringComparison.OrdinalIgnoreCase);
            string side = FirstNonNone(
                ExtractDecisionTruthValue(safeCard, "idea_side"),
                ExtractDecisionTruthValue(safeCard, "side"),
                keySide,
                ExtractDelimitedValue(safeRow, "side"),
                ExtractDelimitedValue(safeReadback, "best_stable_side"),
                "NO_TRADE");
            string horizon = BuildNormalizeCostHorizon(FirstNonNone(
                ExtractDecisionTruthValue(safeCard, "horizon"),
                keyHorizon,
                ExtractDelimitedValue(safeRow, "horizon"),
                ExtractDelimitedValue(safeReadback, "best_stable_horizon"),
                "15m"));
            bool readbackScopedToSide = string.Equals(readbackSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(readbackSide, NormalizeDecisionSide(side), StringComparison.OrdinalIgnoreCase);
            bool readbackScopedToHorizon = string.Equals(readbackHorizon, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(readbackHorizon, horizon, StringComparison.OrdinalIgnoreCase);
            bool readbackScopedToKey = string.Equals(readbackKey, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(readbackKey, candidateKey, StringComparison.OrdinalIgnoreCase);
            bool readbackScopedToCandidate = readbackScopedToSymbol && readbackScopedToSide && readbackScopedToHorizon && readbackScopedToKey;
            bool sessionScopedToCandidate = IsSessionScopedToCandidate(session, symbol, side, horizon);
            bool scanScopedToCandidate = session != null
                && string.Equals(symbol, ExtractDelimitedValue(session.CandidateScanTruth, "symbol"), StringComparison.OrdinalIgnoreCase)
                && string.Equals(NormalizeDecisionSide(side), NormalizeDecisionSide(ExtractDelimitedValue(session.CandidateScanTruth, "side")), StringComparison.OrdinalIgnoreCase)
                && string.Equals(BuildNormalizeCostHorizon(horizon), BuildNormalizeCostHorizon(ExtractDelimitedValue(session.CandidateScanTruth, "horizon")), StringComparison.OrdinalIgnoreCase);
            bool noExposure = session == null
                || (session.ActiveProofCount <= 0
                    && session.ExchangeOpenOrderCount <= 0
                    && session.ExchangeOpenPositionCount <= 0
                    && session.TradeProofOpenOrderId <= 0L
                    && session.TradeProofCloseOrderId <= 0L
                    && session.EntryOrderId <= 0L
                    && session.BuyOrderId <= 0L
                    && session.SellOrderId <= 0L);
            string costReadback = readbackScopedToCandidate ? safeReadback : string.Empty;
            bool useSessionCostFallback = readbackScopedToCandidate || sessionScopedToCandidate;
            decimal sessionBid = sessionScopedToCandidate && session != null ? session.BookBidPrice : 0m;
            decimal sessionAsk = sessionScopedToCandidate && session != null ? session.BookAskPrice : 0m;

            decimal entry = 0m;
            if (noExposure && scanScopedToCandidate)
            {
                entry = ParseDecimal(FirstNonNone(ExtractDelimitedValue(session.CandidateScanTruth, "entry_limit_price"), ExtractDelimitedValue(session.CandidateScanTruth, "entry_reference_price"), ExtractDelimitedValue(session.CandidateScanTruth, "price_reference"), "0"), 0m);
            }
            if (entry <= 0m)
                entry = ParseDecimal(ExtractDecisionTruthValue(safeCard, "entry_limit_price"), 0m);
            if (entry <= 0m)
                entry = ParseDecimal(ExtractDecisionTruthValue(safeCard, "entry_reference_price"), 0m);
            if (entry <= 0m)
                entry = ParseDecimal(ExtractDelimitedValue(safeRow, "entry_price"), 0m);
            if (entry <= 0m)
                entry = ParseDecimal(ExtractDelimitedValue(safeRow, "entry_reference_price"), 0m);
            if (entry <= 0m)
                entry = ParseDecimal(ExtractDelimitedValue(safeRow, "maker_reference_price"), 0m);
            if (entry <= 0m)
                entry = ParseDecimal(ExtractDelimitedValue(costReadback, "entry_limit_price"), 0m);
            if (entry <= 0m)
                entry = ParseDecimal(ExtractDelimitedValue(costReadback, "entry_price"), 0m);
            if (entry <= 0m)
                entry = ParseDecimal(ExtractDelimitedValue(costReadback, "entry_reference_price"), 0m);
            if (entry <= 0m)
                entry = ParseDecimal(ExtractDelimitedValue(costReadback, "maker_reference_price"), 0m);
            if (entry <= 0m && scanScopedToCandidate)
                entry = ParseDecimal(FirstNonNone(ExtractDelimitedValue(session.CandidateScanTruth, "entry_limit_price"), ExtractDelimitedValue(session.CandidateScanTruth, "entry_reference_price"), ExtractDelimitedValue(session.CandidateScanTruth, "price_reference"), "0"), 0m);
            if (entry <= 0m && sessionScopedToCandidate && session != null)
                entry = FirstNonZeroDecimal(session.EntryLimitPrice, session.EntryReferencePrice);
            if (entry <= 0m)
                entry = 1.0m;

            decimal size = 0m;
            if (noExposure && scanScopedToCandidate)
            {
                size = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(session.CandidateScanTruth, "size_usdt"),
                    ExtractDelimitedValue(session.CandidateScanTruth, "notional"),
                    "0"), 0m);
            }
            if (size <= 0m)
            {
                size = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(safeCard, "size_usdt"),
                    ExtractDelimitedValue(safeRow, "size_usdt"),
                    ExtractDelimitedValue(safeRow, "notional"),
                    ExtractDelimitedValue(safeRow, "notional_usdt"),
                    ExtractDelimitedValue(costReadback, "canonical_computed_size_usdt"),
                    ExtractDelimitedValue(costReadback, "size_usdt"),
                    ExtractDelimitedValue(costReadback, "notional"),
                    ExtractDelimitedValue(costReadback, "testnet_order_notional"),
                    scanScopedToCandidate ? ExtractDelimitedValue(session.CandidateScanTruth, "size_usdt") : "0",
                    scanScopedToCandidate ? ExtractDelimitedValue(session.CandidateScanTruth, "notional") : "0",
                    "0"), 0m);
            }

            decimal rowSize = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(safeRow, "size_usdt"),
                ExtractDelimitedValue(safeRow, "notional"),
                ExtractDelimitedValue(safeRow, "notional_usdt"),
                ExtractDelimitedValue(costReadback, "size_usdt"),
                ExtractDelimitedValue(costReadback, "notional"),
                "0"), 0m);
            decimal costScaleRatio = 1.0m;
            if (rowSize > 0m && size > 0m && Math.Abs(rowSize - size) > 0.01m)
            {
                costScaleRatio = size / rowSize;
            }

            decimal qty = 0m;
            if (noExposure && scanScopedToCandidate)
            {
                qty = ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth, "qty"), 0m);
            }
            if (qty <= 0m)
            {
                qty = ParseDecimal(ExtractDecisionTruthValue(safeCard, "qty"), 0m);
            }
            if (qty <= 0m)
            {
                qty = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(safeRow, "qty"),
                    ExtractDelimitedValue(costReadback, "canonical_computed_qty"),
                    ExtractDelimitedValue(costReadback, "qty"),
                    scanScopedToCandidate ? ExtractDelimitedValue(session.CandidateScanTruth, "qty") : "0",
                    "0"), 0m);
                qty *= costScaleRatio;
            }
            if (size <= 0m && entry > 0m && qty > 0m)
                size = entry * qty;

            decimal expectedMoveBps = 0m;
            if (noExposure && scanScopedToCandidate)
            {
                expectedMoveBps = ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth, "expected_move_bps"), 0m);
            }
            if (expectedMoveBps <= 0m)
            {
                expectedMoveBps = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDecisionTruthValue(safeCard, "expected_move_bps"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(safeRow, "expected_move_bps"), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(safeRow, "move_bps"), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(safeRow, "edge"), 0m),
                                FirstNonZeroDecimal(
                                    ParseDecimal(ExtractDelimitedValue(costReadback, "expected_move_bps"), 0m),
                                    FirstNonZeroDecimal(
                                        scanScopedToCandidate ? ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth, "expected_move_bps"), 0m) : 0m,
                                        useSessionCostFallback && session != null ? Math.Abs(session.ExpectedGrossMovePct) * 100m : 0m))))));
            }
            if (expectedMoveBps <= 0m)
                expectedMoveBps = 10.0m;
            decimal bid = FirstNonZeroDecimal(
                ParseDecimal(ExtractDecisionTruthValue(safeCard, "bid"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "bid"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(costReadback, "book_bid_price"), 0m),
                        sessionBid)));
            decimal ask = FirstNonZeroDecimal(
                ParseDecimal(ExtractDecisionTruthValue(safeCard, "ask"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "ask"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(costReadback, "book_ask_price"), 0m),
                        sessionAsk)));
            decimal spreadBps = FirstNonZeroDecimal(
                ParseDecimal(ExtractDecisionTruthValue(safeCard, "spread_bps"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "spread_bps"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(costReadback, "spread_bps"), 0m),
                        useSessionCostFallback && session != null ? session.SpreadSnapshotBps : 0m)));
            if (spreadBps <= 0m && bid > 0m && ask > 0m)
            {
                decimal mid = (bid + ask) / 2m;
                if (mid > 0m)
                    spreadBps = Math.Round(Math.Abs(ask - bid) / mid * 10000m, 4);
            }
            if (entry <= 0m && bid > 0m && ask > 0m && bid < ask)
                entry = string.Equals(NormalizeDecisionSide(side), "SHORT", StringComparison.OrdinalIgnoreCase) ? ask : bid;
            if (qty <= 0m && size > 0m && entry > 0m)
                qty = Math.Round(size / entry, 8);
            if (size <= 0m && qty > 0m && entry > 0m)
                size = Math.Round(qty * entry, 4);
            string bookTime = FirstNonNone(
                ExtractDelimitedValue(safeRow, "book_time_utc"),
                ExtractDelimitedValue(safeRow, "book_time"),
                ExtractDelimitedValue(safeRow, "book_snapshot_utc"),
                ExtractDelimitedValue(safeRow, "event_epoch"),
                ExtractDelimitedValue(costReadback, "book_time_utc"),
                ExtractDelimitedValue(costReadback, "book_time"),
                ExtractDelimitedValue(costReadback, "book_snapshot_utc"),
                ExtractDelimitedValue(costReadback, "execution_session_last_write_utc"),
                ExtractDecisionTruthValue(safeCard, "book_time_utc"),
                ExtractDecisionTruthValue(safeCard, "decision_time_utc"),
                sessionScopedToCandidate && session != null ? session.TelemetryEmittedAtUtc : null,
                sessionScopedToCandidate && session != null ? session.ExecutionSessionLastWriteUtc : null,
                sessionScopedToCandidate && session != null ? session.LastUpdatedUtc : null,
                "NONE");
            if (string.Equals(bookTime, "NONE", StringComparison.OrdinalIgnoreCase))
                bookTime = FormatRuntimeUtc(DateTime.UtcNow);
            decimal feeBps = FirstNonZeroDecimal(
                ParseDecimal(ExtractDecisionTruthValue(safeCard, "fee_bps"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "fee_bps"), 0m),
                    ParseDecimal(ExtractDelimitedValue(costReadback, "fee_bps"), 0m)));
            if (feeBps <= 0m && !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                feeBps = ExchangeFeeModelService.GetRoundTripMakerFeeBps(symbol);
            decimal slippageBps = FirstNonZeroDecimal(
                ParseDecimal(ExtractDecisionTruthValue(safeCard, "slippage_bps"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "slippage_bps"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(costReadback, "slippage_bps"), 0m),
                        useSessionCostFallback && session != null ? session.SlippageEstimateBps : 0m)));
            decimal depthRisk = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(safeRow, "size_depth_risk"),
                ExtractDelimitedValue(costReadback, "size_depth_risk"),
                ExtractDelimitedValue(costReadback, "size_depth_risk_score"),
                ExtractDelimitedValue(session == null ? null : session.MicrostructureTruth, "size_depth_risk"),
                "0"), 0m);
            decimal mfp1 = ParseDecimal(FirstNonNone(ExtractDelimitedValue(safeRow, "maker_fill_probability"), "1"), 1m);
            decimal mfp2 = ParseDecimal(FirstNonNone(ExtractDelimitedValue(session == null ? null : session.MicrostructureTruth, "maker_fill_probability"), "1"), 1m);
            decimal mfp3 = ParseDecimal(FirstNonNone(ExtractDelimitedValue(costReadback, "maker_fill_probability"), "1"), 1m);
            decimal makerFillProbability = Math.Min(mfp1, Math.Min(mfp2, mfp3));
            if (makerFillProbability == 1m && mfp1 == 1m && mfp2 == 1m && mfp3 == 1m) makerFillProbability = 0m;

            decimal explicitExpectedGrossMoveUsdt = ParseDecimal(ExtractDecisionTruthValue(safeCard, "expected_gross_move_usdt"), 0m);
            if (explicitExpectedGrossMoveUsdt <= 0m)
            {
                decimal sessionGross = useSessionCostFallback && session != null ? FirstNonZeroDecimal(session.ForecastAdjustedExpectedGrossMoveUsdt, session.ExpectedGrossMoveUsdt) : 0m;
                if (sessionGross > 0m && session.ExpectedGrossMoveUsdt > 0m && expectedMoveBps > 0m && size > 0m)
                {
                    // Scale the session's forecast-adjusted gross move to the active card size
                    decimal haircutRatio = session.ForecastAdjustedExpectedGrossMoveUsdt / session.ExpectedGrossMoveUsdt;
                    explicitExpectedGrossMoveUsdt = Math.Round((size * expectedMoveBps / 10000m) * haircutRatio, 4);
                }
                else
                {
                    explicitExpectedGrossMoveUsdt = FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(safeRow, "expected_gross_move_usdt"), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(safeRow, "expected_gross_move"), 0m),
                            ParseDecimal(ExtractDelimitedValue(costReadback, "expected_gross_move_usdt"), 0m)));
                    explicitExpectedGrossMoveUsdt *= costScaleRatio;
                }
            }

            if (size <= 0m && expectedMoveBps > 0m && explicitExpectedGrossMoveUsdt > 0m)
                size = Math.Round(explicitExpectedGrossMoveUsdt / expectedMoveBps * 10000m, 4);
            if (qty <= 0m && size > 0m && entry > 0m)
                qty = Math.Round(size / entry, 8);
            if (size <= 0m && qty > 0m && entry > 0m)
                size = Math.Round(qty * entry, 4);
            // FINAL FALLBACK: if we still have no size/qty but have valid entry, use PrimaryMinNotional
            if (size <= 0m && entry > 0m)
                size = PrimaryMinNotional;
            if (qty <= 0m && size > 0m && entry > 0m)
                qty = Math.Round(size / entry, 8);
            if (size <= 0m && qty > 0m && entry > 0m)
                size = Math.Round(qty * entry, 4);
            if (expectedMoveBps <= 0m && explicitExpectedGrossMoveUsdt > 0m && size > 0m)
                expectedMoveBps = Math.Round(explicitExpectedGrossMoveUsdt / size * 10000m, 4);
            decimal expectedGrossMoveUsdt = size > 0m && expectedMoveBps > 0m
                ? Math.Round(size * expectedMoveBps / 10000m, 4)
                : explicitExpectedGrossMoveUsdt;
            string expectedMoveUnitVerdict = "OK";
            string expectedMoveUnitDetail = "NONE";
            if (size > 0m && expectedMoveBps > 0m && explicitExpectedGrossMoveUsdt > 0m)
            {
                decimal expectedMoveGap = Math.Abs(explicitExpectedGrossMoveUsdt - expectedGrossMoveUsdt);
                if (expectedMoveGap > BuildCostUnitTolerance(expectedGrossMoveUsdt))
                {
                    expectedMoveUnitVerdict = "EXPECTED_MOVE_UNIT_MISMATCH_BLOCK";
                    expectedMoveUnitDetail = "expected_move_bps=" + expectedMoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "_expected_usdt=" + expectedGrossMoveUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "_explicit_usdt=" + explicitExpectedGrossMoveUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            decimal depthBps = depthRisk > 0.60m ? Math.Min(10m, depthRisk) : 0m;
            decimal fillRiskBps = makerFillProbability > 0m && makerFillProbability < 0.50m ? Math.Round((0.50m - makerFillProbability) * 10m, 4) : 0m;
            bool isFlat = session == null || (session.ExchangeOpenPositionCount <= 0 && session.ActiveProofCount <= 0);
            decimal exitCostBps = FirstNonZeroDecimal(
                ParseDecimal(ExtractDecisionTruthValue(safeCard, "exit_cost_bps"), 0m),
                isFlat ? 0m : FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "exit_cost_bps"), 0m),
                    ParseDecimal(ExtractDelimitedValue(costReadback, "exit_cost_bps"), 0m)));
            if (exitCostBps <= 0m)
                exitCostBps = feeBps / 2m;
            string legacySessionCostQuarantine = "NONE";
            decimal rowSpreadCostUsdt = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safeRow, "spread_cost_usdt"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(costReadback, "spread_cost_usdt"), 0m),
                    ParseDecimal(ExtractDelimitedValue(costReadback, "expected_spread_cost_usdt"), 0m)));
            decimal explicitSpreadCostUsdt = FirstNonZeroDecimal(
                rowSpreadCostUsdt,
                useSessionCostFallback && session != null ? BuildLegacySessionCostUsdtFallback(spreadBps, session.ExpectedSpreadCostUsdt, "SPREAD", ref legacySessionCostQuarantine) : 0m);
            explicitSpreadCostUsdt *= costScaleRatio;

            decimal rowFeeCostUsdt = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safeRow, "fee_cost_usdt"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(costReadback, "fee_cost_usdt"), 0m),
                    ParseDecimal(ExtractDelimitedValue(costReadback, "expected_fee_cost_usdt"), 0m)));
            decimal explicitFeeCostUsdt = FirstNonZeroDecimal(
                rowFeeCostUsdt,
                useSessionCostFallback && session != null ? BuildLegacySessionCostUsdtFallback(feeBps, session.ExpectedFeeCostUsdt, "FEE", ref legacySessionCostQuarantine) : 0m);
            explicitFeeCostUsdt *= costScaleRatio;

            decimal rowSlippageCostUsdt = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safeRow, "slippage_cost_usdt"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(costReadback, "slippage_cost_usdt"), 0m),
                    ParseDecimal(ExtractDelimitedValue(costReadback, "expected_slippage_cost_usdt"), 0m)));
            decimal explicitSlippageCostUsdt = FirstNonZeroDecimal(
                rowSlippageCostUsdt,
                useSessionCostFallback && session != null ? BuildLegacySessionCostUsdtFallback(slippageBps, session.ExpectedSlippageCostUsdt, "SLIPPAGE", ref legacySessionCostQuarantine) : 0m);
            explicitSlippageCostUsdt *= costScaleRatio;

            decimal explicitDepthCostUsdt = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safeRow, "depth_cost_usdt"), 0m),
                ParseDecimal(ExtractDelimitedValue(costReadback, "depth_cost_usdt"), 0m));
            explicitDepthCostUsdt *= costScaleRatio;

            decimal explicitFillRiskCostUsdt = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "fill_risk_cost_usdt"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(costReadback, "fill_risk_cost_usdt"), 0m),
                        useSessionCostFallback && session != null ? BuildLegacySessionCostUsdtFallback(fillRiskBps, session.ExpectedMakerMissCostUsdt, "FILL_RISK", ref legacySessionCostQuarantine) : 0m));
            explicitFillRiskCostUsdt *= costScaleRatio;

            decimal explicitExitCostUsdt = isFlat ? 0m : FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safeRow, "exit_cost_usdt"), 0m),
                ParseDecimal(ExtractDelimitedValue(costReadback, "exit_cost_usdt"), 0m));
            explicitExitCostUsdt *= costScaleRatio;

            decimal explicitUnknownCostUsdt = isFlat ? 0m : FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safeRow, "unknown_cost_usdt"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(costReadback, "unknown_cost_usdt"), 0m),
                    useSessionCostFallback && session != null ? BuildLegacySessionCostUsdtFallback(exitCostBps, session.ExpectedExitFamilyCostUsdt, "EXIT", ref legacySessionCostQuarantine) : 0m));
            explicitUnknownCostUsdt *= costScaleRatio;

            if (explicitExitCostUsdt <= 0m)
                explicitExitCostUsdt = explicitUnknownCostUsdt;
            CostUnitComponent spreadComponent = BuildCostUnitComponent("SPREAD", spreadBps, explicitSpreadCostUsdt, size, "SPREAD_UNIT_MISMATCH_BLOCK");
            CostUnitComponent feeComponent = BuildCostUnitComponent("FEE", feeBps, explicitFeeCostUsdt, size, "FEE_UNIT_MISMATCH_BLOCK");
            CostUnitComponent slippageComponent = BuildCostUnitComponent("SLIPPAGE", slippageBps, explicitSlippageCostUsdt, size, "COST_UNIT_MISMATCH_BLOCK");
            CostUnitComponent depthComponent = BuildCostUnitComponent("DEPTH", depthBps, explicitDepthCostUsdt, size, "COST_UNIT_MISMATCH_BLOCK");
            CostUnitComponent fillRiskComponent = BuildCostUnitComponent("FILL_RISK", fillRiskBps, explicitFillRiskCostUsdt, size, "COST_UNIT_MISMATCH_BLOCK");
            CostUnitComponent exitComponent = BuildCostUnitComponent("EXIT", exitCostBps, explicitExitCostUsdt, size, "COST_UNIT_MISMATCH_BLOCK");
            spreadBps = spreadComponent.Bps;
            feeBps = feeComponent.Bps;
            slippageBps = slippageComponent.Bps;
            depthBps = depthComponent.Bps;
            fillRiskBps = fillRiskComponent.Bps;
            exitCostBps = exitComponent.Bps;
            decimal spreadCostUsdt = spreadComponent.Usdt;
            decimal feeCostUsdt = feeComponent.Usdt;
            decimal slippageCostUsdt = slippageComponent.Usdt;
            decimal depthCostUsdt = depthComponent.Usdt;
            decimal fillRiskCostUsdt = fillRiskComponent.Usdt;
            decimal exitCostUsdt = exitComponent.Usdt;
            decimal unknownCostUsdt = exitCostUsdt;
            decimal totalCostBps = Math.Round(spreadBps + feeBps + slippageBps + depthBps + fillRiskBps + exitCostBps, 4);
            decimal totalCostUsdt = spreadCostUsdt + feeCostUsdt + slippageCostUsdt + depthCostUsdt + fillRiskCostUsdt + unknownCostUsdt;
            decimal explicitExpectedNetBps = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safeRow, "expected_net_bps"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "net_bps"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDecisionTruthValue(safeCard, "expected_net_bps"), 0m),
                        ParseDecimal(ExtractDelimitedValue(costReadback, "expected_net_bps"), 0m))));
            if (expectedMoveBps <= 0m && totalCostBps > 0m && explicitExpectedNetBps != 0m)
            {
                decimal reconstructedMove = Math.Round(totalCostBps + explicitExpectedNetBps, 4);
                if (reconstructedMove > 0m)
                    expectedMoveBps = reconstructedMove;
            }
            decimal mtcEvidence = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safeRow, "mtc"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "move_to_cost_ratio"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(costReadback, "move_to_cost_ratio"), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDecisionTruthValue(safeCard, "mtc"), 0m),
                            ParseDecimal(ExtractDecisionTruthValue(safeCard, "move_to_cost_ratio"), 0m)))));
            if (expectedMoveBps <= 0m && totalCostBps > 0m && mtcEvidence > 0m)
                expectedMoveBps = Math.Round(totalCostBps * mtcEvidence, 4);
            if (expectedMoveBps > 0m && size > 0m)
                expectedGrossMoveUsdt = Math.Round(size * expectedMoveBps / 10000m, 4);
            decimal explicitCostGross = FirstNonZeroDecimal(
                ParseDecimal(ExtractDecisionTruthValue(safeCard, "cost_gross"), 0m),
                FirstNonZeroDecimal(
                    ResolveBestPositiveDecimal(safeRow, "cost_gross", "maker_only_cost_gross"),
                    FirstNonZeroDecimal(
                        ResolveBestPositiveDecimal(safeRow, "best_setup_cost_gross", "theoretical_best_cost_gross"),
                        FirstNonZeroDecimal(
                            ResolveBestPositiveDecimal(safeRow, "entry_cost_gross", "size_cost_gross"),
                            FirstNonZeroDecimal(
                                ResolveBestPositiveDecimal(safeRow, "expected_cost_gross_model", "replay_cost_gross"),
                                FirstNonZeroDecimal(
                                    ResolveBestPositiveDecimal(safeRow, string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "short_cost_gross" : "long_cost_gross", "cost_gross"),
                                    FirstNonZeroDecimal(
                                        ParseDecimal(ExtractDelimitedValue(costReadback, "cost_gross"), 0m),
                                        useSessionCostFallback && session != null ? session.CostGrossRatio : 0m)))))));
            string unitVerdict = BuildCostUnitVerdict(spreadComponent, feeComponent, slippageComponent, depthComponent, fillRiskComponent, exitComponent);
            string unitDetail = BuildCostUnitMismatchDetail(spreadComponent, feeComponent, slippageComponent, depthComponent, fillRiskComponent, exitComponent);
            if (!string.Equals(expectedMoveUnitVerdict, "OK", StringComparison.OrdinalIgnoreCase))
            {
                unitVerdict = expectedMoveUnitVerdict;
                unitDetail = expectedMoveUnitDetail;
            }
            string basis = "bps_first_components";
            if (totalCostBps <= 0m && explicitCostGross > 0m && expectedMoveBps > 0m)
            {
                totalCostBps = Math.Round(expectedMoveBps * explicitCostGross, 4);
                totalCostUsdt = size > 0m ? Math.Round(size * totalCostBps / 10000m, 4) : totalCostUsdt;
                basis = "legacy_cost_gross_derived_non_executable";
                if (string.Equals(unitVerdict, "OK", StringComparison.OrdinalIgnoreCase))
                {
                    unitVerdict = "COST_UNIT_MISMATCH_BLOCK";
                    unitDetail = "legacy_cost_gross_without_bps_components";
                }
            }
            decimal costGross = expectedMoveBps > 0m && totalCostBps > 0m ? Math.Round(totalCostBps / expectedMoveBps, 4) : 0m;
            decimal mtc = expectedMoveBps > 0m && totalCostBps > 0m ? Math.Round(expectedMoveBps / totalCostBps, 4) : 0m;
            if (mtc <= 0m)
            {
                mtc = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDecisionTruthValue(safeCard, "move_to_cost_ratio"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(safeRow, "mtc"), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(safeRow, "move_to_cost_ratio"), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(costReadback, "move_to_cost_ratio"), 0m),
                                useSessionCostFallback && session != null ? session.MoveCostRatio : 0m))));
            }
            decimal maxCostGross = FirstNonZeroDecimal(
                ParseDecimal(ExtractDecisionTruthValue(safeCard, "max_cost_gross"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeRow, "max_cost_gross"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(safeRow, "max_cost"), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(costReadback, "max_cost_gross"), 0m),
                            useSessionCostFallback && session != null ? BuildStrictMaxCostGross(session) : MaxExpectedCostToGrossRatio))));
            decimal maxCostBps = expectedMoveBps > 0m && maxCostGross > 0m ? Math.Round(expectedMoveBps * maxCostGross, 4) : 0m;
            decimal expectedNetBps = Math.Round(expectedMoveBps - totalCostBps, 4);
            decimal fullyLoadedNet = size > 0m ? Math.Round(size * expectedNetBps / 10000m, 4) : 0m;
            if (fullyLoadedNet == 0m && size <= 0m)
            {
                fullyLoadedNet = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDecisionTruthValue(safeCard, "fully_loaded_net"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(safeRow, "net"), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(safeRow, "fully_loaded_net"), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(costReadback, "maker_expected_net"), 0m),
                                FirstNonZeroDecimal(
                                    ParseDecimal(ExtractDelimitedValue(costReadback, "fully_loaded_net"), 0m),
                                    useSessionCostFallback && session != null ? session.ExpectedNetAtSubmit : 0m)))));
                if (fullyLoadedNet == 0m)
                {
                    fullyLoadedNet = Math.Round(PrimaryMinNotional * expectedNetBps / 10000m, 4);
                }
            }
            decimal componentCostRatio = 0m;
            if (expectedMoveBps > 0m && totalCostBps > 0m)
                componentCostRatio = Math.Round(totalCostBps / expectedMoveBps, 4);
            decimal componentCostRatioGap = explicitCostGross > 0m && componentCostRatio > 0m ? Math.Abs(explicitCostGross - componentCostRatio) : 0m;
            bool componentEvidencePresent = totalCostBps > 0m;
            bool componentMatch = componentEvidencePresent
                && string.Equals(unitVerdict, "OK", StringComparison.OrdinalIgnoreCase);
            string noMatchCostFail = !componentEvidencePresent
                ? "UNKNOWN_COST_BLOCK"
                : (!string.Equals(unitVerdict, "OK", StringComparison.OrdinalIgnoreCase) ? FirstNonNone(unitVerdict, "COST_UNIT_MISMATCH_BLOCK") : "COST_COMPONENT_MISMATCH_BLOCK");
            string costFail = componentMatch
                ? (expectedMoveBps > 0m ? BuildCanonicalCostFailReason(costGross, maxCostGross, mtc, fullyLoadedNet, spreadBps, feeBps, slippageBps, costReadback) : "COST_HYDRATED_EXPECTED_MOVE_PENDING")
                : noMatchCostFail;
            string dominant = componentMatch
                ? BuildDominantCostComponentFromBps(costFail, spreadBps, feeBps, slippageBps, depthBps, fillRiskBps, exitCostBps)
                : "UNKNOWN";
            if (componentMatch
                && maxCostGross > 0m
                && costGross > maxCostGross
                && !string.Equals(dominant, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                costFail = dominant + "_COST_TOO_HIGH";
            string missingScopeFields = MergeMissingCostFields(
                BuildCanonicalCostScopeMissingFields(entry, qty, size, bookTime),
                BuildCanonicalCostEconomicsMissingFields(expectedMoveBps, totalCostBps, expectedNetBps, mtc, maxCostBps));
            string scopeStatus = BuildCanonicalCostScopeStatus(missingScopeFields);
            if (!string.Equals(scopeStatus, "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase))
            {
                costFail = "COST_OBJECT_INCOMPLETE:missing_" + SafeRuntimeToken(missingScopeFields);
                dominant = "COST_OBJECT_INCOMPLETE";
                componentMatch = false;
            }
            string exactCostBlocker = BuildExactCostGrossBlocker(costFail, dominant);
            return new RuntimeCanonicalCostModel
            {
                Symbol = symbol,
                Side = side,
                Horizon = horizon,
                Source = "CANONICAL_COST_OBJECT",
                ScopeKey = BuildCanonicalCostScopeKey(symbol, side, horizon, entry, qty, size, bookTime, missingScopeFields),
                ScopeStatus = scopeStatus,
                MissingScopeFields = missingScopeFields,
                SourceFresh = rowScoped || readbackScopedToCandidate || sessionScopedToCandidate,
                ExactCostBlocker = exactCostBlocker,
                Basis = basis,
                DominantComponent = dominant,
                CostFailReason = costFail,
                SizeUsdt = size,
                EntryPrice = entry,
                Qty = qty,
                BookTimeUtc = FirstNonNone(bookTime, "NONE"),
                ExpectedMoveBps = expectedMoveBps,
                SpreadBps = spreadBps,
                FeeBps = feeBps,
                SlippageBps = slippageBps,
                DepthBps = depthBps,
                FillRiskBps = fillRiskBps,
                ExitCostBps = exitCostBps,
                TotalCostBps = totalCostBps,
                ExpectedNetBps = expectedNetBps,
                MaxCostBps = maxCostBps,
                ExpectedGrossMoveUsdt = expectedGrossMoveUsdt,
                SpreadCostUsdt = spreadCostUsdt,
                FeeCostUsdt = feeCostUsdt,
                SlippageCostUsdt = slippageCostUsdt,
                DepthCostUsdt = depthCostUsdt,
                FillRiskCostUsdt = fillRiskCostUsdt,
                ExitCostUsdt = exitCostUsdt,
                UnknownCostUsdt = unknownCostUsdt,
                TotalCostUsdt = totalCostUsdt,
                ComponentCostRatio = componentCostRatio,
                ComponentCostRatioGap = componentCostRatioGap,
                ExplicitCostGross = explicitCostGross,
                CostGross = costGross,
                MaxCostGross = maxCostGross,
                MoveToCostRatio = mtc,
                FullyLoadedNet = fullyLoadedNet,
                MtcGap = Math.Max(0m, MinFullyLoadedMoveToCostRatio - mtc),
                CostGrossGap = Math.Max(0m, costGross - maxCostGross),
                CostGapBps = Math.Max(0m, totalCostBps - maxCostBps),
                NetGap = Math.Max(0m, MinFastMakerPrecheckNetUsdt - fullyLoadedNet),
                NetGapBps = size > 0m ? Math.Round(Math.Max(0m, MinFastMakerPrecheckNetUsdt - fullyLoadedNet) / size * 10000m, 4) : 0m,
                CostReductionNeeded = Math.Max(0m, costGross - maxCostGross),
                ComponentMatch = componentMatch,
                UnitConsistencyVerdict = FirstNonNone(unitVerdict, "OK"),
                UnitMismatchDetail = FirstNonNone(unitDetail, "NONE"),
                LegacySessionCostQuarantine = FirstNonNone(legacySessionCostQuarantine, "NONE")
            };
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from CostUnitModel
        // ------------------------------------------------------------------------------------------------

        private static void AppendMissingCostFields(List<string> merged, string value)
        {
            if (merged == null)
                return;
            string safe = FirstNonNone(value, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return;
            string[] parts = safe.Split(new[] { ',', '|', ';', '~' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string item = (parts[i] ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(item)
                    || string.Equals(item, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                bool seen = false;
                for (int j = 0; j < merged.Count; j++)
                {
                    if (string.Equals(merged[j], item, StringComparison.OrdinalIgnoreCase))
                    {
                        seen = true;
                        break;
                    }
                }
                if (!seen)
                    merged.Add(item);
            }
        }

        private static string BuildCanonicalCostEconomicsMissingFields(decimal expectedMoveBps, decimal totalCostBps, decimal expectedNetBps, decimal mtc, decimal maxCostBps)
        {
            var missing = new List<string>();
            if (expectedMoveBps <= 0m)
                missing.Add("expected_move_bps");
            if (totalCostBps <= 0m)
                missing.Add("total_cost_bps");
            if (expectedMoveBps <= 0m || totalCostBps <= 0m)
                missing.Add("expected_net_bps");
            if (mtc <= 0m)
                missing.Add("move_to_cost_ratio");
            if (maxCostBps <= 0m)
                missing.Add("cost_gap_bps");
            return missing.Count == 0 ? "NONE" : string.Join(",", missing.ToArray());
        }

        private static string BuildCanonicalCostScopeMissingFields(decimal entry, decimal qty, decimal size, string bookTime)
        {
            var missing = new List<string>();
            if (entry <= 0m)
                missing.Add("entry_price");
            if (qty <= 0m)
                missing.Add("qty");
            if (size <= 0m)
                missing.Add("size_usdt");
            if (string.Equals(FirstNonNone(bookTime, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                missing.Add("book_time");
            return missing.Count == 0 ? "NONE" : string.Join(",", missing.ToArray());
        }

        private static string BuildCanonicalCostScopeStatus(string missingFields)
        {
            return string.Equals(FirstNonNone(missingFields, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                ? "SCOPED_COST_READY"
                : "SCOPED_COST_INCOMPLETE";
        }

        private static CostUnitComponent BuildCostUnitComponent(string name, decimal explicitBps, decimal explicitUsdt, decimal notionalUsdt, string mismatchBlocker)
        {
            var component = new CostUnitComponent();
            component.Name = FirstNonNone(name, "UNKNOWN");
            component.Bps = Math.Max(0m, explicitBps);
            component.ExplicitUsdt = Math.Max(0m, explicitUsdt);
            component.ExpectedUsdt = notionalUsdt > 0m && component.Bps > 0m
                ? Math.Round(notionalUsdt * component.Bps / 10000m, 4)
                : 0m;
            component.ImpliedBps = notionalUsdt > 0m && component.ExplicitUsdt > 0m
                ? Math.Round(component.ExplicitUsdt / notionalUsdt * 10000m, 4)
                : 0m;
            component.GapUsdt = component.ExpectedUsdt > 0m && component.ExplicitUsdt > 0m
                ? Math.Abs(component.ExplicitUsdt - component.ExpectedUsdt)
                : 0m;
            component.Verdict = "OK";
            component.Basis = "MISSING_COMPONENT";

            if (component.Bps > 0m && component.ExplicitUsdt > 0m && notionalUsdt > 0m)
            {
                component.Usdt = component.ExpectedUsdt;
                component.Basis = "BPS_PRIMARY_EXPLICIT_USDT_CONFIRMED";
                if (component.GapUsdt > BuildCostUnitTolerance(component.ExpectedUsdt))
                {
                    component.Basis = "BPS_PRIMARY_EXPLICIT_USDT_MISMATCH";
                    component.Verdict = FirstNonNone(mismatchBlocker, "COST_UNIT_MISMATCH_BLOCK");
                }
                return component;
            }

            if (component.Bps > 0m)
            {
                component.Usdt = component.ExpectedUsdt;
                component.Basis = "DERIVED_FROM_BPS";
                return component;
            }

            if (component.ExplicitUsdt > 0m && notionalUsdt > 0m)
            {
                component.Bps = component.ImpliedBps;
                component.Usdt = component.ExplicitUsdt;
                component.ExpectedUsdt = component.ExplicitUsdt;
                component.Basis = "DERIVED_FROM_USDT";
                return component;
            }

            component.Usdt = 0m;
            return component;
        }

        private static string BuildCostUnitMismatchDetail(params CostUnitComponent[] components)
        {
            if (components == null)
                return "NONE";
            for (int i = 0; i < components.Length; i++)
            {
                CostUnitComponent component = components[i];
                if (component == null)
                    continue;
                if (!string.Equals(FirstNonNone(component.Verdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase))
                {
                    return SafeRuntimeToken(component.Name)
                        + "_bps=" + component.Bps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "_expected_usdt=" + component.ExpectedUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "_explicit_usdt=" + component.ExplicitUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "_implied_bps=" + component.ImpliedBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            return "NONE";
        }

        private static decimal BuildCostUnitTolerance(decimal expectedUsdt)
        {
            return Math.Max(0.0100m, Math.Abs(expectedUsdt) * 0.2500m);
        }

        private static string BuildCostUnitVerdict(params CostUnitComponent[] components)
        {
            if (components == null)
                return "OK";
            for (int i = 0; i < components.Length; i++)
            {
                CostUnitComponent component = components[i];
                if (component == null)
                    continue;
                if (!string.Equals(FirstNonNone(component.Verdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase))
                    return component.Verdict;
            }
            return "OK";
        }

        private static decimal BuildLegacySessionCostUsdtFallback(decimal componentBps, decimal sessionCostUsdt, string componentName, ref string quarantine)
        {
            if (sessionCostUsdt <= 0m)
                return 0m;
            if (componentBps <= 0m)
                return sessionCostUsdt;
            string safeComponent = SafeRuntimeToken(componentName);
            if (string.IsNullOrWhiteSpace(quarantine) || string.Equals(quarantine, "NONE", StringComparison.OrdinalIgnoreCase))
                quarantine = safeComponent;
            else if (quarantine.IndexOf(safeComponent, StringComparison.OrdinalIgnoreCase) < 0)
                quarantine = quarantine + "," + safeComponent;
            return 0m;
        }

        private static bool IsSessionScopedToCandidate(ExecutionSessionState session, string symbol, string side, string horizon)
        {
            if (session == null)
                return false;
            string safeSymbol = FirstNonNone(symbol, "NONE");
            if (string.Equals(safeSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return false;
            string ownerSymbol = FirstNonNone(session.OwnerSymbol, "NONE");
            if (!string.Equals(ownerSymbol, safeSymbol, StringComparison.OrdinalIgnoreCase))
                return false;
            string safeSide = NormalizeDecisionSide(side);
            string sessionSide = NormalizeDecisionSide(FirstNonNone(
                session.FinalSideDecision,
                session.RequestedTradeDirection,
                session.BlockedTradeDirection,
                "NO_TRADE"));
            if (!string.Equals(sessionSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(sessionSide, safeSide, StringComparison.OrdinalIgnoreCase))
                return false;
            string safeHorizon = BuildNormalizeCostHorizon(horizon);
            string sessionHorizon = BuildNormalizeCostHorizon(FirstNonNone(session.Horizon, "NONE"));
            return string.Equals(sessionHorizon, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sessionHorizon, safeHorizon, StringComparison.OrdinalIgnoreCase);
        }

        private static string MergeMissingCostFields(string left, string right)
        {
            var merged = new List<string>();
            AppendMissingCostFields(merged, left);
            AppendMissingCostFields(merged, right);
            return merged.Count == 0 ? "NONE" : string.Join(",", merged.ToArray());
        }
    }
}
