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
        /// RefreshAccountWideExchangeTruthBeforeFinalProjectionRuntime: 5 members, 352 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 0 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class RefreshAccountWideExchangeTruthBeforeFinalProjectionRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal RefreshAccountWideExchangeTruthBeforeFinalProjectionRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            internal static bool RefreshAccountWideExchangeTruthBeforeFinalProjection(ExecutionSessionState session, UnifiedExchangeClient client)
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
                    ApplyAccountWideExchangePositionBlockerStatic(session);
                    return true;
                }

                var openPositions = positions == null
                    ? new List<BinanceFuturesPosition>()
                    : positions.Where(p => p != null && p.HasOpenPosition && p.PositionAmt != 0m).ToList();
                AddTrackedSymbolPositionIfMissing(session, client, openPositions);
                string previousOpenPositionsSummary = SafeText(session.ExchangeOpenPositionsSummary, string.Empty);

                string openOrdersError;
                List<BinanceOrderResult> openOrders = client.GetAllOpenOrders(out openOrdersError);
                session.ExchangeOpenOrderCount = openOrders == null ? 0 : openOrders.Count;
                session.OpenOrderIds = BuildOpenOrderIdList(openOrders);
                session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(openOrders, openOrdersError);
                string staleEntryCancel = CancelExpiredApexEntryOpenOrdersForManagedTtl(client, openPositions, openOrders);
                if (!string.Equals(staleEntryCancel, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    session.SurvivorProductReadbackBundle = SetDelimitedValue(
                        SafeText(session.SurvivorProductReadbackBundle, string.Empty),
                        "managed_stale_entry_cancel",
                        staleEntryCancel);
                    openOrders = client.GetAllOpenOrders(out openOrdersError);
                    session.ExchangeOpenOrderCount = openOrders == null ? 0 : openOrders.Count;
                    session.OpenOrderIds = BuildOpenOrderIdList(openOrders);
                    session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(openOrders, openOrdersError);
                }
                string managedOverCapCancel = CancelExpiredApexEntryOpenOrdersForManagedOverCap(client, openPositions, openOrders);
                if (!string.Equals(managedOverCapCancel, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    session.SurvivorProductReadbackBundle = SetDelimitedValue(
                        SafeText(session.SurvivorProductReadbackBundle, string.Empty),
                        "managed_over_cap_entry_cancel",
                        managedOverCapCancel);
                    openOrders = client.GetAllOpenOrders(out openOrdersError);
                    session.ExchangeOpenOrderCount = openOrders == null ? 0 : openOrders.Count;
                    session.OpenOrderIds = BuildOpenOrderIdList(openOrders);
                    session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(openOrders, openOrdersError);
                }

                if (openPositions.Count > 0)
                {
                    var evidence = new List<AccountPositionEvidence>();
                    string globalBlocker = string.IsNullOrWhiteSpace(openOrdersError)
                        ? "ORPHAN_POSITION_OWNER_UNKNOWN"
                        : "OPEN_ORDERS_QUERY_FAILED";
                    for (int i = 0; i < openPositions.Count; i++)
                    {
                        BinanceFuturesPosition pos = openPositions[i];
                        if (pos == null)
                            continue;
                        string symbol = SafeText(pos.Symbol, "UNKNOWN");
                        List<BinanceOrderResult> symbolOpenOrders = openOrders == null
                            ? new List<BinanceOrderResult>()
                            : openOrders.Where(o => o != null && string.Equals(SafeText(o.Symbol, string.Empty), symbol, StringComparison.OrdinalIgnoreCase)).ToList();
                        string allOrdersError;
                        string tradesError;
                        List<BinanceOrderResult> symbolOrders = client.GetAllOrders(symbol, 1000, out allOrdersError);
                        List<BinanceUserTradeResult> symbolTrades = client.GetUserTrades(symbol, 1000, out tradesError);
                        BinanceOrderResult latestApexEntryForPosition = string.IsNullOrWhiteSpace(allOrdersError) && string.IsNullOrWhiteSpace(tradesError)
                            ? FindLatestApexEntryOrderForOpenPosition(pos, symbolOrders, symbolTrades)
                            : null;
                        BinanceOrderResult activeRepair = FindAccountReduceOnlyRepairOrder(symbolOpenOrders);
                        bool activeRepairOpen = activeRepair != null && IsLiveExitOrderStatus(activeRepair.Status);
                        string classification = activeRepairOpen ? "ACCOUNT_REDUCE_ONLY_EXIT_PENDING" : "ORPHAN_POSITION_OWNER_UNKNOWN";
                        string blocker = activeRepairOpen ? "EXCHANGE_POSITION_REPAIR_ORDER_PENDING" : "ORPHAN_POSITION_OWNER_UNKNOWN";
                        if (!string.IsNullOrWhiteSpace(allOrdersError) || !string.IsNullOrWhiteSpace(tradesError))
                        {
                            classification = "USER_TRADES_QUERY_FAILED";
                            blocker = "USER_TRADES_QUERY_FAILED";
                            globalBlocker = "USER_TRADES_QUERY_FAILED";
                        }
                        else if (!activeRepairOpen
                            && (latestApexEntryForPosition != null
                                || HasApexOrderEvidence(session, symbol, symbolOrders)
                                || HasLocalApexEntryFillEvidence(session, pos)))
                        {
                            classification = "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY";
                            blocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                            if (string.Equals(globalBlocker, "ORPHAN_POSITION_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase))
                                globalBlocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                        }
                        string latestApexOpenOrderId = latestApexEntryForPosition == null || latestApexEntryForPosition.OrderId <= 0L
                            ? "NONE"
                            : latestApexEntryForPosition.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        string latestApexOpenClientOrderId = latestApexEntryForPosition == null
                            ? "NONE"
                            : SafeText(latestApexEntryForPosition.ClientOrderId, "NONE");
                        if (activeRepairOpen)
                        {
                            globalBlocker = "EXCHANGE_POSITION_REPAIR_ORDER_PENDING";
                            session.ActiveExitOrderId = activeRepair.OrderId;
                            session.ActiveExitClientOrderId = SafeText(activeRepair.ClientOrderId, "NONE");
                            session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(activeRepair.Status);
                            ResetStaleReduceOnlyExitRepriceBudgetForAdoptedOrder(session, activeRepair);
                            BinanceOrderResult repricedRepair;
                            if (TryRepriceKnownOwnReduceOnlyExit(session, client, pos, activeRepair, symbolOpenOrders, out repricedRepair))
                            {
                                if (repricedRepair != null && repricedRepair.Success)
                                {
                                    activeRepair = repricedRepair;
                                    globalBlocker = "EXCHANGE_POSITION_REPAIR_ORDER_REPRICED";
                                    classification = IsFilledStatus(repricedRepair.Status) ? "ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN" : "ACCOUNT_REDUCE_ONLY_EXIT_REPRICED";
                                    blocker = IsFilledStatus(repricedRepair.Status) ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : "EXCHANGE_POSITION_REPAIR_ORDER_REPRICED";
                                }
                                else
                                {
                                    globalBlocker = "API_REJECTED_CODED";
                                    classification = "ACCOUNT_REDUCE_ONLY_EXIT_REPRICE_REJECTED";
                                    blocker = "API_REJECTED_CODED";
                                }
                            }
                        }
                        evidence.Add(new AccountPositionEvidence
                        {
                            Symbol = symbol,
                            Side = pos.PositionAmt < 0m ? "SHORT" : "LONG",
                            PositionAmt = pos.PositionAmt,
                            EntryPrice = pos.EntryPrice,
                            MarkPrice = pos.MarkPrice,
                            UnrealizedPnl = pos.UnrealizedProfit,
                            OpenOrderCount = symbolOpenOrders.Count,
                            TradeCount = symbolTrades == null ? 0 : symbolTrades.Count,
                            IncomeCount = 0,
                            Classification = classification,
                            RepairOrderId = activeRepair == null ? "NONE" : activeRepair.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            RepairClientOrderId = activeRepair == null ? "NONE" : SafeText(activeRepair.ClientOrderId, "NONE"),
                            RepairStatus = activeRepair == null ? "NONE" : SafeText(activeRepair.Status, "UNKNOWN"),
                            RepairOrigQty = activeRepair == null ? 0m : activeRepair.OrigQty,
                            RepairExecutedQty = activeRepair == null ? 0m : activeRepair.ExecutedQty,
                            LatestApexOpenOrderId = latestApexOpenOrderId,
                            LatestApexOpenClientOrderId = latestApexOpenClientOrderId,
                            LatestApexOpenAfterRepair = false,
                            Blocker = blocker
                        });
                    }

                    session.ExchangeOpenPositionCount = evidence.Count;
                    session.ExchangeOpenPositionsSummary = BuildAccountPositionSummary(evidence);
                    session.ExchangePositionReconciliationState = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                    session.ExchangeHistoryHydrationState = BuildAccountHistoryHydrationState(evidence, globalBlocker);
                    session.ExchangeHistoryLookbackUtc = DateTime.UtcNow.AddHours(-48).ToString("O");
                    session.ExchangeHistoryBlocker = globalBlocker;
                    if (TryApplyKnownApexOpenPositionContractStaticRuntime.TryApplyKnownApexOpenPositionContractStatic(session, evidence, openOrders))
                        return true;
                    ApplyAccountWideExchangePositionBlockerStatic(session);
                    return true;
                }

                session.ExchangeOpenPositionCount = 0;
                session.ExchangeOpenPositionsSummary = "NONE";
                session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";

                if (!string.IsNullOrWhiteSpace(openOrdersError))
                {
                    session.ExchangeHistoryHydrationState = "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED";
                    session.ExchangeHistoryLookbackUtc = DateTime.UtcNow.AddHours(-48).ToString("O");
                    session.ExchangeHistoryBlocker = "OPEN_ORDERS_QUERY_FAILED";
                    session.OpenOrderReconciliationState = "OPEN_ORDERS_QUERY_FAILED";
                    ApplyAccountWideExchangeOpenOrderBlockerStatic(session);
                    return true;
                }

                if (openOrders != null && openOrders.Count > 0)
                {
                    if (TryAdoptKnownApexOpenEntryOrder(session, openOrders, openOrdersError))
                        return false;
                    session.ExchangeHistoryHydrationState = "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED";
                    session.ExchangeHistoryLookbackUtc = DateTime.UtcNow.AddHours(-48).ToString("O");
                    session.ExchangeHistoryBlocker = BuildAccountOpenOrderExactBlocker(openOrders, openOrdersError);
                    session.OpenOrderReconciliationState = BuildAccountOpenOrderReconciliationState(openOrders, openOrdersError);
                    ApplyAccountWideExchangeOpenOrderBlockerStatic(session);
                    return true;
                }

                session.ExchangeOpenOrderCount = 0;
                session.OpenOrderIds = "NONE";
                session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
                session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
                if (TryCompleteKnownApexFlatExitFromExchange(session, client, previousOpenPositionsSummary))
                    return false;
                if (string.Equals(SafeText(session.ExchangeHistoryBlocker, "NONE"), "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExchangeHistoryBlocker, "NONE"), "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeText(session.ExchangeHistoryBlocker, "NONE"), "OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase))
                {
                    session.ExchangeHistoryHydrationState = "NO_OPEN_EXCHANGE_POSITION";
                    session.ExchangeHistoryBlocker = "NONE";
                }
                RunClosedProofEvaluationIfActive(session, client);
                ApplyAccountWideFlatPositionContract(session, previousOpenPositionsSummary);
                return false;
            }

            private static void ApplyAccountWideExchangeOpenOrderBlockerStatic(ExecutionSessionState session)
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
                session.ExchangeReconciliationState = "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED";
                session.ProofHydrationState = "LOCAL_PROOF_STATE_NOT_RECONCILED";
                session.OrphanOrderAction = string.Equals(SafeText(session.OpenOrderReconciliationState, "NONE"), "ORPHAN_ORDER_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    ? "BLOCK_NEW_ORDER_UNTIL_OWNER_RECONCILED"
                    : "NONE";
                session.EntryRootCause = blocker + "|EXCHANGE_OPEN_ORDERS_NOT_RECONCILED|ENTRY_QUALITY_NOT_PROVEN";
                session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
                session.PermanentAutonomyBlocker = blocker;
                session.PermanentAutonomyNextAction = next;
                session.SurvivorProductReadbackBundle = ApplyAccountWideReadbackProjection(session, SafeText(session.SurvivorProductReadbackBundle, string.Empty), blocker, next);
            }

            private static string CancelExpiredApexEntryOpenOrdersForManagedTtl(UnifiedExchangeClient client, List<BinanceFuturesPosition> openPositions, List<BinanceOrderResult> openOrders)
            {
                if (client == null || openOrders == null || openOrders.Count == 0)
                    return "NONE";
                var livePositionSymbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (openPositions != null)
                {
                    for (int i = 0; i < openPositions.Count; i++)
                    {
                        BinanceFuturesPosition position = openPositions[i];
                        if (position != null && position.HasOpenPosition && position.PositionAmt != 0m)
                            livePositionSymbols.Add(SafeText(position.Symbol, "UNKNOWN"));
                    }
                }
                List<BinanceOrderResult> entryOrders = BuildKnownApexOpenEntryOrders(openOrders);
                var results = new List<string>();
                for (int i = 0; i < entryOrders.Count; i++)
                {
                    BinanceOrderResult order = entryOrders[i];
                    // EdgeLibrary's own entries (EL_ENTRY_ prefix) use a dedicated, wider TTL
                    // (ExecutionParams.GetElEntryMaxPendingAgeSec(), default 300s) instead of the shared
                    // passiveMakerMaxPendingAgeSec (25s) -- added 2026-07-19 (execution-quality
                    // investigation): the shared constant also gates the LEGACY horizon session's entry
                    // re-price loop, so widening it directly would have silently changed legacy timing too.
                    // EdgeLibrary's funding-harvest edge holds positions ~48h -- a few extra minutes of
                    // patience for a passive maker order to actually get touched costs nothing material to
                    // the edge's alpha window, but 25s was observed live cancelling the vast majority of
                    // altcoin maker entries before the market ever traded through the resting price.
                    bool isElEntry = order != null && order.ClientOrderId != null
                        && order.ClientOrderId.StartsWith("EL_ENTRY_", StringComparison.OrdinalIgnoreCase);
                    int ttlSecForOrder = isElEntry ? ExecutionParams.GetElEntryMaxPendingAgeSec() : ExecutionParams.GetPassiveMakerMaxPendingAgeSec();
                    if (order == null
                        || order.OrderId <= 0L
                        || !IsLiveEntryOrderStatus(order.Status)
                        || BuildOrderAgeSeconds(order) < ttlSecForOrder)
                        continue;
                    string symbol = SafeText(order.Symbol, "UNKNOWN");
                    if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (order.ExecutedQty > 0m)
                    {
                        if (!livePositionSymbols.Contains(symbol)
                            || !string.Equals(SafeText(order.Status, "NONE"), "PARTIALLY_FILLED", StringComparison.OrdinalIgnoreCase))
                            continue;
                        BinanceOrderResult partialCancel = client.CancelOrder(symbol, order.OrderId);
                        string partialStatus = partialCancel != null && partialCancel.Success ? "CANCELLED" : "CANCEL_FAILED";
                        if (partialCancel != null && !string.IsNullOrWhiteSpace(partialCancel.Status))
                            partialStatus = partialCancel.Status;
                        results.Add(symbol + ":" + order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + partialStatus + ":PARTIAL_ENTRY_REMAINDER_TTL");
                        continue;
                    }
                    if (livePositionSymbols.Contains(symbol))
                        continue;
                    BinanceOrderResult cancel = client.CancelOrder(symbol, order.OrderId);
                    string status = cancel != null && cancel.Success ? "CANCELLED" : "CANCEL_FAILED";
                    if (cancel != null && !string.IsNullOrWhiteSpace(cancel.Status))
                        status = cancel.Status;
                    results.Add(symbol + ":" + order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + status + ":STALE_ENTRY_TTL");
                }
                return results.Count == 0 ? "NONE" : string.Join(",", results.ToArray());
            }

            private static string CancelExpiredApexEntryOpenOrdersForManagedOverCap(UnifiedExchangeClient client, List<BinanceFuturesPosition> openPositions, List<BinanceOrderResult> openOrders)
            {
                if (client == null || openOrders == null || openOrders.Count == 0)
                    return "NONE";
                int positionSlots = openPositions == null ? 0 : openPositions.Count;
                // ImmediateParallelMakerSlots (discovery_policy.json StrategyParameters.MaxParallelSlots,
                // live value 5) is a legacy horizon concept for that system's own small concurrency budget.
                // EdgeLibrary governs its own concurrency separately via SizePortfolio/lib.Risk.MaxConcurrent
                // (can be 20-30) before any order is ever placed, so its EL_ENTRY_/EL_EXIT_ orders must be
                // excluded here -- otherwise this legacy cap sees EdgeLibrary's normal order volume as
                // permanent "over capacity" and starts cancelling EL_ENTRY_ orders at the old 25s
                // PassiveMakerMaxPendingAgeSec threshold, silently defeating GetElEntryMaxPendingAgeSec()
                // (300s) which only the sibling TTL canceller (CancelExpiredApexEntryOpenOrdersForManagedTtl)
                // honors. Found 2026-07-19 while investigating why that 300s fix had no observed effect.
                List<BinanceOrderResult> entryOrders = BuildKnownApexOpenEntryOrders(openOrders)
                    .Where(o => o != null && SafeText(o.ClientOrderId, string.Empty).IndexOf("EL_ENTRY_", StringComparison.OrdinalIgnoreCase) < 0)
                    .ToList();
                List<BinanceOrderResult> exitOrders = BuildKnownApexReduceOnlyExitOrders(openOrders)
                    .Where(o => o != null && SafeText(o.ClientOrderId, string.Empty).IndexOf("EL_EXIT_", StringComparison.OrdinalIgnoreCase) < 0)
                    .ToList();
                int activeSlots = Math.Max(positionSlots, exitOrders.Count) + entryOrders.Count;
                int excessSlots = activeSlots - ImmediateParallelMakerSlots;
                if (excessSlots <= 0)
                    return "NONE";

                var cancellable = entryOrders
                    .Where(o => o != null
                        && IsLiveEntryOrderStatus(o.Status)
                        && o.ExecutedQty <= 0m
                        && BuildOrderAgeSeconds(o) >= ExecutionParams.GetPassiveMakerMaxPendingAgeSec())
                    .OrderBy(o => BuildOrderTimeMs(o))
                    .ToList();
                if (cancellable.Count == 0)
                    return "NONE";

                var results = new List<string>();
                for (int i = 0; i < cancellable.Count && results.Count < excessSlots; i++)
                {
                    BinanceOrderResult order = cancellable[i];
                    string symbol = SafeText(order.Symbol, "UNKNOWN");
                    if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                        continue;
                    BinanceOrderResult cancel = client.CancelOrder(symbol, order.OrderId);
                    string status = cancel != null && cancel.Success ? "CANCELLED" : "CANCEL_FAILED";
                    if (cancel != null && !string.IsNullOrWhiteSpace(cancel.Status))
                        status = cancel.Status;
                    results.Add(symbol + ":" + order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + status + ":OVER_CAP_EXPIRED_ENTRY");
                }
                return results.Count == 0 ? "NONE" : string.Join(",", results.ToArray());
            }

            private static long BuildOrderTimeMs(BinanceOrderResult order)
            {
                if (order == null)
                    return 0L;
                if (order.TimeMs > 0L)
                    return order.TimeMs;
                return order.UpdateTimeMs;
            }
        }
    }
}
