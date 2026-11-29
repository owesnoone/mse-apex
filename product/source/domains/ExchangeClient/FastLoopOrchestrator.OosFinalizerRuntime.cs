using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// Real Binance TESTNET execution runtime.
    ///
    /// Orchestrates the full execution cycle on every autonomy pass:
    ///   Phase 2 - Market session lifecycle
    ///   Phase 3 - Order lifecycle (place -> track -> close)
    ///   Phase 4 - Position and P&L lifecycle
    ///   Phase 6 - Multi-edge readiness assessment
    ///
    /// State is persisted in runtime/live/execution_session_state.json each cycle
    /// so the machine is restart-safe and idempotent.
    ///
    /// Truthfulness laws:
    ///   - Session is STARTED only after BUY order is accepted by exchange
    ///   - Trade is OPEN only after exchange acceptance
    ///   - Position is ACTIVE only after FILLED status confirmed from exchange
    ///   - P&L is written only after exchange confirms SELL fill
    ///   - dryRun=true produces DRY_RUN_ACKNOWLEDGED - no fake fills, no fake pnl
    ///   - MULTI_EDGE_ACTIVE only after two real concurrent governed edges
    ///
    /// Hold time: 3600 seconds (1 hour) from BUY fill to SELL placement.
    /// Trade quantity: 1.0 LINK per testnet wave (above min notional, restart-safe).
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {


        private static bool IsOrderDoesNotExist(string error)
        {
            return !string.IsNullOrWhiteSpace(error) && (error.IndexOf("-2013", StringComparison.OrdinalIgnoreCase) >= 0 || error.IndexOf("Order does not exist", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string ExtractExchangeApiCode(string error)
        {
            string safe = SafeText(error, "NONE");
            int idx = safe.IndexOf("\"code\":", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                int start = idx + 7;
                while (start < safe.Length && (safe[start] == ' ' || safe[start] == '\t'))
                    start++;
                int end = start;
                if (end < safe.Length && safe[end] == '-')
                    end++;
                while (end < safe.Length && char.IsDigit(safe[end]))
                    end++;
                if (end > start)
                    return safe.Substring(start, end - start);
            }
            if (safe.IndexOf("-2013", StringComparison.OrdinalIgnoreCase) >= 0)
                return "-2013";
            if (safe.IndexOf("-1021", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("EXCHANGE_TIME_SYNC_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "-1021";
            return string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase) ? "NONE" : "QUERY_FAILED";
        }

        private static string ClassifyExchangeQueryError(string error)
        {
            if (IsOrderDoesNotExist(error))
                return "ORDER_NOT_FOUND";
            string safe = SafeText(error, "NONE");
            if (safe.IndexOf("-1021", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("EXCHANGE_TIME_SYNC_FAILED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXCHANGE_TIME_SYNC_FAILED";
            if (safe.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXCHANGE_TIMEOUT";
            return string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase) ? "NONE" : "EXCHANGE_QUERY_FAILED";
        }


        private static string ResolveEntryQualityVerdict(ExecutionSessionState session)
        {
            if (session == null)
                return "ENTRY_QUALITY_NOT_PROVEN";
            if (session.EntryReferencePrice <= 0m || session.TradeProofEntryFillPrice <= 0m)
                return "ENTRY_QUALITY_NOT_PROVEN";
            if (session.SymbolSpreadToleranceBps > 0m && session.TradeProofSpreadBps > session.SymbolSpreadToleranceBps)
                return "ENTRY_FAIL_SPREAD";
            string verdict = SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN");
            if (string.Equals(verdict, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_QUALITY_NOT_PROVEN";
            if (verdict.IndexOf("BAD_SPREAD", StringComparison.OrdinalIgnoreCase) >= 0 || (verdict.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0 && verdict.IndexOf("FAIL", StringComparison.OrdinalIgnoreCase) >= 0))
                return "ENTRY_FAIL_SPREAD";
            if (verdict.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_FAIL_SLIPPAGE";
            if (verdict.IndexOf("DRIFT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_FAIL_PRICE_DRIFT";
            if (verdict.IndexOf("EXPIRED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_EXPIRED";
            if (verdict.IndexOf("BLOCK", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_QUALITY_BLOCKED";
            if (verdict.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_OK_MAKER";
            if (verdict.IndexOf("TAKER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_TAKER_ROUTE_BLOCKED";
            if (verdict.IndexOf("RECONCILED", StringComparison.OrdinalIgnoreCase) >= 0
                || verdict.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0
                || verdict.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_QUALITY_NOT_PROVEN";
            return "ENTRY_QUALITY_NOT_PROVEN";
        }

        private static string BuildFastMakerPrecheckBlocker(ExecutionSessionState session, UnifiedExchangeClient client, string readback, string symbol)
        {
            if (session == null)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
            if (IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker))
                return "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
            if (UnifiedExchangeClient.GetAverageRttLast5Sec() > 1000.0)
                return "PING_GUARD_LATENCY_EXCEEDED";
            string safeSymbol = NormalizeMakerRouteSymbol(SafeText(symbol, SafeText(session.OwnerSymbol, "NONE")));
            string accountOpenOrderBlocker = RefreshAccountWideOpenOrderSubmitGuard(session, client);
            bool managedParallelCandidate = CanRunParallelWithManagedExposure(session, safeSymbol);
            if (!string.Equals(accountOpenOrderBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && managedParallelCandidate
                && IsTrueParallelManagedSessionMemoryBlocker(session.ExactBlocker, accountOpenOrderBlocker))
                accountOpenOrderBlocker = "NONE";
            if (!string.Equals(accountOpenOrderBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return accountOpenOrderBlocker;
            if (session.ExchangeOpenPositionCount > 0 && !managedParallelCandidate)
                return FirstNonNone(session.ExactBlocker, "ACTIVE_PROOF_POSITION_OPEN");
            if (session.ExchangeOpenOrderCount > 0 && !managedParallelCandidate)
                return FirstNonNone(session.ExactBlocker, "TESTNET_OPEN_ORDER_EXISTS");
            if (string.Equals(safeSymbol, "NONE", StringComparison.OrdinalIgnoreCase) || safeSymbol.Length == 0)
                return "NO_VALID_EXECUTION_SYMBOL";
            if (IsKnownIlliquidMakerTrapSymbol(safeSymbol))
                return "FAST_MAKER_PRECHECK_FAILED_ILLIQUID_MAKER_TRAP";
            if (HasActiveProofOrder(session) && !CanRunParallelWithManagedExposure(session, safeSymbol))
                return "SYMBOL_PROOF_ALREADY_OPEN";
            if (!safeSymbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                return safeSymbol.EndsWith("USDC", StringComparison.OrdinalIgnoreCase) ? "USDC_ROUTE_FROZEN_BY_OPERATOR" : "NO_VALID_EXECUTION_SYMBOL";

            string mainnet = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MainnetState), "LOCKED_NO_PROOF");
            if (!string.Equals(mainnet, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mainnet, "LOCKED", StringComparison.OrdinalIgnoreCase))
                return "MAINNET_NOT_LOCKED";

            string route = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.BestExecutionRoute),
                ExtractDelimitedValue(readback, ReadbackKeys.BestFeeRoute),
                "USDT_MAKER");
            string style = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.BestExecutionOrderStyle),
                ExtractDelimitedValue(readback, ReadbackKeys.BestFeeRouteStyle),
                "MAKER_POST_ONLY");
            if (!string.Equals(route, "USDT_MAKER", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(style, "MAKER_POST_ONLY", StringComparison.OrdinalIgnoreCase))
                return "MAKER_ROUTE_NOT_PROVEN";

            string strictSessionEconomicsBlocker = BuildStrictSessionEconomicBlocker(session, readback, true);
            if (!string.Equals(strictSessionEconomicsBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return strictSessionEconomicsBlocker;

            decimal bid = 0m;
            decimal ask = 0m;
            if (LocalL2BookMirror.Instance.TryGetBook(safeSymbol, out bid, out ask) && bid > 0m && ask > 0m && bid < ask)
            {
                session.BookBidPrice = bid;
                session.BookAskPrice = ask;
                session.EntryReferencePrice = ask;
                decimal mid = (ask + bid) / 2m;
                session.SpreadSnapshotBps = mid > 0m ? Math.Round((ask - bid) / mid * 10000m, 4) : 999999m;
                session.SymbolProbeVerdict = "LOCAL_L2_BOOK_MIRROR_LIVE";
            }
            else
            {
                return "FAST_MAKER_PRECHECK_FAILED_DEPTH";
            }
            if (bid <= 0m || ask <= 0m || bid >= ask)
            {
                bid = session.BookBidPrice;
                ask = session.BookAskPrice;
            }
            if (bid <= 0m || ask <= 0m || bid >= ask)
                return "FAST_MAKER_PRECHECK_FAILED_DEPTH";

            decimal mid2 = (ask + bid) / 2m;
            decimal spread = session.SpreadSnapshotBps > 0m ? session.SpreadSnapshotBps : (mid2 > 0m ? Math.Round((ask - bid) / mid2 * 10000m, 4) : 999999m);
            decimal baseTolerance = session.SymbolSpreadToleranceBps > 0m ? session.SymbolSpreadToleranceBps : GetSymbolSpreadToleranceBps(safeSymbol);
            decimal tolerance = BuildAdaptiveFastMakerSpreadToleranceBps(session, readback, session.RouteProofBundle, string.Empty, safeSymbol, baseTolerance);
            session.SymbolSpreadToleranceBps = tolerance;
            if (spread > tolerance)
                return "FAST_MAKER_PRECHECK_FAILED_SPREAD";

            // Collect explicit USDT net values first
            decimal explicitNet = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LongMakerNet), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ShortMakerNet), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerExpectedNet), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNet), 0m),
                                FirstNonZeroDecimal(session.LongMakerExpectedNetUsdt, session.ExpectedFullyLoadedPnlUsdt))))));
            // Fallback: kernel emits expected_net_bps — convert to USDT via position size
            decimal bpsFallbackNet = 0m;
            if (explicitNet == 0m)
            {
                decimal netBps = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNetBps), 0m),
                    ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth ?? string.Empty, "expected_net_bps"), 0m));
                if (netBps > 0m)
                {
                    decimal sizeUsdt = FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SizeUsdt), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth ?? string.Empty, "size_usdt"), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(session.RiskSizingTruth ?? string.Empty, "size_usdt"), 0m),
                                ParseDecimal(ExtractDelimitedValue(session.DecisionCardTruth ?? string.Empty, "size_usdt"), 0m))));
                    if (sizeUsdt > 0m)
                        bpsFallbackNet = Math.Round(sizeUsdt * netBps / 10000m, 4);
                }
            }
            decimal makerNet = FirstNonZeroDecimal(explicitNet, bpsFallbackNet);
            decimal requiredMakerNet = Math.Max(session.FullyLoadedSafetyMarginUsdt, MinFastMakerPrecheckNetUsdt);
            if (makerNet <= requiredMakerNet)
                return "FAST_MAKER_PRECHECK_FAILED_NET";
            decimal readbackCostGross = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.CostGross),
                ExtractDelimitedValue(readback, ReadbackKeys.LongCostGross),
                ExtractDelimitedValue(readback, ReadbackKeys.ShortCostGross),
                "0"), 0m);
            decimal mtcForCostGross = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), 0m);
            decimal costGrossFromMtc = mtcForCostGross > 0m ? Math.Round(1m / mtcForCostGross, 4) : 0m;
            decimal costGross = FirstNonZeroDecimal(readbackCostGross, FirstNonZeroDecimal(costGrossFromMtc, session.CostGrossRatio));
            decimal maxCostGross = BuildStrictMaxCostGross(session);
            if (costGross > 0m && maxCostGross > 0m && costGross > maxCostGross)
                return "FAST_MAKER_PRECHECK_FAILED_COST_GROSS";
            decimal moveCostRatio = FirstNonZeroDecimal(
                mtcForCostGross,
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveCostRatio), 0m),
                    session.MoveCostRatio));
            if (moveCostRatio > 0m && moveCostRatio < MinFullyLoadedMoveToCostRatio)
                return "FAST_MAKER_PRECHECK_FAILED_MOVE_TO_COST";

            string side = ExtractTargetSide(ExtractDelimitedValue(readback, ReadbackKeys.Target));
            if (!string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                return "FAST_MAKER_PRECHECK_FAILED_SIDE: target=" + ExtractDelimitedValue(readback, ReadbackKeys.Target) + " side=" + side;
            string courtBlocker = BuildNoTradeCourtBlocker(session, readback, true);
            if (!string.Equals(courtBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return courtBlocker;
            string openSide = string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SELL" : "BUY";
            decimal postOnlyPrice = string.Equals(openSide, "SELL", StringComparison.OrdinalIgnoreCase) ? ask : bid;
            if ((string.Equals(openSide, "BUY", StringComparison.OrdinalIgnoreCase) && postOnlyPrice >= ask)
                || (string.Equals(openSide, "SELL", StringComparison.OrdinalIgnoreCase) && postOnlyPrice <= bid))
                return "FAST_MAKER_PRECHECK_FAILED_POST_ONLY_PRICE";

            session.EntryLimitPrice = postOnlyPrice;
            session.EntryOrderType = "LIMIT";
            session.EntryTimeInForce = "GTX";
            session.EntryMakerAttempted = true;
            session.EntryMakerResult = "FAST_MAKER_PRECHECK_PASS";
            session.EffectiveExecutionStyle = "PASSIVE";
            session.FillQualityVerdict = "ENTRY_OK_MAKER";
            return "NONE";
        }

        private static DateTime _lastAccountGuardRefreshUtc = DateTime.MinValue;
        private static string _lastAccountGuardBlocker = "NONE";
        private static readonly object _accountGuardLock = new object();

        private static string RefreshAccountWideOpenOrderSubmitGuard(ExecutionSessionState session, UnifiedExchangeClient client)
        {
            if (session == null)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";

            if (DateTime.UtcNow - _lastAccountGuardRefreshUtc < TimeSpan.FromMilliseconds(1000))
            {
                return _lastAccountGuardBlocker;
            }

            lock (_accountGuardLock)
            {
                if (DateTime.UtcNow - _lastAccountGuardRefreshUtc < TimeSpan.FromMilliseconds(1000))
                {
                    return _lastAccountGuardBlocker;
                }

                string result = RefreshAccountWideOpenOrderSubmitGuardInternal(session, client);
                _lastAccountGuardBlocker = result;
                _lastAccountGuardRefreshUtc = DateTime.UtcNow;
                return result;
            }
        }

        private static string RefreshAccountWideOpenOrderSubmitGuardInternal(ExecutionSessionState session, UnifiedExchangeClient client)
        {
            if (session == null)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
            if (client == null)
                return session.ExchangeOpenOrderCount > 0 ? "TESTNET_OPEN_ORDER_EXISTS" : "NONE";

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
                return "POSITION_QUERY_FAILED";
            }

            var openPositions = positions == null
                ? new List<BinanceFuturesPosition>()
                : positions.Where(p => p != null && p.HasOpenPosition && p.PositionAmt != 0m).ToList();
            if (openPositions.Count > 0)
            {
                var evidence = new List<AccountPositionEvidence>();
                for (int i = 0; i < openPositions.Count; i++)
                {
                    BinanceFuturesPosition pos = openPositions[i];
                    if (pos == null)
                        continue;
                    string symbol = SafeText(pos.Symbol, "UNKNOWN");
                    string allOrdersError;
                    string tradesError;
                    List<BinanceOrderResult> symbolOrders = client.GetAllOrders(symbol, 100, out allOrdersError);
                    List<BinanceUserTradeResult> symbolTrades = client.GetUserTrades(symbol, 100, out tradesError);
                    BinanceOrderResult latestApexEntryForPosition = string.IsNullOrWhiteSpace(allOrdersError) && string.IsNullOrWhiteSpace(tradesError)
                        ? FindLatestApexEntryOrderForOpenPosition(pos, symbolOrders, symbolTrades)
                        : null;
                    string classification = "EXCHANGE_POSITION_READBACK";
                    string blocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                    string latestApexOpenOrderId = "NONE";
                    string latestApexOpenClientOrderId = "NONE";
                    if (!string.IsNullOrWhiteSpace(allOrdersError) || !string.IsNullOrWhiteSpace(tradesError))
                    {
                        classification = "USER_TRADES_QUERY_FAILED";
                        blocker = "USER_TRADES_QUERY_FAILED";
                    }
                    else if (latestApexEntryForPosition != null
                        || HasApexOrderEvidence(session, symbol, symbolOrders)
                        || HasLocalApexEntryFillEvidence(session, pos))
                    {
                        classification = "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY";
                        blocker = "ACTIVE_PROOF_POSITION_OPEN";
                        if (latestApexEntryForPosition != null && latestApexEntryForPosition.OrderId > 0L)
                        {
                            latestApexOpenOrderId = latestApexEntryForPosition.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            latestApexOpenClientOrderId = SafeText(latestApexEntryForPosition.ClientOrderId, "NONE");
                        }
                    }

                    evidence.Add(new AccountPositionEvidence
                    {
                        Symbol = SafeText(pos.Symbol, "UNKNOWN"),
                        Side = pos.PositionAmt < 0m ? "SHORT" : "LONG",
                        PositionAmt = pos.PositionAmt,
                        EntryPrice = pos.EntryPrice,
                        MarkPrice = pos.MarkPrice,
                        UnrealizedPnl = pos.UnrealizedProfit,
                        OpenOrderCount = 0,
                        TradeCount = symbolTrades == null ? 0 : symbolTrades.Count,
                        IncomeCount = 0,
                        Classification = classification,
                        RepairOrderId = "NONE",
                        RepairStatus = "NONE",
                        RepairOrigQty = 0m,
                        RepairExecutedQty = 0m,
                        LatestApexOpenOrderId = latestApexOpenOrderId,
                        LatestApexOpenClientOrderId = latestApexOpenClientOrderId,
                        LatestApexOpenAfterRepair = false,
                        Blocker = blocker
                    });
                }

                session.ExchangeOpenPositionCount = evidence.Count;
                session.ExchangeHistoryLookbackUtc = DateTime.UtcNow.AddHours(-48).ToString("O");
                if (TryApplyKnownApexOpenPositionContractStaticRuntime.TryApplyKnownApexOpenPositionContractStatic(session, evidence))
                {
                    // Continue into the direct open-order scan so a known own reduce-only
                    // exit remains visible in session/state while other slots are evaluated.
                }
                if (AreExchangePositionsOnlyManagedApexExposure(session, openPositions))
                {
                    if (string.Equals(SafeText(session.ExchangeOpenPositionsSummary, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                        session.ExchangeOpenPositionsSummary = BuildAccountPositionSummary(evidence);
                    session.ExchangePositionReconciliationState = "KNOWN_APEX_POSITION_REHYDRATED_FROM_PENDING_EXIT";
                    session.ExchangeHistoryHydrationState = string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                        ? "ACCOUNT_REDUCE_ONLY_EXIT_PENDING"
                        : "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY";
                    session.ExchangeHistoryBlocker = "NONE";
                    RestoreKnownApexPendingExitPositionTruth(session);
                }
                else
                {
                    session.ExchangeOpenPositionsSummary = BuildAccountPositionSummary(evidence);
                    session.ExchangePositionReconciliationState = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                    session.ExchangeHistoryHydrationState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
                    session.ExchangeHistoryBlocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";
                    ApplyAccountWideExchangePositionBlockerStatic(session);
                    return "EXCHANGE_POSITIONS_NOT_RECONCILED";
                }
            }
            else
            {
                session.ExchangeOpenPositionCount = 0;
                session.ExchangeOpenPositionsSummary = "NONE";
                session.ExchangePositionReconciliationState = "NO_OPEN_EXCHANGE_POSITION";
            }

            string allOpenOrdersError;
            List<BinanceOrderResult> allOpenOrders = client.GetAllOpenOrders(out allOpenOrdersError);
            session.ExchangeOpenOrderCount = allOpenOrders == null ? 0 : allOpenOrders.Count;
            session.OpenOrderIds = BuildOpenOrderIdList(allOpenOrders);
            session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(allOpenOrders, allOpenOrdersError);
            if (!string.IsNullOrWhiteSpace(allOpenOrdersError))
            {
                session.OpenOrderReconciliationState = "OPEN_ORDERS_QUERY_FAILED";
                session.ExchangeHistoryHydrationState = "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED";
                session.ExchangeHistoryBlocker = "OPEN_ORDERS_QUERY_FAILED";
                session.OrphanOrderAction = "RETRY_ACCOUNT_WIDE_OPEN_ORDER_SCAN";
                return "OPEN_ORDERS_QUERY_FAILED";
            }
            if (allOpenOrders != null && allOpenOrders.Count > 0)
            {
                if (AreOpenOrdersOnlyManagedApexExposure(session, allOpenOrders))
                {
                    TryAdoptKnownOwnReduceOnlyExitOrder(session, allOpenOrders);
                    TryAdoptKnownApexOpenEntryOrder(session, allOpenOrders, allOpenOrdersError);
                    session.OpenOrderReconciliationState = string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                        ? "EXIT_ORDER_PENDING"
                        : "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
                    if (string.Equals(SafeText(session.ExchangeHistoryHydrationState, "NONE"), "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                        session.ExchangeHistoryHydrationState = "KNOWN_APEX_OPEN_ORDER_RECONCILED";
                    session.ExchangeHistoryBlocker = "NONE";
                    session.OrphanOrderAction = "NONE";
                    if (session.ParallelProofCapacityRemaining > 0
                        && (session.ExchangeOpenPositionCount <= 0 || CanContinueParallelCycleWithManagedProofExposure(session))
                        && !string.Equals(SafeText(session.ParallelProofBlocker, "NONE"), "MAX_PARALLEL_PROOF_SLOTS_FILLED", StringComparison.OrdinalIgnoreCase))
                        return "NONE";
                    return string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                        ? "ACTIVE_PROOF_EXIT_ORDER_PENDING"
                        : "ACTIVE_PROOF_ORDER_OPEN";
                }
                if (TryAdoptKnownApexOpenEntryOrder(session, allOpenOrders, allOpenOrdersError))
                    return "ACTIVE_PROOF_ORDER_OPEN";
                string blocker = BuildAccountOpenOrderExactBlocker(allOpenOrders, allOpenOrdersError);
                session.OpenOrderReconciliationState = BuildAccountOpenOrderReconciliationState(allOpenOrders, allOpenOrdersError);
                session.ExchangeHistoryHydrationState = "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED";
                session.ExchangeHistoryBlocker = blocker;
                session.OrphanOrderAction = string.Equals(session.OpenOrderReconciliationState, "ORPHAN_ORDER_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    ? "BLOCK_NEW_ORDER_UNTIL_OWNER_RECONCILED"
                    : "RECONCILE_OPEN_EXCHANGE_ORDERS";
                return blocker;
            }

            session.ExchangeOpenOrderCount = 0;
            session.OpenOrderIds = "NONE";
            session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
            session.ExchangeAccountOpenOrderSummary = "NO_OPEN_ORDER";
            if (string.Equals(SafeText(session.ExchangeHistoryBlocker, "NONE"), "OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExchangeHistoryBlocker, "NONE"), "TESTNET_OPEN_ORDER_EXISTS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExchangeHistoryBlocker, "NONE"), "ORPHAN_ORDER_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase))
                session.ExchangeHistoryBlocker = "NONE";
            if (string.Equals(SafeText(session.ExchangeHistoryHydrationState, "NONE"), "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                session.ExchangeHistoryHydrationState = "NO_OPEN_EXCHANGE_POSITION";
            return "NONE";
        }

        private const decimal MinLiveLedgerAdmissionExpectancyUsdt = 0.0100m;
        private static decimal MinLiveLedgerProbationMtc = 3.0000m;
        private const int MinLiveLedgerGlobalPromotionSamples = 10;
        private const int MinCleanRegimeAdmissionSamples = 10;

        private static string BuildReadyRouteEntryBlocker(ExecutionSessionState session, string readback)
        {
            return BuildReadyRouteEntryBlocker(session, readback, null);
        }

        private static string BuildReadyRouteEntryBlocker(ExecutionSessionState session, string readback, CanonicalPaths paths)
        {
            if (session == null)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
            string safeReadback = SafeText(readback, string.Empty);
            string candidateSymbol = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "best_execution_symbol"),
                BuildSymbolFromTarget(ExtractDelimitedValue(safeReadback, "target")),
                ExtractDelimitedValue(safeReadback, "symbol"),
                "NONE");
            if (session.ExchangeOpenPositionCount > 0 && !CanRunParallelWithManagedExposure(session, candidateSymbol))
                return "EXCHANGE_POSITIONS_NOT_RECONCILED";
            if (session.ExchangeOpenOrderCount > 0 && !CanRunParallelWithManagedExposure(session, candidateSymbol))
                return "TESTNET_OPEN_ORDER_EXISTS";
            if (safeReadback.Length == 0)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";

            string routeBlocker = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "route_selection_blocker"),
                ExtractDelimitedValue(safeReadback, "fee_route_blocker"),
                "NONE");
            bool fastMakerPrecheckPass = string.Equals(ExtractDelimitedValue(safeReadback, "fast_maker_precheck_state"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase);
            bool onlyMakerFillRouteBlocker = routeBlocker.IndexOf("MAKER_FILL", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(routeBlocker, "MAKER_ROUTE_PROOF_REQUIRED", StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(routeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                if (!(fastMakerPrecheckPass && onlyMakerFillRouteBlocker))
                    return routeBlocker;
            }

            string route = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "best_execution_route"),
                ExtractDelimitedValue(safeReadback, "best_fee_route"),
                fastMakerPrecheckPass ? "USDT_MAKER" : "NONE");
            string style = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "best_execution_order_style"),
                ExtractDelimitedValue(safeReadback, "best_fee_route_style"),
                fastMakerPrecheckPass ? "MAKER_POST_ONLY" : "NONE");
            if (!string.Equals(route, "USDT_MAKER", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(style, "MAKER_POST_ONLY", StringComparison.OrdinalIgnoreCase))
                return "MAKER_ROUTE_NOT_PROVEN";

            string courtBlocker = BuildNoTradeCourtBlocker(session, safeReadback, fastMakerPrecheckPass);
            if (!string.Equals(courtBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return courtBlocker;

            string economicBlocker = BuildPreSubmitEconomicBlockerRuntime.BuildPreSubmitEconomicBlocker(session, safeReadback, fastMakerPrecheckPass, paths);
            if (!string.Equals(economicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return economicBlocker;

            string makerFillText = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "maker_fill_probability"),
                session.MakerFillProbability > 0m ? session.MakerFillProbability.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : "UNPROVEN",
                "UNPROVEN");
            decimal makerFill = ParseDecimal(makerFillText, 0m);
            if (!fastMakerPrecheckPass && makerFill < MinMakerFillProbabilityForAdmission)
                return makerFill <= 0m ? "MAKER_FILL_PROBABILITY_NOT_PROVEN" : "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE";

            decimal signal = FirstNonZeroDecimal(ParseDecimal(ExtractDelimitedValue(safeReadback, "signal_price"), 0m), session.SignalPrice);
            decimal finalGate = FirstNonZeroDecimal(ParseDecimal(ExtractDelimitedValue(safeReadback, "final_gate_price"), 0m), session.FinalGatePrice);
            if (!fastMakerPrecheckPass && (signal <= 0m || finalGate <= 0m))
                return "ENTRY_QUALITY_NOT_PROVEN";

            string entry = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "entry_quality_verdict"),
                session.FillQualityVerdict,
                "ENTRY_QUALITY_NOT_PROVEN");
            if (!fastMakerPrecheckPass && !string.Equals(entry, "ENTRY_OK_MAKER", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_QUALITY_NOT_PROVEN";

            return "NONE";
        }


        private sealed class LiveLedgerAdmissionSummary
        {
            public int GlobalCount { get; set; }
            public decimal GlobalFullyLoaded { get; set; }
            public decimal GlobalAvgFullyLoaded { get; set; }
            public int SymbolCount { get; set; }
            public decimal SymbolFullyLoaded { get; set; }
            public decimal SymbolAvgFullyLoaded { get; set; }
            public string CleanRegimeState { get; set; }
            public string CleanRegimeStartedUtc { get; set; }
            public int CleanGlobalCount { get; set; }
            public decimal CleanGlobalFullyLoaded { get; set; }
            public decimal CleanGlobalAvgFullyLoaded { get; set; }
            public int CleanSymbolCount { get; set; }
            public decimal CleanSymbolFullyLoaded { get; set; }
            public decimal CleanSymbolAvgFullyLoaded { get; set; }
        }

        private sealed class ProofLearningRotationResult
        {
            public bool Submitted { get; set; }
            public string Readback { get; set; }
            public string Target { get; set; }
            public string Symbol { get; set; }
            public string Blocker { get; set; }
            public string Error { get; set; }
            public string OrderSubmitResult { get; set; }
            public long OrderId { get; set; }
        }

        private static string BuildStrictSessionEconomicBlocker(ExecutionSessionState session, bool fastMakerPrecheckPass)
        {
            if (session == null)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";

            decimal required = Math.Max(Math.Max(0m, session.FullyLoadedSafetyMarginUsdt), MinFastMakerPrecheckNetUsdt);
            decimal expectedAtSubmit = session.ExpectedNetAtSubmit;
            decimal expectedFullyLoaded = session.ExpectedFullyLoadedPnlUsdt;
            decimal proofExpected = session.TradeProofExpectedFullyLoadedPnlUsdt;
            decimal makerExpected = session.LongMakerExpectedNetUsdt;
            bool knownNegative = expectedAtSubmit < 0m
                || expectedFullyLoaded < 0m
                || proofExpected < 0m
                || makerExpected < 0m;
            bool knownBelowFloor = (expectedAtSubmit > 0m && expectedAtSubmit < required)
                || (expectedFullyLoaded > 0m && expectedFullyLoaded < required)
                || (proofExpected > 0m && proofExpected < required)
                || (makerExpected > 0m && makerExpected < required);
            if (!knownNegative && !knownBelowFloor)
                return "NONE";

            session.EntryRootCause = knownNegative
                ? "EXPECTED_NET_AT_SUBMIT_NEGATIVE"
                : "EXPECTED_NET_AT_SUBMIT_BELOW_POLICY_FLOOR";
            session.FullyLoadedAdmissionVerdict = "FULLY_LOADED_ENTRY_DENIED";
            session.MakerAdmissionVerdict = "MAKER_FULLY_LOADED_ENTRY_DENIED";
            session.MakerAdmissionBlocker = "NO_TRADE_CAPITAL_PROTECTION";
            session.MakerFillRealityVerdict = "NO_TRADE_CAPITAL_PROTECTION";
            session.SideSelectionVerdict = "NO_TRADE_SELECTED_BY_STRICT_SESSION_ECONOMICS";
            return fastMakerPrecheckPass ? "FAST_MAKER_PRECHECK_FAILED_NET" : "FULLY_LOADED_ENTRY_DENIED";
        }

        private static string BuildStrictSessionEconomicBlocker(ExecutionSessionState session, string readback, bool fastMakerPrecheckPass)
        {

            if (!fastMakerPrecheckPass)
                return BuildStrictSessionEconomicBlocker(session, fastMakerPrecheckPass);
            string safeReadback = SafeText(readback, string.Empty);
            string side = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "best_side"),
                ExtractDelimitedValue(safeReadback, "side"),
                ExtractTargetSide(ExtractDelimitedValue(safeReadback, "target")),
                "NO_TRADE");
            string symbol = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "symbol"),
                ExtractTargetSymbol(ExtractDelimitedValue(safeReadback, "target")),
                session != null ? session.OwnerSymbol : "NONE");

            decimal candidateNet = ParseDecimal(ExtractDelimitedValue(safeReadback, "fully_loaded_net"), 0m);
            if (candidateNet <= 0m)
                candidateNet = ParseDecimal(ExtractDelimitedValue(safeReadback, "expected_net"), 0m);
            if (candidateNet <= 0m)
                candidateNet = ParseDecimal(ExtractDelimitedValue(safeReadback, "maker_expected_net"), 0m);
            if (candidateNet <= 0m)
                candidateNet = ParseDecimal(ExtractDelimitedValue(safeReadback, "expected_net_bps"), 0m);
            if (candidateNet <= 0m)
                candidateNet = ParseDecimal(ExtractDelimitedValue(safeReadback, "net"), 0m);

            if (candidateNet <= 0m && session != null)
            {
                string scan = SafeText(session.CandidateScanTruth, string.Empty);
                string scanSymbol = ExtractDelimitedValue(scan, "symbol");
                if (string.Equals(scanSymbol, symbol, StringComparison.OrdinalIgnoreCase))
                {
                    candidateNet = ParseDecimal(ExtractDelimitedValue(scan, "expected_net_bps"), 0m);
                    if (candidateNet <= 0m)
                        candidateNet = ParseDecimal(ExtractDelimitedValue(scan, "expected_net"), 0m);
                    if (candidateNet <= 0m)
                        candidateNet = ParseDecimal(ExtractDelimitedValue(scan, "maker_expected_net"), 0m);
                    if (candidateNet <= 0m)
                        candidateNet = ParseDecimal(ExtractDelimitedValue(scan, "fully_loaded_net"), 0m);
                    if (candidateNet <= 0m)
                        candidateNet = ParseDecimal(ExtractDelimitedValue(scan, "net"), 0m);
                }
            }

            decimal candidateMakerNet = ParseDecimal(ExtractDelimitedValue(safeReadback, "long_maker_net"), 0m);
            if (candidateMakerNet <= 0m)
                candidateMakerNet = ParseDecimal(ExtractDelimitedValue(safeReadback, "short_maker_net"), 0m);
            if (candidateMakerNet <= 0m)
                candidateMakerNet = ParseDecimal(ExtractDelimitedValue(safeReadback, "maker_expected_net"), 0m);
            if (candidateMakerNet <= 0m)
                candidateMakerNet = candidateNet;

            decimal mtc = ParseDecimal(ExtractDelimitedValue(safeReadback, "move_to_cost_ratio"), 0m);
            if (mtc <= 0m)
                mtc = ParseDecimal(ExtractDelimitedValue(safeReadback, "mtc"), 0m);
            if (mtc <= 0m && session != null)
            {
                string scan = SafeText(session.CandidateScanTruth, string.Empty);
                string scanSymbol = ExtractDelimitedValue(scan, "symbol");
                if (string.Equals(scanSymbol, symbol, StringComparison.OrdinalIgnoreCase))
                {
                    mtc = ParseDecimal(ExtractDelimitedValue(scan, "mtc"), 0m);
                    if (mtc <= 0m)
                        mtc = ParseDecimal(ExtractDelimitedValue(scan, "move_to_cost_ratio"), 0m);
                }
            }

            decimal requiredMtc = Math.Max(ParseDecimal(ExtractDelimitedValue(safeReadback, "move_to_cost_required"), MinFullyLoadedMoveToCostRatio), MinFullyLoadedMoveToCostRatio);
            decimal requiredNet = session == null ? MinFastMakerPrecheckNetUsdt : Math.Max(Math.Max(0m, session.FullyLoadedSafetyMarginUsdt), MinFastMakerPrecheckNetUsdt);
            decimal effectiveNet = FirstNonZeroDecimal(candidateMakerNet, candidateNet);
            if ((string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                && effectiveNet > requiredNet
                && mtc >= requiredMtc)
                return "NONE";
            return BuildStrictSessionEconomicBlocker(session, fastMakerPrecheckPass);
        }

        private static decimal BuildStrictMaxCostGross(ExecutionSessionState session)
        {
            decimal configured = session != null && session.MaxAllowedCostGrossRatio > 0m
                ? session.MaxAllowedCostGrossRatio
                : MaxExpectedCostToGrossRatio;
            return configured > MaxExpectedCostToGrossRatio ? MaxExpectedCostToGrossRatio : configured;
        }

        private static string BuildNoTradeCourtBlocker(ExecutionSessionState session, string readback, bool fastMakerPrecheckPass)
        {
            string safeReadback = SafeText(readback, string.Empty);
            string preResolvedSide2 = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "best_side"),
                ExtractDelimitedValue(safeReadback, "side"),
                ExtractTargetSide(ExtractDelimitedValue(safeReadback, "target")),
                session != null ? ExtractDelimitedValue(session.CandidateScanTruth ?? string.Empty, "side") : "NONE",
                "NONE");
            if (session != null
                && (string.Equals(preResolvedSide2, "LONG", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(preResolvedSide2, "SHORT", StringComparison.OrdinalIgnoreCase)))
            {
                session.FinalSideDecision = preResolvedSide2.ToUpperInvariant();
                // Reset latched NO_TRADE verdicts from previous cycles when flat and readback provides a valid side.
                // Prevents self-referential loop: latched NO_TRADE → HasExplicitNoTradeCourtVerdict → NO_TRADE again.
                if (string.Equals(SafeText(session.SideSelectionVerdict, "NONE"), "NO_TRADE_CAPITAL_PROTECTION", StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrEmpty(session.SessionStatus))
                {
                    session.SideSelectionVerdict = "NONE";
                    session.AllowedOutcomeBundle = null;
                }
            }
            if (HasExplicitNoTradeCourtVerdict(session, safeReadback))
            {
                if (session != null)
                {
                    session.FinalSideDecision = "NO_TRADE";
                    session.SideSelectionVerdict = "NO_TRADE_CAPITAL_PROTECTION";
                }
                return "NO_TRADE_CAPITAL_PROTECTION";
            }
            string readbackSide = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "best_side"),
                ExtractDelimitedValue(safeReadback, "side"),
                ExtractTargetSide(ExtractDelimitedValue(safeReadback, "target")),
                "NO_TRADE");
            string finalSide = fastMakerPrecheckPass
                ? readbackSide
                : FirstNonNone(session == null ? null : session.FinalSideDecision, readbackSide, "NO_TRADE");
            if (string.Equals(finalSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                return "NO_TRADE_CAPITAL_PROTECTION";

            string allowed = FirstNonNone(
                fastMakerPrecheckPass ? null : (session == null ? null : session.AllowedOutcomeBundle),
                ExtractDelimitedValue(safeReadback, "allowed"),
                ExtractDelimitedValue(safeReadback, "allowed_outcome"),
                "NONE");
            string whyNoTrade = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "why_no_trade"),
                ExtractDelimitedValue(safeReadback, "no_trade_reason"),
                "NONE");
            if (allowed.IndexOf("NO_TRADE_CAPITAL_PROTECTION", StringComparison.OrdinalIgnoreCase) >= 0
                && allowed.IndexOf("LONG_SURVIVED", StringComparison.OrdinalIgnoreCase) < 0
                && allowed.IndexOf("SHORT_SURVIVED", StringComparison.OrdinalIgnoreCase) < 0)
                return "NO_TRADE_CAPITAL_PROTECTION";
            if (!string.Equals(whyNoTrade, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NO_TRADE_CAPITAL_PROTECTION";
            return "NONE";
        }


        private static bool IsProofLearningRotatableBlocker(string blocker)
        {
            string safe = SafeText(blocker, "NONE");
            return string.Equals(safe, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FEE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SLIPPAGE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "DEPTH_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "POLICY_FLOOR_GAP", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "LIVE_SYMBOL_QUARANTINE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "LIVE_SYMBOL_EXPECTANCY_BELOW_FLOOR", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "LIVE_LEDGER_PROBATION_NEEDS_STRONG_EDGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_TRADE_CAPITAL_PROTECTION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_TRADE_SELECTED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ENTRY_EXPECTED_MOVE_BELOW_COST_BREAKEVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ENTRY_EXPECTED_MOVE_NOT_PROVEN_OVER_COST", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("COST_GROSS", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0;
        }


        private static string BuildNoLegalProofLearningSlotReadback(string readback, string originalSymbol, string originalBlocker, string rejects)
        {
            string updated = SafeText(readback, string.Empty);
            string preciseBlocker = ResolveNoLegalProofLearningPreciseBlocker(updated, originalBlocker, rejects);
            string preciseNextAction = BuildCanonicalDecisionCardBlockerNextAction(preciseBlocker, ExtractDelimitedValue(updated, "horizon"));
            bool exactNoCandidate = string.Equals(preciseBlocker, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase);
            updated = SetDelimitedValue(updated, "proof_learning_lane", "BLOCKED_NO_LEGAL_SLOT");
            updated = SetDelimitedValue(updated, "policy_floor_lane", "TESTNET_SLOT_PROOF_ALLOWED_POLICY_FLOOR_BELOW");
            updated = SetDelimitedValue(updated, "proof_learning_rotation_result", preciseBlocker);
            updated = SetDelimitedValue(updated, "proof_learning_rotation_legacy_result", "NO_LEGAL_TESTNET_PROOF_SLOT");
            updated = SetDelimitedValue(updated, "proof_learning_rotation_from", SafeText(originalSymbol, "NONE") + ":" + SafeText(originalBlocker, "NONE"));
            updated = SetDelimitedValue(updated, "proof_learning_rotation_rejects", TruncateFor(SafeText(rejects, "NONE"), 640));
            updated = SetDelimitedValue(updated, "proof_learning_no_legal_current", BuildNoLegalCurrentSummary(updated));
            updated = SetDelimitedValue(updated, "proof_learning_no_legal_required", "net_ge_0.0600,mtc_ge_" + MinFullyLoadedMoveToCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + ",maker_post_only,live_admission_pass,no_trade_wins_weak_side");
            updated = SetDelimitedValue(updated, "public_blocker", preciseBlocker);
            updated = SetDelimitedValue(updated, "raw_blocker", preciseBlocker);
            updated = SetDelimitedValue(updated, "public_next_action", preciseNextAction);
            updated = SetDelimitedValue(updated, "why_no_trade", preciseBlocker);
            if (exactNoCandidate)
            {
                updated = SetDelimitedValue(updated, "target", "NONE");
                updated = SetDelimitedValue(updated, "active_target", "NONE");
            }
            updated = SetDelimitedValue(updated, "target_class", "Blocked Candidate");
            updated = SetDelimitedValue(updated, "testnet_state", "NO_EXECUTABLE_TESTNET_EDGE");
            updated = SetDelimitedValue(updated, "ready_testnet_edge_count", "0");
            updated = SetDelimitedValue(updated, "testnet_edge_count", "0");
            updated = SetDelimitedValue(updated, "multi_edge_pool_testnet_edges", "0");
            updated = SetDelimitedValue(updated, "multi_edge_pool_top_testnet_edge", "NONE");
            if (!IsPreciseProofSlotBlocker(preciseBlocker))
                updated = SetDelimitedValue(updated, "parallel_proof_capacity_remaining", "0");
            updated = SetDelimitedValue(updated, "parallel_proof_blocker", preciseBlocker);
            updated = SetDelimitedValue(updated, "parallel_pilot_targets", "NONE");
            updated = SetDelimitedValue(updated, "next_parallel_edge", "NONE");
            updated = SetDelimitedValue(updated, "executable_parallel_remaining", "0");
            updated = SetDelimitedValue(updated, "executable_slots", "0");
            updated = SetDelimitedValue(updated, "capital_growth_state", "CAPITAL_GROWTH_TARGET_BLOCKED_BY_NO_EXECUTABLE_TESTNET_EDGE");
            updated = SetDelimitedValue(updated, "capital_growth_blocker", preciseBlocker);
            updated = SetDelimitedValue(updated, "capital_growth_next_action", preciseNextAction);
            updated = SetDelimitedValue(updated, "maker_admission_verdict", "MAKER_FULLY_LOADED_ENTRY_DENIED");
            updated = SetDelimitedValue(updated, "maker_admission_blocker", preciseBlocker);
            return updated;
        }

        private static string ResolveNoLegalProofLearningPreciseBlocker(string readback, string originalBlocker, string rejects)
        {
            string safeReadback = SafeText(readback, string.Empty);

            string safeOriginal = FirstNonNone(originalBlocker, "NONE");
            string safeRejects = SafeText(rejects, "NONE");
            string combined = safeReadback + "|" + safeOriginal + "|" + safeRejects;
            string directPreciseSlot = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "auto_rearm_blocker"),
                ExtractDelimitedValue(safeReadback, "proof_slot_blocker"),
                ExtractDecisionTruthValue(safeReadback, "auto_rearm_blocker"),
                "NONE");
            if (IsPreciseProofSlotBlocker(directPreciseSlot))
                return directPreciseSlot;
            bool legalCandidateFound = combined.IndexOf("legal_candidate_race=LEGAL_CANDIDATE_FOUND", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("legal_candidate_race:LEGAL_CANDIDATE_FOUND", StringComparison.OrdinalIgnoreCase) >= 0;
            decimal legalExecutable = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(safeReadback, "legal_executable_candidates"),
                ExtractDecisionTruthValue(safeReadback, "legal_executable_candidates"),
                ExtractDelimitedValue(safeReadback, "ready_testnet_edge_count"),
                "0"), 0m);
            if (legalCandidateFound || legalExecutable > 0m)
            {
                string missingCostFields = FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "missing_cost_fields"),
                    ExtractDecisionTruthValue(safeReadback, "missing_cost_fields"),
                    "NONE");
                string scopedCostStatus = FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "scoped_cost_status"),
                    ExtractDecisionTruthValue(safeReadback, "scoped_cost_status"),
                    "NONE");
                if (!string.Equals(missingCostFields, "NONE", StringComparison.OrdinalIgnoreCase)
                    || scopedCostStatus.IndexOf("INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "COST_OBJECT_INCOMPLETE";
                string costBlocker = FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "cost_blocker"),
                    ExtractDecisionTruthValue(safeReadback, "cost_blocker"),
                    "NONE");
                if (IsExactCostGrossBlocker(costBlocker))
                    return costBlocker;
                decimal mtc = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "mtc"),
                    ExtractDelimitedValue(safeReadback, "move_to_cost_ratio"),
                    ExtractDecisionTruthValue(safeReadback, "mtc"),
                    "0"), 0m);
                if (mtc > 0m && mtc < MinFullyLoadedMoveToCostRatio)
                    return "MTC_BELOW_PRIORITY";
                decimal expectedNet = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "expected_net_bps"),
                    ExtractDelimitedValue(safeReadback, "fully_loaded_net"),
                    ExtractDecisionTruthValue(safeReadback, "expected_net_bps"),
                    "0"), 0m);
                if (expectedNet <= 0m)
                    return "EXPECTED_NET_NOT_POSITIVE";
                string oosVerdict = FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "oos_verdict"),
                    ExtractDelimitedValue(safeReadback, "oos_status"),
                    ExtractDelimitedValue(safeReadback, "oos"),
                    ExtractDecisionTruthValue(safeReadback, "oos_verdict"),
                    "NONE");
                if (!IsOosPassForLegal(oosVerdict))
                    return "OOS_NOT_VALIDATED";
                string makerBlocker = FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "maker_admission_blocker"),
                    ExtractDelimitedValue(safeReadback, "fast_maker_precheck_blocker"),
                    ExtractDecisionTruthValue(safeReadback, "maker_precheck_detail"),
                    "NONE");
                if (!string.Equals(makerBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(makerBlocker, "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase))
                    return FirstNonNone(makerBlocker, "MAKER_PRECHECK_NOT_PASS");
                string slotStatus = FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "proof_slot_status"),
                    ExtractDecisionTruthValue(safeReadback, "proof_slot_status"),
                    ExtractDelimitedValue(safeReadback, "slot_capacity"),
                    ExtractDecisionTruthValue(safeReadback, "slot_capacity"),
                    "NONE");
                if (slotStatus.IndexOf("CAPACITY", StringComparison.OrdinalIgnoreCase) >= 0
                    && (slotStatus.IndexOf("ZERO", StringComparison.OrdinalIgnoreCase) >= 0
                        || slotStatus.IndexOf("NO_CAPACITY", StringComparison.OrdinalIgnoreCase) >= 0))
                    return "NO_CAPACITY";
                if (slotStatus.IndexOf("POLICY", StringComparison.OrdinalIgnoreCase) >= 0
                    || slotStatus.IndexOf("LOCKED", StringComparison.OrdinalIgnoreCase) >= 0
                    || slotStatus.IndexOf("EXPOSURE", StringComparison.OrdinalIgnoreCase) >= 0
                    || slotStatus.IndexOf("MAINNET", StringComparison.OrdinalIgnoreCase) >= 0
                    || slotStatus.IndexOf("INCIDENT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "PROOF_SLOT_POLICY_LOCKED";
                return "TESTNET_REARM_REQUIRED";
            }
            string fallbackMissingCostFields = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "missing_cost_fields"),
                ExtractDecisionTruthValue(safeReadback, "missing_cost_fields"),
                "NONE");
            string fallbackScopedCostStatus = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "scoped_cost_status"),
                ExtractDecisionTruthValue(safeReadback, "scoped_cost_status"),
                "NONE");
            if (!string.Equals(fallbackMissingCostFields, "NONE", StringComparison.OrdinalIgnoreCase)
                || fallbackScopedCostStatus.IndexOf("INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "COST_OBJECT_INCOMPLETE";
            string fallbackCostBlocker = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "cost_blocker"),
                ExtractDecisionTruthValue(safeReadback, "cost_blocker"),
                "NONE");
            if (IsExactCostGrossBlocker(fallbackCostBlocker))
                return fallbackCostBlocker;
            if (IsExactCostGrossBlocker(safeOriginal))
                return safeOriginal;
            string promotionBlocker = FirstNonNone(
                ExtractDelimitedValue(safeReadback, "promotion_blocker"),
                ExtractDecisionTruthValue(safeReadback, "promotion_blocker"),
                "NONE");
            if (promotionBlocker.IndexOf("PROMOTE_LONGER_HORIZON_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                return promotionBlocker;
            if (safeRejects.IndexOf("candidate_pool_empty", StringComparison.OrdinalIgnoreCase) >= 0
                || safeRejects.IndexOf("INVALID_ROTATION_TARGET", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NO_LEGAL_CANDIDATE";
            if (!string.Equals(safeOriginal, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safeOriginal, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                return safeOriginal;
            return "NO_LEGAL_CANDIDATE";
        }

        private static string BuildNoLegalCurrentSummary(string readback)
        {
            string safeReadback = SafeText(readback, string.Empty);
            string symbol = FirstNonNone(ExtractDelimitedValue(safeReadback, "symbol"), ExtractDelimitedValue(safeReadback, "live_symbol_admission_symbol"), "NONE");
            string side = FirstNonNone(ExtractDelimitedValue(safeReadback, "side"), ExtractDelimitedValue(safeReadback, "direction"), "NONE");
            string blocker = FirstNonNone(ExtractDelimitedValue(safeReadback, "public_blocker"), ExtractDelimitedValue(safeReadback, "raw_blocker"), "NONE");
            string net = FirstNonNone(ExtractDelimitedValue(safeReadback, "fully_loaded_net"), ExtractDelimitedValue(safeReadback, "expected_net"), "0.0000");
            string mtc = FirstNonNone(ExtractDelimitedValue(safeReadback, "move_to_cost_ratio"), "0.0000");
            string mtcRequired = FirstNonNone(ExtractDelimitedValue(safeReadback, "move_to_cost_required"), MinFullyLoadedMoveToCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            string costGross = FirstNonNone(ExtractDelimitedValue(safeReadback, "cost_gross"), ExtractDelimitedValue(safeReadback, "entry_cost_gross"), "0.0000");
            string maxCostGross = FirstNonNone(ExtractDelimitedValue(safeReadback, "max_cost_gross"), ExtractDelimitedValue(safeReadback, "cost_gross_cap"), "0.0000");
            string admission = FirstNonNone(ExtractDelimitedValue(safeReadback, "live_symbol_admission_verdict"), "UNKNOWN");
            string admissionBlocker = FirstNonNone(ExtractDelimitedValue(safeReadback, "live_symbol_admission_blocker"), "NONE");
            return TruncateFor("symbol:" + symbol
                + ",side:" + side
                + ",blocker:" + blocker
                + ",net:" + net
                + ",mtc:" + mtc + "/" + mtcRequired
                + ",cost:" + costGross + "/" + maxCostGross
                + ",live:" + admission + "/" + admissionBlocker, 360);
        }

        private int TrySubmitAdditionalParallelSlots(ExecutionSessionState session, UnifiedExchangeClient client, ExecutionClientState clientState, string policyTargets, bool ownerReady, bool capitalAdmitted, CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (session == null || client == null)
                return 0;
            string safeTargets = SafeText(policyTargets, "NONE");
            if (string.Equals(safeTargets, "NONE", StringComparison.OrdinalIgnoreCase))
                return 0;

            int submitted = 0;
            int maxSubmitsThisCall = Math.Max(0, session.ParallelProofCapacityRemaining);
            string lastSkip = "NONE";
            var targetRows = new List<string>();
            AddParallelPilotRows(targetRows, safeTargets);
            string[] rows = targetRows.ToArray();
            for (int i = 0; i < rows.Length && session.ParallelProofCapacityRemaining > 0 && submitted < maxSubmitsThisCall; i++)
            {
                string row = SafeText(rows[i], "NONE");
                string edgeId = BuildTerminalExecutableEdgeId(row);
                string symbol = ExtractTargetSymbol(edgeId);
                if (string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || IsManagedApexExposureSymbol(session, symbol)
                    || IsRuntimePolicyBlockedSymbol(symbol))
                {
                    lastSkip = string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase) ? "INVALID_PARALLEL_TARGET" :
                        (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "UNKNOWN_PARALLEL_TARGET_SYMBOL" :
                        (IsManagedApexExposureSymbol(session, symbol) ? "PARALLEL_TARGET_ALREADY_MANAGED" : "PARALLEL_TARGET_POLICY_BLOCKED"));
                    continue;
                }

                string target = BuildTargetFromEdgeId(edgeId);
                string side = ExtractTargetSide(target);
                if (!string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                {
                    lastSkip = "INVALID_PARALLEL_TARGET_SIDE";
                    continue;
                }

                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                readback = SetDelimitedValue(readback, ReadbackKeys.Target, target);
                readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, symbol);
                readback = SetDelimitedValue(readback, ReadbackKeys.Side, side);
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Fast Maker Pilot");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "FAST_MAKER_PILOT_READY");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "RUN_TRUE_PARALLEL_MAKER_SLOT");
                readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge, RowHasCandidateMetrics(row) ? row : edgeId);
                readback = HydrateProofLearningCandidateReadback(readback, row);
                session.SurvivorProductReadbackBundle = readback;

                string routeBlocker = BuildFastMakerPrecheckBlocker(session, client, readback, symbol);
                if (!string.Equals(routeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    lastSkip = routeBlocker;
                    continue;
                }
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState, "FAST_MAKER_PRECHECK_PASS");
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.BestExecutionRoute, "USDT_MAKER");
                readback = SetDelimitedValue(readback, ReadbackKeys.BestExecutionOrderStyle, "MAKER_POST_ONLY");
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, "ENTRY_OK_MAKER");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, "FAST_MAKER_PRECHECK_PASS");
                session.SurvivorProductReadbackBundle = readback;

                string parallelRouteBlocker = BuildReadyRouteEntryBlocker(session, readback, paths);
                if (!string.Equals(parallelRouteBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    lastSkip = parallelRouteBlocker;
                    continue;
                }

                string budgetBundle = this.BuildAutoTestnetProofBudgetBundle(session, client, symbol, paths);
                string budgetBlocker = ExtractDelimitedValue(budgetBundle, "testnet_budget_blocker");
                if (string.IsNullOrWhiteSpace(budgetBlocker))
                {
                    budgetBlocker = "TESTNET_ORDER_SUBMIT_READY";
                    budgetBundle = SetDelimitedValue(budgetBundle, "testnet_budget_blocker", budgetBlocker);
                    budgetBundle = SetDelimitedValue(budgetBundle, "testnet_budget_decision", "AUTO_TESTNET_BUDGET_ACTIVE");
                    budgetBundle = SetDelimitedValue(budgetBundle, "testnet_budget_available", "true");
                }
                if (!string.Equals(budgetBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                {
                    lastSkip = budgetBlocker;
                    continue;
                }

                string submitBlocker = this.BuildExactTestnetOrderBlockerForReady(session, client, clientState, ownerReady, capitalAdmitted, paths, budgetBundle);
                if (!string.Equals(SafeText(submitBlocker, "NONE"), "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                {
                    lastSkip = SafeText(submitBlocker, "TESTNET_ORDER_SUBMIT_BLOCKED");
                    continue;
                }

                ExecutionSessionState tempSession = CloneWithoutEvents(session);
                ReadyOrderAttemptResult attempt = this.TrySubmitReadyTestnetOrder(tempSession, client, clientState, target.Replace(" ", "_"), symbol, budgetBundle, paths, routing, botProfile, telegramSend);
                if (attempt.Success)
                {
                    submitted++;
                    session.ActiveProofEdges = tempSession.ActiveProofEdges;
                    session.ParallelProofSlots = tempSession.ParallelProofSlots;
                    session.ActiveProofCount = tempSession.ActiveProofCount;
                    session.ParallelProofCapacityRemaining = tempSession.ParallelProofCapacityRemaining;
                    session.SurvivorProductReadbackBundle = tempSession.SurvivorProductReadbackBundle;
                }
                else
                {
                    lastSkip = FirstNonNone(attempt.Blocker, attempt.Error, "TESTNET_ORDER_ATTEMPT_FAILED_CODED");
                }
            }
            session.SurvivorProductReadbackBundle = SetDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "parallel_submit_last_blocker", submitted > 0 ? "NONE" : lastSkip);
            return submitted;
        }

        private int TrySubmitLiveParallelSlotsFromManagedProof(ExecutionSessionState session, UnifiedExchangeClient client, ExecutionClientState clientState, bool ownerReady, bool capitalAdmitted, CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (session == null || client == null)
                return 0;
            int effectiveRemaining = BuildManagedParallelCapacityRemaining(session);
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            if (!CanContinueParallelCycleWithManagedProofExposure(session))
            {
                session.SurvivorProductReadbackBundle = SetDelimitedValue(readback, ReadbackKeys.ParallelSubmitLastBlocker, "NO_MANAGED_APEX_PROOF_EXPOSURE");
                return 0;
            }
            if (effectiveRemaining <= 0)
            {
                session.SurvivorProductReadbackBundle = SetDelimitedValue(readback, ReadbackKeys.ParallelSubmitLastBlocker, "NO_PARALLEL_CAPACITY_REMAINING");
                return 0;
            }
            session.ParallelProofCapacityRemaining = effectiveRemaining;

            string policyTargets = FirstNonNone(
                ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),
                "NONE");
            string liveTargets = BuildLiveParallelSubmitTargets(session, readback, policyTargets);
            if (string.Equals(liveTargets, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                session.SurvivorProductReadbackBundle = SetDelimitedValue(readback, ReadbackKeys.ParallelSubmitLastBlocker, "NO_LIVE_PARALLEL_TARGET");
                return 0;
            }

            session.SurvivorProductReadbackBundle = SetDelimitedValue(readback, ReadbackKeys.ParallelSubmitAttemptedTargets, liveTargets);
            int submitted = this.TrySubmitAdditionalParallelSlots(session, client, clientState, liveTargets, ownerReady, capitalAdmitted, paths, routing, botProfile, telegramSend);
            string after = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            session.SurvivorProductReadbackBundle = SetDelimitedValue(after, "parallel_submit_count", submitted.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (submitted <= 0)
                session.SurvivorProductReadbackBundle = SetDelimitedValue(session.SurvivorProductReadbackBundle, "parallel_submit_last_blocker", FirstNonNone(ExtractDelimitedValue(after, "parallel_submit_last_blocker"), "LIVE_PARALLEL_SUBMIT_SKIPPED"));
            return submitted;
        }


        private static string BuildLiveParallelSubmitTargets(ExecutionSessionState session, string readback, string policyTargets)
        {
            string safeReadback = SafeText(readback, string.Empty);
            string sessionReadback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
            string queueBundle = SafeText(session == null ? null : session.CandidateQueueBundle, string.Empty);
            string combined = safeReadback + ";" + sessionReadback + ";" + queueBundle;
            string freshTargets = MergeParallelPilotTargets(
                BuildParallelPilotTargetsFromReadback(combined, ImmediateParallelMakerSlots),
                BuildFallbackPilotTargetsFromReadback(combined, ImmediateParallelMakerSlots),
                ImmediateParallelMakerSlots);
            string policyPoolTargets = BuildPolicyPoolParallelTargets(ImmediateParallelMakerSlots);
            string merged = MergeParallelPilotTargets(freshTargets, policyTargets, ImmediateParallelMakerSlots);
            merged = MergeParallelPilotTargets(merged, policyPoolTargets, ImmediateParallelMakerSlots);
            string activeSymbol = FirstNonNone(session == null ? null : session.ProofOwnerSymbol, session == null ? null : session.OwnerSymbol, "NONE");
            if (!string.Equals(activeSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                merged = RemoveParallelPilotTargetSymbol(merged, activeSymbol);
            return SafeText(merged, "NONE");
        }

        private static string BuildPolicyPoolParallelTargets(int max)
        {
            if (max <= 0)
                return "NONE";
            try
            {
                string combined = Apex.Platform.RootResolution.ActiveModeResolver.ResolveRuntimeLiveRoot();
                string path = System.IO.Path.Combine(combined, "runtime_policy_state.json");
                if (!System.IO.File.Exists(path))
                    return "NONE";
                string raw = System.IO.File.ReadAllText(path);
                string body = ExtractJsonArrayBody(raw, "UnifiedEdgePool");
                if (string.IsNullOrWhiteSpace(body))
                    return "NONE";
                var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var targets = new List<string>();
                var matches = System.Text.RegularExpressions.Regex.Matches(body, "\\{[^\\{\\}]*\\}");
                for (int i = 0; i < matches.Count && targets.Count < max; i++)
                {
                    string item = matches[i].Value;
                    string symbol = ExtractJsonStringValue(item, "Symbol").Trim().ToUpperInvariant();
                    string status = ExtractJsonStringValue(item, "Status");
                    string maturity = ExtractJsonStringValue(item, "Maturity");
                    bool killed = ExtractJsonBoolValue(item, "IsKilled");
                    bool suppressed = ExtractJsonBoolValue(item, "IsSuppressed");
                    if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                        || !symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase)
                        || symbols.Contains(symbol)
                        || killed
                        || suppressed
                        || IsRuntimePolicyBlockedSymbol(symbol)
                        || IsKnownIlliquidMakerTrapSymbol(symbol)
                        || !LocalL2BookMirror.Instance.IsMirrored(symbol))
                        continue;
                    if (!string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(maturity, "SHADOW", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string side = ExtractJsonStringValue(item, "Side").Trim().ToUpperInvariant();
                    if (string.IsNullOrEmpty(side)) side = "LONG";
                    string horizon = ExtractJsonStringValue(item, "Horizon").Trim().ToLowerInvariant();
                    if (string.IsNullOrEmpty(horizon)) horizon = "30m";
                    symbols.Add(symbol);
                    targets.Add(symbol + "_" + side + "_" + horizon);
                }
                return targets.Count == 0 ? "NONE" : string.Join("|", targets.ToArray());
            }
            catch
            {
                return "NONE";
            }
        }

        private static string ExtractJsonArrayBody(string raw, string key)
        {
            string safeRaw = SafeText(raw, string.Empty);
            string safeKey = "\"" + SafeText(key, string.Empty) + "\"";
            int keyIdx = safeRaw.IndexOf(safeKey, StringComparison.OrdinalIgnoreCase);
            if (keyIdx < 0)
                return string.Empty;
            int openIdx = safeRaw.IndexOf('[', keyIdx);
            if (openIdx < 0)
                return string.Empty;
            int depth = 0;
            for (int i = openIdx; i < safeRaw.Length; i++)
            {
                char ch = safeRaw[i];
                if (ch == '[')
                    depth++;
                else if (ch == ']')
                {
                    depth--;
                    if (depth == 0)
                        return safeRaw.Substring(openIdx + 1, i - openIdx - 1);
                }
            }
            return string.Empty;
        }


        private static bool ExtractJsonBoolValue(string raw, string key)
        {
            string safeRaw = SafeText(raw, string.Empty);
            string pattern = "\"" + SafeText(key, string.Empty) + "\"\\s*:\\s*(true|false)";
            var match = System.Text.RegularExpressions.Regex.Match(safeRaw, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match == null || !match.Success || match.Groups.Count < 2)
                return false;
            return string.Equals(match.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static string RemoveParallelPilotTargetSymbol(string rows, string symbol)
        {
            string safe = SafeText(rows, "NONE");
            string safeSymbol = SafeText(symbol, "NONE").Trim().ToUpperInvariant();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return safe;
            var partsList = new List<string>();
            AddParallelPilotRows(partsList, safe);
            string[] parts = partsList.ToArray();
            var kept = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string target = NormalizeParallelPilotTarget(parts[i]);
                if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.Equals(ExtractTargetSymbol(target), safeSymbol, StringComparison.OrdinalIgnoreCase))
                    continue;
                kept.Add(parts[i]);
            }
            return kept.Count == 0 ? "NONE" : string.Join("|", kept.ToArray());
        }

        private ReadyOrderAttemptResult TrySubmitReadyTestnetOrder(ExecutionSessionState session, UnifiedExchangeClient client, ExecutionClientState clientState, string target, string symbol, string budgetBundle, CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            // LEGACY TEARDOWN, STAGE 2 (2026-07-21). This was the shared order-submit choke point for
            // every legacy "parallel pilot" / managed-proof NEW-entry caller. Its 449-line body sat
            // behind an unconditional early return and had been unreachable since the legacy entry
            // retirement; stage 1 made that retirement a const, so no configuration can reach it either.
            // Deleted rather than left in place: unreachable order-placement code next to a live trading
            // path is not neutral -- it is a second, untested way to reach the exchange that any future
            // edit to the guard silently re-arms. EdgeLibrary is the sole decision source for new entries.
            //
            // Deliberately still a real function with its original signature and result contract: the
            // four callers keep compiling and keep receiving an explicit, named refusal instead of a
            // silent no-op. This path never handled exits, so nothing here can affect a position that is
            // already open -- see AccountReconciliation's reduce-only repair, which survives teardown.
            var result = new ReadyOrderAttemptResult();
            result.Success = false;
            result.Blocker = "LEGACY_HORIZON_ENGINE_RETIRED";
            result.Error = "LEGACY_HORIZON_ENGINE_RETIRED: new entries disabled, EdgeLibrary is the sole live decision source for new positions";
            return result;
        }


        private static string ExtractTargetHorizon(string target)
        {
            string safe = SafeText(target, "NONE").Replace('_', ' ');
            string[] parts = safe.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length >= 2)
                {
                    char last = part[part.Length - 1];
                    if ((last == 'm' || last == 'M' || last == 'h' || last == 'H') && char.IsDigit(part[0]))
                        return part;
                }
            }
            return ExecutionParams.GetFallbackHorizonLabel();
        }


        private static bool BuildPreOrderEntryGatePass(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            if (readback.Length == 0)
                return false;
            if (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase))
                return string.Equals(BuildReadyRouteEntryBlocker(session, readback), "NONE", StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(BuildReadyRouteEntryBlocker(session, readback), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            string fillQuality = FirstNonNone(session.FillQualityVerdict, ExtractDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict), "NONE");
            if (fillQuality.IndexOf("ENTRY_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || fillQuality.IndexOf("BAD_SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || fillQuality.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0 && fillQuality.IndexOf("FAIL", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (!string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TargetClass), "Testnet Edge", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            decimal mtc = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), 0m);
            decimal required = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRequired), MinFullyLoadedMoveToCostRatio);
            if (required < MinFullyLoadedMoveToCostRatio)
                required = MinFullyLoadedMoveToCostRatio;
            decimal net = ParseDecimal(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNet), "0"), 0m);
            if (mtc < required || net <= 0m)
                return false;
            return string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionFeasible), "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionFeasibilityBlocker), "NONE", StringComparison.OrdinalIgnoreCase);
        }


        private string BuildExactTestnetOrderBlockerForReady(ExecutionSessionState session, UnifiedExchangeClient client, ExecutionClientState clientState, bool ownerReady, bool capitalAdmitted, CanonicalPaths paths, string budgetBundle)
        {
            bool fastMakerPrecheckPass = session != null
                && string.Equals(ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "fast_maker_precheck_state"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase);
            if (session == null)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
            string candidateEdgeId = ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "target").Replace(" ", "_");
            string candidateSymbol = FirstNonNone(
                ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "symbol"),
                ExtractTargetSymbol(candidateEdgeId),
                session.OwnerSymbol,
                "NONE");
            string candidateReadbackForSubmit = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            if ((!ownerReady && !fastMakerPrecheckPass)
                || string.IsNullOrWhiteSpace(candidateSymbol)
                || string.Equals(candidateSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
            if ((clientState == null || !clientState.Connected || !clientState.TestnetGuardPass) && paths != null)
            {
                try
                {
                    ExecutionClientState diskClientState = this.store.ReadJson(Path.Combine(paths.RuntimeLiveRoot, ClientStateFile), new ExecutionClientState());
                    if (diskClientState != null && diskClientState.Connected && diskClientState.TestnetGuardPass)
                        clientState = diskClientState;
                }
                catch { }
            }
            string routeEntryBlocker = BuildReadyRouteEntryBlocker(session, session.SurvivorProductReadbackBundle, paths);
            if (!string.Equals(routeEntryBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && fastMakerPrecheckPass
                && CanRunParallelWithManagedExposure(session, candidateSymbol)
                && IsTrueParallelManagedSessionMemoryBlocker(session.ExactBlocker, routeEntryBlocker))
                routeEntryBlocker = "NONE";
            if (!string.Equals(routeEntryBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return routeEntryBlocker;
            if (HasActiveProofOrder(session) && !CanRunParallelWithManagedExposure(session, candidateSymbol))
                return "SYMBOL_PROOF_ALREADY_OPEN";
            string accountOpenOrderBlocker = RefreshAccountWideOpenOrderSubmitGuard(session, client);
            if (!string.Equals(accountOpenOrderBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && fastMakerPrecheckPass
                && CanRunParallelWithManagedExposure(session, candidateSymbol)
                && IsTrueParallelManagedSessionMemoryBlocker(session.ExactBlocker, accountOpenOrderBlocker))
                accountOpenOrderBlocker = "NONE";
            if (!string.Equals(accountOpenOrderBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return accountOpenOrderBlocker;
            if (!string.Equals(candidateReadbackForSubmit, string.Empty, StringComparison.OrdinalIgnoreCase))
                session.SurvivorProductReadbackBundle = candidateReadbackForSubmit;
            if (!fastMakerPrecheckPass && IsReadyWindowExpired(session.SurvivorProductReadbackBundle))
                return "TESTNET_READY_WINDOW_EXPIRED";
            if (clientState == null)
                return "TESTNET_CLIENT_NOT_READY";
            if (!clientState.Connected)
                return clientState.ExactBlocker != null && (clientState.ExactBlocker.IndexOf("CONFIG", StringComparison.OrdinalIgnoreCase) >= 0 || clientState.ExactBlocker.IndexOf("CREDENTIAL", StringComparison.OrdinalIgnoreCase) >= 0 || clientState.ExactBlocker.IndexOf("SECRET", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? "TESTNET_CREDENTIALS_MISSING"
                    : "TESTNET_CLIENT_NOT_READY";
            if (!clientState.TestnetGuardPass)
                return "TESTNET_ROUTE_DISABLED_RISK_LOCK";
            if (client != null && client.DryRun)
                return "TESTNET_ROUTE_DISABLED_DRY_RUN";
            string budgetBlocker = ExtractDelimitedValue(budgetBundle, "testnet_budget_blocker");
            if (!string.Equals(budgetBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                return SafeText(budgetBlocker, "TESTNET_RISK_BUDGET_LOCKED");
            if (!capitalAdmitted && !this.AllowsUnlimitedTestnetProofCapital(paths, session, client, clientState, candidateSymbol))
                return "RISK_BUDGET_BLOCKED";
            if (!string.Equals(candidateReadbackForSubmit, string.Empty, StringComparison.OrdinalIgnoreCase))
                session.SurvivorProductReadbackBundle = candidateReadbackForSubmit;
            var capResult = new CappedParallelProofService().Evaluate(new CappedParallelProofInput
            {
                CandidateEdgeId = candidateEdgeId,
                CandidateSymbol = candidateSymbol,
                CandidateFamilyKey = ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "family_key"),
                CandidateCorrelationKey = ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "correlation_key"),
                ActiveProofCount = Math.Max(0, session.ActiveProofCount),
                ActiveProofEdges = session.ActiveProofEdges,
                MaxOpenProofs = ImmediateParallelMakerSlots,
                ActiveProofExitResolved = session.ActiveProofCount <= 0 || (!string.Equals(session.ExitLifecycleState, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase) && !string.Equals(session.ProofLifecycleHealth, "PROOF_LIFECYCLE_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase)),
                ProofTruthClean = !string.Equals(session.ExchangeReconciliationState, "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase),
                RiskBudgetPositive = string.Equals(budgetBlocker, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase),
                RouteReady = clientState.TestnetGuardPass && client != null && !client.DryRun,
                EntryGatePass = fastMakerPrecheckPass || BuildPreOrderEntryGatePass(session)
            });
            session.ParallelProofCapacityRemaining = capResult.CapacityRemaining;
            session.ParallelProofBlocker = capResult.Blocker;
            session.CorrelationCapState = capResult.CorrelationCapState;
            session.FamilyCapState = capResult.FamilyCapState;
            if (!capResult.Allowed)
                return capResult.Blocker;
            string originalSessionBlocker = session == null ? "NONE" : SafeText(session.ExactBlocker, "NONE");
            string sessionBlocker = BuildExactTestnetOrderBlockerFromSession(session);
            if (fastMakerPrecheckPass && IsFastMakerPilotMemoryBlocker(originalSessionBlocker))
                sessionBlocker = "NONE";
            if (fastMakerPrecheckPass
                && CanRunParallelWithManagedExposure(session, candidateSymbol)
                && IsTrueParallelManagedSessionMemoryBlocker(originalSessionBlocker, sessionBlocker))
                sessionBlocker = "NONE";
            if (IsStaleThinTradeSessionBlocker(session, sessionBlocker))
                sessionBlocker = "NONE";
            if (!string.Equals(sessionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return sessionBlocker;
            return "TESTNET_ORDER_SUBMIT_READY";
        }


        private static void AddMergedParallelPilotTargets(List<string> targets, HashSet<string> symbols, string rows, int max)
        {
            if (targets == null || symbols == null || targets.Count >= max)
                return;
            string safe = SafeText(rows, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return;
            var partsList = new List<string>();
            AddParallelPilotRows(partsList, safe);
            string[] parts = partsList.ToArray();
            for (int i = 0; i < parts.Length && targets.Count < max; i++)
            {
                string row = SafeText(parts[i], "NONE");
                int equalsIdx = row.IndexOf('=');
                int colonIdx = row.IndexOf(':');
                if (equalsIdx >= 0 && equalsIdx + 1 < row.Length && (colonIdx < 0 || equalsIdx < colonIdx))
                    row = row.Substring(equalsIdx + 1);
                string target = NormalizeParallelPilotTarget(row);
                if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                string symbol = ExtractTargetSymbol(target);
                if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || symbols.Contains(symbol)
                    || IsRuntimePolicyBlockedSymbol(symbol)
                    || IsKnownIlliquidMakerTrapSymbol(symbol))
                    continue;
                symbols.Add(symbol);
                targets.Add(RowHasCandidateMetrics(row) ? row : target);
            }
        }

        private static bool RowHasCandidateMetrics(string row)
        {
            string safe = SafeText(row, string.Empty);
            return safe.IndexOf("mtc=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("net=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("oos=", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("blocker=", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string HydrateProofLearningCandidateReadback(string readback, string row)
        {
            string updated = SafeText(readback, string.Empty);
            string mtc = ExtractRowValue(row, "mtc");
            string net = ExtractRowValue(row, "net");
            if (string.Equals(net, "NONE", StringComparison.OrdinalIgnoreCase))
                net = ExtractRowValue(row, "expected_net_bps");
            if (string.Equals(net, "NONE", StringComparison.OrdinalIgnoreCase))
                net = ExtractRowValue(row, "expected_net");
            if (string.Equals(net, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string targetSide = ExtractTargetSide(ExtractDelimitedValue(updated, "target"));
                if (string.Equals(targetSide, "LONG", StringComparison.OrdinalIgnoreCase))
                    net = ExtractRowValue(row, "long_fl");
                else if (string.Equals(targetSide, "SHORT", StringComparison.OrdinalIgnoreCase))
                    net = ExtractRowValue(row, "short_fl");
            }
            string edge = ExtractRowValue(row, "edge");
            string risk = ExtractRowValue(row, "risk");
            string oos = FirstNonNone(ExtractRowValue(row, "oos"), ExtractRowValue(row, "oos_status"), "NONE");
            string oosFinality = FirstNonNone(ExtractRowValue(row, "oos_finality"), ExtractRowValue(row, "finality"), "NONE");
            string blocker = FirstNonNone(ExtractRowValue(row, "blocker"), "NONE");
            if (!string.Equals(mtc, "NONE", StringComparison.OrdinalIgnoreCase))
                updated = SetDelimitedValue(updated, "move_to_cost_ratio", mtc);
            if (!string.Equals(net, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                updated = SetDelimitedValue(updated, "fully_loaded_net", net);
                updated = SetDelimitedValue(updated, "maker_expected_net", net);
            }
            if (!string.Equals(edge, "NONE", StringComparison.OrdinalIgnoreCase))
                updated = SetDelimitedValue(updated, "edge_power_score", edge);
            if (!string.Equals(risk, "NONE", StringComparison.OrdinalIgnoreCase))
                updated = SetDelimitedValue(updated, "risk_score", risk);
            if (!string.Equals(oos, "NONE", StringComparison.OrdinalIgnoreCase))
                updated = SetDelimitedValue(updated, "oos_status", oos);
            if (!string.Equals(oosFinality, "NONE", StringComparison.OrdinalIgnoreCase))
                updated = SetDelimitedValue(updated, "oos_finality", oosFinality);
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                updated = SetDelimitedValue(updated, "memory_blocker", blocker);
            updated = SetDelimitedValue(updated, "move_to_cost_required", MinFullyLoadedMoveToCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            return updated;
        }


        private static string BuildFallbackPilotTargetsFromReadback(string readback, int max)
        {
            if (max <= 0)
                return "NONE";
            var rows = new List<string>();
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestDirectionalCandidate));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.NextDirectionalTarget));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosPassEdge));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosEligibleEdge));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBest));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopCandidates));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10ByProfitVelocity));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10ByMtc));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10ClosestToTestnetEdge));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10LowestCost));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestByHorizon));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestBySide));
            if (rows.Count == 0)
                return "NONE";
            var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var targets = new List<string>();
            for (int i = 0; i < rows.Count; i++)
            {
                string target = NormalizeParallelPilotTarget(rows[i]);
                if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                string symbol = ExtractTargetSymbol(target);
                if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || symbols.Contains(symbol)
                    || IsRuntimePolicyBlockedSymbol(symbol))
                    continue;
                symbols.Add(symbol);
                targets.Add(RowHasCandidateMetrics(rows[i]) ? rows[i] : target);
                if (targets.Count >= max)
                    break;
            }
            return targets.Count == 0 ? "NONE" : string.Join("|", targets.ToArray());
        }

        private static bool IsFastMakerPilotMemoryBlocker(string blocker)
        {
            string safe = SafeText(blocker, "NONE");
            return string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsStaleThinTradeSessionBlocker(ExecutionSessionState session, string sessionBlocker)
        {
            if (session == null)
                return false;
            string blocker = SafeText(sessionBlocker, "NONE");
            if (!string.Equals(blocker, "TESTNET_THIN_TRADE_REJECTED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(blocker, "TESTNET_FULLY_LOADED_EDGE_TOO_SMALL", StringComparison.OrdinalIgnoreCase))
                return false;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            if (string.IsNullOrWhiteSpace(readback))
                return false;
            if (!string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TargetClass), "Testnet Edge", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TestnetState), "READY", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!IsOosPassForLegal(ExtractDelimitedValue(readback, ReadbackKeys.OosStatus)))
                return false;
            if (!string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionFeasible), "true", StringComparison.OrdinalIgnoreCase))
                return false;
            decimal mtc = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), 0m);
            decimal required = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRequired), MinFullyLoadedMoveToCostRatio);
            if (required < MinFullyLoadedMoveToCostRatio)
                required = MinFullyLoadedMoveToCostRatio;
            decimal net = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), 0m);
            string cost = SafeText(ExtractDelimitedValue(readback, ReadbackKeys.CostBlockerComponent), "NONE");
            return mtc >= required
                && net > 0m
                && string.Equals(cost, "NONE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTrueParallelManagedSessionMemoryBlocker(string originalBlocker, string mappedBlocker)
        {
            string original = SafeText(originalBlocker, "NONE");
            string mapped = SafeText(mappedBlocker, "NONE");
            if (string.Equals(mapped, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(mapped, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mapped, "NO_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mapped, "NO_TESTNET_EDGE_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mapped, "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mapped, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mapped, "ACTIVE_PROOF_ORDER_OPEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mapped, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mapped, "TESTNET_OPEN_ORDER_EXISTS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mapped, "TESTNET_OPEN_POSITION_EXISTS", StringComparison.OrdinalIgnoreCase))
                return true;
            if (original.IndexOf("ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase) >= 0
                || original.IndexOf("MONITOR_EXIT_ORDER", StringComparison.OrdinalIgnoreCase) >= 0
                || original.IndexOf("MONITOR_ENTRY_ORDER", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return string.Equals(mapped, "TESTNET_ORDER_API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase)
                && (original.IndexOf("ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase) >= 0
                    || original.IndexOf("EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase) >= 0
                    || original.IndexOf("ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string BuildExactTestnetOrderBlockerFromSession(ExecutionSessionState session)
        {
            string blocker = session == null ? "NONE" : SafeText(session.ExactBlocker, "NONE");
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (blocker.IndexOf("THIN_TRADE", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("MOVE_TO_COST", StringComparison.OrdinalIgnoreCase) >= 0
                || blocker.IndexOf("does not cover costs", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_THIN_TRADE_REJECTED";
            if (blocker.IndexOf("SYMBOL", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("TRADABLE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_SYMBOL_NOT_TRADABLE";
            if (blocker.IndexOf("PRECISION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_PRECISION_BLOCKED";
            if (blocker.IndexOf("MIN_NOTIONAL", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("NOTIONAL", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_MIN_NOTIONAL_BLOCKED";
            if (blocker.IndexOf("BALANCE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_BALANCE_UNAVAILABLE";
            if (blocker.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_FULLY_LOADED_EDGE_TOO_SMALL";
            if (blocker.IndexOf("BUDGET", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("CAPITAL", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_RISK_BUDGET_LOCKED";
            if (blocker.IndexOf("OPEN_ORDER", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("ORDER_OPEN", StringComparison.OrdinalIgnoreCase) >= 0)
                return HasActiveProofOrder(session) ? "TESTNET_OPEN_ORDER_EXISTS" : "NONE";
            if (blocker.IndexOf("OPEN_POSITION", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("POSITION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_OPEN_POSITION_EXISTS";
            if (blocker.IndexOf("DRY_RUN", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("GUARD", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("ROUTE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_ROUTE_DISABLED_BY_CONFIG";
            if (blocker.IndexOf("TESTNET", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("API", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("CONNECT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_CLIENT_NOT_READY";
            if (blocker.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_READY_WINDOW_EXPIRED";
            if (blocker.IndexOf("EXPIRE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_READY_WINDOW_EXPIRED";
            if (blocker.IndexOf("OWNER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
            if (blocker.IndexOf("ORDER_PLACEMENT_FAILED", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("EXCHANGE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_ORDER_API_REJECTED_CODED";
            return "TESTNET_ORDER_API_REJECTED_CODED";
        }

        private static string BuildExactTestnetOrderBlockerFromPublicBlocker(string publicBlocker)
        {
            string blocker = SafeText(publicBlocker, "NO_TESTNET_EDGE");
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (string.Equals(blocker, "NO_TESTNET_EDGE_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "NO_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "NO_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                return "NO_TESTNET_EDGE_READY";
            if (string.Equals(blocker, "EXECUTION_SESSION_STALE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "EXECUTION_DIAGNOSTIC_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return blocker;
            if (string.Equals(blocker, "TESTNET_THIN_TRADE_REJECTED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "TESTNET_FULLY_LOADED_EDGE_TOO_SMALL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "TESTNET_ORDER_API_REJECTED_CODED", StringComparison.OrdinalIgnoreCase))
                return blocker;
            if (blocker.StartsWith("TESTNET_", StringComparison.OrdinalIgnoreCase))
                return blocker;
            if (blocker.IndexOf("DATA", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_READY_WINDOW_EXPIRED";
            if (blocker.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_FULLY_LOADED_EDGE_TOO_SMALL";
            if (blocker.IndexOf("ORDER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_OPEN_ORDER_EXISTS";
            if (blocker.IndexOf("POSITION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_OPEN_POSITION_EXISTS";
            return "TESTNET_ROUTE_DISABLED_NO_EDGE";
        }

        private static string BuildReadyExecutionNextAction(string blocker)
        {
            string safe = SafeText(blocker, "TESTNET_ROUTE_DISABLED");
            if (string.Equals(safe, "TESTNET_ORDER_SUBMIT_READY", StringComparison.OrdinalIgnoreCase))
                return "RUN_TESTNET_TRADE";
            if (string.Equals(safe, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
            if (string.Equals(safe, "NO_TESTNET_EDGE_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TESTNET_ROUTE_DISABLED_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_DIRECTIONAL_EDGE";
            if (safe.IndexOf("NO_TARGET", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FIX_CLASS_CONSISTENCY";
            if (safe.IndexOf("EXECUTION_SESSION_STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FIX_EXECUTION_SESSION_REFRESH";
            if (safe.IndexOf("THIN_TRADE", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ROTATE_CANDIDATE";
            if (safe.IndexOf("COST_GROSS", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ROTATE_CANDIDATE";
            if (safe.IndexOf("STALE_READY", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("READY_EXPIRED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "WAIT_MORE_DATA";
            if (safe.IndexOf("MAX_PARALLEL_PROOFS", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("PROOF_ALREADY_OPEN", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("CORRELATION_CAP", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_CAPPED_PARALLEL_PROOF";
            if (safe.IndexOf("OPEN_ORDER", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("ORPHAN_ORDER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RECONCILE_EXCHANGE_ORDER_AND_PROOF_STATE";
            if (safe.IndexOf("MAKER_FILL", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MAKER_ROUTE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ROUTE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (safe.IndexOf("ENTRY_QUALITY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "WAIT_ENTRY_QUALITY";
            if (safe.IndexOf("RISK_BUDGET", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FIX_TESTNET_BUDGET";
            if (safe.IndexOf("TESTNET_BUDGET", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("MIN_NOTIONAL", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("PRECISION", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("POSITION_SIZE_ZERO", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FIX_TESTNET_BUDGET";
            return "FIX_EXECUTION_TRIGGER";
        }

        private bool AllowsUnlimitedTestnetProofCapital(CanonicalPaths paths, ExecutionSessionState session, UnifiedExchangeClient client, ExecutionClientState clientState, string ownerSymbol)
        {
            if (!UnlimitedTestnetProofMode || session == null || client == null || clientState == null || string.IsNullOrWhiteSpace(ownerSymbol))
                return false;
            if (!clientState.TestnetGuardPass || !clientState.Connected || client.DryRun)
                return false;
            return true;
        }

        private string BuildAutoTestnetProofBudgetBundle(ExecutionSessionState session, UnifiedExchangeClient client, string symbol, CanonicalPaths paths)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string blocker = "TESTNET_RISK_BUDGET_LOCKED";
            string decision = "ENDGAME_BLOCKED_BY_EXACT_OWNER";
            decimal available = 0m;
            decimal minNotional = 0m;
            decimal orderNotional = 0m;
            decimal qty = 0m;
            decimal stepSize = 0m;
            decimal price = 0m;
            if (session == null || client == null || string.IsNullOrWhiteSpace(symbol))
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            string readback = session.SurvivorProductReadbackBundle ?? string.Empty;
            string targetClass = ExtractDelimitedValue(readback, ReadbackKeys.TargetClass);
            string testnetState = ExtractDelimitedValue(readback, ReadbackKeys.TestnetState);
            string publicBlocker = ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker);
            bool fastMakerPilotReady = (string.Equals(targetClass, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(targetClass, "Candidate", StringComparison.OrdinalIgnoreCase))
                && (string.Equals(testnetState, "FAST_MAKER_PILOT_READY", StringComparison.OrdinalIgnoreCase) || string.Equals(testnetState, "READY", StringComparison.OrdinalIgnoreCase))
                && string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && string.Equals(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker), "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(targetClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase) && !fastMakerPilotReady)
            {
                blocker = "NO_TESTNET_EDGE_READY";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            if (!string.Equals(testnetState, "READY", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(testnetState, "BLOCKED", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(testnetState, "BLOCKED_BY_EXECUTION_EXACT", StringComparison.OrdinalIgnoreCase)
                && !fastMakerPilotReady)
            {
                blocker = "TESTNET_EDGE_NOT_READY";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            if (!string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !(fastMakerPilotReady && IsFastMakerPilotMemoryBlocker(publicBlocker))
                && publicBlocker.IndexOf("TESTNET", StringComparison.OrdinalIgnoreCase) < 0)
            {
                blocker = BuildExactTestnetOrderBlockerFromPublicBlocker(publicBlocker);
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            if (!fastMakerPilotReady && IsReadyWindowExpired(readback))
            {
                blocker = "TESTNET_READY_WINDOW_EXPIRED";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            string budgetCandidateSymbol = BuildSymbolFromTarget(ExtractDelimitedValue(readback, ReadbackKeys.Target));
            if (string.Equals(SafeText(budgetCandidateSymbol, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                budgetCandidateSymbol = session.OwnerSymbol;
            string requestedBudgetSymbol = SafeText(symbol, "NONE").Trim().ToUpperInvariant();
            if (!string.Equals(requestedBudgetSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(requestedBudgetSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                && !IsManagedApexExposureSymbol(session, requestedBudgetSymbol)
                && CanRunParallelWithManagedExposure(session, requestedBudgetSymbol))
                budgetCandidateSymbol = requestedBudgetSymbol;
            bool managedParallelBudgetCandidate = CanRunParallelWithManagedExposure(session, budgetCandidateSymbol);
            if (HasActiveProofOrder(session) && !CanRunParallelWithManagedExposure(session, budgetCandidateSymbol))
            {
                blocker = "SYMBOL_PROOF_ALREADY_OPEN";
                session.OpenOrderReconciliationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
                session.OrphanOrderAction = "NONE";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            if (session.BuyOrderId > 0L || session.SellOrderId > 0L || session.TradeProofOpenOrderId > 0L)
            {
                session.OrphanOrderAction = "NONE";
                if (managedParallelBudgetCandidate)
                {
                    if (string.IsNullOrWhiteSpace(session.OpenOrderReconciliationState)
                        || string.Equals(session.OpenOrderReconciliationState, "EVALUATED_PROOF_ORDER_ID_IGNORED_FOR_NEW_PROOF", StringComparison.OrdinalIgnoreCase))
                        session.OpenOrderReconciliationState = "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
                }
                else
                {
                    session.OpenOrderReconciliationState = "EVALUATED_PROOF_ORDER_ID_IGNORED_FOR_NEW_PROOF";
                    session.ProofHydrationState = "PROOF_EVALUATED_NOT_ACTIVE";
                }
            }
            string openOrdersError;
            var openOrders = client.GetAllOpenOrders(out openOrdersError);
            session.ExchangeOpenOrderCount = openOrders == null ? 0 : openOrders.Count;
            session.OpenOrderIds = BuildOpenOrderIdList(openOrders);
            session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(openOrders, openOrdersError);
            if (!string.IsNullOrWhiteSpace(openOrdersError))
            {
                blocker = "EXCHANGE_QUERY_FAILED_CODED";
                session.OpenOrderReconciliationState = "ORPHAN_ORDER_OWNER_UNKNOWN";
                session.OrphanOrderAction = "NONE";
                session.ExchangeQueryError = openOrdersError;
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            if (openOrders != null && openOrders.Count > 0)
            {
                bool apexOwned = false;
                for (int i = 0; i < openOrders.Count; i++)
                {
                    if (IsApexOwnedOpenOrder(session, openOrders[i]))
                    {
                        apexOwned = true;
                        break;
                    }
                }
                if (apexOwned && !HasActiveProofOrder(session))
                {
                    TryAdoptKnownApexOpenEntryOrder(session, openOrders, openOrdersError);
                }
                else if (apexOwned)
                {
                    TryAdoptKnownApexOpenEntryOrder(session, openOrders, openOrdersError);
                }
                if (openOrders == null || openOrders.Count == 0)
                {
                    session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
                    session.ExchangeOpenOrderCount = 0;
                    session.OpenOrderIds = "NONE";
                }
                else
                {
                    apexOwned = false;
                    for (int i = 0; i < openOrders.Count; i++)
                    {
                        if (IsApexOwnedOpenOrder(session, openOrders[i]))
                        {
                            apexOwned = true;
                            break;
                        }
                    }
                }
                if (openOrders == null || openOrders.Count == 0)
                {
                    // Known stale APEX entry orders were cancelled and readback is clean; continue to position/lot checks.
                }
                else
                {
                    bool managedParallelExposure = AreOpenOrdersOnlyManagedApexExposure(session, openOrders)
                        && CanRunParallelWithManagedExposure(session, budgetCandidateSymbol);
                    if (managedParallelExposure)
                    {
                        TryAdoptKnownOwnReduceOnlyExitOrder(session, openOrders);
                        session.OpenOrderReconciliationState = string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                            ? "EXIT_ORDER_PENDING"
                            : "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF";
                        session.OrphanOrderAction = "NONE";
                        session.ExchangeHistoryBlocker = "NONE";
                        if (string.Equals(SafeText(session.ExchangeHistoryHydrationState, "NONE"), "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                            session.ExchangeHistoryHydrationState = "KNOWN_APEX_OPEN_ORDER_RECONCILED";
                    }
                    else
                    {
                        blocker = apexOwned ? "TESTNET_OPEN_ORDER_EXISTS" : "ORPHAN_ORDER_OWNER_UNKNOWN";
                        session.OpenOrderReconciliationState = apexOwned ? "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF" : "ORPHAN_ORDER_OWNER_UNKNOWN";
                        session.OrphanOrderAction = apexOwned ? "NONE" : "BLOCK_NEW_ORDER_UNTIL_OWNER_RECONCILED";
                        session.ExchangePositionState = "POSITION_NOT_CHECKED_OPEN_ORDER_PRESENT";
                        session.ProofHydrationState = apexOwned ? "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF" : "LOCAL_PROOF_STATE_NOT_RECONCILED";
                        return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
                    }
                }
            }
            if (openOrders == null || openOrders.Count == 0)
                session.OpenOrderReconciliationState = "NO_OPEN_ORDER";
            session.OrphanOrderAction = string.IsNullOrWhiteSpace(session.OrphanOrderAction) ? "NONE" : session.OrphanOrderAction;
            var position = client.GetFuturesPosition(symbol);
            if (position != null && position.HasOpenPosition && position.PositionAmt != 0m)
            {
                blocker = "TESTNET_OPEN_POSITION_EXISTS";
                session.OpenOrderReconciliationState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
                session.ExchangePositionState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
                session.ProofHydrationState = "OPEN_POSITION_REQUIRES_PROOF_REHYDRATION";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            var lot = client.GetLotSizeFilter(symbol);
            if (lot == null || !string.IsNullOrWhiteSpace(lot.Error) || !lot.Found)
            {
                blocker = "TESTNET_SYMBOL_NOT_TRADABLE";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            stepSize = lot.StepSize;
            if (stepSize <= 0m)
            {
                blocker = "TESTNET_PRECISION_BLOCKED";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=0.0000;testnet_qty=0.00000000;testnet_qty_precision=0;testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            minNotional = lot.MinNotional > 0m ? lot.MinNotional : PrimaryMinNotional;
            string balErr;
            var balances = client.GetAccountBalances(out balErr);
            if (!string.IsNullOrWhiteSpace(balErr))
            {
                blocker = "TESTNET_BALANCE_UNAVAILABLE";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=" + minNotional.ToString("F4", inv) + ";testnet_qty=0.00000000;testnet_qty_precision=" + BuildQtyPrecision(stepSize).ToString(inv) + ";testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            var usdt = balances == null ? null : balances.Find(b => string.Equals(b.Asset, "USDT", StringComparison.OrdinalIgnoreCase));
            available = usdt == null ? 0m : usdt.Free;
            if (available <= 0m)
            {
                blocker = "TESTNET_BUDGET_ZERO";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=0.0000;testnet_order_notional=0.0000;testnet_min_notional=" + minNotional.ToString("F4", inv) + ";testnet_qty=0.00000000;testnet_qty_precision=" + BuildQtyPrecision(stepSize).ToString(inv) + ";testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            price = client.GetCurrentPrice(symbol).Price;
            if (price <= 0m)
                price = client.GetMarkPrice(symbol).Price;
            if (price <= 0m)
            {
                blocker = "TESTNET_SYMBOL_NOT_TRADABLE";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=" + available.ToString("F4", inv) + ";testnet_order_notional=0.0000;testnet_min_notional=" + minNotional.ToString("F4", inv) + ";testnet_qty=0.00000000;testnet_qty_precision=" + BuildQtyPrecision(stepSize).ToString(inv) + ";testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            decimal fullyLoadedNet = 0m;
            decimal.TryParse(ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
            if (fullyLoadedNet <= 0m)
                decimal.TryParse(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNet), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
            if (fullyLoadedNet <= 0m)
                decimal.TryParse(ExtractDelimitedValue(readback, ReadbackKeys.MakerExpectedNet), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
            if (fullyLoadedNet <= 0m)
                decimal.TryParse(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNetBps), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
            if (fullyLoadedNet <= 0m)
                decimal.TryParse(ExtractDelimitedValue(readback, ReadbackKeys.Net), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
            if (fullyLoadedNet <= 0m)
            {
                string scan = SafeText(session.CandidateScanTruth, string.Empty);
                string scanSymbol = ExtractDelimitedValue(scan, "symbol");
                if (string.Equals(scanSymbol, symbol, StringComparison.OrdinalIgnoreCase))
                {
                    decimal.TryParse(ExtractDelimitedValue(scan, "expected_net_bps"), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
                    if (fullyLoadedNet <= 0m)
                        decimal.TryParse(ExtractDelimitedValue(scan, "expected_net"), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
                    if (fullyLoadedNet <= 0m)
                        decimal.TryParse(ExtractDelimitedValue(scan, "maker_expected_net"), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
                    if (fullyLoadedNet <= 0m)
                        decimal.TryParse(ExtractDelimitedValue(scan, "fully_loaded_net"), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
                    if (fullyLoadedNet <= 0m)
                        decimal.TryParse(ExtractDelimitedValue(scan, "net"), System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
                }
            }
            if (fullyLoadedNet <= 0m && fastMakerPilotReady)
            {
                string pilotRow = FirstParallelPilotTargetRowForSession(session, FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                    ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),
                    ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge),
                    "NONE"));
                string pilotNet = FirstNonNone(
                    ExtractRowValue(pilotRow, "net"),
                    ExtractRowValue(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge), "net"),
                    ExtractRowValue(ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge), "net"),
                    "0");
                decimal.TryParse(pilotNet, System.Globalization.NumberStyles.Any, inv, out fullyLoadedNet);
            }
            if (fullyLoadedNet <= 0m || fullyLoadedNet < MinFullyLoadedSafetyMarginUsdt)
            {
                blocker = "TESTNET_FULLY_LOADED_EDGE_TOO_SMALL";
                orderNotional = BuildDesiredTestnetRehearsalNotional(available, minNotional);
                return "testnet_budget_mode=AUTO;testnet_budget_available=" + (available > 0m).ToString().ToLowerInvariant() + ";testnet_budget_amount=" + available.ToString("F4", inv) + ";testnet_order_notional=" + orderNotional.ToString("F4", inv) + ";testnet_min_notional=" + minNotional.ToString("F4", inv) + ";testnet_qty=0.00000000;testnet_qty_precision=" + BuildQtyPrecision(stepSize).ToString(inv) + ";testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision + ";fully_loaded_net=" + fullyLoadedNet.ToString("F4", inv);
            }
            orderNotional = BuildDesiredTestnetRehearsalNotional(available, minNotional);
            if (available < orderNotional)
            {
                blocker = "TESTNET_BUDGET_INSUFFICIENT_FOR_REHEARSAL_SIZE";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=" + available.ToString("F4", inv) + ";testnet_order_notional=" + orderNotional.ToString("F4", inv) + ";testnet_min_notional=" + minNotional.ToString("F4", inv) + ";testnet_qty=0.00000000;testnet_qty_precision=" + BuildQtyPrecision(stepSize).ToString(inv) + ";testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            qty = FloorToStep(orderNotional / price, stepSize);
            if (lot.MinQty > 0m && qty < lot.MinQty)
                qty = CeilToStep(lot.MinQty, stepSize);
            if (minNotional > 0m && qty * price < minNotional)
                qty = CeilToStep(minNotional / price, stepSize);
            if (qty <= 0m)
            {
                blocker = "TESTNET_POSITION_SIZE_ZERO";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=" + available.ToString("F4", inv) + ";testnet_order_notional=" + orderNotional.ToString("F4", inv) + ";testnet_min_notional=" + minNotional.ToString("F4", inv) + ";testnet_qty=0.00000000;testnet_qty_precision=" + BuildQtyPrecision(stepSize).ToString(inv) + ";testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            orderNotional = qty * price;
            if (minNotional > 0m && orderNotional < minNotional)
            {
                blocker = "TESTNET_MIN_NOTIONAL_BLOCKED";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=" + available.ToString("F4", inv) + ";testnet_order_notional=" + orderNotional.ToString("F4", inv) + ";testnet_min_notional=" + minNotional.ToString("F4", inv) + ";testnet_qty=" + qty.ToString("F8", inv) + ";testnet_qty_precision=" + BuildQtyPrecision(stepSize).ToString(inv) + ";testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            if (orderNotional > available)
            {
                blocker = "TESTNET_BUDGET_INSUFFICIENT_FOR_REHEARSAL_SIZE";
                return "testnet_budget_mode=AUTO;testnet_budget_available=false;testnet_budget_amount=" + available.ToString("F4", inv) + ";testnet_order_notional=" + orderNotional.ToString("F4", inv) + ";testnet_min_notional=" + minNotional.ToString("F4", inv) + ";testnet_qty=" + qty.ToString("F8", inv) + ";testnet_qty_precision=" + BuildQtyPrecision(stepSize).ToString(inv) + ";testnet_budget_blocker=" + blocker + ";testnet_budget_decision=" + decision;
            }
            blocker = "TESTNET_ORDER_SUBMIT_READY";
            decision = "AUTO_TESTNET_BUDGET_ACTIVE";
            decimal rehearsalLeverage = BuildRecommendedTestnetRehearsalLeverage(readback);
            decimal allocationScore = BuildTestnetRehearsalAllocationScore(readback);
            decimal liquidationBuffer = Math.Round(Math.Max(0.0100m, 0.0500m - ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RiskScore), 0.25m) * 0.0200m), 4);
            return "testnet_budget_mode=AUTO"
                + ";testnet_budget_available=true"
                + ";testnet_budget_amount=" + available.ToString("F4", inv)
                + ";testnet_order_notional=" + orderNotional.ToString("F4", inv)
                + ";testnet_min_notional=" + minNotional.ToString("F4", inv)
                + ";testnet_qty=" + qty.ToString("F8", inv)
                + ";testnet_qty_precision=" + BuildQtyPrecision(stepSize).ToString(inv)
                + ";testnet_budget_blocker=" + blocker
                + ";testnet_budget_decision=" + decision
                + ";recommended_position_size=" + orderNotional.ToString("F4", inv)
                + ";max_allowed_position_size=" + Math.Max(FirstTestnetTradeMaxNotional, minNotional).ToString("F4", inv)
                + ";recommended_leverage=" + rehearsalLeverage.ToString("F2", inv)
                + ";max_allowed_leverage=5.00"
                + ";liquidation_buffer=" + liquidationBuffer.ToString("F4", inv)
                + ";allocation_score=" + allocationScore.ToString("F4", inv)
                + ";risk_budget=POSITIVE"
                + ";size_reason=REHEARSAL_SIZE_BY_BALANCE_RISK_MIN_NOTIONAL"
                + ";leverage_reason=REHEARSAL_LEVERAGE_BY_EDGE_RISK";
        }

        private static decimal BuildDesiredTestnetRehearsalNotional(decimal available, decimal minNotional)
        {
            decimal exchangeMin = minNotional > 0m ? minNotional : PrimaryMinNotional;
            decimal dynamic = available > 0m ? available * PrimaryCapitalFractionPct / 100m : PrimaryMinNotional;
            if (dynamic < PrimaryMinNotional)
                dynamic = PrimaryMinNotional;
            if (dynamic > PrimaryMaxNotional)
                dynamic = PrimaryMaxNotional;
            decimal desired = Math.Max(dynamic, exchangeMin);
            if (desired > FirstTestnetTradeMaxNotional && exchangeMin <= FirstTestnetTradeMaxNotional)
                desired = FirstTestnetTradeMaxNotional;
            return Math.Round(Math.Max(exchangeMin, desired), 4);
        }

        private static decimal BuildRecommendedTestnetRehearsalLeverage(string readback)
        {
            decimal existing = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RecommendedLeverage), 0m);
            if (existing > 0m)
                return Math.Round(Math.Max(1m, Math.Min(5m, existing)), 2);
            decimal mtc = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), 1m);
            decimal risk = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RiskScore), 0.35m);
            decimal confidence = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ConfidenceScore), 0.50m);
            decimal raw = 1m + Math.Min(3m, mtc / 1.50m) + confidence - risk * 2m;
            return Math.Round(Math.Max(1m, Math.Min(5m, raw)), 2);
        }

        private static decimal BuildTestnetRehearsalAllocationScore(string readback)
        {
            decimal expectedGrowth = Math.Max(0m, ParseDecimal(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedWeeklyGrowth), ExtractDelimitedValue(readback, ReadbackKeys.CapitalGrowthCandidateWeeklyPct), ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), "0"), 0m));
            decimal confidence = Math.Max(0m, Math.Min(1m, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ConfidenceScore), 0.50m)));
            decimal proof = Math.Max(0.25m, Math.Min(1m, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofScore), 0.25m)));
            decimal liquidity = Math.Max(0m, Math.Min(1m, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LiquidityScore), 0.50m)));
            decimal executionQuality = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionFeasible), "true", StringComparison.OrdinalIgnoreCase) ? 1m : 0.50m;
            decimal risk = Math.Max(0m, Math.Min(1m, ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RiskScore), 0.35m)));
            return Math.Round(expectedGrowth * confidence * proof * liquidity * executionQuality * Math.Max(0m, 1m - risk), 4);
        }

        private static bool IsReadyWindowExpired(string readback)
        {
            string deadline = ExtractDelimitedValue(readback, ReadbackKeys.ReadyExecutionDeadline);
            if (string.IsNullOrWhiteSpace(deadline) || string.Equals(deadline, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            DateTime parsed;
            if (!DateTime.TryParse(deadline, null, System.Globalization.DateTimeStyles.RoundtripKind, out parsed))
                return false;
            return DateTime.UtcNow > parsed.ToUniversalTime();
        }


        private static string BuildEndgameProofVerdict(ExecutionSessionState session)
        {
            if (session == null)
                return "PROOF_REQUIRED";
            string proofState = BuildEndgameProofState(session);
            if (string.Equals(proofState, "ORDER_OPEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(proofState, "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase))
                return "PROOF_RUNNING";
            if (!string.Equals(proofState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                return "PROOF_REQUIRED";
            string rootCause = BuildEntryRootCause(session);
            if (rootCause.IndexOf("ENTRY_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                || rootCause.IndexOf("ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase) >= 0
                || rootCause.IndexOf("EXPECTED_NET_AT_SUBMIT_NEGATIVE", StringComparison.OrdinalIgnoreCase) >= 0
                || rootCause.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) >= 0
                || rootCause.IndexOf("SPREAD_ABOVE_ALLOWED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROOF_FAIL_ENTRY";
            bool missingCloseEvidence = session.TradeProofCloseOrderId <= 0L
                && session.SellOrderId <= 0L
                && session.SellExecutedQty <= 0m
                && session.RealizedPnlUsdt == 0m;
            if (missingCloseEvidence)
                return "PROOF_FAIL_EXECUTION";
            decimal expected = session.TradeProofExpectedFullyLoadedPnlUsdt != 0m ? session.TradeProofExpectedFullyLoadedPnlUsdt : session.ExpectedFullyLoadedPnlUsdt;
            decimal delta = session.RealizedPnlUsdt - expected;
            string passVerdict = SafeText(session.PassVerdict, "NONE");
            if (session.RealizedPnlUsdt < 0m)
            {
                if (!string.IsNullOrWhiteSpace(session.FillQualityVerdict) && session.FillQualityVerdict.IndexOf("ENTRY_FAIL", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "PROOF_FAIL_ENTRY";
                return "PROOF_FAIL_EXIT";
            }
            if (passVerdict.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0 && delta >= 0.1000m)
                return "PROOF_STRONG_PASS";
            if (passVerdict.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0 || (session.RealizedPnlUsdt >= 0m && delta >= -0.0500m))
                return "PROOF_PASS";
            if (!string.IsNullOrWhiteSpace(session.FillQualityVerdict) && session.FillQualityVerdict.IndexOf("ENTRY_FAIL", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROOF_FAIL_ENTRY";
            if (passVerdict.IndexOf("NEGATIVE_DELTA", StringComparison.OrdinalIgnoreCase) >= 0 || delta < -0.0500m)
                return "PROOF_FAIL_EXIT";
            if (!string.IsNullOrWhiteSpace(session.ExactBlocker) && session.ExactBlocker.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROOF_FAIL_COST";
            if (!string.IsNullOrWhiteSpace(session.ExactBlocker) && session.ExactBlocker.IndexOf("DIRECTION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROOF_FAIL_DIRECTION";
            if (!string.IsNullOrWhiteSpace(session.ExactBlocker) && session.ExactBlocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROOF_FAIL_OOS";
            if (!string.IsNullOrWhiteSpace(session.ExactBlocker) && session.ExactBlocker.IndexOf("DECAY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROOF_FAIL_DECAY";
            return "PROOF_FAIL_EXECUTION";
        }


        private static int BuildQtyPrecision(decimal stepSize)
        {
            int precision = 0;
            decimal current = stepSize;
            while (precision < 8 && current != Math.Truncate(current))
            {
                current = current * 10m;
                precision++;
            }
            return precision;
        }


        // -- END ABSOLUTE AUTONOMOUS APEX ENDGAME --

        // -- END ENDGAME EDGE FACTORY --


        private static decimal BuildExpectedMoveBps(CandidateStrongSetupEvaluation e)
        {
            if (e == null)
                return 0m;
            decimal movePct = Math.Max(0m, Math.Max(e.HistoricalAverageMove, Math.Max(e.HistoricalMedianMove, Math.Max(BuildRecentOosExpectancy(e), e.OutOfSampleExpectancy))));
            return Math.Round(movePct * 10000m, 4);
        }

        private static decimal BuildEstimatedCostBps(CandidateStrongSetupEvaluation e)
        {
            if (e == null)
                return 0.0001m;
            decimal costPct = Math.Max(0.0001m, e.BestCostGross > 0m ? e.BestCostGross : (e.ExpectedCostGrossModel > 0m ? e.ExpectedCostGrossModel : e.TotalCost));
            return Math.Round(costPct * 10000m, 4);
        }


        private static string BuildOosPassGapBoardLine(ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string radar = SafeText(session == null ? null : session.MarketRadarBoard, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int events = ParseInt(ExtractDelimitedValue(radar, "event_triggers"), 0);
            int cheapPass = ParseInt(ExtractDelimitedValue(radar, "cheap_filter_passed"), 0);
            int oosBudget = BuildEventOosBudget(session);
            int oosJobs = 0;
            int nearPass = 0;
            int oosPass = 0;
            int sideInstability = 0;
            int dataLimited = 0;
            int trueFail = 0;
            int overfitFail = 0;
            int costDead = 0;
            decimal topGap = 999999m;
            string top = "NONE";
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                if (string.IsNullOrWhiteSpace(body))
                    continue;
                oosJobs++;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "event_oos"), ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                string eventOos = BuildEventOosVerdict(oos);
                string root = FirstNonNone(ExtractDelimitedValue(body, "final"), ExtractDelimitedValue(body, "root"), "UNKNOWN");
                if (IsOosPassForLegal(oos) || string.Equals(eventOos, "EVENT_OOS_PASS", StringComparison.OrdinalIgnoreCase))
                    oosPass++;
                else if (string.Equals(eventOos, "EVENT_OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                {
                    sideInstability++;
                    nearPass++;
                }
                else if (string.Equals(eventOos, "EVENT_OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase))
                    trueFail++;
                else if (string.Equals(eventOos, "EVENT_OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase))
                    overfitFail++;
                else
                {
                    dataLimited++;
                    nearPass++;
                }
                if (root.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0
                    || root.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0
                    || root.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    costDead++;
                decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "mtc_cost_reduce_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                if (gap < topGap)
                {
                    topGap = gap;
                    string key = body;
                    int pipe = key.IndexOf('|');
                    if (pipe >= 0)
                        key = key.Substring(0, pipe);
                    top = key;
                }
            }
            string rootCause;
            if (oosPass > 0)
                rootCause = "OOS_PASS_AVAILABLE";
            else if (events <= 0 && cheapPass <= 0)
                rootCause = "NO_EVENT_TRIGGERS";
            else if (sideInstability > 0 && sideInstability >= dataLimited && sideInstability >= trueFail + overfitFail)
                rootCause = "SIDE_INSTABILITY_DOMINANT";
            else if (dataLimited > 0 && dataLimited >= sideInstability && dataLimited >= trueFail + overfitFail)
                rootCause = "DATA_LIMITED";
            else if (costDead > 0 && costDead >= Math.Max(1, oosJobs / 2))
                rootCause = "COST_DEAD_BEFORE_OOS";
            else if (trueFail + overfitFail > 0)
                rootCause = "ALPHA_WEAK";
            else
                rootCause = "OOS_TOO_STRICT";
            string nextAction = "RUN_EVENT_TIME_OOS";
            if (string.Equals(rootCause, "SIDE_INSTABILITY_DOMINANT", StringComparison.OrdinalIgnoreCase))
                nextAction = "RUN_SIDE_STABILITY_COURT";
            else if (string.Equals(rootCause, "DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                nextAction = "HYDRATE_EVENT_OOS_DATA";
            else if (string.Equals(rootCause, "COST_DEAD_BEFORE_OOS", StringComparison.OrdinalIgnoreCase))
                nextAction = "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            else if (string.Equals(rootCause, "ALPHA_WEAK", StringComparison.OrdinalIgnoreCase))
                nextAction = "ROTATE_TO_NEXT_EVENT_ALPHA";
            else if (string.Equals(rootCause, "OOS_PASS_AVAILABLE", StringComparison.OrdinalIgnoreCase))
                nextAction = "RUN_LOW_COST_LEGAL_DRY_GATE";
            string state = oosPass > 0 ? "OOS_PASS_GAP_READY" : "OOS_PASS_GAP_BLOCKED";
            return "state=" + SafeRuntimeToken(state)
                + "|events=" + events.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|cheap_pass=" + cheapPass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_budget=" + oosBudget.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_jobs_selected=" + Math.Min(oosBudget, Math.Max(oosJobs, Math.Min(events, oosBudget))).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_jobs=" + oosJobs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_pass=" + oosPass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|near_pass=" + nearPass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|side_instability=" + sideInstability.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|data_limited=" + dataLimited.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|true_fail=" + trueFail.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|overfit_fail=" + overfitFail.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top=" + SafeRuntimeToken(CompactTruthToken(top, 48))
                + "|top_gap=" + FormatRuntimeDecimal(topGap >= 999999m ? 0m : topGap, 4)
                + "|root=" + SafeRuntimeToken(rootCause)
                + "|next_action=" + SafeRuntimeToken(nextAction)
                + "|proof=false";
        }

        private static string BuildOosFailDistributionBoardLine(ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int oosJobs = 0;
            int pass = 0;
            int nearPass = 0;
            int trueFail = 0;
            int sideInstability = 0;
            int overfit = 0;
            int dataLimited = 0;
            decimal bestGap = 999999m;
            string topFailRoot = "NONE";
            string topRepair = "NONE";
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                if (string.IsNullOrWhiteSpace(body))
                    continue;
                oosJobs++;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                string eventOos = BuildEventOosVerdict(oos);
                bool legalPass = IsOosPassForLegal(oos) || string.Equals(eventOos, "EVENT_OOS_PASS", StringComparison.OrdinalIgnoreCase);
                if (legalPass)
                {
                    pass++;
                    continue;
                }
                if (string.Equals(eventOos, "EVENT_OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    sideInstability++;
                else if (string.Equals(eventOos, "EVENT_OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase))
                    trueFail++;
                else if (string.Equals(eventOos, "EVENT_OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase))
                    overfit++;
                else
                    dataLimited++;
                decimal score = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "oos_near_pass_score"), "0"), 0m);
                if (score > 0m)
                    nearPass++;
                decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "pass_gap"), "999999"), 999999m);
                if (gap < bestGap)
                {
                    bestGap = gap;
                    topFailRoot = FirstNonNone(ExtractDelimitedValue(body, "final"), ExtractDelimitedValue(body, "root"), oos);
                    topRepair = FirstNonNone(ExtractDelimitedValue(body, "repair_action"), "RUN_EVENT_OOS_REPAIR");
                }
            }
            string topRoot = topFailRoot;
            if (string.Equals(topRoot, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                if (sideInstability >= trueFail && sideInstability >= overfit && sideInstability >= dataLimited && sideInstability > 0)
                    topRoot = "SIDE_INSTABILITY_DOMINANT";
                else if (trueFail > 0)
                    topRoot = "OOS_TRUE_FAIL_DOMINANT";
                else if (overfit > 0)
                    topRoot = "OOS_OVERFIT_DOMINANT";
                else if (dataLimited > 0)
                    topRoot = "OOS_DATA_LIMITED_DOMINANT";
                else if (pass > 0)
                    topRoot = "OOS_PASS_AVAILABLE";
                else
                    topRoot = "NO_OOS_JOBS";
            }
            string nextAction = "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            if (topRoot.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                nextAction = "RUN_SIDE_STABILITY_COURT";
            else if (topRoot.IndexOf("DATA", StringComparison.OrdinalIgnoreCase) >= 0)
                nextAction = "HYDRATE_EVENT_OOS_DATA";
            else if (topRoot.IndexOf("TRUE", StringComparison.OrdinalIgnoreCase) >= 0 || topRoot.IndexOf("OVERFIT", StringComparison.OrdinalIgnoreCase) >= 0)
                nextAction = "COOLDOWN_ROOT_UNTIL_EVENT_SIGNATURE_CHANGES";
            else if (pass > 0)
                nextAction = "RUN_OOS_PASS_DRY_GATE";
            return "state=OOS_FAIL_DISTRIBUTION_READY"
                + "|oos_jobs=" + oosJobs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|pass=" + pass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|near_pass=" + nearPass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|true_fail=" + trueFail.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|side_instability=" + sideInstability.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|overfit=" + overfit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|data_limited=" + dataLimited.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top_fail_root=" + SafeRuntimeToken(topRoot)
                + "|top_gap=" + FormatRuntimeDecimal(bestGap >= 999999m ? 0m : bestGap, 4)
                + "|top_repair=" + SafeRuntimeToken(topRepair)
                + "|next_action=" + SafeRuntimeToken(nextAction)
                + "|proof=false";
        }

        private static string BuildOosPassDryGateBoardLine(ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int count = 0;
            string best = string.Empty;
            decimal bestMtcGap = 999999m;
            decimal bestGap = 999999m;
            decimal bestExpectedNet = decimal.MinValue;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                if (!IsOosPassForLegal(oos))
                    continue;
                count++;
                decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
                decimal mtcGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc_gap"), "999999"), 999999m);
                if (mtcGap >= 999999m)
                    mtcGap = Math.Max(0m, MinFullyLoadedMoveToCostRatio - mtc);
                decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                decimal net = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m);
                if (mtcGap < bestMtcGap
                    || (mtcGap == bestMtcGap && gap < bestGap)
                    || (mtcGap == bestMtcGap && gap == bestGap && net > bestExpectedNet))
                {
                    bestMtcGap = mtcGap;
                    bestGap = gap;
                    bestExpectedNet = net;
                    best = body;
                }
            }
            if (string.IsNullOrWhiteSpace(best))
                return "state=OOS_PASS_DRY_GATE_EMPTY|count=0|top=NONE|root=NO_OOS_PASS|unlock=RUN_EVENT_TIME_OOS_PRIORITY_BATCH|proof=false";
            string topKey = best;
            int pipe = topKey.IndexOf('|');
            if (pipe >= 0)
                topKey = topKey.Substring(0, pipe);
            string card = FirstNonNone(ExtractDelimitedValue(best, "packet_card_projection"), BuildOosPassCardProjection(best));
            string cost = FirstNonNone(ExtractDelimitedValue(best, "packet_cost_hydration"), BuildOosPassCostHydrationState(best));
            string side = FirstNonNone(ExtractDelimitedValue(best, "packet_side_verdict"), BuildSideStabilityCourtVerdict(FirstNonNone(ExtractDelimitedValue(best, "oos"), "UNKNOWN"), FirstNonNone(ExtractDelimitedValue(best, "final"), "UNKNOWN"), FirstNonNone(ExtractDelimitedValue(best, "side"), "UNKNOWN")));
            decimal bestMtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(best, "packet_mtc"), ExtractDelimitedValue(best, "mtc"), "0"), 0m);
            string maker = FirstNonNone(ExtractDelimitedValue(best, "packet_maker_precheck"), ExtractDelimitedValue(best, "maker"), "UNKNOWN");
            string source = FirstNonNone(ExtractDelimitedValue(best, "packet_expected_move_source"), ExtractDelimitedValue(best, "expected_move_source"), "EXPECTED_MOVE_SOURCE_MISSING_BLOCK");
            string sourceVerdict = FirstNonNone(ExtractDelimitedValue(best, "packet_expected_move_source_verdict"), ExtractDelimitedValue(best, "source_verdict"), "EXPECTED_MOVE_SOURCE_MISSING_BLOCK");
            decimal selectedMove = ParseDecimal(FirstNonNone(ExtractDelimitedValue(best, "packet_selected_expected_move_bps"), ExtractDelimitedValue(best, "selected_expected_move_bps"), ExtractDelimitedValue(best, "move_bps"), "0"), 0m);
            string ttl = FirstNonNone(ExtractDelimitedValue(best, "packet_ttl_state"), bestMtc >= 2.7000m && bestGap <= EventCostGapHotBps ? "DRY_GATE_RECHECK_5S" : (bestMtc < 2.0000m ? "COOLDOWN_MTC_LT_2" : "DRY_GATE_RECHECK_15_TO_60S"));
            string root = FirstNonNone(ExtractDelimitedValue(best, "packet_root"), BuildOosPassDryGateRoot(card, cost, side, maker, bestMtc, bestGap));
            string unlock = FirstNonNone(ExtractDelimitedValue(best, "packet_unlock"), BuildOosPassDryGateUnlock(root));
            string lane = bestMtc < 2.0000m
                ? "OOS_PASS_ECON_DEAD"
                : (bestMtc >= 2.7000m && bestGap <= EventCostGapHotBps ? "OOS_PASS_READY_FOR_DRY_GATE" : "OOS_PASS_WARM_DRY_GATE");
            return "state=OOS_PASS_DRY_GATE_READY"
                + "|count=" + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top=" + SafeRuntimeToken(CompactTruthToken(topKey, 48))
                + "|lane=" + SafeRuntimeToken(lane)
                + "|MTC=" + FormatRuntimeDecimal(bestMtc, 4)
                + "|mtc_gap_to_3=" + FormatRuntimeDecimal(bestMtcGap >= 999999m ? 0m : bestMtcGap, 4)
                + "|cost_gap_bps=" + FormatRuntimeDecimal(bestGap >= 999999m ? 0m : bestGap, 4)
                + "|selected_expected_move_bps=" + FormatRuntimeDecimal(selectedMove, 4)
                + "|expected_move_source=" + SafeRuntimeToken(source)
                + "|source_verdict=" + SafeRuntimeToken(sourceVerdict)
                + "|card=" + SafeRuntimeToken(card)
                + "|cost=" + SafeRuntimeToken(cost)
                + "|side=" + SafeRuntimeToken(side)
                + "|maker=" + SafeRuntimeToken(maker)
                + "|entry_feasibility=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(best, "packet_entry_feasibility"), "UNKNOWN"))
                + "|exit_feasibility=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(best, "packet_exit_feasibility"), "UNKNOWN"))
                + "|ttl=" + SafeRuntimeToken(ttl)
                + "|root=" + SafeRuntimeToken(root)
                + "|unlock=" + SafeRuntimeToken(unlock)
                + "|submit_unlock=false"
                + "|proof=false";
        }

        private static string BuildOosPassCardHydrationBoardLine(ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int passCount = 0;
            int projectedComplete = 0;
            int missingCost = 0;
            int missingCard = 0;
            int priceBlocked = 0;
            int weakExpectedMove = 0;
            string topMissing = "NONE";
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                if (!IsOosPassForLegal(oos))
                    continue;
                passCount++;
                string card = FirstNonNone(ExtractDelimitedValue(body, "packet_card_projection"), BuildOosPassCardProjection(body));
                string cost = FirstNonNone(ExtractDelimitedValue(body, "packet_cost_hydration"), BuildOosPassCostHydrationState(body));
                string sourceVerdict = FirstNonNone(ExtractDelimitedValue(body, "packet_expected_move_source_verdict"), ExtractDelimitedValue(body, "source_verdict"), "OK");
                if (!string.Equals(sourceVerdict, "OK", StringComparison.OrdinalIgnoreCase))
                {
                    weakExpectedMove++;
                    if (string.Equals(topMissing, "NONE", StringComparison.OrdinalIgnoreCase))
                        topMissing = sourceVerdict;
                }
                if (string.Equals(card, "CARD_PROJECTED_COMPLETE", StringComparison.OrdinalIgnoreCase))
                    projectedComplete++;
                else if (card.IndexOf("PRICE_", StringComparison.OrdinalIgnoreCase) >= 0
                    || card.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    priceBlocked++;
                    if (string.Equals(topMissing, "NONE", StringComparison.OrdinalIgnoreCase))
                        topMissing = card;
                }
                else
                {
                    missingCard++;
                    if (string.Equals(topMissing, "NONE", StringComparison.OrdinalIgnoreCase))
                        topMissing = card;
                }
                if (cost.IndexOf("COST_SOURCE_MISSING_BLOCK", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    missingCost++;
                    if (string.Equals(topMissing, "NONE", StringComparison.OrdinalIgnoreCase))
                        topMissing = cost;
                }
            }
            string state = passCount > 0 ? "OOS_PASS_CARD_HYDRATION_READY" : "OOS_PASS_CARD_HYDRATION_EMPTY";
            string next = weakExpectedMove > 0 ? "HYDRATE_EXPECTED_MOVE_DISTRIBUTION" : (missingCost > 0 ? "HYDRATE_CANONICAL_COST_COMPONENTS" : (priceBlocked > 0 ? "HYDRATE_PRICE_REFERENCE" : (missingCard > 0 ? "BUILD_COMPLETE_DECISION_CARD_PROJECTION" : "RUN_OOS_PASS_DRY_GATE")));
            return "state=" + state
                + "|oos_pass=" + passCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|projected_complete=" + projectedComplete.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|missing_card=" + missingCard.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|price_blocked=" + priceBlocked.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|missing_cost=" + missingCost.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|weak_expected_move=" + weakExpectedMove.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top_missing=" + SafeRuntimeToken(topMissing)
                + "|next_action=" + SafeRuntimeToken(next)
                + "|fresh_submit_card_required=true"
                + "|live_unlock=false"
                + "|proof=false";
        }


        private static string BuildOosPassCardProjection(string row)
        {
            string safe = SafeText(row, string.Empty);
            string key = safe;
            int pipe = key.IndexOf('|');
            if (pipe >= 0)
                key = key.Substring(0, pipe);
            string symbol;
            string side;
            string horizon;
            SplitRejectKey(key, out symbol, out side, out horizon);
            var missing = new List<string>();
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                missing.Add("symbol");
            if (string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                missing.Add("side");
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                missing.Add("horizon");
            bool rowPriceReady = FirstNonNone(ExtractDelimitedValue(safe, "price"), ExtractDelimitedValue(safe, "price_status"), "UNKNOWN").IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0
                && FirstNonNone(ExtractDelimitedValue(safe, "price_scale_verdict"), "PRICE_SCALE_PENDING_PRICE_DATA").IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0
                && ParseDecimal(FirstNonNone(ExtractDelimitedValue(safe, "bid"), "0"), 0m) > 0m
                && ParseDecimal(FirstNonNone(ExtractDelimitedValue(safe, "ask"), "0"), 0m) > 0m;
            if (!rowPriceReady)
            {
                string priceStatus = FirstNonNone(ExtractDelimitedValue(safe, "price"), ExtractDelimitedValue(safe, "price_status"), "PRICE_REFERENCE_UNAVAILABLE");
                if (priceStatus.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0
                    || priceStatus.IndexOf("REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                    || priceStatus.IndexOf("SUSPECT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return priceStatus;
                return "PRICE_REFERENCE_UNAVAILABLE";
            }
            decimal entryPrice = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safe, "entry_price"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safe, "entry_reference_price"), 0m),
                    ParseDecimal(ExtractDelimitedValue(safe, "maker_reference_price"), 0m)));
            if (entryPrice <= 0m)
                missing.Add("entry_price");
            decimal size = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(safe, "size_usdt"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safe, "notional_usdt"), 0m),
                    ParseDecimal(ExtractDelimitedValue(safe, "notional"), 0m)));
            decimal qty = ParseDecimal(FirstNonNone(ExtractDelimitedValue(safe, "qty"), "0"), 0m);
            if (size <= 0m && qty <= 0m)
                missing.Add("qty_or_size");
            if (ParseDecimal(FirstNonNone(ExtractDelimitedValue(safe, "leverage"), "0"), 0m) <= 0m)
                missing.Add("leverage");
            if (FirstNonNone(ExtractDelimitedValue(safe, "route"), "NONE").IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) < 0)
                missing.Add("route");
            if (FirstNonNone(ExtractDelimitedValue(safe, "ttl_state"), ExtractDelimitedValue(safe, "ttl"), "NONE").IndexOf("RECHECK", StringComparison.OrdinalIgnoreCase) < 0)
                missing.Add("TTL");
            if (FirstNonNone(ExtractDelimitedValue(safe, "maker"), "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                missing.Add("maker_precheck");
            if (missing.Count == 0)
                return "CARD_PROJECTED_COMPLETE";
            return "CARD_SOURCE_MISSING_BLOCK:" + SafeRuntimeToken(string.Join(",", missing.ToArray()));
        }

        private static string BuildOosPassCostHydrationState(string row)
        {
            string safe = SafeText(row, string.Empty);
            string packetCost = ExtractDelimitedValue(safe, "packet_cost_hydration");
            if (!string.Equals(packetCost, "NONE", StringComparison.OrdinalIgnoreCase))
                return packetCost;
            bool componentMatch = string.Equals(FirstNonNone(ExtractDelimitedValue(safe, "component_match"), "false"), "true", StringComparison.OrdinalIgnoreCase);
            string dominant = FirstNonNone(ExtractDelimitedValue(safe, "dominant"), "UNKNOWN");
            decimal totalCost = ParseDecimal(FirstNonNone(ExtractDelimitedValue(safe, "packet_total_cost_bps"), ExtractDelimitedValue(safe, "total_cost_bps"), "0"), 0m);
            decimal fee = ParseDecimal(FirstNonNone(ExtractDelimitedValue(safe, "fee_bps"), "0"), 0m);
            decimal spread = ParseDecimal(FirstNonNone(ExtractDelimitedValue(safe, "spread_bps"), "0"), 0m);
            decimal exit = ParseDecimal(FirstNonNone(ExtractDelimitedValue(safe, "exit_cost_bps"), "0"), 0m);
            string unit = FirstNonNone(ExtractDelimitedValue(safe, "unit_verdict"), "OK");
            if (!string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase))
                return "COST_SOURCE_MISSING_BLOCK:UNIT_" + SafeRuntimeToken(unit);
            if (!componentMatch)
                return "COST_SOURCE_MISSING_BLOCK:COMPONENT_RECONCILIATION";
            if (totalCost <= 0m)
                return "COST_SOURCE_MISSING_BLOCK:total_cost_bps";
            if (string.Equals(dominant, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dominant, "NONE", StringComparison.OrdinalIgnoreCase))
                return "COST_SOURCE_MISSING_BLOCK:dominant_component";
            if (fee <= 0m && spread <= 0m)
                return "COST_SOURCE_MISSING_BLOCK:fee_or_spread_bps";
            if (exit <= 0m)
                return "COST_SOURCE_MISSING_BLOCK:exit_cost_bps";
            return "COST_HYDRATED";
        }

        private static string BuildOosPassDryGateRoot(DryGatePacket packet)
        {
            if (packet == null)
                return "DRY_GATE_PACKET_MISSING";
            if (packet.PriceStatus.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0
                || packet.BookSource.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "BOOK_TICKER_MISSING_FOR_SYMBOL";
            if (packet.PriceStatus.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0)
                return FirstNonNone(packet.PriceStatus, "PRICE_REFERENCE_UNAVAILABLE");
            if (packet.PriceScaleVerdict.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0)
                return "PRICE_SCALE_BLOCK";
            if (packet.Cost != null && !string.Equals(FirstNonNone(packet.Cost.UnitConsistencyVerdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase))
                return "COST_SOURCE_MISSING_BLOCK:UNIT_" + SafeRuntimeToken(packet.Cost.UnitConsistencyVerdict);
            if (!string.Equals(packet.SourceVerdict, "OK", StringComparison.OrdinalIgnoreCase))
                return FirstNonNone(packet.SourceVerdict, "EXPECTED_MOVE_SOURCE_MISSING_BLOCK");
            if (packet.CostHydrationState.IndexOf("MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return packet.CostHydrationState;
            if (packet.CardProjection.IndexOf("MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return packet.CardProjection;
            if (packet.SideVerdict.IndexOf("SIDE_STABLE_PASS", StringComparison.OrdinalIgnoreCase) < 0
                && packet.SideVerdict.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return packet.SideVerdict;
            if (packet.NoTradeVerdict.IndexOf("NO_TRADE_DOMINATES", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NO_TRADE_CAPITAL_PROTECTION";
            if (packet.MakerPrecheck.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return "FAST_MAKER_PRECHECK_NOT_PASSED";
            if (packet.EntryFeasibility.IndexOf("FEASIBLE", StringComparison.OrdinalIgnoreCase) < 0)
                return packet.EntryFeasibility;
            if (packet.ExitFeasibility.IndexOf("FEASIBLE", StringComparison.OrdinalIgnoreCase) < 0)
                return packet.ExitFeasibility;
            if (packet.Mtc < MinFullyLoadedMoveToCostRatio)
            {
                if (packet.Mtc < (MinFullyLoadedMoveToCostRatio - 1.0000m))
                    return "MTC_LT_2_COOLDOWN";
                return "WAIT_COST_COMPRESSION_OR_BIGGER_MOVE";
            }
            if (packet.CostGapBps > 0m)
                return "WAIT_COST_COMPRESSION_OR_BIGGER_MOVE";
            return "READY_FOR_FULL_LEGAL_DRY_PROOF";
        }

        private static string BuildOosPassDryGateRoot(string card, string cost, string side, string maker, decimal mtc, decimal costGapBps)
        {
            if (card.IndexOf("PRICE_", StringComparison.OrdinalIgnoreCase) >= 0
                || card.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return card;
            if (card.IndexOf("MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return card;
            if (cost.IndexOf("MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return cost;
            if (side.IndexOf("SIDE_STABLE_PASS", StringComparison.OrdinalIgnoreCase) < 0
                && side.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return side;
            if (maker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return "FAST_MAKER_PRECHECK_NOT_PASSED";
            if (mtc < MinFullyLoadedMoveToCostRatio)
            {
                if (mtc < (MinFullyLoadedMoveToCostRatio - 1.0000m))
                    return "MTC_LT_2_COOLDOWN";
                return "WAIT_COST_COMPRESSION_OR_BIGGER_MOVE";
            }
            if (costGapBps > 0m)
                return "WAIT_COST_COMPRESSION_OR_BIGGER_MOVE";
            return "READY_FOR_FULL_LEGAL_DRY_PROOF";
        }

        private static string BuildOosPassDryGateUnlock(string root)
        {
            string safe = FirstNonNone(root, "UNKNOWN");
            if (safe.IndexOf("EXPECTED_MOVE_SOURCE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "HYDRATE_EXPECTED_MOVE_DISTRIBUTION";
            if (safe.IndexOf("PRICE_REFERENCE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("PRICE_SCALE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "HYDRATE_PRICE_REFERENCE";
            if (safe.IndexOf("CARD_SOURCE_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "BUILD_COMPLETE_DECISION_CARD_PROJECTION";
            if (safe.IndexOf("COST_SOURCE_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "HYDRATE_CANONICAL_COST_COMPONENTS";
            if (safe.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_SIDE_STABILITY_COURT";
            if (safe.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            if (safe.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_FULL_LEGAL_DRY_PROOF";
            return "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT";
        }


        private static string BuildOosPassMtcProximityBoardLine(ExecutionSessionState session, UnifiedExchangeClient testnetClient = null)
        {
            CanonicalExecutionCandidate canonical = ResolveCanonicalExecutionCandidateRuntime.ResolveCanonicalExecutionCandidate(session, testnetClient);
            if (canonical != null && canonical.HasCandidate)
            {
                string blocker = ResolvePublishedCanonicalBlocker(session, canonical);
                string blockerDetail = ResolvePublishedCanonicalBlockerDetail(session, canonical);
                string nextAction = ResolvePublishedCanonicalNextAction(session, canonical);
                string promotionOosAction = BuildCanonicalPromotionDetailValue(canonical, "oos_action");
                string promotionDemotionOrRescue = BuildCanonicalPromotionDetailValue(canonical, "demotion_or_rescue");
                decimal mtcGap = Math.Round(Math.Max(0m, MinFullyLoadedMoveToCostRatio - canonical.MoveToCostRatio), 4);
                string canonicalState = IsOosPassForLegal(canonical.Oos) ? "OOS_PASS_MTC_PROXIMITY_READY" : "NO_OOS_PASS_REPAIR_TARGET_READY";
                return "state=" + canonicalState
                    + "|top=" + SafeRuntimeToken(CompactTruthToken(canonical.Key, 48))
                    + "|mode=" + SafeRuntimeToken(canonical.Mode)
                    + "|edge_factory_rank=" + canonical.EdgeFactoryRank.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|edge_factory_candidates=" + canonical.EdgeFactoryCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|edge_factory_rows=" + SafeRuntimeToken(CompactTruthToken(FirstNonNone(canonical.EdgeFactoryRows, "NONE"), 480))
                    + "|legal_candidate_race=" + SafeRuntimeToken(FirstNonNone(canonical.LegalCandidateRace, "UNKNOWN"))
                    + "|topn_horizon_count=" + canonical.TopNHorizonCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|selected_legal_horizon=" + SafeRuntimeToken(FirstNonNone(canonical.SelectedLegalHorizon, "NONE"))
                    + "|mtc=" + FormatRuntimeDecimal(canonical.MoveToCostRatio, 4)
                    + "|mtc_gap_to_3=" + FormatRuntimeDecimal(mtcGap, 4)
                    + "|cost_gap_bps=" + FormatRuntimeDecimal(canonical.CostGapBps, 4)
                    + "|net_bps=" + FormatRuntimeDecimal(canonical.ExpectedNetBps, 4)
                    + "|score=" + FormatRuntimeDecimal(canonical.LegalProfitScore, 4)
                    + "|repair_score=" + FormatRuntimeDecimal(canonical.RepairScore, 4)
                    + "|unit_verdict=" + SafeRuntimeToken(canonical.UnitVerdict)
                    + "|computed_unit_verdict=" + SafeRuntimeToken(canonical.ComputedUnitVerdict)
                    + "|computed_cost_ready=" + canonical.ComputedCostObjectReady.ToString().ToLowerInvariant()
                    + "|computed_size_usdt=" + FormatRuntimeDecimal(canonical.ComputedSizeUsdt, 4)
                    + "|computed_qty=" + FormatRuntimeDecimal(canonical.ComputedQty, 8)
                    + "|filter_status=" + SafeRuntimeToken(BuildCanonicalFilterStatus(canonical))
                    + "|filter_source=" + SafeRuntimeToken(canonical.SizingEvidenceSource)
                    + "|book_status=" + SafeRuntimeToken(BuildCanonicalBookStatus(canonical))
                    + "|book_source=" + SafeRuntimeToken(canonical.BookEvidenceSource)
                    + "|hot_oos=" + canonical.HotOosEligible.ToString().ToLowerInvariant()
                    + "|hot_oos_verdict=" + SafeRuntimeToken(FirstNonNone(canonical.HotOosVerdict, "NONE"))
                    + "|cycle_demoted=" + canonical.CycleDemoted.ToString().ToLowerInvariant()
                    + "|cycle_demotion_reason=" + SafeRuntimeToken(FirstNonNone(canonical.CycleDemotionReason, "NONE"))
                    + "|rotation_target=" + SafeRuntimeToken(FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                    + "|oos_rotation_rank=" + canonical.OosRotationRank.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|horizon_oos_stability=" + FormatRuntimeDecimal(canonical.HorizonOosStability, 4)
                    + "|signal_decay_penalty=" + FormatRuntimeDecimal(canonical.SignalDecayPenalty, 4)
                    + "|floor_gap_driver=" + SafeRuntimeToken(FirstNonNone(canonical.FloorGapDriver, "UNKNOWN"))
                    + "|fastest_clean_proof_path=" + SafeRuntimeToken(FirstNonNone(canonical.FastestCleanProofPath, "WAIT_FOR_CLEAN_TESTNET_PROOF"))
                    + "|policy=" + SafeRuntimeToken(canonical.PolicyVerdict)
                    + "|policy_allowed_candidates=" + canonical.PolicyAllowedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|policy_blocked_candidates=" + canonical.PolicyBlockedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|policy_demotion_applied=" + canonical.PolicyDemotionApplied.ToString().ToLowerInvariant()
                    + "|policy_rotation_target=" + SafeRuntimeToken(FirstNonNone(canonical.PolicyRotationTarget, "NONE"))
                    + "|global_opportunity_candidates=" + canonical.GlobalOpportunityCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legal_executable_candidates=" + canonical.LegalExecutableCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|opportunity_rotation_decision=" + SafeRuntimeToken(FirstNonNone(canonical.OpportunityRotationDecision, "NONE"))
                    + "|next_opportunity_target=" + SafeRuntimeToken(FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                    + "|best_opportunity_blocker=" + SafeRuntimeToken(FirstNonNone(canonical.BestOpportunityBlocker, "NONE"))
                    + "|best_opportunity_mtc=" + FormatRuntimeDecimal(canonical.BestOpportunityMtc, 4)
                    + "|best_top2_mtc=" + FormatRuntimeDecimal(canonical.BestTop2Mtc, 4)
                    + "|edge_factory_rank=" + canonical.EdgeFactoryRank.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|edge_factory_candidates=" + canonical.EdgeFactoryCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legal_candidate_race=" + SafeRuntimeToken(FirstNonNone(canonical.LegalCandidateRace, "UNKNOWN"))
                    + "|topn_horizon_count=" + canonical.TopNHorizonCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|selected_legal_horizon=" + SafeRuntimeToken(FirstNonNone(canonical.SelectedLegalHorizon, "NONE"))
                    + "|blocker=" + SafeRuntimeToken(blocker)
                    + "|lane=" + SafeRuntimeToken(BuildSpeedLaneNameFromGap("EXECUTABLE_SEARCH", canonical.Oos, canonical.UnitVerdict, canonical.MakerVerdict, canonical.PriceVerdict, canonical.CostGapBps, canonical.MoveToCostRatio))
                    + "|root=" + SafeRuntimeToken(blockerDetail)
                    + "|repair_root=" + SafeRuntimeToken(canonical.RepairRoot)
                    + "|side_court_verdict=" + SafeRuntimeToken(canonical.SideCourtVerdict)
                    + "|promotion_oos_action=" + SafeRuntimeToken(promotionOosAction)
                    + "|promotion_demotion_or_rescue=" + SafeRuntimeToken(promotionDemotionOrRescue)
                    + "|unlock=" + SafeRuntimeToken(nextAction)
                    + "|proof=false";
            }
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var candidates = new List<MtcProximityCandidate>();
            bool sawOosPass = false;
            bool sawUnitOrPriceBlock = false;
            bool sawNoTrade = false;
            bool sawHealthBlock = false;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                bool pass = IsOosPassForLegal(oos);
                if (!pass)
                    continue;
                sawOosPass = true;
                string unit = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), "UNKNOWN");
                string price = FirstNonNone(ExtractDelimitedValue(body, "price"), "UNKNOWN");
                if (!string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase) || price.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    sawUnitOrPriceBlock = true;
                    continue;
                }
                string root = FirstNonNone(ExtractDelimitedValue(body, "packet_root"), ExtractDelimitedValue(body, "final"), ExtractDelimitedValue(body, "root"), "UNKNOWN");
                if (root.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                    sawNoTrade = true;
                string health = FirstNonNone(ExtractDelimitedValue(body, "health"), "UNKNOWN");
                if (health.IndexOf("KILL", StringComparison.OrdinalIgnoreCase) >= 0
                    || health.IndexOf("SUPPRESS", StringComparison.OrdinalIgnoreCase) >= 0
                    || health.IndexOf("SHADOW_ONLY", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    sawHealthBlock = true;
                    continue;
                }
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
                decimal mtcGap = Math.Round(Math.Max(0m, MinFullyLoadedMoveToCostRatio - mtc), 4);
                decimal costGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                decimal expectedNet = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m);
                decimal makerFill = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_maker_fill_probability"), ExtractDelimitedValue(body, "maker_fill_probability"), ExtractDelimitedValue(body, "fill_prob"), "0"), 0m);
                decimal triggerStrength = Math.Abs(ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "move_bps"), "0"), 0m));
                string maker = FirstNonNone(ExtractDelimitedValue(body, "packet_maker_precheck"), ExtractDelimitedValue(body, "maker"), "UNKNOWN");
                string sourceLane = FirstNonNone(ExtractDelimitedValue(body, "speed_lane"), ExtractDelimitedValue(body, "lane"), "UNKNOWN");
                string lane = BuildSpeedLaneNameFromGap(sourceLane, oos, unit, maker, price, costGap, mtc);
                candidates.Add(new MtcProximityCandidate
                {
                    Key = key,
                    Lane = lane,
                    Root = root,
                    Unlock = FirstNonNone(ExtractDelimitedValue(body, "packet_unlock"), ExtractDelimitedValue(body, "unlock"), ExtractDelimitedValue(body, "cost_action"), "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT"),
                    Mtc = mtc,
                    MtcGap = mtcGap,
                    CostGapBps = costGap,
                    ExpectedNetBps = expectedNet,
                    MakerFillProbability = makerFill,
                    TriggerStrength = triggerStrength
                });
            }
            if (candidates.Count <= 0)
            {
                string reason = !sawOosPass
                    ? "NO_OOS_PASS"
                    : (sawUnitOrPriceBlock ? "PRICE_OR_UNIT_BLOCK" : (sawHealthBlock ? "HEALTH_BLOCK" : (sawNoTrade ? "ALL_NO_TRADE" : "ALL_COST_DEAD")));
                return "state=EMPTY|reason=" + SafeRuntimeToken(reason) + "|top=NONE|proof=false";
            }
            candidates.Sort(delegate(MtcProximityCandidate left, MtcProximityCandidate right)
            {
                int comparison = left.MtcGap.CompareTo(right.MtcGap);
                if (comparison != 0)
                    return comparison;
                comparison = left.CostGapBps.CompareTo(right.CostGapBps);
                if (comparison != 0)
                    return comparison;
                comparison = right.ExpectedNetBps.CompareTo(left.ExpectedNetBps);
                if (comparison != 0)
                    return comparison;
                comparison = right.MakerFillProbability.CompareTo(left.MakerFillProbability);
                if (comparison != 0)
                    return comparison;
                comparison = right.TriggerStrength.CompareTo(left.TriggerStrength);
                if (comparison != 0)
                    return comparison;
                return string.Compare(left.Key, right.Key, StringComparison.OrdinalIgnoreCase);
            });
            MtcProximityCandidate best = candidates[0];
            return "state=OOS_PASS_MTC_PROXIMITY_READY"
                + "|top=" + SafeRuntimeToken(CompactTruthToken(best.Key, 48))
                + "|mtc=" + FormatRuntimeDecimal(best.Mtc, 4)
                + "|mtc_gap_to_3=" + FormatRuntimeDecimal(best.MtcGap, 4)
                + "|cost_gap_bps=" + FormatRuntimeDecimal(best.CostGapBps, 4)
                + "|net_bps=" + FormatRuntimeDecimal(best.ExpectedNetBps, 4)
                + "|lane=" + SafeRuntimeToken(best.Lane)
                + "|root=" + SafeRuntimeToken(best.Root)
                + "|unlock=" + SafeRuntimeToken(best.Unlock)
                + "|proof=false";
        }

        private static bool TryFindBestOosPassUnitPriceRow(ExecutionSessionState session, out string bestRow, out string bestKey)
        {
            bestRow = string.Empty;
            bestKey = "NONE";
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            decimal bestMtcGap = 999999m;
            decimal bestCostGap = 999999m;
            decimal bestNet = -999999m;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                if (!IsOosPassForLegal(oos))
                    continue;
                string unit = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), "UNKNOWN");
                string price = FirstNonNone(ExtractDelimitedValue(body, "packet_price_status"), ExtractDelimitedValue(body, "price"), "UNKNOWN");
                if (!string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase) || price.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
                decimal mtcGap = Math.Round(Math.Max(0m, MinFullyLoadedMoveToCostRatio - mtc), 4);
                decimal costGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                decimal net = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m);
                bool better = mtcGap < bestMtcGap;
                if (!better && mtcGap == bestMtcGap)
                    better = costGap < bestCostGap;
                if (!better && mtcGap == bestMtcGap && costGap == bestCostGap)
                    better = net > bestNet;
                if (!better)
                    continue;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                bestMtcGap = mtcGap;
                bestCostGap = costGap;
                bestNet = net;
                bestRow = body;
                bestKey = key;
            }
            return !string.IsNullOrWhiteSpace(bestRow);
        }

        private static string BuildEventStrengthQueueBoardLine(ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int triggers = ParseInt(ExtractDelimitedValue(session == null ? null : session.MarketRadarBoard, "event_triggers"), 0);
            int stableSkipped = ParseInt(ExtractDelimitedValue(session == null ? null : session.MarketRadarBoard, "stable_skipped"), 0);
            int microShadow = ParseInt(ExtractDelimitedValue(session == null ? null : session.MarketRadarBoard, "micro_shadow"), 0);
            int eligible = 0;
            string top = "NONE";
            string reason = "NO_EVENT_TRIGGER";
            decimal bestStrength = decimal.MinValue;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                if (string.IsNullOrWhiteSpace(body))
                    continue;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                string symbol;
                string side;
                string horizon;
                SplitRejectKey(key, out symbol, out side, out horizon);
                if (IsStableStableUsdtPair(symbol))
                    continue;
                decimal strength = BuildCandidateEventStrength(body);
                if (strength <= 0m)
                    continue;
                eligible++;
                if (strength > bestStrength)
                {
                    bestStrength = strength;
                    top = key;
                    string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                    decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                    reason = IsOosPassForLegal(oos) && gap <= EventCostGapWarmBps ? "OOS_PASS_COST_NEAR" : (IsOosPassForLegal(oos) ? "OOS_PASS_COST_WATCH" : "EVENT_TIME_OOS_RECHECK");
                }
            }
            int budget = BuildEventOosBudget(session);
            string state = eligible > 0 ? "EVENT_STRENGTH_QUEUE_READY" : "EVENT_STRENGTH_QUEUE_EMPTY";
            return "state=" + SafeRuntimeToken(state)
                + "|triggers=" + triggers.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|eligible=" + eligible.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top=" + SafeRuntimeToken(CompactTruthToken(top, 64))
                + "|strength=" + FormatRuntimeDecimal(bestStrength == decimal.MinValue ? 0m : bestStrength, 4)
                + "|reason=" + SafeRuntimeToken(reason)
                + "|stable_skipped=" + stableSkipped.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|micro_shadow=" + microShadow.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_budget=" + budget.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|budget_bounds=" + EventOosBudgetMin.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_TO_" + EventOosBudgetMax.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|next_action=" + (budget > 0 ? "RUN_EVENT_TIME_OOS_PRIORITY_BATCH" : "WAIT_EVENT_TRIGGER");
        }

        private static string BuildBlockerBackoffBoardLine(ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (rows.Length <= 0)
                return "state=BACKOFF_EMPTY|candidate=NONE|repeat=0|lane=COLD|recheck_sec=60|rule=NO_RANKED_REJECTS";
            string row = SafeText(rows[0], string.Empty);
            int eq = row.IndexOf('=');
            string body = eq >= 0 ? row.Substring(eq + 1) : row;
            string key = body;
            int pipe = key.IndexOf('|');
            if (pipe >= 0)
                key = key.Substring(0, pipe);
            string root = FirstNonNone(ExtractDelimitedValue(body, "final"), ExtractDelimitedValue(body, "root"), "UNKNOWN");
            string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
            string unit = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), "UNKNOWN");
            string health = FirstNonNone(ExtractDelimitedValue(body, "health"), "UNKNOWN");
            decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
            decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "mtc"), "0"), 0m);
            decimal roundedGap = Math.Round(gap, 1);
            string signature = key + "|" + root + "|" + roundedGap.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "|" + oos + "|" + unit + "|" + health;
            bool oosPass = IsOosPassForLegal(oos);
            int repeat = 1;
            string lane = "HOT";
            int recheck = 5;
            string resetReason = "NEW_SIGNATURE";
            lock (BlockerBackoffSync)
            {
                BlockerBackoffEntry entry;
                if (!BlockerBackoffCache.TryGetValue(key, out entry) || entry == null)
                {
                    entry = new BlockerBackoffEntry();
                    BlockerBackoffCache[key] = entry;
                }
                bool improved = entry.LastCostGapBps > 0m && gap > 0m && entry.LastCostGapBps - gap >= EventCostGapImproveBps;
                bool mtcImproved = entry.LastMtc > 0m && mtc > 0m && mtc - entry.LastMtc >= 0.1500m;
                if (string.Equals(entry.Signature, signature, StringComparison.OrdinalIgnoreCase) && !improved && !mtcImproved)
                {
                    entry.RepeatCount++;
                    resetReason = "UNCHANGED_BLOCKER_SIGNATURE";
                }
                else
                {
                    entry.Signature = signature;
                    entry.RepeatCount = 1;
                    resetReason = improved
                        ? "COST_GAP_IMPROVED_0_25_BPS"
                        : (mtcImproved ? "MTC_IMPROVED_0_15" : "SIGNATURE_CHANGED");
                }
                entry.LastCostGapBps = gap;
                entry.LastMtc = mtc;
                entry.LastSeenUtc = DateTime.UtcNow;
                repeat = entry.RepeatCount;
            }
            if (!oosPass)
            {
                if (string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    || root.IndexOf("OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    lane = "SIDE_STABILITY_COURT";
                    recheck = 15;
                }
                else
                {
                    lane = "SHADOW_REVIEW";
                    recheck = 300;
                }
            }
            else if (repeat >= 30)
            {
                lane = "SHADOW_REVIEW";
                recheck = 300;
            }
            else if (mtc > 0m && mtc < 2.0000m)
            {
                lane = "COLD";
                recheck = 60;
            }
            else if (repeat >= 10)
            {
                lane = "COLD";
                recheck = 60;
            }
            else if (repeat >= 3)
            {
                lane = "WARM";
                recheck = 15;
            }
            return "state=BACKOFF_READY"
                + "|candidate=" + SafeRuntimeToken(CompactTruthToken(key, 48))
                + "|signature=" + SafeRuntimeToken(CompactTruthToken(signature, 72))
                + "|repeat=" + repeat.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|lane=" + SafeRuntimeToken(lane)
                + "|recheck_sec=" + recheck.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|mtc=" + FormatRuntimeDecimal(mtc, 4)
                + "|reset_reason=" + SafeRuntimeToken(resetReason)
                + "|hot_return=OOS_CHANGED_OR_COST_GAP_IMPROVED_0_25_BPS_OR_MTC_IMPROVED_0_15_OR_SPREAD_COMPRESSED_OR_PRICE_IMPULSE_OR_FALSE_NEGATIVE"
                + "|demote_3=WARM_15S|demote_10=COLD_60S|demote_30=SHADOW_REVIEW_5M";
        }

        private static string BuildAdaptiveHorizonBoardLine(ExecutionSessionState session, UnifiedExchangeClient testnetClient = null)
        {
            CanonicalExecutionCandidate canonical = ResolveCanonicalExecutionCandidateRuntime.ResolveCanonicalExecutionCandidate(session, testnetClient);
            if (canonical != null && canonical.HasCandidate)
            {
                string publishedAction = ResolvePublishedCanonicalNextAction(session, canonical);
                string publishedBlocker = ResolvePublishedCanonicalBlocker(session, canonical);
                string promotionBlocker = FirstNonNone(canonical.PromotionBlocker, "NONE");
                if (!string.Equals(promotionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    publishedBlocker = promotionBlocker;
                publishedAction = BuildCanonicalAuthoritativeNextAction(publishedBlocker, publishedAction, canonical.Horizon);
                string top2Horizon = FirstNonNone(canonical.Top2Horizon, BuildCanonicalTop2Horizon(session, canonical));
                decimal minutes = BuildHorizonMinutes(canonical.Horizon);
                decimal targetMove = canonical.RequiredMoveBps > 0m ? canonical.RequiredMoveBps : Math.Round(Math.Max(0m, canonical.TargetCostBps * MinFullyLoadedMoveToCostRatio), 4);
                decimal volSpeed = minutes > 0m && canonical.ExpectedMoveBps > 0m ? Math.Round(canonical.ExpectedMoveBps / minutes, 4) : 0m;
                decimal timeToTarget = volSpeed > 0m ? Math.Round(targetMove / volSpeed, 2) : 0m;
                string canonicalSkipReason = IsShortCostHorizon(canonical.Horizon) && canonical.MoveToCostRatio < MinFullyLoadedMoveToCostRatio
                    ? "SHORT_HORIZON_COST_DEAD_UNTIL_IMPULSE_OR_SPREAD_COMPRESSION"
                    : "NONE";
                return "state=ADAPTIVE_HORIZON_READY"
                    + "|best=" + SafeRuntimeToken(CompactTruthToken(canonical.Key, 64))
                    + "|selected_horizon=" + SafeRuntimeToken(canonical.Horizon)
                    + "|neighbor_horizon=" + SafeRuntimeToken(top2Horizon)
                    + "|edge_factory_rank=" + canonical.EdgeFactoryRank.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|edge_factory_candidates=" + canonical.EdgeFactoryCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legal_candidate_race=" + SafeRuntimeToken(FirstNonNone(canonical.LegalCandidateRace, "UNKNOWN"))
                    + "|topn_horizon_count=" + canonical.TopNHorizonCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|selected_legal_horizon=" + SafeRuntimeToken(FirstNonNone(canonical.SelectedLegalHorizon, "NONE"))
                    + "|target_move_bps=" + FormatRuntimeDecimal(targetMove, 4)
                    + "|volatility_speed_bps_per_min=" + FormatRuntimeDecimal(volSpeed, 4)
                    + "|time_to_target_min=" + FormatRuntimeDecimal(timeToTarget, 2)
                    + "|signal_half_life_min=" + FormatRuntimeDecimal(Math.Max(5m, minutes / 2m), 2)
                    + "|score=" + FormatRuntimeDecimal(canonical.LegalProfitScore, 4)
                    + "|top1_score=" + FormatRuntimeDecimal(canonical.Top1Score, 4)
                    + "|top2_score=" + FormatRuntimeDecimal(canonical.Top2Score, 4)
                    + "|horizon_oos_stability=" + FormatRuntimeDecimal(canonical.HorizonOosStability, 4)
                    + "|signal_decay_penalty=" + FormatRuntimeDecimal(canonical.SignalDecayPenalty, 4)
                    + "|promotion_decision=" + SafeRuntimeToken(canonical.PromotionDecision)
                    + "|promotion_blocker=" + SafeRuntimeToken(canonical.PromotionBlocker)
                    + "|selected_horizon_reason=" + SafeRuntimeToken(canonical.SelectedHorizonReason)
                    + "|dominant_cost_component=" + SafeRuntimeToken(FirstNonNone(canonical.CostDominantComponent, "UNKNOWN"))
                    + "|cost_repair_path=" + SafeRuntimeToken(FirstNonNone(canonical.CostRepairPath, "NONE"))
                    + "|required_move_bps=" + FormatRuntimeDecimal(canonical.RequiredMoveBps, 4)
                    + "|spread_now_bps=" + FormatRuntimeDecimal(canonical.SpreadNowBps, 4)
                    + "|spread_target_bps=" + FormatRuntimeDecimal(canonical.SpreadTargetBps, 4)
                    + "|depth_gap=" + FormatRuntimeDecimal(canonical.DepthGap, 4)
                    + "|expected_move_gap_bps=" + FormatRuntimeDecimal(canonical.ExpectedMoveGapBps, 4)
                    + "|policy_allowed_candidates=" + canonical.PolicyAllowedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|policy_blocked_candidates=" + canonical.PolicyBlockedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|policy_demotion_applied=" + canonical.PolicyDemotionApplied.ToString().ToLowerInvariant()
                    + "|policy_rotation_target=" + SafeRuntimeToken(FirstNonNone(canonical.PolicyRotationTarget, "NONE"))
                    + "|global_opportunity_candidates=" + canonical.GlobalOpportunityCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legal_executable_candidates=" + canonical.LegalExecutableCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|opportunity_rotation_decision=" + SafeRuntimeToken(FirstNonNone(canonical.OpportunityRotationDecision, "NONE"))
                    + "|next_opportunity_target=" + SafeRuntimeToken(FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                    + "|best_opportunity_blocker=" + SafeRuntimeToken(FirstNonNone(canonical.BestOpportunityBlocker, "NONE"))
                    + "|best_opportunity_mtc=" + FormatRuntimeDecimal(canonical.BestOpportunityMtc, 4)
                    + "|best_top2_mtc=" + FormatRuntimeDecimal(canonical.BestTop2Mtc, 4)
                    + "|edge_factory_rank=" + canonical.EdgeFactoryRank.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|edge_factory_candidates=" + canonical.EdgeFactoryCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legal_candidate_race=" + SafeRuntimeToken(FirstNonNone(canonical.LegalCandidateRace, "UNKNOWN"))
                    + "|topn_horizon_count=" + canonical.TopNHorizonCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|selected_legal_horizon=" + SafeRuntimeToken(FirstNonNone(canonical.SelectedLegalHorizon, "NONE"))
                    + "|hot_oos=" + canonical.HotOosEligible.ToString().ToLowerInvariant()
                    + "|hot_oos_verdict=" + SafeRuntimeToken(FirstNonNone(canonical.HotOosVerdict, "NONE"))
                    + "|cycle_demoted=" + canonical.CycleDemoted.ToString().ToLowerInvariant()
                    + "|cycle_demotion_reason=" + SafeRuntimeToken(FirstNonNone(canonical.CycleDemotionReason, "NONE"))
                    + "|rotation_target=" + SafeRuntimeToken(FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                    + "|floor_gap_driver=" + SafeRuntimeToken(FirstNonNone(canonical.FloorGapDriver, "UNKNOWN"))
                    + "|fastest_clean_proof_path=" + SafeRuntimeToken(FirstNonNone(canonical.FastestCleanProofPath, "WAIT_FOR_CLEAN_TESTNET_PROOF"))
                    + "|horizon_action=" + SafeRuntimeToken(publishedAction)
                    + "|horizon_selection_policy=LEGAL_PROFIT_SCORE_HIGHER_EV_NOT_SPEED"
                    + "|horizon_selection_mode=GLOBAL_SMART_OPPORTUNITY_TOPN_NO_SEQUENTIAL_ROTATION"
                    + "|top1_horizon=" + SafeRuntimeToken(canonical.Horizon)
                    + "|top2_horizon=" + SafeRuntimeToken(top2Horizon)
                    + "|trade_path_horizon_rank_limit=7"
                    + "|sequential_horizon_rotation=false"
                    + "|skip_reason=" + SafeRuntimeToken(canonicalSkipReason)
                    + "|bounded_horizons=7"
                    + "|full_bruteforce=false";
            }
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string bestKey = "NONE";
            string bestHorizon = "NONE";
            string bestNeighbor = "NONE";
            string bestAction = "WAIT_FOR_OOS_PASS";
            string skipReason = "NONE";
            decimal bestScore = decimal.MinValue;
            decimal bestTarget = 0m;
            decimal bestTime = 0m;
            decimal bestVolSpeed = 0m;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                string symbol;
                string side;
                string horizon;
                SplitRejectKey(key, out symbol, out side, out horizon);
                decimal minutes = BuildHorizonMinutes(horizon);
                if (minutes <= 0m)
                    continue;
                decimal expectedMove = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_selected_expected_move_bps"), ExtractDelimitedValue(body, "move_bps"), "0"), 0m);
                decimal totalCost = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_total_cost_bps"), ExtractDelimitedValue(body, "total_cost_bps"), "0"), 0m);
                decimal expectedNet = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m);
                decimal targetMove = Math.Round(Math.Max(0m, totalCost * MinFullyLoadedMoveToCostRatio), 4);
                decimal volSpeed = expectedMove > 0m ? Math.Round(expectedMove / minutes, 4) : 0m;
                decimal timeToTarget = volSpeed > 0m ? Math.Round(targetMove / volSpeed, 2) : 0m;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                bool pass = IsOosPassForLegal(oos);
                decimal score = expectedNet - Math.Max(0m, timeToTarget / 10m);
                if (pass)
                    score += 25m;
                if (IsShortCostHorizon(horizon) && totalCost > 0m && expectedMove < targetMove)
                    score -= 10m;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestKey = key;
                    bestHorizon = horizon;
                    bestNeighbor = BuildNeighborHorizon(horizon);
                    bestTarget = targetMove;
                    bestTime = timeToTarget;
                    bestVolSpeed = volSpeed;
                    bestAction = expectedMove >= targetMove && pass ? "KEEP_SELECTED_HORIZON" : (IsShortCostHorizon(horizon) ? "PROMOTE_LONGER_HORIZON" : "WAIT_OOS_OR_COST_COMPRESSION");
                    skipReason = IsShortCostHorizon(horizon) && expectedMove < targetMove ? "SHORT_HORIZON_COST_DEAD_UNTIL_IMPULSE_OR_SPREAD_COMPRESSION" : "NONE";
                }
            }
            string state = string.Equals(bestKey, "NONE", StringComparison.OrdinalIgnoreCase) ? "ADAPTIVE_HORIZON_EMPTY" : "ADAPTIVE_HORIZON_READY";
            return "state=" + SafeRuntimeToken(state)
                + "|best=" + SafeRuntimeToken(CompactTruthToken(bestKey, 64))
                + "|selected_horizon=" + SafeRuntimeToken(bestHorizon)
                + "|neighbor_horizon=" + SafeRuntimeToken(bestNeighbor)
                + "|target_move_bps=" + FormatRuntimeDecimal(bestTarget, 4)
                + "|volatility_speed_bps_per_min=" + FormatRuntimeDecimal(bestVolSpeed, 4)
                + "|time_to_target_min=" + FormatRuntimeDecimal(bestTime, 2)
                + "|signal_half_life_min=" + FormatRuntimeDecimal(Math.Max(5m, BuildHorizonMinutes(bestHorizon) / 2m), 2)
                + "|horizon_action=" + SafeRuntimeToken(bestAction)
                + "|horizon_selection_policy=LEGAL_PROFIT_SCORE_HIGHER_EV_NOT_SPEED"
                + "|horizon_selection_mode=CANONICAL_TOPN_NO_SEQUENTIAL_ROTATION"
                + "|top1_horizon=" + SafeRuntimeToken(bestHorizon)
                + "|top2_horizon=" + SafeRuntimeToken(bestNeighbor)
                + "|trade_path_horizon_rank_limit=7"
                + "|sequential_horizon_rotation=false"
                + "|skip_reason=" + SafeRuntimeToken(skipReason)
                + "|bounded_horizons=7"
                + "|full_bruteforce=false";
        }


        private static int CountOutstandingDueOutcomes(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return 0;
            string[] lines = File.ReadAllLines(path);
            int count = 0;
            for (int i = Math.Max(0, lines.Length - 260); i < lines.Length; i++)
            {
                string row = SafeText(lines[i], string.Empty);
                if (row.IndexOf("\"record_type\":\"SHADOW_DUE\"", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                string decisionId = ExtractJsonStringValue(row, "decision_id");
                if (string.IsNullOrWhiteSpace(decisionId) || HasLedgerRecord(lines, "SHADOW_OUTCOME", decisionId))
                    continue;
                DateTime dueUtc;
                if (DateTime.TryParse(ExtractJsonStringValue(row, "horizon_due_utc"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out dueUtc)
                    && DateTime.UtcNow >= dueUtc.ToUniversalTime())
                    count++;
            }
            return count;
        }


        private static string BuildNearLegalEdgeTruthLine(ExecutionSessionState session, UnifiedExchangeClient testnetClient = null)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string bestRow = string.Empty;
            string sideCourtRow = string.Empty;
            decimal bestGap = 999m;
            int bestRank = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                if (string.IsNullOrWhiteSpace(sideCourtRow)
                    && string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    sideCourtRow = body;
                string maker = FirstNonNone(ExtractDelimitedValue(body, "packet_maker_precheck"), ExtractDelimitedValue(body, "maker"), "UNKNOWN");
                string price = FirstNonNone(ExtractDelimitedValue(body, "price"), "UNKNOWN");
                string unit = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), "OK");
                bool oosPass = IsOosPassForLegal(oos);
                bool makerPass = maker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0;
                bool priceOk = price.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0;
                bool unitOk = string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase);
                if (!oosPass || !makerPass || !priceOk || !unitOk)
                    continue;
                decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "0"), 0m);
                if (gap <= 0m)
                    gap = ExtractGapDecimal(FirstNonNone(ExtractDelimitedValue(body, "closest_gap"), "cost_gap_bps=999"), "cost_gap_bps", 999m);
                if (gap <= 0m || gap >= 999m)
                    gap = ExtractGapDecimal(FirstNonNone(ExtractDelimitedValue(body, "closest_gap"), "cost_gap=999"), "cost_gap", 999m) * 100m;
                if (gap < bestGap)
                {
                    bestGap = gap;
                    bestRow = body;
                    bestRank = i + 1;
                }
            }
            if (string.IsNullOrWhiteSpace(bestRow))
            {
                string sideSymbol = "NONE";
                string sideSide = "NONE";
                string sideHorizon = "NONE";
                CanonicalExecutionCandidate canonical = ResolveCanonicalExecutionCandidateRuntime.ResolveCanonicalExecutionCandidate(session, testnetClient);
                if (canonical != null && canonical.HasCandidate)
                {
                    sideSymbol = canonical.Symbol;
                    sideSide = canonical.Side;
                    sideHorizon = canonical.Horizon;
                }
                else if (!string.IsNullOrWhiteSpace(sideCourtRow))
                {
                    string sideKey = sideCourtRow;
                    int sidePipe = sideKey.IndexOf('|');
                    if (sidePipe >= 0)
                        sideKey = sideKey.Substring(0, sidePipe);
                    SplitRejectKey(sideKey, out sideSymbol, out sideSide, out sideHorizon);
                }
                return "state=NO_OOS_PASS_LOW_COST"
                    + "|best=NONE"
                    + "|reason=" + SafeRuntimeToken(BuildOosPassLowCostEmptyReason(ranked))
                    + "|side_court_symbol=" + SafeRuntimeToken(sideSymbol)
                    + "|side_court_side=" + SafeRuntimeToken(sideSide)
                    + "|side_court_horizon=" + SafeRuntimeToken(sideHorizon)
                    + "|next_action=" + SafeRuntimeToken(canonical == null || !canonical.HasCandidate ? "RUN_PRIORITY_OOS" : ResolvePublishedCanonicalNextAction(session, canonical))
                    + "|proof=false";
            }
            string key = bestRow;
            int pipe = key.IndexOf('|');
            if (pipe >= 0)
                key = key.Substring(0, pipe);
            string symbol;
            string side;
            string horizon;
            SplitRejectKey(key, out symbol, out side, out horizon);
            decimal currentCost = ParseDecimal(ExtractDelimitedValue(bestRow, "cost_gross"), 0m);
            decimal requiredCost = ParseDecimal(ExtractDelimitedValue(bestRow, "max_cost"), 0m);
            decimal moveBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(bestRow, "packet_selected_expected_move_bps"), ExtractDelimitedValue(bestRow, "move_bps")), 0m);
            decimal totalCostBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(bestRow, "packet_total_cost_bps"), ExtractDelimitedValue(bestRow, "total_cost_bps")), 0m);
            decimal expectedNetBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(bestRow, "packet_expected_net_bps"), ExtractDelimitedValue(bestRow, "expected_net_bps")), 0m);
            decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(bestRow, "packet_mtc"), ExtractDelimitedValue(bestRow, "mtc")), 0m);
            decimal targetCostBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(bestRow, "packet_target_cost_bps"), ExtractDelimitedValue(bestRow, "target_cost_bps")), 0m);
            decimal mtcCostReduceBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(bestRow, "packet_cost_reduce_bps"), ExtractDelimitedValue(bestRow, "mtc_cost_reduce_bps")), 0m);
            decimal requiredMoveBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(bestRow, "packet_required_move_bps"), ExtractDelimitedValue(bestRow, "required_move_bps")), 0m);
            string oosValue = FirstNonNone(ExtractDelimitedValue(bestRow, "oos"), "UNKNOWN");
            string makerValue = FirstNonNone(ExtractDelimitedValue(bestRow, "maker"), "UNKNOWN");
            string priceValue = FirstNonNone(ExtractDelimitedValue(bestRow, "price"), "UNKNOWN");
            string health = FirstNonNone(ExtractDelimitedValue(bestRow, "health"), "UNKNOWN");
            string lane = FirstNonNone(ExtractDelimitedValue(bestRow, "lane"), "UNKNOWN");
            string root = FirstNonNone(ExtractDelimitedValue(bestRow, "final"), "UNKNOWN");
            string unitVerdict = FirstNonNone(ExtractDelimitedValue(bestRow, "unit_verdict"), "UNKNOWN");
            string unlock = FirstNonNone(ExtractDelimitedValue(bestRow, "unlock"), "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT");
            string speedLane = BuildSpeedLaneNameFromGap(lane, oosValue, unitVerdict, makerValue, priceValue, bestGap, mtc);
            string repriceSec = string.Equals(speedLane, "HOT_NEAR_LEGAL", StringComparison.OrdinalIgnoreCase)
                ? "5"
                : (string.Equals(speedLane, "WARM_NEAR_LEGAL", StringComparison.OrdinalIgnoreCase) ? "15" : (string.Equals(speedLane, "OOS_PASS_BACKGROUND", StringComparison.OrdinalIgnoreCase) ? "30" : "60"));
            string nextAction = currentCost > 0m && requiredCost > 0m && currentCost <= requiredCost
                ? "RUN_FULL_LEGAL_DRY_PROOF"
                : (bestGap <= 5.0000m ? "WAIT_COST_COMPRESSION_OR_SKIP" : unlock);
            string state = string.Equals(lane, "EXECUTABLE_SEARCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lane, "OOS_PASS_READY_FOR_DRY_GATE", StringComparison.OrdinalIgnoreCase)
                ? "NEAR_LEGAL_EDGE_TRACKING"
                : "NEAR_LEGAL_EDGE_SHADOW";
            return "state=" + SafeRuntimeToken(state)
                + "|rank=" + bestRank.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|symbol=" + SafeRuntimeToken(symbol)
                + "|side=" + SafeRuntimeToken(side)
                + "|horizon=" + SafeRuntimeToken(horizon)
                + "|lane=" + SafeRuntimeToken(lane)
                + "|oos=" + SafeRuntimeToken(oosValue)
                + "|cost_gap_bps=" + FormatRuntimeDecimal(bestGap, 4)
                + "|move_bps=" + FormatRuntimeDecimal(moveBps, 4)
                + "|total_cost_bps=" + FormatRuntimeDecimal(totalCostBps, 4)
                + "|expected_net_bps=" + FormatRuntimeDecimal(expectedNetBps, 4)
                + "|target_cost_bps=" + FormatRuntimeDecimal(targetCostBps, 4)
                + "|mtc_cost_reduce_bps=" + FormatRuntimeDecimal(mtcCostReduceBps, 4)
                + "|required_move_bps=" + FormatRuntimeDecimal(requiredMoveBps, 4)
                + "|required_cost=" + FormatRuntimeDecimal(requiredCost, 4)
                + "|current_cost=" + FormatRuntimeDecimal(currentCost, 4)
                + "|mtc=" + FormatRuntimeDecimal(mtc, 4)
                + "|unit_verdict=" + SafeRuntimeToken(unitVerdict)
                + "|maker=" + SafeRuntimeToken(makerValue)
                + "|price=" + SafeRuntimeToken(priceValue)
                + "|health=" + SafeRuntimeToken(health)
                + "|root=" + SafeRuntimeToken(root)
                + "|speed_lane=" + SafeRuntimeToken(speedLane)
                + "|reprice_sec=" + SafeRuntimeToken(repriceSec)
                + "|next_action=" + SafeRuntimeToken(nextAction)
                + "|proof=false";
        }


        private static string BuildNearLegalCostUnlockAction(decimal mtc, decimal costReduceBps, decimal expectedMoveBps, decimal requiredMoveBps, string dominant, string root, string horizon)
        {
            string safeDominant = FirstNonNone(dominant, "UNKNOWN");
            string safeRoot = FirstNonNone(root, "UNKNOWN");
            if (IsShortCostHorizon(horizon) && costReduceBps > 0m)
                return "PROMOTE_LONGER_HORIZON";
            if (costReduceBps > EventCostGapWarmBps && mtc > 0m && mtc < 2.0000m)
                return "SKIP_COST_WALL";
            if ((safeDominant.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeDominant.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeRoot.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeRoot.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                && costReduceBps <= EventCostGapWarmBps)
                return "WAIT_FEE_OR_SPREAD_COMPRESSION";
            if (expectedMoveBps > 0m && requiredMoveBps > expectedMoveBps)
                return "NEED_BIGGER_MOVE";
            if (costReduceBps > EventCostGapWarmBps)
                return "SKIP_COST_WALL";
            return "WAIT_FEE_OR_SPREAD_COMPRESSION";
        }

        private static string BuildNearLegalCostUnlockBoardLine(ExecutionSessionState session)
        {
            string body;
            string key;
            if (!TryFindBestOosPassUnitPriceRow(session, out body, out key))
                return "state=NEAR_LEGAL_COST_UNLOCK_EMPTY|top=NONE|reason=" + SafeRuntimeToken(BuildOosPassLowCostEmptyReason(session == null ? null : session.NoLegalSlotRankedRejects)) + "|proof=false";
            string symbol;
            string side;
            string horizon;
            SplitRejectKey(key, out symbol, out side, out horizon);
            decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
            decimal mtcGap = Math.Round(Math.Max(0m, MinFullyLoadedMoveToCostRatio - mtc), 4);
            decimal expectedMoveBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_selected_expected_move_bps"), ExtractDelimitedValue(body, "move_bps"), ExtractDelimitedValue(body, "expected_move_bps"), "0"), 0m);
            decimal totalCostBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_total_cost_bps"), ExtractDelimitedValue(body, "total_cost_bps"), "0"), 0m);
            decimal requiredMoveBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_required_move_bps"), ExtractDelimitedValue(body, "required_move_bps"), "0"), 0m);
            if (requiredMoveBps <= 0m && totalCostBps > 0m)
                requiredMoveBps = Math.Round(totalCostBps * MinFullyLoadedMoveToCostRatio, 4);
            decimal targetCostBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_target_cost_bps"), ExtractDelimitedValue(body, "target_cost_bps"), "0"), 0m);
            if (targetCostBps <= 0m && expectedMoveBps > 0m)
                targetCostBps = Math.Round(expectedMoveBps / MinFullyLoadedMoveToCostRatio, 4);
            decimal costReduceBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_reduce_bps"), ExtractDelimitedValue(body, "mtc_cost_reduce_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "0"), 0m);
            if (costReduceBps <= 0m && targetCostBps > 0m && totalCostBps > targetCostBps)
                costReduceBps = Math.Round(totalCostBps - targetCostBps, 4);
            string dominant = FirstNonNone(ExtractDelimitedValue(body, "dominant"), ExtractDelimitedValue(body, "dominant_cost_component"), "UNKNOWN");
            string root = FirstNonNone(ExtractDelimitedValue(body, "packet_root"), ExtractDelimitedValue(body, "final"), ExtractDelimitedValue(body, "root"), "UNKNOWN");
            string unlock = BuildNearLegalCostUnlockAction(mtc, costReduceBps, expectedMoveBps, requiredMoveBps, dominant, root, horizon);
            string unit = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), "UNKNOWN");
            string maker = FirstNonNone(ExtractDelimitedValue(body, "packet_maker_precheck"), ExtractDelimitedValue(body, "maker"), "UNKNOWN");
            string price = FirstNonNone(ExtractDelimitedValue(body, "packet_price_status"), ExtractDelimitedValue(body, "price"), "UNKNOWN");
            string sourceLane = FirstNonNone(ExtractDelimitedValue(body, "speed_lane"), ExtractDelimitedValue(body, "lane"), "UNKNOWN");
            string lane = BuildSpeedLaneNameFromGap(sourceLane, FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN"), unit, maker, price, ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m), mtc);
            return "state=NEAR_LEGAL_COST_UNLOCK_READY"
                + "|symbol=" + SafeRuntimeToken(symbol)
                + "|side=" + SafeRuntimeToken(side)
                + "|horizon=" + SafeRuntimeToken(horizon)
                + "|MTC=" + FormatRuntimeDecimal(mtc, 4)
                + "|mtc_gap_to_3=" + FormatRuntimeDecimal(mtcGap, 4)
                + "|expected_move_bps=" + FormatRuntimeDecimal(expectedMoveBps, 4)
                + "|required_move_bps=" + FormatRuntimeDecimal(requiredMoveBps, 4)
                + "|total_cost_bps=" + FormatRuntimeDecimal(totalCostBps, 4)
                + "|target_cost_bps=" + FormatRuntimeDecimal(targetCostBps, 4)
                + "|cost_reduce_bps=" + FormatRuntimeDecimal(costReduceBps, 4)
                + "|dominant_component=" + SafeRuntimeToken(dominant)
                + "|lane=" + SafeRuntimeToken(lane)
                + "|root=" + SafeRuntimeToken(root)
                + "|unlock=" + SafeRuntimeToken(unlock)
                + "|proof=false";
        }


        private static int CountOosPassNearMtcRows(ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int count = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
                if (IsOosPassForLegal(oos) && mtc >= 2.0000m)
                    count++;
            }
            return count;
        }
    }
}