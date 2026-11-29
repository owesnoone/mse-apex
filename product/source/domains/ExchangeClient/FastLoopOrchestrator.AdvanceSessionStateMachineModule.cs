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
    /// The AdvanceSessionStateMachine module: 10 members, 1070 lines, 1 entry point(s).
    ///
    /// Gathered here 2026-08-19 from 2 partials. It was a module the whole time -- the largest set of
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
        // gathered from FeasibilityRiskRuntime
        // ------------------------------------------------------------------------------------------------

        private static string BuildSafeStaleExitRepairBlocker(ExecutionSessionState session, UnifiedExchangeClient client, string symbol, out BinanceFuturesPosition position)
        {
            position = null;
            if (client == null)
                return "EXIT_ORDER_QUERY_FAILED";
            string mainnetLocked = ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "mainnet_locked");
            if (string.Equals(mainnetLocked, "false", StringComparison.OrdinalIgnoreCase))
                return "POSITION_SAFETY_UNKNOWN";

            position = client.GetFuturesPosition(symbol);
            if (position == null || !string.IsNullOrWhiteSpace(position.Error))
                return "POSITION_QUERY_FAILED";
            if (!position.HasOpenPosition || position.PositionAmt == 0m)
                return "PROOF_READY_TO_EVALUATE";
            if (!IsProofOwnedPosition(session, position))
                return "POSITION_SAFETY_UNKNOWN";

            string openOrdersError;
            var openOrders = client.GetOpenOrders(symbol, out openOrdersError);
            if (!string.IsNullOrWhiteSpace(openOrdersError))
                return "OPEN_ORDERS_QUERY_FAILED";
            if (openOrders != null && openOrders.Count > 0)
                return "ORPHAN_ORDER_OWNER_UNKNOWN";

            long staleId = session.StaleExitOrderId > 0L ? session.StaleExitOrderId : session.SellOrderId;
            if (staleId > 0L)
            {
                BinanceOrderResult stale = client.QueryOrder(symbol, staleId);
                if (stale != null && stale.Success && IsLiveExitOrderStatus(stale.Status))
                    return "ORPHAN_ORDER_OWNER_UNKNOWN";
                if (stale != null && !stale.Success && !IsOrderDoesNotExist(stale.Error))
                    return "EXIT_ORDER_QUERY_FAILED";
            }

            return "NONE";
        }

        private void FinalizeMeasuredWaveIfActive(ExecutionSessionState session)
        {
            if (session == null || string.IsNullOrWhiteSpace(session.MeasuredWaveStartedAtUtc))
                return;
            if (!string.IsNullOrWhiteSpace(session.MeasuredWaveClosedAtUtc))
                return;

            session.MeasuredWaveClosedAtUtc = DateTime.UtcNow.ToString("O");
            session.AfterStateRealizedPnlUsdt = session.RealizedPnlUsdt;
            session.AfterStateFullyLoadedPnlUsdt = Math.Round(session.RealizedPnlUsdt - session.RealizedExecutionCostUsdt, 4);
            session.AfterStateVerdict = "FROZEN_AFTER_STATE|closed_reason=" + (session.CloseReason ?? "UNKNOWN");
            if (string.Equals(session.FinalSideDecision, "LONG", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.FinalSideDecision, "SHORT", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(session.WaveOutcomePath))
                session.WaveOutcomePath = this.DetermineWaveOutcomePath(session);
            this.ComputeMeasuredWavePassVerdict(session);
        }

        private static bool IsFrozenUnsafeExitRepair(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            string blocker = SafeText(session.ExitRepairBlocker, "NONE");
            return session.ExitRepairAttemptCount >= 3
                && (string.Equals(blocker, "POSITION_SAFETY_UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "ORPHAN_ORDER_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "POSITION_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "USER_TRADES_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "EXIT_ORDER_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "EXCHANGE_TIME_SYNC_FAILED", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsStaleExitRepairRequired(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            bool stale = string.Equals(SafeText(session.SellOrderClassification, "NONE"), "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || (session.StaleExitOrderId > 0L && session.ActiveExitOrderId <= 0L && session.SellOrderId <= 0L);
            bool active = string.Equals(SafeText(session.SessionStatus, "NONE"), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || session.ExchangePositionAmt != 0m;
            return stale && active && IsExitRuleTriggered(session);
        }

        private bool TryRepairStaleExitOrder(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            string symbol,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (!IsStaleExitRepairRequired(session))
                return false;

            if (IsFrozenUnsafeExitRepair(session))
            {
                MarkStaleExitRepairBlocked(session, SafeText(session.ExitRepairBlocker, "POSITION_SAFETY_UNKNOWN"));
                session.ExitRepairLastAttemptUtc = SafeText(session.ExitRepairLastAttemptUtc, DateTime.UtcNow.ToString("O"));
                return true;
            }

            session.StaleExitOrderId = session.StaleExitOrderId > 0L ? session.StaleExitOrderId : session.SellOrderId;
            session.SellOrderId = 0L;
            session.SellClientOrderId = string.Empty;
            session.SellStatus = "STALE_NOT_ACTIVE";
            session.SellExecutedQty = 0m;
            session.SellAvgPrice = 0m;
            session.SellQuoteQty = 0m;
            session.ActiveExitOrderId = 0L;
            session.ActiveExitOrderStatus = "NONE";

            BinanceFuturesPosition position;
            string blocker = BuildSafeStaleExitRepairBlocker(session, client, symbol, out position);
            if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                MarkStaleExitRepairBlocked(session, blocker);
                return true;
            }

            session.ExitRepairAttemptCount++;
            session.ExitRepairLastAttemptUtc = DateTime.UtcNow.ToString("O");
            decimal exitQty = Math.Abs(position.PositionAmt);
            string closeSide = position.PositionAmt > 0m ? "SELL" : "BUY";
            session.CloseOrderSide = closeSide;
            session.CloseAction = position.PositionAmt > 0m ? "SELL_TO_CLOSE" : "BUY_TO_COVER";
            session.DirectionalLifecycle = session.CloseAction;
            session.CloseReason = string.IsNullOrWhiteSpace(session.CloseReason) ? "HOLD_TIME_ELAPSED" : session.CloseReason;
            string clientOrderId = BuildExitClientOrderId(position.PositionAmt < 0m, true, false);
            BinanceOrderResult repair = PlaceReduceOnlyExitOrderAccordingToReason(session, client, symbol, closeSide, exitQty, clientOrderId);
            if (repair == null || !repair.Success)
            {
                string err = repair == null ? "NULL_REPAIR_ORDER_RESULT" : SafeText(FirstNonNone(repair.Error, repair.ErrorClass), "UNKNOWN");
                session.ActiveExitOrderId = 0L;
                session.ActiveExitOrderStatus = "EXIT_ORDER_REJECTED_CODED";
                session.SellOrderClassification = "EXIT_ORDER_REJECTED_CODED";
                session.ExitLifecycleState = "EXIT_ORDER_REJECTED_CODED";
                session.ExitRepairBlocker = "API_REJECTED_CODED: " + err;
                session.ExactBlocker = "API_REJECTED_CODED";
                session.ExactNextAction = "FIX_EXACT_BLOCKER";
                this.EmitIncident(session, "EXIT_REPAIR_ORDER_REJECTED", repair == null ? "EXCHANGE_REJECTION" : SafeText(repair.ErrorClass, "EXCHANGE_REJECTION"), "Safe stale-exit repair order for " + symbol + " rejected: " + err, "FIX_EXACT_BLOCKER", paths, routing, botProfile, telegramSend);
                return true;
            }

            session.ActiveExitOrderId = repair.OrderId;
            session.ActiveExitClientOrderId = SafeText(repair.ClientOrderId, clientOrderId);
            session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(repair.Status);
            session.SellOrderId = repair.OrderId;
            session.SellClientOrderId = SafeText(repair.ClientOrderId, clientOrderId);
            session.SellStatus = session.ActiveExitOrderStatus;
            session.SellPlacedAtUtc = DateTime.UtcNow.ToString("O");
            session.ExitRepairBlocker = "NONE";
            session.ExactBlocker = "NONE";

            if (IsFilledStatus(repair.Status))
            {
                ApplySellFill(session, repair);
                session.SessionStatus = "CLOSED";
                session.SellOrderClassification = "EXIT_ORDER_FILLED_AWAITING_PROOF_EVAL";
                session.ExitLifecycleState = "PROOF_READY_TO_EVALUATE";
                session.ProofHydrationState = "PROOF_READY_TO_EVALUATE";
                session.ProofLifecycleHealth = "PROOF_LIFECYCLE_READY_TO_EVALUATE";
                session.ExactNextAction = "EVALUATE_PROOF";
                this.EmitTradeClose(session, session.CloseReason, paths, routing, botProfile, telegramSend);
                return true;
            }

            session.SessionStatus = "EXIT_PENDING";
            session.SellOrderClassification = "EXIT_ORDER_PENDING";
            session.ExitLifecycleState = "EXIT_ORDER_PENDING";
            session.ProofLifecycleHealth = "PROOF_LIFECYCLE_EXIT_PENDING";
            session.ExactNextAction = "QUERY_EXIT_ORDER";
            return true;
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from SessionStateMachine
        // ------------------------------------------------------------------------------------------------

        private void AdvanceSessionStateMachine(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            ExecutionClientState clientState,
            bool ownerReady,
            bool capitalAdmitted,
            string ownerSymbol,
            CanonicalPaths paths,
            MachineSnapshot snapshot,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            var status = session.SessionStatus ?? "NOT_STARTED";

            switch (status.ToUpperInvariant())
            {
                case "CLOSED":
                    HandleClosed(session);
                    this.HandleNotStarted(session, client, clientState,
                        ownerReady, capitalAdmitted, ownerSymbol, paths, routing, botProfile, telegramSend);
                    break;

                case "NOT_STARTED":
                case "DENIED":
                case "DRY_RUN_ACKNOWLEDGED":
                case "BLOCKED_ON_ONE_EXACT_OWNER":
                    this.HandleNotStarted(session, client, clientState,
                        ownerReady, capitalAdmitted, ownerSymbol, paths, routing, botProfile, telegramSend);
                    break;

                case "ENTRY_PENDING":
                    this.HandleEntryPending(session, client, ownerSymbol, ExecutionParams.GetPrimaryEntryPendingMaxAgeSec(), paths, routing, botProfile, telegramSend);
                    break;

                case "POSITION_ACTIVE":
                    this.HandlePositionActive(session, client, ownerSymbol, paths, routing, botProfile, telegramSend);
                    if (string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase))
                    {
                        this.TryRecoverMissedTelegramCloseDelivery(session, paths, routing, botProfile, telegramSend);
                        this.FinalizeMeasuredWaveIfActive(session);
                        this.PersistLastClosedSession(paths, session, LastClosedPrimaryFile);
                        this.appendEconomicLedgerRuntime.AppendEconomicLedger(paths, session);
                        HandleClosed(session);
                    }
                    break;

                case "EXIT_PENDING":
                    this.HandleExitPending(session, client, ownerSymbol, paths, routing, botProfile, telegramSend);
                    if (string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase))
                    {
                        this.TryRecoverMissedTelegramCloseDelivery(session, paths, routing, botProfile, telegramSend);
                        this.FinalizeMeasuredWaveIfActive(session);
                        this.PersistLastClosedSession(paths, session, LastClosedPrimaryFile);
                        this.appendEconomicLedgerRuntime.AppendEconomicLedger(paths, session);
                        HandleClosed(session);
                    }
                    break;


            }
        }

        private void HandleNotStarted(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            ExecutionClientState clientState,
            bool ownerReady,
            bool capitalAdmitted,
            string ownerSymbol,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            if (session != null)
            {
                session.FinalSideDecision = string.Empty;
                session.SideSelectionVerdict = string.Empty;
                session.SideFullyLoadedComparison = string.Empty;
                session.AllowedOutcomeBundle = string.Empty;
                session.ShortCounterfactualVerdict = string.Empty;
                session.WhyLong = string.Empty;
                session.WhyShort = string.Empty;
                session.WhyNotLong = string.Empty;
                session.WhyNotShort = string.Empty;
                session.RequestedTradeDirection = string.Empty;
                session.BlockedTradeDirection = string.Empty;
                session.SideDecisionChain = string.Empty;
                session.DirectionParityVerdict = string.Empty;
                session.OpenAction = string.Empty;
                session.CloseAction = string.Empty;
                session.PositionSideTruth = string.Empty;
                session.DirectionalLifecycle = string.Empty;
                session.OpenOrderSide = string.Empty;
                session.CloseOrderSide = string.Empty;
                session.SideParityVerdict = string.Empty;
            }

            // Horizon-removal teardown, legacy-engine retirement (operator-approved 2026-07-15 --
            // see architecture design docs). HandleNotStarted is only
            // reached when this primary slot has NO currently-open/pending legacy position (status
            // NOT_STARTED/DENIED/DRY_RUN_ACKNOWLEDGED/BLOCKED_ON_ONE_EXACT_OWNER/CLOSED -- see the
            // AdvanceSessionStateMachine dispatch switch above). Gating here blocks every new legacy
            // entry while leaving HandleEntryPending/HandlePositionActive/HandleExitPending (and the
            // the legacy horizon-optimizer-derived hold/stop timing they use) fully intact for any position that
            // was already open before this flag flipped.
            if (ExecutionParams.GetLegacyHorizonEntryRetired())
            {
                session.SessionStatus = "DENIED";
                session.ExactBlocker = "LEGACY_HORIZON_ENGINE_RETIRED: new entries disabled, EdgeLibrary is the sole live decision source for new positions";
                session.ExactNextAction = "NONE_LEGACY_ENTRY_RETIRED";
                session.OrderIntentVerdict = "ENTRY_BLOCKED_LEGACY_HORIZON_RETIRED";
                return;
            }

            // LEGACY TEARDOWN, STAGE 2 (2026-07-21), site 2 of 3. Everything that stood below this
            // point -- roughly 690 lines of owner admission, candidate selection, budget and route
            // gating, maker pricing and the legacy primary-slot entry placement itself -- was
            // unreachable behind the retirement above, and unreachable by configuration since stage 1
            // made that retirement a const. Deleted for the same reason as the submit choke point:
            // unreachable order-placement code beside a live trading path is a second, untested route
            // to the exchange that any future edit to the guard silently re-arms.
            //
            // Only the NOT_STARTED handler is gone. HandleEntryPending / HandlePositionActive /
            // HandleExitPending below are untouched and must stay: they close positions the legacy
            // engine still has open. Teardown removes ways IN, never ways OUT.
        }

        private void HandlePositionActive(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            string ownerSymbol,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)
        {
            var sym = ownerSymbol ?? session.OwnerSymbol;
            sym = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, sym);
            if (string.IsNullOrWhiteSpace(sym))
            {
                session.ExactBlocker = "SESSION_DENIED_EXACT: owner symbol lost during POSITION_ACTIVE.";
                return;
            }

            decimal dynamicTpPct = 0.25m;
            decimal weakInvThreshold = -0.08m;
            decimal strongInvThreshold = -0.14m;

            decimal dynamicAtrMid = 0m;
            decimal dynamicAtrBid = 0m;
            decimal dynamicAtrAsk = 0m;
            if (Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.TryGetBook(sym, out dynamicAtrBid, out dynamicAtrAsk)
                && dynamicAtrBid > 0m && dynamicAtrAsk > 0m && dynamicAtrBid < dynamicAtrAsk)
            {
                dynamicAtrMid = (dynamicAtrBid + dynamicAtrAsk) / 2m;
            }
            if (dynamicAtrMid <= 0m)
            {
                var book = client.GetBookTicker(sym);
                if (book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m && book.BidPrice < book.AskPrice)
                {
                    dynamicAtrMid = (book.BidPrice + book.AskPrice) / 2m;
                }
            }
            if (dynamicAtrMid <= 0m)
            {
                dynamicAtrMid = session.SellAvgPrice;
            }
            if (dynamicAtrMid <= 0m)
            {
                dynamicAtrMid = session.BuyAvgPrice;
            }

            decimal atrBps = 0m;
            if (dynamicAtrMid > 0m)
            {
                atrBps = Apex.Domains.DecisionKernel.VolatilityEngine.Instance.GetAtrBps(sym, dynamicAtrMid);
                if (atrBps <= 0m)
                {
                    atrBps = Apex.Domains.DecisionKernel.VolatilityEngine.Instance.GetStandardDeviationBps(sym, dynamicAtrMid);
                }
            }
            if (atrBps <= 0m)
            {
                atrBps = 15.0m;
            }

            decimal defaultTp = Math.Max(0.10m, Math.Min(0.50m, (atrBps * 1.5m) / 100m));
            decimal defaultWeakInv = -Math.Max(0.05m, Math.Min(0.20m, (atrBps * 0.8m) / 100m));
            decimal defaultStrongInv = -Math.Max(0.10m, Math.Min(0.30m, (atrBps * 1.2m) / 100m));

            // Run Predictive Exit Kernel if not initialized
            if (string.IsNullOrEmpty(session.PredictiveMarketRegime) || session.PredictiveTargetPrice <= 0m)
            {
                try
                {
                    var branchCandidate = this.LoadBranchCandidate(paths, sym);
                    decimal curBid = dynamicAtrBid, curAsk = dynamicAtrAsk;
                    if (curBid <= 0m || curAsk <= 0m)
                    {
                        var book = client.GetBookTicker(sym);
                        if (book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m)
                        {
                            curBid = book.BidPrice;
                            curAsk = book.AskPrice;
                        }
                        else
                        {
                            curBid = dynamicAtrMid * 0.9995m;
                            curAsk = dynamicAtrMid * 1.0005m;
                        }
                    }

                    var snap = new Apex.Domains.DecisionKernel.CandidateSnapshot();
                    snap.Symbol = sym;
                    string finalSide = session.FinalSideDecision;
                    if (string.IsNullOrEmpty(finalSide) || string.Equals(finalSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    {
                        finalSide = IsShortDirection(session) ? "SHORT" : "LONG";
                    }
                    snap.ExecutableSide = string.Equals(finalSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SELL" : "BUY";
                    snap.Horizon = !string.IsNullOrEmpty(session.ProofOwnerHorizon) ? session.ProofOwnerHorizon : ExecutionParams.GetFallbackHorizonLabel();
                    snap.BookBidPrice = curBid;
                    snap.BookAskPrice = curAsk;
                    snap.EntryLimitPrice = session.BuyAvgPrice > 0m ? session.BuyAvgPrice : dynamicAtrMid;

                    if (branchCandidate != null)
                    {
                        snap.Confidence = (decimal)branchCandidate.Confidence;
                        if (branchCandidate.EntryInvalidationDistancePct > 0)
                        {
                            decimal invDistPct = (decimal)branchCandidate.EntryInvalidationDistancePct;
                            if (string.Equals(snap.ExecutableSide, "BUY", StringComparison.OrdinalIgnoreCase))
                            {
                                snap.InvalidationLevel = snap.EntryLimitPrice * (1m - invDistPct / 100m);
                            }
                            else
                            {
                                snap.InvalidationLevel = snap.EntryLimitPrice * (1m + invDistPct / 100m);
                            }
                        }
                        decimal expectedMovePct = session.ExpectedGrossMovePct > 0m
                            ? session.ExpectedGrossMovePct
                            : (decimal)branchCandidate.ExpectedFullyLoadedExpectancy;
                        if (expectedMovePct > 0m)
                        {
                            if (string.Equals(snap.ExecutableSide, "BUY", StringComparison.OrdinalIgnoreCase))
                            {
                                snap.TargetLevel = snap.EntryLimitPrice * (1m + expectedMovePct / 100m);
                            }
                            else
                            {
                                snap.TargetLevel = snap.EntryLimitPrice * (1m - expectedMovePct / 100m);
                            }
                        }
                    }
                    else
                    {
                        snap.Confidence = 0.5m;
                    }

                    decimal obi = 0m, cvd = 0m;
                    Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.TryGetMicrostructure(sym, out obi, out cvd);
                    snap.OrderBookImbalance = obi;
                    snap.CumulativeVolumeDelta = cvd;

                    var predCard = Apex.Domains.DecisionKernel.TradePredictionCard.CreateFallback(ExecutionParams.GetHoldTimeSecForHorizonLabel(snap.Horizon), ExecutionParams.GetFallbackTpPct());
                    if (predCard != null && predCard.IsValid)
                    {
                        session.PredictiveMarketRegime = predCard.MarketRegime;
                        session.PredictiveTargetPrice = predCard.TargetPrice;
                        session.PredictiveInvalidationPrice = predCard.InvalidationPrice;
                        session.PredictiveTargetDistanceBps = predCard.TargetDistanceBps;
                        session.PredictiveInvalidationDistanceBps = predCard.InvalidationDistanceBps;
                        session.PredictiveRiskRewardRatio = predCard.RiskRewardRatio;
                        session.PredictiveMaxHoldSec = predCard.PredictedMaxHoldSec;
                        session.PredictiveTimeToTargetSec = predCard.PredictedTimeToTargetSec;
                        session.PredictiveStallCheckSec = predCard.StallCheckTimeSec;
                        session.PredictiveStallThresholdBps = predCard.StallThresholdBps;
                        session.PredictiveTrailingArmBps = predCard.TrailingArmBps;
                        session.PredictiveTrailingRetainRatio = predCard.TrailingRetainRatio;
                        session.PredictiveDynamicTpPct = predCard.DynamicTpPct;
                        session.PredictiveDynamicSlPct = predCard.DynamicSlPct;
                        session.Tp1Pct = predCard.Tp1Pct;
                        session.Tp2Pct = predCard.Tp2Pct;
                        session.Tp3Pct = predCard.Tp3Pct;
                        session.PredictiveAtrBps = predCard.AtrBps;
                        session.PredictiveQuality = predCard.PredictionQuality;
                        session.PredictiveExitSource = predCard.Source;
                    }
                }
                catch { /* non-blocking */ }
            }

            dynamicTpPct = session.PredictiveDynamicTpPct > 0m ? session.PredictiveDynamicTpPct : defaultTp;
            weakInvThreshold = session.PredictiveDynamicSlPct < 0m ? session.PredictiveDynamicSlPct : defaultWeakInv;
            strongInvThreshold = session.PredictiveDynamicSlPct < 0m ? session.PredictiveDynamicSlPct * 1.5m : defaultStrongInv;

            try
            {
                var policyPath = System.IO.Path.Combine(paths.RuntimeLiveRoot, "runtime_policy_state.json");
                var policyForInv = this.store.ReadJson(policyPath, (RuntimePolicyState)null);
                if (policyForInv != null && policyForInv.InvalidationThresholdTuned)
                {
                    weakInvThreshold = -(decimal)policyForInv.InvalidationWeakContextThreshold * 100m;
                    strongInvThreshold = -(decimal)policyForInv.InvalidationStrongContextThreshold * 100m;
                }
            }
            catch { /* non-blocking */ }

            decimal loopBid = 0m;
            decimal loopAsk = 0m;
            if (Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.TryGetBook(sym, out loopBid, out loopAsk)
                && loopBid > 0m && loopAsk > 0m && loopBid < loopAsk)
            {
                // OK
            }
            else
            {
                var loopBook = client.GetBookTicker(sym);
                if (loopBook != null && loopBook.Success && loopBook.BidPrice > 0m && loopBook.AskPrice > 0m)
                {
                    loopBid = loopBook.BidPrice;
                    loopAsk = loopBook.AskPrice;
                }
                else
                {
                    loopBid = dynamicAtrMid * 0.9995m;
                    loopAsk = dynamicAtrMid * 1.0005m;
                }
            }

            decimal loopMid = (loopBid + loopAsk) * 0.5m;
            decimal loopSpreadBps = loopMid > 0m ? ((loopAsk - loopBid) / loopMid) * 10000m : 0m;
            decimal loopTickSize = ParseDecimal(FirstNonNone(ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "tick_size"), "0"), 0m);
            if (loopTickSize <= 0m)
            {
                loopTickSize = BuildExactTestnetTickSize(client, sym);
            }
            if (loopTickSize <= 0m)
            {
                loopTickSize = 0.0001m;
            }
            decimal loopTickPct = loopMid > 0m ? (loopTickSize / loopMid) * 100m : 0.0001m;
            decimal loopSpreadPct = (loopSpreadBps / 100m) * 1.50m;
            decimal loopSlFloorPct = Math.Max(loopSpreadPct, loopTickPct);

            if (weakInvThreshold > -loopSlFloorPct)
            {
                weakInvThreshold = -loopSlFloorPct;
            }
            if (strongInvThreshold > -loopSlFloorPct)
            {
                strongInvThreshold = -loopSlFloorPct;
            }

            if (TryRepairStaleExitOrder(session, client, sym, paths, routing, botProfile, telegramSend))
                return;

            // Check hold time
            DateTime buyFilled;
            if (!DateTime.TryParse(session.BuyFilledAtUtc, null,
                System.Globalization.DateTimeStyles.RoundtripKind, out buyFilled))
            {
                // No fill time recorded - use session start
                if (!DateTime.TryParse(session.SessionStartedAtUtc, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out buyFilled))
                {
                    buyFilled = DateTime.UtcNow.AddSeconds(-ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon) - 1); // force exit
                }
            }

            var heldSeconds = (DateTime.UtcNow - buyFilled).TotalSeconds;

            // HOLD-INTELLIGENCE LAW: regime-aware effective hold time (INTELLIGENCE ASCENSION).
            // Analytics: ranging+weak-regime contexts produce HTELossRate=72.8% with full 900s hold.
            // rfFit < 0.65 (weak-moderate regime): use 600s hold (2/3 of full). Strong regime: full 900s.
            var effectiveHoldTimeSec = session.PredictiveMaxHoldSec > 0
                ? session.PredictiveMaxHoldSec
                : ((session.EntryRegimeFamilyFit < 0.65) ? ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon) / 2 : ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon));

            // CHANGE 113: WEAK_EXIT_TIMEOUT_REDUCTION_LAW - cut dynamic exit gate to 60s for WEAK entries.
            // WEAK EIS class = low intelligence score, high HTE risk. No advantage in holding 120s
            // before allowing DYNAMIC_EXIT; cut gate in half so DYNAMIC_EXIT fires sooner on WEAK trades.
            int effectiveDynamicExitGateSec = string.Equals(session.EntryEisClass, "WEAK", StringComparison.Ordinal)
                ? ExecutionParams.GetMinHoldBeforeDynamicExitSec() / 2
                : ExecutionParams.GetMinHoldBeforeDynamicExitSec();

            if (heldSeconds < effectiveHoldTimeSec)
            {
                // Still holding - update mark-to-market (best effort, non-blocking)
                this.UpdateUnrealizedPnl(session, client, sym);

                // CHANGE 73: TRAILING_CAPTURE_RESURRECTION_LAW - track true peak from trade entry.
                // Root cause of TRAILING_CAPTURE_DEAD: true peak often occurs in first 120s, BEFORE the
                // MinHoldBeforeDynamicExitSec gate. Peak was only tracked inside the gate, missing the
                // early peak entirely. Fix: peak tracking is now unconditional on every cycle.
                // Exit check (trailing stop fire) remains gated to prevent premature exits.
                var unrealizedForPeakC73 = ComputeCurrentUnrealizedPct(session);
                if (unrealizedForPeakC73 > session.PeakFavorableUnrealizedPct)
                    session.PeakFavorableUnrealizedPct = unrealizedForPeakC73;

                // Split exits (3-stage TP checks)
                decimal tp1Pct = session.Tp1Pct;
                if (tp1Pct <= 0m)
                {
                    decimal atrBpsForTp = 0m;
                    decimal midForTp1 = 0m;
                    if (session.BookBidPrice > 0m && session.BookAskPrice > 0m)
                        midForTp1 = (session.BookBidPrice + session.BookAskPrice) / 2m;
                    if (midForTp1 > 0m)
                    {
                        atrBpsForTp = Apex.Domains.DecisionKernel.VolatilityEngine.Instance.GetAtrBps(session.OwnerSymbol, midForTp1);
                    }
                    if (atrBpsForTp > 0m)
                    {
                        tp1Pct = atrBpsForTp / 100m;
                    }
                }

                decimal tp2Pct = session.Tp2Pct > 0m ? session.Tp2Pct : tp1Pct * 2m;
                decimal tp3Pct = session.Tp3Pct > 0m ? session.Tp3Pct : dynamicTpPct;

                var unrealizedPct = ComputeCurrentUnrealizedPct(session);

                decimal stepSize = 0.001m;
                string stepStr = ExtractDelimitedValue(session.RiskSizingTruth, "step_size");
                decimal parsedStep = 0m;
                if (!string.IsNullOrEmpty(stepStr) && decimal.TryParse(stepStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsedStep))
                {
                    stepSize = parsedStep;
                }

                if (!session.Tp1Fired)
                {
                    if (tp1Pct > 0m && unrealizedPct >= tp1Pct)
                    {
                        session.Tp1Fired = true;

                        decimal positionAmt = 0m;
                        try
                        {
                            var livePosition = client.GetFuturesPosition(sym);
                            if (livePosition != null && livePosition.HasOpenPosition)
                                positionAmt = Math.Abs(livePosition.PositionAmt);
                        }
                        catch {}
                        if (positionAmt <= 0m)
                        {
                            positionAmt = session.BuyExecutedQty;
                        }

                        decimal partialQty = session.BuyExecutedQty * 0.30m;
                        if (partialQty > positionAmt)
                        {
                            partialQty = positionAmt;
                        }

                        if (stepSize > 0m)
                        {
                            partialQty = Math.Floor(partialQty / stepSize) * stepSize;
                        }
                        else
                        {
                            partialQty = Math.Round(partialQty, 3);
                        }

                        if (partialQty > 0m)
                        {
                            session.ExitFamilySummary = string.Format("TP1_SPLIT:FIRED(unr={0}%>=tp1={1}%)", unrealizedPct.ToString("F3"), tp1Pct.ToString("F3"));
                            this.PlacePrimaryExitOrder(session, client, sym, "TP1_SPLIT_EXIT", paths, routing, botProfile, telegramSend, partialQty);
                            return;
                        }
                    }
                }
                else if (!session.Tp2Fired)
                {
                    if (tp2Pct > 0m && unrealizedPct >= tp2Pct)
                    {
                        session.Tp2Fired = true;

                        decimal positionAmt = 0m;
                        try
                        {
                            var livePosition = client.GetFuturesPosition(sym);
                            if (livePosition != null && livePosition.HasOpenPosition)
                                positionAmt = Math.Abs(livePosition.PositionAmt);
                        }
                        catch {}
                        if (positionAmt <= 0m)
                        {
                            positionAmt = session.BuyExecutedQty;
                        }

                        decimal partialQty = session.BuyExecutedQty * 0.40m;
                        if (partialQty > positionAmt)
                        {
                            partialQty = positionAmt;
                        }

                        if (stepSize > 0m)
                        {
                            partialQty = Math.Floor(partialQty / stepSize) * stepSize;
                        }
                        else
                        {
                            partialQty = Math.Round(partialQty, 3);
                        }

                        if (partialQty > 0m)
                        {
                            session.ExitFamilySummary = string.Format("TP2_SPLIT:FIRED(unr={0}%>=tp2={1}%)", unrealizedPct.ToString("F3"), tp2Pct.ToString("F3"));
                            this.PlacePrimaryExitOrder(session, client, sym, "TP2_SPLIT_EXIT", paths, routing, botProfile, telegramSend, partialQty);
                            return;
                        }
                    }
                }

                if (session.Tp1Fired && session.Tp2Fired && heldSeconds >= ExecutionParams.GetMinHoldBeforeDynamicExitSec() && session.PeakFavorableUnrealizedPct >= Math.Max(CaptureDecayArmPct, session.Tp3Pct * 0.30m))
                {
                    decimal earlyRetainRatio = session.PeakFavorableUnrealizedPct > 0m
                        ? unrealizedForPeakC73 / session.PeakFavorableUnrealizedPct
                        : 0m;
                    session.CaptureGivebackPct = Math.Round(session.PeakFavorableUnrealizedPct - unrealizedForPeakC73, 4);
                    session.CaptureDecayVerdict = earlyRetainRatio < CaptureDecayRetainPct
                        ? "CAPTURE_DECAY_DETECTED"
                        : "CAPTURE_HEALTHY";
                    session.MicroTrailingVerdict = "MICRO_TRAILING_ARMED_EARLY: peak="
                        + session.PeakFavorableUnrealizedPct.ToString("F3")
                        + "% retain=" + earlyRetainRatio.ToString("F3");
                    if (unrealizedForPeakC73 > 0m && earlyRetainRatio < CaptureDecayRetainPct)
                    {
                        session.ExitFamilySummary = string.Format(
                            "MICRO_TRAILING:FIRED_EARLY(peak={0}%,cur={1}%,retain={2})|HTE:BLOCKED",
                            session.PeakFavorableUnrealizedPct.ToString("F3"),
                            unrealizedForPeakC73.ToString("F3"),
                            earlyRetainRatio.ToString("F3"));
                        session.HteAlternativeVerdict = "HTE_BLOCKED_BY_EARLY_CAPTURE_DECAY_EXIT";
                        session.WhyHte = "NOT_USED_EARLY_CAPTURE_DECAY_EXIT_WAS_BETTER";
                        session.WhyNotCaptureExit = "CAPTURE_EXIT_FIRED_BEFORE_DYNAMIC_OR_HTE";
                        this.PlacePrimaryExitOrder(session, client, sym, "TRAILING_STOP_EXIT", paths, routing, botProfile, telegramSend);
                        return;
                    }
                    session.WhyNotCaptureExit = "EARLY_CAPTURE_NOT_DECAYED_ENOUGH: retain="
                        + earlyRetainRatio.ToString("F3")
                        + " threshold=" + CaptureDecayRetainPct.ToString("F3");
                }

                // PROFIT-CONFIRMATION GATE (runtime eradication -- KILL_NOW verdict applied):
                // DYNAMIC_EXIT_SIGNAL fires ONLY when position is profitable.
                // Stop-loss early exit KILLED: 13 trades avg -0.60 USDT each = 9.17 USDT EV damage.
                // Mean-reversion law: losing positions hold to invalidation-first or effective timeout.
                if (heldSeconds >= effectiveDynamicExitGateSec)
                {
                    unrealizedPct = ComputeCurrentUnrealizedPct(session);

                    if (session.Tp1Fired && session.Tp2Fired)
                    {
                        decimal effectiveCaptureDecayArm = Math.Max(CaptureDecayArmPct, tp3Pct * 0.30m);
                        if (session.PeakFavorableUnrealizedPct >= effectiveCaptureDecayArm)
                        {
                            session.CaptureGivebackPct = Math.Round(session.PeakFavorableUnrealizedPct - unrealizedPct, 4);
                            decimal retainRatio = session.PeakFavorableUnrealizedPct > 0m
                                ? unrealizedPct / session.PeakFavorableUnrealizedPct
                                : 0m;
                            session.CaptureDecayVerdict = retainRatio < CaptureDecayRetainPct
                                ? "CAPTURE_DECAY_DETECTED"
                                : "CAPTURE_HEALTHY";
                            session.MicroTrailingVerdict = "MICRO_TRAILING_ARMED: peak="
                                + session.PeakFavorableUnrealizedPct.ToString("F3")
                                + "% retain=" + retainRatio.ToString("F3");
                            if (heldSeconds >= ExecutionParams.GetMinHoldBeforeDynamicExitSec()
                                && unrealizedPct > 0m
                                && retainRatio < CaptureDecayRetainPct)
                            {
                                session.ExitFamilySummary = string.Format(
                                    "MICRO_TRAILING:FIRED(peak={0}%,cur={1}%,retain={2})|HTE:BLOCKED",
                                    session.PeakFavorableUnrealizedPct.ToString("F3"),
                                    unrealizedPct.ToString("F3"),
                                    retainRatio.ToString("F3"));
                                session.HteAlternativeVerdict = "HTE_BLOCKED_BY_CAPTURE_DECAY_EXIT";
                                session.WhyHte = "NOT_USED_CAPTURE_DECAY_EXIT_WAS_BETTER";
                                session.WhyNotCaptureExit = "CAPTURE_EXIT_FIRED_BEFORE_HTE";
                                this.PlacePrimaryExitOrder(session, client, sym, "TRAILING_STOP_EXIT", paths, routing, botProfile, telegramSend);
                                return;
                            }
                            session.WhyNotCaptureExit = "CAPTURE_NOT_DECAYED_ENOUGH: retain="
                                + retainRatio.ToString("F3")
                                + " threshold=" + CaptureDecayRetainPct.ToString("F3");
                        }
                        else
                        {
                            session.CaptureDecayVerdict = "CAPTURE_DECAY_NOT_ARMED";
                            session.MicroTrailingVerdict = "MICRO_TRAILING_NOT_ARMED: peak="
                                + session.PeakFavorableUnrealizedPct.ToString("F3")
                                + "% arm=" + effectiveCaptureDecayArm.ToString("F3") + "%";
                            session.WhyNotCaptureExit = "CAPTURE_PEAK_BELOW_MICRO_TRAILING_ARM";
                        }

                        // TRAILING CAPTURE STOP (INTELLIGENCE ASCENSION -- TRAILING_CAPTURE_RECOVERY law):
                        // Never give back >50% of peak profit.
                        // CHANGE 7: Reduced arm from 0.60->0.20 (0.15%->0.05%).
                        // CHANGE 73: Peak tracking moved above this gate. PeakFavorableUnrealizedPct now
                        // reflects the true peak since trade entry, not just since MinHoldBeforeDynamicExitSec.
                        decimal TrailingStopArmPct = session.PredictiveTrailingArmBps > 0m
                            ? session.PredictiveTrailingArmBps / 100m
                            : tp3Pct * 0.50m; // dynamicTpPct * 0.50 fallback
                        // CHANGE 78: TRAILING_STOP_LIVE_FIRE_LAW - fire when current drops below 65% of peak.
                        // CHANGE 90: TRAILING_STOP_TIGHTER_CAPTURE_LAW - tighten from 65% to 75% of peak.
                        // Root cause of 0 fires: 50% giveback threshold too narrow for 5-second polling gap.
                        // At 65% giveback: fire zone expands to 0%-0.052% - catches more retracement events.
                        // At 75% giveback: fire zone expands to 0%-0.060% - fires at 25% peak retracement,
                        // capturing profits earlier before HOLD_TIME_ELAPSED can claim the trade.
                        // Evidence: AAVExDYNAMIC_EXIT_SIGNAL peak=0.85% closed at 0.73% - trailing should fire first.

                        // CHANGE 108: TRAILING_STOP_DIAGNOSTICS_LAW - update diagnostic fields every cycle
                        decimal trailingRetain = session.PredictiveTrailingRetainRatio > 0m ? session.PredictiveTrailingRetainRatio : 0.50m;
                        session.TrailingStopArmPct = TrailingStopArmPct;
                        session.TrailingStopFirePct = trailingRetain; // 75% of peak retained (fire when < 75%)
                        session.TrailingStopLastPeakPct = session.PeakFavorableUnrealizedPct;
                        bool nowArmed = session.PeakFavorableUnrealizedPct >= TrailingStopArmPct;
                        if (nowArmed)
                        {
                            session.TrailingStopArmed = true;
                            session.TrailingStopCyclesArmed++;
                        }
                        else
                        {
                            session.TrailingStopArmed = false;
                        }

                        // CHANGE 105: EXIT_BATTLE_LOG_LAW - track trailing arm status each cycle
                        if (nowArmed)
                        {
                            session.TrailingStopArmStatus = string.Format(
                                "ARMED: peak={0}% stop={1}%",
                                session.PeakFavorableUnrealizedPct.ToString("F3"),
                                (session.PeakFavorableUnrealizedPct * trailingRetain).ToString("F3"));
                        }
                        else
                        {
                            session.TrailingStopArmStatus = string.Format(
                                "NOT_ARMED: peak={0}% < {1}% min",
                                session.PeakFavorableUnrealizedPct.ToString("F3"),
                                TrailingStopArmPct.ToString("F3"));
                        }

                        if (session.PeakFavorableUnrealizedPct >= TrailingStopArmPct
                            && unrealizedPct < session.PeakFavorableUnrealizedPct * trailingRetain)
                        {
                            // CHANGE 105: build exit family summary before firing
                            session.ExitFamilySummary = string.Format(
                                "TRAILING:FIRED(peak={0}%,cur={1}%,stop={2}%)",
                                session.PeakFavorableUnrealizedPct.ToString("F3"),
                                unrealizedPct.ToString("F3"),
                                (session.PeakFavorableUnrealizedPct * trailingRetain).ToString("F3"));
                            session.HteAlternativeVerdict = "HTE_BLOCKED_BY_TRAILING_CAPTURE";
                            session.WhyHte = "NOT_USED_TRAILING_CAPTURE_WAS_BETTER";
                            this.PlacePrimaryExitOrder(session, client, sym, "TRAILING_STOP_EXIT", paths, routing, botProfile, telegramSend);
                            return;
                        }
                        decimal expectedMovePctForForecast = session.ExpectedGrossMovePct > 0m
                            ? session.ExpectedGrossMovePct
                            : 0m;
                        decimal forecastCaptureRatio = expectedMovePctForForecast > 0m
                            ? session.PeakFavorableUnrealizedPct / expectedMovePctForForecast
                            : 1m;
                        if (unrealizedPct >= tp3Pct
                            && expectedMovePctForForecast > 0m
                            && forecastCaptureRatio <= ForecastMissExitPct)
                        {
                            session.ExpectedMoveStallVerdict = "EXPECTED_MOVE_STALL_DETECTED";
                            session.WhyNotForecastExit = "FORECAST_EXIT_FIRED: peak_vs_expected="
                                + forecastCaptureRatio.ToString("F3")
                                + " threshold=" + ForecastMissExitPct.ToString("F3");
                            session.ExitFamilySummary = string.Format(
                                "FORECAST_STALL:FIRED(peak={0}%,expected={1}%,ratio={2})|DYNAMIC:FIRED|HTE:BLOCKED",
                                session.PeakFavorableUnrealizedPct.ToString("F3"),
                                expectedMovePctForForecast.ToString("F3"),
                                forecastCaptureRatio.ToString("F3"));
                            session.HteAlternativeVerdict = "HTE_BLOCKED_BY_FORECAST_STALL_PROFIT_EXIT";
                            session.WhyHte = "NOT_USED_FORECAST_STALL_DYNAMIC_PROFIT_WAS_BETTER";
                            this.PlacePrimaryExitOrder(session, client, sym, "DYNAMIC_EXIT_SIGNAL", paths, routing, botProfile, telegramSend);
                            return;
                        }
                        session.ExpectedMoveStallVerdict = expectedMovePctForForecast > 0m
                            ? "EXPECTED_MOVE_STALL_NOT_TRIGGERED"
                            : "EXPECTED_MOVE_STALL_UNAVAILABLE";
                        session.WhyNotForecastExit = expectedMovePctForForecast > 0m
                            ? "FORECAST_EXIT_NOT_TRIGGERED: peak_vs_expected=" + forecastCaptureRatio.ToString("F3")
                            : "FORECAST_EXIT_NOT_TRIGGERED_EXPECTED_MOVE_UNAVAILABLE";
                        // Take-profit only -- exit early exclusively when position is at profit.
                        if (unrealizedPct >= tp3Pct)
                        {
                            // CHANGE 105: build exit family summary before firing
                            session.ExitFamilySummary = string.Format(
                                "TRAILING:NOT_ARMED|DYNAMIC:FIRED(unr={0}%>=tp={1}%)",
                                unrealizedPct.ToString("F3"), tp3Pct.ToString("F3"));
                            session.HteAlternativeVerdict = "HTE_BLOCKED_BY_DYNAMIC_PROFIT";
                            session.WhyHte = "NOT_USED_DYNAMIC_PROFIT_WAS_BETTER";
                            this.PlacePrimaryExitOrder(session, client, sym, "DYNAMIC_EXIT_SIGNAL", paths, routing, botProfile, telegramSend);
                            return;
                        }
                    }

                    // INVALIDATION-FIRST LAW (weak entry context, tight threshold):
                    // Analytics: InvalidationDominantExpectancy=+0.1993 vs generic timeout=-0.0307 (+0.23/trade gain).
                    // Gate: (rfFit<0.60 OR vfFit<0.50) AND price moved >threshold% against entry.
                    // HTE_DEATH_LAW: thresholds are tuned by IntelligenceAscension and published in
                    // runtime_policy_state.json (InvalidationWeakContextThreshold / InvalidationStrongContextThreshold).
                    // Read live-tuned values: 47% of trades where invalidation should have won ? tighter gate.
                    if ((session.EntryRegimeFamilyFit < 0.55 || session.EntryVolatilityFit < 0.50)
                        && unrealizedPct < weakInvThreshold)
                    {
                        // CHANGE 105: exit battle log for INVALIDATION_EXIT (weak context)
                        session.ExitFamilySummary = string.Format(
                            "TRAILING:{0}|DYNAMIC:NO|INV_WEAK:FIRED(unr={1}%<thr={2}%)",
                            session.TrailingStopArmed ? "ARMED" : "NOT_ARMED",
                            unrealizedPct.ToString("F3"), weakInvThreshold.ToString("F3"));
                        session.HteAlternativeVerdict = "HTE_BLOCKED_BY_INVALIDATION";
                        session.WhyHte = "NOT_USED_INVALIDATION_WAS_BETTER";
                        this.PlacePrimaryExitOrder(session, client, sym, "INVALIDATION_EXIT", paths, routing, botProfile, telegramSend);
                        return;
                    }

                    // INVALIDATION-FIRST LAW (strong entry context, wider threshold -- INTELLIGENCE ASCENSION):
                    // Strong entry (rfFit>=0.55 AND vfFit>=0.50) gets live-tuned threshold for brief retracements.
                    // Analytics: HTEAvgLoss=-0.58 USDT, HTELossRate=72.8% -- mean-reversion NOT systematic.
                    if (session.EntryRegimeFamilyFit >= 0.55 && session.EntryVolatilityFit >= 0.50
                        && unrealizedPct < strongInvThreshold)
                    {
                        // CHANGE 105: exit battle log for INVALIDATION_EXIT (strong context)
                        session.ExitFamilySummary = string.Format(
                            "TRAILING:{0}|DYNAMIC:NO|INV_WEAK:NO|INV_STR:FIRED(unr={1}%<thr={2}%)",
                            session.TrailingStopArmed ? "ARMED" : "NOT_ARMED",
                            unrealizedPct.ToString("F3"), strongInvThreshold.ToString("F3"));
                        session.HteAlternativeVerdict = "HTE_BLOCKED_BY_INVALIDATION";
                        session.WhyHte = "NOT_USED_INVALIDATION_WAS_BETTER";
                        this.PlacePrimaryExitOrder(session, client, sym, "INVALIDATION_EXIT", paths, routing, botProfile, telegramSend);
                        return;
                    }

                    // PRIMARY_MIDPOINT_CUT_LAW (HTE_DEATH): at PrimaryMidpointCutSec, exit if not profitable.
                    // COST_RESISTANCE: flat/losing positions held beyond 3 min generate only time-decay losses.
                    // Consistent with secondary midpoint cut (SecondaryMidpointCutSec=240s).
                    int horizonHold = ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon);
                    int defaultStallSec = ExecutionParams.GetMidpointCutSecForHorizonLabel(session.ProofOwnerHorizon);
                    int stallSec = session.PredictiveStallCheckSec > 0 ? session.PredictiveStallCheckSec : defaultStallSec;
                    if (stallSec < horizonHold / 2)
                    {
                        stallSec = horizonHold / 2;
                    }
                    decimal defaultStallThresholdPct = Math.Max(PrimaryMidpointCutThresholdPct, session.ExpectedGrossMovePct * 0.10m);
                    decimal stallThresholdPct = session.PredictiveStallCheckSec > 0
                        ? Math.Max(session.PredictiveStallThresholdBps / 100m, defaultStallThresholdPct)
                        : defaultStallThresholdPct;

                    if (heldSeconds >= stallSec && unrealizedPct <= stallThresholdPct)
                    {
                        // CHANGE 105: exit battle log for PRIMARY_MIDPOINT_CUT
                        session.ExitFamilySummary = string.Format(
                            "TRAILING:{0}|DYNAMIC:NO|INV:NO|MID:FIRED(hold={1}s,unr={2}%)",
                            session.TrailingStopArmed ? "ARMED" : "NOT_ARMED",
                            ((int)heldSeconds).ToString(), unrealizedPct.ToString("F3"));
                        session.HteAlternativeVerdict = "HTE_BLOCKED_BY_MIDPOINT";
                        session.WhyHte = "NOT_USED_MIDPOINT_CUT_WAS_BETTER";
                        this.PlacePrimaryExitOrder(session, client, sym, "PRIMARY_MIDPOINT_CUT", paths, routing, botProfile, telegramSend);
                        return;
                    }
                }

                session.ExactBlocker = string.Empty;
                return;
            }

            // INVALIDATION_SUPREMACY_LAW at HTE boundary (CYCLE-TIMING MISS FIX):
            // The in-hold-window invalidation check runs once per service cycle (~5s).
            // A sharp adverse move can push the position below the invalidation threshold
            // in the FINAL cycle (at or after effectiveHoldTimeSec). Without this check,
            // the code jumps directly to HTE - hiding the real cause (invalidation-worthy
            // adverse excursion). Fix: before any HTE exit, refresh price and check
            // invalidation one final time. Addresses TopExitDestroyer=HTE_OVER_INVALIDATION
            // and InvalidationFirstImprovementCount=73/117 (62% of trades).
            if (heldSeconds >= effectiveDynamicExitGateSec)
            {
                this.UpdateUnrealizedPnl(session, client, sym);
                var hteUnrPct = ComputeCurrentUnrealizedPct(session);
                decimal hteWeakInv = weakInvThreshold;
                decimal hteStrongInv = strongInvThreshold;

                decimal tp3Pct = session.Tp3Pct > 0m ? session.Tp3Pct : dynamicTpPct;

                if ((session.EntryRegimeFamilyFit < 0.55 || session.EntryVolatilityFit < 0.50)
                    && hteUnrPct < hteWeakInv)
                {
                    // CHANGE 105: exit battle log for boundary INVALIDATION_EXIT
                    session.ExitFamilySummary = string.Format(
                        "TRAILING:{0}|DYNAMIC:NO|INV_WEAK:FIRED_BOUNDARY(unr={1}%)|INV_STR:N/A|MID:NO|HTE:BLOCKED",
                        session.TrailingStopArmed ? "ARMED" : "NOT_ARMED",
                        hteUnrPct.ToString("F3"));
                    session.HteAlternativeVerdict = "HTE_BLOCKED_BY_BOUNDARY_INVALIDATION";
                    session.WhyHte = "NOT_USED_BOUNDARY_INVALIDATION_WAS_BETTER";
                    this.PlacePrimaryExitOrder(session, client, sym, "INVALIDATION_EXIT", paths, routing, botProfile, telegramSend);
                    return;
                }
                if (session.EntryRegimeFamilyFit >= 0.55 && session.EntryVolatilityFit >= 0.50
                    && hteUnrPct < hteStrongInv)
                {
                    // CHANGE 105: exit battle log for boundary INVALIDATION_EXIT (strong context)
                    session.ExitFamilySummary = string.Format(
                        "TRAILING:{0}|DYNAMIC:NO|INV_WEAK:NO|INV_STR:FIRED_BOUNDARY(unr={1}%)|MID:NO|HTE:BLOCKED",
                        session.TrailingStopArmed ? "ARMED" : "NOT_ARMED",
                        hteUnrPct.ToString("F3"));
                    session.HteAlternativeVerdict = "HTE_BLOCKED_BY_BOUNDARY_INVALIDATION";
                    session.WhyHte = "NOT_USED_BOUNDARY_INVALIDATION_WAS_BETTER";
                    this.PlacePrimaryExitOrder(session, client, sym, "INVALIDATION_EXIT", paths, routing, botProfile, telegramSend);
                    return;
                }
                if (session.Tp1Fired && session.Tp2Fired && session.TrailingStopArmed && session.PeakFavorableUnrealizedPct > 0m)
                {
                    decimal captureRatio = hteUnrPct / session.PeakFavorableUnrealizedPct;
                    if (hteUnrPct > 0m && captureRatio < 0.80m)
                    {
                        session.ExitFamilySummary = string.Format(
                            "TRAILING:FIRED_BOUNDARY_CAPTURE(peak={0}%,cur={1}%,capture={2})|DYNAMIC:NO|INV:NO|MID:NO|HTE:BLOCKED",
                            session.PeakFavorableUnrealizedPct.ToString("F3"),
                            hteUnrPct.ToString("F3"),
                            captureRatio.ToString("F3"));
                        session.HteAlternativeVerdict = "HTE_BLOCKED_BY_BOUNDARY_TRAILING_CAPTURE";
                        session.WhyHte = "NOT_USED_TRAILING_CAPTURE_WAS_BETTER_AT_TIMEOUT_BOUNDARY";
                        this.PlacePrimaryExitOrder(session, client, sym, "TRAILING_STOP_EXIT", paths, routing, botProfile, telegramSend);
                        return;
                    }
                    session.WhyNotTrailing = "TRAILING_CAPTURE_HEALTHY_AT_BOUNDARY: peak="
                        + session.PeakFavorableUnrealizedPct.ToString("F3")
                        + "% current=" + hteUnrPct.ToString("F3") + "%";
                }
                else
                {
                    session.WhyNotTrailing = "TRAILING_NOT_ARMED_AT_TIMEOUT_BOUNDARY";
                }
                session.WhyNotInvalidation = "UNREALIZED_ABOVE_INVALIDATION_THRESHOLDS: current="
                    + hteUnrPct.ToString("F3")
                    + "% weak_thr=" + hteWeakInv.ToString("F3")
                    + "% strong_thr=" + hteStrongInv.ToString("F3") + "%";
                session.WhyNotDynamicExit = hteUnrPct >= tp3Pct
                    ? "DYNAMIC_EXIT_WOULD_HAVE_FIRED_BUT_TIMEOUT_BOUNDARY_REACHED"
                    : "UNREALIZED_BELOW_DYNAMIC_PROFIT_GATE: current=" + hteUnrPct.ToString("F3")
                        + "% tp=" + tp3Pct.ToString("F3") + "%";
            }

            // Hold time elapsed -- place SELL (no invalidation threshold breached at boundary)
            // CHANGE 105: exit battle log for HOLD_TIME_ELAPSED
            session.ExitFamilySummary = string.Format(
                "TRAILING:{0}|DYNAMIC:NO|INV:NO|MID:NO|HTE:FIRED(hold={1}s)",
                session.TrailingStopArmed ? "ARMED" : "NOT_ARMED",
                ((int)heldSeconds).ToString());
            session.WhyHte = "HTE_LAST_RESORT_AFTER_TRAILING_INVALIDATION_DYNAMIC_AND_MIDPOINT_CHECKS";
            session.HteAlternativeVerdict = "HTE_LAST_RESORT_ALLOWED";
            this.PlacePrimaryExitOrder(session, client, sym, "HOLD_TIME_ELAPSED", paths, routing, botProfile, telegramSend);
        }

        private BranchCandidate LoadBranchCandidate(CanonicalPaths paths, string symbol)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(symbol)) return null;
                var queuePath = System.IO.Path.Combine(paths.RuntimeDiscoveryRoot, "candidate_queue.json");
                if (!System.IO.File.Exists(queuePath)) return null;
                var candidates = this.store.ReadJson(queuePath, new List<BranchCandidate>());
                if (candidates == null || candidates.Count == 0) return null;
                return candidates.Find(c => c.Alive && string.Equals(c.Symbol, symbol, System.StringComparison.OrdinalIgnoreCase))
                    ?? candidates.Find(c => string.Equals(c.Symbol, symbol, System.StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return null;
            }
        }

        private static void MarkStaleExitRepairBlocked(ExecutionSessionState session, string blocker)
        {
            string safe = SafeText(blocker, "FIX_EXACT_BLOCKER");
            if (string.Equals(safe, "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase))
            {
                session.SessionStatus = "CLOSED";
                session.ExitLifecycleState = "PROOF_READY_TO_EVALUATE";
                session.ProofHydrationState = "PROOF_READY_TO_EVALUATE";
                session.ProofLifecycleHealth = "PROOF_LIFECYCLE_READY_TO_EVALUATE";
                session.ExactBlocker = "NONE";
                session.ExactNextAction = "EVALUATE_PROOF";
                return;
            }
            session.ExitRepairBlocker = safe;
            session.ExitLifecycleState = "EXIT_ORDER_STALE_NOT_ACTIVE";
            session.SellOrderClassification = "EXIT_ORDER_STALE_NOT_ACTIVE";
            session.ProofLifecycleHealth = "PROOF_LIFECYCLE_REPAIR_REQUIRED";
            session.ExactBlocker = safe;
            session.ExactNextAction = string.Equals(safe, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase) ? "REPAIR_STALE_EXIT_ORDER" : "FIX_EXACT_BLOCKER";
            session.ActiveExitOrderId = 0L;
            session.ActiveExitClientOrderId = "NONE";
            session.ActiveExitOrderStatus = "NONE";
        }
    }
}
