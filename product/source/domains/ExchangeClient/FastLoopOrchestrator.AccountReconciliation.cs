using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        internal sealed class AccountPositionEvidence
        {
            public string Symbol { get; set; }
            public string Side { get; set; }
            public decimal PositionAmt { get; set; }
            public decimal EntryPrice { get; set; }
            public decimal MarkPrice { get; set; }
            public decimal UnrealizedPnl { get; set; }
            public int OpenOrderCount { get; set; }
            public int TradeCount { get; set; }
            public int IncomeCount { get; set; }
            public string Classification { get; set; }
            public string RepairOrderId { get; set; }
            public string RepairClientOrderId { get; set; }
            public string RepairStatus { get; set; }
            public decimal RepairOrigQty { get; set; }
            public decimal RepairExecutedQty { get; set; }
            public string LatestApexOpenOrderId { get; set; }
            public string LatestApexOpenClientOrderId { get; set; }
            public bool LatestApexOpenAfterRepair { get; set; }
            public string Blocker { get; set; }
        }


        private static bool TryCompleteKnownApexFlatExitFromExchange(ExecutionSessionState session, UnifiedExchangeClient client, string previousOpenPositionsSummary)
        {
            if (session == null || client == null)
                return false;
            if (session.ExchangeOpenPositionCount > 0 || session.ExchangeOpenOrderCount > 0 || session.ExchangePositionAmt != 0m)
                return false;

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            long closeOrderId = FirstPositiveLong(
                session.ActiveExitOrderId,
                session.SellOrderId,
                session.TradeProofCloseOrderId,
                ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId), 0L),
                ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.LastProofCloseOrderId), 0L),
                ParseLong(ExtractAccountPositionSummaryToken(previousOpenPositionsSummary, "repair"), 0L));
            if (closeOrderId <= 0L)
                return false;

            string symbol = FirstNonNone(
                ExtractFirstAccountPositionSummaryPart(previousOpenPositionsSummary, 0),
                session.ProofOwnerSymbol,
                session.LastOpenSymbol,
                session.OwnerSymbol,
                ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol),
                ExtractDelimitedValue(readback, ReadbackKeys.Symbol),
                "NONE").Trim().ToUpperInvariant();
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE_ACCOUNT", StringComparison.OrdinalIgnoreCase)
                || symbol.Length == 0)
                return false;

            BinanceOrderResult closeOrder = null;
            try { closeOrder = client.QueryOrder(symbol, closeOrderId); }
            catch { closeOrder = null; }
            if (closeOrder == null || !closeOrder.Success || closeOrder.OrderId <= 0L || !IsFilledStatus(closeOrder.Status))
                return false;

            long entryOrderId = FirstPositiveLong(
                session.TradeProofOpenOrderId,
                session.BuyOrderId,
                session.EntryOrderId,
                ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.OrderId), 0L),
                ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.LastProofOrderId), 0L),
                ParseLong(ExtractAccountPositionSummaryToken(previousOpenPositionsSummary, "latest_open"), 0L));
            BinanceOrderResult entryOrder = null;
            if (entryOrderId > 0L)
            {
                try { entryOrder = client.QueryOrder(symbol, entryOrderId); }
                catch { entryOrder = null; }
            }

            string tradesError;
            List<BinanceUserTradeResult> trades = client.GetUserTrades(symbol, 1000, out tradesError);

            decimal entryQty = entryOrder != null && entryOrder.ExecutedQty > 0m ? entryOrder.ExecutedQty : FirstNonZeroDecimal(session.TradeProofFilledQuantity, session.BuyExecutedQty);
            decimal entryPrice = entryOrder != null && entryOrder.Price > 0m ? entryOrder.Price : FirstNonZeroDecimal(session.TradeProofEntryFillPrice, session.BuyAvgPrice);
            decimal entryQuote = entryOrder != null && entryOrder.CummulativeQuoteQty > 0m ? entryOrder.CummulativeQuoteQty : session.BuyQuoteQty;
            decimal entryCommission = session.TradeProofFeeUsdt;
            long entryTimeMs = entryOrder == null ? 0L : entryOrder.UpdateTimeMs;
            decimal closeQty = closeOrder.ExecutedQty;
            decimal closePrice = closeOrder.Price;
            decimal closeQuote = closeOrder.CummulativeQuoteQty;
            decimal closeCommission = 0m;
            decimal realizedPnl = 0m;
            long closeTimeMs = closeOrder.UpdateTimeMs;

            if (trades != null)
            {
                for (int i = 0; i < trades.Count; i++)
                {
                    BinanceUserTradeResult trade = trades[i];
                    if (trade == null || trade.OrderId <= 0L)
                        continue;
                    if (entryOrderId > 0L && trade.OrderId == entryOrderId)
                    {
                        if (trade.Qty > 0m)
                            entryQty = Math.Max(entryQty, trade.Qty);
                        if (trade.Price > 0m)
                            entryPrice = trade.Price;
                        if (trade.QuoteQty > 0m)
                            entryQuote = Math.Max(entryQuote, trade.QuoteQty);
                        if (string.Equals(trade.CommissionAsset, "USDT", StringComparison.OrdinalIgnoreCase))
                            entryCommission += trade.Commission;
                        if (trade.TimeMs > entryTimeMs)
                            entryTimeMs = trade.TimeMs;
                    }
                    else if (trade.OrderId == closeOrderId)
                    {
                        if (trade.Qty > 0m)
                            closeQty = Math.Max(closeQty, trade.Qty);
                        if (trade.Price > 0m)
                            closePrice = trade.Price;
                        if (trade.QuoteQty > 0m)
                            closeQuote = Math.Max(closeQuote, trade.QuoteQty);
                        if (string.Equals(trade.CommissionAsset, "USDT", StringComparison.OrdinalIgnoreCase))
                            closeCommission += trade.Commission;
                        realizedPnl += trade.RealizedPnl;
                        if (trade.TimeMs > closeTimeMs)
                            closeTimeMs = trade.TimeMs;
                    }
                }
            }
            if (entryPrice <= 0m && entryQty > 0m && entryQuote > 0m)
                entryPrice = entryQuote / entryQty;
            if (closePrice <= 0m && closeQty > 0m && closeQuote > 0m)
                closePrice = closeQuote / closeQty;

            string entryOrderSide = entryOrder == null ? SafeText(session.OpenOrderSide, "BUY") : SafeText(entryOrder.Side, "BUY");
            string side = string.Equals(entryOrderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
            string horizon = FirstNonNone(session.ProofOwnerHorizon, ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon), ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon), ExecutionParams.GetFallbackHorizonLabel());
            string edgeId = symbol + "_" + side + "_" + horizon;

            ApplySideVocabulary(session, side);
            session.OwnerSymbol = symbol;
            session.LastOpenSymbol = symbol;
            session.ProofOwnerSymbol = symbol;
            session.ProofOwnerSide = side;
            session.ProofOwnerHorizon = horizon;
            session.ProofOwnerEdgeId = edgeId;
            session.ActiveProofEdgeId = edgeId;
            session.ActiveProofEdges = edgeId;
            if (entryOrderId > 0L)
            {
                session.EntryOrderId = entryOrderId;
                session.BuyOrderId = entryOrderId;
                session.TradeProofOpenOrderId = entryOrderId;
                session.ProofOwnerOrderId = entryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                session.ProofOwnerEntryOrderId = session.ProofOwnerOrderId;
            }
            session.BuyStatus = "FILLED";
            session.ExchangeOrderStatus = "FILLED";
            session.BuyExecutedQty = entryQty;
            session.BuyAvgPrice = entryPrice;
            session.BuyQuoteQty = entryQuote;
            session.TradeProofEntryFillPrice = entryPrice;
            session.TradeProofFilledQuantity = entryQty;
            session.TradeProofFeeUsdt = entryCommission;
            session.ExchangeFillPrice = entryPrice;
            session.ExchangeFilledQty = entryQty;
            session.ExchangeCommission = entryCommission;
            if (entryTimeMs > 0L)
            {
                session.BuyFilledAtUtc = BuildUtcFromUnixMilliseconds(entryTimeMs);
                if (string.IsNullOrWhiteSpace(session.BuyPlacedAtUtc))
                    session.BuyPlacedAtUtc = session.BuyFilledAtUtc;
            }

            session.TradeProofCloseOrderId = closeOrderId;
            session.SellOrderId = closeOrderId;
            session.ActiveExitOrderId = closeOrderId;
            session.ActiveExitOrderStatus = "FILLED";
            session.SellStatus = "FILLED";
            session.SellOrderClassification = "PROOF_EVALUATED_NOT_ACTIVE";
            session.SellExecutedQty = closeQty;
            session.SellAvgPrice = closePrice;
            session.SellQuoteQty = closeQuote;
            if (closeTimeMs > 0L)
            {
                session.SellFilledAtUtc = BuildUtcFromUnixMilliseconds(closeTimeMs);
                if (string.IsNullOrWhiteSpace(session.SellPlacedAtUtc))
                    session.SellPlacedAtUtc = session.SellFilledAtUtc;
            }

            session.RealizedPnlUsdt = realizedPnl - entryCommission - closeCommission;
            session.RealizedVsExpected = session.RealizedPnlUsdt - session.ExpectedNetAtSubmit;
            session.CurrentUnrealizedNet = session.RealizedPnlUsdt;
            session.ExchangePositionAmt = 0m;
            session.ExchangeUnrealizedPnl = 0m;
            session.ExchangeOpenPositionCount = 0;
            session.ExchangeOpenPositionsSummary = "NONE";
            session.ExchangeOpenOrderCount = 0;
            session.OpenOrderIds = "NONE";
            session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
            session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
            session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangePositionState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangeHistoryHydrationState = "PROOF_EVALUATED";
            session.ExchangeHistoryBlocker = "NONE";
            session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";
            if (string.IsNullOrWhiteSpace(session.CloseReason) || string.Equals(session.CloseReason, "NONE", StringComparison.OrdinalIgnoreCase))
                session.CloseReason = "EXCHANGE_POSITION_CLOSED";
            session.ExitLifecycleState = "PROOF_EVALUATED";
            session.ExitEligibilityState = "PROOF_EVALUATED";
            session.ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ExchangeReconciliationState = "PROOF_EVALUATED";
            session.SessionStatus = "CLOSED";
            session.ActiveProofCount = 0;
            session.ExactBlocker = "NONE";
            session.ParallelProofBlocker = "NONE";
            session.NextFamilyAction = "RUN_CAPPED_PARALLEL_PROOF";
            session.ExactNextAction = "RUN_CAPPED_PARALLEL_PROOF";
            session.EntryRootCause = BuildEntryRootCause(session);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofEdge, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofOrderId, entryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofCloseOrderId, closeOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofSymbol, symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofSide, side);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofHorizon, horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofRealizedNet, session.RealizedPnlUsdt.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            ApplyTerminalEvaluatedProofContract(session);
            return true;
        }

        private static void AddTrackedSymbolPositionIfMissing(ExecutionSessionState session, UnifiedExchangeClient client, List<BinanceFuturesPosition> openPositions)
        {
            if (session == null || client == null || openPositions == null)
                return;

            string symbol = FirstNonNone(session.ProofOwnerSymbol, session.LastOpenSymbol, session.OwnerSymbol, "NONE").Trim().ToUpperInvariant();
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE_ACCOUNT", StringComparison.OrdinalIgnoreCase)
                || symbol.Length == 0)
                return;

            for (int i = 0; i < openPositions.Count; i++)
            {
                BinanceFuturesPosition existing = openPositions[i];
                if (existing != null && string.Equals(SafeText(existing.Symbol, "NONE"), symbol, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            BinanceFuturesPosition tracked = null;
            try { tracked = client.GetFuturesPosition(symbol); }
            catch { tracked = null; }
            if (tracked == null || !tracked.HasOpenPosition || tracked.PositionAmt == 0m)
                return;
            openPositions.Add(tracked);
        }


        private static void ApplyAuthoritativeOpenPositionPriceTruth(ExecutionSessionState session, UnifiedExchangeClient client)
        {
            if (session == null || client == null)
                return;
            if (session.ActiveProofCount <= 0 || session.ExchangeOpenPositionCount <= 0)
                return;

            string symbol = FirstNonNone(session.ProofOwnerSymbol, session.LastOpenSymbol, session.OwnerSymbol, "NONE").Trim().ToUpperInvariant();
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || symbol.Length == 0)
                return;

            BinanceFuturesPosition position = null;
            try { position = client.GetFuturesPosition(symbol); }
            catch { position = null; }
            if (position == null || !position.HasOpenPosition || position.PositionAmt == 0m)
                return;
            if (!string.Equals(SafeText(position.Symbol, symbol).Trim().ToUpperInvariant(), symbol, StringComparison.OrdinalIgnoreCase))
                return;

            decimal ownerLastPrice = 0m;
            try
            {
                BinancePriceResult currentPrice = client.GetCurrentPrice(symbol);
                if (currentPrice != null && currentPrice.Success && currentPrice.Price > 0m)
                    ownerLastPrice = currentPrice.Price;
            }
            catch { ownerLastPrice = 0m; }
            try
            {
                BinanceBookTickerResult ownerBook = client.GetBookTicker(symbol);
                if (ownerBook != null && ownerBook.Success && ownerBook.BidPrice > 0m && ownerBook.AskPrice > 0m)
                {
                    session.BookBidPrice = ownerBook.BidPrice;
                    session.BookAskPrice = ownerBook.AskPrice;
                }
            }
            catch { }

            string side = position.PositionAmt < 0m ? "SHORT" : "LONG";
            string horizon = FirstNonNone(session.ProofOwnerHorizon, ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "proof_owner_horizon"), ExecutionParams.GetFallbackHorizonLabel());
            string edgeId = symbol + "_" + side + "_" + horizon;

            ApplySideVocabulary(session, side);
            ApplyActivePositionSideTruth(session, side);
            session.OwnerSymbol = symbol;
            session.LastOpenSymbol = symbol;
            session.SessionStatus = "POSITION_ACTIVE";
            session.ActiveProofCount = 1;
            session.ActiveProofEdgeId = edgeId;
            session.ActiveProofEdges = edgeId;
            session.ProofOwnerEdgeId = edgeId;
            session.ProofOwnerSymbol = symbol;
            session.ProofOwnerSide = side;
            session.ProofOwnerHorizon = horizon;
            session.ProofOwnerStatus = session.ActiveExitOrderId > 0L ? "EXIT_ORDER_PENDING" : "POSITION_ACTIVE";
            session.ExchangePositionAmt = position.PositionAmt;
            session.ProofOwnerPositionAmt = position.PositionAmt;
            session.ExchangeUnrealizedPnl = position.UnrealizedProfit;
            session.ExchangeMarkPrice = position.MarkPrice;
            session.ProofOwnerMarkPrice = position.MarkPrice;
            if (position.EntryPrice > 0m)
            {
                session.ProofOwnerEntryPrice = position.EntryPrice;
                session.BuyAvgPrice = position.EntryPrice;
                session.ExchangeFillPrice = position.EntryPrice;
                session.TradeProofEntryFillPrice = position.EntryPrice;
                session.EntryLimitPrice = position.EntryPrice;
                session.EntryReferencePrice = position.EntryPrice;
                session.SignalPrice = position.EntryPrice;
                session.FinalGatePrice = position.EntryPrice;
            }
            decimal qty = Math.Abs(position.PositionAmt);
            if (qty > 0m)
            {
                session.BuyExecutedQty = qty;
                session.ExchangeFilledQty = qty;
                session.TradeProofFilledQuantity = qty;
            }

            if (session.SellExecutedQty <= 0m || session.TradeProofCloseOrderId <= 0L)
            {
                session.RealizedPnlUsdt = 0m;
                session.RealizedPnlPct = 0m;
                if (session.SellExecutedQty <= 0m)
                {
                    session.SellFilledAtUtc = string.Empty;
                    session.SessionClosedAtUtc = string.Empty;
                }
            }

            if (session.ActiveExitOrderId <= 0L)
            {
                session.SellOrderId = 0L;
                session.SellStatus = "NONE";
                session.SellExecutedQty = 0m;
                session.SellAvgPrice = 0m;
                session.SellQuoteQty = 0m;
                session.TradeProofCloseOrderId = 0L;
                session.CloseReason = "NONE";
                session.SellFilledAtUtc = string.Empty;
                session.SellPlacedAtUtc = string.Empty;
                session.SessionClosedAtUtc = string.Empty;
            }

            session.ExchangePositionState = "KNOWN_APEX_POSITION_REHYDRATED_FROM_EXCHANGE_POSITION";
            session.ExchangeReconciliationState = "KNOWN_APEX_POSITION_REHYDRATED_FROM_EXCHANGE_POSITION";
            session.ExchangePositionReconciliationState = "KNOWN_APEX_POSITION_REHYDRATED_FROM_EXCHANGE_POSITION";
            session.ProofHydrationState = "PROOF_RUNNING_WITH_REAL_FILL";
            session.ExitLifecycleState = session.ActiveExitOrderId > 0L ? "EXIT_ORDER_PENDING" : "POSITION_MONITORING";
            session.ExitEligibilityState = session.ExitLifecycleState;
            session.SellOrderClassification = session.ExitLifecycleState;
            session.OpenOrderReconciliationState = session.ActiveExitOrderId > 0L ? "EXIT_ORDER_PENDING" : "ACTIVE_PROOF_POSITION_OPEN";
            session.ProofMonitorPositionSafety = "POSITION_SAFETY_KNOWN";
            session.ProofHealthState = "PROOF_HEALTH_OK";
            session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ACTIVE";

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, side);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryPrice, session.ProofOwnerEntryPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerMarkPrice, session.ProofOwnerMarkPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            if (ownerLastPrice > 0m)
            {
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeLastPrice, ownerLastPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.LastPrice, ownerLastPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.TickerPrice, ownerLastPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.CurrentPrice, ownerLastPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.PnlBasis, "LAST_PRICE");
            }
            if (session.BookBidPrice > 0m && session.BookAskPrice > 0m)
            {
                readback = SetDelimitedValue(readback, ReadbackKeys.BookBidPrice, session.BookBidPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.BookAskPrice, session.BookAskPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            }
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionAmt, session.ExchangePositionAmt.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeUnrealizedPnl, session.ExchangeUnrealizedPnl.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryFillPrice, session.TradeProofEntryFillPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryLimitPrice, session.EntryLimitPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.SignalPrice, session.SignalPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.FinalGatePrice, session.FinalGatePrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, session.ProofHydrationState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, session.ExitLifecycleState);
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, session.OpenOrderReconciliationState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, session.ExchangePositionReconciliationState);
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
        }

        private static bool TryRestoreKnownApexOpenPositionContractFromSessionSummary(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            if (HasKnownApexOpenPositionContract(session))
                return true;
            if (session.ExchangeOpenPositionCount <= 0)
                return false;

            string summary = SafeText(session.ExchangeOpenPositionsSummary, "NONE");
            if (summary.IndexOf("class=APEX_HISTORY", StringComparison.OrdinalIgnoreCase) < 0
                && summary.IndexOf("KNOWN_APEX_POSITION", StringComparison.OrdinalIgnoreCase) < 0
                && summary.IndexOf("PROOF_OWNED", StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            if (!HasLocalApexEntrySessionEvidence(session))
                return false;

            string first = summary.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(first))
                return false;
            string[] parts = first.Split(new[] { ':' }, StringSplitOptions.None);
            if (parts.Length < 2)
                return false;

            string symbol = SafeText(parts[0], "UNKNOWN").Trim();
            if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || symbol.Length == 0)
                return false;
            string side = string.Equals(SafeText(parts[1], "LONG"), "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
            decimal qty = 0m;
            for (int i = 2; i < parts.Length; i++)
            {
                string part = SafeText(parts[i], string.Empty);
                if (part.StartsWith("qty=", StringComparison.OrdinalIgnoreCase))
                    qty = ParseDecimal(part.Substring(4), 0m);
            }
            if (qty == 0m)
                qty = FirstNonZeroDecimal(session.ProofOwnerPositionAmt, session.BuyExecutedQty);
            if (qty == 0m)
                qty = FirstNonZeroDecimal(session.ExchangeFilledQty, session.TradeProofFilledQuantity);
            if (qty == 0m)
                return false;
            if (string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase) && qty > 0m)
                qty = -qty;

            decimal entry = FirstNonZeroDecimal(
                session.SignalPrice,
                FirstNonZeroDecimal(
                    session.FinalGatePrice,
                    FirstNonZeroDecimal(
                        session.EntryLimitPrice,
                        FirstNonZeroDecimal(
                            session.BuyAvgPrice,
                            FirstNonZeroDecimal(session.TradeProofEntryFillPrice, session.ExchangeFillPrice)))));
            if (entry <= 0m)
                entry = FirstNonZeroDecimal(session.ProofOwnerEntryPrice, session.EntryReferencePrice);
            decimal mark = FirstNonZeroDecimal(session.ExchangeMarkPrice, session.ProofOwnerMarkPrice);
            if (mark <= 0m)
                mark = FirstNonZeroDecimal(session.EntryReferencePrice, entry);

            var evidence = new List<AccountPositionEvidence>();
            evidence.Add(new AccountPositionEvidence
            {
                Symbol = symbol,
                Side = side,
                PositionAmt = qty,
                EntryPrice = entry,
                MarkPrice = mark,
                UnrealizedPnl = session.ExchangeUnrealizedPnl,
                OpenOrderCount = Math.Max(0, session.ExchangeOpenOrderCount),
                TradeCount = 0,
                IncomeCount = 0,
                Classification = "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY",
                RepairOrderId = session.ActiveExitOrderId > 0L ? session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NONE",
                RepairStatus = SafeText(session.ActiveExitOrderStatus, "NONE"),
                RepairOrigQty = 0m,
                RepairExecutedQty = 0m,
                LatestApexOpenOrderId = session.EntryOrderId > 0L ? session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NONE",
                LatestApexOpenClientOrderId = FirstNonNone(session.EntryClientOrderId, session.BuyClientOrderId, "NONE"),
                LatestApexOpenAfterRepair = false,
                Blocker = "EXCHANGE_POSITIONS_NOT_RECONCILED"
            });
            return TryApplyKnownApexOpenPositionContractStaticRuntime.TryApplyKnownApexOpenPositionContractStatic(session, evidence);
        }

        private static bool HasLocalApexEntrySessionEvidence(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            bool hasApexClient = IsApexEntryClientOrderId(session.BuyClientOrderId)
                || IsApexEntryClientOrderId(session.EntryClientOrderId);
            if (!hasApexClient)
                return false;
            bool hasTrackedEntry = session.BuyOrderId > 0L
                || session.EntryOrderId > 0L
                || session.TradeProofOpenOrderId > 0L;
            if (!hasTrackedEntry)
                return false;
            return string.Equals(SafeText(session.BuyStatus, "NONE"), "FILLED", StringComparison.OrdinalIgnoreCase)
                || session.BuyExecutedQty > 0m
                || session.ExchangeFilledQty > 0m
                || session.TradeProofFilledQuantity > 0m;
        }


        private static bool CanContinueParallelCycleWithManagedProofExposure(ExecutionSessionState session)
        {
            if (!HasManagedApexProofExposure(session))
                return false;
            int positionSlots = Math.Max(0, Math.Max(session.ExchangeOpenPositionCount, CountAccountSummaryRows(session.ExchangeOpenPositionsSummary)));
            int pendingEntrySlots = CountApexEntryOrderSummaryRows(session.ExchangeAccountOpenOrderSummary);
            int managedExitOrderSlots = CountApexExitOrderSummaryRows(session.ExchangeAccountOpenOrderSummary);
            int openOrderRows = CountAccountSummaryRows(session.ExchangeAccountOpenOrderSummary);
            if (openOrderRows > pendingEntrySlots + managedExitOrderSlots)
                return false;
            if (positionSlots > managedExitOrderSlots)
                return false;
            int active = positionSlots > 0
                ? Math.Max(Math.Max(0, session.ActiveProofCount), positionSlots) + pendingEntrySlots
                : Math.Max(Math.Max(0, session.ActiveProofCount), pendingEntrySlots);
            if (active >= ImmediateParallelMakerSlots)
                return false;
            if (session.ExchangeOpenOrderCount > 0
                && !HasKnownApexPendingEntryOrderContract(session)
                && !HasKnownApexManagedExitOrderContract(session))
                return false;
            string positionState = SafeText(session.ExchangePositionReconciliationState, "NONE");
            string historyState = SafeText(session.ExchangeHistoryHydrationState, "NONE");
            string orderState = SafeText(session.OpenOrderReconciliationState, "NONE");
            if (positionState.IndexOf("UNKNOWN", StringComparison.OrdinalIgnoreCase) >= 0
                || positionState.IndexOf("QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || historyState.IndexOf("QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || orderState.IndexOf("QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return true;
        }

        private static int CountAccountSummaryRows(string summary)
        {
            string safe = SafeText(summary, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OPEN_EXCHANGE_POSITION", StringComparison.OrdinalIgnoreCase))
                return 0;
            if (safe.IndexOf("QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return 0;
            string[] parts = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            int count = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = SafeText(parts[i], "NONE");
                if (string.Equals(part, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "NO_OPEN_EXCHANGE_POSITION", StringComparison.OrdinalIgnoreCase))
                    continue;
                count++;
            }
            return count;
        }

        private static int CountApexEntryOrderSummaryRows(string summary)
        {
            return CountAccountOrderSummaryRowsByRole(summary, true);
        }

        private static int CountApexExitOrderSummaryRows(string summary)
        {
            return CountAccountOrderSummaryRowsByRole(summary, false);
        }

        private static int CountManagedParallelActiveSlots(ExecutionSessionState session)
        {
            if (session == null)
                return 0;
            int positionSlots = Math.Max(Math.Max(0, session.ExchangeOpenPositionCount), CountAccountSummaryRows(session.ExchangeOpenPositionsSummary));
            int pendingEntrySlots = CountApexEntryOrderSummaryRows(session.ExchangeAccountOpenOrderSummary);
            int managedExitOrderSlots = CountApexExitOrderSummaryRows(session.ExchangeAccountOpenOrderSummary);
            int managedBaseSlots = Math.Max(positionSlots, managedExitOrderSlots);
            int activeFromExchange = managedBaseSlots + pendingEntrySlots;
            int activeFromSession = Math.Max(0, session.ActiveProofCount);
            return Math.Max(activeFromSession, activeFromExchange);
        }

        private static int BuildManagedParallelCapacityRemaining(ExecutionSessionState session)
        {
            return Math.Max(0, ImmediateParallelMakerSlots - CountManagedParallelActiveSlots(session));
        }

        private static int CountAccountOrderSummaryRowsByRole(string summary, bool entry)
        {
            string safe = SafeText(summary, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase))
                return 0;
            string[] parts = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            int count = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = SafeText(parts[i], "NONE");
                bool isEntry = part.IndexOf("apex-edge-", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apex-long-open-", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apex-short-open-", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isExit = part.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apxlx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apxsx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apxrlx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apxrsx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apx2lx", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.IndexOf("apx2sx", StringComparison.OrdinalIgnoreCase) >= 0;
                if (entry && isEntry)
                    count++;
                if (!entry && isExit)
                    count++;
            }
            return count;
        }


        private static bool HasKnownApexManagedExitOrderContract(ExecutionSessionState session)
        {
            if (session == null || session.ExchangeOpenOrderCount <= 0)
                return false;
            bool hasTrackedExit = session.ActiveExitOrderId > 0L
                || session.SellOrderId > 0L
                || session.TradeProofCloseOrderId > 0L;
            if (!hasTrackedExit)
                return false;
            bool exitState = string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.OpenOrderReconciliationState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExchangeHistoryHydrationState, "NONE"), "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ActiveExitOrderStatus, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase);
            if (!exitState)
                return false;
            if (IsApexReduceOnlyExitClientOrderId(session.ActiveExitClientOrderId)
                || IsApexReduceOnlyExitClientOrderId(session.SellClientOrderId))
                return true;
            string summary = SafeText(session.ExchangeAccountOpenOrderSummary, "NONE");
            string activeExitId = session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string sellId = session.SellOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string closeId = session.TradeProofCloseOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return summary.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                || summary.IndexOf("apxlx", StringComparison.OrdinalIgnoreCase) >= 0
                || summary.IndexOf("apxsx", StringComparison.OrdinalIgnoreCase) >= 0
                || summary.IndexOf("apxrlx", StringComparison.OrdinalIgnoreCase) >= 0
                || summary.IndexOf("apxrsx", StringComparison.OrdinalIgnoreCase) >= 0
                || summary.IndexOf(activeExitId, StringComparison.OrdinalIgnoreCase) >= 0 && session.ActiveExitOrderId > 0L
                || summary.IndexOf(sellId, StringComparison.OrdinalIgnoreCase) >= 0 && session.SellOrderId > 0L
                || summary.IndexOf(closeId, StringComparison.OrdinalIgnoreCase) >= 0 && session.TradeProofCloseOrderId > 0L;
        }

        private static bool HasManagedApexProofExposure(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            if (session.ActiveProofCount <= 0)
                return false;
            if (string.Equals(SafeText(session.ProofOwnerSymbol, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            string hydration = SafeText(session.ProofHydrationState, "NONE");
            string exit = SafeText(session.ExitLifecycleState, "NONE");
            bool knownProofLifecycle = string.Equals(hydration, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(hydration, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase);
            if (!knownProofLifecycle)
                return false;
            string summary = SafeText(session.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER");
            if (summary.IndexOf("ORPHAN", StringComparison.OrdinalIgnoreCase) >= 0
                || summary.IndexOf("QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            string positionRecon = SafeText(session.ExchangePositionReconciliationState, "NONE");
            string positionSummary = SafeText(session.ExchangeOpenPositionsSummary, "NONE");
            bool knownManagedPositionSummary = positionSummary.IndexOf("class=APEX_HISTORY", StringComparison.OrdinalIgnoreCase) >= 0
                || positionSummary.IndexOf("class=KNOWN_APEX_POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                || positionSummary.IndexOf("class=PROOF_OWNED_POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                || positionSummary.IndexOf("ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase) >= 0
                || positionSummary.IndexOf("REDUCE_ONLY_PENDING", StringComparison.OrdinalIgnoreCase) >= 0;
            if (session.ExchangeOpenPositionCount > 0
                && positionRecon.IndexOf("KNOWN_APEX_POSITION", StringComparison.OrdinalIgnoreCase) < 0
                && positionRecon.IndexOf("PENDING_EXIT", StringComparison.OrdinalIgnoreCase) < 0
                && !knownManagedPositionSummary)
                return false;
            return true;
        }

        private static bool IsManagedApexExposureSymbol(ExecutionSessionState session, string candidateSymbol)
        {
            string candidate = SafeText(candidateSymbol, "NONE").Trim().ToUpperInvariant();
            if (string.Equals(candidate, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return false;

            List<string> activeSymbolsList = new List<string>();

            if (session != null)
            {
                string activeSymbol = FirstNonNone(
                    session.ProofOwnerSymbol,
                    session.OwnerSymbol,
                    "NONE").Trim().ToUpperInvariant();
                if (!string.Equals(activeSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    string sym = ExtractTargetSymbol(activeSymbol);
                    if (!string.Equals(sym, "NONE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(sym, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                        && sym.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!activeSymbolsList.Contains(sym))
                        {
                            activeSymbolsList.Add(sym);
                        }
                    }
                }

                string activeEdges = SafeText(session.ActiveProofEdges, "NONE");
                if (!string.Equals(activeEdges, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    string[] parts = activeEdges.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < parts.Length; i++)
                    {
                        string sym = ExtractTargetSymbol(parts[i]);
                        if (!string.Equals(sym, "NONE", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(sym, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            && sym.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!activeSymbolsList.Contains(sym))
                            {
                                activeSymbolsList.Add(sym);
                            }
                        }
                    }
                }

                string slotText = SafeText(session.ParallelProofSlots, "NONE");
                if (!string.Equals(slotText, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    string[] tokens = slotText.Split(new char[] { '|', ':' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < tokens.Length; i++)
                    {
                        string sym = ExtractTargetSymbol(tokens[i]);
                        if (!string.Equals(sym, "NONE", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(sym, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            && sym.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!activeSymbolsList.Contains(sym))
                            {
                                activeSymbolsList.Add(sym);
                            }
                        }
                    }
                }
            }

            decimal correlationCutoff = 0.70m;
            if (LocalL2BookMirror.Instance != null)
            {
                correlationCutoff = LocalL2BookMirror.Instance.CorrelationGradientStart;
            }

            for (int i = 0; i < activeSymbolsList.Count; i++)
            {
                string activeSym = activeSymbolsList[i];
                if (string.Equals(activeSym, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (PortfolioCorrelationEngine.Instance != null)
                {
                    decimal corr = PortfolioCorrelationEngine.Instance.CalculateCorrelation(candidate, activeSym);
                    if (Math.Abs(corr) >= correlationCutoff)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static void ApplyAccountWideExchangePositionBlockerStatic(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string blocker = BuildAccountWideExactBlocker(session);
            string next = BuildAccountWideNextAction(blocker);
            session.SessionStatus = "BLOCKED_ON_ONE_EXACT_OWNER";
            session.ExactBlocker = blocker;
            session.ExactNextAction = next;
            session.ParallelProofCapacityRemaining = 0;
            session.ParallelProofBlocker = blocker;
            session.NextParallelEdge = "NONE";
            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.ActiveProofEdgeId = "NONE";
            session.ProofOwnerEdgeId = "NONE";
            session.ProofOwnerSymbol = "NONE";
            session.ProofOwnerSide = "NONE";
            session.ProofOwnerHorizon = "NONE";
            session.ProofOwnerOrderId = "NONE";
            session.ProofOwnerEntryOrderId = "NONE";
            session.OwnerSymbol = "EXCHANGE_ACCOUNT";
            session.LastOpenSymbol = "NONE";
            session.OpenOrderReconciliationState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
            session.ProofHydrationState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
            session.ExchangeReconciliationState = "EXCHANGE_POSITIONS_NOT_RECONCILED";
            session.ExchangePositionState = "EXCHANGE_POSITIONS_OPEN_NOT_RECONCILED";
            session.ExitLifecycleState = "NONE";
            session.ProofMonitorPositionSafety = "POSITION_SAFETY_UNKNOWN";
            session.OrphanOrderAction = "BLOCK_NO_BLIND_CLOSE_OR_CANCEL";
            session.EntryRootCause = blocker + "|EXCHANGE_POSITIONS_NOT_RECONCILED|ENTRY_QUALITY_NOT_PROVEN";
            session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            session.PermanentAutonomyBlocker = blocker;
            session.PermanentAutonomyNextAction = next;
            session.SurvivorProductReadbackBundle = ApplyAccountWideReadbackProjection(session, SafeText(session.SurvivorProductReadbackBundle, string.Empty), blocker, next);
        }


        private static string ApplyAccountWideReadbackProjection(ExecutionSessionState session, string readback, string blocker, string next)
        {
            string safeBlocker = SafeText(blocker, "EXCHANGE_POSITIONS_NOT_RECONCILED");
            string safeNext = SafeText(next, "RECONCILE_OPEN_EXCHANGE_POSITIONS");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, safeBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, safeBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, safeNext);
            readback = SetDelimitedValue(readback, ReadbackKeys.MainnetState, isMainnet ? "ARMED" : "LOCKED_NO_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, session.ExchangeOpenPositionCount > 0 ? "EXCHANGE_POSITIONS_OPEN" : "EXCHANGE_OPEN_ORDERS");
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, session.ExchangeOpenPositionCount > 0 ? "Exchange Position" : "Exchange Open Order");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, session.ExchangeOpenPositionCount > 0 ? "BLOCKED_EXCHANGE_POSITIONS" : "BLOCKED_EXCHANGE_OPEN_ORDERS");
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, safeBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionCount, session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary, SafeText(session.ExchangeOpenPositionsSummary, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, SafeText(session.ExchangePositionReconciliationState, "EXCHANGE_POSITIONS_NOT_RECONCILED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount, session.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderIds, SafeText(session.OpenOrderIds, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, SafeText(session.OpenOrderReconciliationState, "NO_OPEN_ORDER"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, SafeText(session.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, SafeText(session.ExchangeHistoryHydrationState, safeBlocker));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryLookbackUtc, SafeText(session.ExchangeHistoryLookbackUtc, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, SafeText(session.ExchangeHistoryBlocker, safeBlocker));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, SafeText(session.EntryRootCause, safeBlocker + "|ENTRY_QUALITY_NOT_PROVEN"));
            return readback;
        }


        private static bool TryCompleteFlatAccountRepairEvaluationDebt(ExecutionSessionState session)
        {
            if (session == null)
                return false;

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            bool accountRepairDebt = IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker)
                || IsAccountRepairLifecycleDebt(session.ExchangeHistoryHydrationState)
                || IsAccountRepairLifecycleDebt(session.ExchangePositionState)
                || IsAccountRepairLifecycleDebt(session.ExactBlocker)
                || IsAccountRepairLifecycleDebt(session.ParallelProofBlocker)
                || IsAccountRepairLifecycleDebt(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker));
            if (!accountRepairDebt)
                return false;

            bool accountFlat = session.ExchangeOpenPositionCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && session.ExchangePositionAmt == 0m
                && (string.Equals(SafeText(session.ExchangeOpenPositionsSummary, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExchangePositionReconciliationState, "NONE"), "NO_OPEN_EXCHANGE_POSITION", StringComparison.OrdinalIgnoreCase))
                && (string.Equals(SafeText(session.OpenOrderReconciliationState, "NONE"), "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExchangeAccountOpenOrderSummary, "NONE"), "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.OpenOrderIds, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase));
            if (!accountFlat)
                return false;

            bool terminalProof = string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofMonitorPositionSafety, "NONE"), "POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase);
            if (!terminalProof)
                return false;

            session.SessionStatus = "CLOSED";
            session.ExchangeOpenPositionCount = 0;
            session.ExchangeOpenPositionsSummary = "NONE";
            session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangePositionState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangeHistoryHydrationState = "ACCOUNT_REPAIR_EVALUATED_NO_OPEN_EXPOSURE";
            session.ExchangeHistoryBlocker = "NONE";
            session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
            session.ExchangeOpenOrderCount = 0;
            session.OpenOrderIds = "NONE";
            session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.ActiveProofEdgeId = "NONE";
            session.ProofOwnerEdgeId = "NONE";
            session.ProofOwnerSymbol = "NONE";
            session.ProofOwnerSide = "NONE";
            session.ProofOwnerHorizon = "NONE";
            session.ProofOwnerOrderId = "NONE";
            session.ProofOwnerEntryOrderId = "NONE";
            session.ProofOwnerPositionAmt = 0m;
            ApplyTerminalFlatPositionSideTruth(session);
            session.ProofOwnerStatus = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ExitLifecycleState = "PROOF_EVALUATED";
            session.ExitEligibilityState = "PROOF_EVALUATED";
            session.ProofLifecycleHealth = "PROOF_LIFECYCLE_EVALUATED";
            session.ProofHealthState = "PROOF_HEALTH_EVALUATED";
            session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_CLOSED_POSITION";
            session.ProofMonitorOwner = "NONE";
            session.ProofMonitorApiCode = "NONE";
            session.ProofMonitorErrorClass = "NONE";
            session.ProofMonitorApiMessage = "NONE";
            session.ProofMonitorRetryAfterUtc = "NONE";
            session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";
            session.ActiveExitOrderId = 0L;
            session.ActiveExitClientOrderId = "NONE";
            session.ActiveExitOrderStatus = "NONE";
            session.ExitRepairBlocker = "NONE";
            session.EntryRootCause = BuildEntryRootCause(session);
            if (!IsTerminalEntryFailureRootCause(session.EntryRootCause))
                session.EntryRootCause = "ENTRY_QUALITY_NOT_PROVEN";
            session.ProofVerdict = "PROOF_FAIL_ENTRY";
            if (session.EvaluatedProofCount <= 0)
                session.EvaluatedProofCount = 1;
            session.ProofScoreDelta = -0.1500m;
            session.ConfidenceDelta = -0.1000m;
            session.RiskDelta = 0.1500m;
            // Only trigger family cooldown for real exchange orders; dry proof evaluations (order_id=0) must not lock the family.
            if (session.TradeProofOpenOrderId > 0L || session.BuyOrderId > 0L || session.EntryOrderId > 0L)
            {
                session.FamilyStatus = "PROOF_FAIL_ENTRY_FAMILY_COOLDOWN";
                session.FamilyCapState = "FAILED_FAMILY_COOLDOWN_ACTIVE";
                session.NextFamilyAction = "RUN_CAPPED_PARALLEL_PROOF";
                session.AllocationChange = "REDUCE_SIZE_AND_ROTATE_FROM_FAILED_FAMILY";
            }
            string repairEvaluationResumeAction = IsBoardRowCanonicalTestnetEdge(FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge)))
                ? "RUN_CAPPED_PARALLEL_PROOF"
                : "RUN_FAST_MAKER_TESTNET_PILOT";
            if (IsAccountRepairLifecycleDebt(session.ExactBlocker))
            {
                session.ExactBlocker = "NONE";
                session.ExactNextAction = repairEvaluationResumeAction;
            }
            if (IsAccountRepairLifecycleDebt(session.ParallelProofBlocker))
                session.ParallelProofBlocker = "NONE";
            if (IsAccountRepairLifecycleDebt(session.PermanentAutonomyBlocker))
            {
                session.PermanentAutonomyBlocker = "NONE";
                session.PermanentAutonomyNextAction = repairEvaluationResumeAction;
                session.PermanentAutonomyRecoveryOwner = "NONE";
            }

            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, "NO_OPEN_EXCHANGE_POSITION");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionState, "NO_OPEN_EXCHANGE_POSITION");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, "ACCOUNT_REPAIR_EVALUATED_NO_OPEN_EXPOSURE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus, "PROOF_EVALUATED_NOT_ACTIVE");
            readback = SetDelimitedValue(readback, ReadbackKeys.PositionSideTruth, session.PositionSideTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.DirectionalLifecycle, session.DirectionalLifecycle);
            readback = SetDelimitedValue(readback, ReadbackKeys.CloseAction, session.CloseAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.CloseOrderSide, session.CloseOrderSide);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, "PROOF_EVALUATED_NOT_ACTIVE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, "PROOF_EVALUATED");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitRepairBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "PROOF_EVALUATED");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofVerdict, "PROOF_FAIL_ENTRY");
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofVerdict, "PROOF_FAIL_ENTRY");
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.RootCause, session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofRootCause, session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofScoreDelta, session.ProofScoreDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfidenceDelta, session.ConfidenceDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.RiskDelta, session.RiskDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.FamilyStatus, session.FamilyStatus);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofFamilyStatus, session.FamilyStatus);
            readback = SetDelimitedValue(readback, ReadbackKeys.AllocationChange, session.AllocationChange);
            readback = SetDelimitedValue(readback, ReadbackKeys.AccountRepairEvaluationState, "ACCOUNT_REPAIR_EVALUATED_NO_OPEN_EXPOSURE");
            string postEvaluationNextAction = IsBoardRowCanonicalTestnetEdge(FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge)))
                ? "RUN_CAPPED_PARALLEL_PROOF"
                : "RUN_FAST_MAKER_TESTNET_PILOT";
            if (IsAccountRepairLifecycleDebt(ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker)))
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
            if (IsAccountRepairLifecycleDebt(ExtractDelimitedValue(readback, ReadbackKeys.RawBlocker)))
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
            if (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction), "EVALUATE_REPAIRED_ACCOUNT_PROOF", StringComparison.OrdinalIgnoreCase))
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, postEvaluationNextAction);
            if (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TargetNextAction), "EVALUATE_REPAIRED_ACCOUNT_PROOF", StringComparison.OrdinalIgnoreCase))
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, postEvaluationNextAction);
            if (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker), "EXCHANGE_ACCOUNT_NOT_FLAT", StringComparison.OrdinalIgnoreCase))
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker, "NONE");
            if (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker), "EXCHANGE_ACCOUNT_NOT_FLAT", StringComparison.OrdinalIgnoreCase))
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, "NONE");
            if (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker), "EXCHANGE_ACCOUNT_NOT_FLAT", StringComparison.OrdinalIgnoreCase))
                readback = SetDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker, "NONE");
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
            return true;
        }

        private static void ApplyAccountLifecycleReconciliationBlocker(ExecutionSessionState session)
        {
            if (session == null)
                return;
            const string blocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
            if (session.ExchangeOpenPositionCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && session.ExchangePositionAmt == 0m
                && string.Equals(SafeText(session.ExchangeOpenPositionsSummary, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(SafeText(session.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER"), "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ProofMonitorPositionSafety, "NONE"), "POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase)))
            {
                session.ExchangeHistoryHydrationState = blocker;
                session.ExchangeHistoryBlocker = blocker;
                session.ExchangePositionState = blocker;
                session.ExactBlocker = blocker;
                session.ParallelProofBlocker = blocker;
                session.PermanentAutonomyBlocker = blocker;
                if (TryCompleteFlatAccountRepairEvaluationDebt(session))
                    return;
            }
            session.SessionStatus = "BLOCKED_ON_ONE_EXACT_OWNER";
            session.OwnerSymbol = "EXCHANGE_ACCOUNT";
            session.ExactBlocker = blocker;
            session.ExactNextAction = "EVALUATE_REPAIRED_ACCOUNT_PROOF";
            session.ParallelProofCapacityRemaining = 0;
            session.ParallelProofBlocker = blocker;
            session.NextParallelEdge = "NONE";
            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.ActiveProofEdgeId = "NONE";
            session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            session.PermanentAutonomyBlocker = blocker;
            session.PermanentAutonomyNextAction = "EVALUATE_REPAIRED_ACCOUNT_PROOF";
            session.PermanentAutonomyRecoveryOwner = blocker;
            session.PermanentAutonomySafetySummary = "ACCOUNT_REPAIR_FLAT_REQUIRES_PROOF_EVALUATION_BEFORE_NEW_ENTRY";
            session.ExchangeOpenPositionCount = 0;
            session.ExchangeOpenPositionsSummary = "NONE";
            session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangeHistoryHydrationState = blocker;
            session.ExchangeHistoryBlocker = blocker;
            session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, "ACCOUNT_REPAIR_RECONCILIATION");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveTarget, "ACCOUNT_REPAIR_RECONCILIATION");
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Account Repair Evaluation");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "EVALUATE_REPAIRED_ACCOUNT_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "BLOCKED_ACCOUNT_REPAIR_PROOF_EVALUATION");
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, "NO_OPEN_EXCHANGE_POSITION");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER");
            readback = SetDelimitedValue(readback, ReadbackKeys.CapitalGrowthCandidate, "ACCOUNT_REPAIR_RECONCILIATION");
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, blocker);
            session.EntryRootCause = blocker;
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
        }


        private static bool HasApexOrderEvidence(ExecutionSessionState session, string symbol, List<BinanceOrderResult> orders)
        {
            if (session != null)
            {
                if (string.Equals(SafeText(session.ProofOwnerSymbol, string.Empty), symbol, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (string.Equals(SafeText(session.OwnerSymbol, string.Empty), symbol, StringComparison.OrdinalIgnoreCase)
                    && (session.BuyOrderId > 0L || session.EntryOrderId > 0L || session.SellOrderId > 0L || session.ActiveExitOrderId > 0L))
                    return true;
            }

            if (orders == null)
                return false;
            for (int i = 0; i < orders.Count; i++)
            {
                BinanceOrderResult order = orders[i];
                if (order == null)
                    continue;
                string clientOrderId = SafeText(order.ClientOrderId, string.Empty);
                if (clientOrderId.IndexOf("apex-long-open-", StringComparison.OrdinalIgnoreCase) >= 0
                    || clientOrderId.IndexOf("apex-short-open-", StringComparison.OrdinalIgnoreCase) >= 0
                    || clientOrderId.IndexOf("apex-edge-long-", StringComparison.OrdinalIgnoreCase) >= 0
                    || clientOrderId.IndexOf("apex-edge-short-", StringComparison.OrdinalIgnoreCase) >= 0
                    || clientOrderId.IndexOf("apex-sec-long-open-", StringComparison.OrdinalIgnoreCase) >= 0
                    || clientOrderId.IndexOf("apex-sec-short-open-", StringComparison.OrdinalIgnoreCase) >= 0
                    // EdgeLibrary entry orders (FastLoopOrchestrator.MultiEdgePoolRuntime.cs) use "EL_ENTRY_" --
                    // this allowlist predates the EdgeLibrary cutover and never recognized it, so every
                    // EdgeLibrary-owned position was misclassified as ORPHAN_POSITION_OWNER_UNKNOWN (2026-07-18).
                    || clientOrderId.IndexOf("EL_ENTRY_", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        private static BinanceOrderResult FindLatestApexEntryOrderForOpenPosition(BinanceFuturesPosition position, List<BinanceOrderResult> orders, List<BinanceUserTradeResult> trades)
        {
            if (position == null || !position.HasOpenPosition || position.PositionAmt == 0m || orders == null || orders.Count == 0)
                return null;
            BinanceOrderResult latest = null;
            for (int i = 0; i < orders.Count; i++)
            {
                BinanceOrderResult order = orders[i];
                if (order == null || order.OrderId <= 0L)
                    continue;
                if (!IsApexOpenClientOrderId(order.ClientOrderId))
                    continue;
                // EL_ENTRY_ orders belong to EdgeLibrary -- excluding them here stops a filled EdgeLibrary
                // position from being classified as KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY purely
                // because an EL_ENTRY_ order happens to match its symbol/side/qty, which would let
                // TryApplyKnownApexOpenPositionContractStatic adopt EdgeLibrary's own position as the
                // legacy horizon session's own. Same bug class as the three order-adoption fixes above,
                // found 2026-07-19 -- this is the position-level sibling, closed before it could fire live.
                if (SafeText(order.ClientOrderId, string.Empty).IndexOf("EL_ENTRY_", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                if (!IsApexEntryEvidenceStatus(order))
                    continue;
                if (!DoesApexEntryOrderMatchOpenPosition(position, order, trades))
                    continue;
                if (latest == null || order.UpdateTimeMs >= latest.UpdateTimeMs)
                    latest = order;
            }
            return latest;
        }

        private static bool DoesApexEntryOrderMatchOpenPosition(BinanceFuturesPosition position, BinanceOrderResult order, List<BinanceUserTradeResult> trades)
        {
            if (position == null || order == null || !position.HasOpenPosition || position.PositionAmt == 0m)
                return false;
            string positionSymbol = SafeText(position.Symbol, string.Empty);
            string orderSymbol = SafeText(order.Symbol, positionSymbol);
            if (!string.IsNullOrWhiteSpace(positionSymbol)
                && !string.Equals(orderSymbol, positionSymbol, StringComparison.OrdinalIgnoreCase))
                return false;
            string expectedSide = position.PositionAmt > 0m ? "BUY" : "SELL";
            if (!string.Equals(SafeText(order.Side, string.Empty), expectedSide, StringComparison.OrdinalIgnoreCase))
                return false;
            decimal positionQty = Math.Abs(position.PositionAmt);
            decimal orderQty = ResolveApexEntryOrderEvidenceQty(order, trades);
            if (positionQty <= 0m || orderQty <= 0m)
                return false;
            bool qtyMatches = Math.Abs(positionQty - orderQty) <= BuildOpenPositionQtyTolerance(positionQty);
            if (!qtyMatches)
            {
                decimal signedNetAfterEntry = ResolveSignedNetPositionFromApexEntryOrder(order, trades);
                if (signedNetAfterEntry == 0m)
                    return false;
                if ((position.PositionAmt > 0m && signedNetAfterEntry <= 0m)
                    || (position.PositionAmt < 0m && signedNetAfterEntry >= 0m))
                    return false;
                if (Math.Abs(Math.Abs(signedNetAfterEntry) - positionQty) > BuildOpenPositionQtyTolerance(positionQty))
                    return false;
            }
            decimal orderPrice = ResolveApexEntryOrderEvidencePrice(order, trades);
            bool priceMatches = PricesApproximatelyEqual(position.EntryPrice, orderPrice);
            bool hasTradeEvidence = HasUserTradeForOrder(order, trades);
            return priceMatches || hasTradeEvidence;
        }

        private static decimal ResolveSignedNetPositionFromApexEntryOrder(BinanceOrderResult entryOrder, List<BinanceUserTradeResult> trades)
        {
            if (entryOrder == null || entryOrder.OrderId <= 0L || trades == null || trades.Count == 0)
                return 0m;

            long firstEntryTradeMs = 0L;
            for (int i = 0; i < trades.Count; i++)
            {
                BinanceUserTradeResult trade = trades[i];
                if (trade == null || trade.OrderId != entryOrder.OrderId || trade.Qty <= 0m)
                    continue;
                if (firstEntryTradeMs == 0L || trade.TimeMs < firstEntryTradeMs)
                    firstEntryTradeMs = trade.TimeMs;
            }
            if (firstEntryTradeMs <= 0L)
                firstEntryTradeMs = entryOrder.UpdateTimeMs > 0L ? entryOrder.UpdateTimeMs : entryOrder.TimeMs;
            if (firstEntryTradeMs <= 0L)
                return 0m;

            long startMs = firstEntryTradeMs - 1000L;
            decimal signed = 0m;
            for (int i = 0; i < trades.Count; i++)
            {
                BinanceUserTradeResult trade = trades[i];
                if (trade == null || trade.Qty <= 0m)
                    continue;
                if (trade.TimeMs > 0L && trade.TimeMs < startMs)
                    continue;
                signed += trade.Buyer ? trade.Qty : -trade.Qty;
            }
            return signed;
        }

        private static bool IsApexEntryEvidenceStatus(BinanceOrderResult order)
        {
            if (order == null)
                return false;
            if (IsFilledStatus(order.Status))
                return true;
            if (order.ExecutedQty <= 0m)
                return false;
            string status = SafeText(order.Status, string.Empty);
            return string.Equals(status, "CANCELED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "EXPIRED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "PARTIALLY_FILLED", StringComparison.OrdinalIgnoreCase);
        }

        private static decimal ResolveApexEntryOrderEvidenceQty(BinanceOrderResult order, List<BinanceUserTradeResult> trades)
        {
            if (order == null)
                return 0m;
            decimal qty = order.ExecutedQty > 0m ? order.ExecutedQty : order.OrigQty;
            if (qty > 0m)
                return qty;
            if (trades == null || trades.Count == 0 || order.OrderId <= 0L)
                return 0m;
            decimal total = 0m;
            for (int i = 0; i < trades.Count; i++)
            {
                BinanceUserTradeResult trade = trades[i];
                if (trade != null && trade.OrderId == order.OrderId)
                    total += trade.Qty;
            }
            return total;
        }

        private static decimal ResolveApexEntryOrderEvidencePrice(BinanceOrderResult order, List<BinanceUserTradeResult> trades)
        {
            if (order == null)
                return 0m;
            if (order.CummulativeQuoteQty > 0m && order.ExecutedQty > 0m)
                return order.CummulativeQuoteQty / order.ExecutedQty;
            if (order.Price > 0m)
                return order.Price;
            if (trades == null || trades.Count == 0 || order.OrderId <= 0L)
                return 0m;
            decimal quote = 0m;
            decimal qty = 0m;
            for (int i = 0; i < trades.Count; i++)
            {
                BinanceUserTradeResult trade = trades[i];
                if (trade == null || trade.OrderId != order.OrderId)
                    continue;
                qty += trade.Qty;
                if (trade.QuoteQty > 0m)
                    quote += trade.QuoteQty;
                else
                    quote += trade.Price * trade.Qty;
            }
            if (quote > 0m && qty > 0m)
                return quote / qty;
            return 0m;
        }

        private static bool HasUserTradeForOrder(BinanceOrderResult order, List<BinanceUserTradeResult> trades)
        {
            if (order == null || order.OrderId <= 0L || trades == null || trades.Count == 0)
                return false;
            for (int i = 0; i < trades.Count; i++)
            {
                BinanceUserTradeResult trade = trades[i];
                if (trade != null && trade.OrderId == order.OrderId)
                    return true;
            }
            return false;
        }

        private static decimal BuildOpenPositionQtyTolerance(decimal positionQty)
        {
            if (positionQty <= 0m)
                return 0m;
            if (positionQty >= 1m)
                return Math.Max(1m, positionQty * 0.002m);
            return Math.Max(0.00000001m, positionQty * 0.002m);
        }

        private static bool PricesApproximatelyEqual(decimal expected, decimal actual)
        {
            if (expected <= 0m || actual <= 0m)
                return false;
            decimal tolerance = Math.Max(0.00000001m, expected * 0.003m);
            return Math.Abs(expected - actual) <= tolerance;
        }

        private static bool HasLocalApexEntryFillEvidence(ExecutionSessionState session, BinanceFuturesPosition position)
        {
            if (session == null || position == null || !position.HasOpenPosition || position.PositionAmt == 0m)
                return false;
            bool hasApexClient = IsApexOpenClientOrderId(session.BuyClientOrderId)
                || IsApexOpenClientOrderId(session.EntryClientOrderId);
            if (!hasApexClient)
                return false;
            bool hasTrackedEntry = session.BuyOrderId > 0L
                || session.EntryOrderId > 0L
                || session.TradeProofOpenOrderId > 0L;
            if (!hasTrackedEntry)
                return false;
            bool filledEntry = string.Equals(SafeText(session.BuyStatus, "NONE"), "FILLED", StringComparison.OrdinalIgnoreCase)
                || session.BuyExecutedQty > 0m
                || session.ExchangeFilledQty > 0m
                || session.TradeProofFilledQuantity > 0m;
            if (!filledEntry)
                return false;
            decimal positionQty = Math.Abs(position.PositionAmt);
            decimal localQty = FirstNonZeroDecimal(
                session.BuyExecutedQty,
                FirstNonZeroDecimal(session.ExchangeFilledQty, session.TradeProofFilledQuantity));
            if (localQty <= 0m)
                return true;
            decimal tolerance = Math.Max(1m, positionQty * 0.002m);
            if (Math.Abs(positionQty - localQty) <= tolerance)
                return true;
            return localQty > positionQty && positionQty > 0m;
        }

        private string CancelKnownApexEntryOpenOrdersForAccountBlock(UnifiedExchangeClient client, List<BinanceOrderResult> openOrders)
        {
            if (client == null || openOrders == null || openOrders.Count == 0)
                return "NONE";
            var results = new List<string>();
            for (int i = 0; i < openOrders.Count; i++)
            {
                BinanceOrderResult order = openOrders[i];
                if (order == null || order.OrderId <= 0L)
                    continue;
                if (!IsApexOpenClientOrderId(order.ClientOrderId))
                    continue;
                string symbol = SafeText(order.Symbol, "UNKNOWN");
                if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    continue;
                BinanceOrderResult cancel = client.CancelOrder(symbol, order.OrderId);
                string status = cancel != null && cancel.Success ? "CANCELLED" : "CANCEL_FAILED";
                if (cancel != null && !string.IsNullOrWhiteSpace(cancel.Status))
                    status = cancel.Status;
                results.Add(symbol + ":" + order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + status);
            }
            return results.Count == 0 ? "NONE" : string.Join(",", results.ToArray());
        }


        private static List<BinanceOrderResult> BuildKnownApexOpenEntryOrders(List<BinanceOrderResult> openOrders)
        {
            var known = new List<BinanceOrderResult>();
            if (openOrders == null || openOrders.Count == 0)
                return known;
            for (int i = 0; i < openOrders.Count; i++)
            {
                BinanceOrderResult order = openOrders[i];
                if (order == null || order.OrderId <= 0L)
                    continue;
                if (!IsApexOpenClientOrderId(order.ClientOrderId))
                    continue;
                if (IsApexReduceOnlyExitClientOrderId(order.ClientOrderId))
                    continue;
                known.Add(order);
            }
            return known;
        }

        private static List<BinanceOrderResult> BuildKnownApexReduceOnlyExitOrders(List<BinanceOrderResult> openOrders)
        {
            var known = new List<BinanceOrderResult>();
            if (openOrders == null || openOrders.Count == 0)
                return known;
            for (int i = 0; i < openOrders.Count; i++)
            {
                BinanceOrderResult order = openOrders[i];
                if (order == null || order.OrderId <= 0L)
                    continue;
                if (!IsApexReduceOnlyExitClientOrderId(order.ClientOrderId))
                    continue;
                known.Add(order);
            }
            return known;
        }

        private static string BuildOpenEntryOrderEdgeId(BinanceOrderResult order, string fallbackHorizon)
        {
            if (order == null)
                return "NONE";
            string symbol = SafeText(order.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
            if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || symbol.Length == 0)
                return "NONE";
            string orderSide = SafeText(order.Side, "BUY").Trim().ToUpperInvariant();
            string side = string.Equals(orderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
            string horizon = FirstNonNone(fallbackHorizon, ExecutionParams.GetFallbackHorizonLabel());
            return symbol + "_" + side + "_" + horizon;
        }


        private static string BuildParallelProofEdgesFromOpenEntryOrders(List<BinanceOrderResult> knownOrders, string fallbackHorizon)
        {
            if (knownOrders == null || knownOrders.Count == 0)
                return "NONE";
            var edges = new List<string>();
            for (int i = 0; i < knownOrders.Count && i < ImmediateParallelMakerSlots; i++)
            {
                string edge = BuildOpenEntryOrderEdgeId(knownOrders[i], fallbackHorizon);
                if (!string.Equals(edge, "NONE", StringComparison.OrdinalIgnoreCase) && !edges.Contains(edge))
                    edges.Add(edge);
            }
            return edges.Count == 0 ? "NONE" : string.Join(",", edges.ToArray());
        }

        private static string BuildParallelProofSlotsFromOpenEntryOrders(List<BinanceOrderResult> knownOrders, string fallbackHorizon)
        {
            if (knownOrders == null || knownOrders.Count == 0)
                return "NONE";
            var slots = new List<string>();
            for (int i = 0; i < knownOrders.Count && i < ImmediateParallelMakerSlots; i++)
            {
                BinanceOrderResult order = knownOrders[i];
                if (order == null)
                    continue;
                string edge = BuildOpenEntryOrderEdgeId(order, fallbackHorizon);
                if (string.Equals(edge, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                string slot = "slot" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":" + edge
                    + ":ENTRY_PENDING"
                    + ":order=" + order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":client=" + SafeText(order.ClientOrderId, "NONE")
                    + ":status=" + SafeText(order.Status, "UNKNOWN")
                    + ":orig=" + order.OrigQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                    + ":filled=" + order.ExecutedQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture);
                slots.Add(slot);
            }
            return slots.Count == 0 ? "NONE" : string.Join("|", slots.ToArray());
        }

        private static bool TryAdoptKnownApexOpenEntryOrder(ExecutionSessionState session, List<BinanceOrderResult> openOrders, string openOrdersError)
        {
            if (session == null || !string.IsNullOrWhiteSpace(openOrdersError) || openOrders == null || openOrders.Count == 0)
                return false;

            // EL_ENTRY_ orders belong to EdgeLibrary, not this legacy horizon session -- exclude them so
            // this function (called every reconciliation cycle whenever there is no open position) never
            // wholesale-adopts EdgeLibrary's own pending entry as the legacy session's identity. Same bug
            // class as RestoreKnownApexPendingEntryOrderTruthFromSummary/TryAdoptKnownOwnReduceOnlyExitOrder
            // above, found 2026-07-19 -- this is the third and apparently dominant instance (confirmed live
            // via execution_session_state.json cycling BuyClientOrderId through different EL_ENTRY_ symbols
            // across successive reconciliation cycles after the first two fixes were already deployed).
            List<BinanceOrderResult> knownOrders = BuildKnownApexOpenEntryOrders(openOrders)
                .Where(o => o != null && SafeText(o.ClientOrderId, string.Empty).IndexOf("EL_ENTRY_", StringComparison.OrdinalIgnoreCase) < 0)
                .ToList();
            BinanceOrderResult order = knownOrders.Count > 0 ? knownOrders[0] : null;
            if (order == null)
                return false;

            string symbol = SafeText(order.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
            if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || symbol.Length == 0)
                return false;
            string orderSide = SafeText(order.Side, "BUY").Trim().ToUpperInvariant();
            string side = string.Equals(orderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            bool accountWidePositionAlreadyOpen = session.ExchangeOpenPositionCount > 0;
            string previousOpenPositionsSummary = SafeText(session.ExchangeOpenPositionsSummary, "NONE");
            string previousPositionReconciliation = SafeText(session.ExchangePositionReconciliationState, "NO_OPEN_EXCHANGE_POSITION");
            string previousPositionState = SafeText(session.ExchangePositionState, "NO_OPEN_EXCHANGE_POSITION");
            decimal previousPositionAmt = session.ExchangePositionAmt;
            decimal previousUnrealizedPnl = session.ExchangeUnrealizedPnl;
            string horizon = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon),
                ExtractDelimitedValue(readback, ReadbackKeys.BestStableHorizon),
                ExtractDelimitedValue(readback, ReadbackKeys.Horizon),
                ExecutionParams.GetFallbackHorizonLabel());
            string edgeId = symbol + "_" + side + "_" + horizon;
            int activeSlotCount = Math.Min(ImmediateParallelMakerSlots, knownOrders.Count);
            int remainingSlots = Math.Max(0, ImmediateParallelMakerSlots - activeSlotCount);
            string activeEdges = BuildParallelProofEdgesFromOpenEntryOrders(knownOrders, horizon);
            string parallelSlots = BuildParallelProofSlotsFromOpenEntryOrders(knownOrders, horizon);

            session.OwnerSymbol = symbol;
            ApplySideVocabulary(session, side);
            session.OpenOrderSide = orderSide;
            session.CloseOrderSide = string.Equals(orderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL";
            session.BuyOrderId = order.OrderId;
            session.EntryOrderId = order.OrderId;
            session.TradeProofOpenOrderId = order.OrderId;
            session.BuyClientOrderId = SafeText(order.ClientOrderId, session.BuyClientOrderId);
            session.BuyStatus = SafeText(order.Status, "NEW");
            session.BuyPlacedAtUtc = BuildUtcFromUnixMilliseconds(order.UpdateTimeMs);
            if (string.IsNullOrWhiteSpace(session.BuyPlacedAtUtc) || string.Equals(session.BuyPlacedAtUtc, "NONE", StringComparison.OrdinalIgnoreCase))
                session.BuyPlacedAtUtc = DateTime.UtcNow.ToString("O");
            session.EntryOrderType = FirstNonNone(order.Type, "LIMIT");
            session.EntryTimeInForce = FirstNonNone(order.TimeInForce, "GTX");
            ResetPendingEntryExecutionTruth(session, SafeText(order.Status, "NEW"), order.Price, order.OrigQty, order.ExecutedQty);
            session.SessionStatus = "ENTRY_PENDING";
            session.ActiveProofCount = activeSlotCount;
            session.ActiveProofEdgeId = edgeId;
            session.ActiveProofEdges = activeEdges;
            session.ParallelProofSlots = parallelSlots;
            session.ProofOwnerEdgeId = edgeId;
            session.ProofOwnerSymbol = symbol;
            session.ProofOwnerSide = side;
            session.ProofOwnerHorizon = horizon;
            session.ProofOwnerOrderId = order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            session.ProofOwnerEntryOrderId = order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            session.ProofOwnerStatus = string.Equals(SafeText(order.Status, "NEW"), "PARTIALLY_FILLED", StringComparison.OrdinalIgnoreCase)
                ? "ENTRY_ORDER_PARTIALLY_FILLED"
                : "ENTRY_ORDER_PENDING";
            if (accountWidePositionAlreadyOpen)
            {
                remainingSlots = 0;
            }
            session.ParallelProofCapacityRemaining = remainingSlots;
            session.ParallelProofBlocker = accountWidePositionAlreadyOpen ? "ACCOUNT_READBACK_HAS_OPEN_POSITION_AND_ENTRY_ORDER" : "NONE";
            session.NextParallelEdge = "NONE";
            session.ExactBlocker = accountWidePositionAlreadyOpen ? "ACCOUNT_READBACK_HAS_OPEN_POSITION_AND_ENTRY_ORDER" : "NONE";
            session.ExactNextAction = accountWidePositionAlreadyOpen ? "MONITOR_AND_VERIFY_DIRECT_BINANCE_READBACK" : (remainingSlots > 0 ? "RUN_TRUE_PARALLEL_MAKER_SLOT" : "MONITOR_ENTRY_ORDERS");
            session.PermanentAutonomyState = "PERMANENT_AUTONOMY_RUNNING";
            session.PermanentAutonomyBlocker = accountWidePositionAlreadyOpen ? "ACCOUNT_READBACK_HAS_OPEN_POSITION_AND_ENTRY_ORDER" : "NONE";
            session.PermanentAutonomyNextAction = session.ExactNextAction;
            session.PermanentAutonomyRecoveryOwner = "NONE";
            session.ProofHydrationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
            session.ExchangeReconciliationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
            if (accountWidePositionAlreadyOpen)
            {
                session.ExchangeOpenPositionsSummary = previousOpenPositionsSummary;
                session.ExchangePositionReconciliationState = previousPositionReconciliation;
                session.ExchangePositionState = previousPositionState;
                session.ExchangePositionAmt = previousPositionAmt;
                session.ExchangeUnrealizedPnl = previousUnrealizedPnl;
            }
            else
            {
                session.ExchangeOpenPositionCount = 0;
                session.ExchangeOpenPositionsSummary = "NONE";
                session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
                session.ExchangePositionState = "NO_OPEN_EXCHANGE_POSITION";
                session.ExchangePositionAmt = 0m;
                session.ExchangeUnrealizedPnl = 0m;
            }
            session.ProofOwnerPositionAmt = 0m;
            session.ExitLifecycleState = "ENTRY_ORDER_PENDING";
            session.ExitEligibilityState = "ENTRY_ORDER_PENDING";
            session.ProofLifecycleHealth = "PROOF_LIFECYCLE_ACTIVE";
            session.ProofHealthState = "PROOF_HEALTH_OK";
            session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ENTRY_ORDER";
            session.ProofMonitorPositionSafety = "ENTRY_ORDER_PENDING";
            session.ExchangeOpenOrderCount = openOrders.Count;
            session.OpenOrderIds = BuildOpenOrderIdList(openOrders);
            session.OpenOrderReconciliationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
            session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(openOrders, openOrdersError);
            session.ExchangeHistoryHydrationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
            session.ExchangeHistoryBlocker = "NONE";
            session.OrphanOrderAction = "NONE";
            session.EntryMakerResult = "MAKER_ORDER_ACCEPTED";
            RehydratePendingEntryOrderEvidence(session, order.Price);

            readback = SetDelimitedValue(readback, ReadbackKeys.Target, symbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveTarget, symbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.ExactNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, session.ExactNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, "ORDER_SUBMITTED");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, "ORDER_SUBMITTED");
            readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, session.EntryMakerResult);
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ClientOrderId, SafeText(order.ClientOrderId, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ApiStatus, SafeText(order.Status, "NEW"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "ORDER_OPEN");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, activeSlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, activeEdges);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofSlots, parallelSlots);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, side);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerOrderId, order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId, order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus, session.ProofOwnerStatus);
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, remainingSlots > 0 ? ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge) : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfiguredParallelSlots, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveParallelSlots, activeSlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LatentParallelCapacity, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, session.ParallelProofBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "ORDER_OPEN");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, "ENTRY_ORDER_PENDING");
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount, openOrders.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderIds, session.OpenOrderIds);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, session.ExchangeAccountOpenOrderSummary);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionCount, session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary, SafeText(session.ExchangeOpenPositionsSummary, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, SafeText(session.ExchangePositionReconciliationState, "NO_OPEN_EXCHANGE_POSITION"));
            readback = SetDelimitedValue(readback, ReadbackKeys.SignalPrice, session.SignalPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.FinalGatePrice, session.FinalGatePrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.RootCause, session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, "NONE");
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
            return true;
        }

        private static void ResetPendingEntryExecutionTruth(ExecutionSessionState session, string orderStatus, decimal orderPrice, decimal origQty, decimal executedQty)
        {
            if (session == null)
                return;
            string status = SafeText(orderStatus, "NEW");
            session.ExchangeOrderStatus = status;
            decimal pendingEntryPrice = ResolvePendingEntryOrderEvidencePrice(session, orderPrice);
            if (pendingEntryPrice > 0m)
            {
                session.EntryLimitPrice = pendingEntryPrice;
                session.TradeProofEntryFillPrice = pendingEntryPrice;
                session.SignalPrice = pendingEntryPrice;
                session.FinalGatePrice = pendingEntryPrice;
                session.EntryReferencePrice = pendingEntryPrice;
                if (session.ExchangeMarkPrice <= 0m || IsClearlyDifferentSymbolPrice(session.ExchangeMarkPrice, pendingEntryPrice))
                    session.ExchangeMarkPrice = pendingEntryPrice;
            }
            else
            {
                session.EntryLimitPrice = 0m;
                session.TradeProofEntryFillPrice = 0m;
                session.SignalPrice = 0m;
                session.FinalGatePrice = 0m;
                session.EntryReferencePrice = 0m;
                session.ExchangeMarkPrice = 0m;
            }

            session.BuyExecutedQty = executedQty > 0m ? executedQty : 0m;
            session.BuyAvgPrice = executedQty > 0m ? pendingEntryPrice : 0m;
            session.BuyQuoteQty = executedQty > 0m && pendingEntryPrice > 0m ? executedQty * pendingEntryPrice : 0m;
            session.TradeProofFilledQuantity = executedQty > 0m ? executedQty : 0m;
            session.ExchangeFilledQty = executedQty > 0m ? executedQty : 0m;
            session.ExchangeFillPrice = executedQty > 0m ? pendingEntryPrice : 0m;
            session.ExchangeCommission = 0m;
            session.ExchangePositionAmt = 0m;
            session.ExchangeEntryPrice = 0m;
            session.ExchangeUnrealizedPnl = 0m;
            session.RealizedPnlUsdt = 0m;
            session.RealizedPnlPct = 0m;
            session.RealizedVsExpected = 0m;
            session.CurrentUnrealizedNet = 0m;
            session.Mfe = 0m;
            session.Mae = 0m;
            session.HoldingSeconds = 0m;
            session.TradeProofCloseOrderId = 0L;
            session.SellOrderId = 0L;
            session.SellClientOrderId = "NONE";
            session.SellStatus = "NONE";
            session.SellExecutedQty = 0m;
            session.SellAvgPrice = 0m;
            session.SellQuoteQty = 0m;
            session.SellPlacedAtUtc = string.Empty;
            session.SellFilledAtUtc = string.Empty;
            session.CloseReason = "NONE";
            session.SessionClosedAtUtc = string.Empty;
            session.StaleExitOrderId = 0L;
            session.ActiveExitOrderId = 0L;
            session.ActiveExitOrderStatus = "NONE";
            session.ActiveExitClientOrderId = "NONE";
            session.SellOrderClassification = "NONE";
            session.ExitRepairBlocker = "NONE";
            session.ExitRepairLastAttemptUtc = "NONE";
            session.ProofVerdict = "PROOF_RUNNING";
            session.ProofScoreDelta = 0m;
            session.ConfidenceDelta = 0m;
            session.RiskDelta = 0m;
            session.FamilyStatus = "PROOF_RUNNING";
            session.NextFamilyAction = "WAIT_FOR_REAL_FILL";
            session.AllocationChange = "UNCHANGED_UNTIL_PROOF_VERDICT";
            session.TelegramOpenVerdict = "TELEGRAM_OPEN_WAITING_FOR_REAL_FILL";
            session.TelegramCloseVerdict = "NONE";
            session.PostClosePositionVerdict = "NONE";
            session.PostCloseOrderVerdict = "NONE";
            session.TradeProofFeeUsdt = 0m;
            session.TradeProofSpreadBps = 0m;
            session.TradeProofSlippageBps = 0m;
        }

        private static bool IsClearlyDifferentSymbolPrice(decimal candidate, decimal reference)
        {
            if (candidate <= 0m || reference <= 0m)
                return false;
            return candidate > reference * 20m || reference > candidate * 20m;
        }

        private static void RehydratePendingEntryOrderEvidence(ExecutionSessionState session, decimal orderPrice)
        {
            if (session == null)
                return;
            decimal entryPrice = ResolvePendingEntryOrderEvidencePrice(session, orderPrice);
            if (entryPrice > 0m)
            {
                if (session.EntryLimitPrice <= 0m)
                    session.EntryLimitPrice = entryPrice;
                if (session.TradeProofEntryFillPrice <= 0m)
                    session.TradeProofEntryFillPrice = entryPrice;
                if (session.SignalPrice <= 0m)
                    session.SignalPrice = entryPrice;
                if (session.FinalGatePrice <= 0m)
                    session.FinalGatePrice = entryPrice;
                if (session.EntryReferencePrice <= 0m)
                    session.EntryReferencePrice = entryPrice;
                if (session.ExchangeMarkPrice <= 0m || IsClearlyDifferentSymbolPrice(session.ExchangeMarkPrice, entryPrice))
                    session.ExchangeMarkPrice = entryPrice;
                if (session.ExpectedNetAtSubmit == 0m)
                    session.ExpectedNetAtSubmit = ResolvePendingEntryExpectedNet(session);
                if (string.IsNullOrWhiteSpace(session.FillQualityVerdict)
                    || string.Equals(session.FillQualityVerdict, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                    session.FillQualityVerdict = "ENTRY_OK_MAKER";
                session.EntryRootCause = "NONE";
            }
            else
            {
                if (string.Equals(SafeText(session.FillQualityVerdict, "NONE"), "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase))
                    session.FillQualityVerdict = "ENTRY_QUALITY_NOT_PROVEN";
                session.EntryRootCause = "ENTRY_QUALITY_NOT_PROVEN|MISSING_SIGNAL_OR_FINAL_GATE_PRICE";
            }
        }

        private static decimal ResolvePendingEntryOrderEvidencePrice(ExecutionSessionState session, decimal orderPrice)
        {
            if (session == null)
                return orderPrice;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            if (orderPrice > 0m)
                return orderPrice;
            if (session.EntryLimitPrice > 0m)
                return session.EntryLimitPrice;
            decimal readbackEntry = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EntryLimitPrice), 0m);
            if (readbackEntry > 0m)
                return readbackEntry;
            if (session.TradeProofEntryFillPrice > 0m)
                return session.TradeProofEntryFillPrice;
            if (session.EntryReferencePrice > 0m)
                return session.EntryReferencePrice;
            if (session.SignalPrice > 0m)
                return session.SignalPrice;
            if (session.FinalGatePrice > 0m)
                return session.FinalGatePrice;
            decimal readbackSignal = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SignalPrice), 0m);
            if (readbackSignal > 0m)
                return readbackSignal;
            decimal readbackFinalGate = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FinalGatePrice), 0m);
            if (readbackFinalGate > 0m)
                return readbackFinalGate;
            decimal bookBid = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.BookBidPrice), 0m);
            if (bookBid > 0m)
                return bookBid;
            return ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.BookAskPrice), 0m);
        }

        private static decimal ResolvePendingEntryExpectedNet(ExecutionSessionState session)
        {
            if (session == null)
                return 0m;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            return FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNetAtSubmit), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerExpectedNet), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), 0m),
                        FirstNonZeroDecimal(session.ExpectedFullyLoadedPnlUsdt, session.TradeProofExpectedFullyLoadedPnlUsdt))));
        }

        private static bool IsOrderListedOpen(BinanceOrderResult order, List<BinanceOrderResult> openOrders)
        {
            if (order == null || openOrders == null || openOrders.Count == 0)
                return false;
            for (int i = 0; i < openOrders.Count; i++)
            {
                BinanceOrderResult open = openOrders[i];
                if (open == null)
                    continue;
                if (open.OrderId > 0L && open.OrderId == order.OrderId)
                    return true;
                if (!string.IsNullOrWhiteSpace(open.ClientOrderId)
                    && string.Equals(open.ClientOrderId, order.ClientOrderId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string BuildAccountPositionSummary(List<AccountPositionEvidence> evidence)
        {
            if (evidence == null || evidence.Count == 0)
                return "NONE";
            var parts = new List<string>();
            for (int i = 0; i < evidence.Count; i++)
            {
                AccountPositionEvidence e = evidence[i];
                parts.Add(SafeText(e.Symbol, "UNKNOWN")
                    + ":" + SafeText(e.Side, "UNKNOWN")
                    + ":qty=" + e.PositionAmt.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture)
                    + ":orders=" + e.OpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":trades=" + e.TradeCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":income=" + e.IncomeCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":class=" + CompactAccountPositionClassification(e.Classification)
                    + ":repair=" + SafeText(e.RepairOrderId, "NONE")
                    + ":status=" + SafeText(e.RepairStatus, "NONE")
                    + ":rqty=" + e.RepairOrigQty.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture)
                    + "/" + e.RepairExecutedQty.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture)
                    + ":latest_open=" + SafeText(e.LatestApexOpenOrderId, "NONE")
                    + ":open_after_repair=" + (e.LatestApexOpenAfterRepair ? "true" : "false")
                    + ":blocker=" + BuildAccountPositionSummaryBlocker(e));
            }
            return string.Join(",", parts.ToArray());
        }

        private static string BuildAccountPositionSummaryBlocker(AccountPositionEvidence evidence)
        {
            if (evidence == null)
                return "EXCHANGE_POSITIONS_NOT_RECONCILED";
            string blocker = SafeText(evidence.Blocker, "EXCHANGE_POSITIONS_NOT_RECONCILED");
            string classification = SafeText(evidence.Classification, "UNKNOWN");
            long repairOrderId = ParseLong(SafeText(evidence.RepairOrderId, "0"), 0L);
            long latestOpenOrderId = ParseLong(SafeText(evidence.LatestApexOpenOrderId, "0"), 0L);
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(blocker, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                return blocker;
            if ((string.Equals(classification, "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(classification, "KNOWN_APEX_POSITION_REHYDRATED_FROM_PENDING_EXIT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(classification, "PROOF_OWNED_POSITION_REHYDRATED", StringComparison.OrdinalIgnoreCase))
                && (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)))
            {
                if (repairOrderId > 0L)
                    return "ACTIVE_PROOF_EXIT_ORDER_PENDING";
                if (latestOpenOrderId > 0L)
                    return "ACTIVE_PROOF_POSITION_OPEN";
                return "ACTIVE_PROOF_POSITION_OPEN";
            }
            return blocker;
        }


        private static void RunClosedProofEvaluationIfActive(ExecutionSessionState session, UnifiedExchangeClient client)
        {
            if (session == null || client == null)
                return;
            string status = SafeText(session.SessionStatus, "NONE");
            if (string.Equals(status, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase))
            {
                var proofEngine = new ProofEngineService();
                proofEngine.MonitorOpenProof(session, client);
            }
        }

        private static void ApplyAccountWideFlatPositionContract(ExecutionSessionState session, string previousOpenPositionsSummary)
        {
            if (session == null)
                return;

            bool hadLocalPosition = session.ExchangePositionAmt != 0m
                || string.Equals(SafeText(session.SessionStatus, "NONE"), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofOwnerEdgeId, "NONE"), "EXCHANGE_ACCOUNT_LONG", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ActiveProofEdgeId, "NONE"), "EXCHANGE_ACCOUNT_LONG", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofOwnerSymbol, "NONE"), "EXCHANGE", StringComparison.OrdinalIgnoreCase);

            session.ExchangePositionAmt = 0m;
            session.ExchangeUnrealizedPnl = 0m;
            session.ProofOwnerPositionAmt = 0m;

            if (!hadLocalPosition)
            {
                session.ActiveProofCount = 0;
                session.ActiveProofEdges = "NONE";
                session.ActiveProofEdgeId = "NONE";
                session.ParallelProofSlots = "NONE";
                session.ParallelProofCapacityRemaining = ImmediateParallelMakerSlots;
                session.ParallelProofBlocker = "NONE";
                return;
            }

            string symbol = ExtractFirstAccountPositionSummaryPart(previousOpenPositionsSummary, 0);
            string side = ExtractFirstAccountPositionSummaryPart(previousOpenPositionsSummary, 1);
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE", StringComparison.OrdinalIgnoreCase))
                symbol = FirstNonNone(ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "last_proof_symbol"), SafeText(session.LastOpenSymbol, "NONE"), SafeText(session.OwnerSymbol, "NONE"), "UNKNOWN");
            if (string.Equals(symbol, "EXCHANGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE_ACCOUNT", StringComparison.OrdinalIgnoreCase))
                symbol = "UNKNOWN";
            if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(side, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(side, "ACCOUNT", StringComparison.OrdinalIgnoreCase))
                side = FirstNonNone(session.ProofOwnerSide, session.FinalSideDecision, "LONG");
            if (string.Equals(side, "ACCOUNT", StringComparison.OrdinalIgnoreCase))
                side = "LONG";

            string horizon = FirstNonNone(session.ProofOwnerHorizon, ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "last_proof_horizon"), ExecutionParams.GetFallbackHorizonLabel());
            if (string.Equals(horizon, "LONG", StringComparison.OrdinalIgnoreCase)
                || string.Equals(horizon, "SHORT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(horizon, "ACCOUNT", StringComparison.OrdinalIgnoreCase))
                horizon = ExecutionParams.GetFallbackHorizonLabel();
            string edgeId = string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                ? FirstNonNone(ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "last_proof_edge"), "EXCHANGE_ACCOUNT_EVALUATED")
                : symbol + "_" + side + "_" + horizon;

            session.OwnerSymbol = symbol;
            session.LastOpenSymbol = symbol;
            session.ProofOwnerEdgeId = edgeId;
            session.ActiveProofEdgeId = edgeId;
            session.ActiveProofEdges = edgeId;
            session.ProofOwnerSymbol = symbol;
            session.ProofOwnerSide = side;
            session.ProofOwnerHorizon = horizon;
            if (session.EntryOrderId <= 0L)
                session.EntryOrderId = session.BuyOrderId > 0L ? session.BuyOrderId : session.TradeProofOpenOrderId;
            if (session.TradeProofOpenOrderId <= 0L && session.EntryOrderId > 0L)
                session.TradeProofOpenOrderId = session.EntryOrderId;
            if (string.IsNullOrWhiteSpace(session.ProofOwnerOrderId) || string.Equals(session.ProofOwnerOrderId, "NONE", StringComparison.OrdinalIgnoreCase))
                session.ProofOwnerOrderId = session.EntryOrderId > 0L ? session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NONE";

            session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";
            session.ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ExchangeReconciliationState = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ExitLifecycleState = "PROOF_EVALUATED";
            session.SessionStatus = "CLOSED";
            session.CloseReason = FirstNonNone(session.CloseReason, "EXCHANGE_POSITION_FLAT_CONFIRMED");
            ApplyTerminalEvaluatedProofContract(session);
        }

        private static bool IsTerminalFlatAccountProofEvaluation(ExecutionSessionState session)
        {
            if (session == null)
                return false;

            bool flatAccount = session.ExchangeOpenPositionCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && session.ExchangePositionAmt == 0m
                && (string.Equals(SafeText(session.ExchangeOpenPositionsSummary, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExchangePositionReconciliationState, "NONE"), "NO_OPEN_EXCHANGE_POSITION", StringComparison.OrdinalIgnoreCase))
                && (string.Equals(SafeText(session.OpenOrderReconciliationState, "NONE"), "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExchangeAccountOpenOrderSummary, "NONE"), "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.OpenOrderIds, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase));

            bool terminalEvaluation = string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofMonitorPositionSafety, "NONE"), "POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase);

            return flatAccount && terminalEvaluation;
        }

        private static bool HasFreshPilotExecutionReadback(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            bool terminalEvaluatedInactive = string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase);
            if (!terminalEvaluatedInactive && (session.BuyOrderId > 0L || session.TradeProofOpenOrderId > 0L))
                return true;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            if (string.IsNullOrWhiteSpace(readback))
                return false;
            string triggerState = ExtractDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState);
            if (!string.IsNullOrWhiteSpace(triggerState) && !string.Equals(triggerState, "NONE", StringComparison.OrdinalIgnoreCase))
                return true;
            string targetClass = ExtractDelimitedValue(readback, ReadbackKeys.TargetClass);
            string testnetState = ExtractDelimitedValue(readback, ReadbackKeys.TestnetState);
            string publicBlocker = ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker);
            string publicNext = ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction);
             return string.Equals(targetClass, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(testnetState, "FAST_MAKER_PILOT_READY", StringComparison.OrdinalIgnoreCase) || string.Equals(testnetState, "READY", StringComparison.OrdinalIgnoreCase))
                && string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(publicNext, "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractFirstAccountPositionSummaryPart(string summary, int index)
        {
            string safe = SafeText(summary, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string first = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(first))
                return "NONE";
            string[] parts = first.Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= index)
                return "NONE";
            return SafeText(parts[index], "NONE");
        }

        private static string ExtractAccountPositionSummaryToken(string summary, string token)
        {
            string safe = SafeText(summary, "NONE");
            string safeToken = SafeText(token, string.Empty);
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(safeToken))
                return "NONE";
            string first = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(first))
                return "NONE";
            string prefix = safeToken + "=";
            string[] parts = first.Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = SafeText(parts[i], string.Empty).Trim();
                if (part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return part.Substring(prefix.Length);
            }
            return "NONE";
        }

        private static long FirstPositiveLong(params long[] values)
        {
            if (values == null)
                return 0L;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] > 0L)
                    return values[i];
            }
            return 0L;
        }

        private static string CompactAccountPositionClassification(string classification)
        {
            string value = SafeText(classification, "ORPHAN_POSITION_OWNER_UNKNOWN");
            if (string.Equals(value, "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY", StringComparison.OrdinalIgnoreCase))
                return "APEX_HISTORY";
            if (string.Equals(value, "PROOF_OWNED_POSITION_REHYDRATED", StringComparison.OrdinalIgnoreCase))
                return "PROOF_OWNED";
            if (string.Equals(value, "ORPHAN_POSITION_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return "ORPHAN_UNKNOWN";
            if (string.Equals(value, "ACCOUNT_REDUCE_ONLY_EXIT_SUBMITTED", StringComparison.OrdinalIgnoreCase))
                return "REDUCE_ONLY_SUBMITTED";
            if (string.Equals(value, "ACCOUNT_REDUCE_ONLY_EXIT_RESUBMITTED_AFTER_PARTIAL_CLOSE", StringComparison.OrdinalIgnoreCase))
                return "REDUCE_ONLY_RESUBMITTED_REMAINDER";
            if (string.Equals(value, "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase))
                return "REDUCE_ONLY_PENDING";
            if (string.Equals(value, "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN", StringComparison.OrdinalIgnoreCase))
                return "REDUCE_ONLY_FILLED_RESCAN";
            if (string.Equals(value, "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_POSITION_STILL_OPEN", StringComparison.OrdinalIgnoreCase))
                return "REDUCE_ONLY_FILLED_POSITION_STILL_OPEN";
            if (string.Equals(value, "ACCOUNT_POSITION_REOPENED_AFTER_FILLED_REPAIR_UNSAFE", StringComparison.OrdinalIgnoreCase))
                return "REOPENED_AFTER_FILLED_REPAIR_UNSAFE";
            if (string.Equals(value, "ACCOUNT_REDUCE_ONLY_EXIT_REJECTED", StringComparison.OrdinalIgnoreCase))
                return "REDUCE_ONLY_REJECTED";
            if (string.Equals(value, "ACCOUNT_REDUCE_ONLY_EXIT_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase))
                return "REDUCE_ONLY_STALE_NOT_ACTIVE";
            if (string.Equals(value, "USER_TRADES_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                return "TRADES_QUERY_FAILED";
            if (string.Equals(value, "INCOME_HISTORY_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                return "INCOME_QUERY_FAILED";
            if (string.Equals(value, "POSITION_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                return "POSITION_QUERY_FAILED";
            return value.Replace(" ", "_");
        }

        private static string BuildAccountHistoryHydrationState(List<AccountPositionEvidence> evidence, string globalBlocker)
        {
            if (evidence == null || evidence.Count == 0)
                return "NO_OPEN_EXCHANGE_POSITION";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "USER_TRADES_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)))
                return "USER_TRADES_QUERY_FAILED";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "INCOME_HISTORY_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)))
                return "INCOME_HISTORY_QUERY_FAILED";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "ORPHAN_POSITION_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase)))
                return "ORPHAN_POSITION_OWNER_UNKNOWN";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)))
                return "ACCOUNT_REDUCE_ONLY_EXIT_PENDING";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "ACCOUNT_REDUCE_ONLY_EXIT_SUBMITTED", StringComparison.OrdinalIgnoreCase)))
                return "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "ACCOUNT_REDUCE_ONLY_EXIT_RESUBMITTED_AFTER_PARTIAL_CLOSE", StringComparison.OrdinalIgnoreCase)))
                return "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "ACCOUNT_REDUCE_ONLY_EXIT_REJECTED", StringComparison.OrdinalIgnoreCase)))
                return "API_REJECTED_CODED";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "ACCOUNT_REDUCE_ONLY_EXIT_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)))
                return "EXCHANGE_POSITION_REPAIR_ORDER_STALE_NOT_ACTIVE";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_POSITION_STILL_OPEN", StringComparison.OrdinalIgnoreCase)))
                return "ACCOUNT_REDUCE_ONLY_REPAIR_FILLED_BUT_POSITION_STILL_OPEN";
            if (evidence.Any(e => string.Equals(SafeText(e.Classification, string.Empty), "ACCOUNT_POSITION_REOPENED_AFTER_FILLED_REPAIR_UNSAFE", StringComparison.OrdinalIgnoreCase)))
                return "POSITION_SAFETY_UNKNOWN";
            if (evidence.All(e => string.Equals(SafeText(e.Classification, string.Empty), "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(e.Classification, string.Empty), "PROOF_OWNED_POSITION_REHYDRATED", StringComparison.OrdinalIgnoreCase)))
                return "KNOWN_APEX_POSITIONS_REHYDRATED_FROM_HISTORY";
            return FirstNonNone(globalBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED");
        }

        private static BinanceOrderResult FindAccountReduceOnlyRepairOrder(List<BinanceOrderResult> orders)
        {
            if (orders == null || orders.Count == 0)
                return null;
            BinanceOrderResult latest = null;
            for (int i = 0; i < orders.Count; i++)
            {
                BinanceOrderResult order = orders[i];
                if (order == null)
                    continue;
                string clientOrderId = SafeText(order.ClientOrderId, string.Empty);
                if (!IsApexReduceOnlyExitClientOrderId(clientOrderId))
                    continue;
                if (latest == null || order.UpdateTimeMs >= latest.UpdateTimeMs)
                    latest = order;
            }
            return latest;
        }


        private static bool IsApexEntryClientOrderId(string clientOrderId)
        {
            string safe = SafeText(clientOrderId, string.Empty);
            return safe.IndexOf("apex-long-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-short-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-edge-long-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-edge-short-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-sec-long-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-sec-short-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("chase_", StringComparison.OrdinalIgnoreCase) >= 0
                // EdgeLibrary entry orders use "EL_ENTRY_" -- added 2026-07-18, see IsApexOpenClientOrderId above.
                || safe.IndexOf("EL_ENTRY_", StringComparison.OrdinalIgnoreCase) >= 0;
        }


        private static void ResetReduceOnlyExitRepriceBudget(ExecutionSessionState session, string reason)
        {
            if (session == null)
                return;
            session.RepriceCount = 0;
            session.CancelReplaceCount = 0;
            session.RepriceBudgetVerdict = "EXIT_REPRICE_BUDGET_OK";
            session.RepriceReason = SafeText(reason, "NEW_REDUCE_ONLY_EXIT_BUDGET_RESET");
            if (session.ActiveExitOrderId > 0L)
                session.SurvivorProductReadbackBundle = SetDelimitedValue(
                    SafeText(session.SurvivorProductReadbackBundle, string.Empty),
                    "reduce_only_exit_budget_reset_order_id",
                    session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private static void ResetStaleReduceOnlyExitRepriceBudgetForAdoptedOrder(ExecutionSessionState session, BinanceOrderResult activeExitOrder)
        {
            if (session == null || activeExitOrder == null || activeExitOrder.OrderId <= 0L)
                return;
            long resetOrderId = ParseLong(ExtractDelimitedValue(
                SafeText(session.SurvivorProductReadbackBundle, string.Empty),
                "reduce_only_exit_budget_reset_order_id"), 0L);
            if (resetOrderId == activeExitOrder.OrderId)
                return;
            if (!IsApexReduceOnlyExitClientOrderId(SafeText(activeExitOrder.ClientOrderId, string.Empty)))
                return;
            bool exhausted = session.RepriceCount >= MaxReduceOnlyExitRepriceBudget
                || string.Equals(SafeText(session.RepriceBudgetVerdict, "NONE"), "EXIT_REPRICE_BUDGET_EXHAUSTED", StringComparison.OrdinalIgnoreCase);
            if (!exhausted)
                return;
            ResetReduceOnlyExitRepriceBudget(session, "ADOPTED_ACTIVE_REDUCE_ONLY_EXIT_BUDGET_RESET");
        }

        private static bool TryRepriceKnownOwnReduceOnlyExit(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            BinanceFuturesPosition position,
            BinanceOrderResult activeExitOrder,
            List<BinanceOrderResult> symbolOpenOrders,
            out BinanceOrderResult replacement)
        {
            replacement = null;
            if (!ShouldRepriceKnownOwnReduceOnlyExit(session, position, activeExitOrder, symbolOpenOrders))
                return false;

            string symbol = SafeText(position.Symbol, SafeText(activeExitOrder.Symbol, "UNKNOWN")).ToUpperInvariant();
            string closeSide = position.PositionAmt > 0m ? "SELL" : "BUY";
            decimal targetPrice;
            string targetPriceBlocker;
            bool isInvalidationExit = string.Equals(session.CloseReason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.CloseReason, "SECONDARY_INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase);
            if (isInvalidationExit)
            {
                BinanceBookTickerResult book = client.GetBookTicker(symbol);
                if (book == null || !book.Success || book.BidPrice <= 0m || book.AskPrice <= 0m || book.BidPrice >= book.AskPrice)
                {
                    string err = book == null ? "BOOK_TICKER_NULL" : SafeText(book.Error, "BOOK_TICKER_INVALID");
                    session.RepriceReason = "EXIT_REPRICE_BOOK_UNAVAILABLE:" + err;
                    session.RepriceBudgetVerdict = "EXIT_REPRICE_NOT_SPENT_BOOK_UNAVAILABLE";
                    return false;
                }
                targetPrice = string.Equals(closeSide, "SELL", StringComparison.OrdinalIgnoreCase) ? book.AskPrice : book.BidPrice;
            }
            else
            {
                if (!TryGetReduceOnlyMakerExitTargetPrice(client, symbol, closeSide, out targetPrice, out targetPriceBlocker))
                {
                    session.RepriceReason = "EXIT_REPRICE_BOOK_UNAVAILABLE:" + targetPriceBlocker;
                    session.RepriceBudgetVerdict = "EXIT_REPRICE_NOT_SPENT_BOOK_UNAVAILABLE";
                    return false;
                }
            }

            if (isInvalidationExit)
            {
                if (activeExitOrder.Price == targetPrice)
                {
                    session.RepriceReason = "EXIT_REPRICE_NOT_USEFUL_SAME_PRICE";
                    session.RepriceBudgetVerdict = "EXIT_REPRICE_NOT_SPENT_SAME_PRICE";
                    return false;
                }
            }
            else
            {
                if (!IsReduceOnlyExitRepricePriceImprovement(closeSide, activeExitOrder.Price, targetPrice))
                {
                    session.RepriceReason = "EXIT_REPRICE_NOT_USEFUL_AT_BEST_MAKER_PRICE";
                    session.RepriceBudgetVerdict = "EXIT_REPRICE_NOT_SPENT_NO_PRICE_IMPROVEMENT";
                    return false;
                }
                if (session.RepriceCount >= MaxReduceOnlyExitRepriceBudget)
                {
                    session.RepriceBudgetVerdict = "EXIT_REPRICE_BUDGET_EXHAUSTED";
                    session.RepriceReason = "EXIT_REPRICE_BLOCKED_BUDGET_EXHAUSTED_WITH_PRICE_IMPROVEMENT";
                    return false;
                }
            }

            BinanceOrderResult cancel = client.CancelOrder(symbol, activeExitOrder.OrderId);
            if (cancel == null || !cancel.Success)
            {
                session.ExitRepairBlocker = "EXIT_REPRICE_CANCEL_FAILED";
                session.RepriceReason = "EXIT_REPRICE_CANCEL_FAILED";
                return false;
            }

            BinanceFuturesPosition refreshed = client.GetFuturesPosition(symbol);
            if (refreshed == null || !refreshed.HasOpenPosition || refreshed.PositionAmt == 0m)
            {
                session.RepriceReason = "EXIT_REPRICE_CANCELLED_POSITION_FLAT";
                return false;
            }

            string openOrdersError;
            List<BinanceOrderResult> refreshedOpenOrders = client.GetOpenOrders(symbol, out openOrdersError);
            if (!string.IsNullOrWhiteSpace(openOrdersError))
            {
                session.ExitRepairBlocker = "OPEN_ORDERS_QUERY_FAILED";
                session.RepriceReason = "EXIT_REPRICE_OPEN_ORDERS_QUERY_FAILED";
                return false;
            }
            if (refreshedOpenOrders != null && refreshedOpenOrders.Count > 0)
            {
                session.ExitRepairBlocker = "ORPHAN_ORDER_OWNER_UNKNOWN";
                session.RepriceReason = "EXIT_REPRICE_BLOCKED_BY_REMAINING_OPEN_ORDER";
                return false;
            }
            if (!IsAccountPositionSafetyKnown(session, refreshed))
            {
                session.ExitRepairBlocker = "POSITION_SAFETY_UNKNOWN";
                session.RepriceReason = "EXIT_REPRICE_POSITION_SAFETY_UNKNOWN";
                return false;
            }

            string clientOrderId = BuildAccountReduceOnlyRepairClientOrderId(symbol);
            replacement = isInvalidationExit
                ? PlaceReduceOnlyLimitExitOrder(client, symbol, closeSide, Math.Abs(refreshed.PositionAmt), clientOrderId)
                : PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, Math.Abs(refreshed.PositionAmt), clientOrderId);
            session.CancelReplaceCount++;
            session.RepriceCount++;
            session.RepriceReason = "KNOWN_OWN_REDUCE_ONLY_EXIT_REPRICED";

            if (replacement == null || !replacement.Success)
            {
                session.ActiveExitOrderId = 0L;
                session.ActiveExitOrderStatus = "EXIT_ORDER_REJECTED_CODED";
                session.ExitRepairBlocker = "API_REJECTED_CODED";
                session.ExactBlocker = "API_REJECTED_CODED";
                session.ExactNextAction = "FIX_EXACT_BLOCKER";
                return true;
            }

            session.ActiveExitOrderId = replacement.OrderId;
            session.ActiveExitClientOrderId = SafeText(replacement.ClientOrderId, clientOrderId);
            session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(replacement.Status);
            session.SurvivorProductReadbackBundle = SetDelimitedValue(
                SafeText(session.SurvivorProductReadbackBundle, string.Empty),
                "reduce_only_exit_budget_reset_order_id",
                replacement.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            session.SellOrderId = replacement.OrderId;
            session.SellClientOrderId = SafeText(replacement.ClientOrderId, clientOrderId);
            session.SellStatus = session.ActiveExitOrderStatus;
            session.SellPlacedAtUtc = DateTime.UtcNow.ToString("O");
            session.SellExecutedQty = replacement.ExecutedQty;
            session.SellQuoteQty = replacement.CummulativeQuoteQty;
            session.ExitRepairBlocker = "NONE";
            session.ExitLifecycleState = IsFilledStatus(replacement.Status) ? "PROOF_READY_TO_EVALUATE" : "EXIT_ORDER_PENDING";
            session.ProofLifecycleHealth = IsFilledStatus(replacement.Status) ? "PROOF_LIFECYCLE_READY_TO_EVALUATE" : "PROOF_LIFECYCLE_EXIT_PENDING";
            session.ExactBlocker = IsFilledStatus(replacement.Status) ? "NONE" : "ACTIVE_PROOF_EXIT_ORDER_PENDING";
            session.ExactNextAction = IsFilledStatus(replacement.Status) ? "EVALUATE_PROOF" : "MONITOR_EXIT_ORDER";
            return true;
        }

        private static bool ShouldRepriceKnownOwnReduceOnlyExit(
            ExecutionSessionState session,
            BinanceFuturesPosition position,
            BinanceOrderResult activeExitOrder,
            List<BinanceOrderResult> symbolOpenOrders)
        {
            if (session == null || position == null || activeExitOrder == null || activeExitOrder.OrderId <= 0L)
                return false;
            if (!IsLiveExitOrderStatus(activeExitOrder.Status) || !IsOrderListedOpen(activeExitOrder, symbolOpenOrders))
                return false;
            if (!IsKnownOwnReduceOnlyExitOrder(position, activeExitOrder))
                return false;
            decimal remaining = activeExitOrder.OrigQty - activeExitOrder.ExecutedQty;
            if (remaining <= 0m)
                return false;
            long ageSec = BuildOrderAgeSeconds(activeExitOrder);
            if (ageSec < ExecutionParams.GetReduceOnlyExitRepriceAgeSec())
                return false;

            // GTX Touch Lock: Skip repricing if we are touching our target price and touched lock duration is not exceeded
            try
            {
                var mirror = LocalL2BookMirror.Instance;
                if (mirror.ExitTouchLockDurationSec > 0m)
                {
                    decimal bid = 0m;
                    decimal ask = 0m;
                    if (mirror.TryGetBook(activeExitOrder.Symbol, out bid, out ask) && bid > 0m && ask > 0m)
                    {
                        bool isTouching = false;
                        if (string.Equals(activeExitOrder.Side, "SELL", System.StringComparison.OrdinalIgnoreCase))
                        {
                            isTouching = ask <= activeExitOrder.Price;
                        }
                        else
                        {
                            isTouching = bid >= activeExitOrder.Price;
                        }

                        if (isTouching && ageSec < mirror.ExitTouchLockDurationSec)
                        {
                            session.RepriceReason = "EXIT_REPRICE_SKIPPED_TOUCH_LOCK";
                            return false;
                        }
                    }
                }
            }
            catch {}

            // FIFO Seniority Lock: Skip repricing if we are in the top 10% of the queue
            try
            {
                decimal estimatedInitialQueue = LocalL2BookMirror.Instance.GetRollingQueueDepth(activeExitOrder.Symbol, activeExitOrder.Price);
                if (estimatedInitialQueue <= 0m)
                {
                    estimatedInitialQueue = activeExitOrder.OrigQty * 10m;
                }
                decimal tradedVol = LocalL2BookMirror.Instance.GetTradedVolumeAtPrice(activeExitOrder.Symbol, activeExitOrder.Price, (int)ageSec);
                if (tradedVol >= 0.90m * estimatedInitialQueue)
                {
                    session.RepriceReason = "EXIT_REPRICE_SKIPPED_QUEUE_SENIORITY_HIGH";
                    return false;
                }
            }
            catch {}

            session.RepriceBudgetVerdict = "EXIT_REPRICE_BUDGET_OK";
            return true;
        }

        private static bool TryGetReduceOnlyMakerExitTargetPrice(UnifiedExchangeClient client, string symbol, string closeSide, out decimal targetPrice, out string blocker)
        {
            targetPrice = 0m;
            blocker = "NONE";
            if (client == null)
            {
                blocker = "TESTNET_CLIENT_NOT_READY";
                return false;
            }
            string safeSymbol = SafeText(symbol, "UNKNOWN").Trim().ToUpperInvariant();
            string safeSide = SafeText(closeSide, "NONE").Trim().ToUpperInvariant();
            BinanceBookTickerResult book = client.GetBookTicker(safeSymbol);
            if (book == null || !book.Success || book.BidPrice <= 0m || book.AskPrice <= 0m || book.BidPrice >= book.AskPrice)
            {
                blocker = book == null ? "BOOK_TICKER_NULL" : SafeText(book.Error, "BOOK_TICKER_INVALID");
                return false;
            }
            targetPrice = string.Equals(safeSide, "SELL", StringComparison.OrdinalIgnoreCase) ? book.AskPrice : book.BidPrice;
            if ((string.Equals(safeSide, "BUY", StringComparison.OrdinalIgnoreCase) && targetPrice >= book.AskPrice)
                || (string.Equals(safeSide, "SELL", StringComparison.OrdinalIgnoreCase) && targetPrice <= book.BidPrice))
            {
                blocker = "EXIT_MAKER_POST_ONLY_PRICE_WOULD_CROSS";
                targetPrice = 0m;
                return false;
            }
            return true;
        }

        private static bool IsReduceOnlyExitRepricePriceImprovement(string closeSide, decimal currentPrice, decimal targetPrice)
        {
            if (currentPrice <= 0m || targetPrice <= 0m)
                return false;
            string safeSide = SafeText(closeSide, "NONE").Trim().ToUpperInvariant();
            if (string.Equals(safeSide, "SELL", StringComparison.OrdinalIgnoreCase))
                return targetPrice < currentPrice;
            if (string.Equals(safeSide, "BUY", StringComparison.OrdinalIgnoreCase))
                return targetPrice > currentPrice;
            return false;
        }

        private static bool IsKnownOwnReduceOnlyExitOrder(BinanceFuturesPosition position, BinanceOrderResult order)
        {
            if (position == null || order == null)
                return false;
            string clientOrderId = SafeText(order.ClientOrderId, string.Empty);
            if (!IsApexReduceOnlyExitClientOrderId(clientOrderId))
                return false;
            if (!string.Equals(SafeText(order.Type, "LIMIT"), "LIMIT", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(SafeText(order.TimeInForce, "GTX"), "GTX", StringComparison.OrdinalIgnoreCase))
                return false;
            string expectedSide = position.PositionAmt > 0m ? "SELL" : "BUY";
            return string.Equals(SafeText(order.Side, "NONE"), expectedSide, StringComparison.OrdinalIgnoreCase);
        }


        private static bool IsApexReduceOnlyExitClientOrderId(string clientOrderId)
        {
            string safe = SafeText(clientOrderId, string.Empty);
            return safe.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-exit-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-sec-exit-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-acct-reduce-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxlx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxsx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxrlx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxrsx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apx2lx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apx2sx", StringComparison.OrdinalIgnoreCase) >= 0
                // EdgeLibrary reduce-only exit orders use "EL_EXIT_" (see
                // FastLoopOrchestrator.MultiEdgePoolRuntime.cs) -- added 2026-07-18 alongside the
                // "EL_ENTRY_" fix above so EdgeLibrary's own in-flight exits are recognized too.
                || safe.IndexOf("EL_EXIT_", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static long BuildOrderAgeSeconds(BinanceOrderResult order)
        {
            if (order == null)
                return 0L;
            long ms = order.UpdateTimeMs > 0L ? order.UpdateTimeMs : order.TimeMs;
            if (ms <= 0L)
                return 0L;
            try
            {
                DateTime orderUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms);
                return Math.Max(0L, (long)Math.Round((DateTime.UtcNow - orderUtc).TotalSeconds, MidpointRounding.AwayFromZero));
            }
            catch
            {
                return 0L;
            }
        }

        private static bool IsAccountPositionSafetyKnown(ExecutionSessionState session, BinanceFuturesPosition position)
        {
            if (session == null || position == null)
                return false;
            string symbol = SafeText(position.Symbol, "UNKNOWN");
            if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return false;
            if (position.PositionAmt == 0m || position.EntryPrice <= 0m || position.MarkPrice <= 0m)
                return false;
            if (!IsMainnetLockedForAccountRepair(session))
                return false;
            return true;
        }

        private static bool IsMainnetLockedForAccountRepair(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string mainnetState = ExtractDelimitedValue(readback, ReadbackKeys.MainnetState);
            string mainnetLocked = ExtractDelimitedValue(readback, ReadbackKeys.MainnetLocked);
            if (string.Equals(mainnetLocked, "false", StringComparison.OrdinalIgnoreCase))
                return false;
            return string.IsNullOrWhiteSpace(mainnetState)
                || string.Equals(mainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "LOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "FORBIDDEN", StringComparison.OrdinalIgnoreCase);
        }

        private bool TryPlaceKnownApexManagedExitIfDue(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (session == null || client == null)
                return false;
            if (session.ActiveExitOrderId > 0L)
                return false;
            if (!string.Equals(SafeText(session.SessionStatus, "NONE"), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!HasKnownApexOpenPositionContract(session))
                return false;

            string symbol = ResolveCanonicalExecutionOwnerSymbol(session, session.ProofOwnerSymbol);
            if (string.IsNullOrWhiteSpace(symbol))
                return false;

            BinanceFuturesPosition position = client.GetFuturesPosition(symbol);
            if (position == null || !position.HasOpenPosition || position.PositionAmt == 0m)
                return false;
            if (!IsAccountPositionSafetyKnown(session, position))
                return false;

            string openOrdersError;
            List<BinanceOrderResult> openOrders = client.GetOpenOrders(symbol, out openOrdersError);
            if (!string.IsNullOrWhiteSpace(openOrdersError))
            {
                session.ExactBlocker = "OPEN_ORDERS_QUERY_FAILED";
                session.ExactNextAction = "FIX_EXACT_BLOCKER";
                return false;
            }
            if (openOrders != null && openOrders.Count > 0)
                return false;

            DateTime buyFilled;
            if (!DateTime.TryParse(session.BuyFilledAtUtc, null,
                System.Globalization.DateTimeStyles.RoundtripKind, out buyFilled))
                buyFilled = DateTime.UtcNow;
            double heldSeconds = (DateTime.UtcNow - buyFilled.ToUniversalTime()).TotalSeconds;
            int effectiveHoldTimeSec = session.EntryRegimeFamilyFit < 0.65 ? ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon) / 2 : ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon);
            bool protectiveExit = heldSeconds < effectiveHoldTimeSec;
            if (protectiveExit)
            {
                return false;
            }
            session.BuyExecutedQty = session.BuyExecutedQty > 0m ? session.BuyExecutedQty : Math.Abs(position.PositionAmt);
            session.ExchangeFilledQty = session.ExchangeFilledQty > 0m ? session.ExchangeFilledQty : Math.Abs(position.PositionAmt);
            session.TradeProofFilledQuantity = session.TradeProofFilledQuantity > 0m ? session.TradeProofFilledQuantity : Math.Abs(position.PositionAmt);
            session.CloseOrderSide = position.PositionAmt > 0m ? "SELL" : "BUY";
            session.CloseAction = position.PositionAmt > 0m ? "SELL_TO_CLOSE" : "BUY_TO_COVER";
            session.DirectionalLifecycle = session.CloseAction;
            session.CloseReason = protectiveExit ? "PROTECTIVE_MAKER_EXIT_ARMED" : "HOLD_TIME_ELAPSED";
            session.ExitFamilySummary = (protectiveExit ? "MANAGED_KNOWN_APEX_POSITION:PROTECTIVE_EXIT_ARMED(hold=" : "MANAGED_KNOWN_APEX_POSITION:HTE_DUE(hold=")
                + ((int)heldSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "s,threshold="
                + effectiveHoldTimeSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "s)";
            session.WhyHte = protectiveExit ? "MANAGED_KNOWN_APEX_POSITION_PROTECTIVE_EXIT_ARMED" : "MANAGED_KNOWN_APEX_POSITION_EXIT_DUE";

            this.PlacePrimaryExitOrder(session, client, symbol, session.CloseReason, paths, routing, botProfile, telegramSend);
            return session.ActiveExitOrderId > 0L
                || string.Equals(session.SessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRejectedOrderStatus(string status)
        {
            string safe = SafeText(status, "NONE");
            return string.Equals(safe, "REJECTED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "CANCELED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPIRED", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildCanonicalActiveExitOrderStatus(string status)
        {
            if (IsLiveExitOrderStatus(status))
                return "EXIT_ORDER_PENDING";
            if (IsFilledStatus(status))
                return "EXIT_ORDER_FILLED";
            if (IsRejectedOrderStatus(status))
                return "EXIT_ORDER_REJECTED_CODED";
            return SafeText(status, "NONE");
        }


        private static string BuildAccountReduceOnlyRepairClientOrderId(string symbol)
        {
            string safeSymbol = SafeText(symbol, "UNKNOWN").ToLowerInvariant();
            safeSymbol = safeSymbol.Replace("usdt", string.Empty).Replace("-", string.Empty).Replace("_", string.Empty);
            var ascii = new System.Text.StringBuilder();
            for (int i = 0; i < safeSymbol.Length; i++)
            {
                char c = safeSymbol[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                    ascii.Append(c);
            }
            safeSymbol = ascii.ToString();
            if (safeSymbol.Length > 8)
                safeSymbol = safeSymbol.Substring(0, 8);
            if (string.IsNullOrWhiteSpace(safeSymbol))
                safeSymbol = "acct";
            string stamp = DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (stamp.Length > 12)
                stamp = stamp.Substring(stamp.Length - 12);
            return "apxar-" + safeSymbol + "-" + stamp;
        }

        private static BinanceOrderResult PlaceReduceOnlyMakerExitOrder(UnifiedExchangeClient client, string symbol, string closeSide, decimal qty, string clientOrderId)
        {
            if (client == null)
                return new BinanceOrderResult { Success = false, Error = "TESTNET_CLIENT_NOT_READY", ErrorClass = "TESTNET_CLIENT_NOT_READY" };
            string safeSymbol = SafeText(symbol, "UNKNOWN").Trim().ToUpperInvariant();
            string safeSide = SafeText(closeSide, "NONE").Trim().ToUpperInvariant();
            if (string.Equals(safeSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || safeSymbol.Length == 0)
                return new BinanceOrderResult { Success = false, Error = "EXIT_MAKER_SYMBOL_UNKNOWN", ErrorClass = "SYMBOL_NORMALIZATION_FAILURE" };
            if (qty <= 0m)
                return new BinanceOrderResult { Success = false, Error = "EXIT_MAKER_QTY_INVALID", ErrorClass = "EXCHANGE_REJECTION" };
            if (!string.Equals(safeSide, "SELL", StringComparison.OrdinalIgnoreCase) && !string.Equals(safeSide, "BUY", StringComparison.OrdinalIgnoreCase))
                return new BinanceOrderResult { Success = false, Error = "EXIT_MAKER_SIDE_INVALID", ErrorClass = "EXCHANGE_REJECTION" };

            string openOrdersError;
            List<BinanceOrderResult> openOrders = client.GetOpenOrders(safeSymbol, out openOrdersError);
            if (openOrders != null)
            {
                foreach (BinanceOrderResult order in openOrders)
                {
                    if (order != null)
                    {
                        string coid = order.ClientOrderId;
                        if (coid != null && (coid.StartsWith("apxar-", StringComparison.OrdinalIgnoreCase) || IsApexReduceOnlyExitClientOrderId(coid)))
                        {
                            return new BinanceOrderResult
                            {
                                Success = false,
                                Error = "DUPLICATE_EXIT_ORDER_BLOCKED",
                                ErrorClass = "DUPLICATE_EXIT_ORDER_BLOCKED"
                            };
                        }
                    }
                }
            }

            BinanceBookTickerResult book = client.GetBookTicker(safeSymbol);
            if (book == null || !book.Success || book.BidPrice <= 0m || book.AskPrice <= 0m || book.BidPrice >= book.AskPrice)
            {
                string err = book == null ? "BOOK_TICKER_NULL" : SafeText(book.Error, "BOOK_TICKER_INVALID");
                return new BinanceOrderResult { Success = false, Error = "EXIT_MAKER_PRICE_UNAVAILABLE:" + err, ErrorClass = "EXCHANGE_REJECTION" };
            }

            decimal price = string.Equals(safeSide, "SELL", StringComparison.OrdinalIgnoreCase) ? book.AskPrice : book.BidPrice;
            if ((string.Equals(safeSide, "BUY", StringComparison.OrdinalIgnoreCase) && price >= book.AskPrice)
                || (string.Equals(safeSide, "SELL", StringComparison.OrdinalIgnoreCase) && price <= book.BidPrice))
                return new BinanceOrderResult { Success = false, Error = "EXIT_MAKER_POST_ONLY_PRICE_WOULD_CROSS", ErrorClass = "EXCHANGE_REJECTION" };

            BinanceOrderResult result = client.PlaceLimitMakerOrder(safeSymbol, safeSide, qty, price, clientOrderId, true);
            if (result != null && result.Success)
            {
                result.Type = "LIMIT";
                result.TimeInForce = "GTX";
                if (result.Price <= 0m)
                    result.Price = price;
            }
            return result;
        }

        private static BinanceOrderResult PlaceReduceOnlyLimitExitOrder(UnifiedExchangeClient client, string symbol, string closeSide, decimal qty, string clientOrderId)
        {
            return PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, qty, clientOrderId);
        }

        private static BinanceOrderResult PlaceReduceOnlyExitOrderAccordingToReason(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            string symbol,
            string closeSide,
            decimal qty,
            string clientOrderId)
        {
            bool isInvalidationExit = string.Equals(session.CloseReason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.CloseReason, "SECONDARY_INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase);
            if (isInvalidationExit)
            {
                return PlaceReduceOnlyLimitExitOrder(client, symbol, closeSide, qty, clientOrderId);
            }
            else
            {
                return PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, qty, clientOrderId);
            }
        }


        private static string BuildAccountOpenOrderExactBlocker(List<BinanceOrderResult> orders, string error)
        {
            if (!string.IsNullOrWhiteSpace(error))
                return "OPEN_ORDERS_QUERY_FAILED";
            if (orders == null || orders.Count == 0)
                return "NONE";
            for (int i = 0; i < orders.Count; i++)
            {
                BinanceOrderResult order = orders[i];
                if (order == null)
                    continue;
                if (!IsApexOpenClientOrderId(order.ClientOrderId))
                    return "ORPHAN_ORDER_OWNER_UNKNOWN";
            }
            return "TESTNET_OPEN_ORDER_EXISTS";
        }

        private static string BuildAccountOpenOrderReconciliationState(List<BinanceOrderResult> orders, string error)
        {
            if (!string.IsNullOrWhiteSpace(error))
                return "OPEN_ORDERS_QUERY_FAILED";
            if (orders == null || orders.Count == 0)
                return "NO_OPEN_ORDER";
            for (int i = 0; i < orders.Count; i++)
            {
                BinanceOrderResult order = orders[i];
                if (order == null)
                    continue;
                if (!IsApexOpenClientOrderId(order.ClientOrderId))
                    return "ORPHAN_ORDER_OWNER_UNKNOWN";
            }
            return "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
        }

        private void ApplyAccountWideExchangeOpenOrderBlocker(ExecutionSessionState session)
        {
            if (session == null || session.ExchangeOpenOrderCount <= 0 && string.Equals(SafeText(session.OpenOrderReconciliationState, "NONE"), "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase))
                return;

            string accountBlocker = BuildAccountWideExactBlocker(session);
            string accountNext = BuildAccountWideNextAction(accountBlocker);
            session.SessionStatus = "BLOCKED_ON_ONE_EXACT_OWNER";
            session.ExactBlocker = accountBlocker;
            session.ExactNextAction = accountNext;
            session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            session.PermanentAutonomyBlocker = accountBlocker;
            session.PermanentAutonomyNextAction = accountNext;
            session.PermanentAutonomyRecoveryOwner = accountBlocker;
            session.PermanentAutonomySafetySummary = "ACCOUNT_WIDE_OPEN_ORDERS_BLOCK_NEW_PROOFS";
            session.ExchangePositionState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangeOpenPositionCount = 0;
            session.ExchangeOpenPositionsSummary = "NONE";
            session.ParallelProofCapacityRemaining = 0;
            session.ParallelProofBlocker = accountBlocker;
            session.NextParallelEdge = "NONE";
            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.ActiveProofEdgeId = "NONE";
            session.ProofOwnerEdgeId = "NONE";
            session.ProofOwnerSymbol = "NONE";
            session.ProofOwnerSide = "NONE";
            session.ProofOwnerHorizon = "NONE";
            session.ProofHydrationState = "EXCHANGE_OPEN_ORDER_RECONCILIATION_REQUIRED";
            session.ExchangeReconciliationState = "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED";
            session.ExitLifecycleState = "NONE";
            session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";
            if (string.Equals(SafeText(session.OpenOrderReconciliationState, "NONE"), "ORPHAN_ORDER_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.OrphanOrderAction = "BLOCK_NEW_ORDER_UNTIL_OWNER_RECONCILED";
            else if (string.Equals(SafeText(session.OpenOrderReconciliationState, "NONE"), "OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                session.OrphanOrderAction = "RETRY_ACCOUNT_WIDE_OPEN_ORDER_SCAN";
            else if (string.IsNullOrWhiteSpace(session.OrphanOrderAction) || string.Equals(session.OrphanOrderAction, "NONE", StringComparison.OrdinalIgnoreCase))
                session.OrphanOrderAction = "RECONCILE_OPEN_EXCHANGE_ORDERS";
            if (string.IsNullOrWhiteSpace(session.EntryRootCause) || string.Equals(session.EntryRootCause, "NONE", StringComparison.OrdinalIgnoreCase))
                session.EntryRootCause = accountBlocker + "|EXCHANGE_OPEN_ORDERS_NOT_RECONCILED|ENTRY_QUALITY_NOT_PROVEN";

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, accountBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, accountBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, accountNext);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyState, session.PermanentAutonomyState);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, session.PermanentAutonomyBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, session.PermanentAutonomyNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyRecoveryOwner, session.PermanentAutonomyRecoveryOwner);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomySafetySummary, session.PermanentAutonomySafetySummary);
            readback = SetDelimitedValue(readback, ReadbackKeys.MainnetState, isMainnet ? "ARMED" : "LOCKED_NO_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, "EXCHANGE_OPEN_ORDERS");
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Exchange Open Order");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "BLOCKED_EXCHANGE_OPEN_ORDERS");
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, accountBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, SafeText(session.OpenOrderReconciliationState, "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, session.ProofHydrationState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionState, session.ExchangePositionState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount, session.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderIds, SafeText(session.OpenOrderIds, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, SafeText(session.ExchangeAccountOpenOrderSummary, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, SafeText(session.ExchangeHistoryHydrationState, "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryLookbackUtc, SafeText(session.ExchangeHistoryLookbackUtc, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, SafeText(session.ExchangeHistoryBlocker, accountBlocker));
            readback = SetDelimitedValue(readback, ReadbackKeys.OrphanOrderAction, SafeText(session.OrphanOrderAction, "RECONCILE_OPEN_EXCHANGE_ORDERS"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, SafeText(session.EntryRootCause, accountBlocker + "|EXCHANGE_OPEN_ORDERS_NOT_RECONCILED|ENTRY_QUALITY_NOT_PROVEN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, accountBlocker);
            session.SurvivorProductReadbackBundle = readback;
        }

        private void ApplyAccountWideExchangePositionBlocker(ExecutionSessionState session)
        {
            if (session == null || session.ExchangeOpenPositionCount <= 0)
                return;

            string accountBlocker = BuildAccountWideExactBlocker(session);
            string accountNext = BuildAccountWideNextAction(accountBlocker);
            session.SessionStatus = "BLOCKED_ON_ONE_EXACT_OWNER";
            session.ExactBlocker = accountBlocker;
            session.ExactNextAction = accountNext;
            session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            session.PermanentAutonomyBlocker = accountBlocker;
            session.PermanentAutonomyNextAction = accountNext;
            session.PermanentAutonomyRecoveryOwner = accountBlocker;
            session.PermanentAutonomySafetySummary = "ACCOUNT_WIDE_OPEN_POSITIONS_BLOCK_NEW_PROOFS";
            session.ParallelProofCapacityRemaining = 0;
            session.ParallelProofBlocker = accountBlocker;
            session.NextParallelEdge = "NONE";
            session.OpenOrderReconciliationState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
            session.ProofHydrationState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
            session.ExchangePositionState = "EXCHANGE_POSITIONS_OPEN_NOT_RECONCILED";
            session.ProofMonitorPositionSafety = "POSITION_SAFETY_UNKNOWN";
            session.OrphanOrderAction = "BLOCK_NO_BLIND_CLOSE_OR_CANCEL";
            DemoteAccountWideHistoricalProofCompatibility(session, accountBlocker);
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, accountBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, accountBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, accountNext);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyState, session.PermanentAutonomyState);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, session.PermanentAutonomyBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, session.PermanentAutonomyNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyRecoveryOwner, session.PermanentAutonomyRecoveryOwner);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomySafetySummary, session.PermanentAutonomySafetySummary);
            readback = SetDelimitedValue(readback, ReadbackKeys.MainnetState, isMainnet ? "ARMED" : "LOCKED_NO_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, accountBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionState, "EXCHANGE_POSITIONS_OPEN_NOT_RECONCILED");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionCount, session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary, SafeText(session.ExchangeOpenPositionsSummary, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, SafeText(session.ExchangePositionReconciliationState, "EXCHANGE_POSITIONS_NOT_RECONCILED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, SafeText(session.ExchangeHistoryHydrationState, "ORPHAN_POSITION_OWNER_UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryLookbackUtc, SafeText(session.ExchangeHistoryLookbackUtc, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, SafeText(session.ExchangeHistoryBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, SafeText(session.ExchangeAccountOpenOrderSummary, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, SafeText(session.EntryRootCause, "API_REJECTED_CODED|EXCHANGE_POSITIONS_NOT_RECONCILED|ENTRY_QUALITY_NOT_PROVEN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, accountBlocker);
            session.SurvivorProductReadbackBundle = readback;
        }

        private static void DemoteAccountWideHistoricalProofCompatibility(ExecutionSessionState session, string accountBlocker)
        {
            if (session == null)
                return;
            string blocker = SafeText(accountBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED");
            session.TradeProofOpenOrderId = 0L;
            session.TradeProofCloseOrderId = 0L;
            session.ProofMonitorState = "NONE";
            session.ProofMonitorOwner = "NONE";
            session.ProofMonitorApiCode = "NONE";
            session.ProofMonitorErrorClass = "NONE";
            session.ProofMonitorApiMessage = "NONE";
            session.ProofMonitorRetryAfterUtc = "NONE";
            session.ProofMonitorQueryHealth = "NONE";
            session.ProofLifecycleHealth = "NONE";
            session.ProofHealthState = "NONE";
            session.ExitRepairBlocker = "NONE";
            session.ExchangeQueryError = "NONE";
            if (string.IsNullOrWhiteSpace(session.EntryRootCause) || string.Equals(session.EntryRootCause, "NONE", StringComparison.OrdinalIgnoreCase))
                session.EntryRootCause = blocker + "|EXCHANGE_POSITIONS_NOT_RECONCILED|ENTRY_QUALITY_NOT_PROVEN";
            session.TradeProofBundle = "historical_compatibility=DEMOTED_BY_ACCOUNT_WIDE_EXCHANGE_POSITIONS"
                + "|active_proof=false"
                + "|blocker=" + blocker
                + "|exchange_open_position_count=" + session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }


        private static void RestoreKnownApexPendingExitPositionTruth(ExecutionSessionState session)
        {
            if (session == null)
                return;
            if (session.ExchangeOpenPositionCount <= 0 || session.ActiveExitOrderId <= 0L)
                return;
            if (!string.Equals(SafeText(session.ActiveExitOrderStatus, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase))
                return;

            string summary = SafeText(session.ExchangeOpenPositionsSummary, "NONE");
            string blocker = SafeText(session.ExchangeHistoryBlocker, SafeText(session.ExactBlocker, "NONE"));
            bool knownPendingExit = summary.IndexOf(":class=REDUCE_ONLY_PENDING", StringComparison.OrdinalIgnoreCase) >= 0
                || summary.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(SafeText(session.ExchangeHistoryHydrationState, "NONE"), "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase);
            if (!knownPendingExit)
                return;

            // Prefer the session's OWN already-known symbol over blindly parsing the first entry of the
            // account-wide position summary: the account can legitimately hold more than one open position
            // now that EdgeLibrary shares it (e.g. legacy horizon's own exit-pending position plus an
            // unrelated EdgeLibrary position), and ExtractFirstAccountPositionSummaryPart(summary, 0) has
            // no ownership concept -- it just takes whichever position happens to be listed first. Since
            // this function only runs when session.ActiveExitOrderId is already known (set upstream by
            // TryAdoptKnownOwnReduceOnlyExitOrder, which requires a genuine symbol/side match before ever
            // setting it), session.ProofOwnerSymbol/OwnerSymbol is the authoritative source here; the
            // summary parse is only a fallback for the case where neither is set yet. Found 2026-07-19
            // alongside the four order/position-adoption fixes above -- narrower blast radius (requires two
            // simultaneous real positions with the wrong one listed first) but same root risk.
            string symbol = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, session.LastOpenSymbol, "UNKNOWN").Trim().ToUpperInvariant();
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE_ACCOUNT", StringComparison.OrdinalIgnoreCase))
                symbol = ExtractFirstAccountPositionSummaryPart(summary, 0).Trim().ToUpperInvariant();
            if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE_ACCOUNT", StringComparison.OrdinalIgnoreCase))
                return;

            string side = ExtractFirstAccountPositionSummaryPart(summary, 1).Trim().ToUpperInvariant();
            if (!string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                side = "LONG";
            string horizon = FirstNonNone(session.ProofOwnerHorizon, ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "current_horizon"), ExecutionParams.GetFallbackHorizonLabel());
            string edgeId = symbol + "_" + side + "_" + horizon;

            ApplySideVocabulary(session, side);
            session.OwnerSymbol = symbol;
            session.LastOpenSymbol = symbol;
            session.SessionStatus = "POSITION_ACTIVE";
            session.ActiveProofCount = 1;
            session.ActiveProofEdgeId = edgeId;
            session.ActiveProofEdges = edgeId;
            session.ProofOwnerEdgeId = edgeId;
            session.ProofOwnerSymbol = symbol;
            session.ProofOwnerSide = side;
            session.ProofOwnerHorizon = horizon;
            session.ProofOwnerStatus = "EXIT_ORDER_PENDING";
            session.ProofHydrationState = "PROOF_RUNNING_WITH_REAL_FILL";
            session.ExitLifecycleState = "EXIT_ORDER_PENDING";
            session.ExitEligibilityState = "EXIT_ORDER_PENDING";
            session.SellOrderClassification = "EXIT_ORDER_PENDING";
            session.ProofLifecycleHealth = "PROOF_LIFECYCLE_ACTIVE";
            session.ProofHealthState = "PROOF_HEALTH_OK";
            session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ACTIVE";
            session.ProofMonitorOwner = "NONE";
            session.ProofMonitorApiCode = "NONE";
            session.ProofMonitorErrorClass = "NONE";
            session.ProofMonitorApiMessage = "NONE";
            session.ProofMonitorRetryAfterUtc = "NONE";
            session.ProofMonitorPositionSafety = "POSITION_SAFETY_KNOWN";
            session.ExchangePositionState = "ACCOUNT_REDUCE_ONLY_EXIT_PENDING";
            session.ExchangeReconciliationState = "KNOWN_APEX_POSITION_REHYDRATED_FROM_PENDING_EXIT";
            session.ExchangePositionReconciliationState = "KNOWN_APEX_POSITION_REHYDRATED_FROM_PENDING_EXIT";
            session.ExchangeHistoryHydrationState = "ACCOUNT_REDUCE_ONLY_EXIT_PENDING";
            session.ExchangeHistoryBlocker = "EXCHANGE_POSITION_REPAIR_ORDER_PENDING";
            session.OpenOrderReconciliationState = "EXIT_ORDER_PENDING";
            session.ExchangeOpenOrderCount = Math.Max(session.ExchangeOpenOrderCount, 1);
            if (string.Equals(SafeText(session.OpenOrderIds, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                session.OpenOrderIds = session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            int remainingParallelSlots = Math.Max(0, ImmediateParallelMakerSlots - session.ActiveProofCount);
            bool canContinueParallel = CanContinueParallelCycleWithManagedProofExposure(session);
            string preservedParallelTargets = FirstNonNone(
                BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),
                ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),
                "NONE");
            string preservedParallelRow = FirstParallelPilotTargetRowForSession(session, preservedParallelTargets);
            string preservedParallelEdge = BuildTerminalExecutableEdgeId(preservedParallelRow);
            bool hasRemainingParallelSlots = canContinueParallel
                && remainingParallelSlots > 0
                && !string.Equals(preservedParallelEdge, "NONE", StringComparison.OrdinalIgnoreCase)
                && !IsManagedApexExposureSymbol(session, ExtractTargetSymbol(preservedParallelEdge));
            session.ParallelProofCapacityRemaining = canContinueParallel ? remainingParallelSlots : 0;
            session.ParallelProofBlocker = canContinueParallel ? "NONE" : "ACTIVE_PROOF_EXIT_ORDER_PENDING";
            session.NextParallelEdge = hasRemainingParallelSlots ? preservedParallelEdge : "NONE";
            session.ExactBlocker = canContinueParallel ? "NONE" : "ACTIVE_PROOF_EXIT_ORDER_PENDING";
            session.ExactNextAction = canContinueParallel ? "RUN_TRUE_PARALLEL_MAKER_SLOT" : "MONITOR_EXIT_ORDER";
            session.EntryRootCause = "ACTIVE_PROOF_EXIT_ORDER_PENDING";
            session.PermanentAutonomyState = remainingParallelSlots > 0 ? "PERMANENT_AUTONOMY_RUNNING" : "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            session.PermanentAutonomyBlocker = session.ExactBlocker;
            session.PermanentAutonomyNextAction = session.ExactNextAction;
            session.PermanentAutonomyRecoveryOwner = session.ExactBlocker;
            session.PermanentAutonomySafetySummary = "APEX_OWNED_OPEN_POSITION_MONITORING_REDUCE_ONLY_EXIT";

            readback = SetDelimitedValue(readback, ReadbackKeys.Target, symbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveTarget, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "1");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, side);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus, "EXIT_ORDER_PENDING");
            readback = SetDelimitedValue(readback, ReadbackKeys.PositionSideTruth, session.PositionSideTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.DirectionalLifecycle, session.DirectionalLifecycle);
            readback = SetDelimitedValue(readback, ReadbackKeys.CloseAction, session.CloseAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.CloseOrderSide, session.CloseOrderSide);
            if (!hasRemainingParallelSlots)
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
            else
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, preservedParallelEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfiguredParallelSlots, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveParallelSlots, Math.Max(1, session.ActiveProofCount).ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LatentParallelCapacity, Math.Max(0, ImmediateParallelMakerSlots - Math.Max(1, session.ActiveProofCount)).ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, session.ParallelProofBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, session.NextParallelEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, hasRemainingParallelSlots ? preservedParallelTargets : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "PROOF_RUNNING");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, session.ProofHydrationState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, session.ExitLifecycleState);
            readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, "MAKER_ENTRY_FILLED_EXIT_PENDING");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, session.ExchangePositionReconciliationState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, session.ExchangeHistoryHydrationState);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, session.ExchangeHistoryBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId, session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderStatus, SafeText(session.ActiveExitOrderStatus, "EXIT_ORDER_PENDING"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, "SYMBOL_PROOF_ALREADY_OPEN");
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.RootCause, session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyState, session.PermanentAutonomyState);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, session.PermanentAutonomyBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, session.PermanentAutonomyNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.ExactNextAction);
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
        }

        private static void RestoreKnownApexPendingEntryOrderTruthFromSummary(ExecutionSessionState session)
        {
            // This restores the LEGACY HORIZON session's own single-slot "active proof order" truth
            // after a restart, by scanning the account-wide open-order summary for anything
            // IsApexEntryClientOrderId() recognizes. That recognition set grew to include EL_ENTRY_
            // (2026-07-18) so EdgeLibrary orders are correctly NOT misclassified as orphans elsewhere --
            // but here it meant this function could adopt an EdgeLibrary-owned EL_ENTRY_ order as if it
            // were the legacy horizon's own pending entry, writing it into session.BuyClientOrderId/
            // ExactBlocker/PermanentAutonomyState and permanently self-blocking legacy horizon autonomy
            // on a trade it does not own (observed live 2026-07-19: session locked onto an EL_ENTRY_
            // ESPORTSUSDT order with PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER/ACTIVE_PROOF_ORDER_OPEN).
            // EL_ENTRY_/EL_EXIT_ rows must be excluded from both scan loops below.
            if (session == null)
                return;
            if (session.ExchangeOpenPositionCount > 0)
                return;

            string summary = SafeText(session.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER");
            if (string.Equals(summary, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                || summary.IndexOf("OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return;

            string[] rows = summary.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            string symbol = "NONE";
            string orderIdText = "0";
            string orderSide = "BUY";
            string status = "NEW";
            string clientOrderId = "NONE";
            var activeEdges = new List<string>();
            var parallelSlots = new List<string>();
            var openOrderIds = new List<string>();
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                string[] parts = row.Split(new[] { ':' }, StringSplitOptions.None);
                if (parts.Length < 5)
                    continue;
                if (!IsApexEntryClientOrderId(parts[4]))
                    continue;
                if (SafeText(parts[4], string.Empty).IndexOf("EL_ENTRY_", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                string rowSymbol = SafeText(parts[0], "NONE").Trim().ToUpperInvariant();
                string rowOrderId = SafeText(parts[1], "0");
                string rowOrderSide = SafeText(parts[2], "BUY").Trim().ToUpperInvariant();
                string rowStatus = SafeText(parts[3], "NEW").Trim().ToUpperInvariant();
                string rowClientOrderId = SafeText(parts[4], "NONE");
                if (activeEdges.Count == 0)
                {
                    symbol = rowSymbol;
                    orderIdText = rowOrderId;
                    orderSide = rowOrderSide;
                    status = rowStatus;
                    clientOrderId = rowClientOrderId;
                }
                if (activeEdges.Count < ImmediateParallelMakerSlots)
                {
                    string rowProofSide = string.Equals(rowOrderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                    string rowEdge = rowSymbol + "_" + rowProofSide + "_" + Apex.Domains.DecisionKernel.ExecutionParams.GetFallbackHorizonLabel();
                    if (!activeEdges.Contains(rowEdge))
                        activeEdges.Add(rowEdge);
                    parallelSlots.Add("slot" + activeEdges.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":" + rowEdge
                        + ":ENTRY_PENDING"
                        + ":order=" + rowOrderId
                        + ":client=" + rowClientOrderId
                        + ":status=" + rowStatus);
                }
            }
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || !IsApexEntryClientOrderId(clientOrderId))
                return;

            long orderId = ParseLong(orderIdText, 0L);
            if (orderId <= 0L)
                return;

            string side = string.Equals(orderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string lastProofEdge = ExtractDelimitedValue(readback, ReadbackKeys.LastProofEdge);
            string horizon = ExecutionParams.GetFallbackHorizonLabel();
            if (lastProofEdge.IndexOf(symbol + "_" + side + "_", StringComparison.OrdinalIgnoreCase) == 0)
            {
                string[] edgeParts = lastProofEdge.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
                if (edgeParts.Length >= 3)
                    horizon = edgeParts[2];
            }
            else
            {
                horizon = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon),
                    ExtractDelimitedValue(readback, ReadbackKeys.BestStableHorizon),
                    ExtractDelimitedValue(readback, ReadbackKeys.Horizon),
                    ExecutionParams.GetFallbackHorizonLabel());
            }
            string edgeId = symbol + "_" + side + "_" + horizon;
            activeEdges.Clear();
            parallelSlots.Clear();
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                string[] parts = row.Split(new[] { ':' }, StringSplitOptions.None);
                if (parts.Length < 5)
                    continue;
                if (!IsApexEntryClientOrderId(parts[4]))
                    continue;
                if (SafeText(parts[4], string.Empty).IndexOf("EL_ENTRY_", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                if (activeEdges.Count >= ImmediateParallelMakerSlots)
                    break;
                string rowSymbol = SafeText(parts[0], "NONE").Trim().ToUpperInvariant();
                string rowOrderId = SafeText(parts[1], "0");
                string rowOrderSide = SafeText(parts[2], "BUY").Trim().ToUpperInvariant();
                string rowStatus = SafeText(parts[3], "NEW").Trim().ToUpperInvariant();
                string rowClientOrderId = SafeText(parts[4], "NONE");
                string rowProofSide = string.Equals(rowOrderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                string rowEdge = rowSymbol + "_" + rowProofSide + "_" + horizon;
                if (!activeEdges.Contains(rowEdge))
                    activeEdges.Add(rowEdge);
                if (!openOrderIds.Contains(rowOrderId))
                    openOrderIds.Add(rowOrderId);
                parallelSlots.Add("slot" + activeEdges.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":" + rowEdge
                    + ":ENTRY_PENDING"
                    + ":order=" + rowOrderId
                    + ":client=" + rowClientOrderId
                    + ":status=" + rowStatus);
            }
            if (activeEdges.Count == 0)
                activeEdges.Add(edgeId);
            string activeEdgesText = string.Join(",", activeEdges.ToArray());
            string parallelSlotsText = parallelSlots.Count == 0 ? "NONE" : string.Join("|", parallelSlots.ToArray());
            int activeSlotCount = Math.Min(ImmediateParallelMakerSlots, Math.Max(1, activeEdges.Count));
            int remainingSlots = Math.Max(0, ImmediateParallelMakerSlots - activeSlotCount);

            session.OwnerSymbol = symbol;
            ApplySideVocabulary(session, side);
            session.OpenOrderSide = orderSide;
            session.CloseOrderSide = string.Equals(orderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL";
            session.BuyOrderId = orderId;
            session.EntryOrderId = orderId;
            session.TradeProofOpenOrderId = orderId;
            session.BuyClientOrderId = clientOrderId;
            session.BuyStatus = status;
            session.EntryOrderType = FirstNonNone(session.EntryOrderType, "LIMIT");
            session.EntryTimeInForce = FirstNonNone(session.EntryTimeInForce, "GTX");
            session.SessionStatus = "ENTRY_PENDING";
            session.ActiveProofCount = activeSlotCount;
            session.ActiveProofEdgeId = edgeId;
            session.ActiveProofEdges = activeEdgesText;
            session.ParallelProofSlots = parallelSlotsText;
            session.ProofOwnerEdgeId = edgeId;
            session.ProofOwnerSymbol = symbol;
            session.ProofOwnerSide = side;
            session.ProofOwnerHorizon = horizon;
            session.ProofOwnerOrderId = orderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            session.ProofOwnerEntryOrderId = session.ProofOwnerOrderId;
            session.ProofOwnerStatus = "ENTRY_ORDER_PENDING";
            session.ParallelProofCapacityRemaining = remainingSlots;
            session.ParallelProofBlocker = "NONE";
            string openOrderParallelTargets = remainingSlots > 0
                ? MergeParallelPilotTargets(
                    ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                    BuildFallbackPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),
                    ImmediateParallelMakerSlots)
                : "NONE";
            string openOrderNextParallelEdge = remainingSlots > 0
                ? BuildTerminalExecutableEdgeId(FirstParallelPilotTargetRowForSession(session, openOrderParallelTargets))
                : "NONE";
            session.NextParallelEdge = openOrderNextParallelEdge;
            session.ExactBlocker = "ACTIVE_PROOF_ORDER_OPEN";
            session.ExactNextAction = "MONITOR_ENTRY_ORDER";
            session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            session.PermanentAutonomyBlocker = session.ExactBlocker;
            session.PermanentAutonomyNextAction = session.ExactNextAction;
            session.PermanentAutonomyRecoveryOwner = edgeId;
            session.PermanentAutonomySafetySummary = remainingSlots > 0 ? "APEX_OWNED_PENDING_ENTRY_ORDER_MONITORING_PARALLEL_LANE_SEPARATE" : "APEX_OWNED_PENDING_ENTRY_ORDERS_FILL_ALL_PARALLEL_SLOTS";
            session.ProofHydrationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
            session.ExchangeReconciliationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
            session.ExchangeOpenPositionCount = 0;
            session.ExchangeOpenPositionsSummary = "NONE";
            session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangePositionState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangePositionAmt = 0m;
            session.ExchangeUnrealizedPnl = 0m;
            session.ProofOwnerPositionAmt = 0m;
            session.ExitLifecycleState = "ENTRY_ORDER_PENDING";
            session.ExitEligibilityState = "ENTRY_ORDER_PENDING";
            session.ProofLifecycleHealth = "PROOF_LIFECYCLE_ACTIVE";
            session.ProofHealthState = "PROOF_HEALTH_OK";
            session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ENTRY_ORDER";
            session.ProofMonitorPositionSafety = "ENTRY_ORDER_PENDING";
            session.ExchangeOpenOrderCount = Math.Max(session.ExchangeOpenOrderCount, openOrderIds.Count);
            session.OpenOrderIds = openOrderIds.Count == 0 ? orderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Join(",", openOrderIds.ToArray());
            session.OpenOrderReconciliationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
            session.ExchangeHistoryHydrationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
            session.ExchangeHistoryBlocker = "NONE";
            session.OrphanOrderAction = "NONE";
            session.EntryMakerResult = "MAKER_ORDER_ACCEPTED";
            ResetPendingEntryExecutionTruth(session, status, 0m, 0m, 0m);
            RehydratePendingEntryOrderEvidence(session, 0m);

            string candidateScanTruth = BuildCandidateScanTruthLine(session, readback);
            string activeTruth = BuildActiveProofTruthLine(edgeId, symbol, side, horizon, "ENTRY_ORDER_PENDING", orderId.ToString(System.Globalization.CultureInfo.InvariantCulture), clientOrderId, status);
            string existingSubmitSnapshot = FirstNonNone(
                session.ActiveSubmitSnapshot,
                ExtractDelimitedValue(readback, ReadbackKeys.ActiveSubmitSnapshot),
                "NONE");
            if (IsRecoveredOrMissingSubmitSnapshot(existingSubmitSnapshot))
                existingSubmitSnapshot = "NONE";
            string activeSubmitSnapshot = FirstNonNone(
                existingSubmitSnapshot,
                BuildRecoveredActiveSubmitSnapshotLine(symbol, side, horizon, orderId.ToString(System.Globalization.CultureInfo.InvariantCulture), clientOrderId, status));
            string nextParallelTruth = BuildNextParallelTruthLine(remainingSlots, openOrderNextParallelEdge, session.ParallelProofBlocker);
            string economicPolicyTruth = BuildEconomicPolicyTruthLine(session, readback);

            readback = SetDelimitedValue(readback, ReadbackKeys.Target, symbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveTarget, symbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Pending Maker Order");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.ExactNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, session.ExactNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelLaneBlocker, remainingSlots > 0 ? "NONE" : "PARALLEL_CAPACITY_FULL");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelLaneNextAction, remainingSlots > 0 ? "RUN_TRUE_PARALLEL_MAKER_SLOT" : "MONITOR_ENTRY_ORDER");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, "ORDER_SUBMITTED");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, "ORDER_SUBMITTED");
            readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, session.EntryMakerResult);
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, orderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ClientOrderId, clientOrderId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ApiStatus, status);
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "ORDER_OPEN");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, activeSlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, activeEdgesText);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofSlots, parallelSlotsText);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, edgeId);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, side);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerOrderId, orderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId, orderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus, "ENTRY_ORDER_PENDING");
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, remainingSlots > 0 ? FirstNonNone(openOrderNextParallelEdge, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge)) : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfiguredParallelSlots, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveParallelSlots, activeSlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LatentParallelCapacity, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, session.ParallelProofBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, openOrderNextParallelEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, remainingSlots > 0 ? openOrderParallelTargets : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "ORDER_OPEN");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, "ENTRY_ORDER_PENDING");
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount, session.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderIds, session.OpenOrderIds);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, SafeText(session.ExchangeAccountOpenOrderSummary, summary));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryLimitPrice, session.EntryLimitPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.SignalPrice, session.SignalPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.FinalGatePrice, session.FinalGatePrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNetAtSubmit, session.ExpectedNetAtSubmit.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.FillQualityVerdict, SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.RootCause, session.EntryRootCause);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, "NONE");
            ApplyTruthNamespaceFields(session, ref readback, activeTruth, activeSubmitSnapshot, candidateScanTruth, nextParallelTruth, economicPolicyTruth, "ACTIVE_ORDER_ISOLATED");
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
        }

        private static void ClearStaleFlatAccountActiveProofTruth(ExecutionSessionState session)
        {
            if (session == null)
                return;

            string openOrderSummary = SafeText(session.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER");
            bool hasOpenOrderSummary = !string.Equals(openOrderSummary, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                && openOrderSummary.IndexOf("OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) < 0;
            if (hasOpenOrderSummary)
                return;

            bool flatAccount = session.ExchangeOpenPositionCount <= 0
                && session.ExchangeOpenOrderCount <= 0
                && session.ExchangePositionAmt == 0m
                && (string.Equals(SafeText(session.ExchangeOpenPositionsSummary, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExchangePositionReconciliationState, "NONE"), "NO_OPEN_EXCHANGE_POSITION", StringComparison.OrdinalIgnoreCase))
                && string.Equals(openOrderSummary, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase);
            if (!flatAccount)
                return;

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string topEdge = ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge);
            string target = ExtractDelimitedValue(readback, ReadbackKeys.Target);
            string targetClass = ExtractDelimitedValue(readback, ReadbackKeys.TargetClass);
            string freshPilotTargets = FirstNonNone(
                MergeParallelPilotTargets(
                    BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),
                    BuildFallbackPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),
                    ImmediateParallelMakerSlots),
                ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                "NONE");
            bool hasPilotCandidate = !string.Equals(SafeText(topEdge, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                && topEdge.IndexOf("Fast Maker Pilot", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!hasPilotCandidate)
                hasPilotCandidate = string.Equals(targetClass, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase);
            if (!hasPilotCandidate)
                hasPilotCandidate = !string.Equals(freshPilotTargets, "NONE", StringComparison.OrdinalIgnoreCase);
            string flatNoExecutableBlocker = BuildFlatNoExecutableEconomicBlocker(session, readback);
            bool flatNoExecutableBlocked = IsNoExecutableEconomicBlocker(flatNoExecutableBlocker);
            if (flatNoExecutableBlocked)
                hasPilotCandidate = false;

            bool staleActiveProof = session.ActiveProofCount > 0
                || !string.Equals(SafeText(session.ActiveProofEdges, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                || session.BuyOrderId > 0L
                || session.EntryOrderId > 0L
                || session.TradeProofOpenOrderId > 0L
                || session.ActiveExitOrderId > 0L
                || string.Equals(SafeText(session.SessionStatus, "NONE"), "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.BuyStatus, "NONE"), "NEW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.BuyStatus, "NONE"), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.BuyStatus, "NONE"), "ORDER_OPEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase);
            bool staleReadbackActiveProof = HasStaleFlatAccountActiveProofReadback(readback);
            if (!staleActiveProof && !staleReadbackActiveProof)
                return;

            string flatPilotTargets = freshPilotTargets;
            int flatPilotTargetCount = CountParallelPilotTargets(flatPilotTargets);
            int flatReadyCount = flatPilotTargetCount > 0 ? Math.Min(ImmediateParallelMakerSlots, flatPilotTargetCount) : 1;

            session.SessionStatus = "CLOSED";
            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.ActiveProofEdgeId = "NONE";
            session.ProofOwnerEdgeId = "NONE";
            session.ProofOwnerSymbol = "NONE";
            session.ProofOwnerSide = "NONE";
            session.ProofOwnerHorizon = "NONE";
            session.ProofOwnerOrderId = "NONE";
            session.ProofOwnerEntryOrderId = "NONE";
            session.ProofOwnerPositionAmt = 0m;
            session.ProofOwnerStatus = "NONE";
            session.BuyOrderId = 0L;
            session.EntryOrderId = 0L;
            session.TradeProofOpenOrderId = 0L;
            session.BuyClientOrderId = "NONE";
            session.EntryClientOrderId = "NONE";
            session.BuyStatus = "NONE";
            session.BuyExecutedQty = 0m;
            session.BuyAvgPrice = 0m;
            session.BuyQuoteQty = 0m;
            session.BuyPlacedAtUtc = "NONE";
            session.BuyFilledAtUtc = "NONE";
            session.EntryOrderType = "NONE";
            session.EntryTimeInForce = "NONE";
            session.ProofHydrationState = "NO_ACTIVE_PROOF";
            session.ExitLifecycleState = "NONE";
            session.ExitEligibilityState = "NONE";
            session.SellOrderClassification = "NONE";
            session.ActiveExitOrderId = 0L;
            session.ActiveExitClientOrderId = "NONE";
            session.ActiveExitOrderStatus = "NONE";
            session.ExitRepairBlocker = "NONE";
            session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
            session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangeHistoryHydrationState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangeHistoryBlocker = "NONE";
            session.ExchangePositionState = "NO_OPEN_EXCHANGE_POSITION";
            session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";
            session.ProofMonitorState = "NONE";
            session.ProofMonitorOwner = "NONE";
            session.ProofMonitorApiCode = "NONE";
            session.ProofMonitorErrorClass = "NONE";
            session.ProofMonitorApiMessage = "NONE";
            session.ProofMonitorRetryAfterUtc = "NONE";
            session.ParallelProofBlocker = "NONE";
            session.NextParallelEdge = "NONE";
            session.ExactBlocker = flatNoExecutableBlocked ? flatNoExecutableBlocker : "NONE";
            session.ExactNextAction = hasPilotCandidate ? "RUN_FAST_MAKER_TESTNET_PILOT" : "FIX_EXACT_BLOCKER";
            session.PermanentAutonomyState = hasPilotCandidate ? "PERMANENT_AUTONOMY_RUNNING" : "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            session.PermanentAutonomyBlocker = hasPilotCandidate ? "NONE" : (flatNoExecutableBlocked ? flatNoExecutableBlocker : SafeText(session.PermanentAutonomyBlocker, "NONE"));
            session.PermanentAutonomyNextAction = session.ExactNextAction;
            session.PermanentAutonomyRecoveryOwner = "NONE";
            session.PermanentAutonomySafetySummary = "ACCOUNT_FLAT_NO_ACTIVE_PROOF";
            if (flatNoExecutableBlocked)
                ApplyNoExecutableEntryBlocker(session, flatNoExecutableBlocker, "FIX_EXACT_BLOCKER");
            if (hasPilotCandidate)
            {
                session.ParallelProofCapacityRemaining = Math.Max(session.ParallelProofCapacityRemaining, ImmediateParallelMakerSlots);
            }

            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryOrderId, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryClientOrderId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.TradeProofOpenOrderId, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.BuyOrderId, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.BuyStatus, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofVerdict, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, "NO_ACTIVE_PROOF");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderStatus, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderIds, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, "NO_OPEN_EXCHANGE_POSITION");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, "NO_OPEN_EXCHANGE_POSITION");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER");
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, "NO_OPEN_ORDER");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, flatNoExecutableBlocked ? flatNoExecutableBlocker : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.ExactNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyState, session.PermanentAutonomyState);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, session.PermanentAutonomyBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, session.PermanentAutonomyNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfiguredParallelSlots, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotCapacity, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveParallelSlots, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.LatentParallelCapacity, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, hasPilotCandidate ? ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofSlots, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.RootCause, hasPilotCandidate ? "NONE" : (flatNoExecutableBlocked ? flatNoExecutableBlocker : SafeText(session.EntryRootCause, "ENTRY_QUALITY_NOT_PROVEN")));
            if (hasPilotCandidate)
            {
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, flatReadyCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, flatPilotTargets);
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Fast Maker Pilot");
                readback = ApplyFastMakerPilotReadyReadbackContract(readback);
                if (string.Equals(SafeText(target, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    string rowSymbol = ExtractTargetSymbol(topEdge);
                    string rowSide = ExtractTargetSide(topEdge);
                    if (!string.Equals(rowSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(rowSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                        readback = SetDelimitedValue(readback, ReadbackKeys.Target, rowSymbol + " " + FirstNonNone(rowSide, "LONG") + " " + Apex.Domains.DecisionKernel.ExecutionParams.GetFallbackHorizonLabel());
                }
            }
            else
            {
                session.ParallelProofCapacityRemaining = 0;
                session.NextParallelEdge = "NONE";
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, flatNoExecutableBlocked ? "Blocked Candidate" : "Candidate");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "NO_EXECUTABLE_TESTNET_EDGE");
            }
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
        }

        private static bool AreExchangePositionsOnlyManagedApexExposure(ExecutionSessionState session, List<BinanceFuturesPosition> openPositions)
        {
            if (!HasManagedApexProofExposure(session))
                return false;
            if (openPositions == null || openPositions.Count <= 0)
                return false;
            string activeSymbol = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, "NONE").Trim().ToUpperInvariant();
            if (string.Equals(activeSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            for (int i = 0; i < openPositions.Count; i++)
            {
                BinanceFuturesPosition pos = openPositions[i];
                if (pos == null || !pos.HasOpenPosition || pos.PositionAmt == 0m)
                    continue;
                string posSymbol = SafeText(pos.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
                if (!string.Equals(posSymbol, activeSymbol, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        private static bool AreOpenOrdersOnlyManagedApexExposure(ExecutionSessionState session, List<BinanceOrderResult> openOrders)
        {
            if (!HasManagedApexProofExposure(session))
                return false;
            if (openOrders == null || openOrders.Count <= 0)
                return false;
            List<BinanceOrderResult> knownEntryOrders = BuildKnownApexOpenEntryOrders(openOrders);
            if (knownEntryOrders.Count == openOrders.Count && knownEntryOrders.Count <= ImmediateParallelMakerSlots)
                return true;
            int knownManagedCount = 0;
            for (int knownIndex = 0; knownIndex < openOrders.Count; knownIndex++)
            {
                BinanceOrderResult knownOrder = openOrders[knownIndex];
                if (knownOrder == null)
                    continue;
                if (!IsApexOpenClientOrderId(knownOrder.ClientOrderId))
                    return false;
                knownManagedCount++;
            }
            if (knownManagedCount == openOrders.Count && knownManagedCount <= ImmediateParallelMakerSlots)
                return true;
            string activeSymbol = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, "NONE").Trim().ToUpperInvariant();
            for (int i = 0; i < openOrders.Count; i++)
            {
                BinanceOrderResult order = openOrders[i];
                if (order == null)
                    continue;
                if (!IsApexOpenClientOrderId(order.ClientOrderId))
                    return false;
                string orderSymbol = SafeText(order.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
                if (!string.Equals(activeSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(orderSymbol, activeSymbol, StringComparison.OrdinalIgnoreCase))
                    return false;
                bool trackedExit = session.ActiveExitOrderId > 0L && order.OrderId == session.ActiveExitOrderId;
                bool trackedEntry = session.EntryOrderId > 0L && order.OrderId == session.EntryOrderId;
                bool trackedBuy = session.BuyOrderId > 0L && order.OrderId == session.BuyOrderId;
                if (!trackedExit && !trackedEntry && !trackedBuy)
                    return false;
            }
            return true;
        }

        private static bool TryAdoptKnownOwnReduceOnlyExitOrder(ExecutionSessionState session, List<BinanceOrderResult> openOrders)
        {
            if (session == null || openOrders == null || openOrders.Count <= 0)
                return false;
            string activeSymbol = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, session.LastOpenSymbol, "NONE").Trim().ToUpperInvariant();
            string proofSide = FirstNonNone(session.ProofOwnerSide, session.PositionSideTruth, session.DirectionalLifecycle, "LONG").Trim().ToUpperInvariant();
            string expectedSide = string.Equals(proofSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL";
            BinanceOrderResult selected = null;
            for (int i = 0; i < openOrders.Count; i++)
            {
                BinanceOrderResult order = openOrders[i];
                if (order == null || order.OrderId <= 0L)
                    continue;
                if (!IsApexReduceOnlyExitClientOrderId(order.ClientOrderId))
                    continue;
                // EL_EXIT_ orders belong to EdgeLibrary, not this legacy horizon session -- exclude them
                // so a symbol/side match (activeSymbol can be "NONE" on a fresh session, matching any
                // symbol) never lets this function adopt someone else's exit order as its own. Same bug
                // class as RestoreKnownApexPendingEntryOrderTruthFromSummary above, found 2026-07-19.
                if (SafeText(order.ClientOrderId, string.Empty).IndexOf("EL_EXIT_", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                string orderSymbol = SafeText(order.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
                if (!string.Equals(activeSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(activeSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(orderSymbol, activeSymbol, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(SafeText(order.Type, "LIMIT"), "LIMIT", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(SafeText(order.TimeInForce, "GTX"), "GTX", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(SafeText(order.Side, "NONE"), expectedSide, StringComparison.OrdinalIgnoreCase))
                    continue;
                selected = order;
                break;
            }
            if (selected == null)
                return false;

            session.ActiveExitOrderId = selected.OrderId;
            session.ActiveExitClientOrderId = SafeText(selected.ClientOrderId, "NONE");
            session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(selected.Status);
            if (session.ActiveExitOrderStatus == null || string.Equals(session.ActiveExitOrderStatus, "NONE", StringComparison.OrdinalIgnoreCase))
                session.ActiveExitOrderStatus = "EXIT_ORDER_PENDING";
            session.SellOrderId = selected.OrderId;
            session.SellClientOrderId = SafeText(selected.ClientOrderId, "NONE");
            session.SellStatus = session.ActiveExitOrderStatus;
            session.SellExecutedQty = selected.ExecutedQty;
            session.SellQuoteQty = selected.CummulativeQuoteQty;
            session.ExitLifecycleState = "EXIT_ORDER_PENDING";
            session.ExitEligibilityState = "EXIT_ORDER_PENDING";
            session.SellOrderClassification = "EXIT_ORDER_PENDING";
            session.OpenOrderReconciliationState = "EXIT_ORDER_PENDING";
            session.ExchangeHistoryHydrationState = "ACCOUNT_REDUCE_ONLY_EXIT_PENDING";
            session.ExchangeHistoryBlocker = "NONE";
            session.OrphanOrderAction = "NONE";
            session.ExchangeOpenOrderCount = Math.Max(session.ExchangeOpenOrderCount, openOrders.Count);
            session.OpenOrderIds = BuildOpenOrderIdList(openOrders);
            session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(openOrders, null);
            return true;
        }


        private static bool HasStaleFlatAccountActiveProofReadback(string readback)
        {
            if (string.IsNullOrWhiteSpace(readback))
                return false;

            string proofState = ExtractDelimitedValue(readback, ReadbackKeys.ProofState);
            if (IsFlatAccountStaleActiveProofToken(proofState))
                return true;
            if (IsFlatAccountStaleActiveProofToken(ExtractDelimitedValue(readback, ReadbackKeys.ProofHydrationState)))
                return true;
            if (IsFlatAccountStaleActiveProofToken(ExtractDelimitedValue(readback, ReadbackKeys.ExitLifecycleState)))
                return true;
            if (IsFlatAccountStaleActiveProofToken(ExtractDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState)))
                return true;

            if (IsFlatAccountStaleActiveProofToken(ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker)))
                return true;
            if (IsFlatAccountStaleActiveProofToken(ExtractDelimitedValue(readback, ReadbackKeys.RawBlocker)))
                return true;
            if (IsFlatAccountStaleActiveProofToken(ExtractDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker)))
                return true;
            if (IsFlatAccountStaleActiveProofToken(ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker)))
                return true;

            if (ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.ActiveProofCount), 0L) > 0L)
                return true;
            if (ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount), 0L) > 0L)
                return true;
            if (ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.EntryOrderId), 0L) > 0L)
                return true;
            if (ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.TradeProofOpenOrderId), 0L) > 0L)
                return true;
            if (ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.BuyOrderId), 0L) > 0L)
                return true;
            if (ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId), 0L) > 0L)
                return true;

            string orderIds = ExtractDelimitedValue(readback, ReadbackKeys.OpenOrderIds);
            return !string.Equals(SafeText(orderIds, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildFlatNoExecutableEconomicBlocker(ExecutionSessionState session, string readback)
        {
            if (session == null)
                return "NONE";

            return FirstNonNone(
                IsNoExecutableEconomicBlocker(session.CostGrossGateVerdict) ? session.CostGrossGateVerdict : null,
                IsNoExecutableEconomicBlocker(session.FullyLoadedAdmissionVerdict) ? session.FullyLoadedAdmissionVerdict : null,
                IsNoExecutableEconomicBlocker(session.MakerAdmissionVerdict) ? session.MakerAdmissionVerdict : null,
                IsNoExecutableEconomicBlocker(session.ExactBlocker) ? session.ExactBlocker : null,
                IsNoExecutableEconomicBlocker(session.PermanentAutonomyBlocker) ? session.PermanentAutonomyBlocker : null,
                IsNoExecutableEconomicBlocker(ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker)) ? ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker) : null,
                IsNoExecutableEconomicBlocker(ExtractDelimitedValue(readback, ReadbackKeys.RawBlocker)) ? ExtractDelimitedValue(readback, ReadbackKeys.RawBlocker) : null,
                IsNoExecutableEconomicBlocker(ExtractDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker)) ? ExtractDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker) : null,
                IsNoExecutableEconomicBlocker(ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker)) ? ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker) : null,
                "NONE");
        }

        private static bool IsNoExecutableEconomicBlocker(string blocker)
        {
            string safe = SafeText(blocker, "NONE");
            return string.Equals(safe, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "LIVE_SYMBOL_QUARANTINE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "LIVE_SYMBOL_EXPECTANCY_BELOW_FLOOR", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "LIVE_LEDGER_PROBATION_NEEDS_STRONG_EDGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase)
                || (safe.IndexOf("COST_GROSS", StringComparison.OrdinalIgnoreCase) >= 0 && safe.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                || (safe.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0 && safe.IndexOf("ADMITTED", StringComparison.OrdinalIgnoreCase) < 0)
                || safe.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("NO_TRADE_SELECTED", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsFlatAccountStaleActiveProofToken(string token)
        {
            string safe = SafeText(token, "NONE");
            return string.Equals(safe, "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ORDER_OPEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACTIVE_PROOF_ORDER_OPEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TESTNET_OPEN_ORDER_EXISTS", StringComparison.OrdinalIgnoreCase);
        }

        private static void AlignFlatSessionOwnerWithCurrentPilot(ExecutionSessionState session)
        {
            if (session == null)
                return;
            if (session.ActiveProofCount > 0 || session.ExchangeOpenPositionCount > 0 || session.ExchangeOpenOrderCount > 0)
                return;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string targetClass = ExtractDelimitedValue(readback, ReadbackKeys.TargetClass);
            string publicNext = ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction);
            bool fastPilot = string.Equals(targetClass, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(publicNext, "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase);
            if (!fastPilot)
                return;
            string edgeRow = ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge);
            string rowSymbol = ExtractTargetSymbol(edgeRow);
            string rowSide = ExtractTargetSide(edgeRow);
            string target = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.Target), "NONE");
            if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(rowSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(rowSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                target = rowSymbol + " " + FirstNonNone(rowSide, "LONG") + " " + Apex.Domains.DecisionKernel.ExecutionParams.GetFallbackHorizonLabel();
            string symbol = FirstNonNone(
                BuildSymbolFromTarget(target),
                rowSymbol,
                "NONE");
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(symbol, "EXCHANGE_ACCOUNT", StringComparison.OrdinalIgnoreCase))
                return;
            session.OwnerSymbol = symbol;
            session.ProofOwnerSymbol = "NONE";
            session.ProofOwnerEdgeId = "NONE";
            session.ActiveProofEdges = "NONE";
            session.ActiveProofEdgeId = "NONE";
            if (session.ExecutionTruth != null && session.ExecutionTruth.ActiveCandidate != null)
            {
                string[] targetParts = target.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                session.ExecutionTruth.ActiveCandidate.Symbol = symbol;
                if (targetParts.Length > 1)
                    session.ExecutionTruth.ActiveCandidate.Side = targetParts[1];
                if (targetParts.Length > 2)
                    session.ExecutionTruth.ActiveCandidate.Horizon = targetParts[2];
                session.ExecutionTruth.ActiveCandidate.PublicClass = "Fast Maker Pilot";
            }
            readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, symbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.Target, target);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Fast Maker Pilot");
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "RUN_FAST_MAKER_TESTNET_PILOT");
            readback = ApplyFastMakerPilotReadyReadbackContract(readback);
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
        }

        private static void NormalizeTerminalEvaluatedProofOwnerMemory(ExecutionSessionState session)
        {
            if (session == null)
                return;
            if (session.ActiveProofCount > 0 || session.ExchangeOpenPositionCount > 0 || session.ExchangeOpenOrderCount > 0)
                return;
            bool terminal = string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(BuildEndgameProofState(session), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase);
            if (!terminal)
                return;

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string targetClass = ExtractDelimitedValue(readback, ReadbackKeys.TargetClass);
            string publicNext = ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction);
            bool fastPilot = string.Equals(targetClass, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(publicNext, "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase);
            if (fastPilot)
                return;

            string bundle = SafeText(session.TradeProofBundle, string.Empty);
            string proofSymbol = FirstNonNone(
                ExtractDelimitedValue(bundle, "symbol"),
                session.LastOpenSymbol,
                session.OwnerSymbol,
                ExtractDelimitedValue(readback, ReadbackKeys.LastProofSymbol),
                "NONE").Trim().ToUpperInvariant();
            if (!IsValidMakerRouteRotationSymbol(proofSymbol))
                return;

            session.OwnerSymbol = proofSymbol;
            if (!IsValidMakerRouteRotationSymbol(session.LastOpenSymbol))
                session.LastOpenSymbol = proofSymbol;
            session.ProofOwnerSymbol = "NONE";
            session.ProofOwnerEdgeId = "NONE";
            session.ActiveProofEdgeId = "NONE";
            session.ActiveProofEdges = "NONE";

            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofSymbol, proofSymbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.LastProofVerdict, BuildEndgameProofVerdict(session));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, "NONE");
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
        }

        private static string BuildManagedOpenPositionEdgesFromSummary(string summary, string horizon, int maxSlots)
        {
            string safe = SafeText(summary, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OPEN_POSITION", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] rows = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var edges = new List<string>();
            for (int i = 0; i < rows.Length && edges.Count < maxSlots; i++)
            {
                string[] parts = SafeText(rows[i], string.Empty).Split(new[] { ':' }, StringSplitOptions.None);
                if (parts.Length < 2)
                    continue;
                string symbol = SafeText(parts[0], "UNKNOWN").Trim().ToUpperInvariant();
                string side = string.Equals(SafeText(parts[1], "LONG"), "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || symbol.Length == 0)
                    continue;
                string edge = symbol + "_" + side + "_" + FirstNonNone(horizon, ExecutionParams.GetFallbackHorizonLabel());
                if (!edges.Contains(edge))
                    edges.Add(edge);
            }
            return edges.Count == 0 ? "NONE" : string.Join(",", edges.ToArray());
        }

        private static string BuildManagedOpenPositionSlotsFromSummary(string summary, string horizon, int maxSlots)
        {
            string safe = SafeText(summary, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_OPEN_POSITION", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] rows = safe.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var slots = new List<string>();
            for (int i = 0; i < rows.Length && slots.Count < maxSlots; i++)
            {
                string[] parts = SafeText(rows[i], string.Empty).Split(new[] { ':' }, StringSplitOptions.None);
                if (parts.Length < 2)
                    continue;
                string symbol = SafeText(parts[0], "UNKNOWN").Trim().ToUpperInvariant();
                string side = string.Equals(SafeText(parts[1], "LONG"), "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || symbol.Length == 0)
                    continue;
                string latestOpen = ExtractColonRowField(parts, "latest_open", "NONE");
                string repairOrder = ExtractColonRowField(parts, "repair", "NONE");
                string repairStatus = ExtractColonRowField(parts, "status", "NONE");
                bool repairPending = !string.Equals(repairOrder, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(repairOrder, "0", StringComparison.OrdinalIgnoreCase)
                    && IsLiveExitOrderStatus(repairStatus);
                string edge = symbol + "_" + side + "_" + FirstNonNone(horizon, ExecutionParams.GetFallbackHorizonLabel());
                slots.Add("slot" + (slots.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":" + edge
                    + ":" + (repairPending ? "EXIT_ORDER_PENDING" : "POSITION_ACTIVE")
                    + ":source=exchange_position"
                    + ":order=" + (repairPending ? repairOrder : latestOpen)
                    + (repairPending ? ":status=" + repairStatus : ""));
            }
            return slots.Count == 0 ? "NONE" : string.Join("|", slots.ToArray());
        }

        private static string ExtractColonRowField(string[] parts, string key, string fallback)
        {
            if (parts == null || string.IsNullOrWhiteSpace(key))
                return fallback;
            string prefix = key + "=";
            for (int i = 0; i < parts.Length; i++)
            {
                string part = SafeText(parts[i], string.Empty);
                if (part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return part.Substring(prefix.Length);
            }
            return fallback;
        }


        private static bool IsDecisionBlocked(string state, string blocker)
        {
            string safeState = SafeText(state, "UNKNOWN");
            string safeBlocker = SafeText(blocker, "NONE");
            return !string.Equals(safeBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                || safeState.IndexOf("BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0
                || safeState.IndexOf("DENIED", StringComparison.OrdinalIgnoreCase) >= 0
                || safeState.IndexOf("SCAN_ONLY", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string BuildReasonRoot(string blocker, string side, string microVerdict)
        {
            string safe = SafeText(blocker, "NONE").ToUpperInvariant();
            string safeSide = SafeText(side, "NO_TRADE").ToUpperInvariant();
            string safeMicro = SafeText(microVerdict, "UNKNOWN").ToUpperInvariant();
            if (safe.IndexOf("ACCOUNT", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("RECONCILIATION", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("UNKNOWN_ORDER", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("UNKNOWN_POSITION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "account";
            if (safe.IndexOf("QUARANTINE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("SUPPRESS", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("KILL", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ADMISSION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "live_admission";
            if (safe.IndexOf("ALPHA", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("REPLAY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "alpha";
            if (safe.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(safeSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                return "side_no_trade";
            if (safe.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("NET", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MOVE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "cost";
            if (safe.IndexOf("BOOK", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || safeMicro.IndexOf("SHADOW_ONLY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "microstructure";
            if (safe.IndexOf("PRECHECK", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("POST_ONLY", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "maker_precheck";
            if (safe.IndexOf("BUDGET", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("CAPITAL", StringComparison.OrdinalIgnoreCase) >= 0)
                return "budget";
            if (safe.IndexOf("TTL", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("EXPIRED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("DECAY", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ttl";
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "none";
            return "maker_precheck";
        }

        private static string BuildCanonicalReasonTree(string root, string blocker)
        {
            string safeRoot = SafeText(root, "none");
            string safeBlocker = SafeRuntimeToken(blocker);
            string[] gates = new[]
            {
                "account",
                "live_admission",
                "alpha",
                "side_no_trade",
                "cost",
                "microstructure",
                "maker_precheck",
                "budget",
                "ttl"
            };
            var parts = new List<string>();
            for (int i = 0; i < gates.Length; i++)
            {
                string gate = gates[i];
                if (string.Equals(safeRoot, "none", StringComparison.OrdinalIgnoreCase))
                    parts.Add(gate + ":PASS");
                else if (string.Equals(gate, safeRoot, StringComparison.OrdinalIgnoreCase))
                    parts.Add(gate + ":BLOCK_" + safeBlocker);
                else
                    parts.Add(gate + ":NOT_REACHED");
            }
            return string.Join(">", parts.ToArray());
        }

        private static string BuildCardCompletenessVerdict(string symbol, string horizon, decimal entryReferencePrice, decimal makerReferencePrice)
        {
            if (string.Equals(SafeText(symbol, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return "CARD_INCOMPLETE_NON_EXECUTABLE";
            if (string.Equals(SafeText(horizon, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return "CARD_INCOMPLETE_NON_EXECUTABLE";
            if (entryReferencePrice <= 0m || makerReferencePrice <= 0m)
                return "CARD_INCOMPLETE_NON_EXECUTABLE";
            return "CARD_COMPLETE";
        }

        private sealed class DecisionPriceSource
        {
            public decimal Bid { get; set; }
            public decimal Ask { get; set; }
            public decimal EntryReferencePrice { get; set; }
            public decimal MakerReferencePrice { get; set; }
            public string Source { get; set; }
            public string SourceUtc { get; set; }
            public string AgeSec { get; set; }
            public string FallbackReason { get; set; }
            public string Status { get; set; }
        }

        private sealed class OutcomePriceResolution
        {
            public decimal Price { get; set; }
            public string Source { get; set; }
            public string PriceUtc { get; set; }
            public long AgeSec { get; set; }
            public string MissingSource { get; set; }
        }

        private sealed class PriceScaleInfo
        {
            public string RawSymbol { get; set; }
            public string NormalizedSymbol { get; set; }
            public decimal ContractMultiplier { get; set; }
            public string ScaleFamily { get; set; }
        }

        private static decimal FirstPositiveDecimal(decimal first, decimal second)
        {
            return first > 0m ? first : second;
        }

        private static decimal ResolveReadbackPrice(string readback)
        {
            decimal value = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MarkPrice), 0m);
            value = FirstPositiveDecimal(value, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeMarkPrice), 0m));
            value = FirstPositiveDecimal(value, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EntryReferencePrice), 0m));
            value = FirstPositiveDecimal(value, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SignalPrice), 0m));
            value = FirstPositiveDecimal(value, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FinalGatePrice), 0m));
            value = FirstPositiveDecimal(value, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LatestKlineClose), 0m));
            value = FirstPositiveDecimal(value, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.KlineClose), 0m));
            value = FirstPositiveDecimal(value, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LastPrice), 0m));
            return value;
        }


        private static bool IsPriceScaleOk(string verdict)
        {
            string safe = SafeText(verdict, string.Empty);
            return safe.IndexOf("PRICE_SCALE_OK", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static DecisionPriceSource ResolveDecisionPriceSource(
            ExecutionSessionState session,
            string readback,
            string ideaSide,
            decimal requestedPrice,
            decimal bid,
            decimal ask,
            DateTime nowUtc)
        {
            var source = new DecisionPriceSource
            {
                Bid = bid,
                Ask = ask,
                EntryReferencePrice = 0m,
                MakerReferencePrice = requestedPrice,
                Source = "PRICE_REFERENCE_UNAVAILABLE",
                SourceUtc = FormatRuntimeUtc(nowUtc),
                AgeSec = "0",
                FallbackReason = "NO_BOOK_MARK_OR_KLINE_PRICE",
                Status = "PRICE_REFERENCE_UNAVAILABLE"
            };

            if (bid > 0m && ask > 0m)
            {
                decimal maker = requestedPrice;
                if (maker <= 0m)
                {
                    if (string.Equals(ideaSide, "LONG", StringComparison.OrdinalIgnoreCase))
                        maker = bid;
                    else if (string.Equals(ideaSide, "SHORT", StringComparison.OrdinalIgnoreCase))
                        maker = ask;
                    else
                        maker = (bid + ask) / 2m;
                }
                source.MakerReferencePrice = maker;
                source.EntryReferencePrice = string.Equals(ideaSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? bid : ask;
                source.Source = "LIVE_BOOK";
                source.FallbackReason = "NONE";
                source.Status = "PRICE_REFERENCE_OK";
                return source;
            }

            decimal fallback = FirstPositiveDecimal(requestedPrice,
                FirstPositiveDecimal(session == null ? 0m : session.EntryReferencePrice,
                    FirstPositiveDecimal(session == null ? 0m : session.ExchangeMarkPrice,
                        FirstPositiveDecimal(session == null ? 0m : session.ProofOwnerMarkPrice,
                            FirstPositiveDecimal(session == null ? 0m : session.SignalPrice,
                                FirstPositiveDecimal(session == null ? 0m : session.FinalGatePrice, ResolveReadbackPrice(readback)))))));
            if (fallback > 0m)
            {
                source.MakerReferencePrice = fallback;
                source.EntryReferencePrice = fallback;
                if ((session == null ? 0m : session.ExchangeMarkPrice) > 0m || (session == null ? 0m : session.ProofOwnerMarkPrice) > 0m)
                    source.Source = "MARK_PRICE";
                else if (ResolveReadbackPrice(readback) > 0m)
                    source.Source = "READBACK_OR_KLINE_PRICE";
                else
                    source.Source = "SESSION_REFERENCE_PRICE";
                source.FallbackReason = bid <= 0m && ask <= 0m ? "BOOK_MISSING_USED_SAFE_REFERENCE" : "BOOK_ONE_SIDED_USED_SAFE_REFERENCE";
                source.Status = "PRICE_REFERENCE_OK";
                return source;
            }

            return source;
        }

        private static decimal ClampProbability(decimal value)
        {
            if (value < 0m)
                return 0m;
            if (value > 1m)
                return 1m;
            return value;
        }

        private static decimal BuildDecisionUncertaintyFromReadback(string readback, ExecutionSessionState session)
        {
            decimal sample = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.HistoricalSampleCount),
                ExtractDelimitedValue(readback, ReadbackKeys.HistorySampleCount),
                "0"), 0m);
            decimal confidence = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.Confidence),
                ExtractDelimitedValue(readback, ReadbackKeys.ConfidenceScore),
                session == null ? null : session.EdgeQuality10PassProbabilityHint.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
                "0.5000"), 0.50m);
            decimal uncertainty = 0.25m;
            if (sample < 25m)
                uncertainty += 0.25m;
            if (confidence < 0.60m)
                uncertainty += 0.20m;
            if (SafeText(readback, string.Empty).IndexOf("REAL_EDGE_DECAY", StringComparison.OrdinalIgnoreCase) >= 0
                || SafeText(readback, string.Empty).IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                uncertainty += 0.15m;
            if (SafeText(readback, string.Empty).IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0
                && SafeText(readback, string.Empty).IndexOf("OOS_PASS", StringComparison.OrdinalIgnoreCase) < 0)
                uncertainty += 0.10m;
            return ClampProbability(uncertainty);
        }

        private static string BuildProbabilityBundle(string side, decimal confidence, decimal uncertainty, decimal fullyLoadedNet, decimal mtc, string microVerdict)
        {
            decimal edge = Math.Max(0m, Math.Min(0.22m, Math.Abs(fullyLoadedNet) / 100m));
            decimal mtcBonus = mtc >= 3m ? Math.Min(0.08m, (mtc - 3m) * 0.015m) : 0m;
            decimal microBonus = SafeText(microVerdict, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0 ? 0.025m : 0m;
            decimal adjusted = Math.Max(0m, edge + mtcBonus + microBonus + Math.Max(0m, confidence - 0.50m) * 0.25m - uncertainty * 0.12m);
            string reason = uncertainty >= 0.70m ? "SHRINK_THIN_OR_DIVERGENT_SAMPLE" : "PROBABILITY_ENGINE_V2_CONSERVATIVE";
            if (uncertainty >= 0.70m)
                adjusted = adjusted * 0.35m;
            decimal pUp = 0.50m;
            decimal pDown = 0.50m;
            if (string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase))
            {
                pUp = ClampProbability(0.50m + adjusted);
                pDown = ClampProbability(1m - pUp);
            }
            else if (string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
            {
                pDown = ClampProbability(0.50m + adjusted);
                pUp = ClampProbability(1m - pDown);
            }
            decimal pNoTrade = ClampProbability(Math.Max(0.05m, uncertainty));
            return "P_up=" + pUp.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|P_down=" + pDown.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|P_no_trade=" + pNoTrade.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|probability_source=replay_oos_side_mtc_freshness_micro_calibration"
                + "|probability_shrink_reason=" + reason;
        }


        private static bool IsCanonicalTerminalOpportunityRotation(string decision)
        {
            string safe = FirstNonNone(decision, "NONE");
            return safe.IndexOf("ALL_OOS_REPAIR_TARGETS_DEMOTED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ALL_COST_TARGETS_DEMOTED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("NO_OOS_ELIGIBLE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("NO_COST_ELIGIBLE", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string ResolveProjectedNoTargetBlocker(ExecutionSessionState session)
        {
            if (session == null)
                return "NONE";
            string[] surfaces = new[] {
                SafeText(session.DecisionCardTruth, string.Empty),
                SafeText(session.SurvivorProductReadbackBundle, string.Empty),
                SafeText(session.OosPassMtcProximityBoard, string.Empty),
                SafeText(session.OosNearPassRepairBoard, string.Empty),
                SafeText(session.SideCourtExecutionQueue, string.Empty),
                SafeText(session.AdaptiveHorizonBoard, string.Empty),
                SafeText(session.EvRankingBoard, string.Empty)
            };
            for (int i = 0; i < surfaces.Length; i++)
            {
                string surface = surfaces[i];
                if (string.IsNullOrWhiteSpace(surface))
                    continue;
                string blocker = FirstNonNone(
                    ExtractDelimitedValue(surface, "best_opportunity_blocker"),
                    ExtractDelimitedValue(surface, "final_blocker"),
                    ExtractDelimitedValue(surface, "blocker"),
                    "NONE");
                string decision = FirstNonNone(
                    ExtractDelimitedValue(surface, "opportunity_rotation_decision"),
                    ExtractDelimitedValue(surface, "legal_candidate_race"),
                    "NONE");
                string root = FirstNonNone(
                    ExtractDelimitedValue(surface, "root"),
                    ExtractDelimitedValue(surface, "cycle_demotion_reason"),
                    ExtractDelimitedValue(surface, "cycle_cost_demote_reason"),
                    ExtractDelimitedValue(surface, "cost_repair_path"),
                    string.Empty);
                decimal legal = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(surface, "legal_executable_candidates"),
                    ExtractDelimitedValue(surface, "ready_testnet_edge_count"),
                    "0"), 0m);
                bool costRoot = root.IndexOf("COST_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                    || root.IndexOf("EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase) >= 0
                    || root.IndexOf("WAIT_SPREAD_COMPRESSION", StringComparison.OrdinalIgnoreCase) >= 0;
                if (legal <= 0m && costRoot && IsCanonicalTerminalOpportunityRotation(decision))
                    return RefineNoCostEligibleBlockerFromForensic(session, "NO_COST_ELIGIBLE_CANDIDATE");
                if (legal <= 0m && IsCanonicalNoTargetBlocker(blocker) && IsCanonicalTerminalOpportunityRotation(decision))
                    return blocker;
                if (legal <= 0m && IsCanonicalTerminalOpportunityRotation(decision))
                {
                    if (decision.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                        return RefineNoCostEligibleBlockerFromForensic(session, "NO_COST_ELIGIBLE_CANDIDATE");
                    return "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE";
                }
            }
            return RefineNoCostEligibleBlockerFromForensic(session, "NONE");
        }

        private static string RefineNoCostEligibleBlockerFromForensic(ExecutionSessionState session, string fallbackBlocker)
        {
            string safeFallback = FirstNonNone(fallbackBlocker, "NONE");
            if (!string.Equals(safeFallback, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return safeFallback;
            string exactCostBlocker = BuildCostForensicExactBlocker(session);
            if (IsExactCostGrossBlocker(exactCostBlocker))
                return exactCostBlocker;
            if (!IsCostForensicExecutionReady(session))
                return safeFallback;
            string card = SafeText(session == null ? null : session.DecisionCardTruth, string.Empty);
            string board = SafeText(session == null ? null : session.OosPassMtcProximityBoard, string.Empty);
            string horizonBoard = SafeText(session == null ? null : session.AdaptiveHorizonBoard, string.Empty);
            string evBoard = SafeText(session == null ? null : session.EvRankingBoard, string.Empty);
            string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
            string promotionBlocker = FirstNonNone(
                ExtractDecisionTruthValue(card, "promotion_blocker"),
                ExtractDelimitedValue(horizonBoard, "promotion_blocker"),
                ExtractDelimitedValue(board, "promotion_blocker"),
                ExtractDelimitedValue(evBoard, "promotion_blocker"),
                ExtractDelimitedValue(readback, ReadbackKeys.PromotionBlocker),
                "NONE");
            if (!string.Equals(promotionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return promotionBlocker;
            string oosVerdict = FirstNonNone(
                ExtractDecisionTruthValue(card, "oos_verdict"),
                ExtractDelimitedValue(board, "oos_verdict"),
                ExtractDelimitedValue(board, "oos"),
                ExtractDelimitedValue(readback, ReadbackKeys.OosStatus),
                "NONE");
            if (!IsOosPassForLegal(oosVerdict))
                return "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE";
            return "NO_LEGAL_EXECUTABLE_CANDIDATE";
        }

        private static string BuildCostForensicExactBlocker(ExecutionSessionState session)
        {
            string forensic = SafeText(session == null ? null : session.CostForensicTruth, string.Empty);
            if (string.IsNullOrWhiteSpace(forensic))
                return "NONE";
            string state = FirstNonNone(ExtractDelimitedValue(forensic, "state"), "NONE");
            string unit = FirstNonNone(ExtractDelimitedValue(forensic, "unit_verdict"), "UNKNOWN");
            if (!string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase))
                return "UNIT_COST_MISMATCH";
            if (state.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0
                || state.IndexOf("FOREIGN", StringComparison.OrdinalIgnoreCase) >= 0)
                return "STALE_COST_SOURCE";
            if (state.IndexOf("INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0
                || state.IndexOf("MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0
                || state.IndexOf("CONSTANT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "COST_OBJECT_INCOMPLETE";
            decimal move = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "move_bps"), "0"), 0m);
            decimal totalCost = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "total_cost_bps"), "0"), 0m);
            decimal costGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "cost_gap_bps"), "0"), 0m);
            decimal expectedNet = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "expected_net_bps"), "0"), 0m);
            if (move <= 0m || totalCost <= 0m)
                return "COST_OBJECT_INCOMPLETE";
            if (expectedNet <= 0m)
                return "EXPECTED_MOVE_TOO_SMALL";
            if (costGap <= 0m)
                return "NONE";
            string dominant = BuildCostForensicDominantComponent(forensic);
            return BuildExactCostGrossBlocker("COST_GROSS_GATE_BLOCK", dominant);
        }

        private static string BuildCostForensicDominantComponent(string forensic)
        {
            decimal spread = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "spread_bps"), "0"), 0m);
            decimal fee = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "fee_bps"), "0"), 0m);
            decimal slippage = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "slip_bps"), "0"), 0m);
            decimal depth = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "depth_bps"), "0"), 0m);
            decimal fillRisk = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "fill_risk_bps"), "0"), 0m);
            if (spread >= fee && spread >= slippage && spread >= depth && spread >= fillRisk && spread > 0m)
                return "SPREAD";
            if (depth >= spread && depth >= fee && depth >= slippage && depth >= fillRisk && depth > 0m)
                return "DEPTH";
            if (slippage >= spread && slippage >= fee && slippage >= depth && slippage >= fillRisk && slippage > 0m)
                return "SLIPPAGE";
            if (fillRisk >= spread && fillRisk >= fee && fillRisk >= slippage && fillRisk >= depth && fillRisk > 0m)
                return "DEPTH";
            if (fee > 0m)
                return "FEE";
            return "UNKNOWN";
        }

        private static bool IsCostForensicExecutionReady(ExecutionSessionState session)
        {
            string forensic = SafeText(session == null ? null : session.CostForensicTruth, string.Empty);
            if (string.IsNullOrWhiteSpace(forensic))
                return false;
            decimal move = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "move_bps"), "0"), 0m);
            decimal totalCost = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "total_cost_bps"), "0"), 0m);
            decimal costGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "cost_gap_bps"), "999999"), 999999m);
            decimal expectedNet = ParseDecimal(FirstNonNone(ExtractDelimitedValue(forensic, "expected_net_bps"), "0"), 0m);
            string unit = FirstNonNone(ExtractDelimitedValue(forensic, "unit_verdict"), "UNKNOWN");
            return move > 0m
                && totalCost > 0m
                && costGap <= 0m
                && expectedNet > 0m
                && string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase);
        }


        private static void ApplyTruthNamespaceFields(
            ExecutionSessionState session,
            ref string readback,
            string activeProofTruth,
            string activeSubmitSnapshot,
            string candidateScanTruth,
            string nextParallelTruth,
            string economicPolicyTruth,
            string verdict,
            string decisionCardTruth = null,
            string shadowLearningTruth = null,
            string calibrationTruth = null,
            string microstructureTruth = null,
            string mainnetSimulatorTruth = null,
            string outcomeLabTruth = null,
            string cleanScoreboardTruth = null,
            string noTradeCorrectnessTruth = null,
            string bestMissedOpportunityTruth = null,
            string heavyLoopTruth = null)
        {
            if (session == null)
                return;
            session.ActiveProofTruth = FirstNonNone(activeProofTruth, session.ActiveProofTruth, "NONE");
            session.CandidateScanTruth = FirstNonNone(candidateScanTruth, session.CandidateScanTruth, "NONE");
            session.CandidateScanTruth = Apex.Domains.DecisionKernel.CandidateDecisionKernel.BuildOneKernelTruth(session, session.CandidateScanTruth);
            session.NextParallelTruth = FirstNonNone(nextParallelTruth, session.NextParallelTruth, "NONE");
            session.EconomicPolicyTruth = FirstNonNone(economicPolicyTruth, session.EconomicPolicyTruth, "NONE");
            session.TruthNamespaceVerdict = FirstNonNone(verdict, session.TruthNamespaceVerdict, "UNKNOWN");
            session.DecisionCardTruth = FirstNonNone(decisionCardTruth, session.DecisionCardTruth, "NONE");
            ApplyOneKernelCandidateScanCardProjection(session);
            session.ShadowLearningTruth = FirstNonNone(shadowLearningTruth, session.ShadowLearningTruth, "NONE");
            session.CalibrationTruth = FirstNonNone(calibrationTruth, session.CalibrationTruth, "NONE");
            session.MicrostructureTruth = FirstNonNone(microstructureTruth, session.MicrostructureTruth, "NONE");
            session.MainnetSimulatorTruth = FirstNonNone(mainnetSimulatorTruth, session.MainnetSimulatorTruth, "NONE");
            session.OutcomeLabTruth = FirstNonNone(outcomeLabTruth, session.OutcomeLabTruth, "NONE");
            session.CleanScoreboardTruth = FirstNonNone(cleanScoreboardTruth, session.CleanScoreboardTruth, "NONE");
            session.NoTradeCorrectnessTruth = FirstNonNone(noTradeCorrectnessTruth, session.NoTradeCorrectnessTruth, "NONE");
            session.BestMissedOpportunityTruth = FirstNonNone(bestMissedOpportunityTruth, session.BestMissedOpportunityTruth, "NONE");
            session.HeavyLoopTruth = FirstNonNone(heavyLoopTruth, session.HeavyLoopTruth, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofTruth, session.ActiveProofTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveSubmitSnapshot, session.ActiveSubmitSnapshot);
            readback = SetDelimitedValue(readback, ReadbackKeys.CandidateScanTruth, session.CandidateScanTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelTruth, session.NextParallelTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.EconomicPolicyTruth, session.EconomicPolicyTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.TruthNamespaceVerdict, session.TruthNamespaceVerdict);
            readback = SetDelimitedValue(readback, ReadbackKeys.DecisionCardTruth, session.DecisionCardTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.ShadowLearningTruth, session.ShadowLearningTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.CalibrationTruth, session.CalibrationTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.MicrostructureTruth, session.MicrostructureTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.MainnetSimulatorTruth, session.MainnetSimulatorTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.OutcomeLabTruth, session.OutcomeLabTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.CleanScoreboardTruth, session.CleanScoreboardTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.NoTradeCorrectnessTruth, session.NoTradeCorrectnessTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.BestMissedOpportunityTruth, session.BestMissedOpportunityTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.HeavyLoopTruth, session.HeavyLoopTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.LedgerIntegrityTruth, FirstNonNone(session.LedgerIntegrityTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.NoLegalSlotRankedRejects, FirstNonNone(session.NoLegalSlotRankedRejects, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.NearLegalEdgeTruth, FirstNonNone(session.NearLegalEdgeTruth, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OosPassLowCostBoard, FirstNonNone(session.OosPassLowCostBoard, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OosPassMtcProximityBoard, FirstNonNone(session.OosPassMtcProximityBoard, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.NearLegalCostUnlockBoard, FirstNonNone(session.NearLegalCostUnlockBoard, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LiquidityFirstOosMinerBoard, FirstNonNone(session.LiquidityFirstOosMinerBoard, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.FalseNegativeProbationQueue, FirstNonNone(session.FalseNegativeProbationQueue, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedMoveRealityBoard, FirstNonNone(session.ExpectedMoveRealityBoard, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EventStrengthQueueBoard, FirstNonNone(session.EventStrengthQueueBoard, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OosNearPassQueue, FirstNonNone(session.OosNearPassQueue, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OosNearPassRepairBoard, FirstNonNone(session.OosNearPassRepairBoard, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.SideCourtExecutionQueue, FirstNonNone(session.SideCourtExecutionQueue, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CostCompressionWatchlist, FirstNonNone(session.CostCompressionWatchlist, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OosPassGapBoard, FirstNonNone(session.OosPassGapBoard, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OosFailOutcomeAuditBoard, FirstNonNone(session.OosFailOutcomeAuditBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.MarketRadarBoard, FirstNonNone(session.MarketRadarBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EventTriggerBoard, FirstNonNone(session.EventTriggerBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.BlockerBackoffBoard, FirstNonNone(session.BlockerBackoffBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.AdaptiveHorizonBoard, FirstNonNone(session.AdaptiveHorizonBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.EvRankingBoard, FirstNonNone(session.EvRankingBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OutcomeLearningBoard, FirstNonNone(session.OutcomeLearningBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LiveSymbolAdmissionReason, FirstNonNone(session.LiveSymbolAdmissionReason, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OutcomeLabDueCount, FirstNonNone(session.OutcomeLabDueCount, "0"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OutcomeLabLastResult, FirstNonNone(session.OutcomeLabLastResult, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CleanScoreboardByHorizon, FirstNonNone(session.CleanScoreboardByHorizon, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.HotLegacyNoiseVerdict, FirstNonNone(session.HotLegacyNoiseVerdict, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.FastHeavyLoopHealth, FirstNonNone(session.FastHeavyLoopHealth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PriceSourceTruth, FirstNonNone(session.PriceSourceTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.StaleOwnerTruth, FirstNonNone(session.StaleOwnerTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.LegalSlotDryProofTruth, FirstNonNone(session.LegalSlotDryProofTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.HealthStateTruth, FirstNonNone(session.HealthStateTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.MicrostructureFillTruth, FirstNonNone(session.MicrostructureFillTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.RiskSizingTruth, FirstNonNone(session.RiskSizingTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.CostForensicTruth, FirstNonNone(session.CostForensicTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.MissedOpportunityTruth, FirstNonNone(session.MissedOpportunityTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PreCostAlphaBoard, FirstNonNone(session.PreCostAlphaBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PostCostOpportunityBoard, FirstNonNone(session.PostCostOpportunityBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExpectationCalibrationBoard, FirstNonNone(session.ExpectationCalibrationBoard, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.RejectDistributionTruth, FirstNonNone(session.RejectDistributionTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OosFalseNegativeTruth, FirstNonNone(session.OosFalseNegativeTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PriceScaleSanityTruth, FirstNonNone(session.PriceScaleSanityTruth, "UNKNOWN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.MoneyPrinterReadinessTruth, FirstNonNone(session.MoneyPrinterReadinessTruth, "UNKNOWN"));
        }

        private static void AlignKnownApexPendingEntryOrderReadbackBeforeSave(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string summary = SafeText(session.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER");
            if (string.Equals(summary, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                || summary.IndexOf("OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return;
            if (CountApexEntryOrderSummaryRows(summary) <= 0)
                return;
            RestoreKnownApexPendingEntryOrderTruthFromSummary(session);
        }

        private static void AlignManagedActiveProofReadbackBeforeSave(ExecutionSessionState session)
        {
            if (session != null && !HasKnownApexOpenPositionContract(session))
            {
                AlignKnownApexPendingEntryOrderReadbackBeforeSave(session);
                return;
            }
            if (!HasKnownApexOpenPositionContract(session))
                return;
            string proofSymbol = SafeText(session.ProofOwnerSymbol, "NONE").Trim().ToUpperInvariant();
            if (string.Equals(proofSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(proofSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return;
            string side = string.Equals(SafeText(session.ProofOwnerSide, "LONG"), "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
            string horizon = FirstNonNone(session.ProofOwnerHorizon, ExecutionParams.GetFallbackHorizonLabel());
            string proofEdge = proofSymbol + "_" + side + "_" + horizon;
            string summaryEdges = BuildManagedOpenPositionEdgesFromSummary(session.ExchangeOpenPositionsSummary, horizon, ImmediateParallelMakerSlots);
            string summarySlots = BuildManagedOpenPositionSlotsFromSummary(session.ExchangeOpenPositionsSummary, horizon, ImmediateParallelMakerSlots);
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            int activeSlots = Math.Max(1, session.ActiveProofCount);
            activeSlots = Math.Max(activeSlots, Math.Max(1, session.ExchangeOpenPositionCount));
            int openOrderRows = CountAccountSummaryRows(session.ExchangeAccountOpenOrderSummary);
            int pendingEntryOrderSlots = CountApexEntryOrderSummaryRows(session.ExchangeAccountOpenOrderSummary);
            int managedExitOrderSlots = CountApexExitOrderSummaryRows(session.ExchangeAccountOpenOrderSummary);
            int positionRows = Math.Max(Math.Max(1, session.ExchangeOpenPositionCount), CountAccountSummaryRows(session.ExchangeOpenPositionsSummary));
            int managedSlotCount = Math.Max(positionRows, managedExitOrderSlots) + pendingEntryOrderSlots;
            activeSlots = Math.Max(activeSlots, managedSlotCount);
            if (openOrderRows > session.ExchangeOpenOrderCount)
                session.ExchangeOpenOrderCount = openOrderRows;
            int remainingSlots = Math.Max(0, ImmediateParallelMakerSlots - activeSlots);
            string preservedParallelTargets = FirstNonNone(
                BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),
                ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge),
                "NONE");
            string nextParallelEdge = FirstNonNone(
                session.NextParallelEdge,
                BuildTerminalExecutableEdgeId(FirstParallelPilotTargetRowForSession(session, preservedParallelTargets)),
                BuildTerminalExecutableEdgeId(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge)),
                ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge),
                "NONE");
            string nextParallelSymbol = ExtractTargetSymbol(nextParallelEdge);
            if (IsManagedApexExposureSymbol(session, nextParallelSymbol))
                nextParallelEdge = "NONE";
            bool unmanagedPositionWithoutExit = positionRows > managedExitOrderSlots;
            bool canContinue = CanContinueParallelCycleWithManagedProofExposure(session)
                && remainingSlots > 0
                && !unmanagedPositionWithoutExit
                && !string.Equals(nextParallelEdge, "NONE", StringComparison.OrdinalIgnoreCase)
                && !IsManagedApexExposureSymbol(session, nextParallelSymbol);
            // RETIRED 2026-07-28: see the identical retirement comment on the other managedExposureOverCap
            // site above -- this legacy parallel-proof-pilot cap does not apply to EdgeLibrary-owned
            // positions and was producing a false blocked status. See edge-registry.md / repository guidelines.
            bool managedExposureOverCap = false;
            string activeProofBlocker = managedExposureOverCap
                ? "MANAGED_EXPOSURE_OVER_CAP"
                : (unmanagedPositionWithoutExit
                ? "ACTIVE_PROOF_POSITION_OPEN"
                : (string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                ? "ACTIVE_PROOF_EXIT_ORDER_PENDING"
                : "ACTIVE_PROOF_POSITION_OPEN"));

            session.OwnerSymbol = proofSymbol;
            ApplyActivePositionSideTruth(session, side);
            session.ActiveProofCount = activeSlots;
            session.ActiveProofEdgeId = proofEdge;
            session.ActiveProofEdges = FirstNonNone(summaryEdges, proofEdge);
            session.ProofOwnerEdgeId = proofEdge;
            session.ParallelProofSlots = FirstNonNone(summarySlots, session.ParallelProofSlots, "NONE");
            session.ParallelProofCapacityRemaining = canContinue ? remainingSlots : 0;
            session.ParallelProofBlocker = canContinue ? "NONE" : activeProofBlocker;
            session.NextParallelEdge = canContinue ? nextParallelEdge : "NONE";
            session.ExactBlocker = canContinue ? "NONE" : activeProofBlocker;
            session.ExactNextAction = canContinue ? "RUN_TRUE_PARALLEL_MAKER_SLOT" : (managedExposureOverCap ? "MONITOR_MANAGED_ORDERS" : (string.Equals(activeProofBlocker, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase) ? "MONITOR_EXIT_ORDER" : "MONITOR_OPEN_POSITION"));
            session.PermanentAutonomyState = canContinue ? "PERMANENT_AUTONOMY_RUNNING" : "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
            session.PermanentAutonomyBlocker = session.ExactBlocker;
            session.PermanentAutonomyNextAction = session.ExactNextAction;
            session.PermanentAutonomyRecoveryOwner = session.ExactBlocker;
            session.ProofHydrationState = "PROOF_RUNNING_WITH_REAL_FILL";
            if (string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                session.ExitLifecycleState = "POSITION_MONITORING";
            if (string.Equals(SafeText(session.OpenOrderReconciliationState, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
            if (string.Equals(SafeText(session.ExchangePositionState, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                session.ExchangePositionState = "KNOWN_APEX_POSITION_REHYDRATED_FROM_EXCHANGE_POSITION";
            if (string.Equals(SafeText(session.ExchangePositionReconciliationState, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                session.ExchangePositionReconciliationState = "KNOWN_APEX_POSITION_REHYDRATED_FROM_EXCHANGE_POSITION";
            if (string.Equals(SafeText(session.ExchangeHistoryHydrationState, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                session.ExchangeHistoryHydrationState = "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY";
            if (string.Equals(SafeText(session.ProofMonitorPositionSafety, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                session.ProofMonitorPositionSafety = "POSITION_SAFETY_KNOWN";

            readback = SetDelimitedValue(readback, ReadbackKeys.Target, proofSymbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveTarget, proofSymbol + " " + side + " " + horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
            readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, proofSymbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, activeSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, proofEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, SafeRuntimeToken(session.ActiveProofEdges));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofSlots, SafeRuntimeToken(session.ParallelProofSlots));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, proofEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, proofSymbol);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, side);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, horizon);
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus, SafeText(session.ProofOwnerStatus, "POSITION_ACTIVE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PositionSideTruth, session.PositionSideTruth);
            readback = SetDelimitedValue(readback, ReadbackKeys.DirectionalLifecycle, session.DirectionalLifecycle);
            readback = SetDelimitedValue(readback, ReadbackKeys.CloseAction, session.CloseAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.CloseOrderSide, session.CloseOrderSide);
            readback = SetDelimitedValue(readback, ReadbackKeys.EntryOrderId, session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId, SafeText(session.ProofOwnerEntryOrderId, session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            readback = SetDelimitedValue(readback, ReadbackKeys.TradeProofOpenOrderId, session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.BuyOrderId, session.BuyOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.BuyStatus, SafeText(session.BuyStatus, "FILLED"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, SafeText(session.ProofHydrationState, "PROOF_RUNNING_WITH_REAL_FILL"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, SafeText(session.ExitLifecycleState, "POSITION_MONITORING"));
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "PROOF_RUNNING");
            readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, canContinue ? remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, canContinue ? remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotCapacity, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ConfiguredParallelSlots, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ActiveParallelSlots, activeSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.LatentParallelCapacity, remainingSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, session.ParallelProofBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, canContinue ? nextParallelEdge : "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, canContinue ? preservedParallelTargets : FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets), "NONE"));
            if (canContinue)
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, nextParallelEdge);
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, "EXECUTION_TRIGGER_ACTIVE_PROOF_MONITORING");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetState, "ACTIVE_PROOF_MONITORING");
            readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetBlocker, "NONE");
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionCount, session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary, SafeText(session.ExchangeOpenPositionsSummary, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount, session.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, SafeText(session.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, SafeText(session.ExchangePositionReconciliationState, "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, SafeText(session.ExchangeHistoryHydrationState, "KNOWN_APEX_POSITIONS_REHYDRATED_FROM_HISTORY"));
            readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, SafeText(session.ExchangeHistoryBlocker, "NONE"));
            readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, SafeText(session.OpenOrderReconciliationState, "ACTIVE_PROOF_POSITION_OPEN"));
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.ExactBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.ExactNextAction);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyState, session.PermanentAutonomyState);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, session.PermanentAutonomyBlocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, session.PermanentAutonomyNextAction);
            string activeTruth = BuildActiveProofTruthLine(proofEdge, proofSymbol, side, horizon, SafeText(session.ProofOwnerStatus, "POSITION_ACTIVE"), session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture), SafeText(session.BuyClientOrderId, "NONE"), SafeText(session.BuyStatus, "FILLED"));
            string activeSubmitSnapshot = FirstNonNone(session.ActiveSubmitSnapshot, ExtractDelimitedValue(readback, ReadbackKeys.ActiveSubmitSnapshot), "ACTIVE_ORDER_MISSING_SUBMIT_SNAPSHOT");
            string candidateScanTruth = BuildCandidateScanTruthLine(session, readback);
            string nextParallelTruth = BuildNextParallelTruthLine(remainingSlots, canContinue ? nextParallelEdge : "NONE", session.ParallelProofBlocker);
            string economicPolicyTruth = BuildEconomicPolicyTruthLine(session, readback);
            ApplyTruthNamespaceFields(session, ref readback, activeTruth, activeSubmitSnapshot, candidateScanTruth, nextParallelTruth, economicPolicyTruth, string.Equals(activeSubmitSnapshot, "ACTIVE_ORDER_MISSING_SUBMIT_SNAPSHOT", StringComparison.OrdinalIgnoreCase) ? "ACTIVE_ORDER_MISSING_SUBMIT_SNAPSHOT" : "ACTIVE_PROOF_ISOLATED");
            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
        }

        private static void ApplyActivePositionSideTruth(ExecutionSessionState session, string side)
        {
            if (session == null)
                return;
            bool isShort = string.Equals(SafeText(side, "LONG"), "SHORT", StringComparison.OrdinalIgnoreCase);
            session.PositionSideTruth = isShort ? "SHORT_POSITION" : "LONG_POSITION";
            session.DirectionalLifecycle = isShort ? "SHORT_POSITION_ACTIVE" : "LONG_POSITION_ACTIVE";
            session.OpenAction = isShort ? "SELL_TO_OPEN" : "BUY_TO_OPEN";
            session.CloseAction = isShort ? "BUY_TO_COVER" : "SELL_TO_CLOSE";
            session.OpenOrderSide = isShort ? "SELL" : "BUY";
            session.CloseOrderSide = isShort ? "BUY" : "SELL";
            session.SideParityVerdict = "SIDE_PARITY_OK";
            session.DirectionParityVerdict = "SIDE_ENGINE_FIRST_CLASS";
        }

        private static void ApplyTerminalFlatPositionSideTruth(ExecutionSessionState session)
        {
            if (session == null)
                return;
            session.PositionSideTruth = "NO_POSITION";
            session.DirectionalLifecycle = "PROOF_EVALUATED_POSITION_FLAT";
            session.OpenAction = "NONE";
            session.CloseAction = "NONE";
            session.OpenOrderSide = "NONE";
            session.CloseOrderSide = "NONE";
            session.SideParityVerdict = "SIDE_PARITY_READY_NO_POSITION";
            session.DirectionParityVerdict = "SIDE_ENGINE_FIRST_CLASS";
        }
    }
}
