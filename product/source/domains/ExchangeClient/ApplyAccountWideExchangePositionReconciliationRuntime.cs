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
        /// ApplyAccountWideExchangePositionReconciliationRuntime: 9 members, 628 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 2 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class ApplyAccountWideExchangePositionReconciliationRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal ApplyAccountWideExchangePositionReconciliationRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            internal bool ApplyAccountWideExchangePositionReconciliation(ExecutionSessionState session, UnifiedExchangeClient client)
            {
                if (session == null || client == null)
                    return false;

                string positionsError;
                List<BinanceFuturesPosition> positions = client.GetFuturesPositions(out positionsError);
                if (!string.IsNullOrWhiteSpace(positionsError))
                {
                    session.ExchangeOpenPositionCount = 0;
                    session.ExchangeOpenPositionsSummary = "NONE";
                    session.ExchangePositionReconciliationState = "POSITION_QUERY_FAILED";
                    session.ExchangeHistoryHydrationState = "POSITION_QUERY_FAILED";
                    session.ExchangeHistoryLookbackUtc = DateTime.UtcNow.AddHours(-48).ToString("O");
                    session.ExchangeHistoryBlocker = "POSITION_QUERY_FAILED";
                    session.ExchangeAccountOpenOrderSummary = "UNKNOWN";
                    this.owner.ApplyAccountWideExchangePositionBlocker(session);
                    return true;
                }

                string previousOpenPositionsSummary = SafeText(session.ExchangeOpenPositionsSummary, string.Empty);
                var openPositions = positions == null
                    ? new List<BinanceFuturesPosition>()
                    : positions.Where(p => p != null && p.HasOpenPosition && p.PositionAmt != 0m).ToList();
                AddTrackedSymbolPositionIfMissing(session, client, openPositions);

                string allOpenOrdersError;
                List<BinanceOrderResult> allOpenOrders = client.GetAllOpenOrders(out allOpenOrdersError);
                session.ExchangeOpenOrderCount = allOpenOrders == null ? 0 : allOpenOrders.Count;
                session.OpenOrderIds = BuildOpenOrderIdList(allOpenOrders);
                session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(allOpenOrders, allOpenOrdersError);
                if (openPositions.Count == 0 && TryAdoptKnownApexOpenEntryOrder(session, allOpenOrders, allOpenOrdersError))
                    return false;
                bool previousRepairLifecycleDebt = IsAccountRepairLifecycleDebt(previousOpenPositionsSummary)
                    || IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker);

                if (openPositions.Count == 0)
                {
                    session.ExchangeOpenPositionCount = 0;
                    session.ExchangeOpenPositionsSummary = "NONE";
                    session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
                    session.ExchangeHistoryHydrationState = "NO_OPEN_EXCHANGE_POSITION";
                    session.ExchangeHistoryLookbackUtc = DateTime.UtcNow.AddHours(-48).ToString("O");
                    if (previousRepairLifecycleDebt)
                    {
                        if (TryCompleteKnownApexFlatExitFromExchange(session, client, previousOpenPositionsSummary))
                            return false;
                        session.ExchangeHistoryHydrationState = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                        session.ExchangeHistoryBlocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                        session.ExchangePositionState = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                        session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
                        session.ExchangeOpenOrderCount = 0;
                        session.OpenOrderIds = "NONE";
                        session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
                        if (TryCompleteFlatAccountRepairEvaluationDebt(session))
                            return false;
                        ApplyAccountLifecycleReconciliationBlocker(session);
                        return true;
                    }
                    if (!string.IsNullOrWhiteSpace(allOpenOrdersError) || session.ExchangeOpenOrderCount > 0)
                    {
                        string orderBlocker = BuildAccountOpenOrderExactBlocker(allOpenOrders, allOpenOrdersError);
                        session.ExchangeHistoryHydrationState = "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED";
                        session.ExchangeHistoryBlocker = orderBlocker;
                        session.OpenOrderReconciliationState = BuildAccountOpenOrderReconciliationState(allOpenOrders, allOpenOrdersError);
                        session.ExchangePositionState = "NO_OPEN_EXCHANGE_POSITION";
                        this.owner.ApplyAccountWideExchangeOpenOrderBlocker(session);
                        return true;
                    }
                    session.ExchangeHistoryBlocker = "NONE";
                    session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
                    session.ExchangeOpenOrderCount = 0;
                    session.OpenOrderIds = "NONE";
                    session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
                    RunClosedProofEvaluationIfActive(session, client);
                    ApplyAccountWideFlatPositionContract(session, previousOpenPositionsSummary);
                    return false;
                }

                var evidence = new List<AccountPositionEvidence>();
                string globalBlocker = string.IsNullOrWhiteSpace(allOpenOrdersError) ? "ORPHAN_POSITION_OWNER_UNKNOWN" : "OPEN_ORDERS_QUERY_FAILED";
                bool historyQueryFailed = false;
                bool anyApexOwned = false;

                for (int i = 0; i < openPositions.Count; i++)
                {
                    BinanceFuturesPosition pos = openPositions[i];
                    string symbol = SafeText(pos.Symbol, "UNKNOWN");
                    string allOrdersError;
                    string tradesError;
                    string incomeError;
                    List<BinanceOrderResult> orders = client.GetAllOrders(symbol, 1000, out allOrdersError);
                    List<BinanceUserTradeResult> trades = client.GetUserTrades(symbol, 1000, out tradesError);
                    List<BinanceIncomeResult> income = client.GetIncomeHistory(symbol, 1000, out incomeError);
                    List<BinanceOrderResult> symbolOpenOrders = allOpenOrders == null
                        ? new List<BinanceOrderResult>()
                        : allOpenOrders.Where(o => o != null && string.Equals(SafeText(o.Symbol, string.Empty), symbol, StringComparison.OrdinalIgnoreCase)).ToList();
                    string classification = "ORPHAN_POSITION_OWNER_UNKNOWN";
                    string blocker = "ORPHAN_POSITION_OWNER_UNKNOWN";
                    string repairOrderId = "NONE";
                    string repairClientOrderIdEvidence = "NONE";
                    string repairStatus = "NONE";
                    decimal repairOrigQty = 0m;
                    decimal repairExecutedQty = 0m;
                    string latestApexOpenOrderId = "NONE";
                    string latestApexOpenClientOrderId = "NONE";
                    bool latestApexOpenAfterRepair = false;
                    BinanceOrderResult latestApexEntryForPosition = FindLatestApexEntryOrderForOpenPosition(pos, orders, trades);
                    BinanceOrderResult activeOpenRepair = FindAccountReduceOnlyRepairOrder(symbolOpenOrders);
                    bool activeOpenRepairKnown = activeOpenRepair != null
                        && IsLiveExitOrderStatus(activeOpenRepair.Status)
                        && IsKnownOwnReduceOnlyExitOrder(pos, activeOpenRepair);
                    if (latestApexEntryForPosition != null && latestApexEntryForPosition.OrderId > 0L)
                    {
                        latestApexOpenOrderId = latestApexEntryForPosition.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        latestApexOpenClientOrderId = SafeText(latestApexEntryForPosition.ClientOrderId, "NONE");
                    }

                    if (activeOpenRepairKnown)
                    {
                        classification = "ACCOUNT_REDUCE_ONLY_EXIT_PENDING";
                        blocker = "EXCHANGE_POSITION_REPAIR_ORDER_PENDING";
                        anyApexOwned = true;
                    }
                    else if (!string.IsNullOrWhiteSpace(allOrdersError) || !string.IsNullOrWhiteSpace(tradesError))
                    {
                        classification = "USER_TRADES_QUERY_FAILED";
                        blocker = "USER_TRADES_QUERY_FAILED";
                        historyQueryFailed = true;
                    }
                    else if (!string.IsNullOrWhiteSpace(incomeError))
                    {
                        classification = "INCOME_HISTORY_QUERY_FAILED";
                        blocker = "INCOME_HISTORY_QUERY_FAILED";
                        historyQueryFailed = true;
                    }
                    else if (HasApexOrderEvidence(session, symbol, orders)
                        || latestApexEntryForPosition != null
                        || HasLocalApexEntryFillEvidence(session, pos))
                    {
                        classification = "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY";
                        blocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                        anyApexOwned = true;
                    }

                    if (string.Equals(classification, "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(classification, "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(classification, "PROOF_OWNED_POSITION_REHYDRATED", StringComparison.OrdinalIgnoreCase))
                    {
                        BinanceOrderResult previousRepair = activeOpenRepair ?? FindAccountReduceOnlyRepairOrder(orders);
                        if (previousRepair != null)
                        {
                            repairOrderId = previousRepair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            repairClientOrderIdEvidence = SafeText(previousRepair.ClientOrderId, "NONE");
                            repairStatus = SafeText(previousRepair.Status, "UNKNOWN");
                            repairOrigQty = previousRepair.OrigQty;
                            repairExecutedQty = previousRepair.ExecutedQty;
                            BinanceOrderResult latestApexOpen = latestApexEntryForPosition ?? FindLatestApexOpenOrder(orders);
                            latestApexOpenOrderId = latestApexOpen == null || latestApexOpen.OrderId <= 0L
                                ? "NONE"
                                : latestApexOpen.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            latestApexOpenClientOrderId = latestApexOpen == null ? "NONE" : SafeText(latestApexOpen.ClientOrderId, "NONE");
                            latestApexOpenAfterRepair = IsOrderAfter(latestApexOpen, previousRepair);
                            bool previousRepairOpen = IsOrderListedOpen(previousRepair, symbolOpenOrders);
                            if (IsLiveExitOrderStatus(previousRepair.Status) && previousRepairOpen)
                            {
                                classification = "ACCOUNT_REDUCE_ONLY_EXIT_PENDING";
                                blocker = "EXCHANGE_POSITION_REPAIR_ORDER_PENDING";
                                session.ActiveExitOrderId = previousRepair.OrderId;
                                session.ActiveExitClientOrderId = SafeText(previousRepair.ClientOrderId, "NONE");
                                session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(previousRepair.Status);
                                ResetStaleReduceOnlyExitRepriceBudgetForAdoptedOrder(session, previousRepair);
                                BinanceOrderResult repricedRepair;
                                if (TryRepriceKnownOwnReduceOnlyExit(session, client, pos, previousRepair, symbolOpenOrders, out repricedRepair))
                                {
                                    if (repricedRepair != null && repricedRepair.Success)
                                    {
                                        repairOrderId = repricedRepair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                        repairClientOrderIdEvidence = SafeText(repricedRepair.ClientOrderId, "NONE");
                                        repairStatus = SafeText(repricedRepair.Status, "NEW");
                                        repairOrigQty = repricedRepair.OrigQty;
                                        repairExecutedQty = repricedRepair.ExecutedQty;
                                        classification = IsFilledStatus(repricedRepair.Status) ? "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN" : "ACCOUNT_REDUCE_ONLY_EXIT_REPRICED";
                                        blocker = IsFilledStatus(repricedRepair.Status) ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : "EXCHANGE_POSITION_REPAIR_ORDER_REPRICED";
                                    }
                                    else
                                    {
                                        repairOrderId = "NONE";
                                        repairStatus = repricedRepair == null ? "NULL_REPRICE_ORDER_RESULT" : SafeText(FirstNonNone(repricedRepair.ErrorClass, repricedRepair.Error), "EXCHANGE_REJECTION");
                                        classification = "ACCOUNT_REDUCE_ONLY_EXIT_REPRICE_REJECTED";
                                        blocker = "API_REJECTED_CODED";
                                    }
                                }
                            }
                            else if (IsLiveExitOrderStatus(previousRepair.Status))
                            {
                                bool sameTrackedRepair = session.ActiveExitOrderId > 0L && session.ActiveExitOrderId == previousRepair.OrderId;
                                if (!sameTrackedRepair && CanSubmitAccountReduceOnlyRepair(session, pos, symbolOpenOrders, allOpenOrdersError, allOrdersError, tradesError, incomeError))
                                {
                                    string closeSide = pos.PositionAmt > 0m ? "SELL" : "BUY";
                                    string repairClientOrderId = BuildAccountReduceOnlyRepairClientOrderId(symbol);
                                    BinanceOrderResult repair = string.Equals(session.CloseReason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase) || string.Equals(session.CloseReason, "SECONDARY_INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase)
                                        ? PlaceReduceOnlyLimitExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId)
                                        : PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId);
                                    if (repair != null && repair.Success)
                                    {
                                        session.ActiveExitOrderId = repair.OrderId;
                                        session.ActiveExitClientOrderId = SafeText(repair.ClientOrderId, repairClientOrderId);
                                        session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(repair.Status);
                                        ResetReduceOnlyExitRepriceBudget(session, "NEW_ACCOUNT_REDUCE_ONLY_EXIT_BUDGET_RESET");
                                        repairOrderId = repair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                        repairClientOrderIdEvidence = SafeText(repair.ClientOrderId, repairClientOrderId);
                                        repairStatus = SafeText(repair.Status, "NEW");
                                        classification = IsFilledStatus(repair.Status) ? "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN" : "ACCOUNT_REDUCE_ONLY_EXIT_SUBMITTED";
                                        blocker = IsFilledStatus(repair.Status) ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED";
                                    }
                                    else
                                    {
                                        repairOrderId = "NONE";
                                        repairStatus = repair == null ? "NULL_REPAIR_ORDER_RESULT" : SafeText(FirstNonNone(repair.ErrorClass, repair.Error), "EXCHANGE_REJECTION");
                                        classification = "ACCOUNT_REDUCE_ONLY_EXIT_REJECTED";
                                        blocker = "API_REJECTED_CODED";
                                    }
                                }
                                else
                                {
                                    classification = "ACCOUNT_REDUCE_ONLY_EXIT_STALE_NOT_ACTIVE";
                                    blocker = "EXCHANGE_POSITION_REPAIR_ORDER_STALE_NOT_ACTIVE";
                                }
                            }
                            else if (IsFilledStatus(previousRepair.Status))
                            {
                                if (latestApexOpenAfterRepair && CanSubmitAccountReduceOnlyRepair(session, pos, symbolOpenOrders, allOpenOrdersError, allOrdersError, tradesError, incomeError))
                                {
                                    string closeSide = pos.PositionAmt > 0m ? "SELL" : "BUY";
                                    string repairClientOrderId = BuildAccountReduceOnlyRepairClientOrderId(symbol);
                                    BinanceOrderResult repair = string.Equals(session.CloseReason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase) || string.Equals(session.CloseReason, "SECONDARY_INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase)
                                        ? PlaceReduceOnlyLimitExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId)
                                        : PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId);
                                    if (repair != null && repair.Success)
                                    {
                                        session.ActiveExitOrderId = repair.OrderId;
                                        session.ActiveExitClientOrderId = SafeText(repair.ClientOrderId, repairClientOrderId);
                                        session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(repair.Status);
                                        ResetReduceOnlyExitRepriceBudget(session, "RESIDUAL_POSITION_REDUCE_ONLY_EXIT_AFTER_PARTIAL_CLOSE");
                                        repairOrderId = repair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                        repairClientOrderIdEvidence = SafeText(repair.ClientOrderId, repairClientOrderId);
                                        repairStatus = SafeText(repair.Status, "NEW");
                                        repairOrigQty = repair.OrigQty;
                                        repairExecutedQty = repair.ExecutedQty;
                                        classification = IsFilledStatus(repair.Status) ? "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN" : "ACCOUNT_REDUCE_ONLY_EXIT_SUBMITTED";
                                        blocker = IsFilledStatus(repair.Status) ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED";
                                    }
                                    else
                                    {
                                        repairOrderId = "NONE";
                                        repairStatus = repair == null ? "NULL_REPAIR_ORDER_RESULT" : SafeText(FirstNonNone(repair.ErrorClass, repair.Error), "EXCHANGE_REJECTION");
                                        repairOrigQty = 0m;
                                        repairExecutedQty = 0m;
                                        classification = "ACCOUNT_REDUCE_ONLY_EXIT_REJECTED";
                                        blocker = "API_REJECTED_CODED";
                                    }
                                }
                                else if (CanSubmitAccountReduceOnlyRepair(session, pos, symbolOpenOrders, allOpenOrdersError, allOrdersError, tradesError, incomeError))
                                {
                                    string closeSide = pos.PositionAmt > 0m ? "SELL" : "BUY";
                                    string repairClientOrderId = BuildAccountReduceOnlyRepairClientOrderId(symbol);
                                    BinanceOrderResult repair = string.Equals(session.CloseReason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase) || string.Equals(session.CloseReason, "SECONDARY_INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase)
                                        ? PlaceReduceOnlyLimitExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId)
                                        : PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId);
                                    session.RepriceReason = "RESIDUAL_POSITION_REDUCE_ONLY_EXIT_AFTER_PARTIAL_CLOSE";
                                    session.RepriceBudgetVerdict = "EXIT_REPRICE_NOT_SPENT_RESIDUAL_EXIT";
                                    if (repair != null && repair.Success)
                                    {
                                        session.ActiveExitOrderId = repair.OrderId;
                                        session.ActiveExitClientOrderId = SafeText(repair.ClientOrderId, repairClientOrderId);
                                        session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(repair.Status);
                                        ResetReduceOnlyExitRepriceBudget(session, "NEW_ACCOUNT_REDUCE_ONLY_EXIT_BUDGET_RESET");
                                        repairOrderId = repair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                        repairClientOrderIdEvidence = SafeText(repair.ClientOrderId, repairClientOrderId);
                                        repairStatus = SafeText(repair.Status, "NEW");
                                        repairOrigQty = repair.OrigQty;
                                        repairExecutedQty = repair.ExecutedQty;
                                        classification = IsFilledStatus(repair.Status) ? "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN" : "ACCOUNT_REDUCE_ONLY_EXIT_RESUBMITTED_AFTER_PARTIAL_CLOSE";
                                        blocker = IsFilledStatus(repair.Status) ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED";
                                    }
                                    else
                                    {
                                        repairOrderId = previousRepair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                        repairStatus = repair == null ? "NULL_REPAIR_ORDER_RESULT" : SafeText(FirstNonNone(repair.ErrorClass, repair.Error), "EXCHANGE_REJECTION");
                                        repairOrigQty = previousRepair.OrigQty;
                                        repairExecutedQty = previousRepair.ExecutedQty;
                                        classification = "ACCOUNT_REDUCE_ONLY_EXIT_REJECTED";
                                        blocker = "API_REJECTED_CODED";
                                    }
                                }
                                else
                                {
                                    classification = latestApexOpenAfterRepair
                                        ? "ACCOUNT_POSITION_REOPENED_AFTER_FILLED_REPAIR_UNSAFE"
                                        : "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_POSITION_STILL_OPEN";
                                    blocker = latestApexOpenAfterRepair
                                        ? "POSITION_SAFETY_UNKNOWN"
                                        : "ACCOUNT_REDUCE_ONLY_REPAIR_FILLED_BUT_POSITION_STILL_OPEN";
                                }
                            }
                            else if (IsClosedPartialKnownOwnReduceOnlyExitOrder(previousRepair)
                                && CanSubmitAccountReduceOnlyRepair(session, pos, symbolOpenOrders, allOpenOrdersError, allOrdersError, tradesError, incomeError))
                            {
                                string closeSide = pos.PositionAmt > 0m ? "SELL" : "BUY";
                                string repairClientOrderId = BuildAccountReduceOnlyRepairClientOrderId(symbol);
                                BinanceOrderResult repair = string.Equals(session.CloseReason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase) || string.Equals(session.CloseReason, "SECONDARY_INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase)
                                        ? PlaceReduceOnlyLimitExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId)
                                        : PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId);
                                if (repair != null && repair.Success)
                                {
                                    session.ActiveExitOrderId = repair.OrderId;
                                    session.ActiveExitClientOrderId = SafeText(repair.ClientOrderId, repairClientOrderId);
                                    session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(repair.Status);
                                    ResetReduceOnlyExitRepriceBudget(session, "NEW_ACCOUNT_REDUCE_ONLY_EXIT_BUDGET_RESET");
                                    repairOrderId = repair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                    repairClientOrderIdEvidence = SafeText(repair.ClientOrderId, repairClientOrderId);
                                    repairStatus = SafeText(repair.Status, "NEW");
                                    repairOrigQty = repair.OrigQty;
                                    repairExecutedQty = repair.ExecutedQty;
                                    classification = IsFilledStatus(repair.Status) ? "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN" : "ACCOUNT_REDUCE_ONLY_EXIT_SUBMITTED";
                                    blocker = IsFilledStatus(repair.Status) ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED";
                                }
                                else
                                {
                                    repairOrderId = previousRepair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                    repairStatus = repair == null ? "NULL_REPAIR_ORDER_RESULT" : SafeText(FirstNonNone(repair.ErrorClass, repair.Error), "EXCHANGE_REJECTION");
                                    repairOrigQty = previousRepair.OrigQty;
                                    repairExecutedQty = previousRepair.ExecutedQty;
                                    classification = "ACCOUNT_REDUCE_ONLY_EXIT_REJECTED";
                                    blocker = "API_REJECTED_CODED";
                                }
                            }
                            else if (IsClosedPartialKnownOwnReduceOnlyExitOrder(previousRepair))
                            {
                                classification = "ACCOUNT_REDUCE_ONLY_PARTIAL_EXIT_REMAINDER_REQUIRES_REPAIR";
                                blocker = "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED";
                            }
                            else if (IsRejectedOrderStatus(previousRepair.Status))
                            {
                                classification = "ACCOUNT_REDUCE_ONLY_EXIT_REJECTED";
                                blocker = "API_REJECTED_CODED";
                            }
                        }
                        else if (IsFreshEntryStillWithinProtectiveHoldWindow(session, latestApexEntryForPosition))
                        {
                            // Freshly filled, still inside its intended hold window and has no prior
                            // exit-order history -- this is normal "just entered, holding" state, not
                            // an orphaned position that needs emergency repair. Leave it alone; the
                            // real exit (with a specific CloseReason) is placed by
                            // TryPlaceKnownApexManagedExitIfDue / PlacePrimaryExitOrder once an exit
                            // condition actually triggers.
                            classification = "ACCOUNT_REDUCE_ONLY_EXIT_DEFERRED_WITHIN_HOLD_WINDOW";
                            blocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                        }
                        else if (CanSubmitAccountReduceOnlyRepair(session, pos, symbolOpenOrders, allOpenOrdersError, allOrdersError, tradesError, incomeError))
                        {
                            string closeSide = pos.PositionAmt > 0m ? "SELL" : "BUY";
                            string repairClientOrderId = BuildAccountReduceOnlyRepairClientOrderId(symbol);
                            if (string.IsNullOrWhiteSpace(session.CloseReason) || string.Equals(session.CloseReason, "NONE", StringComparison.OrdinalIgnoreCase))
                                session.CloseReason = "ACCOUNT_POSITION_REPAIR_EXIT";
                            BinanceOrderResult repair = string.Equals(session.CloseReason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase) || string.Equals(session.CloseReason, "SECONDARY_INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase)
                                ? PlaceReduceOnlyLimitExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId)
                                : PlaceReduceOnlyMakerExitOrder(client, symbol, closeSide, Math.Abs(pos.PositionAmt), repairClientOrderId);
                            if (repair != null && repair.Success)
                            {
                                session.ActiveExitOrderId = repair.OrderId;
                                session.ActiveExitClientOrderId = SafeText(repair.ClientOrderId, repairClientOrderId);
                                session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(repair.Status);
                                ResetReduceOnlyExitRepriceBudget(session, "NEW_ACCOUNT_REDUCE_ONLY_EXIT_BUDGET_RESET");
                                repairOrderId = repair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                repairClientOrderIdEvidence = SafeText(repair.ClientOrderId, repairClientOrderId);
                                repairStatus = SafeText(repair.Status, "NEW");
                                classification = IsFilledStatus(repair.Status) ? "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN" : "ACCOUNT_REDUCE_ONLY_EXIT_SUBMITTED";
                                blocker = IsFilledStatus(repair.Status) ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED";
                            }
                            else
                            {
                                repairOrderId = "NONE";
                                repairStatus = repair == null ? "NULL_REPAIR_ORDER_RESULT" : SafeText(FirstNonNone(repair.ErrorClass, repair.Error), "EXCHANGE_REJECTION");
                                classification = "ACCOUNT_REDUCE_ONLY_EXIT_REJECTED";
                                blocker = "API_REJECTED_CODED";
                            }
                        }
                        else if (string.Equals(SafeText(session.ExchangeHistoryBlocker, "NONE"), "API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase))
                        {
                            classification = "ACCOUNT_REDUCE_ONLY_EXIT_REJECTED";
                            blocker = "API_REJECTED_CODED";
                        }
                        else if (symbolOpenOrders != null && symbolOpenOrders.Count > 0)
                        {
                            blocker = "ORPHAN_ORDER_OWNER_UNKNOWN";
                        }
                        else if (string.Equals(globalBlocker, "OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                        {
                            blocker = "OPEN_ORDERS_QUERY_FAILED";
                        }
                        else if (!IsAccountPositionSafetyKnown(session, pos))
                        {
                            blocker = "POSITION_SAFETY_UNKNOWN";
                        }
                    }

                    if (!string.Equals(blocker, "ORPHAN_POSITION_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(blocker, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(globalBlocker, "ORPHAN_POSITION_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase))
                        globalBlocker = blocker;
                    if ((string.Equals(blocker, "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(blocker, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(blocker, "POSITION_SAFETY_UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(blocker, "ACCOUNT_REDUCE_ONLY_REPAIR_FILLED_BUT_POSITION_STILL_OPEN", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(blocker, "API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase))
                        && string.Equals(globalBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                        globalBlocker = blocker;

                    evidence.Add(new AccountPositionEvidence
                    {
                        Symbol = symbol,
                        Side = pos.PositionAmt < 0m ? "SHORT" : "LONG",
                        PositionAmt = pos.PositionAmt,
                        EntryPrice = pos.EntryPrice,
                        MarkPrice = pos.MarkPrice,
                        UnrealizedPnl = pos.UnrealizedProfit,
                        OpenOrderCount = symbolOpenOrders.Count,
                        TradeCount = trades == null ? 0 : trades.Count,
                        IncomeCount = income == null ? 0 : income.Count,
                        Classification = classification,
                        RepairOrderId = repairOrderId,
                        RepairClientOrderId = repairClientOrderIdEvidence,
                        RepairStatus = repairStatus,
                        RepairOrigQty = repairOrigQty,
                        RepairExecutedQty = repairExecutedQty,
                        LatestApexOpenOrderId = latestApexOpenOrderId,
                        LatestApexOpenClientOrderId = latestApexOpenClientOrderId,
                        LatestApexOpenAfterRepair = latestApexOpenAfterRepair,
                        Blocker = blocker
                    });
                }

                if (anyApexOwned && !historyQueryFailed && string.Equals(globalBlocker, "ORPHAN_POSITION_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    globalBlocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";

                if (AllAccountPositionsAreFilledRepairRescan(evidence)
                    && ConfirmAccountFlatAfterFilledRepair(client))
                {
                    string repairedSummary = BuildAccountPositionSummary(evidence);
                    session.ExchangeOpenPositionCount = 0;
                    session.ExchangeOpenPositionsSummary = "NONE";
                    session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
                    session.ExchangeHistoryHydrationState = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                    session.ExchangeHistoryLookbackUtc = DateTime.UtcNow.AddHours(-48).ToString("O");
                    session.ExchangeHistoryBlocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                    session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(allOpenOrders, allOpenOrdersError);
                    session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
                    session.ExchangeOpenOrderCount = 0;
                    session.OpenOrderIds = "NONE";
                    if (TryCompleteFlatAccountRepairEvaluationDebt(session))
                        return false;
                    ApplyAccountLifecycleReconciliationBlocker(session);
                    return true;
                }

                session.ExchangeOpenPositionCount = evidence.Count;
                session.ExchangeOpenPositionsSummary = BuildAccountPositionSummary(evidence);
                session.ExchangePositionReconciliationState = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                session.ExchangeHistoryHydrationState = BuildAccountHistoryHydrationState(evidence, globalBlocker);
                session.ExchangeHistoryLookbackUtc = DateTime.UtcNow.AddHours(-48).ToString("O");
                session.ExchangeHistoryBlocker = FirstNonNone(globalBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED");
                session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(allOpenOrders, allOpenOrdersError);
                if (TryApplyKnownApexOpenPositionContractStaticRuntime.TryApplyKnownApexOpenPositionContractStatic(session, evidence, allOpenOrders))
                    return false;
                this.owner.ApplyAccountWideExchangePositionBlocker(session);
                return true;
            }

            private static bool AllAccountPositionsAreFilledRepairRescan(List<AccountPositionEvidence> evidence)
            {
                if (evidence == null || evidence.Count == 0)
                    return false;
                for (int i = 0; i < evidence.Count; i++)
                {
                    AccountPositionEvidence e = evidence[i];
                    if (e == null)
                        return false;
                    bool filledRepair = IsFilledStatus(e.RepairStatus)
                        && !string.Equals(SafeText(e.RepairOrderId, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                        && !e.LatestApexOpenAfterRepair;
                    bool rescanClass = string.Equals(SafeText(e.Classification, "NONE"), "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(SafeText(e.Classification, "NONE"), "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_POSITION_STILL_OPEN", StringComparison.OrdinalIgnoreCase);
                    if (!filledRepair || !rescanClass)
                        return false;
                }
                return true;
            }

            private static bool ConfirmAccountFlatAfterFilledRepair(UnifiedExchangeClient client)
            {
                if (client == null)
                    return false;
                try
                {
                    System.Threading.Thread.Sleep(250);
                    string positionsError;
                    List<BinanceFuturesPosition> positions = client.GetFuturesPositions(out positionsError);
                    if (!string.IsNullOrWhiteSpace(positionsError))
                        return false;
                    if (positions == null)
                        return true;
                    for (int i = 0; i < positions.Count; i++)
                    {
                        BinanceFuturesPosition p = positions[i];
                        if (p != null && p.HasOpenPosition && p.PositionAmt != 0m)
                            return false;
                    }
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            private static BinanceOrderResult FindLatestApexOpenOrder(List<BinanceOrderResult> orders)
            {
                if (orders == null || orders.Count == 0)
                    return null;
                BinanceOrderResult latest = null;
                for (int i = 0; i < orders.Count; i++)
                {
                    BinanceOrderResult order = orders[i];
                    if (order == null)
                        continue;
                    if (!IsFilledStatus(order.Status))
                        continue;
                    if (!IsApexOpenClientOrderId(order.ClientOrderId))
                        continue;
                    if (latest == null || order.UpdateTimeMs >= latest.UpdateTimeMs)
                        latest = order;
                }
                return latest;
            }

            private static bool IsOrderAfter(BinanceOrderResult candidate, BinanceOrderResult previous)
            {
                if (candidate == null || previous == null)
                    return false;
                if (candidate.UpdateTimeMs > 0L && previous.UpdateTimeMs > 0L)
                    return candidate.UpdateTimeMs > previous.UpdateTimeMs;
                if (candidate.OrderId > 0L && previous.OrderId > 0L)
                    return candidate.OrderId > previous.OrderId;
                return false;
            }

            private static bool CanSubmitAccountReduceOnlyRepair(
                ExecutionSessionState session,
                BinanceFuturesPosition position,
                List<BinanceOrderResult> symbolOpenOrders,
                string allOpenOrdersError,
                string allOrdersError,
                string tradesError,
                string incomeError)
            {
                if (!string.IsNullOrWhiteSpace(allOpenOrdersError)
                    || !string.IsNullOrWhiteSpace(allOrdersError)
                    || !string.IsNullOrWhiteSpace(tradesError)
                    || !string.IsNullOrWhiteSpace(incomeError))
                    return false;
                if (IsAccountReduceOnlyRepairFrozenAfterApiReject(session))
                    return false;
                if (symbolOpenOrders != null && symbolOpenOrders.Count > 0)
                    return false;
                return IsAccountPositionSafetyKnown(session, position);
            }

            // BUGFIX (2026-07-12): a position this same session just filled has zero open orders
            // for its symbol for the entire intended hold window -- by design, PlacePrimaryExitOrder
            // (HTE/trailing/invalidation/dynamic/capture) only places an exit once a real exit
            // condition triggers. CanSubmitAccountReduceOnlyRepair() only checks "no open orders +
            // position safety known", which is equally true during that whole normal hold window, so
            // the first account-wide reconciliation cycle after any entry fill was submitting a
            // full-size reduce-only maker exit order immediately, at the current best bid/ask -- see
            // live_economic_consequence_ledger.jsonl session P8DEE0112DB188A8 (ARBUSDT SHORT 4h,
            // ExpectedHoldTimeSec=3600, actually closed after 51.87s). That resting order fills
            // whenever price briefly touches it and never goes through session.CloseReason, so the
            // close reconciles to the generic EXCHANGE_POSITION_CLOSED fallback.
            // Use the same hold-time formula TryPlaceKnownApexManagedExitIfDue already uses for the
            // legitimate managed exit, gated on the best available fill-time evidence: prefer local
            // session state, else fall back to the exchange-sourced entry order's own fill time so a
            // genuine post-restart orphan (where local state is unknown) is still protected
            // immediately instead of being blocked by this gate.
            private static bool IsFreshEntryStillWithinProtectiveHoldWindow(ExecutionSessionState session, BinanceOrderResult latestApexEntryForPosition)
            {
                if (session == null)
                    return false;
                DateTime buyFilled;
                bool haveKnownFillTime = DateTime.TryParse(
                    session.BuyFilledAtUtc,
                    null,
                    System.Globalization.DateTimeStyles.RoundtripKind,
                    out buyFilled);
                if (!haveKnownFillTime && latestApexEntryForPosition != null && latestApexEntryForPosition.UpdateTimeMs > 0L)
                {
                    buyFilled = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(latestApexEntryForPosition.UpdateTimeMs);
                    haveKnownFillTime = true;
                }
                if (!haveKnownFillTime)
                    return false;
                double heldSeconds = (DateTime.UtcNow - buyFilled.ToUniversalTime()).TotalSeconds;
                int effectiveHoldTimeSec = session.EntryRegimeFamilyFit < 0.65
                    ? ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon) / 2
                    : ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon);
                return heldSeconds < effectiveHoldTimeSec;
            }

            private static bool IsClosedPartialKnownOwnReduceOnlyExitOrder(BinanceOrderResult order)
            {
                if (order == null || order.ExecutedQty <= 0m)
                    return false;
                if (!IsApexReduceOnlyExitClientOrderId(order.ClientOrderId))
                    return false;
                if (!IsRejectedOrderStatus(order.Status))
                    return false;
                if (!string.Equals(SafeText(order.Type, "LIMIT"), "LIMIT", StringComparison.OrdinalIgnoreCase))
                    return false;
                return string.Equals(SafeText(order.TimeInForce, "GTX"), "GTX", StringComparison.OrdinalIgnoreCase);
            }

            private static bool IsAccountReduceOnlyRepairFrozenAfterApiReject(ExecutionSessionState session)
            {
                if (session == null)
                    return false;
                if (!string.Equals(SafeText(session.ExchangeHistoryBlocker, "NONE"), "API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase))
                    return false;

                string summary = SafeText(session.ExchangeOpenPositionsSummary, string.Empty);
                if (summary.IndexOf("class=REDUCE_ONLY_REJECTED", StringComparison.OrdinalIgnoreCase) < 0)
                    return false;

                // Pre-fix API_REJECTED_CODED had no accepted repair order and no error detail
                // because Binance rejected an overlong newClientOrderId before creating an order.
                // Allow exactly one post-fix attempt from that stale state, then freeze again if
                // Binance returns a concrete rejection status/error on the next readback.
                if (summary.IndexOf(":repair=NONE:status=NONE:blocker=API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;

                return true;
            }
        }
    }
}
