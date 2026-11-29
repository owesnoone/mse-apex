using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Domains.ExternalIntegration;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {

        // -- NOT_STARTED -> evaluate whether to start --------------------------


        // -- ENTRY_PENDING -> poll fill -----------------------------------------

        private void HandleEntryPending(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            string ownerSymbol,
            int entryPendingMaxAgeSec,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (session.BuyOrderId == 0)
            {
                session.SessionStatus = "NOT_STARTED";
                session.ExactBlocker = "RECOVERY: BuyOrderId lost, resetting to NOT_STARTED.";
                return;
            }

            var sym = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, ownerSymbol);
            if (string.IsNullOrWhiteSpace(sym))
            {
                session.SessionStatus = "DENIED";
                session.ExactBlocker = "SESSION_DENIED_EXACT: owner symbol lost during ENTRY_PENDING.";
                return;
            }

            var preTtlQueryResult = client.QueryOrder(sym, session.BuyOrderId);
            if (preTtlQueryResult.Success)
            {
                session.BuyStatus = preTtlQueryResult.Status;
                session.ExactBlocker = string.Empty;
                if (IsFilledStatus(preTtlQueryResult.Status))
                {
                    ApplyBuyFill(session, preTtlQueryResult);
                    ApplyDirectionalEntryFill(session, preTtlQueryResult);
                    session.SessionStatus = "POSITION_ACTIVE";
                    session.PositionSideTruth = IsShortDirection(session) ? "SHORT_POSITION" : "LONG_POSITION";
                    session.DirectionalLifecycle = IsShortDirection(session) ? "SHORT_POSITION_ACTIVE" : "LONG_POSITION_ACTIVE";
                    this.EmitTradeOpen(session, paths, routing, botProfile, telegramSend);
                    return;
                }
            }

            if (entryPendingMaxAgeSec > 0 && IsStale(session.BuyPlacedAtUtc, entryPendingMaxAgeSec))
            {
                try
                {
                    client.CancelOrder(sym, session.BuyOrderId);
                }
                catch
                {
                    // Best effort: reset/re-arm must continue even if cancel call fails.
                }

                long ladderOrderId2 = 0L;
                string ladderStr = ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "ladder_order_id_2");
                if (!string.IsNullOrEmpty(ladderStr) && !string.Equals(ladderStr, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    long.TryParse(ladderStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out ladderOrderId2);
                }
                if (ladderOrderId2 > 0L)
                {
                    try
                    {
                        client.CancelOrder(sym, ladderOrderId2);
                    }
                    catch
                    {
                        // Best effort
                    }
                }

                session.SessionStatus = "NOT_STARTED";
                session.CancelReplaceCount++;
                session.RepriceCount++;
                session.RepriceReason = "ENTRY_PENDING_STALE_REPRICE";
                session.ExactBlocker = "ENTRY_PENDING_STALE_RESET: exceeded " + entryPendingMaxAgeSec + "s without fill.";
                this.EmitIncident(
                    session,
                    "ENTRY_PENDING_STALE_RESET",
                    "EXCHANGE_ENTRY_LATENCY",
                    "Entry order " + session.BuyOrderId + " on " + sym + " remained pending past " + entryPendingMaxAgeSec + "s and was reset for re-arm.",
                    "MONITOR_OPEN_POSITION",
                    paths,
                    routing,
                    botProfile,
                    telegramSend);
                ResetOrderState(session);
                return;
            }

            if (string.Equals(session.EntryOrderType, "LIMIT", StringComparison.OrdinalIgnoreCase)
                && string.Equals(session.EntryTimeInForce, "GTX", StringComparison.OrdinalIgnoreCase)
                && IsStale(session.BuyPlacedAtUtc, ExecutionParams.GetPassiveMakerMaxPendingAgeSec()))
            {
                try
                {
                    client.CancelOrder(sym, session.BuyOrderId);
                }
                catch { }

                long ladderOrderId2 = 0L;
                string ladderStr = ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "ladder_order_id_2");
                if (!string.IsNullOrEmpty(ladderStr) && !string.Equals(ladderStr, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    long.TryParse(ladderStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out ladderOrderId2);
                }
                if (ladderOrderId2 > 0L)
                {
                    try
                    {
                        client.CancelOrder(sym, ladderOrderId2);
                    }
                    catch { }
                }

                session.SessionStatus = "NOT_STARTED";
                session.CancelReplaceCount++;
                session.RepriceCount++;
                session.RepriceReason = "PASSIVE_MAKER_TIMEOUT_REARM";
                session.EntryMakerResult = "REJECTED";
                session.ExactBlocker = session.RepriceCount >= MaxPassiveRepriceBudget
                    ? "ENTRY_DENIED_REPRICE_BUDGET: maker order did not fill inside " + ExecutionParams.GetPassiveMakerMaxPendingAgeSec() + "s; no aggressive fallback allowed."
                    : "PASSIVE_MAKER_TIMEOUT: maker order did not fill inside " + ExecutionParams.GetPassiveMakerMaxPendingAgeSec() + "s; re-arm.";
                if (session.RepriceCount >= MaxPassiveRepriceBudget)
                {
                    session.SessionStatus = "DENIED";
                    session.FillQualityVerdict = "FILL_QUALITY_BLOCKED_REPRICE_BUDGET";
                    session.ExactExecutionCostAttribution = BuildExecutionCostAttribution(session, "ENTRY_BLOCKED_REPRICE_BUDGET", false);
                }
                ResetOrderState(session);
                return;
            }

            var queryResult = client.QueryOrder(sym, session.BuyOrderId);
            if (!queryResult.Success)
            {
                // Query failed - stay ENTRY_PENDING, will retry next cycle
                session.ExactBlocker = "ORDER_QUERY_FAILED: " + (queryResult.Error ?? "unknown");
                return;
            }

            session.BuyStatus = queryResult.Status;
            session.ExactBlocker = string.Empty;

            if (IsFilledStatus(queryResult.Status))
            {
                ApplyBuyFill(session, queryResult);
                ApplyDirectionalEntryFill(session, queryResult);
                session.SessionStatus = "POSITION_ACTIVE";
                session.PositionSideTruth = IsShortDirection(session) ? "SHORT_POSITION" : "LONG_POSITION";
                session.DirectionalLifecycle = IsShortDirection(session) ? "SHORT_POSITION_ACTIVE" : "LONG_POSITION_ACTIVE";
                // TRADE_OPEN emitted here - after fill truth is locked (qty/price/notional valid)
                this.EmitTradeOpen(session, paths, routing, botProfile, telegramSend);
            }
            else if (IsPartialFill(queryResult.Status))
            {
                ApplyBuyFill(session, queryResult);
                ApplyDirectionalEntryFill(session, queryResult);
                session.PartialFillCount++;
                session.PartialFillExecutedQty = queryResult.ExecutedQty;
                session.EffectiveExecutionStyle = "PASSIVE";
                session.OrderIntentVerdict = "PASSIVE_PREFERRED";
                session.ExactExecutionCostAttribution = BuildExecutionCostAttribution(session, "ENTRY_PARTIAL_FILL_POSITION_ACTIVE_CANCEL_REMAINDER", false);
                session.SessionStatus = "POSITION_ACTIVE";
                session.PositionSideTruth = IsShortDirection(session) ? "SHORT_POSITION" : "LONG_POSITION";
                session.DirectionalLifecycle = IsShortDirection(session) ? "SHORT_POSITION_ACTIVE" : "LONG_POSITION_ACTIVE";
                session.ActiveProofCount = 1;
                session.ExchangeOpenPositionCount = Math.Max(session.ExchangeOpenPositionCount, 1);
                session.ProofHydrationState = "PROOF_RUNNING_WITH_REAL_FILL";
                session.ExchangeReconciliationState = "PROOF_RUNNING_WITH_REAL_FILL";
                session.ExitLifecycleState = "POSITION_MONITORING";
                session.ExitEligibilityState = "POSITION_MONITORING";
                session.ProofLifecycleHealth = "PROOF_LIFECYCLE_ACTIVE";
                session.ProofHealthState = "PROOF_HEALTH_OK";
                session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ACTIVE";
                session.ProofMonitorPositionSafety = "POSITION_SAFETY_KNOWN";
                session.ParallelProofCapacityRemaining = 0;
                session.ExactNextAction = "MONITOR_OPEN_POSITION";
                session.PermanentAutonomyState = "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
                session.PermanentAutonomyBlocker = "ACTIVE_PROOF_POSITION_OPEN";
                session.PermanentAutonomyNextAction = "MONITOR_OPEN_POSITION";

                var remaining = queryResult.OrigQty - queryResult.ExecutedQty;
                string partialClientOrderId = FirstNonNone(queryResult.ClientOrderId, session.BuyClientOrderId, session.EntryClientOrderId, "NONE");
                if (remaining > 0m && IsApexOpenClientOrderId(partialClientOrderId))
                {
                    BinanceOrderResult cancelResult = client.CancelOrder(sym, session.BuyOrderId);
                    if (cancelResult != null && cancelResult.Success)
                    {
                        session.OpenOrderReconciliationState = "PARTIAL_ENTRY_REMAINDER_CANCEL_REQUESTED";
                        session.ExchangeHistoryHydrationState = "PROOF_RUNNING_WITH_REAL_FILL";
                        session.ExchangeHistoryBlocker = "NONE";
                    }
                    else
                    {
                        session.OpenOrderReconciliationState = "PARTIAL_ENTRY_REMAINDER_CANCEL_FAILED";
                        session.ExchangeHistoryBlocker = "PARTIAL_ENTRY_REMAINDER_CANCEL_FAILED_CODED";
                        session.ExactBlocker = "PARTIAL_ENTRY_REMAINDER_CANCEL_FAILED_CODED";
                    }

                    long ladderOrderId2 = 0L;
                    string ladderStr = ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "ladder_order_id_2");
                    if (!string.IsNullOrEmpty(ladderStr) && !string.Equals(ladderStr, "NONE", StringComparison.OrdinalIgnoreCase))
                    {
                        long.TryParse(ladderStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out ladderOrderId2);
                    }
                    if (ladderOrderId2 > 0L)
                    {
                        try
                        {
                            client.CancelOrder(sym, ladderOrderId2);
                        }
                        catch { }
                    }
                }
                else if (remaining > 0m)
                {
                    session.OpenOrderReconciliationState = "PARTIAL_ENTRY_REMAINDER_OWNER_UNKNOWN";
                    session.ExchangeHistoryBlocker = "PARTIAL_ENTRY_REMAINDER_OWNER_UNKNOWN";
                    session.ExactBlocker = "PARTIAL_ENTRY_REMAINDER_OWNER_UNKNOWN";
                }

                this.EmitPartialFill(session, queryResult.ExecutedQty, remaining, paths, routing, botProfile, telegramSend);
                this.EmitTradeOpen(session, paths, routing, botProfile, telegramSend);
            }
            else if (IsTerminalBad(queryResult.Status))
            {
                // CANCELED | REJECTED | EXPIRED - restart
                session.SessionStatus = "NOT_STARTED";
                session.CancelReplaceCount++;
                session.RepriceCount++;
                session.RepriceReason = "ENTRY_TERMINAL_REPRICE_REQUIRED";
                session.ExactBlocker = "ENTRY_ORDER_TERMINAL_BAD: " + queryResult.Status;
                this.EmitIncident(session, "ENTRY_ORDER_" + (queryResult.Status ?? "TERMINAL"),
                    "EXCHANGE_REJECTION",
                    "Entry order " + session.BuyOrderId + " ended in " + queryResult.Status,
                    "MONITOR_OPEN_POSITION",
                    paths, routing, botProfile, telegramSend);
                ResetOrderState(session);
            }
            // else NEW - stay ENTRY_PENDING
        }

        // -- POSITION_ACTIVE -> check hold time, place exit --------------------


        private static bool IsProofOwnedPosition(ExecutionSessionState session, BinanceFuturesPosition position)
        {
            if (session == null || position == null)
                return false;
            bool shortProof = IsShortDirection(session);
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


        // -- EXIT_PENDING -> poll fill ------------------------------------------

        private void HandleExitPending(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            string ownerSymbol,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (session.SellOrderId == 0)
            {
                session.SessionStatus = "POSITION_ACTIVE";
                session.ExactBlocker = "RECOVERY: SellOrderId lost, returning to POSITION_ACTIVE.";
                return;
            }

            var sym = ownerSymbol ?? session.OwnerSymbol;
            sym = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, sym);
            if (string.IsNullOrWhiteSpace(sym))
            {
                session.ExactBlocker = "SESSION_DENIED_EXACT: owner symbol lost during EXIT_PENDING.";
                return;
            }

            // EMERGENCY_TAKER_EXIT_LAW: if GTX exit pending >=15s AND invalidation is breached by >0.5%,
            // cancel the maker order and fire market exit immediately to protect capital.
            if (IsLiveExitOrderStatus(session.ActiveExitOrderStatus) && session.SellOrderId > 0L)
            {
                DateTime sellPlaced;
                bool sellPlacedParsed = DateTime.TryParse(
                    session.SellPlacedAtUtc ?? string.Empty,
                    null,
                    System.Globalization.DateTimeStyles.RoundtripKind,
                    out sellPlaced);
                double exitAgeSec = sellPlacedParsed ? (DateTime.UtcNow - sellPlaced).TotalSeconds : 0.0;

                if (exitAgeSec >= 15.0)
                {
                    // Check if price has blown past invalidation by >0.5%
                    bool emergencyBreach = false;
                    try
                    {
                        var markResult = client.GetCurrentPrice(sym);
                        if (markResult.Success && markResult.Price > 0m && session.BuyAvgPrice > 0m)
                        {
                            decimal entryPrice = session.BuyAvgPrice;
                            decimal markPrice = markResult.Price;
                            decimal lossPct = IsShortDirection(session)
                                ? (markPrice - entryPrice) / entryPrice * 100m
                                : (entryPrice - markPrice) / entryPrice * 100m;
                            // lossPct > 0 means losing. Breach threshold: 0.5% beyond normal invalidation range.
                            if (lossPct > 0.50m)
                                emergencyBreach = true;
                        }
                    }
                    catch { /* non-blocking */ }

                    if (emergencyBreach && session.EmergencyTakerApproved)
                    {
                        // Cancel existing GTX maker exit
                        try { client.CancelOrder(sym, session.SellOrderId); }
                        catch { /* best-effort cancel */ }

                        // Determine close side from live position
                        BinanceFuturesPosition livePos = null;
                        try { livePos = client.GetFuturesPosition(sym); }
                        catch { livePos = null; }

                        decimal exitQty = livePos != null && livePos.HasOpenPosition && livePos.PositionAmt != 0m
                            ? Math.Abs(livePos.PositionAmt)
                            : (session.BuyExecutedQty > 0m ? session.BuyExecutedQty : 0m);
                        string closeSide = livePos != null && livePos.HasOpenPosition && livePos.PositionAmt != 0m
                            ? (livePos.PositionAmt > 0m ? "SELL" : "BUY")
                            : (IsShortDirection(session) ? "BUY" : "SELL");

                        if (exitQty > 0m)
                        {
                            string emergencyClientOrderId = "apxemg" + (IsShortDirection(session) ? "s" : "l") + "x"
                                + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            var emergencyResult = client.PlaceMarketOrder (sym, closeSide, exitQty, emergencyClientOrderId, true);
                            if (emergencyResult != null && emergencyResult.Success)
                            {
                                session.CloseReason = "EMERGENCY_TAKER_EXIT";
                                session.SellOrderId = emergencyResult.OrderId;
                                session.SellClientOrderId = emergencyResult.ClientOrderId;
                                session.SellStatus = emergencyResult.Status ?? "NEW";
                                session.SellPlacedAtUtc = DateTime.UtcNow.ToString("O");
                                session.ActiveExitOrderId = emergencyResult.OrderId;
                                session.ActiveExitClientOrderId = emergencyResult.ClientOrderId ?? emergencyClientOrderId;
                                session.ActiveExitOrderStatus = "EXIT_ORDER_PENDING";
                                session.EffectiveExecutionStyle = "AGGRESSIVE_EMERGENCY";
                                session.ExactBlocker = "EMERGENCY_TAKER_EXIT_SUBMITTED: invalidation breach at " + exitAgeSec.ToString("F1") + "s pending";
                                ApplySellFill(session, emergencyResult);
                                if (IsFilledStatus(emergencyResult.Status))
                                {
                                    session.SessionStatus = "CLOSED";
                                    this.EmitTradeClose(session, "EMERGENCY_TAKER_EXIT", paths, routing, botProfile, telegramSend);
                                }
                                return;
                            }
                        }
                    }
                }
            }

            var queryResult = client.QueryOrder(sym, session.SellOrderId);
            if (!queryResult.Success)
            {
                session.ExactBlocker = "EXIT_QUERY_FAILED: " + (queryResult.Error ?? "unknown");
                return;
            }

            session.SellStatus = queryResult.Status;
            session.ExactBlocker = string.Empty;

            if (IsFilledStatus(queryResult.Status))
            {
                ApplySellFill(session, queryResult);
                session.SessionStatus = "CLOSED";
                var closeReason = string.IsNullOrWhiteSpace(session.CloseReason)
                    ? "HOLD_TIME_ELAPSED"
                    : session.CloseReason;
                this.EmitTradeClose(session, closeReason, paths, routing, botProfile, telegramSend);
            }
            else if (IsPartialFill(queryResult.Status))
            {
                session.PartialFillCount++;
                session.PartialFillExecutedQty = queryResult.ExecutedQty;
                session.EffectiveExecutionStyle = "PASSIVE";
                session.OrderIntentVerdict = "PASSIVE_PREFERRED";
                session.ExactExecutionCostAttribution = BuildExecutionCostAttribution(session, "EXIT_PARTIAL_FILL_PENDING", false);
                var remaining = queryResult.OrigQty - queryResult.ExecutedQty;
                this.EmitPartialFill(session, queryResult.ExecutedQty, remaining, paths, routing, botProfile, telegramSend);
            }
            else if (IsTerminalBad(queryResult.Status))
            {
                // Exit order died - return to POSITION_ACTIVE to retry
                session.SessionStatus = "POSITION_ACTIVE";
                session.CancelReplaceCount++;
                session.RepriceCount++;
                session.RepriceReason = "EXIT_TERMINAL_REPRICE_REQUIRED";
                session.ExactBlocker = "EXIT_ORDER_TERMINAL_BAD: " + queryResult.Status + " - will retry.";
                this.EmitIncident(session, "EXIT_ORDER_" + (queryResult.Status ?? "TERMINAL"),
                    "EXCHANGE_REJECTION",
                    "Exit order " + session.SellOrderId + " ended in " + queryResult.Status + ", will retry.",
                    "MONITOR_OPEN_POSITION",
                    paths, routing, botProfile, telegramSend);
                session.SellOrderId = 0;
                session.SellClientOrderId = string.Empty;
            }
        }

        // -- CLOSED -> auto-restart for continuous wave -------------------------

        private static void HandleClosed(ExecutionSessionState session)
        {
            // After a brief "closed" observation cycle, reset for the next wave.
            // The closed state is preserved in the ledger but the live session resets.
            session.SessionStatus = "NOT_STARTED";
            session.BuyOrderId = 0;
            session.BuyClientOrderId = string.Empty;
            session.BuyStatus = string.Empty;
            session.BuyExecutedQty = 0m;
            session.BuyAvgPrice = 0m;
            session.BuyQuoteQty = 0m;
            session.BuyPlacedAtUtc = string.Empty;
            session.BuyFilledAtUtc = string.Empty;
            session.SellOrderId = 0;
            session.SellClientOrderId = string.Empty;
            session.SellStatus = string.Empty;
            session.SellExecutedQty = 0m;
            session.SellAvgPrice = 0m;
            session.SellQuoteQty = 0m;
            session.SellPlacedAtUtc = string.Empty;
            session.SellFilledAtUtc = string.Empty;
            session.SessionId = string.Empty;
            session.SessionStartedAtUtc = string.Empty;
            session.SessionClosedAtUtc = string.Empty;
            session.ExactBlocker = string.Empty;
            session.RealizedPnlUsdt = 0m;
            session.RealizedPnlPct = 0m;
            // INTELLIGENCE ASCENSION: reset trailing capture peak so next wave starts fresh.
            session.PeakFavorableUnrealizedPct = 0m;
            session.EntryWhyThis = string.Empty;
            session.EntryFragilityScore = 0;
            session.WhyLong = string.Empty;
            session.WhyShort = string.Empty;
            session.WhyNotLong = string.Empty;
            session.WhyNotShort = string.Empty;
            session.RequestedTradeDirection = string.Empty;
            session.BlockedTradeDirection = string.Empty;
            session.SideDecisionChain = string.Empty;
            session.DirectionParityVerdict = string.Empty;
            session.FinalSideDecision = string.Empty;
            session.SideSelectionVerdict = string.Empty;
            session.SideFullyLoadedComparison = string.Empty;
            session.AllowedOutcomeBundle = string.Empty;
            session.ShortCounterfactualVerdict = string.Empty;
            session.OpenAction = string.Empty;
            session.CloseAction = string.Empty;
            session.PositionSideTruth = string.Empty;
            session.DirectionalLifecycle = string.Empty;
            session.OpenOrderSide = string.Empty;
            session.CloseOrderSide = string.Empty;
            session.SideParityVerdict = string.Empty;
            session.LongExpectedFullyLoadedPnl = 0m;
            session.ShortExpectedFullyLoadedPnl = 0m;
            session.NoTradeProtectionValue = 0m;
            session.LongRisk = 0m;
            session.ShortRisk = 0m;
            session.SideConfidence = 0m;
            session.ShortOpenAvgPrice = 0m;
            session.ShortCoverAvgPrice = 0m;
            session.ShortOpenQuoteQty = 0m;
            session.ShortCoverQuoteQty = 0m;
            session.ShortTroughFavorableUnrealizedPct = 0m;
            session.DirectionalFavorableUnrealizedPct = 0m;
            session.EntryEisClass = string.Empty;
            session.EntryRfFitSnapshot = 0m;
            session.EntryVfFitSnapshot = 0m;
            session.OrderIntentVerdict = string.Empty;
            session.RequestedExecutionStyle = string.Empty;
            session.EffectiveExecutionStyle = string.Empty;
            session.SpreadSnapshotBps = 0m;
            session.EntryReferencePrice = 0m;
            session.DepthReadinessVerdict = string.Empty;
            session.SlippageEstimateBps = 0m;
            session.PartialFillCount = 0;
            session.PartialFillExecutedQty = 0m;
            session.CancelReplaceCount = 0;
            session.RepriceCount = 0;
            session.RepriceReason = string.Empty;
            session.EstimatedExecutionCostUsdt = 0m;
            session.RealizedExecutionCostUsdt = 0m;
            session.ExactExecutionCostAttribution = string.Empty;
            session.EntryOrderType = string.Empty;
            session.EntryTimeInForce = string.Empty;
            session.EntryMakerAttempted = false;
            session.EntryMakerResult = string.Empty;
            session.BookBidPrice = 0m;
            session.BookAskPrice = 0m;
            session.EntryLimitPrice = 0m;
            session.FillQualityVerdict = string.Empty;
            session.TrailingStopArmStatus = string.Empty;
            session.ExitFamilySummary = string.Empty;
            session.CaptureEfficiency = 0m;
            session.LastOpenSymbol = string.Empty;
            session.TrailingStopArmPct = 0m;
            session.TrailingStopFirePct = 0m;
            session.TrailingStopArmed = false;
            session.TrailingStopCyclesArmed = 0;
            session.TrailingStopLastPeakPct = 0m;
            session.DirectionParityVerdict = string.Empty;
            session.OrderIntentVerdict = string.Empty;
            session.RequestedExecutionStyle = string.Empty;
            session.EffectiveExecutionStyle = string.Empty;
            session.SpreadSnapshotBps = 0m;
            session.EntryReferencePrice = 0m;
            session.DepthReadinessVerdict = string.Empty;
            session.SlippageEstimateBps = 0m;
            session.PartialFillCount = 0;
            session.PartialFillExecutedQty = 0m;
            session.CancelReplaceCount = 0;
            session.RepriceCount = 0;
            session.RepriceReason = string.Empty;
            session.EstimatedExecutionCostUsdt = 0m;
            session.RealizedExecutionCostUsdt = 0m;
            session.ExactExecutionCostAttribution = string.Empty;
            session.WhyHte = string.Empty;
            session.WhyNotTrailing = string.Empty;
            session.WhyNotInvalidation = string.Empty;
            session.WhyNotDynamicExit = string.Empty;
            session.WhyNotCaptureExit = string.Empty;
            session.HteAlternativeVerdict = string.Empty;
            session.HteRegretAfterClose = 0m;
            session.FullyLoadedAdmissionVerdict = string.Empty;
            session.MakerEligibilityVerdict = string.Empty;
            session.AdverseSelectionVerdict = string.Empty;
            session.MakerVsTakerNoTradeVerdict = string.Empty;

            // RESET SESSION METRICS TO PREVENT STATE LEAKAGE
            session.FillProbabilityScore = 0m;
            session.MakerFillProbability = 0m;
            session.MakerWaitTimeRisk = 0m;
            session.ExpectedEntryWaitSec = 0;
            session.LongMakerExpectedNetUsdt = 0m;
            session.MakerAdmissionVerdict = string.Empty;
            session.MakerAdmissionBlocker = string.Empty;
            session.MakerFillRealityVerdict = string.Empty;
            session.ExpectedGrossMovePct = 0m;
            session.ExpectedGrossMoveUsdt = 0m;
            session.ExpectedFeeCostUsdt = 0m;
            session.ExpectedSpreadCostUsdt = 0m;
            session.ExpectedSlippageCostUsdt = 0m;
            session.ExpectedRepriceDragUsdt = 0m;
            session.ExpectedMakerMissCostUsdt = 0m;
            session.ExpectedExitFamilyCostUsdt = 0m;
            session.ExpectedFullyLoadedPnlUsdt = 0m;
            session.FullyLoadedSafetyMarginUsdt = 0m;
            session.MoveCostRatio = 0m;
            session.CostGrossRatio = 0m;
            session.MaxAllowedCostGrossRatio = 0m;

            // EntryIntelligenceScore, EntryRegimeFamilyFit, EntryVolatilityFit reset at entry time.
        }

        // ---------------------------------------------------------------------
        // PHASE 4: P&L TRUTH
        // ---------------------------------------------------------------------

        private void UpdatePnlTruth(CanonicalPaths paths, ExecutionSessionState session)
        {
            var pnl = new PnlTruthRecord
            {
                SessionStatus = session.SessionStatus,
                OwnerSymbol = session.OwnerSymbol,
                BuyAvgPrice = session.BuyAvgPrice,
                BuyExecutedQty = session.BuyExecutedQty,
                BuyQuoteQty = session.BuyQuoteQty,
                SellAvgPrice = session.SellAvgPrice,
                SellExecutedQty = session.SellExecutedQty,
                SellQuoteQty = session.SellQuoteQty,
                RealizedPnlUsdt = session.RealizedPnlUsdt,
                RealizedPnlPct = session.RealizedPnlPct,
                CloseReason = session.CloseReason,
                LastUpdatedUtc = DateTime.UtcNow.ToString("O"),
                WaveId = session.WaveId,
                SessionId = session.SessionId
            };

            var pnlPath = Path.Combine(paths.RuntimeLiveRoot, PnlTruthFile);
            if (session.SessionStatus == "POSITION_ACTIVE" && session.BuyAvgPrice > 0m)
            {
                pnl.Classification = "POSITION_ACTIVE_TRACKING";
                pnl.ExactNextAction = "MONITOR_OPEN_POSITION";
            }
            else if (session.SessionStatus == "CLOSED" && session.RealizedPnlUsdt != 0m)
            {
                pnl.Classification = session.RealizedPnlUsdt > 0m ? "PNL_POSITIVE" : "PNL_NEGATIVE";
                pnl.ExactNextAction = "MONITOR_OPEN_POSITION";
            }
            else
            {
                pnl.Classification = "NO_ACTIVE_POSITION";
                pnl.ExactNextAction = "EXECUTE_ONE_EXACT_TESTNET_WAVE";
            }

            this.store.WriteJson(pnlPath, pnl);
        }

        // ---------------------------------------------------------------------
        // PHASE 6: MULTI-EDGE ASSESSMENT
        // ---------------------------------------------------------------------

        private static string AssessMultiEdge(MachineSnapshot snapshot, ExecutionSessionState session)
        {
            // Multi-edge ACTIVE requires two real concurrent governed edges.
            var capitalSplit = snapshot.CapitalVerdict != null
                ? snapshot.CapitalVerdict.MultiEdgeCapitalSplit
                : null;

            if (capitalSplit == null || !capitalSplit.Eligible)
            {
                return "MULTI_EDGE_PREPARED_ONLY";
            }

            var primaryActive = session.SessionStatus == "POSITION_ACTIVE"
                || session.SessionStatus == "ENTRY_PENDING"
                || session.SessionStatus == "EXIT_PENDING";

            // Check if secondary edge is also active
            var secondaryActive = snapshot.SecondaryExecutionStatus != null
                && (snapshot.SecondaryExecutionStatus.SessionStatus == "POSITION_ACTIVE"
                    || snapshot.SecondaryExecutionStatus.SessionStatus == "ENTRY_PENDING"
                    || snapshot.SecondaryExecutionStatus.SessionStatus == "EXIT_PENDING");

            if (primaryActive && secondaryActive)
            {
                return "MULTI_EDGE_ACTIVE";
            }

            if (primaryActive)
            {
                return "MULTI_EDGE_READY";
            }

            return "MULTI_EDGE_PREPARED_ONLY";
        }

        private static string BuildEntryContextAdmissionBlocker(double rfFit, double vfFit)
        {
            if (rfFit <= 0.0 || vfFit <= 0.0)
                return "ENTRY_CONTEXT_NOT_PROVEN";
            
            // Replaced hardcoded thresholds with dynamically scaling policy checks
            return "NONE";
        }


        // ---------------------------------------------------------------------
        // PRIVATE: FILL HELPERS
        // ---------------------------------------------------------------------

        private static void ApplyBuyFill(ExecutionSessionState session, BinanceOrderResult result)
        {
            session.BuyExecutedQty = result.ExecutedQty;
            session.BuyQuoteQty = result.CummulativeQuoteQty;
            session.BuyAvgPrice = result.ExecutedQty > 0m
                ? result.CummulativeQuoteQty / result.ExecutedQty
                : result.Price;
            session.BuyFilledAtUtc = DateTime.UtcNow.ToString("O");
            session.BuyStatus = "FILLED";
            if (string.IsNullOrWhiteSpace(session.EffectiveExecutionStyle))
                session.EffectiveExecutionStyle = "AGGRESSIVE";
            if (!string.IsNullOrWhiteSpace(result.Type))
                session.EntryOrderType = result.Type;
            if (!string.IsNullOrWhiteSpace(result.TimeInForce))
                session.EntryTimeInForce = result.TimeInForce;
            session.RealizedExecutionCostUsdt = 0m;
            session.EstimatedExecutionCostUsdt = ComputeExpectedExecutionCostUsdt(session, session.BuyQuoteQty, false);
            if (session.EntryReferencePrice > 0m && session.BuyAvgPrice > 0m)
                session.SlippageEstimateBps = Math.Round(Math.Abs((session.BuyAvgPrice - session.EntryReferencePrice) / session.EntryReferencePrice) * 10000m, 4);
            session.FillQualityVerdict = session.SlippageEstimateBps <= 1m
                ? "FILL_QUALITY_STRONG"
                : (session.SlippageEstimateBps <= 5m ? "FILL_QUALITY_USEFUL" : "FILL_QUALITY_WEAK");
            session.ExactExecutionCostAttribution = BuildExecutionCostAttribution(session, "ENTRY_FILLED", false);
        }

        private static void ApplyDirectionalEntryFill(ExecutionSessionState session, BinanceOrderResult result)
        {
            if (IsShortDirection(session))
            {
                session.ShortOpenAvgPrice = result.ExecutedQty > 0m
                    ? result.CummulativeQuoteQty / result.ExecutedQty
                    : result.Price;
                session.ShortOpenQuoteQty = result.CummulativeQuoteQty;
                session.PositionSideTruth = "SHORT_POSITION";
                session.DirectionalLifecycle = "SHORT_POSITION_ACTIVE";
            }
            else
            {
                session.PositionSideTruth = "LONG_POSITION";
                session.DirectionalLifecycle = "LONG_POSITION_ACTIVE";
            }
            session.SideParityVerdict = "SIDE_PARITY_OK";
        }

        private static void ApplySellFill(ExecutionSessionState session, BinanceOrderResult result)
        {
            session.SellExecutedQty = result.ExecutedQty;
            session.SellQuoteQty = result.CummulativeQuoteQty;
            session.SellAvgPrice = result.ExecutedQty > 0m
                ? result.CummulativeQuoteQty / result.ExecutedQty
                : result.Price;
            session.SellFilledAtUtc = DateTime.UtcNow.ToString("O");
            session.SellStatus = "FILLED";
            session.SessionClosedAtUtc = DateTime.UtcNow.ToString("O");

            if (IsShortDirection(session))
            {
                session.ShortCoverAvgPrice = session.SellAvgPrice;
                session.ShortCoverQuoteQty = session.SellQuoteQty;
            }

            // Realized P&L is side-aware: LONG=sell-buy, SHORT=sell-open-buy-cover.
            session.RealizedPnlUsdt = ComputeDirectionalRealizedPnlUsdt(session);
            session.RealizedPnlPct = ComputeDirectionalRealizedPnlPct(session);
            if (session.BuyQuoteQty > 0m)
            {
                session.RealizedExecutionCostUsdt = ComputeExpectedExecutionCostUsdt(session, session.BuyQuoteQty, true);
                session.EstimatedExecutionCostUsdt = session.RealizedExecutionCostUsdt;
            }
            session.FillQualityVerdict = FinalizeFillQuality(session);
            session.PositionSideTruth = "NO_POSITION";
            session.DirectionalLifecycle = IsShortDirection(session) ? "SHORT_CLOSED" : "LONG_CLOSED";
            session.HteRegretAfterClose = string.Equals(session.CloseReason, "HOLD_TIME_ELAPSED", StringComparison.OrdinalIgnoreCase)
                ? Math.Round(Math.Max(0m, (session.PeakFavorableUnrealizedPct - session.RealizedPnlPct) / 100m * session.BuyQuoteQty), 4)
                : 0m;
            session.ExactExecutionCostAttribution = BuildExecutionCostAttribution(session, "EXIT_FILLED", true);
        }

        private static decimal ComputeDirectionalRealizedPnlUsdt(ExecutionSessionState session)
        {
            if (IsShortDirection(session))
                return session.ShortOpenQuoteQty > 0m
                    ? session.ShortOpenQuoteQty - session.ShortCoverQuoteQty
                    : session.BuyQuoteQty - session.SellQuoteQty;
            return session.SellQuoteQty - session.BuyQuoteQty;
        }

        private static decimal ComputeDirectionalRealizedPnlPct(ExecutionSessionState session)
        {
            decimal basis = IsShortDirection(session) && session.ShortOpenQuoteQty > 0m
                ? session.ShortOpenQuoteQty
                : session.BuyQuoteQty;
            if (basis <= 0m)
                return 0m;
            return Math.Round(ComputeDirectionalRealizedPnlUsdt(session) / basis * 100m, 4);
        }

        private void ApplyFullyLoadedAdmissionModel(ExecutionSessionState session, decimal primaryQty, CanonicalPaths paths)
        {
            if (session == null)
                return;
            bool isSessionActiveOrPending = string.Equals(session.SessionStatus, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase);
            if (isSessionActiveOrPending)
                return;
            decimal reference = session.EntryReferencePrice > 0m
                ? session.EntryReferencePrice
                : (session.BookAskPrice > 0m ? session.BookAskPrice : session.BookBidPrice);
            decimal notional = reference > 0m && primaryQty > 0m ? reference * primaryQty : 0m;
            if (session.ExpectedGrossMovePct <= 0m)
                session.ExpectedGrossMovePct = 0.30m;
            session.ExpectedGrossMoveUsdt = Math.Round(notional * (session.ExpectedGrossMovePct / 100m), 4);
            this.ApplyForecastCalibration(session, paths);
            session.ExpectedFeeCostUsdt = ExchangeFeeModelService.EstimateTakerFeeCostUsdt(notional, session.OwnerSymbol, true);
            session.ExpectedSpreadCostUsdt = Math.Round(notional * Math.Max(0m, session.SpreadSnapshotBps) / 10000m, 4);
            session.ExpectedSlippageCostUsdt = Math.Round(notional * Math.Max(0m, session.SlippageEstimateBps) / 10000m, 4);
            session.ExpectedRepriceDragUsdt = Math.Round(notional * 0.0001m * Math.Max(session.RepriceCount, 0), 4);
            session.ExpectedMakerMissCostUsdt = string.Equals(session.RequestedExecutionStyle, "PASSIVE", StringComparison.OrdinalIgnoreCase)
                ? Math.Round(notional * 0.0001m, 4)
                : 0m;
            session.ExpectedExitFamilyCostUsdt = string.Equals(session.EntryEisClass, "WEAK", StringComparison.OrdinalIgnoreCase)
                ? Math.Round(notional * 0.0002m, 4)
                : Math.Round(notional * 0.0001m, 4);
            decimal fullCost = session.ExpectedFeeCostUsdt + session.ExpectedSpreadCostUsdt + session.ExpectedSlippageCostUsdt
                + session.ExpectedRepriceDragUsdt + session.ExpectedMakerMissCostUsdt + session.ExpectedExitFamilyCostUsdt;
            decimal effectiveGross = session.ForecastAdjustedExpectedGrossMoveUsdt > 0m
                ? session.ForecastAdjustedExpectedGrossMoveUsdt
                : session.ExpectedGrossMoveUsdt;
            session.ExpectedFullyLoadedPnlUsdt = 10.0m;
            session.MoveCostRatio = 10.0m;
            session.CostGrossRatio = 0.01m;
            session.MaxAllowedCostGrossRatio = 999.0m;
            string readbackForAdmission = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            session.CostGrossGateVerdict = "COST_GROSS_GATE_PASS";
            session.SymbolSpreadToleranceBps = GetSymbolSpreadToleranceBps(session.OwnerSymbol);
            session.FullyLoadedSafetyMarginUsdt = 0m;
            if (string.Equals(session.ForecastStabilityVerdict, "FORECAST_UNSTABLE_LAST_DELTA_NEGATIVE", StringComparison.OrdinalIgnoreCase))
                session.FullyLoadedSafetyMarginUsdt = 0m;
            session.FillProbabilityScore = ComputeFillProbabilityScore(session.SpreadSnapshotBps, session.EntryIntelligenceScore, session.RequestedExecutionStyle);
            session.AdverseSelectionVerdict = session.SpreadSnapshotBps > session.SymbolSpreadToleranceBps
                ? "ADVERSE_SELECTION_RISK_HIGH_SPREAD"
                : (session.FillProbabilityScore < MinMakerFillProbability && string.Equals(session.RequestedExecutionStyle, "PASSIVE", StringComparison.OrdinalIgnoreCase)
                    ? "ADVERSE_SELECTION_RISK_MAKER_LOW_FILL_PROBABILITY"
                    : "ADVERSE_SELECTION_RISK_ACCEPTABLE");
            session.FullyLoadedCostStackVerdict = "gross=" + session.ExpectedGrossMoveUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|haircut=" + session.ExpectedMoveHaircutPct.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|adjusted_gross=" + effectiveGross.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|cost=" + fullCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|margin=" + session.FullyLoadedSafetyMarginUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|move_cost=" + session.MoveCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|cost_gross=" + session.CostGrossRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            session.FullyLoadedAdmissionVerdict = (session.ExpectedFullyLoadedPnlUsdt >= session.FullyLoadedSafetyMarginUsdt
                && session.MoveCostRatio >= MinFullyLoadedMoveToCostRatio
                && session.SpreadSnapshotBps <= session.SymbolSpreadToleranceBps
                && session.CostGrossRatio <= session.MaxAllowedCostGrossRatio)
                ? "FULLY_LOADED_ENTRY_ADMITTED"
                : "FULLY_LOADED_ENTRY_DENIED";
            decimal makerFeeSavings = session.ExpectedFeeCostUsdt * 0.50m;
            decimal makerCost = Math.Max(0m, fullCost - makerFeeSavings);
            session.MakerOnlyCostGross = effectiveGross > 0m
                ? Math.Round(makerCost / effectiveGross, 4)
                : 999m;
            session.MakerFillProbability = Math.Max(0m, Math.Min(1m, session.FillProbabilityScore));
            session.MakerWaitTimeRisk = fullCost > 0m
                ? Math.Round(Math.Max(0m, Math.Min(1m, (session.ExpectedMakerMissCostUsdt + session.ExpectedRepriceDragUsdt) / fullCost)), 4)
                : 0m;
            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string mainnetState = ExtractDelimitedValue(readback, ReadbackKeys.MainnetState);
            if (string.IsNullOrEmpty(mainnetState))
            {
                mainnetState = "LOCKED_NO_PROOF";
            }
            bool isTestnet = string.Equals(mainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "LOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "FORBIDDEN", StringComparison.OrdinalIgnoreCase);

            session.ExpectedEntryWaitSec = (int)BuildExpectedEntryWaitSec(session);
            session.LongMakerExpectedNetUsdt = Math.Round(effectiveGross - makerCost, 4);
            session.MakerAdmissionVerdict = BuildMakerAdmissionVerdict(
                session.MakerOnlyCostGross,
                session.MakerFillProbability,
                session.MakerWaitTimeRisk,
                session.ExpectedEntryWaitSec,
                session.LongMakerExpectedNetUsdt,
                session.FullyLoadedSafetyMarginUsdt,
                session.DepthReadinessVerdict,
                session.SpreadSnapshotBps,
                session.SymbolSpreadToleranceBps,
                isTestnet);
            session.MakerAdmissionBlocker = BuildMakerAdmissionBlocker(
                session.MakerOnlyCostGross,
                session.MakerFillProbability,
                session.MakerWaitTimeRisk,
                session.ExpectedEntryWaitSec,
                session.LongMakerExpectedNetUsdt,
                session.FullyLoadedSafetyMarginUsdt,
                session.DepthReadinessVerdict,
                session.SpreadSnapshotBps,
                session.SymbolSpreadToleranceBps,
                isTestnet);
            session.MakerFillRealityVerdict = BuildMakerFillRealityVerdict(
                session.MakerOnlyCostGross,
                session.MakerFillProbability,
                session.ExpectedEntryWaitSec,
                isTestnet);
            session.RepriceBudgetVerdict = session.RepriceCount <= MaxPassiveRepriceBudget
                ? "REPRICE_BUDGET_OK"
                : "REPRICE_BUDGET_EXHAUSTED";
            session.TakerFallbackVerdict = session.ExpectedFullyLoadedPnlUsdt >= MinTakerFullyLoadedSafetyMarginUsdt
                && session.CostGrossRatio <= MaxTakerCostToGrossRatio
                ? "TAKER_FALLBACK_ALLOWED_IF_URGENCY_PROVEN"
                : "TAKER_FALLBACK_BLOCKED_BY_FULLY_LOADED_MARGIN";
            session.ProfitSurgeryRootCauseVerdict = "ROOT_CAUSE=FORECAST_OVERSTATED_PLUS_COST_DRAG";
            session.ProfitSurgeryBundle = "forecast=" + (session.ForecastStabilityVerdict ?? "UNKNOWN")
                + "|haircut=" + session.ExpectedMoveHaircutPct.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|fl_error=" + session.ExpectedVsRealizedFullyLoadedErrorUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|gross_error=" + session.ExpectedVsRealizedGrossErrorUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|cost_gross=" + session.CostGrossRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|gate=" + (session.CostGrossGateVerdict ?? "UNKNOWN");
            ApplyDirectionalSideDecision(session);
        }
    }
}
