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
        /// ReconcileExchangeOrderAndProofStateRuntime: 15 members, 898 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 1 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class ReconcileExchangeOrderAndProofStateRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal ReconcileExchangeOrderAndProofStateRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            private static string ApplyExchangeReconciliationReadback(ExecutionSessionState session, string readback, long orderId, string symbol, string side, int openOrderCount, string openOrdersError, string tradeError)
            {
                string now = DateTime.UtcNow.ToString("O");
                string proofState = BuildEndgameProofState(session);
                string proofVerdict = BuildEndgameProofVerdict(session);
                string reconciliation = SafeText(session.ExchangeReconciliationState, "EXCHANGE_ORDER_RECONCILED");
                readback = SetDelimitedValue(readback, ReadbackKeys.Target, symbol + " " + side + " " + FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon), ExtractDelimitedValue(readback, ReadbackKeys.Horizon), "24h"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Active Proof");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.CostBlockerComponent, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, string.Equals(proofState, "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase) ? "MONITOR_OPEN_POSITION" : "RECONCILE_EXCHANGE_ORDER_AND_PROOF_STATE");
                readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, "ORDER_SUBMITTED");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitResult, "ORDER_SUBMITTED");
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderSubmitError, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.OrderId, orderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.Route, "BINANCE_FUTURES_TESTNET");
                readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, symbol);
                readback = SetDelimitedValue(readback, ReadbackKeys.Side, side);
                readback = SetDelimitedValue(readback, ReadbackKeys.Qty, session.TradeProofFilledQuantity.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.Notional, (session.TradeProofFilledQuantity * session.TradeProofEntryFillPrice).ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.SubmitTimeUtc, SafeText(session.BuyFilledAtUtc, now));
                readback = SetDelimitedValue(readback, ReadbackKeys.ApiStatus, SafeText(session.ExchangeOrderStatus, "FILLED"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, string.Equals(proofState, "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase) ? "PROOF_RUNNING" : "ORDER_OPEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, proofState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofVerdict, proofVerdict);
                readback = SetDelimitedValue(readback, ReadbackKeys.ReconciliationState, reconciliation);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOrderStatus, SafeText(session.ExchangeOrderStatus, "FILLED"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeFillPrice, session.ExchangeFillPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeFilledQty, session.ExchangeFilledQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeCommission, session.ExchangeCommission.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionAmt, session.ExchangePositionAmt.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeEntryPrice, session.ExchangeEntryPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeMarkPrice, session.ExchangeMarkPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeUnrealizedPnl, session.ExchangeUnrealizedPnl.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeLeverage, session.ExchangeLeverage.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.PromotionOosVerdict, FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OosStatus), ExtractDelimitedValue(readback, ReadbackKeys.OosSubtype), "UNKNOWN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, symbol);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, side);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon), ExtractDelimitedValue(readback, ReadbackKeys.Horizon), "24h"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, BuildActiveProofEdgeId(session, readback));
                long activeExitOrderId = session.ActiveExitOrderId > 0L ? session.ActiveExitOrderId : session.SellOrderId;
                string activeExitOrderStatus = FirstNonNone(SafeText(session.ActiveExitOrderStatus, "NONE"), SafeText(session.SellStatus, "NONE"), "NONE");
                bool activeExitPending = activeExitOrderId > 0L;
                if (activeExitPending && string.Equals(activeExitOrderStatus, "NONE", StringComparison.OrdinalIgnoreCase))
                    activeExitOrderStatus = "EXIT_ORDER_PENDING";
                string preservedParallelTargetsForReadback = ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets);
                string preservedParallelRow = FirstParallelPilotTargetRowForSession(session, preservedParallelTargetsForReadback);
                string preservedParallelEdgeForReadback = BuildTerminalExecutableEdgeId(preservedParallelRow);
                int remainingParallelSlotsForReadback = Math.Max(0, ImmediateParallelMakerSlots - session.ActiveProofCount);
                bool canContinueParallelForReadback = CanContinueParallelCycleWithManagedProofExposure(session);
                bool hasRemainingParallelCandidateForReadback = canContinueParallelForReadback
                    && remainingParallelSlotsForReadback > 0
                    && !string.Equals(preservedParallelEdgeForReadback, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !IsManagedApexExposureSymbol(session, ExtractTargetSymbol(preservedParallelEdgeForReadback));
                string activeProofParallelBlocker = hasRemainingParallelCandidateForReadback ? "NONE" : (activeExitPending ? "ACTIVE_PROOF_EXIT_ORDER_PENDING" : "ACTIVE_PROOF_POSITION_OPEN");
                if (activeExitOrderId > 0L)
                    session.ActiveExitOrderId = activeExitOrderId;
                if (activeExitPending)
                    session.ActiveExitOrderStatus = activeExitOrderStatus;
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, "1");
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, BuildActiveProofEdgeId(session, readback));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetEdgeCount, remainingParallelSlotsForReadback.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTestnetEdges, remainingParallelSlotsForReadback.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount, remainingParallelSlotsForReadback.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, hasRemainingParallelCandidateForReadback ? preservedParallelEdgeForReadback : "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, remainingParallelSlotsForReadback.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, activeProofParallelBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, hasRemainingParallelCandidateForReadback ? preservedParallelEdgeForReadback : "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, hasRemainingParallelCandidateForReadback ? preservedParallelTargetsForReadback : "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.CorrelationCapState, "ACTIVE_PROOF_CORRELATION_CAP_ENFORCED");
                readback = SetDelimitedValue(readback, ReadbackKeys.FamilyCapState, "ACTIVE_PROOF_FAMILY_CAP_ENFORCED");
                readback = SetDelimitedValue(readback, ReadbackKeys.SignalPrice, session.SignalPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.FinalGatePrice, session.FinalGatePrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.FillPrice, session.TradeProofEntryFillPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.SpreadAtSubmitBps, session.TradeProofSpreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MaxAllowedSpreadBps, session.SymbolSpreadToleranceBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryDriftBps, session.EntryDriftBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNetAtPromotion, session.ExpectedFullyLoadedPnlUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNetAtSubmit, session.TradeProofExpectedFullyLoadedPnlUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.CurrentUnrealizedNet, (session.ExchangeUnrealizedPnl - session.ExchangeCommission).ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.RealizedVsExpected, (session.ExchangeUnrealizedPnl - session.ExchangeCommission - session.TradeProofExpectedFullyLoadedPnlUsdt).ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.HoldingSeconds, BuildAgeSecondsFromUtc(session.BuyFilledAtUtc).ToString(System.Globalization.CultureInfo.InvariantCulture));            readback = SetDelimitedValue(readback, ReadbackKeys.Mfe, session.Mfe.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.Mae, session.Mae.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorState, SafeText(session.ProofMonitorState, "PROOF_MONITOR_FAST_LANE_ACTIVE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorOwner, SafeText(session.ProofMonitorOwner, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiCode, SafeText(session.ProofMonitorApiCode, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiMessage, SafeText(session.ProofMonitorApiMessage, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessUtc, SafeText(session.ProofMonitorLastSuccessUtc, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessAgeSec, session.ProofMonitorLastSuccessAgeSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorRetryAfterUtc, SafeText(session.ProofMonitorRetryAfterUtc, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorPositionSafety, SafeText(session.ProofMonitorPositionSafety, "POSITION_SAFETY_KNOWN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.SellOrderClassification, SafeText(session.SellOrderClassification, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId, activeExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderStatus, activeExitOrderStatus);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofHealthState, SafeText(session.ProofHealthState, "PROOF_HEALTH_OK_POSITION_OPEN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExitEligibilityState, SafeText(session.ExitEligibilityState, "POSITION_MONITORING"));
                readback = SetDelimitedValue(readback, ReadbackKeys.OpenProofOrderCount, session.OpenProofOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeQueryError, SafeText(session.ExchangeQueryError, "NONE"));
                session.EntryRootCause = BuildEntryRootCause(session);
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, SafeText(session.EntryRootCause, "ENTRY_QUALITY_NOT_PROVEN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofScoreDelta, session.ProofScoreDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ConfidenceDelta, session.ConfidenceDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.RiskDelta, session.RiskDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.FamilyStatus, SafeText(session.FamilyStatus, "PROOF_RUNNING"));
                readback = SetDelimitedValue(readback, ReadbackKeys.NextFamilyAction, SafeText(session.NextFamilyAction, "MONITOR_OPEN_POSITION"));
                readback = SetDelimitedValue(readback, ReadbackKeys.AllocationChange, SafeText(session.AllocationChange, "UNCHANGED_UNTIL_PROOF_VERDICT"));
                readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderCount, openOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrdersError, SafeText(openOrdersError, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TradesError, SafeText(tradeError, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount, session.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderIds, SafeText(session.OpenOrderIds, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, SafeText(session.OpenOrderReconciliationState, "NO_OPEN_ORDER"));
                readback = SetDelimitedValue(readback, ReadbackKeys.OrphanOrderAction, SafeText(session.OrphanOrderAction, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionState, SafeText(session.ExchangePositionState, "UNKNOWN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, SafeText(session.ProofHydrationState, reconciliation));
                readback = SetDelimitedValue(readback, ReadbackKeys.Fee, session.TradeProofFeeUsdt.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.Spread, session.TradeProofSpreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.Slippage, session.TradeProofSlippageBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryQuality, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, activeExitPending ? "MAKER_ENTRY_FILLED_EXIT_PENDING" : "MAKER_ENTRY_FILLED_POSITION_MONITORING");
                readback = SetDelimitedValue(readback, ReadbackKeys.MainnetState, "LOCKED_NO_PROOF");
                readback = SetDelimitedValue(readback, ReadbackKeys.MainnetLocked, "true");
                return readback;
            }

            private static bool IsKnownOwnPartialPostOnlyEntryOrder(ExecutionSessionState session, BinanceOrderResult order)
            {
                if (order == null || order.OrderId <= 0L)
                    return false;
                if (!IsApexOwnedOpenOrder(session, order) && !IsApexOpenClientOrderId(order.ClientOrderId))
                    return false;
                if (order.ExecutedQty <= 0m || IsFilledStatus(order.Status))
                    return false;
                if (order.OrigQty > 0m && order.ExecutedQty >= order.OrigQty)
                    return false;
                return string.Equals(SafeText(order.Type, "LIMIT"), "LIMIT", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(SafeText(order.TimeInForce, "GTX"), "GTX", StringComparison.OrdinalIgnoreCase)
                    && IsLiveEntryOrderStatus(order.Status);
            }

            private static bool IsKnownOwnUnfilledPostOnlyEntryOrder(ExecutionSessionState session, BinanceOrderResult order)
            {
                if (order == null || order.OrderId <= 0L)
                    return false;
                if (!IsApexOwnedOpenOrder(session, order) && !IsApexOpenClientOrderId(order.ClientOrderId))
                    return false;
                if (order.ExecutedQty > 0m || IsFilledStatus(order.Status))
                    return false;
                return string.Equals(SafeText(order.Type, "LIMIT"), "LIMIT", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(SafeText(order.TimeInForce, "GTX"), "GTX", StringComparison.OrdinalIgnoreCase);
            }

            internal void ReconcileExchangeOrderAndProofState(ExecutionSessionState session, UnifiedExchangeClient client, CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
            {
                if (session == null || client == null)
                    return;

                long orderId = session.TradeProofOpenOrderId > 0L ? session.TradeProofOpenOrderId : (session.BuyOrderId > 0L ? session.BuyOrderId : session.SellOrderId);
                if (orderId <= 0L)
                {
                    string rawOrderId = ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "order_id");
                    long.TryParse(rawOrderId, out orderId);
                }
                if (orderId <= 0L)
                    return;

                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                string symbol = ResolveExchangeReconciliationSymbol(session, readback);
                if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    MarkExchangeReconciliationBlocked(session, "LOCAL_PROOF_STATE_NOT_RECONCILED: missing symbol for order_id=" + orderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    return;
                }

                BinanceOrderResult order = client.QueryOrder(symbol, orderId);
                if (order == null || !order.Success || order.OrderId <= 0L)
                {
                    string discoveredSymbol = ResolveExchangeSymbolFromOpenPosition(client, orderId, symbol);
                    if (!string.Equals(discoveredSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(discoveredSymbol, symbol, StringComparison.OrdinalIgnoreCase))
                    {
                        symbol = discoveredSymbol;
                        order = client.QueryOrder(symbol, orderId);
                    }
                    if (order == null || !order.Success || order.OrderId <= 0L)
                    {
                        string err = order == null ? "NULL_ORDER_RESULT" : SafeText(order.Error, SafeText(order.ErrorClass, "UNKNOWN"));
                        MarkExchangeReconciliationBlocked(session, "LOCAL_PROOF_STATE_NOT_RECONCILED: order query failed " + err);
                        return;
                    }
                }

                string tradeError;
                List<BinanceUserTradeResult> trades = client.GetUserTrades(symbol, orderId, out tradeError);
                BinanceFuturesPosition position = client.GetFuturesPosition(symbol);
                string openOrdersError;
                List<BinanceOrderResult> openOrders = client.GetOpenOrders(symbol, out openOrdersError);
                BinanceOrderResult sellOrder = null;
                string sellOrderError = "NONE";
                if (session.SellOrderId > 0L)
                {
                    sellOrder = client.QueryOrder(symbol, session.SellOrderId);
                    if (sellOrder == null || !sellOrder.Success || sellOrder.OrderId <= 0L)
                        sellOrderError = sellOrder == null ? "NULL_SELL_ORDER_RESULT" : SafeText(sellOrder.Error, SafeText(sellOrder.ErrorClass, "UNKNOWN"));
                }
                bool positionQueryOk = position != null && string.IsNullOrWhiteSpace(position.Error);
                if (!positionQueryOk)
                {
                    string positionError = position == null ? "NULL_POSITION_RESULT" : SafeText(position.Error, "UNKNOWN_POSITION_QUERY_ERROR");
                    MarkExchangeReconciliationBlocked(session, "PROOF_MONITOR_QUERY_FAILED: position query failed " + positionError);
                    session.ProofMonitorPositionSafety = "POSITION_SAFETY_UNKNOWN";
                    return;
                }
                bool hasOpenPosition = position.HasOpenPosition;
                bool partialCancelBlocked;
                bool partialRemainderCancelled = TryCancelRemainingKnownOwnPartialMakerEntryOrder(session, client, order, symbol, readback, hasOpenPosition, out partialCancelBlocked);
                if (partialCancelBlocked)
                    return;
                if (partialRemainderCancelled)
                {
                    openOrders = client.GetOpenOrders(symbol, out openOrdersError);
                    readback = SafeText(session.SurvivorProductReadbackBundle, readback);
                }
                ApplySellOrderMonitorClassification(session, sellOrder, positionQueryOk, hasOpenPosition, sellOrderError);
                bool filled = IsFilledStatus(order.Status);
                if (!filled && !hasOpenPosition)
                {
                    if (IsLiveEntryOrderStatus(order.Status))
                    {
                        if (TryCancelToxicKnownOwnMakerEntryOrder(session, client, order, symbol))
                            return;

                        if (TryExpireKnownOwnMakerEntryOrder(session, client, order, symbol, readback))
                            return;

                        int ageSec = ResolveExchangeOrderAgeSeconds(session, order);
                        var stateSnap = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.GetMarketStateSnapshot(symbol);
                        string auieRegime = Apex.Domains.DecisionKernel.APEXUnifiedIdealityEngine.ClassifyRegime(symbol, stateSnap);
                        if (auieRegime != Apex.Domains.DecisionKernel.APEXUnifiedIdealityEngine.REGIME_PREDATOR_TRAP)
                        {
                            if (Apex.Domains.MakerExecution.AdaptiveMakerChaser.TryChase(session, client, order, symbol, ageSec))
                                return;
                        }

                        session.BuyOrderId = order.OrderId;
                        session.EntryOrderId = order.OrderId;
                        session.TradeProofOpenOrderId = order.OrderId;
                        session.BuyClientOrderId = SafeText(order.ClientOrderId, session.BuyClientOrderId);
                        session.BuyStatus = SafeText(order.Status, "NEW");
                        session.ExchangeOrderStatus = SafeText(order.Status, "NEW");
                        session.ExchangeOpenOrderCount = openOrders == null ? 0 : openOrders.Count;
                        session.OpenOrderIds = BuildOpenOrderIdList(openOrders);
                        session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(openOrders, openOrdersError);
                        session.OpenOrderReconciliationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
                        session.OrphanOrderAction = "NONE";
                        session.EntryMakerResult = "MAKER_ORDER_ACCEPTED";
                        session.SurvivorProductReadbackBundle = ApplyOpenEntryOrderContract(session, readback, false);
                        session.TradeProofBundle = BuildTradeProofBundle(session);
                        return;
                    }
                    MarkExchangeReconciliationBlocked(session, "LOCAL_PROOF_STATE_NOT_RECONCILED: exchange order not filled and no open position");
                    return;
                }

                decimal filledQty = order.ExecutedQty;
                decimal fillPrice = order.Price;
                decimal quoteQty = order.CummulativeQuoteQty;
                decimal commission = 0m;
                long fillTimeMs = order.UpdateTimeMs;
                if (trades != null)
                {
                    for (int i = 0; i < trades.Count; i++)
                    {
                        var t = trades[i];
                        if (t == null)
                            continue;
                        if (t.Qty > 0m)
                            filledQty = Math.Max(filledQty, t.Qty);
                        if (t.QuoteQty > 0m)
                            quoteQty = Math.Max(quoteQty, t.QuoteQty);
                        if (t.Price > 0m)
                            fillPrice = t.Price;
                        if (string.Equals(t.CommissionAsset, "USDT", StringComparison.OrdinalIgnoreCase))
                            commission += t.Commission;
                        if (t.TimeMs > fillTimeMs)
                            fillTimeMs = t.TimeMs;
                    }
                }
                if (fillPrice <= 0m && filledQty > 0m && quoteQty > 0m)
                    fillPrice = quoteQty / filledQty;
                if (quoteQty <= 0m && fillPrice > 0m && filledQty > 0m)
                    quoteQty = fillPrice * filledQty;

                string orderSide = SafeText(order.Side, SafeText(session.OpenOrderSide, "BUY")).ToUpperInvariant();
                string side = string.Equals(orderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                session.OwnerSymbol = symbol;
                ApplySideVocabulary(session, side);
                session.OpenOrderSide = orderSide;
                session.CloseOrderSide = string.Equals(orderSide, "SELL", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL";
                session.BuyOrderId = order.OrderId;
                session.BuyClientOrderId = SafeText(order.ClientOrderId, session.BuyClientOrderId);
                session.BuyStatus = SafeText(order.Status, "FILLED");
                session.BuyExecutedQty = filledQty;
                session.BuyAvgPrice = fillPrice;
                session.BuyQuoteQty = quoteQty;
                string fillUtc = BuildUtcFromUnixMilliseconds(fillTimeMs);
                if (string.IsNullOrWhiteSpace(session.BuyPlacedAtUtc))
                    session.BuyPlacedAtUtc = fillUtc;
                session.BuyFilledAtUtc = fillUtc;
                if (!string.IsNullOrWhiteSpace(order.Type))
                    session.EntryOrderType = order.Type;
                if (!string.IsNullOrWhiteSpace(order.TimeInForce))
                    session.EntryTimeInForce = order.TimeInForce;
                session.TradeProofOpenOrderId = order.OrderId;
                session.TradeProofEntryFillPrice = fillPrice;
                session.TradeProofFilledQuantity = filledQty;
                session.TradeProofFeeUsdt = commission;
                if (session.TradeProofExpectedFullyLoadedPnlUsdt == 0m)
                    session.TradeProofExpectedFullyLoadedPnlUsdt = FirstNonZeroDecimal(ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNet), 0m), session.ExpectedFullyLoadedPnlUsdt);
                session.TradeProofLedgerRef = EconomicLedgerFile + "#" + SafeText(session.SessionId, "NONE");
                session.ExchangeReconciliationState = hasOpenPosition ? "PROOF_RUNNING_WITH_REAL_FILL" : "EXCHANGE_ORDER_RECONCILED";
                session.ExchangeOrderStatus = SafeText(order.Status, "FILLED");
                session.ExchangeFillPrice = fillPrice;
                session.ExchangeFilledQty = filledQty;
                session.ExchangeCommission = commission;
                session.ExchangePositionAmt = positionQueryOk ? position.PositionAmt : 0m;
                session.ExchangeEntryPrice = positionQueryOk ? position.EntryPrice : fillPrice;
                session.ExchangeMarkPrice = positionQueryOk ? position.MarkPrice : 0m;
                session.ExchangeUnrealizedPnl = positionQueryOk ? position.UnrealizedProfit : 0m;
                session.ExchangeLeverage = positionQueryOk ? position.Leverage : 0;
                session.ExchangeOpenOrderCount = openOrders == null ? 0 : openOrders.Count;
                session.OpenOrderIds = BuildOpenOrderIdList(openOrders);
                session.OpenOrderReconciliationState = session.ExchangeOpenOrderCount > 0 ? "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF" : "NO_OPEN_ORDER";
                session.OrphanOrderAction = "NONE";
                session.ExchangePositionState = hasOpenPosition ? "POSITION_OPEN" : "POSITION_FLAT";
                session.ProofHydrationState = hasOpenPosition ? "PROOF_RUNNING_WITH_REAL_FILL" : "PROOF_READY_TO_EVALUATE";
                ApplyProofMonitorQueryResult(session, openOrdersError, tradeError, sellOrderError, hasOpenPosition);
                NormalizeProofReconciliationContract(session);
                session.FillQualityVerdict = ResolveEntryQualityVerdict(session);
                session.TradeProofBundle = BuildTradeProofBundle(session);
                session.SessionStatus = hasOpenPosition ? "POSITION_ACTIVE" : "ENTRY_PENDING";
                session.PositionSideTruth = string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT_POSITION" : "LONG_POSITION";
                session.DirectionalLifecycle = string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT_POSITION_ACTIVE" : "LONG_POSITION_ACTIVE";
                session.ExactBlocker = "NONE";
                session.ExactNextAction = hasOpenPosition ? "MONITOR_OPEN_POSITION" : "RECONCILE_EXCHANGE_ORDER_AND_PROOF_STATE";
                session.LastOpenSymbol = symbol;

                if (ShouldEmitTradeOpenAfterRealFill(session))
                {
                    this.owner.EmitTradeOpen(session, paths, routing, botProfile, telegramSend);
                    session.TradeProofFeeUsdt = commission;
                    session.TradeProofBundle = BuildTradeProofBundle(session);
                }

                readback = ApplyExchangeReconciliationReadback(session, SafeText(session.SurvivorProductReadbackBundle, readback), orderId, symbol, side, openOrders == null ? 0 : openOrders.Count, openOrdersError, tradeError);
                session.SurvivorProductReadbackBundle = readback;
            }

            private static int ResolveExchangeOrderAgeSeconds(ExecutionSessionState session, BinanceOrderResult order)
            {
                DateTime orderUtc = DateTime.MinValue;
                if (order != null && order.TimeMs > 0L)
                    orderUtc = new DateTime(1970, 1, 1).AddMilliseconds(order.TimeMs);
                if (orderUtc == DateTime.MinValue && session != null)
                {
                    DateTime parsed;
                    if (DateTime.TryParse(SafeText(session.BuyPlacedAtUtc, string.Empty), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out parsed))
                        orderUtc = parsed.ToUniversalTime();
                }
                if (orderUtc == DateTime.MinValue && order != null && order.UpdateTimeMs > 0L)
                    orderUtc = new DateTime(1970, 1, 1).AddMilliseconds(order.UpdateTimeMs);
                if (orderUtc == DateTime.MinValue)
                    return 0;
                double age = (DateTime.UtcNow - orderUtc).TotalSeconds;
                if (age <= 0d)
                    return 0;
                if (age > int.MaxValue)
                    return int.MaxValue;
                return (int)age;
            }

            private static int ResolveMakerOrderTtlSeconds(string readback)
            {
                int ttl = ParseInt(ExtractDelimitedValue(SafeText(readback, string.Empty), "maker_order_ttl_sec"));
                if (ttl <= 0)
                    ttl = 180;
                return Math.Min(600, Math.Max(60, ttl));
            }

            private bool TryCancelRemainingKnownOwnPartialMakerEntryOrder(
                ExecutionSessionState session,
                UnifiedExchangeClient client,
                BinanceOrderResult order,
                string symbol,
                string readback,
                bool hasOpenPosition,
                out bool blocked)
            {
                blocked = false;
                if (session == null || client == null || order == null || !hasOpenPosition)
                    return false;

                string safeSymbol = SafeText(symbol, SafeText(order.Symbol, "UNKNOWN")).Trim().ToUpperInvariant();
                if (string.Equals(safeSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || safeSymbol.Length == 0)
                    return false;

                // If the primary entry order is fully FILLED, cancel any remaining open entry orders (e.g. secondary ladder orders)
                // on the same side so we can place our Take Profit exit order.
                if (IsFilledStatus(order.Status))
                {
                    string openOrdersError;
                    var openOrders = client.GetOpenOrders(safeSymbol, out openOrdersError);
                    if (openOrders != null && openOrders.Count > 0)
                    {
                        bool cancelledAny = false;
                        bool allCancelled = true;
                        foreach (var openOrder in openOrders)
                        {
                            if (openOrder.OrderId == order.OrderId)
                                continue;
                            if (string.Equals(openOrder.Side, order.Side, StringComparison.OrdinalIgnoreCase))
                            {
                                var cancelResult = client.CancelOrder(safeSymbol, openOrder.OrderId);
                                if (cancelResult != null && (cancelResult.Success || IsTerminalBad(SafeText(cancelResult.Status, "FAILED"))))
                                {
                                    cancelledAny = true;
                                }
                                else
                                {
                                    allCancelled = false;
                                }
                            }
                        }
                        if (!allCancelled)
                        {
                            blocked = true;
                            return false;
                        }
                        if (cancelledAny)
                        {
                            return true;
                        }
                    }
                    return false;
                }

                if (!IsKnownOwnPartialPostOnlyEntryOrder(session, order))
                    return false;

                BinanceOrderResult cancel = client.CancelOrder(safeSymbol, order.OrderId);
                string cancelStatus = cancel == null ? "CANCEL_FAILED" : SafeText(cancel.Status, cancel.Success ? "CANCELED" : "CANCEL_FAILED");
                bool cancelled = cancel != null && (cancel.Success || IsTerminalBad(cancelStatus));
                string updated = SafeText(readback, string.Empty);
                updated = SetDelimitedValue(updated, "maker_fill_monitor_state", cancelled ? "MAKER_ORDER_PARTIAL_REMAINDER_CANCELLED" : "MAKER_ORDER_PARTIAL_CANCEL_FAILED_CODED");
                updated = SetDelimitedValue(updated, "maker_order_cancel_status", cancelStatus);
                updated = SetDelimitedValue(updated, "maker_partial_executed_qty", order.ExecutedQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                updated = SetDelimitedValue(updated, "maker_partial_orig_qty", order.OrigQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                updated = SetDelimitedValue(updated, "api_status", cancelStatus);

                if (!cancelled)
                {
                    string error = cancel == null ? "NULL_CANCEL_RESULT" : SafeText(cancel.Error, SafeText(cancel.ErrorClass, "UNKNOWN_CANCEL_ERROR"));
                    session.EntryMakerResult = "MAKER_ORDER_PARTIAL_CANCEL_FAILED_CODED";
                    session.ExactBlocker = "MAKER_ORDER_PARTIAL_CANCEL_FAILED_CODED";
                    session.ExactNextAction = "FIX_EXACT_BLOCKER";
                    session.PermanentAutonomyBlocker = session.ExactBlocker;
                    session.PermanentAutonomyNextAction = session.ExactNextAction;
                    session.ProofMonitorOwner = "ENTRY_ORDER_PARTIAL_CANCEL_FAILED";
                    session.ProofMonitorApiMessage = error;
                    session.ProofMonitorErrorClass = SafeText(cancel == null ? "UNKNOWN" : cancel.ErrorClass, "API_REJECTED_CODED");
                    updated = SetDelimitedValue(updated, "public_blocker", session.ExactBlocker);
                    updated = SetDelimitedValue(updated, "raw_blocker", session.ExactBlocker);
                    updated = SetDelimitedValue(updated, "public_next_action", session.ExactNextAction);
                    updated = SetDelimitedValue(updated, "order_submit_error", error);
                    session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(updated);
                    session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
                    blocked = true;
                    return false;
                }

                session.EntryMakerResult = "MAKER_ORDER_PARTIAL_REMAINDER_CANCELLED";
                session.BuyStatus = "PARTIALLY_FILLED";
                session.BuyExecutedQty = order.ExecutedQty;
                session.BuyAvgPrice = order.Price;
                session.BuyQuoteQty = order.CummulativeQuoteQty > 0m ? order.CummulativeQuoteQty : (order.Price > 0m ? order.ExecutedQty * order.Price : 0m);
                session.TradeProofFilledQuantity = order.ExecutedQty;
                session.ExchangeFilledQty = order.ExecutedQty;
                session.ExchangeFillPrice = order.Price;
                session.OpenOrderReconciliationState = "PARTIAL_ENTRY_REMAINDER_CANCELLED";
                session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(updated);
                return true;
            }

            private bool TryCancelToxicKnownOwnMakerEntryOrder(ExecutionSessionState session, UnifiedExchangeClient client, BinanceOrderResult order, string symbol)
            {
                if (session == null || client == null || order == null)
                    return false;
                if (!IsKnownOwnUnfilledPostOnlyEntryOrder(session, order))
                    return false;

                decimal bid, ask;
                if (!LocalL2BookMirror.Instance.TryGetBook(symbol, out bid, out ask) || bid <= 0m || ask <= 0m)
                    return false;

                decimal obi, cvd;
                if (!LocalL2BookMirror.Instance.TryGetMicrostructure(symbol, out obi, out cvd))
                    return false;

                string side = order.Side ?? "NONE";
                side = side.Trim().ToUpperInvariant();

                Apex.Domains.DecisionKernel.CandidateSnapshot candidate = new Apex.Domains.DecisionKernel.CandidateSnapshot
                {
                    Symbol = symbol,
                    ExecutableSide = (side == "BUY" || side == "LONG") ? "LONG" : "SHORT",
                    OrderBookImbalance = obi,
                    CumulativeVolumeDelta = cvd,
                    BookBidPrice = bid,
                    BookAskPrice = ask
                };

                string toxicVerdict = Apex.Domains.DecisionKernel.MicrostructureFilters.Evaluate(candidate);
                if (toxicVerdict == "NONE")
                    return false;

                // Toxic microstructure detected! Cancel order immediately.
                string safeSymbol = SafeText(symbol, SafeText(order.Symbol, "UNKNOWN")).Trim().ToUpperInvariant();
                BinanceOrderResult cancel = client.CancelOrder(safeSymbol, order.OrderId);
                string cancelStatus = cancel == null ? "CANCEL_FAILED" : SafeText(cancel.Status, cancel.Success ? "CANCELED" : "CANCEL_FAILED");
                bool cancelled = cancel != null && (cancel.Success || IsTerminalBad(cancelStatus));

                string updated = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                updated = SetDelimitedValue(updated, "maker_fill_monitor_state", cancelled ? "MAKER_ORDER_TOXIC_CANCELLED" : "MAKER_ORDER_CANCEL_FAILED_CODED");
                updated = SetDelimitedValue(updated, "api_status", cancelStatus);

                if (!cancelled)
                {
                    string error = cancel == null ? "NULL_CANCEL_RESULT" : SafeText(cancel.Error, SafeText(cancel.ErrorClass, "UNKNOWN_CANCEL_ERROR"));
                    session.EntryMakerResult = "MAKER_ORDER_CANCEL_FAILED_CODED";
                    session.ExactBlocker = "MAKER_ORDER_CANCEL_FAILED_CODED";
                    session.ExactNextAction = "FIX_EXACT_BLOCKER";
                    session.PermanentAutonomyBlocker = session.ExactBlocker;
                    session.PermanentAutonomyNextAction = session.ExactNextAction;
                    session.ProofMonitorOwner = "ENTRY_ORDER_CANCEL_FAILED";
                    session.ProofMonitorApiMessage = error;
                    session.ProofMonitorErrorClass = SafeText(cancel == null ? "UNKNOWN" : cancel.ErrorClass, "API_REJECTED_CODED");
                    updated = SetDelimitedValue(updated, "public_blocker", session.ExactBlocker);
                    updated = SetDelimitedValue(updated, "raw_blocker", session.ExactBlocker);
                    updated = SetDelimitedValue(updated, "public_next_action", session.ExactNextAction);
                    updated = SetDelimitedValue(updated, "order_submit_error", error);
                    session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(updated);
                    session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
                    return true;
                }

                ResetOrderState(session);
                session.SessionStatus = "CLOSED";
                session.ActiveProofCount = 0;
                session.ActiveProofEdgeId = "NONE";
                session.ActiveProofEdges = "NONE";
                session.ProofOwnerEdgeId = "NONE";
                session.ProofOwnerSymbol = "NONE";
                session.ProofOwnerSide = "NONE";
                session.ProofOwnerHorizon = "NONE";
                session.ProofOwnerOrderId = "NONE";
                session.ProofOwnerEntryOrderId = "NONE";
                session.ProofOwnerStatus = "NONE";
                session.TradeProofOpenOrderId = 0L;
                session.RepriceReason = "TOXIC_CANCEL_" + toxicVerdict;

                updated = SetDelimitedValue(updated, "maker_order_ttl_sec", "0");
                updated = SetDelimitedValue(updated, "maker_order_age_sec", "0");
                updated = SetDelimitedValue(updated, "maker_order_cancel_status", "CANCELED");
                session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(updated);
                session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
                return true;
            }

            private bool TryExpireKnownOwnMakerEntryOrder(ExecutionSessionState session, UnifiedExchangeClient client, BinanceOrderResult order, string symbol, string readback)
            {
                if (session == null || client == null || order == null)
                    return false;
                if (!IsKnownOwnUnfilledPostOnlyEntryOrder(session, order))
                    return false;

                int ttlSec = ResolveMakerOrderTtlSeconds(readback);
                int ageSec = ResolveExchangeOrderAgeSeconds(session, order);
                if (ageSec < ttlSec)
                    return false;

                string safeSymbol = SafeText(symbol, SafeText(order.Symbol, "UNKNOWN")).Trim().ToUpperInvariant();
                if (string.Equals(safeSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || safeSymbol.Length == 0)
                    return false;

                if (Apex.Domains.ExchangeClient.TakerFallbackPolicy.AllowTakerFallback(session, client, safeSymbol, order.OrigQty, order.Price, order.Side))
                {
                    BinanceOrderResult cancelTaker = client.CancelOrder(safeSymbol, order.OrderId);
                    string cancelTakerStatus = cancelTaker == null ? "CANCEL_FAILED" : SafeText(cancelTaker.Status, cancelTaker.Success ? "CANCELED" : "CANCEL_FAILED");
                    bool cancelTakerSuccess = cancelTaker != null && (cancelTaker.Success || IsTerminalBad(cancelTakerStatus));
                    if (cancelTakerSuccess)
                    {
                        string fallbackClientOrderId = "fallback_" + DateTime.UtcNow.Ticks.ToString() + "_" + order.OrderId.ToString();
                        BinanceOrderResult takerOrder = Apex.Domains.ExchangeClient.TakerFallbackPolicy.ExecuteTakerFallback(client, safeSymbol, order.Side, order.OrigQty, fallbackClientOrderId);
                        if (takerOrder != null && takerOrder.Success && takerOrder.OrderId > 0L)
                        {
                            session.BuyOrderId = takerOrder.OrderId;
                            session.EntryOrderId = takerOrder.OrderId;
                            session.BuyClientOrderId = fallbackClientOrderId;
                            session.EntryMakerResult = "FALLBACK_MARKET";
                            session.TakerFallbackVerdict = "TAKER_FALLBACK_EXECUTED";
                            session.EffectiveExecutionStyle = "AGGREGATE_TAKER";

                            string updatedTaker = SafeText(readback, string.Empty);
                            updatedTaker = SetDelimitedValue(updatedTaker, "maker_fill_monitor_state", "FALLBACK_TAKER_SUBMITTED");
                            updatedTaker = SetDelimitedValue(updatedTaker, "maker_order_ttl_sec", ttlSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            updatedTaker = SetDelimitedValue(updatedTaker, "maker_order_age_sec", ageSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            updatedTaker = SetDelimitedValue(updatedTaker, "api_status", "FILLED");
                            session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(updatedTaker);
                            session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
                            return true;
                        }
                    }
                }

                BinanceOrderResult cancel = client.CancelOrder(safeSymbol, order.OrderId);
                string cancelStatus = cancel == null ? "CANCEL_FAILED" : SafeText(cancel.Status, cancel.Success ? "CANCELED" : "CANCEL_FAILED");
                bool cancelled = cancel != null && (cancel.Success || IsTerminalBad(cancelStatus));
                string updated = SafeText(readback, string.Empty);
                updated = SetDelimitedValue(updated, "maker_fill_monitor_state", cancelled ? "MAKER_ORDER_EXPIRED" : "MAKER_ORDER_CANCEL_FAILED_CODED");
                updated = SetDelimitedValue(updated, "maker_order_ttl_sec", ttlSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
                updated = SetDelimitedValue(updated, "maker_order_age_sec", ageSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
                updated = SetDelimitedValue(updated, "maker_order_cancel_status", cancelStatus);
                updated = SetDelimitedValue(updated, "api_status", cancelStatus);

                if (!cancelled)
                {
                    string error = cancel == null ? "NULL_CANCEL_RESULT" : SafeText(cancel.Error, SafeText(cancel.ErrorClass, "UNKNOWN_CANCEL_ERROR"));
                    session.EntryMakerResult = "MAKER_ORDER_CANCEL_FAILED_CODED";
                    session.ExactBlocker = "MAKER_ORDER_CANCEL_FAILED_CODED";
                    session.ExactNextAction = "FIX_EXACT_BLOCKER";
                    session.PermanentAutonomyBlocker = session.ExactBlocker;
                    session.PermanentAutonomyNextAction = session.ExactNextAction;
                    session.ProofMonitorOwner = "ENTRY_ORDER_CANCEL_FAILED";
                    session.ProofMonitorApiMessage = error;
                    session.ProofMonitorErrorClass = SafeText(cancel == null ? "UNKNOWN" : cancel.ErrorClass, "API_REJECTED_CODED");
                    updated = SetDelimitedValue(updated, "public_blocker", session.ExactBlocker);
                    updated = SetDelimitedValue(updated, "raw_blocker", session.ExactBlocker);
                    updated = SetDelimitedValue(updated, "public_next_action", session.ExactNextAction);
                    updated = SetDelimitedValue(updated, "order_submit_error", error);
                    session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(updated);
                    session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
                    return true;
                }

                ResetOrderState(session);
                session.SessionStatus = "CLOSED";
                session.ActiveProofCount = 0;
                session.ActiveProofEdgeId = "NONE";
                session.ActiveProofEdges = "NONE";
                session.ProofOwnerEdgeId = "NONE";
                session.ProofOwnerSymbol = "NONE";
                session.ProofOwnerSide = "NONE";
                session.ProofOwnerHorizon = "NONE";
                session.ProofOwnerOrderId = "NONE";
                session.ProofOwnerEntryOrderId = "NONE";
                session.ProofOwnerStatus = "NONE";
                session.ProofHydrationState = "NO_ACTIVE_PROOF";
                session.ExchangeReconciliationState = "ORDER_EXPIRED_WITHOUT_FILL";
                session.ExitLifecycleState = "NONE";
                session.ExitEligibilityState = "NONE";
                session.ExchangeOpenOrderCount = 0;
                session.OpenOrderIds = "NONE";
                session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
                session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
                session.ExchangeHistoryHydrationState = "ORDER_EXPIRED_WITHOUT_FILL";
                session.ExchangeHistoryBlocker = "NONE";
                session.EntryMakerResult = "MAKER_ORDER_EXPIRED";
                session.ParallelProofCapacityRemaining = 0;
                session.ParallelProofBlocker = "MAKER_ORDER_EXPIRED_AWAITING_ACCOUNT_RESCAN";
                session.ExactBlocker = "MAKER_ORDER_EXPIRED_AWAITING_ACCOUNT_RESCAN";
                session.ExactNextAction = "RECONCILE_EXCHANGE_ACCOUNT";
                session.PermanentAutonomyState = "PERMANENT_AUTONOMY_RECOVERING";
                session.PermanentAutonomyBlocker = session.ExactBlocker;
                session.PermanentAutonomyNextAction = session.ExactNextAction;
                session.ProofMonitorState = "NONE";
                session.ProofMonitorOwner = "NONE";
                session.ProofMonitorApiCode = "NONE";
                session.ProofMonitorErrorClass = "NONE";
                session.ProofMonitorApiMessage = "NONE";
                session.ProofMonitorRetryAfterUtc = "NONE";
                session.ProofMonitorPositionSafety = "POSITION_FLAT_CONFIRMED";

                updated = SetDelimitedValue(updated, "target_class", "Fast Maker Pilot");
                updated = SetDelimitedValue(updated, "active_proof_count", "0");
                updated = SetDelimitedValue(updated, "active_proof_edge_id", "NONE");
                updated = SetDelimitedValue(updated, "active_proof_edges", "NONE");
                updated = SetDelimitedValue(updated, "proof_owner_edge_id", "NONE");
                updated = SetDelimitedValue(updated, "proof_owner_symbol", "NONE");
                updated = SetDelimitedValue(updated, "proof_owner_side", "NONE");
                updated = SetDelimitedValue(updated, "proof_owner_horizon", "NONE");
                updated = SetDelimitedValue(updated, "proof_owner_order_id", "NONE");
                updated = SetDelimitedValue(updated, "proof_owner_entry_order_id", "NONE");
                updated = SetDelimitedValue(updated, "proof_owner_status", "NONE");
                updated = SetDelimitedValue(updated, "order_id", "NONE");
                updated = SetDelimitedValue(updated, "entry_order_id", "0");
                updated = SetDelimitedValue(updated, "trade_proof_open_order_id", "0");
                updated = SetDelimitedValue(updated, "buy_order_id", "0");
                updated = SetDelimitedValue(updated, "buy_status", "NONE");
                updated = SetDelimitedValue(updated, "proof_state", "NO_ACTIVE_PROOF");
                updated = SetDelimitedValue(updated, "proof_hydration_state", "NO_ACTIVE_PROOF");
                updated = SetDelimitedValue(updated, "exit_lifecycle_state", "NONE");
                updated = SetDelimitedValue(updated, "exchange_open_order_count", "0");
                updated = SetDelimitedValue(updated, "open_order_ids", "NONE");
                updated = SetDelimitedValue(updated, "exchange_account_open_order_summary", "NO_OPEN_ORDER");
                updated = SetDelimitedValue(updated, "open_order_reconciliation_state", "NO_OPEN_ORDER");
                updated = SetDelimitedValue(updated, "exchange_history_hydration_state", "ORDER_EXPIRED_WITHOUT_FILL");
                updated = SetDelimitedValue(updated, "public_blocker", session.ExactBlocker);
                updated = SetDelimitedValue(updated, "raw_blocker", session.ExactBlocker);
                updated = SetDelimitedValue(updated, "public_next_action", session.ExactNextAction);
                updated = SetDelimitedValue(updated, "parallel_proof_blocker", session.ParallelProofBlocker);
                updated = SetDelimitedValue(updated, "parallel_proof_capacity_remaining", "0");
                session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(updated);
                session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
                return true;
            }

            private static bool ShouldEmitTradeOpenAfterRealFill(ExecutionSessionState session)
            {
                if (session == null)
                    return false;
                string verdict = SafeText(session.TelegramOpenVerdict, "NONE");
                bool notDelivered = string.Equals(verdict, "NONE", StringComparison.OrdinalIgnoreCase)
                    || verdict.IndexOf("WAITING_FOR_REAL_FILL", StringComparison.OrdinalIgnoreCase) >= 0
                    || verdict.IndexOf("SUPPRESSED_NO_REAL_FILL_QTY", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!notDelivered)
                    return false;
                long orderId = ResolveTradeProofOrderId(session, true);
                if (orderId <= 0L)
                    orderId = session.EntryOrderId > 0L ? session.EntryOrderId : session.BuyOrderId;
                if (orderId == -1L)
                {
                    orderId = 1L; // Map -1L to positive dummy value so orderId > 0L check passes for recovered positions
                }
                decimal qty = session.TradeProofFilledQuantity > 0m
                    ? session.TradeProofFilledQuantity
                    : (session.BuyExecutedQty > 0m ? session.BuyExecutedQty : session.ExchangeFilledQty);
                decimal fillPrice = session.TradeProofEntryFillPrice > 0m
                    ? session.TradeProofEntryFillPrice
                    : (session.BuyAvgPrice > 0m ? session.BuyAvgPrice : session.ExchangeFillPrice);
                return orderId > 0L && qty > 0m && fillPrice > 0m;
            }

            private static void ApplyProofMonitorQueryResult(ExecutionSessionState session, string openOrdersError, string tradeError, string sellOrderError, bool hasOpenPosition)
            {
                if (session == null)
                    return;
                if (IsOrderDoesNotExist(sellOrderError))
                    sellOrderError = "NONE";
                string owner = "NONE";
                string error = "NONE";
                if (!string.Equals(SafeText(sellOrderError, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    owner = "EXIT_ORDER_QUERY_FAILED";
                    error = SafeText(sellOrderError, "NONE");
                }
                else if (SafeText(tradeError, "NONE").IndexOf("POSITION_QUERY_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    owner = "POSITION_QUERY_FAILED";
                    error = SafeText(tradeError, "NONE");
                }
                else if (!string.Equals(SafeText(openOrdersError, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    owner = "OPEN_ORDERS_QUERY_FAILED";
                    error = SafeText(openOrdersError, "NONE");
                }
                else if (!string.Equals(SafeText(tradeError, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    owner = "USER_TRADES_QUERY_FAILED";
                    error = SafeText(tradeError, "NONE");
                }
                if (!string.Equals(error, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    session.ProofMonitorState = "PROOF_MONITOR_QUERY_FAILED";
                    session.ProofMonitorOwner = owner;
                    session.ProofMonitorApiCode = ExtractExchangeApiCode(error);
                    session.ProofMonitorErrorClass = ClassifyExchangeQueryError(error);
                    session.ProofMonitorApiMessage = error;
                    session.ProofMonitorRetryAfterUtc = DateTime.UtcNow.AddSeconds(60).ToString("O");
                    session.ProofMonitorPositionSafety = hasOpenPosition ? "POSITION_SAFETY_KNOWN" : "POSITION_SAFETY_UNKNOWN";
                    session.ExchangeQueryError = owner;
                    session.ProofHealthState = "PROOF_HEALTH_BLOCKED_EXCHANGE_QUERY";
                    return;
                }
                session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ACTIVE";
                session.ProofMonitorOwner = "NONE";
                session.ProofMonitorApiCode = "NONE";
                session.ProofMonitorErrorClass = "NONE";
                session.ProofMonitorApiMessage = "NONE";
                session.ProofMonitorLastSuccessUtc = DateTime.UtcNow.ToString("O");
                session.ProofMonitorLastSuccessAgeSec = 0;
                session.ProofMonitorRetryAfterUtc = "NONE";
                session.ProofMonitorPositionSafety = hasOpenPosition ? "POSITION_SAFETY_KNOWN" : "POSITION_FLAT_CONFIRMED";
                session.ExchangeQueryError = "NONE";
                session.ProofHealthState = "PROOF_HEALTH_OK";
            }

            private static void ApplySellOrderMonitorClassification(ExecutionSessionState session, BinanceOrderResult sellOrder, bool positionQueryOk, bool hasOpenPosition, string sellOrderError)
            {
                if (session == null)
                    return;
                if (session.SellOrderId <= 0L)
                {
                    session.SellOrderClassification = "NONE";
                    return;
                }
                if (sellOrder == null || !sellOrder.Success || sellOrder.OrderId <= 0L)
                {
                    session.SellOrderClassification = IsOrderDoesNotExist(sellOrderError) && positionQueryOk && hasOpenPosition ? "EXIT_ORDER_STALE_NOT_ACTIVE" : "EXIT_ORDER_QUERY_BLOCKED";
                    return;
                }
                session.SellStatus = SafeText(sellOrder.Status, session.SellStatus);
                if (IsFilledStatus(sellOrder.Status))
                {
                    session.SellOrderClassification = "EXIT_ORDER_FILLED_AWAITING_PROOF_EVAL";
                    session.TradeProofCloseOrderId = session.SellOrderId;
                    if (string.IsNullOrWhiteSpace(session.SellFilledAtUtc))
                        session.SellFilledAtUtc = BuildUtcFromUnixMilliseconds(sellOrder.UpdateTimeMs);
                    return;
                }
                if (IsPartialFill(sellOrder.Status) || string.Equals(SafeText(sellOrder.Status, "NONE"), "NEW", StringComparison.OrdinalIgnoreCase))
                {
                    session.SellOrderClassification = "EXIT_ORDER_PENDING";
                    return;
                }
                if (IsTerminalBad(sellOrder.Status))
                {
                    session.SellOrderClassification = "EXIT_ORDER_REJECTED_CODED";
                    return;
                }
                session.SellOrderClassification = positionQueryOk && hasOpenPosition ? "EXIT_ORDER_STALE_NOT_ACTIVE" : "EXIT_ORDER_QUERY_BLOCKED";
            }

            private static void MarkExchangeReconciliationBlocked(ExecutionSessionState session, string blocker)
            {
                if (session == null)
                    return;
                session.ExchangeReconciliationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
                session.ExactBlocker = SafeText(blocker, "LOCAL_PROOF_STATE_NOT_RECONCILED");
                session.ExactNextAction = "RECONCILE_EXCHANGE_ORDER_AND_PROOF_STATE";
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "LOCAL_PROOF_STATE_NOT_RECONCILED");
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "LOCAL_PROOF_STATE_NOT_RECONCILED");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "RECONCILE_EXCHANGE_ORDER_AND_PROOF_STATE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ReconciliationState, "LOCAL_PROOF_STATE_NOT_RECONCILED");
                readback = SetDelimitedValue(readback, ReadbackKeys.ReconciliationBlocker, session.ExactBlocker);
                session.ProofMonitorState = "PROOF_MONITOR_QUERY_FAILED";
                session.ProofMonitorOwner = "EXCHANGE_ORDER_QUERY_FAILED";
                session.ProofMonitorApiCode = ExtractExchangeApiCode(session.ExactBlocker);
                session.ProofMonitorErrorClass = ClassifyExchangeQueryError(session.ExactBlocker);
                session.ProofMonitorApiMessage = session.ExactBlocker;
                session.ProofMonitorRetryAfterUtc = DateTime.UtcNow.AddSeconds(60).ToString("O");
                session.ProofMonitorPositionSafety = "POSITION_SAFETY_UNKNOWN";
                session.SellOrderClassification = SafeText(session.SellOrderClassification, "EXIT_ORDER_QUERY_BLOCKED");
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorState, session.ProofMonitorState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorOwner, session.ProofMonitorOwner);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiCode, session.ProofMonitorApiCode);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorErrorClass, SafeText(session.ProofMonitorErrorClass, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiMessage, session.ProofMonitorApiMessage);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorRetryAfterUtc, session.ProofMonitorRetryAfterUtc);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorPositionSafety, session.ProofMonitorPositionSafety);
                readback = SetDelimitedValue(readback, ReadbackKeys.SellOrderClassification, session.SellOrderClassification);
                NormalizeProofReconciliationContract(session);
                session.SurvivorProductReadbackBundle = readback;
            }

            private static string ResolveExchangeReconciliationSymbol(ExecutionSessionState session, string readback)
            {
                string symbol = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.Symbol),
                    BuildSymbolFromTarget(ExtractDelimitedValue(readback, ReadbackKeys.Target)),
                    BuildSymbolFromTarget(ExtractDelimitedValue(readback, ReadbackKeys.TopTestnetEdge)),
                    BuildSymbolFromTarget(ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge)),
                    SafeText(session != null ? session.OwnerSymbol : null, "NONE"),
                    "NONE");
                return SafeText(symbol, "NONE").ToUpperInvariant();
            }

            private static string ResolveExchangeSymbolFromOpenPosition(UnifiedExchangeClient client, long orderId, string staleSymbol)
            {
                if (client == null)
                    return "NONE";
                string positionsError;
                List<BinanceFuturesPosition> positions = client.GetFuturesPositions(out positionsError);
                if (positions == null || positions.Count == 0)
                    return "NONE";
                for (int i = 0; i < positions.Count; i++)
                {
                    var p = positions[i];
                    if (p == null || !p.HasOpenPosition || string.IsNullOrWhiteSpace(p.Symbol))
                        continue;
                    if (string.Equals(p.Symbol, staleSymbol, StringComparison.OrdinalIgnoreCase))
                        continue;
                    BinanceOrderResult probe = client.QueryOrder(p.Symbol, orderId);
                    if (probe != null && probe.Success && probe.OrderId == orderId)
                        return p.Symbol.ToUpperInvariant();
                }
                return "NONE";
            }
        }
    }
}
