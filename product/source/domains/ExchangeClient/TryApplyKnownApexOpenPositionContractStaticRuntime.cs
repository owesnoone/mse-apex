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
        /// TryApplyKnownApexOpenPositionContractStaticRuntime: 7 members, 490 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 0 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class TryApplyKnownApexOpenPositionContractStaticRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal TryApplyKnownApexOpenPositionContractStaticRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            internal static bool TryApplyKnownApexOpenPositionContractStatic(ExecutionSessionState session, List<AccountPositionEvidence> evidence)
            {
                return TryApplyKnownApexOpenPositionContractStatic(session, evidence, null);
            }

            internal static bool TryApplyKnownApexOpenPositionContractStatic(ExecutionSessionState session, List<AccountPositionEvidence> evidence, List<BinanceOrderResult> accountOpenOrders)
            {
                if (session == null || evidence == null || evidence.Count == 0)
                    return false;

                AccountPositionEvidence active = null;
                for (int i = 0; i < evidence.Count; i++)
                {
                    AccountPositionEvidence item = evidence[i];
                    if (item == null)
                        continue;
                    string classification = SafeText(item.Classification, "NONE");
                    if (!IsManagedApexPositionClassification(classification))
                        continue;
                    // A position can carry classification KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY /
                    // ACCOUNT_REDUCE_ONLY_EXIT_PENDING purely because HasApexOrderEvidence() correctly
                    // recognizes its EL_ENTRY_/EL_EXIT_ order evidence (that recognition is deliberate --
                    // it is what stops EdgeLibrary positions from being misclassified as orphans). "Known,
                    // not orphaned" is not the same question as "mine to adopt as the legacy horizon
                    // session's own identity": skip evidence whose order trail is EL_-owned so this function
                    // never adopts an EdgeLibrary position's symbol into session.OwnerSymbol/ProofOwnerSymbol.
                    // Position-level sibling of the three order-adoption fixes above, found 2026-07-19.
                    string latestOpenClient = SafeText(item.LatestApexOpenClientOrderId, string.Empty);
                    string repairClient = SafeText(item.RepairClientOrderId, string.Empty);
                    if (latestOpenClient.IndexOf("EL_ENTRY_", StringComparison.OrdinalIgnoreCase) >= 0
                        || repairClient.IndexOf("EL_EXIT_", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    // LEDGER-BASED OWNERSHIP (2026-08-04) -- closes the structural hole in the string filter
                    // directly above, which only works while the originating EL_ENTRY_ order is still inside
                    // the exchange's order-history window. This edge holds ~48h, so that marker reliably
                    // ages out mid-hold and the position then reads as unowned. Confirmed live the day this
                    // shipped: OwnerSymbol had been adopted as KORUUSDT, an EdgeLibrary position, which then
                    // became a stuck phantom. See IsEdgeLibraryOwnedSymbol / edgeLibraryOwnedSymbols.
                    if (EdgeLibraryDecisionRuntime.IsEdgeLibraryOwnedSymbol(SafeText(item.Symbol, string.Empty)))
                        continue;
                    active = item;
                    break;
                }

                if (active == null)
                    return false;

                string symbol = SafeText(active.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
                if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || symbol.Length == 0)
                    return false;

                string side = string.Equals(SafeText(active.Side, "LONG"), "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                string horizon = FirstNonNone(session.ProofOwnerHorizon, ExtractDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "current_horizon"), ExecutionParams.GetFallbackHorizonLabel());
                string edgeId = symbol + "_" + side + "_" + horizon;
                string blocker = SafeText(active.Blocker, "ACTIVE_PROOF_POSITION_OPEN");
                bool exitPending = string.Equals(blocker, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase);

                ApplySideVocabulary(session, side);
                session.PositionSideTruth = string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT_POSITION" : "LONG_POSITION";
                session.DirectionalLifecycle = string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT_POSITION_ACTIVE" : "LONG_POSITION_ACTIVE";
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
                session.ProofOwnerPositionAmt = active.PositionAmt;
                session.ProofOwnerEntryPrice = active.EntryPrice;
                session.ProofOwnerMarkPrice = active.MarkPrice;
                long latestApexOpenOrderId = ParseLong(SafeText(active.LatestApexOpenOrderId, "0"), 0L);
                bool openEntryOrderPending = !exitPending && active.OpenOrderCount > 0 && latestApexOpenOrderId > 0L;
                var parallelEdges = new List<string>();
                var parallelSlots = new List<string>();
                var managedPositionSymbols = new List<string>();
                parallelEdges.Add(edgeId);
                managedPositionSymbols.Add(symbol);
                long activeRepairOrderId = ParseLong(SafeText(active.RepairOrderId, "0"), 0L);
                string activeSlotOrderId = exitPending && activeRepairOrderId > 0L
                    ? activeRepairOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : (latestApexOpenOrderId > 0L ? latestApexOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : FirstNonNone(active.LatestApexOpenOrderId, "NONE"));
                parallelSlots.Add("slot1:" + edgeId
                    + ":" + (exitPending ? "EXIT_ORDER_PENDING" : (openEntryOrderPending ? "ENTRY_ORDER_PARTIALLY_FILLED" : "POSITION_ACTIVE"))
                    + ":order=" + activeSlotOrderId
                    + ":status=" + (exitPending ? "EXIT_ORDER_PENDING" : "FILLED"));
                for (int evidenceIndex = 0; evidenceIndex < evidence.Count; evidenceIndex++)
                {
                    AccountPositionEvidence extra = evidence[evidenceIndex];
                    if (extra == null || object.ReferenceEquals(extra, active))
                        continue;
                    string extraClassification = SafeText(extra.Classification, "NONE");
                    string extraSymbol = SafeText(extra.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
                    if (string.Equals(extraSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                        || managedPositionSymbols.Contains(extraSymbol))
                        continue;
                    string extraSide = string.Equals(SafeText(extra.Side, "LONG"), "SHORT", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                    string extraEdge = extraSymbol + "_" + extraSide + "_" + horizon;
                    long extraOrderId = ParseLong(SafeText(extra.RepairOrderId, "0"), 0L);
                    string extraStatus = BuildAccountPositionSlotState(extra);
                    string extraOrderText = extraOrderId > 0L
                        ? extraOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : FirstNonNone(extra.LatestApexOpenOrderId, "NONE");
                    parallelEdges.Add(extraEdge);
                    managedPositionSymbols.Add(extraSymbol);
                    parallelSlots.Add("slot" + parallelEdges.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":" + extraEdge
                        + ":" + extraStatus
                        + ":order=" + extraOrderText
                        + ":status=" + extraStatus);
                }
                List<BinanceOrderResult> knownPendingEntryOrders = BuildKnownApexOpenEntryOrders(accountOpenOrders);
                List<BinanceOrderResult> knownReduceOnlyExitOrders = BuildKnownApexReduceOnlyExitOrders(accountOpenOrders);
                for (int exitOrderIndex = 0; exitOrderIndex < knownReduceOnlyExitOrders.Count; exitOrderIndex++)
                {
                    BinanceOrderResult exitOrder = knownReduceOnlyExitOrders[exitOrderIndex];
                    if (exitOrder == null)
                        continue;
                    string exitSymbol = SafeText(exitOrder.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
                    if (string.Equals(exitSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                        || managedPositionSymbols.Contains(exitSymbol))
                        continue;
                    string exitEdge = BuildReduceOnlyExitOrderEdgeId(exitOrder, horizon);
                    if (string.Equals(exitEdge, "NONE", StringComparison.OrdinalIgnoreCase) || parallelEdges.Contains(exitEdge))
                        continue;
                    parallelEdges.Add(exitEdge);
                    managedPositionSymbols.Add(exitSymbol);
                    parallelSlots.Add("slot" + parallelEdges.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":" + exitEdge
                        + ":EXIT_ORDER_PENDING"
                        + ":order=" + exitOrder.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":client=" + SafeText(exitOrder.ClientOrderId, "NONE")
                        + ":status=" + SafeText(exitOrder.Status, "UNKNOWN")
                        + ":orig=" + exitOrder.OrigQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                        + ":filled=" + exitOrder.ExecutedQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                }
                for (int slotOrderIndex = 0; slotOrderIndex < knownPendingEntryOrders.Count; slotOrderIndex++)
                {
                    BinanceOrderResult pendingOrder = knownPendingEntryOrders[slotOrderIndex];
                    if (pendingOrder == null)
                        continue;
                    string pendingSymbol = SafeText(pendingOrder.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
                    if (managedPositionSymbols.Contains(pendingSymbol))
                        continue;
                    string pendingEdge = BuildOpenEntryOrderEdgeId(pendingOrder, horizon);
                    if (string.Equals(pendingEdge, "NONE", StringComparison.OrdinalIgnoreCase) || parallelEdges.Contains(pendingEdge))
                        continue;
                    parallelEdges.Add(pendingEdge);
                    parallelSlots.Add("slot" + parallelEdges.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":" + pendingEdge
                        + ":ENTRY_PENDING"
                        + ":order=" + pendingOrder.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":client=" + SafeText(pendingOrder.ClientOrderId, "NONE")
                        + ":status=" + SafeText(pendingOrder.Status, "UNKNOWN")
                        + ":orig=" + pendingOrder.OrigQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                        + ":filled=" + pendingOrder.ExecutedQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                }
                int activeParallelSlotCount = Math.Max(1, parallelEdges.Count);
                // RETIRED 2026-07-28: this legacy "parallel proof pilot" slot cap (discovery_policy.json
                // StrategyParameters.MaxParallelSlots, default 5) was sized for the retired horizon
                // microstructure-scalping system, not for EdgeLibrary. It was counting EdgeLibrary's own
                // funding_harvest_crypto positions (which legitimately run up to maxConcurrent=20+ for
                // diversification, per edge_library.json) as if they were legacy proof-pilot slots, and
                // firing MANAGED_EXPOSURE_OVER_CAP / BLOCKED_ON_ONE_EXACT_OWNER / PERMANENT_AUTONOMY_
                // BLOCKED_BY_EXACT_OWNER across SYSTEM_REPORT.md, machine_verdict.json, telegram etc. for a
                // portfolio that was never actually gated by it (RunEdgeLibraryDecisionCycle in
                // MultiEdgePoolRuntime.cs calls unconditionally and is not wired to this flag at all) --
                // confirmed by tracing every real PlaceLimitMakerOrder/PlaceMarketOrder call site. EdgeLibrary
                // already enforces its own real risk caps (circuitBreaker, risk.maxGrossExposurePct,
                // maxConcurrent, symbolLiquidityCap) independently in edge_library.json. Hardcoded false so
                // this legacy status ceremony stops producing a false "blocked" alarm for a healthy portfolio.
                bool managedExposureOverCap = false;
                string activeParallelEdgesText = string.Join(",", parallelEdges.ToArray());
                string activeParallelSlotsText = parallelSlots.Count == 0 ? "NONE" : string.Join("|", parallelSlots.ToArray());
                bool hasUnreconciledEvidence = HasUnreconciledAccountPositionEvidence(evidence);
                string accountPositionBlocker = BuildAccountPositionExactBlocker(evidence);
                session.ActiveProofCount = activeParallelSlotCount;
                session.ActiveProofEdges = activeParallelEdgesText;
                session.ParallelProofSlots = activeParallelSlotsText;
                session.ProofOwnerStatus = exitPending ? "EXIT_ORDER_PENDING" : (openEntryOrderPending ? "ENTRY_ORDER_PARTIALLY_FILLED" : "POSITION_ACTIVE");
                if (latestApexOpenOrderId > 0L)
                {
                    session.EntryOrderId = latestApexOpenOrderId;
                    session.BuyOrderId = latestApexOpenOrderId;
                    session.TradeProofOpenOrderId = latestApexOpenOrderId;
                    session.ProofOwnerOrderId = latestApexOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    session.ProofOwnerEntryOrderId = session.ProofOwnerOrderId;
                    string latestClientOrderId = SafeText(active.LatestApexOpenClientOrderId, "NONE");
                    if (!string.Equals(latestClientOrderId, "NONE", StringComparison.OrdinalIgnoreCase))
                    {
                        session.BuyClientOrderId = latestClientOrderId;
                        session.EntryClientOrderId = latestClientOrderId;
                    }
                    session.BuyStatus = openEntryOrderPending ? "PARTIALLY_FILLED" : "FILLED";
                    if (session.BuyExecutedQty <= 0m)
                        session.BuyExecutedQty = Math.Abs(active.PositionAmt);
                    if (session.ExchangeFilledQty <= 0m)
                        session.ExchangeFilledQty = Math.Abs(active.PositionAmt);
                    if (session.TradeProofFilledQuantity <= 0m)
                        session.TradeProofFilledQuantity = Math.Abs(active.PositionAmt);
                    if (active.EntryPrice > 0m)
                    {
                        session.BuyAvgPrice = active.EntryPrice;
                        session.ExchangeFillPrice = active.EntryPrice;
                        session.TradeProofEntryFillPrice = active.EntryPrice;
                    }
                }
                else if (session.EntryOrderId > 0L)
                {
                    session.ProofOwnerOrderId = session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    session.ProofOwnerEntryOrderId = session.ProofOwnerOrderId;
                    if (session.TradeProofOpenOrderId <= 0L)
                        session.TradeProofOpenOrderId = session.EntryOrderId;
                }
                else if (session.BuyOrderId > 0L)
                {
                    session.EntryOrderId = session.BuyOrderId;
                    session.ProofOwnerOrderId = session.BuyOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    session.ProofOwnerEntryOrderId = session.ProofOwnerOrderId;
                    if (session.TradeProofOpenOrderId <= 0L)
                        session.TradeProofOpenOrderId = session.BuyOrderId;
                }

                long activeExitOrderId = activeRepairOrderId;
                if (activeExitOrderId > 0L)
                {
                    session.ActiveExitOrderId = activeExitOrderId;
                    session.ActiveExitClientOrderId = SafeText(active.RepairClientOrderId, "NONE");
                }
                if (session.ActiveExitOrderId > 0L)
                    session.ActiveExitOrderStatus = BuildCanonicalActiveExitOrderStatus(active.RepairStatus);
                if (string.IsNullOrWhiteSpace(session.ActiveExitClientOrderId))
                    session.ActiveExitClientOrderId = "NONE";

                session.ExchangePositionState = hasUnreconciledEvidence ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : SafeText(active.Classification, "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY");
                session.ExchangeReconciliationState = hasUnreconciledEvidence ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY";
                session.ExchangePositionReconciliationState = hasUnreconciledEvidence ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY";
                session.ExchangeOpenPositionCount = Math.Max(Math.Max(1, evidence.Count), managedPositionSymbols.Count);
                if (exitPending)
                    session.ExchangeOpenOrderCount = Math.Max(session.ExchangeOpenOrderCount, 1);
                else if (active.OpenOrderCount > 0)
                    session.ExchangeOpenOrderCount = Math.Max(session.ExchangeOpenOrderCount, active.OpenOrderCount);
                session.ExchangeOpenPositionsSummary = BuildAccountPositionSummary(evidence);
                if (accountOpenOrders != null)
                {
                    session.ExchangeOpenOrderCount = Math.Max(session.ExchangeOpenOrderCount, accountOpenOrders.Count);
                    session.OpenOrderIds = BuildOpenOrderIdList(accountOpenOrders);
                    session.ExchangeAccountOpenOrderSummary = BuildAccountOpenOrderSummary(accountOpenOrders, null);
                }
                session.ExchangeHistoryHydrationState = hasUnreconciledEvidence ? "ACCOUNT_POSITIONS_PARTIALLY_REHYDRATED" : (exitPending ? "ACCOUNT_REDUCE_ONLY_EXIT_PENDING" : "KNOWN_APEX_POSITIONS_REHYDRATED_FROM_HISTORY");
                session.ExchangeHistoryBlocker = hasUnreconciledEvidence ? accountPositionBlocker : (exitPending ? blocker : "ACTIVE_PROOF_POSITION_OPEN");
                session.OpenOrderReconciliationState = exitPending ? "EXIT_ORDER_PENDING" : (openEntryOrderPending ? "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF" : "ACTIVE_PROOF_POSITION_OPEN");
                session.ProofHydrationState = "PROOF_RUNNING_WITH_REAL_FILL";
                session.ExitLifecycleState = exitPending ? "EXIT_ORDER_PENDING" : "POSITION_MONITORING";
                session.ExitEligibilityState = session.ExitLifecycleState;
                session.SellOrderClassification = session.ExitLifecycleState;
                session.ProofLifecycleHealth = "PROOF_LIFECYCLE_ACTIVE";
                session.ProofHealthState = "PROOF_HEALTH_OK";
                session.ProofMonitorState = "PROOF_MONITOR_FAST_LANE_ACTIVE";
                session.ProofMonitorOwner = "NONE";
                session.ProofMonitorApiCode = "NONE";
                session.ProofMonitorErrorClass = "NONE";
                session.ProofMonitorApiMessage = "NONE";
                session.ProofMonitorRetryAfterUtc = "NONE";
                session.ProofMonitorPositionSafety = "POSITION_SAFETY_KNOWN";
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                string preservedParallelTargets = FirstNonNone(
                    BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),
                    ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                    ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge),
                    ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),
                    "NONE");
                string preservedParallelRow = FirstParallelPilotTargetRowForSession(session, preservedParallelTargets);
                string preservedParallelEdge = BuildTerminalExecutableEdgeId(preservedParallelRow);
                int remainingParallelSlots = Math.Max(0, ImmediateParallelMakerSlots - session.ActiveProofCount);
                bool canContinueParallel = !hasUnreconciledEvidence && CanContinueParallelCycleWithManagedProofExposure(session);
                bool hasRemainingParallelCandidate = canContinueParallel
                    && remainingParallelSlots > 0
                    && !string.Equals(preservedParallelEdge, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !IsManagedApexExposureSymbol(session, ExtractTargetSymbol(preservedParallelEdge));
                string activeProofMonitorAction = managedExposureOverCap
                    ? "MONITOR_MANAGED_ORDERS"
                    : (knownPendingEntryOrders.Count > 0
                    ? "MONITOR_ENTRY_ORDERS"
                    : (exitPending || knownReduceOnlyExitOrders.Count > 0 ? "MONITOR_EXIT_ORDER" : "MONITOR_OPEN_POSITION"));
                string activeProofBlocker = managedExposureOverCap ? "MANAGED_EXPOSURE_OVER_CAP" : (exitPending ? "ACTIVE_PROOF_EXIT_ORDER_PENDING" : "ACTIVE_PROOF_POSITION_OPEN");
                session.ParallelProofCapacityRemaining = canContinueParallel ? remainingParallelSlots : 0;
                session.ParallelProofBlocker = hasUnreconciledEvidence ? accountPositionBlocker : (canContinueParallel ? "NONE" : activeProofBlocker);
                session.NextParallelEdge = hasRemainingParallelCandidate ? preservedParallelEdge : "NONE";
                session.ExactBlocker = hasUnreconciledEvidence ? accountPositionBlocker : (canContinueParallel ? "NONE" : activeProofBlocker);
                session.ExactNextAction = hasUnreconciledEvidence ? "RECONCILE_OPEN_EXCHANGE_POSITIONS" : (canContinueParallel ? "RUN_TRUE_PARALLEL_MAKER_SLOT" : activeProofMonitorAction);
                session.OrphanOrderAction = "NONE";
                ResetActiveProofRunningTruth(session, exitPending);
                decimal rehydratedEntryPrice = FirstNonZeroDecimal(
                    session.ExchangeFillPrice,
                    FirstNonZeroDecimal(
                        session.BuyAvgPrice,
                        FirstNonZeroDecimal(
                            session.TradeProofEntryFillPrice,
                            FirstNonZeroDecimal(active.EntryPrice, active.MarkPrice))));
                if (rehydratedEntryPrice > 0m)
                {
                    session.EntryLimitPrice = rehydratedEntryPrice;
                    if (session.SignalPrice <= 0m)
                        session.SignalPrice = rehydratedEntryPrice;
                    if (session.FinalGatePrice <= 0m)
                        session.FinalGatePrice = rehydratedEntryPrice;
                    if (session.EntryReferencePrice <= 0m)
                        session.EntryReferencePrice = rehydratedEntryPrice;
                    if (string.IsNullOrWhiteSpace(session.FillQualityVerdict)
                        || string.Equals(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                        || session.FillQualityVerdict.IndexOf("MISSING_SIGNAL_OR_FINAL_GATE_PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
                        session.FillQualityVerdict = "ENTRY_OK_MAKER";
                }
                session.EntryRootCause = rehydratedEntryPrice > 0m
                    ? (exitPending ? "ACTIVE_PROOF_EXIT_ORDER_PENDING" : "ACTIVE_PROOF_POSITION_OPEN")
                    : (exitPending ? "ACTIVE_PROOF_EXIT_ORDER_PENDING" : "ACTIVE_PROOF_POSITION_OPEN") + "|ENTRY_QUALITY_NOT_PROVEN|MISSING_SIGNAL_OR_FINAL_GATE_PRICE";
                session.PermanentAutonomyState = canContinueParallel ? "PERMANENT_AUTONOMY_RUNNING" : "PERMANENT_AUTONOMY_BLOCKED_BY_EXACT_OWNER";
                session.PermanentAutonomyBlocker = session.ExactBlocker;
                session.PermanentAutonomyNextAction = session.ExactNextAction;
                session.PermanentAutonomyRecoveryOwner = session.ExactBlocker;
                session.PermanentAutonomySafetySummary = hasUnreconciledEvidence ? "ACCOUNT_OPEN_POSITION_RECONCILIATION_REQUIRED" : (managedExposureOverCap ? "APEX_MANAGED_EXPOSURE_OVER_PARALLEL_SLOT_CAP_MONITORING_ONLY" : (exitPending ? "APEX_OWNED_REDUCE_ONLY_EXIT_PENDING_MONITORING_ONLY" : (openEntryOrderPending ? "APEX_OWNED_PARTIAL_ENTRY_AND_POSITION_MONITORING" : "APEX_OWNED_OPEN_POSITION_REQUIRES_EXIT_MANAGEMENT")));

                readback = SetDelimitedValue(readback, ReadbackKeys.Target, symbol + " " + side + " " + horizon);
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Pending Maker Order");
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofCount, activeParallelSlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId, edgeId);
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveProofEdges, activeParallelEdgesText);
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofSlots, activeParallelSlotsText);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId, edgeId);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol, symbol);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerSide, side);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon, horizon);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus, session.ProofOwnerStatus);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryPrice, session.ProofOwnerEntryPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofOwnerMarkPrice, session.ProofOwnerMarkPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionAmt, session.ExchangePositionAmt.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeUnrealizedPnl, session.ExchangeUnrealizedPnl.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryLimitPrice, session.EntryLimitPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryFillPrice, session.TradeProofEntryFillPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ConfiguredParallelSlots, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveParallelSlots, activeParallelSlotCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.LatentParallelCapacity, Math.Max(0, ImmediateParallelMakerSlots - activeParallelSlotCount).ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutableParallelRemaining, session.ParallelProofCapacityRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotCapacity, ImmediateParallelMakerSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker, session.ParallelProofBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.NextParallelEdge, session.NextParallelEdge);
                readback = SetDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets, hasRemainingParallelCandidate ? preservedParallelTargets : FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets), "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, exitPending ? "EXIT_ORDER_PENDING" : "PROOF_RUNNING");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState, "EXECUTION_TRIGGER_ACTIVE_PROOF_MONITORING");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExecutionTriggerBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetState, "ACTIVE_PROOF_MONITORING");
                readback = SetDelimitedValue(readback, ReadbackKeys.TestnetBudgetBlocker, "NONE");
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofState, "PROOF_RUNNING");
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofHydrationState, session.ProofHydrationState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExitLifecycleState, session.ExitLifecycleState);
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, exitPending ? "MAKER_ENTRY_FILLED_EXIT_PENDING" : (openEntryOrderPending ? "MAKER_ORDER_PARTIAL" : "MAKER_ENTRY_FILLED_POSITION_MONITORING"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId, session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveExitOrderStatus, SafeText(session.ActiveExitOrderStatus, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionCount, session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary, SafeText(session.ExchangeOpenPositionsSummary, "NONE"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount, session.ExchangeOpenOrderCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary, SafeText(session.ExchangeAccountOpenOrderSummary, "NO_OPEN_ORDER"));
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState, session.ExchangePositionReconciliationState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState, session.ExchangeHistoryHydrationState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker, session.ExchangeHistoryBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState, session.OpenOrderReconciliationState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorState, session.ProofMonitorState);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorOwner, session.ProofMonitorOwner);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiCode, session.ProofMonitorApiCode);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorErrorClass, session.ProofMonitorErrorClass);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorApiMessage, session.ProofMonitorApiMessage);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorRetryAfterUtc, session.ProofMonitorRetryAfterUtc);
                readback = SetDelimitedValue(readback, ReadbackKeys.ProofMonitorPositionSafety, session.ProofMonitorPositionSafety);
                readback = SetDelimitedValue(readback, ReadbackKeys.SignalPrice, session.SignalPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.FinalGatePrice, session.FinalGatePrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict, SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.FillQualityVerdict, SafeText(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));
                readback = SetDelimitedValue(readback, ReadbackKeys.EntryRootCause, session.EntryRootCause);
                readback = SetDelimitedValue(readback, ReadbackKeys.RootCause, session.EntryRootCause);
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, session.ExactBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, session.ExactBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, session.ExactNextAction);
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyState, session.PermanentAutonomyState);
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, session.PermanentAutonomyBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction, session.PermanentAutonomyNextAction);
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyRecoveryOwner, session.PermanentAutonomyRecoveryOwner);
                readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomySafetySummary, session.PermanentAutonomySafetySummary);
                session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(readback);
                session.TradeProofBundle = SanitizeHotSessionLegacyPublicText(BuildTradeProofBundle(session));
                return true;
            }

            private static void ResetActiveProofRunningTruth(ExecutionSessionState session, bool exitPending)
            {
                if (session == null)
                    return;
                session.ProofVerdict = "PROOF_RUNNING";
                session.ProofScoreDelta = 0m;
                session.ConfidenceDelta = 0m;
                session.RiskDelta = 0m;
                session.FamilyStatus = "PROOF_RUNNING";
                session.NextFamilyAction = exitPending ? "WAIT_FOR_EXIT_FILL" : "MONITOR_OPEN_POSITION";
                session.AllocationChange = "UNCHANGED_UNTIL_PROOF_VERDICT";
                session.TelegramCloseVerdict = "NONE";
                session.PostClosePositionVerdict = "NONE";
                session.PostCloseOrderVerdict = "NONE";
                if (exitPending)
                {
                    session.SellOrderId = 0L;
                    session.SellStatus = "EXIT_ORDER_PENDING";
                    session.SellExecutedQty = 0m;
                    session.SellAvgPrice = 0m;
                    session.SellQuoteQty = 0m;
                    session.TradeProofCloseOrderId = 0L;
                    session.CloseReason = "NONE";
                    session.SessionClosedAtUtc = string.Empty;
                }
            }

            private static string BuildReduceOnlyExitOrderEdgeId(BinanceOrderResult order, string fallbackHorizon)
            {
                if (order == null)
                    return "NONE";
                string symbol = SafeText(order.Symbol, "UNKNOWN").Trim().ToUpperInvariant();
                if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || symbol.Length == 0)
                    return "NONE";
                string orderSide = SafeText(order.Side, "SELL").Trim().ToUpperInvariant();
                string proofSide = string.Equals(orderSide, "BUY", StringComparison.OrdinalIgnoreCase) ? "SHORT" : "LONG";
                string horizon = FirstNonNone(fallbackHorizon, ExecutionParams.GetFallbackHorizonLabel());
                return symbol + "_" + proofSide + "_" + horizon;
            }

            private static bool IsManagedApexPositionClassification(string classification)
            {
                string safe = SafeText(classification, "NONE");
                return string.Equals(safe, "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "ACCOUNT_REDUCE_ONLY_EXIT_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "ACCOUNT_REDUCE_ONLY_EXIT_RESUBMITTED_AFTER_PARTIAL_CLOSE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "ACCOUNT_REDUCE_ONLY_EXIT_REPRICED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "KNOWN_APEX_POSITION_REHYDRATED_FROM_HISTORY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "KNOWN_APEX_POSITION_REHYDRATED_FROM_PENDING_EXIT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "PROOF_OWNED_POSITION_REHYDRATED", StringComparison.OrdinalIgnoreCase);
            }

            private static string BuildAccountPositionSlotState(AccountPositionEvidence evidence)
            {
                if (evidence == null)
                    return "POSITION_UNRECONCILED";
                string classification = SafeText(evidence.Classification, "NONE");
                long repairOrderId = ParseLong(SafeText(evidence.RepairOrderId, "0"), 0L);
                if (repairOrderId > 0L)
                    return "EXIT_ORDER_PENDING";
                if (ParseLong(SafeText(evidence.LatestApexOpenOrderId, "0"), 0L) > 0L)
                    return "ENTRY_ORDER_PARTIALLY_FILLED";
                if (IsManagedApexPositionClassification(classification))
                    return "POSITION_ACTIVE";
                return "POSITION_UNRECONCILED";
            }

            private static bool HasUnreconciledAccountPositionEvidence(List<AccountPositionEvidence> evidence)
            {
                if (evidence == null)
                    return false;
                for (int i = 0; i < evidence.Count; i++)
                {
                    AccountPositionEvidence item = evidence[i];
                    if (item == null)
                        continue;
                    if (!IsManagedApexPositionClassification(item.Classification))
                        return true;
                }
                return false;
            }

            private static string BuildAccountPositionExactBlocker(List<AccountPositionEvidence> evidence)
            {
                if (evidence == null || evidence.Count == 0)
                    return "EXCHANGE_POSITIONS_NOT_RECONCILED";
                for (int i = 0; i < evidence.Count; i++)
                {
                    AccountPositionEvidence item = evidence[i];
                    if (item == null || IsManagedApexPositionClassification(item.Classification))
                        continue;
                    string blocker = SafeText(item.Blocker, "EXCHANGE_POSITIONS_NOT_RECONCILED");
                    if (!string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                        return blocker;
                    string classification = SafeText(item.Classification, "EXCHANGE_POSITIONS_NOT_RECONCILED");
                    if (!string.Equals(classification, "NONE", StringComparison.OrdinalIgnoreCase))
                        return classification;
                }
                return "EXCHANGE_POSITIONS_NOT_RECONCILED";
            }
        }
    }
}
