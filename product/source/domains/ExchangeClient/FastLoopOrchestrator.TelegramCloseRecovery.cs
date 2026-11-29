using System;
using System.Collections.Generic;
using System.IO;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        private void TryRecoverLastClosedTelegramCloseDelivery(
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (paths == null || telegramSend == null)
                return;
            try
            {
                string lastPath = Path.Combine(paths.RuntimeLiveRoot, LastClosedPrimaryFile);
                if (!File.Exists(lastPath))
                    return;
                var last = this.store.ReadJson(lastPath, new ExecutionSessionState());
                if (last == null)
                    return;
                if (last.SellExecutedQty <= 0m || string.IsNullOrWhiteSpace(last.SellFilledAtUtc))
                    return;
                string closeVerdict = SafeText(last.TelegramCloseVerdict, "NONE");
                if (closeVerdict.IndexOf("SENT", StringComparison.OrdinalIgnoreCase) >= 0
                    || closeVerdict.IndexOf("ATTEMPTED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return;
                this.TryRecoverMissedTelegramCloseDelivery(last, paths, routing, botProfile, telegramSend);
                closeVerdict = SafeText(last.TelegramCloseVerdict, "NONE");
                if (closeVerdict.IndexOf("SENT", StringComparison.OrdinalIgnoreCase) >= 0
                    || closeVerdict.IndexOf("ATTEMPTED", StringComparison.OrdinalIgnoreCase) >= 0)
                    this.store.WriteJson(lastPath, last);
                this.TryRecoverLedgerBackedTelegramCloseDelivery(paths, routing, botProfile, telegramSend);
            }
            catch
            {
                // Historical close-notice recovery is non-blocking observability only.
            }
        }

        private void TryRecoverLedgerBackedTelegramCloseDelivery(
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (paths == null || telegramSend == null)
                return;
            try
            {
                string ledgerPath = Path.Combine(paths.RuntimeLiveRoot, EconomicLedgerFile);
                if (!File.Exists(ledgerPath))
                    return;
                string ledger = File.ReadAllText(ledgerPath);
                if (string.IsNullOrWhiteSpace(ledger))
                    return;
                var state = this.store.ReadJson(
                    Path.Combine(paths.RuntimeLiveRoot, "telegram_send_state.json"),
                    new Apex.Domains.ExternalIntegration.TelegramSendState());
                if (state == null || state.RecentDeliveredMessages == null)
                    return;
                var rows = ExtractFlatJsonObjects(ledger);
                int recovered = 0;
                for (int i = rows.Count - 1; i >= 0 && recovered < 5; i--)
                {
                    var close = BuildClosedSessionFromEconomicLedgerRow(rows[i]);
                    if (close == null)
                        continue;
                    if (!HasDeliveredTelegramTradeOpen(state, close.SessionId, close.OwnerSymbol))
                        continue;
                    if (HasDeliveredTelegramTradeClose(state, close.SessionId, close.OwnerSymbol))
                        continue;
                    int beforeDelivered = state.TradeCloseDelivered;
                    int beforeAttempts = state.TradeCloseAttempts;
                    this.TryRecoverMissedTelegramCloseDelivery(close, paths, routing, botProfile, telegramSend);
                    state = this.store.ReadJson(
                        Path.Combine(paths.RuntimeLiveRoot, "telegram_send_state.json"),
                        new Apex.Domains.ExternalIntegration.TelegramSendState());
                    if (state == null)
                        return;
                    if (state.TradeCloseDelivered > beforeDelivered || state.TradeCloseAttempts > beforeAttempts)
                        recovered++;
                }
            }
            catch
            {
                // Ledger-backed close recovery is evidence-only observability.
            }
        }

        private void TryRecoverLifecycleBackedTelegramCloseDelivery(
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,
            UnifiedExchangeClient client)
        {
            if (paths == null || telegramSend == null || client == null)
                return;
            try
            {
                string lifecyclePath = Path.Combine(paths.RuntimeLiveRoot, "session_order_lifecycle_ledger.jsonl");
                if (!File.Exists(lifecyclePath))
                    return;
                string lifecycle = File.ReadAllText(lifecyclePath);
                if (string.IsNullOrWhiteSpace(lifecycle))
                    return;
                var state = this.store.ReadJson(
                    Path.Combine(paths.RuntimeLiveRoot, "telegram_send_state.json"),
                    new Apex.Domains.ExternalIntegration.TelegramSendState());
                if (state == null || state.RecentDeliveredMessages == null)
                    return;

                var rows = ExtractFlatJsonObjects(lifecycle);
                var seenSessions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int recovered = 0;
                for (int i = rows.Count - 1; i >= 0 && recovered < 5; i--)
                {
                    string row = rows[i];
                    string sessionId = ExtractFlatJsonValue(row, "session_id");
                    string symbol = ExtractFlatJsonValue(row, "symbol");
                    if (string.IsNullOrWhiteSpace(sessionId)
                        || string.Equals(sessionId, "NONE", StringComparison.OrdinalIgnoreCase)
                        || string.IsNullOrWhiteSpace(symbol)
                        || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string sessionSymbolKey = sessionId + "|" + symbol;
                    if (!seenSessions.Add(sessionSymbolKey))
                        continue;
                    if (!HasDeliveredTelegramTradeOpen(state, sessionId, symbol))
                        continue;
                    if (HasDeliveredTelegramTradeClose(state, sessionId, symbol))
                        continue;

                    long entryOrderId = ParseLong(ExtractFlatJsonValue(row, "entry_order_id"), 0L);
                    if (entryOrderId <= 0L)
                        continue;
                    string side = FirstNonNone(ExtractFlatJsonValue(row, "side"), "LONG");
                    string horizon = FirstNonNone(ExtractFlatJsonValue(row, "horizon"), "30m");
                    BinanceFuturesPosition position = client.GetFuturesPosition(symbol);
                    if (position != null && position.HasOpenPosition)
                        continue;
                    string allOrdersError;
                    string tradesError;
                    List<BinanceOrderResult> orders = client.GetAllOrders(symbol, 1000, out allOrdersError);
                    List<BinanceUserTradeResult> trades = client.GetUserTrades(symbol, 1000, out tradesError);
                    if (!string.IsNullOrWhiteSpace(allOrdersError) || !string.IsNullOrWhiteSpace(tradesError))
                        continue;
                    ExecutionSessionState close = BuildClosedSessionFromExchangeHistory(sessionId, symbol, side, horizon, entryOrderId, orders, trades);
                    if (close == null)
                        continue;

                    int beforeDelivered = state.TradeCloseDelivered;
                    int beforeAttempts = state.TradeCloseAttempts;
                    this.TryRecoverMissedTelegramCloseDelivery(close, paths, routing, botProfile, telegramSend);
                    state = this.store.ReadJson(
                        Path.Combine(paths.RuntimeLiveRoot, "telegram_send_state.json"),
                        new Apex.Domains.ExternalIntegration.TelegramSendState());
                    if (state == null)
                        return;
                    if (state.TradeCloseDelivered > beforeDelivered || state.TradeCloseAttempts > beforeAttempts)
                        recovered++;
                }
            }
            catch
            {
                // Lifecycle-backed exchange readback recovery is observability only.
            }
        }

        private static ExecutionSessionState BuildClosedSessionFromExchangeHistory(
            string sessionId,
            string symbol,
            string side,
            string horizon,
            long entryOrderId,
            List<BinanceOrderResult> orders,
            List<BinanceUserTradeResult> trades)
        {
            string safeSymbol = SafeText(symbol, "NONE");
            if (string.Equals(safeSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return null;
            BinanceOrderResult entry = FindOrderById(orders, entryOrderId);
            if (entry == null || entry.ExecutedQty <= 0m)
                return null;
            if (!string.Equals(SafeText(entry.Symbol, "NONE"), safeSymbol, StringComparison.OrdinalIgnoreCase))
                return null;
            if (!IsApexEntryClientOrderId(entry.ClientOrderId))
                return null;
            string proofSide = FirstNonNone(side, string.Equals(SafeText(entry.Side, "BUY"), "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG");
            bool closeBuyer = string.Equals(proofSide, "SHORT", StringComparison.OrdinalIgnoreCase);
            decimal closeQty = 0m;
            decimal closeQuote = 0m;
            decimal realized = 0m;
            decimal entryCommission = 0m;
            decimal commission = 0m;
            long closeTimeMs = 0L;
            long entryTimeMs = entry.UpdateTimeMs > 0L ? entry.UpdateTimeMs : entry.TimeMs;
            var closeOrderIds = new HashSet<long>();
            for (int i = 0; orders != null && i < orders.Count; i++)
            {
                BinanceOrderResult order = orders[i];
                if (order == null || order.OrderId == entryOrderId || order.ExecutedQty <= 0m)
                    continue;
                if (!string.Equals(SafeText(order.Symbol, "NONE"), safeSymbol, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!IsApexReduceOnlyExitClientOrderId(order.ClientOrderId))
                    continue;
                if (entryTimeMs > 0L && order.UpdateTimeMs > 0L && order.UpdateTimeMs < entryTimeMs)
                    continue;
                if (closeBuyer && !string.Equals(SafeText(order.Side, "NONE"), "BUY", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!closeBuyer && !string.Equals(SafeText(order.Side, "NONE"), "SELL", StringComparison.OrdinalIgnoreCase))
                    continue;
                closeOrderIds.Add(order.OrderId);
            }
            for (int i = 0; trades != null && i < trades.Count; i++)
            {
                BinanceUserTradeResult trade = trades[i];
                if (trade == null || trade.Qty <= 0m)
                    continue;
                if (!string.Equals(SafeText(trade.Symbol, "NONE"), safeSymbol, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (trade.OrderId == entryOrderId)
                {
                    if (string.Equals(SafeText(trade.CommissionAsset, "NONE"), "USDT", StringComparison.OrdinalIgnoreCase))
                        entryCommission += trade.Commission;
                    continue;
                }
                if (!closeOrderIds.Contains(trade.OrderId))
                    continue;
                bool isCloseSide = closeBuyer ? trade.Buyer : !trade.Buyer;
                if (!isCloseSide)
                    continue;
                closeQty += trade.Qty;
                closeQuote += trade.QuoteQty;
                realized += trade.RealizedPnl;
                if (string.Equals(SafeText(trade.CommissionAsset, "NONE"), "USDT", StringComparison.OrdinalIgnoreCase))
                    commission += trade.Commission;
                if (trade.TimeMs > closeTimeMs)
                    closeTimeMs = trade.TimeMs;
            }
            if (closeQty <= 0m)
                return null;
            decimal entryPrice = entry.ExecutedQty > 0m && entry.CummulativeQuoteQty > 0m ? entry.CummulativeQuoteQty / entry.ExecutedQty : entry.Price;
            decimal closePrice = closeQuote > 0m ? closeQuote / closeQty : 0m;
            if (entryPrice <= 0m || closePrice <= 0m)
                return null;
            string openedAt = BuildUtcFromUnixMilliseconds(entryTimeMs);
            string closedAt = BuildUtcFromUnixMilliseconds(closeTimeMs);
            decimal pnlPct = entryPrice > 0m ? Math.Round(((closePrice - entryPrice) / entryPrice) * 100m, 4) : 0m;
            if (closeBuyer)
                pnlPct = entryPrice > 0m ? Math.Round(((entryPrice - closePrice) / entryPrice) * 100m, 4) : 0m;
            return new ExecutionSessionState
            {
                SessionId = sessionId,
                SessionStatus = "CLOSED",
                OwnerSymbol = safeSymbol,
                LastOpenSymbol = safeSymbol,
                ProofOwnerSymbol = safeSymbol,
                ProofOwnerEdgeId = safeSymbol + "_" + proofSide.ToUpperInvariant() + "_" + horizon,
                ProofOwnerSide = proofSide,
                ProofOwnerHorizon = horizon,
                FinalSideDecision = proofSide,
                BuyOrderId = entry.OrderId,
                EntryOrderId = entry.OrderId,
                TradeProofOpenOrderId = entry.OrderId,
                BuyClientOrderId = SafeText(entry.ClientOrderId, "NONE"),
                BuyAvgPrice = entryPrice,
                BuyExecutedQty = entry.ExecutedQty,
                BuyQuoteQty = entry.CummulativeQuoteQty,
                BuyFilledAtUtc = openedAt,
                SessionStartedAtUtc = openedAt,
                SellAvgPrice = closePrice,
                SellExecutedQty = closeQty,
                SellQuoteQty = closeQuote,
                SellFilledAtUtc = closedAt,
                SessionClosedAtUtc = closedAt,
                RealizedPnlUsdt = realized - entryCommission - commission,
                RealizedPnlPct = pnlPct,
                CloseReason = "EXCHANGE_POSITION_CLOSED",
                CloseOrderSide = closeBuyer ? "BUY" : "SELL",
                OpenOrderSide = closeBuyer ? "SELL" : "BUY",
                ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE",
                ExitLifecycleState = "PROOF_EVALUATED",
                ExchangeReconciliationState = "PROOF_EVALUATED",
                ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED",
                SellStatus = "FILLED",
                PositionSideTruth = "NO_POSITION",
                DirectionalLifecycle = "PROOF_EVALUATED_POSITION_FLAT",
                TradeProofFeeUsdt = entryCommission + commission,
                TradeProofEntryFillPrice = entryPrice,
                TradeProofFilledQuantity = entry.ExecutedQty,
                TradeProofCloseOrderId = ResolveLatestOrderId(closeOrderIds),
                TradeProofLedgerRef = "session_order_lifecycle_ledger.jsonl#" + sessionId,
                TelegramCloseVerdict = "NONE"
            };
        }

        private static BinanceOrderResult FindOrderById(List<BinanceOrderResult> orders, long orderId)
        {
            if (orders == null || orderId <= 0L)
                return null;
            for (int i = 0; i < orders.Count; i++)
            {
                BinanceOrderResult order = orders[i];
                if (order != null && order.OrderId == orderId)
                    return order;
            }
            return null;
        }

        private static long ResolveLatestOrderId(HashSet<long> orderIds)
        {
            if (orderIds == null || orderIds.Count == 0)
                return 0L;
            long latest = 0L;
            foreach (long id in orderIds)
            {
                if (id > latest)
                    latest = id;
            }
            return latest;
        }

        private static ExecutionSessionState BuildClosedSessionFromEconomicLedgerRow(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;
            string sessionId = ExtractFlatJsonValue(json, "SessionId");
            string symbol = ExtractFlatJsonValue(json, "OwnerSymbol");
            if (string.IsNullOrWhiteSpace(sessionId)
                || string.Equals(sessionId, "NONE", StringComparison.OrdinalIgnoreCase)
                || sessionId.StartsWith("RECOVERED-CLOSE-", StringComparison.OrdinalIgnoreCase))
                return null;
            if (string.IsNullOrWhiteSpace(symbol) || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return null;
            decimal entry = ParseDecimal(ExtractFlatJsonValue(json, "EntryPrice"), 0m);
            decimal exit = ParseDecimal(ExtractFlatJsonValue(json, "ExitPrice"), 0m);
            decimal entryQty = ParseDecimal(ExtractFlatJsonValue(json, "EntryQty"), 0m);
            decimal exitQty = ParseDecimal(ExtractFlatJsonValue(json, "ExitQty"), 0m);
            if (entry <= 0m || exit <= 0m || exitQty <= 0m)
                return null;
            string closeReason = FirstNonNone(ExtractFlatJsonValue(json, "CloseReason"), "EXCHANGE_POSITION_CLOSED");
            if (string.Equals(closeReason, "NONE", StringComparison.OrdinalIgnoreCase))
                return null;
            string closedAt = FirstNonNone(
                ExtractFlatJsonValue(json, "ClosedAtUtc"),
                ExtractFlatJsonValue(json, "RecordedAtUtc"),
                DateTime.UtcNow.ToString("O"));
            string finalSide = FirstNonNone(ExtractFlatJsonValue(json, "FinalSideDecision"), "LONG");
            string closeSide = string.Equals(finalSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL";
            return new ExecutionSessionState
            {
                SessionId = sessionId,
                SessionStatus = "CLOSED",
                OwnerSymbol = symbol,
                LastOpenSymbol = symbol,
                ProofOwnerSymbol = symbol,
                ProofOwnerEdgeId = symbol + "_" + finalSide.ToUpperInvariant(),
                ProofOwnerSide = finalSide,
                FinalSideDecision = finalSide,
                BuyAvgPrice = entry,
                SellAvgPrice = exit,
                BuyExecutedQty = entryQty,
                SellExecutedQty = exitQty,
                SellFilledAtUtc = closedAt,
                SellPlacedAtUtc = closedAt,
                SessionClosedAtUtc = closedAt,
                RealizedPnlUsdt = ParseDecimal(ExtractFlatJsonValue(json, "RealizedPnlUsdt"), 0m),
                RealizedPnlPct = ParseDecimal(ExtractFlatJsonValue(json, "RealizedPnlPct"), 0m),
                CloseReason = closeReason,
                CloseOrderSide = closeSide,
                OpenOrderSide = string.Equals(finalSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SELL" : "BUY",
                ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE",
                ExitLifecycleState = "PROOF_EVALUATED",
                ExchangeReconciliationState = "PROOF_EVALUATED",
                ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED",
                SellStatus = "FILLED",
                PositionSideTruth = "NO_POSITION",
                DirectionalLifecycle = "PROOF_EVALUATED_POSITION_FLAT",
                PeakFavorableUnrealizedPct = ParseDecimal(ExtractFlatJsonValue(json, "PeakFavorableUnrealizedPct"), 0m)
            };
        }

        private static List<string> ExtractFlatJsonObjects(string text)
        {
            var rows = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
                return rows;
            int depth = 0;
            int start = -1;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (c == '\\')
                    {
                        escaped = true;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    continue;
                }
                if (c == '{')
                {
                    if (depth == 0)
                        start = i;
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0 && start >= 0)
                    {
                        rows.Add(text.Substring(start, i - start + 1));
                        start = -1;
                    }
                    if (depth < 0)
                        depth = 0;
                }
            }
            return rows;
        }

        private static bool HasDeliveredTelegramTradeOpen(Apex.Domains.ExternalIntegration.TelegramSendState state, string sessionId, string symbol)
        {
            if (state == null || state.RecentDeliveredMessages == null)
                return false;
            string safeSession = SafeText(sessionId, "NONE");
            string safeSymbol = SafeText(symbol, "UNKNOWN");
            for (int i = state.RecentDeliveredMessages.Count - 1; i >= 0; i--)
            {
                var record = state.RecentDeliveredMessages[i];
                if (record == null)
                    continue;
                if (!string.Equals(SafeText(record.MessageType, "NONE"), "TRADE_OPEN", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!TelegramTradeSessionMatches(SafeText(record.SessionId, "NONE"), safeSession))
                    continue;
                if (!string.Equals(SafeText(record.Outcome, "NONE"), "DELIVERED", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (SafeText(record.Preview, string.Empty).IndexOf(safeSymbol, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static bool HasDeliveredTelegramTradeClose(Apex.Domains.ExternalIntegration.TelegramSendState state, string sessionId, string symbol)
        {
            if (state == null || state.RecentDeliveredMessages == null)
                return false;
            string safeSession = SafeText(sessionId, "NONE");
            string safeSymbol = SafeText(symbol, "UNKNOWN");
            for (int i = state.RecentDeliveredMessages.Count - 1; i >= 0; i--)
            {
                var record = state.RecentDeliveredMessages[i];
                if (record == null)
                    continue;
                if (!string.Equals(SafeText(record.MessageType, "NONE"), "TRADE_CLOSE", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!TelegramTradeSessionMatches(SafeText(record.SessionId, "NONE"), safeSession))
                    continue;
                if (string.Equals(SafeText(record.Outcome, "NONE"), "DELIVERED", StringComparison.OrdinalIgnoreCase))
                {
                    if (SafeText(record.Preview, string.Empty).IndexOf(safeSymbol, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            return false;
        }

        private static bool TelegramTradeSessionMatches(string deliveredSessionId, string expectedSessionId)
        {
            string delivered = SafeText(deliveredSessionId, "NONE");
            string expected = SafeText(expectedSessionId, "NONE");
            if (string.Equals(delivered, expected, StringComparison.OrdinalIgnoreCase))
                return true;
            int colon = expected.IndexOf(':');
            if (colon > 0)
            {
                string expectedBase = expected.Substring(0, colon);
                if (string.Equals(delivered, expectedBase, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            int deliveredColon = delivered.IndexOf(':');
            if (deliveredColon > 0)
            {
                string deliveredBase = delivered.Substring(0, deliveredColon);
                if (string.Equals(deliveredBase, expected, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
