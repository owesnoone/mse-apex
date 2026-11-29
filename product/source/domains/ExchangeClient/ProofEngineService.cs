using System;
using System.Collections.Generic;
using Apex.Contracts;

namespace Apex.Domains.ExchangeClient
{
    public sealed class ProofEngineService
    {
        private static int ImmediateParallelMakerSlots { get { return LocalL2BookMirror.Instance.MaxParallelSlots; } }

        public void MonitorOpenProof(ExecutionSessionState session, UnifiedExchangeClient client)
        {
            if (session == null)
                return;

            long orderId = ResolveOrderId(session);
            if (orderId <= 0L)
                return;

            string symbol = ResolveSymbol(session);
            if (IsNone(symbol))
            {
                MarkQueryFailed(session, "EXCHANGE_PROOF_QUERY_FAILED_CODED: missing proof symbol");
                return;
            }

            if (client == null)
            {
                MarkQueryFailed(session, "EXCHANGE_PROOF_QUERY_FAILED_CODED: client unavailable");
                return;
            }

            BinanceOrderResult order = client.QueryOrder(symbol, orderId);
            if (order == null || !order.Success || order.OrderId <= 0L)
            {
                string err = order == null ? "NULL_ORDER_RESULT" : Safe(order.Error, Safe(order.ErrorClass, "UNKNOWN"));
                BinanceOrderResult recoveredOrder;
                string recoveryError = null;
                if (IsOrderNotFound(err) && TryRecoverEntryOrderByClientId(session, client, symbol, out recoveredOrder, out recoveryError))
                {
                    order = recoveredOrder;
                    ApplyRecoveredEntryOrderIdentity(session, order);
                }
                else
                {
                    string failure = string.IsNullOrWhiteSpace(recoveryError)
                        ? "EXCHANGE_PROOF_QUERY_FAILED_CODED: order query failed " + err
                        : "EXCHANGE_PROOF_QUERY_FAILED_CODED: order query failed " + err + "|entry_recovery=" + recoveryError;
                    MarkQueryFailed(session, failure, ResolveOrderQueryOwner(session, err), "POSITION_SAFETY_UNKNOWN");
                    return;
                }
            }

            long staleExitOrderId = ResolveStaleExitOrderId(session);
            BinanceOrderResult staleExitOrder = null;
            string staleExitError = null;
            bool missingExitOrder = false;
            if (staleExitOrderId > 0L && staleExitOrderId != order.OrderId)
            {
                staleExitOrder = client.QueryOrder(symbol, staleExitOrderId);
                if (staleExitOrder == null || !staleExitOrder.Success)
                {
                    staleExitError = staleExitOrder == null ? "NULL_STALE_EXIT_ORDER_RESULT" : Safe(staleExitOrder.Error, Safe(staleExitOrder.ErrorClass, "UNKNOWN"));
                    missingExitOrder = IsOrderNotFound(staleExitError);
                    if (!missingExitOrder)
                    {
                        MarkQueryFailed(session, "EXIT_ORDER_QUERY_FAILED: stale exit query failed " + staleExitError, ResolveFailureOwner(session, "EXIT_ORDER_QUERY_FAILED: " + staleExitError), "POSITION_SAFETY_UNKNOWN");
                        return;
                    }
                }
                else if (IsHistoricalExitBeforeEntry(staleExitOrder, order))
                {
                    ClearHistoricalExitReference(session, staleExitOrder);
                    staleExitOrderId = 0L;
                    staleExitOrder = null;
                    missingExitOrder = false;
                    staleExitError = null;
                }
            }

            long activeExitOrderId = session.ActiveExitOrderId;
            BinanceOrderResult activeExitOrder = null;
            if (activeExitOrderId > 0L && activeExitOrderId != order.OrderId && activeExitOrderId != staleExitOrderId)
            {
                activeExitOrder = client.QueryOrder(symbol, activeExitOrderId);
                if (activeExitOrder == null || !activeExitOrder.Success)
                {
                    string activeErr = activeExitOrder == null ? "NULL_ACTIVE_EXIT_ORDER_RESULT" : Safe(activeExitOrder.Error, Safe(activeExitOrder.ErrorClass, "UNKNOWN"));
                    MarkQueryFailed(session, "EXIT_ORDER_QUERY_FAILED: active exit query failed " + activeErr, ResolveFailureOwner(session, "EXIT_ORDER_QUERY_FAILED: " + activeErr), "POSITION_SAFETY_UNKNOWN");
                    return;
                }
            }

            string openOrdersError;
            List<BinanceOrderResult> openOrders = client.GetOpenOrders(symbol, out openOrdersError);
            BinanceFuturesPosition position = client.GetFuturesPosition(symbol);
            string tradesError;
            List<BinanceUserTradeResult> trades = client.GetUserTrades(symbol, orderId, out tradesError);
            string allOrdersError;
            List<BinanceOrderResult> allOrders = client.GetAllOrders(symbol, 20, out allOrdersError);
            string allTradesError;
            List<BinanceUserTradeResult> allTrades = client.GetUserTrades(symbol, 50, out allTradesError);

            bool positionOk = position != null && string.IsNullOrWhiteSpace(position.Error);
            bool hasOpenPosition = positionOk && position.HasOpenPosition;
            if (!positionOk)
            {
                string positionError = position == null ? "NULL_POSITION_RESULT" : Safe(position.Error, "POSITION_QUERY_FAILED");
                MarkQueryFailed(session, "POSITION_QUERY_FAILED: " + positionError, "POSITION_QUERY_FAILED", "POSITION_SAFETY_UNKNOWN");
                return;
            }
            if (!string.IsNullOrWhiteSpace(openOrdersError))
            {
                MarkQueryFailed(session, "OPEN_ORDERS_QUERY_FAILED: " + openOrdersError, "OPEN_ORDERS_QUERY_FAILED", hasOpenPosition ? "POSITION_SAFETY_KNOWN" : "POSITION_FLAT_CONFIRMED");
                return;
            }
            if (!string.IsNullOrWhiteSpace(tradesError))
            {
                MarkQueryFailed(session, "USER_TRADES_QUERY_FAILED: " + tradesError, "USER_TRADES_QUERY_FAILED", hasOpenPosition ? "POSITION_SAFETY_KNOWN" : "POSITION_FLAT_CONFIRMED");
                return;
            }
            if (!string.IsNullOrWhiteSpace(allOrdersError))
            {
                MarkQueryFailed(session, "EXIT_ORDER_QUERY_FAILED: " + allOrdersError, "EXIT_ORDER_QUERY_FAILED", hasOpenPosition ? "POSITION_SAFETY_KNOWN" : "POSITION_FLAT_CONFIRMED");
                return;
            }
            if (!string.IsNullOrWhiteSpace(allTradesError))
            {
                MarkQueryFailed(session, "USER_TRADES_QUERY_FAILED: " + allTradesError, "USER_TRADES_QUERY_FAILED", hasOpenPosition ? "POSITION_SAFETY_KNOWN" : "POSITION_FLAT_CONFIRMED");
                return;
            }

            bool filled = IsFilled(order.Status);
            if (!filled && !hasOpenPosition)
            {
                string status = Safe(order.Status, "NONE");
                if (string.Equals(status, "CANCELED", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(status, "EXPIRED", StringComparison.OrdinalIgnoreCase))
                {
                    session.EntryRootCause = "ENTRY_FAIL_CANCELED_OR_EXPIRED";
                    session.ProofVerdict = "PROOF_FAIL_ENTRY";
                    session.SessionStatus = "CLOSED";
                    session.ActiveProofCount = 0;
                    session.ActiveProofEdges = "NONE";
                    session.EvaluatedProofCount = 1;
                    session.ParallelProofCapacityRemaining = ImmediateParallelMakerSlots;
                    session.ParallelProofBlocker = "NONE";
                    session.ProofScoreDelta = -0.1500m;
                    session.ConfidenceDelta = -0.1000m;
                    session.RiskDelta = 0.1500m;
                    session.FamilyStatus = "PROOF_FAIL_ENTRY_FAMILY_COOLDOWN";
                    session.FamilyCapState = "FAILED_FAMILY_COOLDOWN_ACTIVE";
                    session.NextFamilyAction = "RUN_CAPPED_PARALLEL_PROOF";
                    session.AllocationChange = "REDUCE_SIZE_AND_ROTATE_FROM_FAILED_FAMILY";
                    session.ExchangeOpenPositionCount = 0;
                    session.ExchangeOpenPositionsSummary = "NONE";
                    session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
                    session.ExchangePositionState = "NO_OPEN_EXCHANGE_POSITION";
                    session.ExchangeOpenOrderCount = 0;
                    session.OpenOrderIds = "NONE";
                    session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
                    session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
                    session.ExchangeHistoryHydrationState = "PROOF_EVALUATED";
                    session.ExchangeHistoryBlocker = "NONE";
                    session.ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE";
                    session.ExchangeReconciliationState = "PROOF_EVALUATED";
                    session.ExitLifecycleState = "PROOF_EVALUATED";
                    session.ExitEligibilityState = "PROOF_EVALUATED";
                    session.BuyOrderId = order.OrderId;
                    session.BuyClientOrderId = Safe(order.ClientOrderId, session.BuyClientOrderId);
                    session.BuyStatus = status;
                    session.BuyExecutedQty = 0m;
                    session.BuyAvgPrice = 0m;
                    session.BuyQuoteQty = 0m;
                    ClearProofMonitorQueryFields(session, false);
                    return;
                }

                MarkQueryFailed(session, "EXCHANGE_ORDER_QUERY_FAILED: order not filled and no position", "EXCHANGE_ORDER_QUERY_FAILED", "POSITION_FLAT_CONFIRMED");
                return;
            }


            decimal filledQty = order.ExecutedQty;
            decimal quoteQty = order.CummulativeQuoteQty;
            decimal fillPrice = order.Price;
            decimal commission = 0m;
            long fillTimeMs = order.UpdateTimeMs;
            if (trades != null)
            {
                for (int i = 0; i < trades.Count; i++)
                {
                    BinanceUserTradeResult trade = trades[i];
                    if (trade == null)
                        continue;
                    if (trade.Qty > 0m)
                        filledQty = Math.Max(filledQty, trade.Qty);
                    if (trade.QuoteQty > 0m)
                        quoteQty = Math.Max(quoteQty, trade.QuoteQty);
                    if (trade.Price > 0m)
                        fillPrice = trade.Price;
                    if (string.Equals(trade.CommissionAsset, "USDT", StringComparison.OrdinalIgnoreCase))
                        commission += trade.Commission;
                    if (trade.TimeMs > fillTimeMs)
                        fillTimeMs = trade.TimeMs;
                }
            }
            if (fillPrice <= 0m && filledQty > 0m && quoteQty > 0m)
                fillPrice = quoteQty / filledQty;
            if (quoteQty <= 0m && filledQty > 0m && fillPrice > 0m)
                quoteQty = filledQty * fillPrice;

            long ladderOrderId2 = ResolveLadderOrderId2(order.ClientOrderId, allOrders, session.SurvivorProductReadbackBundle);
            if (ladderOrderId2 > 0L)
            {
                BinanceOrderResult order2 = client.QueryOrder(symbol, ladderOrderId2);
                if (order2 == null || !order2.Success || order2.OrderId <= 0L)
                {
                    string err2 = order2 == null ? "NULL_ORDER_RESULT" : Safe(order2.Error, Safe(order2.ErrorClass, "UNKNOWN"));
                    MarkQueryFailed(session, "EXCHANGE_PROOF_QUERY_FAILED_CODED: secondary order query failed " + err2, ResolveOrderQueryOwner(session, err2), "POSITION_SAFETY_UNKNOWN");
                    return;
                }
                string trades2Error;
                List<BinanceUserTradeResult> trades2 = client.GetUserTrades(symbol, ladderOrderId2, out trades2Error);
                if (!string.IsNullOrWhiteSpace(trades2Error))
                {
                    MarkQueryFailed(session, "USER_TRADES_QUERY_FAILED: " + trades2Error, "USER_TRADES_QUERY_FAILED", hasOpenPosition ? "POSITION_SAFETY_KNOWN" : "POSITION_FLAT_CONFIRMED");
                    return;
                }
                decimal filledQty2 = order2.ExecutedQty;
                decimal quoteQty2 = order2.CummulativeQuoteQty;
                decimal fillPrice2 = order2.Price;
                decimal commission2 = 0m;
                long fillTimeMs2 = order2.UpdateTimeMs;
                if (trades2 != null)
                {
                    for (int i = 0; i < trades2.Count; i++)
                    {
                        BinanceUserTradeResult trade2 = trades2[i];
                        if (trade2 == null)
                            continue;
                        if (trade2.Qty > 0m)
                            filledQty2 = Math.Max(filledQty2, trade2.Qty);
                        if (trade2.QuoteQty > 0m)
                            quoteQty2 = Math.Max(quoteQty2, trade2.QuoteQty);
                        if (trade2.Price > 0m)
                            fillPrice2 = trade2.Price;
                        if (string.Equals(trade2.CommissionAsset, "USDT", StringComparison.OrdinalIgnoreCase))
                            commission2 += trade2.Commission;
                        if (trade2.TimeMs > fillTimeMs2)
                            fillTimeMs2 = trade2.TimeMs;
                    }
                }
                if (fillPrice2 <= 0m && filledQty2 > 0m && quoteQty2 > 0m)
                    fillPrice2 = quoteQty2 / filledQty2;
                if (quoteQty2 <= 0m && filledQty2 > 0m && fillPrice2 > 0m)
                    quoteQty2 = filledQty2 * fillPrice2;

                filledQty += filledQty2;
                quoteQty += quoteQty2;
                commission += commission2;
                if (fillTimeMs2 > fillTimeMs)
                    fillTimeMs = fillTimeMs2;
                if (filledQty > 0m)
                    fillPrice = quoteQty / filledQty;
            }

            string orderSide = Safe(order.Side, Safe(session.OpenOrderSide, "BUY")).ToUpperInvariant();
            string proofSide = string.Equals(orderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
            string fillUtc = BuildUtcFromUnixMilliseconds(fillTimeMs);
            decimal mark = positionOk ? position.MarkPrice : 0m;
            decimal last = 0m;
            BinancePriceResult lastResult = client.GetCurrentPrice(symbol);
            if (lastResult != null && lastResult.Success && lastResult.Price > 0m)
                last = lastResult.Price;
            decimal unrealized = positionOk ? position.UnrealizedProfit : 0m;
            decimal lastPriceUnrealized = positionOk && last > 0m && fillPrice > 0m
                ? (last - fillPrice) * position.PositionAmt
                : unrealized;
            decimal currentNet = lastPriceUnrealized - commission;

            session.OwnerSymbol = symbol;
            session.ProofOwnerSymbol = symbol;
            session.ProofOwnerSide = proofSide;
            if (string.IsNullOrWhiteSpace(session.ProofOwnerHorizon) || IsNone(session.ProofOwnerHorizon))
                session.ProofOwnerHorizon = Apex.Domains.DecisionKernel.ExecutionParams.GetFallbackHorizonLabel();
            session.ActiveProofEdgeId = symbol + "_" + proofSide + "_" + session.ProofOwnerHorizon;
            session.OpenOrderSide = orderSide;
            session.CloseOrderSide = string.Equals(orderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL";
            session.PositionSideTruth = string.Equals(proofSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT_POSITION" : "LONG_POSITION";
            session.DirectionalLifecycle = string.Equals(proofSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT_POSITION_ACTIVE" : "LONG_POSITION_ACTIVE";

            session.BuyOrderId = order.OrderId;
            session.BuyClientOrderId = Safe(order.ClientOrderId, session.BuyClientOrderId);
            session.BuyStatus = Safe(order.Status, "FILLED");
            session.BuyExecutedQty = filledQty;
            session.BuyAvgPrice = fillPrice;
            session.BuyQuoteQty = quoteQty;
            if (string.IsNullOrWhiteSpace(session.BuyPlacedAtUtc))
                session.BuyPlacedAtUtc = fillUtc;
            session.BuyFilledAtUtc = Safe(fillUtc, session.BuyFilledAtUtc);

            session.TradeProofOpenOrderId = order.OrderId;
            session.TradeProofEntryFillPrice = fillPrice;
            session.TradeProofFilledQuantity = filledQty;
            session.TradeProofFeeUsdt = commission;
            session.ExchangeOrderStatus = Safe(order.Status, "FILLED");
            session.ExchangeFillPrice = fillPrice;
            session.ExchangeFilledQty = filledQty;
            session.ExchangeCommission = commission;
            session.ExchangePositionAmt = positionOk ? position.PositionAmt : 0m;
            session.ExchangeEntryPrice = positionOk ? position.EntryPrice : fillPrice;
            session.ExchangeMarkPrice = mark;
            session.ExchangeUnrealizedPnl = lastPriceUnrealized;
            session.ExchangeLeverage = positionOk ? position.Leverage : 0;
            session.CurrentUnrealizedNet = currentNet;
            session.ExpectedNetAtSubmit = session.TradeProofExpectedFullyLoadedPnlUsdt;
            session.ExpectedNetAtPromotion = session.ExpectedFullyLoadedPnlUsdt;
            session.RealizedVsExpected = currentNet - session.ExpectedNetAtSubmit;
            session.HoldingSeconds = BuildAgeSecondsFromUtc(session.BuyFilledAtUtc);
            session.Mfe = session.Mfe == 0m ? Math.Max(0m, currentNet) : Math.Max(session.Mfe, currentNet);
            session.Mae = session.Mae == 0m ? Math.Min(0m, currentNet) : Math.Min(session.Mae, currentNet);
            session.ActiveProofCount = 1;
            session.ActiveProofEdges = session.ActiveProofEdgeId;
            session.EvaluatedProofCount = 0;
            session.ParallelProofCapacityRemaining = BuildParallelCapacityRemainingAfterActiveProof(session.ActiveProofCount);
            session.ParallelProofBlocker = "NONE";
            session.CorrelationCapState = "ACTIVE_PROOF_CORRELATION_CAP_ENFORCED";
            session.FamilyCapState = "ACTIVE_PROOF_FAMILY_CAP_ENFORCED";
            session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ACTIVE";
            session.ProofHealthState = BuildProofHealth(positionOk, hasOpenPosition, openOrders, openOrdersError, tradesError);
            ClearProofMonitorQueryFields(session, hasOpenPosition);
            session.ExitEligibilityState = hasOpenPosition ? "POSITION_MONITORING" : "PROOF_READY_TO_EVALUATE";
            session.OpenProofOrderCount = openOrders == null ? 0 : openOrders.Count;
            session.ExchangeQueryError = FirstNonEmpty(openOrdersError, tradesError, "NONE");
            session.ProofScoreDelta = 0m;
            session.ConfidenceDelta = 0m;
            session.RiskDelta = 0m;
            session.FamilyStatus = "PROOF_RUNNING";
            session.NextFamilyAction = hasOpenPosition ? "MONITOR_OPEN_POSITION" : "EVALUATE_PROOF";
            session.AllocationChange = "UNCHANGED_UNTIL_PROOF_VERDICT";

            if (!hasOpenPosition)
                ApplyClosedProof(session, order, allOrders, allTrades, allOrdersError, allTradesError, commission, currentNet);

            if (missingExitOrder && hasOpenPosition)
            {
                string safety = BuildPositionSafety(session, position, openOrders);
                MarkQueryFailed(session, "EXIT_ORDER_QUERY_FAILED: stale exit query failed " + staleExitError, "EXIT_ORDER_QUERY_FAILED", safety);
                return;
            }

            if (missingExitOrder && !hasOpenPosition && session.TradeProofCloseOrderId <= 0L)
            {
                MarkQueryFailed(session, "USER_TRADES_QUERY_FAILED: close data unavailable after stale exit " + staleExitError, "USER_TRADES_QUERY_FAILED", "POSITION_FLAT_CONFIRMED");
                return;
            }

            if (activeExitOrder != null && IsFilled(activeExitOrder.Status) && !hasOpenPosition)
                ApplyClosedProof(session, order, new List<BinanceOrderResult> { activeExitOrder }, allTrades, allOrdersError, allTradesError, commission, currentNet);

            bool terminalEvaluated = !hasOpenPosition
                && (string.Equals(Safe(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Safe(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase));
            session.SessionStatus = hasOpenPosition ? "POSITION_ACTIVE" : "CLOSED";
            session.ExchangeReconciliationState = hasOpenPosition ? "PROOF_RUNNING_WITH_REAL_FILL" : (terminalEvaluated ? "PROOF_EVALUATED" : "PROOF_READY_TO_EVALUATE");
            session.ExactBlocker = "NONE";
            session.ExactNextAction = hasOpenPosition ? "MONITOR_OPEN_POSITION" : FirstNonEmpty(session.NextFamilyAction, terminalEvaluated ? "RUN_CAPPED_PARALLEL_PROOF" : "EVALUATE_PROOF");
            session.LastOpenSymbol = symbol;
        }

        private static int BuildParallelCapacityRemainingAfterActiveProof(int activeProofCount)
        {
            return Math.Max(0, ImmediateParallelMakerSlots - Math.Max(1, activeProofCount));
        }

        private static void ApplyClosedProof(ExecutionSessionState session, BinanceOrderResult entryOrder, List<BinanceOrderResult> allOrders, List<BinanceUserTradeResult> allTrades, string allOrdersError, string allTradesError, decimal entryCommission, decimal currentNet)
        {
            if (session == null || string.Equals(session.ExitLifecycleState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                return;
            BinanceOrderResult closeOrder = FindCloseOrder(entryOrder, allOrders);
            decimal closeQty;
            decimal closePrice;
            decimal closeQuote;
            decimal closeCommission;
            decimal realizedPnl;
            long closeTimeMs;
            long ladderOrderId2 = ResolveLadderOrderId2(entryOrder.ClientOrderId, allOrders, session.SurvivorProductReadbackBundle);
            AccumulateCloseTradeEvidence(entryOrder, closeOrder, allTrades, ladderOrderId2, allOrders, out closeQty, out closePrice, out closeQuote, out closeCommission, out realizedPnl, out closeTimeMs);
            if (closeQty <= 0m && closeOrder != null)
                closeQty = closeOrder.ExecutedQty;
            if (closePrice <= 0m && closeOrder != null)
                closePrice = closeOrder.Price;
            if (closeQuote <= 0m && closeOrder != null)
                closeQuote = closeOrder.CummulativeQuoteQty;
            if (closeTimeMs <= 0L && closeOrder != null)
                closeTimeMs = closeOrder.UpdateTimeMs;

            if (closeOrder != null && closeOrder.OrderId > 0L)
                session.TradeProofCloseOrderId = closeOrder.OrderId;
            if (session.TradeProofCloseOrderId > 0L)
                session.SellOrderId = session.TradeProofCloseOrderId;
            if (closeQty > 0m)
                session.SellExecutedQty = closeQty;
            if (closePrice > 0m)
                session.SellAvgPrice = closePrice;
            if (closeQuote > 0m)
                session.SellQuoteQty = closeQuote;
            session.SellStatus = session.TradeProofCloseOrderId > 0L ? "FILLED" : "UNKNOWN";
            if (closeTimeMs > 0L)
                session.SellFilledAtUtc = BuildUtcFromUnixMilliseconds(closeTimeMs);
            if (string.IsNullOrWhiteSpace(session.SellPlacedAtUtc))
                session.SellPlacedAtUtc = session.SellFilledAtUtc;

            session.RealizedPnlUsdt = realizedPnl - entryCommission - closeCommission;
            session.RealizedVsExpected = session.RealizedPnlUsdt - session.ExpectedNetAtSubmit;
            session.CurrentUnrealizedNet = session.RealizedPnlUsdt;
            session.ExchangePositionAmt = 0m;
            session.ExchangeUnrealizedPnl = 0m;
            bool hasSpecificCloseReason = !string.IsNullOrWhiteSpace(session.CloseReason) && !string.Equals(session.CloseReason, "NONE", StringComparison.OrdinalIgnoreCase);
            if (!hasSpecificCloseReason)
            {
                session.CloseReason = session.TradeProofCloseOrderId > 0L ? "EXCHANGE_POSITION_CLOSED" : "EXCHANGE_POSITION_FLAT_CLOSE_ORDER_NOT_FOUND";
            }
            session.ExitEligibilityState = session.TradeProofCloseOrderId > 0L ? "PROOF_EVALUATED" : "BLOCKED_BY_EXACT_OWNER";
            session.ProofHealthState = session.TradeProofCloseOrderId > 0L ? "PROOF_HEALTH_EVALUATED" : "PROOF_HEALTH_BLOCKED_CLOSE_ORDER_MISSING";
            session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_CLOSED_POSITION";
            session.ProofHydrationState = session.TradeProofCloseOrderId > 0L ? "PROOF_EVALUATED_NOT_ACTIVE" : "LOCAL_PROOF_STATE_NOT_RECONCILED";
            session.ExchangeReconciliationState = session.ProofHydrationState;
            session.ExitLifecycleState = session.TradeProofCloseOrderId > 0L ? "PROOF_EVALUATED" : session.ProofHydrationState;
            ClearProofMonitorQueryFields(session, false);
            session.NextFamilyAction = "RUN_CAPPED_PARALLEL_PROOF";
            session.AllocationChange = "PENDING_PROOF_VERDICT";
            session.ExchangeQueryError = FirstNonEmpty(allOrdersError, allTradesError, session.ExchangeQueryError, "NONE");
            // RealizedCostTracker integration
            bool isLong = true;
            if (entryOrder != null && !string.IsNullOrEmpty(entryOrder.Side))
                isLong = entryOrder.Side.Equals("BUY", StringComparison.OrdinalIgnoreCase);
            else if (!string.IsNullOrEmpty(session.ProofOwnerSide))
                isLong = session.ProofOwnerSide.Equals("LONG", StringComparison.OrdinalIgnoreCase) || session.ProofOwnerSide.Equals("BUY", StringComparison.OrdinalIgnoreCase);

            decimal entryExpectedPrice = (entryOrder != null && entryOrder.Price > 0m) ? entryOrder.Price : session.EntryLimitPrice;
            if (entryOrder != null && entryOrder.Price > 0m && ladderOrderId2 > 0L && allOrders != null)
            {
                BinanceOrderResult o2 = null;
                for (int i = 0; i < allOrders.Count; i++)
                {
                    if (allOrders[i] != null && allOrders[i].OrderId == ladderOrderId2)
                    {
                        o2 = allOrders[i];
                        break;
                    }
                }
                if (o2 != null && o2.Price > 0m && o2.OrigQty > 0m && entryOrder.OrigQty > 0m)
                {
                    entryExpectedPrice = ((entryOrder.Price * entryOrder.OrigQty) + (o2.Price * o2.OrigQty)) / (entryOrder.OrigQty + o2.OrigQty);
                }
            }
            decimal entryRealizedPrice = session.BuyAvgPrice;
            decimal entryQty = session.BuyExecutedQty;

            decimal exitExpectedPrice = (closeOrder != null && closeOrder.Price > 0m) ? closeOrder.Price : session.SellAvgPrice;
            decimal exitRealizedPrice = session.SellAvgPrice;
            decimal exitQty = session.SellExecutedQty;

            if (entryQty > 0m && entryRealizedPrice > 0m)
            {
                decimal mainnetBid = 0m;
                decimal mainnetAsk = 0m;
                if (LocalL2BookMirror.Instance.TryGetBook(session.OwnerSymbol, out mainnetBid, out mainnetAsk))
                {
                    if (mainnetBid > 0m && mainnetAsk > 0m)
                    {
                        decimal mainnetMid = (mainnetBid + mainnetAsk) / 2m;
                        if (mainnetMid > 0m)
                        {
                            session.EstimatedMainnetSlippageBps = Math.Round(Math.Abs(entryRealizedPrice - mainnetMid) / mainnetMid * 10000m, 2);
                        }
                    }
                }
                string entryFilledUtc = session.BuyFilledAtUtc;
                RealizedCostTracker.RecordFill(session.OwnerSymbol, "ENTRY", entryExpectedPrice, entryRealizedPrice, entryQty, entryCommission, 0.0, entryFilledUtc, isLong ? "BUY" : "SELL");
            }
            if (exitQty > 0m && exitRealizedPrice > 0m)
            {
                string entryFilledUtc = session.BuyFilledAtUtc;
                string exitFilledUtc = session.SellFilledAtUtc;
                double holdingTimeSec = 0.0;
                if (!string.IsNullOrEmpty(entryFilledUtc) && !string.IsNullOrEmpty(exitFilledUtc))
                {
                    try 
                    { 
                        holdingTimeSec = (DateTime.Parse(exitFilledUtc) - DateTime.Parse(entryFilledUtc)).TotalSeconds; 
                        if (holdingTimeSec < 0.0) holdingTimeSec = 0.0;
                    } 
                    catch { }
                }
                RealizedCostTracker.RecordFill(session.OwnerSymbol, "EXIT", exitExpectedPrice, exitRealizedPrice, exitQty, closeCommission, holdingTimeSec, exitFilledUtc, isLong ? "SELL" : "BUY");
            }

            ApplyEvaluatedProofFeedback(session);

            // PNL-OPT G1: Record trade result for compound growth tracking (equity curve, maturity, streaks)
            try
            {
                Apex.Domains.DecisionKernel.CompoundGrowthPolicy.RecordTradeResult(
                    session.RealizedPnlUsdt,
                    session.AvailableBalanceUsdt);
            }
            catch { }

            session.SessionStatus = "CLOSED";
            session.ExchangeOpenPositionCount = 0;
            session.ExchangeOpenPositionsSummary = "NONE";
            session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangePositionState = "NO_OPEN_EXCHANGE_POSITION";
            session.ExchangeOpenOrderCount = 0;
            session.OpenOrderIds = "NONE";
            session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
            session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
            session.ExchangeHistoryHydrationState = "PROOF_EVALUATED";
            session.ExchangeHistoryBlocker = "NONE";
            session.ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ExchangeReconciliationState = "PROOF_EVALUATED";
            session.ExitLifecycleState = "PROOF_EVALUATED";
            session.ExitEligibilityState = "PROOF_EVALUATED";
            session.ProofLifecycleHealth = "PROOF_LIFECYCLE_EVALUATED";
            session.ProofHealthState = "PROOF_HEALTH_EVALUATED";
            session.ProofOwnerStatus = "PROOF_EVALUATED_NOT_ACTIVE";
            session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_CLOSED_POSITION";
            session.ProofMonitorOwner = "NONE";
            session.ProofMonitorApiCode = "NONE";
            session.ProofMonitorErrorClass = "NONE";
            session.ProofMonitorApiMessage = "NONE";
            session.ProofMonitorRetryAfterUtc = "NONE";
            session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";
            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.ActiveProofEdgeId = "NONE";
            session.ProofOwnerEdgeId = "NONE";
            session.ProofOwnerOrderId = "NONE";
            session.ProofOwnerEntryOrderId = "NONE";
            session.ProofOwnerPositionAmt = 0m;
            session.ActiveExitOrderId = 0L;
            session.ActiveExitClientOrderId = "NONE";
            session.ActiveExitOrderStatus = "NONE";
            session.ExitRepairBlocker = "NONE";
            session.ExactBlocker = "NONE";
            session.ExactNextAction = FirstNonEmpty(session.NextFamilyAction, "RUN_CAPPED_PARALLEL_PROOF");
            session.PermanentAutonomyBlocker = "NONE";
            session.PermanentAutonomyNextAction = session.ExactNextAction;
        }

        private static void AccumulateCloseTradeEvidence(
            BinanceOrderResult entryOrder,
            BinanceOrderResult closeOrder,
            List<BinanceUserTradeResult> allTrades,
            long secondaryEntryOrderId,
            List<BinanceOrderResult> allOrders,
            out decimal closeQty,
            out decimal closePrice,
            out decimal closeQuote,
            out decimal closeCommission,
            out decimal realizedPnl,
            out long closeTimeMs)
        {
            closeQty = 0m;
            closePrice = 0m;
            closeQuote = 0m;
            closeCommission = 0m;
            realizedPnl = 0m;
            closeTimeMs = 0L;
            if (entryOrder == null || allTrades == null)
                return;

            List<long> entryGroupIds = new List<long>();
            entryGroupIds.Add(entryOrder.OrderId);
            if (secondaryEntryOrderId > 0L)
            {
                entryGroupIds.Add(secondaryEntryOrderId);
            }

            if (allOrders != null)
            {
                string baseEntryClientId = GetBaseClientOrderId(entryOrder.ClientOrderId, allOrders);
                string basePartnerClientId = null;
                if (secondaryEntryOrderId > 0L)
                {
                    string secondaryClientOrderId = null;
                    for (int i = 0; i < allOrders.Count; i++)
                    {
                        BinanceOrderResult o = allOrders[i];
                        if (o != null && o.OrderId == secondaryEntryOrderId)
                        {
                            secondaryClientOrderId = o.ClientOrderId;
                            break;
                        }
                    }
                    if (!string.IsNullOrEmpty(secondaryClientOrderId))
                    {
                        basePartnerClientId = GetBaseClientOrderId(secondaryClientOrderId, allOrders);
                    }
                }

                if (string.IsNullOrEmpty(basePartnerClientId) && !string.IsNullOrEmpty(baseEntryClientId))
                {
                    string partnerClientOrderId = null;
                    if (baseEntryClientId.EndsWith("-1", StringComparison.OrdinalIgnoreCase))
                    {
                        partnerClientOrderId = baseEntryClientId.Substring(0, baseEntryClientId.Length - 2) + "-2";
                    }
                    else if (baseEntryClientId.EndsWith("-2", StringComparison.OrdinalIgnoreCase))
                    {
                        partnerClientOrderId = baseEntryClientId.Substring(0, baseEntryClientId.Length - 2) + "-1";
                    }
                    if (!string.IsNullOrEmpty(partnerClientOrderId))
                    {
                        basePartnerClientId = partnerClientOrderId;
                    }
                }

                for (int i = 0; i < allOrders.Count; i++)
                {
                    BinanceOrderResult o = allOrders[i];
                    if (o == null) continue;
                    if (o.OrderId == entryOrder.OrderId || o.OrderId == secondaryEntryOrderId) continue;

                    string bco = GetBaseClientOrderId(o.ClientOrderId, allOrders);
                    if (!string.IsNullOrEmpty(bco))
                    {
                        bool matches = false;
                        if (!string.IsNullOrEmpty(baseEntryClientId) && string.Equals(bco, baseEntryClientId, StringComparison.OrdinalIgnoreCase))
                        {
                            matches = true;
                        }
                        else if (!string.IsNullOrEmpty(basePartnerClientId) && string.Equals(bco, basePartnerClientId, StringComparison.OrdinalIgnoreCase))
                        {
                            matches = true;
                        }

                        if (matches)
                        {
                            if (!entryGroupIds.Contains(o.OrderId))
                            {
                                entryGroupIds.Add(o.OrderId);
                            }
                        }
                    }
                }
            }

            long closeOrderId = closeOrder == null ? 0L : closeOrder.OrderId;
            bool closeBuyer = string.Equals(entryOrder.Side, "SELL", StringComparison.OrdinalIgnoreCase);
            for (int i = 0; i < allTrades.Count; i++)
            {
                BinanceUserTradeResult trade = allTrades[i];
                if (trade == null || entryGroupIds.Contains(trade.OrderId) || trade.Qty <= 0m)
                    continue;
                if (trade.TimeMs < entryOrder.UpdateTimeMs)
                    continue;
                bool sameCloseOrder = closeOrderId > 0L && trade.OrderId == closeOrderId;
                bool sameCloseSide = closeOrderId <= 0L && trade.Buyer == closeBuyer;
                if (!sameCloseOrder && !sameCloseSide)
                    continue;

                closeQty += trade.Qty;
                if (trade.QuoteQty > 0m)
                    closeQuote += trade.QuoteQty;
                else if (trade.Price > 0m)
                    closeQuote += trade.Price * trade.Qty;
                if (string.Equals(trade.CommissionAsset, "USDT", StringComparison.OrdinalIgnoreCase))
                    closeCommission += trade.Commission;
                realizedPnl += trade.RealizedPnl;
                if (trade.TimeMs > closeTimeMs)
                    closeTimeMs = trade.TimeMs;
            }
            if (closeQty > 0m && closeQuote > 0m)
                closePrice = closeQuote / closeQty;
        }

        private static void ApplyEvaluatedProofFeedback(ExecutionSessionState session)
        {
            if (session == null)
                return;

            bool negativeRealized = session.RealizedPnlUsdt < 0m;
            session.EntryRootCause = BuildProofEntryRootCause(session);
            bool entryFailed = IsEntryFailureRootCause(session.EntryRootCause);
            session.ProofVerdict = entryFailed ? "PROOF_FAIL_ENTRY" : (negativeRealized ? "PROOF_FAIL_EXIT" : "PROOF_PASS");

            if (negativeRealized && !entryFailed)
            {
                decimal totalSlip = session.SlippageEstimateBps > 0m ? session.SlippageEstimateBps : session.EstimatedMainnetSlippageBps;
                if (totalSlip > 3.0m)
                {
                    session.ProofVerdict = "PROOF_FAIL_COST";
                }
                else
                {
                    double holdSec = 0.0;
                    if (!string.IsNullOrEmpty(session.BuyFilledAtUtc) && !string.IsNullOrEmpty(session.SellFilledAtUtc))
                    {
                        try
                        {
                            holdSec = (DateTime.Parse(session.SellFilledAtUtc) - DateTime.Parse(session.BuyFilledAtUtc)).TotalSeconds;
                        }
                        catch {}
                    }
                    double limitSec = 7200.0;
                    string horizon = session.ActiveProofTruth != null && session.ActiveProofTruth.Contains("horizon=2h") ? "2h" : "4h";
                    if (session.ActiveProofTruth != null && session.ActiveProofTruth.Contains("horizon=8h")) horizon = "8h";
                    if (horizon == "2h") limitSec = 3600.0;
                    else if (horizon == "8h") limitSec = 14400.0;

                    if (holdSec > limitSec)
                    {
                        session.ProofVerdict = "PROOF_FAIL_HOLD_TIME";
                    }
                    else if (session.PeakFavorableUnrealizedPct < 0.05m)
                    {
                        session.ProofVerdict = "PROOF_FAIL_DIRECTION";
                    }
                }
            }

            session.ActiveProofCount = 0;
            session.ActiveProofEdges = "NONE";
            session.EvaluatedProofCount = 1;
            session.ParallelProofCapacityRemaining = ImmediateParallelMakerSlots;
            session.ParallelProofBlocker = "NONE";
            session.NextParallelEdge = FirstNonEmpty(ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "multi_edge_pool_rotation_target"), ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "next_rotation_target"), ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "next_directional_target"), "NONE");
            session.CorrelationCapState = "NO_ACTIVE_PROOF_CORRELATION_CAP_AVAILABLE";

            if (negativeRealized || entryFailed)
            {
                session.ProofScoreDelta = -0.1500m;
                session.ConfidenceDelta = -0.1000m;
                session.RiskDelta = 0.1500m;
                session.FamilyStatus = entryFailed ? "PROOF_FAIL_ENTRY_FAMILY_COOLDOWN" : "PROOF_FAIL_EXIT_FAMILY_COOLDOWN";
                session.FamilyCapState = "FAILED_FAMILY_COOLDOWN_ACTIVE";
                session.NextFamilyAction = "RUN_CAPPED_PARALLEL_PROOF";
                session.AllocationChange = "REDUCE_SIZE_AND_ROTATE_FROM_FAILED_FAMILY";
                return;
            }

            session.ProofScoreDelta = 0.1000m;
            session.ConfidenceDelta = 0.0750m;
            session.RiskDelta = -0.0500m;
            session.FamilyStatus = "PROOF_PASS_FAMILY_PROBATION";
            session.FamilyCapState = "PROOF_POSITIVE_FAMILY_CAP_ACTIVE";
            session.NextFamilyAction = "RUN_CAPPED_PARALLEL_PROOF";
            session.AllocationChange = "ALLOW_PROBATION_SCALE_BY_CAPS";
        }

        private static string BuildPositionSafety(ExecutionSessionState session, BinanceFuturesPosition position, List<BinanceOrderResult> openOrders)
        {
            if (session == null || position == null || !position.HasOpenPosition)
                return "POSITION_SAFETY_UNKNOWN";
            if (!IsProofOwnedPosition(session, position))
                return "POSITION_SAFETY_UNKNOWN";
            if (openOrders != null && openOrders.Count > 0)
                return "POSITION_SAFETY_UNKNOWN";
            return "POSITION_SAFETY_KNOWN";
        }

        private static bool IsProofOwnedPosition(ExecutionSessionState session, BinanceFuturesPosition position)
        {
            if (session == null || position == null)
                return false;
            string side = FirstNonEmpty(session.ProofOwnerSide, session.FinalSideDecision, "LONG");
            bool shortProof = string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase);
            if (shortProof && position.PositionAmt >= 0m)
                return false;
            if (!shortProof && position.PositionAmt <= 0m)
                return false;
            decimal expectedQty = session.BuyExecutedQty > 0m ? session.BuyExecutedQty : session.TradeProofFilledQuantity;
            if (expectedQty <= 0m)
                return false;
            decimal actualQty = Math.Abs(position.PositionAmt);
            decimal tolerance = Math.Max(0.00000001m, expectedQty * 0.02m);
            return Math.Abs(actualQty - expectedQty) <= tolerance;
        }

        private static string BuildProofEntryRootCause(ExecutionSessionState session)
        {
            if (session == null)
                return "ENTRY_QUALITY_NOT_PROVEN";
            string root = FirstNonEmpty(session.EntryRootCause, session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN");
            if ((session.ExpectedNetAtSubmit < 0m || session.TradeProofExpectedFullyLoadedPnlUsdt < 0m)
                && root.IndexOf("EXPECTED_NET_AT_SUBMIT_NEGATIVE", StringComparison.OrdinalIgnoreCase) < 0)
                root += "|EXPECTED_NET_AT_SUBMIT_NEGATIVE";
            bool realMakerEntryEvidence = session.BuyOrderId > 0L
                || session.EntryOrderId > 0L
                || session.TradeProofOpenOrderId > 0L
                || session.BuyExecutedQty > 0m
                || session.TradeProofFilledQuantity > 0m
                || session.BuyQuoteQty > 0m;
            if (!realMakerEntryEvidence
                && (session.SignalPrice <= 0m || session.FinalGatePrice <= 0m)
                && root.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) < 0)
                root += "|MISSING_SIGNAL_OR_FINAL_GATE_PRICE";
            if (realMakerEntryEvidence && root.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
                root = RemoveRootCauseFact(root, "MISSING_SIGNAL_OR_FINAL_GATE_PRICE");
            if (realMakerEntryEvidence && string.Equals(session.FillQualityVerdict, "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase))
            {
                root = RemoveRootCauseFact(root, "ENTRY_QUALITY_NOT_PROVEN");
                if (string.Equals(root, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                    root = "ENTRY_OK_MAKER";
            }
            if (session.SymbolSpreadToleranceBps > 0m
                && session.TradeProofSpreadBps > session.SymbolSpreadToleranceBps
                && root.IndexOf("SPREAD_ABOVE_ALLOWED", StringComparison.OrdinalIgnoreCase) < 0)
                root += "|SPREAD_ABOVE_ALLOWED";
            if (string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                && root.IndexOf("EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase) < 0)
                root += "|EXIT_ORDER_STALE_NOT_ACTIVE";
            if (root.IndexOf("SPREAD_ABOVE_ALLOWED", StringComparison.OrdinalIgnoreCase) >= 0
                && root.IndexOf("ENTRY_FAIL_SPREAD", StringComparison.OrdinalIgnoreCase) < 0)
                root = "ENTRY_FAIL_SPREAD|" + root;
            return root;
        }

        private static bool IsEntryFailureRootCause(string rootCause)
        {
            string root = Safe(rootCause, string.Empty);
            return root.IndexOf("ENTRY_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || root.IndexOf("SPREAD_ABOVE_ALLOWED", StringComparison.OrdinalIgnoreCase) >= 0
                || root.IndexOf("EXPECTED_NET_AT_SUBMIT_NEGATIVE", StringComparison.OrdinalIgnoreCase) >= 0
                || root.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string RemoveRootCauseFact(string root, string fact)
        {
            string safeRoot = Safe(root, "NONE");
            string safeFact = Safe(fact, "NONE");
            string[] parts = safeRoot.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
            var kept = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string part = Safe(parts[i], "NONE");
                if (!string.Equals(part, safeFact, StringComparison.OrdinalIgnoreCase))
                    kept.Add(part);
            }
            return kept.Count == 0 ? "ENTRY_QUALITY_NOT_PROVEN" : string.Join("|", kept.ToArray());
        }

        private static BinanceOrderResult FindCloseOrder(BinanceOrderResult entryOrder, List<BinanceOrderResult> allOrders)
        {
            if (entryOrder == null || allOrders == null)
                return null;
            string closeSide = string.Equals(entryOrder.Side, "SELL", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL";
            BinanceOrderResult best = null;
            for (int i = 0; i < allOrders.Count; i++)
            {
                BinanceOrderResult order = allOrders[i];
                if (order == null || order.OrderId == entryOrder.OrderId)
                    continue;
                if (!string.Equals(order.Side, closeSide, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!IsFilled(order.Status) || order.ExecutedQty <= 0m)
                    continue;
                if (best == null || order.UpdateTimeMs > best.UpdateTimeMs)
                    best = order;
            }
            return best;
        }

        private static bool TryRecoverEntryOrderByClientId(ExecutionSessionState session, UnifiedExchangeClient client, string symbol, out BinanceOrderResult recoveredOrder, out string recoveryError)
        {
            recoveredOrder = null;
            recoveryError = null;
            if (session == null || client == null || IsNone(symbol))
            {
                recoveryError = "ENTRY_RECOVERY_UNAVAILABLE";
                return false;
            }

            string allOrdersError;
            List<BinanceOrderResult> allOrders = client.GetAllOrders(symbol, 1000, out allOrdersError);
            if (!string.IsNullOrWhiteSpace(allOrdersError))
            {
                recoveryError = "ALL_ORDERS_QUERY_FAILED: " + allOrdersError;
                return false;
            }

            recoveredOrder = FindOrderByKnownEntryClientId(session, allOrders);
            if (recoveredOrder == null)
            {
                recoveryError = "ENTRY_ORDER_NOT_RECOVERED_BY_CLIENT_ID";
                return false;
            }

            return true;
        }

        private static BinanceOrderResult FindOrderByKnownEntryClientId(ExecutionSessionState session, List<BinanceOrderResult> allOrders)
        {
            if (session == null || allOrders == null)
                return null;

            string entryClientId = FirstNonEmpty(session.EntryClientOrderId, session.BuyClientOrderId, "NONE");
            BinanceOrderResult best = null;
            for (int i = 0; i < allOrders.Count; i++)
            {
                BinanceOrderResult order = allOrders[i];
                if (order == null || order.OrderId <= 0L)
                    continue;
                if (!string.Equals(order.Status, "FILLED", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(order.Side, "BUY", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(order.Side, "SELL", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!IsNone(entryClientId)
                    && string.Equals(Safe(order.ClientOrderId, "NONE"), entryClientId, StringComparison.OrdinalIgnoreCase))
                    return order;
                if (IsApexEntryClientOrder(order.ClientOrderId)
                    && (best == null || order.UpdateTimeMs > best.UpdateTimeMs))
                    best = order;
            }

            return best;
        }

        private static void ApplyRecoveredEntryOrderIdentity(ExecutionSessionState session, BinanceOrderResult order)
        {
            if (session == null || order == null || order.OrderId <= 0L)
                return;

            session.EntryOrderId = order.OrderId;
            session.BuyOrderId = order.OrderId;
            session.TradeProofOpenOrderId = order.OrderId;
            session.ProofOwnerOrderId = order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            session.ProofOwnerEntryOrderId = order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            session.EntryClientOrderId = Safe(order.ClientOrderId, session.EntryClientOrderId);
            session.BuyClientOrderId = Safe(order.ClientOrderId, session.BuyClientOrderId);
            session.BuyStatus = Safe(order.Status, "FILLED");
            if (order.ExecutedQty > 0m)
                session.BuyExecutedQty = order.ExecutedQty;
            if (order.Price > 0m)
                session.BuyAvgPrice = order.Price;
            if (order.CummulativeQuoteQty > 0m)
                session.BuyQuoteQty = order.CummulativeQuoteQty;
            if (order.UpdateTimeMs > 0L)
            {
                string fillUtc = BuildUtcFromUnixMilliseconds(order.UpdateTimeMs);
                session.BuyFilledAtUtc = fillUtc;
                if (string.IsNullOrWhiteSpace(session.BuyPlacedAtUtc))
                    session.BuyPlacedAtUtc = fillUtc;
            }
        }

        private static bool IsHistoricalExitBeforeEntry(BinanceOrderResult exitOrder, BinanceOrderResult entryOrder)
        {
            if (exitOrder == null || entryOrder == null)
                return false;
            if (!IsFilled(exitOrder.Status))
                return false;
            if (exitOrder.UpdateTimeMs <= 0L || entryOrder.UpdateTimeMs <= 0L)
                return false;
            return exitOrder.UpdateTimeMs < entryOrder.UpdateTimeMs;
        }

        private static void ClearHistoricalExitReference(ExecutionSessionState session, BinanceOrderResult historicalExit)
        {
            if (session == null)
                return;

            session.TradeProofCloseOrderId = 0L;
            session.StaleExitOrderId = 0L;
            session.SellOrderId = 0L;
            session.SellClientOrderId = string.Empty;
            session.SellStatus = "NONE";
            session.SellExecutedQty = 0m;
            session.SellAvgPrice = 0m;
            session.SellQuoteQty = 0m;
            session.SellOrderClassification = "HISTORICAL_EXIT_REFERENCE_IGNORED_FOR_ACTIVE_PROOF";
            session.ExitRepairBlocker = "NONE";
            session.ActiveExitOrderId = 0L;
            session.ActiveExitOrderStatus = "NONE";
        }

        private static long ResolveOrderId(ExecutionSessionState session)
        {
            if (session.TradeProofOpenOrderId > 0L)
                return session.TradeProofOpenOrderId;
            if (session.BuyOrderId > 0L)
                return session.BuyOrderId;
            return session.SellOrderId;
        }

        private static long ResolveStaleExitOrderId(ExecutionSessionState session)
        {
            if (session == null)
                return 0L;
            if (session.StaleExitOrderId > 0L)
                return session.StaleExitOrderId;
            if (session.TradeProofCloseOrderId > 0L)
                return session.TradeProofCloseOrderId;
            if (session.SellOrderId > 0L
                && string.Equals(session.SellOrderClassification, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase))
                return session.SellOrderId;
            return 0L;
        }

        private static string ResolveSymbol(ExecutionSessionState session)
        {
            string symbol = FirstNonEmpty(session.ProofOwnerSymbol, session.OwnerSymbol, ExtractSymbol(session.ActiveProofEdgeId), "NONE");
            return IsNone(symbol) ? "NONE" : symbol.ToUpperInvariant();
        }

        private static string ExtractSymbol(string edgeId)
        {
            if (string.IsNullOrWhiteSpace(edgeId))
                return "NONE";
            string[] parts = edgeId.Split('_');
            return parts.Length > 0 ? parts[0] : "NONE";
        }

        private static bool IsFilled(string status)
        {
            return string.Equals(Safe(status, "NONE"), "FILLED", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildProofHealth(bool positionOk, bool hasOpenPosition, List<BinanceOrderResult> openOrders, string openOrdersError, string tradesError)
        {
            if (!positionOk)
                return "PROOF_HEALTH_BLOCKED_POSITION_QUERY";
            if (!string.IsNullOrWhiteSpace(openOrdersError))
                return "PROOF_HEALTH_WARN_OPEN_ORDERS_QUERY";
            if (!string.IsNullOrWhiteSpace(tradesError))
                return "PROOF_HEALTH_WARN_TRADES_QUERY";
            if (openOrders != null && openOrders.Count > 0)
                return "PROOF_HEALTH_WARN_OPEN_ORDER_PRESENT";
            return hasOpenPosition ? "PROOF_HEALTH_OK_POSITION_OPEN" : "PROOF_HEALTH_OK_READY_TO_EVALUATE";
        }

        private static void MarkQueryFailed(ExecutionSessionState session, string blocker)
        {
            MarkQueryFailed(session, blocker, ResolveFailureOwner(session, blocker), "POSITION_SAFETY_UNKNOWN");
        }

        private static void MarkQueryFailed(ExecutionSessionState session, string blocker, string owner, string positionSafety)
        {
            session.ExchangeReconciliationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
            session.ProofMonitorState = "PROOF_MONITOR_QUERY_FAILED";
            session.ProofMonitorQueryHealth = "PROOF_MONITOR_QUERY_FAILED";
            session.ProofMonitorOwner = Safe(owner, "EXCHANGE_ORDER_QUERY_FAILED");
            session.ProofMonitorApiCode = ExtractExchangeApiCode(blocker);
            session.ProofMonitorErrorClass = ClassifyExchangeQueryError(blocker);
            session.ProofMonitorApiMessage = Safe(blocker, "EXCHANGE_PROOF_QUERY_FAILED_CODED");
            session.ProofMonitorRetryAfterUtc = DateTime.UtcNow.AddSeconds(30).ToString("O");
            session.ProofMonitorPositionSafety = Safe(positionSafety, "POSITION_SAFETY_UNKNOWN");
            session.ProofLifecycleHealth = IsOrderNotFound(blocker) || string.Equals(owner, "EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                ? "PROOF_LIFECYCLE_REPAIR_REQUIRED"
                : "PROOF_LIFECYCLE_BLOCKED_BY_QUERY";
            session.ProofHealthState = "PROOF_HEALTH_BLOCKED_EXCHANGE_QUERY";
            session.ExchangeQueryError = Safe(blocker, "EXCHANGE_PROOF_QUERY_FAILED_CODED");
            session.ExactBlocker = BuildEndpointExactBlocker(session.ProofMonitorOwner);
            session.ExactNextAction = "FIX_EXACT_BLOCKER";
            session.ProofHydrationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
            session.NextParallelEdge = "NONE";
            session.ParallelProofBlocker = "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED";
            session.ParallelProofCapacityRemaining = 0;
            if (IsOrderNotFound(blocker) && string.Equals(session.ProofMonitorOwner, "EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
            {
                if (session.StaleExitOrderId <= 0L && session.TradeProofCloseOrderId > 0L)
                    session.StaleExitOrderId = session.TradeProofCloseOrderId;
                if (session.StaleExitOrderId <= 0L && session.SellOrderId > 0L)
                    session.StaleExitOrderId = session.SellOrderId;
                session.SellOrderClassification = "EXIT_ORDER_STALE_NOT_ACTIVE";
                session.ExitLifecycleState = "EXIT_ORDER_STALE_NOT_ACTIVE";
                session.ExitEligibilityState = "EXIT_ORDER_STALE_NOT_ACTIVE";
                session.ProofHydrationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
                session.ExchangeReconciliationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
                session.ProofLifecycleHealth = "PROOF_LIFECYCLE_REPAIR_REQUIRED";
                session.ExitRepairBlocker = "EXIT_ORDER_QUERY_FAILED";
                session.ActiveExitOrderId = 0L;
                session.ActiveExitOrderStatus = "NONE";
                session.SellOrderId = 0L;
                session.SellStatus = "STALE_NOT_ACTIVE";
                session.SellExecutedQty = 0m;
                session.SellAvgPrice = 0m;
                session.SellQuoteQty = 0m;
            }
        }

        private static string BuildEndpointExactBlocker(string owner)
        {
            string safe = Safe(owner, "EXCHANGE_ORDER_QUERY_FAILED");
            if (string.Equals(safe, "ENTRY_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "POSITION_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "USER_TRADES_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_TIME_SYNC_FAILED", StringComparison.OrdinalIgnoreCase))
                return safe.ToUpperInvariant();
            if (string.Equals(safe, "EXCHANGE_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_ORDER_QUERY_FAILED";
            return "EXCHANGE_PROOF_QUERY_FAILED_CODED";
        }

        private static void ClearProofMonitorQueryFields(ExecutionSessionState session, bool hasOpenPosition)
        {
            if (session == null)
                return;
            session.ProofMonitorQueryHealth = "PROOF_MONITOR_QUERY_OK";
            session.ProofMonitorOwner = "NONE";
            session.ProofMonitorApiCode = "NONE";
            session.ProofMonitorErrorClass = "NONE";
            session.ProofMonitorApiMessage = "NONE";
            session.ProofMonitorRetryAfterUtc = "NONE";
            session.ProofMonitorPositionSafety = hasOpenPosition ? "POSITION_SAFETY_KNOWN" : "POSITION_FLAT_CONFIRMED";
            session.ProofLifecycleHealth = hasOpenPosition ? "PROOF_LIFECYCLE_POSITION_ACTIVE" : "PROOF_LIFECYCLE_READY_TO_EVALUATE";
            session.ExchangeQueryError = "NONE";
            if (!hasOpenPosition)
                session.ExitRepairBlocker = "NONE";
        }

        private static string ResolveOrderQueryOwner(ExecutionSessionState session, string error)
        {
            if (Safe(error, string.Empty).IndexOf("EXCHANGE_TIME_SYNC_FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                || Safe(error, string.Empty).IndexOf("-1021", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXCHANGE_TIME_SYNC_FAILED";
            if (IsOrderNotFound(error) && session != null && (session.StaleExitOrderId > 0L || string.Equals(session.SellOrderClassification, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)))
                return "EXIT_ORDER_QUERY_FAILED";
            return "ENTRY_ORDER_QUERY_FAILED";
        }

        private static string ResolveFailureOwner(ExecutionSessionState session, string blocker)
        {
            string text = Safe(blocker, string.Empty);
            if (text.IndexOf("POSITION_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "POSITION_QUERY_FAILED";
            if (text.IndexOf("OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "OPEN_ORDERS_QUERY_FAILED";
            if (text.IndexOf("USER_TRADES_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "USER_TRADES_QUERY_FAILED";
            if (text.IndexOf("EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXIT_ORDER_QUERY_FAILED";
            if (text.IndexOf("-1021", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("EXCHANGE_TIME_SYNC_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXCHANGE_TIME_SYNC_FAILED";
            return ResolveOrderQueryOwner(session, text);
        }

        private static string ExtractExchangeApiCode(string text)
        {
            string safe = Safe(text, string.Empty);
            for (int i = 0; i < safe.Length - 1; i++)
            {
                if (safe[i] != '-')
                    continue;
                int j = i + 1;
                while (j < safe.Length && char.IsDigit(safe[j]))
                    j++;
                if (j > i + 1)
                    return safe.Substring(i, j - i);
            }
            return "NONE";
        }

        private static string ClassifyExchangeQueryError(string text)
        {
            string safe = Safe(text, string.Empty);
            if (IsOrderNotFound(safe))
                return "ORDER_NOT_FOUND";
            if (safe.IndexOf("-1021", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("EXCHANGE_TIME_SYNC_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXCHANGE_TIME_SYNC_FAILED";
            if (safe.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXCHANGE_TIMEOUT";
            if (safe.IndexOf("rate", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("-1003", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXCHANGE_RATE_LIMIT";
            if (safe.IndexOf("signature", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("api-key", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("-2015", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXCHANGE_AUTH_FAILED";
            return "EXCHANGE_QUERY_FAILED";
        }

        private static bool IsOrderNotFound(string text)
        {
            string safe = Safe(text, string.Empty);
            return safe.IndexOf("-2013", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("order does not exist", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("order not found", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static long BuildAgeSecondsFromUtc(string utc)
        {
            if (string.IsNullOrWhiteSpace(utc) || IsNone(utc))
                return 0L;
            DateTime parsed;
            if (!DateTime.TryParse(utc, null, System.Globalization.DateTimeStyles.RoundtripKind, out parsed))
                return 0L;
            return Math.Max(0L, (long)Math.Round((DateTime.UtcNow - parsed.ToUniversalTime()).TotalSeconds, MidpointRounding.AwayFromZero));
        }

        private static string BuildUtcFromUnixMilliseconds(long ms)
        {
            if (ms <= 0L)
                return DateTime.UtcNow.ToString("O");
            try
            {
                DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                return epoch.AddMilliseconds(ms).ToString("O");
            }
            catch
            {
                return DateTime.UtcNow.ToString("O");
            }
        }

        private static bool IsNone(string value)
        {
            return string.IsNullOrWhiteSpace(value) || string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "UNKNOWN", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsApexEntryClientOrder(string clientOrderId)
        {
            string safe = Safe(clientOrderId, string.Empty);
            return safe.IndexOf("apex-long-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-short-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-edge-long-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-edge-short-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-sec-long-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-sec-short-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("chase_", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string FirstNonEmpty(params string[] values)
        {
            if (values == null)
                return "NONE";
            for (int i = 0; i < values.Length; i++)
            {
                string value = Safe(values[i], "NONE");
                if (!IsNone(value))
                    return value;
            }
            return "NONE";
        }

        private static string ExtractDelimitedValue(string bundle, string key)
        {
            if (string.IsNullOrWhiteSpace(bundle) || string.IsNullOrWhiteSpace(key))
                return "NONE";
            string[] parts = bundle.Split(new[] { ';', '|', ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i] == null ? string.Empty : parts[i].Trim();
                int idx = part.IndexOf('=');
                if (idx <= 0)
                    continue;
                string partKey = part.Substring(0, idx).Trim();
                if (string.Equals(partKey, key, StringComparison.OrdinalIgnoreCase))
                    return part.Substring(idx + 1).Trim();
            }
            return "NONE";
        }

        private static string Safe(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private static string GetBaseClientOrderId(string clientOrderId, List<BinanceOrderResult> allOrders)
        {
            if (string.IsNullOrEmpty(clientOrderId))
                return null;

            string current = clientOrderId;
            for (int depth = 0; depth < 5; depth++)
            {
                if (!current.StartsWith("chase_", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                int underscoreIndex = current.LastIndexOf('_');
                if (underscoreIndex <= 0 || underscoreIndex >= current.Length - 1)
                {
                    break;
                }

                string origOrderIdStr = current.Substring(underscoreIndex + 1);
                long origOrderId;
                if (!long.TryParse(origOrderIdStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out origOrderId) || origOrderId <= 0L)
                {
                    break;
                }

                BinanceOrderResult origOrder = null;
                if (allOrders != null)
                {
                    for (int i = 0; i < allOrders.Count; i++)
                    {
                        if (allOrders[i] != null && allOrders[i].OrderId == origOrderId)
                        {
                            origOrder = allOrders[i];
                            break;
                        }
                    }
                }

                if (origOrder != null && !string.IsNullOrEmpty(origOrder.ClientOrderId))
                {
                    current = origOrder.ClientOrderId;
                }
                else
                {
                    break;
                }
            }

            return current;
        }

        private static long ResolveLadderOrderId2(string clientOrderId, List<BinanceOrderResult> allOrders, string survivorBundle)
        {
            long ladderOrderId2 = 0L;
            string baseClientOrderId = GetBaseClientOrderId(clientOrderId, allOrders);
            if (!string.IsNullOrEmpty(baseClientOrderId))
            {
                bool matchesPrefix = baseClientOrderId.StartsWith("apex-short-open-", StringComparison.OrdinalIgnoreCase)
                    || baseClientOrderId.StartsWith("apex-long-open-", StringComparison.OrdinalIgnoreCase);
                if (matchesPrefix)
                {
                    string partnerClientOrderId = null;
                    if (baseClientOrderId.EndsWith("-1", StringComparison.OrdinalIgnoreCase))
                    {
                        partnerClientOrderId = baseClientOrderId.Substring(0, baseClientOrderId.Length - 2) + "-2";
                    }
                    else if (baseClientOrderId.EndsWith("-2", StringComparison.OrdinalIgnoreCase))
                    {
                        partnerClientOrderId = baseClientOrderId.Substring(0, baseClientOrderId.Length - 2) + "-1";
                    }

                    if (partnerClientOrderId != null && allOrders != null)
                    {
                        for (int i = 0; i < allOrders.Count; i++)
                        {
                            BinanceOrderResult o = allOrders[i];
                            if (o != null && string.Equals(o.ClientOrderId, partnerClientOrderId, StringComparison.OrdinalIgnoreCase))
                            {
                                ladderOrderId2 = o.OrderId;
                                break;
                            }
                        }
                    }
                }
            }

            if (ladderOrderId2 <= 0L)
            {
                string ladderStr = ExtractDelimitedValue(survivorBundle, "ladder_order_id_2");
                if (!string.IsNullOrEmpty(ladderStr) && !string.Equals(ladderStr, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    long.TryParse(ladderStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out ladderOrderId2);
                }
            }

            return ladderOrderId2;
        }
    }
}
